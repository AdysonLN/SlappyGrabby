using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Ape.Posing;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

internal enum HandRelease {
    Mouse, ActorChanged, HandsParted, OtherUse, GPose, All, Guard, SharedPart,
    Unlocked, Refused, TailDragEnded, Lean, GrabEnded, DpsEnded, Replaced, LastHand, SlapLanded, Test,
}

// (one thread can be posing an actor while another sends your own hands to pairs)
internal readonly record struct Acting(Holds.Slots Hands, IGameObject? Actor = null) {
    internal static Acting? Current => Scope.Current;
    internal IGameObject? Self => Actor ?? SelfActor();

    // (also for the helpers that ask SelfActor while the mouse or the arms are worked out)
    internal Scope Begin() => new(this);
    internal readonly ref struct Scope {
        [ThreadStatic] private static Acting? current;
        internal static Acting? Current => current;
        internal static void Clear() => current = null;

        private readonly Acting? before;
        internal Scope(Acting acting) {
            before = current;
            current = acting;
        }
        public void Dispose() => current = before;
    }
}

/// <summary>Who has each hand. A set stays the same while it is being posed, even when a hand in it lets go.</summary>
internal sealed partial class Holds {
    // (the same two slots follow an actor into the list of hands to pose)
    internal sealed class Slots {
        private readonly HandHold?[] items = new HandHold?[2];
        internal int PairDetail { get; set; }   // (decided before the first hand reaches)
        internal HandHold? this[int side] => items[side];
        internal int Length => items.Length;
        public ReadOnlySpan<HandHold?>.Enumerator GetEnumerator() => ((ReadOnlySpan<HandHold?>)items).GetEnumerator();
        internal bool Exists(Predicate<HandHold?> match) => Array.Exists(items, match);

        internal void Take(int side, HandHold? hold) => items[side] = hold;
        internal void Drop(int side) => items[side] = null;
        internal void Clear() => items[0] = items[1] = null;

        internal void CopyFrom(Slots other) => other.items.CopyTo(items, 0);
        internal Slots Copy() {
            var copy = new Slots();
            copy.CopyFrom(this);
            return copy;
        }
    }

    private readonly Func<nint, RemotePlayer?> remoteFor;
    private readonly Action<nint> stopLeading;
    private readonly Action<HandHold> startGrip;
    private readonly Dictionary<string, RemotePlayer>.ValueCollection pairs;
    private readonly Func<nint, nint> pairOfCopy;
    private readonly Action<nint> faceNow;
    private readonly Slots handsOwn = new();

    internal Holds(Func<nint, RemotePlayer?> remoteFor, Action<nint> stopLeading, Action<HandHold> startGrip,
        Dictionary<string, RemotePlayer>.ValueCollection pairs, Func<nint, nint> pairOfCopy, Action<nint> faceNow) {
        this.remoteFor = remoteFor;
        this.stopLeading = stopLeading;
        this.startGrip = startGrip;
        this.pairs = pairs;
        this.pairOfCopy = pairOfCopy;
        this.faceNow = faceNow;
    }

    // (the map stays here. Its own enumerator: no box each frame)
    internal readonly struct View<TKey, TValue>(Dictionary<TKey, TValue> all) where TKey : notnull {
        public Dictionary<TKey, TValue>.Enumerator GetEnumerator() => all.GetEnumerator();
        internal Dictionary<TKey, TValue>.KeyCollection Keys => all.Keys;
        internal Dictionary<TKey, TValue>.ValueCollection Values => all.Values;
        internal int Count => all.Count;
        internal TValue this[TKey key] => all[key];
        internal bool ContainsKey(TKey key) => all.ContainsKey(key);
        internal bool TryGetValue(TKey key, out TValue value) => all.TryGetValue(key, out value!);
        internal TValue? GetValueOrDefault(TKey key) => all.GetValueOrDefault(key);
    }

    internal Slots Own => handsOwn;
    internal Acting ActingNow => Acting.Current ?? new Acting(handsOwn);

    internal void ClearHands(Slots hands) {
        for(var s = 0; s < 2; s++) { hands.Drop(s); parkedHands[s] = null; preGposeHands[s] = null; }
    }

    /// <summary>The hand on it - that side's hand first when both are (the mouse button's: left click your left hand,
    /// right click your right), else whichever is. Never a hand DPS's: this one's the mouse's to move.</summary>
    internal HandHold? HandOn(Slots hands, nint actor, int zone, int preferSide) {
        bool Is(HandHold? h) => h is { Releasing: false, Away: false, Finger: false } && h.Actor == actor && h.Zone == zone && !DpsHolds(h);
        if(preferSide is 0 or 1 && Is(hands[preferSide])) return hands[preferSide];
        foreach(var hold in hands) if(Is(hold)) return hold;
        return null;
    }
    internal HandHold? HandOn(Slots hands, nint actor, int zone) {
        foreach(var hold in hands) if(hold != null && !hold.Releasing && !hold.Away && !hold.Finger && hold.Actor == actor && hold.Zone == zone) return hold;
        return null;
    }

    internal bool AnyHand => ActingNow.Hands[0] != null || ActingNow.Hands[1] != null;

    /// <summary>The first hand fingering that one's pussy (0) or butthole (1) - yours, a pair's, a GPose actor's.</summary>
    internal HandHold? FingerHandOn(nint actor, int which) {
        bool Is(HandHold? h) => h != null && !h.Releasing && !h.Away && h.Actor == actor && h.Finger && h.Grip.FingerWhich == which;
        foreach(var hold in ActingNow.Hands) if(Is(hold)) return hold;
        foreach(var remote in pairs)
            foreach(var hold in remote.Hands) if(Is(hold)) return hold;
        if(Others.Count > 0)
            try {
                foreach(var set in Others.Values)
                    foreach(var hold in set) if(Is(hold)) return hold;
            } catch(InvalidOperationException) { }
        return null;
    }

    /// <summary>Any hand holding this part - yours or a paired player's.</summary>
    internal HandHold? AnyHandOn(nint actor, int zone) {
        // (never a fingering hand: it has the hole, not the part - a shaft there too is left as it is)
        if(HandOn(ActingNow.Hands, actor, zone) is { } mine) return mine;
        foreach(var remote in pairs)
            foreach(var hold in remote.Hands)
                if(hold != null && !hold.Releasing && !hold.Away && !hold.Finger && hold.Actor == actor && hold.Zone == zone) return hold;
        // (GPose: the other actors' hands too - the part they hold is held the same whoever's targeted)
        if(Others.Count > 0)
            try {
                foreach(var set in Others.Values)
                    foreach(var hold in set)
                        if(hold != null && !hold.Releasing && !hold.Away && !hold.Finger && hold.Actor == actor && hold.Zone == zone) return hold;
            } catch(InvalidOperationException) { }   // (changed under us this frame: next frame)
        return null;
    }

    /// <summary>A hand put aside holding this one's (see ParkedHandsTick).</summary>
    internal bool ParkedOn(nint actor) {
        var real = pairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var p in Parked) if(p != null && (p.Actor == actor || p.Actor == real || pairOfCopy(p.Actor) == real)) return true;
        return false;
    }

    /// <summary>Lets go of the hands held by the mouse (test holds stay; locked hands stay unless <paramref name="locked"/>; a hand DPS's stay,
    /// they're let go of as it ends).</summary>
    internal void ReleaseHands(Acting acting, bool handLock, bool tests = false, bool locked = false) {
        if(handLock && !locked) return;
        foreach(var hold in acting.Hands)
            if(hold != null && (tests || !hold.Test) && (locked || (!hold.Titjob && !hold.Fondle))) {
                // (holding someone's hand: only the hold hands key / its window / let go of everything lets go of that)
                if(!locked && acting.Self is { } me && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand && hold.Actor != me.Address) continue;
                // (dragging someone by the tail: the same - /slappy tail, a click with that hand, or let go of everything)
                if(!locked && hold.TailDrag) continue;
                // (resting on them in a DPS: not the mouse's - DpsRestHands.cs)
                if(!locked && hold.DpsRest) continue;
                // (the other hand's slap on its way: that ends by itself. Let go of as it sets off it was dropped, and never landed)
                if(!locked && hold is { Slap: true, Strike.SlapHit: false }) continue;
                if(DpsHolds(hold)) continue;
                hold.LetGo(HandRelease.Mouse);
            }
    }

    internal void UnlockGrabs(Slots hands) {
        foreach(var hold in hands) {
            if(hold is not { Test: false } || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand || hold.TailDrag || DpsHolds(hold)) continue;   // (and a tail dragged by: as hand holding. A hand DPS's: as that ends)
            hold.LetGo(HandRelease.Unlocked);
        }
    }

    internal void ReleaseAllHands(Slots hands) {
        foreach(var h in hands) h?.LetGo(HandRelease.All);
        parkedHands[0] = parkedHands[1] = null;
    }

    // ---- a hand holding someone's, put aside while it grabs something (they still walk with you); taken again after
    private readonly HandHold?[] parkedHands = new HandHold?[2];
    internal ReadOnlySpan<HandHold?> Parked => parkedHands;
    internal void Park(int side, HandHold hold) => parkedHands[side] = hold;
    internal void ForgetParked(int side) => parkedHands[side] = null;

    internal void ParkedHandsTick(Slots hands) {
        for(var s = 0; s < 2; s++) {
            if(parkedHands[s] is not { } p) continue;
            if(!Presence.Has(p.Actor)) { parkedHands[s] = null; continue; }
            if(hands[s] is { Releasing: false } now && ZoneDef.All[now.Zone].Kind == ZoneKind.Hand) { parkedHands[s] = null; continue; }   // (holding a hand again anyway)
            if(hands[s] != null) continue;   // (still busy - or letting go)
            var hold = HandHold.RetakeHand(s, p.Actor, p.Zone, p);
            hands.Take(s, hold);
            startGrip(hold);
            parkedHands[s] = null;
            Log.Trace("hands", $"holding hands: your {new OurText(SideName[s])} hand takes theirs again");
        }
    }
}

/// <summary>Where a hand landed on the skin and how it slides from there. Kept by value so a GPose copy can move on its own.</summary>
internal struct HandSpot {
    public HandSpot() { }

    internal int ClickedVertex = -1;      // the skin point clicked: the hand lands there (breasts / butt)
    internal SkinCloud? ClickedCloud;
    internal SurfaceHit ClickedHit;       // where on the skin's surface ClickedVertex was clicked (no Mesh: it wasn't - a pair's, the mirrored hand's, a hug's...)
    internal Vector3? ClickedRest;        // a paired player's hand: the spot they clicked (rest pose, the part's model space)
    internal int SlideTo = -1;           // resting on the skin: the skin point it's asked to slide to
    internal SkinCloud? SlideCloud;
    internal SurfaceHit SlideHit;         // (...and SlideTo)
    internal DateTime SlidAt;              // (dragged over the skin: when it last landed again - at most ~12 a second)

    internal Vector3 SpotLag, FacingFrom;  // moving to a new spot: what's left of the way from the old one (fading)
    internal Vector3 SpotLagSpeed;          // (the glide's own speed - it carries on from one landing to the next)
    internal float FacingBlend = 1;
    internal Vector3 SkinSpot, SkinFacing;   // (where the hand last was on the skin and its facing there - target's model space)
    internal bool HasSkinSpot;
    internal Vector3 AnchorFacing;   // (the anchored skin's facing the last time it was clear - target's model space: SkinTrack.cs)
    internal bool OwnBody;                // resting on its owner's own body (then its own arm's skin isn't what it touches)

    internal int[]? Anchor, Near;         // breasts / butt: the skin points the hand landed on / the skin round them
    internal SkinCloud? AnchorCloud;
    internal float[]? AnchorSign, NearSign;   // each one's facing sign (out of the body), from the skin round it
    internal float AnchorWheel = float.NaN;   // the butt: the wheel's slide when anchored (changed: land again)

    internal SurfaceMesh? SurfMesh;       // resting on the skin: the surface it landed on (SkinSurfaceGame.cs AnchorSurface) - not the skin's Surface now: land again; null: on the points
    internal SkinCloud? SurfCloud;
    internal int SurfTri = -1;            // (...the triangle it's on and its corners' weights there, which way it faces against the
    internal Vector3 SurfBary;            // surface's outward (+1 / -1: a sheet's side), and the surface's vertices round it - for the palm and fingers)
    internal int SurfSign = 1;
    internal int[]? SurfNear, SurfClose;   // (...of those, the ones close by: all the new arm needs - Contact.Around)
    internal SurfaceMesh? SurfTried;      // (the surface it last tried to land on: one it couldn't isn't tried again every frame)

    internal float SeatLift;              // (on the surface: how far the palm's lifted off the skin to sit on it, eased - SkinSurfaceGame.cs SeatHand)
    internal Vector2 SeatSlope;           // (...and how far it's tilted onto it first, eased: the skin's slope under it - HandSeat.Turned)
    internal float[]? SeatDepths;         // (dev, for the game checks - DebugSeat: its five samples' height out of the skin as posed, cm; NaN none near)
    internal string LandedHow = string.Empty;   // (dev, for the game checks - DebugHandAnchor: how it last landed, the flood before thinning, on a sheet,
    internal int SurfFlooded;                   // where its spot is now and which way it faces, where the spot clicked is now - target's model space)
    internal bool SurfSheet;
    internal Vector3 SurfSpotNow = new(float.NaN), SurfFacingNow, SurfHitNow = new(float.NaN);

    internal TouchPreset? Preset;         // resting on the skin: the hand shape for that area (from the example poses) - the spot's own
    internal int PresetSide, PresetVertex = -2;
    internal int PresetApproach = -1;
    internal Ape.HandWayChoice<(TouchPreset? Preset, int Side, bool Gate)> Way;   // ...the shape in use, and whether the hand carries its way
    internal Vector3 RoundWayWas;         // ...the way round a rounded part the fingers went last frame (zero: none yet)
    internal readonly TouchPreset? ShapeNow => Way.Started ? Way.Now.Preset : Preset;   // ...the fingers' own pose: kept while it's slid about
}

/// <summary>Where the hand grips the shaft and how it moves. Loose holds use the same point and direction.</summary>
internal struct ShaftGrip {
    public ShaftGrip() { }

    internal bool HasChain;                       // the penis: where the hand holds it on the shaft (world) and the body's size
    internal Vector3 ChainBase, ChainTip;
    internal int ChainIndex = -1;         // penis: the chain the hand is on
    internal float GripT = 0.279f, StartT;        // how far along the shaft the hand is (0 base .. 1 tip) - stroking moves it
    internal float GripGoal = float.NaN;  // the penis: where along it the hand is sliding to (middle-drag)
    internal Vector3 GripPointWorld, ShaftDirWorld;
    internal Vector3 RestDirWorld;                // the shaft's direction unbent (strokes are measured along it)
    internal float ShaftScale = 1f;               // its bones' scale x the body's scale (Customize+, height): the tube grows with it
    internal float ShaftLength = 0.15f;

    internal GripTurnHistory Turning;     // the penis grip: where round the shaft the hand is and which end its thumb's at - eased (APE)
    internal int TurningFrame;            // (...and the frame it last went on in)
    internal int GripFrom;                 // the penis grip, a hand DPS's (as its owner set it): 0 where the arm comes from, 1 over the top (palm down onto it), 2 from underneath (palm up)
    internal (GripSearch Kept, int Room)? Search;   // (...the last turn looked for, and for how many links of the bodies it has room)
    internal float GripTilt = float.NaN;   // (a pair's stroking hand: their own grip slant - the same on every screen; NaN: yours)

    internal Vector3 StrokeAt, StrokeDir;  // (a stroking hand: where on the shaft, eased - in the shaft owner's own frame)
    internal bool StrokeKnown;
    internal Vector2 StrokeNudge;          // (a stroking hand: moved off the shaft by its owner - left / right, up / down of it, metres)
    internal float FingerHigh;             // (a fingering hand: moved up her by its owner - metres; StrokeNudge its left and forward)
    internal float StrokeThick;            // (a stroking hand: the shaft taken as this much thicker for the grip - metres, on its radius)
    internal float StrokeRadius;   // (stroking: how thick the shaft is where the hand is - off the skin, eased)...
    internal Vector3 StrokeOff, StrokeAxis;   // (...its mesh's middle off the shaft's line, and which way it runs - the shaft owner's model space)
    internal bool StrokeMeshKnown;
    internal bool ThumbToBase;             // (a stroking hand: the thumb toward the base, not the tip)
    internal Vector3 PatTurn;             // (...the hand turned round them, tilted, rolled - degrees, as its owner set it)
    internal int PatMode;                 // (...its owner's choice: 0 by itself, 1 always stroked, 2 always tapped - sent to pairs)
    internal float StrokeSpeed, StrokeAmount;   // (a stroking hand: strokes a minute, how much of the shaft - its owner's)
    internal double StrokePhase;                // (...how far into its stroke: a pair's is run here, frame by frame)
    internal double StrokePhaseFix;             // (...and what's left to make up to theirs - taken in gently)
    internal bool StrokeRunHere;           // (a pair's stroke run on this screen, not glided after their spot)

    internal DpsHole? FingerHole;          // (...her pussy's spot as set up - found on the UI side)
    internal int FingerWhich;              // (...her pussy (0) - or the butthole (1), from behind)
    internal Vector3 FollowLocal;          // (...where the wrist was posed against her hips (their frame, metres) - FingerFollow)
    internal Quaternion FollowRel = Quaternion.Identity;   // (...and the hand's turn against them)
    internal int FollowFrame = -1;         // (...the frame that's from)
    internal float FingerDepth, FingerOff; // (...the middle fingertip as posed: how far past her entrance along the way in, how far from where the hand's shape puts it - metres)
    internal bool FingerIn;               // (...and so in her: where the shape puts it)
    internal int FingerInFrame = -1;      // (...the frame that was measured in)
    internal double FingerInAt = -10;     // (...when they were last in her (clock seconds): the strokes and moans go by that, not by each frame)
    internal Vector3 FingerReachWorld;    // (...where the knuckles go, the further of the two shapes (world) - the body bends to reach that, not the stroke's spot)
    internal int FingerReachFrame = -1;   // (...the frame that was worked out in)
}

/// <summary>What the hand keeps as it wraps around an ear, a tail or a lock of hair.</summary>
internal struct LooseGrip {
    public LooseGrip() { }

    internal DateTime LooseAt;            // (when the grip point was last found: kept for a moment if the chain goes missing)
    internal float TailFitRadius = float.NaN;   // (...the tail: how thick its skin is there, measured (world, m - TailFit.cs); NaN: not known)
    internal string? HairLock;            // a lock of hair: which one (its tip bone) - kept while out of reach too, so it's that one taken again
    internal int LooseFingers;            // an ear / the tail / a lock: which way round it the fingers go (+1 / -1 of the wrap; 0 not chosen yet)
    internal DateTime LooseLogAt;
    internal bool PairHolds;              // a pair's hand on the tail / a lock of hair that their screen says it has: theirs to let go of (RemoteHands.cs)
}

/// <summary>How this hand meets the other person's, including the poses with an arm round them.</summary>
internal struct JoinedHands {
    internal Vector3? MeetElbow;   // (a further way, exact: the elbow as posed - own model axes)
    internal (string Joint, Quaternion K)[]? MeetShape;   // the fingers for /slappy cpose, borrowed from HoldShapeOf
    internal bool MeetOnBody;             // an arm round them: the hand on their body (round behind them is where it belongs)
    internal bool MeetLead;               // this hand leads, else it follows
}

/// <summary>One slap from the click to the arm coming home.</summary>
internal struct SlapRun {
    internal bool SlapHit { get; private set; }
    internal SlapSwing? Swing { get; private set; }
    internal Action? SlapImpact;          // (the slap itself - the part's jolt, the ring - when the hand gets there)
    internal int SlapId;                  // (a slap by hand: which one - sent to pairs, who play it too; 0: not a slap)
    internal bool SlapGroup;              // (one of a group slap's two hands)
    internal nint Slapper;                // (a pair's slap: whose hand it is - its side of the penis is theirs)

    internal readonly float UntilHit => Swing?.UntilHit ?? SlapSwing.NormalTakes;

    // Both hands in a group swing to the first hand's number.
    internal SlapSwing StartSwing(int zone, int side, SlapSwing? previous = null) =>
        Swing = SlapSwing.For(ZoneDef.All[zone].Kind, SlapGroup ? SlapId - side : SlapId, previous);

    internal void Land() => SlapHit = true;
}

/// <summary>What the arm keeps between poses, including the arm and grasp shown to pairs.</summary>
internal struct ArmRun {
    public ArmRun() { }

    internal float FarFor;                // how long it's been out of reach (s)
    internal string AwayWhy = string.Empty;   // (why it last let go for now - for the log)
    internal float Wheel = float.NaN;     // a paired player's hand: their wheel (the hand distance); NaN = yours

    internal Vector3 SmoothFace, SmoothFingers;   // the hand's turn as eased (zero: not yet)
    internal float[] CurlGoal { get; private set; } = [float.NaN, float.NaN, float.NaN, float.NaN, float.NaN];   // (where each finger was last worked out to touch)
    internal float[] Curl { get; private set; } = new float[5];   // (the four fingers, then the thumb)   // each finger's smoothed curl (0 = the example pose, 1 = wrapped in)

    internal Vector3 Pole;                // which way the elbow bends (eased)
    internal Vector3 ChestPole;           // the same, against your upper body at rest (steady elbows: kept there as you lean / turn)
    internal PutPalm Put = new();         // (its arm from frame to frame, as APE places it: PosedArm.cs)
    internal float ElbowTwist;            // (the elbow swung round by its owner, degrees off where it goes by itself - HoldElbow.cs)
    internal float ElbowGoal = float.NaN; // (...on its way there: a pair's as last told, yours going back to by itself; NaN: it's there)
    internal int ElbowEased;              // (...the frame it was last moved on)
    internal ArmJoints Joints;            // (the arm as posed)

    internal Vector3 IntendedPalm;        // where the bone update put the palm (world), before Customize+ & co
    internal Vector3 TargetWorld;         // where the palm was wanted (world) - reached or not...
    internal int TargetFrame = -1;        // ...worked out in this frame (a kiss after it: the arm reaches for it again from the lean)
    internal Matrix4x4 WantedHand;        // the hand as posed last frame (before Customize+'s turns were cancelled), model space
    internal bool HasWantedHand;

    internal bool? NewArm;                // resting on skin: its arm the rebuilt way (ArmHold.cs) - settled on its first frame
    internal bool? Grasp;                 // a hand DPS round the measured shaft / into the measured opening (HandGrasp.cs): null not settled yet
    internal float GraspWaited;           // ...(seconds it's been waited for)
    internal ToldGrasp? GraspTold;        // ...that grasp, as the pairs are told of it - or as a pair told of theirs
    internal ToldArm? Told;               // ...that arm, as the pairs are told of it - or as a pair told of theirs (ArmTold.cs)
    internal float ToldWaited;            // ...(a pair's: seconds waited till it can be shown)
    internal Vector3 Meet;                // ...on the owner's other arm: how that comes to meet it, degrees (ArmMeet.cs), none: it doesn't - told with it
    internal Vector3? MeetNot;            // ...(yours: the spot no arm held it at even so)

    // the hand distance: closer (-) or further (+) than the example pose, metres
    internal const float HandCloser = -0.02f, HandFurther = 0.04f;   // 0 = just touching the skin
    // (for now: the hand distance fixed at +0.1 cm - no wheel, no slider - to see how it does with just that)
    internal const bool HandDistanceLocked = false;   // (a dev setting now: the slider in the dev / tuning windows - no wheel for it)
    internal const float LockedHandDistance = 0.001f;

    internal readonly float Distance(Settings config) => HandDistanceLocked ? LockedHandDistance : float.IsNaN(Wheel) ? config.HandDistance : Wheel;

    internal readonly ArmRun Copy() {
        var copy = this;
        copy.Put = new();
        copy.Put.EaseCollarFrom(Put);
        copy.Curl = (float[])Curl.Clone();
        copy.CurlGoal = (float[])CurlGoal.Clone();
        return copy;
    }
}

/// <summary>Where the ghost started and when its fingers last fitted the skin.</summary>
internal struct GhostRun {
    internal float PreviewStep;
    internal bool PreviewWrapNow;
    internal long PreviewWrappedAt;
    internal Vector3 PreviewWrapContact;
    internal Vector3 PreviewFrom;         // (the ghost: the contact this hold was made for)
}

/// <summary>Where the hand holds the part and how it was pulled before the hand went away.</summary>
internal struct HeldPart {
    public HeldPart() { }
    internal HeldPart(Vector3 at) : this(at, Vector3.UnitZ, Vector3.UnitY, 1f) { }
    internal HeldPart(Vector3 at, Vector3 outward, Vector3 up, float size) : this() {
        SurfaceWorld = at;
        OutwardWorld = outward;
        UpWorld = up;
        Size = size;
        HasTarget = true;
    }

    internal Vector3 SurfaceWorld, OutwardWorld, UpWorld;   // the part's spot, facing and its body's up
    internal float Size = 1f;
    internal bool HasTarget;
    internal Vector3 KeptOffset, KeptTurn;   // the part's pull while away, to put back
    internal float KeptBulge;
}

internal sealed class HandHold {
    private HandHold() { }

    internal static HandHold TakeHand(int side, nint actor, Vector3 theirAt, int? zone = null) => new() {
        Side = side, Actor = actor, Zone = zone ?? ZoneDef.HandZone(1 - side),
        Part = new(theirAt + Vector3.UnitY),
    };

    // (parked or changing sides: the same spot, without the pull of the old hold)
    internal static HandHold RetakeHand(int side, nint actor, int zone, HandHold was, float weight = 0, bool leash = false) => new() {
        Side = side, Actor = actor, Zone = zone, Weight = weight, Leash = leash,
        Part = new(was.Part.SurfaceWorld, was.Part.OutwardWorld, was.Part.UpWorld, was.Part.Size),
    };

    internal static HandHold MeetHand(int side, nint owner, HandHold by, float weight) => new() {
        Side = side, Actor = owner, Zone = ZoneDef.HandZone(by.Side), Partner = true,
        Part = new(by.Arm.IntendedPalm), Weight = weight,
    };

    internal static HandHold OnSkin(int side, nint actor, HeldPart part, SkinCloud cloud, int vertex, bool dpsRest) => new() {
        Side = side, Actor = actor, Zone = ZoneDef.SkinZone, Part = part,
        Spot = { ClickedVertex = vertex, ClickedCloud = cloud }, DpsRest = dpsRest,
    };

    internal static HandHold ForDps(int side, nint actor, int zone, HeldPart part, bool finger, DpsHole? hole, bool anal) => new() {
        Side = side, Actor = actor, Zone = zone, Part = part,
        Finger = finger, Grip = { FingerHole = hole, FingerWhich = anal ? 1 : 0 },
    };

    internal static HandHold ForTitjob(int side, nint actor, int zone, HeldPart part, float weight) => new() {
        Side = side, Actor = actor, Zone = zone, Part = part, Weight = weight,
        Titjob = true, Spot = { OwnBody = true },
    };

    internal static HandHold ForTail(int side, nint actor, int zone, Vector3 at, float weight) => new() {
        Side = side, Actor = actor, Zone = zone, Part = new(at), Weight = weight,
    };

    internal static HandHold Planned(int side, in Target target, float weight, HandHold? continuing) {
        var hold = continuing ?? new HandHold { Side = side, Actor = target.Actor, Zone = target.Zone };
        hold.AimAt(target, weight);
        return hold;
    }

    internal static HandHold ForTest(int side, nint actor, int zone, in Target target, float weight) {
        var hold = new HandHold { Side = side, Actor = actor, Zone = zone, Test = true };
        hold.AimAt(target, weight);
        return hold;
    }

    internal static HandHold FromPair(int side, nint actor, int zone, in Target target, HandHold? before, ToldArm? arm) {
        var hold = new HandHold { Side = side, Actor = actor, Zone = zone, Arm = { Told = arm } };
        hold.AimAt(target, before != null && before.Actor == actor ? before.Weight : 0);
        return hold;
    }

    private void AimAt(in Target target, float weight) {
        Part.SurfaceWorld = target.Centre;
        Part.OutwardWorld = Vector3.Normalize(Vector3.Transform(target.Outward, target.RootRotation));
        Part.UpWorld = Vector3.Normalize(Vector3.Transform(target.BodyUp, target.RootRotation));
        Part.HasTarget = true;
        Weight = weight;
        Part.Size = target.Size;
    }

    /// <summary>The same hold, as its own (GPose: taken onto the actors there - the one going is left as it is).</summary>
    public HandHold Copy() {
        var copy = (HandHold)MemberwiseClone();
        copy.Arm = Arm.Copy();
        copy.Grip.Search = null;
        if(copy.Spot.SeatDepths is { } depths) copy.Spot.SeatDepths = (float[])depths.Clone();
        return copy;
    }
    internal HandSpot Spot = new();
    internal ShaftGrip Grip = new();
    internal LooseGrip Wrap = new();
    internal JoinedHands Joined;
    internal SlapRun Strike;
    internal ArmRun Arm = new();
    internal GhostRun Ghost;
    internal HeldPart Part = new();
    public DateTime PlacedAt = DateTime.UtcNow;   // (when it took hold: the one placed last is the undress key's)
    public int Side;                    // 0 = left hand, 1 = right hand
    public nint Actor;                  // whose part
    public int Zone;
    public float Weight;                // 0..1: blends in when grabbing, out when letting go
    public bool Releasing { get; private set; }

    // (only a hand that owned the pull lets that go too. A slap lands even if the arm was sent back early.)
    internal void LetGo(HandRelease why) {
        if(why is HandRelease.Unlocked or HandRelease.Refused or HandRelease.TailDragEnded or HandRelease.Lean)
            LetPartGo();
        Releasing = true;
        if(why is HandRelease.GrabEnded or HandRelease.DpsEnded or HandRelease.Replaced or HandRelease.LastHand)
            LetPartGo();
        else if(why == HandRelease.SlapLanded) Strike.Land();
        else if(why == HandRelease.Test) LetPartGo(squeezeOnly: true);
    }

    /// <summary>The part a hand held springs back (its pull let go).</summary>
    internal void LetPartGo(bool squeezeOnly = false) {
        if(!squeezeOnly && Slap) return;   // (a slap pulls nothing: held there, it's the other hand's)
        if(!bodies.TryGetValue(Actor, out var body) || body.Springs[Zone] is not { } spring) return;
        spring.LetGo(squeezeOnly);
    }

    internal void TakeBack() => Releasing = false;

    public bool Test;                   // held from the Tuning window, not the mouse
    public double Unpaired = -1;        // (since when whose it is hasn't been a pair of yours any more)
    public bool Titjob;                 // on your own breast for a titjob (Tits.cs): only that ending lets go of it
    public bool Fondle;                 // on a pair of breasts for Grab Tits (GrabTits.cs): only that ending lets go of it
    public bool Away;                   // out of reach for now (let go; takes hold again when back in reach)
    internal bool OwnerOut;             // (whose hand it is has passed out: it holds nothing till they wake - set as it's posed, not the ghost's)
    internal bool GoesBack => Releasing || Away || OwnerOut;
    public bool Leash;                  // the hand holds a leash on them (/slappy leash: Leash.cs) - a fist, no reaching
    public bool TailDrag;               // the hand drags them by the tail (/slappy tail: TailDrag.cs) - held at its D bone, kept after the mouse
    public bool Partner;                // an arm moved because someone holds its hand (not its owner's own grab)
    public bool DpsRest;                // resting on the one you're in a DPS with (DpsRestHands.cs): the rebuilt arm or none
    public bool Slap;                   // a slap: in fast, the hit at the end of the swing, straight back out
    public bool Stroking;                // a hand DPS's (HandDps.cs): the shaft isn't stilled by it - it moves as animated and is tugged by the strokes
    public bool Pat;                    // a hand DPS on a flaccid penis (PenisPat.cs): an open palm patting it from above, not stroking
    public bool Loose;                  // an ear / the tail: GripPointWorld / ShaftDirWorld are where the hand holds it (not the penis's chain)
    public bool Finger;                 // a hand DPS on a pussy (HandDps.cs): fingering her - her DPS spot, no shaft (Zone stays the penis's)
}

internal static unsafe partial class Skeletons {
    internal static readonly string[] Fingers = { "hito", "naka", "kusu", "ko" };

    private static Func<(IGameObject? Actor, nint Puppet)> actingAs = null!;
    internal static void UseActing(Func<(IGameObject? Actor, nint Puppet)> read) => actingAs = read;

    /// <summary>You, your GPose copy or target, or the actor whose hands are in use.</summary>
    internal static IGameObject? SelfActor() {
        var (actor, puppet) = actingAs();
        return actor ?? Presence.You(puppet);
    }

    internal static float ActorRotation(nint actor) => ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor)->Rotation;

    internal static bool ToSelfModel(nint actor, Vector3 world, out Vector3 local, Stance? stance = null) {
        local = default;
        if(!Root(actor, stance, out var at, out var turn, out var scale)) return false;
        local = Vector3.Transform(world - at, Quaternion.Inverse(turn)) / scale;
        return true;
    }

    internal static bool SameBone(in hkQsTransformf a, in hkQsTransformf b) =>
        a.Translation.X == b.Translation.X && a.Translation.Y == b.Translation.Y && a.Translation.Z == b.Translation.Z &&
        a.Rotation.X == b.Rotation.X && a.Rotation.Y == b.Rotation.Y && a.Rotation.Z == b.Rotation.Z && a.Rotation.W == b.Rotation.W;
}

internal static partial class SkinLibrary {
    /// <summary>The same spot on the other side: the skin point of the same part on the other side nearest the clicked
    /// one mirrored left / right (in the rest pose, where the body is symmetric). -1 if none.</summary>
    internal static int MirroredVertex(SkinCloud cloud, int clicked, bool upDown = false) {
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
}

internal sealed unsafe partial class HandPoser {
    /// <summary>Where a fingering wrist is against the hips it's in (their frame), as set now - FingerFollow puts it back there.</summary>
    private void FingerFollowNote(HandHold hold, Body body, hkaPose* pose, int side, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
        var herPose = Pose(hold.Actor, out _);
        if(herPose == null || !Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wrist, out var handTurn) || !Root(hold.Actor, out var hipsRootAt, out var hipsRootTurn, out var hipsRootScale) ||
           !Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_kosi"), out var hipsModel, out var hipsModelTurn)) return;
        var hipsBack = Quaternion.Inverse(Quaternion.Normalize(hipsRootTurn * hipsModelTurn));
        var wristWorld = rootAt + Vector3.Transform(wrist * rootScale, rootTurn);
        hold.Grip.FollowLocal = Vector3.Transform(wristWorld - (hipsRootAt + Vector3.Transform(hipsModel * hipsRootScale, hipsRootTurn)), hipsBack);
        hold.Grip.FollowRel = Quaternion.Normalize(hipsBack * Quaternion.Normalize(rootTurn * handTurn));
    }

    /// <summary>(The bone update, once every body's where it's going to be this frame) the hands fingering someone -
    /// themselves, or another: posed with the rest of the hands, but the body they're in may have moved since (a mouth
    /// bobbing or leaning to a DPS, a crouch) - each put back where it was posed against those hips, the arm bending to it.</summary>
    internal void ApplyFingerFollow(Climaxes climaxes, Dictionary<string, RemotePlayer>.ValueCollection pairs) {
        if(SelfActor() is { } self) FingerFollow(self.Address, holds.ActingNow.Hands, climaxes);
        foreach(var remote in pairs)
            if(remote.Owner != 0 && (remote.Hands[0] is { Finger: true } || remote.Hands[1] is { Finger: true }) && ObjectAlive(remote.Owner)) FingerFollow(remote.Owner, remote.Hands, climaxes);
    }

    private static void FingerFollow(nint actor, Holds.Slots set, Climaxes climaxes) {
        for(var side = 0; side < 2 && side < set.Length; side++) {
            if(set[side] is not { Finger: true, Releasing: false, Away: false } hold || hold.Grip.FollowFrame != renderFrame || hold.Weight < 0.99f) continue;
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
            var herPose = hold.Actor == actor ? pose : Pose(hold.Actor, out _);
            if(herPose == null || herPose->ModelInSync == 0 || !Root(hold.Actor, out var herAt, out var herTurn, out var herScale)) continue;
            if(!Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_kosi"), out var hipsModel, out var hipsModelTurn)) continue;
            var hipsTurn = Quaternion.Normalize(herTurn * hipsModelTurn);
            var wantWorld = herAt + Vector3.Transform(hipsModel * herScale, herTurn) + Vector3.Transform(hold.Grip.FollowLocal, hipsTurn);
            var toMine = Quaternion.Inverse(rootTurn);
            var want = Vector3.Transform(wantWorld - rootAt, toMine) / rootScale;
            var wantTurn = Quaternion.Normalize(toMine * hipsTurn * hold.Grip.FollowRel);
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
            climaxes.ReachLimb(body, pose, $"j_ude_a_{s}", $"j_ude_b_{s}", $"j_te_{s}", want, wantTurn);
            // (the hands' own record of these bones kept true to what's drawn: a frozen pose is still put back right)
            for(var i = 0; i < arm.Length; i++) {
                var bone = BoneAt(pose, arm[i], hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null && body.Last.TryGetValue(arm[i], out var last) && last.Valid && SameBone(last.Result, before[i])) body.Last[arm[i]] = new Written { Valid = true, Base = last.Base, Result = *bone };
            }
            if(LoggingOn && renderFrame % 120 == 0 && off > 0.005f) Log.Trace("hands", $"fingering hand put back on the hips it's in: {off * 100f:0.0} cm off after the body moved (side {side})");
        }
    }

    /// <summary>Bends a finger: each joint turns toward the palm side by <paramref name="degrees"/>, carrying the rest.</summary>
    private static void Curl(Body body, PoseView pose, string[] joints, Vector3 palmNormal, float degrees, HashSet<int> touched) {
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
}

internal sealed partial class Keys {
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

    [System.Runtime.InteropServices.DllImport("user32.dll")] internal static extern uint MapVirtualKeyW(uint code, uint mapType);
}

internal sealed class HandModes(Settings config, Keys keys, Holds holds, Leans leans, Action forgetHandPress) {
    // ---------------------------------------------------------------- up / down mirror (group grabs)

    private bool upDownMirror;      // group grabs: the other part mirrored up / down too (one up, the other down)

    internal bool Mirror => upDownMirror;
    internal void ToggleMirror() => upDownMirror = !upDownMirror;

    internal void UpdateUpDownMirror() {
        if(keys.Pressed(KeyList.UpDownMirror)) ToggleMirror();
    }

    // ---------------------------------------------------------------- hand lock

    private bool handLock;          // your hands stay where they hold, mouse or not, until the key is pressed again

    internal bool Locked => handLock;
    // GPose saves and restores the lock without letting go.
    internal void SetLock(bool on) => handLock = on;

    /// <summary>The hand lock key: on (the hands holding now stay), or off again (they let go, the parts spring back).</summary>
    internal void UpdateHandLock() {
        var pressed = keys.Pressed(KeyList.HandLock);
        // A press in combat stays used up even if the key is still down when combat ends.
        if((handLock || pressed) && (!config.Enabled || Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat])) {
            if(handLock) Unlock();
            return;
        }
        if(pressed) ToggleLock();
    }

    internal void ToggleLock() {
        // (switched off by its key: the locked grabs let go - hand holding and leashes stay (the let go key / /slappy stop
        // ends those))
        if(handLock) UnlockGrabs();
        else handLock = true;
    }

    private void UnlockGrabs() {
        handLock = false;
        holds.UnlockGrabs(holds.ActingNow.Hands);
        forgetHandPress();
        leans.LetGo();
    }

    internal void LetGo() { if(handLock) Unlock(); }

    internal void Unlock() {
        handLock = false;
        leans.LetGo();
        foreach(var hold in holds.ActingNow.Hands) if(hold is { Test: false }) hold.LetPartGo();
        ReleaseHands(locked: true);
        forgetHandPress();
    }

    internal void ReleaseHands(bool tests = false, bool locked = false) => holds.ReleaseHands(holds.ActingNow, handLock, tests, locked);
}

internal sealed class HandPlans(Settings config, Holds holds, HandPreviewPlan previewPlan, LooseChains looseChains, Func<int, bool> RpHandFull) {
    internal string MissWhy { get; private set; } = string.Empty;   // (the last time a hand didn't reach: why - for the log)

    internal bool TryPlanHands(IGameObject self, Target first, Target? second, int? onlySide, int clicked, float reachFactor,
        bool preview, out (List<Target> Targets, int[] Sides, float[] LooseAt) plan, bool anyReach = false, Stance? stance = null) {
        plan = default;
        var scratch = preview ? previewPlan.Start(second != null) : default;
        var pick = scratch.Targets ?? new List<Target>(2);
        pick.Add(first);
        if(second is { } s) pick.Add(s);
        foreach(var t in pick) if(!HandsGrab(ZoneDef.All[t.Zone])) return false;
        // which hand: on yourself the same side (left hand on your left breast); on someone else the other way round
        // (your right hand on their left); the belly / penis: the hand on that side of you
        var sides = scratch.Sides ?? new int[pick.Count];
        var fixedPreview = preview && pick.Count == 1 && onlySide.HasValue;
        if(!fixedPreview)
            for(var i = 0; i < pick.Count; i++) sides[i] = HandFor(self.Address, pick[i], stance);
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
            if(Root(self.Address, stance, out var at, out var turn, out var scale) &&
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
            Skin(self.Address) is { } ownSkin && clicked < ownSkin.Vertices.Count &&
            ArmOrHandSide(ownSkin.Vertices[clicked].PartBone) is var armSide and >= 0) {
            if(onlySide is { } pressed) { if(pressed == armSide) return false; }
            else sides[0] = 1 - armSide;
        }
        if(pick.Count == 2 && sides[0] == sides[1]) sides[1] = 1 - sides[0];
        if(pick.Count == 1) sides[0] = HandForTheirs(self.Address, pick[0], sides[0]);
        // (one that's busy in a hand DPS takes hold of nobody: the normal grab, no other hand sent instead)
        for(var i = 0; i < pick.Count; i++)
            if(holds.DpsHasHand(self.Address, sides[i])) {
                if(!preview) MissWhy = $"the {(sides[i] == 0 ? "left" : "right")} hand's busy in a hand DPS";
                return false;
            }
        // (a hand that has something in it takes hold of nobody)
        for(var i = 0; i < pick.Count; i++) if(RpHandFull(sides[i])) return false;
        // Automatic selection and explicit fallback can resolve to the same arm.
        // Skip duplicate reach checks and IK only after applying all side overrides.
        if(preview && pick.Count == 1) {
            var bit = 1 << sides[0];
            if(!previewPlan.TrySide(bit)) return false;
        }
        // an ear / the tail / a lock of hair: the hand takes the bit of it nearest its shoulder (your own tail: near the base)
        var looseAt = scratch.LooseAt ?? new float[pick.Count];
        for(var i = 0; i < pick.Count; i++) {
            looseAt[i] = float.NaN;
            var zoneDef = ZoneDef.All[pick[i].Zone];
            if(zoneDef.Kind is not (ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair)) continue;
            var handBody = HandBody(self.Address);
            if(!ModelPoint(self.Address, handBody, $"j_ude_a_{SideName[sides[i]]}", out var shoulderModel) ||
                !Root(self.Address, stance, out var selfAt, out var selfTurn, out var selfScale)) continue;
            var shoulderWorld = selfAt + Vector3.Transform(looseChains.CrouchShown(self.Address, shoulderModel, Crouching.ShiftChest) * selfScale, selfTurn);
            // (the circle you took, else the bit nearest the shoulder)
            var nearT = pick[i].Along;
            if(float.IsNaN(nearT)) nearT = looseChains.Nearest(pick[i].Actor, zoneDef, shoulderWorld, out var nt, out _) ? nt : 0.5f;
            if(looseChains.PointWorld(pick[i].Actor, zoneDef, nearT, out var nearAt, out var lineLength)) {
                looseAt[i] = nearT;
                // it comes to meet the hand (it bends toward it) - so a bit out of reach is fine: as far as that bit of it can swing
                // (and never further than a hand let go of it takes it again from - taken past that, it let go straight away and
                // stayed off)
                // (or as it hangs, as far past your arm's length as any grab - but inside where a hand let go of it takes it again,
                // so it's never let go of for being there. Just past arm's length a lock of hair was the mouse's grab: no hand, and
                // nothing on a pair's screen. Not while walking over to it: that much closer first, as ever)
                HandReaches(self.Address, sides[i], nearAt, out var looseReach, out var looseDistance, stance);
                var takenAgain = looseReach * (1 + config.LetGoPast / 100f - 0.13f);
                var fits = looseReach > 0 && (looseDistance - lineLength * nearT * 0.8f <= MathF.Min(looseReach + 0.06f, takenAgain) ||
                    reachFactor >= 1f && looseDistance <= MathF.Min(looseReach * GrabStretch + 0.06f, takenAgain));
                if(!preview && looseChains.FirstLog($"hand {zoneDef.Name} {fits}"))
                    Log.Trace("zones", $"{new OurText(zoneDef.Name)}: hand {(fits ? "reaches" : "doesn't reach")} it ({looseDistance:0.00} of {looseReach:0.00} - at {nearT:0.00} along)");
                if(!fits && !anyReach) return false;
            }
        }
        for(var i = 0; i < pick.Count; i++) {
            var outward = Vector3.Normalize(Vector3.Transform(pick[i].Outward, pick[i].RootRotation));
            // (holding hands: they meet halfway - checked as you go, like any hold)
            if(!float.IsNaN(looseAt[i])) continue;   // (checked above)
            if(ZoneDef.All[pick[i].Zone].Kind == ZoneKind.Hand) continue;
            var aimAt = pick[i].Centre + outward * (0.03f + (ArmRun.HandDistanceLocked ? ArmRun.LockedHandDistance : config.HandDistance));
            var reaches = HandReaches(self.Address, sides[i], aimAt, out var armReach, out var armDistance, stance);
            // (why not, for the log: how far the shoulder is from it, the arm's reach, how much higher / lower it is)
            if(!preview) MissWhy = $"{(sides[i] == 0 ? "left" : "right")} hand {armDistance:0.00} m from it, reaches {armReach * GrabStretch + 0.06f:0.00}, it's {aimAt.Y - ActorAt(self.Address).Y:0.00} m up from your feet";
            if(!reaches && !anyReach) return false;
            // (walking over to it: not at the very edge of reach - that much closer first)
            if(reachFactor < 1f && armDistance > (armReach + 0.06f) * reachFactor) return false;
        }
        plan = (pick, sides, looseAt);
        return true;
    }

    /// <summary>Holding one of their hands and taking the other: your free hand takes it (whichever button) - both hands, face to face once you
    /// move. Else the hand it was.</summary>
    internal int HandForTheirs(nint self, Target t, int side) {
        if(ZoneDef.All[t.Zone].Kind == ZoneKind.Hand && t.Actor != self)
            for(var other = 0; other < 2; other++)
                if(holds.ActingNow.Hands[other] is { Releasing: false } held && held.Actor == t.Actor && ZoneDef.All[held.Zone].Kind == ZoneKind.Hand && held.Zone != t.Zone) return 1 - other;
        return side;
    }

    internal static int HandFor(nint self, Target t, Stance? stance = null) {
        var bone = ZoneDef.All[t.Zone].Bone;
        var partSide = bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        if(partSide >= 0) return t.Actor == self ? partSide : 1 - partSide;
        if(ZoneDef.All[t.Zone].Kind == ZoneKind.Penis) return 1;   // the penis: right hand (like the animation the grip came from)
        return ToSelfModel(self, t.Centre, out var local, stance) && local.X < 0 ? 1 : 0;
    }

    internal static bool HandsGrab(ZoneDef def) => def.Kind is ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Skin or ZoneKind.Hand or ZoneKind.Penis
        or ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair or ZoneKind.Balls;

    /// <summary>Can that hand get its wrist near <paramref name="world"/>? (shoulder to point, against arm length)</summary>
    internal bool HandReaches(nint actor, int side, Vector3 world, out float reach, out float distance, Stance? stance = null) {
        reach = distance = 0;
        var body = HandBody(actor);
        var s = SideName[side];
        if(!ModelPoint(actor, body, $"j_ude_a_{s}", out var shoulder) || !ModelPoint(actor, body, $"j_ude_b_{s}", out var elbow) ||
            !ModelPoint(actor, body, $"j_te_{s}", out var wrist) || !ToSelfModel(actor, world, out var local, stance)) return false;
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
    internal float GrabStretch => 1 + MathF.Max(0, config.LetGoPast / 100f - 0.05f);
}

internal sealed class HandGrips(Settings config, GrabCircles grabCircles, TestToy testToy, HoleSpots holeSpots, PatHands patHands,
    Springs springs, LooseChains looseChains, HandPoser handPoser) {
    internal HandHold NewPlannedHold(Target target, int side, float along, int clicked, bool mirrored, float weight, bool preview,
        HandHold? continuing = null, SurfaceHit clickedHit = default) {
        var hold = HandHold.Planned(side, target, weight, continuing);
        StartGrip(hold, target.Centre, preview, target.Lock);
        if(!float.IsNaN(along)) {
            hold.Grip.GripT = along;
            looseChains.GripFromPose(hold);
        }
        // use the clicked skin point, mirrored for the second hand of a group grab
        var spot = -1;
        SkinCloud? cloud = null;
        if(clicked >= 0 && Skin(target.Actor) is { } found && clicked < found.Vertices.Count) {
            spot = mirrored ? MirroredVertex(found, clicked) : clicked;
            if(spot >= 0) {
                cloud = found;
                var vertex = found.Vertices[spot];
                if(vertex.Kind == ZoneKind.Penis && !float.IsNaN(vertex.T)) hold.Grip.GripT = Math.Clamp(vertex.T, HandPoser.GripMin, HandPoser.GripMax);
            }
        }
        var hit = spot >= 0 && !mirrored ? clickedHit : default;   // (the mirrored hand's spot wasn't clicked: found from its point)
        if(hold.Spot.ClickedVertex != spot || hold.Spot.ClickedCloud != cloud || hold.Spot.ClickedHit != hit) hold.Spot.AnchorWheel = float.NaN;
        hold.Spot.ClickedVertex = spot;
        hold.Spot.ClickedCloud = cloud;
        hold.Spot.ClickedHit = hit;
        return hold;
    }

    /// <summary>Moving the mouse while a hand holds the penis: along the shaft strokes (the hand slides), across it
    /// pulls the shaft with the hand.</summary>
    internal void DragGrip(HandHold hold, Target t, Vector2 mouse, Vector2 startMouse) {
        const float step = 0.02f;
        var at3 = hold.Grip.GripPointWorld;
        if(!GameGui.WorldToScreen(at3, out var at) ||
            !GameGui.WorldToScreen(at3 + Vector3.UnitX * step, out var x) ||
            !GameGui.WorldToScreen(at3 + Vector3.UnitY * step, out var y) ||
            !GameGui.WorldToScreen(at3 + Vector3.UnitZ * step, out var z)) return;
        var move = GrabRules.ScreenToWorldMove((x - at) / step, (y - at) / step, (z - at) / step, mouse - startMouse);
        // measured against the shaft unbent - against the bent one, bending would change what counts as a stroke (and shake)
        var dir = hold.Grip.RestDirWorld.LengthSquared() > 0 ? Vector3.Normalize(hold.Grip.RestDirWorld) :
            hold.Grip.ShaftDirWorld.LengthSquared() > 0 ? Vector3.Normalize(hold.Grip.ShaftDirWorld) : Vector3.UnitZ;
        var along = Vector3.Dot(move, dir);
        hold.Grip.GripT = Math.Clamp(hold.Grip.StartT + along / MathF.Max(hold.Grip.ShaftLength, 0.02f), HandPoser.GripMin, HandPoser.GripMax);
        // across it: the shaft bends like a normal grab (its own spring) - the hand just rides it
        var spring = springs.Of(BodyFor(t.Actor), t.Zone);
        var (offset, turn) = GrabRules.GrabTargets(spring.Zone, GrabMath.ToModel(move - dir * along, t), t.Outward, t.SpinAxis, t.Size, GrabMath.Strength(config) * config.PullLimit);
        spring.BendFrom(t.Outward, t.BodyUp);
        GrabRules.ClampBend(ref turn, t.Outward, t.BodyUp);
        spring.Hold(offset, turn);
    }

    internal void RefreshHold(HandHold? hold) {
        {
            if(hold == null || hold.Releasing) return;
            // (an ear / the tail / a lock of hair: its bones are ours while a hand has it - LooseChains.Bend holds it still and
            // pulls it to the hand. Only a mouse press made that before: a hand on it from anything else - /slappy tail, a
            // pair's - left it playing its own sway, and the hand chased it)
            if(ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair && ObjectAlive(hold.Actor)) springs.Of(BodyFor(hold.Actor), hold.Zone);
            // (the test toy in your hands: its shaft as placed)
            if(testToy.ShaftOf(hold.Actor) is { } toy) {
                PropGrip(hold, toy);
                hold.Part.SurfaceWorld = hold.Grip.GripPointWorld;
                hold.Part.HasTarget = true;
                hold.Part.Size = HandPoser.GripSize;
                return;
            }
            // (fingering her: her pussy's spot - as she has it set up now - nothing of a shaft)
            if(hold.Finger) {
                hold.Grip.FingerHole = holeSpots.For(hold.Actor, hold.Grip.FingerWhich);
                if(handPoser.FingerSpot(hold.Actor, hold.Grip.FingerHole, out var pussyAt, out var pussyIn, out var pussyUp, hold.Grip.FingerWhich)) {
                    hold.Part.SurfaceWorld = pussyAt;
                    hold.Part.OutwardWorld = -pussyIn;
                    hold.Part.UpWorld = pussyUp;
                    hold.Part.HasTarget = true;
                    hold.Part.Size = 1;
                }
                return;
            }
            if(!TargetFor(hold.Actor, hold.Zone, out var t)) {
                // (an ear / the tail / a lock of hair: its grip found all the same - it doesn't need the circle (off the screen
                // with the camera close), and a grip left from frames ago held on to nothing)
                if(ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) looseChains.GripFromPose(hold);
                return;
            }
            hold.Part.SurfaceWorld = t.Centre;
            hold.Part.OutwardWorld = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation));
            hold.Part.UpWorld = Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation));
            hold.Part.HasTarget = true;
            hold.Part.Size = t.Size;
            if(!float.IsNaN(hold.Grip.GripGoal)) {
                // middle-dragged along the shaft: slides there
                // (a pair's stroking hand: quick - its spot comes ~10 times a second, a slow glide never got to the ends of
                // a stroke: small, stuck-looking strokes)
                var step = 1 - MathF.Exp(-Math.Clamp(ImGui.GetIO().DeltaTime, 0, 0.1f) * (hold.Stroking ? 30f : HandPoser.GlideSpeed));
                hold.Grip.GripT += (hold.Grip.GripGoal - hold.Grip.GripT) * step;
                if(MathF.Abs(hold.Grip.GripGoal - hold.Grip.GripT) < 0.002f) { hold.Grip.GripT = hold.Grip.GripGoal; hold.Grip.GripGoal = float.NaN; }
                hold.Grip.StartT = hold.Grip.GripT;
            }
            if(ZoneDef.All[hold.Zone].Kind == ZoneKind.Penis) { GripFromPose(hold); SlapShaftSide(hold); patHands.PatFrame(hold); }
            else if(ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) looseChains.GripFromPose(hold);
            if(config.SnapToSkin) { RequestSkin(hold.Actor); RequestSurface(hold.Actor); }
        }
    }

    /// <summary>A slap on the penis: from the side - the palm flat against the shaft, coming from your side of it.</summary>
    internal void SlapShaftSide(HandHold hold) {
        if(!hold.Slap || ZoneDef.All[hold.Zone].Kind != ZoneKind.Penis || !hold.Grip.HasChain) return;
        var slapperAt = hold.Strike.Slapper;
        if(slapperAt == 0 && SelfActor() is { } me) slapperAt = me.Address;
        if(slapperAt == 0 || !ObjectAlive(slapperAt)) return;
        // (its side: across it, level - square to the shaft and their body's up - the one your slapping hand's on)
        var across = SafeNormal(Vector3.Cross(hold.Grip.ShaftDirWorld, hold.Part.UpWorld), Vector3.UnitX);
        across = SafeNormal(across - hold.Grip.ShaftDirWorld * Vector3.Dot(across, hold.Grip.ShaftDirWorld), across);
        var myRight = Vector3.Transform(-Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, ActorRotation(slapperAt)));
        var handAt = ActorAt(slapperAt) + myRight * (hold.Side == 1 ? 0.25f : -0.25f);
        if(Vector3.Dot(across, handAt - hold.Grip.GripPointWorld) < 0) across = -across;
        hold.Part.OutwardWorld = across;
        hold.Part.SurfaceWorld = hold.Grip.GripPointWorld;
    }

    /// <summary>A new hold: on the penis, the hand starts where it was grabbed (the circle's spot along the shaft).</summary>
    internal void StartGrip(HandHold hold, Vector3 grabbedAt, bool preview = false, string? hoverLock = null) {
        if(hold.Finger) return;   // (fingering her: no shaft to find or measure)
        if(ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) {
            // an ear / the tail / a lock of hair: held a bit past its middle, like a rope
            hold.Grip.GripT = ZoneDef.All[hold.Zone].Kind is ZoneKind.Tail or ZoneKind.Hair ? 0.5f : 0.55f;
            // (a lock of hair: the one being pulled - none yet, the first - named on the hand, so it's still that one while
            // the hand's out of reach and the lock has settled)
            if(hold.Zone == LooseChains.HairZone) {
                var locks = looseChains.HairChains(hold.Actor);
                var requested = preview ? hoverLock : looseChains.PickedHair(hold.Actor);
                var key = requested != null && locks.Exists(c => c.Key == requested) ? requested : locks.Count > 0 ? locks[0].Key : null;
                hold.Wrap.HairLock = key;
                if(!preview && key != null) looseChains.RememberHair(hold.Actor, key);
            }
            looseChains.GripFromPose(hold);
            if(!preview && config.SnapToSkin && SelfActor() is { } self) { RequestSkin(self.Address); RequestSurface(self.Address); }
            return;
        }
        ChainFor(hold);
        var isToy = testToy.ShaftOf(hold.Actor) != null;
        if(!preview && ZoneDef.All[hold.Zone].Kind == ZoneKind.Penis && !isToy) RequestMeasure(hold.Actor);
        if(!preview && config.SnapToSkin && !isToy) {
            RequestSkin(hold.Actor);
            if(hold.Arm.Told != null) return;   // (a pair's told arm: the skin's points are all it needs)
            RequestSurface(hold.Actor);
            if(SelfActor() is { } me) { RequestSkin(me.Address); RequestSurface(me.Address); }   // your own hands' skin too
        }
        if(!hold.Grip.HasChain) return;
        var along = Vector3.Dot(grabbedAt - hold.Grip.ChainBase, hold.Grip.ShaftDirWorld) / MathF.Max(hold.Grip.ShaftLength, 0.02f);
        hold.Grip.GripT = Math.Clamp(along, HandPoser.GripMin, HandPoser.GripMax);
        hold.Grip.GripPointWorld = hold.Grip.ChainBase + hold.Grip.ShaftDirWorld * hold.Grip.ShaftLength * hold.Grip.GripT;
    }

    /// <summary>UI thread: where the hand holds the shaft (that far along the chain as it's drawn - after Customize+
    /// and the like) and which way the shaft runs there. The hand follows the penis, wherever it is.</summary>
    private void GripFromPose(HandHold hold) {
        if(testToy.ShaftOf(hold.Actor) is { } toy) { PropGrip(hold, toy); return; }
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
            if(ShaftCurve.At(points, hold.Grip.GripT, out var curveAt, out var curveDir)) {
                hold.Grip.GripPointWorld = curveAt;
                hold.Grip.ShaftDirWorld = curveDir;
            }
            hold.Grip.ChainIndex = Array.IndexOf(chains, chain);
            hold.Grip.ChainBase = points[0];
            hold.Grip.ChainTip = points[^1];
            hold.Grip.ShaftLength = total;
            hold.Grip.HasChain = true;
            return;
        }
    }

    /// <summary>The test toy's shaft for a hand that holds it: where along it the hand is, which way it runs there, its
    /// ends and length - as a body's own shaft gives them.</summary>
    private static void PropGrip(HandHold hold, PropShaft toy) {
        var points = new List<Vector3>(toy.Points);
        if(points.Count < 2) return;
        var total = 0f;
        for(var i = 1; i < points.Count; i++) total += Vector3.Distance(points[i - 1], points[i]);
        if(total < 1e-4f) return;
        if(ShaftCurve.At(points, hold.Grip.GripT, out var curveAt, out var curveDir)) {
            hold.Grip.GripPointWorld = curveAt;
            hold.Grip.ShaftDirWorld = curveDir;
        }
        hold.Grip.ChainIndex = 0;
        hold.Grip.ChainBase = points[0];
        hold.Grip.ChainTip = points[^1];
        hold.Grip.ShaftLength = total;
        hold.Grip.ShaftScale = 1f;
        hold.Grip.HasChain = true;
    }

    /// <summary>The penis's base and tip (the chain that shows: erect if there is one), for the hand to wrap round.</summary>
    private void ChainFor(HandHold hold) {
        hold.Grip.HasChain = false;
        if(testToy.ShaftOf(hold.Actor) is { } toy) { PropGrip(hold, toy); return; }
        if(ZoneDef.All[hold.Zone].Kind != ZoneKind.Penis) return;
        var chains = ZoneDef.All[hold.Zone].Chains;
        if(chains == null || !Root(hold.Actor, out var at, out var turn, out var scale)) return;
        var body = BodyFor(hold.Actor);
        foreach(var chain in chains) {
            if(!ModelPoint(hold.Actor, body, chain[0], out var start) || !ModelPoint(hold.Actor, body, chain[^1], out var end)) continue;
            hold.Grip.ChainBase = at + Vector3.Transform(start * scale, turn);
            hold.Grip.ChainTip = at + Vector3.Transform(end * scale, turn);
            hold.Grip.HasChain = Vector3.DistanceSquared(hold.Grip.ChainBase, hold.Grip.ChainTip) > 1e-6f;
            if(!hold.Grip.HasChain) return;
            hold.Grip.ShaftLength = Vector3.Distance(hold.Grip.ChainBase, hold.Grip.ChainTip);
            hold.Grip.ShaftDirWorld = Vector3.Normalize(hold.Grip.ChainTip - hold.Grip.ChainBase);
            hold.Grip.GripPointWorld = hold.Grip.ChainBase + hold.Grip.ShaftDirWorld * hold.Grip.ShaftLength * hold.Grip.GripT;
            return;
        }
    }

    private readonly List<Target> scratch = new();

    /// <summary>One part's circle (centre, outward...) on a character, whatever the part toggles say.</summary>
    internal bool TargetFor(nint actor, int zone, out Target target) {
        target = default;
        if(!CameraPosition(out var camera)) return false;
        scratch.Clear();
        // (a hand on the skin itself, or on a hand: found on the mesh - never a circle)
        if((uint)zone >= (uint)ZoneDef.All.Length || ZoneDef.All[zone].Kind is ZoneKind.Skin or ZoneKind.Hand) return false;
        grabCircles.AddTargets(actor, camera, scratch, heldZone: zone);   // (only the part held: not every part's circle for the one)
        foreach(var t in scratch) if(t.Zone == zone) { target = t; return true; }
        return false;
    }
}

internal sealed class HandGrabs(Settings config, Holds holds, HandPlans plans, HandGrips grips, HandPreview handPreview,
    Scene scene, TestToy testToy, Springs springs, Action<nint, nint, int> DpsEnd) {
    private Holds.Slots hands => holds.ActingNow.Hands;

    /// <summary>A grab in hand mode: your nearest hand (both with the group key) takes it, if they reach.
    /// False = out of reach: use the normal mouse grab.</summary>
    internal bool TryStartHands(Target first, Target? second, int? onlySide = null, int clicked = -1, float reachFactor = 1f, SurfaceHit clickedHit = default) {
        var self = SelfActor();
        if(self == null || !plans.TryPlanHands(self, first, second, onlySide, clicked, reachFactor, preview: false, out var plan)) return false;
        var (pick, sides, looseAt) = plan;
        for(var i = 0; i < pick.Count; i++) {
            SlapImpacts.SlapLandsNow(hands[sides[i]]);
            // hand lock: the hand moves on - the part it held (if another) springs back
            // (holding someone's hand: not let go - put aside while this hand's busy, and taken again after: ParkedHandsTick)
            if(hands[sides[i]] is { Releasing: false, Leash: false } holdingHand && ZoneDef.All[holdingHand.Zone].Kind == ZoneKind.Hand &&
               holdingHand.Actor != self.Address && ZoneDef.All[pick[i].Zone].Kind != ZoneKind.Hand) {
                holds.Park(sides[i], holdingHand);
                Log.Trace("hands", $"holding hands: your {new OurText(SideName[sides[i]])} hand's put aside for a grab - taken again after");
            }
            else if(hands[sides[i]] is { } before && (before.Actor != pick[i].Actor || before.Zone != pick[i].Zone)) before.LetPartGo();
            hands.Take(sides[i], grips.NewPlannedHold(pick[i], sides[i], looseAt[i], clicked, i != 0, hands[sides[i]]?.Weight ?? 0, preview: false, clickedHit: clickedHit));
        }
        if(pick.Count == 1) handPreview.RememberHand(sides[0]);
        return true;
    }

    /// <summary>The test hold from the Tuning window: a hand on one of your own parts, until let go.</summary>
    internal void TestHold(int zone, int hand) {
        var self = SelfActor();
        if(self == null || !HandPlans.HandsGrab(ZoneDef.All[zone]) || !grips.TargetFor(self.Address, zone, out var t)) return;
        var side = hand switch { 1 => 0, 2 => 1, _ => HandPlans.HandFor(self.Address, t) };
        // a left cheek / breast: always the left hand, a right one the right hand (the choice only counts for the penis)
        var sideOfPart = GrabMath.SideOf(zone);
        if(sideOfPart >= 0) side = sideOfPart;
        hands.Take(side, HandHold.ForTest(side, self.Address, zone, t, hands[side]?.Weight ?? 0));
        grips.StartGrip(hands[side]!, t.Centre);
        springs.Of(BodyFor(t.Actor), zone).Grab(GrabMath.Strength(config), config.GrabSqueeze);
    }

    /// <summary>The main window's x on a hand: that hand lets go - a hand DPS it's in over (else it'd take hold again), the
    /// test toy put away or down to the other hand.</summary>
    internal void EndHandFromUi(int side) {
        if(side is < 0 or > 1 || hands[side] is not { } hold) return;
        var me = SelfActor()?.Address ?? 0;
        var which = side == 0 ? DpsLeftHand : DpsRightHand;
        foreach(var (from, on, w, _) in scene.Dps) if(on == me && w == which) DpsEnd(from, on, w);
        if(testToy.Held(hold.Actor)) testToy.Drop(side);
        holds.ForgetParked(side);
        hold.LetGo(HandRelease.GrabEnded);
    }

    internal void TestRelease() {
        foreach(var hold in hands) if(hold is { Test: true }) hold.LetGo(HandRelease.Test);
    }

    internal bool TestHolding => hands[0] is { Test: true, Releasing: false } || hands[1] is { Test: true, Releasing: false };
}

// "Grab with hands": your own character reaches out and grabs the part with a hand - the arm bends to put the palm
// just off the surface, facing it, and the fingers curl. Out of reach, the normal mouse grab is used instead.
// Everything is done on your own bones after the game has posed you, like the jiggles.
internal sealed class LiveHands(HandPoser handPoser, Holds holds, HandGrips handGrips, HandOverlay handOverlay, FreeArms freeArms, LooseChains looseChains, Actors ownActors,
    Scene scene, Leaning leaning, Stances stances, SkinNow skinNow, Kissing kissing, KissBones kissBones, Oral oral, Dictionary<string, RemotePlayer> remotes, Perf perf,
    Func<bool> WasGposing, Action<List<nint>> ApplyGposeHands,
    Func<nint, Holds.Slots, bool, bool, bool> HandsWaitForPhone) {
    private Holds.Slots hands => holds.ActingNow.Hands;

    /// <summary>Every frame: where each held part is now (it moves with its animation).</summary>
    internal void RefreshHands() {
        // (pairs' hands that aren't posed this frame - far off, off the screen: nothing looked up for them)
        using(perf.Time("refresh: pairs'"))
            foreach(var remote in remotes.Values) {
                if(remote.Hands[0] == null && remote.Hands[1] == null) continue;
                if(remote.Owner != 0 && HandsDetail(remote.Owner, remote.Hands) >= 2) continue;
                foreach(var hold in remote.Hands) handGrips.RefreshHold(hold);
            }
        foreach(var hold in hands) {
            // (slid onto a breast or the butt, and one of you is a Lalafell now: let go)
            if(hold is { Releasing: false } && GrabMesh.SlidOnto(hold) != ZoneKind.Skin && ObjectAlive(hold.Actor) && LalaGuard(hold.Actor)) hold.LetGo(HandRelease.Guard);
            handGrips.RefreshHold(hold);
        }
    }

    private const float HandsFullWithin = 8f;  // metres from the camera: nearer, hands are posed in full
    internal const float HandsOffBeyond = 25f;   // ...and further than this, not at all

    /// <summary>How much of someone's hands is posed this frame: 0 in full, 1 without the fine work, 2 not at all - by
    /// how far from the camera they and what they hold are, and whether any of it is on the screen. Yours, and anything
    /// on you: always in full.</summary>
    internal static unsafe int HandsDetail(nint actor, Holds.Slots set) {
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

    // a mouth moves its owner, or who it's on: the hands of those, and any hand on them, are put on after it (Kiss.cs, Oral.cs) - once, on the
    // bodies as it left them. (Legs: they may take their owner's legs and back to what they hold. Ready: those are there already, or go with the lean.)
    private readonly record struct Waiting(nint Who, Holds.Slots Set, bool Local, bool Cheap, bool Legs, bool Ready);
    private readonly List<Waiting> handsAfterKiss = new();
    private readonly HashSet<nint> waiting = ByAddress.Set();   // (whose hands wait: one on their arm waits too)

    /// <summary>(Before the hands, a part of its own:) what they left for the parts after them the frame before. Those go on while
    /// the hands are left out after errors, and would take it for this frame's.</summary>
    internal void ForgetWaiting() {
        handsAfterKiss.Clear();
        waiting.Clear();
    }

    /// <summary>A mouth moves their body this frame.</summary>
    private bool MouthMoves(nint who) => leaning.Has(who) || kissing.InPose(who) || scene.Kisses.Lips(who) || scene.Mouths.By(who) || oral.By(who);

    private void FindWaiting() {
        waiting.Clear();
        if(scene.Kisses.Count == 0 && kissing.Count == 0 && scene.Mouths.Count == 0 && !oral.Any && !leaning.Any) return;
        for(bool more = true; more;) {
            more = false;
            if(SelfActor() is { } self) more |= Finds(self.Address, hands);
            foreach(var remote in remotes.Values) if(remote.Owner != 0) more |= Finds(remote.Owner, remote.Hands);
            foreach(var (who, set) in holds.Others) more |= Finds(who, set);
        }

        bool Finds(nint who, Holds.Slots set) => !waiting.Contains(who) && MouthWants(who, set) && waiting.Add(who);
    }

    /// <summary>A mouth moves them or somebody they hold. (A leash alone: its hand's where the arm hangs.)</summary>
    private bool MouthWants(nint who, Holds.Slots set) {
        foreach(var h in set) if(h is { Leash: false } && (MouthMoves(who) || h.Actor != who && (MouthMoves(h.Actor) || waiting.Contains(h.Actor)))) return true;
        return false;
    }

    /// <summary>Put off till the mouths are done. True: not posed now.</summary>
    internal bool WaitForKiss(nint who, Holds.Slots set, bool local, List<nint> followed, bool cheap = false, bool legs = true) {
        if(MouthWants(who, set)) {
            // (a mouth that has their legs: the body goes to what the hands hold with its lean)
            var late = stances.LegsForLips(who);
            var one = new Waiting(who, set, local, cheap, legs, !late);
            using(var scope = ActingFor(one).Begin()) handPoser.ReadyHandSet(who, set, local, followed, legs, !late);
            handsAfterKiss.Add(one);
            return true;
        }
        if(!HandsAfterKissFor(who, set)) return false;
        handsAfterKiss.Add(new(who, set, local, cheap, false, true));
        return true;
    }

    // (the actor whose hands the mouse has: as its own, as yours are - Actors.cs)
    private Acting ActingFor(in Waiting one) =>
        one.Local && one.Who == ownActors.HandsShown && ownActors.HandsObject is { } asActor && asActor.Address == one.Who ? new(one.Set, asActor) : holds.ActingNow;

    /// <summary>(In a mouth's lean, their legs where it has them) the back bowed to what their hands hold.</summary>
    internal unsafe bool BowUnderLips(nint who, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Quaternion headWas, HashSet<int> touched) {
        foreach(var one in handsAfterKiss)
            if(one.Who == who && one.Legs && !one.Ready) {
                using var scope = ActingFor(one).Begin();
                return stances.BowUnderLips(who, body, pose, one.Set, headWas, touched);
            }
        return stances.BowUnderLips(who, body, pose, null, headWas, touched);
    }

    /// <summary>...and turned to it.</summary>
    internal unsafe bool TurnUnderLips(nint who, Body body, FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, Quaternion headWas, HashSet<int> touched) {
        var turned = false;
        for(var i = 0; i < handsAfterKiss.Count; i++) {
            var one = handsAfterKiss[i];
            if(one.Who != who || one.Ready) continue;
            handsAfterKiss[i] = one with { Ready = true };
            using var scope = ActingFor(one).Begin();
            turned |= handPoser.TurnUnderLips(who, body, pose, one.Set, one.Local, one.Legs, headWas, touched);
        }
        return turned;
    }

    /// <summary>(The mouths are done) one that had their legs has let go of them: the hands have them again.</summary>
    internal void ReadyLeft(List<nint> followed) {
        for(var i = 0; i < handsAfterKiss.Count; i++) {
            var one = handsAfterKiss[i];
            if(one.Ready || !ObjectAlive(one.Who)) continue;
            handsAfterKiss[i] = one with { Ready = true };
            using var scope = ActingFor(one).Begin();
            handPoser.ReadyHandSet(one.Who, one.Set, one.Local, followed, one.Legs, true);
        }
    }

    internal bool HandsAfterKissFor(nint actor, Holds.Slots set) {
        var kissed = kissing.InPose(actor) || scene.Stances.Has(actor);
        // (a mouth on a shaft or a pussy: crouched or kneeling for it after the hands - a hand on your own shaft or pussy
        // meanwhile reaches it where the body's gone down to, not where it stood)
        // (...till it has let go of the body altogether: still easing out once it's over)
        var mouth = scene.Mouths.Has(actor) || oral.Involves(actor);
        if(!kissed && !mouth) return false;
        foreach(var h in set) {
            if(h is not { Leash: false }) continue;
            if(kissed && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor != actor) return true;
            if(h.Actor == actor && h.Stroking && !h.Releasing) return true;
        }
        return false;
    }

    /// <summary>The hands put off till after the kiss (see above): posed now, the bodies as the kiss left them.</summary>
    internal void HandsAfterKiss() {
        if(handsAfterKiss.Count == 0) return;
        using var lent = Spare.List(out List<nint> followed);
        // (read as they are from here on, not as they were drawn last frame)
        foreach(var one in handsAfterKiss) {
            BodyFor(one.Who).FinalFrame = renderFrame;
            foreach(var h in one.Set) if(h != null && ObjectAlive(h.Actor)) BodyFor(h.Actor).FinalFrame = renderFrame;
        }
        foreach(var one in handsAfterKiss)
            if(ObjectAlive(one.Who)) using(perf.Time("hands: after the kiss")) {
                skinNow.Forget(one.Who);
                foreach(var h in one.Set) if(h != null && h.Actor != one.Who) skinNow.Forget(h.Actor);
                using var scope = ActingFor(one).Begin();
                handPoser.ApplyHandSet(one.Who, one.Set, one.Local, followed, false, true, one.Cheap);
            }
        handsAfterKiss.Clear();
        foreach(var who in followed) kissBones.MarkDone(who);   // (noted with the kiss's: kissBones.KissRecord)
    }

    internal unsafe void ApplyHands() {
        handOverlay.Clear();
        using var lent1 = Spare.List(out List<nint> followed);
        FindWaiting();
        // (a body a phone turns: after it - PhoneHands.cs. Later still, if a mouth has who they hold)
        bool Later(nint who, Holds.Slots set, bool local, bool cheap) =>
            HandsAfterKissFor(who, set) && WaitForKiss(who, set, local, followed, cheap) || HandsWaitForPhone(who, set, local, cheap) || WaitForKiss(who, set, local, followed, cheap);
        if(holds.AnyHand) {
            var self = SelfActor();
            // (going into GPose, your copy there turns up some frames later: they're kept for it first - GposeSaveHands, in the UI after this)
            if(self == null) { if(Client.IsGPosing == WasGposing()) hands.Clear(); }
            else if(Later(self.Address, hands, true, false)) { }
            else using(perf.Time("hands: yours")) handPoser.ApplyHandSet(self.Address, hands, true, followed, true);
        }
        // paired players' hands (sync): the same, on their characters
        // (off the screen or far from the camera: not posed at all; some way off: posed, without the fine work - the
        // fingers wrapped, the hand stuck to the skin's own points. Anything with you in it: always in full)
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && (remote.Hands[0] != null || remote.Hands[1] != null)) {
                var detail = remote.Hands.PairDetail;
                if(detail == 2) { HandsUnseen(remote.Owner, remote.Hands); continue; }
                if(Later(remote.Owner, remote.Hands, false, detail == 1)) continue;
                perf.PairPosed(detail == 1);
                using(perf.Time("hands: pairs'")) handPoser.ApplyHandSet(remote.Owner, remote.Hands, false, followed, true, cheap: detail == 1);
            }
        // (GPose: the other actors' grabs, kept)
        using(perf.Time("hands: gpose")) ApplyGposeHands(followed);
        // hands being held: their arms come to meet the hand holding them
        using(perf.Time("hands: partners find")) holds.UpdatePartners(holds.ActingNow, remotes);
        foreach(var (who, set) in holds.Partners)
            if((set[0] != null || set[1] != null) && HandsDetail(who, set) is var detail) {
                if(detail == 2) { HandsUnseen(who, set); continue; }
                if(WaitForKiss(who, set, false, followed, detail == 1, legs: false)) continue;
                using(perf.Time("hands: held ones' arms")) handPoser.ApplyHandSet(who, set, false, followed, cheap: detail == 1);
            }
        // (an elbow swung by hand with nothing held: recorded too - or what changes the arm after us is taken for a new pose, and swung again)
        freeArms.FollowFreeElbows(followed);
        // (the rebuilt arm: Customize+'s changes to you known all the time - there from a hold's first frame)
        if(!Client.IsGPosing && Objects.LocalPlayer is { } you && !followed.Contains(you.Address)) followed.Add(you.Address);
        // the bones as we leave them (the hands' owners, and whoever is held): compared with how they're drawn, for Customize+ & co
        using(perf.Time("hands: C+ record")) foreach(var a in followed) { RecordPre(a); Follow(a); }
    }

    /// <summary>A pair's hands not posed this frame (off the screen, far off): only their time goes on - a slap that's over
    /// by then is over, not played once you look; one let go of is gone once it would be.</summary>
    private void HandsUnseen(nint owner, Holds.Slots set) {
        for(var side = 0; side < 2; side++) {
            if(set[side] is not { } hold) continue;
            hold.OwnerOut = PassedOut.Is(owner);
            if(hold.Slap) { if(HandPoser.SlapStep(hold, lastDt)) hold.Strike.SlapImpact = null; }
            else hold.Weight = Math.Clamp(hold.Weight + (hold.GoesBack ? -lastDt / ReleaseTime : lastDt / HandPoser.ReachTime), 0, 1);
            if(!hold.Releasing || hold.Weight > 0) continue;
            set.Drop(side);
            if(hold.Zone == LooseChains.HairZone) looseChains.ForgetHairIfFree(hold.Actor);
        }
    }
}

internal sealed class HandReach(Settings config, Scene scene, Holds holds, Kissing kisses, Leading leading,
    Springs springs, LooseChains looseChains) {
    /// <summary>Out of reach: the part springs back, its pull kept to put back.</summary>
    private void LetPartGoForNow(HandHold hold) {
        if(!bodies.TryGetValue(hold.Actor, out var body) || body.Springs[hold.Zone] is not { } spring) return;
        hold.Part.KeptOffset = spring.OffsetTarget;
        hold.Part.KeptTurn = spring.TurnTarget;
        hold.Part.KeptBulge = spring.BulgeTarget;
        spring.LetGo();
    }

    /// <summary>Back in reach: the part is held and pulled again as it was.</summary>
    private void TakePartAgain(HandHold hold) {
        springs.Of(BodyFor(hold.Actor), hold.Zone).Hold(hold.Part.KeptOffset, hold.Part.KeptTurn, hold.Part.KeptBulge);
        // (a lock of hair: that one pulled again - the one this hand has)
        if(hold.Wrap.HairLock != null && hold.Zone == LooseChains.HairZone) looseChains.PickHair(hold.Actor, hold.Wrap.HairLock, hold);
    }

    /// <summary>Out of the arm's reach, or turned away: let go of for now, and taken again once it's back.</summary>
    internal unsafe void KeepOrLetGo(HandSolve solve) {
        var set = solve.Set;
        var (actor, body, local, preview, dt, rootAt, rootTurn, rootScale) = (set.Actor, set.Body, set.Local, set.Preview, set.Dt, set.RootAt, set.RootTurn, set.RootScale);
        var pose = set.Pose;
        var (hold, side, def) = (solve.Hold, solve.Side, solve.Def);
        // out of your arm's reach (they walked off): let go for now - the part springs back - and take hold again
        // once they're back in reach (a bit inside it: no flickering at the edge)
        // (and someone else round behind you - you turned away: the same)
        if(!preview && !hold.Test && !hold.Slap && solve.Reach > 0) {
            var turnedAway = 0f;
            var kissing = kisses.Weight(actor) is > 0.01f;
            // (how far past what a shoulder does this reach takes it - let go of past it, taken again only well
            // inside it: no flickering at the edge. Not holding hands - that's its own - nor leaning into a kiss)
            // (nor a plain hold - a hand on the skin, breasts, butt: by the shoulder as posed, a hand on your own back let go
            // and took hold again every two or three seconds. By the distance alone, and turning away. Not a slap or a tap)
            var plain = !solve.Grip && !solve.LooseGrip && !solve.Fingering && !hold.Slap && !hold.Pat;
            var noShoulderCheck = def.Kind == ZoneKind.Hand || kissing || plain;
            var shoulderOver = 0f;
            if(!noShoulderCheck && body.Rig?.PlacedArms is { } pair) {
                // (both as written: a turn of the collarbone doesn't count against the shoulder)
                var upper = pair.Pose.Bones[solve.Upper];
                if(Read(pose, solve.Upper, out _, out var turn) && Read(pose, upper.Parent, out _, out var parent))
                    shoulderOver = Ape.Posing.ArmPlacer.ShoulderOver(upper.Reference.Rotation, Quaternion.Inverse(parent) * turn,
                        Ape.Posing.JointLimits.Measured(side == 0 ? "j_ude_a_l" : "j_ude_a_r")!.Value, hold.Away ? ArmsHeldBack.Room - 10f : ArmsHeldBack.Room);
            }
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
                var to = solve.PalmTarget - from;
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
                    if((side == 0 ? lateral > -acrossMost : lateral < acrossMost) || (local && leading.ByTail(hold.Actor))) turnedAway = 0;
                }
            }
            if(def.Kind == ZoneKind.Hand && hold.Joined.MeetOnBody) turnedAway = 0;
            // (crouched or knelt to it - KissLegs.cs: the body's been turned and bowed to the spot, its chest faces the floor;
            // which way that points says nothing of whether they're turned away)
            var crouched = scene.Stances.Of(actor);
            if(crouched != null && crouched.W > 0.05f) turnedAway = 0;   // (an arm round them: behind them is where it goes)
            // (an ear / the tail / a lock of hair: never for the shoulder's range either, let go or taken again - the
            // elbow swings round to whichever side of it the hand can take it from, often the shoulder's edge, and it
            // bends to meet the hand: only the distance (and turning away) lets go)
            // (your own body - your head, your back: never for the shoulder's range either. It's always there to reach;
            // at the range's edge the hand came off, dropped to your side and went back up, over and over)
            // (an elbow swung round by its owner: theirs to put there, the hand stays)
            var noShoulder = hold.Actor == actor || hold.Arm.ElbowTwist != 0 || def.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair;
            // (a pair's hand on the tail / a lock of hair that they say they have: their screen lets go of it, not this one.
            // Here it's measured against the part as it hung before it's pulled to them - it let go at once and never took
            // hold again)
            var theirs = !local && hold.Wrap.PairHolds;
            if(!hold.Away) {
                // (and you on a mount: someone else's let go of while you ride - they're on the seat behind
                // you, or gone till you get off)
                // (both their hands: they come round to face you - out of reach for a moment meanwhile)
                var letGo = def.Kind == ZoneKind.Hand && holds.FacingPair(actor, hold.Actor) ? 0.8f : config.LetGoPast / 100f;
                // (leaning in to a kiss: the lean comes after this in the frame - what's too far from the shoulder
                // standing up is in reach once leant; the kiss puts the hand on it)
                // (fingering yourself: never let go for the shoulder's range - only for the distance; reaching down
                // to yourself it's at its edge, and the hand came off and back every second or two)
                var shoulderOff = shoulderOver > 0f && !noShoulder;
                var tooFar = solve.Distance > solve.Reach * (1 + letGo) && !kissing;
                var riding = local && hold.Actor != actor && SelfRiding();
                var off = !theirs && (tooFar || turnedAway > config.FaceAwayAngle || shoulderOff || riding);
                // (on the way down to it - the legs are still taking the body there: not let go of meanwhile)
                if(crouched != null && crouched.KissedFrame == renderFrame && crouched.To.Ok && crouched.To.Miss < 0.05f && turnedAway <= config.FaceAwayAngle) off = false;
                hold.Arm.FarFor = off ? hold.Arm.FarFor + Math.Clamp(dt, 0, 0.1f) : 0;
                if(hold.Arm.FarFor > 0.3f) {
                    hold.Away = true;
                    hold.Arm.AwayWhy = FormattableString.Invariant($"{(tooFar ? $"too far ({solve.Distance:0.00} of {solve.Reach * (1 + letGo):0.00}) " : "")}{(turnedAway > config.FaceAwayAngle ? $"turned away {turnedAway:0}° " : "")}{(shoulderOff ? $"shoulder {shoulderOver:0}° past " : "")}{(riding ? "riding " : "")}").TrimEnd();
                    if(!hold.Finger) LetPartGoForNow(hold);   // (fingering: no part pulled to let go of)
                    if(local) Log.Trace("hands", $"let go for now (side {side}): distance {solve.Distance:0.000} reach {solve.Reach:0.000} (past by {letGo:0.00}), turned away {turnedAway:0}° (most {config.FaceAwayAngle:0}), shoulder past its range by {shoulderOver:0}°, riding {SelfRiding()}, self {hold.Actor == actor}, target {solve.PalmTarget}");
                }
            } else if(theirs || (solve.Distance < solve.Reach * (1 + config.LetGoPast / 100f - 0.13f) || kissing) && turnedAway < config.FaceAwayAngle - 10 && (shoulderOver <= 0f || noShoulder) &&
                !(local && hold.Actor != actor && SelfRiding())) {
                hold.Away = false; hold.Arm.FarFor = 0;
                if(!hold.Finger) TakePartAgain(hold);
            }
        }
    }
}

internal sealed class HandOverlay(Settings config, Func<bool> ShowSkin,
    Func<Body, PoseView, nint, int, HashSet<int>?, List<Vector3>, int> HandSkin) {
    /// <summary>What a hand did last frame, for the debug overlay (world space).</summary>
    internal struct HandDebug {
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

    private readonly HandDebug[] handDebug = new HandDebug[2];
    internal HandDebug At(int side) => handDebug[side];

    internal void Clear() {
        for(var i = 0; i < 2; i++) handDebug[i].Valid = false;
    }

    /// <summary>For the log and the test views.</summary>
    internal unsafe void NoteHand(HandSolve solve, List<Vector3> handPoints) {
        var set = solve.Set;
        var (actor, body, local, preview, rootTurn, rootScale) = (set.Actor, set.Body, set.Local, set.Preview, set.RootTurn, set.RootScale);
        var pose = set.Pose;
        var (hold, side, def) = (solve.Hold, solve.Side, solve.Def);
        // (an ear / the tail / a lock of hair, for reading a test back: twice a second a hand - how the hand's turned
        // against how it was wanted (palm 1: as wanted, -1: turned right round), the arm, and why it's off if it is)
        if(!preview && solve.LooseGrip && LoggingOn && (DateTime.UtcNow - hold.Wrap.LooseLogAt).TotalSeconds >= 0.5) {
            hold.Wrap.LooseLogAt = DateTime.UtcNow;
            var palmAs = Vector3.Dot(SafeNormal(solve.PalmFacing, Vector3.UnitZ), SafeNormal(solve.PalmFace, Vector3.UnitZ));
            Log.Trace("hands", $"loose: {(local ? "your" : "a pair's")} {(side == 0 ? "left" : "right")} hand on {(hold.Actor == actor ? "own" : "their")} {new OurText(def.Name)}{(hold.Wrap.HairLock != null ? $" ({hold.Wrap.HairLock})" : "")} at {hold.Grip.GripT:0.00}, fingers {(hold.Wrap.LooseFingers >= 0 ? "+" : "-")}, palm as wanted {palmAs:0.00}, distance {solve.Distance:0.00} of {solve.Reach:0.00}{(hold.Away ? $", away: {hold.Arm.AwayWhy}" : "")}");
        }
        var tube = solve.Tube.GetValueOrDefault();
        // (what only the test views show - texts, the skin as dots - only while one's open: DrawHandDebug, DrawSkin)
        var debugged = local && config.HandDebug;
        if(debugged || local && ShowSkin()) HandSkin(body, pose, actor, side, null, handPoints);
        if(local) handDebug[side] = new HandDebug {
            Valid = true, Shoulder = set.ToWorld(solve.Shoulder), Elbow = set.ToWorld(solve.NewElbow), Wrist = set.ToWorld(solve.Reached),
            Target = set.ToWorld(solve.PalmTarget), Surface = set.ToWorld(solve.Surface), PalmCentre = set.ToWorld(solve.PalmAt),
            PalmNormal = Vector3.Normalize(Vector3.Transform(solve.PalmFacing, rootTurn)),
            Reach = solve.Reach * rootScale.Y, Distance = solve.Distance * rootScale.Y, InReach = solve.Distance <= solve.Reach,
            Tube = solve.Tube != null, TubeAt = set.ToWorld(tube.At), TubeDir = Vector3.Normalize(Vector3.Transform(tube.Dir, rootTurn)),
            TubeRadius = tube.Radius * rootScale.Y,
            SkinInfo = !debugged || !config.SnapToSkin ? string.Empty : solve.OnSkin
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"skin: {(solve.Grip ? $"shaft {tube.Radius * rootScale.Y * 200:0.0} cm thick here" : $"{solve.Contact.Points.Length} skin pts round the hand")}, palm skin {(solve.MeasuredDepth > 0 ? $"{solve.MeasuredDepth * rootScale.Y * 100:0.0} cm deep" : "unknown")}, Customize+ moves your hand {Vector3.Distance(solve.PalmAt, Vector3.Transform(solve.PalmAt, solve.HandDelta)) * rootScale.Y * 100:0.0} cm")
                : "skin: not on it (not read yet / none near)",
            ContactPoints = debugged ? DebugPoints(solve.Contact.Points, 150, set.ToWorld) : null,
            HandPoints = debugged && handPoints.Count > 0 ? DebugPoints(CollectionsMarshal.AsSpan(handPoints), 150, set.ToWorld) : null,
            DrawnHand = ShowSkin() ? CaptureHand(handPoints, solve.HandDelta, set.ToWorld) : null,
            TubeNote = debugged && solve.Tube != null ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"tube {tube.Radius * rootScale.Y * 200:0.0} cm thick = {(MeasuredRadius(hold.Actor) > 0 ? $"measured {MeasuredRadius(hold.Actor) * 200:0.0} x fit {config.PenisFit:0.00}" : $"setting {config.PenisRadius * 200:0.0}")} x scale {hold.Grip.ShaftScale:0.00}{(tube.Slope != 0 ? $" - by its rings here, tapering {tube.Slope:0.00}" : string.Empty)}") +
                (MeasuredRadius(hold.Actor) > 0 ? string.Empty : $"\n{(measuring.ContainsKey(hold.Actor) ? "measuring..." : measureNote)}") : string.Empty,
        };
    }

    /// <summary>Your hand's skin points as they end up drawn: our pose (fingers wrapped) with Customize+'s change on top.</summary>
    private static Vector3[]? CaptureHand(List<Vector3> points, Matrix4x4 delta, Func<Vector3, Vector3> toWorld) {
        if(points.Count == 0) return null;
        var result = new Vector3[points.Count];
        for(var i = 0; i < points.Count; i++) result[i] = toWorld(Vector3.Transform(points[i], delta));
        return result;
    }

    private static Vector3[] DebugPoints(ReadOnlySpan<Vector3> points, int most, Func<Vector3, Vector3> toWorld) {
        var step = Math.Max(1, points.Length / most);
        var result = new List<Vector3>();
        for(var i = 0; i < points.Length; i += step) result.Add(toWorld(points[i]));
        return result.ToArray();
    }

    /// <summary>Test mode: the arm, the target and the palm's facing drawn over the game.</summary>
    internal void DrawHandDebug() {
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

/// <summary>What the hands have posed so far this frame. The phone and the other arms start from there.</summary>
internal sealed class HandFrame(Scene scene, Dictionary<nint, HashSet<int>> posed,
    Func<Body, nint, int, hkQsTransformf, hkQsTransformf> StartLowered,
    Action<Body, nint, int, hkQsTransformf, hkQsTransformf, bool> RememberLowered) {
    private readonly Dictionary<nint, HashSet<int>> handsPosedNow = posed;
    private volatile bool selfTargeting;   // (you have someone targeted - from the game's update)

    internal bool SelfTargeting => selfTargeting;
    internal void NoteTarget(bool targeting) => selfTargeting = targeting;
    internal void ClearPosed() => handsPosedNow.Clear();

    internal HashSet<int> Claim(nint actor) {
        if(!handsPosedNow.TryGetValue(actor, out var bones)) handsPosedNow[actor] = bones = new HashSet<int>();
        return bones;
    }

    /// <summary>(Later in the frame than the hands) a bone's start: as the hands left it if they posed it this frame,
    /// else put back as the game had it.</summary>
    internal hkQsTransformf StartAfterHands(Body body, nint actor, int index, hkQsTransformf current) =>
        scene.Posed.Has(actor, index) ? current : StartLowered(body, actor, index, current);

    /// <summary>(Later in the frame than the hands) what was written on top of what: a bone the hands posed keeps the
    /// game's pose under it as the hands had it.</summary>
    internal void RememberAfterHands(Body body, nint actor, int index, hkQsTransformf start, hkQsTransformf result, bool touched) {
        if(scene.Posed.Has(actor, index)) {
            if(touched && body.Last.TryGetValue(index, out var handsHad) && handsHad.Valid)
                body.Last[index] = new Written { Valid = true, Base = handsHad.Base, Result = result };
            return;
        }
        RememberLowered(body, actor, index, start, result, touched);
    }
}
