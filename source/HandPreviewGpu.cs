using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D11_BIND_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private sealed unsafe class NativeGhostGpu : IDisposable {
        private const int TargetSize = 384;
        private const int MeshLimit = 72_000;
        private ID3D11Device* device;
        private ID3D11DeviceContext* commands;
        private ID3D11VertexShader* meshVs, compositeVs;
        private ID3D11PixelShader* meshPs, compositePs;
        private ID3D11InputLayout* layout;
        private ID3D11Buffer* vertices, indices, constants;
        private ID3D11RenderTargetView* colour;
        private ID3D11ShaderResourceView* colourSrv, sceneSrv;
        private ID3D11DepthStencilView* depth;
        private ID3D11DepthStencilState* forwardDepth, reverseDepth;
        private ID3D11RasterizerState* raster;
        private ID3D11BlendState* alpha;
        private ID3D11SamplerState* sampler;
        private ID3D11Texture2D* lastSceneDepth;
        private NativeGhostGeometry? uploaded;
        private MeshVertex[] morph = Array.Empty<MeshVertex>();
        private long morphStart;
        private Vector3 morphMin, morphMax;
        public bool HasSceneDepth { get; private set; }

        [StructLayout(LayoutKind.Sequential)]
        private readonly record struct MeshVertex(Vector3 From, Vector3 To, float Opacity);

        [StructLayout(LayoutKind.Sequential)]
        private struct FrameConstants {
            public Matrix4x4 ViewProjection;
            public Vector4 AnchorBlend, Crop, SceneUv, Style, ContactBias, Tint;
        }

        public NativeGhostGpu(ID3D11DeviceContext* immediate) {
            try {
                ID3D11Device* dev = null;
                immediate->GetDevice(&dev);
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
                InitializeTargets();
            } catch {
                Dispose();
                throw;
            }
        }

        public bool Draw(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth,
            uint sceneWidth, uint sceneHeight, NativeGhostFrame frame) {
            var control = GameControl.Instance();
            if(control == null || !CameraPosition(out var camera)) return false;
            Matrix4x4 matrix = control->ViewProjectionMatrix;
            var geometry = frame.Geometry;
            if(geometry.Vertices.Length > MeshLimit || geometry.Indices.Length > MeshLimit) return false;
            D3D11_TEXTURE2D_DESC back;
            backbuffer->GetDesc(&back);
            if(back.Width == 0 || back.Height == 0 || back.SampleDesc.Count != 1) return false;
            var screen = new Vector2(back.Width, back.Height);
            var now = Environment.TickCount64;
            var t = BlendAt(now);
            var newMesh = !ReferenceEquals(geometry, uploaded);
            var compatible = uploaded != null && geometry.Generation == uploaded.Generation &&
                geometry.Vertices.Length == uploaded.Vertices.Length && geometry.Pose.SkinRead == uploaded.Pose.SkinRead;
            var min = geometry.Min;
            var max = geometry.Max;
            if(compatible && (newMesh || t < 1f)) {
                min = Vector3.Min(min, t < 1f ? morphMin : uploaded!.Min);
                max = Vector3.Max(max, t < 1f ? morphMax : uploaded!.Max);
            }
            if(!CropBounds(matrix, frame.Anchor, min, max, screen, out var from, out var size)) return false;
            var near = Vector4.Transform(new Vector4(Vector3.Lerp(camera, frame.Anchor, 0.9f), 1f), matrix);
            var far = Vector4.Transform(new Vector4(Vector3.Lerp(camera, frame.Anchor, 1.1f), 1f), matrix);
            if(near.W <= 0f || far.W <= 0f) return false;
            var reversed = near.Z / near.W > far.Z / far.W;

            ID3D11RenderTargetView* backView = null;
            ID3D11CommandList* list = null;
            try {
                Check(device->CreateRenderTargetView((ID3D11Resource*)backbuffer, null, &backView), "create backbuffer view");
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
                    fixed(MeshVertex* data = morph) Write(vertices, data, morph.Length * sizeof(MeshVertex));
                    fixed(int* data = geometry.Indices) Write(indices, data, geometry.Indices.Length * sizeof(int));
                    morphStart = now;
                    t = 0f;
                }
                var scale = screen / size;
                var centre = (from + size / 2f) / screen;
                var source = GetSceneDepth(sceneDepth, sceneWidth, sceneHeight, out var sceneScale);
                HasSceneDepth = source != null;
                var cb = new FrameConstants {
                    ViewProjection = matrix,
                    AnchorBlend = new Vector4(frame.Anchor, t),
                    Crop = new Vector4(scale.X, scale.Y, (1f - 2f * centre.X) * scale.X, (2f * centre.Y - 1f) * scale.Y),
                    SceneUv = new Vector4(from.X / screen.X * sceneScale.X, from.Y / screen.Y * sceneScale.Y,
                        size.X / screen.X * sceneScale.X / TargetSize, size.Y / screen.Y * sceneScale.Y / TargetSize),
                    Style = new Vector4(frame.Tint.W, source != null ? 1f : 0f, reversed ? 1f : -1f, 0f),
                    // give contact a few millimetres of fade in world space, at any camera distance
                    ContactBias = new Vector4(SafeNormal(camera - frame.Anchor, Vector3.Zero) * 0.004f, 0f),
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
                Viewport(Vector2.Zero, new Vector2(TargetSize));
                commands->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                commands->IASetInputLayout(layout);
                var vertex = vertices;
                var stride = (uint)sizeof(MeshVertex);
                var offset = 0u;
                commands->IASetVertexBuffers(0, 1, &vertex, &stride, &offset);
                commands->IASetIndexBuffer(indices, DXGI_FORMAT_R32_UINT, 0);
                commands->VSSetShader(meshVs, null, 0);
                commands->PSSetShader(meshPs, null, 0);
                var cbBuffer = constants;
                commands->VSSetConstantBuffers(0, 1, &cbBuffer);
                commands->PSSetConstantBuffers(0, 1, &cbBuffer);
                commands->PSSetShaderResources(0, 1, &source);
                var sample = sampler;
                commands->PSSetSamplers(0, 1, &sample);
                commands->DrawIndexed((uint)geometry.Indices.Length, 0, 0);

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
                uploaded = geometry;
                return true;
            } finally {
                Release(ref list);
                Release(ref backView);
            }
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

        private void InitializeShaders() {
            ID3DBlob* blob = null;
            try {
                blob = Compile("MeshVS", "vs_5_0");
                ID3D11VertexShader* vs;
                Check(device->CreateVertexShader(blob->GetBufferPointer(), blob->GetBufferSize(), null, &vs), "create ghost vertex shader");
                meshVs = vs;

                fixed(byte* position = "POSITION\0"u8, opacity = "OPACITY\0"u8) {
                    var elements = stackalloc D3D11_INPUT_ELEMENT_DESC[] {
                        new() { SemanticName = (sbyte*)position, Format = DXGI_FORMAT_R32G32B32_FLOAT },
                        new() { SemanticName = (sbyte*)position, SemanticIndex = 1, Format = DXGI_FORMAT_R32G32B32_FLOAT, AlignedByteOffset = 12 },
                        new() { SemanticName = (sbyte*)opacity, Format = DXGI_FORMAT_R32_FLOAT, AlignedByteOffset = 24 },
                    };
                    ID3D11InputLayout* input;
                    Check(device->CreateInputLayout(elements, 3, blob->GetBufferPointer(), blob->GetBufferSize(), &input), "create ghost input layout");
                    layout = input;
                }

                Release(ref blob);
                blob = Compile("CompositeVS", "vs_5_0");
                Check(device->CreateVertexShader(blob->GetBufferPointer(), blob->GetBufferSize(), null, &vs), "create ghost composite vertex shader");
                compositeVs = vs;
                meshPs = PixelShader("MeshPS");
                compositePs = PixelShader("CompositePS");
            } finally { Release(ref blob); }
        }

        private ID3D11PixelShader* PixelShader(string entry) {
            var code = Compile(entry, "ps_5_0");
            try {
                ID3D11PixelShader* ps;
                Check(device->CreatePixelShader(code->GetBufferPointer(), code->GetBufferSize(), null, &ps), "create ghost pixel shader");
                return ps;
            } finally { Release(ref code); }
        }

        private static ID3DBlob* Compile(string entry, string target) {
            var text = Encoding.UTF8.GetBytes(Shader);
            ID3DBlob* code = null;
            ID3DBlob* error = null;
            try {
                fixed(byte* source = text) {
                    var hr = D3DCompile(source, (nuint)text.Length, null, 0, 0, entry, target, 0, 0, &code, &error);
                    if(hr < 0 || code == null) {
                        var message = error == null ? $"0x{hr:X8}" : Marshal.PtrToStringAnsi((nint)error->GetBufferPointer());
                        Release(ref code);
                        throw new InvalidOperationException($"Hand preview shader {entry}: {message}");
                    }
                }
                return code;
            } finally { Release(ref error); }
        }

        [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern int D3DCompile(void* source, nuint length, string? name, nint defines, nint include,
            string entry, string target, uint flags1, uint flags2, ID3DBlob** code, ID3DBlob** errors);

        private static void Check(HRESULT hr, string action) {
            if(hr.FAILED) throw new InvalidOperationException($"Couldn't {action} (0x{hr.Value:X8}).");
        }

        private static void Release<T>(ref T* value) where T : unmanaged {
            if(value == null) return;
            ((IUnknown*)value)->Release();
            value = null;
        }

        public void Dispose() {
            Release(ref commands);
            Release(ref sampler); Release(ref alpha); Release(ref raster);
            Release(ref reverseDepth); Release(ref forwardDepth);
            Release(ref sceneSrv); Release(ref depth); Release(ref colourSrv); Release(ref colour);
            Release(ref constants); Release(ref indices); Release(ref vertices);
            Release(ref layout); Release(ref compositePs); Release(ref compositeVs); Release(ref meshPs); Release(ref meshVs);
            Release(ref device);
        }

        private const string Shader = """
            cbuffer Frame : register(b0) {
                row_major float4x4 ViewProjection;
                float4 AnchorBlend, Crop, SceneUv, Style, ContactBias, Tint;
            }
            Texture2D<float4> Image : register(t0);
            SamplerState Clamped : register(s0);
            struct MeshOut { float4 Pos : SV_Position; float Opacity : TEXCOORD0; float3 World : TEXCOORD1; };
            MeshOut MeshVS(float3 from : POSITION0, float3 to : POSITION1, float opacity : OPACITY) {
                MeshOut o;
                o.World = lerp(from, to, AnchorBlend.w) + AnchorBlend.xyz;
                o.Pos = mul(float4(o.World, 1), ViewProjection);
                o.Pos.xy = o.Pos.xy * Crop.xy + o.Pos.w * Crop.zw;
                o.Opacity = opacity;
                return o;
            }
            float4 MeshPS(MeshOut i) : SV_Target {
                float visibility = 1;
                if (Style.y != 0) {
                    uint w, h;
                    Image.GetDimensions(w, h);
                    int2 pixel = clamp(int2((SceneUv.xy + i.Pos.xy * SceneUv.zw) * float2(w, h)), int2(0,0), int2(w,h) - 1);
                    float scene = Image.Load(int3(pixel, 0)).r;
                    float4 nearer = mul(float4(i.World + ContactBias.xyz, 1), ViewProjection);
                    float tolerance = 0.0000001;
                    if (nearer.w > 0.00001)
                        tolerance = max(tolerance, (nearer.z / nearer.w - i.Pos.z) * Style.z);
                    float separation = (i.Pos.z - scene) * Style.z;
                    visibility = smoothstep(-tolerance, tolerance * 0.25, separation);
                    if (visibility <= 0.001) discard;
                }
                return float4(Tint.rgb, saturate(i.Opacity) * Style.x * visibility);
            }
            struct ScreenOut { float4 Pos : SV_Position; float2 Uv : TEXCOORD0; };
            ScreenOut CompositeVS(uint id : SV_VertexID) {
                ScreenOut o;
                o.Uv = float2((id << 1) & 2, id & 2);
                o.Pos = float4(o.Uv * float2(2,-2) + float2(-1,1), 0, 1);
                return o;
            }
            float4 CompositePS(ScreenOut i) : SV_Target {
                return Image.Sample(Clamped, i.Uv);
            }
            """;
    }
}
