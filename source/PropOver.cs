using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>A prop on its way from where it was - in a hand, between the lips - to where it is now. (No game in here: tests/PropOver.)</summary>
internal static class PropOver {
    /// <summary>The place it left, gone along with whoever had it there: from where they stood then to where they stand now.
    /// (Left where it was in the world, a cigarette lit on the walk trailed behind on its way to the lips.)</summary>
    internal static (Vector3 At, Quaternion Turn) Along(Vector3 at, Quaternion turn, (Vector3 At, Quaternion Turn) stood, (Vector3 At, Quaternion Turn) stands) {
        var by = Quaternion.Normalize(stands.Turn * Quaternion.Inverse(stood.Turn));
        return (stands.At + Vector3.Transform(at - stood.At, by), Quaternion.Normalize(by * turn));
    }

    /// <summary>A step on: how far over it is (0..1), and where that has it.</summary>
    internal static (float Over, Vector3 At, Quaternion Turn) Step(float over, Vector3 fromAt, Quaternion fromTurn, Vector3 at, Quaternion turn, float dt) {
        var far = Vector3.Distance(fromAt, at);
        over = MathF.Min(1, over + Math.Clamp(dt, 0, .1f) / Math.Clamp(.16f + .22f * far + .32f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(fromTurn, turn)), 0, 1)), .16f, .7f));
        var t = over * over * (3 - 2 * over);
        return (over, Vector3.Lerp(fromAt, at, t) + Vector3.UnitY * (.10f * MathF.Min(1, far) * MathF.Sin(MathF.PI * t)), Quaternion.Slerp(fromTurn, turn, t));
    }
}
