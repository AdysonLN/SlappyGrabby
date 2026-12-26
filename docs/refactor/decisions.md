# Decisions

What was decided in the refactor, why, what was turned down, and what follows for your code. State: 2026-12-26, `main` at 0f41bd2. Start with [README.md](README.md).

Everything here is on `main` unless it stands under a heading that says "planned".

## Contents

1. [Rules at a glance](#1-rules-at-a-glance)
2. [The maintainer's decisions](#2-the-maintainers-decisions)
3. [Contracts: settings, wire, IPC](#3-contracts-settings-wire-ipc)
4. [Errors and crashes](#4-errors-and-crashes)
5. [Who is there: addresses, skeletons, caches](#5-who-is-there-addresses-skeletons-caches)
6. [Our own game objects](#6-our-own-game-objects)
7. [Drawing in the game's picture](#7-drawing-in-the-games-picture)
8. [Structure and way of working](#8-structure-and-way-of-working)
9. [Settings store and migrations](#9-settings-store-and-migrations)
10. [Behaviour decided along the way](#10-behaviour-decided-along-the-way)
11. [Work per frame, files and log](#11-work-per-frame-files-and-log)
12. [Removed code](#12-removed-code)
13. [Open upstream pull requests](#13-open-upstream-pull-requests)
14. [Planned, not done](#14-planned-not-done)
15. [Turned down](#15-turned-down)

Two terms:

- **Phase**: one of the three entry points of a frame: tick, bone update, UI. Each starts with `Presence.Begin`.
- **Finding numbers** such as `evidence-9`, `world-16`, `core-14`, `hands-21` and step numbers such as `2.8` appear in commit messages and some comments. They come from working notes that aren't in the repository. Numbers with a `#`, such as `#48`, are GitHub's.

## 1. Rules at a glance

The rules that follow from the decisions, with the suite that holds each: [architecture.md, section 7](architecture.md#7-rules-for-new-code). What must never change for others: [architecture.md, section 9](architecture.md#9-what-must-never-change). The twelve that matter most: [README.md](README.md).

## 2. The maintainer's decisions

### 2.1 APE's arm is the only one

- **Decided:** APE poses every arm. The "New arm movement" switch is gone. Commits 064c834, 7f139fd.
- **Before:** three ways side by side: APE for plain skin holds, a scored arm inside `ApplyHandSet` for the rest, and the arm of pull request 96 with the switch off.
- **How it works now:**
  1. A hand on skin with both bodies measured: APE's `ArmSolver` (`ArmHold.cs`, `HandGrasp.cs`; a pair's: `ArmTold.cs`).
  2. Every other hand: APE's `ArmPlacer` from the skeleton alone, through `PlaceArm` (`PosedArm.cs`). This covers grips, fingering, breasts, butt, tail, ears, hair, holding hands, slaps, hands in a kiss, GPose, unmeasured bodies and pairs on older versions.
  3. No sound arm (a number that is none, a skeleton without such an arm): the arm stays as the game animated it (`ArmAsAnimated`), and the hold's eased values start afresh.
- **Basis:** the maintainer liked the arm in the game, on condition that the numbers back it. They do in most of what was measured, not in all of it. Pull request 96's arm was better at clicked hands on somebody else, at small changes of the elbow and depth in the body while dragging on yourself, and at how far the elbow travels. That was measured on Slappy fc608fe and 37b5aec, before the refactor. Measured again on c4f2c2b beside 37b5aec, with one script: the refactor's arm is the same within the scatter. Numbers, with the cases that got worse: `performance.md`, 1.2, 1.3 and 1.9.
- **If the refactored build measures worse, that is a bug of the refactor to fix**, not a reason to bring the old arm back.
- **Turned down:** a permanent switch between old and new. That is how the arms came to exist side by side.
- **For you:**
  - Don't add a second solver to fill a gap. How an arm decides is described in `Ape/docs/arm.md`.
  - A hold that begins anew gets a new `ArmSlide` (34dbfe8). `Release` isn't enough: it leaves the count to the fingers' next look for skin, and the hold then ends by what the hand held before. Turned down: putting the count back from here, as it is APE's own; the submodule wasn't to be changed in this step.
  - Which arm a hold finds still goes by the moment of the idle animation it is taken at, and the plugin doesn't work around that. A held arm stays with what it has while that is good enough, so that it doesn't hop as the body breathes. Always the same arm for the same spot would be a change of APE's search, and the maintainer hasn't been asked for it yet. Numbers: [fixes.md, open bugs](fixes.md#arms).
  - There is no exception any more: `TitsHandBy` (`Tits.cs`) was the last to work out a two-bone arm by hand and asks APE since `e5a45faf`, by `ReachArm`. Turned down: `ReachInPlane`, which puts the elbow elsewhere, 12 mm as a rule and up to 58, over 3000 moves of up to 8 cm on the ArmReach rig. By `ReachArm` it is where it was.
  - All that calls APE is one class, `Arms` (step 4.1). It is handed five questions about somebody (`ArmNeeds`), not `Scene`: only one of the answers needs `Scene`, and what else may have hold of an arm is the features' to know. An arm is worked out in every frame, so it goes into `Background` by `Enter` and `Leave`, without a task made each time.
  - The old code is in `backup/old-arm` with a README, isn't built, and last ran at the tag `old-arm-last`.
  - The saved fields `ArmRebuild`, `AvoidBody`, `ElbowFlip` and `ArmClearance` stay in `Settings`, read by nothing (5e433b4).

Known gaps of the placed arm (way 2). None is a bug to patch around in a feature:

| Gap | What you see |
|---|---|
| Knows only the skeleton, no body to avoid | The arm can pass through a body: GPose, grips, breasts, butt, tail |
| Always places, never says "can't" | Only distance, turning away and, for grips, the shoulder's range let go |
| Doesn't know Slappy's shoulder limit | A grip or fingering on somebody else, far across your own body, can let go early |
| Doesn't turn the collarbone | Slappy's own shoulder help still does that before APE |
| Which way round a tail, ear or lock of hair | A fixed rule, overhand if it can |
| Wrist at its limit | The palm tips off the spot, the arm doesn't aim again |
| Grip "The top" and "Underneath" | The hand turns 45 degrees at most from the side grip (`GripTopTurn` in `Hands.cs`). What is comfortable for the arm isn't asked |

### 2.2 Everybody has their own climax (issue 51)

- **Decided:** one person's "Cum" must not start another's. Commits 28b6c3a (move), b2acd77, f377742. Class `SharedClimax`, suite `tests/OwnClimax`. Not yet seen in the game.
- **Before:** the big heart in a DPS sent `cx`, and whoever received it ran the sequence and came at its peak too.
- **Now:**
  - `cx` means the climax of whoever sent it. The sequence still plays for everyone in the DPS and is still passed on, so the animations stay in step.
  - You come if your own heart started it, or if you press yours while a pair's builds up. Past the peak the big heart does nothing until the sequence is over; the small Cum button works all along.
  - An actor's Cum is that actor's. Your test copy and actors don't come with yours.
  - With only a hand, mouth or breasts of yours on somebody, the big heart is your own climax.
- **On purpose as before:** in GPose the big heart and the IPC call `GroupClimax` bring everyone posed. The heart of Grab Tits is for the other person, and only where DPS is allowed.
- **Limits:** the wire text is unchanged, so a pair on 0.1.1885 still comes with your heart. `cx` doesn't say whose heart it was when somebody passes it on, so the strained face during the build-up can be on the one in between. The climax itself goes by `cl` and `rc` and is right.
- **For you:** ask `SharedClimax` whose climax it is. Don't derive it from "a sequence is playing".

### 2.3 Phone features

| Feature | Decision | State |
|---|---|---|
| Flip camera ("Camera follows flips", dev option, `PhoneFlipCamera.cs`) | stays | on `main`, but its hook is never made: `PhoneFlipCamera.On` has no caller, so the option turns no camera. Kept to be finished; it is a class since `64196ee0` |
| Remote phone | stays | on `main`; the remote's screen on the phone is still marked "off for now" in `RemoteToy.cs` |
| Eyes on the phone through the game's own look-at (`PhoneEyesByGame`) | removed | fca19c7. It crashed the game for some characters and was off. The eyes are turned by `LookEyesAt`, as they were with the option off. The saved field stays, unread |
| Your arm jumps as the phone goes out or away in Selfie (`[snap] j_te_l` in the debug log, 22.8 and 25.6 cm) | left as it is | Checked on 36fe582, 8 of 8: the arm jumps in the frame the view cuts in. See below |

**Why the jump is left:** the arm's way up and down is eased (`PhoneArmBlend`). After it, **Keep phone hand out of shot** (`PhoneHideHand`, on by default) moves your own arm out of the picture at full strength, on your screen only. `phoneCamera.OnPhone` switches that, and the same flag puts the camera on the phone, so arm and view cut together. Easing it could bring the hand into the picture. The prop, the camera and what a pair gets use the true arm.

**For you:** a `[snap] j_te_l` line as the phone goes out or away in Selfie isn't a fault by itself. Keep both on the one flag.

### 2.4 Nothing is dropped, nothing is reset

- Players should see and feel the same as before, except for the listed bug fixes and the arm.
- Only code that could no longer run was removed, plus a few developer tools (section 12).
- Saved settings, wire text and IPC keep their form and meaning (section 3).
- How a feature is meant to work, defaults, removing a feature, wire, IPC and saved settings are the maintainer's to decide. They don't change as a side effect of a refactoring step.

### 2.5 Bugs found on the way are fixed

- In a commit of their own, never mixed into a move, with an offline test where one is possible.
- The cause gets fixed. Where the cause is only a guess, the code isn't changed on it.

### 2.6 One more merge from upstream, then none until the end

- **Decided first:** 7997df4 was to be the last merge. **Changed for 0.1.1933** (cc2c698), which was merged after stage 3 and `Scene`, before stages 4 to 7: cdcb813, 0f41bd2. Nearly all of it is props, and those stages take the props' files apart; porting it afterwards would mean doing that twice.
- Everything that lands in Slappy or upstream after that is ported by hand when the stages are done.
- **Why:** waiting for all contributors to finish would stop the refactor. Porting afterwards is an accepted risk.
- **Bases for the port:** upstream cc2c698, Slappy e81d70f.

What was decided for 0.1.1933:

| Topic | Decision | Why |
|---|---|---|
| Features and fixes | Both sides' stay | Nothing is dropped (2.4) |
| Arms | APE's only. What upstream changed in the old arm isn't taken; holding level, a throw's swing and the elbow of what is held are done with `PlaceArm` | 2.1 |
| Consent when two want something at once | Upstream's rule, each is asked by itself, in our code | Waiting until nobody else is asked about could leave somebody without a question |
| "Always" and "once" for 18+ carrying and leashes | A tick of its own in the permissions, so that an "always" is seen and can be taken back (`84486328`) | As upstream has it: the "always" was kept, and shown nowhere |
| A "once" to a DPS | It is for that DPS, at that spot. Toys, milking and stroking go by the tick (`84486328`) | It let all of these through as long as the DPS went on |
| Pairs' 18+ statuses | Hidden until switched on, as here before. Upstream shows them | A pair's status shouldn't put 18+ text on your screen unasked |
| The 13 props upstream took out (balloon, bong, bouquet, brush, flowers, gift, hookah, hose, lolly swirl, mirror, rig, ring box, rose) | Gone here too. The code for them stays | Only developers could pick them, and they would have to be put back into upstream's pack at each update |
| `RpTab`'s new numbers | Settings aren't migrated for them | A file 0.1.1933 has written would be moved twice. Coming from 0.1.1885, the props window may open on another tab once |
| How it sounds after a few drinks | On the plugin's own sound. `Ears` asks `RpGameSound` for the game's sound only on checked versions. None is listed yet. The switch is greyed out and keeps its saved value | Both table swaps need the equalizer to stay alive. See `testing.md` before adding a version |
| `SlappyEars.dll` | Built from the source beside it with `Build.ps1`. The compiler version and both SHA-256 hashes are in `SlappyEars.txt` | A change to either file without the matching build record shows up in `Sound` |
| Plain models for many props at once (`RpBaking`) | In the source, asleep | For developers; it waits for a step of its own |
| Titles in Honorific | In, as upstream's release has them, although pull request 109's title wasn't taken earlier (section 13) | No feature of upstream's is removed |
| The sound `rp_pop` | Not called | No such sound exists |
- **For you:** a branch from before 88ee0a3 (`private` to `internal`) conflicts in nearly every file. Porting is described in `porting.md`.

### 2.7 The way out (planned)

1. Stages 2 to 7, with everything checked that can be checked automatically.
2. Changes live on `main` by then are ported and the automatic checks run again.
3. The maintainer tests it in the game.
4. More fixes and tweaks.
5. One pull request to the upstream repository with the whole rewrite, for the testing version.

## 3. Contracts: settings, wire, IPC

| Decision | Why | For you |
|---|---|---|
| Every saved field stays, even if nothing reads it | A field missing from the class used to vanish from the file at the first save, and somebody going back to 0.1.1885 would lose it | Take out the code, leave the field with a comment. List in section 12 |
| Saved type names are part of the file format | The file stores names like `GrabbySlappy.AutoPairPref, GrabbySlappy` | Types may move to another file, not to another namespace, class or name. Nested ones stay nested: `Plugin.LeashSkinLook`, `Settings.EmotePolicy`, `Settings.NoteWays` |
| Wire text stays compatible with 0.1.1885 | Pairs on both versions must work together | New words are added, and sent only while they're needed. Old versions ignore them. The new words so far are `pst` (section 13, #95), `stl` (#109) and `lx` (below) |
| References of the contract tests are built from the versions themselves | Made from today's build, they would call a lost field correct | `tests/Contracts/reference/1163ef5` (0.1.1885), `reference/03bfa75` (the local version) and `reference/cc2c698` (0.1.1933). Never regenerate them from today's build |
| A meant contract change is written down | So that the reason is found later | Add the line the test prints, with its why, to `tests/Contracts/reference/differences.txt` |
| An IPC gate answers from another thread as it always has | Other plugins may count on it | From another thread most give the safe answer and do nothing; a few have always answered (`anyThread`: [architecture.md, 5.35](architecture.md#535-ipcgates-what-other-plugins-can-call)). `Anim.Send` is one of those and shouldn't be, by reading: refusing it there is the maintainer's to decide |
| `Settings` stays one class, the wire text stays built by hand | The field names are the file, the presets and part of the IPC. Splitting shows no gain | - |
| What is new in your state is told by comparing the text, not by a flag of each feature | What is written comes from settings and fields set in many windows and over IPC. One forgotten flag, and pairs would never hear of a refusal | Each feature says when it has changed, as was planned. The writers were made cheap instead (48c69c13) |
| A writer of your state that throws keeps its last words, the others go on | Before, nothing at all was sent then, also no refusal of another feature. Left out, its words would read as "no" or "over" | `StateOut.Write`, 164ef66e |

### Which leashes a pair accepts

`lk` lists the holders whose leashes you accept. When you accept only some of a holder's lines, `lx` lists the exceptions as `[holder UID, hand, slot]` triples. Hand 0 is left, 1 right. Slots run from 0 to 2.

A pair on 0.1.1933 ignores `lx` and sends none. With `lk` alone their yes covers all your lines. A new refusal in `ln` without `lx` takes them all off, even if you're also in `lk`. With `lx`, the agreed lines stay on even after the refused lines disappear from `lx` while the same refusal lasts.

### What a state leaves out when it is too long

Commits 13cbaa3, eb09284 and f2b2e9e, `StateOut.cs` (since ac00ed40) and `StateTrim.cs`. Length is counted in UTF-8 bytes. A state that fits is unchanged to the byte. Otherwise these go, in this order, until it fits:

1. props;
2. how things of yours look: tip, cum style, plaps, react, lips, how leashes sit;
3. jiggle, mouth and holes;
4. whole words of the rest, the longest first, and after all of them what you agree to (`StateTrim.Fit`).

**Never left out:** hands, refusals, "let go", counts, and `duo`, which carries the no to a pair emote. If the refusals alone are too long, each list of them keeps its last 32, 16 or 8 people, mostly the newest.

- **Why a fourth level:** before it, a state still too long wasn't sent at all, so a refusal or a "let go" in it didn't arrive. Those have to get out whatever else is going on.
- **Why agreements may go, and last:** without the word nothing is agreed, so what goes on by it ends. That errs to the safe side, a lost refusal wouldn't.
- **Why counts stay:** a count that is missing reads as 0, and once it is back everything counted would be done over again.
- **What it costs:** while a state is that long, a leash, carry, DPS, lead, fight or animation can end on the pair's side, because its word is missing. It comes back once the state fits. The log says once which words were left out.
- **The wire is as it was.** No word is new or changed. 0.1.1885's side was checked by reading only.

The first three levels hold only what a pair keeps as it was, or has something of its own for. For everything else a missing word means "off", "no" or "over" on the other side. Don't add a part to them without checking what its absence means in 0.1.1885.

When receiving, `StateIn` has a list of readers. Consent, touch, hair and "let go" are read first. Each has its own guard, so one broken part costs only that part.

**For you:** a new word gets its own `Part`. Don't read it inside another feature's part. If it refuses, counts or agrees to something, put it into the lists in `StateTrim.cs`: otherwise it is left out like any other. Contracts asks for a decision on every word, not whether it is the right one.

### What pairs send has a limit

Commits 2db9f39, 693a88a and f2b2e9e. Whatever waits for a step that may not run is limited, and so is what one message sets off.

- **Starts of fluids:** the newest 32 wait, as with drips and cleans.
- **Sets of cum and their cleaning:** none is added past 256. A set is handed over later, once there is room.
- **Swapping places along a chain of hands:** three a second from one pair. More than anybody clicks, and each swap takes seconds to walk. The ones past that are counted as seen, not kept for later.

## 4. Errors and crashes

No crash report named a cause when this began. The crash work removes mechanisms found by reading. **No particular crash is proven to be fixed by it.** That is why the crash note came first.

| Decision | Why | Turned down | Where |
|---|---|---|---|
| Crash fixes in place first, moving code later | They don't need the refactor | A rewrite from scratch: long without a working plugin, and the tuning lost | stage 1 |
| Always-on crash note: a small memory-mapped file per game process with phase, step, render section and last object made or destroyed. The next start shows one line | An access violation can't be caught, but the file survives the process | Only with debug logging, as `CrashTrace.cs` did | `CrashNote.cs`, 695ef3a |
| The note holds names of features only. `crash_trace.txt` holds stacks without messages. Nothing is sent | A message may contain a name or a path | - | `CrashNote.cs` |
| Every step of tick, bone update and UI has its own guard | One exception used to switch the bone hook off until a reload and strand the delete queue | - | `FrameSteps.cs`, 268c397 |
| A failing bone step rests, never for good: after 10 failures in a row 2 s, doubling up to 60 s; a minute without failure resets it | A broken part shouldn't cost every frame, and should come back | - | `FrameSteps.cs` |
| Steps of the tick, the UI and "as drawn" never rest | Sync, consent, the let-go key and turning off are among them | Resting for all steps | `Frame.cs` |
| The bone hook is never switched off, and "deleting objects" always gets its turn, last | Objects waiting for deletion must go | Emptying the queue in the tick: characters taken away outside the bone update crashed Customize+ | `Frame.cs` |
| A detour waits at most 2 s for its original, and not at all on the thread that is making the hook | An endless wait hangs the game | - | `HookOriginal.cs`, e0b8b06 |
| Sounds, toys, phone light, props and walking with a pair are tried again: toys, light, walking and the look for the game's sound device after 5 s, doubling to a minute; a sound output after 5 s; the prop pack after 30 s | One error used to switch them off until a reload | - | `Retry.cs`, `PackFolder.cs`, f7bae56, 102aab8, a635051 |
| A hook that couldn't be made is tried again after 5 s, doubling to a minute; after an hour if its function isn't found | The cameras, the movement input and the bone update stayed unhooked until a reload. Looking for a function goes through the whole of the game's program, so that one waits longer | - | `GameHooks.cs`, 4805d35 |
| Every hook is given back in its own place in `Stops`, and one last row gives back and names what is left | Their order means something: held people are put back through the game's own functions | - | `Unload.cs`, 44494b8 |
| No hook is made once unloading has begun | Windows and tick run on for some steps, and could make one again that was just given back | - | `GameHooks.Close`, 4805d35 |
| All work off the game's thread has one owner. Unloading tells it to stop early on, and waits for all of it once, near the end, 5 s at most, naming who is still at it | Unloading waited for five things one after another, up to 5 s each, and for nothing else: the rest could still run in code that was gone | Waiting for each in its own row; waiting without a limit, which can hang the game | `Background.cs`, `Unload.cs`, 31648b4, 96ba63e |
| Work is dropped on unload unless somebody would miss it or it puts something away (`Surely`) | The wait holds the game up, so only what matters may take part in it. The undressing's lookup was `Surely` first and isn't any more: only a later frame can use what it finds | Finishing everything | 31648b4, 4cbfb97 |
| `Background` is static | Half of its callers are static, and there is one unloading to a process | An object handed to each of them | `Background.cs` |
| One person's failing props put away theirs, not everyone's | - | - | `RpProps.cs`, f7bae56 |

For you:

- A step's name goes into the crash note: at most 47 bytes, never a character's name.
- If a failed step can leave something half done for later steps, give it a `failed` action.
- `/slappy step` lists the step names, `/slappy step fail <name> [seconds]` (dev) makes one throw.
- After a meant change of order run `dotnet run --project tests/FrameSteps -- write` and commit `order.txt`.
- `CanUnloadAsync` stays `false`. `OnRender` relies on unloading happening on the game's thread.

## 5. Who is there: addresses, skeletons, caches

| Decision | Why | Turned down |
|---|---|---|
| The pose getters themselves refuse an address the game doesn't have and return null (9810042) | One edit covers several hundred reads. Callers already handled null, because an undrawn character gave null | A check at every call site: that is what had failed |
| Addresses stay `nint` | A handle type touches over 300 signatures and has to be resolved at the same places anyway | An `ActorRef` type everywhere |
| `Presence` reads the game's own table, not Dalamud's list, and also looks in our slots and at our loose models | Dalamud's list is for the main thread only, and whether our own copies are in it was unclear | Trusting either belief |
| State keyed by an address registers itself at the field: `ByAddress.Map`, `Shared`, `Set` (0242af3) | Works before the constructor's body and in classes outside `Plugin` | A listener per file |
| `Presence.Gone` is raised as a phase starts, never inside a step | Nobody's collections change while they are gone through | - |
| What is known of a skeleton hangs on a `Rig` from `Skeletons.Of(pose)` (cd92091). A `Rig` is recognised by bone count, where its lists are, and rest and names of 16 bones | The game puts the next skeleton at the same address | Putting it on `Body`, as first planned: faces, hair and stand-ins have no `Body`, and there are two per person |
| Who is compared with how they are drawn is one set, said anew each bone update with `Follow` (4d7fb78) | Thirteen places each made the array anew their own way, and with nobody followed by the hands the last one stayed | One place that also takes the record (`RecordPre`) for everybody: it would change what is compared, since each step takes it right after it has posed |
| What runs before the hands asks for the last bone update's set, `FollowedLast` (4d7fb78) | On this one's they would find nobody: every body without a spring would be dropped each frame, and what was measured of Customize+ with it | Keeping the set over the beginning of the bone update, which was the fault |
| `bodies` and `handBodies` stay two records (looked at for 3.6) | They don't hold the same. `Last` is what the springs wrote in the one and what the hands wrote in the other, the joints' limits ask both, and a body of the first goes when nothing pulls it | Making them one, as first planned |
| A move of bones that isn't a number is refused whole, for all three ways to move them (14547e4) | Some bones moved and some not would tear the body apart | Checking each bone by itself |
| How a bone was drawn counts only for a record of ours from the frame before, and the frame's number is in the record itself (a7a4927) | An older one says nothing about how it is drawn now. A body that only breathes is always near how it was drawn, so an arm taken up again began where the last hold had left it | Changing the slap's turn: it wasn't the cause. Everything that starts from `StartOf` goes by this, grabs, kisses, crouches and springs too |
| A full cache drops only who has gone (beb28bf) | Emptied whole, live state was lost in a crowd | `Clear()` when full. It stays for lists that only live for a frame, for spots on a skin and for `timelineResolved` |
| How long a skin is kept has one owner, `SkinKeeper` (1680c6b) | `ByAddress` dropped it as somebody went, `TidySkins` two minutes after the last asking, and what was made from it stood in a list in the second | Leaving it to `ByAddress`: it goes by address, and somebody redrawn or back at another address would be read again |
| A skin let go of is kept 10 s under who it was and what was worn, 16 at most (1680c6b) | A redraw looks like undressing for a moment, and people change back. Each is some MB, hence the limits. Both numbers were chosen, not measured | Keeping them by address |
| Two skins are read at once: you and whoever is held first, then the one asked for last (c836f9f) | A crowd coming into view took every core, and the memory for all their models. Who was asked for last is the one looked at now | First come, first served. For you: what asks once and waits must count as held (292983a) |
| A model is parsed once, with every mesh's triangles, and shared for up to 10 s (bab2e9a) | Points, surface and the shaft's measuring each read and parsed the same files | Parsing only what each needs: then it can't be shared. The price: more memory for those seconds, not measured |
| What somebody wears is looked at for two people a frame (e8afe73) | It goes over all their models, and in a crowd everybody was asked for in the same frame | The rest get what was last seen, so other clothes can be noticed later than after half a second when more than about 60 people are asked for at once |
| Nobody outside sees a skin that is still being read (04a850f) | Its points are being filled in on another thread | Letting readers check `Done`: some had forgotten to |
| For somebody with a saved Penumbra collection the ghost's bare hands are asked for by character (382efd8) | `GetCollectionForObject` names the saved one, though a temporary one comes first when they are drawn. By Penumbra's source | Asking by character for everybody: that reads the character, so it has to be on the game's thread |
| Who is with whom in a frame is in one place, `Scene`, published whole by one maker each and asked by questions (b2e9b68, d2d5ec4) | The arms, the hands and the holds of stage 4 all ask who is in a DPS, kissing or carrying. This way they are handed `Scene`, not `Plugin`. `dpsNow` alone was used in 45 files, many with a loop of their own | Waiting with it until after stage 4: those classes would have reached back into `Plugin` for it and been changed again |
| When each of these facts is made, and who sees the last frame's, stayed as it was (b2e9b68) | The step was to change names, not what is seen | - |
| Whose legs are held and which bones the hands have posed are asked of `Scene` but not published (67d31e5) | Both change while the bones are posed: a stance asked for before the kiss is posed is the last frame's, after it this one's. A copy would answer otherwise | - |
| In GPose, who a copy was made from is asked of Penumbra (920aa5e) | Two people with one name got each other's settings, hands and DPS | Comparing home worlds: a GPose copy has none (65535). Without Penumbra it still goes by name |

### `Presence.Acts` is off

- `Presence.Gone` and dropping on a zone change work but are switched off by `Presence.Acts` (`Presence.cs`, 46ca094). Until then they are only counted and logged. Logging out and loose bodies do drop.
- **Why:** somebody wrongly called gone would lose what is theirs.
- What was checked, what wasn't, and how to switch it on: [architecture.md, section 10](architecture.md#10-switched-off-presenceacts).
- **For you:** don't rely on `Gone` yet for something that must happen. Tests that count on it set `Acts` themselves.

For you:

- `Presence.Has(address)` says that somebody is there, not that it is the same person. `Presence.Number(address)` tells one from the next.
- A copy let go of still counts as there until it is deleted, 0.3 s later.
- Whoever stands in for whom in GPose: `Presence.CopyOf`, `IsCopyOf`, `OriginalOf`. Never compare names.
- Fields where dropping would come too early (handed on after somebody has gone) or where more ends than an entry are in `byaddress.txt` under their reason.

## 6. Our own game objects

Commits 6bc9518, bfb154e to 2a994e3, 61a405a to 3f23d2e, `OwnObjects.cs`, `OwnObjectsGame.cs` and `LooseModels.cs`, suite `tests/OwnObjects`.

| Decision | Why |
|---|---|
| Another address in our slot means ours is gone. It is never followed as "moved", nor hidden or deleted | It is somebody else's by then |
| Loose models are hidden at once and destroyed 0.3 s later, once they have finished or failed loading or are 6 s old, and only if the world still lists them | They used to be destroyed at once in several cases, also while loading |
| A model the world no longer lists is forgotten, not freed | The game has freed it |
| Characters are deleted at the end of the bone update, loose models in the framework tick | The first is known to be safe with Customize+, the second is the known way for such objects. Moving loose models into the bone update too was turned down as one unknown more |
| Turning the plugin off also removes actors and the test copy | Nothing looks after them while it is off |
| Who makes a character gets an `Own`, not an index and an address (c298b00) | Each feature compared the two by itself, and in its own way. Now one place says there, going or gone |
| Once seen gone, an `Own` stays gone | The next character in that slot is at the same address. Without this the old one would seem to be back |
| A Penumbra collection and a look's files go only after the character (52bb42f) | It is still drawn with them for 0.3 s. And Penumbra fills a new collection in its next tick: one deleted before that gave "no cache exists" |
| When Penumbra has started again an actor's look begins anew from its mods: collection, mods, lent animations, one redraw, then what Glamourer and Customize+ do (b3a947a) | Everything made in Penumbra for a while is gone with it. The way a look is first put on is there already and does it all in order. The price: all actors' mods are given in the one frame after Penumbra is back. How long that is with several isn't measured |
| An actor then gets our collection even if somebody else had given it a temporary one (b3a947a) | That one is gone as ours is. One given to it for good is under ours, as it was |
| After Glamourer or Customize+ only their part is put on again (0d0e7af) | Penumbra still has its own. A collection somebody gave the actor since is left on it |
| The first look at whether an actor still has its collection is never skipped (2d3d9c6) | It is the only one that gives it back. Glamourer starting within about a second of Penumbra, as when both are updated, had left it out |
| Copies are only linked again to whom they're a copy of, not redrawn (27ec39c) | Penumbra keeps that link in memory only. Whether they keep the mods shows at their next redraw |
| Glamourer's and Customize+'s start is taken from Dalamud's list of plugins (0d0e7af) | Customize+ doesn't say it itself. One way does for both |
| `OnceGone` waits for everybody let go of so far, not for one character | One collection can be on several stand-ins. It costs at most a moment more |
| What is under a copy is written only on the game version it is known for (e85ac5b) | They are bare offsets. On another version they may be anything, and wrong footsteps are the smaller harm. Which version they were found on wasn't recorded, so it is the one of the day of the check, 2026.11.25.0000.0000. On it they lie inside the character's `MoveController`; what they mean there wasn't looked at again |

| The phone's light goes the way a loose model does, in the tick (c1505f0) | It was destroyed at once while the windows were drawn, after a look at memory the game may have freed. It could have gone at the end of the bone update, as characters do; that was turned down for the reason it was for models |
| `LooseModels` is a class beside `OwnObjects`, not a part of it (93bcf64) | It has to know looks, and through them props and Penumbra. The owner of what is in the world shouldn't |
| `ObjectAt` refuses a loose model's body (86a0ab0) | It isn't an object of the game's: any virtual call on it jumps through null. A type of its own for such addresses was put off until the props are taken out (6.4), as they go round as plain numbers |
| No locks around loose models and stand-ins (6a7d3b9) | All of it runs on the game's thread, unloading too, because `CanUnloadAsync` is false. `Presence.OnThread` stays in their place until a release has shown no line of it. The lock in `OwnCharacters` stays until that has been seen |
| Making a model or light ends what still waits at its address (1e71ce5) | Otherwise the new one would be destroyed in the old one's place. The same rule as for characters |

Known limit: characters are made in a fixed store, so somebody else's can get the same slot and the same address. That is noticed only if the slot was looked at while it was empty, which every bone update does. Another one of ours in the slot is always told apart.

For you: a loose model goes when nobody asks for it any more, a character with `ownObjects.LetGo(own)`, a light with `ownObjects.LetGoOfLight`. A stand-in is shown through `ShowStandIn`, never by setting `IsVisible`, because it can first be drawn with another's model (7744302, d0f706f).

## 7. Drawing in the game's picture

Commits a231244, 2fba1f8, 1c3ccec, 1ec35e3, and step 3.3 (0ba9726 to 4578582). `OverlayGate.cs`, `OverlaySwap.cs`, `Overlay.cs`, `OverlaySlots.cs`, suite `tests/OverlayGate`. How it works: [architecture.md, 5.7](architecture.md#57-the-drawing-gate).

| Decision | Why | Turned down |
|---|---|---|
| One gate for all of it: `GhostHostReady(now, PictureFor.Preview / Effect / Look)` | Whoever had switched the previews off because of crashes still got the graphics hooks through the grab key | - |
| New setting `DrawInPicture`, default on: previews, smoke, pours, drunk screen | One switch that really turns all of it off | Only a gate without a setting, or only a setting |
| With both previews off, hands on objects and prop placing use the game's collision | They work without graphics hooks, a little less exactly | - |
| Four failures in a row turn drawing off until the next start or "Try again". A setting is never written | It used to switch the two preview settings off and save that | - |
| If the game closed while we drew, or within 300 frames of new drawing, the next start has it off once | A driver can fall over some frames after the call that caused it | - |
| The graphics hook is made once and stays until unload. One exception (a0ab073): the game has another picture whose function is another | Taking them off while running brought an earlier crash back. In the exception the old hook is never called by the new picture, so staying would mean that nothing is drawn until the next start | Removing them when idle; counting calls in flight |
| Only `OMSetRenderTargets` is hooked. Dalamud tells that a frame is over and that a resize comes (d7f25f3) | RivaTuner, Steam and OBS sit on `Present` and `ResizeBuffers`, and a hook put over theirs in the middle of the game goes badly. Dalamud is there from the start. Upstream's finding (a559cfa) | Upstream's code as it is: `Overlay` had been rebuilt here |
| When Dalamud tells of no frame, the tick ends it: after five ticks, then every tick (63fa819) | One missed call would leave drawing off, and ending only one frame in five would flicker | - |
| A failed renderer is taken out at once and disposed of on a worker | No waiting inside a frame | - |
| A mesh the card can't take stays out for as long as it exists. The rest goes on | One bad mesh should cost one mesh | Trying it again every frame |
| Smoke that can't be set up rests alone for 30 s (41f3aaa) | It took all drawing with it, and after four times drawing was off until the next start | - |
| A slot for each kind of thing drawn, and one method that says whether anything is wanted (53d648c) | The hooks named 18 members of `Plugin`, and "is there anything" was written out three times: a kind left out of one was never drawn, or never went | - |
| Each frame brings the camera it is seen through, taken on the game's thread. One without isn't drawn (dcf294e) | The graphics thread read the game's camera while the game was already on to the next moment | Reading it in the hook |
| Another swapchain is looked for in a step there is, every frame, by comparing addresses (a0ab073) | It costs two compared addresses, and all 210 step names are used | A step of its own |
| The new `GhostMesh` for each solve of the hand preview stays | It is published and held by several readers, so it can't be lent and filled again | `Spare`. To be looked at with the preview, 4.6 |

Previews the old version switched off by itself can't be told from the user's own choice. They stay off until switched on by hand.

## 8. Structure and way of working

| Decision | Why | Turned down | State |
|---|---|---|---|
| `Plugin.cs` split into `Settings.cs`, `Migrations.cs`, `Commands.cs`, `Frame.cs`, `Unload.cs` | Every step collided in it | - | done, 860ce2c, f5d67a1 |
| Nested types and static methods of `Plugin` are `internal` (88ee0a3), and `Globals.cs` has `global using static GrabbySlappy.Plugin` (9992aa7), since e7d8442 also `SoundEngine` and `SoundClips`, since a6f12aa `Skeletons`, since 37bf362 and 0194564 `SkinLibrary`, `MeasuredBodies` and `PenisMeasure`, since 7f26918 to feadfb2 what everybody borrows, since 27768bf `PictureView`, `PictureFrames` and `DrinkColour`, since 0075f30 `GripWork`, since c7c3eb3 `SkinNow`, since fe11a9c `FacePoses`, `ExpressionPreviews`, `IdleExpressions` and `TongueRig`, since 5b08e684 `Arms`, `Sided`, `JsonNumbers` and `WarmList`, since dd37b9f5 `LookKeys`, since 4432efd3 `DrawnModel`, since d6351efe `BoneShape` and `FingerShape`, since cc003276 `FaceBones`, `ExpressionStyles` and `IdleFaces`, since fc238547 `FaceSaid`, since 722efae4 `SignTables` and `SignText`, since 0c7e0dc7 `KeptFluid`, `KeptStore`, `KeptOwners`, `KeptAnchors` and `CumFloors` | A class taken out of `Plugin` sees no private member. The built code is otherwise the same | - | done |
| Consts and static fields stayed private | The step covered types and methods | - | open those you need when you take a class out |
| Files become classes in place: same file name, same order of methods | Git can still merge, and a move can be read as one | New files per class | rule for stages 3 to 7. Not for `Skeletons` (a6f12aa): its parts came out of ten files, so it has three new ones. Nor for the skins (37bf362, 0194564): four files held them together with what is worked out each frame. What props give off (27768bf) has new names, `Prop...` for `Rp...`, because each file became a class of its own |
| A move and a change are separate commits | A tool can check a move | - | `dotnet run --project tests/Structure -- moved [<commit>]` |
| Counted limits that only go down: `Plugin` fields, fields used in other files, partial files, `HookFromAddress`, `Task.Run` (these two also outside their owner's file, where the limit is 0), address casts; since add12c1 also open fields, a window's `plugin.`, game structs in windows, long methods, functions handed in, names of a higher layer | So the refactor can't slide back | - | `tests/Structure/limits.txt`. Raising one takes a commit of its own that says why |
| Constructors take concrete classes or functions | The order of work is what matters here, and events hide it | A container, interfaces with one user, an event bus | rule |
| Logic without game code goes into its own class with a suite | It can be tested without the game | - | `FrameSteps`, `OverlayGate`, `OwnObjects`, `SettingsStore`, `StandardMovement`, `SharedClimax` and others |
| One table for everything that ends: `Stops` in `Unload.cs` | Unload, off and logout each had a list, each missed something, and their orders contradicted each other | - | done, bfae7e8, 633bd16, c6ffb2d |
| Order of the frame doesn't change, it is only written down | Many comments explain why something runs before something else | Rearranging it | `tests/FrameSteps/order.txt` |
| Comments that explain a crash or an odd choice move with their code | They are the only record of many fixes | - | rule |

In 633bd16 some parts got another place in the stop order, because the three lists disagreed. The commit message names each. If something odd shows up on unload, off or logout, look there first.

## 9. Settings store and migrations

Commits 20771e8, c7bc930, 3ced138, fc2b0d6. `SettingsStore.cs`, `Migrations.cs`, suite `tests/SettingsStore`.

| Decision | Why | Turned down |
|---|---|---|
| Written one second after the last change, ten at most after the first, by a worker, to a second file that is then swapped in | Every `Save()` wrote everything at once on the game's thread | - |
| Written at once on unload, on logout, before another character's sync code takes over, and for a new sync code | These must not be lost | - |
| Dalamud's `SavePluginConfig` and `GetPluginConfig` are no longer used, not even on unload | The plugin has a Newtonsoft of its own beside Dalamud's, so Dalamud's doesn't see `JsonExtensionData` and would drop unknown fields | Using `SavePluginConfig` on unload, as first planned |
| The text is the same, byte for byte, as Dalamud's | Older versions read it. One exception: four values of `LeashSkinLook` that were marked as never saved are no longer in it | - |
| Unknown fields are kept in the file (`Settings.Unknown`) | Going back and forth between versions loses nothing | - |
| Settings that can't be read stop the plugin from loading | Going on with new ones would write over the old | - |
| Version stays 51. New one-time migrations go by name into `Migrations.Named` (empty so far), and `Settings.Migrated` remembers them | Versions 49 to 51 meant different things here and upstream | Counting on from 52 |
| Migrations save once at the end, with a copy as `settings_before_<version>.json` | Up to about fifty saves at an old file's first start | - |

For you:

- Unknown fields are kept at the top level only, not inside a saved pair or preset, nor in the sync file.
- A named migration must do no harm if it runs twice: an older version that saved in between can drop the list.

## 10. Behaviour decided along the way

How sure each fix is stands in `fixes.md`. This table is about the rule that was chosen.

| Topic | Rule now | Commits |
|---|---|---|
| Standard movement | One owner, `StandardMovement`, asked once a frame with all reasons (`StandardWhy`: following, carrying, phone, fight). A new reason is one enum value and one line in `StandardWhyNow` | e18a77c |
| Giving legacy movement back | Only with its character logged in, and read again 1.5 s later before the note is cleared. `LegacyWasOnOf` (new) notes whose it was | 4e82f46 (#48) |
| Fight keys | A fight takes your keys once somebody is in it with you, not when you ask | 0de2315 |
| Steps inside "phone" | Held faces, test copy, actors, crowd, alignment and movement are steps of their own, in the same order | 82af79b |
| More than 500 auto pairs' choices | Plain ones go first, then ones that refuse nothing (said in chat). A refusal is never forgotten, so the list may grow | 762e9f1 |
| Saved answers for Animation Sync | Handled by the same rule as Pair Emotes' | 13cbaa3 |
| Older IPC calls | `Dps.TurnOn` and `Dps.Pose.*` do nothing when called from another thread | 13cbaa3 |
| Leash looks | Written off the game's thread. The old look stays until the new one is ready | 7c33e1d |
| Shaft length | Whoever needs a shaft's joints as drawn asks `ShaftJoints`. `ShaftsDrawn` measures each frame how much longer Customize+ draws it, used in the next frame | 4bbf0d0 (#113) |
| Turned off in GPose | Your DPS settings from before GPose still come back when it ends | fc2b0d6 |
| Turned off or logged out | A DPS, strokes, kisses, mouths and carries are over at once, not when their makers run again. By reading: a kiss still eases out in the 0.5 s in which the bones are still posed after turning off, and its sound may be heard | 2bc0a36, 68e74d5 |
| A flood's stream that gets too long | Loses its oldest points, not the newest | 48e9183 |
| A chosen face in a DPS | The maintainer's rule: it wins with "Play in emotes" on, or with reactive faces off; else the DPS's own is worn. Only a face that was picked counts, and with something in the mouth nothing changes. A pair's DPS face stays unless their state says that the switch is off, as on isn't sent | c4046b02 |
| The toys' stop key while you type | It counts with Ctrl or Alt, or as a key that types nothing (F keys, Pause, the mouse's side buttons). A letter, Shift, Enter or an arrow is only typed: a plain letter turned the toys off with the first word in the chat. The Stop button and `/slappy toys stop` always work | 211172cb |
| Whose Honorific title it is | Ours only while the whole of it is as we sent it. Honorific names no owner | b5e73e40 |
| Somebody drunk who is no pair any more | Sobers up as anybody. In GPose it wears off nobody | 77f807b7, 136ea1ee |
| The ghost of the hand under the mouse | Has a poser and a skin of its own. Nothing is put back after it | 839fd52a |
| Logged out | Your belly is empty too: how full it is belongs to the character, not to the session | ed2f715c |

## 11. Work per frame, files and log

| Decision | Why | For you |
|---|---|---|
| First runs of the UI steps share 8 ms a frame (`FirstRuns`, a2ed58f) | They all landed in one frame | Order is kept. The tick, the bone update and turning off aren't spread |
| The first save is warmed up by making the text once, off the frame, from a copy read from the file (f3fb6c8) | Newtonsoft writes a getter for every setting the first time it runs. Compiling our own methods ahead doesn't reach those | Not your live settings: the game's thread may change them meanwhile. Not new ones: types that are only in filled lists wouldn't be met |
| The camera's collision is looked for as we load, not by the first phone (2f16f9b) | It is a search through the whole of the game's program | If a game update breaks the signature, its warning comes at every load, also for who never takes the phone out. The phone then works with the collision on, as before |
| For the first look on an actor only Dalamud's side of the calls is warmed up, on a name of our own (`WarmGates`, 3d3457c) | Other plugins must be asked on the game's thread, and a real call would do something in them. By what was measured outside the game Dalamud's side is a few ms, so most of the freeze is expected to stay | The three calls to Penumbra weren't spread over frames: no measurement says yet that it would help. The actor isn't drawn until they are through, so it could be done. The log now has each call's time (1d188cc) |
| On hover only the Penumbra collection is asked on the game's thread, the files on a worker (`ModPaths`, 37b54c2) | It was asked file by file | Penumbra's calls by character read the character's memory, so they stay on the game's thread. They are the way back when the collection can't be asked |
| Lists needed for a moment are lent (`Spare`) | Less garbage every frame | Never keep a lent one past its block. What `Rig.LooseLinks`, `HairChains` and `Spare.Same` hand out is shared: don't change it |
| Weapons are noted when a body's pose is first asked for in the bone update (`FirstTouch`, 417fd82) | Everyone's were looked up every frame | A new step that moves a body before `Pose` was called for it must call `FirstTouch.Of` first |
| The place of Customize+ in the render order is looked at ten times, again when a plugin comes or goes, then once a minute (`OrderLooks`, e2fd464) | Once a second for ever was too much. Never again would miss a hook that is turned on later | - |
| `tests/Garbage/garbage.txt` holds the most each step may leave behind | So it can't grow unseen | Run `-- write` in the same commit when you take a step out |
| Files the game loads go through `WrittenFiles`: written beside, then renamed (a7eb5a9) | A crash left half a file that was then used for good | - |
| The sound output is opened as the plugin loads, and again as soon as it is gone, not by the first sound (bc858c3) | It is opened off the frame now, and what is asked for meanwhile is dropped. So the first sound would always be lost. Playing it late was turned down: a slap that sounds after it was seen is worse than none | Nothing to do before `soundPlayer.Play` |
| The short clips are read as the plugin loads, the voices and the DPS's sets when somebody is first in it (bba1f67) | The same: each take of a slap or an impact has its own first time. The long ones would keep 143 MB in memory. The price of the short ones: [performance.md, 2.6](performance.md#26-sound) | A new short clip is read ahead by itself |
| A clip that can't be read is tried again after a while (bba1f67). It was left out for the session before | An error never switches something off for good (rule 6) | `ReadOnce` is gone: use `ReadAgain<T>` |
| Our output moves to another device at once the first time, then after 3 s, longer each time, up to a minute (df4c52d) | With sound of the game's process on two devices, ours is always on one of them, so the other one always looks like the place to go | - |
| The reverb rests once its tail has been below -90 dB for as long as anything takes through its delays (91f3515) | It was worked out for every sample as long as there was an output | What is heard stays the same to the sample, and `tests/Sound` holds it to that |
| A glass's ice is settled on another thread, begun when it is first asked for, and hidden until that is done (bbafef2) | Settling is 360 steps at once and held the frame up. Where it lies and how it moves stays as it was. The price: ice switched on in a glass already in the hand comes a frame or more later. In one just taken that falls into the 0.22 s it grows in | A prop's ice is only there once `Settling` has completed. After unloading has begun it never is |
| Which way round a hand has a rose or a lighter is still looked for in one frame, but each way stops once it can't win (`atMost`, 76ea337) | The choice is the same, with less work: 300 made-up holds compared. Trying fewer ways would have changed how things lie in the hand | If it is still too slow in the game, spread the search over frames or do it beside them. Don't try fewer ways |
| The warm-up compiles generic types made with plain numbers, addresses and enums ahead too (cf64ca6) | No assembly has them compiled, so the first use did it in the frame | Nothing to do for a new `Dictionary<nint, float>` |
| The preview of a hand on an object keeps what it has while nothing changed (f7cfba5): a look that sees the same gives the same spot, and a plan stands until the spot, you or your free hands change, or for half a second | Each look made a new spot object, and spots were compared by reference, so both hands were planned anew every 50 ms with nothing moving | "The same" is 2 mm and 1 mm more for each metre from the camera (`LeanClose`), a guess: how much a still look wavers in the game isn't measured. The price: with a slow mouse the ghost moves in steps of up to about 7 mm, and while you stand still it follows changes in your pose only every half second |
| That preview plans one hand a frame (`LeanChoose`, f7cfba5) | Both in one frame were a good part of its cost | The first preview comes one frame later. Not asked for during more than three bone updates, it begins anew (8e5f41e), so a hand is never shown where the mouse was before |
| Planning a hand tries the ways with the least against them first and stops where none can win (f7cfba5) | Fewer arms are tried and the choice is the same: 290 plans compared to the last digit. Trying fewer ways would have changed where hands lie | What you add to a way's cost goes into `Dear` too |
| A photo is saved first and copied to the clipboard after (5f3c80c) | Both are read off the card while a frame is drawn, and none is drawn while we unload: the copy's wait would have held the file's up | The clipboard has it a little after the file |
| Unloading waits for neither of the two (9528fe0) | The wait could only run out: Dalamud writes the file with the next frame, after we are gone. The plugin's word that the photo was saved is lost then, the photo isn't | The picture isn't disposed of in that case, since Dalamud still reads it |
| The settings' writer writes `Surely` (31648b4) | A save begun between `background work stopped` and the row `settings store` would have been dropped, and nobody would have written it again | - |
| Tracing goes to `Log.Trace(area, text)` as information, with logging on. `Log.Warning` is for what didn't work (e39aab4) | Real warnings were lost among tracing | Look for tracing at INF, not WRN |
| What may leave the PC is decided where a line is written, by the type of each value (`LogLine`, aa62b09) | Taking names out of finished text misses the ones nobody thought of. This way something forgotten is hidden, not told | `(hidden)` in a support log means that a value wasn't marked. Mark it, if it may be told |

## 12. Removed code

Decided: only code that could no longer run goes (never called, switched off by a constant, or a value that only ever had one content). Three exceptions: the developer tools, the old arms, and the eyes on the phone (off, but the saved field could turn them on). Settings of removed code stay in the file, unread.

The list, with commits, those settings, and what was kept although it looks dead: [fixes.md](fixes.md#removed).

## 13. Open upstream pull requests

Heads as read on 2026-12-25. If a pull request has a newer head, read what is new before porting. Whatever landed here must be left out when upstream is ported later.

### Landed

| PR | Author | Topic | Commit | Different from the author's version |
|---|---|---|---|---|
| 111 | CalandraH | A hand on somebody kneeling no longer lifts them up to 12 cm | 18e2bb6 (head 681b9df4) | Nothing |
| 110 | CalandraH | Cum lands on the body as drawn | a25f3c4, bca6342 (head aa7e95d3) | Customize+ was already in the surface here, so the reported fault wasn't found by reading. What it fixes here: shots at your own face with the head hidden in first person, the first frame of a pull-out, lag on fast movement. A hidden bone goes by neither measure, where the original line would have used the lagging one. Face, eyes and the kept place follow it too. New `DrawnBone.cs` with a suite. What lay on the head still slid as first person ended: put right in d30ea9f3 and c121d3ee, in `SkinNow` |
| 62 | fakegoober | Leash and fight your own actors | 4daedb1 (leash), 907744f and aa43b20 (fight) (head fdfeb037) | Two parts. Leash: the same three places, carried over by hand. Fight: a class `FightSparring` in place of loose fields. One sparring partner at a time. One that is carried or in a DPS is refused, said in chat. The fight ends as its actor is taken away. A fight with pairs isn't won while an actor in it stands |
| 95 | ginqueerjay | Customize+ spacing on a soft shaft (`PenisSoftTransfer`, off by default) | 4fb0444, b65a8cc (head bf3bcf59) | A class of its own (`SoftSpacing.cs`). Offsets go on before the shaft swings, so it is kept off legs and balls with them on. Taken off in the very last bone step; if that fails, the spacing pauses. Not part of presets. `pst` is also sent in GPose. The profile's text is read again when it is another one or every 5 s |
| 114 | Nyotee | Slap fights: both hands at once, a click waits up to 0.6 s | 0773371 (head 12b546b7); 2531ca0, 5ba4b44 and 51dea60 fix what was found with it | See below |
| 109, statuses only | AdysonLN | One of 14 fixed lines over your name, seen by your pairs | 42e9fb2 (head 3bf8fcac) | See below |
| 115 | Nyotee | Support log: the last three sessions, one file to send | aa62b09, 65c922e (head 9ef4ae9c) | See below |
| 116, the mouse and a hand DPS only | Nyotee | The mouse neither takes nor lets go of a hand that strokes in a hand DPS | 441286c (head c6f852a0, its f7ed86e and fe7212e); 6976d59 fixes the same for an actor's hands | See below |

All eight are checked offline or by reading. Of 111 and 62 the main case was also seen in the game, by script ([testing.md, section 8](testing.md#8-checked-in-the-game)); the other six weren't.

What is different in #114, and why:

- **One slap at a time was a rule of upstream's owner.** The maintainer decided for two hands at once.
- **The mouse still turns a click into a grab after 8 px**, not 24 as in the pull request. Decided by the maintainer.
- The queue is a class of its own (`SlapQueue.cs`), in place of the field `slapNextAt`. It knows only which click goes when. What is asked before one goes is in `Interaction.cs` (`SlapAllowed`, `SlapStillMeant`).
- **A click that waited is asked about again as it goes:** Touch, them still there, duty, GPose, combat, whose hands they are, and that hand taken meanwhile. As the pull request had it, the "no touching" check was skipped. It goes to where they are by then. Letting go of everything, turning off and unloading forget it.
- A click keeps its exact spot, and a short touch that no hand can slap still does nothing.
- Both ways of picking, points and surface, leave out your own arm in the middle of a slap, and the holding arm for the first half second of a grab (`ArmsNotThere`). By the letter the pull request would have hit your own arm.
- A second hand's slap on hair takes the lock under the mouse, as a press does.
- The sync text is unchanged: a slap was already sent for each hand.
- **The chest's turn belongs to the slap** (`SlapSwing.Turn`, `6b82865`), not to the person. As the other hand sets off, the turn grows no further and goes back with the first slap's own swing, which has it at 0 by the hit. Turned down: a turn per person that fades out over 0.15 s. When the second hand comes late it would last past the hit, and turned before the arms are posed, it would no longer carry the slapping arm, whose palm would then jump.
- What follows from it: the arm the body turns with is posed first, then the body turned, then the other arm, from its shoulder as turned. Keep that order when you change `ApplyHandSet`. A slap that sets off while the other hand is still there, on its way home too, turns the chest not at all.

What is different in #109, and why:

- **Only the statuses.** The counts as Honorific title and the notice for a failed hook are left out: see "Not taken".
- **Two switches for others' statuses:** `ShowStatuses` (on) and `ShowAdultStatuses` (off). Auto pairs, whom nobody added by hand, have statuses too, so 18+ ones have to be asked for. Your own is always there, and pairs are told of it whatever your switches are.
- **The window says that a status is not consent.** It changes no permission, on neither side. Don't let anything read a status as one.
- Everything sits in one class ([architecture.md, 5.12](architecture.md#512-statuses-over-names)). It is never saved, and a change of character takes it off.
- It is received as a part of its own, runs its step with the plugin off, and an error on a name plate is logged, once.
- `/slappy status <name>` wants the whole name, or at least 3 letters that only one status begins with. So a short word can't pick an 18+ one by accident.
- 18+ ones aren't for Lalafell: not picked, not shown, not sent.
- Sync text: `"stl":n`, the place in `StatusLine.All`, only while one is on. 0.1.1885 ignores it. A number this version doesn't know is none. **The list may only grow at its end.**

What is different in #115, and why. The maintainer took it on the condition that names are hidden. It was written anew on today's files.

- **No names, codes or paths**, also not in error texts and in the lines that were there before. People are "you", "pair 1", "NPC 2", "actor 1": the same one within a session, maybe another in the next. How: [architecture.md, 5.13](architecture.md#513-the-support-log).
- **Of an error only its kind and where it came from.** What it says may hold a path or a name. Dalamud's log has it whole, as before.
- **The export replaces sending the settings file**, which has the sync key in it (see #19). So it says which settings differ from their defaults, by a list of 581 that may be told. No key, code, pair, folder or typed text is on the list. A new setting stays out until somebody adds it.
- **Of a command only its first word**, and only if it is one of ours: what follows may be a name or a key. `/slappy mark` puts in a number, not the words typed after it.
- **A class watches and tells what begins and ends**, in place of calls in every feature. No field for it in `Plugin`.
- **On the disk within a second**, not five, so that a crash loses less. The crash note names the session's file.
- **Freezes and slow steps are in it with logging off too.** Dalamud's log has them only with logging on, as before.
- Not taken over: lines for quick bar presses, for permissions in a pair's context menu, for a refused kiss and for props in hand, and lines of their own for the start and end of a fight. The watch does say that you are in a fight.

What is different in #116, and why. Only this part is in: it is a bug that `main` had too, and bugs found on the way are fixed ([2.5](#25-bugs-found-on-the-way-are-fixed)). The rest of the pull request: "No decision needed or none yet".

- **A press with the busy hand's button is the normal grab, without a hand.** The other hand isn't sent instead: each button has its hand. A click slaps at once, without a hand. With both hands asked for and one of them busy, none goes.
- **Which hand is busy goes by whose hands they are** (`DpsHasHand(who, side)`), so an actor's stroking hand isn't taken for yours.
- Nobody walks over for a busy hand, also when it is the free hand that would take their other one (`HandForTheirs`). Walking over ends if a hand DPS takes the hand on the way.
- Letting go of everything and the end of the DPS still let go of it. The hand lock switched off doesn't.
- An actor's hands were in two sets, one of the DPS's and one of the mouse's, and the first grab put one in place of the other. They are one set now (`ActorHandsTogether`). The pull request doesn't have that.

### Will be taken (planned, not on `main`)

| PR | Author | Topic | How |
|---|---|---|---|
| 103 | arandommug | Hide NSFW options | Rebuilt, off by default. Adult options go out of sight; permissions, questions and stop buttons stay visible. While it is on, DPS, undress and toy requests are declined by themselves. How others are shown doesn't change. Comes with the windows (7.3), after `Consents` (5.4) |

### Not taken

Where no reason is given, none was recorded. "Useful to know" is from reading the code, for whoever takes the idea up again.

| PR | Author | Topic | Outcome | Useful to know |
|---|---|---|---|---|
| 109, titles and hook notice | AdysonLN | Counts as Honorific title; notice for a failed hook | The maintainer wants the statuses only | - |
| 108 | AdysonLN | Effects under the game's UI | It was to be taken only if effects are seen to cover the UI. On c4f2c2b the drunk screen didn't, neither at its usual moment nor by the way back | Effects are drawn after the nameplates and before the rest of the UI (`overNames: true` in `HandPreviewNative.cs`); when a frame has no such moment, onto the screen itself. One PC, no upscaling. Ghost, smoke and pour go the same way but weren't looked at against a window |
| 16 | Kaori76Vale | Sync, auto-pair and touch off for new installs | New installs go on connecting and pairing by themselves | Two parts of the pull request already held here: with sync off, no auto-pair questions go out |
| 19 | Kaori76Vale | How the sync and dev keys are stored | Not taken | It uses Windows DPAPI. As written, sync wouldn't work under Wine or Proton, and going back to 0.1.1885 would mean a new sync code. With the support log (#115) nobody needs to send the settings file, key included, with a bug report |
| 105 | arandommug | DPS presets per actor | Not taken | Loading a preset by itself also clears the posed pairs (`dpsPose`), so settings and pairs would have to be loaded separately |
| 79 | xxv0idxx | DPS with somebody knocked out | Not taken | A beaten actor gets up after 5 s, in a DPS too. `FightSparring.Down` says who is lying |
| 78 | xxv0idxx | Impact play in a DPS | Not taken | Permissions of a new feature will belong in `Consents` (5.4) |
| 80 | xxv0idxx | Choke | Not taken | Built on the arm that is gone. Measuring the neck from the skin (`NeckRing`) is a useful piece by itself |
| 81 | xxv0idxx | Force grab | Not taken | Other screens would need the limbs' places on the wire. `ReachLimb` already does the bending |

### No decision needed or none yet

| PR | Author | State |
|---|---|---|
| 104 | link-0402 | Already in the base (e4892e6), not work of the refactor |
| 101 | link-0402 | Overtaken: APE's arm is in, as the only one |
| 116, the rest | Nyotee | Stroking a shaft with Customize+ and Live Pose. No decision yet. By reading: 4bbf0d0 (`ShaftsDrawn`) already makes a stroking hand go by the length as drawn, from base to tip on purpose, and APE's grasp goes by the thickness ring by ring. The pull request also takes out "Thickness", which is a saved setting, an IPC field and a word of the sync text: that can't go. Still to be looked at in the game: the thumb on a thin shaft, fingers standing off with a hold of the mouse or in GPose, a soft shaft that the hand misses |

## 14. Planned, not done

**None of this is on `main`, but for `SkinNow` (4.0), `Arms` (4.1), and `Contact` and `Tube` (4.3) of stage 4, `Scene` of stage 5, the state's writers that are handed their settings (7.1a), `IpcGates` (7.2a) and the test for the layers (7.4a) of stage 7, and `CameraZoom`, `CameraWay`, `PovHead` and `CammyFreeCam` (6.3b), `HeldPlayers`, `ActorLooks`, `ActorAnimations`, what everybody borrows (6.5a), the faces' tables (6.5b), `Voices`, `Plaps`, `DpsSounds` and `Tally` (6.5c), `PropModels`, `LooseLooks` and `PropPack` (6.4a), `Grips` (6.4b), what props give off (6.4c), `PropFaces` (6.4d), `SurfaceLook` (6.4e), `ToysOnBodies` (6.4f), `Sounds` (6.1m), `Crouching` (6.6a), `LegSolver` and `Leaning` (6.6d), the phone's camera, mouse and photo (6.6h), `OpenMouths` and `OpenHoles` (6.5g), `Faces`, `HeldFaces` and `FacePoseExport` (6.5h), `LineUps`, `DpsSpeeds` and `SceneAligns` (6.5i), `HoleSpots`, `DpsBender` and `TestToy` (6.5j), `StandInFrame` (6.2a), `FluidLooks` and `CumGroup` (6.2c), `KeptFluid`, `Puddles` and `Sweeps` (6.2d), `HandleScreen`, `FingerShape` and `BoneShape` (6.8a), and `SignTables` and `SignText` (6.8b) of stage 6, and `ElbowPulls` (U5) and `PassedOut` (U3) beside the stages.** Names may change. Don't write code that expects these classes.

The layers, the stages and their steps are in [architecture.md, section 14](architecture.md#14-planned-not-on-main-the-target-structure). Decided for them already:

| Stage | Decision |
|---|---|
| Before 3 | Pull requests 114, 109 (statuses) and 115 have landed. 108 was looked at and isn't taken (section 13), so 3.3 doesn't wait for it |
| `Presence.Acts` | Switched on only after a look in a crowd and through a zone change. Nothing in stage 3 may need it, and everything has to be right once it is on |
| 3 | Each step is a move in place first, then the change. A class of layer 1 or 2 gets no `Plugin old`: what it needs comes in as functions |
| 4 | No formula changes while cutting. The flags of `HandHold` stay flags, not one enum: they overlap (`TailDrag` and `Fondle` are set on existing holds) |
| 5 | Text equal to the byte. Consent answers equal to a table of today's answers written first |
| 7 | Settings are passed in instead of swapped, windows have no game logic. Uses of `old.` have to be zero at the end |

## 15. Turned down

| Idea | Why not |
|---|---|
| Rewrite from an empty project | Long without a working plugin, and the tuning is lost |
| Keep the partial class and only tidy files | Nothing stops the next shared field |
| Interfaces per feature, a container, events between features | One implementation each; events hide the order |
| `ActorRef` in place of `nint` | Touches every signature for what `Presence` and `ByAddress` give |
| A switch between old and new code | Two versions of the truth side by side |
| Removing the graphics hooks while running | See section 7 |
| One shared record of "the bones before us" in place of the several there are | It changes what every later step starts from, and Customize+ writes after us. To be looked at again after stage 4, only if frozen poses still make trouble |
| Changing the stacked bone hook (`HookRender`) | It keeps the order with other plugins |
| Working on APE or Aftertouch inside this refactor | They are submodules with their own repositories |
