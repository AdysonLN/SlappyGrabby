using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace GrabbySlappy;

/// <summary>Parts of a frame, run one after another, each on its own: one that throws costs itself this frame, the ones after it run.
/// It's tried again the next frame. Where the list rests its steps (the bone update's), one that keeps failing is left out for a while,
/// longer each time, but never for good.
/// A list is run by one thread only; what's resting may be asked from another. No game in here: tests/FrameSteps.</summary>
internal sealed class FrameSteps {
    internal const int FailsTillRest = 10;                         // (in a row)
    internal const long FirstRest = 2000, LongestRest = 60000;     // (ms: each rest twice the one before)
    internal const long GoodAgainAfter = 60000;                    // (ms run without failing: the next rest is the first again)
    internal const long SaidEvery = 5000;                          // (ms: the same error, one line)
    private const int MostErrors = 32;                             // (different ones at once: past it they're left unsaid)

    /// <summary>One part: what it does, and what to clean up when that threw. The name goes into the crash note: at most 47 bytes, never a character's.</summary>
    internal sealed class Step(string name, Action run, Action? failed = null) {
        internal readonly string Name = name;
        internal readonly Action Run = run;
        internal readonly Action? Failed = failed;
        internal int InARow;                                       // (failures)
        internal long RestTill, Rest, GoodSince = -1;
        internal long FailTill;                                    // (made to fail: a test)
        internal bool Begun;                                       // (it ran once, or tried to)
    }

    /// <summary>Set: the first runs of these are spread over frames. Null: they all run in the first.</summary>
    internal FirstRuns? Firsts { private get; set; }

    private readonly CrashNote.Phase phase;
    private readonly bool rests;
    private readonly Action clear;
    private readonly Action<string, Action> timed;
    private readonly Action<string, Exception> say;
    private readonly Func<long> clock;
    private readonly Step[] steps;
    private readonly Dictionary<(string, Type, MethodBase?), long> said = new();
    private volatile string[] resting = Array.Empty<string>();

    /// <param name="clear">What a step may have left set on this thread: put back before the first one and after one that failed.</param>
    /// <param name="timed">Runs a step, timing it.</param>
    internal FrameSteps(CrashNote.Phase phase, bool rests, Action clear, Action<string, Action> timed, Action<string, Exception> say, Func<long>? clock, params Step[] steps) =>
        (this.phase, this.rests, this.clear, this.timed, this.say, this.clock, this.steps) = (phase, rests, clear, timed, say, clock ?? (() => Environment.TickCount64), steps);

    internal IEnumerable<string> Names => steps.Select(s => s.Name);

    /// <summary>The steps left out for now (any thread).</summary>
    internal string[] Resting => resting;
    internal bool Rests(string name) => Array.IndexOf(resting, name) >= 0;

    /// <summary>All of them, in order (but what's still waiting for its first run). Throws nothing.</summary>
    internal void Run() {
        Guarded(clear);
        foreach(var step in steps) {
            var now = clock();
            if(now < step.RestTill) continue;
            var firsts = step.Begun ? null : Firsts;
            if(firsts?.Room() == false) return;   // (what comes after it hasn't run yet either)
            step.Begun = true;
            var from = firsts?.Now ?? 0;
            try {
                CrashNote.Now?.Step(phase, step.Name);
                if(now < step.FailTill) throw new InvalidOperationException("made to fail (/slappy step fail)");
                timed(step.Name, step.Run);
                if(step.InARow > 0 || step.Rest > 0) Went(step, now);
            } catch(Exception ex) { Failed(step, ex, now); }
            firsts?.Ran(step.Name, from);
        }
    }

    private void Went(Step step, long now) {
        step.InARow = 0;
        if(step.RestTill > 0) { step.RestTill = 0; Tell(); }
        if(step.GoodSince < 0) step.GoodSince = now;
        else if(now - step.GoodSince >= GoodAgainAfter) step.Rest = 0;
    }

    private void Failed(Step step, Exception ex, long now) {
        Guarded(clear);   // (first: its clean-up runs as yourself, with your settings)
        if(step.Failed != null) { Guarded(step.Failed); Guarded(clear); }
        step.InARow++;
        step.GoodSince = -1;
        // (once it has rested, one more failure is enough for the next)
        var rest = rests && step.InARow >= FailsTillRest;
        if(rest) {
            step.Rest = step.Rest == 0 ? FirstRest : Math.Min(step.Rest * 2, LongestRest);
            step.RestTill = now + step.Rest;
            Tell();
        }
        Say(rest ? $"{step.Name} failed {step.InARow} times in a row, left out for {step.Rest / 1000} s" : $"{step.Name} failed", step.Name, ex);
    }

    /// <summary>An error into the log, the same one (what failed, its kind, where it was thrown) once every few seconds.</summary>
    internal void Say(string line, string what, Exception ex) => Guarded(() => {
        var now = clock();
        var error = (what, ex.GetType(), ex.TargetSite);
        if(said.TryGetValue(error, out var at) && now - at < SaidEvery) return;
        foreach(var (old, when) in said) if(now - when >= SaidEvery) said.Remove(old);
        if(said.Count >= MostErrors) return;
        said[error] = now;
        say(line, ex);
    });

    private void Tell() => resting = steps.Where(s => s.RestTill > 0).Select(s => s.Name).ToArray();

    /// <summary>(A test) that step throws in place of running for so long. False: there's none of that name.</summary>
    internal bool Fail(string name, long ms) {
        if(Array.Find(steps, s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } step) return false;
        step.FailTill = clock() + ms;
        return true;
    }

    private static void Guarded(Action run) { try { run(); } catch(Exception) { } }
}

/// <summary>The first run of each of a frame's parts, spread over frames: what one sets up, reads and loads then would all land in one frame, and hold
/// the game up. Shared by lists run one after another: once a frame's first runs have had their time, what hasn't run yet waits for the next frame -
/// in order, so nothing has its first run before what comes ahead of it. One a frame at least.</summary>
internal sealed class FirstRuns(Func<double>? clock = null) {
    internal const double Most = 8;   // (ms a frame. The one that goes past it still ends)

    private readonly Func<double> clock = clock ?? (() => System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
    private double spent, longest;
    private int ranNow, ran, frames;
    private bool waits;
    private (string Name, double Ms) slowest;

    internal double Now => clock();

    /// <summary>A frame starts. Once all of them had their first run: how that went, for the log.</summary>
    internal string? Frame() {
        string? told = null;
        if(ranNow > 0) {
            ran += ranNow;
            frames++;
            longest = Math.Max(longest, spent);
            if(!waits) {
                told = FormattableString.Invariant($"{ran} parts of the frame run for the first time, over {frames} frames: {longest:0} ms at most in one, '{slowest.Name}' the slowest with {slowest.Ms:0}");
                (ran, frames, longest, slowest) = (0, 0, 0, default);
            }
        }
        (spent, ranNow, waits) = (0, 0, false);
        return told;
    }

    /// <summary>Another may have its first run in this frame.</summary>
    internal bool Room() {
        if(spent < Most) return true;
        waits = true;
        return false;
    }

    internal void Ran(string name, double from) {
        var ms = clock() - from;
        spent += ms;
        ranNow++;
        if(ms >= slowest.Ms) slowest = (name, ms);
    }
}
