# The refactor of Slappy & Grabby: start here

For contributors who know the plugin as it was, and for their coding agents. Read this page before you change anything. It describes `main` at `68e74d5` (2026-12-26), what upstream's 0.1.1933 changed in it at `0f41bd2`, actors' looks and animations at `650cb0d`, drawing's hook at `63fa819`, those held in place at `08af8d6`, what the review of stage 3 changed at `65404e9`, what everybody borrows at `6467e85`, what props give off at `77fbec7`, the face with a prop at `4622569`, whose settings the state's writers take at `daa4f13`, the test for the layers at `add12c1`, grips on props at `641d746`, where a skin is now at `e826fbd`, the faces' tables at `d5a4f2c`, whose sound is heard how loud at `27c249c7`, crouching at `f3100855`, mouths and holes at `0e3d9193`, a DPS's spots, its bend and the test toy at `8486a6a4`, what lies under the mouse at `23ac2dfc`, lining up, a DPS's speed and a scene lined up at `ef476dd0`, the arms at `62d079f4`, the toy remote's toys on bodies at `d61f17b3`, leaning to a spot at `5bbccbb1`, voices and a DPS's sounds at `eb6fa20c`, stand-ins at `c46ac8d8`, the IPC's gates at `59338f06`, how a set of hands is posed at `95944114`, what pairs are told of you at `8da7a3bb`, the phones', the crowd's and the signs' steps at `1f45860e`, what props, leashes, toys and liquids are drawn with at `2a8c8d40`, an elbow dragged at `ac2c6cd8`, handles on the screen and fingers in a shape at `f56c7c47`, passing out at `8d19a72a`, the camera at `37ac9247`, the phone's camera, mouse and photo at `7294fcf9`, faces as they are worn at `b9c94910`, the signs' tables and words at `cc47cb1e`, the liquids that stay at `c121d3ee`, and the hands' poser, props, drink and leaning, what somebody plays, the logs' names, the Honorific title, the jiggle, your own toys and the recorders at `b9b497af`. Where a document and the code differ, the code is right.

## What it is and why

The plugin had grown into one very large class. Any part could change any other part's state, one error could stop all posing until a reload, and addresses of characters were kept and read after they had gone. Three arm solvers ran side by side.

The refactor gives each dangerous or shared thing one owner, step by step, in place. It isn't a rewrite. Apart from the listed fixes and the arm, players should see and feel the same as before. Saved settings, the sync text and IPC stay compatible with 0.1.1885.

It starts from two lines of work, merged: Slappy `e81d70f` and upstream 0.1.1885 (`4787f92`). Upstream's 0.1.1933 (`cc2c698`) was merged after stage 3 and `Scene`. The refactor's own commits:

```
git log --oneline main ^e81d70f ^cc2c698
```

Don't compare with the merge `7997df4` alone: stages 0 and 1 landed before it.

## State

| Stage | What | State |
|---|---|---|
| 0 | One arm (APE), contract tests, test runner, pose recording | Done |
| 1 | Crash safety: guards, presence of characters, hooks, our own objects, the drawing gate, the crash note | Done |
| 2 | Order: `Plugin.cs` split, frame lists, one table for ending things, settings store, state per person and per skeleton, less garbage, four pull requests | Its steps have landed and were read through as a whole. `Presence.Acts` is still off. Slap fights (#114), statuses (part of #109), the support log (#115), a hand DPS that keeps its hand (part of #116), refusals that go out however long a state is (`eb09284`) a glass's ice settled beside the frame (`bbafef2`), the chest's turn with a slap (`6b82865`), a cheaper hand preview on objects (`f7cfba5`), what actors and copies lost when Penumbra, Glamourer or Customize+ started again (`b3a947a` to `2d3d9c6`), where an arm taken up again starts from (`a7a4927`), less work in the frames a prop is taken in (`76ea337`, `cf64ca6`) and a hold on skin that has nothing left of the one before (`34dbfe8`) have landed since |
| 3 | Owners for hooks, background work, drawing, our own objects, sound, skeletons, skins | **Its steps have landed.** Hooks (`GameHooks`, step 3.1), background work (`Background`, step 3.2), drawing (`Overlay`, step 3.3), what we put into the world (`OwnObjects` and `LooseModels`, step 3.4), sound (`SoundEngine`, step 3.5), bones (`Skeletons`, step 3.6) and skins (`SkinLibrary`, with `MeasuredBodies` and `PenisMeasure`, step 3.7) have theirs. All were read through as a whole afterwards. In 3.3 to 3.5 no fault was found. What was found in 3.6 and 3.7, and two older faults beside it, is put right (`203fef2` to `65404e9`). A first grab on somebody is still partly worked out in the frame |
| 4 to 7 | Hands; facts and sync; features one by one; windows, IPC, commands | **Planned, but for forty-four steps that have landed:** the first five of stage 4, `SkinNow` (step 4.0), where a skin is in this frame, `Arms` (step 4.1), everything that calls APE, the method that poses a set of hands, cut into its parts (step 4.2), and `Contact` and `Tube` (step 4.3), the skin or the shaft each hand closes onto, its own for each, and `HandPoser` (step 4.4), which poses them, one for the real hands and one for the ghost; the first two of stage 5, `Scene` (step 5.1), who is with whom in this frame, and `StateOut` (step 5.2), what pairs are told of you; three of stage 7, what is told of a look takes the settings it is told from (step 7.1a), `IpcGates` (step 7.2a), which has every gate other plugins can call, and a test that knows each class's layer (step 7.4a); and thirty-four of stage 6: `CameraZoom`, `CameraWay`, `PovHead` and `CammyFreeCam` (step 6.3b), the camera's zoom held, which way it looks, your head hidden in first person and Cammy's free cam, `HeldPlayers` (step 6.3c), whose real character is held in place on your screen, `ActorLooks` and `ActorAnimations` (step 6.7b), what an actor of yours is drawn with and the animation it's locked into, what everybody borrows (step 6.5a): maths, the frame's time, who can't be seen, the reset buttons, `PropEffects` and `DrinkColour` (step 6.4c), what props give off and a drink's colour, `PropFaces` (step 6.4d), mouth, head, throat and face with a prop, `Grips` with `GripWork` (step 6.4b), how fingers lie round one, the faces' tables (step 6.5b), `Faces` with `FaceFacts` and `HeldFaces` (step 6.5h), the face everybody wears and what it goes by, `Sounds` with `PairSounds` and `SoundFx` (step 6.1m), whose sound is heard, how loud and from where, `Crouching` (step 6.6a), how far down everybody is, `PhoneCamera`, `PhoneMouse`, `PhoneSnap` and what goes with them (step 6.6h), the phone's camera, the mouse kept for it and its photos, `OpenMouths` and `OpenHoles` (step 6.5g), what is opened by what is in it, `HoleSpots`, `DpsBender` and `TestToy` (step 6.5j), where a spot is, the shaft bent into it, and the DPS window's toy, `SurfaceLook` (step 6.4e), where a prop can be put down, `LineUps`, `DpsSpeeds` and `SceneAligns` (step 6.5i), two put where they meet, and how fast they go, `ToysOnBodies` (step 6.4f), the toy remote's toys on a body and how it takes them, `Leaning` with `LegSolver` (step 6.6d), a mouth brought to a spot and the legs worked out for it, and `Voices`, `DpsSounds`, `Plaps` and `Tally` (step 6.5c), what a DPS is heard doing and what is counted of it, and `StandInFrame` with `StandInBones` (step 6.2a), one way to draw a liquid on a stand-in, and `FluidLooks` with `FluidSlots` and `CumGroup` (step 6.2c), whose look a liquid has, on which stand-ins it is, and who is in your group, and `KeptFluid` with `Puddles` and `Sweeps` (step 6.2d), what lies on bodies and on the floor; the liquids that fly or come out of somebody are still in `Plugin`; `PropModels`, `LooseLooks` and `PropPack` (step 6.4a), what props, leashes, toys and liquids are drawn with, and the props' pack; and `HandleScreen`, `FingerShape` and `BoneShape` (step 6.8a), where a handle is on the screen, fingers put in a shape, one bone changed alone, and `SignTables` with `SignText` (step 6.8b), the signs' tables and their words for pairs; `Tipsiness` and `StandingBody` (step 6.4g), who is drunk and how a body stands, `Props` with `PropsFrame` (step 6.4h), which props there are, `Playing` (step 6.1n), what somebody plays, `Names` (step 6.1h), who somebody is in the logs, `Jiggles`, `Reactions` and `Bellies` (step 6.5d), `OwnToys` (step 6.1d), and the recorders, the watches and `TestCopy` (step 6.1b). One more is no class: phones, crowd and signs are steps of the frame of their own, no longer a part of the leashes' (step 6.3a). And one is for the suites only: they find a field inside a feature by a name with a dot (step 6.1a). Beside the stages, an elbow dragged with the mouse has a class, `ElbowPulls` (step U5), and so have passing out, `PassedOut` (step U3), and the title in Honorific, `HonorificTitle` (step U4). Nothing else of it is on `main` |

So `Plugin` is still one `partial class` over 270 files with 2286 fields: 33 files and about 200 fields came with 0.1.1933. Don't expect the features to be classes yet; the arms, an actor's look and animation, those held in place, what props give off, the face with a prop, the faces worn, the grips on one, the sounds, crouching, mouths and holes, a DPS's bend, the test toy, what lies under the mouse, lining up, a DPS's speed, the toy remote's toys on bodies, leaning to a spot, voices and a DPS's sounds, what props are drawn with and their pack, the liquids that stay, and the hands' poser, props, drink and leaning, what somebody plays, the logs' names, the Honorific title, the jiggle, your own toys and the recorders are the first. (Files and fields were counted before those last ones.)

**Upstream 0.1.1933 is in** (`cdcb813`, `0f41bd2`): props that are thrown, dropped, kicked and broken, balls and darts, food, a gym, things handed over, passing out, a title of your own in Honorific, new consent questions, and how it all sounds after a few drinks. Its features are as upstream made them. Arms, drawing, sound, hooks and loose models go through our owners. What was decided for it, and the two parts that are there but asleep: [decisions.md, 2.6](decisions.md#26-one-more-merge-from-upstream-then-none-until-the-end).

### What is not tested

- **Nothing of 0.1.1933 has been looked at in the game on this build:** [testing.md, section 9](testing.md#9-not-checked-in-the-game-yet).
- **After `36fe582` only little has a recorded game check:** on `6aadc4c` the chest's turn with a slap and a part of 3.6, on `7a50d83` a glass's ice in part and what taking props cost before `76ea337`. None has: taking a prop since then, 3.3 to 3.5, 3.7 (skins), a hand DPS keeping its hand, a state that is far too long, the calls warmed up for an actor's first look, the cheaper hand preview on objects, other plugins started again with an actor or a copy out, where an arm taken up again starts from, a hold on skin taken after another one, `Scene` (5.1), actors' looks and animations since they are classes (6.7b), drawing in the game's picture since the end of a frame and a resize come from Dalamud (U2), anybody really held in place (6.3c), what the review of stage 3 changed, what everybody borrows since it is out of `Plugin` (6.5a), smoke, pours, a flash, props' sounds and a drink's colour since they are classes (6.4c), face, head and throat (6.4d) and fingers (6.4b) with a prop since they are classes, an actor's own settings since they are handed over (7.1a), where a skin is now since a class keeps it (4.0), faces since their tables are classes (6.5b) and since they are one themselves (6.5h), a chosen face in a DPS, sounds since what is asked for goes through classes (6.1m), crouching since it is a class (6.6a), mouths, holes, plugs and tips since they are classes (6.5g), a DPS's bend and the test toy since they are (6.5j), putting a prop down since the look under the mouse is one (6.4e), lining up, a DPS's speed and a scene lined up since they are (6.5i), the toy remote's toys since a class puts them on a body (6.4f), kisses, licks, bobs and pair emotes since leaning to a spot is a class (6.6d), moans, plaps, a DPS's own sounds and the statistics since they are classes (6.5c), liquids and the test toy since stand-ins are shown and written in one way (6.2a), whose look a liquid has and your group since they are classes (6.2c), what is kept, the puddles, sweeping and cleaning up since they are (6.2d), what is on your own head in first person and after, every arm since they are a class (4.1), unloading while one is worked out among it, every hold since a set of hands is posed part by part (4.2) and each hand has the skin and the shaft it is on to itself (4.3), what a pair is told since a list of writers puts it together (5.2), phones, crowd, signs and what is hidden once nobody holds it since they are steps of their own (6.3a), what props, leashes, toys and liquids are drawn with since classes have it (6.4a), an elbow dragged since it goes with the mouse (U5), a sign's, a toy's and a prop's handles, in a selfie too, since a class says where they are on the screen (6.8a), a gesture's fingers, place and face since their tables are out of `Plugin` (6.8b), passing out since it is a class (U3), the zoom held for a leash, the head hidden in first person and Cammy's free cam since they are classes (6.3b), and the phone's camera, its mouse, light, text and photos since they are (6.6h). Of stage 2 (`c4f2c2b`), and of 3.1, 3.2, slap fights, statuses, the support log and the first uses after a load (`36fe582`) only a part was looked at, by script: [testing.md, sections 8 and 9](testing.md#8-checked-in-the-game).
- **Never checked at all:** a second player, a pair on 0.1.1885 or 0.1.1933, a zone change, a teleport, a logout, a crowd.
- No reported crash was reproduced. The crash fixes close paths found by reading.
- The arm was measured again on `c4f2c2b`: the same as before the refactor, within the scatter. Only hands on a few neutral spots; no grips or other placed arms.
- Whether the plugin is faster in the game isn't shown. Against the builds before the refactor the comparisons, after stage 1 and on `c4f2c2b`, are mixed. From `c4f2c2b` to `36fe582` a held hand costs the same.
- The offline suites, 64 now, haven't been run since `ee883714`, where the 62 there were passed. The Debug build had 20 warnings there (14 before 0.1.1933). What that is worth, and what no suite holds: [testing.md](testing.md).

## Twelve things to know before you touch the code

1. **Don't merge or rebase a branch from before the refactor.** It conflicts in nearly every file, mostly over nothing. Carry your changes over by hand: [porting.md](porting.md).
2. **Never rename, retype, remove or reuse** a saved setting, a saved type (its namespace and nesting count too), a word of the sync text or an IPC name. Lists sent by number only grow at the end. No word in the sync text means "no" or "off".
3. **An address you kept may be nobody's now.** Read it through `Pose`, `Root`, `MinionPose`, `FacePose` or `ObjectAt`, and expect null. Never cast it. `Presence.Has` says that somebody is there, not that it's the same one: compare `Presence.Number`.
4. **What you keep per person** is made with `ByAddress`, what you know of a skeleton is a field of `Rig`. `Presence.Acts` is off, so entries stay until logout. Don't switch it on, and don't rely on `Presence.Gone`.
5. **No new field in `Plugin`.** New state goes into a class of its own with private fields. The limits in `tests/Structure/limits.txt` only go down. A new class is written into `tests/Structure/layers.txt`.
6. **Work per frame is a named step** in a list in `Frame.cs`. Something that must end is a row in `Stops` (`Unload.cs`). The order of both is written down and tested, and comments say why. Don't rearrange it.
7. **A hook is a `GameHook<T>`** (`GameHooks.cs`), made nowhere else. Ours is guarded, the game's function is called exactly once, outside the guard. No game memory is read off the game's thread.
8. **Our characters and loose models are never destroyed at once.** A character comes from `ownObjects.Make`: keep the `Own` it gives, ask it `There` before you use the address, and end it with `ownObjects.LetGo`. A loose model is asked for with `propModels.Want` every frame and goes by itself when nobody asks; its body has a skeleton and nothing else, so `ObjectAt` answers null for it. A stand-in is shown with `ShowStandIn`. Drawing in the game's picture asks `GhostHostReady` first, then shows what there is with `overlay.Show`. `CanUnloadAsync` stays `false`.
9. **An error never changes a setting and never turns something off until a reload.** Use `Retry`. `Save()` only marks the settings; `store.Flush()` writes them now. Never call `SavePluginConfig`.
10. **A log line may be sent to strangers.** Write `$"..."` right in the call to `Log`. What you put into it is hidden in the support log unless it is a number or marked: [porting.md, section 6](porting.md#a-log-line).
11. **There is one arm solver, APE.** Both ways to it are in the class `Arms`: holds on measured skin go through `ArmHold.cs`, all others through `PlaceArm`. Don't add a second one, and don't bring `backup/old-arm` back into the build.
12. **Work off the game's thread begins with `Background.Run` or `Background.Surely`** (`Background.cs`), never with `Task.Run`; what is asked for in every frame goes in by `Background.Enter`. Unloading waits for it on the game's thread, so what waits for that thread or for a frame waits with the token. A result may never come: ask `IsCompletedSuccessfully`.

All rules, and which suite holds each: [architecture.md, section 7](architecture.md#7-rules-for-new-code).

## Before you start, and before you hand in

1. `git submodule update --init --recursive`. You need the .NET 10 SDK, PowerShell 7 and Dalamud's dev files.
2. Get the assets that aren't in git (sounds, leash files, props). **The build says nothing when they are missing**: [testing.md, section 2](testing.md#2-what-you-need).
3. Run `tests\run.ps1` once before your change, so you know what passed before.
4. Change. A move and a change are never one commit.
5. Run `tests\run.ps1` again. If a suite fails, look it up in [porting.md, section 7](porting.md#7-what-will-fail-a-suite-and-what-to-do) before you touch the suite. **Never run `-- write` only to make it pass**, and never make the references in `tests/Contracts/reference` anew from today's build.
6. Say in the commit how sure you are: seen in the game, offline test, or by reading only.

## Which file answers which question

| Question | File |
|---|---|
| What do I use instead of my old call? | [architecture.md, 2](architecture.md#2-quick-lookup-what-to-use-instead-of-what), examples in [porting.md, 6](porting.md#6-old-call-or-habit-new-one) |
| Where did this file, method or field go? | [porting.md, 4 and 5](porting.md#4-files-that-are-gone-moved-or-split), fields and caches in [architecture.md, 12](architecture.md#12-where-did-x-go) |
| How do I bring my branch over? | [porting.md, 3](porting.md#3-port-a-branch-step-by-step) |
| How do I add a prop, a hand sign, a setting, a sync word, a step, a hook? | [porting.md, 8](porting.md#8-how-to-add-something) |
| How does the frame run? Who owns what? | [architecture.md, 4 and 5](architecture.md#4-the-frame) |
| Why is it like this? What was turned down? | [decisions.md](decisions.md) |
| What became of my pull request? | [decisions.md, 13](decisions.md#13-open-upstream-pull-requests) |
| Is this bug fixed, and how sure is that? | [fixes.md](fixes.md) |
| What is still broken? | [fixes.md, open bugs](fixes.md#known-bugs-and-limits-still-open) |
| What will players notice? | [fixes.md, behaviour](fixes.md#different-behaviour-a-player-will-notice) |
| What was removed? | [fixes.md, removed](fixes.md#removed) |
| How good and how fast is the arm? What did it cost? | [performance.md](performance.md) |
| What did each suite check, and what has to be looked at in the game? | [testing.md](testing.md) |
| What comes next? | [architecture.md, 14](architecture.md#14-planned-not-on-main-the-target-structure) |

APE's own documentation is in the submodule: `Ape/docs/arm.md`.

Commit hashes in these files are of this repository and on `main`, but for two kinds: those named with "Ape" or "Aftertouch" are the submodules', and the heads of pull requests in `decisions.md` are upstream's (`git fetch <upstream> pull/<number>/head`).

Commit messages and some comments name findings and steps such as `evidence-9` or `2.8`. They come from working notes that aren't in the repository. The commit message has what matters.

## Keeping these documents up to date

Every change that lands on `main` updates them, in the same commit or one right after it:

| You did | Update |
|---|---|
| Fixed something | A row in `fixes.md`: what was seen, cause, fix, commit, how sure. Take it off the open bugs |
| Moved, renamed or removed something | `porting.md` 4 and 5, or `architecture.md` 12; removed for good: `fixes.md`, Removed |
| Made a new owner or helper | `architecture.md` 2 and 5. Take it out of section 14 |
| Decided something, or turned it down | `decisions.md`, with the reason, or without one if there is none |
| Measured something | `performance.md`: what, which commit, Debug or Release, where, how many runs, and the cases that got worse |
| Looked at something in the game | `testing.md` 8 and 9 |
| Added a suite or changed a limit | `testing.md` 5, `architecture.md` 8 |
| Finished a step or stage | The state on this page |

Then change the commit named at the top of each file you checked. No names of players or characters, no sync codes and no local paths in here. A weakness somebody could use against others goes to the maintainer, not into these files.
