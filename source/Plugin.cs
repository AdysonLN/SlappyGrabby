using System.Collections.Generic;
using System.Linq;
using System;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Hooking;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace GrabbySlappy;

[Serializable]
public sealed class Settings : IPluginConfiguration {
    /// <summary>These, with another set of spots: to look at only (the rest is the same, not a copy).</summary>
    internal Settings WithSpots(DpsHole[] spots) { var s = (Settings)MemberwiseClone(); s.DpsHoles = spots; return s; }

    public int Version { get; set; } = 51;
    public bool Enabled = true;
    public bool InGpose = true, InDuty = false;   // also works in GPose / in duties (never in combat)
    public int Key = (int)VirtualKey.MENU;      // hold this to grab / slap (Alt to start)
    public int GroupKey = (int)VirtualKey.CONTROL; // hold this instead to grab / slap both cheeks or both breasts at once
    public int HandLockKey = (int)VirtualKey.L;                     // press: your hands stay where they hold (again: let go). 0 = not set
    public bool ChatMuted;                      // the plugin's own chat lines off (General tab: Turn off Slappy chat messages)
    public bool DebugLog;                       // logging on (/slappy debug, or the dev window) - off by default: nothing logged but errors
    public bool PerfLog;                        // (dev) the time each step takes, logged every few seconds
    public bool LegacyWasOn;                    // (legacy movement switched to standard while following - to put back)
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
    public Dictionary<string, int>? RpPoses;      // (RP props: how a cigarette, a joint are held)
    public float RpHead = 1, RpWears = 1;         // (a drink: how fast it goes to your head, how fast it wears off - 0: never)
    public bool RpTipsyBody = true, RpTipsyWalk = true;   // (drunk, high: the body shows it, the walk too)
    public float RpScreenDrunk = 1, RpScreenHigh = 1;     // (...and your own screen: how much)
    public bool RpScreen = true;                  // (...once a switch for both: read over into them as it loads)
    public int RpTab;                             // (the RP Props window: which tab)
    public Dictionary<string, bool> RpSections = new();   // (...which of its sections are open, by their names)
    public bool RpScreenCalm;                     // (...without anything on it moving about)
    public List<Plugin.RpKeptMix> RpMixes = new();        // (drinks of your own: mixed and kept)
    public bool RpShare = true;                   // (what you put down: your pairs may take it up)
    public bool RpBubble = true;                  // (the little bubble for what you hold: PropBubble.cs)
    public bool RpLoose = true;                                  // (the props' models with no character to them: RpWeapon.cs)
    public float RpBubbleScale = 1, RpBubbleOpacity = 1;
    public System.Numerics.Vector2 RpBubbleAt = new(-1, -1);      // (...where it was left; -1: not placed yet)
    public bool RpIce = true;                     // (a glass taken out that comes with ice: with it)
    public float RpLipAt;                         // (...and where in the lips: 0 their middle, 1 the left corner, -1 the right)
    public bool RpSmoke = true;                 // (RP props: smoke off a cigarette, blown out, a vape's - and a fizzy drink's bubbles: RpSmoke.cs)
    public int RpHolds;                        // (RP props: whose own places are the new ones - an old move on one of those would come on top)
    public float RpLife = 1;                    // (RP props: how much a hand that only holds one moves by itself, 0 to 2)
    public bool ShowPosePreview = true;         // (a sign's or a toy's hand lit itself, to move it by - HandleGhost.cs; off: a circle)
    public bool DrawInPicture = true;           // (all of ours that's drawn in the game's picture: previews, smoke, pours, the drunk screen - OverlayGate.cs)
    public System.Numerics.Vector3 HandPreviewColor = new(0.28f, 0.65f, 0.88f);      // (the preview's colour)
    public System.Numerics.Vector3 HandPreviewFarColor = new(0.95f, 0.24f, 0.2f);    // (...and out of your arm's reach)
    public bool MeshPick = true;               // pick parts on the body's real skin (circles only where it isn't known)
    public bool SurfaceSkin = true;            // (Dev) pick, land and keep out on the mesh's triangles rather than the skin's points
    public bool ArmRebuild = true;             // (the old arm's, like AvoidBody, ElbowFlip and ArmClearance below: nothing reads them. Kept, or the first save would take them out of people's files, for older versions too)
    public bool MeasuredSpots = true;          // (settings: Fit to each body) the breasts, butt, nipples, openings, shaft, tail and ears as APE measures them on the body (MeasuredBody.cs)
    public int DpsRestHands;                   // your free hands resting on who you're in a DPS with: 0 not, 1 hips, 2 thighs, 3 butt, 4 breasts (DpsRestHands.cs)
    public float PickDistance = 48f;           // how near the mouse a skin dot has to be to be picked (pixels)
    // grab with hands: your character reaches out with a hand (out of reach: the normal grab)
    public bool UseHands = true;
    public bool GrabApproach;
    public bool GposePuppet = true;       // (GPose: your GPose target grabs and kisses)
    public bool GposeWindowOpens = true;  // (GPose: its window opens on going in)
    public bool GrabObjects = true;   // (a hand on walls, tables, whatever's there: SurfaceHands.cs)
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
    public bool PhoneEyesByGame;                // (off - it crashed the game for some characters) the eyes aimed at the phone through the game's own look-at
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
    public int PlapSound;                       // DPS impact sound: which set (Plugin.PlapNames - the last: none)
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
    // (counted on your own game only - never sent)
    public bool StatsOn = true;                 // (counting your stats - off: nothing counted)
    public int StatSlapsGiven, StatSlapsTaken, StatHandsHeld, StatLeashesClipped, StatTimesLeashed, StatKissesGiven, StatKissesTaken;
    public int StatImpactsGiven, StatImpactsTaken;
    public int StatFilled, StatCame, StatClimaxes;   // (filled up by a pair; came yourself (shot); climaxes of any kind)
    public int StatSucksGiven, StatSucksTaken, StatUndressed, StatKills, StatDeaths, StatHugsGiven, StatHugsTaken, StatStrokesGiven, StatStrokesTaken;   // (DPS impacts - saved now and then, not on each one)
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
    public System.Numerics.Vector3 GrabTitsSpot;   // Grab Tits: where the left breast's hand lands (the skin's rest pose) - kept from a grab of yours taken over
    public System.Numerics.Vector3 GrabTitsSpotOff;
    public bool GrabTitsSpotSet;
    public int GrabTitsMode;
    public float GrabTitsSpeed = 1f;            // Grab Tits: how fast the hands go (1: as it comes)                    // Grab Tits (the DPS window's row): 0 cycle, 1 squeeze, 2 rotate, 3 pull, 4 bounce
    public bool PovHead;                        // POV (General tab): your head shrunk and moved down in first person - only on your screen
    public float PovHeadSink = 15f;             // ...moved down this far (cm)
    public float PovHeadSize = 1f;              // ...shrunk to this (% of its size)
    public bool RpSounds = true;                // props: a lighter, smoke breathed out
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
    public string ToysUrl = Plugin.DefaultToysUrl;   // ...its server's address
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
    public RemoteToyGear[] RemoteToys = Plugin.RemoteToyDefaults();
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

/// <summary>
/// Slappy &amp; Grabby: hold a key, then click a part of a character to slap it or hold the click to grab and pull it.
/// It springs back with a jiggle. Only you see it, unless sync is on (then players you paired with do too).
/// </summary>
public sealed partial class Plugin : IDalamudPlugin {
    [PluginService] public static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] public static ICommandManager Commands { get; private set; } = null!;
    [PluginService] public static IObjectTable Objects { get; private set; } = null!;
    [PluginService] public static IPluginLog RawLog { get; private set; } = null!;
    [PluginService] public static IChatGui Chat { get; private set; } = null!;
    public static readonly GatedLog Log = new(() => RawLog);
    /// <summary>Logging on (Settings.DebugLog) - off, the plugin logs nothing but errors.</summary>
    public static bool LoggingOn;
    /// <summary>Settings.ChatMuted - the plugin's own chat lines (what a command did, and so on) not printed.</summary>
    public static bool ChatQuiet;

    /// <summary>A line in chat from the plugin - unless they're turned off (General tab).</summary>
    internal static void Say(string text) { if(!ChatQuiet) Chat.Print(text); }
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IKeyState Keys { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] public static ISigScanner Scanner { get; private set; } = null!;
    [PluginService] public static IClientState Client { get; private set; } = null!;
    [PluginService] public static ICondition Conditions { get; private set; } = null!;
    [PluginService] public static IDataManager Data { get; private set; } = null!;
    [PluginService] public static ITargetManager Targets { get; private set; } = null!;
    [PluginService] public static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] public static INamePlateGui NamePlates { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;

    // every name it answers to (all open the settings)
    private static readonly string[] CommandNames = { "/slappy", "/grabby", "/slappygrabby", "/slappyandgrabby", "/slappy&grabby" };
    // the game's render call, after animation has posed the characters (the same place Customize+ edits bones)
    private const string RenderSignature = "E8 ?? ?? ?? ?? 48 81 C3 ?? ?? ?? ?? BF ?? ?? ?? ?? 33 ED";
    private delegate nint RenderDelegate(nint a1, nint a2, nint a3, int a4);

    // (yours - or, on the thread drawing the DPS window for a GPose actor, for just that while, theirs: GposeProfiles.cs.
    // Only that thread sees theirs - the bone update and everything else go on with yours)
    [ThreadStatic] private static Settings? configOverride;
    private Settings config { get => configOverride ?? mainConfig; set => configOverride = ReferenceEquals(value, mainConfig) ? null : value; }
    private Settings mainConfig = null!;   // (yours, always)
    /// <summary>The DPS speed - yours always (the heart's wheel, the slider), even while an actor's settings are being drawn.</summary>
    internal float DpsSpeedSet { get => mainConfig.DpsSpeed; set { mainConfig.DpsSpeed = Math.Clamp(value, 0f, 4f); Save(); } }
    private readonly WindowSystem windows = new("GrabbySlappy");
    private readonly WindowSystem devWindows = new("GrabbySlappyDev");   // (the dev window: stays with the game's UI hidden)
    internal readonly SettingsWindow settingsWindow;
    private readonly OptionsWindow optionsWindow;
    internal readonly Window tuningWindow;
    private Hook<RenderDelegate>? renderHook;
    private string hookProblem = string.Empty;

    public Plugin() {
        mainConfig = Interface.GetPluginConfig() as Settings ?? new Settings();
        LoadKnownCodes();
        LoadCounts();
        if(!mainConfig.PreserveEmotion) mainConfig.IdleFace = mainConfig.IdleFaceMouth = 0;
        // (a cigarette held reversed: up by the shoulder now by itself - what it was moved by before, dropped once)
        if(config.RpHolds < 1) {
            if(config.RpEdits != null) foreach(var key in new List<string>(config.RpEdits.Keys)) if(key.Contains(".4:")) config.RpEdits.Remove(key);
            config.RpHolds = 1;
        }
        // (no switches for these any more: a hand's own little motion, smoke and all - always, as they come)
        (config.RpLife, config.RpSmoke) = (1, true);
        // (once: a cigarette, a joint start out held Reversed - what was picked before that's let go of)
        if(config.RpHolds < 2) {
            config.RpPoses = null;
            config.RpLipAt = 0;
            config.RpHolds = 2;
        }
        // (the leash skins: no glow - any tuned with some had it put to 0, once)
        if(!config.LeashGlowCleared) {
            if(config.LeashSkinLooks != null) foreach(var look in config.LeashSkinLooks.Values) if(look != null) look.Glow = 0;
            config.LeashGlowCleared = true;
        }
        // (the cum's new defaults - its colour, how far, how scattered, rope thickness - put on once)
        if(config.CumDefaults < 1) {
            config.CumColor = new System.Numerics.Vector3(0xD1 / 255f, 0xD1 / 255f, 0xD1 / 255f);
            config.CumDistanceMin = 0.30f; config.CumDistanceMax = 1.0f;
            config.CumSpread = 0.75f;
            config.CumRopeThickMin = Math.Min(config.CumRopeThickMin, 1f); config.CumRopeThickMax = Math.Min(config.CumRopeThickMax, 1f);
            config.CumThickness = Math.Min(config.CumThickness, 2f);
            config.CumDefaults = 1;
        }
        // (the soft penis: toward the tummy 40 degrees now - put on once)
        if(config.PenisDefaults < 1) { config.PenisSwingUp = 40f; config.PenisDefaults = 1; }
        // (the bed / couch height measured a new way: its old adjustment no longer fits - back to none, once)
        if(config.PenisDefaults < 2) { config.CumSurfaceOffset = 0f; config.PenisDefaults = 2; }
        // (the tip's defaults - the drip's place, the shots' opening - put on once, unless they're set already)
        if(config.PenisDefaults < 3) {
            if(config.DripTipAlong == 0 && config.DripTipUp == 0 && config.DripTipSide == 0) { config.DripTipAlong = 1.5f; config.DripTipUp = -0.8f; config.DripTipSide = -0.2f; }
            if(config.CumTipAlong == 0 && config.CumTipUp == 0 && config.CumTipSide == 0) config.CumTipUp = 0.5f;
            config.PenisDefaults = 3;
        }
        // (the erect tip's default place - against its last bone - put on once, unless it's been picked)
        if(config.PenisDefaults < 4) {
            if(!config.PenisTipSet) { config.PenisTip = Settings.DefaultPenisTip; config.PenisTipSet = true; }
            config.PenisDefaults = 4;
        }
        // (dynamic penis and its physics: off to start with now - once)
        if(config.PenisDefaults < 5) { config.PenisRests = false; config.PenisPhysicsOn = false; config.PenisDefaults = 5; }
        // (the Climax UI's new defaults: 120% big, 80% solid - where they were never changed)
        if(config.PenisDefaults < 6) { if(MathF.Abs(config.HeartScale - 1f) < 0.001f) config.HeartScale = 1.2f; if(MathF.Abs(config.HeartOpacity - 1f) < 0.001f) config.HeartOpacity = 0.8f; config.PenisDefaults = 6; }
        // (the cum style's new default: ropes with droplets - once)
        if(config.PenisDefaults < 7) { config.CumDroplets = true; config.PenisDefaults = 7; }
        // (once: ropes with droplets, as splats - everyone's, whatever they had picked; theirs to change again after)
        if(config.PenisDefaults < 8) { config.CumDroplets = true; config.CumSplats = true; config.PenisDefaults = 8; }
        // (how much, to start from: twice what it was - for whoever never changed it; once)
        if(config.PenisDefaults < 9) { if(MathF.Abs(config.CumAmount - 1f) < 0.001f) config.CumAmount = 2f; config.PenisDefaults = 9; }
        // (the new hand loop - a real leash's, riveted, lined: made the size it should be, so the old loop's stretching
        // goes back to none, once)
        config.VanillaFollow = false;   // (its tick's gone: the plugin does the walking)
        config.SyncServer = config.SyncServer?.Trim() ?? string.Empty;
        if(config.SyncServer.Contains("sync.slappygrabby.top", StringComparison.OrdinalIgnoreCase)) config.SyncServer = string.Empty;
        syncEndpoint = draftEndpoint = SyncEndpoint.Parse(config.SyncServer);
        syncServerDraft = config.SyncServer;
        // (the mouth as it now comes: the jaw at 18, and the mouth's spot's way in as it's now set up - for whoever still
        // had them as they came before, once)
        if(!config.MouthDefaults2) {
            if(MathF.Abs(config.MouthJaw - 20f) < 0.01f) config.MouthJaw = 18f;
            if(config.DpsHoles is { Length: 3 } holes && holes[2] is { } mouth && System.Numerics.Vector3.Distance(mouth.Inside, new System.Numerics.Vector3(0.008f, 0.223f, 0.044f)) < 0.0005f &&
               System.Numerics.Vector3.Distance(mouth.Mid, new System.Numerics.Vector3(0f, -0.003f, -0.054f)) < 0.0005f) holes[2] = DpsDefault(2);
            config.MouthDefaults2 = true;
        }
        // (a spot's start is nudged now, not tipped or turned: whatever was tipped or turned, straight again - once)
        // (the pussy's and butthole's middle as they now come - for whoever still had them as they came before, once)
        if(!config.DpsDefaults3) {
            if(config.DpsHoles is { Length: 3 } spots) {
                if(spots[0] is { } p && MathF.Abs(p.MidAlong - 0.19f) < 0.001f && MathF.Abs(p.Mid.Z + 0.014f) < 0.0005f && p.StartBy == default) spots[0] = DpsDefault(0);
                if(spots[1] is { } b && MathF.Abs(b.MidAlong - 0.05f) < 0.001f && MathF.Abs(b.Mid.Z - 0.031f) < 0.0005f && b.StartBy == default) spots[1] = DpsDefault(1);
            }
            config.DpsDefaults3 = true;
        }
        // (the spots as they now come - and the test prop's offsets back to 0: where it sat is now where it comes - once)
        if(!config.DpsDefaults4) {
            config.DpsHoles = new DpsHole[] { DpsDefault(0), DpsDefault(1), DpsDefault(2) };
            config.DpsPropOffsets = null;
            config.DpsDefaults4 = true;
            config.DpsStartNudge = true;
        }
        if(!config.DpsStartNudge) {
            if(config.DpsHoles != null) foreach(var h in config.DpsHoles) if(h != null) { h.Tilt = 0; h.Turn = 0; }
            config.DpsStartNudge = true;
        }
        if(config.LeftHandKey == 0) config.LeftHandKey = 0x01;
        if(config.RightHandKey == 0) config.RightHandKey = 0x02;
        if(config.SlideKey == 0) config.SlideKey = 0x04;
        if(!config.ReachTo8) {
            if(config.MaxDistance < 8f) config.MaxDistance = 8f;
            config.ReachTo8 = true;
        }
        if(!config.LeashHandleV2) {
            config.LeashHandleThick = 1f; config.LeashHandleLength = 1f; config.LeashHandleWidth = 1f;
            config.LeashHandleV2 = true;
        }
        LoggingOn = config.DebugLog;
        ChatQuiet = config.ChatMuted;
        Log.Warning($"[NPC copy] Slappy & Grabby {typeof(Plugin).Assembly.GetName().Version} loaded (keep NPCs in view: {config.KeepNpcsInView})");
        // vanilla and soft-bone belly / thighs are one or the other
        if(config.RueBelly && config.Belly) { config.Belly = false; Save(); }
        if(config.ThighJiggleBones && config.Thighs) { config.Thighs = false; Save(); }
        // (a switch once: the two sliders at 0 are the same)
        if(!config.RpScreen) { config.RpScreen = true; config.RpScreenDrunk = config.RpScreenHigh = 0; Save(); }
        if(config.Version < 2) {
            // circles start hidden now
            config.ShowCircles = false;
            config.Version = 2;
            Save();
        }
        if(config.Version < 3) {
            // duties start off now
            config.InDuty = false;
            config.Version = 3;
            Save();
        }
        if(config.Version < 4) {
            // the penis fit starts from the measured thickness again
            config.PenisFit = 1f;
            config.Version = 4;
            Save();
        }
        if(config.Version < 5) {
            // the hand distance is now from the example grip (0 = as in it)
            config.HandDistance = 0;
            config.Version = 5;
            Save();
        }
        if(config.Version < 6) {
            // the butt grip's tuning became its default: the sliders start from it again
            config.ButtTune = new float[Settings.TuneLength];
            config.Version = 6;
            Save();
        }
        if(config.Version < 7) {
            // the butt grip's second tuning became its default too
            config.ButtTune = new float[Settings.TuneLength];
            config.Version = 7;
            Save();
        }
        if(config.Version < 8) {
            // hands touch the real skin now: 0 = just touching (an old "closer" would push them in)
            config.HandDistance = 0;
            config.Version = 8;
            Save();
        }
        if(config.Version < 9) {
            // the shoulder helps much less now
            config.ShoulderHelp = 0.12f;
            config.Version = 9;
            Save();
        }
        if(config.Version < 10) {
            // the thumb is the example's now: its tuning starts from there
            config.ThumbSpread = config.ThumbLift = config.ThumbTwist = config.ThumbHinge = 0;
            config.ThumbBaseBend = 20f;
            config.Version = 10;
            Save();
        }
        if(config.Version < 11) {
            config.PenisFit = 1f;   // (the wheel had pushed it to the top)
            config.Version = 11;
            Save();
        }
        if(config.Version < 12) {
            config.FlipHeightButt = -40f;   // (tuned in game)
            config.Version = 12;
            Save();
        }
        if(config.Version < 13) {
            config.WalkWithPair = true;     // (on by default now: walking together with pairs)
            config.Version = 13;
            Save();
        }
        if(config.Version < 14) {
            config.LetGoPast = 30f;         // (tuned in game)
            config.Version = 14;
            Save();
        }
        if(config.Version < 15) {
            // (the sync defaults, as set in game: connected, walking with pairs, slow-walking hand in hand, copies, keeping facing)
            config.SyncEnabled = true;
            config.FollowWhenLed = true;
            config.WalkWithPair = true;
            config.ClickMoveTest = false;
            config.WalkWhenHolding = true;
            config.PairCopies = true;
            config.MatchFacing = true;
            config.Version = 15;
            Save();
        }
        if(config.Version < 16) {
            // (walking hand in hand: tuned in game)
            config.LeadTrail = 0.05f;
            config.LeadStart = 0.4f;
            config.LeadSettle = 1f;
            config.LeadDrag = 0.08f;
            config.Version = 16;
            Save();
        }
        if(config.Version < 17) {
            // (the settings everyone gets - most of them only changeable in the dev window now)
            config.Enabled = true; config.InGpose = true; config.InDuty = false;
            config.Key = (int)VirtualKey.MENU; config.GroupKey = (int)VirtualKey.CONTROL;
            config.HandLockKey = (int)VirtualKey.L; config.UpDownMirrorKey = (int)VirtualKey.OEM_PERIOD;
            config.MeshPick = true; config.PickDistance = 48f; config.ShowCircles = false; config.UseHands = true;
            config.LeadByHand = true; config.KeepNpcsInView = true; config.NpcsThroughTeleports = true;
            config.Butt = config.Breasts = config.Belly = config.Thighs = config.Penis = config.Balls = true;
            config.RueBelly = false; config.ThighJiggleBones = false;
            config.Self = true; config.Others = true;
            config.Strength = 1f; config.PullLimit = 1f; config.Bounce = 1f;
            config.SyncEnabled = true; config.FollowWhenLed = true; config.WalkWithPair = true; config.WalkWhenHolding = true;
            config.LeadTrail = 0.05f; config.LeadStart = 0.4f; config.LeadSettle = 1f; config.LeadDrag = 0.08f;
            config.PairCopies = true; config.MatchFacing = true;
            config.MaxDistance = 8f; config.ClickTime = 0.18f;
            config.Version = 17;
            Save();
        }
        if(config.Version < 18) {
            // (in duties: off to start with - turned on by hand only)
            config.InDuty = false;
            config.Version = 18;
            Save();
        }
        if(config.Version < 19) {
            // (auto-pair with sync plugin pairs around you: on to start with)
            config.AutoPair = true;
            config.Version = 19;
            Save();
        }
        if(config.Version < 20) {
            // (the dev's selfie as it was before a bad suggestion: put back - its arm's length as it worked out then)
            config.PhoneCamToward = -0.109f; config.PhoneCamUp = 0.268f; config.PhoneCamSide = -0.032f;
            config.PhoneHoldUp = -0.043f;
            config.PhoneSelfieDown = 85f;
            config.PhoneSelfieLowFar = 1f;
            config.PhoneReach = 0.29f;
            config.Version = 20;
            Save();
        }
        if(config.Version < 21) {
            // (and once more for those who got 0.1.433's bad selfie suggestion: put back as it was)
            config.PhoneCamToward = -0.109f; config.PhoneCamUp = 0.268f; config.PhoneCamSide = -0.032f;
            config.PhoneHoldUp = -0.043f; config.PhoneHoldForward = 0.074f;
            config.PhoneSelfieDown = 85f;
            config.PhoneSelfieLowFar = 1f;
            config.PhoneReach = 0.29f;
            config.Version = 21;
            Save();
        }
        if(config.Version < 22) {
            // (the experimental flip camera: shelved - off)
            config.PhoneFlipCamera = false;
            config.Version = 22;
            Save();
        }
        if(config.Version < 23) {
            // (the phone's modes got their own settings each: all three start as the one set there was)
            config.PhoneMe = PhonePose.FromOld(config);
            config.PhoneSelfie = PhonePose.FromOld(config);
            config.PhoneBack = PhonePose.FromOld(config);
            config.Version = 23;
            Save();
        }
        if(config.Version < 24) {
            // (Back: held as in "Me" now - its own settings only where the camera is: out in front of your face, up / down)
            config.PhoneBack.BackOut = 0.35f;
            config.PhoneBack.HoldUp = 0;
            config.Version = 24;
            Save();
        }
        if(config.Version < 25) {
            // (walking over to someone out of your hands' reach: off unless turned on - Settings, under the keys)
            config.GrabApproach = false;
            config.Version = 25;
            Save();
        }
        if(config.Version < 26) {
            // (sounds heard up to 15 m by default now, 35 at most)
            config.SoundDistance = 15f;
            config.Version = 26;
            Save();
        }
        if(config.Version < 27) {
            // (the hand distance is a dev setting now - everyone starts from the fixed one it was locked at, not an old value)
            config.HandDistance = 0.001f;
            config.Version = 27;
            Save();
        }
        if(config.Version < 28) {
            // (the phone zoom's new defaults - only where the old ones were still as they came)
            if(MathF.Abs(config.PhoneFovLeast - 0.35f) < 1e-4f) config.PhoneFovLeast = 0.45f;
            if(MathF.Abs(config.PhoneFovMost - 1.2f) < 1e-4f) config.PhoneFovMost = 1.25f;
            config.Version = 28;
            Save();
        }
        if(config.Version < 29) {
            // (the phone's new defaults - only where the old ones were still as they came)
            static bool Was(float now, float old) => MathF.Abs(now - old) < 1e-4f;
            if(Was(config.PhoneFovLeast, 0.45f)) config.PhoneFovLeast = 0.4f;
            if(Was(config.PhoneFovMost, 1.25f)) config.PhoneFovMost = 0.78f;
            if(Was(config.PhoneCamUp, 0.171f)) config.PhoneCamUp = 0.297f;
            if(Was(config.PhoneSelfieUp, 80f)) config.PhoneSelfieUp = 74f;
            if(Was(config.PhoneSelfieDown, 69f)) config.PhoneSelfieDown = 60f;
            if(config.PhoneCaseColor is { } cc && Was(cc.X, 1f) && Was(cc.Y, 0.21363634f) && Was(cc.Z, 0.9642566f)) config.PhoneCaseColor = new(1f, 0.74545455f, 0.9884299f);
            var sp = config.PhoneSelfie;
            if(Was(sp.HoldUp, 0.081f)) sp.HoldUp = 0.053f;
            if(Was(sp.ArmStretch, 0.95f)) sp.ArmStretch = 0.9f;
            if(Was(sp.HandRoll, -100f)) sp.HandRoll = -180f;
            if(Was(sp.WristBack, 0.15f)) sp.WristBack = 0.182f;
            if(Was(sp.ElbowOut, 2f)) sp.ElbowOut = 5f;
            config.Version = 29;
            Save();
        }
        if(config.Version < 30) {
            // ("Others see": new - its defaults)
            config.PhoneSeen = PhonePose.SeenDefault();
            config.Version = 30;
            Save();
        }
        if(config.Version < 31) {
            // ("Others see": the arm less stretched by default - only where it was still as it came)
            if(MathF.Abs(config.PhoneSeen.ArmStretch - 0.76f) < 1e-4f) config.PhoneSeen.ArmStretch = 0.66f;
            config.Version = 31;
            Save();
        }
        if(config.Version < 32) {
            // (the penis grip's slant: less - more laid the fingers along it, no wrap)
            if(MathF.Abs(config.PenisGripTilt - 20f) < 1e-4f) config.PenisGripTilt = 15f;
            config.Version = 32;
            Save();
        }
        if(config.Version < 33) {
            // (keeping the arm out of the body: off - only the old arm did, nothing reads it now; steady elbows: off too)
            config.AvoidBody = false;
            config.SteadyElbows = false;
            config.Version = 33;
            Save();
        }
        if(config.Version < 34) {
            // (reaching / letting go: half again past your arm's length, not 30%)
            if(MathF.Abs(config.LetGoPast - 30f) < 1e-4f) config.LetGoPast = 50f;
            config.Version = 34;
            Save();
        }
        if(config.Version < 35) {
            // (the selfie / back camera straight down as tuned in game)
            if(MathF.Abs(config.PhoneCamHeight) < 1e-5f) config.PhoneCamHeight = -0.274f;
            config.Version = 35;
            Save();
        }
        if(config.Version < 36) {
            // (the close-up sounds a little further off than first set)
            if(MathF.Abs(config.MouthFar - 5f) < 0.01f) config.MouthFar = 7f;
            if(MathF.Abs(config.SndStrokeFar - 4f) < 0.01f) config.SndStrokeFar = 5f;
            if(MathF.Abs(config.SndTitsFar - 4f) < 0.01f) config.SndTitsFar = 5f;
            if(MathF.Abs(config.SndSquelchFar - 4f) < 0.01f) config.SndSquelchFar = 5f;
            if(MathF.Abs(config.SndThrobFar - 4f) < 0.01f) config.SndThrobFar = 5f;
            config.Version = 36;
            Save();
        }
        if(config.Version < 37) {
            // (the sounds' loudness and distances as tuned in game - where they're still as they first came)
            static void Was(ref float v, float old, float now) { if(MathF.Abs(v - old) < 0.01f) v = now; }
            Was(ref config.SndSquelchVolume, 0.5f, 0.3f); Was(ref config.SndThrobVolume, 0.5f, 0.8f); Was(ref config.SndHeartVolume, 0.6f, 1f);
            Was(ref config.PlapFar, 12f, 16f); Was(ref config.MoanFar, 10f, 13f); Was(ref config.MouthFar, 7f, 10f);
            Was(ref config.SndStrokeFar, 5f, 8f); Was(ref config.SndSquelchFar, 5f, 3f); Was(ref config.SndThrobFar, 5f, 10f);
            config.Version = 37;
            Save();
        }
        if(config.Version < 38) {
            PhonePose.Upgrade(config);
            if(config.SignPlaces.TryGetValue("middle", out var middle) && middle is {
                Dist: .145f, Side: .086f, Up: -.04f, Turn: -75, Tilt: -50, UpperTwist: -5, ForeTwist: -123 })
                config.SignPlaces["middle"] = SignDefault(5);
            config.Version = 38;
            Save();
        }
        if(config.Version < 39) {
            PhonePose.UpgradeTracking(config.PhoneSelfie);
            PhonePose.UpgradeTracking(config.PhoneSeen);
            config.Version = 39;
            Save();
        }
        if(config.Version < 40) {
            // (the selfie's shoulder: the collarbone went up to 43 degrees with the arm - the shoulder looked broken)
            PhonePose.UpgradeShoulder(config.PhoneSelfie);
            PhonePose.UpgradeShoulder(config.PhoneSeen);
            config.Version = 40;
            Save();
        }
        if(config.Version < 41) {
            // (the hand signs' placements made the defaults: saved edits that are just those, taken out)
            DropDefaultSignEdits(config);
            config.Version = 41;
            Save();
        }
        if(config.Version < 42) {
            // (the idle face gives way to an animation's own expression unless set not to: off for everyone to begin with)
            config.IdleFaceInEmotes = false;
            config.Version = 42;
            Save();
        }
        if(config.Version < 43) {
            // (the selfie's reach round each side: further, now the back turns with it - only where still as it came)
            if(config.PhoneSelfieLeft == 89f) config.PhoneSelfieLeft = 110f;
            if(config.PhoneSelfieRight == 42f) config.PhoneSelfieRight = 62f;
            config.Version = 43;
            Save();
        }
        if(config.Version < 44) {
            // (further still, now the hips turn too - only where still as it came)
            if(config.PhoneSelfieLeft == 110f) config.PhoneSelfieLeft = 150f;
            if(config.PhoneSelfieRight == 62f) config.PhoneSelfieRight = 110f;
            config.Version = 44;
            Save();
        }
        if(config.Version < 45) {
            // (the hips and back turn further: the phone goes right round behind you on its own side, nearly on the other)
            if(config.PhoneSelfieLeft == 150f) config.PhoneSelfieLeft = 190f;
            if(config.PhoneSelfieRight == 110f) config.PhoneSelfieRight = 170f;
            config.Version = 45;
            Save();
        }
        if(config.Version < 47) {
            // (the phone round behind you: the eyes go on to it where the head stops - still as it came: turned up)
            foreach(var pose in new[] { config.PhoneSelfie, config.PhoneSeen }) if(pose.EyesMost is 34 or 58) pose.EyesMost = 48;
            config.Version = 47;
            Save();
        }
        if(config.Version < 48) {
            // (the shot's shape: one of many now)
            config.PhoneShape = config.PhoneSquare ? "1:1" : config.PhonePortrait ? "9:16" : "16:9";
            config.Version = 48;
            Save();
        }
        if(config.Version < 50) {
            // (the hand previews, two of them now: both on for everyone to begin with - and once more since 0.1.1825, for those
            // whose were off from before: turned off after this, they stay off)
            config.ShowHandPreview = config.ShowPosePreview = true;
            config.Version = 50;
            Save();
        }
        if(config.Version < 51) {
            // (the mesh's surface, the rebuilt arm and the measured spots: what everyone has now - on once, for those who
            // had them saved as off while they were being built; turned off after this, they stay off)
            config.SurfaceSkin = config.ArmRebuild = config.MeasuredSpots = true;
            config.Version = 51;
            Save();
        }
        if(!ArmFewCores()) Log.Warning("[arm] APE's own number of cores kept");
        GiveAutoPrefsCodes();
        settingsWindow = new SettingsWindow(this);
        windows.AddWindow(settingsWindow);
        windows.AddWindow(pairPermissions = new PairPermissionsWindow(this));
        optionsWindow = new OptionsWindow(this);
        windows.AddWindow(optionsWindow);
        devWindow = new DevWindow(this);
        devWindows.AddWindow(devWindow);
        tuningWindow = new TuningWindow(this);
        windows.AddWindow(tuningWindow);
        leashWindow = new LeashWindow(this);
        windows.AddWindow(leashWindow);
        balloonWindow = new LeashWindow(this, true);
        windows.AddWindow(balloonWindow);
        carryWindow = new CarryWindow(this);
        windows.AddWindow(carryWindow);
        gposeWindow = new GposeWindow(this);
        windows.AddWindow(gposeWindow);
        holdHandsWindow = new HoldHandsWindow(this);
        windows.AddWindow(holdHandsWindow);
        dpsWindow = new DpsWindow(this);
        windows.AddWindow(dpsWindow);
        remoteToyWindow = new RemoteToyWindow(this);
        windows.AddWindow(remoteToyWindow);
        timelineWindow = new TimelineWindow(this);
        windows.AddWindow(timelineWindow);
        dpsDevWindow = new DpsDevWindow(this);
        windows.AddWindow(dpsDevWindow);
        dpsConfigWindow = new DpsConfigWindow(this);
        toyboxWindow = new ToyboxWindow(this);
        windows.AddWindow(toyboxWindow);
        windows.AddWindow(dpsConfigWindow);
        perfWindow = new PerfWindowView(this);
        devWindows.AddWindow(perfWindow);
        statsWindow = new StatsWindow(this);
        windows.AddWindow(statsWindow);
        cageWindow = new CageWindow(this);
        windows.AddWindow(cageWindow);
        dangleWindow = new DangleWindow(this);
        windows.AddWindow(dangleWindow);
        idleFaceWindow = new IdleFaceWindow(this);
        windows.AddWindow(idleFaceWindow);
        signsWindow = new SignsWindow(this);
        windows.AddWindow(signsWindow);
        windows.AddWindow(rpWindow = new RpPropsWindow(this));
        QuickBarStart();
        faceCaptureWindow = new FaceCaptureWindow(this);
        windows.AddWindow(faceCaptureWindow);
        handDemoWindow = new HandDemoWindow(this);
        windows.AddWindow(handDemoWindow);
        leashPickWindow = new LeashPickWindow(this);
        windows.AddWindow(leashPickWindow);
        introWindow = new IntroWindow(this);
        windows.AddWindow(introWindow);
        // Dalamud hides plugin drawing in GPose by default - and the grab / slap overlay is drawing, so keep it on there
        Interface.UiBuilder.DisableGposeUiHide = true;
        Interface.UiBuilder.DisableCutsceneUiHide = true;   // and in cutscenes
        Interface.UiBuilder.DisableUserUiHide = true;       // and with the game's UI hidden (the grabbing still works then)
        SharpFonts.Start(Interface.UiBuilder, Client.ClientLanguage);
        Interface.UiBuilder.Draw += OnDraw;
        Framework.Update += OnFrameworkUpdate;
        WarmUp();   // (all our code compiled ahead - Warm.cs)
        ActorAnimsListen();   // (your animation mods, as they're loaded - for an actor copying your animation, Actors.cs)
        PenumbraStartListen();
        Client.Logout += OnLogout;
        ContextMenu.OnMenuOpened += OnPairMenuOpened;
        Interface.UiBuilder.OpenMainUi += OpenSettings;
        Interface.UiBuilder.OpenConfigUi += OpenSettings;
        foreach(var name in CommandNames)
            Commands.AddHandler(name, new CommandInfo((_, args) => {
                var arg = args.Trim();
                // (the dev's tools: only for the dev's character)
                if(arg.Equals("floor", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) StartFloorProbe(); }
                else if(arg.Equals("tuning", StringComparison.OrdinalIgnoreCase)) { if(TuningAllowed()) tuningWindow.Toggle(); }
                else if(arg.Equals("freeze", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) ToggleFreezeTest(); }
                else if(arg.Equals("prop dev", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("prop dev ", StringComparison.OrdinalIgnoreCase)) LooseCommand(arg[8..].Trim());
                else if(arg.Equals("cumactors", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) SayCumActors(); }
                else if(arg.Equals("sticks", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) { collideShown = !collideShown; Chat.Print($"[Slappy & Grabby] the bodies' sticks {(collideShown ? "shown" : "hidden")}"); } }
                else if(arg.Equals("perf", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("perf ", StringComparison.OrdinalIgnoreCase)) PerfCommand(arg[4..].Trim());
                else if(arg.Equals("debug", StringComparison.OrdinalIgnoreCase)) {
                    // (anyone: logging on / off - for a bug we can't see ourselves)
                    config.DebugLog = !config.DebugLog;
                    LoggingOn = config.DebugLog;
                    Save();
                    Chat.Print($"[Slappy & Grabby] debug logging {(config.DebugLog ? "on - /slappy debug again to turn it off" : "off")}");
                }
                else if(arg.Equals("on", StringComparison.OrdinalIgnoreCase) || arg.Equals("off", StringComparison.OrdinalIgnoreCase) || arg.Equals("toggle", StringComparison.OrdinalIgnoreCase)) {
                    // (the whole plugin on or off - as the switch in its window)
                    var on = arg.Equals("toggle", StringComparison.OrdinalIgnoreCase) ? !config.Enabled : arg.Equals("on", StringComparison.OrdinalIgnoreCase);
                    if(config.Enabled != on) { config.Enabled = on; Save(); }
                    Chat.Print($"[Slappy & Grabby] {(on ? "on" : "off - /slappy on to turn it back on")}");
                }
                else if(arg.Equals("climax", StringComparison.OrdinalIgnoreCase)) HeartToggle();
                else if(arg.Equals("dps climax", StringComparison.OrdinalIgnoreCase)) ClimaxCommand();
                else if(arg.Equals("cum aim", StringComparison.OrdinalIgnoreCase) || arg.Equals("aim cum", StringComparison.OrdinalIgnoreCase)) CumAimCommand();
                else if(arg.Equals("group", StringComparison.OrdinalIgnoreCase)) CumGroupToggle();
                else if(arg.Equals("group clear", StringComparison.OrdinalIgnoreCase)) CumGroupClear();
                else if(arg.Equals("cum", StringComparison.OrdinalIgnoreCase)) {
                    // (the heart's Cum button)
                    if(SelfActor() is not { } meCum) Chat.Print("[Slappy & Grabby] not in the world right now");
                    else if(ClimaxOn) Chat.Print("[Slappy & Grabby] already coming");
                    else CumCommand();
                }
                else if(arg.Equals("test floor", StringComparison.OrdinalIgnoreCase)) FloorDebugToggle();
                else if(arg.Equals("test body", StringComparison.OrdinalIgnoreCase)) BodyViewToggle();
                else if(arg.Equals("test gpose", StringComparison.OrdinalIgnoreCase)) GposeSettingsDebug();
                else if(arg.StartsWith("test gape", StringComparison.OrdinalIgnoreCase)) {
                    var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) || arg.Contains("butt", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    if(SelfLalafell) Chat.Print("[Slappy & Grabby] can't now");
                    else { HoleGapeTest(hole); Chat.Print($"[Slappy & Grabby] your {(hole == 0 ? "pussy" : "anus")} is left open as if just used - it closes over about a minute"); }
                }
                else if(arg.Equals("test belly", StringComparison.OrdinalIgnoreCase) || arg.Equals("test fill", StringComparison.OrdinalIgnoreCase)) {
                    if(SelfLalafell) Chat.Print("[Slappy & Grabby] can't now");
                    else if(!config.BellyFills) Chat.Print("[Slappy & Grabby] \"Belly fills up\" is off (DPS window, Anus)");
                    else {
                        BellyFillAdd(); BellyFillAdd(); BellyFillAdd();   // (full)
                        holeFilled[1] = true;   // (the heart's Push out)
                        Chat.Print("[Slappy & Grabby] your belly's full - /slappy test pushout (or the heart's Push out) lets it out");
                    }
                }
                else if(arg.Equals("test pushout", StringComparison.OrdinalIgnoreCase) || arg.Equals("test push out", StringComparison.OrdinalIgnoreCase)) {
                    if(!FloodStart(1)) Chat.Print("[Slappy & Grabby] can't push out now - is your anus set up (Configure Holes)?");
                    else holeFilled[1] = false;
                }
                else if(arg.Equals("climax test", StringComparison.OrdinalIgnoreCase)) {
                    if(!ReceiverClimaxStart()) Chat.Print("[Slappy & Grabby] can't now");
                    else {
                        CaptureStart(ReceiverBuild + ReceiverPeak + ReceiverAfter + 1);
                        if(MeHasPenis) receiverShootAt = clock.Elapsed.TotalSeconds + ReceiverBuild;   // (shooting as it hits)
                    }
                }
                else if(arg.Equals("clean", StringComparison.OrdinalIgnoreCase) || arg.Equals("clean all", StringComparison.OrdinalIgnoreCase)) {
                    CleanUpCum();
                    Chat.Print("[Slappy & Grabby] all cleaned up");
                }
                else if(arg.StartsWith("penis", StringComparison.OrdinalIgnoreCase)) {
                    var value = arg.Length > 5 ? arg[5..].Trim().TrimEnd('%') : string.Empty;
                    if(!MeHasPenis) Chat.Print("[Slappy & Grabby] no penis on");
                    else if(PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] that one's a flaccid model - it only works on an erect one");
                    else if(!float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hard) || !float.IsFinite(hard))
                        Chat.Print("[Slappy & Grabby] /slappy penis 0-100 (0 soft, 100 hard)");
                    else { hard = Math.Clamp(hard, 0f, 100f); PenisSetHard(hard / 100f); Chat.Print($"[Slappy & Grabby] penis {hard:0}% hard"); }
                }
                else if(arg.Equals("soft", StringComparison.OrdinalIgnoreCase) || arg.Equals("hard", StringComparison.OrdinalIgnoreCase)) {
                    if(!MeHasPenis) Chat.Print("[Slappy & Grabby] no penis on");
                    else if(PenisModeOf(SelfActor()!.Address) == PenisFlaccid) Chat.Print("[Slappy & Grabby] that one's a flaccid model - it only works on an erect one");
                    else if(arg.Equals("soft", StringComparison.OrdinalIgnoreCase)) { PenisGoSoft(); Chat.Print("[Slappy & Grabby] soft - touching it (or /slappy hard) firms it up"); }
                    else { PenisGoHard(); Chat.Print("[Slappy & Grabby] hard"); }
                }
                else if(arg.Equals("clean me", StringComparison.OrdinalIgnoreCase)) {
                    CleanSelfCum();
                    Chat.Print("[Slappy & Grabby] cleaned you up - /slappy clean for everything around");
                }
                else if(arg.StartsWith("squirt", StringComparison.OrdinalIgnoreCase)) {
                    squirtLoop = arg.Contains("loop", StringComparison.OrdinalIgnoreCase);
                    if(!SquirtStart()) Chat.Print("[Slappy & Grabby] can't squirt now - is the pussy's hole set up (Configure Holes), and Cum on?");
                }
                else if(arg.StartsWith("milk", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("lactate", StringComparison.OrdinalIgnoreCase)) {
                    milkLoop = arg.Contains("loop", StringComparison.OrdinalIgnoreCase);
                    if(!MilkStart()) Chat.Print("[Slappy & Grabby] can't lactate now - is Cum on?");
                }
                else if(arg.Equals("fluids stop", StringComparison.OrdinalIgnoreCase)) FluidStop();
                else if(arg.StartsWith("flood", StringComparison.OrdinalIgnoreCase)) {
                    var hole = arg.Contains("anus", StringComparison.OrdinalIgnoreCase) || arg.Contains("ass", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    if(!FloodStart(hole, arg.Contains("extreme", StringComparison.OrdinalIgnoreCase))) Chat.Print($"[Slappy & Grabby] can't flood now - is the {(hole == 0 ? "pussy" : "anus")}'s hole set up (Configure Holes)?");
                }
                else if(arg.Equals("dev", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) devWindow.Toggle(); }
                else if(arg.StartsWith("devkey ", StringComparison.OrdinalIgnoreCase)) {
                    config.DevKey = arg[7..].Trim();
                    Save();
                    if(IsDev()) Chat.Print("[Slappy & Grabby] dev tools on (/slappy dev).");
                }
                else if(arg.Equals("stop", StringComparison.OrdinalIgnoreCase) || arg.Equals("letgo", StringComparison.OrdinalIgnoreCase) || arg.Equals("let go", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("let go all", StringComparison.OrdinalIgnoreCase) || arg.Equals("letgoall", StringComparison.OrdinalIgnoreCase)) {
                    LetGoOfEverything("/slappy " + arg.ToLowerInvariant());
                    PutPropsAway();
                    Say("[Slappy & Grabby] let go of everything - hands, leashes, walking with anyone.");
                }
                else if(arg.Equals("move", StringComparison.OrdinalIgnoreCase)) notesMoving = !notesMoving;
                else if(arg.Equals("dangle", StringComparison.OrdinalIgnoreCase)) dangleWindow.Toggle();
                else if(arg.Equals("faces", StringComparison.OrdinalIgnoreCase) || arg.Equals("face", StringComparison.OrdinalIgnoreCase)) idleFaceWindow.Toggle();
                else if(arg.Equals("signs", StringComparison.OrdinalIgnoreCase)) signsWindow.Toggle();
                else if(arg.Equals("props", StringComparison.OrdinalIgnoreCase)) rpWindow.Toggle();
                else if(arg.Equals("bar", StringComparison.OrdinalIgnoreCase)) QuickBarToggle();
                else if(arg.Equals("bar settings", StringComparison.OrdinalIgnoreCase)) quickBarWindow.OpenFor(-1);
                else if(arg.Equals("photo", StringComparison.OrdinalIgnoreCase)) { if(phoneUp) TakePhonePhoto(); else Say("[Slappy & Grabby] take the phone out first: /slappy phone."); }
                else if(arg.Equals("signs off", StringComparison.OrdinalIgnoreCase)) LowerSign();
                else if(arg.StartsWith("face ", StringComparison.OrdinalIgnoreCase) && !arg.Equals("face record", StringComparison.OrdinalIgnoreCase) &&
                        !arg.Equals("face capture", StringComparison.OrdinalIgnoreCase)) FaceByName(arg[5..].Trim());
                else if(arg.Equals("pose record", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("pose record ", StringComparison.OrdinalIgnoreCase)) { if(TuningAllowed()) PoseRecordCommand(arg[11..].Trim()); }
                else if(arg.Equals("step", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("step ", StringComparison.OrdinalIgnoreCase)) { if(TuningAllowed()) StepCommand(arg[4..].Trim()); }
                else if(arg.StartsWith("sign ", StringComparison.OrdinalIgnoreCase)) SignByName(arg[5..].Trim());
                else if(arg.StartsWith("pose ", StringComparison.OrdinalIgnoreCase)) SignByName(arg[5..].Trim());
                else if(arg.StartsWith("emote ", StringComparison.OrdinalIgnoreCase) && !arg.Equals("emote record", StringComparison.OrdinalIgnoreCase)) SignByName(arg[6..].Trim());
                else if(arg.Equals("emote record", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) EmoteRecordCommand(); }
                else if(arg.Equals("timeline", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) timelineWindow.Toggle(); }
                else if(arg.Equals("dps dev", StringComparison.OrdinalIgnoreCase)) dpsDevWindow.Toggle();
                else if(arg.Equals("capture", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) CaptureCommand(); }
                else if(arg.Equals("skeletons", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) SkeletonFinderCommand(); }
                else if(arg.Equals("face record", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) FaceRecordCommand(); }
                else if(arg.Equals("face capture", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) faceCaptureWindow.Toggle(); }
                else if(arg.Equals("hand demo", StringComparison.OrdinalIgnoreCase)) { if(IsDev()) handDemoWindow.Toggle(); }
                else if(arg.Equals("redress", StringComparison.OrdinalIgnoreCase) || arg.Equals("dress", StringComparison.OrdinalIgnoreCase)) RedressCommand();
                else if(arg.Equals("dress target", StringComparison.OrdinalIgnoreCase) || arg.Equals("redress target", StringComparison.OrdinalIgnoreCase)) RedressTargetCommand();
                else if(arg.StartsWith("toys ", StringComparison.OrdinalIgnoreCase) && ToysCommand(arg[5..].Trim())) { }
                else if(arg.Equals("remote", StringComparison.OrdinalIgnoreCase)) RemoteToyCommand(string.Empty);
                else if(arg.StartsWith("remote ", StringComparison.OrdinalIgnoreCase)) RemoteToyCommand(arg[7..].Trim());
                else if(DpsCommandText(arg)) { }
                else if(arg.Equals("fight", StringComparison.OrdinalIgnoreCase)) FightCommand(string.Empty);
                else if(arg.StartsWith("fight ", StringComparison.OrdinalIgnoreCase)) FightCommand(arg[6..].Trim());
                else if(arg.Equals("gpose", StringComparison.OrdinalIgnoreCase)) { dpsWindow.IsOpen = true; gposeDrawerOpen = true; }
                else if(arg.Equals("hold", StringComparison.OrdinalIgnoreCase) || arg.Equals("handhold", StringComparison.OrdinalIgnoreCase)) HoldCommand();
                else if(arg.Equals("yank", StringComparison.OrdinalIgnoreCase)) YankCommand();
                else if(arg.Equals("unleash", StringComparison.OrdinalIgnoreCase)) {
                    Say(SlipLeashes() ? "[Slappy & Grabby] slipped off the leash - it can't go back on you for 30 seconds." : "[Slappy & Grabby] you aren't on anyone's leash.");
                }
                else if(arg.Equals("leash", StringComparison.OrdinalIgnoreCase)) LeashCommand(null);
                else if(arg.StartsWith("leash ", StringComparison.OrdinalIgnoreCase)) LeashCommand(arg[6..].Trim());
                else if(arg.Equals("phone", StringComparison.OrdinalIgnoreCase)) PhoneCommand();
                else if(arg.Equals("cpose", StringComparison.OrdinalIgnoreCase)) ChangePose();
                else if(arg.Equals("carry", StringComparison.OrdinalIgnoreCase)) CarryCommand();
                else if(arg.Equals("tail", StringComparison.OrdinalIgnoreCase)) TailDragCommand();
                else if(arg.Equals("kiss", StringComparison.OrdinalIgnoreCase)) KissCommand();
                else if(arg.Equals("sync", StringComparison.OrdinalIgnoreCase) || arg.Equals("animsync", StringComparison.OrdinalIgnoreCase) || arg.Equals("animationsync", StringComparison.OrdinalIgnoreCase)) AnimSyncCommand();
                else if(arg.Equals("kiss target", StringComparison.OrdinalIgnoreCase)) KissTargetCommand();
                else if(arg.Equals("hug", StringComparison.OrdinalIgnoreCase) || arg.Equals("hug target", StringComparison.OrdinalIgnoreCase)) HugCommand();
                else if(arg.Equals("grabtits", StringComparison.OrdinalIgnoreCase) || arg.Equals("grab tits", StringComparison.OrdinalIgnoreCase)) ToggleGrabTits();
                else if(arg.Equals("balloon", StringComparison.OrdinalIgnoreCase)) BalloonCommand();
                else if(arg.Equals("carries", StringComparison.OrdinalIgnoreCase)) {
                    if(carries.Count > 0) carryWindow.Toggle();
                    else Say("[Slappy & Grabby] you aren't carrying anyone.");
                }
                else if(arg.Equals("leashes", StringComparison.OrdinalIgnoreCase)) {
                    if(leashLines.Count > 0) leashWindow.Toggle();
                    else Say("[Slappy & Grabby] nobody's on your leash.");
                }
                else if(arg.Equals("settings", StringComparison.OrdinalIgnoreCase) || arg.Equals("config", StringComparison.OrdinalIgnoreCase)) optionsWindow.IsOpen = true;
                else if(arg.Equals("intro", StringComparison.OrdinalIgnoreCase) || arg.Equals("introduction", StringComparison.OrdinalIgnoreCase)) introWindow.IsOpen = true;
                else if(arg.Length == 0) settingsWindow.Toggle();
                else Chat.Print("[Slappy & Grabby] /slappy - settings. /slappy leash [type] - a leash in your hands. /slappy leashes - who's on them. /slappy phone - the phone. /slappy cpose - the leash pose, or (holding hands / carrying) the next way of it. /slappy carry - pick your target up (a pair, or an NPC; up to 4), on them again: put down. /slappy carries - who you carry. /slappy tail - a hand takes your target's tail and, walking off, you drag them along by it (a pair, or an NPC; one at a time), on them again: let go. /slappy kiss target - a short kiss on your target (a pair is asked first). /slappy hug - your arms round your target (again: let go). /slappy balloon - your target goes on your retractable leash and floats above your hand like a balloon (again: back down; no target: everyone on your leash). /slappy sync (or animsync) - everyone in a DPS around you: their animations started over together. /slappy intro - the introduction again. /slappy gpose - the GPose window (your GPose target grabs and kisses; export the pose for Brio). /slappy handhold (or hold) - as the hold hands key on toggle: your target's hand taken, again on them: let go. /slappy yank - yank your leash. /slappy stop (or letgo) - let go of everything. /slappy unleash - slip off a pair's leash. /slappy move - drag the status notes where you want them. /slappy redress - back on, what the undress key took off. /slappy dangle - loose limbs on yourself. /slappy dress target - asks your target (a pair) to get dressed again. /slappy top <pussy | butthole | mouth> - DPS: yours into your target's (a pair); /slappy bot <...> - theirs into yours. /slappy dps - its settings (and, in GPose, who gives and receives). /slappy remote - the toy remote: buzz your target's toys (a pair is asked first) or set up your own; /slappy remote stop - your remote off. /slappy fight - invites your target (a pair) to a fight; /slappy fight leave - out of it. /slappy on / off / toggle - the whole plugin on or off. /slappy toys on / off - your toys (Intiface Central - the settings' Toys tab); /slappy toys stop - every toy stops at once, toys off. /slappy debug - logging for a bug report.");
            }) {
                HelpMessage = "Open Slappy & Grabby settings. /slappy on | off: the whole plugin. /slappy stop (or letgo): let go of everything. /slappy clean: wipe all the cum around away (clean me: just you). /slappy climax: the heart's buttons out (again: away). /slappy cum: climax now. /slappy soft | hard: your penis (/slappy penis 0-100: how hard). /slappy flood (extreme) (pussy | anus): let it out. /slappy unleash: slip off a pair's leash. /slappy move: drag the status notes where you want them.",
                ShowInHelp = name == CommandNames[0],
            });
        PresenceStart();
        CrashNote.Start(Interface.GetPluginConfigDirectory(), typeof(Plugin).Assembly.GetName().Version?.ToString() ?? string.Empty, line => Log.Warning(line));   // (before the first hook)
        if(CrashNote.Now?.ClosedDrawing == true) picture.TurnOff("the game closed while Slappy was drawing in it, or had just begun to.");
        try {
            var address = Scanner.ScanText(RenderSignature);
            HookRender(address);
        } catch(Exception ex) {
            hookProblem = "Couldn't hook into the game's rendering (a game update may have moved it). Grabbing is off.";
            Log.Error(ex, "Render hook failed.");
        }
        StartWalkHook();
        StartLookAtHook();
        StartIpc();
        NamePlates.OnNamePlateUpdate += HideHiddenNamePlates;
        NamePlates.OnPostDataUpdate += HideHiddenPlateNodes;
        AddonLifecycle.RegisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, new[] { "_TargetCursor", "_TargetCursorGround" }, TargetArrowPreDraw);
        frameLists = MakeFrameLists();   // (last: from here on the frame runs - CodeReady)
    }

    public void Dispose() {
        using var noted = CrashNote.Now?.During(CrashNote.Phase.Unload);
        warmStop = true;
        picture.TurnOff("it's being unloaded.");   // (the windows and the tick still run for a while: no graphics hooks made any more)
        perfOn = false;
        try { optionsWindow.FlushChanges(); (remoteToyWindow as RemoteToyWindow)?.FlushChanges(); } catch(Exception ex) { Log.Error(ex, "Saving pending settings failed."); }
        try { HoleSeeThroughOff(); } catch(Exception) { }
        try { lineUp = null; if(lineUpFrozen.Count > 0) LineUpRelease(); } catch(Exception) { }
        try { foreach(var who in weaponsHidden) if(ObjectAlive(who)) SetWeaponsShown(who, true); weaponsHidden.Clear(); } catch(Exception) { }
        try { faceRecord?.Dispose(); } catch(Exception) { }
        try { faceCapture?.Dispose(); } catch(Exception) { }
        faceRecord = null;
        objectsGoing = true;   // (unloading: our objects go at once, not queued for a bone update that won't come)
        // (each step on its own: one that fails doesn't leave a hook or a handler behind in code that's gone)
        void Step(Action step) { try { step(); } catch(Exception ex) { try { Log.Warning($"[unload] {ex.Message}"); } catch(Exception) { } } }
        Step(DisposeLoose);   // (while the game's thread still runs ours)
        Step(() => { if(!filesAhead.Stop(TimeSpan.FromSeconds(5))) Log.Warning("[props] still writing files"); });
        Step(UnhookRender);
        Step(() => nativeGhostWork?.Wait(TimeSpan.FromSeconds(5)));   // (none of ours left running in code that's gone)
        Step(() => nativeGhostHost?.Dispose());
        Step(RpDispose);
        Step(PovHeadBack);   // (your head, shrunk in first person: as it was)
        Step(() => ResetCharacterEffects(true));
        Step(RestoreDpsSpeed);
        Step(() => CloseConsentToasts(true));
        Step(CloseNoteToasts);
        Step(RemoveNoteBars);
        Step(StopIpc);
        Step(ActorAnimsUnlisten);   // (Penumbra's file loads: not into code that's gone)
        Step(PenumbraStartUnlisten);
        Step(() => PutPartsBack());   // (partial undressing: our temporary mod settings don't outlive us)
        Step(StopWalkHook);
        Step(StopLookAtHook);
        Step(() => PhoneCollision(false));
        Step(StopPhoneCameraHook);
        Step(StopFlipCameraHook);
        Step(StopPhoneSnap);
        Step(StopPhoneMouse);
        Step(() => Interface.UiBuilder.Draw -= OnDraw);
        Step(SharpFonts.Stop);
        Step(() => Framework.Update -= OnFrameworkUpdate);
        Step(() => ContextMenu.OnMenuOpened -= OnPairMenuOpened);
        Step(() => Client.Logout -= OnLogout);
        Step(RemoveServerInfoBar);
        Step(() => LockCameraZoom(false));   // (the camera's zoom as it was)
        Step(PutPhoneAway);
        Step(ReleaseFaces);
        Step(RemovePhoneLight);
        Step(() => { foreach(var name in CommandNames) Commands.RemoveHandler(name); });
        Step(() => Interface.UiBuilder.OpenMainUi -= OpenSettings);
        Step(() => Interface.UiBuilder.OpenConfigUi -= OpenSettings);
        Step(() => SaveStats(true));
        Step(RestoreLegacyMovement);
        Step(RestoreWalkToggle);   // (your walk / run as it was)
        Step(DisposeFreezeTest);
        Step(() => NamePlates.OnNamePlateUpdate -= HideHiddenNamePlates);
        Step(() => NamePlates.OnPostDataUpdate -= HideHiddenPlateNodes);
        Step(() => AddonLifecycle.UnregisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, new[] { "_TargetCursor", "_TargetCursorGround" }, TargetArrowPreDraw));
        Step(() => { if(targetCircleWas == true) GameConfig.UiControl.Set("TargetCircleType", 1u); });
        Step(() => HideTargetArrow(false));
        Step(StopSync);
        Step(ShutdownToys);
        Step(() => ShowLeader(0, null, default));   // (the one leading you: drawn where they are again)
        Step(StopLead);
        Step(BringBackFloatedOff);
        Step(StopSounds);
        Step(ActorsRemoveAll);   // (actors: their collections, Customize+ profiles and Glamourer state with them)
        Step(RemoveAllLeashActors);
        Step(LooseBodiesGone);
        objectsGoing = true;   // (the bone update's off now: anything still waiting goes at once)
        Step(DeleteQueuedObjects);
        Step(() => { SequenceStop(); CaptureStop(); if(TimelinePausedNow) TimelinePause(false); });   // (an animation held on the timeline: played on)
        Step(() => windows.RemoveAllWindows());
        Step(() => devWindows.RemoveAllWindows());
        Step(CrashNote.Stop);   // (last: it tells how far unloading got)
    }

    private void OpenSettings() => settingsWindow.IsOpen = true;
    internal void Save() {
        ipcSettingsTouched = true;   // (IPC: whether they're other than they were, told - IpcGpose.cs)
        var from = System.Diagnostics.Stopwatch.GetTimestamp();
        try { SaveNow(); } finally { savedMs += System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds; }
    }

    private void SaveNow() {
        // (in GPose: your DPS settings as they were before it saved - what's changed there is GPose's only)
        if(gposeMineBefore != null) {
            var copy = CopyOfMySettings();
            GposeMineRestore(copy);
            Interface.SavePluginConfig(copy);
            WriteSyncFile();   // (pairs and what they may do aren't GPose's: kept now - the game may be closed from here)
            return;
        }
        Interface.SavePluginConfig(mainConfig); WriteSyncFile();
    }

    // ---------------------------------------------------------------- the frame, part by part

    /// <summary>What we do in a frame, in order (FrameSteps.cs: each on its own). Its order is held by tests/FrameSteps/order.txt.</summary>
    private sealed record FrameLists(FrameSteps Tick, FrameSteps Skins, FrameSteps Bones, FrameSteps Drawn, FrameSteps UiFirst, FrameSteps UiTurnOff, FrameSteps UiOff, FrameSteps UiOn, FrameSteps UiLast) {
        internal readonly FrameSteps[] All = { Tick, Skins, Bones, Drawn, UiFirst, UiTurnOff, UiOff, UiOn, UiLast };

        /// <summary>The parts of the bone update left out for now after failing again and again. Empty: none.</summary>
        internal string Resting => Skins.Resting.Length + Bones.Resting.Length == 0 ? string.Empty : string.Join(", ", Skins.Resting.Concat(Bones.Resting));
    }
    // (made last of all by the constructor: there, the plugin's whole - CodeReady, Warm.cs)
    private volatile FrameLists? frameLists;
    private const string HandsStep = "hands";

    /// <summary>Hands can be posed: we're on the bone update, and their part of it isn't left out for now.</summary>
    private bool HandsRunning => renderHook != null && frameLists?.Bones.Rests(HandsStep) == false;

    private FrameLists MakeFrameLists() {
        var clear = ClearScoped;
        Action<string, Action> timed = RunStep;
        Action<string, Exception> say = (line, ex) => Log.Error(ex, $"Slappy & Grabby: {line}.");
        FrameSteps List(CrashNote.Phase phase, bool rests, params FrameSteps.Step[] steps) => new(phase, rests, clear, timed, say, null, steps);
        return new FrameLists(
            // (before the game's own update)
            Tick: List(CrashNote.Phase.Tick, false,
                new("stand-in kinds", StandInKindsBack),     // (first: before the game's own update - LeashActor.cs)
                new("loose models", UpdateLoose),            // (the props' models: RpWeapon.cs)
                new("phone mouse", EnsurePhoneMouse),        // (the selfie's right mouse button kept from the game: put on from the window's own thread)
                new("fight keys", FightKeysTick),            // (a fight's keys: read, and kept from the game, before it reads them)
                new("photo key", PhotoKeyTick),              // (the phone out: Space held - PhoneSnap.cs)
                new("combo keys", ComboKeysTick),            // (a key combo held: its key kept from the game - KeyCombos.cs)
                new("bone updates a frame", CheckBoneUpdatesPerFrame),
                new("ipc changes", IpcGposeTick),
                new("ask sync plugins", AskSyncPlugins, ForgetSyncPlugins)),
            Skins: List(CrashNote.Phase.Bones, true,
                new FrameSteps.Step("tidy skins", TidySkins)),
            // (the bone update, before the game's own part. "trace: ..." only do something while one's written to the log)
            Bones: List(CrashNote.Phase.Bones, true,
                new("emote record", EmoteRecordFrame),
                new("timeline record", TimelineRecordFrame),
                new("face record", FaceRecordFrame),
                new("weapons", WeaponsNote),                 // (first: how each sits where the game's put it)
                new("trace: start", () => { LegTrace("start"); HeadTrace("start"); }),
                new("hair start", HairStart),                // (first: the hair as the game left it)
                new("test copy", LayTestClone),
                new("actors", LayActors),
                new("trace: lay", () => HeadTrace("lay")),
                new("balloon", ApplyBalloons),               // (first: everything after poses the body where it's drawn)
                new("lineup: bodies", () => { LineUpRender(); SceneAlignRender(); IpcAlignRender(); }),
                new("dangle: penis", () => ApplyDangle(true)),
                new("physics", StepAndApply),
                new("trace: physics", () => { LegTrace("physics"); HeadTrace("physics"); }),
                new("crouch before hands", CrouchBeforeHands),
                new("tipsy", TipsyBodies),
                new("trace: crouch-first", () => HeadTrace("crouch-first")),
                new("free elbows", SwingFreeElbows),         // (before the hands: whatever poses an arm starts from it - FreeElbow.cs)
                // (the test toy in your hands: placed first - the hands hold it where it is this frame)
                new("dps prop in hand", () => { if(DpsPropInHands) ApplyDpsProp(); }),
                // (before the hands: a hand on a soft shaft holds it where it hangs)
                new("soft", () => { ApplyPenisSoft(); using(Time("soft: aimed shafts")) ApplyCumAimShafts(); }),
                new("holds gone", DropGoneHolds),
                new("hand preview", DrawHandPreviewRender),
                new("lean ghost", LeanGhost),
                new("hands before", ForgetHandsPosed),       // (each frame, also while the hands themselves are left out)
                new("pose record", () => PoseRecorder.Now?.Before()),
                new(HandsStep, ApplyHands),
                new("trace: hands", () => { LegTrace("hands"); HeadTrace("hands"); }),
                new("leash", ApplyLeashes),
                new("fight: pose", ApplyFight),
                new("trace: leash+fight", () => { LegTrace("leash+fight"); HeadTrace("leash+fight"); }),
                new("carry: pose", ApplyCarry),
                new("carried weapons", HideCarriedWeapons),
                new("trace: carry", () => { LegTrace("carry"); HeadTrace("carry"); }),
                new("kiss: pose", ApplyKiss),
                new("pet", ApplyPet),
                new("trace: kiss", () => { LegTrace("kiss"); HeadTrace("pet"); }),
                new("dangle", () => ApplyDangle(false)),
                new("limits", ApplyJointLimits),
                new("tipsy late", TipsyLate),
                new("trace: dangle+limits", () => HeadTrace("dangle+limits")),
                new("dps: pose", ApplyDps),
                new("dps prop", ApplyDpsProp),
                new("remote toys: pose", ApplyRemoteToys),
                new("toybox: pose", ApplyToybox),
                new("rp props: pose", ApplyRpProps),
                new("free elbows seen", SeeFreeElbows),
                new("trace: dps", () => HeadTrace("dps")),
                new("belly", ApplyBellyFill),
                new("jiggle", () => { ApplyJiggle(); jiggledFrame = renderFrame; }),
                new("remote clamps", ApplyRemoteClamps),
                new("pat kicks", ApplyPatKicks),
                new("trace: jiggle", () => HeadTrace("jiggle")),
                // Finish this frame's body motion and shaft lift before sampling any
                // attachments. Both hands see the same final pose, including pulses.
                new("climax pose", () => { ApplyReceiverClimax(); LiftHeldShafts(); PoseClimaxShafts(); }),
                new("finger follow", ApplyFingerFollow),
                new("stroke grips", FollowStrokeGrips),
                new("leash: tied", TieLeashes),              // (last: the hands and collars as they've ended up)
                new("trace: finger-follow", () => HeadTrace("finger-follow")),
                new("expression capture", ExpressionCaptureNow),   // (dev: your face as posed, taken before ours goes on it)
                new("face capture", FaceCaptureFrame),       // (dev: /slappy face capture - the game's expressions, one after another, named)
                new("faces", ApplyFaceMoods),
                new("hair", HairEnd),                        // (the heads as posed: their hair hung from them)
                new("trace: faces", () => HeadTrace("faces")),
                new("mouth", ApplyMouths),
                new("throats", RpThroats),
                new("holes", ApplyHoles),
                new("clits", ApplyClits),
                new("trace: mouth", () => HeadTrace("mouth")),
                new("drip test", ApplyDripTest),
                new("fluids", ApplyFluidTest),
                new("climax: shots", ApplyClimax),
                new("flood", ApplyFlood),
                new("string drip", ApplyStringDrip),
                new("drool", ApplyDrool),
                new("pull out", ApplyPullOut),
                new("drip pools", TidyDripPools),
                new("kept cum: bodies", ApplyKeptCum),
                new("cum eyes", ApplyCumEyes),
                new("climax capture", CaptureFrame),
                new("sound demo: frame", SoundDemoTick),
                new("trace: climax", () => HeadTrace("climax")),
                new("gpose export", GposeExportFrame),
                new("snap watch", WatchSnaps),
                new("trace: legs", () => LegTrace("dps")),
                new("frozen facing", HoldFrozenFacing),
                new("held facing", HoldHeldFacing),
                new("trace: facing", () => HeadTrace("facing")),
                new("weapons follow", WeaponsFollow),        // (last: the hands, the back, the hips as they've ended up)
                new("head watch", () => HeadWatchEnd(frozenStartsNow, frozenAfterOthersNow)),   // (debug logging on: the head shaking while sucking - HeadWatch.cs)
                new("finger watch", WatchFingers),
                new("loose models unposed", LooseUnposed),   // (what nobody's put anywhere this frame: not seen - RpWeapon.cs)
                new("first person head", ApplyPovHead),      // (a test: your head shrunk in first person - last, after everything that poses it)
                new("fluid spots", FluidRecordPre)),         // (the liquids' spots: Customize+ measured against the body as we leave it)
            // (after the game's own part: the faces and mouths as drawn - Customize+ and all - before anything's taken away)
            Drawn: List(CrashNote.Phase.Bones, false,
                new("faces as drawn", RecordFacesDrawn, ForgetFacesDrawn),
                new("prop hands as drawn", () => { RecordRpHeads(); RecordRpHands(); }),
                new("handle ghost", RecordHandleGhost, DropHandleGhost),
                new("shafts as drawn", RecordShaftsDrawn, softDrawnNow.Clear),
                new("pose record as drawn", () => PoseRecorder.Now?.Drawn()),
                // (the copies / stand-ins let go of: taken away only now - after every plugin's done with this frame's bones.
                // Taken away from the UI before, Customize+ still had them in its list for this frame and read the gone one's
                // skeleton: the game crashed)
                new("deleting objects", DeleteQueuedObjects)),
            UiFirst: List(CrashNote.Phase.Ui, false,
                new("frame start", FrameStart),
                new("server info bar", UpdateServerInfoBar),
                new("toys", UpdateToys, StopToys),   // (on or off: toys off with the plugin)
                new("measured bodies", UpdateMeasured, MeasuredDrop),   // (off: let go of; before anything that asks for one)
                new("status notes", UpdateStatusNotes, () => { CloseNoteToasts(); RemoveNoteBars(); })),
            UiTurnOff: List(CrashNote.Phase.Ui, false,
                new("reset character effects", () => ResetCharacterEffects(false)),
                new("turn off", TurnOffEverything),
                new("restore DPS speed", RestoreDpsSpeed)),
            UiOff: List(CrashNote.Phase.Ui, false,
                new FrameSteps.Step("sync while off", () => { if((DateTime.UtcNow - offAt).TotalSeconds < 1.5) UpdateSync(); else if(sync != null) StopSync(); })),   // (the let go sent first)
            UiOn: List(CrashNote.Phase.Ui, false,
                new("freeze test", UpdateFreezeTest),
                new("floor probe", UpdateFloorProbe),
                new("sync", UpdateSync),
                new("code trust", UpdateTrust),
                new("hand consent", UpdateHandConsent),
                new("pair emotes", UpdateDuo),
                new("animation sync", UpdateAnimSync),
                new("leash consent", UpdateLeashConsent),
                new("balloons off", DespawnFloatedOff),
                new("lead", () => {
                    heldWriting = true;
                    try { UpdateLead(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime); }
                    finally { heldWriting = false; }
                }),
                new("tidy held", TidyHeld),
                new("floor to copies", CopyFloorToCopies),
                new("being led", UpdateBeingLed),
                new("let go key", UpdateLetGoKey),
                new("undress", () => { UpdateUndressKey(); UpdateUndressConsent(); }),
                new("fight", UpdateFight),
                new("lineup", UpdateLineUp),
                new("dps", UpdateDps),
                new("remote toys", UpdateRemoteToys, () => { toyRuns = Array.Empty<ToyRun>(); remoteToyFelt = 0f; }),
                new("oral", UpdateOral),
                new("tits hands", () => { UpdateTitsCleavage(); UpdateTitsHands(); UpdateTitsCome(); UpdateGrabTits(); UpdateGrabTitsEveryone(); UpdateMilkKey(); }),
                new("group", UpdateCumGroup),
                new("collide", UpdateCollideBodies),
                new("hole fit", UpdateHoleFits),
                new("dps rates", UpdateRates),
                new("hand dps", UpdateHandDps),
                new("gpose settings", UpdateGposeProfiles),
                new("climax", UpdateClimax),
                new("kept cum", UpdateKeptOwners),
                new("timeline partner", UpdateTimelinePartner),
                new("timeline sequence", UpdateSequence),
                new("solo climax", UpdateSoloSeq),
                new("dps speed", UpdateDpsSpeed, () => animPacing = []),   // (it failed: nobody told that their speed's ours - Anim.Paced)
                new("receiver shoot", UpdateReceiverShoot),
                new("carry", UpdateCarry),
                new("tail drag", UpdateTailDrag),
                new("kiss", UpdateKiss),
                new("hug", UpdateHug),
                new("dps rest hands", UpdateDpsRest),
                new("crouch", UpdateCrouch),
                new("tits crouch", UpdateTitsCrouch),
                new("command keys", UpdateCommandKeys),
                new("touch", UpdateTouchRefused),
                new("hold hands key", UpdateHoldHandsKey),
                // (it failed: nothing of a moment ago goes on steering you / holding your keys)
                new("walk with pair", UpdateWalkWithPair, () => { walkTarget = null; walkFacing = float.NaN; leashedByPair = false; onPairLeash = false; carriedLocked = false; }),
                new("first person camera", TurnFirstPersonCamera),
                new("watching pairs", UpdateWatchers),
                new("target circle", UpdateTargetCircle),
                new("C+ undo (draw)", UndoDeltas),
                new("refresh hands", () => { DropGoneHolds(); RefreshHands(); }),
                new("arm body", UpdateArmBody),
                new("leash reach", UpdateLeashReach),
                new("leash window", UpdateLeashWindow),
                new("rope grounds", UpdateRopeGrounds),
                new("moans", UpdateMoans),
                new("mouth sounds", UpdateMouthSounds),
                new("sound demo", SoundDemoBeat),
                new("sounds", UpdateSounds),
                new("leash actors", UpdateLeashActors),
                new("render order", KeepRenderOrder),
                new("phone", UpdatePhone),
                new("toybox", UpdateToybox),
                new("rp props", () => { UpdateRpPairs(); UpdateRpProps(); UpdateLeans(); UpdateTipsy(); }, () => { RpClear(); leans.Clear(); tipsies.Clear(); }),
                new("sign handles", () => { BeginHandles(); DrawSignGizmos(); DrawDpsHandGizmos(); DrawHandDemoWall(); DrawToyGizmos(); DrawRpHandles(); DrawLegHandles(); LightHoldElbow(); EndHandles(); }),
                new("prop bubbles", DrawPropBubbles, () => bubbles.Clear()),
                new("face pose export", UpdateFacePoseExport),
                new("interaction", () => { selfTargeting = Targets.Target != null || Targets.SoftTarget != null; if(fightMe.Down || UpdateDroolPick() || signGizmoBusy) return; if(!UpdateDpsPick() && !UpdatePenisTipPick() && !UpdateFluidPick() && !UpdateLipsPick() && !UpdateCumAim() && !UpdateNippleSpot() && !UpdateMinionSpot() && !UpdateLeashSpot() && !UpdateLeashClick() && !UpdateYankClick()) UpdateInteractionAs(); }, EndGrab),
                new("zoom lock", UpdateZoomLock),
                new("hand debug", DrawHandDebug),
                new("draw skin dots", DrawSkin)),
            UiLast: List(CrashNote.Phase.Ui, false,
                // (the game's UI hidden: our windows hidden with it - the grabbing on bodies goes on; open again with the UI)
                new("windows", () => { if(!GameGui.GameUiHidden) windows.Draw(); }),
                new("quick bar", DrawQuickBar),   // (after the windows: something dragged from one is let go on it)
                new("dev windows", devWindows.Draw),
                new("perf test", () => { if(perfTestAt >= 0) DrawPerfTest(); }),
                new("consent notifications", () => CloseConsentToasts()),
                new("phone screen", DrawPhoneScreen, PutPhoneAway)));
    }

    private void RunStep(string name, Action step) {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        try { using(Time(name)) step(); }
        finally { SlowStep(name, start); }
    }

    /// <summary>What's set on a thread while someone else's hands or settings are worked on: nobody's (one that threw may have left it).</summary>
    private static unsafe void ClearScoped() {
        configOverride = null;
        handsScoped = null;
        selfScoped = null;
        handPreviewPose = null;
        previewStance = null;
    }

    /// <summary>/slappy step fail [name] [seconds] (dev): that part of the frame throws for so long - the others go on, and it comes back.</summary>
    private void StepCommand(string arg) {
        const string say = "[Slappy & Grabby] ";
        if(frameLists is not { } lists) return;
        if(!arg.StartsWith("fail ", StringComparison.OrdinalIgnoreCase)) { Chat.Print($"{say}/slappy step fail <name> [seconds]. The names: {string.Join(", ", lists.All.SelectMany(l => l.Names))}"); return; }
        var name = arg[5..].Trim();
        var seconds = 5;
        if(name.LastIndexOf(' ') is > 0 and var at && int.TryParse(name[(at + 1)..], out var given)) (name, seconds) = (name[..at].Trim(), Math.Clamp(given, 1, 300));
        Chat.Print(say + (lists.All.Any(l => l.Fail(name, seconds * 1000L)) ? $"'{name}' fails for {seconds} s." : $"no step '{name}' (/slappy step: their names)."));
    }

    /// <summary>Debug logging on: a part of the frame that held the game up (a hitch) named in the log.</summary>
    private void SlowStep(string name, long start) {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if(ms > slowest.Ms) slowest = (name, ms);
        if(LoggingOn && ms >= SlowStepMs) Log.Warning($"[hitch] '{name}' took {ms:0} ms");
    }
    private const double SlowStepMs = 40;

    // (a freeze, with the logging on: how long, and what of it was code compiled, memory cleaned, settings written)
    private const double FreezeMs = 100;   // (as Dalamud counts one)
    private (string Name, double Ms) slowest;
    private double savedMs;   // (writing the settings, this frame)
    private static (long At, TimeSpan Jit, TimeSpan Pause) FreezeWatch() =>
        (System.Diagnostics.Stopwatch.GetTimestamp(), System.Runtime.JitInfo.GetCompilationTime(currentThread: true), GC.GetTotalPauseDuration());

    private void SayFreeze(string what, (long At, TimeSpan Jit, TimeSpan Pause) from) {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(from.At).TotalMilliseconds;
        if(!LoggingOn || ms < FreezeMs) return;
        var now = FreezeWatch();
        Log.Warning(FormattableString.Invariant($"[freeze] {what} took {ms:0} ms: compiling {(now.Jit - from.Jit).TotalMilliseconds:0}, garbage {(now.Pause - from.Pause).TotalMilliseconds:0}, saving settings {savedMs:0}{(slowest.Name != null ? $"; most of it '{slowest.Name}' {slowest.Ms:0}" : "")} (code ready: {warmNote})"));
    }

    private DateTime offAt;   // (when the plugin was turned off - default while it's on)

    /// <summary>The plugin turned off: everything stops as STOP ALL does - hugs, the phone, a fight too.</summary>
    private void LowerSign() {
        duoState = null;
        characterSign = characterSign with { Kind = Gesture.None, Height = 0, Width = 0, Reach = 0, Tilt = 0 };
    }

    private void ResetCharacterEffects(bool sessionEnding) {
        var oldFace = mainConfig.IdleFace;
        ClearCharacterSelections(sessionEnding);
        if(signEditDirty) EndSignDrag();
        else if(mainConfig.IdleFace != oldFace) Save();
    }

    private void ClearCharacterSelections(bool sessionEnding) {
        signGizmoBusy = false;
        signGizmoDrag = -1;
        droolPick = null;
        if(sessionEnding || !mainConfig.PreserveSign) LowerSign();
        if(!mainConfig.PreserveEmotion) mainConfig.IdleFace = mainConfig.IdleFaceMouth = 0;
    }

    private void TurnOffEverything() {
        LetGoOfEverything("plugin turned off");
        try { StopToys(); } catch(Exception) { }
        try { PutToysAway(); } catch(Exception) { }
        try { RpClear(); } catch(Exception) { }
        try { HugRelease(); } catch(Exception) { }
        try { RemoteStop(null); } catch(Exception) { }
        void Try(Action step) { try { step(); } catch(Exception ex) { Log.Warning($"[off] {ex.Message}"); } }
        Try(PutPhoneAway);
        Try(ReleaseFaces);
        Try(() => { fightMe.Down = false; FightEnd(string.Empty); });   // (knocked out too: nothing gets you up while it's off)
        partialSelf = null; partialLookups.Clear();   // (partial undressing: nothing looked up comes off later)
        // (what's otherwise given back bit by bit, every frame - with the plugin off none of those steps run: all of it now)
        Try(LetGoAllHeld);   // (first: while someone's held, where they're put isn't taken)
        Try(EndLed);
        Try(BringBackFloatedOff);
        Try(() => ShowLeader(0, null, default));
        Try(EndLeaderCopy);
        carriedByOwner = 0;
        carriedLocked = leashedByPair = onPairLeash = false;
        walkTarget = null;
        walkFacing = float.NaN;
        followingPair = softJump = false;
        followedOwner = 0;
        gameFollowStopFrames = 0;
        Try(RestoreWalkToggle);
        Try(RestoreLegacyMovement);
        Try(() => LockCameraZoom(false));
        Try(() => { if(targetCircleWas == true) GameConfig.UiControl.Set("TargetCircleType", 1u); targetCircleWas = null; });
        Try(() => HideTargetArrow(false));
        crouchWheelWanted = false;
        carryNow = Array.Empty<CarryPair>(); carryEase.Clear();
        Try(HideCarriedWeapons);   // (nobody carried now: their weapons shown again)
        Try(SequenceStop);
        heartCan = heartPressed = 0;   // (pressed over IPC and not done yet: not done once it's on again)
        Try(ClearDpsWatch);
        Try(RemoveAllLeashActors);
        Try(ActorsRemoveAll);   // (nothing looks after them while it's off: the game may take them, and what's then in their slots isn't ours)
        Try(RemoveTestClone);
        Say("[Slappy & Grabby] turned off - everything stopped, sync disconnected.");
    }

    /// <summary>Whether to measure what Customize+ & co did to this one this frame: not while they're far off or off the
    /// screen (nothing of theirs is posed by it then); otherwise every frame - measured every other frame, the bones
    /// "as drawn" were a frame old on the frames between, and a held arm some way off flicked between two poses.</summary>
    private bool DeltaDue(nint actor) {
        if(Client.IsGPosing || actor == (SelfActor()?.Address ?? 0)) return true;
        return !FarFromCamera(actor, 25f);
    }

    private readonly HashSet<nint> deltaAlive = new();

    private void OnDraw() {
        if(!CodeReady) return;   // (loading: still being compiled - Warm.cs)
        using var noted = CrashNote.Now?.During(CrashNote.Phase.Ui);
        slowest = default;
        savedMs = 0;
        var watch = FreezeWatch();
        try { DrawFrame(); } finally { SayFreeze("our drawing", watch); }
    }

    private void DrawFrame() {
        Presence.Begin("the windows");
        var lists = frameLists!;   // (there: CodeReady)
        using var allUi = Time("all: ui");
        lists.UiFirst.Run();
        // (the plugin turned off: everything lets go, the pairs told - then sync disconnects and nothing more runs)
        if(!config.Enabled) {
            duoState = null;
            if(offAt == default) {
                offAt = DateTime.UtcNow;
                lists.UiTurnOff.Run();
            }
            lists.UiOff.Run();
        } else {
            offAt = default;
            lists.UiOn.Run();
        }
        lists.UiLast.Run();
    }

    private void FrameStart() {
        PerfFrame();
        { var view = Dalamud.Bindings.ImGui.ImGui.GetMainViewport(); viewAt = view.Pos; viewSize = view.Size; }   // (the screen, for what the bone update leaves out when it's off it)
        UpdateTyping();   // (typing in the chat box: none of our keys)
        keysOff = !KeysAllowedNow();
        NoteCombos();
        KeepDevWindowsClosed();
        // (every window with the keybinds in it closed while it waited for a key: not waiting any more - or no key of ours
        // works. The options window (/slappy settings) and the introduction show them too, without the main window up)
        // (nor with one set where there's no window: the phone bar's aim key, the climax heart's right-click popup)
        var setElsewhere = CapturingKey == 18 ? phoneUp && !GameGui.GameUiHidden
            : CapturingKey is >= 19 and <= 21 && Dalamud.Bindings.ImGui.ImGui.GetFrameCount() - heartBindDrawnFrame <= 1;
        if(CapturingKey != 0 && !setElsewhere && !settingsWindow.IsOpen && !optionsWindow.IsOpen && !introWindow.IsOpen) CancelCapture();
        MoreArmExamples = config.MoreArmExamples;
    }

    // (the list is made on the render side: a character in it may have gone since - only ones still there are read,
    // reading a gone one's skeleton crashed the game)
    private void UndoDeltas() {
        var followedNow = deltaActors;
        var fluidsNow = fluidDeltaActors;
        if(followedNow.Length > 0 || fluidsNow.Length > 0) {
            var alive = deltaAlive;
            alive.Clear();
            foreach(var obj in Objects) alive.Add(obj.Address);
            foreach(var followed in followedNow) if(alive.Contains(followed) && DeltaDue(followed)) UpdateDelta(followed);
            foreach(var followed in fluidsNow) if(alive.Contains(followed) && Array.IndexOf(followedNow, followed) < 0 && DeltaDue(followed)) UpdateDelta(followed);
        }
    }

    /// <summary>Characters can be posed this frame: logged in, not logging out, not between areas - while the game's
    /// taking characters away, one remembered from the frame's update can already be gone (reading it crashed the game).</summary>
    private static bool WorldSteady() =>
        Client.IsLoggedIn && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.LoggingOut]
        && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];

    /// <summary>Logged out (to the title, a data centre visit...): everything that remembers a character let go of - none of
    /// them are there any more, and after logging in again an old address could be someone else.</summary>
    private void OnLogout(int type, int code) {
        pairPermissions.IsOpen = false;
        ClearPairAudio();
        void Try(Action step) { try { step(); } catch(Exception ex) { Log.Warning($"[logout] {ex.Message}"); } }
        Try(() => CloseConsentToasts(true));
        Try(() => ResetCharacterEffects(true));
        Try(RestoreDpsSpeed);
        Try(() => LetGoOfEverything("logged out"));
        Try(StopToys);
        Try(HugRelease);
        Try(() => DpsStop(string.Empty));
        Try(() => { RemoteStop(null); toyRuns = Array.Empty<ToyRun>(); remoteToyFelt = 0f; remoteToySides.Clear(); remoteToyOnce.Clear(); remoteHold = null; });
        Try(LetGoAllHeld);
        Try(() => { for(var s = 0; s < 2; s++) { hands[s] = null; parkedHands[s] = null; preGposeHands[s] = null; } });
        Try(() => { tipsy.Sober(); tipsies.Clear(); });
        Try(partners.Clear);
        Try(gposeHands.Clear);
        // (the listener stays on - it's never started again on login; what it learned about this character goes)
        Try(() => { animsMine.Clear(); animsAsked.Clear(); });
        Try(ActorsRemoveAll);
        Try(ClearDpsWatch);
        Try(dpsPose.Clear);
        Try(dpsPoseByIpc.Clear);
        externalTiming = false;
        Try(DropAllRemotes);
        Try(() => { if(phoneUp) PutPhoneAway(); });
    }

    /// <summary>The game's bone update. Nothing of ours gets out of here, and the game's own part runs once whatever happens to ours -
    /// outside every guard: an error of its own (or of another plugin's on it) isn't ours to swallow. The hook's never switched off:
    /// what's let go of is taken away in here (DeleteQueuedObjects).</summary>
    private nint OnRender(nint a1, nint a2, nint a3, int a4) {
        var hook = renderHook!;   // (the same all through: another may be put in front of it meanwhile - RenderOrder.cs)
        if(!CodeReady || frameLists is not { } lists) return hook.Original(a1, a2, a3, a4);
        var noted = CrashNote.Now?.During(CrashNote.Phase.Bones);
        inBoneUpdate = true;
        try {
            var watch = BonesBefore(lists);
            CrashNote.Now?.Step(CrashNote.Phase.Bones, "the game's own part");   // (other plugins' too)
            var result = hook.Original(a1, a2, a3, a4);
            BonesAfter(lists, watch);
            noted?.Dispose();   // (not after an error: one that gets out of here takes the game down, and the note has to say so)
            return result;
        } finally { inBoneUpdate = false; }
    }

    private (long At, TimeSpan Jit, TimeSpan Pause) BonesBefore(FrameLists lists) {
        (long, TimeSpan, TimeSpan) watch = default;
        try {
            slowest = default;
            savedMs = 0;
            watch = FreezeWatch();
            LookAtRenderOrder();
            Presence.Begin("the bone update");
            if(!WorldSteady()) return watch;
            renderFrame++;
            loosePosed.Clear();
            using var allBones = Time("all: bone update");
            lists.Skins.Run();
            // (the plugin off: no bones touched - a moment after, once everything's let go)
            if(config.Enabled || offAt == default || (DateTime.UtcNow - offAt).TotalSeconds < 0.5) lists.Bones.Run();
        } catch(Exception ex) { lists.Bones.Say("the bone update failed", "bone update", ex); }
        return watch;
    }

    private void BonesAfter(FrameLists lists, (long At, TimeSpan Jit, TimeSpan Pause) watch) {
        lists.Drawn.Run();
        try { if(watch.At != 0) SayFreeze("the bone update (the game's own in it)", watch); } catch(Exception) { }
    }
}
