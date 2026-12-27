using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;

namespace GrabbySlappy.Tests;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class FixtureAttribute : Attribute { }

/// <summary>One landmark over a move. Feed both results of each frame together, in metres in the same space.
/// Gap is the contact error, depth is positive inside. Give each phase or event its own state number.
/// A fixture is a static void method with [Fixture]. Give each move and frame rate a fresh replay.</summary>
internal sealed class Replay(string name, float mm = 1, float degrees = .25f) {
    internal static ReadOnlySpan<int> Rates => [30, 60, 144];
    internal readonly record struct Sample(Vector3 Position, Quaternion Turn, float Gap = 0, float Depth = 0, int State = 0);

    private Sample previous, last;
    private int count, worst;
    private float most, oldStep, step, oldGap, gap, oldDepth, depth;
    private string? difference;

    internal static void Require(bool ok, string what) {
        if(!ok) throw new InvalidOperationException(what);
    }

    internal static float Degrees(Quaternion a, Quaternion b) {
        var q = Quaternion.Normalize(Quaternion.Inverse(a) * b);
        return 2 * MathF.Atan2(new Vector3(q.X, q.Y, q.Z).Length(), MathF.Abs(q.W)) * (180 / MathF.PI);
    }

    internal void Frame(Sample before, Sample now) {
        var distance = 1000 * Vector3.Distance(before.Position, now.Position);
        var angle = Degrees(before.Turn, now.Turn);
        var contact = 1000 * MathF.Abs(now.Gap - before.Gap);
        var deeper = 1000 * (now.Depth - before.Depth);
        Require(float.IsFinite(distance + angle + contact + deeper), $"{name}, frame {count} has a nonfinite pose");
        Require(before.State == now.State, $"{name}, frame {count} expected state {before.State}, got {now.State}");
        if(count > 0) {
            oldStep = MathF.Max(oldStep, 1000 * Vector3.Distance(previous.Position, before.Position));
            step = MathF.Max(step, 1000 * Vector3.Distance(last.Position, now.Position));
        }
        oldGap = MathF.Max(oldGap, 1000 * MathF.Abs(before.Gap));
        gap = MathF.Max(gap, 1000 * MathF.Abs(now.Gap));
        oldDepth = MathF.Max(oldDepth, 1000 * before.Depth);
        depth = MathF.Max(depth, 1000 * now.Depth);
        var ratio = MathF.Max(MathF.Max(distance / mm, angle / degrees), MathF.Max(contact, deeper) / .5f);
        if(count == 0 || ratio > most) {
            (most, worst) = (ratio, count);
            difference = $"{distance:G4} mm, {angle:G4} degrees, gap change {contact:G4} mm, extra depth {MathF.Max(0, deeper):G4} mm";
        }
        (previous, last) = (before, now);
        count++;
    }

    internal void Check() {
        Require(count > 0, $"{name} has no frames");
        var result = $"{name}, worst frame {worst} of {count} (from zero), {difference}, " +
            $"largest step {oldStep:G4} to {step:G4} mm, peak gap {oldGap:G4} to {gap:G4} mm, peak depth {oldDepth:G4} to {depth:G4} mm";
        Require(most <= 1, result);
        Console.WriteLine($"    {result}");
    }

    private static int Main() {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        var fixtures = typeof(Replay).Assembly.GetTypes().SelectMany(t => t.GetMethods(Headless.Any | BindingFlags.DeclaredOnly))
            .Where(m => m.IsDefined(typeof(FixtureAttribute))).OrderBy(m => m.DeclaringType!.FullName).ThenBy(m => m.Name).ToArray();
        Require(fixtures.Length != 0, "No replay fixtures found");
        var failed = 0;
        foreach(var method in fixtures) {
            var what = $"{method.DeclaringType!.Name}.{method.Name}";
            try {
                method.CreateDelegate<Action>()();
                Console.WriteLine($"ok  {what}");
            } catch(Exception ex) {
                Console.WriteLine($"FAIL {what} {ex}");
                failed++;
            }
        }
        return failed == 0 ? 0 : 1;
    }
}
