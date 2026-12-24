using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// PR 96's arm beside ours, to compare them in game: Settings.ArmRebuild on = ours (ArmHold.cs, ArmReach.cs), off = PR 96's
// hands as upstream 0.1.1824 has them - everything in this folder. Its own files are as they came; what it changed in ours is
// here as a second copy named ...96 (Hands96.cs of Hands.cs and so on), and ours goes to it where it asks for arm96.
// Taking one side out again: PR 96's - this folder, every line with arm96 / By96 / ArmEnd / HandSetBy96, and the words
// "partial" on the types below. Ours - the ...96 copies back over the ones they're of.
public sealed partial class Plugin {
    /// <summary>PR 96's side this frame (Settings.ArmRebuild off). Off as well while a pair's told arm is posed: that's ours on
    /// either side.</summary>
    private static bool arm96;
    private static readonly int handDemoWay = 3;         // (upstream's /slappy hand demo: the fingers' way - its default, straight on from the forearm)
    private static readonly bool PlainSwing96 = false;   // (upstream's PlainSwingOn: the elbow swing on yourself only)

    private DateTime armSwitchedAt;                // (the setting changed, your hands still easing out on the side they were on; default: not switching)
    private const float ArmSwitchLongest = 1.5f;   // seconds they get for it (ReleaseTime): hands not posed just then never get there

    /// <summary>(Once a frame, before any bone's touched) which arm it is now. Switched over: your hands resting on skin are let
    /// go first, by the side that posed them, and the skins are read again as the other side reads them - nothing one side
    /// worked out is there for the other.</summary>
    private void WhichArm() {
        if(arm96 == !config.ArmRebuild) { armSwitchedAt = default; return; }
        if(armSwitchedAt == default) armSwitchedAt = DateTime.UtcNow;
        var over = (DateTime.UtcNow - armSwitchedAt).TotalSeconds > ArmSwitchLongest;
        var resting = LetGoResting(hands, over);
        foreach(var set in gposeHands.Values) resting |= LetGoResting(set, over);
        if(resting) return;
        armSwitchedAt = default;
        arm96 = !config.ArmRebuild;
        skins.Clear();
        skinUpgrades.Clear();
        armTubeRest.Clear();
        underMesh = null;
        foreach(var body in bodies.Values) body.SkinPlaces = null;
        foreach(var body in handBodies.Values) body.SkinPlaces = null;
        foreach(var remote in remotes.Values)
            foreach(var hold in remote.Hands)
                if(hold is { ClickedRest: not null }) (hold.ClickedCloud, hold.ClickedVertex, hold.ClickedHit) = (null, -1, default);   // (looked up again on their new skin)
        // (the ghost, what the mouse was on, and the arms as they were last drawn)
        Array.Clear(previewHolds);
        handPreviewResult = null;
        previewLandingCloud = null;
        ForgetArmFound();
        (lastPick, lastPickAt) = (null, default);
        ResetSlidePick();
        pickNoLoose = 0;
        metArms.Clear();
        metArms96.Clear();
        drawnArms.Clear();
        DropArmHands();
        armTrunk.GiveUp();
        (armTrunk.From, armTrunk.To, armTrunk.Now, armTrunk.Share) = (default, default, default, 1);
    }

    /// <summary>Lets go of the hands resting on skin. Whether any is still easing out (<paramref name="now"/>: dropped, not waited for).</summary>
    private bool LetGoResting(HandHold?[] set, bool now) {
        var resting = false;
        for(var side = 0; side < set.Length; side++) {
            if(set[side] is not { World: false } hold || ZoneDef.All[hold.Zone].Kind != ZoneKind.Skin) continue;
            if(!hold.Releasing) LetPartGo(hold);
            hold.Releasing = true;   // (the mouse may still have it)
            if(now) set[side] = null;
            else resting = true;
        }
        return resting;
    }

    /// <summary>Whether PR 96's side poses this set of hands - done then. Not a pair's told an arm of ours: that's shown as told.
    /// A hold the other side has posed starts afresh here.</summary>
    private unsafe bool HandSetBy96(nint actor, HandHold?[] hands, bool local, List<nint> followed, bool legs, bool afterKiss,
        hkaPose* previewPose, GhostMesh? previewMesh, float previewStep) {
        var told = !local && arm96 && (hands[0] is { } left && (left.Told != null || left.GraspTold != null) || hands[1] is { } right && (right.Told != null || right.GraspTold != null));
        foreach(var hold in hands) {
            if(hold == null) continue;
            if(hold.By96 is { } was && was != (arm96 && !told)) hold.Afresh(local);   // (not one just made: it may go on from the last one's arm - BlendArcs)
            hold.By96 = arm96 && !told;
        }
        if(!arm96) return false;
        if(!told) {
            ApplyHandSet96(actor, hands, local, followed, legs, afterKiss, previewPose, previewMesh, previewStep);
            return true;
        }
        arm96 = false;
        try { ApplyHandSet(actor, hands, local, followed, legs, afterKiss, previewPose, previewMesh, previewStep); } finally { arm96 = true; }
        return true;
    }

    private sealed partial class HandHold {
        public bool? By96;   // (which side posed it last; null: none yet)

        /// <summary>What a side worked out for this hold forgotten - not what it's on, nor what a pair was told.</summary>
        public void Afresh(bool own) {
            // both sides'
            TargetFrame = -1;
            (Anchor, Near, AnchorSign, NearSign, AnchorCloud, AnchorWheel, AnchorFacing) = (null, null, null, null, null, float.NaN, default);
            (SpotLag, SpotLagSpeed, FacingFrom, FacingBlend) = (default, default, default, 1);
            (SmoothFace, SmoothFingers, SkinSpot, SkinFacing, HasSkinSpot) = (default, default, default, default, false);
            (Preset, PresetVertex, PresetApproach) = (null, -2, -1);
            (Shoulder, Pole, ChestPole, Joints, HasRoll, HasWantedHand) = (Quaternion.Identity, default, default, default, false, false);
            (ShoulderGuess, SwingFrame, ElbowSwing, ElbowSwingCost, ElbowSwingParts) = (0, 0, 0, 0, default);
            (HasArmSwing, HasNaturalTwist, NaturalRoll, NaturalAngles, ArmGoal) = (false, false, null, null, null);
            Array.Clear(Curl);
            Array.Fill(CurlGoal, float.NaN);
            // ours
            (SurfMesh, SurfCloud, SurfNear, SurfTried, SurfTri, ClickedHit, SlideHit, SlideTo, SlideCloud) = (null, null, null, null, -1, default, default, -1, null);
            (ElbowWay, ReachScore, ReachOut, ReachBackFor, ReachMoveDue, ReachSearchDue) = (default, 0, false, 0, false, false);
            (SeatLift, SeatSlope, SeatDepths, Way, RoundWayWas) = (0, default, null, default, default);
            (NewArm, Grasp, GraspWaited, MeetNot) = (null, null, 0, null);
            if(own) (Told, GraspTold, Meet) = (null, null, default);
            // PR 96's
            Array.Clear(CurlSpeed);
            Array.Clear(JointSpeed);
            Array.Clear(JointCurl);
            Array.Fill(JointGoal, float.NaN);
            BlendArcs.Clear();
            (AfterOther, SmoothOut, SkinBone, Rested, FingersOnSkin) = (false, default, -1, 0, default);
            (Coming, CameFrom, ComeArcs, ReachFor, ReachWait, RoundSwing, RoundTurn, RoundAcross) = (1, null, null, 0, 0, 0, 0, default);
            (RoundFar, RoundBand, RoundSwings, RoundOver, RoundSweeps, RoundPass, RoundUpper, RoundFore) = (null, null, null, false, 0, 0, default, default);
            (RoundGone, RoundKnuckles, RoundKnuckleWas) = (0, Quaternion.Identity, Quaternion.Identity);
            (ArmPole, Unwinds, WristStep, WristDrawn, WristAxis) = (default, false, 0, default, default);
            (SwingWay, SwingGoalWay, HasElbowSwing, Outline, SwingRound, SwingRoundAge, ShoulderBias, SwingJumpWait) = (default, default, false, null, null, 0, 0, 0);
            (SwingPrices, SwingZero, SwingFrom, SwingLong, SwingAge, SwingSpeed, HandInChest, HasHandInChest) = (null, default, default, 0, 0, 0, default, false);
            (NearRow, NearPatches, OwnFingers, OwnPalm, OwnPalmAt, OwnLift, HandUndo) = (null, null, default, default, default, 0, Matrix4x4.Identity);
            (LandPalm, LandPalmAt, PlainFingers, PlainNormal, PlainPalm, FingerTurn, ShoulderLeft) = (default, default, default, default, default, 0, Quaternion.Identity);
            (FingerPrice, FingersFor, RestVertex, RestFor, RestCloud, RestTries, RestTry, RestBest, RestMoves) = (0, -2, -1, -2, null, null, 0, -1, 0);
            (RestSlid, RestLanding, SpotWas, ClickedWas, SpotWasIn, RestBestPrice) = (false, false, -1, -1, null, 0);
            (PresetWay, PresetShare, Shape, ShapeSet, GlidePush, RoundWay, ForeWay, KeptWay) = (default, 0, null, false, default, default, default, default);
        }

        public readonly float[] CurlSpeed = new float[5];   // (how fast each is easing there)
        public readonly float[] JointSpeed = new float[15];
        public readonly float[] JointGoal = Array.ConvertAll(new float[15], _ => float.NaN);   // closing joint by joint: each digit's knuckle, middle and tip joint - where each was last worked out to touch
        public readonly float[] JointCurl = new float[15];   // ...and eased there
        public bool AfterOther;              // (posed after its owner's other arm: it's been on that arm)
        public Vector3 SmoothOut;           // resting on the skin: the skin's facing under the hand as eased (their model space; zero: not yet)
        // (...your own: kept against the bone that skin's on - and the fingers' way with it, as picked)
        public int SkinBone = -1;
        public float Rested;                // (seconds since it landed)
        public Vector3 FingersOnSkin;
        // on its way there (ReachRound.cs): 0 - 1 from where it just was, that arm (each bone against the chest)...
        public float Coming = 1;
        public (int Index, Vector3 At, Quaternion Turn)[]? CameFrom;
        public Dictionary<int, (Quaternion Turn, int Frame)>? ComeArcs;
        public float ReachFor, ReachWait, RoundSwing, RoundTurn;   // (...how long it takes, how long it waited to start, the elbow swung out of you on the way, and how far round it goes from the one arm's side to the other's)
        public Vector3 RoundAcross;         // (...the line that's counted from, against your body)
        public float[]? RoundFar;           // (...your body's outline as it set off...)
        public Vector3[]? RoundBand;        // (...and the way round it, against that outline)
        public float[]? RoundSwings;        // (the elbow's swing at each step along it)
        public bool RoundOver;              // (...past its own shoulder joint: kept to the front of it)
        public float RoundSweeps;           // (the way's sweeps owed: what's left of one goes on to the next frame)
        public int RoundPass;               // (...and how many it's had: each the other way along it)
        public (Quaternion Turn, float Over) RoundUpper, RoundFore;   // (...how the way turns the upper arm and the forearm: AimedOn)
        public float RoundGone;                    // (...and how far along it was last frame)
        public Quaternion RoundKnuckles = Quaternion.Identity, RoundKnuckleWas = Quaternion.Identity;   // (the hand turned at the wrist on the way, its knuckles out of you: as drawn last, and as it was to be)
        public float Here => MathF.Min(Weight, Coming);
        public bool Waiting => Here < 0.1f && !Releasing && !Away;   // (hardly off yet: what's picked now is taken at once - after, the arm's under way to it. Not on its way back)
        public Vector3 ArmPole;             // the elbow's way as the game's arms have it (left arm, against your chest: ArmNatural.cs)
        public bool Unwinds;               // (the forearm on its way back round from past a half turn: SplitWristTurn)
        public float WristStep;             // (your own hand on you: the hand's turn off the forearm as drawn goes this far a frame at most, radians - 0: at once)
        public Quaternion WristDrawn;       // (...that turn as drawn last frame - roll and bend - and the forearm's line then)
        public Vector3 WristAxis;
        public Dictionary<int, (Quaternion Turn, int Frame)> BlendArcs = new();   // blending in / out: each bone's turn between the two arms last frame (BlendArc.cs)
        public Vector3 SwingWay, SwingGoalWay;     // plain holds: the elbow's way and where it's swinging to, in the chest's frame (ElbowSwingFor)
        public bool HasElbowSwing;
        public ArmOutline? Outline;                // (...finer, for how deep the arm is in you: ReadOutline)
        public float[]? SwingRound;                // (your own body's outline, for the arm to stay out of: BodyRoundNow...)
        public float SwingRoundAge;                // (...and how long ago it was read, seconds)
        public float ShoulderBias;                 // (...how far the posed shoulder's been off the one estimated for the swing, degrees)
        public float SwingJumpWait;                // (...seconds till the elbow may jump to another way again)
        public float[]? SwingPrices;               // (...your own body: every way's price over the last breaths, round from SwingZero,
        public Vector3 SwingZero, SwingFrom;       //  the wrist by SwingFrom: both in the chest's frame)
        public int SwingLong;                      // (...the long way round to where it's going: 1 or -1, the short one 0)
        public float SwingAge, SwingSpeed;         // (...seconds it's been there, and how fast the elbow's going)
        public Quaternion HandInChest;             // (plain holds: the hand's turn as posed last frame, in the chest's frame)
        public bool HasHandInChest;
        public NearPoints? NearRow;         // (Near's points, in a row - PoseReads.cs)
        public SkinNear? NearPatches;       // (your own hand on you: the patches of your drawn skin round it - SkinMesh.cs)
        public Vector3 OwnFingers, OwnPalm, OwnPalmAt;        // resting on your own skin: the fingers' way and the palm's as the hand shape has them (zero: not so held)
        public float OwnLift;                      // (...how far off the skin the palm's middle is)
        public Matrix4x4 HandUndo = Matrix4x4.Identity;   // (...and from the hand as drawn to as posed: Customize+'s sizes undone)
        public Vector3 LandPalm, LandPalmAt;       // (...just landed: the palm's way and place once it's glided there - zero: it's been picked for)
        public Vector3 PlainFingers, PlainNormal, PlainPalm;   // (your hand at rest: its fingers' way, its palm's, and its palm from its wrist)
        public float FingerTurn;                   // (...and how far round the palm they're turned from that, so your arm can do it: PickFingers)
        public Quaternion ShoulderLeft = Quaternion.Identity;   // (...and what's left of the collarbone's turn to the reach: picked for where it'll be)
        public float FingerPrice;                  // (...the arm's price there, as picked - for the log)
        public int FingersFor = -2;                // (...the spot that was picked for)
        // your own skin: a spot your arm has no good way to (the back of your other shoulder: straight through your neck) - the hand
        // rests on the nearest it has one to instead (ElbowSwing.cs, FindRest)
        public int RestVertex = -1, RestFor = -2;  // (that spot, none: -1; the clicked one it was looked for)
        public SkinCloud? RestCloud;
        public List<int>? RestTries;               // (the spots still to try, a few a frame: nearest first)
        public int RestTry, RestBest = -1, RestMoves;   // (RestMoves: how often it was sent to one for this click)
        public bool RestSlid;                      // (looked for because it was slid on from another such spot)
        public bool RestLanding;                   // (sent to one, not priced there yet)
        public int SpotWas = -1, ClickedWas = -1;  // (last frame's spot, and the one clicked)
        public SkinCloud? SpotWasIn;
        public float RestBestPrice;
        public int SpotVertex => ClickedVertex >= 0 && RestVertex >= 0 && RestCloud == ClickedCloud ? RestVertex : ClickedVertex;   // the skin point it's on
        public Vector3 PresetWay;           // the fingers' way there (the body's left / up / forward), mixed with the areas next to it
        public float PresetShare;           // how much of the skin round the spot has a hand shape (the rest: the fingers follow the arm)
        public TouchPreset? Shape;          // the fingers' own pose: the area's where the hand last rested (kept while it's dragged about)
        public bool ShapeSet;
        public Vector3 GlidePush;           // (gliding over to a new spot: how far it's pushed out of your skin on the way, this frame's - eased)
        public Vector3 RoundWay;            // which way round a rounded part the fingers went last (kept: not flipped by a hair)
        public Vector3 ForeWay, KeptWay;    // (the hand demo: the forearm's way last frame; the fingers' way carried over the skin)
    }

    private sealed partial class ArmTrack {
        public int Spot = -1, Rest = -1;   // (the skin point clicked; the one it rests on instead)
        public float Price;                // (your own skin: what the arm there costs, as picked)
    }

    private sealed partial class Body {
        public SkinPlaces? SkinPlaces;            // (its skin's bones in that skeleton - PoseReads.cs)
    }

    private sealed partial class SkinVertex {
        public bool TwoSided;                    // another point right on it faces the other way (a hair card's back): its own normal can't tell its outside
        public bool Lined;                       // (belly, thighs, butt, breasts) ...the same, or close behind it: something worn, modelled with its inside
        public bool ArmEnd;                      // the forearm by the wrist, and the hand: there for a hand put on that arm and for the mouse on yourself - for nothing else (never one on our side)
    }

    private sealed partial class SkinCloud {
        public bool By96;         // (read as PR 96 reads it: LoadSkin96)
        public SkinFlat? Row;     // (Vertices in a row, for the reads that go through thousands of them: SkinTrack.cs)
        public SkinMesh? Mesh;   // your own: its drawn triangles too, for your own hand to lie on (SkinMesh.cs)
    }

    private sealed partial class Press {
        public Vector2 SlidMouse;         // (where the mouse was when it was last looked at where to)
        public int Arm = -1;              // (sliding over your own skin: the arm of yours it has been on - 0 left, 1 right)
        public bool ByShoulder;           // (...and whether it's been on the shoulder that arm hangs from)
    }
}
