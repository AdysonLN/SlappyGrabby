# Porting work onto the refactor

For a contributor, or their agent, who has a branch or a habit from before the refactor.

Describes `main` at `292983a`, what belongs to `Scene` at `68e74d5`, what 0.1.1933 changed at `0f41bd2`, actors' looks and animations at `650cb0d`, those held in place at `08af8d6`, what everybody borrows at `6467e85`, what props give off at `77fbec7`, the face with a prop at `4622569`, grips on props at `641d746`, where a skin is now at `e826fbd`, the faces' tables at `d5a4f2c`, what sounds are heard at `27c249c7`, crouching at `f3100855`, mouths and holes at `0e3d9193`, a DPS's bend and the test toy at `8486a6a4`, what lies under the mouse at `23ac2dfc`, lining up and a DPS's speed at `ef476dd0`, the toy remote's toys on bodies at `d61f17b3`, leaning to a spot at `5bbccbb1`, voices and a DPS's sounds at `eb6fa20c`, stand-ins at `c46ac8d8`, the IPC's gates at `59338f06`, how a set of hands is posed at `95944114`, what pairs are told of you at `8da7a3bb`, the steps after the leashes' at `1f45860e`, what props and leashes are drawn with at `2a8c8d40`, an elbow dragged at `ac2c6cd8`, handles on the screen and fingers in a shape at `f56c7c47`, passing out at `8d19a72a`, the camera at `37ac9247`, the phone's camera, mouse and photo at `7294fcf9`, faces as they are worn at `b9c94910`, the signs' tables and words at `cc47cb1e`, the liquids that stay at `c121d3ee`, and the hands' poser, props, drink and leaning, what somebody plays, the logs' names, the Honorific title, the jiggle, your own toys and the recorders at `b9b497af`. Where this page and the code differ, the code is right.

Start with [README.md](README.md). The rules for new code: [architecture.md, section 7](architecture.md#7-rules-for-new-code). The members and caches that were replaced: [architecture.md, section 12](architecture.md#12-where-did-x-go).

## Contents

1. [The short version](#1-the-short-version)
2. [Which commits to compare](#2-which-commits-to-compare)
3. [Port a branch, step by step](#3-port-a-branch-step-by-step)
4. [Files that are gone, moved or split](#4-files-that-are-gone-moved-or-split)
5. [Methods that are gone](#5-methods-that-are-gone)
6. [Old call or habit, new one](#6-old-call-or-habit-new-one)
7. [What will fail a suite, and what to do](#7-what-will-fail-a-suite-and-what-to-do)
8. [How to add something](#8-how-to-add-something)
9. [How commits are cut](#9-how-commits-are-cut)
10. [Planned, not on main](#10-planned-not-on-main)

## 1. The short version

- Don't merge or rebase an old branch. Commit `88ee0a3` changed `private` to `internal` on Plugin's own types and static methods in 262 files. A branch from before it conflicts nearly everywhere, mostly over nothing.
- Take the diff of your branch against its own base. Carry each change over by hand to where the code is now.
- Find the code by member name, not by file and line. Most members kept their names.
- Replace the old habits in [section 6](#6-old-call-or-habit-new-one). Several of them compile and are still wrong.
- Run `tests\run.ps1` in PowerShell 7. Its messages name the rule that was broken.

## 2. Which commits to compare

| Commit | What it is |
|---|---|
| `cc2c698` | Upstream (CandyAppleUwU/SlappyGrabby) at 0.1.1933, the newest upstream commit that was merged |
| `4787f92` | Upstream at 0.1.1885, which the refactor began from |
| `e81d70f` | Slappy, the local line, the newest commit that was merged |
| `7997df4` | The last merge of the two, before `Plugin.cs` was split |
| `860ce2c` | `Plugin.cs` split into files, code moved only |
| `88ee0a3` | `private` to `internal` for Plugin's own types and static methods |
| `9992aa7` | `Globals.cs`: Plugin's static members usable by name alone in every file |
| `064c834` | The old arm out of the build, into `backup/old-arm/` |
| `cdcb813`, `0f41bd2` | Upstream's 0.1.1933 merged; then main, which had moved meanwhile, merged into that |

The refactor's own commits:

```
git log --oneline main ^e81d70f ^cc2c698
```

Everything else in `main` is somebody's earlier work that came with the merge.

No more merges from upstream or Slappy are made until the end of the refactor. What changes there meanwhile is ported by hand, from `cc2c698` and `e81d70f` on. See [decisions.md](decisions.md).

## 3. Port a branch, step by step

1. **Find your base.** `git merge-base <your branch> cc2c698` for work on upstream, `e81d70f` for work on Slappy.
2. **Take your own diff.** `git diff <base>..<your branch> -- source`. Don't diff against `main`: that shows the whole refactor.
3. **List the members you changed.** One line per method, field or type. That list is the work, not the files.
4. **Find each one on main.**

   ```
   git grep -n "ApplyBalloons" main -- source
   ```

   Nothing found: look at which commit took it out, and read its message.

   ```
   git log --oneline -S"ForceStandardMovement(" 4787f92..main -- source
   git log --oneline --follow main -- source/SoftLog.cs
   ```

   [Section 5](#5-methods-that-are-gone) lists the methods that are gone.
5. **See whether it only moved.** This compares members by name, wherever they are, and prints only those whose text changed:

   ```
   dotnet run --project tests/Structure -- moved 860ce2c~1 860ce2c
   ```

   | Exit code | Meaning |
   |---|---|
   | 0 | Nothing to show: it was only a move |
   | 1 | The members printed have changed |
   | 2 | It couldn't be compared |

   It doesn't see `using` lines or the order of fields. `private` to `internal` is named, not counted as a change.
6. **Check that the bug you fix is still there.** Read the member on `main` first. Many were fixed on the way: search [fixes.md](fixes.md) for the class or method.
7. **Write your change into today's member**, with the replacements of [section 6](#6-old-call-or-habit-new-one).
8. **Search what you wrote for old habits** (in Git Bash; PowerShell has no `grep`):

   ```
   git diff main -- source | grep -E "^\+.*(SavePluginConfig|HookFromAddress|new Dictionary<nint|new HashSet<nint|ObjectIndex >= 200|WriteAll(Bytes|Text)|Task\.Run|config\.Version|Count > [0-9]+\) [A-Za-z]+\.Clear)"
   ```

   A hit isn't always wrong, but each needs a look.
9. **Run the suites**, all of them ([testing.md](testing.md)).
10. **Cut the commits** as in [section 9](#9-how-commits-are-cut).

An open pull request doesn't apply as a patch either: of those open at the time, a plain `git apply` onto `9992aa7` fitted for one only (#111). What was taken from which one is in [decisions.md](decisions.md).

## 4. Files that are gone, moved or split

### Split out of `Plugin.cs`

It had 1851 lines in `4787f92` and has 184 now.

| What | Now in |
|---|---|
| `class Settings` and its nested types | `Settings.cs` |
| The `if(config.Version < N)` steps | `Migrations.cs` |
| The `/slappy` command's handler (it stood in the constructor), the command names | `OnCommand`, `CommandNames` in `Commands.cs` |
| `DrawFrame`, `OnRender`, `OnRenderBones`, `OnDraw`, `Step` | `Frame.cs` (the lists), `FrameSteps.cs` (what runs them) |
| `Dispose`, `TurnOffEverything`, `OnLogout` | `Unload.cs` (`StopAll` and its rows) |
| `SaveNow` (and `WriteSyncFile`, which was in `Sync.cs`) | `SettingsStore.cs`; `Save()` stayed in `Plugin.cs` |

### Gone or renamed

| Before | Now | Commit |
|---|---|---|
| `CrashTrace.cs` | `CrashNote.cs`, another design: a small file that survives the process | `695ef3a` |
| `ShaftCollide.cs` | `SoftLog.cs` has the recording; body collision is out, it was switched off for everyone | `850081d`, `69ac20e` |
| `ClimaxBeat.cs` | Its pace is in `DpsSounds.cs`, in `SoundDemo.cs` before | `7e7d97e`, `a4a05b8f` |
| `Moans.cs`, `MoanDynamics.cs`, `MoanCues.cs`, `SoundDemo.cs` | `Voices.cs`, `MoanVoice.cs`, `VoiceTakes.cs`, `RecordedSounds.cs`. `SoundDemo.cs`'s strokes, throbs and heartbeat are in `DpsSounds.cs` | `fa963937`, `2fc2b30a` |
| `HeadLook.cs` | Out, it was off by a constant; `WrapPi` is in `PlainMath.cs` | `f23c234`, `e1ec4abd` |
| `FreezeTest.cs` | Out; its position and rotation hooks are in `HeldPlayers.cs` | `d5d6948`, `5144956` |
| The floor watch in `FloorProbe.cs` (`/slappy floor`) | Out; the file stays for what a copy stands on. `/slappy test floor` is another thing and stays | `522fa41` |
| `FollowDrawn.cs` | Out, nothing drew with it any more | `292d9f9` |
| `PhoneLookAt.cs` | Out; the eyes on the phone no longer use the game's own look-at | `fca19c7` |
| `PhoneArmSolver.cs`, `PhoneHeadSolver.cs` | Out; APE's `ArmPlacer` and `HeadSolver` ([architecture.md, 5.110](architecture.md#5110-the-phone)) | solver lane S11 |
| `GripCapture.cs`, `SkinWall.cs` | Out, a comment each | `693847e` |
| `Dps.cs`, the bend, a spot's place, `/slappy dps log` | `DpsBend.cs`, `ShaftPath.cs`, `ShaftAfter.cs`, `DpsRecording.cs`, `ShaftBones.cs`; `HoleSpots.cs`, `SpotDefaults.cs`. Who is with whom is still in `Dps.cs` | `d6050f5b` to `d03fe27a` |
| `DpsProp.cs`, `DpsPropRest`; `Leash.cs`, `MinionPose`, `LeashBoneN`, `PlaceStandIn`; `PutShotBone`, `FoldBlobs`, `FoldTubes` | `StandInBones.cs` | `8f47d956`, `51afb0be` |
| `RpWeapon.cs`, `PlaceModel` | `LooseModels.PlaceModel` | `51afb0be` |
| `MeasuredBody.cs` | `MeasuredBodies.cs`, `MeasuredParts.cs`, `MeasuredWhat.cs`; the DPS spots and the plug in `MeasuredSpots.cs`, the tip in `MeasuredTips.cs` | `0194564`, `900f9940` |
| `HandPreviewBase.cs` | `SkinBaseHands.cs` | `37bf362` |
| `RpSmoke.cs` | `SmokeAir.cs` (the puffs and the air), `PropSmoke.cs` (what lets go of them, and the drawing), `PropEffects.cs` (the order) | `27768bf`, `0dca877` |
| `RpSteam.cs`, `RpAsh.cs`, `RpBubbles.cs`, `RpPour.cs`, `RpEffects.cs`, `RpSounds.cs` | `PropSteam.cs`, `PropSparks.cs`, `PropSoap.cs`, `PropPours.cs`, `PropFlash.cs`, `PropSounds.cs`, each a class | `27768bf`, `0dca877` |
| `RpColour.cs` | `DrinkColour.cs`, a class. `RpKeptMix` is in `RpWindow.cs` | `27768bf`, `e6646c9` |
| `RpSmokeGpu.cs`, `RpScreen.cs` | `PictureFrames.cs` | `27768bf` |
| `RpSmokeCamera.cs` | `PictureView.cs` (the camera), `SmokeFit.cs` (how much smoke) | `27768bf` |
| `ArmReach.cs`, `ElbowSwing.cs`, `NaturalArm.cs`, `BodyCapsules.cs`, `ArmJitter.cs`, `ArmRecord.cs`, `ReachRound.cs` and the rest of the old arms | `backup/old-arm/`, not built. Its `README.md` says which file is which | `064c834` |

A change to the old arm has nowhere to go. Every arm is placed by APE (submodule `Ape`), asked in `PosedArm.cs`. If your change fixed something you could see, check whether it still happens and fix it there.

### Upstream's 0.1.1933: what is elsewhere here

Its other new files have their own names. They are listed in [architecture.md, 5.18](architecture.md#518-what-came-with-011933).

| In `cc2c698` | Here |
|---|---|
| `SkeletonLimit.cs` | `OwnObjects`: `SkeletonRoom`, `SkeletonPlaces` and the count. `Make` and `MakeWeapon` ask by themselves |
| `LeashActor.cs` | `StandIns.cs`, `StandInLooks.cs`, `LookMaterials.cs`, `PenumbraCalls.cs` |
| Weapons lent and given back, in `RpWeapon.cs` | `LooseModels` |
| `CharacterStatus.cs`, `StatusLine.cs` | Ours, of the same names. They read the same word `stl`; pairs' 18+ statuses are hidden here until they are switched on |
| `RpTakeReady` | `grips.Ready`, for every kind of help |
| `WristLimited`, `LimitedHandTurn`, `EvenWrist`, `ElbowSwung`, `arm.Pulled` | Nothing: APE has the joints' limits, `PlaceArm` the swing |
| New lines in `Plugin.cs`'s frame, and in what turning off and unloading do | Steps in `Frame.cs`, rows in `Unload.cs` |
| `soundMixer`, `soundBroken`, the loops in `RpSounds.cs` | `sounds.Ready`, `sounds.Begin`, `sounds.Goes` (`SoundEngine`). The file is `PropSounds.cs` here |
| The ears in the output | `SoundOutput`'s last stage, class `Ears` (`RpEars.cs`) |
| `moodFrame` | `overlay.Show` with the mood's layer |
| `Task.Run`, a hook made by hand, a dictionary by address | `Background`, `GameHook<T>`, `ByAddress` |

**Mind what git doesn't tell you.** A line upstream adds beside code that now lives elsewhere merges without a conflict. After a merge or a port search for the old names of [section 5](#5-methods-that-are-gone), and for reads of `kissStances` and `handsPosedNow` that should ask `scene`. One such line came with 0.1.1933 (`RpTipsyBody.cs`). A test that calls a private method by name notices a new parameter only as it runs.

### New files of the refactor

| For | Files |
|---|---|
| Frame, unloading, errors | `Frame`, `FrameSteps`, `Unload`, `Retry`, `CrashNote`, `Commands`, `Globals`, `OrderLooks` (who runs before us on the bone update), `GameHooks` (every hook of ours), `PluginStarts` (Penumbra, Glamourer or Customize+ started again) |
| Settings | `Settings`, `SettingsStore`, `Migrations` |
| Who is there, what is kept of them | `Presence`, `PresenceCopies`, `PresenceIdents`, `ByAddress`, `Skeletons`, `OwnObjects` (the rules), `OwnObjectsGame` (makes and deletes our characters, loose models and the phone's light), `LooseModels` (which loose models there are, taken out of `RpWeapon`), `FirstTouch` |
| Bones | `SkeletonBones` (found and read), `SkeletonBodies` (each one's record, who is followed), `SkeletonMoves` (moved with all that hangs on them), all of the class `Skeletons` |
| Skins | `SkinLibrary`, `SkinReading`, `SkinSurfaces`, `SkinBaseHands` (all the class `SkinLibrary`), `CreatureSkins` (minions, a class of its own), `SkinCloud`, `SkinKeeper` (how long, whose turn), `WornLooks` (who is looked at when), `ModPaths` (what Penumbra says of the files), `SkinRaces` (`RaceDeformer.cs`, only for pairs and saved spots), `SkinNow` (where a skin is in this frame, out of `SkinTrack`) |
| Who is with whom | `Scene`, `DpsLinks` (every DPS going), `SceneFacts` (strokes, kisses, mouths, carries, whose legs are held, which bones the hands posed) |
| Actors of yours | `ActorLooks` (with `McdfLook`, `McdfReader`), `ActorAnimations`, `ActorPlugins` (their calls to Penumbra, Glamourer and Customize+), all out of `Actors` |
| Others' real characters held in place on your screen | `HeldPlayers`, a class of its own now |
| What everybody borrows | `PlainMath`, `BoneMath`, `FaceMath`, `BodyKind`, `GameCamera`, `Unseen`, `FrameTime`: static classes, by name alone. `DpsReset` is one too now |
| What props give off, a drink's colour | `PropEffects`, `SmokeAir`, `PropSmoke`, `PropSteam`, `PropSparks`, `PropSoap`, `PropPours`, `PropFlash`, `PropSounds`; `DrinkColour`; static: `PictureFrames`, `PictureView`, `SmokeFit` |
| What props, leashes, toys and liquids are drawn with | `PropPack` (the props' pack, out of `RpProps`), `Posable`, `DrawnModel`, `LookKeys`. `WantLeashActor`, `LeashActorOf`, `ShowStandIn`, `StandInFor` and `HideNow` are `PropModels.Want`, `Of`, `Show`, `StandInFor` and `Hide`. `RpWeapon.cs` is the classes `PropModels` and `LooseLooks` |
| Mouth, head, throat and face with a prop | No new files: `RpFaces.cs`, `RpMouth.cs`, `RpHead.cs` and `RpThroat.cs` are the classes `PropFaces`, `PropMouths`, `PropHeads` and `PropThroats` now |
| How fingers lie round a thing | No new files: `RpGrip.cs` and `RpTopHold.cs` are the static class `GripWork`, with the fingers' part of six other `Rp...` files, and `RpGripsKept.cs` is the class `Grips` |
| The faces' tables | No new files: `FacePoses.cs`, `ExpressionPreviews.cs`, `IdleExpressions.cs`, `IdleFacePoses.cs` (`IdlePose`) and `TongueRig.cs` are static classes now, and `FaceMotion` is a class beside `Plugin` |
| Crouching | No new file: `Crouch.cs` is the class `Crouching`. What it asks of other features went to `Frame.cs`, what it does to the legs to `Stances` (`KissLegs.cs`) |
| Legs, down to a spot or by the wheel | `Stances` (`KissLegs.cs`) as before, but APE works them out: `StanceReach.cs`, `Ape.Posing.BodyReach`. A change to how somebody squats or kneels upstream has to be said in what is asked of APE |
| Mouths and holes | `MouthSounds`, `PosedBones` (bones posed over the game's). `MouthFace.cs` is the class `OpenMouths`, `HoleOpen.cs` is `OpenHoles`, `HoleFit.cs` is `HoleFits` |
| Hands on something | `Hands.cs` has `Holds`, `Acting` and `HandHold` with its parts, and the classes that plan, begin and pose them (5.100 in `architecture.md`) |
| Actors' own settings | No new file: `GposeProfiles.cs` is the class `ActorSettings` |
| Commands | `CommandTable` (the words), `Commands.cs` (what they do) |
| Stand-ins | `StandInFrame` (one found, shown, faded and put somewhere), `StandInBones` (its bones) |
| A DPS's spots and bend | `HoleSpots`, `SpotDefaults`; `DpsBend` (the class `DpsBender`), `ShaftAfter`, `ShaftPath`, `ShaftBones`, `DpsRecording`. `DpsProp.cs` is the class `TestToy`; `StandInBones` is out of it |
| The toy remote's toys on bodies | `RemoteToyModels`. `RemoteToyProps.cs` is the class `ToysOnBodies` |
| A mouth brought to a spot | `Leaning` (out of `Kiss.cs`), `Stances` and `KissShape` (`KissLegs.cs`). APE works the legs out |
| Voices and a DPS's sounds | `Voices`, `MoanVoice`, `VoiceTakes`, `RecordedSounds` (four old files, renamed), `Tally`, `DpsSoundRows`, `ClimaxTimes`. `DpsSounds.cs` and `Plaps.cs` are classes of those names |
| An elbow dragged | `ElbowPulls`, with `ArmJoints` |
| Handles on the screen, fingers in a shape | `HandleScreen`, `HandleLens`; static: `FingerShape`, `BoneShape` |
| Whose look a liquid has, your group | `FluidSlots`. `CumStyle.cs` and `CumLooks.cs` are the class `FluidLooks`, `CumGroup.cs` is `CumGroup` |
| The liquids that stay | `KeptStore`, `KeptOwners`, `KeptAnchors`, `KeptDrawing`, `KeptPieces`, `Newest`. `CumKeep.cs` is the class `KeptFluid`, `DripPuddle.cs` is `Puddles` (with the puddles' half of `FluidSync.cs`), `SweepCum.cs` is `Sweeps`, `Surfaces.cs` is `CumFloors` |
| Passing out | No new files: `RpPassOut.cs` is the class `PassedOut`, `RpOutBubble.cs` is `PassedOutBubble` |
| The camera | `CameraZoom` (out of `Leash.cs`), `CameraWay` and `CammyFreeCam` (out of `WalkWithPair.cs`), `HiddenHead`. `PovHead.cs` is the class `PovHead` |
| The phone's camera, mouse and photo | `CameraHold`, `PhoneShape`, `PhotoKey`, and `PhoneBarParts`, a part of `Plugin`: the bar's buttons for shape, text and light, and the shutter. `PhoneCamera.cs`, `PhoneFlipCamera.cs`, `PhoneCollision.cs`, `PhoneMouse.cs`, `PhoneSnap.cs`, `PhoneCaption.cs` and `PhoneLight.cs` are classes of those names |
| Faces as they are worn | `FaceFacts`, `FaceWork`, `FaceBones`, `FaceSaid`, `IdleFaces`. `Faces.cs`, `Expressions.cs` (the class `HeldFaces`), `ExpressionStyles.cs`, `FacePose.cs` (`FacePoseExport`) and `FaceDynamics.cs` are classes now |
| The signs' tables and words | Static: `SignTables`, `SignText`. `SignEditDefaults.cs` is gone: the table is in `SignTables`, `MySignEdit` in `SignEdit.cs` |
| Measured bodies | `MeasuredBodies`, `MeasuredParts`, `MeasuredWhat` (the class `MeasuredBodies`), `MeasuredSpots`, `MeasuredTips`. `PenisMeasure` is a class of its own now |
| Drawing in the game's picture | `Overlay` (the hook and when it is drawn), `OverlaySlots` (what there is to draw), `OverlayGate` (whether it may), `OverlaySwap`, `GhostKept` (a hand's ghost) |
| Files on disk | `WrittenFiles`, `PackFolder`, `ModPaths` |
| Sound | `SoundEngine`, `SoundOutput`, `SoundClips`, `SoundReverb`. `AudioSessions` is a class of its own now, and so are `Sounds`, `SoundFx` and, in `PairAudio.cs`, `PairSounds` |
| Bodies as drawn | `DrawnBone`, `LegsDrawn`, `ShaftsDrawn`, `SoftSpacing`, `SweptSpots`, `SoftLog` |
| Parts of features | `StandardMovement`, `SharedClimax`, `FightSparring`, `SyncMessages`, `SlapQueue` |
| What other plugins can call | `IpcGates`. `IpcFields.cs` has a static class of that name beside `Plugin`'s lists |
| What a call from another plugin does | `GposeLinks`, `GposeActors`, `ExternalTiming`, `DpsLive.cs`, `SceneAlignPoints.cs`, `HeartRequests.cs`. `Ipc` only translates |
| Statuses over names (#109) | `CharacterStatus`, `StatusLine` |
| Support log (#115) | `SupportLog`, `LogLine`, `ActionWatch`, `SupportSettings`, and `Doings`, a part of `Plugin` |
| Less garbage, measuring | `Spare`, `PoseFile`, `PoseRecord` |
| Liquids that move | `Shots`. `CumFlood.cs` is the class `Flood`, `CumPullOut.cs` is `PullOutRope`, `StringDrip.cs` is `Strings`, `DripTest.cs` is `Drips`, `FluidTest.cs` with `FluidActors.cs` and `FluidSync.cs` is `Jets`; `ShotHits`, `CumAim`, `CumEyes`, `FluidPick`, `Drool` and `DroolMesh` are in files of their name |
| Walking | `Walker`, `WalkJumps` (out of `WalkWithPair.cs`); `ClickMove.cs` is a part of `Walker` |
| Copies that walk with you | `Companions` (out of `LeadWalk.cs`, with `PairCopies.cs` and `FloorProbe.cs`), `CopyLooks`, `DrawOffset`, `TargetCircle` |
| Who is there | `PresenceGame` (out of `WalkWithPair.cs`) |
| Toys in the hand | `Toybox` (`ToyBox.cs`), `ToyKinds`, `ToyMaths`, `ToyPosing`; `ToyWindow.cs` has `ToyboxWindow` and `ToyPanel` |
| Hands with a prop, and what is done with it | `PropHands`, with parts in `RpCarry.cs`, `RpEven.cs`, `RpNewBody.cs`, `RpBringing.cs` and `RpEasy.cs`; `PropDoings`, with parts in `RpAuto.cs`, `RpMore.cs`, `RpSnacking.cs`, `RpAtTheBar.cs`, `RpPhone.cs` and `RpWindow.cs`; `Bartending` in `RpMaking.cs`, `BarSips` in `RpAtTheBar.cs` |
| Carrying | `Carry.cs` is the class `Carrying`, `CarryPoser` is out of it |
| Sync and pairs | `ServerLink`, `PairRoster`, `PairList` (`Sync.cs`, `AutoPair.cs`, `CodeTrust.cs`), `AutoPairs`, `KnownCodes`, `OnlineCount`, `SyncCodes`; `PairListView`, `PairRow` and `PairState` (`PairListView.cs`), `PairPermissionsWindow` (`PairContextMenu.cs`, `PairPermissions.cs`), `PairSettingsMenu`, `PairAudioUi`, `SyncToolbar` |
| Shortcuts | `Keys` and `KeyList` (`KeyCombos.cs`, `KeyConditions.cs`, `CommandKeys.cs`) |
| Liquids that stay, with pairs | `KeptFluidSync` and `KeptSyncBytes` (`CumKeepSync.cs`) |
| Fights and the toy remote | `Fight` and `FightWindow`; `ToyRemote` (`RemoteToy.cs`), `RemoteToyWindow` |
| Kissing, hugging, mouths | `KissControls`, `Lips`, `Kissing`, `KissBones` (`Kiss.cs`); `Hugging` and a part of `Holds` (`Hug.cs`); `Oral`, `OralPace` (`Oral.cs`) |
| Props with pairs | `PropOwners`, `PropWords`, `PropMessages` (`RpSync.cs`, `RpTold.cs`), `PropSharing`, `PropOffers`, `FlameDrag` (`RpSharing.cs`, `RpFeed.cs`); held and worn: `HeldThings` |
| DPS | `DpsSession`, `PosedDps`, `DpsCommands`, `DpsFrame` (`Dps.cs`); `DpsPick`, `DpsSync`, `DpsRates`; the windows: `DpsWindow`, `DpsConfigWindow` (`DpsWindows.cs`), `BodyView` |
| Shafts | `Shafts` (`PenisSoft.cs`), `PenisModes`, `ShaftTips`, `ShaftTipPick`, `MeasuredTips`, `PatHands` |
| Climaxes | `Climaxes` (`Climax.cs`, `ReceiverClimax.cs`, `SoloClimax.cs`), `ClimaxHearts` (`ClimaxHeart.cs`; `GposeHeart.cs` is gone into it), `ShaftOpening`; `Sequence` (`TimelineSequence.cs`), `TimelineRecorder` (`TimelineRec.cs`), `ClimaxCapture`, `FaceCapture` |
| Breasts | `Tits`, `BreastShape` (`Tits.cs`), `GrabTits`, `GrabbedBreasts` (`GrabTits.cs`), `MilkKey`. The spot's numbers: `SpotDefaults.cs` |
| Grabbing, picking, slaps | `Grabbing`, `GrabCircles`, `GrabMesh`, `SlapImpacts`, `GrabMath`, `MouseOwner`, `HandPreview`, `HandleGhost`, `FreeArms` (`FreeElbow.cs`). `Strength` is `GrabMath.Strength(config)`, `ToModel` is `GrabMath.ToModel` |
| Springs, hair, ears, tails | `Springs` (`Bodies.cs`), `LooseChains`. `SpringFor` is `springs.Of`; a spring's fields are methods now: `Hold`, `Pull`, `Grab`, `LetGo` |
| Leaning, swaying | `StandingBody`, `LeanStep`, `SurfaceBody.cs`. The bend search, the legs, where to stand and the steps there are APE's (`BodyReach.StandFor`, `NextStep`, `Step`) |
| Hands on tables and walls | `Leans`, `LeanHand`, `LeanPicker`, `LeanPlans`, `LeanPoses`, `LeanPreview`, `LeanHandles`, `LeanFrame` (a file each), `LeanAgain`; feet and knees: `LegHandles` |
| Picking on the skin, landing on it | `SkinPicker`, `SkinLanding`, `SkinPoints`. `SkinSurface.cs` and `HandWay.cs` are APE's now |
| Holding hands, following, tail | `HandInHand`, `HoldHandsKey`, `Following`, `WalkSync`, `TailDrag`. `UpdateWalkWithPair` is `Following.Tick` |
| A sign's hands moved | `SignEdits`, `SignHandles` (`SignEdit.cs`) |
| A hand's DPS | `HandDps`, `DpsFingers`, `HandDpsEdit` |
| Actors, GPose | `Actors`, `ActorsPanel`, `GposeSession`, `PoseExport`. `GposeActions.cs` is gone: each feature carries itself over |
| Leash by mouse, undressing | `LeashMouse`, `SkinSpotPicker`, `Undressing`, `UndressControls` |
| Kissing legs | `Stances`, `KissShape`; `LegSolver` is gone, APE bends the legs |
| Reading a model | `MdlReader` and `ModelShelf` are gone. An upstream change to how a model is read goes into APE's reader, or into what `SkinReading.cs` makes of an outfit |
| A spot of skin that is saved or sent | `SkinVertex.WireRest`, not `Rest` |
| Hand lock, mirror | `HandModes` |
| Which hand, a grab begun, hands posed | `HandPlans`, `HandGrips`, `HandGrabs`; `LiveHands`, `HandReach`, `HandFrame`, `HandOverlay`, all in `Hands.cs` |
| Slaps, resting hands, a held shaft | `SlapSwing`, `SlapBack`, `RestingHands` (`DpsRestHands.cs`), `StrokeFollow` |
| What was in `Interaction.cs` | `Target`, `Press`, `Grabbing`, `GrabCircles`, `GrabMesh`, `GrabMath`, `SlapImpacts`, a file each. `Interaction` is a class: the grab keys and the mouse |
| The settings window and its DPS pages | `OptionsWindow` (no longer in `Plugin`), `DpsPages`, `DpsShaftPage`, `DpsSpotPage`, `DpsPosePage`, `UndressPage`, `FaceRows` |
| Letting go of everything | `LetGoOfAll`: a `letGo.Add` line in `Plugin`'s constructor. `LetGoOfEverything(why)` is `letGo.Now(why)` |
| A key that acts once at a press, `xKeyWasDown` | `keys.Pressed(KeyList.X)` |
| Notes of modes, count of pairs | `StatusNotes`, `ServerInfoBar` |
| Signs | `Signs` (`HandSigns.cs`, `CharacterSigns.cs`, `SocialSigns.cs`, `SignFaces.cs`), `SignSelection`, `SignsWindow` |
| Leading, leashes, balloons | `Leading` (`LeadWalk.cs`, `HandHolding.cs`, `LeadSwap.cs`, `Watchers.cs`, `MountRelease.cs`, `PairBreak.cs`), `LedAnimation`, `PairHolds`; `Leashes`, `LeashCommands`, `LeashYanks`, `LeashReach`, `Balloons` (`Leash.cs`, `LeashGPose.cs`, `LeashWindow.cs`, `Balloon.cs`) |
| Ropes, and arms with a leash | `LeashRopes`, `LeashArms` (`Leash.cs`, `PhoneCarry.cs`) |
| Honorific's page | `HonorificPage` |

What each does is in [architecture.md](architecture.md).

Files that are new to you but came with the merge are listed in [architecture.md](architecture.md#if-you-know-one-of-the-two-versions-only).

## 5. Methods that are gone

By name, for the refactor's own commits. If a name isn't here and isn't on `main`, use `git log -S` as in section 3; it may have gone with the merge.

| Gone | Instead | Commit |
|---|---|---|
| `SaveNow`, `WriteSyncFile` | `Save()`, `store.Flush()` | `c7bc930` |
| `ForceStandardMovement` | `StandardWhyNow`, `StandardMovementTick` (`WalkWithPair.cs`) | `e18a77c` |
| `RestoreLegacyMovement` | `LegacyMovementBack`, `LegacyMovementOff` | `e18a77c` |
| `OnRenderBones` | The `Skins` and `Bones` lists in `Frame.cs` | `268c397` |
| `RpDispose` | Rows in `Stops`, `Unload.cs` | `633bd16` |
| `WriteSkinMaterial`, `DeleteSkinMaterials` | `WrittenFiles.NextMaterial`, asked off the game's thread | `7c33e1d` |
| `WriteCumSkeleton` | `WrittenFiles` | `a7eb5a9` |
| `WeaponBearers` | Weapons are noted by `FirstTouch.Of(actor)` | `417fd82` |
| `EnsureHoldHooks` | `HoldHooksOn`, inside `HeldPlayers`: makes both and turns them on | `4805d35`, `efdf874` |
| `HoldReal`, `TidyHeld`, `LetGoAllHeld`, `HoldHeldFacing`, `DisposeHoldHooks` in `Plugin`; `held.ContainsKey(who)`; `HeldTrueSpot` | `heldPlayers`: the same names; `Holds(who)`; `TrueSpot(who)` | `f9baede`, `efdf874` |
| `StopWalkHook`, `StopFlipCameraHook` | `walkHook.Off`, `phoneFlipCamera.Off` in `Stops` | `4805d35` |
| `HookRender(address)`, `UnhookRender`, `KeepRenderOrder`, `LookAtRenderOrder` in `Plugin` | The same names in the class `RenderOrder`; `HookRender` and `KeepRenderOrder` take the time | `620b76e`, `4805d35` |
| `EnsureSoundOut`, `StartOut` | `sounds.Step` opens it by itself. Is there one: `sounds.Ready` | `e7d8442`, `bc858c3` |
| `StopSounds` | `sounds.Stop` (unloading), `sounds.Failed` (playing threw) | `e7d8442`, `bc858c3` |
| `SoundDeviceWatch` | `AudioSessions.WhereTo`, asked by `SoundEngine` | `e7d8442`, `bc858c3` |
| `UpdateSoundReverb`, later `ReverbAsSet` | `SoundFx.Reverb(settings)`, handed to `sounds.Step` | `e7d8442`, `348289ba`, `80dd5e66` |
| `PlaySound`, `PlaySoundOf`, `SoundClip`, `DpsSoundHeard`, `SoundFrom`, `GameSoundVolume`, `UpdateSounds` in `Plugin` | `soundPlayer`: `Play`, `PlayOf`, `Clip`, `DpsHeard`, `From`, `GameVolume`, `Tick` | `348289ba`, `80dd5e66` |
| `demoQueue.Enqueue(...)` | `soundPlayer.PlayClip(...)` | `2a19a2e3`, `80dd5e66` |
| `AllowSound`, `SetPairMute`, `StopPairAudio`, `ClearPairAudio`, `RefreshPairAudio`, `SweepPairAudio`, `PromoteAudio`, `AudioPrefs` in `Plugin` | `pairSounds`: `Allow`, `Mute`, `Stop`, `Clear`, `Refresh`, `Sweep`, `Promote`, `Prefs` | `348289ba`, `80dd5e66` |
| `SoundRoom`, `DrawSoundFx()` | `SoundFx.Room(settings, distance)`, `SoundFx.Draw(settings, impact)` | `348289ba`, `80dd5e66` |
| `SlapTakes`, `ReadClip`, `OggClip`, `OggSamples` in `Plugin` | The same names in `SoundClips`; the first as `sounds.Clips.SlapTakes()` | `e7d8442` |
| `SoundVoice`, `SoundHush`, `PairChannel` in `Plugin` | Nested in `SoundEngine`. By name alone everywhere, as before | `e7d8442` |
| `ReadOnce` | `ReadAgain<T>`, for clips `sounds.Clips.Of` | `bba1f67` |
| `NativeGhostHost.TryCreate`, `NativeGhostHost` | `overlay.Start()`, class `Overlay`. Ask `GhostHostReady`, which calls it | `0ba9726`, `53d648c` |
| `OnPresent`, `OnResize`, `OnResizeMore` and their hooks in `Overlay` | `overlay.FrameOver`, `overlay.Resizing`, called by Dalamud's `UiBuilder` | `d7f25f3` |
| `GhostFrameNow`, `SmokeNow`, `PourNow`, `MoodNow`, `SurfaceWanted` | The layers of `overlay` | `53d648c` |
| `SmokeViewSeen` and its log line "the camera was up to ... on" | Nothing: nothing is drawn with that later camera any more | `dcf294e` |
| `Pose`, `Root`, `BoneAt`, `BoneIndex`, `BoneNames`, `PeekModel`, `Moved`, `BodyFor`, `StartOf` (`Bodies.cs`), `HandBody`, `Subtree`, `RotateSubtree`, `Read` (`Hands.cs`), `MoveSubtree` (`KissLegs.cs`), `MoveHungSkeletons` (`Leash.cs`), `RestTransform` (`SkinPoints.cs`), `FindAnyBone` (`LooseChains.cs`), `BoneText` (`WeaponFollow.cs`), `DeltaOf` (`SkinTrack.cs`) in `Plugin` | The same names in `Skeletons`. By name alone everywhere, as before; `Plugin.Pose` is `Skeletons.Pose` | `a6f12aa` |
| `V(...)`, `Q(....Rotation)`, `DpsQ(...)` | `ToVector(...)`, and `TurnOf(...)` of the whole bone. They gave the same | `06147dd` |
| `ResetIcon("X")`, `ResetIconMine("X")` | `ResetIcon(config, "X")`, `ResetIcon(mainConfig, "X")` | `3930b12`, `feadfb2` |
| `DpsSectionIsDefault(n)`, `DpsSectionReset(n)` | The same with `config, MineToo` | `3930b12` |
| `DangleState()`, `JiggleState()`, `MoanState()` and nine more | The same with the settings to write: [architecture.md, 5.24](architecture.md#524-whose-settings-the-states-writers-take). One you add for DPS settings goes into `MakeStateOut` and `RebuildStyle` | `1ba102f` |
| `OralMine()`, `RateNow(kind)`, `BellyFillSent` | The same with `config`: `RateNow(kind, config)`, `BellyFillSent(config)` | `1ba102f` |
| `MyCumStyle()`, `CumStyleOf(from)`, `CumLookOf(from)` | `fluidLooks.StyleOf(0)`, `fluidLooks.StyleOf(from)`, `fluidLooks.LookOf(from)` | `32ced620` |
| `CumSolidOf(look)` | `CumSolid` | `8b9c6414` |
| `CumStyleState`, `ReceiveCumStyle` | `FluidLooks.State`, `FluidLooks.Receive` | `32ced620` |
| `LiveLookGroups`, `LiveSlotsFor`, `ReleaseLiveSlots` | `fluidLooks.Live(me, pieces, strands)`: a `LiveLook` each, with its `Slots` | `81985c2c` |
| `KeptSlot(n)`, `OtherLiveSlot(n)`; `DripSlot`, `KeptSlots` and the liquids' other numbers | `FluidSlots.Lying(n)`, `FluidSlots.Any(n)`; `FluidSlots.Drip`, `FluidSlots.Kept` and so on. A new liquid's number goes there | `abaf6d7d` |
| `CumGroupToggle`, `CumGroupClear`, `UpdateCumGroup`, `CumGroupHas`, `cumGroupActors`, `CumGroupCount`; `cumGroup.Count` | `cumGroup`: `Toggle`, `Clear`, `Update`, `Has`, `Around`, `Around.Length`; `Added` | `8f8a5699` |
| `CumGroupState`, `ReceiveCumGroup` | `cumGroup.State()`, `CumGroup.Receive` | `8f8a5699` |
| `CleanUpCum()`, `CleanSelfCum()`, `keptCleanActorsAsked.Enqueue(actor)` | `keptFluid.AskCleanAll()`, `.AskCleanSelf()`, `.AskClean(actor)` | `01de2585`, `0c7e0dc7` |
| `KeptCount`, `keptOnMe`, `keptGroups.Count` | `keptFluid.Count`, `.OnMe`, `.Groups` | `0c7e0dc7`, `4324701b` |
| `foreignShooters.Add`, `.Remove` | `keptFluid.ComesApart(shooter, now)`, `.ComesWithYou(shooter)` | `4324701b` |
| A line in `ApplyKeptCum` that empties your liquid | A method that does it, called in `CleanFluids` (`Frame.cs`) | `01de2585` |
| `MyVoiceMale()`, `MyMoanVoice()` | `Voices.MaleIn(config)`, `Voices.FamilyIn(config)` | `1ba102f`, `a4a05b8f` |
| `plugin.clock`, `plugin.lastDt`, `Plugin.SafeNormal`, `Plugin.M3` and the like | `clock`, `lastDt`, `SafeNormal`, `FaceMath.M3`: no longer `Plugin`'s, by name alone everywhere. All of them: [architecture.md, 5.21](architecture.md#521-what-everybody-borrows) | `7f26918` to `feadfb2` |
| `RpSmokeStep`, `RpHear`, `RpEffects(scene)`, `UpdateRpLoops`, `RpSmokeAny` | `propEffects`: `Step`, `Hear`, `Flash`, `Loops`, `Any` | `0dca877` |
| `RpEffectsClear`, `RpSmokeClear` | `propEffects.Clear()`. The lips are `propFaces.Clear()`'s | `0dca877` |
| `RpGlitter`, `RpTossKnocks`, the ash of `RpAshReady` | `propEffects.Sparks`: `Glitter`, `Knocks`, `AshFalls` | `27768bf`, `0dca877` |
| `Air(from, to)`, `rpSmoke.Add(new Smoke { ... })` with a look at `SmokeMost` | `air.Some(from, to)`, `air.Add(new SmokeAir.Puff { ... })` after `air.Room()` | `0dca877` |
| `RpSmokeShare(at)` | `SmokeFit.Share(at)` | `0dca877` |
| `RpLiveColour(item)`, `RpLiveDye`, `RpLookOf(item, now)`, `RpArrived` | `drinkColour`: `Step(item)` for a drink and a bag, `Look(item, now)`, `Arrived` | `27768bf`, `e6646c9` |
| `RpGripReady(...)`, `RpHelpReady(on, arm)`, `RpGripsReady(item, arm, scale)` | `grips.Ready(...)`: for one hold, or for all the ways a prop needs | `b064ed9` |
| `RpGripFor(...)` | `grips.For(...)` | `b064ed9` |
| `SkinPointNow`, `SkinBoneNow`, `NearestReadable` (`SkinTrack.cs`) in `Plugin` | The same names in `skinNow` | `c7c3eb3` |
| `RecordPre`, `UpdateDelta`, `CancelAfterUs` in `Plugin` | The same names in `SkinNow`, static, by name alone as before | `c7c3eb3` |
| `ForgetSkinNow(actor)`, or a skin's `FrameStamp` filled with -1 | `skinNow.Forget(actor)`, `skinNow.Forget(actor, side)` for one arm | `fc933f1` |
| `KeepSkinFrame`, `PutSkinFramesBack` | `skinNow.Keep`, `skinNow.PutBack`, only for the ghost | `fc933f1` |
| `SkinNow(...)`, the method that works all of a skin's points out | `SkinPointsNow(...)`: `SkinNow` is a class | `4c3d484` |
| `Plugin.FaceDelta`, `Plugin.FaceMoan` and the other poses; `Plugin.FacePreview`, `Plugin.IdleLook`, `Plugin.IdleLooks` | The same names in `FacePoses`, `ExpressionPreviews` and `IdleExpressions`, by name alone as before | `fe11a9c` |
| `Plugin.FaceMotion`, `Plugin.IdlePose`, `Plugin.IdleLids` | Types of their own | `fe11a9c` |
| `FaceAhegao`, `FacePart`, `MixFace` (`ExpressionStyles.cs`) | `FacePoses.cs` | `fe11a9c` |
| `CrouchLevelOf(who)`; `crouchLevel`, `gposeCrouchLevels` or `ActorOne.Crouch` set by hand | `crouching.Level(who)`; `crouching.Set(who, level)`, `crouching.Stand()` for you | `9c150f2b` to `981be2ec` |
| `CrouchLegs`, `CrouchWheel`, `CrouchState` and the constants `CrouchSquat`, `CrouchMost`, `CrouchStep` and the like | `Crouching.Legs`, `Crouching.Wheel`, `crouching.State`; `Crouching.Squat`, `Most`, `Step` | `139f42a1`, `981be2ec` |
| `ReceiveCrouch(remote, json)` | `Crouching.Read(json)` gives the level | `8e237587` |
| `CrouchedJustNow`, `NoteCrouchPosed`, `NoteCrouchShift`, `CrouchedLately`, `CrouchMoved`, `CrouchedHung` | `crouching`: `PosedNow`, `NotePosed`, `Shifted`, `Shifts`, `Moved`, `Hung` | `139f42a1`, `981be2ec` |
| `CrouchOne`, `ApplyCrouch` | `stances.LegsByHand` (`KissLegs.cs`) puts the legs down; `CrouchFrame` goes through everybody. For one: `crouching.Down(who)` | `9c150f2b`, `c35003da`, `139f42a1` |
| `MouthNote`, `HoleNote`, `HoleFitNote`, `ClitNote`; a state made in `mouthStates` for a lick | `openMouths.Note`, `openHoles.Note`, `holeFits.Note`, `openHoles.LickClit`; `openMouths.Lick` | `27c1189c`, `1415dbe6` |
| `mouthStates.TryGetValue(...)`, `holeStates.TryGetValue(...)` | `openMouths.Inside(on)`, `openHoles.Inside(on, which)`, `openHoles.InUse(on, which)`, `openHoles.AllInUse()` | `27c1189c`, `1415dbe6` |
| `MouthMiddle`, `MouthRoom`, `MouthRoomNote`, `ThroatDepthsFor` | `openMouths`: `Middle`, `Room`, `MeasureRoom`, `ThroatDepthsFor` | `27c1189c` |
| `MouthStart(pose, bone, out start)` | `PosedBones.PutBack` if you pose it next, `PosedBones.Start` if you only ask | `54dbd13b` |
| `MouthWrite` | `PosedBones.Write` | `900f9940` to `54dbd13b` |
| `MouthStroke(from, on, speed, inside)`, with `NaN` for a lick | `mouthSounds.Stroke(from, on, speed, inside)`, `mouthSounds.Lick(from, on, speed)` | `27c1189c` |
| `holeCameIn.Enqueue(from)`, `HoleGapeTest(which)` | `openHoles.CameIn(from)`, `openHoles.GapeTest(which)` | `1415dbe6` |
| `HoleAt`, `HoleInner`, `HoleLine`, `MeasuredCanal`, `MeasuredPlug`, `MeasuredOpeningHalf`, `MeasuredOpeningShift` | `measuredSpots`: `At`, `Inner`, `Line`, `Canal`, `Plug`, `OpeningHalf`; `MeasuredSpots.OpeningShift` | `7b245a4d` |
| `MeasuredTip`, `MeasuredTipAsSet`, `MeasuredTipPast`, `TipOut` | `measuredTips`: `At`, `AsSet`, `Past`; `MeasuredTips.TipOut` | `7b245a4d` |
| `dpsShaftMetres.TryGetValue(...)`, `dpsShaftRaw`, `dpsBentAt` | `dpsBender.Metres(who, out ...)`, `MetresRaw`, `BentLately(who)` | `d4fe7836` |
| `DpsLearnTip(who)`, `DpsMeasureAfter(who)`; `dpsTips.Remove(who)` | `dpsBender.Learn(who)`; `dpsBender.ForgetTip(who)` | `d4fe7836` |
| `ApplyDps()`, `ApplyDpsProp()` | `dpsBender.Apply()`, `testToy.Apply()` | `d4fe7836`, `55617d6a` |
| `dpsPropOn = ...`, `dpsPropTug = ...` | `testToy.Toggle()`, `Drop()`, `Drop(side)`; `testToy.Tug(by)` | `55617d6a`, `46bdd251` |
| `DpsPropWorking()`, `dpsPropInto`, `dpsPropDeep`, `PropShaftOf(who)` | `testToy`: `Working`, `Into`, `Deep`, `ShaftOf(who)` | `55617d6a` |
| `RpSpotFor(mouse, ...)`, `DropSurface()`, `SurfaceRests` | `surfaceLook`: `SpotFor(mouse, ...)`, `Drop()`, `Rests` | `a4db59f0`, `2b624409` |
| `surfaceFar`, and setting it | `surfaceLook.HowFar`, `surfaceLook.Saw(camera, place)` | `a4db59f0` |
| `Plugin.SurfaceAt`, `RpFoot`, `RpWide`, `RpTall`; `Plugin.SegmentTo` | The same names in `SurfaceSpots`; in `PlainMath` | `a4db59f0` |
| `BonesOf(who)` | Gone. `SurfaceLook.NearBones(who, spot, within)` goes through the bones where they are | `58da737b` |
| `lineUp != null`, `lineUp?.Partner`, `linedUpFor`, `LineUpFor(who)` | `lineUps`: `Going`, `Partner` (0: nobody), `Placed` (being lined up, or you were), `Has(who)` | `13bdb127` |
| `LineUpThenDps(...)`, `CancelLineUp(say)`, `ResetLineUpOffset()`, `AnimSyncCommand()` | `lineUps`: `Begin(config, ...)`, `Cancel(say)`, `ResetOffset()`, `SyncAll()` | `13bdb127` |
| `animSyncs.Enqueue((a, b))` | `lineUps.SyncSoon(a, b)` | `13bdb127` |
| `alignNudge = ...; AlignNudgeApply()` | `lineUps.Put(nudge, turn)` | `13bdb127` |
| `LineUpHoleShift(...)`, `LineUpShift(...)` | `spotShifts`: `Hole(...)`, `Of(...)` | `13bdb127` |
| `softSnapHard.Enqueue(who)` | `HardAtOnce(who)` | `13bdb127` |
| `DpsSpeedGroup()`, `DpsChainOf(...)`, `DpsSpeedNow(group)`, `DpsOwnSpeed(...)` | `dpsSpeeds`: `Group()`, `ChainOf(...)`, `Now(group, config)`, `OwnSpeed(...)` | `127d128a` |
| `RestoreDpsSpeed()`, `DpsSpeedState(of)`, `ReceiveDpsSpeed(...)` | `dpsSpeeds.Restore(mainConfig)`, `dpsSpeeds.State(of)`, `DpsSpeeds.Receive(...)` | `127d128a` |
| `SequenceBase()`, `WatchedSpeed(who)` | `dpsSpeeds`: `Base(config)`, `Watched(who)` | `127d128a` |
| `SceneAlignAsk(...)`, `ScenePlaceOf`, `ScenePlaceApply` | `sceneAligns.Ask(config, ...)`, `NudgeOf`, `Nudge` | `0353b9b8` |
| `NewArmCould`, `PoseNewArm`, `PoseToldArm`, `PoseGrasp`, `MetArm`, `PreviewNewArm` and the arms' other methods in `Plugin` | The same names, on `arms`. The static ones (`PlaceArm` with the hand's turn, `BendArm`, `ReachArm`, `ArmAsAnimated`, `BlendArm`) by name alone as before | `5b08e684` |
| `Plugin.PutArm`, `Plugin.ArmRise`, `Plugin.ToldArm` and the arms' other types | The same names in `Arms` | `5b08e684` |
| `put.Frame = -100`, `put.Placed = ...`, `rise.At = ...`, `MoreArmExamples = ...` | `put.Afresh()`, `put.Asked()` and `Came(placed)`, `rise.To(...)`, `UseMoreArmExamples(...)` | `14a30e2e` |
| Something else that poses an arm, asked about in `ArmFree` (`ArmMeet.cs`) | `ArmsTaken.Free` | `5b08e684` |
| `Body.PreSkeleton`, compared by address | `Body.PreRig`, compared with `Skeletons.Of(pose)` | `e5a2e855` |
| `WarmMethods` in `Warm.cs`; the sway of a hand held up in `HandSigns.cs` | `WarmList`; `HandLife` | `5b08e684` |
| `ApplyRemoteToys()`, `ApplyRemoteClamps()` | `toysOnBodies`: `PoseToys(runs, others, now)`, `PoseClamps(runs, now)` | `ce1c7b68` |
| `ToyReactAlone(run, now)`, `VibeSound(...)` | `toysOnBodies`: `React(run, now)`, `VibeSound(...)` | `ce1c7b68` |
| `toyTrembleAt.TryGetValue(...)`; `toyNippleRest.Remove(who)`, `ringSkins.Remove(who)` | `toysOnBodies`: `Trembles(who, now)`; `ForgetSkin(who)` | `6a5583ba`, `ce1c7b68` |
| `Plugin.PutToyBone`, `PutModelBone`, `HideToyBones`, `ToyFrame`, `RemoteLook`, `RemoteToySlot`, `RemoteVibe` and the other kinds | The same names in `RemoteToyModels`, by name alone as before | `ce1c7b68` |
| `KissLean(...)` with `kissLegsLick`, `kissLegsAt`, `kissBobStroke` and the like set before it | `leaning.To(who, new Lean(...))`, all of it in the argument | `28ef0541` to `381b7d93` |
| `KissMouthWorld`, `KissLipsOf`, `KissLipsBase` | `leaning`: `Mouth`, `LipsOf`, `LipsBase` | `381b7d93` |
| `kissLipsSteady.Remove(who)`; looked into for this frame's lips | `leaning.Forget(who)`; `leaning.LipsNow(who)` | `381b7d93` |
| `Plugin.KissUnit`, `Plugin.KissMouth` | The same names in `Leaning`, by name alone as before | `381b7d93` |
| `Plugin.KissLegs`, `Plugin.KissSide`, `SideSolve`, `SideReach` and the other `Side...` | `KissLegs` is in `KissShape` (`KissLegs.cs`), by name alone as before. The `Side...` ones are gone: APE works the legs out (`Ape.Posing.BodyReach`), for a kiss shared between two as well | `d47ecf54`, `32af2a5e`, `4488e421` |
| `CarryReachOnce(pose, body, scratch, ...)` | The set of bones it touches in place of the scratch | `f4e2437c` |
| `MoanImpact(...)`; `moanPeaks.Enqueue(...)`; `moanPace`, `moanPaced` set | `voices`: `Impact(...)`; `Peak(who, start, receiver)`; `Pace(group, often, coming)`, `Unpace()` | `a4a05b8f` |
| `VoiceMaleOf(who)`, `HeadWorld(who)`, `faceActivity` | `voices.MaleOf(who)`, `Voices.HeadAt(who)`, `voices.Activity` | `a4a05b8f` |
| Somebody new who should moan, added to `inIt` in `UpdateMoans` (`Moans.cs`) | The same place, `UpdateMoans` in `Plugin.cs` | `a4a05b8f` |
| `CountImpact`, `CountSuck`; `config.StatStrokesGiven++` with `statsUnsaved = true` | `tally`: `Impact`, `Suck`, `Stroke` | `a4a05b8f` |
| `PlayPlap(...)`, `PlapSettingsOf(who).Echo`, `PlapState`, `ReceivePlap` | `plaps.Play(...)`, `plaps.Echo(who)`, `Plaps.State`, `Plaps.Receive` | `a4a05b8f` |
| `MoanState`, `ReceiveMoan` | `Voices.State`, `Voices.Receive` | `a4a05b8f` |
| `IpcTry(name, body, otherwise)`, `ipcGposeOff.Add(...)`, `Func1` to `Func4` in `RegisterGposeIpc` | `ipcGates.Add(name, body, otherwise)`, `AddList`, `AddAction`; an event's own `try` with `IpcGates.Failed` | `59338f06` |
| `IpcInGpose`; `Framework.IsInFrameworkUpdateThread` in what a gate calls | `Client.IsGPosing`; nothing, the gate looks | `59338f06` |
| `text.Append(XState())` in `HandsState`; `HandsState(without)` | A line in `MakeStateOut`; `stateOut.Write(without)`: [architecture.md, 5.11](architecture.md#511-your-state-going-out-a-pairs-arriving) | `ac00ed40` |
| `duoState`, `duoState = null` | `pairEmotes.CurrentDuo`, `pairEmotes.Stop()` | `0bbb9bed`, `09b93e3f` |
| `CageOf(who)`, `ApplyDangle`, `HairStart`, `KnotState` | `cages.CageOf(who)`, `dangles.*`, `hairFalls.*`, `Knots.*` | `bc45172e` |
| `WearIdleFace(id)`, `KeepFaceForPhone()`; `crowdShown` | `wornFace.Wear(id)`, `wornFace.KeepForPhone()`; `phoneCrowd` | `5cb90484`, `bb892a2e` |
| `ownObjects.Make(out var made)` | `ownObjects.Make(out var made, out var crowded)`; `crowded` isn't null: no room for a skeleton, ask again later | `55e12f30` |
| `StopsWhileTyping(combo)` | `StopsWhileTyping(combo, ModsDown())` | `c71e4d32` |
| `SettingsWindow.X`, `OptionsWindow.ToolButton`, `PanelX(...)` | `Look.X`, `Look.ToolButton`, `Look.PanelX(...)`; `MainTiles`, `PluginInfo`, `GposeActions`, `SoundOptions` for what isn't drawing | `89c55d6b`, `5227a8f8` |
| `class MyWindow : ZoomWindow` with `base(plugin, name, flags)` | `class MyWindow(Plugin plugin) : ZoomWindow(name, flags)` | `d2fff7ed` |
| `SharpFonts.PushIcon(); ... ImGui.PopFont();` | `using(SharpFonts.Icon()) ...` | `14ce409b` |
| `hold.Releasing = true;`, with or without `LetPartGo(hold)` | `hold.LetGo(HandRelease.…)`, the reason that fits. Compare with a neighbour of the same kind: some reset the pull, some don't | `517dacdf` |
| `hands[side] = hold`, `hands[side] = null`; `gposeHands`, `parkedHands` | `hands.Take(side, hold)`, `hands.Drop(side)`; `holds.Others`, `holds.Parked` | `31e97cf6` |
| `handsScoped = ...; selfScoped = ...; try { } finally { }` | `using(new Acting(slots, actor).Begin()) { }` | `1e4f0460` |
| `new HandHold { ... }` | The method for the way it starts: `HandHold.TakeHand(...)`, `.ForDps(...)` and so on | `731ac0ed` |
| `hold.ClickedVertex`, `hold.HasChain`, `hold.SlapHit`, `hold.Told` and most other fields | In a part: `hold.Spot.ClickedVertex`, `hold.Grip.HasChain`, `hold.Strike.SlapHit`, `hold.Arm.Told` ([architecture.md, 5.62](architecture.md#562-holds-who-has-each-hand)) | `2d6509f0` to `f33d8741` |
| `whose.X`, `gposeSettings`, `gposeStyles`, `gposeEditing`, `configOverride` | `actorSettings.Own(who)`, `.StyleOf(who)`, `.EditedActor`, `.Editing` ([architecture.md, 5.63](architecture.md#563-actorsettings-whose-settings-somebody-goes-by)) | `4a6033fb`, `360fd797` |
| `config` in what a DPS page draws; `ResetIcon("Name")` | The `config` the method is handed; `ResetIcon(config, nameof(Settings.Name))` | `ae2ddad0`, `bbed17ae` |
| `else if(arg.Equals("word", ...))` in `OnCommand` | A row in `CommandTable` and a case | `ee7879cc` |
| `ApplyPhones`, `ApplyCrowd`, `HandsAfterPhones`, `ApplySigns` at the end of `ApplyLeashes`; its set `posed` | Steps of their own in `Frame.cs`; `HeldStandIns`: `Add`, `Done` ([architecture.md, 5.8](architecture.md#58-our-own-objects)) | `1f45860e` |
| `ApplyHandSet` and what poses a hand; an `hkaPose*` handed on | `handPoser.*`, `placedHands.*`; a `PoseView`, which an `hkaPose*` turns into by itself. `.Live` for the game's own calls | `e91ad854`, `aa46511c` |
| `rpItems`, `RpClear()`; a line of yours where a prop is taken or gone | `props.All`, `props.Clear()`; a line in `HearProps` (`Plugin.cs`) | `708e25a7` |
| `tipsy`, `tipsies`, `caffeine` | `tipsiness` | `e422aed1` |
| `TimelineNowOf(who)`, `TimelineGroup(who)`, `dpsSpeeds.ChainOf(who)` | `playing.TimelineNowOf(who)`, `Playing.TimelineGroup(who, scene, copy, withPartner, watchedLead)`, `DpsSpeeds.ChainOf(scene, who, withSelf)` | `4e166d38`, `2d8bf8a5` |
| `APair(...)`, `AnActor(...)` in a class of its own | `Names.APair`, `Names.AnActor`, by name alone; `Who` and `AsOf` from `names` | `b14b4f69` |
| `BellyFillAdd(...)`, `JiggleSlap(...)`, `Flinch(...)`, `ToyFeelings` | `bellies.BellyFillAdd(config)`, `jiggles.*` | `028b427c`, `49de296d` |
| `ToyHitNote(...)`, `StopToys()`, `toyLink` | `ownToys.ToyHitNote(...)`, `ownToys.StopToys()`; the link is nobody else's | `f3c109a0` |
| `testClone`, `RemoveTestClone()`, `faceRecord` and other fields of the recorders | `copyForTests.Address`, `.Is(who)`, `.Stop()`; `faceRecorder` | `472fefe4`, `2ed35907` |
| `DpsState()`, `RemoteToyState()`, `ClimaxSyncState()`, `FluidSyncState()`; `JiggleState(config)`, `ReactState(config)`, `TipState(config)`, `CumStyleState(config)` (`FluidLooks.State` now), `PenisSoftState(config)`, `Plaps.State(config)` | The same names, with the `StringBuilder` they write into as the first argument. The first two of the jiggle are `jiggleSync.JiggleState` and `JiggleSync.ReactState` now | `48c69c13` |
| `lastSentState`, `lastStateAt`, `stateLookedAt`, `StateBytes` and what else `SendHands` kept | Inside `StateOut`; `Anew()`, `Again()`, `StateOut.Bytes` | `ac00ed40` |
| `F(v)` in a writer | `text.Number(v)`: the same digits, no string made | `48c69c13` |
| A place in the middle of `ApplyHandSet`; its locals `palmTarget`, `palmFace`, `fingerWay`, `grip`, `touch` and the like | One of its parts; `solve.PalmTarget`, `solve.PalmFace` and so on, and `set.BodyUp`, `set.Touched` for what goes for both hands: [architecture.md, 6](architecture.md#how-a-set-of-hands-is-posed) | `665a99ba` to `caef36f2` |
| `tubeOn = true; tubeAt = ...; tubeDir = ...; tubeRadius = ...`; `TubeDistance(q)`, `TubeRadiusAt(q)` | `solve.Tube = new Tube(at, dir, radius)`; `tube.Distance(q)`, `tube.RadiusAt(q)` | `0bc1d773` |
| `contactOn = true`; `contactAt.Add(...)`, `contactNormal.Add(...)`, `contactVersion++`; `SkinGap(q)`, `SurfaceAround(...)` | `solve.Contact`: `Touch()`; `Add(at, facing)`; `Gap(q)`, `Around(...)` | `6f0d68aa`, `f862c1ba` |
| `wrapHold = null; tubeOn = contactOn = false;` before a fist or a grip of your own | Nothing: `GripFingersPose` and `PoseFingers` wrap only for the hand they are handed last | `485a5b03` |
| `WrapFingers(body, pose, side, touched, hold)` with its `if` and its `Time` | `WrapFingers(solve)` | `485a5b03` |
| `SurfaceAnchorNow(hold, toMine, turnToMine, ...)`, `AnchorNow(...)`; `SeatHand(hold, ...)` | `SurfaceAnchorNow(solve, ...)`, `AnchorNow(solve, ...)`; `SeatHand(solve.Contact, hold, ...)` | `f862c1ba` |
| `ShaftRing(at, along, band, ...)` (`SkinPoints.cs`) | Nothing: nobody asked it. The leash's `ShaftRing` stays | `f862c1ba` |
| `WantLeashActor`, `LeashActorOf`, `MinionPose`, `StandInChecked`, `IsVisible`, `SetTransparency`, `PlaceStandIn` and the root's place, turn and size, one after the other; `FloodStandIn` | `StandInFor(holder, slot, look, at, size, fade, out var stand)` | `e207ed9a` to `d476b759` |
| `PutStrandBone(pose, bone, standAt, toModel, standScale, ...)`, `PutFluidTubeBone`, `PutDroolBone` | `PutTubeBone(stand, bone, spacing, ...)`. A strand's bone is `StrandBoneBase + bone` | `687a177d`, `ef8213ff` |
| `PutShotBone`, `FoldBlobs`, `FoldTubes` with a pose, a place, a turn and a size | The same names with the `StandInFrame` | `ef8213ff` |
| `DemoThrustNote`, `DemoStrokeNote(hold)`, `DemoFingerNote(hold)` | `dpsSounds`: `Thrust`, `Stroke(...)`, `Finger(...)`; the caller says whether it is a finger, and whether it strokes | `a4a05b8f` |
| `DpsSoundPlay(0, DpsHeartSound, ...)` | `dpsSounds.Heart(volume)` | `a4a05b8f` |
| `DpsSoundSettings`, `DrawMoans`, `SoundFarSlider`; `OptionsWindow.SoundLit` | `soundRows`: `Own`, `Moans`, `Far`; `DpsSoundRows.Lit` | `2fc2b30a`, `a4a05b8f` |
| `MoanTakes(family)`, `Plugin.HeardWithin` | `VoiceTakes.Count(family)`, `Sounds.HeardWithin` | `a4a05b8f` |
| `DemoWhen`, `DemoSound`, `SoundDemoSet`: sets of several kinds, by speed, for going all the way in or out | Nothing: no sound went by them. `SoundDemoSet` was in no setting | `a4a05b8f` |
| `WantRpModel(owner, slot, look)`, `RpModelOf`, `RpIsLoose`, `DisposeLoose` | `propModels`: `Want`, `ModelOf`, `IsLoose`, `End` | `4432efd3` |
| `RpReady()`, `RpPaths(key)`, `RpType(type)`, `RpBigType(type)`; `RpPack()` | `propPack`: `Ready`, `Paths`, `Has`, `Big`; `PropPack.Open()` | `4432efd3`, `ba0d7740` |
| `rpRigs`, `rpProblem`, `rpFolder`, `rpLooks` | `propPack`: `Rigs`, `Problem`, `Folder`, `Looks` | `4432efd3` |
| `ModelPose`, `ModelShown` in `Plugin` | The same names in `DrawnModel`, by name alone as before | `4432efd3` |
| `TypePart`, `SkinPart`, `HandlePart`, `LookKey`, `FileNameOf` in `Plugin` | The same names in `LookKeys`, by name alone as before | `dd37b9f5` |
| A model and the stand-in there may be, handed on side by side to pose a prop (`RpPutBones` and others); `((DrawObject*)model)->IsVisible = ...` | A `Posable` from `propModels.By(owner, slot)`: `Pose`, `Body`, `Show`, `Place`, `Posed` | `76f51ddb` |
| `ElbowDragged(...)`, `ElbowToward(...)` | An `ElbowPulls`: `Take`, `Goes`, `Pulled`, `Kept` ([architecture.md, 5.37](architecture.md#537-elbowpulls-an-elbow-dragged-with-the-mouse)) | `434621c0` |
| `Arms.ArmJoints` | `ArmJoints`, a type of its own | `7b5463d6` |
| `SwingWrap`, `SwingBetween` in `Plugin` | The same names in `PlainMath`, by name alone as before | `7b5463d6` |
| `ScreenWays`, `ScreenMove`, `PhoneHandleProjection` in `Plugin` | The same names in `handleScreen` | `c98d7ea2` |
| `BulgeBone`, `TwistArm`; `SignJoints`, `SameFinger`; `Degrees` in `Plugin` | The same names in `BoneShape`, `FingerShape` and `PlainMath`, by name alone as before | `d6351efe`, `7dad24b1` |
| `PoseSignFingers(...)` where the hand's frame is known already | `PutFingers(..., f, n, sAxis, touched)` | `4ca2eaa4` |
| `TryGetAuthorizedOwner(code, out who)`, `syncPeers`, `syncUid`; `sync != null` | `pairRoster`: `OwnerOf`, `Peers` or the roster itself, `Uid`; `serverLink.Active` | `35873055` |
| `AutoPrefFor`, `AutoPrefMake`, `AutoPrefAs`, `AutoPrefForUid`, `AutoPrefMakeForUid`; `PinDays` | The same names in `pairList`; `KnownCodes.PinDays` | `35873055` |
| `typingNow`, `ComboDown(combo)`, `PanicKeyDown(combo)`; `combosSet` | `keys`: `Typing`, `Down`, `PanicKeyDown`; `Binds(key)`. `CapturingKey` and `Capturing...` are `keys.Capturing` | `9d238872` |
| `carryKeyWas`, `leashKeyWas` and the other five | `keys.ReadCommands()`, once a frame | `6159dc1d` |
| `fightOn`, `fightMe.Down`, `FightActive`, `FightState(text)` | `fight`: `On`, `Down`, `Active`, `FightState(text)` | `16834cb3` |
| `remoteToyFelt`, `toyRuns`, `UpdateRemoteToys()` | `toyRemote.Felt`, its runs (borrowed, not kept), `remoteToyWindow.UpdateRemoteToys()` | `72c5ea99` |
| `kissWeight`, `kissDone`, `KissDone(...)`, `kissTarget` | `kissing`: `InPose`, `Weight`, `Count`; `kissBones`: `Moved`, `KissDone`; `kissControls.Mine` | `300930f2` |
| `hugOn` | `hugging`: `Target`, `Start()`, `End()` | `fb4d383d` |
| `OralSetOf`, `OralLickOf`, `OralOnPussy` | `oral`: `SetOf`, `LickOf`, `OnPussy`; `Oral.SettingsOf` | `d285d138` |
| `myDps`, `DpsHoleWorld(...)`, `DpsHoleFor(...)` | `dps`: `With`, `Has`, `Count`; `holeSpots`: `World`, `For` | `ae43bfa8`, `633dd928` |
| `PenisModeOf(who)`, `softStates` | `penisModes.PenisModeOf(who)`; `shafts` is asked for what was drawn | `3a904b3f`, `07002b6e` |
| `Plugin.inBoneUpdate` | `Skeletons.inBoneUpdate` | `3a904b3f` |
| `PenisTipWorld(...)`, `climaxMoved` | `shaftOpening.PenisTipWorld(...)`; `climaxes.Of(who)`, `Touched()` | `1bc399eb`, `8f5f531e` |
| `characterSign`, `mySign` | `signSelection`: `Mine`, `Raise`, `PickSign`, `PhoneSign` | `40e65e71`, `16778cb8` |
| `signWeight.ContainsKey(who)`, `signArms` | `signs.InSign(who, side)`, `HasSignArm(who, side)` | `40e65e71`, `16778cb8` |
| `led.ContainsKey(who)`, `led[who]` | `leading.IsLed(who)`, `Leads(who)`, `SpotOf(who)`; to change: `YankStep`, `TurnLedTo`, `ForgetLed` | `f0222efa`, `45ba26fa` |
| `leashLines`, `leashCarry` | `leashes`: `Snapshot()`, `Count`, `Carrying`, `PutAway`, `TakeOff` | `3ad82ee0`, `7615ed6b` |
| `cuffs`, `carryWeight`, `leashFistPosed`, `frontArmWeight` | `leashArms`: `Cuffed`, `Carrying`, `Fist`, or `ArmBusy` for all of them | `3f548819` |
| `KeptFluid.Needs`' five functions, `RemotePlayer.Liquids.KeptIn` | `KeptFluid`'s events; inside `KeptFluidSync` | `922e06fc`, `a9e9055f` |
| `PassedOut(who)`, `outCold.Contains(who)`; `OutNow`, `outColdMe` | `PassedOut.Is(who)`; `PassedOut.Me` | `43943868` |
| `OutLetsGo()`: a line in it for what ends as you pass out | A row where `passedOut` is made in `Plugin.cs` | `43943868` |
| `RpHelpSpot(on)` | `on.Spot` | `b064ed9` |
| `LockCameraZoom(...)`, `KeepCameraZoom` and the lines about the zoom after a wheel | `cameraZoom`: `Tick`, `LetGo`; `Keep`, `Forget`, `Turned`, `PutBack` | `7174c863` |
| `CameraLookYaw`, `FirstPersonCamera`, `CameraInHead` | `GameCamera.LookYaw()`, `GameCamera.FirstPerson()` | `15fd7b67`, `9fe6a5dd` |
| `CameraYaw(...)`, `YawFromCamera(...)` | `cameraWay.Yaw(...)`, `CameraWay.Facing(...)` | `2f1e9e9b` |
| `ApplyPovHead`, `PovHeadBack` | `povHead.Apply`, `povHead.Back` | `9fe6a5dd` |
| `PovHidden`, `PovUnhidden` in `Plugin` | The same names in `HiddenHead`, by name alone as before | `9fe6a5dd` |
| `FreeCamOffWhileHoldingHands` | `cammyFreeCam.Off` | `4362b1a6` |
| `HoldPhoneCamera`, `ReleasePhoneCamera`, `SetPhonePivot`; `phoneCamHeld`, `phonePivotKnown` | `phoneCamera`: `Follow(view, out fresh)`, `Release`; `Held`, `OnPhone` | `924814ce` |
| `EnsurePhoneCameraHook`, `StopPhoneCameraHook`; `EnsureFlipCameraHook` | `phoneCamera.On`, `phoneCamera.Off`; `phoneFlipCamera.On` | `924814ce`, `64196ee0` |
| `FindCameraSweep`, `PhoneCollision(on)` | `phoneCollision.Find`, `.Set(on)`, `.Off` | `1a5021b3` |
| `EnsurePhoneMouse`, `StopPhoneMouse`, `TakePhoneWheel`; `crouchWheelWanted`, `crouchWheel`; `selfieMouseBlock`, `phoneRightClicks` | `phoneMouse`: `On`, `Off`, `TakePhoneWheel`; `WheelForCrouch`, `CrouchHasWheel`, `TakeCrouchWheel`; `KeepRight`, `TakeRightClicks` | `571ddda2` |
| `TakePhonePhoto`, `StepPhoneSnap`, `StopPhoneSnap`, `OpenPhotos`, `Snapping`; `PhotoKeyTick`, `photoHeld` | `phoneSnap.Take`, `.Step`, `.Off`, `PhoneSnap.OpenFolder`, `phoneSnap.Taking`; `photoKey.Tick`, `.Held` | `dc511694` |
| `phoneAspect`, `PhoneShotAspect`, `PhoneShapes` | `phoneShape.Screen`, `phoneShape.Aspect`, `PhoneShape.All` | `d199bf76` |
| `DrawPhoneText`, `EndPhoneText`, `WrapPhoneText` | `phoneCaption.Draw`, `phoneCaption.End`, `PhoneCaption.Wrap` | `d199bf76` |
| `PlacePhoneLight`, `RemovePhoneLight`, `PhoneLit` | `phoneLight`: `Place`, `Off`, `Lit` | `d199bf76` |
| `WrapAngle` in `Plugin` | `WrapPi` in `PlainMath`, by name alone | `26ca6480`, `c781dc25` |
| `FaceImpact`, `FaceDrive`, `FaceVoice` | `faces.Impact`, `faces.Drive`, `faces.Heard` | `fc238547` |
| `faceMoods.TryGetValue(who, out var mood)`; "in a DPS or kissing" asked of it; `foreach` over it | `faces.Of(who) is { } mood`; `faces.Busy(who)`; `foreach` over `faces` | `fc238547` |
| `faceWrites` for the head's shift, a corner of the mouth, the lower lip | `faces.HeadShift(who)`, `.Corner(who, side)`, `.LowerLip(who)`; `.ForgetShift`, `.TakeOff` | `fc238547` |
| `WearFace` | `faces.Step` for everybody. Its parts are the methods of `FaceWork` | `bc3d4573`, `fc238547` |
| `Flash(mood, ...)`, `FlashEnvelope(mood, now)`, `PrevFade(mood, now)` | `mood.React(...)`, `mood.FlashEnvelope(now)`, `mood.PrevFade(now)` | `2deb9d14`, `fc238547` |
| `myFace = id; myFacePlays++`; `StopFace()`; `myFace != 0`; `Faces()`; `faceIndex` | `heldFaces.Wear(id)`; `.Stop()`; `.Mine != 0`; `.All()`; `.IndexOf(id)`, -1 for none | `04d7809e` |
| `ApplyFaces`, `ReleaseFaces`, `FaceState`, `ReceiveFace` | `heldFaces`: `Apply(mine)`, `Release`, `State(phoneUp)`, `Receive` | `04d7809e` |
| `SelectExpression`, `exprDemoAsk`, `ExpressionDemoOn` | `faces.Demo`: `Select`, `PlayAll`, `Stop`, `On` | `2deb9d14` |
| `UpdateFacePoseExport` | `facePose.Update` | `0a93a3ce` |
| `IdleFaceState()` | `IdleFaceState(settings, phoneUp, phoneFace)` in `FaceSaid`, by name alone | `fc238547` |
| `FaceOver(who, mood)` of `PropFaces` | `FaceOver(who)`. With something in the mouth the faces leave it out themselves | `fc238547` |
| `Plugin.RpHowOf` and the other statics of `RpGrip.cs` and `RpTopHold.cs` | The same names in `GripWork`, by name alone as before | `0075f30` |
| `Plugin.RpHow`, `Plugin.RpHoldKind`, `Plugin.RpHandForm`, `Plugin.RpGripped` | Types of their own, `RpGrip.cs` | `0075f30` |
| `RpLookTo(who, at, seconds)` | `propFaces.Heads.LookAt(who, at, seconds)` | `c4f3752`, `97d2abb` |
| `rpLips.TryGetValue(who, out var mouth)`; `foreach` over `rpLips` | `propFaces.Mouths.LipsOf(who) is { } mouth`; `propFaces.Mouths.Known` for who there is | `c4f3752`, `97d2abb` |
| `RpFaceOf`, `RpFaceFor`, `RpFaceOver`, `RpFaceLayers`, `RpFaceTakes` | `propFaces.FaceOf`, `FaceFor`, `FaceOver`; `PropFaces.Layers`, `PropFaces.Takes` | `c4f3752`, `97d2abb` |
| `RpMouthWanted`, `RpLipsFor`, `RpHangOf`, `RpTiltHead`, `RpThroats` | `propFaces.Mouths.Wanted`, `LipsFor`, `HangOf`; `propFaces.Heads.Tilt`; `propFaces.Throats` | `9c17171` to `97d2abb` |
| `rpHeads.Remove(who)` and the like, one map after another | `propFaces.Forget(who)`, `propFaces.Clear()` | `9c17171` to `97d2abb` |
| `PenumbraStartListen`, `PenumbraStartUnlisten`, `OnPenumbraStart` | `PluginStarts.Listen`, `PluginStarts.Unlisten`, for Glamourer and Customize+ too | `0d2df80`, `0d0e7af` |
| `ActorLookRenew`, `UpdateActorLook`, `ActorLookCheck`, `ActorModsAgain`, `ActorLooksAgain`, `GlamourerForget`, `LookOfYou` in `Plugin` | `actorLooks`: `Renew`, `Update`, `MakeSure`, `PenumbraStarted`, `OthersStarted`, `Forget`, `LookOfYou` | `a5d220c`, `ee342ff` |
| `ActorLookDrop` and `GlamourerForget` after it; `actor.Look = new ActorLook { ... }` | `actorLooks.Off(actor)`; `actorLooks.Put(actor, ...)` | `ee342ff`, `650cb0d` |
| `ActorCopyAnim`, `ActorFreeAnim`, `ActorAnimOver`, `UpdateActorAnims`, `ActorAnimWatch`, `ActorAnimsListen`, `ActorAnimsUnlisten`, `ActorLendKnown`, `ActorLendApply`, `AnimsOfNow` | `actorAnimations`: `Copy`, `Free`, `StartOver`, `Update`, `Watch`, `Listen`, `Off`, `LendKnown`, `Lend`, `LoadedNow`; kept in it each frame: `Keep` | `a5d220c`, `ee342ff` |
| `MeasuredUnrecorded` | Nothing: it was there for people left over in the old list | `4d7fb78` |
| `skins`, `skinUpgrades` | `Skin(actor)`, `SkinBeingRead(actor)` | `52c578d`, `04a850f`, `1680c6b` |
| `Signature(actor)` | `Worn(actor)`; null: not looked at yet | `e8afe73` |
| `RequestSkin`, `ReadSkin`, `LoadSkin`, `ModelFiles`, `ReadModelBytes`, `RequestSurface`, `RequestCreatureSkin` and what belongs to them in `Plugin` | `SkinLibrary`: `RequestSkin`, `RequestSurface` and `ModelFiles` by the same names, the reading is APE's (5.99 in `architecture.md`). `RequestCreatureSkin` is in `CreatureSkins`. Those used outside by name alone, as before | `37bf362`, `258cf03` |
| `Measured...` and `RequestMeasure`, `PenisShown` in `Plugin` | The same names in `MeasuredBodies` and `PenisMeasure` | `0194564` |
| `DpsAnal(from, on, which)` | `scene.Dps.Anal(from, on, which)` | `285539f` |
| `FightDummyStart`, `UpdateFightDummy` | A fight with an actor of yours: `FightSparring.cs` | `aa43b20` |
| `UpdateClimaxBeat`, `HeartbeatPreview` | Nothing. The pace is in `DpsSounds.cs` | `57a0c8c` |
| `StopPet`, `MinionHover`, `UpdatePetPick`, `ApplyPet` | Nothing: petting minions was commented out at its only call | `823be19`, `31cd34c` |
| `ShowGameUi` | Nothing | `224f9d9` |
| `EmitterWorld`, `FreeShotPieceIndex` | Nothing: neither was reachable | `86c6240`, `d7dc541` |
| `CollideObstacles`, `CollideWith`, `CollideShapeOf`, `UpdateCollideBodies` and the other `Collide*` | Nothing | `850081d` |
| `CumStart...`, `shotPieces`, `cumUntil`; `FloodStart(...)`, `StringDripStart(...)`, `DripTestStart(...)` | `shots.*`, `shots.Until`; `flood.FloodStart(...)`, `strings.StringDripStart(...)`, `drips.DripTestStart(...)` | `149f6031`, `66f8d3bc` |
| `squirtLoop`, `milkLoop`, `fluidPicking = 1` | `jets.LoopJet(...)`, `jets.StartJet(...)`; `fluidPick.PickFluid(1, config)`, with the settings the page shows | `07551cfd` |
| `droolPick = new DroolPick { ... }`, `droolPick = null` | `drool.PickSpot(who, tongue, yours)`, `drool.StopPicking()` | `7da113da`, `e3870ddf` |
| `walkTarget = ...`, `walkFacing = ...`, `carriedLocked = ...` | A part of the `WalkOrder` that `Following.Tick` gives; `walker.Stop()` | `11932f14`, `4ee1a0ae` |
| `CloneOf(who) != null`, a loop over `npcClones` | `companions.IsCopy(who)`, `.HasCopy(who)`, `.CopyOf(who, ...)`, `.RealOf(copy)` | `cf26ddbc`, `e6e70543` |
| `WrapAngle(a)` | `WrapPi(a)` | `c781dc25` |
| `toyInHand[side]`, `ToyboxTaken()`, `ToyStandInActor(who)` | `toybox.HeldIn(side)`, `toyPosing.Taken()`, `toyPosing.IsStandIn(who)` | `9bac5c1c` |
| `rpArms.TryGetValue((who, side), out var arm)` | `propHands.RpArmOf(who, side) is { } arm`. To change one, a method of `PropHands` | `e514902b`, `688404aa` |
| `rpSaid = "..."`, `RpFreeHand(...)`, `props.Equip(..., out rpSaid)` | `propDoings.Say("...")`, `propDoings.FreeHand(...)`, `propDoings.Equip(...)` | `dc39714b`, `007e34f8` |
| A field for one more thing that waits for a model | A kind in `PropWait` | `1ec0670d` |
| `carryPosed.Contains(who) \|\| carryCarriers.Contains(who)` | `scene.InCarryPose(who)`; only the carried one: `scene.CarryMoved(who)` | `05e9a14f` |
| `carries`, `carriedByOwner`, `CarryOf(who) != null` | `carrying.CarryCount`, `carrying.CarriedBy`, `carrying.CarryInvolves(who)` | `6a39ce50`, `1140f6b3` |
| `remote.PhoneUp`, `remote.LeashLines`, `remote.Wanted` and every other field of a pair | `remote.Phone.PhoneUp`, `remote.Leashes.LeashLines`, `remote.Grabs.Wanted`: the part is the feature's, the name as it was | `0ff240a9` |
| `remote.Owner = actor`; `remote.Owner = 0` | `remote.ShowOn(actor, copy)`; `remote.ClearOwner()` | `dd9de886` |
| `Part("...", ...)` in `ReceiveState` | A line in `MakeStateIn` | `f1c183c1` |
| `ConsentPrompt(...)`, `HandsAgreed(...)`, `KissAccepted(...)`, `DpsOkFrom(...)` and the rest of what allows or refuses | `consents.` before it. A new "once" goes into `Consents` with its `ConsentKind`, never into a feature | `3ba1bcb1` |
| `dpsOnce.Add(uid)` and the like after an answer | `consents.RecordConsent(kind, answer, uid, name)` | `48396ca1` |
| `HoldKindFor(...)`, `HoldPoseTick()`, `HoldKinds` | `holdPoses.KindFor(...)`, `holdPoses.Tick()`, `HoldPoseData.HoldKinds` | `56cdd82a` |
| `AnimHeld(who)`, `AnimByOther(who)`, `AnimOn` | `animationSync.` before it | `9be242b2` |
| `Time("...")`, `perfOn` in a class out of `Plugin` | `perf.Time("...")`, `perf.Measuring` | `a298c061` |

`57a0c8c` took out members that nothing named. Among them: `AnyModelPoint`, `BodyScaleOf`, `CopyBodyScale`, `RestoreBodyScale`, `DistanceToPiece`, `DpsPropPlaceFor`, `DpsSectionLabel`, `DpsSlide`, `DrawExpressionBar`, `GripWidth`, `HandGrowNow`, `HandTarget`, `HighballFizz`, `HoldKindExact`, `HoldStepOf`, `LeashAttached`, `LitHeader`, `LiveSlotUsed`, `MouseRow`, `PresetWayAround`, `PussyTaken`, `QuickCatalogForget`, `ReadRpProps`, `ReceivingMouth`, `RefreshDripLook`, `StepFace`, `TitsHeadPut`, `TitsHeadRead`, `ToSegment`, `ToySkinFor`, `UndressGoesWith`, `WrapJoint`. If your branch calls one, bring back that one member in its own commit.

## 6. Old call or habit, new one

The examples are from `main`, shortened where marked with `...`.

### Settings

| Before | Now |
|---|---|
| `Interface.SavePluginConfig(mainConfig)` | `Save()` |
| `Save()`, and the file is expected to be there | `Save(); store.Flush();` |
| `if(config.Version < 52) { ... }` | A named entry in `Migrations.Named` |
| Deleting a setting nothing reads | Leave the field |

- `Save()` only marks the settings as changed. They are written off the game's thread, 1 s after the last change and 10 s after the first at most.
- `store.Flush()` writes now, on the game's thread. Use it only where a loss matters:

  ```csharp
  // Sync.cs
  config.SyncKey = ...; Save(); store.Flush();   // (at once: the server knows you by it from here on)
  ```
- Never call `SavePluginConfig` or `GetPluginConfig`. The store keeps fields it doesn't know (`Settings.Unknown`), so a newer version's settings survive an older one. Those two calls lose them.
- `Version` stays at 51. Two versions apart from each other had used the same number for different steps, so new steps go by name. A step may run twice and must not mind.
- Saved fields that nothing reads stay, because an older version still does: `PhoneEyesByGame`, `PenisCollides`, `PenisBendMost`, `CumDistance`, `ToyClears`, `ClimaxSound`, `ArmRebuild`, `AvoidBody`, `ElbowFlip`, `ArmClearance`, `DelayedFollowDrawn`.

### Hooks

Before:

```csharp
setPositionHook ??= Interop.HookFromAddress<SetPositionDelegate>((nint)GameObjectStruct.Addresses.SetPosition.Value, SetPositionDetour);
```

Now (`HeldPlayers.cs`):

```csharp
private readonly GameHook<SetPositionDelegate> setPositionHook = new("set position");

if(setPositionHook.Ready(now, () => Found(GameObjectStruct.Addresses.SetPosition.Value), SetPositionDetour) && ...

private unsafe void SetPositionDetour(GameObjectStruct* obj, float x, float y, float z) {
    try {
        if(HeldSetPosition(obj, x, y, z)) return;
    } catch(Exception ex) { HookFailed("set position", ex); }
    setPositionHook.Original?.Invoke(obj, x, y, z);
}
```

- The game can call the function on another thread before `HookFromAddress` has returned. `Original` makes that call wait, 2 s at most.
- Ours is inside the `try`. The game's own function is called outside it, once.
- `if(walkHook != null)` is `if(walkHook.IsOn)` now. The field is never null.
- A `...HookFailed = true` goes: `Ready` rests and tries again.
- All members: [architecture.md, 5.5](architecture.md#55-hooks-gamehooks-and-gamehook).

### The frame

| Before | Now |
|---|---|
| `Step("rp props", ..., failed)` in `DrawFrame` | `new("rp props", run, failed)` in a list in `MakeFrameLists()` (`Frame.cs`) |
| `using(Time("kiss")) ApplyKiss();` in `OnRenderBones` | The same, in the `Bones` list (`Frame.cs`), by `KissFrame`. It is timed and guarded there |
| Your own `try`/`catch` round a whole part | None: the list does it |
| `toyboxBroken = true` until a reload | `Retry`, `Retries<T>`, `ReadAgain<T>` (`Retry.cs`) |

`Retry` in use (`ToyPosing.cs`):

```csharp
private readonly Retry toyboxRest = new();
if(... || toyboxRest.Rests(now)) { ... }     // left out for now
Log.Warning($"[toybox] left out for {toyboxRest.Failed(now):0} s: {ex}");
```

It rests 5 s, then twice as long each time, 60 s at most.

### Letting go

| Before | Now |
|---|---|
| A line each in `Dispose`, `TurnOffEverything` and `OnLogout` | One row in `Stops` (`Unload.cs`) that says for which of the three |

```csharp
new("toys", ownToys.StopToys, TurnedOff, LoggedOut),
new("ipc", StopIpc, Unloaded),
```

### What is kept of a character

| Before | Now |
|---|---|
| `Dictionary<nint, X> x = new();` | `= ByAddress.Map<X>();` |
| A key with an address in it | `ByAddress.Map<(nint Actor, int Side), MetTurn>(k => k.Actor)` |
| `ConcurrentDictionary<nint, X>`, `HashSet<nint>` | `ByAddress.Shared<X>()`, `ByAddress.Set()` |
| `if(balloons.Count > 16) balloons.Clear();` | `ByAddress.MakeRoom(balloons, 16, actor);` lets go only of who isn't there. The map may grow past 16; it is emptied only at 1024 (four times the limit, if that is more) |
| A dictionary keyed by a skeleton's address | A field in `partial class Rig`, through `Skeletons.Of(pose)` |
| "Last written on this bone", by the pose's address | `WrittenOn<T>` (`Skeletons.cs`) |
| `body.Last[bone] = ...` with an old `Written` changed and put back | `new Written { Valid = true, Base = ..., Result = ... }` in every frame you pose the bone: the record knows its frame (`a7a4927`), and an old one no longer counts for a bone that others changed after us |
| `RecordPre(who);` and `who` put into `deltaActors` | `RecordPre(who); Follow(who);` |
| `Array.IndexOf(deltaActors, who) >= 0`, the same with `fluidDeltaActors` | `Follows(who)`. In a step before `hands`: `FollowedLast.Contains(who)` |
| `skins.TryGetValue(who, out var cloud) && cloud.Done` | `Skin(who) is { } cloud` |
| `!skins.TryGetValue(who, out var cloud) \|\| !cloud.Done` | `Skin(who) is not { } cloud` |
| `Signature(who) != was` | `Worn(who) is { } worn && worn != was` |
| `skins.TryRemove(copy, out _)` as a copy of ours goes | `ForgetSkin(copy)` |
| A line in `TidySkins` that drops what you made from a skin | `SkinDropped += who => ...` |

A field on the skeleton (`Hands.cs`):

```csharp
// at the end of the file that uses it
internal sealed partial class Rig {
    internal Quaternion[]? RestTurns;    // (each bone's turn at rest: RestTurn)
}

var rig = Skeletons.Of(pose);
if(rig.RestTurns is not { } turns) { ... rig.RestTurns = turns; }
```

The game uses addresses again. Another skeleton at the same address is another `Rig`.

### Who is there

| Before | Now |
|---|---|
| `(GameObjectStruct*)address` for one kept since before | `ObjectAt(address)`, null when they're gone |
| Only whether they're there | `Presence.Has(address)` |
| The same person as before? | Compare `Presence.Number(address)` with the number you kept |
| `obj.ObjectIndex >= 200 && obj.Name.TextValue == self.Name.TextValue` | `Presence.IsCopyOf(obj, self)` (also `CopyOf`, `OriginalOf`). Two people can have one name |
| `Pose(address)` | The same call. It answers null for who isn't there |
| Moving a body's bones before anything called `Pose` for it | `FirstTouch.Of(actor)` first, or their weapons stay behind |

An address you looked up a moment ago in the same step needs none of this. One from a field does.

### Who is with whom

What each holds and when it is made: [architecture.md, 5.17](architecture.md#517-scene-who-is-with-whom).

| Before | Now |
|---|---|
| `foreach(var (from, on, which, hole) in dpsNow)` | `foreach(var (from, on, which, hole) in scene.Dps)`. `handStrokesNow`, `kissNow`, `oralNow`, `carryNow`: `scene.Strokes`, `.Kisses`, `.Mouths`, `.Carries` |
| `dpsNow.Length` | `scene.Dps.Count` |
| `dpsNow.Any(d => d.From == who \|\| d.On == who)` | `scene.Dps.Has(who)`; not counting hands: `Has(who, hands: false)` |
| Something in that spot of theirs | `scene.Dps.Takes(who, DpsLink.Pussy)`, and `Gives(who)`, `Gives(who, which)` for the other side |
| `dpsAnal.Contains((from, on, which))`, `dpsFinger.Contains(...)` | `scene.Dps.Anal(from, on, which)`, `scene.Dps.Finger(from, on, which)` |
| `kissStances.TryGetValue(who, out var st)`, only to look | `scene.Stances.Of(who) is { } st`. To give it to another body `stances.HandOver(from, to)`, to take it away `stances.Take(who)` |
| `HandsLegs`, `HandsBowOut`, `KissStanceHoldOne`, `HoldSpotNow`, `LeanLegs` in `Plugin` | The same names on `stances` (`KissLegs.cs`). `handsBow`, `handsBowLast` and `legMeasure` are private there: `BowToHands`, `BowingToHands`, `MeasureLegs` |
| `handsPosedNow.TryGetValue(who, out var bones) && bones.Contains(bone)` | `scene.Posed.Has(who, bone)` |
| `dpsNow = list.ToArray()` | `scene.Publish(DpsLinks.Of(scene.Dps, list))`, in the fact's one maker only |
| In a suite: a field or method of `Plugin` that is inside a feature now | A name with dots, as deep as you like, and with a \| between, whichever there is: `h["crouching.yours\|crouchLevel"]`, `h.Get(...)`, `h.Put(...)`, `h.Call("RpReady\|propPack.Ready")` (`Headless.cs`). Keep the old name in it: with the new one alone, a reference written from an older build loses the case. A wrong name throws. A field of a struct can't be set so: set the struct (`e269f03f`) |
| In a suite: `h["dpsNow"] = ...` | `h.Going("Dps", "dpsNow", [...])` (`Headless.cs`). Works on builds from before `Scene` too |

### Our own objects

| Before | Now |
|---|---|
| Making a character, and noting its index and address | `if(ownObjects.Make(out var made, out var crowded) is not { } own) return;`, then keep `own`. It is noted already |
| `com->GetObjectByIndex(index) == address` | `own.There` |
| `DeleteCloneIndex(index)`, also with an address | `ownObjects.LetGo(own)`: another object in that slot is left alone |
| Deleting a temporary Penumbra collection, or files, beside it | `ownObjects.OnceGone(() => ...)`, after `LetGo` |
| `if(penumbraStarted) { penumbraStarted = false; ... }` | Not a second `PluginStarts.Penumbra()`: it answers once a start. Add yours where it is asked, in `StandInsFrame` |
| Destroying a loose model yourself | Nothing: it goes when nobody asks for it. Sooner: `looseModels.LooseDrop(owner, slot)`, or `HideNow(owner, slot)` to have it out of sight |
| `LooseWant`, `LooseOf`, `LooseHide`, `LooseDrop`, `LooseAgain` in `Plugin` | The same names in `looseModels` |
| `loose`, `looseSlots`, `looseBad`, `looseMade` | A question to `looseModels`: `LooseAll`, `LooseSettled`, `LooseFailed`, `LooseLent`, `LooseMade` |
| `IsLooseBody`, `loosePosed.Add(model)` | `LooseModels.IsLooseBody`, `LooseModels.LoosePosed(model)`; with a `Posable`: `by.Posed()` |
| `lock(looseLock)`, `lock(leashActorsLock)` | No lock. Only on the game's thread |
| `ObjectAt(LeashActorOf(...))->DrawObject->IsVisible = false` | `HideNow(owner, slot)`. `ObjectAt` is null for a loose model |
| `SceneLight.Create`, `CleanupRender`, `Dtor` | `ownObjects.MakeLight`, `ownObjects.LetGoOfLight` |
| `ownObjects.objectsGoing` | `ownObjects.AllGoing` |
| `actor->IsVisible = true` on a stand-in | `StandInFor(...)`, or `ShowStandIn(prop, self.Address, slot)` for one that isn't a liquid: shown once its model is its own |

### Drawing in the game's picture

| Before | Now |
|---|---|
| `GhostHostReady(now)` | `GhostHostReady(now, PictureFor.Preview)`, or `Effect`, or `Look` |
| Turning a preview setting off after an error | Never change a setting. Report the trouble; `OverlayGate` decides |
| `Volatile.Write(ref smokeFrame, new SmokeFrame(...))` | `overlay.Show(OverlayLayer.Smoke, new SmokeFrame(..., now, OverlayView()))`. The last argument is the camera: without one it isn't drawn |
| `Volatile.Write(ref smokeFrame, null)` | `overlay.Hide(OverlayLayer.Smoke)` |
| `nativeGhostHost != null`, `nativeGhostHost.LastDraw` | `overlay.Up`, `overlay.LastDraw` |
| `surfaceWish = ...`, `surfaceSeen` | `overlay.Show(OverlayLayer.Surface, ...)`, `overlay.Seen` |
| `ViewProjectionMatrix` read while drawing | `frame.Through` |
| A mesh made by hand from `CaptureGhostSkin` and `MakeGhostSkin` | A `GhostKept`: `Capture(...)`, then `Posed(anchor)` |

### Files

| Before | Now |
|---|---|
| `File.WriteAllBytes(file, bytes)` for a file the game loads | `WrittenFiles.Put(file, bytes)`, `Ready`, `NextMaterial`: whole or not there |
| Doing that in a frame | Through `filesAhead` (`FilesAhead.cs`), off the game's thread |
| `File.WriteAllText` in a `Task.Run` or `ContinueWith` chain of your own | `filesAhead.Surely(...)`: in its turn, and waited for on unload |
| `File.WriteAllText` for something the user exports | `filesAhead.Surely(() => PoseWrite(folder, stamp, json));` finishes before unloading ends (5 s at most) |

### Work off the game's thread

All in `Background.cs`; what it does on unload: [architecture.md, 5.14](architecture.md#514-background-work).

| Before | Now |
|---|---|
| `Task.Run(() => Read(file))` | `Background.Run("what it does", _ => Read(file))` |
| `Task.Run(async () => ... await http.GetStringAsync(url))` | `Background.Run("...", async stopping => ... await http.GetStringAsync(url, stopping))` |
| `last = last.ContinueWith(_ => Work(), TaskScheduler.Default)` | `last = Background.Run("...", _ => Work(), last)` |
| The same for something the user would miss, or that has to be deleted | `Background.Surely("...", () => Work())` |
| `if(work.IsCompleted) Use(work.Result)` | `if(work.IsCompletedSuccessfully) Use(work.Result)`. Done but cancelled means that we are unloading |
| `Framework.RunOnFrameworkThread(Ask).GetAwaiter().GetResult()` in a task | `Framework.RunOnFrameworkThread(Ask).WaitAsync(Background.Stopping).GetAwaiter().GetResult()`, and `Ask` looks at `Background.Stopping` first |
| `work?.Wait(...)` in a row of `Stops` | Nothing: the row `background work` waits for all of it |
| `try { ... } catch(Exception ex) { Log.Error(ex, ...); throw; }` round the work | Not needed: what it throws is logged, once a name |

### Lists made each frame

```csharp
using var lent1 = Spare.List(out List<nint> floating);     // Balloon.cs, before: var floating = new List<nint>();
```

Also `Spare.Set`, `Map`, `Lists`, `Array`. The list goes back at the end of the block and is emptied. Never keep one, return one, or hand one to a closure or a task. What must outlive the block is made with `new`.

Lists that several places share are not to be changed by who reads them: those from `Rig.LooseLinks`, `HairChains` and `Spare.Same`.

### Arms

| Before | Now |
|---|---|
| The scored arm (`ArmReach.cs`, `ElbowSwing.cs`, `NaturalArm.cs`), the arm of pull request 96 | `PlaceArm(body, pose, side, wrist, hand, elbowWay, swing, keep, touched)` (`PosedArm.cs`) |
| Fingers' and palm's way instead of a turn | The overload with `fingersWay, palmWay` |
| A hold on measured skin | `Arms`, in `ArmHold.cs` and `HandGrasp.cs` |
| Joint limits of your own | `Ape.Posing.JointLimits.Angles` |
| `HandPlaceArm`, one per arm, with `Step(at, fingers, palm, dt)` | `new ArmGuideDriver(HandPlace.Guide)` and `HandPlace.Step(arm, HandPlace.Goal(wrist, fingers, palm), dt)`. `HandPlace.Pose` is `HandPlace.Guide.Pose` |
| `HandPlaceArm.Try(at, fingers, palm)` for every way there is, the cheapest kept | `HandPlace.Guide.Estimate(goal, sheet, atMost)` with the most it may cost, the ways with the least against them first (`f7cfba5`; `LeanFingersFor` in `LeanPlans.cs`). Below that cost the answer is the same, above it only "not less than that". Left out: as before |
| `RpTrack` to ask where an arm would get to | Still so. It no longer has that arm posed: an arm that is down and has nothing to do is dropped before posing (`RpArmsIdle`, `RpProps.cs`). One that is to rise needs a held prop, a helping hand or an entry in `leans` in that bone update |

A spot or turn that is no number leaves the arm as the game animated it.

### A log line

`aa62b09` changed log lines in about 90 files, so a branch will conflict on them. Take today's line and put your change in. Each line also goes into a file that players send: [architecture.md, 5.13](architecture.md#513-the-support-log).

| Before | Now |
|---|---|
| `Log.Warning("[actor] made ...")` for what goes on | `Log.Trace("actor", "made ...")`. `Log.Warning` is for what didn't work |
| `{NameOf(actor)}` | `{Who(actor)}` |
| `{remote.Uid}`, `{pref.Name}` | `{APair(uid)}`, `{Who(remote)}` |
| `{actor.Label}` | `{AnActor(actor)}` |
| `{ex.Message}` | `{ex}`: Dalamud's log still gets the message, the support log the error's type |
| `{part.Name}`, a name out of our own code | `{new OurText(part.Name)}`. Never for something typed, saved, received, read from a file or taken from the game |
| `FormattableString.Invariant($"...")` round the line | Just `$"..."`: numbers are written that way anyway |
| `Log.Trace("x", on ? $"..." : "...")` | The choice inside the text, or two calls. Otherwise all of it is hidden |
| `var line = $"..."; Log.Warning(line);` | `$"..."` right in the call |

### Other

| Before | Now |
|---|---|
| Switching legacy movement off yourself | A value in `StandardWhy` and its line in `StandardWhyNow` |
| A shaft's joints by the model's length | `ShaftJoints(...)` (`PenisSoft.cs`): the length as drawn |
| The pair's `cx` read as "everybody's climax" | `cx` is the climax of who sent it (`SharedClimax`) |
| `private static` in Plugin | `internal`. No suite checks it |
| `Plugin.Log`, `Plugin.Clean(...)` from another class | `Log`, `Clean(...)`: `Globals.cs` |
| A new `[PluginService]` in `Plugin` | A line in `Services.cs`; used by name alone. `Plugin.Chat`, `Plugin.Objects` and the like become `Chat`, `Objects` |

## 7. What will fail a suite, and what to do

| Suite says | Why | Do |
|---|---|---|
| **Structure**: `Plugin fields` or `used in other files` above its limit | You added state to Plugin | Put it in a class of its own. Not possible: raise the limit in a commit of its own that says why |
| **Structure**: `HookFromAddress`, or the same `outside GameHooks.cs` | A hook made by hand | `GameHook<T>` |
| **Structure**: `casts of an address` | A kept address read unasked | `ObjectAt`, `Presence.Has` |
| **Structure**: `Task.Run`, or the same `outside Background.cs` | Background work begun by hand | `Background.Run` or `Surely`; for files `filesAhead` |
| **Structure**: `work queued outside Background.cs` | Something queued on the thread pool by hand | `Background.Enter`, and `Leave` as the last thing it does |
| A suite's project doesn't build: `Background` not found | It compiles `FilesAhead.cs`, `Retry.cs` or `OverlaySwap.cs` by itself | Add `Background.cs` beside it in the `.csproj` |
| **Structure**: `partial files` | A new file with `partial class Plugin` | A class of its own |
| **Structure**: `static members of Plugin used outside it` | A class outside `Plugin` names one of its statics or consts, `SelfActor()` too (not `Log` and `Say`, nor Dalamud's services) | Hand it what it needs, or use the owner's class |
| **Structure**: `classes.md isn't what it would be now` | A class came, went, moved or is described otherwise | `dotnet run --project tests/Structure -- map`, and commit it |
| **Structure**: `a class without a layer` | A new class | Write it into `tests/Structure/layers.txt`, under its layer |
| **Structure**: `a new part of Plugin`, a file or class too big, spread or named otherwise, `a solver in the plugin` | New code that goes on as the old did | The message says it; the rules are in [testing.md, section 5](testing.md#how-files-and-classes-are-cut) |
| **Structure**: in `layers.txt`, `but there's no such class`, or `no part of Plugin is in it any more` | Renamed, gone, or taken out of `Plugin` | Take the line off, write the new classes in |
| **Structure**: `classes that name a higher layer` | A class uses one that stands above it. `-- report <class>` shows where | Hand it the fact, or move the asking up |
| **Structure**: `fields that aren't private`, or `fields used by another class` | State others can write | A method of its owner. If the class only holds something for others: under "plain data" in `layers.txt`, with the reason |
| **Structure**: a number for `ThreadStatic ...` is missing | A new field kept for each thread | Do without; else write it into `limits.txt`, by its name |
| **Structure**: a field kept by an address | Not made with `ByAddress` | `ByAddress`, or a line in `tests/Structure/byaddress.txt` under one of its reasons |
| **Structure**: `a field given a value twice in a constructor`, or one used before it has a value | What was made with the first value keeps it; what is used too early is null | Give it once, above whatever needs it |
| **Structure**: a name a suite looks up isn't in the source | You renamed or moved a member that a suite finds by text | Correct it in the suite. Not meant to be there: `othernames.txt`, with the reason |
| **Structure**: "below its limit" (no failure) | You brought it down | `dotnet run --project tests/Structure -- lower`, and commit it |
| **FrameSteps**: the order differs | A step added, moved, renamed or taken out | Meant: `dotnet run --project tests/FrameSteps -- write` |
| **StopAll**: the order differs | The same for `Stops` | Meant: `dotnet run --project tests/StopAll -- write` |
| **Garbage**: a step leaves more | Something is made anew each frame | `Spare`, or a kept array. Less, or a step added or gone: `dotnet run --project tests/Garbage -- write` in the same commit |
| **Garbage**: a step "has dropped out" | It throws now without the game, or it is gone | Throws: find out why. Gone on purpose: `-- write` |
| **Contracts**, `types`: a field gone, or its type or default changed | People's saved files | Put it back. A new default needs a new field or a migration |
| **Contracts**, `orders` | A list sent by number changed other than at its end | Append only |
| **Contracts**, `names` or `ipc` | A setting's name or an IPC name, type or answer changed | Put it back |
| **Contracts**: `each IPC gate answers as before` | A gate answers otherwise from some thread, in or out of GPose, or after an error; or there is a new one | Put it back. A new gate: its lines into `reference/gates.txt`, by hand |
| **Contracts**, `wire-out` or `wire-in` | A pair on 0.1.1885 is told, or understood, differently | Undo it. If it is meant: a line in `tests/Contracts/reference/differences.txt` with its reason |
| **Contracts**: an explanation that fits nothing any more | The difference has gone | Take the line out |
| **Contracts**: `everyone who writes your state is heard in a case` | A new writer in `MakeStateOut` | A case in `Wire.cs`. Only if it needs the game: `Unheard` in `Writers.cs` |
| **Contracts**: `every word's been decided on` | A new word | `MayGo` in `Writers.cs`, or `Must` or `Yes` in `StateTrim.cs` |
| **Contracts**, **Gone** and others can't find a private member | They reach some by name (`Headless.cs`, `Wire.cs`) | Rename it there too, with the old name beside it: `"fightOn\|fight.on"` |
| **Gone** ends in the middle | A gone person's address was read. That ends the process; the last line printed names the case | Ask first |
| **OverlayGate**, about the source's text | Drawing that doesn't ask the gate, or `plugin.` in the drawing itself | `GhostHostReady(now, PictureFor...)`; what the drawing needs comes with its frame |
| **SupportLog**: texts called ours | `OurText` said of a name, code, path or an error's words, or a line put together before the call | [A log line](#a-log-line). Don't loosen the check |
| **SupportLog**: a command's first word | A word handled in `Commands.cs` beside the table | Give it a row in `CommandTable` |
| **SupportLog**: settings that may be told | One was renamed or removed, or isn't a switch, number or choice | Put the setting back, or take it off the list if it holds text |

Never regenerate `tests/Contracts/reference/1163ef5`, `03bfa75` or `cc2c698` from today's build. They are what other versions do: `1163ef5` is upstream's 0.1.1885, `03bfa75` the first merge with Slappy, `cc2c698` upstream's 0.1.1933.

## 8. How to add something

### A hook

1. A field `readonly GameHook<T> hook = new("what it's on")`, in a class of its own if you can. The name goes into the log.
2. Where it is wanted: `hook.Ready(now, () => address, Detour)`. Asked every frame: `if(!hook.Settled(now)) hook.Ready(...)`. Let the address function throw if the function isn't found, and give 0 only for "not known yet", because that isn't logged.
3. The detour as in [section 6](#hooks), with `hook.Original`, which may be null.
4. A row in `Stops` with `Unloaded`: `hook.Off`. It belongs after `hooks made` and before `hooks left`.
5. `tests/StopAll -- write`.

### A frame step

1. Choose the list in `MakeFrameLists()` (`Frame.cs`):

   | List | When |
   |---|---|
   | `Tick` | Before the game's own update |
   | `Skins`, `Bones` | The bone update. A step that fails 10 times in a row rests: 2 s, doubling to 60 s |
   | `Drawn` | After the bones, for what goes by the body as drawn |
   | `UiFirst` | The windows' side, first |
   | `UiTurnOff`, `UiOff` | As the plugin is turned off; while it is off |
   | `UiOn`, `UiLast` | While it is on; last |

2. `new("name", Run, WhatToCleanUp)`. The name goes into the crash note: fixed text, 47 bytes at most, never a character's name. `FrameSteps` allows 250 steps in all lists together, and 210 are used. The crash note has room for 280 names, and 30 are kept for other work. When they run out, call your part from a step that belongs to it, or raise `CrashNote.MostNames` in a commit of its own.
3. Give a clean-up when something later in the frame reads what your step fills. Otherwise it reads the last frame's.
4. Fixed places: `soft spacing off` is last in `Bones`, `deleting objects` last in `Drawn`.
5. `tests/FrameSteps -- write`, then look at the diff of `order.txt`: one line. In `Tick`, `Skins`, `Bones`, `Drawn`, `UiFirst` or `UiOn` also `tests/Garbage -- write`: it counts how many steps ran.
6. In a Debug build, `/slappy step` lists the names and `/slappy step fail <name> [seconds]` makes yours throw.

### A setting

1. A public field in `Settings.cs`, with its default and a comment.
2. A row in `SettingsCatalog.cs`:

   ```csharp
   Toggle(Page.Grab,"Preview","DrawInPicture","Draw in the game's picture","Hand previews, smoke, ...", "overlay gpu ...",c=>ref c.DrawInPicture, ...)
   ```
   The third argument is the row's id. Sliders and choices are written out as `new(Page..., Control.Slider, ...)`: copy one from there. DPS settings aren't in that list: they are drawn in `OptionsWindow.cs`, and `DpsReset.cs` says which section resets them.
3. Part of a DPS preset: `DpsPresetFields` (`DpsPresets.cs`) too. A preset's fields are GPose's own while you are in it; more of that kind go into `GposeOnlyFields` (`GposeProfiles.cs`).
4. In a feature read `config`: always yours. What a DPS page draws reads the `config` it is handed, which can be an actor's; hand it on to every helper. After a change call `Save()`. A setting that is neither in a preset nor GPose's own goes into `tests/Contracts/neither.txt`.
5. Pairs have to know of it: also [a wire field](#a-wire-field).
6. Never rename, remove or retype a saved field, and never move a saved type. The file holds some types by full name (`$type`), nesting included: `Plugin.LeashSkinLook`, `Settings.EmotePolicy`, `Settings.NoteWays`.
7. Contracts counts a new field and doesn't fail.
8. A switch, number or choice that would help with a bug report: its name into `SupportSettings.May` too. No suite reminds you. Never one with a key, code, name, folder or typed text.

### A prop

The refactor didn't change how a prop is described. What it changed is how its model is loaded, shown and let go of, and that happens by itself for a new type.

| Step | Where |
|---|---|
| Model, materials, textures and its entry in `catalog.json` | The pack `source/RpProps/RpProps.zip`, which isn't in git ([testing.md](testing.md#assets-that-arent-in-the-repository)). Files go into `assets/<type>/`. The entry's fields are the properties of `PropRig` (`RpRig.cs`): `kind`, `grip`, `box`, `paths` and more |
| Name, tab and group in the window | `RpGroups` (`RpWindow.cs`). The Quick Bar takes it from there by itself |
| Not ready for everyone | `RpDevOnly` (`RpWindow.cs`) |
| How a hand holds it | `RpHowOf` (`RpGrip.cs`): an `RpHoldKind` and half its thickness in metres. Without a line it is held round, 1.4 cm |
| The arm while it is carried and at the lips | `PropArms.All` (`RpMotionData.cs`). Optional: without a row it isn't carried that way |
| What can be done with it | `Actions` (`RpActions.cs`), by `kind` first, then by type |
| Its picture | `source/PropUi/<type without rp_>_<size>.png`, sizes 32, 48, 64, 96, 128 and 192 |

- A type starts with `rp_` and has 4 to 23 characters. It is sent to pairs by that name, so never rename one.
- A pair whose pack doesn't have the type doesn't see the prop (by reading: `PropPack.Has` refuses it).
- The pack is unpacked into a folder named after its content (`PackFolder`), so a changed pack is taken up by itself. The pack has to be handed over beside the pull request.
- Anything new you say about a prop goes at the end of its line in `RpTell` (`RpSync.cs`). `ReadRpProp` takes shorter ones from older versions.
- No new field in `Plugin`: what belongs to one prop goes into `RpItem` (`RpProps.cs`), rules without the game into `PropScene`. What it gives off or is heard doing goes into one of the `Prop...` classes ([architecture.md, 5.22](architecture.md#522-what-props-give-off-and-a-drinks-colour)), its sounds into `PropSounds.SoundOf`.
- To take it away, use the ways there are (`RpLetGo`, `looseModels.LooseDrop`). Never destroy its model yourself.

### A hand sign

| Step | Where |
|---|---|
| Its number | `Gesture` (`CharacterSigns.cs`) |
| Its name | `GestureNames` (`SignTables.cs`), at the end. The list's length also says which signs are accepted from pairs |
| Two hands, not ready yet, icon | `PairedSign`, `DevOnlySign`, `SignIcon` (`SignTables.cs`) |
| The fingers | `GestureShape` (`SignTables.cs`). A second shape to move to: `AccentShape`, same file |
| Where the hand goes | `SocialTarget` (`SignTables.cs`), measured from the shoulder in arm lengths. At the face: `AtFace`, same file, and `SocialContact` (`SocialSigns.cs`) too |
| The elbow's way | `SignElbowPole` (`SignTables.cs`) |
| Put right by hand | `SignEditDefaults` (`SignTables.cs`), by `"<number>:<side>"` |
| The face with it | `GestureLook` (`SignTables.cs`), `SignFaceFor` (`SignFaces.cs`) |
| In the lists | The `Group(...)` lines of the sign window (`CharacterSigns.cs`) and `SignGroups` (`PhonePick.cs`), both by first and last sign of a range. The Quick Bar takes it by itself |

- **Mind the number.** `CheekHook` (42) is the last sign for users. The ones after it, `Hook` to `ThumbPinned` (43 to 50), are finger shapes used inside other signs and aren't sent. A new sign has to be 43, so that `GestureNames` fits, and those eight move up by one. `Contracts` reports that as `orders/Gesture[043]` to `[050]`. Explain each line in `differences.txt`, for both references.
- `tests/Signs` fails for a gesture without a name, a shape of 84 numbers for each hand, a place or a face that exists.
- Signs up to `CheekHook` keep their numbers for ever: they are sent (`hsg`) and are the keys of saved edits (`Settings.SignEdits`). 13 stays empty.
- A pair on an older version doesn't show a sign it doesn't know.
- Don't pose the arm yourself. The goal goes through `PlaceArm`, which keeps to the joints' limits. A hand that lands beside its spot usually has a goal no wrist can reach: change the goal.

**The hand's shape on skin** is something else: `TouchPresets.cs`. A `TouchPreset` has the fingers' way and each finger joint's turn for both hands, and the function further down chooses one by the spot. With the measured arm, `HandGrasp.cs` fits the fingers to the skin.

### A migration

```csharp
// Migrations.cs
private static readonly (string Name, Action<Settings> Do)[] Named = [
    ("what-it-puts-right", c => { ... }),     // example: the list is empty on main
];
```

A copy of the settings from before is kept beside them, named `settings_before_<version>.json`.

### A wire field

1. **Write** it in a writer of its own, `new("name", XState)`, at the end of the list in `MakeStateOut` (`StateTable.cs`), under a short word no other field uses. Only when it isn't the default: a state without it must stay the same to the byte. Use `text.Number` and `StateList` (`StateText.cs`): it runs some 30 times a second. Then `dotnet run --project tests/Garbage -- write`.
2. **Read** it in a line of its own in `MakeStateIn` (`StateTable.cs`), into a field in its feature's part of `RemotePlayer`:

   ```csharp
   new("crouch", static (r, d) => r.Crouching.Crouch = Crouching.Read(d)),
   ```

   Each is guarded: one that can't be read costs itself only. Consent, touch, hair, letting go, animation and pair emote stay first.
3. Clamp every number, refuse what isn't finite, limit every list and every queue it fills. What arrives is from someone else's client.
4. **No word means "no" or "off".** 0.1.1885 never sends yours, and doesn't know it when you do. Decide what each side then sees.
5. Decide whether it may be left out when a state is too long: props go first, then looks, then jiggle, mouth and holes. If that isn't enough, `StateTrim.cs` leaves out the longest other words, then what is agreed to. **A word that refuses or counts something, or asks with a count, goes into its list `Must`, one that agrees into `Yes`, a list of people refused into `Refused` too.** One that may go is written into `MayGo` in `tests/Contracts/Writers.cs`. Contracts fails for a word that is in none of them, but can't tell whether it is in the right one. Lengths are UTF-8 bytes.
6. A list sent by its number (gestures, toys, leash skins, statuses, ...) only grows at the end.
7. Add a case to `tests/Contracts/Wire.cs`: a writer that no case hears fails. Contracts only counts words the older versions don't have, so what a new one means needs a suite of its own, as `stl` has in `tests/Statuses`.

### Something kept per actor

1. Made anew each frame: a `Spare` list, or a field listed under that reason in `byaddress.txt`.
2. By character: `ByAddress`. By skeleton: `Rig`. What was written on bones: `WrittenOn<T>`.
3. It needs more than being dropped (a hook, a file, an object to give back): do that yourself when they've gone, and write the reason into `byaddress.txt`.
4. A loose model's body is in none of the game's lists: `Presence.LetGo(body)` when you let go of it.
5. `Presence.Acts` is **false** on `main`. People who have gone are counted and logged, but what was kept of them is dropped only on logout and with `LetGo`. Don't rely on it being dropped sooner: ask `Presence.Has`, or compare `Presence.Number`.

### Work off the game's thread

1. Take copies of what it needs from the game, in the frame. None of the game's memory is read in the work.
2. `Background.Run("what it does", stopping => ...)`. `Surely` only if somebody would miss it or it puts something away: unloading waits for it on the game's thread.
3. Long: ask `stopping` in its loop. Waits for the game's thread or a frame: with the token.
4. Whoever takes the result asks `IsCompletedSuccessfully`.
5. No row in `Stops`, unless it runs until it is told to end, as sync and the toys do. Such a row comes before `background work`.

### An IPC gate

`ipcGates.Add` with its name without `GrabbySlappy.`, what it answers, and the safe answer. Leave `anyThread` out: from another thread the safe answer is given and nothing is done. It is taken back by itself when unloading. Its lines go into `tests/Contracts/reference/gates.txt`; the suite prints them. Names, types and answers never change afterwards.

### A file write

- The game loads it: `WrittenFiles`, under a name that changes with the content, asked through `filesAhead`.
- The user asked for it: `filesAhead.Surely`.
- Settings: `Save()`.
- No write in a frame step.

### A draw

- A window or a line over the picture: ImGui, in a `Ui*` step.
- In the game's own picture:
  1. Ask `GhostHostReady(now, PictureFor.Preview / Effect / Look)` each time. `Look` is for reading the scene's depth.
  2. Report an error as the others do (`GhostTrouble`, or the host's `Failed`). Four in a row, or one that waiting can't change, turn drawing off until the next start, with the reason and "Try again" in the settings.
  3. Decide what happens when `DrawInPicture` is off. Hands on objects then go by the game's collision.
  4. No waiting for the render thread on the game's thread.

### Something that must end

One row in `Stops`, with every one of `Unloaded`, `TurnedOff` and `LoggedOut` it ends at. The order counts: nothing new begins first, hooks go before what they use. Then `tests/StopAll -- write`.

### A suite

A console project in `tests/<Name>/` that prints `ok  ...` or `FAIL ...` per check and ends with 0 or 1. `run.ps1` finds it by its `.csproj`. To start the built plugin without the game, use `tests/Contracts/Headless.cs` as the others do.

## 9. How commits are cut

1. **A move and a change are never one commit.** For the move, `dotnet run --project tests/Structure -- moved` (uncommitted) or `-- moved <commit>` shows nothing but what the move needs. Example: `9029b76`, then `f7bae56`.
2. **A limit is raised in a commit of its own, before the one that needs it**, with the reason and when it goes down again. Examples: `7888df2`, `2960f60`, `2e71d38`, `e084251`.
3. **A limit that fell is written down** with `-- lower`, so it can't rise again unseen.
4. **One bug, one commit**, its test in it.
5. **Reference lists go with the change that alters them**: `order.txt`, `garbage.txt`, `byaddress.txt`, `differences.txt`.
6. **The message says** what a player saw, what the cause was, and how sure it is. For example from `9bbc637`: "By reading and tests/Skeleton; not seen in the game."
7. **From a pull request:** its number, author and head commit, what was changed, and a `Co-authored-by` line.
8. The Debug build has no new warnings and every suite passes.

## 10. Planned, not on main

Stages 0 and 1 are done, the steps of stage 2 have landed, and so have 3.1 (`GameHooks`), 3.2 (`Background`), 3.3 (`Overlay`), 3.4 (`OwnObjects`, `LooseModels`), 3.5 (`SoundEngine`), 3.6 (`Skeletons`) and 3.7 (`SkinLibrary`). Of stage 4, 4.0 (`SkinNow`) to 4.5 (`Holds`) have landed, of stage 5 5.1 (`Scene`), 5.3 (`StateIn`, `RemotePlayer` in parts) and 5.4 (`Consents`), and of stage 6 6.1c (`Perf`), 6.1e (`AnimationSync`), 6.7c (`HoldPoses`), 6.1a (suites find a field inside a feature), 6.1m (`Sounds`, `PairSounds`), 6.2a (`StandInFrame`, `StandInBones`), 6.2c (`FluidLooks`, `FluidSlots`, `CumGroup`), 6.2d (`KeptFluid`, `Puddles`, `Sweeps`), 6.2e (`Shots`), 6.2g (`Flood`, `PullOutRope`, `Strings`, `Drips`), 6.2f (`Jets`, `FluidPick`), 6.2b (`Drool`), 6.3d (`PresenceGame`, `WeaponFollow`), 6.3e (`Walker`), 6.3h (`Companions`), 6.4l and 6.4m (`Toybox`, `ToyPosing`), 6.4i (`PropHands`), 6.4j (`PropDoings`, `Bartending`, `BarSips`), 6.6b (`Carrying`), 6.6c (`CarryPoser`), 6.3b (`CameraZoom`, `CameraWay`, `PovHead`, `CammyFreeCam`), 6.1f (`ModMeta`, `ModOptions`), 6.3c (`HeldPlayers`), 6.3f (`StandIns`, `StandInLooks`), 6.3g (`LeashPoints`), 6.5e (`HairFalls`, `Dangles`), 6.5f (`Cages`, `Knots`), 6.6i (`PhoneCrowd`, `WornFace`), 6.8c (`PairEmotes`), 6.4a (`PropModels`, `PropPack`), 6.4b (`Grips`), 6.4c (`PropEffects`, `DrinkColour`), 6.4d (`PropFaces`), 6.4e (`SurfaceLook`), 6.4f (`ToysOnBodies`), 6.5a (what everybody borrows), 6.5b (the faces' tables), 6.5c (`Voices`, `DpsSounds`, `Plaps`, `Tally`), 6.5g (`OpenMouths`, `OpenHoles`), 6.5h (`Faces`, `HeldFaces`, `FacePoseExport`), 6.5i (`LineUps`, `DpsSpeeds`, `SceneAligns`), 6.5j (`HoleSpots`, `DpsBender`, `TestToy`), 6.6a (`Crouching`), 6.6d (`LegSolver`, `Leaning`), 6.6h (`PhoneCamera`, `PhoneMouse`, `PhoneSnap` and the rest of the phone's picture), 6.7b (`ActorLooks`, `ActorAnimations`) 6.8a (`HandleScreen`, `FingerShape`, `BoneShape`) and 6.8b (`SignTables`, `SignText`), and of stage 7 7.1a (the state's writers are handed their settings), 7.1b, 7.1c and 7.1d (`ActorSettings`, settings handed to the DPS pages, `nameof`), 7.2a (`IpcGates`), 7.3b (`Look`, `WindowScale`), 7.3c (`CommandTable`) and 7.4a (the test for the layers). Beside the stages, U5 (`ElbowPulls`) and U3 (`PassedOut`). The rest of stages 4 to 7 is planned. Don't build on these names yet: `HandPreview`, a codec for the state, features as classes of their own. The limits `partial files in Forward` and `uses of old.` are there for that time: the first is 1, for `source/Forward/PropModels.cs`, the second 0. Don't use the forwards in new code.

What this means for a port: new state in a class of its own will move once. New state in Plugin will have to be taken out again. The stages are in [architecture.md, section 14](architecture.md#14-planned-not-on-main-the-target-structure), what is planned from open pull requests in [decisions.md, section 13](decisions.md#13-open-upstream-pull-requests).
