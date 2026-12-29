using System;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

// The maths everybody calls: numbers, directions and turns, nothing of the game's in it. Used by name alone (Globals.cs).
// What it gives is held by tests/PlainMath.
internal static class PlainMath {
    internal static Quaternion Degrees(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);

    internal static Vector3 SafeNormal(Vector3 v, Vector3 fallback) =>
        v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;

    internal static Vector3 Horizontal(Vector3 v) => new(v.X, 0, v.Z);

    internal static float FlatDistance(Vector3 a, Vector3 b) {
        var d = a - b;
        d.Y = 0;
        return d.Length();
    }

    /// <summary>0: they're on your left (your left hand toward them), 1: your right.</summary>
    internal static int SideToward(Vector3 me, float myYaw, Vector3 them) {
        var myLeft = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, myYaw));
        return Vector3.Dot(Horizontal(them - me), myLeft) >= 0 ? 0 : 1;
    }

    /// <summary>The turn taking the axes X, Y, Z onto these three (orthonormal) ones.</summary>
    internal static Quaternion Basis(Vector3 x, Vector3 y, Vector3 z) {
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    /// <summary>A frame from the fingers' way and the palm's.</summary>
    internal static Quaternion RpFrame(Vector3 fingers, Vector3 palm) {
        var y = SafeNormal(palm, Vector3.UnitY);
        var z = SafeNormal(fingers - y * Vector3.Dot(fingers, y), SafeNormal(Vector3.Cross(y, Vector3.UnitX), Vector3.UnitZ));
        return Basis(Vector3.Cross(y, z), y, z);
    }

    internal static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b) {
        var ab = b - a;
        var t = ab.LengthSquared() > 1e-6f ? Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1) : 0;
        return Vector2.Distance(p, a + ab * t);
    }

    internal static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b) {
        var ab = b - a;
        var t = ab.LengthSquared() > 1e-10f ? Math.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }

    internal static float SegmentTo(Vector3 p, Vector3 a, Vector3 b) {
        var way = b - a;
        var t = way.LengthSquared() < 1e-10f ? 0 : Math.Clamp(Vector3.Dot(p - a, way) / way.LengthSquared(), 0, 1);
        return Vector3.Distance(p, a + way * t);
    }

    internal static float SmoothStep(float x) => x * x * (3 - 2 * x);

    internal static float AngleDelta(float a, float b) {
        var delta = (a - b) % MathF.Tau;
        if(delta > MathF.PI) delta -= MathF.Tau;
        if(delta < -MathF.PI) delta += MathF.Tau;
        return delta;
    }

    internal static float WrapPi(float a) {
        // (no loops: a huge number (a pair's bad data) can't be brought in by subtracting turns - it would never end)
        if(!float.IsFinite(a)) return 0;
        return MathF.IEEERemainder(a, 2 * MathF.PI);
    }

    internal static float WrapDegrees(float degrees) {
        var wrapped = (degrees + 180f) % 360f;
        if(wrapped < 0) wrapped += 360f;
        return wrapped - 180f;
    }

    internal static float TurnToward(float from, float to, float most) {
        // A whole turn can be too small to change a huge angle.
        var d = AngleDelta(to, from);
        return float.IsFinite(d) ? from + Math.Clamp(d, -most, most) : from;
    }

    internal static Vector2 Pitch(float angle, Vector2 v) {   // (a positive angle: forward and down)
        float c = MathF.Cos(angle), s = MathF.Sin(angle);
        return new Vector2(c * v.X + s * v.Y, -s * v.X + c * v.Y);
    }

    internal static float SwingWrap(float a) => float.IsFinite(a) ? a - MathF.Tau * MathF.Round(a / MathF.Tau) : 0;
    /// <summary>One angle on its way to another, the short way round.</summary>
    internal static float SwingBetween(float a, float b, float t) => SwingWrap(a + SwingWrap(b - a) * t);

    /// <summary>The shortest turn taking direction <paramref name="from"/> to <paramref name="to"/>.</summary>
    internal static Quaternion FromTo(Vector3 from, Vector3 to) {
        if(from.LengthSquared() < 1e-10f || to.LengthSquared() < 1e-10f) return Quaternion.Identity;
        var dot = Vector3.Dot(Vector3.Normalize(from), Vector3.Normalize(to));
        if(dot > 0.99999f) return Quaternion.Identity;
        // TwoBone takes the same side at a half turn. Right on the cutoff we still want the short arc.
        return dot < -0.99999f ? TwoBone.Between(from, to) : PinSolver.Between(from, to);
    }
    /// <summary>Two bones so long, from there to a point as far as they go (never quite straight), the joint between them out that way: where that is, and where they end.</summary>
    internal static (Vector3 Joint, Vector3 End) Bent(Vector3 from, Vector3 to, float first, float second, Vector3 pole, float most = .995f) {
        var mid = from + Vector3.UnitX * first;
        var far = Vector3.Distance(from, to); if(far > (first + second) * most) to = from + (to - from) * ((first + second) * most / far);
        TwoBone.Toward(from, mid, mid + Vector3.UnitX * second, to, pole, out var upper, out var joint, out var lower);
        return (joint, joint + Vector3.Transform(Vector3.Transform(Vector3.UnitX * second, upper), lower));
    }

    /// <summary>The turn taking one frame (fingers, palm facing) onto another - both at once.</summary>
    internal static Quaternion TurnFrame(Vector3 fromFingers, Vector3 fromFacing, Vector3 toFingers, Vector3 toFacing) {
        // Even a very short normal still gives the facing. APE takes a missing one to be up.
        static Vector3 Facing(Vector3 n) => n.LengthSquared() is > 0 and <= 1e-10f ? Vector3.Normalize(n) : n;
        return MotionMath.FrameTurn(fromFingers, Facing(fromFacing), toFingers, Facing(toFacing));
    }

    /// <summary>A direction turned part of the way (0..1) round to another - along the arc between them, so its length and
    /// its sweep stay even for one nearly opposite (round the given axis then).</summary>
    internal static Vector3 TurnToward(Vector3 from, Vector3 to, float share, Vector3 axisIfOpposite) {
        // With neither a bend nor a usable axis the hand takes the target at once.
        if(Vector3.Cross(from, axisIfOpposite).LengthSquared() < 1e-8f * from.LengthSquared() &&
           Vector3.Cross(from, to).LengthSquared() < 1e-5f * from.LengthSquared() * to.LengthSquared()) share = 1;
        return MotionMath.TurnToward(from, to, share, axisIfOpposite);
    }

    /// <summary>Unit a turned toward unit b by this much of the way (0..1) - straight opposite: over toward <paramref name="over"/>.</summary>
    internal static Vector3 Slerp(Vector3 a, Vector3 b, float t, Vector3 over) {
        t = Math.Clamp(t, 0f, 1f);
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f));
        if(angle < 1e-4f) return a;
        // TurnToward settles at a milliradian. A hanging chain eases through the last part too.
        if(angle < 1e-3f) return Vector3.Transform(a, MotionMath.Slerp(Quaternion.Identity, PinSolver.Between(a, b), t));
        if(angle <= MathF.PI - 1e-3f) return MotionMath.TurnToward(a, b, t, Vector3.Cross(a, b));
        // Even at the end of a near half turn, stay in the plane chosen by over.
        var axis = Vector3.Cross(a, over);
        if(axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(a, MathF.Abs(a.X) < .9f ? Vector3.UnitX : Vector3.UnitZ);
        var share = t * (angle / MathF.PI);
        var turned = MotionMath.TurnToward(a, -a, share, axis);
        return Vector3.Dot(turned, over) < 0 ? MotionMath.TurnToward(a, -a, share, -axis) : turned;
    }

    /// <summary>A turn, taken this many times over (0: none).</summary>
    internal static Quaternion ScaleTurn(Quaternion q, float by) =>
        by <= 0 || new Vector3(q.X, q.Y, q.Z).LengthSquared() < 1e-12f * q.LengthSquared() ? Quaternion.Identity : MotionMath.Pow(q, by);

    // ---------------------------------------------------------------- as text, for a recording

    internal static string LogN(float v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
    internal static string LogV(Vector3 v) => $"[{LogN(v.X)},{LogN(v.Y)},{LogN(v.Z)}]";
    internal static string LogQ(Quaternion q) => $"[{LogN(q.X)},{LogN(q.Y)},{LogN(q.Z)},{LogN(q.W)}]";
    internal static string Mm(Vector3 v) => FormattableString.Invariant($"{v.X * 1000f:0.0},{v.Y * 1000f:0.0},{v.Z * 1000f:0.0}");

    /// <summary>How far along the ray from <paramref name="from"/> (way: unit) it meets the ball round <paramref name="centre"/>
    /// - the far side; missing it, the nearest the ray gets.</summary>
    internal static float RayToBall(Vector3 from, Vector3 way, Vector3 centre, float radius) {
        var b = Vector3.Dot(way, from - centre);
        var c = (from - centre).LengthSquared() - radius * radius;
        var disc = b * b - c;
        return disc < 0 ? -b : -b + MathF.Sqrt(disc);
    }

    // Keep an orthonormal image plane, including steep shots where the
    // projection of the vertical axis is very short.
    internal static (Vector3 Right, Vector3 Up) PhoneAxes(Vector3 view, Vector3 vertical) {
        var right = Vector3.Cross(view, vertical);
        if(right.LengthSquared() < 1e-8f)
            right = Vector3.Cross(view, MathF.Abs(view.Z) < .9f ? Vector3.UnitZ : Vector3.UnitX);
        right = SafeNormal(right, Vector3.UnitX);
        return (right, SafeNormal(Vector3.Cross(right, view), vertical));
    }
}
