using System;
using System.Numerics;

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

    internal static float WrapAngle(float a) {
        // (no loops: a huge number (a pair's bad data) can't be brought in by subtracting turns - it would never end)
        if(!float.IsFinite(a)) return 0;
        return MathF.IEEERemainder(a, 2 * MathF.PI);
    }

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

    /// <summary>The turn taking one frame (fingers, palm facing) onto another - both at once.</summary>
    internal static Quaternion TurnFrame(Vector3 fromFingers, Vector3 fromFacing, Vector3 toFingers, Vector3 toFacing) {
        static Matrix4x4 Basis(Vector3 f, Vector3 n) {
            n = Vector3.Normalize(n);
            f = SafeNormal(f - n * Vector3.Dot(f, n), SafeNormal(Vector3.Cross(n, Vector3.UnitX), Vector3.UnitY));
            var s = Vector3.Cross(f, n);
            return new Matrix4x4(f.X, f.Y, f.Z, 0, n.X, n.Y, n.Z, 0, s.X, s.Y, s.Z, 0, 0, 0, 0, 1);
        }
        var from = Basis(fromFingers, fromFacing);
        var to = Basis(toFingers, toFacing);
        var turn = Matrix4x4.Transpose(from) * to;
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(turn));
    }

    /// <summary>A direction turned part of the way (0..1) round to another - along the arc between them, so its length and
    /// its sweep stay even for one nearly opposite (round the given axis then).</summary>
    internal static Vector3 TurnToward(Vector3 from, Vector3 to, float share, Vector3 axisIfOpposite) {
        if(from.LengthSquared() < 1e-8f || to.LengthSquared() < 1e-8f) return to;
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(from, to), -1f, 1f));
        if(angle < 1e-3f || share >= 1) return to;
        var axis = Vector3.Cross(from, to);
        if(axis.LengthSquared() < 1e-5f) axis = axisIfOpposite - from * Vector3.Dot(axisIfOpposite, from);
        if(axis.LengthSquared() < 1e-8f) return to;
        return Vector3.Normalize(Vector3.Transform(from, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle * Math.Clamp(share, 0f, 1f))));
    }

    /// <summary>Unit a turned toward unit b by this much of the way (0..1) - straight opposite: over toward <paramref name="over"/>.</summary>
    internal static Vector3 Slerp(Vector3 a, Vector3 b, float t, Vector3 over) {
        t = Math.Clamp(t, 0f, 1f);
        var dot = Math.Clamp(Vector3.Dot(a, b), -1f, 1f);
        var angle = MathF.Acos(dot);
        if(angle < 1e-4f) return a;
        if(angle > MathF.PI - 1e-3f) {
            // (straight opposite: turned over toward the upper body)
            var perp = Vector3.Cross(a, over);
            if(perp.LengthSquared() < 1e-6f) perp = MathF.Abs(a.X) < 0.9f ? Vector3.Cross(a, Vector3.UnitX) : Vector3.Cross(a, Vector3.UnitZ);
            var turned = Vector3.Transform(a, Quaternion.CreateFromAxisAngle(Vector3.Normalize(perp), angle * t));
            if(Vector3.Dot(turned, over) < 0f) turned = Vector3.Transform(a, Quaternion.CreateFromAxisAngle(Vector3.Normalize(perp), -angle * t));
            return Vector3.Normalize(turned);
        }
        var sin = MathF.Sin(angle);
        return Vector3.Normalize(a * (MathF.Sin((1 - t) * angle) / sin) + b * (MathF.Sin(t * angle) / sin));
    }

    /// <summary>A turn, taken this many times over (0: none).</summary>
    internal static Quaternion ScaleTurn(Quaternion q, float by) {
        q = Quaternion.Normalize(q);
        if(q.W < 0) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
        var axis = new Vector3(q.X, q.Y, q.Z);
        var s = axis.Length();
        if(s < 1e-6f || by <= 0f) return Quaternion.Identity;
        var angle = 2f * MathF.Atan2(s, q.W) * by;
        return Quaternion.CreateFromAxisAngle(axis / s, angle);
    }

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
