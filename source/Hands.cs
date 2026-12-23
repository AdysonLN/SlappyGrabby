using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// "Grab with hands": your own character reaches out and grabs the part with a hand - the arm bends to put the palm
// just off the surface, facing it, and the fingers curl. Out of reach, the normal mouse grab is used instead.
// Everything is done on your own bones after the game has posed you, like the jiggles.
public sealed partial class Plugin {
    private sealed class HandHold {
        /// <summary>The same hold, as its own (GPose: taken onto the actors there - the one going is left as it is).</summary>
        public HandHold Copy() => (HandHold)MemberwiseClone();
        public DateTime SlidAt;              // (dragged over the skin: when it last landed again - at most ~12 a second)
        public DateTime PlacedAt = DateTime.UtcNow;   // (when it took hold: the one placed last is the undress key's)
        public int Side;                    // 0 = left hand, 1 = right hand
        public nint Actor;                  // whose part
        public int Zone;
        public Vector3 SurfaceWorld, OutwardWorld, UpWorld;   // the part's spot, facing and its body's up
        public bool HasChain;                       // the penis: where the hand holds it on the shaft (world) and the body's size
        public Vector3 ChainBase, ChainTip;
        public float GripT = 0.279f, StartT;        // how far along the shaft the hand is (0 base .. 1 tip) - stroking moves it
        public Vector3 BendWorld, StartBend;        // how far the hand has pulled the shaft sideways (world)
        public bool GripFromRender;                 // the shaft's grip point / direction below come from the bone update
        public Vector3 GripPointWorld, ShaftDirWorld;
        public Vector3 RestDirWorld;                // the shaft's direction unbent (strokes are measured along it)
        public float ShaftScale = 1f;               // its bones' scale x the body's scale (Customize+, height): the tube grows with it
        public float ShaftLength = 0.15f;
        public Vector3 LastBend;                    // the bend last frame (the tip lags behind changes - its wiggle)
        public float Size = 1f;
        public bool HasTarget;
        public float Weight;                // 0..1: blends in when grabbing, out when letting go
        public bool Releasing;
        public bool Test;                   // held from the Tuning window, not the mouse
        public bool Titjob;                 // on your own breast for a titjob (Tits.cs): only that ending lets go of it
        public bool Fondle;                 // on a pair of breasts for Grab Tits (GrabTits.cs): only that ending lets go of it
        public readonly float[] CurlGoal = { float.NaN, float.NaN, float.NaN, float.NaN, float.NaN };   // (where each finger was last worked out to touch)
        public readonly float[] Curl = new float[5];   // (the four fingers, then the thumb)   // each finger's smoothed curl (0 = the example pose, 1 = wrapped in)
        public float PreviewStep;
        public bool PreviewWrapNow;
        public long PreviewWrappedAt;
        public Vector3 PreviewWrapContact;
        public Vector3 PreviewFrom;         // (the ghost: the contact this hold was made for)
        public int ChainIndex = -1;         // penis: the chain the hand is on
        public bool Away;                   // out of reach for now (let go; takes hold again when back in reach)
        public float FarFor;                // how long it's been out of reach (s)
        public Vector3 KeptOffset, KeptTurn;   // the part's pull while away, to put back
        public float KeptBulge;
        public int ClickedVertex = -1;      // the skin point clicked: the hand lands there (breasts / butt)
        public Vector3 SpotLag, FacingFrom;  // moving to a new spot: what's left of the way from the old one (fading)
        public float FacingBlend = 1;
        public Vector3 SpotLagSpeed;          // (the glide's own speed - it carries on from one landing to the next)
        public Vector3 SmoothFace, SmoothFingers;   // the hand's turn as eased (zero: not yet)
        public float GripGoal = float.NaN;  // the penis: where along it the hand is sliding to (middle-drag)
        public SkinCloud? ClickedCloud;
        public Vector3 Pole;                // which way the elbow bends (eased)
        public Vector3 ChestPole;           // the same, against your upper body at rest (steady elbows: kept there as you lean / turn)
        public float Roll;                  // the forearm's roll last frame (keeps it from flipping sides)
        public int GripThumb;               // the penis grip: the thumb toward its tip (+1) or its base (-1); 0 not yet chosen
        public float GripAround;            // the penis grip: where round the shaft the hand is (radians, in its frame) - eased
        public bool GripAroundKnown;
        public DateTime? GripWrongSince;    // the penis grip: since when the thumb's end has been the wrong one for the hand's side
        public DateTime GripFlipAt;         // the penis grip: when it last turned over to the other end (eased from what it was)
        public Vector3 GripFlipPalm, GripFlipFingers, GripLastPalm, GripLastFingers;
        public bool GripFlipping, GripHasLast;
        public DateTime GripAt;
        public bool HasRoll;
        public float ArmSwing;              // natural arms (the penis grip): the elbow swung round the shoulder-to-wrist line from Pole (degrees; searched near last frame's)
        public bool HasArmSwing;
        public ArmSwing Swing;                     // plain holds: the elbow's way and where it's swinging to, in the chest's frame (ElbowSwingFor)
        public float ElbowSwing;                   // (...and how far that's swung off the way it'd have, radians - for the log)
        public float ElbowSwingCost;               // (...and how bad that swing still is: wrist past its easy bend, arm in a torso - for the log)
        public Vector3 ElbowSwingParts;            // (that cost's wrist, torso and shoulder parts - for the log)
        public float ShoulderGuess;                // (...the shoulder past its range as worked out for the swing, degrees)
        public int SwingFrame;                     // (...the frame that and the reach below are from)
        public float ReachScore;                   // plain holds: how far past what an arm does the spot is (ArmReaching.Reach; 1: the limit)
        public bool ReachOut;                      // (...out of reach: the arm's kept calm - no re-aiming, the elbow where it is - while the hand lets go)
        public float ReachBackFor;                 // (...let go of for that: seconds the spot's been well back in reach)
        public string ReachWhy = string.Empty;     // (...and what it was out of reach by, for the log)
        public int SlideTo = -1;                   // resting on the skin: the skin point it's asked to slide to - gone to (ClickedVertex) only if the arm reaches it
        public SkinCloud? SlideCloud;
        public float? ArmGoal;              // (...crossing over to another side the wrist can do: the swing it's going to,
        public int ArmWay;                  // and which way round: +1 / -1)
        public float NaturalTwist;          // (...the hand's twist the wrist was last asked for, degrees: the next kept within half a turn of it)
        public bool HasNaturalTwist;
        public float? NaturalRoll;          // (...the forearm's roll and the hand's angles as posed last frame: neither turns
        public Vector3? NaturalAngles;      // more than 720 degrees a second from them - a let-go or turn-over blended, not snapped)
        public float ElbowTwist;
        public Vector3 SkinSpot, SkinFacing;   // (where the hand last was on the skin and its facing there - target's model space)
        public bool HasSkinSpot;
        public Vector3 AnchorFacing;   // (the anchored skin's facing the last time it was clear - target's model space: SkinTrack.cs)
        public float ElbowTwistSeen;   // (the twist the elbow was last eased with: moved since - put there at once, not eased after)
        public bool OwnBody;                // resting on its owner's own body (then its own arm's skin isn't what it touches)            // the wheel: the elbow turned round (degrees) - to correct the arm
        public Quaternion Shoulder = Quaternion.Identity;   // the collarbone's turn toward the reach (eased)
        public int[]? Anchor, Near;         // breasts / butt: the skin points the hand landed on / the skin round them
        public SkinCloud? AnchorCloud;
        public float[]? AnchorSign, NearSign;   // each one's facing sign (out of the body), from the skin round it
        public float AnchorWheel = float.NaN;   // the butt: the wheel's slide when anchored (changed: land again)
        public SurfaceHit ClickedHit;       // where on the skin's surface ClickedVertex was clicked (no Mesh: it wasn't - a pair's, the mirrored hand's, a hug's...)
        public SurfaceHit SlideHit;         // (...and SlideTo)
        public SurfaceMesh? SurfMesh;       // resting on the skin: the surface it landed on (SkinSurfaceGame.cs AnchorSurface) - not the skin's Surface now: land again; null: on the points
        public SkinCloud? SurfCloud;
        public int SurfTri = -1;            // (...the triangle it's on and its corners' weights there, which way it faces against the
        public Vector3 SurfBary;            // surface's outward (+1 / -1: a sheet's side), and the surface's vertices round it - for the palm and fingers)
        public int SurfSign = 1;
        public int[]? SurfNear;
        public SurfaceMesh? SurfTried;      // (the surface it last tried to land on: one it couldn't isn't tried again every frame)
        public bool ReachMoveDue;           // (landed on the surface, not yet checked for being a little too near its shoulder: SurfaceReachGate, once a landing)
        public bool ReachSearchDue;         // (...the frame's judging says it is: the spots round it aimed next frame, the nearest the arm reaches taken)
        public float ReachDueFor;           // (...waiting since the landing / the move for an aim that's settled: seconds, frames - ReachWaitMost at most)
        public int ReachDueFrames;
        public float ReachGateScore;        // (...the judging that sent it looking round, and on which frame)
        public string ReachGateWhen = string.Empty;
        public Vector3 ReachUndoWas = new(float.NaN);   // (what the palm's later changes did to it last frame: settled once they hold still)
        public int ReachMoved;              // (...moved this landing so far - checked again once after each, twice at most - and the spot first asked
        public int ReachAskTri = -1;        // for, on the surface: never moved further than ReachFromAsked from it)
        public Vector3 ReachAskBary;
        public string ReachMoveNote = string.Empty;   // (dev, for the game checks - DebugReach: what that check last decided, the frame's own
        public float JudgedScore, JudgedShort, JudgedPast = float.NaN;   // judging of the anchor (score, short term m, Past), the slide judge's last
        public float SlideThere = float.NaN;                 // score and whether it let the slide through; the wrist judged (world), the
        public bool SlideTaken;                              // turn judged (world), the arm's nearest (model), how far the later changes
        public Vector3 JudgedWrist = new(float.NaN), JudgedFingers, JudgedFace;   // moved the judged palm (m, world))
        public float JudgedNear, JudgedUndo;
        public float SeatLift;              // (on the surface: how far the palm's lifted off the skin to sit on it, eased - SkinSurfaceGame.cs SeatHand)
        public Vector2 SeatSlope;           // (...and how far it's tilted onto it first, eased: the skin's slope under it - HandSeat.Turned)
        public float[]? SeatDepths;         // (dev, for the game checks - DebugSeat: its five samples' height out of the skin as posed, cm; NaN none near)
        public string LandedHow = string.Empty;   // (dev, for the game checks - DebugHandAnchor: how it last landed, the flood before thinning, on a sheet,
        public int SurfFlooded;                   // where its spot is now and which way it faces, where the spot clicked is now - target's model space)
        public bool SurfSheet;
        public Vector3 SurfSpotNow = new(float.NaN), SurfFacingNow, SurfHitNow = new(float.NaN);
        public Vector3 IntendedPalm;        // where the bone update put the palm (world), before Customize+ & co
        public Vector3 TargetWorld;         // where the palm was wanted (world) - reached or not...
        public int TargetFrame = -1;        // ...worked out in this frame (a kiss after it: the arm reaches for it again from the lean)
        public float Wheel = float.NaN;     // a paired player's hand: their wheel (the hand distance); NaN = yours
        public Vector3? ClickedRest;        // a paired player's hand: the spot they clicked (rest pose, the part's model space)
        public TouchPreset? Preset;         // resting on the skin: the hand shape for that area (from the example poses) - the spot's own
        public int PresetSide, PresetVertex = -2;
        public HandWayChoice<(TouchPreset? Preset, int Side, bool Gate)> Way;   // ...the shape in use, and whether the hand carries its way (HandWay.cs)
        public Vector3 RoundWayWas;         // ...the way round a rounded part the fingers went last frame (zero: none yet)
        public TouchPreset? ShapeNow => Way.Started ? Way.Now.Preset : Preset;   // ...the fingers' own pose: kept while it's slid about
        public Vector3? MeetElbow;   // (a further way, exact: the elbow as posed - own model axes)
        public (string Joint, Quaternion K)[]? MeetShape;   // holding hands one of the further ways (/slappy cpose): its fingers
        public bool MeetOnBody;             // ...an arm round them: the hand on their body (round behind them is where it belongs)
        public bool MeetLead;               // holding hands: this hand leads (the example's smaller character), else it follows (the taller one)
        public bool Leash;                  // the hand holds a leash on them (/slappy leash: Leash.cs) - a fist, no reaching
        public bool TailDrag;               // the hand drags them by the tail (/slappy tail: TailDrag.cs) - held at its D bone, kept after the mouse
        public bool Partner;                // an arm moved because someone holds its hand (not its owner's own grab)
        public bool? NewArm;                // resting on skin: its arm the rebuilt way (ArmHold.cs) - settled on its first frame
        public bool DpsRest;                // resting on the one you're in a DPS with (DpsRestHands.cs): the rebuilt arm or none
        public bool? Grasp;                 // a hand DPS round the measured shaft / into the measured opening (HandGrasp.cs): null not settled yet
        public float GraspWaited;           // ...(seconds it's been waited for)
        public ToldGrasp? GraspTold;        // ...that grasp, as the pairs are told of it - or as a pair told of theirs
        public ToldArm? Told;               // ...that arm, as the pairs are told of it - or as a pair told of theirs (ArmTold.cs)
        public float ToldWaited;            // ...(a pair's: seconds waited till it can be shown)
        public Vector3 Meet;                // ...on the owner's other arm: how that comes to meet it, degrees (ArmMeet.cs), none: it doesn't - told with it
        public Vector3? MeetNot;            // ...(yours: the spot no arm held it at even so)
        public Matrix4x4 WantedHand;        // the hand as posed last frame (before Customize+'s turns were cancelled), model space
        public bool HasWantedHand;
        public int PresetApproach = -1;
        public bool Slap;                   // a slap: in fast, the hit at the end of the swing, straight back out
        public bool SlapHit;
        public float SlapT;                 // (how far into the slap: the wind-up, then the swing)
        public Action? SlapImpact;          // (the slap itself - the part's jolt, the ring - when the hand gets there)
        public int SlapId;                  // (a slap by hand: which one - sent to pairs, who play it too; 0: not a slap)
        public bool SlapGroup;              // (one of a group slap's two hands)
        public nint Slapper;                // (a pair's slap: whose hand it is - its side of the penis is theirs)
        public bool SlapArc;                // (on someone else's butt: swung in on an arc and on across it - SlapSwing.cs)
        public int SlapSide;                // (...which way along the skin it's wound up: +1 / -1, 0 not chosen yet)
        public float SlapFrom;              // (...the arm out there already as it began - reaching, or back from the last one: how much of it)
        public Vector3 SlapOffFrom, SlapOff;   // (...the palm off its spot then, and now: arm lengths)
        public float SlapTurnFrom, BodyTurn;   // (...the body turned for this hand then, and now: radians, + to the left - HandsTwist)

        /// <summary>A slap on someone else's butt, going on from where the arm is: <paramref name="was"/> had it till now.</summary>
        public void SwingFrom(HandHold? was) {
            SlapArc = true;
            if(was == null || was.Actor != Actor || was.Weight <= 0) return;
            SlapFrom = SmoothStep(was.Weight);
            SlapOffFrom = was.SlapOff;
            SlapTurnFrom = was.BodyTurn;
            (Shoulder, Pole, ChestPole, Swing, TargetFrame) = (was.Shoulder, was.Pole, was.ChestPole, was.Swing, was.TargetFrame);
            (Roll, HasRoll, WantedHand, HasWantedHand) = (was.Roll, was.HasRoll, was.WantedHand, was.HasWantedHand);
        }
        public int GripFrom;
        public float GripTopRoom = GripTopStart;   // ("The top" / "Underneath": how far round from the side grip the hand turns toward it, degrees - natural arms widen / narrow it by the wrist's bend)
        public int GripTopFrom;                     // (the GripFrom that room is for: another, and it starts afresh)
        public int GripAroundThumb;
        public Vector3 StrokeAt, StrokeDir;  // (a stroking hand: where on the shaft, eased - in the shaft owner's own frame)
        public bool StrokeKnown;
        public Vector3 RingAt, RingAxis;     // (a stroking hand: the shaft's cross-section round it, eased - its owner's model space)
        public float RingRadius;
        public bool RingKnown;
        public Vector2 StrokeNudge;
        public float FingerHigh;             // (a fingering hand: moved up her by its owner - metres; StrokeNudge its left and forward)
        public float StrokeThick;
        public float StrokeRadius;   // (stroking: how thick the shaft is where the hand is - off the skin, eased)...
        public Vector3 StrokeOff, StrokeAxis;   // (...its mesh's middle off the shaft's line, and which way it runs - the shaft owner's model space)
        public bool StrokeMeshKnown;
        public bool ThumbToBase;             // (a stroking hand: the thumb toward the base, not the tip)            // (a stroking hand: the shaft taken as this much thicker for the grip - metres, on its radius)          // (a stroking hand: moved off the shaft by its owner - left / right, up / down of it, metres)         // (the thumb's end GripFrom's way round was worked out for)                // the penis grip, a hand DPS's (as its owner set it): 0 where the arm comes from, 1 over the top (palm down onto it), 2 from underneath (palm up)
        public bool Stroking;
        public Vector3 PatTurn;             // (...the hand turned round them, tilted, rolled - degrees, as its owner set it)
        public int PatMode;                 // (...its owner's choice: 0 by itself, 1 always stroked, 2 always tapped - sent to pairs)
        public bool Pat;                    // a hand DPS on a flaccid penis (PenisPat.cs): an open palm patting it from above, not stroking
        public float GripTilt = float.NaN;
        public float StrokeSpeed, StrokeAmount;   // (a stroking hand: strokes a minute, how much of the shaft - its owner's)
        public double StrokePhase;                // (...how far into its stroke: a pair's is run here, frame by frame)
        public double StrokePhaseFix;             // (...and what's left to make up to theirs - taken in gently)
        public bool StrokeRunHere;                // (a pair's stroke run on this screen, not glided after their spot)  // (a pair's stroking hand: their own grip slant - the same on every screen; NaN: yours)               // a hand DPS's (HandDps.cs): the shaft isn't stilled by it - it moves as animated and is tugged by the strokes
        public bool World;                  // resting on the world (a wall, a table, the floor) - not on anyone: SurfaceWorld stays put
        public bool Loose;                  // an ear / the tail: GripPointWorld / ShaftDirWorld are where the hand holds it (not the penis's chain)
        public DateTime LooseAt;            // (...when that was last found: not found for a moment, the last one's kept)
        public float TailFitRadius = float.NaN;   // (...the tail: how thick its skin is there, measured (world, m - TailFit.cs); NaN: not known)
        public string? HairLock;            // a lock of hair: which one (its tip bone) - kept while out of reach too, so it's that one taken again
        public int LooseFingers;            // an ear / the tail / a lock: which way round it the fingers go (+1 / -1 of the wrap; 0 not chosen yet)
        public float LooseKeepBad = float.NaN, LooseFlipBad = float.NaN;   // (...how far outside its ranges the arm was that way and the other, when last weighed)
        public DateTime LooseWeighedAt, LooseLogAt;
        public bool LooseWeighed;           // (...weighed once already: after that, only a clearly better way is taken)
        public float ArmBad;                // natural arms: how far outside its ranges the arm was last frame (degrees, as the swing search weighs it)
        public float WristBend;             // (the wrist's bend last wanted, radians - for the log)
        public string AwayWhy = string.Empty;   // (why it last let go for now - for the log)
        public bool Finger;                 // a hand DPS on a pussy (HandDps.cs): fingering her - her DPS spot, no shaft (Zone stays the penis's)
        public DpsHole? FingerHole;
        public int FingerWhich;              // (...her pussy (0) - or the butthole (1), from behind)
        public Vector3 FollowLocal;          // (...where the wrist was posed against her hips (their frame, metres) - FingerFollow)
        public Quaternion FollowRel = Quaternion.Identity;   // (...and the hand's turn against them)
        public int FollowFrame = -1;         // (...the frame that's from)         // (...her pussy's spot as set up - found on the UI side)
        public float FingerDepth, FingerOff; // (...the middle fingertip as posed: how far past her entrance along the way in, how far from where the hand's shape puts it - metres)
        public bool FingerIn;               // (...and so in her: where the shape puts it)
        public int FingerInFrame = -1;      // (...the frame that was measured in)
        public double FingerInAt = -10;     // (...when they were last in her (clock seconds): the strokes and moans go by that, not by each frame)
        public Vector3 FingerReachWorld;    // (...where the knuckles go, the further of the two shapes (world) - the body bends to reach that, not the stroke's spot)
        public int FingerReachFrame = -1;   // (...the frame that was worked out in)
        public float Distance(Settings config) => HandDistanceLocked ? LockedHandDistance : float.IsNaN(Wheel) ? config.HandDistance : Wheel;
    }

    /// <summary>What a hand did last frame, for the debug overlay (world space).</summary>
    private struct HandDebug {
        public bool Valid;
        public Vector3 Shoulder, Elbow, Wrist, Target, Surface, PalmCentre, PalmNormal;
        public float Reach, Distance;
        public bool InReach;
        public bool Tube;                           // the penis: the tube the fingers wrap
        public Vector3 TubeAt, TubeDir;
        public float TubeRadius;
        public string TubeNote;
        public string SkinInfo;
        public Vector3[]? HandPoints, ContactPoints;
        public Vector3[]? DrawnHand;                // the hand's skin points as posed by us and drawn (Customize+ too), world
    }

    // the tube the hand wraps (self model space), set for the hand being posed
    private bool tubeOn;
    private Vector3 tubeAt, tubeDir;
    private float tubeRadius, fingerThickness;
    private float tubeSlope;   // (a measured shaft: how much thicker it gets toward its tip from tubeAt, m a metre - MeasuredShaftAt -
    private float tubeBelow, tubeAbove;   // and how much thinner / thicker than tubeRadius it is anywhere: the taper goes no further)

    /// <summary>How far a point is from the tube's middle line.</summary>
    private float TubeDistance(Vector3 point) {
        var off = point - tubeAt;
        return (off - tubeDir * Vector3.Dot(off, tubeDir)).Length();
    }

    /// <summary>How thick the tube is level with a point: tubeRadius at tubeAt, tapering as measured either way along it.</summary>
    private float TubeRadiusAt(Vector3 point) => tubeSlope == 0 ? tubeRadius
        : MathF.Max(0.002f, Math.Clamp(tubeRadius + tubeSlope * Vector3.Dot(point - tubeAt, tubeDir), tubeRadius - tubeBelow, tubeRadius + tubeAbove));

    /// <summary>Wraps a finger joint round the tube: curls it until what hangs off it touches the surface, and opens it
    /// if it would go in. <paramref name="ends"/>: the points further along that finger (next joint, fingertip).</summary>
    private unsafe void WrapJoint(Body body, hkaPose* pose, int index, Vector3 at, Vector3 hinge, Vector3[] ends, HashSet<int> touched) {
        if((!tubeOn && !contactOn) || ends.Length == 0 || hinge.LengthSquared() < 1e-10f) return;
        // a finger only bends one way: round the hand's own hinge line (across the knuckles), never sideways
        var axis = Vector3.Normalize(hinge);
        // how far outside the surface (the real skin, else the tube) a point is, past a finger's thickness
        float Gap(Vector3 p) => contactOn ? SkinGap(p) - fingerThickness : TubeDistance(p) - TubeRadiusAt(p) - fingerThickness;
        // the knuckle itself is in (hand pressed too far in): nothing sensible to do - keep the grip
        if(Gap(at) < -fingerThickness) return;
        bool Clear(float degrees) {
            var turn = Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);
            foreach(var end in ends) if(Gap(at + Vector3.Transform(end - at, turn)) < 0) return false;
            return true;
        }
        var most = contactOn ? 80f : 60f;
        var angle = 0f;
        if(!Clear(0)) {
            // into it: open until it's out (a little at most - past that, leave the grip as it is)
            if(!Clear(-35)) angle = 0;
            else {
                float inside = 0, outside = -35;
                for(var i = 0; i < 7; i++) { var mid = (inside + outside) / 2; if(Clear(mid)) outside = mid; else inside = mid; }
                angle = outside;
            }
        } else if(Clear(most)) angle = contactOn ? 0 : most;   // nothing to touch within a sensible bend: the skin - keep the pose
        else {
            // off it: curl in as far as it stays clear (it touches just past that)
            float clear = 0, blocked = most;
            for(var i = 0; i < 7; i++) { var mid = (clear + blocked) / 2; if(Clear(mid)) clear = mid; else blocked = mid; }
            angle = clear;
        }
        if(angle != 0) RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(axis, angle * MathF.PI / 180), touched);
    }

    // (your hands. Actor Hands on - Actors.cs: while the mouse's grabs are worked out, and while that actor's hands are
    // posed, "the hands" are the actor's own - on that thread, for that long, only. Everywhere else - what's sent to your
    // pairs too - they're yours, as ever)
    private readonly HandHold?[] handsOwn = new HandHold?[2];
    [ThreadStatic] private static HandHold?[]? handsScoped;
    [ThreadStatic] private static IGameObject? selfScoped;
    private HandHold?[] hands => handsScoped ?? handsOwn;
    private readonly HandDebug[] handDebug = new HandDebug[2];
    private float lastDt, lastDtReal;
    private static readonly string[] Fingers = { "hito", "naka", "kusu", "ko" };
    private static readonly string[] SideName = { "l", "r" };
    // Plain holds' kept elbow swing (ElbowSwing.cs, ArmReach.cs). Upstream has it off since 0.1.1610: its 0.1.1606 version
    // moved elbows late and in steps, and landed hands turned wrong. Here it's on - reworked since (the reach judged first,
    // the surface, no turn fed back from the last frame). Off: plain holds as upstream poses them.
    private static readonly bool PlainSwingOn = true;

    /// <summary>You - or in GPose, your GPose copy.</summary>
    private static IGameObject? SelfActor() {
        if(selfScoped != null) return selfScoped;   // (Actor Hands: the actor, while its grabs are worked out or posed)
        var self = Objects.LocalPlayer;
        if(self == null || !Client.IsGPosing) return self;
        // (your GPose target, while it does the grabbing - GPose.cs)
        if(gposePuppet != 0) foreach(var obj in Objects) if(obj.Address == gposePuppet && obj is ICharacter) return obj;
        foreach(var obj in Objects)
            if(obj.ObjectIndex >= 200 && obj is ICharacter && obj.Name.TextValue == self.Name.TextValue) return obj;
        return null;
    }

    private readonly Dictionary<nint, Body> handBodies = new();

    /// <summary>The record of what was written to a character's arms (yours, or a paired player's).</summary>
    private Body HandBody(nint actor) {
        if(!handBodies.TryGetValue(actor, out var body)) {
            if(handBodies.Count > 128) handBodies.Clear();
            handBodies[actor] = body = new Body { Actor = actor };
        }
        return body;
    }

    // the hand distance: closer (-) or further (+) than the example pose, metres
    internal const float HandCloser = -0.02f, HandFurther = 0.04f;   // 0 = just touching the skin
    // (for now: the hand distance fixed at +0.1 cm - no wheel, no slider - to see how it does with just that)
    internal const bool HandDistanceLocked = false;   // (a dev setting now: the slider in the dev / tuning windows - no wheel for it)
    internal const float LockedHandDistance = 0.001f;

    private bool AnyHand => hands[0] != null || hands[1] != null;

    // ---------------------------------------------------------------- starting / stopping (UI thread)

    /// <summary>The same spot on the other side: the skin point of the same part on the other side nearest the clicked
    /// one mirrored left / right (in the rest pose, where the body is symmetric). -1 if none.</summary>
    private static int MirroredVertex(SkinCloud cloud, int clicked, bool upDown = false) {
        var v = cloud.Vertices[clicked];
        var otherSide = v.PartBone.EndsWith("_l", StringComparison.Ordinal) ? "_r" : v.PartBone.EndsWith("_r", StringComparison.Ordinal) ? "_l" : null;
        if(otherSide == null) return -1;
        var mirrored = new Vector3(-v.Rest.X, v.Rest.Y, v.Rest.Z);
        if(upDown) {
            // up / down mirrored too: as far below the part's middle as this is above it (and the other way round)
            var middle = 0f;
            var count = 0;
            foreach(var u in cloud.Vertices) if(u.Kind == v.Kind && u.PartBone == v.PartBone) { middle += u.Rest.Y; count++; }
            if(count > 0) mirrored.Y = 2 * (middle / count) - v.Rest.Y;
        }
        var best = -1;
        var bestDistance = float.MaxValue;
        // The 27 neighbouring cells contain every point within RestGridSize.
        // Keep the original first-index tie break and fall back for asymmetric meshes.
        if(!upDown && cloud.RestGrid != null) {
            foreach(var index in RestNear(cloud, mirrored)) {
                var u = cloud.Vertices[index];
                if(u.Kind != v.Kind || !u.PartBone.EndsWith(otherSide, StringComparison.Ordinal)) continue;
                var d = Vector3.DistanceSquared(u.Rest, mirrored);
                if(d < bestDistance || (d == bestDistance && index < best)) { bestDistance = d; best = index; }
            }
            if(bestDistance < RestGridSize * RestGridSize) return best;
            best = -1;
            bestDistance = float.MaxValue;
        }
        foreach(var u in cloud.Vertices) {
            if(u.Kind != v.Kind || !u.PartBone.EndsWith(otherSide, StringComparison.Ordinal)) continue;
            var d = Vector3.DistanceSquared(u.Rest, mirrored);
            if(d < bestDistance) { bestDistance = d; best = u.Index; }
        }
        return best;
    }

    /// <summary>A grab in hand mode: your nearest hand (both with the group key) takes it, if they reach.
    /// False = out of reach: use the normal mouse grab.</summary>
    private string handsMissWhy = string.Empty;   // (the last time a hand didn't reach: why - for the log)

    private bool TryStartHands(Target first, Target? second, int? onlySide = null, int clicked = -1, float reachFactor = 1f, SurfaceHit clickedHit = default) {
        var self = SelfActor();
        if(self == null || !TryPlanHands(self, first, second, onlySide, clicked, reachFactor, preview: false, out var plan)) return false;
        var (pick, sides, looseAt) = plan;
        for(var i = 0; i < pick.Count; i++) {
            // hand lock: the hand moves on - the part it held (if another) springs back
            // (holding someone's hand: not let go - put aside while this hand's busy, and taken again after: ParkedHandsTick)
            if(hands[sides[i]] is { Releasing: false, Leash: false } holdingHand && ZoneDef.All[holdingHand.Zone].Kind == ZoneKind.Hand &&
               holdingHand.Actor != self.Address && ZoneDef.All[pick[i].Zone].Kind != ZoneKind.Hand) {
                parkedHands[sides[i]] = holdingHand;
                Log.Warning($"[hands] holding hands: your {SideName[sides[i]]} hand's put aside for a grab - taken again after");
            }
            else if(hands[sides[i]] is { } before && (before.Actor != pick[i].Actor || before.Zone != pick[i].Zone)) LetPartGo(before);
            hands[sides[i]] = NewPlannedHold(pick[i], sides[i], looseAt[i], clicked, i != 0, hands[sides[i]]?.Weight ?? 0, preview: false, clickedHit: clickedHit);
        }
        if(pick.Count == 1) lastPreviewHand = sides[0];
        return true;
    }

    private HandHold NewPlannedHold(Target target, int side, float along, int clicked, bool mirrored, float weight, bool preview,
        HandHold? continuing = null, SurfaceHit clickedHit = default) {
        var hold = continuing ?? new HandHold { Side = side, Actor = target.Actor, Zone = target.Zone };
        hold.SurfaceWorld = target.Centre;
        hold.OutwardWorld = Vector3.Normalize(Vector3.Transform(target.Outward, target.RootRotation));
        hold.UpWorld = Vector3.Normalize(Vector3.Transform(target.BodyUp, target.RootRotation));
        hold.HasTarget = true;
        hold.Weight = weight;
        hold.Size = target.Size;
        StartGrip(hold, target.Centre, preview, target.Lock);
        if(!float.IsNaN(along)) {
            hold.GripT = along;
            LooseGripFromPose(hold);
        }
        // use the clicked skin point, mirrored for the second hand of a group grab
        var spot = -1;
        SkinCloud? cloud = null;
        if(clicked >= 0 && skins.TryGetValue(target.Actor, out var found) && found.Done && clicked < found.Vertices.Count) {
            spot = mirrored ? MirroredVertex(found, clicked) : clicked;
            if(spot >= 0) {
                cloud = found;
                var vertex = found.Vertices[spot];
                if(vertex.Kind == ZoneKind.Penis && !float.IsNaN(vertex.T)) hold.GripT = Math.Clamp(vertex.T, GripMin, GripMax);
            }
        }
        var hit = spot >= 0 && !mirrored ? clickedHit : default;   // (the mirrored hand's spot wasn't clicked: found from its point)
        if(hold.ClickedVertex != spot || hold.ClickedCloud != cloud || hold.ClickedHit != hit) hold.AnchorWheel = float.NaN;
        hold.ClickedVertex = spot;
        hold.ClickedCloud = cloud;
        hold.ClickedHit = hit;
        return hold;
    }

    private bool TryPlanHands(IGameObject self, Target first, Target? second, int? onlySide, int clicked, float reachFactor,
        bool preview, out (List<Target> Targets, int[] Sides, float[] LooseAt) plan, bool anyReach = false) {
        plan = default;
        var pick = preview ? previewTargets : new List<Target>(2);
        if(preview) pick.Clear();
        pick.Add(first);
        if(second is { } s) pick.Add(s);
        foreach(var t in pick) if(!HandsGrab(ZoneDef.All[t.Zone])) return false;
        // which hand: on yourself the same side (left hand on your left breast); on someone else the other way round
        // (your right hand on their left); the belly / penis: the hand on that side of you
        var sides = preview ? previewSides[pick.Count - 1] : new int[pick.Count];
        var fixedPreview = preview && pick.Count == 1 && onlySide.HasValue;
        if(!fixedPreview)
            for(var i = 0; i < pick.Count; i++) sides[i] = HandFor(self.Address, pick[i]);
        if(fixedPreview) sides[0] = onlySide.GetValueOrDefault();
        else if(pick[0].Actor == self.Address) {
            // yourself: a left cheek / breast always the left hand, a right one the right hand; the penis: the button's hand
            for(var i = 0; i < pick.Count; i++) {
                var bone = ZoneDef.All[pick[i].Zone].Bone;
                if(bone.EndsWith("_l", StringComparison.Ordinal)) sides[i] = 0;
                else if(bone.EndsWith("_r", StringComparison.Ordinal)) sides[i] = 1;
                else if(onlySide is { } chosen && pick.Count == 1) sides[i] = chosen;
            }
        } else {
            // someone else: your closest hand (both: whichever way round reaches less)
            var body = BodyFor(self.Address);
            if(Root(self.Address, out var at, out var turn, out var scale) &&
                ModelPoint(self.Address, body, "j_ude_a_l", out var shoulderL) && ModelPoint(self.Address, body, "j_ude_a_r", out var shoulderR)) {
                Vector3 l = at + Vector3.Transform(shoulderL * scale, turn), r = at + Vector3.Transform(shoulderR * scale, turn);
                if(pick.Count == 1) sides[0] = Vector3.Distance(l, pick[0].Centre) <= Vector3.Distance(r, pick[0].Centre) ? 0 : 1;
                else {
                    var straight = Vector3.Distance(l, pick[0].Centre) + Vector3.Distance(r, pick[1].Centre);
                    var crossed = Vector3.Distance(r, pick[0].Centre) + Vector3.Distance(l, pick[1].Centre);
                    sides[0] = straight <= crossed ? 0 : 1;
                    sides[1] = 1 - sides[0];
                }
            }
        }
        // one part: the button decides - left click your left hand, right click your right hand (any part, anyone)
        if(pick.Count == 1 && onlySide is { } button) sides[0] = button;
        // your own arm: only the other hand can hold it (left arm: your right hand; right arm: your left) - but the button
        // you pressed is the hand, always: that hand's own arm, nothing's grabbed (the other hand never takes it instead)
        if(pick.Count == 1 && pick[0].Zone == ZoneDef.SkinZone && pick[0].Actor == self.Address && clicked >= 0 &&
            skins.TryGetValue(self.Address, out var ownSkin) && ownSkin.Done && clicked < ownSkin.Vertices.Count &&
            ArmOrHandSide(ownSkin.Vertices[clicked].PartBone) is var armSide and >= 0) {
            if(onlySide is { } pressed) { if(pressed == armSide) return false; }
            else sides[0] = 1 - armSide;
        }
        if(pick.Count == 2 && sides[0] == sides[1]) sides[1] = 1 - sides[0];
        // holding one of their hands and taking the other: your free hand takes it (whichever button) - both hands,
        // face to face once you move
        if(pick.Count == 1 && ZoneDef.All[pick[0].Zone].Kind == ZoneKind.Hand && pick[0].Actor != self.Address)
            for(var other = 0; other < 2; other++)
                if(hands[other] is { Releasing: false } held && held.Actor == pick[0].Actor && ZoneDef.All[held.Zone].Kind == ZoneKind.Hand &&
                   held.Zone != pick[0].Zone) { sides[0] = 1 - other; break; }
        // Automatic selection and explicit fallback can resolve to the same arm.
        // Skip duplicate reach checks and IK only after applying all side overrides.
        if(preview && pick.Count == 1) {
            var bit = 1 << sides[0];
            if((previewTriedSides & bit) != 0) return false;
            previewTriedSides |= bit;
        }
        // an ear / the tail / a lock of hair: the hand takes the bit of it nearest its shoulder (your own tail: near the base)
        var looseAt = preview ? previewLooseAt[pick.Count - 1] : new float[pick.Count];
        for(var i = 0; i < pick.Count; i++) {
            looseAt[i] = float.NaN;
            var zoneDef = ZoneDef.All[pick[i].Zone];
            if(zoneDef.Kind is not (ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair)) continue;
            var handBody = HandBody(self.Address);
            if(!ModelPoint(self.Address, handBody, $"j_ude_a_{SideName[sides[i]]}", out var shoulderModel) ||
                !Root(self.Address, out var selfAt, out var selfTurn, out var selfScale)) continue;
            var shoulderWorld = selfAt + Vector3.Transform(CrouchShown(self.Address, shoulderModel, CrouchShiftChest) * selfScale, selfTurn);
            // (the circle you took, else the bit nearest the shoulder)
            var nearT = pick[i].Along;
            if(float.IsNaN(nearT)) nearT = LooseNearest(pick[i].Actor, zoneDef, shoulderWorld, out var nt, out _) ? nt : 0.5f;
            if(LoosePointWorld(pick[i].Actor, zoneDef, nearT, out var nearAt, out var lineLength)) {
                looseAt[i] = nearT;
                // it comes to meet the hand (it bends toward it) - so a bit out of reach is fine: as far as that bit of it can swing
                // (and never further than a hand let go of it takes it again from - taken past that, it let go straight away and
                // stayed off)
                HandReaches(self.Address, sides[i], nearAt, out var looseReach, out var looseDistance);
                var fits = looseReach > 0 && looseDistance - lineLength * nearT * 0.8f <= MathF.Min(looseReach + 0.06f, looseReach * (1 + config.LetGoPast / 100f - 0.13f));
                if(!preview && looseSaid.Add($"hand {zoneDef.Name} {fits}"))
                    Log.Warning($"[zones] {zoneDef.Name}: hand {(fits ? "reaches" : "doesn't reach")} it ({looseDistance:0.00} of {looseReach:0.00} - at {nearT:0.00} along)");
                if(!fits && !anyReach) return false;
            }
        }
        for(var i = 0; i < pick.Count; i++) {
            var outward = Vector3.Normalize(Vector3.Transform(pick[i].Outward, pick[i].RootRotation));
            // (holding hands: they meet halfway - checked as you go, like any hold)
            if(!float.IsNaN(looseAt[i])) continue;   // (checked above)
            if(ZoneDef.All[pick[i].Zone].Kind == ZoneKind.Hand) continue;
            var aimAt = pick[i].Centre + outward * (0.03f + (HandDistanceLocked ? LockedHandDistance : config.HandDistance));
            var reaches = HandReaches(self.Address, sides[i], aimAt, out var armReach, out var armDistance);
            // (why not, for the log: how far the shoulder is from it, the arm's reach, how much higher / lower it is)
            if(!preview) handsMissWhy = $"{(sides[i] == 0 ? "left" : "right")} hand {armDistance:0.00} m from it, reaches {armReach * GrabStretch + 0.06f:0.00}, it's {aimAt.Y - ActorAt(self.Address).Y:0.00} m up from your feet";
            if(!reaches && !anyReach) return false;
            // (walking over to it: not at the very edge of reach - that much closer first)
            if(reachFactor < 1f && armDistance > (armReach + 0.06f) * reachFactor) return false;
        }
        plan = (pick, sides, looseAt);
        return true;
    }

    private static int HandFor(nint self, Target t) {
        var bone = ZoneDef.All[t.Zone].Bone;
        var partSide = bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        if(partSide >= 0) return t.Actor == self ? partSide : 1 - partSide;
        if(ZoneDef.All[t.Zone].Kind == ZoneKind.Penis) return 1;   // the penis: right hand (like the animation the grip came from)
        return ToSelfModel(self, t.Centre, out var local) && local.X < 0 ? 1 : 0;
    }

    /// <summary>Any hand holding this part - yours or a paired player's.</summary>
    /// <summary>(The bone update, once every body's where it's going to be this frame) the hands fingering someone -
    /// themselves, or another: posed with the rest of the hands, but the body they're in may have moved since (a mouth
    /// bobbing or leaning to a DPS, a crouch) - each put back where it was posed against those hips, the arm bending to it.</summary>
    private unsafe void ApplyFingerFollow() {
        if(!config.Enabled) return;
        if(SelfActor() is { } self) FingerFollow(self.Address, hands);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && (remote.Hands[0] is { Finger: true } || remote.Hands[1] is { Finger: true }) && ObjectAlive(remote.Owner)) FingerFollow(remote.Owner, remote.Hands);
    }

    /// <summary>Where a fingering wrist is against the hips it's in (their frame), as set now - FingerFollow puts it back there.</summary>
    private unsafe void FingerFollowNote(HandHold hold, Body body, hkaPose* pose, int side, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
        var herPose = Pose(hold.Actor, out _);
        if(herPose == null || !Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wrist, out var handTurn) || !Root(hold.Actor, out var hipsRootAt, out var hipsRootTurn, out var hipsRootScale) ||
           !Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_kosi"), out var hipsModel, out var hipsModelTurn)) return;
        var hipsBack = Quaternion.Inverse(Quaternion.Normalize(hipsRootTurn * hipsModelTurn));
        var wristWorld = rootAt + Vector3.Transform(wrist * rootScale, rootTurn);
        hold.FollowLocal = Vector3.Transform(wristWorld - (hipsRootAt + Vector3.Transform(hipsModel * hipsRootScale, hipsRootTurn)), hipsBack);
        hold.FollowRel = Quaternion.Normalize(hipsBack * Quaternion.Normalize(rootTurn * handTurn));
    }

    private unsafe void FingerFollow(nint actor, HandHold?[] set) {
        for(var side = 0; side < 2 && side < set.Length; side++) {
            if(set[side] is not { Finger: true, Releasing: false, Away: false } hold || hold.FollowFrame != renderFrame || hold.Weight < 0.99f) continue;
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
            var herPose = hold.Actor == actor ? pose : Pose(hold.Actor, out _);
            if(herPose == null || herPose->ModelInSync == 0 || !Root(hold.Actor, out var herAt, out var herTurn, out var herScale)) continue;
            if(!Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_kosi"), out var hipsModel, out var hipsModelTurn)) continue;
            var hipsTurn = Quaternion.Normalize(herTurn * hipsModelTurn);
            var wantWorld = herAt + Vector3.Transform(hipsModel * herScale, herTurn) + Vector3.Transform(hold.FollowLocal, hipsTurn);
            var toMine = Quaternion.Inverse(rootTurn);
            var want = Vector3.Transform(wantWorld - rootAt, toMine) / rootScale;
            var wantTurn = Quaternion.Normalize(toMine * hipsTurn * hold.FollowRel);
            var body = HandBody(actor);
            var s = SideName[side];
            var upper = BoneIndex(body, pose, $"j_ude_a_{s}");
            if(upper < 0 || !Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wristNow, out _)) continue;
            // (where it is already - or so far off something else is wrong: left)
            var off = Vector3.Distance(wristNow, want);
            // (a crouch or a kneel - theirs, or yours to a mouth - can take the hips half a metre or more: still followed)
            if(!(off > 0.0003f) || off > 1.2f || !float.IsFinite(wantTurn.W)) continue;
            var arm = Subtree(body, pose, upper);
            var before = new hkQsTransformf[arm.Length];
            for(var i = 0; i < arm.Length; i++) { var bone = BoneAt(pose, arm[i], hkaPose.PropagateOrNot.DontPropagate); if(bone != null) before[i] = *bone; }
            ReachLimb(body, pose, $"j_ude_a_{s}", $"j_ude_b_{s}", $"j_te_{s}", want, wantTurn);
            // (the hands' own record of these bones kept true to what's drawn: a frozen pose is still put back right)
            for(var i = 0; i < arm.Length; i++) {
                var bone = BoneAt(pose, arm[i], hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null && body.Last.TryGetValue(arm[i], out var last) && last.Valid && SameBone(last.Result, before[i])) body.Last[arm[i]] = new Written { Valid = true, Base = last.Base, Result = *bone };
            }
            if(LoggingOn && renderFrame % 120 == 0 && off > 0.005f) Log.Warning(FormattableString.Invariant($"[hands] fingering hand put back on the hips it's in: {off * 100f:0.0} cm off after the body moved (side {side})"));
        }
    }

    /// <summary>The first hand fingering that one's pussy (0) or butthole (1) - yours, a pair's, a GPose actor's.</summary>
    private HandHold? FingerHandOn(nint actor, int which) {
        bool Is(HandHold? h) => h != null && !h.Releasing && !h.Away && h.Actor == actor && h.Finger && h.FingerWhich == which;
        foreach(var hold in hands) if(Is(hold)) return hold;
        foreach(var remote in remotes.Values)
            foreach(var hold in remote.Hands) if(Is(hold)) return hold;
        if(gposeHands.Count > 0)
            try {
                foreach(var set in gposeHands.Values)
                    foreach(var hold in set) if(Is(hold)) return hold;
            } catch(InvalidOperationException) { }
        return null;
    }

    private HandHold? AnyHandOn(nint actor, int zone) {
        // (never a fingering hand: it has the hole, not the part - a shaft there too is left as it is)
        if(HandOn(actor, zone) is { } mine) return mine;
        foreach(var remote in remotes.Values)
            foreach(var hold in remote.Hands)
                if(hold != null && !hold.Releasing && !hold.Away && !hold.Finger && hold.Actor == actor && hold.Zone == zone) return hold;
        // (GPose: the other actors' hands too - the part they hold is held the same whoever's targeted)
        if(gposeHands.Count > 0)
            try {
                foreach(var set in gposeHands.Values)
                    foreach(var hold in set)
                        if(hold != null && !hold.Releasing && !hold.Away && !hold.Finger && hold.Actor == actor && hold.Zone == zone) return hold;
            } catch(InvalidOperationException) { }   // (changed under us this frame: next frame)
        return null;
    }

    /// <summary>The hand holding this part of this character, if one of yours is.</summary>
    /// <summary>The hand on it - that side's hand first when both are (the mouse button's: left click your left hand,
    /// right click your right), else whichever is.</summary>
    private HandHold? HandOn(nint actor, int zone, int preferSide) {
        if(preferSide is 0 or 1 && hands[preferSide] is { Releasing: false, Away: false, Finger: false } preferred && preferred.Actor == actor && preferred.Zone == zone)
            return preferred;
        return HandOn(actor, zone);
    }
    private HandHold? HandOn(nint actor, int zone) {
        foreach(var hold in hands) if(hold != null && !hold.Releasing && !hold.Away && !hold.Finger && hold.Actor == actor && hold.Zone == zone) return hold;
        return null;
    }

    /// <summary>Moving the mouse while a hand holds the penis: along the shaft strokes (the hand slides), across it
    /// pulls the shaft with the hand.</summary>
    private void DragGrip(HandHold hold, Target t, Vector2 mouse, Vector2 startMouse) {
        const float step = 0.02f;
        var at3 = hold.GripPointWorld;
        if(!GameGui.WorldToScreen(at3, out var at) ||
            !GameGui.WorldToScreen(at3 + Vector3.UnitX * step, out var x) ||
            !GameGui.WorldToScreen(at3 + Vector3.UnitY * step, out var y) ||
            !GameGui.WorldToScreen(at3 + Vector3.UnitZ * step, out var z)) return;
        var move = GrabRules.ScreenToWorldMove((x - at) / step, (y - at) / step, (z - at) / step, mouse - startMouse);
        // measured against the shaft unbent - against the bent one, bending would change what counts as a stroke (and shake)
        var dir = hold.RestDirWorld.LengthSquared() > 0 ? Vector3.Normalize(hold.RestDirWorld) :
            hold.ShaftDirWorld.LengthSquared() > 0 ? Vector3.Normalize(hold.ShaftDirWorld) : Vector3.UnitZ;
        var along = Vector3.Dot(move, dir);
        hold.GripT = Math.Clamp(hold.StartT + along / MathF.Max(hold.ShaftLength, 0.02f), GripMin, GripMax);
        // across it: the shaft bends like a normal grab (its own spring) - the hand just rides it
        var spring = SpringFor(BodyFor(t.Actor), t.Zone);
        spring.Held = true;
        var (offset, turn) = GrabRules.GrabTargets(spring.Zone, ToModel(move - dir * along, t), t.Outward, t.SpinAxis, t.Size, Strength * config.PullLimit);
        spring.BendDir = t.Outward;
        spring.BendUp = t.BodyUp;
        GrabRules.ClampBend(ref turn, t.Outward, t.BodyUp);
        spring.OffsetTarget = offset;
        spring.TurnTarget = turn;
    }

    /// <summary>Lets go of the hands held by the mouse (test holds stay; locked hands stay unless <paramref name="locked"/>).</summary>
    private void ReleaseHands(bool tests = false, bool locked = false) {
        if(handLock && !locked) return;
        foreach(var hold in hands)
            if(hold != null && (tests || !hold.Test) && (locked || (!hold.Titjob && !hold.Fondle))) {
                // (holding someone's hand: only the hold hands key / its window / let go of everything lets go of that)
                if(!locked && SelfActor() is { } me && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand && hold.Actor != me.Address) continue;
                // (dragging someone by the tail: the same - /slappy tail, a click with that hand, or let go of everything)
                if(!locked && hold.TailDrag) continue;
                // (resting on them in a DPS: not the mouse's - DpsRestHands.cs)
                if(!locked && hold.DpsRest) continue;
                hold.Releasing = true;
            }
    }

    // ---- a hand holding someone's, put aside while it grabs something (they still walk with you); taken again after
    private readonly HandHold?[] parkedHands = new HandHold?[2];

    private void ParkedHandsTick() {
        for(var s = 0; s < 2; s++) {
            if(parkedHands[s] is not { } p) continue;
            if(!ObjectAlive(p.Actor)) { parkedHands[s] = null; continue; }
            if(hands[s] is { Releasing: false } now && ZoneDef.All[now.Zone].Kind == ZoneKind.Hand) { parkedHands[s] = null; continue; }   // (holding a hand again anyway)
            if(hands[s] != null) continue;   // (still busy - or letting go)
            var hold = new HandHold {
                Side = s, Actor = p.Actor, Zone = p.Zone, HasTarget = true, Size = p.Size,
                SurfaceWorld = p.SurfaceWorld, OutwardWorld = p.OutwardWorld, UpWorld = p.UpWorld,
            };
            hands[s] = hold;
            StartGrip(hold, hold.SurfaceWorld);
            parkedHands[s] = null;
            Log.Warning($"[hands] holding hands: your {SideName[s]} hand takes theirs again");
        }
    }

    /// <summary>A hand put aside holding this one's (see ParkedHandsTick).</summary>
    private bool ParkedOn(nint actor) {
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var p in parkedHands) if(p != null && (p.Actor == actor || p.Actor == real || PairOfCopy(p.Actor) == real)) return true;
        return false;
    }

    /// <summary>Out of reach: the part springs back, its pull kept to put back.</summary>
    private void LetPartGoForNow(HandHold hold) {
        if(!bodies.TryGetValue(hold.Actor, out var body) || body.Springs[hold.Zone] is not { } spring) return;
        hold.KeptOffset = spring.OffsetTarget;
        hold.KeptTurn = spring.TurnTarget;
        hold.KeptBulge = spring.BulgeTarget;
        spring.Held = false;
        spring.OffsetTarget = spring.TurnTarget = Vector3.Zero;
        spring.BulgeTarget = 0;
    }

    /// <summary>Back in reach: the part is held and pulled again as it was.</summary>
    private void TakePartAgain(HandHold hold) {
        var spring = SpringFor(BodyFor(hold.Actor), hold.Zone);
        spring.Held = true;
        spring.OffsetTarget = hold.KeptOffset;
        spring.TurnTarget = hold.KeptTurn;
        spring.BulgeTarget = hold.KeptBulge;
        // (a lock of hair: that one pulled again - the one this hand has)
        if(hold.HairLock != null && hold.Zone == HairZone) PickHair(hold.Actor, hold.HairLock, hold);
    }

    /// <summary>The part a hand held springs back (its pull let go).</summary>
    private void LetPartGo(HandHold hold) {
        if(!bodies.TryGetValue(hold.Actor, out var body) || body.Springs[hold.Zone] is not { } spring) return;
        spring.Held = false;
        spring.OffsetTarget = spring.TurnTarget = Vector3.Zero;
        spring.BulgeTarget = 0;
    }

    // ---------------------------------------------------------------- up / down mirror (group grabs)

    internal bool upDownMirror;      // group grabs: the other part mirrored up / down too (one up, the other down)
    private bool mirrorKeyWasDown;

    private void UpdateUpDownMirror() {
        var down = config.UpDownMirrorKey != 0 && CapturingKey == 0 && ComboDown(config.UpDownMirrorKey);
        var pressed = down && !mirrorKeyWasDown;
        mirrorKeyWasDown = down;
        if(pressed) upDownMirror = !upDownMirror;
    }

    // ---------------------------------------------------------------- hand lock

    internal bool handLock;          // your hands stay where they hold, mouse or not, until the key is pressed again
    private bool lockKeyWasDown;

    /// <summary>The hand lock key: on (the hands holding now stay), or off again (they let go, the parts spring back).</summary>
    private void UpdateHandLock() {
        var down = config.HandLockKey != 0 && CapturingKey == 0 && ComboDown(config.HandLockKey);
        var pressed = down && !lockKeyWasDown;
        lockKeyWasDown = down;
        // never in combat / switched off: let go
        if(handLock && (!config.Enabled || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat])) Unlock();
        if(!pressed) return;
        // (switched off by its key: the locked grabs let go - hand holding and leashes stay (the let go key / /slappy stop
        // ends those))
        if(handLock) UnlockGrabs();
        else handLock = true;
    }

    private void UnlockGrabs() {
        handLock = false;
        foreach(var hold in hands) {
            if(hold is not { Test: false } || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand || hold.TailDrag) continue;   // (and a tail dragged by: as hand holding)
            LetPartGo(hold);
            hold.Releasing = true;
        }
        if(press is { Hands: true }) press = null;
    }

    private void Unlock() {
        handLock = false;
        foreach(var hold in hands) if(hold is { Test: false }) LetPartGo(hold);
        ReleaseHands(locked: true);
        if(press is { Hands: true }) press = null;
    }

    internal static string KeyLabel(VirtualKey key) {
        switch(key) {
            case 0: return "not set";
            case VirtualKey.MENU: return "Alt";
            case VirtualKey.CONTROL: return "Ctrl";
            case VirtualKey.SHIFT: return "Shift";
            case VirtualKey.SPACE: return "Space";
            case VirtualKey.RETURN: return "Enter";
            case VirtualKey.BACK: return "Backspace";
            case VirtualKey.TAB: return "Tab";
            case VirtualKey.ESCAPE: return "Esc";
            case VirtualKey.CAPITAL: return "Caps Lock";
            case VirtualKey.PRIOR: return "Page Up";
            case VirtualKey.NEXT: return "Page Down";
            case VirtualKey.END: return "End";
            case VirtualKey.HOME: return "Home";
            case VirtualKey.INSERT: return "Insert";
            case VirtualKey.DELETE: return "Delete";
            case VirtualKey.LEFT: return "Left";
            case VirtualKey.RIGHT: return "Right";
            case VirtualKey.UP: return "Up";
            case VirtualKey.DOWN: return "Down";
            case VirtualKey.XBUTTON1: return "Mouse 4";
            case VirtualKey.XBUTTON2: return "Mouse 5";
            case VirtualKey.MBUTTON: return "Middle Click";
            case VirtualKey.LBUTTON: return "Left Click";
            case VirtualKey.RBUTTON: return "Right Click";
            case VirtualKey.MULTIPLY: return "Numpad *";
            case VirtualKey.ADD: return "Numpad +";
            case VirtualKey.SUBTRACT: return "Numpad -";
            case VirtualKey.DECIMAL: return "Numpad .";
            case VirtualKey.DIVIDE: return "Numpad /";
        }
        var name = key.ToString();
        if(name.StartsWith("KEY_", StringComparison.Ordinal)) return name[4..];
        if(name.StartsWith("NUMPAD", StringComparison.Ordinal)) return "Numpad " + name[6..];
        // the punctuation keys (OEM_PERIOD, OEM_7...): the character on that key, as your keyboard layout has it
        if(name.StartsWith("OEM_", StringComparison.Ordinal)) {
            try {
                var character = MapVirtualKeyW((uint)key, 2) & 0x7FFFFFFF;   // (2: the key's unshifted character)
                if(character is > 32 and < 0xFFFF) return ((char)character).ToString().ToUpperInvariant();
            } catch { }
        }
        return name;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint mapType);

    /// <summary>The test hold from the Tuning window: a hand on one of your own parts, until let go.</summary>
    internal void TestHold(int zone, int hand) {
        var self = SelfActor();
        if(self == null || !HandsGrab(ZoneDef.All[zone]) || !TargetFor(self.Address, zone, out var t)) return;
        var side = hand switch { 1 => 0, 2 => 1, _ => HandFor(self.Address, t) };
        // a left cheek / breast: always the left hand, a right one the right hand (the choice only counts for the penis)
        var sideOfPart = SideOf(zone);
        if(sideOfPart >= 0) side = sideOfPart;
        hands[side] = new HandHold {
            Side = side, Actor = self.Address, Zone = zone, SurfaceWorld = t.Centre,
            OutwardWorld = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation)), HasTarget = true, Test = true,
            UpWorld = Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation)),
            Weight = hands[side]?.Weight ?? 0, Size = t.Size,
        };
        StartGrip(hands[side]!, t.Centre);
        var spring = SpringFor(BodyFor(t.Actor), zone);
        spring.Held = true;
        spring.BulgeTarget = -spring.Zone.Squeeze * Strength * config.GrabSqueeze;
    }

    /// <summary>The main window's x on a hand: that hand lets go - a hand DPS it's in over (else it'd take hold again), the
    /// test toy put away or down to the other hand.</summary>
    internal void EndHandFromUi(int side) {
        if(side is < 0 or > 1 || hands[side] is not { } hold) return;
        var me = SelfActor()?.Address ?? 0;
        var which = side == 0 ? DpsLeftHand : DpsRightHand;
        foreach(var (from, on, w, _) in dpsNow) if(on == me && w == which) DpsEnd(from, on, w);
        if(hold.Actor == dpsPropHandActor && dpsPropHandActor != 0) {
            if(config.DpsToyHole == DpsPropBothHands) config.DpsToyHole = side == 0 ? DpsPropRightHand : DpsPropLeftHand;
            else dpsPropOn = false;
        }
        parkedHands[side] = null;
        hold.Releasing = true;
        LetPartGo(hold);
    }

    internal void TestRelease() {
        foreach(var hold in hands) {
            if(hold is not { Test: true }) continue;
            hold.Releasing = true;
            if(bodies.TryGetValue(hold.Actor, out var body) && body.Springs[hold.Zone] is { } spring) {
                spring.Held = false;
                spring.BulgeTarget = 0;
            }
        }
    }

    internal bool TestHolding => hands[0] is { Test: true, Releasing: false } || hands[1] is { Test: true, Releasing: false };

    /// <summary>Every frame: where each held part is now (it moves with its animation).</summary>
    private void RefreshHands() {
        // (pairs' hands that aren't posed this frame - far off, off the screen: nothing looked up for them)
        using(Time("refresh: pairs'"))
            foreach(var remote in remotes.Values) {
                if(remote.Hands[0] == null && remote.Hands[1] == null) continue;
                if(remote.Owner != 0 && HandsDetail(remote.Owner, remote.Hands) >= 2) continue;
                foreach(var hold in remote.Hands) RefreshHold(hold);
            }
        foreach(var hold in hands) {
            // (slid onto a breast or the butt, and one of you is a Lalafell now: let go)
            if(hold is { Releasing: false } && SlidOnto(hold) != ZoneKind.Skin && ObjectAlive(hold.Actor) && LalaGuard(hold.Actor)) hold.Releasing = true;
            RefreshHold(hold);
        }
        RefreshGposeHands();
    }

    private void RefreshHold(HandHold? hold) {
        {
            if(hold == null || hold.Releasing || hold.World) return;
            // (an ear / the tail / a lock of hair: its bones are ours while a hand has it - BendLooseChain holds it still and
            // pulls it to the hand. Only a mouse press made that before: a hand on it from anything else - /slappy tail, a
            // pair's - left it playing its own sway, and the hand chased it)
            if(ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair && ObjectAlive(hold.Actor)) SpringFor(BodyFor(hold.Actor), hold.Zone);
            // (the test toy in your hands: its shaft as placed)
            if(PropShaftOf(hold.Actor) is { } toy) {
                PropGrip(hold, toy);
                hold.SurfaceWorld = hold.GripPointWorld;
                hold.HasTarget = true;
                hold.Size = GripSize;
                return;
            }
            // (fingering her: her pussy's spot - as she has it set up now - nothing of a shaft)
            if(hold.Finger) {
                hold.FingerHole = DpsHoleFor(hold.Actor, hold.FingerWhich);
                if(FingerSpot(hold.Actor, hold.FingerHole, out var pussyAt, out var pussyIn, out var pussyUp, hold.FingerWhich)) {
                    hold.SurfaceWorld = pussyAt;
                    hold.OutwardWorld = -pussyIn;
                    hold.UpWorld = pussyUp;
                    hold.HasTarget = true;
                    hold.Size = 1;
                }
                return;
            }
            if(!TargetFor(hold.Actor, hold.Zone, out var t)) {
                // (an ear / the tail / a lock of hair: its grip found all the same - it doesn't need the circle (off the screen
                // with the camera close), and a grip left from frames ago held on to nothing)
                if(ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) LooseGripFromPose(hold);
                return;
            }
            hold.SurfaceWorld = t.Centre;
            hold.OutwardWorld = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation));
            hold.UpWorld = Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation));
            hold.HasTarget = true;
            hold.Size = t.Size;
            if(!float.IsNaN(hold.GripGoal)) {
                // middle-dragged along the shaft: slides there
                // (a pair's stroking hand: quick - its spot comes ~10 times a second, a slow glide never got to the ends of
                // a stroke: small, stuck-looking strokes)
                var step = 1 - MathF.Exp(-Math.Clamp(ImGui.GetIO().DeltaTime, 0, 0.1f) * (hold.Stroking ? 30f : GlideSpeed));
                hold.GripT += (hold.GripGoal - hold.GripT) * step;
                if(MathF.Abs(hold.GripGoal - hold.GripT) < 0.002f) { hold.GripT = hold.GripGoal; hold.GripGoal = float.NaN; }
                hold.StartT = hold.GripT;
            }
            if(ZoneDef.All[hold.Zone].Kind == ZoneKind.Penis) { GripFromPose(hold); SlapShaftSide(hold); PatFrame(hold); }
            else if(ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) LooseGripFromPose(hold);
            if(config.SnapToSkin) { RequestSkin(hold.Actor); RequestSurface(hold.Actor); }
        }
    }

    private static unsafe float ActorRotation(nint actor) => ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor)->Rotation;

    /// <summary>A slap on the penis: from the side - the palm flat against the shaft, coming from your side of it.</summary>
    private void SlapShaftSide(HandHold hold) {
        if(!hold.Slap || ZoneDef.All[hold.Zone].Kind != ZoneKind.Penis || !hold.HasChain) return;
        var slapperAt = hold.Slapper;
        if(slapperAt == 0 && SelfActor() is { } me) slapperAt = me.Address;
        if(slapperAt == 0 || !ObjectAlive(slapperAt)) return;
        // (its side: across it, level - square to the shaft and their body's up - the one your slapping hand's on)
        var across = SafeNormal(Vector3.Cross(hold.ShaftDirWorld, hold.UpWorld), Vector3.UnitX);
        across = SafeNormal(across - hold.ShaftDirWorld * Vector3.Dot(across, hold.ShaftDirWorld), across);
        var myRight = Vector3.Transform(-Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, ActorRotation(slapperAt)));
        var handAt = ActorAt(slapperAt) + myRight * (hold.Side == 1 ? 0.25f : -0.25f);
        if(Vector3.Dot(across, handAt - hold.GripPointWorld) < 0) across = -across;
        hold.OutwardWorld = across;
        hold.SurfaceWorld = hold.GripPointWorld;
    }

    /// <summary>A new hold: on the penis, the hand starts where it was grabbed (the circle's spot along the shaft).</summary>
    private void StartGrip(HandHold hold, Vector3 grabbedAt, bool preview = false, string? hoverLock = null) {
        if(hold.Finger) return;   // (fingering her: no shaft to find or measure)
        if(ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) {
            // an ear / the tail / a lock of hair: held a bit past its middle, like a rope
            hold.GripT = ZoneDef.All[hold.Zone].Kind is ZoneKind.Tail or ZoneKind.Hair ? 0.5f : 0.55f;
            // (a lock of hair: the one being pulled - none yet, the first - named on the hand, so it's still that one while
            // the hand's out of reach and the lock has settled)
            if(hold.Zone == HairZone) {
                var locks = HairChains(hold.Actor);
                var requested = preview ? hoverLock : hairPicked.GetValueOrDefault(hold.Actor);
                var key = requested != null && locks.Exists(c => c.Key == requested) ? requested : locks.Count > 0 ? locks[0].Key : null;
                hold.HairLock = key;
                if(!preview && key != null) hairPicked[hold.Actor] = key;
            }
            LooseGripFromPose(hold);
            if(!preview && config.SnapToSkin && SelfActor() is { } self) { RequestSkin(self.Address); RequestSurface(self.Address); }
            return;
        }
        ChainFor(hold);
        var isToy = PropShaftOf(hold.Actor) != null;
        if(!preview && ZoneDef.All[hold.Zone].Kind == ZoneKind.Penis && !isToy) RequestMeasure(hold.Actor);
        if(!preview && config.SnapToSkin && !isToy) {
            RequestSkin(hold.Actor);
            if(hold.Told != null) return;   // (a pair's told arm: the skin's points are all it needs)
            RequestSurface(hold.Actor);
            if(SelfActor() is { } me) { RequestSkin(me.Address); RequestSurface(me.Address); }   // your own hands' skin too
        }
        if(!hold.HasChain) return;
        var along = Vector3.Dot(grabbedAt - hold.ChainBase, hold.ShaftDirWorld) / MathF.Max(hold.ShaftLength, 0.02f);
        hold.GripT = Math.Clamp(along, GripMin, GripMax);
        hold.GripPointWorld = hold.ChainBase + hold.ShaftDirWorld * hold.ShaftLength * hold.GripT;
    }

    /// <summary>The penis grip made for where the arm comes from - so it holds it as a hand would from in front, behind,
    /// the side, above or below, either hand, theirs or your own. A hand wraps a rod across its palm: the hand points on
    /// the way the forearm comes (square to the shaft - the fingers go round it), the palm against its side, the thumb
    /// along it - toward the tip when the arm reaches in from the base's side (your own, or from behind), toward the base
    /// when it reaches in from the tip's side (in front) - and the hand a little slanted that way, more the more the arm
    /// runs along the shaft. Returns the palm's side of the shaft (out from its middle), its facing and the fingers' way
    /// (your model space); false: off (the one grip as it came from the animation).</summary>
    private bool ShaftGripFromArm(HandHold hold, int side, Vector3 shaftAt, Vector3 z, Vector3 x, Vector3 y, Vector3 shoulder,
        out Vector3 radial, out Vector3 palmFace, out Vector3 fingerWay) {
        radial = palmFace = fingerWay = default;
        if(!AdaptiveGrip(hold)) return false;
        var reach = shaftAt - shoulder;
        if(reach.LengthSquared() < 1e-8f) return false;
        var a = Vector3.Normalize(reach);
        var az = Vector3.Dot(a, z);
        // the way the hand points (square to the shaft): on from the shoulder - reaching right along it, over the top
        var across = a - z * az;
        var down = SafeNormal(-y - z * Vector3.Dot(-y, z), -y);
        var hand = SafeNormal(across + down * 0.2f, down);
        var handed = side == 1 ? 1f : -1f;
        var sideways = Vector3.UnitX - z * Vector3.Dot(Vector3.UnitX, z);   // (your left-right, square to the shaft)
        // where round the shaft the hand is: eased there, never jumped - the arm moving (or the shoulder going over the
        // shaft's line, where that way swings right round) slid the hand round it, not flipped it to the other side
        var wantAround = MathF.Atan2(Vector3.Dot(hand, y), Vector3.Dot(hand, x));
        if(hold.GripTopFrom != hold.GripFrom) { hold.GripTopFrom = hold.GripFrom; hold.GripTopRoom = GripTopStart; }
        if(hold.GripFrom is 1 or 2) {
            // (over the top: the palm faces down onto it - the fingers across it, curling round its far side; underneath: up)
            var thumbNow = hold.GripThumb != 0 ? hold.GripThumb : 1;
            var fingersAcross = (side == 1 ? 1f : -1f) * thumbNow * (hold.GripFrom == 1 ? -1f : 1f);
            // (turned there from the side grip - where the arm comes from - only as far as GripTopRoom: all the way, an
            // upright shaft's top can be the side facing your own belly, and the arm reached in to it)
            var toward = (fingersAcross > 0 ? 0f : MathF.PI) - wantAround;
            while(toward > MathF.PI) toward -= 2 * MathF.PI;
            while(toward < -MathF.PI) toward += 2 * MathF.PI;
            // (well round to the other side: the way round it's turned already, not whichever is a hair shorter this frame)
            if(MathF.Abs(toward) > 120 * MathF.PI / 180 && hold.GripAroundKnown) {
                var turned = hold.GripAround - wantAround;
                while(turned > MathF.PI) turned -= 2 * MathF.PI;
                while(turned < -MathF.PI) turned += 2 * MathF.PI;
                if(MathF.Abs(turned) > 1e-3f && MathF.Sign(turned) != MathF.Sign(toward)) toward -= 2 * MathF.PI * MathF.Sign(toward);
            }
            // (never wider than it takes to get there: widened past that while the wrist was easy, it took seconds to
            // narrow back before the hand moved at all once the wrist wasn't)
            hold.GripTopRoom = MathF.Min(hold.GripTopRoom, MathF.Abs(toward) * 180 / MathF.PI + 5);
            var room = Math.Clamp(hold.GripTopRoom, 0f, 180f) * MathF.PI / 180;
            wantAround += Math.Clamp(toward, -room, room);
            // (the thumb's end changed - the hand turned over to its own side: the turn-over swings the palm round, so
            // the way round the shaft goes there at once - not a second, slower swing on top of it)
            if(hold.GripAroundThumb != thumbNow) { hold.GripAround = wantAround; hold.GripAroundKnown = true; hold.GripAroundThumb = thumbNow; }
        }
        var now = DateTime.UtcNow;
        if(!hold.GripAroundKnown) { hold.GripAround = wantAround; hold.GripAroundKnown = true; }
        else {
            var dt = Math.Clamp((float)(now - hold.GripAt).TotalSeconds, 0f, 0.1f);
            var diff = wantAround - hold.GripAround;
            while(diff > MathF.PI) diff -= 2 * MathF.PI;
            while(diff < -MathF.PI) diff += 2 * MathF.PI;
            var step = diff * (1 - MathF.Exp(-dt * 6f));
            var most = 2.5f * dt;   // (about 140 degrees a second at most)
            hold.GripAround += Math.Clamp(step, -most, most);
        }
        hold.GripAt = now;
        hand = SafeNormal(x * MathF.Cos(hold.GripAround) + y * MathF.Sin(hold.GripAround), hand);
        // the thumb's end of it - whichever puts each hand on its own side when reaching up to it (kneeling, from below):
        // the right hand's palm toward your left, the left's toward your right - as long as the hand's line has a side to
        // go by. Else (standing, reaching down to it) toward where the arm reaches - the other end there bent the wrist
        // right back. Chosen as the grab starts; changed only when it has been the wrong one a moment (you knelt down
        // holding it) - and then turned over smoothly, never flipped
        // (the index finger's side of a hand is along cross(fingers, palm) on a right hand, the other way on a left)
        var lean = 0f;
        if(a.Y > -0.6f && sideways.Length() > 0.5f)
            lean = Vector3.Dot(Vector3.Cross(z * handed, hand), Vector3.Normalize(sideways)) * handed;
        var wanted = MathF.Abs(lean) > 0.2f ? (lean > 0 ? 1 : -1) : 0;
        if(hold.Stroking) {
            // (a hand DPS: the thumb's end as its owner set it - toward the tip, or toward the base; changed: turned over smoothly)
            var set = hold.ThumbToBase ? -1 : 1;
            if(hold.GripThumb != set) {
                if(hold.GripThumb != 0 && hold.GripHasLast) {
                    hold.GripFlipPalm = hold.GripLastPalm;
                    hold.GripFlipFingers = hold.GripLastFingers;
                    hold.GripFlipAt = now;
                    hold.GripFlipping = true;
                }
                hold.GripThumb = set;
            }
            hold.GripWrongSince = null;
        } else if(hold.GripThumb == 0) {
            hold.GripThumb = wanted != 0 ? wanted : (az >= -0.1f ? 1 : -1);
            Log.Debug($"[grip] {(side == 1 ? "right" : "left")} hand: thumb toward the {(hold.GripThumb > 0 ? "tip" : "base")} (reach {a.X:0.00},{a.Y:0.00},{a.Z:0.00}; lean {lean:0.00})");
        } else if(wanted != 0 && wanted != hold.GripThumb && MathF.Abs(lean) > 0.4f) {
            hold.GripWrongSince ??= now;
            if((now - hold.GripWrongSince.Value).TotalSeconds > 0.4 && hold.GripHasLast) {
                hold.GripFlipPalm = hold.GripLastPalm;
                hold.GripFlipFingers = hold.GripLastFingers;
                hold.GripFlipAt = now;
                hold.GripFlipping = true;
                hold.GripThumb = wanted;
                hold.GripWrongSince = null;
                Log.Debug($"[grip] {(side == 1 ? "right" : "left")} hand: turned over to its own side (lean {lean:0.00})");
            }
        } else hold.GripWrongSince = null;
        var thumbWay = z * hold.GripThumb;
        palmFace = SafeNormal(Vector3.Cross(thumbWay * handed, hand), x);
        var slant = Math.Clamp((float.IsNaN(hold.GripTilt) ? config.PenisGripTilt : hold.GripTilt) + 10f * MathF.Abs(az), 0f, 30f) * MathF.PI / 180;   // (more and the fingers lie along it: no wrap)
        fingerWay = SafeNormal(hand * MathF.Cos(slant) + thumbWay * MathF.Sin(slant), hand);
        // turning over: from how it held it to the new way, over about a third of a second (the palm swings round the shaft)
        if(hold.GripFlipping) {
            var t = (float)(now - hold.GripFlipAt).TotalSeconds / 0.35f;
            if(t >= 1) hold.GripFlipping = false;
            else {
                var e = t * t * (3 - 2 * t);
                var part = Quaternion.Slerp(Quaternion.Identity, TurnFrame(hold.GripFlipFingers, hold.GripFlipPalm, fingerWay, palmFace), e);
                palmFace = SafeNormal(Vector3.Transform(hold.GripFlipPalm, part), palmFace);
                fingerWay = SafeNormal(Vector3.Transform(hold.GripFlipFingers, part), fingerWay);
            }
        }
        hold.GripLastPalm = palmFace;
        hold.GripLastFingers = fingerWay;
        hold.GripHasLast = true;
        radial = -palmFace;
        return true;
    }

    private const float GripContact = 0.22f;
    // "The top" / "Underneath" turned from the side grip: this far to start with (and always, without natural arms); then
    // natural arms keep the wrist inside about what the game's own clips bend it (Knowledge Vault, Arm and Leg Joint Ranges)
    private const float GripTopStart = 45f, WristEasyBend = 50f, WristEasySide = 45f;
    private const float ThumbOntoShaftBend = 45f;   // (the thumb's turn onto the shaft at a full curl - degrees)   // (the shaft this much of the hand's length nearer the knuckles than the palm's middle)

    /// <summary>How much nearer the knuckles than the palm's middle a shaft this thick sits (model space) - Grip hand logic.</summary>
    private unsafe float GripAlongPalm(Body body, hkaPose* pose, int side, float diameter) {
        var palm = GripHandLength(body, pose, side);
        return palm * MathF.Max(0f, GripPlaceAt(false, Math.Clamp(diameter / (2.11f * palm), 0.02f, 6f))[0] - 0.6f);
    }

    /// <summary>The hand's length: wrist to the middle finger's knuckle (your model space).</summary>
    private unsafe float GripHandLength(Body body, hkaPose* pose, int side) =>
        PalmNormal(body, pose, side, out _, out var fingers, out _) && float.IsFinite(fingers.X) ? Math.Clamp(fingers.Length(), 0.03f, 0.2f) : 0.08f;

    /// <summary>The grip's frame round the shaft (x: across it, y: its "up" side, z: along it), carried from the
    /// penis's rest direction (out front, a bit down) by the turn to where it points now - so it never flips, even
    /// pointing straight up (crossing with the body's up would fall apart there).</summary>
    private void ShaftFrame(HandHold hold, Quaternion rootTurn, Vector3 z, out Vector3 x, out Vector3 y) {
        var toMine = Quaternion.Inverse(rootTurn);
        var targetTurn = PropShaftOf(hold.Actor) is { } toy ? toy.Turn : Root(hold.Actor, out _, out var t, out _) ? t : rootTurn;
        var restZ = SafeNormal(Vector3.Transform(Vector3.Transform(new Vector3(0, -0.35f, 1), targetTurn), toMine), Vector3.UnitZ);
        var up = Vector3.Transform(Vector3.Transform(Vector3.UnitY, targetTurn), toMine);
        var restX = SafeNormal(Vector3.Cross(up, restZ), Vector3.UnitX);
        x = SafeNormal(Vector3.Transform(restX, FromTo(restZ, z)), restX);
        x = SafeNormal(x - z * Vector3.Dot(x, z), restX);
        y = Vector3.Cross(z, x);
    }

    /// <summary>UI thread: where the hand holds the shaft (that far along the chain as it's drawn - after Customize+
    /// and the like) and which way the shaft runs there. The hand follows the penis, wherever it is.</summary>
    private void GripFromPose(HandHold hold) {
        if(PropShaftOf(hold.Actor) is { } toy) { PropGrip(hold, toy); return; }
        var chains = ZoneDef.All[hold.Zone].Chains;
        if(chains == null || !Root(hold.Actor, out var at, out var turn, out var scale)) return;
        var body = BodyFor(hold.Actor);
        foreach(var chain in chains) {
            var points = new List<Vector3>();
            foreach(var name in chain) {
                if(!ModelPoint(hold.Actor, body, name, out var p)) break;
                points.Add(at + Vector3.Transform(p * scale, turn));
            }
            if(points.Count < 2) continue;
            var total = 0f;
            for(var i = 1; i < points.Count; i++) total += Vector3.Distance(points[i - 1], points[i]);
            if(total < 1e-4f) continue;
            // (on a smooth curve through the joints - the hand glides round the shaft's bend, no kink at each joint)
            if(ShaftCurveAt(points, hold.GripT, out var curveAt, out var curveDir)) {
                hold.GripPointWorld = curveAt;
                hold.ShaftDirWorld = curveDir;
            }
            hold.ChainIndex = Array.IndexOf(chains, chain);
            hold.ChainBase = points[0];
            hold.ChainTip = points[^1];
            hold.ShaftLength = total;
            hold.HasChain = true;
            return;
        }
    }

    /// <summary>The penis's base and tip (the chain that shows: erect if there is one), for the hand to wrap round.</summary>
    /// <summary>The test toy's shaft for a hand that holds it: where along it the hand is, which way it runs there, its
    /// ends and length - as a body's own shaft gives them.</summary>
    private static void PropGrip(HandHold hold, PropShaft toy) {
        var points = new List<Vector3>(toy.Points);
        if(points.Count < 2) return;
        var total = 0f;
        for(var i = 1; i < points.Count; i++) total += Vector3.Distance(points[i - 1], points[i]);
        if(total < 1e-4f) return;
        if(ShaftCurveAt(points, hold.GripT, out var curveAt, out var curveDir)) {
            hold.GripPointWorld = curveAt;
            hold.ShaftDirWorld = curveDir;
        }
        hold.ChainIndex = 0;
        hold.ChainBase = points[0];
        hold.ChainTip = points[^1];
        hold.ShaftLength = total;
        hold.ShaftScale = 1f;
        hold.HasChain = true;
    }

    private void ChainFor(HandHold hold) {
        hold.HasChain = false;
        if(PropShaftOf(hold.Actor) is { } toy) { PropGrip(hold, toy); return; }
        if(ZoneDef.All[hold.Zone].Kind != ZoneKind.Penis) return;
        var chains = ZoneDef.All[hold.Zone].Chains;
        if(chains == null || !Root(hold.Actor, out var at, out var turn, out var scale)) return;
        var body = BodyFor(hold.Actor);
        foreach(var chain in chains) {
            if(!ModelPoint(hold.Actor, body, chain[0], out var start) || !ModelPoint(hold.Actor, body, chain[^1], out var end)) continue;
            hold.ChainBase = at + Vector3.Transform(start * scale, turn);
            hold.ChainTip = at + Vector3.Transform(end * scale, turn);
            hold.HasChain = Vector3.DistanceSquared(hold.ChainBase, hold.ChainTip) > 1e-6f;
            if(!hold.HasChain) return;
            hold.ShaftLength = Vector3.Distance(hold.ChainBase, hold.ChainTip);
            hold.ShaftDirWorld = Vector3.Normalize(hold.ChainTip - hold.ChainBase);
            hold.GripPointWorld = hold.ChainBase + hold.ShaftDirWorld * hold.ShaftLength * hold.GripT;
            return;
        }
    }

    // ---------------------------------------------------------------- the penis grip, taken from an example
    // animation (frame 15, right hand); mirrored for the left hand.
    // Penis frame: Z = base to tip, X = body up x Z (sideways), Y = Z x X. Hand frame: F = wrist to middle knuckle,
    // N = out of the palm, S = N x F.
    private const float GripAlong = 0.279f;
    private const float GripMin = 0.05f, GripMax = 1.15f;                     // how far the hand can stroke (past 1: the tip end)                                   // palm centre along the shaft (0 base, 1 tip)
    private static readonly Vector2 GripOffset = new(-0.0262f, 0.0136f);      // palm centre off the shaft (X, Y), metres
    private const float GripSize = 0.954f;                                    // that character's size
    private static readonly Vector3 GripPalm = new(0.97f, 0.229f, 0.082f);    // palm facing (X, Y, Z)
    private static readonly Vector3 GripFingers = new(0.187f, -0.919f, 0.346f); // fingers (X, Y, Z)
    // each joint's direction in the hand frame (F, N, S)
    private static readonly (string Joint, string Next, Vector3 Way)[] GripJoints = {
        ("j_hito_a", "j_hito_b", new(0.734f, 0.628f, 0.256f)), ("j_hito_b", "iv_hito_c", new(-0.257f, 0.965f, 0.047f)),
        ("j_naka_a", "j_naka_b", new(0.76f, 0.631f, 0.154f)), ("j_naka_b", "iv_naka_c", new(-0.153f, 0.987f, 0.052f)),
        ("j_kusu_a", "j_kusu_b", new(0.732f, 0.681f, 0.019f)), ("j_kusu_b", "iv_kusu_c", new(-0.042f, 0.999f, -0.003f)),
        ("j_ko_a", "j_ko_b", new(0.748f, 0.656f, -0.102f)), ("j_ko_b", "iv_ko_c", new(0.123f, 0.989f, -0.081f)),
        ("j_oya_a", "j_oya_b", new(0.717f, 0.697f, -0.007f)),
    };

    /// <summary>The hand's frame now (model space): fingers, palm facing, side.</summary>
    private unsafe bool HandFrame(Body body, hkaPose* pose, int side, out Vector3 f, out Vector3 n, out Vector3 sAxis) {
        f = n = sAxis = default;
        if(!PalmNormal(body, pose, side, out n, out var fingers, out _)) return false;
        f = Vector3.Normalize(fingers);
        sAxis = Vector3.Cross(n, f);
        return true;
    }

    /// <summary>Poses the fingers like the grip: each joint aimed the way it pointed in the animation.</summary>
    private unsafe void GripFingersPose(Body body, hkaPose* pose, int side, HashSet<int> touched, float open) =>
        PoseFingers(body, pose, side, touched, open, GripJoints);

    private unsafe void PoseFingers(Body body, hkaPose* pose, int side, HashSet<int> touched, float open, (string Joint, string Next, Vector3 Way)[] joints) {
        if(!HandFrame(body, pose, side, out var f, out var n, out var sAxis)) return;
        var s = SideName[side];
        var mirror = side == 0 ? -1f : 1f;   // the grip was taken from a right hand
        Vector3 InHand(Vector3 way) => Vector3.Normalize(f * way.X + n * way.Y + sAxis * way.Z * mirror);
        // a looser grip (for a thicker shaft): every joint bends less - each one only part of the way from the joint
        // before it (the knuckles from the hand); the thumb swings back out toward where it rests
        var keep = 1 - open * 0.55f;
        var before = f;                // the direction the previous joint of this finger points (ends up pointing)
        var turnSoFar = Quaternion.Identity;
        string? finger = null;
        foreach(var (joint, next, way) in joints) {
            var name = joint[..joint.LastIndexOf('_')];
            if(name != finger) { finger = name; before = f; turnSoFar = Quaternion.Identity; }
            var index = BoneIndex(body, pose, $"{joint}_{s}");
            if(!Read(pose, index, out var at, out _) || !Read(pose, BoneIndex(body, pose, $"{next}_{s}"), out var nextAt, out _)) continue;
            var wanted = InHand(way);
            if(open > 0) {
                // the thumb swings out wide - off the palm and away from the fingers
                if(name == "j_oya") wanted = Vector3.Transform(wanted, Quaternion.Slerp(Quaternion.Identity,
                    FromTo(wanted, InHand(ThumbOpen)), Math.Clamp(open * config.ThumbOpen, 0, 1)));
                else {
                    var carried = Vector3.Transform(wanted, turnSoFar);                 // after the joints before it opened
                    var opened = Vector3.Transform(before, Quaternion.Slerp(Quaternion.Identity, FromTo(before, carried), keep));
                    turnSoFar = Quaternion.Normalize(FromTo(carried, opened) * turnSoFar);
                    wanted = opened;
                }
            }
            before = wanted;
            RotateSubtree(body, pose, index, at, FromTo(nextAt - at, wanted), touched);
        }
        // the thumb: exactly as in the example pose (its roll too, which no aiming gets right)
        var exact = joints == GripJoints ? (side == 1 ? ThumbPenisRight : ThumbPenisLeft)
            : joints == BreastGrip.Joints ? (side == 0 ? ThumbBreastLeft : ThumbBreastRight)
            : joints == ButtGrip.Joints ? (side == 0 ? ThumbButtLeft : ThumbButtRight) : null;
        if(exact != null) ExactThumb(body, pose, side, exact, touched);
        // then each finger curls as one (both joints together) until it just touches - eased, not snapped
        if((tubeOn || contactOn) && config.WrapFingers && wrapHold != null && !handsCheapNow) using(Time("hands: fingers wrap")) WrapFingers(body, pose, side, touched, wrapHold);
    }

    // ---------------------------------------------------------------- the thumb, exactly as in the examples
    // Each thumb joint's turn from the skeleton's rest pose, relative to the hand, in the game's model frame (taken from
    // the example blends: their rest vs posed bones, converted from Blender's frame). On a character: the hand's turn
    // now x the hand's rest turn undone x this x the joint's own rest turn - the example's thumb, roll and all.
    private static readonly Quaternion[] ThumbBreastLeft = { new(-0.0417f, 0.0157f, 0.0437f, 0.9981f), new(0.2747f, 0.0691f, -0.0456f, 0.9580f) };
    private static readonly Quaternion[] ThumbBreastRight = { new(-0.0542f, -0.0005f, -0.0245f, 0.9982f), new(0.0703f, -0.0417f, 0.0083f, 0.9966f) };
    private static readonly Quaternion[] ThumbButtLeft = { new(-0.0481f, 0.0285f, 0.0674f, 0.9962f), new(-0.0061f, 0.1862f, -0.0455f, 0.9814f) };
    private static readonly Quaternion[] ThumbButtRight = { new(-0.0769f, -0.0048f, -0.0415f, 0.9962f), new(-0.0393f, -0.1846f, 0.0334f, 0.9814f) };
    private static readonly Quaternion[] ThumbPenisRight = { new(0.2265f, -0.0035f, 0.0935f, 0.9695f), new(0.4295f, 0.3481f, -0.1083f, 0.8262f) };
    private static readonly Quaternion[] ThumbPenisLeft = Array.ConvertAll(ThumbPenisRight, q => new Quaternion(q.X, -q.Y, -q.Z, q.W));   // mirrored

    private readonly Dictionary<(nint Skeleton, int Bone), Quaternion> restTurns = new();

    private unsafe Quaternion RestTurn(hkaPose* pose, int index) {
        var key = ((nint)pose->Skeleton, index);
        if(!restTurns.TryGetValue(key, out var turn)) restTurns[key] = turn = RestTransform(pose, index).Turn;
        return turn;
    }

    /// <summary>Sets the thumb's two joints exactly as in an example pose (relative to the hand as it is now).</summary>
    private unsafe void ExactThumb(Body body, hkaPose* pose, int side, Quaternion[] example, HashSet<int> touched) {
        var s = SideName[side];
        var hand = BoneIndex(body, pose, $"j_te_{s}");
        if(!Read(pose, hand, out _, out var handNow)) return;
        var carry = handNow * Quaternion.Inverse(RestTurn(pose, hand));
        string[] joints = { $"j_oya_a_{s}", $"j_oya_b_{s}" };
        for(var j = 0; j < joints.Length; j++) {
            var bone = BoneIndex(body, pose, joints[j]);
            if(!Read(pose, bone, out var at, out var now)) continue;
            var wanted = Quaternion.Normalize(carry * example[j] * RestTurn(pose, bone));
            RotateSubtree(body, pose, bone, at, Quaternion.Normalize(wanted * Quaternion.Inverse(now)), touched);
        }
    }

    /// <summary>Which arm a bone belongs to (0 left, 1 right; -1 not an arm): the upper arm, forearm and their helpers.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> limbSides = new();

    /// <summary>An arm's bone or its hand's or fingers': which side's (0 left, 1 right) - neither: -1.</summary>
    internal static int ArmOrHandSide(string bone) {
        if(limbSides.TryGetValue(bone, out var known)) return known;
        var side = ArmSide(bone);
        if(side < 0 && (bone.StartsWith("j_te_", StringComparison.Ordinal) || bone.StartsWith("n_hte_", StringComparison.Ordinal) || bone.StartsWith("j_hito_", StringComparison.Ordinal) ||
                        bone.StartsWith("j_naka_", StringComparison.Ordinal) || bone.StartsWith("j_kusu_", StringComparison.Ordinal) || bone.StartsWith("j_ko_", StringComparison.Ordinal) ||
                        bone.StartsWith("j_oya_", StringComparison.Ordinal) || bone.StartsWith("iv_hito_", StringComparison.Ordinal) || bone.StartsWith("iv_naka_", StringComparison.Ordinal) ||
                        bone.StartsWith("iv_kusu_", StringComparison.Ordinal) || bone.StartsWith("iv_ko_", StringComparison.Ordinal) || bone.StartsWith("iv_oya_", StringComparison.Ordinal)))
            side = bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        if(limbSides.Count < 2048) limbSides[bone] = side;
        return side;
    }

    internal static int ArmSide(string bone) {
        if(!(bone.StartsWith("j_ude_", StringComparison.Ordinal) || bone.StartsWith("n_hte_", StringComparison.Ordinal) ||
             bone.StartsWith("n_hhiji_", StringComparison.Ordinal) || bone.StartsWith("n_hkata_", StringComparison.Ordinal) ||
             bone.StartsWith("iv_nitoukin_", StringComparison.Ordinal) || bone.StartsWith("iv_ude_", StringComparison.Ordinal))) return -1;
        return bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
    }

    /// <summary>The turn taking one frame (fingers, palm facing) onto another - both at once.</summary>
    private static Quaternion TurnFrame(Vector3 fromFingers, Vector3 fromFacing, Vector3 toFingers, Vector3 toFacing) {
        static Matrix4x4 Basis(Vector3 f, Vector3 n) {
            n = Vector3.Normalize(n);
            f = SafeNormal(f - n * Vector3.Dot(f, n), SafeNormal(Vector3.Cross(n, Vector3.UnitX), Vector3.UnitY));
            var s = Vector3.Cross(f, n);
            return new Matrix4x4(f.X, f.Y, f.Z, 0, n.X, n.Y, n.Z, 0, s.X, s.Y, s.Z, 0, 0, 0, 0, 1);
        }
        var from = Basis(fromFingers, fromFacing);
        var to = Basis(toFingers, toFacing);
        var turn = Matrix4x4.Transpose(from) * to;
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(turn));
    }

    /// <summary>The elbow's way (round the shoulder-to-wrist line) that lets the forearm lie along the palm - so the
    /// wrist needn't bend right back to make the palm face the skin. Left as it is if it's fine already; else the
    /// nearest way round that's fine (a little turn is preferred to a big one).</summary>
    private static Vector3 PalmFriendlyPole(Vector3 shoulder, Vector3 dir, float d, float upperLength, float foreLength, Vector3 wristTarget, Vector3 palmFace, Vector3 pole) {
        palmFace = SafeNormal(palmFace, -Vector3.UnitZ);
        var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * MathF.Max(d, 1e-4f)), -1, 1);
        float Cost(Vector3 p, float turned) {
            var elbow = shoulder + dir * upperLength * cos + p * upperLength * MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
            var fore = SafeNormal(wristTarget - elbow, dir);
            // how far off lying along the palm the forearm is (0: in the palm's plane; 1: straight into / out of it),
            // past about 40 degrees it starts to count; and a small price for turning the elbow away from where it was
            var off = MathF.Max(0, MathF.Abs(Vector3.Dot(fore, palmFace)) - 0.64f);
            // (and never in toward the body's middle - the elbow would go into the chest)
            var outward = MathF.Sign(shoulder.X);
            var inside = MathF.Max(0, MathF.Abs(shoulder.X) * 0.6f - elbow.X * outward);
            return off * 4 + turned * turned * 0.15f + inside * 40;
        }
        var bestPole = pole;
        var best = Cost(pole, 0);
        if(best <= 0) return pole;
        for(var step = -10; step <= 10; step++) {
            if(step == 0) continue;
            var turned = step / 10f * MathF.PI * 0.8f;   // (up to about 145 degrees round, either way)
            var p = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, turned));
            var cost = Cost(p, MathF.Abs(turned));
            if(cost < best) { best = cost; bestPole = p; }
        }
        return bestPole;
    }

    // the palm must face where it goes: the roll is shared out along the forearm (not stopped short), only a near
    // half turn is held back (so it never flips over); the wrist bends up to 90 degrees
    private const float MaxForearmRoll = ArmReaching.RollMost, MaxWristBend = ArmReaching.BendMost;   // (175 and 90 degrees: ArmReach.cs judges a reach by the same)
    private const float MaxHoldingRoll = 95f * MathF.PI / 180;

    /// <summary>Turns the hand by <paramref name="turn"/> the way an arm does: its roll round the forearm shared out -
    /// half by the forearm (from the elbow), more at the wrist (its helper bone), all of it in the hand - and the rest a
    /// bend at the wrist, each only as far as an arm goes.</summary>
    /// <summary>The hand's <paramref name="turn"/> split as an arm does it: its roll round the forearm (kept on the side it
    /// went last frame, held to what a forearm turns) and the bend left at the wrist (held to what a wrist bends).
    /// <paramref name="store"/>: noted on the hold as this frame's (the last round).</summary>
    private static void SplitWristTurn(Vector3 axis, Quaternion turn, HandHold hold, bool store, out float roll, out Quaternion bend) {
        // split the turn: its roll round the forearm, and the bend that's left
        var along = Vector3.Dot(new Vector3(turn.X, turn.Y, turn.Z), axis);
        var rollQ = new Quaternion(axis * along, turn.W);
        if(rollQ.LengthSquared() < 1e-8f) rollQ = Quaternion.Identity;
        rollQ = Quaternion.Normalize(rollQ);
        // signed, round the forearm (both parts from the normalized roll: the raw axial part against the normalized W
        // read a roll too small whenever the wrist also bent, and left the rest of the roll in the bend)
        roll = 2 * MathF.Atan2(Vector3.Dot(new Vector3(rollQ.X, rollQ.Y, rollQ.Z), axis), rollQ.W);
        if(roll > MathF.PI) roll -= 2 * MathF.PI;
        if(roll < -MathF.PI) roll += 2 * MathF.PI;
        // round the back (near a half turn either way): the way it went last frame, not flipping sides each frame
        // (...only there: kept on last frame's side from anywhere, a forearm once taken round the back stayed wrung the
        // long way - the wrist turned right round on itself - till the hand came all the way back past where it began)
        const float roundBack = 150f * MathF.PI / 180;
        if(hold.HasRoll && MathF.Abs(roll) > roundBack && MathF.Abs(hold.Roll) > roundBack && MathF.Sign(roll) != MathF.Sign(hold.Roll))
            roll += MathF.Sign(hold.Roll) * 2 * MathF.PI;
        // holding hands: only as far as a forearm turns comfortably (the palm a bit off rather than the forearm wrung)
        var maxRoll = ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand ? MaxHoldingRoll : MaxForearmRoll;
        roll = Math.Clamp(roll, -maxRoll, maxRoll);
        // (the bend is what's left of the turn once the clamped roll is taken out)
        bend = Quaternion.Normalize(turn * Quaternion.Inverse(Quaternion.CreateFromAxisAngle(axis, roll)));
        var bendAngle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(bend.W), 0, 1));
        if(store) {
            hold.Roll = roll;
            hold.HasRoll = true;
            hold.WristBend = bendAngle;
        }
        if(bendAngle > MaxWristBend) bend = Quaternion.Slerp(Quaternion.Identity, bend, MaxWristBend / bendAngle);
    }

    /// <summary>The hand's whole turn as <see cref="WristLimited"/> will leave it (the forearm's roll included), for turning
    /// the hand alone in the rounds before the last.</summary>
    private static Quaternion LimitedHandTurn(Vector3 elbow, Vector3 wrist, Quaternion turn, HandHold hold) {
        var axis = SafeNormal(wrist - elbow, Vector3.UnitY);
        SplitWristTurn(axis, turn, hold, false, out var roll, out var bend);
        return Quaternion.Normalize(bend * Quaternion.CreateFromAxisAngle(axis, roll));
    }

    private unsafe void WristLimited(Body body, hkaPose* pose, int side, int fore, int hand, Vector3 elbow, Vector3 wrist, Quaternion turn, HashSet<int> touched, HandHold hold) {
        var axis = SafeNormal(wrist - elbow, Vector3.UnitY);
        SplitWristTurn(axis, turn, hold, true, out var roll, out var bend);
        Quaternion Roll(float share) => Quaternion.CreateFromAxisAngle(axis, roll * share);
        var s = SideName[side];
        // the helpers start from the skeleton's rest (not the animation's twist)
        var wristHelper = BoneIndex(body, pose, $"n_hte_{s}");
        var elbowHelper = BoneIndex(body, pose, $"n_hhiji_{s}");
        if(wristHelper >= 0) ResetToReference(body, pose, wristHelper, touched);
        if(elbowHelper >= 0) ResetToReference(body, pose, elbowHelper, touched);
        // half the roll in the forearm (it carries the hand and the helpers with it)...
        RotateSubtree(body, pose, fore, elbow, Roll(0.5f), touched);
        // ...the elbow's helper turned back a little (the skin at the elbow barely turns), the wrist's on further...
        if(elbowHelper >= 0 && Read(pose, elbowHelper, out var elbowHelperAt, out _)) RotateSubtree(body, pose, elbowHelper, elbowHelperAt, Roll(-0.25f), touched);
        if(wristHelper >= 0 && Read(pose, wristHelper, out var wristHelperAt, out _)) RotateSubtree(body, pose, wristHelper, wristHelperAt, Roll(0.3f), touched);
        // ...and the hand the rest of its roll, then its bend
        Read(pose, hand, out var wristNow, out _);
        RotateSubtree(body, pose, hand, wristNow, Quaternion.Normalize(bend * Roll(0.5f)), touched);
    }

    /// <summary>The skin round a spot (the skin points round the hand, your model space): its facing averaged over
    /// <paramref name="radius"/>, the way it curves most (round an arm / a thigh) and how rounded it is there (0 flat .. 1).</summary>
    /// <summary>A direction turned part of the way (0..1) round to another - along the arc between them, so its length and
    /// its sweep stay even for one nearly opposite (round the given axis then).</summary>
    private static Vector3 TurnToward(Vector3 from, Vector3 to, float share, Vector3 axisIfOpposite) {
        if(from.LengthSquared() < 1e-8f || to.LengthSquared() < 1e-8f) return to;
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(from, to), -1f, 1f));
        if(angle < 1e-3f || share >= 1) return to;
        var axis = Vector3.Cross(from, to);
        if(axis.LengthSquared() < 1e-5f) axis = axisIfOpposite - from * Vector3.Dot(axisIfOpposite, from);
        if(axis.LengthSquared() < 1e-8f) return to;
        return Vector3.Normalize(Vector3.Transform(from, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle * Math.Clamp(share, 0f, 1f))));
    }

    // (only what faces the side `outward` is on: the skin round a spot goes on round a hem or a collar's edge onto the
    // cloth's other side, which faces the opposite way - averaged in, the facing went over from step to step)
    private bool SurfaceAround(Vector3 spot, Vector3 outward, float radius, out Vector3 facing, out Vector3 roundWay, out float roundness) {
        facing = roundWay = default; roundness = 0;
        var sum = Vector3.Zero;
        var count = 0;
        for(var i = 0; i < contactAt.Count; i++) {
            var d = Vector3.Distance(contactAt[i], spot);
            if(d > radius || Vector3.Dot(contactNormal[i], outward) <= 0) continue;
            sum += contactNormal[i] * (1 - d / radius * 0.5f);
            count++;
        }
        if(count < 6 || sum.LengthSquared() < 1e-8f) return false;
        facing = Vector3.Normalize(sum);
        // how the facings spread over a wider patch: they change most going round a rounded part
        var wide = radius * 1.8f;
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        var n = 0;
        for(var i = 0; i < contactAt.Count; i++) {
            if(Vector3.Distance(contactAt[i], spot) > wide || Vector3.Dot(contactNormal[i], outward) <= 0) continue;
            var dn = contactNormal[i] - facing;
            xx += dn.X * dn.X; xy += dn.X * dn.Y; xz += dn.X * dn.Z; yy += dn.Y * dn.Y; yz += dn.Y * dn.Z; zz += dn.Z * dn.Z;
            n++;
        }
        if(n < 6) return true;
        // its biggest spread direction (a few rounds of the power method), flat to the skin
        var v = SafeNormal(Vector3.Cross(facing, Vector3.UnitY), Vector3.UnitX);
        for(var k = 0; k < 8; k++) {
            var next = new Vector3(xx * v.X + xy * v.Y + xz * v.Z, xy * v.X + yy * v.Y + yz * v.Z, xz * v.X + yz * v.Y + zz * v.Z);
            if(next.LengthSquared() < 1e-12f) return true;
            v = Vector3.Normalize(next);
        }
        roundWay = SafeNormal(v - facing * Vector3.Dot(v, facing), v);
        var spread = (xx + yy + zz) / n;                     // the facings' average squared change (radians^2, roughly)
        // (rounded one way much more than across it - an arm, a thigh, a waist; on a dome or a saddle the way it curves most
        // swaps over from spot to spot, a quarter turn: faded out toward there)
        var total = xx + yy + zz;
        var most = v.X * (xx * v.X + xy * v.Y + xz * v.Z) + v.Y * (xy * v.X + yy * v.Y + yz * v.Z) + v.Z * (xz * v.X + yz * v.Y + zz * v.Z);
        var oneWay = total > 1e-12f ? Math.Clamp((2 * most - total) / total / 0.5f, 0, 1) : 0;
        roundness = Math.Clamp((spread - 0.02f) / 0.12f, 0, 1) * oneWay;
        return true;
    }

    private HandHold? wrapHold;
    private Matrix4x4 fingerDelta = Matrix4x4.Identity;   // the drawn hand vs ours (Customize+ & co), model space   // the hold whose fingers are being posed (its eased curls)
    private const float CurlA = 45f, CurlB = 55f, CurlMin = -0.35f, CurlMax = 1f;   // degrees per joint at curl 1

    /// <summary>The middle / tip joint's share of a curl: all of it curling in, only a little opening past straight
    /// (a finger tip can't fold back - the opening is done at the knuckle).</summary>
    /// <summary>The hand near enough the camera (and on screen) for its fingers touching the skin to be seen.</summary>
    private unsafe bool FingersSeen(Body body, hkaPose* pose, int side) {
        if(!Root(body.Actor, out var rootAt, out var rootTurn, out var rootScale) ||
            !Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wrist, out _)) return true;
        var world = rootAt + Vector3.Transform(wrist * rootScale, rootTurn);
        if(CameraPosition(out var camera) && Vector3.Distance(camera, world) > FingerDetailDistance * MathF.Max(rootScale.Y, 0.5f)) return false;
        return GameGui.WorldToScreen(world, out _);
    }
    private const float FingerDetailDistance = 3.5f;   // metres (times the character's size)

    private static float TipCurl(float t) => t >= 0 ? t : t * 0.25f;
    // the thumb tip's hinge (left hand), against (toward the palm's facing, across the thumb): from the example poses
    private static readonly Vector2 ThumbTipHinge = new(0.79f, 0.61f);

    /// <summary>Curls each finger (knuckle and middle joint together, like a real finger closing) until its skin -
    /// or its bones, if the hand's skin isn't known - just touches the part, then eases there.</summary>
    private readonly List<Vector3> wrapPoints = new();
    private readonly List<bool> wrapOnTip = new();
    private readonly HashSet<int> wrapTipBones = new();
    private unsafe void WrapFingers(Body body, hkaPose* pose, int side, HashSet<int> touched, HandHold hold) {
        if(!HandFrame(body, pose, side, out var f, out var n, out _)) return;
        var hinge = SafeNormal(Vector3.Cross(f, n), Vector3.UnitX);   // turning round it takes the fingers toward the palm side
        var s = SideName[side];
        var useSkin = HasHandSkin(body.Actor, side);
        var dt = Math.Clamp(hold.PreviewStep > 0f ? hold.PreviewStep : lastDt, 0, 0.1f);
        // the camera far from the hand (or the hand off screen): nobody can see the fingers touch - no working out
        // where they would (each keeps its last curl; the plain grip if it never had one)
        var seen = FingersSeen(body, pose, side);
        var points = wrapPoints;
        var onB = wrapOnTip;
        // the four fingers, then the thumb (it bends across the palm: round its own line, toward the palm side)
        for(var i = 0; i <= Fingers.Length; i++) {
            var thumb = i == Fingers.Length;
            var digit = thumb ? "oya" : Fingers[i];
            int a = BoneIndex(body, pose, $"j_{digit}_a_{s}"), b = BoneIndex(body, pose, $"j_{digit}_b_{s}");
            if(!Read(pose, a, out var pivotA, out _) || !Read(pose, b, out var pivotB, out _)) continue;
            var mirrorHand = side == 0 ? -1f : 1f;
            var thumbLaid = false;
            if(thumb) {
                // tuning: where the thumb points before it's curled - spread (away from / toward the index finger, in the
                // palm's plane), lift (out of / into the palm's plane), twist (round its own length)
                var thumbDir = SafeNormal(pivotB - pivotA, f);
                var liftAxis = SafeNormal(Vector3.Cross(thumbDir, n), hinge);
                const float rad = MathF.PI / 180;
                var aim = Quaternion.CreateFromAxisAngle(n, config.ThumbSpread * rad * mirrorHand) *
                    Quaternion.CreateFromAxisAngle(liftAxis, config.ThumbLift * rad) *
                    Quaternion.CreateFromAxisAngle(thumbDir, config.ThumbTwist * rad * mirrorHand);
                if(aim != Quaternion.Identity) {
                    RotateSubtree(body, pose, a, pivotA, Quaternion.Normalize(aim), touched);
                    Read(pose, b, out pivotB, out _);
                }
                // (/slappy hand demo - resting on the skin with the open hand: the thumb laid level with the palm, that far
                // out from the fingers' way; from there it drops onto the skin (or lifts out of it) and its tip bends over it.
                // As it came - the skeleton's rest - it stood wherever that left it, with only the one bend to reach the skin)
                thumbLaid = handDemoThumb && contactOn && !tubeOn && hold.Zone == ZoneDef.SkinZone && !(handDemoShapes && hold.ShapeNow != null);
                if(thumbLaid) {
                    var dirNow = SafeNormal(pivotB - pivotA, f);
                    var level = dirNow - n * Vector3.Dot(dirNow, n);
                    var outWay = SafeNormal(level - f * Vector3.Dot(level, f), hinge);   // (across the palm, the thumb's side)
                    var want = SafeNormal(f * MathF.Cos(handDemoThumbSpread * rad) + outWay * MathF.Sin(handDemoThumbSpread * rad), dirNow);
                    RotateSubtree(body, pose, a, pivotA, FromTo(dirNow, want), touched);
                    Read(pose, b, out pivotB, out _);
                }
            }
            var digitHinge = hinge;
            var tipHinge = hinge;   // the middle / tip joint's hinge (as the digit is now, before its own curl)
            if(thumb) {
                var thumbDir = SafeNormal(pivotB - pivotA, f);
                digitHinge = SafeNormal(Vector3.Cross(thumbDir, n), hinge);
                // tuning: which way it bends (its hinge turned round its own length)
                if(config.ThumbHinge != 0)
                    digitHinge = Vector3.Transform(digitHinge, Quaternion.CreateFromAxisAngle(thumbDir, config.ThumbHinge * MathF.PI / 180 * mirrorHand));
                // the tip joint: a plain hinge fixed to the thumb (it only bends toward its pad, never sideways) - its
                // axis measured from the example poses, against the thumb's line and the palm's facing
                var towardPalm = SafeNormal(n - thumbDir * Vector3.Dot(n, thumbDir), liftAxisFor(thumbDir));
                var across = Vector3.Cross(thumbDir, towardPalm);
                tipHinge = SafeNormal(-(towardPalm * ThumbTipHinge.X + across * ThumbTipHinge.Y * (side == 0 ? 1 : -1)), digitHinge);
                // curling it must take the tip toward the palm side (as in the examples) - never back toward the nail
                var tipDir = thumbDir;
                if(Read(pose, b, out var tipFrom, out _)) {
                    var tipBone = BoneIndex(body, pose, $"iv_oya_c_{s}");
                    if(Read(pose, tipBone, out var tipTo, out _)) tipDir = SafeNormal(tipTo - tipFrom, thumbDir);
                }
                var bent = Vector3.Transform(tipDir, Quaternion.CreateFromAxisAngle(tipHinge, 0.3f));
                if(Vector3.Dot(bent - tipDir, n) < 0) tipHinge = -tipHinge;
            }
            Vector3 liftAxisFor(Vector3 d) => SafeNormal(Vector3.Cross(d, n), hinge);
            float bendA = thumb ? (thumbLaid ? MathF.Max(config.ThumbBaseBend, 40f) : config.ThumbBaseBend) : CurlA, bendB = thumb ? (thumbLaid ? 30f : 0) : CurlB;   // (the thumb's tip: as in the example)
            // the penis grip (made for the arm): the thumb closes straight onto the shaft, round the line that takes it
            // there - and far enough to, whatever its thickness (from the example's few degrees it floated off a thin
            // one, and sank into a thick one)
            if(thumb && tubeOn && AdaptiveGrip(hold) && ZoneDef.All[hold.Zone].Kind == ZoneKind.Penis) {
                var thumbLine = SafeNormal(pivotB - pivotA, f);
                var nearTip = pivotB + (pivotB - pivotA) * 0.9f;
                var off = nearTip - tubeAt;
                var toAxis = -(off - tubeDir * Vector3.Dot(off, tubeDir));
                var ontoShaft = Vector3.Cross(thumbLine, toAxis);
                if(ontoShaft.LengthSquared() > 1e-10f) digitHinge = Vector3.Normalize(ontoShaft);
                bendA = ThumbOntoShaftBend;
            }
            // the finger's points: its skin (a few dozen), else its joints and an estimated tip
            points.Clear(); onB.Clear();
            var subB = Subtree(body, pose, b);
            var thickness = SkinTouch;
            // (where it touches is worked out every other frame - the two hands taking turns; the finger eases there
            // every frame regardless)
            var fresh = seen && (float.IsNaN(hold.CurlGoal[i]) || (hold.PreviewStep > 0f ? hold.PreviewWrapNow : (renderFrame + side) % 2 == 0));
            if(useSkin && fresh) {
                using var handSkin = Time("wrap: hand skin");
                // (posed once, sorted by which joint each hangs off - not twice over)
                singleBone.Clear();
                foreach(var k in Subtree(body, pose, a)) singleBone.Add(k);
                fingerSkinBones.Clear();
                HandSkinOn(body, pose, body.Actor, side, singleBone, handPoints, fingerSkinBones);
                var setB = wrapTipBones;
                setB.Clear();
                foreach(var k in subB) setB.Add(k);
                var step = Math.Max(1, handPoints.Count / 16);
                for(var k = 0; k < handPoints.Count; k += step) { points.Add(handPoints[k]); onB.Add(setB.Contains(fingerSkinBones[k])); }
            }
            if(points.Count == 0 && fresh) {
                thickness = fingerThickness;
                var c = thumb ? -1 : BoneIndex(body, pose, $"iv_{digit}_c_{s}");
                var end = Read(pose, c, out var cAt, out _) ? cAt : pivotB + (pivotB - pivotA) * 0.8f;
                points.Add(pivotB); onB.Add(true);
                points.Add(end); onB.Add(true);
                points.Add(end + SafeNormal(end - pivotB, f) * Vector3.Distance(pivotB, end) * 0.9f); onB.Add(true);
            }
            float target;
            if(!fresh) target = float.IsNaN(hold.CurlGoal[i]) ? 0 : hold.CurlGoal[i];
            else {
            using var search = Time("wrap: touch search");
            // only the part of the digit that curling moves counts: the skin right at its knuckle sits where the palm is
            // (on the skin) whatever the curl - counting it, every curl looks "in" and the finger flew wide open
            var digitLength = 0f;
            foreach(var q in points) digitLength = MathF.Max(digitLength, Vector3.Distance(q, pivotA));
            for(var k = points.Count - 1; k >= 0 && points.Count > 2; k--)
                if(Vector3.Distance(points[k], pivotA) < digitLength * 0.35f) { points.RemoveAt(k); onB.RemoveAt(k); }
            var drawn = fingerDelta;
            float Gap(Vector3 q) {
                q = Vector3.Transform(q, drawn);   // where that point of the finger is drawn
                return contactOn ? SkinGap(q) - thickness : TubeDistance(q) - TubeRadiusAt(q) - thickness;
            }
            // how far the digit is off the skin (its nearest point; negative: in it) at a curl
            float Closest(float t, bool stopOnContact = false) {
                var ra = Quaternion.CreateFromAxisAngle(digitHinge, t * bendA * MathF.PI / 180);
                var rb = Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Transform(tipHinge, ra), tipHinge), TipCurl(t) * bendB * MathF.PI / 180);
                var pivotBNow = pivotA + Vector3.Transform(pivotB - pivotA, ra);
                var closest = float.MaxValue;
                for(var k = 0; k < points.Count; k++) {
                    var q = pivotA + Vector3.Transform(points[k] - pivotA, ra);
                    if(onB[k]) q = pivotBNow + Vector3.Transform(q - pivotBNow, rb);
                    closest = MathF.Min(closest, Gap(q));
                    if(stopOnContact && closest < 0f) break;
                }
                return closest;
            }
            // look for contact from the uncurled pose, or the closest pose when the finger can't reach
            const int Samples = 12;
            const int Refine = 6;
            float At(int k) => CurlMin + (CurlMax - CurlMin) * k / Samples;
            // test outward from zero only in the direction that can bring the finger to the skin
            var startAt = Math.Clamp((int)MathF.Round(Samples * (0 - CurlMin) / (CurlMax - CurlMin)), 0, Samples);
            var zero = At(startAt);
            var zeroGap = Closest(zero);
            var previous = zero;
            target = zero;
            var bestGap = zeroGap;
            if(zeroGap >= 0f) {
                for(var k = startAt + 1; k <= Samples; k++) {
                    var next = At(k);
                    var gap = Closest(next, stopOnContact: true);
                    if(!(gap >= 0f)) {
                        target = RefineTouch(previous, next);
                        break;
                    }
                    if(gap < bestGap) { target = next; bestGap = gap; }
                    previous = next;
                }
            } else {
                for(var k = startAt - 1; k >= 0; k--) {
                    var next = At(k);
                    var gap = Closest(next);
                    if(gap >= 0f) {
                        target = RefineTouch(next, previous);
                        break;
                    }
                    if(gap > bestGap + 0.001f) { target = next; bestGap = gap; }
                    previous = next;
                }
            }

            float RefineTouch(float clear, float blocked) {
                for(var r = 0; r < Refine; r++) {
                    var mid = (clear + blocked) / 2;
                    if(Closest(mid, stopOnContact: true) >= 0f) clear = mid;
                    else blocked = mid;
                }
                return clear;
            }
            hold.CurlGoal[i] = target;
            }
            // eased: opening (getting out of the skin) quicker than closing
            var rate = target < hold.Curl[i] ? 22f : 10f;
            hold.Curl[i] += (target - hold.Curl[i]) * (1 - MathF.Exp(-dt * rate));
            var t = hold.Curl[i];
            if(MathF.Abs(t) < 1e-4f) continue;
            var baseTurn = Quaternion.CreateFromAxisAngle(digitHinge, t * bendA * MathF.PI / 180);
            RotateSubtree(body, pose, a, pivotA, baseTurn, touched);
            if(Read(pose, b, out var bNow, out _))
                RotateSubtree(body, pose, b, bNow, Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Transform(tipHinge, baseTurn), tipHinge), TipCurl(t) * bendB * MathF.PI / 180), touched);
        }
    }

    // ---------------------------------------------------------------- breast / butt grips, from the example poses
    // (example poses: a character grabbing herself). Stored for the LEFT part
    // (mirrored for the right one) in the body frame: X = the body's left, Y = up, Z = forward. The palm's spot is
    // measured from the part's bone in spine lengths (j_kosi to j_kubi), so it fits any size.
    // Joints: each finger joint's direction in the hand frame (F, N, S) of a right hand (mirrored for the left).
    private sealed record PartGrip(float Width, Vector3 Offset, Vector3 Palm, Vector3 Fingers, Vector3 OthersFingers,
        (string Joint, string Next, Vector3 Way)[] Joints, Vector3 Elbow);   // Elbow: which way it bends (body frame), on yourself

    private static readonly PartGrip BreastGrip = new(0.4533f,
        new(0.1699f, -0.1192f, 0.4197f), new(-0.416f, 0.54f, -0.731f), new(-0.671f, 0.361f, 0.648f),
        new(0f, 1f, 0f),   // someone else's: your fingers point up her chest (you're in front of her)
        new (string, string, Vector3)[] {
            ("j_hito_a", "j_hito_b", new(0.721f, 0.653f, 0.231f)), ("j_hito_b", "iv_hito_c", new(0.266f, 0.959f, 0.103f)),
            ("j_naka_a", "j_naka_b", new(0.729f, 0.649f, 0.218f)), ("j_naka_b", "iv_naka_c", new(0.265f, 0.963f, 0.054f)),
            ("j_kusu_a", "j_kusu_b", new(0.738f, 0.647f, 0.19f)), ("j_kusu_b", "iv_kusu_c", new(0.242f, 0.969f, -0.053f)),
            ("j_ko_a", "j_ko_b", new(0.721f, 0.673f, 0.162f)), ("j_ko_b", "iv_ko_c", new(0.34f, 0.939f, -0.056f)),
            ("j_oya_a", "j_oya_b", new(0.76f, 0.326f, -0.563f)),
        }, new(0.436f, -0.516f, -0.737f));

    // the balls: cupped from below - the palm up under the ball, the fingers round its front-bottom (someone else's:
    // your fingers pointing back between their legs, you're in front of them)
    private static readonly PartGrip BallsGrip = new(0.4533f,
        new(0.0f, -0.045f, 0.015f), new(0f, 0.97f, -0.24f), new(0f, 0.1f, 0.99f),
        new(0f, 0.15f, -0.99f),
        new (string, string, Vector3)[] {
            ("j_hito_a", "j_hito_b", new(0.93f, 0.36f, 0.05f)), ("j_hito_b", "iv_hito_c", new(0.6f, 0.8f, 0.02f)),
            ("j_naka_a", "j_naka_b", new(0.94f, 0.34f, 0.02f)), ("j_naka_b", "iv_naka_c", new(0.58f, 0.81f, 0.0f)),
            ("j_kusu_a", "j_kusu_b", new(0.94f, 0.33f, -0.03f)), ("j_kusu_b", "iv_kusu_c", new(0.6f, 0.8f, -0.03f)),
            ("j_ko_a", "j_ko_b", new(0.93f, 0.35f, -0.08f)), ("j_ko_b", "iv_ko_c", new(0.62f, 0.78f, -0.05f)),
            ("j_oya_a", "j_oya_b", new(0.76f, 0.33f, -0.56f)),
        }, new(0.3f, -0.9f, -0.3f));

    private static readonly PartGrip ButtGrip = new(0.4533f,
        new(0.108f, -0.232f, -0.075f), new(-0.141f, 0.989f, -0.036f), new(-0.254f, -0.001f, 0.967f),
        new(0f, -1f, 0f),   // someone else's: your fingers point down their cheek
        new (string, string, Vector3)[] {
            ("j_hito_a", "j_hito_b", new(0.985f, 0.149f, -0.092f)), ("j_hito_b", "iv_hito_c", new(0.864f, 0.496f, -0.084f)),
            ("j_naka_a", "j_naka_b", new(0.993f, 0.119f, 0.029f)), ("j_naka_b", "iv_naka_c", new(0.73f, 0.683f, 0.027f)),
            ("j_kusu_a", "j_kusu_b", new(0.992f, 0.087f, 0.093f)), ("j_kusu_b", "iv_kusu_c", new(0.754f, 0.653f, 0.079f)),
            ("j_ko_a", "j_ko_b", new(0.988f, 0.128f, 0.092f)), ("j_ko_b", "iv_ko_c", new(0.79f, 0.608f, 0.082f)),
            ("j_oya_a", "j_oya_b", new(0.759f, 0.339f, -0.556f)),
        }, new(0.307f, -0.896f, -0.318f));

    // tuned in game on top of the example poses (side, up, forward cm; turn, tilt, roll; finger, thumb curl; elbow)
    private static readonly float[] ButtBase = { -2.5f, 8.5f, -5.3f, 16.2f, 90f, 20.3f, 0f, 0f, -90f };
    private static readonly float[] BreastBase = new float[Settings.TuneLength];
    private static float[] BaseTune(ZoneKind kind) => kind == ZoneKind.Butt ? ButtBase : BreastBase;

    private const float PartFollow = 0.8f;
    private const float GlideSpeed = 9f;                            // how quickly the hand glides to a new spot (higher: quicker)
    private const float GlideSpring = 15f;                          // (the same for the hand on the skin - a spring's: as quick, smoother)
    private const float HandTurnEase = 16f;                         // how quickly the hand turns to a new way (higher: quicker)
    private const float MaxShoulderTurn = 10f * MathF.PI / 180;
    private const float ShoulderRiseFrom = 60f * MathF.PI / 180, ShoulderRiseMost = 40f * MathF.PI / 180;   // (the shoulder rising with the arm reaching up: from this far up, at most this)
    private const float ShoulderDrop = 0.2f;                        // how much of a downward reach the collarbone follows    // the collarbone turns at most this much
    private const float SlapWindTime = 0.16f, SlapSwingTime = 0.07f, SlapBackTime = 0.45f;   // a slap: the wind-up, the swing in, back to the animation
    private const float SlapWindBack = 0.24f, SlapWindUp = 0.10f;   // (wound up: the palm this far back off the spot, and up)
    private static float SlapHitAt(HandHold hold) => hold.SlapArc ? SlapSwing.HitAt : SlapWindTime + SlapSwingTime;
    private const float ReachTime = 0.25f, ReleaseTime = 0.6f;     // seconds to take hold / to go back to the animation
    private const float PalmThickness = 0.013f, FingerThickness = 0.008f;   // palm / finger bone line to its skin, model units
    private const float SkinTouch = 0.002f;                                  // the hand's own skin this far off the part's
    private readonly HashSet<int> singleBone = new();
    private readonly List<Vector3> handPoints = new();   // how much of the part's bone turn the hand follows

    private static PartGrip? PartGripFor(ZoneKind kind) => kind switch {
        ZoneKind.Breasts => BreastGrip, ZoneKind.Butt => ButtGrip, ZoneKind.Balls => BallsGrip, _ => null,
    };

    /// <summary>Hands only grab these (the rest: the normal grab).</summary>
    /// <summary>The penis grip made for the arm: as you've set it - always for a stroking hand (a hand DPS), so it's
    /// the same on every screen whatever each one's own setting.</summary>
    private bool AdaptiveGrip(HandHold hold) => config.PenisAdaptiveGrip || hold.Stroking;

    private static bool HandsGrab(ZoneDef def) => def.Kind is ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Skin or ZoneKind.Hand or ZoneKind.Penis
        or ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair or ZoneKind.Balls;

    /// <summary>A part's bone and its body's frame (world): left, up, forward, and the width the grip is measured in.</summary>
    private bool PartFrame(nint actor, ZoneDef def, out Vector3 anchor, out Vector3 left, out Vector3 up, out Vector3 forward, out float width) {
        anchor = left = up = forward = default; width = 0;
        if(!Root(actor, out var at, out var turn, out var scale)) return false;
        var body = BodyFor(actor);
        Vector3 World(Vector3 model) => at + Vector3.Transform(model * scale, turn);
        var breasts = def.Kind == ZoneKind.Breasts;
        if(!ModelPoint(actor, body, def.Bone, out var bone) ||
            !ModelPoint(actor, body, breasts ? "j_ude_a_l" : "j_asi_a_l", out var l) || !ModelPoint(actor, body, breasts ? "j_ude_a_r" : "j_asi_a_r", out var r) ||
            !ModelPoint(actor, body, breasts ? "j_sebo_c" : "j_kosi", out var low) || !ModelPoint(actor, body, breasts ? "j_kubi" : "j_sebo_a", out var high) ||
            !ModelPoint(actor, body, "j_kosi", out var pelvis) || !ModelPoint(actor, body, "j_kubi", out var neck)) return false;
        anchor = World(bone);
        width = Vector3.Distance(World(pelvis), World(neck));   // the spine: the size the grip is measured in
        var across = World(l) - World(r);
        if(width < 1e-4f || across.LengthSquared() < 1e-8f) return false;
        left = Vector3.Normalize(across);
        var rise = World(high) - World(low);
        up = SafeNormal(rise - left * Vector3.Dot(rise, left), Vector3.UnitY);
        forward = Vector3.Cross(left, up);
        return true;
    }

    // the thumb opened wide, in the hand frame (right hand): forward, off the palm, out to the side
    private static readonly Vector3 ThumbOpen = Vector3.Normalize(new(0.5f, -0.1f, -0.86f));

    private readonly List<Target> scratch = new();

    /// <summary>One part's circle (centre, outward...) on a character, whatever the part toggles say.</summary>
    private bool TargetFor(nint actor, int zone, out Target target) {
        target = default;
        if(!CameraPosition(out var camera)) return false;
        scratch.Clear();
        // (a hand on the skin itself, or on a hand: found on the mesh - never a circle)
        if((uint)zone >= (uint)ZoneDef.All.Length || ZoneDef.All[zone].Kind is ZoneKind.Skin or ZoneKind.Hand) return false;
        AddTargets(actor, camera, scratch, heldZone: zone);   // (only the part held: not every part's circle for the one)
        foreach(var t in scratch) if(t.Zone == zone) { target = t; return true; }
        return false;
    }

    private static bool ToSelfModel(nint actor, Vector3 world, out Vector3 local) {
        local = default;
        if(!Root(actor, out var at, out var turn, out var scale)) return false;
        local = Vector3.Transform(world - at, Quaternion.Inverse(turn)) / scale;
        return true;
    }

    /// <summary>Can that hand get its wrist near <paramref name="world"/>? (shoulder to point, against arm length)</summary>
    private bool HandReaches(nint actor, int side, Vector3 world, out float reach, out float distance) {
        reach = distance = 0;
        var body = HandBody(actor);
        var s = SideName[side];
        if(!ModelPoint(actor, body, $"j_ude_a_{s}", out var shoulder) || !ModelPoint(actor, body, $"j_ude_b_{s}", out var elbow) ||
            !ModelPoint(actor, body, $"j_te_{s}", out var wrist) || !ToSelfModel(actor, world, out var local)) return false;
        reach = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
        distance = Vector3.Distance(shoulder, local);
        // a little slack: the palm sits past the wrist - and as far past your arm's length as a held spot can get before
        // the hand lets go (a hair less, so it doesn't take hold and let go straight away): grabbing reaches as far as holding
        if(distance <= reach * GrabStretch + 0.06f) return true;
        // (out of the arm's reach as you stand - but the legs take you to it: stepped in, crouched, down on the knees - KissLegs.cs;
        // anything from the floor up to as high as the hand goes, not much more than half your height off)
        if(!config.GrabCrouchOn || SelfRiding()) return false;
        var size = shoulder.Y / 1.29f;
        var flat = MathF.Sqrt(local.X * local.X + local.Z * local.Z);
        return size > 0.1f && local.Y > -0.15f * size && local.Y < shoulder.Y + reach && flat <= reach * 0.9f + 0.35f * size;   // (bowed over, down on the knees: that much further forward - nobody's slid over to it)
    }

    /// <summary>How far past your arm's length you can take hold (times its length): the let-go distance, a hair less.</summary>
    private float GrabStretch => 1 + MathF.Max(0, config.LetGoPast / 100f - 0.05f);

    // ---------------------------------------------------------------- posing (render hook)

    private static unsafe int[] Subtree(Body body, hkaPose* pose, int root) {
        if(body.Subtrees.TryGetValue(root, out var cached)) return cached;
        var parents = pose->Skeleton->ParentIndices;
        var list = new List<int> { root };
        // bones come after their parents, so one pass collects every descendant
        var inTree = new HashSet<int> { root };
        for(var i = root + 1; i < parents.Length; i++)
            if(inTree.Contains(parents[i])) { inTree.Add(i); list.Add(i); }
        return body.Subtrees[root] = list.ToArray();
    }

    // ---- the upper body turned toward what the hands hold, off to the side or round behind (each one's own: eased)
    private readonly Dictionary<nint, float> handsTwist = new();   // (radians, + to the left)
    private volatile bool selfTargeting;                           // (you have someone targeted - from the game's update)
    private readonly Dictionary<nint, float> twistLook = new();    // (how much of the turn the neck gives back: someone targeted - 0 to 1)
    private readonly Dictionary<nint, Dictionary<int, (hkQsTransformf Base, hkQsTransformf Result)>> twistWritten = new();
    private static readonly string[] TwistJoints = { "j_sebo_a", "j_sebo_b", "j_sebo_c" };
    private static readonly float[] TwistShare = { 0.3f, 0.35f, 0.35f };
    private const float TwistFree = 30f * MathF.PI / 180f;    // (this far round: the arm alone)
    private const float TwistMost = 50f * MathF.PI / 180f;    // (no further than this - the hips stay as they are)
    private readonly HashSet<int> twistTouched = new();

    private static bool SameBone(in hkQsTransformf a, in hkQsTransformf b) =>
        a.Translation.X == b.Translation.X && a.Translation.Y == b.Translation.Y && a.Translation.Z == b.Translation.Z &&
        a.Rotation.X == b.Rotation.X && a.Rotation.Y == b.Rotation.Y && a.Rotation.Z == b.Rotation.Z && a.Rotation.W == b.Rotation.W;

    /// <summary>How much the head's kept on the one targeted (0 to 1, eased): targeting someone, not in a kiss or a mouth's
    /// DPS (those have the head themselves).</summary>
    private unsafe float HeadLookWeight(nint actor, float dt) {
        var chara = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
        // (you: your target as the game's targeting has it - the character's own field isn't kept for you)
        var targeting = Objects.LocalPlayer?.Address == actor || SelfActor()?.Address == actor && !Client.IsGPosing ? selfTargeting
            : (ulong)chara->TargetId is not (0 or 0xE0000000UL);
        var on = targeting && !kissWeight.ContainsKey(actor);
        if(on) foreach(var key in oralRuns.Keys) if(key.From == actor || key.On == actor) { on = false; break; }
        var look = twistLook.TryGetValue(actor, out var was) ? was : 0f;
        look = Math.Clamp(look + (on ? 1f : -1f) * Math.Clamp(dt, 0f, 0.1f) * 4f, 0f, 1f);
        if(twistLook.Count > 64) twistLook.Clear();
        if(look > 0f) twistLook[actor] = look; else twistLook.Remove(actor);
        return SmoothStep(look);
    }

    /// <summary>The body turned, leant, bent or crouched to a reach carries the head with it - off the one the game has it
    /// looking at. Given back by the neck and the head (half each, at most 80°): the head as the game had it, on them.</summary>
    private unsafe void KeepHeadOnTarget(nint actor, Body body, hkaPose* pose, Quaternion was, float weight, HashSet<int> touched) {
        var neck = BoneIndex(body, pose, "j_kubi");
        var head = BoneIndex(body, pose, "j_kao");
        if(neck < 0 || head < 0 || !Read(pose, head, out _, out var now) || !Read(pose, neck, out var neckAt, out _)) return;
        var back = Quaternion.Normalize(was * Quaternion.Inverse(now));
        if(back.W < 0) back = new Quaternion(-back.X, -back.Y, -back.Z, -back.W);   // (the short way round)
        var angle = 2f * MathF.Acos(Math.Clamp(back.W, -1f, 1f));
        if(LoggingOn && renderFrame % 60 == 0 && (Objects.LocalPlayer?.Address == actor || SelfActor()?.Address == actor))
            Log.Warning(FormattableString.Invariant($"[hands] head kept on the target: the reach took it {angle * 180 / MathF.PI:0}° off, given back {Math.Clamp(weight, 0f, 1f) * 100:0}%"));
        if(!float.IsFinite(angle) || angle < 0.003f) return;
        const float most = 80f * MathF.PI / 180f;
        if(angle > most) back = Quaternion.Slerp(Quaternion.Identity, back, most / angle);
        back = Quaternion.Slerp(Quaternion.Identity, back, Math.Clamp(weight, 0f, 1f));
        var want = Quaternion.Normalize(back * now);
        var tree = Subtree(body, pose, neck);
        var bases = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            bases[index] = *bone;
        }
        var share = Quaternion.Slerp(Quaternion.Identity, back, 0.5f);
        if(float.IsFinite(share.W)) RotateSubtree(body, pose, neck, neckAt, share, touched);
        if(Read(pose, head, out var headAt, out var headNow)) {
            var rest = Quaternion.Normalize(want * Quaternion.Inverse(headNow));
            if(float.IsFinite(rest.W)) RotateSubtree(body, pose, head, headAt, rest, touched);
        }
        // (the face's, hair's, ears' skeletons hung on the head: with it)
        MoveHungSkeletons(actor, pose, bases);
        // (the legs' and the turn's record of these bones kept true to what's drawn)
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            if(body.Last.TryGetValue(index, out var last) && last.Valid && SameBone(last.Result, bases[index]))
                body.Last[index] = new Written { Valid = true, Base = last.Base, Result = *bone };
            if(twistWritten.TryGetValue(actor, out var turned) && turned.TryGetValue(index, out var mine) && SameBone(mine.Result, bases[index]))
                turned[index] = (mine.Base, *bone);
        }
    }

    /// <summary>Someone's back turned toward what their hands hold when it's off to one side or behind them - so
    /// grabbing someone and turning round, the body twists to keep them, not just the arm. Done after the legs (a crouch),
    /// before the arms are posed. True: turned some.</summary>
    private unsafe bool HandsTwist(nint actor, Body body, hkaPose* pose, HandHold?[] hands, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, float dt, bool local, bool may) {
        using var timing = Time("hands: twist");
        var on = SelfActor() is { } me && me.Address == actor ? config.GrabTwist : RemoteFor(actor)?.GrabTwist ?? true;
        if(!may || carryPosed.Contains(actor) || carryCarriers.Contains(actor) || kissWeight.ContainsKey(actor)) on = false;
        var chest = BoneIndex(body, pose, "j_sebo_c");
        if(chest < 0 || !Read(pose, chest, out var chestAt, out _)) return false;
        // how far round it wants: from each hand's spot, by how much that hand's on
        float want = 0, weights = 0, most = 0;
        Span<float> share = stackalloc float[2];
        if(on)
            for(var side = 0; side < 2; side++) {
                var hold = hands[side];
                if(hold == null || hold.Leash || hold.Slap || hold.Actor == 0 || hold.Actor == actor || hold.SurfaceWorld == Vector3.Zero) continue;
                if(hold.NewArm == true || (local ? NewArmLive(hold, side) : GoesTold(hold, actor))) continue;   // (the rebuilt arm says itself how you lean for it: ArmTrunkNow)
                if(hold.Zone >= 0 && hold.Zone < ZoneDef.All.Length && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand) continue;   // (hand in hand: no)
                var spot = Vector3.Transform(HoldSpotNow(hold) - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                var way = new Vector2(spot.X - chestAt.X, spot.Z - chestAt.Z);
                if(!float.IsFinite(way.X) || !float.IsFinite(way.Y) || way.LengthSquared() < 0.0025f) continue;
                var yaw = MathF.Atan2(way.X, way.Y);   // (0: straight ahead; + to the left)
                var past = MathF.Max(MathF.Abs(yaw) - TwistFree, 0f);
                var w = SmoothStep(hold.Weight);
                want += MathF.Sign(yaw) * MathF.Min(past * 0.75f, TwistMost) * w;
                weights += share[side] = w;
                most = MathF.Max(most, w);
            }
        if(weights > 0.001f) want /= weights; else want = 0;
        // (eased toward it; on only as much as the hands are - let go, it comes back with the arm, never left behind)
        var had = handsTwist.TryGetValue(actor, out var was) ? was : 0f;
        var eased = had + (want - had) * (1 - MathF.Exp(-Math.Clamp(dt, 0f, 0.1f) * 5f));
        if(handsTwist.Count > 64) handsTwist.Clear();
        handsTwist[actor] = eased;
        var now = eased * most;
        // (a swung slap: turned back with the arm, then round into it - SlapSwing.cs. Not eased: it's timed with the arm)
        var swinging = false;
        for(var side = 0; side < 2; side++) {
            if(hands[side] is not { } hold) continue;
            if(!hold.SlapArc) { hold.BodyTurn = weights > 0.001f ? eased * most * share[side] / weights : 0; continue; }
            var back = side == 0 ? 1 : -1;
            hold.BodyTurn = on ? back * SlapSwing.Body(hold.SlapT, back * hold.SlapTurnFrom, SmoothStep(hold.Weight)) : 0;
            now += hold.BodyTurn;
            swinging |= on;
        }
        now = Math.Clamp(now, -TwistMost, TwistMost);
        var lean = local && Objects.LocalPlayer?.Address == actor ? ArmTrunkNow(hands, actor, on, dt) : ToldLeanNow(hands, actor, on, dt);
        if(MathF.Abs(now) < 0.002f && lean == default && !swinging) { if(most <= 0.001f) { handsTwist.Remove(actor); twistWritten.Remove(actor); } return false; }
        // the spine as it is now: the game's (or the legs', this frame) - or, frozen since our turn last frame, as it was before it
        var root = BoneIndex(body, pose, TwistJoints[0]);
        if(root < 0) return false;
        if(!twistWritten.TryGetValue(actor, out var written)) { if(twistWritten.Count > 64) twistWritten.Clear(); twistWritten[actor] = written = new(); }
        var tree = Subtree(body, pose, root);
        var bases = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            if(written.TryGetValue(index, out var mine) && SameBone(*bone, mine.Result)) *bone = mine.Base;
            bases[index] = *bone;
        }
        twistTouched.Clear();
        var up = Vector3.UnitY;
        for(var j = 0; j < TwistJoints.Length; j++) {
            var joint = BoneIndex(body, pose, TwistJoints[j]);
            if(joint < 0 || !Read(pose, joint, out var pivot, out _)) continue;
            var turn = lean.Turn(j) * Quaternion.CreateFromAxisAngle(up, now * TwistShare[j]);
            if(float.IsFinite(turn.W)) RotateSubtree(body, pose, joint, pivot, turn, twistTouched);
        }
        // (the face's, hair's, ears' skeletons hung on the head moved with it - else the head stayed facing ahead)
        MoveHungSkeletons(actor, pose, bases);
        // noted: our turn (to undo if the pose freezes), and the legs' record of these bones kept true to what's drawn
        written.Clear();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            written[index] = (bases[index], *bone);
            if(body.Last.TryGetValue(index, out var last) && last.Valid && SameBone(last.Result, bases[index]))
                body.Last[index] = new Written { Valid = true, Base = last.Base, Result = *bone };
        }
        if(local && LoggingOn && MathF.Abs(want - now) > 0.2f && renderFrame % 30 == 0)
            Log.Warning(FormattableString.Invariant($"[hands] turning toward the grab: wants {want * 180 / MathF.PI:0}°, at {now * 180 / MathF.PI:0}°"));
        return true;
    }

    // ---- fingering out of the arm's reach (standing: her pussy's below where the arm gets to without going through her
    // thigh): the body bent forward at the lower back, as far as it takes (each one's own: kept, eased)
    private readonly Dictionary<nint, (float Kept, float Eased)> fingerBend = new();   // (radians, forward: wanted - changed only past BendKeep - and as eased)
    private readonly Dictionary<nint, Dictionary<int, (hkQsTransformf Base, hkQsTransformf Result)>> bendWritten = new();
    private readonly Dictionary<nint, int> bendFrame = new();   // (the frame each one's bend last ran in)
    private static readonly float[] BendShare = { 0.4f, 0.35f, 0.25f };   // (j_sebo_a, b, c - TwistJoints)
    private const float BendMost = 45f * MathF.PI / 180f;
    private const float BendBehind = 20f * MathF.PI / 180f;  // (fingering your own butthole: leant forward this far)
    private const float FingerBehindTilt = 25f * MathF.PI / 180f;   // (...the hand turned this far toward its own arm: the wrist less bent)
    private const float BendSpeed = 60f * MathF.PI / 180f;   // (a second, at most)
    private const float BendKeep = 3f * MathF.PI / 180f;     // (a new want only once it's this far from the one kept: no hunting)
    private const float BendNeckBack = 0.3f;                 // (the neck gives that much of it back: she looks at what she's doing, not the floor)
    private const float BendReachShare = 0.85f;              // (bent till the shoulder's this much of the arm's length from the knuckles' deepest spot)
    private const float BendLetUpShare = 0.80f;              // (...and let up only once it's this near, unbent)
    private readonly HashSet<int> bendTouched = new();

    /// <summary>A point (on the upper body) where the bend takes it: turned round each spine joint in turn, its share of
    /// <paramref name="angle"/> - the joints after it carried by each turn.</summary>
    private static Vector3 BendPoint(Vector3[] joints, Vector3 axis, Vector3 point, float angle) {
        Span<Vector3> at = stackalloc Vector3[3];
        for(var j = 0; j < 3; j++) at[j] = joints[j];
        for(var j = 0; j < 3; j++) {
            var turn = Quaternion.CreateFromAxisAngle(axis, angle * BendShare[j]);
            point = at[j] + Vector3.Transform(point - at[j], turn);
            for(var k = j + 1; k < 3; k++) at[k] = at[j] + Vector3.Transform(at[k] - at[j], turn);
        }
        return point;
    }

    /// <summary>Someone fingering out of their arm's reach: bent forward at the lower back - round their hips' left - just
    /// so far that the shoulder's within 0.85 of the arm of where the knuckles go at the deepest (never the stroke's spot
    /// now: the body doesn't go in and out with it), 45 degrees at most, both hands: the more. Kept till it's clearly
    /// different, let up only once well in reach; eased, and on only as much as the fingering hand is. After the legs and
    /// the turn, before the arms are posed; the bones moved go in <paramref name="touched"/>. True: bent some.</summary>
    private unsafe bool FingerReachBend(nint actor, Body body, hkaPose* pose, HandHold?[] hands, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, float dt, bool local, HashSet<int> touched) {
        using var timing = Time("hands: reach bend");
        var on = !Seated(actor) && !carryPosed.Contains(actor) && !carryCarriers.Contains(actor) && !kissWeight.ContainsKey(actor);
        // (their mouth on someone: the body's where the mouth needs it - a bend would take the head off it)
        foreach(var o in oralNow) if(o.On == actor) { on = false; break; }
        var spine = new int[3];
        for(var j = 0; j < 3; j++) { spine[j] = BoneIndex(body, pose, TwistJoints[j]); if(spine[j] < 0) on = false; }
        float most = 0;
        foreach(var hold in hands) if(hold is { Finger: true }) most = MathF.Max(most, SmoothStep(hold.Weight));
        var had = fingerBend.TryGetValue(actor, out var state);
        bendWritten.TryGetValue(actor, out var written);
        if(!had && written == null && most <= 0.001f) return false;   // (nothing fingering, nothing bent: the usual)
        // (once a frame: posed again this frame - the held ones' arms, after - its put-back below would undo the bend, and
        // leave the fingering arm where the bend took it)
        if(bendFrame.TryGetValue(actor, out var ranIn) && ranIn == renderFrame) return false;
        if(bendFrame.Count > 64) bendFrame.Clear();
        bendFrame[actor] = renderFrame;
        // a frozen pose still bent from last frame: put back first - everything below goes by the body unbent
        int[]? tree = spine[0] >= 0 ? Subtree(body, pose, spine[0]) : null;
        Dictionary<int, hkQsTransformf>? putBack = null;
        if(written != null && tree != null)
            foreach(var index in tree) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null || !written.TryGetValue(index, out var mine) || !SameBone(*bone, mine.Result)) continue;
                (putBack ??= new())[index] = *bone;
                *bone = mine.Base;
            }
        // (the face's, hair's skeletons hung on the head: back with it)
        if(putBack != null) MoveHungSkeletons(actor, pose, putBack);
        var spineAt = new Vector3[3];
        for(var j = 0; j < 3 && on; j++) if(!Read(pose, spine[j], out spineAt[j], out _)) on = false;
        var left = Vector3.UnitX;   // (model: left x up = front - turned round it, up goes to the front)
        if(Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var hipLeft, out _) && Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var hipRight, out _))
            left = SafeNormal(hipLeft - hipRight, Vector3.UnitX);
        // how far it wants: each fingering hand still reaching, to where its knuckles go at the deepest
        float solved = 0;
        bool reaching = false, wellIn = true, ownBehind = false, ownFront = false;
        for(var side = 0; side < 2 && on; side++) {
            var hold = hands[side];
            // (out of reach for now still counts: unbending then would only keep it out of reach)
            if(hold == null || !hold.Finger || hold.Releasing || hold.FingerReachFrame < renderFrame - 2 || hold.FingerReachWorld == Vector3.Zero) continue;
            // (their own butthole: behind them - bending forward only takes the shoulder off it; leant a little instead, below)
            if(hold.Actor == actor && hold.FingerWhich == 1) { reaching = true; ownBehind = true; continue; }
            if(hold.Actor == actor) ownFront = true;
            var s = SideName[side];
            if(!Read(pose, BoneIndex(body, pose, $"j_ude_a_{s}"), out var shoulder, out _) || !Read(pose, BoneIndex(body, pose, $"j_ude_b_{s}"), out var elbow, out _) ||
               !Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wrist, out _) || !Read(pose, BoneIndex(body, pose, $"j_naka_a_{s}"), out var knuckle, out _)) continue;
            var target = Vector3.Transform(hold.FingerReachWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            if(!float.IsFinite(target.X) || !float.IsFinite(target.Y) || !float.IsFinite(target.Z)) continue;
            reaching = true;
            var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist) + Vector3.Distance(wrist, knuckle);
            var reach = arm * BendReachShare;
            var unbent = Vector3.Distance(shoulder, target);
            if(unbent > arm * BendLetUpShare) wellIn = false;
            if(unbent <= reach) continue;   // (in reach: no bend for it)
            var angle = BendMost;
            if(Vector3.Distance(BendPoint(spineAt, left, shoulder, BendMost), target) <= reach) {
                float lo = 0f, hi = BendMost;
                for(var step = 0; step < 10; step++) {
                    var mid = (lo + hi) * 0.5f;
                    if(Vector3.Distance(BendPoint(spineAt, left, shoulder, mid), target) > reach) lo = mid; else hi = mid;
                }
                angle = hi;
            }
            solved = MathF.Max(solved, angle);
        }
        // (only their own butthole: leant forward some - the hand's behind them)
        // (not in a DPS with someone: the body's where that needs it)
        if(ownBehind && !ownFront) {
            var withSomeone = false;
            foreach(var d in dpsNow) if((d.From == actor || d.On == actor) && d.From != d.On) { withSomeone = true; break; }
            if(!withSomeone) solved = MathF.Max(solved, BendBehind);
        }
        // (kept: a new one only once it's clearly different - and none, only once well in reach unbent; nothing reaching: none)
        var kept = had ? state.Kept : 0f;
        if(!on || !reaching) kept = 0f;
        else if(solved > 0f) { if(MathF.Abs(solved - kept) > BendKeep) kept = solved; }
        else if(wellIn) kept = 0f;
        // (eased toward it, as much as the hand is on - and back: letting go, it comes up after the arm. Off (a kiss, sat
        // down, carried) or the hold gone - swapped for a new one, on from nothing: eased up too, never in one frame)
        var easeStep = Math.Clamp(dt, 0f, 0.1f);
        var eased = had ? state.Eased : 0f;
        var goal = on ? kept * most : 0f;
        eased += Math.Clamp((goal - eased) * (1 - MathF.Exp(-easeStep * 4f)), -BendSpeed * easeStep, BendSpeed * easeStep);
        var now = eased;
        if(most <= 0.001f && eased < 0.002f) fingerBend.Remove(actor);
        else { if(!had && fingerBend.Count > 64) fingerBend.Clear(); fingerBend[actor] = (kept, eased); }
        if(now < 0.002f || tree == null) { bendWritten.Remove(actor); return false; }
        // the spine as it is now - the game's (or the crouch's, this frame), put back above if frozen since last frame's bend
        if(written == null) { if(bendWritten.Count > 64) bendWritten.Clear(); bendWritten[actor] = written = new(); }
        var bases = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            bases[index] = *bone;
        }
        bendTouched.Clear();
        for(var j = 0; j < 3; j++) {
            if(!Read(pose, spine[j], out var pivot, out _)) continue;
            var turn = Quaternion.CreateFromAxisAngle(left, now * BendShare[j]);
            if(float.IsFinite(turn.W)) RotateSubtree(body, pose, spine[j], pivot, turn, bendTouched);
        }
        // (the neck gives some back: the head kept up a little - looking at her, not the floor)
        var neck = BoneIndex(body, pose, "j_kubi");
        if(neck >= 0 && Read(pose, neck, out var neckAt, out _)) {
            var back = Quaternion.CreateFromAxisAngle(left, -now * BendNeckBack);
            if(float.IsFinite(back.W)) RotateSubtree(body, pose, neck, neckAt, back, bendTouched);
        }
        // (the face's, hair's, ears' skeletons hung on the head moved with it)
        MoveHungSkeletons(actor, pose, bases);
        // noted: our bend (to undo if the pose freezes), the legs' record of these bones kept true to what's drawn - and
        // posed by the hands this frame (what comes later in it carries on from the bend)
        written.Clear();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            written[index] = (bases[index], *bone);
            if(body.Last.TryGetValue(index, out var last) && last.Valid && SameBone(last.Result, bases[index]))
                body.Last[index] = new Written { Valid = true, Base = last.Base, Result = *bone };
        }
        touched.UnionWith(bendTouched);
        if(local && LoggingOn && renderFrame % 30 == 0)
            Log.Information(FormattableString.Invariant($"[hands] bent to reach the fingering: solved {solved * 180 / MathF.PI:0.0}°, kept {kept * 180 / MathF.PI:0.0}°, at {now * 180 / MathF.PI:0.0}°"));
        return true;
    }

    /// <summary>Turns a bone and everything hanging off it round <paramref name="pivot"/> (model space).</summary>
    private static unsafe void RotateSubtree(Body body, hkaPose* pose, int root, Vector3 pivot, Quaternion turn, HashSet<int> touched) {
        if(turn == Quaternion.Identity) return;
        foreach(var index in Subtree(body, pose, root)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            touched.Add(index);
            var was = *bone;
            var at = pivot + Vector3.Transform(ToVector(bone->Translation) - pivot, turn);
            bone->Translation.X = at.X; bone->Translation.Y = at.Y; bone->Translation.Z = at.Z;
            var rotation = Quaternion.Normalize(turn * new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
            bone->Rotation.X = rotation.X; bone->Rotation.Y = rotation.Y; bone->Rotation.Z = rotation.Z; bone->Rotation.W = rotation.W;
            // (a lock of hair on the body's j_kami bones, bent before this turned it: noted as it is now - not taken for
            // new animation next frame, and bent again on top, if the pose stays frozen)
            if(looseWritten.Count > 0 && looseWritten.TryGetValue(((nint)pose, index), out var loose) && loose.Valid && Same(was, loose.Result))
                looseWritten[((nint)pose, index)] = loose with { Result = *bone };
        }
    }

    /// <summary>Rolls the upper arm round its own length so the inside of the elbow (its front, from the skeleton's
    /// rest pose: the side facing forward there) faces the way the forearm goes.</summary>
    private unsafe void AlignElbow(Body body, hkaPose* pose, int upper, int fore, Vector3 shoulder, Vector3 elbow, Vector3 reached, HashSet<int> touched) {
        var axis = elbow - shoulder;
        if(axis.LengthSquared() < 1e-8f) return;
        axis = Vector3.Normalize(axis);
        var bendTo = reached - elbow;
        bendTo -= axis * Vector3.Dot(bendTo, axis);
        if(bendTo.LengthSquared() < 1e-6f) return;   // (straight: no bend to line up with)
        var front = ElbowFront(pose, upper, fore);
        if(!Read(pose, upper, out _, out var turnNow)) return;
        var frontNow = Vector3.Transform(front, turnNow) * (config.ElbowFlip ? -1 : 1);
        frontNow -= axis * Vector3.Dot(frontNow, axis);
        if(frontNow.LengthSquared() < 1e-8f) return;
        Vector3 a = Vector3.Normalize(frontNow), b = Vector3.Normalize(bendTo);
        var roll = MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), axis), Vector3.Dot(a, b));
        RotateSubtree(body, pose, upper, shoulder, Quaternion.CreateFromAxisAngle(axis, roll), touched);
    }

    private readonly Dictionary<(nint Skeleton, int Bone), Vector3> elbowFront = new();

    /// <summary>The elbow's inside in the upper arm's own space (rest pose: forward, across the arm).</summary>
    private unsafe Vector3 ElbowFront(hkaPose* pose, int upper, int fore) {
        var key = ((nint)pose->Skeleton, upper);
        if(elbowFront.TryGetValue(key, out var front)) return front;
        var restUpper = RestTransform(pose, upper);
        var restFore = RestTransform(pose, fore);
        var restAxis = SafeNormal(restFore.At - restUpper.At, -Vector3.UnitY);
        var forward = Vector3.UnitZ - restAxis * Vector3.Dot(Vector3.UnitZ, restAxis);
        front = Vector3.Transform(SafeNormal(forward, Vector3.UnitZ), Quaternion.Inverse(restUpper.Turn));
        return elbowFront[key] = front;
    }

    // ---- natural arms (the penis grip, NaturalArm.cs): the elbow a hinge, swung so the wrist stays in its range
    private readonly Dictionary<(nint Skeleton, int Upper), ArmRest?> naturalArmRests = new();
    private readonly DateTime[] naturalArmLogged = new DateTime[2];

    /// <summary>An arm's rest for natural arms, from the skeleton (kept); null if its bones don't hang as an arm's do.</summary>
    private unsafe ArmRest? NaturalArmRest(Body body, hkaPose* pose, int side, int upper, int fore, int hand) {
        var key = ((nint)pose->Skeleton, upper);
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        static Quaternion Turn(in hkQsTransformf t) => Quaternion.Normalize(new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W));
        var armBones = upper >= 0 && fore >= 0 && hand >= 0 && Math.Max(upper, Math.Max(fore, hand)) < Math.Min(reference.Length, parents.Length) &&
            parents[fore] == upper && parents[hand] == fore;
        // (kept per skeleton's address - checked still to be that skeleton's: another can come at the same address)
        if(naturalArmRests.TryGetValue(key, out var cached) && (cached == null ? !armBones :
            cached.ForeBone == fore && cached.HandBone == hand && armBones &&
            MathF.Abs(Quaternion.Dot(cached.Fore, Turn(reference[fore]))) > 1 - 1e-6f && Vector3.DistanceSquared(cached.ForeOffset, ToVector(reference[hand].Translation)) < 1e-10f &&
            (cached.WristHelperBone < 0 || (cached.WristHelperBone < parents.Length && parents[cached.WristHelperBone] == fore)) &&
            (cached.ElbowHelperBone < 0 || (cached.ElbowHelperBone < parents.Length && parents[cached.ElbowHelperBone] == fore)))) return cached;
        ArmRest? rest = null;
        var s = SideName[side];
        var entry = Array.FindIndex(JointLimitTable, e => e.Bone == $"j_ude_a_{s}");
        if(entry >= 0 && armBones) {
            // (the shoulder's range as the let-go check has it - JointOver - so the two agree)
            var (_, twistMin, twistMax, bendMin, bendMax) = JointLimitTable[entry];
            const float room = JointLimitRoom;
            var foreRest = Turn(reference[fore]);
            var foreOffset = ToVector(reference[hand].Translation);
            var hinge = NaturalArm.Hinge(ToVector(reference[fore].Translation), foreRest, foreOffset);
            rest = new ArmRest {
                UpperBone = upper, ForeBone = fore, HandBone = hand,
                Upper = Turn(reference[upper]), Fore = foreRest, Hand = Turn(reference[hand]),
                ForeOffset = foreOffset, UpperHinge = hinge, ForeHinge = Vector3.Transform(hinge, Quaternion.Inverse(foreRest)),
                UpperLimit = new(new(twistMin - room, twistMax + room), new(bendMin.X - room, bendMax.X + room), new(bendMin.Y - room, bendMax.Y + room)),
                Wrist = NaturalArm.Wrist(side), ForeTwist = NaturalArm.ForeTwist(side),
            };
            // (the helpers, where they hang from the forearm)
            var wristHelper = BoneIndex(body, pose, $"n_hte_{s}");
            if(wristHelper >= 0 && wristHelper < reference.Length && parents[wristHelper] == fore) { rest.WristHelperBone = wristHelper; rest.WristHelper = Turn(reference[wristHelper]); }
            var elbowHelper = BoneIndex(body, pose, $"n_hhiji_{s}");
            if(elbowHelper >= 0 && elbowHelper < reference.Length && parents[elbowHelper] == fore) { rest.ElbowHelperBone = elbowHelper; rest.ElbowHelper = Turn(reference[elbowHelper]); }
        }
        naturalArmRests[key] = rest;
        return rest;
    }

    /// <summary>The arm as it is now, for <see cref="NaturalArm"/>: the shoulder, the upper arm's parent's turn, and the
    /// elbow / wrist offsets in the upper arm's / forearm's own frames.</summary>
    private static unsafe bool NaturalArmNow(hkaPose* pose, ArmRest rest, out Vector3 shoulder, out Quaternion parent, out Quaternion upperNow,
        out Vector3 upperOffset, out Vector3 foreOffset) {
        upperOffset = foreOffset = default;
        parent = Quaternion.Identity;
        if(!Read(pose, rest.UpperBone, out shoulder, out upperNow) || !Read(pose, rest.ForeBone, out var elbow, out var foreNow) ||
           !Read(pose, rest.HandBone, out var wrist, out _) || !Read(pose, pose->Skeleton->ParentIndices[rest.UpperBone], out _, out parent)) return false;
        upperOffset = Vector3.Transform(elbow - shoulder, Quaternion.Inverse(upperNow));
        foreOffset = Vector3.Transform(wrist - elbow, Quaternion.Inverse(foreNow));
        return true;
    }

    /// <summary>Natural arms, once a frame: the elbow's swing round the shoulder-to-wrist line that lets the wrist turn the
    /// hand to <paramref name="handGoal"/> inside its range: all round on a hold's first frame (<see cref="NaturalArm.Search"/>),
    /// after it near last frame's, or crossing over (<see cref="NaturalArm.Follow"/>).</summary>
    private unsafe void PickArmSwing(hkaPose* pose, int side, ArmRest rest, Vector3 dir, float d, float upperLength, float foreLength, Vector3 pole,
        Quaternion handGoal, HandHold hold, float dt, bool you) {
        using var timing = Time("hands: arm swing");
        if(!NaturalArmNow(pose, rest, out var shoulder, out var parent, out _, out var upperOffset, out var foreOffset)) return;
        // (the first frame: all the way round; after it, only as far from last frame's as the elbow moves in a frame - the
        // elbow speed setting: 40 degrees a second for each, 240 at the default)
        // (stuck on a side the wrist can't do while the other side can: crossed over to it - NaturalArm.Follow)
        float? twistNear = hold.HasNaturalTwist ? hold.NaturalTwist : null;
        ArmPose arm;
        float picked;
        if(!hold.HasArmSwing)
            picked = NaturalArm.Search(rest, side, parent, shoulder, dir, d, upperLength, foreLength, pole, handGoal, twistNear, 0, null, upperOffset, foreOffset, out arm);
        else picked = NaturalArm.Follow(rest, side, parent, shoulder, dir, d, upperLength, foreLength, pole, handGoal, twistNear, hold.ArmSwing,
            MathF.Max(2, 40 * config.ElbowEase * Math.Clamp(dt, 0, 0.1f)), ref hold.ArmGoal, ref hold.ArmWay, upperOffset, foreOffset, out arm);
        hold.ArmSwing = picked;
        hold.HasArmSwing = true;
        hold.ArmBad = arm.Bad;
        if(LoggingOn && (arm.WristExcess > 5 || arm.UpperExcess > 0) && (DateTime.UtcNow - naturalArmLogged[side]).TotalSeconds > 1) {
            naturalArmLogged[side] = DateTime.UtcNow;
            Log.Warning(FormattableString.Invariant($"[arm] {(you ? "you" : "them")}, {(side == 0 ? "left" : "right")}: wrist {arm.WristExcess:0}° past its range, upper arm {arm.UpperExcess:0}°, elbow swung {picked:0}°{(hold.ArmGoal != null ? " (crossing over)" : "")}"));
        }
    }

    /// <summary>Natural arms: how far outside its ranges the arm would be with the hand turned to <paramref name="handGoal"/>,
    /// its elbow swung wherever suits that best (all the way round) - degrees, as the swing search weighs it; NaN: not known.</summary>
    private static unsafe float ArmBadFor(hkaPose* pose, int side, ArmRest rest, Vector3 dir, float d, float upperLength, float foreLength, Vector3 pole, Quaternion handGoal) {
        if(!NaturalArmNow(pose, rest, out var shoulder, out var parent, out _, out var upperOffset, out var foreOffset)) return float.NaN;
        NaturalArm.Search(rest, side, parent, shoulder, dir, d, upperLength, foreLength, pole, handGoal, null, 0, null, upperOffset, foreOffset, out var arm);
        return arm.Bad;
    }

    /// <summary>Natural arms: the arm posed by <see cref="NaturalArm.Pose"/> - the upper arm and the forearm on the elbow's
    /// hinge, the forearm rolled by what the wrist can't twist, the hand turned inside the wrist's range - and the wrist's and
    /// elbow's helper bones turned as the game's animations turn them. <paramref name="keepTwist"/>: the hand's twist, the
    /// forearm's roll and the hand's angles noted for the next frame.</summary>
    private unsafe bool PoseNaturalArm(Body body, hkaPose* pose, int side, ArmRest rest, Vector3 dir, float d, float upperLength, float foreLength,
        Vector3 pole, Quaternion handGoal, HandHold hold, bool keepTwist, float dt, HashSet<int> touched) {
        using var timing = Time("hands: natural arm");
        if(!NaturalArmNow(pose, rest, out var shoulder, out var parent, out var upperNow, out var upperOffset, out var foreOffset)) return false;
        var arm = NaturalArm.Pose(rest, side, parent, shoulder, dir, d, upperLength, foreLength, pole, handGoal, hold.HasNaturalTwist ? hold.NaturalTwist : null,
            upperOffset, foreOffset, hold.NaturalRoll, hold.NaturalAngles, 720 * Math.Clamp(dt, 0, 0.1f));
        if(keepTwist) {
            hold.NaturalTwist = arm.Twist; hold.HasNaturalTwist = true;
            hold.NaturalRoll = arm.ForeRoll; hold.NaturalAngles = arm.HandAngles;
            // "The top" / "Underneath": turned toward it only as far as the wrist bends easily - narrowed while it's bent
            // further, widened again while it's well inside
            if(hold.GripFrom is 1 or 2) {
                var step = Math.Clamp(dt, 0, 0.1f);
                float bend = MathF.Abs(arm.HandAngles.Y), sideways = MathF.Abs(arm.HandAngles.Z);
                // (slowly: a stroke bends it more at one end than the other - followed quickly, the hand slid round the
                // shaft and back with every stroke)
                if(arm.WristExcess > 1 || bend > WristEasyBend || sideways > WristEasySide) hold.GripTopRoom = MathF.Max(0, hold.GripTopRoom - 20 * step);
                else if(bend < WristEasyBend - 6 && sideways < WristEasySide - 6) hold.GripTopRoom = MathF.Min(180, hold.GripTopRoom + 10 * step);
            }
        }
        RotateSubtree(body, pose, rest.UpperBone, shoulder, Quaternion.Normalize(arm.Upper * Quaternion.Inverse(upperNow)), touched);
        if(!Read(pose, rest.ForeBone, out var elbowNow, out var foreNow)) return false;
        RotateSubtree(body, pose, rest.ForeBone, elbowNow, Quaternion.Normalize(arm.Fore * Quaternion.Inverse(foreNow)), touched);
        // the hand and fingers: the skeleton's rest (none of the animation's), then turned as far as the wrist goes
        ResetToReference(body, pose, rest.HandBone, touched);
        if(Read(pose, rest.HandBone, out var wristNow, out var handNow))
            RotateSubtree(body, pose, rest.HandBone, wristNow, Quaternion.Normalize(arm.Hand * Quaternion.Inverse(handNow)), touched);
        // the wrist's helper half the hand's twist about the forearm, the elbow's halfway between the upper arm and the forearm
        var foreInverse = Quaternion.Inverse(arm.Fore);
        if(rest.WristHelperBone >= 0 && Read(pose, rest.WristHelperBone, out var wristHelperAt, out var wristHelperNow)) {
            var want = arm.Fore * NaturalArm.WristHelper(rest, foreInverse * arm.Hand);
            RotateSubtree(body, pose, rest.WristHelperBone, wristHelperAt, Quaternion.Normalize(want * Quaternion.Inverse(wristHelperNow)), touched);
        }
        if(rest.ElbowHelperBone >= 0 && Read(pose, rest.ElbowHelperBone, out var elbowHelperAt, out var elbowHelperNow)) {
            var want = arm.Fore * NaturalArm.ElbowHelper(rest, Quaternion.Inverse(arm.Upper) * arm.Fore);
            RotateSubtree(body, pose, rest.ElbowHelperBone, elbowHelperAt, Quaternion.Normalize(want * Quaternion.Inverse(elbowHelperNow)), touched);
        }
        return true;
    }

    private static unsafe bool Read(hkaPose* pose, int index, out Vector3 at, out Quaternion rotation) {
        at = default; rotation = Quaternion.Identity;
        if(index < 0 || pose == null) return false;
        // only read, when the skeleton's in sync (the "access" call is for changing a bone: it marks it changed - from
        // the UI, on someone else's hands while picking, that disturbed what Customize+ and the bone update saw next)
        if(pose->ModelInSync != 0 && PeekModel(pose, index, out var peeked)) {
            at = ToVector(peeked.Translation);
            rotation = new Quaternion(peeked.Rotation.X, peeked.Rotation.Y, peeked.Rotation.Z, peeked.Rotation.W);
            return float.IsFinite(rotation.W);
        }
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        at = ToVector(bone->Translation);
        rotation = new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W);
        return true;
    }

    /// <summary>
    /// The fingers must lie across the palm: where the way they're meant to point is nearly the way the palm faces (the very
    /// top of a breast - the palm facing down onto it, the example's fingers pointing down too) which way is "forward" is a
    /// coin toss and the hand flips over. There they go the way your arm reaches (from <paramref name="shoulder"/> to the
    /// palm's spot) instead - eased between the two, so nothing jumps.
    /// </summary>
    private static Vector3 FingersAcrossPalm(Vector3 fingerWay, Vector3 palmFace, Vector3 palmTarget, Vector3 shoulder) {
        var flat = fingerWay - palmFace * Vector3.Dot(fingerWay, palmFace);
        var sure = Math.Clamp(flat.Length() / 0.5f, 0, 1);   // (more than 30 degrees off the palm's facing: as meant)
        if(sure >= 1) return fingerWay;
        var armWay = palmTarget - shoulder;
        armWay -= palmFace * Vector3.Dot(armWay, palmFace);
        if(armWay.LengthSquared() <= 1e-8f) return fingerWay;
        armWay = Vector3.Normalize(armWay);
        var meant = flat.LengthSquared() > 1e-8f ? Vector3.Normalize(flat) : armWay;
        // turned from the arm's way toward the meant one, round the palm's facing - as far as it's sure of it
        var palmAxis = Vector3.Normalize(palmFace);
        var apart = MathF.Atan2(Vector3.Dot(Vector3.Cross(armWay, meant), palmAxis), Vector3.Dot(armWay, meant));
        return SafeNormal(Vector3.Transform(armWay, Quaternion.CreateFromAxisAngle(palmAxis, apart * sure)), fingerWay);
    }

    /// <summary>The shortest turn taking direction <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static Quaternion FromTo(Vector3 from, Vector3 to) {
        if(from.LengthSquared() < 1e-10f || to.LengthSquared() < 1e-10f) return Quaternion.Identity;
        from = Vector3.Normalize(from); to = Vector3.Normalize(to);
        var dot = Vector3.Dot(from, to);
        if(dot > 0.99999f) return Quaternion.Identity;
        if(dot < -0.99999f) {
            var axis = Vector3.Cross(from, Vector3.UnitX);
            if(axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(from, Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var cross = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(cross, 1 + dot));
    }

    /// <summary>The palm's facing (model space), from the knuckles: out of the palm, the way the fingers curl.</summary>
    private unsafe bool PalmNormal(Body body, hkaPose* pose, int side, out Vector3 normal, out Vector3 fingers, out Vector3 palmCentre) {
        normal = fingers = palmCentre = default;
        var s = SideName[side];
        if(!Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wrist, out _) ||
            !Read(pose, BoneIndex(body, pose, $"j_naka_a_{s}"), out var middle, out _) ||
            !Read(pose, BoneIndex(body, pose, $"j_hito_a_{s}"), out var index, out _) ||
            !Read(pose, BoneIndex(body, pose, $"j_ko_a_{s}"), out var little, out _)) return false;
        fingers = middle - wrist;
        var n = Vector3.Cross(fingers, index - little);
        if(n.LengthSquared() < 1e-10f) return false;
        normal = Vector3.Normalize(n) * (side == 0 ? 1 : -1) * (config.FlipPalm ? -1 : 1);
        palmCentre = Vector3.Lerp(wrist, middle, 0.6f);
        return true;
    }

    /// <summary>Puts a bone and everything under it back in the skeleton's own rest pose, hanging off its parent as it
    /// is now - so the hand and fingers ignore whatever the animation does with them.</summary>

    /// <summary>Your Customize+ size on a hand (its own change, as measured), as one number; 1 if none.</summary>
    private unsafe float HandGrowNow(nint actor, Body body, hkaPose* pose, int side) {
        var local = BodyFor(actor).LocalDelta;
        var index = BoneIndex(body, pose, $"j_te_{SideName[side]}");
        if(local == null || index < 0 || index >= local.Length) return 1;
        var m = local[index];
        var size = new Vector3(new Vector3(m.M11, m.M12, m.M13).Length(), new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length());
        var grow = (size.X + size.Y + size.Z) / 3;
        return float.IsFinite(grow) ? Math.Clamp(grow, 0.5f, 2f) : 1;
    }

    /// <summary>A bone's turn at the skeleton's rest (model space): its parents' rest turns and its own, all the way up.</summary>
    private static unsafe bool ReferenceModelTurn(hkaPose* pose, int index, out Quaternion turn) {
        turn = Quaternion.Identity;
        if(pose == null || pose->Skeleton == null || index < 0) return false;
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        if(index >= reference.Length) return false;
        for(var i = index; i >= 0 && i < reference.Length; i = parents[i]) {
            var local = reference[i].Rotation;
            turn = Quaternion.Normalize(new Quaternion(local.X, local.Y, local.Z, local.W) * turn);
        }
        return float.IsFinite(turn.W);
    }

    private static unsafe void ResetToReference(Body body, hkaPose* pose, int root, HashSet<int> touched, float rootGrow = 1) {
        // only the TURNS go back to the skeleton's rest: each bone's place against its parent (its length) and its size
        // stay as they are (the animation's, the body's, Customize+'s) - set from the rest too, the fingers came out
        // shorter and the palm bigger than drawn
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        var tree = Subtree(body, pose, root);
        // (each bone against its parent as they are now - read all before any is moved)
        var kept = new Dictionary<int, (Vector3 At, Vector3 Scale)>(tree.Length);
        foreach(var index in tree) {
            int parentIndex = parents[index];
            if(parentIndex < 0 || index >= reference.Length) continue;
            var parent = BoneAt(pose, parentIndex, hkaPose.PropagateOrNot.DontPropagate);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(parent == null || bone == null) continue;
            var parentTurn = new Quaternion(parent->Rotation.X, parent->Rotation.Y, parent->Rotation.Z, parent->Rotation.W);
            var parentScale = Vector3.Max(ToVector(parent->Scale), new Vector3(1e-4f));
            var at = Vector3.Transform(ToVector(bone->Translation) - ToVector(parent->Translation), Quaternion.Inverse(parentTurn)) / parentScale;
            kept[index] = (at, ToVector(bone->Scale) / parentScale);
        }
        foreach(var index in tree) {
            if(!kept.TryGetValue(index, out var own)) continue;
            var parent = BoneAt(pose, parents[index], hkaPose.PropagateOrNot.DontPropagate);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(parent == null || bone == null) continue;
            var local = reference[index];
            var parentTurn = new Quaternion(parent->Rotation.X, parent->Rotation.Y, parent->Rotation.Z, parent->Rotation.W);
            var parentScale = ToVector(parent->Scale);
            var at = ToVector(parent->Translation) + Vector3.Transform(own.At * parentScale, parentTurn);
            var turn = Quaternion.Normalize(parentTurn * new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W));
            var scale = parentScale * own.Scale * (index == root ? rootGrow : 1);
            if(!float.IsFinite(at.X) || !float.IsFinite(scale.X)) continue;
            bone->Translation.X = at.X; bone->Translation.Y = at.Y; bone->Translation.Z = at.Z;
            bone->Rotation.X = turn.X; bone->Rotation.Y = turn.Y; bone->Rotation.Z = turn.Z; bone->Rotation.W = turn.W;
            bone->Scale.X = scale.X; bone->Scale.Y = scale.Y; bone->Scale.Z = scale.Z;
            touched.Add(index);
        }
    }

    private bool handsCheapNow;                 // (the hands being posed right now: a pair's, some way off - without the fine work)
    private Vector2 viewAt, viewSize;           // (the screen, as the UI last had it)
    private const float HandsFullWithin = 8f;  // metres from the camera: nearer, hands are posed in full
    private const float HandsOffBeyond = 25f;   // ...and further than this, not at all

    /// <summary>How much of someone's hands is posed this frame: 0 in full, 1 without the fine work, 2 not at all - by
    /// how far from the camera they and what they hold are, and whether any of it is on the screen. Yours, and anything
    /// on you: always in full.</summary>
    private unsafe int HandsDetail(nint actor, HandHold?[] set) {
        if(!CameraPosition(out var camera) || viewSize.X < 1 || viewSize.Y < 1) return 0;
        var me = SelfActor()?.Address ?? 0;
        var nearest = float.MaxValue;
        var seen = false;
        for(var i = -1; i < 2; i++) {
            var who = i < 0 ? actor : set[i]?.Actor ?? 0;
            if(who == 0 || (i >= 0 && who == actor)) continue;
            if(who == me && me != 0) return 0;
            if(!Root(who, out var at, out _, out var scale)) continue;
            var size = MathF.Max(scale.Y, 0.3f);
            var middle = at + Vector3.UnitY * (0.9f * size);
            var away = Vector3.Distance(camera, middle);
            nearest = MathF.Min(nearest, away);
            if(seen) continue;
            // (on the screen: a round shape their whole body's in, anywhere on it - right by the camera: yes)
            var around = 1.8f * size;
            if(away < around + 1f) { seen = true; continue; }
            if(!GameGui.WorldToScreen(middle, out var screen, out _)) continue;   // (behind the camera)
            var sideways = SafeNormal(Vector3.Cross(SafeNormal(middle - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
            if(!GameGui.WorldToScreen(middle + sideways * around, out var edge, out _) || !float.IsFinite(screen.X + screen.Y + edge.X + edge.Y)) { seen = true; continue; }
            var wide = Vector2.Distance(screen, edge);
            seen = screen.X > viewAt.X - wide && screen.X < viewAt.X + viewSize.X + wide && screen.Y > viewAt.Y - wide && screen.Y < viewAt.Y + viewSize.Y + wide;
        }
        if(nearest == float.MaxValue) return 0;   // (nothing to go by: as ever)
        if(!seen || nearest > HandsOffBeyond) return 2;
        return nearest > HandsFullWithin ? 1 : 0;
    }

    // holding hands while kissing: those arms posed after the kiss instead (Kiss.cs) - onto the other as the kiss has bent
    // them both. Posed before it, the kiss bent the arms off the other's hands (and they snapped back as it let go)
    private readonly List<(nint Who, HandHold?[] Set, bool Local)> handsAfterKiss = new();

    private bool HandsAfterKissFor(nint actor, HandHold?[] set) {
        var kissed = kissWeight.ContainsKey(actor) || kissStances.ContainsKey(actor);
        // (a mouth on a shaft or a pussy: crouched or kneeling for it after the hands - a hand on your own shaft or pussy
        // meanwhile reaches it where the body's gone down to, not where it stood)
        var mouth = false;
        foreach(var o in oralNow) if(o.On == actor || o.From == actor) { mouth = true; break; }
        if(!kissed && !mouth) return false;
        foreach(var h in set) {
            if(h is not { Leash: false }) continue;
            if(kissed && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor != actor) return true;
            if(h.Actor == actor && h.Stroking && !h.Releasing) return true;
        }
        return false;
    }

    /// <summary>The hand holding put off till after the kiss (see above): posed now, the bodies as the kiss left them.</summary>
    private void HandsAfterKiss() {
        if(handsAfterKiss.Count == 0) return;
        var followed = new List<nint>();
        foreach(var (who, set, local) in handsAfterKiss)
            if(ObjectAlive(who)) using(Time("hands: after the kiss")) {
                // (the actor whose hands the mouse has: as its own, as yours are - Actors.cs)
                if(local && who == actorHandsShown && actorHandsObject is { } asActor && asActor.Address == who) {
                    handsScoped = set; selfScoped = asActor;
                    try { ApplyHandSet(who, set, true, followed, false, true); } finally { handsScoped = null; selfScoped = null; }
                } else ApplyHandSet(who, set, local, followed, false, true);
            }
        handsAfterKiss.Clear();
        foreach(var who in followed) kissDone.Add(who);   // (noted with the kiss's: KissRecord)
    }

    private unsafe void ApplyHands() {
        strokeLinks.Clear();
        handsAfterKiss.Clear();
        handsWithPhone.Clear();
        handsAfterPhones.Clear();
        if(!gposeHandAsks.IsEmpty) GposeHandAsksRun();   // (GPose's Action list: a hand held - GposeActions.cs)
        for(var i = 0; i < 2; i++) handDebug[i].Valid = false;
        handsPosedNow.Clear();
        var followed = new List<nint>();
        if(AnyHand) {
            var self = SelfActor();
            if(self == null) hands[0] = hands[1] = null;
            else if(HandsAfterKissFor(self.Address, hands)) handsAfterKiss.Add((self.Address, hands, true));
            else if(HandsWaitForPhone(self.Address, hands, true, false)) { }   // (a body a phone turns: after it - PhoneHands.cs)
            else using(Time("hands: yours")) ApplyHandSet(self.Address, hands, true, followed, true);
        }
        // paired players' hands (sync): the same, on their characters
        // (off the screen or far from the camera: not posed at all; some way off: posed, without the fine work - the
        // fingers wrapped, the hand stuck to the skin's own points. Anything with you in it: always in full)
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && (remote.Hands[0] != null || remote.Hands[1] != null) && HandsDetail(remote.Owner, remote.Hands) is var detail) {
                if(detail == 2) { HandsUnseen(remote.Hands); continue; }
                if(HandsAfterKissFor(remote.Owner, remote.Hands)) { handsAfterKiss.Add((remote.Owner, remote.Hands, false)); continue; }
                if(HandsWaitForPhone(remote.Owner, remote.Hands, false, detail == 1)) continue;
                if(detail == 1) perfPairsCheap++; else perfPairsFull++;
                using(Time("hands: pairs'")) {
                    handsCheapNow = detail == 1;
                    try { ApplyHandSet(remote.Owner, remote.Hands, false, followed, true); } finally { handsCheapNow = false; }
                }
            }
        // (GPose: the other actors' grabs, kept)
        using(Time("hands: gpose")) ApplyGposeHands(followed);
        // hands being held: their arms come to meet the hand holding them
        using(Time("hands: partners find")) UpdatePartners();
        foreach(var (who, set) in partners)
            if((set[0] != null || set[1] != null) && HandsDetail(who, set) is var detail) {
                if(detail == 2) { HandsUnseen(set); continue; }
                if(HandsAfterKissFor(who, set)) { handsAfterKiss.Add((who, set, false)); continue; }
                using(Time("hands: held ones' arms")) {
                    handsCheapNow = detail == 1;
                    try { ApplyHandSet(who, set, false, followed); } finally { handsCheapNow = false; }
                }
            }
        // ...and look at you (off for now - to be picked up again: see HeadLook.cs)
        if(HeadLookOn) UpdateHeadLooks();
        // (the rebuilt arm: Customize+'s changes to you known all the time - there from a hold's first frame)
        if(config.ArmRebuild && !Client.IsGPosing && Objects.LocalPlayer is { } you && !followed.Contains(you.Address)) followed.Add(you.Address);
        if(followed.Count == 0) return;
        // the bones as we leave them (the hands' owners, and whoever is held): compared with how they're drawn, for Customize+ & co
        using(Time("hands: C+ record")) foreach(var a in followed) RecordPre(a);
        deltaActors = followed.ToArray();
    }

    /// <summary>A slap's time going on: wound up, swung in - and on someone's butt, on across it. False: none, or its hand's
    /// only going back now.</summary>
    private static bool SlapGoesOn(HandHold hold, float dt) {
        if(!hold.Slap || (hold.SlapHit && !(hold.SlapArc && hold.SlapT < SlapSwing.Over))) return false;
        hold.SlapT += dt;
        if(!hold.SlapHit) hold.Weight = hold.SlapFrom + (1 - hold.SlapFrom) * SmoothStep(Math.Clamp(hold.SlapT / (hold.SlapArc ? SlapSwing.WindTime : SlapWindTime), 0, 1));
        return true;
    }

    /// <summary>A pair's hands not posed this frame (off the screen, far off): only their time goes on - a slap that's over
    /// by then is over, not played once you look; one let go of is gone once it would be.</summary>
    private void HandsUnseen(HandHold?[] set) {
        for(var side = 0; side < 2; side++) {
            if(set[side] is not { } hold) continue;
            if(SlapGoesOn(hold, lastDt)) {
                if(hold.SlapHit || hold.SlapT < SlapHitAt(hold)) continue;
                hold.SlapHit = hold.Releasing = true;
                hold.SlapImpact = null;
            } else hold.Weight = Math.Clamp(hold.Weight + (hold.Releasing || hold.Away ? -lastDt / (hold.Slap ? SlapBackTime : ReleaseTime) : lastDt / ReachTime), 0, 1);
            if(!hold.Releasing || hold.Weight > 0) continue;
            set[side] = null;
            if(hold.Zone == HairZone) ForgetHairIfFree(hold.Actor);
        }
    }

    /// <summary>Poses one character's arms and hands onto what they hold. <paramref name="local"/>: yours (the debug
    /// overlay is drawn for these).</summary>
    private unsafe void ApplyHandSet(nint actor, HandHold?[] hands, bool local, List<nint> followed, bool legs = false, bool afterKiss = false) =>
        ApplyHandSet(actor, hands, local, followed, legs, afterKiss, null, null, 0f);

    private unsafe void ApplyHandSet(nint actor, HandHold?[] hands, bool local, List<nint> followed, bool legs, bool afterKiss,
        hkaPose* previewPose, GhostMesh? previewMesh, float previewStep) {
        var preview = previewPose != null;
        var armRec = preview ? null : this.armRec;   // (the ghost's arm: not the recorder's)
        var pose = preview ? previewPose : Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        var body = HandBody(actor);
        var dt = preview ? previewStep : lastDt;
        // (perf timings on: where a set of hands' time goes, part by part - "set: ...")
        var phase = Time("set: 0 start, legs, body");
        // (a hand DPS: the arm alone reaches the shaft, from the shoulder - no crouching, leaning or turning to it)
        if(legs) foreach(var h in hands) if(h is { Stroking: true, Releasing: false }) { legs = false; break; }
        // put back what the game had, if it didn't pose the arms again since our last change (a frozen pose)
        var touched = SpareSet();
        var starts = SpareStarts();
        // (put back and crouched just now, before the hands (Crouch.cs): the arm started from as it is - the crouch's record
        // read as a frozen pose put it back where it was standing, stretched from the crouched shoulder. What's noted under
        // the bones the crouch moved stays the game's, as the crouch had it)
        var crouchedNow = CrouchedJustNow(actor);
        Dictionary<int, hkQsTransformf>? crouchBases = null;
        var metArm = MetArm(actor, hands, pose, local, preview, afterKiss, out var meetGoal);   // (your other arm, coming to meet the hand on it: ArmMeet.cs)
        for(var side = 0; side < 2; side++) {
            if(hands[side] == null && side != metArm) continue;
            var upper = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}");
            if(upper < 0) { hands[side] = null; continue; }
            // (from the collarbone down - it's turned toward the reach too, so it eases back with the arm on letting go)
            foreach(var index in Subtree(body, pose, ArmTop(body, pose, side, upper))) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                // (after the kiss: the arm from where the kiss bent it - put back to what the kiss noted as the game's, it
                // came off the bent shoulder; the game's under it stays what the kiss noted)
                if(afterKiss) {
                    starts[index] = *bone;
                    (crouchBases ??= new())[index] = body.Last.TryGetValue(index, out var kissWrote) && kissWrote.Valid && Same(*bone, kissWrote.Result) ? kissWrote.Base : *bone;
                    continue;
                }
                if(crouchedNow != null) {
                    starts[index] = *bone;
                    (crouchBases ??= new())[index] = crouchedNow.Contains(index) && body.Last.TryGetValue(index, out var crouchWrote) && crouchWrote.Valid ? crouchWrote.Base : *bone;
                    continue;
                }
                var start = StartOf(body, index, *bone);
                *bone = start;
                starts[index] = start;
            }
        }
        // (a grab too low or too far for the arms: the legs first - stepped in, crouched, down on the knees, as for a kiss: KissLegs.cs)
        // (someone targeted: the game has the head on them - noted before the body's turned, leant or bent to the reach)
        var headLook = legs ? HeadLookWeight(actor, dt) : 0f;
        // (a swung slap turns the body: the head stays on them, mostly)
        if(legs && !kissWeight.ContainsKey(actor)) foreach(var h in hands) if(h is { SlapArc: true }) headLook = MathF.Max(headLook, 0.7f * SmoothStep(h.Weight));
        if(legs && local && LoggingOn && renderFrame % 60 == 0) Log.Warning(FormattableString.Invariant($"[hands] head on the target: {headLook * 100:0}% (targeting {(selfTargeting ? "yes" : "no")})"));
        var headWas = Quaternion.Identity;
        if(headLook > 0f && !Read(pose, BoneIndex(body, pose, "j_kao"), out _, out headWas)) headLook = 0f;
        if(legs) {
            var kissedWas = BodyFor(actor).KissPosedFrame;
            HandsLegs(actor, body, pose, hands, rootAt, rootTurn, rootScale);
            if(local && kissedWas != renderFrame && BodyFor(actor).KissPosedFrame == renderFrame) handsLegsFrame = renderFrame;
        }
        // (what a hand blends in from / out to: the arm as the body now has it - crouched, bowed. From the arm as it was
        // before the legs moved the body, a hand reaching from a crouch - or let go in one - jumped half a metre: to where
        // the arm would be standing up)
        // (leant for the rebuilt arm as a hand DPS starts: back up from it, not dropped at once)
        var leant = !afterKiss && (local ? armTrunk.Now != default && Objects.LocalPlayer?.Address == actor : ToldLeant(actor));
        var twisted = (legs || leant) && HandsTwist(actor, body, pose, hands, rootAt, rootTurn, rootScale, dt, local, legs);
        // (fingering out of the arm's reach - no legs for a hand DPS: bent forward at the lower back to it)
        // (not for the ghost: it's worked out before the hands are, and this goes once a frame - the real bend was lost)
        var bent = !preview && FingerReachBend(actor, body, pose, hands, rootAt, rootTurn, rootScale, dt, local, touched);
        if(headLook > 0f) KeepHeadOnTarget(actor, body, pose, headWas, headLook, touched);
        var blendFrom = starts;
        if(legs || twisted || bent) {
            blendFrom = SpareStarts();
            foreach(var index in starts.Keys) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                blendFrom[index] = bone != null ? *bone : starts[index];
            }
        }
        Vector3 ToWorld(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        var bodyUp = Vector3.UnitY;
        if(Read(pose, BoneIndex(body, pose, "j_kosi"), out var pelvis, out _) && Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out _))
            bodyUp = SafeNormal(chest - pelvis, Vector3.UnitY);

        var metBack = metArm >= 0 ? MeetHand(actor, body, pose, hands, metArm, meetGoal, local, preview, rootScale, dt, touched) : null;
        if(metArm >= 0 && hands[metArm] != null) {
            // (it's taken hold of something meanwhile: from where it had come to)
            if(ReferenceEquals(blendFrom, starts)) {
                blendFrom = SpareStarts();
                foreach(var (index, start) in starts) blendFrom[index] = start;
            }
            foreach(var index in Subtree(body, pose, BoneIndex(body, pose, $"j_ude_a_{SideName[metArm]}")))
                if(BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) blendFrom[index] = *bone;
        }
        armRec?.Solve(hands, actor, afterKiss);   // (dev: the arm recorder, ArmRecord.cs - it only reads)
        PhaseEnd(ref phase);
        // (a hand on its owner's other arm, that arm holding something too: the held arm is posed first - the hand lands on
        // it where it is this frame. Posed after, the hand went to where the arm would be with nothing in it)
        var leftLast = hands[0] is { Releasing: false } onArm && hands[1] != null && onArm.Actor == actor && ZoneDef.All[onArm.Zone].Kind == ZoneKind.Skin &&
            onArm.ClickedCloud is { } armCloud && onArm.ClickedVertex >= 0 && onArm.ClickedVertex < armCloud.Vertices.Count &&
            ArmOrHandSide(armCloud.Vertices[onArm.ClickedVertex].PartBone) == 1;
        for(var nth = 0; nth < 2; nth++) {
            var side = leftLast ? 1 - nth : nth;
            Phase(ref phase, "set: 1 hold, grip");
            var hold = hands[side];
            if(hold == null) continue;
            // (the second hand, on its owner's own body: where the skin's bones are is kept for the frame once read - read
            // before the first arm was posed, that arm's skin was still where the animation had it, and a hand on it went
            // there. Read again, as the arm is now)
            if(!preview && nth == 1 && hold.Actor == actor && hands[1 - side] != null && skins.TryGetValue(actor, out var ownSkinNow) && ownSkinNow.FrameStamp.Length > 0)
                Array.Fill(ownSkinNow.FrameStamp, -1);
            // (an ear / the tail / a lock of hair: where it is now - just bent by its pull this frame (the physics, before
            // the hands) - not where the UI found it before that: the hand a frame behind what it holds)
            // (only while they're still there: reading a gone character's skeletons crashed the game)
            if(hold.Loose && !hold.Releasing && ObjectAlive(hold.Actor)) LooseGripFromPose(hold);
            // a slap: wound up (the hand drawn back, up and out), then swung in hard - the hit - and straight back
            if(!SlapGoesOn(hold, dt)) hold.Weight = Math.Clamp(hold.Weight + (hold.Releasing || hold.Away ? -dt / (hold.Slap ? SlapBackTime : ReleaseTime) : dt / (hold.NewArm == true ? ArmReachTime : ReachTime)), 0, 1);   // (eased: see the blend)
            // (held by the neck: the one held does nothing with that hand - left as the game has it. Its weight none too: let
            // go, or held another way, it starts from there - not from a hold it was never drawn in)
            if(!hold.Releasing && hold.Actor != actor && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand && ObjectAlive(hold.Actor) &&
               HoldHandLeftFree(actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone))) { hold.Weight = 0; continue; }
            if(hold.Slap && !hold.SlapHit && hold.SlapT >= SlapHitAt(hold)) {
                hold.SlapHit = true;
                hold.Releasing = true;
                try { hold.SlapImpact?.Invoke(); } catch(Exception ex) { Log.Warning($"[hands] the slap's hit failed ({ex.Message})"); }
                hold.SlapImpact = null;
            }
            var s = SideName[side];
            int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out _, out _) || !Read(pose, hand, out _, out _)) {
                if(local) Log.Warning($"[hands] hand dropped (side {side}): its arm bones couldn't be read");
                hands[side] = null;
                if(hold.Zone == HairZone) ForgetHairIfFree(hold.Actor);
                continue;
            }
            wrapHold = null;   // (see below: no other hand's wrapping carried over)
            tubeOn = contactOn = false;
            tubeSlope = 0f;
            if(hold.Leash) {
                // a leash: the arm as animated, the hand closed round the handle (the leash follows the hand)
                GripFingersPose(body, pose, side, touched, 0.1f);
                if(PalmNormal(body, pose, side, out _, out _, out var leashPalm))
                    hold.IntendedPalm = rootAt + Vector3.Transform(leashPalm * rootScale, rootTurn);
                var lw = SmoothStep(hold.Weight);
                if(lw < 0.999f) BlendArm(pose, Subtree(body, pose, ArmTop(body, pose, side, upper)), blendFrom, touched, lw);
                if(hold.Releasing && hold.Weight <= 0) hands[side] = null;
                continue;
            }
            // (a pair's hand whose arm they told: put on as it is, none of the rest)
            if(ToldArmFor(hold, actor, local, afterKiss)) {
                using(Time("hands: told arm"))
                    if(PoseToldArm(hold, side, actor, body, pose, rootAt, rootTurn, rootScale, blendFrom, touched, dt)) {
                        if(hold.Releasing && hold.Weight <= 0 && !(ToldLeant(actor) && toldPeople[actor].Trunk.Returning) && !MeetReturning(actor, side)) hands[side] = null;   // (their body back up first, their other arm back down)
                        continue;
                    }
            }
            // Customize+ & co change your arm / hand after us. Their turns are cancelled bone by bone at the end; their
            // sizes and shifts stay (your profile's bigger hand / longer arm) - so the hand is aimed through what they do
            // to it: how it was drawn last frame against how we posed it (its size, and where the arm's sizes put it)
            var cancelling = config.CancelArmChanges && BodyFor(actor).LocalDelta != null;
            Matrix4x4 handDelta;
            if(!cancelling) handDelta = DeltaOf(BodyFor(actor), hand);   // (measured on your character's own record, same skeleton)
            else handDelta = hold.HasWantedHand && DrawnNow(BodyFor(actor), hand, out var drawnHand) && Matrix4x4.Invert(hold.WantedHand, out var wantedUndo)
                ? wantedUndo * drawnHand : Matrix4x4.Identity;
            if(!float.IsFinite(handDelta.M11) || !float.IsFinite(handDelta.M41)) handDelta = Matrix4x4.Identity;
            // (the hand's size as drawn, for the palm's and fingers' thickness)
            var handGrow = Math.Clamp((new Vector3(handDelta.M11, handDelta.M12, handDelta.M13).Length() + new Vector3(handDelta.M21, handDelta.M22, handDelta.M23).Length() +
                new Vector3(handDelta.M31, handDelta.M32, handDelta.M33).Length()) / 3, 0.5f, 2f);
            if(!float.IsFinite(handGrow)) handGrow = 1;
            Phase(ref phase, "set: 2 palm target");
            // where the palm should go (own model space): just off the surface, facing it
            var surface = Vector3.Transform(hold.SurfaceWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            var outward = SafeNormal(Vector3.Transform(hold.OutwardWorld, Quaternion.Inverse(rootTurn)), -Vector3.UnitZ);
            var handDistance = hold.Distance(config);
            var palmTarget = surface + outward * (0.03f + handDistance);
            // where the fingers point: round the part from its body's "up", by the part's finger angle (flat to the surface);
            // mirrored on the right-hand parts, so 90 always means toward the body's middle
            var def = ZoneDef.All[hold.Zone];
            var partUp = SafeNormal(Vector3.Transform(hold.UpWorld, Quaternion.Inverse(rootTurn)), bodyUp);
            var along = SafeNormal(partUp - outward * Vector3.Dot(partUp, outward), SafeNormal(Vector3.Cross(outward, Vector3.UnitX), Vector3.UnitY));
            var across = Vector3.Cross(outward, along);
            var angle = (def.FingerAngle + config.PalmTurn) * MathF.PI / 180;
            if(def.Bone.EndsWith("_r", StringComparison.Ordinal)) angle = -angle;
            var fingerWay = SafeNormal(along * MathF.Cos(angle) + across * MathF.Sin(angle), along);
            var palmFace = -outward;
            tubeOn = false;
            // the penis: the grip from the animation - round the shaft, palm toward it, fingers wrapped
            var grip = def.Kind == ZoneKind.Penis && hold.HasChain && !hold.Slap && !hold.Finger && !hold.Pat;   // (a slap: an open palm against it, not the grip; fingering: below)
            var strokeChain = -1;
            var strokeT = hold.GripT;
            Vector3 strokePoint = default, strokeDir = default;
            var shaftArmGrip = false;
            if(hold.Finger) DemoFingerNote(hold);
            if(grip) {
                // (a stroking hand: the shaft as posed this very frame)
                if(hold.Stroking && StrokeShaftNow(hold.Actor, hold.ChainIndex, strokeT, out strokePoint, out strokeDir, out strokeChain))
                    SmoothStroke(hold, strokePoint, strokeDir, dt);
                // the shaft where the hand is (it follows the hand: see the chain posing)
                var gripPoint = Vector3.Transform(hold.GripPointWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                var z = SafeNormal(Vector3.Transform(hold.ShaftDirWorld, Quaternion.Inverse(rootTurn)), Vector3.UnitZ);
                ShaftFrame(hold, rootTurn, z, out var x, out var y);
                if(hold.Stroking && hold.StrokeNudge != Vector2.Zero) gripPoint += (x * hold.StrokeNudge.X + y * hold.StrokeNudge.Y) * MathF.Max(hold.ShaftScale, 0.3f) / MathF.Max(rootScale.Y, 0.01f);
                var mirror = side == 0 ? -1f : 1f;
                var scaleBy = hold.Size / GripSize;
                palmFace = SafeNormal(x * GripPalm.X * mirror + y * GripPalm.Y + z * GripPalm.Z, palmFace);
                fingerWay = SafeNormal(x * GripFingers.X * mirror + y * GripFingers.Y + z * GripFingers.Z, fingerWay);
                // the tube: the shaft's thickness (the wheel sets it), grown with its bones' scale; the palm sits on it
                tubeOn = true;
                tubeAt = gripPoint;
                tubeDir = z;
                // measured from the character's model when that's done (times how snug), else the thickness setting
                var measured = MeasuredRadius(hold.Actor);
                tubeRadius = (measured > 0 ? measured * config.PenisFit : config.PenisRadius) * hold.ShaftScale * SoftAcrossNow(hold.Actor) / MathF.Max(rootScale.Y, 0.01f);
                // (its whole body measured: as thick as its skin is right where the hand holds it, from its rings as posed -
                // a tapered or flared one too, and the fingers further along it as thick as it is there)
                if(MeasuredShaftAt(hold.Actor, hold.GripPointWorld, out var ringRadius, out var ringSlope, out var ringLeast, out var ringMost)) {
                    var fitIn = config.PenisFit / MathF.Max(rootScale.Y, 0.01f);
                    tubeRadius = ringRadius * fitIn;
                    tubeSlope = ringSlope * config.PenisFit;
                    (tubeBelow, tubeAbove) = (MathF.Max(0f, ringRadius - ringLeast) * fitIn, MathF.Max(0f, ringMost - ringRadius) * fitIn);
                }
                if(PropShaftOf(hold.Actor) is { } toyTube) { tubeRadius = toyTube.Radius / MathF.Max(rootScale.Y, 0.01f); tubeSlope = 0f; }   // (the test toy: its own thickness)
                if(hold.Stroking && hold.StrokeThick != 0) tubeRadius = MathF.Max(0.004f, tubeRadius + hold.StrokeThick / MathF.Max(rootScale.Y, 0.01f));
                fingerThickness = 0.008f * scaleBy * handGrow;
                // the palm sits on the same side of the shaft as in the animation (that side, off the surface by a palm's
                // thickness) - so a thicker shaft only moves it straight out, it never slides round
                var radial = SafeNormal(x * GripOffset.X * mirror + y * GripOffset.Y, -x * mirror);
                // (made for where your arm comes from - in front, behind, the side, above, your own: see ShaftGripFromArm)
                var armGrip = ShaftGripFromArm(hold, side, gripPoint, z, x, y, shoulder, out var armRadial, out var armPalm, out var armFingers);
                shaftArmGrip = armGrip;
                if(armGrip) {
                    radial = armRadial;
                    fingerWay = armFingers;
                }
                palmTarget = gripPoint + radial * (tubeRadius + 0.01f * scaleBy + config.PenisHandDistance / MathF.Max(rootScale.Y, 0.01f));
                // (the shaft across the fingers' base, not the palm's middle: there the fingers reach right round it)
                if(armGrip) palmTarget -= fingerWay * GripAlongPalm(body, pose, side, 2f * tubeRadius);
                // the palm faces the shaft's middle (flat against it), the fingers carry on round it
                palmFace = -radial;
                surface = gripPoint;
            }
            // an ear / the tail / a lock of hair (as thick as an ear): held like a rope - the palm on it from your side, the
            // fingers wrapped round it
            var looseGrip = !grip && def.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair && hold.Loose;
            if(looseGrip && Read(pose, upper, out var looseShoulder, out _)) {
                var gripPoint = Vector3.Transform(hold.GripPointWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                var z = SafeNormal(Vector3.Transform(hold.ShaftDirWorld, Quaternion.Inverse(rootTurn)), Vector3.UnitY);
                var toMe = looseShoulder - gripPoint;
                var radial = SafeNormal(toMe - z * Vector3.Dot(toMe, z), SafeNormal(Vector3.Cross(z, Vector3.UnitX), Vector3.UnitZ));
                // the fingers go round it, one way or the other: whichever the arm can do best (weighed with the arm below -
                // the elbow swung for it - and kept); till then, down if they can (an overhand grip), else toward your middle
                var wrapWay = SafeNormal(Vector3.Cross(z, radial), Vector3.UnitY);
                if(hold.LooseFingers == 0) {
                    var downness = Vector3.Dot(wrapWay, -bodyUp);
                    hold.LooseFingers = downness < -0.2f || (MathF.Abs(downness) <= 0.2f && Vector3.Dot(OffBody(wrapWay), side == 0 ? -Vector3.UnitX : Vector3.UnitX) < 0) ? -1 : 1;
                }
                wrapWay *= hold.LooseFingers;
                var looseUnit = 1 / MathF.Max(rootScale.Y, 0.01f);
                var looseRadius = (def.Kind == ZoneKind.Tail ? config.TailRadius : config.EarRadius) * hold.Size * looseUnit;
                // (the tail: as thick as its skin is there - the wheel's setting then a change to that: TailFit.cs)
                if(def.Kind == ZoneKind.Tail && !float.IsNaN(hold.TailFitRadius))
                    looseRadius = MathF.Max(0.004f, hold.TailFitRadius + (config.TailRadius - TailRadiusUsual) * hold.Size) * looseUnit;
                var looseDepth = (PalmDepth(actor, side) is var pd && pd > 0 ? pd : PalmThickness) * handGrow;
                tubeOn = true;
                tubeAt = gripPoint;
                tubeDir = z;
                tubeRadius = looseRadius;
                fingerThickness = FingerThickness * handGrow;
                palmTarget = gripPoint + radial * (looseRadius + looseDepth);
                palmFace = -radial;
                fingerWay = wrapWay;
                surface = gripPoint + radial * looseRadius;
            } else looseGrip = false;
            // fingering her (a hand DPS on a pussy - HandDps.cs): down over her mound, the palm to her, the fingers along her
            // slit (rubbing her) - blended, through the stroke, to the middle finger in her; placed in her hips' own frame
            // (j_kosi) as the user posed it. The arm reaches for the middle knuckle, the fingers aimed (FingeringHand)
            var fingering = false;
            Vector3 fingerTipWanted = default;   // (as drawn - not undone for Customize+ as the rest is below)
            Vector3 fingerMiddleAt = default, fingerLastAt = default, fingerTipAt = default, fingerIndexBeside = default;
            float fingerDepth = 0, fingerGraspDepth = 0;   // (...the grasp's: m past her entrance, her size - HandGrasp.cs)
            var herPose = hold.Finger ? Pose(hold.Actor, out _) : null;
            if(hold.Finger && !hold.Slap && !grip && hold.FingerHole != null && herPose != null && herPose->Skeleton != null &&
               Root(hold.Actor, out var herAt, out var herTurn, out var herScale) && Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_kosi"), out var kosiAt, out var kosiTurn)) {
                fingering = true;
                var toMine = Quaternion.Inverse(rootTurn);
                var unitF = 1 / MathF.Max(rootScale.Y, 0.01f);
                // her race's size against the body the pose was taken on
                var herCount = Math.Min(Math.Min(herPose->Skeleton->Bones.Length, herPose->ModelPose.Length), Math.Min(herPose->LocalPose.Length, herPose->Skeleton->ReferencePose.Length));
                var herUnit = KissUnit(HandBody(hold.Actor), herPose, herCount);
                var raceScale = herUnit > 0 && FingerShapeUnit > 0 ? herUnit / FingerShapeUnit : 1f;
                // (her body measured: the shapes - posed round the pussy's spot as it comes - moved to where her opening
                // really is, and the fingers beside each other as far apart as it's wide - MeasuredBody.cs)
                var openingShift = MeasuredOpeningShift(hold.Actor, raceScale);
                // (...measured against her hips as they're drawn: on them as they'll be drawn - Customize+ can have them moved by a
                // cm. From behind only with her pussy's spot left as it comes: the hand's turned about that one, which DpsHoleWorld
                // has on them then too)
                if(openingShift != Vector3.Zero && (hold.FingerWhich != 1 || HoleLeftAlone(DpsHoleFor(hold.Actor, 0), 0)) && MeasuredHip(hold.Actor, out var hipAt, out var hipTurn))
                    (kosiAt, kosiTurn) = (hipAt, hipTurn);
                var openingHalf = openingShift != Vector3.Zero ? MeasuredOpeningHalf(hold.Actor, 0) : float.NaN;
                var spread = float.IsFinite(openingHalf) ? Math.Clamp(openingHalf / (FingerShapeHalf * raceScale), 0.7f, 1.5f) : 1f;
                // her kosi frame, in your model space (cm, hers): the shapes are a left hand's, the right one mirrored (z)
                var mirrorZ = side == 0 ? 1f : -1f;
                Vector3 KosiTurned(Vector3 v) => Vector3.Transform(Vector3.Transform(Vector3.Transform(v, kosiTurn), herTurn), toMine);
                Vector3 KosiAt(Vector3 cm) {
                    var hers = kosiAt + Vector3.Transform(new Vector3(cm.X, cm.Y, cm.Z * mirrorZ) * (raceScale / 100f) + openingShift, kosiTurn);
                    return Vector3.Transform(herAt + Vector3.Transform(hers * herScale, herTurn) - rootAt, toMine) / rootScale;
                }
                // (the butthole: the same hand, turned round her (half a turn about her spine) and moved from her pussy to it -
                // from behind)
                var analTurn = Quaternion.Identity;
                var analTilt = Quaternion.Identity;
                Vector3 analPivot = Vector3.Zero, analShift = Vector3.Zero, analTip = Vector3.Zero;
                Vector3 Mine(Vector3 world) => Vector3.Transform(world - rootAt, toMine) / rootScale;
                var frontSeen = DpsHoleWorld(hold.Actor, 0, DpsHoleFor(hold.Actor, 0), out var frontWorld, out _);
                if(hold.FingerWhich == 1 && frontSeen && DpsHoleWorld(hold.Actor, 1, hold.FingerHole, out var backWorld, out _)) {
                    var spine = Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_sebo_c"), out var herChest, out _) ? herChest - kosiAt : Vector3.UnitY;
                    var upMine = SafeNormal(Vector3.Transform(Vector3.Transform(spine, herTurn), toMine), Vector3.UnitY);
                    analTurn = Quaternion.CreateFromAxisAngle(upMine, MathF.PI);
                    analPivot = Mine(frontWorld);
                    analShift = Mine(backWorld) - analPivot;
                    // (and toward the side its arm comes from - round her front-to-back line, about the fingertip: the wrist
                    // in line with the forearm, not bent hard across)
                    if(Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_asi_a_l"), out var herHipLeft, out _) && Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_asi_a_r"), out var herHipRight, out _)) {
                        var leftMine = SafeNormal(Vector3.Transform(Vector3.Transform(herHipLeft - herHipRight, herTurn), toMine), Vector3.UnitX);
                        var frontMine = SafeNormal(Vector3.Cross(leftMine, upMine), Vector3.UnitZ);
                        var aside = Vector3.Dot(shoulder - Mine(backWorld), leftMine);
                        analTilt = Quaternion.CreateFromAxisAngle(frontMine, -FingerBehindTilt * Math.Clamp(aside / 0.08f, -1f, 1f));
                    }
                }
                Vector3 AnalTurned(Vector3 at) => analPivot + analShift + Vector3.Transform(at - analPivot, analTurn);
                Vector3 Anal(Vector3 at) => hold.FingerWhich == 1 ? analTip + Vector3.Transform(AnalTurned(at) - analTip, analTilt) : at;
                Vector3 KosiWay(Vector3 v) => Vector3.Transform(Vector3.Transform(SafeNormal(KosiTurned(new Vector3(v.X, v.Y, v.Z * mirrorZ)), Vector3.UnitY), analTurn), analTilt);
                // (moved by the fingering's own left, up and forward (metres, her height's): her left, up her, her front)
                var moved = hold.Stroking ? KosiTurned(new Vector3(-hold.FingerHigh, -hold.StrokeNudge.Y, hold.StrokeNudge.X)) * (herScale.Y * unitF) : Vector3.Zero;
                // through the stroke: rubbing her (out) to in her (in) - as far in as the amount takes it
                var shapeT = Math.Clamp(hold.GripT, 0f, 1f) * Math.Clamp(hold.StrokeAmount, 0.1f, 1f);
                var rub = FingerRubbing;
                var inside = FingerInside;
                // (her body measured: all the way to her opening. The shapes were made with her pussy's spot on it, and that spot's
                // start lies 2.5 cm behind it: the fingertip came down that far in front of her pussy, and from behind - turned about
                // that start - as far behind her butthole. So the hand comes to her opening as it goes in, and from behind it's on
                // her butthole all along: rubbing, the tip half a cm out of it)
                var going = Math.Clamp(hold.GripT, 0f, 1f);
                Vector3 toEntry = Vector3.Zero, rubToEntry = Vector3.Zero;
                if(openingShift != Vector3.Zero && frontSeen) {
                    var spotCm = new Vector3(dpsDefaults[0].At.X, dpsDefaults[0].At.Y, dpsDefaults[0].At.Z * mirrorZ) * 100f;   // (KosiAt mirrors it back)
                    toEntry = Mine(frontWorld) - KosiAt(spotCm);
                    if(hold.FingerWhich == 1) rubToEntry = KosiAt(spotCm + new Vector3(0.5f, 0f, 0f)) - KosiAt(rub.Tip);
                }
                Vector3 ToEntry(float gone, float shape) => hold.FingerWhich == 1 ? toEntry + rubToEntry * (1f - shape) : toEntry * gone;
                var entered = moved + ToEntry(going, shapeT);
                if(hold.FingerWhich == 1) analTip = AnalTurned(KosiAt(Vector3.Lerp(rub.Tip, inside.Tip, shapeT)) + entered);
                var knuckleAt = Anal(KosiAt(Vector3.Lerp(rub.Knuckle, inside.Knuckle, shapeT)) + entered);
                var middleAt = Anal(KosiAt(Vector3.Lerp(rub.Middle, inside.Middle, shapeT)) + entered);
                var lastAt = Anal(KosiAt(Vector3.Lerp(rub.Last, inside.Last, shapeT)) + entered);
                var tipAt = Anal(KosiAt(Vector3.Lerp(rub.Tip, inside.Tip, shapeT)) + entered);
                // (the joints and tip off the knuckle as far as your own middle finger's long against the pose's (as drawn:
                // knuckle to middle joint, to the last, and on to its tip - FingerTip): a longer, shorter hand's tip lands too)
                float myLength = 0;
                if(Read(pose, BoneIndex(body, pose, $"j_naka_a_{SideName[side]}"), out var myKnuckle, out _) && Read(pose, BoneIndex(body, pose, $"j_naka_b_{SideName[side]}"), out var myMiddle, out _)) {
                    var myFirst = Vector3.Distance(myKnuckle, myMiddle);
                    myLength = (Read(pose, BoneIndex(body, pose, $"iv_naka_c_{SideName[side]}"), out var myLast, out _) ? myFirst + Vector3.Distance(myMiddle, myLast) * 1.8f : myFirst * 2.1f) * handGrow;
                }
                var poseLength = Vector3.Distance(knuckleAt, middleAt) + Vector3.Distance(middleAt, lastAt) + Vector3.Distance(lastAt, tipAt);
                var fingerScale = poseLength > 1e-5f && myLength > 1e-5f ? Math.Clamp(myLength / poseLength, 0.5f, 2f) : 1f;
                palmTarget = knuckleAt;
                fingerMiddleAt = knuckleAt + (middleAt - knuckleAt) * fingerScale;
                fingerLastAt = knuckleAt + (lastAt - knuckleAt) * fingerScale;
                fingerTipAt = knuckleAt + (tipAt - knuckleAt) * fingerScale;
                fingerIndexBeside = Vector3.Transform(Vector3.Transform(KosiTurned(new Vector3(FingerIndexBeside.X, FingerIndexBeside.Y, FingerIndexBeside.Z * mirrorZ)) * (raceScale * spread / 100f * herScale.Y * unitF), analTurn), analTilt);
                fingerTipWanted = fingerTipAt;
                // (the hand's line and the palm's way, the palm squared to it)
                fingerWay = KosiWay(Vector3.Lerp(rub.Forward, inside.Forward, shapeT));
                var palmWay = KosiWay(Vector3.Lerp(rub.Palm, inside.Palm, shapeT));
                palmFace = SafeNormal(palmWay - fingerWay * Vector3.Dot(palmWay, fingerWay), palmWay);
                // (how deep, once in: half a centimetre rubbing her, one and a half in her)
                fingerDepth = (0.005f + 0.01f * shapeT) * raceScale;
                fingerGraspDepth = (GraspRubDepth + (GraspInDepth - GraspRubDepth) * shapeT) * raceScale * herScale.Y;
                // (and what the body bends forward to reach, if it has to: the further of the two knuckles - the same all
                // through the stroke, so the arm does the in and out, not the body - FingerReachBend)
                var reachRub = Anal(KosiAt(rub.Knuckle) + moved + ToEntry(0f, 0f));
                var reachInside = Anal(KosiAt(inside.Knuckle) + moved + ToEntry(1f, 1f));
                hold.FingerReachWorld = ToWorld(Vector3.Distance(shoulder, reachRub) >= Vector3.Distance(shoulder, reachInside) ? reachRub : reachInside);
                hold.FingerReachFrame = renderFrame;
                surface = fingerTipAt;
                // her pussy opened a little round them (HoleOpen.cs) - by the one hand in her, never as well as a DPS into it
                // (nor the test toy in your own: DpsProp.cs opens it then) - and only once they're really in her, as deep as
                // they are (last frame's: measured once posed, below)
                if(FingersIn(hold) && FingerHandOn(hold.Actor, hold.FingerWhich) == hold && !HoleTaken(hold.Actor, hold.FingerWhich) && !(DpsPropWorking() == 0 && hold.Actor == (SelfActor()?.Address ?? 0)))
                    HoleNote(hold.Actor, hold.FingerWhich, MathF.Max(hold.FingerDepth, 0f), FingerOpen * SmoothStep(hold.Weight), 1f);
            }
            // breasts / butt: the hand as in the example poses
            var partGrip = grip || looseGrip ? null : PartGripFor(def.Kind);
            var fallbackShift = Vector3.Zero;
            var partForward = Vector3.UnitZ;   // the grabbed body's forward (your model space)
            Vector3? elbowWay = null;
            float[]? tune = null;
            var mirrorSide = def.Bone.EndsWith("_r", StringComparison.Ordinal) ? -1f : 1f;
            // your hand on your own other side (left hand on the right breast / cheek): the example grip is the other
            // hand's - mirrored over it'd be the wrong way round (the palm turned out, the wrist twisted). Its own shape,
            // flat on the skin, the fingers round the part as in the example poses (TouchPresets: SelfCross...)
            var crossingPart = hold.Actor == actor && def.Kind is ZoneKind.Breasts or ZoneKind.Butt &&
                (def.Bone.EndsWith("_r", StringComparison.Ordinal) ? side == 0 : def.Bone.EndsWith("_l", StringComparison.Ordinal) && side == 1);
            if(partGrip != null && PartFrame(hold.Actor, def, out var anchorWorld, out var leftWorld, out var upWorld, out var forwardWorld, out var widthWorld)) {
                var toModel = Quaternion.Inverse(rootTurn);
                Vector3 lm = Vector3.Transform(leftWorld, toModel), um = Vector3.Transform(upWorld, toModel), fm = Vector3.Transform(forwardWorld, toModel);
                var mirrorPart = def.Bone.EndsWith("_r", StringComparison.Ordinal) ? -1f : 1f;
                Vector3 InBody(Vector3 v) => lm * v.X * mirrorPart + um * v.Y + fm * v.Z;
                var anchor = Vector3.Transform(anchorWorld - rootAt, toModel) / rootScale;
                // the tuned defaults (from testing) plus the sliders on top
                var saved = config.TuneFor(def.Kind);
                var baseTune = BaseTune(def.Kind);
                tune = new float[saved.Length];
                // (the tuning is for grabbing yourself - someone else's part: the grip from their body, untuned)
                if(hold.Actor == actor && !crossingPart)
                    for(var i = 0; i < tune.Length; i++) tune[i] = saved[i] + (i < baseTune.Length ? baseTune[i] : 0);
                // tuning: cm on a usual body (spine about 0.35 m)
                var offset = partGrip.Offset + new Vector3(tune[0], tune[1], tune[2]) / 100f / 0.35f * partGrip.Width / 0.4533f;
                var k = widthWorld / partGrip.Width / MathF.Max(rootScale.Y, 0.01f);
                palmFace = SafeNormal(InBody(partGrip.Palm), palmFace);
                fingerWay = SafeNormal(InBody(hold.Actor == actor ? partGrip.Fingers : partGrip.OthersFingers), fingerWay);
                if(crossingPart && PartShapeFor(def.Kind, false, 0, true) is { } crossShape) {
                    // (the palm on the part's middle, facing it - flattened onto the skin below; the fingers as posed)
                    palmFace = SafeNormal(InBody(partGrip.Palm * new Vector3(-1, 1, 1)), palmFace);   // (from its inner side, not the outer)
                    fingerWay = SafeNormal(InBody(crossShape.Dir), fingerWay);
                }
                // the wheel / hand distance setting: closer or further than the example (3 cm = as in it)
                // the wheel / hand distance: the butt moves forward / back (+ = back, away from it), the breasts off the palm
                var away = def.Kind == ZoneKind.Butt ? -fm : -palmFace;
                var palmFromBone = InBody(offset) * k;
                fallbackShift = away * handDistance / MathF.Max(rootScale.Y, 0.01f);   // (the wheel, off the skin)
                partForward = fm;
                // the part pulled / jiggling: the hand moves the way the part's own bone does (its slide is already in the
                // bone's spot; its turn and swell carried here) - a bit less than the bone, as the skin only partly follows it
                if(bodies.TryGetValue(hold.Actor, out var partBody) && partBody.Springs[hold.Zone] is { } partSpring &&
                    Root(hold.Actor, out _, out var partTurn, out _)) {
                    var turnInMine = Quaternion.Normalize(toModel * partTurn * partSpring.Rotation * Quaternion.Inverse(partTurn) * rootTurn);
                    palmFromBone = Vector3.Transform(palmFromBone, Quaternion.Slerp(Quaternion.Identity, turnInMine, PartFollow)) *
                        (1 + partSpring.Bulge * PartFollow);
                }
                palmTarget = anchor + palmFromBone;
                surface = anchor;
                if(hold.Actor == actor && !crossingPart) elbowWay = InBody(partGrip.Elbow);   // (across: the examples' elbow - ArmPoses.cs)
                // tuning: turn (round the palm's facing), tilt (fingers toward / away from it), roll (round the fingers) -
                // mirrored on the right-hand parts so both sides tune alike
                var sideAxis = SafeNormal(Vector3.Cross(palmFace, fingerWay), Vector3.UnitX);
                const float rad = MathF.PI / 180;
                var adjust = Quaternion.CreateFromAxisAngle(palmFace, tune[3] * rad * mirrorSide) *
                    Quaternion.CreateFromAxisAngle(sideAxis, tune[4] * rad) *
                    Quaternion.CreateFromAxisAngle(SafeNormal(fingerWay, Vector3.UnitY), tune[5] * rad * mirrorSide);
                palmFace = Vector3.Normalize(Vector3.Transform(palmFace, adjust));
                fingerWay = Vector3.Normalize(Vector3.Transform(fingerWay, adjust));
            } else partGrip = null;
            // onto the real mesh, followed exactly this frame: the palm on it (its own skin's depth off it), flat to it;
            // the fingers then curl until they touch it. Nothing eased or nudged - it's where the mesh is.
            contactOn = false;
            var onSkin = false;
            Vector3? landedAt = null;   // (the spot on the skin without the glide to it: the rebuilt arm goes over by itself)
            var carried = false;
            // a hand resting on the skin asked to slide to another skin point: where it'd be there (judged with the arm, below)
            var slideJudge = false;
            var slideVertex = -1;
            SkinCloud? slideCloud = null;
            SurfaceHit slideHit = default;
            Vector3 slideTarget = default, slideFace = default, slideFingers = default;
            // (gliding over to a new spot: the anchor's own aim, for the arm to judge - its palm and turn)
            Vector3? judgePalm = null;
            Vector3 judgeFace = default, judgeFingers = default;
            var unit = 1 / MathF.Max(rootScale.Y, 0.01f);
            var wheel = (def.Kind == ZoneKind.Butt ? 0 : handDistance) * unit;   // the butt's wheel slides the spot instead
            var measuredDepth = PalmDepth(actor, side);
            var palmDepth = (measuredDepth > 0 ? measuredDepth : PalmThickness) * handGrow;
            var touch = def.Kind == ZoneKind.Skin;   // resting on the skin anywhere: flat on it, nothing pulled
            hold.OwnBody = hold.Actor == actor;
            // holding hands: both hands meet between you, as in the example (their arm comes too - see the partners)
            // (holding both hands: face to face - each pair of hands between you on its side)
            // (which way of holding them: /slappy cpose - HoldPoses.cs)
            var meetFacing = def.Kind == ZoneKind.Hand && FacingPair(actor, hold.Actor);
            var meetKind = def.Kind == ZoneKind.Hand ? HoldKindFor(actor, hold.Actor, meetFacing) : -1;
            (string Joint, Quaternion K)[]? meetShape = null;
            Vector3? meetElbow = null;
            Vector3 meetPalm = default, meetFace = default, meetFingers = default;
            bool met = false, meetLead = false;
            if(def.Kind == ZoneKind.Hand) {
                if(meetKind >= 0) met = PoseMeet(meetKind, actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), out meetPalm, out meetFace, out meetFingers, out meetLead, out meetShape, out meetElbow);
                if(!met) {
                    meetShape = null;
                    meetElbow = null;
                    met = meetFacing
                        ? FaceMeet(actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), out meetPalm, out meetFace, out meetFingers, out meetLead)
                        : HandMeet(actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), out meetPalm, out meetFace, out meetFingers, out meetLead);
                }
            }
            if(met) {
                var toMineMeet = Quaternion.Inverse(rootTurn);
                palmTarget = Vector3.Transform(meetPalm - rootAt, toMineMeet) / rootScale;
                palmFace = SafeNormal(Vector3.Transform(meetFace, toMineMeet), palmFace);
                fingerWay = SafeNormal(Vector3.Transform(meetFingers, toMineMeet), fingerWay);
                surface = palmTarget;
                onSkin = true;
                hold.MeetLead = meetLead;
                hold.MeetShape = meetShape;
                hold.MeetElbow = meetElbow;
                hold.MeetOnBody = meetShape != null && meetKind >= 0 && HoldKinds[meetKind].OnBody;
            }
            if(config.SnapToSkin && !hold.World && (grip || partGrip != null || touch) && skins.TryGetValue(hold.Actor, out var skinCloud) && skinCloud.Done &&
                Root(hold.Actor, out var tAt, out var tTurn, out var tScale)) {
                var toMineTurn = Quaternion.Inverse(rootTurn);
                Vector3 ToMine(Vector3 targetModel) => Vector3.Transform(tAt + Vector3.Transform(targetModel * tScale, tTurn) - rootAt, toMineTurn) / rootScale;
                Vector3 TurnToMine(Vector3 targetDir) => Vector3.Transform(Vector3.Transform(targetDir, tTurn), toMineTurn);
                Vector3 FromMine(Vector3 mine) => Vector3.Transform(rootAt + Vector3.Transform(mine * rootScale, rootTurn) - tAt, Quaternion.Inverse(tTurn)) / tScale;
                if(grip) {
                    // the penis: its cross-section where the hand is, from the skin points that far along it
                    // (a stroking hand: not the ring of skin points round it - that hops from one ring of them to the next as
                    // it slides; the shaft's own smooth line, as posed this frame)
                    if(!hold.Stroking && PenisRing(hold, skinCloud, out var ringCentre, out var ringAxis, out var ringRadius)) {
                        tubeAt = ToMine(ringCentre);
                        tubeDir = SafeNormal(TurnToMine(ringAxis), tubeDir);
                        tubeRadius = ringRadius * tScale.Y / MathF.Max(rootScale.Y, 0.01f);
                        var shaftZ = tubeDir;
                        ShaftFrame(hold, rootTurn, shaftZ, out var shaftX, out var shaftY);
                        if(hold.Stroking && hold.StrokeNudge != Vector2.Zero) tubeAt += (shaftX * hold.StrokeNudge.X + shaftY * hold.StrokeNudge.Y) * MathF.Max(hold.ShaftScale, 0.3f) / MathF.Max(rootScale.Y, 0.01f);
                        var gripMirror = side == 0 ? -1f : 1f;
                        // the palm on the same side of it as in the animation, flat against it; the fingers round it
                        var radial = SafeNormal(shaftX * GripOffset.X * gripMirror + shaftY * GripOffset.Y, -shaftX * gripMirror);
                        fingerWay = SafeNormal(shaftX * GripFingers.X * gripMirror + shaftY * GripFingers.Y + shaftZ * GripFingers.Z, fingerWay);
                        // (made for where your arm comes from - see ShaftGripFromArm)
                        var armGrip = ShaftGripFromArm(hold, side, tubeAt, shaftZ, shaftX, shaftY, shoulder, out var armRadial, out _, out var armFingers);
                        if(armGrip) {
                            radial = armRadial;
                            fingerWay = armFingers;
                        }
                        // (the penis has its own hand distance - 0: the palm right on it - not the general one)
                        palmTarget = tubeAt + radial * (tubeRadius + palmDepth + config.PenisHandDistance * unit);
                        if(armGrip) palmTarget -= fingerWay * GripAlongPalm(body, pose, side, 2f * tubeRadius);
                        palmFace = -radial;
                        fingerThickness = FingerThickness * handGrow;
                        surface = tubeAt + radial * tubeRadius;
                        onSkin = true;
                    }
                    // (a stroking hand: round the mesh as a held one is - the skin's own middle where the hand is, which way
                    // it runs there and how thick it is - only how far along it stays the stroke's own smooth line. Eased as
                    // it slides, kept in the shaft owner's own frame: nothing trails them moving, nothing hops)
                    else if(hold.Stroking) {
                        var strokeLine = FromMine(tubeAt);
                        if(PenisRing(hold, skinCloud, out var meshCentre, out var meshAxis, out var meshRadius)) {
                            if(Vector3.Dot(TurnToMine(meshAxis), tubeDir) < 0) meshAxis = -meshAxis;
                            var meshOff = meshCentre - strokeLine;
                            meshOff -= meshAxis * Vector3.Dot(meshOff, meshAxis);   // (square to it: how far along is the stroke's)
                            if(meshOff.Length() > 0.05f) meshOff = Vector3.Normalize(meshOff) * 0.05f;
                            var meshWant = meshRadius * tScale.Y / MathF.Max(rootScale.Y, 0.01f);
                            if(hold.StrokeThick != 0) meshWant = MathF.Max(0.004f, meshWant + hold.StrokeThick / MathF.Max(rootScale.Y, 0.01f));
                            var meshEase = hold.StrokeMeshKnown ? MathF.Min(1f, dt * 12f) : 1f;
                            hold.StrokeOff += (meshOff - hold.StrokeOff) * meshEase;
                            hold.StrokeAxis = hold.StrokeMeshKnown ? SafeNormal(hold.StrokeAxis + (meshAxis - hold.StrokeAxis) * meshEase, meshAxis) : meshAxis;
                            hold.StrokeRadius = hold.StrokeMeshKnown ? hold.StrokeRadius + (meshWant - hold.StrokeRadius) * MathF.Min(1f, dt * 8f) : meshWant;
                            hold.StrokeMeshKnown = true;
                        }
                        if(hold.StrokeMeshKnown) {
                            tubeAt = ToMine(strokeLine + hold.StrokeOff);
                            tubeDir = SafeNormal(TurnToMine(hold.StrokeAxis), tubeDir);
                            tubeRadius = hold.StrokeRadius;
                            var radialNow = -palmFace;
                            radialNow = SafeNormal(radialNow - tubeDir * Vector3.Dot(radialNow, tubeDir), radialNow);
                            palmFace = -radialNow;
                            palmTarget = tubeAt + radialNow * (tubeRadius + palmDepth + config.PenisHandDistance * unit);
                            if(shaftArmGrip) palmTarget -= fingerWay * GripAlongPalm(body, pose, side, 2f * tubeRadius);
                            fingerThickness = FingerThickness * handGrow;
                            surface = tubeAt + radialNow * tubeRadius;
                            onSkin = true;
                        }
                    }
                } else {
                    // breasts / butt: stuck to the skin points it landed on (landing again when the butt's wheel slides it)
                    var slide = def.Kind == ZoneKind.Butt ? handDistance : 0;
                    // the surface on: on the skin's surface instead (AnchorSurface) - resting on the skin and the parts alike -
                    // once it's there (built when first needed), and landed again when it's dropped or built anew; it can't
                    // serve: the points
                    // (read once: it may go from another thread any time)
                    var surfaceNow = config.SurfaceSkin ? skinCloud.Surface : null;
                    var onSurface = hold.SurfMesh != null && hold.SurfMesh == surfaceNow && hold.SurfCloud == skinCloud;
                    // (a hand on it - yours, a pair's, letting go, its part's circle not found this frame: in use, not dropped
                    // for the surfaces past SurfacesKept - RequestSurface's stamp alone missed those)
                    if(onSurface) skinCloud.SurfaceUsedAt = Environment.TickCount64;
                    var onPoints = hold.Anchor != null && hold.AnchorCloud == skinCloud;
                    bool AnchoredNow(out Vector3 at, out Vector3 face) => hold.SurfMesh != null
                        ? SurfaceAnchorNow(hold, ToMine, TurnToMine, out at, out face) : AnchorNow(hold, ToMine, TurnToMine, out at, out face);
                    // (on the points with a surface there now: tried on it - once for each surface)
                    var landAgain = hold.AnchorWheel != slide || (surfaceNow != null ? !onSurface && (!onPoints || hold.SurfTried != surfaceNow) : !onPoints);
                    // (a pair's hand some way off doesn't land - on the surface or the points: not even looked for, and not
                    // tried yet - drawn in full again, it lands)
                    if(landAgain && !handsCheapNow) {
                        // (moving from one spot to another: where it was, to glide over from)
                        Vector3 oldSpot = default, oldFacing = default;
                        var hadSpot = (onSurface || onPoints) && AnchoredNow(out oldSpot, out oldFacing);
                        // land where the grip puts it; the butt's wheel then slides that spot along the skin, forward /
                        // back across the cheek (+: back), and lands again there
                        // where it lands: the spot you clicked on the skin (as it is now), else where the grip puts it
                        // (someone else, not clicked on the skin: the middle of the part - its circle's spot; your own
                        // grip's spot is for reaching round yourself)
                        // (the balls: always where the cupping hand goes - under them - not their middle)
                        var landAt = hold.Actor == actor || def.Kind == ZoneKind.Balls ? FromMine(palmTarget)
                            : FromMine(Vector3.Transform(hold.SurfaceWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale);
                        // (resting on the skin: only ever where it was clicked. That point not readable just now (its bones in
                        // another skeleton - the head's, the ears' - not in step this frame), it landed where the zone's own
                        // spot is: down by the hips - a hand moved about on the head went to the hip. The nearest skin to it
                        // that can be read instead; none: it stays where it is)
                        var landOk = true;
                        if(hold.ClickedVertex >= 0 && hold.ClickedCloud == skinCloud && hold.ClickedVertex < skinCloud.Vertices.Count) {
                            var clickPose = Pose(hold.Actor, out _);
                            var clicked = skinCloud.Vertices[hold.ClickedVertex];
                            if(clickPose != null && SkinPointNow(BodyFor(hold.Actor), clickPose, skinCloud, clicked, out var clickedAt, out _))
                                landAt = clickedAt;
                            else if(def.Kind == ZoneKind.Skin) {
                                var restOff = 0f;
                                var fromDefault = landAt;
                                landOk = clickPose != null && NearestReadable(BodyFor(hold.Actor), clickPose, skinCloud, clicked, out landAt, out restOff);
                                if(!landOk) landAt = fromDefault;
                                if(LoggingOn && local) Log.Warning(FormattableString.Invariant($"[hands] touch: the clicked skin point {hold.ClickedVertex} ({clicked.PartBone}, {clicked.Kind}, {clicked.Area}) can't be read now - {(landOk ? $"the nearest that can, {restOff * 100:0.0} cm from it" : "none near it either: the hand stays")}"));
                            }
                        } else if(def.Kind == ZoneKind.Skin && hold.ClickedVertex >= 0) {
                            landOk = !onSurface && !onPoints;
                            if(LoggingOn && local) Log.Warning($"[hands] touch: the clicked skin point {hold.ClickedVertex} isn't of the skin in use (other skin {hold.ClickedCloud != skinCloud}, of {skinCloud.Vertices.Count})");
                        }
                        var landed = false;
                        if(!landOk && (onSurface || onPoints)) {   // (as it is, till the next spot)
                            hold.AnchorWheel = slide;
                            hold.SurfTried = surfaceNow;
                        } else {
                            if(surfaceNow != null) {
                                hold.SurfTried = surfaceNow;
                                landed = AnchorSurface(hold, skinCloud, surfaceNow, def.Kind, landAt, FromMine(shoulder));
                            }
                            // (on the points: off the surface - unless they can't serve either, then it stays where it was)
                            if(!landed && AnchorHand(hold, skinCloud, def.Kind, landAt)) {
                                landed = true;
                                hold.SurfMesh = null;
                                hold.LandedHow = "points";
                            }
                        }
                        if(landed) {
                            hold.AnchorWheel = slide;
                            if(slide != 0 && AnchoredNow(out var baseSpot, out var baseFacing)) {
                                var forwardThere = Vector3.Transform(Vector3.Transform(partForward, rootTurn), Quaternion.Inverse(tTurn));
                                var slideWay = SafeNormal(forwardThere - baseFacing * Vector3.Dot(forwardThere, baseFacing), forwardThere);
                                var slidAt = baseSpot - slideWay * slide / MathF.Max(tScale.Y, 0.01f);
                                // (on the surface: the surface nearest there of the skin round the landing - never another layer;
                                // none there: the landing it slid from stays, not the points)
                                if(hold.SurfMesh != null) AnchorSurface(hold, skinCloud, hold.SurfMesh, def.Kind, slidAt, FromMine(shoulder), slid: true);
                                else AnchorHand(hold, skinCloud, def.Kind, slidAt);
                            }
                            // glide over from the old spot (what's left of it is added on, fading out)
                            if(hadSpot && AnchoredNow(out var newSpot, out var newFacing)) {
                                hold.SpotLag += oldSpot - newSpot;
                                hold.FacingFrom = SafeNormal(Vector3.Lerp(oldFacing, newFacing, hold.FacingBlend), newFacing);
                                hold.FacingBlend = 0;
                            }
                        }
                    }
                    // the glide fades out: then it's exactly on the skin again
                    // (a spring, not a plain fade: it keeps its speed from one landing to the next - dragged with the middle
                    // button, it slides on smoothly instead of a jump and a slowdown every few frames)
                    var glideDt = Math.Clamp(dt, 0, 0.1f);
                    var fade = MathF.Exp(-glideDt * GlideSpring);
                    var push = (hold.SpotLagSpeed + hold.SpotLag * GlideSpring) * glideDt;
                    hold.SpotLagSpeed = (hold.SpotLagSpeed - push * GlideSpring) * fade;
                    hold.SpotLag = (hold.SpotLag + push) * fade;
                    fade = MathF.Exp(-glideDt * GlideSpeed);
                    hold.FacingBlend = 1 - (1 - hold.FacingBlend) * fade;
                    var skinNow = AnchoredNow(out var spot, out var facing);
                    // (the skin not found this frame - dragged onto where no hand can rest (the hair, an edge), or its points not
                    // read: where it last was on the skin, kept. Not the zone's own spot - for plain skin that's down by the
                    // hips: a hand moved about on your head dropped to your hip and back)
                    if(skinNow) { hold.SkinSpot = spot; hold.SkinFacing = facing; hold.HasSkinSpot = true; }
                    else if(hold.HasSkinSpot) { spot = hold.SkinSpot; facing = hold.SkinFacing; skinNow = true; }
                    if(skinNow) {
                        var (anchorSpot, anchorFacing) = (spot, facing);
                        var gliding = hold.SpotLag.LengthSquared() > 1e-8f || hold.FacingBlend < 0.999f && hold.FacingFrom != Vector3.Zero;   // (a tenth of a mm left: there)
                        spot += hold.SpotLag;
                        if(hold.FacingBlend < 1 && hold.FacingFrom != Vector3.Zero)
                            facing = SafeNormal(Vector3.Lerp(hold.FacingFrom, facing, hold.FacingBlend), facing);
                        var spotMine = ToMine(spot);
                        var outMine = SafeNormal(TurnToMine(facing), -palmFace);
                        var faceWas = palmFace;
                        var fingersWere = fingerWay;
                        var shoulderRead = Read(pose, upper, out var shoulderAtNow, out _);
                        // the aim of a hold on a spot of the skin (your model space): where the palm goes, turned how - the hand
                        // posed on its spot as it glides over; and for the arm to judge the spot itself (the anchor's, not where
                        // the glide has the palm now), a spot it's asked to slide to, and one it may be moved to (SurfaceReachSpots)
                        // - one aim for all, so what's judged is what the hand will do there. `across`: the fingers laid across
                        // the palm, as the frame lays the posed hand's further on. `posed`: the posed hand's own, this frame's
                        // first - what moves the hand's way on (TouchAim); the others read it
                        (Vector3 Palm, Vector3 Face, Vector3 Fingers) AimOn(Vector3 onSkinAt, Vector3 outward, int vertex, bool across, bool posed = false) {
                            var target = onSkinAt + outward * (palmDepth + wheel);
                            // yourself: the example's palm, mostly flat on the skin; someone else: flat on their skin
                            var face = hold.Actor == actor && !touch && !crossingPart ? SafeNormal(Vector3.Lerp(faceWas, -outward, 0.75f), -outward) : -outward;
                            var fingers = fingersWere;
                            if(touch && shoulderRead) TouchAim(onSkinAt, shoulderAtNow, vertex, outward, posed, ref target, ref face, ref fingers);
                            else if(hold.Actor != actor && shoulderRead) {
                                // someone else: the fingers carry on the way your arm reaches (the wrist stays fairly
                                // straight), leaning down or up by where the part is against your own chest
                                var reachWay = SafeNormal(onSkinAt - shoulderAtNow, fingers);
                                // below your chest: the fingers point down; above it: up (smoothly in between)
                                var flipAt = shoulderAtNow.Y + (def.Kind == ZoneKind.Butt ? config.FlipHeightButt : config.FlipHeightBreasts) / 100f;
                                var lean = Vector3.UnitY * Math.Clamp((onSkinAt.Y - flipAt) / MathF.Max(config.FlipBlend / 100f, 0.01f), -1f, 1f);
                                var wanted = SafeNormal(reachWay * 0.5f + lean * 0.5f, fingers);
                                fingers = SafeNormal(wanted - outward * Vector3.Dot(wanted, outward), fingers);
                            }
                            if(across) fingers = FingersAcrossPalm(fingers, face, target, shoulder);
                            return (target, face, fingers);
                        }
                        (palmTarget, palmFace, fingerWay) = AimOn(spotMine, outMine, hold.ClickedVertex, false, posed: true);
                        // (gliding over: judged on the anchor's own spot, its own facing - the posed palm's still on its way. On the
                        // surface only: the points' landing isn't on the spot a slide was judged on (it drifts), and judged there at
                        // once a slide up the back flipped out and back that the glide used to carry over)
                        if(gliding && hold.SurfMesh != null) {
                            var judged = AimOn(ToMine(anchorSpot), SafeNormal(TurnToMine(anchorFacing), -faceWas), hold.ClickedVertex, true);
                            (judgePalm, judgeFace, judgeFingers) = (judged.Palm, judged.Face, judged.Fingers);
                        }
                        // (a landing judged a little too near your shoulder (SurfaceReachGate, last frame): the spots round it it may
                        // move to, aimed the same way here - judged with the arm below, as the anchor is)
                        if(hold.ReachSearchDue && hold.SurfMesh != null && hold.SurfMesh == surfaceNow && hold.SurfCloud == skinCloud && shoulderRead)
                            SurfaceReachSpots(hold, def.Kind, ToMine, TurnToMine, shoulder, FromMine(shoulder), rootScale.Y, (at, outward) => AimOn(at, outward, hold.ClickedVertex, true));
                        // Flat on the skin under the whole palm. Put down there: the area's shape, else the arm's way
                        // (round a rounded part). Slid there: the fingers go on the way they were going, even across areas.
                        // (the judges try the same turn from last frame's hand, without moving it on)
                        void TouchAim(Vector3 onSkinAt, Vector3 shoulderAt, int vertex, Vector3 outward, bool posed, ref Vector3 target, ref Vector3 face, ref Vector3 fingers) {
                            var reachOn = SafeNormal(onSkinAt - shoulderAt, fingers);
                            // the area's hand shape (cheek, head, shoulder, back...): its fingers' way on that body
                            // (someone else: from in front of them, behind or beside - each its own hand shapes)
                            var approach = hold.Actor != actor ? ApproachOf(actor, hold.Actor) : 0;
                            if(vertex == hold.ClickedVertex && (hold.PresetVertex != hold.ClickedVertex || hold.PresetApproach != approach)) {
                                hold.PresetVertex = hold.ClickedVertex;
                                hold.PresetApproach = approach;
                                hold.Preset = hold.ClickedVertex >= 0 && hold.ClickedCloud == skinCloud && hold.ClickedVertex < skinCloud.Vertices.Count
                                    ? PresetFor(skinCloud, skinCloud.Vertices[hold.ClickedVertex], approach, out hold.PresetSide, hold.Actor != actor, side) : null;
                            }
                            var shape = hold.Preset;
                            var shapeSide = hold.PresetSide;
                            if(vertex != hold.ClickedVertex)
                                shape = vertex >= 0 && vertex < skinCloud.Vertices.Count ? PresetFor(skinCloud, skinCloud.Vertices[vertex], approach, out shapeSide, hold.Actor != actor, side) : null;
                            var (outwardSpot, reachSpot) = (outward, reachOn);
                            var bodyFrame = BodyFrameNow(hold.Actor, out var bodyLeft, out var areaUp, out var bodyForward);
                            // (a hand shape's way here, flat on the spot's skin; null: none. Where the shape's way is nearly along
                            // the skin's facing - the tummy's on the side of the waist - its flat part pointed anywhere, 30 degrees a
                            // frame along a slide: there the arm's way instead, smoothly - and where that's along the facing too,
                            // the way in use - HandWay.OnSkin)
                            var inUse = hold.SmoothFingers != Vector3.Zero ? hold.SmoothFingers : fingers;
                            var armFlat = HandWay.OnSkin(reachSpot, outwardSpot, inUse);
                            Vector3? WayOf(TouchPreset? preset, int presetSide) {
                                if(preset == null || !bodyFrame) return null;
                                var d = presetSide == 0 ? preset.Dir : new Vector3(-preset.Dir.X, preset.Dir.Y, preset.Dir.Z);
                                return HandWay.OnSkin(TurnToMine(bodyLeft * d.X + areaUp * d.Y + bodyForward * d.Z), outwardSpot, armFlat);
                            }
                            var choice = hold.Way;
                            var roundWas = hold.RoundWayWas;
                            if(posed || vertex != hold.ClickedVertex) {
                                var at = vertex >= 0 && vertex < skinCloud.Vertices.Count && (vertex != hold.ClickedVertex || hold.ClickedCloud == skinCloud)
                                    ? skinCloud.Vertices[vertex].Rest : choice.At;
                                var jumped = Vector3.Distance(at, choice.At) >= HandWay.Jump;
                                if(jumped) roundWas = default;
                                // (on someone else: unless it'd twist the wrist right round)
                                var kept = !jumped && choice.Started && choice.Now.Preset == shape && choice.Now.Side == shapeSide ? choice.Now.Gate : (bool?)null;
                                var gate = shape != null && (hold.Actor == actor || WayOf(shape, shapeSide) is { } shapeWay &&
                                    Vector3.Dot(shapeWay, reachSpot) > (kept is { } wasOn ? (wasOn ? -0.4f : -0.2f) : -0.3f));
                                HandWay.Step(ref choice, (shape, shape == null ? 0 : shapeSide, gate), at, dt);
                            }
                            // (a leg with no hand shape of its own: the fingers along the leg - the way the arm reaches, laid on the skin;
                            // where that's nearly straight into the skin, hip to knee. Not turned to go round it: on the outside
                            // of a standing thigh that way is forward, and the hand lay across the leg with the wrist bent over)
                            var legBone = choice.Now.Preset == null && vertex >= 0 && vertex < skinCloud.Vertices.Count && (vertex != hold.ClickedVertex || hold.ClickedCloud == skinCloud)
                                ? skinCloud.Vertices[vertex].PartBone : string.Empty;
                            var onLeg = legBone.StartsWith("j_asi_a", StringComparison.Ordinal) || legBone.StartsWith("j_asi_b", StringComparison.Ordinal);
                            if(SurfaceAround(onSkinAt, outward, 0.05f / MathF.Max(rootScale.Y, 0.01f), out var skinFacing, out var roundWay, out var roundness)) {
                                outward = SafeNormal(Vector3.Lerp(outward, skinFacing, 0.7f), outward);
                                target = onSkinAt + outward * (palmDepth + wheel);
                                face = -outward;
                                if(!choice.Sliding && !onLeg) {
                                    roundWay = HandWay.RoundWay(roundWay, reachOn, roundWas);
                                    if(roundWay != Vector3.Zero) roundWas = roundWay;
                                    reachOn = SafeNormal(Vector3.Lerp(reachOn, roundWay, roundness * 0.85f), reachOn);
                                }
                            }
                            if(onLeg && !choice.Sliding) {
                                var legSide = legBone.EndsWith("_l", StringComparison.Ordinal) ? "l" : "r";
                                var targetBody = HandBody(hold.Actor);
                                if(ModelPoint(hold.Actor, targetBody, "j_asi_a_" + legSide, out var hipAt) && ModelPoint(hold.Actor, targetBody, "j_asi_c_" + legSide, out var kneeAt)) {
                                    var alongLeg = SafeNormal(TurnToMine(kneeAt - hipAt), reachOn);
                                    alongLeg = SafeNormal(alongLeg - outward * Vector3.Dot(alongLeg, outward), alongLeg);
                                    var flatReach = reachOn - outward * Vector3.Dot(reachOn, outward);
                                    // (whichever way along the leg the arm comes: toward the knee reaching down, the hip reaching up)
                                    if(Vector3.Dot(alongLeg, flatReach) < 0) alongLeg = -alongLeg;
                                    var byReach = Math.Clamp((flatReach.Length() - 0.25f) / 0.35f, 0f, 1f);
                                    // (mostly along the leg - the reach only leans it)
                                    reachOn = SafeNormal(Vector3.Lerp(alongLeg, SafeNormal(flatReach, alongLeg), byReach * 0.35f), alongLeg);
                                }
                            }
                            Vector3 FingersOf((TouchPreset? Preset, int Side, bool Gate) way) =>
                                way.Gate && WayOf(way.Preset, way.Side) is { } shaped ? shaped : HandWay.OnSkin(reachOn, outward, inUse);
                            if(choice.Sliding) {
                                // (asked to slide on the very first frame: the judge has this frame's pose to go by)
                                var first = hold.SmoothFace == Vector3.Zero || hold.SmoothFingers == Vector3.Zero;
                                var was = first ? FingersAcrossPalm(fingerWay, palmFace, palmTarget, shoulder) : hold.SmoothFingers;
                                fingers = HandWay.Carry(was, first ? palmFace : hold.SmoothFace, face, reachSpot, dt, ref choice.WristSign);
                                if(posed) carried = true;
                            } else if(choice.Turned >= 1) fingers = FingersOf(choice.Now);
                            else fingers = SafeNormal(HandWay.Blended(FingersOf(choice.From), FingersOf(choice.Now), outward, choice.Turned, ref choice.TurnSign), fingers);
                            if(posed) {
                                hold.Way = choice;
                                hold.RoundWayWas = roundWas;
                            }
                        }
                        if(touch && shoulderRead) {
                            // asked to slide to another skin point: where the hand would be there, turned how - for the arm to
                            // say whether it reaches it (below, once this frame's arm is read)
                            // (on the surface: the very spot it would land on - the one the mouse is on, else the point's own
                            // surface vertex - facing as a landing there would; else the skin point's, its skin facing the same
                            // side as the skin the hand's on: some skins' own facings point inward)
                            Vector3 slideAt = default, slideOut = default;
                            var slideFound = false;
                            if(hold.SlideTo >= 0 && hold.SlideCloud == skinCloud && hold.SlideTo < skinCloud.Vertices.Count && Pose(hold.Actor, out _) is var slidePose && slidePose != null) {
                                if(surfaceNow != null && SurfaceLandingNow(hold.Actor, skinCloud, surfaceNow, hold.SlideHit, hold.SlideTo, FromMine(shoulder), out slideAt, out var slideFacing)) {
                                    slideOut = SafeNormal(TurnToMine(slideFacing), outMine);
                                    slideFound = true;
                                } else if(SkinPointNow(BodyFor(hold.Actor), slidePose, skinCloud, skinCloud.Vertices[hold.SlideTo], out slideAt, out var slideNormal)) {
                                    slideOut = SafeNormal(TurnToMine(Vector3.Dot(slideNormal, facing) < 0 ? -slideNormal : slideNormal), outMine);
                                    slideFound = true;
                                }
                            }
                            if(slideFound) {
                                // (try the landing itself: the first step carries too, a click far off takes that spot's shape)
                                (slideTarget, slideFace, slideFingers) = AimOn(ToMine(slideAt), slideOut, hold.SlideTo, true);
                                slideJudge = true;
                                slideVertex = hold.SlideTo;
                                slideCloud = skinCloud;
                                slideHit = hold.SlideHit;
                            }
                        }
                        contactOn = true;
                        fingerThickness = FingerThickness * handGrow;
                        surface = spotMine;
                        landedAt = ToMine(anchorSpot);
                        onSkin = true;
                    }
                }
            }
            // (a slide that can't be judged - not on the skin's own points yet: gone to as it is)
            if(hold.SlideTo >= 0 && !slideJudge) { hold.ClickedVertex = hold.SlideTo; hold.ClickedCloud = hold.SlideCloud; hold.ClickedHit = hold.SlideHit; hold.AnchorWheel = float.NaN; }
            hold.SlideTo = -1;
            if(onSkin) tubeOn = grip;
            else palmTarget += fallbackShift;
            armRec?.Aim(hands, side, onSkin, surface, outward, palmTarget, palmFace, fingerWay, judgePalm, judgeFace, judgeFingers);
            Phase(ref phase, "set: 3 swing, turn");
            // a slap: the palm drawn back off the spot (and up) while it winds up, then swung in - speeding up - a little
            // into it at the hit
            // (the penis slapped: the hand flat on its side, fingers on along the shaft toward the tip - not stood up across it)
            if(hold.Slap && def.Kind == ZoneKind.Penis && hold.HasChain) {
                var shaftMine = SafeNormal(Vector3.Transform(hold.ShaftDirWorld, Quaternion.Inverse(rootTurn)), fingerWay);
                // (whichever way along it carries on from your arm: reaching from in front of it, toward its base - from
                // behind / beside, toward the tip - never bent back at the wrist)
                if(Vector3.Dot(shaftMine, palmTarget - shoulder) < 0) shaftMine = -shaftMine;
                fingerWay = SafeNormal(shaftMine - palmFace * Vector3.Dot(shaftMine, palmFace), fingerWay);
            }
            // tapping a flaccid penis: the hand hangs in front of it, palm to the body, and the wrist flicks the fingers
            // onto it (PenisPat.cs - from the example)
            if(hold.Pat && !grip) PatHandPose(hold, surface, outward, partUp, shoulder, unit, out palmTarget, out palmFace, out fingerWay);
            // (on someone else's butt: drawn back beside the shoulder, swung down and round onto the skin, on across it)
            if(hold.SlapArc) {
                fingerWay = FingersAcrossPalm(fingerWay, palmFace, palmTarget, shoulder);   // (as it lands - not by where the hand is on the way)
                var turnedNow = Quaternion.CreateFromAxisAngle(Vector3.UnitY, hold.BodyTurn);
                var armSide = Vector3.Transform(side == 0 ? Vector3.UnitX : -Vector3.UnitX, turnedNow);
                Read(pose, fore, out var slapElbow, out _);
                Read(pose, hand, out var slapWrist, out _);
                var arm = Vector3.Distance(shoulder, slapElbow) + Vector3.Distance(slapElbow, slapWrist);
                var off = -palmFace;
                var way = SlapSwing.Side(palmTarget, off, Vector3.UnitY, shoulder, side == 0 ? Vector3.UnitX : -Vector3.UnitX, arm, ref hold.SlapSide);
                var wound = SlapSwing.Wound((shoulder - palmTarget) / arm, armSide, Vector3.Transform(Vector3.UnitZ, turnedNow), Vector3.UnitY);
                (hold.SlapOff, var cocked) = SlapSwing.At(hold.SlapT, hold.SlapFrom > 0, hold.SlapOffFrom, wound, way, off, Vector3.UnitY);
                palmTarget += hold.SlapOff * arm;
                var round = Quaternion.Slerp(Quaternion.Identity, SlapSwing.Cocked(palmFace, fingerWay, Vector3.UnitY, way, armSide), cocked);
                palmFace = Vector3.Transform(palmFace, round);
                fingerWay = Vector3.Transform(fingerWay, round);
            } else if(hold.Slap && !hold.SlapHit && !grip) {
                var back = -palmFace * SlapWindBack + bodyUp * SlapWindUp;
                var swing = Math.Clamp((hold.SlapT - SlapWindTime) / SlapSwingTime, 0, 1);
                palmTarget += Vector3.Lerp(back, palmFace * 0.02f, swing * swing);
            }
            if(!hold.SlapArc) fingerWay = FingersAcrossPalm(fingerWay, palmFace, palmTarget, shoulder);
            // the hand's turn eased too: a new spot's hand shape, or the skin's facing there, came in all at once - sliding
            // over the skin (and a pair's hand, a few spots a second over the network) it flicked about. Not a slap's swing,
            // not holding hands (the two hands must stay together)
            // (fingering: its turn eased already - eased again, the fingers lagged off the way in as she moved)
            // (the turn as meant: whether the arm reaches the spot is judged by it - ElbowSwing.cs; gliding over to a new
            // spot, the turn meant there, not on the way)
            Vector3 meantFace = palmFace, meantFingers = SafeNormal(fingerWay - palmFace * Vector3.Dot(fingerWay, palmFace), fingerWay);
            var facePosed = palmFace;   // (the posed palm's facing, not eased: what it's seated along - below)
            if(judgePalm != null) (meantFace, meantFingers) = (judgeFace, SafeNormal(judgeFingers - judgeFace * Vector3.Dot(judgeFingers, judgeFace), judgeFingers));
            // a hand DPS round the measured shaft / into the measured opening: the whole arm worked out for it (HandGrasp.cs) -
            // yours, or a pair's from the grasp they told
            var grasped = false;
            if(local ? GraspFor(hold, actor, afterKiss, grip, fingering) : GoesToldGrasp(hold, actor, afterKiss, grip, fingering))
                using(Time("hands: grasp"))
                    grasped = local ? PoseGrasp(hold, side, nth == 0 && hands[1 - side] != null, actor, body, pose, fingering, fingerGraspDepth, rootAt, rootTurn, rootScale, blendFrom, touched, dt)
                        : PoseToldGrasp(hold, side, actor, body, pose, fingering, fingerGraspDepth, rootAt, rootTurn, rootScale, blendFrom, touched, dt);
            if(local && !grasped) hold.GraspTold = null;   // (shown the old way here: the pairs aren't told otherwise)
            if(grasped) {
                hold.ReachMoveDue = false;
                hold.HasWantedHand = false;
                (hold.SmoothFace, hold.SmoothFingers) = (palmFace, fingerWay);   // (the old way taking over: from here)
                // (the palm as posed: a kiss's lean carries the hand to it - KissReach)
                if(PalmNormal(body, pose, side, out _, out _, out var graspPalm)) hold.IntendedPalm = hold.TargetWorld = ToWorld(graspPalm);
                hold.TargetFrame = renderFrame;
                // (the shaft and the hand on it go together: a climax's lift, the hand carried - StrokeFollow.cs)
                if(strokeChain >= 0 && !hold.Releasing && !hold.Away && hold.Weight > .01f && hold.Actor != dpsPropHandActor && Read(pose, hand, out var graspWrist, out var graspWristTurn))
                    strokeLinks.Add(new StrokeLink(hold, actor, side, hold.Actor, strokeChain, strokeT, strokePoint, strokeDir,
                        ToWorld(graspWrist), Quaternion.Normalize(rootTurn * graspWristTurn), SmoothStep(hold.Weight)));
                if(hold.Releasing && hold.Weight <= 0) hands[side] = null;
                continue;
            }
            // on skin, the rebuilt way: the whole arm worked out and written there, the way to it and back too (ArmHold.cs)
            // (a slide's taken as asked, and without the glide: the hand goes there over the skin by itself, as far as an arm can)
            // (the hover preview of one: ArmPreview.cs. Shown stood in front of it, out of reach: the old way)
            if(preview) {
                if(previewStance == null && NewArmCould(hold, actor, pose, afterKiss)) {
                    hold.ReachMoveDue = hold.ReachSearchDue = false;   // (as with the click: refused, the old way's ghost isn't moved off the spot)
                    using(Time("preview: rebuilt arm"))
                        if(PreviewNewArm(hold, side, actor, body, pose, landedAt ?? surface, onSkin ? -facePosed : Vector3.Zero, fingerWay, rootAt, rootTurn, rootScale, blendFrom, previewMesh!)) {
                            (hold.SmoothFace, hold.SmoothFingers) = (palmFace, fingerWay);
                            continue;
                        }
                }
            } else if(NewArmFor(hold, actor, pose, local, afterKiss)) {
                surface = landedAt ?? surface;
                using(Time("hands: rebuilt arm"))
                    if(PoseNewArm(hold, side, nth == 0 && hands[1 - side] != null, actor, body, pose, surface, onSkin ? -facePosed : Vector3.Zero, fingerWay, rootScale, blendFrom, touched, dt)) {
                        if(slideJudge) { hold.ClickedVertex = slideVertex; hold.ClickedCloud = slideCloud; hold.ClickedHit = slideHit; hold.AnchorWheel = float.NaN; }
                        hold.ReachMoveDue = false;
                        hold.HasWantedHand = false;
                        (hold.SmoothFace, hold.SmoothFingers) = (palmFace, fingerWay);   // (a slide carries the fingers on from these)
                        if(PalmNormal(body, pose, side, out _, out _, out var newPalm)) hold.IntendedPalm = ToWorld(newPalm);
                        hold.TargetWorld = ToWorld(NewArmSpot(side, surface, rootScale));
                        hold.TargetFrame = renderFrame;
                        if(hold.Releasing && hold.Weight <= 0 && !(hold.NewArm == true && (armTrunk.Returning || MeetReturning(actor, side)))) hands[side] = null;   // (your body back up first, your other arm back down)
                        continue;
                    }
            }
            // (a hand resting on someone during a DPS: the rebuilt arm or none - never the old one, which can go through them.
            // The arm left as animated - DpsRestHands.cs)
            if(hold.DpsRest) {
                foreach(var index in Subtree(body, pose, ArmRoot(body, pose, side)))
                    if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
                if(local) Log.Warning($"[dps rest] the {SideName[side]} hand left off: the rebuilt arm didn't take it");
                hands[side] = null;
                continue;
            }
            if(!hold.Slap && !hold.Pat && def.Kind != ZoneKind.Hand && !fingering) {
                if(hold.SmoothFace == Vector3.Zero || hold.SmoothFingers == Vector3.Zero) { hold.SmoothFace = palmFace; hold.SmoothFingers = fingerWay; }
                else {
                    if(touch) {
                        var turnStep = 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * HandTurnEase);
                        hold.SmoothFace = SafeNormal(Vector3.Lerp(hold.SmoothFace, palmFace, turnStep), palmFace);
                        // (sliding: take the carried fingers back along the same turn to where the palm is so far.
                        // Laying them flat again, or easing them separately, twists them as the facing turns.)
                        hold.SmoothFingers = carried ? HandWay.Along(fingerWay, palmFace, hold.SmoothFace)
                            : HandWay.TurnToward(hold.SmoothFingers, fingerWay, hold.SmoothFace, turnStep, HandWay.TurnMost * Math.Clamp(dt, 0, 0.1f));
                    } else {
                        var turnStep = 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * handDemoTurnEase);
                        // (turned round to it - not a straight line between the two: for a way nearly opposite that passes through
                        // nothing, and the hand snapped)
                        hold.SmoothFace = TurnToward(hold.SmoothFace, palmFace, turnStep, hold.SmoothFingers);
                        hold.SmoothFingers = TurnToward(hold.SmoothFingers, fingerWay, turnStep, palmFace);
                    }
                }
                palmFace = hold.SmoothFace;
                fingerWay = SafeNormal(hold.SmoothFingers - palmFace * Vector3.Dot(hold.SmoothFingers, palmFace), fingerWay);
            }
            // both hands on the same spot: the one placed later rests on the back of the other - not sunk through it. Off
            // the skin by a hand's thickness where they meet, less as they come apart (none 8 cm off)
            Vector3? stackOn = null;
            if(!hold.Slap && !hold.Pat && def.Kind != ZoneKind.Hand && hands[1 - side] is { Releasing: false, Away: false, Slap: false } under &&
               under.Actor == hold.Actor && under.PlacedAt < hold.PlacedAt && under.TargetFrame >= renderFrame - 1 && palmFace != Vector3.Zero)
                stackOn = Vector3.Transform(under.TargetWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            // aimed so the hand as drawn (after Customize+'s sizes) lands there
            var undoes = Matrix4x4.Invert(handDelta, out var handUndo);
            // (what's done to a palm's spot from here on - the posed one's, and the ones the arm judges: the anchor's, a spot
            // it may be moved to, one it's asked to slide to - so what's judged is what the arm will be asked for)
            Vector3 PalmLater(Vector3 palm, Vector3 face) {
                if(stackOn is { } underAt) {
                    var apart = Vector3.Distance(underAt, palm);
                    const float stackWithin = 0.08f, handThick = 0.035f;
                    if(float.IsFinite(apart) && apart < stackWithin) {
                        var lift = 1f - apart / stackWithin;
                        palm -= face * (handThick * lift * lift * (3f - 2f * lift));
                    }
                }
                return undoes ? Vector3.Transform(palm, handUndo) : palm;
            }
            // a hand resting on the surface sits on it: tilted onto the skin round it (about the palm's middle, as the skin under
            // its palm's skin - the heel of the hand, the four finger bases - slopes), then lifted along its palm's outward till
            // none of those is inside it - it lies along the skin and bridges a hollow (the small of the back) instead of sinking
            // its heel or fingers into it (SkinSurfaceGame.cs SeatHand, eased; worked out from the hand as posed before this).
            // Every hand the arm judges for it is tilted and lifted as much, in its own frame and along its own facing: the
            // anchor's, a spot it's asked to slide to, one it may be moved to - so the judges still see the hand that's posed.
            // Not on the points (as before)
            var seated = contactOn && hold.SurfMesh != null && !hold.Slap && !hold.Pat && !grip && !looseGrip && !fingering && !met && def.Kind != ZoneKind.Hand;
            if(!seated) (hold.SeatLift, hold.SeatSlope, hold.SeatDepths) = (0, Vector2.Zero, null);
            else if(!handsCheapNow) SeatHand(hold, body, pose, side, palmTarget, palmFace, fingerWay, SafeNormal(-facePosed, -palmFace), handGrow, palmDepth, unit, rootScale.Y, dt);
            var (seatLift, seatSlope) = seated ? (hold.SeatLift, hold.SeatSlope) : (0f, Vector2.Zero);
            // (lifted along the facing it's given, not the tilted one)
            (Vector3 Palm, Vector3 Face, Vector3 Fingers) Seated(Vector3 palm, Vector3 face, Vector3 fingers) {
                HandSeat.Turned(face, fingers, seatSlope, out var faceTurned, out var fingersTurned);
                return (seatLift > 0 ? palm - SafeNormal(face, Vector3.Zero) * seatLift : palm, faceTurned, fingersTurned);
            }
            // (the posed hand: lifted along its facing as posed, not eased - as the judges' are along theirs)
            palmTarget = Seated(palmTarget, facePosed, fingerWay).Palm;
            (_, palmFace, fingerWay) = Seated(palmTarget, palmFace, fingerWay);
            (_, meantFace, meantFingers) = Seated(palmTarget, meantFace, meantFingers);
            // (the spot the arm judges: the anchor's own, gliding over to it - else where the palm's posed)
            var palmPosed = palmTarget;
            palmTarget = PalmLater(palmTarget, palmFace);
            var judgedPalm = judgePalm is { } anchorPalm && Seated(anchorPalm, judgeFace, judgeFingers) is var (anchorSeated, anchorFace, _) ? PalmLater(anchorSeated, anchorFace) : palmTarget;
            armRec?.Seat(hands, side, seated, palmPosed, palmTarget, judgedPalm, palmFace, fingerWay, meantFace, meantFingers, handDelta);
            // (a landing's check waits for an aim that's settled: blended in, the hand's Customize+ undo measured on a frame
            // posed so and holding still - on a hold's first frame it's not measured yet, while it blends in it's off by what
            // the blend leaves of Customize+'s turns. Measured: the arm's judging rose 0.5 from the first frame to the next)
            var undoShift = palmTarget - palmPosed;
            var aimSettled = !hold.Releasing && !hold.Away && SmoothStep(hold.Weight) >= 0.999f && (!cancelling || hold.HasWantedHand) &&
                hold.TargetFrame == renderFrame - 1 && float.IsFinite(hold.ReachUndoWas.X) && Vector3.Distance(undoShift, hold.ReachUndoWas) * rootScale.Y <= ReachSettleWithin;
            hold.ReachUndoWas = undoShift;
            fingerDelta = handDelta;
            if(undoes) {
                palmFace = SafeNormal(Vector3.TransformNormal(palmFace, handUndo), palmFace);
                fingerWay = SafeNormal(Vector3.TransformNormal(fingerWay, handUndo), fingerWay);
                if(fingering) {
                    fingerMiddleAt = Vector3.Transform(fingerMiddleAt, handUndo);
                    fingerLastAt = Vector3.Transform(fingerLastAt, handUndo);
                    fingerTipAt = Vector3.Transform(fingerTipAt, handUndo);
                    fingerIndexBeside = Vector3.TransformNormal(fingerIndexBeside, handUndo);
                }
            }
            float distance = 0, reach = 0;
            Vector3 newElbow = default, reached = default;
            Phase(ref phase, "set: 4 shoulder, elbow");
            // the shoulder helps a little: the collarbone turns toward where the hand is going (forward / in when
            // reaching across, down when reaching down...) - then the arm does the rest
            var collar = BoneIndex(body, pose, $"j_sako_{s}");
            if(collar >= 0 && config.ShoulderHelp > 0 && Read(pose, collar, out var collarAt, out _) && Read(pose, upper, out var shoulderAt, out _)) {
                // (down only a little: a collarbone hardly drops - reaching low, the arm does that, not the shoulder)
                var shoulderNowWay = SafeNormal(shoulderAt - collarAt, Vector3.UnitX);
                var shoulderGoWay = SafeNormal(palmTarget - collarAt, shoulderNowWay);
                if(shoulderGoWay.Y < shoulderNowWay.Y)
                    shoulderGoWay = SafeNormal(new Vector3(shoulderGoWay.X, shoulderNowWay.Y + (shoulderGoWay.Y - shoulderNowWay.Y) * ShoulderDrop, shoulderGoWay.Z), shoulderGoWay);
                var shoulderFull = FromTo(shoulderNowWay, shoulderGoWay);
                var shoulderWanted = Quaternion.Slerp(Quaternion.Identity, shoulderFull, config.ShoulderHelp);
                var shoulderAngle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(shoulderWanted.W), 0, 1));
                if(shoulderAngle > MaxShoulderTurn) shoulderWanted = Quaternion.Slerp(Quaternion.Identity, shoulderWanted, MaxShoulderTurn / shoulderAngle);
                // reaching up: the shoulder rises with the arm - as a real one does (the shoulder blade turning up), and the
                // game's own arms (the collarbone up to 47 degrees): nothing below about chest height, then a third of
                // the arm's rise past that, 40 degrees at most with the arm straight up
                var armWay = SafeNormal(palmTarget - shoulderAt, -bodyUp);
                var armRaised = MathF.Acos(Math.Clamp(Vector3.Dot(armWay, -bodyUp), -1f, 1f));   // (0: hanging down, 90: out level, 180: straight up)
                var rise = Math.Clamp((armRaised - ShoulderRiseFrom) / 3f, 0f, ShoulderRiseMost);
                var riseAxis = Vector3.Cross(shoulderNowWay, bodyUp);
                if(rise > 0.001f && riseAxis.LengthSquared() > 1e-6f)
                    shoulderWanted = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(riseAxis), rise) * shoulderWanted);
                hold.Shoulder = Quaternion.Normalize(Quaternion.Slerp(hold.Shoulder, shoulderWanted, 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * config.ElbowEase)));
                RotateSubtree(body, pose, collar, collarAt, hold.Shoulder, touched);
                armRec?.Collar(hands, side, collarAt, shoulderWanted, hold.Shoulder);
            }
            // (only the elbow's way round the body reads the torso: with that off - the default - it isn't made, but its
            // skin bones are still read here, as making it did - see ReadTorsoBones)
            var torsoOn = config.SnapToSkin && (config.AvoidBody ? BuildTorso(actor) : ReadTorsoBones(actor));
            // (someone else held - a hug, a hand on their back: their body too, for your arm to go round)
            // (the penis grip made for the arm: theirs too - reaching round from beside / behind them, the arm went
            // through their hip)
            // (fingering someone: round them too)
            var gripRound = (grip && AdaptiveGrip(hold) || fingering) && hold.Actor != actor;
            if(torsoOn && hold.Actor != actor && def.Kind != ZoneKind.Hand && (!grip || gripRound)) {
                if(config.AvoidBody) AddTorsoOf(hold.Actor, rootAt, rootTurn, rootScale);
                else ReadTorsoBonesOf(hold.Actor);
            }
            // holding hands: the elbow back and a little out, like an arm hanging relaxed (not wherever the walk / idle
            // animation had it - near straight, that can be forward, and the arm looks broken)
            if(def.Kind == ZoneKind.Hand && hold.MeetElbow is { } posedElbow) elbowWay = posedElbow;
            else if(def.Kind == ZoneKind.Hand) elbowWay = (side == 0 ? Vector3.UnitX : -Vector3.UnitX) * 0.35f - Vector3.UnitZ - Vector3.UnitY * 0.25f;
            // steady elbows: how your upper body is turned from its rest (the animation's lean / twist) - the elbow's way
            // is kept against that, so it goes with you as you lean, but an emote's arm swing doesn't drag it about
            var chestTurn = handsBodyTurn;   // (a body turned by a phone: the elbow's kept way turns with it - PhoneHands.cs)
            var chestBone = BoneIndex(body, pose, "j_sebo_c");
            // (a hand on your own body: always steady - its elbow where it was, turned with your chest. Taken from the
            // animation's elbow each frame it swayed back and forth with the idle's breathing, the hand not moving at all)
            // (not the plain holds whose elbow is swung below: kept steady there - fed its own last way back, it would drift)
            var steadyOn = config.SteadyElbows || (hold.Actor == actor && handDemoSteadyOwn && (!PlainSwingOn || grip || fingering || looseGrip));
            if(steadyOn && chestBone >= 0 && Read(pose, chestBone, out _, out var chestNow) && ReferenceModelTurn(pose, chestBone, out var chestRest))
                chestTurn = Quaternion.Normalize(chestNow * Quaternion.Inverse(chestRest));
            var lastPole = hold.ChestPole != Vector3.Zero ? Vector3.Transform(hold.ChestPole, chestTurn) : hold.Pole;
            // (on your own body: the elbow's way where it was, not the animation's elbow - once it has one)
            var ownSteady = steadyOn && hold.Actor == actor && def.Kind != ZoneKind.Hand && !hold.Slap && lastPole != Vector3.Zero;
            // natural arms (the penis grip, fingering, an ear / the tail / a lock of hair - NaturalArm.cs): the hand's turn
            // wanted, whatever the forearm does, and where the palm sits on the hand - the wrist's spot from the start
            // (fingering: the middle knuckle, not the palm)
            // (a lock held in front of you: the palm toward it took a wrist bent right back and the forearm rolled half round -
            // held at the forearm's limit on the wrong side of that, the palm went to the chest. Here the elbow swings out to
            // where the wrist can do it)
            var natural = grip || fingering || looseGrip ? NaturalArmRest(body, pose, side, upper, fore, hand) : null;
            var handGoal = Quaternion.Identity;
            Quaternion? looseFlipGoal = null;   // (...the hand with its fingers round it the other way)
            var palmOnHand = Vector3.Zero;
            if(natural != null) {
                ResetToReference(body, pose, hand, touched);
                if(PalmNormal(body, pose, side, out var restNormal, out var restFingers, out var restPalm) && Read(pose, hand, out var restWrist, out var restHand)) {
                    handGoal = Quaternion.Normalize(TurnFrame(restFingers, restNormal, fingerWay, palmFace) * restHand);
                    if(looseGrip) looseFlipGoal = Quaternion.Normalize(TurnFrame(restFingers, restNormal, -fingerWay, palmFace) * restHand);
                    palmOnHand = Vector3.Transform(fingering ? restFingers : restPalm - restWrist, Quaternion.Inverse(restHand));
                } else natural = null;
            }
            // any other hold: the same - the hand's turn as it'll end up, and where the palm sits on it, so the first round
            // already aims the wrist where the palm lands on the spot (aimed at the spot itself, the elbow's way was chosen
            // for a wrist a hand's length off)
            var priorFrame = preview ? 0 : renderFrame - 1;
            // (the turn wanted, never the one posed last frame: fed back, a hand that couldn't turn onto its spot moved the
            // next frame's aim, and that the hand's turn again - near its own shoulder the aim went round 17 deg a frame)
            if(hold.TargetFrame < priorFrame) {
                hold.Swing = default;
                hold.ReachOut = false;
                hold.ReachBackFor = 0;
            }
            // (only the holds whose elbow is swung below - a grip, holding hands: as before)
            var plainOffset = false;
            // (...and the hand turned some other way - as meant, not eased; on a spot it's asked to slide to)
            Vector3 restNormalAt = default, restFingersAt = default;
            var restHandAt = Quaternion.Identity;
            if(PlainSwingOn && natural == null && !fingering && !grip && def.Kind != ZoneKind.Hand) {
                ResetToReference(body, pose, hand, touched);
                if(PalmNormal(body, pose, side, out var plainNormal, out var plainFingers, out _) && Read(pose, hand, out var plainWrist, out var plainHand)) {
                    (restNormalAt, restFingersAt, restHandAt) = (plainNormal, plainFingers, plainHand);
                    handGoal = Quaternion.Normalize(TurnFrame(plainFingers, plainNormal, fingerWay, palmFace) * plainHand);
                    palmOnHand = Vector3.Transform(PalmCentre(body, pose, side, plainWrist) - plainWrist, Quaternion.Inverse(plainHand));
                    plainOffset = true;
                }
            }
            // (not posed so this frame - the setting off, not a grip, no arm to pose - or not posed last frame (a pair too far
            // off to pose, a hold parked for GPose): started fresh)
            if(natural == null || hold.TargetFrame < priorFrame) {
                hold.HasArmSwing = hold.HasNaturalTwist = false;
                hold.ArmGoal = hold.NaturalRoll = null;
                hold.ArmWay = 0;
                hold.NaturalAngles = null;
                hold.GripTopRoom = GripTopStart;
            }
            Phase(ref phase, "set: 5 arm solve");
            var probePoles = preview ? null : ArmPolesNow(side);   // (debug logging on: the elbow's way step by step - ArmJitter.cs)
            // a few rounds: bend the arm so the palm (not the wrist) lands on the spot, with the hand posed as it'll end up
            for(var round = 0; round < 3; round++) {
                Read(pose, upper, out shoulder, out _);
                Read(pose, fore, out var elbow, out _);
                Read(pose, hand, out var wrist, out _);
                // (fingering: the middle knuckle is what's put on the spot - the hand turned as far as the wrist goes, the
                // fingers then still start on the way in)
                // (a spot out of the arm's reach - ElbowSwing.cs: aimed once, by the hand's turn as wanted. Its palm can't get
                // there; aimed again by where it got to, the arm chased it from frame to frame while the hand let go)
                var calm = plainOffset && hold.ReachOut && hold.SwingFrame == renderFrame;
                var palmNow = round > 0 && !calm ? (fingering && Read(pose, BoneIndex(body, pose, $"j_naka_a_{s}"), out var knuckleNow, out _) ? knuckleNow : PalmCentre(body, pose, side, wrist))
                    : natural != null || plainOffset ? wrist + Vector3.Transform(palmOnHand, handGoal) : wrist;
                var wristTarget = palmTarget - (palmNow - wrist);
                float upperLength = Vector3.Distance(shoulder, elbow), foreLength = Vector3.Distance(elbow, wrist);
                var toTarget = wristTarget - shoulder;
                distance = toTarget.Length();
                reach = upperLength + foreLength;
                var dir = SafeNormal(toTarget, -Vector3.UnitY);
                if(!ArmRange(upperLength, foreLength, 0.999f, out var armNear, out var armFar)) break;   // (an arm read wrong - mid-redraw: left as the game has it)
                var d = Math.Clamp(distance, armNear, armFar);
                // keep the elbow on the side it bends now, a bit lower (steady, on your own body: where it was)
                Vector3 pole;
                if(ownSteady) pole = SafeNormal(lastPole - dir * Vector3.Dot(lastPole, dir), SafeNormal(Vector3.Cross(dir, Vector3.UnitX), -bodyUp));
                else {
                    pole = elbow - shoulder;
                    pole -= dir * Vector3.Dot(pole, dir);
                    pole -= bodyUp * config.ElbowDrop * MathF.Max(pole.Length(), 0.05f);
                    pole -= dir * Vector3.Dot(pole, dir);
                    pole = SafeNormal(pole, SafeNormal(Vector3.Cross(dir, Vector3.UnitX), -bodyUp));
                }
                // the example pose's elbow, where there is one
                if(elbowWay is { } way) pole = SafeNormal(way - dir * Vector3.Dot(way, dir), pole);
                if(round == 0 && probePoles != null) probePoles[0] = pole;
                // the example poses' elbows (ArmPoses.cs): a hand on someone else (hugging them, round their back, their
                // breasts from behind...) or reaching across yourself to your other side - the elbow out round the body
                // as posed there, by how near an example the reach is; your own same-side grips keep theirs (above)
                var acrossAt = InBodyFrame(wristTarget).X;
                var crossing = hold.Actor == actor && (side == 0 ? acrossAt < -0.02f : acrossAt > 0.02f);
                var byExamples = !grip && !looseGrip && !fingering && def.Kind != ZoneKind.Hand && (hold.Actor != actor || crossing);
                if(round == 0 && byExamples) {
                    var examplePole = Vector3.Transform(ArmExamplePole(OffBody(wristTarget - shoulder), side, hold.Actor == actor, out var sure), handsBodyTurn);
                    if(sure > 0 && examplePole != Vector3.Zero)
                        pole = SafeNormal(Vector3.Lerp(pole, SafeNormal(examplePole - dir * Vector3.Dot(examplePole, dir), pole), sure), pole);
                    if(probePoles != null) probePoles[1] = pole;
                }
                // the penis grip (and fingering): the elbow out to the side, a bit down and back (steady - not wherever the
                // animation had it)
                if(grip || fingering) {
                    var outSide = side == 0 ? Vector3.UnitX : -Vector3.UnitX;
                    var steady = Vector3.Transform(outSide * config.ElbowOut - Vector3.UnitY * config.ElbowDown - Vector3.UnitZ * config.ElbowBack, chestTurn);
                    pole = SafeNormal(steady - dir * Vector3.Dot(steady, dir), pole);
                    if(config.ElbowTurn != 0)
                        pole = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, config.ElbowTurn * MathF.PI / 180 * (side == 0 ? 1 : -1)));
                }
                // (your own back - the hand round behind your waist, on its own side: the elbow out and back, more the further
                // behind. Neither the example poses nor the way round the body took it there: it stayed out at the side and
                // the wrist bent sharply to get the hand round)
                if(!PlainSwingOn && round == 0 && hold.Actor == actor && !grip && !fingering && natural == null && def.Kind != ZoneKind.Hand) {
                    var inChest = Vector3.Transform(wristTarget - shoulder, Quaternion.Inverse(chestTurn));
                    var behind = SmoothStep(Math.Clamp((-inChest.Z - 0.03f) / 0.12f, 0f, 1f));
                    if(behind > 0f) {
                        var outSideBack = side == 0 ? Vector3.UnitX : -Vector3.UnitX;
                        var rear = Vector3.Transform(outSideBack * 0.75f - Vector3.UnitZ * 1f - Vector3.UnitY * 0.15f, chestTurn);
                        rear = SafeNormal(rear - dir * Vector3.Dot(rear, dir), pole);
                        pole = SafeNormal(Vector3.Lerp(pole, rear, behind * 0.85f), pole);
                    }
                }
                if(tune != null && tune[8] != 0) pole = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, tune[8] * MathF.PI / 180 * mirrorSide));
                // the wheel's correction: the elbow turned round the shoulder-to-hand line (mirrored for the left arm)
                if(hold.ElbowTwist != 0) pole = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, hold.ElbowTwist * MathF.PI / 180 * (side == 0 ? -1 : 1)));
                if(round == 0 && probePoles != null && (grip || fingering || tune != null || hold.ElbowTwist != 0)) probePoles[2] = pole;
                // round your body, not through it (your torso's skin)
                // (an elbow swung round by its owner - the wheel, a hand DPS's handle: left where they put it)
                if(round == 0 && torsoOn && config.AvoidBody && (grip || fingering) && hold.ElbowTwist == 0) {
                    pole = ClearPole(shoulder, shoulder + dir * d, upperLength, foreLength, dir, d, pole, lastPole, wide: gripRound);
                    if(probePoles != null) probePoles[3] = pole;
                }
                // the palm has to face the skin: with the elbow where it is, the forearm may come at the spot so that the
                // wrist would have to bend right back (the top of a breast from an elbow down at the waist: the forearm
                // points up, the palm has to face down) - past what a wrist does, the hand stops short, turned wrong. So
                // the elbow goes where the forearm can lie along the palm instead (out / up), as little moved as will do
                // (an ear / the tail / a lock of hair: as before - their natural arm swings it on from there)
                if(round == 0 && (natural != null || !PlainSwingOn) && !grip && !fingering && def.Kind != ZoneKind.Hand) {
                    pole = Vector3.Transform(PalmFriendlyPole(InBodyFrame(shoulder), OffBody(dir), d, upperLength, foreLength, InBodyFrame(wristTarget), OffBody(palmFace), OffBody(pole)), handsBodyTurn);
                    if(probePoles != null) probePoles[4] = pole;
                }
                // (the kept swing off: as it was before it - out of both bodies, yours and theirs: an arm round someone, not
                // through them, and across yourself, over your chest, not into it)
                if(!PlainSwingOn && round == 0 && torsoOn && config.AvoidBody && byExamples)
                    pole = ClearPole(shoulder, shoulder + dir * d, upperLength, foreLength, dir, d, pole, lastPole, wide: true);
                // the rest (a hand on the skin, breasts, butt): the elbow swung so the wrist can turn the hand onto the spot,
                // and out of both bodies - yours and theirs: an arm round someone, not through them, and across yourself, over
                // your chest, not into it. Kept from frame to frame, never hopping (ElbowSwing.cs)
                var swingKept = PlainSwingOn && round == 0 && natural == null && !grip && !fingering && def.Kind != ZoneKind.Hand;
                if(swingKept) {
                    Vector3 WristFor(Vector3 palmAt, Vector3 fingers, Vector3 face) =>
                        palmAt - Vector3.Transform(palmOnHand, Quaternion.Normalize(TurnFrame(restFingersAt, restNormalAt, fingers, face) * restHandAt));
                    // (judged on the anchor's own spot - gliding over to it, not where the palm's got to: judged there, a hand
                    // gliding back down from near its shoulder was out of reach on the way, and let go)
                    var meantWrist = plainOffset ? WristFor(judgedPalm, meantFingers, meantFace) : wristTarget;
                    var (outBefore, swingBefore, poleIn) = (hold.ReachOut, hold.Swing, pole);
                    pole = ElbowSwingFor(hold, actor, body, pose, side, upper, fore, shoulder, dir, d, distance, armNear, armFar, upperLength, foreLength, fingerWay, palmFace,
                        meantWrist, meantFingers, meantFace, pole, lastPole, chestTurn, torsoOn && config.AvoidBody, rootAt, rootTurn, rootScale, dt);
                    armRec?.Swing(hands, side, swingAsk, poleIn, pole, lastPole, chestTurn, wristTarget, meantWrist, meantFingers, meantFace, armNear, armFar, swingBefore, outBefore);
                    var judgedShort = plainOffset ? MathF.Max(0, armNear - Vector3.Distance(meantWrist, shoulder)) : 0;
                    // (dev, for the game checks: the frame's own judging of the anchor - its short term always, its Past only
                    // while DebugReach is read: one more reach test a frame)
                    (hold.JudgedScore, hold.JudgedShort, hold.JudgedNear) = (hold.ReachScore, judgedShort, armNear);
                    (hold.JudgedWrist, hold.JudgedFingers, hold.JudgedFace) = (ToWorld(meantWrist), Vector3.Transform(meantFingers, rootTurn), Vector3.Transform(meantFace, rootTurn));
                    hold.JudgedUndo = Vector3.Distance(judgedPalm, judgePalm is { } seatedFrom ? Seated(seatedFrom, judgeFace, judgeFingers).Palm : palmPosed) * rootScale.Y;
                    if(reachReadout && plainOffset && !handsCheapNow)
                        using(Time("hands: reach readout")) hold.JudgedPast = ArmReaching.Past(swingAsk, AimReach(meantWrist, meantFingers, meantFace, armNear, armFar, poleIn).Way);
                    // just landed on the surface, a little too near its own shoulder for the arm (the palm's spot was exact - the
                    // points' landing drifted off it): moved to the nearest spot round it the arm reaches - once a landing, kept
                    // till it lands again (SkinSurfaceGame.cs SurfaceReachGate / SurfaceReachPick). One judge: whether it's too
                    // near is this frame's own judging of the anchor (just above - what lets go of it too), on the first frame
                    // whose aim has settled; the spots round it are aimed in the landing section the frame after (as the anchor
                    // is) and judged here as it is - the same later changes to the palm (PalmLater), this frame's arm, the elbow's
                    // way the anchor was judged with
                    var reachCheck = hold.ReachMoveDue && config.SurfaceSkin && hold.SurfMesh != null;
                    var movedNow = false;
                    if(reachCheck) {
                        var frameNow = hold.ReachDueFrames++;
                        hold.ReachDueFor += Math.Clamp(dt, 0, 0.1f);
                        // (letting go: not judged, and the check closed at once - not moved while it fades, nor kept from letting
                        // go. Not so one let go of for now - out of reach: landing anew too near its shoulder it never comes back
                        // by itself, the very case the move is for - it's judged as before, once the wait is over)
                        var letting = hold.Releasing;
                        var judging = !letting && onSkin && plainOffset && !handsCheapNow && !hold.Slap && !hold.Pat && !hold.Test && !(kissWeight.TryGetValue(actor, out var kissNow) && kissNow > 0.01f);
                        if(hold.ReachSearchDue) {
                            hold.ReachSearchDue = false;
                            ArmReached ReachAt(Vector3 palm, Vector3 face, Vector3 fingers) {
                                (palm, face, fingers) = Seated(palm, face, fingers);
                                var fingersFlat = SafeNormal(fingers - face * Vector3.Dot(fingers, face), fingers);
                                return AimReach(WristFor(PalmLater(palm, face), fingersFlat, face), fingersFlat, face, armNear, armFar, poleIn);
                            }
                            if(judging && SurfaceReachPick(hold, def.Kind, rootScale.Y, frameNow, ReachAt, out var movedReach)) {
                                movedNow = true;
                                hold.ReachScore = movedReach.Score;
                            } else if(!judging) SurfaceReachDone(hold, FormattableString.Invariant($"not looked round (couldn't be judged), frame {frameNow}"));
                        } else if(judging && (aimSettled || hold.ReachDueFor >= ReachWaitMost))
                            hold.ReachSearchDue = SurfaceReachGate(hold, hold.ReachScore, judgedShort, rootScale.Y, frameNow, aimSettled);
                        else if(letting)
                            SurfaceReachDone(hold, FormattableString.Invariant($"not checked (letting go), frame {frameNow}"));
                        else if(hold.ReachDueFor >= ReachWaitMost)
                            SurfaceReachDone(hold, FormattableString.Invariant($"not checked (couldn't be judged in {ReachWaitMost:0.00} s), frame {frameNow}"));
                    }
                    // (from a landing until its check is done, and on the frame it moves: not out of the arm's reach - not let go of
                    // for that meanwhile, its elbow's way not held but followed as for a spot in reach)
                    // (only a spot the move could help: too near its shoulder, by about as much as it moves for. One out of
                    // reach for the shoulder's range or a body is let go of at once, as before - never gone for first)
                    if((reachCheck && hold.ReachMoveDue && judgedShort > 0 && judgedShort <= ReachMoveShort + 0.02f || movedNow) && hold.ReachOut) {
                        (hold.ReachOut, hold.Swing) = (false, swingBefore);
                        var step = ArmReaching.Follow(swingAsk, ref hold.Swing, poleIn, lastPole, chestTurn, hold.Weight, hold.Releasing || hold.Away, handsCheapNow, false, dt);
                        (hold.ElbowSwing, hold.ShoulderGuess, hold.ElbowSwingCost, hold.ElbowSwingParts) = (step.Off, step.Shoulder, step.Cost, step.Parts);
                        pole = step.Pole;
                    }
                    // a hand resting on the skin, asked to slide to another spot: only if the arm reaches it there - or no
                    // worse than where it is (the anchor's own, judged above). Dragged on past what the arm reaches, it stops
                    // at the last spot it could (before: it went on, and let go out there)
                    // (a pair's arm some way off, a hand read wrong: not judged - gone to)
                    // (on the surface: its palm with the same later changes as the anchor's; on the points as before it)
                    if(slideJudge) {
                        // (on the points not seated: as they are)
                        var (slidePalm, slideFaceAt, slideFingersAt) = Seated(slideTarget, slideFace, slideFingers);
                        if(hold.SurfMesh != null) slidePalm = PalmLater(slidePalm, slideFaceAt);
                        var there = plainOffset && !handsCheapNow ? AimReach(WristFor(slidePalm, slideFingersAt, slideFaceAt), slideFingersAt, slideFaceAt, armNear, armFar, pole).Score : 0;
                        var taken = there < ArmReaching.SlideUnder || there <= hold.ReachScore;
                        (hold.SlideThere, hold.SlideTaken) = (there, taken);
                        if(taken) { hold.ClickedVertex = slideVertex; hold.ClickedCloud = slideCloud; hold.ClickedHit = slideHit; hold.AnchorWheel = float.NaN; }
                    }
                    slideJudge = false;
                    if(probePoles != null) probePoles[5] = pole;
                } else if(round == 0) {
                    // (not swung here this frame - a grip, fingering: started afresh when it is again, from where its elbow is then)
                    hold.Swing = default;
                    hold.ReachOut = false;
                }
                // eased between frames, so the elbow never flips over (the swing above is already: eased again, the elbow lagged
                // where it was put, and the shoulder's range came out off from its estimate)
                if(round == 0) {
                    // (its owner swinging the elbow round - the wheel, a hand DPS's handle: straight there, not eased after the mouse)
                    var twistMoved = hold.ElbowTwist != hold.ElbowTwistSeen;
                    hold.ElbowTwistSeen = hold.ElbowTwist;
                    if(lastPole != Vector3.Zero && !swingKept && !twistMoved) pole = SafeNormal(Vector3.Lerp(lastPole, pole, 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * config.ElbowEase)), pole);
                    if(probePoles != null) probePoles[6] = pole;
                    hold.Pole = pole;
                    hold.ChestPole = Vector3.Transform(pole, Quaternion.Inverse(chestTurn));
                } else pole = hold.Pole;
                pole = SafeNormal(pole - dir * Vector3.Dot(pole, dir), pole);
                // natural arms: the elbow swung round from there, so the wrist can take the hand's turn (searched once a frame)
                if(natural != null) {
                    // (an ear / the tail / a lock of hair: which way round it the fingers go - whichever leaves the arm less
                    // outside its ranges, each with the elbow wherever suits it. On a hold's first frame; after, only while
                    // the arm's well outside them (twice a second at most), and only to a way clearly better - not to and fro)
                    if(round == 0 && looseFlipGoal is { } flipGoal && (!handsCheapNow || !hold.HasArmSwing) &&
                       (!hold.HasArmSwing || (hold.ArmBad > 10 && (DateTime.UtcNow - hold.LooseWeighedAt).TotalSeconds > 0.5))) {
                        hold.LooseWeighedAt = DateTime.UtcNow;
                        // (turned the other way round it, the hand puts its wrist somewhere else: the arm reaches for that)
                        var flipToWrist = palmTarget - Vector3.Transform(palmOnHand, flipGoal) - shoulder;
                        var flipDir = SafeNormal(flipToWrist, -Vector3.UnitY);
                        var flipD = Math.Clamp(flipToWrist.Length(), armNear, armFar);
                        var keepBad = ArmBadFor(pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal);
                        var flipBad = ArmBadFor(pose, side, natural, flipDir, flipD, upperLength, foreLength, pole, flipGoal);
                        // (only the hold's very first weighing takes the better by a hair: after a gap in the posing - its elbow
                        // and turn forgotten, nothing blending a turn-over - a near tie turned the palm right round in a frame)
                        var first = !hold.LooseWeighed;
                        hold.LooseWeighed = true;
                        if(flipBad + (first ? 0.5f : 10) < keepBad) {
                            hold.LooseFingers = -hold.LooseFingers;
                            fingerWay = -fingerWay;
                            hold.SmoothFingers = -hold.SmoothFingers;   // (eased on from the other way: not through nothing)
                            handGoal = flipGoal;
                            dir = flipDir;
                            d = flipD;
                            (keepBad, flipBad) = (flipBad, keepBad);
                            // (the hand's twist taken afresh; the elbow crosses over at its own pace (NaturalArm.Follow) and the
                            // hand's turn-over is blended - NaturalRoll / NaturalAngles kept)
                            hold.HasNaturalTwist = false;
                            hold.ArmGoal = null;
                            hold.ArmWay = 0;
                        }
                        hold.LooseKeepBad = keepBad;
                        hold.LooseFlipBad = flipBad;
                    }
                    // (a pair's arm some way off: no search - but a hold's first one always, its elbow not left at no swing)
                    if(round == 0 && (!handsCheapNow || !hold.HasArmSwing)) PickArmSwing(pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal, hold, dt, local);
                    pole = NaturalArm.Swung(pole, dir, hold.ArmSwing);
                    if(round == 0 && probePoles != null) probePoles[7] = pole;
                }
                var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * d), -1, 1);
                newElbow = shoulder + dir * upperLength * cos + pole * upperLength * MathF.Sqrt(1 - cos * cos);
                reached = shoulder + dir * d;
                armRec?.Round(hands, side, round, shoulder, elbow, wrist, palmNow, wristTarget, distance, d, dir, pole, newElbow, reached, upperLength, foreLength);
                if(natural != null) {
                    if(!PoseNaturalArm(body, pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal, hold, round == 2, dt, touched)) break;
                    continue;
                }
                RotateSubtree(body, pose, upper, shoulder, FromTo(elbow - shoulder, newElbow - shoulder), touched);
                // the upper arm rolled round its length so the elbow's inside faces where the forearm goes (a real
                // elbow only bends one way) - aiming alone would leave the animation's twist, bending it sideways
                AlignElbow(body, pose, upper, fore, shoulder, newElbow, reached, touched);
                Read(pose, fore, out var elbowNow, out _);
                Read(pose, hand, out var wristNow, out _);
                RotateSubtree(body, pose, fore, elbowNow, FromTo(wristNow - elbowNow, reached - elbowNow), touched);
                // the hand and fingers: the skeleton's rest pose (none of the animation's), then turned to face the part
                ResetToReference(body, pose, hand, touched);
                if(!PalmNormal(body, pose, side, out var normal, out var fingers, out _)) break;
                // one turn taking the hand's palm and fingers both where they go at once (two separate turns - the
                // palm first - flipped about when the palm had to turn right round: a hand that twitched)
                var turnHand = TurnFrame(fingers, normal, fingerWay, palmFace);
                Read(pose, hand, out wristNow, out _);
                // (the rounds before: the hand turned as far as the last round's arm will turn it - the wrist's limits too - so
                // where its palm lands is measured right; turned all the way, then held back at the last, the palm ended off the
                // spot and the elbow chased it)
                if(round < 2) { RotateSubtree(body, pose, hand, wristNow, LimitedHandTurn(elbowNow, wristNow, turnHand, hold), touched); continue; }
                // the last round: like a real arm - the hand's roll comes mostly from the forearm turning (shared out
                // along it: the forearm, its wrist helper, the hand), the wrist itself only bends so far; past what an
                // arm can do the hand stops short instead of snapping round
                WristLimited(body, pose, side, fore, hand, elbowNow, wristNow, turnHand, touched, hold);
            }
            Phase(ref phase, "set: 6 fingers, after");
            // the fingers curl toward the palm side; the thumb comes round a little less
            if(PalmNormal(body, pose, side, out var palmFacing, out _, out var palmAt)) {
                hold.IntendedPalm = ToWorld(palmAt);
                hold.TargetWorld = ToWorld(palmTarget);
                hold.TargetFrame = renderFrame;
                wrapHold = hold;
                // the shaft: the hand's shape for its thickness (Grip hand logic), then each finger and the thumb onto it
                if(grip && TableGrip(actor, body, pose, side, touched, 2f * tubeRadius, false, dt)) {
                    if((tubeOn || contactOn) && config.WrapFingers && !handsCheapNow) using(Time("hands: fingers wrap")) WrapFingers(body, pose, side, touched, hold);
                } else if(grip || looseGrip) GripFingersPose(body, pose, side, touched, 0);
                else if(fingering) {
                    FingeringHand(body, pose, side, fingerMiddleAt, fingerLastAt, fingerTipAt, fingerIndexBeside,
                        FingerKnuckleBend * MathF.PI / 180, FingerMiddleBend * MathF.PI / 180, FingerLastBend * MathF.PI / 180, touched);
                    // (where the hand is against her hips now: whatever moves her - or you - later this frame (a bob, a
                    // lean, a crouch), the hand's put back there after it: FingerFollow)
                    if(herPose != null && Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wristPosed, out var handPosed) && Root(hold.Actor, out var hipsRootAt, out var hipsRootTurn, out var hipsRootScale) &&
                       Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_kosi"), out var hipsModel, out var hipsModelTurn)) {
                        var hipsBack = Quaternion.Inverse(Quaternion.Normalize(hipsRootTurn * hipsModelTurn));
                        hold.FollowLocal = Vector3.Transform(ToWorld(wristPosed) - (hipsRootAt + Vector3.Transform(hipsModel * hipsRootScale, hipsRootTurn)), hipsBack);
                        hold.FollowRel = Quaternion.Normalize(hipsBack * Quaternion.Normalize(rootTurn * handPosed));
                        hold.FollowFrame = renderFrame;
                    }
                    // the middle fingertip as posed (and drawn): on her or not - her opening and the strokes go by it, not by
                    // where it was wanted (out of reach - the arm straight - it isn't on her: nothing happens)
                    if(FingerTip(body, pose, side, out var tipNow)) {
                        var tipDrawn = Vector3.Transform(tipNow, handDelta);
                        hold.FingerDepth = fingerDepth;
                        hold.FingerOff = Vector3.Distance(tipDrawn, fingerTipWanted) * rootScale.Y;
                        // (still reaching in, or off for now: what's drawn is blended back toward the arm as it was - not there yet)
                        hold.FingerIn = !hold.Away && hold.Weight >= 0.9f && hold.FingerOff <= FingerInWithin;
                        hold.FingerInFrame = renderFrame;
                        if(hold.FingerIn) hold.FingerInAt = clock.Elapsed.TotalSeconds;
                    }
                }
                else if(hold.Pat || hold.SlapArc) ExactHand(body, pose, side, side == 0 ? PatShapeLeft : PatShapeRight, touched);   // (tapping: the example's flat hand - a slap on the butt too)
                else if(def.Kind == ZoneKind.Hand) ExactHand(body, pose, side, hold.MeetShape ?? HoldShape(hold.MeetLead, side), touched);
                else if(def.Kind == ZoneKind.Skin) {
                    // resting on the skin: the area's hand shape (else the open hand), then each finger (and the thumb)
                    // curls until it lies on it
                    if(handDemoShapes && hold.ShapeNow is { } shape) ExactHand(body, pose, side, side == 0 ? shape.Left : shape.Right, touched);
                    if(contactOn && config.WrapFingers && !handsCheapNow) using(Time("hands: fingers wrap")) WrapFingers(body, pose, side, touched, hold);
                }
                else if(partGrip != null && PartShapeFor(def.Kind, hold.Actor != actor, hold.Actor != actor ? ApproachOf(actor, hold.Actor) : 0,
                            hold.Actor == actor && (def.Bone.EndsWith("_r", StringComparison.Ordinal) ? side == 0 : def.Bone.EndsWith("_l", StringComparison.Ordinal) && side == 1)) is { } partShape) {
                    // someone else's breasts / butt, or across yourself: the fitted hand (fingers and thumb on the skin),
                    // then curled onto it as it is now
                    ExactHand(body, pose, side, side == 0 ? partShape.Left : partShape.Right, touched);
                    if(contactOn && config.WrapFingers && !handsCheapNow) using(Time("hands: fingers wrap")) WrapFingers(body, pose, side, touched, hold);
                }
                else if(partGrip != null) {
                    PoseFingers(body, pose, side, touched, 0, partGrip.Joints);
                    if(tune != null) {
                        // touching the skin decides the fingers' curl then (extra curl would push them in)
                        if(!contactOn) foreach(var finger in Fingers)
                            Curl(body, pose, new[] { $"j_{finger}_a_{s}", $"j_{finger}_b_{s}", $"iv_{finger}_c_{s}" }, palmFacing, tune[6], touched);
                        Curl(body, pose, new[] { $"j_oya_a_{s}", $"j_oya_b_{s}" }, palmFacing, tune[7], touched);
                    }
                }
                else {
                    foreach(var finger in Fingers)
                        Curl(body, pose, new[] { $"j_{finger}_a_{s}", $"j_{finger}_b_{s}", $"iv_{finger}_c_{s}" }, palmFacing, config.FingerCurl, touched);
                    Curl(body, pose, new[] { $"j_oya_a_{s}", $"j_oya_b_{s}" }, palmFacing, config.ThumbCurl, touched);
                }
                // out of your arm's reach (they walked off): let go for now - the part springs back - and take hold again
                // once they're back in reach (a bit inside it: no flickering at the edge)
                // (and someone else round behind you - you turned away: the same)
                if(!preview && !hold.Test && reach > 0) {
                    var turnedAway = 0f;
                    var kissing = kissWeight.TryGetValue(actor, out var kissW) && kissW > 0.01f;
                    // (how far past what a shoulder does this reach takes it - let go of past it, taken again only well
                    // inside it: no flickering at the edge. Not holding hands - that's its own - nor leaning into a kiss)
                    // (a plain hold - its elbow swung, ElbowSwing.cs: by whether the arm can get to the spot at all, worked out
                    // there before posing, from the spot and the body alone - the shoulder, the wrist, the arm through a body,
                    // nearer than it folds. By the shoulder as posed, a hand on your own back let go and took hold again
                    // every two or three seconds: held, its elbow was somewhere else than let go. Not a slap or a tap)
                    var swung = hold.SwingFrame == renderFrame && !hold.Slap && !hold.Pat;
                    var noShoulderCheck = def.Kind == ZoneKind.Hand || kissing || swung;
                    var shoulderOver = noShoulderCheck ? 0f : JointOver(body, pose, "j_ude_a_" + s, JointLimitRoom);
                    var shoulderBack = noShoulderCheck ? 0f : JointOver(body, pose, "j_ude_a_" + s, JointLimitRoom - 10f);
                    var reachOff = swung && !kissing && hold.ReachOut;
                    hold.ReachBackFor = swung && hold.Away && hold.ReachScore < ArmReaching.BackUnder ? hold.ReachBackFor + Math.Clamp(dt, 0, 0.1f) : 0;
                    if(hold.Actor != actor && def.Kind != ZoneKind.Hand) {
                        // (from your chest, against the way your chest faces as animated - not the model's +Z: sat on a
                        // chair the body's turned round from that, and everyone in front of you read as behind)
                        var from = Vector3.Zero;
                        var ahead = new Vector2(0, 1);
                        var chestIx = BoneIndex(body, pose, "j_sebo_c");
                        if(chestIx >= 0 && Read(pose, chestIx, out var chestAt, out var chestTurnNow)) {
                            var f = Vector3.Transform(Vector3.UnitZ, Quaternion.Normalize(chestTurnNow * Quaternion.Inverse(RestTurn(pose, chestIx))));
                            if(f.X * f.X + f.Z * f.Z > 0.05f) ahead = Vector2.Normalize(new Vector2(f.X, f.Z));
                            from = chestAt;
                        }
                        var to = palmTarget - from;
                        // (someone's tail: to their hips, not the grip spot - let go, the tail springs back; taken again, it's
                        // pulled to the hand: the spot moved each time, and the hand let go and took it again every second)
                        // (only while they're still there: reading a gone character's skeletons crashed the game)
                        if(def.Kind == ZoneKind.Tail && ObjectAlive(hold.Actor) && Root(hold.Actor, out var tailOwnerAt, out var tailOwnerTurn, out var tailOwnerScale)) {
                            var hipsWorld = tailOwnerAt;
                            if(ModelPoint(hold.Actor, HandBody(hold.Actor), "j_kosi", out var tailHips)) hipsWorld += Vector3.Transform(tailHips * tailOwnerScale, tailOwnerTurn);
                            to = Vector3.Transform(hipsWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale - from;
                        }
                        var flat = new Vector2(to.X, to.Z);
                        if(flat.LengthSquared() > 1e-6f) turnedAway = MathF.Acos(Math.Clamp(Vector2.Dot(Vector2.Normalize(flat), ahead), -1, 1)) * 180 / MathF.PI;
                        // (someone's tail: behind you is where it's held, turned round to pull them along by it - LeadWalk.cs
                        // keeps them close enough for the distance. Only on that hand's own side of you (or about the middle),
                        // never across your back - or while you're pulling them by it)
                        if(def.Kind == ZoneKind.Tail) {
                            var lateral = Vector2.Dot(flat, new Vector2(ahead.Y, -ahead.X));   // (+: your left)
                            // (let go: taken again only once they're well over on that hand's side - not right at the edge)
                            var acrossMost = TailAcrossYou - (hold.Away ? TailAcrossBack : 0f);
                            if((side == 0 ? lateral > -acrossMost : lateral < acrossMost) || (local && tailLedNow.Contains(hold.Actor))) turnedAway = 0;
                        }
                    }
                    if(def.Kind == ZoneKind.Hand && hold.MeetOnBody) turnedAway = 0;
                    // (crouched or knelt to it - KissLegs.cs: the body's been turned and bowed to the spot, its chest faces the floor;
                    // which way that points says nothing of whether they're turned away)
                    if(kissStances.TryGetValue(actor, out var crouched) && crouched.W > 0.05f) turnedAway = 0;   // (an arm round them: behind them is where it goes)
                    // (an ear / the tail / a lock of hair: never for the shoulder's range either, let go or taken again - the
                    // elbow swings round to whichever side of it the hand can take it from, often the shoulder's edge, and it
                    // bends to meet the hand: only the distance (and turning away) lets go)
                    // (your own body - your head, your back: never for the shoulder's range either. It's always there to reach;
                    // at the range's edge the hand came off, dropped to your side and went back up, over and over)
                    var noShoulder = hold.Actor == actor || def.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair;
                    if(!hold.Away) {
                        // (and you on a mount: someone else's let go of while you ride - they're on the seat behind
                        // you, or gone till you get off)
                        // (both their hands: they come round to face you - out of reach for a moment meanwhile)
                        var letGo = def.Kind == ZoneKind.Hand && FacingPair(actor, hold.Actor) ? 0.8f : config.LetGoPast / 100f;
                        // (leaning in to a kiss: the lean comes after this in the frame - what's too far from the shoulder
                        // standing up is in reach once leant; the kiss puts the hand on it)
                        // (fingering yourself: never let go for the shoulder's range - only for the distance; reaching down
                        // to yourself it's at its edge, and the hand came off and back every second or two)
                        var shoulderOff = shoulderOver > 0f && !noShoulder;
                        var tooFar = distance > reach * (1 + letGo) && !kissing;
                        var riding = local && hold.Actor != actor && SelfRiding();
                        var off = tooFar || turnedAway > config.FaceAwayAngle || shoulderOff || reachOff || riding;
                        // (on the way down to it - the legs are still taking the body there: not let go of meanwhile)
                        if(crouched != null && crouched.KissedFrame == renderFrame && crouched.To.Ok && crouched.To.Miss < 0.05f && turnedAway <= config.FaceAwayAngle) off = false;
                        hold.FarFor = off ? hold.FarFor + Math.Clamp(dt, 0, 0.1f) : 0;
                        // (a spot the arm can't get to, and the hand hardly on its way yet - or well out of reach: at once, the
                        // arm never goes for it)
                        if(hold.FarFor > 0.3f || (off && reachOff && (hold.Weight < 0.5f || hold.ReachScore > ArmReaching.FarOut))) {
                            hold.Away = true;
                            hold.ReachBackFor = 0;
                            hold.AwayWhy = FormattableString.Invariant($"{(tooFar ? $"too far ({distance:0.00} of {reach * (1 + letGo):0.00}) " : "")}{(turnedAway > config.FaceAwayAngle ? $"turned away {turnedAway:0}° " : "")}{(shoulderOff ? $"shoulder {shoulderOver:0}° past " : "")}{(reachOff ? $"out of the arm's reach ({hold.ReachScore:0.00}: {hold.ReachWhy}) " : "")}{(riding ? "riding " : "")}").TrimEnd();
                            if(!hold.Finger) LetPartGoForNow(hold);   // (fingering: no part pulled to let go of)
                            if(local) Log.Warning(FormattableString.Invariant($"[hands] let go for now (side {side}): distance {distance:0.000} reach {reach:0.000} (past by {letGo:0.00}), turned away {turnedAway:0}° (most {config.FaceAwayAngle:0}), shoulder past its range by {shoulderOver:0}°, arm's reach {(swung ? hold.ReachScore : 0):0.00}{(reachOff ? $" ({hold.ReachWhy})" : "")}, riding {SelfRiding()}, self {hold.Actor == actor}, target {palmTarget}"));
                        }
                    } else if((distance < reach * (1 + config.LetGoPast / 100f - 0.13f) || kissing) && turnedAway < config.FaceAwayAngle - 10 && (shoulderBack <= 0f || noShoulder) &&
                        (!swung || kissing || hold.ReachBackFor > 0.2f) && !(local && hold.Actor != actor && SelfRiding())) {
                        // (a plain hold: only once the spot's been well back in the arm's reach a moment - not at its edge)
                        hold.Away = false; hold.FarFor = 0;
                        // (and the arm all the way back at the animation's: its elbow's way picked afresh)
                        if(swung && hold.Weight < 0.05f) hold.Swing = default;
                        if(!hold.Finger) TakePartAgain(hold);
                    }
                }
                // (an ear / the tail / a lock of hair, for reading a test back: twice a second a hand - how the hand's turned
                // against how it was wanted (palm 1: as wanted, -1: turned right round), the arm, and why it's off if it is)
                if(!preview && looseGrip && LoggingOn && (DateTime.UtcNow - hold.LooseLogAt).TotalSeconds >= 0.5) {
                    hold.LooseLogAt = DateTime.UtcNow;
                    var palmAs = Vector3.Dot(SafeNormal(palmFacing, Vector3.UnitZ), SafeNormal(palmFace, Vector3.UnitZ));
                    var armNote = natural != null
                        ? FormattableString.Invariant($"twist wanted {hold.NaturalTwist:0}°, forearm roll {hold.NaturalRoll ?? 0:0}°, wrist {hold.NaturalAngles?.X ?? 0:0}/{hold.NaturalAngles?.Y ?? 0:0}/{hold.NaturalAngles?.Z ?? 0:0}°, arm {hold.ArmBad:0}° past its ranges, elbow swung {hold.ArmSwing:0}°")
                        : FormattableString.Invariant($"forearm roll {hold.Roll * 180 / MathF.PI:0}° (most {MaxForearmRoll * 180 / MathF.PI:0}), wrist bend wanted {hold.WristBend * 180 / MathF.PI:0}° (most {MaxWristBend * 180 / MathF.PI:0})");
                    Log.Warning(FormattableString.Invariant($"[hands] loose: {(local ? "your" : "a pair's")} {(side == 0 ? "left" : "right")} hand on {(hold.Actor == actor ? "own" : "their")} {def.Name}{(hold.HairLock != null ? $" ({hold.HairLock})" : "")} at {hold.GripT:0.00}, fingers {(hold.LooseFingers >= 0 ? "+" : "-")} (arm past its ranges {hold.LooseKeepBad:0}° that way, {hold.LooseFlipBad:0}° the other), palm as wanted {palmAs:0.00}, {armNote}, distance {distance:0.00} of {reach:0.00}{(hold.Away ? $", away: {hold.AwayWhy}" : "")}"));
                }
                if(local) handDebug[side] = new HandDebug {
                    Valid = true, Shoulder = ToWorld(shoulder), Elbow = ToWorld(newElbow), Wrist = ToWorld(reached),
                    Target = ToWorld(palmTarget), Surface = ToWorld(surface), PalmCentre = ToWorld(palmAt),
                    PalmNormal = Vector3.Normalize(Vector3.Transform(palmFacing, rootTurn)),
                    Reach = reach * rootScale.Y, Distance = distance * rootScale.Y, InReach = distance <= reach,
                    Tube = tubeOn, TubeAt = ToWorld(tubeAt), TubeDir = Vector3.Normalize(Vector3.Transform(tubeDir, rootTurn)),
                    TubeRadius = tubeRadius * rootScale.Y,
                    SkinInfo = !config.SnapToSkin ? string.Empty : onSkin
                        ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                            $"skin: {(grip ? $"shaft {tubeRadius * rootScale.Y * 200:0.0} cm thick here" : $"{contactAt.Count} skin pts round the hand")}, palm skin {(measuredDepth > 0 ? $"{measuredDepth * rootScale.Y * 100:0.0} cm deep" : "unknown")}, Customize+ moves your hand {Vector3.Distance(palmAt, Vector3.Transform(palmAt, handDelta)) * rootScale.Y * 100:0.0} cm")
                        : "skin: not on it (not read yet / none near)",
                    ContactPoints = DebugPoints(contactAt, 150, ToWorld),
                    HandPoints = HandSkin(body, pose, actor, side, null, handPoints) > 0 ? DebugPoints(handPoints, 150, ToWorld) : null,
                    DrawnHand = CaptureHand(handPoints, handDelta, ToWorld),
                    TubeNote = tubeOn ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"tube {tubeRadius * rootScale.Y * 200:0.0} cm thick = {(MeasuredRadius(hold.Actor) > 0 ? $"measured {MeasuredRadius(hold.Actor) * 200:0.0} x fit {config.PenisFit:0.00}" : $"setting {config.PenisRadius * 200:0.0}")} x scale {hold.ShaftScale:0.00}{(tubeSlope != 0 ? $" - by its rings here, tapering {tubeSlope:0.00}" : string.Empty)}") +
                        (MeasuredRadius(hold.Actor) > 0 ? string.Empty : $"\n{(measuring.ContainsKey(hold.Actor) ? "measuring..." : measureNote)}") : string.Empty,
                };
            }
            if(preview) {
                if(touched.Contains(hand)) {
                    using var capture = Time("preview: mesh capture");
                    CaptureGhostHand(previewMesh!, body, pose, side, rootAt, rootTurn, rootScale, handDelta, cancelling);
                }
                wrapHold = null;
                tubeOn = contactOn = false;
                continue;
            }
            // blend in / out: between the animation's arm and ours
            // (a slap's swing speeds up into the hit - eased in, not out)
            var w = hold.Slap && !hold.SlapHit ? hold.Weight : SmoothStep(hold.Weight);
            if(w < 0.999f) BlendArm(pose, Subtree(body, pose, ArmTop(body, pose, side, upper)), blendFrom, touched, w);
            if(probePoles != null)
                ArmProbe(actor, side, hold, body, pose, rootAt, rootTurn, rootScale, palmTarget, palmFace, distance, reach, natural != null,
                    $"{(hold.Actor == actor ? "own" : NameOf(hold.Actor))} {def.Name}{(grip ? " grip" : looseGrip ? " loose" : fingering ? " fingering" : met ? " holding" : partGrip != null ? " part" : touch ? " touch" : "")}" +
                    $"{(onSkin ? " on skin" : "")}{(natural != null ? " natural" : "")}{(ownSteady ? " steady" : "")}{(config.AvoidBody ? " avoid" : "")}", probePoles);
            // Customize+'s own turns on the arm bones (carried down to the hand and fingers) undone, so the arm is
            // drawn just as posed here. After the blend - so what's measured next frame (the hand as wanted against as
            // drawn) is the arm as it really is - and blended in / out with it: letting go, its turns come back
            // smoothly instead of all at once when the hand's gone
            // (the wrapping is this hand's only: left set, the next fingers posed anywhere - a leash fist, a phone, someone
            // else's hand - wrapped onto THIS hand's skin with THIS hand's curls, and the two took turns: every posed
            // finger shook)
            wrapHold = null;
            tubeOn = contactOn = false;
            if(cancelling) {
                var tree = Subtree(body, pose, upper);
                hkQsTransformf[]? plain = null;
                if(w < 0.999f) {
                    plain = new hkQsTransformf[tree.Length];
                    for(var k = 0; k < tree.Length; k++) {
                        var bone = BoneAt(pose, tree[k], hkaPose.PropagateOrNot.DontPropagate);
                        if(bone != null) plain[k] = *bone;
                    }
                }
                hold.HasWantedHand = CancelAfterUs(BodyFor(actor), body, pose, upper, hand, out hold.WantedHand);
                if(plain != null)
                    for(var k = 0; k < tree.Length; k++) {
                        var bone = BoneAt(pose, tree[k], hkaPose.PropagateOrNot.DontPropagate);
                        if(bone == null) continue;
                        *bone = Blend(plain[k], *bone, w);
                    }
                // (fingering: where the wrist is against her hips taken again - as set now, Customize+'s turns undone. Taken
                // before that, putting the hand back on her hips later undid the undoing: the hand drawn a clavicle's
                // stretch off - and past 30 cm left as it was, so it flicked between the two)
                if(hold.Finger && hold.FollowFrame == renderFrame) FingerFollowNote(hold, body, pose, side, rootAt, rootTurn, rootScale);
            }
            armRec?.Written(hands, side, w, cancelling, natural != null, grip, fingering, touch);
            if(strokeChain >= 0 && !hold.Releasing && !hold.Away && w > .01f && hold.Actor != dpsPropHandActor &&
               Read(pose, hand, out var wristAt, out var wristTurn))
                strokeLinks.Add(new StrokeLink(hold, actor, side, hold.Actor, strokeChain, strokeT, strokePoint, strokeDir,
                    ToWorld(wristAt), Quaternion.Normalize(rootTurn * wristTurn), w));
            if(hold.Releasing && hold.Weight <= 0) {
                hands[side] = null;
                if(hold.Zone == HairZone) ForgetHairIfFree(hold.Actor);
            }
        }
        if(metBack is { } goesBack) MeetDrawn(actor, body, pose, metArm, goesBack, touched);
        PhaseEnd(ref phase);
        if(!ReferenceEquals(blendFrom, starts)) HandBack(blendFrom);
        if(preview) { HandBack(starts); HandBack(touched); return; }
        // remember what was written on top of what, so a frozen pose doesn't stack it
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            // (crouched before us: the game's pose under both - the crouch's record kept where we didn't change it)
            var under = crouchBases != null && crouchBases.TryGetValue(index, out var crouchBase) ? crouchBase : start;
            if(touched.Contains(index)) body.Last[index] = new Written { Valid = true, Base = under, Result = *bone };
            else if(!afterKiss && crouchedNow?.Contains(index) != true && !Lowered(actor, index)) body.Last.Remove(index);
        }
        // (what the hands posed this frame: the leash's bends and the phone, later in the frame, carry on from it - they
        // used to put the whole upper body back as the game had it first, wiping a grab with the other hand)
        if(!handsPosedNow.TryGetValue(actor, out var posedNow)) handsPosedNow[actor] = posedNow = new HashSet<int>();
        posedNow.UnionWith(touched);
        HandBack(starts);
        HandBack(touched);
        if(!followed.Contains(actor)) followed.Add(actor);
        foreach(var h in hands) if(h != null && !followed.Contains(h.Actor)) followed.Add(h.Actor);
    }

    private readonly Dictionary<nint, HashSet<int>> handsPosedNow = new();

    private bool HandsPosed(nint actor, int index) => handsPosedNow.TryGetValue(actor, out var set) && set.Contains(index);

    /// <summary>(Later in the frame than the hands) a bone's start: as the hands left it if they posed it this frame,
    /// else put back as the game had it.</summary>
    private hkQsTransformf StartAfterHands(Body body, nint actor, int index, hkQsTransformf current) =>
        HandsPosed(actor, index) ? current : StartLowered(body, actor, index, current);

    /// <summary>(Later in the frame than the hands) what was written on top of what: a bone the hands posed keeps the
    /// game's pose under it as the hands had it.</summary>
    private void RememberAfterHands(Body body, nint actor, int index, hkQsTransformf start, hkQsTransformf result, bool touched) {
        if(HandsPosed(actor, index)) {
            if(touched && body.Last.TryGetValue(index, out var handsHad) && handsHad.Valid)
                body.Last[index] = new Written { Valid = true, Base = handsHad.Base, Result = result };
            return;
        }
        RememberLowered(body, actor, index, start, result, touched);
    }

    /// <summary>Where an arm's posed from: the collarbone (it's turned toward a far reach), else the upper arm.</summary>
    private unsafe int ArmTop(Body body, hkaPose* pose, int side, int upper) {
        var collar = BoneIndex(body, pose, $"j_sako_{SideName[side]}");
        return collar >= 0 ? collar : upper;
    }

    private nint[] deltaActors = Array.Empty<nint>();

    /// <summary>Your hand's skin points as they end up drawn: our pose (fingers wrapped) with Customize+'s change on top.</summary>
    private static Vector3[]? CaptureHand(List<Vector3> points, Matrix4x4 delta, Func<Vector3, Vector3> toWorld) {
        if(points.Count == 0) return null;
        var result = new Vector3[points.Count];
        for(var i = 0; i < points.Count; i++) result[i] = toWorld(Vector3.Transform(points[i], delta));
        return result;
    }

    private static Vector3[] DebugPoints(List<Vector3> points, int most, Func<Vector3, Vector3> toWorld) {
        var step = Math.Max(1, points.Count / most);
        var result = new List<Vector3>();
        for(var i = 0; i < points.Count; i += step) result.Add(toWorld(points[i]));
        return result.ToArray();
    }

    private unsafe Vector3 PalmCentre(Body body, hkaPose* pose, int side, Vector3 wrist) =>
        Read(pose, BoneIndex(body, pose, $"j_naka_a_{SideName[side]}"), out var middle, out _) ? Vector3.Lerp(wrist, middle, 0.6f) : wrist;

    /// <summary>Blends an arm (its bones parent first) between the animation's and ours, joint by joint: each bone's turn
    /// and offset against its parent blended, then carried down the blended parent. Bone by bone in model space (as it
    /// was), every bone took its own straight line - the arm coming back from a reach fell out of joint on the way: bones
    /// pulled apart and squashed together, their turns not matching where they were, the skin warped.</summary>
    private static unsafe void BlendArm(hkaPose* pose, int[] tree, Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float w) {
        var parents = pose->Skeleton->ParentIndices;
        var ours = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) ours[index] = *bone;
        }
        var done = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            if(!ours.TryGetValue(index, out var to)) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var from = blendFrom.TryGetValue(index, out var f) ? f : to;
            var parent = index < parents.Length ? parents[index] : -1;
            hkQsTransformf result;
            if(parent >= 0 && done.TryGetValue(parent, out var parentNow) && ours.TryGetValue(parent, out var parentOurs)) {
                var parentFrom = blendFrom.TryGetValue(parent, out var pf) ? pf : parentOurs;
                // (its place and turn against its parent: in the animation's arm, and in ours)
                static (Vector3 At, Quaternion Turn) Against(hkQsTransformf p, hkQsTransformf c) {
                    var undo = Quaternion.Inverse(Quaternion.Normalize(TurnOf(p)));
                    return (Vector3.Transform(ToVector(c.Translation) - ToVector(p.Translation), undo), Quaternion.Normalize(undo * TurnOf(c)));
                }
                var (fromAt, fromTurn) = Against(parentFrom, from);
                var (toAt, toTurn) = Against(parentOurs, to);
                if(!touched.Contains(index)) { fromAt = toAt; fromTurn = toTurn; }   // (not ours: it just rides along)
                var at = Vector3.Lerp(fromAt, toAt, w);
                var turn = Quaternion.Slerp(fromTurn, toTurn, w);
                var parentTurn = Quaternion.Normalize(TurnOf(parentNow));
                result = to;
                var modelAt = ToVector(parentNow.Translation) + Vector3.Transform(at, parentTurn);
                var modelTurn = Quaternion.Normalize(parentTurn * turn);
                var scale = Vector3.Lerp(ToVector(from.Scale), ToVector(to.Scale), w);
                result.Translation.X = modelAt.X; result.Translation.Y = modelAt.Y; result.Translation.Z = modelAt.Z;
                result.Rotation.X = modelTurn.X; result.Rotation.Y = modelTurn.Y; result.Rotation.Z = modelTurn.Z; result.Rotation.W = modelTurn.W;
                result.Scale.X = scale.X; result.Scale.Y = scale.Y; result.Scale.Z = scale.Z;
            } else result = touched.Contains(index) ? Blend(from, to, w) : to;
            if(!float.IsFinite(result.Translation.X) || !float.IsFinite(result.Rotation.W)) result = Blend(from, to, w);
            *bone = result;
            done[index] = result;
        }
    }

    private static hkQsTransformf Blend(hkQsTransformf a, hkQsTransformf b, float t) {
        var result = b;
        var at = Vector3.Lerp(ToVector(a.Translation), ToVector(b.Translation), t);
        var turn = Quaternion.Slerp(new Quaternion(a.Rotation.X, a.Rotation.Y, a.Rotation.Z, a.Rotation.W),
            new Quaternion(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W), t);
        var scale = Vector3.Lerp(ToVector(a.Scale), ToVector(b.Scale), t);
        result.Translation.X = at.X; result.Translation.Y = at.Y; result.Translation.Z = at.Z;
        result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
        result.Scale.X = scale.X; result.Scale.Y = scale.Y; result.Scale.Z = scale.Z;
        return result;
    }

    /// <summary>Bends a finger: each joint turns toward the palm side by <paramref name="degrees"/>, carrying the rest.</summary>
    private static unsafe void Curl(Body body, hkaPose* pose, string[] joints, Vector3 palmNormal, float degrees, HashSet<int> touched) {
        if(MathF.Abs(degrees) < 0.01f) return;
        var lastDir = Vector3.Zero;
        for(var j = 0; j < joints.Length; j++) {
            var index = BoneIndex(body, pose, joints[j]);
            if(!Read(pose, index, out var at, out _)) break;
            // which way this joint points: toward the next one (the last joint: the way the one before pointed)
            var dir = j + 1 < joints.Length && Read(pose, BoneIndex(body, pose, joints[j + 1]), out var next, out _) ? next - at : lastDir;
            if(dir.LengthSquared() < 1e-10f) break;
            lastDir = dir;
            var axis = Vector3.Cross(dir, palmNormal);
            if(axis.LengthSquared() < 1e-10f) continue;
            RotateSubtree(body, pose, index, at, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180), touched);
        }
    }

    private static float SmoothStep(float x) => x * x * (3 - 2 * x);

    /// <summary>Test mode: the arm, the target and the palm's facing drawn over the game.</summary>
    private void DrawHandDebug() {
        DrawLeadDebug();
        DrawLeashSpots();
        if(!config.HandDebug) return;
        var draw = ImGui.GetForegroundDrawList();
        uint bone = ImGui.GetColorU32(new Vector4(0.4f, 0.9f, 1f, 1f)), target = ImGui.GetColorU32(new Vector4(1f, 0.85f, 0.3f, 1f));
        uint palm = ImGui.GetColorU32(new Vector4(1f, 0.4f, 0.7f, 1f)), far = ImGui.GetColorU32(new Vector4(1f, 0.3f, 0.3f, 1f));
        for(var side = 0; side < 2; side++) {
            var d = handDebug[side];
            if(!d.Valid) continue;
            if(GameGui.WorldToScreen(d.Shoulder, out var s) && GameGui.WorldToScreen(d.Elbow, out var e) && GameGui.WorldToScreen(d.Wrist, out var w)) {
                draw.AddLine(s, e, d.InReach ? bone : far, 2f);
                draw.AddLine(e, w, d.InReach ? bone : far, 2f);
                draw.AddCircleFilled(s, 4, bone);
                draw.AddCircleFilled(e, 4, bone);
                draw.AddCircleFilled(w, 4, bone);
                draw.AddText(s + new Vector2(6, -6), d.InReach ? bone : far,
                    $"{(side == 0 ? "L" : "R")} hand: {d.Distance:0.00} / {d.Reach:0.00} m{(d.InReach ? "" : "  TOO FAR")}");
            }
            if(GameGui.WorldToScreen(d.Surface, out var surface)) draw.AddCircle(surface, 5, target, 12, 2f);
            if(GameGui.WorldToScreen(d.Target, out var t)) {
                draw.AddLine(t - new Vector2(6, 0), t + new Vector2(6, 0), target, 2f);
                draw.AddLine(t - new Vector2(0, 6), t + new Vector2(0, 6), target, 2f);
            }
            if(d.Tube && GameGui.WorldToScreen(d.TubeAt, out var tubeLabel))
                draw.AddText(tubeLabel + new Vector2(12, 12), target, d.TubeNote);
            if(d.Tube) {
                // the tube: three rings along it
                var side1 = SafeNormal(Vector3.Cross(d.TubeDir, Vector3.UnitY), Vector3.UnitX);
                var side2 = Vector3.Cross(d.TubeDir, side1);
                for(var ring = -1; ring <= 1; ring++) {
                    var centre = d.TubeAt + d.TubeDir * ring * 0.04f;
                    Vector2? last = null;
                    for(var k = 0; k <= 16; k++) {
                        var a = k / 16f * MathF.Tau;
                        if(!GameGui.WorldToScreen(centre + (side1 * MathF.Cos(a) + side2 * MathF.Sin(a)) * d.TubeRadius, out var q)) { last = null; continue; }
                        if(last is { } l) draw.AddLine(l, q, target, 1.5f);
                        last = q;
                    }
                }
            }
            // the part's skin near the hand (gold) and the hand's own skin (white)
            uint dotPart = ImGui.GetColorU32(new Vector4(1f, 0.85f, 0.3f, 0.8f)), dotHand = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.9f));
            if(d.ContactPoints != null) foreach(var q in d.ContactPoints) if(GameGui.WorldToScreen(q, out var sq)) draw.AddCircleFilled(sq, 1.5f, dotPart);
            if(d.HandPoints != null) foreach(var q in d.HandPoints) if(GameGui.WorldToScreen(q, out var sq)) draw.AddCircleFilled(sq, 1.5f, dotHand);
            if(!string.IsNullOrEmpty(d.SkinInfo) && GameGui.WorldToScreen(d.Target, out var info)) draw.AddText(info + new Vector2(12, -24), target, d.SkinInfo);
            if(GameGui.WorldToScreen(d.PalmCentre, out var p) && GameGui.WorldToScreen(d.PalmCentre + d.PalmNormal * 0.08f, out var tip)) {
                draw.AddCircleFilled(p, 3, palm);
                draw.AddLine(p, tip, palm, 2f);
            }
        }
    }
}
