using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// Toys (Toys.cs): what the toy should be doing right now. A steady level (how deep it is, set every frame) and short
// pulses on top (a plap, a slap: held a moment, then fading out - they end by themselves); the toy gets the strongest of
// them, never more than the max intensity. Nothing of the game's in here - no Dalamud, no ImGui - so it can be tried
// out on its own. Times are seconds on whatever clock the caller keeps.
internal sealed class ToyMixer {
    public const double StaleSeconds = 0.5;   // (the game quiet this long - a freeze, a loading screen, a missed stop: 0)
    private const int MostPulses = 16;

    private readonly List<(float Level, double From, double Hold, double Until)> pulses = new();
    private float steady;
    private double heardAt = double.NegativeInfinity;

    /// <summary>The most the toy is ever driven at (0 to 1) - every level is scaled by it.</summary>
    public float Max = 1f;

    /// <summary>The steady level (0 to 1) - the game sets it every frame, 0 included: that's how the link knows it's alive.</summary>
    public void SetSteady(float level, double now) {
        steady = Clamp01(level);
        heardAt = now;
    }

    /// <summary>A short pulse: at this level for a moment (hold), then fading to 0 by the end.</summary>
    public void Pulse(float level, double seconds, double now, double hold = 0.1) {
        level = Clamp01(level);
        heardAt = now;
        if(level <= 0f || seconds <= 0) return;
        pulses.RemoveAll(p => now >= p.Until);
        if(pulses.Count >= MostPulses) pulses.RemoveAt(0);
        pulses.Add((level, now, Math.Min(hold, seconds), now + seconds));
    }

    /// <summary>Everything off at once: no steady level, no pulses.</summary>
    public void Clear() { steady = 0f; pulses.Clear(); }

    /// <summary>The level to drive the toy at now (0 to Max) - 0 if the game hasn't been heard from for a while.</summary>
    public float Level(double now) {
        if(now - heardAt > StaleSeconds) { Clear(); return 0f; }
        var most = steady;
        for(var i = pulses.Count - 1; i >= 0; i--) {
            var (level, from, hold, until) = pulses[i];
            if(now >= until) { pulses.RemoveAt(i); continue; }
            var t = now - from;
            var at = t <= hold ? level : level * (float)(1 - (t - hold) / (until - from - hold));
            most = MathF.Max(most, at);
        }
        return Clamp01(most) * Clamp01(Max);
    }

    internal static float Clamp01(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
}

/// <summary>Whether a level is worth sending: a change of at least a step (or down to 0), and not sooner than the gap
/// after the last one - the toy gets the latest, never a backlog.</summary>
internal sealed class ToyGate {
    public const float Step = 0.02f;
    public const double Gap = 0.066;

    public float Sent { get; private set; }
    private double sentAt = double.NegativeInfinity;

    /// <summary>True: send this level now - then Done (it went through) or Failed (it didn't: tried again after the gap).
    /// Forced: whatever it is, as soon as the gap allows.</summary>
    public bool ShouldSend(float level, double now, bool force = false) {
        if(now - sentAt < Gap) return false;
        return force || MathF.Abs(level - Sent) >= Step || (level <= 0f && Sent > 0f);
    }

    public void Done(float level, double now) { Sent = level; sentAt = now; }

    /// <summary>It didn't go through: what the toy's at is still what was last sent - only the gap starts again.</summary>
    public void Failed(double now) => sentAt = now;

    /// <summary>The toy's known to be at 0 (stopped, or just connected).</summary>
    public void Reset() { Sent = 0f; sentAt = double.NegativeInfinity; }
}
