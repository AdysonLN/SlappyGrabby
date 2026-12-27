# Contributing

Thank you for helping. The plugin is large, and it stays workable only as long as each change keeps its structure. That holds for people and for their coding agents alike.

## Set up

1. Clone with `git clone --filter=blob:none --recurse-submodules`. The history holds more than a gigabyte of old files, and this leaves them out until they are asked for.
2. You need the .NET 10 SDK, PowerShell 7 and Dalamud's dev files (they are there once you have started the game with XIVLauncher).
3. Run `tests\assets.ps1` once. It fetches the sounds, models and pictures that aren't in git. The build says nothing when they are missing.
4. `git config core.hooksPath tests/githooks` runs the structure's check before each commit that touches the source.
5. `tests\run.ps1` builds and runs everything, so you know what passed before you began.

## Before you change something

Read [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) and the page it names for your area. The rules there are not advice: `tests/Structure` fails when most of them are broken, here and on GitHub.

**If you work with a coding agent,** let it read [AGENTS.md](AGENTS.md) first. Most agents do that by themselves. You answer for what it writes, so read the diff. The usual mistakes are a second version of something that is there, a new field in `Plugin`, a body solver outside APE, and a limit raised to make a check pass.

## A pull request

- One subject. A move and a change are separate commits.
- Say what a player notices, which suites ran, and what you looked at in the game.
- Pages in `docs/architecture` change with the code they describe.
- A change to APE is a pull request in APE's repository first. Then this one takes the new submodule commit.
- A raised limit needs a line `Raises: <what>, because <why>` in a commit, and a reason that convinces.

What whoever reviews looks at first: does the new code have one clear owner, does anything exist twice now, does it still work with a pair on an older version, and does everything it began end again.

## Bugs

Describe what you did, what you saw and what you expected, with the support log from the settings. It leaves out names and codes. What is known already: [docs/refactor/fixes.md](docs/refactor/fixes.md#known-bugs-and-limits-still-open).
