using System;
using System.Diagnostics;

namespace GrabbySlappy;

// The time everybody goes by, and chance. Used by name alone (Globals.cs).
internal static class FrameTime {
    internal static readonly Stopwatch clock = Stopwatch.StartNew();
    internal static readonly Random random = new();
    internal static float lastDt, lastDtReal;
    internal static double lastStep;
}
