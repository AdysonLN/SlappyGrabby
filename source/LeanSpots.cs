using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aftertouch.Render;

namespace GrabbySlappy;

/// <summary>Analyzes depth-probed world geometry patches to find flat surfaces, edges, and bars for hand leans.</summary>
internal static class LeanSpots {
    internal const float LeanRound = .15f;                        // (how far round the spot it's looked at, metres)

    // ---- what's there

    /// <summary>Each place's facing, by those round it, toward the eye.</summary>
    private static Vector3?[] SurfaceFacing(Vector3?[] places, int side, Vector3 eye, int by = 2, Vector3?[]? into = null) {
        var facing = into ?? new Vector3?[places.Length];
        if(into != null) Array.Clear(into);
        for(var y = 0; y < side; y++) for(var x = 0; x < side; x++) {
            if(places[y * side + x] is not { } here) continue;
            Vector3? P(int i, int j) => i < 0 || j < 0 || i >= side || j >= side ? null : places[j * side + i];
            // (the nearer of the two each way: at something's edge, along it and not over)
            Vector3? Way(Vector3? a, Vector3? b) {
                var one = a is { } p ? here - p : (Vector3?)null;
                var two = b is { } q ? q - here : (Vector3?)null;
                if(one is not { } u) return two;
                if(two is not { } v) return one;
                return u.LengthSquared() > 4 * v.LengthSquared() ? v : v.LengthSquared() > 4 * u.LengthSquared() ? u : u + v;
            }
            if(Way(P(x - by, y), P(x + by, y)) is not { } across || Way(P(x, y - by), P(x, y + by)) is not { } down) continue;
            var n = Vector3.Cross(across, down);
            var length = n.Length();
            if(length < 1e-10f) continue;
            n /= length;
            facing[y * side + x] = Vector3.Dot(n, eye - here) < 0 ? -n : n;
        }
        return facing;
    }

    /// <summary>What a patch is gone through with, used again for the next one: twenty a second, some 300 KB each. (One at a time, on the UI's thread. What a
    /// spot keeps is its own: copied out.)</summary>
    private static class LeanRoom {
        public static Vector3?[] Places = Array.Empty<Vector3?>(), Facing = Array.Empty<Vector3?>();
        public static float[] Wide = Array.Empty<float>(), Long = Array.Empty<float>(), Deep = Array.Empty<float>(), Half = Array.Empty<float>();
        public static readonly List<Vector3> Seen = new(), Hidden = new(), Points = new(), Ways = new(), On = new(), Deeper = new();
        public static readonly List<int> Close = new(), Near = new();
        public static readonly List<Vector3> Round = new(), Faces = new();
        public static List<T> Empty<T>(List<T> kept) { kept.Clear(); return kept; }
    }

    internal static T[] LeanRoomFor<T>(ref T[] kept, int length) => kept.Length == length ? kept : kept = new T[length];

    /// <summary>The spot in the middle of a patch. instead: what's there really, where a hand or an arm's in the way (none: not known).</summary>
    internal static LeanSpot? LeanFrom(Vector3?[] places, int side, Vector3 eye, Func<Vector3, Vector3?>? instead = null) {
        var real = Array.Empty<Vector3>();
        var hidden = LeanRoom.Empty(LeanRoom.Hidden);            // (the ways to where you're in front of it yourself)
        if(instead != null) {
            var seenOnes = LeanRoom.Empty(LeanRoom.Seen);
            var really = LeanRoomFor(ref LeanRoom.Places, places.Length);
            for(var i = 0; i < places.Length; i++) {
                really[i] = null;
                if(places[i] is not { } q) continue;
                var is_ = instead(q);
                if(is_ == q) seenOnes.Add(q);
                if(is_ == null) hidden.Add(q - eye);
                really[i] = is_;
            }
            places = really;
            real = seenOnes.ToArray();
        }
        Vector3? middle = null;
        for(var y = side / 2 - 1; y <= side / 2; y++) for(var x = side / 2 - 1; x <= side / 2; x++)
            if(places[y * side + x] is { } p && (middle == null || Vector3.DistanceSquared(p, eye) < Vector3.DistanceSquared(middle.Value, eye))) middle = p;
        // (between the four, where they go on into one another: seen from low down they're far apart)
        if(middle != null) {
            var sum = Vector3.Zero;
            var n = 0;
            for(var y = side / 2 - 1; y <= side / 2; y++) for(var x = side / 2 - 1; x <= side / 2; x++) if(places[y * side + x] is { } p && Vector3.Distance(p, middle.Value) < .06f) { sum += p; n++; }
            if(n == 4) middle = sum / 4;
        }
        if(middle is not { } spot) return null;
        if(LeanBar(places, spot, eye) is { } bar) return bar;
        var facing = SurfaceFacing(places, side, eye, into: LeanRoomFor(ref LeanRoom.Facing, places.Length));
        var points = LeanRoom.Empty(LeanRoom.Points);
        var ways = LeanRoom.Empty(LeanRoom.Ways);
        for(var i = 0; i < places.Length; i++) if(places[i] is { } p && facing[i] is { } n && Vector3.Distance(p, spot) < LeanRound * 1.5f) { points.Add(p); ways.Add(n); }
        var seen = points.Count;
        LeanFill(places, facing, side, spot, points, ways);
        // its facing: the one most of what's right there has (by an edge: the top or the front, not something between), then as much of
        // what's under a palm as goes with it
        var close = LeanRoom.Empty(LeanRoom.Close);
        for(var within = .03f; within < .1f && close.Count < 8; within *= 1.6f) {
            close.Clear();
            for(var i = 0; i < points.Count; i++) if(Vector3.Distance(points[i], spot) < within) close.Add(i);
        }
        // (nothing to tell its facing by - a leaf, a chain: toward you)
        if(close.Count == 0) return new LeanSpot(spot, SafeNormal(eye - spot, Vector3.UnitY), Array.Empty<Vector3>(), Array.Empty<Vector3>());
        Vector3 Mostly(List<int> among, Vector3 round) {
            Vector3 way = default;
            var most = 0f;
            foreach(var i in among) {
                var alike = 0f;
                foreach(var j in among) if(Vector3.Dot(ways[i], ways[j]) > .94f) alike += 1.2f - Vector3.Distance(points[j], round) * 10;
                if(alike > most) (most, way) = (alike, ways[i]);
            }
            return way;
        }
        var first = Mostly(close, spot);
        // (a riser, a lip: too low for a palm. What it goes up from, or on to, if that's wide enough)
        if(LeanWide(points, ways, spot, first) < .05f) {
            var others = new List<int>();
            for(var i = 0; i < points.Count; i++) if(Vector3.Distance(points[i], spot) < .075f && Vector3.Dot(ways[i], first) < .8f) others.Add(i);
            // (every so many of them: it's only to know which way)
            if(others.Count > 60) { var by = others.Count / 60 + 1; others = others.Where((_, i) => i % by == 0).ToList(); }
            if(others.Count > 5 && Mostly(others, spot) is var other && others.Where(i => Vector3.Dot(ways[i], other) > .94f).OrderBy(i => Vector3.DistanceSquared(points[i], spot)).ToArray() is { Length: > 3 } its && LeanWide(points, ways, points[its[0]], other) > .07f)
                (first, spot) = (other, points[its[0]]);
        }
        // a post: round it, what isn't seen of it too
        if(LeanPost(points, ways, seen, spot) is { } post) return post with { Real = real };
        var ways_ = Vector3.Zero;
        for(var i = 0; i < points.Count; i++) {
            var off = points[i] - spot;
            if(off.Length() < .055f && Vector3.Dot(ways[i], first) > .84f && MathF.Abs(Vector3.Dot(off, first)) < .018f) ways_ += ways[i];
        }
        var out_ = SafeNormal(ways_, first);
        // (on what stands out the most under it, not through that - but for a pixel or two at something's edge)
        float high = 0, second = 0, third = 0;
        for(var i = 0; i < points.Count; i++) {
            var off = points[i] - spot;
            var up = Vector3.Dot(off, out_);
            if(up > third && up < .035f && (off - out_ * up).Length() < .06f) (high, second, third) = up > high ? (up, high, second) : up > second ? (high, up, second) : (high, second, up);
        }
        // (behind your own hand: as it is round there)
        foreach(var way in hidden) if(Vector3.Dot(way, out_) is < -1e-4f and var down && way * (Vector3.Dot(spot - eye, out_) / down) is var there && there.LengthSquared() > .25f * way.LengthSquared() && Vector3.Distance(eye + there, spot) < LeanRound * 1.4f) { points.Add(eye + there); ways.Add(out_); }
        return new LeanSpot(spot + out_ * MathF.Max(third - .001f, 0), out_, points.ToArray(), ways.ToArray()) { Seen = spot, Real = real };
    }

    /// <summary>How wide it is there, what faces that way, the narrower way of the two (as far as a palm needs to know).</summary>
    private static float LeanWide(List<Vector3> points, List<Vector3> ways, Vector3 spot, Vector3 out_) {
        var a = SafeNormal(Vector3.Cross(out_, MathF.Abs(out_.X) < .8f ? Vector3.UnitX : Vector3.UnitY), Vector3.UnitZ);
        var b = Vector3.Cross(out_, a);
        Span<float> least = stackalloc float[6], most = stackalloc float[6];
        least.Clear();
        most.Clear();
        var n = 0;
        for(var i = 0; i < points.Count; i++) {
            var off = points[i] - spot;
            if(off.LengthSquared() > .0081f || Vector3.Dot(ways[i], out_) < .88f || MathF.Abs(Vector3.Dot(off, out_)) > .010f + .1f * off.Length()) continue;
            n++;
            for(var k = 0; k < 6; k++) {
                var (s, c) = MathF.SinCos(k * MathF.PI / 6);
                var on = Vector3.Dot(off, a) * c + Vector3.Dot(off, b) * s;
                (least[k], most[k]) = (MathF.Min(least[k], on), MathF.Max(most[k], on));
            }
        }
        if(n < 3) return 0;
        var wide = float.MaxValue;
        for(var k = 0; k < 6; k++) wide = MathF.Min(wide, most[k] - least[k]);
        return wide;
    }

    /// <summary>Looked at from low down, a table's places are far apart: those between, where it goes on level from one to the next. (A finger went down
    /// between two of them, into it.)</summary>
    private static void LeanFill(Vector3?[] places, Vector3?[] facing, int side, Vector3 spot, List<Vector3> points, List<Vector3> ways) {
        const float apart = .011f;
        for(var y = 0; y < side - 1 && points.Count < 4000; y++) for(var x = 0; x < side - 1; x++) {
            var i = y * side + x;
            if(places[i] is not { } a || places[i + 1] is not { } b || places[i + side] is not { } c || places[i + side + 1] is not { } d || facing[i] is not { } n || facing[i + side + 1] is not { } m) continue;
            if(MathF.Min(MathF.Min(Vector3.DistanceSquared(a, spot), Vector3.DistanceSquared(b, spot)), MathF.Min(Vector3.DistanceSquared(c, spot), Vector3.DistanceSquared(d, spot))) > LeanRound * LeanRound * 2.25f || Vector3.Dot(n, m) < .95f) continue;
            float across = MathF.Max(Vector3.Distance(a, b), Vector3.Distance(c, d)), down = MathF.Max(Vector3.Distance(a, c), Vector3.Distance(b, d));
            if(MathF.Max(across, down) is < apart * 1.3f or > .30f || MathF.Abs(Vector3.Dot(d - a, n)) + MathF.Abs(Vector3.Dot(b - a, n)) + MathF.Abs(Vector3.Dot(c - a, n)) > .012f) continue;
            int u = Math.Min((int)MathF.Ceiling(across / apart), 24), v = Math.Min((int)MathF.Ceiling(down / apart), 24);
            for(var j = 0; j < v; j++) for(var k = 0; k < u; k++) {
                if(j == 0 && k == 0) continue;
                var between = Vector3.Lerp(Vector3.Lerp(a, b, k / (float)u), Vector3.Lerp(c, d, k / (float)u), j / (float)v);
                if(Vector3.DistanceSquared(between, spot) > LeanRound * LeanRound * 2.25f) continue;
                points.Add(between);
                ways.Add(n);
            }
        }
    }

    /// <summary>Round, and too thick for a hand to go round: a lamp post, a pillar, a trunk. How its facings turn says which way it goes and how thick it is.</summary>
    private static LeanSpot? LeanPost(List<Vector3> points, List<Vector3> ways, int seen, Vector3 spot) {
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        var near = LeanRoom.Empty(LeanRoom.Near);
        for(var i = 0; i < seen; i++) {
            if(Vector3.Distance(points[i], spot) > .15f) continue;
            var n = ways[i];
            near.Add(i);
            xx += n.X * n.X; xy += n.X * n.Y; xz += n.X * n.Z; yy += n.Y * n.Y; yz += n.Y * n.Z; zz += n.Z * n.Z;
        }
        if(near.Count < 60) return null;
        // (the way none of them faces: what's least)
        var all = xx + yy + zz;
        Vector3 Less(Vector3 v) => new(all * v.X - xx * v.X - xy * v.Y - xz * v.Z, all * v.Y - xy * v.X - yy * v.Y - yz * v.Z, all * v.Z - xz * v.X - yz * v.Y - zz * v.Z);
        var axis = Vector3.Normalize(new Vector3(all - xx, all - yy, all - zz) + new Vector3(.01f, .02f, .03f) * all);
        for(var i = 0; i < 60; i++) axis = SafeNormal(Less(axis), axis);
        if((all - Vector3.Dot(Less(axis), axis)) / near.Count > .02f) return null;
        // (each place's its middle and so much of its facing: the two that go best with all of them)
        var a = SafeNormal(Vector3.Cross(axis, MathF.Abs(axis.X) < .8f ? Vector3.UnitX : Vector3.UnitY), Vector3.UnitZ);
        var b = Vector3.Cross(axis, a);
        Vector2 Flat(Vector3 v) => new(Vector3.Dot(v, a), Vector3.Dot(v, b));
        Vector2 p = default, w = default;
        foreach(var i in near) { p += Flat(points[i] - spot); w += Flat(ways[i]); }
        (p, w) = (p / near.Count, w / near.Count);
        float with = 0, own = 0, off = 0;
        foreach(var i in near) { var d = Flat(ways[i]) - w; own += d.LengthSquared(); with += Vector2.Dot(Flat(points[i] - spot) - p, d); }
        if(own / near.Count < .035f) return null;                // (flat, near enough)
        var thick = with / own;
        if(thick is < .032f or > .16f) return null;
        var middle = p - w * thick;
        foreach(var i in near) { var d = (Flat(points[i] - spot) - middle).Length() - thick; off += d * d; }
        if(MathF.Sqrt(off / near.Count) > .005f) return null;
        var at = spot + a * middle.X + b * middle.Y;             // (its middle, level with the spot)
        var out_ = SafeNormal(spot - at - axis * Vector3.Dot(spot - at, axis), ways[near[0]]);
        var on = at + out_ * thick;
        var round = LeanRoom.Empty(LeanRoom.Round);
        var faces = LeanRoom.Empty(LeanRoom.Faces);
        var steps = (int)MathF.Ceiling(MathF.Tau * thick / .012f);
        for(var i = 0; i < steps; i++) {
            var (s, c) = MathF.SinCos(i * MathF.Tau / steps);
            var n = a * c + b * s;
            for(var k = -13; k <= 13; k++) if(at + n * thick + axis * (k * .012f) is var q && Vector3.Distance(q, on) < .24f) { round.Add(q); faces.Add(n); }
        }
        return new LeanSpot(on, out_, round.ToArray(), faces.ToArray()) { Seen = spot, Post = axis };
    }

    /// <summary>Something flat, as far as a hand goes: where nothing round the spot's been seen.</summary>
    internal static (Vector3[] Points, Vector3[] Facing) LeanSheet(Vector3 at, Vector3 out_) {
        var a = SafeNormal(Vector3.Cross(out_, MathF.Abs(out_.X) < .8f ? Vector3.UnitX : Vector3.UnitY), Vector3.UnitZ);
        var b = Vector3.Cross(out_, a);
        var points = new Vector3[29 * 29];
        for(var i = 0; i < points.Length; i++) points[i] = at + a * ((i % 29 - 14) * .013f) + b * ((i / 29 - 14) * .013f);
        var facing = new Vector3[points.Length];
        Array.Fill(facing, out_);
        return (points, facing);
    }

    /// <summary>A bar there, thin enough for a hand to go round: what's as near as the spot is a narrow band.</summary>
    private static LeanSpot? LeanBar(Vector3?[] places, Vector3 spot, Vector3 eye) {
        var look = SafeNormal(spot - eye, Vector3.UnitZ);
        var on = LeanRoom.Empty(LeanRoom.On);
        var middle = Vector3.Zero;
        var deeper_ = LeanRoom.Empty(LeanRoom.Deeper);
        foreach(var place in places) if(place is { } p && Vector3.Distance(p, spot) is < .17f and var off) {
            var deeper = MathF.Abs(Vector3.Dot(p - spot, look));
            if(deeper < .07f) { if(off < .12f) { on.Add(p); middle += p; } } else if(deeper < .11f) deeper_.Add(p);
        }
        if(on.Count < 16) return null;
        middle /= on.Count;
        // (its long way, by going at it again and again)
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach(var p in on) { var o = p - middle; xx += o.X * o.X; xy += o.X * o.Y; xz += o.X * o.Z; yy += o.Y * o.Y; yz += o.Y * o.Z; zz += o.Z * o.Z; }
        var along = Vector3.Normalize(xx >= yy && xx >= zz ? new Vector3(xx, xy, xz) : yy >= zz ? new Vector3(xy, yy, yz) : new Vector3(xz, yz, zz));
        for(var i = 0; i < 24; i++) along = SafeNormal(new Vector3(xx * along.X + xy * along.Y + xz * along.Z, xy * along.X + yy * along.Y + yz * along.Z, xz * along.X + yz * along.Y + zz * along.Z), along);
        if(MathF.Abs(Vector3.Dot(along, look)) > .85f) return null;       // (seen from its end)
        var across = Vector3.Normalize(Vector3.Cross(along, look));
        var ahead = Vector3.Cross(across, along);
        if(Vector3.Dot(ahead, look) < 0) ahead = -ahead;
        // (how far each is that way, in order)
        static Span<float> Along(ref float[] kept, List<Vector3> on, Vector3 from, Vector3 way, bool either = false) {
            if(kept.Length < on.Count) kept = new float[Math.Max(on.Count, 1024)];
            var far = kept.AsSpan(0, on.Count);
            for(var i = 0; i < far.Length; i++) { var d = Vector3.Dot(on[i] - from, way); far[i] = either ? MathF.Abs(d) : d; }
            far.Sort();
            return far;
        }
        var wide = Along(ref LeanRoom.Wide, on, spot, across);
        var longs = Along(ref LeanRoom.Long, on, spot, along);
        var deep = Along(ref LeanRoom.Deep, on, spot, ahead);
        static float At(ReadOnlySpan<float> v, float share) => v[(int)(share * (v.Length - 1))];
        float width = At(wide, .97f) - At(wide, .03f), length = At(longs, .97f) - At(longs, .03f);
        if(width > .070f || length < .13f || length < 2.2f * width) return null;
        // (a table going on away from you isn't one: a bar goes on along itself only. Looked at from low down, so much of it as is about that far off is
        // as narrow as a rail - but what's next to it goes on level with it)
        var across_ = SafeNormal(across - along * Vector3.Dot(across, along), across);
        Vector3 Spread(Vector3 v) { v -= along * Vector3.Dot(v, along); var w = new Vector3(xx * v.X + xy * v.Y + xz * v.Z, xy * v.X + yy * v.Y + yz * v.Z, xz * v.X + yz * v.Y + zz * v.Z); return w - along * Vector3.Dot(w, along); }
        for(var i = 0; i < 24; i++) across_ = SafeNormal(Spread(across_), across_);
        var level = Vector3.Cross(along, across_);
        var half = At(Along(ref LeanRoom.Half, on, middle, across_, true), .97f);
        var goesOn = 0;
        foreach(var place in places) if(place is { } p && Vector3.Distance(p, spot) < .19f && p - middle is var o && MathF.Abs(Vector3.Dot(o, along)) < .10f && MathF.Abs(Vector3.Dot(o, across_)) - half is > .003f and < .055f and var past && MathF.Abs(Vector3.Dot(o, level)) < .006f + .12f * past) goesOn++;
        if(goesOn > Math.Max(3, on.Count / 14)) return null;
        var mid = (At(wide, .97f) + At(wide, .03f)) / 2;
        if(deeper_.Count(p => MathF.Abs(Vector3.Dot(p - spot, across) - mid) > width / 2 + .012f) > on.Count / 16) return null;
        // (its edges are between one place that's seen and the next: as wide as so many of them take up)
        int side = (int)MathF.Sqrt(places.Length), seen = on.Count(p => MathF.Abs(Vector3.Dot(p - spot, along)) < .08f);
        float Apart(int by) {
            var all = new List<float>();
            for(var i = 0; i < places.Length - by; i++) if((by > 1 || (i + 1) % side != 0) && places[i] is { } a && places[i + by] is { } b && Vector3.Distance(a, spot) < .10f && b - a is var o && MathF.Abs(Vector3.Dot(o, look)) < .012f) all.Add((o - look * Vector3.Dot(o, look)).Length());
            all.Sort();
            return all.Count == 0 ? 0 : all[all.Count / 2];
        }
        var takes = seen * Apart(1) * Apart(side) / (.16f * MathF.Sqrt(MathF.Max(.05f, 1 - MathF.Pow(Vector3.Dot(along, look), 2))));
        var thick = Math.Clamp((takes > width * .85f && takes < width * 1.5f ? takes : width / .94f) / 2, .008f, .034f);
        // (a top seen from its edge's a thin strip too, but it goes a long way in: a bar's no deeper than it's thick)
        if(At(deep, .92f) - At(deep, .06f) > thick * 1.25f + .010f) return null;
        if(places.Count(place => place is { } p && Vector3.Dot(p - spot, ahead) is < -.02f and > -.40f and var before && MathF.Abs(Vector3.Dot(p - spot, along)) < .10f && MathF.Abs(Vector3.Dot(p - spot, across) - mid) < width / 2 + .010f - before * .20f) > Math.Max(4, on.Count / 10)) return null;
        // (the middle of it: across, between its edges; in, as far as it's thick)
        return new LeanSpot(spot + across * mid + ahead * (At(deep, .06f) + thick), -ahead, Array.Empty<Vector3>(), Array.Empty<Vector3>(), thick, along);
    }

    /// <summary>...through a camera that's there, looking so. (uv: over the screen, from its top left)</summary>
    internal static bool ViewRay(Vector2 uv, Vector3 camera, Matrix4x4 m, out Vector3 way) {
        way = default;
        if(!Matrix4x4.Invert(Matrix4x4.CreateTranslation(camera) * m, out var back)) return false;
        var p = Vector4.Transform(new Vector4(uv.X * 2 - 1, 1 - uv.Y * 2, .5f, 1), back);
        way = new Vector3(p.X, p.Y, p.Z) / p.W;
        if(Vector3.Dot(way, new Vector3(m.M14, m.M24, m.M34)) < 0) way = -way;
        way = SafeNormal(way, Vector3.UnitZ);
        return float.IsFinite(way.LengthSquared());
    }

    internal static Vector3 LeanDragged(Vector3 was, Vector3 at, Vector3 out_, Vector3 camera, Vector3 way) {
        var down = Vector3.Dot(way, out_);
        // (looked at too flat, or off the end of it: as far off as it was)
        if(down < -.08f && camera + way * (Vector3.Dot(at - camera, out_) / down) is var to && Vector3.Distance(to, was) < .4f && Vector3.Dot(to - camera, way) > 0) return to;
        return camera + way * Vector3.Distance(camera, was);
    }

    private const float LeanCube = .03f;
    internal static (int, int, int) LeanCubeOf(Vector3 p) => ((int)MathF.Floor(p.X / LeanCube), (int)MathF.Floor(p.Y / LeanCube), (int)MathF.Floor(p.Z / LeanCube));
    /// <summary>It's there: seen so before your hand was on it. (Not past its edge.)</summary>
    internal static bool LeanKnown(HashSet<(int, int, int)> known, Vector3 p) {
        var (x, y, z) = LeanCubeOf(p);
        for(var i = -1; i <= 1; i++) for(var j = -1; j <= 1; j++) for(var k = -1; k <= 1; k++) if(known.Contains((x + i, y + j, z + k)) && (i == 0 ? 0 : 1) + (j == 0 ? 0 : 1) + (k == 0 ? 0 : 1) <= 2) return true;
        return false;
    }

    /// <summary>How thick someone is round a bone: near enough for what's theirs and what isn't.</summary>
    internal static float LeanFlesh(string bone) => bone switch {
        _ when bone.StartsWith("j_f_", StringComparison.Ordinal) || bone.StartsWith("n_f", StringComparison.Ordinal) || bone.StartsWith("j_ago", StringComparison.Ordinal) || bone.StartsWith("j_mimi", StringComparison.Ordinal) => 0,
        _ when bone.StartsWith("j_te", StringComparison.Ordinal) => .034f,
        _ when bone.Contains("hito", StringComparison.Ordinal) || bone.Contains("naka", StringComparison.Ordinal) || bone.Contains("kusu", StringComparison.Ordinal) || bone.Contains("_ko_", StringComparison.Ordinal) || bone.Contains("oya", StringComparison.Ordinal) => .019f,
        _ when bone.StartsWith("j_ude_b", StringComparison.Ordinal) || bone.StartsWith("n_h", StringComparison.Ordinal) => .055f,
        _ when bone.StartsWith("j_ude", StringComparison.Ordinal) || bone.StartsWith("j_sako", StringComparison.Ordinal) => .075f,
        _ when bone.StartsWith("j_asi_a", StringComparison.Ordinal) => .12f,
        _ when bone.StartsWith("j_asi", StringComparison.Ordinal) => .075f,
        _ when bone.StartsWith("j_sebo", StringComparison.Ordinal) || bone.StartsWith("j_kosi", StringComparison.Ordinal) || bone.StartsWith("n_hara", StringComparison.Ordinal) => .16f,
        _ when bone.StartsWith("j_mune", StringComparison.Ordinal) => .10f,
        _ when bone.StartsWith("j_ka", StringComparison.Ordinal) || bone.StartsWith("j_ku", StringComparison.Ordinal) => .13f,
        _ => .05f,
    };

    /// <summary>Do two looks see the same: each place within what a look wavers by itself, but for a few at something's edge.</summary>
    internal static bool LeanAlike(Vector3?[] now, Vector3?[] was, Vector3 eye) {
        if(now.Length != was.Length) return false;
        var others = 0;
        for(var i = 0; i < now.Length; i++)
            if((now[i] is { } a && was[i] is { } b ? !LeanClose(a, b, eye) : now[i].HasValue != was[i].HasValue) && ++others > now.Length / 32) return false;
        return true;
    }
    // (half a centimetre from where the camera mostly is: a pixel or two)
    private static bool LeanClose(Vector3 a, Vector3 b, Vector3 eye) => Vector3.Distance(a, b) <= .002f + .001f * Vector3.Distance(a, eye);
    /// <summary>...and two spots: a hand planned for the one lies as well on the other.</summary>
    internal static bool LeanSame(LeanSpot a, LeanSpot b, Vector3 eye) => ReferenceEquals(a, b) || LeanClose(a.At, b.At, eye) && Vector3.Dot(a.Out, b.Out) > .9995f &&
        MathF.Abs(a.Thick - b.Thick) < .001f && MathF.Abs(a.Keep - b.Keep) < .05f && (a.Thick <= 0 || MathF.Abs(Vector3.Dot(a.Along, b.Along)) > .9995f);

    /// <summary>...decided: with skin right under the mouse it's the body, unless something's in front of it. Next to it: the body to a good way off (up close
    /// its points are that far apart themselves) and till the mouse has stayed there, and back on it only nearer - not on and off along its edge.</summary>
    /// <param name="off">As beside (pixels), but metres.</param>
    internal static bool LeanTakes(bool was, bool known, bool body, bool before, float beside, float off, float under, float wide, ref long since, long now) {
        if(!known) return was && beside > under;
        if(before && !body) return true;
        if(body || off < LeanBeside || beside <= MathF.Max(under, wide * (was ? .5f : .75f))) { since = 0; return false; }
        if(since == 0) since = now;
        return was || now - since >= LeanBesideFor;
    }
    private const float LeanBeside = .03f;
    private const long LeanBesideFor = 120;

    /// <summary>What a look saw where the mouse points now. Null: it's not in it.</summary>
    internal static Vector3? LeanSeenAt(DepthPatch seen, Vector3 camera, Vector3 way) {
        const int side = DepthProbe.Side;
        var (best, x, y) = (.9f, -1, -1);
        for(var j = 0; j < side; j++) for(var i = 0; i < side; i++)
            if(seen[i, j] is { } p && Vector3.Dot(Vector3.Normalize(p - camera), way) is var near && near > best) (best, x, y) = (near, i, j);
        if(x < 0) return null;
        // (no further from it than one place is from the next)
        var (at, apart) = (seen[x, y]!.Value, .003f);
        foreach(var (i, j) in new[] { (x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1) })
            if(i >= 0 && j >= 0 && i < side && j < side && seen[i, j] is { } next) apart = MathF.Max(apart, Vector3.Distance(Vector3.Normalize(next - camera), Vector3.Normalize(at - camera)));
        return Vector3.Distance(Vector3.Normalize(at - camera), way) <= apart * 1.1f ? at : null;
    }
}
