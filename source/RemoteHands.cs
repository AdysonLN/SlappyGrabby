using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using TrunkLean = Ape.TrunkLean;
using static GrabbySlappy.StrokeSettings;

namespace GrabbySlappy;

/// <summary>Each part of a pair's state is read on its own. A failure costs only that part, and is said once per pair and part.</summary>
internal sealed class StateIn(StateIn.Part[] parts) {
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
    public bool FingerAnal;   // (fingering the butthole)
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
    public bool Leash;
    public int SlapId;          // (a slap by hand - which one; 0: a hold)
    public bool SlapGroup;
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
    public readonly Holds.Slots Hands = new();

    internal GrabsSide Grabs = new();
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
    // asked for: UpdateRemotes puts it back if the same one comes into sight again)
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
        internal readonly HashSet<string> HandDenies = new();   // (whose hand they've just said no to, by code)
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
        internal Jets.FluidLook? Fluids;                            // (their liquids' spots, thickness, aim, power)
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
        internal LeanSaid[]? Leans;                         // (their hands on things: SurfaceHands.cs)
    }

    internal struct DrinkSide {
        public DrinkSide() { }
        internal float Drunk, High, Wired;       // (how drunk, how high they are, how much caffeine's in them: RpDrunk.cs)
        internal int TipsySeed = 1;
        internal bool TipsyWalks = true;
    }

    internal struct PassingOutSide {
        internal OutBody? Out;                   // (passed out: RpPassOut.cs)
        internal float OutWave;                  // (...or about to)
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

public sealed partial class Plugin {
    private readonly Dictionary<string, RemotePlayer> remotes = new();
    private readonly Dictionary<string, nint> byIdent = new();
    private readonly StateOut stateOut;
    private readonly StateIn stateIn;

    private bool RemoteHolds(nint actor) {
        foreach(var remote in remotes.Values)
            foreach(var hold in remote.Hands)
                if(hold != null && (hold.Actor == actor || remote.Owner == actor)) return true;
        return false;
    }

    // ------------------------------------------------------------------ who is who

    /// <summary>The players around, by their character hash (what pairs call each other by).</summary>
    private void RefreshIdents() {
        byIdent.Clear();
        foreach(var obj in Objects) {
            if(obj.ObjectIndex >= 200 || obj.ObjectKind != ObjectKind.Pc || obj is not IPlayerCharacter pc) continue;
            byIdent[Presence.IdentOf(pc).Ident] = pc.Address;
        }
    }

    private static string MyIdent() => Presence.MyIdent();

    private string IdentOf(nint actor) {
        if(companions.PairOfCopy(actor) is var real and not 0) actor = real;   // (a pair's copy: who it's a copy of)
        if(ObjectPlace(actor) is >= 0 and var place && Objects[place] is { } obj && obj.Address == actor) {
            if(obj.ObjectIndex >= 200 || obj is not IPlayerCharacter pc) return string.Empty;   // (GPose copies, NPCs: not shared)
            return Presence.IdentOf(pc).Ident;
        }
        return string.Empty;
    }

    /// <summary>The sync code of the pair playing this character (by its hash), if sync has them here with you -
    /// else why not, in words for the chat.</summary>
    private string? PairUidHere(string ident, out string why) {
        why = string.Empty;
        if(!config.SyncEnabled || !serverLink.Active || pairRoster.Uid.Length == 0) { why = "you aren't connected to sync (the settings' Sync section)."; return null; }
        var online = 0;
        foreach(var (uid, peer) in pairRoster) {
            if(!pairRoster.OwnerOf(uid, out _)) continue;
            online++;
            if(peer.Ident == ident) return uid;
        }
        why = online == 0
            ? "none of your pairs is online with you here. Both of you need the other's code added (or auto-pair on both sides), sync connected, and to be in the same place."
            : "sync has pairs of yours here, but not on this character. They may not have added your code, be paused, or have only just arrived - give it a few seconds.";
        return null;
    }

    // ------------------------------------------------------------------ sending yours

    internal static string F(float v) => float.IsFinite(v) ? v.ToString("0.###", CultureInfo.InvariantCulture) : "0";   // (never "NaN": nobody could read the state)

    /// <summary>Who writes your state, in the order the words have (StateOut.cs): a new one last. What a word that isn't there means to a pair, and
    /// whether it may be left out: StateTrim.cs.</summary>
    private StateOut MakeStateOut() => new([
        new("hands", HandsState),
        new("leashes", LeashesState),
        new("carrying", carrying.CarryState),
        new("kiss", kissControls.KissState),
        new("touch", consents.TouchState),
        new("hair", text => { if(config.HairOff) text.Append(",\"nh\":1"); }),   // (your hair: not to be grabbed)
        new("grabs turn you", text => { if(!config.GrabTwist) text.Append(",\"gtw\":0"); }),   // ("gtw": "gt" is Grab Tits' too - sent after this, it was the one read)
        new("lean", () => arms.ArmLeanState(hands)),
        new("held hands' place", leading.HoldNudgeState),
        new("chain swap", handInHand.HoldChainState),
        new("pair emote", pairEmotes.DuoPacket),
        new("status", characterStatus.State),
        new("animation", animationSync.AnimState),
        new("session", text => text.Append(",\"ses\":").Append(serverLink.Session)),
        new("reach", text => {
            if(!config.KissCrouch) text.Append(",\"kc\":0");   // (your legs take no part in a kiss on your lips)
            if(config.GrabCrouchOn) text.Append(",\"gc\":1");   // (you crouch and kneel to reach a grab: pairs see you do it)
        }),
        new("ways of holding hands", holdPoses.State),
        new("lead", walkSync.LeadState),
        new("claims", walkSync.Claims),
        new("hands' consent", HandConsentState),
        new("leashes' consent", consents.LeashConsentState),
        new("letting go", text => text.Append(",\"lg\":").Append(letGo.Count)),
        new("leash carried", text => { if(leashes.Carrying) text.Append(",\"lo\":1,\"lks\":\"").Append(leashes.CarrySkin).Append('"'); }),
        new("own spot", walkSync.SelfSpotState),
        new("phone", phone.State),
        new("sign", signs.SignState),
        new("elbows", () => grabbing.FreeElbowState(gposeSession.WasGposing)),
        new("face", () => heldFaces.State(phone.IsOut)),
        new("crouch", crouching.State),
        new("dangle", () => DangleState(config)),
        new("follow", walkSync.FollowState),
        new("undressing", undressControls.UndressState),
        new("hug", hugging.State),
        new("fight", fight.FightState),
        new("DPS", text => dpsSync.State(text, config)),
        new("remote toy", text => ToyRemoteSync.Write(text, toyRemote, config, consents)),
        new("toybox", toybox.State),
        new("props", (text, without) => text.Append(propWords.RpState(without))),
        new("tipsiness", () => tipsiness.State()),
        new("passing out", passedOut.State),
        new("leans", () => leans.LeanState(standing.Level)),
        new("stance", () => standing.State()),
        new("legs", legHandles.LegsState),
        new("jiggle", text => jiggleSync.JiggleState(text, config), StateOut.Moves),
        new("react", text => JiggleSync.ReactState(text, config), StateOut.Looks),
        new("plaps", text => Plaps.State(text, config), StateOut.Looks),
        new("knot", () => Knots.KnotState(config)),
        new("tip", text => ShaftTips.TipState(text, config), StateOut.Looks),
        new("cage", cages.CageState),
        new("moans", () => Voices.State(config)),
        new("faces", () => FaceMoodState(config)),
        new("idle face", () => IdleFaceState(mainConfig, phone.IsOut, heldFaces.Mine != 0)),
        new("DPS speed", () => dpsSpeeds.State(config)),
        new("rates", dpsRates.RateState),
        new("climax", climaxes.ClimaxSyncState),
        new("cum style", text => FluidLooks.State(text, config), StateOut.Looks),
        new("penis mode", penisModes.PenisModeState),
        new("soft", text => shafts.PenisSoftState(text, config)),
        new("soft spacing", shafts.SoftSpacingState),
        new("lips", () => KissControls.LipsState(config), StateOut.Looks),
        new("cleaning", hearts.CleanSyncState),
        new("cum kept", keptFluidSync.KeptSyncSaysState),
    ], json => serverLink.Send(json), StateStamp, keptFluidSync.KeptSyncState, propWords.RpTellSome);

    /// <summary>The moment it's sent, for whoever plays along with it.</summary>
    private string StateStamp() => (pairEmotes.CurrentDuo is { Preview: null } && config.Enabled ? FormattableString.Invariant($",\"duoSent\":{DuoNow}") : string.Empty) + animationSync.AnimStamp();

    private void SendHands() {
        if(!serverLink.Active || pairRoster.Uid.Length == 0) return;
        if(stateOut.Send((hands[0], hands[1], hands[0]?.Releasing, hands[1]?.Releasing)) && config.Enabled) pairEmotes.TraceDuoSent();
    }

    /// <summary>What your hands hold (empty: nothing).</summary>
    private void HandsState(StringBuilder text) {
        text.Append(",\"h\":[");
        var self = Objects.LocalPlayer;
        var first = true;
        if(self != null && !Client.IsGPosing)
            foreach(var hold in hands) {
                if(hold == null || hold.Releasing || hold.Test) continue;
                if(testToy.Held(hold.Actor) || testToy.ShaftOf(hold.Actor) != null) continue;   // (on the test toy: your screen only)
                var to = hold.Actor == self.Address ? "self" : IdentOf(hold.Actor);
                if(to.Length == 0) continue;
                if(!first) text.Append(',');
                first = false;
                text.Append("{\"s\":").Append(hold.Side).Append(",\"to\":\"").Append(to).Append("\",\"z\":").Append(hold.Zone);
                if(hold.Strike.SlapId != 0) text.Append(",\"sl\":").Append(hold.Strike.SlapId).Append(hold.Strike.SlapGroup ? ",\"sg\":1" : string.Empty);   // (a slap by hand)
                if(hold.Grip.HasChain) text.Append(",\"g\":").Append(F(MathF.Round(hold.Grip.GripT * 50) / 50));
                if(ZoneDef.All[hold.Zone].Kind == ZoneKind.Hair) text.Append(HairHoldState(hold));
                // (the tail: where along it and where the hand has it, as you see it - their screen bends it there too. Dragging
                // them by it - TailDrag.cs: said so; an older client takes it as a plain hold)
                if(ZoneDef.All[hold.Zone].Kind == ZoneKind.Tail && !hold.Grip.HasChain) {
                    text.Append(",\"g\":").Append(F(MathF.Round(hold.Grip.GripT * 50) / 50)).Append(LooseSpotState(hold));
                    if(hold.TailDrag) text.Append(",\"td\":1");
                }
                if(hold.Grip.GripFrom != 0) text.Append(",\"gf\":").Append(hold.Grip.GripFrom);
                if(hold.Stroking) {
                    text.Append(",\"st\":1,\"gl\":").Append(F(Math.Clamp(config.PenisGripTilt, 0f, 60f)));
                    // (the stroke itself - its speed, its length, where in it the hand is: each screen runs it from these)
                    text.Append(",\"sp\":").Append(F(MathF.Round(hold.Grip.StrokeSpeed))).Append(",\"sa\":").Append(F(MathF.Round(hold.Grip.StrokeAmount * 100) / 100))
                        .Append(",\"ph\":").Append(F(MathF.Round((float)(hold.Grip.StrokePhase - Math.Floor(hold.Grip.StrokePhase / (Math.PI * 2)) * Math.PI * 2) * 20) / 20));
                    if(hold.Finger) text.Append(",\"fg\":1");
                    if(hold.Finger && hold.Grip.FingerWhich == 1) text.Append(",\"fa\":1");   // (the butthole - older versions: her pussy)   // (fingering her, not stroking: her pussy's spot)
                }
                if(hold.Grip.ThumbToBase) text.Append(",\"gb\":1");
                if(hold.Grip.StrokeThick != 0) text.Append(",\"gk\":").Append(F(hold.Grip.StrokeThick));
                if(hold.Grip.StrokeNudge != Vector2.Zero) text.Append(",\"gn\":[").Append(F(hold.Grip.StrokeNudge.X)).Append(',').Append(F(hold.Grip.StrokeNudge.Y)).Append(']');
                if(hold.Grip.FingerHigh != 0) text.Append(",\"gh\":").Append(F(hold.Grip.FingerHigh));
                if(hold.Stroking && hold.Grip.PatMode != 0) text.Append(",\"pk\":").Append(hold.Grip.PatMode);
                if(hold.Grip.PatTurn != Vector3.Zero) text.Append(",\"pt\":[").Append(F(MathF.Round(hold.Grip.PatTurn.X))).Append(',').Append(F(MathF.Round(hold.Grip.PatTurn.Y))).Append(',').Append(F(MathF.Round(hold.Grip.PatTurn.Z))).Append(']');
                if(hold.Spot.ClickedVertex >= 0 && hold.Spot.ClickedCloud is { } cloud && hold.Spot.ClickedVertex < cloud.Vertices.Count) {
                    var rest = cloud.Vertices[hold.Spot.ClickedVertex].WireRest;
                    text.Append(",\"c\":[").Append(F(rest.X)).Append(',').Append(F(rest.Y)).Append(',').Append(F(rest.Z)).Append(']');
                }
                ArmSync.Write(text, hold);
                text.Append(",\"w\":").Append(F(ArmRun.HandDistanceLocked ? ArmRun.LockedHandDistance : config.HandDistance));
                if(MathF.Round(float.IsNaN(hold.Arm.ElbowGoal) ? hold.Arm.ElbowTwist : hold.Arm.ElbowGoal) is var elbowAt and not 0) text.Append(",\"e\":").Append(F(elbowAt));
                if(bodies.TryGetValue(hold.Actor, out var body) && body.Springs[hold.Zone] is { } spring && !hold.Away) {
                    Vector3 o = spring.OffsetTarget, t = spring.TurnTarget;
                    text.Append(",\"p\":[").Append(F(o.X)).Append(',').Append(F(o.Y)).Append(',').Append(F(o.Z)).Append(',')
                        .Append(F(t.X)).Append(',').Append(F(t.Y)).Append(',').Append(F(t.Z)).Append(',').Append(F(spring.BulgeTarget)).Append(']');
                }
                text.Append('}');
            }
        text.Append(']');
    }

    /// <summary>The leashes you hold, and how they sit.</summary>
    private void LeashesState(StringBuilder text, int without) {
        var looks = without < StateOut.Looks;
        if(leashes.Count > 0) {
            text.Append(",\"ll\":[");
            var firstLine = true;
            foreach(var line in leashes.Mine) {
                var to = Objects.LocalPlayer is { } me && line.Actor == me.Address ? "self" : IsCompanion(line.Actor) && line.MinionRest != null ? "mself" : IdentOf(line.Actor);
                if(to.Length == 0) continue;   // (an NPC: nobody else sees them on it)
                if(!firstLine) text.Append(',');
                firstLine = false;
                text.Append("{\"to\":\"").Append(to).Append("\",\"s\":").Append(line.Side).Append(",\"n\":").Append(line.Slot)
                    .Append(",\"k\":\"").Append(line.Skin).Append('"');
                if(line.CuffFront) text.Append(",\"cf\":1");
                if(line.Balloon) text.Append(",\"bl\":1");
                if(line.Length < 0.995f) text.Append(FormattableString.Invariant($",\"len\":{line.Length:0.##}"));
                if(to != "mself" && consents.LeashAcceptedBy(line)) text.Append(",\"ok\":1");   // (they said yes: the others see it on them)
                if(to == "mself" && line.MinionRest is { } ms)
                    text.Append(FormattableString.Invariant($",\"ms\":[{ms.X:0.#####},{ms.Y:0.#####},{ms.Z:0.#####}]"));
                if(line.Crotch) text.Append(",\"cr\":1");
                if(line.SpotRest is { } sp) {
                    text.Append(FormattableString.Invariant($",\"sp\":[{sp.X:0.#####},{sp.Y:0.#####},{sp.Z:0.#####}]"));
                    if(line.SpotOut != 0) text.Append(FormattableString.Invariant($",\"so\":{line.SpotOut:0.####}"));
                }
                if(line.NippleRest is { } np)
                    text.Append(FormattableString.Invariant($",\"np\":[{np.X:0.#####},{np.Y:0.#####},{np.Z:0.#####}]"));
                if(line.NippleOut != 0) text.Append(FormattableString.Invariant($",\"no\":{line.NippleOut:0.####}"));
                text.Append('}');
            }
            text.Append(']');
            if(config.LeashMode is 1 or 2) text.Append(",\"lm\":").Append(config.LeashMode);
            if(looks) text.Append(FormattableString.Invariant($",\"lkb\":{Math.Clamp(config.LeashClearance, 0f, 0.5f):0.###}"));   // (how far your chains keep off their bodies)
            if(looks && MathF.Abs(config.LeashChainScale - 1) > 0.005f) text.Append(FormattableString.Invariant($",\"lsc\":{Math.Clamp(config.LeashChainScale, 0.5f, 2f):0.###}"));   // (your chains' links bigger / smaller)
            var tune = MyTune;   // (how your leashes sit - the others draw them so too)
            // (only if not as it comes - pairs have the defaults themselves)
            static bool Same(float a, float b) => MathF.Abs(a - b) < 1e-4f;
            var tuned = !(Same(tune.NippleOut, DefaultTune.NippleOut) && Same(tune.CrotchOut, DefaultTune.CrotchOut) && Same(tune.CrotchDown, DefaultTune.CrotchDown)
                          && Same(tune.RingAlong, DefaultTune.RingAlong) && Same(tune.RingSize, DefaultTune.RingSize) && Same(tune.MinionOut, DefaultTune.MinionOut) && Same(tune.Size, DefaultTune.Size));
            if(tuned && looks) text.Append(FormattableString.Invariant($",\"lt\":[{tune.NippleOut:0.####},{tune.CrotchOut:0.####},{tune.CrotchDown:0.####},{tune.RingAlong:0.####},{tune.RingSize:0.###},{tune.MinionOut:0.####},{tune.Size:0.###}]"));
            if(leashYanks.LastYank is { Count: > 0, Target: not 0 } yank && IdentOf(yank.Target) is { Length: > 0 } yanked)
                text.Append(",\"yk\":").Append(yank.Count).Append(",\"ykt\":\"").Append(yanked).Append('"');
        }
    }

    /// <summary>A hand on a lock of hair: how far along it ("g"), which lock ("hb": its tip bone) and where the held spot
    /// is as you see it ("hd": LooseSpotState) - their screen bends that lock there too.</summary>
    private string HairHoldState(HandHold hold) {
        var text = new StringBuilder(",\"g\":").Append(F(MathF.Round(hold.Grip.GripT * 50) / 50));
        // (the hand's own lock - out of reach for now too; else the one being pulled)
        var hairLock = hold.Wrap.HairLock ?? looseChains.PickedHair(hold.Actor);
        if(hairLock != null && hairLock.Length <= 64 && hairLock.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_'))
            text.Append(",\"hb\":\"").Append(hairLock).Append('"');
        return text.Append(LooseSpotState(hold)).ToString();
    }

    /// <summary>A hand on the tail / a lock of hair: where it has it as you see it ("hd": against the bone it hangs from - see
    /// LooseBase) - their screen bends it there too. "hk": the hand has it (not let go of for now, out of reach) - their screen
    /// leaves letting go of it to yours.</summary>
    private string LooseSpotState(HandHold hold) {
        if(!hold.Loose || !Root(hold.Actor, out var at, out var turn, out var scale) || !looseChains.Base(hold.Actor, hold.Zone, out var baseAt, out var baseTurn))
            return string.Empty;
        var model = Vector3.Transform(hold.Grip.GripPointWorld - at, Quaternion.Inverse(turn)) / scale;
        // (to 5 mm: a hand resting on it sends nothing new)
        var spot = Vector3.Transform(model - baseAt, Quaternion.Inverse(baseTurn));
        spot = new Vector3(MathF.Round(spot.X / 0.005f), MathF.Round(spot.Y / 0.005f), MathF.Round(spot.Z / 0.005f)) * 0.005f;
        return ",\"hd\":[" + F(spot.X) + "," + F(spot.Y) + "," + F(spot.Z) + "]" + (hold.Away ? string.Empty : ",\"hk\":1");
    }

    /// <summary>A held spot of the tail / a lock of hair from a pair ("hd": against the bone it hangs from) - where that is here
    /// (model space).</summary>
    private bool LooseSpotHere(nint actor, int zone, Vector3 onBase, out Vector3 model) {
        model = default;
        if(!looseChains.Base(actor, zone, out var baseAt, out var baseTurn)) return false;
        model = baseAt + Vector3.Transform(onBase, baseTurn);
        return true;
    }

    // ------------------------------------------------------------------ theirs

    private void ReceiveState(string uid, nint owner, JsonElement root) {
        if(uid.Length == 0 || !root.TryGetProperty("d", out var d) || d.ValueKind != JsonValueKind.Object) return;
        if(!d.TryGetProperty("h", out var list) || list.ValueKind != JsonValueKind.Array) return;
        if(serverLink.NotePairSession(uid, Int(d, "ses", 0))) propWords.NewSession(uid);   // (their new session needs the props again too)
        if(remotes.TryGetValue(uid, out var previous) && previous.BoundActor != 0 && previous.BoundActor != owner)
            DropRemote(uid);
        var back = !remotes.TryGetValue(uid, out var remote);
        if(back) remotes[uid] = remote = new RemotePlayer { Uid = uid };
        remote!.BoundActor = owner;
        remote.Ident = IdentOf(owner);
        if(back) consents.OnceAgain(uid, remote);   // (gone for a moment only: ConsentRules.cs)
        stateIn.Read(remote, d);
    }

    private StateIn MakeStateIn() => new([
        // (what they agree to, what they refuse and their letting go: before anything else)
        new("hands' consent", ReceiveHandConsent),
        new("leashes' consent", consents.ReceiveLeashConsent),
        new("touch", consents.ReceiveTouch),
        new("hair", static (r, d) => r.Grabs.HairOff = Int(d, "nh", 0) == 1),
        new("letting go", ReceiveLetGo),
        new("animation", (r, d) => animationSync.ReceiveAnim(r, d, serverLink.Replaying)),   // (their no to yours is in it)
        new("pair emote", (r, d) => {
            r.Emote.Duo = ReceiveDuo(d, r.Emote.Duo, serverLink.Replaying);
            if(LoggingOn) pairEmotes.TraceDuoReceived(r, d);
        }),
        new("hands", ReceiveHolds),
        new("leashes", ReceiveLeashes),
        new("ways of holding hands", HoldPoses.Receive),
        new("phone", phone.Receive),
        new("sign", Signs.ReceiveSign),
        new("elbows", Grabbing.ReceiveFreeElbow),
        new("face", heldFaces.Receive),
        new("crouch", static (r, d) => r.Crouching.Crouch = Crouching.Read(d)),
        new("dangle", ReceiveDangle),
        new("jiggle", JiggleSync.ReceiveJiggle),
        new("react", JiggleSync.ReceiveReact),
        new("plaps", Plaps.Receive),
        new("knot", Knots.ReceiveKnot),
        new("tip", ShaftTips.ReceiveTip),
        new("cage", Cages.ReceiveCage),
        new("moans", Voices.Receive),
        new("faces", ReceiveFaceMood),
        new("idle face", ReceiveIdleFace),
        new("status", static (r, d) => r.Status = StatusLine.Known(Int(d, "stl", 0))),
        new("DPS speed", DpsSpeeds.Receive),
        new("rates", DpsRates.ReceiveRates),
        new("climax", climaxes.ReceiveClimaxSync),
        new("cum style", FluidLooks.Receive),
        new("penis mode", PenisModes.ReceivePenisMode),
        new("soft", Shafts.ReceivePenisSoft),
        new("lips", KissControls.ReceiveLips),
        new("cleaning", hearts.ReceiveCleanSync),
        new("cum kept", keptFluidSync.ReceiveKeptSync),
        new("undressing", undressControls.ReceiveUndress),
        new("hug", hugging.ReceiveHug),
        new("DPS", DpsSync.Receive),
        new("remote toy", toyRemote.ReceiveRemoteToy),
        new("toybox", Toybox.ReceiveToybox),
        new("props", PropWords.ReceiveRpProps),
        new("tipsiness", Tipsiness.Receive),
        new("passing out", passedOut.Receive),
        new("standing", static (r, d) => r.Standing.Stood = ReadStood(d)),
        new("leans", Leans.ReceiveLeans),
        new("stance", static (r, d) => { if(ReadStance(d) is var stood && stood != r.Standing.Stance) r.Standing.Stance = stood; }),
        new("legs", static (r, d) => { if(LegHandles.ReadLegs(d) is var legs && !(legs != null && r.Standing.Legs != null && legs[0] == r.Standing.Legs[0] && legs[1] == r.Standing.Legs[1])) r.Standing.Legs = legs; }),
        new("carrying", carrying.ReceiveCarry),
        new("kiss", KissControls.ReceiveKiss),
        new("reach", static (r, d) => {
            r.Crouching.GrabCrouch = Int(d, "gc", 0) == 1;
            r.Grabs.Lean = ReadLean(d);
            r.Grabs.GrabTwist = Int(d, "gtw", Int(d, "gt", 1)) != 0;   // (an older version's "gt": a number - Grab Tits' is an array)
            r.Kiss.KissCrouch = Int(d, "kc", 1) != 0;
        }),
        new("held hands' place", ReceiveHoldNudge),
        new("chain swap", handInHand.ReceiveHoldChain),
        new("fight", fight.ReceiveFight),
        new("yank", ReceiveYank),
        new("leash on you", (r, _) => LeashedLetsGo(r)),
        new("lead", walkSync.ReceiveLead),
        new("walk", WalkSync.ReceiveWalk),
    ]);

    private void ReceiveHolds(RemotePlayer remote, JsonElement d) {
        var wanted = new WantedHold?[2];
        foreach(var h in d.GetProperty("h").EnumerateArray()) {
            if(h.ValueKind != JsonValueKind.Object) continue;
            var side = Int(h, "s", -1);
            var zone = Int(h, "z", -1);
            if(side is < 0 or > 1 || zone < 0 || zone >= ZoneDef.All.Length) continue;
            var grip = Num(h, "g", float.NaN);
            var w = new WantedHold { Side = side, Zone = zone, To = Str(h, "to"), Grip = float.IsFinite(grip) ? Math.Clamp(grip, 0f, HandPoser.GripMax) : float.NaN, Wheel = Num(h, "w", 0) };
            var from = Num(h, "gf", 0f);
            w.GripFrom = from is 1f or 2f ? (int)from : 0;
            w.ThumbToBase = Num(h, "gb", 0f) == 1f;
            w.Stroking = Num(h, "st", 0f) == 1f;
            w.Finger = w.Stroking && zone == PenisZone && Num(h, "fg", 0f) == 1f;
            w.FingerAnal = w.Finger && Num(h, "fa", 0f) == 1f;   // (only ever a hand DPS's: the penis's zone, its Lalafell and Touch checks)
            var strokeSpeed = Num(h, "sp", float.NaN);
            var strokePhase = Num(h, "ph", float.NaN);
            if(w.Stroking && float.IsFinite(strokeSpeed) && float.IsFinite(strokePhase)) {
                w.Speed = Math.Clamp(strokeSpeed, 10f, 240f);
                w.Amount = Math.Clamp(Num(h, "sa", 0.6f), 0.1f, 1f);
                w.Phase = Math.Clamp(strokePhase, 0f, MathF.Tau);
            }
            var tilt = Num(h, "gl", float.NaN);
            w.Tilt = float.IsFinite(tilt) ? Math.Clamp(tilt, 0f, 60f) : float.NaN;
            var thickBy = Num(h, "gk", 0f);
            // (a hand DPS's offsets: as far as its edit handles take them - HandDpsEdit.cs)
            w.Thick = float.IsFinite(thickBy) ? Math.Clamp(thickBy, -0.02f, HandEditThick) : 0f;
            if(h.TryGetProperty("gn", out var gn) && gn.ValueKind == JsonValueKind.Array && gn.GetArrayLength() == 2 &&
               gn[0].NumSingle(out var nx) && gn[1].NumSingle(out var ny) && float.IsFinite(nx) && float.IsFinite(ny))
                w.Nudge = new Vector2(Math.Clamp(nx, -HandEditReach, HandEditReach), Math.Clamp(ny, -HandEditReach, HandEditReach));
            w.PatMode = Math.Clamp((int)Num(h, "pk", 0f), 0, 2);
            w.PatTurn = Vector3.Zero;
            if(h.TryGetProperty("pt", out var pt) && pt.ValueKind == JsonValueKind.Array && pt.GetArrayLength() == 3 && pt[0].NumSingle(out var ptx) &&
               pt[1].NumSingle(out var pty) && pt[2].NumSingle(out var ptz) && float.IsFinite(ptx + pty + ptz))
                w.PatTurn = new Vector3(Math.Clamp(ptx, -HandEditTurn, HandEditTurn), Math.Clamp(pty, -HandEditTurn, HandEditTurn), Math.Clamp(ptz, -HandEditTurn, HandEditTurn));
            var highBy = Num(h, "gh", 0f);
            w.FingerHigh = float.IsFinite(highBy) ? Math.Clamp(highBy, -HandEditReach, HandEditReach) : 0f;
            w.Wheel = Math.Clamp(w.Wheel, ArmRun.HandCloser, ArmRun.HandFurther);
            w.Elbow = Num(h, "e", 0) is var elbow && float.IsFinite(elbow) ? Math.Clamp(elbow, -180f, 180f) : 0;
            w.SlapId = Int(h, "sl", 0);
            w.SlapGroup = Int(h, "sg", 0) == 1;
            w.TailDrag = Int(h, "td", 0) == 1 && ZoneDef.All[zone].Kind == ZoneKind.Tail;
            // (every number from a pair: finite and in range, or not taken - nothing they send can put a bone anywhere wild)
            if(h.TryGetProperty("c", out var c) && Vec(c, 0, 3) is { } clicked && clicked.Length() < 5) w.Clicked = clicked;
            (w.Arm, w.Meet, w.Grasp) = ArmSync.Read(h);
            if(w.Grasp == ToldGrasp.Waiting && (!w.Stroking || zone != PenisZone)) w.Grasp = null;
            if(Str(h, "hb") is { Length: > 0 and <= 64 } hairLock) w.HairLock = hairLock;
            if(h.TryGetProperty("hd", out var hd) && Vec(hd, 0, 3) is { } heldSpot && heldSpot.Length() < 5) w.HeldSpot = heldSpot;
            w.HasIt = Int(h, "hk", 0) == 1;
            if(h.TryGetProperty("p", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 7 &&
               Vec(p, 0, 7) is { } pullOffset && Vec(p, 3, 7) is { } pullTurn && Finite(p[6]) is { } bulge) {
                w.PullOffset = Vector3.Clamp(pullOffset, new Vector3(-0.5f), new Vector3(0.5f));
                w.PullTurn = Vector3.Clamp(pullTurn, new Vector3(-MathF.PI), new Vector3(MathF.PI));
                w.PullBulge = Math.Clamp(bulge, -1f, 1f);
            }
            if(w.To.Length > 0 && !HandPlans.HandsGrab(ZoneDef.All[zone])) continue;
            wanted[side] = w;
        }
        // (their hand holding yours changing over while you follow late: shown when you've got there too - FollowNatural.cs)
        var swapLate = following.HandSwapLate(remote, wanted);
        if(swapLate > 0 && remote.Grabs.WantedLate == null) { remote.Grabs.WantedLate = wanted; remote.Grabs.WantedLateDue = Environment.TickCount64 / 1000.0 + swapLate; }
        else if(remote.Grabs.WantedLate != null && Array.Exists(wanted, w => w != null && w.To == MyIdent() && ZoneDef.All[w.Zone].Kind == ZoneKind.Hand)) remote.Grabs.WantedLate = wanted;   // (still waiting: the newest, when its moment comes)
        else { remote.Grabs.Wanted = wanted; remote.Grabs.WantedLate = null; }   // (...let go of meanwhile: at once)
    }

    internal static void ReceiveLeashes(RemotePlayer remote, JsonElement d) {
        remote.Leashes.LeashOut = Int(d, "lo", 0) == 1;
        var leashes = new List<WantedLeash>();
        remote.Leashes.CarrySkin = KnownSkin(Str(d, "lks"));
        static Vector3? Spot(JsonElement l, string name) {
            if(!l.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 3 ||
               !a[0].NumSingle(out var x) || !a[1].NumSingle(out var y) || !a[2].NumSingle(out var z)) return null;
            if(!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || MathF.Abs(x) >= 3 || MathF.Abs(y) >= 3 || MathF.Abs(z) >= 3) return null;
            return new Vector3(x, y, z);
        }
        if(d.TryGetProperty("ll", out var ll) && ll.ValueKind == JsonValueKind.Array)
            foreach(var l in ll.EnumerateArray()) {
                if(l.ValueKind != JsonValueKind.Object || leashes.Count >= Leashes.PerHand * 2) continue;
                var to = Str(l, "to");
                if(to.Length == 0) continue;
                leashes.Add(new WantedLeash {
                    To = to, Side = Math.Clamp(Int(l, "s", 1), 0, 1), Slot = Math.Clamp(Int(l, "n", 0), 0, Leashes.PerHand - 1), Skin = KnownSkin(Str(l, "k")),
                    CuffFront = Int(l, "cf", 0) == 1, Balloon = Int(l, "bl", 0) == 1, Crotch = Int(l, "cr", 0) == 1, Ok = Int(l, "ok", 0) == 1, Nipple = Spot(l, "np"), Minion = Spot(l, "ms"),
                    NippleOut = l.TryGetProperty("no", out var no) && no.NumSingle(out var noValue) && float.IsFinite(noValue) ? Math.Clamp(noValue, -0.03f, 0.06f) : 0f,
                    Spot = Spot(l, "sp"),
                    SpotOut = l.TryGetProperty("so", out var so) && so.NumSingle(out var soValue) && float.IsFinite(soValue) ? Math.Clamp(soValue, -0.3f, 0.3f) : 0f,
                    Length = l.TryGetProperty("len", out var len) && len.NumSingle(out var lenValue) && float.IsFinite(lenValue) ? Math.Clamp(lenValue, 0.1f, 1f) : 1f,
                });
            }
        remote.Leashes.WantedLeashes = leashes;
        remote.Leashes.Tune = null;
        if(d.TryGetProperty("lt", out var lt) && lt.ValueKind == JsonValueKind.Array && lt.GetArrayLength() >= 7) {
            float V(int i, float lo, float hi, float fallback) => lt[i].NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;
            remote.Leashes.Tune = new LeashTune(V(0, -0.03f, 0.08f, DefaultTune.NippleOut), V(1, -0.2f, 0.3f, DefaultTune.CrotchOut), V(2, -0.2f, 0.3f, DefaultTune.CrotchDown),
                V(3, 0f, 1f, DefaultTune.RingAlong), V(4, 0.3f, 3f, DefaultTune.RingSize), V(5, -0.05f, 0.1f, DefaultTune.MinionOut), V(6, 0.5f, 3f, DefaultTune.Size));
        }
        remote.Leashes.LeashMode = Int(d, "lm", 0);
        remote.Leashes.LeashClearance = d.TryGetProperty("lkb", out var lkb) && lkb.NumSingle(out var lkbValue) && float.IsFinite(lkbValue) ? Math.Clamp(lkbValue, 0f, 0.5f) : float.NaN;
        remote.Leashes.LeashChainScale = d.TryGetProperty("lsc", out var lsc) && lsc.NumSingle(out var lscValue) && float.IsFinite(lscValue) ? Math.Clamp(lscValue, 0.5f, 2f) : 1f;
        remote.Leashes.LeashFrontMode = remote.Leashes.LeashMode == 1;
    }

    private void ReceiveYank(RemotePlayer remote, JsonElement d) {
        var theirYanks = Int(d, "yk", 0);
        var yankTo = Str(d, "ykt");
        var yankMine = Objects.LocalPlayer is { } yankSelf ? IdentOf(yankSelf.Address) : string.Empty;
        if(remote.Leashes.YankCount >= 0 && theirYanks > remote.Leashes.YankCount && remote.Owner != 0 && byIdent.TryGetValue(yankTo, out var yankedHere) &&
           remote.Leashes.WantedLeashes.Any(w => w.To == yankTo && (yankTo == yankMine ? consents.IAcceptLeash(remote.Uid, w) : consents.LeashTakenBy(yankedHere, w, remote.Uid))) &&
           (DateTime.UtcNow - remote.Leashes.YankedAt).TotalSeconds >= 0.35) {   // (as often as your own clicks can - not a stream of them)
            remote.Leashes.YankedAt = DateTime.UtcNow;
            leashYanks.TriggerYank(remote.Owner, yankedHere);
        }
        remote.Leashes.YankCount = theirYanks;
    }

    /// <summary>They put you on their leash: your hand on theirs lets go - and your hold hands key with them goes off.</summary>
    private void LeashedLetsGo(RemotePlayer remote) {
        if(remote.Owner != 0 && Objects.LocalPlayer is { } leashSelf && IdentOf(leashSelf.Address) is { Length: > 0 } mine)
            foreach(var w in remote.Leashes.WantedLeashes)
                if(w.To == mine && consents.IAcceptLeash(remote.Uid, w)) {
                    var real = companions.PairOfCopy(remote.Owner) is var lr and not 0 ? lr : remote.Owner;
                    if(leading.IHoldHandOf(real)) { ReleaseHandsOn(remote.Owner); Log.Event("leash", $"{APair(remote.Uid)} put you on their leash - your hand lets go"); }
                    holdHandsKey.Stop(real);
                }
    }

    /// <summary>They pressed "let go of everything": your hands on them let go.</summary>
    private void ReceiveLetGo(RemotePlayer remote, JsonElement d) {
        var letGo = Int(d, "lg", -1);
        if(letGo >= 0) {
            if(remote.Grabs.LetGoCount >= 0 && letGo > remote.Grabs.LetGoCount && remote.Owner != 0) {
                ReleaseHandsOn(remote.Owner);
                // (your hold hands key on toggle, holding hands with them: off too)
                var real = companions.PairOfCopy(remote.Owner) is var r and not 0 ? r : remote.Owner;
                holdHandsKey.Stop(real);
                // (on your leash: they slipped off it)
                foreach(var line in leashes.Mine.ToList())
                    if(RemoteFor(line.Actor) == remote) {
                        Say($"[Slappy & Grabby] {NameOf(line.Actor)} let go of everything - off your leash.");
                        leashes.TakeOff(line, quiet: true);
                    }
                Log.Event("let go", $"{APair(remote.Uid)} let go of everything - your hands on them let go");
            }
            remote.Grabs.LetGoCount = letGo;
        }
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

public sealed partial class Plugin {
    internal static int Int(JsonElement e, string name, int fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.NumInt32(out var i) ? i : fallback;

    internal static float Num(JsonElement e, string name, float fallback) =>
        e.TryGetProperty(name, out var v) && Finite(v) is { } f ? f : fallback;

    /// <summary>A pair left, unpaired or went elsewhere: their hands let go.</summary>
    private void DropRemote(string uid) {
        if(!remotes.Remove(uid, out var remote)) return;
        consents.DropConsent(uid, remote);
        remote.Soft.PenisSoftTransfer = false;   // (their copy in GPose still goes by this one)
        keptFluidSync.Forget(uid);   // (gone and back between two sends - a reconnect, a new body: new to you all the same - CumKeepSync.cs)
        following.Forget(uid);
        foreach(var item in props.All) item.Refused?.Remove(uid);
        ReleaseRemoteHands(remote);
    }

    private void ReleaseRemoteHands(RemotePlayer remote) {
        foreach(var hold in remote.Hands) ReleaseRemoteHold(hold);
        remote.ClearOwner();
    }

    /// <summary>Between two others: as far as you're told, one of them has said yes to the other's DPS.</summary>
    private bool StrokeAgreed(RemotePlayer remote, nint on) => RemoteFor(on) is not { } them || IdentOf(remote.Owner) is not { Length: > 0 } by || IdentOf(on) is not { Length: > 0 } whose ||
        them.Dps.Accepts.Contains(by) || remote.Dps.Accepts.Contains(whose);

    private void DropAllRemotes() {
        foreach(var uid in new List<string>(remotes.Keys)) DropRemote(uid);
    }

    private void ReleaseRemoteHold(HandHold? hold) {
        if(hold == null || hold.Releasing) return;
        // (a part you're still pulling doesn't spring back with their hand)
        hold.LetGo(hold.Away || holds.HandOn(hands, hold.Actor, hold.Zone) != null ? HandRelease.SharedPart : HandRelease.LastHand);
    }

    internal static unsafe nint CompanionOf(nint actor) =>
        actor == 0 ? 0 : (nint)((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->CompanionData.CompanionObject;

    private const float PairHoldsWithin = 4f;   // (metres, for two of the usual size)
    internal static bool PairNearEnough(nint holder, nint held) => Root(holder, out var a, out _, out var sizeA) && Root(held, out var b, out _, out var sizeB) &&
        PairHoldsFrom(Vector3.Distance(a, b), sizeA.Y, sizeB.Y);
    internal static bool PairHoldsFrom(float apart, float sizeA, float sizeB) => float.IsFinite(apart) && apart < PairHoldsWithin * Math.Clamp(MathF.Max(sizeA, sizeB), 1, 3);

    // (the tail / a lock of hair a pair's hand has, this frame: one pair's spot it's pulled to - see UpdateRemotes)
    private readonly HashSet<(nint, string)> pairHasPart = new();

    /// <summary>Every frame (UI thread): each pair's hands onto what they hold, as they said.</summary>
    private void UpdateRemotes() {
        keptFluidSync.KeptSyncHere();   // (whose bodies are a pair's here: for the cum on them as they sent it - CumKeepSync.cs)
        pairHasPart.Clear();
        if(remotes.Count == 0) return;
        foreach(var (uid, remote) in remotes) {
            if(pairRoster.AccessOf(uid) == PairAccess.None) {
                DropRemote(uid);
                continue;
            }
            if(!pairRoster.OwnerOf(uid, out var owner)) {
                ReleaseRemoteHands(remote);
                keptFluidSync.KeptSyncHandOver(uid, 0);
                continue;
            }
            if(remote.BoundActor != 0 && remote.BoundActor != owner) {
                DropRemote(uid);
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
                    else on = byIdent.TryGetValue(w.To, out var found) ? found : 0;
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
                if(w != null) target = w.To == "self" ? remote.Owner : byIdent.TryGetValue(w.To, out var found) ? found : 0;
                // (a Lalafell - holding or held: not the breasts, butt, thighs, penis or balls - whatever their side sends)
                if(target != 0 && w != null && LalaOff(ZoneDef.All[w.Zone].Kind) && (DrawnLalafell(target) || PassedOut.Is(target) || DrawnLalafell(owner))) target = 0;
                // (stroking or fingering you: a DPS like any other - only one you've said yes to)
                if(target != 0 && w is { Stroking: true } && target != remote.Owner &&
                   (target == self ? !consents.StrokeOkFrom(remote, self, w, scene.Dps) : !StrokeAgreed(remote, target))) target = 0;
                // (a hand on a hand that's just been said no to)
                if(target != 0 && w != null && ZoneDef.All[w.Zone].Kind == ZoneKind.Hand &&
                    (target == self ? consents.HandsToldNo(uid, DateTime.UtcNow) : RemoteFor(target) is { } refusing && refusing.Consent.HandDenies.Contains(uid))) target = 0;
                // (their Touch tick off: their grabs / slaps don't land on you - hand holding has its own asking)
                if(target != 0 && target == self && w != null && ZoneDef.All[w.Zone].Kind != ZoneKind.Hand && !consents.PairTouchAllowed(remote.Uid)) target = 0;
                // (someone else's Touch off for this one: not shown here either)
                if(target != 0 && target != self && w != null && ZoneDef.All[w.Zone].Kind != ZoneKind.Hand && RemoteFor(target) is { } touched &&
                    IdentOf(remote.Owner) is { Length: > 0 } toucher && touched.Consent.Refuses(toucher)) target = 0;
                // (hair set not to be grabbed - yours, or theirs as they said: not shown)
                if(target != 0 && w != null && ZoneDef.All[w.Zone].Kind == ZoneKind.Hair && consents.HairRefused(target)) target = 0;
                if(w == null || target == 0) {
                    ReleaseRemoteHold(hold);
                    continue;
                }
                if(hold == null || hold.Actor != target || hold.Zone != w.Zone || hold.Finger != w.Finger || (hold.Grip.FingerWhich == 1) != w.FingerAnal || newSlap) {
                    // a new hold (or moved to another part, or from stroking to fingering): like yours start
                    ReleaseRemoteHold(hold);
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

    /// <summary>You're asking this pair: your hand on theirs, or your hold hands key on them.</summary>
    private bool IAskHands(RemotePlayer remote) {
        if(remote.Owner == 0) return false;
        if(leading.IHoldHandOf(remote.Owner)) return true;
        return holdHandsKey.Down && holdHandsKey.With != 0 && RemoteFor(holdHandsKey.With) == remote;
    }

    /// <summary>Added to your hands' state: who you accept, who you just denied (pairs around only - it's kept short).</summary>
    private void HandConsentState(StringBuilder text, int without) {
        var accepted = new StateList(text, "hk");
        foreach(var r in remotes.Values) if(r.Owner != 0 && consents.IAcceptHands(r.Uid) && consents.ConsentSaid(r, without)) accepted.Name(r.Uid);
        accepted.End();
        // (your whitelisted pairs here - the ones who get this; not being in it is unticking. Not the rest: who else you
        // whitelisted isn't theirs to know)
        Span<char> zone = stackalloc char[32];
        var length = 0;
        if(serverLink.SaidHere && Objects.LocalPlayer is { } me) zone.TryWrite(CultureInfo.InvariantCulture, $"{me.CurrentWorld.RowId}:{Client.TerritoryType}", out length);
        var always = new StateList(text, "ha");
        var count = 0;
        foreach(var p in config.SyncPairs) {
            if(!p.HandsOk || !pairRoster.Peers.TryGetValue(p.Uid, out var peer) || !peer.Online || !zone[..length].SequenceEqual(peer.Zone)) continue;
            always.Name(p.Uid);
            if(++count == 40) break;
        }
        always.End();
        var now = DateTime.UtcNow;
        consents.WriteHandUnticks(text, now);
        // (the hold hands key on a pair not agreed yet: asking them - their prompt comes up)
        if(holdHandsKey.Down && holdHandsKey.With != 0 && RemoteFor(holdHandsKey.With) is { } asked && !consents.HandsAgreed(asked))
            text.Append(",\"hq\":[\"").Append(asked.Uid).Append("\"]");
        consents.WriteHandDenials(text, now);
    }

    private void ReceiveHandConsent(RemotePlayer remote, JsonElement d) {
        static bool Lists(JsonElement d, string name, string uid) {
            if(uid.Length == 0 || !d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return false;
            foreach(var e in list.EnumerateArray()) if(e.ValueKind == JsonValueKind.String && e.GetString() == uid) return true;
            return false;
        }
        var accepts = Lists(d, "hk", pairRoster.Uid);
        if(accepts && !remote.Consent.AcceptsMe) Log.Event("hands", $"{APair(remote.Uid)} accepted holding hands with you");
        remote.Consent.AcceptsMe = accepts;
        // they tick you (Always Accept): that's their yes only - yours is still asked (the prompt). They untick you: theirs only
        // as well - what you've ticked for them is yours to untick
        var always = Lists(d, "ha", pairRoster.Uid);
        remote.Consent.AlwaysMe = always;
        remote.Consent.HeardConsent = true;
        var denies = Lists(d, "hn", pairRoster.Uid);
        if(denies && !remote.Consent.DeniesMe) {
            // they said no: your hand on theirs lets go
            Log.Event("hands", $"{APair(remote.Uid)} denied holding hands - letting go");
            if(remote.Owner != 0) {
                ReleaseHandsOn(remote.Owner);
                // (your hold hands key asking them: off)
                var real = companions.PairOfCopy(remote.Owner) is var r and not 0 ? r : remote.Owner;
                if(holdHandsKey.Stop(real)) Say($"[Slappy & Grabby] {NameOf(real)} said no to holding hands.");
            }
        }
        remote.Consent.DeniesMe = denies;
        remote.Consent.HandDenies.Clear();
        if(d.TryGetProperty("hn", out var no) && no.ValueKind == JsonValueKind.Array)
            foreach(var e in no.EnumerateArray()) if(remote.Consent.HandDenies.Count < 100 && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 and <= 32 } one) remote.Consent.HandDenies.Add(one);
        remote.Consent.AsksHands = Lists(d, "hq", pairRoster.Uid);   // (their hold hands key on you)
    }

    /// <summary>A hand of yours on someone who's turned it off meanwhile (or their hair, set not to be grabbed): let go. The same with someone who's passed
    /// out, where nobody's hand goes then - and with someone who isn't a pair of yours any more.</summary>
    private void UpdateTouchRefused() {
        bool Refused(nint actor, int zone) => consents.TouchRefused(actor) || (ZoneDef.All[zone].Kind == ZoneKind.Hair && consents.HairRefused(actor)) || (LalaOff(ZoneDef.All[zone].Kind) && PassedOut.Is(actor));
        if(!Client.IsGPosing && !StrangersTest)
            foreach(var hold in hands) {
                if(hold is not { Releasing: false }) continue;
                if(hold.Actor == (SelfActor()?.Address ?? 0) || ownActors.IsLocal(hold.Actor) || !IsPlayer(hold.Actor) || IsPair(hold.Actor)) { hold.Unpaired = -1; continue; }
                if(hold.Unpaired < 0) hold.Unpaired = clock.Elapsed.TotalSeconds;
                else if(clock.Elapsed.TotalSeconds - hold.Unpaired > 8) hold.LetGo(HandRelease.Refused);
            }
        foreach(var hold in hands) {
            if(hold is not { Releasing: false } || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand || !Refused(hold.Actor, hold.Zone)) continue;
            hold.LetGo(HandRelease.Refused);
        }
        if(grabbing.PressedPart is { } pressed && ZoneDef.All[pressed.Zone].Kind != ZoneKind.Hand && Refused(pressed.Actor, pressed.Zone)) grabbing.Release(clock.Elapsed.TotalSeconds);
    }

    private double handNoSaidAt = -100;
    private void ReleaseHandsOn(nint actor) {
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        var copy = companions.PairCopyOf(real);
        for(var s = 0; s < holds.Parked.Length; s++)
            if(holds.Parked[s] is { } p && (p.Actor == real || (copy != 0 && p.Actor == copy))) holds.ForgetParked(s);
        foreach(var h in hands)
            if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && (h.Actor == real || (copy != 0 && h.Actor == copy)))
                h.LetGo(HandRelease.HandsParted);
    }

    /// <summary>Every frame: who's asking (a pair's hand on yours, not agreed yet), "once" ending as hands part, the prompt.</summary>
    private void UpdateHandConsent() {
        if(Objects.LocalPlayer is not { } self) { consents.EndHandsAsk(); return; }
        var now = DateTime.UtcNow;
        string? asking = null;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            // (they've just said no, and your hand's on theirs again: off again)
            if(remote.Consent.DeniesMe && leading.IHoldHandOf(remote.Owner)) {
                ReleaseHandsOn(remote.Owner);
                // (the key still held: not taken again and again, and told once)
                if(RemoteFor(holdHandsKey.With) == remote) holdHandsKey.Stop(holdHandsKey.With);
                if(clock.Elapsed.TotalSeconds - handNoSaidAt > 5) Say($"[Slappy & Grabby] {NameOf(remote.Owner)} said no to holding hands a moment ago.");
                handNoSaidAt = clock.Elapsed.TotalSeconds;
            }
            var theirsOnMine = HoldsMyHandOnly(remote, self.Address);   // (a hand - their leash on you is asked about on its own: LeashConsent.cs)
            consents.TrackHands(remote.Uid, theirsOnMine || leading.IHoldHandOf(remote.Owner), theirsOnMine || remote.Consent.AsksHands, now, ref asking);
        }
        consents.DrawHandsPrompt(asking);
    }

    private string NameOf(nint actor) {
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var obj in Objects) if(obj.Address == real) return obj.Name.TextValue;
        return "Someone";
    }

    private LeashTune MyTune => new(config.LeashNippleSkinOut, config.LeashCrotchOut, config.LeashCrotchDown, config.LeashRingAlong, config.LeashRingSize, config.LeashMinionOut, config.LeashSize);

    /// <summary>The tuning of whoever holds this leash: yours, a pair's (as they sent it), or the defaults.</summary>
    private LeashTune TuneFor(nint holder) {
        if(holder == 0 || (SelfActor() is { } me && me.Address == holder)) return MyTune;
        return RemoteFor(holder)?.Leashes.Tune ?? DefaultTune;
    }

    private bool IsPlayer(nint actor) {
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var obj in Objects) if(obj.Address == real) return obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc;
        return false;
    }

    /// <summary>Walking together with this pair is agreed - hand in hand, or on a leash (theirs on you, or yours on them).</summary>
    private bool WalkAgreed(RemotePlayer remote) {
        if(consents.HandsAgreed(remote)) return true;
        if(carrying.ICarry(remote) || carrying.CarriesMe(remote)) return true;   // (carrying: said yes to - Carry.cs)
        if(tailDrag.Agreed(remote)) return true;                // (dragged by the tail: said yes to as carrying is - TailDrag.cs)
        if(remote.Owner == 0 || Objects.LocalPlayer is not { } self) return false;
        foreach(var line in remote.Leashes.LeashLines) if(line.Actor == self.Address) return true;   // (only there once you accepted)
        foreach(var line in leashes.Mine) if(RemoteFor(line.Actor) == remote && consents.LeashAcceptedBy(line)) return true;
        return false;
    }

    private bool WalkAgreedWith(nint actor) => RemoteFor(actor) is { } remote && WalkAgreed(remote);
}
