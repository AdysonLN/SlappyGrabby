using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

// The maths everybody calls gives the numbers it gave: numbers.txt was written by the build before they were taken out of Plugin
// (a46ff31). Asked by name of the built dll, wherever they are by now (tests/Contracts/Headless.cs).
// And the reset buttons of the DPS settings.
//   dotnet run            today's Debug build
//   dotnet run -- write   numbers.txt anew: only for a new case, never to make this pass
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static object Call(string method, params object?[] args) => new Headless().Call(method, args)!;

    // ---- one answer as numbers

    private static IEnumerable<double> Numbers(object? of) => of switch {
        float f => [f],
        double d => [d],
        bool b => [b ? 1 : 0],
        Vector2 v => [v.X, v.Y],
        Vector3 v => [v.X, v.Y, v.Z],
        Quaternion q => [q.X, q.Y, q.Z, q.W],
        Matrix4x4 m => Enumerable.Range(0, 16).Select(i => (double)m[i / 4, i % 4]),
        hkQsTransformf t => [t.Translation.X, t.Translation.Y, t.Translation.Z, t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W, t.Scale.X, t.Scale.Y, t.Scale.Z],
        ITuple t => Enumerable.Range(0, t.Length).SelectMany(i => Numbers(t[i])),
        _ => throw new InvalidOperationException($"no numbers in {of}"),
    };

    private static hkQsTransformf Bone(Vector3 at, Quaternion turn, Vector3 scale) {
        var t = new hkQsTransformf();
        (t.Translation.X, t.Translation.Y, t.Translation.Z) = (at.X, at.Y, at.Z);
        (t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
        (t.Scale.X, t.Scale.Y, t.Scale.Z) = (scale.X, scale.Y, scale.Z);
        return t;
    }

    private static readonly Quaternion Turned = Quaternion.CreateFromYawPitchRoll(.7f, -.4f, 1.9f), Over = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1, 2, -.5f)), 4.1f);   // (the second: past a half turn)

    // (a face's marks, as many as the plugin has and as far apart; made up)
    private static readonly Vector3[] Marks = [new(.025f, .032f, .039f), new(-.025f, .032f, .039f), new(.006f, .001f, .072f), new(-.006f, .001f, .072f), new(0, .019f, .074f), new(.045f, .043f, .046f), new(-.045f, .043f, .046f), new(0, 0, 0)];

    /// <summary>The marks as they'd be on a face this big, turned, moved, and its left and right the other way round.</summary>
    private static List<(Vector3 Here, Vector3 There)> Face(Quaternion turn, float big, bool mirrored, int marks = 8) =>
        Marks.Take(marks).Select(m => (Vector3.Transform((mirrored ? m with { X = -m.X } : m) * big, turn) + new Vector3(.1f, 1.5f, -.2f), m)).ToList();

    private static (object? Turn, float Big, bool Flipped, bool Ok) Fit(List<(Vector3 Here, Vector3 There)> face) {
        object?[] args = [face, null, 0f, false];
        var ok = (bool)Call("MouthFit", args);
        return (args[1], (float)args[2]!, (bool)args[3]!, ok);
    }

    private static IEnumerable<(string Name, object? Answer)> Cases() {
        Vector3 x = Vector3.UnitX, y = Vector3.UnitY, a = new(.3f, -1.2f, 2f), b = new(-2f, .4f, .7f);
        foreach(var (one, other) in new[] { (0f, 0f), (3f, -3f), (-3f, 3f), (7f, .5f), (-9f, 9f), (.2f, .1f), (100f, -100f) }) yield return ($"AngleDelta {one} {other}", Call("AngleDelta", one, other));
        foreach(var d in new[] { 0f, 179f, 180f, 181f, -180f, -181f, 359f, 360f, 540f, -540f, 725f, -1000f }) yield return ($"WrapDegrees {d}", Call("WrapDegrees", d));
        foreach(var s in new[] { -.5f, 0f, .25f, .5f, 1f, 1.5f }) yield return ($"SmoothStep {s}", Call("SmoothStep", s));
        yield return ("SafeNormal", Call("SafeNormal", a, x));
        yield return ("SafeNormal of nothing", Call("SafeNormal", new Vector3(1e-6f), x));
        yield return ("Pitch", Call("Pitch", .6f, new Vector2(1, .5f)));
        yield return ("Pitch back", Call("Pitch", -4f, new Vector2(-.3f, 2)));

        yield return ("FromTo", Call("FromTo", a, b));
        yield return ("FromTo the same way", Call("FromTo", a, a * 3));
        yield return ("FromTo straight opposite", Call("FromTo", y, -y));
        yield return ("FromTo straight opposite, along x", Call("FromTo", x, -x));
        yield return ("FromTo nothing", Call("FromTo", a, Vector3.Zero));
        yield return ("TurnFrame", Call("TurnFrame", a, b, x, y));
        yield return ("TurnFrame, fingers along the facing", Call("TurnFrame", a, a, y, x));
        foreach(var share in new[] { 0f, .3f, 1f, 2f }) yield return ($"TurnToward by {share}", Call("TurnToward", a, b, share, y));
        yield return ("TurnToward straight opposite", Call("TurnToward", x, -x, .25f, y));
        foreach(var (from, to) in new[] { (3f, -3f), (-3f, 3f), (.1f, 9f), (.1f, .2f) }) yield return ($"TurnToward {from} {to}", Call("TurnToward", from, to, .5f));
        foreach(var share in new[] { -1f, .3f, 1f }) yield return ($"Slerp by {share}", Call("Slerp", Vector3.Normalize(a), Vector3.Normalize(b), share, y));
        yield return ("Slerp straight opposite", Call("Slerp", x, -x, .25f, y));
        yield return ("Slerp straight opposite, over the same way", Call("Slerp", x, -x, .25f, x));
        foreach(var by in new[] { 0f, .5f, 1.5f, -1f }) yield return ($"ScaleTurn by {by}", Call("ScaleTurn", Turned, by));
        yield return ("ScaleTurn past a half turn", Call("ScaleTurn", Over, .5f));
        yield return ("ScaleTurn of none", Call("ScaleTurn", Quaternion.Identity, 2f));

        hkQsTransformf parent = Bone(a, Turned, new(1.2f, .8f, 1.1f)), child = Bone(b, Over, new(.9f, 1.3f, 1f));
        yield return ("ToMatrix", Call("ToMatrix", a, Turned, new Vector3(1.2f, .8f, 1.1f)));
        foreach(var share in new[] { 0f, .35f, 1f }) yield return ($"Blend by {share}", Call("Blend", parent, child, share));
        var local = Call("Relative", parent, child);
        yield return ("Relative", local);
        yield return ("Relative to a parent without a size", Call("Relative", Bone(a, Turned, new(1, 0, 1)), child));
        yield return ("Compose", Call("Compose", parent, local));

        foreach(var (name, face) in new[] { ("a face", Face(Quaternion.Identity, 1, false)), ("a face turned", Face(Turned, 1.2f, false)), ("a face turned and mirrored", Face(Over, .8f, true)), ("a face of four marks", Face(Turned, 1, false, 4)), ("three marks", Face(Turned, 1, false, 3)) }) {
            var fit = Fit(face);
            yield return ($"MouthFit {name}", (fit.Ok, fit.Big, fit.Flipped));
            if(!fit.Ok) continue;
            foreach(var (n, turn) in new[] { ("none", Quaternion.Identity), ("one", Turned), ("past a half turn", Over) }) yield return ($"MouthTurnHere {name}, {n}", Call("MouthTurnHere", fit.Turn, turn));
        }
    }

    /// <summary>What must be so whatever the numbers were: said by what they're for, not by the build before.</summary>
    private static void Meant() {
        var fit = Fit(Face(Over, .8f, true));
        Check("a mirrored face is found mirrored, and as big as it is", fit is { Ok: true, Flipped: true } && MathF.Abs(fit.Big - .8f) < 1e-3f, fit);
        fit = Fit(Face(Turned, 1.2f, false));
        var here = (Quaternion)Call("MouthTurnHere", fit.Turn, Over);
        var wanted = Turned * Over * Quaternion.Conjugate(Turned);
        Check("a turned one isn't, and a turn on it is that turn as the face is turned", fit is { Ok: true, Flipped: false } && MathF.Abs(Quaternion.Dot(here, wanted)) > 1 - 1e-5f, $"{fit}, {here}, {wanted}");
        Check("from 3 to -3 is the short way round", MathF.Abs((float)Call("AngleDelta", -3f, 3f) - (MathF.Tau - 6)) < 1e-5f, Call("AngleDelta", -3f, 3f));
        static float Wrapped(float angle) => (float)Call("WrapPi", angle);
        var past = MathF.BitIncrement(MathF.PI);
        Check("a half turn keeps its sign", Wrapped(MathF.PI) == MathF.PI && Wrapped(-MathF.PI) == -MathF.PI);
        Check("just past a half turn goes the other way", Wrapped(past) == past - MathF.Tau && Wrapped(-past) == MathF.Tau - past);
        Check("a missing or infinite angle gives no turn", Wrapped(float.NaN) == 0 && Wrapped(float.PositiveInfinity) == 0);
        var turn = Task.Run(() => (float)Call("TurnToward", 0f, float.MaxValue, MathF.PI) == MathF.IEEERemainder(float.MaxValue, MathF.Tau)
            && (float)Call("TurnToward", 1f, float.NegativeInfinity, .5f) == 1f);
        Check("a huge angle wraps and an infinite one leaves the facing alone", turn.Wait(TimeSpan.FromSeconds(5)) && turn.Result);
        Check("190 degrees are -170", (float)Call("WrapDegrees", 190f) == -170f, Call("WrapDegrees", 190f));
        hkQsTransformf parent = Bone(new(1, 2, 3), Turned, new(1.2f, .8f, 1.1f)), child = Bone(new(-1, .5f, 0), Over, new(.9f, 1.3f, 1));
        var back = Numbers(Call("Compose", parent, Call("Relative", parent, child))).ToArray();
        Check("a bone taken off its parent and put back is where it was", Same(back[..3], Numbers(child).ToArray()[..3]) && Same(back[7..], Numbers(child).ToArray()[7..]), string.Join(" ", back));
        Check("written down for a recording", (string)Call("LogV", new Vector3(1.23456f, 0, -2)) == "[1.2346,0,-2]" && (string)Call("LogQ", new Quaternion(0, .5f, 0, 1)) == "[0,0.5,0,1]", Call("LogV", new Vector3(1.23456f, 0, -2)));
    }

    // ---- the reset buttons (source/DpsReset.cs): whose settings they're handed, and nobody else's

    private static void Resets() {
        object Settings() => Activator.CreateInstance(Headless.SettingsType)!;
        object? Of(object settings, string field) => Headless.Field(settings.GetType(), field)!.GetValue(settings);
        bool Usual(int section, object of, object? mine) => (bool)Call("DpsSectionIsDefault", section, of, mine);

        var sections = (System.Collections.IDictionary)Headless.Field(Headless.Dll.GetType("GrabbySlappy.DpsReset")!, "DpsSectionResets")!.GetValue(null)!;
        var unusual = sections.Keys.Cast<int>().Where(s => !Usual(s, Settings(), Settings())).ToList();
        Check("new settings are as they come, in every dropdown", sections.Count > 10 && unusual.Count == 0, string.Join(", ", unusual));

        object mine = Settings(), actors = Settings();
        foreach(var one in new[] { mine, actors }) { Headless.Set(one, "KnotAtCm", 9f); ((float[])Of(one, "JiggleStrength")!)[1] = 2; Headless.Set(one, "SndStrokeFar", 3f); }
        Check("a changed one is seen", !Usual(10, actors, null) && !Usual(3, actors, null));
        Check("what's yours alone is looked at in yours, and left out without them", !Usual(17, Settings(), mine) && Usual(17, actors, null));
        foreach(var section in new[] { 10, 3, 17 }) Call("DpsSectionReset", section, actors, null);
        Check("put back on an actor's", Usual(10, actors, null) && Usual(3, actors, null) && ((float[])Of(actors, "JiggleStrength")!)[1] == 1);
        Check("...what's yours alone isn't, there", (float)Of(actors, "SndStrokeFar")! == 3);
        Check("...and yours stay as they were", (float)Of(mine, "KnotAtCm")! == 9 && ((float[])Of(mine, "JiggleStrength")!)[1] == 2 && (float)Of(mine, "SndStrokeFar")! == 3);
        Call("DpsSectionReset", 17, actors, mine);
        Check("what's yours alone is put back on yours", (float)Of(mine, "SndStrokeFar")! == 8 && (float)Of(mine, "KnotAtCm")! == 9);

        var stroke = ((Array)Of(mine, "HandStrokes")!).GetValue(1)!;
        var speed = Headless.Field(stroke.GetType(), "Speed")!;
        speed.SetValue(stroke, (float)speed.GetValue(stroke)! + 1);
        var seen = !Usual(0, mine, mine);
        Call("DpsSectionReset", 0, mine, mine);
        Check("a hand's stroke is put back with new ones, not with those everybody is measured by", seen && Usual(0, mine, mine) &&
            !ReferenceEquals(((Array)Of(mine, "HandStrokes")!).GetValue(1), ((Array)Of(Headless.Field(Headless.Dll.GetType("GrabbySlappy.DpsReset")!, "SettingsDefaults")!.GetValue(null)!, "HandStrokes")!).GetValue(1)));
    }

    private static bool Same(double[] now, double[] was) => now.Length == was.Length && now.Zip(was).All(p => Math.Abs(p.First - p.Second) <= 2e-5 * Math.Max(1, Math.Abs(p.Second)));

    private static int Main(string[] args) {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        var file = Path.Combine(Headless.Meta("Here"), "numbers.txt");
        var now = Cases().Select(c => (c.Name, Is: Numbers(c.Answer).ToArray())).ToList();
        if(args is ["write"]) {
            File.WriteAllLines(file, now.Select(c => $"{c.Name}: {string.Join(' ', c.Is.Select(n => n.ToString("0.#######", CultureInfo.InvariantCulture)))}"));
            return 0;
        }
        var was = File.ReadAllLines(file).Select(l => l.Split(": ")).ToDictionary(l => l[0], l => l[1].Split(' ').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray());
        foreach(var (name, numbers) in now) Check(name, was.Remove(name, out var then) && Same(numbers, then), string.Join(' ', numbers));
        Check("every number written down is asked for", was.Count == 0, string.Join(", ", was.Keys));
        Meant();
        Resets();
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
