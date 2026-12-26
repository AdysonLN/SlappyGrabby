using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>The line a shaft follows into a spot, and what becomes of what's too long for it: a body's, the test toy's, a pair's vibrator.</summary>
internal static class ShaftPath {
    internal const float DpsPastStop = 0.08f;   // (what's past the point keeps this much of its length: bunched up just behind it)
    internal const float DpsSmallest = 0.2f;    // (and a joint all the way past it shrinks to this)

    /// <summary>The line a shaft follows: through its points one after the other (its base, the spot, the point
    /// between, the point inside) and straight on past the last - each corner rounded off (a curve, not a kink).
    /// <paramref name="s"/>: how far along it.</summary>
    internal static Vector3 DpsPath(Vector3[] p, float round, float s) {
        var n = p.Length;
        if(n < 2) return n == 1 ? p[0] : default;
        using var lentAt = Spare.Array(n, out float[] at);   // (how far along each point is)
        using var lentLen = Spare.Array(n, out float[] len);
        for(var i = 0; i < n - 1; i++) { len[i] = Vector3.Distance(p[i + 1], p[i]); at[i + 1] = at[i] + len[i]; }
        Vector3 Way(int i) => len[i] > 1e-6f ? (p[i + 1] - p[i]) / len[i] : i > 0 ? Way(i - 1) : Vector3.UnitZ;
        // a corner: rounded within its reach either side (never more than a good part of the lines it joins)
        for(var i = 1; i < n - 1; i++) {
            var r = MathF.Min(round, MathF.Min(len[i - 1], len[i]) * 0.45f);
            if(r < 1e-4f || MathF.Abs(s - at[i]) >= r) continue;
            var t = (s - (at[i] - r)) / (2 * r);
            Vector3 a = p[i] - Way(i - 1) * r, c = p[i] + Way(i) * r;
            return Vector3.Lerp(Vector3.Lerp(a, p[i], t), Vector3.Lerp(p[i], c, t), t);
        }
        if(s <= 0) return p[0] + Way(0) * s;
        for(var i = 0; i < n - 1; i++) if(s < at[i + 1]) return p[i] + Way(i) * (s - at[i]);
        return p[n - 1] + Way(n - 2) * (s - at[n - 1]);
    }

    /// <summary>A shaft bent along its way, joint by joint from its base: a body's and the test toy's alike.</summary>
    /// <param name="at">Its joints, as they are and then as bent - with their turns, and its tip.</param>
    /// <param name="along">How far along it each joint is, before; the tip that much past the last.</param>
    /// <param name="shrunk">How much of each joint's own skin is left. (Only written where it's less than all.)</param>
    /// <param name="kept">...and of its stretch of the shaft.</param>
    internal static void Follow(in ShaftRoute way, Vector3[] at, Quaternion[] turn, ref Vector3 tipAt, float[] along, float tip, float[] shrunk, float[]? kept = null) {
        var last = at.Length - 1;
        for(var i = 0; i <= last; i++) {
            var here = at[i];
            var end = i < last ? along[i + 1] : along[i] + tip;
            var now = (i < last ? at[i + 1] : tipAt) - here;
            var want = way.At(end) - here;
            if(now.LengthSquared() < 1e-10f || want.LengthSquared() < 1e-10f) continue;
            // (this joint and all past it, round it)
            var round = Quaternion.Slerp(Quaternion.Identity, FromTo(now, want), way.Weight);
            for(var k = i + 1; k <= last; k++) at[k] = here + Vector3.Transform(at[k] - here, round);
            tipAt = here + Vector3.Transform(tipAt - here, round);
            for(var k = i; k <= last; k++) turn[k] = Quaternion.Normalize(round * turn[k]);
            // (pushed in: the next joint slid back along this one, as much as its stretch of the shaft is past the point -
            // and this joint's own skin shrunk by as much)
            var span = end - along[i];
            if(span < 1e-5f) continue;
            var spanNow = way.Placed(end) - way.Placed(along[i]);
            if(MathF.Abs(spanNow - span) < 1e-6f) continue;
            var left = Math.Clamp(spanNow / span, 0.02f, 1f);
            if(kept != null) kept[i] = left;
            var by = ((i < last ? at[i + 1] : tipAt) - here) * (left - 1);
            for(var k = i + 1; k <= last; k++) at[k] += by;
            tipAt += by;
            // (its skin: shrunk only by what's pushed into itself past the point - a knot's squeeze shortens, it doesn't thin)
            var held = way.Held(end) - way.Held(along[i]);
            if(end > way.Room && held > 1e-6f) shrunk[i] = MathF.Max(Math.Clamp(spanNow / held, 0.02f, 1f), DpsSmallest);
        }
    }
}

/// <summary>The way a shaft goes into a spot by now.</summary>
/// <param name="Line">Its base, the spot, the point between and the point inside.</param>
/// <param name="Round">How far either side of it a corner is rounded off, at most.</param>
/// <param name="Far">How far it is to the spot.</param>
/// <param name="Room">As deep as it goes, from its base: the point between the spot and the inside point. What's past it is pushed into itself - only
/// that part: the joints past the point bunched up at it and shrunk away (the tip with them), the rest of the shaft left as it is.</param>
/// <param name="Weight">How far it's come round to all that, 0 to 1.</param>
/// <param name="Knot">A knot held at the opening: where it is along the shaft, how much it's held, how far it's crept in.</param>
internal readonly record struct ShaftRoute(Vector3[] Line, float Round, float Far, float Room, float Weight, (float At, float Hold, float Creep) Knot = default) {
    /// <summary>Where on the line what's this far along the shaft belongs, by how deep it goes...</summary>
    internal float Pushed(float s) => s <= Room ? s : s + (Room + (s - Room) * DpsPastStop - s) * Weight;
    /// <summary>...by a knot that's held: the shaft before it squeezed up...</summary>
    internal float Held(float s) {
        if(Knot.Hold <= 0f || Knot.At <= 1e-4f) return s;
        var held = Far + Knot.Creep;
        var mapped = s <= Knot.At ? s * held / Knot.At : s - Knot.At + held;
        return s + (mapped - s) * Knot.Hold;
    }
    /// <summary>...by both.</summary>
    internal float Placed(float s) => Pushed(Held(s));
    internal Vector3 At(float s) => DpsPath(Line, Round, Placed(s));
}
