# Applying the refactor to the repository

For the maintainer of `CandyAppleUwU/SlappyGrabby` and their coding agents. The refactor is version **0.2.0**. It contains everything on `main` up to 0.1.1933 (`cc2c698`).

**Rules for an agent doing this:** do each step only when the maintainer asks for it. Never force-push `main`. Never squash or rebase the refactor: these documents name its commits by hash.

## 1. Branches (can be done before the pull request exists)

```powershell
git fetch origin
git push origin origin/main:refs/heads/backup
git push origin origin/main:refs/heads/refactor
```

`backup` is left alone from here on. `refactor` is the pull request's target. Neither publishes anything: `publish.yml` runs for `main` only.

## 2. Before the pull request is merged

The plugin builds against two submodules. Both pinned commits have to be on GitHub, or nothing builds:

```powershell
git clone --recurse-submodules --branch refactor https://github.com/CandyAppleUwU/SlappyGrabby.git
```

Do this again after step 3. If a submodule fails to check out, tell the contributor.

## 3. Merge the pull request into `refactor`

- Check that its base is `refactor`, not `main`.
- Merge with **"Create a merge commit"**.
- `checks.yml` runs on the pull request. It has never run on GitHub's runners before, so a failure may be in the workflow itself and not in the code. Read it before deciding.

## 4. Final tests, on `refactor`

You need the .NET 10 SDK, PowerShell 7 and Dalamud's dev files.

```powershell
git submodule update --init --recursive
tests\assets.ps1
tests\run.ps1
dotnet build source/GrabbySlappy.csproj -c Release
```

Run `tests\assets.ps1` before building: the build says nothing when sounds, leash files or props are missing.

Then test in the game. No suite covers these, so look at them first:

- A second player: a pair on 0.2.0, and a pair still on 0.1.1933 in both directions.
- Saying yes and no to a pair's requests.
- Zone change, teleport, logout, a crowd.
- Everything 18+.
- Loading, unloading and reloading the plugin.

The full list is in [testing.md](testing.md), sections 9 and 10. Changes players will notice are in [fixes.md](fixes.md#different-behaviour-a-player-will-notice).

Fixes found here are commits on `refactor`.

## 5. Move it to live `main`

Only when the maintainer says the tests are good.

```powershell
git fetch origin
git log --oneline cc2c698..origin/main -- . ":!repo.json"
```

The second command must print nothing: since 0.1.1933 `main` should have only the bot's `Listing` commits. If it prints commits, stop: their changes have to be carried over by hand first ([porting.md](porting.md)). They don't merge cleanly.

```powershell
git switch main
git pull
git merge --no-ff origin/refactor
git submodule update --init --recursive
git push origin main
```

This moves the code. **Players get nothing until the release files change**: `publish.yml` releases whatever `latest.zip` and `version.txt` at the root hold.

## 6. Release 0.2.0

Make the build the way you always do (the `Build` commit: `latest.zip`, `version.txt`; the workflow then updates `repo.json`). For a try with volunteers first, commit only the testing build (`testing.zip`, `testing-version.txt`): those who receive testing versions get it, everyone else stays where they are.

## 7. If something is badly wrong after the release

Dalamud doesn't install an older version number over a newer one. To go back, build the code of `backup` with a **higher** number (for example 0.2.1) and release that. Whether 0.1.1933 reads every setting saved by 0.2.0 has not been tested.

## 8. After the release

- Fix what still comes up before anything else is pushed.
- Pull requests to close, once the release is out (why: [decisions.md, 13](decisions.md#13-open-upstream-pull-requests)):
  - In the refactor, some written anew: #62, #95, #103, #110, #111, #114, #115.
  - Overtaken: #101 (APE's arm is the only one), #116 (the grip goes by the shaft's thickness already; look first at the three cases named there), #117 (its crash is covered).
  - Not taken, the maintainer's call: #16, #19, #78, #79, #80, #81, #105, #108.
  - Keep open: #118, a new feature not looked at.
- Branches and pull requests from before the refactor must not be merged or rebased. Carry them over by hand: [porting.md](porting.md).
- Contributors' agents read `AGENTS.md`; the rules for new code are in [ARCHITECTURE.md](../ARCHITECTURE.md).
