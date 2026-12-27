using System;
using System.Numerics;

namespace GrabbySlappy.Tests;

// The sums as they stood in the plugin before APE did them: what today's are held against. Not to be mended.

/// <summary>A slap's joints (source/SlapSwing.cs).</summary>
internal sealed class SlapBefore(SlapBefore.Kind kind) {
    public readonly record struct Kind(float Speed, float Takes, float Strike, float Turn, float Stays, float Kick, float Back, float Round);
    public readonly record struct Arm(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Fingers, Vector3 Palm, Vector3 PalmAt);
    private const float SlapElbow = .42f, SlapWrist = .13f, D = MathF.PI / 180;
    public const float ArmLength = .4604f;
    public float Elapsed, After;
    private bool known;
    private float upper, elbow, wrist, way, free, room, round;

    public static Vector3 SafeNormal(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;
    private static float SmoothStep(float x) => x * x * (3 - 2 * x);

    public void Learn(in Arm hit, Vector3 out_) {
        if(known) return;
        known = true;
        var v = kind.Speed;
        var o = SafeNormal(out_, -Vector3.UnitZ);
        var r = hit.PalmAt - hit.Shoulder;
        var lever = Vector3.Cross(r, o).Length();
        Vector3 u = SafeNormal(hit.Elbow - hit.Shoulder, -Vector3.UnitY), w = SafeNormal(hit.Wrist - hit.Elbow, Vector3.UnitZ);
        var hinge = Hinge(u, w, o);
        var opens = Vector3.Dot(Vector3.Cross(hinge, hit.PalmAt - hit.Elbow), o);
        room = MathF.Acos(Math.Clamp(Vector3.Dot(u, w), -1, 1));
        var share = SlapElbow * Math.Clamp((MathF.Abs(opens) - .05f) / .10f, 0, 1);
        if(opens < 0) share *= Math.Clamp((room - 30 * D) / (40 * D), 0, 1);
        var along = MathF.Max(.04f, Vector3.Dot(hit.PalmAt - hit.Wrist, hit.Fingers));
        way = Vector3.Dot(Vector3.Cross(Vector3.Cross(hit.Fingers, hit.Palm), hit.Fingers), o) < 0 ? -1 : 1;
        upper = MathF.Min((1 - share - SlapWrist) * v / MathF.Max(lever, .12f), 16);
        elbow = MathF.Abs(opens) > .05f ? Math.Clamp(share * v / opens, -22, 22) : 0;
        wrist = way * SlapWrist * v / along;
        free = MathF.Max(.02f, 62 * D - MathF.Max(0, MathF.Asin(Math.Clamp(Vector3.Dot(w, hit.Palm), -1, 1))));
        var side = Vector3.Cross(o, r);
        var much = side.Length();
        round = kind.Round * D * Math.Clamp(side.X / MathF.Max(much, .05f), -1, 1) * Math.Clamp(much / .2f, 0, 1);
    }

    public (float Wrist, float Elbow, float Upper, float Round, float Body) Before() {
        var t = MathF.Max(0, kind.Takes - Elapsed);
        var s = MathF.Min(t / kind.Strike, 1);
        var up = upper * kind.Strike * (s - .325f * s * s - .1167f * s * s * s);
        var bend = elbow * kind.Strike * (1 - MathF.Pow(1 - s, 5)) / 5;
        if(bend < 0) bend = -MathF.Min(-bend, MathF.Max(0, room - 8 * D));
        var back = wrist * t * MathF.Exp(-(t / .064f) * (t / .064f));
        back = way * free * MathF.Tanh(MathF.Abs(back) / free);
        return (back, bend, up, round * 1.25f * (1 - MathF.Exp(-(t / .08f) * (t / .08f))), kind.Turn * D * SmoothStep(Math.Clamp(t / .20f, 0, 1)));
    }

    public (float Wrist, float Off) Since() {
        var z = MathF.Max(0, After - kind.Stays * .5f);
        var kick = kind.Kick * D * (z / .035f) * MathF.Exp(1 - z / .035f);
        return (way * free * MathF.Tanh(kick / free), .012f * kind.Speed * (1 - MathF.Exp(-MathF.Max(0, After - kind.Stays) / .05f)));
    }

    public static Vector3 Hinge(Vector3 upper, Vector3 fore, Vector3 out_) {
        var hinge = Vector3.Cross(upper, fore);
        return hinge.Length() > .05f ? Vector3.Normalize(hinge) : SafeNormal(Vector3.Cross(upper, out_), Vector3.UnitX);
    }

    /// <summary>HandPoser.SwingSlap, from what it had read of the arm; <paramref name="curl"/> bends the fingers when it's their turn.</summary>
    public float Swing(int side, bool hit, Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 palm, Vector3 fingers, Vector3 palmAt, Vector3 outward, Quaternion heading, Action<Vector3> curl, Action<int, Vector3, Quaternion> rotate) {
        var length = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
        if(!(length > .01f)) return 0;
        var size = ArmLength / length;
        var mirror = side == 0 ? 1f : -1f;
        var back = Quaternion.Inverse(heading);
        fingers = SafeNormal(fingers, Vector3.UnitY);
        palm = SafeNormal(palm - fingers * Vector3.Dot(palm, fingers), Vector3.UnitZ);
        Vector3 Own(Vector3 v) { v = Vector3.Transform(v, back); return v with { X = v.X * mirror }; }
        Learn(new Arm(Vector3.Zero, Own(elbow - shoulder) * size, Own(wrist - shoulder) * size, Own(fingers), Own(palm), Own(palmAt - shoulder) * size), Own(outward));

        var axis = SafeNormal(Vector3.Cross(palmAt - shoulder, outward), Vector3.UnitX);
        var thumb = SafeNormal(Vector3.Cross(fingers, palm), Vector3.UnitX);
        void Turn(int root, Vector3 at, Vector3 about, float by) { if(MathF.Abs(by) > 1e-5f && float.IsFinite(by)) rotate(root, at, Quaternion.CreateFromAxisAngle(about, by)); }
        curl(palm);
        if(hit) {
            var (kick, off) = Since();
            Turn(2, wrist, thumb, kick);
            Turn(0, shoulder, axis, off / MathF.Max(Vector3.Cross(axis, palmAt - shoulder).Length() * size, .12f));
            return 0;
        }
        var turns = Before();
        Turn(2, wrist, thumb, turns.Wrist);
        Turn(1, elbow, Hinge(SafeNormal(elbow - shoulder, -Vector3.UnitY), SafeNormal(wrist - elbow, Vector3.UnitZ), outward), turns.Elbow);
        Turn(0, shoulder, axis, turns.Upper);
        Turn(0, shoulder, outward, turns.Round * mirror);
        return turns.Body;
    }
}

/// <summary>The turn an aimed blow took (PlainMath.FromTo).</summary>
internal static class AimBefore {
    public static Quaternion FromTo(Vector3 from, Vector3 to) {
        if(from.LengthSquared() < 1e-10f || to.LengthSquared() < 1e-10f) return Quaternion.Identity;
        from = Vector3.Normalize(from); to = Vector3.Normalize(to);
        var dot = Vector3.Dot(from, to);
        if(dot > 0.99999f) return Quaternion.Identity;
        if(dot < -0.99999f) {
            var axis = Vector3.Cross(from, Vector3.UnitX);
            if(axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(from, Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var cross = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(cross, 1 + dot));
    }
}
