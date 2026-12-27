using System;

namespace GrabbySlappy;

/// <summary>Runs one part of a frame, timed - and says in the log what held a frame up, and whether the bone update runs once in each.</summary>
internal sealed class FrameWatch(Perf perf, WarmUp warmUp) {
    // (debug) the bone update should run once a game frame: twice (or none) and the hands, eased per run, could shake
    private int renderFrameAtTick, oddTicks, oddTwice, oddNone;
    private DateTime oddSaidAt;
    internal void CheckBoneUpdatesPerFrame() {
        var runs = renderFrame - renderFrameAtTick;
        renderFrameAtTick = renderFrame;
        if(!LoggingOn) return;
        if(runs > 1) { oddTicks++; oddTwice++; } else if(runs == 0) { oddTicks++; oddNone++; }
        if(oddTicks > 0 && (DateTime.UtcNow - oddSaidAt).TotalSeconds > 10) {
            oddSaidAt = DateTime.UtcNow;
            Log.Warning($"[frames] bone update not once a frame in the last 10 s: {oddTwice} frames twice or more, {oddNone} frames none");
            oddTicks = oddTwice = oddNone = 0;
        }
    }

    internal void RunStep(string name, Action step) {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        try { using(perf.Time(name)) step(); }
        finally { SlowStep(name, start); }
    }

    /// <summary>One that draws: it threw, and what it had open and pushed is shut and taken back, or the rest of the UI is drawn into it.</summary>
    internal void RunUiStep(string name, Action step) {
        var open = UiTidy.Now();
        try { RunStep(name, step); }
        catch(Exception) {
            try { UiTidy.Back(open); } catch(Exception) { }
            throw;
        }
    }

    /// <summary>Debug logging on: a part of the frame that held the game up (a hitch) named in the log.</summary>
    private void SlowStep(string name, long start) {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if(ms > slowest.Ms) slowest = (name, ms);
        if(ms >= SlowStepMs) Log.Warning($"[hitch] '{new OurText(name)}' took {ms:0} ms");
    }
    private const double SlowStepMs = 40;

    // (a freeze, with the logging on: how long, and what of it was code compiled, memory cleaned)
    private const double FreezeMs = 100;   // (as Dalamud counts one)
    private (string Name, double Ms) slowest;
    private static (long At, TimeSpan Jit, TimeSpan Pause) FreezeWatch() =>
        (System.Diagnostics.Stopwatch.GetTimestamp(), System.Runtime.JitInfo.GetCompilationTime(currentThread: true), GC.GetTotalPauseDuration());

    /// <summary>Our parts begin: the slowest of them is looked for from here.</summary>
    internal (long At, TimeSpan Jit, TimeSpan Pause) Begin() {
        slowest = default;
        return FreezeWatch();
    }

    internal void SayFreeze(string what, (long At, TimeSpan Jit, TimeSpan Pause) from) {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(from.At).TotalMilliseconds;
        if(ms < FreezeMs) return;
        var now = FreezeWatch();
        Log.Warning($"[freeze] {new OurText(what)} took {ms:0} ms: compiling {(now.Jit - from.Jit).TotalMilliseconds:0}, garbage {(now.Pause - from.Pause).TotalMilliseconds:0}{(slowest.Name != null ? $"; most of it '{new OurText(slowest.Name)}' {slowest.Ms:0}" : "")} (code ready: {new OurText(warmUp.Note)})");
    }
}
