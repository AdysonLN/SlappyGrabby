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

namespace GrabbySlappy;

// Sync, part 2: your hands go to your pairs, theirs come to you.
//
// Sent (in "state", about 10 times a second at most, only when something changed):
//   {"v":1,"h":[{"s":side,"to":"self" | character hash,"z":zone,"g":grip along the penis,"c":[x,y,z] the clicked spot
//     (rest pose, the part's model space) or null,"w":wheel,"p":[offset xyz, turn xyz, bulge] the part's pull}, ...]}
// Received: the same from a pair - their character's arms are posed onto what they hold, exactly like yours are.
public sealed partial class Plugin {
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

    internal sealed class RemotePlayer {
        public readonly ToySent?[] Toybox = new ToySent?[2];      // (their Toybox toys, by hand - ToyBox.cs)
        public float Drunk, High, Wired;       // (how drunk, how high they are, how much caffeine's in them: RpDrunk.cs)
        public int TipsySeed = 1;
        public int Status;                     // (what's over their name, 0: nothing - CharacterStatus.cs)
        public OutBody? Out;                   // (passed out: RpPassOut.cs)
        public float OutWave;                  // (...or about to)
        public (Vector3 At, int Round)? Stood;            // (...and where they are themselves then, as they say)
        public LeanStood? Stance;                         // (where they've stepped to, no hand on it: SurfaceBody.cs)
        public LegPose[]? Legs;                           // (their legs put by hand there: LegHandle.cs)
        public LeanSaid[]? Leans;                         // (their hands on things: SurfaceHands.cs)
        public bool TipsyWalks = true;
        public List<RpSaid> RpProps = new();   // (what they hold: RpSync.cs)
        public (string Key, int What, int N)? RpShares; public int RpSharesSeen; public double RpSharesAt;   // (a hand of theirs on its way to what you hold out; not now: RpSharing.cs)
        public bool RpAsks; public long RpMissesFrom, RpAskedAt;   // (they've not heard all of mine; since when there's one of theirs I don't know what it is - 0: none; when theirs was last seen to)
        public Dictionary<int, (int As, RpSaid Said)>? RpKnown;   // (...each as last heard of: RpTold.cs)
        public readonly float[] SignSwing = new float[2], ToySwing = new float[2], FreeSwing = new float[2];   // (their elbows', by hand: ElbowHandle.cs, FreeElbow.cs)
        public readonly ToyGlide[] ToyGlides = { new(), new() };  // (...as they're drawn: between one word of them and the next)
        public readonly HashSet<string> ToyboxOk = new();         // (whose toys may go into them)
        public string ToyAskTo = string.Empty;                    // (who they're asking to use a toy on - an ident)
        public int CleanCount = -1;                          // (how often they cleaned themselves - a new one: cleaned here too)
        public Vector3? LipsOffset;   // (their lips moved off where they're found - clicked on their side, metres-ish, the head's axes)
        public (float Up, float Down, float Loose, float Side, float Out, float Raise)? PenisSwing;   // (soft: how far theirs swings up, down - deg - how loose; kept clear of balls and legs, by this gap - cm)
        public (bool On, float Droop, float Most, float Lower)? Balls;   // (their balls' physics: on, droop 0..1, most deg, lower m)
        public bool? PenisPhysicsOn;                        // (their shaft's physics on)
        public float? PenisSoftNow;                         // (how soft theirs is going, as they have it - 0 hard, 1 soft)
        public bool PenisSoftTransfer;                      // (theirs keeps its Customize+ spacing when soft - SoftSpacing.cs)
        public bool PenisHeldSoft;                          // (/slappy soft: theirs kept soft)
        public int PenisHardCount, PenisHardSeen = -1;       // (/slappy hard: each one sent - and the last one seen here)
        public (bool Softens, bool Shrinks)? PenisSoft;     // (after coming: their shaft softens, their balls draw in)
        public int? PenisMode;                               // (their penis now: -1 none, 0 erect, 1 flaccid)
        public CumStyle? CumStyle;                           // (how they come - their Cum settings)
        public int ClimaxCount = -1;
        public int SoloSeqSeen = -1;
        public int ReceiverStarts = -1;                      // (how often their body's come - a new one: shown here, ReceiverClimax.cs)                         // (their own climax, fingering themselves: the one shown here - SoloClimax.cs)
        public (int Count, Vector3 At, uint On, Vector3 Local)? ClimaxAim;   // (their aimed climax, as sent: which of theirs, where - on whose skin)
        public string[]? CumGroup;   // (who they've grouped with, no DPS - CumGroup.cs)
        public KeptSyncIn? KeptIn;   // (the cum on them as they send it - CumKeepSync.cs)
        public int ClimaxStarts = -1;                        // (how often they came - a new one: their shots shown here)                         // (how often they pressed the heart in a DPS - a new one: it plays here too)
        public int FloodStarts = -1;                         // (how many push-outs they've started - -1 not heard yet)
        public float DpsSpeed = 1f;                          // (the speed they set their DPS to - 1 none)
        public int DpsSpeedSeq = -1;                         // (how many times they've changed it - -1 not sent: an older plugin)
        public int DpsSpeedSeqSeen = -1;
        public long DpsSpeedChangedAt;                       // (when their last change of it came in here - ms; 0: none seen)
        public bool RatesTaken;                              // (their plugin takes a hand's, a mouth's speed asked of it - DpsRates.cs)
        public (string To, int Kind, float Value, int N)[]? RateWishes;   // (...and what they've asked of whose)                     // (...the last of those taken on here)
        public string Uid = string.Empty;                    // their sync code
        public readonly AnimSide Anim = new();               // another plugin's animations with them (AnimSync.cs)
        public bool HairOff;                                 // (their hair can't be grabbed)
        public bool GrabTwist = true;                        // (they turn toward what they grab)
        public TrunkLean Lean;                               // (their upper body leant for a told arm, "nl")
        public float[]? HoldNudges;                          // (holding hands: where they'd have you stand - hand in hand x/z, face to face x/z)
        public double HoldNudgeAt;                           // (...when they last moved it: unix seconds)
        public double HoldPoseAt;                            // (when they last picked a way of holding hands)
        public Dictionary<string, (int Step, double At)>? HoldPoses;   // (...and per hand they hold: by whose)
        public int HoldChainCount = -1;                      // (their swaps of places along a chain: a new one acted on)
        public DateTime HoldSwapsFrom;                       // (...those of this second - a few at most)
        public int HoldSwaps;
        public bool AcceptsMe, DeniesMe;                     // hand holding: they accepted you / just denied you (HandConsent.cs)
        public bool AlwaysMe, HeardConsent;
        public bool AsksHands;                               // (their hold hands key on you, not agreed yet: you're asked)                  // (they whitelisted you; heard from them at least once)
        public nint BoundActor;                              // actual local actor, before any display copy
        public nint Owner;                                   // their character here (0: not around)
        public readonly FightSide Fight = new();             // their side of a fight (Fight.cs)
        public readonly CarrySide Carry = new();             // whom they carry, whose carrying they accept (Carry.cs)
        public readonly DpsSide Dps = new();                 // their spots, and whose theirs is in (Dps.cs)
        public readonly HandHold?[] Hands = new HandHold?[2];
        public WantedHold?[] Wanted = new WantedHold?[2];
        public System.Collections.Generic.List<LeadInfo>? Watching;   // whom else they walk by the hand (watching them: Watchers.cs)
        public Vector3? SaysAt;                              // where they are (they say - following you): their real character's spot
        public DateTime SaysAtTime;
        public int LetGoCount = -1;                          // their "let go of everything" presses - a new one: your hands on them let go
        public LeadInfo? Lead;                               // leading you by the hand: where they want you (WalkWithPair.cs)
        public int ClaimCount = -1;                          // their movement key presses (LeadSwap.cs) - -1: not heard yet
        public DateTime ClaimAt;                             // when their last press reached you
        public string Follows = string.Empty;                // whom they walk after now (their ident) - a chain: LeadSwap.cs
        public DateTime JoinedAt;                            // hands last joined with theirs (WalkWithPair.cs)
        public bool LeashOut;                                // a free leash carried in their hands (Leash.cs)
        // (when they picked how you two hold hands, by what it's about: as they said, and as it's taken here)
        public readonly Dictionary<string, (double Said, double At)> PickTimes = new();
        /// <summary>When they picked, against your own picks: as they say - never later than when it came (a clock running
        /// ahead, or a time made up, would win over yours for good).</summary>
        public double PickedAt(string what, double said) {
            if(PickTimes.TryGetValue(what, out var known) && known.Said == said) return known.At;
            if(PickTimes.Count > 32) PickTimes.Clear();
            var at = Math.Min(said, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
            PickTimes[what] = (said, at);
            return at;
        }
        public List<WantedLeash> WantedLeashes = new();      // their leashes on people, as they said
        public LeashTune? Tune;                              // (how their leashes sit - their tuning; null: not said - the defaults)
        public bool LeashAcceptsMe, LeashDeniesMe;           // your leash on them: they accepted it / just denied it (LeashConsent.cs)
        public readonly HashSet<string> LeashAccepts = new();   // (everyone whose leash they accept, by code)
        public string CarrySkin = LeashSkinClassic;          // (the free one they carry: its look)
        public List<LeashLine> LeashLines = new();
        public bool LeashFrontMode;
        public WantedHold?[]? WantedLate;   // (hands kept back a moment: following them late - FollowNatural.cs)
        public double WantedLateDue;
        public int HoldPoseStep;   // (their count toward which way hands are held: /slappy cpose)
        public int LeashMode;   // (their leash mode: 0 pulled behind, 1 walked in front, 2 free)
        public float LeashClearance = float.NaN;   // (how far their chains keep off the leashed ones' bodies - not sent: as yours)
        public float LeashChainScale = 1f;         // (their chains' links bigger / smaller)
        public string KissTo = string.Empty;                 // (whom their lips are on, and which spot of that one's skin - Kiss.cs)
        public int KissVertex = -1;
        public Vector2 KissTilt;
        public readonly HashSet<string> KissAccepts = new(), KissDenies = new();   // (whose kisses they take, right now - and whose they've just said no to)
        public readonly HashSet<string> TouchDenies = new(), TouchAllows = new();   // (whose grabs and slaps they've turned off - "*": everyone's but those - HandConsent.cs)
        public bool Refuses(string ident) => TouchDenies.Contains(ident) || (TouchDenies.Contains("*") && !TouchAllows.Contains(ident));
        public readonly HashSet<string> HandDenies = new();   // (whose hand they've just said no to, by code)
        public string Ident = string.Empty;                  // (their character's hash)
        public bool KissCrouch = true;                       // (their legs take part in a kiss - on them, too: their own setting)
        public float[] DangleStrength = { 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f };
        public bool? MouthOpens;                             // (DPS mouth: their face goes with it - and the jaw how far)
        public float? MouthJaw;
        public float? Throat;                                // (...and their throat's swell: 0 off)
        public (float From, float To)? ThroatDepth;          // (...from how deep, to how deep)
        public (bool Sucks, bool Gags, float Volume, int Suck, int Gag, float GagVolume)? Bj;   // (...and the sounds from their mouth: which)
        public (bool Bob, float BobSpeed, float BobFrom, float BobTo, bool Lick, float LickSpeed, float LickLength, bool Tongue, float LickVolume)? Oral;
        public (float Pussy, float Rim)? LickGap;   // (their licking mouth further off the skin / closer in, cm)
        public (float Move, float Bob, float Depth, bool Mirror)? Tits;   // (...and how far their breasts go, their torso bobs, between-the-breasts - Tits.cs; null: not sent, as usual)   // (...and their head bobbing / licking by itself - Oral.cs; null: not sent, none)
        public (bool Pussy, bool Butt)? Gapes;      // (DPS: their pussy, butthole stay open a while after)
        public float BellyFill;                     // (how full their belly is - 0..1)
        public (bool PussyOn, float Pussy, bool ButtOn, float Butt)? Holes;   // (DPS: their pussy, butthole open round it - how much)
        public (float From, float To)? BellyDepth;          // (where their belly starts to swell, and is all the way - m)
        public (bool On, float Strength, int Style, bool Tongue, bool Drool, int GiverStyle, bool GiverTongue)? Faces;
        public (int Style, float Strength, bool Tongue, bool Drool, float Mouth, float Cheeks, int MouthStyle)? IdleFace;
        public bool IdleFaceInEmotes = true;   // (their idle face worn over an animation's own expression too - as they set it)
        public float FaceTongueLift, FaceTongueSide, IdleTongueLift, IdleTongueSide;   // (their tongue tipped up / down, degrees - the DPS faces', the idle face's)
        public Vector3 FaceLipRest, FaceTongueRest;
        public (bool On, int Voice, float Volume, float Rate)? Moan;    // (their moans - Moans.cs)
        public (bool On, float At, float Give)? Knot;        // (their shaft's knot - Knot.cs)
        public string? GrabTitsTo;                           // (their hands on someone's breasts by Grab Tits: whose - "self" their own)
        public int GrabTitsClimaxSeen = -1;
        public bool GrabTitsClimaxNew;
        public volatile bool DpsOkNow;                        // (DPS allowed with them now - worked out each frame on the UI: milking you by hand)
        public int SquirtStarts = -1, MilkStarts = -1;       // (their squirting / milk started - counted: a new one, shown - FluidSync.cs)
        public volatile int MilkByHand;                       // (their milk coming by hand now: which nipples - FluidSync.cs)
        public volatile (string To, int Sides)[] MilkHands = Array.Empty<(string, int)>();   // (whose breasts their hands milk - MilkKey.cs)
        public bool MilkDripping, PussyDripping;             // (dripping on and on, as they say)
        public FluidLook? Fluids;                            // (their liquids' spots, thickness, aim, power)
        public (int Hole, System.Numerics.Vector3 At, float Width)[] Puddles = Array.Empty<(int, System.Numerics.Vector3, float)>();   // (their drip puddles as they lie)
        public int HoleDrips = -1;                           // (their holes' drips: sent - a new one, shown - CumPullOut.cs)
        public CageSetup? Cage;
        public int CageSquirt;                               // (...coming in it: 0 cum, 1 a squirting stream, 2 a splash)                              // (the cage they wear, its hole and drip point - Cages.cs)
        public TipSettings? Tip;                             // (their shaft's tip as they set it up - TipSync.cs)
        public (bool On, int Sound, float Boost, bool Echo)? Plap;     // (their impact sound - Plaps.cs)
        public float? React;                                 // (how strongly their body takes an impact - React.cs)
        public int[]? JiggleStyle;                           // (how each part of theirs jiggles - Jiggle.cs's styles; null: not sent)
        public float[]? Jiggle;                              // (how strong each part of theirs jiggles - Jiggle.cs; null: not sent)
        public int DangleStyle;                              // (how their loose parts move - Dangle.cs LooseStyles)
        public int Dangle;                                   // (which of their parts hang loose - Dangle.cs)
        public int DangleSides;                              // (...one side only, of those with two - Dangle.cs DangleSideBits)
        public float Crouch;                                 // (how far down they've crouched by hand - Crouch.cs)
        public bool GrabCrouch;                              // (they crouch and kneel to reach what they grab - their own setting)
        public int KissSounds;
        public bool PhoneUp;                                 // (their selfie phone up - Phone.cs)
        public readonly PhoneGlide PhoneGlide = new();        // (where they say it is, played back smoothly - the four below as it's drawn now)
        public string PhoneLook = string.Empty;
        public Vector3? PhoneStick;   // (their selfie stick: from the grip to its far end, their body's frame - null: none)
        public float PhoneStickSwing = StickSwingUsual;   // (how far their elbow's swung out, holding the stick - radians)
        public Vector3? PhoneFaces;   // (the way its screen faces in a selfie, their body's frame - null: at their face)
        public PhonePose? PhoneHeld;                         // (how they hold it - their "Me"; null: an older plugin, yours used)
        public Vector3 PhoneOffsetShown = new(float.NaN);
        public bool PhoneLevel;                              // (said from the way they face, their lean left out - a selfie)
        public float PhoneLevelShown;
        public bool PhoneFilming;                            // (they film with its back camera - PhoneBack.cs)
        public float[]? PhoneHeldShown;
        public int Sign;                                     // (the hand sign they're making - HandSigns.cs; 0: none)
        public SignPlace? SignHeld;
        public SignChoice? RaisedSign;
        public Vector3? PointAim;
        public DuoState? Duo;
        public int AnsweredDuoToken;
        public (int Token, DuoStage Stage, bool Parsed) LastDuoTrace;
        public readonly (Vector3 Move, Quaternion Turn, Vector3 Elbow)?[] SignEdit = new (Vector3, Quaternion, Vector3)?[2];   // (their sign's edit, each hand: SignEdit.cs)
        public ushort Face;                                  // (the face pose they hold - Expressions.cs; 0: none)
        public int FacePlays;                      // (how their hold's drawn - eased to PhoneHeld, not snapped)
        public int PhoneHand;                                // (their phone hand: 0 left, 1 right - mirrored)
        public float PhoneSize = float.NaN;                  // (their phone's size; NaN: not said - yours used)
        public DateTime SlapSoundsFrom;                      // (their slaps' sounds this second - a few at most)
        public int SlapSounds;
        public DateTime YankedAt;
        public bool UndressSaidNo;                           // (they're saying no to your undressing them)
        public int UndressCount = -1, UndressWanted;         // (their asks to undress you: a new one - and the piece asked for, waiting for your answer)
        public DateTime UndressAskedAt;
        public bool HuggingMe;                             // (their hug on you: counted once, when it starts)
        public DateTime HugCountedAt;
        public int YankCount = -1;                           // (their yanks: a new one - played here too)                          // (walking them in front of them: their arms forward)          // ...found here (replaced whole: read by the bone update)
    }

    private readonly Dictionary<string, RemotePlayer> remotes = new();
    private readonly Dictionary<string, nint> byIdent = new();
    private string lastSentState = string.Empty;
    private const int MaxStateLength = 7900;   // (the relay takes 8 KB at most)
    private bool stateTooBigSaid;
    private DateTime lastStateAt;
    private long stateLookedAt;
    private (HandHold?, HandHold?, bool?, bool?) stateHolding;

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
        if(PairOfCopy(actor) is var real and not 0) actor = real;   // (a pair's copy: who it's a copy of)
        if(ObjectPlace(actor) is >= 0 and var place && Objects[place] is { } obj && obj.Address == actor) {
            if(obj.ObjectIndex >= 200 || obj is not IPlayerCharacter pc) return string.Empty;   // (GPose copies, NPCs: not shared)
            return Presence.IdentOf(pc).Ident;
        }
        return string.Empty;
    }

    // ------------------------------------------------------------------ sending yours

    internal static string F(float v) => float.IsFinite(v) ? v.ToString("0.###", CultureInfo.InvariantCulture) : "0";   // (never "NaN": nobody could read the state)

    /// <summary>Your hands as the "state" message (empty list: holding nothing).</summary>
    private readonly StringBuilder stateText = new(4096);
    // (without: too much for one message, what's left out of it. 1: your props - 2: how things of yours look too (your tip, your cum,
    // plaps, being rocked, lips, how your leashes sit) - 3: jiggle, mouth and holes too. In that order, and nothing more: only what a
    // pair's plugin, 0.1.1885's too, has something of its own for or keeps as it was. All the rest means "off", "no" or "never" by not
    // being there: an animation or a hold would end, a refusal be taken back, what's counted be done over again. 4: your yes to hands and
    // leashes only for those near you - HandConsent.cs. Still too long: some of that goes all the same, so your no and your letting go
    // get out - StateTrim.cs)
    private StringBuilder HandsState(int without = 0) {
        rpLeftOut = without >= 1;   // (said, so they stay as they were there: RpSync.cs)
        consentShort = without >= 4;
        bool looks = without < 2, moves = without < 3;
        var text = stateText.Clear().Append("{\"v\":1,\"h\":[");
        var self = Objects.LocalPlayer;
        var first = true;
        if(self != null && !Client.IsGPosing)
            foreach(var hold in hands) {
                if(hold == null || hold.Releasing || hold.Test) continue;
                if(hold.Actor == dpsPropHandActor || PropShaftOf(hold.Actor) != null) continue;   // (on the test toy: your screen only)
                var to = hold.Actor == self.Address ? "self" : IdentOf(hold.Actor);
                if(to.Length == 0) continue;
                if(!first) text.Append(',');
                first = false;
                text.Append("{\"s\":").Append(hold.Side).Append(",\"to\":\"").Append(to).Append("\",\"z\":").Append(hold.Zone);
                if(hold.SlapId != 0) text.Append(",\"sl\":").Append(hold.SlapId).Append(hold.SlapGroup ? ",\"sg\":1" : string.Empty);   // (a slap by hand)
                if(hold.HasChain) text.Append(",\"g\":").Append(F(MathF.Round(hold.GripT * 50) / 50));
                if(ZoneDef.All[hold.Zone].Kind == ZoneKind.Hair) text.Append(HairHoldState(hold));
                // (the tail: where along it and where the hand has it, as you see it - their screen bends it there too. Dragging
                // them by it - TailDrag.cs: said so; an older client takes it as a plain hold)
                if(ZoneDef.All[hold.Zone].Kind == ZoneKind.Tail && !hold.HasChain) {
                    text.Append(",\"g\":").Append(F(MathF.Round(hold.GripT * 50) / 50)).Append(LooseSpotState(hold));
                    if(hold.TailDrag) text.Append(",\"td\":1");
                }
                if(hold.GripFrom != 0) text.Append(",\"gf\":").Append(hold.GripFrom);
                if(hold.Stroking) {
                    text.Append(",\"st\":1,\"gl\":").Append(F(Math.Clamp(config.PenisGripTilt, 0f, 60f)));
                    // (the stroke itself - its speed, its length, where in it the hand is: each screen runs it from these)
                    text.Append(",\"sp\":").Append(F(MathF.Round(hold.StrokeSpeed))).Append(",\"sa\":").Append(F(MathF.Round(hold.StrokeAmount * 100) / 100))
                        .Append(",\"ph\":").Append(F(MathF.Round((float)(hold.StrokePhase - Math.Floor(hold.StrokePhase / (Math.PI * 2)) * Math.PI * 2) * 20) / 20));
                    if(hold.Finger) text.Append(",\"fg\":1");
                    if(hold.Finger && hold.FingerWhich == 1) text.Append(",\"fa\":1");   // (the butthole - older versions: her pussy)   // (fingering her, not stroking: her pussy's spot)
                }
                if(hold.ThumbToBase) text.Append(",\"gb\":1");
                if(hold.StrokeThick != 0) text.Append(",\"gk\":").Append(F(hold.StrokeThick));
                if(hold.StrokeNudge != Vector2.Zero) text.Append(",\"gn\":[").Append(F(hold.StrokeNudge.X)).Append(',').Append(F(hold.StrokeNudge.Y)).Append(']');
                if(hold.FingerHigh != 0) text.Append(",\"gh\":").Append(F(hold.FingerHigh));
                if(hold.Stroking && hold.PatMode != 0) text.Append(",\"pk\":").Append(hold.PatMode);
                if(hold.PatTurn != Vector3.Zero) text.Append(",\"pt\":[").Append(F(MathF.Round(hold.PatTurn.X))).Append(',').Append(F(MathF.Round(hold.PatTurn.Y))).Append(',').Append(F(MathF.Round(hold.PatTurn.Z))).Append(']');
                if(hold.ClickedVertex >= 0 && hold.ClickedCloud is { } cloud && hold.ClickedVertex < cloud.Vertices.Count) {
                    var rest = cloud.Vertices[hold.ClickedVertex].Rest;
                    text.Append(",\"c\":[").Append(F(rest.X)).Append(',').Append(F(rest.Y)).Append(',').Append(F(rest.Z)).Append(']');
                }
                // (a click the measured arm may take: said before it's settled, or theirs would start with a plain one)
                if((hold.NewArm == null && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin ? ToldArm.None : hold.Told) is { } arm) {
                    text.Append(",\"na\":"); arm.Write(text);
                    if(hold.Meet != default) text.Append(",\"nm\":[").Append(F(hold.Meet.X)).Append(',').Append(F(hold.Meet.Y)).Append(',').Append(F(hold.Meet.Z)).Append(']');   // (your other arm come to meet it: ArmMeet.cs)
                }
                if(hold is { Grasp: true, GraspTold: { } grasp }) { text.Append(",\"ng\":"); grasp.Write(text); }   // (a hand DPS held by its grasp: HandGrasp.cs)
                text.Append(",\"w\":").Append(F(HandDistanceLocked ? LockedHandDistance : config.HandDistance));
                if(MathF.Round(float.IsNaN(hold.ElbowGoal) ? hold.ElbowTwist : hold.ElbowGoal) is var elbowAt and not 0) text.Append(",\"e\":").Append(F(elbowAt));
                if(bodies.TryGetValue(hold.Actor, out var body) && body.Springs[hold.Zone] is { } spring && !hold.Away) {
                    Vector3 o = spring.OffsetTarget, t = spring.TurnTarget;
                    text.Append(",\"p\":[").Append(F(o.X)).Append(',').Append(F(o.Y)).Append(',').Append(F(o.Z)).Append(',')
                        .Append(F(t.X)).Append(',').Append(F(t.Y)).Append(',').Append(F(t.Z)).Append(',').Append(F(spring.BulgeTarget)).Append(']');
                }
                text.Append('}');
            }
        text.Append(']');
        if(leashLines.Count > 0) {
            text.Append(",\"ll\":[");
            var firstLine = true;
            foreach(var line in leashLines) {
                var to = Objects.LocalPlayer is { } me && line.Actor == me.Address ? "self" : IsCompanion(line.Actor) && line.MinionRest != null ? "mself" : IdentOf(line.Actor);
                if(to.Length == 0) continue;   // (an NPC: nobody else sees them on it)
                if(!firstLine) text.Append(',');
                firstLine = false;
                text.Append("{\"to\":\"").Append(to).Append("\",\"s\":").Append(line.Side).Append(",\"n\":").Append(line.Slot)
                    .Append(",\"k\":\"").Append(line.Skin).Append('"');
                if(line.CuffFront) text.Append(",\"cf\":1");
                if(line.Balloon) text.Append(",\"bl\":1");
                if(line.Length < 0.995f) text.Append(FormattableString.Invariant($",\"len\":{line.Length:0.##}"));
                if(to != "mself" && LeashAcceptedBy(line.Actor)) text.Append(",\"ok\":1");   // (they said yes: the others see it on them)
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
            if(yankCount > 0 && yankTo != 0 && IdentOf(yankTo) is { Length: > 0 } yanked)
                text.Append(",\"yk\":").Append(yankCount).Append(",\"ykt\":\"").Append(yanked).Append('"');
        }
        text.Append(CarryState());
        text.Append(KissState());
        text.Append(TouchState());
        if(config.HairOff) text.Append(",\"nh\":1");
        if(!config.GrabTwist) text.Append(",\"gtw\":0");   // ("gtw": "gt" is Grab Tits' too - sent after this, it was the one read)
        text.Append(ArmLeanState());
        text.Append(HoldNudgeState());
        text.Append(HoldChainState());   // (your hair: not to be grabbed)
        text.Append(DuoPacket());
        text.Append(characterStatus.State());
        text.Append(AnimState());
        text.Append(",\"ses\":").Append(syncSession);
        if(!config.KissCrouch) text.Append(",\"kc\":0");   // (your legs take no part in a kiss on your lips)
        if(config.GrabCrouchOn) text.Append(",\"gc\":1");   // (you crouch and kneel to reach a grab: pairs see you do it)
        if(holdPoseStep != 0 || holdPoseAt > 0) text.Append(",\"hps\":").Append(holdPoseStep);
        if(holdPoseAt > 0) text.Append(FormattableString.Invariant($",\"hpa\":{holdPoseAt:0.###}"));
        text.Append(HoldPosesState());   // (which way of holding hands: /slappy cpose)
        return text.Append(LeadState()).Append(",\"lc\":").Append(claimCount).Append(HandConsentState()).Append(LeashConsentState()).Append(",\"lg\":").Append(letGoCount).Append(leashCarry ? $",\"lo\":1,\"lks\":\"{leashCarrySkin}\"" : string.Empty).Append(SelfSpotState()).Append(PhoneState()).Append(SignState()).Append(FreeElbowState()).Append(FaceState()).Append(crouching.CrouchState()).Append(DangleState(config)).Append(FollowState()).Append(UndressState()).Append(HugState()).Append(FightState()).Append(DpsState()).Append(RemoteToyState()).Append(ToyboxState()).Append(RpState()).Append(TipsyState()).Append(PassOutState()).Append(LeanState()).Append(StanceState()).Append(LegsState()).Append(moves ? JiggleState(config) : string.Empty).Append(looks ? ReactState(config) + PlapState(config) : string.Empty).Append(KnotState(config)).Append(looks ? TipState(config) : string.Empty).Append(CageState()).Append(MoanState(config)).Append(FaceMoodState(config)).Append(IdleFaceState()).Append(DpsSpeedState(config)).Append(RateState()).Append(ClimaxSyncState()).Append(looks ? CumStyleState(config) : string.Empty).Append(PenisModeState()).Append(PenisSoftState(config)).Append(SoftSpacingState()).Append(looks ? LipsState(config) : string.Empty).Append(CleanSyncState()).Append(KeptSyncSaysState()).Append('}');
    }

    /// <summary>A hand on a lock of hair: how far along it ("g"), which lock ("hb": its tip bone) and where the held spot
    /// is as you see it ("hd": LooseSpotState) - their screen bends that lock there too.</summary>
    private string HairHoldState(HandHold hold) {
        var text = new StringBuilder(",\"g\":").Append(F(MathF.Round(hold.GripT * 50) / 50));
        // (the hand's own lock - out of reach for now too; else the one being pulled)
        var hairLock = hold.HairLock ?? (hairPicked.TryGetValue(hold.Actor, out var pulled) ? pulled : null);
        if(hairLock != null && hairLock.Length <= 64 && hairLock.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_'))
            text.Append(",\"hb\":\"").Append(hairLock).Append('"');
        return text.Append(LooseSpotState(hold)).ToString();
    }

    /// <summary>A hand on the tail / a lock of hair: where it has it as you see it ("hd": against the bone it hangs from - see
    /// LooseBase) - their screen bends it there too. "hk": the hand has it (not let go of for now, out of reach) - their screen
    /// leaves letting go of it to yours.</summary>
    private string LooseSpotState(HandHold hold) {
        if(!hold.Loose || !Root(hold.Actor, out var at, out var turn, out var scale) || !LooseBase(hold.Actor, hold.Zone, out var baseAt, out var baseTurn))
            return string.Empty;
        var model = Vector3.Transform(hold.GripPointWorld - at, Quaternion.Inverse(turn)) / scale;
        // (to 5 mm: a hand resting on it sends nothing new)
        var spot = Vector3.Transform(model - baseAt, Quaternion.Inverse(baseTurn));
        spot = new Vector3(MathF.Round(spot.X / 0.005f), MathF.Round(spot.Y / 0.005f), MathF.Round(spot.Z / 0.005f)) * 0.005f;
        return ",\"hd\":[" + F(spot.X) + "," + F(spot.Y) + "," + F(spot.Z) + "]" + (hold.Away ? string.Empty : ",\"hk\":1");
    }

    /// <summary>A held spot of the tail / a lock of hair from a pair ("hd": against the bone it hangs from) - where that is here
    /// (model space).</summary>
    private bool LooseSpotHere(nint actor, int zone, Vector3 onBase, out Vector3 model) {
        model = default;
        if(!LooseBase(actor, zone, out var baseAt, out var baseTurn)) return false;
        model = baseAt + Vector3.Transform(onBase, baseTurn);
        return true;
    }

    private bool rpLeftOut;
    private int rpLeftOutSaid;   // (as much of it as was said to be left out: HandsState)
    /// <summary>How long it is on its way (UTF-8: what the relay counts) - not how many characters.</summary>
    internal static int StateBytes(StringBuilder text) {
        var bytes = 0;
        foreach(var part in text.GetChunks()) bytes += Encoding.UTF8.GetByteCount(part.Span);
        return bytes;
    }
    /// <summary>A number that's none, anywhere in it: nobody could read any of it. (Only as a value: a name may have those letters in it.)</summary>
    internal static void StateNumbers(StringBuilder text) {
        foreach(var before in StateBefore) foreach(var none in StateNone) text.Replace(before + none, before + "0");
    }
    private static readonly string[] StateBefore = { ",", "[", ":" }, StateNone = { "NaN", "-Infinity", "Infinity" };

    private void SendHands() {
        if(sync == null || syncUid.Length == 0) return;
        // at most ~10 a second (the last one always goes: it's built and sent once the wait is over)
        if((DateTime.UtcNow - lastStateAt).TotalSeconds < 0.1) return;
        // (put together to see if anything's new: some 30 times a second, not every frame - it's most of the garbage there is with nothing
        // going on. A hand that takes hold, lets go or slaps: at once)
        var holding = (hands[0], hands[1], hands[0]?.Releasing, hands[1]?.Releasing);
        if(holding == stateHolding && Environment.TickCount64 - stateLookedAt is >= 0 and < 30) return;
        (stateHolding, stateLookedAt) = (holding, Environment.TickCount64);
        var built = HandsState();
        StateNumbers(built);
        var size = StateBytes(built);
        // (more than there's room for: some of it left out, before nothing goes at all)
        var without = 0;
        while(size > MaxStateLength - 60 && without < 4) {
            built = HandsState(++without);
            StateNumbers(built);
            size = StateBytes(built);
        }
        // (still: the longest of the rest, never what you refuse or let go of)
        List<string>? gone = null;
        if(size > MaxStateLength - 60) {
            without = 5;
            built = new StringBuilder(StateTrim.Fit(built.ToString(), MaxStateLength - 60, gone = new()));
            size = StateBytes(built);
        }
        if(without > rpLeftOutSaid) Log.Warning($"[sync] too much at once: your props{(without < 2 ? "" : without < 3 ? " and how things of yours look" : without < 4 ? ", how things of yours look and your jiggle" : ", how things of yours look, your jiggle and your yes to who's further off")} aren't sent for now{(gone == null ? "" : ", nor the longest of the rest: ")}{new OurText(gone == null ? "" : string.Join(", ", gone))}, the rest is");
        if(without == 0 || without > rpLeftOutSaid) rpLeftOutSaid = without;
        // (a page of the cum on you, if one's due and there's room for it beside the rest: it goes even with nothing else
        // changed - CumKeepSync.cs)
        // Timestamp only outgoing snapshots, never the state used for change detection.
        var stamp = duoState is { Preview: null } && config.Enabled
            ? FormattableString.Invariant($",\"duoSent\":{DuoNow}") : string.Empty;
        stamp += AnimStamp();
        var room = MaxStateLength - size - stamp.Length;
        var page = room >= 0 ? KeptSyncState(room) : string.Empty;
        // (what you've put down, a few at a time, in what's left of it: RpTold.cs)
        if(room > page.Length) page += RpTellSome(room - page.Length);
        // (the same as last sent - as good as every frame: told by looking, not made a string first)
        if(page.Length == 0 && built.Equals(lastSentState.AsSpan())) return;
        if(room < 0) {
            if(!stateTooBigSaid) { stateTooBigSaid = true; Log.Warning($"[sync] what you hold is too much to send ({size + stamp.Length} bytes) - not sent"); }
            return;
        }
        stateTooBigSaid = false;
        var state = built.ToString();
        lastStateAt = DateTime.UtcNow;
        lastSentState = state;
        sync.Send("{\"t\":\"state\",\"d\":" + (page.Length + stamp.Length > 0 ? state[..^1] + stamp + page + "}" : state) + "}");
        if (stamp.Length > 0) TraceDuoSent();
    }

    // ------------------------------------------------------------------ theirs

    private void ReceiveState(string uid, nint owner, JsonElement root) {
        if(uid.Length == 0 || !root.TryGetProperty("d", out var d) || d.ValueKind != JsonValueKind.Object) return;
        if(!d.TryGetProperty("h", out var list) || list.ValueKind != JsonValueKind.Array) return;
        NotePairSession(uid, Int(d, "ses", 0));
        if(remotes.TryGetValue(uid, out var previous) && previous.BoundActor != 0 && previous.BoundActor != owner)
            DropRemote(uid);
        var back = !remotes.TryGetValue(uid, out var remote);
        if(back) remotes[uid] = remote = new RemotePlayer { Uid = uid };
        remote!.BoundActor = owner;
        remote.Ident = IdentOf(owner);
        if(back) OnceAgain(uid, remote);   // (gone for a moment only: ConsentRules.cs)
        // (each part on its own: one that can't be read costs that one, and is said once for each pair and part)
        void Part(string what, Action<Plugin, RemotePlayer, JsonElement> read) {
            try { read(this, remote, d); }
            catch(Exception ex) { StateUnread(uid, what, ex); }
        }
        // (what they agree to, what they refuse and their letting go: before anything else)
        Part("hands' consent", static (p, r, d) => p.ReceiveHandConsent(r, d));
        Part("leashes' consent", static (p, r, d) => p.ReceiveLeashConsent(r, d));
        Part("touch", static (p, r, d) => p.ReceiveTouch(r, d));
        Part("hair", static (_, r, d) => r.HairOff = Int(d, "nh", 0) == 1);
        Part("letting go", static (p, r, d) => p.ReceiveLetGo(r, d));
        Part("animation", static (p, r, d) => p.ReceiveAnim(r, d, p.autoReplaying || p.directReplaying));   // (their no to yours is in it)
        Part("pair emote", static (p, r, d) => {
            r.Duo = ReceiveDuo(d, r.Duo, p.autoReplaying || p.directReplaying);
            if(LoggingOn) p.TraceDuoReceived(r, d);
        });
        Part("hands", static (p, r, d) => p.ReceiveHolds(r, d));
        Part("leashes", static (_, r, d) => ReceiveLeashes(r, d));
        Part("ways of holding hands", static (_, r, d) => {
            r.HoldPoseStep = Math.Clamp(Int(d, "hps", 0), 0, 1000);
            try { ReceiveHoldPoses(r, d); } catch(Exception) { r.HoldPoses = null; throw; }
        });
        Part("way of holding hands", static (_, r, d) => r.HoldPoseAt = d.TryGetProperty("hpa", out var hpa) && hpa.ValueKind == JsonValueKind.Number && hpa.NumDouble(out var hpaAt) && double.IsFinite(hpaAt) ? r.PickedAt("hpa", hpaAt) : 0);
        Part("phone", static (p, r, d) => p.ReceivePhone(r, d));
        Part("sign", static (p, r, d) => p.ReceiveSign(r, d));
        Part("elbows", static (_, r, d) => ReceiveFreeElbow(r, d));
        Part("face", static (p, r, d) => p.ReceiveFace(r, d));
        Part("crouch", static (_, r, d) => Crouching.ReceiveCrouch(r, d));
        Part("dangle", static (_, r, d) => ReceiveDangle(r, d));
        Part("jiggle", static (_, r, d) => ReceiveJiggle(r, d));
        Part("react", static (_, r, d) => ReceiveReact(r, d));
        Part("plaps", static (_, r, d) => ReceivePlap(r, d));
        Part("knot", static (_, r, d) => ReceiveKnot(r, d));
        Part("tip", static (_, r, d) => ReceiveTip(r, d));
        Part("cage", static (_, r, d) => ReceiveCage(r, d));
        Part("moans", static (_, r, d) => ReceiveMoan(r, d));
        Part("faces", static (_, r, d) => ReceiveFaceMood(r, d));
        Part("idle face", static (_, r, d) => ReceiveIdleFace(r, d));
        Part("status", static (_, r, d) => r.Status = StatusLine.Known(Int(d, "stl", 0)));
        Part("DPS speed", static (_, r, d) => ReceiveDpsSpeed(r, d));
        Part("rates", static (_, r, d) => ReceiveRates(r, d));
        Part("climax", static (p, r, d) => p.ReceiveClimaxSync(r, d));
        Part("cum style", static (_, r, d) => ReceiveCumStyle(r, d));
        Part("penis mode", static (_, r, d) => ReceivePenisMode(r, d));
        Part("soft", static (_, r, d) => ReceivePenisSoft(r, d));
        Part("lips", static (_, r, d) => ReceiveLips(r, d));
        Part("cleaning", static (p, r, d) => p.ReceiveCleanSync(r, d));
        Part("cum kept", static (p, r, d) => p.ReceiveKeptSync(r, d));
        Part("undressing", static (p, r, d) => p.ReceiveUndress(r, d));
        Part("hug", static (p, r, d) => p.ReceiveHug(r, d));
        Part("DPS", static (p, r, d) => p.ReceiveDps(r, d));
        Part("remote toy", static (p, r, d) => p.ReceiveRemoteToy(r, d));
        Part("toybox", static (_, r, d) => ReceiveToybox(r, d));
        Part("props", static (_, r, d) => ReceiveRpProps(r, d));
        Part("tipsiness", static (_, r, d) => ReceiveTipsy(r, d));
        Part("passing out", static (_, r, d) => ReceivePassOut(r, d));
        Part("standing", static (_, r, d) => r.Stood = ReadStood(d));
        Part("leans", static (_, r, d) => ReceiveLeans(r, d));
        Part("stance", static (_, r, d) => { if(ReadStance(d) is var stood && stood != r.Stance) r.Stance = stood; });
        Part("legs", static (_, r, d) => { if(ReadLegs(d) is var legs && !(legs != null && r.Legs != null && legs[0] == r.Legs[0] && legs[1] == r.Legs[1])) r.Legs = legs; });
        Part("carrying", static (p, r, d) => p.ReceiveCarry(r, d));
        Part("kiss", static (p, r, d) => p.ReceiveKiss(r, d));
        Part("reach", static (_, r, d) => {
            r.GrabCrouch = Int(d, "gc", 0) == 1;
            r.Lean = ReadLean(d);
            r.GrabTwist = Int(d, "gtw", Int(d, "gt", 1)) != 0;   // (an older version's "gt": a number - Grab Tits' is an array)
            r.KissCrouch = Int(d, "kc", 1) != 0;
        });
        Part("held hands' place", static (_, r, d) => ReceiveHoldNudge(r, d));
        Part("chain swap", static (p, r, d) => p.ReceiveHoldChain(r, d));
        Part("fight", static (p, r, d) => p.ReceiveFight(r, d));
        Part("yank", static (p, r, d) => p.ReceiveYank(r, d));
        Part("leash on you", static (p, r, _) => p.LeashedLetsGo(r));
        Part("lead", static (p, r, d) => p.ReceiveLead(r, d));
        Part("walk", static (_, r, d) => ReceiveWalk(r, d));
    }

    private void ReceiveHolds(RemotePlayer remote, JsonElement d) {
        var wanted = new WantedHold?[2];
        foreach(var h in d.GetProperty("h").EnumerateArray()) {
            if(h.ValueKind != JsonValueKind.Object) continue;
            var side = Int(h, "s", -1);
            var zone = Int(h, "z", -1);
            if(side is < 0 or > 1 || zone < 0 || zone >= ZoneDef.All.Length) continue;
            var grip = Num(h, "g", float.NaN);
            var w = new WantedHold { Side = side, Zone = zone, To = Str(h, "to"), Grip = float.IsFinite(grip) ? Math.Clamp(grip, 0f, GripMax) : float.NaN, Wheel = Num(h, "w", 0) };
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
            w.Wheel = Math.Clamp(w.Wheel, HandCloser, HandFurther);
            w.Elbow = Num(h, "e", 0) is var elbow && float.IsFinite(elbow) ? Math.Clamp(elbow, -180f, 180f) : 0;
            w.SlapId = Int(h, "sl", 0);
            w.SlapGroup = Int(h, "sg", 0) == 1;
            w.TailDrag = Int(h, "td", 0) == 1 && ZoneDef.All[zone].Kind == ZoneKind.Tail;
            // (every number from a pair: finite and in range, or not taken - nothing they send can put a bone anywhere wild)
            if(h.TryGetProperty("c", out var c) && Vec(c, 0, 3) is { } clicked && clicked.Length() < 5) w.Clicked = clicked;
            w.Arm = ToldArm.Read(h);
            w.Meet = ReadMeet(h);
            w.Grasp = ToldGrasp.Read(h);
            if(Str(h, "hb") is { Length: > 0 and <= 64 } hairLock) w.HairLock = hairLock;
            if(h.TryGetProperty("hd", out var hd) && Vec(hd, 0, 3) is { } heldSpot && heldSpot.Length() < 5) w.HeldSpot = heldSpot;
            w.HasIt = Int(h, "hk", 0) == 1;
            if(h.TryGetProperty("p", out var p) && p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 7 &&
               Vec(p, 0, 7) is { } pullOffset && Vec(p, 3, 7) is { } pullTurn && Finite(p[6]) is { } bulge) {
                w.PullOffset = Vector3.Clamp(pullOffset, new Vector3(-0.5f), new Vector3(0.5f));
                w.PullTurn = Vector3.Clamp(pullTurn, new Vector3(-MathF.PI), new Vector3(MathF.PI));
                w.PullBulge = Math.Clamp(bulge, -1f, 1f);
            }
            if(w.To.Length > 0 && !HandsGrab(ZoneDef.All[zone])) continue;
            wanted[side] = w;
        }
        // (their hand holding yours changing over while you follow late: shown when you've got there too - FollowNatural.cs)
        var swapLate = HandSwapLate(remote, wanted);
        if(swapLate > 0 && remote.WantedLate == null) { remote.WantedLate = wanted; remote.WantedLateDue = Environment.TickCount64 / 1000.0 + swapLate; }
        else if(remote.WantedLate != null && Array.Exists(wanted, w => w != null && w.To == MyIdent() && ZoneDef.All[w.Zone].Kind == ZoneKind.Hand)) remote.WantedLate = wanted;   // (still waiting: the newest, when its moment comes)
        else { remote.Wanted = wanted; remote.WantedLate = null; }   // (...let go of meanwhile: at once)
    }

    internal static void ReceiveLeashes(RemotePlayer remote, JsonElement d) {
        remote.LeashOut = Int(d, "lo", 0) == 1;
        var leashes = new List<WantedLeash>();
        remote.CarrySkin = KnownSkin(Str(d, "lks"));
        static Vector3? Spot(JsonElement l, string name) {
            if(!l.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 3 ||
               !a[0].NumSingle(out var x) || !a[1].NumSingle(out var y) || !a[2].NumSingle(out var z)) return null;
            if(!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || MathF.Abs(x) >= 3 || MathF.Abs(y) >= 3 || MathF.Abs(z) >= 3) return null;
            return new Vector3(x, y, z);
        }
        if(d.TryGetProperty("ll", out var ll) && ll.ValueKind == JsonValueKind.Array)
            foreach(var l in ll.EnumerateArray()) {
                if(l.ValueKind != JsonValueKind.Object || leashes.Count >= LeashesPerHand * 2) continue;
                var to = Str(l, "to");
                if(to.Length == 0) continue;
                leashes.Add(new WantedLeash {
                    To = to, Side = Math.Clamp(Int(l, "s", 1), 0, 1), Slot = Math.Clamp(Int(l, "n", 0), 0, LeashesPerHand - 1), Skin = KnownSkin(Str(l, "k")),
                    CuffFront = Int(l, "cf", 0) == 1, Balloon = Int(l, "bl", 0) == 1, Crotch = Int(l, "cr", 0) == 1, Ok = Int(l, "ok", 0) == 1, Nipple = Spot(l, "np"), Minion = Spot(l, "ms"),
                    NippleOut = l.TryGetProperty("no", out var no) && no.NumSingle(out var noValue) && float.IsFinite(noValue) ? Math.Clamp(noValue, -0.03f, 0.06f) : 0f,
                    Spot = Spot(l, "sp"),
                    SpotOut = l.TryGetProperty("so", out var so) && so.NumSingle(out var soValue) && float.IsFinite(soValue) ? Math.Clamp(soValue, -0.3f, 0.3f) : 0f,
                    Length = l.TryGetProperty("len", out var len) && len.NumSingle(out var lenValue) && float.IsFinite(lenValue) ? Math.Clamp(lenValue, 0.1f, 1f) : 1f,
                });
            }
        remote.WantedLeashes = leashes;
        remote.Tune = null;
        if(d.TryGetProperty("lt", out var lt) && lt.ValueKind == JsonValueKind.Array && lt.GetArrayLength() >= 7) {
            float V(int i, float lo, float hi, float fallback) => lt[i].NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;
            remote.Tune = new LeashTune(V(0, -0.03f, 0.08f, DefaultTune.NippleOut), V(1, -0.2f, 0.3f, DefaultTune.CrotchOut), V(2, -0.2f, 0.3f, DefaultTune.CrotchDown),
                V(3, 0f, 1f, DefaultTune.RingAlong), V(4, 0.3f, 3f, DefaultTune.RingSize), V(5, -0.05f, 0.1f, DefaultTune.MinionOut), V(6, 0.5f, 3f, DefaultTune.Size));
        }
        remote.LeashMode = Int(d, "lm", 0);
        remote.LeashClearance = d.TryGetProperty("lkb", out var lkb) && lkb.NumSingle(out var lkbValue) && float.IsFinite(lkbValue) ? Math.Clamp(lkbValue, 0f, 0.5f) : float.NaN;
        remote.LeashChainScale = d.TryGetProperty("lsc", out var lsc) && lsc.NumSingle(out var lscValue) && float.IsFinite(lscValue) ? Math.Clamp(lscValue, 0.5f, 2f) : 1f;
        remote.LeashFrontMode = remote.LeashMode == 1;
    }

    private void ReceiveYank(RemotePlayer remote, JsonElement d) {
        var theirYanks = Int(d, "yk", 0);
        var yankTo = Str(d, "ykt");
        var yankMine = Objects.LocalPlayer is { } yankSelf ? IdentOf(yankSelf.Address) : string.Empty;
        if(remote.YankCount >= 0 && theirYanks > remote.YankCount && remote.Owner != 0 && byIdent.TryGetValue(yankTo, out var yankedHere) &&
           remote.WantedLeashes.Any(w => w.To == yankTo && (yankTo == yankMine ? IAcceptLeash(remote.Uid, w) : LeashTakenBy(yankedHere, w, remote.Uid))) &&
           (DateTime.UtcNow - remote.YankedAt).TotalSeconds >= 0.35) {   // (as often as your own clicks can - not a stream of them)
            remote.YankedAt = DateTime.UtcNow;
            TriggerYank(remote.Owner, yankedHere);
        }
        remote.YankCount = theirYanks;
    }

    /// <summary>They put you on their leash: your hand on theirs lets go - and your hold hands key with them goes off.</summary>
    private void LeashedLetsGo(RemotePlayer remote) {
        if(remote.Owner != 0 && Objects.LocalPlayer is { } leashSelf && IdentOf(leashSelf.Address) is { Length: > 0 } mine)
            foreach(var w in remote.WantedLeashes)
                if(w.To == mine && IAcceptLeash(remote.Uid, w)) {
                    var real = PairOfCopy(remote.Owner) is var lr and not 0 ? lr : remote.Owner;
                    if(IHoldHandOf(real)) { ReleaseHandsOn(remote.Owner); Log.Event("leash", $"{APair(remote.Uid)} put you on their leash - your hand lets go"); }
                    if(holdHandsWith == real) { holdHandsMode.On = false; holdHandsWith = 0; }
                }
    }

    /// <summary>They pressed "let go of everything": your hands on them let go.</summary>
    private void ReceiveLetGo(RemotePlayer remote, JsonElement d) {
        var letGo = Int(d, "lg", -1);
        if(letGo >= 0) {
            if(remote.LetGoCount >= 0 && letGo > remote.LetGoCount && remote.Owner != 0) {
                ReleaseHandsOn(remote.Owner);
                // (your hold hands key on toggle, holding hands with them: off too)
                var real = PairOfCopy(remote.Owner) is var r and not 0 ? r : remote.Owner;
                if(holdHandsWith == real) { holdHandsMode.On = false; holdHandsWith = 0; }
                // (on your leash: they slipped off it)
                foreach(var line in leashLines.ToList())
                    if(RemoteFor(line.Actor) == remote) {
                        Say($"[Slappy & Grabby] {NameOf(line.Actor)} let go of everything - off your leash.");
                        TakeLeashOff(line, quiet: true);
                    }
                Log.Event("let go", $"{APair(remote.Uid)} let go of everything - your hands on them let go");
            }
            remote.LetGoCount = letGo;
        }
    }

    internal static void ReceiveWalk(RemotePlayer remote, JsonElement d) {
        // (where they really are - sent while they follow: the one leading them holds their character on screen, so the
        // game's own idea of it isn't it)
        if(d.TryGetProperty("me", out var me) && Vec(me, 0, 3) is { } at && at.Length() < 100000) { remote.SaysAt = at; remote.SaysAtTime = DateTime.UtcNow; }
        else remote.SaysAt = null;
        // (their presses: a new one - they take the lead; the first heard is only remembered)
        remote.Follows = Str(d, "fwt");
        var claims = Int(d, "lc", -1);
        if(claims >= 0) {
            if(remote.ClaimCount >= 0 && claims > remote.ClaimCount) remote.ClaimAt = DateTime.UtcNow;
            remote.ClaimCount = claims;
        }
    }

    internal static int Int(JsonElement e, string name, int fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.NumInt32(out var i) ? i : fallback;

    internal static float Num(JsonElement e, string name, float fallback) =>
        e.TryGetProperty(name, out var v) && Finite(v) is { } f ? f : fallback;

    /// <summary>A number from a pair, if it's one and finite (not NaN / infinite / out of float's range).</summary>
    internal static float? Finite(JsonElement v) =>
        v.ValueKind == JsonValueKind.Number && v.NumSingle(out var f) && float.IsFinite(f) ? f : null;

    /// <summary>Three numbers from a pair's array (from index <paramref name="at"/>, the array <paramref name="length"/>
    /// long) - all finite, or none.</summary>
    internal static Vector3? Vec(JsonElement a, int at, int length) {
        if(a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != length || at + 3 > length) return null;
        return Finite(a[at]) is { } x && Finite(a[at + 1]) is { } y && Finite(a[at + 2]) is { } z ? new Vector3(x, y, z) : null;
    }

    /// <summary>A pair left, unpaired or went elsewhere: their hands let go.</summary>
    private void DropRemote(string uid) {
        if(!remotes.Remove(uid, out var remote)) return;
        KeepOnce(uid, remote);
        remote.PenisSoftTransfer = false;   // (their copy in GPose still goes by this one)
        handsOnce.Remove(uid);
        keptSyncSeen.Remove(uid);   // (gone and back between two sends - a reconnect, a new body: new to you all the same - CumKeepSync.cs)
        handsJoinedAt.Remove(uid);
        leashOnce.Remove(uid);
        leashOnAt.Remove(uid);
        balloonOnce.Remove(uid);
        balloonOnAt.Remove(uid);
        carryOnce.Remove(uid);
        tailDragOnce.Remove(uid);
        kissOnce.Remove(uid);
        dpsOnce.Remove(uid);
        undressOnce.Remove(uid);
        leadFrom.Remove(uid);
        if(handsAsking == uid) handsAsking = string.Empty;
        if(leashAsking == uid) leashAsking = string.Empty;
        if(carryAsking == uid) carryAsking = string.Empty;
        if(kissAsking == uid) kissAsking = string.Empty;
        if(dpsAsking == uid) dpsAsking = string.Empty;
        if(undressAsking?.Uid == uid) undressAsking = null;
        if(fightAsking == uid) fightAsking = string.Empty;
        foreach(var hold in remote.Hands) ReleaseRemoteHold(hold);
    }

    /// <summary>Between two others: as far as you're told, one of them has said yes to the other's DPS.</summary>
    private bool StrokeAgreed(RemotePlayer remote, nint on) => RemoteFor(on) is not { } them || IdentOf(remote.Owner) is not { Length: > 0 } by || IdentOf(on) is not { Length: > 0 } whose ||
        them.Dps.Accepts.Contains(by) || remote.Dps.Accepts.Contains(whose);

    private void DropAllRemotes() {
        foreach(var uid in new List<string>(remotes.Keys)) DropRemote(uid);
    }

    private void ReleaseRemoteHold(HandHold? hold) {
        if(hold == null || hold.Releasing) return;
        hold.Releasing = true;
        if(!hold.Away && HandOn(hold.Actor, hold.Zone) == null) LetPartGo(hold);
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
        KeptSyncHere();   // (whose bodies are a pair's here: for the cum on them as they sent it - CumKeepSync.cs)
        pairHasPart.Clear();
        if(remotes.Count == 0) return;
        foreach(var (uid, remote) in remotes) {
            if(SenderAccess(uid) == PairAccess.None) {
                DropRemote(uid);
                continue;
            }
            TryGetAuthorizedOwner(uid, out var owner);
            if(owner != 0 && remote.BoundActor != 0 && remote.BoundActor != owner) {
                DropRemote(uid);
                continue;
            }
            if(owner != 0) remote.BoundActor = owner;
            remote.Owner = owner;
            // (walking with you as a copy on your screen: their hands drawn on the copy)
            if(remote.Owner != 0 && PairCopyOf(remote.Owner) is var copy and not 0) remote.Owner = copy;
            KeptSyncHandOver(remote, owner);   // (the cum on them as they sent it: for their own body here - CumKeepSync.cs)
            // their leashes: on whom, here
            var lines = remote.WantedLeashes.Count == 0 && remote.LeashLines.Count == 0 ? remote.LeashLines : new List<LeashLine>();
            var self = Objects.LocalPlayer?.Address ?? 0;
            if(remote.Owner != 0 && config.Enabled)
                foreach(var w in remote.WantedLeashes) {
                    // (their own minion: the real one's; you: only once you said yes; anyone else: once they did)
                    nint on;
                    if(w.To == "mself") on = w.Minion != null && owner != 0 ? CompanionOf(owner) : 0;
                    else if(w.To == "self") on = remote.Owner;
                    else on = byIdent.TryGetValue(w.To, out var found) ? found : 0;
                    if(on == 0 || on == remote.Owner) continue;
                    if(!w.Balloon && (DrawnLalafell(on) || (w.To != "mself" && owner != 0 && DrawnLalafell(owner)))) continue;   // (left out - whatever their side sends; a balloon: Lalafell too)
                    if(w.To != "mself" && (on == self ? !IAcceptLeash(remote.Uid, w) : !LeashTakenBy(on, w, remote.Uid))) continue;
                    lines.Add(new LeashLine { Actor = on, Side = w.Side, Slot = w.Slot, Skin = w.Skin, CuffFront = w.CuffFront, Balloon = w.Balloon, NippleRest = w.Nipple, NippleOut = w.NippleOut, Length = w.Length, SpotRest = w.To == "mself" ? null : w.Spot, SpotOut = w.SpotOut,
                        Crotch = w.Crotch, MinionRest = w.To == "mself" ? w.Minion : null });
                }
            remote.LeashLines = lines;
            for(var side = 0; side < 2; side++) {
                var hold = remote.Hands[side];
                var w = remote.Owner != 0 && config.Enabled ? remote.Wanted[side] : null;
                // (a new slap by hand: it goes, even with the last one's hand still on its way back)
                var newSlap = w is { SlapId: not 0 } && hold?.SlapId != w.SlapId;
                // (let go, and only kept till their body's back up: the next one goes on from there)
                if(w != null && hold is { Releasing: true, Told: not null, Weight: <= 0 }) hold = remote.Hands[side] = null;
                // (the one before is just about to land here - theirs has: that first. Far from it yet: it lands now)
                if(newSlap && hold is { Slap: true, SlapHit: false } landing) {
                    if((landing.Swing?.Kind.Takes ?? SlapNormal.Takes) - landing.SlapT < .16f) continue;
                    SlapLandsNow(landing);
                }
                if(hold is { Releasing: true } && !newSlap) {
                    if(remote.Owner == 0) remote.Hands[side] = null;   // (their arm isn't here to blend back)
                    continue;
                }
                nint target = 0;
                if(w != null) target = w.To == "self" ? remote.Owner : byIdent.TryGetValue(w.To, out var found) ? found : 0;
                // (a Lalafell - holding or held: not the breasts, butt, thighs, penis or balls - whatever their side sends)
                if(target != 0 && w != null && LalaOff(ZoneDef.All[w.Zone].Kind) && (DrawnLalafell(target) || PassedOut(target) || (owner != 0 && DrawnLalafell(owner)))) target = 0;
                // (stroking or fingering you: a DPS like any other - only one you've said yes to)
                if(target != 0 && w is { Stroking: true } && target != remote.Owner && (target == self ? !DpsOkFrom(remote) : !StrokeAgreed(remote, target))) target = 0;
                // (a hand on a hand that's just been said no to)
                if(target != 0 && w != null && ZoneDef.All[w.Zone].Kind == ZoneKind.Hand &&
                    (target == self ? handsDenied.TryGetValue(uid, out var noTill) && noTill > DateTime.UtcNow : RemoteFor(target) is { } refusing && refusing.HandDenies.Contains(uid))) target = 0;
                // (their Touch tick off: their grabs / slaps don't land on you - hand holding has its own asking)
                if(target != 0 && target == self && w != null && ZoneDef.All[w.Zone].Kind != ZoneKind.Hand && !PairTouchAllowed(remote.Uid)) target = 0;
                // (someone else's Touch off for this one: not shown here either)
                if(target != 0 && target != self && w != null && ZoneDef.All[w.Zone].Kind != ZoneKind.Hand && RemoteFor(target) is { } touched &&
                    IdentOf(remote.Owner) is { Length: > 0 } toucher && touched.Refuses(toucher)) target = 0;
                // (hair set not to be grabbed - yours, or theirs as they said: not shown)
                if(target != 0 && w != null && ZoneDef.All[w.Zone].Kind == ZoneKind.Hair && HairRefused(target)) target = 0;
                if(w == null || target == 0) {
                    ReleaseRemoteHold(hold);
                    continue;
                }
                if(hold == null || hold.Actor != target || hold.Zone != w.Zone || hold.Finger != w.Finger || (hold.FingerWhich == 1) != w.FingerAnal || newSlap) {
                    // a new hold (or moved to another part, or from stroking to fingering): like yours start
                    ReleaseRemoteHold(hold);
                    // (a lock of hair: the one they took - not here by that name: the one nearest where they hold it)
                    if(ZoneDef.All[w.Zone].Kind == ZoneKind.Hair && !PickHair(target, w.HairLock) && w.HeldSpot is { } onHead && LooseSpotHere(target, w.Zone, onHead, out var hairAt))
                        PickHair(target, HairNearest(target, hairAt));
                    Target t;
                    if(ZoneDef.All[w.Zone].Kind is ZoneKind.Skin or ZoneKind.Hand || w.Finger) {
                        // resting on the skin: lands on their spot (below) - till then, at the character
                        // (fingering her: her pussy's spot, found just below - she has no shaft's circle)
                        if(!Root(target, out var rootAt, out var rootTurn, out var rootScale)) { remote.Hands[side] = null; continue; }
                        t = new Target(target, w.Zone, rootAt + Vector3.UnitY, default, 0, Vector3.UnitZ, Vector3.UnitZ, 1f, rootTurn, rootScale, Vector3.Zero, Vector3.UnitY);
                    } else if(!TargetFor(target, w.Zone, out t)) { remote.Hands[side] = null; continue; }
                    hold = new HandHold {
                        Side = side, Actor = target, Zone = w.Zone, SurfaceWorld = t.Centre, HasTarget = true,
                        OutwardWorld = Vector3.Normalize(Vector3.Transform(t.Outward, t.RootRotation)),
                        UpWorld = Vector3.Normalize(Vector3.Transform(t.BodyUp, t.RootRotation)),
                        Weight = remote.Hands[side] is { } before && before.Actor == target ? before.Weight : 0, Size = t.Size, Told = w.Arm,
                    };
                    if(w.SlapId != 0) {
                        // their slap: the swing played here too - the jolt and the sound when the hand lands
                        hold.Slap = true;
                        hold.SlapId = w.SlapId;
                        hold.SlapGroup = w.SlapGroup;
                        hold.Slapper = remote.Owner;
                        hold.Weight = 0;
                        SlapAfter(hold, remote.Hands[side]);
                        var slapping = hold;
                        var by = remote;
                        hold.SlapImpact = () => RemoteSlapHit(by, slapping);
                    }
                    if(w.Finger) {
                        hold.Finger = true;
                        hold.FingerWhich = w.FingerAnal ? 1 : 0;
                        hold.FingerHole = DpsHoleFor(target, hold.FingerWhich);
                        RefreshHold(hold);
                    }
                    remote.Hands[side] = hold;
                    StartGrip(hold, t.Centre);
                    if(config.SnapToSkin) RequestSkin(remote.Owner);   // their hands' own skin
                    if(w.Arm != null) RequestSkin(target);
                    if(!float.IsNaN(w.Grip)) hold.GripT = Math.Clamp(w.Grip, GripMin, GripMax);
                } else if(!float.IsNaN(w.Speed)) {
                    // (a stroke: run here - its spot not glided after; where in the stroke theirs is: made up to gently)
                    hold.StrokeSpeed = w.Speed;
                    hold.StrokeAmount = w.Amount;
                    if(!hold.StrokeRunHere) { hold.StrokePhase = w.Phase; hold.StrokePhaseFix = 0; hold.StrokeRunHere = true; }
                    else {
                        var off = w.Phase - hold.StrokePhase;
                        off -= Math.Round(off / (Math.PI * 2)) * Math.PI * 2;
                        hold.StrokePhaseFix = off;
                    }
                    hold.GripGoal = float.NaN;
                } else if(!float.IsNaN(w.Grip) && MathF.Abs(w.Grip - hold.GripT) > 0.001f) {
                    hold.GripGoal = Math.Clamp(w.Grip, GripMin, GripMax);   // glides there (see RefreshHands)
                }
                if(!ToldArm.Same(hold.Told, w.Arm)) {
                    if(w.Arm == null && config.SnapToSkin) RequestSurface(target);
                    hold.Told = w.Arm;
                }
                if(hold is { Told: not null, NewArm: false } && config.SnapToSkin) RequestSurface(target);   // (shown the plain way after all)
                if(!ToldGrasp.Same(hold.GraspTold, w.Grasp)) hold.GraspTold = w.Grasp;
                hold.Meet = w.Meet;
                hold.TailDrag = w.TailDrag;
                hold.Wheel = w.Wheel;
                if(float.IsNaN(hold.ElbowGoal)) hold.ElbowTwist = w.Elbow;   // (a new hold: there at once; after, on its way - told 10 times a second)
                hold.ElbowGoal = w.Elbow;
                hold.GripFrom = w.GripFrom;
                hold.StrokeNudge = w.Nudge;
                hold.FingerHigh = w.FingerHigh;
                hold.PatTurn = w.PatTurn;
                hold.PatMode = w.PatMode;
                hold.StrokeThick = w.Thick;
                hold.ThumbToBase = w.ThumbToBase;
                if(w.Stroking) hold.Stroking = true;   // (stroking on their screen: stroking here too - not left to whether this DPS is known here)
                hold.GripTilt = w.Tilt;
                // (a lock of hair: their hand gone over to another lock - that one's pulled now, unless another hand has this one)
                if(ZoneDef.All[w.Zone].Kind == ZoneKind.Hair && w.HairLock.Length > 0 && PickHair(target, w.HairLock, hold)) hold.HairLock = w.HairLock;
                // the clicked spot: the nearest skin point of that part here (their skin and ours are the same models)
                if(w.Clicked != hold.ClickedRest) { hold.ClickedRest = w.Clicked; hold.ClickedCloud = null; hold.ClickedVertex = -1; hold.ClickedHit = default; }
                // (slid onto a breast or the butt, and one of them is a Lalafell now, or you: looked up again, on plain skin)
                if(SlidOnto(hold) != ZoneKind.Skin && (LalaGuard(target) || owner != 0 && DrawnLalafell(owner))) {
                    hold.ClickedCloud = null;
                    hold.ClickedVertex = -1;
                    hold.ClickedHit = default;
                }
                if(hold.ClickedRest is { } rest && hold.ClickedCloud == null && Skin(target) is { } cloud) {
                    var kind = ZoneDef.All[hold.Zone].Kind;
                    var sideOfPart = SideOf(hold.Zone);
                    var best = -1;
                    var bestDistance = float.MaxValue;
                    var lalaSkin = DrawnLalafell(target) || (owner != 0 && DrawnLalafell(owner));
                    // (a rebuilt arm's hand may have slid onto a breast or the butt - where such an arm is shown at all: GoesTold)
                    var glides = hold.Told != null && !lalaSkin && !LalaGuard(target);
                    foreach(var v in cloud.Vertices) {
                        if(kind == ZoneKind.Skin ? !(ZoneDef.Touchable(v.Kind) || glides && ZoneDef.GlidesOver(v.Kind)) : v.Kind != kind) continue;
                        if(lalaSkin && (LalaOff(v.Kind) || v.Area == TouchArea.Hips)) continue;
                        if(sideOfPart >= 0 && !v.PartBone.EndsWith(sideOfPart == 0 ? "_l" : "_r", StringComparison.Ordinal)) continue;
                        var dist = Vector3.DistanceSquared(v.Rest, rest);
                        if(dist < bestDistance) { bestDistance = dist; best = v.Index; }
                    }
                    if(best >= 0) {
                        hold.ClickedVertex = best;
                        hold.ClickedCloud = cloud;
                        hold.ClickedHit = default;   // (a rest position, not a hit here: the point's own surface vertex)
                        // land there, gliding over from where it was (the anchor kept: dropping it lost the old spot to
                        // glide from - every update jumped the hand straight over)
                        hold.AnchorWheel = float.NaN;
                    }
                }
                // the part pulled as they pull it (unless your own hand has it too: yours wins)
                // (a stroking hand: not their pull - the shaft moves as animated here, tugged by the stroke as this game sees it
                // (HandDps.cs); their pull held it still, pinned where it was taken, and fought the stroke)
                var pulls = !hold.Slap && !w.Stroking && HandOn(target, w.Zone) == null;   // (a slap: no pull - the jolt when it lands)
                // (the tail / a lock of hair: its held spot goes where they have it - see UpdateReach. Not if theirs is another lock
                // here than the one pulled: that spot isn't on this one. Nor if another pair's hand that has it took it first this
                // frame: it bends to one hand only)
                var partKey = (target, ZoneDef.All[w.Zone].Name);
                var heldAt = Vector3.Zero;
                var spotHere = pulls && (ZoneDef.All[w.Zone].Kind is ZoneKind.Tail or ZoneKind.Hair) && !pairHasPart.Contains(partKey) &&
                    w.HeldSpot is { } held && LooseSpotHere(target, w.Zone, held, out heldAt) &&
                    !(w.HairLock.Length > 0 && HairChains(target).Exists(c => c.Key == w.HairLock) && !(hairPicked.TryGetValue(target, out var pulled) && pulled == w.HairLock));
                // (...and their hand has it on their screen: it's let go of there, not here - Hands.cs. Not while you drag it about
                // with the mouse: it isn't at their spot then)
                // (and only from where an arm and a tail between you can be: further off than that it's judged here, as any)
                hold.PairHolds = spotHere && w.HasIt && PairNearEnough(remote.Owner, target) && !(press is { Grabbing: true } yours && yours.Target.Actor == target && yours.Target.Zone == w.Zone);
                if(hold.PairHolds) pairHasPart.Add(partKey);
                if(!hold.Away && pulls) {
                    var spring = SpringFor(BodyFor(target), w.Zone);
                    spring.Held = true;
                    spring.OffsetTarget = w.PullOffset;
                    spring.TurnTarget = w.PullTurn;
                    spring.BulgeTarget = w.PullBulge;
                    if(spotHere) looseDrag[partKey] = (hold.GripT, heldAt, true);
                }
            }
        }
    }
}
