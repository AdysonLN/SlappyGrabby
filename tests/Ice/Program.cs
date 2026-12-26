using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using SlappyProps;

namespace GrabbySlappy.Tests;

// A glass's ice (IceInGlass, source/IceInGlass.cs): a mug's marshmallows were settled in the frame it was taken in, 11 ms, though none were to be seen.
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if(!ok) failed++;
    }

    // (a straight glass with six cubes in two layers)
    private static readonly PropRig Glass = new() {
        Kind = "drink",
        Inner = [[.005f, .034f], [.05f, .036f], [.10f, .038f]],
        Ice = Enumerable.Range(0, 6).Select(i => new[] { .016f * MathF.Cos(i * MathF.Tau / 3), .016f * MathF.Sin(i * MathF.Tau / 3), i < 3 ? .03f : .055f, .009f }).ToArray(),
    };
    private static readonly Vector3 Up = Vector3.Normalize(new Vector3(.05f, .02f, 1));
    private const float Level = .07f, Dt = 1 / 60f;

    private static void Frame(IceInGlass ice, Part[] parts, bool on, bool seen = true, PropRig? rig = null) =>
        ice.Pose(parts, rig ?? Glass, on, on && seen, Up, Up, Level, true, default, Dt);
    private static Part[] Parts() => Enumerable.Repeat(Part.Identity, 16).ToArray();
    private static bool Hidden(Part[] parts) => Enumerable.Range(GlassIce.First, 6).All(i => parts[i].Scale.X < .001f);
    private static bool Shown(Part[] parts) => Enumerable.Range(GlassIce.First, 6).All(i => parts[i].Scale == Vector3.One);

    private static int Main() {
        var none = new IceInGlass();
        var parts = Parts();
        for(var i = 0; i < 5; i++) Frame(none, parts, on: false);
        Check("none asked for: nothing worked out", none.Settling == null);
        Check("none asked for: none to be seen", Hidden(parts));
        Check("the other bones left alone", parts[0] == Part.Identity && parts[1] == Part.Identity && parts[8] == Part.Identity);

        // (every other thread kept busy: whatever's settled by the end of the call was settled in the frame)
        ThreadPool.GetMinThreads(out _, out var io);
        ThreadPool.SetMinThreads(1, io);
        Check("one thread to work with", ThreadPool.SetMaxThreads(Environment.ProcessorCount, io));
        using var let = new ManualResetEventSlim();
        for(var i = 0; i < Environment.ProcessorCount; i++) ThreadPool.UnsafeQueueUserWorkItem(_ => let.Wait(), null);
        var ice = new IceInGlass();
        parts = Parts();
        Frame(ice, parts, on: true);
        var asked = ice.Settling;
        Check("asked for: begun, not done in the frame", asked is { IsCompleted: false });
        Check("not settled yet: none to be seen", Hidden(parts));
        Frame(ice, parts, on: true);
        Check("begun once", ReferenceEquals(asked, ice.Settling) && Hidden(parts));
        let.Set();
        Check("settled", asked!.Wait(10_000));

        // (as it was when it was settled in the frame, and a frame on from there)
        var want = GlassIce.For(Glass);
        want.Settle(Up, Up, Level, true);
        want.Step(Up, Up, Level, true, default, Dt);
        var wanted = Parts();
        want.Pose(wanted);
        Frame(ice, parts, on: true);
        Check("settled: to be seen", Shown(parts));
        Check("where it'd have been", parts.SequenceEqual(wanted));

        // (taken out: it stays as it was, and goes on from there)
        Frame(ice, parts, on: false);
        Check("taken out: none to be seen", Hidden(parts));
        Frame(ice, parts, on: true);
        want.Step(Up, Up, Level, true, default, Dt);
        want.Pose(wanted);
        Check("back in: on from where it was", parts.SequenceEqual(wanted));
        Frame(ice, parts, on: true, seen: false);
        Check("turned over: moves on unseen", Hidden(parts));
        want.Step(Up, Up, Level, true, default, Dt);
        want.Step(Up, Up, Level, true, default, Dt);
        want.Pose(wanted);
        Frame(ice, parts, on: true);
        Check("...and is there where it'd be", parts.SequenceEqual(wanted));

        // (a prop that never has any)
        var bare = new IceInGlass();
        parts = Parts();
        Frame(bare, parts, on: true, rig: new PropRig { Kind = "drink", Inner = Glass.Inner });
        Check("a glass without any: nothing done", bare.Settling == null && parts.All(p => p == Part.Identity));

        Background.Close();
        var late = new IceInGlass();
        parts = Parts();
        for(var i = 0; i < 3; i++) Frame(late, parts, on: true);
        Check("unloading: none, and nothing thrown", late.Settling is { IsCanceled: true } && Hidden(parts));
        Check("none left running", Background.Left(TimeSpan.FromSeconds(5)).Length == 0);

        Console.WriteLine(failed == 0 ? "All good." : $"{failed} failed.");
        return failed == 0 ? 0 : 1;
    }
}