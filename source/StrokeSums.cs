using System;

namespace GrabbySlappy;

/// <summary>Where a stroking hand is on a shaft: one, two on the same one, and two timed together.</summary>
internal static class StrokeSums {
    /// <summary>The right hand's place in its stroke, eased to the left one's (not jumped).</summary>
    internal static double Follow(double phase, double lead, bool against, float dt) {
        var off = lead + (against ? Math.PI : 0) - phase;
        off -= Math.Round(off / (Math.PI * 2)) * Math.PI * 2;
        return phase + off * Math.Min(1.0, dt * 6);
    }

    /// <summary>Against each other on one shaft: the left one above, the right one below, meeting and drawing apart - each in half of
    /// what's left, so they never cross. The right one's phase is half a stroke off: turned back here.</summary>
    internal static float AgainstGrip(double phase, float lowest, float handWidth, float amount, int side) {
        const float top = 1.08f;
        var travel = MathF.Max(0f, MathF.Min(Math.Clamp(amount, 0.1f, 1f) * 0.98f, top - lowest - handWidth)) * 0.5f;
        var at = 0.5f - 0.5f * MathF.Cos((float)phase);
        if(side == 0) return top - travel * (1f - at);
        return MathF.Max(lowest, top - travel - handWidth - travel * (1f - at));
    }

    /// <summary>Where along the shaft a stroke is (0 base .. 1 last joint): the top just under the tip, the bottom as
    /// far down as the amount set takes it.</summary>
    private static float HandStrokeGrip(double phase, float lowest, float amountSet) {
        const float top = 1.08f;   // (past the last joint: over the tip)
        var amount = Math.Clamp(amountSet, 0.1f, 1f);
        var bottom = MathF.Max(lowest, top - amount * 0.98f);
        return bottom + (top - bottom) * (0.5f - 0.5f * MathF.Cos((float)phase));
    }

    /// <summary>Where along the shaft a stroking hand is, that far into its stroke - the same sum on every screen.</summary>
    internal static float GripAt(HandHold hold, double phase, float amount, bool two, int side) {
        // (never down against the body: the hand's middle half a hand and a bit from the base)
        var lowest = Math.Clamp(0.065f / MathF.Max(hold.Grip.ShaftLength, 0.05f), HandPoser.GripMin + 0.03f, 0.6f);
        // (both hands on the one shaft: the left one's strokes stop a hand's width short of the bottom, the right's a
        // hand's width short of the top - each its own speed and length, never on top of each other)
        var handWidth = Math.Clamp(0.09f / MathF.Max(hold.Grip.ShaftLength, 0.05f), 0.12f, 0.45f);
        if(two && hold.Grip.StrokeAgainst) return AgainstGrip(phase, lowest, handWidth, amount, side);
        if(two && side == 1) return MathF.Max(lowest, HandStrokeGrip(phase, lowest + handWidth, amount) - handWidth);
        return HandStrokeGrip(phase, two ? MathF.Min(lowest + handWidth, 0.9f) : lowest, amount);
    }
}
