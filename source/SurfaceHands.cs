using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Aftertouch.Render;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;
using ConditionFlag = Dalamud.Game.ClientState.Conditions.ConditionFlag;
using static GrabbySlappy.LeanFingers;
using static GrabbySlappy.LeanSpots;

namespace GrabbySlappy;

/// <summary>What's under the mouse: a spot, its facing, and what's round it. Points: the world's.
/// Thick: it's a bar (a rail, a pole, the back of a chair), half that thick, along Along - and At its middle.</summary>
internal sealed record LeanSpot(Vector3 At, Vector3 Out, Vector3[] Points, Vector3[] Facing, float Thick = 0, Vector3 Along = default) { public bool Upright { get; init; } public Vector3 Seen { get; init; } = At; public float Keep { get; init; }
    public Vector3[] Real { get; init; } = Array.Empty<Vector3>();   // (what's seen of it, your own hand and what's behind that left out)
    public Vector3 Post { get; init; }                       // (too thick to go round, a lamp post, a trunk: the way that goes)
    public bool Wall => Thick <= 0 && MathF.Abs(Out.Y) <= .5f;
    public bool Pole => Thick > 0 && !Upright && MathF.Abs(Along.Y) > .6f || MathF.Abs(Post.Y) > .6f;
}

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

internal static class LeanFingers {
    internal const int LeanBends = 13;
    internal const float LeanAlong = .72f;                        // (where a palm's middle is: along the hand, in its own lengths)
    private static readonly float[] fan = { 0, 6, 1.5f, -3, -8 };
    internal static ReadOnlySpan<float> LeanFan => fan;

    internal static (Vector3 First, Vector3 Second) LeanThumb(float rise) {
        var (s, c) = MathF.SinCos(rise * MathF.PI / 180);
        return (new Vector3(.70f * c, s, .714f * c), new Vector3(.86f * c, s, .51f * c));
    }

    internal static void LeanShape(float[] shape, RpHandForm hand, float[] bends) {
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, bends[f * 3 - 2], bends[f * 3 - 1], bends[f * 3], LeanFan[f]);
        var (one, two) = LeanThumb(bends[0]);
        RpSetThumb(shape, hand, one, two, Vector3.UnitY);
    }

    // ---- how a hand lies on it

    /// <summary>How a hand lies on what's flat: the ball of the thumb, the knuckles and the little finger's side on it, the hollow of the palm off it. High: the
    /// wrist's middle off it (its own lengths); Dips: the fingers' end so much lower, Rolls: the thumb's side so much higher (radians).</summary>
    internal readonly record struct LeanSole(float High, float Dips, float Rolls);
    private const float LeanGives = .03f;                        // (how far skin gives, in palm lengths: a couple of millimetres)

    /// <summary>...worked out from what's lowest under it: places on its palm's skin (x along the fingers, y out of the palm, z to the thumb).</summary>
    internal static LeanSole LeanSoleOf(IReadOnlyList<Vector3> under) {
        var best = new LeanSole(.26f, .1f, .1f);
        var least = float.MaxValue;
        // (what should be on it: the knuckles, the little finger's side. As near as they get, tilted no more than looks right)
        for(var dips = 0; dips <= 9; dips++) for(var rolls = 0; rolls <= 11; rolls++) {
            float a = dips * MathF.PI / 180, b = rolls * MathF.PI / 180;
            var way = Vector3.Normalize(new Vector3(MathF.Sin(a), MathF.Cos(a) * MathF.Cos(b), -MathF.Sin(b)));
            float high = 0, knuckles = 0, edge = 0;
            foreach(var p in under) {
                var deep = Vector3.Dot(p, way);
                high = MathF.Max(high, deep);
                if(p.X > .75f) knuckles = MathF.Max(knuckles, deep);
                if(p.Z < -.12f) edge = MathF.Max(edge, deep);
            }
            var cost = high + .8f * (high - knuckles) + .5f * (high - edge) + .35f * (a + b);
            if(cost < least) (least, best) = (cost, new(high - LeanGives, a, b));
        }
        return best with { High = Math.Clamp(best.High, .10f, .50f) };
    }

    /// <summary>What's under a hand by its bones, its skin not known: the ball of the thumb, the heel, the knuckles.</summary>
    internal static List<Vector3> LeanUnderOf(RpHandForm hand) {
        var under = new List<Vector3> { new(.08f, .20f, 0), new(.14f, .20f, -.20f), new(.12f, .20f, .12f) };
        var (thumb, _) = LeanThumb(0);
        for(var i = 0; i < 3; i++) under.Add(hand.Root[0] + thumb * (hand.Part[0, 0] * i * .25f) + Vector3.UnitY * .07f);
        for(var f = 1; f < 5; f++) under.Add(hand.Root[f] + Vector3.UnitY * RpHandForm.Skin * 1.15f);
        return under;
    }

    /// <summary>The hand for a spot: its wrist off the shoulder, its fingers, its palm - the arm's own frame, the world's metres.</summary>
    internal static (Vector3 Wrist, Vector3 Fingers, Vector3 Palm) LeanWrist(Vector3 spot, Vector3 out_, Vector3 fingers, float knuckles, in LeanSole sole) {
        var n = SafeNormal(-out_, Vector3.UnitZ);
        var f = SafeNormal(fingers - n * Vector3.Dot(fingers, n), SafeNormal(Vector3.Cross(n, Vector3.UnitX), Vector3.UnitY));
        var thumb = Vector3.Cross(n, f);
        var way = f * MathF.Cos(sole.Dips) + n * MathF.Sin(sole.Dips);
        var side = thumb * MathF.Cos(sole.Rolls) - n * MathF.Sin(sole.Rolls);
        return (spot - (f * LeanAlong + n * sole.High) * knuckles, way, SafeNormal(Vector3.Cross(way, side), n));
    }
}

internal static partial class GripWork {
    internal static RpHow LeanRoundHow(float thick) => new(RpHoldKind.Wrap, MathF.Round(thick * 500) / 500, Second: true);
}

// A hand on whatever's there: a wall, a table, its edge, a rail. Taken hold of as a body is - the grab key and the hand's button, dragged along,
// kept by the hand lock. Where: by what's seen under the mouse (the scene's depth: RpSurface.cs), the game's collision only where that says
// nothing. The arm's the props' (RpProps.cs); each finger's closed till it touches what's under it.
internal sealed class LeanHand {
    private static readonly float[] LeanFlat = { 4, 2, 8, 12, 1, 7, 11, 2, 9, 13, 4, 12, 18 };
    private static readonly float[] LeanLoose = { 10, 14, 36, 50, 15, 38, 52, 17, 42, 57, 20, 47, 64 };
    internal static float[] Flat() => (float[])LeanFlat.Clone();
    internal static float[] Loose() => (float[])LeanLoose.Clone();

    // The palm on it, which way the surface faces, which way the fingers go.
    // A bar's: its middle, and which way round it the hand is.
    internal Vector3 At { get; private set; }
    internal Vector3 Out { get; private set; }
    internal Vector3 Fingers { get; private set; }
    internal float Thick { get; private set; }                   // (a bar: half as thick as it is)
    internal Vector3 Along { get; private set; }
    internal Vector3 Wrist { get; private set; }                 // (the world's: its wrist, its fingers' way, its palm's)
    internal Vector3 HandWay { get; private set; }
    internal Vector3 PalmWay { get; private set; }
    private float[] Bends = Flat();                              // (the thumb's rise, then each finger's three: LeanFingers)
    internal ReadOnlySpan<float> FingerBends => Bends;
    private readonly float[] shape = new float[84];
    internal bool Wall => Thick <= 0 && MathF.Abs(Out.Y) <= .5f;   // (upright, and nothing to go over)
    internal bool Pole { get; private set; }                     // (the knees go either side of it)
    internal long Bar { get; init; }                             // (round a glass that stands there: RpAtTheBar.cs)
    internal bool Theirs { get; init; }
    internal float Level { get; private set; }                   // (a pair's: how far bent over it)
    private LeanSaid? said;

    internal float Turn { get; private set; }
    internal float Short { get; private set; }
    internal float Cost { get; private set; }
    internal float Swing { get; private set; }                   // (the elbow, clear of what it lies on)
    internal float Elbow { get; private set; }                   // (...as it's been put by hand: 0 by itself)
    internal float Keep { get; private set; }                    // (how far off it the hips stay, going up to it: SurfaceBody.cs)
    private Vector3 keepFor;                                     // (the spot its Keep was seen for)
    internal float Edge { get; private set; } = -1;              // (how far it goes on towards you from there; below 0: not known)
    private readonly HashSet<(int, int, int)> known = new();     // (where it's been seen to be, in little cubes: your hand may be in the way of it now)

    internal Vector3 Home { get; private set; }                  // (where it was put, slid along with you since: SurfaceBody.cs)
    internal Vector3 Stands => Home == Vector3.Zero ? At : Home;   // (...what they stand off goes by that)
    internal Vector3 Way { get; private set; }                   // (which way it is from them, level)
    private Vector3 wayFor;                                      // (for which spot)
    private bool stood;
    internal long SlidAt { get; private set; }

    internal bool Shown { get; private set; }
    internal Vector3 ShownAt { get; private set; }               // (eased)
    internal Vector3 ShownOut { get; private set; }
    internal Vector3 ShownFingers { get; private set; }
    internal Vector3 ShownAlong { get; private set; }
    private readonly float[] shownBends = new float[LeanBends];
    internal Vector3 LeftAt { get; private set; }                // (where it came from: round the corner between, not through it)
    internal Vector3 LeftOut { get; private set; }
    internal bool Going { get; private set; }
    private float farFor, goneFor;
    private (Vector3 At, Vector3 Off)? loose;                     // (let go of: the wrist off the shoulder then, the way off what it was on - the chest's)

    internal static LeanHand Plan(LeanSpot spot, float turn) => new() { Turn = turn, At = spot.At, Out = spot.Out, Keep = spot.Keep, Pole = spot.Pole };

    internal void Round(float thick, (Vector3 Along, Vector3 Side, float Short, float Cost) grip) =>
        (Fingers, Along, Thick, Short, Cost) = (grip.Side, grip.Along, thick, grip.Short, grip.Cost);

    internal void Across((Vector3 Way, float Short, float Cost, float Back) reach) {
        (Fingers, Short, Cost) = (reach.Way, reach.Short, reach.Cost);
        At -= reach.Way * reach.Back;
    }

    internal void Aim(Vector3 wrist, Vector3 fingers, Vector3 palm, float[]? bends) {
        (Wrist, HandWay, PalmWay) = (wrist, fingers, palm);
        if(bends != null) Bends = bends;
    }

    internal void AllowForReach(float lacks) => Short = MathF.Max(Short, lacks);
    internal void OnFarSide() => Short += .3f;
    internal void AddCost(float cost) => Cost += cost;

    internal bool Heard(LeanSaid words) => ReferenceEquals(said, words);
    internal void FromPair(LeanSaid words, Vector3 at, bool pole) {
        said = words;
        (At, Out, Fingers, Bends, Thick, Along) = (at, words.Out, words.Fingers, words.Bends, words.Thick, words.Along);
        (Keep, Level, Pole, Wrist, Elbow) = (words.Keep, words.Level, pole, Vector3.Zero, words.Elbow);
    }
    internal void LocateWrist(Vector3 wrist) => Wrist = wrist;

    internal void Take(LeanHand plan, LeanSpot spot) {
        // (over to another side of it: from here)
        if(Shown && (Vector3.Dot(Out, plan.Out) < .9f || LeftOut == Vector3.Zero)) (LeftAt, LeftOut) = (ShownAt, ShownOut);
        (At, Out, Fingers, Bends, Thick, Along, Wrist, HandWay, PalmWay, Keep, Pole, Home) = (plan.At, plan.Out, plan.Fingers, plan.Bends, plan.Thick, plan.Along, plan.Wrist, plan.HandWay, plan.PalmWay, plan.Keep, plan.Pole, plan.At);
        if(known.Count > 6000) known.Clear();
        foreach(var p in spot.Real) if(Vector3.Distance(p, spot.At) < .35f) known.Add(LeanCubeOf(p));
        Edge = -1;
    }

    // (how far it goes on towards you)
    internal bool HasSurface => known.Count > 0;
    internal bool Knows(Vector3 point) => LeanKnown(known, point);
    internal void FindEdge(Vector3 rootAt) {
        var near = SafeNormal(new Vector3(rootAt.X - At.X, 0, rootAt.Z - At.Z), Vector3.UnitZ);
        Edge = 0;
        while(Edge < .7f && Knows(At + near * (Edge + .02f))) Edge += .02f;
    }

    internal void ResetTurn() => Turn = 0;
    internal void TurnWheel(float wheel, int side) => Turn = Math.Clamp(Turn - wheel * 12 * MathF.PI / 180 * (side == 0 ? 1 : -1), -2, 2);
    internal void PutElbow(float swing) => Elbow = swing;
    internal void SwingBy(float by) => Swing += by;

    // (its front's where it was: slid nearer to you, there's less of it between)
    internal bool TrackKeep(Vector3 at) {
        if(keepFor == Vector3.Zero) keepFor = At;
        var again = Vector3.Distance(at, keepFor) > .25f;
        if(again) keepFor = at;
        return again;
    }

    internal bool NeedsWay => Way == Vector3.Zero || Vector3.DistanceSquared(wayFor, Stands) > .09f;
    internal void Face(Vector3 way) => (Way, wayFor) = (way, Stands);
    internal bool MarkStood() {
        if(stood) return false;
        stood = true;
        return true;
    }

    internal void RememberHome() { if(Home == Vector3.Zero) Home = At; }
    internal void SlideBy(Vector3 by) => (At, Wrist, SlidAt) = (At + by, Wrist + by, Environment.TickCount64);
    internal void BackHome() { Wrist += Home - At; At = Home; }

    internal float EaseOnto(float dt) {
        if(!Shown) {
            // (from a little off it, onto it)
            (ShownAt, ShownOut, ShownFingers, ShownAlong, Shown) = (At + Out * .07f, Out, Fingers, Along, true);
            LeanLoose.CopyTo(shownBends, 0);
        }
        var far = Vector3.Distance(At, ShownAt);
        ShownAt = Vector3.Lerp(ShownAt, At, MathF.Min(1 - MathF.Exp(-dt * 11), 2.2f * dt / MathF.Max(far, 1e-5f)));
        var turns = 1 - MathF.Exp(-dt * 10);
        ShownOut = SafeNormal(Vector3.Lerp(ShownOut, Out, turns), Out);
        ShownFingers = SafeNormal(Vector3.Lerp(ShownFingers, Fingers, turns), Fingers);
        ShownAlong = ShownAlong == Vector3.Zero ? Along : SafeNormal(Vector3.Lerp(ShownAlong, Along, turns), Along);
        // (the fingers last, as it lands)
        var closes = 1 - MathF.Exp(-dt * (far > .05f ? 4 : 13));
        for(var i = 0; i < LeanBends; i++) shownBends[i] += (Bends[i] - shownBends[i]) * closes;
        return far;
    }

    internal RpGripped PalmHold() => new(new RpHow(RpHoldKind.Palm, 0), shape, new Vector3(LeanAlong, .15f, 0), Vector3.UnitY, Vector3.UnitX);
    internal void ShapeShown(RpHandForm form) => LeanShape(shape, form, shownBends);
    internal float[] PreviewShape(RpHandForm form) {
        if(Thick <= 0) LeanShape(shape, form, Bends);
        return shape;
    }

    internal void OutOfReach(bool far, float dt) {
        farFor = far ? farFor + dt : 0;
        if(farFor > .25f) LetGo();
    }
    internal void LetGo() => Going = true;
    internal bool FadeOut(float dt) => (goneFor += dt) > 1.2f;
    internal void Resume() => (Going, goneFor, farFor) = (false, 0, 0);
    internal void PutBack(bool fromBeside) {
        Resume();
        ForgetLift();
        if(fromBeside) Shown = false;
    }

    internal void ForgetLift() => loose = null;

    // (off the surface first, then with them as they turn away)
    internal Vector3 Lifted(Vector3 wrist, Quaternion frame, float weight, float length) {
        loose ??= (wrist, Vector3.Transform(ShownOut, Quaternion.Inverse(frame)));
        return loose.Value.At + loose.Value.Off * (.07f * SmoothStep(1 - weight) / length);
    }
}

internal sealed record LeanSaid(int Side, Vector3 At, Vector3 Out, Vector3 Fingers, float[] Bends, float Thick = 0, Vector3 Along = default, float Keep = 0, float Level = 0, float Elbow = 0);

internal sealed class Leans(MouseOwner mouseOwner, Func<IGameObject?> selfActor) {
    private readonly Dictionary<(nint Who, int Side), LeanHand> resting = new();
    private nint leanMe;

    internal IGameObject? Self => selfActor();
    /// <summary>Whose hand the mouse slides along something: yours or an actor's (0: none), and which.</summary>
    internal nint Slid => mouseOwner.Who(MouseOwner.Kind.Lean);
    internal int LeanSide() => mouseOwner.Side(MouseOwner.Kind.Lean);
    internal bool Any => resting.Count > 0;
    internal LeanHand? At(nint who, int side) => resting.GetValueOrDefault((who, side));
    internal bool Rests(nint who, int side) => At(who, side) is { Going: false };
    internal void Rest(nint who, int side, LeanHand hand) => resting[(who, side)] = hand;
    internal void Forget(nint who, int side) => resting.Remove((who, side));
    internal void Clear() => resting.Clear();
    internal Dictionary<(nint Who, int Side), LeanHand>.KeyCollection Keys => resting.Keys;
    public Dictionary<(nint Who, int Side), LeanHand>.Enumerator GetEnumerator() => resting.GetEnumerator();
    internal void Owners(HashSet<nint> owners) { foreach(var key in resting.Keys) owners.Add(key.Who); }

    /// <summary>Which of someone's hands are on something: 1 the left, 2 the right.</summary>
    internal int ArmsOf(nint who) => (Rests(who, 0) ? 1 : 0) | (Rests(who, 1) ? 2 : 0);

    /// <summary>Those that rest on nothing first: a hand for something.</summary>
    internal IEnumerable<int> HandsBy(nint me) {
        var first = Rests(me, 1) && !Rests(me, 0) ? 0 : 1;
        yield return first;
        yield return 1 - first;
    }

    internal void Follow(nint mine) {
        // (GPose: your own copy there has them on now)
        if(mine != 0 && leanMe != 0 && mine != leanMe) {
            for(var side = 0; side < 2; side++) if(resting.Remove((leanMe, side), out var its)) resting[(mine, side)] = its;
            mouseOwner.Follow(MouseOwner.Kind.Lean, leanMe, mine);
        }
        if(mine != 0) leanMe = mine;
    }

    /// <summary>Yours let go of.</summary>
    internal void LetGo() {
        if(Self is not { } me) return;
        for(var side = 0; side < 2; side++) if(resting.TryGetValue((me.Address, side), out var lean)) lean.LetGo();
        mouseOwner.End(MouseOwner.Kind.Lean);
    }

    // Letting go of the handle leaves it there. Taken by the hand's own button it goes, whatever ended that - but an actor's stays
    // where it was put.
    internal void LeanReleased(MouseOwner.Handle up, bool handLock) {
        if(up.Kind == MouseOwner.Kind.Lean && !handLock && up.Who == leanMe && At(up.Who, up.Side) is { } lean) lean.LetGo();
    }

    // ---- what pairs are told ("hso"): which hand, where off your own spot, its facing, the fingers' way, their bends

    internal string LeanState(float level) {
        if(resting.Count == 0 || Self is not { } me || !Root(me.Address, out var at, out _, out _)) return string.Empty;
        StringBuilder? text = null;
        for(var side = 0; side < 2; side++) {
            if(!resting.TryGetValue((me.Address, side), out var lean) || lean.Going) continue;
            text = text == null ? new StringBuilder(",\"hso\":[") : text.Append(',');
            var off = lean.At - at;
            text.Append(CultureInfo.InvariantCulture, $"[{side},{off.X:0.###},{off.Y:0.###},{off.Z:0.###},{lean.Out.X:0.##},{lean.Out.Y:0.##},{lean.Out.Z:0.##},{lean.Fingers.X:0.##},{lean.Fingers.Y:0.##},{lean.Fingers.Z:0.##}");
            foreach(var bend in lean.FingerBends) text.Append(CultureInfo.InvariantCulture, $",{bend:0}");
            text.Append(CultureInfo.InvariantCulture, $",{Math.Clamp(lean.Keep + Vector3.Dot(lean.At - lean.Stands, lean.Way), .05f, 3):0.##},{level:0.##}");
            if(lean.Thick > 0) text.Append(CultureInfo.InvariantCulture, $",{lean.Thick:0.###},{lean.Along.X:0.##},{lean.Along.Y:0.##},{lean.Along.Z:0.##}");
            // (its elbow, put by hand: last of all, an older plugin doesn't look there)
            if(lean.Elbow != 0) text.Append(CultureInfo.InvariantCulture, $",{lean.Elbow:0.##}");
            text.Append(']');
        }
        return text == null ? string.Empty : text.Append(']').ToString();
    }

    internal static LeanSaid[] ReadLeans(JsonElement d) {
        if(!d.TryGetProperty("hso", out var list) || list.ValueKind != JsonValueKind.Array) return Array.Empty<LeanSaid>();
        var all = new List<LeanSaid>();
        foreach(var one in list.EnumerateArray()) {
            if(all.Count == 2) break;
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() < 12 + LeanBends || !one[0].NumInt32(out var side) || side is not (0 or 1)) continue;
            var v = new float[9 + LeanBends];
            var good = true;
            for(var i = 0; i < v.Length && good; i++) good = one[i + 1].NumSingle(out v[i]) && float.IsFinite(v[i]);
            Vector3 at = new(v[0], v[1], v[2]), out_ = new(v[3], v[4], v[5]), fingers = new(v[6], v[7], v[8]);
            if(!good || at.Length() > 4 || out_.Length() is < .5f or > 1.5f || fingers.Length() is < .5f or > 1.5f) continue;
            var bends = v[9..];
            var keep = one[10 + LeanBends].NumSingle(out var said) && float.IsFinite(said) ? Math.Clamp(said, 0, 3) : 0;
            var level = one[11 + LeanBends].NumSingle(out var over) && float.IsFinite(over) ? Math.Clamp(over, 0, Crouching.Top) : 0;
            for(var i = 0; i < bends.Length; i++) bends[i] = Math.Clamp(bends[i], -30, 140);
            var bar = new float[4];
            var round = one.GetArrayLength() >= 16 + LeanBends;
            for(var i = 0; i < 4 && round; i++) round = one[12 + LeanBends + i].NumSingle(out bar[i]) && float.IsFinite(bar[i]);
            var along = new Vector3(bar[1], bar[2], bar[3]);
            round = round && bar[0] is > .004f and < .05f && along.Length() is > .5f and < 1.5f;
            all.Add(new LeanSaid(side, at, Vector3.Normalize(out_), Vector3.Normalize(fingers), bends, round ? bar[0] : 0, round ? Vector3.Normalize(along) : default, keep, level, one.GetArrayLength() is var n && n == (round ? 17 : 13) + LeanBends && one[n - 1].NumSingle(out var elbow) && float.IsFinite(elbow) ? Math.Clamp(elbow, -MathF.PI, MathF.PI) : 0));
        }
        return all.ToArray();
    }

    internal static void ReceiveLeans(RemotePlayer remote, JsonElement d) {
        var said = ReadLeans(d);
        // (the same as before: nothing to move for)
        if(remote.Standing.Leans is { } had && had.Length == said.Length && Enumerable.Range(0, had.Length).All(i => had[i].Side == said[i].Side && had[i].At == said[i].At && had[i].Out == said[i].Out && had[i].Fingers == said[i].Fingers && had[i].Thick == said[i].Thick && had[i].Along == said[i].Along && had[i].Keep == said[i].Keep && had[i].Level == said[i].Level && had[i].Elbow == said[i].Elbow && had[i].Bends.AsSpan().SequenceEqual(said[i].Bends))) return;
        remote.Standing.Leans = said;
    }
}

public sealed partial class Plugin {
    /// <summary>What a body that leans on them, or sways, is told of the rest (StandingBody).</summary>
    private unsafe StandingBody MakeStandingBody() => new(pairs.ByCode, leans, tipsiness, crouching, passedOut, scene, overlay, new() {
        Me = () => SelfActor()?.Address ?? 0, Pair = pairs.For, Leashed = leashes.LeashedBy, Busy = phoneBodies.CrowdBusy, Kissed = kissing.InPose, Carried = scene.InCarryPose,
        Phones = phoneBodies.InPhonePose, AtLips = propHands.RpAtLips, Holds = () => holds.HandBusy(0) || holds.HandBusy(1), Looks = () => Environment.TickCount64 - leanView.LastLook < 500, Slides = () => leans.Slid == (SelfActor()?.Address ?? 0) ? leans.LeanSide() : -1,
        Lies = (who, side) => propHands.RpArmOf(who, side) is { } arm && arm.Weight > .45f && arm.Type.StartsWith("lean", StringComparison.Ordinal),
        Leg = (who, side) => legHandles.LegWanted(who, side), LegsBack = () => legHandles.ResetPoses(), LegDragged = () => legHandles.FootDragged(), TakeStance = stances.Take,
        HeelsLift = stances.HeelsLiftModel, Skin = leanView.LeanSkinOf, Posed = kissBones.KissDone,
    }, () => RpClock);

    /// <summary>How far each finger closes before it's on something. points, facing: in the hand's own frame (x along the fingers, y out of the palm,
    /// z to the thumb), in palm lengths.</summary>
    internal static float[] LeanFingers(RpHandForm hand, Vector3[] points, Vector3[] facing) {
        if(points.Length < 12) return LeanHand.Flat();
        var bends = LeanHand.Loose();
        var near = new List<int>();
        // (seen: there's something to go by there)
        bool On(Vector3 at, out bool seen, float skin = RpHandForm.Skin) {
            seen = false;
            var best = -1;
            var least = .20f;
            foreach(var i in near) { var d = Vector3.DistanceSquared(points[i], at); if(d < least) (least, best) = (d, i); }
            if(best < 0) return false;
            var off = at - points[best];
            var up = Vector3.Dot(off, facing[best]);
            // (over a place that's seen: by its facing. Past the last of them: by how near it is)
            seen = least - up * up < .026f;
            return seen ? up < skin : least < skin * skin;
        }
        for(var f = 1; f < 5; f++) {
            var root = hand.Root[f];
            float reach = hand.Part[f, 0] + hand.Part[f, 1] + hand.Part[f, 2] + .25f, swing = LeanFan[f];
            near.Clear();
            for(var i = 0; i < points.Length; i++) if(MathF.Abs(points[i].Z - root.Z - MathF.Max(0, points[i].X - root.X) * MathF.Tan(swing * MathF.PI / 180)) < .42f && Vector3.DistanceSquared(points[i], root) < reach * reach) near.Add(i);
            var blind = false;                                   // (its tip's where nothing was seen: what's behind something - it doesn't go feeling about there)
            bool Touches(float a, float b, float c, int from) {
                for(var part = from; part < 3; part++) {
                    Vector3 one = RpFingerAt(hand, f, a, b, c, swing, part), two = RpFingerAt(hand, f, a, b, c, swing, part + 1);
                    for(var k = 1; k <= 3; k++) { if(On(Vector3.Lerp(one, two, k / 3f), out var seen)) return true; blind = !seen; }
                }
                return false;
            }
            // (from open, one joint after another, each till it's there)
            float first = -14, middle, last;
            var on = false;
            for(; first < 56; first += 2.5f) { if(Touches(first, first + 5, first + 8, 0)) { on = true; break; } if(blind && first > 16) break; }
            first = MathF.Max(first - 2.5f, -14);
            bool there = false, lost = false;                // (lost: past the last that's seen of it, it may go on: hardly bent)
            for(middle = first + 5; middle < first + 82; middle += 3) { if(Touches(first, middle, middle + (middle - first) * .4f, 1)) { there = true; break; } if(blind && middle > first + 14) { lost = true; break; } }
            middle = there ? MathF.Max(middle - 3, first + 2) : first + (lost ? 14 : 34);
            var tip = false;
            for(last = middle + 2; last < middle + 46; last += 4) { if(Touches(first, middle, last, 2)) { tip = true; break; } if(blind && last > middle + 6) { lost = true; break; } }
            last = tip ? MathF.Max(last - 4, middle) : middle + (lost ? 7 : 16);
            if(!on && !there && !tip && !lost) continue;                  // (nothing there: loose)
            (bends[f * 3 - 2], bends[f * 3 - 1], bends[f * 3]) = (first, middle, last);
        }
        near.Clear();
        for(var i = 0; i < points.Length; i++) if(Vector3.DistanceSquared(points[i], hand.Root[0]) < 1.6f) near.Add(i);
        for(var rise = -24f; rise <= 34; rise += 3) {
            var (one, two) = LeanThumb(rise);
            var knee = hand.Root[0] + one * hand.Part[0, 0];
            // (its ball lies on it anyway: by its end)
            if(!On(knee + two * hand.Part[0, 1] * .4f, out _, .07f) && !On(knee + two * hand.Part[0, 1], out _, .07f)) continue;
            bends[0] = MathF.Max(rise - 3, -24);
            break;
        }
        return bends;
    }

    /// <summary>(As it's posed) the elbow's way, turned up and out as far as keeps the forearm off what the hand lies on: a high bar's edge, a table you're
    /// low at. All in the body's own space.</summary>
    private Vector3 LeanElbow(nint who, int side, Body body, PoseView pose, Vector3 spot, Vector3 pole) {
        if(leans.At(who, side) is not { } lean || !Root(who, out var rootAt, out var rootTurn, out var rootScale) ||
           ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var collar)) return pole;
        var line = spot - now.Shoulder;
        var want = lean.Elbow;
        if(want == 0 && lean.Thick <= 0 && line.Length() > .01f && !lean.Going) {
            // The same lengths and fold as the arm about to be posed, after the collar has lifted.
            var hang = HangOf(now, collar);
            var placed = Ape.Posing.ArmPlacer.Bend(arm, hang, spot, pole, Quaternion.Identity);
            if(!placed.Found) return pole;
            // A hint nearly along the arm leaves the choice of side to APE. Swing from that side too.
            pole = SafeNormal(placed.Arm.Off, pole);
            float length = hang.Upper + hang.Fore, scale = MathF.Max(rootScale.Y, .05f);
            var back = Quaternion.Inverse(rootTurn);
            Vector3 on = Vector3.Transform(lean.At - rootAt, back) / rootScale, out_ = Vector3.Transform(lean.Out, back), way = Vector3.Transform(lean.Way, back);
            // (from its front edge on)
            var edge = MathF.Max(.02f, (lean.Keep - LeanClear * scale) / scale);
            float Into(float degrees) {
                var bent = placed.Arm.Swung(arm, degrees);
                var deep = 0f;
                for(var i = 0; i <= 8; i++) {
                    var p = Vector3.Lerp(bent.Elbow, bent.Wrist, i / 9f);
                    if(MathF.Abs(lean.Out.Y) > .5f && Vector3.Dot(on - p, way) > edge + .02f) continue;
                    deep = MathF.Max(deep, (.038f - .012f * i / 9) * length / HandPlace.Arm - Vector3.Dot(p - on, out_));
                }
                return deep;
            }
            var least = Into(0);
            if(least > .002f) {
                for(var degrees = 9; degrees <= 81; degrees += 9) {
                    var deep = Into(degrees);
                    if(deep < least - .001f) (least, want) = (deep, degrees * MathF.PI / 180);
                    if(deep < .002f) break;
                }
            }
        }
        lean.SwingBy((want - lean.Swing) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9)));
        return MathF.Abs(lean.Swing) < .003f ? pole : Vector3.Transform(pole, (now with { Wrist = spot }).SwingTurn(arm, lean.Swing * 180 / MathF.PI));
    }
}

// What the props' arms ask of a hand lying on something. The palm is measured once its skin is known.
internal sealed class LeanPoses(Settings config, Grips grips, MouseOwner mouseOwner, PropFaces propFaces) {
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Who, int Side), (RpHandForm? Form, bool Skin, LeanSole Sole)> leanSoles = ByAddress.Shared<(nint Who, int Side), (RpHandForm? Form, bool Skin, LeanSole Sole)>(k => k.Who);   // (asked for from the bones too)
    /// <summary>That hand's: by its skin, once that's known.</summary>
    internal LeanSole LeanSoleFor(nint who, int side, RpHandForm? form) {
        var known = leanSoles.TryGetValue((who, side), out var had);
        if(known && (had.Skin || !LeanSkinKnown(who)) && (form == null || had.Form is { } was && was.Like(form))) return had.Sole;
        var under = LeanSkinUnder(who, side);
        if(under == null && form == null) return new LeanSole(.26f, .1f, .1f);
        ByAddress.MakeRoom(leanSoles, 48, (who, side));
        leanSoles[(who, side)] = had = (form, under != null || LeanSkinKnown(who), LeanSoleOf(under ?? LeanUnderOf(form!)));
        return had.Sole;
    }
    private bool LeanSkinKnown(nint who) => Skin(who) != null;

    /// <summary>The skin of someone's palm and the ball of their thumb, the hand open (as LeanSole has it). Null: not known.</summary>
    private List<Vector3>? LeanSkinUnder(nint who, int side) {
        if(Skin(who) is not { } cloud) return null;
        var s = SideName[side];
        if(!cloud.Rest.TryGetValue($"j_te_{s}", out var wrist) || !cloud.Rest.TryGetValue($"j_naka_a_{s}", out var middle) || !cloud.Rest.TryGetValue($"j_hito_a_{s}", out var index) || !cloud.Rest.TryGetValue($"j_ko_a_{s}", out var little)) return null;
        var palm = Vector3.Distance(middle.At, wrist.At);
        if(palm < .01f) return null;
        var x = (middle.At - wrist.At) / palm;
        var y = SafeNormal(Vector3.Cross(middle.At - wrist.At, index.At - little.At) * (side == 0 ? 1 : -1), Vector3.UnitZ);
        if(config.FlipPalm) y = -y;
        var z = SafeNormal(index.At - little.At - x * Vector3.Dot(index.At - little.At, x), Vector3.UnitZ);
        // (the lowest of each little square of it)
        var lowest = new Dictionary<(int, int), Vector3>();
        foreach(var point in cloud.Hand[side]) {
            if(point.Top != $"j_te_{s}" && point.Top != $"j_oya_a_{s}") continue;
            var off = (point.Rest - wrist.At) / palm;
            var p = new Vector3(Vector3.Dot(off, x), Vector3.Dot(off, y), Vector3.Dot(off, z));
            // (a long nail, a bracelet: not what it lies on)
            if(p.Y is < .02f or > .55f || p.X is < -.05f or > 1.25f || MathF.Abs(p.Z) > .75f) continue;
            var cell = ((int)MathF.Floor(p.X * 8), (int)MathF.Floor(p.Z * 8));
            if(!lowest.TryGetValue(cell, out var had) || p.Y > had.Y) lowest[cell] = p;
        }
        return lowest.Count < 12 ? null : lowest.Values.ToList();
    }

    // ---- where the hand goes for it

    internal static (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArm(nint who, int side, in RpArmView arm) {
        if(arm.Length < .01f || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return null;
        return (rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn), Quaternion.Normalize(rootTurn * arm.Heading), MathF.Max(rootScale.Y, .05f), side == 0 ? 1f : -1f);
    }

    internal bool LeanRoundReady(float thick, RpHandForm form, float knuckles) => grips.Ready(LeanRoundHow(thick), form, knuckles, 1, 0);

    /// <summary>Where the hand goes on the surface, and which way round.</summary>
    internal (RpGripped Hold, Vector3 Spot, Vector3 Wrist, Vector3 Fingers, Vector3 Palm, bool Anew) LeanAim(nint who, int side,
        LeanHand lean, RpHandForm form, float length, float handLength, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) b, Vector3? drawnOff) {
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var dt = Math.Clamp(lastDt, 0, .1f);
        // (their eyes on it as the hand goes there, as it's slid)
        if(!lean.Shown || mouseOwner.Owns(MouseOwner.Kind.Lean, who, side)) propFaces.Heads.LookAt(who, lean.At, lean.Shown ? .3f : 1.1f);
        var anew = !lean.Shown;
        var far = lean.EaseOnto(dt);
        // (a way to go: lifted off it, not dragged through what stands there. Coming off: off it first)
        var lift = far > .03f ? MathF.Min(.045f, (far - .03f) * .45f) : 0;
        var spot = lean.ShownAt + lean.ShownOut * lift;
        // (from one side of a thing to another: out round its edge)
        if(lean.LeftOut != Vector3.Zero && far > .004f && Vector3.Dot(lean.LeftOut, lean.Out) < .9f) {
            float a = Vector3.Dot(spot - lean.LeftAt, lean.LeftOut), c = Vector3.Dot(spot - lean.At, lean.Out);
            var least = .03f * MathF.Min(1, far / .06f);
            var way = SafeNormal(lean.LeftOut + lean.Out, lean.Out);
            if(a < least && c < least) spot += way * ((least - MathF.Max(a, c)) / MathF.Max(MathF.Min(Vector3.Dot(way, lean.LeftOut), Vector3.Dot(way, lean.Out)), .3f));
        }
        var knuckles = handLength * b.Scale;
        var bar = lean.Thick > 0;
        var hold = bar ? grips.For(LeanRoundHow(lean.Thick), form, knuckles, 1, 0) : lean.PalmHold();
        var (wrist, f, n) = bar ? hold.Hand(Own(spot - b.Shoulder), Own(lean.ShownAlong), Own(lean.ShownFingers), knuckles) : LeanWrist(Own(spot - b.Shoulder), Own(lean.ShownOut), Own(lean.ShownFingers), knuckles, LeanSoleFor(who, side, form));
        // (drawn a little off where it's posed - Customize+ and the like: there, less that)
        if(drawnOff is { } by) wrist -= Own(Vector3.Transform(by, b.Frame) * b.Scale);
        // (a little too far off, this moment: along what it's on toward you, not off it or down into it)
        var most = .97f * length * b.Scale;
        if(wrist.Length() > most) {
            var on = Own(bar ? lean.ShownAlong : lean.ShownOut);
            var off = Vector3.Dot(wrist, on);
            var across = wrist - on * off;
            var short_ = wrist * (most / wrist.Length());
            // (what keeps it on: a wall's as far off as it is, a rail too. Not got to at all yet: straight at it, as far as the arm goes)
            var stays = bar ? across.Length() : MathF.Abs(off);
            if(stays < most) {
                var rest = MathF.Sqrt(most * most - stays * stays);
                var along = bar ? across + on * (MathF.Sign(off) * rest) : on * off + across * (rest / MathF.Max(across.Length(), 1e-4f));
                short_ = Vector3.Lerp(short_, along, SmoothStep(Math.Clamp((most - stays) / (.22f * most), 0, 1)));
            }
            wrist = short_;
        }
        if(!bar) lean.ShapeShown(form);
        return (hold, spot, wrist, f, n, anew);
    }

    internal Vector3 LeanWristOf(nint who, LeanHand lean, in RpArmView arm, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) b) {
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        if(lean.Thick > 0 && (arm.Form is not { } form || !LeanRoundReady(lean.Thick, form, knuckles))) return lean.At;
        var wrist = lean.Thick > 0 ? grips.For(LeanRoundHow(lean.Thick), arm.Form!, knuckles, 1, 0).Hand(Own(lean.At - b.Shoulder), Own(lean.Along), Own(lean.Fingers), knuckles).Wrist
            : LeanWrist(Own(lean.At - b.Shoulder), Own(lean.Out), Own(lean.Fingers), knuckles, LeanSoleFor(who, b.Outward > 0 ? 0 : 1, arm.Form)).Wrist;
        return b.Shoulder + Vector3.Transform(PlacedHands.OwnSide(wrist, b.Outward), b.Frame);
    }
}

internal sealed class LeanPlans(Leans leans, LeanPoses poses, StandingBody standing, PropHands propHands, Grips grips,
    Func<RpHandForm, Vector3[], Vector3[], float[]> bendFingers) {
    internal const float LeanSlack = .03f;                        // (metres short that don't show)

    /// <summary>...once the body's gone up to that wrist, or that spot (StandingBody).</summary>
    private (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArmTo(nint who, int side, in RpArmView arm, Vector3 wrist, float keep, bool upright, bool wall, bool goesOn = false) =>
        LeanPoses.LeanArm(who, side, arm) is { } now ? standing.ArmTo(who, side, now, wrist, keep, upright, wall, goesOn) : null;

    /// <summary>The way the fingers go on it, easiest for that arm: up a wall, away from you on a table, round a post - unless that's a strain, or something
    /// stands there. Short: how much it lacks to get there, as far as you go for it. Back: how far back along itself it's clear of that.</summary>
    private (Vector3 Way, float Short, float Cost, float Back)? LeanFingersFor(nint who, int side, in RpArmView arm, LeanSpot on, float turn, bool goesOn) {
        var (at, out_) = (on.At, on.Out);
        if(LeanArmTo(who, side, arm, at + out_ * .02f, on.Keep, on.Pole, on.Wall, goesOn) is not { } b) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        var toTable = HandPlace.Arm / (arm.Length * b.Scale);
        var sole = poses.LeanSoleFor(who, side, arm.Form);
        Vector3 spot = Own(at - b.Shoulder), facing = Own(out_);
        var flat = new Vector3(at.X - b.Shoulder.X, 0, at.Z - b.Shoulder.Z);
        var ahead = SafeNormal(flat, Vector3.Transform(Vector3.UnitZ, b.Frame));
        var wish = on.Post != default ? Vector3.Cross(on.Post, out_) is var across && Vector3.Dot(across, Vector3.Transform(new Vector3(-b.Outward, 0, 0), b.Frame)) < 0 ? -across : across : MathF.Abs(out_.Y) < .6f ? Vector3.UnitY : ahead;
        var first = SafeNormal(wish - out_ * Vector3.Dot(wish, out_), SafeNormal(ahead - out_ * Vector3.Dot(ahead, out_), Vector3.UnitX));
        // (what stands up round it: the back of a counter, a cup, a sill)
        var stands = new List<Vector3>();
        if(on.Post == default) foreach(var p in on.Points) if(Vector3.Dot(p - at, out_) is > .022f and < .30f) stands.Add(p - at);
        // (each way there is, and what's against it whatever the arm's like)
        const int ways = 24;
        Span<(Vector3 Way, Vector3 At, Vector3 F, Vector3 N, float Turned, float Over, float Into, float Dear)> all = stackalloc (Vector3, Vector3, Vector3, Vector3, float, float, float, float)[ways];
        for(var i = 0; i < ways; i++) {
            var k = i - 11;
            var way = Vector3.Transform(first, Quaternion.CreateFromAxisAngle(out_, k * 15 * MathF.PI / 180));
            var (wrist, f, n) = LeanWrist(spot, facing, Own(way), knuckles, sole);
            // (what's past it: as near as it comes)
            var over = MathF.Max(0, wrist.Length() - .975f * arm.Length * b.Scale);
            var at_ = over > 0 ? wrist * (.97f * arm.Length * b.Scale / wrist.Length()) : wrist;
            // (into something: that much back)
            var into = 0f;
            var aside = Vector3.Cross(out_, way);
            foreach(var p in stands) if(MathF.Abs(Vector3.Dot(p, aside)) < .48f * knuckles && Vector3.Dot(p, way) is var far && far > -.6f * knuckles && far < 1.45f * knuckles) into = MathF.Max(into, 1.45f * knuckles - far);
            var turned = .16f * MathF.Abs(k * 15);
            all[i] = (way, at_, f, n, turned, over, into, turned + 500 * over + 260 * MathF.Min(into, .10f) + (into > .10f ? 40 : 0));
        }
        // (the one with the least against it first: most of the others are dearer by that alone than the best is then, and no arm's tried for them)
        Vector3? best = null;
        float least = 1e30f, lacks = 0, clear = 0;
        var found_ = 0;
        for(var tried = 0; tried < ways; tried++) {
            var i = 0;
            for(var j = 1; j < ways; j++) if(all[j].Dear < all[i].Dear) i = j;
            var (way, at_, f, n, turned, over, into, dear) = all[i];
            if(dear > least) break;
            all[i].Dear = float.MaxValue;
            var cost = propHands.RpGripCost(who, side, PlacedHands.GripOf(HandPlace.Shoulder + at_ * toTable, f, n), f, n, least - dear + .01f) + turned + 500 * over + 260 * MathF.Min(into, .10f) + (into > .10f ? 40 : 0);
            if(cost < least || cost == least && i < found_) (least, best, lacks, clear, found_) = (cost, way, over, into, i);
        }
        // (behind you: an arm goes there, but not to lean on anything)
        if(spot.Z < -.30f * arm.Length * b.Scale) lacks += .2f;
        return best is { } found ? (Vector3.Transform(found, Quaternion.CreateFromAxisAngle(out_, turn)), lacks, least, MathF.Min(clear, .10f)) : null;
    }

    /// <summary>Round a bar: the way round that's easiest for that arm, either end of it up. Null: it doesn't get there.</summary>
    private (Vector3 Along, Vector3 Side, float Short, float Cost)? LeanRoundFor(nint who, int side, in RpArmView arm, LeanSpot bar, float turn, bool goesOn) {
        if(LeanArmTo(who, side, arm, bar.At + bar.Out * .05f, bar.Keep, bar.Pole, false, goesOn) is not { } b || arm.Form is not { } form) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        var toTable = HandPlace.Arm / (arm.Length * b.Scale);
        var grip = Own(bar.At - b.Shoulder);
        if(!poses.LeanRoundReady(bar.Thick, form, knuckles)) return null;   // (a moment, the first time)
        var hold = grips.For(LeanRoundHow(bar.Thick), form, knuckles, 1, 0);
        // (as LeanFingersFor: the ways with the least against them first, no arm tried for one that's dearer by that alone)
        const int ways = 48;
        Span<(Vector3 Along, Vector3 Round, Vector3 W, Vector3 F, Vector3 N, float From, float Over, float Dear)> all = stackalloc (Vector3, Vector3, Vector3, Vector3, Vector3, float, float, float)[ways];
        for(var i = 0; i < ways; i++) {
            all[i].Dear = float.MaxValue;
            if(bar.Upright && i >= 24) continue;              // (a glass: thumb up)
            var along = Own(bar.Along) * (i < 24 ? 1f : -1f);
            var round = Vector3.Transform(RpAcross(along, Vector3.UnitY, Vector3.UnitZ), Quaternion.CreateFromAxisAngle(along, i % 24 * MathF.PI / 12));
            var (w, f, n) = hold.Hand(grip, along, round, knuckles);
            var over = MathF.Max(0, w.Length() - .975f * arm.Length * b.Scale);
            if(over > 0) w *= .97f * arm.Length * b.Scale / w.Length();
            // (the palm from your own side of it, or from above: not reaching round behind it)
            var from = Math.Max(0, .25f - Vector3.Dot(-n, SafeNormal(-grip, -Vector3.UnitZ))) * 14 + Math.Max(0, n.Y) * 8;
            all[i] = (along, round, w, f, n, from, over, from + 500 * over);
        }
        float least = 1e30f, lacks = 0;
        var found_ = 0;
        (Vector3, Vector3)? best = null;
        for(var tried = 0; tried < ways; tried++) {
            var i = 0;
            for(var j = 1; j < ways; j++) if(all[j].Dear < all[i].Dear) i = j;
            var (along, round, w, f, n, from, over, dear) = all[i];
            if(dear > least) break;
            all[i].Dear = float.MaxValue;
            var cost = propHands.RpGripCost(who, side, PlacedHands.GripOf(HandPlace.Shoulder + w * toTable, f, n), f, n, least - dear + .01f) + from + 500 * over;
            if(cost < least || cost == least && i < found_) (least, best, lacks, found_) = (cost, (along, round), over, i);
        }
        if(best is not { } found) return null;
        Vector3 World(Vector3 way) => Vector3.Transform(PlacedHands.OwnSide(way, b.Outward), b.Frame);
        var axis = World(found.Item1);
        if(grip.Z < -.30f * arm.Length * b.Scale) lacks += .2f;
        return (axis, Vector3.Transform(World(found.Item2), Quaternion.CreateFromAxisAngle(axis, turn)), lacks, least);
    }

    /// <summary>How that hand would be on it. Null: it can't be told yet. lean.Short: how far it is from getting there.</summary>
    internal LeanHand? LeanPlan(nint who, int side, in RpArmView arm, LeanSpot spot, float turn) {
        if(arm.Form is not { } form) return null;
        var goesOn = leans.Rests(who, side);
        if(spot.Thick <= 0 && spot.Points.Length < 12 && LeanSheet(spot.At, spot.Out) is var sheet) spot = spot with { Points = sheet.Points, Facing = sheet.Facing };
        var lean = LeanHand.Plan(spot, turn);
        if(LeanArmTo(who, side, arm, spot.At, spot.Keep, spot.Pole, spot.Wall, goesOn) is not { } b) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        Vector3 World(Vector3 way) => Vector3.Transform(PlacedHands.OwnSide(way, b.Outward), b.Frame);
        var knuckles = arm.HandLength * b.Scale;
        Vector3 wrist, f, n;
        float[]? bends = null;
        if(spot.Thick > 0) {
            if(LeanRoundFor(who, side, arm, spot, turn, goesOn) is not { } round) return null;
            lean.Round(spot.Thick, round);
            (wrist, f, n) = grips.For(LeanRoundHow(spot.Thick), form, knuckles, 1, 0).Hand(Own(spot.At - b.Shoulder), Own(lean.Along), Own(lean.Fingers), knuckles);
        } else {
            if(LeanFingersFor(who, side, arm, spot, turn, goesOn) is not { } way) return null;
            lean.Across(way);
            (wrist, f, n) = LeanWrist(Own(lean.At - b.Shoulder), Own(spot.Out), Own(lean.Fingers), knuckles, poses.LeanSoleFor(who, side, form));
            // what's there, as the hand has it
            var thumb = Vector3.Cross(n, f);
            Vector3 In(Vector3 v) => new(Vector3.Dot(v, f), Vector3.Dot(v, n), Vector3.Dot(v, thumb));
            bends = bendFingers(form, Array.ConvertAll(spot.Points, p => In(Own(p - b.Shoulder) - wrist) / knuckles), Array.ConvertAll(spot.Facing, w => In(Own(w))));
        }
        lean.Aim(b.Shoulder + World(wrist), World(f), World(n), bends);
        b = standing.ArmPlanned(who, side, b, lean, goesOn);
        // (its far side, from here: not through it)
        if(spot.Thick <= 0 && spot.Out.Y <= .5f && Vector3.Dot(b.Shoulder - spot.At, spot.Out) < (spot.Post == default ? .04f : -.04f) * b.Scale) lean.OnFarSide();
        return lean;
    }

    /// <summary>...and it goes there, if it gets there.</summary>
    internal bool LeanPut(nint who, int side, in RpArmView arm, LeanHand lean, LeanSpot spot) =>
        LeanPut(who, side, arm, lean, spot, out _);

    // The click shows the same attempt if it fell short. A grip still being made can wait for the next try.
    internal bool LeanPut(nint who, int side, in RpArmView arm, LeanHand lean, LeanSpot spot, out LeanHand? plan) {
        plan = LeanPlan(who, side, arm, spot, lean.Turn);
        if(plan is not { Short: <= LeanSlack }) return false;
        lean.Take(plan, spot);
        if(lean.HasSurface && Root(who, out var rootAt, out _, out _)) lean.FindEdge(rootAt);
        return true;
    }
}

// Where to look, and what of someone's skin can be in the way. Shared with props and the body that steps up.
internal sealed class LeanView(Overlay overlay, StandIns standIns) {
    private long leanLooks;                                      // (when it was last looked for)
    internal long LastLook => leanLooks;
    internal void Look(long now) => leanLooks = now;
    internal void LookedAt(long at) => leanLooks = Math.Max(leanLooks, at);
    internal void LeanReached() => LookedAt(Environment.TickCount64 - 250);

    private static Vector2 SurfaceUv(Vector2 mouse) { var view = ImGui.GetMainViewport(); return (mouse - view.Pos) / view.Size; }

    /// <summary>The wider look asked for: from you to the spot.</summary>
    private static (Vector2 At, float Radius)? LeanWideWish(nint me, Vector3 at, float tall, Vector3 camera) {
        if(!Root(me, out var rootAt, out _, out var rootScale)) return null;
        var middle = new Vector3((rootAt.X + at.X) / 2, rootAt.Y + .65f * rootScale.Y, (rootAt.Z + at.Z) / 2);
        if(!GameGui.WorldToScreen(middle, out var on)) return null;
        return (SurfaceUv(on), Math.Clamp((new Vector2(rootAt.X - at.X, rootAt.Z - at.Z).Length() / 2 + .28f) * tall / MathF.Max(Vector3.Distance(camera, middle), .5f), .04f, .6f));
    }

    /// <summary>A place that's there without the mouse on it, and what's between you and it.</summary>
    internal void LookAt(nint me, Vector3 at, Vector2 on) {
        overlay.Show(OverlayLayer.Surface, new SurfaceWish(SurfaceUv(on), .05f, at, leanLooks, OverlayView()));
        LeanLookWide(me, at);
    }

    internal void LeanLookWide(nint me, Vector3 at) {
        if(overlay.Wish is not { } wish || RpViewNow() is not { } through || !CameraPosition(out var camera)) return;
        if(LeanWideWish(me, at, new Vector3(through.M12, through.M22, through.M32).Length() / 2, camera) is { } wide) overlay.Show(OverlayLayer.Surface, wish with { Wide = wide });
    }

    /// <summary>Someone, as they stand there: from each bone to the next (the world's), and how thick round it.</summary>
    internal (Vector3 A, Vector3 B, float Thick)[] LeanSkinOf(nint who) {
        if(!leanSkins.TryGetValue(who, out var its)) {
            ByAddress.MakeRoom(leanSkins, 64, who);
            leanSkins[who] = its = new LeanSkin();
        }
        if(its.Frame != renderFrame) (its.Frame, its.Skin) = (renderFrame, LeanSkinMade(who, its));
        return its.Skin;
    }
    private readonly Dictionary<nint, LeanSkin> leanSkins = ByAddress.Map<LeanSkin>();   // (asked for more than once a frame)

    /// <summary>Someone's skin, and what of it stays as it is from frame to frame: which bones there's flesh between, and how thick. By their skeleton.</summary>
    private sealed class LeanSkin {
        public int Frame = -1;
        public (Vector3 A, Vector3 B, float Thick)[] Skin = Array.Empty<(Vector3, Vector3, float)>(), Room = Array.Empty<(Vector3, Vector3, float)>();   // (written over each frame: nobody keeps it)
        private nint draw, skeleton, named;
        private short[] parents = Array.Empty<short>();
        public (int Parent, int Bone, float Flesh)[] Between = Array.Empty<(int, int, float)>();
        /// <summary>It's still that skeleton: drawn anew, or another one made where that was, it isn't.</summary>
        public bool Of(nint draw, nint skeleton, nint named, ReadOnlySpan<short> parents) => draw == this.draw && skeleton == this.skeleton && named == this.named && parents.SequenceEqual(this.parents);
        public void Take(nint draw, nint skeleton, nint named, ReadOnlySpan<short> parents, (int, int, float)[] between) => (this.draw, this.skeleton, this.named, this.parents, Between) = (draw, skeleton, named, parents.ToArray(), between);
    }

    private static unsafe (Vector3 A, Vector3 B, float Thick)[] LeanSkinMade(nint who, LeanSkin its) {
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase || ModelPose((nint)draw, out var skeleton) is var pose && pose == null) return Array.Empty<(Vector3, Vector3, float)>();
        var root = skeleton->Transform;
        var (at, turn, scale) = ((Vector3)root.Position, (Quaternion)root.Rotation, (Vector3)root.Scale);
        var bones = Math.Min(Math.Min(pose->Skeleton->ParentIndices.Length, pose->ModelPose.Length), pose->Skeleton->Bones.Length);
        if(bones <= 0) return Array.Empty<(Vector3, Vector3, float)>();
        var parents = new ReadOnlySpan<short>(pose->Skeleton->ParentIndices.Data, bones);
        if(!its.Of((nint)draw, (nint)pose->Skeleton, (nint)pose->Skeleton->Bones.Data, parents)) {
            var between = new List<(int, int, float)>(bones);
            for(var i = 1; i < bones; i++) {
                if(parents[i] < 0) continue;
                // (as thick as the one it goes from: the forearm's from the elbow's bone to the hand's. A face is in the head)
                var flesh = LeanFlesh(pose->Skeleton->Bones[parents[i]].Name.String ?? string.Empty);
                if(flesh > 0) between.Add((parents[i], i, flesh));
            }
            its.Take((nint)draw, (nint)pose->Skeleton, (nint)pose->Skeleton->Bones.Data, parents, between.ToArray());
        }
        Vector3 Bone(int i) { var b = pose->ModelPose[i].Translation; return at + Vector3.Transform(new Vector3(b.X, b.Y, b.Z) * scale, turn); }
        var all = LeanRoomFor(ref its.Room, its.Between.Length);
        var n = 0;
        foreach(var (parent, bone, flesh) in its.Between) {
            Vector3 a = Bone(parent), b = Bone(bone);
            if(Vector3.DistanceSquared(a, b) <= .6f) all[n++] = (a, b, flesh * MathF.Max(scale.Y, .05f));
        }
        // (as many as last frame, nearly always)
        var skin = LeanRoomFor(ref its.Skin, n);
        Array.Copy(all, skin, n);
        return skin;
    }

    /// <summary>On somebody else: not where they are, near enough. The one whose hand it is isn't in their own way.</summary>
    internal bool LeanOnSomeone(nint me, Vector3 spot) {
        foreach(var who in Objects) {
            if(who.Address == me || who.ObjectKind is not (ObjectKind.Pc or ObjectKind.BattleNpc or ObjectKind.EventNpc or ObjectKind.Companion or ObjectKind.Mount) || Vector3.DistanceSquared(who.Position, spot) > 9 || standIns.IsOne(who.Address)) continue;
            foreach(var (a, b, thick) in LeanSkinOf(who.Address)) if(SegmentTo(spot, a, b) < thick) return true;
        }
        return false;
    }
}

internal sealed class LeanHandles(Settings config, Leans leans, LeanPicker picker, StandingBody standing, PropHands propHands,
    MouseOwner mouseOwner, Grabbing grabbing, HandleGhost handleGhost, LegHandles legHandles, Keys keys, Func<float> uiScale, Grabbing.ShowTip showTip) {
    /// <summary>(The UI, with the other handles) your feet and knees, while you're stood at something.</summary>
    internal unsafe void DrawLegHandles() {
        if(leans.Self is not { } me || !(standing.On(me.Address) || standing.There(me.Address))) { legHandles.LegsBack(); return; }
        // (the grab key held, the mouse on a hand that lies there: lit, it can be taken hold of)
        if(leans.LeanSide() < 0 && picker.HandToLight is >= 0 and var on && handleGhost.HandleReady(me.Address, on, PosePart.Hand)) handleGhost.LightHandle(me.Address, on, PosePart.Hand, 0, true, false);
        // (the grab key held: it's a grab that's meant)
        if(GameGui.GameUiHidden || !config.UseHands || leans.LeanSide() >= 0 || grabbing.GrabPressed || keys.Down(config.Key) && !legHandles.FootDragged() || !standing.Known(me.Address)) {
            legHandles.EndDrag();
            return;
        }
        if(standing.On(me.Address)) {
            var pose = Pose(me.Address, out _);
            if(pose == null || pose->ModelInSync == 0 || !Root(me.Address, out _, out _, out _)) return;
            for(var side = 0; side < 2; side++) LeanHandHandles(me.Address, side);
        }
        for(var side = 0; side < 2; side++) {
            if(standing.LegForHandle(me.Address, side) is { } leg) legHandles.Draw(me.Address, side, leg);
        }
    }

    /// <summary>A hand of yours on something, and its elbow: the hand slid along what it's on, the elbow swung about it.</summary>
    private void LeanHandHandles(nint who, int side) {
        if(leans.At(who, side) is not { Going: false } lean || propHands.RpArmOf(who, side) is not { } arm || renderFrame - arm.Joints.Frame > 3 || legHandles.FootDragged()) return;
        if(mouseOwner.Dragging == null && lean.Bar == 0) LeanHandHandle(who, side, lean, arm);
        if(leans.LeanSide() >= 0) return;
        if(grabbing.ElbowHandle("lean", who, side, arm.Joints with { Swing = lean.Elbow != 0 ? lean.Elbow : lean.Swing, Room = null }, lean.Elbow, false, out var swing)) lean.PutElbow(swing);
    }

    private void LeanHandHandle(nint who, int side, LeanHand lean, in RpArmView arm) {
        if(mouseOwner.BlocksGrab) return;
        var world = arm.WristWorld + arm.FingersWorld * (.5f * arm.HandLength * arm.WorldScale);
        if(!GameGui.WorldToScreen(world, out var at)) return;
        var io = ImGui.GetIO();
        var scale = uiScale();
        var radius = 20 * scale;
        var off = Vector2.Distance(io.MousePos, at) - radius;
        var lit = handleGhost.HandleReady(who, side, PosePart.Hand) && handleGhost.MouseOffHand(who, side, io.MousePos, out off);
        var circle = !lit || !handleGhost.HandleSeen(who, side, PosePart.Hand);
        var over = off <= 3 * scale;
        if(off > 50 * scale) return;
        if(lit) {
            handleGhost.LightHandle(who, side, PosePart.Hand, off, over, false);
            if(!over && !circle) return;
        }
        ImGui.SetNextWindowPos((lit && over ? io.MousePos : at) - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var hovered = false;
        if(ImGui.Begin($"##leanhand{side}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            hovered = ImGui.IsItemHovered();
            if(hovered) {
                mouseOwner.BlockGrab();
                showTip("Hand", "It stays on what it's touching.", ("Slide", "LMB + drag"), ("Turn while sliding", "Wheel"), ("Take it off", "RMB"));
                if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) lean.LetGo();
                // (from here on by UpdateLeans, as with the grab key: as it lies, by as much as the mouse goes)
                else if(ImGui.IsMouseClicked(ImGuiMouseButton.Left) && mouseOwner.TryTake(new(MouseOwner.Kind.Lean, who, side))) picker.LeanGlideFrom(lean.At);
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        if(circle) {
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(at, radius, hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(at, radius, hovered ? 0xFF40B0FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
    }
}

internal sealed class LeanPicker(Settings config, Leans leans, LeanAgain leanAgain, LeanPlans plans, LeanView leanView, StandingBody standing,
    Props props, PropPack propPack, PropHands propHands, HandPreview handPreview, SurfaceLook surfaceLook, Overlay overlay, GhostPicture ghosts,
    MouseOwner mouseOwner, PhoneMouse phoneMouse, Grabbing grabbing, Func<int, bool> handBusy, SkinPicker skinPicker,
    float pickUnderCursor, Func<float> uiScale) {
    private const float LeanApart = .115f;                       // (two hands next to each other: no nearer)
    private (DepthPatch? Patch, LeanSpot? Spot, Vector3?[] From) leanSeen = (null, null, new Vector3?[DepthProbe.Side * DepthProbe.Side]);
    private long leanPutAt, leanTriedAt;
    private int leanTries = -1;                                  // (the hand whose button's down, not on anything yet)

    internal int HandToLight => leanOnHand >= 0 && Environment.TickCount64 - leanOnHandAt < 120 ? leanOnHand : -1;
    internal void HideWish() => leanWish = null;

    internal void LeanGlideFrom(Vector3 at) {
        leanTries = -1;
        (leanAt, leanMouse, leanMoved, leanTurned) = (at, ImGui.GetMousePos(), 0, false);
        leanWish = null;
    }

    /// <summary>The way the mouse points, from the camera.</summary>
    private static bool MouseRay(Vector2 mouse, out Vector3 camera, out Vector3 way) {
        way = default;
        var view = ImGui.GetMainViewport();
        return CameraPosition(out camera) && RpViewNow() is { } m && ViewRay((mouse - view.Pos) / view.Size, camera, m, out way);
    }

    // (held: where on it you've got it - it's only the mouse that slides it from there. Not whatever comes under it as the camera goes: that
    // may go with your head, that with the body stepping up, and so on and on)
    private Vector3 leanAt;
    private Vector2 leanMouse;
    private long leanMoved;
    private bool leanTurned;

    /// <summary>The place the mouse has taken it to: so much further over the screen, on what it's on.</summary>
    private void LeanDrag(Vector2 by, LeanHand held) {
        if(!GameGui.WorldToScreen(leanAt, out var on) || !MouseRay(on + by, out var camera, out var way)) return;
        leanAt = LeanDragged(leanAt, held.At, held.Out, camera, way);
    }

    private long leanOnHandAt;                                   // (seen with the grab key held, just now)
    private int leanOnHand = -1;                                 // (your own hand, lying on something, right under the mouse)
    private readonly LeanAsk leanAsk = new();

    /// <summary>What a place that's seen is really: you in the way of it, it's what your hand's on, as that goes on behind you there. (Your hand on a
    /// table doesn't make a hole in it, all round where it lies.)</summary>
    private Func<Vector3, Vector3?> LeanBehind(nint me, Vector3 camera, Vector3 way) {
        // (as much of you as is anywhere near between there and the camera)
        var line = SafeNormal(way - camera, Vector3.UnitZ);
        var skin = leanView.LeanSkinOf(me).Where(s => {
            var from = Math.Clamp(Vector3.Dot((s.A + s.B) / 2 - camera, line), 0, 40);
            return SegmentTo(camera + line * from, s.A, s.B) < s.Thick + .34f;
        }).ToArray();
        var on = new List<(Vector3 At, Vector3 Out, Vector3 Wrist, Vector3 Tips, LeanHand Hand)>();
        for(var one = 0; one < 2; one++) if(leans.At(me, one) is { Going: false } lean && lean.Thick <= 0 && propHands.RpArmOf(me, one) is { } its)
            on.Add((lean.At, lean.Out, its.WristWorld, its.WristWorld + its.FingersWorld * (.19f * its.WorldScale), lean));
        return p => {
            var mine = false;
            foreach(var (a, b, thick) in skin) if(SegmentTo(p, a, b) < thick) { mine = true; break; }
            // (a cuff, a ring: over it, right at the hand)
            if(!mine) foreach(var (at, out_, wrist, tips, _) in on) if(Vector3.Dot(p - at, out_) is > .006f and < .09f && SegmentTo(p, wrist, tips) < .055f) { mine = true; break; }
            if(!mine) return p;
            var goes = SafeNormal(p - camera, Vector3.UnitZ);
            foreach(var (at, out_, _, _, hand) in on) {
                var down = Vector3.Dot(goes, out_);
                if(down < -.05f && camera + goes * (Vector3.Dot(at - camera, out_) / down) is var there && Vector3.Distance(there, camera) > Vector3.Distance(p, camera) - .01f && hand.Knows(there)) return there;
            }
            return null;
        };
    }

    /// <summary>That's one of their arms that lies on something, or the hand at the end of it.</summary>
    private bool LeanArmHas(nint who, int arms, Vector3 at) {
        for(var side = 0; side < 2; side++) {
            if((arms >> side & 1) == 0 || propHands.RpArmOf(who, side) is not { } arm || arm.Joints.Frame == 0 || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) continue;
            Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
            var size = arm.WorldScale;
            if(SegmentTo(at, World(arm.Joints.Elbow), arm.WristWorld) < .075f * size || SegmentTo(at, World(arm.Joints.Shoulder), World(arm.Joints.Elbow)) < .095f * size || SegmentTo(at, arm.WristWorld, arm.WristWorld + arm.FingersWorld * (.19f * size)) < .065f * size) return true;
        }
        return false;
    }

    /// <summary>Not on your other hand: next to it.</summary>
    private LeanSpot LeanNext(nint me, int side, LeanSpot spot) {
        if(leans.At(me, 1 - side) is not { Going: false } other) return spot;
        var off = spot.At - other.At;
        var bar = spot.Thick > 0;
        if(bar) off = spot.Along * Vector3.Dot(off, spot.Along);
        else if(Vector3.Dot(spot.Out, other.Out) < .8f) return spot;
        else off -= spot.Out * Vector3.Dot(off, spot.Out);
        if(Vector3.Distance(spot.At, other.At) > .25f || off.Length() >= LeanApart || !Root(me, out _, out var turn, out var scale)) return spot;
        var outward = Vector3.Transform(new Vector3(side == 0 ? 1 : -1, 0, 0), turn);
        outward = bar ? spot.Along * (Vector3.Dot(outward, spot.Along) < 0 ? -1 : 1) : outward - spot.Out * Vector3.Dot(outward, spot.Out);
        var way = off.Length() > .03f ? SafeNormal(off, outward) : SafeNormal(outward, off);
        return spot with { At = spot.At + way * (LeanApart * MathF.Max(scale.Y, .05f) - Vector3.Dot(off, way)), Seen = spot.Seen };
    }

    /// <summary>What's under the mouse to put a hand on - as last seen, and looked at again.</summary>
    private LeanSpot? LeanUnder(nint me, Vector2 mouse, Vector3 near, LeanHand? sliding) {
        var now = Environment.TickCount64;
        leanView.Look(now);
        var view = ImGui.GetMainViewport();
        if(!MouseRay(mouse, out var camera, out var way)) return null;
        var byCollision = ImGui.GetIO().KeyShift;
        var looks = !byCollision && !surfaceLook.Rests && ghosts.GhostHostReady(now, PictureFor.Look);
        if(!looks && !byCollision) leanOnHand = -1;   // (nobody looks any more: what the last look said of your hand doesn't go on)
        if(looks && view.Size.Y > 1 && RpViewNow() is { } through) {
            var tall = new Vector3(through.M12, through.M22, through.M32).Length() / 2;
            var far = MathF.Max(sliding != null ? Vector3.Distance(camera, sliding.At) : surfaceLook.HowFar, .4f);
            overlay.Show(OverlayLayer.Surface, new SurfaceWish((mouse - view.Pos) / view.Size, Math.Clamp(LeanRound * tall / far, .02f, .45f), near, now, OverlayView()));
            if(overlay.Seen is { } seen && now - seen.At < 300) {
                // (that look gone through already, a spot in it or none: with none, the game's collision, where the mouse is now)
                if(ReferenceEquals(leanSeen.Patch, seen.Patch)) return leanSeen.Spot ?? LeanCollides(camera, way);
                const int side = DepthProbe.Side;
                var places = leanPlaces;
                for(var y = 0; y < side; y++) for(var x = 0; x < side; x++) places[y * side + x] = seen.Patch[x, y];
                leanOnHand = -1;
                if(sliding == null && places[side / 2 * side + side / 2] is { } seenAt) for(var one = 0; one < 2; one++)
                    if(leans.Rests(me, one) && propHands.RpArmOf(me, one) is { } its && SegmentTo(seenAt, its.WristWorld, its.WristWorld + its.FingersWorld * (.16f * its.WorldScale)) < .05f * its.WorldScale) leanOnHand = one;
                if(places[side / 2 * side + side / 2] is { } m) surfaceLook.Saw(camera, m);
                // (nothing moved since that spot was found: it, not another one just like it)
                if(sliding == null && !grabbing.HandDown(0) && !grabbing.HandDown(1) && leanSeen.Spot is { } still && LeanAlike(places, leanSeen.From, camera)) { leanSeen.Patch = seen.Patch; return still; }
                var spot = LeanFrom(places, side, camera, LeanBehind(me, camera, camera + way * 3));
                places.CopyTo(leanSeen.From, 0);
                (leanSeen.Patch, leanSeen.Spot) = (seen.Patch, spot);
                if(spot != null) return spot;
            }
        }
        return LeanCollides(camera, way);
    }
    private readonly Vector3?[] leanPlaces = new Vector3?[DepthProbe.Side * DepthProbe.Side];   // (a look's places, while it's gone through)
    private static LeanSpot? LeanCollides(Vector3 camera, Vector3 way) => BGCollisionModule.RaycastMaterialFilter(camera, way, out var hit, 30f) ? new LeanSpot(hit.Point, PropGhost.RpNormal(hit, way), Array.Empty<Vector3>(), Array.Empty<Vector3>()) : null;

    /// <summary>What the preview's being worked out for: one hand a frame, then the better of the two's shown.</summary>
    private sealed class LeanAsk {
        public LeanSpot? From, To;                               // (the spot as seen; with how near you can go to it)
        public LeanSpot? For;                                    // (being worked out for: null none)
        public int Next, Side;                                   // (whose turn it is; whose is best yet)
        public LeanHand? Best;
        public long Began;
        public int Frame;                                        // (last asked for: looked away since, it's begun anew)
        public (Vector3 At, Quaternion Turn, int May) Stood;     // (you, as it began: where, and which hands were free to)
        public bool Stands((Vector3 At, Quaternion Turn, int May) now) => now.May == Stood.May && Vector3.Distance(now.At, Stood.At) < .005f && MathF.Abs(Quaternion.Dot(now.Turn, Stood.Turn)) > .99999f;
    }

    /// <summary>(The grab key held, nobody under the mouse) your hand there, as it'd be - the preview a body's grabbed with; clicked, it goes.</summary>
    internal void LeanHover(Vector2 mouse) {
        if(!config.GrabObjects || mouseOwner.Dragging != null || leans.Self is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out _) || !propPack.Ready()) return;
        props.SceneNow();
        RequestSkin(me.Address, ghostHand: true);
        var now = Environment.TickCount64;
        var under = LeanUnder(me.Address, mouse, rootAt, null);
        // (your own hand, lying there: that one's button takes hold of it as it lies, whatever's seen under it)
        leanOnHandAt = leanOnHand >= 0 ? now : 0;
        if(leanOnHand is >= 0 and var lying && grabbing.HandClicked(lying) && leans.At(me.Address, lying) is { Going: false, Bar: 0 } its) {
            if(!mouseOwner.TryTakeByHand(new(MouseOwner.Kind.Lean, me.Address, lying), lying)) return;
            handPreview.RememberHand(lying);
            LeanGlideFrom(its.At);
            return;
        }
        // (nothing pressed: that hand lit, no other one shown on top of it)
        if(leanOnHand >= 0 && !grabbing.HandDown(0) && !grabbing.HandDown(1)) { leanWish = null; return; }
        if(under is not { } spot || Vector3.Distance(spot.At, rootAt) > 6 || leanView.LeanOnSomeone(me.Address, spot.Seen) || !propHands.RpTrack(me.Address)) return;
        leanView.LeanLookWide(me.Address, spot.At);
        // (the same look, the same spot: how near you can go is known a moment later)
        var keep = standing.Keep(me.Address, spot.At);
        var ask = leanAsk;
        if(ask.From is { } known && ReferenceEquals(known, spot) && MathF.Abs(ask.To!.Keep - keep) < .05f) spot = ask.To;
        else { var with = spot with { Keep = keep, Seen = spot.Seen }; (ask.From, ask.To) = (spot, with); spot = with; }
        // (held on: tried again and again till it gets there - you may be walking up to it)
        var clicked = grabbing.HandClicked(1) && !grabbing.HandClicked(0) ? 1 : grabbing.HandClicked(0) ? 0 : leanTries >= 0 && grabbing.HandDown(leanTries) ? leanTries : -1;
        leanTries = clicked;
        if(clicked >= 0) {
            if(!leanAgain.May(me.Address, clicked) || propHands.RpArmOf(me.Address, clicked) is not { } arm || !grabbing.HandClicked(clicked) && now - leanTriedAt < 60) { if(leanWish is { } shown) leanWish = shown with { At = now }; return; }
            leanTriedAt = now;
            ask.For = null;
            if(leans.At(me.Address, clicked) is not { Going: false } lean) lean = new LeanHand();
            spot = LeanNext(me.Address, clicked, spot);
            lean.ResetTurn();
            if(!plans.LeanPut(me.Address, clicked, arm, lean, spot, out var goes)) {
                if(goes is { } short_) leanWish = new LeanWish(spot, short_, clicked, true, now, now);
                if(grabbing.HandClicked(clicked)) Log.Trace("hands", $"no {new OurText(SideName[clicked])} hand on what's there: {(goes is { } far ? $"{far.Short:0.00} m short" : "its form or grip isn't known yet")}, {Vector3.Distance(spot.At, rootAt):0.00} m off, body measured {standing.Known(me.Address)}, free {standing.Free(me.Address)}");
                return;
            }
            Log.Trace("hands", $"{new OurText(SideName[clicked])} hand on what's there, {Vector3.Distance(spot.At, rootAt):0.00} m off{(spot.Thick > 0 ? $", a bar {spot.Thick * 200:0.0} cm thick" : "")}");
            if(!mouseOwner.TryTakeByHand(new(MouseOwner.Kind.Lean, me.Address, clicked), clicked)) return;
            leanAgain.LeanLeaves(clicked);
            standing.FromCrouch();
            leans.Rest(me.Address, clicked, lean);
            handPreview.RememberHand(clicked);
            LeanGlideFrom(spot.Seen);
            return;
        }
        LeanChoose(me.Address, spot, rootAt, rootTurn, CameraPosition(out var eye) ? eye : rootAt, now);
    }

    /// <summary>Which hand of yours the preview is, and how it lies there.</summary>
    private void LeanChoose(nint me, LeanSpot spot, Vector3 rootAt, Quaternion rootTurn, Vector3 eye, long now) {
        var ask = leanAsk;
        if(renderFrame - ask.Frame > 3) ask.For = null;
        ask.Frame = renderFrame;
        // (worked out again as what's there changes, twenty times a second at most. All of it as it was: now and then only - you breathe, your skin gets known)
        if(ask.For == null || now - ask.Began > 500) {
            var stood = (rootAt, rootTurn, (leanAgain.May(me, 0) ? 1 : 0) | (leanAgain.May(me, 1) ? 2 : 0));
            if(leanWish is { } had && now - had.Planned < (LeanSame(had.Spot, spot, eye) && ask.Stands(stood) ? 500 : 50)) { leanWish = had with { At = now }; return; }
            (ask.For, ask.Next, ask.Side, ask.Best, ask.Began, ask.Stood) = (spot, 0, -1, null, now, stood);
        }
        while(ask.Next < 2) {
            var one = ask.Next++;
            if(!leanAgain.May(me, one) || propHands.RpArmOf(me, one) is not { } arm || plans.LeanPlan(me, one, arm, LeanNext(me, one, ask.For), 0) is not { } plan) continue;
            // (the one that gets there, the easier; the one it was, unless the other's a good deal better)
            plan.AddCost((leanWish is { } last && last.Side == one ? -8 : 0) + (plan.Short > LeanPlans.LeanSlack ? 200 : 0) + (handBusy(one) ? 60 : 0));   // (one that's on somebody: only if the other can't)
            if(ask.Best == null || plan.Cost < ask.Best.Cost) (ask.Best, ask.Side) = (plan, one);
            // (the other hand's the next frame: both in one were a good part of it)
            if(ask.Next < 2) { if(leanWish is { } shown) leanWish = shown with { At = now }; return; }
        }
        leanWish = ask.Best is { } best ? new LeanWish(ask.For, best, ask.Side, best.Short > LeanPlans.LeanSlack, now, now) : null;
        (ask.For, ask.Best) = (null, null);
    }

    /// <summary>Is it something else that's under the mouse, not that skin next to it? By what's seen there: a look's some frames old, so it's asked for the
    /// place the mouse is at now, not for where it was then. Not known: the body stays.</summary>
    internal bool LeanInstead(Vector2 mouse, in Target target, int vertex) {
        var actor = target.Actor;
        if(!config.GrabObjects || !config.UseHands || surfaceLook.Rests || !ghosts.PictureOn || !ghosts.PreviewsOn || mouseOwner.Dragging != null || leans.Self is not { } me || !Root(me.Address, out var rootAt, out _, out _)) return false;
        LeanUnder(me.Address, mouse, rootAt, null);                    // (looked at, for the next frames)
        var now = Environment.TickCount64;
        if(leanSeen.Patch is not { } seen || overlay.Seen is not { } last || !ReferenceEquals(last.Patch, seen) || now - last.At > 300 || leanSeen.Spot == null || !MouseRay(mouse, out var camera, out var way)) return false;
        var resting = actor == me.Address ? leans.ArmsOf(actor) : 0;
        if(resting != 0 && leanOnHand >= 0 && LeanSeenAt(seen, camera, way) != null) return true;
        // (it was something else till now: on that body, or not on any)
        var still = now - leanOver.At < 150 && leanOver.Actor == actor;
        if(!still) leanBesideAt = 0;
        var was = still ? leanOver.Off : leanWish is { } shown && now - shown.At < 150;
        var skinAt = vertex >= 0 && skinPicker.SkinTarget(actor, vertex, out var skin) ? (At: skin.Centre, On: skin.Screen, Near: .05f) : (At: target.Centre, On: target.Screen, Near: .12f);
        var beside = Vector2.Distance(mouse, skinAt.On);
        var there = LeanSeenAt(seen, camera, way);
        var flesh = false;
        if(there is { } at) foreach(var (a, b, thick) in leanView.LeanSkinOf(actor)) if(SegmentTo(at, a, b) < thick + .012f && !(resting != 0 && LeanArmHas(actor, resting, at))) { flesh = true; break; }
        // (in front of them: only what's there to bump into - not a sword on their back, a bag, a strand of hair)
        var before = there is { } front && !flesh && Vector3.Distance(camera, skinAt.At) - Vector3.Distance(camera, front) > (was ? .02f : .04f) &&
            BGCollisionModule.RaycastMaterialFilter(camera, way, out var hit, 30f) && MathF.Abs(Vector3.Distance(camera, hit.Point) - Vector3.Distance(camera, front)) < .12f;
        var off = LeanTakes(was, there != null, flesh || there is { } spot && Vector3.Distance(skinAt.At, spot) < skinAt.Near, before, beside,
            Vector3.Cross(skinAt.At - camera, way).Length(), pickUnderCursor * uiScale(), Math.Clamp(config.PickDistance, 2f, 200f) * uiScale(), ref leanBesideAt, now);
        if(off && there is { } on && leanView.LeanOnSomeone(me.Address, on)) off = false;
        leanOver = (actor, off, now);
        return off;
    }
    private (nint Actor, bool Off, long At) leanOver;            // (the mouse by someone's body: is it on something else?)

    private long leanBesideAt;                                   // (since when it's been next to them)

    internal sealed record LeanWish(LeanSpot Spot, LeanHand Plan, int Side, bool Far, long At, long Planned);
    private LeanWish? leanWish;
    internal LeanWish? Wish => Volatile.Read(ref leanWish);

    internal void Slide(nint me, int leanSide) {
        if(leans.At(me, leanSide) is not { Going: false } held) mouseOwner.End(MouseOwner.Kind.Lean);
        else if(propHands.RpArmOf(me, leanSide) is { } arm && Root(me, out var rootAt, out _, out _)) {
            // (the crouch key held, the wheel's how far you're bent)
            var wheel = phoneMouse.CrouchHasWheel ? 0 : ImGui.GetIO().MouseWheel;
            held.TurnWheel(wheel, leanSide);
            leanTurned |= wheel != 0;
            var now = Environment.TickCount64;
            var mouse = ImGui.GetMousePos();
            if(Vector2.DistanceSquared(mouse, leanMouse) > .2f) { LeanDrag(mouse - leanMouse, held); (leanMouse, leanMoved) = (mouse, now); }
            if((leanTurned || now - leanMoved < 250) && GameGui.WorldToScreen(leanAt, out var on)) {
                var before = leanSeen.Patch;
                var spot = LeanUnder(me, on, rootAt, held);
                if(spot != null) { leanView.LeanLookWide(me, spot.At);
                    var again = held.TrackKeep(spot.At);
                    spot = LeanNext(me, leanSide, spot with { Keep = again ? standing.Keep(me, spot.At) : MathF.Max(.10f, held.Keep + Vector3.Dot(spot.At - held.Stands, held.Way)), Seen = spot.Seen });
                }
                // (a new look at it, or turned: put there - if it's got to and nobody's there)
                if(spot != null && (leanTurned || !ReferenceEquals(before, leanSeen.Patch) && now - leanPutAt >= 30) && (leanTurned || Vector3.Distance(spot.At, held.At) > .004f || Vector3.Dot(spot.Out, held.Out) < .995f || spot.Thick > 0 != held.Thick > 0) && !leanView.LeanOnSomeone(me, spot.Seen)) { leanPutAt = now; leanTurned = false; plans.LeanPut(me, leanSide, arm, held, spot); }
            }
        }
    }
}

    // ---- the preview: your own hand's ghost, put there

internal sealed class LeanPreview(Settings config, Leans leans, LeanPicker picker, Grips grips, PropHands propHands, HandPoser handPoser,
    Overlay overlay, GhostPicture ghosts) {
    private float leanGhostLit;
    private int leanGhostSide = -1;
    private hkQsTransformf[] leanGhostPose = Array.Empty<hkQsTransformf>();
    private readonly PreviewHand[] leanGhosts = { new(0), new(1) };

    // Only the bones that draw this hand count, after the fingers have been put on the surface.
    private sealed class PreviewHand(int side) {
        private readonly GhostKept ghost = new("leaning hand's ghost");
        private (int Read, GhostHandMesh[] Meshes, Dictionary<string, int> Names) source;
        private (int Index, bool Known, hkQsTransformf Was)[] bones = [];
        private (Vector3 At, Quaternion Turn, Vector3 Scale)? root;
        private Vector3 around;
        private NativeGhostGeometry? shown;

        internal bool Capture(SkinCloud cloud, Body body, PoseView pose, Vector3 at, Quaternion turn, Vector3 scale) {
            var meshes = cloud.GhostHand[side];
            var names = BoneNames(body, pose);
            if(source != (cloud.Read, meshes, names)) {
                var used = new HashSet<int>();
                foreach(var mesh in meshes) foreach(var name in mesh.Bones)
                    if(cloud.Rest.ContainsKey(name) && names.TryGetValue(name, out var index)) used.Add(index);
                bones = used.Select(i => (i, false, default(hkQsTransformf))).ToArray();
                source = (cloud.Read, meshes, names);
                root = null;
            }
            foreach(ref var bone in bones.AsSpan()) {
                var known = PeekModel(pose, bone.Index, out var now);
                if(known == bone.Known && (!known || Skeletons.Same(bone.Was, now))) continue;
                (bone.Known, bone.Was) = (known, now);
                root = null;
            }
            if(root == (at, turn, scale)) return true;
            root = null;
            shown = null;
            if(!ghost.Capture(meshes, cloud, body, pose, at, turn, scale)) return false;
            root = (at, turn, scale);
            return true;
        }

        internal NativeGhostGeometry? Posed(Vector3 anchor) {
            if(shown != null && around == anchor) return shown;
            // The mesh may still be in the making even when the pose hasn't changed.
            if(ghost.Posed(anchor) is not { } skin) return null;
            around = anchor;
            return shown = new NativeGhostGeometry(-2 - side, skin);
        }
    }

    /// <summary>(The bone update) the ghost's bones: a copy of yours, that hand put there.</summary>
    internal void LeanGhost() {
        var now = Environment.TickCount64;
        var wish = picker.Wish;
        var on = wish != null && now - wish.At < 120 && config.ShowHandPreview && ghosts.PictureOn && overlay.Up;
        var dt = Math.Clamp(lastDt, 0, .1f);
        // (one hand to the other: out first)
        if(on && wish!.Side != leanGhostSide) { if(leanGhostLit < .1f) { leanGhostSide = wish.Side; leanGhostLit = 0; } else on = false; }
        leanGhostLit += ((on ? 1 : 0) - leanGhostLit) * (1 - MathF.Exp(-20 * dt));
        if(!on) { if(leanGhostLit < .04f) overlay.Hide(OverlayLayer.Lean); return; }
        try { LeanGhostPose(wish!, now); } catch(Exception ex) { picker.HideWish(); overlay.Hide(OverlayLayer.Lean); Log.Warning(ex, "[hands] the preview on an object"); }
    }

    /// <summary>A hand put there with its whole arm, straight, as one piece: some of its skin hangs from the forearm's bones - left behind, that was
    /// drawn out into an arm. (Past the wrist it fades, as in any preview.)</summary>
    private unsafe bool LeanGhostPut(Body body, PoseView pose, int side, int upper, int hand, Vector3 wristTo, Vector3 fingersTo, Vector3 palmTo, HashSet<int> touched) {
        ResetToReference(body, pose, upper, touched);
        if(!Read(pose, hand, out var wrist, out _) || !handPoser.PalmNormal(body, pose, side, out var palm, out var fingers, out _)) return false;
        RotateSubtree(body, pose, upper, wrist, TurnFrame(Vector3.Normalize(fingers), Vector3.Normalize(palm), fingersTo, palmTo), touched);
        MoveSubtree(body, pose, upper, wristTo - wrist, touched);
        return true;
    }

    private unsafe void LeanGhostPose(LeanPicker.LeanWish wish, long now) {
        if(leans.Self is not { } me || Pose(me.Address, out _) is var source && (source == null || source->ModelInSync == 0) || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale) ||
           Skin(me.Address) is not { } cloud || cloud.GhostHand[wish.Side].Length == 0) return;
        var arm = propHands.RpArmOf(me.Address, wish.Side);
        if(arm == null && wish.Plan.Thick > 0) return;
        var count = source->ModelPose.Length;
        if(count is <= 0 or > 4096) return;
        if(leanGhostPose.Length < count) leanGhostPose = new hkQsTransformf[count];
        new ReadOnlySpan<hkQsTransformf>(source->ModelPose.Data, count).CopyTo(leanGhostPose);
        var body = HandBody(me.Address);
        var (side, plan) = (wish.Side, wish.Plan);
        var s = SideName[side];
        fixed(hkQsTransformf* storage = leanGhostPose) {
            var scratch = *source;
            scratch.ModelPose.Data = storage;
            var copy = PoseView.Copy(&scratch);
            int upper = BoneIndex(body, copy, $"j_ude_a_{s}"), hand = BoneIndex(body, copy, $"j_te_{s}");
            if(upper < 0 || hand < 0) return;
            using var lent = Spare.Set(out HashSet<int> touched);
            var toModel = Quaternion.Inverse(rootTurn);
            if(!LeanGhostPut(body, copy, side, upper, hand, Vector3.Transform(plan.Wrist - rootAt, toModel) / rootScale, Vector3.Transform(plan.HandWay, toModel), Vector3.Transform(plan.PalmWay, toModel), touched)) return;
            if(propHands.RpFormOf(body, copy, side) is { } form) {
                var shape = plan.Thick > 0 && arm is { } held ? grips.For(LeanRoundHow(plan.Thick), held.Form ?? form, held.HandLength * held.WorldScale, 1, 0).Shape : null;
                handPoser.PoseSignFingers(body, copy, side, shape ?? plan.PreviewShape(form), touched);
            }
            if(!leanGhosts[side].Capture(cloud, body, copy, rootAt, rootTurn, rootScale)) return;
        }
        if(leanGhosts[side].Posed(plan.At) is not { } geometry) return;
        var pulse = wish.Far ? .45f + .55f * (.5f + .5f * MathF.Sin(now % 800 / 800f * MathF.Tau)) : 1f;
        ghosts.ShowGhost(OverlayLayer.Lean, geometry, plan.At,
            new Vector4(wish.Far ? config.HandPreviewFarColor : config.HandPreviewColor, .66f * leanGhostLit * pulse), now);
    }
}

// The UI step brings the hands, the body and the mouse together. StandingBody already asks Leans where the hands are.
internal sealed class LeanFrame(Settings config, Leans leans, LeanAgain leanAgain, LeanPicker picker, LeanPoses poses, StandingBody standing,
    PropPack propPack, Props props, PropHands propHands, MouseOwner mouseOwner, Dictionary<string, RemotePlayer>.ValueCollection pairs) {
    /// <summary>(The UI, every frame) yours slid along and let go of; pairs' as they've said.</summary>
    internal void UpdateLeans() {
        // (where you've stepped to: not kept in a fight, switched off. The crouch key's level: till you walk off)
        var mine = leans.Self?.Address ?? 0;
        leans.Follow(mine);
        standing.Yours(mine, !config.Enabled || !config.GrabObjects || BetweenAreas || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]);
        if(mine != 0 && config.Enabled) leanAgain.PutBack(mine);
        var leanSide = leans.LeanSide();
        if(!leans.Any && leanSide < 0 && !pairs.Any(r => r.Standing.Leans is { Length: > 0 })) return;
        var me = leans.Self?.Address ?? 0;
        if(!config.Enabled || me == 0 || BetweenAreas) { leans.Clear(); mouseOwner.End(MouseOwner.Kind.Lean); return; }
        foreach(var remote in pairs) {
            if(remote.Owner == 0 || remote.Owner == me || !ObjectAlive(remote.Owner) || !Root(remote.Owner, out var theirsAt, out _, out _)) continue;
            for(var side = 0; side < 2; side++) {
                LeanSaid? said = null;
                foreach(var one in remote.Standing.Leans ?? Array.Empty<LeanSaid>()) if(one.Side == side) said = one;
                var has = leans.At(remote.Owner, side);
                if(said == null) { has?.LetGo(); continue; }
                if(!propPack.Ready() || props.LeftOut(remote.Owner)) continue;
                props.SceneNow();
                if(has == null || has.Going) leans.Rest(remote.Owner, side, has = new LeanHand { Theirs = true });
                if(has.Heard(said)) continue;
                var pole = said.Thick > 0 && MathF.Abs(said.Along.Y) > .6f && ((remote.Standing.Stood?.Round ?? 0) >> side & 1) == 0;
                has.FromPair(said, StandingBody.LeanTheirs(remote, theirsAt) + said.At, pole);
            }
        }
        if(leanSide >= 0) picker.Slide(leans.Slid, leanSide);
        var dt = Math.Clamp(lastDt, 0, .1f);
        // All the new hands are in. Removing one leaves the enumerator valid.
        foreach(var (key, lean) in leans) {
            if(!ObjectAlive(key.Who)) { leans.Forget(key.Who, key.Side); continue; }
            var known = propHands.RpArmOf(key.Who, key.Side);
            if(!lean.Going && known is { } arm && LeanPoses.LeanArm(key.Who, key.Side, arm) is { } b) {
                // (walked off from it, turned away)
                if(lean.Wrist == Vector3.Zero) lean.LocateWrist(poses.LeanWristOf(key.Who, lean, arm, b));
                var lacks = standing.Short(key.Who, key.Side) ?? MathF.Max(0, Vector3.Distance(lean.Wrist, b.Shoulder) - arm.Length * b.Scale);
                var back = Vector3.Transform(lean.At - b.Shoulder, Quaternion.Inverse(b.Frame)).Z < -.36f * arm.Length * b.Scale;
                // (on the way to it yet: it may well be behind)
                var far = lacks > .06f && Environment.TickCount64 - lean.SlidAt > 100 || back && standing.ToGo(key.Who) <= .05f;
                // (a pair's: they say when it's let go of. Only on their way here yet, as they're seen: it waits)
                if(lean.Theirs && lacks < .6f * arm.Length * b.Scale) far = false;
                lean.OutOfReach(far, dt);
            }
            if(!lean.Going) continue;
            if(lean.FadeOut(dt) || known is null or { Weight: <= 0 }) leans.Forget(key.Who, key.Side);
        }
    }
}
