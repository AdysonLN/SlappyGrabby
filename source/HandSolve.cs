using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>One character's hands while they're posed (ApplyHandSet): whose, on which pose, and what the body was made ready with. There's
/// one for all real hands, as a set is through before the next begins, and one for the ghost. Everything in it is given anew for each.</summary>
internal sealed unsafe class HandSet {
    public nint Actor;
    public HandSlots Hands = null!;
    public bool Local, Cheap, Preview;   // (yours - a pair's some way off, without the fine work - the ghost's)
    public bool AfterKiss, PlainOnly;    // (when: on the bodies a kiss, a mouth or a phone has posed already - how: none of the arms that are worked out whole, a phone has the body)
    public GhostMesh? Mesh;                  // (the ghost's)
    public float Dt;
    public PoseView Pose;
    public Body Body = null!;
    public Vector3 RootAt, RootScale;
    public Quaternion RootTurn;
    public HashSet<int> Touched = null!;                      // (the bones posed)
    public Dictionary<int, hkQsTransformf> Starts = null!;    // (the arms' bones as they were taken up)
    public Dictionary<int, hkQsTransformf> BlendFrom = null!; // (what a hand blends in from / out to: Starts, or the arm as the body has it by then)
    public HashSet<int>? CrouchedNow;                         // (what a crouch posed just before)
    public Dictionary<int, hkQsTransformf>? CrouchBases;      // (the game's pose under what was posed before the hands)
    public Vector3 BodyUp;
    public int SlapTurns;                                     // (the side whose slap the body turns with, -1: none)
    public int MetArm;                                        // (the arm coming to meet the hand on it, -1: none)
    public MeetBack? MetBack;

    /// <summary>A point of their model in the world.</summary>
    public Vector3 ToWorld(Vector3 model) => RootAt + Vector3.Transform(model * RootScale, RootTurn);
}

/// <summary>A shaft, an ear, a tail or a lock of hair as the hand round it takes it, in the hand's owner's model space.</summary>
/// <param name="Radius">Its thickness at <paramref name="At"/>.</param>
internal readonly record struct Tube(Vector3 At, Vector3 Dir, float Radius) {
    /// <summary>A measured shaft (MeasuredShaftAt): how much thicker it gets toward its tip, m a metre, and how much thinner and thicker than
    /// Radius it is anywhere: the taper goes no further.</summary>
    public float Slope { get; init; }
    public float Below { get; init; }
    public float Above { get; init; }

    // The fingers can reach past the measured rings. The taper stops there, the surface goes on.
    public Ape.Posing.AxialSurface Surface => new(At, Dir, Radius, Slope, Below, Above, float.NegativeInfinity, float.PositiveInfinity) { MinimumRadius = 0.002f };
}

/// <summary>One hand of a set on its way onto what it holds: what one part of the work finds out and a later one needs. All in its owner's
/// model space. Emptied before each hand, but for the skin round it.</summary>
internal sealed unsafe class HandSolve(HandSet set) {
    /// <summary>The left and the right hand of one set.</summary>
    public static HandSolve[] Both() { var set = new HandSet(); return [new(set), new(set)]; }

    public readonly HandSet Set = set;
    public readonly Contact Contact = new();   // (the skin round this hand)
    public HandHold Hold = null!;
    public int Side, Nth;            // (Nth: 0 the hand posed first, 1 the second)
    public int Upper, Fore, Hand;    // (the arm's bones)
    public ZoneDef Def = null!;
    public Vector3 Shoulder;

    // how the hand's drawn against how it's posed (Customize+)
    public bool Cancelling;
    public Matrix4x4 HandDelta, HandUndo;
    public float HandGrow;

    // where the palm goes
    public Vector3 Surface, Outward, PalmTarget, PalmFace, FingerWay, PartUp;
    public Vector3 FacePosed;        // (PalmFace before it's eased)
    public float HandDistance, Unit, Wheel, MeasuredDepth, PalmDepth;
    public bool Touch, OnSkin, Met, Carried;   // (resting on the skin - on it as it's measured - two hands holding each other - its fingers carried on by a slide)
    public bool Settled, Rests;      // (lying still on its skin - and that skin not read this frame: its seat and fingers go on to where they were last found to)
    public Vector3? LandedAt;        // (the spot on the skin without the glide to it)

    // round a shaft or a loose part
    public bool Grip, LooseGrip, ShaftArmGrip, DirectedGrip;
    public float? WrapTurn;   // (the fingers wait for the arm to choose which way round)
    public int StrokeChain;
    public float StrokeT;
    public Vector3 StrokePoint, StrokeDir;
    public Tube? Tube;               // (what the fingers close round, null: nothing like that)

    // the fingers
    public float FingerThick;        // (from their bones to their skin, where that isn't known)

    // fingering
    public bool Fingering;
    public hkaPose* HerPose;
    public Vector3 FingerTipWanted, FingerMiddleAt, FingerLastAt, FingerTipAt, FingerIndexBeside;
    public float FingerDepth, FingerGraspDepth, FingerGraspDeepest;

    // on breasts or a butt
    public PartGrip? PartGrip;
    public Vector3 FallbackShift, PartForward;
    public float[]? Tune;
    public float MirrorSide;
    public bool CrossingPart;

    // the body it's on, while the hand's put on its skin
    public Vector3 HeldAt, HeldScale;
    public Quaternion HeldTurn, ToMineTurn;

    // the arm
    public bool Asked, OwnSteady;    // (there's somewhere to go - the elbow kept where it was)
    public Vector3? ElbowWay;
    public Vector3 LastPole, NewElbow, Reached;
    public Quaternion ChestTurn;
    public float Distance, Reach;
    public (float Swing, Vector2 Room) Swung;

    // the hand as posed
    public Vector3 PalmFacing, PalmAt;

    /// <summary>A point of the held one's model in ours, a direction of theirs in ours, and a point of ours in theirs.</summary>
    public Vector3 ToMine(Vector3 targetModel) => Vector3.Transform(HeldAt + Vector3.Transform(targetModel * HeldScale, HeldTurn) - Set.RootAt, ToMineTurn) / Set.RootScale;
    public Vector3 TurnToMine(Vector3 targetDir) => Vector3.Transform(Vector3.Transform(targetDir, HeldTurn), ToMineTurn);
    public Vector3 FromMine(Vector3 mine) => Vector3.Transform(Set.RootAt + Vector3.Transform(mine * Set.RootScale, Set.RootTurn) - HeldAt, Quaternion.Inverse(HeldTurn)) / HeldScale;

    /// <summary>Nothing left of the hand before (tests/HandSet looks at every field).</summary>
    public void Empty() {
        Hold = null!;
        Def = null!;
        HerPose = null;
        PartGrip = null;
        Tune = null;
        LandedAt = ElbowWay = null;
        Tube = null;
        WrapTurn = null;
        Side = Nth = Upper = Fore = Hand = StrokeChain = 0;
        Cancelling = Touch = Settled = Rests = OnSkin = Met = Carried = Grip = LooseGrip = ShaftArmGrip = DirectedGrip = Fingering = CrossingPart = Asked = OwnSteady = false;
        HandGrow = HandDistance = Unit = Wheel = MeasuredDepth = PalmDepth = StrokeT = FingerThick = FingerDepth = FingerGraspDepth = FingerGraspDeepest = MirrorSide = Distance = Reach = 0;
        Shoulder = Surface = Outward = PalmTarget = PalmFace = FingerWay = PartUp = FacePosed = StrokePoint = StrokeDir = default;
        FingerTipWanted = FingerMiddleAt = FingerLastAt = FingerTipAt = FingerIndexBeside = FallbackShift = PartForward = default;
        HeldAt = HeldScale = LastPole = NewElbow = Reached = PalmFacing = PalmAt = default;
        HeldTurn = ToMineTurn = ChestTurn = default;
        HandDelta = HandUndo = default;
        Swung = default;
    }
}
