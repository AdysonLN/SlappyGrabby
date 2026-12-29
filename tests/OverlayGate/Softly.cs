using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

// What fails in the drawing fails alone, and nobody waits for it in the middle of a frame.
internal static partial class Program {
    private sealed class Fake { public bool HandsOff, Gone; public int LetGoOn; }

    private static void Swapping() {
        var here = Environment.CurrentManagedThreadId;
        using var slow = new ManualResetEventSlim();   // (letting go of one takes till this is set: five seconds, or for ever)
        var failures = 0;
        var swap = new OverlaySwap<Fake>(one => { one.HandsOff = Environment.CurrentManagedThreadId == here; },
            one => { one.LetGoOn = Environment.CurrentManagedThreadId; slow.Wait(); one.Gone = true; }, _ => Interlocked.Increment(ref failures));
        swap.Retire();
        Check("nothing there: nothing to let go of", swap.Now == null && swap.Gone(TimeSpan.Zero));
        Fake first = new(), second = new(), third = new();
        swap.Now = first;
        swap.Retire();
        Check("a failed one's out at once, hands off the game's pictures, not waited for", swap.Now == null && first.HandsOff && !first.Gone);
        swap.Now = second;
        Check("...the next can be there meanwhile", ReferenceEquals(swap.Now, second) && !second.HandsOff);
        swap.Retire();
        Check("...and fail too", swap.Now == null && second.HandsOff && !second.Gone);
        Check("unloading waits no longer than it's told", !swap.Gone(TimeSpan.FromMilliseconds(30)));
        slow.Set();
        Check("...and knows when all of them are gone", swap.Gone(TimeSpan.FromSeconds(30)) && first.Gone && second.Gone && first.LetGoOn != here && second.LetGoOn != here);
        swap.Now = third;
        swap.Retire();
        Check("...one after them too", swap.Gone(TimeSpan.FromSeconds(30)) && third.Gone && failures == 0);

        var bad = new OverlaySwap<Fake>(_ => throw new InvalidOperationException("a"), _ => throw new InvalidOperationException("b"), _ => Interlocked.Increment(ref failures)) { Now = new() };
        bad.Retire();
        Check("letting go fails: said, never thrown, and it's out all the same", bad.Gone(TimeSpan.FromSeconds(30)) && bad.Now == null && failures == 2);

        var limit = new OverlayLimit(TimeSpan.FromMilliseconds(60));
        var began = limit.Left;
        Thread.Sleep(80);
        Check("one limit for several waits: runs out once, never below nothing", began > TimeSpan.Zero && began <= TimeSpan.FromMilliseconds(60) && limit.Left == TimeSpan.Zero);
    }

    private sealed record Layer(string Name, long At, Matrix4x4? Through, Vector3 Eye = default) : IOverlayFrame {
        IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through, Eye = eye };
    }

    private static void Layers() {
        const long now = 10_000, old = now - OverlaySlots.FreshFor;
        static OverlaySlots With(params (OverlayLayer On, long At)[] all) {
            var slots = new OverlaySlots();
            foreach(var (on, at) in all) slots.Show(on, new Layer(on.ToString(), at, Matrix4x4.Identity));
            return slots;
        }
        static string? Ghost(params (OverlayLayer On, long At)[] all) => ((Layer?)With(all).Ghost(now))?.Name;
        Check("the first ghost there is", Ghost((OverlayLayer.Preview, now), (OverlayLayer.Prop, now)) == "Prop");
        Check("an old one isn't in the way of the next", Ghost((OverlayLayer.Handle, old), (OverlayLayer.Lean, old + 1), (OverlayLayer.Preview, now)) == "Lean");
        Check("its place counts, not how new it is", Ghost((OverlayLayer.Handle, old + 1), (OverlayLayer.Preview, now)) == "Handle");
        Check("all old, or none: nothing", Ghost((OverlayLayer.Handle, old), (OverlayLayer.Preview, 0)) == null && Ghost() == null);
        Check("what's no ghost isn't one", Ghost((OverlayLayer.Smoke, now), (OverlayLayer.Pour, now), (OverlayLayer.Mood, now), (OverlayLayer.Surface, now)) == null);

        Check("nothing shown: nothing for the hooks to do", !With().Any(now, true));
        var wrong = new List<string>();
        foreach(var layer in Enum.GetValues<OverlayLayer>()) {
            var slots = With((layer, now));
            if(!slots.Any(now, true) || slots.Any(now, false) != (layer != OverlayLayer.Surface)) wrong.Add($"{layer} not wanted, or wanted when it's not to be");
            if(slots.Fresh(layer, now) == null || slots.Fresh(layer, now + OverlaySlots.FreshFor) != null) wrong.Add($"{layer} too old, or not");
            if(Enum.GetValues<OverlayLayer>().Any(other => other != layer && slots[other] != null)) wrong.Add($"{layer} in another's place");
            slots.Hide(layer);
            if(slots.Any(now, true) || slots[layer] != null) wrong.Add($"{layer} hidden, and still there");
        }
        Check("each layer: wanted while it's shown, gone when it's hidden; a look only with a preview on", wrong.Count == 0, string.Join("; ", wrong));
        Check("a ghost nobody shows any more: nothing to do", !With((OverlayLayer.Lean, old)).Any(now, true));
        Check("smoke that rests a moment is still wanted (its host's trouble isn't forgotten)", With((OverlayLayer.Smoke, old)).Any(now, false));

        // (the camera)
        var blind = With((OverlayLayer.Preview, now));
        blind.Show(OverlayLayer.Handle, new Layer("blind", now, null));
        blind.Show(OverlayLayer.Smoke, new Layer("blind", now, null));
        Check("one without a camera isn't drawn, nor in the way", blind.Fresh(OverlayLayer.Smoke, now) == null && ((Layer?)blind.Ghost(now))?.Name == "Preview");
        var (turned, eye) = (Matrix4x4.CreateRotationY(.2f), new Vector3(1, 2, 3));
        var turning = With((OverlayLayer.Preview, now), (OverlayLayer.Mood, now - 5), (OverlayLayer.Lean, old));
        turning.Show(OverlayLayer.Smoke, new Layer("its own", now, turned));
        var (preview, smoke, lean) = (turning[OverlayLayer.Preview], turning[OverlayLayer.Smoke], turning[OverlayLayer.Lean]);
        turning.Seen(turned, eye, now);
        Check("the next picture's camera: all that's shown is seen through it, and as old as it was",
            turning[OverlayLayer.Preview] is Layer { Name: "Preview", At: now } a && a.Through == turned && a.Eye == eye && turning[OverlayLayer.Mood] is Layer { At: now - 5 } b && b.Through == turned);
        Check("...the one that was read before is as it was", ((Layer)preview!).Through == Matrix4x4.Identity);
        Check("...nothing made anew that has it already, or is old, or isn't there", ReferenceEquals(turning[OverlayLayer.Smoke], smoke) && ReferenceEquals(turning[OverlayLayer.Lean], lean) && turning[OverlayLayer.Pour] == null);
    }

    private static void SourceSoftly() {
        var tick = Read("Frames.cs");
        Check("the tick has it made ahead, once our code's there", Method(tick, "OnFrameworkUpdate") is var update && update.IndexOf("if(!CodeReady) return;", StringComparison.Ordinal) is > 0 and var ready && update.IndexOf("overlay.Ahead();", StringComparison.Ordinal) > ready);
        Check("none of the four waits in the thread pool's line", Regexed(Read("Overlay.cs"), @"OwnThreadJob<NativeGhostGpu> making\b") && new[] { "EffectRenderer", "ScreenRenderer", "FireRenderer" }.All(one => Regexed(Read("HandPreviewGpu.cs"), $@"OwnThreadJob<{one}> making\w+ = ")));
        Check("off after a crash: one text for it", Read("Plugin.cs").Contains("picture.TurnOff(OverlayGate.Crashed);"));
        var host = Read("Overlay.cs");
        foreach(var name in new[] { "AtTargets", "Run", "Failed", "FrameOver", "EndFrame", "Resizing", "LetGoOfPictures", "Ticked", "Follow", "Onto", "Ahead", "AheadOn", "Make" }) {
            var body = Method(host, name);
            Check($"{name}: no wait in it, nothing disposed", body.Length > 0 && !Regexed(body, @"\.(Dispose|Drain|Gone|Wait)\((?!\))") && !body.Contains(".Dispose()"));
        }
        Check("a renderer that failed is let go of beside the frame", Method(host, "Run").Contains("renderer.Retire();") && Method(host, "LetGoOfPictures").Contains("renderer.Retire();"));
        Check("...one that came too late for its device, too", host.Contains("making = new(\"the drawing in the picture\", LetGo);") && Regexed(host, @"void LetGo\(NativeGhostGpu unwanted\) => Background\.Surely\("));
        Check("the hooks made: on to the picture there is by then", host.IndexOf("internal bool Start()", StringComparison.Ordinal) is > 0 and var starts && host.IndexOf("Onto(now);", starts, StringComparison.Ordinal) is > 0 and var onto && onto < host.IndexOf("mine.Targets.Make(", StringComparison.Ordinal));
        Check("a lost device still takes the whole renderer", Read("HandPreviewGpu.cs").Contains("catch(Exception ex) when(!Lost)") && Method(host, "Run").Contains("catch(Exception ex) when(!gpu.Lost)"));
    }

    private static bool Regexed(string text, string what) => System.Text.RegularExpressions.Regex.IsMatch(text, what);

    // ---------------------------------------------------------------- the built plugin

    private static void Built(string[] args) {
        Headless.Load(args.Length > 0 ? args[0] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        var h = Headless.Start();
        Try("a mesh the card can't take", BadMesh);
        Try("smoke that can't be set up", BadSmoke);
        Try("another picture of the game's", OtherPicture);
        Try("all of it made ahead, the thread pool full", MadeAhead);
        Try("a picture the hooks couldn't follow", () => {
            h.Call("Ghosts.OverlayFollowFailed", new InvalidOperationException("a test's"));
            Check("the bone update leaves the failure for the UI to count", h.Get("picture.troubles") is 0 &&
                h.Call("picture.TakeProblem") is string why && why.Contains("a test's"));
        });
        Try("frames over, and resizes", Frames);
        Try("a hand's ghost kept", Kept);
        Try("hand preview meshes", PreviewMeshes);
        Try("a grip that can't be worked out", () => BadGrip(h));
        Try("an actor's elbow", () => ActorElbow(h));
    }

    private static void Try(string what, Action check) {
        try { check(); } catch(Exception ex) { Check($"{what}: {(ex.InnerException ?? ex).Message}", false); }
    }

    private static bool Till(Func<bool> so) {
        for(var i = 0; i < 3000; i++, Thread.Sleep(10)) if(so()) return true;
        return false;
    }

    [DllImport("d3d11")] private static extern int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, nint levels, uint count, uint sdk, out nint device, nint level, nint context);

    /// <summary>The card's side, on Windows' own renderer in software: real meshes, no window.</summary>
    private static unsafe void BadMesh() {
        const int warp = 5;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, warp, 0, 0, 0, 0, 7, out var device, 0, 0));
        int Count() { Marshal.AddRef(device); return Marshal.Release(device); }
        var before = Count();
        Marshal.AddRef(device);   // (the renderer's own)
        var type = Headless.Dll.GetType("GrabbySlappy.NativeGhostGpu", true)!;
        var make = type.GetConstructors(Headless.Any).Single(c => c.GetParameters() is [var one] && one.ParameterType.Name == "ID3D11Device*");
        var gpu = make.Invoke([Pointer.Box((void*)device, make.GetParameters()[0].ParameterType)]);
        object? OnCard(object mesh) => type.GetMethod("OnCard", Headless.Any)!.Invoke(gpu, [mesh]);
        var cards = (ICollection)type.GetField("cards", Headless.Any)!.GetValue(gpu)!;

        object good = Mesh(3), broken = Mesh(0);
        Check("a mesh gets on the card", Till(() => OnCard(good) != null));
        var its = OnCard(good);
        OnCard(broken);
        Check("one that can't is left out", Till(() => { Check1(OnCard(broken) == null); return cards.Count == 1; }));
        Check("...stays out, not tried again", Enumerable.Range(0, 20).All(_ => OnCard(broken) == null) && cards.Count == 1);
        Check("...and the others stay", ReferenceEquals(OnCard(good), its));
        // (more than there's room for, every other one bad)
        var many = Enumerable.Range(0, 30).Select(i => (Good: i % 2 == 0, Mesh: Mesh(i % 2 == 0 ? 3 : 0))).ToArray();
        Check("many of both, one after another: each good one gets there", many.All(one => { OnCard(one.Mesh); return !one.Good || Till(() => OnCard(one.Mesh) != null); }) && cards.Count <= 11, cards.Count);
        // (full, and one of them found to be bad as room's made: that's room enough)
        var full = Enumerable.Range(0, 10).Select(_ => Mesh(3)).ToArray();
        var there = full.All(one => Till(() => OnCard(one) != null));
        OnCard(Mesh(0));
        Thread.Sleep(300);
        OnCard(Mesh(3));
        Check("a bad one's place is taken before a good one's", there && cards.Count == 10, cards.Count);
        ((IDisposable)gpu).Dispose();
        ((IDisposable)gpu).Dispose();
        Check("let go of: nothing holds on to the device", Count() == before, $"{Count()}, {before} before");
        Marshal.Release(device);

        static void Check1(bool so) { if(!so) throw new InvalidOperationException("a mesh of nothing is on the card"); }
    }

    /// <summary>The smoke's pictures cut off: its part can't be made, all else can.</summary>
    private static unsafe void BadSmoke() {
        const int warp = 5;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, warp, 0, 0, 0, 0, 7, out var device, 0, 0));
        var pictures = Headless.Dll.GetType("GrabbySlappy.PictureFrames", true)!.GetField("smokePictures", Headless.Any)!;
        var before = pictures.GetValue(null);
        pictures.SetValue(null, new byte[3]);
        try {
            Marshal.AddRef(device);
            var type = Headless.Dll.GetType("GrabbySlappy.NativeGhostGpu", true)!;
            var make = type.GetConstructors(Headless.Any).Single(c => c.GetParameters() is [var one] && one.ParameterType.Name == "ID3D11Device*");
            var gpu = make.Invoke([Pointer.Box((void*)device, make.GetParameters()[0].ParameterType)]);
            Check("smoke that can't be set up: the rest is there all the same", gpu != null);
            var draw = type.GetMethod("DrawSmoke", Headless.Any)!;
            var puffs = Array.CreateInstance(Headless.Dll.GetType("GrabbySlappy.SmokePuff", true)!, 1);
            var frame = Headless.New("SmokeFrame", ("Puffs", puffs), ("Count", 1), ("Through", Matrix4x4.Identity));
            object? Null(int of) => Pointer.Box(null, draw.GetParameters()[of].ParameterType);
            // (what it's drawn onto isn't looked at before its part is there, and it never is)
            bool Throws() { try { draw.Invoke(gpu, [Null(0), Null(1), Null(2), Vector2.Zero, frame]); return false; } catch(TargetInvocationException) { return true; } }
            Check("...it comes out as smoke's drawn, where only smoke is left off", Till(Throws));
            Check("...and again as it's tried again", Till(Throws));
            var good = Mesh(3);
            Check("...a ghost's mesh gets on the card", Till(() => type.GetMethod("OnCard", Headless.Any)!.Invoke(gpu, [good]) != null));
            ((IDisposable)gpu!).Dispose();
        } finally {
            pictures.SetValue(null, before);
            Marshal.Release(device);
        }
    }

    /// <summary>Every thread of the pool waits for something of another plugin's, and more is in line than it'd get through in minutes.</summary>
    private sealed class FullPool : IDisposable {
        private readonly ManualResetEventSlim over = new();
        private readonly Task[] all;
        internal FullPool() {
            all = Enumerable.Range(0, 400).Select(_ => Task.Run(over.Wait)).ToArray();
            Thread.Sleep(200);
        }
        public void Dispose() { over.Set(); Task.WaitAll(all); over.Dispose(); }
    }

    /// <summary>What's made on a thread of its own (OwnThreadJob.cs).</summary>
    private static void OwnThread() {
        var gone = 0;
        var job = new OwnThreadJob<Fake>("a test's", _ => gone++);
        Check("nothing begun: nothing there", !job.Busy && !job.Done && !job.TryTake(out _) && job.Drain(TimeSpan.Zero));
        using(new FullPool()) {
            var theirs = Task.Run(() => { });
            var began = Environment.TickCount64;
            Check("begun with the thread pool full: there at once all the same", job.TryStart(() => new Fake { LetGoOn = 5 }) && !job.TryStart(() => new Fake()) && SpinWait.SpinUntil(() => job.Done, 3000) && job.TryTake(out var made) && made.LetGoOn == 5,
                $"{Environment.TickCount64 - began} ms");
            Check("...where one in the pool is still in line", !theirs.IsCompleted);
        }
        Check("taken once, then the next can be begun", !job.Busy && !job.TryTake(out _) && job.TryStart(() => throw new InvalidOperationException("a test's")));
        var threw = false;
        try { SpinWait.SpinUntil(() => job.Done, 3000); job.TryTake(out _); } catch(InvalidOperationException) { threw = true; }
        Check("couldn't be made: said as it's taken, once", threw && !job.Busy && !job.TryTake(out _));
        job.TryStart(() => new Fake());
        job.Invalidate();
        Check("not wanted any more: made to its end, let go of, never handed over", SpinWait.SpinUntil(() => { if(job.TryTake(out _)) return false; return !job.Busy; }, 3000) && gone == 1);
        using var slow = new ManualResetEventSlim();
        job.TryStart(() => { slow.Wait(); return new Fake(); });
        Check("waited for no longer than it's told", !job.Drain(TimeSpan.FromMilliseconds(40)) && job.Busy);
        slow.Set();
        Check("...and let go of", job.Drain(TimeSpan.FromSeconds(10)) && !job.Busy && gone == 2);
    }

    /// <summary>Everything it's drawn with there before there's anything to draw: on Windows' own renderer, the pool full of others' work.</summary>
    private static unsafe void MadeAhead() {
        const int warp = 5;
        nint device, context = 0;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, warp, 0, 0, 0, 0, 7, out device, 0, (nint)(&context)));
        int Count() { Marshal.AddRef(device); return Marshal.Release(device); }
        var before = Count();
        Type Of(string name) => Headless.Dll.GetType($"GrabbySlappy.{name}", true)!;
        var type = Of("Overlay");
        Func<bool> yes = () => true;
        FieldInfo Field(string name) => type.GetField(name, Headless.Any) ?? throw new MissingFieldException(name);
        object Host() => type.GetConstructors(Headless.Any).Single(c => !c.IsStatic).Invoke([Activator.CreateInstance(Of("OverlayGate"), true), yes, yes, yes, Headless.New("PerfGraphics")]);
        object Chain(nint on) => Of("OverlayChain").GetConstructors(Headless.Any).Single(c => c.GetParameters().Length == 3).Invoke([on, (nint)2, (nint)8]);
        var ahead = type.GetMethod("AheadOn", Headless.Any)!;
        var renderer = Of("NativeGhostGpu");
        object? Now(object of) => Field("renderer").GetValue(of) is var swap ? swap!.GetType().GetField("Now", Headless.Any)!.GetValue(swap) : null;
        bool Has(object of, string part) => Now(of) is { } gpu && renderer.GetField(part, Headless.Any)!.GetValue(gpu) != null;
        var pictures = Of("PictureFrames").GetField("smokePictures", Headless.Any)!;
        var had = pictures.GetValue(null);
        try {
            pictures.SetValue(null, null);
            var overlay = Host();
            var on = Chain(context);
            void Tick(object of) => ahead.Invoke(of, [on]);
            using(new FullPool()) {
                var began = Environment.TickCount64;
                var there = SpinWait.SpinUntil(() => { Tick(overlay); Thread.Sleep(5); return Has(overlay, "fire") && Has(overlay, "screen"); }, 10_000);
                Check("the pool full: fireworks and pours can be drawn before there are any", there, $"{Environment.TickCount64 - began} ms");
                Check("...the smoke not yet, its pictures aren't read", !Has(overlay, "effects") && Field("whole").GetValue(overlay) == null);
                Check("...and nothing left to prove meanwhile", !(bool)Field("marked").GetValue(overlay)!);
                pictures.SetValue(null, new byte[1024 * 1024 + 512 * 512]);
                Check("...they are: the smoke too, and it's whole", SpinWait.SpinUntil(() => { Tick(overlay); Thread.Sleep(5); return Has(overlay, "effects"); }, 10_000) && ReferenceEquals(Field("whole").GetValue(overlay), Now(overlay)));
                Check("...not drawn with yet: its first frame is still to be proven", (bool)Field("undrawn").GetValue(overlay)!);
            }
            ((IDisposable)overlay).Dispose();
            Check("...unloaded: nothing holds on to the device", Till(() => Count() == before), $"{Count()}, {before} before");

            // (a part that can't be made: the others are, and it isn't asked for ever)
            pictures.SetValue(null, new byte[3]);
            overlay = Host();
            var rests = Field("aheadRests").GetValue(overlay)!;
            int Fails() => (int)rests.GetType().GetProperty("Times", Headless.Any)!.GetValue(rests)!;
            for(var i = 0; i < 2000 && Fails() < 3; i++) { Tick(overlay); rests.GetType().GetField("till", Headless.Any)!.SetValue(rests, 0L); Thread.Sleep(5); }
            Check("a part that can't be made: the others are there", Fails() == 3 && Has(overlay, "fire") && Has(overlay, "screen") && !Has(overlay, "effects"));
            ((IDisposable)overlay).Dispose();
            Check("...that one unloaded too", Till(() => Count() == before), $"{Count()}, {before} before");
        } finally {
            pictures.SetValue(null, had);
            Marshal.Release(context);
            Marshal.Release(device);
        }
    }

    /// <summary>The game puts another swapchain in place of the one the hooks are on.</summary>
    private static unsafe void OtherPicture() {
        var one = new OverlayChain(1, 2, 33);
        Check("another chain of the same kind: same device, same functions", one with { Chain = 5 } is var next && !next.OtherDevice(one) && !next.OtherFunctions(one));
        Check("another device", (one with { Context = 5 }).OtherDevice(one));
        Check("its function another", one with { Targets = 5 } is var moved && moved.OtherFunctions(one) && !moved.OtherDevice(one));

        const int warp = 5;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, warp, 0, 0, 0, 0, 7, out var device, 0, 0));
        Type Of(string name) => Headless.Dll.GetType($"GrabbySlappy.{name}", true)!;
        var type = Of("Overlay");
        Func<bool> yes = () => true;
        var overlay = type.GetConstructors(Headless.Any).Single(c => !c.IsStatic).Invoke([Activator.CreateInstance(Of("OverlayGate"), true), yes, yes, yes, Headless.New("PerfGraphics")]);
        FieldInfo Field(string name) => type.GetField(name, Headless.Any) ?? throw new MissingFieldException(name);
        object Chain(nint context, nint chain, nint targets) => Of("OverlayChain").GetConstructors(Headless.Any).Single(c => c.GetParameters().Length == 3).Invoke([context, chain, targets]);
        var follow = type.GetMethods(Headless.Any).Single(m => m.Name == "Follow" && m.GetParameters().Length == 1);
        bool Up() => (bool)type.GetProperty("Up", Headless.Any)!.GetValue(overlay)!;
        Marshal.AddRef(device);   // (the renderer's own)
        var make = Of("NativeGhostGpu").GetConstructors(Headless.Any).Single(c => c.GetParameters() is [var p] && p.ParameterType.Name == "ID3D11Device*");
        var gpu = make.Invoke([Pointer.Box((void*)device, make.GetParameters()[0].ParameterType)]);
        var renderer = Field("renderer").GetValue(overlay)!;
        var held = renderer.GetType().GetField("Now", Headless.Any)!;
        held.SetValue(renderer, gpu);
        var hooks = Activator.CreateInstance(type.GetNestedType("Hooks", Headless.Any)!, true);
        Field("hooks").SetValue(overlay, hooks);
        Field("at").SetValue(overlay, Chain(1, 2, 8));
        Field("backbufferAddress").SetValue(overlay, (nint)77);

        var second = Chain(1, 3, 8);
        follow.Invoke(overlay, [second]);
        Check("another chain: on to it with the same hooks and the same drawing, its old picture forgotten",
            Up() && ReferenceEquals(Field("at").GetValue(overlay), second) && ReferenceEquals(held.GetValue(renderer), gpu) && (nint)Field("backbufferAddress").GetValue(overlay)! == 0);
        follow.Invoke(overlay, [Chain(1, 4, 9)]);
        Check("...one with other functions: those hooks given back, others made the next time", !Up() && ReferenceEquals(held.GetValue(renderer), gpu));
        // (no hooks, so nobody follows: what Start does first)
        type.GetMethod("Onto", Headless.Any)!.Invoke(overlay, [Chain(5, 4, 9)]);
        Check("...another device before they're made again: nothing's drawn there with what's from the last one", held.GetValue(renderer) == null);
        Marshal.AddRef(device);
        held.SetValue(renderer, make.Invoke([Pointer.Box((void*)device, make.GetParameters()[0].ParameterType)]));
        Field("hooks").SetValue(overlay, hooks);
        follow.Invoke(overlay, [Chain(6, 4, 9)]);
        Check("...another device: the drawing's made anew, the hooks stay", Up() && held.GetValue(renderer) == null);
        ((IDisposable)overlay).Dispose();
        Check("...then unloaded", !Up());
        Marshal.Release(device);
    }

    /// <summary>What Dalamud tells: a frame's over, the game's pictures are about to be made at another size. And when it doesn't.</summary>
    private static void Frames() {
        Type Of(string name) => Headless.Dll.GetType($"GrabbySlappy.{name}", true)!;
        var type = Of("Overlay");
        var broken = false;
        Func<bool> yes = () => true, previews = () => broken ? throw new InvalidOperationException("a test's") : false;
        var picture = Activator.CreateInstance(Of("OverlayGate"), true)!;
        var overlay = type.GetConstructors(Headless.Any).Single(c => !c.IsStatic).Invoke([picture, yes, previews, yes, Headless.New("PerfGraphics")]);
        object? Of1(string field) => (type.GetField(field, Headless.Any) ?? throw new MissingFieldException(field)).GetValue(overlay);
        void Put(string field, object value) => (type.GetField(field, Headless.Any) ?? throw new MissingFieldException(field)).SetValue(overlay, value);
        void Tell(string what, int times = 1) { for(var i = 0; i < times; i++) type.GetMethod(what, Headless.Any)!.Invoke(overlay, null); }
        bool Resizing() => (bool)Of1("resizing")!;
        bool Fresh() => !(bool)Of1("looked")! && (nint)Of1("backbufferAddress")! == 0;
        void MidFrame() { Put("looked", true); Put("backbufferAddress", (nint)77); }
        var most = (int)type.GetField("TicksMost", Headless.Any)!.GetRawConstantValue()!;

        MidFrame();
        Tell("FrameOver");
        Check("a frame's over: nothing of it left for the next", Fresh());
        MidFrame();
        Put("logged", true);
        Put("lastDraw", 5L);
        Tell("Resizing");
        Check("a resize: the picture forgotten, nothing drawn", Resizing() && (nint)Of1("backbufferAddress")! == 0 && (long)Of1("lastDraw")! == 0);
        Tell("FrameOver");
        Check("...till the next frame's over", !Resizing() && Fresh() && !(bool)Of1("logged")!);
        Tell("Resizing", 2);
        Tell("FrameOver");
        Check("two resizes, one frame: drawn again", !Resizing());
        Tell("Resizing");
        Tell("Ticked", most - 1);
        Check("a resize with no frame after it: waited for a few ticks", Resizing());
        Tell("Ticked");
        Check("...then it's drawn again all the same", !Resizing() && Fresh());
        Tell("Resizing");
        for(var i = 0; i < 3; i++) { Tell("Ticked", most - 1); Tell("Resizing"); }
        Check("...counted from the last of them", Resizing());
        Tell("FrameOver");
        MidFrame();
        for(var i = 0; i < 50; i++) { Tell("FrameOver"); Tell("Ticked"); MidFrame(); }
        Tell("Ticked");
        Check("a frame for each tick: the tick ends none", !Fresh());
        Tell("Ticked", most);
        var each = Fresh();
        for(var i = 0; i < 3; i++) { MidFrame(); Tell("Ticked"); each &= Fresh(); }
        Check("none told of any more: each tick ends one, not one in a few", each);
        Tell("FrameOver");
        MidFrame();
        Tell("Ticked");
        Check("...till one's told of again", !Fresh());
        Tell("FrameOver");

        broken = true;
        Tell("FrameOver");   // (thrown out of it, this would fail)
        Check("an error in it: said, not thrown", ((string?)picture.GetType().GetMethod("TakeProblem", Headless.Any)!.Invoke(picture, null))?.Contains("a test's") == true);
        Tell("Resizing");
        Tell("FrameOver");
        Check("...and a resize ends then too", !Resizing());
        broken = false;
        ((IDisposable)overlay).Dispose();
        MidFrame();
        Tell("FrameOver");
        Tell("Resizing");
        Tell("FrameOver");
        Check("unloaded, and still told for a moment: the last frame ends", Fresh() && !Resizing());
    }

    /// <summary>Which overlays there are, for the log.</summary>
    private static void Neighbours() {
        Check("other overlays: known ones named, however they're written", OverlayNeighbours.Among(["ntdll.dll", "rtsshooks64.DLL", "ReShade64.dll", "RTSSHooks64.dll"]) == "RTSSHooks64.dll, ReShade64.dll");
        Check("...or none", OverlayNeighbours.Among(["ntdll.dll"]) == "none known" && OverlayNeighbours.Among([]) == "none known");
        Check("a function that starts with a jump is taken", OverlayNeighbours.Taken([0xE9, 1, 2]) && OverlayNeighbours.Taken([0xFF, 0x25]) && !OverlayNeighbours.Taken([0xFF, 0xF3]) &&!OverlayNeighbours.Taken([0x48, 0x89, 0xE9]) && !OverlayNeighbours.Taken([]));
    }

    private static void PreviewMeshes() {
        var meshes = Headless.New("HandPreviewMeshes");
        object? Ask(string name, params object?[] args) => meshes.GetType().GetMethod(name, Headless.Any)!.Invoke(meshes, args);
        int Count(object mesh) => (int)mesh.GetType().GetProperty("Count", Headless.Any)!.GetValue(mesh)!;
        object Publish(out object mesh) {
            mesh = Ask("ForSolve")!;
            mesh.GetType().GetMethod("Triangle", Headless.Any)!.Invoke(mesh, [0, 1, 2]);
            var pose = Headless.New("HandPreviewResult", ("Mesh", mesh));
            Ask("Publish", pose);
            return pose;
        }

        var work = new TaskCompletionSource();
        var first = Publish(out var posing);
        Check("first hand shown", Ask("Display", first) is true);
        Ask("Preparing", posing, work.Task);
        var second = Publish(out var fading);
        Check("another shown while the first is being posed", Ask("Display", second) is true);
        Publish(out var latest);
        Check("a late reader can't take an old pose", Ask("Display", first) is false);
        Check("all three still in use", Ask("ForSolve") == null && Count(posing) == 3 && Count(fading) == 3 && Count(latest) == 3);
        work.SetCanceled();
        Check("only the worker's mesh is free again, empty", ReferenceEquals(Ask("ForSolve"), posing) && Count(posing) == 0);
    }

    /// <summary>A hand's mesh for its ghost: made once, one that can't be left at that (GhostKept.cs).</summary>
    private static void Kept() {
        Type Of(string name) => Headless.Dll.GetType($"GrabbySlappy.{name}", true)!;
        Type In(string name) => Headless.Kind(name)!;
        // (a triangle on one bone - or none, of which there's no mesh to make)
        object[] Hand(bool good) {
            var points = Array.CreateInstance(Headless.Dll.GetType("GrabbySlappy.HandPoint", true)!, good ? 3 : 0);
            for(var i = 0; i < points.Length; i++) points.SetValue(Headless.New("HandPoint", ("Rest", new Vector3(i % 2, i / 2, 0)), ("Bones", new[] { "j_te_l" }), ("Locals", new Vector3[1]), ("Weights", new[] { 1f })), i);
            var mesh = Headless.New("GhostHandMesh", ("Vertices", points), ("WristDistances", good ? new[] { 1f, 1f, 1f } : []), ("Indices", good ? new[] { 0, 1, 2 } : []), ("FadeLength", .1f),
                ("Bones", new[] { "j_te_l" }), ("RestUndo", new[] { Matrix4x4.Identity }));
            var meshes = Array.CreateInstance(In("GhostHandMesh"), 1);
            meshes.SetValue(mesh, 0);
            return [meshes];
        }
        object Skins(object[] hand, params string[] bones) {
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(In("GhostSkin")))!;
            list.Add(Headless.New("GhostSkin", ("Meshes", hand[0]), ("Bones", bones.ToDictionary(b => b, _ => Matrix4x4.Identity)), ("RootTurn", Quaternion.Identity), ("RootScale", Vector3.One), ("Delta", Matrix4x4.Identity), ("Cancelling", true)));
            return list;
        }
        var type = Of("GhostKept");
        object New() => type.GetConstructors(Headless.Any).Single().Invoke(["a test's ghost", 0f]);
        object? Ask(object kept, string how, object skins) => type.GetMethod(how, Headless.Any)!.Invoke(kept, [skins]);
        var work = type.GetField("work", Headless.Any)!;
        bool Working(object kept) => work.GetValue(kept) != null;

        object[] good = Hand(true), bad = Hand(false), other = Hand(true);
        var kept = New();
        var first = Ask(kept, "Beside", Skins(good, "j_te_l"));
        var shape = work.GetValue(kept)!;
        Check("a hand's ghost: beside the frame, there a while later", first == null && Till(() => Ask(kept, "Beside", Skins(good, "j_te_l")) != null));
        var its = Ask(kept, "Beside", Skins(good, "j_te_l"));
        Check("...the same one from then on", ReferenceEquals(Ask(kept, "Beside", Skins(good, "j_te_l")), its) && ReferenceEquals(Ask(kept, "Here", Skins(good, "j_te_l")), its) && !Working(kept));
        Check("...another hand's: made anew", Ask(kept, "Beside", Skins(other, "j_te_l")) == null && Till(() => Ask(kept, "Beside", Skins(other, "j_te_l")) is { } next && !ReferenceEquals(next, its)));

        // (the same triangle as a prop, on its one bone)
        object? OnBone(Matrix4x4 bone) => shape.GetType().GetMethod("OnBone", Headless.Any)!.Invoke(shape, [bone]);
        Matrix4x4 Bone(object pose) => ((Matrix4x4[])Headless.Field(pose.GetType(), "Bones")!.GetValue(pose)!)[0];
        var still = OnBone(Matrix4x4.Identity);
        Check("a prop at rest keeps its pose", still != null && ReferenceEquals(still, OnBone(Matrix4x4.Identity)));
        var larger = Matrix4x4.CreateScale(2f);
        Check("a change of size leaves the last frame alone", still != null && OnBone(larger) is { } resized && Bone(resized) == larger && Bone(still) == Matrix4x4.Identity);

        kept = New();
        Check("one that can't be made: tried once", Ask(kept, "Beside", Skins(bad, "j_te_l")) == null && Working(kept) && Till(() => Ask(kept, "Beside", Skins(bad, "j_te_l")) == null && !Working(kept)));
        Check("...with another bone there, once more", Ask(kept, "Beside", Skins(bad, "j_te_l", "j_ude_b_l")) == null && Working(kept));
        kept = New();
        Check("...made at once: the same, and another hand's is", Ask(kept, "Here", Skins(bad, "j_te_l")) == null && Ask(kept, "Beside", Skins(bad, "j_te_l")) == null && !Working(kept) && Ask(kept, "Here", Skins(good, "j_te_l")) != null);
    }

    private static object Mesh(int points) {
        var type = Headless.Kind("GhostSkinMesh")!;
        var mesh = Activator.CreateInstance(type, true)!;
        void Give(string field, int many) { var f = type.GetField(field)!; f.SetValue(mesh, Array.CreateInstance(f.FieldType.GetElementType()!, many)); }
        Give("Vertices", points);
        Give("Bones", 1);
        type.GetField("Indices")!.SetValue(mesh, points == 0 ? [] : new[] { 0, 1, 2 });
        return mesh;
    }

    private static void ActorElbow(Headless h) {
        var me = Headless.Someone("", 0, default);
        var actor = Headless.Someone("", 2, default);
        Headless.Around(me, actor);
        var skin = Headless.New("SkinCloud", ("Signature", h.Call("Worn", actor.Address)), ("IncludeGhostHand", true), ("Done", true));
        var elbows = (Array)skin.GetType().GetProperty("GhostElbow", Headless.Any)!.GetValue(skin)!;
        elbows.SetValue(Array.CreateInstance(Headless.Kind("GhostHandMesh")!, 1), 1);
        ((IDictionary)h.Get("skins.there")!)[actor.Address] = skin;

        h["grabbing.holdElbowLight"] = (actor.Address, 1, 0f, true, false);
        h.Call("grabbing.LightHoldElbow");
        Check("the elbow hovered last frame lights the actor's arm", h.Get("handleGhost.handleWant") is (nint who, 1, _, _, _) && who == actor.Address);

        h.Call("handleGhost.BeginHandles");
        h["grabbing.holdElbowLight"] = (actor.Address, 1, 0f, true, true);
        Headless.Around(me);
        h.Call("grabbing.LightHoldElbow");
        Check("an actor gone before the next frame leaves no elbow lit", h.Get("handleGhost.handleWant") == null && h.Get("grabbing.holdElbowLight") == null);
    }

    private static void BadGrip(Headless h) {
        var grips = h.Get("grips")!;
        object? Ask(string what, params object?[] asked) => grips.GetType().GetMethods(Headless.Any).Single(m => m.Name == what && m.GetParameters()[0].Name == "how").Invoke(grips, asked);
        var kinds = Enum.GetNames(Headless.Dll.GetType("GrabbySlappy.RpHoldKind", true)!);
        // (a hand with no knuckles: looking for a grip on it throws. Each kind in a size of its own, so none's taken for another)
        var form = Headless.New("RpHandForm");
        Headless.Set(form, "Root", Array.CreateInstance(typeof(System.Numerics.Vector3), 0));
        var wrong = new List<string>();
        for(var kind = 0; kind < kinds.Length; kind++) {
            var how = Headless.New("RpHow", ("Kind", kind), ("Radius", .01f));
            object?[] asked = [how, form, .1f, 1f + kind, 0f];
            if(!Till(() => (bool)Ask("Ready", asked)!)) { wrong.Add($"{kinds[kind]} never ready"); continue; }
            var grip = Ask("For", asked);
            if(grip == null || !ReferenceEquals(grip, Ask("For", asked)) || !Whole(grip)) wrong.Add(kinds[kind]);
        }
        Check($"a grip that can't be worked out is a plain one, in all {kinds.Length} ways of holding", wrong.Count == 0, string.Join(", ", wrong));
        // (asked for at once, nobody having waited for it)
        Check("...asked for at once too", Ask("For", Headless.New("RpHow", ("Kind", 0), ("Radius", .01f)), form, .1f, 99f, 0f) is { } now && Whole(now));
        // (nothing thrown, but no way was any good either)
        var nowhere = Headless.New("RpHandForm");
        Headless.Set(nowhere, "Root", Enumerable.Repeat(new System.Numerics.Vector3(float.NaN), 5).ToArray());
        Check("...and a hand that can't be measured", Ask("For", Headless.New("RpHow", ("Kind", Array.IndexOf(kinds, "Cup")), ("Radius", .01f)), nowhere, .1f, 199f, 0f) is { } cup && Whole(cup));
    }

    /// <summary>A grip that can be posed: fingers, a place and two ways across each other, all of them numbers.</summary>
    private static bool Whole(object grip) {
        T Of<T>(string name) => (T)grip.GetType().GetProperty(name)!.GetValue(grip)!;
        var (at, axis, side) = (Of<System.Numerics.Vector3>("At"), Of<System.Numerics.Vector3>("Axis"), Of<System.Numerics.Vector3>("Side"));
        return Of<float[]>("Shape") is { Length: 84 } shape && shape.All(float.IsFinite) && float.IsFinite(at.LengthSquared()) &&
            MathF.Abs(axis.Length() - 1) < 1e-3f && MathF.Abs(side.Length() - 1) < 1e-3f && MathF.Abs(System.Numerics.Vector3.Dot(axis, side)) < 1e-3f;
    }
}
