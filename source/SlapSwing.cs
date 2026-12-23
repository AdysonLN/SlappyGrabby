using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>
/// A slap on someone's butt: the hand wound up out to its side, the elbow bent, swung in on an arc - quicker and quicker,
/// the palm coming round onto the skin - and carried on across it before the arm goes back. Where the palm is off its spot
/// on the skin and how far it's turned, by the time into it. Lengths in arm lengths (shoulder to wrist), all in the
/// slapper's own space. No game in here: checked in tests/ArmReach.
/// </summary>
internal static class SlapSwing {
    public const float WindTime = 0.2f, SwingTime = 0.09f, FollowTime = 0.1f;   // seconds
    public const float HitAt = WindTime + SwingTime, Over = HitAt + FollowTime;
    private const float WoundOut = 0.5f, WoundBack = 0.45f, WoundUp = 0.22f;    // (wound up: this far out to the side, off the skin, up...
    private const float WoundNear = 0.55f, WoundFar = 0.8f;                     // ...and this far from the shoulder, so the elbow's bent)
    private const float WoundTurn = 50f * MathF.PI / 180;                       // (...the palm turned this far toward where it's going)
    private const float Bow = 0.3f;                                             // (how far the way in bows off the skin: sideways first, then in)
    private const float Press = 0.02f, Across = 0.16f, Lift = 0.05f;            // (into the skin at the hit; then on across it, coming off)

    /// <summary>Which way along the skin the hand winds up (level, unit length): of the two, the one nearer the slapping
    /// arm - a little out to its side counts as nearest, so the hand comes from outside when they're straight ahead.
    /// <paramref name="keep"/>: chosen once a slap (0: not yet).</summary>
    public static Vector3 Side(Vector3 spot, Vector3 outward, Vector3 up, Vector3 shoulder, Vector3 armSide, float arm, ref int keep) {
        var side = Vector3.Cross(up, outward);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : armSide;
        if(keep == 0) {
            var ready = shoulder + armSide * (0.25f * arm);
            var way = side * (WoundOut * arm);
            keep = Vector3.DistanceSquared(spot + way, ready) <= Vector3.DistanceSquared(spot - way, ready) ? 1 : -1;
        }
        return side * keep;
    }

    /// <summary>Wound up: the palm off its spot. <paramref name="shoulder"/>: from the spot to it.</summary>
    public static Vector3 Wound(Vector3 side, Vector3 outward, Vector3 up, Vector3 shoulder) {
        var from = side * WoundOut + outward * WoundBack + up * WoundUp - shoulder;
        var far = from.Length();
        return far > 1e-4f ? shoulder + from * (Math.Clamp(far, WoundNear, WoundFar) / far) : side * WoundOut;
    }

    /// <summary>The palm off its spot, and turned toward the swing (radians, 0 at the hit). <paramref name="going"/>: the
    /// arm's out there already (a reach, the last slap) - from <paramref name="from"/>, not from the animation.</summary>
    public static (Vector3 Off, float Turn) At(float t, bool going, Vector3 from, Vector3 wound, Vector3 side, Vector3 outward) {
        if(t < WindTime) {
            if(!going) return (wound, WoundTurn);
            var drawn = Ease(t / WindTime);
            return (Vector3.Lerp(from, wound, drawn), WoundTurn * drawn);
        }
        if(t < HitAt) {
            var u = (t - WindTime) / SwingTime;
            var p = u * u;
            return (wound * (1 - p) + outward * (Bow * p * (1 - p) - Press * p), WoundTurn * (1 - p));
        }
        var on = Math.Clamp((t - HitAt) / FollowTime, 0f, 1f);
        var gone = 1 - (1 - on) * (1 - on);
        return (side * (-Across * gone) + outward * (-Press + (Press + Lift) * on * on), 0);
    }

    private static float Ease(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3 - 2 * x); }
}
