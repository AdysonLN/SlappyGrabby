using System;
using System.Linq;
using Dalamud.Game.Command;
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
    internal const string RenderSignature = "E8 ?? ?? ?? ?? 48 81 C3 ?? ?? ?? ?? BF ?? ?? ?? ?? 33 ED";
    internal delegate nint RenderDelegate(nint a1, nint a2, nint a3, int a4);

    // (yours - or, on the thread drawing the DPS window for a GPose actor, for just that while, theirs: GposeProfiles.cs.
    // Only that thread sees theirs - the bone update and everything else go on with yours)
    [ThreadStatic] private static Settings? configOverride;
    private Settings config { get => configOverride ?? mainConfig; set => configOverride = ReferenceEquals(value, mainConfig) ? null : value; }
    private readonly SettingsStore store;
    private Settings mainConfig => store.Mine;   // (yours, always)
    /// <summary>The DPS speed - yours always (the heart's wheel, the slider), even while an actor's settings are being drawn.</summary>
    internal float DpsSpeedSet { get => mainConfig.DpsSpeed; set { mainConfig.DpsSpeed = Math.Clamp(value, 0f, 4f); Save(); } }
    private readonly WindowSystem windows = new("GrabbySlappy");
    private readonly WindowSystem devWindows = new("GrabbySlappyDev");   // (the dev window: stays with the game's UI hidden)
    internal readonly SettingsWindow settingsWindow;
    private readonly OptionsWindow optionsWindow;
    internal readonly Window tuningWindow;
    internal readonly CharacterStatus characterStatus;
    internal readonly Scene scene;
    private readonly SkinNow skinNow;
    private readonly Arms arms;
    private readonly RenderOrder renderOrder;
    private readonly SoundEngine sounds;
    private readonly PairSounds pairSounds;
    private readonly Sounds soundPlayer;
    private readonly OwnObjects ownObjects;
    private readonly HeldPlayers heldPlayers;
    private readonly PropFaces propFaces;
    private readonly ToysOnBodies toysOnBodies;
    private readonly Grips grips = new();
    private readonly Crouching crouching;
    private readonly Leaning leaning;
    private readonly OpenMouths openMouths;
    private readonly MouthSounds mouthSounds;
    private readonly OpenHoles openHoles;
    private readonly HoleFits holeFits;
    internal readonly MeasuredSpots measuredSpots;
    internal readonly MeasuredTips measuredTips;
    private readonly SurfaceLook surfaceLook;
    private readonly DpsSpeeds dpsSpeeds;
    private readonly SpotShifts spotShifts;
    internal readonly LineUps lineUps;
    private readonly SceneAligns sceneAligns;
    private string hookProblem => renderOrder.Hooked ? string.Empty : "Couldn't hook into the game's rendering.\nRestart the game to fix it. If this is still here after that, a game update may have moved it.";

    public Plugin() {
        Background.Failed = (name, ex) => Log.Error(ex, $"[background] '{new OurText(name)}' failed");
        store = new SettingsStore(Interface.ConfigFile.FullName, SettingsToSave, SyncFileNow, line => Log.Error($"{new Instead(line, "[settings] couldn't be saved")}"));
        scene = new Scene(kissStances, handsPosedNow);
        crouching = new Crouching(new(() => SelfActor()?.Address ?? 0, () => actorsShown, who => RemoteFor(who)?.Crouch ?? 0f), LegsByHand, () => clock.Elapsed.TotalSeconds);
        unsafe {
            leaning = new Leaning(crouching, scene, new(LipsClicked, who => SelfActor() is { } me && me.Address == who ? hands : RemoteFor(who)?.Hands, who => carryPosed.Contains(who) || carryCarriers.Contains(who)),
                new(LeanLegs, CarryReachOnce, KissDone), Time);
        }
        unsafe { skinNow = new SkinNow(new() { Crouched = crouching.Shifts, CrouchedHung = crouching.Hung, PhoneDrawn = PhoneDrawn, PhoneHung = PhoneHungShift }); }
        dpsSpeeds = new DpsSpeeds(scene, remotes, RemoteFor, StyleFor, AnimByOther);
        arms = new Arms(new() { Free = ArmFree, MayLean = ArmMayLean, Kissing = kissWeight.ContainsKey, Holding = ArmsHolding, Riding = SelfRiding }, skinNow);
        renderOrder = new RenderOrder(OnRender);
        sounds = new SoundEngine(() => clock.Elapsed.TotalSeconds, new SoundClips(() => clock.Elapsed.TotalSeconds, SoundClips.ReadClip, Sounds.ClipBad), AudioSessions.WhereTo,
            (what, ex) => Log.Warning($"[sound] {new OurText(what)}: {ex}"), SoundOutput.LowDelay, SoundOutput.Plain) { Last = ears.Behind };
        pairSounds = new PairSounds(() => PairAudioSettings.Of(mainConfig), SenderOf, AutoConfigured);
        soundPlayer = new Sounds(mainConfig, sounds, scene, pairSounds, VoiceTake, () => propEffects!.Loops());
        overlay = new Overlay(picture, () => PictureOn, () => PreviewsOn, () => perfOn);
        ownObjects = new OwnObjects(() => renderOrder.Hooked, () => clock.Elapsed.TotalSeconds);
        var penumbra = new ActorPenumbra();
        actorAnimations = new ActorAnimations(actors, penumbra);
        actorLooks = new ActorLooks(actors, actorAnimations, penumbra, ownObjects, () => clock.Elapsed.TotalSeconds, ActorsChanged);
        heldPlayers = new HeldPlayers(() => clock.Elapsed.TotalSeconds, SaysWhere, led.ContainsKey, CloneSay);
        measuredSpots = new MeasuredSpots(() => config.MeasuredSpots, DpsHoleFor, DpsHoleWorld);
        measuredTips = new MeasuredTips(() => config.MeasuredSpots, new(PenisModeOf, who => CageOf(who) != null, who => tipFixes.TryGetValue(who, out var fix) ? fix.Delta : null,
            who => PenisTipWorld(who, false, out var end, out var way, bare: true) && ShaftEndDrawn(who, out _, out var length) ? (end, way, length) : null));
        var whose = new WhoseSettings(MineFor, StyleFor, PairSentNone, () => config);
        openMouths = new OpenMouths(whose);
        holeFits = new HoleFits(() => config.HolesFit, measuredSpots, (actor, cloud, points, which, keep) => SkinPointsNow(actor, cloud, points, which: which, keep: keep));
        openHoles = new OpenHoles(whose, scene, holeFits);
        mouthSounds = new MouthSounds(whose, openMouths, new(MouthFelt, who => new(soundPlayer.DpsHeard(who), OralSetOf(who).LickVolume, VoiceMaleOf(who), PlapSettingsOf(who).Echo, HeadWorld(who)), name => soundPlayer.Clip(name) is { Length: > 0 } clip ? clip.Length / (double)SoundRate : null,
            (name, at, volume, fx, far, source, dps) => soundPlayer.Play(name, at, volume, fx: fx, source: source, dps: dps, far: far)));
        propFaces = new PropFaces(() => rpScene, () => rpItems.Count > 0, RpFaceElsewhere, new(StartAfterPhone, RememberAfterPhone, PosedByOthers, TurnEyesTo, EyesOnLensAgain), RpThroatOthers);
        propEffects = MakePropEffects();
        holeSpots = MakeHoleSpots();
        shaftNotes = new ShaftNotes(JiggleNote, openHoles, openMouths);
        dpsRecording = new DpsRecording(scene);
        dpsBender = MakeDpsBender();
        testToy = MakeTestToy();
        spotShifts = new SpotShifts(() => config.MeasuredSpots, holeSpots, measuredSpots);
        lineUps = new LineUps(scene, dpsSpeeds, spotShifts, myDps, new((who, ident, which, bottom) => DpsBegin(who, ident, which, bottom), DpsMakeWay, HardAtOnce), AnimByOther, Who);
        sceneAligns = new SceneAligns(spotShifts, IsActor, ActorOfMine);
        toysOnBodies = MakeToysOnBodies();
        surfaceLook = new SurfaceLook(overlay, picture, GhostHostReady, RpSpotUnder, IsStandIn);
        drinkColour = new DrinkColour(rpItems, () => clock.Elapsed.TotalSeconds, RpModelOf, () => rpFolder);
        looseModels = new LooseModels(ownObjects, () => clock.Elapsed.TotalSeconds, () => renderFrame,
            new(LooseZone, LooseMay, LooseReady, LooseDoubt, LooseFilesGone, LooseGiven, RpType, (owner, slot) => StandInOf(owner, slot) != 0, drinkColour.Arrived, LooseBack, () => rpTestN > 0));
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
        AutoPrefsFollow();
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
        characterStatus = new CharacterStatus(mainConfig, remotes, RemoteFor, HiddenForClone);
        windows.AddWindow(characterStatus.Window = new StatusWindow(this, mainConfig, characterStatus));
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
        HonorificListen();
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
        Presence.Gone += who => { if(gposeEditing == who) gposeEditing = 0; };
        UseSkins(() => config.SurfaceSkin, HeldBy, () => SelfActor()?.Address ?? 0);
        Presence.Gone += SkinGone;
        Presence.Left += SkinsLeft;
        UseMeasured(new() {
            Wanted = () => config.MeasuredSpots, On = () => config.Enabled, Ready = () => LibrariesReady, Tied = MeasuredTied,
            MayGrab = who => IsPair(who) || LocalOne(who) || StrangersTest, ShotAt = MeasuredShotAt, Who = Who,
        });
        SkinDropped += skinNow.Drop;
        SkinDropped += toysOnBodies.ForgetSkin;
        SkinDropped += who => {
            dpsBender.ForgetTip(who);
            hairSets.TryRemove(who, out _);
        };
        CrashNote.Start(Interface.GetPluginConfigDirectory(), typeof(Plugin).Assembly.GetName().Version?.ToString() ?? string.Empty, line => Log.Warning($"{new OurText(line)}"), SupportLog.Now?.File ?? string.Empty);   // (before the first hook)
        if(CrashNote.Now?.ClosedDrawing == true) picture.TurnOff("the game closed while Slappy was drawing in it, or had just begun to.");
        renderOrder.HookRender(clock.Elapsed.TotalSeconds);
        StartWalkHook();
        StartIpc();
        NamePlates.OnNamePlateUpdate += characterStatus.Write;   // (first: a hidden one shows none)
        NamePlates.OnNamePlateUpdate += HideHiddenNamePlates;
        NamePlates.OnPostDataUpdate += HideHiddenPlateNodes;
        AddonLifecycle.RegisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, new[] { "_TargetCursor", "_TargetCursorGround" }, TargetArrowPreDraw);
        frameLists = MakeFrameLists();   // (last: from here on the frame runs - CodeReady)
    }

    private void OpenSettings() => settingsWindow.IsOpen = true;
    /// <summary>Your settings have changed: written in a moment (SettingsStore.cs).</summary>
    internal void Save() {
        AutoPrefsFollow();   // (a default changed: the auto pairs it wasn't changed for go along - ConsentRules.cs)
        ipcSettingsTouched = true;   // (IPC: whether they're other than they were, told - IpcGpose.cs)
        store.Changed();
    }

    /// <summary>What's written of them. In GPose: your DPS settings as they were before it - what's changed there is GPose's only.</summary>
    private Settings SettingsToSave() {
        if(gposeMineBefore == null) return mainConfig;
        var copy = CopyOf(mainConfig);
        GposeMineRestore(copy);
        return copy;
    }

    /// <summary>Held or carried by you, or on a leash of yours (GPose: on any there).</summary>
    private MeasuredTie MeasuredTied(nint actor) {
        if(press?.Target.Actor == actor || hands[0]?.Actor == actor || hands[1]?.Actor == actor || CarryOf(actor) != null) return MeasuredTie.Held;
        foreach(var (_, line) in poseLeashesNow) if(line.Actor == actor) return MeasuredTie.Leashed;
        return LeashLineOf(actor) != null ? MeasuredTie.Leashed : MeasuredTie.None;
    }

    /// <summary>(UI) whoever a shot in the air could land on, and everyone in a DPS with you (before the first one).</summary>
    private nint[] MeasuredShotAt() {
        var shot = shotPeople;
        if(shot.Length == 0 && scene.Dps.Count == 0) return [];
        var group = dpsSpeeds.Group();
        if(group.Count > 0) group.Add(SelfActor()?.Address ?? 0);
        return shot.Concat(group).Distinct().Where(a => a != 0 && ObjectAlive(a)).ToArray();
    }
}
