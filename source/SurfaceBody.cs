using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The body with a hand on something (SurfaceHands.cs). It stands: over its feet, upright, near enough for the arm to get there bent. The game keeps
// you well off most things, so first it goes up to it, foot before foot - decided once for a spot, and that's where it stays. What's low is got to by
// the knees, what's far across by the back, and no more of either than it takes. The crouch key's a crouch. The feet put back by hand (LegHandle.cs),
// it leans: from the ankles, on its hands. Turned, it goes round with you, as far as the hand on it lets it; past that the hand comes off.
// Only how it's drawn: where someone is stays the game's. Put on with a drunk's sway (RpTipsyBody.cs), before the arms.
internal sealed partial class StandingBody {
    private readonly Dictionary<(nint Who, int Side), (Vector3 Wrist, long At)> reached = ByAddress.Map<(nint Who, int Side), (Vector3 Wrist, long At)>(k => k.Who);   // (a hand pouring into what stands somewhere: where that wrist's to be. The body bends to it as to one that's on something)

    private sealed class LeanBody {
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
    private sealed class LeanFoot {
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
    private readonly Dictionary<nint, LeanBody> leanBodies = new();   // (handed on by hand to a copy in GPose: MovedTo)

    /// <summary>The hips over the feet as they've been put: a foot in the air has nothing on it.</summary>
    internal static Vector2 LeanOverFeet(LegPose left, LegPose right) {
        static float On(LegPose leg) => 1 - SmoothStep(Math.Clamp(leg.Foot.Y / .12f, 0, 1));
        float a = On(left), b = On(right);
        return a + b < .05f ? default : (new Vector2(left.Foot.X, left.Foot.Z) * a + new Vector2(right.Foot.X, right.Foot.Z) * b) / (a + b);
    }

    /// <summary>(The bone update, first) yours as the game has it, while you're looking for something to take hold of.</summary>
    private void LeanBodiesRead() {
        if(around.Looks() && around.Me() is not 0 and var me) LeanRead(me);
        foreach(var key in leans.Keys) LeanRead(key.Who);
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
            if(!At(ShoulderBone[side], out var shoulder, out _) || !At(ElbowBone[side], out var elbow, out _) || !At(WristBone[side], out var wrist, out _)) return;
            var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            if(side == 0) (b.Left, b.ArmLeft) = (shoulder, arm); else (b.Right, b.ArmRight) = (shoulder, arm);
        }
        b.Unit = Math.Clamp(b.ArmLeft / .46f, .3f, 2);
        if(had == null) leanBodies[who] = had = new LeanBody();
        LeanCalm(had, ref b);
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
    internal bool On(nint who) => leans.TryGetValue((who, 0), out var a) && !a.Going || leans.TryGetValue((who, 1), out var b) && !b.Going;

    // ---- the crouch key, a hand on something: a crouch, there

    private volatile float level;                                // (yours: as the crouch key's own)
    internal float Level => level;
    private float LeanLevelOf(nint who) => around.Me() is not 0 and var me && me == who ? On(who) || Stays(who) ? level : LeanNoBow(crouching.Yours)
        : !On(who) && around.Pair(who)?.Standing.Stance is { } said ? said.Level
        : MathF.Max(leans.TryGetValue((who, 0), out var a) ? a.Level : 0, leans.TryGetValue((who, 1), out var b) ? b.Level : 0);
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
        if(around.TakeStance(who) is { } stance) {
            var w = SmoothStep(Math.Clamp(stance.W, 0, 1));
            var its = LeanCrouch(LeanLevelOf(who));
            body.Bend = body.Bend with { Down = MathF.Max(body.Bend.Down, (stance.To.Kneel ? MathF.Max(its.Down, .41f) : MathF.Min(stance.To.Drop, LeanDown)) * w), Kneel = stance.To.Kneel ? w : body.Bend.Kneel };
            body.Aims = body.Bend;
            t.Weight = 1;
        }
        crouching.Forget(who);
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
        public Vector2 Put;                                      // (the hips over the feet as they've been put by hand)
        /// <summary>Off, or somebody else's: the game's own feet again.</summary>
        public readonly bool Gone => Body.Fast > .5f || !Free;
        public readonly Vector3? Wrist(int side) => side == 0 ? Left : Right;
    }

    /// <summary>(The bone update) where it's to be now: a step on, bent on.</summary>
    private void LeanStep(nint who) {
        if(!leanBodies.TryGetValue(who, out var body)) return;
        Span<LeanWall> walls = stackalloc LeanWall[2];
        walls.Clear();
        var s = new OneStep { Who = who, Body = body, Pair = around.Pair(who), Level = LeanLevelOf(who), Dt = Math.Clamp(lastDt, 0, .1f), Free = Free(who), Mine = around.Me() == who, Held = On(who), ToModel = Quaternion.Identity, Scale = 1, Walls = walls };
        for(var side = 0; side < 2; side++) if(body.Stops[side] is { } stop) body.Stops[side] = stop with { On = false };
        if(Root(who, out s.RootAt, out var rootTurn, out var rootScale)) {
            LeanGoesWith(body, s.RootAt, rootTurn, s.Dt, s.Held);
            (s.ToModel, s.Scale) = (Quaternion.Inverse(rootTurn), MathF.Max(rootScale.Y, .05f));
            s.Hips = s.RootAt + Vector3.Transform(body.Base.Pivot * rootScale, rootTurn);
            if(s.Free) LeanHands(ref s, rootTurn, rootScale);
        }
        for(var side = 0; side < 2; side++) if(body.Stops[side] is { } stop) walls[side] = LeanWallOf(body.Base, s.Hips, stop.At, stop.Way, stop.Keep, stop.On, s.ToModel, s.Scale);
        if(s.Held) body.Stays = true;
        else if(s.Pair != null && !Client.IsGPosing) body.Stays = s.Pair.Standing.Stance != null || s.Pair.Standing.Legs != null;
        if(s.Gone || s.Pair == null && stayOff) body.Stays = false;
        var wasGoal = body.Goal;
        s.Put = LeanOverFeet(body.Legs[0], body.Legs[1]);
        LeanGoalFor(s);
        // (and that's never past what the feet are let go to: they'd try again and again)
        body.Goal = LeanClears(body.Goal, walls);
        if(s.Held) body.Unwinds = false;
        body.Held = s.Held;
        // (the legs as they've been put, there; off to another spot, not any more)
        if(s.Pair == null && wasGoal != default && Vector2.Distance(body.Goal.Step, wasGoal.Step) > .25f) around.LegsBack();
        for(var side = 0; side < 2; side++) body.Legs[side] = body.Legs[side].Toward(body.Stays && s.Free ? around.Leg(who, side) : LegPose.None, 1 - MathF.Exp(-s.Dt * (s.Mine && around.LegDragged() ? 34 : 16)));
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
    }

    /// <summary>Where their hands are on something, or are to get to; and what they're not to walk into for it.</summary>
    private void LeanHands(ref OneStep s, Quaternion rootTurn, Vector3 rootScale) {
        var body = s.Body;
        for(var side = 0; side < 2; side++) {
            if(!leans.TryGetValue((s.Who, side), out var lean) || lean.Wrist == Vector3.Zero) continue;
            // (let go of: it stays till the hand's off it)
            if(lean.Going && !around.Lies(s.Who, side)) continue;
            var wrist = Vector3.Transform(lean.Wrist - s.RootAt, s.ToModel) / rootScale;
            wrist = LeanGoesDown(body.Base, lean, wrist, s.Level);
            if(side == 0) s.Left = wrist; else s.Right = wrist;
            // (which way it's in front of them: as it was when the hand went there, whichever way they walk round it since)
            if(lean.Way == Vector3.Zero || Vector3.DistanceSquared(lean.WayFor, lean.Stands) > .09f) (lean.Way, lean.WayFor) = (SafeNormal(new Vector3(lean.Stands.X - s.Hips.X, 0, lean.Stands.Z - s.Hips.Z), Vector3.Transform(Vector3.UnitZ, rootTurn)), lean.Stands);
            body.Stops[side] = (lean.Stands, lean.Way, LeanKeeps(body.Base, wrist, lean.Keep, s.Level, lean.Pole, s.Scale), !lean.Going);
            if(!lean.Stood) { lean.Stood = true; s.Fresh = true; }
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
    private void LeanGoalFor(in OneStep s) {
        var body = s.Body;
        var (one, two) = (body.Feet[0], body.Feet[1]);
        if(s.Held && s.Pair?.Standing.Stance is { } with && !Client.IsGPosing && LeanTold(with, s.ToModel, s.Scale * body.Base.Unit, LeanTheirs(s.Pair, s.RootAt) - s.RootAt) is var its) {
            // (a pair's: where they say they are, a hand on something too)
            if(its.To(body.Goal) > .02f) body.Goal = its;
            body.Faces = its.Yaw;
            s.Walls.Clear();
        } else if(s.Held) LeanGoalHeld(s);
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

    /// <summary>...a hand on something: near enough for it, and round as far as it lets them.</summary>
    private void LeanGoalHeld(in OneStep s) {
        var body = s.Body;
        // (decided once for a spot, and then only if that can't be got to any more - not while a foot's in the air)
        if(body.Feet[0].Done >= 1 && body.Feet[1].Done >= 1 || body.Goal == default) {
            var stands = LeanStandsFor(body.Base, body.Goal, body.Faces, body.Rooted, s.Left, s.Right, s.Walls, s.Put, s.Level, s.Wall, s.Fresh && (s.Left == null || s.Right == null));
            if(stands.To(body.Goal) > .02f) {
                if(s.Fresh || body.Goal == default && body.Faces == 0) body.Faces = stands.Yaw;
                body.Goal = stands;
            }
        }
        // (turned as they mean to, as far as each hand lets them: past that it comes off)
        var turned = 0f;
        for(var side = 0; side < 2; side++) {
            if(s.Wrist(side) is not { } wrist || !leans.TryGetValue((s.Who, side), out var lean) || lean.Going) { body.Past[side] = 0; continue; }
            var past = LeanPast(body.Base, side, wrist, body.Goal with { Yaw = body.Faces });
            body.Past[side] = MathF.Abs(past) > 38 ? body.Past[side] + s.Dt : 0;
            if(s.Mine && body.Past[side] > .10f) { lean.Going = body.Unwinds = true; continue; }
            if(MathF.Abs(past) > MathF.Abs(turned)) turned = past;
        }
        body.Goal = body.Goal with { Yaw = MathF.IEEERemainder(body.Faces + turned, 360) };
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
        if(one.Done < 1 || two.Done < 1) return;
        float a = one.At.To(body.Goal), b = two.At.To(body.Goal);
        float off = MathF.Max(Vector2.Distance(one.At.Step, body.Goal.Step), Vector2.Distance(two.At.Step, body.Goal.Step)), round = MathF.Max(MathF.Abs(MathF.IEEERemainder(one.At.Yaw - body.Goal.Yaw, 360)), MathF.Abs(MathF.IEEERemainder(two.At.Yaw - body.Goal.Yaw, 360)));
        // (still turning: after it once it's well round. A step's worth it, or it isn't taken)
        var waits = Environment.TickCount64 - body.TurnedAt < 220;
        if(!(off > .05f || round > (waits ? 28 : 7) || body.Last >= 0 && MathF.Max(a, b) > .02f)) { body.Last = -1; return; }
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
        var between = LeanStance.Between(body.Feet[0].At, body.Feet[1].At, .5f);
        // (going on as one step follows the other, not stopping dead between them)
        var step = Vector2.Lerp(body.Stands.Step, between.Step, 1 - MathF.Exp(-dt * (s.Gone ? 24 : 13)));
        if(Vector2.DistanceSquared(step, between.Step) < 1e-8f) step = between.Step;
        // (never further into what's there than the feet)
        for(var side = 0; side < 2; side++) if(body.Stops[side] != null && s.Walls[side].Ahead is var into && into != default && Vector2.Dot(step - between.Step, into) is > 0 and var past) step -= into * past;
        if(s.Gone) {
            (body.Stands, body.Turns) = (new(step, MathF.IEEERemainder(between.Yaw + MathF.IEEERemainder(body.Stands.Yaw - between.Yaw, 360) * MathF.Exp(-dt * 24), 360)), 0);
            return;
        }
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

    /// <summary>Then over to it: hardly on the way, all of it once it's there. No hand on it, the crouch key: down where they stand.</summary>
    private static void LeanBendOn(in OneStep s) {
        var (body, dt) = (s.Body, s.Dt);
        var down = s.Held || body.Stays ? s.Level : 0;
        var goal = s.Held || s.Left != null || s.Right != null || body.Stays ? LeanNeeds(body.Base, s.Left, s.Right, body.Goal, s.Put, down, s.Wall, out body.Short[0], out body.Short[1]) : default;
        if(s.Left == null && s.Right == null) body.Short[0] = body.Short[1] = 0;
        var near = 1 - SmoothStep(Math.Clamp((body.ToGo - .04f) / .22f, 0, 1));
        goal = goal with { Over = goal.Over * near, Turn = goal.Turn * near, Ahead = goal.Ahead * near, Down = goal.Down * (.45f + .55f * near), Tilt = goal.Tilt * near, Aside = goal.Aside * near, Kneel = goal.Kneel * near };
        // (setting off gently: a straight leg's knee goes a long way for a little of it)
        // (a long way down or up again takes its time: the head went off with a jolt)
        var way = MathF.Max(MathF.Abs(goal.Down - body.Bend.Down), MathF.Max(MathF.Abs(goal.Over - body.Bend.Over) / 80, (MathF.Abs(goal.Tilt - body.Bend.Tilt) + MathF.Abs(goal.Aside - body.Bend.Aside)) / 45));
        var eases = 1 / (1 + 2.4f * way);
        body.Aims = body.Aims.Toward(goal, 1 - MathF.Exp(-dt * 9 * eases));
        body.Bend = body.Bend.Toward(body.Aims, 1 - MathF.Exp(-dt * 13 * eases));
        if(goal == default && body.Bend.Next && body.Aims.Next) body.Bend = body.Aims = default;
    }

    /// <summary>A hand on a wall, a pole: where it'll be once they're down, gone down along that with them (LeanSlides).</summary>
    internal static Vector3 LeanGoesDown(in LeanBase from, LeanHand lean, Vector3 wrist, float level) =>
        level <= 0 || !(lean.Pole || lean.Thick <= 0 && MathF.Abs(lean.Out.Y) <= .5f) ? wrist
        : wrist with { Y = MathF.Min(wrist.Y, (from.Left.Y + from.Right.Y) / 2 + (.14f - LeanCrouch(level).Down) * from.Unit) };

    /// <summary>Your hands on something, and you too low for them now, or a little too far off: along it with you, down a wall, nearer over a table (not off
    /// its edge) - and back as you come up. (Stood, a hand that's been put far across a table stays there: it's leant to.)</summary>
    private void LeanSlides(nint me, LeanBody body, float level, float dt) {
        if(!Root(me, out var rootAt, out var rootTurn, out var rootScale)) return;
        for(var side = 0; side < 2; side++) {
            if(!leans.TryGetValue((me, side), out var lean) || lean.Going || lean.Bar != 0 || around.Slides() == side || lean.Wrist == Vector3.Zero || body.ToGo > .10f) continue;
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

    /// <summary>An arm once its body's gone up to that wrist (the world's) and got to it: its shoulder, how it's turned. at: the spot itself.</summary>
    /// <param name="now">...as it is where they stand.</param>
    internal (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) ArmTo(nint who, int side, (Vector3 Shoulder, Quaternion Frame, float Scale, float Outward) now, Vector3 wrist, float keep, bool upright, bool wall, bool goesOn = false) {
        if(!leanBodies.TryGetValue(who, out var body) || !Free(who) || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return now;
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
        var stands = LeanStandsFor(body.Base, body.Goal, body.Faces, body.Rooted, left, right, walls, put, level, wall, other == null && !goesOn);
        var bend = LeanNeeds(body.Base, left, right, stands, put, level, wall, out _, out _);
        var (shoulder, by) = LeanTo(body.Base, side, bend);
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
        for(var side = 0; side < 2; side++) if(leans.TryGetValue((me, side), out var lean) && !lean.Going && lean.Bar != 0) round |= 1 << side;
        return FormattableString.Invariant($",\"hss\":[{off.X:0.##},{off.Z:0.##},{goal.Yaw:0},{level:0.##}],\"hsp\":[{at.X:0.###},{at.Y:0.###},{at.Z:0.###},{round}]");
    }

    /// <summary>Where a pair who's stood at something is: as they say - never far from where they're seen.</summary>
    internal static Vector3 LeanTheirs(RemotePlayer pair, Vector3 seen) => pair.Standing.Stood is { } said && Vector3.Distance(said.At, seen) < 2.5f ? said.At : seen;

    // ---- what's asked of a body, and told it, by what goes on there (RpAtTheBar.cs, LeanAgain.cs, LegHandle.cs, SurfaceHands.cs)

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
    internal LegPose? LegOf(nint who, int side) => leanBodies.TryGetValue(who, out var body) ? body.Legs[side] : null;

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
