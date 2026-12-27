# Testing

Describes `main` at `0f41bd2`, with upstream's 0.1.1933 in it, `PluginStarts` at `650cb0d`, and `Skeleton`, `SkinKeeper`, `StopAll` and `Background` at `65404e9` (`Skeleton` with `SkinNow` at `9c25944`, with mouths and holes at `5b79a7bd`, with faces at `496a069a`), `Structure` at `add12c1`, `PlainMath` at `6467e85`, `PropTake` at `77fbec7`, `PropFaces` at `4622569`, `Contracts` with `ActorsOwn` at `daa4f13`, `Gone` at `3be3df7`, `Grips` at `641d746`, `FaceTables` at `fe11a9c`, `Sound` and `Fluids` with what sounds are heard at `80dd5e66`, `Crouching` at `8e237587`, `DpsBend` at `da4ba8cf`, `SurfaceLook` at `58da737b`, `LineUps` at `0353b9b8`, `ToysOnBodies` at `dd12b889`, `Leaning` at `6e340b54`, `Sound` and `Fluids` with voices and a DPS's sounds at `fa963937`, `Fluids` with stand-ins at `4621796f`, with looks and your group at `8f8a5699`, with what stays at `c121d3ee`, `Props`, `Swaying`, `HandSet`, `OwnClimax`, `Statuses`, `ToysOnBodies` and `ToyStrokes` at `b9b497af`, `Contracts` with the IPC's gates at `59338f06`, `HandSet` at `cc2bb779`, `Contracts` and `Garbage` with your state's writers at `48c69c13`, `FrameSteps` and `Contracts` with what nobody holds at `1f45860e`, `PropModels` at `2a8c8d40`, `ElbowDrag` at `ac2c6cd8`, `HandleScreen` and `Skeleton` with fingers in a shape at `b597d000`, `PassedOut` at `8d19a72a`, `Camera` at `8e11f7de`, `PhoneCamera` at `7294fcf9`, `Signs` at `fb2eed90`, and `Background`, `ArmReach` and `Skeleton` with the arms at `62d079f4`. Where this page and the code differ, the code is right.

Start with [README.md](README.md). Timings and memory numbers: [performance.md](performance.md). What to do when a suite fails after a change: [porting.md, section 7](porting.md#7-what-will-fail-a-suite-and-what-to-do).

## Contents

1. [The state in short](#1-the-state-in-short)
2. [What you need](#2-what-you-need)
3. [Run the suites](#3-run-the-suites)
4. [Read a failure](#4-read-a-failure)
5. [The suites and what each guards](#5-the-suites-and-what-each-guards)
6. [What no suite holds](#6-what-no-suite-holds)
7. [Tools for checking in the game](#7-tools-for-checking-in-the-game)
8. [Checked in the game](#8-checked-in-the-game)
9. [Not checked in the game yet](#9-not-checked-in-the-game-yet)
10. [What only a person can judge](#10-what-only-a-person-can-judge)

## 1. The state in short

- 68 offline suites. **All pass.** The whole run was on `815c2810`, a Debug build with 17 warnings, the first since `ee883714`. Six failed at first: five looked for something that had moved or were wrong by chance, and `Structure` for limits. No fault of the plugin's was found by them. After the mending (`a1956bb9`, `88b92a0f`) those six ran again, and `Contracts`, `FrameSteps`, `Garbage`, `Gone`, `PropFaces`, `StopAll`, `SupportLog` and `Tumble`, which ask what was changed; the rest didn't. `limits.txt` and `garbage.txt` are counted anew.
- **After that, with a pair's state, every yes and no, partner animations and the timings (`18b13104`, `e85780b0`), only five suites ran:** `Contracts`, `FrameSteps`, `StopAll` and `Gone` pass. `Structure` fails for its numbers alone: ten are above their limits, or new, and weren't counted anew (partial files in Forward, static members, open fields and those another class uses, functions handed over, circles, and four `ThreadStatic` fields of `Perf`). All other suites were compiled, not run; `Garbage` may fail for its numbers too.
- On a busy machine a time check can fail: `FilesAhead` did on `f3100855`, where the frame that asks first was held up 108 ms. Run the suites before you start.
- `tests/Garbage/garbage.txt` says that 217 steps run. The suite only fails when fewer do, so write it again whenever you add one.
- Five builds were checked in the game, by script: `b897906`, `46ca094`, `c4f2c2b`, `36fe582` and, only for slaps and a part of 3.6, `6aadc4c` (section 8). **Nothing after `6aadc4c` was, so nothing of 0.1.1933 either.**
- No check with a second player, a real pair or an older version on the other side has been made.
- The maintainer looked at the arm and liked it. Nobody has judged by eye the scripted checks below.
- `.github/workflows/checks.yml` runs the structure and the suites for pull requests and on `main` ([What GitHub checks](#what-github-checks)). It has never run yet. Run them yourself before you push.

## 2. What you need

| What | Notes |
|---|---|
| Windows, x64 | The projects are `net10.0-windows`. Some suites start the built plugin |
| .NET 10 SDK | `Structure` and `FrameSteps` read the source with the compiler that comes with it |
| PowerShell 7 | For `tests/run.ps1` |
| Dalamud's dev files | `%appdata%\XIVLauncher\addon\Hooks\dev\`, or where the variable `DALAMUD_HOME` points. The game started with Dalamud once puts them there; without the game, unpack `https://goatcorp.github.io/dalamud-distrib/latest.zip` there |
| The submodules | `git submodule update --init --recursive`: `Ape` at `ee9eb54`, `Aftertouch` at `ca58f0c` |
| The untracked assets | See below |

The game doesn't have to run, and isn't touched.

`source/GrabbySlappy.csproj` also knows the Linux path of Dalamud's files. The test projects don't: set `DALAMUD_HOME` there. No run on Linux is recorded.

### Assets that aren't in the repository

They belong in `source/`, and git ignores them there. **`tests\assets.ps1` fetches all of them** out of `latest.zip` at the repository's root, the released 0.1.1933: compared byte by byte, they are the same files the release was built from. What is there already it leaves alone. Work that needs new ones: ask the maintainer for them.

| Path in `source/` | What | Without it |
|---|---|---|
| `Sounds/` | Sounds and sound sets, embedded | The plugin builds and is silent |
| `LeashFiles/` | Leash and toy models and materials, embedded | Builds; those can't be made |
| `HeartUi/` | Pictures for the heart, embedded | Builds; they are missing |
| `RpProps/` | One zip, copied beside the dll as `GrabbySlappy.RpProps.zip` | Builds; no props |

- **Files from an older release don't do:** 0.1.1933 has another prop pack (94 props), 48 more files in `Sounds/`, and `LeashFiles/skl_m8146b0001_one.sklb`. The plugin builds with the old ones, and `PropTake` and `Contracts` then test another pack than the one released. Delete the four folders and fetch them again.
- `source/Ears/SlappyEars.dll` was built from `SlappyEars.c` with `Build.ps1` (LLVM 23.1.7). Keep the dll and `SlappyEars.txt` together after a rebuild. `Sound` checks both SHA-256 hashes, using git's LF endings for the source. No suite loads the dll. The seat, timing, reload and crash note cases use made-up equalizers.
- **The build says nothing about a missing folder.** They are wildcards in the project file. `run.ps1` says it at the start, and which suites it leaves out for it.
- `LeashFiles/m8146b0001_dpsprop.mdl` has to be the one upstream released. Another version of it has been around.
- `CanUnloadAsync` in `GrabbySlappy.json` stays `false`: `OnRender` relies on unloading happening on the game's thread.

### Before adding a game version to `RpGameSound.KnownOn`

The list is empty. First establish how to keep the equalizer alive between the final read and the swap, both taking it and giving it back. A successful read can't prevent the object being unmapped. No lock in ClientStructs is known to protect both swaps during device changes.

1. Check the table has at most 16 functions, with `IsBypassed` at slot 2 and `Process` at 5. Verify the sound block against `piece` in `SlappyEars.c`. It starts with a pointer to interleaved floats followed by three 32-bit integers in order (`other`, frames, channels). Check 48 kHz, 1 to 8192 frames and 2, 8 or 16 channels.
2. In the game try stereo and spatial sound. Switch devices while drunk. Turn the effect off, turn the plugin off and log out. Check that the game's sound returns to normal each time.
3. Reload twenty times. Check that sound keeps working and tables and dll references don't accumulate. Load upstream's plugin and ours together in both orders. Unload each first in turn while sound plays.

## 3. Run the suites

From the repository's root:

```powershell
tests\run.ps1                      # the whole Debug build, then every suite
tests\run.ps1 -Quick               # the build, then those that hold the structure, saved settings and what pairs are told
tests\run.ps1 Structure,Counts     # the build, then these
tests\run.ps1 -AtOnce 1            # one after another, on a busy machine
```

- **`-Quick` is for every commit:** `Structure`; `Contracts -- promises`, which is what's saved, sent and refused against the references; `SettingsStore`, `SupportLog`, `FrameSteps`, `StopAll`, `Presence`, `Gone` and `Counts`. Under two minutes on a PC whose every core was busy with something else, the build included.
- The suites run side by side, up to six at once. `Garbage`, which counts bytes, and those that wait for threads and files (`Background`, `FilesAhead`, `Hooks`, `CrashNote`, `SettingsStore`, `FirstUse`) come after the others, one by one.
- **What is missing is said first, once.** Without a submodule or Dalamud's files nothing builds, and it stops there and says how to get them. Without the untracked assets it leaves out the suites that need them, by name, and says so again at the end. A suite you name yourself runs all the same.

| Exit code | Meaning |
|---|---|
| 0 | Everything passed |
| 1 | The build or a suite failed |
| 2 | No suite has that name |

The build is a full one (`--no-incremental`), so that all its warnings are counted. Compare the number with the one before your change.

One suite, after a Debug build:

```
dotnet build source/GrabbySlappy.csproj -c Debug
dotnet run --project tests/Presence
```

**Always build first.** Many suites load `source/bin/Debug/GrabbySlappy.dll`. With an old one they test the old code.

### Another build

These take a path to another `GrabbySlappy.dll`, for example one from before your change:

```
dotnet run --project tests/Gone -- <path to GrabbySlappy.dll>
```

`Contracts`, `FirstUse`, `Fluids`, `Gone`, `HandDps`, `Movement`, `OverlayGate`, `OwnClimax`, `OwnObjects`, `SettingsStore`, `SlapQueue`, `Sparring`, `Statuses`, `StopAll`. `Garbage` has `-- show <dll>`, which prints instead of comparing. Use it to see that a new check fails on the old build.

### Commands that write

They change what a suite compares with. Run one only when the change is meant, and read the diff.

| Command | Writes |
|---|---|
| `dotnet run --project tests/Structure -- map` | `docs/architecture/classes.md`, from the comments above the classes and `layers.txt` |
| `dotnet run --project tests/Structure -- lower` | `limits.txt`, `shape.txt` and `solvers.txt`, only downwards: smaller numbers, and lines for what is gone taken off |
| `dotnet run --project tests/FrameSteps -- write` | `order.txt` |
| `dotnet run --project tests/StopAll -- write` | `order.txt` |
| `dotnet run --project tests/Garbage -- write` | `garbage.txt` |
| `dotnet run --project tests/PlainMath -- write`, the same for `PropFaces`, `Grips` and `Ropes` | `numbers.txt`. Only for a new case: no line that was there may change |
| `dotnet run --project tests/FaceTables -- write` | `tables.txt`. Only for a pose that was meant to change |
| `dotnet run --project tests/Contracts -- write <dll> <folder>` | A reference made from an older build. Never from today's |

### Commands that only show

| Command | Shows |
|---|---|
| `dotnet run --project tests/Structure -- report` | The counts file by file and class by class, who names a higher layer, which features name each other, the longest methods and files |
| `dotnet run --project tests/Structure -- report <class or file>` | All that is counted of that one, with lines; its layer, whom it names, who names it. Look before you begin with a file and again at the end |
| `dotnet run --project tests/Structure -- keyed` | What is kept by an address |
| `dotnet run --project tests/Structure -- solvers [<commit or folder>]` | Every method that looks as if it worked out a pose, and what gives it away |
| `dotnet run --project tests/Structure -- moved [<commit> [<commit>]]` | Members whose text changed, wherever they moved |

## 4. Read a failure

`run.ps1` prints one line per suite, and the failing lines under one that failed:

```
ok      Debug build, 23 warnings
ok      Counts, N checks
FAILED  Structure
        FAIL ...
```

- `below its limit` under a passing suite isn't a failure. A count fell; write it down with `-- lower`.
- **A suite that ends without a summary** (`Gone`, `OwnObjects`, `Contracts`): the plugin read an address nothing can be read at. The game would have crashed there. The last line printed names the case.
- **"build source in Debug first"** (`Structure`): files of the Debug build are missing. An old build isn't noticed.
- **A private member can't be found**: `tests/Contracts/Headless.cs` and `Wire.cs` reach some by name, `ArmAnew.cs` those of the arm's work (`ArmScene`, `ArmWork`, `ArmBody`, `ArmQuestion`, `ArmAnswer`). It was renamed or taken out. One that went into a feature is named with a dot, beside its old name: `"fightOn|fight.on"`.
- **`Contracts`** prints `<reference>/<file>/<name>` and what it is now. `1163ef5` is upstream's 0.1.1885, `03bfa75` the merge of that with Slappy, `cc2c698` upstream's 0.1.1933. A difference that is meant is explained in `tests/Contracts/reference/differences.txt`. An explanation that fits nothing any more fails too.
- **Timing.** Some checks in `Background`, `FilesAhead`, `Hooks`, `CrashNote` and `SettingsStore` wait for threads or files and can fail on a busy machine. Run that suite again alone, on an idle one, before you look for a bug.
- **`Background`, the checks on unloading**: up to `b4ebba0` three checks of the suite could fail on a busy machine. The test closed without waiting until its first file had begun. Put right in `71854d4`.
- **`FilesAhead`, "whoever wanted it has gone: let go of"** failed once in a while up to `a635051`. It was a race in the test, put right in `c4f2c2b`.

What to do for each message: [porting.md, section 7](porting.md#7-what-will-fail-a-suite-and-what-to-do).

## 5. The suites and what each guards

"Built dll" means that the built plugin is started outside the game on stand-ins for Dalamud's services (`tests/Contracts/Headless.cs`, `StandIn.cs`). There is no game behind it: no real skeletons, models or drawing. The other suites compile the source files they need, so they don't depend on a fresh build. `Structure` and `FrameSteps` read the source's text.

### Contracts and structure

| Suite | Guards |
|---|---|
| `Contracts` | Built dll. Saved types with fields, types and defaults; lists sent by number; settings asked for by name; IPC names, types and answers; old settings files as they are migrated; what pairs are told; what is made of what they say, broken words included. Compared with `1163ef5`, `03bfa75` and `cc2c698` (what only 0.1.1933 says is in `reference/states-1933.txt`). Also: refusals arrive in a state that is too long, far too long or partly broken, and what pairs send over and over is limited, but for sets of cum (`Arrive`), people who are gone (`Gone`, `Hover`), which stand-ins go out of sight when nobody holds them, also with the leashes' or the phones' step failing (`Unheld`), your own actors (`OwnActor`), an actor with settings of its own (`ActorsOwn`: every setting changed alone, in yours and in the actor's; the text has to be what yours would be with the same settings. The 114 that show in it are listed there), who writes your state (`Writers`: every one but five is heard in a case, no word is said twice, every word has been decided on, one that throws keeps its last words and the rest goes on), GPose copies of two people with one name (`Copies`), auto pairs' choices (`PairChoices`), sync ended (`SyncOff`), a stand-in's look (`Looks`), the IPC's gates (`Gates`: what all 47 answer from either thread, in and out of GPose and with something failing, against `reference/gates.txt`; each registered once and taken back once, also when one can't be; nothing left behind by a call. The arguments are made up and nobody has a skeleton, so mostly it is what a gate refuses with), undressing (`Clothes`), a hold on skin that ends the same whatever the hand held before, on a made-up body (`ArmAnew`; it needs the built `Ape.dll` too), trying again after an error (`Tried`), and that a name with a dot finds what is inside a feature and a wrong one is said (`Named`) |
| `Structure` | Counts in the source against `limits.txt`, static members of `Plugin` used outside it among them; every class against `layers.txt`, which says its layer; what is kept by an address against `byaddress.txt`; that a constructor gives each field one value before it is used (`Making.cs`); that every name a suite looks up by text is in the source, but for those in `othernames.txt` (`Named.cs`); how files and classes are cut, against `shape.txt`; that the map of the classes is up to date (`Map.cs`); that no solver is written in the plugin, against `solvers.txt` ([below](#how-files-and-classes-are-cut)); and its own samples: for each rule what breaks it and what only looks alike, and for `moved` |
| `FrameSteps` | Each step on its own, rests after repeated errors, first runs spread over frames, the leashes' step failing with phones, crowd and signs going on, and the order (`order.txt`) |
| `StopAll` | Built dll. What ends on unload, off and logout, in which order (`order.txt`), and that one part that throws doesn't stop the rest. Turned off or logged out with a DPS, a stroke, a kiss, a mouth and a carry going: none is left, nor a DPS kept for GPose. Kneeling, or crouched by the wheel: turned off nobody is held down and it is over once bones aren't posed, logged out at once |
| `Garbage` | Built dll. Bytes each step leaves per frame, against `garbage.txt`, alone and with a pair, and how many steps ran. Only the lists `Tick`, `Skins`, `Bones`, `Drawn`, `UiFirst`, `UiOn`. A step that throws without the game isn't counted. No skeleton, prop, toy or leash is in it. Beside the lists what each of the 62 writers of your state leaves, with a pair there |

### Crashes and life times

| Suite | Guards |
|---|---|
| `CrashNote` | The crash note, with child processes that are killed; torn files; each error once |
| `Gone` | Built dll. Nothing is read of people who have gone, a minion's skin and a bone asked for by name included, and nothing is noted for the next one there. What is kept by an address (`ByAddress`) goes with who was there, yours stays: every such field of `Plugin` and of the classes it has, so a class you take out needs nothing written here |
| `Presence` | Who is there, on a made-up object list; by the source's text, that `Pose`, `MinionPose` and `FacePose` ask it; `ByAddress` |
| `OwnObjects` | Built dll. Our characters and models: ended late enough, once, and only while they are ours; one that was seen gone stays gone; what a character is drawn with goes after it; a new model at the address of one let go of stays; the phone's light is asked of the world's list. Slots and world are made up, nothing of the game's is in it |
| `PluginStarts` | Built dll, with Penumbra, Glamourer and Customize+ made up and what they are asked written down. Each started again with an actor or copies out: what was lost is given once more, in order and only once; an actor made while Penumbra was off, one with somebody else's collection, one locked into your animation; Glamourer right after Penumbra; all three at once; another plugin, or one unloaded: nothing; nobody listened to after unloading. An actor's look put on, over another, taken off twice and with none on; an actor sent away, all of them, one the game took; Customize+ not answering; your animation set and let go twice; Penumbra missing: told once. What those plugins do with it isn't in it, nor is reading a look's file |
| `Skeleton` | Built dll, on made-up skeletons. Another skeleton at the same address is looked at anew, and isn't measured against how the last one was left, nor is a prop's head (`e5a2e855`). Bones turned or moved by what isn't a number: none is changed, told once for each who asks. A hung skeleton moved twice in a frame goes as far as its bone, no further. Who is followed: twice is once, empty in the next bone update, known there as the last one's, and a body nothing pulls is kept by that. Where a bone starts from (`a7a4927`): two slaps of one arm on a body with a made-up sway of 5 mm, the collarbones taken to be 6 cm apart: under 0.5 degrees in a frame as the second begins (2.33 before, 0.33 now); and a bone the game hasn't posed again, one frame and 60 frames after our change. Where a skin is now (`SkinNow`): a place is read once a frame and stays till `Forget` is said, for one arm too, and for a skin from before a change of clothes; what the ghost read is taken back; after a kiss, a climax, in a crouch, with Customize+ on top; nothing kept of a skin let go of. Mouths and holes (`Mouths.cs`): each bone of a mouth, a throat, a pussy, a butthole and the clit against `mouths.txt`, which the build before the move wrote (`10f09e41`), to 0.00003: on three faces, thick, pulling out, licking, not posed again by the game, and changed after us; asked twice where a mouth's middle is, it stays open; a hole left open after a climax in it stays so a while, the other closes; strokes counted and heard one at a time, a lick not counted. The hands, the liquids and GPose with nobody held aren't in it, nor are a plug, the fingers' shift, a measured tip and a hole fitted to its shaft. Fingers in a shape and one bone alone (`Shapes.cs`): what hangs off a twisted or grown bone stays, to the bit; each finger joint points the way the shape has it, on both hands; a shape put on twice is the same as once. Faces as they are worn (`Faces.cs`): 36 cases, every bone after so many frames of the frame's own steps, against `faces.txt`, which the build before the move wrote: giving, taking, in the mouth, with a style, driven, coming, kissing, idle, under a sign's, drunk, with something at the lips, a pair's, the demo. Which face is worn in a DPS: all 32 answers of `ChosenWorn`, and the frames of a change. How a face looks isn't in it, nor the Face window, Export Pose or the game's own faces held |
| `SkinKeeper` | `SkinKeeper` and `WornLooks` by themselves, on a made-up clock and made-up people. A skin gone or in other clothes isn't given out from that moment; back within 10 s in the same clothes, also at another address, it is the same one without a reading; later, in others or somebody else: read; 16 kept at most. Somebody else at the address without anybody having said that the last one went: their own skin and clothes, never the last one's; the same person with another number keeps theirs. Two read at once, the held one first, then the one asked for last; not asked for in 10 s: forgotten, and whoever made something from an earlier one is told. The ghost's hand read beside the one in use. Skin and measures share one outfit. A redraw while it is read, also one back to the same clothes, or a file replaced: what was read doesn't count. What is worn looked at for two people a frame, and 150 people all have their turn. That a hug's target counts as held, the collection of the bare hands and the reading itself aren't in it |
| `Hooks` | The game's function behind a hook that is still being made: nobody waits for good. `GameHook` and `RenderOrder` on a made-up game (`Game.cs`): made twice, failed and made later, given back twice or while a call is in it, none made once unloading begins, none left at the end, off one function and on another (the picture's), ours in front of Customize+. Somebody held in place, on a made-up set position and set rotation: what the server says kept aside, what we say let through, let go of, gone, only one of the two hooks made |
| `OverlayGate` | Built dll. When we may draw in the game's picture; what trouble does; a renderer that fails, and smoke that can't be set up, on Windows' software renderer; the layers by age and rank, hidden, without a camera, with the next picture's; another swapchain or device, on made-up addresses; a frame over, a resize with and without a frame after it, two resizes, no frame told of, an error in either; which overlays are named; and by the source's text, that all who draw there ask, and that only the setting of targets is hooked |
| `Background` | Work off the game's thread: what it gives and throws (said once a name), one after another. Unloading: what waits with the token is let go, nothing new begins, what is done `Surely` is done all the same and in its turn, one limit for all together, and who is still at it is named. What queues itself (`Enter`, `Leave`): begun, waited for, named, refused once it's closed, and nothing made for it in 2000 frames. The plugin's own work isn't in it |
| `FilesAhead` | Files written off the game's thread; the props' pack; whole files only; `Retry`. Also `ModPaths`: one question a tick, the drawn collection and not the assigned one, somebody else there meanwhile, Penumbra off, unloading |
| `SettingsStore` | Built dll. When settings are written, whole, with unknown fields kept, the same bytes as Dalamud writes, a copy before a migration, and a change saved after unloading has begun |
| `FirstUse` | Built dll. The first save, the first sync file and the first phone after a load: the warm-up has done what would hold them up. Counts methods compiled, at most 20 each, and searches of the game's program; times are only printed. The first look put on an actor, through Dalamud's real gates: Dalamud's side is ready (at most 28, 40 and 3 methods in its three parts), no other plugin is asked for anything while loading, and the calls come in their order on the game's thread. What the other plugins do in them isn't seen here |
| `Counts` | The stats' file loses no number |
| `SyncMessages` | Long messages from the sync server, over a real web socket without a network |
| `SupportLog` | Lines with names, codes, keys, paths and typed text fed through: none is in the files or the export. The list of settings against the source; the commands and spellings of `CommandTable`, and that the log takes only its first words. By the source's text, that `OurText` isn't said of a name or an error's words. Sessions, limits, a process that is killed, a folder that can't be written; the watch's beginnings and ends. Prints what it costs (#115) |

### Features

| Suite | Guards |
|---|---|
| `ArmReach` | APE's arm, asked as `PosedArm.cs` asks it, on a rig taken from the game: it gets to spots within reach, the elbow doesn't jump, a bad number gives no arm. A hand on the chest moved along with it, 3000 moves of up to 8 cm: wrist and elbow where the sums before APE's had them |
| `SkinSurface` | The skin's surface on made-up meshes, and the hand's way over it |
| `DrawnBone` | Where a bone is drawn, with the head hidden in first person |
| `LegsDrawn` | Hands and leashes on someone who is kneeling (#111) |
| `ShaftsDrawn` | Built dll. A shaft that Customize+ draws longer (#113) |
| `SoftSpacing` | Built dll. A soft shaft keeps Customize+'s spacing (#95) |
| `Movement` | Built dll. Legacy movement is switched and put back (#48) |
| `OwnClimax` | Built dll. One person's climax starts nobody else's (#51). Also who a timeline takes with it: a chain of three, your copy first, another pair you watch. No animation is played |
| `Sparring` | Built dll. A fight with your own actor (#62) |
| `SlapQueue` | The queue by itself on a made-up clock: which click waits, goes or is dropped. Then the built dll: a slap refused or no longer meant doesn't go, the other hand's slap isn't let go of, which button is a slap, which of your arms are left out of picking (#114). And how far the chest turns with a normal slap, at 60 frames a second (`6b82865`): with the other hand setting off 0.10, 0.17, 0.25 or 0.33 s after, no step in a frame is larger than one hand's own, 0.91 degrees. Largest steps before and now: 2.2 and 0.76, 4.9 and 0.91, 4.4 and 0.91, 0.96 and 0.91. One hand alone turns it 5.5 degrees at most, as before. Nobody has a skeleton there, so no hand really swings, and the mouse, the window and the order in which `Hands.cs` poses the arms aren't in it |
| `HandDps` | Built dll, holds put in by hand. The mouse and a hand that strokes in a hand DPS: a grab let go of, the hand lock off, a press and a slap with that hand's button, both hands asked for, somebody else's stroking hand, an actor's hands, the DPS over, everything let go of (#116). Nobody has a skeleton there, so no hand really strokes. That walking over and the actor's turn ask these methods isn't covered. Also a posed DPS through `UpdateDps`: what `Scene` then says of the butthole and of fingering |
| `HandSet` | Built dll, two made-up characters on the bones of `ArmReach`'s rig. A set of hands posed from start to end, 45 frames, in 47 cases: parts, shafts, tails and ears, hand in hand, strokes, slaps, fingering, the ghost, letting go, out of reach. Every bone moved and what the hold keeps, against `hands.txt`, written by the build before step 4.2 (`66e30e26`), to 0.0002. Written anew at `d797d47d`: the palm reaches spots where the wrist's limit used to hold it off, up to 17 mm at the hand. In 13 more cases, written by the build before step 4.3 (`7dfcaeb9`), whole fingers close onto two shafts, a tail, an ear, and onto a made-up patch of skin, flat, round, too near and out of reach. Which hand is posed first, that nothing of one hand is left for the next, that each has its own skin round it, and the nearest skin found by its boxes against all of its points. Not in it: real skins, so no hold on a clicked spot (`AimOnSkin`, landing, seating), no measured shaft, no grasp and no arm by APE's solver. `-- write <dll>` only from a build known to be right |
| `ElbowDrag` | `ElbowPulls` by itself, on a made-up arm that is drawn late and a made-up camera. The mouse on a circle: the elbow under it, by the elbow and further down the forearm, left and right; stopped at a limit and back at once, one at half a turn too; with no limit all the way round; seen from the side on the half it is on; as fast with any frame rate. Flung from everywhere to everywhere 8120 times it comes to rest, and there where the arm can go (before `ac2c6cd8` 484 never came to rest and 232 stopped short). It holds the class, not that each arm's handle uses it right |
| `Impact` | Slaps, blows and the spot where two hands meet: the old sums against APE's, over 1,200 slaps at 25 to 150 frames a second and 40,000 spots |
| `Statuses` | The list of statuses with its order, and a line put on a text and taken off again. Then the built dll on made-up name plates: where the line goes, yours and a pair's, both switches, broken numbers, a pair's walking copy, off, another character, Lalafell, a plate that can't be written, and the lines taken out at unloading (#109). The game's own plates and texts aren't in it, nor the window |
| `SurfaceLook` | Built dll, on made-up looks, against `numbers.txt`, written by the build from before step 6.4e. Where a prop can be put down, and why not: a table, its edge, a slope, a cup in the way, a wall, one slid along. One look after another as the mouse is asked about: gone through once, nothing left behind with the mouse at rest, on somebody asked again after 100 ms or 1 cm. Not in it: Shift, the game's collision, our own stand-ins left out, the leaning hands |
| `Props` | Built dll, on made-up people and models, against `props.txt`, written by the build from before step 6.4h. Which props there are and what becomes of them: taken, put down, handed over, gone, cleared, left out after an error |
| `Swaying` | Built dll, on made-up people, against `stance.txt` and `swaying.txt`, written by the build from before step 6.4g. What a lean is worked out from, and how a body stands that is drunk, leans, both or neither, also sat down half way. `-- frames <dll> <file> [fps]` writes every bone of its cases and of 90 made-up bodies walking up to tables and walls, frame by frame; `Leaning -- against <old file> <new file>` holds two of them against each other |
| `Ropes` | Built dll, on plain points. A leash's sums, for each of the 8 types: laid out between its ends, hanging, pulled tight, walked, after a jump, with frames of 0 to 33 ms; its ends held, its links' length, at rest once they stand, kept off a body and the ground, no garbage. Against `numbers.txt`, written on `33c73079`, to 0.1 mm: a faster way has to end up at the same place |
| `HandleScreen` | Built dll, with made-up lenses and a made-up camera of the game's. Where a point is in the phone's picture, beyond its edge and with the phone upside down too; a handle dragged stays under the mouse to 0.1 pixels, through 200 lenses, and neither nearer nor further; with no lens it goes by the game's camera. What the phone's lens is (`PhoneLensNow`) isn't in it |
| `Signs` | Built dll, on the tables alone. Every gesture has a name, 14 joints for either hand, each with a way and an across that stand on each other, a place all the time it moves, and a face that exists; 13 stays empty. What was put right by hand is for a gesture there is. The words for pairs come back as they were said; broken ones raise nothing, far ones are kept within reach. That the text is the one older versions know is held by `Contracts`. How a sign looks isn't in it |
| `Camera` | Built dll, on made-up cameras. The zoom held for a leash and given back, after a turn of the wheel put back; the phone taking the camera, another one in front, one that is gone: not written to; no field of view where it was: left alone, told once. The four ways round the camera's turn can go. Your head hidden in first person and back, in body and face; what a reader is told of it. Cammy's free cam: switched off, locked left alone, Cammy reloaded or gone. Cameras, skeletons and Cammy are made up, and no wheel is turned |
| `PhoneCamera` | Built dll, on made-up cameras. The phone's hold on the camera: distance and view as they were once it's let go of, what something else changed meanwhile left as that is, a camera that is gone not written to, no field of view where it was left alone. The mouse kept from the game: the selfie's right button, one held from before going through whole, the crouch's wheel and the phone's counted apart. Space held for a second is one photo, let go sooner none. The hook, the picture, the light in the world and the game's window aren't in it |
| `DpsBend` | Built dll, on made-up skeletons, against `bent.txt`, written by the build from before step 6.5j. Where the five spots are, standing and bent over; where a shaft's bones land: straight, bent, too short, out of reach, pushed together past the point, soft, with a knot, in a mouth, between breasts, on a bigger body, with others moving or stretching it after us, and left and right as mirror images; the test toy at each spot, in turn, in one hand and in both. No measured body is in it, nor how much is left for the garbage collector. `-- write` only for a new case |
| `LineUps` | Built dll, on made-up people of two bones with two animations each, and a SimpleHeels that moves you. It runs the frame's own steps and rows of `Stops` by name, so it also runs on a build from before step 6.5i. You put on the other's spot to 2 mm, both held still meanwhile and playing on at their own speed after; stopped, unloaded in the middle, a hand, auto align off; the nudge, and a DPS that changes spot. The speed: set, over, a pair's change, a DPS you aren't in, another plugin's timing, turned off, unloaded and logged out in the middle. A chain started over once, again after a redraw, by `/slappy sync`. An actor of yours put where it meets the other. Not in it: measured bodies, the real SimpleHeels, the climax sequence, GPose, the drawer in the window |
| `ToysOnBodies` | Built dll, on a made-up body with a made-up skin on shaft and breasts and four made-up stand-ins, against `numbers.txt`, written by the build from before step 6.4f. Where each of the toy remote's four toys goes, bone by bone: as it comes, buzzing, bigger and turned, moved, at three depths in both spots, with no skin read. A frame by its two steps: which are shown, one out of a DPS's or the test toy's way, the hum, turned off, with a wand on. How a body takes it, 240 frames each: rising, a sudden one, still, past 100 %. An own item shaken; one toy that fails leaves the others; a skin let go of. What a frame leaves behind, but for an array of up to about 270 bytes. Not in it: the real models, a real skin or skeleton, how any of it looks. `-- write` only for a new case |
| `Leaning` | Built dll, on made-up people, against `leaning.txt`, written by the build from before step 6.6d. The legs' solver: standing, squatting, kneeling, a tall and a small body, on tiptoes, a lick. Then a mouth brought to a spot, frame by frame: a kiss with and without the legs, a tall one with a small one, a bob, a lick, crouched, with hands on the other, a new body. Beside the numbers it checks that the mouths meet. `-- show [<dll>]` prints every pose to the bit, to compare two builds. Not in it: a measured body, a real face, whether the plugin asks for the right spot. `-- write` only when a lean is meant to come out otherwise. `-- frames <dll> <file> [fps]` writes every bone of every frame of those scenes, legs drawn lower than they're left, and 48 leans that move, jump and are let go of early; `-- against <old> <new>` says how far apart two builds are. Give an old build its own `Ape.dll` (a copy of the test's folder with that in it), or both run on the new one |
| `KissHands` | Built dll, on made-up people with the game's own rig. Hands on somebody while a mouth moves one of the two: none, a kiss on the lips and on the chest, a lick, a bob; one hand, two that ask different amounts of the body, a third one's, yours on theirs and theirs on you, let go half way, small and tall, drawn with Customize+, without the legs. At 30, 60 and 144 frames a second: the palm on the skin, each arm posed once and after the mouth, the lips where they belong, nothing jumps. `-- show <dll> [fps] [scene]` prints the numbers for any build. Not in it: a measured body, real skin |
| `PassedOut` | Built dll, on made-up people, against `lying.txt`, written by the build from before step U3. How they lie, each of the 11 ways and the other way round, to 0.0015. When it comes on, is over, is slept off, with the plugin off in between and sitting; who is refused what because of it, and that nothing is refused any more after turning off, a logout or a failed step; the word `rpo`, out and in; that all of what ends as you go down is tried, also when each fails; which keys go to the game; no garbage, with nobody out and with somebody. Not in it: the look round for a wall or a table, the keys as they are read |
| `Crouching` | Built dll. `Crouching` by itself, with made-up people. The wheel's notches from standing right down and back up; who keeps how far down into GPose and out: you, your copy, an actor; who is crouched when in the frame; where a crouch has moved a point. The legs are a stand-in that writes down what it is asked: how they look isn't covered, nor the key and the mouse's wheel |
| `Sound` | `SoundEngine` and what belongs to it, on made-up outputs: opened late, failing, stopping by itself, coming back, following the game's device, let go of while it opens, voices hushed and muted, a place that isn't a number. `PairSounds`: who is heard, muted one by one or by the group, stopped, promoted, swept, cleared. The reverb beside the old one (`ReverbBefore.cs`), to the sample, resting and woken. Prints what the reverb costs. One voice (`MoanVoice`) on a made-up clock, forty times with other dice: how often it moans and how far gone, left alone, taken, stroked, about to come, resting; on which beats of a climax; two who don't begin at once. `-- device` opens this PC's own output a few times, silent. Which device Windows says the game is on isn't in it |
| `Fluids` | Built dll. Floods, sweeping, reading sounds, what `Sounds` says of the plugin as it is made (which kind is on, how loud a leash is, whose DPS is heard, whose pair somebody's sounds are, a frame, a logout), what a DPS is heard doing (strokes, squelches, fingers, throbs, the heartbeat, plaps, who moans) and what is counted of it, when our output moves to another device, a stand-in's own model, what is written to a stand-in's bones and how one is shown, faded and put somewhere (`StandInBonesCases.cs`, on a made-up one: the numbers are those of the build before step 6.2a; what is kept fades in over half a second), whose look a liquid has, and which stand-ins each look is on over 600 made-up frames, beside a copy of the way it was worked out before (`LookCases.cs`), the liquids' numbers, who is in your group and what is sent of it (`GroupCases.cs`), what each clean-up takes and leaves (`CleanCases.cs`), what is kept over 600 made-up frames, drawn piece by piece as it was before step 6.2d (`KeptDrawCases.cs`), how many are kept, against a full count each time, and what goes first (`StoreCases.cs`), what lies on your head while it is hidden in first person and after (`HeadCases.cs`), log lines, and what the built plugin puts first in an export of the support log |
| `Ice` | A glass's ice (`IceInGlass`): nothing worked out until it is asked for, not settled in the frame, hidden until it is, then lying and moving as if it had been; taken out and back in, a glass turned over, one without ice, unloading. On a made-up glass. How it looks isn't in it |
| `LeanPreview` | Built dll, on a made-up body and made-up looks. The preview of a hand on an object: arms with nothing to do aren't posed, one on its way down or just put on something is; an arm tried up to a cost; when a look or a spot counts as the same; one hand a frame, the easier one shown, planned anew when you, the mouse or the spot move and hardly at all when nothing does; looked away between the two hands. Then a hand on a wall as they turn their back to it, both ways round, at 30, 60 and 144 fps: it stays till it's let go of, and comes down at 2.6 m/s at most. `-- plans <dll>` prints every plan and the times, and an elbow and a sliding hand over a moving table, wall and rail at 30, 60 and 144 fps, to hold two builds against each other (an old build with its own `Ape.dll` beside a copy of the test). How much a look wavers in the game, clicks and sliding aren't in it |
| `HandPlace` | Built dll and APE, beside a copy of the arm from before APE (`Before.cs`, never changed). Placed arms at 30, 60 and 144 frames a second: the first frame, a crossing over the shoulder and 150 hands moved a little way, the same to the frame wherever no search is handed out, elsewhere closer than the old arm would be a frame late; the examples and what a hand costs at every spot of them; the worker for the long searches; how arms rise, are blended and are held back, eased edits, turns, palm and collar. What `ArmGuideDriver` promises by itself is in APE (`-- posingtests`). Nothing here has a real body. Also what ordinary holds ask of APE beside the sums they were: palm, grip, elbow, torso, head, the other arm coming (`Holds.cs`, `Torso.cs`, `SpareArm.cs`) |
| `AdultOptions` | Built dll. **Show 18+ options** on and off: which settings, tabs, rows, carries, leashes, signs, titles and Quick Bar tiles are listed; what a pair's request gets, plain and with every Auto deny; that what is sent and taken in stays the same; which files may ask the question at all. A new 18+ option goes into its list |
| `PropTake` | Built dll, on a made-up body and made-up models. A prop taken in hand: a model's bones found by number, also with two models by turns, without strings made for it; the way round a hand has a thing the same as with every way worked out to its end, 300 made-up holds; the warm-up has tables of plain numbers; 13 takes one after another end in the hand with their model, no frame leaving over 200 KB behind. It holds no times: `-- times <dll>` prints each take's slow frames with what was compiled in them, to hold two builds against each other. Also what props give off (`Smoke.cs`): ten seconds of smoke, steam, flames, bubbles and pours with chance beginning the same each time, every half second against `smoke.txt`, which the build before the move wrote (`ec566ae`; `-- smoke` writes it anew); smoke turned off; and a drink's colour (`Colour.cs`): what is kept of a prop and that it goes, when a glass gets a new look. Nothing is drawn or heard there, and no colour is put on a real model. It finds `RpKnowBones`, `RpRollFor`, `RpGripped`, `RpHow` and `WarmMethods` by name |
| `PropModels` | Built dll, with a made-up Penumbra, against `said.txt`, written by the build from before step 6.4a (`b1b2c28b`); the part on what one poses a prop by was written by the build that brought it (`76f51ddb`). The pack missing, then there; a look's files, also put on a weapon; what Penumbra is given, when it doesn't take it, starts again or gives our files to nobody; weapon model or stand-in; how many props there is room for; which one is shown while both are there; unloading takes all of it back, once. Nothing is drawn there. `-- write` only for a new case |
| `PairEmotes` | Built dll. Invitations, answers, two at once, the 20 s after a no, the start by both clocks, who wins |
| `PhoneArm` | Built dll, on a rig read from the game with fingers, helpers and eyes added, against `arms.txt`, written by the build from before the phone's sums went to APE. Somebody with a phone on a body that sways, dances, lies or crouches, 128 scenes: either hand, selfie, back, Me, a pair's, four grips, portrait to very wide, high, low, far round, the stick short to long, put away, changing hands, the other hand on something, tall, small and without the last finger joints, and 40 by chance. Three moments of each, to 3 mm: arms, head, eyes, phone, and what the picture is taken by. `-- frames <dll> <file> [fps] [nudge]` writes every bone of every frame, `-- against <old> <new>` says how far two of those are apart, with how far the hand comes into the picture. The arm's own small sways are held still. How any of it looks isn't in it |
| `PhoneCrowd` | Built dll, on made-up people, against `looking.txt`, written by the build from before step 6.6i. Who is in the list, and how those looking turn to the camera |
| `ModOptions` | `ModMeta` by itself on files it writes: read again when a group is changed, removed or broken, and not otherwise |
| `Scene` | `Scene`, `DpsLinks` and `SceneFacts` by themselves, no built plugin. Every question against the loop it replaced, on 400 made-up scenes each. What is published isn't changed by what its maker does next, stays the same object while nothing changes, and leaves nothing for the garbage collector then. Stances and posed bones answered as they are at that moment. All five over at once. That each has one maker, and when in the frame it is made, isn't covered |
| `PlainMath` | Built dll. What the maths everybody calls gives, against `numbers.txt`, which the build before the move wrote (`a46ff31`): angles over a half turn, straight opposite directions, a face turned and mirrored. The reset buttons: those shown are put back, the other's stay, and what is yours alone isn't touched from an actor's. `BodyKind`, `GameCamera`, `Unseen` and the frame's time need the game and aren't in it |
| `Grips` | Built dll, on two made-up hands, a tall body's and a small one's without last finger joints. The grip of every kind of hold (20 kinds in 47 cases), which hold each of 88 prop names has, and a smoke's in each pose, against `numbers.txt`, which the build before the move wrote (`ec566ae`): to 0.00002, and it says how many are the same to the bit. What is kept: ready a while after it was asked for, the same one from then on, 160 at the most and the one longest not asked for goes. The fingers' sums from before APE had them (`Was.cs`, never changed) beside APE's on the same holds (`Measured.cs`): fingertips, joints and the held spot. Hands off a real skeleton and how a grip looks aren't in it |
| `PropArms` | Built dll, on two made-up people of three sizes whose chest and head move all the while. An arm with something in its hand, bone by bone as it's drawn, with its fingers, the thing itself and the head: 36 things held in either hand, sipped, emptied, from a can and off a table, dragged, lit, bitten, poured, out of a pack, struck, cut, stirred, put down and had again, over to the other hand, lifted, fanned, wiped with, played with, thrown, fed to somebody and handed over, broken off halfway; the head on what goes round behind them and on a phone's lens. Against `numbers.bin`, which the build before APE worked these arms out wrote (`dad697b2`), four frames of each second: the wrist, the fingertips and the thing to 1 mm, a quarter of a degree, the elbow to 2 mm. Stirring, pouring, ash tapped, a glass off a table and handing over sit on a tie between two arms (a millionth more or less tips the old build too): those may go another way for up to half the time, and have to be there in the end. `-- record <dll> <file> <fps>` and `-- against <old> <new>` hold two builds against each other, every frame, every size. What a hand does by itself (`PropLife`) goes by the time of the day and is off; purses and books aren't in the pack a build has, so they aren't in it either |
| `FaceTables` | Built dll. The 51 poses a face is made of, found by name in the whole dll: as many bones and the same numbers to the last bit as in `tables.txt`, which the build before the move wrote; no bone twice or not a face's, nothing moved, turned or sized as no face could wear. A load makes none of the faces put together from them; each of those has two poses of the same bones. How a face looks or moves isn't in it |
| `PropFaces` | Built dll, on a made-up body and made-up lips. What a prop does to the face against `numbers.txt`, which the build before the move wrote (`ec566ae`), to 0.00002: where lips meet and how a cigarette hangs from them, the head tipped back and turned to a place, back again, with a phone up, the lips when something moves the head after us, the face alone and over a DPS's. Somebody forgotten leaves nothing. How far a swallow moves the neck is written down with the neck. A real face's file, two people at once and how any of it looks aren't in it. It sets `phoneTurnedAt` and `phoneMoved` by name |
| `Tumble` | What falls, by itself on a made-up floor and table: a glass pushed off a table ends on the floor, a pair's where they said it does; where something in the air would come to rest; `TumbleWords` there and back, wrong letters and lengths refused |
| `AnimPace` | An animation's own speed beside another plugin's |
| `AnimStatus` | What "Right Now" says of a partner animation |
| `ToyStrokes` | A stroker's strokes |
| `PoseCompare` | The comparer of pose recordings, on made-up ones |

### How files and classes are cut

The plugin began as one class in many files. `Structure` keeps that from coming back. A new file or class keeps to these lines, or the suite fails and says what to do instead:

| A new one | Why there |
|---|---|
| Is no part of `Plugin`: those there are stand in `layers.txt` under "not yet" | `Plugin` only makes the classes and hands them to each other |
| Is named after a class in it. `HandPoserAim.cs` may hold a part of `HandPoser` | 224 of 688 files aren't, and nothing in them could be found by name |
| Holds one class over 60 lines. Smaller ones, records and enums may stand beside their owner | 60 lines are about what one sees at once |
| Has 500 lines at most (`///` lines not counted) | Nine of ten files have fewer |
| Is one class in one file | 91 classes are spread over several, one over 24 |
| Keeps 30 fields and has 40 methods at most. Plain data (`layers.txt`) may have any number of fields | Nearly all of a thousand classes do |
| Says in one sentence what it is for, in a `<summary>` above it | The map of all classes shows that sentence |

- `shape.txt` names the old ones that are beyond a line, and how far each may go. These numbers only fall. They are rounded up a little, so a mend in an old file passes and going on in it doesn't.
- **Solvers belong to APE:** how an arm, a back, a head or legs reach, bend, look or stand. `Structure` knows them by their sums, whatever they are called: a joint's angle from three lengths, a bone turned by a turn worked out there, the cheapest of many ways tried in a loop, a turn made on from itself until it fits, bounds halved. All but the first two count only where the method names a part of a body.
- `solvers.txt` names what still looks like one, with the reason why it isn't. None is left that would have to go to APE, and none is added. A glass, a rope or a towel that is worked out by the same sums stands under what it is, with its reason beside it: `Class.Method  # why`.
- What it doesn't see: a solver that hides its sums in small helpers, or one that is added to a method already listed.
- `-- plain` does it all without a build, without Dalamud and without the submodules, in half a minute. Only two numbers need the game's own types: casts of an address, and the game's structs in windows.

**The map:** [classes.md](../architecture/classes.md) has every class with its layer, its file and that sentence. `dotnet run --project tests/Structure -- map` writes it, without a build. Do so after a class is new, gone, renamed, moved to another file or layer, or described otherwise: the suite fails when the page is out of date. After a merge conflict in it, take either side and write it anew.

**The pages:** what [ARCHITECTURE.md](../ARCHITECTURE.md), the pages in `docs/architecture`, `AGENTS.md` and `CONTRIBUTING.md` name in backticks has to be there: a class, a member (`Skeletons.StartOf`), a file. So do the places they link to. If the suite says a page names what's gone, write there how it is now. It doesn't see whether a sentence is still true. Pages in `docs/refactor` say how things came to be, and may name what is gone.

**Before each commit:** `git config core.hooksPath tests/githooks` switches on a hook that runs `-- plain` when `source` or `tests/Structure` is in the commit. It is off until you do.

### What GitHub checks

`.github/workflows/checks.yml`, for every pull request and each push to `main`. It writes nothing and has no secrets.

1. **`structure`**, on Linux: `Structure -- plain`, then `Structure -- since <commit>`, which compares the branch with where it left `main`:

   | It fails when | |
   |---|---|
   | a number in `limits.txt` or `shape.txt` is higher, or a line of `limits.txt` new or gone | the line of a `ThreadStatic` field may go with the field |
   | something is new in `shape.txt`, under "still to go to APE" in `solvers.txt` (there is no such heading any more), or among the parts of `Plugin` in `layers.txt` | a rule that is new brings its first list with it |
   | another new line in `solvers.txt` has no reason beside it | the other lists have it above |
   | a file in `tests/Contracts/reference` is changed or gone | a new file, and more lines in `differences.txt`, are fine |
   | a name is gone from the saved ones: `settings.txt`, `neither.txt`, `quickbar.txt` in `tests/Contracts` | from one into another is fine |

   **Is it meant,** a commit of the branch says so in a line of its own, with the name as the failure gives it:

   ```
   Raises: Plugin fields, because the lamp is the game's own and has no class yet
   ```

   It then passes, and the line stands in the summary of the run for whoever reviews it, beside what is new in the other lists and which of the checks themselves were changed. Try it before you push: `dotnet run --project tests/Structure -- since main`.
2. **`suites`**, on Windows: Dalamud's current files, the submodules, the assets by `tests\assets.ps1`, then `tests\run.ps1`: every suite.

- On the day of a game patch the second job can fail for Dalamud's files alone. The first doesn't need them.
- The submodules are fetched from their own repositories. A commit of theirs that isn't pushed there fails the second job at its first step.

## 6. What no suite holds

- Whether something looks right.
- Real skeletons, real body meshes and other races, but for the one rig in `ArmReach`.
- The game's Direct3D: resize, a new swapchain, a lost device, upscaling, another overlay.
- That a ghost stands still in the scene while the camera turns.
- The hooks themselves, and that their addresses are right.
- The real sync server, a real sound device.
- Penumbra, Glamourer, Customize+, Brio, other sync plugins. Their answers are made up.
- What a step costs with bodies there. `Garbage` counts bytes, not time, and has no skeleton.
- Of 0.1.1933: throwing, catching, sharing, eating, the gym and the title as they run in the plugin, and of passing out the look round for a wall, a table and room to lie. Only the falling, the words on the wire, the order of steps and rows, loops and the last stage of our sound are tested.
- That `Frame.cs` gives its lists their `FirstRuns`.
- That new static members of Plugin are `internal`.
- That a text handed to a method and marked `OurText` there really is ours, and that who's who in the support log is right in the game.
- How today's build says these words of the wire: `hso hsp hss hspa c ms ok rpk cg`, and those for leans, a stance, a cage and soft spacing. That needs a skeleton, a skin or a camera. `Contracts` reads them from `reference/states.txt`, but doesn't say that they are never sent in it.

## 7. Tools for checking in the game

`/slappy step` and `/slappy pose record` need a Debug build or developer access. `/slappy debug` and `/slappy perf` work in every build.

| Command | What |
|---|---|
| `/slappy debug` | Logging on. Search the log for `[presence]`, `[own]`, `[overlay]`, `[props]`, `[hook]`, `[crash note]`, `[stop]`, `[hitch]` |
| `/slappy mark`, then Settings, Diagnostics, **Save support log** | A numbered mark, and one file with the last three sessions, without names. Works with logging off |
| `/slappy prop dev` | Developer access. Each loose model: whose, slot, look, and when it was last asked for |
| `/slappy step` | Names of the frame's steps |
| `/slappy step fail <name> [seconds]` | Makes one throw: only that part may stop |
| `/slappy perf test` | The guided timing test. Also `perf test crowd`, `perf test gpose`, `perf test props` |
| `/slappy pose record <label>` | 60 frames of every bone of you and who is posed with you |

Compare two builds in one scene:

```
dotnet run --project tests/PoseCompare -- before.pose after.pose noise.pose
```

`noise.pose` is the first build recorded a second time. Exit code 0: the same. 1: different. 2: not comparable. It lists bones that differ by more than 0.5 mm, 0.1 degrees or 0.005 in scale. No recordings are in the repository.

A hand on your own skin finds its arm by the moment of the idle animation it is taken at. Before you record such a scene set the idle back to its start, or record all scenes in the same order both times. Otherwise two recordings of one build differ too.

The plugin has the same internal name as the released one. Only one of them can be loaded, and both use the same settings file. Copy that file first.

## 8. Checked in the game

All by script, in Debug builds, indoors, with sync off. Only the player's own character, test copies and actors, and neutral items (cup, glass, rose, cigarette, phone, leash). Results come from values and the log. **Nobody judged the looks.** There was no crash.

Frame times from these sessions are in [performance.md](performance.md).

### Build `b897906` (end of stage 1)

| Check | Result |
|---|---|
| Load, unload, reload | Passed. The crash note's file is there while loaded and gone after |
| Quit the game normally, start it again | Passed, once. No crash message |
| Props, toy and leash out and away, 3 times | Passed. 0 loose models left |
| A hand held with a test copy and an actor; cup, cigarette, phone | Passed. No `[presence]` line |
| 682 colour changes of props in 45 s | Passed. At most 2 loose models at once |
| 40 props taken and dropped at once | Passed. 0 left |
| Turned off with an actor and a copy out | Passed. Both gone in 0.32 s |
| Window resized, GPose in and out, preview and smoke showing | Passed. Drawing went on, no trouble counted |
| Both previews off, grab key on a wall | Passed. The hand gets there, and no drawing hooks are made until a preview is on. A table wasn't tried |
| 10 reloads with things out | Passed. 0 objects left. Unload 1.02 to 1.05 s, load 0.89 to 1.55 s |
| 30 copies and actors made and removed | Passed, 0 failed, slowest 0.34 s. Penumbra logged 5 errors "no cache exists" meanwhile. No effect was seen. The cause was found later, in that log: [fixes.md](fixes.md#actors-copies-and-stand-ins) |
| `/slappy step fail hands 30` | Passed. Only the hands stopped, and came back after 31 s |
| The same for `leash`, `combo keys`, `faces as drawn`, `sync`, `windows` | Passed. One error line each, the rest went on |

Also seen: taking the phone out or putting it away, an arm bone jumped 22.8 cm and 25.6 cm in one frame. Not compared with an older build. It is meant ([decisions.md, 2.3](decisions.md#23-phone-features)): on `36fe582` arm and view were seen to cut in the same frame.

### Build `46ca094` (stage 2, up to who is gone and what is kept by address)

| Check | Result |
|---|---|
| `Presence` over redraws, outfit and race changes, copies, actors, props, GPose, off and on, with `Presence.Acts` off and then on | Passed. Nobody who was still there was called gone. No passers-by, NPCs, minions, mounts or pairs were there |
| What one look at who is there costs | 8 to 11 µs on average per load; one load 33.5 µs over few looks. 421 µs at most |
| `/slappy`, `off`, `on`, `stop`, unload, reload | Passed |
| Settings written after a change | Passed. After 1.06 s; a value that kept changing after 10.1 s |
| Settings kept over off, unload and reload; unknown content kept; nothing changed by the first load | Passed |
| No hitch while saving | **Failed once.** 78 ms at the first save after a reload, 55 ms of it compiling |
| Off, reload and unload with hand, prop, phone, actor and copy out | Passed. All gone |
| 5 loads | 1.11 to 1.22 s. Longest frame 510 to 604 ms, 6 to 8 frames over 40 ms. In the first, another plugin's hitch of 549.8 ms falls into it. The cause for the others isn't proven, and no older build was loaded to compare |
| First look put on an actor after a load | A frame with 214 ms of our drawing, 97 ms of it compiling. First read as the phone's; the log shows it was the actor |
| First use of the phone after a load | Step `phone` 89 ms |
| 20 props put into the hand quickly | 0 left over, but 10 of the 20 calls gave nothing back. Reason unknown |

Seen on this build: **a hand held on somebody is gone after GPose.** It is the same in the older 0.1.1824. By reading: `ApplyHands` cleared the hands while your copy in GPose wasn't there yet, before `GposeSaveHands` had kept them. Changed in `793e3ce`; seen to work on the next build.

### Build `c4f2c2b` (end of stage 2)

No error line and no failed stop in the log in any of these.

| Check | Result |
|---|---|
| Hand held on an upper arm, into GPose and out again: test copy 2 rounds, actor 2, out again after 0.3 s 2, with the step `gpose` failing 1 | Passed, 7 of 7. Back at full weight within 2.4 s each way. Not tried: a kiss, the hand lock, a pair |
| Outfit changed while a hand is held; race changed and back (Glamourer) | Passed, once each. The hand stayed |
| A sheathed weapon goes along with a carried copy, and is back after | Passed, once |
| Legacy movement: phone, carry, fight | Passed, once each. Standard meanwhile, legacy again by 4 s after |
| Leash on the test copy, by command | Passed, twice. It follows, comes off, nothing is left |
| Eyes on the phone while it is out | Passed, once |
| A fight with an actor, and with the test copy (#62) | Passed. Won after 11 hits, up again 8 s later, a second one refused meanwhile. Actor taken away in the middle: the fight ends |
| Hand on the shoulder of a kneeling actor (#111) | Passed, once. Knee and neck as without the hand |
| Actor, leash, cigarette, glass and three props out and away, twice | **One entry stayed in the list of loose models**, both times. Nothing else left. See [fixes.md](fixes.md#seen-in-the-game) |
| 30 actors made and removed, 10 of them at once | Passed. None left, no `no cache exists` from Penumbra |
| 10 reloads with an actor, a leash and 5 props out | Passed. Unload 1.03 to 1.15 s, load 1.20 to 1.32 s, no characters left. World models weren't counted a second way |
| Do effects cover the game's windows (#108)? The drunk screen against the character window | No, neither at its usual moment nor with the way back forced. No upscaling, one resolution. Smoke, pour and ghost not looked at |
| First uses after one load, before `f3fb6c8` and `2f16f9b` | First save 68 ms, first phone 80 ms, first look put on an actor 122 ms, compiling ahead 871 ms |
| The arm, beside Slappy and PR 96's | The same as before the refactor: [performance.md, 1.9](performance.md#19-repeated-on-the-refactored-build) |
| Frame times, three runs | [performance.md, 2.1](performance.md#21-frame-times) |

### Build `36fe582` (3.1, 3.2, slap fights, statuses, the support log)

No error line of ours in the log, but for the photo's below. Things were done by calling the plugin's own methods, not with the mouse on its windows.

| Check | Result |
|---|---|
| Three fresh loads, compiling ahead | Passed. 22069 methods in 973, 980 and 1114 ms, 93 first runs with 6 to 7 ms at most in one frame |
| First save after a load | Passed, 3 of 3. Longest frame 20 to 31 ms, no hitch logged |
| First phone after a load | Passed, 3 of 3. Step `phone` 0.5 to 1.0 ms, longest frame 21 to 31 ms |
| 10 reloads with an actor, a leash, a copy, three props and the phone out | Passed. Unload 1.04 to 1.06 s, load 1.50 to 1.80 s, no object and no thread of ours left. Customize+ loaded anew before two of them: `now after` once each |
| 3 reloads with a hand on the copy | Passed. 1.02 to 1.03 s |
| Unloaded 0, 0.1, 0.4 and 0.8 s after loading | Passed. 1.03 to 1.06 s |
| Unloaded while a skin's surface is built | Passed. 1.03, 1.44 and 1.58 s |
| Unloaded right after a photo | **Failed 2 of 3.** 6.05 and 6.04 s with `photo saved` still at work, once 1.26 s. One second after the photo 1.07 s. All files whole. Changed since: `9528fe0` |
| Somebody led, held and let go | Passed |
| The arm as the phone goes out and away, Selfie | Passed, 8 of 8. The wrist jumps in the same frame as the view cuts: 26 cm with **Keep phone hand out of shot** on, 3 cm with it off |
| Your own status over your plate | Passed. On, another one, off, and unloaded with it on: the line is gone. No online icon, no title, no Honorific |
| Slaps on a copy, how far the chest turns | One hand 4.1 to 5.8 degrees, smoothly. Both at once 0.9 to 1.3. **A second hand 0.17 to 0.25 s after the first: it snaps back by 3.3 to 4.7 in one frame.** After 0.10 s 1.3 to 1.5, after 0.33 s not at all. Three runs each. The same hand twice: the second goes after 0.38 to 0.42 s. Changed since: `6b82865` |
| The support log | A mark is in the file after 4 to 5 ms, an ordinary line after about 1 s. The export, 668 lines and 83 KB, was searched for the player's name, world, sync key, Windows user, paths and content ids: none. No pair was there |
| Step `action watch` | 0.01 to 0.02 ms a frame, no crowd |
| Frame times, and a held hand beside `c4f2c2b` | The same cost: [performance.md, 2.1](performance.md#21-frame-times) |

### Build `6aadc4c` (3.6, the chest's turn with a slap)

Beside `fbec079`, the build before 3.6. No error line of ours in the log.

| Check | Result |
|---|---|
| The chest as the second hand sets off, 14 cases, three runs each | Passed. Largest step in a frame 0.55 degrees at 0.10 s after the first, 0.69 at 0.17, 0.91 at 0.25 and 0.33, 0.16 at 0.70, and 0.70 with a grab instead of a slap at 0.17. One hand alone turns it 4.8 to 5.5 degrees |
| The first palm at the hit | Passed. 0.0 to 1.4 cm from where it hits alone |
| The first frames of a slap | **A flick.** The chest is off by up to about 5 degrees for one frame, with one hand alone too: largest step 0.9 to 5.0 degrees in 6 runs. On `fbec079` as well, and most likely what `36fe582` showed as 0.9 to 3.4. Changed since: `a7a4927` |
| A hold with temporary Customize+ sizes on, clip held still | Passed. Largest step 0.30 mm, no drift; let go and sizes off: back to the start. The same on `fbec079` |
| A sign alone, then off | Passed. Back to the start |
| A hand on yourself, recorded | The same as on `fbec079` when all scenes were recorded in the same order: 0.89 mm and 0.49 degrees at most. **Recorded alone it wasn't**, on `fbec079` either: fingers up to 63 degrees and 34 mm off, and two such recordings of `6aadc4c` 24 degrees apart. A part of it is changed since: `34dbfe8` |

## 9. Not checked in the game yet

### Changes after `46ca094`

Offline only or by reading, but for what section 8 has under `c4f2c2b`, `36fe582` and `6aadc4c`:

- What is kept of a skeleton, and what was last written on bones (stage 2.4): paused poses, faces, tails, ears and hair, a crowd.
- Less garbage per frame (stage 2.6), and whether frame times or hitches changed.
- Trying again after errors in sound and voices; files written whole; exports written off the game's thread.
- Stand-ins shown only once their model is their own.
- Fights and leashes with your own actors by a click (#62), kneeling yourself with a hand held (#111), Customize+ spacing and length (#95, #113), cum by the body as drawn (#110).
- `ShaftJoints`, sweeping, floods.
- Slap fights (#114; `2531ca0`, `5ba4b44`, `0773371`, `51dea60`), logging on:
  - Left, right, left, right as fast as it goes, on a copy's butt, face and thigh and on yourself: each lands, none on your own slapping arm. The same hand twice quickly: the second goes as the first lands.
  - The second button within the first half second of a grab: a slap, and the first hand holds on. After it: the elbow. The grab let go of just as the other hand sets off: that slap still lands.
  - Right slaps a cheek, left grabs that cheek at once, right slaps the other cheek within half a second: the first one stays squeezed in the left hand.
  - The chest's turn (`6b82865`) was measured on `6aadc4c`. Left: does the second arm jump at its shoulder as it sets off?
  - **An arm taken up again** (`a7a4927`), standing idle: one hand, each side, at least four slaps in a row a second or two apart. No step of the chest over 1.5 degrees in the first three frames after the click, the turn and the palm at the hit as on `6aadc4c`. If the cause is right, on `6aadc4c` the first slap of an arm after a load has no flick and the later ones do. The slapping arm's wrist and elbow in those frames too.
  - Then a grab let go of and taken again a second later, and a hold in a paused GPose with Customize+ on, let go of and taken again: the arm no different from the first time.
  - A short touch on a butt slaps, and does nothing where no hand reaches. With the hand lock on: slapped with that hand, then back on its hold. A hand with a phone or a prop in it doesn't slap.
  - "No touching" from a pair, combat, letting go of everything, or an actor's hands unticked, each while clicking: no slap after it.
  - A pair on 0.1.1885 watching: both hands swing there.
- Statuses over names (#109, `42e9fb2`), your own nameplate shown by the game:
  - The plugin off and on; another character: none. Nothing is left on others' plates after unloading.
  - With a title over the name, under it, none, and an online status icon. Together with a title from Honorific.
  - A pair with one: seen with **Show pairs' statuses** on, an 18+ one only with its own switch on. Their walking copy has it, the hidden one doesn't.
  - A pair on 0.1.1885: sees nothing of it, and everything else goes on.
  - How the window, the new button in the main window and the two rows in the settings look.
- The support log (#115, `aa62b09`, `65c922e`):
  - **First: play a while with a pair** (hands, a DPS, a kiss, a carry, leave and come back), then **Save support log**. The folder opens with the file. Search it for your own name, the pair's, both codes and the Windows user: nothing. The pair is the same "pair n" all through the session.
  - What it tells of who did what fits what happened, beginnings and ends. No pile of lines while a hand slides over a body, or in GPose with several actors.
  - What the step `action watch` takes a frame in a crowd.
  - Logout and in with another character: a second file, numbers from 1 again. Three files are kept.
  - The game ended hard: the line at the next start names the file, and its last lines are there.
  - A favourite face on the quick bar, if one fails: `facefav` in the file, not its name.
  - How the Diagnostics page and its button in the settings' overview look.
- Hooks (3.1; `620b76e`, `4805d35`, `44494b8`, `0787103`):
  - Customize+ loaded after us: whether the sizes are right after it. (The line comes once: section 8.)
  - Walking with a pair, and walking over to somebody you grab from a few metres off.
  - Hand previews and smoke, and the window resized while one shows.
- Background work (3.2; `31648b4`, `79e2dc5`, `5f3c80c`, `96ba63e`, `4cbfb97`). Each time: how long the unload takes, which should be about 1 s, and no line with `[background]` or `[stop]`:
  - **First: a photo, and unloaded in the same second** (`9528fe0`), five times: about 1 s, no `photo saved` in the log, and all five files whole. Taken and left alone: saved and in the clipboard, and the message comes once.
  - Unloaded in a crowd while skins load, with a ghost showing, and with sync and a toy connected. The pair sees you gone.
  - An actor with a look from a file made, removed, and unloaded while it still reads: no `actor_...` folder of this game is left in the temp folder.
  - A slap or two, a new known code, unload, load: the stats are as they were. A setting changed in the last second before unloading: kept.
  - Partial undressing, props in hand, DPS sounds, the body view and the `/slappy perf` report: as before.
- Drawing in the game's picture (3.3; `53d648c`, `dcf294e`, `3ca0ed4`, `41f3aaa`, `a0ab073`, `7a95bbd`, `85ee318`, `4578582`). Each time: no `[overlay] trouble` and no `can't be drawn here` in the log:
  - **First: turn the camera fast** with each of these up: the hand preview, a lit handle, a prop being put down, a hand on a table, smoke, a pour, the drunk screen. Nothing swims or trails behind, and a click on a table lands where the ghost was.
  - Resolution, window mode (window, borderless, fullscreen) and GPose in and out with a ghost and smoke up: drawn again within a second. Is there ever a line `[overlay] the game has another picture`? What does it say, and does all go on?
  - Load, unload and reload with a ghost and smoke showing: one line `drawing hooks made` a load.
  - From hand to hand, elbow, foot and knee of a pose: each lights up as before, no circle left standing. The leaning hand's ghost on both sides.
  - A cigarette's smoke and a torch's flame as before, also right after loading.
  - The frame time with a ghost, with smoke and with nothing shown, beside the build before: the median not over 0.05 ms worse.
- Our own characters (3.4, first half; `c298b00`, `52bb42f`, `e85ac5b`). Each time: no `[own]` and no `[stop]` line, no `no cache exists` from Penumbra:
  - **First: zone change, logout and unloading** with an actor, a led copy, the test copy, a leash and a prop on a stand-in out: nothing of ours is left standing, and nobody else's character is gone.
  - Thirty actors, clones of you and from a file, made and removed, ten of them in the frame their look is given. No files left in the temp folder, no collection of ours in Penumbra's list.
  - A removed actor, and a leash put away, show no other look and no bare body in their last moment.
  - A copy led and let go, a teleport with a pair, the test copy, a leash: made, away, and made again at once. The new one stays.
  - A pair's copy walked into shallow water and out: its steps splash, then stop. No `[floor]` line on game version 2026.11.25.0000.0000.
  - Penumbra off and on again with an actor and a leash out: next point.
- Other plugins started again (`b3a947a`, `8470bc6`, `0d0e7af`, `27ec39c`, `2d3d9c6`), a clone of you and an actor from a file out, logging on:
  - **First: Penumbra off and on.** Within some seconds each actor is on `Slappy Actor` again (on `7a50d83` it stayed on `Default`), with one line `[actor] Penumbra started again` each, drawn again once, look and sizes as before. 20 s later no more lines. The same locked into your animation, and in GPose. How long is the longest frame as Penumbra comes back?
  - Glamourer off and on, then Customize+ off and on: one line each. Then the actor redrawn: outfit, body, colours and sizes as before, and yours untouched.
  - Penumbra off and on, and Glamourer right after it: still on `Slappy Actor` 20 s later.
  - Penumbra off, an actor made, Penumbra on: it gets its mods.
  - The test copy out, Penumbra off and on, the copy redrawn: still your mods and outfit. A pair's copy the same.
- Those held in place (6.3c; `f9baede` to `08af8d6`), logging on. Somebody has to be really held: a pair with real pairs on, another player with the strangers' test, or a minion Glamourer draws as a person. The log says `holding object N`; without that line nothing was tested:
  - Led by the hand, turned, let go: no shaking, and then they stand where and how the server has them.
  - Two led, one let go: the other stays with you.
  - Turned off while leading, then unloaded while leading: back where the game has them.
  - No `[presence] set position runs on another thread`, nor `set rotation`. If there is none, `heldLock` may go.
- What the review of stage 3 changed (`203fef2` to `65404e9`), beside `f3ed2ef`, the build before:
  - **First: kneel** (a kiss low down, left so that you stay down), off, wait 2 s, on: standing, no snap down. The same with a crouch by the key and the wheel. Off and on within half a second: up without a jump. Kneel, log out, log in: standing.
  - In GPose crouch yourself, pick another actor, turn off, leave GPose, turn on: standing.
  - Clip a leash on a minion and send it away while the hand reaches: no crash, the arm eases back.
  - Hands, hair, tail, ears and face on somebody, a carry, a kiss: head, hair and hat go along as before.
  - A crowd coming and going, then another zone: a click lands on the right body, and your own skin isn't read again by the change of zone. The frame time beside the build before.
- A frame's end and a resize from Dalamud (U2; `d7f25f3`, `b58c091`, `63fa819`). Each time: no `[overlay] trouble`, no `drawing in the game's picture failed`, no `[stop]` line:
  - The hand preview, a prop's ghost and smoke up, then the window dragged to another size, maximized, borderless, full screen, minimized and back, another resolution: drawn again within a second, and the game's own picture has the new size.
  - The same up in GPose, in and out, in a cutscene, and with the game's UI hidden.
  - By eye: under the game's windows, over the nameplates, no flicker.
  - Reloaded with a ghost and smoke showing: one `drawing hooks made` a load. With logging on, one line `[overlay] others in the game`.
  - **With RivaTuner, Steam's overlay and OBS**, each started before and after the game: preview, smoke, a resize, full screen.
- What everybody borrows, out of `Plugin` (6.5a; `7f26918` to `feadfb2`). Moves, so a look in passing:
  - It starts; hands, a DPS and faces move at their usual pace, since the frame's time is kept elsewhere.
  - DPS settings, yours and in GPose an actor's: an arrow and a dropdown's **Reset** put back the ones shown, the other's stay. How far a sound is heard (yours alone) isn't touched from an actor's.
  - Somebody behind the camera, then turned to: posed again at once.
- What props give off, and a drink's colour (6.4c; `27768bf` to `cf6f7e9`):
  - A cigarette lit, a drag blown out, standing and walking; ash tapped off; a hot cup: thread, breath, sparks and steam as before. No `[props]` warning in the log.
  - A coloured drink poured into a glass, near and from over 8 m: the stream falls, it is heard, the glass takes the colour as it fills and doesn't blink. A cocktail with layers, and a bag with its four colours changed: the same.
  - A photo with the camera prop: one flash.
  - Soap bubbles blown: they float and burst on a wall, a body, a hand.
  - All props put away with smoke in the air: nothing left hanging, nothing heard.
- An actor's own settings, handed over (7.1a; `1ba102f`, `daa4f13`): in GPose an actor with DPS settings of its own that differ from yours in moans, jiggle, mouth, cum and balls. It goes by its own, you by yours, also after one of them is changed.
- Held things by APE (S10; `f6b2e4de`):
  - A cup, a bottle and a cigarette off a table, to the lips and back, both hands. Turned back halfway: no hop of the hand or the elbow.
  - A drink stirred and poured, ash tapped off, a cigarette put out: the hand gets there in one smooth movement.
  - A cup stays level while you walk, turn and are given another. A thing handed over and taken back.
  - A ball and a book thrown, a dumbbell, a fan, a towel, a purse off the shoulder and on again.
- How fingers lie round a thing, out of `Plugin` (6.4b; `0075f30`, `b064ed9`). The grips are the same offline, so a look in passing: a glass, a cigarette, a bag, a ball and a hand on a rail held as before, and a prop taken for the first time waits for its grip with the hand down.
- Where a skin is now, kept by a class (4.0; `4c3d484` to `9c25944`):
  - Both hands on yourself, one of them on the other arm: neither trails by a frame. The same with a kiss, and with a climax during it: a hand stays on the moving hips.
  - Crouching, and turned by a phone: hair, ears and tail are clicked where they are seen, and a hand on them stays.
  - The ghost of a hand shown while real hands hold: they don't jerk.
  - Somebody held changes clothes: the hand stays on, then lies on the new skin.
- Crouching as a class (6.6a; `504611f2` to `8e237587`):
  - The key held, the wheel all the way down and up: squat, knees, heels, folded; up again: risen on the knees, then the feet. Let go of and walked: up at once. Held while walking: down.
  - Into GPose crouched, with an actor crouched by its panel: both as far down. Pick the actor, turn the wheel, pick yourself: each keeps its own. Out: both as left there.
  - Crouched with a hand DPS, with hair or a tail in a hand, with the phone out, drunk: hands and phone are where the crouched body is, nothing at standing height.
  - A hand on a counter while squatting, kneeling, sat on the heels and risen on the knees, then off, then the wheel up: no jump, no tilt of the hips. Kneeling, they come up, step to it and kneel again there. A kiss on the knees, then the wheel: it goes on from there.
  - On an idle with the weight on one leg, down on the knees by the wheel, by a kiss and by a lick: the knees side by side, hips level, chest and head upright. Then walk off: up without the hips tilting at once.
  - From level 1.15 the wheel back up, a notch every four frames: soles down first, then up, no leg or hip step over 40 mm a frame at 60 fps.
  - Out of GPose while kneeling, and while squatting: down from the first frame you are drawn, no standing up and kneeling down again. The same with an actor and a pair.
  - A pair sees you go down and up.
- Lining up, a DPS's speed and a scene lined up as classes (6.5i; `127d128a` to `0353b9b8`), with SimpleHeels:
  - Give and Receive with somebody a step away and turned from you: both stand still at the start of their animation, you are put where the two meet, then both play from the start. The nudge moves and turns you on top of that.
  - Stopped in the middle, and unloaded in the middle: your offset is off after a stop, and nobody stays frozen.
  - The speed at 200%, then the plugin off, and the same unloaded: both animations go at their own speed again.
  - Two actors of a scene: the one that can be moved is put on the other. One redrawn in a DPS: the chain starts over together half a second later.
- The toy remote's toys on bodies as a class (6.4f; `6a5583ba` to `dd12b889`):
  - Each of the four on yourself, one after the other and all at once: on, buzzing, stronger, off. It sits where it did, shakes and hums; the body quivers and moans now and then. Off: gone. The same in GPose.
  - Clamps while the breasts jiggle: they stay on the nipples. The ring on a hard and on a soft shaft; the soft one isn't flung about by the trembling.
  - A DPS, or the test toy, in the spot of the vibrator or the plug: that toy goes, and is back after. An own item picked for one: it shakes.
  - A wand on somebody: hum and reactions as before, also with a remote toy on them that is then taken off.
- Leaning to a spot as a class (6.6d; `d47ecf54` to `381b7d93`), beside recordings or pictures of a build from before:
  - A kiss standing, on the lips and on a spot of skin. A tall one with a small one: one up on tiptoes, the other down, the mouths meet. Down on the knees to a low spot, then up by walking off.
  - Your lips clicked elsewhere: the kiss goes there. A sign at the mouth, a cigarette and a drink are at the lips as before.
  - A bob and a lick, standing off and knelt to: the head follows without wobbling; a lick begins slowly, the second one too, with the knees still down.
  - A kiss with your hand on them: the hand stays on, the other arm hangs still. The same crouched by the wheel.
  - A pair emote with a kiss, and one forehead to forehead.
- Voices, a DPS's sounds and what is counted as classes (6.5c; `a4a05b8f`, `fa963937`):
  - A DPS with sound, both ways round: plaps, squelches more often after a while, moans from both, further gone the faster it goes; calm after. The mouths move with the moans. Between breasts and in a hand: strokes both ways. Fingers: each push in.
  - The big heart: the heartbeat quickens, no moan is cut into as they come, a moan and a throb on each beat, quiet after. The same alone, and with an actor of yours in GPose.
  - A mouth on a shaft: sucks and gags, no moans out of that mouth; a lick is heard.
  - DPS settings, Sounds: each row's switch, volume and distance; "Hear one" for a female and a male voice; "As my character".
  - The statistics: an impact, a stroke and a suck counted, and still there after a reload of the plugin.
- Liquids drawn on stand-ins in one way (6.2a; `51afb0be` to `4621796f`), once at your own size and once with a character of another size. As before:
  - A shot (blobs and strands), a flood with its pools, the rope at pulling out and its snapping, the string after it, squirt, milk, drool, a drip, the DPS toy at a spot and in your hands: nothing at your feet, no long thin lines, each as see-through as it was.
  - What is kept, in two colours: it stays put, a new one fades in over half a second, a shot turning into kept doesn't blink.
  - Props and a leash as weapon models: placed and seen as before.
- Whose look a liquid has, and your group, as classes (6.2c; `a9f6b9f6` to `8f8a5699`):
  - Two or three people with different colours coming at once, one of them in the look with splats: each in their own colour, on the way and once it is kept. None changes colour as another starts or ends.
  - Your colour changed while your shot is in the air: what flies takes the new one, nothing is left hanging.
  - With a real pair 5 to 30 m away and no DPS, "Group with target": your shots land on them, and their climax is shown to you. Not any more once they are taken out, the group is cleared, or you change zone.
- The liquids that stay as classes (6.2d; `01de2585` to `c121d3ee`):
  - Kept on you and on the floor, then a top over it and off again: hidden, then back in the same place. Another zone: all gone.
  - Clean up all, yourself, and an actor of yours in GPose: each takes only its own. With a pair: they clean themselves, theirs goes on your screen.
  - A drip into a puddle, stood in, walked through, swept: it grows, stays, goes round the broom. A pair's swept puddle doesn't come back.
  - Many shots on several bodies in several colours: nothing blinks or swaps as the camera moves.
  - First person with the head hidden and something on your face, then out of it: on the face at once. Your own hand on your face lies at the face, not in the neck. Cleaned in first person, left, then something put on your face some time after: right there at once.
- What lies under the mouse as a class (6.4e; `a4db59f0` to `58da737b`):
  - A glass put down in the middle of a table, next to its edge, half over it, next to another glass: where it goes is as before, else "Too close to the edge." or "Something's in the way.".
  - On somebody's knee: "Not on someone.". Once they have walked off it can be put there at once.
  - One that is down slid along a table; Shift over a glass table; the grab key with a glass in the hand. A hand on a table still finds its place.
- A DPS's bend and the test toy as classes (6.5j; `68c04b44` to `da4ba8cf`):
  - A DPS from the front and from behind, a blowjob, between breasts, with shafts of two lengths, one of them too long: it bunches up inside, doesn't come out, its length doesn't twitch; thinner in a mouth.
  - The same with Customize+ on the shaft's bones: in the spot after some seconds. Other clothes or another race meanwhile: no jump that stays.
  - The test toy at each spot, in turn, in the left, the right and both hands. One hand of both let go of: the other keeps it. The last one, or **Stop all**: it is gone. Its button on and off; its sliders move it.
  - `/slappy dps log 3` during a DPS: recorded, and on the clipboard.
- Mouths and holes as classes (6.5g; `54dbd13b` to `bae3ae96`):
  - A blowjob seen from the side, on a body that isn't measured: the mouth stays open round it all the time, also with the DPS window's spots open and with time stopped in GPose. A thick one opens it wide, the cheeks go in as it pulls out, the throat swells deep down.
  - The same paused, with a Customize+ profile that changes the face: the jaw doesn't go further open by itself.
  - Licking: the tongue out and waving, the clit goes along, a wet sound now and then. Sucks and gags in a blowjob, counted in the stats.
  - A pussy and a butthole open round what is in them, fit a thick one and close after. `/slappy test gape`: open about a minute, then closed. A climax inside and pulled out: it stays open, then closes slowly.
  - Fingers and a plug on a measured body sit where they did, cum and drip start at the tip.
- What sounds are heard, as classes (6.1m; `2a19a2e3` to `83adba56`):
  - A slap, a leash clipped on, a kiss and a DPS with moans: heard as before, quieter further off, from the side they are on. Each kind turned off in the settings: silent.
  - With a pair: heard; muted, it stops at once; heard again after. All pairs' sounds off and on: the same.
  - **Other people's DPS** off, two actors in a DPS: silent, yours is heard.
  - A drink poured: the pouring goes on and fades. The dev window's Sound FX tab, **Play an impact**: one impact where you stand.
- The faces' tables as classes (6.5b; `fe11a9c`): three idle faces, a DPS with the automatic face and one with Ahegao: as before, and no hitch at the first face after a load.
- Face, head and throat with a prop as classes (6.4d; `d484b8d` to `97d2abb`):
  - A drink standing and lying back: the head goes back with it, the glass stays at the lips, the throat moves with each swallow.
  - A cigarette with the phone's camera up: it stays between the lips, the face stays on the lens. Phone away: the head is as before.
  - A prop put down and taken up: the eyes and the head go to it and come back softly.
  - Another head or face put on with a cigarette lit: within two seconds it sits between the new lips. All props away and one out again: the same.
- Actors' looks and animations as classes (6.7b; `a5d220c` to `650cb0d`), logging on:
  - **First: a clone of you and an actor from a file:** mods, clothes, body and sizes as before. **Update Look** on the clone after you changed clothes: the new look, no second collection of ours left in Penumbra.
  - **Set Anim** in a modded animation on both, **Free Anim**, set again. **Update Look** while it is set: still in it, with your mod.
  - One removed, one taken by a zone change, then turned off, then unloaded: no temporary collection in Penumbra, no temporary profile in Customize+, `Glamourer told to forget` once for each. A new actor doesn't come up in an old one's clothes.
  - Penumbra off, two clones made: one line `[actor] Penumbra: ...`, not one each.
- Loose models and the phone's light (3.4, second half; `c1505f0`, `86a0ab0`, `5dc8fd7`, `6a7d3b9`, `1e71ce5`). Each time: no `[own]`, no `[stop] ... failed` and no `[presence] ... runs on another thread`. `[own] ... weren't in the world any more` is expected after a zone change with a light, leash or props out, and a finding at any other time:
  - **First: the phone's light on and off twenty times** (each camera mode, the torch button, the phone put away). It goes out at once to the eye, and there are never two. If the world's list didn't hold lights after all, a new one would be made every frame and the old ones would stay.
  - The same through a teleport, a cutscene, GPose in and out and a logout. After a zone change with the camera up it comes back on.
  - Unloaded with the light on and with the camera up: gone, no crash, none comes back.
  - Props, a leash and an actor on it, all put away, then `/slappy prop dev`: is what is left "you, slot 0", and is that leash in your hands? Put it away too: nothing left.
  - A leash in a colour of its own on an actor, another one carried and put away, the actor removed: the leash in your hands has the first one's look.
  - Liquid on somebody who is then drawn as a Lalafell, and your own leash put away: gone at once.
  - An hour of play with props, a leash and the light, through zone changes. The frame time with the light on, beside the build before.
- A hand DPS keeps its hand (#116; `441286c`, `6976d59`):
  - **First: a hand DPS into the right hand,** then grab and let go with the left ten times, another part and the same shaft: the right one strokes on without a jump. The hand lock on, a grab, off: the same.
  - The right button held on a butt, from near and from a few metres off: the normal grab, no hand, no walking over, and the ghost hand shown is the left. A click: a slap at once, no hand. Both cheeks: no hand.
  - Both hands stroking, and one fingering: the same.
  - Letting go of everything, and the DPS ended: the hand lets go.
  - An actor's hand stroking, in GPose and outside with **Actor Hands** on: its other hand grabs and lets go, **Actor Hands** off. The stroking hand never jumps.
- A hold on skin after another one (`34dbfe8`):
  - A hand on yourself, recorded alone three times and once after other scenes, the idle set back to its start each time: within about 2 degrees of each other. If they are still 10 or more apart, the idle's moment isn't the rest of it, and [the open point](fixes.md#arms) has another cause.
  - A hand on yourself, let go, elsewhere, and back to the first spot, a few times: it comes as quickly as before, no hitch (`/slappy perf`, `hands: rebuilt arm`).
  - A hand dragged on where its arm is refused, for some seconds: no hitch. There a hold may begin anew every few frames, 1.6 MB each time. By reading.
- Taking a prop (`76ea337`, `cf64ca6`):
  - **First: the scene with the long frames again,** `/slappy perf` on, 2.5 s apart: a cigarette, then highball, cup, mug, rose, cup, mug, rose, highball, mug, and a lighter. The worst frame of `rp props: pose` in each take: about 3 ms at most (on `7a50d83` 4.4 to 7.6). The first highball after a load by itself, with its compiling (13.1 ms, 7.6 of it).
  - By eye: each is in the hand as before, the same way round, and nothing jumps as one model takes over from the other.
  - The line `[warm] N methods in M ms` after a load, beside the build before: some more methods, about the same time.
- A glass's ice (`bbafef2`). On `7a50d83`, by script: the first highball after a load was there one frame before its ice, the second had it at once, and a mug had none until asked:
  - A highball, a rocks glass and an iced coffee taken in the hand: the ice is there with the glass, lying as before, none popping in or jumping. Turned over, refilled, ice off and on. Switched on for the first time in a glass already held: how long until it shows.
  - A mug: no marshmallows until they are asked for. Then they float on the drink at once, in a full one and in an empty one being filled. A pair's glass with ice.
- The hand preview on objects (`f7cfba5`, `8e5f41e`), grab key held, no prop out, `/slappy perf` on, beside `6aadc4c`:
  - The mouse still for 10 s on the floor near you, on a near wall, beside somebody, on a table's edge: `rp props: pose` and `interaction` together under about 2 ms. If `interaction` stays over it, looks waver more than `LeanClose` allows.
  - The mouse moving over floor, table and a rail for 10 s: no frame of ours over 8 ms.
  - By eye: the ghost follows the mouse and changes hands as before, and stands still with it. A click lands where the ghost is, with each hand, on floor, table, wall and rail. Then slid along, a second hand next to the first, and walking up with the button held.
  - A prop in one hand and the other laid on a table, a lighter held to a cigarette, a toy put away as a prop comes out: the arms rise and go down as before.
- What pairs send and what must reach them (`eb09284`, `693a88a`, `f2b2e9e`). Needs others:
  - A pair on an unchanged 0.1.1885, with so much going on that the log says `[sync] too much at once: ... nor the longest of the rest`: a no to holding hands, to a leash and to a pair emote, and letting go of everything, arrive at once. With less going on all is back, and no climax, clean, yank or undress request is done over again.
  - Swapping places in a chain of three by hand, a few times, also clicked quickly: all three end up holding the hands they should.
- Sound (3.5; `bba1f67`, `bc858c3`, `91f3515`, `90b9f9b`, `df4c52d`). Each time: no `[sound]` warning, and no `[hitch]` with a sound:
  - **First, right after loading:** the first slap, the first impact and the phone's shutter are heard, not from the second one on. Then a moan, DPS sounds of each set, a vibrator on a remote (its hum without gaps), room echo on and off, near and far.
  - Headset out and in; the device changed in Windows, and for the game alone: heard on the right one within a few seconds.
  - No device at all: `[sound] no output could be opened` once, no hitch every 5 s. Plugged in: heard again.
  - Unloaded while a moan plays, and in the first second after loading: well under 5 s, and `sound output` isn't named. The same with a Bluetooth headset.
  - Tabbed out, with the game's boxes for sound in the background ticked and not; a pair muted while they moan.
  - A headset with "Xbox" or "controller" in its name as the Windows default: sounds play through, without a break every 3 s.
- Bones and who is followed (3.6; `a6f12aa`, `14547e4`, `4d7fb78`), beside `fbec079`, the build before. Each time: no `[bones]` line in the log; one is a finding, with the name in it:
  - **First: GPose with a Customize+ profile,** nobody held, then a grab on an actor and let go of again: no arm or leg shakes or drifts afterwards.
  - **Then a kiss with hats, ears and long hair,** crouched and standing: they stay on the head, and the head doesn't go off twice as far. The same leashed, carried and with the phone up.
  - Pose recordings (`tests/PoseCompare`), everything held still: both hands on yourself, stroke grip, hair and tail, a kiss with hands, a leash with two, a carry with the phone, a DPS with hands. Equal. None was made yet.
  - Customize+ with arms, breasts and legs changed, on you and on somebody held: hands lie on the skin as drawn and no arm jumps, while held and after letting go; with nobody held; with only a hand sign; with only liquids and their spots shown, whose dots stay on the spot.
  - The grab key held while your hands are on somebody else, with a profile that turns your arms: the turns don't come back.
  - A led copy let go of while held: nothing goes on pointing at it, no `[presence]` line.
  - The frame time in a crowd: the median not over 0.05 ms worse.
- Skins (3.7; `5346947` to `292983a`), beside `7f66ede`, the build before; if something differs, `258cf03` too, which has the moves only:
  - Recordings with everything held still: hands on butt, breasts and shaft with skin surfaces on, on yourself, a kiss with hands, the hover's ghost hand, elbow, foot and knee, cum on skin, a leash on a tail, a chain on a minion. Equal.
  - **A crowd,** the mouse swept over it, then the first touch: the one touched is read first and the hand lies there within about a second. No `[hitch] 'hands'` or `'interaction'`. The times beside the build before.
  - Clothes changed while held, somebody else's and yours: the hand lands again on the new ones. Changed back within 10 s: at once, with no new `[skin]` reading in the log.
  - Somebody held is redrawn by Penumbra; somebody leaves and comes back.
  - A hug asked of somebody nobody has touched, with a crowd being read: it works, without "couldn't hug them".
  - The hand's ghost with gloves on, on somebody with a saved and a temporary collection: the temporary one's bare hands.
  - Memory: [performance.md, 5](performance.md#5-still-to-be-measured).
  - A first grab just after loading.
- `Scene` (5.1; `b2e9b68` to `68e74d5`), beside `34dbfe8`, the build before:
  - **First: turned off in the middle** of a DPS, a kiss, a lick, a stroke and a carry, then on again: nothing goes on by itself, no mouth, face or moan left over. The same with a logout. Does a kiss look or sound odd in the half second in which it eases out?
  - Turned off in a DPS, into GPose, on again there: no DPS on the actors. Not turned off: it is taken along as before, one on the butthole still there.
  - Pose recordings with everything held still: a DPS alone and with hands, a hand DPS (stroking, fingering), breasts, a mouth that bobs and one that licks, a kiss on the lips, on skin and kneeling, a carry, one with the phone. Equal. None was made yet.
  - A DPS with a pair, seen from both sides: who is in it, moans, faces, sounds, the climax heart, the DPS window's line on whether the mouth moves.
  - In GPose: a posed hand said to finger does, an actor's own kiss and DPS.
  - Lining up while a DPS goes, then ended: nobody jumps.
- The arms (4.1; `24ea580c` to `c6d273a9`), beside `6d5c4de2`, the build before:
  - **First: two hands on a body, then unloaded,** ten times: no crash, no `[background] unloading, and still at work` with `an arm` in it, the arms back as animated.
  - Every kind of hold: skin, grips, breasts, butt, tail, ear, hair, holding hands, a slap, in a kiss, in GPose, a pair's. As before.
  - Hover, then grab: the arm goes on from the ghost's. One hand held and the other hovering near that arm: the ghost's arm goes round the held one.
  - A DPS between breasts, from the side: both hands go with them, the elbows quiet.
  - Somebody held changes race or is redrawn: body and head right at once. The same with a cigarette at their lips.
  - A sign, a toy and the phone raised and lowered, a prop swapped for a toy in the same hand: the arm doesn't drop between.
- A set of hands posed part by part (4.2; `8fbc1970` to `95944114`), beside `e17a8da7`, the build before. What no suite has:
  - **A hand clicked on a cheek, a thigh, the head and your own arm, then slid about:** it lies flat, glides, no jump.
  - One hand held, the other hovering near that arm: the ghost's arm goes round it.
  - A hand DPS, stroking and fingering, the hand on the measured shaft.
  - A slap with the right hand while the left one sets off to hold: neither chest nor left arm jumps.
- Each hand's own skin and shaft (4.3; `6f0d68aa` to `f862c1ba`), beside `34061aaa`, the build before:
  - **Both hands on skin at once,** a cheek and a thigh, then two people: each hand's fingers lie on its own spot, none shakes.
  - One hand round a shaft, the other on skin. A hand held on skin while the other hovers over skin elsewhere: the held one's fingers don't move.
  - Right after that a leash, the phone, a glass, a fist in a fight: plain grips, no finger bent toward the skin of before.
  - `wrap: touch search` in the times: .87 to .91 ms on `36fe582`, no more now.
- Your state put together by a list of writers (5.2; `ac00ed40` to `8da7a3bb`), with a pair on 0.1.1885, both ways:
  - Every synced feature once. The log without `couldn't be put together`.
  - A refusal and a let go while a lot is going on: they arrive. The connection lost and back: everything is told again.
- Phones, crowd and signs as steps of their own (6.3a; `e2f57642`, `1f45860e`):
  - A leash on somebody and your phone up, also on the stick: both as before. The phone put away, the leash taken off: gone at once, not in the air for a moment.
  - A sign held in a selfie, somebody of the crowd looking into the lens, a hand on your own hip with the phone up. The same in a kiss and while carried.
  - `/slappy step fail leash 30` with all of that: phone, looks, hands and sign go on, the leash stays in sight. After it, it is held again. The same with `phones`: the leash goes on.
- What props, leashes, toys and liquids are drawn with, in classes (6.4a; `dd37b9f5` to `2a8c8d40`):
  - A glass in the hand, filled, drunk from, put down, taken up, its colour changed meanwhile. `/slappy prop dev` says it's a weapon model. `/slappy prop dev old`, the same as a stand-in, and back: only one is ever seen, in place, nothing giant or at your feet.
  - A glass thrown to pieces, a camera's flash, a prop out of sight and back in.
  - A leash, a remote toy and the phone up; a leash skin's settings changed meanwhile: it's drawn anew in the new look.
  - Penumbra turned off and on with a prop out: it comes back. The plugin off and on with all of that up: no body, model or light left behind.
- An elbow dragged with the mouse (U5; `434621c0`, `ac2c6cd8`), left and right arm, by the elbow and by the middle of the forearm:
  - A hand on somebody's skin, on yourself, a sign, a toy, a prop, an idle arm, a hand on a table, a knee, slowly and fast: the elbow comes to the mouse and stays there, never past it and back.
  - The first six on beyond where the arm stops, and back: it stops without a jerk, and leaves the limit as the mouse comes by it again.
  - From the side, out to the edge and back: not over to the far half. The mouse flung to the arm's other side and held still, button down: the elbow goes round in under half a second.
  - A double click: back to by itself. The group key: both arms, mirrored.
- Handles on the screen, fingers in a shape (6.8a; `4ca2eaa4` to `c98d7ea2`):
  - A raised sign's hand dragged, turned and wheeled, without the phone and in a selfie, there also zoomed in till the wrist is past the picture's edge: it stays under the mouse. The same with an elbow. With the flip camera, lying down: a drag still goes the mouse's way.
  - The flex on the phone: the bicep bulges, forearm and hand keep their size. The phone's hand, a sign and a hand round a prop: fingers as before.
- Passing out as a class (U3; `43943868` to `8d19a72a`). Each time: no `[out] ... couldn't be ended` in the log:
  - Drink till out with a hand on somebody, a leash held, the phone out and a glass in the hand: the hand, the phone and the glass go, down they go, the bubble counts. "Get up" once it is over: up and awake.
  - Out: W, A, S, D, the arrows and Space do nothing, Alt+S opens the chat, and Alt, Ctrl or Shift with a movement key doesn't make them walk.
  - The plugin turned off while out, then on: a hand and a kiss aren't refused.
  - With a wall behind, a table ahead, on a chair: against it, on it, in it. A pair sees the same.
- The camera as classes (6.3b; `e1ec4abd` to `8e11f7de`):
  - Ctrl and the wheel over somebody on your leash: the leash changes, the camera stays. Into GPose with Ctrl held and out again, and the phone out with Ctrl held: the zoom goes as far as before. **No `[camera]` line in the log:** one means that the field of view stands elsewhere, or that the range we take for one is wrong.
  - A wheel click or turn that picks a leash's place: the camera doesn't move with it.
  - First person with "POV" on: the head is gone, hair, face and hat. Off, third person, GPose: back at once. What lies on your face or in your eyes is in place meanwhile.
  - Holding hands: walking goes by the camera, all four ways, in first person too. With Cammy's free cam on it goes off, within ten seconds of a reload of Cammy too; locked it stays.
- The phone's camera, mouse and photo as classes (6.6h; `caf00846` to `7294fcf9`):
  - Zoom and turn the camera, then the phone out and away ten times, in Selfie, Back and Me, once from first person and once with Ctrl over somebody on a leash: distance, way and view as before each time. **No `[phone] the camera's field of view isn't where it was` in the log.**
  - Selfie: the wheel for the arm, a right click swaps the hand and doesn't turn you, the aim key held and tapped, framing at each height. Back: the wheel zooms, the lens stays on the phone. A wall behind: the camera goes through it, and stops at it again once the phone is away.
  - The crouch key and the wheel with the phone out: you crouch, no zoom. Without the key: it zooms.
  - A photo by the button, by Space held and by `/slappy photo`, with a text dragged and made taller, in 16:9 and 1:1: saved and copied, the text where it was, the game's UI back. A tap on Space jumps.
  - The light on, off, its settings; "Me": it goes out.
  - Unloaded with the phone out, in Selfie and in Back: the camera as before, no light left, the right button and the wheel the game's.
- Faces as they are worn (6.5h; `cc003276` to `b81883a6`):
  - A face from the phone, changed, and gone when the phone is away. The pucker of a kiss comes and goes.
  - A DPS with reactive faces on: both faces grow with it, winces and moans, a climax with its waves, the smirk after. The voice moves the mouth. Tongue and drool, and picking the drool's spot.
  - **A chosen face in a DPS** (`c4046b02`): "Play in emotes" on, it is worn all through; off with reactive faces on, the DPS's own; both off, the chosen one, which still gives way while the animation has an expression of its own. Switched in the middle: no snap. In the mouth: the DPS's, and the chosen one is back at once after.
  - The Face window: as before, folded and open, chained and unchained, Combine, a favorite saved, worn and deleted, Reset, Restore. Export Pose: the slider holds the frame, and the file loads in Brio.
  - A finger at the cheek and at the lower lip, a prop at the lips in and out of a DPS, drunk lids, a selfie with the eyes on the lens.
  - Turned off in the middle of a face: the game's own is back.
- The signs' tables and words (6.8b; `722efae4`, `3766fdfc`):
  - A gesture with one hand, one with two, a suggestive one with its face: fingers, place and face as before. A hand moved by its handle stays there; Reset position puts it back.
  - A sign on the phone, and a gesture with a moved hand seen by a pair, both ways.
- The hands' poser (4.4; `8f423e75` to `c87e1a19`): a hand on each kind of part with the ghost of the other near it, by turns on and off: neither moves the other's fingers. A hand moved by its handle. Hands on an object out of reach, the ghost standing where you would.
- Drunk and leaning (6.4g; `d55f2ca8` to `136ea1ee`): drunk on foot, sat down half way, with a hand on a table, into GPose and out: as drunk as before. A pair unpaired while drunk stops swaying.
- Props (6.4h; `abfc42c2`, `708e25a7`): take, drink, put down, hand over, throw; another zone with a glass in the hand; a pair with props goes away: nothing of theirs is left.
- The Honorific title (U4; `dd7cfa85` to `b5e73e40`): on, off, unloaded, with a plain, a coloured and a gradient title of your own: yours is back each time. Honorific restarted.
- The jiggle and the belly (6.5d; `028b427c`, `49de296d`, `ed2f715c`): a DPS's thrust, a slap on the butt, a belly fill, a toy's buzz. Log out with a full belly and in with another character: it is empty.
- Your own toys (6.1d; `f3c109a0`, `211172cb`): with a device, a DPS and a slap are felt, the stop key ends it, also with the plugin off. A letter as the stop key while typing: nothing. F9 or Ctrl and a letter: it stops.
- Recorders and watches (6.1b; `472fefe4`, `2ed35907`): the 0.4 scene with logging on, each developer's command once, the test copy made, moved and removed.
- Stand-ins and leash points (6.3f, 6.3g; `772fb97e` to `7c0d3485`): a leash, the phone, a stick, a toy and a liquid come and go, a leash's colour changed while it's out; clamps, plug, ring and collar sit where they did, also on a minion. The minion sent away on the leash. Penumbra restarted. Frame times and garbage with several leashes.
- The phone's crowd and faces (6.6i; `5cb90484`, `bb892a2e`): people around set to look, lying, sitting and standing; a sign and a face for one of them; a saved face worn, the phone out, another one for the shot, the phone away: yours is back and still marked.
- Pair emotes (6.8c; `ab6824c1` to `09b93e3f`): each with an actor, with and without its face; with a live pair both ways, a no, both asking at once, one walking off.
- Hair, loose limbs, cages, knots (6.5e, 6.5f; `bc45172e`): long hair with the head tipped, loose arms, legs and back, carried and dropped; a cage worn, with liquid out of its hole; a knot in and out; all of it seen by a pair.
- Props at rest (U7, U8; `b03387dc`): the first dumbbell, bag and burger after a load: no hitch, in the hand within a moment, fed without a jerk. A cigarette flicked away. Three throws in a row. A glass dyed over and over.
- Room for skeletons (U6; `55e12f30`, `a07f1e83`): `/slappy prop test 200`, then an actor and a copy. A full venue: what is refused says so once in the chat and comes when there is room. A teleport with an NPC by the hand into a full place: the same.
- Plain models (U11; `2e9a3167`, `dc53e01b`): `/slappy prop test plain` with 100 props: nothing vanishes or jumps, a glass taken up has its own model again; off, and the files are gone after a minute.
- The windows (7.3b; `89c55d6b` to `6e061a76`, `54003835`): every window once at 100% and at 150%, dragged bigger, colours and icons as before; the Quick Bar; the phone's bars, lists and caption.
- Undressing part by part (6.1f; `d4d4405d` to `c7b1df44`): a piece off by its mod's option and on again, twice; a group removed from the mod in between.
- AltGr (`c71e4d32`): Ctrl and a letter as the stop key, then an @ typed with AltGr in the chat: the toys stay on.
- Hands (4.5; `517dacdf` to `731ac0ed`): each way a hand starts and ends, both sides. A part, skin, a shaft, tail, ear and hair; hand in hand, parted by the key, the window and by walking off; a slap, slaps in a row, a slap with the other hand still holding; a hand DPS with fingers and with a stroke; hands at the breasts; led by the tail; a leash; an object leant on. A grab with one hand put aside comes back after it. Two hands on one part, one let go. Then everything let go of at once.
- The same into GPose and out (`15ba2a02`, `f99dec1d`): the copy's fingers lie as yours did; moved there, yours are unchanged afterwards. An actor with hands of its own, and taken away while they hold.
- Actors' settings (7.1b to 7.1d; `40c56632` to `bbed17ae`): two actors in GPose with different settings. On each one's DPS pages every list, slider, reset button and section's reset changes that actor alone, and you with nobody picked: also dangling parts, knots, Configure Holes, hand strokes. The search for changed settings. A preset saved and loaded for each. Out of GPose: yours are as before. A preset loaded by another plugin while an actor's page is open changes yours.
- Your copy in GPose (`c66383ec`): follows a changed setting at once, a DPS's speed among them.
- A liquid's spot (`639fae8e`): with an actor's page open, picked in the general settings: dots on your own copy, and yours is set. Picked on the actor's page: the actor's.
- Commands (7.3c; `ee7879cc`): `/slappy`, `dps`, `toys`, `kiss`, `phone`, `leash`, `hold`, `sign` with a text, `cum`, a wrong word. `/slappy stop` with a hold, phone, prop, sign, face and loose limbs out: all gone, but for what is set to be kept.
- The ears (U10; `04705c70` to `6787cb04`): a few drinks, the plugin's own sounds go dull and come back; the effect off, plugin off, logout, five reloads in between. The switch for the game's own sound is greyed out. Before that is switched on: the list in section 2.
- What flies (6.2e; `f569f96f` to `0eb107f8`): coming alone, inside somebody, on a face, on the floor and on a pair; strands; an eye hit shuts and opens again; the shaft aimed; in GPose as an actor.
- Flood, rope, strings, drips (6.2g; `63f82d3c` to `545ac670`, `edfd669a`): each out of both holes and, but for the flood, off the tip. Strings and drips on you and three others at once, then a fifth: the farthest gives way, yours stays. In GPose target somebody whose string is running: it goes on. **Push out** on a filled actor you control outside GPose, with yours empty; in GPose with and without a target.
- Jets (6.2f; `e1ecd146` to `07551cfd`): squirting and milk, yours, an actor's and a pair's together; milk by hand, left, right, both; yours stopped, theirs go on; a spot picked for each, with clothes changed in between; sent to a pair once.
- Drool (6.2b; `7da113da`, `92a60d49`, `e3870ddf`): off the lip and the tongue, in reactive faces, the face window, on the phone, on an actor. With an actor's page open, picked in the general settings and in the face window: on your own copy, and yours is set; picked on the actor's page: the actor's. The plugin turned off while picking: the hint is gone.
- Weapons (6.3d; `30f2b7e2`): on back and hip while kissing, crouched, carried and carrying; drawn and put away.
- Walking (6.3e; `c781dc25` to `114fae90`): following a pair, by hand, on a leash, carried; your own key takes over at once, with keys, both mouse buttons, auto-run and a controller; walk and run; jumps after them; a click to walk there; first person; legacy movement off and back; a grab from afar walks you there. The plugin turned off and on in the middle of a jump: none comes after. The game's `/follow` stops when led.
- Copies (6.3h; `42dc8998` to `e6e70543`): an NPC led off, far away, let go of near and far; through a teleport by the hand; into the water and out; as a balloon let go of; a pair's copy, with a change of clothes, an emote and heels; its name plate, circle and arrow; Penumbra off and on with a copy out. Turned off and unloaded with one out: the real one shows where it stands.
- The toybox (6.4l, 6.4m; `2a0ea44b` to `64ca430d`): each toy in either hand and one in both; in a body, on a shaft, the wand on a spot; on you, a pair, an NPC, an actor. The sleeve on a very short shaft. The handles dragged, the look and the motion changed, the key to stop. A pair's yes, no and always. The plugin turned off with one in the hand: it is gone.
- Hands with a prop (6.4i; `4788d9c7` to `688404aa`, `85f49b1c`): each kind held, moved and turned by its handles, left, right and both; a glass passed from hand to hand; leaning, throwing and the phone while something is held; a sip or a puff out of somebody else's hand.
- **What female Hrothgar and Roegadyn hold** (`d884e42d`): it stays for some minutes, standing, sitting and dancing, also through a change of clothes. If it drops, the line "another body" in the log has what was measured before and after.
- What is done with a prop (6.4j; `1ec0670d` to `007e34f8`): lit with a lighter and with a match, cut and lit, out of a pack, the automatic puff, a drink made in the hand and on the bar, a sip at the bar with the hand left on the glass, a crisp after another. The phone up in the middle of each. **Stop All** puts it all away.
- What is in your hand (U9; `8ca1c5bc`, `2a524a3b`), with a pair on 0.1.1933 and one on this build, **Pairs can light and pour for me** off: held out and taken; held out, called off and taken in that moment; not held out. It is in one hand only, the same on both screens, also after it is put down, and neither count climbs. The same with the switch on.
- Carrying (6.6b, 6.6c; `6d1e239f` to `39a546c3`): each way, you a pair, a pair you, you an NPC; four at once; somebody carried who carries somebody; dragged by the tail; the next way, the sliders, the list; a yes once, always and no, also for the 18+ way. A kiss while carried. An NPC carried whose copy takes over or goes. Between actors in GPose, and into GPose and out while carrying. A phone or a prop in a carrying hand. Turned off and unloaded in the middle: both stand, weapons are shown.
- **Every yes and no** (5.4, U12; `b71c3820`, `66290240` to `2e863cd4`, `238bee24` to `51f57b61`), with a pair on this build and one on 0.1.1933:
  - Hands, leash, balloon, carry, dragged by the tail, kiss, undressing, DPS, a toy, the toy remote, a fight, a partner animation: asked once each, with yes once, always and no. After no it is off on both screens. After "once" and an end it asks again.
  - **A permission taken back in the middle of it:** while carried, on a leash, in a DPS. It ends, on both screens.
  - A plain leash and an 18+ one from the same pair, on both hands: yes to the plain one only. The pair's screen shows the same on this build; on 0.1.1933 it shows both.
  - "Always" to an 18+ leash: the tick shows in the permissions, in the cog's menu and in the summary. Off again: it asks.
  - **A DPS by hand, agreed to once, on both screens:** the hand stays and strokes. Their other hand elsewhere, toys and milking are still asked about or refused.
  - Two questions at once, from one pair and from two: one after the other.
  - A pair's connection lost for some seconds with a "once" going: leash and carry go on. The same code with another character: everything is asked again.
  - **Stop All** with a yes given and not used yet: asked again after it. Ticks stay.
- A pair's state in parts (5.3; `f1c183c1` to `3066a12c`): all that a pair shows at once, hands, leash, phone, props, toys, liquids, a sign, a face; out of sight and back. A swap of places along a chain of three, also with a copy in it.
- The ways of holding hands (6.7c; `95de22bc` to `e4fa4dde`, `7cad7154`): `/slappy cpose` through all of them with a pair, each picking in turn: the same on both screens. In GPose with two actors, picked in the one row and then in the other: the last pick shows.
- Partner animations (6.1e; `9be242b2` to `71176713`): invited, agreed, refused, taken back, timed and lined up by the other plugin, both ways. The connection lost right after a no: the pair hears it.
- The timings (6.1c; `a298c061`): `/slappy perf`, the window, a guided run and one by hand; the report beside one of the build before, in the same scene.
- The server's link and the pairs' lists (7.2c, 7.3g; `e000e173` to `b58762b5`): connect, disconnect, another character. A pair added by code and an auto pair: paused, muted, a permission taken back while you hold hands (the hand goes on both screens), removed, a changed code. Every one of the pairs' windows opened once.
- Shortcuts (7.3a; `0734e535` to `5f812799`): each of the 24 set, cleared and used. Held while you type and let go afterwards. Not while the chat is open.
- The Honorific page (7.3m; `388d2fc4`, `cfd2e760`): with Honorific and without it.
- Liquids that stay, with a pair (6.2h; `4226794b` to `f93665f2`): the same on both screens, also after the other connected again, and after cleaning.
- Fights (6.1g; `bc87d824` to `db71428e`): with an actor of yours and with a pair. Invited, refused, hit, blocked, down, up again, left and joined again.
- The toy remote (6.1j; `72c5ea99`, `8a16ea68`): with a pair, both ways: asked, refused, the patterns, your own item as the toy, the phone put away.
- Kissing (6.6f; `67affc4d` to `d495e6ea`): the button, the key and a timed kiss; with somebody taller, smaller, kneeling, and standing up during it; two actors in GPose; a pair's kiss on your screen.
- Hugging and mouths (6.6g; `fb4d383d`, `d285d138`): a hug asked for, taken and let go, with an actor and a pair. Bobbing, licking and rimming, alone and in a sequence, into GPose and out.
- Props with a pair (6.4k, t, u, v; `f65739ed` to `13dcd75d`): handed over, lit, poured, fed, thrown and caught, refused, taken back; the owner leaves in the middle. A purse, a book, dumbbells and a pistol held; everything worn. Dyes.
- DPS (6.5n; `2da12a1a` to `633dd928`): started, asked for, refused, switched and stopped, by both sides, with an actor, a pair and in GPose; the paces two share.
- Shafts (6.5l; `3a904b3f` to `07002b6e`): soft and hard, tapped, in a cage, with spacing on and off. **A stroking hand on a soft, swinging shaft must not lag behind it or wobble** (`891992ef`). A hand on one whose bones Customize+ moves one by one.
- Climaxes (6.5p, 6.7g; `7e117066` to `087b4bb0`): by the big heart, the small button, the commands; yours, a pair's, both together, on your own; an actor's in GPose; the sequence to its end, cancelled, its partner changed or gone in the middle: nobody stays paused or too fast.
- Breasts (6.5m; `8e844d13` to `55184ace`): between them with the Cum button, yours and a pair's; Grab Tits on yourself, your copy and a pair, each of its ways of moving, the heart, let go, out of reach; the milk key alone and while you hold them; nipple clamps by the toy remote; your crouch while somebody's shaft is between them.
- Grabbing (4.6; `8bb65382` to `07d4aad2`): each circle with either button, a group, sliding, walking into reach, a button let go outside a window, the phone taking a hand meanwhile, one hand slid while the other holds; every kind of handle dragged (sign, toy, prop, foot, elbow), also an actor's; slaps close together; the preview near and far, after a change of the window's size.
- A hand round a shaft (A15b; `cf2fbf0f` to `f989e756`): soft and hard, over and under, a stroke, the other goes away or changes clothes during it, a pair's.
- Springs (6.5k; `021dd4c6` to `9dfbd9f1`): pull and let go, one and a group; an ear, a tail, a lock of hair by mouse and by hand; a slap that waited, on hair; Stop All during a grab.
- Leaning (L16, L17; `cf4c3ff5` to `25a1d961`): table, both hands, wall, turning your back, kneeling at one and getting up, a foot placed by hand; drunk, on caffeine, seated; the ghost against where you end up.
- Holding hands (6.9b, 6.3j, 7.3h; `4dbb256e` to `ce76a2b8`): by key, by command, swapped sides, walking after somebody and being led, the window; dragging by the tail, begun with the mouse on the tail and let go by a click; walking over to a grab out of reach.
- A sign's hands (6.8e): dragged, turned, pushed with the wheel, Ctrl on a two-handed sign, the same on somebody in your shot, still there after the phone was put away.
- A hand's DPS (6.5o): the shaft bobs with the hand and is free afterwards; left drag moves the handle, right drag turns it.
- Actors and GPose (6.7d, 6.7e; `70db2660` to `2e1c12f0`): in and out with a hand held, an elbow swung, a tail dragged, a kiss, a leash, a balloon; an actor's hands with another one chosen or sent away in the middle; a pose export opened in Brio.
- The leash by mouse and undressing (6.3m, 6.1i): clip, clamp and minion spots with Ctrl held (and the frame time), walking off before you get there, the zoom afterwards; undress key, a pair asking, dressing again.
- Kissing (L12, L13; `8be528cf` to `28a34a6e`, `0a32f752`): two of different heights, one kneeling; an upright kneel on an idle with uneven hips; a lick and then the wheel.
- Grab fixes (`91f86082` to `31e70874`): an actor with hands off pulls and lets go; the right button held, then a left drag; one hand slid along a wall while the other arm's elbow is taken.
- Skins (M9 to M16; `e731d48b` to `4b3df3e5`): a hand, a leash and the ghost on somebody who changes clothes or is redrawn, once, twice quickly, and back again; the same on a copy in GPose and on somebody in a temporary collection; a mod's option changed in Penumbra meanwhile. The body view with measurements off.
- Touch points: hand, clip, clamp and minion spots saved before this build, on Miqo'te, Au Ra, Viera and Lalafell; a hand held with a pair on an older version, looked at on both screens.
- Undressing in part: a piece off and on again; a redraw while it asks (nothing comes off, the chat says so); with a temporary collection.
- A shaft: grip at ordinary widths, one hidden by a mod. A minion called, changed and called again while leashed.
- Hands (6.9a; `44d24d9d` to `6c6ec2e4`): lock and mirror by key and by the status bar, into GPose and back with the lock on; the lock key pressed and held in combat; a locked hand that slaps goes back; a grab let go of out of reach and taken again; holding hands in a kiss; the ghost lands where the click does; free hands resting in a DPS.
- **Squatting and kneeling on APE** (L9c to L11; `9e9e95a7` to `06e1df3a`), against the build before: hips are 2 to 7 cm from where they were, knees wider apart upright on them. By the wheel up and down, slowly and all at once; to a kiss, a lick, a low grab; from one into the other; a kiss while kneeling to a hold (you stay down); a lick for a minute (no standing up in between); a hand dragged slowly away; run off out of a kneel, and turn the wheel while you do; the plugin turned off while you kneel (you get up, no snap); the game's animation paused; into GPose and out while down. Two of different height kissing: the mouths meet. No foot slides, no knee snaps.
- **Cum out of a soft shaft** (`99fbfc04`): still, swinging, and made longer in Customize+; tip measured and tip clicked. It starts at the tip, not beside it or between the thighs.
- The timeline recorder and the captures (6.1k; `eae218e9`, `fb8b7be4`): recorded, paused, moved along, partner put there, stopped; a face captured.
- All liquids once (6.2i; `8e5bff79`), and the plugin unloaded while one flies.
- The DPS windows (6.5q; `d6267589`, `506c31e4`): each opened, a spot set by click, a preset saved, loaded and deleted, the body made see-through and given back, the drawn body turned.
- Notes (7.3f; `b4690238`, `08e83f59`): hands locked and mirrored, each way of showing it, clicked in the info bar; the count of pairs near.
- Leading (6.3i; `f0222efa` to `5d3c46b1`): an NPC and a pair by either hand, face to face, by the tail, two on leashes; standing, walking, running, turning, upstairs, jumping, swimming; a pair stuck behind a wall; mounting; two others seen walking hand in hand; let go of, and nobody left standing beside where they are.
- Leashes and balloons (6.3k; `3ad82ee0` to `383ca8fd`): clipped on by hand, by command and by window, carried, put away, yanked, taken off; two on one, one with several; a balloon; pets; GPose's leashes edited; distant ropes that come back into range; the same seen by a pair.
- Ropes (6.3l; `cdce4cfe`, `3f548819`): each type hanging, taut, on the ground, over a shoulder; carried; cuffs in front and behind; a leash in the hand that holds the phone; the frame's time with three moving leashes.
- Signs (6.8d; `1126f9df` to `f03ad5b1`): each group once on yourself, a pair and an actor; two-handed ones; at the cheek and the chin; at the phone, and one's place there edited; pointing; one ended by another, by a hold, by carrying, by a leash, by the phone; one shared by two.
- Placed arms round bodies (`c1f8161e` to `83d8e798`): grips from the side, the top and underneath; ears, tails, hair; holding hands and by the neck; a hand on your own belly and thigh; phone and selfie stick; each live, as a ghost and in GPose. No arm through a body, no hop as it chooses another way, the ghost as the click then does. Compare with `ChooseLooseGrip` and `ChooseGripTurn` set to false.
- **What came with 0.1.1933** (`cdcb813`, `0f41bd2`, `e700a23`). None of it was looked at on this build. The log after each:
  - **First: load, unload, load again,** also with a glass in the air at that moment: no error, nothing of ours left in the world.
  - A glass and a bottle thrown, left and right hand, on foot and sitting: the arm swings and lets go where the hand is, and the elbow doesn't jump. At a wall, off a table, kicked: it breaks or lies, nothing floats.
  - Your clothes changed, or a redraw, with something in the air: it flies on. **Props with weight** turned off with something in the air: it lies on the floor.
  - A book or tomestone emote beside a full bar: the emote's own thing is in the hand, not one of ours.
  - `rp props: pose` with 8 props out, beside the build before.
  - A cigarette flicked away, one burning down; ball, hoop and darts; crisps, a burger, ice cream: flight, points, bites, crumbs, sound.
  - Dumbbell, fan, towel, soap bubbles, pistol, a tray on the palm: held as a hand holds them, the wrist not bent, the tray level.
  - Coffee until jittery. Drinking until passed out, standing up by the bubble, turned off while out: on the floor and not in it, and nothing is refused afterwards.
  - The preview, a hand on a table's edge, the window resized, GPose, a cutscene; the sound device switched with a loop going.
  - Honorific: the title on, off, unloaded. Your own title is back.
  - With a pair on 0.1.1933: hand over, take, light, pour, feed, catch; a throw at them; both new kinds of question, two at once; passed out and woken. With one on 0.1.1885: nothing breaks, new props just aren't there for them.
  - A full venue, a zone change and a logout with things in the hands and in the air.
  - By ear: the plugin's sounds after a few drinks.
- A held hand kept through GPose (`793e3ce`): with a pair, with a kiss, and with the hand lock on.
- Walking with a pair tried again after an error (`102aab8`). Following, on a leash, carried: as before, and no line about walking under sync in the settings.
- The six steps of `9f80e9f`: `gpose`, `hold pose`, `hold hands window`, `parked hands`, `slap back`, `late hands`. `/slappy step fail gpose 5` while following a pair: the walking goes on.
- The first save and the first phone (`f3fb6c8`, `2f16f9b`) after a start of the **game** with the plugin on. After a reload both are gone: section 8.
- The first look put on an actor (`3d3457c`, `1d188cc`): its times were read on `7a50d83` ([performance.md, 2.3](performance.md#23-single-hitches-seen)), the look wasn't judged. Logging on, after a fresh start of the **game**; a reload may not show it. A clone of you, then a second actor. Note any `[hitch] 'actors kept'`, and the times at the end of `[actor] N files of the look given to Penumbra` (`collection`, `mod`, `given to it`) and `[actor] Glamourer answered` (`its look`), each with its compiling. A call that is slow without compiling is what is left to explain. If they don't add up to the hitch, look at Customize+, which isn't timed. The look is on as before: mods, clothes, body, sizes. No `[warm] the calls to other plugins left for later`.
- The phone out against a wall: the camera goes through it, and not any more once it is put away. The same with Cammy's own switch on.
- The sound device looked for again (`a635051`). Change it in Windows, and for the game alone: ours goes along.

### Never checked at all

| Area | What |
|---|---|
| A pair on 0.1.1885 | Refuse, allow, let go, leash, "always" after a code was changed, a state that is too long, whose climax it is |
| A pair on 0.1.1933 | The same, and all that is shared between two |
| A pair on the same build | The same, and the measured hand on skin |
| Moving about | Zone change, teleport, logout, another character, with props, toys, a leash and actors out |
| Others | Players passing by, NPCs, minions, mounts, a crowd |
| Somebody leaves | While held, leashed, licked, hovered over, or with fluid on them |
| The game ended hard | The crash line, the notice that drawing is off, "Try again", settings whole |
| Screen | Fullscreen, alt-tab, another overlay, upscaling |
| Hands on things | Tables, high rails, held things |
| Other plugins | Brio's copies, Customize+ shafts, sync plugins putting on looks |
| Two at once | Two game clients with one settings folder |
| Sound | The output unplugged and plugged in |
| Movement | Legacy movement: following, carrying, phone, fight, logout in between |
| Fights | The invitation, and when your keys are taken |
| Liquids and undressing | Every kind, and clothes coming back in layers |
| The arm | At 65 cm, over chest, hips and thighs, and every hold that isn't on measured skin |

`Presence.Acts` stays off until who is gone has been watched in a zone change and among other people. See [architecture.md, section 10](architecture.md#10-switched-off-presenceacts).

### An order that finds the worst first

1. Load, unload, reload. Props, toy and leash out and away. The log.
2. Zone change, teleport, logout and login, with everything out. Then somebody leaving while held.
3. End the game hard with a preview showing; start it.
4. A pair on 0.1.1885: every refusal and letting go.
5. The arm and hands by eye.
6. The rest.

## 10. What only a person can judge

- **The arm and hand on every kind of hold**, live, as a preview, in GPose and on a pair's side: grips ("The top", "Underneath"), fingering, breasts, butt, ears, tail, hair, holding hands, slap, pat, kiss, behind your own back. Other races and body shapes too.
- Whether an arm goes through a body where no skin is measured: in GPose, and for grips.
- The palm at the wrist's limit, and the elbow against a table's edge or a high rail.
- A leaning hand while its elbow is dragged.
- Whether the preview shows what the click then does.
- Colours, swing, smoke, liquids, faces.
- Sounds: loudness, timing, voices.
- Whether smoke, pours and ghosts lie under the game's windows as they should, also with upscaling (#108).
- **Intimate features as a whole.** None of them was part of the scripted checks.
- Whether a text in the settings is understood.
