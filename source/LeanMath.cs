using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape.Posing;
using ApeReach = Ape.Posing.BodyReach;

namespace GrabbySlappy;

// What a body with a hand on something is worked out from (SurfaceBody.cs has whose, and when): where to stand for it, how little of a bend gets the
// hand there, the legs of a crouch, what's in the way. Only numbers: nobody's place is kept here.
internal static class LeanMath {
    // The turns APE gives back, about the joints each parent has moved. Distances are at size one.
    internal readonly record struct LeanBend(float Down, float Kneel = 0, Vector2 Shift = default, Quaternion Pelvis = default,
        Quaternion Waist = default, Quaternion Chest = default, Quaternion Top = default, Quaternion Head = default) {
        internal Vector3 Hips => new(Shift.X, -Down, Shift.Y);
        internal static Quaternion Turn(Quaternion q) => q == default ? Quaternion.Identity : q;
        private static Quaternion Between(Quaternion a, Quaternion b, float k) => a == b ? a : Quaternion.Normalize(Quaternion.Slerp(Turn(a), Turn(b), k));
        internal LeanBend Toward(in LeanBend to, float k) => new(float.Lerp(Down, to.Down, k), float.Lerp(Kneel, to.Kneel, k),
            Vector2.Lerp(Shift, to.Shift, k), Between(Pelvis, to.Pelvis, k), Between(Waist, to.Waist, k), Between(Chest, to.Chest, k),
            Between(Top, to.Top, k), Between(Head, to.Head, k));
        private static float Degrees(Quaternion q) => 360 / MathF.PI * MathF.Atan2(new Vector3(q.X, q.Y, q.Z).Length(), MathF.Abs(q.W));
        internal float Over => Degrees(Turn(Top) * Turn(Chest) * Turn(Waist));
        internal float Tilt => Degrees(Turn(Pelvis));
        internal bool Next => Over < .05f && Tilt < .05f && MathF.Abs(Down) < .001f && Shift.Length() < .001f && Kneel < .01f;
    }

    /// <summary>Where it stands, off the game's own place: so far along its own x and z (of a body that size, metres), turned so much (degrees).</summary>
    internal readonly record struct LeanStance(Vector2 Step, float Yaw) {
        internal float To(in LeanStance other) => Vector2.Distance(Step, other.Step) + MathF.Abs(MathF.IEEERemainder(Yaw - other.Yaw, 360)) / 200;
        internal static LeanStance Between(in LeanStance a, in LeanStance b, float t) => new(Vector2.Lerp(a.Step, b.Step, t), MathF.IEEERemainder(a.Yaw + MathF.IEEERemainder(b.Yaw - a.Yaw, 360) * t, 360));
        /// <summary>...gone on from by so much of the way, metres; turned back quicker.</summary>
        internal LeanStance Less(float by, float turned) {
            var far = Step.Length();
            var yaw = Yaw * turned;
            if(far <= by && MathF.Abs(yaw) < 1) return default;
            return new(far <= by ? default : Step * ((far - by) / far), yaw);
        }
        /// <summary>The same place with the body's own way round turned by that (degrees): faces: still facing the same way too.</summary>
        internal LeanStance Kept(float by, bool faces) {
            var step = Vector3.Transform(new Vector3(Step.X, 0, Step.Y), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -by * MathF.PI / 180));
            return new(new(step.X, step.Z), faces ? MathF.IEEERemainder(Yaw - by, 360) : Yaw);
        }
        internal Quaternion Turn => Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw * MathF.PI / 180);
        /// <summary>A place on the body as the game has it, with the body stood so.</summary>
        internal Vector3 Out(Vector3 at, Vector3 about, float unit) => about + Vector3.Transform(at - about, Turn) + new Vector3(Step.X, 0, Step.Y) * unit;
        internal Vector3 Back(Vector3 at, Vector3 about, float unit) => about + Vector3.Transform(at - about - new Vector3(Step.X, 0, Step.Y) * unit, Quaternion.Inverse(Turn));
    }

    /// <summary>A body as the game has it, in its own space: what a bend goes by.</summary>
    internal struct LeanBase {
        public Vector3 Hips, Waist, Chest, Top;                  // (what each part of it turns about)
        public Vector3 Pivot;                                    // (what all of it does: where the hips were as it set off - not swaying about with them)
        public Vector3 Left, Right;                              // (the shoulders)
        public Quaternion Heading;
        public float ArmLeft, ArmRight, Unit, Floor;
        public ReachRig Rig;
        public MotionTransform[] Model;
        public int LeftFoot, RightFoot;
        public readonly Vector3 Shoulder(int side) => side == 0 ? Left : Right;
        public readonly float Arm(int side) => side == 0 ? ArmLeft : ArmRight;
    }

    internal sealed record LeanStood(Vector2 Off, float Yaw, float Level);

    internal const float LeanDown = .55f, LeanBack = .45f;      // (at most; Back: off what's there, stood too near)
    internal const float LeanStepMost = 1.05f, LeanStride = .33f, LeanStepTime = .36f, LeanClear = .15f;   // (to it at most; one foot past the other; a step's seconds; the hips off what's there)
    private const float LeanEasy = .86f, LeanReach = .95f, LeanMost = .975f;   // (how straight an arm is: stood where it likes; before the body helps it; at all)
    private const float LeanAcross = 55, LeanAway = 105;         // (how far round to either side of a shoulder a hand stays on something, degrees)
    internal static Quaternion LeanX(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * MathF.PI / 180);
    internal static Quaternion LeanY(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);
    /// <summary>Follow the same turns as the pose, from the hips up to the shoulder.</summary>
    internal static (Vector3 At, Quaternion By) LeanShoulder(in LeanBase from, int side, in LeanBend bend) {
        var turn = LeanBend.Turn(bend.Pelvis);
        var at = from.Hips + bend.Hips * from.Unit + Vector3.Transform(from.Waist - from.Hips, turn);
        turn = LeanBend.Turn(bend.Waist) * turn;
        at += Vector3.Transform(from.Chest - from.Waist, turn);
        turn = LeanBend.Turn(bend.Chest) * turn;
        at += Vector3.Transform(from.Top - from.Chest, turn);
        turn = LeanBend.Turn(bend.Top) * turn;
        return (at + Vector3.Transform(from.Shoulder(side) - from.Top, turn), Quaternion.Normalize(turn));
    }

    /// <summary>The crouch key's level as legs: down on the feet, then on the knees as low as that, on down onto the heels; risen on them.</summary>
    internal static LeanBend LeanCrouch(float level) => level <= 0 ? default
        : level <= Crouching.Squat + .001f ? new(Crouching.SquatDrop * MathF.Min(level, Crouching.Squat))
        : level > Crouching.Most ? new(Crouching.SquatDrop * Math.Clamp(Crouching.Squat - (level - Crouching.Risen), Crouching.Squat - Crouching.KneelUp, Crouching.Squat), Kneel: 1)
        : new(Crouching.SquatDrop + .15f * MathF.Min((level - Crouching.Squat) / (Crouching.Sat - Crouching.Squat), 1), Kneel: 1);

    /// <summary>Where to stand for it: each hand's shoulder as far off as an arm has it easy, on the way it's come from; turned to it, if it's gone to.
    /// faces: turned so already (degrees), as they mean to be. ease: how straight the arm.</summary>
    internal static LeanStance LeanPlace(in LeanBase from, Vector3? left, Vector3? right, float level, float? faces = null, float ease = LeanEasy) {
        if(left == null && right == null) return default;
        var crouch = LeanCrouch(level);
        var yaw = faces ?? 0;
        var step = Vector2.Zero;
        // (turned, the shoulder's elsewhere: again)
        for(var again = 0; again < 3; again++) {
            var turn = LeanY(yaw);
            var sum = Vector2.Zero;
            var n = 0;
            for(var side = 0; side < 2; side++) {
                if((side == 0 ? left : right) is not { } wrist) continue;
                var off = Vector3.Transform(from.Shoulder(side) - from.Pivot, turn);
                Vector2 shoulder = new(from.Pivot.X + off.X, from.Pivot.Z + off.Z), at = new(wrist.X, wrist.Z);
                float arm = from.Arm(side) * ease, up = from.Shoulder(side).Y - crouch.Down * from.Unit - wrist.Y;
                // (easy: the elbow still bent. What's low, or high up, from closer)
                var easy = MathF.Max(MathF.Sqrt(MathF.Max(0, arm * arm - up * up)), .24f * from.Unit);
                var line = shoulder - at;
                var far = line.Length();
                if(far < .02f) continue;
                sum += at + line * (easy / far) - shoulder;
                n++;
            }
            if(n == 0) return new(default, yaw);
            step = sum / (n * from.Unit);
            if(faces != null) break;
            // (going up to it, it's faced; just reached for, only what's well to a side is)
            var ways = Vector2.Zero;
            for(var side = 0; side < 2; side++) if((side == 0 ? left : right) is { } wrist && Vector3.Transform(from.Shoulder(side) - from.Pivot, turn) is var off) ways += new Vector2(wrist.X, wrist.Z) - new Vector2(from.Pivot.X + off.X, from.Pivot.Z + off.Z) - step * from.Unit;
            var toward = ways.Length() < .02f ? 0 : MathF.Atan2(ways.X, ways.Y) * 180 / MathF.PI;
            var walks = step.Length() > .15f;
            yaw = MathF.Abs(toward) <= (walks ? 12 : 38) ? 0 : toward - MathF.Sign(toward) * (walks ? 8 : 24);
        }
        if(step.Length() > LeanStepMost) step *= LeanStepMost / step.Length();
        return new(step.Length() < .05f ? default : step, yaw);
    }

    private const float LeanOverIt = .64f;                        // (something done over it, a bottle in the hand: nearer than to lean a hand on it)
    /// <summary>...for something to be done there, with so far to go before what's there (metres).</summary>
    internal static LeanStance LeanStands(in LeanBase from, Vector3? left, Vector3? right, float room) {
        var at = LeanPlace(from, left, right, 0, null, LeanOverIt);
        if((left ?? right) is not { } wrist) return at;
        return LeanStop(at, SafeWay(new Vector2(wrist.X - from.Pivot.X, wrist.Z - from.Pivot.Z)), room / from.Unit, false, 0);
    }
    internal static Vector2 SafeWay(Vector2 way) => way.LengthSquared() < 1e-6f ? Vector2.UnitY : Vector2.Normalize(way);

    internal readonly record struct LeanPins(FootTarget Left, FootTarget Right, Vector2 Shift);
    internal readonly record struct LeanTrial(LeanStance Stands, LeanBend Bend, Vector2 Short) {
        internal float Toil(float down, float unit) => Bend.Over + 45 * MathF.Max(0, Bend.Down - down) + 2500 * MathF.Max(Short.X, Short.Y) / unit;
    }

    // Work in the space of the proposed stance. Only the hands and the obstacles need turning back.
    internal static LeanTrial LeanFor(in LeanBase from, LeanStance stands, Vector3? left, Vector3? right, ReadOnlySpan<LeanWall> walls,
        in LeanPins feet, float level, bool wall) {
        Span<ReachGoal> goals = stackalloc ReachGoal[2];
        var n = 0;
        if(left is { } l) goals[n++] = new(ReachPoint.LeftHand, stands.Back(l, from.Pivot, from.Unit), Radius: LeanReach * from.ArmLeft);
        if(right is { } r) goals[n++] = new(ReachPoint.RightHand, stands.Back(r, from.Pivot, from.Unit), Radius: LeanReach * from.ArmRight);
        goals = goals[..n];

        // Feet put back by hand lean the whole body from the ankles. Keep both pins where they were put.
        var root = MotionTransform.Identity with { Position = new Vector3(feet.Shift.X, 0, feet.Shift.Y) * from.Unit };
        if(feet.Shift != default && n > 0) {
            var middle = n == 1 ? goals[0].Target : (goals[0].Target + goals[1].Target) / 2;
            var way = SafeWay(new(middle.X - from.Pivot.X, middle.Z - from.Pivot.Z));
            var back = MathF.Max(0, -Vector2.Dot(feet.Shift, way));
            var ankles = (from.Model[from.LeftFoot].Position.Y + from.Model[from.RightFoot].Position.Y) / 2;
            var height = MathF.Max(.1f, from.Hips.Y - ankles);
            var tilt = Quaternion.CreateFromAxisAngle(new(way.Y, 0, -way.X), MathF.Min(38 * MathF.PI / 180, MathF.Atan2(back * from.Unit, height)));
            var about = from.Hips with { Y = ankles };
            root = root with { Position = root.Position + about - Vector3.Transform(about, tilt), Rotation = tilt };
        }
        var frame = new ReachFrame(from.Rig, from.Model, root, from.Unit) { Left = feet.Left, Right = feet.Right };
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
        Span<ReachMiss> misses = stackalloc ReachMiss[2];
        Span<BackJoint> joints = stackalloc BackJoint[ApeReach.BackMoves];
        joints[..3].Fill(new((wall ? 11 : 22) * MathF.PI / 180));
        joints[3] = default;
        joints[4] = new(55 * MathF.PI / 180);
        if(!frame.ValidFor(ReachPoint.HeadPoint)) joints = joints[..3];
        var crouch = LeanCrouch(level);
        ReachResult result;
        int turns;
        if(level <= 0 && n > 0) {
            var bounds = new ReachBounds(from.Floor, Drop: LeanDown, Sit: null, Surface: LeanEdge(from, stands, walls));
            result = ApeReach.Solve(frame, goals, bounds, moves, misses, joints: joints);
            turns = result.MoveCount - ApeReach.LegMoves;
        } else {
            // The wheel sets the height, also on the knees. Only the back is free to reach farther.
            result = crouch.Kneel > 0
                ? ApeReach.Kneel(frame, new(from.Floor, 0, Drop: Crouching.SquatDrop, HipY: from.Hips.Y - crouch.Down * from.Unit), moves)
                : ApeReach.Squat(frame, crouch.Down, true, moves);
            turns = 0;
            if(result.Found && n > 0) {
                var moved = root with { Position = result.Hips - Vector3.Transform(from.Hips, root.Rotation) };
                var upper = new ReachFrame(from.Rig, from.Model, moved, from.Unit);
                turns = ApeReach.BendBack(upper, goals, moves[ApeReach.LegMoves..], misses, joints);
            }
        }
        if(!result.Found || n > 0 && turns != joints.Length)
            return new(stands, default, new(left == null ? 0 : from.Unit, right == null ? 0 : from.Unit));

        var shift = (result.Hips - from.Hips) / from.Unit;
        var bend = new LeanBend(-shift.Y, crouch.Kneel, new(shift.X, shift.Z), root.Rotation);
        if(n == 0) return new(stands, bend, default);
        var backMoves = moves[ApeReach.LegMoves..];
        Quaternion About(Quaternion q) => Quaternion.Normalize(root.Rotation * q * Quaternion.Conjugate(root.Rotation));
        var up = turns == ApeReach.BackMoves ? About(backMoves[4].Rotation) : Quaternion.Identity;
        bend = bend with { Waist = About(backMoves[0].Rotation), Chest = About(backMoves[1].Rotation), Top = About(backMoves[2].Rotation),
            Head = up * Quaternion.Slerp(Quaternion.Identity, Quaternion.Conjugate(root.Rotation), .68f) };
        static float Short(in ReachMiss miss, float arm) => MathF.Max(0, miss.Remaining.Length() - (LeanMost - LeanReach) * arm);
        return new(stands, bend, new(left == null ? 0 : Short(misses[0], from.ArmLeft), right == null ? 0 : Short(misses[n - 1], from.ArmRight)));
    }

    // APE checks both knees against the nearer edge. The feet still stop at each hand's own wall.
    private static Plane? LeanEdge(in LeanBase from, LeanStance stands, ReadOnlySpan<LeanWall> walls) {
        var near = float.PositiveInfinity;
        Plane? edge = null;
        foreach(var wall in walls) {
            if(!wall.On || wall.Pole || wall.Ahead == default) continue;
            var room = wall.May - Vector2.Dot(stands.Step, wall.Ahead) + LeanClear - .05f;
            if(room >= near) continue;
            near = room;
            var into = Vector3.Transform(new Vector3(wall.Ahead.X, 0, wall.Ahead.Y), Quaternion.Conjugate(stands.Turn));
            edge = new Plane(-into, Vector3.Dot(from.Pivot, into) + room * from.Unit);
        }
        return edge;
    }

    /// <summary>How far out to the side a crouch has the knees (degrees).</summary>
    internal static float LeanSpread(float down) => 42 * SmoothStep(Math.Clamp(down / .45f, 0, 1));
    /// <summary>The legs of a crouch: the knees out over the toes; on the knees, those on the floor and the shins back from them. hips: once moved. hip:
    /// each leg's joint, to: where each foot's to be. pitch: how far its toes go down (degrees); knee: the way it bends (none: as ever).</summary>
    internal static void LeanLegs(in LeanBend bend, Quaternion faces, float unit, float floor, ReadOnlySpan<Vector3> hip, Span<Vector3> to, Span<float> pitch, Span<Vector3> knee, float thigh, float shin) {
        for(var side = 0; side < 2; side++) {
            pitch[side] = 0;
            knee[side] = default;
            if(bend.Down < .02f && bend.Kneel <= 0) continue;
            var outward = side == 0 ? 1f : -1f;
            var spread = LeanSpread(bend.Down) * (1 - .6f * bend.Kneel);
            knee[side] = Vector3.Transform(Vector3.Transform(Vector3.UnitZ, LeanY(outward * spread)), faces);
            if(bend.Kneel <= 0) continue;
            var high = hip[side].Y - floor - .055f * unit;
            var ahead = MathF.Sqrt(MathF.Max(0, thigh * thigh - high * high));
            var way = Vector3.Transform(Vector3.Transform(Vector3.UnitZ, LeanY(outward * 9)), faces);
            var on = new Vector3(hip[side].X, floor + .055f * unit, hip[side].Z) + way * ahead;
            var foot = on - way * shin + Vector3.UnitY * (-.006f * unit);
            var k = SmoothStep(bend.Kneel);
            to[side] = Vector3.Lerp(to[side], foot, k) + Vector3.UnitY * (.09f * unit * MathF.Sin(MathF.PI * k));
            pitch[side] = 130 * k;                               // (the toes back, the top of the foot on the floor)
            knee[side] = Vector3.Lerp(knee[side], SafeNormal(on - hip[side], way), k);
        }
    }

    /// <summary>Not into what's there: each hand's own, the knees' room with it once it's down.</summary>
    internal readonly record struct LeanWall(Vector2 Ahead, float May, bool On, bool Pole);
    internal static LeanStance LeanClears(LeanStance at, ReadOnlySpan<LeanWall> walls) {
        foreach(var wall in walls) at = LeanStop(at, wall.Ahead, wall.May, wall.On, 0);
        return at;
    }
    /// <summary>What a spot has in the way: hips, at, way: the world's; keep: how far off it they stay (metres).</summary>
    internal static LeanWall LeanWallOf(in LeanBase from, Vector3 hips, Vector3 at, Vector3 way, float keep, bool on, bool pole, Quaternion toModel, float scale) {
        var ahead = Vector3.Transform(way, toModel);
        return new(new(ahead.X, ahead.Z), (Vector3.Dot(at - hips, way) - keep) / (MathF.Max(scale, .05f) * from.Unit), on, pole);
    }
    // A crouch takes its room once, not another shuffle back at every notch of the wheel.
    internal static float LeanKeeps(float keep, float level, bool upright, float scale) {
        var room = level > Crouching.Squat + .001f ? .23f : level > .10f ? .17f : 0;
        return (keep > 0 ? keep : .30f * scale) + (upright ? 0 : room * scale);
    }

    /// <summary>Stay where the arm reaches easily, else try stepping up to it.</summary>
    internal static LeanTrial LeanStandsFor(in LeanBase from, LeanStance goal, float faces, bool rooted, Vector3? left, Vector3? right,
        ReadOnlySpan<LeanWall> walls, in LeanPins feet, float level, bool wall, bool fresh) {
        var here = LeanFor(from, LeanClears(goal, walls), left, right, walls, feet, level, wall);
        var down = LeanCrouch(level).Down;
        var toil = here.Toil(down, from.Unit);
        var near = false;
        for(var side = 0; side < 2; side++) {
            if((side == 0 ? left : right) is not { } wrist) continue;
            var at = here.Stands.Out(from.Shoulder(side) + new Vector3(feet.Shift.X, -down, feet.Shift.Y) * from.Unit, from.Pivot, from.Unit);
            near |= Vector3.Distance(at, wrist) < .42f * from.Arm(side);
        }
        if(toil < 7 && !near || rooted && here.Short == default) return here;
        var best = LeanClears(LeanPlace(from, left, right, level, fresh || goal == default && faces == 0 ? null : here.Stands.Yaw), walls);
        if(best == here.Stands) return here;
        var there = LeanFor(from, best, left, right, walls, feet, level, wall);
        return near && toil < 7 || best.To(here.Stands) > .06f && there.Toil(down, from.Unit) < toil - 5 ? there : here;
    }

    /// <summary>How much further round than a hand on that goes, stood so (degrees; to its left +): 0: it's fine.</summary>
    internal static float LeanPast(in LeanBase from, int side, Vector3 wrist, LeanStance stands) {
        var its = stands.Back(wrist, from.Pivot, from.Unit) - from.Shoulder(side);
        var flat = new Vector2(its.X, its.Z);
        // (right under the shoulder it's no way round at all)
        var much = SmoothStep(Math.Clamp((flat.Length() / from.Unit - .07f) / .12f, 0, 1));
        var outward = side == 0 ? 1f : -1f;
        var round = MathF.Atan2(flat.X * outward, flat.Y) * 180 / MathF.PI;
        if(round < -120) round += 360;                           // (round behind: that's the outward way still)
        return round > LeanAway ? (round - LeanAway) * outward * much : round < -LeanAcross ? (round + LeanAcross) * outward * much : 0;
    }

    /// <summary>(Folded over the knees: not with a hand on something. Sat on the heels.)</summary>
    internal static float LeanNoBow(float level) => level is > Crouching.Sat and <= Crouching.Most ? Crouching.Sat : level;

    /// <summary>A pair's place as they've said it: off their own spot, in the body's own way.</summary>
    internal static LeanStance LeanTold(LeanStood told, Quaternion toModel, float size, Vector3 from = default) {
        var its = Vector3.Transform(new Vector3(told.Off.X + from.X, 0, told.Off.Y + from.Z), toModel) / size;
        return new(new(its.X, its.Z), told.Yaw);
    }

    /// <summary>Stood no further ahead than that; still on it, and the game has them nearer yet: back from it (so far at most). give: what's let be.</summary>
    internal static LeanStance LeanStop(in LeanStance at, Vector2 ahead, float may, bool on, float give = .02f) {
        if(ahead == default) return at;
        may = on ? MathF.Max(may, -LeanBack) : MathF.Max(may, 0);
        var over = Vector2.Dot(at.Step, ahead) - may;
        return over > give ? at with { Step = at.Step - ahead * (over - give) } : at;
    }

    internal static (Vector3 At, int Round)? ReadStood(System.Text.Json.JsonElement d) {
        if(!d.TryGetProperty("hsp", out var said) || said.ValueKind != System.Text.Json.JsonValueKind.Array || said.GetArrayLength() < 4) return null;
        var v = new float[4];
        for(var i = 0; i < 4; i++) if(!said[i].NumSingle(out v[i]) || !float.IsFinite(v[i]) || MathF.Abs(v[i]) > 100000) return null;
        return (new(v[0], v[1], v[2]), (int)v[3] & 3);
    }
    internal static LeanStood? ReadStance(System.Text.Json.JsonElement d) {
        if(!d.TryGetProperty("hss", out var said) || said.ValueKind != System.Text.Json.JsonValueKind.Array || said.GetArrayLength() < 4) return null;
        var v = new float[4];
        for(var i = 0; i < 4; i++) if(!said[i].NumSingle(out v[i]) || !float.IsFinite(v[i])) return null;
        var off = new Vector2(v[0], v[1]);
        return off.Length() > 3 ? null : new(off, MathF.IEEERemainder(v[2], 360), Math.Clamp(v[3], 0, Crouching.Top));
    }

    /// <summary>How far there is to go to a hand's place, staying so far off it (its own space).</summary>
    internal static float LeanGoes(in LeanBase from, Vector3 wrist, float keep) => MathF.Max(0, new Vector2(wrist.X - from.Pivot.X, wrist.Z - from.Pivot.Z).Length() - (keep > 0 ? keep : .30f));

    /// <summary>It's you that's seen there, what you wear and all: nothing you'd walk into.</summary>
    internal static bool LeanMine((Vector3 A, Vector3 B, float Thick)[] skin, Vector3 place, float over) {
        foreach(var (a, b, thick) in skin) if(SegmentTo(place, a, b) < thick + over) return true;
        return false;
    }

    /// <summary>How far from you (level, along the way to the spot) the first of what's there is: between the shins and the chest, as wide as you.</summary>
    internal static float LeanFrontOf(Vector3?[] places, Vector3 hips, float floor, Vector3 at, Vector3 eye, float scale, Func<Vector3, bool> own) {
        var line = new Vector2(at.X - hips.X, at.Z - hips.Z);
        var far = line.Length();
        if(far < .05f) return float.MaxValue;
        line /= far;
        // (seen from your side, its edge is; from over there it's guessed at more)
        var yours = Vector2.Dot(new Vector2(eye.X - hips.X, eye.Z - hips.Z), line) < far * .5f;
        var fronts = new List<(float Along, float Up)>();
        var wider = new List<(float Along, float Up)>();
        Span<float> strips = stackalloc float[10];              // (the nearest of it, beside you to the one side and the other)
        strips.Fill(float.MaxValue);
        var ways = new List<float>();                            // (all that's seen of the way there, its floor too)
        foreach(var place in places) {
            if(place is not { } p || p.Y > floor + 1.25f * scale) continue;
            var off = new Vector2(p.X - hips.X, p.Z - hips.Z);
            float along = Vector2.Dot(off, line), aside = MathF.Abs(off.X * line.Y - off.Y * line.X);
            if(along < .10f * scale || along > far + .05f || aside > .55f * scale || own(p)) continue;
            if(aside <= .24f * scale) ways.Add(along);
            if(p.Y < floor + .22f * scale) continue;
            wider.Add((along, p.Y));
            var strip = (int)MathF.Floor((off.X * line.Y - off.Y * line.X) / (.11f * scale)) + 5;
            if(strip is >= 0 and < 10) strips[strip] = MathF.Min(strips[strip], along);
            if(aside <= .24f * scale) fronts.Add((along, p.Y));
        }
        // (not a single pixel at somebody's elbow: the few nearest)
        float Nearest(List<(float Along, float Up)> all) {
            if(all.Count < 4) return float.MaxValue;
            all.Sort();
            var first = all[2].Along;
            // (its front's seen, upright: that's it. Only its top, looked at flat: it starts somewhere before the first that's seen of it)
            var there = all.Where(p => p.Along < first + .03f * scale).ToArray();
            if(there.Max(p => p.Up) - there.Min(p => p.Up) > .08f * scale) return first;
            var next = all.FirstOrDefault(p => p.Along > first + .03f * scale).Along;
            return next == 0 ? first : first - (yours ? Math.Min((next - first) * .5f, .05f * scale) : Math.Min((next - first) * .9f, .16f * scale));
        }
        float front = Nearest(fronts), wide = Nearest(wider);
        // (a straight edge, stood at askew: what it is ahead of you, not at its near end)
        float n = 0, sx = 0, sy = 0, xx = 0, xy = 0;
        for(var i = 0; i < 10; i++) if(strips[i] < float.MaxValue) { var x = (i - 4.5f) * .11f * scale; (n, sx, sy, xx, xy) = (n + 1, sx + x, sy + strips[i], xx + x * x, xy + x * strips[i]); }
        if(n >= 5 && n * xx - sx * sx is > 1e-6f and var d) {
            float slope = (n * xy - sx * sy) / d, middle = (sy - slope * sx) / n, off = 0;
            for(var i = 0; i < 10; i++) if(strips[i] < float.MaxValue) off = MathF.Max(off, MathF.Abs(strips[i] - middle - slope * (i - 4.5f) * .11f * scale));
            if(off < .07f * scale) wide = MathF.Max(wide, middle - MathF.Abs(slope) * .2f * scale - .02f * scale);
        }
        // (you hide much of it from the camera yourself: it goes on as it does beside that - unless there's seen to be nothing there)
        return wide < front - .04f * scale && ways.Count(a => a > wide + .02f * scale && a < front - .03f * scale) < 2 ? wide : front;
    }
}
