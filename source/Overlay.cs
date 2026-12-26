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

    private static readonly Guid Texture2DIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private readonly OverlaySlots slots = new();
    private nint contextAddress, chainAddress;
    private readonly object gate = new();
    private readonly GameHook<SetTargets> setTargets = new("the picture's targets");
    private readonly GameHook<Present> present = new("the picture shown");
    private readonly GameHook<Resize> resize = new("the picture resized");
    // (what it's drawn with. Done with: the game's own pictures are let go of at once - its resize fails while one's held - all else on another thread)
    private readonly OverlaySwap<NativeGhostGpu> renderer = new(gpu => gpu.ReleaseTargets(), gpu => gpu.Dispose(), ex => Log.Warning(ex, "[overlay] letting go of the drawing"));
    private readonly LatestJob<NativeGhostGpu> making = new(unwanted => unwanted.Dispose());   // (on another thread: shaders, textures, buffers - it held up a frame)
    private readonly ScenePasses passes = new();       // (the moment for it: the scene on the screen, the game's windows not yet)
    private bool disposed, resizing, recording;
    private volatile bool looked;                      // (something of this frame noted)
    private long lastDraw, lastReached, retryAt;
    private nint backbufferAddress;
    private bool logged;
    private readonly OverlayGate.Proving proving = new(on => CrashNote.Now?.Drawing(on));

    private bool up;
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

    /// <summary>The hooks are there. (They stay, once made: taking them off and on again crashed.)</summary>
    internal bool Up => up;

    /// <summary>The hooks made. False: the game's own isn't ready yet. Throws if they can't be. (Asked for through the gate alone: Plugin.GhostHostReady.)</summary>
    internal bool Start() {
        if(up) return true;
        var device = KernelDevice.Instance();
        if(device == null || device->D3D11DeviceContext == null || device->SwapChain == null ||
           device->SwapChain->DXGISwapChain == null) return false;
        var context = (ID3D11DeviceContext*)device->D3D11DeviceContext;
        var chain = (IDXGISwapChain*)device->SwapChain->DXGISwapChain;
        (contextAddress, chainAddress) = ((nint)context, (nint)chain);
        proving.Begin();   // (before the first: Dalamud turns each on for a moment while it makes it)
        try {
            // omsetrendertargets, present and resizebuffers in the d3d11/dxgi interfaces
            setTargets.Make((nint)context->lpVtbl[33], OnTargets);
            present.Make((nint)chain->lpVtbl[8], OnPresent);
            resize.Make((nint)chain->lpVtbl[13], OnResize);
            resize.On();
            present.On();
            setTargets.On();
            return up = true;
        } catch {
            proving.End();
            HooksOff();
            throw;
        }
    }

    private void HooksOff() {
        up = false;
        try { setTargets.Off(); }
        finally { try { present.Off(); } finally { resize.Off(); } }
    }

    // Each detour: all of ours in a guard, the game's own called once, outside it.

    private void OnTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth) {
        var original = setTargets.Original;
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
        if((nint)context == contextAddress && Wanted && on() && passes.Wants(count, targets, depth)) {
            lock(gate) {
                // (drawing sets targets itself, and comes by here again: those let through)
                if(!disposed && !resizing && !recording && Environment.TickCount64 >= Volatile.Read(ref retryAt)) {
                    var device = KernelDevice.Instance();
                    if(device != null && device->RequestResolutionChange == 0 && device->SwapChain != null &&
                       (nint)device->SwapChain->DXGISwapChain == chainAddress) {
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
        if(((IDXGISwapChain*)chainAddress)->GetBuffer(0, &iid, &buffer).FAILED || buffer == null) return null;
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

    private int OnPresent(IDXGISwapChain* chain, uint sync, uint flags) {
        try { AtPresent(chain); } catch(Exception ex) { Failed(ex); }
        return present.Original?.Invoke(chain, sync, flags) ?? 0;
    }

    private void AtPresent(IDXGISwapChain* chain) {
        if((nint)chain == chainAddress) proving.Frame();
        // Idle frames have no pass state to reset. Still finish a frame hidden mid-pass.
        if((nint)chain == chainAddress && (Volatile.Read(ref backbufferAddress) != 0 || looked || Wanted)) lock(gate) {
            backbufferAddress = 0;
            passes.EndFrame();
            looked = false;
        }
    }

    private int OnResize(IDXGISwapChain* chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags) {
        var original = resize.Original;
        if(original == null) return 0;
        if((nint)chain != chainAddress) return original(chain, count, width, height, format, flags);
        try { BeforeResize(); } catch(Exception ex) { Failed(ex); }
        try { return original(chain, count, width, height, format, flags); }
        finally {
            lock(gate) {
                resizing = false;
                logged = false;
            }
        }
    }

    private void BeforeResize() {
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
