using System.Collections.Generic;
using System;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

/// <summary>Persisted plugin configuration holding feature toggles, keybinds, consent defaults, sync, RP props, and DPS settings.</summary>
[Serializable]
public sealed class Settings : IPluginConfiguration {
    /// <summary>These, with another set of spots: to look at only (the rest is the same, not a copy).</summary>
    internal Settings WithSpots(DpsHole[] spots) { var s = (Settings)MemberwiseClone(); s.DpsHoles = spots; return s; }

    /// <summary>What's in the file and this version doesn't know - a newer one's, after going back to this: written back as it is (SettingsStore.cs).</summary>
    [Newtonsoft.Json.JsonExtensionData] internal Dictionary<string, Newtonsoft.Json.Linq.JToken>? Unknown = null;

    public int Version { get; set; } = 51;
    public List<string>? Migrated;               // (what was done once to these by a newer version, by name: Migrations.cs)
    public bool Enabled = true;
    public bool InGpose = true, InDuty = false;   // also works in GPose / in duties (never in combat)
    public int Key = (int)VirtualKey.MENU;      // hold this to grab / slap (Alt to start)
    public int GroupKey = (int)VirtualKey.CONTROL; // hold this instead to grab / slap both cheeks or both breasts at once
    public int HandLockKey = (int)VirtualKey.L;                     // press: your hands stay where they hold (again: let go). 0 = not set
    public bool ChatMuted;                      // the plugin's own chat lines off (General tab: Turn off Slappy chat messages)
    public bool DebugLog;                       // logging on (/slappy debug, or the dev window) - off by default: nothing logged but errors
    public bool PerfLog;                        // (dev) the time each step takes, logged every few seconds
    public bool LegacyWasOn;                    // (legacy movement switched to standard while following - to put back)
    public List<ulong> LegacyWasOnOf = new();   // (...whose: each character's content id. Empty with it on: an older version's, it didn't say)
    public Dictionary<ulong, uint> CameraFollowWas = new();   // ("Standard Type Camera Auto-adjustment" on Never while we move you - yours, to put back, by character)
    public bool LeadStrangersTest;             // (test, dev only) another player who isn't synced: led / leashed on your screen too, held and placed like a real pair
    public bool RealPairs = true;               // a pair walking with you: their real character held and placed by us (else a copy)
    public bool HoldHandsToggle;                // the hold hands key: pressed once on / once off (else held)
    public int UndressKey;                      // press, a hand on someone (or yourself): what's worn where the hand placed last is comes off (Glamourer) - a pair is asked first
    public Dictionary<int, UndressPiece> UndressAs = new();   // per piece (Glamourer's slot): what it becomes taken off - none: nothing (OptionsWindow.cs)
    public Dictionary<int, int> UndressWith = new();          // an accessory's slot -> the piece it comes off with
    public bool UnderwearOn;                                    // the underwear layer: a piece comes off to it first, then (worn) to the naked layer
    public Dictionary<int, UndressPiece> UnderwearAs = new();  // (the underwear layer's own: as UndressAs)
    public Dictionary<int, int> UnderwearWith = new();         // (the underwear layer's own: as UndressWith)
    public bool PartialUndress;                                 // undressing you: just the piece under the hand, when one of your mods has an option hiding it (PartialUndress.cs)
    public int LetGoKey;                        // press: every hand lets go, no walking together (pairs holding yours let go too)
    public int HoldHandsKey;                    // hold: hold hands with your target / the nearest whitelisted pair (they come over); let go: hands part
    public int UpDownMirrorKey = (int)VirtualKey.OEM_PERIOD;                 // press: group grabs mirror up / down too (one up, the other down); again: back. 0 = not set
    public bool ReachTo8;                       // (once: everyone's reach taken up to the new 8 m - it was 4.5)
    // what someone you haven't set anything for starts with (the cog's Consent tab): asked each time unless ticked - grabs and slaps shown unless unticked
    public bool DefHandsOk, DefLeashOk, DefCarryOk, DefKissOk, DefUndressOk, DefDpsOk;
    public bool DefTouchOk = true;
    public bool? DefThrowOk, DefFluidsOk;     // (thrown items, 18+ fluids - null: as Touch, which was all three once. Put in as it loads: ConsentRules.cs)
    internal bool DefThrows { get => DefThrowOk ?? DefTouchOk; set => DefThrowOk = value; }
    internal bool DefFluids { get => DefFluidsOk ?? DefTouchOk; set => DefFluidsOk = value; }
    public enum EmotePolicy { Allow, Ask, Deny }
    public EmotePolicy PairEmotes = EmotePolicy.Ask;
    public EmotePolicy AnimSync = EmotePolicy.Ask;   // (another plugin's animations, played on you together with a pair - AnimSync.cs)
    // (a default left unticked: its requests said no to at once - no prompt shown. Only while that default's unticked)
    public bool AutoDenyHands, AutoDenyLeash, AutoDenyCarry, AutoDenyKiss, AutoDenyUndress, AutoDenyDps;
    public enum ConsentDisplay { DalamudToast, CenteredWindow }
    public ConsentDisplay ConsentNotifications = ConsentDisplay.DalamudToast;
    public int ConsentSound = 5;              // (the game's chat sound <se.N> as a request comes in - 0: none)
    public float MaxDistance = 8f;            // camera to body, metres (times the character's size)
    public float Strength = 1f;                 // slap and grab size
    public float PullLimit = 1f;                // how far a grab may drag (times each part's limit)
    public float Bounce = 1f;                   // spring speed, 100% at most (lower = slower, heavier wobble)
    public bool Butt = true, Breasts = true, Belly = true, Thighs = true, Penis = true, Balls = true, Ears = true, Tail = true, Hair = true;
    public bool Self = true, Others = true;
    public bool RueBelly;                      // belly: the iv_fukubu_phys soft bones instead of j_sebo_a
    public bool ThighJiggleBones;              // thighs: the iv_daitai_phys soft bones instead of j_asi_a
    public bool ShowCircles;
    public bool ShowHandPreview = true;         // (a ghost of your hand where a grab or slap would land)
    public Dictionary<string, float[]>? RpEdits;   // (RP props: how you've moved the hand that holds each - by prop and hand)
    public Dictionary<string, string>? RpDyes;   // (RP props: a bag's four colours, by its kind)
    public Dictionary<string, int>? RpPoses;      // (RP props: how a cigarette, a joint are held)
    public float RpHead = 1, RpWears = 1;         // (a drink: how fast it goes to your head, how fast it wears off - 0: never)
    public bool RpBreaks = true; public float RpShards = 25;   // (RpBreaks: read by nothing any more, thrown glass always breaks; how long its pieces lie there, seconds. RpBreaking.cs)
    public bool RpTumble = true, RpKick = true;  // (props have weight: dropped, thrown, lifted; walked into, they go flying. RpTumble.cs)
    public bool RpPassOut = true;                // (too much, and you pass out: RpPassOut.cs)
    public float RpSleepFor = 45, RpScreenOut = 1;   // (the first: not asked any more, it's a minute. How dark it gets)
    public bool RpTipsyBody = true, RpTipsyWalk = true;   // (drunk, high: the body shows it, the walk too)
    public float RpScreenDrunk = 1, RpScreenHigh = 1;     // (...and your own screen: how much)
    public bool RpScreen = true;                  // (...once a switch for both: read over into them as it loads)
    public int RpTab;                             // (the RP Props window: which tab)
    public Dictionary<string, bool> RpSections = new();   // (...which of its sections are open, by their names)
    public bool RpCaffeineBody = true;            // (too much caffeine: the body jitters. RpJittery.cs)
    public float RpScreenCaffeine = 1; public int RpCaffeineLooks = 127;   // (...and your own screen: how much, and which of its looks)
    public bool RpScreenCalm;                     // (...without anything on it moving about)
    public bool RpEarsOn = true, RpEarsAll = true; public float RpEars = 1;   // (...and your own ears: at all, the game's sounds too; how much. RpEars.cs. All: "RpEarsGame" in 0.1.1931, off there as it came)
    public List<Plugin.RpKeptMix> RpMixes = new();        // (drinks of your own: mixed and kept)
    public int RpFed;                             // (a sip, a puff out of a pair's hand: 0 you're asked, 1 they may, 2 never. RpFeed.cs)
    public bool RpLetIn = true;                   // (what you smoke, the glass you hold: your pairs may light it, pour into it. RpSharing.cs)
    public float RpBurnsFor = 6, RpTossStays = 6;  // (smokes that burn down: how long, in minutes; how long a tossed one lies there. RpTossing.cs)
    public bool RpTossSpent, RpRealSmokes;         // (...tossed by itself once it's burnt down; the ones out of a pack too)
    public bool RpShare = true;                   // (what you put down: your pairs may take it up)
    public int RpPoolEye;                         // (pool: 1 along the cue, 2 from above, 3 on the plan; 0, never picked: from above. PoolTablesPlay.cs)
    public bool RpPoolHides = true;               // (whoever isn't in the game and walks into the table: not seen. PoolTablesHide.cs)
    public bool RpPoolWalks = true, RpPoolLeft;   // (...round the table to your shot by itself; left-handed)
    public System.Numerics.Vector2 RpPoolAt = new(-1, -1);
    public bool RpCardHosted, RpWheelHosted, RpCardEye, RpCardAbove, RpCardWalks = true, RpCardPlayers = true;   // (card tables: you deal at poker; through your own eyes; to your seat by itself)
    public float RpCardSize = 1, RpBoardSize = 1;   // (how big a card table or a wheel, a board of yours comes: 1 to 2, TableSizing.cs)
    public long RpCardMin = 1_000_000, RpCardMost, RpCardBig, RpCardBank;
    public int RpCardSecs;                        // (how long a turn or the betting may take; 0: as long as that game usually gives, over 45: no limit)
    public int RpCardPace, RpCardPlays; public List<string>? RpCardDares; public bool RpJackSurrender, RpJackInsure;   // (how fast it goes on: CardPace; for gil, for dares, for both; the dares, none yet: the usual ones; blackjack's rules that not every table has)
    public System.Numerics.Vector2 RpCardAt = new(-1, -1);
    public List<Plugin.CardOwe>? RpCardOwed;      // (what's still to be paid: only here)
    public int RpBoardGame, RpBoardRules, RpBoardMinutes, RpBoardPlus; public long RpBoardStake; public bool RpBoardFlat = true, RpBoardEye, RpBoardAbove, RpBoardMustTake;   // (chess, checkers: which, by what rules, the clock, what for; the board on the screen, where)
    public int RpGameKeyboard; // Minigame keys: 0 follows Windows, 1 QWERTY, 2 AZERTY.
    public int RpRaceLaps = 3, RpRacePace = 0, RpRaceKart = -1, RpRaceSeen; public bool RpRaceThings = true; public float RpRaceHead = 3.2f, RpRaceSize = .5f, RpRaceLift = .45f; public Dictionary<string, float>? RpRaceBests; public Dictionary<string, System.Numerics.Vector3>? RpGameViews; public bool RpGameHelp = true; public List<string>? RpKeysHidden; public int RpJackSplit, RpJackCharlie; public bool RpGameHidesHud = true;   // (the little race tracks)
    public bool RpFire = true, RpFireLight = true, RpFireSoft;   // (fireworks: drawn; lighting up what's round them; softer flashes)
    public Dictionary<string, int[]>? RpFireSets;   // (...how each kind was last set: which, its two colours, how high)
    public bool RpBubble = true;                  // (the little bubble for what you hold: PropBubble.cs)
    public bool RpLoose = true;                                  // (the props' models with no character to them: RpWeapon.cs)
    public float RpBubbleScale = 1, RpBubbleOpacity = 1;
    public System.Numerics.Vector2 RpBubbleAt = new(-1, -1);      // (...where it was left; -1: not placed yet)
    public bool RpIce = true;                     // (a glass taken out that comes with ice: with it)
    public float RpLipAt, RpLollyAt;              // (...and where in the lips: 0 their middle, 1 the left corner, -1 the right. The other: a lollipop)
    public bool RpSmoke = true;                 // (RP props: smoke off a cigarette, blown out, a vape's - and a fizzy drink's bubbles: PropSmoke.cs)
    public int RpHolds;                        // (RP props: whose own places are the new ones - an old move on one of those would come on top)
    public float RpPuffs = 1;                   // (RP props: how often one that's puffed on by itself is: 1 as it is, 2 twice as often)
    public float RpLife = 1;                    // (RP props: how much a hand that only holds one moves by itself, 0 to 2)
    public bool ShowPosePreview = true;         // (a sign's or a toy's hand lit itself, to move it by - HandleGhost.cs; off: a circle)
    public bool DrawInPicture = true;           // (all of ours that's drawn in the game's picture: previews, smoke, pours, the drunk screen - OverlayGate.cs)
    public System.Numerics.Vector3 HandPreviewColor = new(0.28f, 0.65f, 0.88f);      // (the preview's colour)
    public System.Numerics.Vector3 HandPreviewFarColor = new(0.95f, 0.24f, 0.2f);    // (...and out of your arm's reach)
    public bool MeshPick = true;               // pick parts on the body's real skin (circles only where it isn't known)
    public bool SurfaceSkin = true;            // (Dev) pick, land and keep out on the mesh's triangles rather than the skin's points
    public bool ArmRebuild = true;             // (the old arm's, like AvoidBody, ElbowFlip and ArmClearance below: nothing reads them. Kept, or the first save would take them out of people's files, for older versions too)
    public bool MeasuredSpots = true;          // (settings: Fit to each body) the breasts, butt, nipples, openings, shaft, tail and ears as APE measures them on the body (MeasuredBodies.cs)
    public int DpsRestHands;                   // your free hands resting on who you're in a DPS with: 0 not, 1 hips, 2 thighs, 3 butt, 4 breasts (DpsRestHands.cs)
    public float PickDistance = 48f;           // how near the mouse a skin dot has to be to be picked (pixels)
    // grab with hands: your character reaches out with a hand (out of reach: the normal grab)
    public bool UseHands = true;
    public bool GrabApproach;
    public bool GposePuppet = true;       // (GPose: your GPose target grabs and kisses)
    public bool GposeWindowOpens = true;  // (GPose: its window opens on going in)
    public bool GrabObjects = true;   // (a hand on walls, tables, whatever's there: LeanPicker.cs)
    public bool GrabTwist = true; // (the upper body turns toward someone held off to the side / behind)
    public bool HairOff;          // (your hair can't be grabbed - by anyone, you too)
    public bool HandSlaps = true;              // a click (a slap) with hands on: your hand swings in and slaps it (if it reaches)           // grabbing someone out of your hand's reach: you walk over to them (the button held), then grab
    public float HandDistance = 0.001f;         // closer (-) / further (+) than the example grip, metres (dev setting: the dev / tuning window)
    public float FingerCurl = 35f, ThumbCurl = 20f;   // degrees per joint
    public float PalmTurn;                      // turns the hand round the palm's facing, degrees
    public float ElbowDrop = 0.3f;              // how much the elbow sinks
    // the penis grip's elbow: which way it points (out to the side / down / back), turned round the arm's line,
    // kept clear of your body, eased between frames
    public float ElbowOut = 1f, ElbowDown = 0.5f, ElbowBack = 0.35f, ElbowTurn;
    public bool AvoidBody = false;              // (not read: see ArmRebuild)
    public bool ElbowFlip;                      // (not read: see ArmRebuild)
    // grabbing someone else: where your fingers turn from pointing down to up - this far below (-) / above (+) your
    // shoulder, in cm (butt / breasts), blended over this many cm
    public float FlipHeightButt = -40f, FlipHeightBreasts = -12f, FlipBlend = 15f;
    public float LetGoPast = 50f;              // how far past your arm's length (percent) a held spot can get before the hand lets go
    public float FaceAwayAngle = 100f;          // someone else this far round from where you face (degrees): the hand lets go
    // the thumb (all grips): where it points before it's curled onto the skin, and how it bends
    public float ThumbSpread, ThumbLift, ThumbTwist, ThumbHinge;   // degrees
    public float ThumbBaseBend = 20f, ThumbTipBend = 40f;          // degrees at full curl                      // if the elbow bends backwards (a skeleton set up the other way)
    public float ArmClearance = 1f;             // (not read: see ArmRebuild)
    public float ElbowEase = 6f;                // how quickly the elbow follows (higher: snappier)
    public float GrabSqueeze = 1f;
    public bool MoveCarriedBones = true;        // (tuning) a part's soft bones moved along with it (the breasts' iv bones): off, left as the game has them              // (tuning) how much of a part's squeeze while held (0: none)
    public float ShoulderHelp = 0.12f;          // how much the collarbone turns toward the reach (0: not at all)
    public float PenisRadius = 0.018f;
    public float TailRadius = 0.025f;          // how thick a held tail / ear is (metres, on a usual body): the fingers wrap round it (a tail's skin read: thicker / thinner than measured by what's more / less than 0.025 - TailFit.cs)
    public float EarRadius = 0.01f;
    public float PenisFit = 1f;
    public bool MoreArmExamples = true;         // the elbow: the worked-out example arms used too, where no posed one is near (hips, thighs, shoulders from the side...)
    public bool SteadyElbows = false;           // a held arm's elbow kept where it was (turned with your upper body), not wherever the animation swings it
    public bool PenisAdaptiveGrip = true;      // the penis grip made for where the arm comes from (else the one grip from the animation)
    public float PenisGripTilt = 15f;           // (degrees) the hand slanted along the shaft, the thumb's way
    public float PenisHandDistance;            // the penis grip's own hand distance (metres): 0 = palm right on it
    public bool SnapToSkin = true;             // hands: palm onto the real skin (read from the models), fingers curl till they touch it
    public bool WrapFingers = true;            // penis grip: fingers bend to touch the tube (off: just the animation's grip)                // measured from the model: how snug (the wheel sets it)         // the tube the hand wraps round the penis (radius, metres; the wheel sets it)
    public float ThumbOpen = 1f;               // penis grip: how far the thumb swings out as the grip loosens
    // breast / butt grips, on top of the example poses: side, up, forward (cm), turn, tilt, roll (deg),
    // finger curl, thumb curl (deg), elbow (deg)
    public float[] BreastTune = new float[TuneLength], ButtTune = new float[TuneLength];
    public const int TuneLength = 9;
    public float[] TuneFor(ZoneKind kind) {
        if(kind == ZoneKind.Breasts) { if(BreastTune == null || BreastTune.Length != TuneLength) BreastTune = new float[TuneLength]; return BreastTune; }
        if(ButtTune == null || ButtTune.Length != TuneLength) ButtTune = new float[TuneLength];
        return ButtTune;
    }
    public bool FlipPalm;                       // if the palm faces the wrong way
    public bool HandDebug;                      // test mode: draw the arm, target and palm            // false: nothing is drawn, the parts can still be grabbed and slapped
    public float ClickTime = 0.18f;             // a press shorter than this is a slap, longer is a grab
    // sync: pairs see each other's grabs (through the Slappy & Grabby server)
    public bool CancelArmChanges = true;        // while a hand grabs: undo Customize+ & co's changes on that arm (drawn as posed)
    public bool NpcsThroughTeleports = true;    // a led NPC's copy comes along through teleports / zone changes
    public bool KeepNpcsInView = true;          // a led NPC: a copy on your screen walks with you (never drops out of range)
    public bool LeadByHand = true;              // holding someone's hand and slow-walking: they walk along (on your screen)
    public bool ClickMoveTest = false;          // test: Shift + left-click the ground to walk there
    public bool VanillaFollow = false;          // led by the hand / on a leash: your game's own /follow does the walking (not the plugin's)
    public bool WalkWithPair = true;            // a pair leading you by the hand: your character walks with them (the game's movement input - instead of /follow)
    public float LeadTrail = 0.05f;             // leading by the hand: how far they walk behind your shoulder, more the quicker you go (0 = level beside you)
    public float LeadStart = 0.4f;              // leading by the hand: the trail / drag they start with as you set off (eased to the sliders over the catch up time)
    public float LeadSettle = 1f;                // leading by the hand: how long (seconds) after setting off the trail / drag takes to ease to the sliders
    public bool PhoneEyesByGame;                // (nothing reads it: the eyes aimed at the phone through the game's own look-at crashed the game for some characters, so it's gone. Kept, or the first save would take it out of people's files, for older versions too)
    public bool DelayedFollowDrawn;             // ...and on your own screen you're still drawn at your spot beside them
    public List<uint> KeybindJobs = new();      // the keys only work on these jobs (none: all of them)
    public int KeybindHuds;                     // ...only in these HUD layouts (a bit each, 1 to 4; none: any)
    public bool KeybindNoWeapon;                // ...never with your weapon drawn
    public bool OverrideGameKeybinds;           // our keys (not mouse buttons or modifiers) don't reach the game
    public int SlideKey = 0x04;                 // held: the hand / the mouth slides over the skin after the mouse (the middle mouse button, unless changed)
    public int LeftHandKey = 0x01, RightHandKey = 0x02;   // which button is which hand's (grab / slap): the left and the right mouse button, unless changed
    public bool HideLockNote, HideMirrorNote;   // no status note for the hand lock / mirror hands
    [Flags] public enum NoteWays { None = 0, OnScreen = 1, Toast = 2, InfoBar = 4 }
    public NoteWays StatusNoteWays = NoteWays.OnScreen;
    public bool NotesLocked;   // (the on-screen notes: kept where they are - off, they can be dragged anywhere)
    public float NoteX = 0.5f, NoteY = 0.2f;    // on-screen notes' top middle, as a fraction of the screen
    public int CarryKey, LeashKey;              // pressed: /slappy carry on your target - the leash menu (0 = not set)
    public int TailDragKey;                     // pressed: /slappy tail on your target - dragged along by the tail, or let go (0 = not set)
    public float[] DangleStrength = { 0.5f, 0.6f, 1f, 1f, 1f, 0.7f, 0.7f, 0.6f, 0.6f, 0.5f, 0.8f };   // ...how limp each one is (arms, legs, -, torso, hips, penis, head, hands, fingers, feet, tail: 0 to 2)
    public int DangleStyle;                     // loose limbs: how they move (Dangle.cs LooseStyles - 0 Floaty, 1 Classic...)
    public System.Numerics.Vector3 LipsOffset;               // (your lips moved off where they're found: clicked - the head's own axes)
    public bool LipsOffsetSet;
    public bool PermaDangle;                    // (the loose limbs stay on - STOP ALL doesn't take them off)
    public int DangleParts;                     // loose limbs on yourself (/slappy dangle): arms 1, legs 2, torso 8, hips 16, penis 32, head 64, hands 128, fingers 256, feet 512, tail 1024
    public int DangleNoLeft, DangleNoRight;     // ...of those with two (arms, hands, fingers, legs, feet): the left one, the right one left out
    public bool DangleNpcs;                     // ...and on the NPCs near the camera - cutscene actors too
    public int MilkKey;                         // held, a hand on a breast: it's milked (MilkKey.cs). 0 = not set
    public int ClimaxKey, CumKey, CumAimKey;    // press: as the climax heart / its Cum / its Aimed cum. 0 = not set
    public bool HeartHideWithUi = true;         // the climax heart hidden with the game's UI
    public int HugKey;                          // press: your arms round your target (/slappy hug) - again: let go. 0 = not set
    public int CrouchKey;                       // held: the mouse wheel takes you down and back up (Crouch.cs). 0 = not set
    public int LipKissKey;                      // held: you kiss your target on the lips (nobody targeted: whoever's nearest) - no click. 0 = not set
    public int KissKey;                         // held: the mouse kisses (lips on a spot of skin) - whether kissing mode's on or not. 0 = not set
    public bool KissToggle, LipKissToggle;      // the kiss key: a kiss stays after the mouse lets go (pressed again: it ends) - the target lip kiss key: pressed once on / once off (else held)
    public bool GposeAutoOpen = true;           // the GPose window opens by itself on going into GPose
    public bool KissCrouch = true;              // a kiss too low for a lean: crouched, down on the knees to it
    public bool GrabCrouchOn;                   // (experimental - off unless ticked) a grab out of the arms' reach: the legs take the body to it; was GrabCrouch
    public int KissSounds = 1;                  // (which kisses are heard: 0 none, 1 regular, 2 wet, 3 suckles)
    public float[] CarryNudges = System.Array.Empty<float>();
    public float[] CarryTurns = System.Array.Empty<float>();   // (carried: turned off the pose - degrees, as the nudges)
    public float[] HoldNudges = System.Array.Empty<float>();    // (holding hands: where they stand - left, up, forward of you; hand in hand, then face to face)   // (per way of carrying: the carried one moved left, up, forward - metres)
    public float DelayedFollowSeconds = 1f;   // ...by about this long (a little more or less from one stretch to the next)
    public bool DelayedFollowing;               // following a pair by the hand: after them, a little late and a little off - not with them to the centimetre
    public float LeashChainScale = 1f;          // your leashes' chains: their links bigger / smaller, on top of their size (0.5 .. 2)
    public float LeashClearance = 0.19f;       // on a leash: how far the chain keeps off the leashed one's chest / belly (m)
    public float LeashClipForward = 0.044f;     // on a leash: the clip, in front of the neck bone (m)
    public float LeashClipDown = -0.004f;        // on a leash: the clip, below the neck bone (m)
    public float LeashSize = 1.5f;                // on a leash: the whole leash bigger / smaller (longer too)
    public float LeashThickness = 1f;           // on a leash: the chain's links thicker / thinner (same length)
    public float LeashPull = 1.15f;             // (old: one distance for everyone - the spots below now)
    // on a leash: where each one walks - left hand's 1st, 2nd, 3rd, then the right hand's. Angle: round from right behind
    // you toward that hand's side (degrees, negative: past behind to the other side); distance from you (m) - closer
    // than that they stay put, further they're pulled along
    public float[] LeashSpotAngle = { 28f, 76f, 109f, 38f, 75f, 110f };
    public float[] LeashSpotDistance = { 1.15f, 1.36f, 1.72f, 1.44f, 1.65f, 1.74f };
    // ...walking them in front of you instead (/slappy cpose): angle round from straight ahead toward that hand's side
    public float[] LeashFrontAngle = { 20f, 46f, 70f, 20f, 46f, 70f };
    public float[] LeashFrontDistance = { 1.45f, 1.20f, 1.58f, 1.45f, 1.20f, 1.58f };
    public bool LeashScaleByBody = true;        // on a leash: the leash (and how far they walk) sized to the leashed one
    public float LeashBodyHeight = 1.45f;       // ...the neck height (m) the leash is made for: taller ones get a bigger one
    public bool LeashYankOnClick = true;        // a click on someone on your leash (or on their name in the leashes window) yanks it
    public int LeashMode;                       // on a leash: 0 they're pulled along behind you, 1 you walk them in front, 2 free (nobody's led)
    public bool LeashRingSlides = true;         // the collar's ring slides round the neck toward the one pulling (no chain through the body)
    public float LeashClipBack = 0.07f;         // ...the collar's back: how far behind the neck bone (m)
    public float LeashHandleThick = 1f;       // the leash's hand loop: the strap that much thicker (it was a thin flat band)
    public float LeashHandleTwist;              // ...turned about its own length (degrees)
    public float LeashHandleLength = 1f;     // ...the hand loop shorter (it was 28 cm long)
    public float LeashHandleWidth = 1f;       // ...and wider (it was 8 cm across - no hand fit in it)
    public float LeashGripOut = 0.029f;          // where the strap sits in the fist: out from the palm (m)
    public float LeashGripAlong = 0.011f;       // ...toward the fingertips (m)
    public float LeashGripSide = -0.009f;                 // ...toward the thumb / little finger (m)
    public float LeashGripCurl = 55f;           // the fingers curled on that much tighter round the strap (degrees)
    public float LeashThumbCurl = -16f;                // ...and the thumb curled on in over the fingers (degrees; negative: out)
    // carrying a free leash (both hands): the arms - upper arms out / forward, forearms in / up (degrees) - and each hand's
    // palm turned up (0: the palms face each other) and bent up / in at the wrist; [0] the handle hand, [1] the clip hand
    public float CarryUpperOut = 21.2f, CarryUpperForward = 15.6f, CarryForeIn = 8.4f, CarryForeUp = 6.2f;
    public float[] CarryPalmRoll = { 77f, -16f };
    public float[] CarryWristUp = { -53f, 0f };
    public float[] CarryWristIn = { -29f, -22f };
    public bool LeashBend = true;                    // (test) a taller one on a smaller one's leash bends down toward the hand holding it
    public bool LeashBendAlways;                // (test) ...whatever their heights
    public float LeashBendMax = 80f;            // ...at most this far (degrees, the whole back and neck together)
    public float LeashBendRange = 0.05f;        // ...that far once they're this much taller (necks' heights, m); less, less
    public float LeashBendHead = 0f;
    public float LeashBendArmsHang = 0.5f;        // ...the arms left hanging as they were (1), or swung along with the body (0)          // ...and the head turned back up that much of it (looking at them, not the floor)
    public float LeashFrontArm = 25f;           // walking them in front: the leash hands' arms swung forward (degrees)
    public float LeashFrontForearm = 20f;       // ...and the forearms on up a little more (degrees)
    public bool LeashYank = true;               // click a leash's chain (or Ctrl / Alt + click the one on it): a yank
    public float LeashYankBend = 40f;           // ...they're jerked over toward your hand this far (degrees)
    public float LeashYankStep = 0f;         // ...and pulled a step toward you (m)
    public float LeashYankArm = 45f;            // ...your arm jerking back (degrees)
    public bool LeashYankAnimOn = true;         // ...and they play a stagger (the game's own animation)
    public string LeashYankAnim = "normal/damage";   // ...which one (its name: the hard-landing stagger)
    public float LeashDistanceScale = 1f;       // on a leash: how far they walk from you - all the spots nearer / further (x)
    public bool LeashWindow = true;             // the leashes window opens when you clip a leash on someone
    public string LeashSkin = "steel";          // the leash's look: the last one picked
    public string LeashType = "chain";          // ...its kind (chain, thin, leather...)
    public float LeashRetractMax = 3f;          // a retractable leash: as far as its cord goes (m)
    public float LeashReelSize = 1f;            // a retractable leash: how big its reel and handle are
    public float LeashPlugBack = 0.07f, LeashPlugDown = 0.04f, LeashPlugTilt = 0.4f;   // the plug: where it sits (from the hip joints), how it's tipped up
    public float LeashNippleOut = 0.02f, LeashNippleDown;   // the nipple clamps: out from the breast's tip, down
    public float LeashRingAlong = 0.12f, LeashRingSize = 1f;   // the penis ring: how far along the shaft (0 base, 1 tip), how big
    public float LeashCrotchOut = 0.03f, LeashCrotchDown = 0f;  // a leash clipped to the crotch (chastity): out in front of it, down
    public float LeashNippleSkinOut = 0.006f;
    public float LeashMinionOut = 0.003f;
    public bool LeashKneel = true;              // clipping a leash on somewhere well below your hand (a minion): you kneel down to it
    public bool LeashVanillaTest;              // (dev test: the leash's stand-in left a plain Wind-Up Leviathan - none of our files)
    public float LeashKneelBelow = 0.35f;       // ...this far below (m)       // a leash on a minion: this far out of its skin   // ...put on a spot (Ctrl + click on the breast): this far out of the skin
    public float LeashCuffBackOut = 0.14f, LeashCuffBackUp = 0.02f, LeashCuffFrontOut = 0.22f, LeashCuffFrontUp = 0.06f;   // cuffed hands: where (from the hips)
    public PhonePose PhoneMe = PhonePose.MeDefault(), PhoneSelfie = PhonePose.SelfieDefault(), PhoneBack = PhonePose.BackDefault();   // how the phone's held in each mode ("Me": what pairs see too)
    public PhonePose PhoneRemote = PhonePose.RemoteDefault();   // how the phone's held while it's out for the toy remote (pairs see it so too)
    public PhonePose PhoneSeen = PhonePose.SeenDefault();   // how pairs see you hold it from a selfie (and "Me" after one) - your selfie screen stays as Selfie
    public System.Collections.Generic.Dictionary<string, SignPlace> SignPlaces = new();   // (each hand sign: where it's held - HandSigns.cs)
    public bool DpsOn = true;                   // DPS: the shaft bent into a pair's spot (/slappy pussy | butthole | mouth)
    // sound room (dev window, Sound FX): reverb and distance on the DPS impacts (or every sound)
    public bool MoanOn;                         // DPS: your moans, in your voice...
    public int MoanVoice;                       // ...the female voice...
    public int MoanVoiceMale;                   // ...the male one...
    public int MoanGender;                      // ...which: 0 as your character is, 1 female, 2 male
    public float MoanVolume = 1f;               // ...this loud (up to 2)
    public bool IntroSeen;                      // the introduction (IntroWindow.cs) skipped or done: never shown again
    public HandStroke[] HandStrokes = { new(), new() };
    public int HandTiming;                      // ...two hands stroking: 0 each on its own, 1 in sync, 2 against each other
    public List<CageSetup> Cages = new();       // gear pieces set up as chastity cages (Cages.cs)
    public bool CageSquirt;                     // ...coming in one: it squirts out of the hole instead of cum
    public int CageSquirtStyle;                 // ...as a stream (0) or a splash (1)
    public List<HolePreset>? HolePresets = new();   // hole presets: the three spots by name (HolePresets.cs)
    public List<DpsPreset>? DpsPresets = new();   // DPS presets, by name (DpsPresets.cs)   // a hand DPS (HandDps.cs): each hand's own strokes - left, right
    public bool AutoAlign = true;              // Give / Receive: lined up first (SimpleHeels) and the animations started over together - off: neither
    public bool FacesOn = true;                 // reactive faces in a DPS (Faces.cs)...
    public float FaceStrength = 1f;             // ...this strong (0 to 1.5)
    public Dictionary<string, float[]> SignEdits = new();   // hand signs' edits: "sign:side" - a move (arm lengths) and a turn, in the body's frame (SignEdit.cs)
    public bool PreserveEmotion, PreserveSign;
    public int IdleFace;                        // an idle face: a face style worn out of a DPS too (IdleFace.cs) - 0: none
    public float IdleFaceStrength = 0.8f;       // ...this strong (0.05 to 5)
    public bool IdleFaceLinked;   // (off: the upper face, mouth and cheeks each their own strength)
    public float IdleMouthStrength = 0.8f;
    public float IdleFaceTongueSide;         // (the idle face's tongue swung left (-) or right (+), degrees)
    public float IdleCheekStrength = 0.8f;   // (unlinked: the cheeks' own strength)
    public bool IdleFaceInEmotes;            // (the idle face worn over an animation's own expression too - off: it gives way while one plays)
    public bool IdleFaceCombine;             // (two expressions: the eyes from one, the mouth and cheeks from another)
    public int IdleFaceMouth;                // (combined: the mouth's expression - 0: none, the mouth left as it is)
    public List<IdleFacePreset>? IdleFaceFavorites = new();   // (saved idle faces, by name - IdleFace.cs)
    public List<ActorPreset> ActorPresets = new();            // looks for spawned actors (ActorPresets.cs)
    public List<ActorAssignment> ActorAssignments = new();    // (collections they're assigned in Penumbra, to be taken back)
    public bool IdleFaceTongue, IdleFaceDrool;  // ...the tongue out; drool off the lips (or the tongue)
    public string? FacePoseFolder;             // (where Export Pose saved last)
    public float IdleFaceTongueLift;            // ...the tongue tipped up (+) or down (-), degrees
    public float FaceTongueLift;                // the DPS faces' tongue tipped up (+) or down (-), degrees
    public float FaceTongueSide;                // ...and swung left (-) or right (+), degrees
    public int FaceStyle;                        // Receiver retains the original saved field names.
    public bool FaceTongue;
    public int FaceGiverStyle;
    public bool FaceGiverTongue;
    public bool FaceDrool;
    public System.Numerics.Vector3 FaceLipRest, FaceTongueRest; // Picked on the skin at rest, zero for automatic.
    public float MoanRate = 0.5f;               // 0.1 to 2, with 0.5 the baseline for adaptive timing.
    public bool KnotOn;                         // DPS: a knot on your shaft...
    public float KnotAtCm = 4f;                 // ...this far from the base
    public float KnotGiveCm = 2.5f;             // ...held at the opening till pushed this much further, then it pops in
    public bool RoomEcho;                       // DPS impacts (yours, as the one entered): the room around them - pairs hear it so
    public bool SfxAll;
    public float SfxReverb = 0.08f;
    public float SfxRoom = 0.2f;
    public float SfxDamp = 0.6f;
    public float SfxWidth = 0.5f;
    public float SfxPreDelayMs = 12f;
    public float SfxFarReverb = 3f;
    public float SfxMuffle = 0.61f;
    public float SfxFarCutoff = 3500f;
    public float SfxPan = 0.7f;
    public bool PlapOn = true;                  // DPS impact sounds on at all
    public float PlapBoost = 1f;                // ...how loud (1: twice the clips as they come - up to 2)
    public int PlapSound;                       // DPS impact sound: which set (Plaps.PlapNames - the last: none)
    public int JiggleStyle;                     // (DPS jiggle: one style for every part - before each had its own; only read to start those)
    public int[]? JigglePartStyle;              // DPS jiggle: how each part jiggles - breasts, butt, thighs, belly (Plugin.JiggleStyleNames - 0: Classic)
    public bool[] JiggleOn = { true, true, true, false };      // DPS jiggle: breasts, butt, thighs, belly - each on or off
    public bool ReactOn = true;                 // DPS: the whole body takes each impact (hips jolt, upper body rocks)...
    public float ReactStrength = 1.5f;           // ...this strongly
    public bool MouthOpens = true;        // DPS mouth: the jaw drops, the lips part round it, the cheeks draw in
    public float MouthJaw = 18f;          // ...the jaw open this far all the way in (degrees)
    public bool ThroatOn = true;          // DPS mouth: the throat swells deep down
    public float ThroatStrength = 1f;     // ...this much (1: as the animation has it)
    public bool MouthDefaults2;
    public bool DpsSectionOpen = true;
    public bool DpsSettingsOpen = true;         // (the DPS window's settings: unfolded)
    public System.Numerics.Vector3 CumColor = new(0xD1 / 255f, 0xD1 / 255f, 0xD1 / 255f);   // (the drips' colour)
    public float CumGlow;                        // (...their glow: 0 none, 1 bright)
    public float CumThickness = 1f;              // (...how big: 1 as made)
    public float CumDistance = 0.6f;             // (...how far the shots go: 1 the full speed - before it was a range)
    public float CumRopeThickMin = 0.8f, CumRopeThickMax = 1.0f;   // (...each rope as thick as somewhere between these)
    public float CumDistanceMin = 0.30f, CumDistanceMax = 1.0f;   // (...each throb somewhere between these)
    public bool HasPenis;                        // (the climax: taking it and coming, you shoot too)
    public bool CumEyeClose = true;
    public static readonly System.Numerics.Vector3 DefaultPenisTip = new(0.048520677f, -0.009503146f, 0.00013727626f);   // (the erect tip, against iv_ochinko_f)
    public int PenisDefaults = 0;               // (the soft penis's new defaults put on once: 1)
    public int CumDefaults = 0;                  // (the new cum defaults put on once: 1)
    public float DpsSpeed = 1f;
    public bool ClimaxUi = true;                 // (the climax heart shown)
    public int ClimaxSound = 1;                  // (your climax: a heartbeat only you hear - which of them, 0 none)
    public float HeartOpacity = 0.8f;              // (...how solid it's drawn)
    public float HeartScale = 1.2f;               // (the climax heart's size)                  // (the DPS window's Speed: how fast you and your partner go - 0 to 2)             // (...a hole used this long (seconds) drips, and strings out when pulled out of - 0 never)              // (...landing on an eye: that eye shut)
    public bool CumSplats = true;                     // (...how it looks: smooth blobs and ropes - or gobs with fingers, thrown-off droplets, uneven ropes)
    public bool CumDroplets = true;              // (...droplets with the ropes - off: ropes only)
    public bool CumOn = true;                    // (off: no cum at all on your screen - yours or anyone's: no shots, gush, drips, puddles, leftovers)
    public float CumSurfaceOffset = -2f;          // (...what someone's lying on, taken as a floor: this much higher / lower - cm)            // (...the drip puddle's widest - cm across)                 // (...settled cum kept till a zone change - drawn near the camera only)
    public float CumAmount = 2f;                 // (...how much: blobs, strands and thickness - 1 as it was)
    public float CumSpread = 0.75f;               // (...how scattered: 0 straight, 1 all over)
    public float DripSolid = 0.5f;
    public System.Numerics.Vector2 HeartAt = new(-1, -1);   // (the climax heart on the screen - where it was left; -1: not placed yet)
    public bool CumShowTip = true;               // (a marker on the tip's opening, to set it by)
    public float DripTipAlong = 1.5f, DripTipUp = -0.8f, DripTipSide = -0.2f;   // (the drip off the tip after cumming: moved from the tip - cm)
    public bool PenisTipSet = true, PenisTipSetF;           // (the very end of your penis, clicked: where drips come out - erect, flaccid...)
    public System.Numerics.Vector3 PenisTip = DefaultPenisTip, PenisTipF;   // (...against the shaft's last bone)
    public float CumTipPitch, CumTipYaw, CumTipPitchF, CumTipYawF;   // (...the way it shoots turned: degrees)
    public float CumTipAlongF, CumTipUpF, CumTipSideF;   // (...the flaccid shaft's opening, the same way)
    public float CumTipAlong, CumTipUp = 0.5f, CumTipSide;   // (...moved from where it's found: cm)               // (the drips: how solid - the game's own model fade, 1 not faded at all)
    public bool DpsAutoOpen = true;             // (a DPS starting opens the DPS window)
    public MainSection[] SectionOrder = MainLayout.Default();
    public QuickBarSettings QuickBar = new();   // (the Quick Bar: what is on it, where and how - QuickBar.cs)
    public string SettingsPage = "General";
    public bool HideSettingsOverview = true;
    public HashSet<string> ClosedSettingsChapters = new();
    public HashSet<string> FavoriteSettings = new();
    public bool CharacterCollapsed;   // (the main window's Character row - hidden for now)
    public bool CompactBottom;                  // the compact DPS row's TOP / BOT: theirs into yours (bot) - or yours into theirs          // the main window's DPS section: unfolded (kept as last left)
    public bool SndFingerOn = true; public float SndFingerVolume = 0.1f, SndFingerFar = 5f;   // (DPS settings, Sounds: fingering)
    public bool SndStrokeOn = true, SndTitsOn = true, SndSquelchOn = true, SndThrobOn = true, SndHeartOn = true;   // (DPS settings, Sounds)
    // how far from the camera each kind is still heard (m) - yours alone, never sent
    public float PlapFar = 16f, MoanFar = 13f, MouthFar = 10f, SndStrokeFar = 8f, SndTitsFar = 5f, SndSquelchFar = 3f, SndThrobFar = 10f;
    public float SndStrokeVolume = 0.1f, SndTitsVolume = 0.1f, SndSquelchVolume = 0.3f, SndThrobVolume = 0.8f, SndHeartVolume = 1f;
    public Dictionary<string, float> WindowZooms = new();   // per window: how much bigger it was made (ZoomWindow.cs)
    public float LastWindowZoom = 1f;           // the size last picked for any window: what windows not sized yet open at
    public float PairListRows;                  // 0 fits the list automatically until the first vertical resize
    public bool DpsDefaults3;                   // (the pussy's and butthole's defaults moved on once)
    public bool DpsStartNudge;                  // (the spots' tilt / turn put back to none once - nudged instead now)                 // (the mouth's defaults moved on to the new ones once)
    public float ThroatDepthFrom = 0.07f;       // DPS throat: starts to swell with this much of the shaft in the mouth (m)...
    public float ThroatDepthTo = 0.13f;         // ...and is all the way out with this much
    public bool ButtholeOpens = true;           // DPS: your butthole opens round it...
    public float ButtholeStrength = 1f;         // ...this much (1: as made)
    public bool PussyOpens = true;              // DPS: your pussy opens round it...
    public float PussyStrength = 1f;            // ...this much
    public bool PussyGapes = true;              // DPS: your pussy stays open a while after (came in, or used 2 minutes+)
    public bool ButtholeGapes = true;           // ...your butthole too
    public bool BellyFills = true;              // DPS: come in your butthole: your belly swells with it (till pushed out)
    public bool PenisRests;              // dynamic penis: left alone a while your shaft goes soft (touched: firms up again)...
    public bool PenisPermaSoft;                  // (yours kept soft always - touched, used, whatever; off unless turned on)
    public float PenisBendMost = 60f;   // degrees: the most a hard shaft bends off a body, base to tip (on your screen)
    public bool PenisCollides = true;    // a shaft in nobody bends off the bodies it meets (yours and everyone's, on your screen)
    public bool HolesFit = true;         // a pussy / butthole opens as wide as what's in it is thick (measured on the skin), not by guess
    public bool IHavePussy;              // DPS, Pussy: counted as having a pussy (and no penis) whatever's read off the body - IHavePenis turned off with it
    public bool IHavePenis;              // DPS, Penis: counted as having a penis whatever's read off the body (off: read off it, as ever)
    public bool PenisPhysicsOn;          // the shaft moves as the body does (hard a little, soft a lot)
    public float PenisStaysHard = 5f;           // ...after this long (minutes)
    public bool BallPhysics = true;             // ball physics: they swing and droop...
    public float BallDroop = 85f;               // ...this much of the way toward the ground (%)...
    public float BallDroopMost = 80f;           // ...never further off where they'd hang than this (deg)...
    public float BallLower = 0.6f;              // ...and hang this much lower when soft (cm)
    public int PenisSoftAfterCums = 1;          // goes soft after cumming this many times
    public bool PenisSoftens = true;            // after coming: your shaft goes soft a while (firms up again with more of it)
    public float PenisSwingUp = 40f;            // soft: how far up it may swing off where it'd point hard (deg)...
    public float PenisSwingDown = 120f;         // ...how far down
    public float PenisSoftOut = 0f, PenisSoftUp = 0f;   // ...soft: moved out from the body (+) / in, and up (+) / down, cm
    public bool PenisSoftTransfer;              // ...soft: its bones as far apart as your Customize+ profile has them
    public float PenisSwingSides = 35f;         // ...and how far to either side
    public bool BallsShrink = true;             // after coming: your balls draw in a while (3 minutes)
    public int BjSuckSound;                     // DPS mouth: which sucks (0: picked by the stroke)...
    public int BjGagSound;                      // ...which gags (0: picked by the stroke)
    public bool BjSucks = true;                 // DPS mouth: the sucking sounds...
    public bool BjGags = true;                  // ...and the gagging ones (yours, as the one with it in their mouth)...
    public float BjVolume = 1f;                 // ...the sucks this loud (up to 2)...
    public float BjGagVolume = 1f;              // ...and the gags this loud
    public bool OralBob = true;                 // DPS mouth on a penis: the head bobs back and forth along it by itself...
    public float OralBobSpeed = 40f;            // ...bobs a minute (10-120)...
    public float OralBobFrom = 0.15f;           // ...from this much of the shaft in (share of its length)...
    public float OralBobTo = 0.6f;              // ...to this much
    public bool TitsMirror;                       // DPS between the breasts: one goes up as the other goes down
    public bool TitsCrouch = true;                // ...and, yours: you go down to the shaft as it starts (the crouch - its key and the wheel from there)
    public float TitsMove = 0.5f;                 // DPS between the breasts: how far the breasts go up and down it (0-2: of what's usual)...
    public float TitsBob = 0.25f;                 // ...how much the torso bobs with them (0-3)...
    public float TitsDepth = 0f;                // ...and how much deeper in between them it sits (m, -0.1 to 0.04: less, out in front)
    public bool OralLick = true;                // DPS mouth on a pussy (no penis showing): the head licks up and down by itself...
    public float OralLickSpeed = 50f;           // ...licks a minute (10-150)...
    public System.Numerics.Vector3 SquirtSpot, MilkSpot;         // where squirting / milk comes out: a spot on your skin, rest pose (milk: the left breast's - the right mirrored)
    public bool SquirtSpotSet, MilkSpotSet;
    public bool SquirtOnClimax = true, LactateOnClimax;   // coming: squirting (with a pussy) - and, if ticked, lactating
    public bool MilkDrips, PussyDrips = true, MilkDripsDps;
    public float MilkThickness = 1f, SquirtThickness = 1f;   // ...how thick its streams and drops are   // (...and milk dripping after half a minute of any DPS of yours)   // milk dripping while your breasts are round a shaft; your pussy dripping after a while fingered
    public float SquirtAim, MilkAim;
    public float SquirtAimSide, MilkAimSide;    // ...turned to the right (+) or left (-), degrees            // ...tipped up (+) or down (-) from straight out, degrees
    public float SquirtPower = 1f, MilkPower = 1f;   // ...how hard it comes (how far it goes)
    public float OralLickGap, OralRimGap;       // ...the mouth that much further off her pussy / their anus (cm, -20 to 20: under 0 pressed in closer)...
    public float OralLickLength = 0.04f;        // ...each this long (m, 0.01-0.10: the lips sweep a quarter of it, across the clit)...
    public bool OralTongue = true;              // ...the tongue out
    public float OralLickVolume = 1f;           // ...the licks this loud (0-2)
    public float BellyDepthFrom = 0.02f;        // DPS belly: starts to swell with this much of the shaft in (m)...
    public float BellyDepthTo = 0.15f;          // ...and is all the way out with this much
    public bool DpsDefaults4;                   // (the spots and the test prop's places as they now come: put in once)
    public float[]? DpsPropOffsets;
    public float DpsToySpeed = 80f, DpsToySize = 1f;   // the test toy: strokes a minute, its size
    public int ToyMotionKey;                   // the Toybox's Motion key (ToyBox.cs)...
    public bool ToyMotionToggle = true;         // ...pressed once on, once off (false: on while held)
    public float ToySpeed = 45f, ToyDepth = 0.75f, ToyDepthMin = 0.15f;   // ...strokes a minute, how deep and how shallow (of what the toy can)
    public System.Numerics.Vector3[]? ToyColors;    // each toy's colour (null: as they come)...
    public System.Numerics.Vector3[]? ToyAccents;   // ...and its second colour (the base, the head...)
    public float ToyVibe = 1f;                  // the wand's buzz (0: off)
    public float ToyFloppy = 1f;                // how much the toys sag and wobble (0: stiff)
    public float[]? ToySizes;                   // (before: one size for both - read for the two below till they're set)
    public float[]? ToyLengths;                 // ...and length
    public float[]? ToyWidths;                  // ...and thickness
    public float[]? ToyClears;                  // ...and how see-through (0: solid)
    public int ToyPattern;                      // the strokes' pattern (ToyBox.cs ToyPatternNames)
    public Dictionary<string, float[]>? ToyEdits;   // the hand holding a toy moved: "toy:side" - as SignEdits
    public int DpsToyHole = -1;                 // ...the spot it goes into (-1: each in turn)              // the DPS test prop: each spot's own offset - pussy, butthole, mouth x (right, up, forward m; tilt, turn, roll deg)
    public float[] JiggleStrength = { 1f, 1f, 1f, 3f };      // ...and how strong (1: as it comes)
    public bool DpsShowSpots = true;            // your spots shown on you - while their settings are open in the DPS tab
    public DpsHole[]? DpsHoles;                 // your three spots: pussy, butthole, mouth (Dps.cs)
    public System.Numerics.Vector2? FightBarAt;                 // (the fight bar moved: its corner, as a share of the screen; null: bottom middle)
    public bool PhoneStick;                    // (the selfie stick out: the phone on its far end, the hand on its grip)
    public float PhoneStickLength = .55f;      // (...this long past arm's reach, metres - the wheel)
    public System.Numerics.Vector2? PhoneBarAt;                 // (the phone's bars moved: their corner, as a share of the screen; null: bottom middle)
    public Dictionary<string, System.Numerics.Vector2> PhoneCamRace = new() { ["Lalafell F"] = new(-0.011f, 0.167f), ["Lalafell M"] = new(-0.011f, 0.167f) };   // (the selfie camera per race / body: right (X), up (Y) - as drawn, times your size)
    public float PhoneCamHeight, PhoneSitDown, PhoneShake = 1f;   // (the back camera's shake as you walk: 0 none)
    public bool PhoneLight = true;                              // (the phone's light while its camera's up - only you see it)
    public float PhoneLightBrightness = 0.1f, PhoneLightRange = 3f, PhoneLightOut = 0f;   // (how bright, how far it reaches (x size), out from the lens toward the face (m, x size))
    public System.Numerics.Vector3 PhoneLightColour = new(1f, 0.95f, 0.88f);   // (its colour - a warm white)                           // (the phone camera brought down while sat - /sit, /groundsit)
    public string SignFile = string.Empty;                      // (dev: the Blender export to try signs from)
    // (below: the phone's settings from before each mode had its own - read once, into the three above; the camera's,
    // the limits, the guides, the size and the case are still used from here)
    // (counted on your own game only - never sent, but for what you put in your Honorific title)
    public bool StatsOn = true;                 // (counting your stats - off: nothing counted)
    public int StatSlapsGiven, StatSlapsTaken, StatHandsHeld, StatLeashesClipped, StatTimesLeashed, StatKissesGiven, StatKissesTaken;
    public int StatImpactsGiven, StatImpactsTaken;
    public int StatFilled, StatCame, StatClimaxes;   // (filled up by a pair; came yourself (shot); climaxes of any kind)
    public int StatSucksGiven, StatSucksTaken, StatUndressed, StatKills, StatDeaths, StatHugsGiven, StatHugsTaken, StatStrokesGiven, StatStrokesTaken;   // (DPS impacts - saved now and then, not on each one)
    public bool HonorificOn, HonorificUnder, HonorificColourOn, HonorificSupporter;   // (your stats as your title: HonorificTitle.cs)
    public Dictionary<string, HonorificStat> HonorificStats = new();
    public string HonorificLast = string.Empty;   // (the stat last shown)
    public bool HonorificAlways;                  // (one after another all the time - off: only what just went up, this many seconds)
    public int HonorificSeconds = 5;
    public System.Numerics.Vector3 HonorificColour = new(1f, 1f, 1f), HonorificGlow = new(1f, 0.45f, 0.7f), HonorificGlow2 = new(0.45f, 0.72f, 1f);
    public int HonorificGlowKind, HonorificGradient, HonorificMotion = 1;   // (the glow: none, one colour, a gradient - which: -1 two colours of your own; how it moves: StatTitle.cs)
    public int CountsReset;                     // (how often they've been put back to 0: CountsFile.cs)
    public bool PhoneGrid = true, PhonePortrait, PhoneSquare;   // (the last two: from before there were more shapes - read once, into the one below)
    public string PhoneShape = "16:9";          // (the shot's shape - PhoneCaption.cs)
    public float PhoneTextAt = .62f, PhoneTextTall = 1f;   // (the text on the shot: how far down it, how tall its bar - times the text's own)
    public float PhoneCrowdWithin = 8f;        // (the people around, listed on the phone: this near you, metres)
    public bool PhoneCrowdNpc = true, PhoneCrowdPc = true;   // (...NPCs, players)
    public bool PhoneRightHand;                 // the phone in the right hand: every mode's setup mirrored
    public int PhoneAimKey = (int)VirtualKey.SHIFT;   // held in Selfie: the phone stays where it's held, the camera turns its view (down over your body); a tap: back on your face. 0 = not set
    // the phone camera's field of view - radians, as the game (and Cammy) have it: the game's own is 0.78, zooming in to
    // 0.69. As it comes out, and how far the wheel zooms in / out (a notch: the game's own step, 5 degrees)
    public float PhoneFovStart = .92f, PhoneFovLeast = .4f, PhoneFovMost = 1.35f;
    public System.Numerics.Vector3? PhoneCaseColor = new(1f, 0.74545455f, 0.9884299f);   // the selfie phone: its case's colour (sRGB)
    public float PhoneSize = 1f, PhoneReach = 0.29f, PhoneFingerOpen = 0.45f, PhoneBackOut = 0.03f, PhoneAlong = 0.026f, PhonePalmOut = 0.069f;
    // (the phone in the hand: across it, its own turn; the hand / arm holding it; where "Me" holds it; the head looking at it)
    public float PhoneAcross = 0.015f, PhonePitch = 5f, PhoneYaw = 18f, PhoneRoll = 68f;
    public float PhoneHandTilt = 33f, PhoneHandRoll = -102f, PhoneWristBack = -0.1f, PhoneElbowOut = 2f, PhoneElbowDown = 2f, PhoneElbowBack = 2f;
    public float PhoneFingerBend = 3f, PhoneThumbBend = 1.1f, PhoneThumbAcross = -1f;
    public float PhoneMeX = 0.133f, PhoneMeY = 0.157f, PhoneMeZ = 0.301f, PhoneDistance = 0.82f;
    public bool PhoneLook = true, PhoneEyes = true, PhoneHideUi = true, PhoneGuideSquare, PhoneGuideWide, PhoneHideHand = true;
    public float PhoneCamToward = -0.072f, PhoneCamUp, PhoneCamSide, PhoneSelfieLeft = 190f, PhoneSelfieRight = 170f, PhoneSelfieUp = 84f, PhoneSelfieDown = 82f, PhoneSelfieLowFar = 1f, PhoneArmDown, PhoneArmForward, PhoneArmSide, PhoneArmStretch = 0.89f, PhoneShoulderShare = 0.3f, PhoneShoulderMost = 31f;
    public bool PhoneFlipCamera;   // (experimental: the selfie camera set by hand - rolls / flips with your body)   // (the selfie camera off the phone - the arm stays where it is)
    public float PhoneEyesMost = 28f, PhoneEyesAimUp = -13f, PhoneEyesAimSide = 11f, PhoneHoldUp, PhoneHoldForward;
    public float PhoneChestShare = 0.12f, PhoneNeckShare = 0.5f, PhoneLookMost = 93f, PhoneEyesUp = -0.05f, PhoneEyesForward = -0.05f;
    public System.Numerics.Vector3? LeashHandleColor;   // ...its handle's colour (sRGB) - null: the skin's own leather
    public bool LeashPicker = true;             // (no longer used: /slappy leash always shows the picker)
    public System.Collections.Generic.Dictionary<string, Plugin.LeashSkinLook>? LeashSkinLooks;   // (dev) skins as tuned - else as they come
    public bool LeashHandleV2;                  // (once: the hand loop's stretching put back to none - the new loop's made the right size)
    public bool LeashGlowCleared;               // (once: tuned skins' glow put to 0)
    public float LeashReach = 1.5f;             // clipping a leash on: only someone this close (m, apart on the ground)
    public float LeashKeepApart = 0.55f;        // on a leash: how close two leashed ones (or one and you) can stand (m)
    public bool LeashShowSpots;                 // dev: the six spots drawn round you
    public bool LeashPlaceNow;                  // dev: the leashed ones put on their spots at once (standing too)
    public bool Sounds = true;                  // (no longer used: each kind of sound has its own switch below)
    public bool ServerInfoBar;                  // the server info bar (top right): pairs near you - an X while not connected / off
    public bool ShowStatuses = true;            // pairs' statuses over their names (CharacterStatus.cs) - yours is there either way
    public bool ShowAdultStatuses;              // ...their 18+ ones too
    public bool ShowNsfwOptions = true;         // DPS, undressing and toys in the windows and menus (AdultOptions.cs) - off: requests for them get a no too
    public System.Numerics.Vector3 GrabTitsSpot;   // Grab Tits: where the left breast's hand lands (the skin's rest pose) - kept from a grab of yours taken over
    public System.Numerics.Vector3 GrabTitsSpotOff;
    public bool GrabTitsSpotSet;
    public int GrabTitsMode;
    public float GrabTitsSpeed = 1f;            // Grab Tits: how fast the hands go (1: as it comes)                    // Grab Tits (the DPS window's row): 0 cycle, 1 squeeze, 2 rotate, 3 pull, 4 bounce
    public bool PovHead;                        // POV (General tab): your head shrunk and moved down in first person - only on your screen
    public float PovHeadSink = 15f;             // ...moved down this far (cm)
    public float PovHeadSize = 1f;              // ...shrunk to this (% of its size)
    public bool RpSounds = true;                // props: what they're heard doing (PropSounds.cs)
    public bool SoundLeash = true, SoundSlaps = true, SoundKiss = true, SoundDps = true;   // leash / chain, slaps, kisses, DPS (moans, impacts, sucks, gags)
    public bool SoundChainMoving = true;        // the leash's chain clinking while it swings (walking, dancing) - off: only its clicks, pops, rattles and yanks
    public float SoundLeashVolume = 1f;         // the leash's sounds this loud (on top of the volume; 1: as they come)
    public bool SoundDpsOthers = true;          // the DPS sounds of other pairs' DPS (not part of yours) - off: only the scene you're in heard (you, who's in a DPS with you, who's in one with them...)
    public float SoundVolume = 0.75f;              // their loudness (on top of the game's sound effects volume)
    public float SoundDistance = 15f;              // how far from the camera they're still heard (m, 5-35) - full loudness within a tenth of it
    public float LeadDrag = 0.08f;              // leading by the hand: how sluggishly they take your steps - getting going a moment after you (0 = at once)
    public bool WalkWhenHolding = true;         // holding someone's hand: you slow-walk (your walk toggle, put back after)
    public bool PairCopies = true;              // a synced pair you lead: a copy of them walks with you on your screen (smooth; their mods on it)
    public bool MatchFacing = true;             // test: walking with a pair / click-to-move keeps the facing (strafing / backpedalling) instead of turning to run
    public bool FollowWhenLed = true;           // a pair holding your hand walks off: your game follows them (/follow)
    public bool SyncEnabled = true;
    public string SyncServer = string.Empty;    // empty: the default server
    public string DevKey = string.Empty;
    public bool AutoPair = true;
    public bool AutoPrefsHaveCodes;            // (each auto pair's choices kept with their sync code - CodeTrust.cs)
    public System.Collections.Generic.List<AutoPairPref> AutoPairPrefs = new();   // (per auto pair: paused, no hand holding / leash requests)                       // auto-pair with people another sync plugin syncs you with (AutoPair.cs)        // (the dev's tools: unlocked by the dev key - /slappy devkey)
    // the sync code is per character: these two are the character logged in now's (SyncOwner's) - the others' are kept
    // in CharacterSyncs, and swapped in when you log in with them (Sync.cs)
    public string SyncKey = string.Empty;       // our secret (the sync code is made from it); never shown
    public System.Collections.Generic.List<SyncPair> SyncPairs = new();
    public System.Collections.Generic.Dictionary<ulong, PairAudioSettings> PairAudio = new();
    public ulong SyncOwner;                     // the character (content id) SyncKey / SyncPairs are for - 0: the first one you log in with
    public System.Collections.Generic.Dictionary<string, CharacterSync> CharacterSyncs = new();
    // each character's sync code, as first seen (their hash -> code): another code claiming them later isn't taken
    // (in a file of their own: KnownCodes.cs. Read from here still, from before they were)
    public System.Collections.Generic.Dictionary<string, CodePin> CodePins = new();
    internal static bool CodesApart;
    public bool ShouldSerializeCodePins() => !CodesApart;
    // toys (18+, Toys.cs): your own toys through Intiface Central on this PC - off unless turned on
    public bool ToysOn;                         // connected to Intiface Central, toys driven
    internal const string DefaultToysUrl = "ws://127.0.0.1:12345";
    public string ToysUrl = DefaultToysUrl;   // ...its server's address
    public float ToysMax = 0.6f;                // ...never stronger than this (0 to 1)
    public bool ToysPlapsTaken = true, ToysPlapsGiven;   // DPS impacts: a buzz each - done to you / by you...
    public float ToysPlapsStrength = 1f;        // ...this strong (of the max)
    public bool ToysDepthTaken = true, ToysDepthGiven;   // DPS depth: the deeper, the stronger - in you / yours in someone...
    public float ToysDepthStrength = 0.5f;      // ...this strong (of the max)
    public bool ToysDepthMouth = true, ToysDepthTits = true, ToysDepthHands = true;   // ...the strokes of a mouth, breasts, a hand too
    public bool ToysSlapsTaken = true, ToysSlapsGiven;   // slaps: a buzz each - on you / by you...
    public float ToysSlapsStrength = 0.8f;      // ...this strong (of the max)
    public HashSet<string> ToysDevicesOff = new();   // toys unticked (by name): left alone
    public Dictionary<string, ToyRoute> ToysRoutes = new();   // per toy (by name): which rows it takes, a stroker's strokes - none: all of it
    public int ToysStopKey;                     // press: every toy stops, toys turned off. 0 = not set
    public bool ToysRemoteTaken = true;         // a pair's toy remote on your toys (RemoteToy.cs): your real toys buzz with it...
    public float ToysRemoteStrength = 1f;       // ...this strong (of the max)
    public bool ToysWandTaken = true, ToysWandGiven;   // the wand (the Toys window): your real toys buzz with it - on you / yours on someone...
    public float ToysWandStrength = 1f;         // ...this strong (of the max)
    // the toy remote (RemoteToy.cs): your toys a pair's remote buzzes - one per kind (vibrator, plug, penis ring, nipple clamps)
    public RemoteToyGear[] RemoteToys = RemoteToyGear.Defaults();
    public bool RemoteToyPhone = true;          // your remote: the phone in your hand while it's on
    public bool RemoteToyHands = true, RemoteToyShake = true;   // your toys buzzing: a hand goes to the strongest; your body trembles...
    public float RemoteToyShakeStrength = 1f;   // ...this hard

    // the belly / thighs are on with either their vanilla bones or their soft-bone option
    // ears: not grabbable for now (their setting kept - back on by setting this true); the tail is
    public const bool LooseGrabOn = false;

    public bool ZoneOn(ZoneKind kind) => kind switch {
        // (the belly isn't one of the zones any more)
        ZoneKind.Butt => Butt, ZoneKind.Breasts => Breasts, ZoneKind.Belly => false, ZoneKind.Thighs => Thighs || ThighJiggleBones,
        ZoneKind.Penis => Penis, ZoneKind.Skin or ZoneKind.Hand => UseHands, ZoneKind.Ears => Ears && LooseGrabOn, ZoneKind.Tail => Tail, ZoneKind.Hair => Hair, _ => Balls,
    };
}
