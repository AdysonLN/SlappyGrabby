using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Keys;

namespace GrabbySlappy;

// Settings saved by an older version, brought up to now as the plugin starts. The order counts: a later step finds what an
// earlier one left. Saved once, after the last of them (Plugin's constructor).
internal static class Migrations {
    /// <summary>What's to be done once from 0.1.1885 on, in order, each under a name of its own - never by a number again: two versions apart gave
    /// the same one to different steps. Settings.Migrated has the names of those done. One can come a second time (an older version saved in between
    /// and didn't know the list): it mustn't matter.</summary>
    private static readonly (string Name, Action<Settings> Do)[] Named = [];

    /// <summary>All of them. True: something was done for good, to be saved.</summary>
    internal static bool Run(Settings config) {
        var before = Done(config);
        MigrateByMarks(config);
        MigrateByVersion(config);
        ByName(config, Named);
        return Done(config) != before;
    }

    /// <summary>How far they've got - and the few switches put right whenever they're found the old way.</summary>
    private static string Done(Settings c) => string.Join(' ', c.Version, c.RpHolds, c.LeashGlowCleared, c.CumDefaults, c.PenisDefaults, c.MouthDefaults2, c.DpsDefaults3, c.DpsDefaults4, c.DpsStartNudge, c.ReachTo8, c.LeashHandleV2,
        c.Belly, c.Thighs, c.RpScreen, string.Join(',', c.Migrated ?? []));

    internal static void ByName(Settings config, (string Name, Action<Settings> Do)[] steps) {
        foreach(var (name, what) in steps) {
            if(config.Migrated?.Contains(name) == true) continue;
            what(config);
            (config.Migrated ??= new()).Add(name);
        }
    }

    /// <summary>What is done once and marked by a setting of its own - and what is put right at every start.</summary>
    private static void MigrateByMarks(Settings config) {
        if(!config.PreserveEmotion) config.IdleFace = config.IdleFaceMouth = 0;
        // (a cigarette held reversed: up by the shoulder now by itself - what it was moved by before, dropped once)
        if(config.RpHolds < 1) {
            if(config.RpEdits != null) foreach(var key in new List<string>(config.RpEdits.Keys)) if(key.Contains(".4:")) config.RpEdits.Remove(key);
            config.RpHolds = 1;
        }
        // (no switches for these any more: a hand's own little motion, smoke and all - always, as they come)
        (config.RpLife, config.RpSmoke, config.RpPuffs) = (1, true, 1);
        // (once: a cigarette, a joint start out held Reversed - what was picked before that's let go of)
        if(config.RpHolds < 2) {
            config.RpPoses = null;
            config.RpLipAt = config.RpLollyAt = 0;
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
    }

    /// <summary>What is done once and counted by the settings' version. No more of these: it stays at 51 (Named).</summary>
    private static void MigrateByVersion(Settings config) {
        // vanilla and soft-bone belly / thighs are one or the other
        if(config.RueBelly && config.Belly) { config.Belly = false; }
        if(config.ThighJiggleBones && config.Thighs) { config.Thighs = false; }
        // (a switch once: the two sliders at 0 are the same)
        if(!config.RpScreen) { config.RpScreen = true; config.RpScreenDrunk = config.RpScreenHigh = 0; }
        if(config.Version < 2) {
            // circles start hidden now
            config.ShowCircles = false;
            config.Version = 2;
        }
        if(config.Version < 3) {
            // duties start off now
            config.InDuty = false;
            config.Version = 3;
        }
        if(config.Version < 4) {
            // the penis fit starts from the measured thickness again
            config.PenisFit = 1f;
            config.Version = 4;
        }
        if(config.Version < 5) {
            // the hand distance is now from the example grip (0 = as in it)
            config.HandDistance = 0;
            config.Version = 5;
        }
        if(config.Version < 6) {
            // the butt grip's tuning became its default: the sliders start from it again
            config.ButtTune = new float[Settings.TuneLength];
            config.Version = 6;
        }
        if(config.Version < 7) {
            // the butt grip's second tuning became its default too
            config.ButtTune = new float[Settings.TuneLength];
            config.Version = 7;
        }
        if(config.Version < 8) {
            // hands touch the real skin now: 0 = just touching (an old "closer" would push them in)
            config.HandDistance = 0;
            config.Version = 8;
        }
        if(config.Version < 9) {
            // the shoulder helps much less now
            config.ShoulderHelp = 0.12f;
            config.Version = 9;
        }
        if(config.Version < 10) {
            // the thumb is the example's now: its tuning starts from there
            config.ThumbSpread = config.ThumbLift = config.ThumbTwist = config.ThumbHinge = 0;
            config.ThumbBaseBend = 20f;
            config.Version = 10;
        }
        if(config.Version < 11) {
            config.PenisFit = 1f;   // (the wheel had pushed it to the top)
            config.Version = 11;
        }
        if(config.Version < 12) {
            config.FlipHeightButt = -40f;   // (tuned in game)
            config.Version = 12;
        }
        if(config.Version < 13) {
            config.WalkWithPair = true;     // (on by default now: walking together with pairs)
            config.Version = 13;
        }
        if(config.Version < 14) {
            config.LetGoPast = 30f;         // (tuned in game)
            config.Version = 14;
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
        }
        if(config.Version < 16) {
            // (walking hand in hand: tuned in game)
            config.LeadTrail = 0.05f;
            config.LeadStart = 0.4f;
            config.LeadSettle = 1f;
            config.LeadDrag = 0.08f;
            config.Version = 16;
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
        }
        if(config.Version < 18) {
            // (in duties: off to start with - turned on by hand only)
            config.InDuty = false;
            config.Version = 18;
        }
        if(config.Version < 19) {
            // (auto-pair with sync plugin pairs around you: on to start with)
            config.AutoPair = true;
            config.Version = 19;
        }
        if(config.Version < 20) {
            // (the dev's selfie as it was before a bad suggestion: put back - its arm's length as it worked out then)
            config.PhoneCamToward = -0.109f; config.PhoneCamUp = 0.268f; config.PhoneCamSide = -0.032f;
            config.PhoneHoldUp = -0.043f;
            config.PhoneSelfieDown = 85f;
            config.PhoneSelfieLowFar = 1f;
            config.PhoneReach = 0.29f;
            config.Version = 20;
        }
        if(config.Version < 21) {
            // (and once more for those who got 0.1.433's bad selfie suggestion: put back as it was)
            config.PhoneCamToward = -0.109f; config.PhoneCamUp = 0.268f; config.PhoneCamSide = -0.032f;
            config.PhoneHoldUp = -0.043f; config.PhoneHoldForward = 0.074f;
            config.PhoneSelfieDown = 85f;
            config.PhoneSelfieLowFar = 1f;
            config.PhoneReach = 0.29f;
            config.Version = 21;
        }
        if(config.Version < 22) {
            // (the experimental flip camera: shelved - off)
            config.PhoneFlipCamera = false;
            config.Version = 22;
        }
        if(config.Version < 23) {
            // (the phone's modes got their own settings each: all three start as the one set there was)
            config.PhoneMe = PhonePose.FromOld(config);
            config.PhoneSelfie = PhonePose.FromOld(config);
            config.PhoneBack = PhonePose.FromOld(config);
            config.Version = 23;
        }
        if(config.Version < 24) {
            // (Back: held as in "Me" now - its own settings only where the camera is: out in front of your face, up / down)
            config.PhoneBack.BackOut = 0.35f;
            config.PhoneBack.HoldUp = 0;
            config.Version = 24;
        }
        if(config.Version < 25) {
            // (walking over to someone out of your hands' reach: off unless turned on - Settings, under the keys)
            config.GrabApproach = false;
            config.Version = 25;
        }
        if(config.Version < 26) {
            // (sounds heard up to 15 m by default now, 35 at most)
            config.SoundDistance = 15f;
            config.Version = 26;
        }
        if(config.Version < 27) {
            // (the hand distance is a dev setting now - everyone starts from the fixed one it was locked at, not an old value)
            config.HandDistance = 0.001f;
            config.Version = 27;
        }
        if(config.Version < 28) {
            // (the phone zoom's new defaults - only where the old ones were still as they came)
            if(MathF.Abs(config.PhoneFovLeast - 0.35f) < 1e-4f) config.PhoneFovLeast = 0.45f;
            if(MathF.Abs(config.PhoneFovMost - 1.2f) < 1e-4f) config.PhoneFovMost = 1.25f;
            config.Version = 28;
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
        }
        if(config.Version < 30) {
            // ("Others see": new - its defaults)
            config.PhoneSeen = PhonePose.SeenDefault();
            config.Version = 30;
        }
        if(config.Version < 31) {
            // ("Others see": the arm less stretched by default - only where it was still as it came)
            if(MathF.Abs(config.PhoneSeen.ArmStretch - 0.76f) < 1e-4f) config.PhoneSeen.ArmStretch = 0.66f;
            config.Version = 31;
        }
        if(config.Version < 32) {
            // (the penis grip's slant: less - more laid the fingers along it, no wrap)
            if(MathF.Abs(config.PenisGripTilt - 20f) < 1e-4f) config.PenisGripTilt = 15f;
            config.Version = 32;
        }
        if(config.Version < 33) {
            // (keeping the arm out of the body: off - only the old arm did, nothing reads it now; steady elbows: off too)
            config.AvoidBody = false;
            config.SteadyElbows = false;
            config.Version = 33;
        }
        if(config.Version < 34) {
            // (reaching / letting go: half again past your arm's length, not 30%)
            if(MathF.Abs(config.LetGoPast - 30f) < 1e-4f) config.LetGoPast = 50f;
            config.Version = 34;
        }
        if(config.Version < 35) {
            // (the selfie / back camera straight down as tuned in game)
            if(MathF.Abs(config.PhoneCamHeight) < 1e-5f) config.PhoneCamHeight = -0.274f;
            config.Version = 35;
        }
        if(config.Version < 36) {
            // (the close-up sounds a little further off than first set)
            if(MathF.Abs(config.MouthFar - 5f) < 0.01f) config.MouthFar = 7f;
            if(MathF.Abs(config.SndStrokeFar - 4f) < 0.01f) config.SndStrokeFar = 5f;
            if(MathF.Abs(config.SndTitsFar - 4f) < 0.01f) config.SndTitsFar = 5f;
            if(MathF.Abs(config.SndSquelchFar - 4f) < 0.01f) config.SndSquelchFar = 5f;
            if(MathF.Abs(config.SndThrobFar - 4f) < 0.01f) config.SndThrobFar = 5f;
            config.Version = 36;
        }
        if(config.Version < 37) {
            // (the sounds' loudness and distances as tuned in game - where they're still as they first came)
            static void Was(ref float v, float old, float now) { if(MathF.Abs(v - old) < 0.01f) v = now; }
            Was(ref config.SndSquelchVolume, 0.5f, 0.3f); Was(ref config.SndThrobVolume, 0.5f, 0.8f); Was(ref config.SndHeartVolume, 0.6f, 1f);
            Was(ref config.PlapFar, 12f, 16f); Was(ref config.MoanFar, 10f, 13f); Was(ref config.MouthFar, 7f, 10f);
            Was(ref config.SndStrokeFar, 5f, 8f); Was(ref config.SndSquelchFar, 5f, 3f); Was(ref config.SndThrobFar, 5f, 10f);
            config.Version = 37;
        }
        if(config.Version < 38) {
            PhonePose.Upgrade(config);
            if(config.SignPlaces.TryGetValue("middle", out var middle) && middle is {
                Dist: .145f, Side: .086f, Up: -.04f, Turn: -75, Tilt: -50, UpperTwist: -5, ForeTwist: -123 })
                config.SignPlaces["middle"] = SignDefault(5);
            config.Version = 38;
        }
        if(config.Version < 39) {
            PhonePose.UpgradeTracking(config.PhoneSelfie);
            PhonePose.UpgradeTracking(config.PhoneSeen);
            config.Version = 39;
        }
        if(config.Version < 40) {
            // (the selfie's shoulder: the collarbone went up to 43 degrees with the arm - the shoulder looked broken)
            PhonePose.UpgradeShoulder(config.PhoneSelfie);
            PhonePose.UpgradeShoulder(config.PhoneSeen);
            config.Version = 40;
        }
        if(config.Version < 41) {
            // (the hand signs' placements made the defaults: saved edits that are just those, taken out)
            DropDefaultSignEdits(config);
            config.Version = 41;
        }
        if(config.Version < 42) {
            // (the idle face gives way to an animation's own expression unless set not to: off for everyone to begin with)
            config.IdleFaceInEmotes = false;
            config.Version = 42;
        }
        if(config.Version < 43) {
            // (the selfie's reach round each side: further, now the back turns with it - only where still as it came)
            if(config.PhoneSelfieLeft == 89f) config.PhoneSelfieLeft = 110f;
            if(config.PhoneSelfieRight == 42f) config.PhoneSelfieRight = 62f;
            config.Version = 43;
        }
        if(config.Version < 44) {
            // (further still, now the hips turn too - only where still as it came)
            if(config.PhoneSelfieLeft == 110f) config.PhoneSelfieLeft = 150f;
            if(config.PhoneSelfieRight == 62f) config.PhoneSelfieRight = 110f;
            config.Version = 44;
        }
        if(config.Version < 45) {
            // (the hips and back turn further: the phone goes right round behind you on its own side, nearly on the other)
            if(config.PhoneSelfieLeft == 150f) config.PhoneSelfieLeft = 190f;
            if(config.PhoneSelfieRight == 110f) config.PhoneSelfieRight = 170f;
            config.Version = 45;
        }
        if(config.Version < 47) {
            // (the phone round behind you: the eyes go on to it where the head stops - still as it came: turned up)
            foreach(var pose in new[] { config.PhoneSelfie, config.PhoneSeen }) if(pose.EyesMost is 34 or 58) pose.EyesMost = 48;
            config.Version = 47;
        }
        if(config.Version < 48) {
            // (the shot's shape: one of many now)
            config.PhoneShape = config.PhoneSquare ? "1:1" : config.PhonePortrait ? "9:16" : "16:9";
            config.Version = 48;
        }
        if(config.Version < 50) {
            // (the hand previews, two of them now: both on for everyone to begin with - and once more since 0.1.1825, for those
            // whose were off from before: turned off after this, they stay off)
            config.ShowHandPreview = config.ShowPosePreview = true;
            config.Version = 50;
        }
        if(config.Version < 51) {
            // (the mesh's surface, the rebuilt arm and the measured spots: what everyone has now - on once, for those who
            // had them saved as off while they were being built; turned off after this, they stay off)
            config.SurfaceSkin = config.ArmRebuild = config.MeasuredSpots = true;
            config.Version = 51;
        }
    }
}
