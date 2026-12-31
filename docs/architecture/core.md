# The core: what every feature stands on

This page describes the parts that no feature owns and every feature uses: how the plugin is made, how a frame runs, how things end, who is in the world, hooks, background work, our own objects, drawing in the game's picture, skins, scene facts, sound, settings, logs and measurements. The overview and the layers are in [ARCHITECTURE.md](../ARCHITECTURE.md). Arms, hands and legs are in [body.md](body.md), props and the phone in [props-and-phone.md](props-and-phone.md), leash, looks, fights and what else is done to people in [people.md](people.md), DPS in [dps.md](dps.md), pairs in [pairs.md](pairs.md) and windows in [windows.md](windows.md).

All source files named here are in `source/`, all suites in `tests/`. Run a suite with `dotnet run --project tests/<Suite>` after a Debug build, or build and run together with `tests\run.ps1 <Suite>`.

```mermaid
flowchart TD
    Plugin["Plugin: makes and connects"] --> Frames
    Plugin --> Endings
    Game["the game and Dalamud"] -->|"tick, bone update, windows"| Frames
    Frames --> Steps["FrameSteps: eight lists"]
    Steps --> Features["features"]
    Endings --> Features
    Features --> World["Presence, Skeletons, Scene"]
    Features --> Guards["GameHooks, Background, OwnObjects"]
    Features --> Out["Overlay, SoundEngine"]
    Features --> Store["SettingsStore, Logging"]
    Steps -.->|"what is running"| CrashNote
```

## How the plugin is made

`Plugin.cs` is the only place where the parts are put together. It holds a field for each part, the constructor that makes them, and a few small `Make…` methods for parts whose arguments are long. It contains no behaviour. `Plugin` is a partial class of four files:

| File | What it holds |
| --- | --- |
| `Plugin.cs` | Fields, constructor, listeners |
| `Frame.cs` | `MakeFrameLists`: what runs in a frame, in order |
| `StateTable.cs` | `MakeStateOut`, `MakeStateIn`: which class writes and reads each word of a state ([pairs.md](pairs.md)) |
| `Unload.cs` | `Dispose` and `Stops`: what ends, in order |

### The order in the constructor

A part can only be handed to parts made after it, so the constructor goes from the bottom to the top:

1. Dalamud's services (`Services`), then the settings and who counts as a pair.
2. Keys, `Scene`, holds, consents, names, faces, kisses.
3. The frame's own machinery: `RenderOrder`, sound, `OwnObjects`, stand-ins, `Overlay`, `WarmUp`, `FrameWatch`, `Frames`.
4. The features, from what is under the mouse to toys, props and climaxes.
5. What was kept from last time: the support log's session, known codes, counts, `Migrations`.
6. Windows, commands, IPC, what pairs are told.
7. The parts that serve one step of the frame and need several features at once, such as `ArmsAhead`, `CrouchFrame`, `KissFrame`, `ToysFrame` and `FrameStart`; then `SlashCommands` and `Endings`.
8. The listeners: Dalamud's events, hooks, IPC gates. The very last line is `frames.Start(MakeFrameLists(…))`.

Listeners come last because a listener can be called the moment it is added. Nothing may be called on a plugin that is half made. `CrashNote.Start` comes before the first hook, so that a crash in a hook is already noted.

### How parts are handed over

- A class takes what it uses in its primary constructor. **Never pass `Plugin` to a class**, because it would then depend on everything and could not be tested or moved.
- A part that is made later is handed over as a function, usually `() => part!`, or as a `Lazy<…>`. Never call such a function in a constructor: it has no value yet.
- Several functions that belong together are one record, for example `Consents.Participants`, `Leading.People` or `LooseModels.Looks`.
- **Never add a field to `Plugin` for a feature's state.** `Plugin` keeps the parts; a part keeps its state.
- `Globals.cs` imports the members of a few static classes everywhere: `Services`, `Logging`, `ChatLines`, `PresenceGame`, `Skeletons`, `SkinLibrary`, `MeasuredBodies`, `FrameTime` and others. That is why code says `Objects.LocalPlayer`, `Say(…)` or `RequestSkin(…)` without a class in front. Look there first when a name seems to come from nowhere.

A class may name only classes of its own layer or of a lower one. `tests/Structure/layers.txt` lists every class with its layer, and the suite Structure holds it.

Two nested types stay public in `Plugin`, `Plugin.LeashSkinLook` and `Plugin.RpKeptMix`. Never move or rename them: their full names are written in saved settings, and a file with an unknown type name loses that part.

### Starting up

`WarmList` reads declared methods and constructors directly. Only property accessors need an IL size check. The metadata scan resolves calls on constructed types and generic method specializations. The log separates scanning from the compilation batch. Setup runs alongside the other workers and its time is included in the batch. Sound and library timings follow separately.

`WarmUp` (`Warm.cs`, `WarmList.cs`) compiles code on low-priority threads, reads game tables and opens short sounds. Tiny property accessors and generated record formatting, cloning and deconstruction methods are left for first use. Each APE point layout uses `Background.BatchWorkers`, one third of the logical processors available to .NET rounded up and capped at four. Startup compilation can keep workers busy for several seconds, so `Background.WarmWorkers` caps that count at two, including the worker that reads the tables.

`WarmList` keeps direct generic calls with value types. When it also scans private collection helpers, it leaves selected bulk copies, set operations and compatibility checks for first use. Lookup, insertion and resize helpers stay in the queue. Generated record comparison operators and boxed equality wait for first use. Typed equality and hashing stay ready. FirstUse checks these choices against the current runtime.

Each warm-up worker pauses for 10 ms after about 10 ms of compilation, between methods. Pauses end 12 seconds after startup for the main batch and 24 seconds after startup for libraries, leaving headroom before the 20 and 30 second readiness timeouts. The frame thread and interactive APE calculations never take these pauses.

The bone hook can run as soon as `WarmUp.CodeReady` opens. The main batch includes the Ape.Game adapter, selected APE poses and the private helpers listed in `WarmList.FrameHelpers` for hand previews, soft physics and props. APE skips the assembly-wide type and generic scans. Surface construction and the first local practice hold compile the remaining solver paths on demand. Other top-level plugin classes defer private instance helpers except virtual methods, special names and compiler callbacks. Windows and command classes also defer private static helpers.

`WarmLibraries` prepares Aftertouch.Render on one worker. Drawing and measuring wait for `WarmUp.LibrariesReady` or its timeout. Short sounds follow on the worker without delaying either gate.

The reason is hitches: a method's first call compiles it, and a few hundred first calls in one frame stop the game visibly. If a first use of yours would hold a frame up and can be done off the game's thread, add it to `WarmUp`. The suite FirstUse checks what a first use costs.

### Other plugins and where you are

`PluginStarts` notes when Penumbra, Glamourer, Customize+ or Honorific has started again. Its questions `PluginStarts.Penumbra()`, `.Glamourer()`, `.Customize()` and `.Honorific()` answer yes only once for each start, so **only one place may ask each of them**; a second asker would take the answer from the first. The suite PluginStarts holds it.

`Whereabouts` answers where the player is: `WorldSteady()` (logged in, not between areas), `InPvPMatch`, `InDuty`, `InCutscene`, `NoFollowHere`. Ask it instead of reading condition flags again.

## The frame

The game calls us at three moments of every frame. `Frames` receives all three and runs the lists that `MakeFrameLists` wrote down.

```mermaid
flowchart LR
    A["Framework.Update"] --> Tick
    B["render hook"] --> Bones --> G["the game's own part"] --> Drawn
    C["UiBuilder.Draw"] --> UiFirst
    UiFirst -->|on| UiOn --> UiLast
    UiFirst -->|off| UiTurnOff --> UiOff --> UiLast
```

| List | When | What belongs in it |
| --- | --- | --- |
| `Tick` | Before the game's own update | What the game must find done when it updates: keys kept from it, loose models, paths asked of Penumbra, saving |
| `Bones` | In the bone update, before the game's own part | Everything that poses a skeleton or draws in the world |
| `Drawn` | In the bone update, after the game's own part | Reading bones as they are drawn, and deleting our objects |
| `UiFirst` | First in the windows' part, on or off | Input of this frame, skins, status lines |
| `UiTurnOff` | Once, as the plugin is turned off | Letting go of everything |
| `UiOff` | Every frame while off | The last seconds of the connection |
| `UiOn` | Every frame while on | Connection, consents, features' decisions, input |
| `UiLast` | Last, on or off | The windows |

The exact order is in `tests/FrameSteps/order.txt`. The code is the source; the suite FrameSteps compares the two, so an order never changes by accident.

### Who may do what, and when

- **Decide in `UiOn`, pose in `Bones`.** A click or a pair's message changes what a feature wants. The bone update then only carries that out.
- **Write bones only in `Bones`.** Earlier, the game's animation writes over them. Later, Customize+ has been and hands, props and liquids have been placed on the old pose.
- **Read "as drawn" values only in or after `Drawn`.** Customize+ changes bones in the game's own part of the render call, after our `Bones`. What it did is visible only from then on.
- **Delete objects only in "deleting objects"**, the last step of `Drawn`. Customize+ would otherwise read a skeleton that is gone.
- **All lists run on the game's thread.** Drawing in the picture runs elsewhere (see [Drawing in the game's picture](#drawing-in-the-games-picture)), and so does everything begun with `Background`.

`Bones` has an order for good reasons. These are the fixed points:

1. Notes of the frame as the game left it: weapons, "hair start".
2. Whole bodies: posed actors, balloons, line-ups, "physics", crouching before the hands, passed-out bodies. A hand must reach for a body where it finally stands.
3. "soft", because a hand on a soft shaft holds it where it hangs; "waiting arms", so that the preview and the hands agree which arms are about to move.
4. "hands", then what hangs on hands: "leash", "phones", "signs".
5. Two-person poses: "fight: pose", "carry: pose", "kiss: pose", "dps: pose".
6. Props and toys, then "belly" and "jiggle", which move flesh the poses have placed.
7. Faces, hair, mouth, holes, and after them the liquids that start there.
8. "held facing", "weapons follow", "loose models unposed", "first person head".
9. Measuring ("fluid spots", "clamp spots", "spots used", "shafts as left"), and "soft spacing off" as the very last step, because everything before must see the same bones.

### The render hook

`RenderOrder` owns the hook on the game's render call. Customize+ hooks the same function. Ours has to run before it, so that Customize+ scales what we posed. `RenderOrder` notices when the order has turned round and puts another hook of ours on top; the step "render order" keeps looking. The main window shows `RenderOrder.Problem` when it cannot be put right.

`Frames.OnRender` calls the game's own function exactly once, whatever happens to our steps, and outside every `try`. An error of the game or of another plugin is not ours to swallow. The hook is never switched off while the plugin is loaded, because objects are deleted inside it.

After the plugin is turned off, `Bones` goes on for a moment, so that whatever knelt or was held gets back up. `Drawn` always runs.

### A step

`FrameSteps` runs each step by itself:

- A step that throws does not keep the others from running. Its cleanup, the optional third argument, runs instead, and it is tried again in the next frame. Give a cleanup when half of the step's work would do harm, such as a face half changed.
- In `Bones`, a step that fails many times in a row rests, first for seconds and then for longer. It always comes back. The main window names resting steps from `FrameLists.Resting`. The other lists never rest a step.
- The same error is logged once every few seconds, not every frame.
- `Acting.Scope` is cleared after an error, because it says on whose behalf a hand is being worked on.
- The step's name goes into the crash note. It is at most 47 bytes and names a feature, **never a character or a path**, because the note may be sent to somebody.

Steps named "trace: …" only do something while a trace is being written to the log.

`FirstRuns` spreads the very first run of the windows' steps over several frames within a time budget. A step may therefore run for the first time a few frames later than the step before it. Never assume in a step that another step has already run once.

### Time

`FrameTime` holds the one clock and the frame's length: `clock`, `lastDt` (capped, for motion) and `lastDtReal` (for measuring). Never measure a frame's length yourself: two different lengths in one frame make two parts of one motion disagree.

`FrameWatch` says in the log when a frame stood still (`[hitch]`, `[freeze]`) and names the longest steps. `/slappy step` lists the steps, and for developers `/slappy step fail <name> [seconds]` makes one throw, which shows how the rest copes.

Suites: FrameSteps (order, isolation, rest, first runs), Garbage (memory allocated by each step).

### How to add a step

1. Write the work as a method on the class that owns it. It takes no address and no frame length; it asks `Scene`, `Presence` and `FrameTime`.
2. Pick the list from the table above, and the place in it from what the step needs done before it.
3. Add `new("name", owner.Method)` in `Frame.cs`, with a third argument if a half-done run needs cleaning up. Write in a comment why it has to be there, if it does.
4. If the step works on several features at once, make a small class for it like `CrouchFrame` instead of a long lambda.
5. Write the new order down with `dotnet run --project tests/FrameSteps -- write`, and look at the difference: it should be one line.
6. Run FrameSteps, and Garbage if the step runs in every frame.

## Ending things

Things end for four reasons, `LeftWhy`: `Unloaded`, `TurnedOff`, `LoggedOut` and `Zone`. The first three go through `Endings.StopAll`, which runs the rows of `Stops` in `Unload.cs` whose reasons include this one. Each row runs in its own `try`, so one that fails does not leave a hook behind in code that is gone.

There is one list for all three, because a part then has one place and says there when it ends. The order is held by `tests/StopAll/order.txt`.

| Reason | Who starts it |
| --- | --- |
| `Unloaded` | `Plugin.Dispose` |
| `TurnedOff` | The step "turn off", through `Endings.TurnOffEverything` |
| `LoggedOut` | Dalamud's logout event, through `Endings.OnLogout` |
| `Zone` | `Presence` itself, through `Presence.Left`; it has no rows |

The order of unloading follows from what still runs meanwhile:

1. Nothing new begins: `WarmUp`, drawing, `GameHooks.Close`, `Background.Close`.
2. Our objects go at once, and the render hook and the picture's hooks are taken off.
3. Every feature lets go; then IPC, listeners and commands are removed.
4. What we changed is given back: camera, faces, movement, held and led people, titles, name plates. Held people come before led ones, because leading works on top of holding.
5. What is remembered is forgotten, and the windows go.
6. Background work is waited for, a few seconds at most.
7. `GameHooks.GiveBackLeft` takes off any hook still there and logs it as an error. The support log and the crash note close last, so that they can tell of everything before.

Unloading runs on the game's thread; the plugin's manifest asks for that with `CanUnloadAsync` set to false. `Frames.OnRender` relies on it: its hook is never removed while it is running.

A part that ends by itself because its step no longer finds a character needs no row for logging out. When in doubt, add the reason: ending twice is harmless.

### Letting go of everything

`LetGoOfAll` is something else than ending. It is what the let-go key, `/slappy stop` and STOP ALL do: everything between you and others ends at once, while the plugin stays on. Whoever has something of yours going on is added in `Plugin.cs` with `letGo.Add(name, action)`, and each runs by itself. Its `Count` is sent to pairs, whose hands on you then let go too ([pairs.md](pairs.md)).

### How to add something that ends

1. Give the owner one method that ends it. It must do no harm when nothing is going on.
2. Add one row to `Stops` in `Unload.cs`, near its kind, with every reason that applies.
3. If the player should be able to stop it with the panic key, add a `letGo.Add` line in `Plugin.cs` too.
4. Write the order down with `dotnet run --project tests/StopAll -- write` and look at the difference.
5. Run StopAll.

## Who is there

The game gives us addresses. A character that leaves is deleted, and the next one may be made at the same address. Reading a stale address closes the game. These classes exist so that nobody has to think about it twice.

### Presence

`Presence` knows who is at which address. In `Presence.cs`, `Occupants` is the list of who is there and `PresenceNotes` what is logged of it. `Presence.Begin` looks through the object table at the start of each of the three moments.

- `Presence.Has(address)` says whether somebody is there. **Never read a stored address without asking it first**, or go through `ObjectAt` (`PresenceGame.cs`), which does and returns null when nobody is there. `ActorAt` gives a position and does not check.
- `Presence.Number(address)` tells two characters at one address apart. Keep the number beside the address when what you keep must not pass to the next one.
- `Presence.Left` tells of a zone change or a logout.
- **Do not rely on `Presence.Gone`.** It exists, and has listeners, but it is only raised while `Presence.Acts` is set, and nothing in the plugin sets it. Ask `Has` instead of waiting to be told.

`PresenceIdents.cs` gives a character's ident, a hash that pairs use instead of a name: `Presence.IdentOf`, `Presence.NameAt`, `Presence.MyIdent`. `PresenceCopies.cs` relates a GPose copy to its original: `Presence.CopyOf`, `Presence.IsCopyOf`, `Presence.OriginalOf`.

### What is kept by address

Make a dictionary keyed by an address with `ByAddress.Map`, `ByAddress.Shared` (for several threads) or `ByAddress.Set`, never with `new`. `Presence` clears all of them on logout and drops the entries of our own bodies when those are let go of. It does not drop them as each person leaves, for the reason above. So:

- Check `Presence.Has` before you use an entry's address.
- Bound the size with `ByAddress.MakeRoom`. It removes the entries of people who have left, never everybody's.

The suite Structure finds dictionaries that go round this. The exceptions, with reasons, are in `tests/Structure/byaddress.txt`. `dotnet run --project tests/Structure -- keyed` lists them all.

### Skeletons

`Skeletons.Of(pose)` returns the `Rig` of a skeleton: its bones by name and everything worked out from them. A `Rig` is found again by a print of the skeleton at rest, not by its address alone, so another skeleton at the same place gets another `Rig`.

- **What a feature works out once per skeleton is a field of `Rig`**, not a dictionary of its own. `Rig` is a partial class; declare the field in the file that uses it. Then it goes when the skeleton goes.
- Lists in a `Rig` are shared. Never change one after it is made.

`SkeletonBodies.cs` finds the body and hands to pose (`BodyFor`, `HandBody`). `SkeletonBones.cs` and `SkeletonMoves.cs` move bones:

- `RotateSubtree` and `MoveSubtree` move a bone with everything under it. They refuse values that are not finite, because one such value in a skeleton makes the whole character disappear or closes the game.
- `Written` remembers for a bone what was written on it and what was there before. The game doesn't pose a frozen body again, so without it an offset would be added to its own result in every frame.
- **After you have posed somebody, call `RecordPre(actor)`, then `Follow(actor)`.** Customize+ changes bones after us. `RecordPre` keeps the bones as we leave them, and `Follow` says that this character is to be compared. `UpdateDelta`, in the windows' part, then measures what became of them, and the next frame's hands allow for it. Without this, a hand misses its place on everybody with a scaled body.
- Who is followed is said anew in every bone update. Steps before "hands" ask `FollowedLast`, since nobody has said it yet.

`FirstTouch` and `Spare` help to avoid work and garbage in a frame: `Spare` lends lists that are given back.

Suites: Presence, Skeleton, Structure, and Gone, which runs features on characters who have left and ends if one of them reads their memory.

## Hooks

`GameHooks` is the only place that makes a hook. Every hook is a `GameHook<T>` with a name.

- `Ready(now, address, detour)` makes it on first use and turns it on. It returns false when it can't be, says why once, and tries again after a while. An address of 0 means that it isn't known yet and is no failure. A function that was not found is looked for again only rarely, because the search goes through the whole program.
- `Settled(now)` says cheaply whether there is anything to do. Ask it first in code that runs every frame.
- `Rest` turns it off for now, `Off` gives it back.
- `Original` is the game's own function. It can be null for a moment, while the hook is being made and another thread is already in the detour.

Rules:

- **No exception may leave a detour**, because it would go through the game's code and close it. Guard our part, and call `Original` exactly once, outside that guard.
- **Every hook has a row in `Stops`.** `GameHooks.GiveBackLeft` is a net, not a plan.
- **Never hook what other overlays hook** (Present, ResizeBuffers). Several tools fighting over these is a well-known way to crash.

Suite: Hooks. Structure checks that no other file makes one.

### How to add a hook

1. In the class that owns the feature, add a `GameHook<T>` field with a name that says what it is on.
2. Call `Ready` from a step of the frame, not from the constructor. Write the detour with its guard.
3. Add the row that calls `Off` to `Stops`, in the block of hooks and listeners.
4. Run StopAll, FrameSteps and Structure.

## Background work

`Background` is the only place that begins work on another thread. It keeps every task while it runs and logs what it throws.

- `Background.Run(name, work)` is for work that may be dropped on unload. A dropped task is cancelled, so ask `IsCompletedSuccessfully` before you read its result.
- `Background.Surely(name, work)` is for what would be missed, such as saving a file. It is done even while unloading and is waited for.
- `Background.Enter` and `Leave` count in small work that is queued very often without making a task each time.

Rules:

- **Never touch game memory or Dalamud's game objects from background work.** Copy what is needed on the game's thread, work on the copy, and hand the result back for a step of the frame to take.
- **Whatever waits for the game's thread waits with `Background.Stopping`.** Unloading runs on the game's thread and waits for the work; without the token each would wait for the other.

Helpers on top of it: `FilesAhead` keeps file work in order (`Later`, `Surely`), `AskedAhead<T>` is an answer asked for before it is needed, and `Retry`, `Retries<T>` and `ReadAgain<T>` say when a failed thing is tried again. Use them instead of a counter of your own. Suites: Background, FilesAhead.

## Our own objects in the world

A prop, a leash or a stand-in is a real object in the game's world that we made. The game limits how many there can be and closes when one is deleted while something still draws it.

```mermaid
flowchart TD
    F["props, leashes, phone, toys, liquids"] --> PM["PropModels"]
    PM -->|"usual"| LM["LooseModels: weapons without an owner"]
    PM -->|"if that cannot be"| SI["StandIns: hidden characters holding it"]
    LM --> OO["OwnObjects"]
    SI --> OO
    OO -->|"deleting objects"| Game["the game's world"]
```

**`OwnObjects`** (`OwnObjects.cs`, `OwnObjectsGame.cs`) makes and deletes everything of ours.

- `Make` gives an `Own`, a handle that knows whether its character is `There`, `Going` or `Gone`. Keep the `Own`, never just the slot number: another character may be in that slot later.
- `LetGo` hides an object at once and deletes it a moment later, in the step "deleting objects". **Never delete an object yourself, and never at once**, because the picture being drawn may still use it. Only unloading deletes at once (`AllGo`), after which no more frames of ours come.
- The game has a fixed number of places for skeletons. `RoomForSkeleton` and `SkeletonsFull` say whether one more may be made. Ask before making one; a full store crashes the game.

**`LooseModels`** shows a model as a weapon without a character. A few weapon ids that nobody uses are lent out, and Penumbra is told which files they stand for. A user calls `LooseWant` to have one and `LooseDrop` to give it back. Whoever wants it shown must place it with `LoosePosed` in every bone update; the step "loose models unposed" hides what nobody placed. So a feature that stops, or throws, leaves nothing standing in the air.

**`StandIns`** are hidden characters of ours that hold a model where it can't be a loose one. `StandIns.Want` asks for one, `Of` returns it once it is really dressed, and the step "stand-ins unheld" hides those nobody's hand holds in this frame (`HeldStandIns`). `StandInLooks` provides the files. `StandInsFrame` makes them anew when Penumbra has started again.

**`PropModels`** (`RpWeapon.cs`) chooses between the two, so a prop does not need to know. If making a loose model fails, stand-ins are used for a while and then it is tried again.

Suites: OwnObjects, PropModels, and Contracts for the files the looks consist of.

### How to add an object of your own

1. Use `PropModels` for something held or lying about. Go to `StandIns` directly only for what needs a character.
2. Ask for it in a step of `UiOn`, place it in a step of `Bones`, and give it back in the owner's ending method.
3. Cope with its not being there yet: files and models take several frames.
4. Add the row to `Stops`, unless `PropModels` already ends it.
5. Run OwnObjects, PropModels and StopAll.

## Drawing in the game's picture

Hand previews, smoke, poured drinks and the drunk screen are drawn into the game's own picture, behind its interface and with its depth. `Overlay` does this from a hook on one Direct3D function, the one that sets render targets.

- Each kind of drawing is an `OverlayLayer`. A feature hands over a finished, unchangeable `IOverlayFrame` with `Overlay.Show` in every frame. One that isn't renewed counts as gone after a fraction of a second, so a feature that stops needs no cleanup to disappear.
- Of the four ghost layers (`Handle`, `Prop`, `Lean`, `Preview`) only the first fresh one is drawn: there is never more than one ghost.
- `Overlay.Follow`, called in the step "handle ghost", keeps up with a picture that was made anew. `FrameOver` and `Resizing` are listeners that release what holds on to the old one. `FrameOver` is added before `Frames.OnDraw`.
- The renderer is `NativeGhostGpu` in `HandPreviewGpu.cs`, and `PictureFrames.cs` holds what layers hand over.
- `Overlay.Ahead`, called in every tick, has the renderer and its parts made as soon as our code is compiled, each on a thread of its own (`OwnThreadJob`). Made at the first firework and in the thread pool, which all plugins share, they could come half a minute late: people heard the first one and never saw it.

The drawing runs on whichever thread the game renders on, inside a call of the game. So **a frame that is handed over must never change afterwards**, and drawing code never reads settings, bones or features.

**`OverlayGate`** decides whether anything may be drawn. Everybody asks through `GhostPicture.GhostHostReady`, which says which kind it is (`PictureFor.Preview`, `Effect` or `Look`). After several failures in a row drawing stays off until the next start, or until "Turn on now" is pressed in Slappy's window or the settings. The player is told why. **It never changes the setting itself**, because an error today says nothing about what the player wants tomorrow.

If the game closed while we were drawing, the crash note says so at the next start (`CrashNote.ClosedDrawing`) and drawing starts turned off.

Suites: OverlayGate, SurfaceLook (looking at what surface is behind a point in the picture).

### How to add a layer

1. Add a value to `OverlayLayer`. Among the ghosts, the order says which one is seen.
2. Write a record that implements `IOverlayFrame` with everything the renderer needs, already worked out.
3. Take it in `Overlay.AtTargets` with `slots.Fresh`, and draw it in `Overlay.Run`.
4. In the feature, ask `GhostPicture.GhostHostReady`, then call `Overlay.Show` in every frame.
5. Run OverlayGate, then look at it in the game: no suite sees the picture.

## The crash note

A crash in native code leaves no .NET error. `CrashNote` therefore keeps a small file mapped into memory with what of ours is running: the phase, the step, work on objects, drawing. Writing to it costs next to nothing, and Windows keeps it when the process dies. Unloading deletes it. If one is found at the next start, the game closed with us in it, and the log and the main window say where.

Beside it, `crash_trace.txt` receives the stack of the few kinds of errors that close games, whoever threw them.

The phase is deliberately not closed when an error leaves `Frames.OnRender`, because the game goes down with it and the note has to say so. Only names of features and functions go into either file. Suite: CrashNote.

## Skins and measured bodies

Hands lie on the skin that is really worn, so the plugin reads the models and textures of characters. That takes far longer than a frame.

```mermaid
flowchart LR
    W["a feature wants a skin"] --> T1["tidy skins: copies what is drawn"]
    T1 --> T2["skin paths: asks Penumbra"]
    T2 --> B["Background: reads files, builds the surface"]
    B --> T3["tidy skins: gives it out"]
    T3 --> E["SkinPrepared"]
```

- `SkinLibrary` (with `SkinReading.cs`, `SkinSurfaces.cs`, `SkinBaseHands.cs`) is the one owner. A feature calls `RequestSkin` in every frame in which it wants one, and `Skin(actor)` returns it or null. **Null is normal**: always have a way without it.
- `SkinKeeper<T>` decides what is read next and what is kept. You and those your hands hold come first. Two are read at once. A skin is kept for a moment after its person has gone or changed, and the oldest unused ones go when memory runs over the limit. A reading that failed rests before it is tried again.
- A finished skin is only given out if the same person still wears the same files. Otherwise it is thrown away and wished for again.
- `SkinNow` is the skin in its current pose, worked out at most once per frame for each side. There are two, one for real hands and one for previews.
- `SkinDropped` tells everyone who kept something of a skin to forget it.

`MeasuredBodies` works out from a skin where its spots are: nipples, navel, lips and so on. `MeasuredFor` returns null until that is known, and features fall back to the usual place on the skeleton. It asks only for bodies a hand can go to (`MeasuredAllowed`).

Reading and measuring themselves are done by the library APE, which is described in [ARCHITECTURE.md](../ARCHITECTURE.md) and [body.md](body.md). **Never read a character's model or measure a body beside it**, because two measures of one body put hands and spots in different places.

Suites: SkinKeeper, SkinSurface.

## Scene: who is with whom in this frame

`Scene` answers questions that cross features: who is kissing whom, who carries whom, who has DPS with whom, which characters are actors of ours. Without it, every feature would ask every other, and answers would depend on the order of steps.

| Fact | Who publishes it |
| --- | --- |
| `Dps` | `UpdateDps`, in `DpsLinks` |
| `Strokes` | `UpdateHandDps` |
| `Kisses` | `UpdateKiss` |
| `Mouths` | `UpdateOral` |
| `Carries` | `UpdateCarry` |
| `Actors` | `PublishActors` |
| `GuestActors` | `PublishGuests` |

- A `Fact<T>` is published whole and never changed after. Readers on other threads always see one frame's list, never half of it.
- **Each fact has exactly one maker.** If a second class seems to need to write one, the rule belongs in the maker.
- **A fact is as old as its maker's last run.** Whoever runs earlier in the frame, and the whole bone update, reads what the last frame's windows part worked out. Somebody in it can have gone since, so ask `Presence.Has` before reading them.
- Never copy a fact into a field of your own. Ask again in the next frame.
- `Scene.Over` empties all of them, on logout and when turned off.

`Stances`, `Posed` and the questions about carry poses (`InCarryPose`, `Carrier`, `CarryMoved`) are asked live, because they change while the bones are posed. Suite: Scene.

## Sound

Sounds come from our own mixer, not from the game's, so that they can be placed, echoed, delayed and faded.

- `Sounds` is what features call: `Play`, `PlayClip`, `PlayOf`. It applies **your** settings of volume and kind to every sound, also to those a pair causes. A pair never decides how loud something is for you.
- `SoundEngine` mixes on its own thread. It follows the audio device the game uses, asks for low delay first and takes the plain way if that is refused. When the device goes away it opens again after a few seconds.
- `SoundClips` and `VoiceTakes` hold the recordings, `SoundReverb` and `SoundFx` the effects.
- `PairSounds` (`PairAudio.cs`) gives each pair a channel. `Allow` says whether a sound from them may play now, `Mute` silences one pair, `Refresh` takes over changed settings. `PairAudioSettings` is saved.

Short sounds are opened by `WarmUp`, because opening one from disk at the first slap would be late. Suite: Sound.

## Settings and files

`Settings` is one plain class with public fields, saved as JSON by Dalamud's configuration. `SettingsStore` decides when.

- **Call `Save()` as often as you like.** It only marks the settings as changed. The step "save settings" writes about a second after the last change, and after ten seconds at the latest while somebody drags a slider.
- Writing goes to a second file first, which then replaces the old one. A crash in the middle leaves the old file whole.
- Fields this version doesn't know are kept in `Settings.Unknown` and written back, so that going back to an older version and forward again loses nothing.
- If the file is there but can't be read, the plugin does not load. Starting with defaults would overwrite it.
- `Migrations` run once in the constructor. Before they change anything, `SettingsStore.KeepCopy` keeps the file as it was.
- **Never rename or remove a saved field or type.** What older versions saved is lost otherwise. The suite Contracts compares with reference lists.
- **An error never changes a setting**, because the player would find something turned off without having done it.

In GPose, `ActorSettings` (`GposeProfiles.cs`) gives posed actors settings of their own. Code that asks about a character uses `Of(actor)` or `StyleOf(actor)` rather than `Settings` directly. `ToSave` makes sure that what was changed only for GPose is not written as yours.

Other files:

| File | Owner | What for |
| --- | --- | --- |
| `sync/<content id>.json` | `PairList` | Pairs and permissions of each character |
| `sync/known_codes.json` | `KnownCodes` | Which code belongs to which character |
| `stats.json` | `CountsFile`, `StatCounts` | Counts for the statistics window |
| `crash_note_<pid>.bin`, `crash_trace.txt` | `CrashNote` | See above |
| The support log | `SupportLog` | See below |

Suites: SettingsStore, Counts, Contracts.

### How to add a migration

1. Add an entry to `Migrations.Named` with a name of its own that says what it does. Names of finished migrations are kept in `Settings.Migrated`. Never use a number: two branches would give the same one to different steps.
2. Write it so that running it twice does no harm. An older version in between can lose the note that it was done.
3. Never change `MigrateByMarks` or `MigrateByVersion`; they are for files that already exist.
4. Run Contracts and SettingsStore.

## Logs

There are two logs with one entrance. `Log` (a `GatedLog`) writes to Dalamud's log and, if it is kept, to the support log, which a player can export and send.

| Call | What for | Support log | Dalamud's log |
| --- | --- | --- | --- |
| `Log.Error` | Something failed | Always | Always |
| `Log.Warning` | Something didn't work and was coped with | Always | With an exception always, else while logging is on |
| `Log.Act`, `Log.Event` | Somebody did something, the plugin did something | Always | While logging is on |
| `Log.Information`, `Log.Debug`, `Log.Trace` | Details | While logging is on | While logging is on |

Logging is on when `LoggingOn` says so; the player switches it.

**The support log contains no names, no chat and no paths.** The type `LogLine<TGate>` enforces this. When a line is put together, a plain text in it is not written as it is. The writer has to say what it is:

- `new OurText(text)`: a text of our own, safe to write, such as a step's name.
- `Names.Who(actor)`, `APair(code)`, `AnActor(…)`: a character, as a number that is the same throughout one session.
- `new Instead(text, sent)`: one text for the local log, another for the support log.

Never wrap something in `OurText` to get it past the check. If it comes from a player, a file or another plugin, it is not ours.

`SupportLog` keeps a few sessions and limits their size and the lines per second. `SupportSessions` begins a new one when another character logs in. `ActionWatch`, fed by `Doings.WatchActions`, writes who began and ended what. `SupportSettings` lists the settings that may be told; anything else is left out. `CommandWords` keeps only the known first word of a command. Suite: SupportLog.

### How to add a log line

1. Take the call from the table. What can happen in every frame is `Log.Trace`, behind `if(LoggingOn)`; never `Log.Event`.
2. Pass an interpolated line, not finished text: `Log.Event("leash", $"{APair(uid)} accepted")`. The line's own words are safe, and what is filled in is checked.
3. Name the area as its neighbours do: the first argument of `Act`, `Event` and `Trace`, in brackets at the start of the others.
4. Run SupportLog.

## Performance

`Perf` measures what our code costs. `perf.Time("name")` measures a block, and the frame's steps are measured by themselves. The numbers are shown in `PerfWindowView`, opened with `/slappy perf`.

`/slappy perf start`, `mark` and `stop` keep a run frame by frame (`PerfRecord.cs`), and `/slappy perf test` leads through a fixed scene. Both write a report without names. Nothing is written to disk while a run goes on, because that would be measured too.

What keeps frames short, as rules:

- **Allocate nothing in a step that runs every frame.** Use `Spare`, kept lists and static lambdas. The suite Garbage measures every step it can run offline. If more is really needed, write it down with `dotnet run --project tests/Garbage -- write`.
- Work out once per frame what several ask for, and keep it in the owner.
- Everything kept has a limit.
- A getter changes nothing. One that does makes the result depend on who asked first.

## The rules in short

| Rule | Because | Held by |
| --- | --- | --- |
| No class takes `Plugin`, and `Plugin` gets no state | Everything would depend on everything | Structure |
| A class names only its own layer and lower ones | Parts can be tested and changed alone | Structure |
| Work per frame is a named step | One error stays one error, and a crash can be placed | FrameSteps |
| What begins has a row in `Stops` | A hook in unloaded code closes the game | StopAll |
| Hooks only in `GameHooks`, threads only in `Background`, objects only in `OwnObjects` | They have to be stopped completely and in order | Hooks, Background, OwnObjects, Structure |
| Stored addresses only after `Presence.Has` | The next character has the same address | Presence, Structure |
| No game memory off the game's thread | It changes while being read | Review only |
| No exception out of a detour | It closes the game | Review only |
| Errors change no setting and switch nothing off for good | The player did not ask for it | OverlayGate, Hooks |
| One owner for skins, scene facts and frame time | Two answers to one question make visible jumps | Scene, SkinKeeper |
| Saved names stay | Older files are lost otherwise | Contracts |
| No names in logs, notes and reports | They are sent to others | SupportLog, CrashNote |
