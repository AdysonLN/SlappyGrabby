using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;

namespace GrabbySlappy.Tests;

// A shaft that Customize+ draws longer than it's posed (#113): how much longer is measured in one frame and gone by in the next
// (source/ShaftsDrawn.cs), and the soft shaft of the built GrabbySlappy.dll is kept off a leg by its length as drawn.
//   dotnet run            today's Debug build
internal static class Program {
    private static int failed;

    internal static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    internal static void Case(string what, Func<(bool Ok, object? Saw)> right) {
        try { var (ok, saw) = right(); Check(what, ok, saw); } catch(Exception ex) { Check(what, false, (ex.InnerException ?? ex).ToString()); }
    }

    private const nint Someone = 0x1000;
    private static readonly object Rig = new();
    private static Quaternion Turned(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * MathF.PI / 180);

    /// <summary>Six joints 2 cm apart, pointing ahead, turned about the first.</summary>
    private static Vector3[] Straight(float degrees = 0) => Enumerable.Range(0, 6).Select(k => new Vector3(0, 1, 0.1f) + Vector3.Transform(new Vector3(0, 0, 0.02f * k), Turned(degrees))).ToArray();
    /// <summary>What Customize+ makes of it: bigger about its base, all of it moved.</summary>
    private static Vector3[] Bigger(Vector3[] of, float by, Vector3 moved = default) => of.Select(p => of[0] + (p - of[0]) * by + moved).ToArray();
    private static bool Near(Vector3[] a, Vector3[] b, float within = 1e-5f) => a.Zip(b).All(p => Vector3.Distance(p.First, p.Second) < within);
    private static Quaternion[] Turns(int count, float degrees = 0) => Enumerable.Repeat(Turned(degrees), count).ToArray();

    private static void Frame(ShaftsDrawn on, Vector3[] posed, float turn, Vector3[] drawn) {
        var shaft = on.Of(Someone, 0, Rig, posed.Length);
        shaft.Leave(posed, Turns(posed.Length, turn));
        shaft.Draw(drawn);
        on.Over();
    }
    private static Vector3[] Next(ShaftsDrawn on, Vector3[] posed, float turn = 0) {
        var now = posed.ToArray();
        on.Of(Someone, 0, Rig, posed.Length).AsDrawn(now, Turns(posed.Length, turn));
        on.Over();
        return now;
    }

    private static int Main() {
        Case("not measured yet: as posed", () => { var on = new ShaftsDrawn(); return (Near(Next(on, Straight()), Straight()), null); });
        Case("measured once: as long as it's drawn, in the next frame", () => {
            var on = new ShaftsDrawn();
            Frame(on, Straight(), 0, Bigger(Straight(), 2.64f));
            var now = Next(on, Straight());
            return (Near(now, Bigger(Straight(), 2.64f)), now[^1]);
        });
        Case("...posed otherwise by then: just as long, its new way", () => {
            var on = new ShaftsDrawn();
            Frame(on, Straight(), 0, Bigger(Straight(), 2.64f));
            var now = Next(on, Straight(70), 70);
            return (Near(now, Bigger(Straight(70), 2.64f)), now[^1]);
        });
        Case("its base moved: goes with that bone", () => {
            var on = new ShaftsDrawn();
            Frame(on, Straight(), 0, Bigger(Straight(), 1.5f, new(0, 0, 0.03f)));
            var now = Next(on, Straight(90), 90);
            return (Near(now, Bigger(Straight(90), 1.5f, Vector3.Transform(new(0, 0, 0.03f), Turned(90)))), now[0]);
        });
        Case("one stretch only made longer: that one, the ones after it moved along", () => {
            var on = new ShaftsDrawn();
            var drawn = Straight();
            for(var k = 3; k < 6; k++) drawn[k].Z += 0.02f;
            Frame(on, Straight(), 0, drawn);
            return (Near(Next(on, Straight()), drawn), null);
        });
        Case("a scale on the whole shaft: still twice as long when it bends", () => {
            var shaft = new ShaftsDrawn().Of(Someone, 0, Rig, 3);
            Vector3 a = new(0, 0, 0.02f);
            shaft.Leave([Vector3.Zero, a, 2 * a], Turns(3));
            shaft.Draw([Vector3.Zero, 2 * a, 4 * a]);
            Vector3[] now = [Vector3.Zero, a, a - Vector3.UnitY * 0.02f];
            var drawn = Bigger(now, 2);
            shaft.AsDrawn(now, [Turned(0), Turned(90), Turned(90)]);
            return (Near(now, drawn), now[^1]);
        });
        Case("a hand on a bend: each bone's offset goes with its own turn", () => {
            var shaft = new ShaftsDrawn().Of(Someone, 0, Rig, 3);
            Vector3 a = new(0, 0, 0.02f), b = new(0, -0.02f, 0.02f);
            shaft.Leave([Vector3.Zero, a, b], [Turned(0), Turned(90), Turned(90)]);
            shaft.Draw([Vector3.Zero, a - Vector3.UnitY * 0.005f, b - Vector3.UnitY * 0.01f]);
            // (the bend goes the other way next frame, the base stays put)
            Vector3[] now = [Vector3.Zero, a, a + Vector3.UnitY * 0.02f];
            shaft.AsDrawn(now, [Turned(0), Turned(-90), Turned(-90)]);
            return (Near(now, [Vector3.Zero, a + Vector3.UnitY * 0.005f, a + Vector3.UnitY * 0.03f]), now[1]);
        });
        Case("taken off again: back to as posed within half a second", () => {
            var on = new ShaftsDrawn();
            Frame(on, Straight(), 0, Bigger(Straight(), 3));
            for(var i = 0; i < 30; i++) Frame(on, Straight(), 0, Straight());
            return (Near(Next(on, Straight()), Straight(), 1e-3f), Next(on, Straight())[^1]);
        });
        Case("going by it doesn't feed on itself: a hundred frames on, as long as after one", () => {
            var on = new ShaftsDrawn();
            for(var i = 0; i < 100; i++) { Next(on, Straight(i % 80), i % 80); Frame(on, Straight(i % 80), i % 80, Bigger(Straight(i % 80), 2)); }
            return (Near(Next(on, Straight()), Bigger(Straight(), 2)), Next(on, Straight())[^1]);
        });
        Case("drawn nowhere sane, or on top of itself: nothing taken from it that isn't a number", () => {
            var on = new ShaftsDrawn();
            var bad = Straight();
            bad[2].Y = float.NaN;
            Frame(on, Straight(), 0, bad);
            var still = Near(Next(on, Straight()), Straight());
            Frame(on, new Vector3[6], 0, Straight());
            Frame(on, Straight(), 0, Bigger(Straight(), 1000));
            var now = Next(on, Straight());
            return (still && now.All(p => float.IsFinite(p.X + p.Y + p.Z)) && Vector3.Distance(now[0], now[^1]) <= 0.1f * ShaftsDrawn.Most + 1e-4f, now[^1]);
        });
        Case("drawn, but not known how it was left: not measured", () => {
            var on = new ShaftsDrawn();
            on.Of(Someone, 0, Rig, 6).Draw(Bigger(Straight(), 2));
            on.Of(Someone, 0, Rig, 6).Leave(Straight(), Turns(6));
            on.Over();   // (the measuring failed: what was left then isn't for a later frame)
            on.Of(Someone, 0, Rig, 6).Draw(Bigger(Straight(), 2));
            on.Over();
            return (Near(Next(on, Straight()), Straight()), null);
        });
        Case("another skeleton: started over", () => {
            var on = new ShaftsDrawn();
            Frame(on, Straight(), 0, Bigger(Straight(), 2));
            var now = Straight();
            on.Of(Someone, 0, new object(), 6).AsDrawn(now, Turns(6));
            return (Near(now, Straight()), now[^1]);
        });
        Case("asked for twice in a frame: measured once, and not in a frame nobody asks", () => {
            var on = new ShaftsDrawn();
            var same = on.Of(Someone, 0, Rig, 6) == on.Of(Someone, 0, Rig, 6);
            var one = on.Now.Count;
            on.Of(Someone, 1, Rig, 4);
            var two = on.Now.Count;
            on.Over();
            return (same && one == 1 && two == 2 && on.Now.Count == 0, $"{same} {one} {two} {on.Now.Count}");
        });

        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        Built.Run();
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
