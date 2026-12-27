using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// How the toy bends and moves, in the hand and on a body.
internal static class ToyMaths {
    internal const float ToyRound = 105f * MathF.PI / 180f;   // (the hand comes at a spot from this far off its way in at most)
    private const float ToyShared = 45f * MathF.PI / 180f;   // (...further off than this the hand's turned out some)
    private const float ToyTurned = 85f * MathF.PI / 180f;   // (...and is turned this far off the way to it at most: past that the toy'd loop)
    internal const float ToyCatch = 0.05f, ToyDrop = 0.07f;   // (by hand: the toy this near an opening goes in; pulled out this far past its tip it's free)

    /// <summary>A way turned toward another till it's no more than this far off it (radians).</summary>
    internal static Vector3 TurnWithin(Vector3 way, Vector3 toward, float most) {
        var off = MathF.Acos(Math.Clamp(Vector3.Dot(way, toward), -1f, 1f));
        if(off <= most) return way;
        if(most < 1e-3f) return toward;
        var round = Vector3.Cross(toward, way);
        if(round.LengthSquared() < 1e-8f) round = Vector3.Cross(toward, MathF.Abs(toward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        return SafeNormal(Vector3.Transform(toward, Quaternion.CreateFromAxisAngle(Vector3.Normalize(round), most)), toward);
    }

    /// <summary>How far a curve's end runs on its own way before it turns to the other, of the straight line between them: more
    /// the further off that it points, so it bends round (a circle's arc) and not all in one place.</summary>
    internal static float ToyRounding(Vector3 way, Vector3 apart) =>
        Math.Clamp(0.6667f / (1f + Math.Clamp(Vector3.Dot(way, apart), -0.6f, 1f)), 0.4f, 0.85f);

    /// <summary>The curve into a spot (as ArcToyInto makes it, unbowed): how long it is against the straight line between
    /// its ends - leaving along one way, arriving along another, its ends that way apart.</summary>
    internal static float ToyCurveRatio(Vector3 leave, Vector3 arrive, Vector3 apart) {
        Vector3 p1 = leave * ToyRounding(leave, apart), p2 = apart - arrive * ToyRounding(arrive, apart), was = Vector3.Zero;
        var length = 0f;
        for(var k = 1; k <= 24; k++) {
            float t = k / 24f, u = 1 - t;
            var at = p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + apart * (t * t * t);
            length += Vector3.Distance(at, was);
            was = at;
        }
        return MathF.Max(length, 1f);
    }

    /// <summary>Where along a toy (its model's z) the middle of the hand holds it.</summary>
    internal static float ToyHandZ(ToyDef def, float halfHand, float lenM) => def.Form switch {
        ToyForm.Double => 0f,
        ToyForm.Sleeve => def.Tip / 2,
        _ => def.Cup > 0f ? 0f : def.HandAt + halfHand / lenM,
    };

    /// <summary>A toy bent as a shaft bends: past where it's held, it curves smoothly toward its free end - a weight on a
    /// firm spring that lags as the hand moves, wobbles once or twice and settles, sagging a little (about 1.5 cm at the
    /// end of 20 cm held flat; more the further it sticks out). Each joint kept its length from the one before. World space.</summary>
    internal static void ToyBend(Vector3[] rigid, float[] zs, bool[] pinned, Vector3[] bent, ref Vector3 tip, ref Vector3 speed, ref Vector3 targetWas, float flop, float dt) {
        var n = rigid.Length;
        Array.Copy(rigid, bent, n);
        var hi = Array.LastIndexOf(pinned, true);
        var target = rigid[n - 1];
        var free = 0f;
        for(var i = Math.Max(hi, 0) + 1; i < n; i++) free += Vector3.Distance(rigid[i], rigid[i - 1]);
        if(hi < 0 || hi >= n - 1 || flop < 0.02f || free < 0.01f) { tip = target; speed = Vector3.Zero; targetWas = target; return; }
        if(!float.IsFinite(tip.X + tip.Y + tip.Z) || dt <= 0f || Vector3.Distance(tip, target) > 0.5f) { tip = target; speed = Vector3.Zero; targetWas = target; }
        var sag = MathF.Max(0.015f * flop * (free / 0.2f) * (free / 0.2f), 0.0005f);
        var k = MathF.Min(9.81f / sag, 20000f);
        var damp = 2f * 0.6f * MathF.Sqrt(k);
        var targetSpeed = dt > 0f ? (target - targetWas) / dt : Vector3.Zero;
        targetWas = target;
        var gravity = new Vector3(0, -9.81f, 0);
        var steps = Math.Clamp((int)MathF.Ceiling(dt * 240f), 1, 8);
        var h = dt / steps;
        for(var step = 0; step < steps; step++) {
            speed += ((target - tip) * k + (targetSpeed - speed) * damp + gravity) * h;
            tip += speed * h;
        }
        // (only across the toy does it bend it - at most a third of what sticks out)
        var axisEnd = SafeNormal(rigid[n - 1] - rigid[hi], Vector3.UnitZ);
        var off = tip - target;
        off -= axisEnd * Vector3.Dot(off, axisEnd);
        if(off.Length() > free * 0.35f) off = Vector3.Normalize(off) * free * 0.35f;
        var zEnd = zs[n - 1] - zs[hi];
        for(var i = hi + 1; i < n; i++) {
            var u = Math.Clamp((zs[i] - zs[hi]) / zEnd, 0f, 1f);
            bent[i] = rigid[i] + off * (u * u * (3 - u) * 0.5f);
        }
        for(var i = hi + 1; i < n; i++) bent[i] = bent[i - 1] + SafeNormal(bent[i] - bent[i - 1], rigid[i] - rigid[i - 1]) * Vector3.Distance(rigid[i], rigid[i - 1]);
        for(var i = 0; i < n; i++)
            if(!float.IsFinite(bent[i].X + bent[i].Y + bent[i].Z)) { Array.Copy(rigid, bent, n); tip = target; speed = Vector3.Zero; return; }
    }

    /// <summary>One end of a toy curved into a spot (world): from joint `first` (the part in the hand stays as it is), the way it
    /// leaves the hand, an arc to the spot that ends along its way in - then on inside, by the point between and the point
    /// inside (rounded, as a body's shaft goes). Blended in as it nears. False if it's nowhere near.</summary>
    internal static bool ArcToyInto(Vector3[] points, Quaternion[] turns, ref Vector3 tipAt, int first, Vector3 entry, Vector3 way, Vector3 midAt, Vector3 insideAt,
        float wantInside, float share, out float far, out float length, out float weight) {
        var J = points.Length;
        var along = new float[J + 1];
        var dirs = new Vector3[J];
        for(var i = first; i < J; i++) {
            var next = i < J - 1 ? points[i + 1] : tipAt;
            along[i + 1] = along[i] + Vector3.Distance(next, points[i]);
            dirs[i] = SafeNormal(next - points[i], Vector3.UnitZ);
        }
        length = along[J] - along[first];
        var start = points[first];
        far = Vector3.Distance(entry, start);
        weight = 0f;
        if(length <= 0.01f || far <= 1e-4f || !float.IsFinite(far)) return false;
        weight = SmoothStep(Math.Clamp((2.2f * length - far) / (0.95f * length), 0f, 1f)) * share;
        if(weight <= 0.001f) return true;
        // (the arc: a curve leaving along the toy, arriving along the way in - its length measured as it goes)
        way = SafeNormal(way, SafeNormal(entry - start, Vector3.UnitZ));
        var leave = dirs[first];
        const int N = 32;
        var curve = new Vector3[N + 1];
        var curveAt = new float[N + 1];
        // (bowed out to one side, if the hand's nearer than the depth set wants - it can't reach back: the toy bends out
        // between rather than going in deeper)
        var chordWay = SafeNormal(entry - start, way);
        float leaving = far * ToyRounding(leave, chordWay), arriving = far * ToyRounding(way, chordWay);
        var bowWay = leave - chordWay * Vector3.Dot(leave, chordWay);
        if(bowWay.LengthSquared() < 0.04f) bowWay = Vector3.Cross(chordWay, MathF.Abs(chordWay.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        bowWay = SafeNormal(bowWay, Vector3.UnitY);
        float Build(float bow) {
            Vector3 p1 = start + leave * leaving + bowWay * bow, p2 = entry - way * arriving + bowWay * bow;
            for(var k = 0; k <= N; k++) {
                float t = k / (float)N, u = 1 - t;
                curve[k] = start * (u * u * u) + p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + entry * (t * t * t);
                curveAt[k] = k > 0 ? curveAt[k - 1] + Vector3.Distance(curve[k], curve[k - 1]) : 0f;
            }
            return curveAt[N];
        }
        var arc = Build(0f);
        var wantOutside = float.IsFinite(wantInside) ? length - wantInside : arc;
        if(wantOutside > arc + 0.003f) {
            float lo = 0f, hi = far * 1.5f;
            if(Build(hi) <= wantOutside) lo = hi;
            else for(var k = 0; k < 10; k++) { var mid = 0.5f * (lo + hi); if(Build(mid) < wantOutside) lo = mid; else hi = mid; }
            arc = Build(lo);
        }
        far = arc;
        var inside = new[] { entry, midAt, insideAt };
        var round = MathF.Max(length * 0.15f, 0.01f);
        Vector3 Path(float sAlong) {
            if(sAlong >= arc) return Ape.Posing.PinSolver.PathPoint(inside, round, sAlong - arc);
            var k = 1;
            while(k < N && curveAt[k] < sAlong) k++;
            var span = curveAt[k] - curveAt[k - 1];
            return Vector3.Lerp(curve[k - 1], curve[k], span > 1e-7f ? (sAlong - curveAt[k - 1]) / span : 0f);
        }
        for(var i = first + 1; i <= J; i++) {
            var sAlong = along[i] - along[first];
            var want = Path(sAlong);
            if(i < J) points[i] = Vector3.Lerp(points[i], want, weight); else tipAt = Vector3.Lerp(tipAt, want, weight);
        }
        for(var i = first; i < J; i++) {
            var sAlong = along[i] - along[first];
            var tangent = SafeNormal(Path(sAlong + 0.004f) - Path(sAlong), dirs[i]);
            var turned = Quaternion.Normalize(FromTo(dirs[i], tangent) * turns[i]);
            turns[i] = Quaternion.Normalize(Quaternion.Slerp(turns[i], turned, weight));
        }
        return true;
    }

    internal static float LineLength(List<Vector3> line) {
        var total = 0f;
        for(var i = 1; i < line.Count; i++) total += Vector3.Distance(line[i], line[i - 1]);
        return total;
    }

    // (leave 12 mm at the base if there's room, even if less than 30 mm of the tip fits inside)
    internal static float SleeveOpening(float shaftLength, float travel) {
        var most = MathF.Max(0f, shaftLength - 0.012f);
        return shaftLength - Math.Clamp(travel, MathF.Min(0.03f, most), most);
    }

    /// <summary>The point `s` along a line (and its way there) - before its start or past its end, on along its first / last bit.</summary>
    internal static void LineAt(List<Vector3> line, float s, out Vector3 at, out Vector3 way) {
        if(s <= 0f) { way = SafeNormal(line[1] - line[0], Vector3.UnitZ); at = line[0] + way * s; return; }
        for(var i = 1; i < line.Count; i++) {
            var piece = Vector3.Distance(line[i], line[i - 1]);
            if(s <= piece || i == line.Count - 1) {
                way = SafeNormal(line[i] - line[i - 1], Vector3.UnitZ);
                at = line[i - 1] + way * s;
                return;
            }
            s -= piece;
        }
        way = Vector3.UnitZ;
        at = line[^1];
    }

    /// <summary>In motion: the way the hand comes at a spot - from where it's been put - and the way the toy leaves it: straight
    /// at the spot, turned as the hand's been turned. <paramref name="bend"/>: how far what's left outside bends at most
    /// (radians) - nearly all of it in, the hand's in line with the way in.</summary>
    internal static (Vector3 Approach, Vector3 Aim) ToyAim(Vector3 toSpot, Vector3 wayIn, Quaternion turned, float bend) {
        var most = Math.Clamp(bend, 0.15f, MathF.PI);
        // (both bends together: the angle it's put at first, then as much of the hand's turn as that leaves)
        var approach = TurnWithin(SafeNormal(toSpot, wayIn), wayIn, MathF.Min(ToyRound, most * 0.75f));
        var off = MathF.Acos(Math.Clamp(Vector3.Dot(approach, wayIn), -1f, 1f));
        // (from well round to the side: the hand turned out a little, the bend shared along the toy - not all at the opening)
        var aim = approach;
        var round = Vector3.Cross(wayIn, approach);
        if(off > ToyShared && round.LengthSquared() > 1e-6f)
            aim = Vector3.Transform(approach, Quaternion.CreateFromAxisAngle(Vector3.Normalize(round), (off - ToyShared) * 0.7f));
        return (approach, TurnWithin(Vector3.Transform(aim, turned), approach, Math.Clamp(most - off, 0f, ToyTurned)));
    }

    /// <summary>Does a toy leaving the hand here, this way, this much of it, reach an opening - and from its outside.</summary>
    internal static bool ToyReaches(Vector3 from, Vector3 way, float free, Vector3 opening, Vector3 wayIn, float room, out float gap) {
        var to = opening - from;
        // (caught by any of it being near; once in, held on to as long as it's not pulled out past its tip)
        gap = room > ToyCatch ? MathF.Max(0f, to.Length() - free) : DistanceToSegment(opening, from, from + way * free);
        if(gap > room) return false;
        var toward = SafeNormal(to, wayIn);
        return Vector3.Dot(toward, wayIn) > (room > ToyCatch ? -0.35f : -0.1f) && Vector3.Dot(way, toward) > (room > ToyCatch ? -0.1f : 0.3f);
    }

    /// <summary>A stroke pattern: how far in now (0 the shallow end, 1 the deep end) and how fast strokes go here. Every
    /// stroke (each whole number of the phase) starts and ends where the one before left off.</summary>
    internal static float ToyStroke(int pattern, double phase, out float pace) {
        var n = (long)Math.Floor(phase);
        var t = (float)(phase - n);
        static float Ease(float u) => 0.5f - 0.5f * MathF.Cos(Math.Clamp(u, 0f, 1f) * MathF.PI);
        var wave = 0.5f - 0.5f * MathF.Cos(t * MathF.PI * 2);
        pace = 1f;
        switch(pattern) {
            case 1: return t < 0.3f ? Ease(t / 0.3f) : 1f - Ease((t - 0.3f) / 0.7f);
            case 2:
                pace = 1.25f;
                return t < 0.22f ? (t / 0.22f) * (t / 0.22f) : t < 0.42f ? 1f : t < 0.78f ? 1f - Ease((t - 0.42f) / 0.36f) : 0f;
            case 3: return n % 4 == 3 ? wave : wave * 0.3f;
            case 4: pace = 1.4f; return 0.7f + 0.3f * wave;
            case 5: {
                var build = ((n % 12 + 12) % 12 + t) / 12f;
                pace = 0.6f + 1.2f * build;
                return wave * (0.35f + 0.65f * build);
            }
            case 6: {
                var hash = (uint)(n * 2654435761L) ^ 0x9E3779B9u;
                hash ^= hash >> 15; hash *= 0x2C1B3C6Du; hash ^= hash >> 12;
                pace = 0.7f + 0.7f * ((hash & 0xFFFF) / 65535f);
                return wave * (0.4f + 0.6f * ((hash >> 16) / 65535f));
            }
            default: return wave;
        }
    }

    /// <summary>(How many world metres a model metre is - from the converter.)</summary>
    internal static float ModelScaleOf(Func<Vector3, Vector3> worldOf) => Vector3.Distance(worldOf(Vector3.Zero), worldOf(Vector3.UnitY));

    /// <summary>The strokes' two depths moved together, stopping where either's at its end.</summary>
    internal static (float Shallow, float Deep) ShiftDepth(float shallow, float deep, float by) {
        shallow = Math.Clamp(shallow, 0f, 1f);
        deep = Math.Clamp(deep, MathF.Max(0.05f, shallow), 1f);
        by = Math.Clamp(by, -shallow, 1f - deep);
        return (shallow + by, deep + by);
    }
}
