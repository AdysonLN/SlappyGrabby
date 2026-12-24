using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The body with a hand on something (SurfaceHands.cs). The game keeps you well off most things, so first it goes up to it: turned to it, foot
// before foot, as near as what stands there lets it. Then bent at the hips and up the back for what's still missing, the head up. And it stays
// there, hands on anything or not, till they walk off. Only how it's drawn: where someone is stays the game's. Put on with a drunk's sway (RpTipsyBody.cs), before the arms.
public sealed partial class Plugin {
    /// <summary>How far over: bent forward, turned to a side (degrees), the hips ahead, and down with the knees bent (of a body that size, metres).</summary>
    internal readonly record struct LeanBend(float Over, float Turn, float Ahead, float Down = 0);
    /// <summary>Where it stands, off the game's own place: so far along its own x and z (of a body that size, metres), turned so much (degrees).</summary>
    internal readonly record struct LeanStance(Vector2 Step, float Yaw) {
        internal float To(in LeanStance other) => Vector2.Distance(Step, other.Step) + MathF.Abs(Yaw - other.Yaw) / 200;
        internal static LeanStance Between(in LeanStance a, in LeanStance b, float t) => new(Vector2.Lerp(a.Step, b.Step, t), a.Yaw + (b.Yaw - a.Yaw) * t);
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
    private sealed class LeanBody {
        public LeanBase Base;
        public LeanBend Bend;
        public LeanStance Stands, Goal;                          // (the hips now; where it's going)
        public readonly LeanFoot[] Feet = { new(), new() };
        public readonly LegPose[] Legs = { LegPose.None, LegPose.None };   // (put by hand, as shown: LegHandle.cs)
        public readonly float[] Short = new float[2];
        public int Frame = -100, Last = -1;                      // (Last: the foot that went last)
        public readonly (Vector3 At, Vector3 Way, float Keep, bool On)?[] Stops = new (Vector3, Vector3, float, bool)?[2];   // (what they're not to walk into: up to so far off there, that way - the world's)
        public float ToGo;                                       // (metres, about: till it's there)
        public Vector3 RootAt;
        public float RootYaw;
        public bool Stays, Held;                                 // (stays there till it walks off; a hand on something a moment ago)
        public float Fast;                                       // (how fast the game moves them, m/s)
        public void Clear() {
            (Bend, Stands, Goal, Stays, Held, Fast, Last) = (default, default, default, false, false, 0, -1);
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
            At = LeanStance.Between(From, To, Done * Done * (3 - 2 * Done));
            Lift = MathF.Sin(MathF.PI * Done) * Math.Clamp(.025f + .10f * From.To(To), 0, .07f);
        }
    }
    private readonly Dictionary<nint, LeanBody> leanBodies = new();

    private const float LeanOver = 66, LeanTurns = 45, LeanAhead = .07f, LeanDown = .36f, LeanBack = .35f;   // (at most; Back: off what's there, stood too near)
    private const float LeanStepMost = 1.05f, LeanStride = .33f, LeanStepTime = .36f, LeanClear = .19f;   // (to it at most; one foot past the other; a step's seconds; the hips off what's there)
    private static readonly float[] LeanShares = { .56f, .18f, .11f, .15f }, LeanTwists = { .30f, .28f, .20f, .22f };   // (the hips, the waist, the chest, its top)

    private static Quaternion LeanPart(in LeanBend bend, int part) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, bend.Turn * LeanTwists[part] * MathF.PI / 180) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, bend.Over * LeanShares[part] * MathF.PI / 180);
    /// <summary>The hips along with it: ahead, and back a little as the rest goes over them, as they go down.</summary>
    private static Vector3 LeanHips(in LeanBend bend, float unit) => new Vector3(0, -bend.Down, bend.Ahead - .05f * MathF.Sin(bend.Over * MathF.PI / 180) - .35f * bend.Down) * unit;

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

    /// <summary>How far over they're to be at least, as the crouch key has it (level: 0 - 1): right down over what's flat - the chest just off it.</summary>
    internal static float LeanLeast(in LeanBase from, Vector3 wrist, bool flat, float level) {
        if(level <= 0) return 0;
        var most = 74f;
        if(flat) most = MathF.Min(80, MathF.Acos(Math.Clamp((wrist.Y + .13f * from.Unit - from.Hips.Y) / MathF.Max((from.Left.Y + from.Right.Y) / 2 - from.Hips.Y, .1f), .1f, 1)) * 180 / MathF.PI);
        return most * MathF.Min(level, 1);
    }

    /// <summary>Where to stand for it: turned to it, as near as an arm has it easy. room: how far there is to go before what's there (metres);
    /// least: bent over so far, it's done from further off.</summary>
    internal static LeanStance LeanStands(in LeanBase from, Vector3? left, Vector3? right, float room, float least = 0, bool flat = true) {
        if(left == null && right == null) return default;
        var wrist = left is { } p ? right is { } q ? (p + q) / 2 : p : right!.Value;
        var line = new Vector2(wrist.X - from.Pivot.X, wrist.Z - from.Pivot.Z) / from.Unit;
        var far = line.Length();
        if(far < .02f) return default;
        // (easy: the elbow still bent. Lower down it's closer, or the back does it all)
        float arm = (from.ArmLeft + from.ArmRight) / 2 / from.Unit * .84f, down = (from.Left.Y - wrist.Y) / from.Unit;
        var easy = MathF.Max(MathF.Sqrt(MathF.Max(0, arm * arm - down * down)), .25f) + .03f;
        if(least > 0) easy = MathF.Max(easy, MathF.Sin(least * MathF.PI / 180) * .42f + (flat ? .16f : .36f));
        var step = MathF.Min(MathF.Max(far - easy, least > 0 ? -LeanBack : 0), Math.Clamp(room / from.Unit, -LeanBack, LeanStepMost));
        if(step is > -.03f and < .06f) step = 0;
        var toward = MathF.Atan2(line.X, line.Y) * 180 / MathF.PI;
        // (going up to it, it's faced; just reached for, only what's well to a side is)
        var aside = step > .15f ? 12f : 38f;
        var yaw = MathF.Abs(toward) <= aside ? 0 : toward - MathF.Sign(toward) * (step > .15f ? 8 : 24);
        return new(line / far * step, yaw);
    }

    private static readonly (float, float, float, float)[] LeanTries = { (1, 0, 0, 0), (-1, 0, 0, 0), (0, 1, 0, 0), (0, -1, 0, 0), (0, 0, 1, 0), (0, 0, -1, 0), (-1, 1, 0, 0), (-1, -1, 0, 0), (-1, 0, 1, 0), (1, 0, -1, 0), (0, 0, 0, 1), (0, 0, 0, -1), (-1, 0, 0, 1), (1, 0, 0, -1) };

    /// <summary>As little of a bend as gets these wrists (its own space; null: that hand isn't on anything) in reach - and what each still lacks.</summary>
    internal static LeanBend LeanNeeds(in LeanBase from, Vector3? left, Vector3? right, LeanStance stands, LeanBend now, out float shortLeft, out float shortRight, float atLeast = 0) {
        var least = float.MaxValue;
        LeanBend best = default;
        (shortLeft, shortRight) = (0, 0);
        void Try(in LeanBase b, LeanBend bend, ref float l, ref float r) {
            float Lacks(in LeanBase b, int side, Vector3 wrist) => MathF.Max(0, Vector3.Distance(LeanTo(b, side, bend).At, wrist) - .93f * b.Arm(side));
            float a = left is { } x ? Lacks(b, 0, x) : 0, c = right is { } y ? Lacks(b, 1, y) : 0;
            var cost = bend.Over + .012f * bend.Over * bend.Over + .30f * MathF.Abs(bend.Turn) + 110 * bend.Ahead + 230 * bend.Down + (a + c) / b.Unit * 2500 + .06f * (MathF.Abs(bend.Over - now.Over) + MathF.Abs(bend.Turn - now.Turn));
            if(cost < least) (least, best, l, r) = (cost, bend, a, c);
        }
        if(left == null && right == null) return default;
        // (as if it stood where the game has it, and they were that much nearer)
        if(left is { } p) left = stands.Back(p, from.Pivot, from.Unit);
        if(right is { } q) right = stands.Back(q, from.Pivot, from.Unit);
        var most = MathF.Max(LeanOver, atLeast);
        for(var over = atLeast; over <= most; over += 11) for(var turn = -45f; turn <= 45; turn += 15) for(var ahead = 0f; ahead <= LeanAhead; ahead += .035f)
            Try(from, new(over, turn, ahead), ref shortLeft, ref shortRight);
        // (not got to like that: down to it, the knees bent)
        var deep = MathF.Max(shortLeft, shortRight) > .004f;
        if(deep) for(var down = .12f; down <= LeanDown; down += .12f) for(var over = atLeast; over <= most; over += 11) for(var turn = -30f; turn <= 30; turn += 15) for(var ahead = 0f; ahead <= LeanAhead; ahead += .07f)
            Try(from, new(over, turn, ahead, down), ref shortLeft, ref shortRight);
        // (finer, round there: no steps of it to be seen)
        for(var fine = 1f; fine > .04f; fine *= .5f) for(var again = 0; again < 2; again++) {
            var had = best;
            foreach(var (o, t, a, g) in LeanTries) if(g == 0 || deep) Try(from, new(Math.Clamp(had.Over + o * fine * 6, atLeast, most), Math.Clamp(had.Turn + t * fine * 11, -LeanTurns, LeanTurns), Math.Clamp(had.Ahead + a * fine * .035f, 0, LeanAhead), Math.Clamp(had.Down + g * fine * .07f, 0, LeanDown)), ref shortLeft, ref shortRight);
            if(best == had) break;
        }
        // (short by what's kept in hand: it gets there)
        shortLeft = MathF.Max(0, shortLeft - .05f * from.ArmLeft);
        shortRight = MathF.Max(0, shortRight - .05f * from.ArmRight);
        return best;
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
        b.Pivot = had is { On: true } ? had.Base.Pivot : b.Hips;
        if(had == null) leanBodies[who] = had = new LeanBody();
        (had.Base, had.Frame) = (b, renderFrame);
    }

    /// <summary>The body's free to be leant: no kiss, no DPS, no phone, not carried, on a mount, sat. (Down by its key: once a hand's on something that's how far it's bent over it.)</summary>
    private bool LeanFree(nint who) => !CrowdBusy(who, crouchSeen.ContainsKey(who)) && (CrouchLevelOf(who) <= .001f || !LeansOn(who)) && !crouchedEarly.Contains(who) && !Mounted(who) && !Seated(who);

    /// <summary>A hand of theirs is on something.</summary>
    private bool LeansOn(nint who) => leans.TryGetValue((who, 0), out var a) && !a.Going || leans.TryGetValue((who, 1), out var b) && !b.Going;

    /// <summary>Where to stand for those: where they are, if they're easily got to from there - or up to them.</summary>
    private static LeanStance LeanStandsFor(LeanBody body, Vector3? left, Vector3? right, float room, float least, bool flat) {
        var best = LeanStands(body.Base, left, right, room, least, flat);
        if(body.Goal == default || least > 0 || best.To(body.Goal) < .02f) return best;
        foreach(var at in new[] { left, right }) {
            if(at is not { } wrist) continue;
            var its = body.Goal.Back(wrist, body.Base.Pivot, body.Base.Unit) - body.Base.Pivot;
            if(new Vector2(its.X, its.Z).Length() < .2f * body.Base.Unit || MathF.Abs(MathF.Atan2(its.X, its.Z)) > 1) return best;
        }
        var there = LeanNeeds(body.Base, left, right, body.Goal, body.Bend, out var l, out var r);
        return MathF.Max(l, r) < .004f && there.Over < 10 && there.Down <= 0 && MathF.Abs(there.Turn) < 32 ? body.Goal : best;
    }

    // ---- the crouch key, a hand on something: how far bent over it

    private volatile float leanLevel;                            // (0 - 1)
    private float LeanLevelOf(nint who) => SelfActor() is { } me && me.Address == who ? LeansOn(who) || LeanStays(who) ? leanLevel : MathF.Min(crouchLevel, 1)
        : !LeansOn(who) && RemoteFor(who)?.Stance is { } said ? said.Level
        : MathF.Max(leans.TryGetValue((who, 0), out var a) ? a.Level : 0, leans.TryGetValue((who, 1), out var b) ? b.Level : 0);
    /// <summary>Stood somewhere they stepped to, till they walk off.</summary>
    private bool LeanStays(nint who) => leanBodies.TryGetValue(who, out var body) && body.Stays && (body.Goal != default || body.Legs[0].Any || body.Legs[1].Any);
    /// <summary>(The crouch key's wheel) True: it's bent you over what your hand's on - or down where you've stepped to, no hand on it.</summary>
    private bool LeanWheel(nint me, float notches) {
        if(!LeansOn(me) && !LeanStays(me)) return false;
        if(notches != 0) leanLevel = Math.Clamp(MathF.Round((leanLevel - notches * .08f) / .04f) * .04f, 0, 1);
        return true;
    }
    /// <summary>(A hand of yours just put on something) crouched: bent that far over it from here on.</summary>
    private void LeanFromCrouch() {
        if(crouchLevel <= .001f) return;
        leanLevel = MathF.Min(crouchLevel, 1);
        crouchLevel = 0;
    }
    /// <summary>(The bone update) the legs taken over from the crouch as low as it has them: up from there, or on down.</summary>
    private void LeanTakesLegs(nint who, Tipsy t) {
        if(!LeansOn(who) || CrouchLevelOf(who) > .001f || !crouchSeen.ContainsKey(who) || !LeanFree(who) || !leanBodies.TryGetValue(who, out var body)) return;
        if(kissStances.Remove(who, out var stance)) {
            body.Bend = body.Bend with { Down = MathF.Max(body.Bend.Down, MathF.Min(stance.To.Kneel ? .5f : stance.To.Drop, .5f) * SmoothStep(Math.Clamp(stance.W, 0, 1))) };
            t.Weight = 1;
        }
        crouchSeen.Remove(who);
    }

    /// <summary>(The bone update) where it's to be now: a step on, bent on.</summary>
    private void LeanStep(nint who) {
        if(!leanBodies.TryGetValue(who, out var body)) return;
        Vector3? left = null, right = null;
        var room = float.MaxValue;
        var least = float.MaxValue;
        var flat = true;
        var level = LeanLevelOf(who);
        var dt = Math.Clamp(lastDt, 0, .1f);
        var free = LeanFree(who);
        for(var side = 0; side < 2; side++) if(body.Stops[side] is { } stop) body.Stops[side] = stop with { On = false };
        if(Root(who, out var rootAt, out var rootTurn, out var rootScale)) {
            var fast = body.RootAt == Vector3.Zero || dt <= 0 ? 0 : new Vector2(rootAt.X - body.RootAt.X, rootAt.Z - body.RootAt.Z).Length() / dt;
            var ahead = Vector3.Transform(Vector3.UnitZ, rootTurn);
            var yaw = MathF.Atan2(ahead.X, ahead.Z) * 180 / MathF.PI;
            if(body.On) {
                // (somewhere else altogether: nothing of it there)
                if(Vector3.Distance(rootAt, body.RootAt) > 2.5f) { body.Clear(); }
                // (turned where they are: they stay on their spot, and go round with it - a hand on something, not even that)
                var by = MathF.IEEERemainder(yaw - body.RootYaw, 360);
                if(MathF.Abs(by) > .01f) {
                    var on = LeansOn(who);
                    foreach(var foot in body.Feet) (foot.At, foot.From, foot.To) = (foot.At.Kept(by, on), foot.From.Kept(by, on), foot.To.Kept(by, on));
                    body.Goal = body.Goal.Kept(by, on);
                }
            }
            body.RootYaw = yaw;
            body.RootAt = rootAt;
            body.Fast += (MathF.Min(fast, 10) - body.Fast) * (1 - MathF.Exp(-dt * 14));
            var back = Quaternion.Inverse(rootTurn);
            for(var side = 0; side < 2 && free; side++) {
                if(!leans.TryGetValue((who, side), out var lean) || lean.Wrist == Vector3.Zero) continue;
                // (let go of: it stays till the hand's off it)
                if(lean.Going && !(rpArms.TryGetValue((who, side), out var arm) && arm.Weight > .45f && arm.Type.StartsWith("lean", StringComparison.Ordinal))) continue;
                var wrist = Vector3.Transform(lean.Wrist - rootAt, back) / rootScale;
                if(side == 0) left = wrist; else right = wrist;
                // (which way it's in front of them: as it was when the hand went there, whichever way they walk round it since)
                var hips = rootAt + Vector3.Transform(body.Base.Pivot * rootScale, rootTurn);
                if(lean.Way == Vector3.Zero || Vector3.DistanceSquared(lean.WayFor, lean.At) > .0144f) (lean.Way, lean.WayFor) = (SafeNormal(new Vector3(lean.At.X - hips.X, 0, lean.At.Z - hips.Z), Vector3.Transform(Vector3.UnitZ, rootTurn)), lean.At);
                var keep = lean.Keep > 0 ? lean.Keep : .36f * MathF.Max(rootScale.Y, .05f);
                body.Stops[side] = (lean.At, lean.Way, keep, !lean.Going);
                room = MathF.Min(room, (Vector3.Dot(lean.At - hips, lean.Way) - keep) / MathF.Max(rootScale.Y, .05f));
                flat &= lean.Flat;
                least = MathF.Min(least, LeanLeast(body.Base, wrist, lean.Flat, level));
            }
        }
        var (one, two) = (body.Feet[0], body.Feet[1]);
        // where to stand: kept for a hand that's slid about a little
        if(least == float.MaxValue) least = 0;
        var held = LeansOn(who);
        var pair = RemoteFor(who);
        if(held) body.Stays = true;
        else if(pair != null && !Client.IsGPosing) body.Stays = pair.Stance != null || pair.Legs != null;
        if(!free || body.Fast > .5f || pair == null && leanStayOff) body.Stays = false;
        var wasGoal = body.Goal;
        if(held) {
            var stands = LeanStandsFor(body, left, right, room, least, flat);
            if(body.Goal.To(stands) > .09f || body.Goal == default || MathF.Max(body.Short[0], body.Short[1]) > .01f) body.Goal = stands;
        } else if(!body.Stays) {
            // (stood there till the hand's off it; walked off, or done with: back)
            if(left == null && right == null || body.Fast > .5f || !free) body.Goal = default;
        } else if(pair?.Stance is { } told && !Client.IsGPosing) {
            // (a pair's: where they say they are)
            var its = Vector3.Transform(new Vector3(told.Off.X, 0, told.Off.Y), Quaternion.Inverse(rootTurn)) / (MathF.Max(rootScale.Y, .05f) * body.Base.Unit);
            var there = new LeanStance(new(its.X, its.Z), told.Yaw);
            if(there.To(body.Goal) > .04f) body.Goal = there;
        } else if(body.Held) {
            // (just let go of: there, that's where they are now. On the way yet: no further than the step they're on)
            if(body.ToGo > .12f) body.Goal = one.Done < 1 ? one.To : two.Done < 1 ? two.To : body.Stands;
            if(body.Goal.Step.Length() < .10f && MathF.Abs(body.Goal.Yaw) < 25) body.Goal = default;
        }
        body.Held = held;
        // (the legs as they've been put, there; off to another spot, not any more)
        if(pair == null && wasGoal != default && body.Goal.To(wasGoal) > .25f) legPoses[0] = legPoses[1] = LegPose.None;
        for(var side = 0; side < 2; side++) body.Legs[side] = body.Legs[side].Toward(body.Stays && free ? LegWanted(who, side) : LegPose.None, 1 - MathF.Exp(-dt * 16));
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
                if(MathF.Max(a, b) > .02f) {
                    // (the one that's behind; both alike, the one on the side it turns or goes to - never the same twice while there's a way to go)
                    var which = MathF.Abs(a - b) > .02f ? a > b ? 0 : 1 : body.Last >= 0 && MathF.Max(a, b) > .1f ? 1 - body.Last : body.Goal.Yaw - one.At.Yaw + (body.Goal.Step.X - one.At.Step.X) * 60 >= 0 ? 0 : 1;
                    var (goes, stays) = which == 0 ? (one, two) : (two, one);
                    var way = body.Goal.Step - stays.At.Step;
                    var length = way.Length();
                    var turn = Math.Clamp(body.Goal.Yaw - stays.At.Yaw, -55, 55);
                    // (well round first, on the spot more or less, then off: or the legs go through each other)
                    var stride = LeanStride * Math.Clamp(1.5f - MathF.Abs(body.Goal.Yaw - stays.At.Yaw) / 90, .12f, 1);
                    goes.Go(new(length > stride ? stays.At.Step + way * (stride / length) : body.Goal.Step, stays.At.Yaw + turn));
                    body.Last = which;
                } else body.Last = -1;
            }
        }
        // (and never into it, walked on or not: no further than its front)
        for(var side = 0; side < 2; side++) {
            if(body.Stops[side] is not { } stop) continue;
            var hips = rootAt + Vector3.Transform(body.Base.Pivot * rootScale, rootTurn);
            var may = (Vector3.Dot(stop.At - hips, stop.Way) - stop.Keep) / MathF.Max(rootScale.Y, .05f);
            var ahead = Vector3.Transform(stop.Way, Quaternion.Inverse(rootTurn));
            one.At = LeanStop(one.At, new(ahead.X, ahead.Z), may / body.Base.Unit, stop.On);
            two.At = LeanStop(two.At, new(ahead.X, ahead.Z), may / body.Base.Unit, stop.On);
        }
        body.Stands = LeanStance.Between(one.At, two.At, .5f);
        if(!body.On && left == null && right == null && !held) (body.Stops[0], body.Stops[1]) = (null, null);
        body.ToGo = body.Stands.To(body.Goal);
        // then over to it: hardly on the way, all of it once it's there
        var goal = LeanNeeds(body.Base, left, right, body.Goal, body.Bend, out body.Short[0], out body.Short[1], least);
        // (no hand on it, the crouch key: down where they stand)
        if(!held && body.Stays && left == null && right == null && level > 0) goal = new(18 * level, 0, 0, .52f * level);
        var near = 1 - SmoothStep(Math.Clamp((body.ToGo - .04f) / .22f, 0, 1));
        goal = new(goal.Over * near, goal.Turn * near, goal.Ahead * near, goal.Down * near);
        var k = 1 - MathF.Exp(-dt * (left == null && right == null ? 5 : 6));
        body.Bend = new(body.Bend.Over + (goal.Over - body.Bend.Over) * k, body.Bend.Turn + (goal.Turn - body.Bend.Turn) * k, body.Bend.Ahead + (goal.Ahead - body.Bend.Ahead) * k, body.Bend.Down + (goal.Down - body.Bend.Down) * k);
        if(goal == default && body.Bend.Over < .05f && MathF.Abs(body.Bend.Turn) < .05f && body.Bend.Ahead < .001f && body.Bend.Down < .001f) body.Bend = default;
        // (all but there: there)
        if(body.Goal == default && one.Done >= 1 && two.Done >= 1 && one.At.To(default) < .021f && two.At.To(default) < .021f) {
            (one.At, two.At) = (one.At.To(default) < .002f ? default : LeanStance.Between(default, one.At, .85f), two.At.To(default) < .002f ? default : LeanStance.Between(default, two.At, .85f));
            body.Stands = LeanStance.Between(one.At, two.At, .5f);
        }
    }

    /// <summary>Stood no further ahead than that; still on it, and the game has them nearer yet: back from it (so far at most).</summary>
    internal static LeanStance LeanStop(in LeanStance at, Vector2 ahead, float may, bool on) {
        may = on ? MathF.Max(may, -LeanBack) : MathF.Max(may, 0);
        var over = Vector2.Dot(at.Step, ahead) - may;
        return over > .02f ? at with { Step = at.Step - ahead * (over - .02f) } : at;
    }

    /// <summary>An arm once its body's gone up to that wrist (the world's) and leant to it: its shoulder, how it's turned.</summary>
    private (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward)? LeanArmTo(nint who, int side, RpArm arm, Vector3 wrist, float keep, bool flat) {
        if(LeanArm(who, side, arm) is not { } now) return null;
        if(!leanBodies.TryGetValue(who, out var body) || !LeanFree(who) || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return now;
        var back = Quaternion.Inverse(rootTurn);
        Vector3 Its(Vector3 world) => Vector3.Transform(world - rootAt, back) / rootScale;
        Vector3? other = null;
        if(leans.TryGetValue((who, 1 - side), out var on) && !on.Going && on.Wrist != Vector3.Zero) other = Its(on.Wrist);
        var scale = MathF.Max(rootScale.Y, .05f);
        var room = MathF.Min(LeanGoes(body.Base, Its(wrist), keep / scale), other is { } o ? LeanGoes(body.Base, o, on!.Keep / scale) : float.MaxValue);
        var (left, right) = side == 0 ? ((Vector3?)Its(wrist), other) : (other, Its(wrist));
        var level = LeanLevelOf(who);
        var least = LeanLeast(body.Base, Its(wrist), flat, level);
        if(other is { } also) (least, flat) = (MathF.Min(least, LeanLeast(body.Base, also, on!.Flat, level)), flat && on.Flat);
        var stands = LeanStandsFor(body, left, right, room, least, flat);
        var bend = LeanNeeds(body.Base, left, right, stands, body.Bend, out _, out _, least);
        var (shoulder, by) = LeanTo(body.Base, side, bend);
        shoulder = stands.Out(shoulder, body.Base.Pivot, body.Base.Unit);
        return (rootAt + Vector3.Transform(shoulder * rootScale, rootTurn), Quaternion.Normalize(rootTurn * stands.Turn * by * body.Base.Heading), now.Scale, now.Outward);
    }

    // ---- what pairs are told of where you've stepped to, no hand on anything ("hss"): how far off your own spot (the world's), turned, how far down

    internal sealed record LeanStood(Vector2 Off, float Yaw, float Level);
    private volatile bool leanStayOff;                           // (yours: not now - switched off, a fight)

    private string StanceState() {
        if(SelfActor() is not { } me || LeansOn(me.Address) || !LeanStays(me.Address) || !leanBodies.TryGetValue(me.Address, out var body) || !Root(me.Address, out _, out var turn, out var scale)) return string.Empty;
        var goal = body.Goal;
        var off = Vector3.Transform(new Vector3(goal.Step.X, 0, goal.Step.Y), turn) * (MathF.Max(scale.Y, .05f) * body.Base.Unit);
        return FormattableString.Invariant($",\"hss\":[{off.X:0.##},{off.Z:0.##},{goal.Yaw:0},{leanLevel:0.##}]");
    }
    internal static LeanStood? ReadStance(System.Text.Json.JsonElement d) {
        if(!d.TryGetProperty("hss", out var said) || said.ValueKind != System.Text.Json.JsonValueKind.Array || said.GetArrayLength() < 4) return null;
        var v = new float[4];
        for(var i = 0; i < 4; i++) if(!said[i].NumSingle(out v[i]) || !float.IsFinite(v[i])) return null;
        var off = new Vector2(v[0], v[1]);
        return off.Length() > 3 ? null : new(off, MathF.IEEERemainder(v[2], 360), Math.Clamp(v[3], 0, 1));
    }

    // ---- how far there is to go: what stands between you and it

    private SurfaceSeen? surfaceWide;                            // (a wider look, from you to it)
    private (object? Patch, Vector3 For, float Front, long At) leanFront;

    /// <summary>How far there is to go to a hand's place, staying so far off it (its own space).</summary>
    private static float LeanGoes(in LeanBase from, Vector3 wrist, float keep) => MathF.Max(0, new Vector2(wrist.X - from.Pivot.X, wrist.Z - from.Pivot.Z).Length() - (keep > 0 ? keep : .36f));

    /// <summary>How far off that spot your hips stay (level, the world's metres), not to stand in what's there - by what's seen of it.</summary>
    private float LeanKeep(nint me, Vector3 at) {
        if(!leanBodies.TryGetValue(me, out var body) || !Root(me, out var rootAt, out var rootTurn, out var rootScale)) return .36f;
        var scale = MathF.Max(rootScale.Y, .05f);
        var hips = rootAt + Vector3.Transform(body.Base.Hips * rootScale, rootTurn);
        var line = new Vector2(at.X - hips.X, at.Z - hips.Z);
        var far = line.Length();
        // (nothing seen of it: not right up to the spot itself)
        var keep = .36f * scale;
        if(System.Threading.Volatile.Read(ref surfaceWide) is { } wide && Environment.TickCount64 - wide.At < 400) {
            // (eight times a second at most, unless it's about another spot)
            var now = Environment.TickCount64;
            if(!ReferenceEquals(leanFront.Patch, wide.Patch) && now - leanFront.At > 120 || Vector3.DistanceSquared(leanFront.For, at) > .0025f) {
                var bones = BonesOf(me);
                var places = new Vector3?[Aftertouch.Render.DepthProbe.Side * Aftertouch.Render.DepthProbe.Side];
                for(var y = 0; y < Aftertouch.Render.DepthProbe.Side; y++) for(var x = 0; x < Aftertouch.Render.DepthProbe.Side; x++) places[y * Aftertouch.Render.DepthProbe.Side + x] = wide.Patch[x, y];
                leanFront = (wide.Patch, at, LeanFrontOf(places, hips, rootAt.Y, at, CameraPosition(out var eye) ? eye : hips, scale, p => NearBones(bones, p, .11f * scale)), now);
            }
            if(leanFront.Front < float.MaxValue) keep = MathF.Max(keep, far - leanFront.Front + LeanClear * scale);
        }
        return MathF.Min(keep, 3);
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
