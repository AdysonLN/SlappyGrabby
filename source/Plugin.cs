using System.Collections.Generic;
using System;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Command;
using Dalamud.Hooking;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace GrabbySlappy;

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
}
