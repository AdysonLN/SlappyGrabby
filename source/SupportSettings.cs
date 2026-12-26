using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace GrabbySlappy;

/// <summary>Which settings may be told in the support log and its export. A list of what may, not of what may not: a new setting stays out till it's
/// written here. Only switches, numbers and choices - no key, code, pair, name, folder, address or anything typed, and nothing counted.
/// No game in here: tests/SupportLog holds the list against Settings.cs.</summary>
internal static class SupportSettings {
    internal static readonly string[] May = """
        Enabled InGpose InDuty Key GroupKey HandLockKey ChatMuted DebugLog PerfLog LeadStrangersTest RealPairs HoldHandsToggle UndressKey UnderwearOn
        PartialUndress LetGoKey HoldHandsKey UpDownMirrorKey ReachTo8 DefHandsOk DefLeashOk DefCarryOk DefKissOk DefUndressOk DefDpsOk DefTouchOk
        PairEmotes AnimSync AutoDenyHands AutoDenyLeash AutoDenyCarry AutoDenyKiss AutoDenyUndress AutoDenyDps ConsentNotifications ConsentSound
        MaxDistance Strength PullLimit Bounce Butt Breasts Belly Thighs Penis Balls Ears Tail Hair Self Others RueBelly ThighJiggleBones ShowCircles
        ShowHandPreview RpHead RpWears RpTipsyBody RpTipsyWalk RpScreenDrunk RpScreenHigh RpScreen RpTab RpScreenCalm RpShare RpBubble RpLoose
        RpBreaks RpShards RpTumble RpKick RpCatch RpPassOut RpSleepFor RpScreenOut RpCaffeineBody RpScreenCaffeine RpCaffeineLooks RpEarsOn RpEarsAll
        RpEars RpFed RpLetIn RpBurnsFor RpTossStays RpTossSpent RpRealSmokes RpLollyAt RpPuffs HonorificOn HonorificUnder HonorificColourOn
        HonorificSupporter HonorificAlways HonorificSeconds HonorificGlowKind HonorificGradient HonorificMotion
        RpBubbleScale RpBubbleOpacity RpIce RpLipAt RpSmoke RpHolds RpLife ShowPosePreview DrawInPicture MeshPick SurfaceSkin ArmRebuild MeasuredSpots
        DpsRestHands PickDistance UseHands GrabApproach GposePuppet GposeWindowOpens GrabObjects GrabTwist HairOff HandSlaps HandDistance FingerCurl
        ThumbCurl PalmTurn ElbowDrop ElbowOut ElbowDown ElbowBack ElbowTurn AvoidBody ElbowFlip FlipHeightButt FlipHeightBreasts FlipBlend LetGoPast
        FaceAwayAngle ThumbSpread ThumbLift ThumbTwist ThumbHinge ThumbBaseBend ThumbTipBend ArmClearance ElbowEase GrabSqueeze MoveCarriedBones
        ShoulderHelp PenisRadius TailRadius EarRadius PenisFit MoreArmExamples SteadyElbows PenisAdaptiveGrip PenisGripTilt PenisHandDistance
        SnapToSkin WrapFingers ThumbOpen FlipPalm HandDebug ClickTime CancelArmChanges NpcsThroughTeleports KeepNpcsInView LeadByHand ClickMoveTest
        VanillaFollow WalkWithPair LeadTrail LeadStart LeadSettle PhoneEyesByGame DelayedFollowDrawn KeybindHuds KeybindNoWeapon OverrideGameKeybinds
        SlideKey LeftHandKey RightHandKey HideLockNote HideMirrorNote StatusNoteWays NotesLocked NoteX NoteY CarryKey LeashKey TailDragKey DangleStyle
        LipsOffsetSet PermaDangle DangleParts DangleNoLeft DangleNoRight DangleNpcs MilkKey ClimaxKey CumKey CumAimKey HeartHideWithUi HugKey
        CrouchKey LipKissKey KissKey KissToggle LipKissToggle GposeAutoOpen KissCrouch GrabCrouchOn KissSounds DelayedFollowSeconds DelayedFollowing
        LeashChainScale LeashClearance LeashClipForward LeashClipDown LeashSize LeashThickness LeashPull LeashScaleByBody LeashBodyHeight
        LeashYankOnClick LeashMode LeashRingSlides LeashClipBack LeashHandleThick LeashHandleTwist LeashHandleLength LeashHandleWidth LeashGripOut
        LeashGripAlong LeashGripSide LeashGripCurl LeashThumbCurl CarryUpperOut CarryUpperForward CarryForeIn CarryForeUp LeashBend LeashBendAlways
        LeashBendMax LeashBendRange LeashBendHead LeashBendArmsHang LeashFrontArm LeashFrontForearm LeashYank LeashYankBend LeashYankStep LeashYankArm
        LeashYankAnimOn LeashDistanceScale LeashWindow LeashRetractMax LeashReelSize LeashPlugBack LeashPlugDown LeashPlugTilt LeashNippleOut
        LeashNippleDown LeashRingAlong LeashRingSize LeashCrotchOut LeashCrotchDown LeashNippleSkinOut LeashMinionOut LeashKneel LeashVanillaTest
        LeashKneelBelow LeashCuffBackOut LeashCuffBackUp LeashCuffFrontOut LeashCuffFrontUp DpsOn MoanOn MoanVoice MoanVoiceMale MoanGender MoanVolume
        CageSquirt CageSquirtStyle AutoAlign FacesOn FaceStrength PreserveEmotion PreserveSign IdleFace IdleFaceStrength IdleFaceLinked
        IdleMouthStrength IdleFaceTongueSide IdleCheekStrength IdleFaceInEmotes IdleFaceCombine IdleFaceMouth IdleFaceTongue IdleFaceDrool
        IdleFaceTongueLift FaceTongueLift FaceTongueSide FaceStyle FaceTongue FaceGiverStyle FaceGiverTongue FaceDrool MoanRate KnotOn KnotAtCm
        KnotGiveCm RoomEcho SfxAll SfxReverb SfxRoom SfxDamp SfxWidth SfxPreDelayMs SfxFarReverb SfxMuffle SfxFarCutoff SfxPan PlapOn PlapBoost
        PlapSound JiggleStyle ReactOn ReactStrength MouthOpens MouthJaw ThroatOn ThroatStrength DpsSectionOpen DpsSettingsOpen CumGlow
        CumThickness CumDistance CumRopeThickMin CumRopeThickMax CumDistanceMin CumDistanceMax HasPenis CumEyeClose DpsSpeed
        ClimaxUi ClimaxSound HeartOpacity HeartScale CumSplats CumDroplets CumOn CumSurfaceOffset CumAmount CumSpread DripSolid CumShowTip
        DripTipAlong DripTipUp DripTipSide PenisTipSet PenisTipSetF CumTipPitch CumTipYaw CumTipPitchF CumTipYawF CumTipAlongF CumTipUpF CumTipSideF
        CumTipAlong CumTipUp CumTipSide DpsAutoOpen HideSettingsOverview CharacterCollapsed CompactBottom SndFingerOn SndFingerVolume SndFingerFar
        SndStrokeOn SndTitsOn SndSquelchOn SndThrobOn SndHeartOn PlapFar MoanFar MouthFar SndStrokeFar SndTitsFar SndSquelchFar SndThrobFar
        SndStrokeVolume SndTitsVolume SndSquelchVolume SndThrobVolume SndHeartVolume LastWindowZoom PairListRows
        ThroatDepthFrom ThroatDepthTo ButtholeOpens ButtholeStrength PussyOpens PussyStrength PussyGapes ButtholeGapes BellyFills PenisRests
        PenisPermaSoft PenisBendMost PenisCollides HolesFit IHavePussy IHavePenis PenisPhysicsOn PenisStaysHard BallPhysics BallDroop BallDroopMost
        BallLower PenisSoftAfterCums PenisSoftens PenisSwingUp PenisSwingDown PenisSoftOut PenisSoftUp PenisSoftTransfer PenisSwingSides BallsShrink
        BjSuckSound BjGagSound BjSucks BjGags BjVolume BjGagVolume OralBob OralBobSpeed OralBobFrom OralBobTo TitsMirror TitsCrouch TitsMove TitsBob
        TitsDepth OralLick OralLickSpeed SquirtSpotSet MilkSpotSet SquirtOnClimax LactateOnClimax MilkDrips PussyDrips MilkDripsDps MilkThickness
        SquirtThickness SquirtAim MilkAim SquirtAimSide MilkAimSide SquirtPower MilkPower OralLickGap OralRimGap OralLickLength OralTongue
        OralLickVolume BellyDepthFrom BellyDepthTo DpsToySpeed DpsToySize ToyMotionKey ToyMotionToggle ToySpeed ToyDepth ToyDepthMin
        ToyVibe ToyFloppy ToyPattern DpsToyHole DpsShowSpots PhoneStick PhoneStickLength PhoneCamHeight PhoneSitDown PhoneShake PhoneLight
        PhoneLightBrightness PhoneLightRange PhoneLightOut StatsOn PhoneGrid PhonePortrait PhoneSquare PhoneTextAt PhoneTextTall PhoneCrowdWithin
        PhoneCrowdNpc PhoneCrowdPc PhoneRightHand PhoneAimKey PhoneFovStart PhoneFovLeast PhoneFovMost PhoneSize PhoneReach PhoneFingerOpen
        PhoneBackOut PhoneAlong PhonePalmOut PhoneAcross PhonePitch PhoneYaw PhoneRoll PhoneHandTilt PhoneHandRoll PhoneWristBack PhoneElbowOut
        PhoneElbowDown PhoneElbowBack PhoneFingerBend PhoneThumbBend PhoneThumbAcross PhoneMeX PhoneMeY PhoneMeZ PhoneDistance PhoneLook PhoneEyes
        PhoneHideUi PhoneGuideSquare PhoneGuideWide PhoneHideHand PhoneCamToward PhoneCamUp PhoneCamSide PhoneSelfieLeft PhoneSelfieRight
        PhoneSelfieUp PhoneSelfieDown PhoneSelfieLowFar PhoneArmDown PhoneArmForward PhoneArmSide PhoneArmStretch PhoneShoulderShare PhoneShoulderMost
        PhoneFlipCamera PhoneEyesMost PhoneEyesAimUp PhoneEyesAimSide PhoneHoldUp PhoneHoldForward PhoneChestShare PhoneNeckShare PhoneLookMost
        PhoneEyesUp PhoneEyesForward LeashPicker LeashReach LeashKeepApart LeashShowSpots LeashPlaceNow Sounds
        ServerInfoBar ShowStatuses ShowAdultStatuses GrabTitsSpotSet GrabTitsMode GrabTitsSpeed PovHead PovHeadSink PovHeadSize RpSounds SoundLeash
        SoundSlaps SoundKiss SoundDps SoundChainMoving SoundLeashVolume SoundDpsOthers SoundVolume SoundDistance LeadDrag WalkWhenHolding PairCopies
        MatchFacing FollowWhenLed SyncEnabled AutoPair ToysOn ToysMax ToysPlapsTaken ToysPlapsGiven ToysPlapsStrength
        ToysDepthTaken ToysDepthGiven ToysDepthStrength ToysDepthMouth ToysDepthTits ToysDepthHands ToysSlapsTaken ToysSlapsGiven ToysSlapsStrength
        ToysStopKey ToysRemoteTaken ToysRemoteStrength ToysWandTaken ToysWandGiven ToysWandStrength RemoteToyPhone RemoteToyHands RemoteToyShake
        RemoteToyShakeStrength
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>All of them as they are now, in May's order.</summary>
    internal static object?[] Of(object settings) {
        var values = new object?[May.Length];
        for(var i = 0; i < May.Length; i++) values[i] = ValueOf(settings, May[i]);
        return values;
    }

    /// <summary>What's other in <paramref name="now"/>: "Strength = 0.8 (default 1)".</summary>
    internal static List<string> Changed(object now, object defaults) => Changed(Of(now), Of(defaults), "default");

    internal static List<string> Changed(object?[] now, object?[] was, string called) {
        var changed = new List<string>();
        for(var i = 0; i < May.Length; i++)
            if(!Equals(now[i], was[i])) changed.Add($"{May[i]} = {Text(now[i])} ({called} {Text(was[i])})");
        return changed;
    }

    /// <summary>Null: not there, or not of a kind that's told - whatever the list says.</summary>
    private static object? ValueOf(object settings, string name) =>
        settings.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(settings) is var value && value is bool or int or float or Enum ? value : null;

    private static string Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
}

/// <summary>What's told of a command: its first word, if it's one of ours. What follows may be a name, or the dev key.</summary>
internal static class CommandWords {
    internal static readonly HashSet<string> All = new("""
        aim animationsync animsync balloon bar bot caffeine capture carries carry clean climax config cpose cum cumactors dangle debug dev devkey dps dress drop emote
        face faces fight flood fluids gpose grab grabtits group hand handhold hard hold hug intro introduction kiss lactate leash leashes let letgo letgoall mark
        milk move off on penis perf phone photo pose prop props redress remote settings sign signs skeletons soft squirt status step stop sync tail test timeline
        throw toggle top toys tuning unleash yank
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    /// <summary>A name as it's looked for: its letters and digits.</summary>
    internal static string NameKey(string name) {
        var key = new System.Text.StringBuilder(name.Length);
        foreach(var c in name) if(char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
        return key.ToString();
    }

    internal static string Known(string args) {
        var word = args.Trim().Split(' ', 2)[0];
        return word.Length == 0 ? "(the window)" : All.TryGetValue(word, out var ours) ? ours : "(something else)";
    }
}
