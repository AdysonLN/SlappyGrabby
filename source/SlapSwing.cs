using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>
/// A slap on someone's butt: the arm drawn back beside the shoulder, the elbow bent and the body turned with it, swung down
/// and round onto the skin - quicker and quicker, the body coming round into it - and carried on across it before the arm goes
/// back. Where the palm is off its spot on the skin, how far the hand's cocked and how far the body's turned, by the time
/// into it. Lengths in arm lengths (shoulder to wrist), all in the slapper's own space. No game in here: checked in
/// tests/ArmReach.
/// </summary>
internal static class SlapSwing {
    public const float WindTime = 0.3f, SwingTime = 0.16f, FollowTime = 0.16f;  // seconds
    public const float HitAt = WindTime + SwingTime, Over = HitAt + FollowTime;
    private const float WoundOut = 0.6f, WoundBack = 0f, WoundUp = 0.1f;        // (wound up: from the shoulder this far out to its side, back, up)
    private const float InSide = 0.5f, InOff = 0.25f, InUp = 0.12f;             // (the way in bends round here: from the spot out to the side, off the skin, up)
    private const float Press = 0.02f, Across = 0.28f, Lift = 0.1f;             // (into the skin at the hit; then on across it, coming off)
    private const float Deg = MathF.PI / 180;
    private const float CockedOpen = 10f * Deg, CockedRoll = 80f * Deg;         // (the hand cocked: the palm open toward its way in, the fingers out to the arm's side)
    private const float TurnBack = 35f * Deg, TurnOn = 25f * Deg;               // (the body: turned back with the arm, then on past the front with the swing...
    private const float TurnTime = SwingTime + FollowTime / 2;                  // ...ahead of the hand: past the front already at the hit, the shoulder behind it)

    /// <summary>Which way along the skin the hand comes from (level, unit length): of the two, the one nearer the slapping
    /// arm - a little out to its side counts as nearest, so the hand comes from outside when they're straight ahead.
    /// <paramref name="keep"/>: chosen once a slap (0: not yet).</summary>
    public static Vector3 Side(Vector3 spot, Vector3 outward, Vector3 up, Vector3 shoulder, Vector3 armSide, float arm, ref int keep) {
        var side = Vector3.Cross(up, outward);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : armSide;
        if(keep == 0) {
            var ready = shoulder + armSide * (0.25f * arm);
            var way = side * (InSide * arm);
            keep = Vector3.DistanceSquared(spot + way, ready) <= Vector3.DistanceSquared(spot - way, ready) ? 1 : -1;
        }
        return side * keep;
    }

    /// <summary>Wound up: the palm off its spot, beside the shoulder. <paramref name="shoulder"/>: from the spot to it;
    /// <paramref name="armSide"/>, <paramref name="ahead"/>: the body's, as it's turned now.</summary>
    public static Vector3 Wound(Vector3 shoulder, Vector3 armSide, Vector3 ahead, Vector3 up) =>
        shoulder + armSide * WoundOut - ahead * WoundBack + up * WoundUp;

    /// <summary>The palm off its spot, and how far the hand's cocked (1 wound up, 0 flat on the skin). <paramref name="going"/>:
    /// the arm's out there already (a reach, the last slap) - from <paramref name="from"/>, not from the animation.</summary>
    public static (Vector3 Off, float Cocked) At(float t, bool going, Vector3 from, Vector3 wound, Vector3 side, Vector3 outward, Vector3 up) {
        if(t < WindTime) {
            if(!going) return (wound, 1);
            var drawn = Ease(t / WindTime);
            return (Vector3.Lerp(from, wound, drawn), drawn);
        }
        if(t < HitAt) {
            var u = (t - WindTime) / SwingTime;
            var p = u * u;
            var bend = side * InSide + outward * InOff + up * InUp;
            return (wound * ((1 - p) * (1 - p)) + bend * (2 * p * (1 - p)) - outward * (Press * p * p), 1 - Ease(p / 0.85f));
        }
        var on = Math.Clamp((t - HitAt) / FollowTime, 0f, 1f);
        var gone = 1 - (1 - on) * (1 - on);
        return (side * (-Across * gone) + outward * (-Press + (Press + Lift) * on * on), 0);
    }

    /// <summary>The body's turn (radians, + toward the slapping arm's side: back with it, then on the other way).
    /// <paramref name="from"/>: how it's turned as the slap begins; <paramref name="weight"/>: how much the arm's still on, going back.</summary>
    public static float Body(float t, float from, float weight) =>
        t < WindTime ? from + (TurnBack - from) * Ease(t / WindTime)
        : t < Over ? TurnBack - (TurnBack + TurnOn) * Ease((t - WindTime) / TurnTime)
        : -TurnOn * weight;

    /// <summary>The turn from the hand flat on the skin (<paramref name="face"/>: the palm's way, <paramref name="fingers"/>:
    /// the fingers') to cocked: the fingers round toward the arm's side - by way of down, never over the top - and the palm
    /// open toward <paramref name="side"/>.</summary>
    public static Quaternion Cocked(Vector3 face, Vector3 fingers, Vector3 up, Vector3 side, Vector3 armSide) {
        var roll = 0f;
        var wide = armSide - face * Vector3.Dot(armSide, face);
        if(wide.LengthSquared() > 1e-4f) {
            float Round(Vector3 a, Vector3 b) => MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), face), Vector3.Dot(a, b));
            roll = Round(fingers, wide);
            if(MathF.Abs(roll) > 120 * Deg) roll = MathF.CopySign(roll, Round(-up, wide));
            roll = Math.Clamp(roll, -CockedRoll, CockedRoll);
        }
        var axis = Vector3.Cross(side, face);
        axis = axis.LengthSquared() > 1e-6f ? Vector3.Normalize(axis) : up;
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, CockedOpen) * Quaternion.CreateFromAxisAngle(face, roll));
    }

    private static float Ease(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3 - 2 * x); }
}
