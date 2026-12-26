using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>
/// Slappy &amp; Grabby: hold a key, then click a part of a character to slap it or hold the click to grab and pull it.
/// It springs back with a jiggle. Only you see it, unless sync is on (then players you paired with do too).
/// </summary>
public sealed partial class Plugin : IDalamudPlugin {
    // the game's render call, after animation has posed the characters (the same place Customize+ edits bones)
    internal const string RenderSignature = "E8 ?? ?? ?? ?? 48 81 C3 ?? ?? ?? ?? BF ?? ?? ?? ?? 33 ED";
    internal delegate nint RenderDelegate(nint a1, nint a2, nint a3, int a4);

    private readonly SettingsStore store;
    internal Settings config => store.Mine;
    private Settings mainConfig => store.Mine;   // (yours, always)
    /// <summary>The DPS speed - yours always (the heart's wheel, the slider), even while an actor's settings are being drawn.</summary>
    internal float DpsSpeedSet { get => mainConfig.DpsSpeed; set { mainConfig.DpsSpeed = Math.Clamp(value, 0f, 4f); Save(); } }
    private readonly WindowSystem windows = new("GrabbySlappy");
    private readonly WindowSystem devWindows = new("GrabbySlappyDev");   // (the dev window: stays with the game's UI hidden)
    private readonly Perf perf;
    private readonly PerfWindowView perfWindow;
    internal readonly SettingsWindow settingsWindow;
    private readonly OptionsWindow optionsWindow;
    private readonly CageWindow cageWindow;
    private readonly DangleWindow dangleWindow;
    internal readonly Window tuningWindow;
    internal readonly CharacterStatus characterStatus;
    private readonly HiddenNamePlates hiddenNamePlates;
    private readonly TargetCircle targetCircle;
    private readonly HonorificTitle honorificTitle;
    private readonly PairEmotes pairEmotes;
    private readonly AnimationSync animationSync;
    internal readonly Scene scene;
    private readonly ActorSettings actorSettings;

    private Settings SettingsFor(nint actor) => actorSettings.Of(actor);
    private RemotePlayer? StyleFor(nint actor) => actorSettings.StyleOf(actor);
    private bool MineFor(nint actor) => actorSettings.Mine(actor);
    private bool PairSentNone(nint actor) => actorSettings.SentNone(actor);
    private Settings EditingSettings => actorSettings.Editing;
    internal bool EditingAnActor => actorSettings.EditingAnActor;
    private Settings? MineToo => actorSettings.MineToo;
    private readonly Names names;
    private readonly Consents consents;
    private readonly HoldPoses holdPoses;
    private readonly SkinNow skinNow, ghostSkin;
    private readonly CreatureSkins creatures = new();
    private readonly LeashPoints leashPoints;
    private readonly Arms arms;
    private readonly HandPoser handPoser, ghostPoser;   // (the hands you see; the ghost of the one under the mouse)
    private readonly PlacedHands placedHands;
    private readonly RenderOrder renderOrder;
    private readonly Ears ears = new(() => System.IO.Path.Combine(Interface.AssemblyLocation.DirectoryName ?? ".", "SlappyEars.dll"));
    private readonly SoundEngine sounds;
    private readonly PairSounds pairSounds;
    private readonly Sounds soundPlayer;
    private readonly OwnObjects ownObjects;
    private readonly Companions companions;
    private readonly PropPack propPack;
    private readonly Props props;
    private readonly PropHands propHands;
    private readonly PropDoings propDoings;
    private readonly PropsFrame propsFrame;
    private readonly PropEffects propEffects;
    private readonly DrinkColour drinkColour;
    private readonly StandInLooks standInLooks;
    private readonly StandIns standIns;
    private readonly LooseModels looseModels;
    private readonly PropModels propModels;
    private readonly HeldPlayers heldPlayers;
    private readonly Walker walker;
    private readonly WeaponFollow weaponFollow;
    private readonly PropFaces propFaces;
    private readonly HeldFaces heldFaces;
    private readonly FacePoseExport facePose;
    internal readonly Faces faces;
    private readonly ToysOnBodies toysOnBodies;
    private readonly ToyPosing toyPosing;
    private readonly Toybox toybox;
    private readonly ToyboxWindow toyboxWindow;
    private readonly OwnToys ownToys;
    private readonly FilesAhead filesAhead = new();
    private readonly Grips grips = new();
    private readonly Crouching crouching;
    private readonly Stances stances;
    private readonly CarryPoser carryPoser;
    private readonly Carrying carrying;
    private readonly CameraZoom cameraZoom;
    private readonly PovHead povHead;
    private readonly PhoneMouse phoneMouse = new();
    private readonly PhoneCollision phoneCollision = new();
    private readonly PhoneCamera phoneCamera;
    private readonly PhoneFlipCamera phoneFlipCamera;
    private readonly PhoneShape phoneShape;
    private readonly PhoneCaption phoneCaption;
    private readonly PhoneLight phoneLight;
    private readonly PhoneSnap phoneSnap;
    private readonly PhotoKey photoKey;
    private readonly PhoneCrowd phoneCrowd;
    private readonly CrowdLooks crowdLooks;
    private readonly CrowdList crowdList;
    private readonly WornFace wornFace;
    private readonly PhoneFaces phoneFaces;
    private readonly PhonePoseBar phonePoses;
    private readonly Leaning leaning;
    private readonly Tipsiness tipsiness;
    private readonly TipsyScreen tipsyScreen;
    private readonly StandingBody standing;
    private readonly PassedOut passedOut;
    private readonly PassedOutBubble passedOutBubble;
    private readonly OpenMouths openMouths;
    private readonly Tally tally;
    private readonly Plaps plaps;
    private readonly Voices voices;
    private readonly DpsSounds dpsSounds;
    private readonly DpsSoundRows soundRows;
    private readonly MouthSounds mouthSounds;
    private readonly Jiggles jiggles;
    private readonly Bellies bellies;
    private readonly JiggleSync jiggleSync;
    private readonly OpenHoles openHoles;
    private readonly HoleFits holeFits;
    internal readonly MeasuredSpots measuredSpots;
    private readonly PenisModes penisModes;
    private readonly PatHands patHands;
    private readonly Shafts shafts;
    private readonly ShaftTips shaftTips;
    private readonly ShaftTipPick shaftTipPick;
    internal readonly MeasuredTips measuredTips;
    private readonly SurfaceLook surfaceLook;
    private readonly HandleScreen handleScreen;
    private readonly DpsSpeeds dpsSpeeds;
    private readonly DpsPick dpsPick;
    private readonly BodyView bodyView;
    private readonly DpsSync dpsSync;
    private readonly DpsSession dps;
    private readonly PosedDps posedDps;
    private readonly DpsActors dpsActors;
    private readonly DpsProfiles dpsProfiles;
    private readonly DpsPresets dpsPresets;
    private readonly HoleSeeThrough holeSeeThrough;
    private readonly DpsWindow dpsWindow;
    private readonly Window dpsConfigWindow;
    private readonly DpsDevWindow dpsDevWindow;
    private readonly DpsCommands dpsCommands;
    private readonly DpsFrame dpsFrame;
    private readonly DpsRates dpsRates;
    private readonly SpotShifts spotShifts;
    private readonly CumGroup cumGroup;
    private readonly FluidLooks fluidLooks;
    private readonly KeptOwners keptOwners;
    private readonly ShotHits shotHits;
    private readonly CumAim cumAim;
    private readonly CumEyes cumEyes;
    private readonly Shots shots;
    private readonly Strings strings;
    private readonly Drips drips;
    private readonly Flood flood;
    private readonly PullOutRope pullOutRope;
    private readonly Jets jets;
    private readonly FluidPick fluidPick;
    private readonly Drool drool;
    internal readonly KeptFluid keptFluid;
    internal readonly Puddles puddles;
    private readonly Sweeps sweeps;
    internal readonly LineUps lineUps;
    private readonly SceneAligns sceneAligns;
    private readonly EmoteRecorder emoteRecorder;
    private readonly FaceRecorder faceRecorder;
    private readonly ExpressionCapture expressionCapture;
    private readonly SnapWatch snapWatch;
    private readonly JitterWatch jitterWatch;
    private readonly HeadWatch headWatch;
    private readonly FloorDebug floorDebug;
    private readonly TestCopy copyForTests;
    private readonly HairFalls hairFalls;
    private readonly Dangles dangles;
    private readonly Cages cages;
    private readonly Knots knots;
    private string hookProblem => renderOrder.Hooked ? string.Empty : "Couldn't hook into the game's rendering.\nRestart the game to fix it. If this is still here after that, a game update may have moved it.";

    public Plugin(IDalamudPluginInterface pluginInterface) {
        if(pluginInterface.Create<Services>() == null) throw new InvalidOperationException("Couldn't load Dalamud's services.");
        Background.Failed = (name, ex) => Log.Error(ex, $"[background] '{new OurText(name)}' failed");
        store = new SettingsStore(Interface.ConfigFile.FullName, () => actorSettings!.ToSave(), SyncFileNow, line => Log.Error($"{new Instead(line, "[settings] couldn't be saved")}"));
        var kissStances = new Dictionary<nint, KissStance>();
        scene = new Scene(kissStances, handsPosedNow);
        holds = new Holds(RemoteFor, who => led.Remove(who), hold => StartGrip(hold, hold.Part.SurfaceWorld),
            remotes.Values, who => companions!.PairOfCopy(who), who => bothFaceNow.Add(LedKey(who)));
        holdPoses = new HoldPoses(holds, GposeOriginalOf, who => companions!.PairOfCopy(who), RemoteFor, IdentOf);
        carryPoser = new CarryPoser(scene, new(who => companions!.PairOfCopy(who), GposeCopyOf, who => companions!.CopyOf(who, swappedOnly: true)),
            new(CarryPhoneSide, who => phonePlaced.TryGetValue(who, out var placed) ? placed : null, PlacePhone, NoteLowered),
            () => handPoser!, FightRestBones);
        consents = new Consents(mainConfig, remotes,
            new(() => syncUid, syncPeers, byIdent, PinDays, AutoPrefFor, AutoPrefMake, AutoPrefAs, AutoPrefForUid, AutoPrefMakeForUid),
            new(RemoteFor, who => companions!.PairOfCopy(who), NameOf, IdentOf, Who, IsPlayer, IsPair, LocalOne, () => StrangersTest, IAskHands, ReleaseHandsOn),
            new(leashLines, FreeFor, line => TakeLeashOff(line, quiet: true), () => walker!.Unlock()), Save);
        carrying = new Carrying(mainConfig, scene, holds, remotes, byIdent, carryPoser,
            new(RemoteFor, IdentOf, NameOf, PairUidHere, who => companions!.PairOfCopy(who), who => companions!.RealOf(who), who => companions!.IsNpcCopy(who), LedKey, LocalOne, IsPlayer, SelfRiding, () => NoFollowHere, () => tailDrag?.Name),
            consents, Save);
        actorSettings = new ActorSettings(mainConfig, scene, RemoteFor, RebuildStyle);
        weaponFollow = new WeaponFollow(scene, Time, ex => frameLists?.Bones.Say("weapons couldn't be noted", "weapons", ex));
        names = new Names(NameOf, actor => companions!.PairOfCopy(actor), LogActor, LogPair);
        hairFalls = new HairFalls(actor => looseSims.TryGetValue((actor, ZoneDef.All[HairZone].Name), out var pulled) ? (pulled.Pose, pulled.Under) : default);
        heldFaces = new HeldFaces(scene, remotes);
        facePose = new FacePoseExport(mainConfig, Save, () => PosesFolder);
        faces = new Faces(facePose, (who, at, receiver) => voices!.Peak(who, at, receiver), (who, face) => drool!.OnFace(who, face));
        crouching = new Crouching(new(() => SelfActor()?.Address ?? 0, () => actorsShown, who => RemoteFor(who)?.Crouching.Crouch ?? 0f),
            (who, level, first) => stances!.LegsByHand(who, level, first), () => clock.Elapsed.TotalSeconds);
        unsafe {
            cages = new Cages(() => mainConfig.Cages, RemoteFor, who => SceneMode && actorSettings.Own(who) is { } own ? own : null, SettingsFor, HipFrame);
            var moves = new SkinMoves { Crouched = crouching.Shifts, CrouchedHung = crouching.Hung, PhoneDrawn = PhoneDrawn, PhoneHung = PhoneHungShift };
            skinNow = new SkinNow(moves);
            ghostSkin = new SkinNow(moves);
            stances = new Stances(kissStances, scene, crouching, holds, skinNow,
                new(mainConfig, RemoteFor, SettingsFor, () => SelfSwim() != 0 || lineUps!.Placed),
                new(KissWeightOf, KissTakesLegs, OralLegWeight, () => GposeNoCrouch), () => leaning!, KissDone, Time);
            leaning = new Leaning(crouching, scene, new(LipsClicked, stances.StanceHands, scene.InCarryPose),
                new(stances.LeanLegs, carryPoser.CarryReachOnce, KissDone, Stances.EaseLick), Time);
        }
        Func<nint, AnimBy> animByOther = actor => animationSync!.AnimByOther(actor);
        dpsSpeeds = new DpsSpeeds(scene, remotes, RemoteFor, StyleFor, animByOther);
        arms = new Arms(new() { Free = ArmFree, MayLean = ArmMayLean, Kissing = kissWeight.ContainsKey, Holding = ArmsHolding, Riding = SelfRiding }, skinNow);
        emoteRecorder = new EmoteRecorder(scene, crouching, SelfActor, actor => AnyHand || kissWeight.ContainsKey(actor), () => (config.DangleParts & LooseAll) != 0);
        faceRecorder = new FaceRecorder(scene, SelfActor);
        expressionCapture = new ExpressionCapture(SelfActor, who => faces.Of(who) != null);
        var people = new WatchPeople(SelfActor, Who, NameOf);
        var poses = new WatchPoses(kissWeight, carryWeight, phoneWeight);
        snapWatch = new SnapWatch(scene, people, poses, stances.BowToHands, () => kissMine?.Actor ?? 0, () => hands, () => handLock);
        jitterWatch = new JitterWatch(scene, crouching, people, poses, leashCancelled, stances.BowingToHands,
            actor => leashFistPosed.ContainsKey((actor, 0)) || leashFistPosed.ContainsKey((actor, 1)), SideName);
        headWatch = new HeadWatch(scene, crouching, people, poses, new(oralRuns, who => dpsBender!.Metres(who, out var eased) ? eased : null, who => dpsBender!.MetresRaw(who, out var raw) ? raw : null, leaning.LipsNow, who => openMouths!.Now(who)), Seated);
        floorDebug = new FloorDebug(people, FloorUnder, CumFloor, () => UiScale);
        renderOrder = new RenderOrder(OnRender);
        cameraZoom = new CameraZoom(() => phoneCamera!.Held, () => clock.Elapsed.TotalSeconds);
        povHead = new PovHead(mainConfig, () => SelfActor()?.Address ?? 0);
        sounds = new SoundEngine(() => clock.Elapsed.TotalSeconds, new SoundClips(() => clock.Elapsed.TotalSeconds, SoundClips.ReadClip, Sounds.ClipBad), AudioSessions.WhereTo,
            (what, ex) => Log.Warning($"[sound] {new OurText(what)}: {ex}"), SoundOutput.LowDelay, SoundOutput.Plain) { Last = ears.Behind };
        pairSounds = new PairSounds(() => PairAudioSettings.Of(mainConfig), SenderOf, AutoConfigured);
        var voiceTakes = new VoiceTakes(sounds.Clips);
        soundPlayer = new Sounds(mainConfig, sounds, scene, pairSounds, voiceTakes, () => propEffects!.Loops());
        var whose = actorSettings;
        knots = new Knots(whose);
        cumGroup = new CumGroup(mainConfig, remotes, new() { Pair = RemoteFor, Refused = consents.TouchRefused, Allowed = consents.PairTouchAllowed, Ident = IdentOf, Name = NameOf, NotHere = () => NoFollowHere });
        fluidLooks = new FluidLooks(whose);
        keptOwners = new KeptOwners(() => copyForTests!.Address);
        shotHits = new ShotHits(skinNow, () => config.MeasuredSpots, () => consents.ShotRefusals);
        cumEyes = new CumEyes(() => config, KeptSyncTouched, KeptSyncEyeHit);
        var keptDrawing = new KeptDrawing(keptOwners, skinNow, new() { StandInFor = StandInFor, SkinSpotNow = shotHits.SkinSpotNow, ShotLook = () => CumShotLook, ShotUntil = () => shots!.Until });
        keptFluid = new KeptFluid(mainConfig, keptOwners, keptDrawing, fluidLooks, new() { Settings = () => config, ShooterOf = ShotHits.ShooterOf, CleanFluids = CleanFluids, UpdateSweeping = now => sweeps!.UpdateSweeping(now),
            Landed = KeptSyncLocal, KeptSyncCleared = KeptSyncCleared, KeptSyncWiped = KeptSyncWiped, KeptSyncFrame = KeptSyncFrame });
        sweeps = new Sweeps(remotes, scene, (at, reach) => keptFluid.SweepFloor(at, reach) | flood!.SweepFlood(at, reach));
        puddles = new Puddles(mainConfig, remotes, keptFluid, fluidLooks, sweeps.SweptHere);
        tally = new Tally(mainConfig);
        plaps = new Plaps(whose, soundPlayer);
        voices = new Voices(whose, voiceTakes, soundPlayer, plaps, faces.Impact, faces.Heard);
        dpsSounds = new DpsSounds(mainConfig, soundPlayer, new RecordedSounds(), who => PenisTipWorld(who, false, out var end, out _) ? end : null);
        soundRows = new DpsSoundRows(mainConfig, voiceTakes, soundPlayer);
        var graphics = new PerfGraphics();
        perf = new Perf(mainConfig, graphics, PerfDoingNow, CountForPerf, SayPicks, () => (viewSize, warmNote));
        overlay = new Overlay(picture, () => PictureOn, () => PreviewsOn, () => perf.Measuring, graphics);
        ownObjects = new OwnObjects(() => renderOrder.Hooked, () => clock.Elapsed.TotalSeconds);
        companions = new Companions(ownObjects, () => config.NpcsThroughTeleports, LocalOne, BalloonFloatsOff, new() {
            SelfSwim = SelfSwim, MovementTimeline = MovementTimeline, HeldByMe = HeldByMe, At = LedAt,
            SetCopyLift = SetCopyLift, ReleaseOriginal = ReleaseOriginal, LeadCopy = LeadCopy,
            Arrived = CopyArrived, Moved = Retarget, Gone = CopyGone,
        });
        phoneCamera = new PhoneCamera(mainConfig, SelfieAimedWay, cameraZoom.LetGo);
        phoneFlipCamera = new PhoneFlipCamera(mainConfig, FlipSelfie);
        phoneShape = new PhoneShape(mainConfig);
        phoneCaption = new PhoneCaption(mainConfig, Save);
        phoneLight = new PhoneLight(mainConfig, ownObjects);
        phoneSnap = new PhoneSnap(() => phoneUp, PhoneShotOnScreen, phoneCaption, soundPlayer);
        photoKey = new PhotoKey(PhotoKeyOurs, PhotoKeyMayKeep, phoneSnap.Ask);
        unsafe { copyForTests = new TestCopy(ownObjects, ObjectAt, new((copy, source) => ApplyLook(copy, LookOf(source)), companions.LinkCopy), SparringStillThere); }
        phoneCrowd = new PhoneCrowd(mainConfig, IsStandIn);
        unsafe {
            crowdLooks = new CrowdLooks(phoneCrowd, scene, new() {
                Busy = who => CrowdBusy(who), HipsFree = PhoneHipsFree, TurnHips = TurnHips, TurnFace = FaceLens, TurnEyes = LookEyesAt,
                Turned = who => phoneTurnedAt[who] = renderFrame,   // (a hand on them: put on them as they're turned - PhoneHands.cs)
                Forget = who => phoneFace.Remove(who),
            });
        }
        fluidPick = new FluidPick(skinNow, whose, Save, SkinPointsNow);
        drool = new Drool(mainConfig, whose, faces, fluidPick, StandInFor, phoneCrowd.Of, () => EditingSettings, () => grabOverlayUp,
            (who, yours) => { if(!yours && EditingAnActor) RebuildStyle(who); else Save(); });
        var (lists, droolSpots) = (new PickList(), drool.ForPhone());
        wornFace = new WornFace(mainConfig, Save, droolSpots.Drop);
        phoneFaces = new PhoneFaces(mainConfig, wornFace, heldFaces, SignShown, Save, () => { EndSignDrag(); mySign = 0; });
        crowdList = new CrowdList(mainConfig, phoneCrowd, wornFace, lists, droolSpots, SignShown, Save, EndSignDrag);
        cumAim = new CumAim(scene, keptOwners, new() {
            ClimaxOn = () => ClimaxOn, ShotTargets = () => shots!.ShotTargets(), PoseActors = () => dpsActors!.DpsPoseActors(),
            SkinPoints = (actor, cloud, points) => SkinPointsNow(actor, cloud, points), LocalOrPair = who => LocalOne(who) || RemoteFor(who) != null,
            HeartActor = HeartGposeActor, BuildFor = TitsBuildFor, Other = AimOther, Solo = AimSolo,
        });
        shots = new Shots(scene, copyForTests, remotes, cumGroup, fluidLooks, keptFluid, floorDebug, shotHits, cumAim, cumEyes, new() {
            Tip = ShotTip, SelfCopy = () => GposeSelfCopy()?.Address, AddComing = AddComing,
            CumOn = () => CumOn, CageSquirtMode = cages.CageSquirtMode, Caged = who => cages.CageOf(who) != null, HideNow = HideNow, StandInFor = StandInFor,
        });
        var penumbra = new ActorPenumbra();
        actorAnimations = new ActorAnimations(actors, penumbra);
        actorLooks = new ActorLooks(actors, actorAnimations, penumbra, ownObjects, () => clock.Elapsed.TotalSeconds, ActorsChanged);
        heldPlayers = new HeldPlayers(() => clock.Elapsed.TotalSeconds, SaysWhere, led.ContainsKey, companions.CloneSay);
        walker = new Walker(mainConfig, Save, new(() => config, () => press is { Approaching: true }, ClaimLead), SelfSwim, companions.CloneSay);
        measuredSpots = new MeasuredSpots(() => config.MeasuredSpots, (actor, which) => holeSpots!.For(actor, which),
            (nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way, out Vector3 mid, out Vector3 inside, out Vector3 midBy, out Vector3 insideBy) =>
                holeSpots!.World(actor, which, hole, out at, out way, out mid, out inside, out midBy, out insideBy));
        leashPoints = new LeashPoints(whose, skinNow, measuredSpots, creatures);
        penisModes = new PenisModes(actorSettings, cages, RemoteFor);
        shaftTips = new ShaftTips(actorSettings, penisModes, SettingsDefaults);
        measuredTips = new MeasuredTips(mainConfig, penisModes, cages, shaftTips,
            who => PenisTipWorld(who, false, out var end, out var way, bare: true) ? (end, way) : null);
        shaftTipPick = new ShaftTipPick(actorSettings, penisModes, shaftTips, measuredTips, PenisTipWorld,
            (actor, cloud, points) => SkinPointsNow(actor, cloud, points, ZoneKind.Penis),
            actor => { if(actor == 0) Save(); else RebuildStyle(actor); });
        openMouths = new OpenMouths(whose);
        holeFits = new HoleFits(() => config.HolesFit, measuredSpots, (actor, cloud, points, which, keep) => SkinPointsNow(actor, cloud, points, which: which, keep: keep));
        openHoles = new OpenHoles(whose, scene, holeFits);
        mouthSounds = new MouthSounds(whose, openMouths, voices, plaps, soundPlayer, tally, who => OralSetOf(who).LickVolume, actor => toyPosing!.IsStandIn(actor), faces.Impact);
        propPack = new PropPack(RpBakePaths, () => standInLooks!.BasePaths, name => standInLooks!.Resource(name));
        props = MakeProps();
        propFaces = new PropFaces(() => props.Scene, () => props.Count > 0, RpFaceElsewhere, new(StartAfterPhone, RememberAfterPhone, PosedByOthers, TurnEyesTo, EyesOnLensAgain), RpThroatOthers);
        ownToys = new OwnToys(() => config, Save, from => toyPosing!.ToyFrom(from));   // (before the jiggles: they tell it)
        var shaftWear = new ShaftWear();
        jiggles = new Jiggles(whose, new Reactions(whose, JiggleRandom), plaps, voices, tally, mouthSounds,
            new(ownToys.ToyDepthNote, ownToys.ToyStrokeNote, ownToys.ToyHitNote), actor => toyPosing!.IsStandIn(actor), who => shaftWear.Of(who).BulgeBone, CarryLooseWithin);
        bellies = new Bellies(jiggles.JiggleFill);
        propEffects = MakePropEffects();
        holeSpots = MakeHoleSpots();
        dpsPick = new DpsPick(scene, holeSpots, GposeActorName, (actor, cloud, points) => SkinPointsNow(actor, cloud, points), Save, actor => RebuildStyle(actor));
        var dpsPeople = new DpsSession.People(RemoteFor, IdentOf, NameOf, PairUidHere);
        var dpsBody = new DpsSession.BodyOf(OralLickOf, Fingered, FingeredInWords, penisModes);
        dps = new DpsSession(scene, companions, copyForTests, actorSettings, holeSpots, remotes, byIdent, dpsPeople, dpsBody,
            new(consents.DpsAccepted, consents.DpsAcceptedFor, consents.DpsCanAsk, consents.EndDpsConsent), () => dpsWindow!.IsOpen = true);
        dpsSync = new DpsSync(remotes, consents, IdentOf, dps);
        shaftNotes = new ShaftNotes(jiggles, openHoles, openMouths);
        dpsRecording = new DpsRecording(scene);
        dpsBender = MakeDpsBender();
        testToy = MakeTestToy();
        patHands = new PatHands(testToy, penisModes, cages, BodyFrameNow);
        shafts = new Shafts(mainConfig, actorSettings, scene, holds, penisModes, testToy, openHoles, voices, shaftWear, perf, remotes.Values,
            new(RemoteFor, OralLicked, BodyFrameNow, () => GposePuppetOn,
                () => !renderOrder.CustomizeBeforeUs && frameLists?.Bones.Rests("soft spacing off") == false, () => toyRuns));
        dpsRates = new DpsRates(scene, actorSettings, testToy, remotes, dpsPeople, LocalOne, HandStrokeOf);
        jiggleSync = new JiggleSync(bellies, dpsRates.OralMine);
        placedHands = new PlacedHands(this);
        handPoser = new HandPoser(this, holds, holdPoses, arms, skinNow, scene, crouching, stances, dpsSounds, openHoles, measuredSpots, holeSpots, testToy, shafts, null);
        ghostPoser = new HandPoser(this, holds, holdPoses, arms, ghostSkin, scene, crouching, stances, dpsSounds, openHoles, measuredSpots, holeSpots, testToy, shafts, new MeasuredGlance());
        spotShifts = new SpotShifts(() => config.MeasuredSpots, holeSpots, measuredSpots);
        bodyView = new BodyView(new BodyAims(mainConfig, holeSpots, spotShifts, openMouths, measuredSpots), dpsPick, WorldSteady);
        lineUps = new LineUps(scene, dpsSpeeds, spotShifts, dps, shafts, animByOther, Who);
        animationSync = new AnimationSync(mainConfig, syncPeers, remotes, new() {
            Uid = () => syncUid, Authorized = TryGetAuthorizedOwner, NameOf = NameOf, AutoPref = AutoPrefForUid, MakeAutoPref = AutoPrefMakeForUid,
            Fighting = () => FightActive, PhoneUp = () => phoneUp, Ask = consents.ConsentPrompt, Save = Save
        }, lineUps, dpsSpeeds, new(() => TimingIsTheirs, PoseTimedByIpc, actor => dpsPoseByIpc.Count > 0 && PosedByIpc(actor), SequenceReleaseTimed));
        sceneAligns = new SceneAligns(spotShifts, IsActor, ActorOfMine);
        posedDps = new PosedDps(holeSpots, actorSettings, sceneAligns, animationSync, dpsPoseKinds, () => TimingIsTheirs,
            (giver, receiver) => dpsPoseByIpc.Remove((giver, receiver)), DpsPoseByIpcPrune);
        dangles = new Dangles(scene, lineUps, remotes, actorSettings, new(MineFor, BalloonDangles, IsActor,
            scene.InCarryPose, (who, zone) => AnyHandOn(who, zone)?.Stroking,
            DangleHands, CarryLooseWithin, () => SceneMode, () => InPvPMatch, () => InCutscene));
        toysOnBodies = MakeToysOnBodies();
        surfaceLook = new SurfaceLook(overlay, picture, GhostHostReady, RpSpotUnder, IsStandIn);
        handleScreen = new HandleScreen(PhoneLensNow);
        drinkColour = new DrinkColour(props, () => clock.Elapsed.TotalSeconds, (owner, slot) => propModels!.ModelOf(owner, slot), () => propPack.Folder);
        standInLooks = new StandInLooks(whose, filesAhead, propPack, () => clock.Elapsed.TotalSeconds);
        standIns = new StandIns(standInLooks, ownObjects, who => propsFrame!.Room.None(who), companions.Unparent, Who);
        dpsActors = new DpsActors(actors, standIns, ActorLabelOf, who => Client.IsGPosing ? GposeActorName(who) : NameOf(who));
        dpsProfiles = new DpsProfiles(actorSettings, dpsActors, NameOf, actor => RebuildStyle(actor));
        dpsPresets = new DpsPresets(actorSettings, dpsProfiles, dpsActors, posedDps, NameOf, Save);
        holeSeeThrough = new HoleSeeThrough(actorSettings);
        var looks = new LooseLooks(mainConfig, filesAhead, propPack, standInLooks);
        looseModels = new LooseModels(ownObjects, () => clock.Elapsed.TotalSeconds, () => renderFrame,
            new(looks.LooseZone, looks.LooseMay, looks.LooseReady, looks.LooseDoubt, looks.LooseFilesGone, looks.LooseGiven, propPack.Has, (owner, slot) => standIns.Of(owner, slot) != 0, drinkColour.Arrived, looks.LooseBack, () => rpTestN > 0, LooseLooks.LooseWrong,
                RpBakeLoaded, model => rpBakedModels.Remove(model), RpBakeFails));
        propModels = new PropModels(mainConfig, ownObjects, looseModels, looks, standIns);
        strings = new Strings(mainConfig, whose, holeSpots, measuredTips, fluidLooks, puddles, PenisTipWorld, shaftTips.TipSettingsOf, StandInFor);
        drips = new Drips(mainConfig, whose, holeSpots, scene, names, fluidLooks, puddles, strings, propModels, StandInChecked, IsActor, RemoteFor);
        flood = new Flood(mainConfig, whose, holeSpots, openHoles, bellies, fluidLooks, keptFluid, drips, StandInFor);
        pullOutRope = new PullOutRope(mainConfig, whose, holeSpots, scene, shots, flood, drips, strings, PenisTipWorld, () => CumShotLook, StandInFor);
        jets = new Jets(mainConfig, whose, scene, holeSpots, testToy, fluidPick, propModels, puddles, remotes, new() {
            SettingsFor = SettingsFor, RemoteFor = RemoteFor, SceneMode = () => SceneMode, IsActor = IsActor,
            PosedPairOrSelf = who => actorSettings.IsPairCopy(who) || ReferenceEquals(actorSettings.Own(who), mainConfig),   // (a pair's copy, or your own character, posed as someone else)
            Grabs = () => grabTitsNow, GrabbedTitsNow = GrabbedTitsNow, FingeredInWords = FingeredInWords, HandFingers = HandFingers,
            OralLickOf = OralLickOf, ToyboxTaken = () => toyPosing!.Taken(), CageSquirtMode = cages.CageSquirtMode, CageOf = cages.CageOf, CageHole = cages.CageHole,
            StandInFor = StandInFor, DevOpen = () => dpsDevWindow!.IsOpen,
            AddLegMeasures = stances.AddLegMeasures, MeasureLegs = stances.MeasureLegs, PreviewMeasures = PreviewMeasures,
        });
        toyPosing = new ToyPosing(scene, handPoser, placedHands, holeSpots, testToy, propModels, jiggles, openMouths, openHoles, toysOnBodies, new() {
            Settings = () => config, RemoteFor = RemoteFor, PhoneUp = () => phoneUp, PhoneSideOf = PhoneSideOf,
            FromProp = (who, side) => propHands!.RpHandForToy(who, side), PropWeight = (who, side) => propHands!.RpArmWeight(who, side), ShowStandIn = ShowStandIn,
            StartAfterHands = StartAfterHands, RememberAfterHands = RememberAfterHands, RpClock = () => RpClock,
            Fingered = Fingered, PenisModeOf = penisModes.PenisModeOf, PenisZone = PenisZone,
            Tip = who => PenisTipWorld(who, true, out var tip, out _, skinTip: true) ? tip : null,
            BallBones = BallBonesFor, NipplePoint = leashPoints.NipplePoint,
            SoloT = SoloT, SoloStrokeSpeed = SoloStrokeSpeed, RemoteRuns = () => toyRuns,
            RemoteShake = uid => remoteToySides.TryGetValue(uid, out var their) ? their.Shake : 1f,
        });
        toybox = new Toybox(() => config, Save, remotes, props, toyPosing, new(RemoteFor, IdentOf, LocalOne, Fingered, penisModes.PenisModeOf, NameOf), consents);
        tipsiness = new Tipsiness(mainConfig, remotes, new(() => SelfActor()?.Address ?? 0, TipsyPlace), new(who => standing!.SwayOf(who), who => passedOut!.Lids(who)), () => RpClock);
        propHands = MakePropHands();
        propDoings = MakePropDoings();
        propsFrame = MakePropsFrame();
        HearProps();
        unsafe {
            passedOut = new PassedOut(mainConfig, tipsiness, remotes, new(() => SelfActor()?.Address ?? 0, RemoteFor, () => tipsiness.Off || InDuty || Client.IsGPosing || fightMe.Down),
                new(who => (Seated(who), standing!.Leant(who)), FightSkeletonOf, KissDone), EndsPassedOut(), () => RpClock);
        }
        standing = MakeStandingBody();
        tipsyScreen = new TipsyScreen(mainConfig, tipsiness, passedOut, dpsSounds, overlay, picture, new(() => SelfActor()?.Address ?? 0, () => phoneUp && phoneCam != 2, () => GameGui.GameUiHidden && InCutscene), GhostHostReady, () => RpClock);
        passedOutBubble = new PassedOutBubble(passedOut, mainConfig, Image);
        StartSupportLog();
        LoadKnownCodes();
        LoadCounts();
        var version = mainConfig.Version;
        if(Migrations.Run(mainConfig)) {
            store.KeepCopy(System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), $"settings_before_{version}.json"));   // (as they were: the last from that version)
            Save();
            store.Flush();
        }
        syncEndpoint = draftEndpoint = SyncEndpoint.Parse(config.SyncServer);
        syncServerDraft = config.SyncServer;
        LoggingOn = config.DebugLog;
        ChatQuiet = config.ChatMuted;
        Log.Event("NPC copy", $"Slappy & Grabby {typeof(Plugin).Assembly.GetName().Version} loaded (keep NPCs in view: {config.KeepNpcsInView})");
        if(!ArmFewCores()) Log.Warning("[arm] APE's own number of cores kept");
        GiveAutoPrefsCodes();
        consents.AutoPrefsFollow();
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
        windows.AddWindow(carrying.MakeCarryWindow());
        gposeWindow = new GposeWindow(this);
        windows.AddWindow(gposeWindow);
        holdHandsWindow = new HoldHandsWindow(this);
        windows.AddWindow(holdHandsWindow);
        dpsWindow = new DpsWindow(settingsWindow, actorSettings, lineUps, sceneAligns, scene, Save,
            () => { actorDrawerOpen = false; actorDrawerShown = 0f; }, DrawActorDrawer, DrawGposeDrawer);
        windows.AddWindow(dpsWindow);
        dpsCommands = new DpsCommands(actorSettings, dps, posedDps, lineUps, dpsRecording, openMouths, openHoles, shafts, toybox, consents,
            dpsWindow, remotes, remoteToySides, dpsLiveAsks, () => NoFollowHere, Save, new(
                () => { if(grabTitsOf != 0) StopGrabTits("stopped."); }, () => { if(remoteSession != null) RemoteStop("stopped."); }));
        dpsFrame = new DpsFrame(scene, actorSettings, dps, posedDps, consents, dpsPick, dpsBender, openMouths, dpsRecording, shafts,
            remotes, dpsPeople, dpsBody, dpsWindow, dpsProfiles, () => NoFollowHere, new(TitsLeadsFind, links => dpsBeforeGpose = links,
                () => { if(dpsLiveAsks.Count > 0) UpdateDpsLiveAsks(); }));
        remoteToyWindow = new RemoteToyWindow(this);
        windows.AddWindow(remoteToyWindow);
        timelineWindow = new TimelineWindow(this);
        windows.AddWindow(timelineWindow);
        dpsDevWindow = new DpsDevWindow(actorSettings, faces, expressionCapture, drips, flood, strings, jets, fluidPick, copyForTests, () => ClimaxOn, Save);
        windows.AddWindow(dpsDevWindow);
        dpsConfigWindow = new DpsConfigWindow(optionsWindow, actorSettings, dpsProfiles, new HolePresets(actorSettings, dpsProfiles, GposeActorName, Save),
            holeSeeThrough, testToy, Save);
        toyboxWindow = new ToyboxWindow(this, toybox, toyPosing, handleScreen,
            new(HandleReady, HandleSeen, LightHandle, MouseOffHand, ElbowHandle, () => signGizmoBusy = true), NoteCombos);
        windows.AddWindow(toyboxWindow);
        windows.AddWindow(dpsConfigWindow);
        perfWindow = new PerfWindowView(perf);
        devWindows.AddWindow(perfWindow);
        statsWindow = new StatsWindow(this);
        windows.AddWindow(statsWindow);
        cageWindow = new CageWindow(this, cages, () => { LoadWearables(); return new(mainConfig.Cages, wearables, wearableNames); }, WornNow);
        windows.AddWindow(cageWindow);
        dangleWindow = new DangleWindow(this, () => config);
        windows.AddWindow(dangleWindow);
        idleFaceWindow = new IdleFaceWindow(this);
        windows.AddWindow(idleFaceWindow);
        phonePoses = new PhonePoseBar(mainConfig, phoneFaces, wornFace, heldFaces, lists, droolSpots, idleFaceWindow, kind => ResetSignEdit(kind, phone: true), Save);
        signsWindow = new SignsWindow(this);
        windows.AddWindow(signsWindow);
        characterStatus = new CharacterStatus(mainConfig, remotes, RemoteFor, companions.HiddenForClone);
        hiddenNamePlates = new HiddenNamePlates(() => companions.AnyCopies, address => companions.PairHidden(address, false));
        targetCircle = new TargetCircle(address => companions.PairHidden(address, true));
        pairEmotes = new PairEmotes(leaning, remotes, () => config, new() {
            Uid = () => syncUid, Sign = () => characterSign, Busy = DuoBusy, HandsBusy = DuoHandsBusy, NameOf = NameOf,
            Shown = () => actorsShown, OfMine = ActorOfMine, Picked = ActorPicked, ActorHeld = DuoActorHeld
        }, new() {
            Authorized = DuoAuthorized, AutoPref = AutoPrefForUid, MakeAutoPref = AutoPrefMakeForUid, Ask = consents.ConsentPrompt, Save = Save
        });
        stateOut = MakeStateOut();
        stateIn = MakeStateIn();
        windows.AddWindow(characterStatus.Window = new StatusWindow(mainConfig, characterStatus));
        honorificTitle = new HonorificTitle(mainConfig, () => PluginHere(Honorific).State == PluginState.Running, () => SelfLalafell);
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
        Interface.UiBuilder.ResizeBuffers += overlay.Resizing;
        Interface.UiBuilder.Draw += overlay.FrameOver;   // (on its own, and first: a frame ends also while we're loading, or if our drawing fails)
        Interface.UiBuilder.Draw += OnDraw;
        Framework.Update += OnFrameworkUpdate;
        WarmUp();   // (all our code compiled ahead - Warm.cs)
        actorAnimations.Listen();   // (your animation mods, as they're loaded - for an actor copying your animation)
        PluginStarts.Listen();
        Client.Logout += OnLogout;
        ContextMenu.OnMenuOpened += OnPairMenuOpened;
        Interface.UiBuilder.OpenMainUi += OpenSettings;
        Interface.UiBuilder.OpenConfigUi += OpenSettings;
        foreach(var name in CommandNames)
            Commands.AddHandler(name, new CommandInfo((_, args) => OnCommand(args)) {
                HelpMessage = "Open Slappy & Grabby settings. /slappy on | off: the whole plugin. /slappy stop (or letgo): let go of everything. /slappy clean: wipe all the cum around away (clean me: just you). /slappy climax: the heart's buttons out (again: away). /slappy cum: climax now. /slappy soft | hard: your penis (/slappy penis 0-100: how hard). /slappy flood (extreme) (pussy | anus): let it out. /slappy unleash: slip off a pair's leash. /slappy move: drag the status notes where you want them.",
                ShowInHelp = name == CommandNames[0],
            });
        PresenceStart();
        Presence.Gone += actorSettings.StopEditing;
        UseSkins(() => config.SurfaceSkin, HeldBy, () => SelfActor()?.Address ?? 0);
        Presence.Gone += SkinGone;
        Presence.Left += SkinsLeft;
        UseMeasured(new() {
            Wanted = () => config.MeasuredSpots, On = () => config.Enabled, Ready = () => LibrariesReady, Tied = MeasuredTied,
            MayGrab = who => IsPair(who) || LocalOne(who) || StrangersTest, ShotAt = MeasuredShotAt, Who = Who,
        });
        SkinDropped += skinNow.Drop;
        SkinDropped += ghostSkin.Drop;
        SkinDropped += toysOnBodies.ForgetSkin;
        SkinDropped += who => {
            dpsBender.ForgetTip(who);
            hairSets.TryRemove(who, out _);
        };
        CrashNote.Start(Interface.GetPluginConfigDirectory(), typeof(Plugin).Assembly.GetName().Version?.ToString() ?? string.Empty, line => Log.Warning($"{new OurText(line)}"), SupportLog.Now?.File ?? string.Empty);   // (before the first hook)
        if(CrashNote.Now?.ClosedDrawing == true) picture.TurnOff("the game closed while Slappy was drawing in it, or had just begun to.");
        renderOrder.HookRender(clock.Elapsed.TotalSeconds);
        walker.StartHook();
        StartIpc();
        NamePlates.OnNamePlateUpdate += characterStatus.Write;   // (first: a hidden one shows none)
        hiddenNamePlates.Listen();
        targetCircle.Listen();
        frameLists = MakeFrameLists();   // (last: from here on the frame runs - CodeReady)
    }

    // ---- where somebody's spot is (HoleSpots.cs)

    private readonly HoleSpots holeSpots;
    private unsafe HoleSpots MakeHoleSpots() => new(remotes, measuredSpots, openMouths, new(
        // (GPose: an actor with settings of its own)
        (who, which) => SceneMode && actorSettings.Own(who) is { } own ? HoleIn(own, which) : null, LocalOne, which => HoleIn(config, which), NameOf,
        TitsCleavageAt, who => TitsSetOf(TitsLeadFor(who)).Depth));

    /// <summary>The bottom of their cleavage (model): off their skin, where it's been found on it - by the bones, else.</summary>
    private unsafe bool TitsCleavageAt(nint actor, Body body, hkaPose* pose, Vector3 chestAt, Quaternion chestTurn, out Vector3 at) {
        if(!titsCleavage.TryGetValue(actor, out var fromSkin)) return TitsCleavage(actor, body, pose, chestTurn, out at, out _);
        at = chestAt + Vector3.Transform(fromSkin, chestTurn);
        return true;
    }

    // ---- the bend (DpsBend.cs)

    private readonly ShaftNotes shaftNotes;
    private readonly DpsRecording dpsRecording;
    private readonly DpsBender dpsBender;
    private DpsBender MakeDpsBender() => new(scene, holeSpots, measuredTips, holeFits, dpsRecording, shaftNotes, dpsSounds, new(OralOnPussy, (from, on) => !(titsLead.TryGetValue(from, out var lead) && lead != on) && titsBent.Add(from), scene.CarryMoved,
        CarryLooseWithin, knots.DpsKnot));

    // ---- the test toy (DpsProp.cs)

    internal readonly TestToy testToy;
    private unsafe TestToy MakeTestToy() => new(() => config, holeSpots, shaftNotes, new(() => config.DpsOn && !SelfLalafell, which => HoleIn(config, which), WantLeashActor, LeashActorOf, ShowStandIn));

    private PerfDoing PerfDoingNow() {
        if(press is { Grabbing: true }) {
            if(hands[0] is { Releasing: false } && hands[1] is { Releasing: false }) return PerfDoing.BothHands;
            return slideDeadline != 0 ? PerfDoing.Slide : PerfDoing.Grab;
        }
        if(slideDeadline != 0) return PerfDoing.Slide;
        return handPreviewDisplay != null && handPreviewOpacity > 0 ? PerfDoing.Preview : PerfDoing.Idle;
    }

    // Only the recorder asks for the props, toys and actors in the scene.
    private PerfCounts CountForPerf(bool part) {
        int players = 0, pairs = 0, pairHands = 0;
        foreach(var obj in Objects) if(obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc) players++;
        foreach(var remote in remotes.Values) { if(remote.Owner == 0) continue; pairs++; if(remote.Hands[0] != null || remote.Hands[1] != null) pairHands++; }
        return new(players, pairs, pairHands, shafts.Tracked, scene.Stances.Count, kissWeight.Count, scene.Dps.Count, scene.Strokes.Count,
            carrying.CarryCount, scene.Carries.Count, SkinCount, Followed.Count, jets.MeasuredCount, keptFluid.Groups,
            part ? props.All.Count(i => !i.Going) : 0, part ? toybox.Now.Length : 0, part && Client.IsGPosing ? dpsActors.DpsPoseActors().Count : null);
    }

    private void SayPicks(long frames) {
        if(pickCalls > 0) Log.Trace("perf", $"picks: {pickCalls} ({pickCalls / (double)frames * 100:0}% of frames), {pickBodiesSeen / (double)pickCalls:0.0} bodies and {pickPointsSeen / (double)pickCalls:0} skin points looked at each ({pickPatchesNear / (double)pickCalls:0} of {pickPatchesAll / (double)pickCalls:0} patches near the mouse)");
        pickCalls = pickBodiesSeen = pickPointsSeen = pickPatchesAll = pickPatchesNear = 0;
    }

    private bool[] DangleHands(nint actor) {
        var self = SelfActor()?.Address ?? 0;
        var remote = actor == self ? null : RemoteFor(actor);
        var handBusy = new bool[2];
        for(var side = 0; side < 2; side++) handBusy[side] = signArms.ContainsKey((actor, side)) ||
            (actor == self ? hands[side] != null : remote?.Hands[side] != null);
        return handBusy;
    }

    private void OpenSettings() => settingsWindow.IsOpen = true;
    /// <summary>Your settings have changed: written in a moment (SettingsStore.cs).</summary>
    internal void Save() {
        consents.AutoPrefsFollow();   // (a default changed: the auto pairs it wasn't changed for go along - ConsentRules.cs)
        ipcSettingsTouched = true;   // (IPC: whether they're other than they were, told - IpcGpose.cs)
        store.Changed();
    }

    private (bool You, bool Test, ActorOne? Actor) LogActor(nint who) {
        if(who == Objects.LocalPlayer?.Address || Client.IsGPosing && who == GposeSelfCopy()?.Address) return (true, false, null);
        if(copyForTests.Is(who)) return (false, true, null);
        foreach(var a in actorsShown) if(a.Address == who) return (false, false, a);
        return default;
    }

    private string? LogPair(nint who) => RemoteFor(who)?.Uid;

    /// <summary>Held or carried by you, or on a leash of yours (GPose: on any there).</summary>
    private MeasuredTie MeasuredTied(nint actor) {
        if(press?.Target.Actor == actor || hands[0]?.Actor == actor || hands[1]?.Actor == actor || carrying.CarryInvolves(actor)) return MeasuredTie.Held;
        foreach(var (_, line) in poseLeashesNow) if(line.Actor == actor) return MeasuredTie.Leashed;
        return LeashLineOf(actor) != null ? MeasuredTie.Leashed : MeasuredTie.None;
    }

    /// <summary>(UI) whoever a shot in the air could land on, and everyone in a DPS with you (before the first one).</summary>
    private nint[] MeasuredShotAt() {
        var shot = shotHits.People;
        if(shot.Count == 0 && scene.Dps.Count == 0) return [];
        var group = dpsSpeeds.Group();
        if(group.Count > 0) group.Add(SelfActor()?.Address ?? 0);
        return shot.Concat(group).Distinct().Where(a => a != 0 && ObjectAlive(a)).ToArray();
    }

    /// <summary>Every frame (UI): whoever's in something that's heard or felt, and what their voice goes by. What was counted is written now and then.</summary>
    private void UpdateMoans() {
        var now = clock.Elapsed.TotalSeconds;
        // (a hand's strokes are counted with no DPS on: not written for each)
        if(tally.Due(now, scene.Dps.Count == 0 ? 5 : 30)) WriteCounts();
        using var lent1 = Spare.Set(out HashSet<nint> inIt);
        // (the one with it in their mouth: no moans from that - their sucks and gags are its sounds)
        // (fingering her - or maybe, not known yet: from the fingers really in her, not the hand on its way - HandDps.cs)
        foreach(var (from, on, which, _) in scene.Dps) {
            if(!DpsLink.Hand(which) || (Fingered(from) == false && !scene.Dps.Anal(from, on, which)) || fingersInNow.Contains(from)) inIt.Add(from);
            if(which is not (2 or DpsLeftHand or DpsRightHand or DpsTits)) inIt.Add(on);
        }
        foreach(var (from, _, _, finger) in scene.Strokes) if(!finger || fingersInNow.Contains(from)) inIt.Add(from);   // (a stroke this game wasn't told the DPS of: a pair on themselves)
        foreach(var (_, on) in grabTitsNow) inIt.Add(on);   // (their breasts played with: they moan)
        foreach(var run in toyRuns) if(run.Active) inIt.Add(run.Receiver);   // (their toys buzzing on a remote - RemoteToy.cs)
        foreach(var (toyOn, toySpot) in toyPosing.Taken()) if(toySpot != 2) inIt.Add(toyOn);   // (a Toybox toy in them, a sleeve or the wand on them)
        if(testToy.Working is 0 or 1 && SelfActor() is { } propOn) inIt.Add(propOn.Address);   // (the test prop in you)
        // (a mouth busy - a shaft in it, or licking: no moans out of it, whatever's done to them meanwhile - in a 69, say;
        // its sucks, gags and licks are its sounds)
        foreach(var (from, on, which, _) in scene.Dps) if(which == 2 && from != on && on != 0) inIt.Remove(on);
        using var lent2 = Spare.Map(out Dictionary<nint, Voices.Person> people);
        foreach(var who in inIt)
            people[who] = new(Silent: !ObjectAlive(who) || LalaGuard(who), moanStrokeRates.GetValueOrDefault(who), SoloPaceOf(who),
                soloPace.ContainsKey(who) && SoloT(who) is >= 0 and < SoloBuild and var since ? SoloBuild - since : double.PositiveInfinity);
        voices.Update(people);
    }

    /// <summary>(The bone update, every frame, after the climax) everybody who's coming: their throbs.</summary>
    private void SoundThrobs() {
        if(SelfActor() is { } me && ClimaxOn) dpsSounds.Throbs(me.Address, climaxAt);
        foreach(var other in otherClimaxes) if(clock.Elapsed.TotalSeconds - other.At <= ClimaxLength) dpsSounds.Throbs(other.Actor, other.At);
    }

    /// <summary>(Every frame, UI) your heartbeat: only through a climax you've started - the DPS's, or your own - not one you're watching.</summary>
    private void SoundBeat() {
        if(SelfLalafell) return;
        if(SequenceYours) {
            var came = Array.FindIndex(TestSequence, part => part.Mode == 2);
            dpsSounds.Beat(clock.Elapsed.TotalSeconds - seqAt, SequenceBuild(), TestSequence[came].Length, TestSequence[came + 1].Length);
        } else if(SoloSeqOn) dpsSounds.Beat(clock.Elapsed.TotalSeconds - soloMine.At, SoloBuild, SoloCome, SoloRest);
    }
}
