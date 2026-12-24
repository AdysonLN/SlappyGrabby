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
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using ConditionFlag = Dalamud.Game.ClientState.Conditions.ConditionFlag;

namespace GrabbySlappy;

// A hand on whatever's there: a wall, a table, its edge, a rail. Taken hold of as a body is - the grab key and the hand's button, dragged along,
// kept by the hand lock. Where: by what's seen under the mouse (the scene's depth: RpSurface.cs), the game's collision only where that says
// nothing. The arm's the props' (RpProps.cs); each finger's closed till it touches what's under it.
public sealed partial class Plugin {
    /// <summary>What's under the mouse: a spot, its facing, and what's round it. Points: the world's.
    /// Thick: it's a bar (a rail, a pole, the back of a chair), half that thick, along Along - and At its middle.</summary>
    internal sealed record LeanSpot(Vector3 At, Vector3 Out, Vector3[] Points, Vector3[] Facing, float Thick = 0, Vector3 Along = default) { public Vector3 Seen { get; init; } = At; public float Keep { get; init; } }

    private sealed class LeanHand {
        public Vector3 At, Out, Fingers;                         // (the world's: where the palm's on it, which way that faces, which way the fingers go. A bar's: its middle, and which way round it the hand is)
        public float Thick;                                      // (...a bar: half as thick as it is)
        public Vector3 Along, ShownAlong;
        public float[] Bends = (float[])LeanFlat.Clone();        // (the thumb's rise, then each finger's three: LeanFingers)
        public Vector3 ShownAt, ShownOut, ShownFingers;          // (...eased)
        public readonly float[] ShownBends = new float[LeanBends];
        public readonly float[] Shape = new float[84];
        public bool Shown, Going, Theirs;
        public float Turn, FarFor, GoneFor, Short, Cost;
        public long Bar;                                         // (round a glass that stands there: RpAtTheBar.cs)
        public float Level;                                      // (a pair's: how far bent over it)
        public Vector3 Way, WayFor;                              // (which way it is from them, level; for which spot)
        public bool Flat => Thick > 0 || Out.Y > .5f;            // (leant over, not against)
        public float Keep;                                       // (how far off it the hips stay, going up to it: SurfaceBody.cs)
        public Vector3 Wrist, HandWay, PalmWay;                  // (the hand there, the world's: its wrist, its fingers' way, its palm's)
        public object? Said;
        public void Take(LeanHand plan) => (At, Out, Fingers, Bends, Thick, Along, Wrist, HandWay, PalmWay, Keep) = (plan.At, plan.Out, plan.Fingers, plan.Bends, plan.Thick, plan.Along, plan.Wrist, plan.HandWay, plan.PalmWay, plan.Keep);
    }
    private const float LeanSlack = .03f;                        // (metres short that don't show)

    private const int LeanBends = 13;
    private const float LeanAlong = .72f, LeanDeep = .150f;      // (where a palm touches: along the hand and out of it, in its own lengths)
    private const float LeanRound = .15f;                        // (how far round the spot it's looked at, metres)
    private static readonly float[] LeanFlat = { 4, 2, 8, 12, 1, 7, 11, 2, 9, 13, 4, 12, 18 };
    private static readonly float[] LeanLoose = { 10, 14, 36, 50, 15, 38, 52, 17, 42, 57, 20, 47, 64 };
    private static readonly float[] LeanFan = { 0, 6, 1.5f, -3, -8 };
    private readonly Dictionary<(nint Who, int Side), LeanHand> leans = new();
    private int leanSide = -1;                                   // (the hand put there by the button that's down)
    private long leanLooks;                                      // (when it was last looked for)
    private (DepthPatch? Patch, LeanSpot? Spot) leanSeen;
    private long leanPutAt, leanTriedAt;
    private int leanTries = -1;                                  // (the hand whose button's down, not on anything yet)

    // ---- what's there

    /// <summary>Each place's facing, by those round it, toward the eye.</summary>
    internal static Vector3?[] SurfaceFacing(Vector3?[] places, int side, Vector3 eye, int by = 2) {
        var facing = new Vector3?[places.Length];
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

    /// <summary>The spot in the middle of a patch. own: what's the hand itself; at: where it's to be, that being in front.</summary>
    internal static LeanSpot? LeanFrom(Vector3?[] places, int side, Vector3 eye, Func<Vector3, bool>? own = null, Vector3? at = null) {
        if(own != null) places = Array.ConvertAll(places, p => p is { } q && own(q) ? null : p);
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
        if((middle ?? at) is not { } spot) return null;
        if(LeanBar(places, spot, eye) is { } bar) return bar;
        var facing = SurfaceFacing(places, side, eye);
        var points = new List<Vector3>();
        var ways = new List<Vector3>();
        for(var i = 0; i < places.Length; i++) if(places[i] is { } p && facing[i] is { } n && Vector3.Distance(p, spot) < LeanRound * 1.5f) { points.Add(p); ways.Add(n); }
        // its facing: the one most of what's right there has (by an edge: the top or the front, not something between), then as much of
        // what's under a palm as goes with it
        var close = new List<int>();
        for(var within = .03f; within < .1f && close.Count < 8; within *= 1.6f) {
            close.Clear();
            for(var i = 0; i < points.Count; i++) if(Vector3.Distance(points[i], spot) < within) close.Add(i);
        }
        // (nothing to tell its facing by - a leaf, a chain: toward you)
        if(close.Count == 0) return new LeanSpot(spot, SafeNormal(eye - spot, Vector3.UnitY), Array.Empty<Vector3>(), Array.Empty<Vector3>());
        Vector3 first = default;
        var most = 0f;
        foreach(var i in close) {
            var alike = 0f;
            foreach(var j in close) if(Vector3.Dot(ways[i], ways[j]) > .94f) alike += 1.2f - Vector3.Distance(points[j], spot) * 10;
            if(alike > most) (most, first) = (alike, ways[i]);
        }
        var ways_ = Vector3.Zero;
        for(var i = 0; i < points.Count; i++) {
            var off = points[i] - spot;
            if(off.Length() < .055f && Vector3.Dot(ways[i], first) > .84f && MathF.Abs(Vector3.Dot(off, first)) < .018f) ways_ += ways[i];
        }
        var out_ = SafeNormal(ways_, first);
        // (on what stands out the most under it, not through that)
        var high = 0f;
        for(var i = 0; i < points.Count; i++) {
            var off = points[i] - spot;
            var up = Vector3.Dot(off, out_);
            if(up > high && up < .03f && (off - out_ * up).Length() < .045f) high = up;
        }
        return new LeanSpot(spot + out_ * (high * .8f), out_, points.ToArray(), ways.ToArray()) { Seen = spot };
    }

    /// <summary>A bar there, thin enough for a hand to go round: what's as near as the spot is a narrow band.</summary>
    private static LeanSpot? LeanBar(Vector3?[] places, Vector3 spot, Vector3 eye) {
        var look = SafeNormal(spot - eye, Vector3.UnitZ);
        var on = new List<Vector3>();
        var middle = Vector3.Zero;
        var deeper_ = new List<Vector3>();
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
        var wide = on.Select(p => Vector3.Dot(p - spot, across)).Order().ToArray();
        var longs = on.Select(p => Vector3.Dot(p - spot, along)).Order().ToArray();
        var deep = on.Select(p => Vector3.Dot(p - spot, ahead)).Order().ToArray();
        float At(float[] v, float share) => v[(int)(share * (v.Length - 1))];
        float width = At(wide, .97f) - At(wide, .03f), length = At(longs, .97f) - At(longs, .03f);
        if(width > .070f || length < .13f || length < 2.2f * width) return null;
        // (a table going on away from you isn't one: a bar goes on along itself only)
        var mid = (At(wide, .97f) + At(wide, .03f)) / 2;
        if(deeper_.Count(p => MathF.Abs(Vector3.Dot(p - spot, across) - mid) > width / 2 + .012f) > on.Count / 16) return null;
        var thick = Math.Clamp(width / 2 + .001f, .008f, .034f);
        // (the middle of it: across, between its edges; in, as far as it's thick)
        return new LeanSpot(spot + across * mid + ahead * (At(deep, .06f) + thick), -ahead, Array.Empty<Vector3>(), Array.Empty<Vector3>(), thick, along);
    }

    // ---- the fingers

    /// <summary>How far each finger closes before it's on something. points, facing: in the hand's own frame (x along the fingers, y out of the palm,
    /// z to the thumb), in palm lengths.</summary>
    private static float[] LeanFingers(RpHandForm hand, Vector3[] points, Vector3[] facing) {
        if(points.Length < 12) return (float[])LeanFlat.Clone();
        var bends = (float[])LeanLoose.Clone();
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
            var there = false;
            for(middle = first + 5; middle < first + 82; middle += 3) { if(Touches(first, middle, middle + (middle - first) * .4f, 1)) { there = true; break; } if(blind && middle > first + 30) break; }
            middle = there ? MathF.Max(middle - 3, first + 2) : first + 34;
            var tip = false;
            for(last = middle + 2; last < middle + 46; last += 4) { if(Touches(first, middle, last, 2)) { tip = true; break; } if(blind && last > middle + 14) break; }
            last = tip ? MathF.Max(last - 4, middle) : middle + 16;
            if(!on && !there && !tip) continue;                  // (nothing there: loose)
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

    private static (Vector3 First, Vector3 Second) LeanThumb(float rise) {
        var (s, c) = MathF.SinCos(rise * MathF.PI / 180);
        return (new Vector3(.70f * c, s, .714f * c), new Vector3(.86f * c, s, .51f * c));
    }

    private static void LeanShape(float[] shape, RpHandForm hand, float[] bends) {
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, bends[f * 3 - 2], bends[f * 3 - 1], bends[f * 3], LeanFan[f]);
        var (one, two) = LeanThumb(bends[0]);
        RpSetThumb(shape, hand, one, two, Vector3.UnitY);
    }

    // ---- where the hand goes for it

    /// <summary>The hand for a spot: its wrist off the shoulder, its fingers, its palm - the arm's own frame, the world's metres.</summary>
    private static (Vector3 Wrist, Vector3 Fingers, Vector3 Palm) LeanWrist(Vector3 spot, Vector3 out_, Vector3 fingers, float knuckles) {
        var n = SafeNormal(-out_, Vector3.UnitZ);
        var f = SafeNormal(fingers - n * Vector3.Dot(fingers, n), SafeNormal(Vector3.Cross(n, Vector3.UnitX), Vector3.UnitY));
        return (spot - (f * LeanAlong + n * LeanDeep) * knuckles, f, n);
    }

    private (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArm(nint who, int side, RpArm arm) {
        if(arm.Length < .01f || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return null;
        return (rootAt + Vector3.Transform(arm.Shoulder * rootScale, rootTurn), Quaternion.Normalize(rootTurn * arm.Heading), MathF.Max(rootScale.Y, .05f), side == 0 ? 1f : -1f);
    }

    /// <summary>The way the fingers go on it, easiest for that arm: up a wall, away from you on a table, unless that's a strain. Short: how much it
    /// lacks to get there, leant over as far as you go.</summary>
    private (Vector3 Way, float Short, float Cost)? LeanFingersFor(nint who, int side, RpArm arm, Vector3 at, Vector3 out_, float turn, float keep) {
        if(LeanArmTo(who, side, arm, at + out_ * .02f, keep, out_.Y > .5f) is not { } b) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        var toTable = HandPlace.Arm / (arm.Length * b.Scale);
        Vector3 spot = Own(at - b.Shoulder), facing = Own(out_);
        var flat = new Vector3(at.X - b.Shoulder.X, 0, at.Z - b.Shoulder.Z);
        var ahead = SafeNormal(flat, Vector3.Transform(Vector3.UnitZ, b.Frame));
        var wish = MathF.Abs(out_.Y) < .6f ? Vector3.UnitY : ahead;
        var first = SafeNormal(wish - out_ * Vector3.Dot(wish, out_), SafeNormal(ahead - out_ * Vector3.Dot(ahead, out_), Vector3.UnitX));
        Vector3? best = null;
        float least = float.MaxValue, lacks = 0;
        for(var k = -11; k <= 12; k++) {
            var way = Vector3.Transform(first, Quaternion.CreateFromAxisAngle(out_, k * 15 * MathF.PI / 180));
            var (wrist, f, n) = LeanWrist(spot, facing, Own(way), knuckles);
            // (what's past it: as near as it comes)
            var over = MathF.Max(0, wrist.Length() - .975f * arm.Length * b.Scale);
            var at_ = over > 0 ? wrist * (.97f * arm.Length * b.Scale / wrist.Length()) : wrist;
            var cost = arm.Placed.Arm.Try(GripOf(HandPlace.Shoulder + at_ * toTable, f, n), f, n) + .16f * MathF.Abs(k * 15) + 500 * over;
            if(cost < least) (least, best, lacks) = (cost, way, over);
        }
        // (behind you: an arm goes there, but not to lean on anything)
        if(spot.Z < -.30f * arm.Length * b.Scale) lacks += .2f;
        return best is { } found ? (Vector3.Transform(found, Quaternion.CreateFromAxisAngle(out_, turn)), lacks, least) : null;
    }

    /// <summary>Round a bar: the way round that's easiest for that arm, either end of it up. Null: it doesn't get there.</summary>
    private (Vector3 Along, Vector3 Side, float Short, float Cost)? LeanRoundFor(nint who, int side, RpArm arm, LeanSpot bar, float turn) {
        if(LeanArmTo(who, side, arm, bar.At + bar.Out * .05f, bar.Keep, true) is not { } b || arm.Form is not { } form) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        var toTable = HandPlace.Arm / (arm.Length * b.Scale);
        var grip = Own(bar.At - b.Shoulder);
        if(!LeanRoundReady(bar.Thick, form, knuckles)) return null;   // (a moment, the first time)
        var hold = RpGripFor(LeanRoundHow(bar.Thick), form, knuckles, 1, 0);
        float least = float.MaxValue, lacks = 0;
        (Vector3, Vector3)? best = null;
        foreach(var way in new[] { 1f, -1f }) {
            var along = Own(bar.Along) * way;
            var first = RpAcross(along, Vector3.UnitY, Vector3.UnitZ);
            for(var k = 0; k < 24; k++) {
                var round = Vector3.Transform(first, Quaternion.CreateFromAxisAngle(along, k * MathF.PI / 12));
                var (w, f, n) = hold.Hand(grip, along, round, knuckles);
                var over = MathF.Max(0, w.Length() - .975f * arm.Length * b.Scale);
                if(over > 0) w *= .97f * arm.Length * b.Scale / w.Length();
                // (the palm from your own side of it, or from above: not reaching round behind it)
                var from = Math.Max(0, .25f - Vector3.Dot(-n, SafeNormal(-grip, -Vector3.UnitZ))) * 14 + Math.Max(0, n.Y) * 8;
                var cost = arm.Placed.Arm.Try(GripOf(HandPlace.Shoulder + w * toTable, f, n), f, n) + from + 500 * over;
                if(cost < least) (least, best, lacks) = (cost, (along, round), over);
            }
        }
        if(best is not { } found) return null;
        Vector3 World(Vector3 way) => Vector3.Transform(OwnSide(way, b.Outward), b.Frame);
        var axis = World(found.Item1);
        if(grip.Z < -.30f * arm.Length * b.Scale) lacks += .2f;
        return (axis, Vector3.Transform(World(found.Item2), Quaternion.CreateFromAxisAngle(axis, turn)), lacks, least);
    }

    private static bool LeanRoundReady(float thick, RpHandForm form, float knuckles) => rpGripsAtOnce || RpGripReady(LeanRoundHow(thick), form, knuckles, 1, 0);
    private static RpHow LeanRoundHow(float thick) => new(RpHoldKind.Wrap, MathF.Round(thick * 500) / 500, Second: true);

    /// <summary>How that hand would be on it. Null: it can't be told yet. lean.Short: how far it is from getting there.</summary>
    private LeanHand? LeanPlan(nint who, int side, RpArm arm, LeanSpot spot, float turn) {
        if(arm.Form is not { } form) return null;
        var lean = new LeanHand { Turn = turn, At = spot.At, Out = spot.Out, Keep = spot.Keep };
        if(LeanArmTo(who, side, arm, spot.At, spot.Keep, spot.Thick > 0 || spot.Out.Y > .5f) is not { } b) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => OwnSide(Vector3.Transform(way, back), b.Outward);
        Vector3 World(Vector3 way) => Vector3.Transform(OwnSide(way, b.Outward), b.Frame);
        var knuckles = arm.HandLength * b.Scale;
        Vector3 wrist, f, n;
        if(spot.Thick > 0) {
            if(LeanRoundFor(who, side, arm, spot, turn) is not { } round) return null;
            (lean.Fingers, lean.Along, lean.Thick, lean.Short, lean.Cost) = (round.Side, round.Along, spot.Thick, round.Short, round.Cost);
            (wrist, f, n) = RpGripFor(LeanRoundHow(spot.Thick), form, knuckles, 1, 0).Hand(Own(spot.At - b.Shoulder), Own(lean.Along), Own(lean.Fingers), knuckles);
        } else {
            if(LeanFingersFor(who, side, arm, spot.At, spot.Out, turn, spot.Keep) is not { } way) return null;
            (lean.Fingers, lean.Short, lean.Cost) = (way.Way, way.Short, way.Cost);
            (wrist, f, n) = LeanWrist(Own(spot.At - b.Shoulder), Own(spot.Out), Own(lean.Fingers), knuckles);
            // what's there, as the hand has it
            var thumb = Vector3.Cross(n, f);
            Vector3 In(Vector3 v) => new(Vector3.Dot(v, f), Vector3.Dot(v, n), Vector3.Dot(v, thumb));
            lean.Bends = LeanFingers(form, Array.ConvertAll(spot.Points, p => In(Own(p - b.Shoulder) - wrist) / knuckles), Array.ConvertAll(spot.Facing, w => In(Own(w))));
        }
        (lean.Wrist, lean.HandWay, lean.PalmWay) = (b.Shoulder + World(wrist), World(f), World(n));
        return lean;
    }

    /// <summary>...and it goes there, if it gets there.</summary>
    private bool LeanPut(nint who, int side, RpArm arm, LeanHand lean, LeanSpot spot) {
        if(LeanPlan(who, side, arm, spot, lean.Turn) is not { Short: <= LeanSlack } plan) return false;
        lean.Take(plan);
        return true;
    }

    /// <summary>(The bone update) the arm made ready to be posed there.</summary>
    private void LeanAim(nint who, int side, RpArm arm, LeanHand lean) {
        if(arm.Form is not { } form || LeanArm(who, side, arm) is not { } b) return;
        (arm.ShoulderWorld, arm.FrameWorld, arm.Carried) = (b.Shoulder, b.Frame, null);
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => OwnSide(Vector3.Transform(way, back), b.Outward);
        Vector3 World(Vector3 way) => Vector3.Transform(OwnSide(way, b.Outward), b.Frame);
        var dt = Math.Clamp(lastDt, 0, .1f);
        if(!lean.Shown) {
            // (from a little off it, onto it)
            (lean.ShownAt, lean.ShownOut, lean.ShownFingers, lean.ShownAlong, lean.Shown) = (lean.At + lean.Out * .07f, lean.Out, lean.Fingers, lean.Along, true);
            LeanLoose.CopyTo(lean.ShownBends, 0);
        }
        var far = Vector3.Distance(lean.At, lean.ShownAt);
        lean.ShownAt = Vector3.Lerp(lean.ShownAt, lean.At, MathF.Min(1 - MathF.Exp(-dt * 11), 2.2f * dt / MathF.Max(far, 1e-5f)));
        var turns = 1 - MathF.Exp(-dt * 10);
        lean.ShownOut = SafeNormal(Vector3.Lerp(lean.ShownOut, lean.Out, turns), lean.Out);
        lean.ShownFingers = SafeNormal(Vector3.Lerp(lean.ShownFingers, lean.Fingers, turns), lean.Fingers);
        lean.ShownAlong = lean.ShownAlong == Vector3.Zero ? lean.Along : SafeNormal(Vector3.Lerp(lean.ShownAlong, lean.Along, turns), lean.Along);
        // (the fingers last, as it lands)
        var closes = 1 - MathF.Exp(-dt * (far > .05f ? 4 : 13));
        for(var i = 0; i < LeanBends; i++) lean.ShownBends[i] += (lean.Bends[i] - lean.ShownBends[i]) * closes;
        // (a way to go: lifted off it, not dragged through what stands there. Coming off: off it first)
        var lift = far > .03f ? MathF.Min(.045f, (far - .03f) * .45f) : 0;
        if(lean.Going) lift = .07f * SmoothStep(1 - arm.Weight);
        var spot = lean.ShownAt + lean.ShownOut * lift;
        var knuckles = arm.HandLength * b.Scale;
        var bar = lean.Thick > 0;
        var hold = bar ? RpGripFor(LeanRoundHow(lean.Thick), form, knuckles, 1, 0) : new RpGripped(new RpHow(RpHoldKind.Palm, 0), lean.Shape, new Vector3(LeanAlong, LeanDeep, 0), Vector3.UnitY, Vector3.UnitX);
        var (wrist, f, n) = bar ? hold.Hand(Own(spot - b.Shoulder), Own(lean.ShownAlong), Own(lean.ShownFingers), knuckles) : LeanWrist(Own(spot - b.Shoulder), Own(lean.ShownOut), Own(lean.ShownFingers), knuckles);
        var type = bar ? "lean round" : "lean";
        if(arm.Type != type) {
            if(arm.Weight > .2f && arm.Hold != null) { arm.Was = (arm.WristOwn, RpFrame(arm.Fingers, arm.Palm), arm.ShapeNow ?? arm.Hold.Shape); arm.Turned = 0; }
            arm.Placed.Arm.Reset();
            arm.Placed.Solved = false;
            (arm.NaturalPalm, arm.WasAway, arm.Off) = (Vector3.Zero, 0, Vector3.Zero);
        }
        (arm.Type, arm.Second, arm.Hold, arm.HoldFor, arm.HoldPalm) = (type, true, hold, (1, b.Scale, form), arm.HandLength);
        if(!bar) LeanShape(lean.Shape, form, lean.ShownBends);
        arm.WristOwn = OwnSide(wrist, b.Outward) / (arm.Length * b.Scale);
        arm.Fingers = OwnSide(f, b.Outward);
        arm.Palm = OwnSide(n, b.Outward);
        RpOverTo(arm);
        arm.ShapeNow = RpShapeNow(arm, hold, 0);
        arm.GripWorld = spot;
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (b.Shoulder + World(wrist), World(f), World(n));
    }

    // ---- the mouse

    /// <summary>The way the mouse points, from the camera.</summary>
    private static bool MouseRay(Vector2 mouse, out Vector3 camera, out Vector3 way) {
        way = default;
        var view = ImGui.GetMainViewport();
        if(!CameraPosition(out camera) || RpViewNow() is not { } m || !Matrix4x4.Invert(Matrix4x4.CreateTranslation(camera) * m, out var back)) return false;
        var uv = (mouse - view.Pos) / view.Size;
        var p = Vector4.Transform(new Vector4(uv.X * 2 - 1, 1 - uv.Y * 2, .5f, 1), back);
        way = new Vector3(p.X, p.Y, p.Z) / p.W;
        if(Vector3.Dot(way, new Vector3(m.M14, m.M24, m.M34)) < 0) way = -way;
        way = SafeNormal(way, Vector3.UnitZ);
        return float.IsFinite(way.LengthSquared());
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
    internal static Vector3 LeanDragged(Vector3 was, Vector3 at, Vector3 out_, Vector3 camera, Vector3 way) {
        var down = Vector3.Dot(way, out_);
        // (looked at too flat, or off the end of it: as far off as it was)
        if(down < -.08f && camera + way * (Vector3.Dot(at - camera, out_) / down) is var to && Vector3.Distance(to, was) < .4f && Vector3.Dot(to - camera, way) > 0) return to;
        return camera + way * Vector3.Distance(camera, was);
    }

    private (LeanSpot? From, LeanSpot? To) leanRoomed;
    private void LeanLookWide(nint me, Vector3 at) {
        if(Volatile.Read(ref surfaceWish) is not { } wish || RpViewNow() is not { } through || !CameraPosition(out var camera)) return;
        if(LeanWideWish(me, at, new Vector3(through.M12, through.M22, through.M32).Length() / 2, camera) is { } wide) Volatile.Write(ref surfaceWish, wish with { Wide = wide });
    }

    /// <summary>What's under the mouse to put a hand on - as last seen, and looked at again.</summary>
    private LeanSpot? LeanUnder(Vector2 mouse, Vector3 near, LeanHand? sliding, RpArm? arm) {
        var now = Environment.TickCount64;
        leanLooks = now;
        var view = ImGui.GetMainViewport();
        if(!MouseRay(mouse, out var camera, out var way)) return null;
        if(!surfaceBroken && !ImGui.GetIO().KeyShift && GhostHostReady(now) && view.Size.Y > 1 && RpViewNow() is { } through) {
            var tall = new Vector3(through.M12, through.M22, through.M32).Length() / 2;
            var far = MathF.Max(sliding != null ? Vector3.Distance(camera, sliding.At) : surfaceFar, .4f);
            Volatile.Write(ref surfaceWish, new SurfaceWish((mouse - view.Pos) / view.Size, Math.Clamp(LeanRound * tall / far, .02f, .45f), near, now));
            if(Volatile.Read(ref surfaceSeen) is { } seen && now - seen.At < 300) {
                if(ReferenceEquals(leanSeen.Patch, seen.Patch) && leanSeen.Spot != null) return leanSeen.Spot;
                const int side = DepthProbe.Side;
                var places = new Vector3?[side * side];
                for(var y = 0; y < side; y++) for(var x = 0; x < side; x++) places[y * side + x] = seen.Patch[x, y];
                if(places[side / 2 * side + side / 2] is { } m) surfaceFar = Math.Clamp(Vector3.Distance(camera, m), .4f, 12);
                Func<Vector3, bool>? own = null;
                Vector3? at = null;
                if(sliding != null && arm != null) {
                    // (the hand itself, and its arm, over what it's on)
                    Vector3 wrist = arm.WristWorld, tips = wrist + arm.FingersWorld * (.21f * arm.WorldScale), elbow = Vector3.Lerp(arm.ShoulderWorld, wrist, .5f) - Vector3.UnitY * .1f;
                    own = p => Vector3.Dot(p - sliding.At, sliding.Out) > .006f && MathF.Min(SegmentTo(p, wrist, tips), SegmentTo(p, elbow, wrist)) < .12f;
                    var down = Vector3.Dot(way, sliding.Out);
                    if(down < -.05f) at = camera + way * (Vector3.Dot(sliding.At - camera, sliding.Out) / down);
                }
                var spot = LeanFrom(places, side, camera, own, at);
                // (all hand: along what it's on, as that goes on)
                if(spot == null && at is { } on && Vector3.Distance(on, sliding!.At) < .25f) spot = new LeanSpot(on, sliding.Out, Array.Empty<Vector3>(), Array.Empty<Vector3>());
                leanSeen = (seen.Patch, spot);
                if(spot != null) return spot;
            }
        }
        if(!BGCollisionModule.RaycastMaterialFilter(camera, way, out var hit, 30f)) return null;
        return new LeanSpot(hit.Point, RpNormal(hit, way), Array.Empty<Vector3>(), Array.Empty<Vector3>());
    }

    /// <summary>(The grab key held, nobody under the mouse) your hand there, as it'd be - the preview a body's grabbed with; clicked, it goes.</summary>
    private void LeanHover(Vector2 mouse) {
        if(!config.GrabObjects || leanSide >= 0 || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out _, out _) || !RpReady()) return;
        RpSceneNow();
        RequestSkin(me.Address, ghostHand: true);
        var now = Environment.TickCount64;
        if(LeanUnder(mouse, rootAt, null, null) is not { } spot || Vector3.Distance(spot.At, rootAt) > 6 || RpOnSomeone(spot.At) || !RpTrack(me.Address)) return;
        LeanLookWide(me.Address, spot.At);
        // (the same look, the same spot: how near you can go is known a moment later)
        var keep = LeanKeep(me.Address, spot.At);
        if(leanRoomed.From is { } known && ReferenceEquals(known, spot) && MathF.Abs(leanRoomed.To!.Keep - keep) < .05f) spot = leanRoomed.To;
        else { var with = spot with { Keep = keep, Seen = spot.Seen }; leanRoomed = (spot, with); spot = with; }
        // (held on: tried again and again till it gets there - you may be walking up to it)
        var clicked = handClicked[1] && !handClicked[0] ? 1 : handClicked[0] ? 0 : leanTries >= 0 && handDown[leanTries] ? leanTries : -1;
        leanTries = clicked;
        if(clicked >= 0) {
            if(!LeanCan(me.Address, clicked) || !rpArms.TryGetValue((me.Address, clicked), out var arm) || !handClicked[clicked] && now - leanTriedAt < 60) { if(leanWish is { } shown) leanWish = shown with { At = now }; return; }
            leanTriedAt = now;
            if(!leans.TryGetValue((me.Address, clicked), out var lean) || lean.Going) lean = new LeanHand();
            lean.Turn = 0;
            if(!LeanPut(me.Address, clicked, arm, lean, spot)) {
                if(LeanPlan(me.Address, clicked, arm, spot, 0) is { } short_) leanWish = new LeanWish(spot, short_, clicked, true, now, now);
                if(handClicked[clicked]) Log.Warning(FormattableString.Invariant($"[hands] no {SideName[clicked]} hand on what's there: {(LeanPlan(me.Address, clicked, arm, spot, 0) is { } far ? $"{far.Short:0.00} m short" : "its form or grip isn't known yet")}, {Vector3.Distance(spot.At, rootAt):0.00} m off, body measured {leanBodies.ContainsKey(me.Address)}, free {LeanFree(me.Address)}"));
                return;
            }
            Log.Warning(FormattableString.Invariant($"[hands] {SideName[clicked]} hand on what's there, {Vector3.Distance(spot.At, rootAt):0.00} m off{(spot.Thick > 0 ? $", a bar {spot.Thick * 200:0.0} cm thick" : "")}"));
            if(hands[clicked] is { } before) LetPartGo(before);
            LeanFromCrouch();
            leans[(me.Address, clicked)] = lean;
            (leanSide, lastPreviewHand, leanTries) = (clicked, clicked, -1);
            (leanAt, leanMouse, leanMoved, leanTurned) = (spot.Seen, ImGui.GetMousePos(), 0, false);
            leanWish = null;
            return;
        }
        // (worked out again for each look at what's there, twenty times a second at most)
        if(leanWish is { } had && (ReferenceEquals(had.Spot, spot) || now - had.Planned < 50)) { leanWish = had with { At = now }; return; }
        LeanHand? best = null;
        var side = -1;
        for(var one = 0; one < 2; one++) {
            if(!LeanCan(me.Address, one) || !rpArms.TryGetValue((me.Address, one), out var arm) || LeanPlan(me.Address, one, arm, spot, 0) is not { } plan) continue;
            // (the one that gets there, the easier; the one it was, unless the other's a good deal better)
            plan.Cost += (leanWish is { } last && last.Side == one ? -8 : 0) + (plan.Short > LeanSlack ? 200 : 0);
            if(best == null || plan.Cost < best.Cost) (best, side) = (plan, one);
        }
        leanWish = best == null ? null : new LeanWish(spot, best, side, best.Short > LeanSlack, now, now);
    }

    /// <summary>Is it something else that's under the mouse, not that skin next to it? By what's seen there.</summary>
    private bool LeanInstead(Vector2 mouse, nint actor, int vertex, Vector3 centre) {
        if(!config.GrabObjects || !config.UseHands || surfaceBroken || leanSide >= 0 || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out _, out _)) return false;
        LeanUnder(mouse, rootAt, null, null);                    // (looked at, for the next frames)
        if(leanSeen.Patch is not { } seen || Volatile.Read(ref surfaceSeen) is not { } last || !ReferenceEquals(last.Patch, seen) || Environment.TickCount64 - last.At > 300 || leanSeen.Spot is not { } spot || Vector2.Distance(seen.Centre, SurfaceUv(mouse)) > .03f) return false;
        // (the skin itself, what's worn over it: near that bit of it)
        var near = vertex >= 0 && SkinTarget(actor, vertex, out var skin) ? Vector3.Distance(skin.Centre, spot.Seen) < .13f : Vector3.Distance(centre, spot.Seen) < .24f;
        return !near && !RpOnSomeone(spot.Seen);
    }
    private static Vector2 SurfaceUv(Vector2 mouse) { var view = ImGui.GetMainViewport(); return (mouse - view.Pos) / view.Size; }

    // ---- the preview: your own hand's ghost, put there

    private sealed record LeanWish(LeanSpot Spot, LeanHand Plan, int Side, bool Far, long At, long Planned);
    private LeanWish? leanWish;
    private NativeGhostFrame? leanGhostFrame;
    private float leanGhostLit;
    private int leanGhostSide = -1;
    private hkQsTransformf[] leanGhostPose = Array.Empty<hkQsTransformf>();
    private readonly GhostMesh leanGhostCapture = new();
    private readonly GhostSkinMesh?[] leanGhostMesh = new GhostSkinMesh?[2];
    private Task<GhostSkinMesh?>? leanGhostWork;
    private int leanGhostFor;

    /// <summary>(The bone update) the ghost's bones: a copy of yours, that hand put there.</summary>
    private void LeanGhost() {
        var now = Environment.TickCount64;
        var wish = Volatile.Read(ref leanWish);
        var on = wish != null && now - wish.At < 120 && config.ShowHandPreview && nativeGhostHost != null;
        var dt = Math.Clamp(lastDt, 0, .1f);
        // (one hand to the other: out first)
        if(on && wish!.Side != leanGhostSide) { if(leanGhostLit < .1f) { leanGhostSide = wish.Side; leanGhostLit = 0; } else on = false; }
        leanGhostLit += ((on ? 1 : 0) - leanGhostLit) * (1 - MathF.Exp(-20 * dt));
        if(!on) { if(leanGhostLit < .04f && leanGhostFrame != null) Volatile.Write(ref leanGhostFrame, null); return; }
        try { LeanGhostPose(wish!, now); } catch(Exception ex) { leanWish = null; Volatile.Write(ref leanGhostFrame, null); Log.Warning(ex, "[hands] the preview on an object"); }
    }

    /// <summary>A hand put there with its whole arm, straight, as one piece: some of its skin hangs from the forearm's bones - left behind, that was
    /// drawn out into an arm. (Past the wrist it fades, as in any preview.)</summary>
    private unsafe bool LeanGhostPut(Body body, hkaPose* pose, int side, int upper, int hand, Vector3 wristTo, Vector3 fingersTo, Vector3 palmTo, HashSet<int> touched) {
        ResetToReference(body, pose, upper, touched);
        if(!Read(pose, hand, out var wrist, out _) || !PalmNormal(body, pose, side, out var palm, out var fingers, out _)) return false;
        RotateSubtree(body, pose, upper, wrist, TurnFrame(Vector3.Normalize(fingers), Vector3.Normalize(palm), fingersTo, palmTo), touched);
        MoveSubtree(body, pose, upper, wristTo - wrist, touched);
        return true;
    }

    private unsafe void LeanGhostPose(LeanWish wish, long now) {
        if(SelfActor() is not { } me || Pose(me.Address, out _) is var source && (source == null || source->ModelInSync == 0) || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale) ||
           !skins.TryGetValue(me.Address, out var cloud) || !cloud.Done || cloud.GhostHand[wish.Side].Length == 0 || !rpArms.TryGetValue((me.Address, wish.Side), out var arm) && wish.Plan.Thick > 0) return;
        var count = source->ModelPose.Length;
        if(count is <= 0 or > 4096) return;
        if(leanGhostPose.Length < count) leanGhostPose = new hkQsTransformf[count];
        new ReadOnlySpan<hkQsTransformf>(source->ModelPose.Data, count).CopyTo(leanGhostPose);
        var body = HandBody(me.Address);
        var (side, plan) = (wish.Side, wish.Plan);
        var s = SideName[side];
        leanGhostCapture.Skins.Clear();
        fixed(hkQsTransformf* storage = leanGhostPose) {
            var scratch = *source;
            scratch.ModelPose.Data = storage;
            handPreviewPose = &scratch;
            try {
                int upper = BoneIndex(body, &scratch, $"j_ude_a_{s}"), hand = BoneIndex(body, &scratch, $"j_te_{s}");
                if(upper < 0 || hand < 0) return;
                var touched = new HashSet<int>();
                var toModel = Quaternion.Inverse(rootTurn);
                if(!LeanGhostPut(body, &scratch, side, upper, hand, Vector3.Transform(plan.Wrist - rootAt, toModel) / rootScale, Vector3.Transform(plan.HandWay, toModel), Vector3.Transform(plan.PalmWay, toModel), touched)) return;
                if(RpFormOf(body, &scratch, side) is { } form) {
                    var shape = plan.Shape;
                    if(plan.Thick > 0) shape = RpGripFor(LeanRoundHow(plan.Thick), arm!.Form ?? form, arm.HandLength * arm.WorldScale, 1, 0).Shape ?? shape;
                    else LeanShape(shape, form, plan.Bends);
                    PoseSignFingers(body, &scratch, side, shape, touched);
                }
                if(!CaptureGhostSkin(leanGhostCapture, cloud.GhostHand[side], cloud, body, &scratch, rootAt, rootTurn, rootScale, Matrix4x4.Identity, true)) return;
            } finally { handPreviewPose = null; }
        }
        // (the mesh: made once for a hand, off this thread)
        if(leanGhostWork is { IsCompleted: true } made) {
            leanGhostWork = null;
            if(made.IsCompletedSuccessfully && made.Result != null) leanGhostMesh[leanGhostFor] = made.Result;
        }
        if(leanGhostMesh[side] is not { } mesh || !GhostSkinFits(mesh, leanGhostCapture.Skins)) {
            if(leanGhostWork == null) {
                var skinsNow = new List<GhostSkin>(leanGhostCapture.Skins);
                leanGhostFor = side;
                leanGhostWork = Task.Run(() => MakeGhostSkin(skinsNow));
            }
            return;
        }
        if(!GhostSkinBonesOf(mesh, leanGhostCapture.Skins, plan.At, out var bones)) return;
        var pulse = wish.Far ? .45f + .55f * (.5f + .5f * MathF.Sin(now % 800 / 800f * MathF.Tau)) : 1f;
        Volatile.Write(ref leanGhostFrame, new NativeGhostFrame(new NativeGhostGeometry(HandlePose, -2 - side, new GhostSkinPose(mesh, bones)), plan.At,
            new Vector4(wish.Far ? config.HandPreviewFarColor : config.HandPreviewColor, .66f * leanGhostLit * pulse), now));
    }

    /// <summary>That hand of yours has nothing else to do.</summary>
    private bool LeanCan(nint me, int side) => RpHeld(me, side) == null && toyInHand[side] < 0 && !(phoneUp && PhoneHandSide == side) && !HandBusy(side);

    private nint leanMe;
    private bool leanWasOn;
    /// <summary>(The UI, every frame) yours slid along and let go of; pairs' as they've said.</summary>
    private void UpdateLeans() {
        // (where you've stepped to: not kept in a fight, switched off. The crouch key's level: from none, the hand off)
        var mine = SelfActor()?.Address ?? 0;
        leanStayOff = !config.Enabled || !config.GrabObjects || BetweenAreas || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];
        // (GPose: your own copy there has them on now)
        if(mine != 0 && leanMe != 0 && mine != leanMe) for(var side = 0; side < 2; side++) if(leans.Remove((leanMe, side), out var its)) leans[(mine, side)] = its;
        if(mine != 0) leanMe = mine;
        var isOn = mine != 0 && LeansOn(mine);
        if(leanWasOn && !isOn || !isOn && !LeanStays(mine)) leanLevel = 0;
        leanWasOn = isOn;
        if(leans.Count == 0 && leanSide < 0 && !remotes.Values.Any(r => r.Leans is { Length: > 0 })) return;
        var me = SelfActor()?.Address ?? 0;
        if(!config.Enabled || me == 0 || BetweenAreas) { leans.Clear(); leanSide = -1; return; }
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || remote.Owner == me || !ObjectAlive(remote.Owner) || !Root(remote.Owner, out var theirsAt, out _, out _)) continue;
            for(var side = 0; side < 2; side++) {
                LeanSaid? said = null;
                foreach(var one in remote.Leans ?? Array.Empty<LeanSaid>()) if(one.Side == side) said = one;
                leans.TryGetValue((remote.Owner, side), out var has);
                if(said == null) { if(has != null) has.Going = true; continue; }
                if(!RpReady()) continue;
                RpSceneNow();
                if(has == null || has.Going) leans[(remote.Owner, side)] = has = new LeanHand { Theirs = true };
                if(ReferenceEquals(has.Said, said)) continue;
                has.Said = said;
                (has.At, has.Out, has.Fingers, has.Bends, has.Thick, has.Along, has.Keep, has.Level, has.Wrist) = (theirsAt + said.At, said.Out, said.Fingers, said.Bends, said.Thick, said.Along, said.Keep, said.Level, Vector3.Zero);
            }
        }
        if(leanSide >= 0) {
            if(!leans.TryGetValue((me, leanSide), out var held) || held.Going) leanSide = -1;
            else if(!handDown[leanSide]) { if(!handLock) held.Going = true; leanSide = -1; }
            else if(rpArms.TryGetValue((me, leanSide), out var arm) && Root(me, out var rootAt, out _, out _)) {
                // (the crouch key held, the wheel's how far you're bent)
                var wheel = crouchWheelWanted ? 0 : ImGui.GetIO().MouseWheel;
                held.Turn = Math.Clamp(held.Turn - wheel * 12 * MathF.PI / 180 * (leanSide == 0 ? 1 : -1), -2, 2);
                leanTurned |= wheel != 0;
                var now = Environment.TickCount64;
                var mouse = ImGui.GetMousePos();
                if(Vector2.DistanceSquared(mouse, leanMouse) > .2f) { LeanDrag(mouse - leanMouse, held); (leanMouse, leanMoved) = (mouse, now); }
                if((leanTurned || now - leanMoved < 250) && GameGui.WorldToScreen(leanAt, out var on)) {
                    var before = leanSeen.Patch;
                    var spot = LeanUnder(on, rootAt, held, arm);
                    if(spot != null) { LeanLookWide(me, spot.At); spot = spot with { Keep = Vector3.Distance(spot.At, held.At) < .12f ? held.Keep : LeanKeep(me, spot.At), Seen = spot.Seen }; }
                    // (a new look at it, or turned: put there - if it's got to and nobody's there)
                    if(spot != null && (leanTurned || !ReferenceEquals(before, leanSeen.Patch) && now - leanPutAt >= 30) && (leanTurned || Vector3.Distance(spot.At, held.At) > .004f || Vector3.Dot(spot.Out, held.Out) < .995f || spot.Thick > 0 != held.Thick > 0) && !RpOnSomeone(spot.At)) { leanPutAt = now; leanTurned = false; LeanPut(me, leanSide, arm, held, spot); }
                }
            }
        }
        var dt = Math.Clamp(lastDt, 0, .1f);
        foreach(var (key, lean) in leans.ToArray()) {
            if(!ObjectAlive(key.Who)) { leans.Remove(key); continue; }
            rpArms.TryGetValue(key, out var arm);
            if(!lean.Going && arm != null && LeanArm(key.Who, key.Side, arm) is { } b) {
                // (walked off from it, turned away)
                if(lean.Wrist == Vector3.Zero) lean.Wrist = LeanWristOf(lean, arm, b);
                var lacks = leanBodies.TryGetValue(key.Who, out var leant) ? leant.Short[key.Side] : MathF.Max(0, Vector3.Distance(lean.Wrist, b.Shoulder) - arm.Length * b.Scale);
                var back = Vector3.Transform(lean.At - b.Shoulder, Quaternion.Inverse(b.Frame)).Z < -.36f * arm.Length * b.Scale;
                // (on the way to it yet: it may well be behind)
                lean.FarFor = lacks > .06f || back && leant is not { ToGo: > .05f } ? lean.FarFor + dt : 0;
                if(lean.FarFor > .25f) lean.Going = true;
            }
            if(!lean.Theirs && !lean.Going && !LeanCan(key.Who, key.Side)) lean.Going = true;
            if(!lean.Going) continue;
            lean.GoneFor += dt;
            if(arm == null || arm.Weight <= 0 || lean.GoneFor > 1.2f) leans.Remove(key);
        }
    }

    private Vector3 LeanWristOf(LeanHand lean, RpArm arm, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) b) {
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        if(lean.Thick > 0 && (arm.Form is not { } form || !LeanRoundReady(lean.Thick, form, knuckles))) return lean.At;
        var wrist = lean.Thick > 0 ? RpGripFor(LeanRoundHow(lean.Thick), arm.Form!, knuckles, 1, 0).Hand(Own(lean.At - b.Shoulder), Own(lean.Along), Own(lean.Fingers), knuckles).Wrist
            : LeanWrist(Own(lean.At - b.Shoulder), Own(lean.Out), Own(lean.Fingers), knuckles).Wrist;
        return b.Shoulder + Vector3.Transform(OwnSide(wrist, b.Outward), b.Frame);
    }

    /// <summary>Yours let go of.</summary>
    private void LeansLetGo() {
        if(SelfActor() is not { } me) return;
        for(var side = 0; side < 2; side++) if(leans.TryGetValue((me.Address, side), out var lean)) lean.Going = true;
        leanSide = -1;
    }

    // ---- what pairs are told ("hso"): which hand, where off your own spot, its facing, the fingers' way, their bends

    internal sealed record LeanSaid(int Side, Vector3 At, Vector3 Out, Vector3 Fingers, float[] Bends, float Thick = 0, Vector3 Along = default, float Keep = 0, float Level = 0);

    private string LeanState() {
        if(leans.Count == 0 || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _)) return string.Empty;
        StringBuilder? text = null;
        for(var side = 0; side < 2; side++) {
            if(!leans.TryGetValue((me.Address, side), out var lean) || lean.Going) continue;
            text = text == null ? new StringBuilder(",\"hso\":[") : text.Append(',');
            var off = lean.At - at;
            text.Append(CultureInfo.InvariantCulture, $"[{side},{off.X:0.###},{off.Y:0.###},{off.Z:0.###},{lean.Out.X:0.##},{lean.Out.Y:0.##},{lean.Out.Z:0.##},{lean.Fingers.X:0.##},{lean.Fingers.Y:0.##},{lean.Fingers.Z:0.##}");
            foreach(var bend in lean.Bends) text.Append(CultureInfo.InvariantCulture, $",{bend:0}");
            text.Append(CultureInfo.InvariantCulture, $",{Math.Clamp(lean.Keep, 0, 3):0.##},{leanLevel:0.##}");
            if(lean.Thick > 0) text.Append(CultureInfo.InvariantCulture, $",{lean.Thick:0.###},{lean.Along.X:0.##},{lean.Along.Y:0.##},{lean.Along.Z:0.##}");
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
            var level = one[11 + LeanBends].NumSingle(out var over) && float.IsFinite(over) ? Math.Clamp(over, 0, 1) : 0;
            for(var i = 0; i < bends.Length; i++) bends[i] = Math.Clamp(bends[i], -30, 140);
            var bar = new float[4];
            var round = one.GetArrayLength() >= 16 + LeanBends;
            for(var i = 0; i < 4 && round; i++) round = one[12 + LeanBends + i].NumSingle(out bar[i]) && float.IsFinite(bar[i]);
            var along = new Vector3(bar[1], bar[2], bar[3]);
            round = round && bar[0] is > .004f and < .05f && along.Length() is > .5f and < 1.5f;
            all.Add(new LeanSaid(side, at, Vector3.Normalize(out_), Vector3.Normalize(fingers), bends, round ? bar[0] : 0, round ? Vector3.Normalize(along) : default, keep, level));
        }
        return all.ToArray();
    }

    private static void ReceiveLeans(RemotePlayer remote, JsonElement d) {
        var said = ReadLeans(d);
        // (the same as before: nothing to move for)
        if(remote.Leans is { } had && had.Length == said.Length && Enumerable.Range(0, had.Length).All(i => had[i].Side == said[i].Side && had[i].At == said[i].At && had[i].Out == said[i].Out && had[i].Fingers == said[i].Fingers && had[i].Thick == said[i].Thick && had[i].Along == said[i].Along && had[i].Keep == said[i].Keep && had[i].Level == said[i].Level && had[i].Bends.AsSpan().SequenceEqual(said[i].Bends))) return;
        remote.Leans = said;
    }
}
