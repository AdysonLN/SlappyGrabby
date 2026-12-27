using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

// The body with a hand on something (LeanHand.cs). It stands: over its feet, upright, near enough for the arm to get there bent. The game keeps
// you well off most things, so first it goes up to it, foot before foot - decided once for a spot, and that's where it stays. What's low is got to by
// the knees, what's far across by the back, and no more of either than it takes. The crouch key's a crouch. The feet put back by hand (LegHandle.cs),
// it leans: from the ankles, on its hands. Turned, it goes round with you, as far as the hand on it lets it; past that the hand comes off.
// Only how it's drawn: where someone is stays the game's. Put on with a drunk's sway (RpTipsyBody.cs), before the arms.
internal sealed partial class StandingBody {
    private readonly Dictionary<(nint Who, int Side), (Vector3 Wrist, long At)> reached = ByAddress.Map<(nint Who, int Side), (Vector3 Wrist, long At)>(k => k.Who);   // (a hand pouring into what stands somewhere: where that wrist's to be. The body bends to it as to one that's on something)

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
        public float Look;                                       // (the head round from the chest, degrees: at a pool table)
        public float Rise, Rises, RiseTo;                        // (stood on something, so high over the floor, in the model's metres; how far up onto it, 0 to 1; how high that is)
        public readonly LeanFoot[] Feet = { new(), new() };
        public readonly PlacedLeg[] Legs = new PlacedLeg[2];    // (put by hand, as shown)
        public readonly float[] Short = new float[2];
        public int Frame = -100, Last = -1;                      // (Last: the foot that went last)
        public readonly (Vector3 At, Vector3 Way, float Keep, bool On, bool Pole)?[] Stops = new (Vector3, Vector3, float, bool, bool)?[2];   // (what they're not to walk into: up to so far off there, that way - the world's)
        public float ToGo;                                       // (metres, about: till it's there)
        public Vector3 RootAt;
        public float RootYaw;
        public bool Rooted;                                      // (a hand on somebody: no step away from them, if the arm gets there without)
        public bool Stays, Held;                                 // (stays there till it walks off; a hand on something a moment ago)
        public float Fast;                                       // (how fast the game moves them, m/s)
        public void Clear() {
            (Bend, Aims, Stands, Goal, Stays, Held, Fast, Last, Faces, Calm, Unwinds, Turns, Look, Rise, Rises) = (default, default, default, default, false, false, 0, -1, 0, false, false, 0, 0, 0, 0);
            Past[0] = Past[1] = 0;
            foreach(var foot in Feet) (foot.At, foot.From, foot.To, foot.Done, foot.Lift) = (default, default, default, 1, 0);
            (Stops[0], Stops[1]) = (null, null);
            Legs[0] = Legs[1] = default;
        }
        public bool On => Look != 0 || Rises > 0 || Bend != default || Stands != default || Feet[0].At != default || Feet[1].At != default || Legs[0].Any || Legs[1].Any;
    }
    /// <summary>A foot on its way from one place it stood to the next.</summary>
    internal sealed class LeanFoot {
        public LeanStance At, From, To;
        public float Done = 1, Lift;
        public (Vector3 Stood, Quaternion Turn, float Swing)? Handle;
        private float seconds;
        public void Go(in LeanStance to, float size) {
            (From, To, Done) = (At, to, 0);
            // Going past the other foot can take two strides. Leave time for the knee to swing
            // ahead of the ankle. Smoothstep peaks at 1.5 times the mean speed.
            seconds = MathF.Max(LeanStepTime, 1.5f * From.To(To) * size / 1.65f);
        }
        public void Step(float dt) {
            if(Done >= 1) { Lift = 0; return; }
            Done = MathF.Min(1, Done + dt / seconds);
            var at = BodyReach.Step(From.Place, To.Place, Done, out Lift);
            At = Done >= 1 ? To : LeanStance.Of(at);
        }
    }
    // ---- at a pool table, down at a fuse (the games': Games.cs)
    /// <summary>Where they're to stand for what they're at, and how bent. Null: that's theirs, or their hands'.</summary>
    internal Func<nint, LeanBody, Quaternion, Vector3, float, LeanShot?> Shot { get; set; } = static (_, _, _, _, _) => null;
    /// <summary>Whoever's at something of the sort: how they stand is read each frame.</summary>
    internal Action<List<nint>> Players { get; set; } = static _ => { };
    private readonly List<nint> playing = [];                    // (this frame)
    /// <summary>...at it: done with it, they go back to where the game has them.</summary>
    internal Func<nint, bool> Plays { get; set; } = static _ => false;
    /// <summary>...or squatting down to something: posed though they've not stepped.</summary>
    internal Func<nint, bool> Squats { get; set; } = static _ => false;
    private const float HopTakes = .46f;                         // (seconds up onto what they stand on)
    /// <summary>How they stand, for whoever poses them besides.</summary>
    internal LeanBody? BodyOf(nint who) => leanBodies.GetValueOrDefault(who);

    private readonly Dictionary<nint, LeanBody> leanBodies = new();   // (handed on by hand to a copy in GPose: MovedTo)

    /// <summary>The ankle above its usual height, on the toes or on the heel. Pitch is in degrees.</summary>
    internal static float FootRise(float pitch) => (pitch > 0 ? .13f : .05f) * MathF.Sin(MathF.Abs(pitch) * MathF.PI / 180);

    // The handle and the pair keep what was asked. Only the body eases towards it.
    internal readonly record struct PlacedLeg(Vector3 Foot, float Yaw, float Pitch, float Knee) {
        private const float Degree = MathF.PI / 180;
        public bool Any => this != default;
        public float Rises => FootRise(Pitch);

        public PlacedLeg Toward(PlacedLeg to, float dt, float size, bool dragged) {
            var k = 1 - MathF.Exp(-dt * (dragged ? 34 : 16));
            // A pair can send a whole drag in one go. In a squat the knee follows the toes round.
            var pace = 2 * dt / size;
            var bend = MathF.Abs(SwingWrap(to.Knee - Knee)) + Degree * MathF.Abs(to.Yaw - Yaw);
            var pitch = .13f * Degree * MathF.Abs(to.Pitch - Pitch);
            var distance = Vector3.Distance(Foot, to.Foot) + .45f * bend + pitch;
            if(distance * k > pace) k = pace / distance;
            // Coming off a straight leg, knee travel grows with the square root of the lift.
            var lift = Foot.Y + Rises;
            var by = MathF.Abs(to.Foot.Y - Foot.Y) + pitch;
            var change = pace * (2 * MathF.Sqrt(lift) + pace);
            if(by * k > change) k = change / by;
            var now = new PlacedLeg(Vector3.Lerp(Foot, to.Foot, k), float.Lerp(Yaw, to.Yaw, k), float.Lerp(Pitch, to.Pitch, k), SwingBetween(Knee, to.Knee, k));
            return Vector3.DistanceSquared(now.Foot, to.Foot) < 1e-7f && MathF.Abs(now.Yaw - to.Yaw) + MathF.Abs(now.Pitch - to.Pitch) < .05f && MathF.Abs(SwingWrap(now.Knee - to.Knee)) < .001f ? to : now;
        }

        // The foot turns with its own step. APE takes the knee swing in radians, outward on either leg.
        public FootTarget Target(Vector3 at, Quaternion ankle, Quaternion step, float unit, float weight = 1) {
            var turn = Quaternion.CreateFromYawPitchRoll(Yaw * Degree, Pitch * Degree, 0);
            at += Vector3.Transform(Foot + Vector3.UnitY * Rises, step) * (unit * weight);
            return new(at, Quaternion.Normalize(step * Quaternion.Slerp(Quaternion.Identity, turn, weight) * ankle), Swing: Knee * weight);
        }
    }

    /// <summary>The hips over the feet as they've been put: a foot in the air has nothing on it.</summary>
    private static Vector2 LeanOverFeet(PlacedLeg left, PlacedLeg right) {
        static float On(PlacedLeg leg) => 1 - SmoothStep(Math.Clamp(leg.Foot.Y / .12f, 0, 1));
        float a = On(left), b = On(right);
        return a + b < .05f ? default : (new Vector2(left.Foot.X, left.Foot.Z) * a + new Vector2(right.Foot.X, right.Foot.Z) * b) / (a + b);
    }

    /// <summary>(The bone update, first) yours as the game has it, while you're looking for something to take hold of.</summary>
    private void LeanBodiesRead() {
        if(around.Looks() && around.Me() is not 0 and var me) LeanRead(me);
        foreach(var key in leans.Keys) LeanRead(key.Who);
        playing.Clear();
        Players(playing);
        foreach(var who in playing) LeanRead(who);
        foreach(var remote in remotes.Values) if((remote.Standing.Stance != null || remote.Standing.Legs != null) && remote.Owner != 0) LeanRead(remote.Owner);
        // (read again, one that's there stays where it is in there; and what's gone through may be taken out of on the way)
        foreach(var (who, body) in leanBodies) if(body.On || body.Stays) LeanRead(who);
        foreach(var (who, body) in leanBodies) if(renderFrame - body.Frame > 30) leanBodies.Remove(who);
    }

    private static readonly string[] ShoulderBone = ["j_ude_a_l", "j_ude_a_r"], ElbowBone = ["j_ude_b_l", "j_ude_b_r"], WristBone = ["j_te_l", "j_te_r"];
    private unsafe void LeanRead(nint who) {
        if(!Presence.Has(who) || leanBodies.TryGetValue(who, out var had) && had.Frame == renderFrame) return;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(who);
        var count = pose->Skeleton->Bones.Length;
        if(count is <= 0 or > 4096 || count > pose->ModelPose.Length || count > pose->LocalPose.Length ||
           count > pose->Skeleton->ParentIndices.Length || count > pose->Skeleton->ReferencePose.Length) return;
        var unit = KissUnit(body, pose, count);
        if(!(unit > 0) || body.Rig!.StanceRig is not { MissingBone: null } rig) return;

        // The preview may come after the bone update. Keep the animation, never a borrowed pose.
        var model = had?.Base.Model;
        if(model == null || model.Length != count) model = new MotionTransform[count];
        for(var i = 0; i < count; i++) model[i] = StanceReach.Transform(StartOf(body, i, pose->ModelPose[i]));
        var frame = new ReachFrame(rig, model, MotionTransform.Identity, unit);
        if(!frame.ValidFor(ReachPoint.LeftHand) || !frame.ValidFor(ReachPoint.RightHand)) return;
        bool At(string name, out Vector3 at) {
            var index = BoneIndex(body, pose, name);
            at = index < 0 ? default : model[index].Position;
            return index >= 0 && float.IsFinite(at.LengthSquared());
        }
        var b = new LeanBase { Unit = unit, Model = model, Rig = rig,
            LeftFoot = BoneIndex(body, pose, AnkleBone[0]), RightFoot = BoneIndex(body, pose, AnkleBone[1]) };
        if(LeanLevelOf(who) > Crouching.Squat) b.Floor = -around.HeelsLift(who);
        if(!At("n_hara", out b.Hips) || !At("j_sebo_a", out b.Waist) || !At("j_sebo_b", out b.Chest) || !At("j_sebo_c", out b.Top)) return;
        var chest = BoneIndex(body, pose, "j_sebo_c");
        b.Heading = Quaternion.Normalize(model[chest].Rotation * Quaternion.Inverse(RestTurn(pose, chest)));
        for(var side = 0; side < 2; side++) {
            if(!At(ShoulderBone[side], out var shoulder) || !At(ElbowBone[side], out var elbow) || !At(WristBone[side], out var wrist)) return;
            var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            if(side == 0) (b.Left, b.ArmLeft) = (shoulder, arm); else (b.Right, b.ArmRight) = (shoulder, arm);
        }
        if(had == null) leanBodies[who] = had = new LeanBody();
        had.Feet[0].Handle = had.Feet[1].Handle = null;
        LeanCalm(had, ref b);
        void Calm(string bone, Vector3 at) {
            ref var joint = ref model[BoneIndex(body, pose, bone)];
            joint = joint with { Position = at };
        }
        Calm("n_hara", b.Hips);
        Calm("j_sebo_a", b.Waist);
        Calm("j_sebo_b", b.Chest);
        Calm("j_sebo_c", b.Top);
        Calm(ShoulderBone[0], b.Left);
        Calm(ShoulderBone[1], b.Right);
        had.Rooted = around.Me() == who && around.Holds();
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
    internal bool Free(nint who) => !around.Busy(who, crouching.SeenDown(who), true) && (crouching.Level(who) <= .001f || !On(who)) && !crouching.PosedEarly(who) && !Mounted(who) && !Seated(who);

    /// <summary>A hand of theirs is on something.</summary>
    internal bool On(nint who) => leans.ArmsOf(who) != 0;

    // ---- the crouch key, a hand on something: a crouch, there

    private volatile float level;                                // (yours: as the crouch key's own)
    internal float Level => level;
    private float LeanLevelOf(nint who) => around.Me() is not 0 and var me && me == who ? On(who) || Stays(who) ? level : LeanNoBow(crouching.Yours)
        : !On(who) && around.Pairs.For(who)?.Standing.Stance is { } said ? said.Level
        : MathF.Max(leans.At(who, 0)?.Level ?? 0, leans.At(who, 1)?.Level ?? 0);
    /// <summary>Stood somewhere they stepped to, till they walk off.</summary>
    internal bool Stays(nint who) => leanBodies.TryGetValue(who, out var body) && body.Stays && (body.Goal != default || body.Legs[0].Any || body.Legs[1].Any || who == around.Me() && level > .001f);
    /// <summary>(The crouch key's wheel) True: it's had you down there, a hand on something - or where you've stepped to, none.</summary>
    internal bool Wheel(nint me, float notches) {
        if(!On(me) && !Stays(me)) return false;
        if(notches != 0) level = LeanNoBow(Crouching.Wheel(level, -notches * Crouching.Step));
        return true;
    }
    /// <summary>(A hand of yours just put on something) crouched: it stays so, by this from here on.</summary>
    internal void FromCrouch() {
        if(crouching.Yours <= .001f) return;
        level = LeanNoBow(crouching.Yours);
        crouching.Stand();
    }
    /// <summary>(The bone update) the legs taken over from the crouch as low as it has them: up from there, or on down.</summary>
    private void LeanTakesLegs(nint who, Swaying t) {
        if(!On(who) || crouching.Level(who) > .001f || !crouching.SeenDown(who) || !Free(who) || !leanBodies.TryGetValue(who, out var body)) return;
        if(around.TakeStance(who) is { Shown: true } stance) {
            // APE may have sat the squat back, or already put some weight on the knees.
            var shift = (stance.HaraShown - body.Base.Hips) / body.Base.Unit;
            body.Bend = body.Bend with { Down = -shift.Y, Shift = new(shift.X, shift.Z), Kneel = stance.Transfer };
            body.Aims = body.Bend;
            t.Pins = stance.Pins;
            t.Low = 0;
            t.Weight = 1;
        }
        crouching.Forget(who);
    }

    private static LeanPins Pins(LeanBody body) {
        var b = body.Base;
        FootTarget At(int side) {
            var leg = body.Legs[side];
            var ankle = b.Model[side == 0 ? b.LeftFoot : b.RightFoot];
            return leg.Target(ankle.Position, ankle.Rotation, Quaternion.Identity, b.Unit);
        }
        return new(At(0), At(1), LeanOverFeet(body.Legs[0], body.Legs[1]), body.Legs[0].Any || body.Legs[1].Any);
    }

    /// <summary>One frame of a body that leans: what it's worked out from.</summary>
    private ref struct OneStep {
        public nint Who;
        public LeanBody Body;
        public RemotePlayer? Pair;
        public float Dt, Level;
        public bool Free, Mine, Held;                            // (nothing else has them; yours; a hand on something)
        public Vector3 RootAt, Hips;
        public Quaternion ToModel;
        public float Scale;
        public Vector3? Left, Right;                             // (the wrists' places, the body's own)
        public Span<LeanWall> Walls;
        public bool Wall, Fresh;                                 // (a hand on one; a spot that's new)
        public LeanPins Pins;
        public LeanTrial? Trial;
        public LeanShot? Shot;                                   // (down on a shot at a pool table: that says all of it)
        /// <summary>Off, or somebody else's: the game's own feet again.</summary>
        public readonly bool Gone => Body.Fast > .5f || !Free;
        public readonly Vector3? Wrist(int side) => side == 0 ? Left : Right;
    }

    /// <summary>(The bone update) where it's to be now: a step on, bent on.</summary>
    private void LeanStep(nint who) {
        if(!leanBodies.TryGetValue(who, out var body)) return;
        Span<LeanWall> walls = stackalloc LeanWall[2];
        walls.Clear();
        var s = new OneStep { Who = who, Body = body, Pair = around.Pairs.For(who), Level = LeanLevelOf(who), Dt = Math.Clamp(lastDt, 0, .1f), Free = Free(who), Mine = around.Me() == who, Held = On(who), ToModel = Quaternion.Identity, Scale = 1, Walls = walls };
        for(var side = 0; side < 2; side++) if(body.Stops[side] is { } stop) body.Stops[side] = stop with { On = false };
        if(Root(who, out s.RootAt, out var rootTurn, out var rootScale)) {
            LeanGoesWith(body, s.RootAt, rootTurn, s.Dt, s.Held);
            (s.ToModel, s.Scale) = (Quaternion.Inverse(rootTurn), MathF.Max(rootScale.Y, .05f));
            s.Hips = s.RootAt + Vector3.Transform(body.Base.Pivot * rootScale, rootTurn);
            if(s.Free) LeanHands(ref s, rootTurn, rootScale);
        }
        for(var side = 0; side < 2; side++) if(body.Stops[side] is { } stop) walls[side] = LeanWallOf(body.Base, s.Hips, stop.At, stop.Way, stop.Keep, stop.On, stop.Pole, s.ToModel, s.Scale);
        if(s.Held) body.Stays = true;
        else if(s.Pair != null && !Client.IsGPosing) body.Stays = s.Pair.Standing.Stance != null || s.Pair.Standing.Legs != null;
        if(s.Gone || s.Pair == null && stayOff) body.Stays = false;
        // (down on a shot at a pool table: that says where, and how bent. PoolBody.cs)
        s.Shot = s.Gone ? null : Shot(who, body, rootTurn, s.RootAt, s.Scale);
        if(s.Shot != null) { body.Stays = true; walls.Clear(); }
        else if(!s.Held && Plays(who)) body.Stays = false;       // (done with it: back to where the game has them)
        var wasGoal = body.Goal;
        LeanGoalFor(ref s);
        // (and that's never past what the feet are let go to: they'd try again and again)
        body.Goal = LeanClears(body.Goal, walls);
        if(s.Held) body.Unwinds = false;
        body.Held = s.Held;
        // (the legs as they've been put, there; off to another spot, not any more)
        if(s.Pair == null && wasGoal != default && Vector2.Distance(body.Goal.Step, wasGoal.Step) > .25f) around.LegsBack();
        for(var side = 0; side < 2; side++) {
            var to = s.Shot is { } on ? Put(side == 0 ? on.Left : on.Right) : body.Stays && s.Free && around.Leg(who, side) is { Any: true } leg ? Put(leg) : default;
            if(body.Legs[side] == to) continue;
            body.Legs[side] = body.Legs[side].Toward(to, s.Dt, s.Scale * body.Base.Unit, s.Mine && around.LegDragged());
            s.Trial = null;
        }
        if(s.Trial == null) s.Pins = Pins(body);
        static PlacedLeg Put(LegPose leg) => new(leg.Foot, leg.Yaw, leg.Pitch, leg.Knee);
        LeanFeetOn(s);
        LeanFeetStop(s);
        LeanHipsOn(s);
        if(!body.On && s.Left == null && s.Right == null && !s.Held) (body.Stops[0], body.Stops[1]) = (null, null);
        body.ToGo = Vector2.Distance(body.Stands.Step, body.Goal.Step) + MathF.Abs(MathF.IEEERemainder(body.Stands.Yaw - body.Goal.Yaw, 360)) / 400;
        LeanBendOn(s);
        if(s.Mine) LeanSlides(who, body, s.Level, s.Dt);
        // (all but there: there)
        var (one, two) = (body.Feet[0], body.Feet[1]);
        if(body.Goal == default && one.Done >= 1 && two.Done >= 1 && one.At.To(default) < .021f && two.At.To(default) < .021f) {
            (one.At, two.At) = (one.At.To(default) < .002f ? default : LeanStance.Between(default, one.At, .85f), two.At.To(default) < .002f ? default : LeanStance.Between(default, two.At, .85f));
            if(one.At == default && two.At == default && MathF.Abs(body.Stands.Yaw) < .05f && body.Stands.Step.Length() < .0005f) (body.Stands, body.Turns) = (default, 0);
        }
    }

    /// <summary>Where the game has them by now, and how they're turned: moved off, turned on the spot.</summary>
    private static void LeanGoesWith(LeanBody body, Vector3 rootAt, Quaternion rootTurn, float dt, bool held) {
        var fast = body.RootAt == Vector3.Zero || dt <= 0 ? 0 : new Vector2(rootAt.X - body.RootAt.X, rootAt.Z - body.RootAt.Z).Length() / dt;
        var ahead = Vector3.Transform(Vector3.UnitZ, rootTurn);
        var yaw = MathF.Atan2(ahead.X, ahead.Z) * 180 / MathF.PI;
        if(body.On) {
            // (somewhere else altogether: nothing of it there)
            if(body.RootAt != Vector3.Zero && Vector3.Distance(rootAt, body.RootAt) > 2.5f) { body.Clear(); }
            // (turned where they are: they go round with it on their spot - and the feet, on the floor, after them)
            var by = MathF.IEEERemainder(yaw - body.RootYaw, 360);
            if(MathF.Abs(by) > .01f) {
                var pivot = body.Base.Pivot / body.Base.Unit;
                foreach(var foot in body.Feet) (foot.At, foot.From, foot.To) = (foot.At.Kept(by, true, pivot), foot.From.Kept(by, true, pivot), foot.To.Kept(by, true, pivot));
                body.Goal = body.Goal.Kept(by, false, pivot);
                body.Stands = body.Stands.Kept(by, true, pivot);
                body.TurnedAt = Environment.TickCount64;
                body.Unwinds |= !held;
            }
        }
        body.RootYaw = yaw;
        body.RootAt = rootAt;
        body.Fast += (MathF.Min(fast, 10) - body.Fast) * (1 - MathF.Exp(-dt * 14));
    }

    /// <summary>Where their hands are on something, or are to get to; and what they're not to walk into for it.</summary>
    private void LeanHands(ref OneStep s, Quaternion rootTurn, Vector3 rootScale) {
        var body = s.Body;
        for(var side = 0; side < 2; side++) {
            if(leans.At(s.Who, side) is not { } lean || lean.Wrist == Vector3.Zero) continue;
            // (let go of: it stays till the hand's off it)
            if(lean.Going && !around.Lies(s.Who, side)) continue;
            var wrist = Vector3.Transform(lean.Wrist - s.RootAt, s.ToModel) / rootScale;
            wrist = LeanGoesDown(body.Base, wrist, s.Level, lean.Pole || lean.Wall);
            if(side == 0) s.Left = wrist; else s.Right = wrist;
            // (which way it's in front of them: as it was when the hand went there, whichever way they walk round it since)
            if(lean.NeedsWay) lean.Face(SafeNormal(new Vector3(lean.Stands.X - s.Hips.X, 0, lean.Stands.Z - s.Hips.Z), Vector3.Transform(Vector3.UnitZ, rootTurn)));
            body.Stops[side] = (lean.Stands, lean.Way, LeanKeeps(lean.Keep, s.Level, lean.Pole, s.Scale), !lean.Going, lean.Pole);
            s.Fresh |= lean.MarkStood();
            s.Wall |= lean.Wall;
        }
        // (a hand pouring into what stands there: down and over to that too)
        for(var side = 0; side < 2; side++)
            if(s.Wrist(side) == null && reached.TryGetValue((s.Who, side), out var reaches) && Environment.TickCount64 - reaches.At < 400) {
                var wrist = Vector3.Transform(reaches.Wrist - s.RootAt, s.ToModel) / rootScale;
                if(side == 0) s.Left = wrist; else s.Right = wrist;
            }
    }

    /// <summary>Where they're going to stand, and how they mean to face.</summary>
    private void LeanGoalFor(ref OneStep s) {
        var body = s.Body;
        var (one, two) = (body.Feet[0], body.Feet[1]);
        if(s.Shot is { } shot) {
            if(shot.Stands.To(body.Goal) > .03f && one.Done >= 1 && two.Done >= 1 || body.Goal == default) body.Goal = shot.Stands;
            (body.Faces, body.Unwinds) = (body.Goal.Yaw, false);
        } else if(s.Held && s.Pair?.Standing.Stance is { } with && !Client.IsGPosing && LeanTold(with, s.ToModel, s.Scale * body.Base.Unit, LeanTheirs(s.Pair, s.RootAt) - s.RootAt) is var its) {
            // (a pair's: where they say they are, a hand on something too)
            if(its.To(body.Goal) > .02f) body.Goal = its;
            body.Faces = its.Yaw;
            s.Walls.Clear();
        } else if(s.Held) LeanGoalHeld(ref s);
        else if(!body.Stays) {
            // (stood there till the hand's off it; walked off, or done with: back)
            if(s.Left == null && s.Right == null || s.Gone) (body.Goal, body.Faces) = (default, 0);
        } else if(s.Pair?.Standing.Stance is { } told && !Client.IsGPosing) {
            // (a pair's: where they say they are)
            var there = LeanTold(told, s.ToModel, s.Scale * body.Base.Unit, LeanTheirs(s.Pair, s.RootAt) - s.RootAt);
            if(there.To(body.Goal) > .04f) body.Goal = there;
        } else if(body.Held) {
            // (just let go of: there, that's where they are now. On the way yet: no further than the step they're on)
            if(body.ToGo > .12f) body.Goal = one.Done < 1 ? one.To : two.Done < 1 ? two.To : body.Stands;
            if(body.Goal.Step.Length() < .10f && MathF.Abs(body.Goal.Yaw) < 25) body.Goal = default;
            body.Faces = body.Goal.Yaw;
        } else if(!body.Unwinds) body.Faces = body.Goal.Yaw;     // (somewhere they've gone up to, nothing in hand: RpAtTheBar.cs)
        else {
            // (nothing in hand, and turned: they face as the game has them again)
            body.Faces *= MathF.Exp(-s.Dt * 6);
            body.Unwinds = MathF.Abs(body.Faces) >= 1;
            body.Goal = body.Goal with { Yaw = MathF.Abs(body.Faces) < 1 ? 0 : body.Faces };
        }
    }

    // The preview and the hand that's taken hold ask about the same stance, turn limits included.
    private static LeanTrial LeanAim(in OneStep s, bool choose, out float faces, out Vector2 past) {
        var body = s.Body;
        var goal = body.Goal;
        faces = body.Faces;
        LeanTrial? trial = null;
        if(choose) {
            var found = LeanStandsFor(body.Base, goal, faces, body.Rooted, s.Left, s.Right, s.Walls, s.Pins, s.Level, s.Wall, s.Fresh && (s.Left == null || s.Right == null));
            if(found.Stands.To(goal) > .02f) {
                if(s.Fresh || goal == default && faces == 0) faces = found.Stands.Yaw;
                goal = found.Stands;
            }
            trial = found;
        }
        var facing = goal with { Yaw = faces };
        past = new(s.Walls[0].On && s.Left is { } l ? LeanPast(body.Base, 0, l, facing) : 0,
            s.Walls[1].On && s.Right is { } r ? LeanPast(body.Base, 1, r, facing) : 0);
        var turned = MathF.Abs(past.X) >= MathF.Abs(past.Y) ? past.X : past.Y;
        goal = LeanClears(goal with { Yaw = MathF.IEEERemainder(faces + turned, 360) }, s.Walls);
        return trial is { } kept && kept.Stands == goal ? kept : LeanFor(body.Base, goal, s.Left, s.Right, s.Walls, s.Pins, s.Level, s.Wall);
    }

    private void LeanGoalHeld(ref OneStep s) {
        var body = s.Body;
        // (decided once for a spot, and then only if that can't be got to any more - not while a foot's in the air)
        var choose = body.Feet[0].Done >= 1 && body.Feet[1].Done >= 1 || body.Goal == default;
        s.Pins = Pins(body);
        var trial = LeanAim(s, choose, out body.Faces, out var past);
        s.Trial = trial;
        body.Goal = trial.Stands;
        for(var side = 0; side < 2; side++) {
            body.Past[side] = MathF.Abs(past[side]) > 38 ? body.Past[side] + s.Dt : 0;
            if(s.Mine && body.Past[side] > .10f && leans.At(s.Who, side) is { } lean) { body.Unwinds = true; lean.LetGo(); }
        }
    }

    /// <summary>The feet, one after the other, to there.</summary>
    private static void LeanFeetOn(in OneStep s) {
        var body = s.Body;
        var (one, two) = (body.Feet[0], body.Feet[1]);
        if(s.Gone) {
            // (walking off, or somebody else's: the game's own feet again - at a walk that goes with theirs)
            var by = (s.Free ? MathF.Max(.9f, .45f * body.Fast) : 2.2f) * s.Dt;
            var turned = MathF.Exp(-s.Dt * 8);
            foreach(var foot in body.Feet) { foot.Done = 1; foot.Lift = 0; foot.At = foot.At.Less(by, turned); }
            return;
        }
        one.Step(s.Dt);
        two.Step(s.Dt);
        // The wall gives room for another step before the knees are up. APE needs
        // the same two footholds until the feet have the weight back.
        if(one.Done < 1 || two.Done < 1 || body.Bend.Kneel > 0) return;
        float a = one.At.To(body.Goal), b = two.At.To(body.Goal);
        float off = MathF.Max(Vector2.Distance(one.At.Step, body.Goal.Step), Vector2.Distance(two.At.Step, body.Goal.Step)), round = MathF.Max(MathF.Abs(MathF.IEEERemainder(one.At.Yaw - body.Goal.Yaw, 360)), MathF.Abs(MathF.IEEERemainder(two.At.Yaw - body.Goal.Yaw, 360)));
        // (still turning: after it once it's well round. A step's worth it, or it isn't taken)
        var waits = Environment.TickCount64 - body.TurnedAt < 220;
        if(!(off > .05f || round > (waits ? 28 : 7) || body.Last >= 0 && MathF.Max(a, b) > BodyReach.LastStep)) { body.Last = -1; return; }
        var (which, to) = BodyReach.NextStep(one.At.Place, two.At.Place, body.Goal.Place, LeanStride, body.Last < 0 ? null : (MotionSide)body.Last);
        body.Last = (int)which;
        body.Feet[body.Last].Go(LeanStance.Of(to), s.Scale * body.Base.Unit);
    }

    /// <summary>...and never into it, walked on or not: no further than its front.</summary>
    private static void LeanFeetStop(in OneStep s) {
        var body = s.Body;
        for(var side = 0; side < 2; side++) {
            if(body.Stops[side] is not { } stop) continue;
            // (a step's pace, not in one go: what's stopped is on its way back already)
            var most = MathF.Max(1.3f, 1.6f * body.Fast) * s.Dt / (s.Scale * body.Base.Unit);
            foreach(var foot in body.Feet) {
                var to = LeanStop(foot.At, s.Walls[side].Ahead, s.Walls[side].May, stop.On);
                var over = Vector2.Distance(to.Step, foot.At.Step);
                if(over > 0) foot.At = foot.At with { Step = Vector2.Lerp(foot.At.Step, to.Step, MathF.Min(1, most / over)) };
            }
        }
    }

    /// <summary>The hips over the feet, but round with where they mean to face - no further than legs go.</summary>
    private static void LeanHipsOn(in OneStep s) {
        var (body, dt) = (s.Body, s.Dt);
        var between = LeanStance.Of(BodyReach.HipsBetween(body.Feet[0].At.Place, body.Feet[1].At.Place, body.Goal.Yaw * MathF.PI / 180, s.Gone ? 0 : MathF.PI / 4));
        // (going on as one step follows the other, not stopping dead between them)
        var step = Vector2.Lerp(body.Stands.Step, between.Step, 1 - MathF.Exp(-dt * (s.Gone ? 24 : 13)));
        if(Vector2.DistanceSquared(step, between.Step) < 1e-8f) step = between.Step;
        // (never further into what's there than the feet)
        for(var side = 0; side < 2; side++) if(body.Stops[side] != null && s.Walls[side].Ahead is var into && into != default && Vector2.Dot(step - between.Step, into) is > 0 and var past) step -= into * past;
        if(s.Gone) {
            (body.Stands, body.Turns) = (new(step, MathF.IEEERemainder(between.Yaw + MathF.IEEERemainder(body.Stands.Yaw - between.Yaw, 360) * MathF.Exp(-dt * 24), 360)), 0);
            return;
        }
        // (round on a spring: at once at full speed, the head jerked with it)
        var gap = MathF.IEEERemainder(body.Stands.Yaw - between.Yaw, 360);
        Vector3 off = new(gap, 0, 0), turns = new(body.Turns, 0, 0);
        MotionMath.Spring(ref off, ref turns, default, 7.5f, dt);
        (body.Stands, body.Turns) = (new(step, MathF.IEEERemainder(between.Yaw + off.X, 360)), turns.X);
        if(MathF.Abs(gap) < .02f && MathF.Abs(body.Turns) < .2f) (body.Stands, body.Turns) = (new(step, MathF.IEEERemainder(between.Yaw, 360)), 0);
    }

    /// <summary>Then over to it: hardly on the way, all of it once it's there. No hand on it, the crouch key: down where they stand.</summary>
    private static void LeanBendOn(in OneStep s) {
        var (body, dt) = (s.Body, s.Dt);
        var down = s.Held || body.Stays ? s.Level : 0;
        var trial = s.Shot is { } shot ? new LeanTrial(body.Goal, shot.Bend with { Shift = shot.Bend.Shift + LeanOverFeet(body.Legs[0], body.Legs[1]) }, default) : s.Trial ?? (s.Left != null || s.Right != null || down > 0 || s.Pins.Shift != default
            ? LeanFor(body.Base, body.Goal, s.Left, s.Right, s.Walls, s.Pins, down, s.Wall) : default);
        (body.Short[0], body.Short[1]) = (trial.Short.X, trial.Short.Y);
        var near = 1 - SmoothStep(Math.Clamp((body.ToGo - .04f) / .22f, 0, 1));
        LeanRises(s, near);
        var goal = default(LeanBend).Toward(trial.Bend, near) with { Down = trial.Bend.Down * (.45f + .55f * near) };
        // Get down to the squat before putting weight on the knees. On the way up wait for
        // the feet to take it back. APE eases both halves of the transfer from the same pins.
        // (the deep one, whatever height they're to have on the knees: on the way over they're let down less, and
        // from higher or lower than that the kneel would start somewhere else than they are)
        var transfer = body.Bend.Kneel;
        var to = goal.Kneel > 0 && (transfer > 0 || body.Bend.Down >= Crouching.SquatDrop - .02f) ? goal.Kneel : 0;
        // As on the wheel, allow .85 seconds after the squat for the knees and toes to roll over. On the way up the
        // feet have farther to come back under the hips, till the soles are down.
        var pace = dt / ((to < transfer && transfer > .5f ? 1.35f : .85f) * MathF.Max(1, s.Scale * body.Base.Unit));
        transfer = Math.Clamp(to, transfer - pace, transfer + pace);
        if(transfer < goal.Kneel) goal = goal with { Down = Crouching.SquatDrop * (.45f + .55f * near) };
        if(transfer > 0 && goal.Kneel == 0)
            goal = goal with { Down = MathF.Max(goal.Down, MathF.Min(body.Bend.Down, Crouching.SquatDrop)), Shift = body.Bend.Shift };
        // (setting off gently: a straight leg's knee goes a long way for a little of it)
        // (a long way down or up again takes its time: the head went off with a jolt)
        var way = MathF.Max(MathF.Abs(goal.Down - body.Bend.Down), MathF.Max(MathF.Abs(goal.Over - body.Bend.Over) / 80, MathF.Abs(goal.Tilt - body.Bend.Tilt) / 45));
        var eases = 1 / (1 + 2.4f * way);
        body.Aims = body.Aims.Toward(goal, 1 - MathF.Exp(-dt * 9 * eases));
        body.Bend = body.Bend.Toward(body.Aims, 1 - MathF.Exp(-dt * 13 * eases)) with { Kneel = transfer };
        if(goal.Next && body.Bend.Next && body.Aims.Next) body.Bend = body.Aims = default;
    }

    /// <summary>Up on what they need to stand on: a small hop, and one down again. And their head round to what they're at.</summary>
    private static void LeanRises(in OneStep s, float near) {
        var (body, dt) = (s.Body, s.Dt);
        var rises = s.Shot is { Rise: > 0 } on ? on.Rise : 0;
        if(rises > 0) body.RiseTo = body.Rises <= 0 ? rises : body.RiseTo + (rises - body.RiseTo) * (1 - MathF.Exp(-dt * 8));
        body.Rises = Math.Clamp(body.Rises + (rises > 0 ? 1 : -1) * dt / HopTakes, 0, 1);
        var hop = MathF.Sin(MathF.PI * body.Rises);
        body.Rise = body.Rises <= 0 ? 0 : body.RiseTo * SmoothStep(body.Rises) + .045f * body.Base.Unit * hop * hop;
        body.Look += ((s.Shot?.Look ?? 0) * near - body.Look) * (1 - MathF.Exp(-dt * 7));
        if(s.Shot == null && MathF.Abs(body.Look) < .05f) body.Look = 0;
    }

    /// <summary>A hand on a wall, a pole: where it'll be once they're down, gone down along that with them (LeanSlides).</summary>
    private static Vector3 LeanGoesDown(in LeanBase from, Vector3 wrist, float level, bool along) =>
        level <= 0 || !along ? wrist
        : wrist with { Y = MathF.Min(wrist.Y, (from.Left.Y + from.Right.Y) / 2 + (.14f - LeanCrouch(level).Down) * from.Unit) };

    /// <summary>Your hands on something, and you too low for them now, or a little too far off: along it with you, down a wall, nearer over a table (not off
    /// its edge) - and back as you come up. (Stood, a hand that's been put far across a table stays there: it's leant to.)</summary>
    private void LeanSlides(nint me, LeanBody body, float level, float dt) {
        if(!Root(me, out var rootAt, out var rootTurn, out var rootScale)) return;
        for(var side = 0; side < 2; side++) {
            if(leans.At(me, side) is not { Going: false } lean || lean.Bar != 0 || around.Slides() == side || lean.Wrist == Vector3.Zero || body.ToGo > .10f) continue;
            var flat = lean.Thick <= 0 && MathF.Abs(lean.Out.Y) > .5f;
            lean.RememberHome();
            if(flat && level <= 0 && lean.Home == lean.At) continue;
            // (as they're stood, crouched - and leant, by the feet: not bent over for it)
            var bend = level > 0 ? body.Bend with { Waist = default, Chest = default, Top = default } : body.Bend;
            var (at, _) = LeanShoulder(body.Base, side, bend);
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
                var need = level <= 0 || Vector3.Distance(shoulder, home) <= .95f * arm ? 0 : ArmPlacer.SlideIntoReach(home - shoulder, -lean.Way, .92f * arm);
                var sinks = level <= 0 ? 0 : SmoothStep(Math.Clamp((lean.At.Y + .16f * scale - shoulder.Y) / (.14f * scale), 0, 1));
                by = lean.Home - lean.Way * Math.Clamp(MathF.Max(need, sinks * toEdge), 0, toEdge) - lean.At;
                if(level <= 0 && by.Length() < .003f) { lean.BackHome(); continue; }
            } else if(off > .95f * arm && near.Length() > .01f) {
                // (so far along: to where the arm gets to it)
                var way = Vector3.Normalize(near);
                by = way * ArmPlacer.SlideIntoReach(lean.Wrist - shoulder, way, .92f * arm);
            } else if(lean.Home != lean.At) {
                var home = Along(lean.Home - lean.At);
                var far = home.Length();
                if(far < .003f) { lean.BackHome(); continue; }
                // (back as far as it gets)
                by = home * MathF.Max(0, 1 - ArmPlacer.SlideIntoReach(lean.Wrist + home - shoulder, home / -far, .93f * arm) / far);
            }
            if(by.Length() < .002f) continue;
            by *= MathF.Min(1, MathF.Min(1 - MathF.Exp(-dt * 7), .9f * dt / by.Length()));
            lean.SlideBy(by);
        }
    }

    /// <summary>While the hand is still choosing a grip, its spot stands in for the wrist.</summary>
    internal (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) ArmTo(nint who, int side, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) now, Vector3 wrist, float keep, bool upright, bool wall, bool goesOn = false) =>
        ArmAt(who, side, now, wrist, wrist, keep, upright, wall, goesOn, out _);

    /// <summary>The grip gives the wrist. The edge still goes by the spot under the palm.</summary>
    internal (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) ArmPlanned(nint who, int side, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) now, LeanHand plan, bool goesOn) {
        var arm = ArmAt(who, side, now, plan.Wrist, plan.Stands, plan.Keep, plan.Pole, plan.Wall, goesOn, out var lacks);
        plan.AllowForReach(lacks);
        return arm;
    }

    private (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) ArmAt(nint who, int side, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) now,
        Vector3 wrist, Vector3 spot, float keep, bool upright, bool wall, bool goesOn, out float lacks) {
        lacks = 0;
        // (nobody's looked for anything yet, as just loaded: how they stand is read now, or the arm's told it's too short for what they'd bend to)
        if(!leanBodies.ContainsKey(who)) LeanRead(who);
        if(!leanBodies.TryGetValue(who, out var body) || !Free(who) || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return now;
        var back = Quaternion.Inverse(rootTurn);
        Vector3 Its(Vector3 world) => Vector3.Transform(world - rootAt, back) / rootScale;
        var scale = MathF.Max(rootScale.Y, .05f);
        var level = LeanLevelOf(who);
        var hips = rootAt + Vector3.Transform(body.Base.Pivot * rootScale, rootTurn);
        Span<LeanWall> walls = stackalloc LeanWall[2];
        walls.Clear();
        var target = LeanGoesDown(body.Base, Its(wrist), level, upright || wall);
        Vector3? other = null;
        if(leans.At(who, 1 - side) is { Going: false } on && on.Wrist != Vector3.Zero) {
            other = LeanGoesDown(body.Base, Its(on.Wrist), level, on.Pole || on.Wall);
            wall |= on.Wall;
            var way = on.Way == Vector3.Zero ? SafeNormal(new Vector3(on.Stands.X - hips.X, 0, on.Stands.Z - hips.Z), Vector3.Transform(Vector3.UnitZ, rootTurn)) : on.Way;
            walls[1 - side] = LeanWallOf(body.Base, hips, on.Stands, way, LeanKeeps(on.Keep, level, on.Pole, scale), true, on.Pole, back, scale);
        }
        var ahead = SafeNormal(new Vector3(spot.X - hips.X, 0, spot.Z - hips.Z), Vector3.Transform(Vector3.UnitZ, rootTurn));
        walls[side] = LeanWallOf(body.Base, hips, spot, ahead, LeanKeeps(keep, level, upright, scale), true, upright, back, scale);
        var s = new OneStep { Body = body, Left = side == 0 ? target : other, Right = side == 1 ? target : other, Walls = walls,
            Pins = Pins(body), Level = level, Wall = wall, Fresh = !goesOn };
        var (stands, bend, shortBy) = LeanAim(s, true, out _, out _);
        lacks = shortBy[side] * scale;
        var (shoulder, by) = LeanShoulder(body.Base, side, bend);
        shoulder = stands.Out(shoulder, body.Base.Pivot, body.Base.Unit);
        return (rootAt + Vector3.Transform(shoulder * rootScale, rootTurn), Quaternion.Normalize(rootTurn * stands.Turn * by * body.Base.Heading), now.Scale, now.Outward);
    }

    // ---- what pairs are told of where you've stepped to, a hand on something or not ("hss"): how far off your own spot (the world's), turned, how far down

    private volatile bool stayOff;                               // (yours: not now - switched off, a fight)

    internal string State() {
        if(around.Me() is not (not 0 and var me) || !On(me) && !Stays(me) || !leanBodies.TryGetValue(me, out var body) || !Root(me, out var at, out var turn, out var scale)) return string.Empty;
        var goal = body.Goal;
        var off = Vector3.Transform(new Vector3(goal.Step.X, 0, goal.Step.Y), turn) * (MathF.Max(scale.Y, .05f) * body.Base.Unit);
        // ("hsp": where you are yourself, to the millimetre - the game has you a few centimetres off on their screens, more while you're only just
        // there - and which hand's round something that's no pole)
        var round = 0;
        for(var side = 0; side < 2; side++) if(leans.At(me, side) is { Going: false, Bar: not 0 }) round |= 1 << side;
        return FormattableString.Invariant($",\"hss\":[{off.X:0.##},{off.Z:0.##},{goal.Yaw:0},{level:0.##}],\"hsp\":[{at.X:0.###},{at.Y:0.###},{at.Z:0.###},{round}]");
    }

    /// <summary>Where a pair who's stood at something is: as they say - never far from where they're seen.</summary>
    internal static Vector3 LeanTheirs(RemotePlayer pair, Vector3 seen) => pair.Standing.Stood is { } said && Vector3.Distance(said.At, seen) < 2.5f ? said.At : seen;

    // ---- what's asked of a body, and told it, by what goes on there (RpAtTheBar.cs, LeanAgain.cs, LegHandle.cs, LeanHand.cs)

    /// <summary>A hand of theirs is to get there now, on something or not (pouring into what stands there): the body bends to it. Said each frame.</summary>
    internal void Reaches(nint who, int side, Vector3 wrist) => reached[(who, side)] = (wrist, Environment.TickCount64);

    /// <summary>(The UI, every frame) you, and whether you may stay stood somewhere you've stepped to. Neither there nor a hand on anything: up again.</summary>
    internal void Yours(nint me, bool stayOff) {
        this.stayOff = stayOff;
        if(me == 0 || !On(me) && !Stays(me)) level = 0;
    }
    /// <summary>You're not to stay stood anywhere now: switched off, a fight.</summary>
    internal bool StayOff => stayOff;

    /// <summary>How they stand is known.</summary>
    internal bool Known(nint who) => leanBodies.ContainsKey(who);
    /// <summary>Off their own spot, or bent.</summary>
    internal bool Leant(nint who) => leanBodies.TryGetValue(who, out var body) && body.On;
    /// <summary>They've gone up to something, and aren't walking off.</summary>
    internal bool There(nint who) => leanBodies.TryGetValue(who, out var body) && body.Stays;
    internal bool Walks(nint who) => leanBodies.TryGetValue(who, out var body) && body.Fast > .5f;
    /// <summary>How far it is yet to where they're going, metres, about.</summary>
    internal float ToGo(nint who) => leanBodies.TryGetValue(who, out var body) ? body.ToGo : 0;
    internal bool Arrived(nint who) => leanBodies.TryGetValue(who, out var body) && body.ToGo <= .04f && body.Feet[0].Done >= 1 && body.Feet[1].Done >= 1;
    /// <summary>How much that arm lacks to get to what it's on. Null: not known.</summary>
    internal float? Short(nint who, int side) => leanBodies.TryGetValue(who, out var body) ? body.Short[side] : null;
    /// <summary>How they're turned, off the way the game has them, and their size.</summary>
    internal (Quaternion Turn, float Unit)? Faces(nint who) => leanBodies.TryGetValue(who, out var body) ? (body.Stands.Turn, body.Base.Unit) : null;
    /// <summary>A leg put by hand, as it's shown.</summary>
    internal (Vector3 Foot, float Rises, float Knee) LegOf(nint who, int side) {
        if(!leanBodies.TryGetValue(who, out var body)) return default;
        var leg = body.Legs[side];
        return (leg.Foot, leg.Rises, leg.Knee);
    }

    // The knee drag works in model space. The foot drag and what's lit work in the world.
    internal readonly record struct LegHandlePose(ArmJoints Joints, Vector3 Hip, Vector3 Knee, Vector3 Ankle, Vector3 Toe, Vector3 Stood, Quaternion Facing, float Size);

    /// <summary>Read the joints APE placed, including the calf link. A drag starts at the step
    /// before the hand moved the foot, even if the leg couldn't reach the mouse.</summary>
    internal unsafe LegHandlePose? LegForHandle(nint who, int side) {
        if(!leanBodies.TryGetValue(who, out var body) || !Presence.Has(who)) return null;
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(who, out var at, out var turn, out var scale)) return null;
        var bones = HandBody(who);
        if(!Read(pose, BoneIndex(bones, pose, ThighBone[side]), out var hip, out _) ||
           !Read(pose, BoneIndex(bones, pose, KneeBone[side]), out var knee, out _) ||
           !Read(pose, BoneIndex(bones, pose, AnkleBone[side]), out var ankle, out _)) return null;
        var (stood, step, swing) = body.Feet[side].Handle ?? (ankle, Quaternion.Identity, 0f);
        var joints = new ArmJoints(hip, knee, ankle, default, body.Frame, swing, null);
        var facing = Quaternion.Normalize(turn * step);
        var size = MathF.Max(scale.Y, .05f) * body.Base.Unit;
        Vector3 World(Vector3 point) => at + Vector3.Transform(point * scale, turn);
        var toe = Read(pose, BoneIndex(bones, pose, Jittery.BallOfFoot[side]), out var end, out _)
            ? World(end) : World(ankle) + Vector3.Transform(new Vector3(0, -.07f, .13f) * size, facing);
        return new(joints, World(hip), World(knee), World(ankle), toe, World(stood), facing, size);
    }

    /// <summary>Up to something, to stand there till they walk off: that wrist (the body's own) to get to at, which it's for.</summary>
    internal void GoTo(nint who, int side, Vector3 wrist, Vector3 at, float scale) {
        if(!leanBodies.TryGetValue(who, out var body)) return;
        var stands = LeanStands(body.Base, side == 0 ? wrist : null, side == 1 ? wrist : null, LeanGoes(body.Base, wrist, Keep(who, at) / scale));
        if(stands.To(body.Goal) > .03f) (body.Goal, body.Stays) = (stands, true);
    }
    /// <summary>(The bone update) somebody's copy stands in for them, into GPose or out: there on that too.</summary>
    internal void MovedTo(nint from, nint to) { if(leanBodies.Remove(from, out var stood)) { stood.Frame = renderFrame; leanBodies[to] = stood; } }

    // ---- how far there is to go: what stands between you and it

    private (object? Patch, Vector3 For, float Front, long At) leanFront;
    private readonly Vector3?[] leanPlaces = new Vector3?[Aftertouch.Render.DepthProbe.Side * Aftertouch.Render.DepthProbe.Side];   // (a look's places, while it's gone through)

    /// <summary>How far off that spot your hips stay (level, the world's metres), not to stand in what's there - by what's seen of it.</summary>
    internal float Keep(nint me, Vector3 at) {
        if(!leanBodies.TryGetValue(me, out var body) || !Root(me, out var rootAt, out var rootTurn, out var rootScale)) return .30f;
        var scale = MathF.Max(rootScale.Y, .05f);
        // (next to your other hand, on the same thing: that front, seen before you stood right at it)
        for(var side = 0; side < 2; side++) if(leans.At(me, side) is { Going: false } on && on.Way != Vector3.Zero && Vector3.Distance(at, on.Stands) < .9f * scale && MathF.Abs(Vector3.Dot(at - on.Stands, on.Out)) < .05f && (on.Thick <= 0 || MathF.Abs(at.Y - on.Stands.Y) < .08f))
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
                var skin = around.Skin(me);
                var places = leanPlaces;
                for(var y = 0; y < Aftertouch.Render.DepthProbe.Side; y++) for(var x = 0; x < Aftertouch.Render.DepthProbe.Side; x++) places[y * Aftertouch.Render.DepthProbe.Side + x] = wide.Patch[x, y];
                leanFront = (wide.Patch, at, LeanFrontOf(places, hips, rootAt.Y, at, CameraPosition(out var eye) ? eye : hips, scale, p => LeanMine(skin, p, .045f * scale)), now);
            }
            if(leanFront.Front < float.MaxValue) keep = MathF.Max(keep, far - leanFront.Front + LeanClear * scale);
        }
        return MathF.Min(keep, 3);
    }
}
