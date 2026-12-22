using System;

namespace GrabbySlappy.Tests;

// A stroker's strokes (ToyStroke, source/ToyMixer.cs) on made-up motions, 60 frames a second. No game needed.
internal static class Program {
    private const double Frame = 1 / 60.0;
    private static int failed;

    private static void Check(string what, bool ok, string saw) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {saw}");
        if(!ok) failed++;
    }

    /// <summary>The least and most it goes to between two times, and the biggest step from frame to frame.</summary>
    private static (float Low, float High, float Step) Run(ToyStroke stroke, Func<double, double> metres, double from, double to, double countFrom) {
        float low = 1f, high = 0f, step = 0f, last = float.NaN;
        for(var t = from; t < to; t += Frame) {
            var at = stroke.Follow((float)metres(t), t);
            if(t >= countFrom) {
                low = MathF.Min(low, at);
                high = MathF.Max(high, at);
                if(!float.IsNaN(last)) step = MathF.Max(step, MathF.Abs(at - last));
            }
            last = at;
        }
        return (low, high, step);
    }

    private static Func<double, double> Wave(double middle, double range, double perMinute) => t => middle + range / 2 * Math.Sin(t * perMinute / 60 * 2 * Math.PI);

    private static int Main() {
        // (the one reported: an animation moving 3 cm of the shaft)
        foreach(var (cm, rate) in new[] { (3.0, 60.0), (3.0, 120.0), (12.0, 60.0), (3.0, 10.0) }) {
            var (low, high, _) = Run(new ToyStroke(0), Wave(0.09, cm / 100, rate), 0, 30, 10);
            Check($"{cm:0} cm at {rate:0} a minute goes the whole length", low < 0.03f && high > 0.97f, $"{low:0.00} to {high:0.00}");
        }
        {
            var (low, high, _) = Run(new ToyStroke(0), Wave(0.09, 0.002, 180), 0, 20, 10);
            Check("a 2 mm tremble stays one", high - low < 0.15f, $"{low:0.00} to {high:0.00}");
        }
        {
            var (low, _, _) = Run(new ToyStroke(0), _ => 0.09, 0, 20, 10);
            Check("kept still, in: deep", low > 0.99f, $"{low:0.00}");
        }
        {
            var stroke = new ToyStroke(0);
            var (_, high, _) = Run(stroke, _ => 0, 0, 5, 0);
            Check("never in: out, and not going", high == 0f && !stroke.In, $"{high:0.00}, in {stroke.In}");
        }
        {
            var stroke = new ToyStroke(0);
            Run(stroke, Wave(0.09, 0.12, 60), 0, 15, 0);
            var (low, high, _) = Run(stroke, Wave(0.09, 0.03, 60), 15, 30, 21);
            Check("from long strokes to short ones: the whole length again", low < 0.03f && high > 0.97f, $"{low:0.00} to {high:0.00}");
        }
        {
            // (the first strokes: no quicker than the ones once it's going)
            var going = Run(new ToyStroke(0), Wave(0.09, 0.03, 60), 0, 20, 10).Step;
            var first = Run(new ToyStroke(0), Wave(0.09, 0.03, 60), 0, 5, 0).Step;
            Check("the start: no jump", first <= going * 1.6f, $"{first:0.000} a frame, {going:0.000} once going");
        }
        {
            var bad = new ToyStroke(0);
            Check("not a number: out", bad.Follow(float.NaN, 0) == 0f && float.IsFinite(bad.Follow(0.05f, 0.1)), "0");
        }
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed;
    }
}
