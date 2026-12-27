using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace GrabbySlappy.Tests;

// Each replay lives in its own file. Start afresh at each rate and compare the same frames, including the turns back.
internal abstract class Replay {
    protected abstract string Play(int fps);

    private static int Main() {
        Headless.Load(Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll"));
        return Run();
    }

    // Dalamud's libraries are found only after Load.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run() {
        Figure.Answers();
        var cases = typeof(Replay).Assembly.GetTypes().Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Replay))).OrderBy(t => t.Name).ToArray();
        if(cases.Length == 0) throw new InvalidOperationException("No replays found");
        var failed = 0;
        foreach(var type in cases)
            foreach(var fps in new[] { 30, 60, 144 }) {
                var name = $"{type.Name} at {fps} fps";
                try {
                    var replay = (Replay)Activator.CreateInstance(type)!;
                    Console.WriteLine($"ok   {name}, {replay.Play(fps)}");
                } catch(Exception ex) {
                    failed++;
                    Console.WriteLine($"FAIL {name}, {ex}");
                }
            }
        return failed;
    }

    // Position and signed gap in metres, a negative gap means penetration.
    protected readonly record struct Sample(int Frame, Vector3 At, Vector3 Facing, float Gap);

    protected static string Compare(ReadOnlySpan<Sample> before, ReadOnlySpan<Sample> after, float mm, float degrees, float contactMm) {
        if(before.Length != after.Length || before.Length < 2) throw new InvalidDataException($"Frame counts {before.Length} and {after.Length}");
        (float Value, int Frame) distance = default, angle = default, gap = default, deeper = default, step = default, extra = default;
        static void Keep(ref (float Value, int Frame) peak, float value, int frame) {
            if(!float.IsFinite(value)) throw new InvalidDataException($"Non-finite measurement at frame {frame}");
            if(value > peak.Value) peak = (value, frame);
        }
        for(var i = 0; i < before.Length; i++) {
            var a = before[i];
            var b = after[i];
            if(a.Frame != b.Frame || i > 0 && a.Frame != before[i - 1].Frame + 1)
                throw new InvalidDataException($"Frames out of step at {i}, got {a.Frame} and {b.Frame}");
            var x = Vector3.Normalize(a.Facing);
            var y = Vector3.Normalize(b.Facing);
            Keep(ref distance, Vector3.Distance(a.At, b.At) * 1000, a.Frame);
            Keep(ref angle, MathF.Atan2(Vector3.Cross(x, y).Length(), Vector3.Dot(x, y)) * 180 / MathF.PI, a.Frame);
            Keep(ref gap, MathF.Abs(b.Gap - a.Gap) * 1000, a.Frame);
            Keep(ref deeper, (MathF.Max(0, -b.Gap) - MathF.Max(0, -a.Gap)) * 1000, a.Frame);
            if(i == 0) continue;
            var moved = Vector3.Distance(b.At, after[i - 1].At);
            Keep(ref step, moved * 1000, a.Frame);
            Keep(ref extra, (moved - Vector3.Distance(a.At, before[i - 1].At)) * 1000, a.Frame);
        }
        var report = $"{before.Length} frames, worst (mm or degrees, frame) position {distance}, angle {angle}, step {step}, extra step {extra}, gap {gap}, extra penetration {deeper}";
        if(distance.Value > mm || angle.Value > degrees || extra.Value > mm || gap.Value > contactMm || deeper.Value > contactMm)
            throw new InvalidDataException(report);
        return report;
    }
}
