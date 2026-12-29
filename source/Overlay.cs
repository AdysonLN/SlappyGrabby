using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using Aftertouch.Render;
using KernelDevice = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using TerraFX.Interop.DirectX;

namespace GrabbySlappy;

/// <summary>Our place in the game's picture: what there is to draw, a slot for each kind (OverlaySlots.cs), the hook on the graphics' own function,
/// and the moment in each frame it's drawn at. The hook reads the slots and what it's given here, nothing of the plugin's.
/// Only the setting of targets is hooked. Present and ResizeBuffers aren't: overlays (RivaTuner, Steam, OBS) sit on exactly those, and a hook put
/// over theirs in the middle of the game doesn't go well. Dalamud's there from the start and tells of both: FrameOver, Resizing.</summary>
/// <param name="picture">What goes wrong is said there.</param>
/// <param name="on">May anything be drawn. (Any thread, this and the next two.)</param>
/// <param name="previews">One of the two hand previews is on: without, what's under the mouse isn't looked at.</param>
/// <param name="measured">Is what it takes measured (Perf.cs).</param>
/// <param name="graphics">The counters shared with Perf.</param>
internal sealed unsafe class Overlay(OverlayGate picture, Func<bool> on, Func<bool> previews, Func<bool> measured, PerfGraphics graphics) : IDisposable {
    private delegate void SetTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth);

    private static readonly Guid Texture2DIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private readonly OverlaySlots slots = new();
    private volatile OverlayChain at = OverlayChain.None;   // (changed by the game's thread, under the gate)
    private readonly object gate = new();
    private Hooks? hooks;                                   // (the game's thread's)
    // (what it's drawn with. Done with: the game's own pictures are let go of at once - its resize fails while one's held - all else on another thread)
    private readonly OverlaySwap<NativeGhostGpu> renderer = new(gpu => gpu.ReleaseTargets(), gpu => gpu.Dispose(), ex => Log.Warning(ex, "[overlay] letting go of the drawing"));
    private readonly OwnThreadJob<NativeGhostGpu> making = new("the drawing in the picture", LetGo);   // (on another thread: shaders, textures, buffers - it held up a frame)
    private NativeGhostGpu? whole;                     // (this one has all its parts: nothing more to make ahead)
    private bool undrawn;                              // (what there is was made ahead, and hasn't drawn yet)
    private bool marked;                               // (the game's thread's: the crash note's told that something's being made ahead)
    private readonly OverlayGate.Rest aheadRests = new();
    internal const int AheadMost = 3;                  // (it couldn't be so often: then only once there's something to draw)
    private readonly ScenePasses passes = new();       // (the moment for it: the scene on the screen, the game's windows not yet)
    private bool disposed, recording;
    private volatile bool resizing;                    // (from right before the game's pictures are made at another size till the next frame's over)
    private int ticksSince;                            // (the game's thread's: ticks since Dalamud told of a frame over, or a resize)
    private volatile bool looked;                      // (something of this frame noted)
    private long lastDraw, lastReached, retryAt;
    private nint backbufferAddress;
    private bool logged;
    private readonly OverlayGate.Proving proving = new(on => CrashNote.Now?.Drawing(on));

    /// <summary>The hook on one picture's functions, with its own of the game's. For other functions another is made: a call still on its way
    /// through an old one goes on to that one's own.</summary>
    private sealed class Hooks {
        internal readonly GameHook<SetTargets> Targets = new("the picture's targets");
        internal void Off() => Targets.Off();
    }

    private SurfaceSeen? surfaceSeen, surfaceWide;
    private long surfaceAskedAt;                       // (the hook's: SurfaceWish.Every)

    internal long LastDraw => Volatile.Read(ref lastDraw);
    internal long LastReached => Volatile.Read(ref lastReached);   // (when it last came to drawing a ghost, drawn or not)

    // ---- the game's thread: what's to be drawn

    /// <summary>From now on this is what's there of it. Said anew every frame: it's gone soon after nobody does.</summary>
    internal void Show(OverlayLayer layer, IOverlayFrame frame) => slots.Show(layer, frame);
    internal void Hide(OverlayLayer layer) => slots.Hide(layer);
    internal bool Has(OverlayLayer layer) => slots[layer] != null;
    /// <summary>(The bone update) this is the camera the next picture has.</summary>
    internal void SeenThrough(Matrix4x4 through, Vector3 eye) => slots.Seen(through, eye, Environment.TickCount64);
    /// <summary>Is there anything to draw, or to look at.</summary>
    internal bool Wanted => slots.Any(Environment.TickCount64, previews());

    /// <summary>What's looked at now. Null: nothing.</summary>
    internal SurfaceWish? Wish => (SurfaceWish?)slots[OverlayLayer.Surface];
    /// <summary>What was seen there last, and in the wider look (SurfaceWish.Wide).</summary>
    internal SurfaceSeen? Seen => Volatile.Read(ref surfaceSeen);
    internal SurfaceSeen? SeenWide => Volatile.Read(ref surfaceWide);
    /// <summary>Nothing more to look at, and what was seen forgotten.</summary>
    internal void StopLooking() {
        slots.Hide(OverlayLayer.Surface);
        Volatile.Write(ref surfaceSeen, null);
        Volatile.Write(ref surfaceWide, null);
    }

    // ---- made before it's needed

    /// <summary>(The game's tick, once our code's compiled) all it's drawn with, made before there's anything to draw: made at the first firework, the
    /// first firework was heard and not seen. Nothing's hooked for it. What goes wrong is no trouble yet: it's tried again a while later, and
    /// whoever has something to draw finds out by themselves.</summary>
    internal void Ahead() {
        if(whole != null && ReferenceEquals(whole, renderer.Now) || aheadRests.Times >= AheadMost || GameHooks.Closed || !on() || !Picture(out var context, out var chain)) return;
        var same = (nint)context == at.Context && (nint)chain == at.Chain;
        if(!same && hooks != null) return;   // (it's Follow that goes on to another picture then)
        AheadOn(same ? at : Look(context, chain));
    }

    private void AheadOn(OverlayChain now) {
        if(aheadRests.On(Environment.TickCount64)) return;
        var over = false;
        try {
            lock(gate) {
                if(disposed || resizing) return;
                if(now.Context != at.Context || now.Chain != at.Chain) Onto(now);
                if(renderer.Now == null && making.TryTake(out var made)) (renderer.Now, undrawn) = (made, true);
                if(renderer.Now is not { } gpu) {
                    if(!making.Busy) { MarkAhead(); Make((ID3D11DeviceContext*)now.Context); }
                    return;
                }
                if(gpu.Ahead()) whole = gpu;
                over = !gpu.MakingParts;
            }
        } catch(Exception ex) {
            over = true;
            aheadRests.Start(Environment.TickCount64);
            Log.Warning(ex, "[overlay] the drawing couldn't be made ahead: tried again in a while");
        }
        // (made, and the game's still there: nothing to prove till it draws)
        if(over && marked) { marked = false; if(hooks == null) proving.End(); }
    }

    /// <summary>(In the crash note) a graphics driver that goes down over what's made here isn't asked for it again right away the next time.</summary>
    private void MarkAhead() {
        proving.Begin();
        marked = true;
    }

    private void Make(ID3D11DeviceContext* context) {
        var device = (nint)NativeGhostGpu.DeviceOf(context);
        making.TryStart(() => {
            var from = Stopwatch.GetTimestamp();
            var made = new NativeGhostGpu((ID3D11Device*)device);
            if(measured()) Interlocked.Add(ref graphics.InitTicks, Stopwatch.GetTimestamp() - from);
            return made;
        });
    }

    // ---- the hooks

    /// <summary>The hooks are there. (They stay, once made: taking them off and on again crashed. But for another picture with other functions: Follow.)</summary>
    internal bool Up => hooks != null;

    /// <summary>The hooks made. False: the game's own isn't ready yet. Throws if they can't be. (Asked for through the gate alone: GhostPicture.GhostHostReady.)</summary>
    internal bool Start() {
        if(hooks != null) return true;
        if(!Picture(out var context, out var chain)) return false;
        var now = Look(context, chain);
        Onto(now);   // (it may be another one than when the last hooks were given back)
        if(LoggingOn) SayNeighbours(context, chain);
        var mine = new Hooks();
        proving.Begin();   // (before it: Dalamud turns it on for a moment while it makes it)
        try {
            mine.Targets.Make(now.Targets, (context, count, targets, depth) => OnTargets(mine, context, count, targets, depth));
            mine.Targets.On();
            hooks = mine;
            return true;
        } catch {
            proving.End();
            mine.Off();
            throw;
        }
    }

    /// <summary>The game's picture as it is now. False: there's none right now.</summary>
    private static bool Picture(out ID3D11DeviceContext* context, out IDXGISwapChain* chain) {
        var device = KernelDevice.Instance();
        context = device == null ? null : (ID3D11DeviceContext*)device->D3D11DeviceContext;
        chain = device == null || device->SwapChain == null ? null : (IDXGISwapChain*)device->SwapChain->DXGISwapChain;
        return context != null && chain != null;
    }

    // (omsetrendertargets in the d3d11 interface)
    private static OverlayChain Look(ID3D11DeviceContext* context, IDXGISwapChain* chain) => new((nint)context, (nint)chain, (nint)context->lpVtbl[33]);

    /// <summary>(For the log, before ours is made) which overlays are in the game, and whether anybody's on these functions already. Dalamud itself may be.</summary>
    private static void SayNeighbours(ID3D11DeviceContext* context, IDXGISwapChain* chain) {
        static (string Code, string Taken) On(void* function) {
            var code = new ReadOnlySpan<byte>(function, 12);
            return (Convert.ToHexString(code), OverlayNeighbours.Taken(code) ? "taken" : "free");
        }
        // (present and resizebuffers in the dxgi interface)
        var (targets, present, resize) = (On(context->lpVtbl[33]), On(chain->lpVtbl[8]), On(chain->lpVtbl[13]));
        Background.Run("other overlays", _ => {
            using var game = Process.GetCurrentProcess();
            var there = OverlayNeighbours.Among(game.Modules.Cast<ProcessModule>().Select(module => module.ModuleName));
            Log.Information($"[overlay] others in the game: {new OurText(there)}. Targets {new OurText(targets.Taken)} ({targets.Code}), present {new OurText(present.Taken)} ({present.Code}), resize {new OurText(resize.Taken)} ({resize.Code})");
        });
    }

    /// <summary>(The game's thread, every frame) the game has another picture than the one we're on: on to that one. Nothing was drawn any more till the next start.</summary>
    internal void Follow() {
        if(hooks == null || GameHooks.Closed || !Picture(out var context, out var chain) || (nint)context == at.Context && (nint)chain == at.Chain) return;
        Follow(Look(context, chain));
    }

    private void Follow(OverlayChain now) {
        var was = at;
        Onto(now);
        proving.Begin();
        Log.Information($"[overlay] the game has another picture{(now.OtherDevice(was) ? ", on another device" : "")}{(now.OtherFunctions(was) ? ", with other functions: hooks made anew" : "")}");
        // (those are made as the first were: the next time something's to be drawn, through the gate)
        if(now.OtherFunctions(was)) HooksOff();
    }

    /// <summary>That's the picture from here on. What was made for the one before goes, as far as it can't be used on this one.</summary>
    private void Onto(OverlayChain now) {
        lock(gate) {
            passes.EndFrame();
            backbufferAddress = 0;
            looked = logged = false;
            Volatile.Write(ref lastDraw, 0);
            if(now.OtherDevice(at)) {
                making.Invalidate();
                renderer.Retire();
            } else try { renderer.Now?.ReleaseTargets(); } catch(Exception) { renderer.Retire(); }
            at = now;
        }
    }

    /// <summary>One that was still being made when the game left its device. A frame finds that out, and letting go waits for what's being made for it.</summary>
    private static void LetGo(NativeGhostGpu unwanted) => Background.Surely("drawing let go of", unwanted.Dispose);

    private void HooksOff() {
        var mine = hooks;
        hooks = null;
        mine?.Off();
    }

    // The detour: all of ours in a guard, the game's own called once, outside it.

    private void OnTargets(Hooks mine, ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth) {
        var original = mine.Targets.Original;
        if(original == null) return;
        try { AtTargets(context, count, targets, depth); } catch(Exception ex) { Failed(ex); }
        original(context, count, targets, depth);
    }

    /// <summary>Something of ours went wrong in a call of the game's: said, and none of ours drawn for a while. Throws nothing.</summary>
    private void Failed(Exception ex) {
        try {
            var now = Environment.TickCount64;
            if(now < Volatile.Read(ref retryAt)) return;
            Volatile.Write(ref retryAt, now + OverlayGate.RestFor);
            proving.Begin();
            picture.Report(ex.Message);
            Log.Warning(ex, "[overlay] drawing in the game's picture failed");
        } catch(Exception) { }
    }

    private void AtTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth) {
        // (perf timings: how often this is called, and one call in 16 timed - every one timed would cost more than it does)
        var timed = 0L;
        if(measured() && (Interlocked.Increment(ref graphics.Calls) & 15) == 0) timed = Stopwatch.GetTimestamp();
        var ran = false;
        if((nint)context == at.Context && Wanted && on() && passes.Wants(count, targets, depth)) {
            lock(gate) {
                // (drawing sets targets itself, and comes by here again: those let through)
                if(!disposed && !resizing && !recording && (nint)context == at.Context && Environment.TickCount64 >= Volatile.Read(ref retryAt)) {
                    var device = KernelDevice.Instance();
                    if(device != null && device->RequestResolutionChange == 0 && device->SwapChain != null &&
                       (nint)device->SwapChain->DXGISwapChain == at.Chain) {
                        var backbuffer = GetBackbuffer();
                        var scene = RenderTargetManager.Instance();
                        var solid = scene == null || scene->DepthStencil == null ? null : (ID3D11Texture2D*)scene->DepthStencil->D3D11Texture2D;
                        looked = true;
                        // (onto the picture the game's windows are drawn on, over the nameplates and under all the rest. None of those in this frame: onto the screen itself)
                        ID3D11Texture2D* onto = null;
                        if(backbuffer != null && !passes.BeforeUi(context, count, targets, depth, solid, backbuffer, out onto, overNames: true) && passes.Next(count, targets, depth, solid, backbuffer)) onto = backbuffer;
                        if(onto != null) {
                            var now = Environment.TickCount64;
                            var frame = (NativeGhostFrame?)slots.Ghost(now);
                            var smoke = (SmokeFrame?)slots.Fresh(OverlayLayer.Smoke, now);
                            var liquid = (PourFrame?)slots.Fresh(OverlayLayer.Pour, now);
                            var mood = (ScreenMood?)slots.Fresh(OverlayLayer.Mood, now);
                            var sky = (SkyFrame?)slots.Fresh(OverlayLayer.Sky, now);
                            var wish = previews() ? (SurfaceWish?)slots.Fresh(OverlayLayer.Surface, now) : null;
                            if(frame != null || smoke != null || sky != null || liquid != null || mood != null || wish != null) {
                                ran = true;   // (timed by itself)
                                // (the scene's depth is held on to while it's drawn with: the game's thread may be done with it meanwhile. That leaves
                                // the moment between reading where it is, above, and this: nothing of the game's says that it's still there)
                                if(solid != null) solid->AddRef();
                                try { Run(context, onto, solid, scene, frame, smoke, sky, liquid, mood, wish); } finally { if(solid != null) solid->Release(); }
                            }
                        }
                    }
                }
            }
        }
        if(timed != 0 && !ran) {
            Interlocked.Add(ref graphics.SampledTicks, Stopwatch.GetTimestamp() - timed);
            Interlocked.Increment(ref graphics.Sampled);
        }
    }

    private ID3D11Texture2D* GetBackbuffer() {
        if(backbufferAddress != 0) return (ID3D11Texture2D*)backbufferAddress;
        void* buffer = null;
        var iid = Texture2DIid;
        if(((IDXGISwapChain*)at.Chain)->GetBuffer(0, &iid, &buffer).FAILED || buffer == null) return null;
        // the swapchain owns it; retain only the identity for this frame
        backbufferAddress = (nint)buffer;
        ((ID3D11Texture2D*)buffer)->Release();
        return (ID3D11Texture2D*)buffer;
    }

    private void Run(ID3D11DeviceContext* context, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth,
        RenderTargetManager* scene, NativeGhostFrame? frame, SmokeFrame? smoke, SkyFrame? sky, PourFrame? liquid, ScreenMood? mood, SurfaceWish? wish) {
        var now = Environment.TickCount64;
        if(backbuffer == null) return;
        if(frame != null) Volatile.Write(ref lastReached, now);
        recording = true;
        var started = measured() ? Stopwatch.GetTimestamp() : 0;
        // (each part's name in the crash note while it's at it: one that takes the game down gets no further)
        CrashNote.Now?.Section("starting");
        try {
            if(renderer.Now == null && making.TryTake(out var ready)) {
                renderer.Now = ready;
                undrawn = true;
            }
            if(renderer.Now is not { } gpu) {
                if(making.Busy) return;
                proving.Begin();
                Make(context);
                return;
            }
            if(undrawn) {
                undrawn = false;
                proving.Begin();   // (from its first frame on)
            }
            var sceneSize = scene == null ? Vector2.Zero : new Vector2(scene->Resolution_Width, scene->Resolution_Height);
            // (what's under the mouse, for a prop that's put down: RpSurface.cs)
            if(wish != null && !picture.Looks.On(now)) try {
                CrashNote.Now?.Section("a look under the mouse");
                var ask = now - surfaceAskedAt >= wish.Every;
                if(ask) surfaceAskedAt = now;
                if(gpu.Probe(context, backbuffer, sceneDepth, sceneSize, wish, ask) is { } patch) Volatile.Write(ref surfaceSeen, new SurfaceSeen(patch, now));
                if(gpu.Wide is { } wide) Volatile.Write(ref surfaceWide, new SurfaceSeen(wide, now));
                passes.Done();
            } catch(Exception ex) {
                picture.Looks.Start(now);
                proving.Begin();
                Log.Warning(ex, "[props] what's under the mouse can't be read here: by the game's collision for a while");
            }
            // (before the smoke: their light's on what stands there, the smoke's in front. Its own trouble is only its own)
            if(sky != null && !picture.Sky.On(now)) try {
                CrashNote.Now?.Section("fireworks");
                if(gpu.DrawSky(context, backbuffer, sceneDepth, sceneSize, sky)) passes.Done();
            } catch(Exception ex) when(!gpu.Lost) {
                picture.Sky.Start(now);
                proving.Begin();
                Log.Warning(ex, "[props] fireworks can't be drawn here: left off for a while");
            }
            if(smoke != null && !picture.Smoke.On(now)) try {
                CrashNote.Now?.Section("smoke");
                if(gpu.DrawSmoke(context, backbuffer, sceneDepth, sceneSize, smoke)) passes.Done();
            } catch(Exception ex) when(!gpu.Lost) {
                picture.Smoke.Start(now);
                proving.Begin();
                Log.Warning(ex, "[props] smoke can't be drawn here: left off for a while");
            }
            if(frame != null) CrashNote.Now?.Section("a ghost");
            if(frame != null && gpu.Draw(context, backbuffer, sceneDepth, sceneSize, frame)) {
                passes.Done();
                if(started != 0) {
                    var elapsed = Stopwatch.GetTimestamp() - started;
                    if(!logged) Interlocked.Exchange(ref graphics.FirstDrawTicks, elapsed);
                    Interlocked.Add(ref graphics.SubmitTicks, elapsed);
                    Interlocked.Increment(ref graphics.Submits);
                }
                Volatile.Write(ref lastDraw, now);
                if(!logged) {
                    logged = true;
                    Log.Information($"[hands] native preview drawing with {(gpu.HasSceneDepth ? "scene depth" : "hand depth only")}");
                }
            }
            // (last: over all that's in the picture. Its own trouble is only its own)
            if((liquid != null || mood != null) && !picture.Screen.On(now)) try {
                CrashNote.Now?.Section("pours and the drunk screen");
                if(gpu.DrawScreen(context, backbuffer, sceneDepth, sceneSize, liquid, mood)) passes.Done();
            } catch(Exception ex) {
                picture.Screen.Start(now);
                proving.Begin();
                Log.Warning(ex, "[props] pours and the drunk screen can't be drawn here: left off for a while");
            }
        } catch(Exception ex) {
            Failed(ex);
            Volatile.Write(ref lastDraw, 0);
            renderer.Retire();
        } finally {
            recording = false;
            CrashNote.Now?.Section(null);
        }
    }

    // ---- told by Dalamud (the plugin's constructor, Unload.cs). Nothing gets out of these: after an error Dalamud draws nothing of ours any more,
    // and no frame would end.

    /// <summary>(Dalamud draws, right before the picture's shown) the frame's over.</summary>
    internal void FrameOver() {
        ticksSince = 0;
        try { EndFrame(); } catch(Exception ex) { Failed(ex); }
    }

    /// <summary>(Right before the game makes its pictures at another size) all of them let go of. Nothing's drawn till the next frame's over:
    /// nobody tells when the resize is.</summary>
    internal void Resizing() {
        ticksSince = 0;
        try { LetGoOfPictures(); } catch(Exception ex) { Failed(ex); }
    }

    internal const int TicksMost = 5;
    /// <summary>(The game's tick, before a frame) nobody's said for some of these that one's over: it is, and from then on at each tick till Dalamud
    /// tells again. Or the drawing would be off, or there in one frame of a few: flickering.</summary>
    internal void Ticked() {
        if(ticksSince < TicksMost && ++ticksSince < TicksMost) return;
        try { EndFrame(); } catch(Exception ex) { Failed(ex); }
    }

    private void EndFrame() {
        // Idle frames have no pass state to reset. Still finish a frame hidden mid-pass.
        if(resizing || looked || Volatile.Read(ref backbufferAddress) != 0 || Wanted) lock(gate) {
            if(resizing) resizing = logged = false;
            backbufferAddress = 0;
            looked = false;
            passes.EndFrame();
        }
        proving.Frame();
    }

    private void LetGoOfPictures() {
        lock(gate) {
            resizing = true;
            backbufferAddress = 0;
            Volatile.Write(ref lastDraw, 0);
            try {
                passes.EndFrame();
                renderer.Now?.ReleaseTargets();   // (all but the game's own pictures stays: on with it right after)
            } catch(Exception) {
                // (one of its pictures still held would make the game's own resize fail: all of ours goes)
                renderer.Retire();
                throw;
            }
        }
    }

    public void Dispose() {
        lock(gate) {
            if(disposed) return;
            disposed = true;
        }
        HooksOff();
        lock(gate) renderer.Retire();
        // (from here on nobody else comes by: waited for, outside the gate - the ones let go of, and one on its way. All together a little longer than one takes at most)
        var limit = new OverlayLimit(NativeGhostGpu.Patience + TimeSpan.FromSeconds(1));
        var made = making.Drain(limit.Left);
        if(!renderer.Gone(limit.Left) || !made) Log.Warning("[overlay] unloading, and the drawing isn't all let go of yet");
    }
}
