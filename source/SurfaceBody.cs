using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The body with a hand on something (SurfaceHands.cs). It stands: over its feet, upright, near enough for the arm to get there bent. The game keeps
// you well off most things, so first it goes up to it, foot before foot - decided once for a spot, and that's where it stays. What's low is got to by
// the knees, what's far across by the back, and no more of either than it takes. The crouch key's a crouch. The feet put back by hand (LegHandle.cs),
// it leans: from the ankles, on its hands. Turned, it goes round with you, as far as the hand on it lets it; past that the hand comes off.
// Only how it's drawn: where someone is stays the game's. Put on with a drunk's sway (RpTipsyBody.cs), before the arms.
public sealed partial class Plugin {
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
    private readonly Dictionary<(nint Who, int Side), (Vector3 Wrist, long At)> rpReaches = ByAddress.Map<(nint Who, int Side), (Vector3 Wrist, long At)>(k => k.Who);   // (a hand pouring into what stands somewhere: where that wrist's to be. The body bends to it as to one that's on something)

    internal sealed class LeanBody {
        public LeanBase Base;                                    // (calm: what's decided isn't, by a breath)
        public bool Calm;
        public LeanBend Aims;                                    // (what the bend's after: eased twice)
        public float Faces;                                      // (turned so much off the way the game has them, as they mean to: hands let it or not)
        public readonly float[] Past = new float[2];             // (turned further than that hand goes: for so long)
        public long TurnedAt;
        public bool Unwinds;                                     // (nothing in hand: they face as the game has them again)
        public LeanBend Bend;
        public LeanStance Stands, Goal;                          // (the hips now; where it's going)
        public float Turns;                                      // (how fast they're turning, degrees a second)
        public readonly LeanFoot[] Feet = { new(), new() };
        public readonly LegPose[] Legs = { LegPose.None, LegPose.None };   // (put by hand, as shown: LegHandle.cs)
        public readonly float[] Short = new float[2];
        public int Frame = -100, Last = -1;                      // (Last: the foot that went last)
        public readonly (Vector3 At, Vector3 Way, float Keep, bool On)?[] Stops = new (Vector3, Vector3, float, bool)?[2];   // (what they're not to walk into: up to so far off there, that way - the world's)
        public float ToGo;                                       // (metres, about: till it's there)
        public Vector3 RootAt;
        public float RootYaw;
        public bool Rooted;                                      // (a hand on somebody: no step away from them, if the arm gets there without)
        public bool Stays, Held;                                 // (stays there till it walks off; a hand on something a moment ago)
        public float Fast;                                       // (how fast the game moves them, m/s)
        public void Clear() {
            (Bend, Aims, Stands, Goal, Stays, Held, Fast, Last, Faces, Calm, Unwinds, Turns) = (default, default, default, default, false, false, 0, -1, 0, false, false, 0);
            Past[0] = Past[1] = 0;
            foreach(var foot in Feet) (foot.At, foot.From, foot.To, foot.Done, foot.Lift) = (default, default, default, 1, 0);
            (Stops[0], Stops[1]) = (null, null);
            Legs[0] = Legs[1] = LegPose.None;
        }
        public bool On => Bend != default || Stands != default || Feet[0].At != default || Feet[1].At != default || Legs[0].Any || Legs[1].Any;
    }
    /// <summary>A foot on its way from one place it stood to the next.</summary>
    internal sealed class LeanFoot {
        public LeanStance At, From, To;
        public float Done = 1, Lift;
        public void Go(in LeanStance to) => (From, To, Done) = (At, to, 0);
        public void Step(float dt) {
            if(Done >= 1) { Lift = 0; return; }
            Done = MathF.Min(1, Done + dt / LeanStepTime);
            At = Done >= 1 ? To : LeanStance.Between(From, To, Done * Done * (3 - 2 * Done));
            // (off the floor softly: straight up, the hips popped up with it)
            Lift = MathF.Sin(MathF.PI * Done) * MathF.Sin(MathF.PI * Done) * Math.Clamp(.025f + .10f * From.To(To), 0, .07f);
        }
    }
    private readonly Dictionary<nint, LeanBody> leanBodies = new();

    private const float LeanOver = 66, LeanTurns = 32, LeanAhead = .07f, LeanDown = .55f, LeanTilts = 38, LeanBack = .45f;   // (at most; Back: off what's there, stood too near)
    private const float LeanStepMost = 1.05f, LeanStride = .33f, LeanStepTime = .36f, LeanClear = .15f;   // (to it at most; one foot past the other; a step's seconds; the hips off what's there)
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
        : level <= Crouching.CrouchSquat + .001f ? new(0, 0, 0, Crouching.CrouchSquatDrop * MathF.Min(level, Crouching.CrouchSquat))
        : level > Crouching.CrouchMost ? new(0, 0, 0, Crouching.CrouchSquatDrop * Math.Clamp(Crouching.CrouchSquat - (level - Crouching.CrouchRisen), Crouching.CrouchSquat - Crouching.CrouchKneelUp, Crouching.CrouchSquat), Kneel: 1)
        : new(0, 0, 0, Crouching.CrouchSquatDrop + .15f * MathF.Min((level - Crouching.CrouchSquat) / (Crouching.CrouchSat - Crouching.CrouchSquat), 1), Kneel: 1);

    /// <summary>The hips over the feet as they've been put: a foot in the air has nothing on it.</summary>
    internal static Vector2 LeanOverFeet(LegPose left, LegPose right) {
        static float On(LegPose leg) => 1 - SmoothStep(Math.Clamp(leg.Foot.Y / .12f, 0, 1));
        float a = On(left), b = On(right);
        return a + b < .05f ? default : (new Vector2(left.Foot.X, left.Foot.Z) * a + new Vector2(right.Foot.X, right.Foot.Z) * b) / (a + b);
    }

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

    /// <summary>(The bone update, first) yours as the game has it, while you're looking for something to take hold of.</summary>
    private void LeanBodiesRead() {
        if(Environment.TickCount64 - leanLooks < 500 && SelfActor() is { } me) LeanRead(me.Address);
        foreach(var key in leans.Keys) LeanRead(key.Who);
        foreach(var remote in remotes.Values) if((remote.Stance != null || remote.Legs != null) && remote.Owner != 0) LeanRead(remote.Owner);
        if(leanBodies.Count > 0) foreach(var who in leanBodies.Where(b => b.Value.On || b.Value.Stays).Select(b => b.Key).ToArray()) LeanRead(who);
        if(leanBodies.Count > 0) foreach(var who in leanBodies.Where(b => renderFrame - b.Value.Frame > 30).Select(b => b.Key).ToArray()) leanBodies.Remove(who);
    }

    private unsafe void LeanRead(nint who) {
        if(!ObjectAlive(who) || leanBodies.TryGetValue(who, out var had) && had.Frame == renderFrame) return;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(who);
        // (as the game's got it: what we did last frame is still on it, if it hasn't moved it since)
        bool At(string name, out Vector3 at, out Quaternion turn) {
            (at, turn) = (default, Quaternion.Identity);
            var index = BoneIndex(body, pose, name);
            if(index < 0) return false;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            var start = StartOf(body, index, *bone);
            (at, turn) = (ToVector(start.Translation), Quaternion.Normalize(new Quaternion(start.Rotation.X, start.Rotation.Y, start.Rotation.Z, start.Rotation.W)));
            return float.IsFinite(at.LengthSquared());
        }
        var b = new LeanBase();
        if(!At("n_hara", out b.Hips, out _) || !At("j_sebo_a", out b.Waist, out _) || !At("j_sebo_b", out b.Chest, out _) || !At("j_sebo_c", out b.Top, out var chest)) return;
        b.Heading = Quaternion.Normalize(chest * Quaternion.Inverse(RestTurn(pose, BoneIndex(body, pose, "j_sebo_c"))));
        for(var side = 0; side < 2; side++) {
            var s = SideName[side];
            if(!At($"j_ude_a_{s}", out var shoulder, out _) || !At($"j_ude_b_{s}", out var elbow, out _) || !At($"j_te_{s}", out var wrist, out _)) return;
            var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            if(side == 0) (b.Left, b.ArmLeft) = (shoulder, arm); else (b.Right, b.ArmRight) = (shoulder, arm);
        }
        b.Unit = Math.Clamp(b.ArmLeft / .46f, .3f, 2);
        if(had == null) leanBodies[who] = had = new LeanBody();
        LeanCalm(had, ref b);
        had.Rooted = SelfActor()?.Address == who && (HandBusy(0) || HandBusy(1));
        (had.Base, had.Frame) = (b, renderFrame);
    }

    /// <summary>A body as it is on the whole, not at this breath: what it does about something isn't to come and go with an idle, a stretch.</summary>
    private void LeanCalm(LeanBody body, ref LeanBase b) {
        var had = body.Base;
        var on = body.On;
        // (new, or altogether another pose: that's how it is)
        if(body.Calm && Vector3.Distance(had.Top, b.Top) < .30f * b.Unit) {
            var k = 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) / (on ? 4f : .25f));
            (b.Hips, b.Waist, b.Chest, b.Top, b.Left, b.Right) = (Vector3.Lerp(had.Hips, b.Hips, k), Vector3.Lerp(had.Waist, b.Waist, k), Vector3.Lerp(had.Chest, b.Chest, k), Vector3.Lerp(had.Top, b.Top, k), Vector3.Lerp(had.Left, b.Left, k), Vector3.Lerp(had.Right, b.Right, k));
            b.Heading = Quaternion.Normalize(Quaternion.Slerp(had.Heading, b.Heading, k));
        }
        b.Pivot = on ? had.Pivot : b.Hips;
        body.Calm = true;
    }

    /// <summary>The body's free to be leant: no kiss, no DPS, no phone, not carried, on a mount, sat. (Down by its key: once a hand's on something that's
    /// what this does.)</summary>
    private bool LeanFree(nint who) => !CrowdBusy(who, crouching.CrouchSeenDown(who)) && (crouching.CrouchLevelOf(who) <= .001f || !LeansOn(who)) && !crouching.CrouchedEarly(who) && !Mounted(who) && !Seated(who);

    /// <summary>A hand of theirs is on something.</summary>
    private bool LeansOn(nint who) => leans.TryGetValue((who, 0), out var a) && !a.Going || leans.TryGetValue((who, 1), out var b) && !b.Going;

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
        var room = level > Crouching.CrouchSquat + .001f ? .23f : level > .10f ? .17f : LeanKneeRoom(.50f * SmoothStep(Math.Clamp((low - .45f) / .36f, 0, 1)));
        return (keep > 0 ? keep : .30f * scale) + (upright ? 0 : room * scale);
    }

    /// <summary>Where to stand for those: where they are, as long as that's got to upright - else up to them, once, and there it stays.</summary>
    internal static LeanStance LeanStandsFor(LeanBody body, Vector3? left, Vector3? right, ReadOnlySpan<LeanWall> walls, Vector2 feet, float level, bool wall, bool fresh) {
        var here = LeanClears(body.Goal, walls);
        var how = LeanNeeds(body.Base, left, right, here, feet, level, wall, out var l, out var r);
        var crouch = LeanCrouch(level);
        var toil = (how with { Down = MathF.Max(0, how.Down - crouch.Down) }).Toil + 2500 * MathF.Max(l, r) / body.Base.Unit;
        // (too near as well: the elbow far behind)
        var near = 0f;
        foreach(var (wrist, side) in new[] { (left, 0), (right, 1) }) if(wrist is { } w) {
            var at = here.Out(body.Base.Shoulder(side) + new Vector3(feet.X, -crouch.Down, feet.Y) * body.Base.Unit, body.Base.Pivot, body.Base.Unit);
            near = MathF.Max(near, .42f - Vector3.Distance(at, w) / body.Base.Arm(side));
        }
        if(toil < 7 && near <= 0 || body.Rooted && l <= 0 && r <= 0) return here;
        var best = LeanClears(LeanPlace(body.Base, left, right, level, fresh || body.Goal == default && body.Faces == 0 ? null : here.Yaw), walls);
        if(near > 0 && toil < 7) return best;
        // (no better there: here)
        var there = LeanNeeds(body.Base, left, right, best, feet, level, wall, out l, out r);
        return best.To(here) > .06f && (there with { Down = MathF.Max(0, there.Down - crouch.Down) }).Toil + 2500 * MathF.Max(l, r) / body.Base.Unit < toil - 5 ? best : here;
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

    // ---- the crouch key, a hand on something: a crouch, there

    private volatile float leanLevel;                            // (as the crouch key's own)
    private float LeanLevelOf(nint who) => SelfActor() is { } me && me.Address == who ? LeansOn(who) || LeanStays(who) ? leanLevel : LeanNoBow(crouching.CrouchYours)
        : !LeansOn(who) && RemoteFor(who)?.Stance is { } said ? said.Level
        : MathF.Max(leans.TryGetValue((who, 0), out var a) ? a.Level : 0, leans.TryGetValue((who, 1), out var b) ? b.Level : 0);
    /// <summary>Stood somewhere they stepped to, till they walk off.</summary>
    private bool LeanStays(nint who) => leanBodies.TryGetValue(who, out var body) && body.Stays && (body.Goal != default || body.Legs[0].Any || body.Legs[1].Any || who == leanMe && leanLevel > .001f);
    /// <summary>(Folded over the knees: not with a hand on something. Sat on the heels.)</summary>
    internal static float LeanNoBow(float level) => level is > Crouching.CrouchSat and <= Crouching.CrouchMost ? Crouching.CrouchSat : level;
    /// <summary>(The crouch key's wheel) True: it's had you down there, a hand on something - or where you've stepped to, none.</summary>
    private bool LeanWheel(nint me, float notches) {
        if(!LeansOn(me) && !LeanStays(me)) return false;
        if(notches != 0) leanLevel = LeanNoBow(Crouching.CrouchWheel(leanLevel, -notches * Crouching.CrouchStep));
        return true;
    }
    /// <summary>(A hand of yours just put on something) crouched: it stays so, by this from here on.</summary>
    private void LeanFromCrouch() {
        if(crouching.CrouchYours <= .001f) return;
        leanLevel = LeanNoBow(crouching.CrouchYours);
        crouching.CrouchStand();
    }
    /// <summary>(The bone update) the legs taken over from the crouch as low as it has them: up from there, or on down.</summary>
    private void LeanTakesLegs(nint who, Tipsy t) {
        if(!LeansOn(who) || crouching.CrouchLevelOf(who) > .001f || !crouching.CrouchSeenDown(who) || !LeanFree(who) || !leanBodies.TryGetValue(who, out var body)) return;
        if(kissStances.Remove(who, out var stance)) {
            var w = SmoothStep(Math.Clamp(stance.W, 0, 1));
            var its = LeanCrouch(LeanLevelOf(who));
            body.Bend = body.Bend with { Down = MathF.Max(body.Bend.Down, (stance.To.Kneel ? MathF.Max(its.Down, .41f) : MathF.Min(stance.To.Drop, LeanDown)) * w), Kneel = stance.To.Kneel ? w : body.Bend.Kneel };
            body.Aims = body.Bend;
            t.Weight = 1;
        }
        crouching.CrouchForget(who);
    }

    /// <summary>(The bone update) where it's to be now: a step on, bent on.</summary>
    private void LeanStep(nint who) {
        if(!leanBodies.TryGetValue(who, out var body)) return;
        Vector3? left = null, right = null;
        var level = LeanLevelOf(who);
        var dt = Math.Clamp(lastDt, 0, .1f);
        var free = LeanFree(who);
        var mine = SelfActor()?.Address == who;
        var held = LeansOn(who);
        var unit = body.Base.Unit;
        for(var side = 0; side < 2; side++) if(body.Stops[side] is { } stop) body.Stops[side] = stop with { On = false };
        Span<LeanWall> walls = stackalloc LeanWall[2];
        walls.Clear();
        var hips = Vector3.Zero;
        var fresh = false;
        var wall = false;
        var toModel = Quaternion.Identity;
        var scale = 1f;
        if(Root(who, out var rootAt, out var rootTurn, out var rootScale)) {
            var fast = body.RootAt == Vector3.Zero || dt <= 0 ? 0 : new Vector2(rootAt.X - body.RootAt.X, rootAt.Z - body.RootAt.Z).Length() / dt;
            var ahead = Vector3.Transform(Vector3.UnitZ, rootTurn);
            var yaw = MathF.Atan2(ahead.X, ahead.Z) * 180 / MathF.PI;
            if(body.On) {
                // (somewhere else altogether: nothing of it there)
                if(Vector3.Distance(rootAt, body.RootAt) > 2.5f) { body.Clear(); }
                // (turned where they are: they go round with it on their spot - and the feet, on the floor, after them)
                var by = MathF.IEEERemainder(yaw - body.RootYaw, 360);
                if(MathF.Abs(by) > .01f) {
                    foreach(var foot in body.Feet) (foot.At, foot.From, foot.To) = (foot.At.Kept(by, true), foot.From.Kept(by, true), foot.To.Kept(by, true));
                    body.Goal = body.Goal.Kept(by, false);
                    body.Stands = body.Stands.Kept(by, true);
                    body.TurnedAt = Environment.TickCount64;
                    body.Unwinds |= !held;
                }
            }
            body.RootYaw = yaw;
            body.RootAt = rootAt;
            body.Fast += (MathF.Min(fast, 10) - body.Fast) * (1 - MathF.Exp(-dt * 14));
            (toModel, scale) = (Quaternion.Inverse(rootTurn), MathF.Max(rootScale.Y, .05f));
            hips = rootAt + Vector3.Transform(body.Base.Pivot * rootScale, rootTurn);
            for(var side = 0; side < 2 && free; side++) {
                if(!leans.TryGetValue((who, side), out var lean) || lean.Wrist == Vector3.Zero) continue;
                // (let go of: it stays till the hand's off it)
                if(lean.Going && !(rpArms.TryGetValue((who, side), out var arm) && arm.Weight > .45f && arm.Type.StartsWith("lean", StringComparison.Ordinal))) continue;
                var wrist = Vector3.Transform(lean.Wrist - rootAt, toModel) / rootScale;
                wrist = LeanGoesDown(body.Base, lean, wrist, level);
                if(side == 0) left = wrist; else right = wrist;
                // (which way it's in front of them: as it was when the hand went there, whichever way they walk round it since)
                if(lean.Way == Vector3.Zero || Vector3.DistanceSquared(lean.WayFor, lean.Stands) > .09f) (lean.Way, lean.WayFor) = (SafeNormal(new Vector3(lean.Stands.X - hips.X, 0, lean.Stands.Z - hips.Z), Vector3.Transform(Vector3.UnitZ, rootTurn)), lean.Stands);
                body.Stops[side] = (lean.Stands, lean.Way, LeanKeeps(body.Base, wrist, lean.Keep, level, lean.Pole, scale), !lean.Going);
                if(!lean.Stood) { lean.Stood = true; fresh = true; }
                wall |= lean.Wall;
            }
        }
        // (a hand pouring into what stands there: down and over to that too)
        for(var side = 0; side < 2 && free; side++)
            if((side == 0 ? left : right) == null && rpReaches.TryGetValue((who, side), out var reaches) && Environment.TickCount64 - reaches.At < 400 && Root(who, out var atNow, out var turnNow, out var sizeNow)) {
                var wrist = Vector3.Transform(reaches.Wrist - atNow, Quaternion.Inverse(turnNow)) / sizeNow;
                if(side == 0) left = wrist; else right = wrist;
            }
        for(var side = 0; side < 2; side++) if(body.Stops[side] is { } stop) walls[side] = LeanWallOf(body.Base, hips, stop.At, stop.Way, stop.Keep, stop.On, toModel, scale);
        var (one, two) = (body.Feet[0], body.Feet[1]);
        var pair = RemoteFor(who);
        if(held) body.Stays = true;
        else if(pair != null && !Client.IsGPosing) body.Stays = pair.Stance != null || pair.Legs != null;
        if(!free || body.Fast > .5f || pair == null && leanStayOff) body.Stays = false;
        var wasGoal = body.Goal;
        var put = LeanOverFeet(body.Legs[0], body.Legs[1]);
        if(held && pair?.Stance is { } with && !Client.IsGPosing && LeanTold(with, toModel, scale * unit, LeanTheirs(pair, rootAt) - rootAt) is var its) {
            // (a pair's: where they say they are, a hand on something too)
            if(its.To(body.Goal) > .02f) body.Goal = its;
            body.Faces = its.Yaw;
            walls.Clear();
        } else if(held) {
            // (decided once for a spot, and then only if that can't be got to any more - not while a foot's in the air)
            if(one.Done >= 1 && two.Done >= 1 || body.Goal == default) {
                var stands = LeanStandsFor(body, left, right, walls, put, level, wall, fresh && (left == null || right == null));
                if(stands.To(body.Goal) > .02f) {
                    if(fresh || body.Goal == default && body.Faces == 0) body.Faces = stands.Yaw;
                    body.Goal = stands;
                }
            }
            // (turned as they mean to, as far as each hand lets them: past that it comes off)
            var turned = 0f;
            for(var side = 0; side < 2; side++) {
                if((side == 0 ? left : right) is not { } wrist || !leans.TryGetValue((who, side), out var lean) || lean.Going) { body.Past[side] = 0; continue; }
                var past = LeanPast(body.Base, side, wrist, body.Goal with { Yaw = body.Faces });
                body.Past[side] = MathF.Abs(past) > 38 ? body.Past[side] + dt : 0;
                if(mine && body.Past[side] > .10f) { lean.Going = body.Unwinds = true; continue; }
                if(MathF.Abs(past) > MathF.Abs(turned)) turned = past;
            }
            body.Goal = body.Goal with { Yaw = MathF.IEEERemainder(body.Faces + turned, 360) };
        } else if(!body.Stays) {
            // (stood there till the hand's off it; walked off, or done with: back)
            if(left == null && right == null || body.Fast > .5f || !free) (body.Goal, body.Faces) = (default, 0);
        } else if(pair?.Stance is { } told && !Client.IsGPosing) {
            // (a pair's: where they say they are)
            var there = LeanTold(told, toModel, scale * unit, LeanTheirs(pair, rootAt) - rootAt);
            if(there.To(body.Goal) > .04f) body.Goal = there;
        } else if(body.Held) {
            // (just let go of: there, that's where they are now. On the way yet: no further than the step they're on)
            if(body.ToGo > .12f) body.Goal = one.Done < 1 ? one.To : two.Done < 1 ? two.To : body.Stands;
            if(body.Goal.Step.Length() < .10f && MathF.Abs(body.Goal.Yaw) < 25) body.Goal = default;
            body.Faces = body.Goal.Yaw;
        } else if(!body.Unwinds) body.Faces = body.Goal.Yaw;     // (somewhere they've gone up to, nothing in hand: RpAtTheBar.cs)
        else {
            // (nothing in hand, and turned: they face as the game has them again)
            body.Faces *= MathF.Exp(-dt * 6);
            body.Unwinds = MathF.Abs(body.Faces) >= 1;
            body.Goal = body.Goal with { Yaw = MathF.Abs(body.Faces) < 1 ? 0 : body.Faces };
        }
        // (and that's never past what the feet are let go to: they'd try again and again)
        body.Goal = LeanClears(body.Goal, walls);
        if(held) body.Unwinds = false;
        body.Held = held;
        // (the legs as they've been put, there; off to another spot, not any more)
        if(pair == null && wasGoal != default && Vector2.Distance(body.Goal.Step, wasGoal.Step) > .25f) legPoses[0] = legPoses[1] = LegPose.None;
        for(var side = 0; side < 2; side++) body.Legs[side] = body.Legs[side].Toward(body.Stays && free ? LegWanted(who, side) : LegPose.None, 1 - MathF.Exp(-dt * (mine && footDrag != null ? 34 : 16)));
        if(body.Fast > .5f || !free) {
            // (walking off, or somebody else's: the game's own feet again - at a walk that goes with theirs)
            var by = (free ? MathF.Max(.9f, .45f * body.Fast) : 2.2f) * dt;
            var turned = MathF.Exp(-dt * 8);
            foreach(var foot in body.Feet) { foot.Done = 1; foot.Lift = 0; foot.At = foot.At.Less(by, turned); }
        } else {
            one.Step(dt);
            two.Step(dt);
            if(one.Done >= 1 && two.Done >= 1) {
                float a = one.At.To(body.Goal), b = two.At.To(body.Goal);
                float off = MathF.Max(Vector2.Distance(one.At.Step, body.Goal.Step), Vector2.Distance(two.At.Step, body.Goal.Step)), round = MathF.Max(MathF.Abs(MathF.IEEERemainder(one.At.Yaw - body.Goal.Yaw, 360)), MathF.Abs(MathF.IEEERemainder(two.At.Yaw - body.Goal.Yaw, 360)));
                // (still turning: after it once it's well round. A step's worth it, or it isn't taken)
                var waits = Environment.TickCount64 - body.TurnedAt < 220;
                if(off > .05f || round > (waits ? 28 : 7) || body.Last >= 0 && MathF.Max(a, b) > .02f) {
                    // (the one that's behind; both alike, the one on the side it turns or goes to - never the same twice while there's a way to go)
                    var which = MathF.Abs(a - b) > .02f ? a > b ? 0 : 1 : body.Last >= 0 && MathF.Max(a, b) > .1f ? 1 - body.Last : MathF.IEEERemainder(body.Goal.Yaw - one.At.Yaw, 360) + (body.Goal.Step.X - one.At.Step.X) * 60 >= 0 ? 0 : 1;
                    var (goes, stays) = which == 0 ? (one, two) : (two, one);
                    var way = body.Goal.Step - stays.At.Step;
                    var length = way.Length();
                    var rest = MathF.IEEERemainder(body.Goal.Yaw - stays.At.Yaw, 360);
                    // (well round first, on the spot more or less, then off: or the legs go through each other)
                    var stride = LeanStride * Math.Clamp(1.5f - MathF.Abs(rest) / 90, .12f, 1);
                    goes.Go(new(length > stride ? stays.At.Step + way * (stride / length) : body.Goal.Step, MathF.IEEERemainder(stays.At.Yaw + Math.Clamp(rest, -55, 55), 360)));
                    body.Last = which;
                } else body.Last = -1;
            }
        }
        // (and never into it, walked on or not: no further than its front)
        for(var side = 0; side < 2; side++) {
            if(body.Stops[side] is not { } stop) continue;
            // (a step's pace, not in one go: what's stopped is on its way back already)
            var most = MathF.Max(1.3f, 1.6f * body.Fast) * dt / (scale * unit);
            foreach(var foot in body.Feet) {
                var to = LeanStop(foot.At, walls[side].Ahead, walls[side].May, stop.On);
                var over = Vector2.Distance(to.Step, foot.At.Step);
                if(over > 0) foot.At = foot.At with { Step = Vector2.Lerp(foot.At.Step, to.Step, MathF.Min(1, most / over)) };
            }
        }
        // (the hips over the feet, but round with where they mean to face - no further than legs go)
        var between = LeanStance.Between(one.At, two.At, .5f);
        // (going on as one step follows the other, not stopping dead between them)
        var step = Vector2.Lerp(body.Stands.Step, between.Step, 1 - MathF.Exp(-dt * (body.Fast > .5f || !free ? 24 : 13)));
        if(Vector2.DistanceSquared(step, between.Step) < 1e-8f) step = between.Step;
        // (never further into what's there than the feet)
        for(var side = 0; side < 2; side++) if(body.Stops[side] != null && walls[side].Ahead is var into && into != default && Vector2.Dot(step - between.Step, into) is > 0 and var past) step -= into * past;
        if(body.Fast > .5f || !free) (body.Stands, body.Turns) = (new(step, MathF.IEEERemainder(between.Yaw + MathF.IEEERemainder(body.Stands.Yaw - between.Yaw, 360) * MathF.Exp(-dt * 24), 360)), 0);
        else {
            var turns = MathF.IEEERemainder(body.Goal.Yaw - between.Yaw, 360);
            var to = between.Yaw + Math.Clamp(turns, -45, 45);
            // (round on a spring: at once at full speed, the head jerked with it)
            const float stiff = 7.5f;
            var gap = MathF.IEEERemainder(body.Stands.Yaw - to, 360);
            var push = (body.Turns + gap * stiff) * dt;
            var fades = MathF.Exp(-stiff * dt);
            body.Turns = (body.Turns - push * stiff) * fades;
            body.Stands = new(step, MathF.IEEERemainder(to + (gap + push) * fades, 360));
            if(MathF.Abs(gap) < .02f && MathF.Abs(body.Turns) < .2f) (body.Stands, body.Turns) = (new(step, MathF.IEEERemainder(to, 360)), 0);
        }
        if(!body.On && left == null && right == null && !held) (body.Stops[0], body.Stops[1]) = (null, null);
        body.ToGo = Vector2.Distance(body.Stands.Step, body.Goal.Step) + MathF.Abs(MathF.IEEERemainder(body.Stands.Yaw - body.Goal.Yaw, 360)) / 400;
        // then over to it: hardly on the way, all of it once it's there. No hand on it, the crouch key: down where they stand
        var down = held || body.Stays ? level : 0;
        var goal = held || left != null || right != null || body.Stays ? LeanNeeds(body.Base, left, right, body.Goal, put, down, wall, out body.Short[0], out body.Short[1]) : default;
        if(left == null && right == null) body.Short[0] = body.Short[1] = 0;
        var near = 1 - SmoothStep(Math.Clamp((body.ToGo - .04f) / .22f, 0, 1));
        goal = goal with { Over = goal.Over * near, Turn = goal.Turn * near, Ahead = goal.Ahead * near, Down = goal.Down * (.45f + .55f * near), Tilt = goal.Tilt * near, Aside = goal.Aside * near, Kneel = goal.Kneel * near };
        // (setting off gently: a straight leg's knee goes a long way for a little of it)
        // (a long way down or up again takes its time: the head went off with a jolt)
        var way_ = MathF.Max(MathF.Abs(goal.Down - body.Bend.Down), MathF.Max(MathF.Abs(goal.Over - body.Bend.Over) / 80, (MathF.Abs(goal.Tilt - body.Bend.Tilt) + MathF.Abs(goal.Aside - body.Bend.Aside)) / 45));
        var eases = 1 / (1 + 2.4f * way_);
        body.Aims = body.Aims.Toward(goal, 1 - MathF.Exp(-dt * 9 * eases));
        body.Bend = body.Bend.Toward(body.Aims, 1 - MathF.Exp(-dt * 13 * eases));
        if(goal == default && body.Bend.Next && body.Aims.Next) body.Bend = body.Aims = default;
        if(mine) LeanSlides(body, level, dt);
        // (all but there: there)
        if(body.Goal == default && one.Done >= 1 && two.Done >= 1 && one.At.To(default) < .021f && two.At.To(default) < .021f) {
            (one.At, two.At) = (one.At.To(default) < .002f ? default : LeanStance.Between(default, one.At, .85f), two.At.To(default) < .002f ? default : LeanStance.Between(default, two.At, .85f));
            if(one.At == default && two.At == default && MathF.Abs(body.Stands.Yaw) < .05f && body.Stands.Step.Length() < .0005f) (body.Stands, body.Turns) = (default, 0);
        }
    }

    /// <summary>A hand on a wall, a pole: where it'll be once they're down, gone down along that with them (LeanSlides).</summary>
    internal static Vector3 LeanGoesDown(in LeanBase from, LeanHand lean, Vector3 wrist, float level) =>
        level <= 0 || !(lean.Pole || lean.Thick <= 0 && MathF.Abs(lean.Out.Y) <= .5f) ? wrist
        : wrist with { Y = MathF.Min(wrist.Y, (from.Left.Y + from.Right.Y) / 2 + (.14f - LeanCrouch(level).Down) * from.Unit) };

    /// <summary>A pair's place as they've said it: off their own spot, in the body's own way.</summary>
    internal static LeanStance LeanTold(LeanStood told, Quaternion toModel, float size, Vector3 from = default) {
        var its = Vector3.Transform(new Vector3(told.Off.X + from.X, 0, told.Off.Y + from.Z), toModel) / size;
        return new(new(its.X, its.Z), told.Yaw);
    }

    /// <summary>Your hands on something, and you too low for them now, or a little too far off: along it with you, down a wall, nearer over a table (not off
    /// its edge) - and back as you come up. (Stood, a hand that's been put far across a table stays there: it's leant to.)</summary>
    private void LeanSlides(LeanBody body, float level, float dt) {
        if(leanMe == 0 || !Root(leanMe, out var rootAt, out var rootTurn, out var rootScale)) return;
        for(var side = 0; side < 2; side++) {
            if(!leans.TryGetValue((leanMe, side), out var lean) || lean.Going || lean.Bar != 0 || leanSide == side || lean.Wrist == Vector3.Zero || body.ToGo > .10f) continue;
            var flat = lean.Thick <= 0 && MathF.Abs(lean.Out.Y) > .5f;
            if(lean.Home == Vector3.Zero) lean.Home = lean.At;
            if(flat && level <= 0 && lean.Home == lean.At) continue;
            // (as they're stood, crouched - and leant, by the feet: not bent over for it)
            var (at, _) = LeanTo(body.Base, side, LeanCrouch(level) with { Shift = body.Bend.Shift, Tilt = body.Bend.Tilt, Aside = body.Bend.Aside, Over = level > 0 ? 4 : body.Bend.Over, Turn = level > 0 ? 6 * (side == 0 ? -1 : 1) : body.Bend.Turn });
            var shoulder = rootAt + Vector3.Transform(body.Goal.Out(at, body.Base.Pivot, body.Base.Unit) * rootScale, rootTurn);
            var scale = MathF.Max(rootScale.Y, .05f);
            var arm = body.Base.Arm(side) * scale;
            // (along what it's on, level or up and down: what brings it nearer)
            Vector3 Along(Vector3 way) => lean.Thick > 0 ? lean.Along * Vector3.Dot(way, lean.Along) : way - lean.Out * Vector3.Dot(way, lean.Out);
            var near = Along(shoulder - lean.Wrist);
            var off = Vector3.Distance(shoulder, lean.Wrist);
            var by = Vector3.Zero;
            if(flat) {
                if(lean.Way == Vector3.Zero) continue;
                // (straight back towards you, as far as the arm needs. You low by it, the arm comes up over its edge: right at that, then)
                // (how far it goes on towards you: as seen when it was put there)
                var toEdge = MathF.Max(0, (lean.Edge >= 0 ? lean.Edge : lean.Keep - LeanClear * scale) - .075f * scale);
                var home = lean.Wrist + lean.Home - lean.At;
                var from = shoulder - home;
                var back = -Vector3.Dot(from, lean.Way);
                var need = level <= 0 || from.Length() <= .95f * arm ? 0 : back - MathF.Sqrt(MathF.Max(0, .92f * .92f * arm * arm - from.LengthSquared() + back * back));
                var sinks = level <= 0 ? 0 : SmoothStep(Math.Clamp((lean.At.Y + .16f * scale - shoulder.Y) / (.14f * scale), 0, 1));
                by = lean.Home - lean.Way * Math.Clamp(MathF.Max(need, sinks * toEdge), 0, toEdge) - lean.At;
                if(level <= 0 && by.Length() < .003f) { lean.Wrist += lean.Home - lean.At; lean.At = lean.Home; continue; }
            } else if(off > .95f * arm && near.Length() > .01f) {
                // (so far along: to where the arm gets to it)
                var away = shoulder - lean.Wrist - near;
                var may = MathF.Sqrt(MathF.Max(0, .92f * .92f * arm * arm - away.LengthSquared()));
                by = near * MathF.Max(0, 1 - may / near.Length());
            } else if(lean.Home != lean.At) {
                var home = Along(lean.Home - lean.At);
                // (back as far as it gets)
                var share = 1f;
                while(share > .05f && Vector3.Distance(shoulder, lean.Wrist + home * share) > .93f * arm) share -= .1f;
                by = home * MathF.Max(share, 0);
                if(home.Length() < .003f) { lean.Wrist += lean.Home - lean.At; lean.At = lean.Home; continue; }
            }
            if(by.Length() < .002f) continue;
            by *= MathF.Min(1, MathF.Min(1 - MathF.Exp(-dt * 7), .9f * dt / by.Length()));
            (lean.At, lean.Wrist, lean.SlidAt) = (lean.At + by, lean.Wrist + by, Environment.TickCount64);
        }
    }

    /// <summary>Stood no further ahead than that; still on it, and the game has them nearer yet: back from it (so far at most). give: what's let be.</summary>
    internal static LeanStance LeanStop(in LeanStance at, Vector2 ahead, float may, bool on, float give = .02f) {
        if(ahead == default) return at;
        may = on ? MathF.Max(may, -LeanBack) : MathF.Max(may, 0);
        var over = Vector2.Dot(at.Step, ahead) - may;
        return over > give ? at with { Step = at.Step - ahead * (over - give) } : at;
    }

    /// <summary>An arm once its body's gone up to that wrist (the world's) and got to it: its shoulder, how it's turned. at: the spot itself.</summary>
    private (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArmTo(nint who, int side, RpArm arm, Vector3 wrist, float keep, bool upright, bool wall, bool goesOn = false) {
        if(LeanArm(who, side, arm) is not { } now) return null;
        if(!leanBodies.TryGetValue(who, out var body) || !LeanFree(who) || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return now;
        var back = Quaternion.Inverse(rootTurn);
        Vector3 Its(Vector3 world) => Vector3.Transform(world - rootAt, back) / rootScale;
        var scale = MathF.Max(rootScale.Y, .05f);
        var level = LeanLevelOf(who);
        var hips = rootAt + Vector3.Transform(body.Base.Pivot * rootScale, rootTurn);
        Span<LeanWall> walls = stackalloc LeanWall[2];
        walls.Clear();
        Vector3? other = null;
        if(leans.TryGetValue((who, 1 - side), out var on) && !on.Going && on.Wrist != Vector3.Zero) {
            other = LeanGoesDown(body.Base, on, Its(on.Wrist), level);
            wall |= on.Wall;
            walls[1 - side] = LeanWallOf(body.Base, hips, on.Stands, on.Way == Vector3.Zero ? SafeNormal(new Vector3(on.At.X - hips.X, 0, on.At.Z - hips.Z), Vector3.UnitZ) : on.Way, LeanKeeps(body.Base, other.Value, on.Keep, level, on.Pole, scale), true, back, scale);
        }
        walls[side] = LeanWallOf(body.Base, hips, wrist, SafeNormal(new Vector3(wrist.X - hips.X, 0, wrist.Z - hips.Z), Vector3.UnitZ), LeanKeeps(body.Base, Its(wrist), keep, level, upright, scale), true, back, scale);
        var (left, right) = side == 0 ? ((Vector3?)Its(wrist), other) : (other, Its(wrist));
        var put = LeanOverFeet(body.Legs[0], body.Legs[1]);
        var stands = LeanStandsFor(body, left, right, walls, put, level, wall, other == null && !goesOn);
        var bend = LeanNeeds(body.Base, left, right, stands, put, level, wall, out _, out _);
        var (shoulder, by) = LeanTo(body.Base, side, bend);
        shoulder = stands.Out(shoulder, body.Base.Pivot, body.Base.Unit);
        return (rootAt + Vector3.Transform(shoulder * rootScale, rootTurn), Quaternion.Normalize(rootTurn * stands.Turn * by * body.Base.Heading), now.Scale, now.Outward);
    }

    // ---- what pairs are told of where you've stepped to, a hand on something or not ("hss"): how far off your own spot (the world's), turned, how far down

    internal sealed record LeanStood(Vector2 Off, float Yaw, float Level);
    private volatile bool leanStayOff;                           // (yours: not now - switched off, a fight)

    private string StanceState() {
        if(SelfActor() is not { } me || !LeansOn(me.Address) && !LeanStays(me.Address) || !leanBodies.TryGetValue(me.Address, out var body) || !Root(me.Address, out var at, out var turn, out var scale)) return string.Empty;
        var goal = body.Goal;
        var off = Vector3.Transform(new Vector3(goal.Step.X, 0, goal.Step.Y), turn) * (MathF.Max(scale.Y, .05f) * body.Base.Unit);
        // ("hsp": where you are yourself, to the millimetre - the game has you a few centimetres off on their screens, more while you're only just
        // there - and which hand's round something that's no pole)
        var round = 0;
        for(var side = 0; side < 2; side++) if(leans.TryGetValue((me.Address, side), out var lean) && !lean.Going && lean.Bar != 0) round |= 1 << side;
        return FormattableString.Invariant($",\"hss\":[{off.X:0.##},{off.Z:0.##},{goal.Yaw:0},{leanLevel:0.##}],\"hsp\":[{at.X:0.###},{at.Y:0.###},{at.Z:0.###},{round}]");
    }
    internal static (Vector3 At, int Round)? ReadStood(System.Text.Json.JsonElement d) {
        if(!d.TryGetProperty("hsp", out var said) || said.ValueKind != System.Text.Json.JsonValueKind.Array || said.GetArrayLength() < 4) return null;
        var v = new float[4];
        for(var i = 0; i < 4; i++) if(!said[i].NumSingle(out v[i]) || !float.IsFinite(v[i]) || MathF.Abs(v[i]) > 100000) return null;
        return (new(v[0], v[1], v[2]), (int)v[3] & 3);
    }
    /// <summary>Where a pair who's stood at something is: as they say - never far from where they're seen.</summary>
    internal static Vector3 LeanTheirs(RemotePlayer pair, Vector3 seen) => pair.Stood is { } said && Vector3.Distance(said.At, seen) < 2.5f ? said.At : seen;
    internal static LeanStood? ReadStance(System.Text.Json.JsonElement d) {
        if(!d.TryGetProperty("hss", out var said) || said.ValueKind != System.Text.Json.JsonValueKind.Array || said.GetArrayLength() < 4) return null;
        var v = new float[4];
        for(var i = 0; i < 4; i++) if(!said[i].NumSingle(out v[i]) || !float.IsFinite(v[i])) return null;
        var off = new Vector2(v[0], v[1]);
        return off.Length() > 3 ? null : new(off, MathF.IEEERemainder(v[2], 360), Math.Clamp(v[3], 0, Crouching.CrouchTop));
    }

    // ---- how far there is to go: what stands between you and it

    private (object? Patch, Vector3 For, float Front, long At) leanFront;

    /// <summary>How far there is to go to a hand's place, staying so far off it (its own space).</summary>
    internal static float LeanGoes(in LeanBase from, Vector3 wrist, float keep) => MathF.Max(0, new Vector2(wrist.X - from.Pivot.X, wrist.Z - from.Pivot.Z).Length() - (keep > 0 ? keep : .30f));

    /// <summary>How far off that spot your hips stay (level, the world's metres), not to stand in what's there - by what's seen of it.</summary>
    private float LeanKeep(nint me, Vector3 at) {
        if(!leanBodies.TryGetValue(me, out var body) || !Root(me, out var rootAt, out var rootTurn, out var rootScale)) return .30f;
        var scale = MathF.Max(rootScale.Y, .05f);
        // (next to your other hand, on the same thing: that front, seen before you stood right at it)
        for(var side = 0; side < 2; side++) if(leans.TryGetValue((me, side), out var on) && !on.Going && on.Way != Vector3.Zero && Vector3.Distance(at, on.Stands) < .9f * scale && MathF.Abs(Vector3.Dot(at - on.Stands, on.Out)) < .05f && (on.Thick <= 0 || MathF.Abs(at.Y - on.Stands.Y) < .08f))
            return MathF.Max(.10f, on.Keep + Vector3.Dot(at - on.Stands, on.Way));
        var hips = rootAt + Vector3.Transform(body.Base.Hips * rootScale, rootTurn);
        var line = new Vector2(at.X - hips.X, at.Z - hips.Z);
        var far = line.Length();
        // (nothing seen of it: not right up to the spot itself)
        var keep = .30f * scale;
        if(overlay.SeenWide is { } wide && Environment.TickCount64 - wide.At < 400) {
            // (eight times a second at most, unless it's about another spot)
            var now = Environment.TickCount64;
            if(!ReferenceEquals(leanFront.Patch, wide.Patch) && now - leanFront.At > 120 || Vector3.DistanceSquared(leanFront.For, at) > .0025f) {
                var skin = LeanSkinOf(me);
                var places = leanPlaces;
                for(var y = 0; y < Aftertouch.Render.DepthProbe.Side; y++) for(var x = 0; x < Aftertouch.Render.DepthProbe.Side; x++) places[y * Aftertouch.Render.DepthProbe.Side + x] = wide.Patch[x, y];
                leanFront = (wide.Patch, at, LeanFrontOf(places, hips, rootAt.Y, at, CameraPosition(out var eye) ? eye : hips, scale, p => LeanMine(skin, p, .045f * scale)), now);
            }
            if(leanFront.Front < float.MaxValue) keep = MathF.Max(keep, far - leanFront.Front + LeanClear * scale);
        }
        return MathF.Min(keep, 3);
    }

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

    /// <summary>The wider look asked for: from you to the spot.</summary>
    private (Vector2 At, float Radius)? LeanWideWish(nint me, Vector3 at, float tall, Vector3 camera) {
        if(!Root(me, out var rootAt, out _, out var rootScale)) return null;
        var middle = new Vector3((rootAt.X + at.X) / 2, rootAt.Y + .65f * rootScale.Y, (rootAt.Z + at.Z) / 2);
        if(!GameGui.WorldToScreen(middle, out var on)) return null;
        return (SurfaceUv(on), Math.Clamp((new Vector2(rootAt.X - at.X, rootAt.Z - at.Z).Length() / 2 + .28f) * tall / MathF.Max(Vector3.Distance(camera, middle), .5f), .04f, .6f));
    }
}
