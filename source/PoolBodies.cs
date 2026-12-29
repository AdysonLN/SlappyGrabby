using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using SlappyProps;
using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

// Everyone at a pool table, as they're drawn: walking round it with a cue in their hand, down on a shot, hitting it. What each is at (PoolAct) comes from
// your own mouse or from what a pair says; the rest is worked out here, the same for both.
/// <summary>Whoever plays pool: how they lean over the table, where their hands go on the cue.</summary>
internal sealed class PoolBodies(GameParts parts, GameHub games) : Game(parts, games) {
    internal sealed class PoolAct {
        public string Key = string.Empty;                        // (which table)
        public long Item;
        public int Seat, Hand = 1, Frame;                        // (Hand: which has the butt, 1 right; Frame: last said to be there)
        public bool Down;                                        // (at the shot)
        public Vector2 Ball, Way = Vector2.UnitX;                // (the white one, the way it's to go: the table's axes, size 1)
        public Vector2 WayShown = Vector2.UnitX, BallShown;
        public float Pull, PullShown;                            // (how hard, 0 to 1: how far the cue's drawn back)
        public Vector2 Tilt;                                     // (off the ball's middle: aside, up)
        public float StruckFor = -1, StruckPull;                 // (seconds since it was hit)
        public PoolStance.PoolStand? Stand; public Vector2 StandWay, StandBall; public float StandAt;
        public bool Leans, Told;                                 // (down on it already the frame before; where they stand's given - yours: where you've walked to)
        public bool Waits;                                       // (hit already, as told: once they're down on it here)
        public float Still;                                      // (all the way down on it for so long, seconds)
        public float Rise;                                       // (stood on crates so high, metres)
        public float Crates; public Vector2 CratesAt; public bool CratesAcross; public int CratesN;   // (how much of them there is to be seen, 0 to 1; where they stand on the floor, the table's metres; which way; how many)
        public float Bent;                                       // (coming up again: how far they're bent yet, 0 to 1)
        public float Got, Along;                                 // (how far down on it, 0 to 1; the cue's place along itself now)
        public Vector3 Tip, Points = Vector3.UnitY;              // (the cue as it's drawn: its tip, the way that looks)
        public bool Shown;
        public int Seed;
        internal PoolSaid Said => new(Key, Seat, Hand, Down, Way, Ball, Pull, Tilt);
    }
    internal Dictionary<nint, PoolAct> poolActs { get; } = ByAddress.Map<PoolAct>();

    /// <summary>A table's own axes, in the world: metres over its cloth.</summary>
    internal readonly record struct PoolFrame(Vector3 At, Quaternion Turn, float Size, float Bed) {
        public Vector3 World(Vector2 on, float high) => At + Vector3.Transform(new Vector3(on.X, on.Y, Bed + high), Turn);
        public Vector3 Way(Vector2 on, float up = 0) => Vector3.Transform(new Vector3(on.X, on.Y, up), Turn);
        public Vector3 Own(Vector3 world) => Vector3.Transform(world - At, Quaternion.Inverse(Turn)) - new Vector3(0, 0, Bed);
        public Vector3 OwnWay(Vector3 world) => Vector3.Transform(world, Quaternion.Inverse(Turn));
    }
    internal static PoolFrame PoolFrameOf(Prop p) => new(p.Grip.At, p.Grip.Turn, p.Size, (float)(p.Pose == 1 ? PoolTable.Thick : PoolTable.Bed) * p.Size);

    // ---- where they stand for it, how they're bent (asked by SurfaceBody.cs)

    private readonly Dictionary<long, (Vector3 At, float Yaw, float Size, Vector2 Far)> poolBeyonds = new();
    /// <summary>Only the top, on somebody's table: how much further that goes, looked at once where it's laid.</summary>
    internal Vector2 PoolBeyond(Prop p) {
        if(p.Pose != 1) return default;
        if(poolBeyonds.TryGetValue(p.Id, out var had) && had.At == p.PutAt && had.Yaw == p.PutYaw && had.Size == p.Size) return had.Far;
        var table = PoolFrameOf(p); Vector2 half = new Vector2((float)(PoolTable.Length / 2 + PoolTable.Side), (float)(PoolTable.Width / 2 + PoolTable.Side)) * p.Size; var far = Vector2.Zero;
        for(var i = 0; i < 4; i++) {
            var way = i < 2 ? new Vector2(i * 2 - 1, 0) : new Vector2(0, i * 2 - 5); var from = way * half; var goes = 0f;
            for(var d = .06f; d < .95f; d += .06f) { var at = table.World(from + way * d, 0) with { Y = p.PutAt.Y }; if(RagAround.RpHits(at + Vector3.UnitY * .3f, -Vector3.UnitY, .6f) is not { } hit || MathF.Abs(hit.At.Y - at.Y) > .05f) break; goes = d; }
            if(i < 2) far.X = MathF.Max(far.X, goes); else far.Y = MathF.Max(far.Y, goes);
        }
        if(poolBeyonds.Count > 16) poolBeyonds.Clear(); poolBeyonds[p.Id] = (p.PutAt, p.PutYaw, p.Size, far); return far;
    }


    // ---- too small for it: up on a crate or two, till they're tall enough. As many on every screen: it's that body and that table
    internal const float PoolHop = .46f;                          // (seconds up onto them)
    internal const float PoolCrateHigh = .21f, PoolCrateLow = .11f; internal const int PoolCratesMost = 4;
    /// <summary>How high whoever's as tall as that has to stand, metres. floor: how far the floor is over the cloth (below 0: under it).</summary>
    internal static float PoolRiseFor(in LeanBase body, float scale, float floor, float size) {
        var tall = (body.Left.Y + body.Right.Y) / 2 * scale; var need = -floor + (float)PoolTable.Rail * size - .70f * tall;
        return !(need > .07f) ? 0 : need < .13f ? PoolCrateLow : MathF.Min(PoolCratesMost, MathF.Ceiling((need - .03f) / PoolCrateHigh)) * PoolCrateHigh;
    }
    internal static int PoolCratesFor(float rise) => rise <= 0 ? 0 : rise < PoolCrateHigh * .9f ? 1 : (int)MathF.Round(rise / PoolCrateHigh);
    internal LeanShot? PoolLeansOf(nint who, LeanNow stood, Quaternion rootTurn, Vector3 rootAt, float scale) {
        var from = stood.Base;
        if(!poolActs.TryGetValue(who, out var act)) return null;
        if(!act.Down || !props.Find(act.Item, out var item) || from.Unit < .01f) { act.Leans = false; return null; }
        // (just got there: where to stand is found from here. As it was for the last one, or for this one from the other side, they stepped off to that - through the table)
        var fresh = !act.Leans; act.Leans = true;
        var table = PoolFrameOf(item.P); var size = item.P.Size;
        var hips = rootAt + Vector3.Transform(from.Pivot * scale, rootTurn); var own = table.Own(hips);
        // (decided as they go up to it, and not again before they're down)
        var floor = table.Own(rootAt).Z; if(its.Standing.BodyOf(who) is not { Rises: > 0 }) act.Rise = PoolRiseFor(from, scale, floor, size);
        var body = new PoolStance.PoolBody(from, scale, floor + act.Rise, new(own.X, own.Y), act.Hand, PoolBeyond(item.P));
        // (worked out anew once it's aimed somewhere else, not for every hair's breadth - and never in the middle of a stroke)
        if(!act.Told && act.StruckFor < 0 && (act.Stand == null || fresh || Vector2.DistanceSquared(act.StandWay, act.Way) > .00012f || Vector2.DistanceSquared(act.StandBall, act.Ball) > 1e-6f || MathF.Abs(act.StandAt - table.Bed - size) > .001f) && (act.Stand == null || fresh || renderFrame % 4 == 0)) {
            act.Stand = PoolStance.PoolStandFor(body, size, act.Ball * size, act.Way, LeanStepMost * scale * from.Unit, fresh ? null : act.Stand);
            (act.StandWay, act.StandBall, act.StandAt) = (act.Way, act.Ball, table.Bed + size);
        }
        if(act.Stand is not { } s) return null;
        // (theirs: off where the game has them, the way it has them)
        var to = table.World(s.Hips, 0) - hips; to.Y = 0; var back = Quaternion.Inverse(rootTurn);
        var step = Vector3.Transform(to, back) / (scale * from.Unit); var faces = Vector3.Transform(table.Way(s.Faces), back);
        var off = new Vector2(step.X, step.Z); if(off.Length() > LeanStepMost) off *= LeanStepMost / off.Length();
        var m = act.Hand == 1 ? 1f : -1f;
        // (one foot ahead, the other back and out: under the cue)
        LegPose ahead = new(new(.02f * m, 0, .15f), 6 * m), behind = new(new(-.05f * m, 0, -.13f), -28 * m);
        // (into it, as it's hit hard)
        var goes = act.StruckFor >= 0 ? act.StruckPull * SmoothStep(Math.Clamp(act.StruckFor / .16f, 0, 1)) * (1 - SmoothStep(Math.Clamp((act.StruckFor - .5f) / .5f, 0, 1))) : -.25f * act.PullShown;
        return new(new(off, MathF.Atan2(faces.X, faces.Z) * 180 / MathF.PI), LeanBowed(s.Over, s.Down, .035f * goes), s.Look, m > 0 ? ahead : behind, m > 0 ? behind : ahead, act.Rise / scale);
    }

    // ---- the cue, and both hands on it

    internal static readonly RpHow PoolGrips = new(RpHoldKind.Wrap, .0140f, Second: true);   // (a loose fist round it)
    internal readonly record struct PoolHold(Vector3 At, Vector3 Along, Vector3 Fingers, Vector3 Elbow, bool Front, float High, bool Quick);

    /// <summary>(The bone update, before the arms) each cue where it's to be: on its line, or upright beside whoever has it.</summary>
    internal void PoolCues() {
        if(poolActs.Count == 0) return;
        var dt = Math.Clamp(lastDt, 0, .1f); var now = RpClock;
        foreach(var (who, act) in poolActs) {
            if(!ObjectAlive(who) || !props.Find(act.Item, out var item) || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) { act.Shown = false; continue; }
            var scale = MathF.Max(rootScale.Y, .05f); var table = PoolFrameOf(item.P); var size = item.P.Size;
            if(act.StruckFor >= 0) { act.StruckFor += dt; if(act.StruckFor > PoolStance.PoolStrokeLasts) { act.StruckFor = -1; act.PullShown = act.Pull = 0; } }
            act.PullShown += (act.Pull - act.PullShown) * (1 - MathF.Exp(-dt * 22));
            var ease = 1 - MathF.Exp(-dt * 13);
            act.WayShown = Vector2.Distance(act.WayShown, act.Way) > 1.2f ? act.Way : Vector2.Normalize(Vector2.Lerp(act.WayShown, act.Way, ease));
            act.BallShown = Vector2.Distance(act.BallShown, act.Ball) > .4f ? act.Ball : Vector2.Lerp(act.BallShown, act.Ball, ease);
            var body = its.Standing.BodyOf(who); var unit = body?.Base.Unit ?? 1;
            // (down on it once they're there, and bent)
            var there = act.Down && act.Stand is { } st && body is { ToGo: < .16f } near && near.Bend.Over > st.Bend.Over * .55f - 1 && PoolStandsAt(near, table, rootAt, rootTurn, scale, st);
            act.Got = Math.Clamp(act.Got + (there ? 2.6f : -2.4f) * dt, 0, 1);
            act.Still = there && act.Got >= 1 && body!.Value.Bend.Over > act.Stand!.Bend.Over * .88f - 1 ? act.Still + dt : 0;
            // (on the way up: how far they're bent yet)
            var bent = !act.Down && body is { } up_ && act.Stand is { Bend.Over: > 1 } was_ ? SmoothStep(Math.Clamp(up_.Bend.Over / was_.Bend.Over * 1.25f - .1f, 0, 1)) : act.Down ? 0 : act.Bent * .9f;
            act.Bent += (bent - act.Bent) * (1 - MathF.Exp(-dt * 16));
            PoolCratesGo(act, body, table, size, rootAt, rootTurn, scale, unit, dt);
            // upright: its foot on the floor beside them
            var m = act.Hand == 1 ? -1f : 1f; var tall = scale * unit; var length = PoolStance.PoolCue * PoolStance.PoolCueSize(size);
            var walks = body is { Fast: > .3f }; var (stoodAt, stoodTurn) = PoolStood(body, rootAt, rootTurn, scale);
            var foot = stoodAt + Vector3.Transform(new Vector3(m * .27f, walks ? .05f : 0, .17f) * tall, stoodTurn);
            var up = SafeNormal(Vector3.Transform(new Vector3(m * -.02f, 1, walks ? .16f : .05f), stoodTurn), Vector3.UnitY);
            var (tip, points) = (foot + up * length, up);
            if(act.Got > 0 && act.Stand is { } s) {
                var along = act.StruckFor >= 0 ? PoolStance.PoolStroke(act.StruckPull, act.StruckFor, out _) : -PoolStance.PoolBack(act.PullShown) * (act.PullShown > .004f ? 1 : 0) + (act.PullShown > .004f ? 0 : PoolStance.PoolFeathers(now, act.Seed) - .012f);
                act.Along = act.StruckFor >= 0 ? along : act.Along + (along - act.Along) * (1 - MathF.Exp(-dt * 18));
                var way = act.WayShown; float r = (float)PoolTable.Ball * size; var left = new Vector2(-way.Y, way.X);
                // (the tip where the ball's hit; rising from there)
                var on = act.BallShown * size - way * (r + PoolStance.PoolGap * scale) + left * (-act.Tilt.X * r); var rise = s.Slope;
                var level = SafeNormal(new Vector3(way.X, way.Y, -rise), Vector3.UnitX); var at = table.World(on, MathF.Max(s.Tip, r + act.Tilt.Y * r)) + table.Way(new(level.X, level.Y), level.Z) * act.Along;
                var g = SmoothStep(act.Got); var its = table.Way(new(level.X, level.Y), level.Z);
                // (over to it by its middle: the hands bring it down, they don't fling it)
                var hold = s.Grip / length; var midA = tip - points * (length * .55f); var midB = at - its * s.Grip;
                var turn = Quaternion.Slerp(Quaternion.Identity, FromTo(points, its), g); points = Vector3.Normalize(Vector3.Transform(points, turn));
                tip = Vector3.Lerp(midA, midB, g) + points * (length * .55f + (s.Grip - length * .55f) * g);
                if(g >= 1) (tip, points) = (at, its);
            } else act.Along = 0;
            (act.Tip, act.Points, act.Shown) = (tip, points, true);
        }
    }

    /// <summary>Whether that's where they stand by now (what they last stepped to may still be for the shot before).</summary>
    internal static bool PoolStandsAt(in LeanNow body, in PoolFrame table, Vector3 rootAt, Quaternion rootTurn, float scale, PoolStance.PoolStand s) {
        var hips = table.Own(rootAt + Vector3.Transform(body.Stands.Out(body.Base.Pivot, body.Base.Pivot, body.Base.Unit) * scale, rootTurn)); return Vector2.Distance(new(hips.X, hips.Y), s.Hips) < .20f * scale * body.Base.Unit;
    }

    /// <summary>Where they're drawn: stepped to somewhere off their own spot, and turned there.</summary>
    internal static (Vector3 At, Quaternion Turn) PoolStood(LeanNow? body, Vector3 rootAt, Quaternion rootTurn, float scale) => body is { On: true } at ? (rootAt + Vector3.Transform((at.Stands.Out(Vector3.Zero, at.Base.Pivot with { Y = 0 }, at.Base.Unit) + Vector3.UnitY * at.Rise) * scale, rootTurn), Quaternion.Normalize(rootTurn * at.Stands.Turn))
        : (rootAt, rootTurn);

    /// <summary>What they stand on: there as they step up to it, under them while they're up, gone once they're down again.</summary>
    internal static void PoolCratesGo(PoolAct act, LeanNow? body, in PoolFrame table, float size, Vector3 rootAt, Quaternion rootTurn, float scale, float unit, float dt) {
        var up = body?.Rises ?? 0; var wanted = act.Down && act.Rise > 0 && act.Stand != null || up > 0;
        if(wanted && act.Crates <= 0 && act.Stand is { } s) (act.CratesAt, act.CratesN) = (s.Hips, PoolCratesFor(act.Rise));
        act.Crates = Math.Clamp(act.Crates + (wanted ? 1 : -1) * dt / .16f, 0, 1);
        if(act.Crates <= 0) return;
        if(wanted && body is { } on) {
            // (under them: where they're drawn, once they're up)
            var hips = table.Own(rootAt + Vector3.Transform(on.Stands.Out(on.Base.Pivot, on.Base.Pivot, on.Base.Unit) * scale, rootTurn)); var to = up > .55f || act.Stand is not { } at ? new Vector2(hips.X, hips.Y) : at.Hips;
            act.CratesAt = Vector2.Lerp(act.CratesAt, to, 1 - MathF.Exp(-dt * 16));
        }
        // (its long side along the table's)
        act.CratesAcross = MathF.Abs(act.CratesAt.X) / size - (float)(PoolTable.Length / 2) > MathF.Abs(act.CratesAt.Y) / size - (float)(PoolTable.Width / 2);
    }
    /// <summary>How wide they are for somebody that big, of what they're made: feet on it, no more.</summary>
    internal static float PoolCrateWide(float tall) => Math.Clamp(.52f + .48f * tall, .68f, 1.10f);

    /// <summary>Where that hand is on it. Null: not on it.</summary>
    internal PoolHold? PoolHoldOf(nint who, int side) {
        if(!poolActs.TryGetValue(who, out var act) || !act.Shown || !props.Find(act.Item, out var item) || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return null;
        var size = item.P.Size; var length = PoolStance.PoolCue * PoolStance.PoolCueSize(size); var body = its.Standing.BodyOf(who); var scale = MathF.Max(rootScale.Y, .05f) * (body?.Base.Unit ?? 1);
        rootTurn = PoolStood(body, rootAt, rootTurn, MathF.Max(rootScale.Y, .05f)).Turn;
        if(side == act.Hand) {
            var g = SmoothStep(act.Got); var grip = act.Stand?.Grip ?? 1f;
            var from = length - 1.02f * scale + (body is { Fast: > .3f } ? .05f : 0);   // (upright: the hand that high over the floor)
            var at = act.Tip - act.Points * (from + (grip - from) * g);
            var ahead = Vector3.Transform(Vector3.UnitZ, rootTurn);
            // (the elbow: up behind for as long as they're bent. By the cue alone, it was told down while the arm still pointed there - and flicked round)
            var up = MathF.Max(g, act.Bent);
            // (down: from over it, the palm in, the elbow up behind)
            var fingers = Vector3.Lerp(ahead, -Vector3.UnitY, g); var elbow = Vector3.Lerp(Vector3.Transform(new Vector3(side == 1 ? -.55f : .55f, -1, -.35f), rootTurn), Vector3.UnitY * .55f - (act.Stand is { } st ? table_(st) : act.Points with { Y = 0 }), up);
            Vector3 table_(PoolStance.PoolStand st) => PoolFrameOf(item.P).Way(st.Way);
            return new(at, act.Points, fingers, elbow, false, 0, act.StruckFor is >= 0 and < .5f);
        }
        if(act.Got < .35f || act.Stand is not { } s) return null;
        // the front one: stays where it is, the cue goes through it
        var table = PoolFrameOf(item.P); var way = act.WayShown; float r = (float)PoolTable.Ball * size;
        var spot = act.BallShown * size - way * (r + s.Bridge); var high = s.High(s.Bridge); var bed = s.Rail ? (float)PoolTable.Rail * size : 0;
        var turned = act.Hand == 1 ? -.24f : .24f; var (sin, cos) = MathF.SinCos(turned); var f = new Vector2(way.X * cos - way.Y * sin, way.X * sin + way.Y * cos);
        return new(table.World(spot, high), act.Points, table.Way(f), Vector3.Transform(new Vector3(side == 0 ? .8f : -.8f, -.5f, -.1f), rootTurn), true, high - bed, false);
    }

    /// <summary>...and the arm told: a fist round it, or the fingers on the cloth and the cue in the crook of the thumb.</summary>
    internal LaidHand? PoolAim(nint who, int side, in RpArmView arm, PoolHold on) {
        if(arm.Form is not { } form || LeanArm(who, side, arm) is not { } b || !Root(who, out _, out var rootTurn, out _)) return null;
        var back = Quaternion.Inverse(b.Frame);
        Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), b.Outward);
        var knuckles = arm.HandLength * b.Scale;
        RpGripped hold; Vector3 wrist, f, n;
        if(!on.Front) {
            hold = RpGripFor(PoolGrips, form, knuckles, 1, 0);
            (wrist, f, n) = hold.Hand(Own(on.At - b.Shoulder), Own(on.Along), Own(on.Fingers), knuckles);
        } else {
            // (its heel on the cloth, the knuckles as high as brings the cue to where it's to be)
            var heel = PoolHeel * knuckles; var tilt = MathF.Asin(Math.Clamp((on.High - heel - PoolCrook.Y * knuckles) / (PoolCrook.X * knuckles), -.05f, .80f));
            var level = SafeNormal(on.Fingers with { Y = 0 }, Vector3.UnitZ); var way = level * MathF.Cos(tilt) + Vector3.UnitY * MathF.Sin(tilt); var palm = level * MathF.Sin(tilt) - Vector3.UnitY * MathF.Cos(tilt);
            (f, n) = (Own(way), Own(palm)); var thumb = Vector3.Cross(n, f);
            wrist = Own(on.At - b.Shoulder) - (f * PoolCrook.X - n * PoolCrook.Y + thumb * PoolCrook.Z) * knuckles;
            hold = new RpGripped(new RpHow(RpHoldKind.Palm, 0), FrontFor(form, tilt), new Vector3(.8f, .1f, 0), Vector3.UnitY, Vector3.UnitX);
        }
        // (the elbow: over the cue, in line with it. The other's out to its side)
        return new(on.Front ? "lean front" : "lean cue", hold, b, on.At, wrist, f, n, Vector3.Transform(SafeNormal(on.Elbow, -Vector3.UnitY), Quaternion.Inverse(rootTurn)), on.Quick);
    }
    internal static readonly Vector3 PoolCrook = new(.96f, .20f, .30f);   // (where the cue lies in the front hand, in palms: along it, over its back, to the thumb)

    private const float PoolHeel = .24f;                         // (the heel of it over the cloth, in palms)
    private readonly List<(RpHandForm Form, float Tilt, float[] Shape)> fronts = new();   // (worked out once for each hand, as high as it's held)
    private float[] FrontFor(RpHandForm hand, float tilt) {
        foreach(var had in fronts) if(MathF.Abs(had.Tilt - tilt) < .008f && had.Form.Like(hand)) return had.Shape;
        if(fronts.Count > 30) fronts.Clear(); var shape = PoolFront(hand, tilt); fronts.Add((hand, tilt, shape)); return shape;
    }
    /// <summary>The cloth, from a hand that's tilted up off it.</summary>
    private readonly struct Cloth(float sin, float cos, float heel) : IPointGap { public float Gap(Vector3 at) => heel + at.X * sin - at.Y * cos; }

    /// <summary>The front hand: the fingers spread, their ends on the cloth, the thumb up against the first.</summary>
    internal static float[] PoolFront(RpHandForm hand, float tilt, float heel = PoolHeel) {
        var shape = new float[84]; var up = tilt * 180 / MathF.PI;
        var (sin, cos) = MathF.SinCos(tilt); var cloth = new Cloth(sin, cos, heel);
        // (the very ends of them on it, the rest arched over it: the more, the higher the hand)
        var lay = new FingerLay(default) { Pad = new(1, .095f, 4), Easy = new(MathF.Min(7 + 99 * tilt, 47), .012f) };
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, HandShapes.Lay(hand[f], f switch { 1 => 13f, 2 => 3f, 3 => -7f, _ => -18f }, lay, cloth));
        RpSetThumb(shape, hand, new Vector3(.66f, -.34f, .62f), new Vector3(.80f, -.52f, .20f), new Vector3(.2f, .4f, -1));
        return shape;
    }
}
