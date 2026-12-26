using System;
using System.Linq;
using static GrabbySlappy.LeftWhy;

namespace GrabbySlappy;

// Everything let go of: unloaded, turned off, logged out.
public sealed partial class Plugin {
    public void Dispose() {
        using var noted = CrashNote.Now?.During(CrashNote.Phase.Unload);
        StopAll(Unloaded);
    }

    private void TurnOffEverything() {
        StopAll(TurnedOff);
        Say("[Slappy & Grabby] turned off - everything stopped, sync disconnected.");
    }

    /// <summary>Logged out (to the title, a data centre visit...): everything that remembers a character let go of - none of
    /// them are there any more, and after logging in again an old address could be someone else.</summary>
    private void OnLogout(int type, int code) => StopAll(LoggedOut);

    /// <summary>One thing let go of, stopped or put back, and what for.</summary>
    internal sealed record Stop(string Name, Action Do, params LeftWhy[] For);

    /// <summary>Everything that ends then, in order, each on its own: one that fails doesn't leave a hook or a handler behind in code that's gone.</summary>
    private void StopAll(LeftWhy why) {
        foreach(var stop in Stops(why).Where(s => s.For.Contains(why)))
            try { stop.Do(); } catch(Exception ex) { try { Log.Warning(ex, $"[stop] {why}: '{new OurText(stop.Name)}' failed"); } catch(Exception) { } }
    }

    /// <summary>What there is to stop: a part has one place, and says at which of the three it ends - something new goes in here once.
    /// The order is held by tests/StopAll/order.txt.</summary>
    private Stop[] Stops(LeftWhy why) => new Stop[] {
        // ---- nothing new begun, and what's in the middle of something done with
        new("warm up", () => warmStop = true, Unloaded),
        new("drawing in the picture", () => picture.TurnOff("it's being unloaded."), Unloaded),   // (the windows and the tick still run for a while: no graphics hooks made any more)
        new("hooks made", GameHooks.Close, Unloaded),   // (the same: none anew, none back after it's been taken off)
        new("background work stopped", Background.Close, Unloaded),   // (none begun any more but what has to be done; waited for near the end, all of it at once)
        new("ears given back", ears.GiveBack, Unloaded, TurnedOff, LoggedOut),   // (what's heard fades back to how it is: RpEars.cs)
        new("measuring", () => perfOn = false, Unloaded),
        new("unsaved options", () => { optionsWindow.FlushChanges(); (remoteToyWindow as RemoteToyWindow)?.FlushChanges(); }, Unloaded),
        new("holes seen through", HoleSeeThroughOff, Unloaded),
        new("slaps waiting", SlapsForget, Unloaded),
        new("line up", () => { lineUp = null; if(lineUpFrozen.Count > 0) LineUpRelease(); }, Unloaded),
        new("face record", () => { var record = faceRecord; faceRecord = null; record?.Dispose(); }, Unloaded),
        new("face capture", () => faceCapture?.Dispose(), Unloaded),
        new("objects at once", ownObjects.AllGo, Unloaded),   // (our objects go at once, not queued for a bone update that won't come)
        new("loose models", DisposeLoose, Unloaded),   // (while the game's thread still runs ours. The phone's light too)
        new("bone update", renderOrder.UnhookRender, Unloaded),
        new("picture hooks", overlay.Dispose, Unloaded),
        new("picture's frames", () => Interface.UiBuilder.Draw -= overlay.FrameOver, Unloaded),   // (these two after the hook: the last frame has to end)
        new("picture resized", () => Interface.UiBuilder.ResizeBuffers -= overlay.Resizing, Unloaded),

        // ---- your own look and speed, what's asked and said
        new("permissions window", () => pairPermissions.IsOpen = false, LoggedOut),
        new("pair voices", soundPlayer.ClearSounds, LoggedOut),
        new("first person head", PovHeadBack, Unloaded),   // (your head, shrunk in first person: as it was)
        new("character effects", () => ResetCharacterEffects(true), Unloaded, LoggedOut),   // (turned off: a step of its own, with what's to be kept kept - Frame.cs)
        new("DPS speed", RestoreDpsSpeed, Unloaded, LoggedOut),                               // (turned off: the same)
        new("consent notifications", () => CloseConsentToasts(true), Unloaded, LoggedOut),
        new("note notifications", CloseNoteToasts, Unloaded),
        new("note bars", RemoveNoteBars, Unloaded),

        // ---- everyone and everything let go of (the pairs told)
        new("let go", () => LetGoOfEverything(why == LoggedOut ? "logged out" : "plugin turned off"), TurnedOff, LoggedOut),
        new("consents", ConsentsForget, Unloaded, TurnedOff, LoggedOut),   // (every "once", and what's kept of it: ConsentRules.cs)
        new("toys", StopToys, TurnedOff, LoggedOut),
        new("toys in hand", PutToysAway, TurnedOff),
        new("props", RpClear, Unloaded, TurnedOff),
        new("passed out", PassOutClear, Unloaded, TurnedOff, LoggedOut),   // (nothing's refused for it any more either)
        new("hug", HugRelease, TurnedOff, LoggedOut),
        new("DPS", () => DpsStop(string.Empty), LoggedOut),
        new("toy remote", () => RemoteStop(null), TurnedOff, LoggedOut),
        new("toy remotes felt", () => { toyRuns = Array.Empty<ToyRun>(); remoteToyFelt = 0f; remoteToySides.Clear(); remoteToyOnce.Clear(); remoteHold = null; }, LoggedOut),
        new("fight", () => { fightMe.Down = false; FightEnd(string.Empty); }, TurnedOff),   // (knocked out too: nothing gets you up while it's off)
        new("undressing", () => { partialSelf = null; partialLookups.Clear(); }, TurnedOff),   // (nothing looked up comes off later)

        // ---- the hooks and handlers
        new("ipc", StopIpc, Unloaded),
        new("animation listener", actorAnimations.Off, Unloaded),   // (Penumbra's file loads: not into code that's gone)
        new("penumbra listener", PluginStarts.Unlisten, Unloaded),
        new("undressed parts", () => PutPartsBack(), Unloaded),   // (partial undressing: our temporary mod settings don't outlive us)
        new("walk hook", walkHook.Off, Unloaded),
        new("draw count", RpCountGone, Unloaded),
        new("draw count rested", RpCountStop, TurnedOff),   // (what's drawn isn't looked at while it's off: not noted for nothing)
        new("phone collision", () => PhoneCollision(false), Unloaded),
        new("phone camera hook", StopPhoneCameraHook, Unloaded),
        new("flip camera hook", updateRenderHook.Off, Unloaded),
        new("phone snap", StopPhoneSnap, Unloaded),
        new("phone mouse", StopPhoneMouse, Unloaded),
        new("drawing", () => Interface.UiBuilder.Draw -= OnDraw, Unloaded),
        new("fonts", SharpFonts.Stop, Unloaded),
        new("tick", () => Framework.Update -= OnFrameworkUpdate, Unloaded),
        new("measured bodies", MeasuredDrop, Unloaded),   // (APE measures them on a thread of its own, that waits 2 s for the next one: told to end. After the windows, which would begin another)
        new("pair menu", () => ContextMenu.OnMenuOpened -= OnPairMenuOpened, Unloaded),
        new("logout listener", () => Client.Logout -= OnLogout, Unloaded),
        new("server info bar", RemoveServerInfoBar, Unloaded),

        // ---- what's given back bit by bit, every frame, while it's on: all of it now
        new("phone", PutPhoneAway, Unloaded, TurnedOff, LoggedOut),
        new("camera zoom", () => LockCameraZoom(false), Unloaded, TurnedOff),   // (as it was. The phone never has the camera with this held: it lets it go first - Phone.cs)
        new("faces", ReleaseFaces, Unloaded, TurnedOff),
        new("commands", () => { foreach(var name in CommandNames) Commands.RemoveHandler(name); }, Unloaded),
        new("main button", () => Interface.UiBuilder.OpenMainUi -= OpenSettings, Unloaded),
        new("settings button", () => Interface.UiBuilder.OpenConfigUi -= OpenSettings, Unloaded),
        new("counts", () => SaveStats(true), Unloaded),
        new("legacy movement", LegacyMovementBack, Unloaded, TurnedOff),
        new("walking", RestoreWalkToggle, Unloaded, TurnedOff),   // (your walk / run as it was)
        new("settings store", () => store.Stop(), Unloaded),   // (what these changed too: written. Whatever's saved after it: at once)
        new("held people", heldPlayers.LetGoAllHeld, TurnedOff, LoggedOut),   // (before the led: while someone's held, where they're put isn't taken)
        new("hold hooks", heldPlayers.DisposeHoldHooks, Unloaded),            // (the held people first)
        new("statuses", characterStatus.Stop, Unloaded),   // (off the name plates)
        new("honorific title", TakeTitleOff, TurnedOff, LoggedOut),   // (your own back)
        new("honorific listener", HonorificStop, Unloaded),           // (the same, and Honorific not listened to any more)
        new("name plates hidden", () => NamePlates.OnNamePlateUpdate -= HideHiddenNamePlates, Unloaded),
        new("name plate parts hidden", () => NamePlates.OnPostDataUpdate -= HideHiddenPlateNodes, Unloaded),
        new("target arrow listener", () => AddonLifecycle.UnregisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, new[] { "_TargetCursor", "_TargetCursorGround" }, TargetArrowPreDraw), Unloaded),
        new("target circle", () => { if(targetCircleWas == true) GameConfig.UiControl.Set("TargetCircleType", 1u); targetCircleWas = null; }, Unloaded, TurnedOff),
        new("target arrow", () => HideTargetArrow(false), Unloaded, TurnedOff),
        new("sync", StopSync, Unloaded),   // (turned off: 1.5 s later, the let go sent first - Frame.cs)
        new("toy links", ShutdownToys, Unloaded),
        new("leader", () => ShowLeader(0, null, default), Unloaded, TurnedOff),   // (the one leading you: drawn where they are again)
        new("led", EndLed, TurnedOff),
        new("led and copies", StopLead, Unloaded),   // (every character we made with them)
        new("floated off", BringBackFloatedOff, Unloaded, TurnedOff),
        new("leader's copy", EndLeaderCopy, TurnedOff),
        new("being led", () => {
            carriedByOwner = 0;
            carriedLocked = leashedByPair = onPairLeash = false;
            walkTarget = null;
            walkFacing = float.NaN;
            followingPair = softJump = false;
            followedOwner = 0;
            gameFollowStopFrames = 0;
        }, TurnedOff),
        new("crouch wheel", () => { crouchWheelWanted = false; crouchLevel = 0; gposeCrouchLevels.Clear(); }, TurnedOff),   // (standing, in GPose too: UpdateCrouch doesn't run while it's off)
        new("carried weapons", () => { scene.Publish(Carries.None); carryEase.Clear(); HideCarriedWeapons(); }, Unloaded, TurnedOff),   // (nobody carried now: their weapons shown again)
        new("sounds", sounds.Stop, Unloaded),   // (waited for with the rest, below)
        new("sequence", SequenceStop, Unloaded, TurnedOff),   // (while it's still known who's in a DPS, and the actors are there: played on at their own speed)
        new("heart", () => heartCan = heartPressed = 0, TurnedOff),   // (pressed over IPC and not done yet: not done once it's on again)

        // ---- what's remembered of who was there, and what's ours in the world
        new("hands", () => { for(var s = 0; s < 2; s++) { hands[s] = null; parkedHands[s] = null; preGposeHands[s] = null; } }, LoggedOut),
        new("tipsy", () => { tipsy.Sober(); caffeine.Clear(); tipsies.Clear(); }, LoggedOut),
        new("partners", () => partners.Clear(), LoggedOut),
        new("gpose hands", () => gposeHands.Clear(), LoggedOut),
        // (the listener stays on - it's never started again on login; what it learned about this character goes)
        new("animation files", actorAnimations.Forget, LoggedOut),
        new("scene", () => { scene.Over(); dpsBeforeGpose = DpsLinks.None; }, TurnedOff, LoggedOut),   // (nor taken into GPose, if it's only turned on again in there)
        new("kneels", () => KissStancesLetGo(why), TurnedOff, LoggedOut),
        new("DPS watch", ClearDpsWatch, TurnedOff, LoggedOut),
        // (nothing looks after them while it's off: the game may take them, and what's then in their slots isn't ours)
        new("actors", ActorsRemoveAll, Unloaded, TurnedOff, LoggedOut),   // (their collections, Customize+ profiles and Glamourer state with them)
        new("leash objects", RemoveAllLeashActors, Unloaded, TurnedOff, LoggedOut),
        new("test copy", RemoveTestClone, TurnedOff, LoggedOut),   // (unloading: gone with the other copies)
        new("loose bodies", LooseModels.LooseBodiesGone, Unloaded),
        new("objects still waiting", ownObjects.DeleteQueuedObjects, Unloaded),   // (the bone update's off: they go at once)
        new("capture", CaptureStop, Unloaded),
        new("timeline", () => { if(TimelinePausedNow) TimelinePause(false); }, Unloaded),   // (an animation held on it: played on)
        new("posed DPS", () => dpsPose.Clear(), LoggedOut),
        new("posed DPS over ipc", () => dpsPoseByIpc.Clear(), LoggedOut),
        new("timing over ipc", () => externalTiming = false, LoggedOut),
        new("pairs' hands", DropAllRemotes, LoggedOut),
        // (by address: after logging in again that could be somebody else. What's made with ByAddress goes with "who was there")
        new("others' climaxes", OtherClimaxesForget, LoggedOut),
        new("gpose settings", () => gposeEditing = 0, LoggedOut),   // (nobody's there with settings of their own. Yours from before GPose are kept: put back as it ends)
        new("gpose legs", GposeStanceForget, LoggedOut),
        new("windows", () => windows.RemoveAllWindows(), Unloaded),
        new("dev windows", () => devWindows.RemoveAllWindows(), Unloaded),

        new("action watch", () => ActionWatch.Now?.Forget(), TurnedOff, LoggedOut),

        // ---- last
        new("who was there", () => Presence.Leave(why), Unloaded, TurnedOff, LoggedOut),   // (logged out: what's kept of them, ByAddress.cs - after the hands on them)
        new("support log's session", () => { if(SupportLog.Now is { } log) log.LoggedOut = true; }, LoggedOut),   // (the next character: another - Doings.cs)
        new("settings written", () => store.Flush(), LoggedOut),
        new("background work", BackgroundEnds, Unloaded),   // (after the last that begins any: files deleted, counts written)
        new("ears", ears.Dispose, Unloaded),   // (after it: the sounds end in the background, and go through them till then)
        new("hooks left", GameHooks.GiveBackLeft, Unloaded),   // (none should be: said if there is one)
        new("support log", StopSupportLog, Unloaded),   // (what failed above is in it)
        new("crash note", CrashNote.Stop, Unloaded),   // (it tells how far unloading got)
    };

    /// <summary>None of ours left running in code that's gone.</summary>
    private static void BackgroundEnds() {
        if(Background.Left(TimeSpan.FromSeconds(5)) is { Length: > 0 } left) Log.Warning($"[background] unloading, and still at work: {new OurText(string.Join(", ", left))}");
    }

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
}
