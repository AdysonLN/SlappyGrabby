using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D11_BIND_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private sealed unsafe partial class NativeGhostGpu : IDisposable {
        private const int TargetSize = 384;
        private const int MeshLimit = 72_000;
        private ID3D11Device* device;
        private ID3D11DeviceContext* commands;
        private ID3D11VertexShader* meshVs, compositeVs;
        private ID3D11PixelShader* meshPs, compositePs;
        private ID3D11InputLayout* layout;
        private ID3D11Buffer* vertices, indices, constants;
        private ID3D11RenderTargetView* colour;
        // The view holds the backbuffer alive until the resize hook disposes this renderer.
        private ID3D11RenderTargetView* cachedBackView;
        private ID3D11Texture2D* cachedBackbuffer;
        private ID3D11ShaderResourceView* colourSrv, sceneSrv;
        private ID3D11DepthStencilView* depth;
        private ID3D11DepthStencilState* forwardDepth, reverseDepth;
        private ID3D11RasterizerState* raster;
        private ID3D11BlendState* alpha;
        private ID3D11SamplerState* sampler;
        private ID3D11Texture2D* lastSceneDepth;
        private NativeGhostGeometry? uploaded;
        // (posed by the card: the mesh it has, and the bones going from one pose to the next)
        private ID3D11VertexShader* skinVs;
        private ID3D11InputLayout* skinLayout;
        private ID3D11Buffer* skinVertices, skinIndices, skinBones;
        private GhostSkinMesh? skinHas;
        private NativeGhostGeometry? skinShown;
        private Matrix4x4[] bonesFrom = Array.Empty<Matrix4x4>(), bonesNow = Array.Empty<Matrix4x4>();
        private MeshVertex[] morph = Array.Empty<MeshVertex>();
        private long morphStart;
        private Vector3 morphMin, morphMax;
        public bool HasSceneDepth { get; private set; }
        public int RasterPixels { get; private set; }
        public long UploadTicks { get; private set; }

        // Keep a single texture. Supersample small silhouettes without filling the whole tile.
        private static Vector2 RasterSize(Vector2 size) => new(
            Math.Clamp(MathF.Ceiling(size.X * 1.5f), 96, TargetSize),
            Math.Clamp(MathF.Ceiling(size.Y * 1.5f), 96, TargetSize));

        [StructLayout(LayoutKind.Sequential)]
        private readonly record struct MeshVertex(Vector3 From, Vector3 To, float Opacity);

        [StructLayout(LayoutKind.Sequential)]
        private struct FrameConstants {
            public Matrix4x4 ViewProjection;
            public Vector4 AnchorBlend, Crop, SceneUv, Style, DepthAndUv, Tint;
        }

        /// <summary>The device a context's on - to be let go of, by whoever's given it.</summary>
        public static ID3D11Device* DeviceOf(ID3D11DeviceContext* immediate) {
            ID3D11Device* dev = null;
            immediate->GetDevice(&dev);
            return dev;
        }

        public NativeGhostGpu(ID3D11DeviceContext* immediate) : this(DeviceOf(immediate)) { }

        /// <summary>(On any thread: only the device is used) made whole. The device's its own from here on.</summary>
        public NativeGhostGpu(ID3D11Device* dev) {
            try {
                device = dev;
                if(device == null) throw new InvalidOperationException("The game device is missing.");
                ID3D11DeviceContext* deferred;
                Check(device->CreateDeferredContext(0, &deferred), "create deferred context");
                commands = deferred;
                InitializeShaders();
                InitializeStates();
                vertices = Buffer((uint)(MeshLimit * sizeof(MeshVertex)), D3D11_BIND_VERTEX_BUFFER);
                indices = Buffer(MeshLimit * sizeof(int), D3D11_BIND_INDEX_BUFFER);
                constants = Buffer((uint)sizeof(FrameConstants), D3D11_BIND_CONSTANT_BUFFER);
                skinBones = Buffer((uint)(GhostSkinBones * 3 * sizeof(Vector4)), D3D11_BIND_CONSTANT_BUFFER);
                InitializeTargets();
            } catch {
                Dispose();
                throw;
            }
        }

        public bool Draw(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth,
            uint sceneWidth, uint sceneHeight, NativeGhostFrame frame, bool measure) {
            UploadTicks = 0;
            var control = GameControl.Instance();
            if(control == null || !CameraPosition(out var camera)) return false;
            return DrawFrom(immediate, backbuffer, sceneDepth, sceneWidth, sceneHeight, frame, measure, control->ViewProjectionMatrix, camera, Environment.TickCount64);
        }

        internal bool DrawFrom(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth,
            uint sceneWidth, uint sceneHeight, NativeGhostFrame frame, bool measure, Matrix4x4 matrix, Vector3 camera, long now) {
            var geometry = frame.Geometry;
            var skin = geometry.Skin;
            if(geometry.Vertices.Length > MeshLimit || geometry.Indices.Length > MeshLimit) return false;
            D3D11_TEXTURE2D_DESC back;
            backbuffer->GetDesc(&back);
            if(back.SampleDesc.Count != 1) throw new InvalidOperationException(GhostNoSmoothing);
            if(back.Width == 0 || back.Height == 0) return false;
            var screen = new Vector2(back.Width, back.Height);
            var t = BlendAt(now);
            if(skin != null) t = PoseSkin(geometry, skin, t, now, frame.AtOnce);
            else if(skinShown != null) { skinShown = null; uploaded = null; }   // (posed by the processor again: nothing to go on from)
            var newMesh = skin == null && !ReferenceEquals(geometry.Vertices, uploaded?.Vertices);
            var compatible = uploaded != null && geometry.Generation == uploaded.Generation &&
                geometry.Vertices.Length == uploaded.Vertices.Length && geometry.Pose.SkinRead == uploaded.Pose.SkinRead;
            var min = geometry.Min;
            var max = geometry.Max;
            if(skin != null) GhostSkinBox(skin.Mesh, bonesNow, out min, out max);   // (as it is now, between the two)
            else if(compatible && (newMesh || t < 1f)) {
                min = Vector3.Min(min, t < 1f ? morphMin : uploaded!.Min);
                max = Vector3.Max(max, t < 1f ? morphMax : uploaded!.Max);
            }
            if(!CropBounds(matrix, frame.Anchor, min, max, screen, out var from, out var size)) return false;
            var near = Vector4.Transform(new Vector4(Vector3.Lerp(camera, frame.Anchor, 0.9f), 1f), matrix);
            var far = Vector4.Transform(new Vector4(Vector3.Lerp(camera, frame.Anchor, 1.1f), 1f), matrix);
            if(near.W <= 0f || far.W <= 0f) return false;
            var reversed = near.Z / near.W > far.Z / far.W;

            if(cachedBackbuffer != backbuffer || cachedBackView == null) {
                Release(ref cachedBackView);
                ID3D11RenderTargetView* view = null;
                Check(device->CreateRenderTargetView((ID3D11Resource*)backbuffer, null, &view), "create backbuffer view");
                cachedBackView = view;
                cachedBackbuffer = backbuffer;
            }
            var backView = cachedBackView;
            ID3D11CommandList* list = null;
            try {
                if(newMesh) {
                    if(!compatible) morph = new MeshVertex[geometry.Vertices.Length];
                    morphMin = geometry.Min;
                    morphMax = geometry.Max;
                    for(var i = 0; i < morph.Length; i++) {
                        var v = geometry.Vertices[i];
                        var previous = compatible ? Vector3.Lerp(morph[i].From, morph[i].To, t) : v.At;
                        morph[i] = new MeshVertex(previous, v.At, v.Opacity);
                        morphMin = Vector3.Min(morphMin, previous);
                        morphMax = Vector3.Max(morphMax, previous);
                    }
                    var uploadStart = measure ? Stopwatch.GetTimestamp() : 0;
                    fixed(MeshVertex* data = morph) Write(vertices, data, morph.Length * sizeof(MeshVertex));
                    if(!ReferenceEquals(geometry.Indices, uploaded?.Indices))
                        fixed(int* data = geometry.Indices) Write(indices, data, geometry.Indices.Length * sizeof(int));
                    if(measure) UploadTicks = Stopwatch.GetTimestamp() - uploadStart;
                    morphStart = now;
                    t = 0f;
                }
                if(skin != null) UploadSkin(skin.Mesh, measure);
                var scale = screen / size;
                var centre = (from + size / 2f) / screen;
                var source = GetSceneDepth(sceneDepth, sceneWidth, sceneHeight, out var sceneScale);
                HasSceneDepth = source != null;
                var rasterSize = RasterSize(size);
                RasterPixels = (int)(rasterSize.X * rasterSize.Y);
                // Project the same 4 mm contact offset once, instead of a matrix multiply per fragment.
                var bias = Vector4.Transform(new Vector4(SafeNormal(camera - frame.Anchor, Vector3.Zero) * 0.004f, 0f), matrix);
                var cb = new FrameConstants {
                    ViewProjection = matrix,
                    AnchorBlend = new Vector4(frame.Anchor, t),
                    Crop = new Vector4(scale.X, scale.Y, (1f - 2f * centre.X) * scale.X, (2f * centre.Y - 1f) * scale.Y),
                    SceneUv = new Vector4(from.X / screen.X * sceneScale.X, from.Y / screen.Y * sceneScale.Y,
                        size.X / screen.X * sceneScale.X / rasterSize.X, size.Y / screen.Y * sceneScale.Y / rasterSize.Y),
                    Style = new Vector4(frame.Tint.W, source != null ? 1f : 0f, reversed ? 1f : -1f, skin?.Mesh.Fade ?? 0f),
                    DepthAndUv = new Vector4(bias.Z, bias.W, rasterSize.X / TargetSize, rasterSize.Y / TargetSize),
                    Tint = frame.Tint,
                };
                Write(constants, &cb, sizeof(FrameConstants));

                var target = colour;
                var clear = stackalloc float[] { frame.Tint.X, frame.Tint.Y, frame.Tint.Z, 0f };
                commands->OMSetRenderTargets(1, &target, depth);
                commands->ClearRenderTargetView(colour, clear);
                commands->ClearDepthStencilView(depth, (uint)D3D11_CLEAR_FLAG.D3D11_CLEAR_DEPTH, reversed ? 0f : 1f, 0);
                commands->OMSetDepthStencilState(reversed ? reverseDepth : forwardDepth, 0);
                commands->OMSetBlendState(null, null, uint.MaxValue);
                commands->RSSetState(raster);
                Viewport(Vector2.Zero, rasterSize);
                commands->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                commands->IASetInputLayout(skin != null ? skinLayout : layout);
                var vertex = skin != null ? skinVertices : vertices;
                var stride = skin != null ? (uint)sizeof(GhostSkinVertex) : (uint)sizeof(MeshVertex);
                var offset = 0u;
                commands->IASetVertexBuffers(0, 1, &vertex, &stride, &offset);
                commands->IASetIndexBuffer(skin != null ? skinIndices : indices, DXGI_FORMAT_R32_UINT, 0);
                commands->VSSetShader(skin != null ? skinVs : meshVs, null, 0);
                if(skin != null) { var bones = skinBones; commands->VSSetConstantBuffers(1, 1, &bones); }
                commands->PSSetShader(meshPs, null, 0);
                var cbBuffer = constants;
                commands->VSSetConstantBuffers(0, 1, &cbBuffer);
                commands->PSSetConstantBuffers(0, 1, &cbBuffer);
                commands->PSSetShaderResources(0, 1, &source);
                var sample = sampler;
                commands->PSSetSamplers(0, 1, &sample);
                commands->DrawIndexed((uint)(skin != null ? skin.Mesh.Indices.Length : geometry.Indices.Length), 0, 0);

                commands->OMSetRenderTargets(1, &backView, null);
                commands->OMSetDepthStencilState(null, 0);
                commands->OMSetBlendState(alpha, null, uint.MaxValue);
                Viewport(from, size);
                commands->IASetInputLayout(null);
                commands->VSSetShader(compositeVs, null, 0);
                commands->PSSetShader(compositePs, null, 0);
                var layer = colourSrv;
                commands->PSSetShaderResources(0, 1, &layer);
                commands->Draw(3, 0);
                Check(commands->FinishCommandList(false, &list), "finish preview commands");
                // execute and restore the game's immediate-context state together
                immediate->ExecuteCommandList(list, true);
                if(skin == null) uploaded = geometry;
                return true;
            } finally {
                Release(ref list);
            }
        }

        /// <summary>The card's own posing: this pose taken up from however far the last one had got (each bone's place
        /// eased - the points move in straight lines between the two, as they did eased one by one). How far on it is.</summary>
        private float PoseSkin(NativeGhostGeometry geometry, GhostSkinPose skin, float t, long now, bool atOnce) {
            var goal = skin.Bones;
            if(atOnce) {
                // (on a real hand: just where that is, every frame)
                bonesFrom = bonesNow = goal;
                skinShown = geometry;
                uploaded = null;
                morphStart = now - 1000;
                return 1f;
            }
            if(ReferenceEquals(bonesFrom, bonesNow)) { bonesFrom = new Matrix4x4[goal.Length]; bonesNow = new Matrix4x4[goal.Length]; skinShown = null; }
            if(!ReferenceEquals(goal, skinShown?.Skin?.Bones)) {
                var goesOn = skinShown is { Skin: { } had } && geometry.Generation == skinShown.Generation && ReferenceEquals(had.Mesh, skin.Mesh);
                if(bonesFrom.Length != goal.Length) { bonesFrom = new Matrix4x4[goal.Length]; bonesNow = new Matrix4x4[goal.Length]; goesOn = false; }
                for(var b = 0; b < goal.Length; b++) bonesFrom[b] = goesOn ? Matrix4x4.Lerp(bonesFrom[b], skinShown!.Skin!.Bones[b], t) : goal[b];
                skinShown = geometry;
                uploaded = null;
                morphStart = now;
                t = 0f;
            }
            for(var b = 0; b < goal.Length; b++) bonesNow[b] = Matrix4x4.Lerp(bonesFrom[b], goal[b], t);
            return t;
        }

        private void UploadSkin(GhostSkinMesh mesh, bool measure) {
            var started = measure ? Stopwatch.GetTimestamp() : 0;
            if(!ReferenceEquals(skinHas, mesh)) {
                skinHas = null;
                Release(ref skinVertices);
                Release(ref skinIndices);
                fixed(GhostSkinVertex* data = mesh.Vertices) skinVertices = Kept(data, (uint)(mesh.Vertices.Length * sizeof(GhostSkinVertex)), D3D11_BIND_VERTEX_BUFFER);
                fixed(int* data = mesh.Indices) skinIndices = Kept(data, (uint)(mesh.Indices.Length * sizeof(int)), D3D11_BIND_INDEX_BUFFER);
                skinHas = mesh;
            }
            // (three rows each: how far along each axis, and where from)
            var rows = stackalloc Vector4[GhostSkinBones * 3];
            for(var b = 0; b < bonesNow.Length; b++) {
                ref var m = ref bonesNow[b];
                rows[b * 3] = new Vector4(m.M11, m.M21, m.M31, m.M41);
                rows[b * 3 + 1] = new Vector4(m.M12, m.M22, m.M32, m.M42);
                rows[b * 3 + 2] = new Vector4(m.M13, m.M23, m.M33, m.M43);
            }
            Write(skinBones, rows, bonesNow.Length * 3 * sizeof(Vector4));
            if(measure) UploadTicks = Stopwatch.GetTimestamp() - started;
        }

        private ID3D11Buffer* Kept(void* data, uint size, D3D11_BIND_FLAG binding) {
            D3D11_BUFFER_DESC desc = new() { ByteWidth = size, Usage = D3D11_USAGE.D3D11_USAGE_IMMUTABLE, BindFlags = (uint)binding };
            D3D11_SUBRESOURCE_DATA from = new() { pSysMem = data };
            ID3D11Buffer* result = null;
            Check(device->CreateBuffer(&desc, &from, &result), "create ghost skin buffer");
            return result;
        }

        private float BlendAt(long now) => SmoothStep(Math.Clamp((now - morphStart) / 105f, 0f, 1f));

        private static bool CropBounds(Matrix4x4 matrix, Vector3 anchor, Vector3 min, Vector3 max, Vector2 screen,
            out Vector2 from, out Vector2 size) {
            from = new Vector2(float.PositiveInfinity);
            size = default;
            var to = new Vector2(float.NegativeInfinity);
            // leave a transparent margin around the projected silhouette
            min -= new Vector3(0.004f);
            max += new Vector3(0.004f);
            for(var i = 0; i < 8; i++) {
                var corner = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
                var clip = Vector4.Transform(new Vector4(anchor + corner, 1f), matrix);
                if(clip.W <= 0.001f) return false;
                var pixel = (new Vector2(clip.X, -clip.Y) / clip.W + Vector2.One) * screen * 0.5f;
                from = Vector2.Min(from, pixel);
                to = Vector2.Max(to, pixel);
            }
            from = Vector2.Max(Vector2.Zero, new Vector2(MathF.Floor(from.X), MathF.Floor(from.Y)));
            to = Vector2.Min(screen, new Vector2(MathF.Ceiling(to.X), MathF.Ceiling(to.Y)));
            size = to - from;
            return size.X >= 2f && size.Y >= 2f;
        }

        private void Viewport(Vector2 origin, Vector2 size) {
            var vp = new D3D11_VIEWPORT(origin.X, origin.Y, size.X, size.Y, 0, 1);
            commands->RSSetViewports(1, &vp);
        }

        private ID3D11ShaderResourceView* GetSceneDepth(ID3D11Texture2D* texture, uint sceneWidth, uint sceneHeight, out Vector2 scale) {
            scale = Vector2.One;
            if(texture == null) return null;
            D3D11_TEXTURE2D_DESC desc;
            texture->GetDesc(&desc);
            if(desc.SampleDesc.Count != 1 || (desc.BindFlags & (uint)D3D11_BIND_SHADER_RESOURCE) == 0) return null;
            scale = new Vector2(sceneWidth == 0 ? 1f : Math.Clamp((float)sceneWidth / desc.Width, 0.01f, 1f),
                sceneHeight == 0 ? 1f : Math.Clamp((float)sceneHeight / desc.Height, 0.01f, 1f));
            if(texture == lastSceneDepth) return sceneSrv;
            Release(ref sceneSrv);
            lastSceneDepth = texture;
            var format = desc.Format switch {
                DXGI_FORMAT_R32_TYPELESS => DXGI_FORMAT_R32_FLOAT,
                DXGI_FORMAT_R24G8_TYPELESS => DXGI_FORMAT_R24_UNORM_X8_TYPELESS,
                DXGI_FORMAT_R32G8X24_TYPELESS => DXGI_FORMAT_R32_FLOAT_X8X24_TYPELESS,
                DXGI_FORMAT_R16_TYPELESS => DXGI_FORMAT_R16_UNORM,
                _ => DXGI_FORMAT_UNKNOWN,
            };
            if(format == DXGI_FORMAT_UNKNOWN) return null;
            var view = new D3D11_SHADER_RESOURCE_VIEW_DESC {
                Format = format,
                ViewDimension = D3D_SRV_DIMENSION.D3D_SRV_DIMENSION_TEXTURE2D,
            };
            view.Texture2D.MipLevels = 1;
            ID3D11ShaderResourceView* srv = null;
            if(device->CreateShaderResourceView((ID3D11Resource*)texture, &view, &srv).SUCCEEDED) sceneSrv = srv;
            return sceneSrv;
        }

        private ID3D11Buffer* Buffer(uint size, D3D11_BIND_FLAG binding) {
            D3D11_BUFFER_DESC desc = new() {
                ByteWidth = size, Usage = D3D11_USAGE.D3D11_USAGE_DYNAMIC, BindFlags = (uint)binding,
                CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_WRITE,
            };
            ID3D11Buffer* result = null;
            Check(device->CreateBuffer(&desc, null, &result), "create preview buffer");
            return result;
        }

        private void Write(ID3D11Buffer* buffer, void* data, int length) {
            D3D11_MAPPED_SUBRESOURCE map;
            Check(commands->Map((ID3D11Resource*)buffer, 0, D3D11_MAP.D3D11_MAP_WRITE_DISCARD, 0, &map), "map preview buffer");
            try { System.Buffer.MemoryCopy(data, map.pData, length, length); }
            finally { commands->Unmap((ID3D11Resource*)buffer, 0); }
        }

        private void InitializeTargets() {
            ID3D11Texture2D* texture = null;
            try {
                var desc = new D3D11_TEXTURE2D_DESC {
                    Width = TargetSize, Height = TargetSize, MipLevels = 1, ArraySize = 1,
                    Format = DXGI_FORMAT_R8G8B8A8_UNORM, SampleDesc = new DXGI_SAMPLE_DESC(1, 0),
                    Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT, BindFlags = (uint)(D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE),
                };
                Check(device->CreateTexture2D(&desc, null, &texture), "create ghost colour texture");
                ID3D11RenderTargetView* rtv;
                Check(device->CreateRenderTargetView((ID3D11Resource*)texture, null, &rtv), "create ghost colour target");
                colour = rtv;
                ID3D11ShaderResourceView* srv;
                Check(device->CreateShaderResourceView((ID3D11Resource*)texture, null, &srv), "create ghost colour view");
                colourSrv = srv;
                Release(ref texture);

                desc.Format = DXGI_FORMAT_D32_FLOAT;
                desc.BindFlags = (uint)D3D11_BIND_DEPTH_STENCIL;
                Check(device->CreateTexture2D(&desc, null, &texture), "create ghost depth texture");
                ID3D11DepthStencilView* dsv;
                Check(device->CreateDepthStencilView((ID3D11Resource*)texture, null, &dsv), "create ghost depth target");
                depth = dsv;
            } finally { Release(ref texture); }
        }

        private void InitializeStates() {
            var rasterDesc = new D3D11_RASTERIZER_DESC {
                FillMode = D3D11_FILL_MODE.D3D11_FILL_SOLID, CullMode = D3D11_CULL_MODE.D3D11_CULL_NONE, DepthClipEnable = true,
            };
            ID3D11RasterizerState* rs;
            Check(device->CreateRasterizerState(&rasterDesc, &rs), "create ghost raster state");
            raster = rs;
            forwardDepth = DepthState(D3D11_COMPARISON_FUNC.D3D11_COMPARISON_LESS_EQUAL);
            reverseDepth = DepthState(D3D11_COMPARISON_FUNC.D3D11_COMPARISON_GREATER_EQUAL);

            var blend = new D3D11_BLEND_DESC();
            blend.RenderTarget[0] = new D3D11_RENDER_TARGET_BLEND_DESC {
                BlendEnable = true, SrcBlend = D3D11_BLEND.D3D11_BLEND_SRC_ALPHA, DestBlend = D3D11_BLEND.D3D11_BLEND_INV_SRC_ALPHA,
                BlendOp = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD, SrcBlendAlpha = D3D11_BLEND.D3D11_BLEND_ONE,
                DestBlendAlpha = D3D11_BLEND.D3D11_BLEND_INV_SRC_ALPHA, BlendOpAlpha = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD, RenderTargetWriteMask = 15,
            };
            ID3D11BlendState* bs;
            Check(device->CreateBlendState(&blend, &bs), "create ghost blend state");
            alpha = bs;

            var sd = new D3D11_SAMPLER_DESC {
                Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT, AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP, AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                ComparisonFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_NEVER, MaxLOD = 0,
            };
            ID3D11SamplerState* ss;
            Check(device->CreateSamplerState(&sd, &ss), "create ghost sampler");
            sampler = ss;
        }

        private ID3D11DepthStencilState* DepthState(D3D11_COMPARISON_FUNC comparison) {
            var op = new D3D11_DEPTH_STENCILOP_DESC {
                StencilFailOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_KEEP, StencilDepthFailOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_KEEP,
                StencilPassOp = D3D11_STENCIL_OP.D3D11_STENCIL_OP_KEEP, StencilFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_ALWAYS,
            };
            var desc = new D3D11_DEPTH_STENCIL_DESC {
                DepthEnable = true, DepthWriteMask = D3D11_DEPTH_WRITE_MASK.D3D11_DEPTH_WRITE_MASK_ALL,
                DepthFunc = comparison, FrontFace = op, BackFace = op,
            };
            ID3D11DepthStencilState* state;
            Check(device->CreateDepthStencilState(&desc, &state), "create ghost depth state");
            return state;
        }

        private static byte[] ShaderBytes(string entry) {
            using var stream = typeof(NativeGhostGpu).Assembly.GetManifestResourceStream($"GrabbySlappy.Preview.{entry}.cso")
                ?? throw new InvalidOperationException($"Missing preview shader {entry}");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }

        private void InitializeShaders() {
            ID3D11VertexShader* vs;
            var mesh = ShaderBytes("MeshVS");
            fixed(byte* blob = mesh) {
                Check(device->CreateVertexShader(blob, (nuint)mesh.Length, null, &vs), "create ghost vertex shader");
                meshVs = vs;

                fixed(byte* position = "POSITION\0"u8, opacity = "OPACITY\0"u8) {
                    var elements = stackalloc D3D11_INPUT_ELEMENT_DESC[] {
                        new() { SemanticName = (sbyte*)position, Format = DXGI_FORMAT_R32G32B32_FLOAT },
                        new() { SemanticName = (sbyte*)position, SemanticIndex = 1, Format = DXGI_FORMAT_R32G32B32_FLOAT, AlignedByteOffset = 12 },
                        new() { SemanticName = (sbyte*)opacity, Format = DXGI_FORMAT_R32_FLOAT, AlignedByteOffset = 24 },
                    };
                    ID3D11InputLayout* input;
                    Check(device->CreateInputLayout(elements, 3, blob, (nuint)mesh.Length, &input), "create ghost input layout");
                    layout = input;
                }
            }
            var posed = ShaderBytes("SkinVS");
            fixed(byte* blob = posed) {
                Check(device->CreateVertexShader(blob, (nuint)posed.Length, null, &vs), "create ghost skin vertex shader");
                skinVs = vs;
                fixed(byte* position = "POSITION\0"u8, slots = "BLENDINDICES\0"u8, weight = "BLENDWEIGHT\0"u8, cut = "TEXCOORD\0"u8) {
                    // (GhostSkinVertex, twice over: the point's rest place, 8 bones, 8 weights - then the cut and opacity)
                    var elements = stackalloc D3D11_INPUT_ELEMENT_DESC[11];
                    var n = 0;
                    for(var end = 0u; end < 2; end++) {
                        var at = end * 52;
                        elements[n++] = new() { SemanticName = (sbyte*)position, SemanticIndex = end, Format = DXGI_FORMAT_R32G32B32_FLOAT, AlignedByteOffset = at };
                        elements[n++] = new() { SemanticName = (sbyte*)slots, SemanticIndex = end * 2, Format = DXGI_FORMAT_R8G8B8A8_UINT, AlignedByteOffset = at + 12 };
                        elements[n++] = new() { SemanticName = (sbyte*)slots, SemanticIndex = end * 2 + 1, Format = DXGI_FORMAT_R8G8B8A8_UINT, AlignedByteOffset = at + 16 };
                        elements[n++] = new() { SemanticName = (sbyte*)weight, SemanticIndex = end * 2, Format = DXGI_FORMAT_R32G32B32A32_FLOAT, AlignedByteOffset = at + 20 };
                        elements[n++] = new() { SemanticName = (sbyte*)weight, SemanticIndex = end * 2 + 1, Format = DXGI_FORMAT_R32G32B32A32_FLOAT, AlignedByteOffset = at + 36 };
                    }
                    elements[n++] = new() { SemanticName = (sbyte*)cut, Format = DXGI_FORMAT_R32G32_FLOAT, AlignedByteOffset = 104 };
                    ID3D11InputLayout* input;
                    Check(device->CreateInputLayout(elements, (uint)n, blob, (nuint)posed.Length, &input), "create ghost skin layout");
                    skinLayout = input;
                }
            }
            var composite = ShaderBytes("CompositeVS");
            fixed(byte* blob = composite)
                Check(device->CreateVertexShader(blob, (nuint)composite.Length, null, &vs), "create ghost composite vertex shader");
            compositeVs = vs;
            meshPs = PixelShader("MeshPS");
            compositePs = PixelShader("CompositePS");
        }

        private ID3D11PixelShader* PixelShader(string entry) {
            var code = ShaderBytes(entry);
            ID3D11PixelShader* ps;
            fixed(byte* blob = code)
                Check(device->CreatePixelShader(blob, (nuint)code.Length, null, &ps), "create ghost pixel shader");
            return ps;
        }

        private static void Check(HRESULT hr, string action) {
            if(hr.FAILED) throw new InvalidOperationException($"Couldn't {action} (0x{hr.Value:X8}).");
        }

        private static void Release<T>(ref T* value) where T : unmanaged {
            if(value == null) return;
            ((IUnknown*)value)->Release();
            value = null;
        }

        public void Dispose() {
            DisposeSmoke();
            Release(ref commands);
            Release(ref cachedBackView);
            cachedBackbuffer = null;
            Release(ref sampler); Release(ref alpha); Release(ref raster);
            Release(ref reverseDepth); Release(ref forwardDepth);
            Release(ref sceneSrv); Release(ref depth); Release(ref colourSrv); Release(ref colour);
            Release(ref constants); Release(ref indices); Release(ref vertices);
            Release(ref skinBones); Release(ref skinIndices); Release(ref skinVertices); Release(ref skinLayout); Release(ref skinVs);
            Release(ref layout); Release(ref compositePs); Release(ref compositeVs); Release(ref meshPs); Release(ref meshVs);
            Release(ref device);
        }
    }
}
