using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aftertouch.Render;
using Aftertouch.Scheduler;
using TerraFX.Interop.DirectX;

namespace GrabbySlappy;

// What's drawn into the game's picture - the ghost hands, the highlights, the smoke - by Aftertouch (AdysonLN's engine, a
// submodule: ../Aftertouch). Here: which mesh is on the card, and everything slow made on another thread.
internal sealed unsafe class NativeGhostGpu : IDisposable {
    /// <summary>A mesh on the card, or on its way there.</summary>
    private sealed class Card(GhostSkinMesh of) {
        public readonly GhostSkinMesh Of = of;
        public readonly LatestJob<SkinnedMesh> Making = new(unwanted => unwanted.Dispose());
        public SkinnedMesh? Mesh;
        public long Used;
    }

    private const int CardsMost = 10;   // (both hands and elbows lit, the preview, a few props)
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);   // (for all that's still being made together)
    private ID3D11Device* device;
    private readonly OverlayRenderer overlay;
    // (these three beside the thread pool: whoever sees somebody's first firework has no time for it)
    private readonly OwnThreadJob<EffectRenderer> makingEffects = new("the smoke's drawing", unwanted => unwanted.Dispose());
    private EffectRenderer? effects;
    private readonly OwnThreadJob<ScreenRenderer> makingScreen = new("the pours' drawing", unwanted => unwanted.Dispose());
    private ScreenRenderer? screen;
    private readonly OwnThreadJob<FireRenderer> makingFire = new("the fireworks' drawing", unwanted => unwanted.Dispose());
    private FireRenderer? fire;
    private readonly LatestJob<DepthProbe> makingProbe = new(unwanted => unwanted.Dispose());
    private DepthProbe? probe;
    private readonly LatestJob<DepthProbe> makingWide = new(unwanted => unwanted.Dispose());
    private DepthProbe? wideProbe;
    public DepthPatch? Wide { get; private set; }      // (a second, wider look: SurfaceWish.Wide)
    private readonly List<Card> cards = new();
    private readonly ConditionalWeakTable<GhostSkinMesh, object> bad = new();   // (couldn't be put on the card: left out, for as long as there's that mesh)
    private readonly OverlayGate.Rest badSaid = new();
    private long uses;
    private NativeGhostFrame? shown;
    public bool HasSceneDepth => overlay.HasSceneDepth;

    /// <summary>The device a context's on - to be let go of, by whoever's given it.</summary>
    public static ID3D11Device* DeviceOf(ID3D11DeviceContext* immediate) {
        ID3D11Device* dev = null;
        immediate->GetDevice(&dev);
        return dev;
    }

    public NativeGhostGpu(ID3D11DeviceContext* immediate) : this(DeviceOf(immediate)) { }

    /// <summary>The device itself is gone: nothing here is any good.</summary>
    public bool Lost => device->GetDeviceRemovedReason().FAILED;

    /// <summary>(On any thread: only the device is used) made, but for the parts: those are begun by Ahead, or as each is first drawn. The device's its own from here on.</summary>
    public NativeGhostGpu(ID3D11Device* dev) {
        if(dev == null) throw new InvalidOperationException("The game device is missing.");
        device = dev;
        try {
            overlay = new OverlayRenderer(dev);
        } catch {
            overlay?.Dispose();
            dev->Release();
            device = null;
            throw;
        }
    }

    /// <summary>The fireworks', the pours' and the smoke's parts made before there's any of it: begun, and taken as they're done. Made at the first
    /// one only, that was heard and never seen. What a part's making threw comes out here; the next time it's begun anew. True: all there.</summary>
    public bool Ahead() {
        if(fire == null && !makingFire.TryTake(out fire)) MakeFire();
        if(screen == null && !makingScreen.TryTake(out screen)) MakeScreen();
        if(effects == null && !makingEffects.TryTake(out effects)) MakeEffects();   // (not before its pictures are read: with the props)
        return fire != null && screen != null && effects != null;
    }
    /// <summary>One of those is being made now.</summary>
    public bool MakingParts => makingFire.Busy || makingScreen.Busy || makingEffects.Busy;

    private void MakeFire() {
        var on = (nint)device;
        makingFire.TryStart(() => new FireRenderer((ID3D11Device*)on));
    }

    private void MakeScreen() {
        var on = (nint)device;
        makingScreen.TryStart(() => new ScreenRenderer((ID3D11Device*)on, LiquidMost));
    }

    // ---- the ghost hands and highlights

    // (each of these through the camera its frame came with; one that has none isn't drawn)
    public bool Draw(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, NativeGhostFrame frame) {
        if(frame.Through is not { } through) return false;
        D3D11_TEXTURE2D_DESC back;
        backbuffer->GetDesc(&back);
        if(back.SampleDesc.Count != 1) throw new InvalidOperationException(NativeGhostFrame.GhostNoSmoothing);
        var geometry = frame.Geometry;
        var mesh = OnCard(geometry.Skin.Mesh);
        if(mesh == null) {
            if(bad.TryGetValue(geometry.Skin.Mesh, out _)) return false;
            // (still on its way there: the pose before it meanwhile, rather than none)
            if(frame.AtOnce || shown is not { AtOnce: false } last || last.Geometry.Generation != geometry.Generation) return false;
            geometry = last.Geometry;
            if((mesh = OnCard(geometry.Skin.Mesh)) == null) return false;
        } else shown = frame;
        return overlay.Draw(immediate, backbuffer, sceneDepth, sceneSize, new OverlayFrame {
            Mesh = mesh, Bones = geometry.Skin.Bones, Generation = geometry.Generation, AtOnce = frame.AtOnce, Anchor = frame.Anchor, Tint = frame.Tint,
            ViewProjection = through, Camera = frame.Eye, Time = Stopwatch.GetTimestamp(),
        });
    }

    /// <summary>The mesh on the card. Null: on its way (sent on another thread - in the middle of a frame it held that up), or a bad one.</summary>
    private SkinnedMesh? OnCard(GhostSkinMesh mesh) {
        if(bad.TryGetValue(mesh, out _)) return null;
        Card? card = null;
        foreach(var one in cards) if(ReferenceEquals(one.Of, mesh)) card = one;
        if(card == null) {
            if(cards.Count >= CardsMost) DropOldest();
            cards.Add(card = new Card(mesh));
            var on = (nint)device;
            card.Making.TryStart(() => new SkinnedMesh((ID3D11Device*)on, MemoryMarshal.Cast<GhostSkinVertex, Aftertouch.Render.SkinVertex>(mesh.Vertices), mesh.Indices, mesh.Bones.Length) { EndFade = mesh.Fade });
        }
        card.Used = ++uses;
        Take(card);
        return card.Mesh;
    }

    /// <summary>What's been made for it, if it has. One that couldn't be is bad, and only that one - unless the device itself is gone: that's thrown on.</summary>
    private void Take(Card card) {
        if(card.Mesh != null) return;
        try { if(card.Making.TryTake(out var made)) card.Mesh = made; }
        catch(Exception ex) when(!Lost) {
            cards.Remove(card);
            bad.AddOrUpdate(card.Of, card);
            var now = Environment.TickCount64;
            if(badSaid.On(now)) return;
            badSaid.Start(now);
            Log.Warning(ex, $"[overlay] a mesh of {card.Of.Vertices.Length} points can't be put on the graphics card: that one's left out");
        }
    }

    private void DropOldest() {
        Card? oldest = null;
        foreach(var one in cards.ToArray()) {
            Take(one);
            if(one.Mesh != null && (oldest == null || one.Used < oldest.Used)) oldest = one;
        }
        if(oldest == null || cards.Count < CardsMost) return;   // (all of them still on their way, or a bad one made room)
        oldest.Mesh!.Dispose();
        cards.Remove(oldest);
    }

    // ---- the props' smoke, flames and pours

    /// <summary>(On another thread) the smoke's part, if its pictures have been read. What goes wrong with it comes out where it's drawn, and is only smoke's.</summary>
    private void MakeEffects() {
        if(smokePictures is not { } pictures) return;
        var on = (nint)device;
        makingEffects.TryStart(() => new EffectRenderer((ID3D11Device*)on, pictures, SmokeAtlas, SmokeMost));
    }

    public bool DrawSmoke(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, SmokeFrame frame) {
        if(frame.Through is not { } through || frame.Count <= 0 || frame.Count > SmokeMost) return false;
        if(effects == null && !makingEffects.TryTake(out effects)) {
            MakeEffects();   // (its pictures only just read, or it failed a while ago)
            return false;
        }
        return effects!.Draw(immediate, backbuffer, sceneDepth, sceneSize, new EffectFrame {
            Sprites = MemoryMarshal.Cast<SmokePuff, EffectSprite>(frame.Puffs.AsSpan(0, frame.Count)), Anchor = frame.Anchor, ViewProjection = through, Time = frame.Time,
        });
    }

    /// <summary>Fireworks, sparklers (RpFireworks.cs).</summary>
    public bool DrawSky(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, SkyFrame frame) {
        if(frame.Through is not { } through) return false;
        if(fire == null && !makingFire.TryTake(out fire)) {
            MakeFire();
            return false;
        }
        return fire!.Draw(immediate, backbuffer, sceneDepth, sceneSize, new FireFrame {
            Bursts = MemoryMarshal.Cast<SlappyProps.FireEmitter, FireBurst>(frame.Bursts.AsSpan(0, frame.Count)), Glares = MemoryMarshal.Cast<SlappyProps.FireLight, FireGlare>(frame.Lights.AsSpan(0, frame.LightCount)),
            Forms = frame.Forms, Anchor = frame.Anchor, ViewProjection = through, Time = frame.Time,
        });
    }

    /// <summary>A drink on its way down, and what a few do to the screen (PictureFrames.cs).</summary>
    public bool DrawScreen(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, PourFrame? liquid, ScreenMood? mood) {
        if(screen == null && !makingScreen.TryTake(out screen)) {
            MakeScreen();
            return false;
        }
        var drew = liquid is { Through: { } poured } && screen!.Draw(immediate, backbuffer, sceneDepth, sceneSize, new LiquidFrame {
            Pieces = liquid.Pieces.AsSpan(0, liquid.Count), Anchor = liquid.Anchor, ViewProjection = poured, Time = liquid.Time,
        });
        return mood is { Through: { } bent } && screen!.Draw(immediate, backbuffer, sceneDepth, sceneSize, new MoodFrame {
            Drunk = mood.Drunk, High = mood.High, Time = mood.Time, Focus = mood.Focus, Near = mood.Near, ViewProjection = bent, Eyelids = mood.Shut, Calm = mood.Calm, Blur = mood.Blur, Dark = mood.Dark,
            Sharp = mood.Wired.Sharp, Eyes = mood.Wired.Eyes, Dart = mood.Wired.Dart, Smear = mood.Wired.Smear, Ring = mood.Wired.Ring, Thump = mood.Wired.Thump, Rays = mood.Wired.Rays, Scrawl = mood.Wired.Scrawl, Twitch = mood.Wired.Twitch, Quake = mood.Wired.Shiver,
        }) || drew;
    }

    /// <summary>What the scene is there, as asked a few frames ago - and asked again, if it's time to.</summary>
    public DepthPatch? Probe(ID3D11DeviceContext* immediate, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth, Vector2 sceneSize, SurfaceWish wish, bool ask) {
        if(probe == null && !makingProbe.TryTake(out probe)) {
            var on = (nint)device;
            makingProbe.TryStart(() => new DepthProbe((ID3D11Device*)on));
            return null;
        }
        var seen = probe!.Read(immediate);
        D3D11_TEXTURE2D_DESC back;
        backbuffer->GetDesc(&back);
        var size = new Vector2(back.Width, back.Height);
        if(wish.Through is not { } through) return seen;
        if(ask) probe.Ask(immediate, sceneDepth, sceneSize, size, wish.At * size, wish.Radius * size.Y, wish.Near, through);
        Wide = null;
        if(wish.Wide is { } wide) {
            if(wideProbe == null && !makingWide.TryTake(out wideProbe)) {
                var on = (nint)device;
                makingWide.TryStart(() => new DepthProbe((ID3D11Device*)on));
                return seen;
            }
            Wide = wideProbe!.Read(immediate);
            if(ask) wideProbe.Ask(immediate, sceneDepth, sceneSize, size, wide.At * size, wide.Radius * size.Y, wish.Near, through);
        }
        return seen;
    }

    /// <summary>The game's own pictures let go of: before it makes them anew at another size.</summary>
    public void ReleaseTargets() {
        overlay.ReleaseTargets();
        effects?.ReleaseTargets();
        screen?.ReleaseTargets();
        fire?.ReleaseTargets();
        probe?.ReleaseTargets();
        wideProbe?.ReleaseTargets();
    }

    /// <summary>(It may wait: not in the middle of a frame. Any thread, once it's not drawn with any more.)</summary>
    public void Dispose() {
        if(device == null) return;
        foreach(var card in cards) card.Mesh?.Dispose();
        shown = null;
        effects?.Dispose();
        effects = null;
        screen?.Dispose();
        screen = null;
        fire?.Dispose();
        fire = null;
        probe?.Dispose();
        probe = null;
        wideProbe?.Dispose();
        wideProbe = null;
        overlay.Dispose();
        // (whatever's still being made uses the device: waited for, all of it together no longer than this. Not done by then: the device is left to it)
        var limit = new OverlayLimit(Patience);
        var done = makingEffects.Drain(limit.Left);
        done &= makingScreen.Drain(limit.Left);
        done &= makingFire.Drain(limit.Left);
        done &= makingProbe.Drain(limit.Left);
        done &= makingWide.Drain(limit.Left);
        foreach(var card in cards) done &= card.Making.Drain(limit.Left);
        cards.Clear();
        if(done) device->Release();
        device = null;
    }
}
