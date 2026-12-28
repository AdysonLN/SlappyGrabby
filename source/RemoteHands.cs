using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using TrunkLean = Ape.TrunkLean;
using static GrabbySlappy.StrokeSettings;

namespace GrabbySlappy;

/// <summary>Each part of a pair's state is read on its own. A failure costs only that part, and is said once per pair and part.</summary>
internal sealed class StateIn(StateIn.Part[] parts) {
    /// <summary>Named state-packet deserializer callback for one feature of a paired player.</summary>
    internal readonly record struct Part(string Name, Action<RemotePlayer, JsonElement> Read);
    private readonly HashSet<string> failedSaid = new();

    internal void Read(RemotePlayer remote, JsonElement state) {
        foreach(var part in parts) {
            try { part.Read(remote, state); }
            catch(Exception ex) {
                if(failedSaid.Add($"{remote.Uid} {part.Name}")) Log.Warning(ex, $"[sync] {APair(remote.Uid)}: their {part.Name} couldn't be read - the rest is taken");
            }
        }
    }

    internal void Skipped(string uid, Exception ex) {
        if(!failedSaid.Add(uid)) return;
        if(uid.Length == 0) Log.Warning($"[sync] a message couldn't be read - skipped ({ex})");
        else Log.Warning($"[sync] {APair(uid)} sent something unreadable - skipped ({ex})");
    }
}

/// <summary>These words belong inside each hold. The lean goes once for both arms (ArmLeanState).</summary>
internal static class ArmSync {
    internal static void Write(StringBuilder text, HandHold hold) {
        // (a click the measured arm may take: said before it's settled, or theirs would start with a plain one)
        if((hold.Arm.NewArm == null && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin ? ToldArm.None : hold.Arm.Told) is { } arm) {
            text.Append(",\"na\":"); arm.Write(text);
            if(hold.Arm.Meet != default) text.Append(",\"nm\":[").Append(F(hold.Arm.Meet.X)).Append(',').Append(F(hold.Arm.Meet.Y)).Append(',').Append(F(hold.Arm.Meet.Z)).Append(']');   // (your other arm come to meet it: ArmMeet.cs)
        }
        if(hold.Arm.GraspTold is { } grasp && (hold.Arm.Grasp == true || grasp == ToldGrasp.Waiting)) { text.Append(",\"ng\":"); grasp.Write(text); }   // (a hand DPS by its grasp: HandGrasp.cs)
    }

    internal static (ToldArm? Arm, Vector3 Meet, ToldGrasp? Grasp) Read(JsonElement hold) =>
        (ToldArm.Read(hold), ReadMeet(hold), ToldGrasp.Read(hold));
}

// Sync, part 2: your hands go to your pairs, theirs come to you.
//
// Sent (in "state", about 10 times a second at most, only when something changed):
//   {"v":1,"h":[{"s":side,"to":"self" | character hash,"z":zone,"g":grip along the penis,"c":[x,y,z] the clicked spot
//     (rest pose, the part's model space) or null,"w":wheel,"p":[offset xyz, turn xyz, bulge] the part's pull}, ...]}
// Received: the same from a pair - their character's arms are posed onto what they hold, exactly like yours are.
internal sealed class WantedHold {
    public int Side, Zone;
    public string To = string.Empty;
    public bool FingerAnal, Against;   // (fingering the butthole; their two hands stroking against each other)
    public float Grip = float.NaN, Wheel, Elbow;
    public int GripFrom;
    public bool Stroking;
    public float Tilt = float.NaN;
    public float Speed = float.NaN, Amount, Phase;
    public Vector2 Nudge;
    public int PatMode;         // (stroking: 0 by itself, 1 always stroked, 2 always tapped - "pk")
    public Vector3 PatTurn;     // (tapping a flaccid penis: the hand turned round them / tilted / rolled, degrees - "pt")
    public float FingerHigh;    // (fingering: up her - its own key, "gh": an older client takes "gn" only as two)
    public float Thick;
    public bool ThumbToBase;
    public bool Finger;         // (a hand DPS fingering her - no shaft: her pussy's spot)
    public Vector3? Clicked;
    public ToldArm? Arm;        // (the rebuilt arm: as they told it, "na" - ArmTold.cs)
    public Vector3 Meet;        // (...on their own other arm: how that comes to meet it, "nm" - ArmMeet.cs)
    public ToldGrasp? Grasp;    // (a hand DPS by its grasp: as they told it, "ng" - HandGrasp.cs)
    public Vector3 PullOffset, PullTurn;
    public float PullBulge;
    public bool Leash;          // (never set: in what Contracts has recorded of a pair's holds)
    public int SlapId;          // (a slap by hand - which one; 0: a hold)
    public bool SlapGroup;
    public bool Waits;          // (a hand on a hand, not agreed to yet - "wt")
    public bool TailDrag;       // (dragging them by the tail - "td": not a plain hold - TailDrag.cs)
    public string HairLock = string.Empty;   // (a lock of hair: which - its tip bone, "hb")
    public Vector3? HeldSpot;                // (the tail / a lock of hair: where they have the held spot of it, "hd")
    public bool HasIt;                       // (...and their hand has it now, not let go of for now: "hk")
}

/// <summary>A pair's leash on someone, as they said ("mself": their own minion).</summary>
internal sealed class WantedLeash {
    public string To = string.Empty;
    public int Side, Slot;
    public string Skin = LeashSkinClassic;
    public bool CuffFront, Crotch, Ok;
    public Vector3? Nipple, Minion;
    public float NippleOut;
    public float Length = 1;
    public Vector3? Spot;
    public float SpotOut;
    public bool Balloon;
}

/// <summary>Whom a pair carries, and whose carrying they take (Carry.cs).</summary>
internal sealed class CarrySide {
    public readonly List<(string To, int Kind, int Slot, CarryFit? Fit)> Carries = new();   // whom they carry (each: that character's hash), how, and in which place round them
    public bool Said;                                   // (you're one of them, and you've been told)
    public readonly HashSet<string> Accepts = new();    // whose carrying they accept, right now
    public readonly HashSet<string> Denies = new();
    public readonly HashSet<string> NotThatWay = new();   // (whose 18+ way of carrying them they haven't said yes to: carried as a bride till they do)
    public readonly HashSet<string> TailOnly = new(), CarryOnly = new();   // (...of those they accept: only to be dragged by the tail - only to be carried)

    public bool Has(string ident) {
        foreach(var c in Carries) if(c.To == ident) return true;
        return false;
    }
}

/// <summary>Whose something somebody has turned off - "*": everyone's but those allowed.</summary>
internal sealed record RefusedBy(HashSet<string> Denies, HashSet<string> Allows) {
    internal bool Refuses(string ident) => Denies.Contains(ident) || (Denies.Contains("*") && !Allows.Contains(ident));
}

/// <summary>Synced state container for one paired player, holding their actor link and per-feature sync sides.</summary>
internal sealed class RemotePlayer {
    public string Uid = string.Empty;                    // their sync code
    public string Ident = string.Empty;                  // (their character's hash)
    public nint BoundActor;                              // actual local actor, before any display copy
    public nint Owner { get; private set; }              // their character here (0: not around)
    public int Status;                     // (what's over their name, 0: nothing - CharacterStatus.cs)
    public readonly AnimSide Anim = new();               // another plugin's animations with them (AnimSync.cs)
    public readonly FightSide Fight = new();             // their side of a fight (Fight.cs)
    public readonly CarrySide Carry = new();             // whom they carry, whose carrying they accept (Carry.cs)
    public readonly DpsSide Dps = new();                 // their spots, and whose theirs is in (Dps.cs)
    public readonly HandSlots Hands = new();

    internal GrabsSide Grabs = new();
    internal GamesSide Games = new();
    internal HoldingSide Holding = new();
    internal ConsentSide Consent = new();
    internal WalkSide Walk = new();
    internal LeashesSide Leashes = new();
    internal KissSide Kiss = new();
    internal HugSide Hug = new();
    internal UndressSide Undress = new();
    internal SpeedSide Speed = new();
    internal MouthSide Mouth = new();
    internal BodySide Body = new();
    internal BreastsSide Breasts = new();
    internal SoftSide Soft = new();
    internal ClimaxSide Climax = new();
    internal LiquidsSide Liquids = new();
    internal CagesSide Cages = new();
    internal ExpressionSide Expression = new();
    internal SoundsSide Sounds = new();
    internal DanglesSide Dangles = new();
    internal JigglesSide Jiggles = new();
    internal CrouchingSide Crouching = new();
    internal StandingSide Standing = new();
    internal DrinkSide Drink = new();
    internal PassingOutSide PassingOut = new();
    internal ToysSide Toys = new();
    internal PropsSide Props = new();
    internal PhoneSide Phone = new();
    internal SignsSide Signs = new();
    internal EmoteSide Emote = new();

    internal static RemotePlayer ForStyle(nint actor) => new() { Owner = actor };

    internal void ShowOn(nint actor, nint copy) {
        BoundActor = actor;
        Owner = copy != 0 ? copy : actor;   // (walking with you as a copy: their hands drawn on the copy)
    }

    // (a leash with nobody holding it is read as somebody's. Keep who they were and what they
    // asked for: RemoteHands puts it back if the same one comes into sight again)
    internal void ClearOwner() {
        Hands.Clear();
        if(Leashes.LeashLines.Count != 0) Leashes.LeashLines = new();
        Owner = 0;
    }

    internal struct GrabsSide {
        public GrabsSide() { }
        internal readonly float[] FreeSwing = new float[2];   // (their elbows, by hand: ElbowHandle.cs, FreeElbow.cs)
        internal bool HairOff;                                 // (their hair can't be grabbed)
        internal bool GrabTwist = true;                        // (they turn toward what they grab)
        internal TrunkLean Lean;                               // (their upper body leant for a told arm, "nl")
        internal WantedHold?[] Wanted = new WantedHold?[2];
        internal int LetGoCount = -1;                          // their "let go of everything" presses - a new one: your hands on them let go
        internal WantedHold?[]? WantedLate;   // (hands kept back a moment: following them late - FollowNatural.cs)
        internal double WantedLateDue;
        internal DateTime SlapSoundsFrom;                      // (their slaps' sounds this second - a few at most)
        internal int SlapSounds;
    }

    internal struct HoldingSide {
        public HoldingSide() { }
        internal float[]? HoldNudges;                          // (holding hands: where they'd have you stand - hand in hand x/z, face to face x/z)
        internal double HoldNudgeAt;                           // (...when they last moved it: unix seconds)
        internal double HoldPoseAt;                            // (when they last picked a way of holding hands)
        internal Dictionary<string, (int Step, double At)>? HoldPoses;   // (...and per hand they hold: by whose)
        internal int HoldChainCount = -1;                      // (their swaps of places along a chain: a new one acted on)
        internal DateTime HoldSwapsFrom;                       // (...those of this second - a few at most)
        internal int HoldSwaps;
        // (when they picked how you two hold hands, by what it's about: as they said, and as it's taken here)
        internal readonly Dictionary<string, (double Said, double At)> PickTimes = new();
        /// <summary>When they picked, against your own picks: as they say - never later than when it came (a clock running
        /// ahead, or a time made up, would win over yours for good).</summary>
        internal double PickedAt(string what, double said) {
            if(PickTimes.TryGetValue(what, out var known) && known.Said == said) return known.At;
            if(PickTimes.Count > 32) PickTimes.Clear();
            var at = Math.Min(said, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
            PickTimes[what] = (said, at);
            return at;
        }
        internal int HoldPoseStep;   // (their count toward which way hands are held: /slappy cpose)
    }

    internal struct ConsentSide {
        public ConsentSide() { }
        internal bool AcceptsMe, DeniesMe;                     // hand holding: they accepted you / just denied you (HandConsent.cs)
        internal bool AlwaysMe, HeardConsent;
        internal bool AsksHands;                               // (their hold hands key on you, not agreed yet: you're asked)                  // (they whitelisted you; heard from them at least once)
        internal readonly HashSet<string> TouchDenies = new(), TouchAllows = new();   // (whose grabs and slaps they've turned off - "*": everyone's but those - HandConsent.cs)
        internal bool Refuses(string ident) => TouchDenies.Contains(ident) || (TouchDenies.Contains("*") && !TouchAllows.Contains(ident));
        internal RefusedBy? Throws, Fluids;                     // (the same for thrown items and 18+ fluids - null: not said, as Touch)
        internal bool RefusesThrows(string ident) => Throws?.Refuses(ident) ?? Refuses(ident);
        internal bool RefusesFluids(string ident) => Fluids?.Refuses(ident) ?? Refuses(ident);
        internal bool RefusesSomeFluids => (Fluids?.Denies ?? TouchDenies).Count > 0;
        internal readonly HashSet<string> HandDenies = new(), HandAccepts = new();   // (whose hand they've just said no to, whose they take - by code)
        internal volatile bool DpsOkNow;                        // (DPS allowed with them now - worked out each frame on the UI: milking you by hand)
    }

    internal struct WalkSide {
        public WalkSide() { }
        internal System.Collections.Generic.List<LeadInfo>? Watching;   // whom else they walk by the hand (watching them: Watchers.cs)
        internal Vector3? SaysAt;                              // where they are (they say - following you): their real character's spot
        internal DateTime SaysAtTime;
        internal LeadInfo? Lead;                               // leading you by the hand: where they want you (WalkWithPair.cs)
        internal int ClaimCount = -1;                          // their movement key presses (LeadSwap.cs) - -1: not heard yet
        internal DateTime ClaimAt;                             // when their last press reached you
        internal string Follows = string.Empty;                // whom they walk after now (their ident) - a chain: LeadSwap.cs
        internal DateTime JoinedAt;                            // hands last joined with theirs (WalkWithPair.cs)
    }

    internal struct LeashesSide {
        public LeashesSide() { }
        internal bool LeashOut;                                // a free leash carried in their hands (Leash.cs)
        internal List<WantedLeash> WantedLeashes = new();      // their leashes on people, as they said
        internal LeashTune? Tune;                              // (how their leashes sit - their tuning; null: not said - the defaults)
        internal bool LeashAcceptsMe, LeashDeniesMe;           // your leash on them: they accepted it / just denied it (LeashConsent.cs)
        internal readonly HashSet<string> LeashAccepts = new();   // (everyone whose leash they accept, by code)
        internal (string Holder, int Side, int Slot)[] LeashExcept = [];
        internal string CarrySkin = LeashSkinClassic;          // (the free one they carry: its look)
        internal List<LeashLine> LeashLines = new();
        internal bool LeashFrontMode;
        internal int LeashMode;   // (their leash mode: 0 pulled behind, 1 walked in front, 2 free)
        internal float LeashClearance = float.NaN;   // (how far their chains keep off the leashed ones' bodies - not sent: as yours)
        internal float LeashChainScale = 1f;         // (their chains' links bigger / smaller)
        internal DateTime YankedAt;
        internal int YankCount = -1;                           // (their yanks: a new one - played here too)                          // (walking them in front of them: their arms forward)          // ...found here (replaced whole: read by the bone update)
    }

    internal struct KissSide {
        public KissSide() { }
        internal Vector3? LipsOffset;   // (their lips moved off where they're found - clicked on their side, metres-ish, the head's axes)
        internal string KissTo = string.Empty;                 // (whom their lips are on, and which spot of that one's skin - Kiss.cs)
        internal int KissVertex = -1;
        internal Vector2 KissTilt;
        internal readonly HashSet<string> KissAccepts = new(), KissDenies = new();   // (whose kisses they take, right now - and whose they've just said no to)
        internal bool KissCrouch = true;                       // (their legs take part in a kiss - on them, too: their own setting)
        internal int KissSounds;
    }

    internal struct HugSide {
        internal bool HuggingMe;                             // (their hug on you: counted once, when it starts)
        internal DateTime HugCountedAt;
    }

    internal struct UndressSide {
        public UndressSide() { }
        internal bool UndressSaidNo;                           // (they're saying no to your undressing them)
        internal int UndressCount = -1, UndressWanted;         // (their asks to undress you: a new one - and the piece asked for, waiting for your answer)
        internal DateTime UndressAskedAt;
    }

    internal struct SpeedSide {
        public SpeedSide() { }
        internal float DpsSpeed = 1f;                          // (the speed they set their DPS to - 1 none)
        internal int DpsSpeedSeq = -1;                         // (how many times they've changed it - -1 not sent: an older plugin)
        internal int DpsSpeedSeqSeen = -1;
        internal long DpsSpeedChangedAt;                       // (when their last change of it came in here - ms; 0: none seen)
        internal bool RatesTaken;                              // (their plugin takes a hand's, a mouth's speed asked of it - DpsRates.cs)
        internal (string To, int Kind, float Value, int N)[]? RateWishes;   // (...and what they've asked of whose)                     // (...the last of those taken on here)
    }

    internal struct MouthSide {
        internal bool? MouthOpens;                             // (DPS mouth: their face goes with it - and the jaw how far)
        internal float? MouthJaw;
        internal float? Throat;                                // (...and their throat's swell: 0 off)
        internal (float From, float To)? ThroatDepth;          // (...from how deep, to how deep)
        internal (bool Sucks, bool Gags, float Volume, int Suck, int Gag, float GagVolume)? Bj;   // (...and the sounds from their mouth: which)
        internal (bool Bob, float BobSpeed, float BobFrom, float BobTo, bool Lick, float LickSpeed, float LickLength, bool Tongue, float LickVolume)? Oral;
        internal (float Pussy, float Rim)? LickGap;   // (their licking mouth further off the skin / closer in, cm)
    }

    internal struct BodySide {
        internal (bool Pussy, bool Butt)? Gapes;      // (DPS: their pussy, butthole stay open a while after)
        internal float BellyFill;                     // (how full their belly is - 0..1)
        internal (bool PussyOn, float Pussy, bool ButtOn, float Butt)? Holes;   // (DPS: their pussy, butthole open round it - how much)
        internal (float From, float To)? BellyDepth;          // (where their belly starts to swell, and is all the way - m)
    }

    internal struct BreastsSide {
        public BreastsSide() { }
        internal (float Move, float Bob, float Depth, bool Mirror)? Tits;   // (...and how far their breasts go, their torso bobs, between-the-breasts - Tits.cs; null: not sent, as usual)   // (...and their head bobbing / licking by itself - Oral.cs; null: not sent, none)
        internal string? GrabTitsTo;                           // (their hands on someone's breasts by Grab Tits: whose - "self" their own)
        internal int GrabTitsClimaxSeen = -1;
        internal bool GrabTitsClimaxNew;
    }

    internal struct SoftSide {
        public SoftSide() { }
        internal (float Up, float Down, float Loose, float Side, float Out, float Raise)? PenisSwing;   // (soft: how far theirs swings up, down - deg - how loose; kept clear of balls and legs, by this gap - cm)
        internal (bool On, float Droop, float Most, float Lower)? Balls;   // (their balls' physics: on, droop 0..1, most deg, lower m)
        internal bool? PenisPhysicsOn;                        // (their shaft's physics on)
        internal float? PenisSoftNow;                         // (how soft theirs is going, as they have it - 0 hard, 1 soft)
        internal bool PenisSoftTransfer;                      // (theirs keeps its Customize+ spacing when soft - SoftSpacing.cs)
        internal bool PenisHeldSoft;                          // (/slappy soft: theirs kept soft)
        internal int PenisHardCount, PenisHardSeen = -1;       // (/slappy hard: each one sent - and the last one seen here)
        internal (bool Softens, bool Shrinks)? PenisSoft;     // (after coming: their shaft softens, their balls draw in)
        internal int? PenisMode;                               // (their penis now: -1 none, 0 erect, 1 flaccid)
        internal (bool On, float At, float Give)? Knot;        // (their shaft's knot - Knot.cs)
        internal TipSettings? Tip;                             // (their shaft's tip as they set it up - TipSync.cs)
    }

    internal struct ClimaxSide {
        public ClimaxSide() { }
        internal CumStyle? CumStyle;                           // (how they come - their Cum settings)
        internal int ClimaxCount = -1;
        internal int SoloSeqSeen = -1;
        internal int ReceiverStarts = -1;                      // (how often their body's come - a new one: shown here, ReceiverClimax.cs)                         // (their own climax, fingering themselves: the one shown here - SoloClimax.cs)
        internal (int Count, Vector3 At, uint On, Vector3 Local)? ClimaxAim;   // (their aimed climax, as sent: which of theirs, where - on whose skin)
        internal string[]? CumGroup;   // (who they've grouped with, no DPS - CumGroup.cs)
        internal int ClimaxStarts = -1;                        // (how often they came - a new one: their shots shown here)                         // (how often they pressed the heart in a DPS - a new one: it plays here too)
        internal int FloodStarts = -1;                         // (how many push-outs they've started - -1 not heard yet)
    }

    internal struct LiquidsSide {
        public LiquidsSide() { }
        internal int CleanCount = -1;                          // (how often they cleaned themselves - a new one: cleaned here too)
        internal int SquirtStarts = -1, MilkStarts = -1;       // (their squirting / milk started - counted: a new one, shown - FluidSync.cs)
        internal volatile int MilkByHand;                       // (their milk coming by hand now: which nipples - FluidSync.cs)
        internal volatile (string To, int Sides)[] MilkHands = Array.Empty<(string, int)>();   // (whose breasts their hands milk - MilkKey.cs)
        internal bool MilkDripping, PussyDripping;             // (dripping on and on, as they say)
        internal JetLook? Fluids;                            // (their liquids' spots, thickness, aim, power)
        internal (int Hole, System.Numerics.Vector3 At, float Width)[] Puddles = Array.Empty<(int, System.Numerics.Vector3, float)>();   // (their drip puddles as they lie)
        internal int HoleDrips = -1;                           // (their holes' drips: sent - a new one, shown - CumPullOut.cs)
    }

    internal struct CagesSide {
        internal CageSetup? Cage;
        internal int CageSquirt;                               // (...coming in it: 0 cum, 1 a squirting stream, 2 a splash)                              // (the cage they wear, its hole and drip point - Cages.cs)
    }

    internal struct ExpressionSide {
        public ExpressionSide() { }
        internal (bool On, float Strength, int Style, bool Tongue, bool Drool, int GiverStyle, bool GiverTongue)? Faces;
        internal (int Style, float Strength, bool Tongue, bool Drool, float Mouth, float Cheeks, int MouthStyle)? IdleFace;
        internal bool IdleFaceInEmotes = true;   // (their idle face worn over an animation's own expression too - as they set it)
        internal float FaceTongueLift, FaceTongueSide, IdleTongueLift, IdleTongueSide;   // (their tongue tipped up / down, degrees - the DPS faces', the idle face's)
        internal Vector3 FaceLipRest, FaceTongueRest;
        internal ushort Face;                                  // (the face pose they hold - Expressions.cs; 0: none)
        internal int FacePlays;                      // (how their hold's drawn - eased to PhoneHeld, not snapped)
    }

    internal struct SoundsSide {
        internal (bool On, int Voice, float Volume, float Rate)? Moan;    // (their moans - Voices.cs)
        internal (bool On, int Sound, float Boost, bool Echo)? Plap;     // (their impact sound - Plaps.cs)
    }

    internal struct DanglesSide {
        public DanglesSide() { }
        internal float[] DangleStrength = { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
        internal int DangleStyle;                              // (how their loose parts move - Dangle.cs LooseStyles)
        internal int Dangle;                                   // (which of their parts hang loose - Dangle.cs)
        internal int DangleSides;                              // (...one side only, of those with two - Dangle.cs DangleSideBits)
    }

    internal struct JigglesSide {
        internal float? React;                                 // (how strongly their body takes an impact - React.cs)
        internal int[]? JiggleStyle;                           // (how each part of theirs jiggles - Jiggle.cs's styles; null: not sent)
        internal float[]? Jiggle;                              // (how strong each part of theirs jiggles - Jiggle.cs; null: not sent)
    }

    internal struct CrouchingSide {
        internal float Crouch;                                 // (how far down they've crouched by hand - Crouch.cs)
        internal bool GrabCrouch;                              // (they crouch and kneel to reach what they grab - their own setting)
    }

    internal struct StandingSide {
        internal (Vector3 At, int Round)? Stood;            // (...and where they are themselves then, as they say)
        internal LeanStood? Stance;                         // (where they've stepped to, no hand on it: SurfaceBody.cs)
        internal LegPose[]? Legs;                           // (their legs put by hand there: LegHandle.cs)
        internal LeanSaid[]? Leans;                         // (their hands on things: Leans.cs)
    }

    internal struct DrinkSide {
        public DrinkSide() { }
        internal float Drunk, High, Wired;       // (how drunk, how high they are, how much caffeine's in them: RpDrunk.cs)
        internal int TipsySeed = 1;
        internal bool TipsyWalks = true;
    }

    internal struct PassingOutSide {
        internal OutBody? Out, OutShown;         // (passed out, as they say: RpPassOut.cs; as it's shown here: RpOutShown.cs)
        internal float OutWave, OutWaveShown, OutSeenFor;   // (...or about to; how long they've been about)
    }

    internal struct ToysSide {
        public ToysSide() { }
        internal readonly ToySent?[] Toybox = new ToySent?[2];      // (their Toybox toys, by hand - ToyBox.cs)
        internal readonly float[] ToySwing = new float[2];   // (their elbows, by hand: ElbowHandle.cs, FreeElbow.cs)
        internal readonly ToyGlide[] ToyGlides = { new(), new() };  // (...as they're drawn: between one word of them and the next)
        internal readonly HashSet<string> ToyboxOk = new();         // (whose toys may go into them)
        internal string ToyAskTo = string.Empty;                    // (who they're asking to use a toy on - an ident)
    }

    internal struct PropsSide {
        public PropsSide() { }
        internal List<RpSaid> RpProps = new();   // (what they hold: RpSync.cs)
        internal (string Key, int What, int N)? RpShares; internal int RpSharesSeen; internal double RpSharesAt;   // (a hand of theirs on its way to what you hold out; not now: RpSharing.cs)
        internal bool RpAsks; internal long RpMissesFrom, RpAskedAt;   // (they've not heard all of mine; since when there's one of theirs I don't know what it is - 0: none; when theirs was last seen to)
        internal Dictionary<int, (int As, RpSaid Said)>? RpKnown;   // (...each as last heard of: RpTold.cs)
    }

    internal struct PhoneSide {
        public PhoneSide() { }
        internal bool PhoneUp;                                 // (their selfie phone up - Phone.cs)
        internal readonly PhoneGlide PhoneGlide = new();        // (where they say it is, played back smoothly - the four below as it's drawn now)
        internal string PhoneLook = string.Empty;
        internal Vector3? PhoneStick;   // (their selfie stick: from the grip to its far end, their body's frame - null: none)
        internal float PhoneStickSwing = StickSwingUsual;   // (how far their elbow's swung out, holding the stick - radians)
        internal Vector3? PhoneFaces;   // (the way its screen faces in a selfie, their body's frame - null: at their face)
        internal PhonePose? PhoneHeld;                         // (how they hold it - their "Me"; null: an older plugin, yours used)
        internal Vector3 PhoneOffsetShown = new(float.NaN);
        internal bool PhoneLevel;                              // (said from the way they face, their lean left out - a selfie)
        internal float PhoneLevelShown;
        internal bool PhoneFilming;                            // (they film with its back camera - PhoneBack.cs)
        internal float[]? PhoneHeldShown;
        internal int PhoneHand;                                // (their phone hand: 0 left, 1 right - mirrored)
        internal float PhoneSize = float.NaN;                  // (their phone's size; NaN: not said - yours used)
    }

    internal struct SignsSide {
        public SignsSide() { }
        internal readonly float[] SignSwing = new float[2];   // (their elbows, by hand: ElbowHandle.cs, FreeElbow.cs)
        internal int Sign;                                     // (the hand sign they're making - HandSigns.cs; 0: none)
        internal SignPlace? SignHeld;
        internal SignChoice? RaisedSign;
        internal Vector3? PointAim;
        internal readonly (Vector3 Move, Quaternion Turn, Vector3 Elbow)?[] SignEdit = new (Vector3, Quaternion, Vector3)?[2];   // (their sign's edit, each hand: SignEdit.cs)
    }

    internal struct EmoteSide {
        internal DuoState? Duo;
        internal int AnsweredDuoToken;
        internal (int Token, DuoStage Stage, bool Parsed) LastDuoTrace;
    }
}

internal sealed partial class WalkSync {
    internal static void ReceiveWalk(RemotePlayer remote, JsonElement d) {
        // (where they really are - sent while they follow: the one leading them holds their character on screen, so the
        // game's own idea of it isn't it)
        if(d.TryGetProperty("me", out var me) && Vec(me, 0, 3) is { } at && at.Length() < 100000) { remote.Walk.SaysAt = at; remote.Walk.SaysAtTime = DateTime.UtcNow; }
        else remote.Walk.SaysAt = null;
        // (their presses: a new one - they take the lead; the first heard is only remembered)
        remote.Walk.Follows = Str(d, "fwt");
        var claims = Int(d, "lc", -1);
        if(claims >= 0) {
            if(remote.Walk.ClaimCount >= 0 && claims > remote.Walk.ClaimCount) remote.Walk.ClaimAt = DateTime.UtcNow;
            remote.Walk.ClaimCount = claims;
        }
    }
}

/// <summary>Pairs' hands and leashes on what they hold here, as their states say (HandsSync, LeashSync).</summary>
internal sealed class RemoteHands(Settings config, Scene scene, Pairs pairs, PairRoster roster, RemoteStates remoteStates, Companions companions, Consents consents,
    KeptFluidSync keptFluidSync, Holds holds, HandGrips handGrips, HoleSpots holeSpots, LooseChains looseChains, Springs springs, SlapImpacts slapImpacts, Grabbing grabbing) {
    private HandSlots hands => holds.ActingNow.Hands;
    // (the tail / a lock of hair a pair's hand has, this frame: one pair's spot it's pulled to)
    private readonly HashSet<(nint, string)> pairHasPart = new();

    /// <summary>Every frame (UI thread): each pair's hands onto what they hold, as they said.</summary>
    internal void Update() {
        keptFluidSync.KeptSyncHere();   // (whose bodies are a pair's here: for the cum on them as they sent it - CumKeepSync.cs)
        pairHasPart.Clear();
        if(pairs.ByCode.Count == 0) return;
        foreach(var (uid, remote) in pairs.ByCode) {
            if(roster.AccessOf(uid) == PairAccess.None) {
                remoteStates.Drop(uid);
                continue;
            }
            if(!roster.OwnerOf(uid, out var owner)) {
                remoteStates.LetGo(remote);
                keptFluidSync.KeptSyncHandOver(uid, 0);
                continue;
            }
            if(remote.BoundActor != 0 && remote.BoundActor != owner) {
                remoteStates.Drop(uid);
                continue;
            }
            remote.ShowOn(owner, companions.PairCopyOf(owner));
            keptFluidSync.KeptSyncHandOver(uid, owner);   // (the cum on them as they sent it: for their own body here - CumKeepSync.cs)
            // their leashes: on whom, here
            var lines = remote.Leashes.WantedLeashes.Count == 0 && remote.Leashes.LeashLines.Count == 0 ? remote.Leashes.LeashLines : new List<LeashLine>();
            var self = Objects.LocalPlayer?.Address ?? 0;
            if(config.Enabled)
                foreach(var w in remote.Leashes.WantedLeashes) {
                    // (their own minion: the real one's; you: only once you said yes; anyone else: once they did)
                    nint on;
                    if(w.To == "mself") on = w.Minion != null ? CompanionOf(owner) : 0;
                    else if(w.To == "self") on = remote.Owner;
                    else on = pairs.ByIdent.TryGetValue(w.To, out var found) ? found : 0;
                    if(on == 0 || on == remote.Owner) continue;
                    if(!w.Balloon && (DrawnLalafell(on) || (w.To != "mself" && DrawnLalafell(owner)))) continue;   // (left out - whatever their side sends; a balloon: Lalafell too)
                    if(w.To != "mself" && (on == self ? !consents.IAcceptLeash(remote.Uid, w) : !consents.LeashTakenBy(on, w, remote.Uid))) continue;
                    lines.Add(new LeashLine { Actor = on, Side = w.Side, Slot = w.Slot, Skin = w.Skin, CuffFront = w.CuffFront, Balloon = w.Balloon, NippleRest = w.Nipple, NippleOut = w.NippleOut, Length = w.Length, SpotRest = w.To == "mself" ? null : w.Spot, SpotOut = w.SpotOut,
                        Crotch = w.Crotch, MinionRest = w.To == "mself" ? w.Minion : null });
                }
            remote.Leashes.LeashLines = lines;
            for(var side = 0; side < 2; side++) {
                var hold = remote.Hands[side];
                var w = config.Enabled ? remote.Grabs.Wanted[side] : null;
                // (a new slap by hand: it goes, even with the last one's hand still on its way back)
                var newSlap = w is { SlapId: not 0 } && hold?.Strike.SlapId != w.SlapId;
                // (let go, and only kept till their body's back up: the next one goes on from there)
                if(w != null && hold is { Releasing: true, Arm.Told: not null, Weight: <= 0 }) { remote.Hands.Drop(side); hold = null; }
                if(w != null && TakesOverGrasp(hold, w.Grasp)) hold = null;
                // (the one before is just about to land here - theirs has: that first. Far from it yet: it lands now)
                if(newSlap && hold is { Slap: true, Strike.SlapHit: false } landing) {
                    if(landing.Strike.UntilHit < .16f) continue;
                    SlapImpacts.SlapLandsNow(landing);
                }
                if(hold is { Releasing: true } && !newSlap) continue;
                nint target = 0;
                if(w != null) target = w.To == "self" ? remote.Owner : pairs.ByIdent.TryGetValue(w.To, out var found) ? found : 0;
                // (a Lalafell - holding or held: not the breasts, butt, thighs, penis or balls - whatever their side sends)
                if(target != 0 && w != null && LalaOff(ZoneDef.All[w.Zone].Kind) && (DrawnLalafell(target) || PassedOut.Is(target) || DrawnLalafell(owner))) target = 0;
                // (stroking or fingering you: a DPS like any other - only one you've said yes to)
                if(target != 0 && w is { Stroking: true } && target != remote.Owner &&
                   (target == self ? !consents.StrokeOkFrom(remote, self, w, scene.Dps) : !StrokeAgreed(remote, target))) target = 0;
                // (a hand on a hand that's just been said no to)
                if(target != 0 && w != null && ZoneDef.All[w.Zone].Kind == ZoneKind.Hand &&
                    (target == self ? consents.HandsToldNo(uid, DateTime.UtcNow) : pairs.For(target) is { } refusing && refusing.Consent.HandDenies.Contains(uid))) target = 0;
                // (their Touch tick off: their grabs / slaps don't land on you - hand holding has its own asking)
                if(target != 0 && target == self && w != null && ZoneDef.All[w.Zone].Kind != ZoneKind.Hand && !consents.Touch.PairTouchAllowed(remote.Uid)) target = 0;
                // (someone else's Touch off for this one: not shown here either)
                if(target != 0 && target != self && w != null && ZoneDef.All[w.Zone].Kind != ZoneKind.Hand && pairs.For(target) is { } touched &&
                    pairs.IdentOf(remote.Owner) is { Length: > 0 } toucher && touched.Consent.Refuses(toucher)) target = 0;
                // (hair set not to be grabbed - yours, or theirs as they said: not shown)
                if(target != 0 && w != null && ZoneDef.All[w.Zone].Kind == ZoneKind.Hair && consents.HairRefused(target)) target = 0;
                if(w == null || target == 0) {
                    remoteStates.LetGo(hold);
                    continue;
                }
                if(hold == null || hold.Actor != target || hold.Zone != w.Zone || hold.Finger != w.Finger || (hold.Grip.FingerWhich == 1) != w.FingerAnal || newSlap) {
                    // a new hold (or moved to another part, or from stroking to fingering): like yours start
                    remoteStates.LetGo(hold);
                    // (a lock of hair: the one they took - not here by that name: the one nearest where they hold it)
                    if(ZoneDef.All[w.Zone].Kind == ZoneKind.Hair && !looseChains.PickHair(target, w.HairLock) && w.HeldSpot is { } onHead && LooseSpotHere(target, w.Zone, onHead, out var hairAt))
                        looseChains.PickHair(target, looseChains.HairNearest(target, hairAt));
                    Target t;
                    if(ZoneDef.All[w.Zone].Kind is ZoneKind.Skin or ZoneKind.Hand || w.Finger) {
                        // resting on the skin: lands on their spot (below) - till then, at the character
                        // (fingering her: her pussy's spot, found just below - she has no shaft's circle)
                        if(!Root(target, out var rootAt, out var rootTurn, out var rootScale)) { remote.Hands.Drop(side); continue; }
                        t = new Target(target, w.Zone, rootAt + Vector3.UnitY, default, 0, Vector3.UnitZ, Vector3.UnitZ, 1f, rootTurn, rootScale, Vector3.Zero, Vector3.UnitY);
                    } else if(!handGrips.TargetFor(target, w.Zone, out t)) { remote.Hands.Drop(side); continue; }
                    hold = HandHold.FromPair(side, target, w.Zone, t, remote.Hands[side], w.Arm);
                    if(w.SlapId != 0) {
                        // their slap: the swing played here too - the jolt and the sound when the hand lands
                        hold.Slap = true;
                        hold.Strike.SlapId = w.SlapId;
                        hold.Strike.SlapGroup = w.SlapGroup;
                        hold.Strike.Slapper = remote.Owner;
                        hold.Weight = 0;
                        HandPoser.SlapAfter(hold, remote.Hands[side]);
                        var slapping = hold;
                        var by = remote;
                        hold.Strike.SlapImpact = () => slapImpacts.RemoteSlapHit(by, slapping);
                    }
                    if(w.Finger) {
                        hold.Finger = true;
                        hold.Grip.FingerWhich = w.FingerAnal ? 1 : 0;
                        hold.Grip.FingerHole = holeSpots.For(target, hold.Grip.FingerWhich);
                        handGrips.RefreshHold(hold);
                    }
                    remote.Hands.Take(side, hold);
                    handGrips.StartGrip(hold, t.Centre);
                    if(config.SnapToSkin) RequestSkin(remote.Owner);   // their hands' own skin
                    if(w.Arm != null) RequestSkin(target);
                    if(!float.IsNaN(w.Grip)) hold.Grip.GripT = Math.Clamp(w.Grip, HandPoser.GripMin, HandPoser.GripMax);
                } else if(!float.IsNaN(w.Speed)) {
                    // (a stroke: run here - its spot not glided after; where in the stroke theirs is: made up to gently)
                    hold.Grip.StrokeSpeed = w.Speed;
                    hold.Grip.StrokeAmount = w.Amount;
                    hold.Grip.StrokeAgainst = w.Against;
                    if(!hold.Grip.StrokeRunHere) { hold.Grip.StrokePhase = w.Phase; hold.Grip.StrokePhaseFix = 0; hold.Grip.StrokeRunHere = true; }
                    else {
                        var off = w.Phase - hold.Grip.StrokePhase;
                        off -= Math.Round(off / (Math.PI * 2)) * Math.PI * 2;
                        hold.Grip.StrokePhaseFix = off;
                    }
                    hold.Grip.GripGoal = float.NaN;
                } else if(!float.IsNaN(w.Grip) && MathF.Abs(w.Grip - hold.Grip.GripT) > 0.001f) {
                    hold.Grip.GripGoal = Math.Clamp(w.Grip, HandPoser.GripMin, HandPoser.GripMax);   // glides there (see RefreshHands)
                }
                if(!ToldArm.Same(hold.Arm.Told, w.Arm)) {
                    if(w.Arm == null && config.SnapToSkin) RequestSurface(target);
                    hold.Arm.Told = w.Arm;
                }
                if(hold is { Arm.Told: not null, Arm.NewArm: false } && config.SnapToSkin) RequestSurface(target);   // (shown the plain way after all)
                if(!ToldGrasp.Same(hold.Arm.GraspTold, w.Grasp)) hold.Arm.GraspTold = w.Grasp;
                if(ZoneDef.All[w.Zone].Kind == ZoneKind.Hand) hold.Waits = consents.HandWaits(hold, remote, w.Waits);
                hold.Arm.Meet = w.Meet;
                hold.TailDrag = w.TailDrag;
                hold.Arm.Wheel = w.Wheel;
                if(float.IsNaN(hold.Arm.ElbowGoal)) hold.Arm.ElbowTwist = w.Elbow;   // (a new hold: there at once; after, on its way - told 10 times a second)
                hold.Arm.ElbowGoal = w.Elbow;
                hold.Grip.GripFrom = w.GripFrom;
                hold.Grip.StrokeNudge = w.Nudge;
                hold.Grip.FingerHigh = w.FingerHigh;
                hold.Grip.PatTurn = w.PatTurn;
                hold.Grip.PatMode = w.PatMode;
                hold.Grip.StrokeThick = w.Thick;
                hold.Grip.ThumbToBase = w.ThumbToBase;
                if(w.Stroking) hold.Stroking = true;   // (stroking on their screen: stroking here too - not left to whether this DPS is known here)
                hold.Grip.GripTilt = w.Tilt;
                // (a lock of hair: their hand gone over to another lock - that one's pulled now, unless another hand has this one)
                if(ZoneDef.All[w.Zone].Kind == ZoneKind.Hair && w.HairLock.Length > 0 && looseChains.PickHair(target, w.HairLock, hold)) hold.Wrap.HairLock = w.HairLock;
                // the clicked spot: the nearest skin point of that part here (their skin and ours are the same models)
                if(w.Clicked != hold.Spot.ClickedRest) { hold.Spot.ClickedRest = w.Clicked; hold.Spot.ClickedCloud = null; hold.Spot.ClickedVertex = -1; hold.Spot.ClickedHit = default; }
                // (slid onto a breast or the butt, and one of them is a Lalafell now, or you: looked up again, on plain skin)
                if(GrabMesh.SlidOnto(hold) != ZoneKind.Skin && (LalaGuard(target) || DrawnLalafell(owner))) {
                    hold.Spot.ClickedCloud = null;
                    hold.Spot.ClickedVertex = -1;
                    hold.Spot.ClickedHit = default;
                }
                if(hold.Spot.ClickedRest is { } rest && hold.Spot.ClickedCloud == null && Skin(target) is { } cloud) {
                    var kind = ZoneDef.All[hold.Zone].Kind;
                    var sideOfPart = GrabMath.SideOf(hold.Zone);
                    var best = -1;
                    var bestDistance = float.MaxValue;
                    var lalaSkin = DrawnLalafell(target) || DrawnLalafell(owner);
                    // (a rebuilt arm's hand may have slid onto a breast or the butt - where such an arm is shown at all: GoesTold)
                    var glides = hold.Arm.Told != null && !lalaSkin && !LalaGuard(target);
                    foreach(var v in cloud.Vertices) {
                        if(kind == ZoneKind.Skin ? !(ZoneDef.Touchable(v.Kind) || glides && ZoneDef.GlidesOver(v.Kind)) : v.Kind != kind) continue;
                        if(lalaSkin && (LalaOff(v.Kind) || v.Area == TouchArea.Hips)) continue;
                        if(sideOfPart >= 0 && !v.PartBone.EndsWith(sideOfPart == 0 ? "_l" : "_r", StringComparison.Ordinal)) continue;
                        var dist = Vector3.DistanceSquared(v.WireRest, rest);
                        if(dist < bestDistance) { bestDistance = dist; best = v.Index; }
                    }
                    if(best >= 0) {
                        hold.Spot.ClickedVertex = best;
                        hold.Spot.ClickedCloud = cloud;
                        hold.Spot.ClickedHit = default;   // (a rest position, not a hit here: the point's own surface vertex)
                        // land there, gliding over from where it was (the anchor kept: dropping it lost the old spot to
                        // glide from - every update jumped the hand straight over)
                        hold.Spot.AnchorWheel = float.NaN;
                    }
                }
                // the part pulled as they pull it (unless your own hand has it too: yours wins)
                // (a stroking hand: not their pull - the shaft moves as animated here, tugged by the stroke as this game sees it
                // (HandDps.cs); their pull held it still, pinned where it was taken, and fought the stroke)
                var pulls = !hold.Slap && !w.Stroking && holds.HandOn(hands, target, w.Zone) == null;   // (a slap: no pull - the jolt when it lands)
                // (the tail / a lock of hair: its held spot goes where they have it - see UpdateReach. Not if theirs is another lock
                // here than the one pulled: that spot isn't on this one. Nor if another pair's hand that has it took it first this
                // frame: it bends to one hand only)
                var partKey = (target, ZoneDef.All[w.Zone].Name);
                var heldAt = Vector3.Zero;
                var spotHere = pulls && (ZoneDef.All[w.Zone].Kind is ZoneKind.Tail or ZoneKind.Hair) && !pairHasPart.Contains(partKey) &&
                    w.HeldSpot is { } held && LooseSpotHere(target, w.Zone, held, out heldAt) &&
                    !(w.HairLock.Length > 0 && looseChains.HairChains(target).Exists(c => c.Key == w.HairLock) && looseChains.PickedHair(target) != w.HairLock);
                // (...and their hand has it on their screen: it's let go of there, not here - Hands.cs. Not while you drag it about
                // with the mouse: it isn't at their spot then)
                // (and only from where an arm and a tail between you can be: further off than that it's judged here, as any)
                hold.Wrap.PairHolds = spotHere && w.HasIt && PairNearEnough(remote.Owner, target) && !(grabbing.PressedPart is { Grabbing: true } yours && yours.Actor == target && yours.Zone == w.Zone);
                if(hold.Wrap.PairHolds) pairHasPart.Add(partKey);
                if(!hold.Away && pulls) {
                    springs.Of(BodyFor(target), w.Zone).Hold(w.PullOffset, w.PullTurn, w.PullBulge);
                    if(spotHere) looseChains.Drag(partKey, hold.Grip.GripT, heldAt, pair: true);
                }
            }
        }
    }

    /// <summary>Between two others: as far as you're told, one of them has said yes to the other's DPS.</summary>
    private bool StrokeAgreed(RemotePlayer remote, nint on) => pairs.For(on) is not { } them || pairs.IdentOf(remote.Owner) is not { Length: > 0 } by || pairs.IdentOf(on) is not { Length: > 0 } whose ||
        them.Dps.Accepts.Contains(by) || remote.Dps.Accepts.Contains(whose);

    /// <summary>A held spot of the tail / a lock of hair from a pair ("hd": against the bone it hangs from) - where that is here
    /// (model space).</summary>
    private bool LooseSpotHere(nint actor, int zone, Vector3 onBase, out Vector3 model) {
        model = default;
        if(!looseChains.Base(actor, zone, out var baseAt, out var baseTurn)) return false;
        model = baseAt + Vector3.Transform(onBase, baseTurn);
        return true;
    }

    private const float PairHoldsWithin = 4f;   // (metres, for two of the usual size)
    private static bool PairNearEnough(nint holder, nint held) => Root(holder, out var a, out _, out var sizeA) && Root(held, out var b, out _, out var sizeB) &&
        PairHoldsFrom(Vector3.Distance(a, b), sizeA.Y, sizeB.Y);
    private static bool PairHoldsFrom(float apart, float sizeA, float sizeB) => float.IsFinite(apart) && apart < PairHoldsWithin * Math.Clamp(MathF.Max(sizeA, sizeB), 1, 3);
}
