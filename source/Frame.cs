using System.Collections.Generic;
using System.Linq;
using System;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

public sealed partial class Plugin {
    // (debug) the bone update should run once a game frame: twice (or none) and the hands, eased per run, could shake
    private int renderFrameAtTick, oddTicks, oddTwice, oddNone;
    private DateTime oddSaidAt;
    private void CheckBoneUpdatesPerFrame() {
        var runs = renderFrame - renderFrameAtTick;
        renderFrameAtTick = renderFrame;
        if(!LoggingOn) return;
        if(runs > 1) { oddTicks++; oddTwice++; } else if(runs == 0) { oddTicks++; oddNone++; }
        if(oddTicks > 0 && (DateTime.UtcNow - oddSaidAt).TotalSeconds > 10) {
            oddSaidAt = DateTime.UtcNow;
            Log.Warning($"[frames] bone update not once a frame in the last 10 s: {oddTwice} frames twice or more, {oddNone} frames none");
            oddTicks = oddTwice = oddNone = 0;
        }
    }

    private void OnFrameworkUpdate(Dalamud.Plugin.Services.IFramework framework) {
        overlay.Ticked();
        if(!CodeReady) return;   // (loading - Warm.cs)
        using var noted = CrashNote.Now?.During(CrashNote.Phase.Tick);
        Presence.Begin("the tick");
        using var allUpdate = Time("all: update");
        frameLists!.Tick.Run();   // (there: CodeReady)
    }

    private DateTime identsAt;

    /// <summary>Every frame (UI thread): connect / disconnect as the setting says, handle what the server sent.</summary>
    private void UpdateSync() {
        if(serverLink.ConnectSync() is not { } client) return;
        var pending = Math.Min(200, client.Pending);
        if(pending > 0 || remotes.Count > 0 || (DateTime.UtcNow - identsAt).TotalSeconds > 0.25) {
            identsAt = DateTime.UtcNow;
            RefreshIdents();
        }
        serverLink.ReadInbox(client, pending);
        serverLink.UpdateAutoPairs();
        serverLink.RetryAutoHeld();
        serverLink.RetryDirectHeld();
        UpdateRemotes();
        SendHands();
        serverLink.SendHere(client);
    }

    private void UpdateGposeProfiles() {
        var posing = Client.IsGPosing;
        if(posing != actorSettings.WasPosing) {
            if(posing) actorSettings.Enter();
            // (going in: the stand-ins showed up as nameless actors. Coming out: the fluid isn't where it was)
            keptFluid.AskCleanAll();
            drips.ForgetFills();
        }
        actorSettings.Update(posing);
        if(posing) gposeSession.GposePairsFind();
        else if(actorSettings.WasPosing || actorSettings.HasSnapshot) actorSettings.Leave(Save);
    }

    // ---------------------------------------------------------------- the frame, part by part

    /// <summary>What we do in a frame, in order (FrameSteps.cs: each on its own). Its order is held by tests/FrameSteps/order.txt.</summary>
    internal sealed record FrameLists(FrameSteps Tick, FrameSteps Bones, FrameSteps Drawn, FrameSteps UiFirst, FrameSteps UiTurnOff, FrameSteps UiOff, FrameSteps UiOn, FrameSteps UiLast) {
        internal readonly FrameSteps[] All = { Tick, Bones, Drawn, UiFirst, UiTurnOff, UiOff, UiOn, UiLast };

        /// <summary>The first runs on the windows' side, spread over frames. (Not turning off: that's done all at once.)</summary>
        internal readonly FirstRuns Firsts = UiFirst.Firsts = UiOn.Firsts = UiLast.Firsts = new FirstRuns();

        /// <summary>The parts of the bone update left out for now after failing again and again. Empty: none.</summary>
        internal string Resting => Bones.Resting.Length == 0 ? string.Empty : string.Join(", ", Bones.Resting);
    }
    // (made last of all by the constructor: there, the plugin's whole - CodeReady, Warm.cs)
    private volatile FrameLists? frameLists;
    private const string HandsStep = "hands";

    /// <summary>Hands can be posed: we're on the bone update, and their part of it isn't left out for now.</summary>
    private bool HandsRunning => renderOrder.Hooked && frameLists?.Bones.Rests(HandsStep) == false;

    private void UpdateCarry() {
        var dt = Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0.001f, 0.1f);
        var now = clock.Elapsed.TotalSeconds;
        if(Objects.LocalPlayer is not { } self) { carrying.CarryWithoutPlayer(); return; }
        var mine = MyIdent();
        var off = !config.Enabled || NoFollowHere;   // (GPose: carried on, on the GPose actors - CarryShown)
        using var lent = Spare.List(out List<ActiveCarry> active);
        carrying.FindMyCarries(self.Address, mine, off, now, active);
        var pairs = carrying.FindPairCarries(self.Address, mine, off, active);
        carrying.FindSceneCarries(active);
        var tail = !off && pairs.Asking.Length == 0 ? carrying.TailDragAsking(self.Address) : string.Empty;
        carrying.CarryAnswers(self.Address, mine, pairs, tail);
        consents.DrawKissPrompt();
        carrying.UpdateCarryPoses(self.Address, now, dt, active);
    }

    /// <summary>(The bone update) the one clean-up there is: each of the liquids lets go of its own.</summary>
    /// <param name="who">Whose. 0: everybody's.</param>
    private void CleanFluids(nint who, CleanOf of) {
        keptFluid.CleanKept(who);
        cumEyes.ClearCumEyes(who);
        if(of is CleanOf.All or CleanOf.Self) pullOutRope.ClearHoleUse();
        shots.CleanShots(who);
        if(of != CleanOf.Pair) shots.CleanStrands(who);   // (a pair's goes on settling here: once it's kept it's off with their next set, or its time's up)
        if(who != 0) return;
        // (on nobody: on the floor, or still coming out of somebody)
        puddles.CleanPuddles();
        flood.CleanFlood();
        drips.CleanDrips();
        strings.CleanString();
        pullOutRope.CleanRope();
    }

    private FrameLists MakeFrameLists(System.Collections.Concurrent.ConcurrentQueue<Action> slapsFelt) {
        var clear = ClearScoped;
        Action<string, Action> timed = RunStep, drawn = RunUiStep;
        Action<string, Exception> say = (line, ex) => Log.Error(ex, $"Slappy & Grabby: {new OurText(line)}.");
        FrameSteps List(CrashNote.Phase phase, bool rests, params FrameSteps.Step[] steps) => new(phase, rests, clear, phase == CrashNote.Phase.Ui ? drawn : timed, say, null, steps);
        var held = new HeldStandIns();   // (whose leash, phone or stick is in a hand this frame)
        var doings = new Doings(scene, names, holds, phone, fight, hugging, toybox, remotes.Values, ownActors);
        return new FrameLists(
            // (before the game's own update)
            Tick: List(CrashNote.Phase.Tick, false,
                new("stand-in kinds", standIns.KindsBack),   // (first: before the game's own update - StandIns.cs)
                new("loose models", looseModels.UpdateLoose),   // (the props' models: LooseModels.cs)
                new("phone mouse", phoneMouse.On),           // (the selfie's right mouse button kept from the game: put on from the window's own thread)
                new("passed out keys", () => passedOut.KeysTick(!keys.Typing && GameInFront()), passedOut.KeysFailed),   // (out: they don't walk off in their sleep - RpPassOut.cs)
                new("fight keys", fight.FightKeysTick),            // (a fight's keys: read, and kept from the game, before it reads them)
                new("photo key", photoKey.Tick),             // (the phone out: Space held - PhotoKey.cs)
                new("combo keys", keys.ComboKeysTick),       // (a key combo held: its key kept from the game - KeyCombos.cs)
                new("bone updates a frame", CheckBoneUpdatesPerFrame),
                new("ipc changes", ipc.IpcGposeTick),
                new("skin paths", () => { if(WorldSteady()) { ResolveSkinPaths(); CheckShaftCollection(); } }),
                new("ask sync plugins", () => autoPairs.AskSyncPlugins(serverLink.Active), autoPairs.ForgetSyncPlugins),
                new("save settings", () => store.Tick(clock.Elapsed.TotalSeconds))),   // (on or off - SettingsStore.cs)
            // (the bone update, before the game's own part. "trace: ..." only do something while one's written to the log)
            Bones: List(CrashNote.Phase.Bones, true,
                new("emote record", emoteRecorder.Frame),
                new("timeline record", timeline.TimelineRecordFrame),
                new("face record", faceRecorder.Frame),
                new("weapons", weaponFollow.Note),           // (first: how each sits where the game's put it)
                new("trace: start", () => { jitterWatch.LegTrace("start"); headWatch.Trace("start"); }),
                new("hair start", hairFalls.HairStart),      // (first: the hair as the game left it)
                new("test copy", copyForTests.Lay),
                new("actors", ownActors.LayActors),
                new("trace: lay", () => headWatch.Trace("lay")),
                new("balloon", balloons.ApplyBalloons),      // (first: everything after poses the body where it's drawn)
                new("lineup: bodies", () => { lineUps.Render(); sceneAligns.Render(); sceneAligns.RenderLinkPoints(); }),
                new("dangle: penis", () => dangles.ApplyDangle(true, config, balloons)),
                new("physics", springs.Step),
                new("trace: physics", () => { jitterWatch.LegTrace("physics"); headWatch.Trace("physics"); }),
                new("crouch before hands", CrouchBeforeHands),
                new("tipsy", standing.PoseBeforeHands),
                new("passed out bodies", passedOut.Pose),
                new("trace: crouch-first", () => headWatch.Trace("crouch-first")),
                new("free elbows", () => grabbing.SwingFreeElbows(ownActors.HandsShown, grabOverlayUp)),   // (before the hands: whatever poses an arm starts from it - FreeElbow.cs)
                // (the test toy in your hands: placed first - the hands hold it where it is this frame)
                new("dps prop in hand", () => { if(testToy.InHands) testToy.Apply(); }),
                // (before the hands: a hand on a soft shaft holds it where it hangs)
                new("soft", () => { shafts.ApplyPenisSoft(toyPosing.Taken(), toysOnBodies); using(Time("soft: aimed shafts")) cumAim.ApplyCumAimShafts(); }),
                new("holds gone", holds.DropGoneHolds),
                // The preview and the hands must agree which arms will leave their animated pose this frame.
                new("waiting arms", () => {
                    holds.GposeHandAsksRun();   // (GPose's Action list: a hand held - GPose.cs)
                    MarkWaitingArms();
                }),
                new("hand preview", handPreview.DrawHandPreviewRender),
                new("lean ghost", leanPreview.LeanGhost),
                new("hands before", () => {   // (each frame, also while the hands themselves are left out)
                    held.Begin();
                    strokeFollow.Clear();
                    liveHands.ForgetWaiting();
                    phonePoser.ForgetPhoneHands();
                    handFrame.ClearPosed();
                }),
                new("pose record", () => PoseRecorder.Now?.Before()),
                new(HandsStep, liveHands.ApplyHands),
                new("trace: hands", () => { jitterWatch.LegTrace("hands"); headWatch.Trace("hands"); }),
                new("leash", () => leashRopes.ApplyLeashes(held, leashes.CrotchPicked)),
                new("phones", () => phonePoser.ApplyPhones(held)),
                new("crowd", () => crowdLooks.Apply(phone.IsOut)),
                new("hands after phones", phonePoser.HandsAfterPhones),
                new("signs", signs.ApplySigns),                    // (after the phones: face contacts need the final head turn toward the lens)
                new("stand-ins unheld", () => standIns.HideUnheld(held)),
                new("fight: pose", fight.ApplyFight),
                new("trace: leash+fight", () => { jitterWatch.LegTrace("leash+fight"); headWatch.Trace("leash+fight"); }),
                new("carry: pose", carryPoser.ApplyCarry),
                new("carried weapons", weaponFollow.HideCarried),
                new("trace: carry", () => { jitterWatch.LegTrace("carry"); headWatch.Trace("carry"); }),
                new("kiss: pose", ApplyKiss),
                new("trace: kiss", () => { jitterWatch.LegTrace("kiss"); headWatch.Trace("pet"); }),
                new("dangle", () => dangles.ApplyDangle(false, config, balloons)),
                new("limits", ApplyJointLimits),
                new("tipsy late", standing.PoseLate),
                new("trace: dangle+limits", () => headWatch.Trace("dangle+limits")),
                new("dps: pose", dpsBender.Apply),
                new("dps prop", testToy.Apply),
                new("remote toys: pose", () => { using var read = toyRemote.ReadRuns(buzzingOnly: true); toysOnBodies.PoseToys(read.Runs, toyPosing.WandOn, clock.Elapsed.TotalSeconds); }),
                new("toybox: pose", toybox.PoseHeld),
                new("rp props: pose", propsFrame.Pose),
                new("free elbows seen", () => grabbing.SeeFreeElbows(ownActors.HandsShown, grabOverlayUp)),
                new("trace: dps", () => headWatch.Trace("dps")),
                new("belly", ApplyBellyFill),
                new("jiggle", () => {
                    // (the test prop and the toybox have strokes of their own, even outside a DPS)
                    var strokesPossible = scene.Dps.Count != 0 || testToy.Actor != 0 || toyPosing.HasStandIns;
                    jiggles.ApplyJiggle(slapsFelt, strokesPossible, scene.CarrierCount, scene.CarriedCount);
                    MeasuredBodies.Jiggled();
                }),
                new("remote clamps", () => { using var read = toyRemote.ReadRuns(buzzingOnly: true); toysOnBodies.PoseClamps(read.Runs, clock.Elapsed.TotalSeconds); }),
                new("pat kicks", shafts.ApplyPatKicks),
                new("trace: jiggle", () => headWatch.Trace("jiggle")),
                // Finish this frame's body motion and shaft lift before sampling any
                // attachments. Both hands see the same final pose, including pulses.
                new("climax pose", () => { climaxes.ApplyReceiverClimax(); strokeFollow.LiftHeldShafts(climaxes); climaxes.PoseClimaxShafts(); }),
                new("finger follow", () => { if(config.Enabled) handPoser.ApplyFingerFollow(climaxes, remotes.Values); }),
                new("stroke grips", () => strokeFollow.FollowStrokeGrips(climaxes)),
                new("leash: tied", leashRopes.TieLeashes),              // (last: the hands and collars as they've ended up)
                new("trace: finger-follow", () => headWatch.Trace("finger-follow")),
                new("expression capture", expressionCapture.Capture),   // (dev: your face as posed, taken before ours goes on it)
                new("face capture", capturedFaces.Frame),       // (dev: /slappy face capture - the game's expressions, one after another, named)
                new("faces", ApplyFaceMoods),
                new("hair", hairFalls.HairEnd),              // (the heads as posed: their hair hung from them)
                new("trace: faces", () => headWatch.Trace("faces")),
                new("mouth", openMouths.Apply),
                new("throats", propFaces.Throats),
                new("holes", openHoles.Apply),
                new("clits", openHoles.ApplyClits),
                new("trace: mouth", () => headWatch.Trace("mouth")),
                new("drip test", drips.ApplyDripTest),
                new("fluids: starts", jets.PrepareJets),
                new("milk by hand", milkKey.ApplyMilkHands),
                new("fluids", jets.ApplyFluidTest),
                new("fluids: actors", jets.ApplyActorFluids),
                new("fluids: others", jets.ApplyOthersFluids),
                new("fluids: who to measure", jets.MeasureFluidSpots),
                new("climax: shots", climaxes.ApplyClimax),
                new("flood", flood.ApplyFlood),
                new("string drip", strings.ApplyStringDrip),
                new("drool", drool.ApplyDrool),
                new("pull out", pullOutRope.ApplyPullOut),
                new("drip pools", puddles.TidyDripPools),
                new("kept cum: bodies", keptFluid.ApplyKeptCum),
                new("cum eyes", cumEyes.ApplyCumEyes),
                new("climax capture", () => climaxCapture.Frame(sequence.Now, climaxes.Mine)),
                new("sound demo: frame", climaxes.SoundThrobs),
                new("trace: climax", () => headWatch.Trace("climax")),
                new("gpose export", poseExport.Frame),
                new("snap watch", snapWatch.Check),
                new("trace: legs", () => jitterWatch.LegTrace("dps")),
                new("held facing", heldPlayers.HoldHeldFacing),
                new("trace: facing", () => headWatch.Trace("facing")),
                new("weapons follow", weaponFollow.Follow),  // (last: the hands, the back, the hips as they've ended up)
                new("head watch", headWatch.End),   // (debug logging on: the head shaking while sucking - HeadWatch.cs)
                new("finger watch", jitterWatch.WatchFingers),
                new("loose models unposed", looseModels.LooseUnposed),   // (what nobody's put anywhere this frame: not seen - LooseModels.cs)
                new("first person head", povHead.Apply),      // (a test: your head shrunk in first person - last, after everything that poses it)
                new("fluid spots", jets.FluidRecordPre),          // (the liquids' spots: Customize+ measured against the body as we leave it)
                new("clamp spots", () => { if(config.MeasuredSpots) { using var read = toyRemote.ReadRuns(); ToysOnBodies.RecordClamps(read.Runs); } }),
                new("spots used", MeasuredBodies.MeasuredRecordUsed),
                new("shafts as left", shafts.ShaftsLeft),           // (the shafts' lengths: the same - ShaftsDrawn.cs)
                // (last: what's measured above is against the shaft with its spacing on, as the hands had it. Taken off before, it'd count twice)
                new("soft spacing off", shafts.SoftSpacingTakeOff)),
            // (after the game's own part: the faces and mouths as drawn - Customize+ and all - before anything's taken away)
            Drawn: List(CrashNote.Phase.Bones, false,
                new("soft spacing as drawn", shafts.SoftSpacingAsDrawn, shafts.SoftSpacingOver),
                new("faces as drawn", RecordFacesDrawn, ForgetFacesDrawn),
                new("prop hands as drawn", () => { propHands.RecordRpHeads(); propHands.RecordRpHands(); }),
                new("handle ghost", () => {
                    try { overlay.Follow(); } catch(Exception ex) { Ghosts.OverlayFollowFailed(ex); }
                    handleGhost.RecordHandleGhost();
                }, handleGhost.DropHandleGhost),
                new("shafts as drawn", shafts.RecordShaftsDrawn, shafts.ForgetDrawn),
                new("shaft lengths as drawn", shafts.ShaftsAsDrawn, shafts.ForgetShaftsAsked),
                new("pose record as drawn", () => PoseRecorder.Now?.Drawn()),
                // (the copies / stand-ins let go of: taken away only now - after every plugin's done with this frame's bones.
                // Taken away from the UI before, Customize+ still had them in its list for this frame and read the gone one's
                // skeleton: the game crashed)
                new("deleting objects", ownObjects.DeleteQueuedObjects)),
            UiFirst: List(CrashNote.Phase.Ui, false,
                new("frame start", FrameStart),
                new("server info bar", serverInfoBar.UpdateServerInfoBar),
                new("toys", UpdateToys, ownToys.StopToys),   // (on or off: toys off with the plugin)
                new("tidy skins", () => { if(WorldSteady()) { TidySkins(); UpdateShaftMeasures(); } else { SkinsBetweenAreas(); ForgetMeasurements(); } }),
                new("measured bodies", UpdateMeasured, MeasuredDrop),   // (off: let go of; before anything that asks for one)
                new("status notes", statusNotes.UpdateStatusNotes, () => { statusNotes.CloseNoteToasts(); statusNotes.RemoveNoteBars(); }),
                new("statuses", characterStatus.Tick),   // (on or off: off the name plates with the plugin - CharacterStatus.cs)
                new("honorific title", honorificTitle.UpdateHonorificTitle, honorificTitle.TakeTitleOff)),   // (so too - HonorificTitle.cs)
            UiTurnOff: List(CrashNote.Phase.Ui, false,
                new("reset character effects", () => ResetCharacterEffects(false)),
                new("turn off", TurnOffEverything),
                new("restore DPS speed", () => dpsSpeeds.Restore(mainConfig))),
            UiOff: List(CrashNote.Phase.Ui, false,
                new("sync while off", () => { if((DateTime.UtcNow - offAt).TotalSeconds < 1.5) UpdateSync(); else if(serverLink.Active) serverLink.StopSync(); }),   // (the let go sent first)
                new("gpose settings over", () => { if(!Client.IsGPosing) UpdateGposeProfiles(); }),   // (turned off in GPose: yours back coming out of it all the same)
                new("legacy movement back", walker.LegacyMovementOff)),   // (turned off between areas: put back once you're there)
            UiOn: List(CrashNote.Phase.Ui, false,
                new("sync", UpdateSync),
                new("code trust", () => { if(knownCodes.UpdateTrust() is { } here) serverLink.TakeSync(here); }),
                new("hand consent", UpdateHandConsent),
                new("pair emotes", pairEmotes.UpdateDuo),
                new("animation sync", animationSync.UpdateAnimSync),
                new("leash consent", consents.UpdateLeashConsent),
                new("balloons off", companions.DespawnFloatedOff),
                new("lead", () => {
                    using(heldPlayers.Placing()) leading.UpdateLead(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime);
                }),
                new("tidy held", heldPlayers.TidyHeld),
                new("floor to copies", companions.CopyFloorToCopies),
                new("being led", following.UpdateBeingLed),
                new("let go key", letGo.UpdateKey),
                new("undress", () => { undressControls.UpdateUndressKey(); UpdatePartialUndress(); undressControls.UpdateUndressConsent(); }),
                new("fight", fightWindow.UpdateFight),
                new("lineup", () => lineUps.Update(config, sequence.SequencedActors(), WorldSteady(), !NoFollowHere)),
                new("dps", dpsFrame.UpdateDps),
                new("remote toys", remoteToyWindow.UpdateRemoteToys, toyRemote.Forget),
                new("oral", () => oral.UpdateOral(SelfActor()?.Address ?? 0)),
                new("tits hands", UpdateBreastHands),
                new("shots refused", consents.UpdateShotRefused, consents.ClearShotRefusals),
                new("group", cumGroup.Update),
                new("hole fit", holeFits.Update),
                new("dps rates", dpsRates.UpdateRates),
                new("hand dps", dpsHands.UpdateHandDps),
                new("gpose settings", UpdateGposeProfiles),
                new("climax", hearts.UpdateClimax),
                new("kept cum", keptOwners.UpdateKeptOwners),
                new("timeline partner", timeline.UpdateTimelinePartner),
                new("timeline sequence", sequence.UpdateSequence),
                new("solo climax", climaxes.UpdateSoloSeq),
                new("dps speed", () => { if(dpsSpeeds.Update(config, sequence.Now?.Actors(), sequence.Controlled, dps.LostOne)) Save(); }, dpsSpeeds.NothingPaced),   // (it failed: nobody told that their speed's ours - Anim.Paced)
                new("receiver shoot", climaxes.UpdateReceiverShoot),
                new("carry", UpdateCarry),
                new("tail drag", tailDrag.Tick),
                new("kiss", () => kissControls.UpdateKiss(ownActors.Shown)),
                new("hug", hugging.Update),
                new("dps rest hands", restingHands.UpdateDpsRest),
                new("crouch", UpdateCrouch),
                new("tits crouch", tits.UpdateTitsCrouch),
                new("command keys", UpdateCommandKeys),
                new("touch", UpdateTouchRefused),
                new("hold hands key", holdHandsKey.Tick),
                new("hold pose", holdPoses.Tick),
                new("hold hands window", holdHandsWindow.Tick),
                new("parked hands", () => holds.ParkedHandsTick(hands)),
                new("slap back", slapBack.SlapBackTick),
                new("gpose", gposeSession.GposeTick),
                new("late hands", following.LateHandsTick),
                // (it failed: nothing of a moment ago goes on steering you / holding your keys)
                new("walk with pair", following.Tick, () => following.End(Following.EndWhy.FrameFailed)),
                new("first person camera", walker.TurnFirstPersonCamera),
                new("watching pairs", leading.UpdateWatchers),
                new("target circle", targetCircle.Update),
                new("C+ undo (draw)", UndoDeltas),
                new("refresh hands", () => { holds.DropGoneHolds(); liveHands.RefreshHands(); gposeHandPoser.RefreshGposeHands(); }),
                new("arm body", UpdateArmBody),
                new("leash reach", leashReach.UpdateLeashReach),
                new("leash window", leashCommands.UpdateLeashWindow),
                new("rope grounds", leashRopes.UpdateRopeGrounds),
                new("moans", UpdateMoans),
                new("mouth sounds", mouthSounds.Update),
                new("sound demo", sequence.SoundBeat),
                new("sounds", soundPlayer.Tick),
                new("leash actors", UpdateStandIns),
                new("render order", () => renderOrder.KeepRenderOrder(clock.Elapsed.TotalSeconds)),
                new("soft spacing profile", shafts.SoftProfileUpdate),
                new("held faces", () => heldFaces.Apply(phone.IsOut || faceCaptureWindow.IsOpen)),               // (the face poses held - yours and pairs')
                new("test copy kept", copyForTests.Update),
                new("actors kept", ownActors.UpdateActors),
                new("phone crowd", () => phoneCrowd.Find(phone.IsOut)),
                new("scene align", () => sceneAligns.Update(externalTiming.TimingIsTheirs)),        // (the actors of your own - Actors.cs)
                new("standard movement", StandardMovementTick),   // (legacy movement: standard while you follow, carry, fight or have the phone out - StandardMovement.cs)
                new("phone", phone.Update),
                new("toybox", () => toybox.UpdateToybox(mouseOwner.Dragging is MouseOwner.Kind.Toy or MouseOwner.Kind.Elbow)),
                new("rp props", () => { propWords.UpdateRpPairs(); propDoings.RpLetUp(); propsFrame.Update(); propBench.UpdateRpTest(); }, props.Clear),
                new("rp tumble", throwing.UpdateRpTumble, throwing.RpTumbleClear),   // (on its own: one bad throw doesn't take everybody's props)
                new("leans and tipsy", () => { leanFrame.UpdateLeans(); var dt = tipsiness.Update(); standing.Update(); tipsyScreen.Update(dt); ears.Update(dt, config, tipsiness, passedOut, tipsyScreen); }, () => { leans.Clear(); tipsiness.Forget(); standing.Clear(); }),
                new("passed out", passedOut.Update, passedOut.Clear),
                new("sign handles", () => { handleGhost.BeginHandles(); signHandles.Draw(); handDpsEdit.DrawDpsHandGizmos(); handDemoWindow.DrawHandDemoWall(); toyboxWindow.DrawToyGizmos();
                    ballGame.RpShoutsDrawn(static () => UiScale, Look.BigText); propBench.RpCountDrawn(); propHandles.Draw(throwing.RpTossAims(tipsyScreen) || throwing.RpThrowAims(propBubbles.Input, tipsyScreen), rpWindow.IsOpen, rpGrabPlaceAt);
                    leanHandles.DrawLegHandles(); grabbing.LightHoldElbow(); handleGhost.EndHandles(); }),
                new("prop bubbles", propBubbles.Draw, propBubbles.Clear),
                new("prop offers", propOffers.DrawRpOffers),
                new("passed out bubble", passedOutBubble.Draw),
                new("face pose export", facePose.Update),
                new("interaction", () => {
                    handFrame.NoteTarget(Targets.Target != null || Targets.SoftTarget != null);
                    if(!fight.Down && !PassedOut.Me && !drool.UpdateDroolPick() && !mouseOwner.BlocksGrab && !dpsPick.UpdateDpsPick(mainConfig) && !shaftTipPick.UpdatePenisTipPick() && !fluidPick.UpdateFluidPick() && !kissControls.UpdateLipsPick() && !cumAim.UpdateCumAim() && !leashMouse.Update(grabOverlayUp)) ownActors.UpdateInteractionAs(handModes.Locked, kissControls.Mine);
                    else if(mouseOwner.ByHand) UpdateHandButtons();   // (even over another picker the hand can let go)
                }, grabbing.EndGrab),
                new("zoom lock", leashMouse.UpdateZoomLock),
                new("hand debug", () => { leading.DrawLeadDebug(); leashMouse.DrawLeashSpots(); handOverlay.DrawHandDebug(); }),
                new("action watch", doings.WatchActions, () => ActionWatch.Now?.Forget()),   // (what goes on this frame, for the support log - Doings.cs)
                new("draw skin dots", () => skinDots.DrawSkin(handOverlay))),
            UiLast: List(CrashNote.Phase.Ui, false,
                // (the game's UI hidden: our windows hidden with it - the grabbing on bodies goes on; open again with the UI)
                new("windows", () => { if(!GameGui.GameUiHidden) windows.Draw(); }),
                new("quick bar", DrawQuickBar),   // (after the windows: something dragged from one is let go on it)
                new("dev windows", devWindows.Draw),
                new("perf test", perfWindow.DrawPerfTest),
                new("consent notifications", () => consents.CloseConsentToasts()),
                new("phone screen", phoneToolbar.Draw, phone.PutAway)));
    }

    private void RunStep(string name, Action step) {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        try { using(Time(name)) step(); }
        finally { SlowStep(name, start); }
    }

    /// <summary>One that draws: it threw, and what it had open and pushed is shut and taken back, or the rest of the UI is drawn into it.</summary>
    private void RunUiStep(string name, Action step) {
        var open = UiTidy.Now();
        try { RunStep(name, step); }
        catch(Exception) {
            try { UiTidy.Back(open); } catch(Exception) { }
            throw;
        }
    }

    /// <summary>Every frame (UI): the stand-ins. Penumbra started again: whatever of ours it had is given to it again.</summary>
    private void UpdateStandIns() {
        if(PluginStarts.Penumbra()) {
            propModels.PenumbraStarted();                // (the props' too: RpWeapon.cs)
            Log.Information("[leash] Penumbra started again - every stand-in made again");
            actorLooks.PenumbraStarted();
            LinksAgain();
            standIns.PenumbraStarted();
        }
        standIns.Update();
    }

    /// <summary>(Penumbra started again: it doesn't know any more whose copy each is, nor do Glamourer and Customize+, which ask it) every copy
    /// linked as it was made: the test copy and an actor that follows your look to you, a pair's to them.</summary>
    private void LinksAgain() {
        if(Objects.LocalPlayer is { } self) {
            companions.LinkAgain(copyForTests.Address, self.Address);
            foreach(var a in ownActors.All) if(a is { Name.Length: 0, Look: null }) companions.LinkAgain(a.Address, self.Address);
        }
        companions.LinkPairsAgain();
    }

    /// <summary>What's set on a thread while someone else's hands are worked on: nobody's (one that threw may have left it).</summary>
    internal static unsafe void ClearScoped() {
        Acting.Scope.Clear();
    }

    /// <summary>/slappy step fail [name] [seconds] (dev): that part of the frame throws for so long - the others go on, and it comes back.</summary>
    private void StepCommand(string arg) {
        const string say = "[Slappy & Grabby] ";
        if(frameLists is not { } lists) return;
        if(!arg.StartsWith("fail ", StringComparison.OrdinalIgnoreCase)) { Chat.Print($"{say}/slappy step fail <name> [seconds]. The names: {string.Join(", ", lists.All.SelectMany(l => l.Names))}"); return; }
        var name = arg[5..].Trim();
        var seconds = 5;
        if(name.LastIndexOf(' ') is > 0 and var at && int.TryParse(name[(at + 1)..], out var given)) (name, seconds) = (name[..at].Trim(), Math.Clamp(given, 1, 300));
        Chat.Print(say + (lists.All.Any(l => l.Fail(name, seconds * 1000L)) ? $"'{name}' fails for {seconds} s." : $"no step '{name}' (/slappy step: their names)."));
    }

    /// <summary>Debug logging on: a part of the frame that held the game up (a hitch) named in the log.</summary>
    private void SlowStep(string name, long start) {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if(ms > slowest.Ms) slowest = (name, ms);
        if(ms >= SlowStepMs) Log.Warning($"[hitch] '{new OurText(name)}' took {ms:0} ms");
    }
    private const double SlowStepMs = 40;

    // (a freeze, with the logging on: how long, and what of it was code compiled, memory cleaned)
    private const double FreezeMs = 100;   // (as Dalamud counts one)
    private (string Name, double Ms) slowest;
    internal static (long At, TimeSpan Jit, TimeSpan Pause) FreezeWatch() =>
        (System.Diagnostics.Stopwatch.GetTimestamp(), System.Runtime.JitInfo.GetCompilationTime(currentThread: true), GC.GetTotalPauseDuration());

    private void SayFreeze(string what, (long At, TimeSpan Jit, TimeSpan Pause) from) {
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(from.At).TotalMilliseconds;
        if(ms < FreezeMs) return;
        var now = FreezeWatch();
        Log.Warning($"[freeze] {new OurText(what)} took {ms:0} ms: compiling {(now.Jit - from.Jit).TotalMilliseconds:0}, garbage {(now.Pause - from.Pause).TotalMilliseconds:0}{(slowest.Name != null ? $"; most of it '{new OurText(slowest.Name)}' {slowest.Ms:0}" : "")} (code ready: {new OurText(warmNote)})");
    }

    private DateTime offAt;   // (when the plugin was turned off - default while it's on)

    /// <summary>Whether to measure what Customize+ & co did to this one this frame: not while they're far off or off the
    /// screen (nothing of theirs is posed by it then); otherwise every frame - measured every other frame, the bones
    /// "as drawn" were a frame old on the frames between, and a held arm some way off flicked between two poses.</summary>
    private bool DeltaDue(nint actor) {
        if(Client.IsGPosing || actor == (SelfActor()?.Address ?? 0)) return true;
        return !FarFromCamera(actor, 25f);
    }

    private readonly HashSet<nint> deltaAlive = new();

    private void OnDraw() {
        if(!CodeReady) return;   // (loading: still being compiled - Warm.cs)
        using var noted = CrashNote.Now?.During(CrashNote.Phase.Ui);
        slowest = default;
        var watch = FreezeWatch();
        try { DrawFrame(); } finally { SayFreeze("our drawing", watch); }
    }

    private void DrawFrame() {
        Presence.Begin("the windows");
        var lists = frameLists!;   // (there: CodeReady)
        if(lists.Firsts.Frame() is { } told && LoggingOn) Log.Trace("warm", $"{new OurText(told)}");
        using var allUi = Time("all: ui");
        lists.UiFirst.Run();
        // (the plugin turned off: everything lets go, the pairs told - then sync disconnects and nothing more runs)
        if(!config.Enabled) {
            pairEmotes.Stop();
            if(offAt == default) {
                offAt = DateTime.UtcNow;
                lists.UiTurnOff.Run();
            }
            lists.UiOff.Run();
        } else {
            offAt = default;
            lists.UiOn.Run();
        }
        lists.UiLast.Run();
    }

    private void UpdateCommandKeys() {
        var pressed = keys.ReadCommands();
        if(pressed.Climax) hearts.ClimaxCommand();
        if(pressed.Cum) hearts.CumCommand();
        if(pressed.CumAim) hearts.CumAimCommand();
        if(pressed.Carry) carrying.CarryCommand();
        if(pressed.TailDrag) tailDrag.Command();
        if(pressed.Leash) leashCommands.LeashCommand(null);
        if(pressed.Hug) hugging.Start();
    }

    private void UpdateToys() => ownToys.Tick(new ToyInput(config.ToysOn && keys.PanicKeyDown(config.ToysStopKey), keys.Capturing != 0 || keys.Typing && !StopsWhileTyping(config.ToysStopKey, ModsDown()),
        toyRemote.Felt, toyPosing.WandTicks, toyPosing.WandTaken, toyPosing.WandGiven));

    private void FrameStart() {
        if(mouseOwner is { Dragging: not null, ByHand: false }) mouseOwner.Buttons(ImGui.IsMouseDown(ImGuiMouseButton.Left), ImGui.IsMouseDown(ImGuiMouseButton.Right));
        leashMouse.BeginFrame(MouseKeyDown(Dalamud.Game.ClientState.Keys.VirtualKey.LBUTTON), ImGui.IsMouseClicked(ImGuiMouseButton.Left));
        perf.PerfFrame(perfWindow.IsOpen);
        var view = Dalamud.Bindings.ImGui.ImGui.GetMainViewport();
        Unseen.Screen(view.Pos, view.Size);
        keys.FrameStart();
        KeepDevWindowsClosed();
        // (every window with the keybinds in it closed while it waited for a key: not waiting any more - or no key of ours
        // works. The options window (/slappy settings) and the introduction show them too, without the main window up)
        // (nor with one set where there's no window: the phone bar's aim key, the climax heart's right-click popup)
        var setElsewhere = keys.Capturing == 18 ? phone.IsOut && !GameGui.GameUiHidden
            : keys.Capturing is >= 19 and <= 21 && hearts.BindingOpen;
        if(keys.Capturing != 0 && !setElsewhere && !settingsWindow.IsOpen && !optionsWindow.IsOpen && !introWindow.IsOpen) keys.Cancel();
        UseMoreArmExamples(config.MoreArmExamples);
    }

    // (the list is made on the render side: a character in it may have gone since - only ones still there are read,
    // reading a gone one's skeleton crashed the game)
    private void UndoDeltas() {
        if(Followed.Count == 0) return;
        var alive = deltaAlive;
        alive.Clear();
        foreach(var obj in Objects) alive.Add(obj.Address);
        foreach(var actor in Followed) if(alive.Contains(actor) && DeltaDue(actor)) UpdateDelta(actor);
    }

    /// <summary>Characters can be posed this frame: logged in, not logging out, not between areas - while the game's
    /// taking characters away, one remembered from the frame's update can already be gone (reading it crashed the game).</summary>
    internal static bool WorldSteady() =>
        Client.IsLoggedIn && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.LoggingOut]
        && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas] && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];

    /// <summary>The game's bone update. Nothing of ours gets out of here, and the game's own part runs once whatever happens to ours -
    /// outside every guard: an error of its own (or of another plugin's on it) isn't ours to swallow. The hook's never switched off:
    /// what's let go of is taken away in here (DeleteQueuedObjects).</summary>
    /// <param name="hook">The one this is run by, the same all through: another may be put in front of it meanwhile (RenderOrder.cs).</param>
    private nint OnRender(GameHook<RenderDelegate> hook, nint a1, nint a2, nint a3, int a4) {
        if(!CodeReady || frameLists is not { } lists) return hook.Original!(a1, a2, a3, a4);
        var noted = CrashNote.Now?.During(CrashNote.Phase.Bones);
        BeginBoneUpdate();
        try {
            var watch = BonesBefore(lists);
            CrashNote.Now?.Step(CrashNote.Phase.Bones, "the game's own part");   // (other plugins' too)
            var result = hook.Original!(a1, a2, a3, a4);
            BonesAfter(lists, watch);
            noted?.Dispose();   // (not after an error: one that gets out of here takes the game down, and the note has to say so)
            return result;
        } finally { EndBoneUpdate(); }
    }

    private (long At, TimeSpan Jit, TimeSpan Pause) BonesBefore(FrameLists lists) {
        (long, TimeSpan, TimeSpan) watch = default;
        try {
            slowest = default;
            watch = FreezeWatch();
            renderOrder.LookAtRenderOrder();
            Presence.Begin("the bone update");
            // (the plugin off: no bones touched - a moment after, once everything's let go and whoever knelt is up again)
            var posing = config.Enabled || offAt == default || (DateTime.UtcNow - offAt).TotalSeconds < 1.4;
            if(!posing) stances.KissStancesOver();
            if(!WorldSteady()) return watch;
            BoneUpdate();
            LooseModels.LoosePosedNone();
            using var allBones = Time("all: bone update");
            if(posing) lists.Bones.Run();
        } catch(Exception ex) { lists.Bones.Say("the bone update failed", "bone update", ex); }
        return watch;
    }

    private void BonesAfter(FrameLists lists, (long At, TimeSpan Jit, TimeSpan Pause) watch) {
        lists.Drawn.Run();
        try { if(watch.At != 0) SayFreeze("the bone update (the game's own in it)", watch); } catch(Exception) { }
    }

    // (the milk key adds its squeeze to what the hands have done this frame)
    private void UpdateBreastHands() {
        tits.UpdateTitsHands();
        grabTits.UpdateGrabTitsEveryone();
        milkKey.UpdateMilkKey(keys.Capturing == 0 && config.MilkKey != 0 && config.Enabled && mainConfig.CumOn && !SelfLalafell && keys.Down(config.MilkKey));
    }

    /// <summary>Every frame (UI): the crouch key and the wheel - yours, an actor's whose hands the mouse has, or how far you're bent over something.</summary>
    private void UpdateCrouch() {
        if(Objects.LocalPlayer is not { } self || !config.Enabled || InPvPMatch) { crouching.Stand(); phoneMouse.WheelForCrouch(false); return; }
        var who = SelfActor()?.Address ?? 0;
        crouching.Whose(self.Address, who, Client.IsGPosing ? actorSettings.GposeSelfCopy()?.Address ?? 0 : 0);
        // (the wheel: taken from the game's window itself while the key's held - never the camera's then)
        var held = keys.Capturing == 0 && config.CrouchKey != 0 && keys.Down(config.CrouchKey);
        phoneMouse.WheelForCrouch(held);
        var notches = phoneMouse.TakeCrouchWheel();
        if(!held) notches = 0f;
        // (Actor Controls: the wheel has the actor you control - yours stays as it is)
        if(notches != 0f && ownActors.Controlled is { } controlled) {
            if(!ownActors.Led(controlled.Address)) Crouching.TurnActor(controlled, notches);
            return;
        }
        // (a hand on a counter, a wall: how far you're bent over it - SurfaceBody.cs)
        if(standing.Wheel(who, notches)) return;
        if(notches != 0f) crouching.Turn(notches);
        // (walked off: up, and standing once they stop - the key still held: kept down, moving or not)
        if(!held && crouching.Yours > 0f && stances.WalkedOff(self.Address)) crouching.Stand();
    }

    /// <summary>(The bone update, before the hands) whoever strokes with a hand (a hand DPS) is crouched first - so the
    /// hand reaches for the shaft where the crouch has put it, not where it was standing. So is whoever has hair, an ear or a tail in
    /// a hand, whose it is, whoever's drunk, and whoever has a phone out.</summary>
    private void CrouchBeforeHands() {
        crouching.Begin();
        stances.BeginStances();   // (whose legs are posed this frame: listed again as they are - KissLegs.cs)
        gposeSession.StanceMovesRun();   // (into GPose / out: the legs as they were, onto the actors - GposeStance.cs)
        static bool Stroking(Holds.Slots? set) { if(set != null) foreach(var h in set) if(h is { Stroking: true, Releasing: false }) return true; return false; }
        var you = SelfActor()?.Address ?? 0;
        if(you != 0 && Stroking(hands)) crouching.First(you, crouching.Yours);
        // (hair, an ear, the tail in a hand - yours, a pair's, GPose's: the one it's on, and the one holding it, crouched now
        // too - the hand takes it where the crouch has it, not where it'd be standing)
        void LooseHeld(nint holder, Holds.Slots? set) {
            if(set == null) return;
            foreach(var h in set)
                if(h is { Loose: true, Releasing: false }) { crouching.FirstIfDown(h.Actor); crouching.FirstIfDown(holder); }
        }
        if(you != 0) LooseHeld(you, hands);
        foreach(var remote in remotes.Values) if(remote.Owner != 0) LooseHeld(remote.Owner, remote.Hands);
        if(Client.IsGPosing) foreach(var (actor, held) in holds.Others) LooseHeld(actor, held);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && ObjectAlive(remote.Owner) && Stroking(remote.Hands)) crouching.First(remote.Owner, remote.Crouching.Crouch);
        if(Client.IsGPosing)
            foreach(var (actor, held) in holds.Others)
                if(Stroking(held) && ObjectAlive(actor) && crouching.GposeLevel(actor) is { } level) crouching.First(actor, level);
        standing.CrouchFirst();   // (drunk: down first, then swaying from there - RpTipsyBody.cs)
        phonePoser.LowerPhoneHolders();   // (a phone out: held from where the crouch has them - PhoneCrouch.cs)
    }

    /// <summary>The DPS mouth leans just like a kiss, so even without a kiss the rest still runs.</summary>
    private void ApplyKiss() {
        if(kissing.PoseKisses(soundPlayer)) headWatch.Trace("kiss");
        using(Time("kiss: oral")) oral.Apply(new(sequence.Now?.MouthPace, stances, dpsBender, mouthSounds));
        headWatch.Trace("oral");
        using(Time("kiss: crouch")) CrouchAfterKisses();
        headWatch.Trace("crouch");
        using(Time("kiss: tits")) tits.ApplyTits();   // (after the crouch: its bob on top of it - the crouch would set the back and head again)
        headWatch.Trace("tits");
        using(Time("kiss: stances held")) { stances.HandsBowsLeft(); stances.KissStancesHold(); }
        headWatch.Trace("legs");
        using(Time("kiss: phones after")) phonePoser.ApplyPhonesLate();
        using(Time("kiss: hands after")) {
            if(kissBones.Moved.Count > 0 && scene.Carries.Count > 0) {
                using var lent = Spare.Set(out HashSet<nint> changed);
                try { carryPoser.HandsAfterKiss(kissBones.Moved, changed); }
                finally { foreach(var who in changed) kissBones.MarkDone(who); }   // (keep the ones done even if a later pair failed)
            }
            liveHands.HandsAfterKiss();
        }
        headWatch.Trace("hands-after");
        using(Time("kiss: record")) kissBones.KissRecord();
    }

    /// <summary>(The bone update, after the kisses) everybody else who's down by hand.</summary>
    private void CrouchAfterKisses() {
        crouching.ApplyYou();
        foreach(var remote in remotes.Values) crouching.ApplyPair(remote.Owner, remote.Crouching.Crouch);
        crouching.ApplyOthers();
    }

    private void ApplyBellyFill() {
        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        var now = clock.Elapsed.TotalSeconds;
        var me = SelfActor()?.Address ?? 0;
        bellies.ApplyYou(me, config.BellyFills, dt, now);
        foreach(var remote in remotes.Values)
            if(remote.Owner != me) bellies.ApplyPair(remote.Owner, remote.Body.BellyFill, dt, now);
        bellies.Finish();
    }
}
