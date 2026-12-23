using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;

namespace GrabbySlappy.Tests;

// A cigarette lit on the walk came off the face for a moment: on its way from the fingers to the lips (and back) it started from
// where it had been in the world, and that was left behind. Walked here the same way. No game needed.
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok, string saw) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {saw}");
        if(!ok) failed++;
    }

    // (off the one who holds it: between the fingers at the mouth, and in the lips)
    private static readonly Vector3 Fingers = new(.02f, 1.40f, .13f), Lips = new(0, 1.42f, .11f);
    private static readonly Quaternion InFingers = Quaternion.CreateFromYawPitchRoll(.25f, .1f, 0), InLips = Quaternion.Identity;

    /// <summary>How far it gets from where it is on somebody standing still, at the worst; and how long it's on its way.</summary>
    private static (float Off, float Turned, float Took) Walk(float speed, float turning, int fps, bool along, bool back) {
        var (from, fromTurn, to, toTurn) = back ? (Lips, InLips, Fingers, InFingers) : (Fingers, InFingers, Lips, InLips);
        var dt = 1f / fps;
        (Vector3 At, Quaternion Turn) root = (new Vector3(40, 3, -70), Quaternion.CreateFromAxisAngle(Vector3.UnitY, .8f));
        Vector3 World(Vector3 at) => root.At + Vector3.Transform(at, root.Turn);
        var (fromAt, fromWorld, stood) = (World(from), Quaternion.Normalize(root.Turn * fromTurn), root);
        float over = 0, still = 0, off = 0, turned = 0, took = 0;
        while(over < 1 && took < 3) {
            root = (root.At + Vector3.Transform(new Vector3(0, 0, speed * dt), root.Turn), Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, turning * dt) * root.Turn));
            if(along) { (fromAt, fromWorld) = PropOver.Along(fromAt, fromWorld, stood, root); stood = root; }
            (over, var at, var turn) = PropOver.Step(over, fromAt, fromWorld, World(to), Quaternion.Normalize(root.Turn * toTurn), dt);
            (still, var stillAt, var stillTurn) = PropOver.Step(still, from, fromTurn, to, toTurn, dt);
            off = MathF.Max(off, Vector3.Distance(at, World(stillAt)));
            turned = MathF.Max(turned, 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(turn, Quaternion.Normalize(root.Turn * stillTurn))), 0, 1)) * 180 / MathF.PI);
            took += dt;
        }
        return (off, turned, took);
    }

    private static int Main(string[] args) {
        foreach(var (how, speed, turning) in new[] { ("standing", 0f, 0f), ("walking", 2.4f, 0f), ("running", 6f, 0f), ("running round a corner", 6f, 4f), ("turning on the spot", 0f, 4f), ("mounted", 14f, 1f) })
            foreach(var back in new[] { false, true }) {
                var runs = new[] { 20, 30, 60, 144 }.Select(fps => (New: Walk(speed, turning, fps, true, back), Old: Walk(speed, turning, fps, false, back))).ToArray();
                var worst = runs.Max(r => r.New.Off);
                var old = runs.Max(r => r.Old.Off);
                Check($"{how}, {(back ? "lips to hand" : "hand to lips")}: it stays with them", worst < .001f && runs.All(r => r.New.Turned < .5f) && (speed == 0 || old > .02f),
                    $"{worst * 1000:0.00} mm off (left behind, as it was: {old * 100:0.0} cm), {runs.Max(r => r.New.Took):0.00} s");
            }
        // (it starts where it was and ends where it goes, no jump on the way)
        Vector3 last = Fingers;
        float over = 0, step = 0;
        while(over < 1) { (over, var at, _) = PropOver.Step(over, Fingers, InFingers, Lips, InLips, 1f / 60); step = MathF.Max(step, Vector3.Distance(last, at)); last = at; }
        Check("it gets there, in small steps", Vector3.Distance(last, Lips) < 1e-5f && step < .012f, $"{step * 1000:0.0} mm at most in a frame");
        // (where it's used needs the game: only read)
        var folder = args.Length > 0 ? args[0] : typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Source").Value!;
        var text = File.ReadAllText(Path.Combine(folder, "RpProps.cs"));
        Check("a prop's drawn by this", text.Contains("PropOver.Along(item.FromAt") && text.Contains("PropOver.Step(item.Over"), "RpProps.cs");
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed;
    }
}
