using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Aftertouch.Render;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D11_BIND_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace GrabbySlappy;
using D3D = Aftertouch.Render.D3D;

// Drawn into the game's picture by us alone, where the smoke is and right after it: a drink on its way down (RpPour.cs), and what a
// few of them do to your own screen (RpMood.cs). Shaders in RpShaders; the saving of the game's state is Aftertouch's own source.
public sealed partial class Plugin {
    /// <summary>A stream's pieces, its drops, where it lands. The smoke's own layout (RpShaders/Liquid.hlsl says what's in it).</summary>
    private sealed record LiquidFrame(SmokePuff[] Bits, int Count, Vector3 Anchor, float Time, long At, Matrix4x4? Through = null);
    /// <summary>Focus: metres to whoever's looked at. Shut: the lids. Calm: how much of the moving about is left out.</summary>
    private sealed record MoodFrame(float Drunk, float High, float Time, float Focus, float Shut, float Calm, Vector3 Near, long At);
    private LiquidFrame? liquidFrame;
    private MoodFrame? moodFrame;
    private LiquidFrame? LiquidNow => Volatile.Read(ref liquidFrame);
    private MoodFrame? MoodNow => Volatile.Read(ref moodFrame);
    private const int LiquidMost = 900;

    private sealed unsafe class RpScreenGpu : IDisposable {
        private ID3D11Device* device;
        private ID3D11DeviceContext1* context;
        private ID3D11DeviceContext* contextOf;
        private ID3D11Texture2D* targetOf, depthOf;
        private ID3D11RenderTargetView* targetView;
        private ID3D11ShaderResourceView* depthView;
        private ID3D11VertexShader* liquidVs, moodVs;
        private ID3D11PixelShader* liquidPs, moodPs;
        private ID3D11InputLayout* layout;
        private ID3D11Buffer* sprites, liquidValues, moodValues;
        private ID3D11ShaderResourceView* noise, picture, last;
        private ID3D11Texture2D* pictureTexture, lastTexture;
        private (uint Width, uint Height, DXGI_FORMAT Format) pictureOf;
        private ID3D11RasterizerState* raster;
        private ID3D11BlendState* alpha, over;
        private ID3D11DepthStencilState* noDepth;
        private ID3D11SamplerState* sampler;
        private bool had;

        [StructLayout(LayoutKind.Sequential)] private struct LiquidValues { public Matrix4x4 ViewProjection; public Vector4 Anchor, Right, Up, Depth, Screen; }
        [StructLayout(LayoutKind.Sequential)] private struct MoodValues { public float Drunk, High, Time, Focus; public Vector4 Depth; public Vector2 Size, Texels; public float Shut, Had, Calm, Pad; }

        /// <summary>(On any thread: only the device is used.)</summary>
        public RpScreenGpu(ID3D11Device* on) {
            on->AddRef();
            device = on;
            try {
                MakeShaders();
                MakeNoise();
                raster = D3D.BothSides(on);
                alpha = D3D.AlphaBlend(on);
                noDepth = D3D.DepthState(on, false, D3D11_COMPARISON_FUNC.D3D11_COMPARISON_ALWAYS);
                var solid = new D3D11_BLEND_DESC();
                solid.RenderTarget[0] = new D3D11_RENDER_TARGET_BLEND_DESC { SrcBlend = D3D11_BLEND.D3D11_BLEND_ONE, DestBlend = D3D11_BLEND.D3D11_BLEND_ZERO, BlendOp = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD,
                    SrcBlendAlpha = D3D11_BLEND.D3D11_BLEND_ONE, DestBlendAlpha = D3D11_BLEND.D3D11_BLEND_ZERO, BlendOpAlpha = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD, RenderTargetWriteMask = 7 };
                ID3D11BlendState* state;
                D3D.Check(on->CreateBlendState(&solid, &state), "create the screen's blend state");
                over = state;
                liquidValues = D3D.Constants(on, sizeof(LiquidValues));
                moodValues = D3D.Constants(on, sizeof(MoodValues));
                var desc = new D3D11_BUFFER_DESC { ByteWidth = (uint)(LiquidMost * sizeof(SmokePuff)), Usage = D3D11_USAGE.D3D11_USAGE_DYNAMIC, BindFlags = (uint)D3D11_BIND_VERTEX_BUFFER, CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_WRITE };
                ID3D11Buffer* buffer;
                D3D.Check(on->CreateBuffer(&desc, null, &buffer), "create the liquid's buffer");
                sprites = buffer;
            } catch { Dispose(); throw; }
        }

        /// <summary>The one, then the other over it. False: neither.</summary>
        public bool Draw(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, LiquidFrame? liquid, MoodFrame? mood, Matrix4x4 now) {
            if(device == null || liquid == null && mood == null) return false;
            D3D11_TEXTURE2D_DESC back;
            backbuffer->GetDesc(&back);
            if(back.Width == 0 || back.Height == 0 || back.SampleDesc.Count != 1 || !MakePicture(back)) return false;
            var target = Target(backbuffer);
            var scene = SceneDepth(sceneDepth, out var sceneTexture);
            var screen = new Vector2(back.Width, back.Height);
            var texels = new Vector2(sceneSize.X > 0 ? MathF.Min(sceneSize.X, sceneTexture.X) : sceneTexture.X, sceneSize.Y > 0 ? MathF.Min(sceneSize.Y, sceneTexture.Y) : sceneTexture.Y) / screen;
            var c = Context(immediate);
            SavedState.Take(c, out var saved);
            var textures = SavedTextures.Take(c);
            ID3D11ShaderResourceView* fourth = null;
            c->PSGetShaderResources(3, 1, &fourth);
            var drew = false;
            try {
                saved.ClearInterfering(c);
                c->OMSetDepthStencilState(noDepth, 0);
                c->RSSetState(raster);
                var viewport = new D3D11_VIEWPORT(0, 0, screen.X, screen.Y, 0, 1);
                c->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                var sample = sampler;
                c->VSSetSamplers(0, 1, &sample);
                c->PSSetSamplers(0, 1, &sample);
                if(liquid is { Count: > 0 } && Distance(liquid.Through ?? now, liquid.Anchor, out var a, out var b)) {
                    c->RSSetViewports(1, &viewport);
                    Pour((ID3D11DeviceContext*)c, backbuffer, target, scene, liquid, liquid.Through ?? now, new Vector4(a, b, scene != null ? 1 : 0, 0), screen, texels);
                    drew = true;
                }
                if(mood != null && Distance(now, mood.Near, out a, out b)) {
                    c->RSSetViewports(1, &viewport);
                    Mood((ID3D11DeviceContext*)c, backbuffer, target, scene, mood, new Vector4(a, b, scene != null ? 1 : 0, 0), screen, texels, back);
                    drew = true;
                } else had = false;
            } finally {
                Unbind((ID3D11DeviceContext*)c);
                saved.Restore(c);
                textures.Restore(c);
                c->PSSetShaderResources(3, 1, &fourth);
                D3D.Release(ref fourth);
            }
            return drew;
        }

        // ---- the game's own things, seen: kept from frame to frame (as Aftertouch's GameViews does)
        private static readonly Guid Context1 = new("bb2c6faa-b5fb-4082-8e6b-388b8cfa90e1");
        private ID3D11DeviceContext1* Context(ID3D11DeviceContext* immediate) {
            if(contextOf == immediate) return context;
            D3D.Release(ref context);
            contextOf = null;
            ID3D11DeviceContext1* c;
            var iid = Context1;
            D3D.Check(immediate->QueryInterface(&iid, (void**)&c), "get D3D 11.1");
            contextOf = immediate;
            return context = c;
        }
        private ID3D11RenderTargetView* Target(ID3D11Texture2D* texture) {
            if(texture == targetOf) return targetView;
            D3D.Release(ref targetView);
            targetOf = null;
            ID3D11RenderTargetView* view;
            D3D.Check(device->CreateRenderTargetView((ID3D11Resource*)texture, null, &view), "create a view of the backbuffer");
            targetOf = texture;
            return targetView = view;
        }
        private ID3D11ShaderResourceView* SceneDepth(ID3D11Texture2D* texture, out Vector2 size) {
            size = default;
            if(texture == null) return null;
            D3D11_TEXTURE2D_DESC desc;
            texture->GetDesc(&desc);
            size = new Vector2(desc.Width, desc.Height);
            if(texture == depthOf) return depthView;
            D3D.Release(ref depthView);
            depthOf = null;
            var format = desc.Format switch {
                DXGI_FORMAT_R32_TYPELESS => DXGI_FORMAT_R32_FLOAT, DXGI_FORMAT_R24G8_TYPELESS => DXGI_FORMAT_R24_UNORM_X8_TYPELESS,
                DXGI_FORMAT_R32G8X24_TYPELESS => DXGI_FORMAT_R32_FLOAT_X8X24_TYPELESS, DXGI_FORMAT_R16_TYPELESS => DXGI_FORMAT_R16_UNORM, _ => DXGI_FORMAT_UNKNOWN,
            };
            if(format == DXGI_FORMAT_UNKNOWN || desc.SampleDesc.Count != 1 || (desc.BindFlags & (uint)D3D11_BIND_SHADER_RESOURCE) == 0) return null;
            var view = new D3D11_SHADER_RESOURCE_VIEW_DESC { Format = format, ViewDimension = D3D_SRV_DIMENSION.D3D_SRV_DIMENSION_TEXTURE2D };
            view.Texture2D.MipLevels = 1;
            ID3D11ShaderResourceView* made;
            if(device->CreateShaderResourceView((ID3D11Resource*)texture, &view, &made).FAILED) return null;
            depthOf = texture;
            return depthView = made;
        }

        private void Copy(ID3D11DeviceContext* c, ID3D11Texture2D* backbuffer) {
            c->OMSetRenderTargets(0, null, null);
            c->CopySubresourceRegion((ID3D11Resource*)pictureTexture, 0, 0, 0, 0, (ID3D11Resource*)backbuffer, 0, null);
            c->GenerateMips(picture);
        }

        private static void Unbind(ID3D11DeviceContext* c) {
            var none = stackalloc ID3D11ShaderResourceView*[4];
            none[0] = none[1] = none[2] = none[3] = null;
            c->VSSetShaderResources(0, 3, none);
            c->PSSetShaderResources(0, 4, none);
        }

        private void Views(ID3D11DeviceContext* c, ID3D11ShaderResourceView* scene, ID3D11ShaderResourceView* before) {
            var views = stackalloc ID3D11ShaderResourceView*[] { noise, scene, picture, before };
            c->VSSetShaderResources(0, 3, views);
            c->PSSetShaderResources(0, 4, views);
        }

        private void Pour(ID3D11DeviceContext* c, ID3D11Texture2D* backbuffer, ID3D11RenderTargetView* target, ID3D11ShaderResourceView* scene, LiquidFrame frame, Matrix4x4 m, Vector4 depth, Vector2 screen, Vector2 texels) {
            Copy(c, backbuffer);
            static Vector3 Way(Vector3 v, Vector3 or) => v.Length() is > 1e-6f and var l ? v / l : or;
            var values = new LiquidValues { ViewProjection = m, Anchor = new(frame.Anchor, frame.Time), Right = new(Way(new(m.M11, m.M21, m.M31), Vector3.UnitX), 0), Up = new(Way(new(m.M12, m.M22, m.M32), Vector3.UnitY), 0),
                Depth = depth, Screen = new(1, screen.Y, texels.X, texels.Y) };
            D3D.Write(c, liquidValues, &values, sizeof(LiquidValues));
            fixed(SmokePuff* data = frame.Bits) D3D.Write(c, sprites, data, frame.Count * sizeof(SmokePuff));
            c->OMSetRenderTargets(1, &target, null);
            c->OMSetBlendState(alpha, null, uint.MaxValue);
            c->IASetInputLayout(layout);
            var buffer = sprites;
            uint stride = (uint)sizeof(SmokePuff), offset = 0;
            c->IASetVertexBuffers(0, 1, &buffer, &stride, &offset);
            buffer = liquidValues;
            c->VSSetConstantBuffers(0, 1, &buffer);
            c->PSSetConstantBuffers(0, 1, &buffer);
            c->VSSetShader(liquidVs, null, 0);
            c->PSSetShader(liquidPs, null, 0);
            Views(c, scene, null);
            c->DrawInstanced(6, (uint)frame.Count, 0, 0);
            Unbind(c);
        }

        private void Mood(ID3D11DeviceContext* c, ID3D11Texture2D* backbuffer, ID3D11RenderTargetView* target, ID3D11ShaderResourceView* scene, MoodFrame mood, Vector4 depth, Vector2 screen, Vector2 texels, in D3D11_TEXTURE2D_DESC back) {
            Copy(c, backbuffer);
            var trails = mood.High > .001f && mood.Calm < 1 && last != null;
            var values = new MoodValues { Drunk = mood.Drunk, High = mood.High, Time = mood.Time, Focus = mood.Focus, Depth = depth, Size = screen, Texels = texels, Shut = mood.Shut, Had = trails && had ? 1 : 0, Calm = mood.Calm };
            D3D.Write(c, moodValues, &values, sizeof(MoodValues));
            c->OMSetRenderTargets(1, &target, null);
            c->OMSetBlendState(over, null, uint.MaxValue);
            c->IASetInputLayout(null);
            var buffer = moodValues;
            c->VSSetConstantBuffers(0, 1, &buffer);
            c->PSSetConstantBuffers(0, 1, &buffer);
            c->VSSetShader(moodVs, null, 0);
            c->PSSetShader(moodPs, null, 0);
            Views(c, scene, trails && had ? last : null);
            c->Draw(3, 0);
            Unbind(c);
            had = trails;
            if(!trails) return;
            // (as it came out, half the size: what the next one's trails are made of)
            Copy(c, backbuffer);
            c->CopySubresourceRegion((ID3D11Resource*)lastTexture, 0, 0, 0, 0, (ID3D11Resource*)pictureTexture, 1, null);
        }

        private static bool Distance(in Matrix4x4 m, Vector3 near, out float a, out float b) {
            a = b = 0;
            var ahead = new Vector3(m.M14, m.M24, m.M34);
            ahead = ahead.Length() > 1e-6f ? Vector3.Normalize(ahead) : Vector3.UnitZ;
            var here = Vector4.Transform(new Vector4(near, 1), m);
            Vector4 one = Vector4.Transform(new Vector4(near + ahead * (1 - here.W), 1), m), four = Vector4.Transform(new Vector4(near + ahead * (4 - here.W), 1), m);
            if(!(one.W > .01f && four.W > .01f && MathF.Abs(one.W - four.W) > .01f)) return false;
            b = (one.Z / one.W - four.Z / four.W) / (1 / one.W - 1 / four.W);
            a = one.Z / one.W - b / one.W;
            return float.IsFinite(a + b);
        }

        private bool MakePicture(in D3D11_TEXTURE2D_DESC back) {
            var wanted = (back.Width, back.Height, back.Format);
            if(pictureOf == wanted) return picture != null;
            DropPicture();
            pictureOf = wanted;
            var desc = new D3D11_TEXTURE2D_DESC { Width = back.Width, Height = back.Height, MipLevels = 0, ArraySize = 1, Format = back.Format, SampleDesc = new DXGI_SAMPLE_DESC(1, 0),
                BindFlags = (uint)(D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE), MiscFlags = (uint)D3D11_RESOURCE_MISC_FLAG.D3D11_RESOURCE_MISC_GENERATE_MIPS };
            if(!Make(desc, ref pictureTexture, ref picture)) return false;
            desc.Width = Math.Max(1, back.Width / 2); desc.Height = Math.Max(1, back.Height / 2); desc.MipLevels = 1; desc.MiscFlags = 0; desc.BindFlags = (uint)D3D11_BIND_SHADER_RESOURCE;
            Make(desc, ref lastTexture, ref last);
            return true;
        }
        private bool Make(D3D11_TEXTURE2D_DESC desc, ref ID3D11Texture2D* texture, ref ID3D11ShaderResourceView* view) {
            ID3D11Texture2D* made = null;
            if(device->CreateTexture2D(&desc, null, &made).FAILED) return false;
            ID3D11ShaderResourceView* seen = null;
            if(device->CreateShaderResourceView((ID3D11Resource*)made, null, &seen).FAILED) { D3D.Release(ref made); return false; }
            texture = made;
            view = seen;
            return true;
        }
        private void DropPicture() {
            D3D.Release(ref picture); D3D.Release(ref pictureTexture); D3D.Release(ref last); D3D.Release(ref lastTexture);
            pictureOf = default;
            had = false;
        }

        // (what ripples a stream, and stirs the colours: thirty-two numbers each way, once round again at the edges)
        private void MakeNoise() {
            const int n = 34;
            var pixels = stackalloc byte[n * n];
            for(var y = 0; y < n; y++) for(var x = 0; x < n; x++) {
                var h = unchecked((uint)((x - 1) & 31) * 374761393u + (uint)((y - 1) & 31) * 668265263u);
                h = unchecked((h ^ h >> 13) * 1274126177u);
                pixels[y * n + x] = (byte)((h ^ h >> 16) >> 16 & 255);
            }
            ID3D11Texture2D* texture = null;
            try {
                var data = new D3D11_SUBRESOURCE_DATA { pSysMem = pixels, SysMemPitch = n };
                var desc = new D3D11_TEXTURE2D_DESC { Width = n, Height = n, MipLevels = 1, ArraySize = 1, Format = DXGI_FORMAT_R8_UNORM, SampleDesc = new DXGI_SAMPLE_DESC(1, 0),
                    Usage = D3D11_USAGE.D3D11_USAGE_IMMUTABLE, BindFlags = (uint)D3D11_BIND_SHADER_RESOURCE };
                D3D.Check(device->CreateTexture2D(&desc, &data, &texture), "create the noise");
                ID3D11ShaderResourceView* view;
                D3D.Check(device->CreateShaderResourceView((ID3D11Resource*)texture, null, &view), "create the noise's view");
                noise = view;
            } finally { D3D.Release(ref texture); }
        }

        private void MakeShaders() {
            var code = D3D.Shader("RpLiquidVS");
            fixed(byte* bytes = code, position = "POSITION\0"u8, other = "TEXCOORD\0"u8) {
                ID3D11VertexShader* shader;
                D3D.Check(device->CreateVertexShader(bytes, (nuint)code.Length, null, &shader), "create the liquid's vertex shader");
                liquidVs = shader;
                const D3D11_INPUT_CLASSIFICATION each = D3D11_INPUT_CLASSIFICATION.D3D11_INPUT_PER_INSTANCE_DATA;
                var elements = stackalloc D3D11_INPUT_ELEMENT_DESC[] {
                    new() { SemanticName = (sbyte*)position, Format = DXGI_FORMAT_R32G32B32_FLOAT, InputSlotClass = each, InstanceDataStepRate = 1 },
                    new() { SemanticName = (sbyte*)other, Format = DXGI_FORMAT_R32_FLOAT, AlignedByteOffset = 12, InputSlotClass = each, InstanceDataStepRate = 1 },
                    new() { SemanticName = (sbyte*)other, SemanticIndex = 1, Format = DXGI_FORMAT_R32G32B32A32_FLOAT, AlignedByteOffset = 16, InputSlotClass = each, InstanceDataStepRate = 1 },
                    new() { SemanticName = (sbyte*)other, SemanticIndex = 2, Format = DXGI_FORMAT_R32G32B32A32_FLOAT, AlignedByteOffset = 32, InputSlotClass = each, InstanceDataStepRate = 1 },
                };
                ID3D11InputLayout* input;
                D3D.Check(device->CreateInputLayout(elements, 4, bytes, (nuint)code.Length, &input), "create the liquid's layout");
                layout = input;
            }
            code = D3D.Shader("RpMoodVS");
            fixed(byte* bytes = code) {
                ID3D11VertexShader* shader;
                D3D.Check(device->CreateVertexShader(bytes, (nuint)code.Length, null, &shader), "create the screen's vertex shader");
                moodVs = shader;
            }
            liquidPs = D3D.PixelShader(device, "RpLiquidPS");
            moodPs = D3D.PixelShader(device, "RpMoodPS");
            var desc = new D3D11_SAMPLER_DESC { Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_MIP_LINEAR, AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP, AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP,
                AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP, ComparisonFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_NEVER, MaxLOD = float.MaxValue };
            ID3D11SamplerState* state;
            D3D.Check(device->CreateSamplerState(&desc, &state), "create the screen's sampler");
            sampler = state;
        }

        /// <summary>Before the game makes its pictures anew at another size.</summary>
        public void ReleaseTargets() {
            D3D.Release(ref targetView); D3D.Release(ref depthView);
            targetOf = depthOf = null;
            had = false;
        }

        public void Dispose() {
            if(device == null) return;
            ReleaseTargets();
            D3D.Release(ref context);
            contextOf = null;
            DropPicture();
            D3D.Release(ref noise); D3D.Release(ref sampler); D3D.Release(ref noDepth); D3D.Release(ref alpha); D3D.Release(ref over); D3D.Release(ref raster);
            D3D.Release(ref liquidValues); D3D.Release(ref moodValues); D3D.Release(ref sprites); D3D.Release(ref layout);
            D3D.Release(ref liquidVs); D3D.Release(ref liquidPs); D3D.Release(ref moodVs); D3D.Release(ref moodPs);
            D3D.Release(ref device);
        }
    }
}
