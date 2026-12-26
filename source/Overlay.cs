using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using Aftertouch.Render;
using Aftertouch.Scheduler;
using KernelDevice = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using TerraFX.Interop.DirectX;

namespace GrabbySlappy;

/// <summary>Our place in the game's picture: what there is to draw, a slot for each kind (OverlaySlots.cs), the hooks on the graphics' own functions,
/// and the moment in each frame it's drawn at. The hooks read the slots and what they're given here, nothing of the plugin's.</summary>
/// <param name="picture">What goes wrong is said there.</param>
/// <param name="on">May anything be drawn. (Any thread, this and the next two.)</param>
/// <param name="previews">One of the two hand previews is on: without, what's under the mouse isn't looked at.</param>
/// <param name="measured">Is what it takes measured (Perf.cs).</param>
internal sealed unsafe class Overlay(OverlayGate picture, Func<bool> on, Func<bool> previews, Func<bool> measured) : IDisposable {
    private delegate void SetTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth);
    private delegate int Present(IDXGISwapChain* chain, uint sync, uint flags);
    private delegate int Resize(IDXGISwapChain* chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags);
    private delegate int ResizeMore(nint chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags, uint* nodes, void** queues);

    private static readonly Guid Texture2DIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid SwapChain3Iid = new("94d99bdb-f1f8-4ab0-b236-7da0170edab1");
    private readonly OverlaySlots slots = new();
    private volatile OverlayChain at = OverlayChain.None;   // (changed by the game's thread, under the gate)
    private readonly object gate = new();
    private Hooks? hooks;                                   // (the game's thread's)
    // (what it's drawn with. Done with: the game's own pictures are let go of at once - its resize fails while one's held - all else on another thread)
    private readonly OverlaySwap<NativeGhostGpu> renderer = new(gpu => gpu.ReleaseTargets(), gpu => gpu.Dispose(), ex => Log.Warning(ex, "[overlay] letting go of the drawing"));
    private readonly LatestJob<NativeGhostGpu> making = new(LetGo);   // (on another thread: shaders, textures, buffers - it held up a frame)
    private readonly ScenePasses passes = new();       // (the moment for it: the scene on the screen, the game's windows not yet)
    private bool disposed, recording;
    private int resizing;                              // (how many deep: one way to resize it may go through the other)
    private volatile bool looked;                      // (something of this frame noted)
    private long lastDraw, lastReached, retryAt;
    private nint backbufferAddress;
    private bool logged;
    private readonly OverlayGate.Proving proving = new(on => CrashNote.Now?.Drawing(on));

    /// <summary>The hooks on one picture's functions, each with its own of the game's. For other functions others are made: a call still on its way
    /// through an old one goes on to that one's own.</summary>
    private sealed class Hooks {
        internal readonly GameHook<SetTargets> Targets = new("the picture's targets");
        internal readonly GameHook<Present> Shown = new("the picture shown");
        internal readonly GameHook<Resize> Resized = new("the picture resized");
        internal readonly GameHook<ResizeMore> ResizedMore = new("the picture resized, the newer way");

        internal void Off() {
            try { Targets.Off(); }
            finally { try { Shown.Off(); } finally { try { Resized.Off(); } finally { ResizedMore.Off(); } } }
        }
    }

    private SurfaceSeen? surfaceSeen, surfaceWide;

    /// <summary>What it takes, while that's measured. The hooks add, Perf.cs takes.</summary>
    internal sealed class Counts {
        internal long Calls, Sampled, SampledTicks;   // (the targets' hook: calls, and one in 16 of them timed)
        internal long SubmitTicks, Submits;           // (ghosts drawn)
        internal long InitTicks, FirstDrawTicks;
    }
    internal readonly Counts Taken = new();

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

    // ---- the hooks

    /// <summary>The hooks are there. (They stay, once made: taking them off and on again crashed. But for another picture with other functions: Follow.)</summary>
    internal bool Up => hooks != null;

    /// <summary>The hooks made. False: the game's own isn't ready yet. Throws if they can't be. (Asked for through the gate alone: Plugin.GhostHostReady.)</summary>
    internal bool Start() {
        if(hooks != null) return true;
        if(!Picture(out var context, out var chain)) return false;
        var now = Look(context, chain);
        Onto(now);   // (it may be another one than when the last hooks were given back)
        var mine = new Hooks();
        proving.Begin();   // (before the first: Dalamud turns each on for a moment while it makes it)
        try {
            mine.Targets.Make(now.Targets, (context, count, targets, depth) => OnTargets(mine, context, count, targets, depth));
            mine.Shown.Make(now.Shown, (chain, sync, flags) => OnPresent(mine, chain, sync, flags));
            mine.Resized.Make(now.Resized, (chain, count, width, height, format, flags) => OnResize(mine, chain, count, width, height, format, flags));
            // (without this one all's drawn too: only a resize done this way would find ours held on to)
            if(now.ResizedMore != 0) try {
                mine.ResizedMore.Make(now.ResizedMore, (chain, count, width, height, format, flags, nodes, queues) => OnResizeMore(mine, chain, count, width, height, format, flags, nodes, queues));
                mine.ResizedMore.On();
            } catch(Exception ex) when(!GameHooks.Closed) {
                Log.Warning(ex, "[overlay] the newer way to resize the picture can't be watched");
                mine.ResizedMore.Off();
            }
            mine.Resized.On();
            mine.Shown.On();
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

    private static OverlayChain Look(ID3D11DeviceContext* context, IDXGISwapChain* chain) {
        void* newer = null;
        var iid = SwapChain3Iid;
        if(chain->QueryInterface(&iid, &newer).FAILED) newer = null;
        // (omsetrendertargets, present, resizebuffers and resizebuffers1 in the d3d11/dxgi interfaces)
        var made = new OverlayChain((nint)context, (nint)chain, (nint)newer, (nint)context->lpVtbl[33], (nint)chain->lpVtbl[8], (nint)chain->lpVtbl[13],
            newer == null ? 0 : (nint)((IDXGISwapChain*)newer)->lpVtbl[39]);
        if(newer != null) ((IDXGISwapChain*)newer)->Release();
        return made;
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

    // Each detour: all of ours in a guard, the game's own called once, outside it.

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
        if(measured() && (Interlocked.Increment(ref Taken.Calls) & 15) == 0) timed = Stopwatch.GetTimestamp();
        var ran = false;
        if((nint)context == at.Context && Wanted && on() && passes.Wants(count, targets, depth)) {
            lock(gate) {
                // (drawing sets targets itself, and comes by here again: those let through)
                if(!disposed && resizing == 0 && !recording && (nint)context == at.Context && Environment.TickCount64 >= Volatile.Read(ref retryAt)) {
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
                            var wish = previews() ? (SurfaceWish?)slots.Fresh(OverlayLayer.Surface, now) : null;
                            if(frame != null || smoke != null || liquid != null || mood != null || wish != null) {
                                ran = true;   // (timed by itself)
                                // (the scene's depth is held on to while it's drawn with: the game's thread may be done with it meanwhile. That leaves
                                // the moment between reading where it is, above, and this: nothing of the game's says that it's still there)
                                if(solid != null) solid->AddRef();
                                try { Run(context, onto, solid, scene, frame, smoke, liquid, mood, wish); } finally { if(solid != null) solid->Release(); }
                            }
                        }
                    }
                }
            }
        }
        if(timed != 0 && !ran) {
            Interlocked.Add(ref Taken.SampledTicks, Stopwatch.GetTimestamp() - timed);
            Interlocked.Increment(ref Taken.Sampled);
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
        RenderTargetManager* scene, NativeGhostFrame? frame, SmokeFrame? smoke, PourFrame? liquid, ScreenMood? mood, SurfaceWish? wish) {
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
                proving.Begin();   // (from its first frame on)
            }
            if(renderer.Now is not { } gpu) {
                if(making.Busy) return;
                proving.Begin();
                var device = (nint)NativeGhostGpu.DeviceOf(context);
                making.TryStart(() => {
                    var from = Stopwatch.GetTimestamp();
                    var made = new NativeGhostGpu((ID3D11Device*)device);
                    if(measured()) Interlocked.Add(ref Taken.InitTicks, Stopwatch.GetTimestamp() - from);
                    return made;
                });
                return;
            }
            var sceneSize = scene == null ? Vector2.Zero : new Vector2(scene->Resolution_Width, scene->Resolution_Height);
            // (what's under the mouse, for a prop that's put down: RpSurface.cs)
            if(wish != null && !picture.Looks.On(now)) try {
                CrashNote.Now?.Section("a look under the mouse");
                if(gpu.Probe(context, backbuffer, sceneDepth, sceneSize, wish) is { } patch) Volatile.Write(ref surfaceSeen, new SurfaceSeen(patch, now));
                if(gpu.Wide is { } wide) Volatile.Write(ref surfaceWide, new SurfaceSeen(wide, now));
                passes.Done();
            } catch(Exception ex) {
                picture.Looks.Start(now);
                proving.Begin();
                Log.Warning(ex, "[props] what's under the mouse can't be read here: by the game's collision for a while");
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
                    if(!logged) Interlocked.Exchange(ref Taken.FirstDrawTicks, elapsed);
                    Interlocked.Add(ref Taken.SubmitTicks, elapsed);
                    Interlocked.Increment(ref Taken.Submits);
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

    private int OnPresent(Hooks mine, IDXGISwapChain* chain, uint sync, uint flags) {
        try { AtPresent(chain); } catch(Exception ex) { Failed(ex); }
        return mine.Shown.Original?.Invoke(chain, sync, flags) ?? 0;
    }

    private void AtPresent(IDXGISwapChain* chain) {
        if((nint)chain == at.Chain) proving.Frame();
        // Idle frames have no pass state to reset. Still finish a frame hidden mid-pass.
        if((nint)chain == at.Chain && (Volatile.Read(ref backbufferAddress) != 0 || looked || Wanted)) lock(gate) {
            backbufferAddress = 0;
            passes.EndFrame();
            looked = false;
        }
    }

    private int OnResize(Hooks mine, IDXGISwapChain* chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags) {
        var original = mine.Resized.Original;
        if(original == null) return 0;
        if((nint)chain != at.Chain) return original(chain, count, width, height, format, flags);
        try { BeforeResize(); } catch(Exception ex) { Failed(ex); }
        try { return original(chain, count, width, height, format, flags); } finally { AfterResize(); }
    }

    private int OnResizeMore(Hooks mine, nint chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags, uint* nodes, void** queues) {
        var original = mine.ResizedMore.Original;
        if(original == null) return 0;
        if(chain != at.More) return original(chain, count, width, height, format, flags, nodes, queues);
        try { BeforeResize(); } catch(Exception ex) { Failed(ex); }
        try { return original(chain, count, width, height, format, flags, nodes, queues); } finally { AfterResize(); }
    }

    private void AfterResize() {
        lock(gate) {
            resizing--;
            logged = false;
        }
    }

    private void BeforeResize() {
        lock(gate) {
            resizing++;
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
