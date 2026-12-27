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
    /// <summary>The DPS speed - yours always (the heart's wheel, the slider), even while an actor's settings are being drawn.</summary>
    internal float DpsSpeedSet { get => mainConfig.DpsSpeed; set { mainConfig.DpsSpeed = Math.Clamp(value, 0f, 4f); Save(); } }
    private readonly WindowSystem windows = new("GrabbySlappy");
    private readonly WindowSystem devWindows = new("GrabbySlappyDev");   // (the dev window: stays with the game's UI hidden)
    private readonly Perf perf;
    private readonly PerfWindowView perfWindow;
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
    internal bool FightActive => fight.Active;
    internal readonly Scene scene;
    private readonly ActorSettings actorSettings;
    private readonly ActorAnimations actorAnimations;
    private readonly ActorLooks actorLooks;
    private readonly Actors ownActors;
    private readonly ActorsPanel actorsPanel;

    private Settings SettingsFor(nint actor) => actorSettings.Of(actor);
    private RemotePlayer? StyleFor(nint actor) => actorSettings.StyleOf(actor);
    private bool MineFor(nint actor) => actorSettings.Mine(actor);
    private bool PairSentNone(nint actor) => actorSettings.SentNone(actor);
    private Settings EditingSettings => actorSettings.Editing;
    internal bool EditingAnActor => actorSettings.EditingAnActor;
    private readonly Names names;
    private readonly Consents consents;
    private readonly HoldPoses holdPoses;
    private readonly SkinNow skinNow, ghostSkin;
    private readonly CreatureSkins creatures = new();
    private readonly LeashPoints leashPoints;
    private readonly Arms arms;
    private readonly FreeArms freeArms;
    private readonly HandFrame handFrame;
    private readonly HandReach handReach;
    private readonly HandOverlay handOverlay;
    private readonly LiveHands liveHands;
    private readonly HandPoser handPoser, ghostPoser;   // (the hands you see; the ghost of the one under the mouse)
    private readonly PlacedHands placedHands;
    private readonly RenderOrder renderOrder;
    private readonly Ears ears = new(() => System.IO.Path.Combine(Interface.AssemblyLocation.DirectoryName ?? ".", "SlappyEars.dll"));
    private readonly SoundEngine sounds;
    private readonly AutoPairs autoPairs;
    private readonly PairRoster pairRoster;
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
    private readonly Hugging hugging;
    private readonly Undressing undressing;
    private readonly UndressControls undressControls;
    internal readonly Oral oral;
    private readonly PropPack propPack;
    private readonly Props props;
    private readonly PropHands propHands;
    private readonly HeldThings heldThings;
    private readonly PlacedProps placedProps;
    private readonly PropGhost propGhost;
    private readonly Wrecks wrecks;
    private readonly Tumbling tumbling;
    private readonly BallGame ballGame;
    private readonly Throwing throwing;
    private readonly PropHandles propHandles;
    private readonly PropsWindow rpWindow;
    private readonly PropBubbles propBubbles;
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
    private readonly FilesAhead filesAhead = new();
    private readonly Grips grips = new();
    private readonly Crouching crouching;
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
    private string hookProblem => renderOrder.Hooked ? string.Empty : "Couldn't hook into the game's rendering.\nRestart the game to fix it. If this is still here after that, a game update may have moved it.";

    public Plugin(IDalamudPluginInterface pluginInterface) {
        if(pluginInterface.Create<Services>() == null) throw new InvalidOperationException("Couldn't load Dalamud's services.");
        Skeletons.UseActing(static () => (Acting.Current?.Actor, GposeSession.Puppet));
        UseBodyGuards(static () => Acting.Current?.Actor != null || GposeSession.GposePuppetOn ? SelfActor() : null,
            static who => PassedOut.Is(who) || PassedOut.Me);
        Background.Failed = (name, ex) => Log.Error(ex, $"[background] '{new OurText(name)}' failed");
        store = new SettingsStore(Interface.ConfigFile.FullName, () => actorSettings!.ToSave(), () => pairList!.SyncFileNow(), line => Log.Error($"{new Instead(line, "[settings] couldn't be saved")}"));
        devKey = new DevKey(mainConfig);
        autoPairs = new AutoPairs(mainConfig);
        pairRoster = new PairRoster(mainConfig, autoPairs, byIdent, RemoteFor, who => companions!.PairOfCopy(who));
        pairList = new PairList(store, pairRoster, Save, () => soundPlayer!.Clear());
        knownCodes = new KnownCodes(mainConfig, filesAhead, byIdent, pairRoster, NameOf, Save);
        keys = new Keys(config);
        keyConditions = new KeyConditions(config);
        letGo = new LetGoOfAll(keys);
        var kissStances = new Dictionary<nint, KissStance>();
        var handsPosedNow = new Dictionary<nint, HashSet<int>>();
        scene = new Scene(kissStances, handsPosedNow);
        handFrame = new HandFrame(scene, handsPosedNow, StartLowered, RememberLowered);
        ledAnimation = new LedAnimation(note => companions!.CloneSay(note));
        holds = new Holds(RemoteFor, who => leading!.ForgetLed(who), hold => handGrips!.StartGrip(hold, hold.Part.SurfaceWorld),
            remotes.Values, who => companions!.PairOfCopy(who), who => leading!.FaceNow(who));
        leans = new Leans(mouseOwner, SelfActor);
        handModes = new HandModes(mainConfig, keys, holds, leans, () => grabbing!.ForgetHandPress());
        holdPoses = new HoldPoses(holds, GposeSession.GposeOriginalOf, who => companions!.PairOfCopy(who), RemoteFor, IdentOf);
        carryPoser = new CarryPoser(scene, new(who => companions!.PairOfCopy(who), GposeSession.GposeCopyOf, who => companions!.CopyOf(who, swappedOnly: true)),
            new(who => phonePoser!.CarryPhoneSide(who), who => phonePoser!.Placed(who),
                (model, who, at, turn) => phonePoser!.PlacePhone(model, who, at, turn), NoteLowered),
            () => handPoser!, FightRestBones);
        var leashLines = new List<LeashLine>();
        Func<nint, bool> localOne = who => ownActors!.IsLocal(who);
        var participants = new Consents.Participants(RemoteFor, who => companions!.PairOfCopy(who), NameOf, IdentOf, Who, IsPlayer, pairRoster.IsPair, localOne, () => devKey.StrangersTest, IAskHands, ReleaseHandsOn);
        consents = new Consents(mainConfig, remotes,
            new(() => pairRoster.Uid, pairRoster.Peers, byIdent, KnownCodes.PinDays, pairList.AutoPrefFor, pairList.AutoPrefMake, pairList.AutoPrefAs, pairList.AutoPrefForUid, pairList.AutoPrefMakeForUid),
            participants,
            new(leashLines, line => leashes!.FreeFor(line), line => leashes!.TakeOff(line, quiet: true), () => walker!.Unlock()), Save);
        var carryPeople = new Carrying.CarryPeople(RemoteFor, IdentOf, NameOf, PairUidHere, who => companions!.PairOfCopy(who), who => companions!.RealOf(who),
            who => companions!.IsNpcCopy(who), who => leading!.LedKey(who), localOne, IsPlayer, SelfRiding, () => NoFollowHere, () => tailDrag!.Dragged?.Name);
        carrying = new Carrying(mainConfig, scene, holds, remotes, byIdent, carryPoser, carryPeople, consents, Save);
        actorSettings = new ActorSettings(mainConfig, scene, RemoteFor, (actor, mirror) => actorStyles!.RebuildStyle(actorSettings!, actor, mirror));
        weaponFollow = new WeaponFollow(scene, Time, ex => frameLists?.Bones.Say("weapons couldn't be noted", "weapons", ex));
        names = new Names(NameOf, actor => companions!.PairOfCopy(actor), LogActor, LogPair);
        heldFaces = new HeldFaces(scene, remotes);
        poseExport = new PoseExport(filesAhead);
        facePose = new FacePoseExport(mainConfig, Save);
        faces = new Faces(facePose, (who, at, receiver) => voices!.Peak(who, at, receiver), (who, face) => drool!.OnFace(who, face));
        crouching = new Crouching(new(() => SelfActor()?.Address ?? 0, () => ownActors!.Shown, who => RemoteFor(who)?.Crouching.Crouch ?? 0f),
            (who, level, first) => stances!.LegsByHand(who, level, first), () => clock.Elapsed.TotalSeconds);
        phoneBodies = new PhoneBodies(scene, crouching, who => kissing!.InPose(who));
        unsafe {
            cages = new Cages(() => mainConfig.Cages, RemoteFor, who => actorSettings.SceneMode && actorSettings.Own(who) is { } own ? own : null, SettingsFor, HipFrame);
            var moves = new SkinMoves { Crouched = crouching.Shifts, CrouchedHung = crouching.Hung, PhoneDrawn = phoneBodies.PhoneDrawn, PhoneHung = phoneBodies.PhoneHungShift };
            skinNow = new SkinNow(moves);
            ghostSkin = new SkinNow(moves);
            looseChains = new LooseChains(config, holds, remotes.Values, crouching, skinNow, moves, (actor, zone) => grabbing!.MouseOn(actor, zone));
            hairFalls = new HairFalls(looseChains);
            kissBones = new KissBones(mainConfig, actorSettings, NoteLowered);
            stances = new Stances(kissStances, scene, crouching, holds, skinNow,
                new(mainConfig, RemoteFor, SettingsFor, () => ledAnimation.SelfSwim() != 0 || lineUps!.Placed),
                new(who => kissing!.Weight(who), who => kissing!.TakesLegs(who), (who, since) => oral!.LegWeight(who, since), () => kissing!.GposeNoCrouch), kissBones.KissDone, Time);
            leaning = new Leaning(crouching, scene, new(kissBones.LipsClicked, stances.StanceHands, scene.InCarryPose),
                new(stances.LeanLegs, carryPoser.PalmBack, kissBones.KissDone, Stances.EaseLick), Time);
        }
        tally = new Tally(mainConfig);
        statCounts = new StatCounts(mainConfig, tally, filesAhead, Save);
        kissing = new Kissing(mainConfig, scene, holds, crouching, leaning, stances, skinNow, kissBones, RemoteFor, statCounts.Count);
        Func<nint, AnimBy> animByOther = actor => animationSync!.AnimByOther(actor);
        dpsSpeeds = new DpsSpeeds(scene, remotes, RemoteFor, StyleFor, animByOther);
        arms = new Arms(new() { Free = ArmFree, MayLean = ArmMayLean, Kissing = kissing.InPose, Holding = ArmsHolding, Riding = SelfRiding }, skinNow);
        emoteRecorder = new EmoteRecorder(scene, crouching, SelfActor, actor => holds.AnyHand || kissing.InPose(actor), () => (config.DangleParts & LooseAll) != 0);
        faceRecorder = new FaceRecorder(scene, SelfActor);
        capturedFaces = new FaceCapture(faces, heldFaces, SelfActor);
        expressionCapture = new ExpressionCapture(SelfActor, who => faces.Of(who) != null);
        var people = new WatchPeople(SelfActor, Who, NameOf);
        var poses = new WatchPoses(kissing.Weight, () => leashArms!, phoneBodies.InPhonePose);
        snapWatch = new SnapWatch(scene, people, poses, stances.BowToHands, () => kissControls!.Mine.Spot?.Actor ?? 0, () => hands, () => handModes.Locked);
        jitterWatch = new JitterWatch(scene, crouching, people, poses, stances.BowingToHands, SideName);
        headWatch = new HeadWatch(scene, crouching, people, poses, new(traces => oral!.Traces(traces), who => dpsBender!.Metres(who, out var eased) ? eased : null, who => dpsBender!.MetresRaw(who, out var raw) ? raw : null, leaning.LipsNow, who => openMouths!.Now(who)), Seated);
        floorDebug = new FloorDebug(people, FloorUnder, CumFloor, () => UiScale);
        renderOrder = new RenderOrder(OnRender);
        cameraZoom = new CameraZoom(() => phoneCamera!.Held, () => clock.Elapsed.TotalSeconds);
        povHead = new PovHead(mainConfig, () => SelfActor()?.Address ?? 0);
        sounds = new SoundEngine(() => clock.Elapsed.TotalSeconds, new SoundClips(() => clock.Elapsed.TotalSeconds, SoundClips.ReadClip, Sounds.ClipBad), AudioSessions.WhereTo,
            (what, ex) => Log.Warning($"[sound] {new OurText(what)}: {ex}"), SoundOutput.LowDelay, SoundOutput.Plain) { Last = ears.Behind };
        pairSounds = new PairSounds(mainConfig, pairRoster.SenderOf, pairList.AutoConfigured);
        var voiceTakes = new VoiceTakes(sounds.Clips);
        soundPlayer = new Sounds(mainConfig, sounds, scene, pairSounds, voiceTakes, () => propEffects!.Loops());
        var whose = actorSettings;
        knots = new Knots(whose);
        cumGroup = new CumGroup(mainConfig, remotes, new() { Pair = RemoteFor, Refused = consents.TouchRefused, Allowed = consents.PairTouchAllowed, Ident = IdentOf, Name = NameOf, NotHere = () => NoFollowHere });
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
        standIns = new StandIns(standInLooks, ownObjects, who => propsFrame!.Room.None(who), companions.Unparent, Who);
        var looks = new LooseLooks(mainConfig, filesAhead, propPack, standInLooks);
        looseModels = new LooseModels(ownObjects, () => clock.Elapsed.TotalSeconds, () => renderFrame,
            new(looks.LooseZone, looks.LooseMay, looks.LooseReady, looks.LooseDoubt, looks.LooseFilesGone, looks.LooseGiven, propPack.Has, (owner, slot) => standIns.Of(owner, slot) != 0, (owner, slot) => drinkColour!.Arrived(owner, slot), looks.LooseBack, () => props!.Tests() > 0, LooseLooks.LooseWrong,
                model => plainModels!.RpBakeLoaded(model), model => plainModels!.Released(model), (look, why) => plainModels!.RpBakeFails(look, why)));
        propModels = new PropModels(mainConfig, ownObjects, looseModels, looks, standIns);
        var keptDrawing = new KeptDrawing(keptOwners, skinNow, propModels, new() { SkinSpotNow = shotHits.SkinSpotNow, ShotLook = fluidLooks.CumShotLook, ShotUntil = () => shots!.Until });
        keptFluid = new KeptFluid(mainConfig, keptOwners, keptDrawing, fluidLooks, new() { Settings = () => config, ShooterOf = ShotHits.ShooterOf, CleanFluids = CleanFluids, UpdateSweeping = now => sweeps!.UpdateSweeping(now) });
        sweeps = new Sweeps(remotes, scene, (at, reach) => keptFluid.SweepFloor(at, reach) | flood!.SweepFlood(at, reach));
        puddles = new Puddles(mainConfig, remotes, keptFluid, fluidLooks, sweeps.SweptHere);
        plaps = new Plaps(whose, soundPlayer);
        voices = new Voices(whose, voiceTakes, soundPlayer, plaps, faces.Impact, faces.Heard);
        dpsSounds = new DpsSounds(mainConfig, soundPlayer, new RecordedSounds(), who => shaftOpening!.PenisTipWorld(who, false, out var end, out _) ? end : null);
        soundRows = new DpsSoundRows(mainConfig, voiceTakes, soundPlayer);
        var graphics = new PerfGraphics();
        perf = new Perf(mainConfig, graphics, PerfDoingNow, CountForPerf, frames => skinPicker!.SayPicks(frames), () => (viewSize, warmNote));
        overlay = new Overlay(picture, () => GhostPicture.Drawing(mainConfig, picture), () => GhostPicture.Previews(mainConfig), () => perf.Measuring, graphics);
        Ghosts = new GhostPicture(mainConfig, picture, overlay, () => frameLists != null);
        skinPicker = new SkinPicker(config, skinNow, handDemo, perf, () => UiScale, pairRoster.IsPair, consents.HairRefused,
            new(() => grabbing!.PickHandNow, () => grabbing!.PickCandidates, who => grabbing!.SlidesOnSelf(who),
                who => grabbing!.GrabOnSkin ? 0 : leans!.ArmsOf(who), hand => grabbing!.ArmsNotThere(hand)));
        kissControls = new KissControls(mainConfig, keys, scene, holds, companions, heldFaces, leaning, soundPlayer, consents, participants,
            remotes.Values, byIdent, () => InPvPMatch, skinPicker.PickForKiss, Save);
        hugging = new Hugging(mainConfig, holds, companions, names, IdentOf, Allowed, () => InPvPMatch, statCounts.Count);
        undressing = new Undressing(mainConfig, skinNow, statCounts.Count, PutPartsBack);
        undressControls = new UndressControls(mainConfig, keys, holds, undressing, consents, participants, remotes, () => InPvPMatch, new() {
            Looking = () => partialSelf is { Done: false },
            Start = StartOwnPartial,
            AnyOff = () => partialSwitches.Count != 0,
            Agreed = PartialAgreed, Waiting = PartialWaiting, TakeOff = TakePartOff, Found = PartialFor,
        });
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
        drool = new Drool(mainConfig, whose, faces, fluidPick, propModels, phoneCrowd.Of, () => EditingSettings, () => interaction!.OverlayUp,
            (who, yours) => { if(!yours && EditingAnActor) actorStyles!.RebuildStyle(actorSettings, who); else Save(); });
        var (lists, droolSpots) = (new PickList(), drool.ForPhone());
        wornFace = new WornFace(mainConfig, Save, droolSpots.Drop);
        signSelection = new SignSelection(mainConfig, devKey.IsDev);
        signEdits = new SignEdits(mainConfig, holds, phoneCrowd, mouseOwner, RemoteFor, Save);
        phoneFaces = new PhoneFaces(mainConfig, wornFace, heldFaces, signSelection, signEdits, Save);
        crowdList = new CrowdList(mainConfig, phoneCrowd, wornFace, lists, droolSpots, signSelection, signEdits, Save);
        cumAim = new CumAim(scene, keptOwners, new() {
            ClimaxOn = () => climaxes!.ClimaxOn, ShotTargets = () => shots!.ShotTargets(), PoseActors = () => dpsActors!.DpsPoseActors(),
            SkinPoints = (actor, cloud, points) => SkinPointsNow(actor, cloud, points), LocalOrPair = who => localOne(who) || RemoteFor(who) != null,
            HeartActor = () => hearts!.HeartGposeActor(), BuildFor = Tits.TitsBuildFor,
            Other = who => climaxes!.AimOther(who), Solo = (me, now) => climaxes!.AimSolo(me, now),
        });
        shots = new Shots(scene, copyForTests, remotes, cumGroup, fluidLooks, keptFluid, floorDebug, shotHits, cumAim, cumEyes, propModels, new() {
            Tip = (nint from, nint me, out Vector3 at, out Vector3 dir) => shaftOpening!.ShotTip(from, me, out at, out dir),
            SelfCopy = () => actorSettings.GposeSelfCopy()?.Address, AddComing = list => climaxes!.AddComing(list),
            CumOn = () => mainConfig.CumOn, CageSquirtMode = cages.CageSquirtMode, Caged = who => cages.CageOf(who) != null,
        });
        keptFluidSync = new KeptFluidSync(mainConfig, keptFluid, keptOwners, cumEyes, shots, companions, names, pairRoster, fluidLooks.CumShotLook);
        var penumbra = new ActorPenumbra();
        var actorList = new List<ActorOne>();
        actorAnimations = new ActorAnimations(actorList, penumbra);
        actorLooks = new ActorLooks(actorList, actorAnimations, penumbra, ownObjects, () => clock.Elapsed.TotalSeconds, () => ownActors!.ActorsChanged());
        heldPlayers = new HeldPlayers(() => clock.Elapsed.TotalSeconds, who => WalkSync.SaysWhere(RemoteFor(who)), who => leading!.IsLed(who), companions.CloneSay);
        leashes = new Leashes(mainConfig, companions, carrying, remotes.Values, consents.LeashVisible, consents.LeashAcceptedBy,
            RemoteFor, GposeSession.GposeCopyOf, leashLines, () => MyTune,
            names, NameOf, soundPlayer, holder => propModels.Hide(holder, 0), () => statCounts.Count(ref config.StatLeashesClipped));
        balloons = new Balloons(mainConfig, leashes, companions, IsPlayer,
            (nint holder, int side, out System.Numerics.Vector3 hand) =>
                leashRopes!.FistDrawn(holder, side, phoneBodies.PhoneTurned(holder) || phonePoser!.InCarry(holder), out hand) || leashArms!.FistPoint(holder, side, out hand, out _));
        leashCommands = new LeashCommands(mainConfig, leashes, balloons, carrying, holds, holdPoses, consents, companions, remotes.Values,
            names, NameOf, soundPlayer, Save, () => phone!.PutAway(), (holder, leashed) => leashRopes!.SayIfNoLeashMinion(holder, leashed));
        var leadPeople = new Leading.People(RemoteFor, pairRoster.IsPair, localOne, IdentOf, NameOf, IsPlayer, () => devKey.StrangersTest, WalkAgreedWith,
            WalkAgreed, consents.LeashCrossed, () => following!.Owner);
        handPlans = new HandPlans(mainConfig, holds, previewPlan, looseChains, side => propDoings!.RpHandFull(side));
        var handActions = new Leading.HandActions((hold, at) => handGrips!.StartGrip(hold, at), real => holdHandsKey!.Stop(real),
            handPlans.HandReaches, () => tailDrag!.Dragged, why => tailDrag!.Stop(why));
        leading = new Leading(mainConfig, holds, holdPoses, carrying, companions, heldPlayers, ledAnimation, perf, remotes, byIdent, leadPeople, handActions,
            leashes, looseChains, () => config.LeashPlaceNow && devKey.IsDev());
        walker = new Walker(mainConfig, Save, new(() => config, () => grabbing!.GrabApproaching(), leading.ClaimLead), ledAnimation.SelfSwim, companions.CloneSay);
        measuredSpots = new MeasuredSpots(() => config.MeasuredSpots, (actor, which) => holeSpots!.For(actor, which),
            (nint actor, int which, DpsHole hole, out Vector3 at, out Vector3 way, out Vector3 mid, out Vector3 inside, out Vector3 midBy, out Vector3 insideBy) =>
                holeSpots!.World(actor, which, hole, out at, out way, out mid, out inside, out midBy, out insideBy));
        leashPoints = new LeashPoints(whose, skinNow, measuredSpots, creatures);
        penisModes = new PenisModes(actorSettings, cages, RemoteFor);
        shaftTips = new ShaftTips(actorSettings, penisModes, SettingsDefaults);
        measuredTips = new MeasuredTips(mainConfig, penisModes, cages, shaftTips,
            who => shaftOpening!.PenisTipWorld(who, false, out var end, out var way, bare: true) ? (end, way) : null);
        openMouths = new OpenMouths(whose);
        holeFits = new HoleFits(() => config.HolesFit, measuredSpots, (actor, cloud, points, which, keep) => SkinPointsNow(actor, cloud, points, which: which, keep: keep));
        openHoles = new OpenHoles(whose, scene, holeFits);
        mouthSounds = new MouthSounds(whose, openMouths, voices, plaps, soundPlayer, tally, who => oral!.SetOf(who).LickVolume, actor => toyPosing!.IsStandIn(actor), faces.Impact);
        var propKeys = new PropKeys();
        props = MakeProps(propKeys.Host);
        propFaces = new PropFaces(() => props.Scene, () => props.Count > 0, RpFaceElsewhere,
            new((body, who, index, current) => phonePoser!.StartAfterPhone(body, who, index, current),
                (body, who, index, start, result, touched) => phonePoser!.RememberAfterPhone(body, who, index, start, result, touched),
                (who, index) => phonePoser!.PosedByOthers(who, index),
                (who, at, weight, furthest, skull, restHead) => phonePoser!.TurnEyesTo(who, at, weight, furthest, skull, restHead),
                (who, skull, restHead) => phonePoser!.EyesOnLensAgain(who, skull, restHead)), RpThroatOthers);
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
        bellies = new Bellies(jiggles.JiggleFill);
        propEffects = MakePropEffects();
        breastShape = new BreastShape(scene, whose, (actor, cloud, points, only, which) => SkinPointsNow(actor, cloud, points, only, which: which));
        holeSpots = MakeHoleSpots();
        oral = new Oral(scene, whose, kissing, crouching, leaning, holeSpots, openMouths, openHoles, perf, HandPoser.RubbingTip, HandPoser.FingerShapeUnit,
            RemoteFor, mine => dpsRates!.OralMine(mine), owner => climaxes!.Of(owner).Shot(clock.Elapsed.TotalSeconds) is { Inside: true });
        dpsPick = new DpsPick(scene, holeSpots, who => dpsActors!.GposeActorName(who), (actor, cloud, points) => SkinPointsNow(actor, cloud, points), Save, actor => actorStyles!.RebuildStyle(actorSettings, actor));
        var dpsPeople = new DpsSession.People(RemoteFor, IdentOf, NameOf, PairUidHere);
        shaftNotes = new ShaftNotes(jiggles, openHoles, openMouths);
        testToy = MakeTestToy();
        dpsFingers = new DpsFingers(scene, testToy, penisModes, RemoteFor);
        var dpsBody = new DpsSession.BodyOf(oral.LickOf, dpsFingers.Fingered, dpsFingers.FingeredInWords, penisModes);
        dps = new DpsSession(scene, companions, copyForTests, actorSettings, holeSpots, remotes, byIdent, dpsPeople, dpsBody,
            new(consents.DpsAccepted, consents.DpsAcceptedFor, consents.DpsCanAsk, consents.EndDpsConsent), () => dpsWindow!.IsOpen = true);
        dpsSync = new DpsSync(remotes, consents, IdentOf, dps);
        dpsRecording = new DpsRecording(scene);
        dpsBender = MakeDpsBender();
        patHands = new PatHands(testToy, penisModes, cages, BodyFrameNow);
        shafts = new Shafts(mainConfig, actorSettings, scene, holds, penisModes, testToy, openHoles, voices, shaftWear, perf, remotes.Values,
            new(RemoteFor, (from, on, which) => climaxes!.OralLicked(from, on, which), BodyFrameNow, () => GposeSession.GposePuppetOn,
                () => !renderOrder.CustomizeBeforeUs && frameLists?.Bones.Rests("soft spacing off") == false, () => toyRemote!.ReadRuns()));
        shaftOpening = new ShaftOpening(cages, penisModes, shaftTips, measuredTips, dpsBender, shafts);
        shaftTipPick = new ShaftTipPick(actorSettings, penisModes, shaftTips, measuredTips, shaftOpening.PenisTipWorld,
            (actor, cloud, points) => SkinPointsNow(actor, cloud, points, ZoneKind.Penis),
            actor => { if(actor == 0) Save(); else actorStyles!.RebuildStyle(actorSettings, actor); });
        dpsRates = new DpsRates(scene, actorSettings, testToy, remotes, dpsPeople, localOne);
        jiggleSync = new JiggleSync(bellies, dpsRates.OralMine);
        actorStyles = new GposeStyles(jiggleSync, dpsSpeeds, shafts, names, ipcSettingsChanges.Touch);
        freeArms = new FreeArms(crouching.PosedNow, Lowered, StartLowered, RememberLowered, NoteLowered);
        strokeFollow = new StrokeFollow(scene, cumAim, oral, shafts, skinNow,
            (nint actor, int chain, float grip, out Vector3 at, out Vector3 dir, out int used) => handPoser!.StrokeShaftNow(actor, chain, grip, out at, out dir, out used));
        armsHeldBack = new ArmsHeldBack(scene, freeArms);
        handReach = new HandReach(mainConfig, scene, holds, kissing, leading, springs, looseChains);
        handOverlay = new HandOverlay(mainConfig, () => skinDots.ShowSkin, HandSkin);
        var phoneControls = new PhoneControls(mainConfig, Save);
        phone = new Phone(mainConfig, keys, holds, leashes, leading, ledAnimation, () => fight!.Active,
            phoneFaces, signSelection, wornFace, heldFaces, phoneMouse, phoneCollision, phoneCamera, phoneShape, phoneLight, phoneCaption, phoneControls,
            RemoteFor, Int, Save, () => leashCommands.ToggleLeash(null), () => propDoings!.PhoneMakeRoom(), () => propDoings!.SwapPhoneHand(),
            signEdits, mouseOwner, () => settingsWindow!.IsOpen);
        var skinLanding = new SkinLanding(mainConfig, skinNow, perf, holds);
        var handSpares = new HandSpares();
        handPoser = new HandPoser(this, handSpares, holds, holdPoses, looseChains, arms, skinNow, skinLanding, scene, crouching, stances, dpsSounds, openHoles, measuredSpots, holeSpots, testToy, shafts,
            handDemo, strokeFollow, handFrame, handReach, handOverlay, leans, phone, phoneBodies, null) { Elbows = freeArms };
        var ghostLanding = new SkinLanding(mainConfig, ghostSkin, perf, holds, previewPlan);
        ghostPoser = new HandPoser(this, handSpares, holds, holdPoses, looseChains, arms, ghostSkin, ghostLanding, scene, crouching, stances, dpsSounds, openHoles, measuredSpots, holeSpots, testToy, shafts,
            handDemo, strokeFollow, handFrame, handReach, handOverlay, leans, phone, phoneBodies, new MeasuredGlance()) { Elbows = freeArms };
        handGrips = new HandGrips(mainConfig, grabCircles, testToy, holeSpots, patHands, springs, looseChains, handPoser);
        slapImpacts = new SlapImpacts(config, holds, jiggles, slapsFelt, ownToys, sounds.Clips, soundPlayer, springs, handGrips, statCounts.Count);
        handPreview = new HandPreview(config, perf, Ghosts, overlay, picture, arms, ghostSkin, ghostPoser, previewPlan,
            skinPicker.SkinTarget, handPlans.TryPlanHands, handGrips.NewPlannedHold, who => SelfActor() is { } self && self.Address == who ? self :
                ownActors!.HandsObject is { } actor && actor.Address == who ? actor : null, ghostLanding.ForgetPreview);
        handGrabs = new HandGrabs(mainConfig, holds, handPlans, handGrips, handPreview, scene, testToy, springs,
            (from, on, which) => dpsCommands!.DpsEnd(from, on, which));
        tits = new Tits(mainConfig, scene, breastShape, dpsBender, holeSpots, dpsSpeeds, crouching, leaning, kissing, oral, handPoser, holds, handGrips, springs, ownToys,
            RemoteFor, (from, now) => climaxes!.Of(from).Shot(now, after: 0.5) != null);
        leashArms = new LeashArms(mainConfig, leashes, holds, scene, handPoser, leashPoints, RemoteFor,
            new(Lowered, NoteLowered, StartLowered, RememberLowered, handFrame.StartAfterHands, handFrame.RememberAfterHands));
        leashYanks = new LeashYanks(mainConfig, leashes, leading, ledAnimation, soundPlayer, names, leashArms.FistPoint);
        leashReach = new LeashReach(mainConfig, leashes, leading, leadPeople, soundPlayer, leashPoints, leashArms, who => leashCommands.AttachLeash(who));
        leashMouse = new LeashMouse(mainConfig, keys, mouseOwner, leashes, leashReach, leashYanks, leashPoints, creatures, leading, consents, cameraZoom,
            soundPlayer, names, NameOf, SkinPointsNow);
        holdHandsKey = new HoldHandsKey(mainConfig, keys, holds, leading, leadPeople, leashes, leashReach, companions, names,
            consents.HandsAgreed, ReleaseHandsOn, handGrips);
        handInHand = new HandInHand(holds, holdHandsKey, holdPoses, leading, leadPeople, companions, names, remotes, byIdent,
            consents.HandsAgreed, ReleaseHandsOn, handGrips);
        spotShifts = new SpotShifts(() => config.MeasuredSpots, holeSpots, measuredSpots);
        bodyView = new BodyView(new BodyAims(mainConfig, holeSpots, spotShifts, openMouths, measuredSpots), dpsPick, WorldSteady);
        lineUps = new LineUps(scene, dpsSpeeds, spotShifts, dps, shafts, animByOther, Who);
        ownActors = new Actors(actorList, scene, actorSettings, copyForTests, ownObjects, companions, holds, leading, leashes, carrying, ledAnimation, lineUps,
            actorAnimations, actorLooks, () => fight!.SparringStillThere(), () => grabbing!, () => GposeSession.Puppet, (acting, mouth) => interaction!.Update(acting, mouth));
        liveHands = new LiveHands(handPoser, holds, handGrips, handOverlay, freeArms, looseChains, ownActors, scene, kissing, kissBones, oral, remotes, perf,
            () => gposeSession!.WasGposing, followed => gposeHandPoser!.ApplyGposeHands(followed),
            (who, set, local, cheap) => phonePoser!.HandsWaitForPhone(who, set, local, cheap));
        gposeHandPoser = new GposeHandPoser(holds, ownActors, handPoser, liveHands, handGrips);
        fight = new Fight(mainConfig, scene, copyForTests, companions, carrying, dps, lineUps, handPoser, sounds, soundPlayer, remotes,
            new(RemoteFor, IdentOf, NameOf, PairUidHere, ownActors.LabelOf, localOne),
            new(() => keys.Typing, () => NoFollowHere, devKey.IsDev, () => grabbing!.EndGrab(), statCounts.Count, consents.FightToldNo, consents.AskFight, Int));
        fightWindow = new FightWindow(fight, consents, mainConfig, Save, NameOf);
        // (a pose added between frames already counts for timing)
        var scenePoses = new List<(nint Giver, nint Receiver, int Hole)>();
        externalTiming = new ExternalTiming(scenePoses, static () => Client.IsGPosing);
        animationSync = new AnimationSync(mainConfig, pairRoster.Peers, remotes, new() {
            Uid = () => pairRoster.Uid, Authorized = pairRoster.OwnerOf, NameOf = NameOf, AutoPref = pairList.AutoPrefForUid, MakeAutoPref = pairList.AutoPrefMakeForUid,
            Fighting = () => fight.Active, PhoneUp = () => phone.IsOut, Ask = consents.ConsentPrompt, Save = Save
        }, lineUps, dpsSpeeds, externalTiming, held => sequence!.SequenceReleaseTimed(held, scenePoses));
        sceneAligns = new SceneAligns(spotShifts, holeSpots, oral, dpsBender, crouching, ownActors.Is, ownActors.OfMine,
            (from, on, side, anal) => dpsHands!.HandFingers(from, on, side, anal));
        posedDps = new PosedDps(holeSpots, actorSettings, sceneAligns, animationSync, scenePoses, externalTiming, Save);
        dangles = new Dangles(scene, lineUps, remotes, actorSettings, new(MineFor, ownActors.Is,
            scene.InCarryPose, (who, zone) => holds.AnyHandOn(who, zone)?.Stroking,
            DangleHands, CarryLooseWithin, () => ownActors.InScene, () => InPvPMatch, () => InCutscene));
        toyRemote = new ToyRemote(mainConfig, scene, copyForTests, companions, holds, testToy, holeSpots, measuredSpots, breastShape, names, remotes, byIdent,
            new(RemoteFor, IdentOf, NameOf, PairUidHere),
            new(consents.RemoteToyAccepted, consents.RemoteToyEndFor, consents.ExpireRemoteToyDenials, consents.ClearRemoteToyConsent, consents.RemoteToyRequest),
            new(() => phone.IsOut, () => phone.TakeOut(forRemote: true), phone.PutRemoteAway, phone.SideOf),
            handGrips, handGrabs, skinPicker.SkinTarget, () => NoFollowHere, Save);
        surfaceLook = new SurfaceLook(overlay, picture, Ghosts.GhostHostReady, PropGhost.RpSpotUnder, standIns);
        handleScreen = new HandleScreen(phone.LensNow);
        handleGhost = new HandleGhost(config, mouseOwner, handleScreen, Ghosts, overlay, picture);
        drinkColour = new DrinkColour(props, () => clock.Elapsed.TotalSeconds, propModels.ModelOf, () => propPack.Folder);
        dpsActors = new DpsActors(ownActors.All, standIns, ownActors.LabelOf, NameOf);
        dpsProfiles = new DpsProfiles(actorSettings, dpsActors, NameOf, actor => actorStyles.RebuildStyle(actorSettings, actor));
        dpsPresets = new DpsPresets(actorSettings, dpsProfiles, dpsActors, posedDps, NameOf, Save);
        holeSeeThrough = new HoleSeeThrough(actorSettings);
        phonePoser = new PhonePoser(mainConfig, phone, phoneCamera, phoneShape, phoneBodies,
            scene, holds, handPoser, placedHands, leashArms, skinNow, propModels, crouching, kissing, stances, tits, oral, faces,
            remotes, RemoteFor, liveHands, handFrame);
        leashRopes = new LeashRopes(mainConfig, leashes, leashArms, leashYanks, holds, companions, leashPoints, skinNow,
            propModels, standIns, standInLooks, soundPlayer, perf, RemoteFor, TuneFor);
        strings = new Strings(mainConfig, whose, holeSpots, measuredTips, fluidLooks, puddles, shaftOpening.PenisTipWorld, shaftTips.TipSettingsOf, propModels);
        drips = new Drips(mainConfig, whose, holeSpots, scene, names, fluidLooks, puddles, strings, propModels, ownActors.Is, RemoteFor);
        flood = new Flood(mainConfig, whose, holeSpots, openHoles, bellies, fluidLooks, keptFluid, drips, propModels);
        pullOutRope = new PullOutRope(mainConfig, whose, holeSpots, scene, shots, flood, drips, strings, shaftOpening.PenisTipWorld, fluidLooks.CumShotLook, propModels);
        jets = new Jets(mainConfig, whose, scene, holeSpots, testToy, fluidPick, propModels, puddles, remotes, new() {
            SettingsFor = SettingsFor, RemoteFor = RemoteFor, SceneMode = () => ownActors.InScene, IsActor = ownActors.Is,
            PosedPairOrSelf = who => actorSettings.IsPairCopy(who) || ReferenceEquals(actorSettings.Own(who), mainConfig),   // (a pair's copy, or your own character, posed as someone else)
            Grabs = grabbedBreasts.BreastGrabs, GrabbedTitsNow = grabbedBreasts.GrabbedTitsNow, FingeredInWords = dpsFingers.FingeredInWords, HandFingers = dpsFingers.HandFingers,
            OralLickOf = oral.LickOf, ToyboxTaken = () => toyPosing!.Taken(), CageSquirtMode = cages.CageSquirtMode, CageOf = cages.CageOf, CageHole = cages.CageHole,
            DevOpen = () => dpsDevWindow!.IsOpen,
            AddLegMeasures = stances.AddLegMeasures, MeasureLegs = stances.MeasureLegs, PreviewMeasures = handPreview.PreviewMeasures,
        });
        toysOnBodies = new ToysOnBodies(mainConfig, toyRemote, holeSpots, openHoles, leashPoints, leashes, penisModes, propModels, skinNow, jiggles, voices, soundPlayer, faces,
            (nint who, out List<Vector3> line, out float radius) => toyPosing!.ShaftLineWorld(who, out line, out radius), phone);
        toyPosing = new ToyPosing(scene, handPoser, placedHands, holeSpots, testToy, propModels, jiggles, openMouths, openHoles, toysOnBodies, new() {
            Settings = () => config, RemoteFor = RemoteFor, PhoneUp = () => phone.IsOut, PhoneSideOf = phone.SideOf,
            FromProp = (who, side) => propHands!.RpHandForToy(who, side), PropWeight = (who, side) => propHands!.RpArmWeight(who, side),
            StartAfterHands = handFrame.StartAfterHands, RememberAfterHands = handFrame.RememberAfterHands, RpClock = () => RpClock,
            Fingered = dpsFingers.Fingered, PenisModeOf = penisModes.PenisModeOf, PenisZone = PenisZone,
            Tip = who => shaftOpening.PenisTipWorld(who, true, out var tip, out _, skinTip: true) ? tip : null,
            BallBones = BallBonesFor, NipplePoint = leashPoints.NipplePoint,
            SoloT = who => climaxes!.Of(who).SoloT, SoloStrokeSpeed = who => climaxes!.SoloStrokeSpeed(who), RemoteRuns = () => toyRemote.Runs,
            RemoteShake = toyRemote.ShakeOf,
        });
        milkKey = new MilkKey(mainConfig, whose, holds, springs, jets, remotes, byIdent, IdentOf);
        climaxCapture = new ClimaxCapture(scene, copyForTests, faces, SelfActor);
        climaxes = new Climaxes(mainConfig, scene, copyForTests, holds, faces, toyPosing, penisModes, cages, shafts, shaftOpening,
            dpsSpeeds, dpsBender, dpsSounds, oral, openHoles, bellies, skinNow, shots, shotHits, cumAim, cumGroup, keptFluid, flood, drips, jets, strings, tits, grabbedBreasts, milkKey,
            new(RemoteFor, dpsFingers.HandFingers, statCounts.Count, statCounts.CountClimax, climaxCapture.ClearCaptureTargets, climaxCapture.CaptureThis, () => grabTits!.GrabTitsState()));
        dpsHands = new HandDps(actorSettings, scene, holds, handPoser, dps, dpsRates, dpsFingers, holeSpots, testToy, patHands, shafts, springs, climaxes,
            oral, openMouths, voices, tally, ownToys, names, remotes.Values, dpsPeople, handPlans, handGrips);
        toybox = new Toybox(() => config, Save, remotes, props, toyPosing, new(RemoteFor, IdentOf, localOne, dpsFingers.Fingered, penisModes.PenisModeOf, NameOf), consents, keys);
        tipsiness = new Tipsiness(mainConfig, remotes, new(() => SelfActor()?.Address ?? 0, Tipsiness.Place.Here), new(who => standing!.SwayOf(who), who => passedOut!.Lids(who)), () => RpClock);
        leanView = new LeanView(overlay, standIns);
        propGhost = new PropGhost(config, propPack, Ghosts, overlay, surfaceLook, leanView);
        leanPoses = new LeanPoses(config, grips, mouseOwner, propFaces);
        propHands = MakePropHands();
        heldThings = new HeldThings(props, propHands);
        placedProps = new PlacedProps(props, () => tumbling!.Lifted, id => tumbling!.RpMoving(id));
        propDoings = MakePropDoings();
        slapBack = new SlapBack(holds, handModes, propDoings, consents.TouchRefused);
        restingHands = new RestingHands(mainConfig, scene, holds, hugging, propDoings, arms, skinNow, names, leans);
        propOwners = new PropOwners(consents, propKeys, props, propHands, propDoings, looseModels, remotes, placedProps);
        propSharing = new PropSharing(mainConfig, consents, props, propHands, propDoings, propWaits, propOwners, scene, faces, companions, remotes, byIdent, NameOf, leans, type => throwing!.RpSmokeOf(type));
        var map = new TumbleMap(RagAround.Look, RagAround.RpHits);
        wrecks = new Wrecks(looseModels, propModels, soundPlayer, propEffects, map.Hits.Invoke);
        tumbling = new Tumbling(mainConfig, props, propOwners, propMessages, placedProps, propGhost, propFaces, mouseOwner, soundPlayer, wrecks, leashYanks,
            byIdent, IdentOf, consents, map);
        ballGame = new BallGame(mainConfig, props, propPack, propDoings, propOwners, propMessages, tipsiness, soundPlayer, tumbling, byIdent, IdentOf, Save, map);
        throwing = new Throwing(mainConfig, props, propHands, propDoings, propWaits, propSharing, propMessages, propFaces, placedProps, propGhost,
            mouseOwner, soundPlayer, tumbling, ballGame, wrecks, propPack, propEffects, companions, consents, participants, map);
        propWords = new PropWords(mainConfig, props, propPack, propHands, drinkColour, propOwners, propSharing, propMessages, remotes, pairRoster,
            IdentOf, placedProps, tumbling, throwing);
        plainModels = new PlainModels(mainConfig, props, propPack, propModels, looseModels, ownObjects, standInLooks, propMessages, placedProps);
        propsFrame = MakePropsFrame();
        propBench = new PropBench(mainConfig, props, propPack, propModels, looseModels, ownObjects, propsFrame, plainModels, SelfActor, devKey.IsDev, Save,
            RpGroups.Select(g => (g.Tab.ToString(), g.Title, g.Props)), RpName, map.Hits, p => Tumbling.RpShape(p));
        HearProps();
        unsafe {
            passedOut = new PassedOut(mainConfig, tipsiness, remotes, new(() => SelfActor()?.Address ?? 0, RemoteFor, () => tipsiness.Off || InDuty || Client.IsGPosing || fight.Down),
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
        standing = MakeStandingBody();
        leanPlans = new LeanPlans(leans, leanPoses, standing, propHands, grips, LeanFingers);
        leanAgain = new LeanAgain(leans, props, toybox, holds, propHands, propDoings, standing, slapBack, phone);
        tipsyScreen = new TipsyScreen(mainConfig, tipsiness, passedOut, dpsSounds, overlay, picture, new(() => SelfActor()?.Address ?? 0, () => phone.IsOut && phone.Mode != 2, () => GameGui.GameUiHidden && InCutscene), Ghosts.GhostHostReady, () => RpClock);
        grabbing = new Grabbing(config, holds, mouseOwner, handleScreen, handleGhost, freeArms, actorSettings, remotes.Values,
            () => UiScale, ComboLabel, PluginTip.Show, perf, names, tipsyScreen, propDoings, grabCircles, grabMesh, handPreview, slapImpacts, springs, looseChains,
            handModes, handPlans, handGrips, handGrabs, slapBack, dpsHands, walker, leadPeople,
            new(phone, () => interaction!.SayGrabKeyUp(), Save),
            new(() => interaction!.GrabAllowed(), consents.TouchRefused, consents.HairRefused),
            new(skinPicker.SkinTarget, (who, kind) => SkinCovers(who, kind) || SkinLacks(who, kind), SkinReady),
            new((Vector2 mouse, in Target target, int vertex) => leanPicker!.LeanInstead(mouse, in target, vertex), (mouse, grabOn) => { if(!RpPlaceByGrab(mouse) && grabOn) leanPicker!.LeanHover(mouse); }),   // (the group key alone can still put a prop down)
            (t, button) => tailDrag!.Clicked(t, button));
        interaction = new Interaction(config, keys, handModes, grabbing, handPreview, kissControls, phone, () => HandsRunning);
        tailDrag = new TailDrag(mainConfig, holds, carrying, carryPoser, carryPeople, leashes, leading, looseChains, grabbing, handPlans, handGrips,
            consents.TouchRefused, consents.TailDragAccepted);
        following = new Following(mainConfig, walker, holds, holdHandsKey, leading, leadPeople, companions, carrying, leashes, grabbing, names, remotes, consents, letGo,
            new(devKey.IsDev, () => NoFollowHere, statCounts.Count, () => { knownCodes.SaveKnownCodes(false, false); statCounts.Save(); }));
        walkSync = new WalkSync(following, leading, leadPeople, ledAnimation, holds, holdHandsKey, consents);
        legHandles = new LegHandles(mouseOwner, handleScreen, handleGhost, grabbing, RemoteFor, () => UiScale, PluginTip.Show);
        leanPicker = new LeanPicker(config, leans, leanAgain, leanPlans, leanView, standing, props, propPack, propHands, handPreview, surfaceLook, overlay, Ghosts,
            mouseOwner, phoneMouse, grabbing, holds.HandBusy, skinPicker, PickUnderCursor, () => UiScale);
        leanPreview = new LeanPreview(config, leans, leanPicker, grips, propHands, handPoser, overlay, Ghosts);
        leanHandles = new LeanHandles(config, leans, leanPicker, standing, propHands, mouseOwner, grabbing, handleGhost, legHandles, keys, () => UiScale, PluginTip.Show);
        leanFrame = new LeanFrame(config, leans, leanAgain, leanPicker, leanPoses, standing, propPack, props, propHands, mouseOwner, remotes.Values);
        propOffers = new PropOffers(mainConfig, props, propDoings, propSharing, propHands, standing, tipsyScreen, flameDrag, mouseOwner.BlockGrab, Image);
        var propMenus = new PropMenus(props, propDoings, propOwners);
        propHandles = new PropHandles(config, props, placedProps, propGhost, propModels, propDoings, propOwners, propFaces, mouseOwner, surfaceLook, tipsyScreen,
            propHands, handleGhost, handleScreen, grabbing, propOffers, overlay, Save, leanView,
            propMenus, ballGame, tumbling, throwing);
        passedOutBubble = new PassedOutBubble(passedOut, mainConfig, Image);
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
        var bindings = new KeyBindings(mainConfig, keys, keyConditions, kissControls, Save);
        var dpsButtons = new Lazy<DpsButtons>(() => new(mainConfig, dps, dpsCommands!, grabTits!, handDpsEdit!, speed => DpsSpeedSet = speed));
        // (each window samples the same buttons at its own pace)
        MainTiles MakeTiles() => new(mainConfig, holdHandsKey, carrying, tailDrag, kissControls, hugging, leashes, leashCommands,
            fight, phone, phoneSnap, dangleWindow!, faceWindow!, signSelection, signsWindow!, props, rpWindow, characterStatus!);
        // (registered first, before the windows its buttons open)
        var mainPanel = new Lazy<MainPanel>(() => new(mainConfig, bindings, MakeTiles(),
            new RightNow(mainConfig, holds, handGrabs, kissControls, hugging, carrying, leashes, fight,
                animationSync, propDoings, toybox, toyRemote, grabTits!, scene, NameOf, phone),
            interactionStop!, Ghosts, introWindow!, devWindow!, statsWindow!, optionsWindow!,
            quickBarWindow!, quickBar!,
            dpsButtons.Value, hearts!, dpsCommands!, pluginLinks, animationSync,
            pairListView!, syncToolbar!, remotes.Values, onlineCount!, serverLink!, Save));
        settingsWindow = new SettingsWindow(mainPanel, () => frameLists?.Resting, () => hookProblem);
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
        var connection = new Lazy<SettingsConnection>(() => new(pairRoster, autoPairs, remotes.Values, serverLink!, onlineCount!, NameOf, SupportHeader));
        optionsWindow = new OptionsWindow(mainConfig, keys, keyConditions, Ghosts, ownToys, pluginLinks, connection, statsPage,
            new UndressPage(undressing, undressControls, clothes), spotPage, dropdowns, dpsPages, setup, actorSettings,
            dpsProfiles, testToy, Save, c => { if(keys.UpdateKeyCapture(c)) Save(); }, bindings.BindingButton);
        windows.AddWindow(optionsWindow);
        tuningWindow = new TuningWindow(devKey, new HandTuning(mainConfig, handGrabs, skinDots, oral, handOverlay, Save));
        windows.AddWindow(tuningWindow);
        // (what some of its tabs show is made further down)
        devWindow = new DevWindow(devKey, new Lazy<DevPanel>(() => new(mainConfig, onlineCount!, syncToolbar!, plaps, springs, tuningWindow,
            new TestCopyPage(copyForTests, fight),
            new LeashDevPage(mainConfig, leashYanks, new LeashSpotRows(mainConfig, leashes, leashMouse, NameOf), new LeashSkinTuner(mainConfig, standInLooks, propModels)),
            new PhoneDevPage(mainConfig, phone), new SignsDevPage(mainConfig, signs!, signSelection), new DevDistance(puddles), Save)));
        devWindows.AddWindow(devWindow);
        windows.AddWindow(leashCommands.MakeWindow(false, dpsActors.DpsPoseActors, dpsActors.DpsPoseTarget, leashYanks));
        windows.AddWindow(leashCommands.MakeWindow(true, dpsActors.DpsPoseActors, dpsActors.DpsPoseTarget, leashYanks));
        windows.AddWindow(carrying.MakeCarryWindow());
        gposeWindow = new GposeWindow(mainConfig, standIns, holds, kissing, kissControls, poseExport, dpsActors, NameOf,
            () => handModes.Locked, _ => handModes.ToggleLock(),
            on => { config.GposeAutoOpen = on; Save(); }, () => dpsWindow!.Toggle());
        windows.AddWindow(gposeWindow);
        holdHandsWindow = new HoldHandsWindow(holds, handInHand, holdPoses, leading, NameOf, Save);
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
            remotes, byIdent, new(RemoteFor, IdentOf, NameOf, who => !pairRoster.IsPair(who) && !localOne(who) && !devKey.StrangersTest),
            new(consents.TouchRefused, consents.DpsOkFrom, consents.PairTouchAllowed), Save, () => NoFollowHere, devKey.IsDev);
        dpsCommands = new DpsCommands(actorSettings, dps, posedDps, lineUps, dpsRecording, openMouths, openHoles, shafts, toybox, consents,
            dpsWindow, remotes, toyRemote, grabTits, () => NoFollowHere, Save);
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
        hearts = new ClimaxHearts(mainConfig, actorSettings, scene, climaxes, sequence, sharedClimax, shafts, shaftTips, shaftOpening, shaftTipPick,
            standIns, floorDebug, bodyView, dpsSpeeds, dpsCommands, names, penisModes, holeSpots, toyPosing, keptFluid, shots, drips, jets, flood, cumAim, cumGroup, grabTits, grabbedBreasts,
            new(() => ownActors.Controlled?.Address ?? 0, () => ownActors.ControlOn, dpsFingers.FingeredInWords, Save, speed => DpsSpeedSet = speed, bindings.HeartBindPopup, statCounts.CountClimax));
        dpsPosePage = new DpsPosePage(mainConfig, dpsActors, posedDps, hearts, testToy, carrying, holds, leashes, Save, dpsButtons.Value.DpsSpeedSlider);
        gposeSession = new GposeSession(store, actorSettings, ownActors, ownObjects, standIns, companions, remotes, holds, holdPoses, carrying,
            kissControls.Mine, kissing, poseExport, dps, posedDps, animationSync, stances, standing, oral,
            grabbing, tailDrag, new(() => gposeWindow.GposeWindowsEnter(dpsWindow, hearts, actorsPanel), () => gposeWindow.GposeWindowsLeave(dpsWindow, hearts),
                () => gposeWindow.IsOpen = false),
            new(() => handModes.Locked, handModes.SetLock), NameOf);
        var gposeLinks = new GposeLinks(mainConfig, posedDps, carrying, holds, holdPoses, leashes);
        var gposeActors = new GposeActors(dpsActors, actorSettings, actorStyles, measuredSpots, holeSpots, climaxes, crouching);
        dpsFrame = new DpsFrame(scene, actorSettings, dps, posedDps, dpsCommands, consents, dpsPick, dpsBender, openMouths, dpsRecording, shafts, breastShape,
            remotes, dpsPeople, dpsBody, dpsWindow, dpsProfiles, () => NoFollowHere, new(gposeSession.RememberDpsBeforeGpose, phone));
        ipc = new Ipc(actorSettings, ipcSettingsChanges, gposeActors, gposeLinks, posedDps, externalTiming, animationSync, dpsPresets,
            sceneAligns, crouching, hearts, dpsCommands, dpsFrame, Save);
        remoteToyWindow = new RemoteToyWindow(toyRemote, mainConfig, consents, remotes, NameOf, phonePoser.RemoteAt, Save);
        windows.AddWindow(remoteToyWindow);
        timelineWindow = new TimelineWindow(timeline, sequence, copyForTests, playing);
        windows.AddWindow(timelineWindow);
        dpsDevWindow = new DpsDevWindow(actorSettings, faces, expressionCapture, drips, flood, strings, jets, fluidPick, copyForTests, () => climaxes.ClimaxOn, Save);
        windows.AddWindow(dpsDevWindow);
        dpsConfigWindow = new DpsConfigWindow(spotPage, actorSettings, dpsProfiles, new HolePresets(actorSettings, dpsProfiles, dpsActors.GposeActorName, Save),
            holeSeeThrough, testToy, Save);
        toyboxWindow = new ToyboxWindow(this, toybox, toyPosing, handleScreen, mouseOwner,
            new(handleGhost.HandleReady, handleGhost.HandleSeen, handleGhost.LightHandle, handleGhost.MouseOffHand, grabbing.ElbowHandle), keys, bindings);
        windows.AddWindow(toyboxWindow);
        windows.AddWindow(dpsConfigWindow);
        perfWindow = new PerfWindowView(perf);
        devWindows.AddWindow(perfWindow);
        statsWindow = new StatsWindow(mainConfig);
        windows.AddWindow(statsWindow);
        cageWindow = new CageWindow(this, cages, () => { var (items, names) = clothes.ForCages(); return new(mainConfig.Cages, items, names); }, undressing.WornNow);
        windows.AddWindow(cageWindow);
        dangleWindow = new DangleWindow(this, () => config);
        windows.AddWindow(dangleWindow);
        pairEmotes = new PairEmotes(mainConfig, leaning, pairRoster, remotes, signSelection, holds, fight, ownActors, phone, NameOf,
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
        characterStatus = new CharacterStatus(mainConfig, remotes, RemoteFor, companions.HiddenForClone);
        hiddenNamePlates = new HiddenNamePlates(() => companions.AnyCopies, address => companions.PairHidden(address, false));
        targetCircle = new TargetCircle(address => companions.PairHidden(address, true));
        signs = new Signs(mainConfig, signSelection, pairEmotes, fight, holds, scene, handPoser, placedHands, leaning, faces,
            phoneFaces, phoneCrowd, remotes, RemoteFor,
            new(() => phone.IsOut, phone.SideOf, phoneBodies.InPhonePose, who => phoneBodies.CrowdBusy(who), phone.ShotFor),
            new(handFrame.StartAfterHands, handFrame.RememberAfterHands, Lowered), signEdits,
            (who, side) => leashArms.Fist(who, side) || leashArms.Carrying(who), balloons.Dangles, LiveHands.HandsOffBeyond, ByAddress.Map<PutArm>());
        idleWearers = new IdleWearers(mainConfig, scene, actorSettings, heldFaces, capturedFaces, phoneCrowd, signs, pairEmotes, props, propFaces, tipsiness, ledAnimation,
            remotes, RemoteFor, phone);
        faceReasons = new FaceReasons(mainConfig, scene, actorSettings, faces, idleWearers, drool, voices, climaxes, dpsFingers, grabbedBreasts, testToy, toyPosing, toyRemote,
            propFaces, phoneCrowd, crowdLooks, handFrame, RemoteFor, phone);
        var quickCatalog = new QuickCatalog();
        quickBar = new QuickBar(mainConfig, quickCatalog, Save);
        signsWindow = new SignsWindow(signs, signSelection, pairEmotes, mainConfig, width => optionsWindow.EmoteSwitch(ref mainConfig.PairEmotes, width), devKey.IsDev, Save,
            quickBar, signEdits);
        windows.AddWindow(signsWindow);
        interactionStop = new InteractionStop(mainConfig, consents, propDoings, signs, wornFace, fight, letGo.Now, phone, Save);
        signHandles = new SignHandles(signs, signEdits, signSelection, signsWindow, pairEmotes, phone, phoneFaces, phoneCrowd, holds,
            mouseOwner, grabbing, handleGhost, handleScreen);
        bodyCommands = new BodyCommands(mainConfig, penisModes, shafts, climaxes, hearts, climaxCapture, openHoles, bellies, flood, jets, keptFluid);
        namedCommands = new NamedCommands(wornFace, phoneFaces, signSelection, signs, pairEmotes, phone, Save);
        stateOut = MakeStateOut();
        stateIn = MakeStateIn();
        serverLink = new ServerLink(mainConfig, pairRoster, autoPairs, knownCodes, pairList, pairSounds, consents, byIdent,
            stateIn, stateOut, endpoint, DropRemote, DropAllRemotes, ReceiveState);
        onlineCount = new OnlineCount(serverLink);
        serverInfoBar = new ServerInfoBar(mainConfig, serverLink, pairRoster, new NearbyPairs(remotes.Values, NameOf), settingsWindow, optionsWindow);
        pairListView = new PairListView(mainConfig, pairRoster, pairList, autoPairs, pairSounds, serverLink, byIdent, pairMenu,
            new PairAudioUi(mainConfig, consents, pairList, pairSounds));
        syncToolbar = new SyncToolbar(mainConfig, serverLink, onlineCount, autoPairs, pairRoster, pairSounds, walker, pairListView, optionsWindow.Consent);
        windows.AddWindow(characterStatus.Window = new StatusWindow(mainConfig, characterStatus));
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
        ContextMenu.OnMenuOpened += pairPermissions.OnPairMenuOpened;
        Interface.UiBuilder.OpenMainUi += OpenSettings;
        Interface.UiBuilder.OpenConfigUi += OpenSettings;
        foreach(var name in CommandNames)
            Commands.AddHandler(name, new CommandInfo((_, args) => OnCommand(args)) {
                HelpMessage = "Open Slappy & Grabby settings. /slappy on | off: the whole plugin. /slappy stop (or letgo): let go of everything. /slappy clean: wipe all the cum around away (clean me: just you). /slappy climax: the heart's buttons out (again: away). /slappy cum: climax now. /slappy soft | hard: your penis (/slappy penis 0-100: how hard). /slappy flood (extreme) (pussy | anus): let it out. /slappy unleash: slip off a pair's leash. /slappy move: drag the status notes where you want them.",
                ShowInHelp = name == CommandNames[0],
            });
        PresenceStart();
        Presence.Gone += actorSettings.StopEditing;
        Presence.Gone += mouseOwner.Gone;
        Presence.Left += ballGame.RpRoundsLeft;
        mouseOwner.HandLetGo += up => leans.LeanReleased(up, handModes.Locked);
        // (a hug asks just once and gives up after 4 s - behind a crowd asked for every frame it might never get its turn)
        UseSkins(() => config.SurfaceSkin, actor => hugging.WaitsFor(actor) || holds.HeldBy(actor), () => SelfActor()?.Address ?? 0);
        Presence.Gone += SkinGone;
        Presence.Left += SkinsLeft;
        UseMeasured(new() {
            Wanted = () => config.MeasuredSpots, On = () => config.Enabled, Ready = () => LibrariesReady, Tied = MeasuredTied,
            MayGrab = who => pairRoster.IsPair(who) || localOne(who) || devKey.StrangersTest, ShotAt = MeasuredShotAt, Who = Who,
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
        frameLists = MakeFrameLists(slapsFelt);   // (last: from here on the frame runs - CodeReady)
    }

    // ---- where somebody's spot is (HoleSpots.cs)

    private readonly HoleSpots holeSpots;
    private unsafe HoleSpots MakeHoleSpots() => new(remotes, measuredSpots, openMouths, new(
        // (GPose: an actor with settings of its own)
        (who, which) => actorSettings.SceneMode && actorSettings.Own(who) is { } own ? HoleIn(own, which) : null, who => ownActors.IsLocal(who), which => HoleIn(config, which), NameOf,
        TitsCleavageAt, breastShape.TitsDepthFor));

    /// <summary>The bottom of their cleavage (model): off their skin, where it's been found on it - by the bones, else.</summary>
    private unsafe bool TitsCleavageAt(nint actor, Body body, hkaPose* pose, Vector3 chestAt, Quaternion chestTurn, out Vector3 at) {
        if(!breastShape.TitsFromSkin(actor, out var fromSkin)) return breastShape.TitsCleavage(actor, body, pose, chestTurn, out at, out _);
        at = chestAt + Vector3.Transform(fromSkin, chestTurn);
        return true;
    }

    // ---- the bend (DpsBend.cs)

    private readonly ShaftNotes shaftNotes;
    private readonly DpsRecording dpsRecording;
    private readonly DpsBender dpsBender;
    private DpsBender MakeDpsBender() => new(scene, holeSpots, measuredTips, holeFits, dpsRecording, shaftNotes, dpsSounds, new(oral.OnPussy, breastShape.TitsTakeBend, scene.CarryMoved,
        CarryLooseWithin, knots.DpsKnot));

    // ---- the test toy (DpsProp.cs)

    internal readonly TestToy testToy;
    private unsafe TestToy MakeTestToy() => new(() => config, holeSpots, shaftNotes, propModels, new(() => config.DpsOn && !SelfLalafell, which => HoleIn(config, which)));

    private PerfDoing PerfDoingNow() {
        if(grabbing.PressedPart is { Grabbing: true }) {
            if(hands[0] is { Releasing: false } && hands[1] is { Releasing: false }) return PerfDoing.BothHands;
            return grabMesh.GrabSliding ? PerfDoing.Slide : PerfDoing.Grab;
        }
        if(grabMesh.GrabSliding) return PerfDoing.Slide;
        return handPreview.Showing ? PerfDoing.Preview : PerfDoing.Idle;
    }

    // Only the recorder asks for the props, toys and actors in the scene.
    private PerfCounts CountForPerf(bool part) {
        int players = 0, pairs = 0, pairHands = 0;
        foreach(var obj in Objects) if(obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc) players++;
        foreach(var remote in remotes.Values) { if(remote.Owner == 0) continue; pairs++; if(remote.Hands[0] != null || remote.Hands[1] != null) pairHands++; }
        return new(players, pairs, pairHands, shafts.Tracked, scene.Stances.Count, kissing.Count, scene.Dps.Count, scene.Strokes.Count,
            carrying.CarryCount, scene.Carries.Count, SkinCount, Followed.Count, jets.MeasuredCount, keptFluid.Groups,
            part ? props.All.Count(i => !i.Going) : 0, part ? toybox.Now.Length : 0, part && Client.IsGPosing ? dpsActors.DpsPoseActors().Count : null);
    }

    private bool[] DangleHands(nint actor) {
        var self = SelfActor()?.Address ?? 0;
        var remote = actor == self ? null : RemoteFor(actor);
        var handBusy = new bool[2];
        for(var side = 0; side < 2; side++) handBusy[side] = signs.HasSignArm(actor, side) ||
            (actor == self ? hands[side] != null : remote?.Hands[side] != null);
        return handBusy;
    }

    private void OpenSettings() => settingsWindow.IsOpen = true;
    /// <summary>Your settings have changed: written in a moment (SettingsStore.cs).</summary>
    internal void Save() {
        consents.AutoPrefsFollow();   // (a default changed: the auto pairs it wasn't changed for go along - ConsentRules.cs)
        ipcSettingsChanges.Touch();   // (IPC: whether they're other than they were, told - IpcGpose.cs)
        store.Changed();
    }

    private (bool You, bool Test, ActorOne? Actor) LogActor(nint who) {
        if(who == Objects.LocalPlayer?.Address || Client.IsGPosing && who == actorSettings.GposeSelfCopy()?.Address) return (true, false, null);
        if(copyForTests.Is(who)) return (false, true, null);
        foreach(var a in ownActors.Shown) if(a.Address == who) return (false, false, a);
        return default;
    }

    private string? LogPair(nint who) => RemoteFor(who)?.Uid;

    internal string SupportHeader(string summary) {
        var changed = SupportSettings.Changed(mainConfig, SettingsDefaults);
        return SupportSessions.Header(summary, SupportSessions.Versions(), pluginLinks.PluginsSaid(), config.SyncPairs.Count, remotes.Values.Count(r => r.Owner != 0), changed);
    }

    /// <summary>Held or carried by you, or on a leash of yours (GPose: on any there).</summary>
    private MeasuredTie MeasuredTied(nint actor) {
        if(grabbing.PressedPart?.Actor == actor || hands[0]?.Actor == actor || hands[1]?.Actor == actor || carrying.CarryInvolves(actor)) return MeasuredTie.Held;
        foreach(var (_, line) in leashes.PosedNow) if(line.Actor == actor) return MeasuredTie.Leashed;
        return leashes.LeashLineOf(actor) != null ? MeasuredTie.Leashed : MeasuredTie.None;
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
        if(tally.Due(now, scene.Dps.Count == 0 ? 5 : 30)) statCounts.Write();
        using var lent1 = Spare.Set(out HashSet<nint> inIt);
        var strokes = scene.Strokes;
        // (the one with it in their mouth: no moans from that - their sucks and gags are its sounds)
        // (fingering her - or maybe, not known yet: from the fingers really in her, not the hand on its way - HandDps.cs)
        foreach(var (from, on, which, _) in scene.Dps) {
            if(!DpsLink.Hand(which) || (dpsFingers.Fingered(from) == false && !scene.Dps.Anal(from, on, which)) || strokes.FingersIn(from)) inIt.Add(from);
            if(which is not (2 or DpsLeftHand or DpsRightHand or DpsTits)) inIt.Add(on);
        }
        foreach(var (from, _, _, finger) in strokes) if(!finger || strokes.FingersIn(from)) inIt.Add(from);   // (a stroke this game wasn't told the DPS of: a pair on themselves)
        foreach(var (_, on) in grabbedBreasts.BreastGrabs()) inIt.Add(on);   // (their breasts played with: they moan)
        foreach(var run in toyRemote.Runs) if(run.Active) inIt.Add(run.Receiver);   // (their toys buzzing on a remote - RemoteToy.cs)
        foreach(var (toyOn, toySpot) in toyPosing.Taken()) if(toySpot != 2) inIt.Add(toyOn);   // (a Toybox toy in them, a sleeve or the wand on them)
        if(testToy.Working is 0 or 1 && SelfActor() is { } propOn) inIt.Add(propOn.Address);   // (the test prop in you)
        // (a mouth busy - a shaft in it, or licking: no moans out of it, whatever's done to them meanwhile - in a 69, say;
        // its sucks, gags and licks are its sounds)
        foreach(var (from, on, which, _) in scene.Dps) if(which == 2 && from != on && on != 0) inIt.Remove(on);
        using var lent2 = Spare.Map(out Dictionary<nint, Voices.Person> people);
        foreach(var who in inIt)
            people[who] = new(Silent: !ObjectAlive(who) || LalaGuard(who), dpsHands.StrokeRate(who), climaxes.SoloPaceOf(who),
                climaxes.HasSoloPace(who) && climaxes.Of(who).SoloT is >= 0 and < SoloBuild and var since ? SoloBuild - since : double.PositiveInfinity);
        voices.Update(people);
    }
}
