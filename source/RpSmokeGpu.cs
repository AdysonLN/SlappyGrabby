using System;
using System.Numerics;
using System.Runtime.InteropServices;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D11_BIND_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace GrabbySlappy;

// The props' smoke on the card: drawn where the hand ghosts are - into the finished picture, before the game's own windows -
// with the scene's depth. One draw for all of it.
public sealed partial class Plugin {
    /// <summary>One puff: where (round the anchor), how big, how thick, its turn, which picture, its own number, how stretched, how light.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SmokePuff { public Vector3 At; public float Size, Thick, Turn, Tile, Own, Stretch, Light, Hot, Spare; }   // (Hot: 0 smoke, 1 a flame, 2 its glow, 3 a spark, 4 a pour, 5 a drop of it)

    private sealed record SmokeFrame(SmokePuff[] Puffs, int Count, Vector3 Anchor, float Time, long At, Matrix4x4? Through = null);   // (Through: the camera then)
    private const int SmokeMost = 1400, SmokeAtlas = 1024, SmokeAtlasLevels = 7;
    private static volatile byte[]? smokePictures;   // (every size down, one after another)

    private sealed unsafe partial class NativeGhostGpu {
        private ID3D11VertexShader* smokeVs;
        private ID3D11PixelShader* smokePs;
        private ID3D11InputLayout* smokeLayout;
        private ID3D11Buffer* smokePuffs, smokeConstants;
        private ID3D11ShaderResourceView* smokeAtlas, smokeScene;
        private ID3D11Texture2D* smokeSceneTexture;
        private ID3D11SamplerState* smokeSampler;
        private (uint W, uint H, DXGI_FORMAT Format) smokeSceneOf;

        [StructLayout(LayoutKind.Sequential)]
        private struct SmokeConstants { public Matrix4x4 ViewProjection; public Vector4 Anchor, Right, Up, Depth, Screen; }

        public Action<Matrix4x4?, Matrix4x4>? Seen;
        public bool DrawSmoke(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, uint sceneWidth, uint sceneHeight, SmokeFrame frame) {
            var control = GameControl.Instance();
            if(control == null) return false;
            Seen?.Invoke(frame.Through, control->ViewProjectionMatrix);
            return DrawSmokeFrom(immediate, backbuffer, sceneDepth, sceneWidth, sceneHeight, frame, frame.Through ?? control->ViewProjectionMatrix);
        }

        internal bool DrawSmokeFrom(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, uint sceneWidth, uint sceneHeight, SmokeFrame frame, Matrix4x4 matrix) {
            if(frame.Count <= 0 || frame.Count > SmokeMost || smokePictures is not { } pictures) return false;
            D3D11_TEXTURE2D_DESC back;
            backbuffer->GetDesc(&back);
            if(back.SampleDesc.Count != 1 || back.Width == 0 || back.Height == 0) return false;
            if(smokeVs == null) InitializeSmoke(pictures);
            // (how far something is, from its depth: z / w is a + b / w)
            var right = SafeNormal(new Vector3(matrix.M11, matrix.M21, matrix.M31), Vector3.UnitX);
            var up = SafeNormal(new Vector3(matrix.M12, matrix.M22, matrix.M32), Vector3.UnitY);
            var ahead = SafeNormal(new Vector3(matrix.M14, matrix.M24, matrix.M34), Vector3.UnitZ);
            var here = Vector4.Transform(new Vector4(frame.Anchor, 1), matrix);
            var one = Vector4.Transform(new Vector4(frame.Anchor + ahead * (1 - here.W), 1), matrix);
            var two = Vector4.Transform(new Vector4(frame.Anchor + ahead * (4 - here.W), 1), matrix);
            if(one.W <= .01f || two.W <= .01f || MathF.Abs(one.W - two.W) < .01f) return false;
            var b = (one.Z / one.W - two.Z / two.W) / (1 / one.W - 1 / two.W);
            var a = one.Z / one.W - b / one.W;
            if(!float.IsFinite(a + b)) return false;

            if(cachedBackbuffer != backbuffer || cachedBackView == null) {
                Release(ref cachedBackView);
                ID3D11RenderTargetView* view = null;
                Check(device->CreateRenderTargetView((ID3D11Resource*)backbuffer, null, &view), "create backbuffer view");
                cachedBackView = view;
                cachedBackbuffer = backbuffer;
            }
            // (a copy of the whole screen: only for what's as light as that - not a flame, its glow, a spark)
            var small = SmokeTakesLight(frame.Puffs.AsSpan(0, frame.Count)) && SmokeScene(back);
            var source = GetSceneDepth(sceneDepth, sceneWidth, sceneHeight, out var scale);
            uint depthWide = 1, depthHigh = 1;
            if(source != null) { D3D11_TEXTURE2D_DESC d; sceneDepth->GetDesc(&d); (depthWide, depthHigh) = (d.Width, d.Height); }
            ID3D11CommandList* list = null;
            try {
                if(small) {
                    commands->CopySubresourceRegion((ID3D11Resource*)smokeSceneTexture, 0, 0, 0, 0, (ID3D11Resource*)backbuffer, 0, null);
                    commands->GenerateMips(smokeScene);
                }
                fixed(SmokePuff* data = frame.Puffs) Write(smokePuffs, data, frame.Count * sizeof(SmokePuff));
                var cb = new SmokeConstants {
                    ViewProjection = matrix, Anchor = new Vector4(frame.Anchor, frame.Time), Right = new Vector4(right, 0), Up = new Vector4(up, 0),
                    Depth = new Vector4(a, b, source != null ? 1 : 0, .8f),
                    Screen = new Vector4(small ? 1f / back.Width : 0, 1f / back.Height, depthWide * scale.X / back.Width, depthHigh * scale.Y / back.Height),
                };
                Write(smokeConstants, &cb, sizeof(SmokeConstants));
                var target = cachedBackView;
                commands->OMSetRenderTargets(1, &target, null);
                commands->OMSetDepthStencilState(null, 0);
                commands->OMSetBlendState(alpha, null, uint.MaxValue);
                commands->RSSetState(raster);
                Viewport(Vector2.Zero, new Vector2(back.Width, back.Height));
                commands->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                commands->IASetInputLayout(smokeLayout);
                var buffer = smokePuffs;
                uint stride = (uint)sizeof(SmokePuff), offset = 0;
                commands->IASetVertexBuffers(0, 1, &buffer, &stride, &offset);
                commands->VSSetShader(smokeVs, null, 0);
                commands->PSSetShader(smokePs, null, 0);
                var constant = smokeConstants;
                commands->VSSetConstantBuffers(0, 1, &constant);
                commands->PSSetConstantBuffers(0, 1, &constant);
                var views = stackalloc ID3D11ShaderResourceView*[] { smokeAtlas, source, small ? smokeScene : null };
                commands->VSSetShaderResources(0, 3, views);
                commands->PSSetShaderResources(0, 3, views);
                var sample = smokeSampler;
                commands->VSSetSamplers(0, 1, &sample);
                commands->PSSetSamplers(0, 1, &sample);
                commands->DrawInstanced(6, (uint)frame.Count, 0, 0);
                Check(commands->FinishCommandList(false, &list), "finish smoke commands");
                immediate->ExecuteCommandList(list, true);
                return true;
            } finally { Release(ref list); }
        }

        internal static bool SmokeTakesLight(ReadOnlySpan<SmokePuff> puffs) {
            foreach(ref readonly var puff in puffs) if(puff.Hot is < .5f or > 3.5f) return true;
            return false;
        }

        /// <summary>Room for the picture so far, and every size of it down: how light it is somewhere.</summary>
        private bool SmokeScene(in D3D11_TEXTURE2D_DESC back) {
            if(smokeScene != null && smokeSceneOf == (back.Width, back.Height, back.Format)) return true;
            if(smokeSceneOf == (back.Width, back.Height, back.Format)) return false;   // (tried: not with this one)
            Release(ref smokeScene);
            Release(ref smokeSceneTexture);
            smokeSceneOf = (back.Width, back.Height, back.Format);
            var desc = new D3D11_TEXTURE2D_DESC {
                Width = back.Width, Height = back.Height, MipLevels = 0, ArraySize = 1, Format = back.Format, SampleDesc = new DXGI_SAMPLE_DESC(1, 0),
                Usage = D3D11_USAGE.D3D11_USAGE_DEFAULT, BindFlags = (uint)(D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE), MiscFlags = (uint)D3D11_RESOURCE_MISC_FLAG.D3D11_RESOURCE_MISC_GENERATE_MIPS,
            };
            ID3D11Texture2D* texture = null;
            if(device->CreateTexture2D(&desc, null, &texture).FAILED) return false;
            ID3D11ShaderResourceView* view = null;
            if(device->CreateShaderResourceView((ID3D11Resource*)texture, null, &view).FAILED) { Release(ref texture); return false; }
            smokeSceneTexture = texture;
            smokeScene = view;
            return true;
        }

        /// <summary>The smoke's part made with the rest, if its pictures are here by then: not in the middle of a frame.</summary>
        public void ReadySmoke() { if(smokeVs == null && smokePictures is { } pictures) InitializeSmoke(pictures); }

        private void InitializeSmoke(byte[] pictures) {
            var code = ShaderBytes("SmokeVS");
            fixed(byte* blob = code) {
                ID3D11VertexShader* vs;
                Check(device->CreateVertexShader(blob, (nuint)code.Length, null, &vs), "create smoke vertex shader");
                fixed(byte* position = "POSITION\0"u8, other = "TEXCOORD\0"u8) {
                    const D3D11_INPUT_CLASSIFICATION each = D3D11_INPUT_CLASSIFICATION.D3D11_INPUT_PER_INSTANCE_DATA;
                    var elements = stackalloc D3D11_INPUT_ELEMENT_DESC[] {
                        new() { SemanticName = (sbyte*)position, Format = DXGI_FORMAT_R32G32B32_FLOAT, InputSlotClass = each, InstanceDataStepRate = 1 },
                        new() { SemanticName = (sbyte*)other, Format = DXGI_FORMAT_R32_FLOAT, AlignedByteOffset = 12, InputSlotClass = each, InstanceDataStepRate = 1 },
                        new() { SemanticName = (sbyte*)other, SemanticIndex = 1, Format = DXGI_FORMAT_R32G32B32A32_FLOAT, AlignedByteOffset = 16, InputSlotClass = each, InstanceDataStepRate = 1 },
                        new() { SemanticName = (sbyte*)other, SemanticIndex = 2, Format = DXGI_FORMAT_R32G32B32A32_FLOAT, AlignedByteOffset = 32, InputSlotClass = each, InstanceDataStepRate = 1 },
                    };
                    ID3D11InputLayout* input;
                    Check(device->CreateInputLayout(elements, 4, blob, (nuint)code.Length, &input), "create smoke layout");
                    smokeLayout = input;
                }
                smokePs = PixelShader("SmokePS");
                smokePuffs = Buffer((uint)(SmokeMost * sizeof(SmokePuff)), D3D11_BIND_VERTEX_BUFFER);
                smokeConstants = Buffer((uint)sizeof(SmokeConstants), D3D11_BIND_CONSTANT_BUFFER);
                var levels = stackalloc D3D11_SUBRESOURCE_DATA[SmokeAtlasLevels];
                fixed(byte* data = pictures) {
                    var at = 0;
                    for(var l = 0; l < SmokeAtlasLevels; l++) { var size = SmokeAtlas >> l; levels[l] = new() { pSysMem = data + at, SysMemPitch = (uint)size }; at += size * size; }
                    if(at > pictures.Length) throw new InvalidOperationException("The smoke's pictures are cut short.");
                    var desc = new D3D11_TEXTURE2D_DESC { Width = SmokeAtlas, Height = SmokeAtlas, MipLevels = SmokeAtlasLevels, ArraySize = 1, Format = DXGI_FORMAT_R8_UNORM,
                        SampleDesc = new DXGI_SAMPLE_DESC(1, 0), Usage = D3D11_USAGE.D3D11_USAGE_IMMUTABLE, BindFlags = (uint)D3D11_BIND_SHADER_RESOURCE };
                    ID3D11Texture2D* texture = null;
                    Check(device->CreateTexture2D(&desc, levels, &texture), "create smoke pictures");
                    try {
                        ID3D11ShaderResourceView* view;
                        Check(device->CreateShaderResourceView((ID3D11Resource*)texture, null, &view), "create smoke picture view");
                        smokeAtlas = view;
                    } finally { Release(ref texture); }
                }
                var sd = new D3D11_SAMPLER_DESC { Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_MIP_LINEAR, AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                    AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP, AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                    ComparisonFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_NEVER, MaxLOD = float.MaxValue };
                ID3D11SamplerState* ss;
                Check(device->CreateSamplerState(&sd, &ss), "create smoke sampler");
                smokeSampler = ss;
                smokeVs = vs;   // (last: all of it's there)
            }
        }

        private void DisposeSmoke() {
            Release(ref smokeSampler); Release(ref smokeScene); Release(ref smokeSceneTexture); Release(ref smokeAtlas); Release(ref smokeConstants);
            Release(ref smokePuffs); Release(ref smokeLayout); Release(ref smokePs); Release(ref smokeVs);
            smokeSceneOf = default;
        }
    }
}
