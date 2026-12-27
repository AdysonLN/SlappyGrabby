# DPS, Fluids, Voices, and Toys

This area manages 18+ links between characters, poses bodies and toys for those acts, drives the resulting jiggle, recoil, audio, and climaxes, and keeps or cleans up the fluids left behind.
Each frame follows one flow on the game's thread: consent and active links are decided in the windows' part (`UiOn`), bones and stand-in models are posed in the bone update (`Bones`), and post-Customize+ transforms are read back in `Drawn`.
Shared machinery lives in sibling pages: [core.md](core.md) (frames, hooks, `Presence`, `Scene`, `SoundEngine`, `OwnObjects`, `Background`), [pairs.md](pairs.md) (sync and `RemotePlayer`), [windows.md](windows.md) (window chrome and handles), [body.md](body.md) (skeletons, skins, `MeasuredBodies`, `PosedBones`), [props-and-phone.md](props-and-phone.md) (`PropModels`, `StandIns`, `StandInLooks`, phone), [people.md](people.md) (hands, grabs, crouches, leans, actors), and [classes.md](classes.md) (full class index).

```mermaid
flowchart TD
    Edge["Edges: DpsFrame, DpsWindow, ClimaxHearts, Consents, DpsSync"]
    Session["Links & Alignment: DpsSession, PosedDps, DpsLinks, LineUps"]
    Pose["Posing: DpsBender, Shafts, Oral, HandDps, Tits, OpenHoles"]
    React["Body & Audio: Jiggles, Reactions, Bellies, Voices, Plaps, DpsSounds"]
    Climax["Climaxes: Climaxes, Sequence, TimelineRecorder"]
    Fluids["Fluids: Shots, KeptFluid, Flood, Drips, Strings, Jets, Drool"]
    Toys["Toys: Toybox, ToyPosing, ToyRemote, ToysOnBodies, OwnToys"]
    Body["Body Layer: SkinCloud, MeasuredBodies, PosedBones"]
    Props["Stand-ins & Audio: PropModels, StandInLooks, SoundEngine"]
    Wire["Sync & Hardware: Plugin (StateTable.cs), RemotePlayer, ToyLink"]

    Edge --> Session
    Edge --> Climax
    Edge --> Toys
    Session --> Pose
    Pose --> React
    Pose --> Body
    Climax --> Fluids
    Climax --> React
    Fluids --> Props
    Toys --> Pose
    Toys --> Props
    Toys --> Wire
    Edge --> Wire
```

---

## 1. Sessions, Links, Consent, and 18+ Gating

This group decides who is linked to whom, enforces per-pair consent and 18+ visibility, and publishes the active link list into `Scene.Dps`.

| Class | File | Owns |
|---|---|---|
| `DpsLink`, `DpsLinks` | `source/DpsLinks.cs` | Active `(From, On, Which, Anal)` links on `Scene.Dps` (`0` pussy, `1` anus, `2` mouth, `3` left hand, `4` right hand, `5` tits). |
| `DpsSession`, `PosedDps`, `DpsSide`, `DpsActors`, `DpsHole`, `DpsSpots` | `source/Dps.cs` | Live sessions, GPose and Actor Control links, per-pair received link state, actor names, and hole data helpers. |
| `DpsFrame`, `DpsCommands` | `source/Dps.cs`, `source/DpsLive.cs` | Per-frame link reconciliation (`UpdateDps`), slash commands, live IPC DPS asks, and stopping active links. |
| `DpsSync` | `source/DpsSync.cs` | Wire encoding and decoding for DPS links, holes, accepts, waits, denials, and occupied notices. |
| `Consents` | `source/ConsentRules.cs`, `source/ConsentPrompt.cs`, `source/DpsLive.cs` | Queued consent prompts, one-time grants across brief reconnects, denial cooldowns, and shot refusal sets. |
| `AdultOptions` | `source/AdultOptions.cs` | Visibility rule (`AdultShown`) for 18+ controls and implicit denial when hidden. |

**Data flow.** A UI click, slash command, or incoming pair message enters `DpsSession` during `UiOn`. Remote requests targeting the local player go through `Consents.ConsentPrompt`, which queues one prompt at a time and records `Once` (scoped to `(Uid, Spot, Bottom)`), `Always` (on `SyncPair` or `AutoPairPref`), or `Deny`. Accepted live and posed links are published whole into `Scene.Dps`. Outgoing state is written by `Plugin` (`source/StateTable.cs`) through `DpsSync`.

**Lifetime.** All objects are constructed in `Plugin.cs`. Each `UiOn` frame, `DpsFrame.UpdateDps` reconciles links and updates `Scene.Dps`, while `Consents.UpdateShotRefused` refreshes who refuses shots. On logout, disable, or Stop All (`Unload.cs`), `Consents` clears one-time grants and closes toasts, and `DpsSession` drops active links.

**Guards and failure modes.** `LalaGuard` and `DrawnLalafell` block every 18+ link on Lalafell characters. `PassedOut.Is` and `PassedOut.Me` block links on passed-out characters. `ConsentTurn` delays button arming so a click meant for one prompt cannot answer the next, and rotates unanswered prompts when others wait.

**Test suites.** `AdultOptions`, `StopAll`, `Structure`, `Contracts`.

---

## 2. Spots, Alignment, Speeds, Rates, and Presets

This group resolves hole positions on bodies, aligns partners, coordinates shared animation speed, draws the DPS configuration UI, and saves or resets DPS settings as named presets.

| Class | File | Owns |
|---|---|---|
| `HoleSpots` | `source/HoleSpots.cs` | World-space hole entry, midpoint, and interior vectors (`World`) and per-actor spot lookup (`For`). |
| `SpotDefaults` | `source/SpotDefaults.cs` | Default hole offsets, bone names, and interior targets before user picking. |
| `MeasuredSpots` | `source/MeasuredSpots.cs` | Skin-measured opening and canal fallbacks for spots left at defaults. |
| `SpotShifts` | `source/SpotShifts.cs` | Offset between rest-measured spots and live posed bones for alignment. |
| `HolePreset`, `HolePresets` | `source/HolePresets.cs` | Saved three-spot hole sets and their picker UI. |
| `DpsPick` | `source/DpsPick.cs` | Interactive mouse picking of hole entry points on `SkinCloud` vertices. |
| `DpsSpeeds` | `source/DpsSpeed.cs` | Shared group animation speed sync (`dsp`, `dsq`) and playback rate restore. |
| `DpsRates` | `source/DpsRates.cs` | Hand and oral stroke rate overrides and sync (`rk`, `rw`). |
| `LineUps` | `source/LineUp.cs` | Pre-DPS partner world alignment through SimpleHeels offsets and animation restart sync. |
| `SceneAligns` | `source/SceneAlign.cs` | Direct actor placement and alignment for GPose and local actors. |
| `DpsProfiles`, `DpsWindow`, `DpsConfigWindow`, `HoleSeeThrough` | `source/DpsWindows.cs` | GPose/actor profile switcher, main DPS window, Configure Holes window, and character fade while configuring. |
| `DpsPanel`, `DpsButtons` | `source/DpsPanel.cs` | Right-now controls, depth marks, and DPS action buttons. |
| `DpsDropdowns`, `DpsPages`, `OptionsWindow` | `source/OptionsWindow.cs`, `source/DpsSearch.cs` | Collapsible DPS setting sections, page routing, and DPS settings search (`DpsSearch.cs` is part of `OptionsWindow`). |
| `DpsPresets`, `DpsPreset`, `DpsPresetPair` | `source/DpsPresets.cs` | Reflection-based serialization of `DpsPreset.DpsPresetFields`, active `CagesOn` IDs, and GPose pair links. |
| `DpsReset` | `source/DpsReset.cs` | Per-control and per-section reset reflection (`DpsSectionResets`). |
| `DpsDevWindow`, `DpsDevFluids` | `source/DpsDev.cs` | Developer test window for faces, drips, floods, strings, jets, and fluid aim sliders. |
| `DpsRecording` | `source/DpsRecording.cs` | Frame-by-frame diagnostic recording for DPS bending. |

**Data flow.** `HoleSpots.World` transforms a `DpsHole` from pelvis, chest, or head bone space into world coordinates for `DpsBender`, `Oral`, `ToyPosing`, and fluids. `DpsSpeeds` computes one group speed from synced `dsp`/`dsq` words during `UiOn` and restores the game's rate on `UiTurnOff`. `DpsPresets.Save` serializes `DpsPreset.DpsPresetFields` from `Settings`; loading restores each field (or its default via `DpsReset.ResetPut`) and matches GPose pairs by actor name.

**Lifetime.** Constructed in `Plugin.cs`. Each `Bones` frame, `LineUps.Render` and `SceneAligns.Render` measure unposed alignment before plugin bone writes. Each `UiOn` frame, `DpsPick`, `DpsSpeeds`, `DpsRates`, `LineUps.Update`, and `SceneAligns.Update` run.

**Guards and failure modes.** `DpsReset` prefixes local-only fields with `"M:"` so resetting an actor's profile never overwrites personal hearing distances or global toggles. `DpsPresets` omits body-specific picked spots so presets remain portable across characters. `HoleSeeThrough.Off` restores character alpha whenever Configure Holes closes or switches target.

**Test suites.** `LineUps`, `Contracts`, `Structure`.

---

## 3. Shafts, Bending, Softness, Knots, and Holes

This group measures penis chains, simulates softness and ball physics, bends live shafts and the test prop into target spots, models knots, and opens holes around penetrating shafts.

| Class | File | Owns |
|---|---|---|
| `PenisModes` | `source/PenisMode.cs` | Erect, flaccid, or absent shaft detection and mode sync (`pm`). |
| `PenisMeasure` | `source/PenisMeasure.cs` | Background model reading of shaft radius and visibility (`PenisShown`) via `Background`. |
| `ShaftBones` | `source/ShaftBones.cs` | Erect/flaccid bone lists and per-skeleton chain lookup (`DpsChain`) cached on `Rig`. |
| `Shafts` | `source/PenisSoft.cs`, `source/PenisSoftEve.cs`, `source/SoftLog.cs` | Arousal, softness/firming state, ball swing/droop, Eve-body shaft fitting, sync (`pb`, `pp`, `ps`, `pd`, `pst`), and `/slappy soft log`. |
| `ShaftWear` | `source/PenisSoftEve.cs` | Cached per-actor flags for worn Eve shafts and belly bulge bones from `SkinCloud`. |
| `SoftProfile`, `SoftSpacing` | `source/SoftSpacing.cs` | Customize+ shaft bone spacing readout and pre/post-draw offset transfer. |
| `ShaftTips` | `source/TipSync.cs` | Per-shaft tip offsets (`tp`) and Customize+ tip-delta correction. |
| `MeasuredTips` | `source/MeasuredTips.cs` | Skin-measured tip positions for shafts whose tip settings are left at default. |
| `ShaftOpening` | `source/Climax.cs` | World-space tip position and shot direction (`PenisTipWorld`, `ShotTip`). |
| `ShaftTipPick` | `source/PenisTipPick.cs` | Interactive mouse picking of the shaft tip on `SkinCloud`. |
| `DpsBender`, `ShaftNotes` | `source/DpsBend.cs` | Live shaft bending into holes, mouths, and cleavage; forwards depth and impacts to `Jiggles`, `OpenHoles`, and `OpenMouths`. |
| `ShaftPath`, `ShaftRoute` | `source/ShaftPath.cs` | Shared path-following and interior compression math (`DpsPastStop`, `DpsSmallest`). |
| `ShaftAfter` | `source/ShaftAfter.cs` | Post-draw Customize+ joint change learning so bending lands where bones actually draw. |
| `ShaftsDrawn` | `source/ShaftsDrawn.cs` | Post-draw stretch and bone-offset measurement for soft shafts and hand grips. |
| `PatHands` | `source/PenisPat.cs` | Flaccid-penis tapping hand placement and pat kick input. |
| `TestToy`, `PropShaft` | `source/DpsProp.cs` | Local-only stand-in shaft (slot `2`) bent into holes or held in hands. |
| `Knots`, `KnotRows` | `source/Knot.cs` | Knot hold/pop state along the shaft (`kn`) and its UI controls. |
| `OpenHoles` | `source/HoleOpen.cs` | Pussy, anus, and clit bone deformation from penetrating depth and girth. |
| `HoleFits` | `source/HoleFit.cs` | Skin-based fit factors for hole opening. |

**Data flow.** During `Bones`, `Shafts.ApplyPenisSoft` updates arousal from `Holds`, `Scene.Dps`, `Scene.Strokes`, and buzzing toys, then poses soft chains and balls. Next, `DpsBender.Apply` builds a `ShaftRoute` through `HoleSpots.World`, compresses segments past the interior stop, writes the shaft bones, and reports depth and thrust to `ShaftNotes`. `TestToy.Apply` runs the same bend on stand-in slot `2`. Later in `Bones`, `OpenHoles` scales hole bones, `Shafts.ShaftsLeft` records scales as left, and `Shafts.SoftSpacingTakeOff` removes spacing edits as the final `Bones` step. After the game draws, `Drawn` runs `SoftSpacingAsDrawn`, `RecordShaftsDrawn`, and `ShaftsAsDrawn` to capture Customize+ changes for the next frame.

**Lifetime.** Constructed in `Plugin.cs`. `Shafts` keeps the local player's `SoftState` across zone changes while clearing other actors' states on territory change. `PenisMeasure` reads outfit models in the background and publishes finished measurements during `UiFirst` (`tidy skins`).

**Guards and failure modes.** `SoftSpacing` runs only when `!renderOrder.CustomizeBeforeUs` and the `soft spacing off` step is not resting after errors. `Shafts` skips actors with `PenisNone` or beyond camera distance, bounds its state map without evicting the local player or pairs, and snaps a shaft hard (`HardAtOnce`) when entering a hole DPS.

**Test suites.** `DpsBend`, `ShaftsDrawn`, `SoftSpacing`, `FrameSteps`, `Skeleton`.

---

## 4. Hand DPS, Resting Hands, and Oral

This group drives stroking and fingering hand motions, idle resting hands during DPS, oral bobbing and licking poses, mouth/throat opening, tongue rigging, and mouth audio.

| Class | File | Owns |
|---|---|---|
| `HandDps`, `DpsFingers`, `ShaftCurve` | `source/HandDps.cs` | Handjob stroking and pussy/anus fingering (`DpsLeftHand`, `DpsRightHand`), fingering detection, and shaft curve sampling. |
| `HandStroke` | `source/OptionsWindow.cs` | Saved per-hand stroke, fingering, and tapping parameters on `Settings.HandStrokes`. |
| `HandDpsEdit` | `source/HandDpsEdit.cs` | Foreground handle gizmos (`DrawDpsHandGizmos`) for tuning hand DPS placement. |
| `StrokeFollow` | `source/StrokeFollow.cs` | Live shaft grip targets for stroking hands, climax shaft lifting, and post-climax grip follow. |
| `RestingHands` | `source/DpsRestHands.cs` | Places idle free hands onto the partner's body during DPS. |
| `Oral`, `OralPace`, `OralTrace` | `source/Oral.cs` | Head bobbing and pussy/anus licking poses, kneeling reach, and debug traces for `HeadWatch`. |
| `OralLink`, `Mouths` | `source/SceneFacts.cs` | Active oral links published on `Scene.Mouths`. |
| `OpenMouths` | `source/MouthFace.cs` | Jaw opening, lip stretch, and throat bulge from shaft depth. |
| `MouthSounds` | `source/MouthSounds.cs` | Suck, gag, and lick audio triggers and `Tally` accounting. |
| `TongueRig` | `source/TongueRig.cs` | Procedural tongue extension and licking motion on `j_f_bero_*` bones. |

**Data flow.** During `UiOn`, `HandDps.UpdateHandDps` creates and updates `HandHold` grips in `Holds` ([people.md](people.md)), publishes `Scene.Strokes`, and feeds `OwnToys.ToyStrokeNote`. `Oral.UpdateOral` publishes `Scene.Mouths`. During `Bones`, `Oral.Apply` runs inside `kiss: pose` before `DpsBender.Apply` so the shaft bends to the moved mouth; `OpenMouths.Apply` runs in `mouth` after faces. `Jiggles.Note` invokes `MouthSounds.Stroke` on mouth stroke reversals, which plays audio via `Sounds` and notifies `Faces.Impact` and `Voices.Impact`.

**Lifetime.** Constructed in `Plugin.cs`. Each frame `Oral`, `StrokeFollow`, `OpenMouths`, and `TongueRig` step in `Bones`, while `HandDps`, `RestingHands`, `MouthSounds`, and `HandDpsEdit` step in `UiOn`. Ending a link releases its hand holds through `HandHold.LetGo`.

**Guards and failure modes.** `Oral` defers when `Kissing.InPose` owns the actor or the target is out of kneeling reach. `OpenMouths` and `TongueRig` guard against missing facial bones and Lalafell actors. `MouthSounds` skips `Tally` and giver moans when the penetrating shaft is a stand-in (`ToyPosing.IsStandIn`).

**Test suites.** `HandDps`, `DpsBend`, `Sound`, `Skeleton`.

---

## 5. Voices, Moans, Plaps, and DPS Sounds

This group triggers spatialized 3D audio for moans, impact plaps, stroke/finger/titjob/squelch/throb/heartbeat sounds, and mouth sounds, routing playback through `Sounds` and `SoundEngine` ([core.md](core.md)).

| Class | File | Owns |
|---|---|---|
| `Voices` | `source/Voices.cs` | Voice bank catalog, gender/voice selection, wire sync (`mn`), and impact/climax triggers. |
| `MoanVoice` | `source/MoanVoice.cs` | Per-actor arousal/energy cadence model choosing moan timing and intensity. |
| `VoiceTakes` | `source/VoiceTakes.cs` | Embedded `.ogg` voice take counting and background preloading (`Ready`). |
| `Moaning` | `source/Moaning.cs` | Per-frame `UiOn` step polling active DPS, toys, and climaxes to schedule moans. |
| `Plaps` | `source/Plaps.cs` | Impact sound families, wire sync (`pl`), room-echo lookup (`Echo`), and non-repeating playback. |
| `DpsSounds` | `source/DpsSounds.cs` | Stroke, finger, titjob, wet-hole squelch, climax throb, and local-only heartbeat audio. |
| `RecordedSounds` | `source/RecordedSounds.cs` | Background loading and slicing of multi-take `dps_*.ogg` + `dps_*.txt` resources. |
| `DpsSoundRows` | `source/DpsSoundRows.cs` | UI rows for toggling, scaling, testing, and resetting DPS sounds and voices. |

**Data flow.** `Jiggles.Note` triggers `Plaps.Play` and `Voices.Impact` on thrust reversals, and `ToysOnBodies` triggers `Voices.Impact` on toy surges. `DpsSounds` tracks reversals in `Bones` and plays stroke, squelch, and throb clips via `RecordedSounds` and `Sounds`. `Moaning.Update` runs in `UiOn` (`moans`) to sustain ongoing moaning. Pair sound choices arrive via `mn`, `pl`, and `mo`, while volume and distance limits always come from the local player's settings.

**Lifetime.** Constructed in `Plugin.cs`. `SoundClips` and `RecordedSounds` decode embedded `.wav`/`.ogg` assets on background workers (`ReadAgain`) on first use and cache mono PCM arrays. `VoiceTakes.Ready` preloads a family when its dropdown is drawn so preview clicks play immediately.

**Guards and failure modes.** Hearing distances (`*Far`) are strictly local, never synced, and excluded from `DpsPreset`. `PairSounds` ([core.md](core.md)) gates remote audio per pair. `Plaps` and `DpsSounds` return quietly while background clip reads are still pending or if a family has no embedded takes.

**Test suites.** `Sound`, `Contracts`.

---

## 6. Climaxes, Hearts, Timeline, and Sequences

This group runs giver, receiver, solo, and shared climaxes, draws the floating heart HUD, handles IPC heart requests, and records or replays multi-stage animation sequences.

| Class | File | Owns |
|---|---|---|
| `Climaxes` | `source/Climax.cs`, `source/ReceiverClimax.cs`, `source/SoloClimax.cs` | Giver throb schedules, receiver wave spasms, solo buildup, climax shaft posing, and sync (`cx`, `cl`, `cla`, `cgr`, `ssq`, `rc`). |
| `ClimaxTimes` | `source/ClimaxTimes.cs` | Shared timing constants and wave envelope math (`ReceiverWave`). |
| `SharedClimax` | `source/SharedClimax.cs` | Tracks whose climax a shared sequence belongs to and manages the post-climax heart cooldown. |
| `ClimaxHearts`, `HeartArt` | `source/ClimaxHeart.cs`, `source/HeartRequests.cs` | Floating heart HUD, embedded heart textures, clean-up sync (`cc`), IPC button queries (`Ask`, `QueuePress`), and partner heart requests (`HeartRequests.cs` is part of `ClimaxHearts`). |
| `Sequence` | `source/TimelineSequence.cs` | Timed multi-stage climax sequences (`ssq`), joinable partner windows, and animation-sync handoff. |
| `TimelineRecorder`, `TimelineRecording`, `TimelinePin` | `source/TimelineRec.cs` | Recording and replaying animation hip/depth curves and named frame pins. |
| `ClimaxCapture` | `source/ClimaxCapture.cs` | Capturing active face/pose snapshots during a climax. |

**Data flow.** Clicking the heart, running `/slappy dps climax` or `/slappy cum`, pressing a keybind, or sending an IPC press starts a climax on `Climaxes` (or delegates to `GrabTits.GrabTitsClimax` / `Tits.TitsComeLater` when between breasts). `Climaxes` advances waves and shaft poses in `Bones` (`climax pose`), emits shots in `Shots`, triggers `Jets.FluidsOnClimax` or `ActorFluidsOnClimax`, notifies `Shafts.PenisCame`, fills holes for `Bellies` and `Drips`, and schedules post-climax tip drips on `Strings`. `ClimaxHearts.UpdateClimax` runs in `UiOn` (`climax`) to draw the HUD and execute queued IPC presses.

**Lifetime.** Constructed in `Plugin.cs`. `TimelineRecorder`, `Climaxes`, and `ClimaxCapture` step in `Bones`; `ClimaxHearts`, `Sequence`, and `Climaxes.UpdateSoloSeq` step in `UiOn`. Stop All and logout clear active climaxes, pending IPC presses, and running sequences.

**Guards and failure modes.** `HeartCumBusy` prevents overlapping climaxes from restarting an in-progress wave. Outside GPose, `HeartGposeActor` redirects heart actions to an Actor Control character (`Actors.Controlled` in `source/Actors.cs`) without syncing personal climax state. `ClimaxHearts.HeartCan` masks queued IPC presses against currently valid actions before running them.

**Test suites.** `OwnClimax`, `StopAll`, `FrameSteps`.

---

## 7. Fluids and Drool

All liquids render on stand-in models via `PropModels` and `StandInLooks` ([props-and-phone.md](props-and-phone.md)), using dedicated slots reserved in `FluidSlots` (`7` drip, `8–9` local shots, `20–25` kept fluid, `34–36` flood, `37` string drip, `38` pull-out rope, `39–44` remote shots, `45` squirt, `46` milk, `47` drool).

| Class | File | Owns |
|---|---|---|
| `FluidSlots` | `source/FluidSlots.cs` | Reserved stand-in slot IDs for every liquid (`Lying`, `Any`). |
| `FluidTypes`, `CumStyle` | `source/CumStyle.cs` | Liquid model-type predicates (`CumType`, `CumBigType`) and per-actor cum style record. |
| `FluidLooks`, `LiveLook` | `source/CumStyle.cs`, `source/CumLooks.cs` | Look keys (`cs`, `csp`) and dynamic stand-in slot allocation for active looks. |
| `Shots`, `ShotPiece`, `CumStrand`, `StrandPoint` | `source/Shots.cs`, `source/CumStrands.cs` | Ballistic blob and rope simulation, emission, and handoff into `KeptFluid`. |
| `ShotHits` | `source/ShotHits.cs` | Skin and floor collision queries (`SkinSpotNow`) for flying shots and strands. |
| `CumAim` | `source/CumAim.cs` | Interactive shot aiming, aimed shaft posing, and sync (`cla`). |
| `CumEyes` | `source/CumEyes.cs` | Eyelid closing when fluid lands near an actor's eyes. |
| `CumGroup` | `source/CumGroup.cs` | Group shot target selection and sync (`cgr`, legacy `cg`). |
| `KeptFluid` | `source/CumKeep.cs` | Persistent cum lifecycle, cleanup queues, and floor sweeping integration. |
| `KeptStore` | `source/KeptStore.cs` | Bounded storage of kept blobs and strands grouped by body owner or floor cell. |
| `KeptOwners` | `source/KeptOwners.cs` | Stable owner IDs mapping bodies across redraws and `UpdateKeptOwners` lookups. |
| `KeptDrawing` | `source/KeptDrawing.cs` | Stand-in allocation, outfit-change re-anchoring, and bone placement for kept cum. |
| `KeptFluidSync`, `KeptSyncBytes` | `source/CumKeepSync.cs` | Paged binary serialization and sync of kept body cum (`kcv`, `kcp`, `kcr`). |
| `Flood` | `source/CumFlood.cs` | Push-out flood streams and pool (`fd`). |
| `Drips` | `source/DripTest.cs` | Filled-hole dripping (`hd`) and dev drip tests. |
| `Puddles`, `DripPool` | `source/DripPuddle.cs` | Growing floor puddles under dripping holes and sync (`pdl`). |
| `PullOutRope` | `source/CumPullOut.cs` | Trailing strand formed when a shaft pulls out of a filled hole. |
| `Strings`, `StringPhysics` | `source/StringDrip.cs` | Hanging Verlet strings from holes or shaft tips that snap into puddles. |
| `Sweeps` | `source/SweepCum.cs` | Detects `/sweep` emotes to clear floor cum and puddles nearby. |
| `SweptSpots` | `source/SweptSpots.cs` | Remembers recently swept floor locations so remote puddles do not reappear immediately. |
| `FluidClean` | `source/FluidClean.cs` | Single cleanup entry point (`CleanFluids`) notifying every liquid owner. |
| `Jets` | `source/FluidTest.cs`, `source/FluidActors.cs`, `source/FluidSync.cs` | Squirting and lactation streams/drops (`lq`), GPose/actor auto-drips, and hand-milking flow. |
| `FluidPick` | `source/FluidPick.cs` | Interactive skin-spot picking for squirt and milk origins. |
| `Drool`, `DroolPicking` | `source/Drool.cs`, `source/DroolPick.cs` | Saliva film strand and drop simulation (slot `47`), face hooks, and picking bridge. |
| `DroolMesh` | `source/DroolMesh.cs` | Lip and tongue triangle extraction and rest-to-live vertex rebinding. |

**Data flow.** A climax, hand milking (`MilkKey`), push-out button (`Flood.FloodStart`), pull-out (`PullOutRope`), or active face (`Drool.OnFace`) starts a simulation. During `Bones`, each liquid resolves world origins from `ShaftOpening`, `HoleSpots`, `FluidPick.FluidSpotNow`, or `DroolMesh.DroolVertex`, steps its physics, asks `PropModels.StandInFor` for its stand-in, and writes bone transforms via `PutShotBone` and `PutTubeBone`. Settled hits move from `Shots` into `KeptFluid` (`KeptStore`) and sync to pairs via `KeptFluidSync`; remote cleanups arrive through `ClimaxHearts.ReceiveCleanSync` (`cc`).

**Lifetime.** Constructed in `Plugin.cs`. `FluidLooks` keeps local live slots ready and assigns or reclaims remote live slots as looks appear and finish. `FluidClean.CleanFluids` is called on Clean Up, pair cleanup, disable, and logout so no liquid outlives a reset.

**Guards and failure modes.** `TouchRules.ShotRefusals` prevents shots from landing on pairs whose 18+ fluids are off for the shooter. Remote jets and drool are distance-culled, and `Drool` skips the local player in first person and resets active strands on teleports or redraws so strands never stretch across the scene. `Strings.MakeRoom` caps active string stand-ins, keeping local and nearest actors.

**Test suites.** `Fluids`, `FrameSteps`, `StopAll`, `Contracts`.

---

## 8. Breasts, Jiggle, Reactions, and Belly

This group simulates soft-tissue jiggle, whole-body impact recoil, belly swelling, titjob posing, two-handed breast fondling, and manual milking.

| Class | File | Owns |
|---|---|---|
| `Jiggles` | `source/Jiggle.cs`, `source/BellyBone.cs` | Spring-damper jiggle for breasts, butt, thighs, and belly (`nf_bulge_a` via `BellyByBone` or `j_sebo_a` scale), plus thrust impact detection (`Note`). |
| `Reactions` | `source/React.cs` | Pelvis, spine, neck, and head recoil springs (`ReactImpact`, `ReactOne`) and hung-skeleton carry (`MoveHungSkeletons`). |
| `Bellies` | `source/BellyFill.cs` | Anal climax fill accumulation, slow drain, easing, and sync (`bf`). |
| `JiggleSync` | `source/Jiggle.cs`, `source/React.cs` | Combined body-style wire sync (`jg`, `jgd`, `jgs`, `jgr`, `mo`, `ho`, `hg`, `bf`, `tj`). |
| `Tits`, `BreastShape` | `source/Tits.cs` | Titjob (`DpsTits`) torso bob, auto-crouch, grab-system hand placement, cleavage skin measurement, and multi-partner lead tracking. |
| `TitsData` | `source/TitsData.cs` | Reference pose rotations and cleavage offsets for titjobs. |
| `GrabTits`, `GrabbedBreasts` | `source/GrabTits.cs` | Two-handed breast fondling modes, wire sync (`gt`), active breast-grab snapshots, and partner climax triggers. |
| `MilkKey` | `source/MilkKey.cs` | Hold-to-milk keybind on grabbed breasts, extra grab squeeze pulse, sync (`mk`), and `Jets.MilkByHand` calls. |

**Data flow.** During `Bones`, `Tits.ApplyTits` runs before `DpsBender` so shafts bend into the moving cleavage; `Bellies.ApplyBellyFill` feeds `Jiggles.JiggleFill`; then `Jiggles.ApplyJiggle` drains `slapsFelt`, steps `Reactions.ReactOne`, integrates soft-part and belly springs, and records written bones into `Body.Jiggled` and `HandBody.Jiggled` so frozen poses do not drift. During `UiOn`, `tits hands` runs `Tits.UpdateTitsHands`, `GrabTits.UpdateGrabTitsEveryone`, and `MilkKey.UpdateMilkKey`, driving `Holds` and `Springs` ([people.md](people.md)).

**Lifetime.** Constructed in `Plugin.cs`. `Jiggles` keeps per-actor runs briefly after activity stops so springs settle smoothly, and clears thrust trackers when no strokes are active. `GrabTits` stops automatically when Touch consent is revoked, a hand leaves, or a participant passes out.

**Guards and failure modes.** Off-screen or distant actors have pending jiggle shoves cleared so impulses do not pile up and snap when returning to view. `Jiggles.BulgeBoneWorn` verifies during skin load that worn clothes follow `nf_bulge_a` before using it. `MilkKey.ApplyMilkHands` requires `MilkOnFor` on the target and, for remote hands, `remote.Consent.DpsOkNow`.

**Test suites.** `DpsBend`, `Fluids`, `Skeleton`, `FrameSteps`.

---

## 9. Toys, Toy Remote, and Real Hardware

Three subsystems share body reactions and local hardware output: `Toybox` (in-hand 3D toys), `ToyRemote` (partner-controlled wearable toys), and `OwnToys` / `ToyLink` (local Intiface Central / Buttplug.io hardware).

| Class | File | Owns |
|---|---|---|
| `ToyKinds` | `source/ToyKinds.cs` | Toy catalog (`toy1`..`toy6`), look keys, slot helpers (`56–57`), and stroke pattern names. |
| `ToyMaths` | `source/ToyMaths.cs` | Silicone bend spring (`ToyBend`), penetration arc (`ArcToyInto`), sleeve placement, and stroke curves (`ToyStroke`). |
| `Toybox`, `ToyHeld`, `ToySent` | `source/ToyBox.cs` | Held toys per hand, target discovery, pair toy consent (`tya`, `tyk`), glide smoothing, and wire sync (`tyb`, `tyw`). |
| `ToyPosing` | `source/ToyPosing.cs` | Arm and finger posing (`PoseToyArm`, `ToyWrapFingers`), stand-in slots `56–57`, spot bending, sleeve expansion, and nested `Wand` proximity reactions. |
| `ToyboxWindow`, `ToyPanel` | `source/ToyWindow.cs` | Toy selection, the button that opens the toy remote, dual-color picker, motion settings, and foreground hand/elbow gizmos (`DrawToyGizmos`). |
| `ToyRemote`, `RemoteToyGear`, `RemoteToySide`, `ToySource`, `ToyRun`, `ToyRemoteSync` | `source/RemoteToy.cs` | Wearable toy gear, remote sessions, pattern evaluation, automatic self-hand placement, background worn-item bone reads, and sync (`rtg`, `rtp`, `rts`, `rtr`, `rtk`, `rtn`). |
| `RemoteToyModels` | `source/RemoteToyModels.cs` | Stand-in slots `50–53`, look keys (`rvibe`, `rplug`, `rring`, `rclamps`), and bone placement helpers. |
| `ToysOnBodies` | `source/RemoteToyProps.cs` | Placing remote toys (`PlaceVibrator`, `PlacePlugToy`, `PlaceRingToy`, `PlaceClampsToy`), shaking worn items (`ShakeOwnItem`), buzz audio (`VibeSound`), and body reactions (`ToyReact`). |
| `RemoteToyWindow` | `source/RemoteToyWindow.cs` | Remote and My Toys tabs, consent prompts, and `/slappy remote` command. |
| `OwnToys`, `ToySettings`, `ToyInput`, `ToyHit` | `source/Toys.cs` | Local-only aggregation of impacts, depth, strokes, slaps, wand, and remote levels; panic stop; Toys settings tab. |
| `ToysFrame` | `source/ToysFrame.cs` | `UiFirst` step feeding stop-key state, remote level, and wand levels into `OwnToys.Tick`. |
| `ToyLink`, `ToyRoute` | `source/ToyLink.cs` | Background Buttplug WebSocket loop (`Loop`), motor discovery, per-device routing, and stop-all on close. |
| `ToyMixer`, `ToyChannel`, `ToyStroke`, `ToyGate` | `source/ToyMixer.cs` | Thread-safe level/pulse mixer, stale-game watchdog, rolling stroke normalization, and send-rate gating. |

**Data flow.** `Toybox.UpdateToybox` prepares `toyboxNow` and `toyTargetsNow` in `UiOn`; `ToyPosing.ApplyToybox` poses arms, fingers, and slots `56–57` in `Bones` and feeds `Jiggles`, `OpenHoles`, `OpenMouths`, and `ToysOnBodies.React`. `ToyRemote.UpdateRemoteToys` evaluates active patterns in `UiOn` and publishes a `ToyRun[]` snapshot read via `ReadRuns` during `Bones` (`PoseToys`, `PoseClamps`, `RecordClamps`). `Jiggles`, `SlapImpacts`, `Tits`, `HandDps`, `ToyRemote`, and `ToyPosing` feed local events into `OwnToys`; `ToysFrame.Update` (`UiFirst`) passes them to `ToyLink`, whose `Background` loop drives Intiface Central over WebSocket.

**Lifetime.** Constructed in `Plugin.cs`. `ToyLink` starts when `Enabled && ToysOn` and moves to `toyLinksClosing` to stop devices cleanly when turned off or re-addressed; `OwnToys.ShutdownToys` waits briefly on unload so connected devices receive stop commands. `Toybox.TurnOff` puts held toys away and clears one-time toy consent.

**Guards and failure modes.** `OwnToys` filters every input to `OwnToys.ToySelf()` (in GPose, only the player's own GPose copy) and sends nothing over sync. `ToyMixer` drops output to zero if the game goes silent. `ToyLink` bounds every Buttplug await, never throws back to the game's thread, and stops position motors cleanly before switching modes. `ToysOnBodies` isolates per-toy exceptions with `Retries` and creates new stand-ins one at a time so Penumbra does not cross-load models.

**Test suites.** `ToysOnBodies`, `ToyStrokes`, `StopAll`, `Structure`.

---

## 10. Frame Ordering Constraints

All eight frame step lists (`Tick`, `Bones`, `Drawn`, `UiFirst`, `UiTurnOff`, `UiOff`, `UiOn`, `UiLast`) run on the game's thread; [core.md](core.md) explains the lists and `tests/FrameSteps/order.txt` holds the full order. Only `ToyLink.Loop`, `SoundEngine`, `SoundClips`, `RecordedSounds`, `PenisMeasure`, `ToyRemote.ReadItemBones`, and `FilesAhead` run off the game's thread. Within this area, these orderings are load-bearing:

1. `lineup: bodies` precedes every posing step so `LineUps` and `SceneAligns` measure unposed skeletons.
2. `soft` (`Shafts.ApplyPenisSoft`, `CumAim`) precedes `hands` so hand grips land on the hanging or aimed shaft.
3. `kiss: pose` (`Oral.Apply`, `Tits.ApplyTits`) precedes `dps: pose` (`DpsBender.Apply`) so shafts bend into the moved mouth or cleavage.
4. `dps: pose`, `dps prop`, `remote toys: pose`, and `toybox: pose` precede `belly` and `jiggle` because all four feed depth and impacts into `Jiggles.Note`.
5. `jiggle` precedes `remote clamps` (`ToysOnBodies.PoseClamps`) so clamps sit on bounced nipples, and precedes `climax pose`, `mouth`, and `holes`.
6. `faces`, `mouth`, and `holes` precede all liquid steps (`drip test` through `cum eyes`) so fluids emit from posed openings and faces.
7. `fluid spots` (`Jets.FluidRecordPre`), `clamp spots`, `shafts as left`, and finally `soft spacing off` close `Bones` so every consumer sees the same bones before Customize+ runs; `Drawn` then reads back `soft spacing as drawn`, `shafts as drawn`, and `shaft lengths as drawn`.
8. `toys` (`ToysFrame.Update`) sits in `UiFirst` so the stop key still panics hardware when the plugin is turned off; `restore DPS speed` sits in `UiTurnOff`.

---

## 11. Wire Words

`Plugin` (`source/StateTable.cs`) assembles outgoing state from the writers below and dispatches incoming keys to `RemotePlayer` ([pairs.md](pairs.md)). Every 18+ writer checks `SelfLalafell` and omits its payload on Lalafell characters.

| Keys | Owner | File | Payload Summary |
|---|---|---|---|
| `dph`, `dps2`, `dp`, `dpm`, `dpa`, `dpn`, `dpk`, `dpw`, `dpt` | `DpsSync` | `source/DpsSync.cs` | Hole spots, start nudges, active links, anal flags, denials, accepts, waits, and occupied notices. |
| `dsp`, `dsq`, `rk`, `rw` | `DpsSpeeds`, `DpsRates` | `source/DpsSpeed.cs`, `source/DpsRates.cs` | Shared group animation speed, speed requests, and hand/oral stroke rates. |
| `pm`, `pb`, `pp`, `ps`, `pd`, `pst`, `tp`, `kn` | `PenisModes`, `Shafts`, `ShaftTips`, `Knots` | `source/PenisMode.cs`, `source/PenisSoft.cs`, `source/TipSync.cs`, `source/Knot.cs` | Penis mode, ball/penis physics, softness state and transfer, tip offsets, and knot parameters. |
| `jg`, `jgd`, `jgs`, `jgr`, `mo`, `ho`, `hg`, `bf`, `tj` | `JiggleSync`, `Bellies` | `source/Jiggle.cs`, `source/React.cs`, `source/BellyFill.cs` | Jiggle strengths/styles, belly depth/fill, body recoil, mouth/oral/BJ audio, hole open/gape, and titjob tuning. |
| `mn`, `pl` | `Voices`, `Plaps` | `source/Voices.cs`, `source/Plaps.cs` | Moan voice bank/volume/rate and plap sound family/boost/echo. |
| `cx`, `cl`, `cla`, `cgr` (`cg`), `ssq`, `rc`, `cc` | `Climaxes`, `ClimaxHearts` | `source/Climax.cs`, `source/ReceiverClimax.cs`, `source/SoloClimax.cs`, `source/ClimaxHeart.cs` | Heart press, climax start/inside, aimed cum, group shots, solo sequence, receiver climax, and clean-up counter. |
| `cs`, `csp`, `fd`, `hd`, `lq`, `pdl`, `kcv`, `kcp`, `kcr` | `FluidLooks`, `Flood`, `Drips`, `Jets`, `Puddles`, `KeptFluidSync` | `source/CumStyle.cs`, `source/CumFlood.cs`, `source/DripTest.cs`, `source/FluidSync.cs`, `source/DripPuddle.cs`, `source/CumKeepSync.cs` | Cum style/splats, flood push-out, hole drips, squirt/milk starts and look, puddles, and packed kept-cum pieces. |
| `gt`, `mk` | `GrabTits`, `MilkKey` | `source/GrabTits.cs`, `source/MilkKey.cs` | Grab Tits target and climax counter; breasts currently milked by hand. |
| `rtg`, `rtp`, `rts`, `rtr`, `rtk`, `rtn` | `ToyRemoteSync`, `ToyRemote` | `source/RemoteToy.cs` | Wearable toy gear, position offsets, body shake strength, active remote control, and remote accepts/denies. |
| `tyb`, `tyw`, `tyk`, `tya` | `Toybox` | `source/ToyBox.cs` | Held Toybox toys per hand, elbow swing, allowed toy targets, and toy consent requests. |

---

## 12. Architectural Rules

- **Never move `soft spacing off` off the last slot of `Bones` in `source/Frame.cs`**, because every step before it must see the same bones ([core.md](core.md)) and `Shafts` checks `frames.Lists?.Bones.Rests("soft spacing off")` in `source/Plugin.cs`; held by `FrameSteps`.
- **Never invoke `ButtplugClient` on the game's thread**, because WebSocket and Bluetooth I/O stalls rendering; keep every Buttplug call inside `ToyLink.Loop` (`source/ToyLink.cs` header comment) and communicate via `ToyMixer`.
- **Never drive `OwnToys` from another player's acts or send real-toy state over sync**, because `OwnToys` restricts all inputs to `OwnToys.ToySelf()` and keeps all hardware state local (`source/Toys.cs` header comment).
- **Never add a liquid without registering it in `FluidClean.CleanFluids`**, because `source/FluidClean.cs` is the single clean-up registry called by Clean Up, pair cleanup, Stop All, and logout (`FluidClean` doc comment).
- **Never allow 18+ acts, fluids, drool (except idle faces), or toys on Lalafell characters**, because `LalaGuard`, `DrawnLalafell`, and `SelfLalafell` enforce this across sessions, posing, sync, and sounds (`source/Dps.cs`, `source/Drool.cs`, `source/StateTable.cs`).
- **Never read `ToyRemote.Runs` in `Bones` without `ToyRemote.ReadRuns()`**, because `ToyRemote.Publish` recycles `spareRuns` once its active reader count hits zero (`source/RemoteToy.cs` comment on `Reading`).
- **Never include body-specific picked spots or local `*Far` hearing distances in `DpsPreset.DpsPresetFields`**, because presets are portable across bodies (`source/DpsPresets.cs` comment) and `*Far` fields stay local (`"M:"` prefix in `source/DpsReset.cs`); checked by `Contracts`.
- **Never reuse a stand-in slot number across `FluidSlots`, `RemoteToyModels`, and `ToyKinds`**, because stand-ins are keyed by `(actor, slot)` and collisions overwrite each other's models (`source/FluidSlots.cs` header comment).
- **Never let a class depend on a higher layer**, because `tests/Structure/layers.txt` fixes each class's layer; held by `Structure`.

---

## 13. How to Add ...

### A Sound or Voice
1. Place `.wav` (short SFX) or `.ogg` (voice takes) files in `source/Sounds/` named `<family>_1..N` (or `dps_<name>.ogg` with a tab-delimited `dps_<name>.txt` take index for `RecordedSounds`). `source/GrabbySlappy.csproj` embeds them automatically under `GrabbySlappy.Sounds.*`.
2. For a new **voice bank**, append its display name and family prefix in `source/Voices.cs` while keeping `Voices.MoanFemaleCount` aligned with the female/male split; `VoiceTakes.Count` (`source/VoiceTakes.cs`) discovers takes automatically.
3. For a new **plap set**, append to the end of `Plaps.PlapNames` and `Plaps.PlapFamilies` (`source/Plaps.cs`) so existing saved and synced indices stay valid.
4. For a new **DPS event sound**, add fields on `Settings`, play through `DpsSounds` (`source/DpsSounds.cs`), add a row in `DpsSoundRows.Own` (`source/DpsSoundRows.cs`), and add fields to `DpsReset.DpsSectionResets[17]` (`source/DpsReset.cs`) and `DpsPreset.DpsPresetFields` (`source/DpsPresets.cs`) (excluding `*Far` from presets and marking `*Far` with `"M:"` in `DpsReset`).
5. Run `Sound`, `Contracts`, and `Structure`.

### A Fluid Look or Liquid Type
1. Add the `.mdl` and any texture/skeleton files under `source/LeashFiles/` so `source/GrabbySlappy.csproj` embeds them under `GrabbySlappy.Leash.*`.
2. Reserve a free stand-in slot constant in `FluidSlots` (`source/FluidSlots.cs`) and update `FluidSlots.Lying` or `FluidSlots.Any`.
3. Register the model type in `FluidTypes.CumType` and, if it uses the extended cum skeleton, `FluidTypes.CumBigType` (`source/CumStyle.cs`).
4. Add material generation and path overrides in `StandInLooks.Material` and `StandInLooks.Paths` (`source/StandInLooks.cs`).
5. Wire bone posing into `source/Frame.cs`, add cleanup to `FluidClean.CleanFluids` (`source/FluidClean.cs`), and, if synced, wire writers and readers in `source/StateTable.cs`.
6. Run `Fluids`, `FrameSteps`, `StopAll`, and `Structure`.

### A Toy (Toybox or Toy Remote)
1. *Toybox toy*: Add `m8146b0001_toy1.mdl` and so on under `source/LeashFiles/`. Append a `ToyDef` at the end of `ToyKinds.Toys` (`source/ToyKinds.cs`) so synced indices stay stable. Handle custom material rows in `StandInLooks.Material` (`source/StandInLooks.cs`) and any new form behavior in `ToyPosing` (`source/ToyPosing.cs`).
2. *Toy Remote wearable*: Add the `.mdl` under `source/LeashFiles/`. Append the type in `RemoteToyModels.RemoteModelTypes`, add its slot to `RemoteToyModels.RemoteToySlots`, and increment `RemoteToyModels.RemoteToyCount` (`source/RemoteToyModels.cs`). Update `RemoteToyGear.Defaults` (`source/RemoteToy.cs`), add placement in `ToysOnBodies` (`source/RemoteToyProps.cs`), and add UI labels in `RemoteToyWindow` (`source/RemoteToyWindow.cs`).
3. Run `ToysOnBodies`, `ToyStrokes`, `Contracts`, and `Structure`.

### A Preset Field
1. Add the public field and default value on `Settings`.
2. Add `nameof(Settings.<Field>)` to `DpsPreset.DpsPresetFields` (`source/DpsPresets.cs`) if it is portable across bodies.
3. Add the field to the matching section in `DpsReset.DpsSectionResets` (`source/DpsReset.cs`) and attach a `ResetIcon` beside its control in `source/DpsPanel.cs`, `source/OptionsWindow.cs`, or `source/DpsSoundRows.cs`.
4. If pairs or GPose actors need to see it, wire it in the owning sync class (`JiggleSync`, `DpsSync`, `FluidLooks`, `Shafts`, `Plaps`, or `Voices`) and `ActorSettings` (`source/GposeProfiles.cs`).
5. Run `Contracts` and `Structure`.

### A New Kind of Link
1. Add the spot constant on `DpsLink` (`source/DpsLinks.cs`) and update callers of `DpsLink.Hand`, `DpsLinks.Takes`, and `DpsLinks.Gives`.
2. Add world-space spot resolution in `HoleSpots.World` (`source/HoleSpots.cs`) and defaults in `SpotDefaults` (`source/SpotDefaults.cs`).
3. Wire live creation, UI labels, and stopping in `DpsSession` / `DpsCommands` (`source/Dps.cs`, `source/DpsLive.cs`) and `DpsPanel` (`source/DpsPanel.cs`); wire sync bounds and consent keys in `DpsSync` (`source/DpsSync.cs`) and `Consents` (`source/ConsentRules.cs`).
4. Place posing in `source/Frame.cs` (before `dps: pose` if the receiver moves the target, or inside `DpsBender` if it bends a shaft) and hook reactions in `Jiggles`, `Shafts`, and `OwnToys` as needed.
5. Run `DpsBend`, `LineUps`, `HandDps`, `FrameSteps`, `StopAll`, `Contracts`, and `Structure`.
