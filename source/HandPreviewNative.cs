using System;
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
        Vector3 Min, Vector3 Max);
    private sealed record NativeGhostFrame(NativeGhostGeometry Geometry, Vector3 Anchor, Vector4 Tint, long At);
    private NativeGhostFrame? nativeGhostFrame;
    private NativeGhostGeometry? nativeGhostGeometry;
    private Task<NativeGhostGeometry?>? nativeGhostWork;
    private HandPreviewResult? nativeGhostQueued;
    private int nativeGhostQueuedGeneration;
    private NativeGhostHost? nativeGhostHost;
    private long nativeGhostRetryAt;
    private long nativeGhostWaitingSince;
    private int nativeGhostGeneration;
    private readonly GhostMesh nativePosed = new();

    private void HideNativeGhost() {
        nativeGhostWaitingSince = 0;
        Volatile.Write(ref nativeGhostFrame, null);
    }

    // (turned off in any window: the hooks go too)
    private void DropUnusedNativeGhost() {
        if(nativeGhostHost == null || config.ShowHandPreview) return;
        HideNativeGhost();
        nativeGhostHost.Dispose();
        nativeGhostHost = null;
        nativeGhostGeometry = null;
        nativeGhostQueued = null;
        nativeGhostRetryAt = 0;
    }

    private void DrawNativeGhost(HandPreviewResult pose, long now) {
        if(now < nativeGhostRetryAt) return;
        if(nativeGhostHost == null) {
            try {
                nativeGhostHost = NativeGhostHost.TryCreate(this);
                if(nativeGhostHost == null) { nativeGhostRetryAt = now + 1000; return; }
            } catch(Exception ex) {
                Log.Warning(ex, "[hands] couldn't start the native preview renderer");
                nativeGhostRetryAt = now + 5000;
                return;
            }
        }
        if(nativeGhostWork is { IsCompleted: true } completed) {
            nativeGhostWork = null;
            try {
                if(completed.GetAwaiter().GetResult() is { } geometry && geometry.Generation == nativeGhostGeneration)
                    nativeGhostGeometry = geometry;
            } catch(Exception ex) {
                Log.Warning(ex, "[hands] couldn't prepare native preview geometry");
                nativeGhostRetryAt = now + 5000;
                HideNativeGhost();
                return;
            }
        }
        var generation = nativeGhostGeneration;
        var current = nativeGhostGeometry;
        if(nativeGhostWork == null && (!ReferenceEquals(nativeGhostQueued, pose) || nativeGhostQueuedGeneration != generation)) {
            nativeGhostQueued = pose;
            nativeGhostQueuedGeneration = generation;
            nativeGhostWork = Task.Run(() => PrepareNativeGhost(pose, generation, current));
        }
        if(current == null || current.Generation != generation || now - current.Pose.Request.At > 350) {
            HideNativeGhost();
            return;
        }
        if(NativeGhostTimedOut(now, nativeGhostHost.LastDraw)) {
            HideNativeGhost();
            nativeGhostRetryAt = now + 5000;
            return;
        }
        Volatile.Write(ref nativeGhostFrame, new NativeGhostFrame(current, handPreviewAnchor, PreviewTint(current.Pose.OutOfReach, now), now));
    }

    private bool NativeGhostTimedOut(long now, long lastDraw) {
        // Allow hook warmup, then pause geometry preparation if the game never draws.
        if(now - lastDraw < 150) nativeGhostWaitingSince = 0;
        else if(nativeGhostWaitingSince == 0) nativeGhostWaitingSince = now;
        return nativeGhostWaitingSince != 0 && now - nativeGhostWaitingSince >= 500;
    }

    private NativeGhostGeometry? PrepareNativeGhost(HandPreviewResult pose, int generation, NativeGhostGeometry? previous) {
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
        private bool disposed, resizing, drew, sawScene, inBackbuffer, recording;
        private long lastDraw, retryAt;
        private nint backbufferAddress;

        public long LastDraw => Volatile.Read(ref lastDraw);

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
            // Before the scene only depth bindings matter. After it, wait for a single
            // colour target. Once inside the backbuffer pass we must see its exit.
            var candidate = count == 1 && depth == null && targets != null;
            if((nint)context == contextAddress && Volatile.Read(ref plugin.nativeGhostFrame) is { } frame &&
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
                                if(Environment.TickCount64 - frame.At < 150)
                                    Run(context, backbuffer, solid, scene, frame);
                            } else if(sawScene && backbufferPass) inBackbuffer = true;
                        }
                    }
                }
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
            RenderTargetManager* scene, NativeGhostFrame frame) {
            var now = Environment.TickCount64;
            if(now < retryAt || backbuffer == null) return;
            recording = true;
            try {
                gpu ??= new NativeGhostGpu(context);
                if(gpu.Draw(context, backbuffer, sceneDepth, scene == null ? 0u : (uint)scene->Resolution_Width,
                    scene == null ? 0u : (uint)scene->Resolution_Height, frame)) {
                    drew = true;
                    Volatile.Write(ref lastDraw, now);
                }
            } catch(Exception ex) {
                Log.Warning(ex, "[hands] native preview drawing failed");
                retryAt = now + 5000;
                gpu?.Dispose();
                gpu = null;
                Volatile.Write(ref lastDraw, 0);
            } finally { recording = false; }
        }

        private int OnPresent(IDXGISwapChain* chain, uint sync, uint flags) {
            // Idle frames have no pass state to reset. Still finish a frame hidden mid-pass.
            if((nint)chain == chainAddress && (Volatile.Read(ref plugin.nativeGhostFrame) != null ||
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
                lock(gate) resizing = false;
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
            lock(gate) { gpu?.Dispose(); gpu = null; }
        }
    }
}
