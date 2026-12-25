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
        foreach(var stop in Stops().Where(s => s.For.Contains(why)))
            try { stop.Do(); } catch(Exception ex) { try { Log.Warning(ex, $"[stop] {why}: '{stop.Name}' failed"); } catch(Exception) { } }
    }

    /// <summary>What there is to stop. The order is held by tests/StopAll/order.txt.</summary>
    private Stop[] Stops() => new Stop[] {
        new("warm up", () => warmStop = true, Unloaded),
        new("drawing in the picture", () => picture.TurnOff("it's being unloaded."), Unloaded),   // (the windows and the tick still run for a while: no graphics hooks made any more)
        new("measuring", () => perfOn = false, Unloaded),
        new("unsaved options", () => { optionsWindow.FlushChanges(); (remoteToyWindow as RemoteToyWindow)?.FlushChanges(); }, Unloaded),
        new("holes seen through", HoleSeeThroughOff, Unloaded),
        new("line up", () => { lineUp = null; if(lineUpFrozen.Count > 0) LineUpRelease(); }, Unloaded),
        new("carried weapons", () => { foreach(var who in weaponsHidden) if(ObjectAlive(who)) SetWeaponsShown(who, true); weaponsHidden.Clear(); }, Unloaded),
        new("face record", () => { var record = faceRecord; faceRecord = null; record?.Dispose(); }, Unloaded),
        new("face capture", () => faceCapture?.Dispose(), Unloaded),
        new("objects at once", () => objectsGoing = true, Unloaded),   // (our objects go at once, not queued for a bone update that won't come)
        new("loose models", DisposeLoose, Unloaded),   // (while the game's thread still runs ours)
        new("files being written", () => { if(!filesAhead.Stop(TimeSpan.FromSeconds(5))) Log.Warning("[props] still writing files"); }, Unloaded),
        new("bone update", UnhookRender, Unloaded),
        new("ghost at work", () => nativeGhostWork?.Wait(TimeSpan.FromSeconds(5)), Unloaded),   // (none of ours left running in code that's gone)
        new("picture hooks", () => nativeGhostHost?.Dispose(), Unloaded),
        new("props", RpDispose, Unloaded),
        new("first person head", PovHeadBack, Unloaded),   // (your head, shrunk in first person: as it was)
        new("character effects", () => ResetCharacterEffects(true), Unloaded),
        new("DPS speed", RestoreDpsSpeed, Unloaded),
        new("consent notifications", () => CloseConsentToasts(true), Unloaded),
        new("note notifications", CloseNoteToasts, Unloaded),
        new("note bars", RemoveNoteBars, Unloaded),
        new("ipc", StopIpc, Unloaded),
        new("animation listener", ActorAnimsUnlisten, Unloaded),   // (Penumbra's file loads: not into code that's gone)
        new("penumbra listener", PenumbraStartUnlisten, Unloaded),
        new("undressed parts", () => PutPartsBack(), Unloaded),   // (partial undressing: our temporary mod settings don't outlive us)
        new("walk hook", StopWalkHook, Unloaded),
        new("look-at hook", StopLookAtHook, Unloaded),
        new("phone collision", () => PhoneCollision(false), Unloaded),
        new("phone camera hook", StopPhoneCameraHook, Unloaded),
        new("flip camera hook", StopFlipCameraHook, Unloaded),
        new("phone snap", StopPhoneSnap, Unloaded),
        new("phone mouse", StopPhoneMouse, Unloaded),
        new("drawing", () => Interface.UiBuilder.Draw -= OnDraw, Unloaded),
        new("fonts", SharpFonts.Stop, Unloaded),
        new("tick", () => Framework.Update -= OnFrameworkUpdate, Unloaded),
        new("pair menu", () => ContextMenu.OnMenuOpened -= OnPairMenuOpened, Unloaded),
        new("logout listener", () => Client.Logout -= OnLogout, Unloaded),
        new("server info bar", RemoveServerInfoBar, Unloaded),
        new("camera zoom", () => LockCameraZoom(false), Unloaded),   // (as it was)
        new("phone", PutPhoneAway, Unloaded),
        new("faces", ReleaseFaces, Unloaded),
        new("phone light", RemovePhoneLight, Unloaded),
        new("commands", () => { foreach(var name in CommandNames) Commands.RemoveHandler(name); }, Unloaded),
        new("main button", () => Interface.UiBuilder.OpenMainUi -= OpenSettings, Unloaded),
        new("settings button", () => Interface.UiBuilder.OpenConfigUi -= OpenSettings, Unloaded),
        new("counts", () => SaveStats(true), Unloaded),
        new("legacy movement", RestoreLegacyMovement, Unloaded),
        new("walking", RestoreWalkToggle, Unloaded),   // (your walk / run as it was)
        new("settings store", () => store.Stop(), Unloaded),   // (what these changed too: written. Whatever's saved after it: at once)
        new("hold hooks", DisposeHoldHooks, Unloaded),
        new("name plates hidden", () => NamePlates.OnNamePlateUpdate -= HideHiddenNamePlates, Unloaded),
        new("name plate parts hidden", () => NamePlates.OnPostDataUpdate -= HideHiddenPlateNodes, Unloaded),
        new("target arrow listener", () => AddonLifecycle.UnregisterListener(Dalamud.Game.Addon.Lifecycle.AddonEvent.PreDraw, new[] { "_TargetCursor", "_TargetCursorGround" }, TargetArrowPreDraw), Unloaded),
        new("target circle", () => { if(targetCircleWas == true) GameConfig.UiControl.Set("TargetCircleType", 1u); }, Unloaded),
        new("target arrow", () => HideTargetArrow(false), Unloaded),
        new("sync", StopSync, Unloaded),
        new("toy links", ShutdownToys, Unloaded),
        new("leader", () => ShowLeader(0, null, default), Unloaded),   // (the one leading you: drawn where they are again)
        new("led and copies", StopLead, Unloaded),
        new("floated off", BringBackFloatedOff, Unloaded),
        new("sounds", StopSounds, Unloaded),
        new("actors", ActorsRemoveAll, Unloaded),   // (their collections, Customize+ profiles and Glamourer state with them)
        new("leash objects", RemoveAllLeashActors, Unloaded),
        new("loose bodies", LooseBodiesGone, Unloaded),
        new("objects still waiting", () => { objectsGoing = true; DeleteQueuedObjects(); }, Unloaded),   // (the bone update's off now: they go at once)
        new("timeline", () => { SequenceStop(); CaptureStop(); if(TimelinePausedNow) TimelinePause(false); }, Unloaded),   // (an animation held on the timeline: played on)
        new("windows", () => windows.RemoveAllWindows(), Unloaded),
        new("dev windows", () => devWindows.RemoveAllWindows(), Unloaded),
        new("who was there", () => Presence.Leave(Unloaded), Unloaded),   // (only counted and told for now, as the two below)
        new("crash note", CrashNote.Stop, Unloaded),   // (last: it tells how far unloading got)

        new("let go", () => LetGoOfEverything("plugin turned off"), TurnedOff),
        new("toys", StopToys, TurnedOff),
        new("toys in hand", PutToysAway, TurnedOff),
        new("props", RpClear, TurnedOff),
        new("hug", HugRelease, TurnedOff),
        new("toy remote", () => RemoteStop(null), TurnedOff),
        new("phone", PutPhoneAway, TurnedOff),
        new("faces", ReleaseFaces, TurnedOff),
        new("fight", () => { fightMe.Down = false; FightEnd(string.Empty); }, TurnedOff),   // (knocked out too: nothing gets you up while it's off)
        new("undressing", () => { partialSelf = null; partialLookups.Clear(); }, TurnedOff),   // (nothing looked up comes off later)
        // (what's otherwise given back bit by bit, every frame - with the plugin off none of those steps run: all of it now)
        new("held people", LetGoAllHeld, TurnedOff),   // (first: while someone's held, where they're put isn't taken)
        new("led", EndLed, TurnedOff),
        new("floated off", BringBackFloatedOff, TurnedOff),
        new("leader", () => ShowLeader(0, null, default), TurnedOff),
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
        new("walking", RestoreWalkToggle, TurnedOff),
        new("legacy movement", RestoreLegacyMovement, TurnedOff),
        new("camera zoom", () => LockCameraZoom(false), TurnedOff),
        new("target circle", () => { if(targetCircleWas == true) GameConfig.UiControl.Set("TargetCircleType", 1u); targetCircleWas = null; }, TurnedOff),
        new("target arrow", () => HideTargetArrow(false), TurnedOff),
        new("crouch wheel", () => crouchWheelWanted = false, TurnedOff),
        new("carried weapons", () => { carryNow = Array.Empty<CarryPair>(); carryEase.Clear(); HideCarriedWeapons(); }, TurnedOff),   // (nobody carried now: their weapons shown again)
        new("sequence", SequenceStop, TurnedOff),
        new("heart", () => heartCan = heartPressed = 0, TurnedOff),   // (pressed over IPC and not done yet: not done once it's on again)
        new("DPS watch", ClearDpsWatch, TurnedOff),
        new("leash objects", RemoveAllLeashActors, TurnedOff),
        new("actors", ActorsRemoveAll, TurnedOff),   // (nothing looks after them while it's off: the game may take them, and what's then in their slots isn't ours)
        new("test copy", RemoveTestClone, TurnedOff),
        new("who was there", () => Presence.Leave(TurnedOff), TurnedOff),

        new("permissions window", () => pairPermissions.IsOpen = false, LoggedOut),
        new("pair voices", ClearPairAudio, LoggedOut),
        new("consent notifications", () => CloseConsentToasts(true), LoggedOut),
        new("character effects", () => ResetCharacterEffects(true), LoggedOut),
        new("DPS speed", RestoreDpsSpeed, LoggedOut),
        new("let go", () => LetGoOfEverything("logged out"), LoggedOut),
        new("toys", StopToys, LoggedOut),
        new("hug", HugRelease, LoggedOut),
        new("DPS", () => DpsStop(string.Empty), LoggedOut),
        new("toy remote", () => RemoteStop(null), LoggedOut),
        new("toy remotes felt", () => { toyRuns = Array.Empty<ToyRun>(); remoteToyFelt = 0f; remoteToySides.Clear(); remoteToyOnce.Clear(); remoteHold = null; }, LoggedOut),
        new("held people", LetGoAllHeld, LoggedOut),
        new("hands", () => { for(var s = 0; s < 2; s++) { hands[s] = null; parkedHands[s] = null; preGposeHands[s] = null; } }, LoggedOut),
        new("tipsy", () => { tipsy.Sober(); tipsies.Clear(); }, LoggedOut),
        new("partners", () => partners.Clear(), LoggedOut),
        new("gpose hands", () => gposeHands.Clear(), LoggedOut),
        // (the listener stays on - it's never started again on login; what it learned about this character goes)
        new("animation files", () => { animsMine.Clear(); animsAsked.Clear(); }, LoggedOut),
        new("actors", ActorsRemoveAll, LoggedOut),
        new("DPS watch", ClearDpsWatch, LoggedOut),
        new("posed DPS", () => dpsPose.Clear(), LoggedOut),
        new("posed DPS over ipc", () => dpsPoseByIpc.Clear(), LoggedOut),
        new("timing over ipc", () => externalTiming = false, LoggedOut),
        new("pairs' hands", DropAllRemotes, LoggedOut),
        new("phone", PutPhoneAway, LoggedOut),
        new("who was there", () => Presence.Leave(LoggedOut), LoggedOut),
        new("settings written", () => store.Flush(), LoggedOut),
    };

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
