using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Aftertouch.Render;
using Aftertouch.Scheduler;
using Dalamud.Hooking;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using KernelDevice = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using TerraFX.Interop.DirectX;
using OverlayVertex = Aftertouch.Render.SkinVertex;   // (SkinVertex is taken: SkinPoints.cs)

namespace GrabbySlappy;

public sealed partial class Plugin {
    // Bones: from the mesh's rest pose to the world round the anchor. Posed by the processor, the mesh is made as it stands
    // and its one bone leaves it there; Posed and Indices are kept to tell whether the next one differs.
    private sealed record NativeGhostGeometry(HandPreviewResult Pose, int Generation, SkinnedMesh Mesh, Matrix4x4[] Bones,
        GhostVertex[]? Posed = null, int[]? Indices = null);
    private static readonly Matrix4x4[] AsItStands = [Matrix4x4.Identity];
    private sealed record NativeGhostFrame(NativeGhostGeometry Geometry, Vector3 Anchor, Vector4 Tint, long At);
    private NativeGhostFrame? nativeGhostFrame;
    private NativeGhostGeometry? nativeGhostGeometry;
    private readonly LatestJob<NativeGhostGeometry?> nativeGhostWork = new();
    private HandPreviewResult? nativeGhostQueued;
    private int nativeGhostQueuedGeneration;
    private NativeGhostHost? nativeGhostHost;
    private long nativeGhostRetryAt;
    private long nativeGhostWaitingSince;
    // The D3D hook runs outside the UI profiler. Drain its counters in PerfFrame.
    private long previewSubmitTicks, previewSubmits;
    private readonly GhostMesh nativePosed = new();
    private GhostSkinMesh? nativeSkinMesh;           // (the worker's: the mesh as it stays on the card)
    private readonly List<SkinnedMesh> nativeMeshes = new();   // (all there are: the worker adds, they're let go between its jobs)

    private void HideNativeGhost() {
        nativeGhostWaitingSince = 0;
        Volatile.Write(ref nativeGhostFrame, null);
    }

    // (turned off in any window: the hooks go too)
    private void DropUnusedNativeGhost() {
        if(nativeGhostHost != null && !(config.HandPreviewGpu && config.ShowHandPreview)) DropNativeGhost();
    }

    private void DropNativeGhost() {
        HideNativeGhost();
        var ended = nativeGhostWork.Drain(TimeSpan.FromSeconds(5));
        nativeGhostHost?.Dispose();
        nativeGhostHost = null;
        nativeGhostGeometry = null;
        nativeGhostQueued = null;
        nativeGhostRetryAt = 0;
        if(!ended) return;
        nativeSkinMesh = null;
        DropOldGhostMeshes();
    }

    /// <summary>Only while no job runs. The one shown and the worker's own stay.</summary>
    private void DropOldGhostMeshes() {
        for(var i = nativeMeshes.Count - 1; i >= 0; i--) {
            var mesh = nativeMeshes[i];
            if(ReferenceEquals(mesh, nativeGhostGeometry?.Mesh) || ReferenceEquals(mesh, nativeSkinMesh?.OnCard)) continue;
            mesh.Dispose();
            nativeMeshes.RemoveAt(i);
        }
    }

    private bool TryDrawNativeGhost(HandPreviewResult pose, long now) {
        if(!config.HandPreviewGpu || now < nativeGhostRetryAt) return false;
        if(nativeGhostHost == null) {
            try {
                nativeGhostHost = NativeGhostHost.TryCreate(this);
                if(nativeGhostHost == null) { nativeGhostRetryAt = now + 1000; return false; }
            } catch(Exception ex) {
                Log.Warning(ex, "[hands] couldn't start the native preview renderer");
                nativeGhostRetryAt = now + 5000;
                return false;
            }
        }
        bool ready;
        try {
            ready = nativeGhostHost.Prepare();
            if(nativeGhostWork.TryTake(out var made) && made?.Generation == ghostImageGeneration) nativeGhostGeometry = made;
        } catch(Exception ex) {
            Log.Warning(ex, "[hands] couldn't prepare the native preview");
            nativeGhostRetryAt = now + 5000;
            HideNativeGhost();
            return false;
        }
        var generation = ghostImageGeneration;
        var current = nativeGhostGeometry;
        if(!nativeGhostWork.Busy && (!ReferenceEquals(nativeGhostQueued, pose) || nativeGhostQueuedGeneration != generation)) {
            DropOldGhostMeshes();
            nativeGhostQueued = pose;
            nativeGhostQueuedGeneration = generation;
            var byCpu = ghostPosedByCpu;
            var host = nativeGhostHost;
            nativeGhostWork.TryStart(() => PrepareNativeGhost(host, pose, generation, current, byCpu));
        }
        if(!ready || current == null || current.Generation != generation || now - current.Pose.Request.At > 350) {
            HideNativeGhost();
            return false;
        }
        if(NativeGhostTimedOut(now, nativeGhostHost.LastDraw)) {
            HideNativeGhost();
            nativeGhostRetryAt = now + 5000;
            return false;
        }
        Volatile.Write(ref nativeGhostFrame, new NativeGhostFrame(current, handPreviewAnchor, PreviewTint(current.Pose.OutOfReach, now), now));
        return now - nativeGhostHost.LastDraw < 150;
    }

    private bool NativeGhostTimedOut(long now, long lastDraw) {
        // Allow hook warmup, but don't keep preparing two meshes if the game never draws one.
        if(now - lastDraw < 150) nativeGhostWaitingSince = 0;
        else if(nativeGhostWaitingSince == 0) nativeGhostWaitingSince = now;
        return nativeGhostWaitingSince != 0 && now - nativeGhostWaitingSince >= 500;
    }

    /// <summary>The ghost for the card to pose itself: only its bones worked out here. Null: it can't (no skin read - the
    /// plain shapes - or too many bones); the processor poses it then.</summary>
    private unsafe NativeGhostGeometry? PrepareSkinnedGhost(NativeGhostHost host, HandPreviewResult pose, int generation, NativeGhostGeometry? previous) {
        var skins = pose.Mesh.Skins;
        if(skins.Count == 0 || pose.Mesh.Indices.Count != 0) return null;
        var mesh = nativeSkinMesh;
        if(mesh == null || !GhostSkinFits(mesh, skins)) {
            nativeSkinMesh = mesh = MakeGhostSkin(skins, host.Device);
            if(mesh != null) nativeMeshes.Add(mesh.OnCard);
        }
        if(mesh == null || !GhostSkinBonesOf(mesh, skins, pose.Anchor, out var bones)) return null;
        if(previous != null && previous.Generation == generation && ReferenceEquals(previous.Mesh, mesh.OnCard) && previous.Bones.AsSpan().SequenceEqual(bones))
            return previous with { Pose = pose };
        return new NativeGhostGeometry(pose, generation, mesh.OnCard, bones);
    }

    private unsafe NativeGhostGeometry? PrepareNativeGhost(NativeGhostHost host, HandPreviewResult pose, int generation, NativeGhostGeometry? previous, bool byCpu) {
        if(!byCpu && PrepareSkinnedGhost(host, pose, generation, previous) is { } skinned) return skinned;
        var mesh = nativePosed;
        mesh.Vertices.Clear();
        mesh.Indices.Clear();
        mesh.Vertices.AddRange(pose.Mesh.Vertices);
        mesh.Indices.AddRange(pose.Mesh.Indices);
        foreach(var skin in pose.Mesh.Skins) SkinGhostHand(mesh, skin, nativeScratch);
        if(mesh.Indices.Count == 0) return null;
        var points = CollectionsMarshal.AsSpan(mesh.Vertices);
        var indices = CollectionsMarshal.AsSpan(mesh.Indices);
        foreach(ref var point in points) point = point with { At = point.At - pose.Anchor };
        if(previous?.Posed != null && previous.Generation == generation && previous.Pose.SkinRead == pose.SkinRead &&
           indices.SequenceEqual(previous.Indices) && points.SequenceEqual(previous.Posed))
            return previous with { Pose = pose };
        var vertices = new OverlayVertex[points.Length];
        for(var i = 0; i < vertices.Length; i++) {
            ref var vertex = ref vertices[i];
            vertex.RestA = points[i].At;
            vertex.WeightsA[0] = 1f;
            vertex.Opacity = points[i].Opacity;
        }
        var made = new SkinnedMesh(host.Device, vertices, indices, AsItStands.Length);
        nativeMeshes.Add(made);
        return new NativeGhostGeometry(pose, generation, made, AsItStands, points.ToArray(), indices.ToArray());
    }

    private sealed unsafe class NativeGhostHost : IDisposable {
        private delegate void SetTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth);
        private delegate int Present(IDXGISwapChain* chain, uint sync, uint flags);
        private delegate int Resize(IDXGISwapChain* chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags);

        private static readonly Guid Texture2DIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        private readonly Plugin plugin;
        private readonly nint contextAddress, chainAddress;
        public readonly ID3D11Device* Device;   // (the game's: it outlives us)
        private readonly object gate = new();
        private readonly ScenePasses passes = new();
        private readonly LatestJob<OverlayRenderer> making = new();
        private Hook<SetTargets>? targetHook;
        private Hook<Present>? presentHook;
        private Hook<Resize>? resizeHook;
        private OverlayRenderer? renderer;
        private OverlayRenderer? made;   // (the last one made, whether it was ever taken or not: Dispose lets go of it)
        private bool disposed, resizing, recording;
        private long lastDraw, retryAt;
        private nint backbufferAddress;
        private volatile bool lastDepth;
        private bool logged;

        public long LastDraw => Volatile.Read(ref lastDraw);
        public bool LastDepth => lastDepth;
        public bool SkinnedOnGpu { get; private set; }   // (the last one drawn: posed by the card)

        private NativeGhostHost(Plugin plugin, nint contextAddress, nint chainAddress) {
            this.plugin = plugin;
            this.contextAddress = contextAddress;
            this.chainAddress = chainAddress;
            ID3D11Device* device = null;
            ((ID3D11DeviceContext*)contextAddress)->GetDevice(&device);
            if(device == null) throw new InvalidOperationException("The game device is missing.");
            device->Release();
            Device = device;
        }

        /// <summary>Each frame, from the UI: the renderer made on a worker, as that takes a while. Whether it's there.
        /// Rethrows what went wrong making it.</summary>
        public bool Prepare() {
            lock(gate) {
                if(disposed || Environment.TickCount64 < retryAt) return false;
                if(renderer != null || making.TryTake(out renderer)) return true;
                making.TryStart(() => {
                    var started = Stopwatch.GetTimestamp();
                    made = new OverlayRenderer(Device);
                    if(plugin.perfOn) Interlocked.Add(ref plugin.initTicks, Stopwatch.GetTimestamp() - started);
                    return made;
                });
                return false;
            }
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
            // (recording: our own calls, from inside Draw)
            if((nint)context == contextAddress && Volatile.Read(ref plugin.nativeGhostFrame) is { } frame && passes.Wants(count, targets, depth)) {
                lock(gate) {
                    if(!disposed && !resizing && !recording) {
                        var device = KernelDevice.Instance();
                        if(device != null && device->RequestResolutionChange == 0 && device->SwapChain != null &&
                           (nint)device->SwapChain->DXGISwapChain == chainAddress) {
                            var backbuffer = GetBackbuffer();
                            var scene = RenderTargetManager.Instance();
                            var solid = scene == null || scene->DepthStencil == null ? null : (ID3D11Texture2D*)scene->DepthStencil->D3D11Texture2D;
                            if(passes.Next(count, targets, depth, solid, backbuffer) && Environment.TickCount64 - frame.At < 150) {
                                ran = true;   // (timed by itself)
                                Run(context, backbuffer, solid, scene, frame);
                            }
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

        private void Run(ID3D11DeviceContext* context, ID3D11Texture2D* backbuffer, ID3D11Texture2D* sceneDepth,
            RenderTargetManager* scene, NativeGhostFrame frame) {
            var now = Environment.TickCount64;
            var control = GameControl.Instance();
            if(renderer == null || backbuffer == null || control == null || !CameraPosition(out var camera)) return;
            recording = true;
            var started = plugin.perfOn ? Stopwatch.GetTimestamp() : 0;
            try {
                var sceneSize = scene == null ? Vector2.Zero : new Vector2(scene->Resolution_Width, scene->Resolution_Height);
                if(renderer.Draw(context, backbuffer, sceneDepth, sceneSize, new OverlayFrame {
                    Mesh = frame.Geometry.Mesh, Bones = frame.Geometry.Bones, Generation = frame.Geometry.Generation, Anchor = frame.Anchor,
                    Tint = frame.Tint, ViewProjection = control->ViewProjectionMatrix, Camera = camera, Time = Stopwatch.GetTimestamp(),
                })) {
                    passes.Done();
                    if(started != 0) {
                        var elapsed = Stopwatch.GetTimestamp() - started;
                        if(!logged) Interlocked.Exchange(ref plugin.firstDrawTicks, elapsed);
                        Interlocked.Add(ref plugin.previewSubmitTicks, elapsed);
                        Interlocked.Increment(ref plugin.previewSubmits);
                    }
                    lastDepth = renderer.HasSceneDepth;
                    SkinnedOnGpu = frame.Geometry.Posed == null;
                    Volatile.Write(ref lastDraw, now);
                    if(!logged) {
                        logged = true;
                        Log.Information(lastDepth ? "[hands] native preview drawing with scene depth" :
                            "[hands] native preview drawing with hand depth only");
                    }
                }
            } catch(Exception ex) {
                Log.Warning(ex, "[hands] native preview drawing failed");
                retryAt = now + 5000;
                renderer.Dispose();
                renderer = null;
                Volatile.Write(ref lastDraw, 0);
            } finally { recording = false; }
        }

        private int OnPresent(IDXGISwapChain* chain, uint sync, uint flags) {
            if((nint)chain == chainAddress) lock(gate) {
                backbufferAddress = 0;
                passes.EndFrame();
            }
            return presentHook!.Original(chain, sync, flags);
        }

        private int OnResize(IDXGISwapChain* chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags) {
            var original = resizeHook!.Original;
            if((nint)chain != chainAddress) return original(chain, count, width, height, format, flags);
            lock(gate) {
                resizing = true;
                backbufferAddress = 0;
                passes.EndFrame();
                Volatile.Write(ref lastDraw, 0);
                renderer?.ReleaseTargets();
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
            // (first: making a renderer goes through the hooks too)
            var ended = making.Drain(TimeSpan.FromSeconds(5));
            targetHook?.Dispose();
            presentHook?.Dispose();
            resizeHook?.Dispose();
            lock(gate) {
                renderer = null;
                if(ended) made?.Dispose();
            }
        }
    }
}
