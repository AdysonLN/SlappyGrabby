using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Aftertouch.Render;
using Aftertouch.Scheduler;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using TerraFX.Interop.DirectX;

namespace GrabbySlappy;

// What's drawn into the game's picture - the ghost hands, the highlights, the smoke - by Aftertouch (AdysonLN's engine, a
// submodule: ../Aftertouch). Here: which mesh is on the card, and everything slow made on another thread.
public sealed partial class Plugin {
    private sealed unsafe class NativeGhostGpu : IDisposable {
        /// <summary>A mesh on the card, or on its way there.</summary>
        private sealed class Card(GhostSkinMesh of) {
            public readonly GhostSkinMesh Of = of;
            public readonly LatestJob<SkinnedMesh> Making = new(unwanted => unwanted.Dispose());
            public SkinnedMesh? Mesh;
            public long Used;
        }

        private const int CardsMost = 10;   // (both hands and elbows lit, the preview, a few props)
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
        private ID3D11Device* device;
        private readonly OverlayRenderer overlay;
        private readonly LatestJob<EffectRenderer> makingEffects = new(unwanted => unwanted.Dispose());
        private EffectRenderer? effects;
        private readonly LatestJob<ScreenRenderer> makingScreen = new(unwanted => unwanted.Dispose());
        private ScreenRenderer? screen;
        private readonly LatestJob<DepthProbe> makingProbe = new(unwanted => unwanted.Dispose());
        private DepthProbe? probe;
        private readonly LatestJob<DepthProbe> makingWide = new(unwanted => unwanted.Dispose());
        private DepthProbe? wideProbe;
        public DepthPatch? Wide { get; private set; }      // (a second, wider look: SurfaceWish.Wide)
        private readonly List<Card> cards = new();
        private long uses;
        private NativeGhostFrame? shown;
        public Action<Matrix4x4?, Matrix4x4>? Seen;
        public bool HasSceneDepth => overlay.HasSceneDepth;

        /// <summary>The device a context's on - to be let go of, by whoever's given it.</summary>
        public static ID3D11Device* DeviceOf(ID3D11DeviceContext* immediate) {
            ID3D11Device* dev = null;
            immediate->GetDevice(&dev);
            return dev;
        }

        public NativeGhostGpu(ID3D11DeviceContext* immediate) : this(DeviceOf(immediate)) { }

        /// <summary>(On any thread: only the device is used) made whole, the smoke's part too if its pictures are here. The device's its own from here on.</summary>
        public NativeGhostGpu(ID3D11Device* dev) {
            if(dev == null) throw new InvalidOperationException("The game device is missing.");
            device = dev;
            try {
                overlay = new OverlayRenderer(dev);
                if(smokePictures is { } pictures) effects = new EffectRenderer(dev, pictures, SmokeAtlas, SmokeMost);
            } catch {
                overlay?.Dispose();
                dev->Release();
                device = null;
                throw;
            }
        }

        // ---- the ghost hands and highlights

        public bool Draw(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, NativeGhostFrame frame) {
            var control = GameControl.Instance();
            if(control == null || !CameraPosition(out var camera)) return false;
            return DrawFrom(immediate, backbuffer, sceneDepth, sceneSize, frame, control->ViewProjectionMatrix, camera, Stopwatch.GetTimestamp());
        }

        internal bool DrawFrom(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize,
            NativeGhostFrame frame, Matrix4x4 matrix, Vector3 camera, long time) {
            D3D11_TEXTURE2D_DESC back;
            backbuffer->GetDesc(&back);
            if(back.SampleDesc.Count != 1) throw new InvalidOperationException(GhostNoSmoothing);
            var geometry = frame.Geometry;
            var mesh = OnCard(geometry.Skin.Mesh);
            if(mesh == null) {
                // (still on its way there: the pose before it meanwhile, rather than none)
                if(frame.AtOnce || shown is not { AtOnce: false } last || last.Geometry.Generation != geometry.Generation) return false;
                geometry = last.Geometry;
                if((mesh = OnCard(geometry.Skin.Mesh)) == null) return false;
            } else shown = frame;
            return overlay.Draw(immediate, backbuffer, sceneDepth, sceneSize, new OverlayFrame {
                Mesh = mesh, Bones = geometry.Skin.Bones, Generation = geometry.Generation, AtOnce = frame.AtOnce, Anchor = frame.Anchor, Tint = frame.Tint,
                ViewProjection = matrix, Camera = camera, Time = time,
            });
        }

        /// <summary>The mesh on the card. Null: on its way (sent on another thread - in the middle of a frame it held that up).</summary>
        private SkinnedMesh? OnCard(GhostSkinMesh mesh) {
            Card? card = null;
            foreach(var one in cards) if(ReferenceEquals(one.Of, mesh)) card = one;
            if(card == null) {
                if(cards.Count >= CardsMost) DropOldest();
                cards.Add(card = new Card(mesh));
                var on = (nint)device;
                card.Making.TryStart(() => new SkinnedMesh((ID3D11Device*)on, MemoryMarshal.Cast<GhostSkinVertex, Aftertouch.Render.SkinVertex>(mesh.Vertices), mesh.Indices, mesh.Bones.Length) { EndFade = mesh.Fade });
            }
            card.Used = ++uses;
            if(card.Mesh == null && card.Making.TryTake(out var made)) card.Mesh = made;
            return card.Mesh;
        }

        private void DropOldest() {
            Card? oldest = null;
            foreach(var one in cards) {
                if(one.Mesh == null && one.Making.TryTake(out var made)) one.Mesh = made;
                if(one.Mesh != null && (oldest == null || one.Used < oldest.Used)) oldest = one;
            }
            if(oldest == null) return;   // (all of them still on their way)
            oldest.Mesh!.Dispose();
            cards.Remove(oldest);
        }

        // ---- the props' smoke, flames and pours

        public bool DrawSmoke(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, SmokeFrame frame) {
            var control = GameControl.Instance();
            if(control == null) return false;
            Seen?.Invoke(frame.Through, control->ViewProjectionMatrix);
            return DrawSmokeFrom(immediate, backbuffer, sceneDepth, sceneSize, frame, frame.Through ?? control->ViewProjectionMatrix);
        }

        internal bool DrawSmokeFrom(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, SmokeFrame frame, Matrix4x4 matrix) {
            if(frame.Count <= 0 || frame.Count > SmokeMost) return false;
            if(effects == null && !makingEffects.TryTake(out effects)) {
                // (its pictures only just read: made now, on another thread)
                if(smokePictures is { } pictures) {
                    var on = (nint)device;
                    makingEffects.TryStart(() => new EffectRenderer((ID3D11Device*)on, pictures, SmokeAtlas, SmokeMost));
                }
                return false;
            }
            return effects!.Draw(immediate, backbuffer, sceneDepth, sceneSize, new EffectFrame {
                Sprites = MemoryMarshal.Cast<SmokePuff, EffectSprite>(frame.Puffs.AsSpan(0, frame.Count)), Anchor = frame.Anchor, ViewProjection = matrix, Time = frame.Time,
            });
        }

        /// <summary>A drink on its way down, and what a few do to the screen (RpScreen.cs).</summary>
        public bool DrawScreen(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, PourFrame? liquid, ScreenMood? mood) {
            var control = GameControl.Instance();
            return control != null && DrawScreenFrom(immediate, backbuffer, sceneDepth, sceneSize, liquid, mood, control->ViewProjectionMatrix);
        }

        internal bool DrawScreenFrom(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, PourFrame? liquid, ScreenMood? mood, Matrix4x4 matrix) {
            if(screen == null && !makingScreen.TryTake(out screen)) {
                var on = (nint)device;
                makingScreen.TryStart(() => new ScreenRenderer((ID3D11Device*)on, LiquidMost));
                return false;
            }
            var drew = liquid != null && screen!.Draw(immediate, backbuffer, sceneDepth, sceneSize, new LiquidFrame {
                Pieces = liquid.Pieces.AsSpan(0, liquid.Count), Anchor = liquid.Anchor, ViewProjection = liquid.Through ?? matrix, Time = liquid.Time,
            });
            return mood != null && screen!.Draw(immediate, backbuffer, sceneDepth, sceneSize, new MoodFrame {
                Drunk = mood.Drunk, High = mood.High, Time = mood.Time, Focus = mood.Focus, Near = mood.Near, ViewProjection = matrix, Eyelids = mood.Shut, Calm = mood.Calm,
            }) || drew;
        }

        /// <summary>What the scene is there, as asked a few frames ago - and asked again.</summary>
        public DepthPatch? Probe(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, SurfaceWish wish) {
            if(probe == null && !makingProbe.TryTake(out probe)) {
                var on = (nint)device;
                makingProbe.TryStart(() => new DepthProbe((ID3D11Device*)on));
                return null;
            }
            var seen = probe!.Read(immediate);
            D3D11_TEXTURE2D_DESC back;
            backbuffer->GetDesc(&back);
            var size = new Vector2(back.Width, back.Height);
            if(GameControl.Instance() is var control && control != null)
                probe.Ask(immediate, sceneDepth, sceneSize, size, wish.At * size, wish.Radius * size.Y, wish.Near, control->ViewProjectionMatrix);
            else return seen;
            Wide = null;
            if(wish.Wide is { } wide) {
                if(wideProbe == null && !makingWide.TryTake(out wideProbe)) {
                    var on = (nint)device;
                    makingWide.TryStart(() => new DepthProbe((ID3D11Device*)on));
                    return seen;
                }
                Wide = wideProbe!.Read(immediate);
                wideProbe.Ask(immediate, sceneDepth, sceneSize, size, wide.At * size, wide.Radius * size.Y, wish.Near, control->ViewProjectionMatrix);
            }
            return seen;
        }

        /// <summary>The game's own pictures let go of: before it makes them anew at another size.</summary>
        public void ReleaseTargets() {
            overlay.ReleaseTargets();
            effects?.ReleaseTargets();
            screen?.ReleaseTargets();
            probe?.ReleaseTargets();
            wideProbe?.ReleaseTargets();
        }

        public void Dispose() {
            if(device == null) return;
            // (whatever's still being made uses the device: waited for. Not done by then: the device is left to it)
            var done = makingEffects.Drain(Patience);
            foreach(var card in cards) {
                done &= card.Making.Drain(Patience);
                card.Mesh?.Dispose();
            }
            cards.Clear();
            shown = null;
            effects?.Dispose();
            effects = null;
            done &= makingScreen.Drain(Patience);
            screen?.Dispose();
            screen = null;
            done &= makingProbe.Drain(Patience);
            probe?.Dispose();
            probe = null;
            done &= makingWide.Drain(Patience);
            wideProbe?.Dispose();
            wideProbe = null;
            overlay.Dispose();
            if(done) device->Release();
            device = null;
        }
    }
}
