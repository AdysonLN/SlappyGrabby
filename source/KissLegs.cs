using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using ApeReach = Ape.Posing.BodyReach;

namespace GrabbySlappy;

// The stance and the lean use the same heights and joint angles.
internal static class KissShape {
    internal struct KissLegs {
        public bool Ok, Kneel;
        public float Drop, Sit, KneeZ, Hinge, Miss;               // (lengths: of the body's size 1; Drop below 0: up on tiptoes by that much)
        public float Spread;                                      // (licking: each knee this far out to its side - size 1; 0: as ever)
        public float Bow;                                         // (down by hand, past sat on the heels: folded forward over the knees - radians at the hips)
        public float Rise;                                        // (down by hand, on the knees, risen: the hips as high as a squat at this level of the wheel - 0: not)
        public float KneelT;                                      // (down by hand, on the knees: how far from as low as the squat had them to sat on the heels, 0..1)
        public bool Straight;                                     // (down by hand: the hips straight down over where they stand - squatting, not moved back as a kiss's bent knees have them; on the knees, the knees put forward of them as far as that takes)
        public float Yaw;                                         // (which way the body's turned for it)
    }

    internal const float KissKneeUp = 0.055f;   // (a knee joint above the floor it rests on)

    internal const float KissTiptoe = 0.055f;   // (heels off the floor: the body that much higher, at size 1)

    // As in the lick animation, in degrees against the joint below. The face stays tipped up,
    // so only the three joints of the back have room to reach, the bottom one most.
    internal static ReadOnlySpan<float> KissLickAngles => [14f, -16f, 19f, -16f, -46f];
    internal static ReadOnlySpan<float> KissLickSlack => [25f, 5f, 5f, 0f, 0f];
}

/// <summary>What APE turned to bring the hips level on both knees, and the back the other way. Kept for the moments
/// a kneel can't be worked out: there the hips are only put somewhere, and would tilt again in one frame.</summary>
internal readonly record struct HipsLevel(Quaternion Hips, ReachMove Waist, ReachMove Back, ReachMove Chest) {
    internal static HipsLevel Of(ReadOnlySpan<ReachMove> moves) =>
        moves.Length == ApeReach.LegMoves + 3 ? new(moves[0].Rotation, moves[^3], moves[^2], moves[^1]) : default;

    /// <summary>The hips here on these feet, this much of it still in them.</summary>
    internal ReachResult PlaceHips(in StanceReach reach, int hara, in ReachFrame frame, Vector3 hips, float share, Span<ReachMove> moves, in ReachState pins) {
        if(Hips == default || share <= 0f) return ApeReach.PlaceHips(frame, hips, moves, pins);
        var roll = Quaternion.Slerp(Quaternion.Identity, Hips, share);
        reach.Tip(hara, roll);
        var result = ApeReach.PlaceHips(frame, hips, moves, pins);
        reach.Tip(hara, Quaternion.Conjugate(roll));
        if(!result.Found) return result;
        moves[0] = moves[0] with { Rotation = roll };
        var next = result.MoveCount;
        foreach(var turn in (ReadOnlySpan<ReachMove>)[Waist, Back, Chest]) moves[next++] = turn with { Rotation = Quaternion.Slerp(Quaternion.Identity, turn.Rotation, share) };
        return result with { MoveCount = next };
    }
}

/// <summary>How someone's legs are for kissing, kept from one kiss to the next: down on the knees, they stay down
/// after a kiss (till they walk off), as long as the next spot can be reached from there.</summary>
internal sealed class KissStance {
    /// <param name="Other">The other hand's goal, when both ask for something. Each has its own shoulder, spot and arm.</param>
    internal readonly record struct ReachSpot(ReachGoal Goal, bool Tiptoe, bool Lick, ReachState Shared = default, ReachGoal? Other = null);
    internal ReachSpot? Spot;
    internal ReachState Choice;
    internal ReachPoint? Contact;
    internal ReachGlide Glide;
    internal ReachState Pins;
    internal (float Weight, float Hinge, Vector3 Hips, FootTarget Left, FootTarget Right, HipsLevel Level) Knelt;
    internal HipsLevel Level;
    internal bool Running;
    internal float DropShown, SeatShown, Transfer, Takeover;
    internal bool RisingFromKneel;
    internal bool KneelPath => To.Kneel || Transfer > 0f || RisingFromKneel;
    public KissLegs To;
    public float W;                // (how far into any of it - 0: as the game has the legs)
    public bool Held;              // (no kiss on, still down on the knees)
    public Vector3 At;             // (where they were when the kiss ended: walked off from there, they get up)
    public int KissedFrame = -1, DoneFrame = -1;
    // (put right for how the legs are really drawn - Customize+ & co after us: the body this much lower (model, m) -
    // as shown, eased; as measured squatting (kept once on the knees) and on the knees; frames waited, standing, to measure)
    public float CompShown, CompSquat, CompKneel;
    public int Waited;
    public float? StandDrop;       // (how far down the feet are drawn standing, as it was when these legs were handed to a copy or back)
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
}

// APE chooses how to stand or kneel to reach a spot. The legs can stay down after the mouth or the hands have let go.
internal sealed class Stances(Dictionary<nint, KissStance> kept, Scene scene, Crouching crouching, Holds holds, SkinNow skinNow,
    Stances.People people, Stances.Contacts contacts, Leaning.Posed done, Func<string, PerfScope> time) {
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
        if(Take(from) is not { } stance) return;
        kissStances[to] = stance;
        // (kept with the legs too: what's known by a copy's address goes with the copy, before they're handed back)
        if(legStandDrop.Remove(from, out var drop)) stance.StandDrop = drop;
        if(stance.StandDrop is { } stood) legStandDrop[to] = stood;
        else legStandDrop.Remove(to);
        kissMoves.Remove(from);
        kissMoves.Remove(to);
        if(stance.Held && Root(to, out var at, out _, out _)) stance.At = at;
    }

    /// <summary>A lean on something takes over where the crouch left them.</summary>
    internal KissStance? Take(nint who) => kissStances.Remove(who, out var stance) ? stance : null;

    internal bool WalkedOff(nint who) => kissMoves.TryGetValue(who, out var move) && move.Moved > 0 && move.Moved >= renderFrame - 2;

    /// <summary>What each hand asks of the body, in its own axes: its shoulder that near its own spot. None: nothing.</summary>
    private readonly record struct HandsReach(ReachGoal? Left, ReachGoal? Right) {
        internal bool None => Left == null && Right == null;
        internal HandsReach With(int side, ReachGoal? goal) => side == 0 ? this with { Left = goal } : this with { Right = goal };
        internal ReadOnlySpan<ReachGoal> Put(Span<ReachGoal> into) {
            var n = 0;
            if(Left is { } left) into[n++] = left;
            if(Right is { } right) into[n++] = right;
            return into[..n];
        }
    }

    /// <summary>What the legs are asked for, in the body's own axes. By default, keep or let out the last stance.</summary>
    /// <param name="Goal">Where the lips go. NaN: still the last spot.</param>
    /// <param name="Hands">What the hands hold instead: each one's shoulder must get within its arm's reach of that.</param>
    /// <param name="Posture">Just these legs, nothing worked out: down by hand, or up on the toes to a hold.</param>
    private readonly record struct LegAim(bool Asked, float W = 0f, Vector3 Goal = default, Vector3 Facing = default, Vector3 Lips = default,
        HandsReach Hands = default, KissLegs? Posture = null, bool Tiptoe = false, bool Lick = false, bool Paced = false,
        ReachState Shared = default);

    private struct LegBones {
        public int Thigh, Knee, Ankle, Toe;
        public float HipY, ThighLength;
    }

    private (Vector3 Knee, Vector3 Ankle)? wantedLeft;
    private MotionTransform[] reachModel = [];

    /// <summary>One body this frame. The feet come from the pose, before the hips move.</summary>
    private unsafe ref struct LegBody {
        public nint Actor;
        public Body Body;
        public hkaPose* Pose;
        public HashSet<int> Touched;
        public Span<LegBones> Legs;
        public int Hara, Back1, Back2, Neck, Head;
        public float Unit, All, Glide;
        public Vector3 HaraAt;
        public StanceReach Reach;
        public FootTarget LeftFoot, RightFoot;
        public float Ground;

        // The spots and pins are already in the actor's axes. Give APE the body facing the spot
        // in that space, turning about n_hara. Only the feet stay where the animation put them.
        public readonly ReachFrame Frame(Quaternion yaw, float drop = 0f) {
            var frame = Reach.Frame(new(HaraAt - Vector3.Transform(HaraAt, yaw), yaw, Vector3.One), Unit, LeftFoot, RightFoot);
            if(drop <= 0f) return frame;
            // In a squat the knees go ahead of the body even when the toes point in.
            // Give up the animated bend over the same first twelve centimetres as APE.
            var share = SmoothStep(MathF.Min(drop / .12f, 1f));
            return frame with { Left = Ahead(frame, Legs[0], frame.Left, share), Right = Ahead(frame, Legs[1], frame.Right, share) };
        }

        private static FootTarget? Ahead(in ReachFrame frame, LegBones leg, FootTarget? foot, float share) {
            if(foot is not { } pin) return null;
            var hip = frame.Model[leg.Thigh].Position;
            var axis = SafeNormal(frame.Model[leg.Ankle].Position - hip, -Vector3.UnitY);
            var bend = frame.Model[leg.Knee].Position - hip;
            bend -= axis * Vector3.Dot(bend, axis);
            var was = SafeNormal(bend + Vector3.UnitZ * (.012f * frame.Unit), Vector3.UnitZ);
            var pole = Vector3.Lerp(was, Vector3.UnitZ, share);
            return pin with { Pole = Vector3.Transform(pole, frame.Root.Rotation) };
        }
    }

    /// <summary>The body turned to the spot, lowered or down on the knees, eased from how it was for the
    /// last spot. False: out of reach whatever they do, and nothing of the legs' to keep up (nothing touched).</summary>
    /// <param name="armsHang">How much of the arms' hang to give back to them: less, folded forward by hand.</param>
    private unsafe bool KissLegsApply(nint actor, Body body, hkaPose* pose, int count, float unit, in LegAim aim, HashSet<int> touched, out float armsHang) {
        wantedLeft = null;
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

        // A reach starts at the animation. Let a prescription go there first.
        if(kissing && aim.Posture == null && stance is { W: > 0f, Choice.Posture: null } && crouching.Level(actor) <= .001f)
            kissing = false;
        Span<LegBones> legs = stackalloc LegBones[2];
        var p = new LegBody { Actor = actor, Body = body, Pose = pose, Unit = unit, Touched = touched, Legs = legs };
        if(!FindBones(ref p, count) || stance?.DoneFrame != renderFrame && !ReadReach(ref p)) return kissing;
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        stance = StanceFor(p, aim, kissing, stance);
        if(stance == null) return false;
        if(stance.DoneFrame == renderFrame) {
            armsHang = Hang(stance.BowShown * SmoothStep(stance.W));
            return true;
        }
        stance.DoneFrame = renderFrame;

        var feet = StandingHeight(p, stance);
        var keep = !stance.Running && (kissing || stance.Held || crouching.Level(actor) > 0.001f);
        if(feet.WasUp && !feet.StandKnown && stance.Waited < 8 && keep) { stance.Waited++; return true; }
        p.Glide = 1f - MathF.Exp(-dt * 3f);
        if(stance.Choice.Posture is { } destination) {
            if(!keep && stance.Glide.Progress == 0f) { kissStances.Remove(actor); return false; }
            if(!GlideToSpot(ref p, stance, WithKnees(destination), keep, dt, Math.Clamp(aim.W, 0f, 1f))) {
                // A running foot can be too high to put the knee down. The failed glide
                // tipped only the trial pose. Start again from the animation, on the same clock.
                if(!stance.Glide.Posture.Sit.HasValue || !ReadReach(ref p)) return kissing;
                if(!keep) {
                    stance.Choice = default;
                    stance.Glide = default;
                    stance.Running = stance.RisingFromKneel = true;
                } else if(!StayKnelt(ref p, stance)) return kissing;
            }
            if(stance.W <= 0f && !keep) { kissStances.Remove(actor); return false; }
        }
        if(stance.Choice.Posture == null) {
            var duration = stance.KneelPath ? KneelTime : SquatTime;
            stance.W = Math.Clamp(stance.W + (keep ? dt : -dt) / duration, 0f, 1f);
            if(stance.W <= 0f) { kissStances.Remove(actor); return false; }
            p.All = SmoothStep(stance.W);
            var paced = aim.Paced || aim.Lick || contacts.OralLegWeight(actor, renderFrame - 1) != null;
            if(!Prescribed(ref p, stance, keep, dt, paced, out armsHang)) return kissing;
            if(LoggingOn && Read(pose, legs[0].Knee, out var knee, out _) && Read(pose, legs[0].Ankle, out var ankle, out _))
                wantedLeft = (knee, ankle);
        }
        if((stance.Choice.Posture != null || stance.Running && stance.Spot != null) && SelfActor() is { } me && me.Address == actor)
            TellWheel(p, stance);
        if(!stance.Running && (stance.To.Kneel || stance.Transfer > 0f))
            stance.Knelt = (p.All, stance.HingeDone, stance.HaraShown, Foot(p, legs[0]), Foot(p, legs[1]), stance.Level);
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

    private static unsafe bool FindBones(ref LegBody p, int count) {
        var body = p.Body;
        var pose = p.Pose;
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
        return true;
    }

    private unsafe bool ReadReach(ref LegBody p, StanceReach? trial = null) {
        p.Reach = trial ?? StanceReach.Read(p.Body, p.Pose, ref reachModel);
        var frame = p.Reach.Frame(MotionTransform.Identity, p.Unit);
        if(!frame.Valid) return false;
        p.HaraAt = frame.Model[p.Hara].Position;
        // The wheel takes over without the kiss's pelvic tilt.
        foreach(ref var leg in p.Legs) {
            var hip = frame.Model[leg.Thigh].Position;
            var knee = frame.Model[leg.Knee].Position;
            leg.HipY = hip.Y;
            leg.ThighLength = Vector3.Distance(hip, knee);
            var shin = Vector3.Distance(knee, frame.Model[leg.Ankle].Position);
            if(leg.ThighLength < .05f * p.Unit || shin < .05f * p.Unit || !float.IsFinite(leg.ThighLength + shin)) return false;
        }
        var left = frame.Model[p.Legs[0].Ankle];
        var right = frame.Model[p.Legs[1].Ankle];
        p.LeftFoot = new(left.Position, left.Rotation);
        p.RightFoot = new(right.Position, right.Rotation);
        p.Ground = -HeelsLiftModel(p.Actor);
        return true;
    }

    private static unsafe KissStance.ReachSpot SpotFor(in LegBody p, in LegAim aim) {
        if((aim.Hands.Left ?? aim.Hands.Right) is { } hand)
            return new(hand, false, false, Other: aim.Hands.Left == null ? null : aim.Hands.Right);
        // LipsOf gives the offset with the head at rest. APE wants it in the head joint's own axes.
        var offset = Vector3.Transform(aim.Lips, Quaternion.Inverse(RestTurn(p.Pose, p.Head)));
        return new(new(ReachPoint.HeadPoint, aim.Goal, offset, -aim.Facing), aim.Tiptoe, aim.Lick, aim.Shared);
    }

    private static void ByHand(KissStance stance, in KissLegs manual) {
        // Running out of a kneel, the hips are on no path of the wheel's. Up first, then down again.
        if(stance.Running) return;
        if(stance.Choice.Posture != null) {
            // Keep the glide that's on screen. Its knees may still be on the way to the floor,
            // or on the way back from a different spot than the one last asked for.
            var was = stance.Glide.Posture;
            stance.Transfer = was.Sit.HasValue ? stance.Glide.Progress : 0f;
            stance.DropShown = was.Sit.HasValue ? MathF.Max(0f, WheelDrop(manual)) : was.Drop - was.Rise;
            stance.SeatShown = manual.KneelT;
            stance.Takeover = 0f;
            stance.Choice = default;
            if(!was.Sit.HasValue && was.Drop == 0f) stance.Glide = default;
        } else if(stance.Glide.Progress == 0f && stance.To.Straight && manual.Straight && stance.KneelPath != manual.Kneel && stance.W < 1f) {
            // Keep the squat where it is when the wheel crosses the last notch on the feet.
            stance.W = manual.Kneel ? SquatPart * stance.W : MathF.Min(1f, stance.W / SquatPart);
        }
        stance.RisingFromKneel = false;
        stance.Running = false;
        stance.Spot = null;
        stance.To = manual;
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
            // (nor on the way out of a kneel into a squat: only knees that were asked for stay down)
            if(stance!.Choice.Posture is { Sit: not null } && stance.KissedFrame >= renderFrame - 1 && stance.To.Kneel && stance.W > .5f) {
                stance.Held = true;
                stance.At = standsAt;
            }
            else if(stance.Held && Vector3.Distance(standsAt, stance.At) > 0.05f) stance.Held = false;
        }
        return stance;
    }

    private static ReachBounds BoundsFor(float ground, in KissStance.ReachSpot spot, float ahead) =>
        spot.Lick ? new(ground, KneeAhead: Math.Clamp(ahead + .11f, 0f, .7f), Spread: .27f, PreferredSit: 58f * MathF.PI / 180f, FromBelow: true, LevelHips: LevelHips)
            : new(ground, Rise: spot.Tiptoe ? KissTiptoe : 0f, LevelHips: LevelHips);

    // Both mouths are tried on the same pair of poses until the meeting is settled.
    internal sealed class KissTrial(Stances stances) {
        private MotionTransform[] model = [];
        private readonly LegBones[] legs = new LegBones[2];
        private StanceReach copy;
        private MotionTransform root;
        private float unit, ground;
        private Vector3 hips, offset;
        private FootTarget left, right;
        private bool allowed;

        internal unsafe bool Take(nint actor, MotionTransform at, Vector3 lips, bool mayBend) {
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
            var body = HandBody(actor);
            var count = pose->Skeleton->Bones.Length;
            unit = KissUnit(body, pose, count);
            var p = new LegBody { Actor = actor, Body = body, Pose = pose, Unit = unit, Legs = legs };
            copy = StanceReach.Trial(body, pose, ref model);
            if(unit <= 0f || !copy.Frame(MotionTransform.Identity, unit).ValidFor(ReachPoint.HeadPoint) ||
               !FindBones(ref p, count) || !stances.ReadReach(ref p, copy)) return false;
            offset = SpotFor(p, new(true, Lips: lips)).Goal.Offset;
            (root, ground, hips, left, right, allowed) = (at, p.Ground, p.HaraAt, p.LeftFoot, p.RightFoot, mayBend);
            return true;
        }

        internal ReachResult Try(Vector3 meet, Vector3 faces, bool tiptoe, out Vector3 shortBy) {
            var inverse = Quaternion.Inverse(root.Rotation);
            var at = Vector3.Transform(meet - root.Position, inverse) / root.Scale;
            var goal = new ReachGoal(ReachPoint.HeadPoint, at, offset, Vector3.Transform(faces, inverse));
            var spot = new KissStance.ReachSpot(goal, tiptoe, false);
            var p = new LegBody { Reach = copy, Unit = unit, Ground = ground, HaraAt = hips, Legs = legs, LeftFoot = left, RightFoot = right };
            var frame = ForSpot(p, spot, allowed, out var bounds, out _);
            var result = Choose(frame, spot, bounds, default, false, [], out _, out _);
            shortBy = Vector3.Transform(result.Remaining * root.Scale, root.Rotation);
            return result.Remaining.Length() <= .25f * unit ? result : default;
        }
    }

    private static ReachFrame ForSpot(in LegBody p, in KissStance.ReachSpot spot, bool legs, out ReachBounds bounds, out float yaw) {
        // (both hands: turned between their spots)
        var at = spot.Other is { } other ? (spot.Goal.Target + other.Target) * .5f : spot.Goal.Target;
        yaw = legs && new Vector2(at.X, at.Z).LengthSquared() > .0025f * p.Unit * p.Unit ? Math.Clamp(MathF.Atan2(at.X, at.Z), -1.22f, 1.22f) : 0f;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        var ahead = Vector3.Dot(at, Vector3.Transform(Vector3.UnitZ, turn)) / p.Unit;
        bounds = legs ? BoundsFor(p.Ground, spot, ahead) : new(p.Ground, Drop: 0f, Sit: null);
        // Price clearance with the knees forward. Only the glide eases them there.
        return p.Frame(turn, bounds.Drop);
    }

    private KissStance? NewLegsForSpot(in LegBody p, in KissStance.ReachSpot spot, KissStance? stance) {
        var goal = spot.Goal;
        var frame = ForSpot(p, spot, true, out var bounds, out var yaw);
        Span<BackJoint> joints = stackalloc BackJoint[spot.Lick ? ApeReach.BackMoves : 0];
        if(spot.Lick) {
            // Price the lick in its own shape, with only the back free to reach. LickLean gives it its timing.
            const float degree = MathF.PI / 180f;
            for(var i = 0; i < joints.Length; i++)
                joints[i] = new(KissLickSlack[i] * degree, Quaternion.CreateFromAxisAngle(Vector3.UnitX, KissLickAngles[i] * degree));
        }
        var previous = stance != null && (stance.Held || stance.KissedFrame >= renderFrame - 2) ? stance.Choice : default;
        var touching = previous.Posture != null && stance is { Held: false } && stance.Contact == goal.Point;
        var result = Choose(frame, spot, bounds, previous, touching, joints, out var choice, out var nearest);
        if(!result.Found || choice.Posture is not { } posture) return stance;
        var miss = result.Remaining.Length() / p.Unit;
        if(nearest > .25f * p.Unit && spot.Shared.Posture == null) {
            if(stance != null) stance.Contact = null;
            return stance;   // (too far even on these legs: leave the old ones alone)
        }
        if(stance == null) kissStances[p.Actor] = stance = new KissStance();
        if(previous.Posture != posture) {
            stance.Before = stance.To;
            stance.SolvedFrame = renderFrame;
        }
        stance.Spot = spot;
        stance.Choice = choice;
        stance.Contact = miss <= ContactRoom(goal.Point, touching && previous.Posture == posture) ? goal.Point : null;
        stance.HaraTo = result.Hips;
        // A hold must know it will reach even while its shoulder is still on the way down.
        stance.To = LegsOf(posture, new() { Yaw = yaw, Hinge = result.Hinge, Miss = miss });
        return stance;
    }

    // One hip a little lower had one knee go far out to the side, looking for the height. Give APE the distance
    // between the knees instead: hip width upright, wider sat back, and a lick's as wide as it spreads them.
    // It follows from the posture alone, so a kept one keeps it whatever the idle does.
    internal static float KneeWidth(float sit, float spread) =>
        spread > 0f ? 2f * spread : float.Lerp(.185f, .265f, Math.Clamp(sit / MostSit, 0f, 1f));

    // An idle with its weight on one leg tilts the hips, and upright one knee went up to 23 cm ahead of the other.
    // The knees carry both sides alike.
    internal const float LevelHips = 1f;

    private static ReachPosture WithKnees(in ReachPosture posture) =>
        posture.Sit is { } sit ? posture with { KneeWidth = KneeWidth(sit, posture.Spread), LevelHips = LevelHips } : posture;

    private static KissLegs LegsOf(in ReachPosture posture, KissLegs aim) => aim with {
        Ok = true, Kneel = posture.Sit.HasValue, Sit = posture.Sit ?? 0f, KneeZ = posture.KneeAhead,
        Spread = posture.Spread, Drop = posture.Drop - posture.Rise
    };

    // Take contact at APE's distance. Once there, give the idle two centimetres of sway.
    private const float SwayRoom = .02f;
    private static float ContactRoom(ReachPoint point, bool touching) =>
        (point == ReachPoint.HeadPoint ? .03f : .002f) + (touching ? SwayRoom : 0f);

    /// <summary>Remaining of what's given back is the hand's that's left the further off. <paramref name="nearest"/>: how far off the other is.</summary>
    private static ReachResult Choose(in ReachFrame frame, in KissStance.ReachSpot spot, in ReachBounds bounds, ReachState previous,
        bool touching, ReadOnlySpan<BackJoint> joints, out ReachState choice, out float nearest) {
        var (goal, shared) = (spot.Goal, spot.Shared);
        Span<ReachGoal> goals = stackalloc ReachGoal[2];
        goals[0] = goal;
        if(spot.Other is { } other) goals[1] = other; else goals = goals[..1];
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
        Span<ReachMiss> misses = stackalloc ReachMiss[2];
        // Follow the animation in the chosen stance. A fresh choice here could undo the other mouth's share.
        if(shared.Posture is { } together) {
            choice = shared;
            return Furthest(ApeReach.SolvePosture(frame, goals, bounds, WithKnees(together), moves, misses, shared), misses[..goals.Length], out nearest);
        }
        ReachResult trial = default;
        var (search, trialNearest) = (previous, 0f);
        // Changing posture takes the glide all the way back through standing. Even after a long drag,
        // keep the one we have if the lips or hand still get there and the knees have room.
        if(previous.Posture is { } kept && (kept.Sit == null || kept.Spread == bounds.Spread &&
            (kept.Spread > 0f || kept.KneeAhead <= MathF.Max(0f, GoalAhead(frame, goals) - .02f) + .03f))) {
            // A lick's knee limit follows the spot. Allow Solve's six centimetres of sway
            // for the knees already on the floor, without moving the limit for a new kneel.
            var trialBounds = kept.Spread > 0f && kept.KneeAhead <= bounds.KneeAhead + .06f
                ? bounds with { KneeAhead = kept.KneeAhead } : bounds;
            trial = Furthest(ApeReach.SolvePosture(frame, goals, trialBounds, WithKnees(kept), moves, misses, previous, joints), misses[..goals.Length], out trialNearest);
            nearest = trialNearest;
            if(trial.Found && trial.Remaining.Length() <= ContactRoom(goal.Point, touching) * frame.Unit) {
                choice = previous;
                return trial;
            }
            // Contact just lost, even within Solve's six centimetres: let it look again.
            if(touching) search = new(previous.LeftPole, previous.RightPole);
        }
        // (the knees' distance comes after: at most 2 mm of the hips' height hang on it)
        var result = Furthest(ApeReach.Solve(frame, goals, bounds, moves, misses, search, joints), misses[..goals.Length], out nearest);
        // A slightly different sit can cost a whole trip up and down for a few millimetres.
        // Keep the actual hips and miss together, and never trade away a real gain in reach.
        if(trial.Found && previous.Posture is { } was && result.Next.Posture is { } next && next != was &&
            was.Sit.HasValue == next.Sit.HasValue && (was.Rise > 0) == (next.Rise > 0) &&
            MathF.Abs(was.KneeAhead - next.KneeAhead) <= .03f && Vector3.Distance(trial.Hips, result.Hips) <= .03f * frame.Unit &&
            trial.Remaining.Length() <= result.Remaining.Length() + SwayRoom * frame.Unit) {
            choice = previous;
            nearest = trialNearest;
            return trial;
        }
        choice = result.Next;
        return result;

        static float GoalAhead(in ReachFrame frame, ReadOnlySpan<ReachGoal> goals) {
            var ahead = float.PositiveInfinity;
            foreach(ref readonly var goal in goals) ahead = MathF.Min(ahead, Vector3.Transform(goal.Target - frame.Root.Position, Quaternion.Conjugate(frame.Root.Rotation)).Z / frame.Unit);
            return ahead;
        }
        static ReachResult Furthest(in ReachResult result, ReadOnlySpan<ReachMiss> misses, out float nearest) {
            nearest = result.Remaining.Length();
            if(!result.Found || misses.Length < 2) return result;
            float a = misses[0].Remaining.Length(), b = misses[1].Remaining.Length();
            nearest = MathF.Min(a, b);
            return result with { Remaining = misses[a >= b ? 0 : 1].Remaining };
        }
    }

    private static unsafe bool GlideToSpot(ref LegBody p, KissStance stance, in ReachPosture destination, bool keep, float dt, float w) {
        var glide = stance.Glide;
        var on = glide.Progress > 0f;
        var returning = on && (!keep || glide.Releasing || glide.Posture != destination);
        var legs = returning ? glide.Posture : destination;
        var duration = legs.Sit.HasValue ? KneelTime : SquatTime;
        // Allow a second per metre beyond the first. Spend it in proportion to the
        // speed of the glide (the derivative of SmoothStep), most of it halfway down.
        if(!returning && glide.Progress < 1f && stance.Spot is { Shared.Posture.Sit: not null } spot &&
            Root(p.Actor, out _, out _, out var scale) && Read(p.Pose, p.Head, out var head, out var turn)) {
            var mouth = head + Vector3.Transform(spot.Goal.Offset, turn);
            var drop = (mouth.Y - spot.Goal.Target.Y) * scale.Y;
            duration += MathF.Max(0f, drop - 1f) * 6f * glide.Progress * (1f - glide.Progress);
        }
        var step = dt / duration;
        var all = SmoothStep(Math.Clamp(glide.Progress + (returning ? -step : step), 0f, 1f));
        var yaw = returning ? stance.YawShown : float.Lerp(stance.YawShown, stance.To.Yaw, p.Glide);
        var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * all);
        // The lean can come away while the knees stay down. Ease APE's pelvis turn with the lean
        // and give the legs the tipped hips and the original feet together.
        var hinge = returning ? stance.HingeShown : float.Lerp(stance.HingeShown, stance.To.Hinge, p.Glide);
        var pitch = legs.Sit.HasValue ? hinge * w * all : 0f;
        if(returning) pitch = stance.HingeDone * all / MathF.Max(SmoothStep(glide.Progress), 1e-6f);
        else if(stance.Held) pitch = float.Lerp(stance.HingeDone, 0f, p.Glide);
        var tip = Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch);
        p.Reach.Tip(p.Hara, tip);
        var frame = p.Frame(facing, legs.Drop * all);
        var bounds = new ReachBounds(p.Ground, Rise: legs.Rise, KneeAhead: legs.KneeAhead, Spread: legs.Spread);
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
        // Leaning and HandsBack reach from these hips. Switching between lips and hands
        // mustn't take the same kneel back through standing.
        Span<ReachGoal> goals = stackalloc ReachGoal[1];
        goals[0] = new(ReachPoint.Hips, stance.HaraTo);
        Span<ReachMiss> misses = stackalloc ReachMiss[1];
        var result = ApeReach.Glide(frame, goals[..(keep ? 1 : 0)], bounds, destination, step, moves, misses, ref glide);
        if(!result.Found) return false;
        RotateSubtree(p.Body, p.Pose, p.Hara, p.HaraAt, tip, p.Touched, nameof(KissLegsApply));
        p.Reach.Put(moves[..result.MoveCount], p.Touched);
        RotateSubtree(p.Body, p.Pose, p.Hara, p.HaraAt, facing, p.Touched, nameof(KissLegsApply));

        stance.Glide = glide;
        stance.Pins = result.Next;
        stance.Level = HipsLevel.Of(moves[..result.MoveCount]);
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

    private static float WheelDrop(in KissLegs legs) =>
        legs.Kneel && legs.Straight ? Crouching.SquatDrop * (legs.Rise > 0 ? legs.Rise / Crouching.Squat : 1f) : legs.Drop;

    private static float Hang(float folded) => folded > .005f ? 1f - Math.Clamp(folded / Crouching.BowMost, 0f, 1f) : 1f;

    // APE eases both sides of touchdown. Give the knees and the rolling toes time
    // through the fast middle of each. The wheel spends the usual squat time first.
    private const float SquatTime = .5f, KneelTime = 1.35f, SquatPart = SquatTime / KneelTime;

    private static unsafe FootTarget Foot(in LegBody p, in LegBones leg) =>
        Read(p.Pose, leg.Ankle, out var ankle, out var turn) && turn.LengthSquared() is > 0 and < float.PositiveInfinity &&
        Read(p.Pose, leg.Knee, out var knee, out _) && float.IsFinite((knee - ankle).LengthSquared())
            ? new(ankle, turn, knee - ankle) : default;

    // Once a stride breaks the kneel, let the animation take over from the last feet
    // shown. Going back to the knee pins when the foot comes down would snap it back.
    private static unsafe ReachResult RunOff(in ReachFrame frame, in LegBody p, KissStance stance, float share, Span<ReachMove> moves) {
        static FootTarget? Step(in LegBody p, in LegBones leg, FootTarget? foot, FootTarget was, float share) {
            if(foot is not { } live || was.Turn == default || !Read(p.Pose, leg.Knee, out var knee, out _)) return foot;
            var at = Vector3.Lerp(live.At, was.At, share);
            var turn = Quaternion.Slerp(live.Turn, was.Turn, share);
            // Make room for the toes as they roll under the heel.
            if(Read(p.Pose, leg.Toe, out var toe, out _)) {
                var under = Vector3.Transform(toe - live.At, turn * Quaternion.Inverse(live.Turn));
                at.Y = MathF.Max(at.Y, MathF.Min(p.Ground, toe.Y) - under.Y);
            }
            return new(at, turn, Vector3.Lerp(knee - live.At, was.Pole, share));
        }
        var feet = frame with {
            Left = Step(p, p.Legs[0], frame.Left, stance.Knelt.Left, share),
            Right = Step(p, p.Legs[1], frame.Right, stance.Knelt.Right, share)
        };
        return stance.Knelt.Level.PlaceHips(p.Reach, p.Hara, feet, Vector3.Lerp(p.HaraAt, stance.Knelt.Hips, share), share, moves, stance.Pins);
    }

    // Kept down while a stride has a foot too high: the last kneel shown, till it can be worked out again.
    private static unsafe bool StayKnelt(ref LegBody p, KissStance stance) {
        if(stance.Knelt.Weight <= 0f) return false;
        p.All = SmoothStep(stance.W);
        var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, stance.YawShown * p.All);
        var tip = Quaternion.CreateFromAxisAngle(Vector3.UnitX, stance.HingeDone);
        p.Reach.Tip(p.Hara, tip);
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];
        var result = RunOff(p.Frame(facing), p, stance, 1f, moves);
        if(!result.Found) return false;
        RotateSubtree(p.Body, p.Pose, p.Hara, p.HaraAt, tip, p.Touched, nameof(KissLegsApply));
        p.Reach.Put(moves[..result.MoveCount], p.Touched);
        RotateSubtree(p.Body, p.Pose, p.Hara, p.HaraAt, facing, p.Touched, nameof(KissLegsApply));
        return true;
    }

    // The wheel asks for a height. Ease that request, never the positions of two feet already planted.
    private static unsafe bool Prescribed(ref LegBody p, KissStance stance, bool keep, float dt, bool paced, out float hang) {
        hang = 1f;
        var legs = stance.To;
        var down = WheelDrop(legs);
        // Down goes the squat first, then the knees. The wheel up goes the other way round: both soles are down
        // before the hips rise. At once, the feet had to catch up with hips that were leaving them.
        var gettingUp = legs.Straight && !legs.Kneel && stance.Transfer > 0f && stance.Glide.Progress == 0f;
        var drop = !stance.Shown && legs.Straight && legs.Kneel ? down
            : gettingUp && stance.Transfer > .5f ? stance.DropShown : float.Lerp(stance.DropShown, down, p.Glide);
        var seat = float.Lerp(stance.SeatShown, legs.KneelT, p.Glide);
        // Letting go between kneeling and squatting leaves the squat to rise from
        // even after the feet take the weight and Transfer reaches zero.
        var wheel = legs.Straight && stance.KneelPath;
        if(!keep && wheel && stance.Glide.Progress == 0f) stance.RisingFromKneel = true;
        var squat = wheel ? SmoothStep(MathF.Min(1f, stance.W / SquatPart)) : p.All;
        var until = wheel ? MathF.Max(0f, (stance.W - SquatPart) / (1f - SquatPart)) : stance.W;
        // (no squat of its own to wait for on the way up, so it has the whole time: upright, the feet lie farthest back)
        var transferTime = wheel && !gettingUp ? KneelTime - SquatTime : KneelTime;
        var transfer = Math.Clamp(stance.Transfer + (keep && legs.Kneel ? dt : -dt) / transferTime, 0f, until);
        var bow = float.Lerp(stance.BowShown, legs.Bow, p.Glide);
        var folded = bow * p.All;
        var share = MathF.Min(1f, p.All / MathF.Max(1e-6f, stance.Knelt.Weight));
        var yaw = stance.Running ? stance.YawShown : float.Lerp(stance.YawShown, 0f, p.Glide);
        var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * p.All);
        var hinge = stance.Running ? stance.Knelt.Hinge * share : float.Lerp(stance.HingeDone, 0f, p.Glide);
        var tip = Quaternion.CreateFromAxisAngle(Vector3.UnitX, folded + hinge);
        p.Reach.Tip(p.Hara, tip);
        Span<ReachMove> moves = stackalloc ReachMove[ApeReach.MaxMoves];

        // A lick reaches from the final height even while the legs are still lowering.
        var goal = paced ? Place(facing, p, stance, down, legs.KneelT, legs.Kneel ? 1f : 0f, moves) : default;
        ReachResult result = default;
        if(!stance.Running) {
            result = stance.Glide.Progress > 0f
                ? TakeOver(facing, p, stance, keep, dt, ref drop, seat, ref transfer, moves)
                : Place(facing, p, stance, drop * squat, seat, transfer, moves);
            if(!result.Found && !keep && stance.Transfer > 0f) {
                stance.Running = stance.RisingFromKneel = true;
                stance.Glide = default;
                transfer = 0f;
            } else if(!result.Found && keep && stance.Transfer > 0f && stance.Knelt.Weight > 0f) {
                (drop, seat, transfer) = (stance.DropShown, stance.SeatShown, stance.Transfer);
                result = RunOff(p.Frame(facing), p, stance, 1f, moves);
            }
        }
        if(stance.Running) result = RunOff(p.Frame(facing), p, stance, share, moves);
        if(!result.Found) return false;
        RotateSubtree(p.Body, p.Pose, p.Hara, p.HaraAt, tip, p.Touched, nameof(KissLegsApply));
        p.Reach.Put(moves[..result.MoveCount], p.Touched);
        RotateSubtree(p.Body, p.Pose, p.Hara, p.HaraAt, facing, p.Touched, nameof(KissLegsApply));
        if(folded > .005f) {
            var left = Vector3.Transform(Vector3.UnitX, facing);
            for(var i = 0; i < 3; i++) {
                var joint = i == 0 ? p.Back1 : i == 1 ? p.Back2 : p.Neck;
                if(Read(p.Pose, joint, out var pivot, out _))
                    RotateSubtree(p.Body, p.Pose, joint, pivot, Quaternion.CreateFromAxisAngle(left, folded * (i == 2 ? .12f : .15f)), p.Touched, nameof(KissLegsApply));
            }
        }
        hang = Hang(folded);

        stance.Pins = result.Next;
        stance.Level = HipsLevel.Of(moves[..result.MoveCount]);
        stance.Transfer = transfer;
        stance.DropShown = drop;
        stance.SeatShown = seat;
        stance.BowShown = bow;
        stance.YawShown = yaw;
        stance.HingeDone = hinge;
        stance.HingeShown = 0;
        stance.KneelShown = float.Lerp(stance.KneelShown, legs.Kneel ? 1f : 0f, p.Glide);
        stance.HaraShown = result.Hips;
        PlanHips(stance, goal.Found ? goal.Hips : result.Hips, p.Glide);
        stance.HipsToGo = stance.HaraToShown - result.Hips;
        stance.Shown = true;
        return true;
    }

    // A reach lands from standing, the wheel from a deep squat. They agree once the
    // shins are down. Coming up, the feet must be back on their pins before a squat.
    private static ReachResult TakeOver(Quaternion facing, in LegBody p, KissStance stance, bool keep, float dt,
        ref float drop, float seat, ref float transfer, Span<ReachMove> moves) {
        var was = stance.Glide.Posture;
        if(was.Sit.HasValue && stance.Takeover == 0f) {
            var stand = !keep || stance.To.Drop < 0f;
            var stop = stand ? 0f : stance.To.Kneel ? 1f : MathF.Min(.5f, stance.Transfer);
            if(stand) drop = 0f;
            if(stance.Transfer != stop) {
                var step = dt / KneelTime;
                transfer = Math.Clamp(stop, stance.Transfer - step, stance.Transfer + step);
                var drawn = ReachAt(facing, p, was, transfer, moves);
                if(drawn.Found && transfer == 0f) stance.Glide = default;
                return drawn;
            }
        }

        // Once the soles are planted on the way up, the seat and spread no longer matter.
        var along = stance.Transfer > .5f && transfer <= .5f ? 1f : MathF.Min(1f, stance.Takeover + dt / .9f);
        var mix = SmoothStep(along);
        ReachResult result;
        if(stance.Transfer > .5f) {
            result = Place(facing, p, stance, drop, seat, transfer, moves, mix);
        } else {
            // Both soles down. Ease the hips and the directions in which the knees bend.
            // The heels can lift once the weight is off the knees.
            drop = MathF.Max(0f, drop);
            transfer = stance.Transfer;
            var from = was.Sit.HasValue ? transfer : stance.Glide.Progress;
            var start = ReachAt(facing, p, was, MathF.Min(from, stance.W), moves);
            var level = HipsLevel.Of(moves[..start.MoveCount]);
            var frame = p.Frame(facing, drop * p.All);
            var end = ApeReach.Squat(frame, drop * p.All, stance.To.Straight, moves, stance.Pins);
            if(!start.Found || !end.Found) return default;
            var turn = frame.Root.Rotation;
            FootTarget? Pin(FootTarget? foot, Vector3 a, Vector3 b) =>
                foot is { } pin ? pin with { Pole = Vector3.Transform(Vector3.Lerp(a, b, mix), turn) } : null;
            var pinned = frame with {
                Left = Pin(frame.Left, start.Next.LeftPole, end.Next.LeftPole),
                Right = Pin(frame.Right, start.Next.RightPole, end.Next.RightPole)
            };
            result = level.PlaceHips(p.Reach, p.Hara, pinned, Vector3.Lerp(start.Hips, end.Hips, mix), 1f - mix, moves, stance.Pins);
            if(along == 1f) {
                transfer = 0f;
                // (on to the knees: as far down on the longer way as on this one, as in ByHand)
                if(stance.To is { Kneel: true, Straight: true } && stance.W < 1f) stance.W *= SquatPart;
            }
        }
        if(result.Found) {
            stance.Takeover = along;
            if(along == 1f) stance.Glide = default;
        }
        return result;
    }

    private static ReachResult ReachAt(Quaternion facing, in LegBody p, in ReachPosture was, float progress, Span<ReachMove> moves) {
        var frame = p.Frame(facing, was.Drop * SmoothStep(progress));
        var bounds = new ReachBounds(p.Ground, Rise: was.Rise, KneeAhead: was.KneeAhead, Spread: was.Spread);
        Span<ReachMiss> misses = stackalloc ReachMiss[1];
        ReachGlide glide = default;
        return ApeReach.Glide(frame, [new(ReachPoint.Hips, default)], bounds, was, progress, moves, misses, ref glide);
    }

    private static ReachResult Place(Quaternion facing, in LegBody p, KissStance stance, float drop, float seat,
        float transfer, Span<ReachMove> moves, float mix = 1f) {
        var frame = p.Frame(facing, drop);
        var legs = stance.To;
        if(transfer <= 0f) return drop < 0f ? ApeReach.Tiptoe(frame, -drop, moves, stance.Pins)
            : ApeReach.Squat(frame, drop, legs.Straight, moves, stance.Pins);
        var target = new KneelTarget(p.Ground, legs.Sit, legs.KneeZ, legs.Spread, Drop: MathF.Max(0f, drop), Transfer: transfer,
            KneeWidth: KneeWidth(legs.Sit, legs.Spread), LevelHips: LevelHips);
        if(legs.Straight) {
            // At the last squat notch the knees take over at the same height and depth. On the way
            // up the wheel gives the height again, until the shorter thigh is upright.
            var squat = ApeReach.Squat(frame, target.Drop, true, moves, stance.Pins);
            if(!squat.Found) return default;
            var height = squat.Hips.Y + stance.CompKneel - stance.CompSquat;
            var sit = float.Lerp(WheelSit(p, height, frame.Model), MostSit, seat);
            target = target with { KneeAhead = null, Sit = sit, HipY = seat > 0f || mix < 1f ? null : height, KneeWidth = KneeWidth(sit, 0f) };
            if(mix < 1f) {
                // Ask APE where the open knee would land. With KneeAhead zero the hips
                // are that far behind their place in the straight squat.
                var zero = ApeReach.Kneel(frame, target with { KneeAhead = 0f, Transfer = 1f }, moves, stance.Pins);
                if(!zero.Found) return default;
                var ahead = Vector3.Transform(squat.Hips - zero.Hips, Quaternion.Conjugate(frame.Root.Rotation)).Z / p.Unit;
                var was = stance.Glide.Posture;
                // The spread only places the hips here. Zero means knees straight ahead of them, not both together.
                var spread = was.Spread > 0f ? float.Lerp(was.Spread, MathF.Abs(frame.Model[p.Legs[0].Thigh].Position.X) / p.Unit, mix) : 0f;
                var from = was.Sit!.Value;
                target = target with { Sit = float.Lerp(from, sit, mix), KneeAhead = float.Lerp(was.KneeAhead, ahead, mix),
                    Spread = spread, KneeWidth = float.Lerp(KneeWidth(from, was.Spread), KneeWidth(sit, 0f), mix) };
            }
        }
        return ApeReach.Kneel(frame, target, moves, stance.Pins);
    }

    private const float MostSit = Crouching.KneelSitMost * MathF.PI / 180f;

    // Whichever thigh runs out of height first sets the seat, as in APE's Kneel.
    private static float WheelSit(in LegBody p, float height, ReadOnlySpan<MotionTransform> tipped = default) {
        // (level on the knees: each as high as the middle of the two)
        var hip = tipped.IsEmpty ? .5f * (p.Legs[0].HipY + p.Legs[1].HipY)
            : .5f * (tipped[p.Legs[0].Thigh].Position.Y + tipped[p.Legs[1].Thigh].Position.Y);
        return SitAt(hip + height - p.HaraAt.Y, p.Ground, p.Unit, p.Legs[0].ThighLength, p.Legs[1].ThighLength);
    }
    /// <summary>How far back they sit on their knees with both hip joints as high as that.</summary>
    internal static float SitAt(float hip, float ground, float unit, float left, float right) =>
        ApeReach.SitForHeight(hip, ground + KissKneeUp * unit, MathF.Min(left, right), 0f, MostSit);

    // A squat drops from the animation, a kneel rests on the floor. Match the height
    // shown even when the idle has one hip low or a lick has the knees wide apart.
    private void TellWheel(in LegBody p, KissStance stance) {
        float asLevel;
        if(!stance.To.Kneel) asLevel = MathF.Max(stance.To.Drop, 0f) / Crouching.SquatDrop * Crouching.Squat;
        else {
            var start = p.HaraAt.Y + stance.CompKneel - stance.CompSquat;
            var drop = Crouching.SquatDrop * p.Unit;
            asLevel = (start - stance.HaraShown.Y) / drop * Crouching.Squat;
            // (on the knees, higher than the deepest squat: risen on them - they stay on their knees)
            if(asLevel <= Crouching.Squat) asLevel = Crouching.Risen + Math.Clamp(Crouching.Squat - asLevel, 0f, Crouching.KneelUp);
            else {
                var from = WheelSit(p, start - drop);
                var sit = WheelSit(p, stance.HaraShown.Y);
                asLevel = Crouching.Squat + Math.Clamp((sit - from) / MathF.Max(MostSit - from, 0.01f), 0f, 1f) * (Crouching.Sat - Crouching.Squat);
            }
        }
        crouching.LegsAt(float.IsFinite(asLevel) ? (stance.W >= 0.5f ? Math.Clamp(asLevel, 0f, Crouching.Top) : 0f) : 0f);
    }

    private static void PlanHips(KissStance stance, Vector3 haraTo, float glide) {
        // (...and where they're going: taken as it is till a lick's reach for her has begun - a lick started on legs a kiss
        // left down plans for the hips' whole way too; then glided to as they are: a new way of kneeling worked out
        // mid-lick moves what the lick reaches for no faster than the hips go - HipsToGo)
        stance.HaraTo = haraTo;
        var glideTo = stance.Shown && stance.LickReachFrame >= 0 && stance.LickReach > 0f && stance.LickPlanFrom < renderFrame - 1;
        stance.HaraToShown = glideTo ? stance.HaraToShown + (haraTo - stance.HaraToShown) * glide : haraTo;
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
            Tiptoe: lean.Tiptoe, Lick: lean.Lick, Paced: lean.Paced, Shared: lean.Shared);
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

    internal Holds.Slots? StanceHands(nint who) => SelfActor() is { } me && me.Address == who ? holds.ActingNow.Hands : people.RemoteFor(who)?.Hands;

    /// <summary>Keep what the game gave us, even where it hasn't posed somebody again since we had them last.</summary>
    private unsafe bool StanceStart(Body body, hkaPose* pose, int count, bool fromStart = false) {
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            kissBefore[i] = StanceReach.StartBone(body, i, bone, fromStart);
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

    private readonly Dictionary<nint, (HandsReach To, float All)> handsBowLast = ByAddress.Map<(HandsReach To, float All)>();   // (what each one last bowed to - let out by, once the hands have let go)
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
        HandsBack(actor, body, pose, count, unit, last.To, last.All * SmoothStep(bow), headWas, SmoothStep(bow));
        ArmsPutBack(body, pose, count, hang);
        StanceDone(actor, body, pose, count);
    }

    private readonly Dictionary<nint, float> handsBow = ByAddress.Map<float>();   // (how much of the bow to a grab each one's got: let out for a kiss, back after)
    internal float BowToHands(nint who) => handsBow.GetValueOrDefault(who, -1f);

    /// <summary>The back bent only as far as it takes to get each shoulder within its own arm's reach of what that hand holds (no
    /// joint past 30 degrees - <paramref name="all"/>: how much of the bend is shown), and the head held most of the way up.</summary>
    private unsafe void HandsBack(nint actor, Body body, hkaPose* pose, int count, float unit, in HandsReach to, float all, Quaternion? headBefore, float headUp = 1f) {
        var head = BoneIndex(body, pose, "j_kao");
        var headWas = Quaternion.Identity;
        var hasHead = head >= 0 && head < count;
        if(hasHead && headBefore is { } given) headWas = given;
        else if(hasHead) hasHead = Read(pose, head, out _, out headWas);
        if(all > 0.001f && !to.None) {
            var yaw = Of(actor) is { } turned && turned.DoneFrame == renderFrame ? turned.YawShown * SmoothStep(turned.W) : 0f;
            StanceReach.Read(body, pose, ref reachModel).Bend(to.Put(stackalloc ReachGoal[2]), unit, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw), all, HandsBackJoints, kissTouched);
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

    private static readonly BackJoint[] HandsBackJoints = [new(30f * MathF.PI / 180f), new(30f * MathF.PI / 180f), new(30f * MathF.PI / 180f)];

    /// <summary>...of them, the ones that hold something no higher than their shoulder is: the back bows to those.</summary>
    private static unsafe HandsReach LowerHands(Body body, hkaPose* pose, HandsReach hands) {
        for(var side = 0; side < 2; side++)
            if((side == 0 ? hands.Left : hands.Right) is { } goal && (!Read(pose, BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[side])), out var shoulder, out _) || goal.Target.Y > shoulder.Y))
                hands = hands.With(side, null);
        return hands;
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
        HandsReach held = default;
        var (need, low, rise) = (false, false, 0f);   // (a hand can't reach - one that has to go down for it - and how far up the others have to)
        var rootScaleless = KissUnit(body, pose, count);
        if(rootScaleless <= 0f) return;
        var stance = Of(actor);
        for(var side = 0; side < 2; side++) {
            var hold = hands[side];
            if(hold == null || hold.Leash || hold.Slap || hold.Releasing || hold.DpsRest || hold.Actor == 0 || hold.Actor == actor || hold.Part.SurfaceWorld == Vector3.Zero) continue;   // (resting on them in a DPS: never worth leaving it for)
            if(hold.Zone >= 0 && hold.Zone < ZoneDef.All.Length && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand) continue;   // (a hand held - walking hand in hand: not something to crouch to)
            // Measure from the shoulder as it was before last frame's tiptoe lifted it.
            if(held.None && stance != null && !StanceStart(body, pose, count)) return;
            var s = SideName[side];
            int upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), fore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), hand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) continue;
            // (where the hand's wanted: the skin point it's on - slid over the body, that's where it's been slid to - as it's drawn now)
            var spotWorld = HoldSpotNow(hold);
            var spot = Vector3.Transform(spotWorld - rootAt, toModel) / rootScale;
            if(!float.IsFinite(spot.X) || !float.IsFinite(spot.Y) || !float.IsFinite(spot.Z)) continue;
            var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            arm += 0.07f * rootScaleless;   // (to the middle of the palm)
            // (the shoulder brought to within nine tenths of its arm of it - and no nearer)
            var within = 0.9f * arm;
            if(Vector3.Distance(shoulder, spot) is var far && far > within) {
                need = true;
                if(spot.Y > shoulder.Y) rise = MathF.Max(rise, far - within); else low = true;
            }
            held = held.With(side, new(side == 0 ? ReachPoint.LeftHand : ReachPoint.RightHand, spot, Radius: within));
        }
        if(!crouches) need = false;   // (off: nobody's taken down to a grab - legs that are down already (a kiss) are still put there first, below)
        if(held.None) { HandsBowOut(actor, body, pose, count); return; }
        if(!need && stance == null) { handsBowLast.Remove(actor); return; }
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return;
        // kissing too: the legs are the kiss's - put where it has them now, before the arms are posed (so the hands land
        // from the body as it'll be), and nothing more asked of them here (licking, bobbing: theirs - Oral.cs, later in
        // the frame, so last frame's)
        var oral = contacts.OralLegWeight(actor, renderFrame - 1);
        var kiss = contacts.KissWeightOf(actor);
        if(stance != null && stance.KissedFrame >= renderFrame - 1 && (kiss != null || oral != null || contacts.KissTakesLegs(actor))) {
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
            if(crouches && out_ > 0f && LowerHands(body, pose, held) is { None: false } lower) {
                HandsBack(actor, body, pose, count, unit, lower, SmoothStep(out_), kissHeadWas, SmoothStep(out_));   // (the head held up, too: only as much as the kiss isn't on)
                // (noted: the kiss over and the hands asking for no bow of their own, it's let out from here - not dropped
                // in a frame, the head snapping round with it)
                ByAddress.MakeRoom(handsBowLast, 64, actor);
                handsBowLast[actor] = (lower, 1f);
            }
            ArmsPutBack(body, pose, count, kissHang);
            handsBowFrame[actor] = renderFrame;
            StanceDone(actor, body, pose, count);
            return;
        }
        if(!crouches) {
            // (off: nothing's asked of the legs for a grab - down on the knees still from a kiss, they're put there as they
            // are, here, before the arms)
            if(stance == null) return;
            ArmsNote(body, pose, count);
            KissLegsApply(actor, body, pose, count, unit, default, kissTouched, out var heldHang);
            ArmsPutBack(body, pose, count, heldHang);
            StanceDone(actor, body, pose, count);
            return;
        }
        if(stance == null && !StanceStart(body, pose, count)) return;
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
        // (out of reach up high - above the shoulder, and nothing out of reach below: not a crouch or a bow, up on the toes - as far as that goes)
        var high = need ? !low : LowerHands(body, pose, held).None;
        KissLegs? onToes = high && need ? new KissLegs { Ok = true, Drop = -Math.Clamp(rise / unit, 0f, KissTiptoe) } : null;
        var legsOn = KissLegsApply(actor, body, pose, count, unit, new(asked, 1f, Hands: held, Posture: onToes), kissTouched, out var hang);
        if(legsOn && asked && !high && Of(actor) is { } down) {
            var bent = SmoothStep(Math.Clamp(down.W, 0f, 1f));
            // (the head held up with the bow as it comes back, not all at once: after a kiss it had none of it - straight
            // up in a frame, it snapped round)
            HandsBack(actor, body, pose, count, unit, held, bent * SmoothStep(bow), hasHead ? headWas : null, SmoothStep(bow));
            ByAddress.MakeRoom(handsBowLast, 64, actor);
            handsBowLast[actor] = (held, bent);
            handsBowFrame[actor] = renderFrame;
        }
        else if(handsBowLast.TryGetValue(actor, out var letOut) && bowBefore > 0f) {
            // (no bow asked for now - but some still on from before (a kiss): let out over a moment)
            var less = bowBefore - Math.Clamp(lastDt, 0.001f, 0.1f) / 0.45f;
            if(less <= 0f) { handsBowLast.Remove(actor); handsBow.Remove(actor); }
            else {
                handsBow[actor] = less;
                HandsBack(actor, body, pose, count, unit, letOut.To, letOut.All * SmoothStep(less), hasHead ? headWas : null, SmoothStep(less));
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
            ArmsNote(body, pose, count);
            KissLegsApply(who, body, pose, count, unit, default, kissTouched, out var hang);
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
        var last = Of(who);
        var asked = level > .001f;
        var standing = !asked && last?.To.Straight != true;
        if(!asked) crouching.NotShifted(who);
        if(standing && !fromStart) return;
        if(last is { } stance && stance.DoneFrame == renderFrame) {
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
        if(standing) { LegsPosed(who); return; }
        ArmsNote(body, pose, count);
        // (debug logging on: your left leg - as the game had it, as wanted, as left - written down now and then)
        var crouchLog = LoggingOn && level > 0.001f && SelfActor() is { } meLogging && meLogging.Address == who && clock.Elapsed.TotalSeconds - crouchLoggedAt > 1.0;
        Vector3 ankleGame = default, toeGame = default;
        if(crouchLog) { Read(pose, BoneIndex(body, pose, "j_asi_d_l"), out ankleGame, out _); Read(pose, BoneIndex(body, pose, "j_asi_e_l"), out toeGame, out _); }
        KissLegsApply(who, body, pose, count, unit, asked ? new(true, Posture: Crouching.Legs(level)) : default, kissTouched, out var hang);
        if(asked) LegsShifted(who, body, pose);
        if(crouchLog && wantedLeft is { } wanted) { crouchLoggedAt = clock.Elapsed.TotalSeconds; CrouchLog(who, body, pose, level, ankleGame, toeGame, wanted); }
        ArmsPutBack(body, pose, count, hang, StanceHands(who));
        StanceDone(who, body, pose, count);
        if(fromStart) LegsPosed(who);
    }

    /// <summary>(Before the hands) their legs are put: told with which bones that moved - the hands start from those as they are now.</summary>
    internal void LegsPosed(nint who, bool more = false) => crouching.NotePosed(who, BodyFor(who).KissPosedFrame == renderFrame ? kissTouched : null, more);

    private unsafe void LegsShifted(nint who, Body body, hkaPose* pose) {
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
    private unsafe void CrouchLog(nint who, Body body, hkaPose* pose, float level, Vector3 ankleGame, Vector3 toeGame, (Vector3 Knee, Vector3 Ankle) wanted) {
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
