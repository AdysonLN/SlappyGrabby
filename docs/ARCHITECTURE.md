# The architecture of Slappy & Grabby

Start here, whether you are a person or a coding agent. This page says how the plugin is cut, where new code goes and which rules hold. The pages it points to say how each part works. All of them describe the code as it is now. What the plugin was before, and why each step was taken, is in [docs/refactor](refactor/README.md).

The plugin began as one class of some 320 files and 2,900 fields. Any part could change any other, one error stopped everything, and three arm solvers ran side by side. Today `Plugin` only makes the parts and connects them. **The rules below exist to keep it that way**, and most of them are checked by `tests/Structure`.

## The idea

```mermaid
flowchart TD
  P["6 Plugin: makes and connects, does nothing itself"] --> E
  E["5 Edges: windows, commands, keys, pairs, IPC"] --> F
  F["4 Features: hands, props, phone, leash, DPS, fights, ..."] --> B
  B["3 Body: arms, skeletons, skins, camera, drawing, sound"] --> S
  S["2 Scene: who is with whom in this frame"] --> A
  A["1 Base: frame steps, hooks, background work, settings, logs, presence"]
  F -->|"what is wanted"| APE["APE (its own repository): how joints get there"]
  B --> APE
```

Five ideas carry everything:

1. **One owner for each thing.** Hooks, threads, characters of ours, sounds, skins, settings, the frame's facts and the camera each have one class that may touch them. Everybody else asks it.
2. **A class names only its own layer and lower ones.** What it needs from above is handed to it as a function when it is made.
3. **A frame is a list of named steps.** One step's error stays that step's error.
4. **The plugin says what is wanted, APE says how the joints get there.** No solver for a body is in the plugin.
5. **What others depend on never changes:** saved settings, the words pairs send each other, IPC.

## The layers

| Layer | What is in it | Examples |
|---|---|---|
| 1 Base | What knows nothing of characters' bodies or of features | `FrameSteps`, `GameHooks`, `Background`, `Presence`, `SettingsStore`, `CrashNote`, `Logging` |
| 2 Scene | Facts of the frame, published whole | `Scene`, `DpsLinks` |
| 3 Body | Bones, skins, arms, camera, drawing in the picture, sound | `Skeletons`, `SkinLibrary`, `Arms`, `GameCamera`, `Overlay`, `SoundEngine` |
| 4 Features | What a player would call a feature | `Holds`, `HandPoser`, `PropHands`, `PhonePoser`, `Climaxes`, `Fight` |
| 5 Edges | Where people and other programs come in | the windows, `SlashCommands`, `Consents`, `ServerLink`, `Ipc` |
| 6 | The wiring | `Plugin`, in `Plugin.cs`, `Frame.cs`, `StateTable.cs` and `Unload.cs` |

`tests/Structure/layers.txt` names the layer of each class. There is no container, no event bus, and no interface with a single user.

## The pages

| Page | Read it before you change |
|---|---|
| [core.md](architecture/core.md) | how the plugin is made, the frame, hooks, threads, characters that come and go, drawing, sound, settings, logs |
| [body.md](architecture/body.md) | anything that moves a body: arms, hands, fingers, backs, legs, heads, leaning, kissing; and what APE has |
| [people.md](architecture/people.md) | grabbing, slaps, fights, leash, carrying, signs, faces, statuses, actors of your own |
| [props-and-phone.md](architecture/props-and-phone.md) | props, drinks, throwing, being drunk, the phone and its camera |
| [dps.md](architecture/dps.md) | DPS, fluids, voices, toys |
| [pairs.md](architecture/pairs.md) | what pairs send and are told, consent, other plugins |
| [windows.md](architecture/windows.md) | windows, settings pages, the Quick Bar, commands, keys, the 18+ switch |
| [classes.md](architecture/classes.md) | **Look here first for a class.** Every one with its layer, its file and a sentence on what it is for. Written by a tool |
| `Ape/docs/` | the solvers themselves |

Each page ends with, or has in its sections, a "How to add ..." for what is most often added.

| Question | Answered in |
|---|---|
| How are the suites run, and what does each hold? | [refactor/testing.md](refactor/testing.md) |
| Why is it like this? What was turned down? | [refactor/decisions.md](refactor/decisions.md) |
| What bugs are known? | [refactor/fixes.md](refactor/fixes.md#known-bugs-and-limits-still-open) |
| My branch is from before the refactor. What now? | [refactor/porting.md](refactor/porting.md): carry it over by hand, never merge or rebase it |

## A frame

The game calls three times a frame, and `Frames` runs the lists `Frame.cs` writes down:

```mermaid
flowchart LR
  T["Tick<br/>before the game's update"] --> B["Bones<br/>everything that poses"] --> G["the game, Customize+"] --> D["Drawn<br/>reads bones as drawn, deletes objects"] --> U["UiFirst, UiOn, UiLast<br/>input, decisions, windows"]
```

**Decide in `UiOn`, pose in `Bones`, read what is drawn in `Drawn`.** The order in a list says who depends on whom. It is written down in `tests/FrameSteps/order.txt`, with the reasons as comments in `Frame.cs`. More: [core.md, The frame](architecture/core.md#the-frame).

## Where does my code go?

1. **Does it work out how a body reaches, bends, turns, looks or stands?** Then it goes into APE, with a test there, and the plugin asks for it ([body.md](architecture/body.md#a-sum-that-ape-has-not-got)). APE knows nothing of this plugin's features.
2. **Does an owner already do it?** Look in [classes.md](architecture/classes.md). A second hook, thread, skin reader, arm placer or settings writer beside the owner is always wrong.
3. **Does it belong to a class that is there?** Only if it uses that class's own fields. Working on the same subject is no reason.
4. **Otherwise it is a new class** in a file of its name, with private fields, a one-sentence `<summary>`, and a line in `tests/Structure/layers.txt` under the lowest layer that has all it names. It is handed what it needs in its constructor and made in `Plugin.cs`.
5. **What it does per frame** is one named step in `Frame.cs`. **What has to end** is one row in `Unload.cs`. **What pairs should see** is one writer and one reader in `StateTable.cs`.

If the change needs many functions handed in, a class of a higher layer, or fields of three other classes, the cut is wrong. Think again about which class should own the thing, before you write it.

## The rules

This is the one list of rules. "Held by" names the suite that fails. "Review" means that no suite notices, so it has to be looked at.

### Structure

| # | Rule | Held by |
|---|---|---|
| 1 | `Plugin` gets no field for a feature's state, no method that does something, and no fifth file. No class takes `Plugin` | `Structure` |
| 2 | A class names only its own layer and lower ones. Of two features only one names the other | `Structure` |
| 3 | A class does one thing and says what in its `<summary>`. One class a file, 500 lines, 30 fields and 40 methods at most | `Structure` |
| 4 | Fields are private. Others ask by methods and properties, and a getter changes nothing | `Structure` counts open fields; the getter: review |
| 5 | Nothing that is there is written a second time: maths is in `PlainMath`, lists that are filled anew in `Spare`, retries in `Retry`, waiting files in `FilesAhead` | Review |
| 6 | No code for a need that isn't there yet: no option nobody asked for, no interface with one user | Review |
| 7 | A comment that explains a crash or an odd choice moves with its code | Review |

### Bodies

| # | Rule | Held by |
|---|---|---|
| 8 | Solvers are in APE, only there. No second one to fill a gap, and nothing left in the plugin "for now" | `Structure` (`solvers.txt`) |
| 9 | Two features never pose one bone without knowing of each other. Each says what it wants and one place poses it | Review |
| 10 | Bones are written in `Bones`, from the pose the game had (`Skeletons.StartOf`), and each write is recorded | `Skeleton` in part, review |
| 11 | What is known about a skeleton is a field of `Rig`, not a map by its address | `Structure` |
| 12 | Only `SkinKeeper` says how long a skin is kept | `SkinKeeper`, `Structure` in part |
| 13 | A fact of `Scene` has one maker and is published whole. Nobody keeps it past the frame | `Scene` in part, review |

### Not crashing the game

| # | Rule | Held by |
|---|---|---|
| 14 | Hooks only by `GameHooks`, threads only by `Background`, characters and loose models only by `OwnObjects`, the graphics host only by `Overlay` | `Structure`, `OverlayGate` |
| 15 | No exception leaves a detour. The game's own function runs exactly once, outside our guard | `FrameSteps`, `OverlayGate`, `Hooks` |
| 16 | A stored address may be nobody's. It is read through the getters (`Pose`, `Root`, `ObjectAt`) or after `Presence.Has`. What is kept by address is made with `ByAddress` | `Structure` (`byaddress.txt`), `Presence`, `Gone` |
| 17 | No game memory off the game's thread. Background work gets copies, and unloading may stop it at any time | Review |
| 18 | Nothing of the game's is destroyed at once, except on unload | `OwnObjects`, review |
| 19 | Work per frame is a named step, what has to end is a row in `Stops`, both in their order | `FrameSteps`, `StopAll` |
| 20 | A frame makes no garbage and waits for nothing: no file, no thread, no lock that somebody holds for long | `Garbage`, review |
| 21 | An error never changes a setting and never switches something off for good: `Retry` | `OverlayGate`, `Hooks`, review |

### Others depend on it

| # | Rule | Held by |
|---|---|---|
| 22 | Saved settings and saved type names (namespace, class, nesting) stay. Add, never rename, retype or reuse | `Contracts` |
| 23 | Words pairs send keep their meaning and number format. New ones may come. A word that is missing means "no" or "off". Lists sent by number grow only at the end | `Contracts` |
| 24 | What arrives from a pair is a stranger's: every number clamped, every list limited, and `Consents` asked | `Contracts`, `SyncMessages` in part, review |
| 25 | IPC names, types and answers stay | `Contracts` |
| 26 | A log line may be sent to strangers: no name, code, path or typed text in it, unless marked so that it is hidden | `SupportLog` in part, review |
| 27 | Everything 18+ asks `AdultOptions` before it is shown | `AdultOptions` |

### Ways of working

| # | Rule | Held by |
|---|---|---|
| 28 | A move and a change are never one commit | `Structure -- moved` shows it |
| 29 | A limit is not raised to make a suite pass. If there is no other way, a commit says `Raises: <what>, because <why>` | `Structure -- since`, in the pull request's checks |
| 30 | What a suite compares with (`tests/*/*.txt`, `numbers.bin`, `tests/Contracts/reference`) is not written anew to make it pass | `Structure -- since` for the references, review |
| 31 | The page that describes a thing changes in the same pull request as the thing | `Structure`: a page can't name what isn't there. Review for the rest |

## How the checks work

```
dotnet run --project tests/Structure -- plain     the structure, half a minute, needs no build
tests\run.ps1 -Quick                              a build, the structure, and what others depend on
tests\run.ps1                                     everything, before a pull request
git config core.hooksPath tests/githooks          runs the first one before each commit that needs it
```

`Structure` reads the source as text. It compares it with lists in `tests/Structure` of what is still beyond a rule from earlier: `limits.txt` (numbers), `shape.txt` (files and classes that are too big), `solvers.txt`, `byaddress.txt`. **These lists only get shorter.** An old file on one of them is no example to follow. When something fell, `-- lower` writes it down.

A failure says what to do instead. GitHub runs the same checks for every pull request and compares the lists with those on `main`.

## What isn't as it should be yet

So that nobody takes it for a model:

- Some classes are too big or spread over many files, `PropScene` and `HandPoser` first (`shape.txt`). Split them by which fields the methods share.
- A few pairs of features still know each other, and some classes name a higher layer (`-- report <class>` shows them).
- Files whose names begin with `Rp` are props. Nobody has renamed them.
- `Presence.Acts` is off, so what is kept by address stays until logout ([refactor/architecture.md, 10](refactor/architecture.md#10-switched-off-presenceacts)). Don't rely on `Presence.Gone`.
