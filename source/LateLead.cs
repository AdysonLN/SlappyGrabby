using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>What whoever's followed sent a moment ago, in place of what they send now ("Delayed random following": FollowNatural.cs).</summary>
internal sealed class LateLead(Settings config, Carrying carrying) {
    private readonly List<(double Due, LeadInfo Lead)> waiting = new();
    private readonly Random random = new();
    private float lagTo = 0.2f;
    /// <summary>How late that is just now, seconds.</summary>
    internal float Lag { get; private set; } = 0.2f;
    private double lagUntil, due, askedAt;
    private LeadInfo? latest;
    private DateTime seen;
    private nint whose;

    /// <summary>(Following, every frame.) What they sent a moment ago, in place of what they send now.</summary>
    internal LeadInfo Of(nint owner, LeadInfo lead) {
        var now = Environment.TickCount64 / 1000.0;
        // (another one to follow, somewhere else altogether, or not followed just now - hands let go of and taken again:
        // from scratch - from what they send now, nothing left over from last time)
        var again = now - askedAt > 0.3;
        askedAt = now;
        if(again || owner != whose || latest == null || Vector3.Distance(latest.Spot, lead.Spot) > 15f) {
            waiting.Clear();
            whose = owner;
            latest = lead;
            seen = lead.At;
            due = 0;
        }
        if(lead.At != seen) {
            seen = lead.At;
            // how late: about what's set (from three quarters of it to one and a half times), another amount every few seconds
            // (carried: about half a second, whatever's set - each place round the carrier a little later than the last)
            var set = carrying.CarriedBy != 0 ? 0.5f + 0.15f * Math.Clamp(carrying.CarriedSlot, 0, 3) : Math.Clamp(config.DelayedFollowSeconds, 0.05f, 1f);
            if(now > lagUntil) {
                lagTo = set * (0.75f + (float)random.NextDouble() * 0.75f);
                lagUntil = now + 2 + random.NextDouble() * 3;
            }
            lagTo = Math.Clamp(lagTo, set * 0.75f, set * 1.5f);   // (the slider moved: at once)
            Lag += (lagTo - Lag) * 0.2f;
            // (in the order they came, whatever the lateness does)
            due = Math.Max(due, now + Lag);
            waiting.Add((due, lead));
        }
        while(waiting.Count > 0 && waiting[0].Due <= now) {
            latest = waiting[0].Lead;
            waiting.RemoveAt(0);
        }
        return latest;
    }
}
