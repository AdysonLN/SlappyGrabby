using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using FFXIVClientStructs.Havok.Animation.Rig;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>
/// Slappy &amp; Grabby: hold a key, then click a part of a character to slap it or hold the click to grab and pull it.
/// It springs back with a jiggle. Only you see it, unless sync is on (then players you paired with do too).
/// </summary>
public sealed partial class Plugin : IDalamudPlugin {
    private readonly SettingsStore store;
    private readonly DevKey devKey;
    private readonly Keys keys;
    private readonly Holds holds;
    private Holds.Slots hands => holds.ActingNow.Hands;
    private readonly HandModes handModes;
    private readonly LetGoOfAll letGo;
    private readonly HandDemo handDemo = new();
    private readonly HandDemoWindow handDemoWindow;
    private readonly StrokeFollow strokeFollow;
    private readonly KeyConditions keyConditions;
    internal Settings config => store.Mine;
    private Settings mainConfig => store.Mine;   // (yours, always)
    private readonly WindowSystem windows = new("GrabbySlappy");
    private readonly WindowSystem devWindows = new("GrabbySlappyDev");   // (the dev window: stays with the game's UI hidden)
    private readonly Perf perf;
    private readonly PerfWindowView perfWindow;
    private readonly WarmUp warmUp;
    private readonly FrameWatch frameWatch;
    private readonly Frames frames;
    private readonly Endings endings;
    private readonly FrameStart frameStart;
    private readonly DrawnDeltas drawnDeltas = new();
    // Whether anything may be drawn in the game's picture, and what went wrong with it (OverlayGate.cs). And all that's drawn there (Overlay.cs).
    private readonly OverlayGate picture = new();
    private readonly Overlay overlay;
    internal GhostPicture Ghosts { get; }
    private readonly HandPreviewPlan previewPlan = new();
    private readonly HandPlans handPlans;
    private readonly HandGrips handGrips;
    private readonly HandGrabs handGrabs;
    private readonly HandPreview handPreview;
    private readonly SettingsWindow settingsWindow;
    private readonly OptionsWindow optionsWindow;
    private readonly PluginLinks pluginLinks = new();
    private readonly DpsPosePage dpsPosePage;
    private readonly Wearables clothes = new();
    private readonly CageWindow cageWindow;
    private readonly DangleWindow dangleWindow;
    private readonly DevWindow devWindow;
    private readonly TuningWindow tuningWindow;
    private readonly IntroWindow introWindow;
    private readonly StatsWindow statsWindow;
    private readonly StatusNotes statusNotes;
    private readonly ServerInfoBar serverInfoBar;
    internal readonly CharacterStatus characterStatus;
    private readonly HiddenNamePlates hiddenNamePlates;
    private readonly TargetCircle targetCircle;
    private readonly HonorificTitle honorificTitle;
    private readonly PairEmotes pairEmotes;
    private readonly SignSelection signSelection;
    private readonly SignEdits signEdits;
    private readonly Signs signs;
    private readonly SignsWindow signsWindow;
    private readonly SignHandles signHandles;
    private readonly ExternalTiming externalTiming;
    private readonly AnimationSync animationSync;
    private readonly IpcSettingsChanges ipcSettingsChanges = new();
    private readonly Ipc ipc;
    private readonly Fight fight;
    private readonly FightWindow fightWindow;
    private readonly ToyRemote toyRemote;
    private readonly RemoteToyWindow remoteToyWindow;
    internal readonly Scene scene;
    private readonly ActorSettings actorSettings;
    private readonly ActorAnimations actorAnimations;
    private readonly ActorLooks actorLooks;
    private readonly Actors ownActors;
    private readonly ActorsPanel actorsPanel;

    private readonly Names names;
    private readonly Consents consents;
    private readonly HoldPoses holdPoses;
    private readonly SkinNow skinNow, ghostSkin;
    private readonly CreatureSkins creatures = new();
    private readonly LeashPoints leashPoints;
    private readonly Arms arms;
    private readonly ArmsTaken armsTaken;
    private readonly ArmsAhead armsAhead;
    private readonly FreeArms freeArms;
    private readonly HandFrame handFrame;
    private readonly HandReach handReach;
    private readonly HandOverlay handOverlay;
    private readonly LiveHands liveHands;
    private readonly MouthHands mouthHands;
    private readonly HandPoser handPoser, ghostPoser;   // (the hands you see; the ghost of the one under the mouse)
    private readonly PlacedHands placedHands;
    private readonly RenderOrder renderOrder;
    private readonly Ears ears = new(() => System.IO.Path.Combine(Interface.AssemblyLocation.DirectoryName ?? ".", "SlappyEars.dll"));
    private readonly SoundEngine sounds;
    private readonly AutoPairs autoPairs;
    internal readonly Pairs pairs;
    private readonly PairRoster pairRoster;
    private readonly HandsSync handsSync;
    private readonly LeashSync leashSync;
    private readonly HandAsking handAsking;
    private readonly StateIn stateIn;
    private readonly StateOut stateOut;
    private readonly RemoteStates remoteStates;
    private readonly RemoteHands remoteHands;
    private readonly PairList pairList;
    private readonly KnownCodes knownCodes;
    private readonly ServerLink serverLink;
    private readonly OnlineCount onlineCount;
    private readonly PairSounds pairSounds;
    private readonly PairPermissionsWindow pairPermissions;
    private readonly PairListView pairListView;
    private readonly SyncToolbar syncToolbar;
    private readonly InteractionStop interactionStop;
    private readonly Sounds soundPlayer;
    private readonly OwnObjects ownObjects;
    private readonly Companions companions;
    private readonly KissBones kissBones;
    internal readonly Kissing kissing;
    private readonly KissControls kissControls;
    private readonly KissFrame kissFrame;
    private readonly Hugging hugging;
    private readonly Undressing undressing;
    private readonly PartialUndressing partialUndressing;
    private readonly UndressControls undressControls;
    internal readonly Oral oral;
    private readonly PropPack propPack;
    private readonly Props props;
    private readonly PropHands propHands;
    private readonly HeldThings heldThings;
    private readonly PlacedProps placedProps;
    private readonly PlaceByGrab placeByGrab;
    private readonly PhoneInHand phoneInHand;
    private readonly PropGhost propGhost;
    private readonly Wrecks wrecks;
    private readonly Tumbling tumbling;
    private readonly BallGame ballGame;
    private readonly Throwing throwing;
    private readonly PropHandles propHandles;
    private readonly PropsWindow rpWindow;
    private readonly PropBubbles propBubbles;
    private readonly PropWaits propWaits = new();
    private readonly PropDoings propDoings;
    private readonly PropOwners propOwners;
    private readonly PropSharing propSharing;
    private readonly FlameDrag flameDrag = new();
    private readonly PropOffers propOffers;
    private readonly PropMessages propMessages = new();
    private readonly PropWords propWords;
    private readonly PlainModels plainModels;
    private readonly PropsFrame propsFrame;
    private readonly PropBench propBench;
    private readonly PropEffects propEffects;
    private readonly DrinkColour drinkColour;
    private readonly StandInLooks standInLooks;
    private readonly StandIns standIns;
    private readonly StandInsFrame standInsFrame;
    private readonly LooseModels looseModels;
    private readonly PropModels propModels;
    private readonly HeldPlayers heldPlayers;
    private readonly LedAnimation ledAnimation;
    private readonly Leading leading;
    private readonly Following following;
    private readonly WalkSync walkSync;
    private readonly HoldHandsKey holdHandsKey;
    private readonly HandInHand handInHand;
    private readonly HoldHandsWindow holdHandsWindow;
    private readonly TailDrag tailDrag;
    private readonly Leashes leashes;
    private readonly Balloons balloons;
    private readonly LeashCommands leashCommands;
    private readonly LeashYanks leashYanks;
    private readonly LeashReach leashReach;
    private readonly LeashMouse leashMouse;
    private readonly LeashArms leashArms;
    private readonly LeashRopes leashRopes;
    private readonly Walker walker;
    private readonly WeaponFollow weaponFollow;
    private readonly PropFaces propFaces;
    private readonly HeldFaces heldFaces;
    private readonly PoseExport poseExport;
    private readonly GposeStyles actorStyles;
    private readonly GposeSession gposeSession;
    private readonly GposeHandPoser gposeHandPoser;
    private readonly GposeWindow gposeWindow;
    private readonly FacePoseExport facePose;
    internal readonly Faces faces;
    private readonly ToysOnBodies toysOnBodies;
    private readonly ToyPosing toyPosing;
    private readonly Toybox toybox;
    private readonly ToyboxWindow toyboxWindow;
    private readonly MainTiles quickTiles;
    private readonly QuickBar quickBar;
    private readonly QuickBarWindow quickBarWindow;
    private readonly QuickBarView quickBarView;
    private readonly OwnToys ownToys;
    private readonly ToysFrame toysFrame;
    private readonly FilesAhead filesAhead = new();
    private readonly Grips grips = new();
    private readonly Crouching crouching;
    private readonly CrouchFrame crouchFrame;
    private readonly Stances stances;
    private readonly CarryPoser carryPoser;
    private readonly Carrying carrying;
    private readonly CameraZoom cameraZoom;
    private readonly PovHead povHead;
    private readonly Phone phone;
    private readonly PhoneBodies phoneBodies;
    private readonly PhonePoser phonePoser;
    private readonly PhoneToolbar phoneToolbar;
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
    private readonly Leans leans;
    private readonly LeanAgain leanAgain;
    private readonly LeanPoses leanPoses;
    private readonly LeanPlans leanPlans;
    private readonly LeanView leanView;
    private readonly LeanPicker leanPicker;
    private readonly LeanPreview leanPreview;
    private readonly LeanHandles leanHandles;
    private readonly LeanFrame leanFrame;
    private readonly LegHandles legHandles;
    private readonly StandingBody standing;
    private readonly PassedOut passedOut;
    private readonly PassedOutBubble passedOutBubble;
    private readonly OpenMouths openMouths;
    private readonly Tally tally;
    private readonly StatCounts statCounts;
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
    private readonly ShaftOpening shaftOpening;
    private readonly Climaxes climaxes;
    private readonly ClimaxHearts hearts;
    private readonly Sequence sequence;
    private readonly TimelineRecorder timeline;
    private readonly TimelineWindow timelineWindow;
    internal readonly MeasuredTips measuredTips;
    private readonly SurfaceLook surfaceLook;
    private readonly HandleScreen handleScreen;
    private readonly HandleGhost handleGhost;
    private readonly Grabbing grabbing;
    private readonly Interaction interaction;
    private readonly BodyCommands bodyCommands;
    private readonly NamedCommands namedCommands;
    private readonly SwitchCommands switchCommands;
    private readonly CommandKeys commandKeys;
    private readonly SlashCommands slashCommands;
    private readonly PerfScene perfScene;
    private readonly Moaning moaning;
    private readonly GrabCircles grabCircles;
    private readonly SkinPicker skinPicker;
    private readonly SkinDots skinDots;
    private readonly GrabMesh grabMesh;
    private readonly SlapImpacts slapImpacts;
    private readonly SlapBack slapBack;
    private readonly RestingHands restingHands;
    private readonly MouseOwner mouseOwner = new();
    private readonly DpsSpeeds dpsSpeeds;
    private readonly BreastShape breastShape;
    private readonly Tits tits;
    private readonly GrabbedBreasts grabbedBreasts = new();
    private readonly GrabTits grabTits;
    private readonly MilkKey milkKey;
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
    private readonly DpsFingers dpsFingers;
    private readonly HandDps dpsHands;
    private readonly HandDpsEdit handDpsEdit;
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
    private readonly KeptFluid keptFluid;
    private readonly KeptFluidSync keptFluidSync;
    private readonly FluidClean fluidClean;
    private readonly Puddles puddles;
    private readonly Sweeps sweeps;
    internal readonly LineUps lineUps;
    private readonly SceneAligns sceneAligns;
    private readonly EmoteRecorder emoteRecorder;
    private readonly FaceRecorder faceRecorder;
    private readonly FaceCapture capturedFaces;
    private readonly ArmsHeldBack armsHeldBack;
    internal readonly IdleFaceWindow faceWindow;
    private readonly IdleWearers idleWearers;
    private readonly FaceReasons faceReasons;
    private readonly FaceCaptureWindow faceCaptureWindow;
    private readonly ClimaxCapture climaxCapture;
    private readonly ExpressionCapture expressionCapture;
    private readonly SnapWatch snapWatch;
    private readonly JitterWatch jitterWatch;
    private readonly HeadWatch headWatch;
    private readonly FloorDebug floorDebug;
    private readonly TestCopy copyForTests;
    private readonly LooseChains looseChains;
    private readonly Springs springs;
    private readonly HairFalls hairFalls;
    private readonly Dangles dangles;
    private readonly Cages cages;
    private readonly Knots knots;

    public Plugin(IDalamudPluginInterface pluginInterface) {
        // ---- the services, the settings, who's a pair
        if(pluginInterface.Create<Services>() == null) throw new InvalidOperationException("Couldn't load Dalamud's services.");
        Skeletons.UseActing(static () => (Acting.Current?.Actor, GposeSession.Puppet));
        UseBodyGuards(static () => Acting.Current?.Actor != null || GposeSession.GposePuppetOn ? SelfActor() : null,
            static who => PassedOut.Is(who) || PassedOut.Me);
        Background.Failed = (name, ex) => Log.Error(ex, $"[background] '{new OurText(name)}' failed");
        store = new SettingsStore(Interface.ConfigFile.FullName, () => actorSettings!.ToSave(), () => pairList!.SyncFileNow(), line => Log.Error($"{new Instead(line, "[settings] couldn't be saved")}"));
        devKey = new DevKey(mainConfig);
        var graphics = new PerfGraphics();
        perf = new Perf(mainConfig, graphics, () => perfScene!.Doing(), part => perfScene!.Count(part), frames => skinPicker!.SayPicks(frames), () => (viewSize, warmUp!.Note));
        autoPairs = new AutoPairs(mainConfig);
        pairs = new Pairs(who => companions!.PairOfCopy(who));
        pairRoster = new PairRoster(mainConfig, autoPairs, pairs);
        pairList = new PairList(store, pairRoster, Save, () => soundPlayer!.Clear());
        knownCodes = new KnownCodes(mainConfig, filesAhead, pairs.ByIdent, pairRoster, pairs.NameOf, Save);

        // ---- the keys, the scene, who holds, carries or leans on whom
        keys = new Keys(config);
        keyConditions = new KeyConditions(config);
        letGo = new LetGoOfAll(keys);
        var kissStances = new Dictionary<nint, KissStance>();
        var handsPosedNow = new Dictionary<nint, HashSet<int>>();
        scene = new Scene(kissStances, handsPosedNow);
        handFrame = new HandFrame(scene, handsPosedNow, StartLowered, RememberLowered);
        ledAnimation = new LedAnimation(note => companions!.CloneSay(note));
        holds = new Holds(pairs.For, who => leading!.ForgetLed(who), hold => handGrips!.StartGrip(hold, hold.Part.SurfaceWorld),
            pairs.All, who => companions!.PairOfCopy(who), who => leading!.FaceNow(who));
        leans = new Leans(mouseOwner, SelfActor);
        handModes = new HandModes(mainConfig, keys, holds, leans, () => grabbing!.ForgetHandPress());
        holdPoses = new HoldPoses(holds, GposeSession.GposeOriginalOf, who => companions!.PairOfCopy(who), pairs.For, pairs.IdentOf);
        carryPoser = new CarryPoser(scene, new(who => companions!.PairOfCopy(who), GposeSession.GposeCopyOf, who => companions!.CopyOf(who, swappedOnly: true)),
            new(who => phonePoser!.CarryPhoneSide(who), who => phonePoser!.Placed(who),
                (model, who, at, turn) => phonePoser!.PlacePhone(model, who, at, turn), NoteLowered),
            () => handPoser!, FightRestBones);
        var leashLines = new List<LeashLine>();
        Func<nint, bool> localOne = who => ownActors!.IsLocal(who);
        var participants = new Consents.Participants(pairs.For, who => companions!.PairOfCopy(who), pairs.NameOf, pairs.IdentOf, who => names!.Who(who), pairs.IsPlayer, pairRoster.IsPair, localOne, () => devKey.StrangersTest, remote => handAsking!.IAsk(remote), who => holdHandsKey!.LetGoOf(who));
        consents = new Consents(mainConfig, pairs.ByCode,
            new(() => pairRoster.Uid, pairRoster.Peers, pairs.ByIdent, KnownCodes.PinDays, pairList.AutoPrefFor, pairList.AutoPrefMake, pairList.AutoPrefAs, pairList.AutoPrefForUid, pairList.AutoPrefMakeForUid),
            participants,
            new(leashLines, line => leashes!.FreeFor(line), line => leashes!.TakeOff(line, quiet: true), () => walker!.Unlock()), Save);
        var carryPeople = new Carrying.CarryPeople(pairs.For, pairs.IdentOf, pairs.NameOf, pairRoster.UidHere, who => companions!.PairOfCopy(who), who => companions!.RealOf(who),
            who => companions!.IsNpcCopy(who), who => leading!.LedKey(who), localOne, pairs.IsPlayer, SelfRiding, () => NoFollowHere, () => tailDrag!.Dragged?.Name);
        carrying = new Carrying(mainConfig, scene, holds, pairs.ByCode, pairs.ByIdent, carryPoser, carryPeople, consents, Save);
        actorSettings = new ActorSettings(mainConfig, scene, pairs.For, (actor, mirror) => actorStyles!.RebuildStyle(actorSettings!, actor, mirror));
        weaponFollow = new WeaponFollow(scene, perf.Time, ex => frames!.Lists?.Bones.Say("weapons couldn't be noted", "weapons", ex));
        names = new Names(pairs, actorSettings, who => copyForTests!.Is(who), () => ownActors!.Shown);

        // ---- faces, crouching, kisses, what's counted and recorded
        heldFaces = new HeldFaces(scene, pairs.ByCode);
        poseExport = new PoseExport(filesAhead);
        facePose = new FacePoseExport(mainConfig, Save);
        faces = new Faces(facePose, (who, at, receiver) => voices!.Peak(who, at, receiver), (who, face) => drool!.OnFace(who, face));
        crouching = new Crouching(new(() => SelfActor()?.Address ?? 0, () => ownActors!.Shown, who => pairs.For(who)?.Crouching.Crouch ?? 0f),
            (who, level, first) => stances!.LegsByHand(who, level, first), () => clock.Elapsed.TotalSeconds);
        phoneBodies = new PhoneBodies(scene, crouching, who => kissing!.InPose(who));
        unsafe {
            cages = new Cages(() => mainConfig.Cages, pairs.For, who => actorSettings.SceneMode && actorSettings.Own(who) is { } own ? own : null, actorSettings.Of, HipFrame);
            var moves = new SkinMoves { Crouched = crouching.Shifts, CrouchedHung = crouching.Hung, PhoneDrawn = phoneBodies.PhoneDrawn, PhoneHung = phoneBodies.PhoneHungShift };
            skinNow = new SkinNow(moves);
            ghostSkin = new SkinNow(moves);
            looseChains = new LooseChains(config, holds, pairs.All, crouching, skinNow, moves, (actor, zone) => grabbing!.MouseOn(actor, zone));
            hairFalls = new HairFalls(looseChains);
            kissBones = new KissBones(mainConfig, actorSettings, NoteLowered);
            stances = new Stances(kissStances, scene, crouching, holds, skinNow,
                new(mainConfig, pairs.For, actorSettings.Of, () => ledAnimation.SelfSwim() != 0 || lineUps!.Placed),
                new(who => kissing!.Weight(who), (who, since) => oral!.LegWeight(who, since), () => kissing!.GposeNoCrouch), kissBones.KissDone, perf.Time);
            leaning = new Leaning(crouching, scene, new(kissBones.LipsClicked, scene.InCarryPose),
                new(stances.LeanLegs, (who, body, pose, headWas, touched) => mouthHands!.BowUnderLips(who, body, pose, headWas, touched),
                    (who, body, pose, headWas, touched) => mouthHands!.TurnUnderLips(who, body, pose, headWas, touched), kissBones.KissDone, Stances.EaseLick), perf.Time);
        }
        tally = new Tally(mainConfig);
        statCounts = new StatCounts(mainConfig, tally, filesAhead, Save);
        kissing = new Kissing(mainConfig, scene, holds, crouching, leaning, stances, skinNow, kissBones, pairs.For, statCounts.Count);
        Func<nint, AnimBy> animByOther = actor => animationSync!.AnimByOther(actor);
        dpsSpeeds = new DpsSpeeds(scene, pairs.ByCode, pairs.For, actorSettings.StyleOf, animByOther);
        arms = new Arms(new() {
            Free = (who, side) => armsTaken!.Free(who, side), MayLean = who => armsTaken!.MayLean(who), Kissing = kissing.InPose, Holding = who => armsTaken!.Holding(who), Riding = SelfRiding }, skinNow);
        emoteRecorder = new EmoteRecorder(scene, crouching, SelfActor, actor => holds.AnyHand || kissing.InPose(actor), () => (config.DangleParts & LooseAll) != 0);
        faceRecorder = new FaceRecorder(scene, SelfActor);
        capturedFaces = new FaceCapture(faces, heldFaces, SelfActor);
        expressionCapture = new ExpressionCapture(SelfActor, who => faces.Of(who) != null);

        // ---- what's watched, and the frame itself
        var people = new WatchPeople(SelfActor, names.Who, pairs.NameOf);
        var poses = new WatchPoses(kissing.Weight, () => leashArms!, phoneBodies.InPhonePose);
        snapWatch = new SnapWatch(scene, people, poses, stances.BowToHands, () => kissControls!.Mine.Spot?.Actor ?? 0, () => hands, () => handModes.Locked);
        jitterWatch = new JitterWatch(scene, crouching, people, poses, stances.BowingToHands, SideName);
        headWatch = new HeadWatch(scene, crouching, people, poses, new(traces => oral!.Traces(traces), who => dpsBender!.Metres(who, out var eased) ? eased : null, who => dpsBender!.MetresRaw(who, out var raw) ? raw : null, leaning.LipsNow, who => openMouths!.Now(who)), Seated);
        floorDebug = new FloorDebug(people, FloorUnder, CumFloor, () => UiScale);
        renderOrder = new RenderOrder((hook, a1, a2, a3, a4) => frames!.OnRender(hook, a1, a2, a3, a4));
        cameraZoom = new CameraZoom(() => phoneCamera!.Held, () => clock.Elapsed.TotalSeconds);
        povHead = new PovHead(mainConfig, () => SelfActor()?.Address ?? 0);

        // ---- sounds, liquids, the models we bring, the picture
        sounds = new SoundEngine(() => clock.Elapsed.TotalSeconds, new SoundClips(() => clock.Elapsed.TotalSeconds, SoundClips.ReadClip, Sounds.ClipBad), AudioSessions.WhereTo,
            (what, ex) => Log.Warning($"[sound] {new OurText(what)}: {ex}"), SoundOutput.LowDelay, SoundOutput.Plain) { Last = ears.Behind };
        pairSounds = new PairSounds(mainConfig, pairRoster.SenderOf, pairList.AutoConfigured);
        var voiceTakes = new VoiceTakes(sounds.Clips);
        soundPlayer = new Sounds(mainConfig, sounds, scene, pairSounds, voiceTakes, () => propEffects!.Loops());
        var whose = actorSettings;
        knots = new Knots(whose);
        cumGroup = new CumGroup(mainConfig, pairs.ByCode, new() { Pair = pairs.For, Refused = consents.TouchRefused, Allowed = consents.PairTouchAllowed, Ident = pairs.IdentOf, Name = pairs.NameOf, NotHere = () => NoFollowHere });
        fluidLooks = new FluidLooks(whose);
        keptOwners = new KeptOwners(() => copyForTests!.Address);
        shotHits = new ShotHits(skinNow, () => config.MeasuredSpots, () => consents.ShotRefusals);
        cumEyes = new CumEyes(() => config);
        ownObjects = new OwnObjects(() => renderOrder.Hooked, () => clock.Elapsed.TotalSeconds);
        companions = new Companions(ownObjects, holds, () => config.NpcsThroughTeleports, localOne, actor => balloons!.FloatsOff(actor), new() {
            SelfSwim = ledAnimation.SelfSwim, MovementTimeline = ledAnimation.MovementTimeline, At = who => leading!.LedAt(who),
            SetCopyLift = (copy, lift) => leading!.SetCopyLift(copy, lift), ReleaseOriginal = (who, pair) => leading!.ReleaseOriginal(who, pair),
            LeadCopy = (from, to, lift) => leading!.LeadCopy(from, to, lift), Arrived = (copy, at, turn, trip) => leading!.CopyArrived(copy, at, turn, trip),
            Moved = (from, to) => {
                carrying.CarryRetarget(from, to);
                holds.Retarget(from, to);
                leashes!.Moved(from, to);       // (the copy's on the leash now, or the real one again)
                balloons!.Retarget(from, to);   // (the copy floats on where the real one was - the real one isn't let go of, floating off)
            },
            Gone = who => leading!.ForgetLed(who),
        });
        propPack = new PropPack(look => plainModels!.RpBakePaths(look), () => standInLooks!.BasePaths, name => standInLooks!.Resource(name));
        standInLooks = new StandInLooks(whose, filesAhead, propPack, () => clock.Elapsed.TotalSeconds);
        standIns = new StandIns(standInLooks, ownObjects, who => propsFrame!.Room.None(who), companions.Unparent, names.Who);
        var looks = new LooseLooks(mainConfig, filesAhead, propPack, standInLooks);
        looseModels = new LooseModels(ownObjects, () => clock.Elapsed.TotalSeconds, () => renderFrame,
            new(looks.LooseZone, looks.LooseMay, looks.LooseReady, looks.LooseDoubt, looks.LooseFilesGone, looks.LooseGiven, propPack.Has, (owner, slot) => standIns.Of(owner, slot) != 0, (owner, slot) => drinkColour!.Arrived(owner, slot), looks.LooseBack, () => props!.Tests() > 0, LooseLooks.LooseWrong,
                model => plainModels!.RpBakeLoaded(model), model => plainModels!.Released(model), (look, why) => plainModels!.RpBakeFails(look, why)));
        propModels = new PropModels(mainConfig, ownObjects, looseModels, looks, standIns);
        var keptDrawing = new KeptDrawing(keptOwners, skinNow, propModels, new() { SkinSpotNow = shotHits.SkinSpotNow, ShotLook = fluidLooks.CumShotLook, ShotUntil = () => shots!.Until });
        keptFluid = new KeptFluid(mainConfig, keptOwners, keptDrawing, fluidLooks, new() { Settings = () => config, ShooterOf = ShotHits.ShooterOf, CleanFluids = (who, of) => fluidClean!.CleanFluids(who, of), UpdateSweeping = now => sweeps!.UpdateSweeping(now) });
        sweeps = new Sweeps(pairs.ByCode, scene, (at, reach) => keptFluid.SweepFloor(at, reach) | flood!.SweepFlood(at, reach));
        puddles = new Puddles(mainConfig, pairs.ByCode, keptFluid, fluidLooks, sweeps.SweptHere);
        plaps = new Plaps(whose, soundPlayer);
        voices = new Voices(whose, voiceTakes, soundPlayer, plaps, faces.Impact, faces.Heard);
        dpsSounds = new DpsSounds(mainConfig, soundPlayer, new RecordedSounds(), who => shaftOpening!.PenisTipWorld(who, false, out var end, out _) ? end : null);
        soundRows = new DpsSoundRows(mainConfig, voiceTakes, soundPlayer);
        overlay = new Overlay(picture, () => GhostPicture.Drawing(mainConfig, picture), () => GhostPicture.Previews(mainConfig), () => perf.Measuring, graphics);
        Ghosts = new GhostPicture(mainConfig, picture, overlay, () => frames!.Lists != null);
        warmUp = new WarmUp(mainConfig, store, sounds, ledAnimation, sweeps, heldFaces, keyConditions, clothes, phoneCollision);
        frameWatch = new FrameWatch(perf, warmUp);
        frames = new Frames(mainConfig, warmUp, frameWatch, perf, overlay, renderOrder, stances, () => pairEmotes!.Stop());

        // ---- what's under the mouse, kisses, hugs, undressing
        skinPicker = new SkinPicker(config, skinNow, handDemo, perf, () => UiScale, pairRoster.IsPair, consents.HairRefused,
            new(() => grabbing!.PickHandNow, () => grabbing!.PickCandidates, who => grabbing!.SlidesOnSelf(who),
                who => grabbing!.GrabOnSkin ? 0 : leans!.ArmsOf(who), hand => grabbing!.ArmsNotThere(hand)));
        kissControls = new KissControls(mainConfig, keys, scene, holds, companions, heldFaces, leaning, soundPlayer, consents, participants,
            pairs.All, pairs.ByIdent, () => InPvPMatch, skinPicker.PickForKiss, Save);
        hugging = new Hugging(mainConfig, holds, companions, names, pairs.IdentOf, Allowed, () => InPvPMatch, statCounts.Count);
        undressing = new Undressing(mainConfig, skinNow, statCounts.Count, () => partialUndressing!.PutPartsBack());
        partialUndressing = new PartialUndressing(mainConfig, undressing, consents, statCounts);
        undressControls = new UndressControls(mainConfig, keys, holds, undressing, consents, participants, pairs.ByCode, () => InPvPMatch, partialUndressing);

        // ---- the phone, and what's done for its picture
        phoneCamera = new PhoneCamera(mainConfig, way => phone!.SelfieAimedWay(way), cameraZoom.LetGo);
        phoneFlipCamera = new PhoneFlipCamera(mainConfig, () => phone!.FlipSelfie());
        phoneShape = new PhoneShape(mainConfig);
        phoneCaption = new PhoneCaption(mainConfig, Save);
        phoneLight = new PhoneLight(mainConfig, ownObjects);
        phoneSnap = new PhoneSnap(() => phone!.IsOut, () => phone!.ShotOnScreen(), phoneCaption, soundPlayer);
        photoKey = new PhotoKey(() => phone!.PhotoKeyOurs(), () => phone!.PhotoKeyMayKeep(), phoneSnap.Ask);
        unsafe { copyForTests = new TestCopy(ownObjects, ObjectAt, new((copy, source) => ApplyLook(copy, LookOf(source)), companions.LinkCopy), () => fight!.SparringStillThere()); }
        phoneCrowd = new PhoneCrowd(mainConfig, standIns.IsOne);
        unsafe {
            crowdLooks = new CrowdLooks(phoneCrowd, scene, new() {
                Busy = who => phoneBodies.CrowdBusy(who), HipsFree = phoneBodies.PhoneHipsFree,
                TurnHips = (body, pose, hips, turn, touched) => phonePoser!.TurnHips(body, pose, hips, turn, touched),
                TurnFace = (actor, body, pose, neck, head, lens, chest, touched, share) => phonePoser!.FaceLens(actor, body, pose, neck, head, lens, chest, touched, share),
                TurnEyes = (actor, at, weight, held, skull, restHead) => phonePoser!.LookEyesAt(actor, at, weight, held, skull, restHead),
                Turned = phoneBodies.NotePhoneTurn,   // (a hand on them: put on them as they're turned - PhoneHands.cs)
                Forget = phoneBodies.ForgetCrowdFace,
            });
        }
        fluidPick = new FluidPick(skinNow, whose, Save, SkinPointsNow);
        drool = new Drool(mainConfig, whose, faces, fluidPick, propModels, phoneCrowd.Of, () => actorSettings.Editing, () => interaction!.OverlayUp,
            (who, yours) => { if(!yours && actorSettings.EditingAnActor) actorStyles!.RebuildStyle(actorSettings, who); else Save(); });
        var (lists, droolSpots) = (new PickList(), drool.ForPhone());
        wornFace = new WornFace(mainConfig, Save, droolSpots.Drop);
        signSelection = new SignSelection(mainConfig, devKey.IsDev);
        signEdits = new SignEdits(mainConfig, holds, phoneCrowd, mouseOwner, pairs.For, Save);
        phoneFaces = new PhoneFaces(mainConfig, wornFace, heldFaces, signSelection, signEdits, Save);
        crowdList = new CrowdList(mainConfig, phoneCrowd, wornFace, lists, droolSpots, signSelection, signEdits, Save);

        // ---- shots, and the actors of your own
        cumAim = new CumAim(scene, keptOwners, new() {
            ClimaxOn = () => climaxes!.ClimaxOn, ShotTargets = () => shots!.ShotTargets(), PoseActors = () => dpsActors!.DpsPoseActors(),
            SkinPoints = (actor, cloud, points) => SkinPointsNow(actor, cloud, points), LocalOrPair = who => localOne(who) || pairs.For(who) != null,
            HeartActor = () => hearts!.HeartGposeActor(), BuildFor = Tits.TitsBuildFor,
            Other = who => climaxes!.AimOther(who), Solo = (me, now) => climaxes!.AimSolo(me, now),
        });
        shots = new Shots(scene, copyForTests, pairs.ByCode, cumGroup, fluidLooks, keptFluid, floorDebug, shotHits, cumAim, cumEyes, propModels, new() {
            Tip = (nint from, nint me, out Vector3 at, out Vector3 dir) => shaftOpening!.ShotTip(from, me, out at, out dir),
            SelfCopy = () => actorSettings.GposeSelfCopy()?.Address, AddComing = list => climaxes!.AddComing(list),
            CumOn = () => mainConfig.CumOn, CageSquirtMode = cages.CageSquirtMode, Caged = who => cages.CageOf(who) != null,
        });
        keptFluidSync = new KeptFluidSync(mainConfig, keptFluid, keptOwners, cumEyes, shots, companions, names, pairRoster, fluidLooks.CumShotLook);
        var penumbra = new ActorPenumbra();
        var actorList = new List<ActorOne>();
        actorAnimations = new ActorAnimations(actorList, penumbra);
        actorLooks = new ActorLooks(actorList, actorAnimations, penumbra, ownObjects, () => clock.Elapsed.TotalSeconds, () => ownActors!.ActorsChanged());

        // ---- leashes, leading and walking
        heldPlayers = new HeldPlayers(() => clock.Elapsed.TotalSeconds, who => WalkSync.SaysWhere(pairs.For(who)), who => leading!.IsLed(who), companions.CloneSay);
        leashes = new Leashes(mainConfig, companions, carrying, pairs.All, consents.LeashVisible, consents.LeashAcceptedBy,
            pairs.For, GposeSession.GposeCopyOf, leashLines,
            names, pairs.NameOf, soundPlayer, holder => propModels.Hide(holder, 0), () => statCounts.Count(ref config.StatLeashesClipped));
        balloons = new Balloons(mainConfig, leashes, companions, pairs.IsPlayer,
            (nint holder, int side, out System.Numerics.Vector3 hand) =>
                leashRopes!.FistDrawn(holder, side, phoneBodies.PhoneTurned(holder) || phonePoser!.InCarry(holder), out hand) || leashArms!.FistPoint(holder, side, out hand, out _));
        leashCommands = new LeashCommands(mainConfig, leashes, balloons, carrying, holds, holdPoses, consents, companions, pairs.All,
            names, pairs.NameOf, soundPlayer, Save, () => phone!.PutAway(), (holder, leashed) => leashRopes!.SayIfNoLeashMinion(holder, leashed));
        var leadPeople = new Leading.People(pairs.For, pairRoster.IsPair, localOne, pairs.IdentOf, pairs.NameOf, pairs.IsPlayer, () => devKey.StrangersTest, who => handAsking!.WalkAgreedWith(who),
            remote => handAsking!.WalkAgreed(remote), consents.LeashCrossed, () => following!.Owner);
        handPlans = new HandPlans(mainConfig, holds, previewPlan, looseChains, side => propDoings!.RpHandFull(side));
        var handActions = new Leading.HandActions((hold, at) => handGrips!.StartGrip(hold, at), real => holdHandsKey!.Stop(real),
            handPlans.HandReaches, () => tailDrag!.Dragged, why => tailDrag!.Stop(why));
        leading = new Leading(mainConfig, holds, holdPoses, carrying, companions, heldPlayers, ledAnimation, perf, pairs.ByCode, pairs.ByIdent, leadPeople, handActions,
            leashes, looseChains, () => config.LeashPlaceNow && devKey.IsDev());
        walker = new Walker(mainConfig, Save, new(() => config, () => grabbing!.GrabApproaching(), leading.ClaimLead), ledAnimation.SelfSwim, companions.CloneSay);

        // ---- where on a body things are, and what moves there
        measuredSpots = new MeasuredSpots(() => config.MeasuredSpots, (actor, which) => holeSpots!.For(actor, which),
            (nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way, out Vector3 mid, out Vector3 inside, out Vector3 midBy, out Vector3 insideBy) =>
                holeSpots!.World(actor, which, hole, out at, out way, out mid, out inside, out midBy, out insideBy));
        leashPoints = new LeashPoints(whose, skinNow, measuredSpots, creatures);
        penisModes = new PenisModes(actorSettings, cages, pairs.For);
        shaftTips = new ShaftTips(actorSettings, penisModes, SettingsDefaults);
        measuredTips = new MeasuredTips(mainConfig, penisModes, cages, shaftTips,
            who => shaftOpening!.PenisTipWorld(who, false, out var end, out var way, bare: true) ? (end, way) : null);
        openMouths = new OpenMouths(whose);
        holeFits = new HoleFits(() => config.HolesFit, measuredSpots, (actor, cloud, points, which, keep) => SkinPointsNow(actor, cloud, points, which: which, keep: keep));
        openHoles = new OpenHoles(whose, scene, holeFits);
        mouthSounds = new MouthSounds(whose, openMouths, voices, plaps, soundPlayer, tally, who => oral!.SetOf(who).LickVolume, actor => toyPosing!.IsStandIn(actor), faces.Impact);
        var propKeys = new PropKeys();
        props = new Props(propPack, mainConfig, new(() => SelfActor()?.Address ?? 0, () => propHands!, RpSceneMade, propKeys.Host, said => propDoings!.Say(said)));
        PropThroats.Others throats;   // (what a swallow asks, and how the neck is written: as the mouth is)
        unsafe { throats = new(openMouths.ThroatBusy, FarFromCamera, PosedBones.PutBack, PosedBones.Write); }
        propFaces = new PropFaces(() => props.Scene, () => props.Count > 0, who => idleWearers!.FaceElsewhere(who),
            new((body, who, index, current) => phonePoser!.StartAfterPhone(body, who, index, current),
                (body, who, index, start, result, touched) => phonePoser!.RememberAfterPhone(body, who, index, start, result, touched),
                (who, index) => phonePoser!.PosedByOthers(who, index),
                (who, at, weight, furthest, skull, restHead) => phonePoser!.TurnEyesTo(who, at, weight, furthest, skull, restHead),
                (who, skull, restHead) => phonePoser!.EyesOnLensAgain(who, skull, restHead)), throats);
        ownToys = new OwnToys(() => config, Save, from => toyPosing!.ToyFrom(from));   // (before the jiggles: they tell it)
        var shaftWear = new ShaftWear();
        jiggles = new Jiggles(whose, new Reactions(whose, JiggleRandom), plaps, voices, tally, mouthSounds,
            new(ownToys.ToyDepthNote, ownToys.ToyStrokeNote, ownToys.ToyHitNote), actor => toyPosing!.IsStandIn(actor), who => shaftWear.Of(who).BulgeBone, CarryLooseWithin);
        placedHands = new PlacedHands(handFrame, NoteLowered);
        springs = new Springs(config, holds, placedHands, looseChains, (actor, zone) => grabbing!.MousePulls(actor, zone));
        grabCircles = new GrabCircles(config, companions, looseChains, holds, NearYou, who => pairRoster.IsPair(who) || devKey.StrangersTest || localOne(who), consents.HairRefused, () => grabbing!.PressedPart?.Actor ?? 0);
        grabMesh = new GrabMesh(config, perf, () => UiScale, skinPicker.MeshPick, skinPicker.SkinTarget);
        skinDots = new SkinDots(holds, grabMesh, skinNow);
        var slapsFelt = new System.Collections.Concurrent.ConcurrentQueue<Action>();   // (felt in the bone update, with the rest that jiggles)
        bellies = new Bellies(jiggles.JiggleFill, mainConfig, pairs);
        // (what's told of the props to what they do beside being there)
        var propsSeen = new PropsSeen(props, () => propFaces.Mouths.Known, propFaces.Mouths.LipsOf, who => propsFrame!.Sight.Unseen(who), props.Holder,
            (who, side) => propHands!.RpArmOf(who, side) is { } arm && arm.Weight > .3f ? (arm.WristWorld, arm.FingersWorld) : null, RagAround.RpHits);
        var shown = new PropPicture(overlay, Ghosts.GhostHostReady, () => Ghosts.PictureOn, () => picture.Smoke.On(Environment.TickCount64), () => picture.Screen.On(Environment.TickCount64), () => viewSize);
        var air = new SmokeAir(new Random());
        var flash = new PropFlash(props, () => propPack.Rigs, new(who => propModels.By(who, RpFlashSlot), PropBones.Put, ObjectAlive));
        var heard = new PropSounds(propsSeen, sounds, new((name, at, volume, far, source) => soundPlayer.Play(name, at, volume, far: far, source: source), pairSounds.Allow, () => config.SoundVolume * soundPlayer.GameVolume(), soundPlayer.From, soundPlayer.Clip),
            () => config.RpSounds, air.Chance);
        propEffects = new PropEffects(propsSeen, shown, air, flash, heard, () => config.RpSmoke);
        breastShape = new BreastShape(scene, whose, (actor, cloud, points, only, which) => SkinPointsNow(actor, cloud, points, only, which: which));
        holeSpots = MakeHoleSpots();
        oral = new Oral(scene, whose, kissing, crouching, leaning, holeSpots, openMouths, openHoles, perf, HandPoser.RubbingTip, HandPoser.FingerShapeUnit,
            pairs.For, mine => dpsRates!.OralMine(mine), owner => climaxes!.Of(owner).Shot(clock.Elapsed.TotalSeconds) is { Inside: true });

        // ---- DPS
        dpsPick = new DpsPick(scene, holeSpots, who => dpsActors!.GposeActorName(who), (actor, cloud, points) => SkinPointsNow(actor, cloud, points), Save, actor => actorStyles!.RebuildStyle(actorSettings, actor));
        var dpsPeople = new DpsSession.People(pairs.For, pairs.IdentOf, pairs.NameOf, pairRoster.UidHere);
        shaftNotes = new ShaftNotes(jiggles, openHoles, openMouths);
        testToy = MakeTestToy();
        dpsFingers = new DpsFingers(scene, testToy, penisModes, pairs.For);
        var dpsBody = new DpsSession.BodyOf(oral.LickOf, dpsFingers.Fingered, dpsFingers.FingeredInWords, penisModes);
        dps = new DpsSession(scene, companions, copyForTests, actorSettings, holeSpots, pairs.ByCode, pairs.ByIdent, dpsPeople, dpsBody,
            new(consents.DpsAccepted, consents.DpsAcceptedFor, consents.DpsCanAsk, consents.EndDpsConsent), () => dpsWindow!.IsOpen = true);
        dpsSync = new DpsSync(pairs.ByCode, consents, pairs.IdentOf, dps);
        dpsRecording = new DpsRecording(scene);
        dpsBender = MakeDpsBender();
        patHands = new PatHands(testToy, penisModes, cages, BodyFrameNow);
        shafts = new Shafts(mainConfig, actorSettings, scene, holds, penisModes, testToy, openHoles, voices, shaftWear, perf, pairs.All,
            new(pairs.For, (from, on, which) => climaxes!.OralLicked(from, on, which), BodyFrameNow, () => GposeSession.GposePuppetOn,
                () => !renderOrder.CustomizeBeforeUs && frames.Lists?.Bones.Rests("soft spacing off") == false, () => toyRemote!.ReadRuns()));
        shaftOpening = new ShaftOpening(cages, penisModes, shaftTips, measuredTips, dpsBender, shafts);
        shaftTipPick = new ShaftTipPick(actorSettings, penisModes, shaftTips, measuredTips, shaftOpening.PenisTipWorld,
            (actor, cloud, points) => SkinPointsNow(actor, cloud, points, ZoneKind.Penis),
            actor => { if(actor == 0) Save(); else actorStyles!.RebuildStyle(actorSettings, actor); });
        dpsRates = new DpsRates(scene, actorSettings, testToy, pairs.ByCode, dpsPeople, localOne);
        jiggleSync = new JiggleSync(bellies, dpsRates.OralMine);
        actorStyles = new GposeStyles(jiggleSync, dpsSpeeds, shafts, names, ipcSettingsChanges.Touch);

        // ---- the hands
        freeArms = new FreeArms(crouching.PosedNow, Lowered, StartLowered, RememberLowered, NoteLowered);
        strokeFollow = new StrokeFollow(scene, cumAim, oral, shafts, skinNow,
            (nint actor, int chain, float grip, out Vector3 at, out Vector3 dir, out int used) => handPoser!.StrokeShaftNow(actor, chain, grip, out at, out dir, out used));
        armsHeldBack = new ArmsHeldBack(scene, freeArms);
        handReach = new HandReach(mainConfig, scene, holds, kissing, leading, springs, looseChains);
        handOverlay = new HandOverlay(mainConfig, () => skinDots.ShowSkin, HandSkin);
        var phoneControls = new PhoneControls(mainConfig, Save);
        phone = new Phone(mainConfig, keys, holds, leashes, leading, ledAnimation, () => fight!.Active,
            phoneFaces, signSelection, wornFace, heldFaces, phoneMouse, phoneCollision, phoneCamera, phoneShape, phoneLight, phoneCaption, phoneControls,
            pairs.For, Int, Save, () => leashCommands.ToggleLeash(null), () => propDoings!.PhoneMakeRoom(), () => propDoings!.SwapPhoneHand(),
            signEdits, mouseOwner, () => settingsWindow!.IsOpen);
        var skinLanding = new SkinLanding(mainConfig, skinNow, perf, holds);
        var handSpares = new HandSpares();
        handPoser = new HandPoser(mainConfig, perf, pairs, kissing, oral, () => fight!.Active, handSpares, holds, holdPoses, looseChains, arms, skinNow, skinLanding, scene, crouching, stances, dpsSounds, openHoles, measuredSpots, holeSpots, testToy, shafts,
            handDemo, strokeFollow, handFrame, handReach, handOverlay, leans, phone, phoneBodies, null) { Elbows = freeArms };
        var ghostLanding = new SkinLanding(mainConfig, ghostSkin, perf, holds, previewPlan);
        ghostPoser = new HandPoser(mainConfig, perf, pairs, kissing, oral, () => fight!.Active, handSpares, holds, holdPoses, looseChains, arms, ghostSkin, ghostLanding, scene, crouching, stances, dpsSounds, openHoles, measuredSpots, holeSpots, testToy, shafts,
            handDemo, strokeFollow, handFrame, handReach, handOverlay, leans, phone, phoneBodies, new MeasuredGlance()) { Elbows = freeArms };
        handGrips = new HandGrips(mainConfig, grabCircles, testToy, holeSpots, patHands, springs, looseChains, handPoser);
        slapImpacts = new SlapImpacts(config, holds, jiggles, slapsFelt, ownToys, sounds.Clips, soundPlayer, springs, handGrips, statCounts.Count);
        handPreview = new HandPreview(config, perf, Ghosts, overlay, picture, arms, ghostSkin, ghostPoser, previewPlan,
            skinPicker.SkinTarget, handPlans.TryPlanHands, handGrips.NewPlannedHold, who => SelfActor() is { } self && self.Address == who ? self :
                ownActors!.HandsObject is { } actor && actor.Address == who ? actor : null, ghostLanding.ForgetPreview);
        handGrabs = new HandGrabs(mainConfig, holds, handPlans, handGrips, handPreview, scene, testToy, springs,
            (from, on, which) => dpsCommands!.DpsEnd(from, on, which));
        tits = new Tits(mainConfig, scene, breastShape, dpsBender, holeSpots, dpsSpeeds, crouching, leaning, kissing, oral, handPoser, holds, handGrips, springs, ownToys,
            pairs.For, (from, now) => climaxes!.Of(from).Shot(now, after: 0.5) != null);
        leashArms = new LeashArms(mainConfig, leashes, holds, scene, handPoser, leashPoints, pairs.For,
            new(Lowered, NoteLowered, StartLowered, RememberLowered, handFrame.StartAfterHands, handFrame.RememberAfterHands));
        leashYanks = new LeashYanks(mainConfig, leashes, leading, ledAnimation, soundPlayer, names, leashArms.FistPoint);
        leashReach = new LeashReach(mainConfig, leashes, leading, leadPeople, soundPlayer, leashPoints, leashArms, who => leashCommands.AttachLeash(who));
        leashMouse = new LeashMouse(mainConfig, keys, mouseOwner, leashes, leashReach, leashYanks, leashPoints, creatures, leading, consents, cameraZoom,
            soundPlayer, names, pairs.NameOf, SkinPointsNow);
        holdHandsKey = new HoldHandsKey(mainConfig, keys, holds, leading, leadPeople, leashes, leashReach, companions, names,
            consents.HandsAgreed, handGrips);
        handInHand = new HandInHand(holds, holdHandsKey, holdPoses, leading, leadPeople, companions, names, pairs.ByCode, pairs.ByIdent,
            consents.HandsAgreed, handGrips);
        spotShifts = new SpotShifts(() => config.MeasuredSpots, holeSpots, measuredSpots);

        // ---- who's posed: actors, fights, animations, toys on a remote
        bodyView = new BodyView(new BodyAims(mainConfig, holeSpots, spotShifts, openMouths, measuredSpots), dpsPick, WorldSteady);
        lineUps = new LineUps(scene, dpsSpeeds, spotShifts, dps, shafts, animByOther, names.Who);
        ownActors = new Actors(actorList, scene, actorSettings, copyForTests, ownObjects, companions, holds, leading, leashes, carrying, ledAnimation, lineUps,
            actorAnimations, actorLooks, () => fight!.SparringStillThere(), () => grabbing!, () => GposeSession.Puppet, (acting, mouth) => interaction!.Update(acting, mouth));
        mouthHands = new MouthHands(handPoser, holds, ownActors, scene, leaning, stances, skinNow, kissing, kissBones, oral, pairs.ByCode, perf);
        liveHands = new LiveHands(handPoser, holds, handGrips, handOverlay, freeArms, looseChains, mouthHands, pairs.ByCode, perf,
            () => gposeSession!.WasGposing, followed => gposeHandPoser!.ApplyGposeHands(followed),
            (who, set, local, cheap) => phonePoser!.HandsWaitForPhone(who, set, local, cheap));
        gposeHandPoser = new GposeHandPoser(holds, ownActors, handPoser, mouthHands, handGrips);
        fight = new Fight(mainConfig, scene, copyForTests, companions, carrying, dps, lineUps, handPoser, sounds, soundPlayer, pairs.ByCode,
            new(pairs.For, pairs.IdentOf, pairs.NameOf, pairRoster.UidHere, ownActors.LabelOf, localOne),
            new(() => keys.Typing, () => NoFollowHere, devKey.IsDev, () => grabbing!.EndGrab(), statCounts.Count, consents.FightToldNo, consents.AskFight, Int));
        fightWindow = new FightWindow(fight, consents, mainConfig, Save, pairs.NameOf);
        // (a pose added between frames already counts for timing)
        var scenePoses = new List<(nint Giver, nint Receiver, int Hole)>();
        externalTiming = new ExternalTiming(scenePoses, static () => Client.IsGPosing);
        animationSync = new AnimationSync(mainConfig, pairRoster.Peers, pairs.ByCode, new() {
            Uid = () => pairRoster.Uid, Authorized = pairRoster.OwnerOf, NameOf = pairs.NameOf, AutoPref = pairList.AutoPrefForUid, MakeAutoPref = pairList.AutoPrefMakeForUid,
            Fighting = () => fight.Active, PhoneUp = () => phone.IsOut, Ask = consents.ConsentPrompt, Save = Save
        }, lineUps, dpsSpeeds, externalTiming, held => sequence!.SequenceReleaseTimed(held, scenePoses));
        sceneAligns = new SceneAligns(spotShifts, holeSpots, oral, dpsBender, crouching, ownActors.Is, ownActors.OfMine,
            (from, on, side, anal) => dpsHands!.HandFingers(from, on, side, anal));
        posedDps = new PosedDps(holeSpots, actorSettings, sceneAligns, animationSync, scenePoses, externalTiming, Save);
        dangles = new Dangles(scene, lineUps, pairs.ByCode, actorSettings, new(actorSettings.Mine, ownActors.Is,
            scene.InCarryPose, (who, zone) => holds.AnyHandOn(who, zone)?.Stroking,
            who => signs!.HandsBusy(who), CarryLooseWithin, () => ownActors.InScene, () => InPvPMatch, () => InCutscene));
        toyRemote = new ToyRemote(mainConfig, scene, copyForTests, companions, holds, testToy, holeSpots, measuredSpots, breastShape, names, pairs.ByCode, pairs.ByIdent,
            new(pairs.For, pairs.IdentOf, pairs.NameOf, pairRoster.UidHere),
            new(consents.RemoteToyAccepted, consents.RemoteToyEndFor, consents.ExpireRemoteToyDenials, consents.ClearRemoteToyConsent, consents.RemoteToyRequest),
            new(() => phone.IsOut, () => phone.TakeOut(forRemote: true), phone.PutRemoteAway, phone.SideOf),
            handGrips, handGrabs, skinPicker.SkinTarget, () => NoFollowHere, Save);

        // ---- handles, DPS actors, ropes and drips
        surfaceLook = new SurfaceLook(overlay, picture, Ghosts.GhostHostReady, PropGhost.RpSpotUnder, standIns);
        handleScreen = new HandleScreen(phone.LensNow);
        handleGhost = new HandleGhost(config, mouseOwner, handleScreen, Ghosts, overlay, picture);
        drinkColour = new DrinkColour(props, () => clock.Elapsed.TotalSeconds, propModels.ModelOf, () => propPack.Folder);
        dpsActors = new DpsActors(ownActors.All, standIns, ownActors.LabelOf, pairs.NameOf);
        dpsProfiles = new DpsProfiles(actorSettings, dpsActors, pairs.NameOf, actor => actorStyles.RebuildStyle(actorSettings, actor));
        dpsPresets = new DpsPresets(actorSettings, dpsProfiles, dpsActors, posedDps, pairs.NameOf, Save);
        holeSeeThrough = new HoleSeeThrough(actorSettings);
        phonePoser = new PhonePoser(mainConfig, phone, phoneCamera, phoneShape, phoneBodies,
            scene, holds, handPoser, placedHands, leashArms, skinNow, propModels, crouching, kissing, stances, tits, oral, faces,
            pairs.ByCode, pairs.For, mouthHands, handFrame);
        leashRopes = new LeashRopes(mainConfig, leashes, leashArms, leashYanks, holds, companions, leashPoints, skinNow,
            propModels, standIns, standInLooks, soundPlayer, perf, pairs.For, leashes.TuneFor);
        strings = new Strings(mainConfig, whose, holeSpots, measuredTips, fluidLooks, puddles, shaftOpening.PenisTipWorld, shaftTips.TipSettingsOf, propModels);
        drips = new Drips(mainConfig, whose, holeSpots, scene, names, fluidLooks, puddles, strings, propModels, ownActors.Is, pairs.For);
        flood = new Flood(mainConfig, whose, holeSpots, openHoles, bellies, fluidLooks, keptFluid, drips, propModels);
        pullOutRope = new PullOutRope(mainConfig, whose, holeSpots, scene, shots, flood, drips, strings, shaftOpening.PenisTipWorld, fluidLooks.CumShotLook, propModels);
        jets = new Jets(mainConfig, whose, scene, holeSpots, testToy, fluidPick, propModels, puddles, pairs.ByCode, new() {
            SettingsFor = actorSettings.Of, RemoteFor = pairs.For, SceneMode = () => ownActors.InScene, IsActor = ownActors.Is,
            PosedPairOrSelf = who => actorSettings.IsPairCopy(who) || ReferenceEquals(actorSettings.Own(who), mainConfig),   // (a pair's copy, or your own character, posed as someone else)
            Grabs = grabbedBreasts.BreastGrabs, GrabbedTitsNow = grabbedBreasts.GrabbedTitsNow, FingeredInWords = dpsFingers.FingeredInWords, HandFingers = dpsFingers.HandFingers,
            OralLickOf = oral.LickOf, ToyboxTaken = () => toyPosing!.Taken(), CageSquirtMode = cages.CageSquirtMode, CageOf = cages.CageOf, CageHole = cages.CageHole,
            DevOpen = () => dpsDevWindow!.IsOpen,
            AddLegMeasures = stances.AddLegMeasures, MeasureLegs = stances.MeasureLegs, PreviewMeasures = handPreview.PreviewMeasures,
        });
        toysOnBodies = new ToysOnBodies(mainConfig, toyRemote, holeSpots, openHoles, leashPoints, leashes, penisModes, propModels, skinNow, jiggles, voices, soundPlayer, faces,
            (nint who, out List<Vector3> line, out float radius) => toyPosing!.ShaftLineWorld(who, out line, out radius), phone);

        // ---- toys, climaxes
        toyPosing = new ToyPosing(scene, handPoser, placedHands, holeSpots, testToy, propModels, jiggles, openMouths, openHoles, toysOnBodies, new() {
            Settings = () => config, RemoteFor = pairs.For, PhoneUp = () => phone.IsOut, PhoneSideOf = phone.SideOf,
            FromProp = (who, side) => propHands!.RpHandForToy(who, side), PropWeight = (who, side) => propHands!.RpArmWeight(who, side),
            StartAfterHands = handFrame.StartAfterHands, RememberAfterHands = handFrame.RememberAfterHands, RpClock = () => RpClock,
            Fingered = dpsFingers.Fingered, PenisModeOf = penisModes.PenisModeOf, PenisZone = PenisZone,
            Tip = who => shaftOpening.PenisTipWorld(who, true, out var tip, out _, skinTip: true) ? tip : null,
            BallBones = BallBonesFor, NipplePoint = leashPoints.NipplePoint,
            SoloT = who => climaxes!.Of(who).SoloT, SoloStrokeSpeed = who => climaxes!.SoloStrokeSpeed(who), RemoteRuns = () => toyRemote.Runs,
            RemoteShake = toyRemote.ShakeOf,
        });
        milkKey = new MilkKey(mainConfig, keys, whose, holds, springs, jets, pairs.ByCode, pairs.ByIdent, pairs.IdentOf);
        climaxCapture = new ClimaxCapture(scene, copyForTests, faces, SelfActor);
        climaxes = new Climaxes(mainConfig, scene, copyForTests, holds, faces, toyPosing, penisModes, cages, shafts, shaftOpening,
            dpsSpeeds, dpsBender, dpsSounds, oral, openHoles, bellies, skinNow, shots, shotHits, cumAim, cumGroup, keptFluid, flood, drips, jets, strings, tits, grabbedBreasts, milkKey,
            new(pairs.For, dpsFingers.HandFingers, statCounts.Count, statCounts.CountClimax, climaxCapture.ClearCaptureTargets, climaxCapture.CaptureThis, () => grabTits!.GrabTitsState()));
        dpsHands = new HandDps(actorSettings, scene, holds, handPoser, dps, dpsRates, dpsFingers, holeSpots, testToy, patHands, shafts, springs, climaxes,
            oral, openMouths, voices, tally, ownToys, names, pairs.All, dpsPeople, handPlans, handGrips);
        toybox = new Toybox(() => config, Save, pairs.ByCode, props, toyPosing, new(pairs.For, pairs.IdentOf, localOne, dpsFingers.Fingered, penisModes.PenisModeOf, pairs.NameOf), consents, keys);
        tipsiness = new Tipsiness(mainConfig, pairs.ByCode, new(() => SelfActor()?.Address ?? 0, Tipsiness.Place.Here), new(who => standing!.SwayOf(who), who => passedOut!.Lids(who)), () => RpClock);

        // ---- leaning, props
        leanView = new LeanView(overlay, standIns);
        propGhost = new PropGhost(config, propPack, Ghosts, overlay, surfaceLook, leanView);
        leanPoses = new LeanPoses(config, grips, mouseOwner, propFaces, leans);
        propHands = new PropHands(props, propFaces, propEffects, faces, leaning, tipsiness, grips, handPoser, placedHands, toyPosing, () => standing!, () => config,
            new(leans, leanPoses, leanView),
            (who, side) => throwing!.RpFollows(who, side),
            new(holds.Stowed, flameDrag.RpDraggedBy, (who, side) => phoneInHand!.In(who, side), (who, side) => phoneInHand!.Carry(who, side), phonePoser.StartAfterPhone, phonePoser.RememberAfterPhone, scene.Posed.Has, handPoser.PoseSignFingers, CurrentTransform,
                (who, cloud, points, keep, which) => SkinPointsNow(who, cloud, points, which: which, keep: keep)));
        heldThings = new HeldThings(props, propHands);
        placedProps = new PlacedProps(props, () => tumbling!.Lifted, id => tumbling!.RpMoving(id));
        propDoings = new PropDoings(props, toybox, propWaits, propModels, propHands, drinkColour, grips, () => config, Save,
            new(item => propOwners!.RpAdopt(item), placedProps),
            new(() => standing!, leans, leanView, (me, side) => leanAgain!.Remember(me, side), (me, side) => leanAgain!.Can(me, side),
                (me, side, arm, lean, spot) => leanPlans!.LeanPut(me, side, arm, lean, spot)),
            new(() => phone.IsOut, () => phone.HandSide, holds.HandBusy, () => propsFrame!.KeepNone(), type => throwing!.RpSmokeOf(type), item => throwing!.RpTossIt(item),
                item => throwing!.RpAimThrow(item), scene => throwing!.RpTossStep(scene), id => throwing!.FromSix(id),
                (item, use, target, does) => propSharing!.RpUpToThem(item, use, target, does), dt => propSharing!.RpSharingStep(dt)));
        slapBack = new SlapBack(holds, handModes, propDoings, consents.TouchRefused);
        restingHands = new RestingHands(mainConfig, scene, holds, hugging, propDoings, arms, skinNow, names, leans);
        propOwners = new PropOwners(consents, propKeys, props, propHands, propDoings, looseModels, pairs.ByCode, placedProps);
        propSharing = new PropSharing(mainConfig, consents, props, propHands, propDoings, propWaits, propOwners, scene, faces, companions, pairs.ByCode, pairs.ByIdent, pairs.NameOf, leans, type => throwing!.RpSmokeOf(type));
        var map = new TumbleMap(RagAround.Look, RagAround.RpHits);
        wrecks = new Wrecks(looseModels, propModels, soundPlayer, propEffects, map.Hits.Invoke);
        tumbling = new Tumbling(mainConfig, props, propOwners, propMessages, placedProps, propGhost, propFaces, mouseOwner, soundPlayer, wrecks, leashYanks,
            pairs.ByIdent, pairs.IdentOf, consents, map);
        ballGame = new BallGame(mainConfig, props, propPack, propDoings, propOwners, propMessages, tipsiness, soundPlayer, tumbling, pairs.ByIdent, pairs.IdentOf, Save, map);
        throwing = new Throwing(mainConfig, props, propHands, propDoings, propWaits, propSharing, propMessages, propFaces, placedProps, propGhost,
            mouseOwner, soundPlayer, tumbling, ballGame, wrecks, propPack, propEffects, companions, consents, participants, map);
        propWords = new PropWords(mainConfig, props, propPack, propHands, drinkColour, propOwners, propSharing, propMessages, pairs.ByCode, pairRoster,
            pairs.IdentOf, placedProps, tumbling, throwing);
        plainModels = new PlainModels(mainConfig, props, propPack, propModels, looseModels, ownObjects, standInLooks, propMessages, placedProps);
        // (a kiss, a mouth that's busy, someone being carried: the head's theirs. And whom a phone has turned to its lens)
        propsFrame = new PropsFrame(props, mainConfig, propModels, looseModels, propFaces, propEffects, drinkColour,
            propHands, propDoings, holds.Stowed, placedProps, plainModels, wrecks, new(who => faces.Busy(who) || scene.CarryMoved(who), who => phoneBodies.PhoneTurned(who, thisFrame: true)),
            new(heldThings, ballGame), new(props, propPack, drinkColour, who => propHands.RpTrack(who), side => toybox.HeldIn(side) >= 0, propDoings));
        propBench = new PropBench(mainConfig, props, propPack, propModels, looseModels, ownObjects, propsFrame, plainModels, SelfActor, devKey.IsDev, Save,
            RpGroups.Select(g => (g.Tab.ToString(), g.Title, g.Props)), RpName, map.Hits, p => Tumbling.RpShape(p));
        HearProps();
        unsafe {
            passedOut = new PassedOut(mainConfig, tipsiness, pairs.ByCode, new(() => SelfActor()?.Address ?? 0, pairs.For, () => tipsiness.Off || InDuty || Client.IsGPosing || fight.Down),
                new(who => (Seated(who), standing!.Leant(who)), fight.FightSkeletonOf, kissBones.KissDone), [
                    // (pairs are told so. No hand's left on anything, locked or not: it stayed up there, the arm drawn out to it. Not what everything
                    // let go of does besides: a leash stays where it is, pairs' hands stay on you)
                    new("a DPS", _ => dpsCommands!.DpsStopAll()),
                    new("a kiss", _ => kissControls.End()),
                    new("a grab", _ => grabbing!.EndGrab()),
                    new("dragging by the tail", _ => tailDrag!.Stop(string.Empty)),
                    new("locked hands", _ => handModes.Unlock()),
                    new("hands on something", _ => holds.ReleaseAllHands(hands)),
                    new("leading somebody", _ => leading.LetGoLed()),
                    new("holding hands", _ => holdHandsKey.Stop()),
                    new("carrying", _ => carrying.CarryStop(string.Empty)),
                    new("the phone", _ => phone.PutAway()),
                    new("a sign", _ => signSelection.LowerPhoneSign()),
                    new("props", props.PutAway),   // (what's in the hands: gone. With loose props it would fall)
                ], () => RpClock);
        }
        unsafe {
            standing = new StandingBody(pairs.ByCode, leans, tipsiness, crouching, passedOut, scene, overlay, new() {
                Me = () => SelfActor()?.Address ?? 0, Pair = pairs.For, Leashed = leashes.LeashedBy, Busy = phoneBodies.CrowdBusy, Kissed = kissing.InPose, Carried = scene.InCarryPose,
                Phones = phoneBodies.InPhonePose, AtLips = propHands.RpAtLips, Holds = () => holds.HandBusy(0) || holds.HandBusy(1), Looks = () => Environment.TickCount64 - leanView.LastLook < 500, Slides = () => leans.Slid == (SelfActor()?.Address ?? 0) ? leans.LeanSide() : -1,
                Lies = (who, side) => propHands.RpArmOf(who, side) is { } arm && arm.Weight > .45f && arm.Type.StartsWith("lean", StringComparison.Ordinal),
                Leg = (who, side) => legHandles!.LegWanted(who, side), LegsBack = () => legHandles!.ResetPoses(), LegDragged = () => legHandles!.FootDragged(), TakeStance = stances.Take,
                HeelsLift = stances.HeelsLiftModel, Skin = leanView.LeanSkinOf, Posed = kissBones.KissDone,
            }, () => RpClock);
        }
        leanPlans = new LeanPlans(leans, leanPoses, standing, propHands, grips);
        leanAgain = new LeanAgain(leans, props, toybox, holds, propHands, propDoings, standing, slapBack, phone);
        tipsyScreen = new TipsyScreen(mainConfig, tipsiness, passedOut, dpsSounds, overlay, picture, new(() => SelfActor()?.Address ?? 0, () => phone.IsOut && phone.Mode != 2, () => GameGui.GameUiHidden && InCutscene), Ghosts.GhostHostReady, () => RpClock);

        // ---- grabbing, following, and what of it pairs hear
        grabbing = new Grabbing(config, holds, mouseOwner, handleScreen, handleGhost, freeArms, actorSettings, pairs.All,
            () => UiScale, ComboLabel, PluginTip.Show, perf, names, tipsyScreen, propDoings, grabCircles, grabMesh, handPreview, slapImpacts, springs, looseChains,
            handModes, handPlans, handGrips, handGrabs, slapBack, dpsHands, walker, leadPeople,
            new(phone, () => interaction!.SayGrabKeyUp(), Save),
            new(() => interaction!.GrabAllowed(), consents.TouchRefused, consents.HairRefused),
            new(skinPicker.SkinTarget, (who, kind) => SkinCovers(who, kind) || SkinLacks(who, kind), SkinReady),
            new((Vector2 mouse, in Target target, int vertex) => leanPicker!.LeanInstead(mouse, in target, vertex), (mouse, grabOn) => { if(!placeByGrab!.Place(mouse) && grabOn) leanPicker!.LeanHover(mouse); }),   // (the group key alone can still put a prop down)
            (t, button) => tailDrag!.Clicked(t, button));
        interaction = new Interaction(config, keys, handModes, grabbing, handPreview, kissControls, phone, () => frames.HandsRunning);
        tailDrag = new TailDrag(mainConfig, holds, carrying, carryPoser, carryPeople, leashes, leading, looseChains, grabbing, handPlans, handGrips,
            consents.TouchRefused, consents.TailDragAccepted);
        following = new Following(mainConfig, walker, holds, holdHandsKey, leading, leadPeople, companions, carrying, leashes, grabbing, names, pairs.ByCode, consents, letGo,
            new(devKey.IsDev, () => NoFollowHere, statCounts.Count, () => { knownCodes.SaveKnownCodes(false, false); statCounts.Save(); }));
        walkSync = new WalkSync(following, leading, leadPeople, ledAnimation, holds, holdHandsKey, consents);
        handsSync = new HandsSync(mainConfig, holds, testToy, looseChains, pairs, following);
        leashSync = new LeashSync(mainConfig, leashes, leashYanks, leading, holdHandsKey, consents, pairs);
        handAsking = new HandAsking(mainConfig, pairs, pairRoster, holds, holdHandsKey, leading, leadPeople, leashes, carrying, tailDrag, grabbing, ownActors, consents,
            () => serverLink!.SaidHere);
        legHandles = new LegHandles(mouseOwner, handleScreen, handleGhost, grabbing, pairs.For, () => UiScale, PluginTip.Show);
        leanPicker = new LeanPicker(config, leans, leanAgain, leanPlans, leanView, standing, props, propPack, propHands, handPreview, surfaceLook, overlay, Ghosts,
            mouseOwner, phoneMouse, grabbing, holds.HandBusy, skinPicker, PickUnderCursor, () => UiScale);
        leanPreview = new LeanPreview(config, leans, leanPicker, grips, propHands, handPoser, overlay, Ghosts);
        leanHandles = new LeanHandles(config, leans, leanPicker, standing, propHands, mouseOwner, grabbing, handleGhost, legHandles, keys, () => UiScale, PluginTip.Show);
        leanFrame = new LeanFrame(config, leans, leanAgain, leanPicker, leanPoses, standing, propPack, props, propHands, mouseOwner, pairs.All);
        propOffers = new PropOffers(mainConfig, props, propDoings, propSharing, propHands, standing, tipsyScreen, flameDrag, mouseOwner.BlockGrab, Image);
        var propMenus = new PropMenus(props, propDoings, propOwners);
        propHandles = new PropHandles(config, props, placedProps, propGhost, propModels, propDoings, propOwners, propFaces, mouseOwner, surfaceLook, tipsyScreen,
            propHands, handleGhost, handleScreen, grabbing, propOffers, overlay, Save, leanView,
            propMenus, ballGame, tumbling, throwing);
        passedOutBubble = new PassedOutBubble(passedOut, mainConfig, Image);

        // ---- what was kept from last time
        SupportSessions.Start(Interface.GetPluginConfigDirectory(), SupportSessions.Versions(), Log);
        knownCodes.LoadKnownCodes();
        statCounts.Load();
        var version = mainConfig.Version;
        if(Migrations.Run(mainConfig)) {
            store.KeepCopy(System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), $"settings_before_{version}.json"));   // (as they were: the last from that version)
            Save();
            store.Flush();
        }
        var endpoint = SyncEndpoint.Parse(config.SyncServer);
        LoggingOn = config.DebugLog;
        ChatQuiet = config.ChatMuted;
        Log.Event("NPC copy", $"Slappy & Grabby {typeof(Plugin).Assembly.GetName().Version} loaded (keep NPCs in view: {config.KeepNpcsInView})");
        if(!ArmFewCores()) Log.Warning("[arm] APE's own number of cores kept");
        pairList.GiveAutoPrefsCodes();
        consents.AutoPrefsFollow();

        // ---- the windows, and the commands behind them
        var bindings = new KeyBindings(mainConfig, keys, keyConditions, kissControls, Save);
        // (yours always, even while an actor's settings are being drawn)
        Action<float> setSpeed = speed => { mainConfig.DpsSpeed = Math.Clamp(speed, 0f, 4f); Save(); };
        var dpsButtons = new Lazy<DpsButtons>(() => new(mainConfig, dps, dpsCommands!, grabTits!, handDpsEdit!, setSpeed));
        // (each window samples the same buttons at its own pace)
        MainTiles MakeTiles() => new(mainConfig, holdHandsKey, carrying, tailDrag, kissControls, hugging, leashes, leashCommands,
            fight, phone, phoneSnap, dangleWindow!, faceWindow!, signSelection, signsWindow!, props, rpWindow, characterStatus!);
        // (registered first, before the windows its buttons open)
        var mainPanel = new Lazy<MainPanel>(() => new(mainConfig, bindings, MakeTiles(),
            new RightNow(mainConfig, holds, handGrabs, kissControls, hugging, carrying, leashes, fight,
                animationSync, propDoings, toybox, toyRemote, grabTits!, scene, pairs.NameOf, phone),
            interactionStop!, Ghosts, introWindow!, devWindow!, statsWindow!, optionsWindow!,
            quickBarWindow!, quickBar!,
            dpsButtons.Value, hearts!, dpsCommands!, pluginLinks, animationSync,
            pairListView!, syncToolbar!, pairs.All, onlineCount!, serverLink!, Save));
        settingsWindow = new SettingsWindow(mainPanel, () => frames.Lists?.Resting, () => renderOrder.Problem);
        windows.AddWindow(settingsWindow);
        var pairMenu = new PairSettingsMenu(mainConfig, pairList, pairSounds, consents, animationSync,
            (ref Settings.EmotePolicy policy, float width) => optionsWindow!.EmoteSwitch(ref policy, width, true),
            (ref Settings.EmotePolicy policy, float width) => optionsWindow!.AnimSwitch(ref policy, width));
        windows.AddWindow(pairPermissions = new PairPermissionsWindow(mainConfig, pairRoster, pairList, pairSounds, consents, pairMenu, () => serverLink!, Save));
        var spotPage = new DpsSpotPage(actorSettings, dpsProfiles, dps, dpsPick, measuredSpots, testToy);
        var shaftPage = new DpsShaftPage(mainConfig, actorSettings, dpsProfiles, cages, clothes, penisModes, shafts, shaftTipPick, measuredTips, () => cageWindow!.IsOpen = true);
        var statsPage = new OptionsWindow.StatsPage(adult => statsWindow!.OpenOn(adult), statCounts.Reset, () => honorificTitle!);
        var dropdowns = new DpsDropdowns(actorSettings);
        handDpsEdit = new HandDpsEdit(mainConfig, holds, handPoser, mouseOwner, handleScreen, Save, dropdowns.DpsSection);
        var dpsPages = new DpsPages(mainConfig, actorSettings, dps, handDpsEdit, dpsHands, oral, climaxes, () => sequence!.SequenceOn,
            soundRows, jets, fluidPick, drips, keptFluid, new FaceRows(drool, fluidPick), shaftPage, spotPage, dropdowns);
        // The DPS controls and sync status need services set up after this window.
        var setup = new Lazy<OptionsWindow.DpsSetup>(() => new(dpsPick, testToy, dpsCommands!, dpsPresets, dpsPosePage!, cumGroup, dpsConfigWindow!));
        var connection = new Lazy<SettingsConnection>(() => new(pairRoster, autoPairs, pairs.All, serverLink!, onlineCount!, pairs.NameOf, mainConfig, pluginLinks));
        optionsWindow = new OptionsWindow(mainConfig, keys, keyConditions, Ghosts, ownToys, pluginLinks, connection, statsPage,
            new UndressPage(undressing, undressControls, clothes), spotPage, dropdowns, dpsPages, setup, actorSettings,
            dpsProfiles, testToy, Save, c => { if(keys.UpdateKeyCapture(c)) Save(); }, bindings.BindingButton);
        windows.AddWindow(optionsWindow);
        tuningWindow = new TuningWindow(devKey, new HandTuning(mainConfig, handGrabs, skinDots, oral, handOverlay, Save));
        windows.AddWindow(tuningWindow);
        // (what some of its tabs show is made further down)
        devWindow = new DevWindow(devKey, new Lazy<DevPanel>(() => new(mainConfig, onlineCount!, syncToolbar!, plaps, springs, tuningWindow,
            new TestCopyPage(copyForTests, fight),
            new LeashDevPage(mainConfig, leashYanks, new LeashSpotRows(mainConfig, leashes, leashMouse, pairs.NameOf), new LeashSkinTuner(mainConfig, standInLooks, propModels)),
            new PhoneDevPage(mainConfig, phone), new SignsDevPage(mainConfig, signs!, signSelection), new DevDistance(puddles), Save)));
        devWindows.AddWindow(devWindow);
        windows.AddWindow(leashCommands.MakeWindow(false, dpsActors.DpsPoseActors, dpsActors.DpsPoseTarget, leashYanks));
        windows.AddWindow(leashCommands.MakeWindow(true, dpsActors.DpsPoseActors, dpsActors.DpsPoseTarget, leashYanks));
        windows.AddWindow(carrying.MakeCarryWindow());
        gposeWindow = new GposeWindow(mainConfig, standIns, holds, kissing, kissControls, poseExport, dpsActors, pairs.NameOf,
            () => handModes.Locked, _ => handModes.ToggleLock(),
            on => { config.GposeAutoOpen = on; Save(); }, () => dpsWindow!.Toggle());
        windows.AddWindow(gposeWindow);
        holdHandsWindow = new HoldHandsWindow(holds, handInHand, holdPoses, leading, pairs.NameOf, Save);
        windows.AddWindow(holdHandsWindow);
        actorsPanel = new ActorsPanel(ownActors, crouching, dpsActors, posedDps, dpsActors.GposeActorName, () => handModes.Locked);
        // (the commands need the window, the panel first needs them when drawn)
        var panel = new Lazy<DpsPanel>(() => new(mainConfig,
            new(mainConfig, scene, dps, dpsPeople, dpsActors, posedDps, dpsCommands!, dpsRates, climaxes,
                testToy, grabTits!, toyRemote, carrying, holds, holdPoses, leashes, Save),
            dpsButtons.Value, bindings, dpsPick, testToy, dpsRates, dpsCommands!, hearts!, toybox, toyboxWindow!,
            dpsPosePage!, lineUps, dpsProfiles, dpsPresets, dpsConfigWindow!, optionsWindow, Save));
        dpsWindow = new DpsWindow(panel, actorSettings, lineUps, sceneAligns, scene, Save, actorsPanel, gposeWindow.DrawGposeDrawer);
        windows.AddWindow(dpsWindow);
        var playing = new Playing();
        timeline = new TimelineRecorder(scene, copyForTests, playing, dpsSpeeds, lineUps, openHoles, filesAhead);
        var sharedClimax = new SharedClimax();   // (what of the sequence's climax is yours, and the wait after it)
        sequence = new Sequence(mainConfig, scene, timeline, sharedClimax, climaxes, dpsSpeeds, dpsSounds, faces, voices, penisModes,
            new(animationSync.HoldsSpeed, animationSync.AnimPaceOf, localOne, dpsFingers.HandFingers, dpsFingers.Fingered, statCounts.CountClimax, devKey.IsDev, climaxCapture.CaptureStart));
        grabTits = new GrabTits(mainConfig, whose, scene, holds, breastShape, handGrips, handGrabs, springs, propDoings, jets, climaxes, sequence, grabbedBreasts, names, dpsActors,
            pairs.ByCode, pairs.ByIdent, new(pairs.For, pairs.IdentOf, pairs.NameOf, who => !pairRoster.IsPair(who) && !localOne(who) && !devKey.StrangersTest),
            new(consents.TouchRefused, consents.DpsOkFrom, consents.PairTouchAllowed), Save, () => NoFollowHere, devKey.IsDev);
        dpsCommands = new DpsCommands(actorSettings, dps, posedDps, lineUps, dpsRecording, openMouths, openHoles, shafts, toybox, consents,
            dpsWindow, pairs.ByCode, toyRemote, grabTits, () => NoFollowHere, Save);
        // (who lets go when everything's let go of, in this order: tests/StopAll/order.txt)
        letGo.Add("slaps waiting", grabbing.SlapsForget);
        letGo.Add("hands leaning on something", leans.LetGo);
        letGo.Add("the hand lock", handModes.LetGo);
        letGo.Add("a partner animation", animationSync.AnimStop);   // (and the DPS it brought)
        letGo.Add("a kiss", kissControls.End);   // (one kept on too: by the hand lock, a kiss key set to toggle)
        letGo.Add("a DPS", dpsCommands.DpsStopAll);
        letGo.Add("a line up", () => lineUps.Cancel(false));
        letGo.Add("carrying", carrying.CarryStopAll);
        letGo.Add("dragging by the tail", () => tailDrag.Stop(string.Empty));
        letGo.Add("a grab", grabbing.EndGrab);
        letGo.Add("hands on something", () => holds.ReleaseAllHands(hands));
        letGo.Add("what springs", Springs.LetGo);
        letGo.Add("elbows swung by hand", grabbing.FreeElbowsLetGo);   // (back to the animation's)
        letGo.Add("leading somebody", leading.LetGoLed);
        letGo.Add("holding hands", () => holdHandsKey.Stop());
        letGo.Add("leashes", leashes.LetGo);
        letGo.Add("pairs' leashes on you", () => consents.SlipLeashes());   // (off on your side at once, whatever theirs does)

        // ---- the heart, GPose, IPC and the smaller windows
        hearts = new ClimaxHearts(mainConfig, actorSettings, scene, climaxes, sequence, sharedClimax, shafts, shaftTips, shaftOpening, shaftTipPick,
            standIns, floorDebug, bodyView, dpsSpeeds, dpsCommands, names, penisModes, holeSpots, toyPosing, keptFluid, shots, drips, jets, flood, cumAim, cumGroup, grabTits, grabbedBreasts,
            new(() => ownActors.Controlled?.Address ?? 0, () => ownActors.ControlOn, dpsFingers.FingeredInWords, Save, setSpeed, bindings.HeartBindPopup, statCounts.CountClimax));
        dpsPosePage = new DpsPosePage(mainConfig, dpsActors, posedDps, hearts, testToy, carrying, holds, leashes, Save, dpsButtons.Value.DpsSpeedSlider);
        gposeSession = new GposeSession(store, actorSettings, ownActors, ownObjects, standIns, companions, pairs.ByCode, holds, holdPoses, carrying,
            kissControls.Mine, kissing, poseExport, dps, posedDps, animationSync, stances, standing, oral,
            grabbing, tailDrag, new(() => gposeWindow.GposeWindowsEnter(dpsWindow, hearts, actorsPanel), () => gposeWindow.GposeWindowsLeave(dpsWindow, hearts),
                () => gposeWindow.IsOpen = false),
            new(() => handModes.Locked, handModes.SetLock), pairs.NameOf, keptFluid, drips, Save);
        var gposeLinks = new GposeLinks(mainConfig, posedDps, carrying, holds, holdPoses, leashes);
        var gposeActors = new GposeActors(dpsActors, actorSettings, actorStyles, measuredSpots, holeSpots, climaxes, crouching);
        dpsFrame = new DpsFrame(scene, actorSettings, dps, posedDps, dpsCommands, consents, dpsPick, dpsBender, openMouths, dpsRecording, shafts, breastShape,
            pairs.ByCode, dpsPeople, dpsBody, dpsWindow, dpsProfiles, () => NoFollowHere, new(gposeSession.RememberDpsBeforeGpose, phone));
        ipc = new Ipc(actorSettings, ipcSettingsChanges, gposeActors, gposeLinks, posedDps, externalTiming, animationSync, dpsPresets,
            sceneAligns, crouching, hearts, dpsCommands, dpsFrame, Save);
        remoteToyWindow = new RemoteToyWindow(toyRemote, mainConfig, consents, pairs.ByCode, pairs.NameOf, phonePoser.RemoteAt, Save);
        windows.AddWindow(remoteToyWindow);
        timelineWindow = new TimelineWindow(timeline, sequence, copyForTests, playing);
        windows.AddWindow(timelineWindow);
        dpsDevWindow = new DpsDevWindow(actorSettings, faces, expressionCapture, drips, flood, strings, jets, fluidPick, copyForTests, () => climaxes.ClimaxOn, Save);
        windows.AddWindow(dpsDevWindow);
        dpsConfigWindow = new DpsConfigWindow(spotPage, actorSettings, dpsProfiles, new HolePresets(actorSettings, dpsProfiles, dpsActors.GposeActorName, Save),
            holeSeeThrough, testToy, Save);
        toyboxWindow = new ToyboxWindow(mainConfig, Save, toybox, toyPosing, handleScreen, mouseOwner,
            new(handleGhost.HandleReady, handleGhost.HandleSeen, handleGhost.LightHandle, handleGhost.MouseOffHand, grabbing.ElbowHandle), keys, bindings);
        windows.AddWindow(toyboxWindow);
        windows.AddWindow(dpsConfigWindow);
        perfWindow = new PerfWindowView(perf);
        devWindows.AddWindow(perfWindow);
        statsWindow = new StatsWindow(mainConfig);
        windows.AddWindow(statsWindow);
        cageWindow = new CageWindow(Save, cages, () => { var (items, names) = clothes.ForCages(); return new(mainConfig.Cages, items, names); }, undressing.WornNow);
        windows.AddWindow(cageWindow);
        dangleWindow = new DangleWindow(mainConfig, Save);
        windows.AddWindow(dangleWindow);
        pairEmotes = new PairEmotes(mainConfig, leaning, pairRoster, pairs.ByCode, signSelection, holds, fight, ownActors, phone, pairs.NameOf,
            new() { AutoPref = pairList.AutoPrefForUid, MakeAutoPref = pairList.AutoPrefMakeForUid, Ask = consents.ConsentPrompt, Save = Save });
        faceWindow = new IdleFaceWindow(mainConfig, wornFace, phoneFaces, heldFaces, facePose, signSelection, pairEmotes, drool, fluidPick, phone, Save);
        windows.AddWindow(faceWindow);
        phonePoses = new PhonePoseBar(mainConfig, phoneFaces, wornFace, lists, droolSpots, faceWindow, signEdits, Save);
        phoneToolbar = new PhoneToolbar(mainConfig, phone, phoneControls, keys, phoneCamera, phoneShape, phoneCaption, phoneLight, phoneSnap, photoKey,
            phoneCrowd, phonePoses, crowdList, devWindow, Save);
        statusNotes = new StatusNotes(mainConfig, Save, [
            new(StatusNotes.LockNote, () => (handModes.Locked, config.HandLockKey, config.Enabled && !config.HideLockNote && !Client.IsGPosing),
                handModes.ToggleLock),
            new(StatusNotes.MirrorNote, () => (handModes.Mirror, config.UpDownMirrorKey, config.Enabled && !config.HideMirrorNote),
                handModes.ToggleMirror),
        ]);
        characterStatus = new CharacterStatus(mainConfig, pairs.ByCode, pairs.For, companions.HiddenForClone);
        hiddenNamePlates = new HiddenNamePlates(() => companions.AnyCopies, address => companions.PairHidden(address, false));
        targetCircle = new TargetCircle(address => companions.PairHidden(address, true));
        signs = new Signs(mainConfig, signSelection, pairEmotes, fight, holds, scene, handPoser, placedHands, leaning, faces,
            phoneFaces, phoneCrowd, pairs.ByCode, pairs.For,
            new(() => phone.IsOut, phone.SideOf, phoneBodies.InPhonePose, who => phoneBodies.CrowdBusy(who), phone.ShotFor),
            new(handFrame.StartAfterHands, handFrame.RememberAfterHands, Lowered), signEdits,
            (who, side) => leashArms.Fist(who, side) || leashArms.Carrying(who), balloons.Dangles, LiveHands.HandsOffBeyond, ByAddress.Map<PutArm>());
        idleWearers = new IdleWearers(mainConfig, scene, actorSettings, faces, heldFaces, capturedFaces, phoneCrowd, signs, pairEmotes, props, propFaces, tipsiness, ledAnimation,
            pairs.ByCode, pairs.For, phone);
        faceReasons = new FaceReasons(mainConfig, scene, actorSettings, faces, idleWearers, drool, voices, climaxes, dpsFingers, grabbedBreasts, testToy, toyPosing, toyRemote,
            propFaces, phoneCrowd, crowdLooks, handFrame, pairs.For, phone);
        var quickCatalog = new QuickCatalog();
        quickBar = new QuickBar(mainConfig, quickCatalog, Save);
        signsWindow = new SignsWindow(signs, signSelection, pairEmotes, mainConfig, width => optionsWindow.EmoteSwitch(ref mainConfig.PairEmotes, width), devKey.IsDev, Save,
            quickBar, signEdits);
        windows.AddWindow(signsWindow);

        // ---- stopping, commands, what pairs are told and tell
        interactionStop = new InteractionStop(mainConfig, consents, propDoings, signs, wornFace, fight, letGo.Now, phone, mouseOwner, signEdits, Save);
        signHandles = new SignHandles(signs, signEdits, signSelection, signsWindow, pairEmotes, phone, phoneFaces, phoneCrowd, holds,
            mouseOwner, grabbing, handleGhost, handleScreen);
        bodyCommands = new BodyCommands(mainConfig, penisModes, shafts, climaxes, hearts, climaxCapture, openHoles, bellies, flood, jets, keptFluid);
        namedCommands = new NamedCommands(wornFace, phoneFaces, signSelection, signs, pairEmotes, phone, Save);
        switchCommands = new SwitchCommands(mainConfig, devKey, Save);
        perfScene = new PerfScene(grabbing, grabMesh, handPreview, holds, pairs, shafts, scene, kissing, carrying, jets, keptFluid, props, toybox, dpsActors);
        moaning = new Moaning(scene, voices, climaxes, dpsFingers, dpsHands, grabbedBreasts, toyRemote, toyPosing, testToy, tally, statCounts);
        stateOut = MakeStateOut();
        stateIn = MakeStateIn();
        remoteStates = new RemoteStates(pairs, stateIn, consents, keptFluidSync, following, props, propWords, holds);
        remoteHands = new RemoteHands(mainConfig, scene, pairs, pairRoster, remoteStates, companions, consents, keptFluidSync, holds, handGrips, holeSpots, looseChains,
            springs, slapImpacts, grabbing);
        serverLink = new ServerLink(mainConfig, pairRoster, autoPairs, knownCodes, pairList, pairSounds, consents, pairs, remoteStates,
            stateIn, stateOut, endpoint, remoteHands, pairEmotes, holds);
        onlineCount = new OnlineCount(serverLink);
        serverInfoBar = new ServerInfoBar(mainConfig, serverLink, pairRoster, new NearbyPairs(pairs.All, pairs.NameOf), settingsWindow, optionsWindow);
        pairListView = new PairListView(mainConfig, pairRoster, pairList, autoPairs, pairSounds, serverLink, pairs.ByIdent, pairMenu,
            new PairAudioUi(mainConfig, consents, pairList, pairSounds));
        syncToolbar = new SyncToolbar(mainConfig, serverLink, onlineCount, autoPairs, pairRoster, pairSounds, walker, pairListView, optionsWindow.Consent);
        windows.AddWindow(characterStatus.Window = new StatusWindow(mainConfig, characterStatus));

        // ---- the Quick Bar and the last windows
        honorificTitle = new HonorificTitle(mainConfig, pluginLinks.HonorificRuns, () => SelfLalafell);
        windows.AddWindow(rpWindow = new PropsWindow(mainConfig, propPack, props, propDoings, heldThings, placedProps, propOffers, propMenus, toybox, tipsiness,
            devKey, Save, phone, quickBar, ballGame, throwing, tumbling));
        propBubbles = new PropBubbles(mainConfig, props, propDoings, placedProps, propOffers, propSharing, rpWindow, propMenus, Save, throwing, phone);
        quickTiles = MakeTiles();
        // (what can go on the Quick Bar, in the picker's order)
        quickCatalog.Add(new QuickTiles(mainConfig, quickTiles).Sources);
        quickCatalog.Add(new QuickProps(mainConfig, propPack, props, propDoings, propWaits, holds, devKey, ballGame, placedProps).Source);
        quickCatalog.Add(new QuickSigns(mainConfig, phone, phoneFaces, signSelection, pairEmotes, signs).Source);
        quickCatalog.Add(new QuickFaces(mainConfig, phone, phoneFaces, wornFace, heldFaces, Save).Source);
        quickCatalog.Add(new QuickDps(mainConfig, dps, lineUps, dpsCommands).Source);
        var quickPickWindow = new QuickPickWindow(quickBar, quickCatalog);
        quickBarWindow = new QuickBarWindow(quickBar, quickCatalog, quickPickWindow);
        windows.AddWindow(quickBarWindow);
        windows.AddWindow(quickPickWindow);
        quickBarView = new QuickBarView(quickBar, quickCatalog, quickBarWindow, quickPickWindow);
        faceCaptureWindow = new FaceCaptureWindow(capturedFaces, heldFaces, phone);
        windows.AddWindow(faceCaptureWindow);
        handDemoWindow = new HandDemoWindow(handDemo, holds);
        windows.AddWindow(handDemoWindow);
        windows.AddWindow(leashCommands.MakePicker());
        introWindow = new IntroWindow(mainConfig, bindings, Save);
        windows.AddWindow(introWindow);

        // ---- what a step of the frame needs of several of them
        armsTaken = new ArmsTaken(mainConfig, holds, pairs, phoneBodies, kissing, scene, balloons, signs, leashArms, fight, toybox, propHands, leans);
        armsAhead = new ArmsAhead(mainConfig, holds, holdPoses, pairs, ownActors, toybox, handPreview, handPoser, ghostPoser, arms, grabMesh, restingHands, lineUps);
        phoneInHand = new PhoneInHand(phoneBodies, phone, phonePoser, propHands);
        placeByGrab = new PlaceByGrab(props, placedProps, propDoings, propGhost, propFaces, grabbing, leanView, leanPicker, surfaceLook, overlay);
        fluidClean = new FluidClean(keptFluid, cumEyes, pullOutRope, shots, puddles, flood, drips, strings);
        crouchFrame = new CrouchFrame(mainConfig, keys, crouching, stances, standing, actorSettings, ownActors, holds, pairs, phoneMouse, phonePoser, gposeSession);
        kissFrame = new KissFrame(kissing, kissBones, oral, sequence, stances, dpsBender, mouthSounds, soundPlayer, crouchFrame, tits, phonePoser, scene, carryPoser, mouthHands,
            headWatch, perf);
        standInsFrame = new StandInsFrame(standIns, propModels, actorLooks, companions, copyForTests, ownActors);
        toysFrame = new ToysFrame(mainConfig, keys, ownToys, toyRemote, toyPosing);
        commandKeys = new CommandKeys(keys, hearts, carrying, tailDrag, leashCommands, hugging);
        frameStart = new FrameStart(mainConfig, mouseOwner, leashMouse, perf, perfWindow, keys, phone, hearts, devWindow, tuningWindow, settingsWindow, optionsWindow, introWindow);

        slashCommands = new SlashCommands(
            new(settingsWindow, optionsWindow, introWindow, dangleWindow, faceWindow, signsWindow, rpWindow, quickBarWindow, dpsWindow, gposeWindow, remoteToyWindow),
            new(devKey, devWindow, tuningWindow, perfWindow, faceCaptureWindow, timelineWindow, dpsDevWindow, handDemoWindow, perf, propBench, shots, propModels, floorDebug, bodyView,
                faceRecorder, emoteRecorder, climaxCapture, frames.StepCommand, rest => PoseRecorder.Command(rest, scene, filesAhead, holds, dpsActors)),
            actorSettings, bodyCommands, namedCommands, switchCommands, dpsCommands, leashCommands, leashYanks, hearts, cumGroup, jets, interactionStop, statusNotes, characterStatus, quickBar,
            phone, phoneSnap, signs, undressing, undressControls, ownToys, fight, tumbling, throwing, tipsiness, holdHandsKey, carrying, tailDrag, kissControls, lineUps, hugging, grabTits);
        endings = new Endings(Stops);

        // ---- told by the game, Dalamud and each other from here on
        // Dalamud hides plugin drawing in GPose by default - and the grab / slap overlay is drawing, so keep it on there
        Interface.UiBuilder.DisableGposeUiHide = true;
        Interface.UiBuilder.DisableCutsceneUiHide = true;   // and in cutscenes
        Interface.UiBuilder.DisableUserUiHide = true;       // and with the game's UI hidden (the grabbing still works then)
        SharpFonts.Start(Interface.UiBuilder, Client.ClientLanguage);
        Interface.UiBuilder.ResizeBuffers += overlay.Resizing;
        Interface.UiBuilder.Draw += overlay.FrameOver;   // (on its own, and first: a frame ends also while we're loading, or if our drawing fails)
        Interface.UiBuilder.Draw += frames.OnDraw;
        Framework.Update += frames.OnFrameworkUpdate;
        warmUp.Start();   // (all our code compiled ahead - Warm.cs)
        actorAnimations.Listen();   // (your animation mods, as they're loaded - for an actor copying your animation)
        PluginStarts.Listen();
        Client.Logout += endings.OnLogout;
        ContextMenu.OnMenuOpened += pairPermissions.OnPairMenuOpened;
        Interface.UiBuilder.OpenMainUi += settingsWindow.Open;
        Interface.UiBuilder.OpenConfigUi += settingsWindow.Open;
        slashCommands.Listen();
        PresenceStart();
        Presence.Gone += actorSettings.StopEditing;
        Presence.Gone += mouseOwner.Gone;
        Presence.Left += ballGame.RpRoundsLeft;
        mouseOwner.HandLetGo += up => leans.LeanReleased(up, handModes.Locked);
        // (a hug asks just once and gives up after 4 s - behind a crowd asked for every frame it might never get its turn)
        UseSkins(() => config.SurfaceSkin, actor => hugging.WaitsFor(actor) || holds.HeldBy(actor), () => SelfActor()?.Address ?? 0);
        Presence.Gone += SkinGone;
        Presence.Left += SkinsLeft;
        var measuredTurns = new MeasuredTurns(holds, grabbing, carrying, leashes, shotHits, scene, dpsSpeeds);
        UseMeasured(new() {
            Wanted = () => config.MeasuredSpots, On = () => config.Enabled, Ready = () => warmUp.LibrariesReady, Tied = measuredTurns.Tied,
            MayGrab = who => pairRoster.IsPair(who) || localOne(who) || devKey.StrangersTest, ShotAt = measuredTurns.ShotAt, Who = names.Who,
        });
        SkinPrepared += skinNow.Prepare;
        SkinPrepared += ghostSkin.Prepare;
        SkinDropped += skinNow.Drop;
        SkinDropped += ghostSkin.Drop;
        SkinDropped += toysOnBodies.ForgetSkin;
        SkinDropped += who => {
            dpsBender.ForgetTip(who);
            looseChains.ForgetHairSet(who);
        };
        CrashNote.Start(Interface.GetPluginConfigDirectory(), typeof(Plugin).Assembly.GetName().Version?.ToString() ?? string.Empty, line => Log.Warning($"{new OurText(line)}"), SupportLog.Now?.File ?? string.Empty);   // (before the first hook)
        if(CrashNote.Now?.ClosedDrawing == true) picture.TurnOff("the game closed while Slappy was drawing in it, or had just begun to.");
        renderOrder.HookRender(clock.Elapsed.TotalSeconds);
        walker.StartHook();
        ipc.StartIpc();
        NamePlates.OnNamePlateUpdate += characterStatus.Write;   // (first: a hidden one shows none)
        hiddenNamePlates.Listen();
        targetCircle.Listen();
        frames.Start(MakeFrameLists(slapsFelt));   // (last: from here on the frame runs)
    }

    // ---- where somebody's spot is (HoleSpots.cs)

    private readonly HoleSpots holeSpots;
    private unsafe HoleSpots MakeHoleSpots() => new(pairs.ByCode, measuredSpots, openMouths, new(
        // (GPose: an actor with settings of its own)
        (who, which) => actorSettings.SceneMode && actorSettings.Own(who) is { } own ? HoleIn(own, which) : null, who => ownActors.IsLocal(who), which => HoleIn(config, which), pairs.NameOf,
        breastShape.TitsCleavageAt, breastShape.TitsDepthFor));

    // ---- the bend (DpsBend.cs)

    private readonly ShaftNotes shaftNotes;
    private readonly DpsRecording dpsRecording;
    private readonly DpsBender dpsBender;
    private DpsBender MakeDpsBender() => new(scene, holeSpots, measuredTips, holeFits, dpsRecording, shaftNotes, dpsSounds, new(oral.OnPussy, breastShape.TitsTakeBend, scene.CarryMoved,
        CarryLooseWithin, knots.DpsKnot));

    // ---- the test toy (DpsProp.cs)

    internal readonly TestToy testToy;
    private unsafe TestToy MakeTestToy() => new(() => config, holeSpots, shaftNotes, propModels, new(() => config.DpsOn && !SelfLalafell, which => HoleIn(config, which)));

    // ---- the props: what the scene asks, and who hears of what becomes of them

    /// <summary>What the scene asks, and who hears of what happens in it.</summary>
    private void RpSceneMade(PropScene scene) {
        PropScene.Throwable = p => tumbling.RpTumbles(p) && !PropScene.BurnsDown(p);
        (scene.HandTaken, scene.Easiest) = ((who, hand) => SelfActor()?.Address == (nint)who ? !propDoings.FreeHand((nint)who, RpSide(hand)) : holds.Stowed((nint)who, RpSide(hand)), propHands.RpEasiest);
        scene.FeedReady = propHands.RpFeedReady;
        scene.Permission = propSharing.RpAllows;
        scene.Caught += propSharing.RpCaught;
        scene.Ended += (r, why) => { if(why == PropScene.OutOfReach && SelfActor()?.Address == (nint)r.Actor) propDoings.Say("Too far away. Step closer."); else if(why == PropScene.NoAnswer && SelfActor()?.Address == (nint)r.Actor) propDoings.Say($"{propSharing.RpFirstName((nint)r.Interviewee)} didn't say yes."); };
        scene.Strain = propHands.RpStrain;
        throwing.RpTossReady(scene);
        scene.Drank += (p, ml) => { if(SelfActor()?.Address == props.Holder(p)) tipsiness.Drank(p, ml); };
        scene.Dragged += p => { if(SelfActor()?.Address == props.Holder(p) && p.Like == "rp_joint") tipsiness.Dragged(p.Took, props.Find(p.Id, out var item) && propDoings.Auto(item)); };
    }

    /// <summary>Who keeps something by the prop, or by who has it.</summary>
    private void HearProps() {
        propDoings.Begun += propMessages.Began;
        propOwners.Passed += propMessages.Passed;
        propOwners.TakenElsewhere += propSharing.TakenElsewhere;
        props.Taken += item => drinkColour.Look(item);
        props.Leaves += item => placedProps.StopPlacing(item.P.Id);
        props.Gone += item => {
            looseModels.LooseDrop((nint)item.P.Owner, item.Slot);
            drinkColour.Forget(item.P.Id);
            propMessages.Forget(item.P.Id);
            props.Exchanges.Forget(item.P.Id);
            props.Flights.Forget(item.P.Id);
            tumbling.RpTumbleGone(item.P.Id);
            throwing.RpTossGone(item.P.Id);
            ballGame.Forget(item.P.Id);
            heldThings.Forget(item.P.Id);
            plainModels.Forget(item.P.Id);
            propHands.RpForgetEdit(item.P.Id);
            placedProps.Forget(item.P.Id);
        };
        props.Clearing += () => { throwing.RpTumbleStops(); wrecks.RpWrecksClear(); };
        props.Cleared += () => { plainModels.RpBakeClear(); propHands.RpArmsClear(); leans.Clear(); placedProps.StopPlacing(); propFaces.Clear(); propEffects.Clear(); };
        props.Failed += propHands.RpArmsBack;
        props.Forgot += who => { propEffects.Forget(who); propFaces.Forget(who); propHands.RpForgetArms(who); };
    }

    /// <summary>Your settings have changed: written in a moment (SettingsStore.cs).</summary>
    internal void Save() {
        consents.AutoPrefsFollow();   // (a default changed: the auto pairs it wasn't changed for go along - ConsentRules.cs)
        ipcSettingsChanges.Touch();   // (IPC: whether they're other than they were, told - IpcGpose.cs)
        store.Changed();
    }

    // ---- saved by name: a settings file says "GrabbySlappy.Plugin+LeashSkinLook" and "GrabbySlappy.Plugin+RpKeptMix" of what's in it. Under any other name they'd be lost

    /// <summary>One skin's look: the metal (colour, roughness, how metal, how bright its shine, a little glow), the leather.</summary>
    public sealed class LeashSkinLook {
        public Vector3 Metal;
        public float MetalRough, Metalness = 1, Shine = 1, Glow;
        public Vector3 Leather;
        public float LeatherRough = 0.65f;
        public Vector3 LeatherGlow;
        // (a Toybox toy's own colour-table rows, in place of the skin's - never saved)
        [Newtonsoft.Json.JsonIgnore, System.Text.Json.Serialization.JsonIgnore] public float[]? LeatherRow, MetalRow, PlasticRow, LiningRow;

        public LeashSkinLook Copy() => (LeashSkinLook)MemberwiseClone();
    }

    /// <summary>What someone's mixed and kept: a name, how it looks, how strong.</summary>
    public sealed class RpKeptMix { public string Name = string.Empty; public Vector3 Colour; public float Strength, Wakes; }
}
