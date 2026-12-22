using System;
using System.Numerics;

namespace GrabbySlappy;

// How the body turns to a phone's lens: the hips, the back, the neck and the head each some of the way, so none has it all
// to do - and the face square to the lens from where the eyes really are, not the eyes rolled up to it from under the
// brows. The chest's own frame: X left, Y up, Z ahead.
internal static class PhoneHeadSolver {
    private const float Degree = MathF.PI / 180;
    internal const float HipsMost = 45 * Degree, BackMost = 55 * Degree;

    private static float Ease(float a, float b, float x) { var t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>All of it as far as it's easy, then less and less, up to the most.</summary>
    private static float Soft(float x, float easy, float most) {
        var a = MathF.Abs(x);
        return a <= easy ? x : MathF.Sign(x) * (easy + (most - easy) * (1 - MathF.Exp(-(a - easy) / (most - easy))));
    }

    /// <summary>For a lens this far round from the way the body faces: how far the hips turn (standing free), and the back
    /// on top of that.</summary>
    internal static (float Hips, float Back) Body(float round, bool hipsFree) {
        var past = MathF.Max(MathF.Abs(round) - 25 * Degree, 0) * .7f;
        var hips = hipsFree ? MathF.Min(past * .42f, HipsMost) : 0;
        return (MathF.Sign(round) * hips, MathF.Sign(round) * MathF.Min(past - hips, BackMost));
    }

    /// <summary>The way round (Yaw) and up (Pitch) the face has to be turned off the chest, for the lens to be straight
    /// ahead of the eyes. <paramref name="lens"/>: from the head's joint; <paramref name="eyes"/>: from it too, at rest.
    /// Sure: 0 with the lens straight above, below or behind - which side it's on says nothing there.</summary>
    internal static (float Yaw, float Pitch, float Sure) Facing(Vector3 lens, Vector3 eyes) {
        float yaw = 0, pitch = 0;
        var to = lens;
        for(var i = 0; i < 4; i++) {
            to = lens - Vector3.Transform(eyes, Turn(yaw, pitch));
            yaw = MathF.Atan2(to.X, to.Z);
            pitch = MathF.Atan2(to.Y, MathF.Sqrt(to.X * to.X + to.Z * to.Z));
        }
        var far = MathF.Max(to.Length(), 1e-4f);
        var flat = MathF.Sqrt(to.X * to.X + to.Z * to.Z) / far;
        return (yaw, pitch, Ease(.12f, .45f, flat) * Ease(0, .3f, (MathF.Abs(to.X) + MathF.Max(to.Z, 0)) / far));
    }

    /// <summary>The face turned this far round and up, as a turn off the chest's frame.</summary>
    internal static Quaternion Turn(float yaw, float pitch) => Quaternion.CreateFromYawPitchRoll(yaw, -pitch, 0);

    /// <summary>What the head makes of that: nearly all of it, up to what a neck does; the eyes have the rest. Further back
    /// than down: eyes turned up go under their lids, so the head does the looking up.</summary>
    internal static (float Yaw, float Pitch) Head(float yaw, float pitch) => (Soft(yaw, 52 * Degree, 74 * Degree),
        pitch > 0 ? Soft(pitch, 52 * Degree, 72 * Degree) : Soft(pitch, 34 * Degree, 52 * Degree));

    /// <summary>What the eyes do of the rest - <paramref name="to"/>: the way to look, off where the face is turned (X left,
    /// Y up, Z ahead). Nearly all of it, up to the most they turn: far round to a side, less down, and
    /// only a little up - the iris stays out from under the lid.</summary>
    internal static Quaternion Eyes(Vector3 to, float most) {
        var flat = MathF.Sqrt(to.X * to.X + to.Z * to.Z);
        // (straight above or below, which side it's on says nothing)
        var yaw = MathF.Atan2(to.X, to.Z) * Ease(.12f, .45f, flat / MathF.Max(to.Length(), 1e-4f));
        var high = MathF.Min(most, to.Y > 0 ? EyesUpMost : EyesDownMost);
        return Turn(Soft(yaw, most * .85f, most), Soft(MathF.Atan2(to.Y, flat), high * .6f, high));
    }
    private const float EyesUpMost = 16 * Degree, EyesDownMost = 32 * Degree;

    /// <summary>The neck's part of it - with a little lean to the side it turns to, as a neck does.</summary>
    internal static Quaternion Neck(float yaw, float pitch) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.Sin(yaw) * 6 * Degree) * Turn(yaw * .45f, pitch * .42f);
}
