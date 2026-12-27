using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>Poses the hands of one character on whatever they hold: where the palm goes (HandPoserAim.cs), the arm to it, the fingers
/// round it (HandPoserFingers.cs), the upper body after them (HandPoserTorso.cs). What's eased from one frame to the next is its own: the hands you see have one,
/// the ghost of the hand under the mouse another. <paramref name="glance"/>: the ghost's, it leaves nothing on a measured body.</summary>
internal sealed unsafe partial class HandPoser(Settings config, Perf perf, Pairs pairs, Kissing kissing, Oral oral, Func<bool> fighting, HandSpares spares, Holds holds, HoldPoses holdPoses, LooseChains looseChains, Arms arms, SkinNow skinNow, SkinLanding skinLanding, Scene scene, Crouching crouching, Stances stances, DpsSounds dpsSounds, OpenHoles openHoles, MeasuredSpots measuredSpots, HoleSpots holeSpots, TestToy testToy, Shafts shafts,
    HandDemo handDemo, StrokeFollow strokeFollow, HandFrame handFrame, HandReach handReach, HandOverlay handOverlay, Leans leans, Phone phone, PhoneBodies phoneBodies, MeasuredGlance? glance) {
    private readonly SkinLanding landing = skinLanding;

    internal const float GlideSpeed = 9f;                            // how quickly the hand glides to a new spot (higher: quicker)
    private const float GlideSpring = 15f;                          // (the same for the hand on the skin - a spring's: as quick, smoother)
    internal const float HandTurnEase = 16f;                         // how quickly the hand turns to a new way (higher: quicker)
    internal const float ReachTime = 0.25f;     // seconds to take hold (and to go back to the animation: ReleaseTime)
    private const float PalmThickness = 0.013f, FingerThickness = 0.008f;   // palm / finger bone line to its skin, model units
    private const float SkinTouch = 0.002f;                                  // the hand's own skin this far off the part's
    private const bool ChooseLooseGrip = true;   // (false: always keep the first way round an ear, tail or lock)
    private readonly HandSolve[] handSolves = HandSolve.Both();   // (the hands being posed, left and right, and with them the set they are: HandSolve.cs)
    private readonly ArmObstacles obstacles = new();

    internal void PrepareObstacles(int bones, int capacity) => obstacles.Prepare(bones, capacity);

    // A pair tells which grip they want, but not how far their arm turned to get it.
    private bool ChooseGrip(HandSet set) => set.Local || set.Preview || holds.Others.GetValueOrDefault(set.Actor) == set.Hands;

    /// <summary>Whether this hold of yours may go by the grasp this frame: the settings, a stroking grip or fingering, nothing the
    /// plain way alone knows. Settled false once it's been refused.</summary>
    private bool GoesGrasp(HandHold hold, nint actor, bool plainOnly, bool grip, bool fingering) =>
        hold.Arm.Grasp != false && config.MeasuredSpots && !plainOnly && !Client.IsGPosing && !hold.Test && !hold.Slap && !hold.Pat &&
        (hold.Releasing && hold.Arm.Grasp == true || grip && hold.Stroking && !hold.Finger && testToy.ShaftOf(hold.Actor) == null || fingering && hold.Grip.FingerHole is { } hole && MeasuredSpots.LeftAlone(hole, hold.Grip.FingerWhich)) &&
        actor == Objects.LocalPlayer?.Address && !LalaOnly(actor) && !LalaOnly(hold.Actor);

    /// <summary>The palm's facing (PalmOf) - the other way, if that's how you've set it.</summary>
    internal unsafe bool PalmNormal(Body body, PoseView pose, int side, out Vector3 normal, out Vector3 fingers, out Vector3 palmCentre) {
        if(!PalmOf(body, pose, side, out normal, out fingers, out palmCentre)) return false;
        if(config.FlipPalm) normal = -normal;
        return true;
    }

    /// <summary>The arm to a hand that's put somewhere (model space): the wrist there, the fingers and the palm those ways, the elbow
    /// toward <paramref name="elbowWay"/> - and swung out from there by <paramref name="swing"/> (radians), as far as the shoulder and the
    /// wrist stay natural. Given back: the swing it really has, and how far it could go in and out.</summary>
    internal unsafe (float Swing, Vector2 Room) PlaceArm(Body body, hkaPose* pose, int side, Vector3 wrist, Vector3 fingersWay, Vector3 palmWay, Vector3 elbowWay, float swing, PutArm keep, HashSet<int> touched) {
        if(!Read(pose, BoneIndex(body, pose, side == 0 ? PinChains.HandL : PinChains.HandR), out _, out var hand)) return default;
        if(PalmNormal(body, pose, side, out var palm, out var fingers, out _) && TurnFrame(fingers, palm, fingersWay, palmWay) is var turn && float.IsFinite(turn.LengthSquared())) hand = Quaternion.Normalize(turn * hand);
        return Arms.PlaceArm(body, pose, side, wrist, hand, elbowWay, swing, keep, touched);
    }

    internal void ApplyActorHands(nint actor, Acting acting, List<nint> followed, bool afterKiss) {
        using var scope = acting.Begin();
        ApplyHandSet(actor, acting.Hands, true, followed, legs: !afterKiss, afterKiss: afterKiss);
    }

    /// <summary>Poses one character's arms and hands onto what they hold. <paramref name="local"/>: yours (the debug
    /// overlay is drawn for these). <paramref name="cheap"/>: a pair's, some way off - without the fine work.</summary>
    internal unsafe void ApplyHandSet(nint actor, Holds.Slots hands, bool local, List<nint> followed, bool legs = false, bool afterKiss = false, bool cheap = false) =>
        ApplyHandSet(Pose(actor, out _), actor, hands, local, followed, legs, afterKiss, cheap, false, null, lastDt);

    /// <summary>The hand of someone a phone has turned, on their own body: from the arm as the turn left it, and the plain way only.</summary>
    internal void ApplyBesidePhone(nint actor, Holds.Slots hands, bool local, List<nint> followed, bool cheap) =>
        ApplyHandSet(Pose(actor, out _), actor, hands, local, followed, false, true, cheap, true, null, lastDt);

    /// <summary>The ghost's hands, put on a copy of its owner's pose and taken down in <paramref name="mesh"/>. Asked of the ghost's own HandPoser:
    /// what it eases is nobody else's.</summary>
    internal void PoseGhost(PoseView copy, nint actor, Holds.Slots hands, List<nint> followed, GhostMesh mesh, float step) =>
        ApplyHandSet(copy, actor, hands, false, followed, false, false, false, false, mesh, step);

    // (a hand DPS: the arm alone reaches the shaft, from the shoulder - no crouching, leaning or turning to it)
    private static bool ArmAlone(Holds.Slots hands) {
        foreach(var h in hands) if(h is { Stroking: true, Releasing: false }) return true;
        return false;
    }

    private bool TakeSet(PoseView pose, nint actor, Holds.Slots hands, bool local, bool afterKiss, bool cheap, bool plainOnly, GhostMesh? mesh, float dt, out HandSet set) {
        set = handSolves[0].Set;
        if(pose.None || pose.ModelInSync == 0 || !Root(actor, pose.Stance, out var rootAt, out var rootTurn, out var rootScale)) return false;
        (set.Actor, set.Hands, set.Local, set.Cheap, set.AfterKiss, set.PlainOnly, set.Preview, set.Mesh, set.Dt) = (actor, hands, local, cheap, afterKiss, plainOnly, mesh != null, mesh, dt);
        (set.Body, set.RootAt, set.RootTurn, set.RootScale, set.Touched, set.Starts) = (HandBody(actor), rootAt, rootTurn, rootScale, spares.Touched(), spares.Starts());
        set.Pose = pose;
        return true;
    }

    /// <summary>The body made ready for hands that are put on it once the mouths are done with it, or with who they hold: the arms put back and
    /// kept for them, and - <paramref name="body"/> - the legs and the back taken to what they hold. (A mouth that has the legs: the back
    /// goes with its lean, <see cref="TurnUnderLips"/>.)</summary>
    internal unsafe void ReadyHandSet(nint actor, Holds.Slots hands, bool local, List<nint> followed, bool legs, bool body) {
        if(!TakeSet(Pose(actor, out _), actor, hands, local, false, false, false, null, lastDt, out var set)) return;
        using var timing = perf.Time("set: ready");
        set.SlapTurns = -1;
        set.MetArm = arms.MetArm(actor, hands, set.Pose, local, false, false, out _);
        PutArmsBack(set);
        if(body) ReadyBody(set, legs && !ArmAlone(hands));
        else if(legs && !ArmAlone(hands)) stances.AskBow(actor, set.Body, set.Pose.Live, hands, set.RootAt, set.RootTurn, set.RootScale);
        set.BlendFrom = set.Starts;
        // (nobody else takes an arm that's about to go somewhere. One beside a slap: free still, the body turns with that)
        var kept = handFrame.Claim(actor);
        for(var side = 0; side < 2; side++) {
            if(hands[side] is not { } hold || hold.Weight <= 0f && hold.Releasing || hands[1 - side] is { Slap: true } || holdPoses.LeftFree(actor, side, hold).Owner) continue;
            // (a leash: only the fist's)
            var upper = BoneIndex(set.Body, set.Pose, Sided.Bone(hold.Leash ? "j_te_" : "j_ude_a_", SideName[side]));
            if(upper >= 0) kept.UnionWith(Subtree(set.Body, set.Pose, hold.Leash ? upper : ArmTop(set.Body, set.Pose, side, upper)));
        }
        LeaveBody(set, followed);
    }

    /// <summary>(In the lean of a mouth that has their legs, those and the bow done) their back turned and bent to what their hands hold.</summary>
    internal unsafe bool TurnUnderLips(nint actor, Body body, hkaPose* pose, Holds.Slots hands, bool local, bool legs, Quaternion headWas, HashSet<int> touched) {
        if(readyFrame.TryGetValue(actor, out var seen) && seen == renderFrame || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        ReadyDone(actor);
        legs &= !ArmAlone(hands);
        var headLook = legs ? HeadLookWeight(actor, lastDt) : 0f;
        var turned = TurnToHands(actor, body, pose, hands, rootAt, rootTurn, rootScale, lastDt, local, legs, Leans(actor, local), touched, out var twisted);
        if(twisted) touched.UnionWith(twistTouched);
        if(headLook > 0f) KeepHeadOnTarget(actor, body, pose, headWas, headLook, touched);
        return turned;
    }

    private readonly Dictionary<nint, int> readyFrame = ByAddress.Map<int>();   // (the frame each one's body was last taken to what the hands hold)

    private void ReadyDone(nint actor) {
        ByAddress.MakeRoom(readyFrame, 64, actor);
        readyFrame[actor] = renderFrame;
    }

    private void ApplyHandSet(PoseView pose, nint actor, Holds.Slots hands, bool local, List<nint> followed, bool legs, bool afterKiss, bool cheap, bool plainOnly, GhostMesh? previewMesh, float dt) {
        var preview = previewMesh != null;
        // (perf timings on: where a set of hands' time goes, part by part - "set: ...")
        var phase = perf.Time("set: 0 start, legs, body");
        if(!TakeSet(pose, actor, hands, local, afterKiss, cheap, plainOnly, previewMesh, dt, out var set)) { PhaseEnd(ref phase); return; }
        var (body, touched) = (set.Body, set.Touched);
        PrepareBody(set, legs && !ArmAlone(hands));
        PhaseEnd(ref phase);
        var leftLast = LeftLast(set);
        // (someone passed out holds nothing: their arm goes down with them)
        if(!preview) foreach(var one in hands) if(one != null) { one.OwnerOut = PassedOut.Is(actor); EaseElbow(one, dt, renderFrame); }
        for(var nth = 0; nth < 2; nth++) {
            var side = leftLast ? 1 - nth : nth;
            perf.Phase(ref phase, "set: 1 hold, grip");
            var hold = hands[side];
            if(hold == null) continue;
            var solve = handSolves[side];
            solve.Empty();
            (solve.Hold, solve.Side, solve.Nth) = (hold, side, nth);
            solve.Contact.Begin(hold);
            if(!StepHold(solve)) continue;
            perf.Phase(ref phase, "set: 2 palm target");
            AimPalm(solve);
            perf.Phase(ref phase, "set: 3 swing, turn");
            if(!SwingAndTurn(solve)) continue;
            perf.Phase(ref phase, "set: 4 shoulder, elbow");
            PlaceShoulder(solve);
            perf.Phase(ref phase, "set: 5 arm solve");
            if(!SolveArm(solve)) continue;
            perf.Phase(ref phase, "set: 6 fingers, after");
            BendFingers(solve);
            FinishHand(solve);
        }
        if(set.MetBack is { } goesBack) arms.MeetDrawn(actor, body, pose.Live, set.MetArm, goesBack, touched);
        PhaseEnd(ref phase);
        LeaveBody(set, followed);
    }

    /// <summary>What the game had, if it didn't pose the arms again since our last change (a frozen pose).</summary>
    private unsafe void PutArmsBack(HandSet set) {
        var (actor, hands, body, afterKiss) = (set.Actor, set.Hands, set.Body, set.AfterKiss);
        var pose = set.Pose;
        var starts = set.Starts;
        // (put back and crouched just now, before the hands (Crouch.cs): the arm started from as it is - the crouch's record
        // read as a frozen pose put it back where it was standing, stretched from the crouched shoulder. What's noted under
        // the bones the crouch moved stays the game's, as the crouch had it)
        set.CrouchedNow = crouching.PosedNow(actor);
        set.CrouchBases = null;
        for(var side = 0; side < 2; side++) {
            if(hands[side] == null && side != set.MetArm) continue;
            var upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[side]));
            if(upper < 0) { hands.Drop(side); continue; }
            // (from the collarbone down - it's turned toward the reach too, so it eases back with the arm on letting go)
            foreach(var index in Subtree(body, pose, ArmTop(body, pose, side, upper))) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                // (after the kiss: the arm from where the kiss bent it - put back to what the kiss noted as the game's, it
                // came off the bent shoulder; the game's under it stays what the kiss noted)
                if(afterKiss) {
                    starts[index] = *bone;
                    (set.CrouchBases ??= new())[index] = body.Last.TryGetValue(index, out var kissWrote) && kissWrote.Valid && Same(*bone, kissWrote.Result) ? kissWrote.Base : *bone;
                    continue;
                }
                // (its elbow swung by hand while it was doing nothing: from there - FreeElbow.cs)
                if(Elbows.SwungFree(actor, side, index)) {
                    starts[index] = *bone;
                    (set.CrouchBases ??= new())[index] = GameUnder(body, actor, index, *bone);
                    continue;
                }
                if(set.CrouchedNow != null) {
                    starts[index] = *bone;
                    (set.CrouchBases ??= new())[index] = set.CrouchedNow.Contains(index) && body.Last.TryGetValue(index, out var crouchWrote) && crouchWrote.Valid ? crouchWrote.Base : *bone;
                    continue;
                }
                var start = StartOf(body, index, *bone);
                *bone = start;
                starts[index] = start;
            }
        }
    }

    /// <summary>The body made ready for its hands: the arms put back as the game had them, then crouched, turned or bent to the reach.</summary>
    private unsafe void PrepareBody(HandSet set, bool legs) {
        var (actor, hands, body, local, afterKiss, preview, dt) = (set.Actor, set.Hands, set.Body, set.Local, set.AfterKiss, set.Preview, set.Dt);
        var pose = set.Pose;
        var (rootScale, starts, touched) = (set.RootScale, set.Starts, set.Touched);
        set.MetArm = arms.MetArm(actor, hands, pose, local, preview, set.PlainOnly, out var meetGoal);   // (your other arm, coming to meet the hand on it: ArmMeet.cs)
        if(!preview) for(var side = 0; side < 2; side++) if(hands[side] != null || side == set.MetArm) body.ArmWaiting(side, false);
        PutArmsBack(set);
        // (one hand's slap, nothing else on the body: that turns a little with it - SlapSwing.cs. The other hand sets off meanwhile: the
        // turn's still that slap's, till it hits - dropped there and then, the chest snapped back)
        // (not a body a mouth has: that would take the lips off)
        set.SlapTurns = -1;
        if(!preview && (!afterKiss || !set.PlainOnly && BodyFor(actor).KissPosedFrame != renderFrame) && set.CrouchedNow == null)
            for(var one = 0; one < 2 && set.SlapTurns < 0; one++)
                if(hands[one] is { Slap: true, Strike.SlapHit: false } slapping && (hands[1 - one] == null || slapping.Strike.Swing?.Turned > 0) && slapping.Actor != actor && UpperBodyFree(actor, body, pose, one)) {
                    set.SlapTurns = one;
                    StartUpperBody(actor, body, pose, starts);
                }
        set.BlendFrom = starts;
        // (waited for a mouth, and readied before that: nothing more of the body's)
        if(!(afterKiss && !set.PlainOnly && readyFrame.TryGetValue(actor, out var readied) && readied == renderFrame) && ReadyBody(set, legs)) {
            // (what a hand blends in from / out to: the arm as the body now has it - crouched, bowed. From the arm as it was
            // before the legs moved the body, a hand reaching from a crouch - or let go in one - jumped half a metre: to where
            // the arm would be standing up)
            set.BlendFrom = spares.Starts();
            foreach(var index in starts.Keys) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                set.BlendFrom[index] = bone != null ? *bone : starts[index];
            }
        }
        set.BodyUp = Vector3.UnitY;
        if(Read(pose, BoneIndex(body, pose, "j_kosi"), out var pelvis, out _) && Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out _))
            set.BodyUp = SafeNormal(chest - pelvis, Vector3.UnitY);

        set.MetBack = set.MetArm >= 0 ? arms.MeetHand(actor, body, pose, hands, set.MetArm, meetGoal, local, preview, rootScale, dt, touched, skinNow) : null;
        if(set.MetArm >= 0 && hands[set.MetArm] != null) {
            // (it's taken hold of something meanwhile: from where it had come to)
            if(ReferenceEquals(set.BlendFrom, starts)) {
                set.BlendFrom = spares.Starts();
                foreach(var (index, start) in starts) set.BlendFrom[index] = start;
            }
            foreach(var index in Subtree(body, pose, BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[set.MetArm]))))
                if(BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) set.BlendFrom[index] = *bone;
        }
    }

    /// <summary>The legs and the back taken to what the hands hold. True: something of it may have moved.</summary>
    private unsafe bool ReadyBody(HandSet set, bool legs) {
        var (actor, hands, body, local, preview, dt, rootAt, rootTurn, rootScale) = (set.Actor, set.Hands, set.Body, set.Local, set.Preview, set.Dt, set.RootAt, set.RootTurn, set.RootScale);
        var pose = set.Pose;
        var touched = set.Touched;
        if(!preview) ReadyDone(actor);
        // (a grab too low or too far for the arms: the legs first - stepped in, crouched, down on the knees, as for a kiss: KissLegs.cs)
        // (someone targeted: the game has the head on them - noted before the body's turned, leant or bent to the reach)
        var headLook = legs ? HeadLookWeight(actor, dt) : 0f;
        if(legs && local && LoggingOn && renderFrame % 60 == 0) Log.Trace("hands", $"head on the target: {headLook * 100:0}% (targeting {(handFrame.SelfTargeting ? "yes" : "no")})");
        var headWas = Quaternion.Identity;
        if(headLook > 0f && !Read(pose, BoneIndex(body, pose, "j_kao"), out _, out headWas)) headLook = 0f;
        if(legs) {
            var kissedWas = BodyFor(actor).KissPosedFrame;
            stances.HandsLegs(actor, body, pose.Live, hands, rootAt, rootTurn, rootScale);
            if(local && kissedWas != renderFrame && BodyFor(actor).KissPosedFrame == renderFrame) arms.ArmLegsTook();
        }
        // (leant for the rebuilt arm as a hand DPS starts: back up from it, not dropped at once)
        // (after a kiss too, for as long as the arm it leant for is kept - on a body the kiss itself didn't move)
        var leant = !preview && !(set.AfterKiss && (set.PlainOnly || BodyFor(actor).KissPosedFrame == renderFrame)) && Leans(actor, local);
        var turned = TurnToHands(actor, body, pose, hands, rootAt, rootTurn, rootScale, dt, local, legs, leant, preview ? null : touched, out _);
        if(headLook > 0f) KeepHeadOnTarget(actor, body, pose, headWas, headLook, touched);
        return legs || turned;
    }

    private bool Leans(nint actor, bool local) => local ? arms.ArmLeant && Objects.LocalPlayer?.Address == actor : arms.ToldLeant(actor);

    /// <summary>The back turned, then bent, to what the hands hold. <paramref name="bent"/>: the bones bent; null: the ghost, not bent.</summary>
    private unsafe bool TurnToHands(nint actor, Body body, PoseView pose, Holds.Slots hands, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, float dt, bool local, bool legs, bool leant,
        HashSet<int>? bent, out bool twisted) {
        twisted = (legs || leant) && HandsTwist(actor, body, pose, hands, rootAt, rootTurn, rootScale, dt, local, legs);
        // (fingering out of the arm's reach - no legs for a hand DPS: bent forward at the lower back to it)
        // (not for the ghost: it's worked out before the hands are, and this goes once a frame - the real bend was lost)
        return (bent != null && FingerReachBend(actor, body, pose, hands, rootAt, rootTurn, rootScale, dt, local, bent)) | twisted;
    }

    /// <summary>The right hand is posed first. (A hand on its owner's other arm, that arm holding something too: the held arm is posed
    /// first - the hand lands on it where it is this frame. Posed after, the hand went to where the arm would be with nothing in it. And
    /// a slap the body turns with before the other hand: that one's put where it goes from the shoulder as turned.)</summary>
    private static bool LeftLast(HandSet set) {
        var (actor, hands) = (set.Actor, set.Hands);
        return set.SlapTurns == 1 || hands[0] is { Releasing: false } onArm && hands[1] != null && onArm.Actor == actor && ZoneDef.All[onArm.Zone].Kind == ZoneKind.Skin &&
            onArm.Spot.ClickedCloud is { } armCloud && onArm.Spot.ClickedVertex >= 0 && onArm.Spot.ClickedVertex < armCloud.Vertices.Count &&
            ArmOrHandSide(armCloud.Vertices[onArm.Spot.ClickedVertex].PartBone) == 1;
    }

    /// <summary>The hold a frame further: its weight, a slap's hit. False: nothing more to do for this hand - let go of, a leash's fist, an arm a pair told.</summary>
    private unsafe bool StepHold(HandSolve solve) {
        var set = solve.Set;
        var (actor, hands, body, local, preview, dt, rootAt, rootTurn) = (set.Actor, set.Hands, set.Body, set.Local, set.Preview, set.Dt, set.RootAt, set.RootTurn);
        var pose = set.Pose;
        var (rootScale, touched) = (set.RootScale, set.Touched);
        var (hold, side, nth) = (solve.Hold, solve.Side, solve.Nth);
        // (the second hand, on its owner's own body: where the skin's bones are is kept for the frame once read - read
        // before the first arm was posed, that arm's skin was still where the animation had it, and a hand on it went
        // there. Read again, as the arm is now)
        if(!preview && nth == 1 && hold.Actor == actor && hands[1 - side] != null) skinNow.Forget(actor);
        // (an ear / the tail / a lock of hair: where it is now - just bent by its pull this frame (the physics, before
        // the hands) - not where the UI found it before that: the hand a frame behind what it holds)
        // (only while they're still there: reading a gone character's skeletons crashed the game)
        if(hold.Loose && !hold.Releasing && ObjectAlive(hold.Actor)) looseChains.GripFromPose(hold);
        // a slap: swung back and in, the hit, and home (SlapSwing.cs)
        var slapHits = hold.Slap && SlapStep(hold, dt);
        if(!hold.Slap) hold.Weight = Math.Clamp(hold.Weight + (hold.GoesBack ? -dt / ReleaseTime : dt / (hold.Arm.NewArm == true ? ArmReachTime : ReachTime)), 0, 1);   // (eased: see the blend)
        // (held by the neck: the one held does nothing with that hand - left as the game has it. Its weight none too: let
        // go, or held another way, it starts from there - not from a hold it was never drawn in)
        if(holdPoses.LeftFree(actor, side, hold).Owner) { hold.Weight = 0; return false; }
        if(slapHits) {
            try { hold.Strike.SlapImpact?.Invoke(); } catch(Exception ex) { Log.Warning($"[hands] the slap's hit failed ({ex})"); }
            hold.Strike.SlapImpact = null;
        }
        var s = SideName[side];
        int upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), fore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), hand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
        if(!Read(pose, upper, out solve.Shoulder, out _) || !Read(pose, fore, out _, out _) || !Read(pose, hand, out _, out _)) {
            if(local) Log.Warning($"[hands] hand dropped (side {side}): its arm bones couldn't be read");
            hands.Drop(side);
            if(hold.Zone == LooseChains.HairZone) looseChains.ForgetHairIfFree(hold.Actor);
            return false;
        }
        if(hold.Leash) {
            // a leash: the arm as animated, the hand closed round the handle (the leash follows the hand)
            GripFingersPose(body, pose, side, touched, 0.1f);
            if(PalmNormal(body, pose, side, out _, out _, out var leashPalm))
                hold.Arm.IntendedPalm = rootAt + Vector3.Transform(leashPalm * rootScale, rootTurn);
            var lw = SmoothStep(hold.Weight);
            if(lw < 0.999f) BlendArm(body, pose, Subtree(body, pose, ArmTop(body, pose, side, upper)), set.BlendFrom, touched, lw);
            if(hold.Releasing && hold.Weight <= 0) hands.Drop(side);
            return false;
        }
        // (a pair's hand whose arm they told: put on as it is, none of the rest)
        if(ToldArmFor(hold, actor, local, set.PlainOnly)) {
            using(perf.Time("hands: told arm"))
                if(arms.PoseToldArm(hold, side, actor, body, pose.Live, rootAt, rootTurn, rootScale, set.BlendFrom, touched, dt)) {
                    if(hold.Releasing && hold.Weight <= 0 && !arms.ToldLeansBack(actor) && !arms.MeetReturning(actor, side)) hands.Drop(side);   // (their body back up first, their other arm back down)
                    return false;
                }
        }
        (solve.Upper, solve.Fore, solve.Hand) = (upper, fore, hand);
        // Customize+ & co change your arm / hand after us. Their turns are cancelled bone by bone at the end; their
        // sizes and shifts stay (your profile's bigger hand / longer arm) - so the hand is aimed through what they do
        // to it: how it was drawn last frame against how we posed it (its size, and where the arm's sizes put it)
        solve.Cancelling = config.CancelArmChanges && BodyFor(actor).LocalDelta != null;
        if(!solve.Cancelling) solve.HandDelta = DeltaOf(BodyFor(actor), hand);   // (measured on your character's own record, same skeleton)
        else solve.HandDelta = hold.Arm.HasWantedHand && DrawnNow(BodyFor(actor), hand, out var drawnHand) && Matrix4x4.Invert(hold.Arm.WantedHand, out var wantedUndo)
            ? wantedUndo * drawnHand : Matrix4x4.Identity;
        if(!float.IsFinite(solve.HandDelta.M11) || !float.IsFinite(solve.HandDelta.M41)) solve.HandDelta = Matrix4x4.Identity;
        // (the hand's size as drawn, for the palm's and fingers' thickness)
        solve.HandGrow = Math.Clamp((new Vector3(solve.HandDelta.M11, solve.HandDelta.M12, solve.HandDelta.M13).Length() + new Vector3(solve.HandDelta.M21, solve.HandDelta.M22, solve.HandDelta.M23).Length() +
            new Vector3(solve.HandDelta.M31, solve.HandDelta.M32, solve.HandDelta.M33).Length()) / 3, 0.5f, 2f);
        if(!float.IsFinite(solve.HandGrow)) solve.HandGrow = 1;
        return true;
    }

    /// <summary>The hand's turn eased and laid on the skin - or the whole arm worked out by APE, which has the measured skin and the grasp
    /// round a shaft. False: that did it, or the hand's left off, nothing more to do.</summary>
    private unsafe bool SwingAndTurn(HandSolve solve) {
        var set = solve.Set;
        var (actor, hands, body, local, preview, previewMesh, dt, rootAt) = (set.Actor, set.Hands, set.Body, set.Local, set.Preview, set.Mesh, set.Dt, set.RootAt);
        var pose = set.Pose;
        var (rootTurn, rootScale, touched) = (set.RootTurn, set.RootScale, set.Touched);
        var (hold, side, nth, hand, def) = (solve.Hold, solve.Side, solve.Nth, solve.Hand, solve.Def);
        // asked to slide to another skin point: gone to once this frame's arm is posed - next frame it lands there and glides over
        void SlideOn() {
            if(hold.Spot.SlideTo >= 0) { hold.Spot.ClickedVertex = hold.Spot.SlideTo; hold.Spot.ClickedCloud = hold.Spot.SlideCloud; hold.Spot.ClickedHit = hold.Spot.SlideHit; hold.Spot.AnchorWheel = float.NaN; }
            hold.Spot.SlideTo = -1;
        }
        // (the penis slapped: the hand flat on its side, fingers on along the shaft toward the tip - not stood up across it)
        if(hold.Slap && def.Kind == ZoneKind.Penis && hold.Grip.HasChain) {
            var shaftMine = SafeNormal(Vector3.Transform(hold.Grip.ShaftDirWorld, Quaternion.Inverse(rootTurn)), solve.FingerWay);
            // (whichever way along it carries on from your arm: reaching from in front of it, toward its base - from
            // behind / beside, toward the tip - never bent back at the wrist)
            if(Vector3.Dot(shaftMine, solve.PalmTarget - solve.Shoulder) < 0) shaftMine = -shaftMine;
            solve.FingerWay = SafeNormal(shaftMine - solve.PalmFace * Vector3.Dot(shaftMine, solve.PalmFace), solve.FingerWay);
        }
        // tapping a flaccid penis: the hand hangs in front of it, palm to the body, and the wrist flicks the fingers
        // onto it (PenisPat.cs - from the example)
        if(hold.Pat && !solve.Grip) PatHands.PatHandPose(hold, solve.Surface, solve.Outward, solve.PartUp, solve.Shoulder, solve.Unit, out solve.PalmTarget, out solve.PalmFace, out solve.FingerWay);
        // (the fingers lie across the palm: where they're meant to point nearly the way it faces - the very top of a breast, the palm
        // facing down onto it - which way is "forward" is a coin toss and the hand flips over. There they go the way your arm reaches)
        solve.FingerWay = ArmPlacer.FingersAcrossPalm(solve.FingerWay, solve.PalmFace, solve.PalmTarget, solve.Shoulder);
        // the hand's turn eased too: a new spot's hand shape, or the skin's facing there, came in all at once - sliding
        // over the skin (and a pair's hand, a few spots a second over the network) it flicked about. Not a slap's swing,
        // not holding hands (the two hands must stay together)
        // (fingering: its turn eased already - eased again, the fingers lagged off the way in as she moved)
        solve.FacePosed = solve.PalmFace;   // (the posed palm's facing, not eased: what it's seated along - below)
        // a hand DPS round the measured shaft / into the measured opening: the whole arm worked out for it (HandGrasp.cs) -
        // yours, or a pair's from the grasp they told
        var grasped = false;
        if(local ? GoesGrasp(hold, actor, set.PlainOnly, solve.Grip, solve.Fingering) : GoesToldGrasp(hold, actor, set.PlainOnly, solve.Grip, solve.Fingering))
            using(perf.Time("hands: grasp"))
                grasped = local ? arms.PoseGrasp(hold, side, nth == 0 && hands[1 - side] != null, actor, body, pose.Live, solve.Fingering, solve.FingerGraspDepth, solve.FingerGraspDeepest, config.PenisFit, solve.DirectedGrip ? this : null, rootAt, rootTurn, rootScale, set.BlendFrom, touched, dt)
                    : arms.PoseToldGrasp(hold, side, actor, body, pose.Live, solve.Fingering, solve.FingerGraspDepth, solve.FingerGraspDeepest, config.PenisFit, rootAt, rootTurn, rootScale, set.BlendFrom, touched, dt);
        if(hold.Finger && hold.Stroking && !hold.Releasing && (!grasped || hold.Grip.FingerIn)) dpsSounds.Finger(hold, hold.Actor, hold.Grip.GripT, hold.Part.SurfaceWorld, hold.Grip.StrokeSpeed);
        if(local && !grasped) arms.PlainGrasp(hold, side);
        if(grasped) {
            // Keep the hand's usual turn while waiting for the measured arm. No placed arm to try here.
            if(solve.DirectedGrip) AimDirectedGrip(solve, null, Matrix4x4.Identity, placed: false);
            hold.Arm.HasWantedHand = false;
            (hold.Arm.SmoothFace, hold.Arm.SmoothFingers) = (solve.PalmFace, solve.FingerWay);   // (placed below again: from here)
            // (the palm as posed: a kiss's lean carries the hand to it - Leaning.Reach)
            if(PalmNormal(body, pose, side, out _, out _, out var graspPalm)) hold.Arm.IntendedPalm = hold.Arm.TargetWorld = set.ToWorld(graspPalm);
            hold.Arm.TargetFrame = renderFrame;
            // (the measured grip still lifts the shaft with it - StrokeFollow.cs)
            if(solve.StrokeChain >= 0 && !hold.Releasing && !hold.Away && hold.Weight > .01f && !testToy.Held(hold.Actor) && Read(pose, hand, out var graspWrist, out var graspWristTurn))
                strokeFollow.Add(new StrokeFollow.StrokeLink(hold, actor, side, hold.Actor, solve.StrokeChain, solve.StrokeT, solve.StrokePoint, solve.StrokeDir,
                    set.ToWorld(graspWrist), Quaternion.Normalize(rootTurn * graspWristTurn), SmoothStep(hold.Weight), ByGrasp: true));
            if(hold.Releasing && hold.Weight <= 0 && hold.Arm.Grasp != true) hands.Drop(side);
            return false;
        }
        // on skin, the rebuilt way: the whole arm worked out and written there, the way to it and back too (ArmHold.cs)
        // (a slide's without the glide: the hand goes there over the skin by itself, as far as an arm can)
        // (the hover preview minds the other hand you really have on something. Shown stood in front of it, out of reach: placed as any other hand, below)
        if(preview) {
            if(pose.Stance == null && arms.NewArmCould(hold, actor, pose, set.PlainOnly)) {
                using(perf.Time("preview: rebuilt arm"))
                    if(arms.PreviewNewArm(hold, side, holds.ActingNow.Hands[1 - side], actor, body, pose, solve.LandedAt ?? solve.Surface, solve.OnSkin ? -solve.FacePosed : Vector3.Zero, solve.FingerWay, rootAt, rootTurn, rootScale, set.BlendFrom, out var posed)) {
                        if(posed) CaptureGhostHand(previewMesh!, body, pose, side, rootAt, rootTurn, rootScale, Matrix4x4.Identity, true);
                        (hold.Arm.SmoothFace, hold.Arm.SmoothFingers) = (solve.PalmFace, solve.FingerWay);
                        return false;
                    }
            }
        } else if(arms.NewArmFor(hold, actor, pose, local, set.PlainOnly)) {
            solve.Surface = solve.LandedAt ?? solve.Surface;
            using(perf.Time("hands: rebuilt arm"))
                if(arms.PoseNewArm(hold, side, nth == 0 && hands[1 - side] != null, actor, body, pose.Live, solve.Surface, solve.OnSkin ? -solve.FacePosed : Vector3.Zero, solve.FingerWay, rootScale, set.BlendFrom, touched, dt)) {
                    SlideOn();
                    hold.Arm.HasWantedHand = false;
                    (hold.Arm.SmoothFace, hold.Arm.SmoothFingers) = (solve.PalmFace, solve.FingerWay);   // (a slide carries the fingers on from these)
                    if(PalmNormal(body, pose, side, out _, out _, out var newPalm)) hold.Arm.IntendedPalm = set.ToWorld(newPalm);
                    hold.Arm.TargetWorld = set.ToWorld(arms.NewArmSpot(side, solve.Surface, rootScale));
                    hold.Arm.TargetFrame = renderFrame;
                    if(hold.Releasing && hold.Weight <= 0 && !(hold.Arm.NewArm == true && (arms.ArmLeansBack || arms.MeetReturning(actor, side)))) hands.Drop(side);   // (your body back up first, your other arm back down)
                    return false;
                }
        }
        SlideOn();
        // (a hand resting on someone during a DPS: the rebuilt arm or none - one that isn't kept out of them could go through
        // them. The arm left as animated - DpsRestHands.cs)
        if(hold.DpsRest) {
            ArmAsAnimated(body, pose, side, set.BlendFrom);
            if(local) Log.Warning($"[dps rest] the {new OurText(SideName[side])} hand left off: the rebuilt arm didn't take it");
            hands.Drop(side);
            return false;
        }
        // Both hands on the same spot: the one placed later rests on the back of the other.
        Vector3? stackOn = null;
        if(!hold.Slap && !hold.Pat && def.Kind != ZoneKind.Hand && hands[1 - side] is { Releasing: false, Away: false, Slap: false } under &&
           under.Actor == hold.Actor && under.PlacedAt < hold.PlacedAt && under.Arm.TargetFrame >= renderFrame - 1 && solve.PalmFace != Vector3.Zero)
            stackOn = Vector3.Transform(under.Arm.TargetWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        // aimed so the hand as drawn (after Customize+'s sizes) lands there
        var undoes = Matrix4x4.Invert(solve.HandDelta, out var handUndo);
        if(!undoes) handUndo = Matrix4x4.Identity;
        solve.HandUndo = handUndo;
        PrepareReach(solve);
        if(solve.DirectedGrip) {
            AimDirectedGrip(solve, stackOn, handUndo, placed: true);
            solve.FacePosed = solve.PalmFace;
        }
        if(!hold.Slap && !hold.Pat && def.Kind != ZoneKind.Hand && !solve.Fingering) {
            var first = hold.Arm.SmoothFace == Vector3.Zero || hold.Arm.SmoothFingers == Vector3.Zero;
            if(!first && solve.Touch) {
                var turnStep = 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * HandTurnEase);
                hold.Arm.SmoothFace = SafeNormal(Vector3.Lerp(hold.Arm.SmoothFace, solve.PalmFace, turnStep), solve.PalmFace);
                // (sliding: take the carried fingers back along the same turn to where the palm is so far.
                // Laying them flat again, or easing them separately, twists them as the facing turns.)
                hold.Arm.SmoothFingers = solve.Carried ? HandWay.Along(solve.FingerWay, solve.PalmFace, hold.Arm.SmoothFace)
                    : HandWay.TurnToward(hold.Arm.SmoothFingers, solve.FingerWay, hold.Arm.SmoothFace, turnStep, HandWay.TurnMost * Math.Clamp(dt, 0, 0.1f));
            } else {
                var turnStep = first ? 1f : 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * handDemo.Now.TurnEase);
                // (turned round to it - not a straight line between the two: for a way nearly opposite that passes through
                // nothing, and the hand snapped)
                hold.Arm.SmoothFace = first ? solve.PalmFace : TurnToward(hold.Arm.SmoothFace, solve.PalmFace, turnStep, hold.Arm.SmoothFingers);
                // The arm chooses once the collar has turned. A pair doesn't tell the way round: keep drawing theirs as before.
                if(ChooseLooseGrip && solve.LooseGrip && ChooseGrip(set))
                    solve.WrapTurn = turnStep;
                else hold.Arm.SmoothFingers = first ? solve.FingerWay : TurnToward(hold.Arm.SmoothFingers, solve.FingerWay, turnStep, solve.PalmFace);
            }
            solve.PalmFace = hold.Arm.SmoothFace;
            if(solve.WrapTurn is null) solve.FingerWay = SafeNormal(hold.Arm.SmoothFingers - solve.PalmFace * Vector3.Dot(hold.Arm.SmoothFingers, solve.PalmFace), solve.FingerWay);
        }
        // a hand resting on the surface sits on it: tilted onto the skin round it (about the palm's middle, as the skin under
        // its palm's skin - the heel of the hand, the four finger bases - slopes), then lifted along its palm's outward till
        // none of those is inside it - it lies along the skin and bridges a hollow (the small of the back) instead of sinking
        // its heel or fingers into it (SkinSurfaceGame.cs SeatHand, eased; worked out from the hand as posed before this).
        // Not on the points (as before)
        var seated = solve.Contact.Touching && hold.Spot.SurfMesh != null && !hold.Slap && !hold.Pat && !solve.Grip && !solve.LooseGrip && !solve.Fingering && !solve.Met && def.Kind != ZoneKind.Hand;
        if(!seated) (hold.Spot.SeatLift, hold.Spot.SeatSlope, hold.Spot.SeatDepths) = (0, Vector2.Zero, null);
        else if(!solve.Set.Cheap) landing.SeatHand(solve.Contact, hold, body, pose, side, solve.PalmTarget, solve.PalmFace, solve.FingerWay, SafeNormal(-solve.FacePosed, -solve.PalmFace), solve.HandGrow, solve.PalmDepth, solve.Unit, rootScale.Y, dt);
        var (seatLift, seatSlope) = seated ? (hold.Spot.SeatLift, hold.Spot.SeatSlope) : (0f, Vector2.Zero);
        // (lifted along the facing it's given, not the tilted one)
        (Vector3 Palm, Vector3 Face, Vector3 Fingers) Seated(Vector3 palm, Vector3 face, Vector3 fingers) {
            HandSeat.Turned(face, fingers, seatSlope, out var faceTurned, out var fingersTurned);
            return (seatLift > 0 ? palm - SafeNormal(face, Vector3.Zero) * seatLift : palm, faceTurned, fingersTurned);
        }
        // (lifted along its facing as posed, not eased)
        solve.PalmTarget = Seated(solve.PalmTarget, solve.FacePosed, solve.FingerWay).Palm;
        (_, solve.PalmFace, solve.FingerWay) = Seated(solve.PalmTarget, solve.PalmFace, solve.FingerWay);
        var undone = new PalmContact(solve.PalmTarget, solve.PalmFace, solve.FingerWay).BeforeDrawn(handUndo, out var shift, Stacked(stackOn));
        obstacles.ShiftOther(shift);
        (solve.PalmTarget, solve.PalmFace) = (undone.Point, undone.Facing);
        if(solve.WrapTurn is null) solve.FingerWay = undone.Fingers;
        if(undoes && solve.Fingering) {
            solve.FingerMiddleAt = Vector3.Transform(solve.FingerMiddleAt, handUndo);
            solve.FingerLastAt = Vector3.Transform(solve.FingerLastAt, handUndo);
            solve.FingerTipAt = Vector3.Transform(solve.FingerTipAt, handUndo);
            solve.FingerIndexBeside = Vector3.TransformNormal(solve.FingerIndexBeside, handUndo);
        }
        solve.Distance = solve.Reach = 0;
        solve.NewElbow = solve.Reached = default;
        return true;
    }

    // Off the skin by a hand's thickness where they meet, less as they come apart (none 8 cm off).
    private static (Vector3, float, float)? Stacked(Vector3? on) => on is { } under ? (under, .08f, .035f) : null;

    /// <summary>The collarbone turned toward where the hand's going, and which way the elbow would go.</summary>
    private unsafe void PlaceShoulder(HandSolve solve) {
        var set = solve.Set;
        var (body, dt, touched) = (set.Body, set.Dt, set.Touched);
        var pose = set.Pose;
        var (hold, side, def) = (solve.Hold, solve.Side, solve.Def);
        // (a spot or a turn that's no number: nothing's turned for it, the arm's left as animated - below)
        solve.Asked = float.IsFinite(solve.PalmTarget.LengthSquared() + solve.PalmFace.LengthSquared() + solve.FingerWay.LengthSquared());
        if(solve.Asked)
            hold.Arm.Put.FollowCollar(body, pose, side, solve.PalmTarget, set.BodyUp, config.ShoulderHelp,
                1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * config.ElbowEase), touched);
        // holding hands: the elbow back and a little out, like an arm hanging relaxed (not wherever the walk / idle
        // animation had it - near straight, that can be forward, and the arm looks broken)
        if(def.Kind == ZoneKind.Hand && hold.Joined.MeetElbow is { } posedElbow) solve.ElbowWay = posedElbow;
        else if(def.Kind == ZoneKind.Hand) solve.ElbowWay = (side == 0 ? Vector3.UnitX : -Vector3.UnitX) * 0.35f - Vector3.UnitZ - Vector3.UnitY * 0.25f;
    }

    /// <summary>One view of the bodies and the chest for all the turns tried and the arm shown.</summary>
    private void PrepareReach(HandSolve solve) {
        var (actor, body, pose) = (solve.Set.Actor, solve.Set.Body, solve.Set.Pose);
        var (hold, def) = (solve.Hold, solve.Def);
        obstacles.Gather(solve, config.ShoulderHelp > 0);
        // steady elbows: how your upper body is turned from its rest (the animation's lean / twist) - the elbow's way
        // is kept against that, so it goes with you as you lean, but an emote's arm swing doesn't drag it about
        solve.ChestTurn = phoneBodies.HandsBodyTurn;   // (a body turned by a phone: the elbow's kept way turns with it - PhoneHands.cs)
        var chestBone = BoneIndex(body, pose, "j_sebo_c");
        // (a hand on your own body: always steady - its elbow where it was, turned with your chest. Taken from the
        // animation's elbow each frame it swayed back and forth with the idle's breathing, the hand not moving at all)
        var steadyOn = config.SteadyElbows || (hold.Actor == actor && handDemo.Now.SteadyOwn);
        if(steadyOn && chestBone >= 0 && Read(pose, chestBone, out _, out var chestNow) && ReferenceModelTurn(pose, chestBone, out var chestRest))
            solve.ChestTurn = Quaternion.Normalize(chestNow * Quaternion.Inverse(chestRest));
        solve.LastPole = hold.Arm.ChestPole != Vector3.Zero ? Vector3.Transform(hold.Arm.ChestPole, solve.ChestTurn) : hold.Arm.Pole;
        // (on your own body: the elbow's way where it was, not the animation's elbow - once it has one)
        solve.OwnSteady = steadyOn && hold.Actor == actor && def.Kind != ZoneKind.Hand && !hold.Slap && solve.LastPole != Vector3.Zero;
    }

    // Out to the side, a bit down and back, steady against the chest.
    private Vector3 GripElbow(HandSolve solve) =>
        Vector3.Transform((solve.Side == 0 ? Vector3.UnitX : -Vector3.UnitX) * config.ElbowOut - Vector3.UnitY * config.ElbowDown - Vector3.UnitZ * config.ElbowBack, solve.ChestTurn);

    /// <summary>The arm to where the palm goes, its elbow by the kind of hold. False: there's none to it, the arm's left as animated.</summary>
    private unsafe bool SolveArm(HandSolve solve) {
        var set = solve.Set;
        var (actor, hands, body, preview, dt, touched) = (set.Actor, set.Hands, set.Body, set.Preview, set.Dt, set.Touched);
        var pose = set.Pose;
        var (hold, side, fore, hand, def) = (solve.Hold, solve.Side, solve.Fore, solve.Hand, solve.Def);
        // (not posed last frame - a pair too far off to pose, a hold parked for GPose - or a ghost: its elbow straight to its way)
        var fresh = preview || hold.Arm.TargetFrame < renderFrame - 1;
        solve.Swung = default;
        ResetToReference(body, pose, hand, touched);
        if(solve.Asked && ArmBonesOf(body, pose, side) is { } arm && ReadArm(pose, arm, out var now, out var collar) &&
           PalmNormal(body, pose, side, out var restNormal, out var restFingers, out var centre)) {
            var hang = HangOf(now, collar);
            solve.Shoulder = hang.Shoulder;
            solve.Reach = hang.Upper + hang.Fore;
            // (fingering puts the middle knuckle on the spot)
            if(solve.Fingering) centre = now.Wrist + restFingers;
            // Keep the elbow on the side it bends now, a bit lower (steady, on your own body: where it was).
            var elbow = new ArmPole(set.BodyUp, solve.OwnSteady ? solve.LastPole : now.Elbow - solve.Shoulder, default, default, 0, solve.OwnSteady ? 0 : config.ElbowDrop, 0, 0);
            // (the owner's swing in degrees: APE counts outward, the hold the other way)
            PalmGoal Aim(Vector3 fingers, Vector3 face) => ArmPlacer.Palm(now, centre, restNormal, restFingers, solve.PalmTarget, face, fingers, -hold.Arm.ElbowTwist);
            Vector3 Pole(in PalmGoal to) => ArmPlacer.Pole(hang, ArmPlacer.Wrist(to), elbow, default, 0);
            var reverse = false;
            if(solve.WrapTurn is { } step) {
                // Turning the fingers over moves the wrist too. Each way needs its own elbow.
                PalmGoal Way(Vector3 fingers, Vector3 face) { var to = Aim(fingers, face); return to with { Elbow = Pole(to) }; }
                var posed = new PalmContact(default, solve.FacePosed, solve.FingerWay).BeforeDrawn(solve.HandUndo, out _);
                reverse = obstacles.Prefer(pose, arm, hang, Way(posed.Fingers, posed.Facing), Way(-posed.Fingers, posed.Facing));
                // Only the chosen way turns on from the last frame, in the hand as drawn.
                var wanted = reverse ? -solve.FingerWay : solve.FingerWay;
                hold.Arm.SmoothFingers = TurnToward(hold.Arm.SmoothFingers, wanted, step, solve.FacePosed);
                var flat = hold.Arm.SmoothFingers - hold.Arm.SmoothFace * Vector3.Dot(hold.Arm.SmoothFingers, hold.Arm.SmoothFace);
                solve.FingerWay = new PalmContact(default, solve.FacePosed, SafeNormal(flat, wanted)).BeforeDrawn(solve.HandUndo, out _).Fingers;
            }
            var goal = Aim(solve.FingerWay, solve.PalmFace);
            var wristTarget = ArmPlacer.Wrist(goal);
            // the example pose's elbow, where there is one
            var around = solve.Grip || solve.Fingering;
            elbow = elbow with { Explicit = around ? GripElbow(solve) : solve.ElbowWay ?? default };
            // the example poses' elbows (ArmPoses.cs): a hand on someone else (hugging them, round their back, their
            // breasts from behind...) or reaching across yourself to your other side - the elbow out round the body
            // as posed there, by how near an example the reach is; your own same-side grips keep theirs (above)
            var acrossAt = phoneBodies.InBodyFrame(wristTarget).X;
            var crossing = hold.Actor == actor && (side == 0 ? acrossAt < -0.02f : acrossAt > 0.02f);
            if(!around && !solve.LooseGrip && def.Kind != ZoneKind.Hand && (hold.Actor != actor || crossing)) {
                var example = Vector3.Transform(ArmExamplePole(phoneBodies.OffBody(wristTarget - solve.Shoulder), side, hold.Actor == actor, out var sure), phoneBodies.HandsBodyTurn);
                elbow = elbow with { Preferred = example, Preference = sure };
            }
            var swung = (around ? config.ElbowTurn * (side == 0 ? 1 : -1) : 0) + (solve.Tune?[8] ?? 0) * solve.MirrorSide;
            elbow = new(set.BodyUp, Pole(goal), default, default, 0, 0, swung, 0);
            // (your own back - the hand round behind your waist, on its own side: the elbow out and back, more the further
            // behind. The example poses don't take it there: it stayed out at the side and the wrist bent sharply to get the
            // hand round)
            if(hold.Actor == actor && !around && !solve.LooseGrip && def.Kind != ZoneKind.Hand) {
                var inChest = Vector3.Transform(wristTarget - solve.Shoulder, Quaternion.Inverse(solve.ChestTurn));
                var outSideBack = side == 0 ? Vector3.UnitX : -Vector3.UnitX;
                elbow = elbow with {
                    Preferred = Vector3.Transform(outSideBack * 0.75f - Vector3.UnitZ * 1f - Vector3.UnitY * 0.15f, solve.ChestTurn),
                    Preference = SmoothStep(Math.Clamp((-inChest.Z - 0.03f) / 0.12f, 0f, 1f)) * 0.85f
                };
            }
            // eased between frames, so the elbow never flips over (kept whole, the part along the reach too: the reach swung there and
            // back, the elbow's where it was)
            var pole = MotionMath.EaseWay(solve.LastPole, Pole(goal), config.ElbowEase, dt);
            var got = hold.Arm.Put.Place(body, pose, arm, hang, goal with { Elbow = pole }, obstacles, fresh, touched);
            if(got.Pose.Found) {
                if(reverse) hold.Wrap.LooseFingers = -hold.Wrap.LooseFingers;
                hold.Arm.Pole = pole;
                hold.Arm.ChestPole = Vector3.Transform(pole, Quaternion.Inverse(solve.ChestTurn));
                solve.Shoulder = got.Pose.Arm.Shoulder;
                solve.Distance = got.AskedDistance;   // (letting go goes by the first reach, before the wrist made up any miss)
                solve.Swung = SwingOf(got.Pose);
                Read(pose, fore, out solve.NewElbow, out _);
                Read(pose, hand, out solve.Reached, out _);
                return true;
            }
        }
        // (no arm to it - a skeleton read wrong mid-redraw, one without such an arm, a number gone wrong: left as animated)
        ArmAsAnimated(body, pose, side, set.BlendFrom);
        hold.Arm.HasWantedHand = false;
        // (what's eased from frame to frame starts afresh: eased on from no number, it stayed none for good)
        hold.Arm.SmoothFace = hold.Arm.SmoothFingers = hold.Spot.FacingFrom = hold.Spot.SpotLag = hold.Spot.SpotLagSpeed = Vector3.Zero;
        (hold.Spot.SeatLift, hold.Spot.SeatSlope, hold.Grip.Turning) = (0, Vector2.Zero, default);
        if(set.Local && hold.Arm.Grasp == false && arms.FromGrasp(hold, side, actor, body, pose.Live, set.RootScale, touched, dt)) return false;
        if(!preview && hold.Releasing && hold.Weight <= 0) {
            hands.Drop(side);
            if(hold.Zone == LooseChains.HairZone) looseChains.ForgetHairIfFree(hold.Actor);
        }
        return false;
    }

    /// <summary>The fingers on what the hand holds, by its kind. Then whether it can go on holding it.</summary>
    private unsafe void BendFingers(HandSolve solve) {
        var set = solve.Set;
        var (actor, body, preview, dt, rootTurn, rootScale, touched) = (set.Actor, set.Body, set.Preview, set.Dt, set.RootTurn, set.RootScale, set.Touched);
        var pose = set.Pose;
        var (hold, side, upper, fore, hand, def, s) = (solve.Hold, solve.Side, solve.Upper, solve.Fore, solve.Hand, solve.Def, SideName[solve.Side]);
        if(!preview) hold.Arm.Joints = ArmJointsOf(pose, upper, fore, hand, solve.ChestTurn, solve.Swung);
        // the fingers curl toward the palm side; the thumb comes round a little less
        if(PalmNormal(body, pose, side, out solve.PalmFacing, out _, out solve.PalmAt)) {
            hold.Arm.IntendedPalm = set.ToWorld(solve.PalmAt);
            hold.Arm.TargetWorld = set.ToWorld(solve.PalmTarget);
            hold.Arm.TargetFrame = renderFrame;
            // the shaft: the hand's shape for its thickness (Grip hand logic), then each finger and the thumb onto it
            if(solve is { Grip: true, Tube: { } tube } && TableGrip(actor, body, pose, side, touched, 2f * tube.Radius, false, dt)) WrapFingers(solve);
            else if(solve.Grip || solve.LooseGrip) GripFingersPose(body, pose, side, touched, 0, solve);
            else if(solve.Fingering) {
                FingeringHand(body, pose, side, solve.FingerMiddleAt, solve.FingerLastAt, solve.FingerTipAt, solve.FingerIndexBeside,
                    FingerKnuckleBend * MathF.PI / 180, FingerMiddleBend * MathF.PI / 180, FingerLastBend * MathF.PI / 180, touched);
                // (where the hand is against her hips now: whatever moves her - or you - later this frame (a bob, a
                // lean, a crouch), the hand's put back there after it: FingerFollow)
                if(solve.HerPose != null && Read(pose, BoneIndex(body, pose, Sided.Bone("j_te_", s)), out var wristPosed, out var handPosed) && Root(hold.Actor, out var hipsRootAt, out var hipsRootTurn, out var hipsRootScale) &&
                   Read(solve.HerPose, BoneIndex(HandBody(hold.Actor), solve.HerPose, "j_kosi"), out var hipsModel, out var hipsModelTurn)) {
                    var hipsBack = Quaternion.Inverse(Quaternion.Normalize(hipsRootTurn * hipsModelTurn));
                    hold.Grip.FollowLocal = Vector3.Transform(set.ToWorld(wristPosed) - (hipsRootAt + Vector3.Transform(hipsModel * hipsRootScale, hipsRootTurn)), hipsBack);
                    hold.Grip.FollowRel = Quaternion.Normalize(hipsBack * Quaternion.Normalize(rootTurn * handPosed));
                    hold.Grip.FollowFrame = renderFrame;
                }
                // the middle fingertip as posed (and drawn): on her or not - her opening and the strokes go by it, not by
                // where it was wanted (out of reach - the arm straight - it isn't on her: nothing happens)
                if(FingerTip(body, pose, side, out var tipNow)) {
                    var tipDrawn = Vector3.Transform(tipNow, solve.HandDelta);
                    hold.Grip.FingerDepth = solve.FingerDepth;
                    hold.Grip.FingerOff = Vector3.Distance(tipDrawn, solve.FingerTipWanted) * rootScale.Y;
                    // (still reaching in, or off for now: what's drawn is blended back toward the arm as it was - not there yet)
                    hold.Grip.FingerIn = !hold.Away && hold.Weight >= 0.9f && hold.Grip.FingerOff <= FingerInWithin;
                    hold.Grip.FingerInFrame = renderFrame;
                    if(hold.Grip.FingerIn) hold.Grip.FingerInAt = clock.Elapsed.TotalSeconds;
                }
            }
            else if(hold.Pat) ExactHand(body, pose, side, side == 0 ? PatHands.PatShapeLeft : PatHands.PatShapeRight, touched);   // (tapping: the example's flat hand)
            else if(def.Kind == ZoneKind.Hand) ExactHand(body, pose, side, hold.Joined.MeetShape ?? HandInHand.HoldShape(hold.Joined.MeetLead, side), touched);
            else if(def.Kind == ZoneKind.Skin) {
                // resting on the skin: the area's hand shape (else the open hand), then each finger (and the thumb)
                // curls until it lies on it
                if(handDemo.Now.Shapes && hold.Spot.ShapeNow is { } shape) ExactHand(body, pose, side, side == 0 ? shape.Left : shape.Right, touched);
                WrapFingers(solve);
            }
            else if(solve.PartGrip != null && TouchPresets.PartShapeFor(def.Kind, hold.Actor != actor, hold.Actor != actor ? TouchPresets.ApproachOf(actor, hold.Actor, pose.Stance) : 0,
                        hold.Actor == actor && (def.Bone.EndsWith("_r", StringComparison.Ordinal) ? side == 0 : def.Bone.EndsWith("_l", StringComparison.Ordinal) && side == 1)) is { } partShape) {
                // someone else's breasts / butt, or across yourself: the fitted hand (fingers and thumb on the skin),
                // then curled onto it as it is now
                ExactHand(body, pose, side, side == 0 ? partShape.Left : partShape.Right, touched);
                WrapFingers(solve);
            }
            else if(solve.PartGrip != null) {
                PoseFingers(body, pose, side, touched, 0, solve.PartGrip.Joints, solve);
                if(solve.Tune != null) {
                    // touching the skin decides the fingers' curl then (extra curl would push them in)
                    if(!solve.Contact.Touching) foreach(var finger in Fingers)
                        Curl(body, pose, Sided.Finger(finger, s), solve.PalmFacing, solve.Tune[6], touched);
                    Curl(body, pose, Sided.Finger("oya", s), solve.PalmFacing, solve.Tune[7], touched);
                }
            }
            else {
                foreach(var finger in Fingers)
                    Curl(body, pose, Sided.Finger(finger, s), solve.PalmFacing, config.FingerCurl, touched);
                Curl(body, pose, Sided.Finger("oya", s), solve.PalmFacing, config.ThumbCurl, touched);
            }
            handReach.KeepOrLetGo(solve);
            handOverlay.NoteHand(solve, handPoints);
        }
    }

    /// <summary>The hand blended in or out, a slap swung, Customize+'s turns undone - or the ghost's hand taken down.</summary>
    private unsafe void FinishHand(HandSolve solve) {
        var set = solve.Set;
        var (actor, hands, body, preview, previewMesh, rootAt, rootTurn, rootScale, starts) = (set.Actor, set.Hands, set.Body, set.Preview, set.Mesh, set.RootAt, set.RootTurn, set.RootScale, set.Starts);
        var pose = set.Pose;
        var touched = set.Touched;
        var (hold, side, upper, hand) = (solve.Hold, solve.Side, solve.Upper, solve.Hand);
        if(preview) {
            if(touched.Contains(hand)) {
                using var capture = perf.Time("preview: mesh capture");
                CaptureGhostHand(previewMesh!, body, pose, side, rootAt, rootTurn, rootScale, solve.HandDelta, solve.Cancelling);
            }
            return;
        }
        // blend in / out: between the animation's arm and ours
        var w = hold.Slap && !hold.Strike.SlapHit ? hold.Weight : SmoothStep(hold.Weight);
        var blendsFrom = set.BlendFrom;
        if(hold is { Slap: true, Strike.Swing: { } swinging }) {
            // (the arm's on the spot: each joint swung back from there, the body a little with it)
            var heading = Read(pose, BoneIndex(body, pose, "j_sebo_c"), out _, out var chestIs) ? Quaternion.Normalize(chestIs * Quaternion.Inverse(RestTurn(pose, BoneIndex(body, pose, "j_sebo_c")))) : Quaternion.Identity;
            var away = SwingSlap(body, pose.Live, side, swinging, hold.Strike.SlapHit, -solve.PalmFace, heading, touched);
            var turns = set.SlapTurns == side;
            var turned = swinging.Turn(turns ? away * w : 0, turns && hands[1 - side] == null);
            if(turned > 1e-4f) {
                TurnUpperBody(actor, body, pose, heading, new Vector3(-turned, 0, 0), side == 0 ? 1 : -1, starts, touched);
                // (the other arm's gone with it: what that hand blends in from / out to)
                if(hands[1 - side] != null) {
                    if(ReferenceEquals(set.BlendFrom, starts)) {
                        set.BlendFrom = spares.Starts();
                        foreach(var (index, start) in starts) set.BlendFrom[index] = start;
                    }
                    foreach(var index in Subtree(body, pose, ArmTop(body, pose, 1 - side, BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[1 - side])))))
                        if(BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) set.BlendFrom[index] = *bone;
                }
            }
            if(!hold.Strike.SlapHit && swinging.SlapFrom(body, pose.Live) is { } armWas) blendsFrom = armWas;
        }
        if(w < 0.999f) BlendArm(body, pose, Subtree(body, pose, ArmTop(body, pose, side, upper)), blendsFrom, touched, w);
        if(hold is { Slap: true, Strike.Swing: { } slapWay }) slapWay.SlapNote(body, pose.Live, Subtree(body, pose, ArmTop(body, pose, side, upper)));
        // Customize+'s own turns on the arm bones (carried down to the hand and fingers) undone, so the arm is
        // drawn just as posed here. After the blend - so what's measured next frame (the hand as wanted against as
        // drawn) is the arm as it really is - and blended in / out with it: letting go, its turns come back
        // smoothly instead of all at once when the hand's gone
        if(solve.Cancelling) {
            var tree = Subtree(body, pose, upper);
            using var lentPlain = Spare.Array(w < 0.999f ? tree.Length : 0, out hkQsTransformf[] was);
            var plain = w < 0.999f ? was : null;
            if(plain != null) {
                for(var k = 0; k < tree.Length; k++) {
                    var bone = BoneAt(pose, tree[k], hkaPose.PropagateOrNot.DontPropagate);
                    if(bone != null) plain[k] = *bone;
                }
            }
            hold.Arm.HasWantedHand = CancelAfterUs(BodyFor(actor), body, pose.Live, upper, hand, out hold.Arm.WantedHand);
            if(plain != null)
                for(var k = 0; k < tree.Length; k++) {
                    var bone = BoneAt(pose, tree[k], hkaPose.PropagateOrNot.DontPropagate);
                    if(bone == null) continue;
                    *bone = Blend(plain[k], *bone, w);
                }
            // (fingering: where the wrist is against her hips taken again - as set now, Customize+'s turns undone. Taken
            // before that, putting the hand back on her hips later undid the undoing: the hand drawn a clavicle's
            // stretch off - and past 30 cm left as it was, so it flicked between the two)
            if(hold.Finger && hold.Grip.FollowFrame == renderFrame) FingerFollowNote(hold, body, pose.Live, side, rootAt, rootTurn, rootScale);
        }
        var fromGrasp = set.Local
            ? hold.Arm.Grasp == false && arms.FromGrasp(hold, side, actor, body, pose.Live, rootScale, touched, set.Dt)
            : hold.Arm.Grasp == true && hold.Arm.GraspTold == null && arms.FromToldGrasp(hold, side, actor, body, pose.Live, rootScale, touched, set.Dt);
        if(fromGrasp && hold.Releasing) return;
        if(solve.StrokeChain >= 0 && !hold.Releasing && !hold.Away && w > .01f && !testToy.Held(hold.Actor) &&
           Read(pose, hand, out var wristAt, out var wristTurn))
            strokeFollow.Add(new StrokeFollow.StrokeLink(hold, actor, side, hold.Actor, solve.StrokeChain, solve.StrokeT, solve.StrokePoint, solve.StrokeDir,
                set.ToWorld(wristAt), Quaternion.Normalize(rootTurn * wristTurn), w, ByGrasp: fromGrasp));
        if(hold.Releasing && hold.Weight <= 0) {
            hands.Drop(side);
            if(hold.Zone == LooseChains.HairZone) looseChains.ForgetHairIfFree(hold.Actor);
        }
    }

    /// <summary>Both hands are on: what was posed is noted, for a frozen pose and for whoever poses the body after the hands.</summary>
    private unsafe void LeaveBody(HandSet set, List<nint> followed) {
        var (actor, hands, body, afterKiss, preview, starts, touched) = (set.Actor, set.Hands, set.Body, set.AfterKiss, set.Preview, set.Starts, set.Touched);
        var pose = set.Pose;
        if(!ReferenceEquals(set.BlendFrom, starts)) spares.Back(set.BlendFrom);
        if(preview) { spares.Back(starts); spares.Back(touched); return; }
        // remember what was written on top of what, so a frozen pose doesn't stack it
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            // (crouched before us: the game's pose under both - the crouch's record kept where we didn't change it)
            var under = set.CrouchBases != null && set.CrouchBases.TryGetValue(index, out var crouchBase) ? crouchBase : start;
            if(touched.Contains(index)) body.Last[index] = new Written { Valid = true, Base = under, Result = *bone };
            else if(!afterKiss && set.CrouchedNow?.Contains(index) != true && !Lowered(actor, index)) body.Last.Remove(index);
        }
        // (what the hands posed this frame: the leash's bends and the phone, later in the frame, carry on from it - they
        // used to put the whole upper body back as the game had it first, wiping a grab with the other hand)
        var posedNow = handFrame.Claim(actor);
        if(set.SlapTurns < 0) posedNow.UnionWith(touched);
        else {
            // (the body only turned under it: whatever else is posed on it goes on from there. The other arm: only if its hand's doing something)
            NoteLowered(actor, touched);
            for(var side = 0; side < 2; side++) {
                if(side != set.SlapTurns && hands[side] is not { Weight: > 0 }) continue;
                var slapUpper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", SideName[side]));
                if(slapUpper >= 0) foreach(var index in Subtree(body, pose, ArmTop(body, pose, side, slapUpper))) if(touched.Contains(index)) posedNow.Add(index);
            }
        }
        spares.Back(starts);
        spares.Back(touched);
        if(!followed.Contains(actor)) followed.Add(actor);
        foreach(var h in hands) if(h != null && !followed.Contains(h.Actor)) followed.Add(h.Actor);
    }

    /// <summary>Where an arm's posed from: the collarbone (it's turned toward a far reach), else the upper arm.</summary>
    internal unsafe int ArmTop(Body body, PoseView pose, int side, int upper) {
        var collar = BoneIndex(body, pose, side == 0 ? "j_sako_l" : "j_sako_r");
        return collar >= 0 ? collar : upper;
    }
}
