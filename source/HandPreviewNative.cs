using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Aftertouch.Render;
using Aftertouch.Scheduler;
using Dalamud.Bindings.ImGui;
using Dalamud.Hooking;
using KernelDevice = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using TerraFX.Interop.DirectX;
using static GrabbySlappy.GameHooks;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal sealed record NativeGhostGeometry(HandPreviewResult Pose, int Generation, GhostSkinPose Skin);
    internal sealed record NativeGhostFrame(NativeGhostGeometry Geometry, Vector3 Anchor, Vector4 Tint, long At, bool AtOnce = false);
    private NativeGhostFrame? nativeGhostFrame;
    private NativeGhostGeometry? nativeGhostGeometry;
    private Task<NativeGhostGeometry?>? nativeGhostWork;
    private HandPreviewResult? nativeGhostQueued;
    private int nativeGhostQueuedGeneration;
    private NativeGhostHost? nativeGhostHost;
    private int nativeGhostGeneration;
    // Whether anything may be drawn in the game's picture, and what went wrong with it (OverlayGate.cs).
    private readonly OverlayGate picture = new();
    /// <summary>Drawing in the game's picture: not turned off, by you or by trouble. (Yours always: the graphics hook asks too.)</summary>
    private bool PictureOn => mainConfig.DrawInPicture && picture.Off == null;
    private bool PreviewsOn => mainConfig.ShowHandPreview || mainConfig.ShowPosePreview;
    private long nativeGhostWaitingSince;
    // The D3D hook runs outside the UI profiler. Drain its counters in PerfFrame.
    private long previewSubmitTicks, previewSubmits;
    private readonly GhostMesh nativePosed = new();
    private GhostSkinMesh? nativeSkinMesh, nativePlainMesh;   // (the worker's: the mesh as it stays on the card)

    private void HideNativeGhost() {
        nativeGhostWaitingSince = 0;
        Volatile.Write(ref nativeGhostFrame, null);
    }

    // (nobody wants it any more, or it's off. The hooks stay, once made: taking them off and on again crashed)
    private void DropUnusedNativeGhost() {
        if(nativeGhostHost == null || PictureOn && (PreviewsOn || SmokeNow != null || PourNow != null || MoodNow != null || SurfaceWanted != null)) return;
        HideNativeGhost();
        Volatile.Write(ref handleGhostFrame, null);
        nativeGhostGeometry = null;
        nativeGhostQueued = null;
        picture.RestTill(0);
    }

    /// <summary>It couldn't be drawn, and why. A few times running (or something that won't change): it's off till the next start,
    /// and you're told - there's no other way it's drawn. No setting's touched.</summary>
    /// <param name="sent">What the support log has of it, if <paramref name="why"/> is what an error says.</param>
    private void GhostTrouble(string why, long now, bool forGood = false, Exception? ex = null, string? sent = null) {
        HideNativeGhost();
        var what = new Instead(why, sent ?? why);
        if(ex != null) why = $"{why} ({ex.Message}).";
        var off = picture.Trouble(why, now, forGood);
        Log.Warning($"[overlay] trouble, {picture.Troubles} of {OverlayGate.TroublesMost}: {what} {ex}{(off ? " Off till the next start." : string.Empty)}");
        if(off) Chat.Print($"[Slappy & Grabby] Hand previews, smoke and pours are off until the next start because they couldn't be drawn: {why} You can try again in the settings.");
    }

    /// <summary>(In the settings) that it's off, why, and a button to try again.</summary>
    internal void PictureOffNotice() {
        if(picture.Off is not { } why || !mainConfig.DrawInPicture) return;
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.75f, 0.4f, 1f));
        ImGui.TextWrapped($"Hand previews, smoke, pours and the drunk or high screen are off until the next start: {why}");
        ImGui.PopStyleColor();
        if(ImGui.Button("Try again##picture")) {
            Log.Information("[overlay] tried again");
            picture.TryAgain();
        }
        if(ImGui.IsItemHovered()) ImGui.SetTooltip("If it goes wrong again, turn off \"Draw in the game's picture\" in the Grab settings.");
        ImGui.Spacing();
    }

    /// <summary>The drawing in place, or put there. False: not for that, not now - or it's gone wrong, and that's been said.</summary>
    private bool GhostHostReady(long now, PictureFor who) {
        if(picture.TakeProblem() is { } problem) { GhostTrouble(problem, now, problem == GhostNoSmoothing, sent: problem == GhostNoSmoothing ? problem : "an error while drawing."); return false; }
        if(picture.Ask(who, frameLists != null, mainConfig.DrawInPicture, PreviewsOn, now) != OverlayGate.Answer.Yes) return false;
        if(nativeGhostHost != null) return true;
        try {
            nativeGhostHost = NativeGhostHost.TryCreate(this);
            if(nativeGhostHost != null) { Log.Information($"[overlay] drawing hooks made, for: {who}"); return true; }
            picture.RestTill(now + 1000);   // (the game's own not ready yet)
        } catch(Exception ex) { GhostTrouble("its drawing couldn't be started", now, ex: ex); }
        return false;
    }

    private void DrawNativeGhost(HandPreviewResult pose, long now) {
        if(!GhostHostReady(now, PictureFor.Preview)) return;
        if(nativeGhostWork is { IsCompleted: true } completed) {
            nativeGhostWork = null;
            try {
                if(completed.GetAwaiter().GetResult() is { } geometry && geometry.Generation == nativeGhostGeneration)
                    nativeGhostGeometry = geometry;
            } catch(Exception ex) {
                GhostTrouble("the hand's shape couldn't be made ready", now, ex: ex);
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
        if(now - nativeGhostHost!.LastDraw < 150) picture.Drawn();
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
        return GhostPosed(pose, generation, previous, mesh, bones);
    }

    // (the same pose again: the same bones handed over, nothing's sent for it)
    internal static NativeGhostGeometry GhostPosed(HandPreviewResult pose, int generation, NativeGhostGeometry? previous, GhostSkinMesh mesh, Matrix4x4[] bones) =>
        previous != null && previous.Generation == generation && ReferenceEquals(previous.Skin.Mesh, mesh) && previous.Skin.Bones.AsSpan().SequenceEqual(bones)
            ? previous with { Pose = pose } : new NativeGhostGeometry(pose, generation, new GhostSkinPose(mesh, bones));

    private NativeGhostGeometry? PrepareNativeGhost(HandPreviewResult pose, int generation, NativeGhostGeometry? previous) {
        if(PrepareSkinnedGhost(pose, generation, previous) is { } skinned) return skinned;
        var mesh = nativePosed;
        mesh.Vertices.Clear();
        mesh.Indices.Clear();
        mesh.Vertices.AddRange(pose.Mesh.Vertices);
        mesh.Indices.AddRange(pose.Mesh.Indices);
        foreach(var skin in pose.Mesh.Skins) SkinGhostHand(mesh, skin, nativeScratch);
        if(mesh.Indices.Count == 0) return null;
        nativePlainMesh = PlainGhost(mesh, pose.Anchor, nativePlainMesh, out var bones);
        return GhostPosed(pose, generation, previous, nativePlainMesh, bones);
    }

    /// <summary>A shape there are no bones for (the plain tubes, a hand whose skin can't be read), for the card all the same: every four
    /// of its points on a bone of their own - a corner and the ends of its three edges, wherever those are. So the mesh stays there, and
    /// each pose is only bones, eased into as any. Too many points for that: on one bone, made anew each time.</summary>
    internal static unsafe GhostSkinMesh PlainGhost(GhostMesh mesh, Vector3 anchor, GhostSkinMesh? had, out Matrix4x4[] bones) {
        var points = CollectionsMarshal.AsSpan(mesh.Vertices);
        var whole = points.Length > GhostSkinBones * 4;
        bones = new Matrix4x4[whole ? 1 : (points.Length + 3) / 4];
        if(whole) bones[0] = Matrix4x4.Identity;
        else for(var b = 0; b < bones.Length; b++) {
            var first = points[b * 4].At - anchor;
            Vector3 Edge(ReadOnlySpan<GhostVertex> all, int n) => b * 4 + n < all.Length ? all[b * 4 + n].At - anchor - first : Vector3.Zero;
            Vector3 x = Edge(points, 1), y = Edge(points, 2), z = Edge(points, 3);
            bones[b] = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, first.X, first.Y, first.Z, 1);
        }
        if(!whole && had != null && had.Vertices.Length == points.Length && had.Bones.Length == bones.Length && CollectionsMarshal.AsSpan(mesh.Indices).SequenceEqual(had.Indices)) return had;
        var made = new GhostSkinVertex[points.Length];
        for(var i = 0; i < made.Length; i++) {
            made[i].RestA = whole ? points[i].At - anchor : (i % 4) switch { 0 => Vector3.Zero, 1 => Vector3.UnitX, 2 => Vector3.UnitY, _ => Vector3.UnitZ };
            made[i].BonesA[0] = (byte)(whole ? 0 : i / 4);
            made[i].WeightsA[0] = 1;
            made[i].Opacity = points[i].Opacity;
        }
        return new GhostSkinMesh { Bones = new (int, string, Matrix4x4)[bones.Length], Vertices = made, Indices = mesh.Indices.ToArray() };
    }

    internal sealed unsafe class NativeGhostHost : IDisposable {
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
        private readonly HookOriginal<SetTargets> setTargets = new();
        private readonly HookOriginal<Present> present = new();
        private readonly HookOriginal<Resize> resize = new();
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

        public long LastDraw => Volatile.Read(ref lastDraw);
        public long LastReached => Volatile.Read(ref lastReached);   // (when it last came to drawing one, drawn or not)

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
            host.proving.Begin();   // (before the first: Dalamud turns each on for a moment while it makes it)
            try {
                // omsetrendertargets, present and resizebuffers in the d3d11/dxgi interfaces
                host.targetHook = Hooked(host.setTargets, (nint)context->lpVtbl[33], host.OnTargets);
                host.presentHook = Hooked(host.present, (nint)chain->lpVtbl[8], host.OnPresent);
                host.resizeHook = Hooked(host.resize, (nint)chain->lpVtbl[13], host.OnResize);
                host.resizeHook.Enable();
                host.presentHook.Enable();
                host.targetHook.Enable();
                return host;
            } catch {
                host.proving.End();
                host.Dispose();
                throw;
            }
        }

        // Each detour: all of ours in a guard, the game's own called once, outside it.

        private void OnTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth) {
            var original = setTargets.Wait();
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
                plugin.picture.Report(ex.Message);
                Log.Warning(ex, "[overlay] drawing in the game's picture failed");
            } catch(Exception) { }
        }

        private void AtTargets(ID3D11DeviceContext* context, uint count, ID3D11RenderTargetView** targets, ID3D11DepthStencilView* depth) {
            // (perf timings: how often this is called, and one call in 16 timed - every one timed would cost more than it does)
            var timed = 0L;
            if(plugin.perfOn && (Interlocked.Increment(ref plugin.targetCalls) & 15) == 0) timed = Stopwatch.GetTimestamp();
            var ran = false;
            var frame = plugin.GhostFrameNow;
            var smoke = plugin.SmokeNow;
            var liquid = plugin.PourNow;
            var mood = plugin.MoodNow;
            var wish = plugin.SurfaceWanted;
            if((nint)context == contextAddress && (frame != null || smoke != null || liquid != null || mood != null || wish != null) && plugin.PictureOn && passes.Wants(count, targets, depth)) {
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
                            ID3D11Texture2D* on = null;
                            if(backbuffer != null && !passes.BeforeUi(context, count, targets, depth, solid, backbuffer, out on, overNames: true) && passes.Next(count, targets, depth, solid, backbuffer)) on = backbuffer;
                            if(on != null) {
                                var late = Environment.TickCount64 - OverlayLayers.FreshFor;
                                if(frame != null && frame.At <= late) frame = null;
                                if(smoke != null && smoke.At <= late) smoke = null;
                                if(liquid != null && liquid.At <= late) liquid = null;
                                if(mood != null && mood.At <= late) mood = null;
                                if(wish != null && wish.Asked <= late) wish = null;
                                if(frame != null || smoke != null || liquid != null || mood != null || wish != null) {
                                    ran = true;   // (timed by itself)
                                    Run(context, on, solid, scene, frame, smoke, liquid, mood, wish);
                                }
                            }
                        }
                    }
                }
            }
            if(timed != 0 && !ran) {
                Interlocked.Add(ref plugin.targetSampledTicks, Stopwatch.GetTimestamp() - timed);
                Interlocked.Increment(ref plugin.targetSampled);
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
            var started = plugin.perfOn ? Stopwatch.GetTimestamp() : 0;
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
                        var made = new NativeGhostGpu((ID3D11Device*)device) { Seen = plugin.SmokeViewSeen };
                        if(plugin.perfOn) Interlocked.Add(ref plugin.initTicks, Stopwatch.GetTimestamp() - from);
                        return made;
                    });
                    return;
                }
                var sceneSize = scene == null ? Vector2.Zero : new Vector2(scene->Resolution_Width, scene->Resolution_Height);
                // (what's under the mouse, for a prop that's put down: RpSurface.cs)
                if(wish != null && !plugin.picture.Looks.On(now)) try {
                    CrashNote.Now?.Section("a look under the mouse");
                    if(gpu.Probe(context, backbuffer, sceneDepth, sceneSize, wish) is { } patch) Volatile.Write(ref plugin.surfaceSeen, new SurfaceSeen(patch, now));
                    if(gpu.Wide is { } wide) Volatile.Write(ref plugin.surfaceWide, new SurfaceSeen(wide, now));
                    passes.Done();
                } catch(Exception ex) {
                    plugin.picture.Looks.Start(now);
                    proving.Begin();
                    Log.Warning(ex, "[props] what's under the mouse can't be read here: by the game's collision for a while");
                }
                if(smoke != null) CrashNote.Now?.Section("smoke");
                if(smoke != null && gpu.DrawSmoke(context, backbuffer, sceneDepth, sceneSize, smoke)) passes.Done();
                if(frame != null) CrashNote.Now?.Section("a ghost");
                if(frame != null && gpu.Draw(context, backbuffer, sceneDepth, sceneSize, frame)) {
                    passes.Done();
                    if(started != 0) {
                        var elapsed = Stopwatch.GetTimestamp() - started;
                        if(!logged) Interlocked.Exchange(ref plugin.firstDrawTicks, elapsed);
                        Interlocked.Add(ref plugin.previewSubmitTicks, elapsed);
                        Interlocked.Increment(ref plugin.previewSubmits);
                    }
                    Volatile.Write(ref lastDraw, now);
                    if(!logged) {
                        logged = true;
                        Log.Information($"[hands] native preview drawing with {(gpu.HasSceneDepth ? "scene depth" : "hand depth only")}");
                    }
                }
                // (last: over all that's in the picture. Its own trouble is only its own)
                if((liquid != null || mood != null) && !plugin.picture.Screen.On(now)) try {
                    CrashNote.Now?.Section("pours and the drunk screen");
                    if(gpu.DrawScreen(context, backbuffer, sceneDepth, sceneSize, liquid, mood)) passes.Done();
                } catch(Exception ex) {
                    plugin.picture.Screen.Start(now);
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
            return present.Wait()?.Invoke(chain, sync, flags) ?? 0;
        }

        private void AtPresent(IDXGISwapChain* chain) {
            if((nint)chain == chainAddress) proving.Frame();
            // Idle frames have no pass state to reset. Still finish a frame hidden mid-pass.
            if((nint)chain == chainAddress && (plugin.GhostFrameNow != null || plugin.SmokeNow != null || plugin.PourNow != null || plugin.MoodNow != null || plugin.SurfaceWanted != null ||
                Volatile.Read(ref backbufferAddress) != 0 || looked)) lock(gate) {
                backbufferAddress = 0;
                passes.EndFrame();
                looked = false;
            }
        }

        private int OnResize(IDXGISwapChain* chain, uint count, uint width, uint height, DXGI_FORMAT format, uint flags) {
            var original = resize.Wait();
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
            targetHook?.Dispose();
            presentHook?.Dispose();
            resizeHook?.Dispose();
            lock(gate) renderer.Retire();
            // (from here on nobody else comes by: waited for, outside the gate - the ones let go of, and one on its way. All together a little longer than one takes at most)
            var limit = new OverlayLimit(NativeGhostGpu.Patience + TimeSpan.FromSeconds(1));
            var made = making.Drain(limit.Left);
            if(!renderer.Gone(limit.Left) || !made) Log.Warning("[overlay] unloading, and the drawing isn't all let go of yet");
        }
    }
}
