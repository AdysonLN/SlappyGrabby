using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy;

// What a body with a hand on something is worked out from (SurfaceBody.cs has whose, and when): where to stand for it, how little of a bend gets the
// hand there, the legs of a crouch, what's in the way. Only numbers: nobody's place is kept here.
internal static class LeanMath {
    /// <summary>How a body's held. Over: bent forward, Turn: turned to a side (degrees); Ahead: the hips ahead, Down: lower, the knees bent (of a body that
    /// size, metres). Tilt, Aside: all of it off upright, from the ankles (degrees: forward, to its left). Shift: the hips over the feet as they've been
    /// put. Kneel: how far onto the knees (0 - 1).</summary>
    internal readonly record struct LeanBend(float Over, float Turn, float Ahead, float Down = 0, float Tilt = 0, float Aside = 0, Vector2 Shift = default, float Kneel = 0) {
        internal LeanBend Toward(in LeanBend to, float k) => new(Over + (to.Over - Over) * k, Turn + (to.Turn - Turn) * k, Ahead + (to.Ahead - Ahead) * k, Down + (to.Down - Down) * k,
            Tilt + (to.Tilt - Tilt) * k, Aside + (to.Aside - Aside) * k, Vector2.Lerp(Shift, to.Shift, k), Kneel + (to.Kneel - Kneel) * k);
        internal bool Next => Over < .05f && MathF.Abs(Turn) < .05f && Ahead < .001f && Down < .001f && MathF.Abs(Tilt) + MathF.Abs(Aside) < .05f && Shift.Length() < .001f && Kneel < .01f;
        /// <summary>How little anyone would want to: what the back does weighs most.</summary>
        internal float Toil => MathF.Max(Over, 0) + 45 * Down + .25f * MathF.Abs(Turn);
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
        public float ArmLeft, ArmRight, Unit;
        public readonly Vector3 Shoulder(int side) => side == 0 ? Left : Right;
        public readonly float Arm(int side) => side == 0 ? ArmLeft : ArmRight;
    }

    internal sealed record LeanStood(Vector2 Off, float Yaw, float Level);

    internal const float LeanOver = 66, LeanTurns = 32, LeanAhead = .07f, LeanDown = .55f, LeanTilts = 38, LeanBack = .45f;   // (at most; Back: off what's there, stood too near)
    internal const float LeanStepMost = 1.05f, LeanStride = .33f, LeanStepTime = .36f, LeanClear = .15f;   // (to it at most; one foot past the other; a step's seconds; the hips off what's there)
    private const float LeanEasy = .86f, LeanReach = .95f, LeanMost = .975f;   // (how straight an arm is: stood where it likes; before the body helps it; at all)
    private const float LeanAcross = 55, LeanAway = 105;         // (how far round to either side of a shoulder a hand stays on something, degrees)
    private static readonly float[] LeanShares = { .56f, .18f, .11f, .15f }, LeanTwists = { .30f, .28f, .20f, .22f };   // (the hips, the waist, the chest, its top)
    internal static Quaternion LeanX(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * MathF.PI / 180);
    internal static Quaternion LeanY(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);
    /// <summary>All of it off upright, that far forward and to its left: one way, not one after the other.</summary>
    internal static Quaternion LeanAll(float forward, float left) {
        var far = MathF.Sqrt(forward * forward + left * left);
        return far < .001f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(new Vector3(forward / far, 0, -left / far), far * MathF.PI / 180);
    }

    internal static Quaternion LeanPart(in LeanBend bend, int part) {
        var q = LeanY(bend.Turn * LeanTwists[part]) * LeanX(bend.Over * LeanShares[part]);
        return part == 0 ? LeanAll(bend.Tilt, bend.Aside) * q : q;
    }
    /// <summary>The head comes up again, looking where it was: this for the neck, and again for the head.</summary>
    internal static Quaternion LeanHead(in LeanBend bend) => LeanAll(-bend.Tilt * .34f, -bend.Aside * .34f) * LeanX(-bend.Over * .36f) * LeanY(-bend.Turn * .4f);
    /// <summary>The hips along with it: over the feet, ahead, back a little as the rest goes over them; and with all of it, about the ankles.</summary>
    internal static Vector3 LeanHips(in LeanBend bend, float unit) {
        const float legs = .915f;                                // (the ankles to where the body turns)
        return (new Vector3(bend.Shift.X, -bend.Down, bend.Shift.Y + bend.Ahead - .05f * MathF.Sin(bend.Over * MathF.PI / 180) - .06f * bend.Down * (1 - bend.Kneel))
            + Vector3.Transform(Vector3.UnitY, LeanAll(bend.Tilt, bend.Aside)) * legs - Vector3.UnitY * legs) * unit;
    }

    /// <summary>A shoulder once it's bent so, and how the chest's turned by it.</summary>
    internal static (Vector3 At, Quaternion By) LeanTo(in LeanBase from, int side, in LeanBend bend) {
        Vector3 waist = from.Waist, chest = from.Chest, top = from.Top, at = from.Shoulder(side);
        var by = Quaternion.Identity;
        void Turn(Vector3 about, Quaternion q) { Vector3 R(Vector3 v) => about + Vector3.Transform(v - about, q); (waist, chest, top, at) = (R(waist), R(chest), R(top), R(at)); by = q * by; }
        Turn(from.Hips, LeanPart(bend, 0));
        Turn(waist, LeanPart(bend, 1));
        Turn(chest, LeanPart(bend, 2));
        Turn(top, LeanPart(bend, 3));
        return (at + LeanHips(bend, from.Unit), Quaternion.Normalize(by));
    }

    /// <summary>The crouch key's level as legs: down on the feet, then on the knees as low as that, on down onto the heels; risen on them.</summary>
    internal static LeanBend LeanCrouch(float level) => level <= 0 ? default
        : level <= Crouching.Squat + .001f ? new(0, 0, 0, Crouching.SquatDrop * MathF.Min(level, Crouching.Squat))
        : level > Crouching.Most ? new(0, 0, 0, Crouching.SquatDrop * Math.Clamp(Crouching.Squat - (level - Crouching.Risen), Crouching.Squat - Crouching.KneelUp, Crouching.Squat), Kneel: 1)
        : new(0, 0, 0, Crouching.SquatDrop + .15f * MathF.Min((level - Crouching.Squat) / (Crouching.Sat - Crouching.Squat), 1), Kneel: 1);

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

    /// <summary>As little of a bend as gets these wrists (its own space; null: that hand isn't on anything) in reach, stood there - and what each still
    /// lacks. Always worked out from standing, each thing it can do taking its share by how easy it comes: no two ways about it to jump between.
    /// feet: where the hips are for the feet as put; level: the crouch key's; wall: what it's on is upright.</summary>
    internal static LeanBend LeanNeeds(in LeanBase from, Vector3? left, Vector3? right, LeanStance stands, Vector2 feet, float level, bool wall, out float shortLeft, out float shortRight) {
        var bend = LeanCrouch(level) with { Shift = feet };
        (shortLeft, shortRight) = (0, 0);
        if(left == null && right == null) return bend;
        // (as if it stood where the game has it, and they were that much nearer)
        if(left is { } p) left = stands.Back(p, from.Pivot, from.Unit);
        if(right is { } q) right = stands.Back(q, from.Pivot, from.Unit);
        var middle = left is { } a_ ? right is { } b_ ? (a_ + b_) / 2 : a_ : right!.Value;
        var toward = new Vector2(middle.X - from.Pivot.X, middle.Z - from.Pivot.Z);
        toward = toward.LengthSquared() < 1e-6f ? Vector2.UnitY : Vector2.Normalize(toward);
        // the feet put back from it: that's leant, all of it as one. Not: what's low by the knees, what's far across by the back
        var back = SmoothStep(Math.Clamp((-Vector2.Dot(feet, toward) - .03f) / .09f, 0, 1));
        var low = ((from.Left.Y + from.Right.Y) / 2 - middle.Y) / from.Unit;
        // (nor over into a wall)
        var knees = SmoothStep(Math.Clamp(wall ? (low - .30f) / .16f : (low - .45f) / .30f, 0, 1));
        // (over, turned, ahead, down, leant: how easy each comes)
        Span<float> easy = stackalloc float[] { (9 - 6 * back) * (wall ? 1 - .75f * knees : 1), left != null && right != null ? 5 : 17, .045f * (1 - back), bend.Kneel > 0 ? 0 : .012f + .09f * knees, 40 * back };
        Span<float> has = stackalloc float[5], least = stackalloc float[] { 0, -LeanTurns, 0, 0, 0 }, most = stackalloc float[] { LeanOver, LeanTurns, LeanAhead, MathF.Max(0, LeanDown - bend.Down), LeanTilts };
        Span<float> l = stackalloc float[5], r = stackalloc float[5], was = stackalloc float[5];
        LeanBend As(ReadOnlySpan<float> v) => bend with { Over = v[0], Turn = v[1], Ahead = v[2], Down = bend.Down + v[3], Tilt = v[4] * toward.Y, Aside = v[4] * toward.X };
        float Lacks(in LeanBase b, int side, Vector3? wrist, in LeanBend how, float reach) => wrist is { } w ? Vector3.Distance(LeanTo(b, side, how).At, w) - reach * b.Arm(side) : -1;
        for(var again = 0; again < 14; again++) {
            var now = As(has);
            float a = Lacks(from, 0, left, now, LeanReach), c = Lacks(from, 1, right, now, LeanReach);
            if(a < .0005f && c < .0005f) break;
            // (what a little more of each does)
            for(var i = 0; i < 5; i++) {
                var little = .1f * easy[i];
                if(little <= 0) { l[i] = r[i] = 0; continue; }
                var kept = has[i];
                has[i] = kept + little;
                var then = As(has);
                (l[i], r[i]) = (a > 0 ? (a - Lacks(from, 0, left, then, LeanReach)) / little * easy[i] : 0, c > 0 ? (c - Lacks(from, 1, right, then, LeanReach)) / little * easy[i] : 0);
                has[i] = kept;
                // (at its end: no more that way)
                if(kept >= most[i] - 1e-4f && l[i] + r[i] > 0 || kept <= least[i] + 1e-4f && l[i] + r[i] < 0) l[i] = r[i] = 0;
            }
            float ll = 1e-6f, lr = 0, rr = 1e-6f;
            for(var i = 0; i < 5; i++) { ll += l[i] * l[i]; lr += l[i] * r[i]; rr += r[i] * r[i]; }
            float x = 0, y = 0;
            if(a > 0 && c > 0) {
                var d = ll * rr - lr * lr + 1e-9f;
                (x, y) = ((a * rr - c * lr) / d, (c * ll - a * lr) / d);
            }
            // (one hand's all it takes: the other's nearer with it)
            if(x <= 0 || y <= 0) (x, y) = (a > c ? a / ll : 0f, a > c ? 0f : c / rr);
            var moved = 0f;
            for(var i = 0; i < 5; i++) {
                was[i] = has[i];
                has[i] = Math.Clamp(has[i] + Math.Clamp((l[i] * x + r[i] * y) * easy[i], -2 * easy[i], 2 * easy[i]), least[i], most[i]);
                if(easy[i] > 0) moved = MathF.Max(moved, MathF.Abs(has[i] - was[i]) / easy[i]);
            }
            if(moved < .002f) break;
        }
        var best = As(has);
        shortLeft = MathF.Max(0, Lacks(from, 0, left, best, LeanMost));
        shortRight = MathF.Max(0, Lacks(from, 1, right, best, LeanMost));
        return best;
    }

    /// <summary>How far out to the side a crouch has the knees (degrees).</summary>
    internal static float LeanSpread(float down) => 42 * SmoothStep(Math.Clamp(down / .45f, 0, 1));
    /// <summary>How much further off what's upright they are for their knees, so far down.</summary>
    internal static float LeanKneeRoom(float down) {
        if(down < .02f) return 0;
        const float thigh = .356f, shin = .456f;
        var leg = MathF.Max(thigh + shin - .002f - down, .15f);
        var cos = Math.Clamp((thigh * thigh + leg * leg - shin * shin) / (2 * thigh * leg), -1, 1);
        var ahead = thigh * MathF.Sqrt(1 - cos * cos) * MathF.Cos(LeanSpread(down) * MathF.PI / 180);
        // (straight legs are a little bent as they are)
        return MathF.Max(0, MathF.Min(ahead, .30f) + .05f - LeanClear) * SmoothStep(Math.Clamp((down - .02f) / .10f, 0, 1));
    }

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
    internal readonly record struct LeanWall(Vector2 Ahead, float May, bool On);
    internal static LeanStance LeanClears(LeanStance at, ReadOnlySpan<LeanWall> walls) {
        foreach(var wall in walls) at = LeanStop(at, wall.Ahead, wall.May, wall.On, 0);
        return at;
    }
    /// <summary>What a spot has in the way: hips, at, way: the world's; keep: how far off it they stay (metres).</summary>
    internal static LeanWall LeanWallOf(in LeanBase from, Vector3 hips, Vector3 at, Vector3 way, float keep, bool on, Quaternion toModel, float scale) {
        var ahead = Vector3.Transform(way, toModel);
        return new(new(ahead.X, ahead.Z), (Vector3.Dot(at - hips, way) - keep) / (MathF.Max(scale, .05f) * from.Unit), on);
    }
    /// <summary>How far off it the hips stay, stood or crouched - or down to it, it being low.</summary>
    internal static float LeanKeeps(in LeanBase from, Vector3 wrist, float keep, float level, bool upright, float scale) {
        var low = ((from.Left.Y + from.Right.Y) / 2 - wrist.Y) / from.Unit;
        // (a crouch: as much as all of one takes, once - not a shuffle back at every notch of the wheel)
        var room = level > Crouching.Squat + .001f ? .23f : level > .10f ? .17f : LeanKneeRoom(.50f * SmoothStep(Math.Clamp((low - .45f) / .36f, 0, 1)));
        return (keep > 0 ? keep : .30f * scale) + (upright ? 0 : room * scale);
    }

    /// <summary>Where to stand for those: where they are, as long as that's got to upright - else up to them, once, and there it stays.</summary>
    internal static LeanStance LeanStandsFor(in LeanBase from, LeanStance goal, float faces, bool rooted, Vector3? left, Vector3? right, ReadOnlySpan<LeanWall> walls, Vector2 feet, float level, bool wall, bool fresh) {
        var here = LeanClears(goal, walls);
        var how = LeanNeeds(from, left, right, here, feet, level, wall, out var l, out var r);
        var crouch = LeanCrouch(level);
        var toil = (how with { Down = MathF.Max(0, how.Down - crouch.Down) }).Toil + 2500 * MathF.Max(l, r) / from.Unit;
        // (too near as well: the elbow far behind)
        var near = 0f;
        foreach(var (wrist, side) in new[] { (left, 0), (right, 1) }) if(wrist is { } w) {
            var at = here.Out(from.Shoulder(side) + new Vector3(feet.X, -crouch.Down, feet.Y) * from.Unit, from.Pivot, from.Unit);
            near = MathF.Max(near, .42f - Vector3.Distance(at, w) / from.Arm(side));
        }
        if(toil < 7 && near <= 0 || rooted && l <= 0 && r <= 0) return here;
        var best = LeanClears(LeanPlace(from, left, right, level, fresh || goal == default && faces == 0 ? null : here.Yaw), walls);
        if(near > 0 && toil < 7) return best;
        // (no better there: here)
        var there = LeanNeeds(from, left, right, best, feet, level, wall, out l, out r);
        return best.To(here) > .06f && (there with { Down = MathF.Max(0, there.Down - crouch.Down) }).Toil + 2500 * MathF.Max(l, r) / from.Unit < toil - 5 ? best : here;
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
