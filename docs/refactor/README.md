# The refactor of Slappy & Grabby: start here

For contributors who know the plugin as it was, and for their coding agents. **How the plugin is built now is in [ARCHITECTURE.md](../ARCHITECTURE.md)**, with the rules for new code. These files say how it got there, why, what it fixed, how to bring an old branch over, and how the suites work. Many of their sections name the commit they were written at. Where they differ from `docs/architecture`, those pages are right.

## What it is and why

The plugin had grown into one very large class. Any part could change any other part's state, one error could stop all posing until a reload, and addresses of characters were kept and read after they had gone. Three arm solvers ran side by side.

The refactor gives each dangerous or shared thing one owner, step by step, in place. It isn't a rewrite. Apart from the listed fixes and the arm, players should see and feel the same as before. Saved settings, the sync text and IPC stay compatible with 0.1.1885.

It starts from two lines of work, merged: Slappy `e81d70f` and upstream 0.1.1885 (`4787f92`). Upstream's 0.1.1933 (`cc2c698`) was merged after stage 3 and `Scene`. The refactor's own commits:

```
git log --oneline main ^e81d70f ^cc2c698
```

Don't compare with the merge `7997df4` alone: stages 0 and 1 landed before it.

## State

**All seven stages are done.** `main` holds what upstream had up to 0.1.1933, and four later changes of the contributor's `main`, carried over by hand: letting go of a pair's grab anywhere on you, the timing of two stroking hands, actor presets and a rewording of the texts. None of the four was tried in the game here.

| Stage | What came of it |
|---|---|
| 0 One arm | APE is the only arm solver. Contract tests, test runner, pose recording |
| 1 Crash safety | Guards, presence of characters, hooks, our own objects, the drawing gate, the crash note |
| 2 Order | Frame lists, one table for ending things, the settings store, state per person and per skeleton |
| 3 Owners | `GameHooks`, `Background`, `Overlay`, `OwnObjects`, `SoundEngine`, `Skeletons`, `SkinLibrary` |
| 4 Hands | `Arms`, `Holds`, `HandPoser`, the hand previews |
| 5 Facts and sync | `Scene`, `StateOut`, `StateIn`, `Consents` |
| 6 Features | One by one out of `Plugin`. How bodies move went to APE |
| 7 Edges | Windows, commands, keys, IPC, pairs |

| | Before | Now |
|---|---|---|
| Files of `Plugin` | 320 | 4 |
| Fields of `Plugin` | 2909 | under 350, all of them parts it made |
| Solvers for bodies in the plugin | arms, legs, backs, heads, leans, grips | none |

`Presence.Acts` is still off ([architecture.md, 10](architecture.md#10-switched-off-presenceacts)).

**Upstream 0.1.1933 is in** (`cdcb813`, `0f41bd2`): props that are thrown, dropped, kicked and broken, balls and darts, food, a gym, things handed over, passing out, a title of your own in Honorific, new consent questions, and how it all sounds after a few drinks. Its features are as upstream made them. Arms, drawing, sound, hooks and loose models go through our owners. What was decided for it, and the two parts that are there but asleep: [decisions.md, 2.6](decisions.md#26-one-more-merge-from-upstream-then-none-until-the-end).

### What is not tested

- **Never checked at all:** a second player, a pair on 0.1.1885 or 0.1.1933, a zone change, a teleport, a logout, a crowd. Yes and no to a pair (`Consents`) is held by suites only: check it first.
- Everything 18+ was looked at by suites only since the features became classes.
- What scripts checked in the game, on copies of a character: [testing.md, section 8](testing.md#8-checked-in-the-game). What a person still has to look at: [section 9](testing.md#9-not-checked-in-the-game-yet).
- No reported crash was reproduced. The crash fixes close paths found by reading.
- Whether the plugin is faster in the game isn't shown.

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

All rules, and which suite holds each: [ARCHITECTURE.md](../ARCHITECTURE.md#the-rules).

## Before you start, and before you hand in

1. `git submodule update --init --recursive`. You need the .NET 10 SDK, PowerShell 7 and Dalamud's dev files.
2. Run `tests\assets.ps1` once for the assets that aren't in git (sounds, leash files, props). **The build says nothing when they are missing**: [testing.md, section 2](testing.md#2-what-you-need).
3. Run `tests\run.ps1` once before your change, so you know what passed before.
4. Change. A move and a change are never one commit.
5. Run `tests\run.ps1 -Quick` before each commit and `tests\run.ps1` before you hand in. If a suite fails, look it up in [porting.md, section 7](porting.md#7-what-will-fail-a-suite-and-what-to-do) before you touch the suite. **Never run `-- write` only to make it pass**, and never make the references in `tests/Contracts/reference` anew from today's build.
6. Say in the commit how sure you are: seen in the game, offline test, or by reading only.

## Which file answers which question

| Question | File |
|---|---|
| How does the refactor get into the repository and released? | [applying.md](applying.md) |
| What do I use instead of my old call? | [architecture.md, 2](architecture.md#2-quick-lookup-what-to-use-instead-of-what), examples in [porting.md, 6](porting.md#6-old-call-or-habit-new-one) |
| Where did this file, method or field go? | [porting.md, 4 and 5](porting.md#4-files-that-are-gone-moved-or-split), fields and caches in [architecture.md, 12](architecture.md#12-where-did-x-go) |
| How do I bring my branch over? | [porting.md, 3](porting.md#3-port-a-branch-step-by-step) |
| How do I add a prop, a hand sign, a setting, a sync word, a step, a hook? | [porting.md, 8](porting.md#8-how-to-add-something) |
| How does the frame run? Who owns what? | [ARCHITECTURE.md](../ARCHITECTURE.md) and its pages |
| Why is it like this? What was turned down? | [decisions.md](decisions.md) |
| What became of my pull request? | [decisions.md, 13](decisions.md#13-open-upstream-pull-requests) |
| Is this bug fixed, and how sure is that? | [fixes.md](fixes.md) |
| What is still broken? | [fixes.md, open bugs](fixes.md#known-bugs-and-limits-still-open) |
| What will players notice? | [fixes.md, behaviour](fixes.md#different-behaviour-a-player-will-notice) |
| What was removed? | [fixes.md, removed](fixes.md#removed) |
| How good and how fast is the arm? What did it cost? | [performance.md](performance.md) |
| What did each suite check, and what has to be looked at in the game? | [testing.md](testing.md) |

APE's own documentation is in the submodule: `Ape/docs/arm.md`.

Commit hashes in these files are of this repository and on `main`, but for two kinds: those named with "Ape" or "Aftertouch" are the submodules', and the heads of pull requests in `decisions.md` are upstream's (`git fetch <upstream> pull/<number>/head`).

Commit messages and some comments name findings and steps such as `evidence-9` or `2.8`. They come from working notes that aren't in the repository. The commit message has what matters.

## Keeping these documents up to date

Every change that lands on `main` updates them, in the same commit or one right after it:

| You did | Update |
|---|---|
| Fixed something | A row in `fixes.md`: what was seen, cause, fix, commit, how sure. Take it off the open bugs |
| Removed something for good | `fixes.md`, Removed |
| Made a new class, or changed how something works | The page in [docs/architecture](../ARCHITECTURE.md#the-pages) |
| Decided something, or turned it down | `decisions.md`, with the reason, or without one if there is none |
| Measured something | `performance.md`: what, which commit, Debug or Release, where, how many runs, and the cases that got worse |
| Looked at something in the game | `testing.md` 8 and 9 |
| Added a suite | `testing.md` 5 |

Then change the commit named at the top of each file you checked. No names of players or characters, no sync codes and no local paths in here. A weakness somebody could use against others goes to the maintainer, not into these files.
