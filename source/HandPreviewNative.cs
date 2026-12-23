using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Hooking;
using KernelDevice = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using TerraFX.Interop.DirectX;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private sealed record NativeGhostGeometry(HandPreviewResult Pose, int Generation, GhostVertex[] Vertices, int[] Indices,
        Vector3 Min, Vector3 Max, GhostSkinPose? Skin = null);
    private sealed record NativeGhostFrame(NativeGhostGeometry Geometry, Vector3 Anchor, Vector4 Tint, long At, bool AtOnce = false);
    private NativeGhostFrame? nativeGhostFrame;
    private NativeGhostGeometry? nativeGhostGeometry;
    private Task<NativeGhostGeometry?>? nativeGhostWork;
    private HandPreviewResult? nativeGhostQueued;
    private int nativeGhostQueuedGeneration;
    private NativeGhostHost? nativeGhostHost;
    private long nativeGhostRetryAt;
    private int nativeGhostGeneration;
    // What went wrong drawing it, one after another with none drawn between: so many, and it's turned off (GhostTrouble).
    private int ghostTroubles;
    private string? ghostDrawProblem;                 // (from the graphics hook: said by the UI)
    private const int GhostTroublesMost = 4;
    private long nativeGhostWaitingSince;
    // The D3D hook runs outside the UI profiler. Drain its counters in PerfFrame.
    private long previewSubmitTicks, previewSubmits, previewRasterPixels;
    private readonly GhostMesh nativePosed = new();
    private GhostSkinMesh? nativeSkinMesh;           // (the worker's: the mesh as it stays on the card)

    private void HideNativeGhost() {
        nativeGhostWaitingSince = 0;
        Volatile.Write(ref nativeGhostFrame, null);
    }

    // (turned off in any window: the hooks go too)
    private void DropUnusedNativeGhost() {
        if(nativeGhostHost == null || config.ShowHandPreview || config.ShowPosePreview || SmokeNow != null) return;
        HideNativeGhost();
        Volatile.Write(ref handleGhostFrame, null);
        nativeGhostHost.Dispose();
        nativeGhostHost = null;
        nativeGhostGeometry = null;
        nativeGhostQueued = null;
        nativeGhostRetryAt = 0;
    }

    /// <summary>The ghost couldn't be drawn, and why. A few times running (or something that won't change): the preview's
    /// turned off, and you're told - there's no other way it's drawn.</summary>
    private void GhostTrouble(string why, long now, bool forGood = false) {
        HideNativeGhost();
        nativeGhostRetryAt = now + 5000;
        ghostTroubles++;
        Log.Warning($"[hands] preview, {ghostTroubles} of {GhostTroublesMost}: {why}");
        if(!forGood && ghostTroubles < GhostTroublesMost) return;
        ghostTroubles = 0;
        config.ShowHandPreview = mainConfig.ShowHandPreview = config.ShowPosePreview = mainConfig.ShowPosePreview = false;
        Save();
        Chat.Print($"[Slappy & Grabby] The hand previews turned themselves off because they couldn't be drawn: {why} You can turn them back on in the settings.");
    }

    /// <summary>The drawing in place, or put there. False: not now - or it's gone wrong, and that's been said.</summary>
    private bool GhostHostReady(long now) {
        if(Interlocked.Exchange(ref ghostDrawProblem, null) is { } problem) { GhostTrouble(problem, now, problem == GhostNoSmoothing); return false; }
        if(now < nativeGhostRetryAt) return false;
        if(nativeGhostHost != null) return true;
        try {
            nativeGhostHost = NativeGhostHost.TryCreate(this);
            if(nativeGhostHost != null) return true;
            nativeGhostRetryAt = now + 1000;   // (the game's own not ready yet)
        } catch(Exception ex) { GhostTrouble($"its drawing couldn't be started ({ex.Message}).", now); }
        return false;
    }

    private void DrawNativeGhost(HandPreviewResult pose, long now) {
        if(!GhostHostReady(now)) return;
        if(nativeGhostWork is { IsCompleted: true } completed) {
            nativeGhostWork = null;
            try {
                if(completed.GetAwaiter().GetResult() is { } geometry && geometry.Generation == nativeGhostGeneration)
                    nativeGhostGeometry = geometry;
            } catch(Exception ex) {
                GhostTrouble($"the hand's shape couldn't be made ready ({ex.Message}).", now);
                return;
            }
        }
        var generation = nativeGhostGeneration;
        var current = nativeGhostGeometry;
        if(nativeGhostWork == null && (!ReferenceEquals(nativeGhostQueued, pose) || nativeGhostQueuedGeneration != generation)) {
            nativeGhostQueued = pose;
            nativeGhostQueuedGeneration = generation;
            var byCpu = ghostPosedByCpu;
            nativeGhostWork = Task.Run(() => PrepareNativeGhost(pose, generation, current, byCpu));
        }
        if(current == null || current.Generation != generation || now - current.Pose.Request.At > 350) {
            HideNativeGhost();
            return;
        }
        if(now - nativeGhostHost!.LastDraw < 150) ghostTroubles = 0;
        // (the moment to draw it came, but there was nothing to see - off the screen: no trouble)
        if(NativeGhostTimedOut(now, Math.Max(nativeGhostHost.LastDraw, nativeGhostHost.LastReached))) {
            GhostTrouble("the moment to draw it in the game's picture never came (something else drawing over the game can do that).", now);
            return;
        }
        Volatile.Write(ref nativeGhostFrame, new NativeGhostFrame(current, handPreviewAnchor, PreviewTint(current.Pose.OutOfReach, now), now));
    }

    private const string GhostNoSmoothing = "the game's picture is drawn in a way it can't be put into (multisampled).";

    private bool NativeGhostTimedOut(long now, long lastDraw) {
        // Allow hook warmup, then stop preparing meshes if the game never draws one.
        if(now - lastDraw < 150) nativeGhostWaitingSince = 0;
        else if(nativeGhostWaitingSince == 0) nativeGhostWaitingSince = now;
        return nativeGhostWaitingSince != 0 && now - nativeGhostWaitingSince >= 500;
    }

    /// <summary>The ghost for the card to pose itself: only its bones worked out here. Null: it can't (no skin read - the
    /// plain shapes - or too many bones); the processor poses it then.</summary>
    private NativeGhostGeometry? PrepareSkinnedGhost(HandPreviewResult pose, int generation, NativeGhostGeometry? previous) {
        var skins = pose.Mesh.Skins;
        if(skins.Count == 0 || pose.Mesh.Indices.Count != 0) return null;
        var mesh = nativeSkinMesh;
        if(mesh == null || !GhostSkinFits(mesh, skins)) nativeSkinMesh = mesh = MakeGhostSkin(skins);
        if(mesh == null || !GhostSkinBonesOf(mesh, skins, pose.Anchor, out var bones)) return null;
        if(previous is { Skin: { } had } && previous.Generation == generation && ReferenceEquals(had.Mesh, mesh) && had.Bones.AsSpan().SequenceEqual(bones))
            return previous with { Pose = pose };
        GhostSkinBox(mesh, bones, out var min, out var max);
        return new NativeGhostGeometry(pose, generation, Array.Empty<GhostVertex>(), Array.Empty<int>(), min, max, new GhostSkinPose(mesh, bones));
    }

    private NativeGhostGeometry? PrepareNativeGhost(HandPreviewResult pose, int generation, NativeGhostGeometry? previous, bool byCpu = false) {
        if(!byCpu && PrepareSkinnedGhost(pose, generation, previous) is { } skinned) return skinned;
        if(previous?.Skin != null) previous = null;
        var mesh = nativePosed;
        mesh.Vertices.Clear();
        mesh.Indices.Clear();
        mesh.Vertices.AddRange(pose.Mesh.Vertices);
        mesh.Indices.AddRange(pose.Mesh.Indices);
        foreach(var skin in pose.Mesh.Skins) SkinGhostHand(mesh, skin, nativeScratch);
        if(mesh.Indices.Count == 0) return null;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for(var i = 0; i < mesh.Vertices.Count; i++) {
            var vertex = mesh.Vertices[i];
            var at = vertex.At - pose.Anchor;
            min = Vector3.Min(min, at);
            max = Vector3.Max(max, at);
            mesh.Vertices[i] = vertex with { At = at };
        }
        // Published arrays are immutable. Compare here, off the render thread, before copying.
        var sameIndices = previous != null && previous.Generation == generation &&
            CollectionsMarshal.AsSpan(mesh.Indices).SequenceEqual(previous.Indices);
        if(sameIndices && previous!.Pose.SkinRead == pose.SkinRead &&
           CollectionsMarshal.AsSpan(mesh.Vertices).SequenceEqual(previous.Vertices))
            return previous with { Pose = pose };
        return new NativeGhostGeometry(pose, generation, mesh.Vertices.ToArray(),
            sameIndices ? previous!.Indices : mesh.Indices.ToArray(), min, max);
    }

    private sealed unsafe class NativeGhostHost : IDisposable {
        private delegate void SetTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth);
        private delegate int Present(IDXGISwapChain* chain, uint sync, uint flags);
        private delegate int Resize(IDXGISwapChain* chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags);

        private static readonly Guid Texture2DIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        private readonly Plugin plugin;
        private readonly nint contextAddress, chainAddress;
        private readonly object gate = new();
        private Hook<SetTargets>? targetHook;
        private Hook<Present>? presentHook;
        private Hook<Resize>? resizeHook;
        private NativeGhostGpu? gpu;
        private Task<NativeGhostGpu>? making;              // (on another thread: shaders, textures, buffers - it held up a frame)
        private bool disposed, resizing, drew, sawScene, inBackbuffer, recording;
        private long lastDraw, lastReached, retryAt;
        private nint backbufferAddress;
        private volatile bool lastDepth;
        private bool logged;

        public long LastDraw => Volatile.Read(ref lastDraw);
        public long LastReached => Volatile.Read(ref lastReached);   // (when it last came to drawing one, drawn or not)
        public bool LastDepth => lastDepth;
        public bool SkinnedOnGpu { get; private set; }   // (the last one drawn: posed by the card)

        private NativeGhostHost(Plugin plugin, nint contextAddress, nint chainAddress) {
            this.plugin = plugin;
            this.contextAddress = contextAddress;
            this.chainAddress = chainAddress;
        }

        public static NativeGhostHost? TryCreate(Plugin plugin) {
            var device = KernelDevice.Instance();
            if(device == null || device->D3D11DeviceContext == null || device->SwapChain == null ||
               device->SwapChain->DXGISwapChain == null) return null;
            var context = (ID3D11DeviceContext*)device->D3D11DeviceContext;
            var chain = (IDXGISwapChain*)device->SwapChain->DXGISwapChain;
            var host = new NativeGhostHost(plugin, (nint)context, (nint)chain);
            try {
                // omsetrendertargets, present and resizebuffers in the d3d11/dxgi interfaces
                host.targetHook = Interop.HookFromAddress<SetTargets>((nint)context->lpVtbl[33], host.OnTargets);
                host.presentHook = Interop.HookFromAddress<Present>((nint)chain->lpVtbl[8], host.OnPresent);
                host.resizeHook = Interop.HookFromAddress<Resize>((nint)chain->lpVtbl[13], host.OnResize);
                host.resizeHook.Enable();
                host.presentHook.Enable();
                host.targetHook.Enable();
                return host;
            } catch {
                host.Dispose();
                throw;
            }
        }

        private void OnTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth) {
            var original = targetHook!.Original;
            // (perf timings: how often this is called, and one call in 16 timed - every one timed would cost more than it does)
            var timed = 0L;
            if(plugin.perfOn && (Interlocked.Increment(ref plugin.targetCalls) & 15) == 0) timed = Stopwatch.GetTimestamp();
            var ran = false;
            // Before the scene only depth bindings matter. After it, wait for a single
            // colour target. Once inside the backbuffer pass we must see its exit.
            var candidate = count == 1 && depth == null && targets != null;
            var frame = plugin.GhostFrameNow;
            var smoke = plugin.SmokeNow;
            if((nint)context == contextAddress && (frame != null || smoke != null) &&
               !Volatile.Read(ref drew) && (Volatile.Read(ref inBackbuffer) ||
                   (Volatile.Read(ref sawScene) ? candidate : depth != null))) {
                lock(gate) {
                    if(!disposed && !resizing && !recording && !drew) {
                        var device = KernelDevice.Instance();
                        if(device != null && device->RequestResolutionChange == 0 && device->SwapChain != null &&
                           (nint)device->SwapChain->DXGISwapChain == chainAddress) {
                            var backbuffer = (candidate || inBackbuffer) ? GetBackbuffer() : null;
                            bool backbufferPass = candidate && backbuffer != null &&
                                IsResource(targets[0], backbuffer);
                            var scene = RenderTargetManager.Instance();
                            var solid = scene == null || scene->DepthStencil == null ? null : (ID3D11Texture2D*)scene->DepthStencil->D3D11Texture2D;
                            var scenePass = depth != null && solid != null && IsResource((ID3D11View*)depth, solid);
                            if(scenePass) { sawScene = true; inBackbuffer = false; }
                            else if(inBackbuffer && !backbufferPass) {
                                inBackbuffer = false;
                                var late = Environment.TickCount64 - 150;
                                if(frame != null && frame.At <= late) frame = null;
                                if(smoke != null && smoke.At <= late) smoke = null;
                                if(frame != null || smoke != null) {
                                    ran = true;   // (timed by itself)
                                    Run(context, backbuffer, solid, scene, frame, smoke);
                                }
                            } else if(sawScene && backbufferPass) inBackbuffer = true;
                        }
                    }
                }
            }
            if(timed != 0 && !ran) {
                Interlocked.Add(ref plugin.targetSampledTicks, Stopwatch.GetTimestamp() - timed);
                Interlocked.Increment(ref plugin.targetSampled);
            }
            original(context, count, targets, depth);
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

        private static bool IsResource(ID3D11RenderTargetView* view, ID3D11Texture2D* texture) => IsResource((ID3D11View*)view, texture);

        private static bool IsResource(ID3D11View* view, ID3D11Texture2D* texture) {
            if(view == null) return false;
            ID3D11Resource* resource = null;
            view->GetResource(&resource);
            var match = resource == (ID3D11Resource*)texture;
            if(resource != null) resource->Release();
            return match;
        }

        private void Run(ID3D11DeviceContext* context, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth,
            RenderTargetManager* scene, NativeGhostFrame? frame, SmokeFrame? smoke) {
            var now = Environment.TickCount64;
            if(now < retryAt || backbuffer == null) return;
            if(frame != null) Volatile.Write(ref lastReached, now);
            recording = true;
            var started = plugin.perfOn ? Stopwatch.GetTimestamp() : 0;
            try {
                if(gpu == null) {
                    if(making == null) {
                        var device = (nint)NativeGhostGpu.DeviceOf(context);
                        making = Task.Run(() => {
                            var from = Stopwatch.GetTimestamp();
                            var made = new NativeGhostGpu((ID3D11Device*)device) { Seen = plugin.SmokeViewSeen };
                            try { made.ReadySmoke(); } catch(Exception) { made.Dispose(); throw; }
                            if(plugin.perfOn) Interlocked.Add(ref plugin.initTicks, Stopwatch.GetTimestamp() - from);
                            return made;
                        });
                        return;
                    }
                    if(!making.IsCompleted) return;
                    var done = making;
                    making = null;
                    gpu = done.GetAwaiter().GetResult();
                }
                if(smoke != null && gpu.DrawSmoke(context, backbuffer, sceneDepth, scene == null ? 0u : (uint)scene->Resolution_Width,
                    scene == null ? 0u : (uint)scene->Resolution_Height, smoke)) drew = true;
                if(frame != null && gpu.Draw(context, backbuffer, sceneDepth, scene == null ? 0u : (uint)scene->Resolution_Width,
                    scene == null ? 0u : (uint)scene->Resolution_Height, frame, started != 0)) {
                    drew = true;
                    if(started != 0) {
                        var elapsed = Stopwatch.GetTimestamp() - started;
                        if(!logged) Interlocked.Exchange(ref plugin.firstDrawTicks, elapsed);
                        if(gpu.UploadTicks != 0) Interlocked.Add(ref plugin.uploadTicks, gpu.UploadTicks);
                        Interlocked.Add(ref plugin.previewSubmitTicks, elapsed);
                        Interlocked.Add(ref plugin.previewRasterPixels, gpu.RasterPixels);
                        Interlocked.Increment(ref plugin.previewSubmits);
                    }
                    lastDepth = gpu.HasSceneDepth;
                    SkinnedOnGpu = frame.Geometry.Skin != null;
                    Volatile.Write(ref lastDraw, now);
                    if(!logged) {
                        logged = true;
                        Log.Information(lastDepth ? "[hands] native preview drawing with scene depth" :
                            "[hands] native preview drawing with hand depth only");
                    }
                }
            } catch(Exception ex) {
                Log.Warning(ex, "[hands] native preview drawing failed");
                Volatile.Write(ref plugin.ghostDrawProblem, ex.Message);
                retryAt = now + 5000;
                gpu?.Dispose();
                gpu = null;
                Volatile.Write(ref lastDraw, 0);
            } finally { recording = false; }
        }

        private int OnPresent(IDXGISwapChain* chain, uint sync, uint flags) {
            // Idle frames have no pass state to reset. Still finish a frame hidden mid-pass.
            if((nint)chain == chainAddress && (plugin.GhostFrameNow != null || plugin.SmokeNow != null ||
                Volatile.Read(ref backbufferAddress) != 0 || Volatile.Read(ref sawScene))) lock(gate) {
                backbufferAddress = 0;
                sawScene = inBackbuffer = drew = false;
            }
            return presentHook!.Original(chain, sync, flags);
        }

        private int OnResize(IDXGISwapChain* chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags) {
            var original = resizeHook!.Original;
            if((nint)chain != chainAddress) return original(chain, count, width, height, format, flags);
            lock(gate) {
                resizing = true;
                backbufferAddress = 0;
                sawScene = inBackbuffer = drew = false;
                Volatile.Write(ref lastDraw, 0);
                gpu?.Dispose();
                gpu = null;
            }
            try { return original(chain, count, width, height, format, flags); }
            finally {
                lock(gate) {
                    resizing = false;
                    logged = false;
                }
            }
        }

        public void Dispose() {
            lock(gate) {
                if(disposed) return;
                disposed = true;
            }
            targetHook?.Dispose();
            presentHook?.Dispose();
            resizeHook?.Dispose();
            lock(gate) {
                gpu?.Dispose();
                gpu = null;
                // (one on its way: waited for, and let go of)
                try { if(making?.Wait(TimeSpan.FromSeconds(5)) == true) making.Result.Dispose(); } catch(Exception) { }
                making = null;
            }
        }
    }
}
