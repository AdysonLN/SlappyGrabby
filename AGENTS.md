# For coding agents (and people) who change this repository

This plugin was once a single class of 320 files that nobody could change safely. It was taken apart at great cost. **Your job is the change you were asked for, and leaving the structure at least as clean as you found it.** A change that works but breaks a rule below is not finished.

If the person you work for asks for something that would break a rule, say so first, name the rule, and propose the way that keeps it. Don't break it silently, and don't switch a check off.

## Before you write anything

1. Read [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): the layers, where code goes, the 31 rules. It takes five minutes.
2. Read the page of the area you change: [core](docs/architecture/core.md), [body](docs/architecture/body.md), [people](docs/architecture/people.md), [props and phone](docs/architecture/props-and-phone.md), [DPS](docs/architecture/dps.md), [pairs](docs/architecture/pairs.md), [windows](docs/architecture/windows.md). It has a "How to add ..." for the usual things.
3. Search [docs/architecture/classes.md](docs/architecture/classes.md) for what you need. It lists every class with a sentence on what it is for. **Most of what you are about to write is there already.**
4. Say in a line or two, before the first edit: which class will own the change, which layer that is, and what you reuse.
5. Switch on the check before each commit, once per clone: `git config core.hooksPath tests/githooks`

## Never

- **Never put a feature into `Plugin`.** No state, no behaviour, no new part of the class. `Plugin.cs` makes classes and hands them what they need.
- **Never pass `Plugin` to a class.** Hand it the few things it uses.
- **Never write a solver in the plugin.** How an arm, hand, back, head or leg reaches, bends, turns, looks or stands is worked out in APE (`Ape/`, its own repository), also when it would be "only a few lines". Say what is wanted, and ask APE. If APE can't do it, add it there, with a test there.
- **Never go round an owner.** Hooks only by `GameHooks`, threads by `Background`, characters and models of ours by `OwnObjects`, drawing by `Overlay`, sounds by `SoundEngine`, saving by `SettingsStore`, skins by `SkinLibrary`, retries by `Retry`.
- **Never write a second version of something** because the first doesn't quite fit. Change the first, or say why it can't be.
- **Never let a class grow because it is about the same subject.** New state and the methods that use it are a new class in a file of its name.
- **Never rename, remove, retype or reuse** a saved setting or saved type, a word pairs send, an IPC name, or a number in a list that is sent. Other versions depend on them.
- **Never read or write the game's memory off its thread,** never keep an address without `Presence`, never let an exception out of a detour, never call the game's own function twice or not at all.
- **Never make a check pass by loosening it.** Don't raise a number in `limits.txt` or `shape.txt`, don't add a line to `solvers.txt`, `byaddress.txt` or `othernames.txt`, and don't run a suite with `-- write`, because something failed. Do what the failure says instead.
- **Never rewrite what works on the way.** No renaming, reformatting or moving outside the task. Mention what you noticed.

## Always

- **One class, one job, one file.** At most 500 lines, 30 fields, 40 methods. Private fields. A `<summary>` of one sentence that says what it is for. If the sentence needs an "and", think about two classes.
- **Name only your own layer and lower ones.** What you need from above is handed in as a function. More than three functions handed in means the cut is wrong.
- **Work per frame is a named step** in `Frame.cs`, what must end is a row in `Unload.cs`, what pairs see is a writer and a reader in `StateTable.cs`.
- **Nothing on the frame's path allocates or waits.**
- **Errors are survivable:** they are logged, tried again later with `Retry`, and never change a setting.
- **Write the comment that explains why,** where the reason can't be seen in the code. Keep such comments when you move code.
- **A move and a change are two commits.**
- **Change the page with the code.** If what you did makes a sentence in `docs/architecture` wrong, mend it in the same commit. A new class goes into `tests/Structure/layers.txt`, then `dotnet run --project tests/Structure -- map`.

## Before you say it is done

```
dotnet run --project tests/Structure -- plain     after each step: half a minute, no build
tests\run.ps1 -Quick                              before each commit
tests\run.ps1                                     before a pull request (on a clean checkout run tests\assets.ps1 once)
dotnet run --project tests/Structure -- since main     what GitHub will say about the lists
```

Then read your own diff once with these questions:

1. Does every changed line belong to the task?
2. Is there now a second way to do something that had one?
3. Would somebody looking for this code find it by the name of its class in `classes.md`?
4. What happens when the character is gone, the step throws, the plugin is turned off half way, or a pair has an older version?
5. Did a number in `tests/Structure` fall? Then run `-- lower` and commit it.

Report honestly: which suites ran and how they ended, what was seen in the game and what was only read. "It compiles" is not a test.

## If a limit really has to rise

It is the exception, and a person decides. Put it in a commit of its own, with the reason in a line that GitHub's check looks for:

```
Raises: PropScene methods, because <why no other way works>
```

## Where the reasons are

[docs/refactor/decisions.md](docs/refactor/decisions.md) says why things are as they are and what was turned down. Read it before you "simplify" something that looks odd. Branches from before the refactor are carried over by hand: [docs/refactor/porting.md](docs/refactor/porting.md).
