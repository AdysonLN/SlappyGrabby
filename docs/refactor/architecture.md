# How the parts came out of `Plugin`, step by step

> **How the plugin is built now is in [ARCHITECTURE.md](../ARCHITECTURE.md) and its pages.** This file is the record of the refactor: what each step took out, what it was handed, and where things went. A section says how it was when its step landed, and later ones may have changed it. Where this file and those pages differ, those are right. The rules that hold are in [ARCHITECTURE.md](../ARCHITECTURE.md#the-rules).

This describes `main` at **292983a**, `Scene` (5.17), rule 22 and what 0.1.1933 changed (5.18, the counts in section 8) at **0f41bd2**, actors' looks and animations (5.19) at **650cb0d**, what the review of stage 3 changed (5.16, 5.17) at **65404e9**, what everybody borrows (5.21) at **6467e85**, what props give off (5.22) at **77fbec7**, the face with a prop (5.23) at **4622569**, whose settings the state's writers take (5.24) at **daa4f13**, the layers at **add12c1**, grips on props (5.25) at **641d746**, where a skin is now (5.16) at **e826fbd**, the faces' tables (5.26) at **d5a4f2c**, sounds (5.15) at **27c249c7**, crouching (5.27) at **f3100855**, mouths and holes (5.28) at **0e3d9193**, a DPS's bend and the test toy (5.29) at **8486a6a4**, what lies under the mouse (5.30) at **23ac2dfc**, lining up and a DPS's speed (5.31) at **ef476dd0**, the arms (6) and what queues itself (5.14) at **62d079f4**, the toy remote's toys on bodies (5.32) at **d61f17b3**, leaning to a spot (5.33) at **5bbccbb1**, voices and a DPS's sounds (5.34) at **eb6fa20c**, stand-ins (5.8) at **c46ac8d8**, the IPC's gates (5.35) at **59338f06**, how a set of hands is posed (6) at **95944114**, your state going out (5.11) and the counts of section 8 at **8da7a3bb**, what follows the leashes in the frame (4, 5.8) at **1f45860e**, what props, leashes, toys and liquids are drawn with (5.36, 5.8) at **2a8c8d40**, an elbow dragged (5.37) at **ac2c6cd8**, handles on the screen and fingers in a shape (5.38) at **f56c7c47**, passing out (5.39) at **8d19a72a**, the camera (5.41) at **37ac9247**, the phone's camera, mouse and photo (5.42) at **7294fcf9**, faces as they are worn (5.43) at **b9c94910**, the signs' tables and words (5.44) at **cc47cb1e**, the liquids that stay (5.45) at **c121d3ee**, and the hands' poser (6) with 5.46 to 5.53 at **b9b497af**, and stand-ins, plain models and room for a skeleton (5.8, 5.36) with 5.54 to 5.61 at **54003835**, and who has each hand, actors' settings and the commands (5.62 to 5.64) with the ears (5.5) at **e5fe500a**, and the toybox, the hands that hold a prop, what is done with one, and carrying (5.68 to 5.70) at **85f49b1c**, and a pair's state, every yes and no, the ways of holding hands, partner animations and the frame's timings (5.71 to 5.74, 5.11) at **e85780b0**. The counts of section 8 are those of 5.45: they weren't taken anew since. Where this text and the code differ, the code is right.

Start with [README.md](README.md). Not repeated here: why ([decisions.md](decisions.md)), each fix ([fixes.md](fixes.md)), numbers ([performance.md](performance.md)), bringing a branch over and how to add things ([porting.md](porting.md)), the suites and game checks ([testing.md](testing.md)).

Contents:

1. [State and starting point](#1-state-and-starting-point)
2. [Quick lookup: what to use instead of what](#2-quick-lookup-what-to-use-instead-of-what)
3. [Plugin.cs taken apart](#3-plugincs-taken-apart)
4. [The frame](#4-the-frame)
5. [Who owns what](#5-who-owns-what)
6. [The arms now](#6-the-arms-now)
7. [Rules for new code](#7-rules-for-new-code)
8. [The tests that hold the structure](#8-the-tests-that-hold-the-structure)
9. [What must never change](#9-what-must-never-change)
10. [Switched off: Presence.Acts](#10-switched-off-presenceacts)
11. [The old arm: backup/old-arm](#11-the-old-arm-backupold-arm)
12. [Where did X go](#12-where-did-x-go)
13. [Known limits](#13-known-limits)
14. [The target structure, as it was planned](#14-the-target-structure-as-it-was-planned)

## 1. State and starting point

- Two lines of work were merged: Slappy at `e81d70f` and upstream 0.1.1885 at `4787f92`. Their merge base is `ab69290`.
- Merge `7997df4` brings in the last upstream commit, which only changed `repo.json`. Stages 0 and 1 landed **before** that merge (`1163ef5` came in with `183b102`, `e81d70f` with `8755657`). To see the refactor's own work, compare with both `e81d70f` and `4787f92`, not with `7997df4` alone.
- Upstream's 0.1.1933 (`cc2c698`) was merged after stage 3 and step 5.1: `cdcb813`, and `0f41bd2` for what had landed here meanwhile. What came with it, and through which owners it goes: [5.18](#518-what-came-with-011933).
- Stage 0 (one arm, contract tests, test runner, pose recording) and stage 1 (crash safety) are done. The steps of stage 2 (the shared owners below) have landed; part of them was looked at in the game. Of stage 3 it was 3.1, 3.2 and 3.6, each in part, and 3.3 to 3.5 not at all ([testing.md, 8 and 9](testing.md#8-checked-in-the-game)). All seven steps of stage 3 have landed: 3.1 (`GameHooks`), 3.2 (`Background`), 3.3 (`Overlay`), 3.4 (`OwnObjects`, `LooseModels`), 3.5 (`SoundEngine`), 3.6 (`Skeletons`) and 3.7 (`SkinLibrary`, nothing of it looked at in the game). Of stages 4 to 7 only `SkinNow` (step 4.0), `Contact` and `Tube` (step 4.3), `Scene` (step 5.1), one way to draw a liquid on a stand-in (step 6.2a), whose look it has (step 6.2c), the liquids that stay (step 6.2d), the camera (step 6.3b), `HeldPlayers` (step 6.3c), `Grips` (step 6.4b), `SurfaceLook` (step 6.4e), what props give off (step 6.4c), `PropFaces` (step 6.4d), what everybody borrows (step 6.5a), the faces' tables (step 6.5b), mouths and holes (step 6.5g), faces as they are worn (step 6.5h), lining up and a DPS's speed (step 6.5i), a DPS's bend and the test toy (step 6.5j), what sounds are heard (step 6.1m), `Crouching` (step 6.6a), the phone's camera, mouse and photo (step 6.6h), actors' looks and animations (step 6.7b), the signs' tables and words (step 6.8b), stand-ins with their looks (step 6.3f), leash points (step 6.3g), hair and loose limbs (step 6.5e), cages and knots (step 6.5f), the phone's crowd and the face you wear (step 6.6i), pair emotes (step 6.8c), what undressing part by part decides (step 6.1f), what all windows are drawn with (step 7.3b) and the state's writers with their settings (step 7.1a) have landed, none looked at in the game, and the IPC's gates (step 7.2a) and the test for the layers (step 7.4a); the rest is planned: see [section 14](#14-the-target-structure-as-it-was-planned).
- Stage 2 was then read as a whole, from `7997df4` to `bffbd96`. No step was found to undo another. The five commits `102aab8` to `c4f2c2b` came out of that.
- **`Plugin` is still one very large `partial class`**: 270 files, 2286 fields; before 0.1.1933 it was 314 and 2643. The refactor so far gave it owners for the dangerous and shared things, the arms among them ([6](#6-the-arms-now)). Of the features only a part of the actors ([5.19](#519-actors-looks-and-animations)), those held in place ([5.20](#520-heldplayers-who-is-held-in-place)), what props give off ([5.22](#522-what-props-give-off-and-a-drinks-colour)), the face with a prop ([5.23](#523-propfaces-the-face-with-a-prop)) the grips on one ([5.25](#525-grips-how-fingers-lie-round-a-thing)) the faces' tables ([5.26](#526-the-faces-tables)), the sounds ([5.15](#515-sound)), crouching ([5.27](#527-crouching)), mouths and holes ([5.28](#528-mouths-holes-and-what-goes-by-a-measured-body)), a DPS's bend and the test toy ([5.29](#529-a-spot-the-shaft-bent-into-it-and-the-test-toy)), what lies under the mouse ([5.30](#530-what-lies-under-the-mouse)), lining up with a DPS's speed ([5.31](#531-lining-up-how-fast-a-dps-goes-a-scene-lined-up)), the toy remote's toys on bodies ([5.32](#532-the-toy-remotes-toys-on-bodies)), leaning to a spot ([5.33](#533-leaning-to-a-spot)), voices and a DPS's sounds ([5.34](#534-voices-a-dpss-sounds-and-what-is-counted)), passing out ([5.39](#539-passing-out)), whose look a liquid has with your group ([5.40](#540-whose-look-a-liquid-has-its-stand-ins-numbers-your-group)), the liquids that stay ([5.45](#545-the-liquids-that-stay)), the camera ([5.41](#541-the-camera)), the phone's camera, mouse and photo ([5.42](#542-the-phones-camera-mouse-and-photo)), and faces as they are worn ([5.43](#543-faces-as-they-are-worn)) are split off.
- Most of stages 1 and 2 landed on the offline suites alone. `fixes.md` says per fix what was seen in the game.

Work is done **in place**: a file becomes a class where it is, with the same file name and method order, so that a branch can still be compared. Moves and changes of behaviour are separate commits.

## 2. Quick lookup: what to use instead of what

| You want to | Use | Not |
|---|---|---|
| Do something every frame | a named `FrameSteps.Step` in a list in `Frame.cs` | a call in `OnRender`, `OnFrameworkUpdate` or `DrawFrame` |
| End something on unload, turning off or logout | one row in `Stops` (`Unload.cs`) | lines in `Dispose`, `TurnOffEverything`, `OnLogout` |
| Know if a stored address is still somebody | `Presence.Has(address)` or `ObjectAlive` | a null check, or a cast and a read |
| Get a game object from a stored address | `ObjectAt(address)` | `(GameObject*)address` |
| Read a body's pose or root | `Pose`, `Root`, `MinionPose`, `FacePose`; expect null or false | walking the draw object yourself |
| Keep something by address | `ByAddress.Map`, `.Shared`, `.Set` | `new Dictionary<nint, …>()` in a field |
| Limit such a map | `ByAddress.MakeRoom(map, most, next)` | `Clear()` when full |
| Keep something about a skeleton | a field of `partial class Rig`, through `Skeletons.Of(pose)` | a dictionary by skeleton address or bone count |
| Know what you last wrote on a bone | `WrittenOn<T>` | a dictionary by pose address |
| Change or read a bone | `BoneAt`, `PeekModel`, `Read`; by name `BoneIndex`, `FindAnyBone`: see 5.9 | the game's own call, which doesn't check the index |
| Move a bone with all that hangs on it | `RotateSubtree`, `MoveSubtree`, then `MoveHungSkeletons` for head, hair and hat | a loop of your own over the bones |
| Turn, blend or wrap numbers and directions | `PlainMath`, `BoneMath`, `FaceMath`, by name alone: see 5.21 | a helper of your own in a feature's file |
| Know the time, or how long the frame took | `clock`, `lastDt`, `lastDtReal` (`FrameTime`) | a `Stopwatch` of your own |
| Leave out who can't be seen | `FarFromCamera`, `OffScreen`, `BothUnseen` (`Unseen`); for what is heard `FarAway` | the camera and the screen yourself |
| Pose somebody in the bone update | `RecordPre(actor)`, then `Follow(actor)` | a list of your own of who is posed |
| Know how a hand holds a prop | `grips.Ready(...)` some frames before, then `grips.For(...)`: see 5.25 | `GripWork.RpGripWork` in the frame |
| Have somebody look at a place for a moment | `propFaces.Heads.LookAt(who, place, seconds)` | turning the head yourself |
| Know where somebody's lips are, as drawn | `propFaces.Mouths.LipsOf(who)`: null until they've been measured, which the props do | the lips' bones |
| Have somebody's skin | `RequestSkin(actor)` in every frame it's wanted, then `Skin(actor)`: null until it is read. See 5.16 | a look into a map of skins, or a field that keeps one |
| Know where a point of somebody's skin is now | `skinNow.SkinPointNow(...)`, for a bone of it `SkinBoneNow`. If you posed them after somebody may have asked: `skinNow.Forget(actor)`. See 5.16 | the bones yourself, or a place kept from before |
| Know if somebody's clothes or body changed | compare `Worn(actor)` with what it was; null: not looked at yet | going over their models yourself |
| Keep something made from a skin | drop it on `SkinDropped`, or compare the skin's `Read` | a list in the library |
| Read what a character wears | `RequestSkin`, then `Skin(actor)?.Outfit`: see 5.99. A single file: `OpenModel(ModelReader, file)`, off the game's thread. Change nothing in what you get | a reader of your own |
| Have a skeleton's bones at rest | `Skeletons.Of(pose).Rest`, by index | `RestTransform` for every bone by name |
| Know who is in a DPS, stroked, kissing, licking or carried | a question to `scene.Dps`, `.Strokes`, `.Kisses`, `.Mouths` or `.Carries`: see 5.17 | a loop of your own, or a field that keeps one of them |
| Know how far down somebody is crouched, or put them there | `crouching.Level(who)`, `crouching.Set(who, level)`: see 5.27 | a level of your own; `ActorOne.Crouch`, which isn't it in GPose |
| Open a mouth or a hole, or know how far in something is | `openMouths.Note`, `openHoles.Note` each frame, `Inside(...)` to ask: see 5.28 | a state of your own, or a look into theirs |
| Pose a bone over the game's, for somebody the game may not pose each frame | `PosedBones.PutBack`, then `PosedBones.Write`; `PosedBones.Start` only to ask: see 5.28 | adding to what the bone has: it went on twice |
| Know where somebody's spot is, or how long a shaft is | `holeSpots.For(who, which)` and `holeSpots.World(...)`, `dpsBender.Metres(who, out ...)`: see 5.29 | reading the bones yourself |
| Know whether a prop can stand under the mouse, and where | `surfaceLook.SpotFor(...)`; `surfaceLook.Drop()` when you are done: see 5.30 | a look of your own, or a second user of `OverlayLayer.Surface` |
| Bend something along a spot's way in | `ShaftPath.Follow` with a `ShaftRoute`: see 5.29 | a copy of the bend |
| Know whether you are being lined up, or drawn off where you stand by it | `lineUps.Going`, `.Partner`, `.Has(who)`, `.Placed`: see 5.31 | a field of your own |
| Have a body feel something as it feels a toy, or know that it trembles with one | `toysOnBodies.React(run, now)`, `toysOnBodies.Trembles(who, now)`: see 5.32 | quivers, moans and faces of your own |
| Bring somebody's mouth to a spot, or know where their lips are | `leaning.To(who, new Lean(at, facing, w) { ... })`, `leaning.Mouth(who, out at)`: see 5.33 | a lean of your own, or a field that says how the next one is meant |
| Have somebody moan, or let them come in their voice | `voices.Impact(who, partner, speed, depth)`, `voices.Peak(who, start, receiver)`: see 5.34 | a sound of your own, or a queue |
| Count something for the statistics | a method of `tally`: see 5.34 | a count in the settings, raised where it happens |
| Start animations over together | `lineUps.SyncSoon(who, with)`: done in the next bone update | writing `LocalTime` yourself |
| Know who is in a DPS chain, or an animation's own speed under ours | `dpsSpeeds.ChainOf(who, withSelf)`, `.Group()`, `.OwnSpeed(control, now)`: see 5.31 | `PlaybackSpeed` alone: ours may be on it |
| Read the animations on somebody, or where their bones are as the game posed them | `AnimationControls`, `TimelineBase`, `BonesCenter`, `DrawOf` (`DrawnNow`), by name alone | walking the skeleton yourself |
| Know what of somebody's animation is another plugin's now | `AnimByOther(who)`, one `AnimBy` with all of it | two or three questions put together |
| Know whose legs are held, or which bones the hands have posed | `scene.Stances`, `scene.Posed`: as it is at that moment | `kissStances`, `handsPosedNow`, unless you change them |
| Save settings | `Save()` | `Interface.SavePluginConfig` |
| Have settings on disk now | `store.Flush()` | saving twice |
| Tell pairs of a setting that an actor of yours can have on its own | a writer that is handed its settings, called by a line of `MakeStateOut` with yours and by `RebuildStyle` with the actor's: see 5.24 | `config` in a helper it calls |
| Tell pairs of anything new | a line at the end of `MakeStateOut` (`StateTable.cs`): see 5.11 | text added to the hands' words, or a flag that says something has changed |
| Add a one-time settings change | a named entry in `Migrations.Named` | a higher `Version` |
| Hook a function | `GameHook<T>`: `Ready` when it's wanted, `Off` in a row of `Stops` | `Interop.HookFromAddress`, or a `Hook<T>?` field |
| Draw in the game's picture | ask `GhostHostReady(now, PictureFor.…)` first, then `overlay.Show(layer, frame)` every frame and `overlay.Hide(layer)` at the end: see 5.7 | the renderer directly, or a field that the graphics hook reads |
| Show the ghost of a hand | a `GhostKept`: `Capture`, then `Posed` | a mesh, a task and a "can't be made" of your own |
| Make a character | `ownObjects.Make(out var made)`: an `Own` to keep, or null when there is no room | `CreateBattleCharacter` |
| Know if it is still there | `own.There` | its slot and address compared yourself |
| Take one away | `ownObjects.LetGo(own)` | `DeleteObjectByIndex` |
| Take away what it is drawn with (a Penumbra collection, files) | `ownObjects.OnceGone(...)`, after `LetGo` | at once |
| Show something as a loose weapon model | `propModels.Want(owner, slot, look)` every frame it's wanted, then `propModels.Of` (what it's posed by) or `.ModelOf` (the model): see 5.8, 5.36 | `Weapon.Create` |
| Pose a prop, show it or put it somewhere | `propModels.By(owner, slot)`, a `Posable`, asked for each time: see 5.36 | a cast of the model's address, or a question which of the two ways it is drawn with |
| Know what a kind of prop is made of, or a look's files | `propPack.Ready()`, then `.Rigs`, `.Has(type)`, `.Paths(key)`: see 5.36 | the zip, or its folder |
| Read or put together a look's key | `LookKeys`, by name alone: `TypePart`, `SkinPart`, `HandlePart`, `LookKey` | cutting the text yourself |
| Take it away | stop asking: it goes 0.3 s later. At once in the next tick: `looseModels.LooseDrop`. Not to be seen from now on: `HideNow(owner, slot)` | `CleanupRender` and `Dtor` |
| Make a light, take it away | `ownObjects.MakeLight`, `ownObjects.LetGoOfLight`; ask `OwnObjects.LightThere` before each write to it | `Light.Create`, or a look at its memory to see if it's still one |
| Show a stand-in, fade it, put it somewhere | `StandInFor(holder, slot, look, at, size, fade, out var stand)`, then its bones by `StandInBones`: see 5.8 | `IsVisible = true`, `SetTransparency`, its skeleton's root read by yourself |
| Ask Penumbra for a character's files | `Skin(actor)?.Input` has them. Which collection draws somebody: `SkinDraw.Collection()`. New questions go into `ModPaths` | a call per file on the game's thread |
| Know that Penumbra, Glamourer or Customize+ has started again, so what we made in it is gone | `PluginStarts`: see 5.10 | a subscription and a flag of your own |
| Put a look on an actor of yours, or take it off | `actorLooks.Put`, `actorLooks.Off`: see 5.19 | a call to Penumbra, Glamourer or Customize+ of your own |
| Work something out off the game's thread | `Background.Run(name, stopping => ...)`: see 5.14 | `Task.Run`, `ContinueWith`, a thread of your own |
| The same for what somebody would miss, or what has to be put away | `Background.Surely(name, ...)` | `Run`, which is dropped when unloading begins |
| Read or unpack a file in the background | `FilesAhead`, `AskedAhead<T>` | a new `Background.Run` that may meet another one at the same file |
| Play a sound | `soundPlayer.Play(name, at, volume, ...)` or `PlayOf` (`Sounds.cs`), with `source:` who it is from: see 5.15 | an output, a mixer or a clip of your own |
| Let other plugins call something | `ipcGates.Add(name, answer, otherwise)`, `AddList`, `AddAction`: see 5.35 | `GetIpcProvider` and `RegisterFunc` of your own |
| Write a file the game will load | `WrittenFiles` | `File.WriteAllBytes` on the final name |
| Try something again after an error | `Retry`, `Retries<T>`, `ReadAgain<T>` | a `broken = true` flag |
| Borrow a list for a block | `using var lent = Spare.List(out List<T> list)` | `new List<T>()` each frame |
| Take one of the hands for the mouse, or let go of one | ask `DpsHasHand(who, side)` before taking it and `DpsHolds(hold)` before letting go (`HandDps.cs`) | a look at `hands[side]` alone: a hand DPS's hold lies there too, and it takes a lost hand back in the next frame |
| Know where a handle in the world is on the screen, or how the mouse moves it | `handleScreen.ScreenWays`, `.ScreenMove`, `.PhoneHandleProjection`: right in a selfie too, see 5.38 | the game's camera alone |
| Put a hand's fingers in a shape | `PoseSignFingers(...)` in `Plugin`; `PutFingers(...)` with the hand's frame, by name alone: see 5.38 | turning the joints yourself |
| Twist or grow one bone alone | `TwistArm`, `BulgeBone`, by name alone: see 5.38 | the bone, and then what hangs off it put back |
| Know whether somebody has passed out | `PassedOut.Is(who)`, and `PassedOut.Me` for you, on any thread. Whether 18+ things are refused with somebody: `LalaGuard`, which asks both: see 5.39 | the stage in `RemotePlayer.Out` |
| Know how a liquid of somebody's looks, or how they come | `fluidLooks.LookOf(from)`, `.StyleOf(from)`; for a new liquid's stand-in a number in `FluidSlots`: see 5.40 | `config.CumColor`, a number in the liquid's own file |
| Clean liquids up | `keptFluid.AskCleanAll()`, `.AskCleanSelf()`, `.AskClean(actor)`, from any thread. A new liquid gets a method that lets go of its own, called in `CleanFluids` (`Frame.cs`): see 5.45 | emptying another feature's lists |
| Keep a liquid lying on the floor, or know how much is kept | `keptFluid.KeepOnFloor`, `.StillHas`, `.Take`; `.Count`, `.OnMe`: see 5.45 | the groups and pieces (`Store`), which are for `CumKeepSync.cs` alone |
| Make something once by its key, the last so many | `Newest<TKey, T>` | a dictionary emptied when it is full |
| Know where the camera is, which way it looks, whether it's first person | `GameCamera`, by name alone: see 5.21 | `CameraManager` yourself |
| Write to a camera whose address you kept | ask `GameCamera.IsOne` first; before its field of view `FovThere`: see 5.41 | the address as it is |
| Hold the game's camera for the phone, or know that it's held | `phoneCamera`: `Follow`, `Turn`, `Zoom`, `Release`; `Held`, `OnPhone`: see 5.42 | the camera's distance or view yourself |
| Keep a button or the wheel from the game | `phoneMouse`: see 5.42 | another subclass of the game's window |
| Have somebody's face react, or know what mood it is in | `faces`: told by `Impact`, `Drive`, `Heard`; asked by `Of`, `Busy`: see 5.43 | the moods, which are private |
| Give faces something new to go by | a value in `FaceFacts`, filled in `FaceFacts.cs`: see 5.43 | asking another feature from `Faces` |
| Put one of the game's own faces on you | `heldFaces.Wear(id)`, `.Stop()`, `.Mine`: see 5.43 | the face slot yourself |
| Look up a gesture's name, shape, place or icon | `SignTables`, by name alone: see 5.44 | a table of your own |
| Write or read a sign's words for pairs | `SignText`, by name alone: see 5.44 | the text beside the feature |
| Read or measure a bone that may be your hidden head's | `PovHidden`, `PovUnhidden` of `HiddenHead`, by name alone: see 5.41 | the bone as drawn |
| Let an elbow or a forearm be dragged | an `ElbowPulls` of your own: `Take`, `Goes`, `Pulled`, `Kept`: see 5.37 | going by the elbow as it's drawn: that one is late |
| Know which props there are, whose, in which hand | `props`: `All`, `Find`, `Held`, `Holder`: see 5.46 | a list of your own |
| Hear that a prop was taken, let go of or is gone | `props.Taken`, `.Leaves`, `.Gone`, `.Cleared`, in `HearProps`: see 5.46 | a line of yours in `Props` |
| Know how drunk or high somebody is | `tipsiness`: see 5.47 | - |
| Know what somebody plays, and who is with them | `playing.TimelineNowOf`, `Playing.TimelineGroup`, `Playing.TimelinePartner`: see 5.48 | the timeline yourself |
| Have a body jiggle, or flinch | `jiggles`: `Impact`, `JiggleSlap`, `Flinch`, `Buzz`: see 5.51 | the bones |
| Have your own toys feel something | `ownToys`: `ToyDepthNote`, `ToyStrokeNote`, `ToyHitNote`: see 5.52 | the link |
| Log | `Log.Trace(area, $"...")` for what is only told, `Log.Warning` for what didn't work, `Log.Act` and `Log.Event` for what every support log should have. People as `Who(...)`, `APair(...)`, `AnActor(...)`: see 5.13 | `Log.Information` every frame; a name, code, path or `ex.Message` as a text |

## 3. Plugin.cs taken apart

Step 2.1: `860ce2c` (move), `88ee0a3` (`private` to `internal`), `9992aa7` (`Globals.cs`). All are parts of `Plugin` unless said otherwise.

| File | Holds |
|---|---|
| `Plugin.cs` | Services, windows, the constructor, `Save()`, `SettingsToSave()` |
| `Settings.cs` | Class `Settings`: everything saved |
| `Migrations.cs` | Class `Migrations`: changes to old settings files |
| `Commands.cs` | `CommandNames`, `OnCommand`: what each command does. Which words mean it: `CommandTable` (5.64) |
| `Frame.cs` | The frame's lists, `OnRender`, `DrawFrame`, `WorldSteady`, `/slappy step` |
| `Unload.cs` | `Dispose`, `TurnOffEverything`, `OnLogout`, `StopAll`, `Stops` |
| `Globals.cs` | `global using static` for `Plugin`, `Skeletons`, `SkinLibrary`, `SkinNow`, `MeasuredBodies`, `PenisMeasure`, `SoundEngine`, `SoundClips`, the eight classes of 5.21, `PictureView`, `PictureFrames`, `DrinkColour`, `GripWork`, `FacePoses`, `ExpressionPreviews`, `IdleExpressions`, `TongueRig`, `Arms`, `Sided`, `JsonNumbers`, `WarmList` and others taken out since |

**Globals.cs** lets a class outside `Plugin` name `Plugin`'s static members and nested types without a prefix. A class taken out gets a line too, if others use its statics or nested types by name alone. A suite that compiles single source files doesn't take `Globals.cs`, which names classes it hasn't got, but writes the line it needs itself (`tests/Hooks/Game.cs`, `tests/Sound/Program.cs`).

**Visibility.** The sweep opened members so that extracted classes compile. Some constants, static fields and computed static properties are still private. A step that extracts a class opens the ones it needs. New static methods and types in `Plugin` should be `internal`. No test checks that.

**Order in the constructor.** It matters:

1. `Background.Failed` is set. The store reads the settings. `Scene`, `Crouching` and `SkinNow`, which asks `Crouching`, are made, then `Arms`, which is handed `SkinNow`, then `RenderOrder` (nothing hooked yet), `SoundEngine` (nothing opened yet), `PairSounds` and `Sounds`, which is handed your own settings, and the other owners. Then the support log starts, so that a failing migration is in it. Known codes and counts are loaded.
2. `Migrations.Run`. If it changed something: a copy of the old file, `Save()`, `Flush()`.
3. Windows, UI and tick events, warm-up, listeners, commands.
4. `PresenceStart`, then `CrashNote.Start`.
5. Render hook, walk hook, IPC, nameplate and addon listeners.
6. `frameLists = MakeFrameLists()` **last**. Nothing of the frame runs before it is set (`CodeReady`).

## 4. The frame

Files: `Frame.cs` (lists), `FrameSteps.cs` (how a list runs), `Frames.cs` (`Frames`, which the game calls), `Warm.cs`.

### Three entry points

| Entry point | Method | Name in `Presence` | Runs |
|---|---|---|---|
| Tick | `OnFrameworkUpdate` | "the tick" | Before the game's own update |
| Bone update | `OnRender`, the render hook | "the bone update" | Around the game's bone update |
| UI | `OnDraw`, then `DrawFrame` | "the windows" | When Dalamud draws |

Each one waits for `CodeReady` (the lists are made and the warm-up is done or has taken 20 s), opens `CrashNote.Now?.During(phase)`, and starts a phase with `Presence.Begin(…)`.

### The lists

| List | When | Contents |
|---|---|---|
| `Tick` | Each tick | Stand-in kinds, loose models, mouse and keys, IPC changes, sync plugins, writing the settings |
| `Bones` | Bone update, world steady, plugin on (and up to 1.4 s after turning off) | Everything that poses, before the game's own |
| `Drawn` | Bone update, always, after the game's own | What must be known as drawn. Last: `deleting objects` |
| `UiFirst` | Each UI frame | Frame start, server info bar, toys, measured bodies, status notes, statuses over names |
| `UiTurnOff` | Once, when turned off | Resets, `TurnOffEverything`, DPS speed |
| `UiOff` | While off | Sync winding down, GPose settings, legacy movement put back |
| `UiOn` | While on | Sync, consent, movement, phone, props, signs, interaction, drawing helpers |
| `UiLast` | Each UI frame | Windows, quick bar, notifications |

The full order is in `tests/FrameSteps/order.txt`. Some places in `Bones` that matter:

- `weapons` comes early (it notes where weapons sit), `weapons follow` late.
- `actors` and `balloon` come before the poses that use them.
- `hands before`, `pose record`, `hands` stand in this order. Leash, fight, carry, kiss, DPS and props come after.
- `leash`, `phones`, `crowd`, `hands after phones`, `signs`, `stand-ins unheld` stand in this order (`1f45860e`). They were one step, so an error in a leash took the rest out. Signs need the head as the phone has turned it; the last hides what nobody holds (5.8).
- Faces, hair, mouth, holes and fluids come after the bodies are posed.
- `soft spacing off` must stay last.

### OnRender

1. `LookAtRenderOrder`, then `Presence.Begin`.
2. If `WorldSteady()` (logged in, not logging out, not between areas): `BoneUpdate()` (`renderFrame` counts on, nobody is followed yet: 5.9), then `Bones`.
3. **The game's original, exactly once, outside every guard of ours.**
4. `Drawn`, always.

The hook is never switched off by an error. `renderFrame` stands still between areas.

### FrameSteps: how a list runs

- A step is `new(name, run, failed?)`. The name is at most 47 bytes (UTF-8) and never a character's name. It appears in the crash note.
- Each step is guarded. If one throws, the thread's scratch values are cleared, `failed` cleans up, the next step runs, and the step is tried again next frame.
- Only `Bones` **rests**. After 10 failures in a row a step is left out for 2 s. When it is back, one more failure is enough for the next rest, twice as long, up to 60 s. A minute without a failure starts over. No step is ever off for good.
- Steps of the tick, of `Drawn` and of the UI never rest, so consent, sync and the let go key can't be left out for a while.
- The same error of the same step is logged once per 5 s.
- `frameLists.Resting` is what the settings window shows as paused.
- `HandsRunning` answers "can hands be posed": the hook is there and `hands` isn't resting. Use it instead of `renderHook.IsEnabled`. Whether we are on the bone update at all is `renderOrder.Hooked`.

### First runs

`FirstRuns` (`FrameSteps.cs`, `a2ed58f`): the first runs of `UiFirst`, `UiOn` and `UiLast` share 8 ms per frame, in order, at least one per frame. The bones, the tick and turning off aren't spread. No test checks that `Frame.cs` hands the lists their `FirstRuns`. Without it everything still runs, only not spread.

### Commands for it

| Command | Does |
|---|---|
| `/slappy step` | Lists the steps |
| `/slappy step fail <name> [seconds]` | Makes a step fail, to try the guard |
| `/slappy pose record <label>` | Records 60 frames of bones, to compare two builds with `tests/PoseCompare` |

All three only work where `TuningAllowed()` says so.

### The warm-up

`WarmUp` (`Warm.cs`) runs on quiet threads as the plugin loads. Our part of the frame waits for it, 20 s at most.

- It compiles every method of the plugin, and what generic types it uses need, also those made with plain numbers and addresses only (`cf64ca6`). That runs nothing.
- `WarmTables` really runs its entries: the game's tables that are gone through whole, and `PhoneCollision.Find` (`2f16f9b`), which searches the game's program for the camera's collision. Each is guarded alone. One that fails is left for its first use, but `PhoneCollision.Find` catches its own error, logs a warning and isn't tried again until the next load.
- `WarmSaving` (`f3fb6c8`) makes the settings' and the sync file's text once and throws it away.
- `WarmGates` (`3d3457c`) calls each set of types that putting a look on an actor needs, on the name `GrabbySlappy.Warm` with ourselves behind it. Dalamud makes a call to another plugin anew for each set of types, the first time it is called with them. No other plugin is asked for anything: Penumbra, Glamourer and Customize+ are called on the game's thread only, and what they compile in their first call stays there. If you change the types of a call in `ActorPlugins.cs` that `ActorLooks.Update` or `MakeSure` makes, or add one, change `CallOurselves` too. The calls for a clone of you (`LookOfYou`) aren't in it.
- `WarmSounds` (`bba1f67`) reads the short sounds, once our own code is compiled. The frame doesn't wait for it. The libraries' warm-up comes after it on the same thread.

Something a first use would hold a frame up with goes in there, if it can run off the game's thread. It must not read what the game's thread changes: `SettingsStore.Warm` works on a copy of its own, read from the same file.

## 5. Who owns what

### 5.1 Presence: who is there

Files: `Presence.cs`, `PresenceIdents.cs`, `PresenceCopies.cs`; wired in `PresenceStart` (`PresenceGame.cs`). Commits `9810042`, `5c4c5a9`, `7068666`, `685a63e`, `84e136e`, `f708bdc`, `bf1f48d`, `920aa5e`.

A static class. It reads the game's own object table, since Dalamud's list is only for the main thread.

| Member | Meaning |
|---|---|
| `Has(address, reader?)` | Is this address somebody right now. Any thread. Also true for a loose model of ours while it is drawn |
| `Place(address)` | Place in the game's list, or -1 |
| `Begin(phase)` | Starts a phase. Only the three entry points call it |
| `Made()` | Call after creating a character, so that it is found within the phase |
| `AsOf` | A number per phase, for caches good for one phase |
| `Number(address)` | Tells two objects at one address apart, from the next phase on |
| `Gone` (event, `nint`) | Raised as a phase starts, never within a step. **Not raised at present**: [section 10](#10-switched-off-presenceacts) |
| `Left` (event, `LeftWhy`) | `Zone`, `LoggedOut`, `TurnedOff`, `Unloaded` |
| `LetGo(body)` | A loose body is no longer ours |
| `You`, `IdentOf`, `NameAt`, `MyIdent` | Identity, from `PresenceIdents.cs` |
| `CopyOf`, `IsCopyOf`, `OriginalOf`, `At` | GPose copies, from `PresenceCopies.cs` |

Mind these:

- `Has` means "an object is at this address". It doesn't mean "still the same one" or "still ours". A copy let go of is still there until it is deleted 0.3 s later.
- Register listeners after `PresenceStart`. It empties both events.
- Copies are matched through Penumbra. Without Penumbra they are matched by name, and two of the same name can be mixed up.
- If a phase or a detour runs on an unexpected thread, that is logged once.

**The getters that ask it.** They return null (or false) for who isn't there, and log a refusal once per caller:

| Getter | File |
|---|---|
| `Pose`, `Root` | `SkeletonBones.cs` |
| `MinionPose` | `StandInBones.cs` |
| `FacePose` | `SkeletonBones.cs` |
| `ObjectAt`, `ObjectAlive`, `ObjectPlace`, `ActorAt` | `PresenceGame`, by name alone. `ObjectAt` refuses a loose model's body too: 5.8 |

### 5.2 ByAddress: what is kept per person

File: `ByAddress.cs`. Commits `0242af3`, `521cf67`, `a6d67d7`, `1acff93`, `1beb635`, `dc3782b`, `bc65ca7`, `46ca094`.

```csharp
private readonly Dictionary<nint, Foo> foos = ByAddress.Map<Foo>();
private readonly Dictionary<(nint Actor, int Side), Foo> bySide = ByAddress.Map<(nint Actor, int Side), Foo>(key => key.Actor);
```

`Shared` is the concurrent one, `Set` the set. Presence drops the entries of whoever is gone, before `Gone` is raised. At present that happens on logout (all entries) and for loose bodies only: see [section 10](#10-switched-off-presenceacts).

A field keyed by address that isn't made this way must be listed in `tests/Structure/byaddress.txt`, under a reason that is true for it. Reasons in use: filled anew each frame, handed on after GPose, more than the entry must end, kept through a redraw on purpose, and others.

`MakeRoom(map, most, next)` lets go of who is gone when a map is full, instead of emptying it. It lets go of nobody who is still there, so the map may grow past `most`. Only at four times `most`, and 1024 at least, is it emptied: something is wrong with it then.

### 5.3 StopAll: one place to end things

File: `Unload.cs`. Commits `bfae7e8`, `633bd16`, `c6ffb2d`, `8a68b4d`.

`Stops` is one table: a name, an action, and at which of `Unloaded`, `TurnedOff`, `LoggedOut` it runs. It replaces three separate lists. Each entry is guarded. A zone change has no rows; that is `Presence.Left`.

Order that must hold when unloading (kept by `tests/StopAll/order.txt`):

1. The drawing gate is shut before the graphics hook goes, so none is made again. Dalamud's telling of frames and resizes (`picture's frames`, `picture resized`) ends after it: the last frame has to end. `hooks made` does the same for all other hooks, before the first of them is given back.
2. Loose models and the phone's light go before the bone hook is removed, in one row (`loose models`), right after `objects at once`. From there on none is made any more.
3. Held people are let go before the characters that lead (`led and copies`). `heldPlayers.DisposeHoldHooks` does both: the held people first, then the hooks.
4. Characters of ours are deleted after the bone hook is off.
5. The settings are written after the tick is off. (On logout: last of all.)
6. `background work stopped` comes right after `hooks made`: from there on nothing begins in the background but what is done `Surely`.
7. `background work`, the one wait for all of it, comes after the last row that begins any (files deleted, counts written) and before `hooks left`.
8. `hooks left` comes after every hook's own row and before the support log is closed.
9. The crash note goes last.
10. `ears given back` (what sound goes through after a few drinks) comes after `background work stopped`, `ears` (its library let go of) after `background work`.

**Not every part has a row for logout.** A fight, props, held faces, zoom, the sequence, the target circle and whoever is led end by themselves in the next frames, because each looks for its person. That only works as long as `UiOn` runs with nobody logged in. Whoever makes it run "only while logged in" has to add rows for them.

`GrabbySlappy.json` has `CanUnloadAsync: false`. `OnRender` relies on unloading happening on the game's thread. Don't change one without the other.

### 5.4 SettingsStore and Migrations

Files: `SettingsStore.cs`, `Migrations.cs`. Commits `c7bc930`, `3ced138`, `fc2b0d6`, `20771e8`.

- `Save()` only marks the settings as changed. They are written 1 s after the last change and at most 10 s after the first. A failed write is tried again after 5 s.
- The text is made on the game's thread. A worker writes it to a `.new` file and renames it.
- Written at once: on unload, on logout, for a new sync code, and wherever `store.Flush()` is called.
- The text is the same, byte for byte, as Dalamud's own would be (suite `SettingsStore`).
- Top-level fields this version doesn't know are kept (`Settings.Unknown`), so a newer version's settings survive an older one.
- If the file can't be read, the plugin doesn't load. It doesn't overwrite the file.
- In GPose your DPS settings are saved as they were before GPose (`SettingsToSave`).

**Migrations.** `Run(config)` does the old ones by marks and by `Version`, which stays at 51. New ones go into `Named`: a name and an action. Names already done are in `Settings.Migrated`. An entry must tolerate being run twice. Before anything is changed the old file is copied to `settings_before_<version>.json`.

### 5.5 Hooks: GameHooks and GameHook

Files: `GameHooks.cs`, `HookOriginal.cs`, `RenderOrder.cs`. Commits `7888df2`, `e0b8b06`, `54c7908`, `620b76e`, `4805d35`, `44494b8`, `0787103`. The class `HookOriginal` itself was already upstream.

Each function hook has one `GameHook<T>` holding the hook, the game's own function, whether it is on, and the rests after a failure. `GameHooks.Hooked` is the only place that calls `HookFromAddress`.

| Member | Does |
|---|---|
| `Ready(now, address, detour)` | Makes it if need be and turns it on. False: not now. It logs why and rests: 5 s, doubling to 60 s, or an hour if `address` threw, which means that the function wasn't found. An address of 0 means "not known yet": no failure, nothing logged, asked again at once |
| `Settled(now)` | On, resting, or unloading: nothing to do. Ask it first where `Ready` would be called every frame, because the functions `Ready` is given are made anew each time |
| `Original` | The game's own function, for the detour. It may be null. It stays known after `Off`, for a call still on its way through |
| `Rest` | Off for now, kept. The next `Ready` turns the same one on again |
| `Off` | Given back. Twice is fine |
| `Make`, `On` | The two halves of `Ready`, which throw. Only for the graphics hook, whose rests are `OverlayGate`'s |

- **Unloading:** from the row `hooks made` on (`GameHooks.Close`) none is made any more. Each hook is still given back in its own row, because their order means something. `hooks left` gives back what is still there and logs its name. That should be none.
- A detour may run before its hook is stored. `HookOriginal<T>` closes that gap: `Begin`, `Set`, `Fail`, `Wait`. `Wait` gives null on the thread that is making the hook. On another it waits, at most 2 s in all, then gives null and logs one line. Every detour needs an answer for null.
- Ours goes in a guard. The game's original is called once, outside that guard.
- Users: the bone update (`RenderOrder.cs`), the movement input (`Walker.cs`), two camera hooks (`PhoneCamera`, `PhoneFlipCamera`), set position and set rotation (`HeldPlayers`: both or neither), the graphics hook (`Overlay.cs`: one, on `OMSetRenderTargets`. Never on showing or resizing the picture: 5.7).

**The game's sound** uses a second kind of hook. On a checked game version, `Ears` in `RpEars.cs` finds the equalizers on the last two mixes. `RpGameSound` swaps each object's function table for a copy with two entries pointing into `SlappyEars.dll`. The sound thread stays in native code. `GameHooks.Closed` stops new swaps into place. The crash note is marked before a swap and cleared when the last seat is released.

On leaving, the dll stops using the ears. We restore a table only if ours is still on top. After three seconds unreadable we release the seat for another device. Reuse waits at least 200 ms and until the dll has no calls inside. Another plugin can still call through an old table. One dll reference and up to two published tables (272 bytes) stay for the life of the process and are reused across reloads. Unloading frees the ears once calls drain. If a call is still inside after two seconds, its buffers and the claim on the seats stay too.

**Render order** (`RenderOrder.cs`, `OrderLooks.cs`; `e2fd464`, `b65a8cc`, `620b76e`). `RenderOrder` is a class of its own with the hooks on the bone update. It calls `OnRender` with the hook it is run by. If the bone update can't be hooked as we load, it is tried again from the tick (`KeepRenderOrder`). Customize+ must run after us. If it is seen running before us, another hook of ours is put on top. There are 12 of our hooks at most, the first included. It is looked at ten times, a second apart, again when a plugin changes, and otherwise once a minute. If the new one can't be put on, it is still known that Customize+ runs before us, and it is tried again.

### 5.6 CrashNote

File: `CrashNote.cs`, instead of `CrashTrace.cs`. Commits `695ef3a`, `4395fd4`.

It keeps a small memory-mapped file, `crash_note_<pid>.bin`, in the plugin's folder: what the plugin was doing. If the game closes, the next start shows it. Stacks go to `crash_trace.txt`.

| Call | For |
|---|---|
| `CrashNote.Now?.During(phase)` | An entry point |
| `Step` | Each step; `FrameSteps` does it |
| `Section(name)`, then `Section(null)` | The render thread |
| `Object(what)` | Making or deleting an object |
| `Drawing(unproven)` | The drawing gate's mark |

It holds feature names only, never a character's name, and nothing is sent. At most 280 names, for steps, sections and object work together. The frame's steps may use 250 of them (`FrameSteps` checks it) and use 210 now. It also holds the name of the session's support log file (`LogIs`, `aa62b09`), and the line at the next start says it. The bone phase only ends on a normal return, so a crash within the game's original is noted too. What it says shows what was running, not what the cause was.

### 5.7 The drawing gate

Files: `OverlayGate.cs`, `OverlaySwap.cs`, `Overlay.cs`, `OverlaySlots.cs`, `HandPreviewGpu.cs`, `GhostKept.cs`. Commits `a231244`, `2fba1f8`, `1c3ccec`, `1ec35e3`; step 3.3: `0ba9726` (move), `53d648c`, `dcf294e`, `3ca0ed4`, `41f3aaa`, `a0ab073`, `7a95bbd`, `85ee318`, `4578582`; one hook in place of four: `d7f25f3`, `b58c091`, `63fa819`.

**The gate.**

Everything drawn in the game's picture first asks `GhostHostReady(now, PictureFor.…)`:

| Kind | For |
|---|---|
| `Preview` | The hand preview and other ghosts |
| `Effect` | Smoke, pours, screens. Don't depend on the preview switches |
| `Look` | Reading depth. With both previews off, the game's collision is used instead |

- Setting `DrawInPicture` (on by default) turns all of it off.
- After a trouble it rests 5 s. Four in a row (nothing drawn between them, none more than 10 minutes after the one before) turn it off **for the session**. One that waiting can't change turns it off at once. That never changes a setting. The settings offer "Try again".
- Reading the depth, smoke, and drawing on the screen (pours, the drunk screen), when they fail on their own, rest 30 s on their own (`Looks`, `Smoke`, `Screen`). If the device itself is lost, all of the drawing is made anew.
- If the game ended while our drawing code was running, or while drawing was still unproven (its first 300 frames), it stays off for the next start.
- A failed renderer is disposed on a worker (`OverlaySwap`). One bad mesh is left out alone.

**What is drawn, and the hook.** `Overlay` is a class of its own, `Plugin` has one field for it, `overlay`. It is given the gate and three questions (is drawing on, is a preview on, is it being measured) and asks nothing else of `Plugin`.

| Member | Does |
|---|---|
| `Show(layer, frame)`, `Hide(layer)`, `Has(layer)` | The game's thread: the newest moment of one `OverlayLayer`. Show it anew every frame: after 150 ms it counts as old and isn't drawn |
| `Wanted` | Whether the hook has anything to do. The one place that says so |
| `Start()`, `Up` | The hook made; whether it is there. Only `GhostHostReady` calls `Start` |
| `Follow()` | Every frame (`DropUnusedNativeGhost`): goes along if the game has another swapchain or device |
| `FrameOver()` | Dalamud's `Draw`, right before the picture is shown: the frame is over |
| `Resizing()` | Dalamud's `ResizeBuffers`: the game's pictures are let go of |
| `Ticked()` | The first line of the tick, also while loading: ends a frame when Dalamud tells of none |
| `SeenThrough(matrix, eye)` | The camera of the next picture, for all that is shown |
| `Seen`, `SeenWide`, `Wish`, `StopLooking()` | What was seen under the mouse, what is asked, and the end of asking |
| `LastDraw`, `LastReached`, `Taken` | When a ghost was last drawn or tried; what it takes, for `Perf.cs` |

- **Layers:** four ghosts by rank (`Handle`, `Prop`, `Lean`, `Preview`: the first that isn't old is drawn, alone), `Smoke`, `Pour`, `Mood` (the drunk screen) and `Surface` (nothing drawn: the depth is read, and only while a preview is on).
- **A frame** is an `IOverlayFrame`: whole, never changed once shown, with the time and the camera it is seen through (`Through`, from `OverlayView()`, taken on the game's thread). One without a camera isn't drawn. The graphics hook never reads the game's camera.
- What a window shows is drawn in the **next** picture. So at the end of the step `handle ghost` all fresh frames get that picture's camera (`SeenThroughNow`).
- The scene's depth texture is held (`AddRef`) while it is drawn with. Between reading its address and taking hold of it there is still a moment in which it may go.
- **Another swapchain** (`OverlayChain`: addresses that are compared, never read). The views of the old one are let go of. For another device the renderer is made anew. If its function is another, the hook is given back and made again, each (`Hooks`) with the original it was made for, so a call still in an old one goes on rightly. This is the only time it is taken off before unloading.
- **The end of a frame and a resize come from Dalamud**, not from hooks of ours on `Present` and `ResizeBuffers`: RivaTuner, Steam and OBS sit on exactly those (upstream's `a559cfa`). `FrameOver` is subscribed by itself, before `OnDraw`: a frame ends also while we load and when our own drawing throws. It isn't a step of the frame, because a step rests after an error. Neither method lets an error out: Dalamud would stop calling it.
- **After `Resizing` nothing is drawn until the next frame is over:** nobody tells when the resize is done. If Dalamud tells of no frame for five ticks (a guess, not measured), that tick ends one, and from then on every tick does, until Dalamud tells again.
- **With logging on**, each time the hook is made, one line `[overlay] others in the game: ...` names the overlays it knows, and says of the three functions whether they begin with a jump (`taken`). For present and resize that may be Dalamud's own.
- **`GhostKept`** makes the mesh of a hand, elbow, foot or knee once, off the frame, puts it on the bones, and remembers one that can't be made. Used by the preview, a pose's lit handle and the leaning hand. A prop's ghost comes from its file and has a task for each kind of prop (`RpGhost.cs`).

**A new thing to draw:** one more `OverlayLayer`, a record that is an `IOverlayFrame`, a line in `Overlay.AtTargets` and one in `Overlay.Run`, with its own rest if it can fail alone. It must stand before `Surface`, and before `Smoke` only if it is a ghost.

### 5.8 Our own objects

Files: `OwnObjectsGame.cs` (`OwnObjects`, the only one who calls the game to make or delete a character, a loose model or a light), `OwnObjects.cs` (the rules, without the game: `Own`, `OwnCharacters`, `RetiredModels`, `LastJob`) and `LooseModels.cs` (which loose models there are, and whose). Commits `6bc9518`, `b897906`, `bfb154e` (move), `c298b00`, `52bb42f`; for models and the light `61a405a`, `93bcf64` (move), `c1505f0`, `86a0ab0`, `6a7d3b9`, `3ee52a7`, `1e71ce5`.

**Characters**

- **`ownObjects.Make(out made, out crowded)`** gives an `Own`, or null when there is no room. `crowded` says why if the game has too many skeletons to animate; null with no `Own` means no free slot. It uses slots 10 to 239, never GPose's first ten. NPC and pair copies, stand-ins, actors and the test copy each keep their `Own`; their index and address come from it.
- **An `Own` answers one of three things:** `There`, `Going` (hidden, about to be deleted) or `Gone`. Another address in its slot means gone, and once seen gone it stays gone, whoever is at that address later. Every bone update looks at all of ours. Its `Address` stays readable after that, only to forget by it what was kept.
- **`ownObjects.LetGo(own)`** hides now and deletes 0.3 s later, at the end of the bone update. Somebody else in the slot is left alone.
- **`ownObjects.OnceGone(action)`** is for what characters are drawn with: a Penumbra collection, a look's files. Call it after `LetGo`. It waits until everyone let go of by then is gone, not for one alone, and runs at once if nobody is going.
- What is under a copy (`FloorProbe.cs`, `e85ac5b`) is written into fields of the game nobody has named. So it is written only while the copy is there, and only on the game version in `FloorWords.KnownOn`. **After a game update** walk a copy into shallow water; if its steps splash, put the new version there.
- Characters are deleted at once only on unload, or when there is no bone update hook to do it later.
- **Room for one more skeleton** (`34e3fbba`, a move, and `55e12f30`). The game has 2048 places for skeletons and crashes at one more. `OwnObjects` counts them and has one limit for everything of ours, `SkeletonsFull` (1900): `Make` and `MakeWeapon` ask `RoomForSkeleton()` themselves, so nobody who makes something can forget to. What is made but not in the game's list yet keeps its place. It is said once in the chat, and again only after there was room. **No room is never for good:** whoever asks every frame gets it later, and an NPC you travelled with waits (`a07f1e83`). A copy of an NPC you take by the hand is asked for once a hold.

**Loose models and the phone's light.** A loose model is a weapon of the game's that belongs to no character. Props, leashes, the phone, toys and liquids are drawn with one, or with a stand-in where that can't be.

- **`LooseModels`** (`looseModels`) knows which there are, by owner and slot: asked for, made, swapped for another look, let go of. It knows nothing of props or Penumbra. What a look's files are and whether Penumbra gives them is `LooseLooks`' (`RpWeapon.cs`, 5.36), handed in as `LooseModels.Looks`, twelve functions: `LooseModels` is in the lowest layer, and what knows the looks is above it and needs it. Its fields are its own; ask `LooseAll`, `LooseSettled`, `LooseFailed`, `LooseLent`.
- **`OwnObjects`** makes and destroys: `MakeWeapon`, `MakeLight`, `LetGo(model, ...)`, `LetGoOfLight`, `StepRetired`. Both ways out end in `RetiredModels`: hidden in the next tick, destroyed in one at least 0.3 s later, a model once loaded, failed or 6 s old. The world's own list is asked first. What isn't in it any more the game has freed: it's forgotten, and the log says `[own] ... weren't in the world any more`. That is expected after a zone change.
- That the world's list holds lights as well as weapons was read in the game's program (2026.11.25.0000.0000), not seen in the game.
- The game may put a new model or light where one let go of was. `MakeWeapon` and `MakeLight` therefore end whatever still waits at that address.
- **A loose model's body has a skeleton and nothing else.** What poses it knows it by an address like a character's, but behind it are 16 KB of zeros with a `DrawObject` in them. `Pose`, `Root`, `MinionPose` and `Skeletons.Of` take it. `ObjectAt` answers null and logs `[own] <who>: asked for more than the skeleton of a loose model` once. Whoever needs more has owner and slot: `HideNow`, `propModels.ModelOf`. Some files (liquids, leash) still read its `DrawObject` by a cast of their own, which `ObjectAt` can't refuse (planned, 6.2 and 6.4).
- After `ownObjects.AllGo()`, the row `objects at once` when unloading, no loose model, stand-in or light is asked for any more. Ask `ownObjects.AllGoing` where you make something.
- All of it is on the game's thread, unloading too, so nothing is locked. `Presence.OnThread` logs once if somebody asks from another.
- `/slappy prop dev` lists each loose model: whose, slot, look, and when it was last asked for.

**Stand-ins** (`StandIns.cs`: [5.54](#554-stand-ins-and-their-looks); `7744302`, `d0f706f`). A stand-in is a character of ours that carries a leash, a prop or a liquid. It is shown only once its model is checked to be its own (`propModels.Checked`).

What a liquid is drawn with goes one way since `e207ed9a` to `4621796f` (offline only: `tests/Fluids`, `StandInBonesCases.cs`):

- **`StandInFrame`** (`StandInFrame.cs`) is a stand-in in this bone update, and no longer: a value, not to be kept. `StandInFor(holder, slot, look, at, size, fade, out stand)` in `RpWeapon.cs` asks for it, finds it, shows it, fades it and puts it there. False: it isn't there yet. No look: it has been asked for already. No fade: left as it is.
- Its parts can be used alone: `Find`, `Show`, `Fade`, `Place`. A drip finds its stand-in before it moves on and shows it after; the test toy is shown by `ShowStandIn` and isn't faded.
- **`StandInBones`**, static and by name alone, writes the bones: `PutShotBone` for a blob, `PutTubeBone` for a ring of any tube, with the model's spacing; `FoldBlobs` and `FoldTubes` for what isn't used, `TowardCamera` for a tube's wide side. Call them after `Place`: they go by where it stands now.
- `size` is for the game's culling, not for how big something looks. It differs by what is drawn (2 to 4, for what is kept as wide as its pieces lie), and so does the fade. Neither was changed.
- What is kept fades itself in over half a second, from when it is there and shown (`KeptStandIn`).
- `ShowStandIn(actor, holder, slot)` is left for the leash, the phone, the selfie stick, the toys and the test toy. Planned: onto `StandInFrame` with 6.3k, 6.4 and 6.6. `Balloon.cs` and `RpProps.cs` have rules of their own.

**A stand-in nobody holds is hidden in the same frame**, by the step `stand-ins unheld` (`standIns.HideUnheld`, `1f45860e`). `HeldStandIns` (no game in it) knows what is held: `hands before` empties it, `leash` and `phones` `Add` what they place and say `Done` at their end. Without `Done`, because the step failed or rests, its stand-ins were only not reached and stay as they are. Something else that holds one before that step adds it too; what comes after it shows its own again.

### 5.9 Skeletons: bones, and what is kept per skeleton

`Skeletons` is a static class in four files. Its members are used by name alone everywhere (`Globals.cs`). Suite `tests/Skeleton`.

| File | What is in it |
|---|---|
| `Skeletons.cs` | `Of`, `Rig`, `WrittenOn<T>`: what is kept per skeleton |
| `SkeletonBones.cs` | Bones found and read: `Pose`, `Root`, `BoneAt`, `PeekModel`, `Read`, `RestTransform`, `FindAnyBone`, `CachedAnyBone`, `BoneText`, the face's (`FacePose`, `FaceBone`), turns at rest (`RestTurn`, `ReferenceModelTurn`), and one bone's numbers (`ToVector`, `TurnOf`, `LocalOf`, `ComposeWith`, `Near`, `Same`) |
| `SkeletonBodies.cs` | Each one's record (`Body`, `Written`, `bodies`, `handBodies`), where a bone starts from (`StartOf`), the bone update's number (`renderFrame`), who is followed |
| `SkeletonMoves.cs` | Bones moved with all that hangs on them: `Subtree`, `Moved`, `RotateSubtree`, `MoveSubtree`, `MoveHungSkeletons`, and turned back to rest (`ResetToReference`) |

**What is kept per skeleton.** Commits `cd92091`, `68d9f00`, `9bbc637`, `beb28bf`, `cd1d746`.

`Skeletons.Of(pose)` gives a `Rig`. What a feature finds out about a skeleton (bone indices, rest turns, limits) is a field of `partial class Rig`, declared at the end of the file that uses it. That replaces dictionaries by address or by bone count, which could hand one skeleton's answers to another.

- Once a phase a skeleton is compared with its `RestPrint` (bone count, list addresses, 16 bones). If it differs, it gets a new `Rig`.
- At most 1024 are kept.
- Lists a `Rig` hands out, such as `LooseLinks` and `HairChains`, are shared. Never change them.
- `WrittenOn<T>` remembers what was last written on a bone, by pose and `Rig`, for at most 256 poses. The caller compares it with the bone, to tell "the game posed this again" from "still what we wrote".

**Who is followed.** Commit `4d7fb78`. Customize+ and others change bones after us. Whoever we pose is therefore compared: the bones as we leave them (`RecordPre`) with how they are drawn (`UpdateDelta`, in the UI after). Who that is, is said anew in every bone update:

| Call | Does |
|---|---|
| `Follow(actor)` | After `RecordPre(actor)`, by whatever posed somebody. Twice is once |
| `Follows(actor)`, `Followed` | Who has been followed in this bone update **so far**. After it, in the UI and the next tick, all of them. Only to look at |
| `FollowedLast` | Those of the bone update before |
| `Unfollow(actor)` | One of ours is let go of (a led copy) |
| `BoneUpdate()` | Begins a new one. Only `OnRender` calls it, and only while the world is steady |

- **What runs before the step `hands` asks `FollowedLast`.** Nobody has said anything yet by then. Today these are the springs (`Springs.Step`), which drop a body that nobody follows and nothing pulls, and the pose record.
- `FluidRecordPre` follows the liquids' people at the very end, so the joints' limits and the finger watch don't have them.
- `RecordPre`, `UpdateDelta` and `CancelAfterUs` are static in `SkinNow.cs`: they work on the body's record, which is there once whoever asks. `DeltaDue` is in `DrawnDeltas.cs`.

**Where a bone starts from.** `StartOf(body, bone, now)` gives the bone as the game posed it. If the game hasn't posed it again since our last change, it gives what was under that change, so that the change isn't added twice. It compares the bone with the record in `Body.Last` (`Written`):

| The bone is | Counts | Why |
|---|---|---|
| as we left it (`Same`, `Near`) | however old the record is | A paused pose stays as we left it |
| as it was drawn the frame before (`Body.Drawn`) | only if the record was written in this bone update or the one before (`Written.Frame`, commit `a7a4927`) | Customize+ and others change it after us. Without a change of ours in it, a bone as drawn is only an animation that moves slowly |

- A record stays after a hand has gone home. Whatever poses a bone notes it in every frame it does so, with a **new** `Written`: that is what sets `Frame`.

**Moves that aren't numbers.** Commit `14547e4`. `RotateSubtree`, `MoveSubtree` and `MoveHungSkeletons` refuse a move that isn't finite, and a turn of all zeros. None of the bones is moved then, and the log says `[bones] <who>: moves bones by what isn't a number` once for each caller. A bone that already holds such a number from the game isn't looked at.

**`bodies` and `handBodies`** are two records on purpose: [decisions.md, 5](decisions.md#5-who-is-there-addresses-skeletons-caches). `BodyFor` and `HandBody` give one's record and make it if there is none.

### 5.10 Small helpers

| Class | File | Use |
|---|---|---|
| `Spare` | `Spare.cs` | Lends lists, sets, maps and arrays for one block, per thread. Never for something that leaves the block: a field, a return value, a closure, a task. What `Spare.Same(was, now)` returns (`dpsHeld`, `toyTargetsNow` and others) is shared: don't change it |
| `FirstTouch` | `FirstTouch.cs`, `WeaponFollow.cs` (`417fd82`) | Notes a body's weapons when its `Pose` is first asked for in the bone update. A step that moves a body before asking `Pose` must call `FirstTouch.Of` first |
| `ModPaths` | `ModPaths.cs` (`37b54c2`, `6eeb5883`), its calls in `ActorPlugins.cs` | Asks Penumbra for the drawn character's files, all at once on the tick, one character a tick. What that doesn't say is asked by collection, off the game's thread: see 5.99 |
| `PluginStarts` | `PluginStarts.cs` (`0d2df80`, `0d0e7af`) | Another plugin started again. Penumbra says so itself (`Penumbra.Initialized`); for Glamourer and Customize+ Dalamud does (`ActivePluginsChanged`). It is told on any thread and asked in `DrawFrame`'s list. `Penumbra()`, `Glamourer()` and `Customize()` each answer yes **once a start**, so each has one asker: the first the step `leash actors` (`UpdateStandIns` in `Frame.cs`), the other two `actors kept` (`UpdateActors`). What else has to be made again goes there, beside `actorLooks.PenumbraStarted` and `LinksAgain`, or `actorLooks.OthersStarted`; a second asker would take the answer from the first. `Unlisten` is the row `penumbra listener` in `Stops`, for all three |
| `FilesAhead`, `AskedAhead<T>` | `FilesAhead.cs` | A queue for background file work, one after another: two never at the same file. It runs on `Background` (`31648b4`). `Later` is dropped when unloading begins, `Surely` is written all the same. `Plugin` has one, which writes the stats and the known codes too (`79e2dc5`); `SettingsStore` has its own, so that settings don't wait behind a leash's texture. The class was upstream before |
| `WornLooks` | `WornLooks.cs` (`e8afe73`, `e856ecfc`) | What people wear, and who is looked at when: see 5.16 and 5.99. No game in it |
| `WrittenFiles` | `WrittenFiles.cs` (`a7eb5a9`, `96d56b6`) | Files the game loads are there whole or not at all |
| `PackFolder` | `PackFolder.cs` (`9029b76`, `f7bae56`) | The unpacked props |
| `Retry`, `Retries<T>`, `ReadAgain<T>` | `Retry.cs` | Something that failed rests and is tried again |
| `SyncMessages` | `SyncMessages.cs` | Joins incoming messages. Longer than 128 KB: left out |
| `StateTrim` | `StateTrim.cs` (`eb09284`, `f2b2e9e`) | What goes out of your own state when leaving out looks isn't enough: see 5.11. No game in it |
| `StateOut`, `StateText`, `StateList` | `StateOut.cs`, `StateText.cs` (`ac00ed40`, `48c69c13`) | Your state put together and sent: see 5.11. `text.Number(v)` writes a number as pairs are told it, `StateList` a list that isn't there while it is empty. No game in them |
| `StandardMovement` | `StandardMovement.cs` | The only switch between legacy and standard movement. Reasons: `StandardWhy`. `LegacyWasOnOf` remembers what to put back |
| `SharedClimax`, `FightSparring` | same names | Rules without the game in them, tested offline |
| `SlapQueue` | `SlapQueue.cs` (`0773371`) | Which click's slap goes when: each hand waits for its own last one, one click waits per hand. What may be slapped is asked in `Grabbing.cs`: `SlapAllowed`, `SlapStillMeant` (and `GrabAllowed` in `Interaction.cs`). Which of your own arms the mouse goes through: `ArmsNotThere`, for both ways of picking |
| `CharacterStatus`, `StatusLine` | same names (`42e9fb2`) | A status over a name: see 5.12 |
| `DrawnBone`, `LegsDrawn`, `ShaftsDrawn`, `SoftSpacing`, `SweptSpots` | same names | Geometry without the game in it. For a shaft's joints as drawn, ask `ShaftJoints` |
| `PoseRecorder`, `PoseFile` | `PoseRecord.cs`, `PoseFile.cs` | Pose recordings |
| `GatedLog` | `GatedLog.cs` | All log lines go through it, to Dalamud's log and to the support log: see 5.13. `Log.Trace(area, text)` is only written with logging on |
| `SupportLog`, `LogLine`, `ActionWatch`, `SupportSettings` | same names (`aa62b09`) | The support log: see 5.13 |

### 5.11 Your state going out, a pair's arriving

**Going out** (`ac00ed40` to `8da7a3bb`; suites `Contracts`, in `Writers.cs`, and `Garbage`; not tried in the game). `StateOut` has an ordered list of 61 writers, each with a name. The list is `MakeStateOut` in `StateTable.cs`; `ServerLink.SendState` asks it to send.

- **A writer** adds its words, each with its comma before it, to the `StringBuilder` it is handed, or answers with them. It writes nothing for what is off. The order is that of the words on the wire: a new writer goes last. An object whose method the list names directly has to be made before `MakeStateOut()` in `Plugin`'s constructor.
- **Left out when it is too long:** `StateOut.Looks` or `StateOut.Moves` after a writer leaves it out whole. One that leaves out only a part of its words takes `without`, as props, leashes and both consents do. It is an argument now, not a field.
- **A writer that throws** costs the others nothing. Its words stay as pairs last had them, because a word that is missing means "no" or "over" to them. It is said once in the log. If it throws before anything has gone out, its words are missing.
- **No feature says that it has changed.** The text is put together some 30 times a second and compared with what went out last: [decisions.md, 3](decisions.md#3-contracts-settings-wire-ipc).
- `Anew()`: another connection, nothing has been said yet. `Again()`: the server has forgotten it.
- The words `na`, `nm` and `ng` of an arm belong inside their hold. `ArmSync` writes them there and reads them.

**Arriving:**

`StateIn` (`RemoteHands.cs`; `f1c183c1`, before that `13cbaa3`, `d9c87c1`) has an ordered list of readers, each with a name and a guard of its own. The list is `MakeStateIn` in `StateTable.cs`. Consent, touch, hair and letting go come first. A reader that throws costs only itself, and is said once for each pair. A new word gets a line of its own, after those. What a pair said is kept in `RemotePlayer`: [5.71](#571-remoteplayer-what-a-pair-said).

If your own state is too long for one message, props are left out first, then looks, then jiggle, mouth and holes, and then your yes to hands and leashes of those further off (`StateOut.Send`). Only if that isn't enough, `StateTrim.Fit` takes whole words out of the finished text, the longest first, and what you agree to last. Hands, refusals, "let go", counts and `duo` always stay. The lists `Must`, `Yes` and `Refused` in `StateTrim.cs` say which word is what. Why, and what it costs: [decisions.md](decisions.md#what-a-state-leaves-out-when-it-is-too-long).

What pairs send and a later step takes waits in queues with a limit: starts of fluids, drips and cleans 32 each, the newest; sets of cum and their cleaning 256 together. Swaps along a chain of hands are taken three a second from one pair.

### 5.12 Statuses over names

Files: `StatusLine.cs` (the list, and the bytes of a line; no game in it), `CharacterStatus.cs` (state, name plates, command, and the window `StatusWindow`). Commit `42e9fb2`. An example of a feature in a class of its own: `Plugin` has one field for it, and it gets what it needs in its constructor (settings, pairs, who a character is, who is hidden), not `Plugin`. Only its window takes `Plugin`, as every `ZoomWindow` does.

- What you picked is kept in memory only. It ends with a click, another character or a new load. A pair's is `RemotePlayer.Status`.
- The step `statuses` (`Tick`) is last in `UiFirst`, so it runs with the plugin off too: that is how turning off takes the lines away. It asks the game to draw the plates again only when who has which changed, and once after loading.
- `Write` puts the line before whatever comes first on the plate: a title over the name, else the online status icon, else the name. It takes an old line of ours off first, because the game doesn't write a plate's text anew each time. It is subscribed before `HideHiddenNamePlates`, so that a hidden character shows none.
- When a copy walks in a pair's place, the line is over the copy.
- Unloading (`Stop`) takes our lines out of the game's own name plate texts (`StringArrayType.NamePlate`). A redraw alone would leave them, as nobody of ours is called any more by then.

### 5.13 The support log

Always on. It keeps what happened in the last three sessions, so that a player can send one file with a bug report. Commits `aa62b09`, `65c922e`. Why it is made this way: [decisions.md, 13](decisions.md#13-open-upstream-pull-requests).

| Class | File | What it does |
|---|---|---|
| `GatedLog` | `GatedLog.cs` | What `Log` is. Gives each line to Dalamud's log and to the support log |
| `LogLine<TGate>` | `LogLine.cs` | Builds a line twice: whole, and fit to be sent. The compiler hands over the text in the source and the values apart, so nothing is searched for names afterwards |
| `SupportLog` | `SupportLog.cs` | The files, the people's other names, the export. No game in it |
| `ActionWatch` | `ActionWatch.cs` | Is shown each frame what is going on, and tells what begins and ends. No game in it |
| `SupportSettings`, `CommandWords` | `SupportSettings.cs` | Which settings and command words may be told; the words come from `CommandTable` (5.64). Lists of what may, not of what may not |
| part of `Plugin` | `Doings.cs` | Reads the game for them: who somebody is, what is going on (`WatchActions`), what an export says first |

What gets where:

| Call | Dalamud's log | Support log |
|---|---|---|
| `Log.Error(...)`, `Log.Warning(ex, ...)` | Always | Always |
| `Log.Warning(...)` without an error | With logging on | Always |
| `Log.Act(area, ...)`: somebody did something. `Log.Event(area, ...)`: the plugin did | With logging on | Always |
| `Log.Trace`, `Information`, `Debug` | With logging on | With logging on |

**What a value becomes in the support log:**

| Value | There |
|---|---|
| Numbers up to 32 bits (not `uint`), `bool`, enums, vectors | As they are |
| `Who(address)`, `APair(code)`, `AnActor(actor)` (a `Someone`) | "you", "pair 1", "NPC 2", "actor 1", the same one as long as the session lasts |
| `new OurText(text)` | As it is. Only for text out of our own code |
| `new Instead(whole, sent)` | The second one |
| An error | Its type. Given as `ex`: also its inner errors and where they came from, without what they say |
| A text in quotes in the call itself, as in `{(left ? "left" : "right")}` | As it is |
| Anything else | `(hidden)` |

- **Files:** `support_log/session-<time>_<pid>.log` in the plugin's folder, a new one with each load and each login after a logout, the newest three kept. The export is `SlappyGrabby-log-<time>.txt` beside them, a zip past 8 MB; the one before is deleted.
- **Writing:** a thread of its own, within a second, at once for an error or a mark. That much is missing after a crash.
- **Limits:** ten lines from one place in the source, then one in 10 s with how many were left out (`Act` isn't held back); 200 lines a second; past 4 MB a session only warnings and errors, past 5 MB nothing.
- **The step `action watch`** (`WatchActions`) is near the end of `UiOn`. Something away for less than 0.3 s isn't over. A feature doesn't report to it: `WatchActions` reads what there is (`scene`'s five facts, `holds.Own`, `toyboxNow` and others). A new kind of doing gets a line there.
- **Ending:** `support log` is the last row of `Stops` but for the crash note, so what fails while unloading is in it.
- **For players:** Settings, **Diagnostics**; `/slappy mark` puts a numbered mark in.

### 5.14 Background work

File: `Background.cs`, suite `tests/Background`. Commits `31648b4`, `79e2dc5`, `5f3c80c`, `96ba63e`, `4cbfb97`.

A static class without the game in it, because half of its callers are static. It is the only place with `Task.Run`.

| Member | Does |
|---|---|
| `Run(name, work, after)` | Begins `work` on another thread and hands it the token for stopping. With `after`: once that task has ended, whichever way. Not begun by the time unloading begins, or asked for later: never done, and the task is a cancelled one |
| `Surely(name, work, after)` | Done also when unloading has begun by then, and waited for. For what somebody would miss (a photo, the stats, a recording) and what has to be put away (an actor's unpacked files, a renderer let go of) |
| `Enter(name, work)`, `Leave(name)` | For what is asked for in every frame, without a task each time: `Enter` queues it on the thread pool and counts it in, `Leave` is the last thing it does itself. False once unloading has begun: not queued. What it throws is its own to catch |
| `Stopping` | The token, for code further down that isn't handed it |
| `Close()` | Unloading has begun. The row `background work stopped` |
| `Left(most)` | Waits for all of it, at most that long, and gives the names of what still runs. The row `background work`, 5 s |
| `Failed` | Told what a piece of work threw, once a name. `Plugin`'s constructor sets it: `[background] '...' failed` |

What follows for whoever uses it:

- **Unloading waits on the game's thread, and no frame is drawn meanwhile.** Whatever waits for that thread (`RunOnFrameworkThread`) or for a frame (reading a picture off the card) waits with the token, `WaitAsync(Background.Stopping)`, or it holds the unload up for the whole 5 s. A photo's file did until `9528fe0`; Dalamud writes it once we are gone. A job queued for the game's thread may still come up after we have gone: it asks `Stopping` first and then touches nothing. Skins queue none: the tick looks whether a worker is through (5.99).
- **A long piece of work looks at the token now and then.** An actor's look, a skin's models, APE's warm-up, the undressing's lookup and the skeleton finder do. Building an arm's body and unpacking the props don't, once begun: unloading waits for them.
- **A reader asks `IsCompletedSuccessfully`** before `Result`. A cancelled task isn't an error and isn't logged.
- The name goes into the log and the support log: words of ours, nobody's name.
- Sync's and the toys' loops run on it, but end by a token of their own in their rows (`sync`, `toy links`), before the wait.

Not in it, on purpose: the warm-up's threads (`Warm.cs`, ended by `warm up`), the support log's writer, which has to outlive all rows that may fail, and the sound library's own threads. `Structure` counts `source` only, so what the submodules begin isn't seen by it: Aftertouch's `LatestJob` (waited for in the row `picture hooks`, 6 s at most), APE's thread that measures bodies (told to end in the row `measured bodies`, not waited for, `adb698a`) and its reading for the body view (`LiveBody`, neither). `ArmWork` (`ArmHold.cs`), which is queued in every frame an arm is worked out, is in it since `a1b9777f`, by `Enter` and `Leave`, as `an arm`. One that was queued but hasn't begun when unloading does nothing.

### 5.15 Sound

Suite `tests/Sound`. Commits `e7d8442` (move), `bba1f67`, `bc858c3`, `91f3515`, `90b9f9b`, `df4c52d`, `205c700`; what is asked for, step 6.1m: `2a19a2e3` (questions first), `348289ba` (move), `80dd5e66`, `83adba56`. The first four classes and `PairSounds` have nothing of `Plugin` and no game in them: the suite compiles them alone. `tests/Fluids` asks `Sounds` in the built plugin. 6.1m wasn't tried in the game.

| Class | File | What it does |
|---|---|---|
| `SoundEngine` | `SoundEngine.cs` | Keeps an output open on the device the game's sound is on, and plays clips on it. Also the voices being mixed (`SoundVoice`), who is hushed (`SoundHush`) and a pair's channel (`PairChannel`) |
| `SoundOutput` | `SoundOutput.cs` | One output with its mixer and reverb, made whole or not at all. The two ways to one: `LowDelay`, then `Plain` |
| `SoundClips` | `SoundClips.cs` | The clips out of the dll, read off the frame and kept |
| `SoundReverb`, `SoundSend`, `ReverbSet` | `SoundReverb.cs` | The room echo. Not worked out while nothing is in it |
| `AudioSessions` | `AudioSessions.cs` | Which device the game's sound is on, which ones are controllers, whether this is Wine. `From` decides whether ours moves |
| `Sounds` (`soundPlayer`) | `Sounds.cs` | What is asked for: whether that kind is on, how loud, how far, from which side, through whose channel |
| `PairSounds` (`pairSounds`) | `PairAudio.cs` | Whether a pair is heard, and through which channel. `PairAudioSettings`, beside it, is saved: its name and namespace stay |
| `SoundFx`, static | `SoundFx.cs` | The room by distance, the reverb as set, the dev window's Sound FX tab |

What a DPS sounds like, and the voices, are in 5.34.

`Plugin` has three fields for it. `sounds` is the engine:

| Member | Does |
|---|---|
| `Step(reverb)` | Every frame, in the step `sounds`: takes over what is ready, looks for the game's device every 3 s, opens an output if there is none |
| `Ready`, `Play(...)` | Whether there is an output; a clip played on it |
| `Failed()` | Playing threw: the output is let go of and opened anew after 5 s. False: it rests for that already |
| `Stop()` | Unloading, the row `sounds`. An output still opening is let go of once it is open; the row `background work` waits for it |
| `Clips.Of(name)` | The clip, or null while it is read. `Known`: only if it is there. `Keep`: one made elsewhere. `Ahead`: read it now, off the frame |

`soundPlayer` and `pairSounds`:

| Member | Does |
|---|---|
| `soundPlayer.Play(name, at, volume, ..., source)`, `PlayOf(family, takes, ...)` | A sound, or one of several takes. `source`: the address of who it is from, so that a muted pair is silent. Put in a queue, played by `Tick` |
| `PlayClip(clip, ...)` | A clip made by the caller |
| `Clip(name)` | The clip, a take out of a voice's file included. Null while it is read |
| `DpsHeard(owner)` | Whether sounds of that one's DPS are heard, by **Other people's DPS**. Asks `Scene` |
| `From(...)`, `GameVolume(voice)` | How loud, from which side and through how much room a place is; the game's own volume |
| `Tick()`, `Clear()` | The step `sounds`: plays what is in the queues. The row `pair voices`: nothing asked for is left |
| `pairSounds.Allow(source, out channel)` | Whether it may be heard. Nobody of the pairs: yes, without a channel |
| `Mute`, `Stop`, `Refresh`, `Promote`, `Sweep`, `HeardUntil`, `Prefs` | One pair muted or not, stopped at once; the settings changed; an auto pair that became a direct one; old channels dropped; when a pair was last heard; the saved choices |

What follows for whoever uses it:

- **Which kinds of sound are on, how loud and how far is always asked of your own settings**, also while an actor's settings stand in for yours.
- **All its state is the game's thread's.** Opening, letting go, looking for the device and reading run in `Background`, and their answers are taken over in `Step` or `Of`. Only what the output's own thread reads is `volatile`.
- **A sound asked for without an output, or before its clip is read, isn't played later either.** That is why the output is opened as the plugin loads and the short clips are read ahead. Voices and the DPS's sets (`dps_...`) are long and are read when somebody is first in it.
- A new short sound in `source/Sounds/` is read ahead by itself. Its first use needs nothing.
- A test that starts the built plugin has no way to a real output: `Headless.cs` empties the field `ways`.

### 5.16 Skins and measured bodies

Suites `tests/SkinKeeper` and `tests/SkinSurface`. Commits `37bf362`, `0194564`, `258cf03` (moves), `52c578d`, `04a850f` (who asks), `1680c6b` to `292983a` (changes). Not tried in the game.

| Class | File | What it does |
|---|---|---|
| `SkinLibrary` | `SkinLibrary.cs` | Who has which skin, what they wear, when one is read |
| | `SkinReading.cs` | The outfit opened and read into points, off the game's thread: 5.99 |
| | `SkinSurfaces.cs` | The skin as a surface, for the few who need it |
| | `SkinBaseHands.cs` | A race's bare hands, for the ghost of somebody whose hands aren't in what they wear |
| `CreatureSkins` (`creatures`) | `CreatureSkins.cs` | A minion's skin |
| `SkinCloud`, `SkinVertex`, `HandPoint` | `SkinCloud.cs` | One skin as read |
| `SkinNow` (`skinNow`), `SkinMoves` | `SkinNow.cs` | Where each bone and point of a skin is in this frame. An object `Plugin` makes; three methods are static |
| `SkinKeeper<T>` | `SkinKeeper.cs` | How long a skin is there and whose turn it is. No game in it |
| `WornLooks` | `WornLooks.cs` | Who is looked at when. No game in it |
| `MeasuredBodies` | `MeasuredBodies.cs`, `MeasuredParts.cs`, `MeasuredWhat.cs` | Bodies as APE measures them, where each part is now, the types |
| `PenisMeasure` | `PenisMeasure.cs` | How thick a shaft is, from the models |

All but `SkinNow` are static and named without a prefix. What they need of the plugin is handed in by its constructor: `UseSkins` (also whose body is yours, `5a1667e`), `UseMeasured`, and for `SkinNow` a `SkinMoves`: what a crouch and a phone did to a body after it was posed.

| Member | Does |
|---|---|
| `RequestSkin(actor, ghostHand)` | Wanted: read if it isn't there or they wear something else. Asked every frame. Only on the game's thread |
| `Skin(actor)` | The skin, or null: none, or not read through yet. Any thread |
| `SkinBeingRead(actor)` | Read right now, or waiting for a turn |
| `Worn(actor)` | What they're drawn with, as a text to compare. Null: not looked at yet, ask again |
| `RequestSurface(actor)` | The surface wanted. Then `Skin(actor)?.Surface` |
| `OpenModel(ModelReader, file)` | One model file, opened by APE and shared: don't change it. Off the game's thread |
| `SkinPrepared` | A skin is about to be given out: what goes with it is made ready (`skinNow`, `ghostSkin`) |
| `SkinDropped` | A skin has been let go of. `Plugin`'s constructor drops what was made from it: the shaft's tip (`dpsBender.ForgetTip`), where the ring and the clamps lie (`toysOnBodies.ForgetSkin`), `hairSets` |
| `ForgetSkin(who)` | A copy of ours is taken away: somebody else is at its address next |

How it goes:

- **Two skins are read at once.** You and whoever your hands hold or a hug waits for come first (`HeldBy`), then the one asked for last. Whoever waits and isn't asked for again within 10 s is forgotten. Somebody whom you ask for **once** and then wait for has to count as held meanwhile, as `HugWaitsFor` does, or a crowd that is asked for in every frame goes first. Surfaces, minions and the bodies' measuring don't count among the two.
- **How long one is there:** until nobody has asked for it in two minutes and its person has gone or is over 15 m off. Over 256 MB together, those nobody has asked for in 30 s go too, near or not, the longest first; yours and whoever's your hands are on stay (`40e5f0a0`). One is 5 to 30 MB in a mod's clothes, 2 to 4 in the game's own. In other clothes, or gone by `Presence`, it isn't given out from that moment and is kept 10 s more, 16 of them at most, under who it was and what was worn: back within that time, they have it without a reading. While `Presence.Acts` is off, nobody counts as gone: then it's other clothes that do that, or somebody else at the address, which is seen when their skin is asked for (`be1f2b0`). That goes by `Presence.Number`; the same person with another number, after a change of zone, keeps theirs, and the number 0 counts as no other. A minion's skin doesn't go by the number: another minion at the address can have the last one's for about a second. What is known of somebody's tail (`tailKnown`) goes when their skin is let go of (`65404e9`).
- **What was read of a skin never changes once it is `Done`**: its points, bones, rest pose and patches. Whoever still reads one that was let go of, a ghost made beside the frame, may go on to its end. Some things are still added to it, each worked out from the reading when first asked for (`RestUndo`, `Slots`, `GenitalBone`, `TailFit`, `PalmDepth`, `WristPoint`), and some come and go: its surface with all that belongs to it (`Built`), the ghost's meshes (`Ghosts`), both swapped in whole, the mouse's own arrays (`PickScratch`), and when it was asked for and by which one at the address (`CheckedAt`, `Number`).
- **Where a skin is now isn't on it.** `SkinNow` (`SkinNow.cs`, `skinNow` in `Plugin`) keeps that by who has it: each bone is read once a frame, by whoever asks first (`SkinPointNow`, `SkinBoneNow`). Whoever poses a body after that calls `skinNow.Forget(actor)`, or `Forget(actor, side)` for one arm; without it, whatever asks later in the frame gets the place from before. The ghost puts back what it read with `Keep` and `PutBack`. A climax that moves somebody after a kiss notes it on the body (`Body.ClimaxPosedFrame`). Commits `4c3d484` to `9c25944`, the move is `c7c3eb3`. Not tried in the game.
  - `Forget` covers every skin kept for somebody, up to four, so also the one from before they changed clothes that a hand is still on. Until then only the skin they have now was read again.
  - Ask it on the frame's own thread only: what it keeps has no lock.
  - It still asks two statics of `Plugin`: `OnBoneThread` and `ArmOrHandSide`. Planned: 4.7. `Keep` and `PutBack` go when the ghost has a `SkinNow` of its own. Planned: 4.4.
- **An outfit is opened once** for all who want something of it (5.99). Only toys, minions and a mouth without a skin open single files, with the same reader. `HairFall` reads the hair's physics file itself.
- **What somebody wears is looked at** once in half a second for each, two people in a frame; a copy for a reading counts as a look. Past that you get what was last seen, or null if somebody else is at the address since.
- **The collection** is the one that draws somebody, a temporary one too (`SkinDraw.Collection()`). `GetCollectionForObject` names a saved assignment even then. What stands in for the hands' models is asked by character, on the tick.

Still `Plugin`'s: picking and landing on skin points (`SkinPoints.cs`, `SkinSurfaceGame.cs`), `SkinTrack.cs`, both planned for stage 4, and who is measured because of a leash, a hold or a shot (`MeasuredTied`, `MeasuredShotAt` in `Plugin.cs`, planned: 6.5). What a DPS, a plug and the tip make of a measured body: [5.28](#528-mouths-holes-and-what-goes-by-a-measured-body).

### 5.17 Scene: who is with whom

Suite `tests/Scene`. Commits `b2e9b68` to `68e74d5`. Not tried in the game.

`Scene` (`Scene.cs`) holds what is going on in this frame and many ask about. `Plugin` has one, `scene`. No game in it.

| Fact | Class | One of them | Its maker |
|---|---|---|---|
| `scene.Dps` | `DpsLinks` (`DpsLinks.cs`) | `DpsLink`: from, on, which spot, the hole; on the butthole; a posed hand said to finger | `UpdateDps` (`Dps.cs`) |
| `scene.Strokes` | `Strokes` (`SceneFacts.cs`) | `Stroke`: a hand stroking or fingering, a pair's too whose DPS this game wasn't told | `HandDps` (`HandDps.cs`) |
| `scene.Kisses` | `Kisses` (same) | `KissLink` | `UpdateKiss` (`Kiss.cs`) |
| `scene.Mouths` | `Mouths` (same) | `OralLink`: a mouth that bobs or licks. One told to keep still isn't in it | `UpdateOral` (`Oral.cs`) |
| `scene.Carries` | `Carries` (same) | `CarryPair` | `UpdateCarry` (`Frame.cs`), out of `Carrying` and `CarryPoser` |

- **A fact is published whole and never changed.** Its maker calls `scene.Publish(DpsLinks.Of(scene.Dps, list))`. `Of` gives back the same object while nothing in it has changed, so an unchanged frame leaves nothing for the garbage collector. Whoever goes through one while a newer one is published reads on in the old one, on any thread.
- **One maker for each.** `Publish` is open to all of `Plugin`, and no test holds this.
- **When it is made hasn't changed.** Whoever runs before a maker in a frame has the last frame's fact, and somebody in it can have gone since: `ObjectAlive` before you read them. Keep none past the frame. The one exception is `dpsBeforeGpose`, which takes a DPS along into GPose.
- **Ask a question** instead of looking through it: `Has`, `HasOther`, `Between`, `With`, `Gives`, `Takes`, `Into`, `Anal`, `Finger` for a DPS, `Fingers`, `Fingered`, `OnSelf`, `By`, `Lips`, `Moves` and others for the rest. A question that is missing goes on the fact's class, with the plain loop it stands for in `tests/Scene`. A `foreach` is right where you do something for each.
- **`scene.Stances` and `scene.Posed` aren't published.** They look into `kissStances` and `handsPosedNow` at the moment you ask, because both change while the bones are posed. What `Stances.Of` returns is to be read only (its type is `PosedLegs`). The first is written by the class `Stances` alone; who takes a stance over asks it, `HandOver` or `Take`. The second is written through `HandFrame` (5.100): `HandPoser`, `PlacedHands` and the phone claim their bones there.
- **Turned off or logged out**, the row `scene` in `Stops` empties all five, and `dpsBeforeGpose`. `Stances` and `Posed` are their makers' to empty. For the first that's the row `kneels` (`KissStancesLetGo`): logged out they are over at once, turned off nobody is held down any more, and what is left once the bones aren't posed (half a second later) is over too (`KissStancesOver`, called in `BonesBefore`). A crouch by the wheel is the row `crouch wheel`: your level and those kept in GPose go.

Who has been posed as carrying or carried in this frame is in it too, set by `CarryPoser`: `CarryMoved(who)` for the carried one, `Carrier(who)` for the other, `InCarryPose(who)` for either.

Not in it: whether GPose is on, who is an actor.

### 5.18 What came with 0.1.1933

Merge `cdcb813`, with main as it was by then `0f41bd2`; after review `c0f1446`, `53429c1`, `e700a23`, `d78cbd7`. Not tried in the game. Most of it is still written as parts of `Plugin`, with plain classes beside them that work without the game.

| What | Parts of `Plugin` | Plain classes |
|---|---|---|
| Dropped, thrown, kicked, broken | `RpTumble`, `RpThrow`, `RpHitThem`, `RpBreaking`, `RpTossing` | `Tumble`, `TumbleRun`, `TumbleShapes`, `TumbleWords`, `RagAround`, `RagWorld`, `Shatter`, `RpToss`, `RpWindUp` |
| Balls, hoop, darts | `RpBallGame`, `RpBallHold` | `TumbleBalls`, `BallShapes`, `RpBalls` |
| Handed over, lit for, fed, caught | `RpSharing`, `RpSharingHold`, `RpFeed` | `RpTogether`, `RpFeeding` |
| Food, smokes that burn down, soap bubbles | None: `RpEasy` is a part of `PropHands`, `RpSnacking` of `PropDoings` (5.69). `RpAsh` and `RpBubbles` are `PropSparks` and `PropSoap` now: 5.22 | `RpSnack`, `RpHabit`, `RpDrag`, `RpBurning`, `SoapBubbles` |
| Dumbbell, fan, towel, bag, book, pistol | `RpGymHold`, `RpShoulder`, `RpPurseHold`, `RpBookHold`, `RpPistol` | `RpGym`, `RpTowel`, `RpPurse`, `RpBooks` |
| Passing out, caffeine | `RpJittery`. `RpPassOut` and `RpOutBubble` are `PassedOut` and `PassedOutBubble` now: 5.39 | `RpSleepy`, `RpOutPose`, `RpOutData`, `RpCaffeine` |
| A title in Honorific | `HonorificTitle` | `StatTitle` |
| Who may do what | None: `Consents` now, 5.72 | - |

Where it goes through our owners, and what to keep to:

- **The frame.** Nine new steps: `passed out keys` (tick), `passed out bodies` (bones), and in the windows' lists `honorific title`, `shots refused`, `rp tumble`, `leans and tipsy`, `passed out`, `prop offers`, `passed out bubble`. A failing throw is `rp tumble`'s alone: everybody's props stay. `interaction` rests while you're passed out. The lists that draw windows are wrapped in `UiTidy`, which puts ImGui's stacks back after a part that threw.
- **What moves waits, or lies.** While your character has no skeleton for a moment (drawn anew), `UpdateRpTumble` does nothing and what's in the air goes on afterwards. Stopped for good (`RpTumbleClear`, or props with weight turned off), `RpAllDown` puts yours where they would have come to rest (`TumbleRun.EndOf`), or on the floor under them.
- **Arms.** All through APE: what is held level, the arm drawn back for a throw and the elbow of what is held are done with `PlaceArm`. A throw clears the pace of the arm's placement, not what it has learned. Upstream's changes to the old arm aren't in.
- **Loose models.** Upstream's `SkeletonLimit.cs` is part of `LooseModels`: `SkeletonRoom` says whether one more may be made, and a weapon lent from the game is given back once nothing is loading any more. The last count is kept while you have no body.
- **Sound.** `sounds.Begin(clip, start, gain, pan, channel)` starts a loop, `sounds.Goes(loop)` says whether it still plays; one whose output has gone is over. `Ears` is a last stage of `SoundOutput`, for the plugin's own sound.
- **Game sounds too.** `Ears` asks `RpGameSound.ForGame` when needed. The version list is empty, so the switch is disabled and the game's own sound is left alone. See 5.5 and the checks in `testing.md`.
- **Asleep.** `RpBaking`'s plain models wait for their own step.
- **Consent.** Each question is asked by itself: nobody waits until nobody else is asked about. `Consents` has what counts as a yes: [5.72](#572-consents-every-yes-and-no). A "once" ends with letting go, turning off and logging out (`consents` in `Stops`).
- **Honorific** is asked through its own IPC and gets its title back on turning off, logging out and unloading.
- **For developers:** `/slappy prop count` hooks what the game draws while its window is open, and rests with the plugin off; `/slappy prop test` puts many out at once.

### 5.19 Actors: looks and animations

Suites `tests/PluginStarts`, `tests/FirstUse`, `tests/Gone`. Commits `a5d220c` (move), `fad4c88`, `ee342ff`, `7b2559b`, `650cb0d`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `ActorLooks` (`actorLooks`) | `ActorLooks.cs` | What an actor of yours is drawn with that isn't yours: put on, looked at again, given again, taken off. `McdfLook` and `McdfReader`, which read a look's file, are in the same file |
| `ActorAnimations` (`actorAnimations`) | `ActorAnimations.cs` | An actor locked into the animation you were in, and your animation mods' files lent to it |
| `ActorPenumbra`, `ActorGlamourer`, `ActorCustomize` | `ActorPlugins.cs` | Every call the two make to another plugin, one class for each plugin |

- **`actorLooks.Put(actor, look)`** or **`Put(actor, path)`** puts one on, over whatever there was. `Update` does the rest over some frames, called for each actor by `UpdateActors`. `Renew` makes a clone you again, as you are now.
- **`actorLooks.Off(actor)`** is for whoever leaves, sent away or gone by itself: the sizes at once, the collection and the unpacked files once our characters are gone (`ownObjects.OnceGone`), and Glamourer forgets the name. Called twice, or with no look on, it asks nobody anything. Call it after `ownObjects.LetGo`.
- **`actorAnimations.Copy`** and **`Free`** lock and let go, `Keep` holds it there each frame.
- **Penumbra tells `ActorAnimations` of each file loaded, on any thread.** That method reads only `you` and `listened`, each put in place whole, and two concurrent collections. The row `animation listener` in `Stops` ends it.
- **What another plugin throws is logged once** (`ActorPlugin.Failed`), then again only after that plugin has started again. Before, some of it was logged each time and some never.
- Both are handed the list `actors` itself, to read. The list and making an actor are `Actors`' (5.96). `ActorOne` holds the look and six fields only `ActorAnimations` writes.

Leash stand-ins and props have their own calls to Penumbra (`StandInLooks.cs`, `PenumbraCalls.cs`).

### 5.20 HeldPlayers: who is held in place

File `HeldPlayers.cs`, suite `tests/Hooks` (`HeldInPlace.cs`). Commits `f9baede`, `efdf874` (move), `08af8d6`. Not tried in the game.

Somebody's real character walks with you on your screen: the game's own placing and turning of them is kept aside by the hooks on set position and set rotation, and we place them. `Plugin` has one field for it, `heldPlayers`. It is given the clock, where a pair says they are (`SaysWhere`), who is led, and the log, as functions.

| Member | Does |
|---|---|
| `HoldReal(who)` | Holds them. False: the hooks can't be made, so a copy is shown instead |
| `Holds(who)` | Whether they are held |
| `ServerSpot(who)` | Where the server has them. Null: not held |
| `TrueSpot(who)` | Where they say they are, else the server's. Null: not held |
| `using(heldPlayers.Placing())` | For as long as it lasts it is us who place and turn them. The step `lead` runs in it |
| `TidyHeld`, `HoldHeldFacing` | Steps: whoever is gone or no longer led is let go of; the held ones are turned back before drawing |

- **`heldLock` is still there.** The game ought to call both functions on its own thread, and `Presence.OnThread` logs when it doesn't. It has logged nothing, but nobody was held in any session with a log, so that shows nothing yet. Planned: gone after a look in the game.
- Who is led, and who decides to hold, is `Leading`'s: [5.83](#583-leading-and-leashes).

### 5.21 What everybody borrows

Small things that nearly every feature uses. They were static members or fields of `Plugin`, in the file of whichever feature had needed them first. Now they are static classes, used by name alone (`Globals.cs`), so that a feature can leave `Plugin` without them. Commits `7f26918` to `feadfb2`. Suite `tests/PlainMath`. Not tried in the game.

| Class | Has |
|---|---|
| `PlainMath` | Numbers, directions and turns, nothing of the game's in it: `SafeNormal`, `SmoothStep`, `AngleDelta`, `WrapDegrees`, `TurnToward`, `Pitch`, `FromTo`, `TurnFrame`, `Slerp`, `ScaleTurn`, `SwingWrap`, `SwingBetween`, `Degrees`, `WrapPi`, `DistanceToSegment`, `RayToBall`, `PhoneAxes`; as text for a recording `LogN`, `LogV`, `LogQ` |
| `BoneMath` | One bone's place, turn and size as the game keeps them: `Relative`, `Compose`, `Blend`, `ToMatrix`. It reads no pose, that's `Skeletons`' |
| `FaceMath` | A face against the one a shape was made on: `MouthFit`, `MouthTurnHere`, `M3` |
| `BodyKind` | What kind a body is, as drawn: `DrawnLalafell`, `DrawnFemale` |
| `GameCamera` | Where it is and which way it looks: `CameraPosition`, `CameraOrbit`, `GameCameraWay`, `GameCameraLook`, `CameraLookDirection`, `LookYaw`, `FirstPerson`. The camera in front, `Active`; whether an address is a camera the game has, `IsOne`. Its field of view, `CamFov`, and whether there is one, `FovThere` (step 6.3b) |
| `Unseen` | Who is too far from the camera or off the screen to be posed for |
| `FrameTime` | `clock`, `random`, `lastDt`, `lastDtReal` |
| `DpsReset` | The reset buttons of the DPS settings |

- **The time is set only by `FrameTime.Next()`**, which `Springs.Step` calls once a bone update. **The screen comes in only by `Unseen.Screen()`**, which `FrameStart` calls once a frame.
- `Unseen` still asks two statics of others: `SelfActor` (`Plugin`) and `renderFrame` (`Skeletons`).
- **A reset button is handed the settings it is for:** `ResetIcon(config, ...)` for the ones shown, yours or an actor's, `ResetIcon(mainConfig, ...)` for what is only ever yours. `DpsSectionIsDefault` and `DpsSectionReset` take the ones shown, and yours or null (`MineToo`); with null, what is yours alone is left out.
- Who is left alone because of what they are (`LalaGuard` and its like) is still asked in `Bodies.cs`. Planned: U3.

### 5.22 What props give off, and a drink's colour

Commits `293095c` (the test, before), `27768bf` (move), `e6646c9`, `0dca877`, `cf6f7e9`. Suite `tests/PropTake`. Not tried in the game. `Plugin` has two fields for it, `propEffects` and `drinkColour`, and one method that hands in what the first reads, `MakePropEffects` (`RpProps.cs`).

| Class | Has |
|---|---|
| `PropEffects` | The order in which the others go, one `Clear`, one `Forget(who)` |
| `SmokeAir` | The puffs (smoke, steam, sparks, ash, drops) and the air that carries them; how fast people walk. Nothing of the game's in it |
| `PropSmoke` | A cigarette's thread, breath, a fizzy drink's bubbles, a lighter's flame; and all that is in the air handed to the drawing |
| `PropSteam`, `PropSparks`, `PropSoap` | Steam; ash, sparks and glitter; soap bubbles |
| `PropPours` | A drink on its way down, near and far |
| `PropFlash` | The camera prop's flash |
| `PropSounds` | What props are heard doing, and which loops go on. Playing them is `SoundEngine`'s |
| `DrinkColour` | A drink's colour, and a bag's, changed on the model that is there; which look a prop asks for |
| `PictureFrames`, `PictureView`, `SmokeFit` | Static: what is handed to the card, the camera it is seen through, how much smoke there may be. `SmokeFrame`, `PourFrame`, `ScreenMood` and `SmokePuff` are types of their own, no longer nested in `Plugin` |

- **They read two records and ask nothing else of the plugin's instance:** `PropsSeen` (the props, whose lips are where, who is out of sight, whose hand is where, the ground, the world) and `PropPicture` (may it be drawn, does it rest). Most of it is asked by function at the moment it is needed, not copied each frame. They still name statics: `Root`, `CameraPosition`, `DrawnFemale`, and for a look's name and a bag's dyes some of `Plugin`'s.
- **The order counts:** first the air a moment on, then the pours, then each prop's smoke and steam, soap, breath, and last the drawing. Chance is drawn in that order too, and the test holds it.
- **Smoke turned off** (`Settings.RpSmoke`) lets go of all that is in the air once, as it is turned off. A pour isn't smoke and goes on. The setting has no switch any more and `Migrations.cs` sets it to on at each load, so today only the test turns it off.
- **Whoever takes a prop or a person away says so:** `propEffects.Forget(who)`, `drinkColour.Forget(id)`, or `Clear`. That is done in `RpRemove`, `RpForget`, `RpForgetBody` and `RpClear`. Planned: from one place, 6.4h.
- What `DrinkColour` knows of a prop is one entry by the prop's number, there from its first model on. Nothing of it is in `RpItem` any more. `Step` recolours the model, `Look` asks for another one where that can't be done.
- Whose lips are where they ask `PropMouths`: 5.23.

### 5.23 PropFaces: the face with a prop

Suite `tests/PropFaces`. Commits `d484b8d` to `97d2abb`. Not tried in the game.

What a glass, a cigarette or a bite does to whoever has it. `Plugin` has one field, `propFaces`. None of the four classes knows `Plugin`: what they need of it is handed in.

| Class | File | What |
|---|---|---|
| `PropFaces` (`propFaces`) | `RpFaces.cs` | What the scene says a face does now (`FaceOf`), as a sign's face (`FaceFor`), and over a DPS's own (`FaceOver`). Holds the other three. `Forget(who)` and `Clear()` are for all of it |
| `PropMouths` (`propFaces.Mouths`) | `RpMouth.cs` | Where a face's lips meet, read once from its model in the background, and where they are drawn now: `Measured` is told once a frame by `RpTrack`, `LipsOf` asks |
| `PropHeads` (`propFaces.Heads`) | `RpHead.cs` | The head tipped back to drink, or turned to something with the eyes: `Tilt` each frame before the arms, `LookAt`, `Leant`. What's looked at and how much of it is said here; how neck and head turn for it is APE's (`GazeHistory`, `HeadSolver.Follow`), and so is where a head will be (`Predict`) and how far one tips for a sip (`PitchNeeded`) |
| `PropThroats` | `RpThroat.cs` | A swallow, on the neck: the step `throats` |

- **Who else has a hand in the same bones comes in as functions** (`PropHeads.Others`, `PropThroats.Others`), made where `Plugin` makes `propFaces`. What the phone and the hands have posed this frame is asked that way.
- `RpHeadTaken`, `RpOnLens`, `RpFaceElsewhere`, `RpSmokeThick` and `RpThroatOthers` in `RpProps.cs` are what `Plugin` tells them. Planned: 6.4h.
- **What a phone has posed** (`phoneMoved`, `lensAimed`, `StartAfterPhone`, `RememberAfterPhone`) stood in `RpHead.cs` and is the phone's now, in `Phone.cs`. Planned: 6.6.
- **Meant to be different, a little:** whoever is forgotten also loses the place they looked at. When all props are cleared, that place and the read mouths go too; a mouth is known again within about two seconds, by reading.
- Still beside it in `Plugin`: where the head was drawn (`rpHeadDrawn`, `rpHeadPosed`, `RpNewBody.cs`).

### 5.24 Whose settings the state's writers take

Commits `ebc5441` (the test, before), `1ba102f`, `daa4f13`. Test: `tests/Contracts/ActorsOwn.cs`. Not tried in the game.

An actor of yours in GPose can have DPS settings of its own. What is drawn of it goes by the same text that a pair would get: `RebuildStyle` (`GPose.cs`) writes it from the actor's settings and reads it back.

- **Twelve writers take the settings they write:** `DangleState`, `JiggleState`, `ReactState`, `Plaps.State`, `KnotState`, `TipState`, `Voices.State`, `FaceMoodState`, `DpsSpeeds.State`, `FluidLooks.State`, `PenisSoftState`, `LipsState`. `MakeStateOut` (`StateTable.cs`) hands them yours, `RebuildStyle` the actor's. Six of them write into a `StringBuilder` they are handed (`JiggleState`, `ReactState`, `Plaps.State`, `TipState`, `FluidLooks.State`, `PenisSoftState`), the others answer with their words. Before, it put the actor's in place of `config` and yours back afterwards.
- **So do the helpers they call:** `Voices.MaleIn`, `Voices.FamilyIn`, `FluidLooks.Yours`, `OralMine`, `RateNow`, `RateSetting`, `BellyFillSent`. The argument is called `config` nearly everywhere, which hides the property of that name: a body can't read yours by mistake. A helper that isn't handed any still can. The test finds that.
- **A speed changed in its row while it goes is yours alone.** `RateNow` knows your settings by being the object `mainConfig`, so hand over that object, not a copy.
- `config` is swapped nowhere any more: it is always yours. The DPS pages are handed the settings they show, and whose settings somebody goes by is asked of `ActorSettings`: 5.63.

### 5.25 Grips: how fingers lie round a thing

Suite `tests/Grips`. Commits `f69b61f` (the test, before), `0075f30` (move), `b064ed9`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `GripWork`, static | `RpGrip.cs`, `RpTopHold.cs`, and the first part of `RpBallHold.cs`, `RpBookHold.cs`, `RpGymHold.cs`, `RpPurseHold.cs` and `RpSharingHold.cs`, and one of `RpPistol.cs` | Which hold a prop has (`RpHowOf`), and where each finger goes for it (`RpGripWork`). Keeps nothing, used by name alone |
| `Grips` (`grips`) | `RpGripsKept.cs` | What has been worked out: the 160 asked for last. `Plugin` makes one and hands it to `RpCarry` |

- **A grip can take thousands of tries.** Ask `grips.Ready(...)` while there is still time: it begins the work in `Background`, one after another, and says whether it is done. `grips.For(...)` gives the grip, and works it out there and then if nobody asked ahead. `Ready(prop, ...)` asks for all the ways one prop needs now.
- **It is asked with plain facts:** the hold, the hand's form, how long its palm is, the prop's size, how far up it is held. It knows no `RpItem` and no `RpArm`.
- The types `RpHow`, `RpHoldKind`, `RpHandForm` and `RpGripped` are no longer nested in `Plugin`. `RpHandForm`, a hand at rest, is of the body's layer: `Rig` keeps it.
- A test makes `new Grips(atOnce: true)`: always ready, no other thread. It was a static switch.
- The class isn't called `Grip` because APE has a type of that name, which `ArmTold.cs` and `HandGrasp.cs` use.
- `GripWork` asked five statics of `Plugin` then. None is left: `RpRound` is its own.
- What is kept has a lock, as before. Whether the windows and the bone update ask on the same thread wasn't checked.
- The files that hold a part of `GripWork` and a part of `Plugin` are to become classes later. The fingers stay `GripWork`'s then.

### 5.26 The faces' tables

Suite `tests/FaceTables`. Commits `eb3c727` (the test, before), `fe11a9c` (move). Not tried in the game.

| Class | File | What |
|---|---|---|
| `FacePoses`, static | `FacePoses.cs` | The poses a face in a DPS is put together from, `FaceDelta`, and `FaceAhegao`, `FacePart` and `MixFace`, which were in `ExpressionStyles.cs` |
| `ExpressionPreviews`, static | `ExpressionPreviews.cs` | The reactive faces of a DPS: two poses each, and how they go from one to the other |
| `IdleExpressions`, static | `IdleExpressions.cs` | The idle faces (`IdleLooks`) |
| `IdlePose`, `IdleLids`, static | `IdleFacePoses.cs`, `IdleExpressions.cs` | Their poses and their lids. Named with the class in front |
| `TongueRig`, static | `TongueRig.cs` | A recorded tongue fitted to a face's own bones |
| `FaceMotion` | `FaceDynamics.cs`, `IdleExpressions.cs` (`AdvanceIdle`) | How one face moves. An object for each face, no longer nested in `Plugin` |

- **What is put together from the poses is made when it is first asked for** (`IdleLooks`, `Previews`). Leave it so: a load would take longer otherwise.
- `FaceMotion` keeps its open fields. The climax's times it asks for are in `ClimaxTimes` (5.34). `ReactiveStyle` is in the static class `ExpressionStyles`, `ExprStyle` a type of its own beside it. Who wears which of them: [5.43](#543-faces-as-they-are-worn).

### 5.27 Crouching

Suite `tests/Crouching`. Commits `504611f2`, `9c150f2b` (asked, not looked up in fields), `c35003da` (move), `139f42a1` (the class), `981be2ec` (names), `8e237587`. Not tried in the game.

`Crouching` (`Crouch.cs`), an object `Plugin` has as `crouching`: how far down each one is, who has been crouched this frame, and what that did to their bones. It is handed who you are, your actors, how far down a pair is, and what puts the legs down (`LegsByHand`).

| Member | Does |
|---|---|
| `Level(who)`, `Set(who, level)` | How far down somebody is by hand: you, a pair, an actor, anybody posed in GPose. 0 stands, 1 squats, 2 is folded forward on the knees (`Squat`, `Sat`, `Most`), above that risen on them |
| `Yours`, `Stand()`, `Turn(notches)`, `LegsAt(level)` | The wheel's level: read, up, turned, and where it goes on from when a kiss has your legs |
| `Whose(self, who, copy)` | Once a frame: the levels are taken into GPose and out, and from one picked there to the next |
| `First`, `FirstIfDown`, `Down`, `DownOnce`, `ApplyYou`, `ApplyPair`, `ApplyOthers` | Crouched before the hands; in the middle of the frame, for what comes next; after the kisses, whoever is left |
| `PosedEarly(who)`, `PosedNow(who)` | Crouched this frame already; which bones that moved |
| `Shifts(who)`, `Moved(...)`, `Hung(who, bone)` | Whether a crouch has moved them, and where to: for whoever reads the game's pose outside the bone update. `SkinNow` is handed the first and the last |
| `SeenDown(who)`, `Forget(who)` | Down, or on their way up; something else has their legs now |
| `Over()`, `State()`, `Read(json)` | The row `crouch wheel` in `Stops`; what a pair is told and what one says, unchanged |

- **What asks other features is `CrouchFrame`'s**, a step of the frame: `UpdateCrouch` (key, wheel, leaning, walked off), `CrouchBeforeHands`, `CrouchAfterKisses`. The wheel is counted by `PhoneMouse`, for the crouch and for the phone each by itself (5.42).
- **What it does to the legs** is in the class `Stances` (`KissLegs.cs`): `LegsByHand`, `LegsShifted`, `LegsPosed`, `HeelsLiftModel`, `CrouchLog`. `Seated` is in `Leaning`. A lean's legs come from there too: 5.33. How they are worked out: 5.87.
- An actor's level outside GPose is still kept in `ActorOne.Crouch`. Set it through `Set`.

### 5.28 Mouths, holes, and what goes by a measured body

Suite `tests/Skeleton` (`Mouths.cs`). Commits `edaeb0f2` (the test, before), `900f9940` (move), `54dbd13b` (a fix), `27c1189c` to `bae3ae96`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `OpenMouths` | `MouthFace.cs` | How open each mouth is by what is in it, the tongue, the throat, how thick a thing the mouth has room for |
| `MouthSounds` | `MouthSounds.cs` | What a mouth is heard doing: sucks, gags, licks; and what the two feel of it, and that it is counted |
| `OpenHoles` | `HoleOpen.cs` | How open a pussy or butthole is, what stays open after, the clit drawn along by a lick |
| `HoleFits` | `HoleFit.cs` | An opening made as wide as the shaft in it, measured on the skin |
| `PosedBones`, static | `PosedBones.cs` | Bones posed over what the game has there: what we wrote, from where, and how it was drawn |
| `MeasuredSpots` | `MeasuredSpots.cs` | Where a spot is on a measured body, its canal, a plug's place |
| `MeasuredTips` | `MeasuredTips.cs` | Where a measured shaft ends |

- **Whoever puts something in says so each frame**: `openMouths.Note(...)`, `openHoles.Note(...)`; a lick `openMouths.Lick(...)` and `openHoles.LickClit(...)`; a climax inside `openHoles.CameIn(from)`. Nobody else writes in their states. The steps `mouth`, `holes` and `clits` pose them; without a `Note` they close by themselves.
- **Asked**: `Inside(...)` for how far in, null when nothing is; `openMouths.Middle`, `Room`, `ThroatBusy`; `openHoles.InUse`, `AllInUse`.
- **A question poses nothing.** `PosedBones.Start` says where a bone starts from and changes nothing. `PutBack` puts it there and is only for who poses it next, with `Write`.
- **A mouth is worked out first, then written.** `Middle` needs only the first half. The face is fitted again only when one of its marks has moved (`Rig.MouthFit`), so a still one once; one that is animated as often as it is asked.
- `openMouths.Lick` is the look, `mouthSounds.Lick` the sound.
- `GivingIn` and `ReceivingIn` are in `Dps.cs`, `RecordFacesDrawn` in `FaceFacts.cs`, which also calls `PosedBones.Drawn`.
- `OpenHoles` still writes how open an opening is and how far the clit has moved into the measured bodies itself. Planned: 4.4.

### 5.29 A spot, the shaft bent into it, and the test toy

Suite `tests/DpsBend`. Commits `c5f45f83` (the test, before), `d6050f5b`, `8f47d956`, `b3314f47`, `d03fe27a` (moves), `68c04b44` to `da4ba8cf`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `HoleSpots` | `HoleSpots.cs` | Whose settings a spot goes by (`For`), and where it is now with its way in (`World`). It only answers |
| `DpsBender` | `DpsBend.cs` | Each frame, a shaft's bones bent into the spot it is in; how long each shaft is, how thin in a mouth, where its skin ends |
| `ShaftAfter` | `ShaftAfter.cs` | What others, Customize+ above all, do to a shaft's bones after us, learnt from the bones as drawn |
| `ShaftPath`, static, with `ShaftRoute` | `ShaftPath.cs` | The way in and the bend along it, for a body's shaft and the toy's |
| `DpsRecording` | `DpsRecording.cs` | `/slappy dps log` |
| `TestToy`, with `PropShaft` | `DpsProp.cs` | The toy of the DPS window: at a spot or in your hands, its strokes, how it is tugged |
| `ShaftNotes` | `DpsBend.cs` | Whom a shaft in someone tells: the jiggle, `OpenHoles`, `OpenMouths` |
| `SpotDefaults`, `ShaftBones`, `StandInBones`, static | A file each | A spot as it comes and its bones; which bones a shaft has; a stand-in's bones, at rest and written (5.8). In the body's layer, by name alone |

- **Who is with whom stays in `Dps.cs`** and `Scene`: the asking, the wire, the sessions. `DpsBender.Apply` (step `dps: pose`) goes by `scene.Dps` and leaves hands out: they are `HandDps.cs`.
- **There was one bend written twice.** The body's and the toy's gave the same way, turns and shrinking on made-up skeletons, so `ShaftPath.Follow` does both; every number of the test stays within 0.02 mm. A third copy is in `PlaceVibrator` (`RemoteToyProps.cs`); it differs in leaving the handle straight.
- **Asked of the bender**: `Metres`, `MetresRaw`, `BentLately`. Told: `Learn` for each shaft that is in someone, `KeepOnly` for who is still going, `ForgetTip` when a skin is let go of.
- **Asked of the toy**: `Working` (the spot it is in and out of), `Into`, `Deep`, `ShaftOf`, `Held`. Told: `Toggle`, `Drop`, `Drop(side)` for one hand, `Tug`.
- If a shaft's bone can't be read right after the bend, what was noted of it is forgotten; before, the last frame's was kept.
- `DpsHoleFor` and `DpsHoleWorld` in `Dps.cs` only pass on to `holeSpots`, for the many parts of `Plugin` that ask. A class you take out is handed `holeSpots`; the last takes them away.

### 5.30 What lies under the mouse

Suite `tests/SurfaceLook`. Commits `71f76fd4` (the test, before), `a4db59f0` (move), `f3e3778f`, `58da737b`. Not tried in the game.

All in `RpSurface.cs`. `SurfaceLook` asks `Overlay` for a look at the scene's depth round the mouse and says where a prop can go, or why not. `SurfaceSpots`, static, is the part without the game in it: flat, room enough, not over an edge. `SurfaceWish` and `SurfaceSeen` are what is asked of the overlay and what comes back.

- **`SpotFor` each frame while something is being put down or slid, then `Drop`.** With Shift, or while looking rests after a failure (`Rests`), it goes by the game's collision instead.
- **A look is gone through once**, for one prop: the same look for the same prop gives the same spot. Its places are copied into one array that is kept.
- **"Not on someone" counts for 100 ms and for 1 cm round**: people walk, and a look wavers by a few mm with the mouse at rest. Before, it was asked each frame, with a list of all bones of everybody within 4 m.
- The leaning hands (`LeanView.cs`, 5.103) share the look: they ask `HowFar` and `Rests`, and tell what they saw with `Saw`.
- Each frame still makes one `SurfaceWish`, which is handed to the graphics hook.

### 5.31 Lining up, how fast a DPS goes, a scene lined up

Suite `tests/LineUps`. Commits `c4bc2d4d` (the test, before), `b6f3d6fd` (move), `127d128a`, `13bdb127`, `0353b9b8`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `LineUps` | `LineUp.cs` | Before a DPS you are put where the two meet, by SimpleHeels, both held still meanwhile; your nudge on top; everyone in a DPS chain started over together |
| `DpsSpeeds` | `DpsSpeed.cs` | How fast each DPS on your screen goes, each animation's own speed under it, the words `dsp` and `dsq` |
| `SceneAligns` | `SceneAlign.cs` | Actors of a scene put where they meet, by their own place |
| `SpotShifts` | `SpotShifts.cs` | How far a measured body's spots are from the usual ones, for both and for the IPC's points. It only answers |
| `AnimBy` | `AnimBy.cs` | What of somebody's animation is another plugin's just now, in one answer: held, timed, paced, posed. Made by `animationSync.AnimByOther` (`AnimSync.cs`, 5.74) |
| `DrawnNow`, `LineUpBones`, static | A file each | Somebody's model, animations and bones as drawn; the bones two are lined up by. In the body's layer, by name alone |

- **Settings are handed in** with each call (`Update`, `Begin`, `Ask`, `Restore`), none is kept. `DpsSpeeds.Update` sets the speed back to 100% as a DPS starts or ends and says so; the frame's step saves.
- **What a line-up does to others is three functions** (`LineUps.Actions`): `Begin` and `MakeWay` are `Dps.cs`'s, `HardAtOnce` is the shaft's (`Shafts`): [5.81](#581-dps-and-shafts).
- **Told to `LineUps`**: `Begin`, `Cancel`, `Switched` when a DPS goes on in another spot, `Put` for the window's nudge, `ResetOffset`, `ForgetWatch`. Asked: `Going`, `GoingFor`, `Partner`, `Has`, `Placed`, `NudgeReady`.
- **Another plugin takes the timing**: `animationSync.ReleaseTimedByIpc` (`AnimSync.cs`) has the line-ups, the speeds and the climax sequence each let go of their own, at once.
- **The speed is given back in one method**, `DpsSpeeds.Restore`: turned off (a step of the frame), logged out and unloaded (rows of `Stops`), in the order they had.
- `LineUps.Render` and `SceneAligns.Render` run first in the bone update, on bones that nothing of ours has moved yet. What they saw is taken over in the next `Update`.
- In the align drawer (`DpsWindows.cs`) the branch for GPose can't be reached: `posing` is always false there, as before the step. So `SceneAligns.NudgeFor`, `NudgeOf` and `Nudge` are never called. Step 6.5q left it so.

### 5.32 The toy remote's toys on bodies

Suite `tests/ToysOnBodies`. Commits `e593cd47` (the test, before), `6a5583ba`, `ce1c7b68` (move), `dd12b889`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `ToysOnBodies` | `RemoteToyProps.cs` | Each frame, the vibrator, the plug, the ring and the clamps put on whoever has them on, an own item shaken, the hum, and how a body takes it: quivering, trembling, moans, the face |
| `ToyPlaces` | `RemoteToyProps.cs` | What it is told of bodies: the way into a spot and whether a DPS has it, the shaft, the nipples |
| `ToyStands` | `RemoteToyProps.cs` | What it is told of stand-ins: which there is, asking for one, showing it |
| `RemoteToyModels`, static | `RemoteToyModels.cs` | The four kinds' numbers, slots, models and looks, and a stand-in's bones put in place. By name alone |

- **What buzzes is `ToyRemote`** ([5.78](#578-fight-and-toyremote)): the asking, the wire, the patterns. The frame hands over `ToysBuzzing`, which is empty while the plugin is off, and who has a wand on them.
- **Two steps**: `remote toys: pose` (`PoseToys`) with the DPS, and `remote clamps` (`PoseClamps`) after the jiggle, since the clamps hang on nipples that it moves.
- **The three records are made in one place**, `MakeToysOnBodies` in `RemoteToy.cs`. Whoever takes the shaft, the reactions or the stand-ins out of `Plugin` changes only that. Planned: 6.5l, 6.5d.
- **A wand's reactions and hum** (`ToyBox.cs`) are asked of it too: `React`, `VibeSound`.
- One toy that fails on one person rests for a while (`Retries`); the others go on.
- Where your phone is, for the remote's screen on it, is worked out where that is drawn (`RemotePhoneAt`). Nothing calls `DrawRemotePhone` at the moment. Whoever turns it on again has to see to it that `phonePlaced`, which the bone update writes, isn't read on another thread.
- `RemoteToyModels` still writes a stand-in's bones itself (`PutToyBone`, `PutModelBone`, `HideToyBones`). There is one writer for stand-ins now (5.8); the toys aren't on it yet.

### 5.33 Leaning to a spot

Suite `tests/Leaning`. Commits `157ef818` (the test, before), `d47ecf54` (move), `28ef0541`, `1b724369`, `f4e2437c`, `381b7d93`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Leaning` | `Leaning.cs` | Back, neck and head bent until somebody's mouth is on a spot: a kiss, a lick, a bob, a pair emote. Where their lips are, steady from frame to frame |
| `Lean` | `Leaning.cs` | What is asked of one lean, as one value: the spot, which way the skin faces, how far into it, whether the legs help, a lick's nod and sway |
| `KissShape`, static | `KissLegs.cs` | `KissLegs`, how somebody's legs are for a spot, and the numbers the stance and the lean share: a knee's height above the floor, how far up on tiptoes, a lick's joint angles. By name alone. Which legs reach is APE's to say: "How the legs are worked out" |

- **All that a lean goes by is in `Lean`.** Eight fields used to be set before the call and put back after it. A new wish is a new part of it, never a field.
- **Asked**: `To(who, lean)`, `Mouth(who, out world)`, `LipsOf`, `LipsBase`, `LipsMeasured`, `LipsNow` (only this frame's), `Miss` (what was wrong with the last one). Told: `Forget(who)` when somebody has a new body.
- **It has its own scratch.** Which bones a lean turns goes by a set that is handed on: to the legs, to the bow and turn for the hands, to what is noted of the kiss.
- **Handed in**, in the constructor of `Plugin`: who is leant (`Leaning.People`: the lips you clicked, whether they are carried) and what is done with the rest of them (`Leaning.Limbs`: legs, the bow and the turn their hands ask for, what is noted after).
- **The legs are put down by `Stances`** (`KissLegs.cs`, `e4501f60`), which alone keeps and changes how somebody's legs are held, the bow to what the hands hold, and the arms put back after it. `KissLegsApply` goes through its steps: walked off, measured, which stance (`StanceFor`), hips, legs, height as drawn (`53b254a0`). It's asked by one `LegAim` and hands back how much the arms hang. A new posture is worked out by APE: 5.87. `LeanLegs` is a lean's only way to the legs, `HandsLegs` the hands'. How far a lick reaches eases in `Stances.EaseLick`.
- **A lean puts no hand anywhere.** Legs, bow to the hands, turn, the lips last. Both arms then hang as they did, and `MouthHands.Apply` puts the hands on once, after every mouth.
- **APE bends the back** (`BodyReach.BendBack`, `ShapeBack`, `Pitch`, `Rock`, `Nod`, `RestoreArms`). `Leaning` gives the spot, how far into it (`ReachGoal.Weight`), the tilt and how far each joint may bend. After each call read the pose again (`StanceReach.Read`): the next one starts from the bones as they are then.
- **`Bow = 0` in a goal is the look a kiss and a lick have always had** (the bow to what the hands hold is APE's own, a goal for each hand): each joint turns straight at the spot. Without it APE bows forward as the spot comes near the waist. That puts a head by a low spot elsewhere, up to 14 cm folded over by hand, and a back that reaches to the side stays in front instead of twisting to it.

### 5.34 Voices, a DPS's sounds, and what is counted

Suites `tests/Fluids` (`VoiceCases.cs`, on the built plugin) and `tests/Sound` (`MoanCases.cs`, one voice on a made-up clock). Commits `4fe3d06f` (the test, before), `2fc2b30a` (move), `a4a05b8f`, `fa963937` (names). Not tried in the game.

| Class | File | What |
|---|---|---|
| `Voices` | `Voices.cs` | Everybody's voice: whose it is, when it moans, how far gone it sounds; the word `mn` |
| `MoanVoice` | `MoanVoice.cs` | One voice: when it is due, on which beat of a climax, never over itself. The clock and the dice are handed to it |
| `VoiceTakes` | `VoiceTakes.cs` | The voices' files, each with all its takes in one, and which take suits how far gone they are |
| `DpsSounds` | `DpsSounds.cs` | Strokes in a hand and between breasts, fingers, squelches, throbs, your heartbeat. It is told where a shaft or a hand is and notices the strokes itself |
| `RecordedSounds` | `RecordedSounds.cs` | The files of those, read when first wanted; a take at random, not the last one again |
| `Plaps` | `Plaps.cs` | An impact's sound; the word `pl`; who has a room around their sounds |
| `Tally` | `Tally.cs` | What the statistics count of a DPS, and whether it waits to be written |
| `DpsSoundRows` | `DpsSoundRows.cs` | The rows of the settings, DPS, Sounds |
| `ClimaxTimes`, static | `ClimaxTimes.cs` | When what happens in a climax: a shaft's throbs, a body's waves. By name alone |

- **What a voice goes by is one value**, `Voices.Person`: left alone or not, a hand's strokes a minute, the pace of a climax of their own, how long till they come. `UpdateMoans` in `Plugin.cs` makes it once a frame for everybody who is in something. A new reason to moan is a line there.
- **Told to `Voices`**: `Impact`, `Peak`, `Pace` and `Unpace` for the climax sequence. Asked: `Activity`, for the faces; `MaleOf`. It tells the faces by two functions, `faces.Impact` and `faces.Heard` (5.43).
- **Told to `DpsSounds`**: `Thrust` by the bend, `Stroke` and `Finger` by the hands, `Throbs` and `Beat` by two steps of the frame. All of it is on the game's thread.
- **`Tally` counts, others write.** `StatCounts.Write` takes all that waits. While a DPS goes on that is every half minute, and the half minute starts anew with every writing, whatever caused it.
- What sounds are in is still in `Sounds` (5.15): whose are heard, how loud, from where.
- `Voices` and `Plaps` ask `ActorSettings` (5.63), and read what a pair sent from `RemotePlayer`, which is in their own layer since `842d23c3`.
- The strokes a minute come from `HandDps` (`StrokeRate`), whose fingers are really in from `scene.Strokes.FingersIn`. Who is coming is `Climaxes`' (5.86).

### 5.35 IpcGates: what other plugins can call

Suite `tests/Contracts` (`Gates.cs`). Commits `1d6ea4a4` (move), `59338f06`. Offline only.

`IpcGates` (`IpcGates.cs`, layer 1) has all 47 gates. The one instance is `Ipc`'s, `ipcGates`. A feature that has gates of its own is handed it.

- **`Add(name, answer, otherwise)`** registers `GrabbySlappy.<name>`. `otherwise` is the safe answer: given when something throws, which is logged by the gate's name, and to a call from another thread than the game's, for which nothing is done. So what a gate calls needn't look at the thread, and must not be called from anywhere else without looking.
- `AddList` answers with a new empty list otherwise, the caller's own. `AddAction` answers nothing.
- **`anyThread: true`** is for a gate that has always answered from any thread: `Api.Version`, `IsEnabled`, `Dps.IsOn`, `Dps.Speed`, `Heart.State`, `Anim.Version`, `Anim.Peers`, `Anim.Send`, and of `Gpose` `Actions`, `Kinds`, `Link.OptionsSchema`, `Actor.SettingsSchema` and `Presets`. `Dps.Live.Start` is one too: it looks at the thread itself, because its answer then is another than after an error. Don't add to them without need.
- `Event` gives a gate the others listen to (`Gpose.Changed`, `Anim.Received`).
- `Stop`, the row `ipc` in `Stops`, takes all of them back, the last first, each on its own.
- Some are called every frame. Nothing is made anew for a call.
- **`IpcFields`**, static, has what can be set over IPC: the kinds of field, their schema, reading and writing them. The lists themselves (an actor's settings, a carry's, a hand's, a leash's) are still `Plugin`'s, in the same file: they name what the features have to pick from. Planned: 7.2b.
- `Anim.Peers` and `Anim.Send` have never looked at the thread, and `Send` changes what the animation sync keeps. By reading; left as it was, because refusing such a call changes what others were promised.

### 5.36 What props, leashes, toys and liquids are drawn with, and the props' pack

Suite `tests/PropModels`. Commits `8ddbee0d` (the test, before), `dd37b9f5`, `4432efd3` (moves), `af9cb919`, `76f51ddb`, `ba0d7740` (names), `2a8c8d40`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `PropModels` | `RpWeapon.cs` | What each is drawn with, by whose it is and what for: a loose weapon's model, or a stand-in where that can't be. How many props there is room for. `propModels` in `Plugin` |
| `LooseLooks` | `RpWeapon.cs` | A look's files put on a weapon through Penumbra, and whether Penumbra gives them. Only `PropModels` and `LooseModels` ask it |
| `PropPack` | `PropPack.cs` | The props' pack: unpacked, read, what each kind is made of (`PropRig`), a look's files. `propPack` in `Plugin`, private |
| `Posable` | `Posable.cs` | What one poses a prop by, whichever of the two it's drawn with |
| `DrawnModel` | `DrawnModel.cs` | Any drawn model's pose, and whether it's shown. Static, by name alone |
| `LookKeys` | `LookKeys.cs` | What a look's key says ("leather/gold\|5a1020"), and its files' names. Static, by name alone |

- **Asked every frame it's wanted:** `Want(owner, slot, look)`. Then `ModelOf`, `Of` (its body), `By` (a `Posable`), `Before` (the one that's there until the next look has come), `IsLoose`.
- **A `Posable` is for the moment it's asked for.** Don't keep it. `There` first. `Place` puts it somewhere, and hides a stand-in that is still there beside a weapon. `Posed` says it was put somewhere in this frame: a loose model nobody put anywhere isn't shown at the frame's end.
- **The pack:** `Ready()` begins the reading and is true once it's done. What went wrong is `Problem`, and it's tried again after 30 s.
- `SkinTuned(skin)` when a leash skin's settings have changed: what is drawn with it is made anew.
- **Whoever draws something is handed `PropModels` itself** (6.4q): the phone, the leash, toys and liquids too. It is made early in `Plugin`'s constructor, before the first of them.
- `PropModels` is also where a loose model or a stand-in is chosen: `Show`, `Checked`, `Hide`. `LooseLooks` asks `StandInLooks` for the leash's files.
- **Still in `Plugin`:** a plain model's look (`RpBaking.cs`), handed to `PropPack`.
- **Plain models** (`2e9a3167`, `dc53e01b`; `/slappy prop test plain`, for developers, off until asked for). A prop that only stands there is drawn after 3 s with a copy of itself on one bone, and put where it is once. `rpBakedModels` has the ones the game has loaded, from `LooseModels`' arrival to its end; whoever poses a model by its bones asks `RpIsPlain` first. A look that fails is tried again by itself, ever later, and after two failed loads with the usual skeleton; the prop shows its own model meanwhile. The files are deleted a minute after nobody wants them, also with no prop left.

### 5.37 ElbowPulls: an elbow dragged with the mouse

Suite `tests/ElbowDrag`. Commits `7b5463d6` (move), `434621c0`, `ac2c6cd8`. Not tried in the game.

`ElbowPulls` (`ElbowPulls.cs`) turns an elbow, or any spot of the forearm, round the line from the shoulder to the hand, so that it is under the mouse. `Plugin` has two: `elbowPulls` (`ElbowHandle.cs`: signs, toys, props, an idle arm, a leaning hand, a knee) and `holdElbowPulls` (`HoldElbow.cs`: a hand on skin). Beside it `ArmJoints`, an arm as posed, with how far its elbow is swung and how far it could be.

- **It keeps the angle that was asked for.** The arm as drawn comes later. What is still to go must not be measured from that one, or it is asked for twice.
- `Pulled` takes the matrix from the model to the picture and the picture's size, and asks APE for the angle (5.109).
- `Take` as the button goes down. Then in each frame: `Goes(moved)` says whether there is anything to do, also with the mouse at rest while it is on its way over; `Pulled` gives the angle; `Kept(angle)` says how far the arm really went, if it couldn't go all the way.
- **Limits** come with `ArmJoints.Room`. Null: it goes all the way round. A hand leaning on something and a knee have none.
- **On to a spot much nearer to the mouse,** by 32 pixels times the UI's size, further round: by time, not in one go, and through where the arm can go, even if that is the long way. It keeps to the way round it has begun.
- Seen from the side it stays on the half it is on; the far half counts as 12 pixels further off.
- Planned: 4.6 takes both out of `Plugin`, with the owner of the mouse.

### 5.38 Handles on the screen, fingers in a shape

Suites `tests/HandleScreen` and `tests/Skeleton` (`Shapes.cs`). Commits `4ca2eaa4`, `d6351efe`, `7dad24b1` (moves), `3e5e14f2`, `c98d7ea2`, `b597d000` (tests). Not tried in the game.

| Class | File | What |
|---|---|---|
| `HandleScreen` | `HandleScreen.cs` | Where a point in the world is on the screen, and how far a pull of the mouse moves it. Through the phone's lens while what you see is its picture, else by the game's camera. `handleScreen` in `Plugin` |
| `HandleLens` | `HandleLens.cs` | The phone's lens as one value: where it is, its ways, how much it takes in, where its picture is on the screen |
| `BoneShape` | `BoneShape.cs` | One bone twisted round its length or grown round, without what hangs off it. Static, by name alone |
| `FingerShape` | `FingerShape.cs` | The joints a shape names, and how fingers are put in it: signs, the phone's hand, props, hands on a surface. Static, by name alone |

- `HandleScreen` is handed the lens as a function (`PhoneLensNow`, `PhoneFraming.cs`), which gives null while the phone's picture isn't what you see. Planned: 6.6, with the phone.
- `PutFingers` asks nothing of the plugin: the hand's frame, which goes by the setting for the palm's side, is handed to it by `Signs.PoseSignFingers` (`HandSigns.cs`).

### 5.39 Passing out

Suite `tests/PassedOut`. Commits `eebcaabb` (the test, before), `43943868`, `cd6126c3` (move), `feeeebfb` (tests), `8d419d43`, `8d19a72a`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `PassedOut` (`passedOut`) | `RpPassOut.cs` | Who is out: yours, as `RpSleepy` decides it, and what pairs say of theirs. How they go down, lie and get up, their lids, the keys kept from the game, the word `rpo` |
| `PassedOutBubble` (`passedOutBubble`) | `RpOutBubble.cs` | The bubble over you: how long still, and "Get up" |
| `OutBody` | `RpPassOut.cs` | One person's, as it's shown. A pair's is in `RemotePlayer.Out` |

- **`PassedOut.Is(who)` and `PassedOut.Me`** are static and may be asked on any thread: both are read from one object that is never changed, only replaced. `LalaGuard` asks them, `LalaOnly` doesn't, so an arm isn't placed otherwise because somebody passes out.
- **`Clear` empties that too.** It runs when the plugin is turned off, at a logout, at unloading and when the step fails; else hands, kisses and DPS stay refused.
- **What ends as you go down** is a list, given where `passedOut` is made in `Plugin.cs`, apart from who lets go when everything is let go of (`LetGoOfAll`: `letGo.Add` in `Plugin`'s constructor, in the order it runs). Each row is guarded by itself and logs `[out] ... couldn't be ended`. Something new that goes on with you gets a row there. Planned: 4.6 and 6.6 put their own methods in.
- **The body is posed with its own scratch,** no longer the kiss's.
- **Keys:** a movement key is kept from the game while you're out, unless Alt, Ctrl or Shift is held; Space always is (`Stops`). `WalkDetour` stops the walking either way. The fight has its own rule (`FightKeysTick`).
- For what draws a face, a swaying body or the screen: `Lids(who)` (null: not out), `Wave(who)`, `Screen`. Planned: 6.4g asks them.
- **Still in `Plugin`,** and used by name: the movement keys and the floor poses' helpers of the fight, the speech bubble's drawing (`PropBubble.cs`) and the zoom.

### 5.40 Whose look a liquid has, its stand-ins' numbers, your group

Suite `tests/Fluids` (`LookCases.cs`, `GroupCases.cs`). Commits `a9f6b9f6` (move), `abaf6d7d`, `8b9c6414`, `32ced620`, `81985c2c`, `8f8a5699`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `FluidLooks` (`fluidLooks`) | `CumStyle.cs`, `CumLooks.cs` | How somebody comes (`StyleOf`), their look (`LookOf`), the most that anybody coming wants (`AmountMost`), what is out now by look (`Live`). The words `cs` and `csp`, out and in, static |
| `CumStyle` | `CumStyle.cs` | One person's way of coming. In no settings file |
| `LiveLook` | `CumLooks.cs` | A look, with the blobs, strands and stand-ins it has in this frame |
| `FluidSlots`, static | `FluidSlots.cs` | The number of each liquid's stand-ins, in one table |
| `CumGroup` (`cumGroup`) | `CumGroup.cs` | The pairs you added, and who of them, or of those who added you, is around. The word `cgr` |

- **Whose look:** yours as you've set it, a pair's as they sent it, yours for a pair who sent none. Whose settings somebody goes by is asked of `ActorSettings` (5.63).
- **`FluidLooks` reads nothing of the climax.** Who is coming, what flies and the strands are handed in. `CumAmountMost()` in `Climax.cs` collects who is coming; planned: to the shots, 6.2e.
- **`Live` gives the same list each time:** good until it is asked again, don't keep it. Yours comes first and always has a stand-in; the others' are in the order of their names. A look keeps its stand-ins while anything of it is out. What a gone look had is free from the next frame on. There are six for the others: a look that finds none isn't drawn.
- **Stand-ins' numbers** are the "leashed" half of a stand-in's key. `Lying(slot)` is what is kept, the flood and the strings; `Any(slot)` is every liquid's. The numbers haven't changed. The old check took 26 to 33 for kept ones too; nothing has those.
- **`CumGroup`:** `Around` is an array that is only replaced, so the bone update may read it while the windows' step (`group`) works out the next. What it asks about pairs, consent and names is handed in (`CumGroup.Needs`). Planned: 5.4 takes the two about consent.
- `CumSolid`, `CumGlow`, `CumStays`, `CumPuddleMost`, `CumDripAfter` and the two shots' types go by name alone, as before. How solid a look is was the same for everybody; what was noted of it for each look was read nowhere and is gone. It is still sent.

### 5.41 The camera

Suite `tests/Camera`. Commits `e1ec4abd` (move), `15fd7b67` to `8e11f7de`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `CameraZoom` (`cameraZoom`) | `CameraZoom.cs` | The wheel is for something else. Held still while Ctrl is over somebody on your leash: `Tick`, `LetGo`. Put back for half a second after a turn of the wheel: `Keep`, `Forget`, `Turned`, `PutBack` |
| `CameraWay` (`cameraWay`) | `CameraWay.cs` | Which way the camera looks, for walking, when the one that draws can't be asked. It learns which way round the camera's own turn goes |
| `PovHead` (`povHead`) | `PovHead.cs` | Your head hidden in first person: `Apply`, last in the bone update; `Back` |
| `HiddenHead`, static | `HiddenHead.cs` | What of it is hidden, and how it was before: `PovHidden`, `PovUnhidden` |
| `CammyFreeCam` (`cammyFreeCam`) | `CammyFreeCam.cs` | Cammy's free cam switched off while you hold hands |

- **A camera kept from an earlier frame is only written to if it's still one of the manager's** (`GameCamera.IsOne`). None has been seen to go; nothing promises that they stay.
- **A field of view is only written where one is.** Its places are known from Cammy, not from ClientStructs. `FovThere` asks whether now, least and most lie between 0.01 and 3. That range is a guess. If they don't, only the distance is held, and the log says so once: `[camera]`.
- **One holder at a time.** The phone lets go of the zoom before it takes the camera, and while it has it `CameraZoom` holds nothing. So each puts back your own camera's numbers, not the other's.
- `HiddenHead` is in layer 3, as the bones' readers ask it; `PovHead`, a feature, fills it. Off the bone update both questions say that nothing is hidden.
- `CammyFreeCam` finds Cammy's own fields by name, looks for it every 10 s and asks at each look whether the one it knows is still loaded.

### 5.42 The phone's camera, mouse and photo

Suite `tests/PhoneCamera`. Commits `caf00846`, `26ca6480` (moves), `571ddda2` to `64196ee0`, `7294fcf9`. Not tried in the game.

| Class | What |
|---|---|
| `PhoneCamera` (`phoneCamera`) | The game's camera on the phone. `Follow(view, out fresh)` each frame, `Turn`, `Zoom`, `Release`; `Held`: we hold the camera, `OnPhone`: it is on the phone. `On` and `Off`: its hook |
| `CameraHold` | Inside it: distance, view and tilt, kept as they were and put back |
| `PhoneFlipCamera` (`phoneFlipCamera`) | "Camera follows flips", a developer's option. `On` still has no caller: [decisions.md, 2.3](decisions.md#23-phone-features) |
| `PhoneCollision` (`phoneCollision`) | The camera goes through walls while the phone is out: `Set`, `Off`; `Find` as we load |
| `PhoneMouse` (`phoneMouse`) | What is kept of the mouse from the game: the selfie's right button, the crouch's wheel. The phone's wheel is only counted |
| `PhoneShape` (`phoneShape`) | The shot's shape, `Aspect`, and where it is, `OnScreen` |
| `PhoneCaption` (`phoneCaption`) | The text on the shot, on the screen and on the photo |
| `PhoneSnap` (`phoneSnap`) | The photo: `Take`, or `Ask` from any thread; a step a frame, `Step` |
| `PhotoKey` (`photoKey`) | Space held for a second |
| `PhoneLight` (`phoneLight`) | The phone's light: `Place`, `Off`, `Lit`, `Rests` |

- **What the phone shows is worked out in `Phone.cs`** and handed to `Follow` as a `PhoneCamera.View`: your face or the lens, how far out, how it's framed. Not known where you are: `Follow` says no, and nothing is held.
- **What was before is kept as the camera is taken hold of, and only what's still ours is put back.** Something else changed a value meanwhile, a camera plugin's profile for instance: it stays as that is. The rules of 5.41 hold here too: `IsOne`, `FovThere`. Without a field of view the phone can't zoom, and the log says so once: `[phone]`.
- **`OnPhone` is one switch for two things:** the view on the phone, and your own arm out of the shot ([decisions.md, 2.3](decisions.md#23-phone-features)).
- **A press that began before the selfie goes through whole,** its release too. If the window's subclass can't be taken off at unloading, it stays and passes everything on.
- **Still `Plugin`'s:** the buttons of the phone's bar (`PhoneBarParts.cs`), framing (`PhoneFraming.cs`), the zoom that is wanted (`phoneFovNow`), and four places that turn the camera or its limits themselves (`SelfieUi`, `EndSelfieCamera`, `PutPhoneShake`, `PhoneStickTurn`). Planned: 6.6j.

### 5.43 Faces as they are worn

Suites `tests/Skeleton` (`Faces.cs`, against `faces.txt`), `tests/Contracts`, `tests/PropFaces`. Commits `8ad303cf` (the test, before), `cc003276` (move), `04d7809e` to `b81883a6`, `496a069a` (the test). Not tried in the game.

| Class | File | What |
|---|---|---|
| `Faces` (`faces`) | `Faces.cs` | Everybody's face in a DPS and out of one: which moods there are, a frame on each, and worn. `Step(facts, pick)` each frame |
| `FaceFacts` | `FaceFacts.cs` | All that's so of one person in this frame that their face goes by: gives, takes, in the mouth, coming since when, kissing, what a prop says, the idle face set, where the eyes are |
| `FaceMood`, `FaceWrite` | `Faces.cs` | One face's mood; what was last written on it |
| `FaceWork` | `FaceWork.cs` | One face put on, a method a part, in the order they are laid over each other |
| `MovingStyles`, `FaceDemo` | `ExpressionStyles.cs` | A style's bones as they move; the developer's demo of the styles, `faces.Demo` |
| `FacePoseExport` (`facePose`) | `FacePose.cs` | Export Pose: a face held on one frame and written as a .pose file |
| `HeldFaces` (`heldFaces`) | `Expressions.cs` | The game's own face poses, held: the phone's, a pair's, a kiss's pucker. The word `fx` |
| `FaceBones`, `ExpressionStyles`, `FaceLayers`, `IdleFaces`, static | `FaceBones.cs`, `ExpressionStyles.cs`, `FaceDynamics.cs`, `IdleFaces.cs` | A face's bones by name; the styles; the poses laid over them; what is set of an idle face |
| `FaceSaid`, static | `FaceSaid.cs` | What pairs are told of a face, and what is made of what they say. The words are unchanged |

- **`Faces` asks no other feature.** What a face goes by is found out in one place, `FaceFacts.cs`, a part of `Plugin`: who is in what (`FaceRoles`, `FaceClimaxes`, `MayWearIdle`), then the rest of each (`FillFacts`). To let a face go by something new, add it there.
- **Told**, from any thread: `Impact` (a thrust, a stroke), `Heard` (their voice), `Drive` (the climax sequence). The next step takes it up. **Asked:** `Of` (the mood; null: the face is the game's), `Busy`, `HeadShift`, `Corner`, `LowerLip`, `EyesRolledBack`. `TakeOff` and `ForgetShift` are for the drool's picker and a new body.
- **Which face is worn** says `IdleFaces.ChosenWorn`, a function of five yes or no: in a DPS the face that was picked, if "Play in emotes" is on or reactive faces are off, never in the mouth; else the DPS's own. Only a picked face counts, not a sign's, a prop's, a drink's or a pair emote's. Why: [decisions.md, 10](decisions.md#10-behaviour-decided-along-the-way).
- **A pair's state says "Play in emotes" only when it is off.** On looks like a version that doesn't know the switch, so with it on, their DPS's own face is on your screen. More needs a new word.
- The Face window (`IdleFace.cs`) is still a part of `Plugin` and draws a section a method. Its field `idleFaceWindow` waits for an owner of windows (planned: stage 7), `posedDroolPick` for the drool (planned: 6.2b). `HeldFaces` and `FaceSaid` still write on `RemotePlayer`, in its part `Expression`.

### 5.44 The signs' tables and their words

Suite `tests/Signs`, and `tests/Contracts` for the text. Commits `722efae4` (move), `3766fdfc`, `fb2eed90` (the test). Not tried in the game.

| Class | What |
|---|---|
| `SignTables` | Of each gesture its name, kind, icon, fingers (`GestureShape`, `AccentShape`), place (`GestureTarget`, `SocialTarget`), elbow (`SignElbowPole`), face (`GestureLook`) and what was put right by hand (`SignEditDefaults`); the phone's eight signs |
| `SignText` | Their words for pairs, out and in: `hsg`, `hsgf`, `sg`, `hspa`, `hsga`, `hsgw`. The text is the same as before |

- Both are static, by name alone, and keep nothing. `SignText` works on values: whose sign it is and where it is kept of a pair stays with the signs.
- What reads the race or poses an arm is in `Signs`: [5.84](#584-signs). **Still `Plugin`'s:** `SwingState` and `ReceiveSwing` in `ElbowHandle.cs`, which `hsgw` goes through (planned: 4.6).

### 5.45 The liquids that stay

Suite `tests/Fluids` (`CleanCases.cs`, `KeptDrawCases.cs`, `StoreCases.cs`, `HeadCases.cs`). Commits `cc192399`, `836295d6` (the tests, before), `01de2585`, `3cf451b5`, `0c7e0dc7` and `c0f85a89` (moves), `4324701b` to `c121d3ee`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `KeptFluid` (`keptFluid`) | `CumKeep.cs` | What has settled on bodies and on the floor: kept, cleaned, its time up |
| `KeptStore` | `KeptStore.cs` | The groups and pieces, the order they came in, how many there are and may be |
| `KeptOwners` (`keptOwners`) | `KeptOwners.cs` | Whose body a group is on, by a number that stays theirs, and where that body is now |
| `KeptAnchors`, static | `KeptAnchors.cs` | Where on a body a piece goes once its skin is another one |
| `KeptDrawing` | `KeptDrawing.cs` | Which pieces are near, which stand-in shows them, and where |
| `KeptBlob`, `KeptStrand`, `KeptGroup` and the rest | `KeptPieces.cs` | Plain data |
| `Puddles` (`puddles`) | `DripPuddle.cs` | The puddles under a hole, a pair's too. The word `pdl` |
| `Sweeps` (`sweeps`) | `SweepCum.cs` | Who sweeps the floor, and what goes by it |
| `CumFloors`, static | `Surfaces.cs` | The floor under a spot |

**One clean-up.** It is asked for from any thread and done in the next bone update by `CleanFluids(who, of)` in `Frame.cs`. That is a list: each liquid lets go of its own. The four kinds took different things before, and still do:

| | Kept | Shut eyes | A hole's use | Pieces settling | Strands | Shots due, puddles, flood, drips, string, rope |
|---|---|---|---|---|---|---|
| `All`: asked for, another area, cum or the plugin turned off | all | all | yours | all | all | all |
| `Self`: you cleaned yourself | yours | yours | yours | on you | on you | - |
| `Actor`: an actor of yours, or you asked for as one | theirs | theirs | - | on them | on them | - |
| `Pair`: a pair cleaned themselves | theirs | theirs | - | on them | - | - |

- **Numbers go along with each piece.** `KeptStore` counts as one comes or goes. Before, all were counted again at each one that came.
- **Full means the oldest goes,** not all: the groups' names and the puddles laid for each pair are in a `Newest`.
- **Your hidden head.** `SkinNow` takes the bones of a head hidden in first person as posed, without what Customize+ did to them. The first measure after is taken as it is, not eased, and `Body.DeltaFrame` says how old a measure is. This holds for all that asks where your skin is, hands included.
- **What goes to pairs and comes from them** is `KeptFluidSync`: [5.77](#577-keptfluidsync-liquids-that-stay-with-pairs). What flies, comes out of somebody or runs down is in [5.65](#565-the-liquids-that-move).

### 5.46 Props: which there are, and a frame of them

Suites `tests/Props` (against `props.txt`), `tests/PropTake`, `tests/Tumble`. Commits `c19fe19d` (the tests, before), `f4815b2a` and `708e25a7` (moves), `abfc42c2`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Props` (`props`) | `RpProps.cs` | Which props there are, whose, in which hand, and what becomes of them: taken, let go of, gone, cleared, left out for a while after an error. `All`, `Find`, `Held`, `Holder`, `Scene` |
| `PropsFrame` (`propsFrame`) | `PropsFrame.cs` | The order of a frame, the UI's and the bone update's. It decides nothing: each line calls whoever does |
| `PropsDrawn` | `PropsDrawn.cs` | Each prop put where it is: in the hand, or where it was put down |
| `PropBones`, `PropSlots` | their own | A prop's model bone by bone; whose model has which number |
| `PropsKept` | `PropsKept.cs` | Yours, from one zone to the next |
| `PropRoom`, `PropSight`, `PropCalm` | `RpRoom.cs`, `RpUnseen.cs`, `RpCalm.cs` | Whose have a model, whose nobody sees, what lies still |

- **Whoever keeps something by a prop or by its holder hears of it:** `Taken`, `Leaves`, `Gone`, `Clearing`, `Cleared`, `Failed`, `Forgot`. `Props` writes to nobody. Who hears what is in `HearProps` (`PropsMade.cs`).
- It is put together in `Plugin`'s constructor. The arms that hold a prop, and what is done with one: [5.69](#569-prophands-and-propdoings). `Props.Scene` is handed out as it is: its callers ask it some forty different things.

### 5.47 Drunk, leaning, standing

Suite `tests/Swaying` (against `stance.txt` and `swaying.txt`). Commits `5fcd90c3` (the tests, before), `d55f2ca8` (a move), `e422aed1`, `2f5bb757`, `fb7f5e16`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Tipsiness` (`tipsiness`) | `RpDrunk.cs` | How drunk, high and full of coffee everyone is; the word `rpt`; the lids |
| `TipsyScreen` | `RpMood.cs` | Your own screen for it |
| `StandingBody` (`standing`) | `RpTipsyBody.cs`, `SurfaceBody.cs` | A body that sways, leans on something, or both; the words of a lean. `Reaches`, `ToGo` for the arms |
| `LeanMath`, static | `LeanMath.cs` | What a lean is worked out from: numbers only, by name alone |
| `Jittery`, static | `RpJittery.cs` | The heel and the shaking after too much coffee |

- A body is posed part by part, in this order: its bones, back as the game has them, the sway, the feet, the back, each leg. Bones that aren't posed (sat, on the phone, in a DPS: hips and legs) aren't put back either.
- Whoever isn't told of in a frame sobers up. In GPose nobody is told of, so there nobody does.

### 5.48 Playing: what somebody plays, and who plays it with them

Suites `tests/OwnClimax`, `tests/AnimPace`. Commits `a7324cff` (the test, before), `4e166d38`, `2d8bf8a5` (a move).

`Playing` (`playing`, `Playing.cs`) tells whose animation the timeline shows (`TimelineWho`), what they play with the file Penumbra has for it (`TimelineNowOf`, kept for 2 s), who is held together with them (`TimelineGroup`) and who they are paired with (`TimelinePartner`: your copy if it is out, else whoever is in a DPS with them). All but `TimelineNowOf` are static and get the scene, the copy and the watched lead from whoever asks.

- `DpsSpeeds.ChainOf(scene, who, withSelf)` is the whole chain of a DPS. The speed and the line-up ask `SequencedActors()` which actors the sequence has.
- `TimelineBase` is in `DrawnNow`. Playing, pausing and the sequence itself are still `Plugin`'s. There is also a method called `Playing` in `LeadWalk.cs`; it has nothing to do with this.

### 5.49 Names: who somebody is in the two logs

Suites `tests/Contracts` (`LogNames.cs`), `tests/SupportLog`. Commits `d04a7afd` (the test, before), `fd1888f1`, `b14b4f69`. `Names` (`names`) has `Who`, `AsOf`, `APair` and `AnActor`; the last two are static. It gets four questions: an actor's name, the pair of a copy, and the number an actor or a pair has in the support log. `source/Forward/Names.cs` keeps `Who` and `AsOf` as methods of `Plugin` for those who still call them there (planned to go: 7.4b).

### 5.50 HonorificTitle: your stats as a title

Suite `tests/Statuses`, `tests/StopAll` for the end. Commits `8289e141` (the tests, before), `bafece98` to `b5e73e40`. Not tried in the game.

- `HonorificTitle` (`honorificTitle`) has the texts, colours and whose turn it is, and sends and takes back the title. Its editor is the class `HonorificPage` (step 7.3m, `388d2fc4`, `cfd2e760`), which asks once a drawing whether Honorific is there.
- **It hears of Honorific starting from `PluginStarts`,** as others do of Penumbra. The row `honorific listener` is gone; `honorific title` ends it for all three reasons.
- **A send that fails is tried again** after 5 s, then ever later (`Retry`), logged once for a run of failures.
- **Your own title is given back only while what is shown is ours to the last bit:** words, place, colours, gradient. Honorific doesn't say whose a title is. Another plugin's that is exactly the same can't be told from ours, and one we wrote over can't be brought back: Honorific goes back to the title set up in it.

### 5.51 Jiggles, Reactions, Bellies

Suites `tests/ToysOnBodies` (against `numbers.txt`), `tests/Skeleton`, `tests/Contracts`. Commits `80f720a6` (the tests, before), `54b9eb23`, `028b427c`, `49de296d`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Jiggles` (`jiggles`) | `Jiggle.cs`, `BellyBone.cs` | What swings after a thrust, a slap, a buzz; the belly's bone |
| `Reactions` | `React.cs` | The hips and the upper body taking a thrust |
| `Bellies` (`bellies`) | `BellyFill.cs` | How full you are, and a pair |
| `JiggleSync` (`jiggleSync`) | `Jiggle.cs` | What pairs send of all that, as text and back |

- They are told: `Impact`, `JiggleSlap`, `Flinch`, `Buzz`. What the frame knows (who is carried, in a DPS, has a toy on) comes as arguments. `ToyFeelings` is gone: toys on bodies and the DPS's bend tell `Jiggles` directly (`ShaftNotes` in `DpsBend.cs`).
- The writers still take the settings they write (5.24), and write into the one text that is put together: `jiggleSync.JiggleState(text, ...)`, `JiggleSync.ReactState(text, ...)`.
- `Skeletons` counts what the jiggle finds on a bone and what it misses; `TakeJiggleCounts` gives both and starts anew.

### 5.52 OwnToys: the toys that buzz with you

Suite `tests/ToyStrokes`. Commits `a1a2405e` (the tests, before), `d9e257e6`, `63209e82`, `f3c109a0` (a move), `211172cb`. Not tried in the game, nor with a device.

- `OwnToys` (`ownToys`, `Toys.cs`) has the link to Intiface and the mixer, both private. `ToySettings` in the same file draws its page. The frame hands in one `ToyInput`: the stop key, the remote, the wand. It is told by `ToyDepthNote`, `ToyStrokeNote`, `ToyHitNote`, so it is made before `Jiggles`.
- **The stop key** asks the keyboard itself: it works with the other keys off and with the plugin off. While you type it counts only with Ctrl or Alt, or as a key that types nothing (`StopsWhileTyping` in `KeyCombos.cs`, which is handed the modifiers held). With Ctrl and Alt both down, as Windows says of AltGr, only a combo that has both counts (`c71e4d32`).
- The server's address is in no log.

### 5.53 Recorders, watches, the test copy

For developers, but for the watches, which go with logging on. Suites `tests/Skeleton`, `tests/StopAll`, `tests/FrameSteps`. Commits `fbce4257` to `11daf220`. Not tried in the game.

| Class | What |
|---|---|
| `EmoteRecorder`, `FaceRecorder`, `PoseRecorder`, `ExpressionCapture` | What you or your target play, written to a file |
| `SkeletonFinder`, static | The game's skeletons by their bones |
| `SnapWatch`, `JitterWatch`, `HeadWatch` | Jumps, shaking fingers, a shaking head: told in the log |
| `FloorDebug` | The floor under you, drawn |
| `TestCopy` (`copyForTests`) | The copy of you to try things on. `Is(who)`, `Address` |

- Each has its state to itself and asks for your character when it needs it. Off, they read no pose.
- `HeadWatch` gets what the mouth is doing as four questions (`HeadWatch.Oral`). The kiss still tells it through `HeadTrace` in `Frame.cs` (planned to go: 6.6f).

### 5.54 Stand-ins and their looks

Suites `tests/Contracts` (`Gone.cs`, `Looks.cs`, `Unheld.cs`), `tests/PropModels`, `tests/Fluids`. Commits `5c70c2e9` to `1492d23d` (moves and names), `d95e048e`, `9b430ad4`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `StandIns` (`standIns`) | `StandIns.cs` | The characters of ours a leash, the phone, a toy or a liquid is drawn with: who wants one, made, watched, taken away |
| `StandInLooks` (`standInLooks`) | `StandInLooks.cs` | A look's files, written beside the frame, and what Penumbra has of them |
| `LookMaterials`, static | `LookMaterials.cs` | A skin's material and a liquid's pictures, byte by byte |
| `PenumbraCalls`, static | `PenumbraCalls.cs` | The names of the calls to Penumbra the two use |

- **Asked every frame it's wanted:** `Want`, then `Of`. Most ask `propModels` instead, which chooses between a loose model and a stand-in (5.36).
- `StandInLooks` knows no stand-in. Which looks are drawn now, and to draw one's again, is handed with the question.
- When a look was last wanted is kept only once Penumbra has it. A colour given up while its files were written left a note for good before.
- What Penumbra's start sets off is `StandInsFrame`. Which look a leash has is said by `Leashes.LookOf` (5.83).

### 5.55 Leash points, a minion's skin

Suites `tests/LegsDrawn`, `tests/ToysOnBodies`, `tests/Skeleton`. Commits `a0a1d5bb`, `81dd75c0`, `7c0d3485` (a move). Not tried in the game.

- `LeashPoints` (`leashPoints`) says where a leash, a clamp, a plug or a ring sits on a body. The spots picked, the tuning and the collar's way are handed in. One cache for spots on skin, 64 at most, the oldest out first.
- `CreatureSkins` (`creatures`) has both maps of minions' skins. It asks whether the minion is still there before it reads what it is.

### 5.56 The phone's crowd, its lists, the face you wear

Suite `tests/PhoneCrowd` (against `looking.txt`, written by the build before). Commits `01adac9d` (a move), `5cb90484`, `bb892a2e`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `PhoneCrowd` (`phoneCrowd`), `CrowdOne` | `PhoneCrowd.cs` | Who is around, who looks at the phone, and the sign and face each was given |
| `CrowdLooks` (`crowdLooks`) | `PhoneCrowd.cs` | Those looking, turned to the camera |
| `CrowdList` (`crowdList`) | `PhoneCrowdUi.cs` | Their list on the phone |
| `PhoneFaces` (`phoneFaces`) | `PhonePoses.cs` | Your own list: the free hand's sign, the expression |
| `WornFace` (`wornFace`) | `WornFace.cs` | The face you wear as it's set: a saved one or an expression, and yours back as the phone's put away |
| `PickList`, `PhoneButtons` | `PhonePick.cs`, `PhoneButtons.cs` | What both lists and the bars draw alike |

- Nothing of the crowd is sent, and it is gone with the phone.

### 5.57 PairEmotes

Suites `tests/PairEmotes`, `tests/Contracts` (`Wire.cs`). Commits `d4233bbc` (the test, before), `ab6824c1` (a move), `0bbb9bed`, `09b93e3f` (a move). Not tried in the game.

- `PairEmotes` (`pairEmotes`; `PairEmotes.cs`, `PairEmoteMotion.cs`) has invitations, answers, previews with an actor, and how the two pose. Whoever only asks takes `CurrentDuo`; whoever ends one calls `Stop()`.
- `DuoRules`, static, has the rules without the game: who may invite, when it starts, what it ends in, the hands' shapes.
- **What is sent is unchanged**, words and order. The numbered enums stay nested in `Plugin`, by whose names they are known (planned: 7.4b).

### 5.58 Hanging hair, loose limbs, cages, knots

Suites `tests/Skeleton`, `tests/Contracts`, `tests/SoftSpacing`, `tests/DpsBend`. Commit `bc45172e`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `HairFalls` (`hairFalls`) | `HairFall.cs` | Hair hung from the head as posed. `HairStart` first in the bone update, `HairEnd` once the heads are posed |
| `Dangles` (`dangles`) | `Dangle.cs` | Limp parts, yours, your actors' and pairs' |
| `Cages` (`cages`) | `Cages.cs` | Who wears one (`CageOf`), its hole, what pairs are told |
| `Knots` (`knots`) | `Knot.cs` | The knot held at an opening, and through it |

- Each window of theirs is a class beside them. What is sent keeps its words and its place in the state.

### 5.59 Props: less work at rest, grips and dyes that wait

Suites `tests/PropTake` (`Thrown.cs`, `Colour.cs`), `tests/Tumble`, `tests/Garbage`, `tests/Grips`. Commit `b03387dc`. Not tried in the game.

- **A grip that isn't worked out yet is waited for:** `grips.WhenReady` gives null and works it out beside the frame. Ask again in the next one. `grips.Ready` only says whether it's there. A mouth to be fed waits with it (`PropScene.FeedReady`).
- **A dye that fails rests for that prop alone** (`Retry` in `DrinkColour.cs`) and is tried again, ever later. Before, one error turned it off for all until a reload.
- With nobody aiming or throwing, the throw's step does nothing. The worlds something falls in are kept between throws, eight at most, and what lies still no longer holds on to one.

### 5.60 What the windows are drawn with

Commits `89c55d6b` (a move), `5227a8f8` (names), `d2fff7ed`, `0d9d012f` (a move), `14ce409b`, `6e061a76`, `54003835`. Font and zoom put back after an error: `tests/Garbage`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Look`, static | `Look.cs` | Colours, panels, buttons, tiles, icons, big text: whatever a window draws alike with the others |
| `WindowScale`, static, and `Zoom` | `ZoomWindow.cs` | How big the window drawn now is: `UiScale`, `SetZoom(zoom)`, which gives the one before |
| `ZoomWindow`, `CharacterListWindow` | `ZoomWindow.cs`, `IdleFace.cs` | The bases. They take no `Plugin`: a window that needs it takes it itself |
| `MainTiles` | `SettingsWindow.cs`, nested in `Plugin` (planned: 7.3e) | The main window's rows of buttons, which the Quick Bar reads too |
| `GposeActions`, `SoundOptions`, `PluginInfo`, `Toggles`, static | `Dps.cs`, `OptionsWindow.cs`, `PluginInfo.cs`, `UiToggle.cs` | Tables, links and the switch, asked by windows and by the IPC |

- **Icons:** `using(SharpFonts.Icon())`. `PushIcon` with a `PopFont` after it is gone: an error between the two left every window in the icon font. The zoom is put back in a `finally` for the same reason.

### 5.61 Undressing part by part: a mod's options

Suite `tests/ModOptions`. Commits `d4d4405d` (a move), `ff1bdd90`, `c7b1df44`, `ecec12d9`. Not tried in the game.

- `ModMeta` (`ModMeta.cs`) is a mod's groups and options as its files have them. `ModMeta.ReadModMeta(folder)` keeps what it read until a file's name, date or size differs. To read only.
- `ModOptions`, static (`ModOptions.cs`), decides: which option hides a piece without touching others, and how to put it back. What it asked of Penumbra under which name is private to it (`TryPartialKey`).
- Asking Penumbra, the background lookup and the game's side are still `Plugin`'s (`PartialUndress.cs`).

### 5.62 Holds: who has each hand

Step 4.5. Commits `517dacdf`, `31e97cf6`, `1e4f0460` (letting go, the lists, for whom), `15ba2a02`, `f99dec1d` (two fixes), `2d6509f0` to `f33d8741` (the parts), `92a05e97`, `731ac0ed` (a class of its own). Suites that ask it: `HandSet`, `HandDps`, `SlapQueue`, `StopAll`, `Gone`. Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

| Type | File | What |
|---|---|---|
| `Holds` (`holds`) | `Hands.cs`, with parts in `Actors.cs`, `GPose.cs`, `HandDps.cs`, `DpsRestHands.cs`, `HandHolding.cs`, `SlapBack.cs` | Every list of hands: `Own`, yours; `Others`, actors' in GPose; `Parked`, put aside for a grab; `Dps`, which hands a hand DPS has |
| `HandSlots` | `Hands.cs` | One character's two hands. Read by number, changed only with `Take`, `Drop`, `Clear` and `CopyFrom`. `Copy` for a set of its own |
| `Acting` | `Hands.cs` | Whose hands the mouse or the poser is busy with, and who that is. `using(new Acting(slots, actor).Begin())`; at the end the one before is back. Kept per thread |
| `HandHold` | `Hands.cs` | One hand on something |
| `HandRelease` | `Hands.cs` | Why a hand was let go of |

**A hold is made by the way it starts:** `TakeHand`, `RetakeHand`, `MeetHand`, `OnSkin`, `ForDps`, `ForTitjob`, `ForTail`, `Planned`, `ForTest`, `FromPair`. Its constructor is private. Its kinds stay flags (`Slap`, `Pat`, `Finger`, `Leash`, `DpsRest` and so on). The rest is in eight parts:

| Part | Type | What |
|---|---|---|
| `Spot` | `HandSpot` | Where on the skin, how far it has slid, the hand's shape there |
| `Grip` | `ShaftGrip` | Round a shaft: the grip, strokes, fingers |
| `Wrap` | `LooseGrip` | Round an ear, a tail or hair |
| `Joined` | `JoinedHands` | Hand in hand |
| `Strike` | `SlapRun` | A slap's swing and when it lands |
| `Arm` | `ArmRun` | The arm's pose, the fingers' curls, the reach |
| `Ghost` | `GhostRun` | The preview's times and contact |
| `Part` | `HeldPart` | The part that is held and how it was before the pull |

- **Let go with `hold.LetGo(why)`, nowhere else.** The reason decides whether the part you pulled goes back too.
- **The parts are structs.** `var spot = hold.Spot;` is a copy: what you write there is lost. Write `hold.Spot.X = ...`, or take it by `ref`.
- **A copy for GPose has arrays of its own.** A new array in a part has to be copied where the others are, or the copy writes into the hold it came from. That was the fault behind both fixes.

### 5.63 ActorSettings: whose settings somebody goes by

Steps 7.1b, 7.1c and 7.1d. Commits `40c56632` (the test, before) to `bbed17ae`, and `639fae8e`. Tests: `tests/Contracts`, `ActorsOwn.cs` and `SettingsNames.cs`. Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

`ActorSettings` (`GposeProfiles.cs`), an object `Plugin` has as `actorSettings`. It keeps GPose actors' own settings, what is drawn of them (their styles), whose are being edited, and yours from before GPose. It replaces the class `WhoseSettings` and the fields in `Plugin`.

| You want | Ask |
|---|---|
| Yours | `config` in `Plugin`, `Yours()` elsewhere. Always yours, also while an actor's page is drawn |
| The settings a DPS page shows | The argument the page is handed. `Editing` where it begins; `EditingAnActor`, whether that is an actor's |
| An actor's own, or null | `Own(who)` |
| What somebody else looks like: a pair's as sent, an actor's as set | `StyleOf(who)`; all actors' `Styles` |
| Whether it is you, or a pair who sent nothing | `Mine(who)`, `SentNone(who)` |

- **Hand the settings on.** A helper of a DPS page takes them as an argument called `config`. One that isn't handed them reads yours by mistake, without a warning: the property has the same name.
- `RateNow` still knows yours by being the same object (5.24): hand over that one, not a copy.
- **Your copy in GPose has its look made anew only when something has changed** (`c66383ec`).
- **IPC's presets are yours,** whoever's page is open (`d0ea3eff`).
- **Settings are named with `nameof`** in presets, resets and GPose's own fields, so a renamed one doesn't compile. `tests/Contracts/settings.txt` holds the names; a new setting that is in no list goes into `neither.txt`.

### 5.64 CommandTable: which words are a command

Step 7.3c. Commit `ee7879cc`. Tests: `tests/SupportLog`. Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

`CommandTable` (`CommandTable.cs`), static: one row a command, with its words, whether something may or must follow them, and who may use it. The first row that fits wins; toys and DPS can pass the text on to the next. `OnCommand` (`Commands.cs`) does what the row's `Verb` says. The support log asks the same table which first words it may write down.

- **A new command** is a `Verb`, a row, and a case in `OnCommand`. A longer one stands above a shorter one that would take it.
- **`/slappy stop` does what the button Stop All does** (`InteractionStop.Command`). That is more than before: [fixes.md](fixes.md#different-behaviour-a-player-will-notice).

### 5.65 The liquids that move

Steps 6.2e, 6.2g, 6.2f and 6.2b. Commits `f569f96f` to `92a60d49`, and `e3870ddf`, `edfd669a`. Suite: `tests/Fluids` (new: `JetCases.cs`, and cases in `FloodCases.cs`). Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

| Class | File | What |
|---|---|---|
| `Shots` (`shots`) | `Shots.cs`, `CumStrands.cs` | What flies as somebody comes, pieces and strands, and until when it settles (`Until`) |
| `ShotHits` (`shotHits`) | `ShotHits.cs` | What it hits, and where on the skin that is |
| `CumAim` (`cumAim`) | `CumAim.cs` | Where a shaft is aimed while it shoots |
| `CumEyes` (`cumEyes`) | `CumEyes.cs` | Eyes shut by it |
| `Flood` (`flood`) | `CumFlood.cs` | What runs out of a full hole, one after the other. The word `fd`, and who waits |
| `PullOutRope` (`pullOutRope`) | `CumPullOut.cs` | The rope between two who part, how used a hole is |
| `Strings` (`strings`) | `StringDrip.cs` | A string that hangs, stretches and falls |
| `Drips` (`drips`) | `DripTest.cs` | Drops out of a hole, who is filled in GPose, the word `hd` |
| `StringPhysics`, static | `StringDrip.cs` | What rope and strings share |
| `Jets` (`jets`) | `FluidTest.cs`, `FluidActors.cs`, `FluidSync.cs` | Squirting and milk: yours, an actor's, a pair's. The word `lq` |
| `FluidPick` (`fluidPick`) | `FluidPick.cs` | The spot they come out of, clicked on the body |
| `Drool` (`drool`) | `Drool.cs`, `DroolPick.cs` | The thread off lip or tongue, and picking where it starts |
| `DroolMesh`, static | `DroolMesh.cs` | Tongue and lip out of a face's skin |

- **When, isn't theirs to say.** Who comes and in what rhythm is `Climaxes`' (5.86), the heart's button `ClimaxHearts`', the key for milk by hand still `Plugin`'s (planned: 6.5m). They call `shots`, `jets` and the others.
- **Key 0 is you,** in `Jets`, `Strings` and `Drips`. In GPose whoever is targeted counts as you too, under their own address. Yours and theirs on the same body share one stand-in, so then only yours runs.
- **Up to four people have a string and a drip at once,** you first, then the nearest (`Strings.MostRuns`, `MakeRoom`). There is still one flood and one rope.
- **What is picked goes where its button stands.** `FluidPick.FluidYours(settings)`: these are yours, shown while an actor's are edited. `FluidPickWho(yours)` gives the body. Hand both pickers the settings the page is drawn with.
- **Jets are five steps of the frame,** each failing alone: `fluids: starts`, `fluids`, `fluids: actors`, `fluids: others`, `fluids: who to measure`. Milk by hand, `clamp spots` and `spots used` are steps too.
- `Drool` is told of a face by `Faces`, once it is posed, and when its mood is over. An open pick is dropped by a row of its own in `Unload.cs`.

### 5.66 Walker: what moves you

Steps 6.3d and 6.3e. Commits `30f2b7e2` to `114fae90`. Suites: `Movement`, `PlainMath`. Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

`Walker` (`Walker.cs`, `WalkJumps.cs`, `ClickMove.cs`), `walker`: the hook on the game's movement input, steering, jumps after a pair, walking to a click, the camera in first person, walk or run, legacy movement off and back.

- **It gets one `WalkOrder` a frame:** where to, which way to face, the pace, since when, and whether a leash or being carried holds you. `Following.Tick` (`WalkWithPair.cs`) works it out. Nobody else writes into the walking.
- **`Stop` ends an order, `End` is for turning off:** it also forgets a jump that was planned.
- `WalkDetour` is the list of what happens to one input: read it, a leash or being carried holds you, your keys, the game's `/follow` stopped, then steering. Its order matters: your own key ends following before anything is steered.
- The fields that say you are held are `volatile`, since nobody has watched which thread the game asks its movement on. `Presence.OnThread` is there to find out.

What went to others on the way: the game's half of `Presence` is `PresenceGame`; `BodyKind` knows pets (`Humanized.cs`); `WeaponFollow` (`weaponFollow`) keeps the weapons on a body that was moved.

### 5.67 Companions: the copies that walk with you

Step 6.3h. Commits `42dc8998` to `e6e70543`. Suites that ask it: `OwnObjects`, `Gone`, `PluginStarts`, `Statuses`, `Contracts`. Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

| Class | File | What |
|---|---|---|
| `Companions` (`companions`) | `Companions.cs`, `PairCopies.cs`, `FloorProbe.cs` | An NPC's or a pair's copy: made, taking over from the real one, along through a teleport, gone |
| `CopyLooks`, static, and `NpcLook` | `CopyLooks.cs` | What a character looks like, put on another |
| `DrawOffset` | `DrawOffset.cs` | How far a hidden real one is drawn from where it stands |
| `HiddenNamePlates`, `TargetCircle` | `TargetCircle.cs` | The hidden one's name plate, circle and arrow not shown |

- **A copy's record stays inside.** Others ask `IsCopy`, `HasCopy`, `CopyOf`, `RealOf`, `PairOfCopy`, `PairCopyOf`.
- **It knows nothing of leading.** `Companions.Callbacks` tells `Leading` (5.83) that a copy has taken over, has arrived or is gone; that is where hands, leash and place are passed on. Both sides' order is as before: the real one is let go of, the copy led, then what held the real one moves over.
- A balloon let go of keeps its copy until it has floated off.
- Who is led and how is `Leading`'s (5.83). Following a pair is still `Plugin`'s (planned: 6.3j).

### 5.68 The toybox

Steps 6.4l and 6.4m. Commits `2a0ea44b` to `64ca430d`. Suites: `ToyStrokes`, `ToysOnBodies`, `Contracts`. Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

| Class | File | What |
|---|---|---|
| `ToyKinds`, static | `ToyKinds.cs` | The toys, in the order pairs know them by, and their looks. `ToyCount` is how many |
| `ToyMaths`, static | `ToyMaths.cs` | How a toy bends and moves |
| `Toybox` (`toybox`) | `ToyBox.cs` | What is in your hands, a pair's yes to it, the words for pairs. `ToyHeld` is a toy as held, `ToySent` as a pair sent it |
| `ToyPosing` (`toyPosing`), with `Wand` in it | `ToyPosing.cs` | The toys in the hands as posed, whom they are in or on, what the wand buzzes |
| `ToyboxWindow`, `ToyPanel` | `ToyWindow.cs` | The Toys window, the handles of a held toy |

- **`Toybox` says what, `ToyPosing` says where.** `toybox.HeldIn(side)` is the kind in a hand, -1 for none. `toyPosing.Taken()` is who has a toy where, `IsStandIn(actor)` whether something is one of its stand-ins.
- `Taken()` is a span over the frame's own list. Go through it at once and keep nothing of it.
- **An unchanged toy is the same object as the frame before,** and who stands near is looked up once a frame, only if a toy wants a target.
- `ToyPosing` is made before `Toybox`, both after the jiggles and the jets' `Needs`. What is made earlier gets a lambda.

### 5.69 PropHands and PropDoings

Steps 6.4i and 6.4j, with the refused claim (U9). Commits `c9567e76` to `8ca1c5bc`, and `2a524a3b`, `85f49b1c`. Suites: `Props` (new: arm speeds and weights, the waits, a body measured again), `PropTake`, `PropFaces`, `LeanPreview`, `Contracts` (`HandedOver`). Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

| Class | File | What |
|---|---|---|
| `PropHands` (`propHands`) | `PropHands.cs`, `RpCarry.cs`, `RpEven.cs`, `RpNewBody.cs`, `RpBringing.cs`, and a part in `RpEasy.cs` | The arms that hold a prop, the fingers round it, how a hand was moved on it, how big somebody's body is |
| `PropWay` | `RpEven.cs` | A prop's way to the hand: the grip before, where it started, how far it is |
| `PropDoings` (`propDoings`) | `PropDoings.cs`, `RpAuto.cs`, `RpMore.cs`, `RpSnacking.cs`, parts of `RpAtTheBar.cs`, `RpPhone.cs` and `RpWindow.cs` | What is done with a prop: taken out, lit, smoked by itself, put away; which hand is free; the line that says why not |
| `PropWaits` | `PropDoings.cs` | What waits until models are there or something is over |
| `Bartending` (`propDoings.Drinks`) | `RpMaking.cs`, a part of `RpAtTheBar.cs` | A drink made step by step |
| `BarSips` (`propDoings.Sips`) | `RpAtTheBar.cs` | A sip at the bar, and the hand left on the glass |

- **An arm is shown as it was when you asked:** `propHands.RpArmOf(who, side)` gives an `RpArmView`, or nothing. Nobody outside changes an arm.
- **One request for each hand** (`RpHandWish`) says who gets it: holding, helping, leaning, throwing or the phone. `Rate` in it is how fast.
- **There is one wait of each kind** (`PropWait`). A new one takes the old one's place. Models are waited for three seconds at most.
- **What is in your hand stays there** unless it is held out to that pair, or **Pairs can light and pour for me** is on (`RpKeepInHand`, `RpSharing.cs`). A higher count from anybody else is refused, and yours goes above it, so that every screen leaves it with you. Equal counts, both at once: the host decides, as for all that is shared.
- **Whom you took something from may refuse in turn.** `RpItem.StillSay` has the pairs that said it was theirs as you took it. Their higher count stands until they have let go of it. Without this two plugins would raise their counts against each other for ever.
- **A resting body that moves by less than a millimetre is the same body.** Another race, another number of bones or more than that, and both hands put down what they hold and are measured anew. The log has all four values before and after.
- A prop put where the grab key points is `PlaceByGrab`, whether a hand is on someone `Holds.Stowed`, the phone in a hand `PhoneInHand` (`RpPhone.cs`). What stands on the ground, what is thrown and the windows have classes of their own (6.4o, p, r, s): `PlacedProps`, `PropHandles`, `PropGhost`, `Throwing`, `Tumbling`, `BallGame`, `Wrecks`, `PropsWindow`, `PropBubbles`, `PropMenus`.

### 5.70 Carrying and CarryPoser

Steps 6.6b and 6.6c. Commits `6d1e239f` to `39a546c3`. Suites: `Contracts` (new: a yes and a no for every way of carrying), `PassedOut`, `Leaning`, `FrameSteps`. Passed: [testing.md, section 1](testing.md#1-the-state-in-short). Not tried in the game.

| Class | File | What |
|---|---|---|
| `Carrying` (`carrying`) | `Carry.cs` | Whom you carry, who carries you, what was agreed to, the commands, the window, carries between actors in GPose, the words for pairs |
| `CarryPoser` (`carryPoser`) | `CarryPoser.cs` | The two bodies posed, eased in and out, measured, the holding hands on the skin |
| `CarrySkeleton` | `CarryPoser.cs` | The bones a carry needs, kept on `Rig` |

- **`CarryPoser` knows nothing of `Carrying`.** `UpdateCarry` (`Frame.cs`) gathers yours, the pairs' and the actors' carries into one list and hands it on.
- **`carrying.CarriedBy`** is the pair who carries you, 0 for none. `EndCarryFollow()` ends walking with them, `ClearCarryPoses()` the poses.
- `CarryShown(who)` is whom the poses are for: the copy that stands in, in GPose the actor there. It asks `Companions` through functions, which is made later.
- `ApplyCarry` is a row of steps for each pair now. One that fails ends that pair's, not the others'.
- After a kiss, the arms that carry are posed again, and the kiss is told which bodies that changed.
- The yes and no of pairs is `Consents`' (5.72): `carrying` asks it and keeps none of its own.

### 5.71 RemotePlayer: what a pair said

Step 5.3. Commits `b71c3820` to `3066a12c`. Suites: `Contracts` (`Arrive`, `Wire`), `Gone`, `Statuses`, `PassedOut`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `RemotePlayer` | `RemoteHands.cs` | A pair, and what they said last. A type of its own, no longer inside `Plugin` |
| `WantedHold`, `WantedLeash` | `RemoteHands.cs` | A hand or a leash as they told it |
| `StateIn` (`stateIn`) | `RemoteHands.cs` | The readers of a pair's state, in order: 5.11 |
| `ArmSync`, static | `RemoteHands.cs` | An arm's words inside its hold, written and read |

- **Its fields are in 29 parts, one for each feature:** `remote.Leashes.LeashLines`, `remote.Phone.PhoneUp`, `remote.Liquids.Fluids`. The parts are structs that sit in the object. Write into them through the pair. A copy of a part (`var phone = remote.Phone`) is only a copy.
- **A new thing a pair says** gets a field in its feature's part, or a new part.
- **`Owner` is set in three places:** `ShowOn(actor, copy)`, `ClearOwner()` and `ForStyle(actor)`. `ClearOwner` drops their hands and their leashes along with it. Who they are and what they asked for stays, for when they come back into sight.
- The suites still find a field by its old name alone.

### 5.72 Consents: every yes and no

Steps 5.4 and U12. Commits `66290240` to `2e863cd4`, and what the review of them found (`238bee24` to `51f57b61`). Suite: `Contracts` (new: `ConsentAnswers.cs`). Not tried in the game.

`Consents` (`consents`), in `ConsentRules.cs`, `ConsentPrompt.cs`, `HandConsent.cs` and `LeashConsent.cs`: who may do what with you, who has just been told no, what was agreed to once, and the line of questions. All its sets are private. Features ask it, and none keeps a yes of its own: the carry and the toybox had theirs for a while, and gave them up in `8cb9ae30`.

| You want | Ask |
|---|---|
| Whether a pair may do something | `HandsAgreed`, `IAcceptLeash`, `CarryAccepted`, `TailDragAccepted`, `KissAccepted`, `DpsOkFrom`, `DpsAcceptedFor`, `ToyOkFrom`, `RemoteToyAccepted`, `LewdOk`, `UndressAgreed` |
| Whether they were just refused | `HandsToldNo`, `CarryToldNo`, `KissToldNo`, `DpsToldNo` and so on |
| To ask you | `ConsentPrompt(id, remote, name, message, ...)`, every frame while it is open. One question shows at a time |
| To keep the answer | `RecordConsent(kind, answer, uid, name)`; for a DPS `RecordDpsConsent`, with its spot |
| To refuse without asking | `DenyConsent(kind, uid)` |

- **Always** sets the tick, which is saved. **Once** is kept in memory and is for what was asked. **Deny** refuses for some seconds.
- **A "once" ends** when what it was for has been over for two seconds; one to kisses ten minutes after the last, one to undressing with the piece. Out of sight or cut off, it comes back only for the same character, in the same place, within 20 seconds (`KeepOnce`, `OnceAgain`). One for a toy or the toy remote doesn't come back.
- **A pair who leaves loses every "once" at once** (`DropConsent`), before the feature forgets them. Another character under the same code starts from nothing.
- **18+ is a tick of its own** (`LewdOk`). It is in the permissions window, for pairs and auto pairs, and is asked for by the 18+ ways of a leash and of carrying. The DPS tick covers it.
- **A "once" to an 18+ leash is for the leash, one to an 18+ carry for the carry.** Neither lets the other through, and a "once" to a plain leash covers none that is 18+.
- **A hand DPS agreed to once keeps its hand:** `StrokeOkFrom` lets a stroking hand through without the tick only while a DPS of you two is going in that same hand. Nothing else goes by it.
- **Stop All ends every "once",** used or not (`EndOneTimePermissions`). Ticks, refusals and mutes stay.
- **What a DPS allows:** stroking, milking and toys go by the DPS **tick**. A "once" to a DPS is for that spot, that way round.
- `Consents` knows nothing of `Plugin`. It is handed pairs, who is around, and what it may do to a leash, in three records. It is made before `carrying` and `toybox`; what is made later than it is handed in as a function.

**The words of a leash's yes and no,** for pairs:

| Word | Says |
|---|---|
| `lk` | Whose leashes you take, by code |
| `ln` | Whose you have just refused |
| `lx` | New: which single leashes that leaves out, as `[code, hand, place]` for each. Somebody whose plain leash you take and whose 18+ one you don't is in `lk`, and that one leash in `lx` |

`lx` is only sent when there is such a leash. A version that doesn't know it reads `lk` alone and takes both as agreed on its own screen. On yours the one in `lx` stays off. A new `ln` without `lx` takes all of them off, as before `lx`. More: [decisions.md](decisions.md#which-leashes-a-pair-accepts).

While a pair's sync is away for a moment, a leash they had accepted is still drawn on your screen (`LeashVisible`). That is for drawing only; whoever asks whether it is agreed (`LeashAcceptedBy`) hears no.

### 5.73 HoldPoses: the ways of holding hands

Step 6.7c. Commits `95de22bc` to `e4fa4dde`, and `7cad7154`. Suite: `Contracts`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `HoldPoses` (`holdPoses`) | `HoldPoses.cs` | Which way two hold hands, who picked it, where palm and fingers go, what pairs are told of it |
| `HoldPoseData`, static | `HoldPoseData.cs` | The ways there are |

- **Who picked last has it,** seen the same from both sides. Picked at the same moment, the higher number counts, on both screens. With nobody having picked, the two counts are added.
- **In GPose a pick is for the two, not for the row it was made in:** a pick in the other's row replaces it.
- Both posers, for the real hands and for the ghost, ask the same object. It asks `Holds` who has a hand.

### 5.74 AnimationSync and Perf

Steps 6.1e and 6.1c. Commits `9be242b2` to `71176713`. Suites: `AnimStatus`, `Contracts` (`Arrive`), `LineUps`, `Garbage`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `AnimationSync` (`animationSync`) | `AnimSync.cs` | Another plugin's animations with a pair: the invitation, the answer, who is timed and held by it |
| `Perf` (`perf`) | `Perf.cs`, `PerfRecord.cs` | How long our steps take, and the recorded runs |
| `PerfGraphics` | `Perf.cs` | What the picture takes. The hooks add to it, `Perf` takes from it |
| `PerfWindowView` | `PerfWindow.cs` | The timing window |

- **An answer survives a lost connection.** What you answered isn't asked again, and a no is sent once more on the new connection, in case it was lost. A yes isn't.
- `perf.Time(name)` times a part, `perf.Phase(ref scope, name)` goes on to the next.
- What is counted of the scene is handed to `Perf` by `Plugin` (`CountForPerf`). The five counters of the look for skin under the mouse are still `Plugin`'s (planned: 4.7).

### 5.75 The server's link and the pairs' lists

Steps 7.2c and 7.3g. Commits `e000e173` to `b58762b5`. Suites: `Contracts` (`Arrive`, `PairChoices`), `StopAll`, `PluginStarts`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `PairRoster` (`pairRoster`) | `Sync.cs`, `AutoPair.cs` | Your own code, who is connected, and whether a code may speak to you: `Uid`, `Peers`, `AccessOf`, `OwnerOf` |
| `PairList` (`pairList`) | `Sync.cs`, `AutoPair.cs`, `CodeTrust.cs` | Your pairs, each character's file of them, and what you chose for each auto pair |
| `ServerLink` (`serverLink`) | `Sync.cs`, `AutoPair.cs` | The connection: when it is made and ended, what is sent, what arrives |
| `AutoPairs` (`autoPairs`) | `AutoPair.cs` | Who is found by being near |
| `KnownCodes` (`knownCodes`) | `KnownCodes.cs`, `CodeTrust.cs`, `Sync.cs` | Which code a character is known by, and what happens when another turns up |
| `OnlineCount` (`onlineCount`) | `OnlineCount.cs` | How many are on the server, asked now and then |
| `PairListView`, `PairPermissionsWindow`, `PairSettingsMenu`, `PairAudioUi`, `SyncToolbar` | files of their names; `PairPermissionsWindow` in `PairContextMenu.cs` | What of it is drawn |

- **Ask `pairRoster.OwnerOf(code, out who)`** before you act on anything a code says. It minds the switch, pauses, your own code, whether they are there, and for an auto pair whether you two are still paired by being near.
- **`Peers` is read only.** `foreach` over `pairRoster` itself makes nothing anew, over `Peers` it does.
- **Permissions are changed in `Consents`,** for pairs and auto pairs by the same method. The windows only call it.
- **Reading a pair's sounds makes no entry.** Only an edit does (`PairSounds`).

### 5.76 Keys

Step 7.3a. Commits `0734e535` to `5f812799`. Suites: `ToyStrokes` (a made-up keyboard), `Contracts` (`SettingsNames`), `FrameSteps`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `KeyList`, static | `KeyCombos.cs` | The 24 shortcuts in one table: number, setting, whether it can be cleared, what goes with it |
| `Keys` (`keys`) | `KeyCombos.cs`, `KeyConditions.cs` | Whether a shortcut is held, whether you are typing or setting one, and the presses of the seven that run a command |

- **Ask `keys.Down(combo)`,** which minds typing and the switch for shortcuts, and `keys.Typing` and `keys.Capturing` for the rest. `PanicKeyDown` is for the toys' stop, which works while others don't.
- **A new shortcut is a row in `KeyList`.** Numbers are never used again: they name a shortcut between two windows.
- **A key that acts once at a press is asked by `keys.Pressed(KeyList.X)`,** every frame and from one place (`671934f6`). Held since you typed, since it was set, or since shortcuts were off counts as used up until it comes up. A key that acts while it is held asks `keys.Down`.

### 5.77 KeptFluidSync: liquids that stay, with pairs

Step 6.2h. Commits `4226794b` to `f93665f2`. Suites: `Fluids` (`KeptSyncCases`), `Contracts` (`Arrive`). Not tried in the game.

- `KeptFluidSync` (`keptFluidSync`, `CumKeepSync.cs`) sends your pieces a page at a time, and keeps by pair the pages that arrive until a set is whole. `KeptSyncBytes` in the same file is the pages' bytes, both ways, and nothing else.
- `KeptFluid` (5.45) changes its own pieces: what a pair sends is handed to it, and it says through events what of yours came, went or was cleaned.
- Pages and their timing are as they were, to the byte.

### 5.78 Fight and ToyRemote

Steps 6.1g and 6.1j. Commits `bc87d824` to `19175b2a`. Suites: `Sparring`, `ToysOnBodies`, `Contracts`, `StopAll`, `Gone`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Fight` (`fight`) | `Fight.cs`, `FightRound.cs`, `FightPose.cs`, `FightDraw.cs` | Who is in the fight, blows, blocks, being down; the poses; the words to and from pairs |
| `FightWindow` | `FightDraw.cs` | The window |
| `ToyRemote` (`toyRemote`) | `RemoteToy.cs` | The toy remote's sessions, patterns, asking, and what you feel (`Felt`) |
| `RemoteToyWindow` (`remoteToyWindow`) | `RemoteToyWindow.cs` | The window and the remote's screen |

- **From outside:** `fight.On`, `.Active` (also while down or leaving), `.Down`. Its fields are private.
- `ToysOnBodies` (5.32) is lent the runs of `ToyRemote`; a run is used again only once its last reader has let go of it.
- Models of items read for the remote: the 64 used last are kept.

### 5.79 Kissing, Hugging and Oral

Steps 6.6f and 6.6g. Commits `67affc4d` to `d285d138`, and `d495e6ea`. Suites: `Leaning`, `PassedOut`, `Crouching`, `Contracts` (`ActorsOwn`), `FrameSteps`, `StopAll`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `KissControls` (`kissControls`) | `Kiss.cs` | Who you kiss and how it starts and ends: the button, the key, the timed kiss, picking lips, the words to and from pairs |
| `Lips` | `Kiss.cs` | One kisser's target, tilt and lock. You have one (`kissControls.Mine`), each actor in GPose has their own |
| `Kissing` (`kissing`) | `Kiss.cs` | The pose: where two pairs of lips meet, and how far each has gone there |
| `KissBones` (`kissBones`) | `Kiss.cs` | Which bones a kiss, a lean or a leg has changed, for what hangs from them |
| `Hugging` (`hugging`) | `Hug.cs` | Who you hug, and the asking. The two grips are a hold's: `Holds`, in the same file |
| `Oral` (`oral`) | `Oral.cs` | Bobbing and licking: who on whom, the pace, the pose |

- **From outside:** `kissing.InPose(who)`, `.Weight(who)`, `.TakesLegs(who)`; `hugging.Target`; `oral.SetOf(who)`, `.LickOf(who)`, `.OnPussy(from, on)`, `.PosedOn(who)`. Their tables are private.
- **`oral.Apply(...)` is handed what it needs of the frame** (the sequence's pace, stances, the shaft bender, mouth sounds), so it doesn't have to be made after them.
- **An actor's settings for a mouth come from `ActorSettings`,** also before their style is there.

### 5.80 Props: whose they are, what is said, what is handed over

Steps 6.4k, 6.4t, 6.4u and 6.4v. Commits `f65739ed` to `13dcd75d`. Suites: `Props`, `PropTake`, `PropModels`, `PropFaces`, `Contracts`, `FrameSteps`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `PropOwners` (`propOwners`) | `RpSync.cs`, `RpPlaced.cs`, `RpSharing.cs`, `RpMore.cs` | Whose a prop is, and who may change it |
| `PropWords` (`propWords`) | `RpSync.cs`, `RpTold.cs`, `RpMore.cs` | The text of a prop, written and read |
| `PropMessages` (`propMessages`) | `RpSync.cs`, `RpTold.cs` | What was sent and heard last, and what is sent again |
| `PropSharing` (`propSharing`) | `RpSharing.cs`, `RpFeed.cs` | What may be handed over, lit, poured, fed or caught now, and what is under way |
| `PropOffers` (`propOffers`) | `RpSharing.cs`, `RpFeed.cs` | The buttons for it |
| `FlameDrag` | `RpSharing.cs` | A flame dragged to somebody's cigarette |
| `HeldThings` (`heldThings`) | `RpBookHold.cs`, `RpGymHold.cs`, `RpPurseHold.cs`, `RpPistol.cs`, `RpShoulder.cs` | How a held or worn prop is drawn, and what swings on it |
| `PlainModels`, `PlainLooks`, `PropBench` | `RpBaking.cs`, `RpPropTest.cs`, `RpPropCount.cs` | Models baked plain, their names, and the developer's test props |

- **What is kept for one prop goes when the prop goes:** through `Props.Gone`. A number is never used again.
- **Whether a pair may do something is asked of `Consents`** (5.72), through `PropSharing`.
- **The skin around a hand or a worn prop is measured once** for all that needs it (`RpClear.cs`).

### 5.81 DPS and shafts

Steps 6.5l, 6.5n and 6.5q. Commits `2da12a1a` to `67116fa7`. Suites: `DpsBend`, `HandDps`, `HandSet`, `LineUps`, `ShaftsDrawn`, `SoftSpacing`, `Contracts`, `StopAll`, `Gone`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `DpsSession` (`dps`) | `Dps.cs` | Who is in a DPS with whom, live: starting, asking, switching, stopping |
| `PosedDps` (`posedDps`) | `Dps.cs` | The same for actors in GPose |
| `DpsCommands`, `DpsFrame` | `Dps.cs` | The commands, and the frame's step that puts both lists together for `scene.Dps` |
| `DpsPick`, `DpsSync`, `DpsRates`, `DpsRecording` | `DpsPick.cs`, `DpsSync.cs`, `DpsRates.cs`, `DpsRecording.cs` | Clicking a spot and its markers; the words to and from pairs; the paces two people share; recording |
| `Shafts` (`shafts`) | `PenisSoft.cs`, `PenisSoftEve.cs`, `PenisPat.cs`, `SoftLog.cs` | Soft and hard: the simulation, the pose, where a shaft was drawn |
| `PenisModes` (`penisModes`), `ShaftTips`, `MeasuredTips`, `ShaftTipPick` | `PenisMode.cs`, `TipDrawn.cs`, `TipSync.cs`, `MeasuredTips.cs`, `PenisTipPick.cs` | Which shaft somebody has, if any; where it ends |
| `PatHands` (`patHands`) | `PenisPat.cs` | Hands that tap a shaft |
| `DpsWindow`, `DpsConfigWindow`, `DpsProfiles`, `DpsPresets`, `HolePresets`, `HoleSeeThrough` | `DpsWindows.cs`, `DpsPresets.cs`, `HolePresets.cs` | The windows, what is saved from them, a body made see-through while a spot is set |
| `BodyView`, `BodyAims`, `BodyProjection` | `BodyView.cs` | The drawn body in the window: the window, the spots, the measuring |

- **Is somebody in one?** `dps.With(who)`, `dps.Has(who, hole, bottom)`, or for everybody drawn `scene.Dps` (5.17). The lists themselves are private.
- **A shaft's length, thickness and place are asked of `Shafts`.** Nobody else reads the simulation.
- **A bent shaft is measured joint by joint, sideways too** (`ShaftsDrawn`), so a hand stays on it when Customize+ moves single bones.
- **The bone hook's own thread is known by `Skeletons.inBoneUpdate`.**

### 5.82 StatusNotes and ServerInfoBar

Step 7.3f. Commits `b4690238` and `08e83f59`. Suites: `FrameSteps`, `StopAll`. Not tried in the game.

- `StatusNotes` (`statusNotes`) shows that hands are locked or mirrored: on the screen, as a toast, in the server info bar. Each is one `ModeNote` with what it says, whether it is wanted and what a click does. Another mode is another entry.
- `ServerInfoBar` (`serverInfoBar`) is the count of pairs near you.
- `NoteStyle` holds the measures that the phone's note uses too.

### 5.83 Leading and leashes

Steps 6.3i and 6.3k. Commits `f0222efa` to `383ca8fd`. Suites: `Contracts`, `FrameSteps`, `Gone`, `StopAll`, `PassedOut`, `OwnObjects`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Leading` (`leading`) | `LeadWalk.cs`, with parts in `HandHolding.cs`, `LeadSwap.cs`, `WalkWithPair.cs`, `Watchers.cs`, `MountRelease.cs`, `PairBreak.cs`, `HoldHandsWindow.cs` | Who walks with you, by the hand, the tail or a leash, and where they stand |
| `LedAnimation` (`ledAnimation`) | `LeadWalk.cs` | How somebody walks, runs, swims and stands while led; what you are playing yourself |
| `DrawOffset` | `DrawOffset.cs` | An offset between where somebody is and where they are drawn, for the led ones too |
| `PairHolds` | `LeadSwap.cs` | Who of a pair holds whom, read from what they send. No state |
| `Leashes` (`leashes`) | `Leash.cs`, `LeashGPose.cs`, `Balloon.cs` | Your leashes, GPose's, the one carried, and which look each has |
| `Balloons` (`balloons`) | `Balloon.cs` | Floating, and which hand a balloon's string is in |
| `LeashCommands` (`leashCommands`) | `Leash.cs`, `Balloon.cs`, `LeashWindow.cs` | Commands, clipping on, the windows |
| `LeashYanks`, `LeashReach` | `Leash.cs` | A pull on a leash; the hand that reaches out to clip one on |

- **Is somebody led?** `leading.IsLed(who)` for that very character, `leading.Leads(who)` for their copy too. Where: `leading.SpotOf(who)`. By the tail: `ByTail(who)`. The list itself is private.
- **To change how one walks:** `YankStep`, `TurnLedTo`, `ForgetLed`, `LetGoLed`, `SetCopyLift`. Nothing else writes to it.
- **`UpdateLead` calls its parts one after another:** ground, your own movement, who is gone, who is held, then for each a spot by tail, leash or hand, spacing, and who ends. Something new that leads people is an entry of the walking list (`AddWalkHolds` and its like), not a list more to read in there.
- **All leashes for drawing come from `Leashes.LeashesOf`,** yours, pairs' and GPose's, once a frame. The look, the length and the bend of one are asked with `LookOf`.
- The ropes: [5.85](#585-leashropes-and-leasharms). **Still in `Plugin`:** clicking a spot for a clip (6.3m), GPose's own actions (6.7e), following a pair (6.3j).

### 5.84 Signs

Step 6.8d. Commits `1126f9df` to `f03ad5b1`. Suites: `Signs`, `SettingsStore`, `FrameSteps`, `StopAll`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `SignSelection` (`signSelection`) | `CharacterSigns.cs` | Which sign is up, on you and at the phone |
| `Signs` (`signs`) | `HandSigns.cs`, `CharacterSigns.cs`, `SocialSigns.cs`, `SignFaces.cs` | The arms, the fingers and the face of everybody who makes one, and what is told to pairs of yours |
| `SignsWindow` (`signsWindow`) | `CharacterSigns.cs` | The window |
| `SignTables`, `SignText`, static | `SignTables.cs`, `CharacterSigns.cs` | What each sign is: 5.44 |

- **Is somebody making one?** `signs.InSign(who, side)`. To put one up: `signSelection.PickSign(kind)`; to end yours: `signs.LowerSign()`.
- **Your saved place for a sign at the phone is a copy** (`MySignPlace`); it is changed with `SetMySignPlace` only. Reading one no longer writes a default into the settings.
- **Still handed in from `Plugin`:** the phone's side and camera (planned: 6.6k), what a sign was edited to (6.8e).

### 5.85 LeashRopes and LeashArms

Step 6.3l. Commits `cdce4cfe` and `3f548819`. Suites: `Gone`, `StopAll`, `FrameSteps`, and `Ropes` for the rope's sums, written after the step; at the step they were compared by reading. Not tried in the game.

- `LeashRopes` (`leashRopes`; `Leash.cs`, `PhoneCarry.cs`) lays each leash and balloon string out, lets it hang, keeps it off bodies and the ground and writes its bones. Its steps are `ApplyLeashes` in the bone update and `TieLeashes` after the phones, for a hand the phone has moved.
- `LeashArms` (`leashArms`; same files) has the arms that go with one: fists, bends towards a pull, cuffs, arms carrying one. **Does a leash have that arm?** `ArmBusy(who, side)`; closer: `Fist(who, side)`, `Cuffed(who)`, `Carrying(who)`.
- `PoseLeash` calls its parts one after another: ends, laid out anew, relaxed, kept off, turned, written. An end that can't be found leaves the whole method.
- **Left as it was on purpose:** how often a rope is relaxed when nothing moves, and the lock round the grounds. Both wait for a measurement in the game with three leashes.

### 5.86 Climaxes, their sequence and the recorders

Steps 6.5p, 6.7g, 6.1k and 6.2i. Commits `7e117066` to `99fbfc04`. Suites: `OwnClimax`, `LineUps`, `AnimPace`, `Fluids`, `StopAll`, `Gone`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Climaxes` (`climaxes`) | `Climax.cs`, `ReceiverClimax.cs`, `SoloClimax.cs` | Who is coming and how far along: yours, the other one's, somebody's on their own; the body moved with it; what pairs are told |
| `ClimaxHearts` (`hearts`) | `ClimaxHeart.cs` | The big heart and the small button, the commands, the same for an actor in GPose |
| `ShaftOpening` (`shaftOpening`) | `Climax.cs` | Where it leaves a shaft, and which way |
| `Sequence` (`sequence`) | `TimelineSequence.cs` | The build-up played before one, out of a recording |
| `TimelineRecorder` (`timeline`), `TimelineWindow` | `TimelineRec.cs` | An animation paused, moved along, recorded |
| `ClimaxCapture` (`climaxCapture`), `FaceCapture` (`capturedFaces`) | `ClimaxCapture.cs`, `FaceCapture.cs` | Dev: what a climax and a face did, written to a file |

- **Is somebody coming?** `climaxes.Of(who)` answers with a `Timing`, for you as for anybody. Whose climax a heart starts is still said by `SharedClimax`, not here.
- **The sequence is one value that is swapped whole** (`sequence.Now`): its part, who is in it, its pace, the frame held. The UI and the bone update never see half of a change.
- **A speed changed by the recorder or the sequence is given back to the very animation it was changed on** (`SavedSpeed`). Another animation in its place is left alone.
- **No liquid goes through `Plugin` any more.** What flies is `Shots`, `Jets`, `Drool`, `Flood`, `Drips`, `Strings` and `PullOutRope`; what stays is `KeptFluid`, `Puddles` and `Sweeps`. A new one is a class of its own, made in `Plugin`'s constructor, with a step in `Frame.cs`, a row in `Unload.cs`, and its state for pairs if they are to see it.

### 5.87 The legs, on APE

Steps L9c, L10 and L11. Commits `9e9e95a7` to `06e1df3a`. Suites: `Leaning` (with `legs`, on recorded idles), `Crouching`, `LegsDrawn`, `Swaying`. Not tried in the game.

APE works out how somebody squats, kneels or goes up on their toes. `Stances` (`KissLegs.cs`) says what is wanted, keeps it, and draws it.

| What | Where |
|---|---|
| A pose lent to APE, and its moves written back | `StanceReach` (`StanceReach.cs`): `Read`, `Frame`, `Put`; `Back` for a turn of the back alone. A trial gets a copy of the pose and changes nothing |
| Down to a spot (a kiss, a lick, a hand) | `BodyReach.Solve` picks how; `SolvePosture` tries the one that is kept; `Glide` draws the way there and back |
| As far down as the wheel says | `BodyReach.Squat`, `Kneel`, `Rise` |
| What is kept of it for each | `KissStance`: `Choice` (the posture and which way the knees bend), `Glide`, `Contact`, `Knelt` |

- **Feet stay where the animation has them, to the bit.** What bends is above them. Kneeling, the knees rest on the floor and the feet lie behind.
- **A posture is kept as long as it nearly reaches.** Contact is lost at a wider distance than it is gained at, so an idle's sway changes nothing. A new one goes over standing only when the old one can't get there.
- **Start from the bones as the game posed them**: `StanceReach.StartBone`. A paused pose still has our last frame in it; read from there, a body sinks a little more each frame.
- **The height as drawn** (`MatchDrawnHeight`) is `BodyReach.SupportHeight`. What it eases from is `KissStance.Drawn`, one a stance. A measurement that's missing goes in as NaN, never as zero: zero says the feet are drawn where they were left.
- **Between two ways of being down** (a kiss to the wheel, the wheel to tiptoe) it eases from what was shown. No joint may go more than 40 mm in a frame at 60 fps beyond what the animation does; `legs` checks it.
- **The knees are given a distance** (`Stances.KneeWidth`): .185 across upright, .265 sat back on the heels, straight between by the sit, twice its spread for a lick (size one). It follows from the posture alone, so a kept posture keeps it.
- **On the knees the hips come level** (`Stances.LevelHips`, APE's `KneelTarget.LevelHips`), as both knees take the weight, and the back turns the other way so that the chest stays upright. On an idle with the weight on one leg one knee landed up to 235 mm ahead of the other, upright; now 12 mm at most on ten recorded idles. Chest and head sit up to 31 mm from where they were.
- **`HipsLevel` keeps that turn** for the moments a kneel can't be worked out: running off, a stride that lifts a foot too high, a reach the wheel takes over before the knees are down. There `PlaceHips` only puts the hips somewhere, and they'd tilt back in one frame. It's APE's now, as is the way between two placements (`Between`) and the feet eased from the last ones shown to the animation's (`Follow`): `Stances` only says how far. With a hand on something, or drunk, `StandingBody.LegsToPins` has the same knees' distance and level hips.
- **The wheel up from the knees:** first both soles down, then the hips rise, over the same 1.35 s as down. Both at once had the feet catching up with hips that were leaving, at up to 49 mm a frame on the recorded idles. Now it's 36 at most, on the way down.
- **A hand put on something while down** takes the wheel's stance over from where it is (`LeanTakesLegs`). The knees come up, the feet step to it, and it kneels again there. Onto the knees only from the deep squat (`Crouching.SquatDrop`), at any height they are to have there: from anywhere else `Kneel` begins at another height than the one shown. The feet get 1.35 s to come back under the hips, as on the wheel. `Swaying` holds joints to 40 mm and the hips' turn to 2 degrees a frame, from five heights, onto a table, off it and up.
- **Out of GPose** the legs go back onto you in the bone update in which the copy is gone (`GposeSession.StanceMovesRun`), not when the windows are next gone through: by then they had been let go of.
- **A kiss shared between two** is worked out by APE as well. `Kissing.KissShare` asks `BodyReach.Meet` where the two mouths meet, a millisecond a frame, on a copy of both poses (`Stances.KissTrial`): the spot with the least strain on the two together. The posture found goes to each one's stance as `Lean.Shared`. The side-on solver, `LegSolver`, is gone (`32af2a5e`, `4488e421`).

To compare two builds on recorded idles, one recording a run:

```
Leaning.Tests.exe legs-before <old GrabbySlappy.dll> <recording> <new file>
Leaning.Tests.exe legs <recording> <the same file>
```

### 5.88 Breasts: between them, held, milked

Step 6.5m. Commits `8e844d13` to `55184ace`. Suites: `DpsBend`, `Contracts`, `FrameSteps`, `StopAll`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Tits` (`tits`) | `Tits.cs` | A shaft between somebody's breasts: the pace, the bob, their own hands, how low they get, the wait before a climax |
| `GrabTits` (`grabTits`) | `GrabTits.cs` | Both your hands on somebody's: how they move, the heart, what is told to pairs |
| `MilkKey` (`milkKey`) | `MilkKey.cs` | The key that squeezes while held |
| `BreastShape` (`breastShape`) | `Tits.cs`, `GrabTits.cs` | Where they are and how big, on measured skin or by the bones; whose settings count on a shared shaft. The shaft's bender and the hands ask the same one, whichever is posed first |
| `GrabbedBreasts` (`grabbedBreasts`) | `GrabTits.cs` | Who holds whose now. Written by the UI, read by the bone update |

- **Each frame** `UpdateBreastHands` (`Frame.cs`) runs the three one after another: the key adds its squeeze to what the hands have done.
- **A delayed climax is kept for each one it is for.** Two at once both come, and a second press adds nothing.
- `Climaxes` asks `Tits`; `Tits` asks whether somebody is coming through a function, `GrabTits` is asked for its state by one. As classes they would need each other.

### 5.89 Grabbing: the mouse, circles, the preview, slaps

Step 4.6. Commits `8bb65382` to `07d4aad2`. Suites: `SlapQueue`, `HandleScreen`, `ElbowDrag`, `OverlayGate`, `LeanPreview`, `FrameSteps`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Grabbing` (`grabbing`) | `Grabbing.cs`, `ElbowHandle.cs`, `HoldElbow.cs` | The press, the hand buttons, the overlay while the grab key is held, the drag, the slaps that wait, the elbow taken by the mouse |
| `GrabCircles` | `GrabCircles.cs` | What can be taken hold of, and where its circle is |
| `GrabMesh` (`grabMesh`) | `GrabMesh.cs` | The skin under the mouse, kept for a moment, and a hand slid along it |
| `SlapImpacts` | `SlapImpacts.cs` | A slap as it lands: spring, flesh, sound, ring |
| `GrabMath` | `GrabMath.cs` | Strength, directions, which zone belongs with which. No state |
| `MouseOwner` (`mouseOwner`) | `MouseOwner.cs` | Which handle has the mouse. One at a time, or one drag for each hand's button |
| `HandPreview` (`handPreview`), `HandPreviewPlan`, `HandPreviewMeshes` | `HandPreview*.cs` | The ghost of a hand before you click |
| `HandleGhost` (`handleGhost`) | `HandleGhost.cs` | A hand that lights up as its handle |
| `FreeArms` (`freeArms`) | `FreeElbow.cs` | An idle arm swung by its elbow |

- **One handle has the mouse.** A new handle takes it from `mouseOwner` and lets go there; it keeps no "am I dragging" of its own. The button let go ends the drag even if the handle isn't drawn any more. A handle under the mouse stops a grab behind it with `BlockGrab`.
- **The hands' buttons have a drag each** (`TryTakeByHand`): one hand slides along something while the other button takes an elbow. Two of a kind at once there are none.
- **A drag begun by a hand's button ends in one place** (`MouseOwner.LetGo`), and `HandLetGo` says so whatever ended it. `LeanReleased` listens: a hand that slid along something comes off.
- **Nobody outside changes the press.** `grabbing.PressedPart` says what is held; `ForgetGrabPress` ends it without the pull springing back.
- **`Grabbing` has the actor's press as well as yours**, one of the two put by (`SwapPress`). What a pull hangs on asks `MouseOn` or `MousePulls`: those look at both.
- **The preview plans with the same code as a click** (`HandPreviewPlan`, `HandPoser`), on skin of its own.
- Its meshes go round: three of each, a new one only when a reader still has all of them (`HandPreviewMeshes`).
- **Functions still handed in** ask for skin under the mouse (until 4.7) and leaning hands (6.4n). They go when those are classes.

### 5.90 A hand round a shaft, measured

Step A15b. Commits `cf2fbf0f` to `f989e756`. Suites: `Contracts` (`ArmAnew`), `HandSet`, `HandDps`, `Grips`. Not tried in the game.

A hand that closes round something measured is held by APE's `ArmGrasp`; `HandGrasp.cs` gives it the tube and the body.

- **APE draws it all the way**: out, on, over to another grip, back. The plain arm is posed below it, for as long as nothing is measured.
- **A grasp that is lost goes over to the plain arm, eased, and stays there** for the rest of the hold. It doesn't switch to and fro.
- **A grip that ends up inside a body is replaced** (`Regrip`). A pair is told the new one in the same words as before; an older plugin understands them.
- Fingers over or under the shaft are chosen before the palm is turned (`TubeToward`), so a stroke keeps them.
- `HandDps` and sounds ask if the fingers touch, not if the arm is on its way.

### 5.91 Springs, hair, ears and tails

Step 6.5k. Commits `021dd4c6` to `9dfbd9f1`. Suites: `SlapQueue` (springs held and let go), `Skeleton`, `Swaying`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Springs` (`springs`) | `Bodies.cs` | Every part that swings: found with `Of(body, zone)`, moved on once a bone update with `Step` |
| `BoneSpring` | `Bodies.cs` | One of them |
| `LooseChains` (`looseChains`) | `LooseChains.cs` | Hair, ears and tails: which bones, where a hand holds them, how far they bend towards it |

- **A spring is told what happens to it**, its fields can't be set: `Grab` (pressed together), `Pull` (where to), `Hold` (both), `BendFrom` (which way is out), `Squeeze`, `LetGo`.
- **A spring nobody holds any more is let go by `Springs.Step`**, which looks each time who still has a hand on it: yours, a pair's, or the mouse. Whoever takes a hand away needn't think of it.
- Springs are physics, not posing: they stay here. What a hand or arm does is APE's.

### 5.92 Leaning on tables and walls, drunk and on caffeine

Steps L16 and L17. Commits `cf4c3ff5` to `25a1d961`. Suites: `Swaying` (with `surfaces`, on recorded idles), `LegsDrawn`, `LeanPreview`. Not tried in the game.

- **One solve for the preview and for the body.** `SurfaceBody.cs` gives APE the planted feet, where the hands lie, the sway and the turn of the hips together. What the ghost shows is what you get.
- **`StandingBody` keeps each body's step, legs and feet** over the frames. `LeanStep` says when a foot goes. Legs are solved once a frame, from the hips as they are after sway and turn.
- A knee leaves the floor only once the feet carry the weight. Long strides take longer than short ones.
- **Where to stand and how to get there is APE's** (lane `solve-standing`, `3239d88f`, `a35f5e5f`). Here is what the scene wants: whether to step at all (`LeanStandsFor`), what stands in the way (`LeanStop`, `LeanWall`), when a foot goes and how fast (`LeanStep`, `LeanFoot.Go`).
- **A hand left across them as they turn away comes down slower** (`LeanHand.Falls`, `10342298`). It has the longest way, round with the body: at the pace of the others it went 4.5 m/s, now 2.4.

| Asked | By | APE |
|---|---|---|
| Where to stand so that both shoulders reach | `LeanMath.LeanPlace` | `BodyReach.StandFor` |
| How far they are turned past what the arm can do | `LeanMath.LeanPast` | `BodyReach.RoundPastArm` |
| What the legs still give after the back | `LeanMath.LeanFor` | `BodyReach.TipFromAnkles`, `FinishReach` |
| Which foot goes next, and where it is on its way | `LeanFeetOn`, `LeanFoot` | `BodyReach.NextStep`, `Step` |
| The hips over the feet | `LeanHipsOn` | `BodyReach.HipsBetween`, `MotionMath.Spring` |
| One heel up, on caffeine | `Jittery` | `BodyReach.LiftHeel` |

`LeanStance.Yaw` is in degrees (pairs are sent it), APE's `StandPlace.Yaw` in radians: go through `LeanStance.Place` and `Of`.
- No joint goes more than 40 mm a frame at 60 fps beyond the animation; `surfaces` checks ten cases on each recording.

To compare two builds, one recording a run:

```
Swaying.Tests.exe surfaces-before <old GrabbySlappy.dll> <recording> <new file>
Swaying.Tests.exe surfaces <recording> <the same file>
```

### 5.93 Holding hands, following, dragging by the tail

Steps 6.9b, 6.3j and 7.3h. Commits `4dbb256e` to `ce76a2b8`. Suites: `Movement`, `PassedOut`, `Gone`, `StopAll`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `HandInHand` (`handInHand`) | `HandHolding.cs` | Who holds hands with whom, and how the hands lie |
| `HoldHandsKey` (`holdHandsKey`) | `HoldHandsKey.cs` | The key and the command: with whom, and whether it is on |
| `Following` (`following`) | `WalkWithPair.cs`, `FollowNatural.cs`, `LeadSwap.cs` | You walk after a pair or are led by one; `Tick` decides once a frame |
| `WalkSync` (`walkSync`) | `WalkWithPair.cs` | What of it pairs are told, and what they say |
| `TailDrag` (`tailDrag`) | `TailDrag.cs` | Somebody pulled along by the tail |

`Leading` stays the one place that knows who leads whom (5.83).

### 5.94 A sign's hands moved by hand

Step 6.8e. Commits `d32c46ea`, `a5e6a738`. File `SignEdit.cs`. `SignEdits` keeps the changes, for you and for somebody in your shot, and saves them once the drag is over. `SignHandles` draws the handles and takes the drag. Whose sign it is goes in as a `SignEditTarget`; neither looks for "the one being edited" itself.

### 5.95 A hand that strokes: HandDps

Step 6.5o. Commits `7a3230a2` to `d0caebf7`. Suites: `HandDps`, `ToyStrokes`, `Grips`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `HandDps` | `HandDps.cs` | The strokes of every hand: begun, moved on, ended |
| `DpsFingers` (`dpsFingers`) | `HandDps.cs` | Answers about somebody's body: whose fingers are in, at what |
| `HandDpsEdit` (`handDpsEdit`) | `HandDpsEdit.cs` | The handles for it |

- **A hand's pickup and its movement are one phase, hand after hand.** The second hand follows the first one's phase of this frame, so the two loops can't be merged or swapped.
- Voices and the DPS window read the same `scene.Strokes`. `FingersIn` is true only when the fingers have arrived.

### 5.96 Actors and GPose

Steps 6.7d and 6.7e. Commits `70db2660` to `2e1c12f0`. Suites: `OwnObjects`, `PoseCompare`, `Gone`, `HandSet`, `Presence`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Actors` (`ownActors`) | `Actors.cs` | Your spawned actors: the list, whose turn it is, making and sending away |
| `ActorsPanel` | `ActorsPanel.cs` | Their drawer. It changes nothing itself, it calls `Actors`, `Crouching`, `PosedDps` |
| `GposeSession` (`gposeSession`) | `GPose.cs` | Going into GPose and out: who becomes whom, what is carried over, scenes |
| `GposeWindow` | `GPose.cs` | The window |
| `PoseExport` | `GPose.cs` | Writes a pose file, off the frame |

- **All four ways an actor can go end in one place** (`Actors`): its hands first, then its grab and the swing of its elbow. The next one at the same address inherits nothing.
- **Hands, leashes and DPS carry themselves over** into GPose and back (`Holds.IntoGpose`, `OutOfGpose`); `GposeSession` only says when.
- Who is whose copy is asked of `Presence` and kept for one phase of a frame.

### 5.97 The leash by mouse, and undressing

Steps 6.3m and 6.1i. Commits `6c1ca250` to `d2c6f0bc`. Suites: `Gone`, `HandleScreen`, `Camera`, `Contracts`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `LeashMouse` (`leashMouse`) | `Leash.cs` | Every click, drag and wheel turn on a leash. One button history, sampled each frame even if somebody else has the mouse |
| `SkinSpotPicker` | `LeashSpot.cs` | The nearest spot of skin under the mouse. Clips, clamps and minions give it their own reach and depth |
| `Undressing` (`undressing`) | `Undress.cs` | Which piece is which, what was taken off, putting it back |
| `UndressControls` (`undressControls`) | `Undress.cs` | The key, a pair asking, your yes or no |

### 5.98 Two who kiss

Steps L12 and L13. Commits `8be528cf` to `28a34a6e`, `0a32f752`. Suite `Leaning` (`SharedKiss`, on recorded idles). Not tried in the game.

- **Where two mouths meet is worked out for both at once** by APE, with both chosen stances kept. The lips end 2 to 5 mm apart, at every height that was tried from 0.6 to 1.6.
- `Stances` (`KissLegs.cs`) holds each body's posture over the frames; `KissShape` has the sums that are only about a kiss. `LegSolver` is gone.
- **Knees on the floor keep a set width:** 185 mm upright, 265 mm sitting on the heels, times your size. The hips are level over them, also on an idle with the weight on one leg (5.87).

### 5.99 Skins: one reading for everybody

Steps M9 to M16. Commits `e731d48b` to `4b3df3e5`. Suites: `SkinKeeper`, `SkinSurface`, `Contracts`, `Gone`, `ToysOnBodies`, `HandSet`, `FrameSteps`. Not tried in the game.

What somebody wears is opened once, by APE's reader. Points, surface, ghost, mouth, the body view, partial undressing, the shaft's thickness and the bodies' measuring all take it from there. `MdlReader` and `ModelShelf` are gone. Who has a skin and for how long is in [5.16](#516-skins-and-measured-bodies).

| Class | File | What |
|---|---|---|
| `SkinLibrary` | `SkinLibrary.cs`, `SkinReading.cs`, `SkinSurfaces.cs`, `SkinBaseHands.cs` | Takes the wishes, reads, gives out. `ModelReader` is the one reader, `OpenModel` opens a single file with it |
| `SkinLibrary.CrowdOutfits` (`Outfits`) | `SkinLibrary.cs` | Lends the same outfit to the measuring and to `PenisMeasure` |
| `SkinLibrary.Inspector` | `SkinReading.cs` | The body view's picture. Works with measurements off |
| `SkinDraw` | `SkinReading.cs` | One drawn character: who, where in the list, which draw. `Current()` says whether it still is that one |
| `WornLooks`, `WornLooks.Generation`, `WornLooks.Files` | `WornLooks.cs` | Who is looked at when; one draw of somebody; the files it was read from |
| `ModPaths` | `ModPaths.cs`, its calls in `ActorPlugins.cs` | Which game path each drawn file stands for, and which collection draws somebody, a temporary one too |
| `SkinCloud`, `SkinCloud.BuiltSurface` | `SkinCloud.cs` | What was read; its surface with the point map and the arrays for picking and landing |
| `SkinRaces` | `RaceDeformer.cs` | The game's own steps from race to race. Only for pairs and saved spots |

**How a skin comes about:**

1. `RequestSkin` and `RequestSurface` only note a wish. The step `tidy skins` takes the wishes, once a UI frame.
2. The drawn character is copied there.
3. Once the draw is 100 ms old, the step `skin paths` asks Penumbra what the files are, for one person a tick.
4. A worker opens the outfit, another piece of work makes the points.
5. The next `tidy skins` gives it out, if the person, the draw, the collection and the files are still the same. If not, it is thrown away and read again.

**When it goes wrong:** a draw whose reading threw isn't read again for 15 s, nor measured; a ghost's hands have a rest of their own, the skin stays (`aab04d2e`). If a model couldn't be opened though its file is there, the skin is in use without it and the same draw is read again after 4 s, three times at most (`bdfab530`). `WornLooks.Generation` keeps both, so a redraw starts anew.

**Threads:**

- **`Skin(actor)` can be asked on any thread.** It is null while there is none, while it is being read, and from the moment their draw is seen to have changed.
- **Wishes, looks and giving out are for the game's thread only.** `WornLooks` has no lock.
- **A worker never calls the game and never waits for its thread.** All it may ask of Penumbra is `ModPaths.ResolvePaths`, by collection. Calls about a character stay on the tick.
- **What a worker has made is read only once its task is through,** by the tick (`Resolve`) and the UI frame (`Publish`), never the other way round.
- **A skin given out doesn't change.** Two things are swapped in whole: `Built`, the surface, and `Ghosts`, the ghost's meshes. Take each once and go on with what you took: the next look may find another one or none.
- The arrays in `BuiltSurface` and `PickScratch` are made ahead and belong to the frame. No worker uses them.

**Rules:**

- **Keep or send a spot at rest by `WireRest`, never by `Rest`.** APE shapes the skin as the game draws it, the old sums didn't quite. Saved spots and pairs on older versions still go by the old place. `ToWire` and `FromWire` turn one into the other, `RestNear(..., wire)` looks for the nearest point by either.
- **Something kept from a skin** is made on `SkinPrepared` and dropped on `SkinDropped`. The bone update then finds its arrays ready.
- **Compare `Worn(actor)` only with another `Worn(actor)`.** Once the outfit has been read it tells what is in it, so the same clothes after a redraw get the same skin back without a reading.
- **Which collection draws somebody** is asked with `SkinDraw.Collection()`. `GetCollectionForObject` names the one assigned, also while a temporary one draws them. Only partial undressing needs both.
- **A model file can supply several pieces.** Go by the slot, not by the file's name: each slot has its own hidden parts.
- **A hold keeps the skin it was clicked on** (`Spot.ClickedCloud`), also once there's another. For the spot on today's skin take the nearest point to the clicked one's `Rest` and `RestNormal` (`Arms.SkinNearest`), as `ArmTold` and `PointUnder` (`PartialUndress.cs`) do.

How far each kept point moved with the new shaping, measured on 36 recorded outfits (`tests/Contracts`, `skin <folder>`): on 31 no point by more than 1 mm, on the other five at most 3.1 mm.

### 5.100 The hands

Step 6.9a, and `Interaction.cs` split. Commits `44d24d9d` to `6c6ec2e4`. Suites: `HandSet`, `HandDps`, `SlapQueue`, `Grips`, `Contracts`, `FrameSteps`, `StopAll`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `HandModes` (`handModes`) | `Hands.cs` | The hand lock and the up and down mirror, with their keys |
| `HandPlans` (`handPlans`) | `Hands.cs` | Which hand takes what, and whether it reaches. Begins nothing itself |
| `HandGrips` (`handGrips`) | `Hands.cs` | How a hold begins and where its part is in this frame |
| `HandGrabs` (`handGrabs`) | `Hands.cs` | Begins a grab with your hands, a test hold, ends one from the window |
| `LiveHands` (`liveHands`) | `Hands.cs` | Poses everybody's hands in the bone update |
| `MouthHands` (`mouthHands`) | `MouthHands.cs` | Whose hands wait for a mouth, their body readied for them, and the hands put on after it |
| `HandReach` (`handReach`) | `Hands.cs` | Lets go of what is out of reach and takes it again |
| `HandFrame` (`handFrame`) | `Hands.cs` | Which bones the hands posed in this frame. The phone and the other arms start from there |
| `HandOverlay` (`handOverlay`) | `Hands.cs` | What the debug drawing shows |
| `SlapSwing` | `SlapSwing.cs` | One slap: its times and the arm's way |
| `SlapBack` (`slapBack`) | `SlapBack.cs` | A locked hand that slaps goes back to where it was |
| `RestingHands` (`restingHands`) | `DpsRestHands.cs` | Free hands resting on the other one in a DPS |
| `StrokeFollow` (`strokeFollow`) | `StrokeFollow.cs` | A held shaft lifted with the hand, and the hand after it |
| `HandDemo` (`handDemo`) | `HandDemo.cs` | `/slappy hand demo` |

`Interaction.cs` had seven classes that have a file each now, moved as they were:

| Class | File | What |
|---|---|---|
| `Grabbing` (`grabbing`) | `Grabbing.cs`, with parts in `ElbowHandle.cs`, `FreeElbow.cs`, `HoldElbow.cs` | Clicks, drags, slaps |
| `Press`, `Target` | `Press.cs`, `Target.cs` | One button held down; what is under the mouse |
| `GrabCircles` | `GrabCircles.cs` | The circles to grab by |
| `GrabMesh` | `GrabMesh.cs` | Grabbing by the skin, and sliding along it |
| `SlapImpacts` | `SlapImpacts.cs` | What a slap does as it lands |
| `GrabMath` | `GrabMath.cs` | Sums about a grab |

`Interaction.cs` is a class of its own since (5.111). `BreastGrips` is gone: `Tits`, `GrabTits` and hand holding take `HandGrips` and `HandGrabs`.

- **The ghost and the real grab are planned by the same method,** `HandPlans.TryPlanHands`. What the ghost shows is what the click does. A new condition goes in there, not beside it.
- **The hand lock is changed through `HandModes` only.** `ToggleLock` is the key and the status bar, `Unlock` lets everything go, `SetLock` is for GPose, which lets go of nothing. A press in combat counts as used up: the key has to come up first.
- **Bones the hands posed are claimed with `handFrame.Claim`.** Whoever poses later in the frame begins with `StartAfterHands` and ends with `RememberAfterHands`, or the hands' pose is taken for the game's.
- **Hands a mouth moves are put on once, after it.** A set waits (`MouthHands.Wait`) if a mouth moves its owner or somebody it holds, or if it holds somebody whose own set waits. What the body does for the hands (`ReadyHandSet`: legs, bow, turn) is done once: at the hands' usual step, or inside the lean when the mouth has those legs. `MouthHands.Apply` then solves the arms on the bodies as they are now, never as they were drawn last. Suite: `KissHands`.
- **Hands put off until after a kiss are for this frame only.** The step before the hands clears them (`MouthHands.Forget`), also while the hands rest after an error.
- **`SlapSwing` moves its own time on,** nobody else sets it. `UntilHit` says how long until it lands.
- The notes that say that hands are locked or mirrored: [5.82](#582-statusnotes-and-serverinfobar).

### 5.101 The settings window

Step 7.3i. Commits `d3d23607` to `ef88438c`. Suites: `Contracts` (settings and their names), `SettingsStore`, `ModOptions`, `PluginStarts`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `OptionsWindow` | `OptionsWindow.cs`, `SettingsBrowser.cs`, `SettingsCatalog.cs`, `PluginLinks.cs` | The window: the list of settings, the search, what one row looks like |
| `DpsPages`, `DpsDropdowns` | `OptionsWindow.cs` | The DPS sections, one method each, and which of them is open. The window for a hand's DPS shares the second |
| `DpsShaftPage`, `DpsSpotPage`, `DpsPosePage` | `OptionsWindow.cs` | The editors for the shaft, the spots and GPose |
| `UndressPage`, `Wearables` | `OptionsWindow.cs` | Undressing; what clothes there are, also for warming up and for cages |
| `FaceRows` | `OptionsWindow.cs` | The rows for faces |
| `DpsProfiles`, `HoleSeeThrough` | `DpsWindows.cs` | Whose DPS settings are edited; seeing through to a hole meanwhile |
| `PluginLinks` (`pluginLinks`) | `PluginLinks.cs` | Which other plugins are there |

- **No page knows `Plugin`.** Each is handed what it shows and changes.
- **A new DPS section** is a method in `DpsPages` and a row in its table (`DpsSections`), with its number, its title and what resets it. The numbers stay as they are: the catalogue goes by them.
- Setting a key and drawing it are still `SettingsWindow`'s.

### 5.102 LetGoOfAll

Step 6.3n, `9bff8fb6`. Suite: `StopAll`, which holds the order. Not tried in the game.

`LetGoOfAll` (`letGo`, `LetGoOfAll.cs`) is what the let go key, `/slappy stop`, Stop All, switching off and logging out run. It has the key, the count that pairs are told, and the two seconds in which you walk with nobody.

- **Something new that goes on with you gets a `letGo.Add` line** in `Plugin`'s constructor, at its place in the order, and a line in `tests/StopAll/order.txt`.
- One that fails is logged and doesn't keep the others from letting go, nor pairs from being told.

### 5.103 Hands on tables and walls

Step 6.4n. Commits `912ceb4f` to `f69ef1fb`. Suites: `LeanPreview`, `Leaning`, `Swaying`, `LegsDrawn`, `SurfaceLook`, `SlapQueue`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `Leans` (`leans`) | `Leans.cs` | Which hands rest on something, yours, an actor's and pairs', and what of it is sent |
| `LeanHand` | `LeanHand.cs` | One resting hand. It alone changes its state: held, sliding, let go of |
| `LeanPicker` (`leanPicker`) | `LeanPicker.cs` | What the mouse points at, and the click that puts a hand there |
| `LeanPlans` | `LeanPlans.cs` | Whether and how a hand gets there, tried beside the frame |
| `LeanPoses` | `LeanPoses.cs` | The hand's shape on a table, a wall or a rail |
| `LeanView`, `LeanPreview`, `LeanHandles` | A file each | What the depth picture shows; the ghost; the handles to turn and move it by |
| `LeanFrame` | `LeanFrame.cs` | The step `leans and tipsy`: slides, lets go of what is out of reach |
| `LeanAgain` | `LeanAgain.cs` | A leaning hand that goes to a cup, a lighter or a slap and comes back |
| `LegHandles`, `LegPose` | `LegHandle.cs` | The handles for feet and knees |

- **`Leans` knows no pickers, plans or windows.** They ask it, and tell it through its methods. What ends the mouse's drag is `MouseOwner.HandLetGo`.
- **A hand is slid for the one whose hand it is.** `LeanFrame` asks who the drag belongs to, which can be an actor. An actor's hand stays where it was put when the button comes up.
- **APE works out the hand and the arm**: the fingers' bends on what's seen (`HandShapes.Close`, `LayThumb`), how the open hand lies (`FlatHand`), the elbow's swing off an edge (`ArmPlacer.EdgeSwing`), how far a hand slides to stay in reach (`SlideIntoReach`, `KeepInReach`) and where the shoulder goes with the body (`BodyReach.ShoulderAfter`). Here are only the numbers of this scene: how far each link closes, the fan of the fingers, where a palm's middle is.
- **`LeanElbow` takes `EdgeSwing`, not `ClearEdge`.** `ClearEdge` keeps a swing that still clears, so the elbow would come down up to 9 degrees elsewhere than it went up. The easing and the user's own swing stay here.
- **A hand goes back along a rail as far as the arm gets, without steps.** It used to go in tenths of the way, up to 12 mm behind.
- **`LeanStep` and `LeanSlides` still say when**: which foot goes, how long it takes, when a hand is out of reach and where it was put. `LegHandle` only limits a drag of the mouse.

### 5.104 What other plugins ask for

Step 7.2b. Commits `7eadae92` to `1b410163`. Suites: `Contracts` (names, signatures, answers), `FrameSteps`, `LineUps`. Not tried in the game.

`Ipc` (`ipc`) translates and nothing else: it checks arguments, calls an owner and packs the answer. The gates themselves are `IpcGates`' ([5.35](#535-ipcgates-what-other-plugins-can-call)).

| Class | File | What |
|---|---|---|
| `Ipc` | `Ipc.cs`, `IpcFields.cs`, `IpcGpose.cs`, `IpcAlign.cs`, `IpcLive.cs` | Registers the gates; the fields other plugins can read and set; tells them of changes once a tick (`ipc changes`) |
| `GposeLinks` | `GposeLinks.cs` | Everything between two actors in GPose as one list: DPS, carrying, held hands, leashes |
| `GposeActors` | `GposeActors.cs` | An actor's settings, measured spots, climax and crouch |
| `ExternalTiming` | `ExternalTiming.cs` | Whether another plugin sets the time or poses a pair. `AnimationSync` and `PosedDps` ask it |
| `Consents`, `DpsCommands`, `DpsFrame`, a part each | `DpsLive.cs` | A DPS another plugin starts live: the question, the start and end, each frame |
| `SceneAligns`, `ClimaxHearts`, a part each | `SceneAlignPoints.cs`, `HeartRequests.cs` | Points measured for lining up; the heart pressed from outside |

- **A new gate** is a line in `Ipc` and a method on the owner. The owner knows nothing of JSON, names or versions, and what it does is what the windows do.
- **A change is told by `IpcSettingsChanges.Touch`,** which is all that others know of the IPC.

### 5.105 Picking on the skin, and landing on it

Step 4.7, and the solvers' lane S4. Commits `4bbc07be` to `211bc1b6`. Suites: `SkinSurface` (APE's own checks, run from here too), `SkinKeeper`, `HandSet`, `HandDps`, `Skeleton`, `Replay`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `SkinPicker` (`skinPicker`) | `SkinPoints.cs`, `SkinSurfaceGame.cs` | What part of whom is under the mouse, on the points or on the surface |
| `SkinLanding`, one for the real hands, one for the ghost | `SkinTrack.cs`, `SkinSurfaceGame.cs` | Where on the skin a hand comes down, slides to and how deep the palm sits |
| `SkinPoints`, static | `SkinPoints.cs` | Where a skin's points are in this frame |
| `SkinDots` (`skinDots`) | `SkinPoints.cs` | The debug drawing |

- **The surface itself is APE's:** `Ape.SurfaceMesh` and what goes with it. The copies `SkinSurface.cs` and `HandWay.cs` are gone (992 and 142 lines). Something the surface can't do yet is added in APE.
- **A palm's measured depth** is kept by skin and by the setting `FlipPalm`.
- `tests/run.ps1` runs APE's offline checks beside ours, by the names `Ape.<group>`.

### 5.106 The main window

Step 7.3j. Commits up to `47324a1f`. Suites: `Contracts` (the tiles against the keys and commands, DPS settings that can be reset), `StopAll`, `PluginStarts`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `SettingsWindow` | `SettingsWindow.cs` | The window itself: its size, position and title |
| `MainPanel` | same | The sections and their layout. Draws, decides nothing about a feature |
| `MainTiles` | same | One table of every tile: its icon, text, key, command and what it does. The Quick Bar reads the same one |
| `RightNow` | same | What goes on right now, a row for each, and how each is ended |
| `InteractionStop` (`interactionStop`) | same | STOP ALL, for the button, the key and the command |
| `KeyBindings` | same | A key shown, set and cleared in a window |
| `DpsPanel`, `DpsButtons` | `DpsPanel.cs` | The DPS row and panel. The buttons are shared with the toy window, the hearts and the intro |

- **A new tile** is one row in `MainTiles`. The Quick Bar has it at once.
- **A new thing that can go on** gets a row in `RightNow` and an entry in `LetGoOfAll` (5.102), so STOP ALL ends it.

### 5.107 Chains that swing: simulation here, geometry in APE

Solvers' lane S24. Commits `38793814`, `4953e591`. Suites: `Skeleton` (`Chains.cs`: old sums against new), `SoftSpacing`, `ShaftsDrawn`. Not tried in the game.

`Bodies`, `Physics`, `LooseChains`, `Dangle`, `TailFit`, `TailDrag` and `PenisSoft` keep their springs: weight, damping, what drives them, what they remember. Everything about where a joint may go is asked of APE:

| Asked | APE |
|---|---|
| A joint within its ranges, a dangling knee's side | `JointLimits.ClampRotationVector`, `KneeDirection`, `Clamp` |
| A line bent so that a spot on it comes to the hand, a spot along a line | `PinSolver.BendAt`, `PathPoint` |
| A soft arc that clears what lies under it | `PinSolver.ClearArc` |
| Pushed out of balls, legs and skin | `Clearance.Separate` with `Sweep`s |

`TailFit` keeps its own weighting of the rings round a tail: APE's `Ring` needs six samples and weights them by their square, a tail often has fewer.

### 5.108 Strokes, a shaft's bend and the chest: goals here, sums in APE

Solvers' lanes S21 and S17. Commits up to `3eca0dca`. Suites: `DpsBend` (`DrivenChains.cs`, `Chest.cs`: old sums against new), `ShaftsDrawn`, `HandDps`, `OwnClimax`, `Crouching`. Not tried in the game.

| Asked | By | APE |
|---|---|---|
| How far the grips lift the shaft | `StrokeFollow` | `PinSolver.FitAxis` |
| A shaft bent along a line with rounded corners | `ShaftPath` | `PinSolver.FollowPath`, `PathPoint` |
| The wrist following a pulse, a breast held | `StrokeFollow`, `Tits` | `ArmPlacer.ReachPalm` |
| What Customize+ changed, applied and undone | `ShaftAfter` | `MotionMath` |
| How low to crouch for a drop | `Tits` | `BodyReach.LevelForDrop` |

- **Whoever wrote an arm this frame moves it again.** A measured grip still counts for the lift, but its arm is the grasp driver's (`Grip.ByGrasp`). Two writers on one arm bent it twice.
- Which bits of skin count as a breast's middle stays here: it picks among measured points, APE only does the sums.

### 5.109 Slaps, blows, shared hands and dragged elbows

Solvers' lanes S20, S22, S23. Commits `5c851eb1`, `0385e2c4`, `383f62c9`. Suites: `Impact` (new: 1,200 slaps, blows and 40,000 shared spots, old sums against new), `ElbowDrag`, `SlapQueue`, `Sparring`, `HandSet`. Not tried in the game.

- **A slap** (`SlapSwing`): times and amounts are here, the joints are `ArmPlacer.Strike` once and `StrikeMoves` each frame. `Before().Travel` counts in seconds of each joint's speed at the hit, not in radians.
- **Two hands that meet** (`HoldPoses.Meet`, `HandHolding`, the kiss): `BodyReach.SharedPoint`. `ordered: false` when both people must work out the same spot by themselves. `ordered: true` ends within the second one's reach. How far apart they stand for it is `BodyReach.ApartFor` and `ApartAtMost`; the closest and widest allowed are `HandHolding`'s.
- **Whether a hand gets to a spot, crouching for it too** (`HandReaches`): `BodyReach.InReach`.
- **A dragged elbow** (`ElbowPulls`): `ElbowSolver.Projected` finds the angle. It gets the matrix from the model to the picture and the picture's size. Keep the angle that was asked for. Reading it back from the drawn elbow makes it creep.

### 5.110 The phone

Steps 6.6j, 6.6k and 6.1l. Commits up to `873418e2`. Suites: `PhoneArm`, `PhoneCamera`, `PhoneCrowd`, `HandSet`, `Swaying`, `SupportLog`, `Fluids`. Not tried in the game.

| Class | What |
|---|---|
| `Phone` (`phone`) | Whether it's out, its mode, whose hand has it, what pairs are told |
| `PhoneCamera` | The only one that writes to the game's camera for it, and the limits it gives back |
| `PhoneBodies`, `PhoneHolder` | What each holder's body keeps from frame to frame |
| `PhonePoser` | What the arm, the stick, the chest, the head and the legs are asked to do. How they get there is APE's |
| `PhoneToolbar` | Draws |
| `Doings`, `SupportSessions` | What went on, for the support log; its files and header |

- **Ask for a mode with `WishMode`.** The camera's update applies it, so that arm and picture change in the same frame.
- **What is kept per holder goes into `PhoneHolder`** and goes with it. Ten maps by address were that before, and some outlived the phone.
- The toy remote puts away only the phone it took out itself (`PutRemoteAway`).
- Whoever is made after the phone gets `Phone`, not functions.

**Wishes here, sums in APE** (solver lane S11; `PhoneArmSolver` and `PhoneHeadSolver` are gone):

| What | Decided here | Worked out by APE |
|---|---|---|
| Hips, back | When they may turn, at which pace | `HeadSolver.ShareYaw`, `BodyReach.PlaceHips` and `TurnBack` |
| Chest toward the lens | Its share and the most it turns (`PhonePose`) | `HeadSolver.Predict` |
| Neck and head, the crowd's too | What to look at, how much of it (a kiss or a DPS has the head) | `HeadSolver.Look` |
| Eyes | The most they turn; none with eyes rolled back | `HeadSolver.Eyes` |
| Arm of the fitted grip | Where the phone goes, the grip | `PinSolver.SoftDistance`, `ArmPlacer.ComfortableSwing`, `ElbowWay` |
| Fist round the stick | Where the grip goes (`StickArm`'s table), the swing | `ArmPlacer.FitAxis` |
| Wrist and arm turned by hand | The degrees | `ArmPlacer.Adjust` |
| Your arm out of your own picture | The lens and the picture's shape | `ArmPlacer.OutsideView` |

- **The arm out of the picture is shown, not real.** The phone in the hand, the camera's pivot and what pairs are told go by the real grip, taken before `KeepArmOutOfShot`. Don't take any of them from the bones after it.
- **`OwnArm` is the only place that knows APE's arm frame**: X out to the phone hand's side, .46 m long. It is a mirror for the right hand, so only directions and spots go through it, never a turn.
- `OutsideView` keeps last frame's answer in `ownArm`. More than five frames without it and it starts anew. Between two arms about as good, rounding alone decides: two builds can differ by centimetres for a moment without anything being wrong. `PhoneArm`'s `frames` with a nudge shows how much of a difference is that.
- `PhoneHolder.Face` is one `GazeHistory` for a person, handed over from the crowd's when they take their phone out. Ask for it with `FaceOf`; it goes on easing while something else has the head.

### 5.111 What was left over in Plugin, first part

Step 7.4b. Commits `67613ed6` to `420b92be`. Suites: `Contracts`, `FrameSteps`, `StopAll`, `PairEmotes`, `Movement`, `ToysOnBodies`, `HandSet`. Not tried in the game.

| Class | What |
|---|---|
| `FaceReasons`, `IdleWearers` | What each face goes by; who may wear an idle face, and which |
| `IdleFaceWindow` | The Face window |
| `ArmsHeldBack` | Puts an arm past its limits back. The limits and the sum are APE's `JointLimits` |
| `Interaction` | The grab keys and the mouse, frame by frame |
| `PairEmotes`, `ToysOnBodies` | As before, asking their owners directly |
| `StatCounts` | The statistics: counted, reset, read, written |
| `Whereabouts`, static | On duty, in PvP, in a cutscene, the world loaded |
| `BodyCommands`, `NamedCommands` | Typed commands about your body; those that take a name |
| `HandSpares` | Lists and sets lent to the hand posers for a moment. Given back with `Back`, which empties them |

- **A new count** is an `int` in `Settings` whose name begins with `Stat`, raised with `statCounts.Count(ref ...)`. Writing and resetting find it by that name.
- **Something that must follow an NPC onto its copy** goes into the `Moved` lambda handed to `Companions` in `Plugin.cs`.
- **A new command:** about the body in `BodyCommands`, one that takes a name in `NamedCommands`, one of a feature in that feature.
- **How far an elbow or shoulder goes** is changed in APE. `ArmsHeldBack.Room` is only how far past that an arm may be before it is held back.

### 5.112 Dev, tuning, intro and statistics

Step 7.3k. Commits `1c3a552b` to `9a41e5af`. Suites: `Contracts`, `PluginStarts`, `FrameSteps`. Not tried in the game.

| Class | What |
|---|---|
| `DevKey` | Whether the dev key is in, whether tuning is allowed. Asked here, never of `Plugin` |
| `DevWindow`, `DevPanel` | The window; its tabs |
| `PhoneDevPage`, `SignsDevPage`, `TestCopyPage`, `LeashDevPage` | One feature's tab, in `<Feature>Dev.cs` beside the feature |
| `TuningWindow`, `HandTuning` | A part's numbers; the hands' test mode |
| `IntroWindow`, `StatsWindow` | As before, with the classes they use |

- **A feature's dev tab** is a class in `<Feature>Dev.cs` that is given what it uses, and one line in `DevPanel`. No feature opens a field for the dev window.
- **A new number of a part** is a row in `ZoneNumber.All` (`Physics.cs`). The tuning window draws it by itself.

### 5.113 Props put down, thrown and played with, their window and bubbles

Steps 6.4o, 6.4p, 6.4r, 6.4s and 6.4q as far as it needs no game. Commits up to `5adc7eef`. Suites: `Props`, `PropTake`, `PropModels`, `Tumble`, `Garbage` (a scene with eight props). Not tried in the game.

| Class | File | What |
|---|---|---|
| `PlacedProps` | `RpPlaced.cs` | What stands somewhere: putting down, moving, picking up, who is how near |
| `PropGhost` | `RpGhost.cs` | The preview while placing |
| `PropHandles` | `RpGhost.cs` and others | The handles on a prop in the hand |
| `Throwing`, `PropFlights` | `RpThrow.cs`, `RpTossing.cs`, `RpTumble.cs` | Aim, throw, flight, fall. What a flight remembers is kept here, not on the prop |
| `TumbleMap` | `RpTumble.cs` | Floors and walls for a flight |
| `BallGame` | `RpBallGame.cs` | Baskets, darts, dribbling, who scored: one record per flight |
| `PropsWindow`, `PropBubbles` | `RpWindow.cs`, `PropBubble.cs` | The window; the menus over a prop |
| `PropGround` | `RpMore.cs` | What is under a prop |

- **Who may be hit** is asked of `Consents` (`MayHit`), apart from who may catch.
- **What a prop remembers while it flies, burns or lies** belongs to the class that does that, by the prop's number, and goes when the prop goes. Not a field of `RpItem`.
- **Models are made before those who show them:** phone, toys, leashes and liquids are given `PropModels` itself.

### 5.114 The Quick Bar

Step 7.3e. Commits `1f96b15b` to `f7985ad5`. Suites: `Contracts` (209 actions, ids and order, `quickbar.txt`), `FrameSteps`, `PluginStarts`. Not tried in the game.

| Class | File | What |
|---|---|---|
| `QuickCatalog` | `QuickBarCatalog.cs` | The list features add their buttons to; finds one, names it, does it |
| `QuickTiles`, `QuickProps`, `QuickSigns`, `QuickFaces`, `QuickDps` | same | One feature's buttons each |
| `QuickBar` | `QuickBar.cs` | The kept settings, the draft while they are open, what is dragged. Other windows know only this one |
| `QuickBarView` | `QuickBar.cs` | Draws, moves, takes presses |
| `QuickBarWindow`, `QuickPickWindow` | `QuickBarWindow.cs` | The settings, the picker |

- **A feature that wants on the bar** makes a `QuickSource` and gets a `quickCatalog.Add(...)` line in `Plugin`'s constructor. The order of those lines is the picker's.
- **A new tile, prop, sign or face is on the bar by itself** and needs its line in `tests/Contracts/quickbar.txt`. An id in there never changes: it is saved.
- `Now` is read every frame. What costs something goes into the source's `Glance` (ten times a second at most).
- An id with something in it that the user wrote gets a `LogName`.

### 5.115 Leash and carrying: wishes here, bending in APE

Solvers' lanes S13 and S19. Commits `0729be1a`, `e3cd8214`, `61d9aaa5`, `29302e74`. Suites: `Leaning` (90 ways of carrying written down by the old build, two hands at once), `Ropes`, `HandSet`, `Skeleton`, `Scene`. Not tried in the game.

| Asked | By | APE |
|---|---|---|
| The body bent toward a pull | `LeashArms`, `Leash.cs` | `BodyReach.BendToward` |
| The carried one's seat on the palms, two trunks apart | `CarryPoser` | `BodyReach.Align`, `Clearance.Separate` |
| A palm on its spot, facing it | `PalmTo` in `CarryPoser` | one `ArmPlacer.ReachPalm` |
| Legs and back for hands that reach low or high | `HandsLegs`, `StanceReach` | `Solve` with a `ReachGoal` for each hand, `BodyReach.BendBack` |

- **Never average two hands.** Each has its own goal with its own arm's reach. Averaged, one shoulder stayed up to 278 mm from where its arm needed it.
- **`AfterKiss` says when a hand is posed, `PlainOnly` which solver it may use.** They were one, and a hand waiting for a kiss lost its measured arm.
- **Whether hands ask for a bow is judged from the body as it stands** (`Stances.AskBow`), also while a mouth has its legs. Judged after the mouth's legs, the bow was gone under a lick and came back in one frame as it ended, 20 cm at the head.
- `PutMove` is the one place where a move from APE is put on a pose.
- The carry lines in `tests/Leaning/leaning.txt` are written anew only from a build whose carrying looks right.

### 5.116 An arm that follows its handle: APE's driver

Solvers' lane S5. APE: `ArmGuideDriver`, `ArmGuideSearch` (`docs/posing.md` there). Suites: `HandPlace` (beside a copy of the arm from before), `HandSet`, `ArmReach`, and `posingtests` in APE.

- **`HandPlace`** keeps what is the plugin's: the table of examples, the arm they were made for, which hand, the edits, and a worker for long searches. The search, the way there and the easing are APE's.
- **An easy arm is found within the frame. A strained one is searched for beside it** (up to 3 ms, 14 to 17 % of the frames of a usual drag) and comes a frame or more later. Measured against the old arm at 60 fps: median 0 mm, 24 mm at 95 % while dragging, the same at the end.
- **APE starts no thread.** The driver hands out a `Request`, the caller runs `Find()` where it likes and gives the answer to the next `Step`. A late answer to an old question is dropped by the driver.
- **The worker queues itself through `Background.Enter` only while there is something to search.** One that waited for work held a thread of the pool for as long as the plugin ran, and props' models loaded late.

### 5.117 Pairs, their state and the typed commands

Step 7.4b, second part. Commits `1826fa94` to `28ef171a`. Suites: `Contracts`, `SyncMessages`, `FrameSteps`, `StopAll`, `Gone`, `Garbage`, `PluginStarts`. Not tried in the game: it needs a pair.

| Class | File | What |
|---|---|---|
| `Pairs` | `Pairs.cs` | Who around you is a pair: `For(actor)`, `ByCode`, `ByIdent`, `IdentOf`, `NameOf`, `RealOf` (who a copy is of) |
| `PairRoster` | `Sync.cs`, `AutoPair.cs` | Whether somebody may be a pair at all |
| `RemoteStates` | `RemoteStates.cs` | A state arrives (`Take`), a pair goes (`Drop`) |
| `RemoteHands` | `RemoteHands.cs` | Pairs' hands and leashes put on what they hold here, every frame |
| `HandsSync`, `LeashSync` | files of their names | The words for hands and for leashes, written and read |
| `HandAsking` | `HandAsking.cs` | May I hold your hand; letting go of everything when a pair says so |
| `SwitchCommands` | `SwitchCommands.cs` | `/slappy` on, off, debug, mark |

- **The table of fields** (`MakeStateOut`, `MakeStateIn`) is a file of its own now: `StateTable.cs`. It is part of `Plugin` because every line names an owner.
- **Whoever keeps something of a pair by their code** drops it in `RemoteStates.Drop`.
- **Ask `pairs.RealOf(actor)`** instead of writing out "whom it is a copy of, or themselves".
- `RemoteStates` must not need `ServerLink`, which holds it: whether the session is still the same is asked there.

### 5.118 Show 18+ options

Step 7.3l (pull request 103, built anew). Commits `d706c32e`, `10d01d8c`. Suite: `AdultOptions`. Not tried in the game.

- **One question, asked in few places:** `AdultOptions.AdultShown(config)`. Only windows, menus and `Consents` ask it, never what poses, sends or receives. The suite has the list of files that may.
- **A new 18+ option** gets `Nsfw: true` in `SettingsCatalog.cs` and its name in the suite's list.
- **Requests** for DPS, undressing or toys go by `Consents.DeclinesDps` and `DeclinesUndress`, not by the Auto deny settings. Hidden, they get a no by themselves.
- **What hides a row or a tile keeps it while there is something in it to stop.**
- Lists ask `SignShown`; commands and what is up already ask `SignKnown`.
- Nothing that is saved or sent differs with it on or off.

### 5.119 Ordinary holds: wishes here, sums in APE

Solvers' lanes S6, S14, S18. Commits `d8c24a17`, `e86d8f1f`, `585680af`. Old and new builds side by side over 33 moves at 30, 60 and 144 fps: at most .3 mm and .24 degrees apart. Suites: `HandPlace` (11 cases beside the old sums), `HandSet`, `HandDps`. Not tried in the game.

| Asked | By | APE |
|---|---|---|
| Palm on a spot, fingers a way | `HandPoser` | `ArmPlacer.Palm`, `FingersAcrossPalm`, `PalmContact.BeforeDrawn` |
| Where the elbow goes | `HandPoser` | `ArmPlacer.Pole`, `ArmPlacer.ExamplePole`, eased by `MotionMath.EaseWay` |
| A hand round a shaft | `HandPoserAim` | `ArmPlacer.Grip`, remembered in `GripTurnHistory` and `GripSearch` |
| The back turned and bent for hands, the head kept where it looks | `HandPoserTorso` | `BodyReach.TurnBack`, `TurnFor`, `PitchForReach`, `HeadSolver.Keep` |
| The other arm coming to meet a hand | `ArmMeet` | `ArmPlacer.Presentation`, `Present` |

- **Ease the elbow's way whole, with `EaseWay`.** Never give the last pole back to `ArmPlacer.Pole`: it loses the part along the reach each frame, and a swinging reach turns the elbow for good (75 mm off).
- **A grip moves on once a frame, by the frame's time.** What is slower than its easing goes by `Settled`, what is shown by `Last`.
- **What stays here is what the scene wants:** which spot, which hand, when a bend sets in, and writing APE's answer to the bones (`PosedArm`).

### 5.120 Fingers, signs and toys: tables here, joints in APE

Solvers' lanes S7, S8, S9. Commits `7df1b4bd`, `edc7e884`, `2f4fadf9`. Suites: `Replay` (`Fingers`, `SignSpots`: beside the old sums), `ToysOnBodies` (`held.txt`, written by the old build), `Signs`, `HandSet`. At most .1 mm and .25 degrees from before. Not tried in the game.

| Asked | By | APE |
|---|---|---|
| Fingers put in a shape, closed onto skin or a shaft | `FingerBones` (`FingerShape.cs`), `HandPoserFingers` | `HandShapes`: `ApplyTurns`, `ApplyPads`, `Curl`, `AimAt`, `ThumbTurn` |
| The wrist that puts a finger's pad on a spot | `HandSigns`, `ToyPosing` | `PalmFrame.Facing(..).Reaching(..)`, `FingerMeasure.Tip` |
| A goal too far away | the same | `ArmPlacer.Within` (straight back along the arm); along an edge or a plane: `KeepInReach` |

- **The tables stay here:** every sign's angles and spots, the grips by size, a toy's own bend. A new sign needs no new APE.
- **Fingers are turned through `FingersOf` and `FingerBones` only,** never by `RotateSubtree`. `FingersOf` can be null for one frame on a skeleton seen for the first time.
- **Sign tables have +z toward the little finger, APE toward the index.** It is flipped where they meet: `WristFor`, `ContactDigit`.

### 5.121 Plugin only makes the parts and connects them

The end of step 7.4b. Commits `0dd2ed82` to `8f982836`. Suites: `FrameSteps`, `StopAll`, `PluginStarts`, `Contracts`. Order of steps and stops as before. Not tried in the game.

`partial class Plugin` stands in four files and may stand in no other:

| File | What |
|---|---|
| `Plugin.cs` | The constructor makes every part, from the lowest layer up, and hands each what it needs |
| `Frame.cs` | The lists of what runs in a frame, in order. One line a step, no work |
| `Unload.cs` | The list of what ends, in order, and `Dispose` |
| `StateTable.cs` | The words pairs are told and hear, a line each, naming who writes and who reads |

| Class | What |
|---|---|
| `Frames` | Runs the lists on the game's tick, its bone update and the windows' drawing |
| `FrameWatch` | Times a step, says what held a frame up |
| `Endings` | Runs the stops: everything let go of, the plugin turned off, a logout |
| `SlashCommands` | What is typed after `/slappy` |
| `WarmUp` | Our code compiled ahead |
| `CrouchFrame`, `KissFrame`, `ToysFrame`, `StandInsFrame`, `FluidClean`, `FrameStart` | A step that needs several features at once |
| `ArmsAhead`, `ArmsTaken` | Whose bodies are readied before a frame; what else has hold of an arm |

- **A new step of the frame** gets an owner (a feature's class, or a class of its own when it needs several features) and one line in `Frame.cs`.
- **No class takes `Plugin`,** and nothing outside those four files names it. The global `using static` of `Plugin` is gone.
- Two saved types stay nested in `Plugin` for ever, `LeashSkinLook` and `RpKeptMix`: their full names are in people's files.

### 5.122 A body moved late in the frame

Step L18b. Commits `5c2c4cc2`, `597320a8`, `00c49b84`. Suites: `Leaning` (`LateBody.cs`), `OwnClimax`, `HandDps`. Not tried in the game.

A recoil, a shake or a twitch moves a body that kneels, holds or kisses already. What it stood on and held is put back by APE.

| What | By | APE |
|---|---|---|
| Feet and knees | `Footing` (`StanceReach.cs`), read before the movement | `Stood`, `BodyReach.KeepStance`: the hips give way where a leg can't reach |
| A hand on a hip, on somebody, along a stroke | `WristTo` (`PosedArm.cs`), the one way for all | `ArmPlacer.ReachPalm` |

- **What others have reserved stays:** a mouth on a spot keeps back and head (`Body.MouthTaken`, by the lean's weight), a carry keeps both people's hips and backs (`Carries.Share`).
- **The written movement is the plugin's,** to the frame. New late movement reads `Footing` before it moves anything and puts it back after.

### 5.123 Held things: wishes here, sums in APE

Solvers' lane S10. Commit `f6b2e4de`. Suites: `PropArms` (every bone against the old build), `PropTake`, `Props`, `Grips`; `armtests` in APE (beside the old sums, written out there). Not tried in the game.

| Asked | By | APE |
|---|---|---|
| Something taken from one arm to another: off a table, from a hand, back halfway | `RpBringing` | `ArmTransfer` |
| Held to the lips, carried level, a hand's own small movements | `PropMotion`, `PropLife` | `ArmGuide.Land`, `Travel`, `Follow`, `AboutShoulder`, `TurnHand` |
| Which of the ways to put something down the hand has it easiest | `RpEasiest` | `ArmGuide.Easiest` |
| Turned round what's held so that the wrist is easier | `RpRollFor`, `RpCarry` | `ArmGuide.EaseTurn`, `RefitTurn` |
| A jump of the hand, the thing or the fingers closed smoothly | `RpEven.cs` | `JumpEase`, `TurnEase`, `HandShapeEase`, `MotionMath.SoftLimit` |
| The elbow swinging after | `RpElbowOut` | `PoleSpring` |
| The arm of a scene: a throw, a lift, a fan, a bag swung | `ArmSample`; `SceneArm` (`RpGym.cs`) says how a throw is timed | `ArmSample.Between`, `Through`, `To` |

- **What stays here is what a scene wants:** where a thing goes, how level, which hold, how long it takes, how quick a jump may be closed. A new prop needs no new APE. So does `PickFeed`: how somebody is fed is chosen by their face, a burning end and the arm together, a few ways a frame; only what the arm costs is asked of APE (`ArmGuide.Hold`).
- **What's at the lips** is said by `PropAtLips`, how far the rim, the straw or the filter is off them. APE asks it for each arm it tries.
- **A hold that isn't worked out yet is waited for** (`Grips.Next`): the hand goes on with the one it has. Only a hand with none at all has it worked out in the frame.
- **Stirring, pouring and ash tapped off hang on a hair.** A millionth of an arm's length more or less, and the old build too takes another way there for up to a second, by centimetres. Both ends are the same. Compare those with such a run beside them before you call it a fault.

### 5.124 Mouths, stances and a sway: wishes here, sums in APE

Steps L14b, L15b, 6.6f-b, rows 1, 6, 7, 15 and 19 of the solvers' list. Commits up to `0ce9303f`. Old and new builds side by side at 30, 60 and 144 fps, `Leaning -- frames` and `Swaying -- frames`: every bone within 1 mm and .25 degrees. Suites: `Leaning`, `KissHands`, `Swaying`, `Crouching`, `bodytests` in APE (beside the old sums). Not tried in the game.

| Asked | By | APE |
|---|---|---|
| Where two mouths meet, and how each stands for it | `Kissing.KissShare` | `BodyReach.Meet`, `MeetingSearch` |
| The hips turned to a spot | `Stances.ForSpot` | `BodyReach.YawTo` |
| Another stance only where it's clearly better | `Stances` | `Solve` with a `ReachStay` |
| The wheel's level for a kneel that's there already | `Stances` | `BodyReach.SeatForHeight` |
| A swaying body let down till both feet reach | `StandingBody.LetDown` | `BodyReach.Settle` |
| Its neck kept as it was | `StandingBody.BackUp` | `BodyReach.RestoreNeck` |

- **A lean from before the hips turned from standing to kneeling comes off in .4 s** (`Leaning`, `LeanLeaves`), it isn't started over.
- **How far a head stays upright in a sway is a wish** and stays in `RpTipsyBody.cs`, as does how much give the legs have.
- **The search for a meeting goes by the clock.** Two runs of one build differ in when it's done. `Leaning -- frames` lets it finish before the first pose, else a comparison shows only that.

## 6. The arms now

Every arm is worked out by the submodule `Ape`. All that calls it is the class `Arms` (`arms` in `Plugin`, commits `24ea580c` to `c6d273a9`), in `ArmHold.cs`, `ArmTold.cs`, `ArmMeet.cs`, `ArmLife.cs`, `ArmCores.cs`, `ArmPoses.cs`, `ArmPreview.cs`, `HandGrasp.cs`, `PosedArm.cs` and `StickArm.cs`. Not tried in the game. There are two ways:

| For | Goes through | Files |
|---|---|---|
| A hand resting on measured skin | APE's arm solver, in the background. `NewArmCould` decides if a hold is one for it | `ArmHold.cs`, `HandGrasp.cs`, `ArmPreview.cs`; a pair's arm is told: `ArmTold.cs` |
| Every other hold: signs, toys, props, phone, anything that isn't skin | APE's arm placer, through `PlaceArm` | `PosedArm.cs`, called from `Hands.cs` and the features |

- If a placed arm isn't sound (`ArmSound`), the arm stays as animated (`ArmAsAnimated`).
- `BendArm`, `ReachArm`, `ReachInPlane` and `ReachLimb` bend a limb to a spot, with APE's maths.
- No arm is worked out by hand any more. The last, `TitsHandBy` in `Tits.cs`, asks APE's `ArmPlacer.ReachPalm`. `LeanElbow` only asks APE for the swing.
- **What `Arms` is handed:** `SkinNow`, and `ArmNeeds`, five questions about somebody: `Free` (nothing else poses that arm), `MayLean`, `Kissing`, `Holding`, `Riding`. It knows no `Plugin`. The answers are `ArmsTaken`'s and `ArmsAhead`'s, with whose bodies are to be got ready (`UpdateArmBody`) and which hold may go by its grasp (`GraspFor`). Something new that poses an arm is added to `ArmFree` there. Planned: steps 4.4 to 4.6 take that file apart.
- **Its state is private.** What an arm keeps from frame to frame is told, not set: `PutArm.Afresh()`, `Reset()`, `ArmRise.To(at)`, `ToldArm.On(cloud, vertex)`, `arms.ArmLegsTook()`, `UseMoreArmExamples(on)`.
- `ArmBody`, what is prepared of a body for APE, goes by its `Rig`: another skeleton at the same address gets one of its own (`e5a2e855`).
- **In `HandPoser`:** `PlaceArm` by the fingers' and the palm's way, and `PalmNormal`, for the setting `FlipPalm` (`HandPoser.cs`). `Arms` names `HandHold` (5.62), which is of a higher layer.
- In `ApplyHandSet` and its parts `hands` is the set being posed, which hides the field of that name. Code there that means your own hands says `this.hands`. The hover's preview was handed the ghost's by that for a while (`c6d273a9`); no suite sees it.

**A placed arm goes round bodies** (steps A4 to A14 of the arm's plan; `c1f8161e` to `83d8e798`; suites `HandSet`, `ArmReach`, `ElbowDrag`; not tried in the game).

- **What is got ready outside the bone update:** the arm's bones as APE wants them (`PlacedArms`, kept with the skeleton that owns them), the capsules of both bodies (`ArmObstacles`), and which arms are still to be posed this frame (the frame's step `waiting arms`, before the ghost). An arm that waits is left out until its turn, because it still stands as animated.
- **The collarbone, the palm at the wrist's limit and the shoulder's range are APE's.** Slappy's own sums for them are gone.
- **Two choices look different from before,** each behind one constant that puts the old way back: `ChooseLooseGrip` (`HandPoser.cs`), which way round an ear, a tail or a lock of hair is taken, and `ChooseGripTurn` (`HandPoserAim.cs`), how far a hand turns over or under a shaft. Neither goes for a grip a pair tells.
- **A grip is kept while it can be:** a sway under two degrees starts no new search (`GripTurnHistory` in APE), and a turn that is there already is judged more kindly than one still to be reached.

What a placed arm doesn't do, and why there is only this one: [decisions.md, 2.1](decisions.md#21-apes-arm-is-the-only-one). The numbers: [performance.md, section 1](performance.md#1-the-arm).

### How a set of hands is posed

`ApplyHandSet` had some 1330 lines in `Hands.cs`. Since `8fbc1970` to `95944114` it calls its parts, one after another; they are `HandPoser`'s now (below). No sum and no order was changed. Not tried in the game.

| Part | What | It answers false |
|---|---|---|
| `PrepareBody` | Once a set: the arms put back as the game had them, the body crouched, turned with a slap, bent to the reach | - |
| `LeftLast` | Which hand first: the one the body turns with. A hand on its owner's other arm waits for that arm | - |
| `StepHold` | The hold a frame further, the arm's bones found | Let go of, a leash's fist, an arm a pair told |
| `AimPalm` | Where the palm goes, by the kind of hold | - |
| `SwingAndTurn` | The hand's turn eased. Or APE works out the whole arm: measured skin, the grasp | That did it |
| `PlaceShoulder`, `SolveArm` | The collarbone, then the arm | No arm to it: it stays as animated |
| `BendFingers` | The fingers, then `HandReach.KeepOrLetGo` (out of reach, turned away) and `HandOverlay.NoteHand` (log and test views) | - |
| `FinishHand` | Blended in or out, a slap swung, Customize+ undone; the ghost's hand taken down | - |
| `HandSetBones.Leave` | Once a set: what was posed is noted | - |

- **False means: nothing more to do for this hand this frame.**
- **`AimPalm` has a method for each kind of hold:** `AimAtShaft`, `AimAtLoosePart` (ear, tail, hair), `AimToFinger`, `AimAtPart` (breasts, butt), `AimAtHand`, then on measured skin `AimRoundShaft` or `AimOnSkin` (with `LandOnSkin`, `AnchoredNow` and `TouchAim`). A head and your own body are skin holds like any other.
- **What one part finds out for a later one is in `HandSolve`, what goes for both hands in its `Set`, a `HandSet`** (`HandSolve.cs`). Each `HandPoser` has one pair of them, because a set is through before the next begins. A new field goes into `HandSolve.Empty` as well; the suite `HandSet` finds one that is forgotten.
- A part reads what doesn't change under its old name at its top (`actor`, `hold`, `pose`). Something set for a later part goes into `solve` or `set`, not into such a local.

**What a hand closes onto** (step 4.3; `6f0d68aa` to `f862c1ba`; suite `HandSet`; not tried in the game). It was in fields of `Plugin` that one part filled and the next read, for whichever hand came by.

| Type | File | What |
|---|---|---|
| `Tube`, `solve.Tube` | `HandSolve.cs` | A shaft, an ear, a tail, a lock of hair as the hand takes it: a value. Null: none. `Distance`, `RadiusAt` |
| `Contact`, `solve.Contact` | `Contact.cs` | The skin round one hand, in the hand's owner's model space. `Begin`, `Clear`, `Add`, `Touch`; asked by `Touching`, `Gap`, `Around`, `Points`, `Facings` |

- **A `Contact` is the one thing in a `HandSolve` that isn't emptied.** `Begin(hold)` before each hand: it touches nothing yet, but the same hold as last time still knows its skin's last points, for a frame in which the skin can't be read. Another hold finds nothing. The real hands share two, left and right: with several people's hands in a frame, the last points are kept for none of them, and the fingers ease open in such a frame.
- **`WrapFingers(solve)` is told whose hand it is** and sees for itself whether there is anything to close onto. `GripFingersPose` and `PoseFingers` take the hand as their last argument. Without it they only make the shape: a leash's fist, a phone, a toy, a fight. Nothing has to be cleared before them any more.

**Who poses them** (step 4.4; `8f423e75` to `c87e1a19`; suites `HandSet`, `Grips`; not tried in the game).

| Class | File | What |
|---|---|---|
| `HandPoser` | `HandPoser.cs`, `HandPoserAim.cs`, `HandPoserFingers.cs`, `HandPoserTorso.cs` | One character's hands on what they hold. What is eased from frame to frame is its own |
| `PlacedHands` (`placedHands`) | `HandPlaceArm.cs`, `HandPlaceData.cs` | A hand moved by its handle. APE's `ArmGuideDriver` finds its arm, one per hand. The examples it goes by, the arm they were made for and the worker for its long searches (`HandPlace.Step`, `HandPlace.Searches`) are here |
| `GripTables`, `TailFits`, `GhostSkins`, static | `GripTableData.cs`, `TailFit.cs`, `HandPreviewMesh.cs` | The grips' tables, a held tail's fit, the ghost's mesh |
| `PoseView` | `PoseView.cs` | The pose to read and write: the game's, or a copy. A copy may say where its owner is taken to stand (`Stance`) |

- **There are two `HandPoser`s:** one for the hands you see, one for the ghost of the hand under the mouse. The ghost's has a `SkinNow` of its own too and only glances at a measured body, so nothing it reads or eases reaches the real hands, and nothing is put back after it.
- **The game's own calls never get a copy:** `PoseView.Live` throws for one. They would go by the rest of the live pose.
- A copy has no hidden head: its bones are taken as they are in it.
- `HandPoser` and `PlacedHands` still ask `Plugin` for a lot, as `old.` (anchors, slaps; planned: 4.6, 4.7).

## 7. Rules for new code

**Out of date as a list: [ARCHITECTURE.md, The rules](../ARCHITECTURE.md#the-rules) is the one that holds.** The numbers here are kept because steps and commits name them.

"Held by" names the test that fails. "Reading only" means that no test notices. What must never change for others (saved settings, sync text, IPC, lists sent by number) is in [section 9](#9-what-must-never-change).

| # | Rule | Held by |
|---|---|---|
| 1 | No new field in `Plugin`. A new class keeps its fields private | `Structure` (`Plugin fields`, `used in other files`, `fields that aren't private`) |
| 2 | Dangerous calls only in their owner: hooks, characters, model clean-up, background work, the graphics host | `Structure` (`HookFromAddress` in `GameHooks.cs` only, `Task.Run` in `Background.cs` only, `CreateBattleCharacter`, `DeleteObjectByIndex` and the scene's `Create`, `CleanupRender` and `Dtor` in `OwnObjectsGame.cs` only), `OverlayGate` (`Overlay.Start`); threads made another way: reading only |
| 3 | No exception leaves a detour. The original runs exactly once, outside our guard | `FrameSteps` (render), `OverlayGate` (graphics), `Hooks` |
| 4 | A stored address is read only through the getters, `ObjectAt` or after `Presence.Has`. What is kept by address is made with `ByAddress` | `Structure` (casts, `byaddress.txt`), `Presence`, `Gone` |
| 5 | No game memory off the main thread. Tasks and the graphics hook get copies. A task that waits for the game's thread or a frame waits with `Background.Stopping` | Reading only |
| 6 | An error never changes a setting and never switches something off for good | `OverlayGate` for the gate, `FrameSteps` for steps; elsewhere reading only |
| 7 | Work per frame is a named step in a list | `FrameSteps`, `Garbage` |
| 8 | No object of the game is destroyed at once, except on unload | `OwnObjects` for the owners; elsewhere reading only |
| 9 | A cache has a limit. Full: the gone or the oldest go | `Presence` tests `MakeRoom`; that you use it: reading only |
| 10 | Reading doesn't write. A getter changes nothing | Reading only |
| 11 | A comment that explains a crash or an odd choice moves with its code | Reading only |
| 12 | Something that must end has one row in `Stops` | `StopAll` (order); that a row exists: reading only |
| 13 | A move and a change are never in one commit | `Structure -- moved` helps to check a move |
| 14 | A file becomes a class in place: same file, same method order | `Structure -- moved` |
| 15 | What is known about a skeleton is a field of `Rig`, not a dictionary by its address | `Structure` for fields keyed by an address; that `Rig` is used: reading only |
| 16 | One arm solver: APE. No second one to fill a gap | Reading only |
| 17 | `Save()` only marks. What must be on the disk before you go on calls `store.Flush()` after it | Reading only |
| 18 | New static methods and nested types of `Plugin` are `internal`. Some newer ones are `private` all the same (`LooseLinks`); open them when you need them | Reading only |
| 19 | What goes into a log line is a number, `Who`, `APair`, `AnActor`, or `OurText` if it is ours. `OurText` is never said of something typed, saved, received, read from a file or an error's message | `SupportLog` by how the line is written; what callers hand to a method that marks its parameter `OurText`: reading only |
| 20 | Whatever poses somebody calls `RecordPre`, then `Follow`, and keeps no list of its own. What runs before the hands asks `FollowedLast` | Reading only. `Skeleton` tests the set itself, and the springs' use of it |
| 21 | Nobody but `SkinKeeper` says how long a skin is kept. No field holds a `SkinCloud` past its owner without comparing it with `Skin(actor)`; what is made from one goes with `SkinDropped` | `SkinKeeper` for the keeper itself, `Structure` for maps by address; that nobody else keeps one: reading only |
| 22 | A fact of `Scene` has one maker, is published whole and never changed. Everybody else asks it, and keeps none past the frame | `Scene` for the questions and for what is published; one maker, and that nobody keeps one: reading only |
| 23 | The frame's time is set only by `FrameTime.Next()`, the screen only by `Unseen.Screen()` | The setters are private; that each is called once: reading only |

Adding a step or a stop on purpose: change the code, run the suite with `-- write`, commit the changed list in the same commit. Never run `-- write` only to make a suite pass.

## 8. The tests that hold the structure

`tests\run.ps1` (PowerShell 7) builds Debug and runs all suites. `PerfBench` isn't among them. How to run them is in `testing.md`.

### Structure and limits.txt

`tests/Structure` reads the source and counts. **Numbers may only fall.** At the first count (`cd2f2c2`), at `68e74d5`, and now, that is with 0.1.1933 (`0f41bd2`) and the steps landed since:

| Counted | First | Before 0.1.1933 | Now |
|---|---|---|---|
| Fields of `Plugin` | 2909 | 2643 | 1729 |
| Fields of `Plugin` used in other files | 1036 | 961 | 689 |
| Partial files of `Plugin` | 320 | 314 | 196 |
| Partial files in `source/Forward` | 0 | 0 | 2 |
| `HookFromAddress` | 7 | 1 | 1 |
| `HookFromAddress` outside `GameHooks.cs` | not counted | 0 | 0 |
| `Task.Run` | 32 | 1 | 1 |
| `Task.Run` outside `Background.cs` | not counted | 0 | 0 |
| Work queued on the thread pool outside `Background.cs` | not counted | not counted | 0 |
| Characters made or deleted outside `OwnObjectsGame.cs` | not counted | 0 | 0 |
| Loose models and lights made or destroyed outside `OwnObjectsGame.cs` | not counted | 0 | 0 |
| Casts of an address to a game type | 357 | 310 | 301 |
| Uses of `old.` | 0 | 0 | 125 |
| Static members of `Plugin` used outside it | not counted | not counted | 396 (215 at `d80ef560` and after, 162 at `add12c1`, 172 at `641d746`, 169 at `e826fbd`, 174 at `d5a4f2c`, 179 at `27c249c7`, 198 at `0e3d9193`, 186 at `8486a6a4`, 187 at `23ac2dfc`, 188 at `ef476dd0`, 194 at `62d079f4`, 213 at `d61f17b3`, 212 at `5bbccbb1`, 206 at `eb6fa20c`, 193 at `1f45860e`, 190 at `f56c7c47`, 199 at `62e26a9d`, 200 at `34061aaa`, 199 at `d80ef560`, 205 at `bb46ec44`, 204 at `2bfc1ce9`; 321 at `add12c1` with the log and Dalamud's services, which aren't counted any more) |
| Uses of `Plugin` by the classes that stand in it, mostly a window's `plugin.` | not counted | not counted | 1126 |
| Fields that aren't private, in classes out of `Plugin` | not counted | not counted | 788 |
| Those of them another class uses | not counted | not counted | 598 |
| Lines with a struct of the game's, a pointer or `unsafe` in windows and in layer 5 | not counted | not counted | 67 |
| Methods over 300 lines | not counted | not counted | 10 |
| Functions handed to a constructor beyond three | not counted | not counted | 115 |
| Classes that name a higher layer, each pair once | not counted | not counted | 111 |
| Circles of two within the features | not counted | not counted | 13 |
| `ThreadStatic` fields, each by its name | not counted | not counted | 9 |

**Layers.** `tests/Structure/layers.txt` says which layer each class is in ([section 14](#layers) says what the layers are). A new class has to be written into it, or the suite fails. Files that are still a part of `Plugin` stand there as "not yet", with the layer they will have; once a file is out, it goes and its classes are written in. Only classes count against the limit. The same file lists the classes whose fields may be open because they only hold something for others, with the reason.

- `-- report <class or file>` shows all that is counted of one class or file with its lines, what it names in a higher layer, and who names it.
- A type counts as named when any member of it is used, also one reached through something else.
- A record of functions counts by its own arguments, as `LooseModels.Looks` does, and not again where it is handed on.
- Not seen: functions handed over in another way than a constructor's arguments, by a property or a method, and types that only pass through a `var`.

- `source/Forward/` is gone and nothing reaches back into `Plugin` by `old.` any more (5.121).
- **Ten limits went up in one commit after the first full run (`e6461d1a`).** Not because the code got worse: these ten count classes, not the parts of `Plugin`, and many classes came out of it. Its message says what each stands for and what takes it down.
- Two checks have no number, nothing may be found: **a constructor gives each field one value, and none is used there before it has one** (`Making.cs`; working the second out from the first is allowed), and **every name a suite looks up by text is in the source** (`Named.cs`; names that aren't meant to be there stand in `othernames.txt`, with the reason).
- **The numbers above are from before 5.71 to 5.74,** and ten limits are exceeded since: [testing.md, section 1](testing.md#1-the-state-in-short).
- If a number falls, lower the limit with `-- lower`. To raise one, use a commit of its own that says why. The last ones: `0015eae`, both fields by one, for the field that holds `CharacterStatus`; `19ae5eb`, partial files by one, for `Doings.cs`, so that what the support log reads of the plugin's state is in one place; `2368a8f`, for all that came with 0.1.1933, which the planned stages take down again; `77fbec7`, static members by seven, which were used before too but only count since `DrinkColour` and `PropEffects` aren't parts of `Plugin`. Steps 4.6, 6.3f, 6.4p, 6.4u and 7.3d take those down; `4622569`, static members by 15 more for the same reason, with the face with a prop. Steps 6.5b, 6.5k, 6.6f and 7.3d take those down; `641d746`, static members by ten, with the grips. Steps 4.4, 6.4l, 6.4n, 6.4o and 6.4u take those down; `e826fbd`, classes that name a higher layer by two, which `SkinNow` did before too, as a part of `Plugin`. Step 4.7 takes those down; `d5a4f2c`, static members by five, fields that aren't private by 34, those another class uses by 30 and circles by one, all but one of the static members `FaceMotion`'s, which had them as a part of `Plugin` too. Steps 6.5h and 6.5p take those down; `27c249c7`, classes that name a higher layer by two and static members by five, with the sounds, which used them before too. Steps 7.3a, 7.3b and 7.4b take those down; `0e3d9193`, static members by 19, classes that name a higher layer by three and functions handed to a constructor by three, with mouths and holes, which used all that before too. Steps 6.5c, 6.5j, 6.5l, 6.6f, 7.1b and those of the hands take those down; `8486a6a4`, functions handed to a constructor by seven, with a DPS's spots, bend and test toy, which ask parts of `Plugin`. Steps 6.3f and 6.5l to 6.5n take those down; `23ac2dfc`, static members by one, `ModelPose`, which `SurfaceLook` used before too, as a part of `Plugin`. It has gone since (`4432efd3`); `ef476dd0`, static members by one: `SelfActor` in two classes and `DpsNames` in one are seen now, two others are gone. Step 6.5n takes `DpsNames` down; `213aed5d`, static members by six: the arms ask `LalaOnly` and `LalaGuard`, as they did as a part of `Plugin`. Step 4.7 takes those down; `d61f17b3`, static members by 19, with the toy remote's toys, which used them before too. Eleven placed a stand-in and have gone since `51afb0be`, five go with 6.5l, two with 6.5d; for the last, where somebody stands, no step is named yet; `6ed38e04`, classes that name a higher layer by two: `Voices` and `Plaps` read what a pair sent from `RemotePlayer`, as they did as a part of `Plugin`. Steps 5.3 and 7.1b take those down; `8fbc1970`, `Plugin`'s fields by one, `handSolves`. Step 4.4 takes it along; `0ef0a725`, partial files in `source/Forward` by one, which goes with step 6.4q, and functions handed to a constructor by four, three of them left: the leash's files for `LooseLooks`. Step 6.3f takes those down; `f56c7c47`, fields used in other files by one, `handleScreen`, which every handle asks. Steps 4.6 and 6.8e, and those that take the other handles out of `Plugin`, take it down; `62e26a9d`, static members by nine and classes that name a higher layer by two, with passing out, which used the fight's keys and floor poses, the speech bubbles and the zoom before too. Those go once these are classes; `34061aaa`, static members by one, `SelfActor`, and classes that name a higher layer by two: `FluidLooks` and `CumGroup` read what a pair sent from `RemotePlayer`, as they did as parts of `Plugin`. Steps 6.9a and 5.3 take those down; `c0d45be0`, one more of those, `PhoneCaption`, which paints with `SharpFonts` as it did as a part of `Plugin`. Step 7.3a takes it down; `bb46ec44`, static members by six and classes that name a higher layer by two, with the faces, which used them before too: `SelfActor`, a bone in a .pose file's words, whether a bone is still as written, and `RemotePlayer`. Steps 6.9a and 5.3 take most of those down; `54beeacb`, static members by eleven and classes that name a higher layer by three, with the liquids that stay, which used them before too: `SkinAround`, who you are, whether somebody is a Lalafell, and `RemotePlayer`; and fields that aren't private, and those another class uses, by one each: `keptFluid` and `puddles`, which the windows ask. Steps 6.2e, 6.9a, 5.3 and 7.3 take those down.
- `add12c1` brought the layers and the numbers from `Uses of Plugin by the classes that stand in it` on; they began at what there was then. So nothing says how they were before.
- Other modes: `-- report`, `-- keyed` (fields keyed by address), `-- moved [<commit> | <a> <b>]` (did a move change anything: exit code 0 no, 1 yes and shown, 2 not comparable).
- **Static members of `Plugin` used outside it** are counted each time one is named, by the name alone too (`Globals.cs` lets every file do that): `SelfActor()`, a const. Types nested in `Plugin` aren't, nor are Dalamud's services. Those are in `Services` (`Services.cs`), which Dalamud fills before anything else is made; the log and the plugin's chat lines beside it in `Logging` and `ChatLines`. Every file has them by name alone. A class with 0 uses of `old.` can still hang on the plugin this way.
- Not counted: threads begun in another way than with `Task.Run` or the thread pool's queue.

### Contracts

`tests/Contracts` runs the built Debug dll outside the game, on stand-ins. It compares what the plugin has promised others with recordings from three builds: `reference/1163ef5` (upstream 0.1.1885), `reference/03bfa75` (the first merge with Slappy) and `reference/cc2c698` (upstream 0.1.1933, written by upstream's own build).

| File | Holds |
|---|---|
| `types.txt` | Saved types: full names, fields, defaults |
| `orders.txt` | Arrays whose index is sent. Only add at the end |
| `names.txt` | Names others know |
| `ipc.txt` | IPC names and signatures |
| `gates.txt` | What each IPC gate answers: from the game's thread and from another, in and out of GPose, and with something failing. 288 answers, recorded from the build before step 7.2a |
| `migrations.txt` | What old settings become |
| `wire-out.txt`, `wire-in.txt` | The sync text as sent, and what arriving text does |

- `differences.txt` explains each intended difference. Against 1163ef5 and cc2c698 there are 12 lines each about the measured arm: the words `na`, `nm`, `ng`, and wider limits for `gh`, `gk`, `gn`, `pt`. Against 1163ef5 and 03bfa75 there are 13 each about what 0.1.1933 changed: a fifth number for caffeine in `rpt`, everybody's no to a hand (`hn`), props asked for when nobody has told of them, `~n1` at the end of a prop's look, and a rose in the test that is a glass of wine now. Against cc2c698 there is nothing else.
- New words and settings are only counted. A known one that means something else or is missing fails.
- **Never make a reference from today's build.** It would then agree with any mistake.
- The suite finds private members of `Plugin` by name (`Wire.cs`, `Headless.cs`). If you move one, update it there, and keep the old name beside the new one: `"fightOn|fight.on"` ([porting.md, section 6](porting.md#6-old-call-or-habit-new-one)). `Headless` also looks in `Skeletons`, the skins' and bodies' classes and those of 5.21 (`Homes`), and empties `bodies` and `handBodies` before it starts a plugin: they are static, and a suite starts several. `clock` is static too: all plugins of a suite have one.
- Not covered: how today's build says the words `hso`, `hsp`, `hss`, `hspa`, `c`, `ms`, `ok`, `rpk`, `cg`, and those for leans, a stance, a cage and soft spacing (that needs a skeleton, a skin or a camera; reading them is covered, by `reference/states.txt`), face timeline ids, migrations from values other than the default or its opposite, and a real server.

### The other suites that guard a rule

All 61 are listed with what each guards in [testing.md, section 5](testing.md#5-the-suites-and-what-each-guards). Three points that are easy to miss:

- `Presence` checks by the source's text that `Pose`, `MinionPose` and `FacePose` ask before they read. `Root` isn't checked.
- `Garbage` fails when a step is removed, until `-- write`. An added step fails only if it leaves something. Write then too, so that the number of steps is right.
- `FilesAhead` also covers `ModPaths`, `WrittenFiles`, `PackFolder` and `Retry`.

## 9. What must never change

| What | Why | Held by |
|---|---|---|
| **The sync text.** Words, their meaning and their number format stay as in 0.1.1885. New words may be added | Pairs run different versions | `Contracts` |
| **The order of arrays sent by number.** Add only at the end | The index is what is sent | `Contracts` (`orders.txt`) |
| **IPC**: names, signatures, answers and their thread checks (`IpcGates.cs`, `Ipc.cs`, `IpcGpose.cs`, `IpcLive.cs`) | Other plugins call it | `Contracts` (`ipc.txt` for names and signatures, `gates.txt` for answers) |
| **Saved settings**: names and meaning. Add, but don't rename or use a name for something else | Users' files | `Contracts` (`types.txt`, `migrations.txt`) |
| **Saved type names.** The file stores for example `"$type": "GrabbySlappy.AutoPairPref, GrabbySlappy"`. So namespace, class name, nesting and assembly name are part of the format | Otherwise the file can't be read | `Contracts` (`types.txt`) |

- Types saved as nested must stay nested where they are: `Plugin.LeashSkinLook`, `Settings.EmotePolicy`, `Settings.NoteWays`. Moving one out of `Plugin` breaks existing files.
- Settings nothing uses any more, kept so that files keep them: `ArmRebuild`, `AvoidBody`, `ElbowFlip`, `ArmClearance` (the old arm; two are still touched by migrations), `PhoneEyesByGame`, `DelayedFollowDrawn`, `PenisCollides`, `PenisBendMost`, `CumDistance`, `ToyClears`, `ClimaxSound`. Don't delete them and don't reuse the names.
- Added by the refactor: `DrawInPicture`, `LegacyWasOnOf`, `Migrated`, `Unknown`. With pull requests taken in: `PenisSoftTransfer`, `ShowStatuses`, `ShowAdultStatuses`.
- The submodules `Ape` and `Aftertouch` aren't changed by the refactor.

## 10. Switched off: Presence.Acts

`Presence.Acts` (`Presence.cs`) is `false` on `main`.

| | Off (now) | On |
|---|---|---|
| Somebody is gone | Counted, and logged as `[presence]` with logging on | Their `ByAddress` entries are dropped, then `Presence.Gone` is raised |
| Zone change | Logged | Entries of who isn't there are dropped |
| Logout | All entries dropped | The same |
| A loose body let go of | Its entries dropped | The same |

**Independent of it**: `Presence.Has` and the guarded getters always work. Not reading a gone address doesn't hang on `Acts`.

**Why it is off.** It isn't proven enough that nobody still there is ever called gone. A redraw may take someone out of the list and put them back. They would then lose what is kept for them. The log shows such a case as `BACK … the same one`.

**What was seen.** One game session on build `46ca094`: no such case with redraws, copies, actors, GPose in and out, turning off and on, and reloading. With `Acts` on, nothing failed there. Not covered: passers-by, NPCs, minions, mounts, a zone change, a teleport, a logout, sync plugins, Brio, pairs.

**To switch it on:**

1. With logging on, walk through a crowd, change zones, teleport, log out, and have pairs redraw.
2. If `BACK … the same one` never appears, take `Acts` out of `Presence.cs` and out of its tests (`tests/Presence`, `tests/Gone`).
3. If it does appear, find out for whom first.

**Until then** what is kept by address stays until logout. Ask `Presence.Has`, or compare `Presence.Number`, before you use it. Don't write code that relies on `Gone` being raised. Its only listener now is `actorSettings.StopEditing` (`Plugin.cs`).

## 11. The old arm: backup/old-arm

APE's arm is the only live one. The arms before it were cut out (`064c834`, `7f139fd`) and kept in `backup/old-arm/`, which has its own `README.md`.

| There | What it was |
|---|---|
| `Pr96/` | The arm of pull request 96, used when "New arm movement" was off |
| `ArmReach`, `ElbowSwing`, `NaturalArm` | The scored arm |
| `Hands.OldArm.cs` | Its part of `Hands.cs` |
| `SkinTrack.Torso.cs`, `BodyCapsules.cs`, `SkinSurfaceGame.Capsules.cs`, `SkinSurfaceGame.Reach.cs`, `SkinSurface.NearestReached.cs` | What only it needed from the body |
| `ArmJitter`, `ArmRecord` | Its measuring tools |
| `tests/` | Its tests |

It isn't built and nothing uses it. It last ran at tag `old-arm-last` (`03bfa75`). Pieces cut out of a larger file note the lines they came from. To try it, check out the tag; don't add the files to the build.

## 12. Where did X go

Whole files, what was in `Plugin.cs`, and methods that are gone: [porting.md](porting.md#4-files-that-are-gone-moved-or-split), sections 4 and 5. What was taken out for good: [fixes.md](fixes.md#removed). Here: the fields and helpers behind them.

### Moved or replaced

| Was | Is now |
|---|---|
| `CrashTrace.cs` | `CrashNote.cs` |
| `FreezeTest.cs`: the position and rotation hooks | `HeldPlayers.cs`. The test command is gone |
| `HeldPlayers.cs`: `held`, `heldLock`, `heldWriting`, `HeldTrueSpot` in `Plugin` | Inside the class `HeldPlayers`, `heldPlayers`. Asked by `Holds`, `ServerSpot`, `TrueSpot`, `Placing()` |
| `Climax.cs`, `CumStrands.cs`: `ShotPerStandIn`, `StrandTubes`, `StrandBoneBase`, `StrandPoints`, `CumBones`, `StrandModelSpacing`; `FluidTubeSpacing`, `DroolSpacing` | `StandInBones`, by name alone (`51afb0be`). `StrandsMost` is out, nothing used it |
| `HeldPlayers.cs`: `SelfSpotState` | `WalkWithPair.cs`, unchanged. What a pair says of itself: `SaysWhere`, beside it |
| `HeadLook.cs`: `WrapPi` | `PlainMath`, by name alone (`e1ec4abd`). The file is gone |
| `Leash.cs`: `leashZoom...`, `zoomLocked` and what was kept of the camera then | Inside `CameraZoom`, `cameraZoom` (`7174c863`): 5.41 |
| `WalkWithPair.cs`: `cameraYawMode` | Inside `CameraWay`, `cameraWay` (`2f1e9e9b`) |
| `PovHead.cs`: `povWritten` | Inside `HiddenHead` (`9fe6a5dd`) |
| `PhoneCamera.cs`: `phoneCamHeld`, `phoneCameraMode`, `fovWas` and the rest that was kept; `phonePivotKnown` | Inside `PhoneCamera` and `CameraHold`; `phoneCamera.OnPhone` (`924814ce`): 5.42 |
| `PhoneMouse.cs`: `crouchWheel`, `crouchWheelWanted`, `selfieMouseBlock`, `phoneRightClicks` | Inside `PhoneMouse`, `phoneMouse` (`571ddda2`) |
| `PhoneCollision.cs`: the `cameraSweep...` fields | Inside `PhoneCollision`, `phoneCollision` (`1a5021b3`) |
| `phoneAspect`; `phoneLightRest`; `photoHeld` | `phoneShape.Screen`; `phoneLight.Rests` (`d199bf76`); `photoKey.Held` (`dc511694`) |
| `Bodies.cs`: `clock`, `random`; `Hands.cs`: `lastDt`, `lastDtReal` | `FrameTime` (`6e83c88`) |
| `Hands.cs`: `viewAt`, `viewSize`; `Faces.cs`: `offScreenNow`, `offScreenFrame`, `FarFromCamera`, `FarAway`, `OffScreen`, `BothUnseen` | `Unseen` (`78ca975`) |
| `Bodies.cs`: `DrawnLalafell`; `Moans.cs` (now `Voices.cs`): `DrawnFemale`; `Interaction.cs`: `CameraPosition` | `BodyKind`, `GameCamera` (`803fba5`) |
| The maths of `Interaction`, `Hands`, `Faces`, `MouthFace`, `SkinTrack`, `KissLegs`, `LineUp`, `LeadWalk`, `PenisSoft` and `Dps` | `PlainMath`, `BoneMath`, `FaceMath` (`7f26918`): 5.21 |
| `Hands.cs`: `RestTurn`, `ReferenceModelTurn`, `ResetToReference`; `MouthFace.cs`: `FacePose`, `FaceBone` | `Skeletons` (`a7e8d61`) |
| `DpsReset.cs` in `Plugin` | The class `DpsReset`, same file (`feadfb2`) |
| `RpSmoke.cs`: `rpSmoke`, `rpWalks`, `rpAir`, `rpSmokeTime`; `rpSmokers`, `rpBreath`, `rpSmokeSpare` | Inside `SmokeAir`; inside `PropSmoke` (`0dca877`): 5.22 |
| `RpPour.cs`: `rpFlows`, `rpRuns`, `rpStreams`; `RpSteam.cs`: `rpSteamWants`; `RpEffects.cs`: `rpEffectStands`; `RpSounds.cs`: `rpGoing`, `rpLoops`; `RpBubbles.cs`: `rpSoap` | Inside `PropPours`, `PropSteam`, `PropFlash`, `PropSounds`, `PropSoap` |
| `RpItem`: `LiveOn`, `LiveMade`, `LiveTint`, `LiveOk`, `LiveAt`, `LiveFrom`, `ThickAt`, `Painted`, `Dyed`; `RpColour.cs`: `rpTables`, `rpLiveBroken` | Inside `DrinkColour` (`e6646c9`) |
| `RpColour.cs`: `RpKeptMix` | `RpWindow.cs`, still nested in `Plugin`: it is saved by that name |
| `RpMouth.cs`: `rpMouths`, `rpSeams`, `rpMouthsKnown`, `rpMouthsComing`, `rpMouthTries`; `RpSmoke.cs`: `rpLips`; `RpProps.cs`: `rpLipsOff`, `rpHeadKnown` | Inside `PropMouths`. Asked by `LipsOf`, `Known`, `ShapeOf`, `HangOf`, `LipsFor` (`c4f3752`, `97d2abb`) |
| `RpGripsKept.cs`: `rpGripsKept`, `rpGripsWork`, `rpGripsUsed`, `RpGripKept`, all static | Inside `Grips`, `grips` (`0075f30`, `b064ed9`) |
| `RpGripsKept.cs`: `rpGripsAtOnce` | `new Grips(atOnce: true)` (`b064ed9`) |
| `RpHead.cs`: `rpHeads`, `rpGazes`, `rpLookTo` | Inside `PropHeads`. Asked by `Off`, `Leant` |
| `RpHead.cs`: `phoneMoved`, `lensAimed` | `Phone.cs`, still `Plugin`'s (`d484b8d`) |
| `ClimaxBeat.cs`: pace, `BeatCalm` | `DpsSounds.cs`. The file is gone |
| `ShaftCollide.cs`: recording, `SoftLog*` | `SoftLog.cs`. The file and its body collision are gone |
| `LessGarbage.cs`: `MakeRoom` | `ByAddress.cs` |
| `RemoteHands.cs`: `identCache`, `myIdent*` | `PresenceIdents.cs` |
| `RpProps.cs`: `RpUnpack` | `PackFolder.cs` |
| `RpProps.cs`: when a glass's ice is made, settled and moved; `GlassIce.Pose` with a number of cubes to show | `IceInGlass`, one for each prop (`Ice`), without the game. `GlassIce.Pose` shows all of it, `GlassIce.Hide` none |
| `LeadWalk.cs`: `cloneIndices`, `objectsToDelete`, `ForgetCloneIndex`, `DeleteObjectNow`, `ObjectGoneAfter` | `OwnCharacters` in `OwnObjects.cs` |
| `LeadWalk.cs`: `MakeCharacter`, `CharacterIn`, `HideCharacter`, `DeleteCharacter`, `DeleteCloneIndex`, `ObjectGoing`, `DeleteQueuedObjects`, `ownCharacters`, `objectsGoing`, `MadeSlots` | `OwnObjects` in `OwnObjectsGame.cs`, `ownObjects` |
| `RpWeapon.cs`: `Loose`, `LooseModel`, `LooseSlot`, `loose`, `looseSlots`, `looseBad`, `looseMade`, `loosePosed`, `looseBodies`, `LooseWant`, `LooseOf`, `LooseHide`, `LooseDrop`, `LooseAgain`, `LooseNone`, `LooseUnposed`, `UpdateLoose`, `IsLooseBody` | `LooseModels` in `LooseModels.cs`, `looseModels` |
| `loose`, `looseSlots`, `looseBad`, `looseMade`, `loosePosed`, read from outside | Private in `LooseModels` (`af9cb919`). Asked by `LooseAll`, `LooseSettled`, `LooseFailed`, `LooseFailures`, `LooseMade`, `LooseLent`; told by `LooseModels.LoosePosed(model)` |
| `RpWeapon.cs`: `looseWorks`, `looseAgain`, `looseTriedAt`, `looseSkinPictures`, `looseFiles`, `looseTextures` | Inside `LooseLooks` (`4432efd3`) |
| `RpProps.cs`: `rpRigs`, `rpLoading`, `rpProblem`, `rpFolder`, `rpLooks`, `rpLookVersion` | Inside `PropPack` (`4432efd3`). Asked by `Rigs`, `Problem`, `Folder`, `Looks` |
| `elbowGrabbed`, `elbowAlong`, `holdElbowOff`, `holdElbowAlong` | Inside `ElbowPulls` (`434621c0`) |
| `RpWeapon.cs`: `looseRetired`, and the calls of the game for loose models | `OwnObjects` in `OwnObjectsGame.cs` |
| `looseLock`, `leashActorsLock` | Gone: one thread for all of it |
| `PhoneLight.cs`: `phoneLightTable` | `OwnObjects.LightThere` |
| `ownObjects.objectsGoing`, set and read by others | `ownObjects.AllGo()`, `ownObjects.AllGoing` |
| `TestClone.cs`: `testCloneIndex` | `testCopy`, an `Own`. `testClone` is its address |
| `FloorProbe.cs`: the list `FloorWords` | The class `FloorWords`, same file |
| `Sync.cs`: `WriteSyncFile`, `syncFileWritten` | `SettingsStore`, `SyncFileNow` |
| `WalkWithPair.cs`: `ForceStandardMovement`, `RestoreLegacyMovement` | `StandardMovement.cs` |
| `Fight.cs`: `fightDummy*`, `UpdateFightDummy` | `FightSparring.cs`, `UpdateSparring` |
| `ClimaxHeart.cs`: `groupClimaxReadyAt`, `heartCameFor`, `sequenceWasOn` | `SharedClimax.cs` |
| `LeashSkins.cs`: `WriteSkinMaterial`, `skinVersions`, `DeleteSkinMaterials`, `leashSkinFiles` | `WrittenFiles.cs` |
| `LeashActor.cs`: `lookFilesLock`, `leashTypeWritten`, `WriteCumSkeleton` | `WrittenFiles.cs`, inside `StandInLooks`, `CumSkeleton` |
| `LeashActor.cs`: `leashActors`, `LeashActor`, `RemoveAllLeashActors`, `UpdateLeashActors`, `PrepareLeashSkin`, `RefreshLooks` | Inside `StandIns` and `StandInLooks` (`772fb97e`, `1492d23d`): 5.54 |
| `duoState`, `UpdateDuo`, `DuoPacket` | Inside `PairEmotes`: `CurrentDuo`, `Stop()` (`09b93e3f`): 5.57 |
| `crowdShown`, `crowdOpen`, `FindCrowd`, `ShareCrowd`, `ApplyCrowd`; `WearIdleFace`, `KeepFaceForPhone` | `phoneCrowd`, `crowdLooks`; `wornFace.Wear`, `wornFace.KeepForPhone` (`5cb90484`, `bb892a2e`): 5.56 |
| `HairStart`, `HairEnd`, `ApplyDangle`, `CageState`, `KnotState` in `Plugin` | The same names in `hairFalls`, `dangles`, `cages`, `Knots` (`bc45172e`): 5.58 |
| `LooseModels`: `SkeletonRoom`, `SkeletonPlaces`, `SkeletonsFull`, `LooseRoom` and the count | `OwnObjects`; `LooseRoom` is `RoomForSkeleton` (`34e3fbba`, `55e12f30`): 5.8 |
| `SettingsWindow.Coral`, `.IconText`, `.ActionButton` and the like; `OptionsWindow.ToolButton`; `PanelHeading` and the other panels | `Look` (`89c55d6b`, `5227a8f8`): 5.60 |
| `UiZoom = ...` | `SetZoom(...)` (`d2fff7ed`): 5.60 |
| `PartialUndress.cs`: `ReadModMeta`, `Decide`, `PutBackStep`, `PartialOwners` | `ModMeta`, `ModOptions` (`d4d4405d`): 5.61 |
| `HandPreviewNative.cs`: `ghostTroubles`, `nativeGhostRetryAt`, `ghostDrawProblem` | `OverlayGate.cs` |
| `HandPreviewNative.cs`: swapping its renderer | `OverlaySwap.cs` |
| `HandPreviewNative.cs`: `NativeGhostHost`, `nativeGhostHost` | Class `Overlay` in `Overlay.cs`, `overlay` |
| `nativeGhostFrame`, `handleGhostFrame`, `rpGhostFrame`, `leanGhostFrame`, `smokeFrame`, `pourFrame`, `moodFrame`, `surfaceWish` | Layers of `overlay` (`OverlaySlots.cs`): `Show`, `Hide`, `Has` |
| `GhostFrameNow`, `SmokeNow`, `PourNow`, `MoodNow`, `SurfaceWanted`, `OverlayLayers.First` | `OverlaySlots`: `Ghost`, `Fresh`, `Any` |
| `surfaceSeen`, `surfaceWide` | `overlay.Seen`, `overlay.SeenWide` |
| `RpSurface.cs`: `surfaceDone`, `surfaceFar` | Inside `SurfaceLook`, `surfaceLook`. `surfaceFar` is `HowFar` to ask and `Saw` to tell (`a4db59f0`): 5.30 |
| `previewSubmitTicks`, `previewSubmits`, `initTicks`, `firstDrawTicks`, `targetCalls`, `targetSampled`, `targetSampledTicks` | `overlay.Taken` |
| `nativeSkinMesh`, `nativePlainMesh`, `handleMeshes`, `handleMeshWork`, `handleMeshNone`, `handleCapture`, `leanGhostMesh`, `leanGhostWork`, `leanGhostNone`, `leanGhostCapture` | Inside `GhostKept` |
| `SurfaceHands.cs`: `leanRoomed`; the choice of the hand at the end of `LeanHover` | `leanAsk` (`LeanAsk`), `LeanChoose`, same file (`f7cfba5`) |
| `LeashActor.cs`: `penumbraStart`, `penumbraStarted`, `OnPenumbraStart`, `PenumbraStartListen`, `PenumbraStartUnlisten` | `PluginStarts`: `Listen`, `Unlisten`, and `Penumbra()` in place of the flag (`0d2df80`) |
| `Actors.cs`: `animsMine`, `animsAsked`, `animSelf`, `animWatched`, `animListener`, `ActorLook`, `McdfLook`, `McdfReader` | `ActorAnimations`: `yours`, `missed`, `you`, `listened`; `ActorPenumbra`: `loading`; the last three in `ActorLooks.cs`, `ActorLook` no longer nested in `Plugin` |
| `RenderOrder.cs`: `renderOrderAt` | `OrderLooks.cs` |
| `RenderOrder.cs`: `Hooked` | `GameHooks` in `GameHooks.cs` |
| `renderHook`, `renderHooks`, `renderAddress`, `renderBehind`, `renderLooks`, `renderOnAt`, `CustomizeBeforeUs` | Class `RenderOrder`, same file. `Plugin` has `renderOrder` |
| `setPositionOriginal`, `setRotationOriginal`, `walkOriginal`, `getCameraPositionOriginal`, `updateRenderOriginal` | `Original` of the `GameHook` that has the hook's old name |
| `phoneCameraHookFailed`, `updateRenderHookFailed` | The rests inside `GameHook` |
| `Interaction.cs`: `slapNextAt`, `SlapGap`, `SlapUnderWay` | `SlapQueue.cs`, `SlapsSwinging` |
| `WeaponFollow.cs`: `WeaponBearers`, `weaponOwners` | `WeaponsNoteOf`, `FirstTouch.cs` |
| `toyboxBroken`, `remoteToyBroken`, `phoneLightFailed`, `soundBroken`, `soundDeviceWatchOff`, `walkProblem` | `Retry` and `Retries` |
| `soundOut`, `soundMixer`, `soundReverb`, `soundOutStopped`, `soundOutFailedAt`, `soundDevice*` | Inside `SoundEngine` and `SoundOutput` |
| `soundClips`, `slapTakes` | `sounds.Clips` (`SoundClips.cs`) |
| `soundHush` | `sounds.Hush` |
| `Crouch.cs`: `crouchLevel`, `gposeCrouchLevels`, `crouchFor`, `crouchWasGposing`, `crouchSelfCopy`, `selfLegsLevel` | Inside `Crouching`, `crouching`. Asked by `Level`, `Yours`, `GposeLevel`, told by `Set`, `LegsAt` (`9c150f2b`, `139f42a1`): 5.27 |
| `Crouch.cs`: `crouchSeen`, `crouchedEarly`, `crouchPosed`, `crouchShift` | The same. `SeenDown`, `PosedEarly`, `PosedNow`, `Shifts` with `Moved` and `Hung` |
| `Crouch.cs`: `kissLegsManual` | The argument `these` of `KissLegsApply` (`504611f2`) |
| `Kiss.cs`, `Oral.cs`: `kissLegsLick`, `kissLegsAt`, `kissLegsPaced`, `kissLegsTiptoe`, `kissBobStroke`, `kissLickNod`, `kissLickSway`, `kissLickFresh` | Parts of the argument `Lean` (`28ef0541`, `1b724369`): 5.33 |
| `Kiss.cs`: `kissLipsSteady` | Inside `Leaning`, `leaning`. Asked by `LipsNow`, told by `Forget` (`381b7d93`) |
| `Moans.cs`: `moanVoices`, `moanImpacts`, `moanPeaks`, `moanPace`, `moanPaced`, `faceActivity` | Inside `Voices`, `voices`. Told by `Impact`, `Peak`, `Pace`, asked by `Activity` (`a4a05b8f`): 5.34 |
| `Moans.cs`: `statsUnsaved`, `impactsSavedAt` | Inside `Tally`, `tally`: `Waiting`, `Due` |
| `Moans.cs`: `moanLevels`, `moanReads`; `MoanCues.cs`: `MoanCues` | Inside `VoiceTakes`: `Ready`, `Pick`, `Has`, `Count` |
| `SoundDemo.cs`: `demoThrusts`, `demoShaftAt`, `demoStrokes`, `demoFingers`, `demoOtherThrobs`, `demoBeatNext`; `DpsSounds.cs`: `holeWet` | Inside `DpsSounds`, `dpsSounds` |
| `SoundDemo.cs`: `demoSets` | Inside `RecordedSounds` |
| `Plaps.cs`: `plapTakes`, `plapLast` | Inside `Plaps`, `plaps` |
| `Climax.cs`: `ClimaxLength`, `ClimaxPulses`, `ClimaxPulseStrength`; `ReceiverClimax.cs`: `ReceiverBuild`, `ReceiverPeak`, `ReceiverAfter`, `ReceiverWaves` | `ClimaxTimes` (`2fc2b30a`) |
| `Sounds.cs`: `soundQueue`; `SoundDemo.cs`: `demoQueue` | Inside `Sounds`: `asked`, `askedClips`. Asked for by `Play`, `PlayClip` (`2a19a2e3` to `80dd5e66`) |
| `PairAudio.cs`: `pairChannels`, `nextAudioSweep`, `AudioPrefs` | Inside `PairSounds`; `pairSounds.Prefs` |
| `Bodies.cs`: `Plugin.Body`, `Plugin.Written`, `bodies`; `SkinTrack.cs`: `renderFrame`; `Hands.cs`: `handBodies` | `SkeletonBodies.cs`. `Body` and `Written` are types of their own, `renderFrame` can't be set from outside |
| `Leash.cs`: `hungMovedFrame`, `hungFollowed`, `leashFaceWritten`; `LooseChains.cs`: `looseWritten`, `anyBoneCache`, `anyBoneMissing` | `Skeletons` |
| `Hands.cs`: `deltaActors`; `FluidTest.cs`: `fluidDeltaActors` | `Follow`, `Follows`, `Followed`, `FollowedLast` (`SkeletonBodies.cs`). Whom the liquids want measured: `fluidMeasured` |
| `Hands.cs`: `tubeOn`, `tubeAt`, `tubeDir`, `tubeRadius`, `tubeSlope`, `tubeBelow`, `tubeAbove` | `solve.Tube`, a `Tube` or null (`0bc1d773`): [6](#how-a-set-of-hands-is-posed) |
| `Hands.cs`: `fingerThickness`, `fingerDelta`, `wrapHold` | `solve.FingerThick`; `solve.HandDelta`, which it was a copy of; the argument of `WrapFingers` (`485a5b03`, `0bc1d773`) |
| `SkinPoints.cs`: `contactOn`, `contactAt`, `contactNormal`, `contactVersion`, the `contactGrid...` and `contactBox...` fields | Inside `Contact`, `solve.Contact` (`6f0d68aa`, `f862c1ba`) |
| `WalkWithPair.cs`: the calls of `GposeTick`, `HoldPoseTick`, `SlapBackTick` and three more in `UpdateWalkWithPair` | Steps of their own in `UiOn`, `Frame.cs` (`9f80e9f`) |
| `SkinPoints.cs`: `skins`, `skinUpgrades`, `TidySkins`, `RequestSkin`, `Signature`, `ModelFiles`, `ReadSkin`, `LoadSkin`, `CollectionOf`, `AskOnFrame` | `SkinLibrary` (`SkinLibrary.cs`, `SkinReading.cs`), who has one inside `SkinKeeper`. `CollectionOf` is `SkinDraw.Collection()`, `AskOnFrame` is gone: the step `skin paths` asks. `skins.TryGetValue(a, out var c) && c.Done` is `Skin(a) is { } c` |
| `Plugin.SkinCloud`, `Plugin.SkinVertex`, `Plugin.HandPoint` | Types of their own, `SkinCloud.cs` |
| `SkinCloud`: `FrameStamp`, `FrameMats`, `FrameOk` | Inside `SkinNow`, by who has the skin (`fc933f1`). `Array.Fill(cloud.FrameStamp, -1)` is `skinNow.Forget(actor)` |
| `SkinCloud.ClimaxPosedFrame` | `Body.ClimaxPosedFrame` (`5b7ee13`) |
| `HandPreview.cs`: `skinFramesKept` | Inside `SkinNow`: `Keep`, `PutBack` (`fc933f1`) |
| `SkinSurfaceGame.cs`: `RequestSurface`, `BuildSurface` and the surfaces' upkeep | `SkinSurfaces.cs` |
| `HandPreviewBase.cs` | `SkinBaseHands.cs` |
| `LeashPets.cs`: `CreatureCloud`, `creatureSkins`, `RequestCreatureSkin`, `LoadCreatureSkin` | `CreatureSkins`, `CreatureSkins.cs` (`7c0d3485`) |
| `Dps.cs`: `dpsNow`, `dpsAnal`, `dpsFinger`, `dpsFingerNone` | `scene.Dps`. On the butthole and fingering are part of each `DpsLink` (`b2e9b68`) |
| `GposeScene.cs`: `dpsAnalBeforeGpose` | Part of `dpsBeforeGpose`, a `DpsLinks` |
| `HandDps.cs`: `handStrokesNow`; `Kiss.cs`: `kissNow`; `Oral.cs`: `oralNow`; `Carry.cs`: `carryNow` | `scene.Strokes`, `scene.Kisses`, `scene.Mouths`, `scene.Carries` (`d2d5ec4`) |
| `MeasuredBody.cs`: `measured` and who is measured; where each part is; the types; the DPS spots and the plug; the tip | `MeasuredBodies.cs`; `MeasuredParts.cs`; `MeasuredWhat.cs`; `MeasuredSpots.cs`; `MeasuredTips.cs` |
| `MouthFace.cs`: `mouthStates`, `mouthRooms` | Inside `OpenMouths`, `openMouths`. Told by `Note`, `Lick`, `MeasureRoom`, asked by `Inside`, `Now`, `Room` (`27c1189c`): 5.28 |
| `MouthFace.cs`: `mouthStrokes`, `mouthSounds` (when a mouth is heard next) | Inside `MouthSounds`, which `Plugin` has as `mouthSounds`. Told by `Stroke`, `Lick` (`27c1189c`) |
| `MouthFace.cs`: `mouthWritten`, `mouthWrittenNow`, `mouthDrawn` | Inside `PosedBones`. Asked by `Start`, `Shown` (`54dbd13b`) |
| `MouthFace.cs`: `faceDrawnNow` | Inside `Faces`, `drawn` (`900f9940`, `fc238547`) |
| `Faces.cs`: `faceMoods`, `faceWrites`, `faceShapes`, `faceImpacts`, `faceDrive`, `faceRandom`, `eyesOnTarget`, `eyesRolled`; `FaceDynamics.cs`: `faceVoices` | Inside `Faces`, `faces` (`fc238547`): 5.43. What was kept of a face's shape goes with what was written on it, in `FaceWrite` (`bc3d4573`) |
| `Expressions.cs`: `faces` (the list), `faceIndex`, `neutralFace`, `kissFace`, `myFace`, `myFacePlays`, `faceHolds`, `faceResets` | Inside `HeldFaces`, `heldFaces` (`04d7809e`). **`faces` in `Plugin` is the class `Faces` now** |
| `ExpressionStyles.cs`: `exprStyleIndex`, `exprCycling`, `exprDemoUntil`, `exprDemoAsk`, `exprDemoActor` | Inside `FaceDemo`, `faces.Demo` (`2deb9d14`) |
| `HoleOpen.cs`: `holeStates`, `holeCameIn`, `holeGapeTest`, `clitNudges`, `clitPosed` | Inside `OpenHoles`, `openHoles`. Told by `Note`, `CameIn`, `GapeTest`, `LickClit` (`1415dbe6`) |
| `HoleFit.cs`: `holeFitted` and its lists | Inside `HoleFits`, `holeFits` (`1415dbe6`) |
| `Dps.cs`: `dpsWeight`, `dpsShaftMetres`, `dpsShaftRaw`, `dpsShaftSeen`, `dpsBentAt`, `dpsTips`, `mouthFitThin` | Inside `DpsBender`, `dpsBender`. Asked by `Metres`, `MetresRaw`, `BentLately` (`d4fe7836`): 5.29 |
| `Dps.cs`: `dpsLeft`, `dpsAfter`, `dpsAcrossAfter`; the recording's | Inside `ShaftAfter`; `DpsRecording` (`d4fe7836`) |
| `Dps.cs`: `dpsDefaults` | `SpotDefaults`, by name alone as before (`d03fe27a`) |
| `DpsProp.cs`: `dpsPropOn` and the other sixteen | Inside `TestToy`, `testToy` (`55617d6a`) |
| `LineUp.cs`: `lineUp`, `linedUpFor`, `lineUpSeen`, `lineUpFrozen`, `dpsWereOn`, `dpsDraws`, `heelsLast`, `alignBase` and the rest | Inside `LineUps`, `lineUps` (`13bdb127`): 5.31 |
| `LineUp.cs`: `animSyncs` | Inside `LineUps`. Asked for by `SyncSoon` |
| `LineUp.cs`: `alignNudge`, `alignNudgeTurn`, `alignDrawerOpen` | `lineUps.Nudge`, `NudgeTurn`, `DrawerOpen`, to read. Told by `Put`, `Drawer` |
| `DpsSpeed.cs`: `dpsSpeedOwn`, `dpsSpeedWhose`, `dpsSpeedSeq`, `dpsSpeedSeen`, `dpsSpeedInGroup`; `AnimSync.cs`: `animPacing` | Inside `DpsSpeeds`, `dpsSpeeds`. Asked by `OwnSpeed`, `Paces` (`127d128a`) |
| `Dps.cs`: `DpsGraceSeconds` | `DpsLinks.GraceSeconds` (`127d128a`) |
| `SceneAlign.cs`: `ScenePlace`, `scenePlaces`, `sceneAlignAsked`, `sceneAlignDone` | Inside `SceneAligns`, `sceneAligns` (`0353b9b8`) |
| `ArmHold.cs`, `ArmTold.cs`, `ArmMeet.cs`, `ArmPreview.cs`, `HandGrasp.cs`: `armBodies`, `armScenes`, `armHands`, `armTrunk`, `toldPeople`, `armLooks`, `graspHands`, `metArms` and the rest | Inside `Arms`, `arms` (`5b08e684`): 6. `metDrag` is in `GrabMesh.cs` |
| `MdlReader`, `ModelShelf`, `ReadModel` | APE's reader, `ModelReader`, `OpenModel` (`4b3df3e5`): 5.99 |
| `RaceDeformer` | `SkinRaces`, in the same file (`4b3df3e5`) |
| `SkinVertex.Surf`, `SurfacePickScratch`, `SurfaceLandScratch` | In `SkinCloud.Built`: `PointToSurface`, `Pick`, `Landing` (`bb9687a1`) |
| `Hands.cs`: `handLock`, `upDownMirror`, `UpdateHandLock`, `Unlock`, `ReleaseHands` | `HandModes` (`665fb29f`): 5.100 |
| `Hands.cs`: `TryPlanHands`, `HandFor`, `HandForTheirs`, `HandReaches`; `NewPlannedHold`, `StartGrip`, `RefreshHold`, `TargetFor`; `TryStartHands`, `TestHold`, `EndHandFromUi` | `HandPlans`; `HandGrips`; `HandGrabs` (`1f782589`) |
| `Hands.cs`: `ApplyHands`, `RefreshHands`, `HandsDetail`, `HandsAfterKiss`; `KeepOrLetGo`; `NoteHand`, `DrawHandDebug`; `handsPosedNow`, `StartAfterHands`, `RememberAfterHands` | `LiveHands`; `HandReach`; `HandOverlay`; `HandFrame` (`6e957484`) |
| `Interaction.cs`: `Target`, `Press`, `Grabbing`, `GrabCircles`, `GrabMesh`, `GrabMath`, `SlapImpacts` | A file each, of that name (`297072df`) |
| `BreastGrips` | `HandGrips` and `HandGrabs` themselves (`0f7982cd`) |
| `LetGoOfEverything`, `letGoCount`, `letGoWas`, `letGoUntil` | `LetGoOfAll`: `Now(why)`, `Count`, `JustNow` (`9bff8fb6`): 5.102 |
| `ShaftGrip.BendWorld`, `StartBend`, `LastBend` | Gone: nothing ever set the first (`6146efe1`) |
| `OptionsWindow` inside `Plugin`, `DrawDroolPick`, the DPS pages | Classes of their own (`d3d23607` to `ef88438c`): 5.101 |
| `Body.PreSkeleton` | `Body.PreRig` (`e5a2e855`) |
| `RemoteToyProps.cs`: `remoteToyRests`, `toyShakes`, `toyRandom`, `ownToyWritten`, `toyStandInsAsked`, `ringSkins`, `toyNippleRest`, `vibeSoundNext`, `toyTrembleAt` and the rest | Inside `ToysOnBodies`, `toysOnBodies` (`ce1c7b68`): 5.32 |
| `Bodies.cs`: `outCold`, `outColdMe`; `RpPassOut.cs`: `PassedOut(who)`, `OutNow` | `PassedOut.Is(who)`, `PassedOut.Me` (`43943868`): 5.39 |
| `RpPassOut.cs`: `sleepy`, `outMine`, `outBodies`, `outKey`, `outWas`, `outKeysSaid` | Inside `PassedOut`, `passedOut` (`cd6126c3`) |
| `CumStyle.cs`: `cumLookSolid` | Nothing: it was read nowhere (`8b9c6414`) |
| `CumLooks.cs`: `liveLookSlots` | Inside `FluidLooks`, `fluidLooks` (`81985c2c`): 5.40 |
| `CumGroup.cs`: `cumGroup` (the set), `cumGroupActors`, `cumGroupTerritory` | Inside `CumGroup`, `cumGroup`: `Added`, `Around` (`8f8a5699`): 5.40 |
| `CumShotSlots`, `CumStrandSlots`, `KeptSlots`, `FloodStreamSlots`, `FloodPoolSlot`, `StringDripSlot`, `PullRopeSlot`, `OtherLiveSlots`, `DripSlot`, `SquirtSlot`, `MilkSlot`, `DroolSlot` | `FluidSlots`: `Shots` (the strands' too), `Kept`, `FloodStreams`, `FloodPool`, `StringDrip`, `PullRope`, `OthersShots`, `Drip`, `Squirt`, `Milk`, `Drool` (`abaf6d7d`) |
| `RemoteToy.cs`: `remotePhoneAt` | `RemotePhoneAt()`, asked when it is drawn (`6a5583ba`) |
| `CharacterSigns.cs`: `GestureNames`, `GestureShape`, `GestureTarget`, `PairedSign`, `DevOnlySign`, `SignIcon`, `SignElbowPole`; `SocialSigns.cs`: `AccentShape`, `SocialTarget`, `AtFace`, `GestureLook`; `HandSigns.cs`: `SignKeys`, `SignLabels`, `SignDefault`, the phone's shapes; `SignEditDefaults.cs`; `SignFaces.cs`: `SignFaceLayers` | `SignTables` (`722efae4`): 5.44. `MySignEdit` is in `SignEdit.cs` |
| `CumKeep.cs`: `keptGroups`, `keptOrder`, `keptOwnerAt`, `keptOwnersWanted`, `keptSlotSince`, `foreignShooters`, `keptOnMe`, `keptCleanActorsAsked`; `ClimaxHeart.cs`: `cleanAsked` | Inside `KeptFluid`, `KeptStore`, `KeptOwners` and `KeptDrawing` (`01de2585` to `4324701b`): 5.45 |
| `DripPuddle.cs`: `dripPools`; `FluidSync.cs`: `puddlesLaid`, `puddleState`, `SyncPuddles`, `RemotePoolKey` | Inside `Puddles`, `puddles` (`0c7e0dc7`): 5.45 |
| `HandPoser` and its files: `ApplyHandSet` and its parts, `handSolves`, `ghostSolves`; `SkinNow.Keep`, `PutBack` | `HandPoser` (`e91ad854`, `839fd52a`): 6. The last two are gone (`c87e1a19`) |
| `RpDrunk.cs`: `tipsies`, `tipsy`; `RpCaffeine.cs`: `caffeine`; `RpTipsyBody.cs`, `SurfaceBody.cs` | Inside `Tipsiness`, `TipsyScreen`, `StandingBody`; the numbers in `LeanMath` (`d55f2ca8`, `e422aed1`): 5.47 |
| `RpProps.cs`: `rpItems`; `RpClear` | Inside `Props`: `props.All`, `props.Clear` (`708e25a7`): 5.46 |
| `TimelineRec.cs`: `TimelineWho`, `TimelineNowOf`, `TimelineGroup`, `TimelinePartner` | `Playing` (`2d8bf8a5`): 5.48 |
| `Doings.cs`: `Who`, `AsOf`, `APair`, `AnActor` | `Names` (`b14b4f69`): 5.49 |
| `HonorificTitle.cs`: `titleFailed`, `HonorificStop`; the row `honorific listener` | Inside `HonorificTitle`, with a `Retry`; `Stop(why)`; `PluginStarts` listens (`dd7cfa85` to `b5e73e40`): 5.50 |
| `Jiggle.cs`, `React.cs`, `BellyFill.cs`, `BellyBone.cs`: their fields; `ToyFeelings` | Inside `Jiggles`, `Reactions`, `Bellies`, `JiggleSync` (`028b427c`, `49de296d`): 5.51 |
| `Toys.cs`: `toyLink` and the rest; `Plugin.DefaultToysUrl` | Inside `OwnToys`; `Settings.DefaultToysUrl` (`f3c109a0`): 5.52 |
| `EmoteRecord.cs`, `FaceRecord.cs`, `SnapWatch.cs`, `JitterWatch.cs`, `HeadWatch.cs`, `FloorDebug.cs`, `TestClone.cs`: their fields | Inside the classes of 5.53 (`472fefe4`, `2ed35907`) |
| `CharacterSignState`, `ReadCharacterSign`, `ReadPoint`, `SignEditRead`, `SignEditClamp`, `SignEditKept` | `SignText` (`722efae4`) |
| `Ipc.cs`: `ipcVersion`, `ipcIsEnabled`, `ipcDpsIsOn` and the other gates; `IpcGpose.cs`: `ipcGposeOff` | Inside `IpcGates`, `ipcGates` (`59338f06`): 5.35 |
| `IpcGpose.cs`: `TimingIsTheirs`, `PosedByIpc`, `SpeedByIpc`, `dpsPoseByIpc`; `ipcSettingsTouched`; `dpsLiveAsks` | `ExternalTiming`; `IpcSettingsChanges`; `Consents` (`595e2930`, `3daeed89`, `1d3a1eac`): 5.104 |
| `IpcFields.cs`: `IpcField<T>`, `IpcSchema`, `IpcValues`, `IpcRead` and the rest that needs no feature | The static class `IpcFields`, in the same file (`1d6ea4a4`) |
| `handsOwn`, `gposeHands`, `parkedHands`, `handDps` in `Plugin` | `holds.Own`, `.Others`, `.Parked`, `.Dps` (`31e97cf6`): 5.62 |
| `handsScoped`, `selfScoped` | `Acting` (`1e4f0460`): 5.62 |
| `Plugin.HandHold` and its fields | `HandHold`, in eight parts (`2d6509f0` to `731ac0ed`): 5.62 |
| `WhoseSettings.cs`; `gposeSettings`, `gposeStyles`, `gposeEditing`; `configOverride` | Inside `ActorSettings`; the last is gone, the pages are handed their settings (`4a6033fb`, `360fd797`): 5.63 |
| `SupportSettings.cs`: the list of words in `CommandWords`; the comparisons in `OnCommand` | `CommandTable` (`ee7879cc`): 5.64 |
| `Climax.cs`, `CumStrands.cs`, `ShotHits.cs`, `CumAim.cs`, `CumEyes.cs`: `shotPieces`, `strands`, `CumSticksTo`, `ApplyCumAimShafts`, `ClearCumEyes` in `Plugin` | `Shots`, `ShotHits`, `CumAim`, `CumEyes`: 5.65 |
| `StrandPoint`, `CumStrand`, `ShotPiece`, `OwnPoint` in `Plugin` | Types of their own, in the same files or `Shots.cs` |
| `CumFlood.cs`, `CumPullOut.cs`, `StringDrip.cs`, `DripTest.cs` | `Flood`, `PullOutRope`, `Strings`, `Drips`: 5.65. The files kept their names |
| `gposeFilled`, `fillDrips` | Inside `Drips`: `GposeActorFilled(who)`, `PushOutHole(who)`, `ForgetFills()` |
| `FluidTest.cs`, `FluidActors.cs`, `FluidSync.cs` | `Jets`: 5.65 |
| `fluidPicking`, `PickFluid`, `DrawFluidSpots` | `FluidPick`, `fluidPick` |
| `droolPick`, `UpdateDroolPick`, `DroolForPhone` | Inside `Drool`: `Picking`, `PickSpot`, `StopPicking`, `ForPhone()`. `DrawDroolPick` is in `OptionsWindow.cs` |
| `WalkWithPair.cs`: `walkTarget`, `walkFacing`, `WalkDetour`, the jumps, legacy movement; `ClickMove.cs` | `Walker`: 5.66 |
| `WalkWithPair.cs`: `PresenceStart`, `ObjectAt`, `ObjectAlive`, `ObjectPlace` | `PresenceGame` |
| `WeaponFollow.cs`: `WeaponsNote`, `WeaponsFollow`, `HideCarriedWeapons` | `WeaponFollow`: `Note`, `Follow`, `HideCarried` |
| `WrapAngle` | `WrapPi`, which did the same |
| `LeadWalk.cs`: `npcClones`, `StartClone`, `UpdateClones`, `ForgetClone`; `PairCopies.cs`, `FloorProbe.cs` | `Companions`: 5.67 |
| `LookOf`, `LooksRight`, `ApplyLook`; `HideHiddenNamePlates`, `UpdateTargetCircle` | `CopyLooks`; `HiddenNamePlates`, `TargetCircle` |
| `ToyBox.cs`: `Toys` and the other tables; the arithmetic; `toyInHand`, `toyboxNow`, `PutToysAway`, `ApplyToybox`, `ToyboxTaken`, `ToyStandInActor` | `ToyKinds`; `ToyMaths`; `Toybox`: `HeldIn(side)`, `Now`, `PutAway()`, `PoseHeld`; `ToyPosing`: `Taken()`, `IsStandIn(actor)`: 5.68 |
| `PropHands.cs` in `Plugin`: `rpArms`, `RpTrack`, `RpArmWeight`, `RpEditOf` | `PropHands`: `RpArmOf(who, side)`, and the others by their names: 5.69 |
| `rpSaid`, `RpFreeHand`, `RpDo`, `RpLetUp`; `rpBar`; `rpMaking` | `PropDoings`: `Say(why)`, `Equip`, `FreeHand`, `RpDo`, `RpLetUp`; its `Sips`; its `Drinks`: 5.69 |
| `RpItem`'s start, holder and progress on the way to a hand | `RpItem.Way`, a `PropWay` |
| `Carry.cs` in `Plugin`: `carries`, `carriedByOwner`, `sceneCarries`, `CarryStop` | `Carrying`: `CarryCount`, `CarriedBy`, `SceneCarries`, `CarryStop`: 5.70 |
| `carryPosed`, `carryCarriers` | `scene.CarryMoved(who)`, `.Carrier(who)`, `.InCarryPose(who)`, `.CarriedCount`, `.CarrierCount` |
| `carryEase`, `ApplyCarry`, `CarryReach`, `CarryShown` | `CarryPoser`, from `Carry.cs` into `CarryPoser.cs` |
| `Plugin.RemotePlayer` and its fields side by side | `RemotePlayer`, its fields in parts by feature: 5.71 |
| `ReceiveState`'s `Part(...)`, `badStateSaid` | `StateIn`, its list in `MakeStateIn`: 5.11 |
| `ConsentRules.cs`, `ConsentPrompt.cs`, `HandConsent.cs`, `LeashConsent.cs` in `Plugin`: `handsOnce`, `leashDenied`, `kissAsking` and the rest | Inside `Consents`: 5.72 |
| `carryOnce`, `tailDragOnce`, `carryDenied`, `carryAsking`, `toyOnce`, `remoteToyOnce`, `undressDenied`, `fightDenied`, `dpsOnce`, `shotRefused` | The same |
| `HoldPoses.cs` in `Plugin`: `HoldPoseTick`, `HoldKinds`, `sceneHoldPicks` | `HoldPoses`: `Tick()`, `KindFor`, `Pick`; the ways in `HoldPoseData`: 5.73 |
| `AnimSync.cs` in `Plugin`: `animMine`, `animHeld`, `AnimHeld`, `AnimState`, `UpdateAnimSync` | `AnimationSync`: 5.74 |
| `Perf.cs`, `PerfRecord.cs` in `Plugin`: `perfOn`, `PerfFrame`, `PerfCommand` | `Perf`: 5.74 |
| `Sync.cs`, `AutoPair.cs`, `CodeTrust.cs`, `KnownCodes.cs`, `OnlineCount.cs` in `Plugin`: `sync`, `syncUid`, `syncPeers`, `autoPairUids`, `TryGetAuthorizedOwner`, `AutoPrefFor` | `ServerLink`, `PairRoster`, `PairList`, `AutoPairs`, `KnownCodes`, `OnlineCount`: 5.75 |
| `CommandKeys.cs`, `KeyCombos.cs`, `KeyConditions.cs` in `Plugin`: `typingNow`, `CapturingKey`, `ComboDown`, `carryKeyWas` and the other six | `Keys`: 5.76 |
| `CumKeepSync.cs` in `Plugin`; `RemotePlayer.Liquids.KeptIn` | `KeptFluidSync`: 5.77 |
| `Fight.cs`, `FightPose.cs`, `FightRound.cs`, `FightDraw.cs` in `Plugin`: `fightOn`, `fightMe`, `FightActive` | `Fight`: 5.78 |
| `RemoteToy.cs` in `Plugin`: `remoteToyFelt`, `toyRuns`, `UpdateRemoteToys`, `remoteToySides` | `ToyRemote`, `RemoteToyWindow`: 5.78 |
| `Kiss.cs` in `Plugin`: `kissMode`, `kissTarget`, `kissTilt`, `kissWeight`, `kissDone`, `kissTimedOn` | `KissControls`, `Lips`, `Kissing`, `KissBones`: 5.79 |
| `Hug.cs` in `Plugin`: `hugOn`, `hugPending` | `Hugging`; the two grips in `Holds`: 5.79 |
| `Oral.cs` in `Plugin`: `OralSetOf`, `OralLickOf`, `OralOnPussy`, `oralRuns`, `oralLegs`, `ApplyOral` | `Oral`: `SetOf`, `LickOf`, `OnPussy`, `Apply`: 5.79 |
| `RpSync.cs`, `RpTold.cs`, `RpSharing.cs`, `RpFeed.cs`, `RpPlaced.cs` in `Plugin` | `PropOwners`, `PropWords`, `PropMessages`, `PropSharing`, `PropOffers`, `FlameDrag`: 5.80 |
| `RpBaking.cs`, `RpPropTest.cs`, `RpPropCount.cs` in `Plugin` | `PlainModels`, `PlainLooks`, `PropBench`: 5.80 |
| `Dps.cs` in `Plugin`: `myDps`, `dpsHeld`; `DpsHoleWorld`, `DpsHoleFor` | `DpsSession`, `PosedDps`, `DpsCommands`, `DpsFrame`: 5.81; `holeSpots.World`, `holeSpots.For` |
| `Climax.cs`, `ReceiverClimax.cs`, `SoloClimax.cs`, `ClimaxHeart.cs`, `GposeHeart.cs` in `Plugin`: `climaxMoved`, `soloPace`, `PenisTipWorld` | `Climaxes`, `ClimaxHearts`, `ShaftOpening`: 5.86 |
| `TimelineRec.cs`, `TimelineSequence.cs`, `ClimaxCapture.cs`, `FaceCapture.cs` in `Plugin` | `TimelineRecorder`, `Sequence`, `ClimaxCapture`, `FaceCapture`: 5.86 |
| `HandSigns.cs`, `CharacterSigns.cs`, `SocialSigns.cs`, `SignFaces.cs` in `Plugin`: `characterSign`, `mySign`, `signArms`, `signWeight` | `SignSelection`, `Signs`, `SignsWindow`: 5.84 |
| `LeadWalk.cs`, `LeadSwap.cs`, `MountRelease.cs`, `PairBreak.cs`, `Watchers.cs` in `Plugin`: `led`, `idled`, `selfVelocity`, `tailLedNow` | `Leading`, `LedAnimation`, `DrawOffset`: 5.83 |
| `Leash.cs`, `LeashGPose.cs`, `Balloon.cs` in `Plugin`: `leashLines`, `leashCarry`, `poseLeashes` | `Leashes`, `Balloons`, `LeashCommands`, `LeashYanks`, `LeashReach`: 5.83 |
| `Leash.cs`, `PhoneCarry.cs` in `Plugin`: `ApplyLeashes`, `PoseLeash`, `ropeGrounds`, `cuffs`, `carryWeight`, `leashFistPosed` | `LeashRopes`, `LeashArms`: 5.85 |
| `PenisSoft.cs`, `PenisMode.cs`, `PenisPat.cs`, `TipDrawn.cs` in `Plugin`: `softStates`, `PenisModeOf`, `inBoneUpdate` | `Shafts`, `PenisModes`, `PatHands`, `ShaftTips`, `Skeletons.inBoneUpdate`: 5.81 |
| `DpsWindows.cs`, `HolePresets.cs`, `BodyView.cs` in `Plugin` | `DpsWindow`, `DpsConfigWindow`, `DpsProfiles`, `HolePresets`, `HoleSeeThrough`, `BodyView`: 5.81 |
| `StatusNotes.cs`, `ServerInfoBar.cs` in `Plugin` | The classes of those names, and `NoteStyle`: 5.82 |

### Caches now on Rig

These fields of `Plugin` are gone. What they held is a field of `Rig`, at the end of the file of its feature:

`carrySkeletons`, `faceKeptOf`, `faceTellsOf`, `faceBoneIndex`, `fightSkeletons`, `gripBoneLocal`, `restTurns`, `holeFits`, `jiggleBelow`, `leashBoneCache`, `mouthRows`, `mouthLogged`, `softAxes`, `softRests`, `eyeBonesOf`, `phoneEyesAt`, `povHeadTrees`, `rpHandForms`, `seatOffsets`.

### If you know one of the two versions only

| You know | New to you, but **not** made by the refactor |
|---|---|
| Upstream (`4787f92`) | From Slappy: `ArmHold`, `ArmPreview`, `ArmTold`, `HandGrasp`, `PosedArm`, `HandWay`, `FreeElbow`, `BodyView`, `AnimPace`, `DpsRestHands`, `SkinSurfaceGame` |
| Anything before 0.1.1933 | From upstream's 0.1.1933: the files of [5.18](#518-what-came-with-011933) |
| Slappy (`e81d70f`) | From upstream: `QuickBar*`, additions to `Rp*`, `SurfaceHands`, `SurfaceBody`, `KnownCodes`, `CountsFile`, `LegHandle`, `ArmCores`, `BoneName`, `FilesAhead`, `HookOriginal`, `LeanAgain`, `LipRest`, `PropBubble`, `PropOver`, `SlapBack` |

Upstream's files `ArmComfort*`, `ArmHelper*`, `ArmNatural*`, `ArmOutline`, `BlendArc`, `ElbowSwing`, `HandPreviewKeep`, `NaturalArm`, `PoseReads`, `ReachRound`, `SkinMesh` and `ArmJitter` are in `backup/old-arm/`, some of them under `Pr96/`.

A branch from before `860ce2c` will conflict in nearly every file, because of the visibility sweep. See `porting.md`.

## 13. Known limits

Limits of the structure. Open bugs are in `fixes.md`.

- While `carry: pose` rests after errors, who is carried stays as last known.
- A skeleton remade within a phase, with the same address, bone count and list addresses, is only noticed in the next phase.
- A loose model or light that isn't in the world's list is forgotten, not freed. If somebody else's was made at the address of the phone's light and is a light too, it isn't told apart.
- Under Wine the plugin doesn't look for the sound device the game uses (`AudioSessions.WhereTo`).
- After a dye that threw, a glass keeps its old colour until the next try and isn't made anew meanwhile. By reading.
- A mod's file changed with the same date and the same size isn't read again (`ModMeta.cs`).
- GPose copies are matched by name when Penumbra isn't there.
- If a game update moves the bone update or the movement input, looking for it again goes through the whole of the game's program once an hour, on the game's thread. How long that holds a frame up wasn't measured.
- With `Presence.Acts` off, the skin of somebody who has gone stays for two minutes after it was last asked for, as before.
- Minions' skins aren't kept by `SkinKeeper` and aren't counted among the two read at once.
- The first grab on somebody still works out where the hand lands in the frame, and a skin's first reading the skeleton's rest pose.
- `bodies` and `handBodies` are open to every file, and several look in and take out. Planned: closed in 6.5, with the springs.
- `LooseModels` is handed its twelve questions as functions: it can't know the class that answers them, which is in a higher layer. The count of skeletons is out of it since U6.
- Another character logging in while the plugin is turned off gets their own support log file only once it is on. Until then lines go into the last character's file, with its numbers for people. No name gets out by that. By reading.
- `SupportLog.Now` and `ActionWatch.Now` are static, as `CrashNote.Now` is: a line can come from any thread and from classes that don't know `Plugin`.
- Unloading can take up to 5 s longer when something in the background can't be cut short: 5.14 says what. On `36fe582` it took 1.0 to 1.6 s: [performance.md, 2.2](performance.md#22-loading-and-unloading).
- How long it takes to make the settings' text wasn't measured.
- `Overlay`, `GhostKept` and the renderer (`NativeGhostGpu`) are classes of their own but still use types and static helpers nested in `Plugin`: `NativeGhostFrame`, `CaptureGhostSkin` and others. They ask nothing of the plugin's instance.

## 14. The target structure, as it was planned

**Done.** All stages have landed, and `source/Forward/` and `Plugin old` are gone. The layers as they are: [ARCHITECTURE.md](../ARCHITECTURE.md#the-layers). This is the plan as it stood on the way. Names may change. The steps of stages 4 to 7 weren't checked line by line.

### Layers

A class uses its own layer and the ones below. Each class's layer, and what each file still in `Plugin` will be, is in `tests/Structure/layers.txt`, which is on main and held by the suite. `Plugin` makes them all and passes them in. No container, no event bus, no interface with only one user.

| Layer | Planned classes |
|---|---|
| 1 Base | `CrashNote`\*, `FrameSteps`\*, `GameHooks`\*, `Presence`\*, `OwnObjects`\*, `SettingsStore`\*, `Background`\* |
| 2 Scene | `Scene`\*: the facts of the frame, who is with whom. No game in it. Below the body, because the arms ask it who is in a DPS |
| 3 Body | `Skeletons`\*, `GameCamera`\*, `Unseen`\*, `BodyKind`\*, `HiddenHead`\*, `SkinLibrary`\*, `Overlay`\*, `Arms`, `SoundEngine`\* |
| 4 Features | `Holds`\*, `HandPoser`\* (one instance for the real hands, one for the ghost), `HandPreview`, then the others |
| 5 Edges | `StateCodec`, `Consents`\*, `Pairs`, IPC, windows, commands, keys |
| 6 | `Plugin`: only the wiring |

\* exists on main in some form, see section 5.

### Stages

| Stage | Planned |
|---|---|
| 3 Owners | 3.1 `GameHooks` (landed), 3.2 `Background` (landed), 3.3 `Overlay` (landed), 3.4 `OwnObjects` (landed), 3.5 `SoundEngine` (landed), 3.6 `Skeletons` (landed), 3.7 `SkinLibrary` (landed) |
| 4 Hands and preview | 4.0 `SkinNow` (landed), 4.1 `Arms` (landed), 4.2 `ApplyHandSet` cut up in place (landed), 4.3 no shared scratch, `Contact` and `Tube` (landed), 4.4 `HandPoser` (landed), 4.5 `Holds` and the parts of `HandHold` (its kinds stay flags; landed), 4.6 `HandPreview`, grabbing, one owner of the mouse |
| 5 Facts and sync | 5.1 `Scene` (landed), 5.2 `StateOut`, the state going out (landed), 5.3 the state coming in, `StateIn` and `RemotePlayer` in parts (landed), 5.4 `Consents` (landed) |
| 6 Features | One at a time: 6.1 fight, undressing, toys, animation sync, perf (6.1c, `Perf`, 6.1e, `AnimationSync`, 6.1f, `ModMeta` and `ModOptions`, 6.1g, `Fight`, 6.1j, `ToyRemote`, and 6.1m, `Sounds`, landed); 6.2 stand-ins and fluids (6.2a, `StandInFrame`, 6.2b, `Drool`, 6.2c, `FluidLooks`, `FluidSlots` and `CumGroup`, 6.2d, `KeptFluid`, `Puddles` and `Sweeps`, 6.2e, `Shots`, 6.2f, `Jets` and `FluidPick`, and 6.2g, `Flood`, `PullOutRope`, `Strings` and `Drips`, landed, and 6.2h, `KeptFluidSync`, landed); 6.3 movement, companions, leash (6.3a, phones, crowd and signs out of the leashes' step, 6.3b, the camera, 6.3c, `HeldPlayers`, 6.3d, `PresenceGame` and `WeaponFollow`, 6.3e, `Walker`, 6.3f, `StandIns` and `StandInLooks`, 6.3g, `LeashPoints`, and 6.3h, `Companions`, landed); 6.4 props (6.4a, `PropModels` and `PropPack`, 6.4b, `Grips`, 6.4c, what they give off and a drink's colour, 6.4d, `PropFaces`, 6.4e, `SurfaceLook`, 6.4f, `ToysOnBodies`, 6.4i, `PropHands`, 6.4j, `PropDoings`, `Bartending` and `BarSips`, 6.4l, `Toybox`, and 6.4m, `ToyPosing`, landed); 6.5 soft parts, DPS, climax (6.5a, what everybody borrows, 6.5b, the faces' tables, 6.5c, `Voices` and a DPS's sounds, 6.5e, `HairFalls` and `Dangles`, 6.5f, `Cages` and `Knots`, 6.5g, `OpenMouths` and `OpenHoles`, 6.5h, `Faces` and `HeldFaces`, 6.5i, `LineUps`, `DpsSpeeds` and `SceneAligns`, and 6.5j, `DpsBender` and `TestToy`, landed); 6.6 kiss, carry, phone (6.6a, `Crouching`, 6.6b, `Carrying`, 6.6c, `CarryPoser`, 6.6d, `LegSolver` and `Leaning`, 6.6h, the phone's camera, mouse and photo, and 6.6i, `PhoneCrowd` and `WornFace`, landed); 6.7 GPose and actors (6.7b, looks and animations, and 6.7c, `HoldPoses`, landed); 6.8 signs (6.8a, `HandleScreen`, `FingerShape` and `BoneShape`, 6.8b, `SignTables` and `SignText`, and 6.8c, `PairEmotes`, landed) |
| 7 Edges | Settings passed in (7.1a, the state's writers, 7.1b, `ActorSettings`, 7.1c, the DPS pages, and 7.1d, settings named by `nameof`, landed), a test for the layers (7.4a, landed), the IPC's gates in one place (7.2a, landed), what the windows are drawn with (7.3b, landed), one table of commands (7.3c, landed), the server's link and the pairs' windows (7.2c, 7.3g, landed), one table of shortcuts (7.3a, landed), the Honorific page (7.3m, landed), IPC as translation only, commands, keys and windows, `source/Forward/` empty, nothing reaches back into `Plugin` |

Decided on the order: 3.1, then 3.2, then 3.3 to 3.5, then 3.6, then 3.7. `Scene` (the first step of stage 5) came right after 3.7 and before 4.1, because `Arms`, `HandPoser` and `Holds` all ask who is in a DPS, kissing or carrying. Stage 6 holds about two thirds of the code.

During stages 3 to 6 an extracted class may take a `Plugin old` for what isn't out yet. `Structure` counts its uses. They may only fall. `source/Forward/` is for thin forwarding members, so that callers needn't all change at once.

### Left alone on purpose

- `Settings` stays one class, and the wire text stays built by hand: both are formats others depend on.
- Tuned formulas aren't tidied.
- Addresses stay `nint`.
- No class is to be named `World`: `FFXIVClientStructs` has one.
