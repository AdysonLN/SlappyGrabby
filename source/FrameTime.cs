using System;
using System.Diagnostics;

namespace GrabbySlappy;

// The time everybody goes by, and chance. Used by name alone (Globals.cs).
internal static class FrameTime {
    internal static readonly Stopwatch clock = Stopwatch.StartNew();
    internal static readonly Random random = new();
    private static double lastStep;

    /// <summary>How long the last frame took (seconds): 0.05 at most, for what moves by it - and as long as it really was, a second at most.</summary>
    internal static float lastDt { get; private set; }
    internal static float lastDtReal { get; private set; }

    /// <summary>(Bone update, once) The next frame begins.</summary>
    internal static void Next() {
        var now = clock.Elapsed.TotalSeconds;
        lastDt = (float)Math.Clamp(now - lastStep, 0, 0.05);
        lastDtReal = (float)Math.Clamp(now - lastStep, 0, 1);
        lastStep = now;
    }
}
