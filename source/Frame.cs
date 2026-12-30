using System.Collections.Generic;
using System.Linq;
using System;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private FrameLists MakeFrameLists(System.Collections.Concurrent.ConcurrentQueue<Action> slapsFelt, DrawnDeltas drawnDeltas) {
        // (what's set on a thread while someone else's hands are worked on: nobody's - one that threw may have left it)
        Action clear = Acting.Scope.Clear;
        Action<string, Action> timed = frameWatch.RunStep, drawn = frameWatch.RunUiStep;
        Action<string, Exception> say = (line, ex) => Log.Error(ex, $"Slappy & Grabby: {new OurText(line)}.");
        FrameSteps List(CrashNote.Phase phase, bool rests, params FrameSteps.Step[] steps) => new(phase, rests, clear, phase == CrashNote.Phase.Ui ? drawn : timed, say, null, steps);
        var held = new HeldStandIns();   // (whose leash, phone or stick is in a hand this frame)
        var doings = new Doings(scene, names, holds, phone, fight, hugging, toybox, pairs.All, ownActors);
        return new FrameLists(
            // (before the game's own update)
            Tick: List(CrashNote.Phase.Tick, false,
                new("stand-in kinds", standIns.KindsBack),   // (first: before the game's own update - StandIns.cs)
                new("loose models", looseModels.UpdateLoose),   // (the props' models: LooseModels.cs)
                new("phone mouse", phoneMouse.On),           // (the selfie's right mouse button kept from the game: put on from the window's own thread)
                new("passed out keys", () => passedOut.KeysTick(!keys.Typing && GameInFront()), passedOut.KeysFailed),   // (out: they don't walk off in their sleep - RpPassOut.cs)
                new("game keys", games.Tick),                // (sat at a table, in a kart: Space, E and Q are the game's - GameHub.cs)
                new("fight keys", fight.FightKeysTick),            // (a fight's keys: read, and kept from the game, before it reads them)
                new("photo key", photoKey.Tick),             // (the phone out: Space held - PhotoKey.cs)
                new("combo keys", keys.ComboKeysTick),       // (a key combo held: its key kept from the game - KeyCombos.cs)
                new("bone updates a frame", frameWatch.CheckBoneUpdatesPerFrame),
                new("ipc changes", ipc.IpcGposeTick),
                new("skin paths", () => { if(WorldSteady()) { ResolveSkinPaths(); CheckShaftCollection(); } }),
                new("ask sync plugins", () => autoPairs.AskSyncPlugins(serverLink.Active), autoPairs.ForgetSyncPlugins),
                new("save settings", () => store.Tick(clock.Elapsed.TotalSeconds))),   // (on or off - SettingsStore.cs)
            // (the bone update, before the game's own part. "trace: ..." only do something while one's written to the log)
            Bones: List(CrashNote.Phase.Bones, true,
                new("games raised", games.Raise),            // (first: whoever's been out of the picture, or as small as a kart, where and as big as they are)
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
                new("crouch before hands", crouchFrame.BeforeHands),
                new("tipsy", standing.PoseBeforeHands),
                new("cards", games.Bodies),                  // (sat at a card table, a chess board: CardTablesBody.cs)
                new("passed out bodies", passedOut.Pose),
                new("trace: crouch-first", () => headWatch.Trace("crouch-first")),
                new("free elbows", () => grabbing.SwingFreeElbows(ownActors.HandsShown, interaction.OverlayUp)),   // (before the hands: whatever poses an arm starts from it - FreeElbow.cs)
                // (the test toy in your hands: placed first - the hands hold it where it is this frame)
                new("dps prop in hand", () => { if(testToy.InHands) testToy.Apply(); }),
                // (before the hands: a hand on a soft shaft holds it where it hangs)
                new("soft", () => { shafts.ApplyPenisSoft(toyPosing.Taken(), toysOnBodies); using(perf.Time("soft: aimed shafts")) cumAim.ApplyCumAimShafts(); }),
                new("holds gone", holds.DropGoneHolds),
                // The preview and the hands must agree which arms will leave their animated pose this frame.
                new("waiting arms", () => {
                    holds.GposeHandAsksRun();   // (GPose's Action list: a hand held - GPose.cs)
                    armsAhead.MarkWaitingArms();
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
                new(FrameLists.HandsStep, liveHands.ApplyHands),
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
                new("kiss: pose", kissFrame.Apply),
                new("trace: kiss", () => { jitterWatch.LegTrace("kiss"); headWatch.Trace("kiss"); }),
                new("dangle", () => dangles.ApplyDangle(false, config, balloons)),
                new("limits", armsHeldBack.Apply),
                new("tipsy late", standing.PoseLate),
                new("trace: dangle+limits", () => headWatch.Trace("dangle+limits")),
                new("dps: pose", dpsBender.Apply),
                new("dps prop", testToy.Apply),
                new("remote toys: pose", () => { using var read = toyRemote.ReadRuns(buzzingOnly: true); toysOnBodies.PoseToys(read.Runs, toyPosing.WandOn, clock.Elapsed.TotalSeconds); }),
                new("toybox: pose", toybox.PoseHeld),
                new("rp props: pose", propsFrame.Pose),
                new("free elbows seen", () => grabbing.SeeFreeElbows(ownActors.HandsShown, interaction.OverlayUp)),
                new("trace: dps", () => headWatch.Trace("dps")),
                new("belly", bellies.ApplyBellyFill),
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
                new("finger follow", () => { if(config.Enabled) handPoser.ApplyFingerFollow(pairs.All); }),
                new("stroke grips", () => strokeFollow.FollowStrokeGrips(climaxes)),
                new("leash: tied", leashRopes.TieLeashes),              // (last: the hands and collars as they've ended up)
                new("trace: finger-follow", () => headWatch.Trace("finger-follow")),
                new("expression capture", expressionCapture.Capture),   // (dev: your face as posed, taken before ours goes on it)
                new("face capture", capturedFaces.Frame),       // (dev: /slappy face capture - the game's expressions, one after another, named)
                new("faces", faceReasons.Apply),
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
                new("games: nothing in hand", games.HideHeld),
                new("loose models unposed", looseModels.LooseUnposed),   // (what nobody's put anywhere this frame: not seen - LooseModels.cs)
                new("first person head", povHead.Apply),      // (a test: your head shrunk in first person - last, after everything that poses it)
                new("fluid spots", jets.FluidRecordPre),          // (the liquids' spots: Customize+ measured against the body as we leave it)
                new("clamp spots", () => { if(config.MeasuredSpots) { using var read = toyRemote.ReadRuns(); ToysOnBodies.RecordClamps(read.Runs); } }),
                new("spots used", MeasuredBodies.MeasuredRecordUsed),
                new("shafts as left", shafts.ShaftsLeft),           // (the shafts' lengths: the same - ShaftsDrawn.cs)
                // (last: what's measured above is against the shaft with its spacing on, as the hands had it. Taken off before, it'd count twice)
                new("soft spacing off", shafts.SoftSpacingTakeOff),
                new("games: small", games.Shrink)),          // (whoever's in a kart, for the picture alone: raised again before anything looks at them)
            // (after the game's own part: the faces and mouths as drawn - Customize+ and all - before anything's taken away)
            Drawn: List(CrashNote.Phase.Bones, false,
                new("soft spacing as drawn", shafts.SoftSpacingAsDrawn, shafts.SoftSpacingOver),
                new("faces as drawn", () => { faces.Record(); PosedBones.Drawn(); }, () => { faces.ForgetDrawn(); PosedBones.ForgetDrawn(); }),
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
                new("games raised (ui)", games.Raise),
                new("frame start", frameStart.Run),
                new("server info bar", serverInfoBar.UpdateServerInfoBar),
                new("toys", toysFrame.Update, ownToys.StopToys),   // (on or off: toys off with the plugin)
                new("tidy skins", () => { if(WorldSteady()) { TidySkins(); UpdateShaftMeasures(); } else { SkinsBetweenAreas(); ForgetMeasurements(); } }),
                new("measured bodies", UpdateMeasured, MeasuredDrop),   // (off: let go of; before anything that asks for one)
                new("status notes", statusNotes.UpdateStatusNotes, () => { statusNotes.CloseNoteToasts(); statusNotes.RemoveNoteBars(); }),
                new("statuses", characterStatus.Tick),   // (on or off: off the name plates with the plugin - CharacterStatus.cs)
                new("honorific title", honorificTitle.UpdateHonorificTitle, honorificTitle.TakeTitleOff)),   // (so too - HonorificTitle.cs)
            UiTurnOff: List(CrashNote.Phase.Ui, false,
                new("reset character effects", () => interactionStop.ResetCharacterEffects(false)),
                new("turn off", endings.TurnOffEverything),
                new("restore DPS speed", () => dpsSpeeds.Restore(mainConfig))),
            UiOff: List(CrashNote.Phase.Ui, false,
                new("sync while off", () => { if(frames.OffFor < 1.5) serverLink.UpdateSync(); else if(serverLink.Active) serverLink.StopSync(); }),   // (the let go sent first)
                new("gpose settings over", () => { if(!Client.IsGPosing) gposeSession.UpdateGposeProfiles(); }),   // (turned off in GPose: yours back coming out of it all the same)
                new("legacy movement back", walker.GameSettingsOff)),   // (turned off between areas: put back once you're there)
            UiOn: List(CrashNote.Phase.Ui, false,
                new("sync", serverLink.UpdateSync),
                new("hand consent", handAsking.Update),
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
                new("undress", () => { undressControls.UpdateUndressKey(); partialUndressing.UpdatePartialUndress(); undressControls.UpdateUndressConsent(); }),
                new("fight", fightWindow.UpdateFight),
                new("lineup", () => lineUps.Update(config, sequence.SequencedActors(), WorldSteady(), !NoFollowHere)),
                new("dps", dpsFrame.UpdateDps),
                new("remote toys", remoteToyWindow.UpdateRemoteToys, toyRemote.Forget),
                new("oral", () => oral.UpdateOral(SelfActor()?.Address ?? 0)),
                new("tits hands", () => { tits.UpdateTitsHands(); grabTits.UpdateGrabTitsEveryone(); milkKey.UpdateMilkKey(); }),
                new("shots refused", consents.Touch.UpdateShotRefused, consents.Touch.ClearShotRefusals),
                new("group", cumGroup.Update),
                new("hole fit", holeFits.Update),
                new("dps rates", dpsRates.UpdateRates),
                new("hand dps", dpsHands.UpdateHandDps),
                new("gpose settings", gposeSession.UpdateGposeProfiles),
                new("climax", hearts.UpdateClimax),
                new("kept cum", keptOwners.UpdateKeptOwners),
                new("timeline partner", timeline.UpdateTimelinePartner),
                new("timeline sequence", sequence.UpdateSequence),
                new("solo climax", climaxes.UpdateSoloSeq),
                new("dps speed", () => { if(dpsSpeeds.Update(config, sequence.Now?.Actors(), sequence.Controlled, dps.LostOne)) Save(); }, dpsSpeeds.NothingPaced),   // (it failed: nobody told that their speed's ours - Anim.Paced)
                new("receiver shoot", climaxes.UpdateReceiverShoot),
                new("carry", carrying.UpdateCarry),
                new("tail drag", tailDrag.Tick),
                new("kiss", () => kissControls.UpdateKiss(ownActors.Shown)),
                new("hug", hugging.Update),
                new("dps rest hands", restingHands.UpdateDpsRest),
                new("crouch", crouchFrame.Update),
                new("tits crouch", tits.UpdateTitsCrouch),
                new("command keys", commandKeys.Update),
                new("touch", handAsking.LetGoOfRefused),
                new("hold hands key", holdHandsKey.Tick),
                new("hold pose", holdPoses.Tick),
                new("hold hands window", holdHandsWindow.Tick),
                new("parked hands", () => holds.ParkedHandsTick(hands)),
                new("hands waiting", handAsking.WaitForYes),
                new("slap back", slapBack.SlapBackTick),
                new("gpose", gposeSession.GposeTick),
                new("late hands", following.LateHandsTick),
                // (it failed: nothing of a moment ago goes on steering you / holding your keys)
                new("walk with pair", following.Tick, () => following.End(Following.EndWhy.FrameFailed)),
                new("first person camera", walker.TurnFirstPersonCamera),
                new("watching pairs", leading.UpdateWatchers),
                new("target circle", targetCircle.Update),
                new("C+ undo (draw)", drawnDeltas.Update),
                new("refresh hands", () => { holds.DropGoneHolds(); liveHands.RefreshHands(); gposeHandPoser.RefreshGposeHands(); }),
                new("arm body", () => armsAhead.UpdateArmBody(interaction.OverlayUp)),
                new("leash reach", leashReach.UpdateLeashReach),
                new("leash window", leashCommands.UpdateLeashWindow),
                new("rope grounds", leashRopes.UpdateRopeGrounds),
                new("moans", moaning.Update),
                new("mouth sounds", mouthSounds.Update),
                new("sound demo", sequence.SoundBeat),
                new("sounds", soundPlayer.Tick),
                new("leash actors", standInsFrame.Update),
                new("render order", () => renderOrder.KeepRenderOrder(clock.Elapsed.TotalSeconds)),
                new("soft spacing profile", shafts.SoftProfileUpdate),
                new("held faces", () => heldFaces.Apply(phone.IsOut || faceCaptureWindow.IsOpen)),               // (the face poses held - yours and pairs')
                new("test copy kept", copyForTests.Update),
                new("actors kept", ownActors.UpdateActors),
                new("guest actors", ownActors.Guests.Update),
                new("phone crowd", () => phoneCrowd.Find(phone.IsOut)),
                new("scene align", () => sceneAligns.Update(externalTiming.TimingIsTheirs)),        // (the actors of your own - Actors.cs)
                new("standard movement", () => walker.GameSettingsTick(following.StandardWhyNow(phone.IsOut, fight.Active), following.MovesTogether || games.HasYou || phone.IsOut || fight.Active)),   // (legacy movement: standard while you follow, carry, fight or have the phone out - StandardMovement.cs. The camera doesn't swing round after you meanwhile - StillCamera.cs)
                new("phone", phone.Update),
                new("toybox", () => toybox.UpdateToybox(mouseOwner.Dragging is MouseOwner.Kind.Toy or MouseOwner.Kind.Elbow)),
                new("game bars", games.Bars, games.Bars),
                new("rp props", () => { propWords.UpdateRpPairs(); propDoings.RpLetUp(); propsFrame.Update(); propBench.UpdateRpTest(); }, props.Clear),
                new("rp tumble", throwing.UpdateRpTumble, throwing.RpTumbleClear),   // (on its own: one bad throw doesn't take everybody's props)
                new("leans and tipsy", () => { leanFrame.UpdateLeans(); var dt = tipsiness.Update(); standing.Update(); tipsyScreen.Update(dt); ears.Update(dt, config, tipsiness, passedOut, tipsyScreen); }, () => { leans.Clear(); tipsiness.Forget(); standing.Clear(); }),
                new("passed out", passedOut.Update, passedOut.Clear),
                new("sign handles", () => { handleGhost.BeginHandles(); signHandles.Draw(); handDpsEdit.DrawDpsHandGizmos(); handDemoWindow.DrawHandDemoWall(); toyboxWindow.DrawToyGizmos();
                    ballGame.RpShoutsDrawn(static () => UiScale, Look.BigText); propBench.RpCountDrawn(); propHandles.Draw(throwing.RpTossAims(tipsyScreen) || throwing.RpThrowAims(propBubbles.Input, tipsyScreen), rpWindow.IsOpen, placeByGrab.ShownAt);
                    leanHandles.DrawLegHandles(); grabbing.LightHoldElbow(); handleGhost.EndHandles(); }),
                new("prop bubbles", propBubbles.Draw, propBubbles.Clear),
                new("prop offers", propOffers.DrawRpOffers),
                new("games", games.Draw),
                new("passed out bubble", passedOutBubble.Draw),
                new("face pose export", facePose.Update),
                new("interaction", () => {
                    handFrame.NoteTarget(Targets.Target != null || Targets.SoftTarget != null);
                    if(!fight.Down && !PassedOut.Me && !drool.UpdateDroolPick() && !mouseOwner.BlocksGrab && !dpsPick.UpdateDpsPick(mainConfig) && !shaftTipPick.UpdatePenisTipPick() && !fluidPick.UpdateFluidPick() && !kissControls.UpdateLipsPick() && !cumAim.UpdateCumAim() && !leashMouse.Update(interaction.OverlayUp)) ownActors.UpdateInteractionAs(handModes.Locked, kissControls.Mine);
                    else if(mouseOwner.ByHand) interaction.HandButtons();   // (even over another picker the hand can let go)
                }, grabbing.EndGrab),
                new("zoom lock", leashMouse.UpdateZoomLock),
                new("hand debug", () => { leading.DrawLeadDebug(); leashMouse.DrawLeashSpots(); handOverlay.DrawHandDebug(); }),
                new("action watch", doings.WatchActions, () => ActionWatch.Now?.Forget()),   // (what goes on this frame, for the support log - Doings.cs)
                new("draw skin dots", () => skinDots.DrawSkin(handOverlay))),
            UiLast: List(CrashNote.Phase.Ui, false,
                // (the game's UI hidden: our windows hidden with it - the grabbing on bodies goes on; open again with the UI)
                new("game menus", () => { if(!GameGui.GameUiHidden) games.Menus(); }),
                new("windows", () => { if(!GameGui.GameUiHidden) windows.Draw(); }),
                new("quick bar", quickBarView.Draw),   // (after the windows: something dragged from one is let go on it)
                new("dev windows", devWindows.Draw),
                new("perf test", perfWindow.DrawPerfTest),
                new("consent notifications", () => consents.CloseConsentToasts()),
                new("phone screen", phoneToolbar.Draw, phone.PutAway)));
    }
}
