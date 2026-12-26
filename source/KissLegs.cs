using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using ApeReach = Ape.Posing.BodyReach;

namespace GrabbySlappy;

/// <summary>How someone's legs are for kissing, kept from one kiss to the next: down on the knees, they stay down
/// after a kiss (till they walk off), as long as the next spot can be reached from there.</summary>
internal sealed class KissStance {
    internal readonly record struct ReachSpot(ReachGoal Goal, bool Tiptoe, bool Lick);
    internal ReachSpot? Spot;
    internal ReachState Choice;
    internal ReachGlide Glide;
    internal ReachPoint ShownPoint;
    public KissLegs From, To;      // (going from one way of standing / kneeling to another...)
    public float T = 1f;           // (...this far along)
    public float W;                // (how far into any of it - 0: as the game has the legs)
    public bool Held;              // (no kiss on, still down on the knees)
    public Vector3 At;             // (where they were when the kiss ended: walked off from there, they get up)
    public int KissedFrame = -1, DoneFrame = -1;
    // (put right for how the legs are really drawn - Customize+ & co after us: the body this much lower (model, m) -
    // as shown, eased; as measured squatting (kept once on the knees) and on the knees; frames waited, standing, to measure)
    public float CompShown, CompSquat, CompKneel;
    public int Waited;
    public int SolvedFrame = -1;   // (debug: the last frame a new way of standing was worked out)
    public KissLegs Before;        // (debug: ...and the one before it)
    // (where the legs are drawn: gliding after where the spot wants them - a hand slid down a body takes them down smoothly)
    public bool Shown;
    public float BowShown;
    public float YawShown, HingeShown, KneelShown;   // (KneelShown: how far down on the knees - 0 to 1, glided to like the rest)
    public float HingeDone;                          // (how far the hips were tipped forward with it this frame, radians - a lick's lean takes it off its own: Leaning.LickLean)
    public float LickReach;                          // (a lick: how far its lean's reach for her has got easing in, 0..1 before smoothing - Leaning)
    public int LickReachFrame = -1;                  // (...the frame it was last eased: once a frame, -1: never - from none)
    public Vector3 HaraShown;
    public Vector3 HaraTo, HaraToShown, HipsToGo;    // (where the hips are going - as worked out, and glided to as they are; how far they've still to go this frame - Leaning)
    public int LickPlanFrom = -10;                   // (the frame a lick began anew on these legs: where the hips go taken as it is, that frame and the next)
    public readonly Vector3[] KneeShown = new Vector3[2], AnkleShown = new Vector3[2], FootShown = new Vector3[2];
}

// APE chooses how to stand or kneel to reach a spot. The legs can stay down after the mouth or the hands have let go.
internal sealed class Stances(Dictionary<nint, KissStance> kept, Scene scene, Crouching crouching, Holds holds, SkinNow skinNow,
    Stances.People people, Stances.Contacts contacts, Func<Leaning> leaning, Leaning.Posed done, Func<string, PerfScope> time) {
    internal readonly record struct People(Settings Mine, Func<nint, RemotePlayer?> RemoteFor, Func<nint, Settings> SettingsFor, Func<bool> Lifted);
    internal readonly record struct Contacts(Func<nint, float?> KissWeightOf, Func<nint, bool> KissTakesLegs, Func<nint, int, float?> OralLegWeight, Func<bool> GposeNoCrouch);

    private readonly List<nint> kissScratch = new();
    private readonly Dictionary<int, hkQsTransformf> kissBefore = new();
    private readonly HashSet<int> kissTouched = new();
    private readonly Dictionary<nint, KissStance> kissStances = kept;
    private readonly Dictionary<nint, (Vector3 At, int Frame, int Moved)> kissMoves = ByAddress.Map<(Vector3 At, int Frame, int Moved)>();   // (where each one stood last frame - and when they last moved)

    private KissStance? Of(nint who) => kissStances.GetValueOrDefault(who);

    /// <summary>Into GPose and out again, the same legs on the other body.</summary>
    internal void HandOver(nint from, nint to) {
        if(Take(from) is { } stance) kissStances[to] = stance;
    }

    /// <summary>A lean on something takes over where the crouch left them.</summary>
    internal KissStance? Take(nint who) => kissStances.Remove(who, out var stance) ? stance : null;

    internal bool WalkedOff(nint who) => kissMoves.TryGetValue(who, out var move) && move.Moved > 0 && move.Moved >= renderFrame - 2;

    /// <summary>What the legs are asked for, in the body's own axes. By default, keep or let out the last stance.</summary>
    /// <param name="Goal">Where the lips go, or where the shoulder must get within arm's reach. NaN: still the last spot.</param>
    /// <param name="Posture">Just these legs, nothing worked out: down by hand, or up on the toes to a hold.</param>
    private readonly record struct LegAim(bool Asked, float W = 0f, Vector3 Goal = default, Vector3 Facing = default, Vector3 Lips = default,
        float ArmsWithin = 0f, KissLegs? Posture = null, bool Tiptoe = false, bool Lick = false, bool Paced = false, bool Right = false);

    private struct LegBones {
        public int Thigh, Knee, Ankle, Toe;
    }

    private readonly record struct LegTarget(Vector3 Knee, Vector3 Ankle, Vector3 Foot);
    private readonly LegTarget?[] legTargets = new LegTarget?[2];
    private MotionTransform[] reachModel = [];

    /// <summary>One body this frame. The feet come from the pose, before the hips move.</summary>
    private unsafe ref struct LegBody {
        public nint Actor;
        public Body Body;
        public hkaPose* Pose;
        public HashSet<int> Touched;
        public Span<LegBones> Legs;
        public int Hara, Back1, Back2, Neck, Head;
        public KissSide Side;
        public float Unit, All, Glide;
        public Vector3 HaraAt, Forward, Left;
        public StanceReach Reach;
        public FootTarget LeftFoot, RightFoot;
        public float Ground;

        // The spots and pins are already in the actor's axes. Give APE the body facing the spot
        // in that space, turning about n_hara. Only the feet stay where the animation put them.
        public readonly ReachFrame Frame(Quaternion yaw) =>
            Reach.Frame(new(HaraAt - Vector3.Transform(HaraAt, yaw), yaw, Vector3.One), Unit, LeftFoot, RightFoot);
    }

    /// <summary>The body turned to the spot, lowered or down on the knees, eased from how it was for the
    /// last spot. False: out of reach whatever they do, and nothing of the legs' to keep up (nothing touched).</summary>
    /// <param name="armsHang">How much of the arms' hang to give back to them: less, folded forward by hand.</param>
    private unsafe bool KissLegsApply(nint actor, Body body, hkaPose* pose, int count, float unit, in LegAim aim, HashSet<int> touched, out float armsHang) {
        Array.Clear(legTargets);   // (a leg we can't read mustn't take the last body's target)
        armsHang = 1f;
        var kissing = aim.Asked;
        var stance = Of(actor);
        if(!kissing && stance == null) return false;
        using var legsTiming = time("legs: stance");
        if(WalkingOff(actor, aim)) {
            if(stance == null) return kissing;
            kissing = false; stance.Held = false; stance.KissedFrame = -100;
        }
        // (GPose, Crouch to reach off: no legs for it - anyone down gets back up; down by hand, the crouch key: left be)
        // (...nor a mouth's own DPS - a bob knelt to, a lick: its legs are the DPS's, there as anywhere)
        if(contacts.GposeNoCrouch() && crouching.Level(actor) <= 0.001f && !aim.Paced && contacts.OralLegWeight(actor, renderFrame - 2) == null) {
            if(stance == null) return kissing;
            kissing = false; stance.Held = false; stance.KissedFrame = -100;
        }

        Span<LegBones> legs = stackalloc LegBones[2];
        var p = new LegBody { Actor = actor, Body = body, Pose = pose, Unit = unit, Touched = touched, Legs = legs };
        if(!MeasureBody(ref p, count)) return kissing;   // (no legs to move: the lean alone)
        var automatic = kissing ? aim.Posture == null : stance?.Choice.Posture != null;
        if(automatic && stance?.DoneFrame != renderFrame && !ReadReach(ref p)) return kissing;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        stance = StanceFor(p, aim, kissing, stance);
        if(stance == null) return false;
        if(stance.DoneFrame == renderFrame) return true;   // (once a frame)
        stance.DoneFrame = renderFrame;

        var feet = StandingHeight(p, stance);
        var keep = kissing || stance.Held || crouching.Level(actor) > 0.001f;
        if(feet.WasUp && !feet.StandKnown && stance.Waited < 8 && keep) { stance.Waited++; return true; }
        p.Glide = 1f - MathF.Exp(-dt * 3f);
        var w = Math.Clamp(aim.W, 0f, 1f);
        if(stance.Choice.Posture is { } destination) {
            if(!keep && stance.Glide.Progress == 0f) { kissStances.Remove(actor); return false; }
            if(!GlideToSpot(ref p, stance, destination, keep, dt, w)) return kissing;
            if(stance.W <= 0f && !keep) { kissStances.Remove(actor); return false; }
            if(SelfActor() is { } me && me.Address == actor) TellWheel(p.Side, stance, stance.To.Sit);
            MatchDrawnHeight(p, stance, feet, dt);
            return true;
        }
        stance.W = Math.Clamp(stance.W + (keep ? dt : -dt) / (stance.To.Kneel ? 0.9f : 0.5f), 0f, 1f);
        if(stance.W <= 0f && !kissing) { kissStances.Remove(actor); return false; }
        p.All = SmoothStep(stance.W);

        if(!Read(pose, p.Hara, out p.HaraAt, out _)) { stance.HipsToGo = Vector3.Zero; return true; }
        armsHang = TurnToSpot(ref p, stance, w);
        var hips = HipsFor(p, stance);
        if(aim.Posture == null && SelfActor() is { } wheelMe && wheelMe.Address == actor) TellWheel(p.Side, stance, hips.Sit);
        GlideHips(p, stance, hips);
        LegTargets(p, stance, hips);
        PutLegs(p, stance);
        MatchDrawnHeight(p, stance, feet, dt);
        return true;
    }

    private unsafe bool WalkingOff(nint actor, in LegAim aim) {
        // (walking: no crouching, no kneeling - whatever's held or kissed; they get up as they go)
        // (where the game has them - not where they're drawn: a heels offset moves that, and isn't walking)
        if(!ObjectAlive(actor)) return false;
        var rootNow = (Vector3)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor)->Position;
        ByAddress.MakeRoom(kissMoves, 64, actor);
        kissMoves.TryGetValue(actor, out var move);
        if(move.Frame == renderFrame - 1 && Vector3.Distance(rootNow, move.At) > 0.004f) move.Moved = renderFrame;
        if(move.Frame != renderFrame) { move.At = rootNow; move.Frame = renderFrame; }
        kissMoves[actor] = move;
        // (a mouth's own DPS - a bob knelt to, a lick - is never walked off: moved about while it's going (put right
        // where they kneel), the knees eased out and the lean snapped back once they were gone. Too far off: the DPS
        // lets go of it itself)
        var oralHere = aim.Paced || contacts.OralLegWeight(actor, renderFrame - 2) != null;
        // (down by hand - the crouch key held as they move (let go of, they're up at once: Crouch.cs): kept down as
        // they go, the wheel taking them up and down)
        var crouchedHere = aim.Posture != null && crouching.Level(actor) > 0.001f;
        return move.Moved > 0 && move.Moved >= renderFrame - 20 && !oralHere && !crouchedHere;
    }

    private static unsafe bool MeasureBody(ref LegBody p, int count) {
        var body = p.Body;
        var pose = p.Pose;
        var unit = p.Unit;
        int hara = BoneIndex(body, pose, "n_hara"), back1 = BoneIndex(body, pose, "j_sebo_b"), back2 = BoneIndex(body, pose, "j_sebo_c"),
            neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        for(var side = 0; side < 2; side++) {
            var n = SideName[side];
            ref var leg = ref p.Legs[side];
            leg.Thigh = BoneIndex(body, pose, Sided.Bone("j_asi_a_", n)); leg.Knee = BoneIndex(body, pose, Sided.Bone("j_asi_b_", n));
            leg.Ankle = BoneIndex(body, pose, Sided.Bone("j_asi_d_", n)); leg.Toe = BoneIndex(body, pose, Sided.Bone("j_asi_e_", n));
            if(leg.Thigh < 0 || leg.Knee < 0 || leg.Ankle < 0 || leg.Toe < 0 || leg.Thigh >= count || leg.Knee >= count || leg.Ankle >= count || leg.Toe >= count) return false;
        }
        if(hara < 0 || back1 < 0 || back2 < 0 || neck < 0 || head < 0 || hara >= count) return false;
        (p.Hara, p.Back1, p.Back2, p.Neck, p.Head) = (hara, back1, back2, neck, head);

        // the body at rest, side on, at size 1
        var b = new KissSide { Hara = KissFlat(pose, unit, hara), Hip = KissFlat(pose, unit, p.Legs[0].Thigh), Knee = KissFlat(pose, unit, p.Legs[0].Knee), Ankle = KissFlat(pose, unit, p.Legs[0].Ankle) };
        b.Thigh = Vector2.Distance(b.Hip, b.Knee); b.Shin = Vector2.Distance(b.Knee, b.Ankle);
        b.Aside = MathF.Abs(RestTransform(pose, p.Legs[0].Thigh).At.X) / unit;
        if(b.Thigh < 0.05f || b.Shin < 0.05f || !float.IsFinite(b.Thigh) || !float.IsFinite(b.Shin)) return false;
        p.Side = b;
        return true;
    }

    private unsafe bool ReadReach(ref LegBody p) {
        p.Reach = StanceReach.Read(p.Body, p.Pose, ref reachModel);
        var frame = p.Reach.Frame(MotionTransform.Identity, p.Unit);
        if(!frame.Valid) return false;
        p.HaraAt = frame.Model[p.Hara].Position;
        var left = frame.Model[p.Legs[0].Ankle];
        var right = frame.Model[p.Legs[1].Ankle];
        p.LeftFoot = new(left.Position, left.Rotation);
        p.RightFoot = new(right.Position, right.Rotation);
        p.Ground = -HeelsLiftModel(p.Actor);
        return true;
    }

    private static unsafe KissStance.ReachSpot SpotFor(in LegBody p, in LegAim aim) {
        if(aim.ArmsWithin > 0f)
            return new(new(aim.Right ? ReachPoint.RightHand : ReachPoint.LeftHand, aim.Goal, Radius: aim.ArmsWithin), false, false);
        // LipsOf gives the offset with the head at rest. APE wants it in the head joint's own axes.
        var offset = Vector3.Transform(aim.Lips, Quaternion.Inverse(RestTurn(p.Pose, p.Head)));
        return new(new(ReachPoint.HeadPoint, aim.Goal, offset, -aim.Facing), aim.Tiptoe, aim.Lick);
    }

    private static void ByHand(KissStance stance, in KissLegs manual) {
        stance.Choice = default;
        stance.Glide = default;
        stance.Spot = null;
        stance.From = stance.To = manual;
        stance.KissedFrame = renderFrame;
        stance.Held = false;
    }

    private KissStance? StanceFor(in LegBody p, in LegAim aim, bool kissing, KissStance? stance) {
        var actor = p.Actor;
        if(kissing && aim.Posture is { } manual) {
            if(stance == null) kissStances[actor] = stance = new KissStance();
            ByHand(stance, manual);
        } else if(kissing) {
            var spot = float.IsNaN(aim.Goal.X) ? stance?.Spot : SpotFor(p, aim);
            // The hands may have needed these legs first. Save the mouth's request for next frame,
            // never try a second posture on top of the one already drawn.
            if(stance?.DoneFrame == renderFrame) stance.Spot = spot;
            else if(spot is { } asked) stance = NewLegsForSpot(p, asked, stance);
            if(stance == null) return null;
            stance.KissedFrame = renderFrame;
            stance.Held = false;
        } else {
            // no kiss on: down on the knees, they stay down - till they've walked off
            if(!Root(actor, out var standsAt, out _, out _, nameof(KissLegsApply))) return null;
            if(stance!.KissedFrame >= renderFrame - 1 && stance.To.Kneel && stance.W > 0.5f) { stance.Held = true; stance.At = standsAt; }
            else if(stance.Held && Vector3.Distance(standsAt, stance.At) > 0.05f) stance.Held = false;
        }
        return stance;
    }

    private static ReachBounds BoundsFor(float ground, in KissStance.ReachSpot spot, float ahead) =>
        spot.Lick ? new(ground, KneeAhead: Math.Clamp(ahead + .11f, 0f, .7f), Spread: .27f, PreferredSit: 58f * MathF.PI / 180f, FromBelow: true)
            : new(ground, Rise: spot.Tiptoe ? KissTiptoe : 0f);

    private KissStance? NewLegsForSpot(in LegBody p, in KissStance.ReachSpot spot, KissStance? stance) {
        var goal = spot.Goal;
        var at = goal.Target;
        var yaw = new Vector2(at.X, at.Z).LengthSquared() > .0025f * p.Unit * p.Unit ? Math.Clamp(MathF.Atan2(at.X, at.Z), -1.22f, 1.22f) : 0f;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        var frame = p.Frame(turn);
        var target = new Vector2(Vector3.Dot(at, Vector3.Transform(Vector3.UnitZ, turn)), at.Y) / p.Unit;
        var bounds = BoundsFor(p.Ground, spot, target.X);
        Span<BackJoint> joints = stackalloc BackJoint[spot.Lick ? ApeReach.BackMoves : 0];
        if(spot.Lick) {
            // Price the lick in its own shape, with only the back free to reach. LickLean gives it its timing.
            const float degree = MathF.PI / 180f;
            for(var i = 0; i < joints.Length; i++)
                joints[i] = new(i < 3 ? KissLickSlack[i] * degree : 0f, Quaternion.CreateFromAxisAngle(Vector3.UnitX, SideLickShape(i) * degree));
        }
        var previous = stance != null && (stance.Held || stance.KissedFrame >= renderFrame - 2) ? stance.Choice : default;
        var result = Choose(frame, goal, bounds, previous, stance?.To.Miss ?? 0f, joints, out var choice);
        if(!result.Found || choice.Posture is not { } posture) return stance;
        var miss = result.Remaining.Length() / p.Unit;
        if(miss > .25f) return stance;   // (too far even on these legs: leave the old ones alone)
        if(stance == null) kissStances[p.Actor] = stance = new KissStance();
        if(previous.Posture != posture) {
            stance.Before = stance.To;
            stance.SolvedFrame = renderFrame;
        }
        stance.Spot = spot;
        stance.Choice = choice;
        stance.HaraTo = result.Hips;
        // A hold must know it will reach even while its shoulder is still on the way down.
        stance.From = stance.To = LegsOf(posture, new() {
            Spot = target, Yaw = yaw, Hinge = result.Hinge, Miss = miss, Cost = result.Cost
        });
        return stance;
    }

    private static KissLegs LegsOf(in ReachPosture posture, KissLegs aim) => aim with {
        Ok = true, Kneel = posture.Sit.HasValue, Sit = posture.Sit ?? 0f, KneeZ = posture.KneeAhead,
        Spread = posture.Spread, Drop = posture.Drop - posture.Rise
    };

    private static ReachResult Choose(in ReachFrame frame, in ReachGoal goal, in ReachBounds bounds, ReachState previous,
        float lastMiss, ReadOnlySpan<BackJoint> joints, out ReachState choice) {
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
        Span<ReachMiss> misses = stackalloc ReachMiss[1];
        // Changing posture takes the glide all the way back through standing. Even after a long drag,
        // keep the one we have if the lips or hand still get there and the knees have room.
        if(previous.Posture is { } kept && (kept.Sit == null || kept.Spread == bounds.Spread &&
            (kept.Spread > 0f || kept.KneeAhead <= MathF.Max(0f, GoalAhead(frame, goal) - .02f) + .03f))) {
            var room = goal.Point == ReachPoint.HeadPoint ? .03f : .002f;
            var trial = ApeReach.SolvePosture(frame, [goal], bounds, kept, moves, misses, previous, joints);
            if(trial.Found && trial.Remaining.Length() <= room * frame.Unit) {
                choice = previous;
                return trial;
            }
            // Contact just lost, even within Solve's six centimetres: let it look again.
            if(lastMiss <= room) previous = new(previous.LeftPole, previous.RightPole);
        }
        var result = ApeReach.Solve(frame, [goal], bounds, moves, misses, previous, joints);
        choice = result.Next;
        return result;

        static float GoalAhead(in ReachFrame frame, in ReachGoal goal) =>
            Vector3.Transform(goal.Target - frame.Root.Position, Quaternion.Conjugate(frame.Root.Rotation)).Z / frame.Unit;
    }

    private static unsafe bool GlideToSpot(ref LegBody p, KissStance stance, in ReachPosture destination, bool keep, float dt, float w) {
        if(stance.Spot is not { } spot) return false;
        var goal = spot.Goal;
        var glide = stance.Glide;
        var on = glide.Progress > 0f;
        var returning = on && (!keep || glide.Releasing || glide.Posture != destination || stance.ShownPoint != goal.Point);
        var legs = returning ? glide.Posture : destination;
        var step = dt / (legs.Sit.HasValue ? .9f : .5f);
        var all = SmoothStep(Math.Clamp(glide.Progress + (returning ? -step : step), 0f, 1f));
        var yaw = returning ? stance.YawShown : float.Lerp(stance.YawShown, stance.To.Yaw, p.Glide);
        var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * all);
        // The lean can come away while the knees stay down. Ease APE's pelvis turn with the lean
        // and give the legs the tipped hips and the original feet together.
        var hinge = returning ? stance.HingeShown : float.Lerp(stance.HingeShown, stance.To.Hinge, p.Glide);
        var pitch = legs.Sit.HasValue ? hinge * w * all : 0f;
        var tip = Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch);
        p.Reach.Tip(p.Hara, tip);
        var frame = p.Frame(facing);
        var bounds = new ReachBounds(p.Ground, Rise: legs.Rise, KneeAhead: legs.KneeAhead, Spread: legs.Spread);
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
        Span<ReachGoal> goals = stackalloc ReachGoal[1];
        goals[0] = goal;
        Span<ReachMiss> misses = stackalloc ReachMiss[1];
        // The hands can need the legs before this frame's mouth is known. Leaning and HandsBack
        // have their own timing (a lick only starts reaching near the floor).
        Span<BackJoint> fixedBack = stackalloc BackJoint[ApeReach.BackMoves];
        fixedBack.Clear();
        var result = ApeReach.Glide(frame, goals[..(keep ? 1 : 0)], bounds, destination, step, moves, misses, ref glide, fixedBack);
        if(!result.Found) return false;
        RotateSubtree(p.Body, p.Pose, p.Hara, p.HaraAt, tip, p.Touched, nameof(KissLegsApply));
        p.Reach.Put(moves[..result.MoveCount], p.Touched);
        RotateSubtree(p.Body, p.Pose, p.Hara, p.HaraAt, facing, p.Touched, nameof(KissLegsApply));

        stance.Glide = glide;
        if(!glide.Releasing) stance.ShownPoint = goal.Point;
        // While changing, the knees on screen can still belong to the old request.
        stance.To = LegsOf(glide.Posture, stance.To);
        stance.W = glide.Progress;
        p.All = SmoothStep(stance.W);
        stance.YawShown = yaw;
        stance.HingeShown = hinge;
        stance.HingeDone = pitch;
        stance.KneelShown = float.Lerp(stance.KneelShown, stance.To.Kneel ? 1f : 0f, p.Glide);
        stance.HaraShown = result.Hips;
        PlanHips(stance, stance.HaraTo, p.Glide);
        stance.HipsToGo = stance.HaraToShown - result.Hips;
        stance.Shown = true;
        return true;
    }

    private readonly record struct FootHeight(LegsDrawn Drawn, bool Measured, bool StandKnown, float StandDrop, bool WasUp);

    private FootHeight StandingHeight(in LegBody p, KissStance stance) {
        var actor = p.Actor;
        // where the legs were drawn last frame against where we left them (Customize+ & co come after us: longer legs go
        // down standing, forward bent - so the feet of a deep squat were drawn off the floor, the knees of a kneel in it)
        legMeasure.Add(actor);
        var drawnLegs = BodyFor(actor).Legs;
        var measuredNow = drawnLegs.Known(renderFrame - 1) && drawnLegs.Has(p.Legs[0].Ankle) && drawnLegs.Has(p.Legs[1].Ankle) && drawnLegs.Has(p.Legs[0].Knee) && drawnLegs.Has(p.Legs[1].Knee);
        var standKnown = legStandDrop.TryGetValue(actor, out var standDrop);
        // (standing still, as the game has them: how far down the feet are drawn so - what a squat keeps them at. Not
        // known yet: a few frames waited for it, before anything moves)
        var wasUp = stance.W <= 0f;
        if(wasUp && measuredNow) {
            var stood = 0.5f * (drawnLegs.Up(p.Legs[0].Ankle) + drawnLegs.Up(p.Legs[1].Ankle));
            if(float.IsFinite(stood) && MathF.Abs(stood) < 0.3f) {
                ByAddress.MakeRoom(legStandDrop, 64, actor);
                legStandDrop[actor] = standDrop = stood;
                standKnown = true;
            }
        }
        return new(drawnLegs, measuredNow, standKnown, standDrop, wasUp);
    }

    private static unsafe float TurnToSpot(ref LegBody p, KissStance stance, float w) {
        var body = p.Body;
        var pose = p.Pose;
        var hara = p.Hara;
        var haraAt = p.HaraAt;
        var glide = p.Glide;
        var all = p.All;
        if(!stance.Shown) { stance.YawShown = 0f; stance.HingeShown = 0f; stance.KneelShown = 0f; stance.BowShown = 0f; stance.HaraShown = haraAt; }
        stance.BowShown += ((stance.To.Kneel ? stance.To.Bow : 0f) - stance.BowShown) * glide;
        stance.YawShown += (stance.To.Yaw - stance.YawShown) * glide;
        stance.HingeShown += ((stance.To.Kneel ? MathF.Max(stance.To.Hinge, 0f) : 0f) - stance.HingeShown) * glide;
        stance.KneelShown += ((stance.To.Kneel ? 1f : 0f) - stance.KneelShown) * glide;
        var yaw = stance.YawShown;
        p.Forward = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
        var left = p.Left = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
        // turned to the spot; down on the knees: the hips tipped forward with the bow (most of the hinge is theirs - it
        // comes back up with the kiss, the legs don't)
        RotateSubtree(body, pose, hara, haraAt, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * all), p.Touched, nameof(KissLegsApply));
        stance.HingeDone = stance.HingeShown > 0.02f && w > 0f ? 0.6f * stance.HingeShown * w * all : 0f;
        if(stance.HingeDone > 0f) RotateSubtree(body, pose, hara, haraAt, Quaternion.CreateFromAxisAngle(left, stance.HingeDone), p.Touched, nameof(KissLegsApply));
        // folded forward (the crouch key, all the way down): over at the hips, the back and the neck curled on a little more -
        // whatever else is going on; the arms go with it (hung straight down, they'd be through the floor)
        if(stance.BowShown > 0.005f) {
            var folded = stance.BowShown * all;
            RotateSubtree(body, pose, hara, haraAt, Quaternion.CreateFromAxisAngle(left, folded), p.Touched, nameof(KissLegsApply));
            for(var curl = 0; curl < 3; curl++) {
                var joint = curl == 0 ? p.Back1 : curl == 1 ? p.Back2 : p.Neck;
                if(Read(pose, joint, out var curlAt, out _)) RotateSubtree(body, pose, joint, curlAt, Quaternion.CreateFromAxisAngle(left, folded * (curl == 2 ? 0.12f : 0.15f)), p.Touched, nameof(KissLegsApply));
            }
            return 1f - Math.Clamp(folded / Crouching.BowMost, 0f, 1f);
        }
        return 1f;
    }

    private readonly record struct HipPlace(Vector2 At, float Sit, float KneeZ, float HeelsDrop);

    private HipPlace HipsFor(in LegBody p, KissStance stance) {
        ref readonly var b = ref p.Side;
        var unit = p.Unit;
        // the hips: where this way of standing / kneeling has them
        // (down on the knees: the feet off the floor - a heels plugin's lift for the shoes taken back off, the knees on the
        // floor, not as high off it as the heels had them)
        var heelsDrop = stance.To.Kneel ? HeelsLiftModel(p.Actor) : 0f;
        // (down by hand, on the knees: from as low as the deepest squat has the hips - this body's own legs, its heels
        // taken off - sat back on to the heels; not down a head's height the moment the knees touch)
        var sitNow = stance.To.Sit;
        var kneeZ = stance.To.KneeZ;
        if(stance.To.Kneel && stance.To.Straight) {
            var thighNow = SideThigh(b, stance.To.Spread);
            var squatHip = SideStanding(b, Crouching.SquatDrop, 0f, 0f, out _, true) + (b.Hip - b.Hara);   // (the hip's joint, squatting as deep as it goes)
            // (...as drawn: what's put right on the knees and what was squatting, in it)
            var level = (squatHip.Y - KissKneeUp + (heelsDrop + stance.CompKneel - stance.CompSquat) / unit) / MathF.Max(thighNow, 0.05f);
            var sitFrom = Math.Clamp(MathF.Acos(Math.Clamp(level, -1f, 1f)), 0f, Crouching.KneelSitMost * MathF.PI / 180f);
            sitNow = sitFrom + (Crouching.KneelSitMost * MathF.PI / 180f - sitFrom) * Math.Clamp(stance.To.KneelT, 0f, 1f);
            // (risen on the knees: as high as the squat at that level - upright at the most)
            if(stance.To.Rise > 0f) {
                var riseHip = SideStanding(b, Crouching.SquatDrop * stance.To.Rise / Crouching.Squat, 0f, 0f, out _, true) + (b.Hip - b.Hara);
                var riseLevel = (riseHip.Y - KissKneeUp + (heelsDrop + stance.CompKneel - stance.CompSquat) / unit) / MathF.Max(thighNow, 0.05f);
                sitNow = MathF.Acos(Math.Clamp(riseLevel, -1f, 1f));
            }
            // (...and the knees as far forward as keeps the hips where the squat had them - not the body moved back as it
            // goes from squatting onto them)
            kneeZ = squatHip.X + thighNow * MathF.Sin(sitNow);
        }
        var hipsTo = stance.To.Kneel ? SideKneeling(b, kneeZ, sitNow, stance.To.Spread) : SideStanding(b, stance.To.Drop, stance.To.Lean, stance.To.Step, out _, stance.To.Straight);
        return new(hipsTo, sitNow, kneeZ, heelsDrop);
    }

    // (yours, got down by a kiss, a mouth's DPS, a grab - not by hand: how far down that is on the crouch key's own
    // wheel - as low as this, squatting, or sat back as far on the knees: the wheel takes it on from there, not from
    // standing - Crouch.cs)
    private void TellWheel(in KissSide b, KissStance stance, float sitNow) {
        float asLevel;
        if(!stance.To.Kneel) asLevel = MathF.Max(stance.To.Drop, 0f) / Crouching.SquatDrop * Crouching.Squat;
        else {
            var thighHere = SideThigh(b, stance.To.Spread);
            var lower = b.Hip.Y - (KissKneeUp + thighHere * MathF.Cos(sitNow));
            asLevel = lower / Crouching.SquatDrop * Crouching.Squat;
            // (on the knees, higher than the deepest squat: risen on them - they stay on their knees)
            if(asLevel <= Crouching.Squat) asLevel = Crouching.Risen + Math.Clamp(Crouching.Squat - asLevel, 0f, Crouching.KneelUp);
            else {
                var squatHipAt = SideStanding(b, Crouching.SquatDrop, 0f, 0f, out _, true) + (b.Hip - b.Hara);
                var from = MathF.Acos(Math.Clamp((squatHipAt.Y - KissKneeUp) / MathF.Max(thighHere, 0.05f), -1f, 1f));
                var most = Crouching.KneelSitMost * MathF.PI / 180f;
                asLevel = Crouching.Squat + Math.Clamp((sitNow - from) / MathF.Max(most - from, 0.01f), 0f, 1f) * (Crouching.Sat - Crouching.Squat);
            }
        }
        crouching.LegsAt(float.IsFinite(asLevel) ? (stance.W >= 0.5f ? Math.Clamp(asLevel, 0f, Crouching.Top) : 0f) : 0f);
    }

    private static void GlideHips(in LegBody p, KissStance stance, in HipPlace hips) {
        var glide = p.Glide;
        var haraTo = p.Forward * (hips.At.X * p.Unit) + Vector3.UnitY * (hips.At.Y * p.Unit - hips.HeelsDrop);
        stance.HaraShown += (haraTo - stance.HaraShown) * glide;
        PlanHips(stance, haraTo, glide);
    }

    private static void PlanHips(KissStance stance, Vector3 haraTo, float glide) {
        // (...and where they're going: taken as it is till a lick's reach for her has begun - a lick started on legs a kiss
        // left down plans for the hips' whole way too; then glided to as they are: a new way of kneeling worked out
        // mid-lick moves what the lick reaches for no faster than the hips go - HipsToGo)
        stance.HaraTo = haraTo;
        var glideTo = stance.Shown && stance.LickReachFrame >= 0 && stance.LickReach > 0f && stance.LickPlanFrom < renderFrame - 1;
        stance.HaraToShown = glideTo ? stance.HaraToShown + (haraTo - stance.HaraToShown) * glide : haraTo;
    }

    /// <summary>Both legs go by the same starting pose, before either foot follows the hips.</summary>
    private unsafe void LegTargets(in LegBody p, KissStance stance, in HipPlace hips) {
        var pose = p.Pose;
        var unit = p.Unit;
        var forward = p.Forward;
        var left = p.Left;
        var (_, sitNow, kneeZ, heelsDrop) = hips;
        for(var side = 0; side < 2; side++) {
            var leg = p.Legs[side];
            if(!Read(pose, leg.Thigh, out var hipNow, out _) || !Read(pose, leg.Knee, out var kneeNow, out _) || !Read(pose, leg.Ankle, out var ankleNow, out _) ||
               !Read(pose, leg.Toe, out var toeNow, out _)) continue;
            var aside = RestTransform(pose, leg.Thigh).At.X;   // (how far to its own side this leg is)
            float upper = Vector3.Distance(hipNow, kneeNow), lower = Vector3.Distance(kneeNow, ankleNow);
            var footNow = SafeNormal(toeNow - ankleNow, forward);
            if(!stance.Shown) { stance.KneeShown[side] = kneeNow; stance.AnkleShown[side] = ankleNow; stance.FootShown[side] = footNow; }
            var legs = stance.To;
            Vector3 kneeAt, ankleAt, footAt;
            if(legs.Kneel) {
                // (sat back: the knees a little apart - the other one's feet go between them; licking: spread wide, the
                // feet a little in behind them)
                var apart = legs.Spread > 0f ? MathF.CopySign(legs.Spread * unit, aside) : aside * (1f + 0.5f * Math.Clamp(sitNow / (68f * MathF.PI / 180f), 0f, 1f));
                var inward = legs.Spread > 0f ? 0.2f * apart / unit : 0f;
                kneeAt = left * apart + forward * (kneeZ * unit) + Vector3.UnitY * (KissKneeUp * unit - heelsDrop);
                var flat = MathF.Sqrt(MathF.Max(p.Side.Shin * p.Side.Shin - (KissKneeUp - KissAnkleUp) * (KissKneeUp - KissAnkleUp) - inward * inward, 0f)) * unit;
                ankleAt = kneeAt - forward * flat - left * (inward * unit) + Vector3.UnitY * ((KissAnkleUp - KissKneeUp) * unit);
                footAt = SafeNormal(-forward * 0.11f - Vector3.UnitY * 0.03f, -forward);
            } else {
                // (the foot stays where it stands - stepped in: that much further on; the knee: forward of the line from the hip to it)
                ankleAt = ankleNow + forward * (legs.Step * unit);
                // (on tiptoes: the heel up and a little forward, over the ball of the foot - the toes stay where they stand)
                var heel = legs.Drop < 0f ? -legs.Drop * unit : 0f;
                if(heel > 0f) ankleAt += Vector3.UnitY * heel + forward * (0.3f * heel);
                var hipAt = stance.HaraTo + (hipNow - p.HaraAt);
                var toAnkle = ankleAt - hipAt;
                var far = Math.Clamp(toAnkle.Length(), MathF.Abs(upper - lower) + 0.005f, (upper + lower) * 0.999f);
                var bend = MathF.Acos(Math.Clamp((upper * upper + far * far - lower * lower) / (2 * upper * far), -1f, 1f));
                var along = SafeNormal(toAnkle, -Vector3.UnitY);
                var outward = SafeNormal(forward - along * Vector3.Dot(forward, along), forward);
                kneeAt = hipAt + (along * MathF.Cos(bend) + outward * MathF.Sin(bend)) * upper;
                footAt = heel > 0f ? SafeNormal(toeNow - ankleAt, footNow) : footNow;
            }
            stance.KneeShown[side] += (kneeAt - stance.KneeShown[side]) * p.Glide;
            stance.AnkleShown[side] += (ankleAt - stance.AnkleShown[side]) * p.Glide;
            stance.FootShown[side] = SafeNormal(stance.FootShown[side] + (footAt - stance.FootShown[side]) * p.Glide, footAt);
            // (kept for after the hips have gone: where this leg's joints are to be)
            legTargets[side] = new LegTarget(Vector3.Lerp(kneeNow, stance.KneeShown[side], p.All),
                Vector3.Lerp(ankleNow, stance.AnkleShown[side], p.All), SafeNormal(Vector3.Lerp(footNow, stance.FootShown[side], p.All), footNow));
        }
    }

    private unsafe void PutLegs(in LegBody p, KissStance stance) {
        var body = p.Body;
        var pose = p.Pose;
        var haraAt = p.HaraAt;
        stance.Shown = true;
        MoveSubtree(body, pose, p.Hara, (stance.HaraShown - haraAt) * p.All, p.Touched, nameof(KissLegsApply));
        // (how far the hips have still to go: a lick's lean reaches from where they'll be - Leaning)
        stance.HipsToGo = stance.HaraToShown - (haraAt + (stance.HaraShown - haraAt) * p.All);
        for(var side = 0; side < 2; side++) {
            if(legTargets[side] is not { } target) continue;
            var leg = p.Legs[side];
            if(!Read(pose, leg.Thigh, out var hipNow, out _) || !Read(pose, leg.Knee, out var kneeNow, out _)) continue;
            var first = FromTo(kneeNow - hipNow, target.Knee - hipNow);
            if(float.IsFinite(first.W) && float.IsFinite(first.X)) RotateSubtree(body, pose, leg.Thigh, hipNow, first, p.Touched, nameof(KissLegsApply));
            if(!Read(pose, leg.Knee, out var kneeAfter, out _) || !Read(pose, leg.Ankle, out var ankleAfter, out _)) continue;
            var second = FromTo(ankleAfter - kneeAfter, target.Ankle - kneeAfter);
            if(float.IsFinite(second.W) && float.IsFinite(second.X)) RotateSubtree(body, pose, leg.Knee, kneeAfter, second, p.Touched, nameof(KissLegsApply));
            if(!Read(pose, leg.Ankle, out var ankleLast, out _) || !Read(pose, leg.Toe, out var toeLast, out _)) continue;
            var third = FromTo(toeLast - ankleLast, target.Foot);
            if(float.IsFinite(third.W) && float.IsFinite(third.X)) RotateSubtree(body, pose, leg.Ankle, ankleLast, third, p.Touched, nameof(KissLegsApply));
        }
    }

    private static unsafe void MatchDrawnHeight(in LegBody p, KissStance stance, in FootHeight feet, float dt) {
        var (drawnLegs, measuredNow, standKnown, standDrop, _) = feet;
        // put right for how it's drawn: the whole body down (or up) so that, drawn, the feet of a squat are as high as
        // they're drawn standing - and the knees of a kneel on the floor
        if(measuredNow) {
            var kneesLower = 0.5f * (drawnLegs.Up(p.Legs[0].Knee) + drawnLegs.Up(p.Legs[1].Knee));
            var feetLower = 0.5f * (drawnLegs.Up(p.Legs[0].Ankle) + drawnLegs.Up(p.Legs[1].Ankle));
            if(float.IsFinite(kneesLower) && float.IsFinite(feetLower)) {
                if(!stance.To.Kneel && stance.KneelShown < 0.05f) stance.CompSquat = standKnown ? Math.Clamp(feetLower - standDrop, -0.12f, 0.12f) : 0f;
                stance.CompKneel = Math.Clamp(kneesLower, -0.12f, 0.12f);
            }
        }
        var compSquatNow = measuredNow && standKnown && !stance.To.Kneel ? Math.Clamp(0.5f * (drawnLegs.Up(p.Legs[0].Ankle) + drawnLegs.Up(p.Legs[1].Ankle)) - standDrop, -0.12f, 0.12f) : stance.CompSquat;
        var comp = compSquatNow + (stance.CompKneel * p.All - compSquatNow) * Math.Clamp(stance.KneelShown, 0f, 1f);
        if(!float.IsFinite(comp)) comp = 0f;
        stance.CompShown += (comp - stance.CompShown) * MathF.Min(1f, dt / 0.08f);
        if(MathF.Abs(stance.CompShown) > 0.0002f) MoveSubtree(p.Body, p.Pose, p.Hara, new Vector3(0f, -stance.CompShown, 0f), p.Touched, nameof(KissLegsApply));
    }

    /// <summary>...for a lean (Leaning.cs): down by hand - the crouch key - those legs, whatever the spot. The arms go along with the body by
    /// <paramref name="hang"/>: 1, not at all - less, folded forward by hand.</summary>
    internal unsafe bool LeanLegs(nint actor, Body body, hkaPose* pose, int count, float unit, Vector3 lips, Vector3 goal, Vector3 facing, Lean lean, HashSet<int> touched, out float hang) {
        var byHand = crouching.Level(actor);
        var aim = new LegAim(true, lean.W, goal, facing, lips, Posture: byHand > 0.001f ? Crouching.Legs(byHand) : null,
            Tiptoe: lean.Tiptoe, Lick: lean.Lick, Paced: lean.Paced);
        return KissLegsApply(actor, body, pose, count, unit, aim, touched, out hang);
    }

    private const float KissLickReachTime = 0.8f;            // (how long the back's reach for her takes to ease in, getting down to lick, seconds)

    /// <summary>Ease the reach in once a frame, slow at both ends, so the back doesn't lunge as the knees land.
    /// A few frames without a spot: on from where it was. A new lick on knees left down: from the start again.</summary>
    internal static float EaseLick(KissStance down, bool fresh, float reach) {
        if(fresh) {
            if(down.DoneFrame == renderFrame) {
                down.HipsToGo += down.HaraTo - down.HaraToShown;
                down.HaraToShown = down.HaraTo;
            }
            down.LickPlanFrom = renderFrame;   // (plan for the hips' whole way next frame too: a hand's hold may have had the legs first this one)
        }
        var had = down.LickReachFrame >= 0 && !fresh ? down.LickReach : 0f;
        if(down.LickReachFrame != renderFrame) {
            reach = MathF.Min(reach, had + Math.Clamp(lastDt, 0.001f, 0.1f) / KissLickReachTime);
            down.LickReach = reach;
            down.LickReachFrame = renderFrame;
        } else reach = MathF.Min(reach, had);
        return SmoothStep(reach);
    }

    // (whose legs are posed this frame - measured, as drawn; and how far down each one's feet are drawn standing, model m)
    private readonly HashSet<nint> legMeasure = new();
    private readonly Dictionary<nint, float> legStandDrop = ByAddress.Map<float>();

    internal void BeginStances() => legMeasure.Clear();
    internal bool MeasureLegs(nint who) => legMeasure.Contains(who);
    internal void AddLegMeasures(List<nint> measured) {
        foreach(var who in legMeasure) if(!measured.Contains(who) && Presence.Has(who)) measured.Add(who);
    }

    private static readonly string[] HandsLegsBack = { "j_sebo_a", "j_sebo_b", "j_sebo_c" };

    internal Holds.Slots? StanceHands(nint who) => SelfActor() is { } me && me.Address == who ? holds.ActingNow.Hands : people.RemoteFor(who)?.Hands;

    /// <summary>Keep what the game gave us, even where it hasn't posed somebody again since we had them last.</summary>
    private unsafe bool StanceStart(Body body, hkaPose* pose, int count, bool fromStart = false) {
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            kissBefore[i] = StartOf(body, i, *bone);
        }
        if(fromStart)
            for(var i = 0; i < count; i++) {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null) *bone = kissBefore[i];
            }
        kissTouched.Clear();
        return true;
    }

    private unsafe void StanceDone(nint who, Body body, hkaPose* pose, int count) {
        if(kissTouched.Count > 0) done(who, body, pose, count, kissBefore, kissTouched);
    }

    // (the arms as they hang, kept so while the legs tip the body under them - else they swing with the hips' lean, and
    // swing back the moment something else has the legs: ArmsNote before, ArmsPutBack after)
    private readonly Quaternion[] armsWere = new Quaternion[2];
    private readonly bool[] armsHad = new bool[2];

    private unsafe void ArmsNote(Body body, hkaPose* pose, int count) {
        for(var side = 0; side < 2; side++) {
            var upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[side]));
            armsHad[side] = upper >= 0 && upper < count && Read(pose, upper, out _, out armsWere[side]);
        }
    }

    private unsafe void ArmsPutBack(Body body, hkaPose* pose, int count, float armsHang, Holds.Slots? holds = null) {
        for(var side = 0; side < 2; side++) {
            if(!armsHad[side] || (holds != null && side < holds.Length && holds[side] is { Releasing: false })) continue;
            var upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[side]));
            if(upper < 0 || upper >= count || !Read(pose, upper, out var at, out var now)) continue;
            var back = Quaternion.Normalize(armsWere[side] * Quaternion.Inverse(now));
            if(armsHang < 0.999f) back = Quaternion.Slerp(Quaternion.Identity, back.W < 0 ? Quaternion.Negate(back) : back, MathF.Max(armsHang, 0f));
            if(float.IsFinite(back.W) && float.IsFinite(back.X) && MathF.Abs(back.W) < 0.999999f) RotateSubtree(body, pose, upper, at, back, kissTouched);
        }
    }

    private readonly Dictionary<nint, int> handsBowFrame = ByAddress.Map<int>();   // (the frame each one's bow was last seen to)

    /// <summary>Whoever's bow nobody saw to this frame (their hands not posed any more - let go, and done): let out here.</summary>
    internal unsafe void HandsBowsLeft() {
        if(handsBowLast.Count == 0) { if(handsBowFrame.Count > 0) handsBowFrame.Clear(); return; }
        kissScratch.Clear();
        foreach(var who in handsBowLast.Keys) if(!handsBowFrame.TryGetValue(who, out var seen) || seen != renderFrame) kissScratch.Add(who);
        foreach(var who in kissScratch) {
            hkaPose* pose = ObjectAlive(who) ? Pose(who, out _) : null;
            if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) { handsBowLast.Remove(who); handsBow.Remove(who); handsBowFrame.Remove(who); continue; }
            var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
            if(count <= 0 || count > 4096) continue;
            HandsBowOut(who, HandBody(who), pose, count);
        }
    }

    private readonly Dictionary<nint, (Vector3 Goal, float Within, int Shoulder, float All)> handsBowLast = ByAddress.Map<(Vector3 Goal, float Within, int Shoulder, float All)>();   // (what each one last bowed to - let out by, once the hands have let go)
    internal bool BowingToHands(nint who) => handsBowLast.ContainsKey(who);

    /// <summary>The hands have let go: the bow to what they held let out over a moment (not gone in a frame - the back
    /// and the arms with it), the legs kept as they are meanwhile.</summary>
    internal unsafe void HandsBowOut(nint actor, Body body, hkaPose* pose, int count) {
        if(!handsBowLast.TryGetValue(actor, out var last)) return;
        if(handsBowFrame.TryGetValue(actor, out var seenIn) && seenIn == renderFrame) return;   // (once a frame)
        handsBowFrame[actor] = renderFrame;
        var bow = (handsBow.TryGetValue(actor, out var had) ? had : 1f) - Math.Clamp(lastDt, 0.001f, 0.1f) / 0.45f;
        var unit = KissUnit(body, pose, count);
        if(bow <= 0f || unit <= 0f || contacts.KissWeightOf(actor) != null) { handsBowLast.Remove(actor); handsBow.Remove(actor); return; }
        handsBow[actor] = bow;
        if(!StanceStart(body, pose, count)) return;
        ArmsNote(body, pose, count);
        // (the head: held up as it was while the hands held - let down to how the legs alone leave it, with the bow)
        var head = BoneIndex(body, pose, "j_kao");
        Quaternion? headWas = head >= 0 && head < count && Read(pose, head, out _, out var headTurn) ? headTurn : null;
        KissLegsApply(actor, body, pose, count, unit, default, kissTouched, out var hang);
        HandsBack(body, pose, count, last.Goal, last.Within, last.Shoulder, last.All * SmoothStep(bow), headWas, SmoothStep(bow));
        ArmsPutBack(body, pose, count, hang);
        StanceDone(actor, body, pose, count);
    }

    private readonly Dictionary<nint, float> handsBow = ByAddress.Map<float>();   // (how much of the bow to a grab each one's got: let out for a kiss, back after)
    internal float BowToHands(nint who) => handsBow.GetValueOrDefault(who, -1f);

    /// <summary>The back bent only as far as it takes to get the shoulder within reach of what the hands hold (each
    /// joint a share, none past 30 degrees - <paramref name="all"/> of that), and the head held most of the way up.</summary>
    private unsafe void HandsBack(Body body, hkaPose* pose, int count, Vector3 goal, float within, int shoulderOf, float all, Quaternion? headBefore, float headUp = 1f) {
        var head = BoneIndex(body, pose, "j_kao");
        var headWas = Quaternion.Identity;
        var hasHead = head >= 0 && head < count;
        if(hasHead && headBefore is { } given) headWas = given;
        else if(hasHead) hasHead = Read(pose, head, out _, out headWas);
        if(all > 0.001f && shoulderOf >= 0) {
            Span<float> used = stackalloc float[3];
            for(var pass = 0; pass < 4; pass++)
                for(var j = 0; j < HandsLegsBack.Length; j++) {
                    var joint = BoneIndex(body, pose, HandsLegsBack[j]);
                    if(joint < 0 || joint >= count || !Read(pose, joint, out var pivot, out _) || !Read(pose, shoulderOf, out var shoulderNow, out _)) continue;
                    var far = Vector3.Distance(shoulderNow, goal);
                    if(far <= within) { pass = 4; break; }
                    Vector3 a = shoulderNow - pivot, c = goal + (shoulderNow - goal) / far * within - pivot;
                    if(a.LengthSquared() < 1e-8f || c.LengthSquared() < 1e-8f) continue;
                    var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(c)), -1f, 1f));
                    var step = MathF.Min(angle * (pass < 3 ? 0.4f : 1f), 30f * MathF.PI / 180f * all - used[j]);
                    if(!(step > 0.0005f) || !float.IsFinite(angle) || angle < 1e-5f) continue;
                    var turn = Quaternion.Slerp(Quaternion.Identity, FromTo(a, c), step / angle);
                    if(!float.IsFinite(turn.W) || !float.IsFinite(turn.X)) continue;
                    RotateSubtree(body, pose, joint, pivot, turn, kissTouched);
                    used[j] += step;
                }
        }
        if(hasHead && kissTouched.Count > 0 && Read(pose, head, out var headAt, out var headNow)) {
            var back = Quaternion.Normalize(headWas * Quaternion.Inverse(headNow));
            var angle = 2f * MathF.Acos(Math.Clamp(MathF.Abs(back.W), 0f, 1f));
            if(angle > 0.02f && float.IsFinite(angle)) {
                // (three quarters of the way back up - never by more than 55 degrees: a neck only goes so far)
                var turn = Quaternion.Slerp(Quaternion.Identity, back.W < 0 ? Quaternion.Negate(back) : back, MathF.Min(0.75f, 55f * MathF.PI / 180f / angle) * Math.Clamp(headUp, 0f, 1f));
                if(float.IsFinite(turn.W) && float.IsFinite(turn.X)) RotateSubtree(body, pose, head, headAt, turn, kissTouched);
            }
        }
    }

    /// <summary>Where the skin point a hand's on is now, as it's drawn - not known: where it was taken hold of.</summary>
    internal unsafe Vector3 HoldSpotNow(HandHold hold) {
        if(hold.Spot.ClickedVertex >= 0 && hold.Spot.ClickedCloud is { Done: true } on && hold.Spot.ClickedVertex < on.Vertices.Count) {
            var theirPose = Pose(hold.Actor, out _);
            if(theirPose != null && theirPose->ModelInSync != 0 && Root(hold.Actor, out var theirAt, out var theirTurn, out var theirScale) &&
               skinNow.SkinPointNow(BodyFor(hold.Actor), theirPose, on, on.Vertices[hold.Spot.ClickedVertex], out var skinAt, out _))
                return theirAt + Vector3.Transform(skinAt * theirScale, theirTurn);
        }
        return hold.Part.SurfaceWorld;
    }

    /// <summary>Someone's hands on what they hold: if that's out of the arms' reach as they stand (low down, too far
    /// off), their legs take them to it - and their back bends the rest - before the arms are posed. Down on the knees,
    /// they stay down after, as after a kiss.</summary>
    internal unsafe void HandsLegs(nint actor, Body body, hkaPose* pose, Holds.Slots hands, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
        using var timing = time("hands: legs");
        if(pose->Skeleton == null || scene.InCarryPose(actor)) return;
        // (whether they crouch and kneel to a grab: each one's own setting - yours here, a pair's as they sent it)
        // (...an actor of yours, anyone posed in GPose: as their settings have it - yours, till they've their own)
        var crouches = SelfActor() is { } me && me.Address == actor ? people.Mine.GrabCrouchOn : people.RemoteFor(actor) is { } pair ? pair.Crouching.GrabCrouch
            : (scene.IsActor(actor) || Client.IsGPosing) && people.SettingsFor(actor).GrabCrouchOn;
        if(crouching.Level(actor) > 0.001f || Seated(actor) || contacts.GposeNoCrouch()) crouches = false;   // (down by hand - the crouch key: the legs are where the wheel has them, nothing worked out for a grab)
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        var neck = BoneIndex(body, pose, "j_kubi");
        if(count <= 0 || count > 4096 || neck < 0 || neck >= count || !Read(pose, neck, out var neckAt, out _)) return;
        var toModel = Quaternion.Inverse(rootTurn);
        var sum = Vector3.Zero;
        var held = 0;
        var need = false;
        var armLong = 0f;
        int reachSide = -1, firstSide = -1;   // (the shoulder of the hand that can't reach - else of the first that holds)
        var rootScaleless = KissUnit(body, pose, count);
        if(rootScaleless <= 0f) return;
        for(var side = 0; side < 2; side++) {
            var hold = hands[side];
            if(hold == null || hold.Leash || hold.Slap || hold.Releasing || hold.DpsRest || hold.Actor == 0 || hold.Actor == actor || hold.Part.SurfaceWorld == Vector3.Zero) continue;   // (resting on them in a DPS: never worth leaving it for)
            if(hold.Zone >= 0 && hold.Zone < ZoneDef.All.Length && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand) continue;   // (a hand held - walking hand in hand: not something to crouch to)
            var s = SideName[side];
            int upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), fore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), hand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) continue;
            // (where the hand's wanted: the skin point it's on - slid over the body, that's where it's been slid to - as it's drawn now)
            var spotWorld = HoldSpotNow(hold);
            var spot = Vector3.Transform(spotWorld - rootAt, toModel) / rootScale;
            if(!float.IsFinite(spot.X) || !float.IsFinite(spot.Y) || !float.IsFinite(spot.Z)) continue;
            var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            arm += 0.07f * rootScaleless;   // (to the middle of the palm)
            if(Vector3.Distance(shoulder, spot) > 0.9f * arm) { need = true; if(reachSide < 0) reachSide = upper; }
            if(firstSide < 0) firstSide = upper;
            armLong = MathF.Max(armLong, arm);
            sum += spot;
            held++;
        }
        var stance = Of(actor);
        if(!crouches) need = false;   // (off: nobody's taken down to a grab - legs that are down already (a kiss) are still put there first, below)
        if(held == 0) { HandsBowOut(actor, body, pose, count); return; }
        if(!need && stance == null) { handsBowLast.Remove(actor); return; }
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return;
        // kissing too: the legs are the kiss's - put where it has them now, before the arms are posed (so the hands land
        // from the body as it'll be), and nothing more asked of them here (licking, bobbing: theirs - Oral.cs, later in
        // the frame, so last frame's)
        var oral = contacts.OralLegWeight(actor, renderFrame - 1);
        var kiss = contacts.KissWeightOf(actor);
        if(stance != null && stance.KissedFrame >= renderFrame - 1 && (kiss != null || oral != null || contacts.KissTakesLegs(actor))) {
            if(!StanceStart(body, pose, count)) return;
            ArmsNote(body, pose, count);
            var kissHead = BoneIndex(body, pose, "j_kao");
            Quaternion? kissHeadWas = kissHead >= 0 && kissHead < count && Read(pose, kissHead, out _, out var kissHeadTurn) ? kissHeadTurn : null;
            // (as far into it as the kiss or the bob / lick is - the hips' tip eased out with it; the one kissed, knelt by the
            // kiss: not known here, all of it)
            var legsW = kiss is { } kissing ? SmoothStep(Math.Clamp(kissing, 0f, 1f)) : oral ?? 1f;
            KissLegsApply(actor, body, pose, count, unit, new(true, legsW, new Vector3(float.NaN)), kissTouched, out var kissHang);
            // (the bow to what the hands hold: let out as the kiss takes the body over - not dropped at once, and not
            // snapped back to once the kiss is done: HandsBack)
            // (as much of it as the kiss isn't on: going as the lips go in, coming back as they come away)
            var bowTo = 1f - Math.Clamp(MathF.Max(kiss ?? 0f, oral ?? 0f), 0f, 1f);
            var bowed = handsBow.TryGetValue(actor, out var bowHad) ? bowHad : 1f;
            var bowStep = Math.Clamp(lastDt, 0.001f, 0.1f) / 0.3f;
            var out_ = handsBow[actor] = bowed + Math.Clamp(bowTo - bowed, -bowStep, bowStep);
            var bowGoal = sum / held;
            var bowUp = (reachSide >= 0 ? reachSide : firstSide) is var bowShoulder and >= 0 && Read(pose, bowShoulder, out var bowShoulderAt, out _) && bowGoal.Y > bowShoulderAt.Y;
            if(crouches && out_ > 0f && held > 0 && !bowUp) {
                HandsBack(body, pose, count, sum / held, 0.9f * armLong, reachSide >= 0 ? reachSide : firstSide, SmoothStep(out_), kissHeadWas, SmoothStep(out_));   // (the head held up, too: only as much as the kiss isn't on)
                // (noted: the kiss over and the hands asking for no bow of their own, it's let out from here - not dropped
                // in a frame, the head snapping round with it)
                ByAddress.MakeRoom(handsBowLast, 64, actor);
                handsBowLast[actor] = (sum / held, 0.9f * armLong, reachSide >= 0 ? reachSide : firstSide, 1f);
            }
            ArmsPutBack(body, pose, count, kissHang);
            handsBowFrame[actor] = renderFrame;
            StanceDone(actor, body, pose, count);
            return;
        }
        if(!crouches) {
            // (off: nothing's asked of the legs for a grab - down on the knees still from a kiss, they're put there as they
            // are, here, before the arms)
            if(stance == null || !StanceStart(body, pose, count)) return;
            ArmsNote(body, pose, count);
            KissLegsApply(actor, body, pose, count, unit, default, kissTouched, out var heldHang);
            ArmsPutBack(body, pose, count, heldHang);
            StanceDone(actor, body, pose, count);
            return;
        }
        // (the shoulder brought to within nine tenths of an arm of it - and no nearer)
        var goal = sum / held;
        var within = 0.9f * armLong;
        var shoulderOf = reachSide >= 0 ? reachSide : firstSide;
        if(!StanceStart(body, pose, count)) return;
        // (the head: not hung down with the back - held up most of the way to how it was)
        var head = BoneIndex(body, pose, "j_kao");
        var headWas = Quaternion.Identity;
        var hasHead = head >= 0 && head < count && Read(pose, head, out _, out headWas);
        var asked = need || (stance != null && stance.To.Kneel);
        // (after a kiss: bowed to the hands again little by little - half a second of it)
        ByAddress.MakeRoom(handsBow, 64, actor);
        var bowBefore = handsBow.TryGetValue(actor, out var bowSeen) ? bowSeen : 1f;
        var bow = handsBow[actor] = MathF.Min(1f, (handsBow.TryGetValue(actor, out var bowWas) ? bowWas : 1f) + Math.Clamp(lastDt, 0.001f, 0.1f) / 0.5f);
        ArmsNote(body, pose, count);
        // (out of reach up high - above the shoulder: not a crouch or a bow, up on the toes - as far as that goes)
        var shoulderNow = Vector3.Zero;
        var high = shoulderOf >= 0 && Read(pose, shoulderOf, out shoulderNow, out _) && goal.Y > shoulderNow.Y;
        KissLegs? onToes = high && need ? new KissLegs { Ok = true, Drop = -Math.Clamp((Vector3.Distance(shoulderNow, goal) - within) / unit, 0f, KissTiptoe) } : null;
        var legsOn = KissLegsApply(actor, body, pose, count, unit, new(asked, 1f, goal, ArmsWithin: within, Posture: onToes,
            Right: shoulderOf == BoneIndex(body, pose, "j_ude_a_r")), kissTouched, out var hang);
        if(legsOn && asked && !high && Of(actor) is { } down) {
            var bent = SmoothStep(Math.Clamp(down.W, 0f, 1f));
            // (the head held up with the bow as it comes back, not all at once: after a kiss it had none of it - straight
            // up in a frame, it snapped round)
            HandsBack(body, pose, count, goal, within, shoulderOf, bent * SmoothStep(bow), hasHead ? headWas : null, SmoothStep(bow));
            ByAddress.MakeRoom(handsBowLast, 64, actor);
            handsBowLast[actor] = (goal, within, shoulderOf, bent);
            handsBowFrame[actor] = renderFrame;
        }
        else if(handsBowLast.TryGetValue(actor, out var letOut) && bowBefore > 0f) {
            // (no bow asked for now - but some still on from before (a kiss): let out over a moment)
            var less = bowBefore - Math.Clamp(lastDt, 0.001f, 0.1f) / 0.45f;
            if(less <= 0f) { handsBowLast.Remove(actor); handsBow.Remove(actor); }
            else {
                handsBow[actor] = less;
                HandsBack(body, pose, count, letOut.Goal, letOut.Within, letOut.Shoulder, letOut.All * SmoothStep(less), hasHead ? headWas : null, SmoothStep(less));
                handsBowFrame[actor] = renderFrame;
            }
        }
        else handsBowLast.Remove(actor);
        ArmsPutBack(body, pose, count, hang);
        StanceDone(actor, body, pose, count);
    }

    /// <summary>Turned off: nobody's held down any more, they get up for as long as the bones are still posed (Frame.cs: then it's over for all of them).
    /// Logged out: over at once.</summary>
    internal void KissStancesLetGo(LeftWhy why) {
        if(why == LeftWhy.LoggedOut) KissStancesOver();
        foreach(var stance in kissStances.Values) { stance.Held = false; stance.KissedFrame = -100; }
    }

    /// <summary>Everybody's legs are the game's: one kept on would be down again, or snap up from there, the next time bones are posed.</summary>
    internal void KissStancesOver() => kissStances.Clear();

    /// <summary>No kiss on: whoever's still down on their knees from one, kept there (and got up once they walk off).</summary>
    internal unsafe void KissStancesHold() {
        if(kissStances.Count == 0) return;
        kissScratch.Clear();
        foreach(var who in kissStances.Keys) kissScratch.Add(who);
        foreach(var who in kissScratch) KissStanceHoldOne(who);
    }

    /// <summary>One's legs kept where a kiss, a lick or a bob knelt them - once a frame (also early: before someone's mouth
    /// measures its way to them, Oral.cs).</summary>
    internal unsafe void KissStanceHoldOne(nint who) {
        {
            if(Of(who) is not { } stance) return;
            if(stance.DoneFrame == renderFrame) return;   // (kissing: done with the kiss)
            if(!ObjectAlive(who) || scene.InCarryPose(who)) { kissStances.Remove(who); return; }
            var pose = Pose(who, out _);
            if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
            var body = HandBody(who);
            var head = BoneIndex(body, pose, "j_kao");
            var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
            if(head < 0 || count <= 0 || count > 4096 || head >= count) return;
            var unit = KissUnit(body, pose, count);
            if(unit <= 0f) return;
            if(!StanceStart(body, pose, count)) return;
            var restHead = RestTransform(pose, head).Turn;
            ArmsNote(body, pose, count);
            KissLegsApply(who, body, pose, count, unit, new(false, Lips: leaning().LipsOf(who, pose, head, restHead, unit)), kissTouched, out var hang);
            ArmsPutBack(body, pose, count, hang, StanceHands(who));
            StanceDone(who, body, pose, count);
        }
    }

    // ---- legs down by hand (Crouch.cs)

    /// <summary>Somebody's legs put as far down as the wheel, a pair or their panel has them.</summary>
    /// <param name="fromStart">(Before the hands) every bone put back as the game had it first - a pose the
    /// game didn't pose again (paused GPose) is last frame's crouch and hands, else, and the hands would start from those.</param>
    internal unsafe void LegsByHand(nint who, float level, bool fromStart) {
        if(scene.InCarryPose(who)) return;
        if(Of(who) is { } stance && stance.DoneFrame == renderFrame) {
            // (the legs were put where they are already this frame - under a kiss, a grab: where the wheel has them, for the next)
            if(level > 0.001f) ByHand(stance, Crouching.Legs(level));
            return;
        }
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(who);
        var head = BoneIndex(body, pose, "j_kao");
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(head < 0 || count <= 0 || count > 4096 || head >= count) return;
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return;
        if(!StanceStart(body, pose, count, fromStart)) return;
        ArmsNote(body, pose, count);
        // (debug logging on: your left leg - as the game had it, as wanted, as left - written down now and then)
        var crouchLog = LoggingOn && level > 0.001f && SelfActor() is { } meLogging && meLogging.Address == who && clock.Elapsed.TotalSeconds - crouchLoggedAt > 1.0;
        Vector3 ankleGame = default, toeGame = default;
        if(crouchLog) { Read(pose, BoneIndex(body, pose, "j_asi_d_l"), out ankleGame, out _); Read(pose, BoneIndex(body, pose, "j_asi_e_l"), out toeGame, out _); }
        var lips = leaning().LipsOf(who, pose, head, RestTransform(pose, head).Turn, unit);
        KissLegsApply(who, body, pose, count, unit, new(true, Lips: lips, Posture: Crouching.Legs(level)), kissTouched, out var hang);
        LegsShifted(who, body, pose, level);
        if(crouchLog && legTargets[0] is { } wanted) { crouchLoggedAt = clock.Elapsed.TotalSeconds; CrouchLog(who, body, pose, level, ankleGame, toeGame, wanted); }
        ArmsPutBack(body, pose, count, hang, StanceHands(who));
        StanceDone(who, body, pose, count);
        if(fromStart) LegsPosed(who);
    }

    /// <summary>(Before the hands) their legs are put: told with which bones that moved - the hands start from those as they are now.</summary>
    internal void LegsPosed(nint who, bool more = false) => crouching.NotePosed(who, BodyFor(who).KissPosedFrame == renderFrame ? kissTouched : null, more);

    private unsafe void LegsShifted(nint who, Body body, hkaPose* pose, float level) {
        if(level <= 0.001f) { crouching.NotShifted(who); return; }
        Span<hkQsTransformf> befores = stackalloc hkQsTransformf[Crouching.ShiftBones.Length], afters = stackalloc hkQsTransformf[Crouching.ShiftBones.Length];
        for(var k = 0; k < Crouching.ShiftBones.Length; k++) {
            var index = BoneIndex(body, pose, Crouching.ShiftBones[k]);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || !kissBefore.TryGetValue(index, out var before)) { crouching.NotShifted(who); return; }
            befores[k] = before;
            afters[k] = *bone;
        }
        crouching.Shifted(who, befores, afters);
    }

    private double crouchLoggedAt;

    /// <summary>(Debug logging on) your left leg crouched: where the game had the ankle and the toes, where the legs wanted
    /// the knee and the ankle, where they ended up - and, last frame, where they were left against where they were drawn
    /// (Customize+ & co after us). Model space, mm.</summary>
    private unsafe void CrouchLog(nint who, Body body, hkaPose* pose, float level, Vector3 ankleGame, Vector3 toeGame, LegTarget wanted) {
        int hip = BoneIndex(body, pose, "j_asi_a_l"), knee = BoneIndex(body, pose, "j_asi_b_l"), ankle = BoneIndex(body, pose, "j_asi_d_l"), toe = BoneIndex(body, pose, "j_asi_e_l");
        if(!Read(pose, hip, out var hipAt, out _) || !Read(pose, knee, out var kneeAt, out _) || !Read(pose, ankle, out var ankleAt, out _) || !Read(pose, toe, out var toeAt, out _)) return;
        var legs = Crouching.Legs(level);
        var line = new System.Text.StringBuilder(FormattableString.Invariant($"level {level:0.00} {(legs.Kneel ? "on the knees" : "squatting")} (drop {legs.Drop:0.000}), heels lift {HeelsLiftModel(who) * 1000f:0} mm"));
        if(scene.Stances.Of(who) is { } st)
            line.Append(FormattableString.Invariant($", put right for how it's drawn: down {st.CompShown * 1000f:0.0} mm (squat {st.CompSquat * 1000f:0.0}, knees {st.CompKneel * 1000f:0.0}; standing the feet are drawn {(legStandDrop.TryGetValue(who, out var sd) ? sd * 1000f : float.NaN):0.0})"));
        line.Append(" | left leg: hip ").Append(Mm(hipAt)).Append(" knee ").Append(Mm(kneeAt)).Append(" (wanted ").Append(Mm(wanted.Knee)).Append(')')
            .Append(" ankle ").Append(Mm(ankleAt)).Append(" (wanted ").Append(Mm(wanted.Ankle)).Append(", the game's ").Append(Mm(ankleGame)).Append(')')
            .Append(" toes ").Append(Mm(toeAt)).Append(" (the game's ").Append(Mm(toeGame)).Append(')');
        var measured = BodyFor(who).Legs;
        if(measured.Has(ankle) && measured.Has(toe) && measured.Has(knee)) {
            line.Append(" | last frame, left by us -> drawn: ankle ").Append(Mm(measured.LeftAt(ankle))).Append(" -> ").Append(Mm(measured.DrawnAt(ankle)))
                .Append(", toes ").Append(Mm(measured.LeftAt(toe))).Append(" -> ").Append(Mm(measured.DrawnAt(toe)))
                .Append(", knee ").Append(Mm(measured.LeftAt(knee))).Append(" -> ").Append(Mm(measured.DrawnAt(knee)));
        }
        else line.Append(" | as drawn: not measured yet");
        Log.Trace("crouch", line.ToString());
    }

    // (a heels plugin's lift taken off a body on its knees - only as much as shoes lift one: more is someone put up on
    // something on purpose (SimpleHeels' own offset onto a bed, a ledge) - left as it is)
    private const float HeelsDropMost = 0.2f;

    /// <summary>How high a body's drawn above where it stands, in its own (model) size - a heels plugin's lift for its shoes;
    /// none while you're lined up for a DPS or swimming (that's what's moved you), none past HeelsDropMost.</summary>
    internal unsafe float HeelsLiftModel(nint actor) {
        if(actor == 0 || !Root(actor, out _, out _, out var scale)) return 0f;
        var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor;
        if(obj->DrawObject == null) return 0f;
        if(SelfActor() is { } me && me.Address == actor && people.Lifted()) return 0f;
        var lift = obj->DrawObject->Object.Position.Y - obj->Position.Y;
        if(!float.IsFinite(lift) || lift <= 0.002f || lift > HeelsDropMost) return 0f;
        return lift / MathF.Max(scale.Y, 0.05f);
    }
}
