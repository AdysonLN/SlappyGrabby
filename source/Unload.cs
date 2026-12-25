using System;

namespace GrabbySlappy;

// Everything let go of: unloaded, turned off, logged out.
public sealed partial class Plugin {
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
        Step(store.Stop);   // (what these changed too: written. Whatever's saved after it: at once)
        Step(DisposeHoldHooks);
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
        Step(() => Presence.Leave(LeftWhy.Unloaded));   // (only counted and told for now, as the two below)
        Step(CrashNote.Stop);   // (last: it tells how far unloading got)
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
        Try(() => Presence.Leave(LeftWhy.TurnedOff));
        Say("[Slappy & Grabby] turned off - everything stopped, sync disconnected.");
    }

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
        Try(() => Presence.Leave(LeftWhy.LoggedOut));
        Try(store.Flush);
    }
}
