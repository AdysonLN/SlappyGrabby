# Fixes and improvements

What the refactor fixed, improved, changed and removed. Begun as of `main` at `68e74d5`: stages 0 and 1, the steps of stage 2, what was fixed since, stage 3 and the first step of stage 5; what was put right with upstream's 0.1.1933, up to `0f41bd2`; actors' looks and animations, up to `650cb0d`; what the review of stage 3 found, up to `65404e9`; the arms, up to `62d079f4`; an elbow dragged, up to `ac2c6cd8`; and under [every other commit](#every-other-commit) what props are drawn with, up to `2a8c8d40`, and handles on the screen, up to `f56c7c47`; passing out, up to `8d19a72a`; the camera, up to `37ac9247`; the phone's camera, mouse and photo, up to `7294fcf9`; faces as they are worn, up to `b9c94910`; the signs' tables and words, up to `cc47cb1e`; the liquids that stay, up to `c121d3ee`; and the hands' poser, props, drink and leaning, what somebody plays, the logs' names, the Honorific title, the jiggle, your own toys and the recorders, up to `b9b497af`. Start with [README.md](README.md). The full list of game checks still owed is in [testing.md](testing.md#9-not-checked-in-the-game-yet).

What Slappy (`e81d70f`) and upstream (0.1.1885, `4787f92`, and 0.1.1933, `cc2c698`) brought themselves is not listed here.

## Contents

1. [How sure is it](#how-sure-is-it)
2. [Crashes and hard failures](#crashes-and-hard-failures)
3. [Hands and arms](#hands-and-arms)
4. [Actors, copies and stand-ins](#actors-copies-and-stand-ins)
5. [Skeletons and state kept by address](#skeletons-and-state-kept-by-address)
6. [Props, toys and their models](#props-toys-and-their-models)
7. [Phone](#phone)
8. [Leash, leading, carrying and movement](#leash-leading-carrying-and-movement)
9. [Fights](#fights)
10. [Clothes](#clothes)
11. [Sync and pairs](#sync-and-pairs)
12. [Fluids, climax and shaft](#fluids-climax-and-shaft)
13. [Sound](#sound)
14. [Settings and files](#settings-and-files)
15. [Turning off, unloading, logging out](#turning-off-unloading-logging-out)
16. [GPose](#gpose)
17. [Interface, first frames, drawing](#interface-first-frames-drawing)
18. [Less work each frame](#less-work-each-frame)
19. [Log and tools](#log-and-tools)
20. [Different behaviour a player will notice](#different-behaviour-a-player-will-notice)
21. [Removed](#removed)
22. [Known bugs and limits still open](#known-bugs-and-limits-still-open)
23. [Every other commit](#every-other-commit)

## How sure is it

Each entry has one or more of these marks:

| Mark | Meaning |
|---|---|
| **Game** | Seen in the running game. **Game 2** is build `b897906`, **Game 3** is build `46ca094`, **Game 5** is build `c4f2c2b`, **Game 6** is build `36fe582`, **Game 8** is build `6aadc4c`, all on 2026-12-25 and 2026-12-26. One character indoors, sync off, no pair, neutral props only. |
| **Test: X** | An offline suite, `tests/X`, covers it. It runs without the game. |
| **Reading** | Only traced in the code. Nobody has seen the fault or the fix at work. |

Read this before relying on the list:

- **No reported crash was reproduced.** The crash fixes close paths that were found by reading. None is proven to be the cause of a crash that a player reported.
- "Game" means that the new behaviour was seen working. It does not mean that the old fault was seen first.
- Of the fixes after `46ca094` only those marked Game 5, Game 6 or Game 8 have a game result. After `36fe582` that is one fix, `6b82865`. What was looked at, and how often: [testing.md, section 8](testing.md#8-checked-in-the-game).
- Nothing has been checked with a second player, with a pair on 0.1.1885, on a zone change, a teleport or a logout.

## Crashes and hard failures

### One error stopped all posing until a reload

- **Seen:** hands, props, leashes and faces stopped at once, and the grab key did nothing. Only a reload helped. Copies that were let go of stayed in the world, invisible.
- **Cause:** one `try` stood around the whole bone update, and its `catch` switched the render hook off. The queue that deletes our game objects lived in the same hook.
- **Fix:** `268c397`, `490d782`. `FrameSteps` runs each part of the frame on its own.
  - A failed step is tried again the next frame.
  - A step of the bone update that fails 10 times in a row rests for 2 s, doubling up to 60 s. A minute without a failure resets that. Steps of the tick, of the windows and of the "as drawn" part never rest.
  - The hook is never switched off. The game's own function is called once, whatever happens to ours.
  - The delete queue always gets its turn.
  - Nothing of the frame runs before the constructor is through.
  - While the hands or faces rest, what they left for later steps is emptied, so nothing stale is used.
- **Sure:** Test: FrameSteps. Game 2: `hands` was made to fail for 30 s. Only the hands rested, a copy was still removed, and the hands came back after 31 s. `leash`, `combo keys`, `faces as drawn`, `sync` and `windows` failed one by one without stopping the rest.

### Reads of characters who are gone

- **Seen:** possibly a crash when somebody leaves (teleport, out of range, zone change) while held, leashed, licked or hovered over. The step that read them could also fail. Whether the game faults on such a read is not known. Characters appear to live in memory the game sets aside in advance, but their skeletons don't.
- **Cause:** features kept an actor's address and read it in a later part of the frame, without asking whether anybody was still there.
- **Fix, the base:** `9810042`, `5c4c5a9`. `Presence` answers whether somebody is at an address right now. `Pose`, `MinionPose` and `FacePose` ask it first and return null for who isn't there. `Pose(0)` is null too, where it threw before.
- **Fix, the places that kept addresses:**

| Where | Fix | Commit |
|---|---|---|
| Actors, test copy, leashes, pair copies, being led | `ObjectAt(address)` in place of a cast: whoever is there, or null | `3580ee3` |
| A hand put aside for a grab (`parkedHands`), leading | Let go of when its owner is gone. Nobody gone is led, copied or followed | `e72b4ce` |
| A pair who leaves, also one that holds nothing but a leash | Hands, leash lines and address are dropped together | `6b58a06` |
| Test toy | When it isn't there this frame, nothing of it is left for the hands to hold | `b508457` |
| Licks, queued climaxes, fluid kept on somebody | The gone are left out before anything is read | `6f865bb` |
| Hovering, hand preview, holding hands | Targets kept for some ms are checked before use | `f1bbed3` |
| A held hand's spot in the state sent to pairs | Not worked out from a copy the game took away | `2e5103d` |
| A stand-in's address (`StandInOf`) | Not handed out once the game has the stand-in. Props read it raw, up to one bone update too late after a zone change | `b897906` |

- **Sure:** Test: Presence, Gone, Contracts (`Gone.cs`). Game 2 and 3: you, a copy, an actor, props and the phone were still posed, with no refusal in the log. Nobody actually leaving was tried. These have no offline check: `UpdateLead`'s sweep, `UpdateBeingLed`, the cached hover targets, `SolveHandPreview`.
- **Limit:** `Presence.Has` says that somebody is there, not that it's the same one. See [Skeletons and state kept by address](#skeletons-and-state-kept-by-address).

### Hooks called before they were ready

- **Seen:** possibly a crash while a hook is being made.
- **Cause:** Dalamud's hook is live for a moment before it is returned. The phone camera, the flip camera, set position and set rotation asked their field for the game's function in that moment. The wait that upstream's `HookOriginal` had for this could also spin without end.
- **Fix:** `e0b8b06`, `54c7908`. All hooks go through `Hooked` with a `HookOriginal`. The wait ends after 2 s with one log line, and at once on the thread that makes the hook. Each detour has something to do when there is no original.
- **Sure:** Test: Hooks. Game 2: 10 reloads with the phone out in half of them. The crash itself: Reading.

### Hooks off until a reload, or made again while unloading

None of these was seen in the game. All were found by reading.

| What could be seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| After one failure to hook them, the phone's camera, walking with a pair, or all posing stayed off until a reload | A flag that nothing cleared, or nobody who tried again | Each hook tries again: after 5 s, doubling to 60 s, or after an hour if the game's function isn't found | `4805d35` | Test: Hooks. Reading |
| Possibly a crash after unloading: a hook of the phone's camera left on the game | The windows run on after the hook was given back, and could make it again | None is made once unloading has begun. What is left at the end is given back and named in the log | `4805d35`, `44494b8` | Test: Hooks, StopAll (the order). Reading |
| Possibly Customize+'s spacing on a soft shaft put on a second time, until it was noticed again that Customize+ runs before us | A new hook of ours that couldn't be put in front of it was taken as done | It stays known that Customize+ runs before us, and it is tried again | `4805d35` | Test: Hooks |

Two more were made and fixed within this step, so no earlier build has them: a hook that couldn't be turned off was kept although it was disposed of, and stayed off for good (`0787103`, Test: Hooks); and an unknown address of set position or set rotation was no longer logged (`0787103`, no test).

### Loose models destroyed too early, twice, or after their world

- **Seen:** possibly a crash when a prop, toy, leash or liquid is put away, when its colours are scrolled through, or on a zone change.
- **Cause:** loose models (`RpWeapon.cs`) were destroyed in the same call that let go of them, also while still loading. On a zone change, a logout or an error nobody asked whether the world still had them.
- **Fix:** `6bc9518`. One way out, `LooseAway` into `RetiredModels` (`OwnObjects.cs`): hidden in the same tick, destroyed 0.3 s later, once loading has ended or 6 s have passed, and only if the world still lists the model. While unloading they go at once.
- **Sure:** Test: OwnObjects. Game 2: 682 colour changes of props in 45 s with 2 loose models at most, 40 props taken and dropped at once, 10 reloads. Nothing was left over and nothing crashed. Toy colours, a zone change and a logout were not tried.

**Another one at the same address** (`1e71ce5`). If the game freed a model that had been let go of, and the next one of ours was made at its address before the tick looked, the new one was destroyed 0.3 s later while in use. Making one now ends what waits there. Found by reading, never seen in the game. Test: OwnObjects, for the bookkeeping.

### Our slot taken by somebody else's object

- **Seen:** possibly another plugin's actor hidden, posed or deleted by us.
- **Cause:** for leash stand-ins and NPC copies, a new address in our slot was taken as "ours has moved".
- **Fix:** `6bc9518`. `OwnCharacters` keeps slot and address together. Another address means that ours is gone, and the other one isn't touched.
- **Sure:** Test: OwnObjects. Game 2: 30 copies and actors made and removed, 0 failed, one slot reused. Brio was not loaded, so the case with somebody else's actor was not tried.

### Drawing in the game's picture

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Graphics hooks were made by the grab key alone, even with both hand previews off | Hands on objects and props put down look at the scene's depth, and asked no setting | `OverlayGate` decides for everything drawn or read there. With both previews off they go by the game's collision. New setting **Draw in the game's picture** turns it all off | `a231244` | Test: OverlayGate. Game 2: grab key on a wall with previews off placed a hand and made no hooks |
| The two preview settings switched themselves off for good | Four troubles in a row wrote both settings as off | Drawing stops until the next start, with the reason and **Try again** in the settings. No setting is changed | `a231244` | Test: OverlayGate. The notice was not looked at |
| Nothing told a crash in the drawing from any other | - | `CrashNote` marks new drawing until 300 frames went well. If the game closed before that, the next start has drawing off and says so | `a231244` | Test: CrashNote, OverlayGate |
| An error in part of the three graphics hooks could reach the game | Parts of them stood outside any guard | All of ours is guarded, the game's function is called once outside the guard | `a231244` | Test: OverlayGate (checks the source's text) |
| New graphics hooks could be made while unloading | Windows and tick run on for some steps after the host is disposed | The gate shuts at the start of `Dispose` | `2fba1f8` | Test: OverlayGate |
| Prop placing, pours and drunk screen stayed off for the session after one failure | A flag that nothing cleared | Tried again after 30 s | `a231244` | Test: OverlayGate |
| The game could stand still for seconds after a drawing error | The failed renderer was disposed inside the frame, up to 5 s for each unfinished job | It lets go of the game's pictures at once, a worker does the rest. One limit of 5 s for all jobs. Unloading waits 6 s at most | `1c3ccec` | Test: OverlayGate |
| One mesh the graphics card refused took down smoke, pours and all ghosts | The error went up to the renderer | That mesh is left out for as long as it exists. A lost device still takes the renderer | `1c3ccec`, `1ec35e3` | Test: OverlayGate (Windows' software renderer) |
| A ghost could blank the one after it | The first layer was taken even when it was old | A frame older than 150 ms isn't in the way | `1c3ccec` | Test: OverlayGate |
| A hand's ghost on an object was made anew every frame when it couldn't be made | The failure wasn't remembered | Remembered | `1c3ccec` | Reading |
| A prop's grip that couldn't be worked out was tried again in the frame, and could take the prop step down | `Failed` counted as ready | It gets a plain grip | `1c3ccec` | Test: OverlayGate |
| A ghost, the drunk screen and the look under the mouse could be a frame off while the camera turned | They were drawn with whatever camera the game had by then, read by the graphics thread while the game writes it | Each brings the camera it is seen through, as smoke and pours did. What a window shows gets the camera of the picture it is drawn in | `dcf294e`, `85ee318` | Test: OverlayGate, for a frame without a camera and for the camera handed on. The swimming itself: by reading, not looked at in the game |
| Smoke that couldn't be set up took the hand previews and everything else drawn with it, and after four times drawing was off until the next start | Its part was made together with the whole renderer, and its error went up to it | It is made on its own and rests alone for 30 s. A lost device still takes the renderer | `41f3aaa` | Test: OverlayGate. Not seen in the game |
| Nothing would be drawn until the next start if the game, or a tool in between, put another swapchain in place | The hooks and their swapchain were settled once | It is looked at every frame and gone along with; the hooks and the drawing are made anew only if they have to be. `[overlay] the game has another picture` in the log | `a0ab073`, `4578582` | Test: OverlayGate and Hooks, with made-up addresses. Whether the game ever does it isn't known |
| A resize by `ResizeBuffers1` would have failed while we hold the game's picture | Only `ResizeBuffers` was watched | Both were, for a while. Now neither is: Dalamud tells of a resize (next row), and by its code it holds the buffers itself, so a `ResizeBuffers1` would fail with or without us | `a0ab073`, then `d7f25f3` | Reading. Which one the game uses wasn't looked at |
| Previews and smoke clashed with RivaTuner (upstream's report). Steam's overlay and OBS sit on the same functions | We hooked the showing and the resizing of the picture, over their hooks, in the middle of the game | Only the setting of targets is hooked. Dalamud tells of a frame's end and of a resize. Upstream's fix `a559cfa`, done again in `Overlay` | `d7f25f3`, `b58c091`, `63fa819` | Test: OverlayGate, StopAll (the order). Not seen in the game, nor with any of those overlays |
| The scene's depth texture could go while we draw with it | Nobody held it | Held for the draw. The moment between reading its address and taking hold of it stays | `3ca0ed4` | Reading |
| A hand preview whose mesh couldn't be made was tried again for every pose, without a word | The failure wasn't remembered | Remembered, and an error is logged (`GhostKept`) | `7a95bbd` | Test: OverlayGate, for the remembering |

Game 2 also resized the window and went in and out of GPose with a preview and smoke showing: drawing went on, without trouble in the log. Fullscreen change and Alt-tab were not tried.

### The next start says what was running

- **Before:** a crash left no trace for most players. `CrashTrace.cs` only ran with debug logging on or for the developer.
- **Now:** `695ef3a`, `4395fd4`. `CrashNote` keeps the phase, the step, the drawing section and the last object work in a small memory-mapped file that survives the process. After a crash the main window and the log have one line: "The game closed while Slappy was in: ...". Errors of the crashing kinds go to `crash_trace.txt` in the plugin's folder for everyone, each distinct stack once. Feature and function names only: no characters, no error messages.
- **Sure:** Test: CrashNote (a child process writes and is killed). Game 2: load, unload, reload and a normal quit leave no false message. The message after a real crash has not been seen.

## Hands and arms

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Both hands stayed stretched out into the air after somebody who was moved away at once | With no arm to lay the palm on them, the fingertips reached out however far they were. Nothing asked how far that is worth it | They reach out as far past the arm's length as any hold does ("Let go past arm's length"), then the hand lets go | `2b73112a` | Test: HandPlace |
| With some hair mods on, an arm vanished as its hand touched somebody | A point of the skin came out as no number, and the arm was posed by it | Such a point is no spot | `3b82860c` | Reading |
| Posing your copy in GPose changed the held hand's own finger curls and contact spots | Both shared the same arrays | The copy has its own | `15ba2a02` | Test: HandSet |
| For developers: a hand's readout could show the GPose copy's palm | The same, for the palm's samples | The same | `f99dec1d` | Test: HandSet |
| A placed hand could end about 29 degrees off with its forearm rolled the other way, for as long as it was held | APE's `ArmPlacer` kept the side a roll near a half turn was on even when the other side could have the roll asked for. The first frames of a hold decided it | A side is only kept while the other can't have it either. An arm begun on the wrong side goes round once, in about half a second | Ape `ee9eb54` | Test: Ape.Tests `elbowtests`. Seen in the game before, not checked there since |
| Three different arm solvers took turns, depending on the kind of hold, the body and a setting | They had grown beside each other | APE poses every arm. On measured skin its solver works on the meshes (`ArmHold.cs`, `HandGrasp.cs`, `ArmTold.cs`), otherwise `ArmPlacer` works from the skeleton alone (`PosedArm.cs`). What APE can't do yet is under [known limits](#arms) | `064c834` | Test: ArmReach. Game 2: a hand held on a copy and on an actor. Other holds were not judged there |
| An arm could be written with a number gone wrong | No check at one place | Checked at the three places that write an arm (`WriteArm`, `BendArm`, `WriteArmBones`). The arm stays as the game animated it | `064c834` | Test: ArmReach |
| After one bad frame an arm hung as animated until the hold was let go | The hold kept its eased values, and one that is no number stays none | They start afresh | `7f139fd` | Reading |
| A hand held on skin moved along while your other hand slid along a table or wall | The new arm had no guard for that case | It stays until the mouse has moved more than 2 px again | `03bfa75` | Reading |
| A brief press while drunk was taken as a grab, not a slap | It was measured with the real mouse, but began with the mouse as drawn | Both use the mouse as drawn (`MoodMouse`) | `03bfa75` | Reading |
| A hand resting on a partner in a DPS never went back there after a slap | The slap counted as your own choice to leave | It rests again, 3 s after it set off at the earliest | `03bfa75` | Reading |
| A hand laid on somebody kneeling lifted them by up to 12 cm. Kneeling yourself, any hand of yours did it to you | The knees are set on the floor by where the bones were left last frame. A second user of that record had overwritten it with the pose before the kneel | What the legs go by is kept apart (`LegsDrawn`). From PR #111 by CalandraH, unchanged | `18e2bb6` | Game 5: an actor kneeling, a hand on its shoulder, once: knee and neck stayed as without the hand. Test: LegsDrawn. It proves the class, not its use in `KissLegsApply` |
| A held body part, tail, ear or lock of hair was twisted when the skeleton changed (race, a mod's bones) | How its bones stood was kept by bone number, and those were other bones now | Kept with the skeleton. The part is taken again as the new one has it | `cd1d746` | Test: Skeleton, for the body. Tails, ears and hair: Reading |
| A click held on somebody as their "no touching" arrived, or as combat or a duty began, still slapped them | Each of those lets go of the click, and letting go of a click is a slap | Asked as the button comes up (`SlapAllowed`): grabbing allowed now, them still there, their Touch, for hair their hair too. `GrabAllowed` is the part that doesn't depend on keys | `2531ca0` | Test: SlapQueue. Found by reading |
| Letting go of a grab as the other hand set off for a slap: that slap never landed, and pairs weren't told of it any more | `ReleaseHands` let go of both hands. In its first frame a slap has weight 0, and at 0 a hand let go of is dropped | It leaves the other hand's slap alone until that has landed. Nor is that slap taken for a hand resting on the same spot | `5ba4b44` | Test: SlapQueue. Found by reading |
| A click was lost while either hand's slap was still on its way | One time and one check for both hands | Each hand waits only for its own slap, and one click a hand is kept until that has landed, 0.6 s at most (`SlapQueue`). From PR #114 by Nyotee, with changes: [decisions.md, 13](decisions.md#13-open-upstream-pull-requests) | `0773371` | Test: SlapQueue, for which click goes when and what is asked before. Mouse and picking: Reading |
| A hand hardly back from a slap, sent to another part, let go of the part it had slapped, even while the other hand held it: a cheek just grabbed lost its squeeze | `LetPartGo` didn't ask whether the hold was a slap. A slap pulls nothing | It leaves slaps out | `51dea60` | Test: SlapQueue, whose check failed before. Found by reading |
| The chest snapped back by 3.3 to 4.7 degrees in one frame as the second hand set off for a slap 0.17 to 0.25 s after the first | The chest turned with a slap only while exactly one hand was busy, asked anew each frame, so the turn was dropped at once. The same the other way: a slap that set off while the other hand was going home began its turn from nowhere once that was gone | The turn is the slap's own until it hits (`SlapSwing.Turn`): with the other hand there it grows no further and goes back with the swing. The slapping arm is posed first, then the body turned, then the other arm. Why so: [decisions.md, 13](decisions.md#13-open-upstream-pull-requests) | `6b82865` | The fault: Game 6, 6 of 6 runs. The fix: Game 8, 0.55 to 0.91 degrees in a frame at most, the first palm where it hits alone; and Test: SlapQueue, only for how far the chest turns ([testing.md, 5](testing.md#5-the-suites-and-what-each-guards)). The second shoulder: Reading |
| As a slap began the chest was off by up to about 5 degrees for one frame, then turned smoothly | Most likely not the slap's turn. What was written on a bone is kept after the hand has gone home. A body that only breathes is always near how it was drawn the frame before, so `StartOf` took its bones for ones the game hadn't posed again, and put arm and collarbone back to where they were as the last slap ended. The chest's turn was measured on the line between the collarbones, where a few millimetres are degrees | How a bone was drawn counts only for a record from the frame before (`Written.Frame`): [architecture.md, 5.9](architecture.md#59-skeletons-bones-and-what-is-kept-per-skeleton). It holds for all that starts there: grabs, kisses, crouches, springs | `a7a4927` | The fault: Game 8, with one hand alone 0.9 to 5.0 degrees in 6 runs; older builds have it too. The cause: Reading, and Test: Skeleton, with a made-up sway of 5 mm: 2.33 degrees in a slap's first frames before, 0.33 now. **Not confirmed in the game** |
| The same hold on measured skin could end with other fingers, and the hand a little elsewhere, after the same hand had held something else before. Only a part of what was seen: [the rest is open](#arms) | Each hand kept one `ArmSlide` of APE's for all its holds. Its `Release` leaves the count to the fingers' next look for skin (`beat`, `ArmGrip.cs` in `Ape`), so the next hold closed its fingers at other moments | A hold taken anew, and an arm looked for again after it was lost, get a new `ArmSlide` (`ArmWork.Answer`, `ArmHold.cs`). A hand that slides on keeps its own, so sliding is eased as before | `34dbfe8` | Game 8 saw fingers differ, by up to 63 degrees, but not that this was the cause. Test: Contracts (`ArmAnew.cs`), on a made-up body: 28 of 32 holds differed before, a finger by up to 13.6 degrees; none by more than 0.1 now. The new one after a lost arm: Reading. **The fix wasn't seen in the game** |
| Letting go of a grab, or switching the hand lock off, let go of the hand stroking in a hand DPS too: it left the shaft and came again. A press or a slap with that hand's button lost its hand a frame later | The mouse and the DPS share the two hands, and the mouse never asked whose hold it was. The DPS took its hand back in the next frame, from weight 0 | The mouse passes a hand DPS's hand by (`DpsHolds`, `DpsHasHand`). From PR #116 by Nyotee, only this part, with changes: [decisions.md, 13](decisions.md#13-open-upstream-pull-requests) | `441286c` | Test: HandDps, whose checks for letting go, lock and press failed before. Walking over: Reading. Found by reading |
| An actor's hand stroking in a hand DPS was lost as the mouse first took hold of something with that actor's hands, or as **Actor Hands** was unticked | The DPS kept the actor's holds in a set of its own, and the mouse's set was put in its place | Both are one set before the mouse does anything with them (`ActorHandsTogether`), and unticking leaves the stroking hand alone | `6976d59` | Test: HandDps, for the two methods. That they are asked at the right moment: Reading. Found by reading |
| An elbow dragged with the mouse went far past it, over to the other side and back | What was still to go was measured from the elbow as drawn, which comes after the one asked for, so the same way was asked for again in each frame | `ElbowPulls` keeps the angle asked for: [architecture.md, 5.37](architecture.md#537-elbowpulls-an-elbow-dragged-with-the-mouse) | `434621c0` | Test: ElbowDrag. In the game: Reading |
| Dragged on past where the arm stops, an elbow had to be dragged all that way back before it moved again | What the limit cut off stayed in what was asked for | It is taken back out (`Kept`) | `434621c0` | Test: ElbowDrag. In the game: Reading |
| Seen from the side, or with the mouse flung across the arm, an elbow could go over to the half away from the camera, go to and fro for as long as the button was down, or stick at a limit | The search for a nearer spot further round took the nearest of 24 tried, on either half, and went there the short way | It stays on its half while the two are about as near, keeps to the way round it has begun, goes to the spot itself, and through where the arm can go | `434621c0`, `ac2c6cd8` | Test: ElbowDrag, 8120 flings: 484 never came to rest and 232 stopped short before `ac2c6cd8`, none now. In the game: Reading |
| In a frame in which the skin under a hand couldn't be read, its fingers closed onto the skin of whichever hand was worked out last, somebody else's or the ghost's among them | The points round a hand were kept once for all hands, and a frame without new ones left the last there were | Each hand has its own (`Contact`), the ghost's too. Such a frame goes by that hold's own last points, or, if another hold was there in between, the fingers ease open: [architecture.md, 6](architecture.md#how-a-set-of-hands-is-posed) | `f862c1ba` | Test: HandSet, for whose points they are. That it ever showed: Reading |
| A hand stood beside a shaft whose single bones Customize+ moves or bends | Only the base's offset and the lengths were taken from what is drawn | Each joint's offset is measured, sideways too | `891992ef` | Test: ShaftsDrawn. Found by reading |
| A gripping arm, or one of a hand held, went through a body | It was placed by the skeleton alone | It goes round capsules of both bodies | `5035a3fc`, `6d868d40` | Test: HandSet. Not tried in the game |
| A palm stopped short of its spot when the wrist was at its limit: up to 48 mm on your own belly | The hand was tipped back and the arm didn't aim again | APE places the palm with the wrist's limit in it: 15 mm there | `c0dbf247`, `d797d47d` | Test: HandSet. Not tried in the game |

The thumb's tip bending the wrong way on skin (#97) had got lost in an earlier merge. It was put back by hand in the merge `183b102`. Reading only.

## Actors, copies and stand-ins

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| In a very full place the game could crash when a copy, an actor or a stand-in was made | Only loose models were held to the game's 2048 places for skeletons | One limit for all of ours, 1900, asked wherever one is made | `55e12f30` | Test: OwnObjects |
| An NPC you travelled with would have been lost if there was no room where you arrived | It was struck off the list before its copy was made. Only possible since the limit above | It waits and is tried again each second | `a07f1e83` | Reading |
| Looks given up while their files were written left a note for good | Noted when wanted, not when there | Noted once Penumbra has them | `9b430ad4` | Test: Contracts |
| Turning the plugin off left your actors and the test copy standing | They were in neither list of what to stop | Both are removed | `6bc9518` | Game 2: both gone in 0.32 s, a new actor was fine after turning on. Game 3 again |
| After logging out, the test copy and leash stand-ins counted as ours in a world that was gone | Missing in the logout list | Let go of on logout, with what was kept by address for bodies, climaxes and GPose settings | `c6ffb2d` | Test: StopAll, OwnObjects |
| A phone, stick, toy, leash, drip or test toy could show as long thin lines for a moment | A stand-in that took another's slot can still be drawn with that one's model. Only the other liquids waited | `ShowStandIn` shows it once its model is its own. Loose models and real minions are not affected | `7744302`, `d0f706f` | Test: Fluids |
| A hitch when a leash, phone or toy first appears | Its material, model and textures were written while the game waited | Written by a worker (`FilesAhead`). The stand-in comes some frames later. One changing colour keeps the old look until the new one is there | `7c33e1d` | Test: Contracts (`Looks.cs`), FilesAhead |
| A leash could look broken for good after a crash while its files were written | Written in place, and later only asked whether they exist | `WrittenFiles` writes beside and renames, and compares once a session. A file the game has open is left alone when it's right | `a7eb5a9` | Test: FilesAhead |
| A second game that starts could delete a leash file the first one uses | A right file kept its old date, and files over a day old are cleared | A right file counts as new | `96d56b6` | Test: FilesAhead |
| Penumbra logged "Recalculating effective file list ... failed, no cache exists", five times, as actors were deleted right after being made. No effect seen | The collection was ours: a clone of you has a look and a collection of its own. Penumbra fills a new one in its next tick, and by then we had deleted it. In that log each line comes 1 to 2 ms after the look was given to Penumbra | Collections and look files go once the character is gone, 0.3 s later. The log line `files of the look given to Penumbra` names the collection | `52bb42f` | Log, for the cause. Test: OwnObjects, for the order. Not tried in the game |
| After Penumbra was turned off and on, an actor stood there on the collection `Default`, not on its own, and stayed so | Its collection is one made for a while and dies with Penumbra. Leashes and props were made again then, actors weren't | Its look begins anew, once: collection, mods, lent animations, one redraw, then Glamourer's part. One made while Penumbra was off gets its mods too | `b3a947a` | The fault: seen in the game on `7a50d83`, 1 of 1, 20 s after Penumbra was back. Test: PluginStarts. The fix not seen in the game |
| An actor would lose its outfit and body at the next redraw after Glamourer started again, and its sizes at once after Customize+ did | Both keep what we gave them only while they run, and nobody noticed them start | Put on again. Also when Glamourer starts within about a second of Penumbra (`2d3d9c6`) | `0d0e7af`, `2d3d9c6` | Fault: Reading. Test: PluginStarts. Not tried in the game |
| The test copy, an actor that follows your look and a pair's copy would lose the mods of whom they copy after Penumbra started again | Penumbra knows whose copy each is in memory only | Linked again. They aren't redrawn for it | `27ec39c` | Fault: Reading. Test: PluginStarts. Not tried in the game |
| An actor locked into your animation wasn't listened to any more once its look was made anew, so a file of the animation it got without your mod wasn't noticed | The list of whom to listen to was made while the look had no collection | Made again as soon as it has one | `8470bc6` | Fault: Reading. Test: PluginStarts. Not tried in the game |
| An actor's sizes could stay in Customize+ after the actor was gone | They were noted only after asking whether they had landed on you. When that call failed, nobody knew of the profile any more | Noted as soon as they are put on | `7b2559b` | Fault: Reading. Test: PluginStarts. Not tried in the game |
| Glamourer kept the look of an actor the game had taken away (another zone), until another actor got that name | It was told to forget the name only when you removed an actor or turned the plugin off | One way out for all of them, `ActorLooks.Off` | `650cb0d` | Fault: Reading. Test: PluginStarts. Not tried in the game |
| A removed actor or leash could be drawn without its files for its last 0.3 s | The same: its collection went first | The same | `52bb42f` | Reading, never seen |
| One of ours that had gone could count as there again when another was made in its slot | Each feature compared slot and address by itself, and the next one there has the same address | An `Own` that was seen gone stays gone | `c298b00` | Test: OwnObjects |
| What is under a copy was written to bare offsets in the game's memory, whether the copy was there or not and on any game version | Nothing was asked | Only while the copy is there, and only on the version it is known for. On another: one `[floor]` line in the log | `e85ac5b` | Reading. Not tried in the game |
| Possibly a crash as liquid on somebody is dropped because they are drawn as a Lalafell now | The loose model it was on was taken for an object of the game's. Behind its address is a skeleton and nothing else | `ObjectAt` refuses such a body and logs who asked. Hiding asks its owner (`HideNow`) | `86a0ab0` | Reading. That place itself only read a field, which was right |

## Skeletons and state kept by address

The game puts the next character or skeleton where the last one was. What was kept by such an address could end up on somebody else.

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Somebody made anew (another race, a redraw) could be posed for some frames by what Customize+ did to the last skeleton; the same for the head a prop goes by, and for the body an arm is worked out on | `Body.PreSkeleton`, `rpHeadPosed` and `ArmBody` compared where a skeleton is, not which one it is | They go by its `Rig` | `e5a2e855` | Found by reading. Test: Skeleton, two checks of which failed before. **Not seen in the game** |
| Wrong finger, wrist, mouth or hole shape after a change of race or face | About twenty caches went by the skeleton's address, some with the bone count | `Skeletons.Of(pose)` gives a `Rig` for each skeleton and compares count, lists and 16 bones once a phase. What's known of a skeleton is a field of `Rig` | `cd92091` | Test: Skeleton |
| A part could be bent twice on a paused pose | What was last written on bones went by the pose's address, and was emptied whole when full | `WrittenOn<T>` goes by pose and `Rig`. When there are too many, those not written on the longest go | `9bbc637` | Test: Skeleton |
| In a crowd holes snapped shut, and jiggles and swings started over | Some seventy lists were emptied whole past 16 to 128 entries, live state included | `ByAddress.MakeRoom` only lets go of who isn't there any more | `beb28bf` | Test: Presence. Not seen in a crowd |
| What was kept of somebody stayed after they had gone | Nothing dropped it | `Presence` notices who has gone (`7068666`, `bf1f48d`). More than 200 fields made with `ByAddress` are dropped with them (`ByAddress.cs`) | `0242af3`, `521cf67`, `a6d67d7`, `1acff93`, `1beb635` | Test: Presence, Gone. **Only partly active**, see below |
| Never seen, possible: the body from some bone down, or the head with hair and hat, gone until the game poses it again | Moving a bone with all that hangs on it wrote whatever it was given. One number gone wrong, in a stance or at the neck, went onto every bone. Turning refused such numbers already, but let a turn of all zeros through, which makes them. No input is known that did it | All three ways to move bones refuse the whole move and say once for each caller who asked (`[bones]`). A head that wasn't moved isn't noted as moved: the frame's next move starts from where it is | `14547e4` | Test: Skeleton, with made-up bones. Found by reading |
| In GPose with nobody held any more, people went on being compared with how they were drawn, against bones from the last time they were held. What that looked like isn't known | The list of who is compared was only made anew when the hands had somebody. The liquids had a workaround for it | A set that is emptied as each bone update begins (`Follow`, `Skeletons`). The workaround is gone | `4d7fb78` | Test: Skeleton, for the set and for the springs that ask it. That GPose with nobody held is right: Reading. Found by reading |
| A crowd coming into view could take every core and a lot of memory. Not seen in the game | Each skin asked for was read at once, all of them side by side | Two at once, yours and a held one's first (`SkinKeeper`) | `c836f9f`, `292983a` | Fault: Reading. Test: SkinKeeper. Not tried in the game |
| Somebody redrawn, or in other clothes and back, was read anew | A skin was kept by address and thrown away when what was worn changed | Kept 10 s more under who it was and what was worn. For somebody who comes back at another address only once `Presence.Acts` is on | `1680c6b` | Fault: Reading. Test: SkinKeeper. Not tried in the game |
| The ghost of somebody's hand could have the bare hands of a mod they aren't drawn with | With a saved Penumbra collection and a temporary one, Penumbra names the saved one when asked for the collection | Asked by character then, which goes by how they are drawn | `382efd8` | Reading, of Penumbra's source too. No test. Not tried in the game |
| Possible: a crash when a minion went just as your hand reached for it with a leash's clip | What a minion wears came back empty for one that had gone, and its models were followed all the same (`RequestCreatureSkin`) | Nothing is read there, and the hand reaches for nobody. The other readers that cast an address unasked (a bone by name, the hung skeletons, race, models, the shaft's measuring) ask first too. No way there with somebody gone was found for those | `203fef2` | The fault: Reading, nobody reported it. Test: Gone, Skeleton. Not tried in the game |
| Possible: a newcomer at a used address had the skin, race and surface of the one before, until their own look came. In a crowd that takes some frames | A skin and what is worn were kept by address alone, and while `Presence.Acts` is off nobody counts as gone. Came with the skins' keeper (3.7) | Both go by the number `Presence` gives too. Two people without an id, one after the other at one address and neither asked for with a number, still can't be told apart | `be1f2b0` | The fault: Reading. Test: SkinKeeper. Not tried in the game |
| Possible: a newcomer counted as having the last one's tail while their skin was read | It was kept by address, past the skin it was seen in | It goes with the skin | `65404e9` | The fault: Reading. Test: Gone |
| Skins of people long gone stayed in memory, over a logout too | The point at a clicked wrist was kept in a map with the skin as its key, emptied only past 64 | It is a field of the skin (`WristPoint`) | `b4ebba0` | Reading. How much it held wasn't measured |

**`Presence.Acts` is off (`46ca094`)**, so for now dropping happens only on logout and when a loose model is let go of. Why, what was seen, and how to switch it on: [architecture.md, section 10](architecture.md#10-switched-off-presenceacts).

Also in this area:

- `46ca094` takes six fields off again that must outlive a redraw or a reading in progress.
- `84e136e` works out a player's hash in one place, and looks for your GPose copy once a phase. When the hash list is full it lets go of who's gone, not of everybody. Test: Gone.
- `f708bdc`: logging out counts as "no zone", so the next login isn't taken for a zone change. Test: Gone.

## Props, toys and their models

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Food held up for others, or handed to somebody, wrung the arm: the elbow beside the shoulder, the wrist bent by up to 90 degrees. Then the arm went round in a full circle on its way back. Reported by a player | Two things. The food was stood up straight, whatever a hand can do. And what a hand was off by, once made up for, counted as missing again, so it grew until the arm was straight | Food is turned as the hand has it easily (`PropTurns.FoodShown`). What is made up for is left out of what is measured | `0b905e06` | Test: PropArms. It changes how far a hand goes at an ashtray, at a pour and when something is held out, too |
| After one failed dye no drink or bag changed its colour any more until a reload | One flag for all | Only that prop rests, and is tried again | `b03387dc` | Test: PropTake |
| A hitch the first time some things were held, fed or carried | How a hand holds them was worked out in the frame | Worked out beside it; the prop waits some frames | `b03387dc` | Reading |
| For developers: plain models for the prop test vanished, and one failure turned them off for good | They were posed as if they had all their bones | Put there as a whole; each look is tried again by itself | `2e9a3167`, `dc53e01b` | Test: PropModels |
| Props never loaded again after one failure (locked file, full disk) | The loading task was never reset | Tried again after 30 s | `f7bae56` | Test: FilesAhead |
| Two games started at once could break each other's prop pack | Both unpacked into one folder, and one deleted what it took for half done | Each unpacks into a folder of its own and renames it when whole. A whole one put there meanwhile is kept | `f7bae56`, `a722f2f` | Test: FilesAhead |
| One person's failing prop took everyone's props away, possibly every frame | One guard around all, and leaning hands weren't cleared | Only theirs are put away, for 5 s, doubling to 60 s. The leans go too | `f7bae56` | Reading |
| Alt+S for the chat did nothing while passed out. Reported by a player | Movement keys were kept from the game whatever else was held | With Alt, Ctrl or Shift held they go to the game, but for Space. Walking is stopped elsewhere, as before | `8d419d43` | Test: PassedOut, for which key goes. In the game: Reading |
| One thing that couldn't be ended as you passed out kept those after it going: a hand held on, the phone stayed out. Nobody reported it | All of it was one method | A list, each row guarded by itself and named in the log | `43943868` | The fault: Reading. Test: PassedOut |
| All toys, or the toy remote, stayed off until a reload | One error set a flag for good | Each rests for 5 s, doubling to 60 s, for each person and toy. A failing wand reaction rests alone | `f7bae56`, `a722f2f` | Test: FilesAhead for the waiting. The use in the plugin: Reading |
| An arm stuck straight out to the side for a frame when a prop was put aside by an error | It had been made ready for posing and wasn't put back | Put back as the game had it | `a722f2f` | Reading |
| Taking a mug held a frame up for 11 to 14 ms, a highball for about 6 (`rp props: pose`). It was first put down to a cigarette's smoke and a glass, wrongly: the same part of the test also takes more props, two mugs among them | On a glass's first drawn frame its ice was settled there and then, 360 steps of falling about. A mug did it for six marshmallows that weren't switched on | Begun on another thread when ice is first asked for, not at all without. None is to be seen until it is done (`IceInGlass`) | `bbafef2` | The slow frames: seen in Game 5. Cause: Reading, and the settling timed outside the game: [performance.md, 2.3](performance.md#23-single-hitches-seen). Test: Ice. Seen in the game on `7a50d83`: a mug 4.4 to 6.3 ms, a highball 13.1 the first time and 5.2 the second. What was left is the next two rows |
| Taking a cup, mug, highball, rose or lighter still held a frame up, 4.4 to 7.6 ms in one to three frames (`rp props: pose`). The lighter wasn't in that game check, only timed outside the game | Two things. As a drink's model came, each of its 248 bones was looked for by name through all of them, 1.7 MB of strings a model, and again each frame while two models take turns. For a rose or a lighter 15 ways round were each worked out to their end | The bones come from the skeleton's own index (`LeashBoneN`). A way round stops once it can't win (`atMost` in `RpRollFor`); the one taken is the same | `76ea337` | The slow frames: seen in the game on `7a50d83`. Cause: Reading, and timed outside the game: [performance.md, 2.3](performance.md#23-single-hitches-seen). Test: PropTake. The fix not seen in the game |
| The first highball after a load held a frame up for 13.1 ms, 7.6 of it compiling. **Only partly fixed** | The warm-up left out generic types made with plain numbers, addresses or enums only, such as a table of numbers by address. No assembly has those compiled | They are compiled ahead too (`WarmMethods`) | `cf64ca6` | The slow frame: seen in the game on `7a50d83`, once. Test: PropTake (`de17f87`). Outside the game its first frame is still over 9 ms. The fix not seen in the game |
| The hand preview near you, grab key held and the mouse on the floor, cost 14 to 16 ms a frame of ours and took 60 fps down to 44, also with the mouse still. No prop was out | Two things. Looking for a hand asks for both your arms each frame, and the bone update then posed both from nothing, at a weight of 0, and dropped them again (`rp props: pose`). And each look at what is there made a new spot, so both hands were planned anew every 50 ms (`interaction`). It isn't the floor: by reading, a wall, table or rail within 6 m costs the same. 0.1.1885 has the same code in both places, by reading, not measured | Arms that are down with nothing to do are let go of before anybody is posed (`RpArmsIdle`). A look that sees the same gives the same spot, a plan is kept while nothing changed, one hand is planned a frame, and planning stops where a way can't win. A click that doesn't get there plans once, not three times. Why so: [decisions.md, 11](decisions.md#11-work-per-frame-files-and-log) | `f7cfba5`, `8e5f41e` | The fault: seen in the game on `7a50d83`, 7 of 7 runs. Cause: Reading, and timed outside the game: [performance.md, 2.7](performance.md#27-the-hand-preview-on-objects). Test: LeanPreview. The fix not seen in the game |
| Smoke turned off (`Settings.RpSmoke`) with nothing but soap bubbles in the air: they stopped where they were, and were there again when it was turned on. No player could see it: the setting has no switch any more and is set to on at each load | What is in the air was let go of only as long as something was lit | Let go of once, as it is turned off | `cf6f7e9` | Cause: Reading. Test: PropTake |
| Smoke turned off during a pour: the stream began anew at the lip. No player could see this either | The pour was let go of with the smoke | A pour is no smoke and goes on | `cf6f7e9` | Cause: Reading. Test: PropTake |
| After a fizzy or hot drink was put away its last bubbles were still counted, and the drawing of smoke was got ready every frame with nothing in it | What was kept of the drink wasn't dropped with it | It goes with the prop | `cf6f7e9` | Cause: Reading. Test: PropTake |
| How much of a puff somebody still owed was kept by their address for good | Nothing took it out | `PropEffects.Forget`, when they go or get another body | `0dca877` | Reading |
| A hitch the first time a second hand takes a cap, ring, lid or flame | The hold was worked out inside the frame | The hand waits for the worker, as the first hand does | `d48b9cc` | Reading |
| Possibly, for female Hrothgar and Roegadyn: what they held was put down by itself, again and again | Any change of head or hand at rest, however small, counted as another body | It takes a millimetre, another race or another number of bones. The log has what was measured before and after | `d884e42d` | The drops: reported. That this is why: Reading. Test: Props |
| A sleeve on a shaft shorter than 42 mm: an error in each frame, and the toys rested | The least and the most it may cover were the wrong way round | It covers what there is, and leaves 12 mm at the base if it can | `e72171f8` | Test: ToyStrokes |

Game 2: cup, glass, rose, mug and cigarette were out, in hands and changing colour.

**Faults of upstream's 0.1.1933, put right as it was merged.** All found by reading; none seen in the game.

| Seen, or possible | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| An error in one throw took everybody's props away | Falling and flying were in the same guard as the props | A frame step of its own, `rp tumble` | `cdcb813` | Test: FrameSteps (the order). The rest: Reading |
| Drawn anew (clothes, a redraw) while something was in the air: it was let go of where it was, metres up, and a round of darts or an aim was over | No skeleton for a moment was taken for the end | It waits, and goes on | `e700a23` | Reading |
| Things left hanging in the air after an error there, or as props with weight were turned off | What flew was forgotten, not put down | Yours lie where they would have come to rest, or stand on the floor under them | `e700a23` | Test: Tumble, for where they come to rest. The rest: Reading |
| The shapes of what falls were kept in a table that two threads filled | - | One that allows it | `cdcb813` | Reading |
| Without a body of your own for a moment, the count of skeletons fell to nearly nothing, just when there may be no room | The count began at your own body | The last count is kept | `cdcb813` | Test: OwnObjects, for the rule on room only |
| The prop counter (developers) went on noting all the game drew, without a limit, with the plugin off | Its hook was only let go of as its window was drawn | It rests as the plugin is turned off (`draw count rested`) | `d78cbd7` | Test: StopAll (the order) |
| A pair's prop that had gone could come back as it was | What was known of it was only cleared when the number of their props changed | It is cleared whenever one of them is missing | `f65739ed` | Test: Contracts (`Arrive.cs`). Found by reading |
| Feeding answers and fading buttons of props that had gone were kept | Only props still there were looked at | They go with the prop | `0d6f0a77` | Test: Props. Found by reading |
| A dye row of a prop cut short stopped every prop's colours | The row was read before its length was looked at | It is left out | `145dbf5f` | Test: Props. Found by reading |
| Beside something bulky, a held ball or towel kept no distance from the body | The first prop's measurement was used for all | One measurement that holds what each needs | `708e81ac` | Test: Props. Found by reading |

## Phone

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| The phone's light stayed off until a reload after one error | A flag that nothing cleared | Tried again after 5 s, doubling to 60 s. A light that failed is taken away first, so no second one is left | `f7bae56` | Reading |
| Possibly a crash as the phone's light goes out, or after a zone change with it on | It was destroyed at once, in the middle of drawing the windows. Whether it was still a light was read from its own memory, which the game may have freed | The world's list is asked, also before each time it is moved. Then it goes as a loose model does: hidden, destroyed 0.3 s later. At once only when unloading, together with the loose models | `c1505f0` | The fault: Reading, no crash was traced to it. Test: OwnObjects, for the asking on a made-up world. Not tried in the game |
| An error in a held face stopped the phone, actors, test copy, crowd list, auto align and movement | All six ran first in `UpdatePhone` | Each is a frame step of its own, in the same order | `82af79b` | Test: FrameSteps (the order) |
| An optional way of aiming the eyes at the phone crashed the game for some characters. It was off for everyone | The game's own look-at, used through a hook | Removed. The eyes are turned by `LookEyesAt`, as before | `fca19c7` | Test: StopAll. Reading |
| Possibly a write into memory that is no camera any more, as the phone went away | Distance, view, look-at height and the selfie's limits up and down were put back at the address they were taken from | The game's camera manager is asked first. A field of view is only written where there is one; without one the phone doesn't zoom, and the log says so once | `7294fcf9` | The fault: Reading, no crash was traced to it. Test: PhoneCamera, for the hold and the look-at height; the limits: Reading. Not tried in the game |

## Leash, leading, carrying and movement

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Possibly a read of a minion that is gone, with a leash on it | Its address was read without asking whether it's still there | Asked first | `81dd75c0` | Reading |
| Legacy movement was lost after the game closed or you logged out with it switched (#48) | It was put back at the title screen, and the character's own settings came in after it | Put back only with the character there, read again 1.5 s later, and tried again until it holds. `LegacyWasOnOf` notes whose it was, so another character doesn't get it | `4e82f46` | Test: Movement. Game 5: switched and put back with the phone, a carry and a fight, once each; not the game closing or a logout. That the title screen is the cause: Reading |
| While carrying in a duty or walking up to somebody, legacy movement came back after 1.5 s | Two places asked for standard movement with different reasons | `StandardMovement` is the only one, asked once a frame with all reasons (`StandardWhy`) | `e18a77c` | Test: Movement |
| Walking with a pair was off until a reload after one error | The hook on the game's movement was switched off | Only our part is left out, for 5 s, doubling to 60 s. The game's own movement goes on. The settings say so meanwhile | `102aab8` | Reading |
| One failing part took out walking with a pair and up to five others, GPose's among them | Six parts were called at the start of the step `walk with pair` | Each is a step of its own, same place, same order: `hold pose`, `hold hands window`, `parked hands`, `slap back`, `gpose`, `late hands` | `9f80e9f` | Test: FrameSteps (the order) |
| An error in a leash took out phones, the crowd's looks, hands after the phone and signs, for that frame or for as long as the step rested | They were called at the end of the leashes' step | Each is a step of its own, same place, same order. While the leashes' or the phones' step fails, its own things stay in sight where they were | `1f45860e` | Test: FrameSteps, Contracts (`Unheld.cs`). Found by reading |
| A leash couldn't be put on your own actor or test copy | They are players to the game, so they were refused as strangers | Allowed without a question. Pairs are told no more than with an NPC on the leash. The leash half of PR #62 by fakegoober | `4daedb1` | Test: Contracts (`OwnActor.cs`). Game 5: on the test copy, by command, twice |
| A leash that came back into your hands, because who was on it had gone, had the look of the one carried last | Only the carrying was switched on, not whose look | It is the same leash, with its own look | `5dc8fd7` | Reading. Not tried in the game |
| Taking a hand while Cammy's free cam was on left you stuck, once Cammy had been reloaded or updated | The Cammy found first was asked for good, though it was gone | Every ten seconds it is asked whether that one is still loaded, and looked for again if not | `8e11f7de` | Test: Camera, on a made-up Cammy. Not tried in the game |
| Possibly a write into memory that is no camera any more, as Ctrl over somebody on a leash was let go of | The zoom's limits were put back at the address they were taken from | The game's camera manager is asked first. A field of view is only written where there is one | `0fd0d938` | The fault: Reading, no crash was traced to it. Test: Camera. Not tried in the game |
| Possible: the game standing still for good, if a way to face was ever an enormous number | `TurnToward` took off whole turns one by one, and from a number that large that changes nothing | It takes the difference at once, and stays as it is when there is none | `7e332377` | Test: PlainMath |
| A jump planned after a pair came once you were walking again, when the plugin was turned off and on within half a second | Turning off didn't forget it | It does | `42e77c76` | Test: Movement |
| Lips stayed apart for a whole kiss when its height couldn't be worked out at the start | The check was made again only when one of the two moved, and standing up can leave both where they are | It is made again after 20 frames, and the lips ease to the new place over a quarter of a second, both faces with them | `67affc4d`, `d495e6ea` | Test: Leaning. Found by reading |

## Fights

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| An invite nobody answered took 1 to 5 and F from your hotbars for 30 s | The fight counted as running once you had asked | The keys are taken once somebody is in it with you | `0de2315` | Test: Movement |
| You couldn't fight your own actor | - | New: `/slappy fight` on an actor of yours starts at once. It takes hits and does nothing back. Beaten, it lies there for 5 s. One at a time, and none that is carried or in a DPS. Nothing of it is sent. The fight half of PR #62 by fakegoober, as `FightSparring` | `aa43b20`, help text `907744f` | Test: Sparring, Gone. Game 5: 11 hits, won, up again 8 s later, a second actor refused meanwhile, one taken away in the middle |
| A fight with pairs counted as won while the test copy still stood | Only the pairs were counted | Not won until it is beaten too | `aa43b20` | Test: Sparring |
| The list of blows and of those who left grew all session | Nothing took old ones out | Blows are kept for four seconds, those who left for thirty: as long as they count | `db71428e` | Test: Sparring. Found by reading |

## Clothes

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Undressing asked Glamourer for your whole state twice | Once for the redress, once for the underwear layer | One answer does for both. Penumbra isn't asked about mods that are off. The call for each slot stays, as Glamourer has none for several | `63d930c` | Test: Contracts (`Clothes.cs`) |

## Sync and pairs

The wire format stays compatible with 0.1.1885. `tests/Contracts` compares it with builds of `1163ef5` and `03bfa75`.

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Hands were shown held while the request was still open, on both screens, whatever the answer | Only a no took the hand off again. Nothing waited for the yes | The hand is held and sent, but not shown before both have agreed | `a023c451` | Test: Contracts (`ConsentAnswers.cs`). A user's report |
| With Touch off a kiss was refused without a word | One tick stood for everything that touches | Kisses go by their own permission alone | `a023c451` | Test: Contracts |
| With a lot going on, a pair kept seeing an old state | A state over the length limit wasn't sent at all, and it was counted in characters, not bytes | Counted in UTF-8 bytes. Too long, it leaves out props, then looks, then jiggle, mouth and holes. A state that fits is the same to the byte. What if that isn't enough: next row | `13cbaa3` | Test: Contracts (`Arrive.cs`) |
| A state still too long after that wasn't sent at all, so a refusal or a "let go" in it didn't arrive | Nothing more could be left out | The longest other words go, then what you agree to. Hands, refusals, let go, counts and the no to a pair emote always stay (`StateTrim`): [decisions.md](decisions.md#what-a-state-leaves-out-when-it-is-too-long) | `eb09284`, `f2b2e9e` | Test: Contracts (`Arrive.cs`). What 0.1.1885 makes of it: Reading. Found by reading |
| A pair asking for one animation after another got a no for each, a list that grew. Past 32 none is read | A no was kept for each request | One no for each pair, to what they asked last | `eb09284` | Test: Contracts (`Arrive.cs`). Found by reading |
| One part of a pair's state that couldn't be read cost all parts after it, also a refusal or a let go | One run through the message without guards | Consent and let go are read first. Each part has a guard of its own and is logged once for each pair | `13cbaa3`, `d9c87c1` | Test: Contracts (`Arrive.cs`) |
| Animation Sync's saved answers had a rule of their own | Two functions left them out | They go by the same rule as Pair Emotes' | `13cbaa3` | Test: Contracts (`Arrive.cs`) |
| Two lists of what pairs had sent were only emptied by a step that might not run | - | Both keep the newest 32 | `13cbaa3` | Test: Contracts |
| Three more had no limit: fluids started, cleans, and whole sets of cum | - | Starts: the newest 32. Cleans and sets share a queue of 256; a set waits until there is room | `2db9f39`, `f2b2e9e` | Test: Contracts (`Arrive.cs`), but for the sets: Reading. Found by reading |
| A pair's swaps of places along a chain of hands were all acted on, however many came | No limit | Three a second from one pair | `693a88a` | Test: Contracts (`Arrive.cs`). Found by reading |
| Another plugin could change the DPS state from its own thread | `Dps.TurnOn` and `Dps.Pose.Pairs/Add/Remove/Clear` didn't check | From another thread they change nothing and give the safe answer | `13cbaa3` | Test: Contracts |
| A pair back from a reload got only your first eight put-down props | Who had been told wasn't forgotten for the new session | All are told again | `03bfa75` | Reading |
| Past 500 auto-pair choices the oldest was forgotten, also a refusal | Dropped by age alone | Plain ones go first, then ones that refuse nothing, and the chat says whose. With only refusals left the list grows | `762e9f1` | Test: Contracts (`PairChoices.cs`) |
| Somebody on your blacklist, no longer seen, was still auto-paired and could do what the defaults allow | Auto-pairing didn't ask the game's lists | Nobody on your blacklist or mute list is auto-paired; one that's running ends within seconds. Direct pairs are unchanged | `d59a2617` | Test: Contracts (`Arrive.cs`). Not tried with a really blacklisted player. A user's report |
| The connection ended on a server message over 16 KB | It was taken for the end | `SyncMessages` reads up to 128 KB. A longer one is read to its end and left out | `18c7524` | Test: SyncMessages |
| The connection's token source and semaphore were never let go of | No dispose | They go once the loop has ended | `ee24da8` | Test: Contracts (`SyncOff.cs`) |
| 0.1.1933: what somebody was allowed as an auto pair counted again after you had added them by code and taken them off again, although the default for it is off | The old answers were still kept, and only refusals were carried over | A yes taken back stays taken back | `53429c1` | Test: Contracts (`PairChoices.cs`), which fails without it. Found by reading |
| 0.1.1933: with two pairs wanting to carry you at once, one plainly and one in an 18+ way, the question named one and was about the other's way | Who is asked about and for what were set apart from each other | Both are set together | `c0f1446` | Reading. No test: asking needs the drawn window |
| A pair could take what was in your hand without your holding it out | Whoever had touched it last had it | Refused, unless it is held out to them or **Pairs can light and pour for me** is on (it is, to begin with; its tooltip says so now). Your count goes above theirs, so that it stays with you on every screen. With both at once, equal counts, the host decides | `8ca1c5bc`, `2a524a3b`, `1d113c82` | Test: Contracts (`HandedOver`) |
| Possible, with the rule above: a prop in your hand nobody else saw any more | A pair claimed it with the highest count that is read, 999,999. Yours went above that, and no plugin read it | Before that it gets a new name, and counts from 0. Whoever claims it so keeps one of the old name | `a1956bb9` | Test: Contracts (`Arrive.cs`, `Highest`). Found by reading |
| Possible, with the same rule: two plugins outbidding each other for one prop without end | You refused each claim, however often it came | After five refusals of one pair it is theirs. The count goes when the prop changes hands or the pair leaves | `a1956bb9` | Test: Contracts (`Arrive.cs`, `Again`). Found by reading |
| Possible: another character coming back under a pair's code had what you had allowed the one before, once: the 18+ ways, a DPS's spot, toys, the toy remote | Those were emptied by the next frame, not as the pair went | All of it goes as they go. Only the same character gets a "once" back | `b71c3820` | Test: Contracts (`Arrive.cs`). Found by reading |
| A pair whose hand you hadn't agreed to could make your other hand let go, by naming you in a swap of places | A swap didn't ask whether you two hold hands | Only with somebody you've agreed to hold hands with | `3066a12c` | Test: Contracts. Found by reading |
| A pair out of sight left a hand that was letting go for one more frame | Owner, hands and leashes were cleared in different places | They are cleared together | `dd9de886` | Test: Gone. Found by reading |
| An "always" to an 18+ leash or carry was shown nowhere and couldn't be taken back | It had no tick | **18+** is a row in the permissions, for pairs and auto pairs, in the permissions window, the cog's menu and the summary | `84486328`, `f76d61d5` | Test: Contracts (`ConsentAnswers.cs`) |
| A yes to a plain leash was told to the pair as a yes to all of theirs, an 18+ one too | One word for all leashes of somebody | A new word, `lx`, says which single ones it leaves out: [architecture.md, 5.72](architecture.md#572-consents-every-yes-and-no) | `84486328` | Test: Contracts. An older version shows that leash as before |
| "Once" to a DPS let the pair use toys on you, milk and stroke you too | They asked whether a DPS is allowed, not which | They go by the DPS tick. The hand of the DPS you agreed to stays, at its spot | `84486328`, `238bee24` | Test: Contracts (`ConsentAnswers.cs`) |
| An auto pair's code changed: opening their permissions and saving anything gave the new code what the old one had been allowed | The window read the old answers as they were | It reads them by the rules for a new code | `2e863cd4` | Test: Contracts. Found by reading |
| Two posed holding hands in GPose, a way picked in one's row and then in the other's: the higher one showed, not the last | Each row kept its own pick, and they tied | The last pick replaces the other | `7cad7154` | Test: Contracts (`PosedHands`). Found by reading |
| Two who picked a way of holding hands at the same moment saw two different ones | Whoever came first in the list won | The higher number does, on both sides | `95de22bc` | Test: Contracts. Found by reading |
| A no to a partner animation was lost with the connection, and the pair went on waiting | It counted as answered, and wasn't said again | Said once more on the new connection | `71176713` | Test: Contracts (`Arrive.cs`, `AnimBack`). Found by reading |
| "Once" to an 18+ carry let an 18+ leash through too, and the other way round | One "once" for both | Each has its own | `f76d61d5` | Test: Contracts (`ConsentAnswers.cs`) |
| Unused, a "once" outlived **Stop All**, one to a kiss for ten minutes | Stop All ended what was going on, not what was allowed | It ends every "once". Ticks, refusals and mutes stay | `51f57b61` | Test: Contracts (`ConsentAnswers.cs`) |
| The merge itself: 0.1.1933's new words for a no weren't known to what shortens a state that is too long | They are new | They are never left out | `07a7407` | Test: Contracts (`Arrive.cs`) |
| One feature that couldn't be put into words kept all of your state from pairs, a refusal or a let go too | One method wrote all of it, without guards | Each writes alone. One that throws keeps the words pairs last had, the rest goes on, and it is said once | `164ef66e` | Test: Contracts (`Writers.cs`). Found by reading |
| An auto pair's old state could come back over a newer one, or their old character after they had connected again | A state that had to wait for them to be found was tried again later, whatever had come since | What waits is dropped once something newer comes or they disconnect | `59350e56` | Test: Contracts (`Arrive.cs`). Found by reading |
| Looking at a pair's sounds made an entry in the settings | Reading and changing went by one method | Only a change makes one | `1e110739` | Test: Contracts. Found by reading |

## Fluids, climax and shaft

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| A pair's big heart in a DPS made you come too (#51) | It counted as everyone's climax | `SharedClimax`: the climax of whoever pressed it. The sequence still plays for everyone, so the animations stay in step. An actor's Cum is that actor's. In GPose it stays everyone's | `b2acd77` | Test: OwnClimax |
| With only a hand, mouth or breasts on another, the big heart did nothing and still took the wait | A side effect of the change above | You come by it | `f377742` | Test: OwnClimax |
| In first person with the head hidden, shots at your own face missed or landed in the neck | The hidden head was measured as drawn, so shrunk | Hits, the place kept on the skin and the eyes take the head as posed. From PR #110 by CalandraH, with changes | `a25f3c4`, `bca6342` | Test: DrawnBone |
| After a pull-out the mess could lie off the skin with Customize+ on. Landings lagged behind a fast body | Bones were measured too late | You are followed from the start of the rope. Bones of whoever a shot could land on are asked for every frame. What PR #110 itself reports was already right here, by reading | `a25f3c4` | Reading |
| An open mouth could shut round what was in it, on a body that isn't measured, when something asked where the mouth's middle is: a DPS does, and the DPS window with its spots open | The question put every bone of the mouth back to where the game had it, and forgot how it was posed | It only reads now (`PosedBones.Start`) | `54dbd13b` | Test: Skeleton, which fails without it. Found by reading |
| A shaft made longer by Customize+ went through legs and balls when soft, and a stroking hand held it too low (#113) | Customize+ changes the bones after us, so we knew only the model's length | `ShaftsDrawn` measures how long each stretch is drawn, and the next frame goes by it | `4bbf0d0` | Test: ShaftsDrawn |
| Bones that Customize+ moves bunched up on a soft or swinging shaft | Its offsets are for a straight, hard one | New option **Keep Customize+ spacing (experimental)**, off by default, your own body only. From PR #95 by ginqueerjay, with changes (`SoftSpacing`). New wire word `pst`, only sent with it on. Older versions ignore it | `4fb0444` | Test: SoftSpacing, with a stand-in for Customize+ |
| With that option the spacing could be put on twice or taken off for nothing | That Customize+ runs before us was forgotten every frame after twelve tries | It stays known | `b65a8cc` | Reading. No test is possible offline |
| Sweeping in one place for over 8 s forgot where you had swept, and a pair's puddle could come back | A spot was noted four times a second and 32 were kept | One place is one spot (`SweptSpots`, 64 places) | `5d1d004` | Test: Fluids |
| A flood falling a long way lost its stream at the hole | Past 40 points the newest was dropped | The oldest goes | `48e9183` | Test: Fluids |
| In a DPS a chosen face was never worn, whatever **Play in emotes** said, and with reactive faces off there was no face at all | Whoever is in a DPS got its mood, and the chosen face was dropped before the switch was asked | The chosen one is worn with the switch on, or with reactive faces off (`IdleFaces.ChosenWorn`). A pair's only when their state says that the switch is off: on isn't told | `c4046b02` | The fault: reported by a user, and Reading. Test: Skeleton, all 32 cases. Not tried in the game |
| With the head hidden in first person, what lay on your head, or a hand on it, went down into the neck, and slid out again over about ten frames once the head was seen | The hidden head is drawn half a metre lower. That was taken for something Customize+ does, and eased out | `SkinNow` takes a hidden bone as posed. The first measure after is taken as it is, and an old one of the hidden head isn't used | `d30ea9f3`, `c121d3ee` | Test: Fluids (`HeadCases.cs`), which failed before: 0.52 m off, then 0.27, 0.14; and 1.0 m where nobody had measured in between. Not tried in the game |
| With more than 64 pairs' puddles noted, whose they were was forgotten, so more than 24 of one pair could stay | The list was emptied when full | The one not asked for the longest goes (`Newest`) | `4324701b` | Reading. Test: Fluids, `Newest` alone |
| **Push out** was grey for a filled actor you control outside GPose, unless you were filled yourself | The heart asked about you | It asks about whoever the button is for | `953d3c76` | Test: Fluids |
| A second person's string or drip was dropped while one was running | There was one for everybody | One each, for up to four people | `ba23eca9`, `545ac670` | Test: Fluids |
| Somebody could stay paused, too fast or too slow after a sequence or a recording, if the target or partner was changed before it was stopped | Speeds were given back to the group picked then, not to those whose speed was changed | Each speed is kept with its actor and animation, and given back to that one | `49e1b0bd`, `99466870` | Test: LineUps. Found by reading |
| With a soft shaft that Customize+ or its swing moves, cum started beside the tip | The move to where it is drawn was added twice, for a measured and for a clicked tip | Once | `99fbfc04` | Found by reading, not tried in the game |

## Sound

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Possible, but never switched on: the game's equalizer left with our table when the mix went away | The table was only given back to one that could be found again | Kept until it can be read, given up after 3 s; a table that isn't ours is left alone | `4d55bc39`, `f420b79e` | Test: Sound |
| `SlappyEars.dll` stayed loaded when it was still loading as the plugin unloaded | Nobody took it any more after 5 s of waiting | Whoever comes last gives it back | `b946dcd5` | Test: Sound |
| Possible, but never switched on: a crash after a reload, when another plugin still calls through our table | Table and dll were freed | Both stay, two tables at most, and are used again after a reload | `6787cb04` | Test: Sound |
| All sounds stayed off until a reload after one bad clip | One flag for everything | A clip that can't be read is left out alone, since `bba1f67` only for a while. When playing fails, the output is opened anew after 5 s | `f7bae56`, `bba1f67` | Test: Sound for the output, FilesAhead for trying again. No real device |
| Silent, though the output counted as open | A stop right after the start was missed, and the plain output was never listened to | Both are watched, from before they play (now in `SoundOutput`). One that stops within 5 s waits as long as one that couldn't be opened | `aab9a2d` | Test: Sound. No real device |
| Sounds stopped following the game's output device after one error, for the session | A flag that nothing cleared | Looked for again after 5 s, doubling to 60 s. The default device meanwhile. Under Wine it isn't looked for, as before | `a635051` | Reading |
| A DPS sound set, or a voice of the moans, stayed silent after one failed read | Kept as "none" for the session | Read again after a while (`ReadAgain<T>`) | `76317c0`, `f036845` | Test: Fluids for the sets. Voices: Reading |
| The frame waited for the sound driver: at the first sound, when a device went away, and every 5 s with none there | The output was opened and stopped in the frame | Both in `Background`. The frame takes over a finished output | `bc858c3` | Test: Sound, on made-up outputs. The wait itself was found by reading |
| Each clip, each take of a slap too, was read and resampled in the frame that first wanted it | - | Read off the frame, the short ones as the plugin loads | `bba1f67` | Test: Fluids (`ReadCases.cs`). Found by reading |
| One sound at a place that isn't a number could silence all others until the output was opened anew | Its loudness wasn't one either, passed the check for "too quiet", and stayed in the reverb for good | Such a sound isn't played | `90b9f9b` | Test: Sound. Found by reading, never seen |
| With a default headset that has "Xbox" or "controller" in its name, our output was closed and opened again every 3 s | It was taken for a controller's, and left for the default, which is the same device | It stays when the default is the one it is on | `df4c52d` | Test: Fluids (`ReadCases.cs`). No real device. Found by reading |
| With sound of the game's process on two devices, ours went from one to the other every 3 s | Ours is always on one of them, so the other one always looked like the game's | Each further move waits longer, up to a minute. Slowed, not gone | `df4c52d` | Test: Sound. Found by reading |

## Settings and files

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| A short hitch at each change of a setting | Every `Save()` wrote all settings and the sync file on the game's thread | `SettingsStore` writes a second after the last change, 10 s after the first at most, on a worker, to a file beside that is swapped in. At once on unload, logout, a change of character and a new sync code | `c7bc930` | Test: SettingsStore. Game 3: written after 1.06 s; kept through off, reload and unload. The first save after a load still took 78 ms: next row |
| The first save after a load held a frame up for 57 to 78 ms | Newtonsoft makes a getter for every setting the first time settings are made into text, 1040 methods. The warm-up compiled only our own code | The warm-up makes the text of a copy of the settings, and of an empty sync file, beside the frames (`SettingsStore.Warm`, `WarmSaving`) | `f3fb6c8` | Test: FirstUse, which fails on the build before. Game 6: no hitch, longest frame 20 to 31 ms, three loads |
| Settings of another version were lost at the first save | Unknown fields were dropped | Kept (`JsonExtensionData`), at the top level of the file | `c7bc930` | Test: SettingsStore. Game 3: a made-up field survived |
| A failed copy of your settings in GPose could have written fresh ones over yours | The failure gave new settings, which were saved | Nothing is written then | `c7bc930` | Reading |
| An old file was written up to about fifty times at its first start | Each migration step saved | Saved once. The file from before is kept as `settings_before_<version>.json`. A step that fails leaves the file alone | `3ced138` | Test: SettingsStore, Contracts |
| The same version number stood for different migrations in the two lines | 49 to 51 were used twice | New steps go by name (`Settings.Migrated`). The version stays 51 | `3ced138` | Test: SettingsStore |
| Four settings of the old arm would have vanished from people's files | They went with the arm in `064c834` | Back in `Settings`, read by nothing, so an older version still finds them | `5e433b4` | Test: Contracts |
| Exported poses and recordings cost one long frame | Written inside the bone update | A worker writes them, also when the plugin unloads by then. A recording's text is still made in the frame | `b701626` | Test: FilesAhead |
| A key for climax, carrying, a leash and four more, held while you typed, ran its command as typing ended | A key wasn't noted as held while shortcuts were off | It is, so only a new press counts | `0734e535` | Test: ToyStrokes. Found by reading |

`publish.yml` has `inherit_errexit` again, so a failed upload stops the release script (`03bfa75`). Reading.

## Turning off, unloading, logging out

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| An error in the first parts of turning off or logging out left out the rest | Three separate lists, partly without guards | One table, `StopAll(why)` in `Unload.cs`. Each part is guarded and says at which of the three it ends. Failures are logged as `[stop] TurnedOff: 'hug' failed` | `bfae7e8` | Test: StopAll. Game 3: off, on, stop, unload and reload without an error |
| Camera zoom, walking, the movement setting or the target circle could stay changed after turning off | Only unloading put them back | Turning off does too. Some parts moved, as each now has one place | `633bd16` | Test: StopAll. Game 3: the walk mode was as before |
| Background work could still run after unloading, in code that was gone | 32 places began work with `Task.Run`, and unloading waited for five things only | All of it goes through `Background`: told to stop first, waited for near the end | `31648b4`, `96ba63e` | The fault: Reading, no crash was traced to it. Test: Background, StopAll (the order). Game 6: no thread of ours left after ten reloads |
| An arm being worked out could go on after unloading, in code that was gone | It queues itself on the thread pool in every frame, and nobody waited for it | Counted in and out by `Background` (`Enter`, `Leave`), refused once unloading has begun, waited for with the rest | `a1b9777f` | The fault: Reading, no crash was traced to it. Test: Background, for such work; the arm's own isn't in it. **Not seen in the game** |
| Unloading could hold the game up for far longer than 5 s | The hand's ghost, two lots of files, the stats and the known codes were waited for one after another, up to 5 s each | One wait for all of it, 5 s at most, and the log names who is still at it. The loose models keep their own wait | `79e2dc5`, `96ba63e` | Test: Background for the limit. Reading for the rest |
| Work that waits for the game's thread would have held that one wait up to its end | Unloading has the game's thread | The skin's question to Penumbra, a photo's copy and the props' folder wait with the token. A message for the chat isn't queued any more by then | `5f3c80c` | Test: Background, for such a wait. Its use in the plugin: Reading |
| A question about a skin, queued for the game's thread, still asked Penumbra after we had gone | Its turn came later | It answers nothing then | `4cbfb97` | Reading |
| APE's thread that measures bodies went on after unloading: to the end of the body it was at, then 2 s waiting for the next | `Dispose` was only called when it was off or the zone changed, and it isn't counted as work of ours | It is told to end. It isn't waited for | `adb698a` | Reading. Test: StopAll (the order) |
| Unloading would have waited for work nobody needs any more | APE's warm-up, a skin's reading and the undressing's lookup ran to their end | They stop between methods, models and mods | `4cbfb97` | Reading |
| Unloading in the same second as a photo froze the game for 5 s | Dalamud reads the picture off the card as a frame is drawn, and none is while we unload. We waited for it | The wait goes with the token. Dalamud writes the file with the next frame, after we are gone | `9528fe0` | The fault: Game 6, 6.05 and 6.04 s in 2 of 3, and the files whole although no frame came until we were gone. The fix: Reading. No offline suite draws a frame |
| Kisses, moving mouths and stroking hands still counted as going on after turning off, and after a logout those and who is carried. Nobody reported it | Turning off emptied the DPS and the carries, a logout the DPS only. The others stayed until their makers ran again | One row in `Stops`, `scene`, empties all five | `2bc0a36` | The fault: Reading. Test: StopAll, one of each going at both ends |
| You were down on your knees at once when the plugin was turned on again. After a logout a kneel waited at its address for whoever came there | Nothing emptied `kissStances`. Bones were posed for half a second after turning off (1.4 s since `06e1df3a`), getting up takes 0.9 s (1.35 s now), and one held down after a kiss doesn't get up at all | The row `kneels` in `Stops`. Turned off, nobody is held down, and what is left once bones aren't posed is over. Logged out, it's over at once | `47304a3` | The fault: Reading. Test: StopAll. Not tried in the game |
| Crouched, a leg turned for a frame to where another body's leg had been. Nobody reported it | An ankle or toe that couldn't be read skipped working out that leg, and the thigh went by what was left from the last body | A leg that can't be read is left alone in that frame | `c9a71826` | The fault: Reading. Test: Leaning, a toe and an ankle. Not tried in the game |
| Crouched by the wheel, off and on: you went down again. In GPose the same, if you had picked somebody else there and left while it was off | The level is put back by a part that only runs while the plugin is on | The row `crouch wheel` in `Stops` puts it back, with those kept in GPose | `0853fe6`, `65404e9` | The fault: Reading. Test: StopAll. Not tried in the game |

With 0.1.1933: turned off while passed out, hands, DPS and kisses with you were refused until a reload, as nothing cleared who was out. The row `passed out` in `Stops` does (`cdcb813`). By reading; StopAll holds the order.

If the order of stopping looks wrong in the game, `633bd16` is the commit to look at, for the wait for background work `96ba63e`.

**Still so:** building an arm's body and unpacking the props can't be cut short once begun. Sync's connection closes on unload without saying that you let go, as before.

## GPose

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| Another plugin's loading and saving of a DPS preset took the edited actor away for a moment | Presets only knew the settings being shown | They are handed the settings. Through IPC always yours; the bar in the window goes by the page | `d0ea3eff` | Test: Contracts (`40c56632`) |
| On an actor's DPS page some reset buttons, and the search for changed settings, could go by yours | They weren't handed the page's settings | They are | `ae2ddad0` | Reading |
| With an actor's settings open, picking a liquid's spot in the general settings set the actor's | The picker went by whoever was being edited | It goes by the settings its button stands with, on your own body | `639fae8e` | Reading |
| Your copy in GPose had its look made anew though nothing had changed | Nobody asked whether anything had | Only after a change | `c66383ec` | Test: Contracts |
| A hand held on somebody was gone after GPose | Going in, your copy isn't there for about 30 frames. `ApplyHands` (`Hands.cs`) let go of both hands because of that, before `GposeSaveHands` (`GPose.cs`) had put them aside | Going in or out, they are kept until then | `793e3ce` | The fault: seen in Game 3, and in the older 0.1.1824. The fix: Game 5, kept in all 7 rounds with the test copy and an actor. Cause: Reading. No offline test is possible |
| With the plugin turned off in GPose, the DPS settings from before were written over later changes | Putting them back only ran with the plugin on | It runs either way | `fc2b0d6` | Test: SettingsStore |
| A pair with your name (another world) and you got each other's settings, hands and DPS | Copies were found by name, and a GPose copy has no home world | Penumbra is asked whom each copy was made from (`Presence.CopyOf`, `IsCopyOf`, `OriginalOf`). Without Penumbra it goes by name, as before | `920aa5e` | Test: Contracts (`Copies.cs`) |
| A DPS that turning off had ended was posed again when the plugin was turned on again inside GPose | What was kept to be taken along into GPose outlived turning off and logging out. Older than `Scene` | The row `scene` in `Stops` empties it too | `68e74d5` | The fault: Reading. Test: StopAll |
| An actor's own settings took your mouth's speed as you had changed it in its row, where both were set to the same. Where they were set to another, yours went back to what is set. Only outside GPose, where the row is asked, so hardly anybody can have met it | `RateNow` compared the row with whatever settings stood in place of yours | Only your own settings look at the row | `daa4f13` | The fault: Reading. Test: Contracts (`ActorsOwn.cs`) |
| The same with the spot the drool comes from, in the general settings and in the face window; there a pick was given up at once if it wasn't the actor's face | The same | The same | `e3870ddf` | Reading |
| An actor with a profile of their own bobbed or licked by your settings until their style was made | Your settings were the fallback | Theirs are asked for | `f0b61c8b` | Test: Contracts (`ActorsOwn`). Found by reading |

## Interface, first frames, drawing

| Seen | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| After an error while drawing, every window's text could be icons, or as big as another window | The font and the zoom weren't put back when something threw | Both are, whatever happens; the phone's caption too | `14ce409b`, `6e061a76`, `54003835` | Test: Garbage for the first two |
| The first frame after a start took over 100 ms | Every part of the windows' side ran for the first time in one frame | `FirstRuns` spreads them, 8 ms a frame. Single slow parts still take as long as they take | `a2ed58f`, `b312329` | Test: FrameSteps. Game 3, five reloads: 78 parts, 2 to 3 ms at most in one. A game started with the plugin on was not tried |
| A hitch at the first hover over somebody | Penumbra was asked file by file on the game's thread | Only the collection is asked for there. The files and `human.pbd` are read on the worker (`ModPaths`). A collection that can't be asked so goes the old way | `37b54c2` | Test: FilesAhead, Contracts (`Hover.cs`) |
| The first phone after a load held a frame up, 23 to 89 ms | Part of it: where the camera's collision is turned off was looked for then, through the whole of the game's program (22 ms, measured outside the game). The rest isn't measured apart; the hook of the phone's camera is made in the same frame, and still is | Looked for while loading, beside the frames (`FindCameraSweep`, `Warm.cs`) | `2f16f9b` | Test: FirstUse. Game 6: step `phone` 0.5 to 1.0 ms, three loads |
| The first look put on an actor holds a frame up. **Only a small part is fixed**, the bug is [still open](#seen-in-the-game) | Dalamud makes a call to another plugin anew for each set of types. The rest is in the other plugins' own first calls | Dalamud's side is made ready while loading, beside the frames (`WarmGates`, `Warm.cs`) | `3d3457c` | Test: FirstUse, whose three checks for it fail without `WarmGates`. About 3 to 4 ms less, outside the game. Not seen in the game |
| Nothing showed that a part had stopped | - | The main window says "Paused after errors, tried again by itself: ..." | `268c397` | Reading |

## Less work each frame

Step 2.6. These change nothing a player should see. **No time was measured for any of them.** The numbers are bytes left for the garbage collector in one frame, by `tests/Garbage`: the built plugin outside the game, with nothing held, no skeleton, prop, toy or leash. Whole frame, `002d72f` against `39f1389`: 12,120 to 9,720 alone, 12,672 to 9,800 with a pair. More in `performance.md`.

| What | Commit |
|---|---|
| Who runs before us on the render is looked at ten times, then once a minute, not every second (`OrderLooks`) | `e2fd464` |
| Weapons are noted for bodies we touch, not for everyone near (`FirstTouch`) | `417fd82` |
| Test data about your hands is made only while its view is open | `0c33aa4` |
| Working lists are lent, not made anew (`Spare`): held and swinging parts, leashes, walking, kisses, phones, faces | `52d661e` |
| The same for hands, signs and held hands | `6e7a4a8` |
| GPose: a copy is looked for once a phase, links are hashed only when a plugin listens | `7d8ce4e` |
| Props and smoke | `e7caa6b` |
| Toys in hand, their bones by number | `752c176` |
| Leashes and the ground under a chain | `1226304` |
| Whose skin a shot lands on is worked out once a frame, not twice | `0742ec1` |
| Fluid kept on bodies | `a5821ba` |
| Squirting and milk | `eff3dd1` |
| Mouths: bones by a map kept for each skeleton | `f75c687` |
| DPS, soft shafts, faces, floods, climaxes | `e07ab8e` |
| A stand-in's rest pose is worked out once for each skeleton (step 2.4; Test: Skeleton) | `68d9f00` |
| Every skeleton's rest pose is worked out once, for skins, minions and the shaft's measuring too (`Rig.Rest`; step 3.7) | `5d5083e` |
| A model is read and parsed once for the points, the surface and the shaft's measuring, not up to three times (step 3.7). Since `4b3df3e5` a whole outfit is, by APE's reader (steps M9 to M16; Test: SkinKeeper) | `bab2e9a` |
| What somebody wears is looked at once in half a second for all who ask, two people in a frame (`WornLooks`; step 3.7; Test: SkinKeeper) | `e8afe73` |
| Asking for a skin's surface copies nothing in the frame any more (step 3.7) | `611519c` |
| The reverb isn't worked out while nothing is in it (Test: Sound). On the output's thread, not the game's: [performance.md, 2.6](performance.md#26-sound) | `91f3515` |
| Whoever is crouched before the hands: 96 bytes a frame to 0 (step 6.6a) | `9c150f2b`, `66291398` |
| A shaft that is in someone leaves nothing for the garbage collector: its bones are found once for a skeleton, the lists are lent or used again (step 6.5j). By reading, not measured | `024cb9ca` |
| Putting a prop down: a look's places are copied once for a look, not each frame, 16 KB each time (step 6.4e; Test: SurfaceLook) | `f3e3778f` |
| Whether a prop's spot is on somebody: asked again after 100 ms or for another spot, not each frame, and without a list of everybody's bones (step 6.4e; Test: SurfaceLook) | `58da737b` |
| The line-up's step, with nobody in a DPS: 88 bytes a frame to 40, alone and with a pair (step 6.5i; Test: Garbage) | `13bdb127`, `3cb15845` |
| Who is in something, and what their voice goes by, are put into lists that are lent: `moans` leaves nothing for the garbage collector while nobody is in anything, before 64 bytes a frame (step 6.5c; Test: Garbage) | `a4a05b8f` |
| The toy remote's toys on a body leave nothing for the garbage collector each frame, but for the ring, which still asks for the shaft's line, a new list each time (step 6.4f; Test: ToysOnBodies, which would miss an array of up to about 270 bytes) | `dd12b889` |
| Your state, put together some 30 times a second: 13.7 KB each time with two pairs around, now about 1.2 KB once its code has been compiled for good. Both counted offline, in slightly different setups (step 5.2; Test: Garbage, for each writer) | `48c69c13` |
| The step `pull out` makes no list each frame any more; 40 bytes to 0 (step 6.2g; Test: Garbage) | `3c85fb95` |
| Eyes shut by liquid keep one list a face instead of a new one each frame (step 6.2e; not counted) | `0eb107f8` |
| Animation Sync makes no lists while nothing goes on (step 6.1e). By reading, not measured | `9b90bc0a` |

## Log and tools

| What | Commit |
|---|---|
| Ordinary events are no warnings any more. Tracing goes through `Log.Trace(area, text)`: information, only with logging on, same words. **Search for INF, not WRN.** A warning now means that something didn't work. Test: Fluids (`LogCases.cs`) | `1c89bfa`, `e39aab4`, `7db7e65` |
| `/slappy pose record <label>` (dev): 60 frames of every bone, for `tests/PoseCompare`. `/slappy perf test crowd`, `gpose` and `props`. The report also has the median and frames over 40 ms | `5b2fbb5`, `dda963a` |
| `/slappy step` lists the frame's steps, `/slappy step fail <name> [seconds]` (dev) makes one throw | `268c397` |
| The support log (#115): the last three sessions, always kept, one file to send, without names. [architecture.md, 5.13](architecture.md#513-the-support-log). Test: SupportLog, Fluids (`LogCases.cs`), CrashNote. Game 6: written, marked and exported, nothing that names the player in it. No pair was there | `aa62b09` |
| A look put on an actor: the two `[actor]` lines, for Penumbra and for Glamourer, end with how long each call took and how much of that was compiling. Customize+ isn't timed. Not seen in the game | `1d188cc` |
| What Penumbra, Glamourer or Customize+ throws when an actor asks something of it: one `[actor]` line for each plugin, then none until that plugin has started again. Some of it was logged each time, some never. Test: PluginStarts, for Penumbra | `fad4c88` |

Found in the support log before it landed, by reading. All in `65c922e`:

| What was wrong | Cause | Fix | How sure |
|---|---|---|---|
| Three texts could get into the file to send: what an error said that stopped the warm-up, what an error said while drawing in the picture, and the name you gave a favourite face on the quick bar | Marked as our own text (`OurText`) in a method that was handed them | The error's kind, "an error while drawing", "facefav". Dalamud's log has them whole | Test: SupportLog, for how such a line is written. **No test for the quick bar's**: by reading |
| A null reference when another thread turned logging on while a line was being given | The line asked once whether to build itself, `GatedLog` asked again | The line knows whether it was built (`Built`) | Test: SupportLog |
| Five lines came out whole as "(hidden)" | They chose between two texts outside the line | The choice is inside, or there are two calls | Test: SupportLog |

**Found as the hands' poser, props, drink and leaning, what somebody plays, the logs' names, the Honorific title, the jiggle, your own toys and the recorders came out of `Plugin`.** None of it was seen in the game since.

| Seen, or possible | Cause | Fix | Commit | Sure |
|---|---|---|---|---|
| The ghost of a hand left its grip's width on the real hand of that side, and took it on from there | Both eased in the same fields | The ghost has a poser of its own | `839fd52a` | Test: HandSet |
| Drunk and sat down, hips and legs could go back to where they were half way down | Bones were put back that nothing posed any more | Only what is posed is put back | `41c87743` | Test: Swaying |
| Somebody drunk who was no pair any more went on swaying for as long as they stood there | Only pairs were counted down | Whoever isn't told of sobers up, but not in GPose | `77f807b7`, `136ea1ee` | Test: Swaying |
| Drunk, you swayed and could pass out in another plugin's animation with a pair, so you no longer fitted each other | Neither asked whether another plugin lines them up | No sway, no jitters and no passing out till it's over | `a21d6486` | Test: Swaying, PassedOut. Found by reading |
| Titles stopped for good after one failed send, until Honorific started again | One flag | Tried again after 5 s, then ever later | `cbb5e305` | Test: Statuses |
| Another plugin's title with our words was taken off | Only the words were compared | All of it is | `b5e73e40` | Test: Statuses |
| The toys' stop key did nothing while typing or with the plugin off | It went through the check for all keys | It asks for itself | `d9e257e6` | Test: ToyStrokes |
| With that, a plain letter as the stop key turned the toys off with the first word typed | - | While typing only with Ctrl or Alt, or a key that types nothing | `211172cb` | Test: ToyStrokes |
| The address of the toys' server was in Dalamud's log | It was told on connecting | It isn't | `60ed8f1f` | Reading |
| The next character you logged in with had your belly full | Nothing emptied it | A row of its own at logout, `belly` | `ed2f715c` | Test: StopAll (the order) |
| `/slappy face record`: with the disk full the file stayed open; a header that couldn't be written gave a second error | The writer wasn't closed when its last flush failed; the skeleton counted as told | Closed in any case; one message, and it stops | `fbce4257`, `c497e30e` | Test: StopAll, Skeleton |
| Captures of a face or a climax are valid JSON on any skeleton, and the file is closed when writing fails, which isn't told as saved any more. Test: LineUps, StopAll | `d9c4bad2`, `86c453f4` |

## Different behaviour a player will notice

1. **Arms look different** in nearly every hold: there is one solver, and the switch **New arm movement** is gone (`064c834`).
2. **Climaxes are separate.** Your big heart brings you, theirs brings them. A pair on 0.1.1885 still comes with **your** heart, as their version decides that itself (`b2acd77`, `f377742`).
3. **Turning the plugin off removes your actors** and the test copy (`6bc9518`).
4. **Leashes and fights work on your own actors**, without a question (`4daedb1`, `aa43b20`).
5. **Legacy movement** comes back only once your character is loaded (`4e82f46`).
6. **A fight invite leaves your hotbar keys alone** until somebody joins (`0de2315`).
7. **Draw in the game's picture** (Grab page, Preview) is a new switch, on by default. Off: no ghosts, smoke, pours or drunk screen; signs and toys show a circle to drag; hands on objects land less exactly (`a231244`).
8. **After a crash** the main window may have a line saying what was running. A click hides it. Ending the game in the task manager gives it too (`695ef3a`). If the plugin had only just begun to draw, drawing is off for that start, with **Try again**.
9. **Previews that an older version switched off by itself stay off.** That can't be told from your own choice. Switch them on again by hand.
10. **Paused after errors** in the main window names what rests (`268c397`).
11. **With loose models off**, a phone, stick, toy or leash shows about 0.6 s after it is drawn, also after a colour change (`d0f706f`). A new colour keeps the old look until its files are written (`7c33e1d`).
12. **The second hand on a prop** may set out a frame or two later the first time (`d48b9cc`).
13. **Hands let go of the test toy** for the moment it is made again, for example in another colour (`b508457`).
14. **Shots land on your own face** in first person (`a25f3c4`).
15. **Keep Customize+ spacing** is a new option, off by default (`4fb0444`).
16. **A message in the chat** when an auto pair's choices are forgotten past 500 (`762e9f1`).
17. **Both hands slap at once**, and a click too soon for its hand goes as that hand's last slap lands. The second button within 0.5 s of the first one's press slaps too, and doesn't take the first hand's elbow. After that it takes the elbow, as before (`0773371`).
18. **A status over your name**, one of 14 fixed lines, by the main window's new Status button or `/slappy status`. Pairs on this version see it. Interface settings: **Show pairs' statuses** (on) and **Show 18+ statuses** (off) (`42e9fb2`).
19. **A support log is always written**, a few files in the plugin's folder, and stays on your PC until you send it. Settings has a new page, **Diagnostics**: **Save support log** makes one file and shows it in its folder. The button **Diagnostics** in the settings' overview used to copy a summary; it opens that page now, and **Copy summary** is there. `/slappy mark` puts a mark in (`aa62b09`).

20. **The mouse leaves a hand alone that strokes in a hand DPS.** Its button grabs without a hand and slaps without one, and nobody walks over for it (`441286c`).
21. **With far too much going on at once**, something can end on a pair's side for a while: a leash, a carry, a DPS, an animation. Your no and your letting go still arrive. Before, nothing did (`eb09284`).
22. **After a game update** copies keep the footsteps of the place they were made in, road steps in water for example, until the plugin is brought up to that version (`e85ac5b`).
23. **The preview of a hand on an object** moves in steps of up to about 7 mm with a slow mouse, and while you stand still it follows changes in your pose only every half second (`f7cfba5`).
24. **In a crowd, hands on somebody new** may have to wait until their skin has had its turn: two are read at once. You and whoever you hold go first (`c836f9f`).
25. **Turned off, everything between people is over at once**, kisses, licking and stroking hands too, and nothing of it is left when you turn it on again (`2bc0a36`, `68e74d5`).
26. **A dragged elbow stays under the mouse.** With the mouse much nearer to another spot of its way round, it goes there by itself, the way the arm can go, also with the mouse at rest (`434621c0`, `ac2c6cd8`).
27. **Passed out, keys with Alt, Ctrl or Shift work,** Alt+S for the chat for example, movement keys among them (`8d419d43`).
28. **In a DPS the face you chose is worn** with **Play in emotes** on, or with reactive faces off. Else, and always with something in the mouth, it is the DPS's own (`c4046b02`).
29. **The toys' stop key** works with the other keys off and with the plugin off. While you type only with Ctrl or Alt, or if it is a key that types nothing, like F9 (`d9e257e6`, `211172cb`). A character typed with AltGr doesn't stop them (`c71e4d32`).
30. **A title in Honorific** comes back by itself after an error, and yours is given back only while ours is still shown (`cbb5e305`, `b5e73e40`).
31. **Your belly is empty** after you log out (`ed2f715c`).
32. **`/slappy stop`**, `letgo` and their other spellings do all that the button **Stop All** does: also the phone and props away, sign and face taken off unless they are set to be kept, loose limbs back, out of a fight (`ee7879cc`).
33. **Strings and drips** run on up to four people at once, you first, then the nearest (`ba23eca9`, `545ac670`). It was one for everybody.
34. **With "Pairs can light and pour for me" off,** nobody takes what is in your hand unless you hold it out to them (`8ca1c5bc`, `2a524a3b`).
35. **18+ is a permission you can see,** for pairs and auto pairs. An "always" from before shows there and can be taken off (`84486328`).
36. **"Once" is for less than before.** For a DPS it no longer allows toys, milking and stroking, and for a plain leash not the 18+ ones (`84486328`, `238bee24`, `f76d61d5`).
37. **Stop All ends every "once" too,** also one not used yet: they have to ask again (`51f57b61`).
38. **Squatting, kneeling and tiptoe are worked out anew.** Hips and knees end some centimetres from where they were. You stay on your knees through a kiss or a change of hands, and don't get up in the middle of a lick (`bf410647` to `06e1df3a`).
39. **Two who hold back between somebody's breasts both come.** Before, the second one's press was lost while the first was building up (`8e844d13`).
40. **An actor's elbow lights up, not yours,** when you point at it with their hands in use (`3af1834c`).
41. **The preview is drawn again after the screen's size or mode changed,** also if nothing was grabbed since (`6b0f70d1`).
42. **A hand round something measured is replaced or eased away** when it can't stay as it is, where it used to jump (`71763beb`, `a9898ff4`).
43. **A part springs back as soon as the last hand is gone,** whichever way it went: the phone took it, a pair left, Stop All (`021dd4c6`). It used to stay pulled.
44. **At tables and walls your hips and knees are some centimetres nearer** than before, the ghost is exactly where you will stand, and knees no longer jump when you step or get up (`07fa71ee` to `25a1d961`).
45. **What an actor pulls with the mouse stays pulled** with its hands off, until the button comes up (`91f86082`).
46. **A handle dragged with the left button goes on when the right one comes up** (`017e471a`). It used to end there.
47. **A hand that slid along something comes off, whatever ended the drag** (`7392c959`), unless the hand lock is on.
48. **An actor that leaves takes its hands with it,** however it goes (`70db2660`). The next one at its place in memory used to get its grabs and the swing of its elbow.
49. **A pose export of somebody who has just gone** is skipped (`dfc7c873`). It read freed memory.
50. **A leash:** a spot you had picked is forgotten if you walk off before you get there (`e5582626`), a button held down is no second click (`989bbc61`), and the camera's zoom is free again once the picker is gone (`8b0843e0`).
51. **A hand that pats after another one stroked** no longer keeps the old stroke (`713fe510`). Voices wait until fingers are really in (`d0caebf7`).
52. **Mouths meet in a shared kiss,** 2 to 5 mm apart at any two heights tried. They missed each other by up to 65 mm (`f826df30`, `28a34a6e`).
53. **Kneeling knees keep a set width** (`0a32f752`), up to 37 cm apart before on an idle with the weight on one leg.
54. **Touch points lie on the skin as the game draws it** also where a piece was made for another race (`83fd71f0`, `bb9687a1`). By the models they were up to 17 mm off on Miqo'te and Au Ra women, 15 mm on Viera women, and up to 185 mm on bones the race's table doesn't list. On 36 ordinary outfits, two for each race, the points somebody can touch moved by at most 3 mm, on 31 of them not at all. Saved spots stay where they were put.
55. **Hidden parts aren't felt.** A shaft that is wholly hidden gives hands no thickness any more (`9fefb304`), and where one mod file supplies several pieces, each has its own hidden parts (`ecb49d45`).
56. **The hand lock stays off when its key is pressed in combat** (`44d24d9d`). It let go and locked again at once. A key still held when combat ends does nothing until it is pressed anew.
57. **Partial undressing goes by the outfit that was clicked** (`da59bc7a`). If you change or are redrawn while it looks or asks, nothing comes off and the chat says so. While a temporary collection draws you, no option of your own collection is switched: the whole piece comes off.
58. **A redraw no longer mixes two outfits** (`e856ecfc`, `70d52363`). What was read of the one before is thrown away, for minions too. The same clothes after a redraw are there without a new reading, and a mod's file replaced without a redraw is noticed.
59. **The ghost's bare hands come from the mod that is worn,** and the timeline recorder names the mod's file of an animation (`e731d48b`, `6eeb5883`). Penumbra was asked under a name it doesn't have.
60. **A key held while you type or while you set it does nothing** until it is pressed anew (`671934f6`): hand lock, mirror, hold hands, let go, undress, kiss, toy motion and the keys in a fight. Setting a key for one of the commands used to run it at once.
61. **Letting go of everything goes on when one thing fails** (`9bff8fb6`). The rest used to stay, and pairs weren't told.
62. **A no to a fight is forgotten once its 15 seconds are over** (`81ece9d4`), and when the plugin is turned off. The list only ever grew.
63. **The hips are level on both knees** (`33ae75ef`). On an idle with the weight on one leg one knee landed up to 235 mm ahead of the other, upright; now 12 mm at most.
64. **Coming up from the knees with the wheel** the soles go down first and the hips rise after (`33ae75ef`). Hips and feet went over 40 mm in a frame at 60 fps.
65. **Out of GPose you are still down on your knees** (`c9b149b8`). You were drawn standing and knelt down again over 1.3 seconds. The same for pairs.
66. **An actor's hand on a table or a wall can be slid** with the mouse (`f69ef1fb`). The drag ended a frame after it began. Your own hand and foot handles are hidden meanwhile.
67. **A hand put on something while you kneel or crouch by the wheel** no longer stands you up in one frame (`cbfcbdfc`). Head and knees went up to 775 mm, and the hips tilted 10 degrees at once. You now come up, step to it and go down again there, 40 mm a frame at most. Knees by a table are level and side by side as anywhere else.
68. **A finger link that another plugin removed and added again** starts afresh (`67c6c809`). Within one frame it used to come back with what it did before.
69. **Asked to undress twice without moving the hand, the same part comes off** (`f6438bbb`). Once your skin had been read again, the second ask, and your own key, went for the whole piece. Both wait up to 3 s while it is being read; if it isn't there by then, it is the whole piece as before.
70. **A skin that can't be read isn't tried again in every frame** (`aab04d2e`), but after 15 s or a redraw.
71. **Somebody redrawn in the same clothes can be touched again** also when they were measured first (`de9d43e1`). They had no skin then till they wore something else.
72. **A mod's model that couldn't be opened for a moment** comes in by itself within some seconds (`bdfab530`). It was missing till a redraw.
73. **A shaft keeps its measured thickness over a redraw** in the same clothes (`6484cb88`), where the thickness setting was used till it was measured again.
74. **Skins of a crowd take 256 MB at most** beyond those in use (`40e5f0a0`).
75. **The palm sits right again after Flip palm is changed** (`21de02d0`). It kept the depth measured for the other side until the next skin.
76. **Every DPS setting is found by Modified and by a section's reset** (`tests/Contracts`, the DPS settings' names). Some were missing from both.
77. **A measured arm no longer bends twice during a climax.** The grasp driver and the stroke both moved it.
78. **A breast let go of before its middle was measured** doesn't hand its sides on to the next hold (`9f2f406d`).
79. **The phone:** the arm is out of the first frame of Back and Me; a selfie opened outside its pitch limits gives the old angle back; tapping to recentre can't throw; the toy remote leaves a phone alone that you took out yourself; elbow, stick, head and back start anew with each time it's taken out.
80. **The support log** gets a file of its own for a session begun in the same second as the last, and a full log no longer swallows the next one's first actions.
81. **Dev window:** "Copy values" on the Phone tab has the toy remote's phone, the zoom and the seated camera too (`80734330`).
82. **Tuning window:** Hold saves the hand debug setting it turns on (`19468895`).
83. **Props:** a caught ball scores again with its next throw; basket streaks and dart rounds end when play stops or the zone changes; a pass is no hit where hitting is forbidden; a prop that is gone no longer stands in the way of a throw; a tossed cigarette from a pair with an unusable rotation lies down normally.
84. **Prop bubbles** don't flicker while the Effects window is open. The gesture "Offer" is called "Show", and how to give a prop away is explained there.
85. **Hoop and dart board** can be put up from the Quick Bar with both hands full (`d4911279`): they stand on the ground.
86. **Hands and the body:** two hands on somebody are each reached for by themselves. A single hand low down: you bow with level shoulders, about 10 degrees further than before. A hand on somebody while a kiss goes on keeps its arm (`61d9aaa5`, `29302e74`).
87. **Show 18+ options** (Settings, Interface; pull request 103, built anew): switched off, no window lists anything 18+, and a pair's request for DPS, undressing or toys gets a no by itself. What runs can still be stopped. Nothing saved is changed (`d706c32e`, `10d01d8c`).
88. **A hand walking back along a rail or an edge** goes as far as the arm gets, without steps. It used to go in tenths of the way, up to 12 mm behind (`6481dbb4`).
89. **A hand left on a wall as you turn your back** came down from across your body with a jerk, 76 mm in one frame. The further across it is, the slower it comes down now, up to 1.3 s (`10342298`).
90. **Body movement late in the frame** (climaxes) leaves feet, knees and hands where they are: feet slid up to 20 mm, knees up to 67 mm, a hand on somebody 43 mm, lips on a spot 85 mm. A nearly straight knee could bend backwards. While somebody is carried, neither's hips and back move with it (`5c2c4cc2`, `597320a8`, `00c49b84`).
91. **Touch is for hands only:** being hit by thrown items and 18+ fluids landing on you are permissions of their own, for everybody and for each pair. Both begin as Touch was (`a023c451`).
92. **With 18+ options hidden,** a pair's request for an 18+ leash or to carry you upside down gets a no by itself too (`a023c451`).
93. **A hand on a pair's hand** is only seen once they've said yes (`a023c451`).
94. **Drunk in another plugin's shared animation,** you hold still and don't pass out till it's over. Passed out already, you get up as it begins (`a21d6486`).

What 0.1.1933 brings is upstream's to tell. Where this differs from 0.1.1933 beyond the list above:

- Pairs' 18+ statuses are hidden until **Show 18+ statuses** is on.
- The drunk sound is on the plugin's own sounds only, not on the game's.
- Coming from 0.1.1885, the props window may open on another tab once: its tabs have other numbers now.

For other plugins: DPS calls from another thread than the game's now do nothing (`13cbaa3`).

## Removed

Everything here did nothing for players on `main` before it went, except the first two rows and the developer tools. Fields of removed settings stay in `Settings`, read by nothing, so older versions still find them.

| Removed | Why | Commit | Settings that stay, unread |
|---|---|---|---|
| The old arms, **New arm movement**, the controls for elbow flip, arm thickness and keeping out of the body, the arm recorder, the jitter readout | One arm. The code is in `backup/old-arm`, not built. The last commit where it ran is `03bfa75`, tagged `old-arm-last` | `064c834` | `ArmRebuild`, `AvoidBody`, `ElbowFlip`, `ArmClearance` |
| Eyes on the phone by the game's look-at (`PhoneLookAt.cs`) | It crashed for some characters. Only reachable by editing the file | `fca19c7` | `PhoneEyesByGame` |
| Body collision of a hard shaft, `/slappy sticks`, `/slappy bend log` | Off for everyone by a constant | `850081d` | `PenisCollides`, `PenisBendMost` |
| Heads turning to you while held by the hand (`HeadLook.cs`) | Off by a constant | `f23c234` | - |
| Hiding the game's windows (`ShowGameUi`) | Hadn't hidden anything for a while | `224f9d9` | - |
| Petting minions | Its pick was commented out | `823be19`, `31cd34c` | - |
| Another source for a climax than the tip (`cumSource`) | Only ever the tip | `86c6240` | `CumDistance` |
| Strand linking of loose drops | No drop was ever linked. `KeptBlob`'s `Behind` fields stay: older versions send them | `d7dc541` | - |
| Five of six `SwingProfile`s | One was used | `275ff4a` | - |
| `GhostSkinBox`, `LastDepth` | Nothing asked for them | `ab61f8a` | - |
| `/slappy floor` (floor watch, dev) | Its question is answered. `/slappy test floor` stays | `522fa41` | - |
| `/slappy freeze` (freeze test, dev) | Its hooks stay in `HeldPlayers.cs` | `5144956` | - |
| Drawing you beside the one leading you (`FollowDrawn.cs`), `kissLegs` | Nothing called it | `292d9f9` | `DelayedFollowDrawn` |
| Members nothing named, in 38 files | Unused | `57a0c8c` | `ToyClears`, `ClimaxSound` |
| `SkinWall.cs`, `GripCapture.cs` | A comment each | `693847e` | - |

Kept on purpose, though it looks unused: the flip camera, the remote phone in hand, `RpTipsy`'s `SetDrunk` and `SetHigh`, the `Debug` members of the skin surface (`DebugHandAnchor`, `DebugPickBrute`), `DpsSectionNames`, and a call of `PenisTipWorld` in `ApplyClimax` whose answer isn't used (it notes the shaft's end for `TipDrawn.cs`).

## Known bugs and limits still open

### Seen in the game

| What | What is known |
|---|---|
| After props, a leash and an actor are put away, one entry stays in the list of loose models (`loose`, `LooseModels.cs`) | On `c4f2c2b`, 2 of 2 runs, five seconds after. Gone on reload. Probably meant, by reading: the actor was still on your leash, so the leash goes back into your hands and is drawn there. Not confirmed. `/slappy prop dev` lists each entry since `ba7f3e2`: it should say "you, slot 0", and be gone once that leash is put away. Anything else is a bug |
| A forearm dragged back on somebody else can jerk by 16 to 22 mm in one frame | On `c4f2c2b`, at about 27 fps, in some runs. Slappy's own build does it too (17.7 mm), so it is the arm's, not the refactor's. At 29 fps it didn't show in 6 runs |
| The first look put on an actor holds a frame up for 72 to 214 ms | On `46ca094` 214 ms, 97 of it compiling, and 98 ms more 0.3 s later. It was first put down to the phone, wrongly: that build's step `phone` also ran the actors, the log names the actor's look given to Penumbra 2 ms before the step's end, and the phone came out only two minutes later. On `c4f2c2b` the step `actors kept` took 121 ms, 1 of it compiling, so compiling isn't all of it. Later looks were mostly under the 40 ms that are logged. The calls go to Penumbra and Glamourer (`ActorLooks.Update`). Dalamud's side of them is ready before since `3d3457c`, which is only about 3 to 4 ms. On `7a50d83`, after a fresh start of the game, two frames of 72 ms; 107 of the 118 ms in the four calls were compiling, nearly all of it in the other plugins, which we can't do ahead. A second actor cost 8.5 ms, 7.6 of it Penumbra taking the mods ([performance.md, 2.3](performance.md#23-single-hitches-seen)). Left as it is |
| The first highball after a load may still hold a frame up | 13.1 ms on `7a50d83`. Outside the game its first frame is 9.2 to 9.9 ms since `cf64ca6`, 6.9 to 7.5 of it compiling. How much is left in the game isn't known |
| A rose or a lighter may still take a frame of 3 ms or more as it is taken | Outside the game 2.0 to 3.0 ms since `76ea337`, and the game was slower than that before. The hold is worked out in one frame. If it is too much there, that search has to be spread over frames or done beside them |

### Arms

What the placed arm can't do is listed in [decisions.md, 2.1](decisions.md#21-apes-arm-is-the-only-one). Expect it mostly in GPose and with grips. Besides, from reading unless noted:

- A grip far across your own body can let go for the shoulder's range: from about 23 to 30 cm across, measured on the ArmReach rig in the review of `064c834`, with the default elbow way. Only on somebody else, and not once the elbow was swung by hand.
- The same hold on your own skin can end with another arm and other fingers, by the moment of the idle animation it is taken at. Outside the game, on a recorded idle, 12 moments with the same spot ended up to 17.9 degrees apart in the hand and 54.5 in a finger; taken anew on the still pose, 0.1 and 0.4. In game 8 the hand was up to 38 degrees apart, so that this is all of it isn't proven. It isn't mended on purpose so far: [decisions.md, 2.1](decisions.md#21-apes-arm-is-the-only-one).
- An arm taken over from the hover's preview by a click can still have a rest of the preview's last look: `ArmPreview.cs` releases its `ArmSlide` and doesn't make a new one, which would be 1.6 MB for each look of the mouse. The clean way is one line in APE: `beat` back to 0 as a hold is taken. By reading.
- A hold whose arm can't be placed at all isn't let go of by distance meanwhile.
- The elbow of a hand leaning on an object, and a knee, can be dragged past what they can do, as in 0.1.1885: they have no limit to ask.
- On measured skin, an elbow dragged fast past its limit can stop a little short of it: a step the arm can't do is refused as a whole. By reading.
- A slap still swinging as the hand lock is let go, or as everything is let go of, ends without landing.
- The chest's turn with a slap is still dropped in one frame when a phone, a fight, a kiss or a crouch takes the body within the swing. By reading.
- While our change to a bone is under 0.2 mm and 0.23 degrees, where it starts from can lag behind the animation for some frames. With a made-up sway and swing up to 0.7 degrees in a frame, not as a slap begins.
- The "Let go" buttons of the GPose window still drop a hand that strokes in a hand DPS, which then takes it again from weight 0. By reading.
- A pair hears at most 5 slap sounds a second from one person, as before. In a fast fight with both hands some slaps are silent for them.

### Phone

- Changing the phone's mode to Me may leave the camera on the lens for one frame while your drawn arm is no longer kept out of the shot. The toolbar and the dev window change `phoneCam` after `UpdatePhone` has run, and the camera follows in the next one. By reading, not seen in the game. Left for 6.6j.

- **Camera follows flips** (dev option) turns no camera: nothing calls `PhoneFlipCamera.On`, so its hook is never made. It was so before the refactor.
- The hook of the phone's camera is still made in the frame of the first phone.

### Drawing

- After a crash in the drawing it is off for one start only. A crash that repeats comes back every second start until the setting is turned off.
- A game that closes for another reason within 300 frames of our first drawing also starts with it off.
- A driver that goes down some frames after smoke or screen effects are first made isn't noted.
- A new swapchain made at the very address of the old one isn't noticed. By reading.
- After the game has made a new swapchain, our views of the old picture are let go of only in the next frame. Whether the game ever makes one, and minds that, isn't known.
- A resize by `ResizeBuffers1` isn't told of. Whether the game ever does one isn't known. By reading.
- Effects are drawn after the nameplates and before the rest of the game's UI. If that moment is missed they go onto the screen itself. PR #108 reports that they cover the UI. In Game 5 the drunk screen didn't, either way: [decisions.md, 13](decisions.md#13-open-upstream-pull-requests). Not tried: upscaling, other resolutions.

### State, copies, objects

- `Presence.Acts` is off: what is kept by address stays until logout. Ask `Presence` before using it.
- Even with it on, a few maps are dropped late on purpose: `kissStances`, `leanBodies`, `oralLegs`, `oralRuns`, `leans`, `Crouching.gposeLevels`, `gposeStanceMoved`, `ropes`, `balloons`, `balloonAway`. The full list with reasons: `tests/Structure/byaddress.txt`.
- An object of somebody else's made in our slot between two looks has the same address and isn't noticed.
- Penumbra's harmless "no cache exists" can still come when a collection is made and deleted within one tick while no character of ours is going: as the plugin unloads, or when a clone of you is made again in that tick. By reading.
- If the game takes over 2 s to run our last job while unloading, loose models, the phone's light and temporary Penumbra files stay until the next load, and the log says `couldn't be taken away`. By reading that can't happen while `CanUnloadAsync` is false: the job then runs at once.
- Some files of the liquids and the leash read a loose model's `DrawObject` by a cast of their own. `ObjectAt` can't refuse that (planned, 6.2 and 6.4).
- Without Penumbra, two people of one name are still mixed up in GPose.
- An actor with settings of its own and the voice "As my character" moans in your character's gender, not its own (`Voices.MaleIn`, planned: 7.1b). By reading.
- While `carry: pose` rests, who counts as carried stays the last known.
- **A saved and a temporary Penumbra collection at once.** Undressing part by part looks for the option and switches it in the saved one, so nothing comes off (`PartialUndress.cs`, planned: 6.1). An actor whose name has a saved collection is given its look and drawn once more, then left as somebody else's choice (`Actors.cs`, planned: 6.7). Both by reading.
- With both looks of a frame taken, somebody back within 10 s is read again instead of getting their skin back. By reading. It only costs time.
- Another minion at a minion's address can have the last one's skin for about a second: what it wears is compared once a second. By reading.

### Fluids, climax, shaft

- `cx` doesn't say whose heart it was. Passed on between two who aren't paired, the strained face can be the wrong one's. The climax itself is right.
- One flood and one pull rope for everybody: floods wait in line, a second rope is dropped.
- `ShaftsDrawn` corrects lengths only. With bones moved one by one and the shaft bent, a hand can be off sideways unless **Keep Customize+ spacing** is on.
- That option is off for 3 s after an error. It isn't quite right for a pair whose profile hands the hips' scale on to the shaft.
- With the head hidden in first person, hits on it, what lies on it and hands on it leave out what Customize+ does to it.
- Picked from the phone's faces, the spot the drool comes from still goes to the actor being edited (`PickPhoneDrool`). By reading.

### Sound, settings, prompts

- A low-delay output that keeps stopping within 5 s is tried again every 5 s. The plain one isn't taken instead.
- If the game's process sounds on two devices at once (another plugin's own output, say), ours still changes between them, once a minute at most. By reading.
- A real headset with "Xbox" or "controller" in its name is taken for a controller's. If it isn't the Windows default, ours never follows the game's sound there. That is how the list of words is meant (`AudioSessions.cs`).
- What is asked for in the moment before the output is open, or before a voice is read, isn't heard.
- Unknown settings are kept at the top level only, not inside a saved pair or preset, nor in the sync file.
- `crash_trace.txt` takes three stacks a second from all plugins together. If another plugin throws every frame, the one that matters can be missed. The crash note isn't affected.
- What keeps names out of the support log are about 85 places that call a text ours (`OurText`). The suite checks how they are written, not what a caller hands to them.
- A setting missing from the list in `SupportSettings.cs` isn't in the export, and no suite says so. A missing command word fails the suite.
- Setting a shortcut for one of the seven command keys runs that command at once: the key is still held as the setting ends (`CommandKeys.cs`). Older than the refactor. By reading.
- A fight's refusals to pairs count for 15 s but are never taken out of their list (`ConsentRules.cs`): one entry for each pair you refused.


### With 0.1.1933

- The first time some of the new things are put down, fed or lifted, how a hand holds them is worked out in the frame. By reading.
- With many props out some work is done each frame although nothing moves. By reading, not measured.
- Drawing after a change of the window's size still goes by our own hooks. Upstream goes by Dalamud's events since 0.1.1933, because of RivaTuner. Planned here too.

### Planned, not done

Of stages 4 to 7 only some steps are on `main` ([README.md](README.md#state)). The stages are described in `architecture.md`. The arm's own work on the thread pool, which waited here, is done (`a1b9777f`).

### The phone's faces

- If the phone is put away while you wear the same expression as before it, which saved face it came from may be forgotten, so the list doesn't mark it (`WornFace.PutBack`). Older than the class. By reading.

## Every other commit

These change no behaviour. They are listed so that every commit of the refactor is in this file.

| Kind | Commits |
|---|---|
| Step for the merge only | `c09b662`. The helpers `4fac0c4` and `b407c4a` and the merges `183b102`, `8755657`, `7997df4`, `cdcb813` (0.1.1933) `0f41bd2` and `8cb9ae30` (pair state and consent, with carrying and the toybox as they had become meanwhile) and `18b13104` (its mends) are merge commits. `e85780b0` tidied up after them |
| Moved or renamed | `1bc399eb`, `eae218e9`, `fb8b7be4` (`Climaxes`, `ClimaxHearts`, `ShaftOpening`, `Sequence`, `TimelineRecorder`, `ClimaxCapture`, `FaceCapture`), `cdce4cfe`, `3f548819` (`LeashRopes`, `LeashArms`), `40e65e71`, `16778cb8`, `f03ad5b1` (`Signs`, `SignSelection`, `SignsWindow`), `45ba26fa`, `01c5266e`, `5d73a08c` (`Leading`, `LedAnimation`, `PairHolds`, `DrawOffset` for the led), `7615ed6b`, `13a0be8f`, `d6dc5d13`, `7aa2cd2b`, `cefdbf06` (`Leashes`, `Balloons`, `LeashCommands`, `LeashYanks`, `LeashReach`), `2da12a1a`, `ae43bfa8`, `633dd928` (`DpsPick`, `DpsSync`, `DpsSession`, `PosedDps`, `DpsCommands`, `DpsFrame`, `DpsRates`), `3a904b3f`, `fb76e964`, `07002b6e` (`PenisModes`, `ShaftTips`, `MeasuredTips`, `PatHands`, `Shafts`), `d6267589`, `506c31e4` (the DPS windows, `HolePresets`, `HoleSeeThrough`, `BodyView`), `08e83f59` (`StatusNotes`, `ServerInfoBar`), `300930f2` (`Kissing`, `KissControls`, `KissBones`), `fb4d383d` (`Hugging`), `d285d138` (`Oral`), `f252f526`, `616a12fd` (`PropOwners`, `PropWords`, `PropSharing`, `PropOffers`, `FlameDrag`), `1661c714`, `4210b858` (`HeldThings`), `563e0cca` (`PropBench`, `PlainModels`), `054f2eb7`, `35873055`, `fda76c3f` (`ServerLink`, `PairRoster`, `PairList`, `AutoPairs`, `KnownCodes`, `OnlineCount`, the pairs' windows), `9d238872`, `6159dc1d`, `5f812799` (`Keys`), `540f5621` (`KeyList`), `388d2fc4`, `cfd2e760` (`HonorificPage`), `112d2e1b`, `3d350c3a`, `a9e9055f`, `f93665f2` (`KeptFluidSync`, `KeptSyncBytes`), `bc87d824`, `16834cb3` (`Fight`), `72c5ea99` (`ToyRemote`), `842d23c3`, `0ff240a9` (`RemotePlayer`, `WantedHold`, `WantedLeash`; its parts), `3ba1bcb1` (`Consents`), `56cdd82a` (`HoldPoses`, `HoldPoseData`), `9be242b2` (`AnimationSync`), `a298c061` (`Perf`), `2a0ea44b`, `9bac5c1c` (`ToyKinds`, `ToyMaths`, `Toybox`, `ToyPosing`, `ToyboxWindow`), `688404aa` (`PropHands`), `c4050ecb` (`PropWay`), `6cf3e149`, `007e34f8` (`PropDoings`, `Bartending`, `BarSips`), `6d1e239f`, `1140f6b3` (`Carrying`), `a55f7ee9` (`CarryPoser`), `f569f96f`, `149f6031` (`Shots`, `ShotHits`, `CumAim`, `CumEyes`), `66f8d3bc` (`Flood`, `PullOutRope`, `Strings`, `Drips`), `07551cfd` (`Jets`, `FluidPick`), `92a60d49` (`Drool`, `DroolMesh`), `30f2b7e2` (`PresenceGame`, `WeaponFollow`), `c781dc25` (`WrapAngle` is `WrapPi`), `4ee1a0ae`, `b44f0611`, `6dab316f`, `7019a86e`, `ae81ccf9`, `114fae90` (`Walker`, its detour in parts), `42dc8998` (`CopyLooks`, `DrawOffset`, `TargetCircle`, `HiddenNamePlates`), `e6e70543` (`Companions`), `bf2b6676` (`SayCumActors`, into `Commands.cs`), `517dacdf`, `31e97cf6`, `1e4f0460`, `2d6509f0`, `1d4a7596`, `6e802a4f`, `32dc50f5`, `e04c6ab4`, `69b82a1f`, `01adcf09`, `f33d8741`, `92a05e97`, `731ac0ed` (`Holds`, `Acting`, `HandHold` and its parts), `4a6033fb`, `360fd797`, `67780e09`, `bbed17ae` (`ActorSettings`, settings handed on, `nameof`), `04705c70` (`Ears`), `5c70c2e9`, `0e06c913`, `772fb97e`, `1492d23d`, `d95e048e`, `a0a1d5bb`, `7c0d3485` (stand-ins, their looks, leash points), `01adac9d`, `5cb90484`, `bb892a2e` (the phone's crowd, the face you wear), `ab6824c1`, `0bbb9bed`, `09b93e3f` (`PairEmotes`), `bc45172e` (hair, loose limbs, cages, knots), `34e3fbba` (the count of skeletons), `86ba1bbc` (one `SkinNow` made instead of two), `89c55d6b`, `5227a8f8`, `d2fff7ed`, `0d9d012f` (`Look`, `Zoom`), `d4d4405d`, `ff1bdd90` (`ModMeta`, `ModOptions`), `9029b76` (`PackFolder.cs`), `860ce2c` and `f5d67a1` (`Plugin.cs` apart), `69ac20e` (`ShaftCollide.cs` is `SoftLog.cs`), `ef94366` (`WrapPi`), `d5d6948` (position and rotation hooks), `7e7d97e` (heartbeat's pace), `20771e8` (`Migrations`), `685a63e` (who's who), `28b6c3a` (`SharedClimax`), `620b76e` (`GameHooks`, `RenderOrder`), `56d9357` (`HandForTheirs`, out of `TryPlanHands`), `e7d8442` (`SoundEngine`, `SoundOutput`'s parts, `SoundClips`, `SoundReverb`, `AudioSessions`), `0ba9726` (`Overlay`, `NativeGhostGpu`), `bfb154e` (`OwnObjects`), `61a405a` and `93bcf64` (`LooseModels`), `a6f12aa` (`Skeletons`: bones, bodies, moves), `0d2df80` (`PluginStarts`), `a5d220c` (`ActorLooks`, `ActorAnimations`), `7f26918` (`PlainMath`, `BoneMath`, `FaceMath`), `a7e8d61` (more of `Skeletons`), `803fba5` (`BodyKind`, `GameCamera`), `78ca975` (`Unseen`), `6e83c88` (`FrameTime`), `feadfb2` (`DpsReset`), `27768bf` (`PropEffects`, `DrinkColour`, `PictureFrames`, `PictureView`, `SmokeFit`), `d484b8d` (what a phone has posed, to `Phone.cs`), `c4f3752` (`PropFaces`, `PropMouths`, `PropHeads`, `PropThroats`), `0075f30` (`GripWork`, `Grips`), `c7c3eb3` (`SkinNow`), `fe11a9c` (`FacePoses`, `ExpressionPreviews`, `IdleExpressions`, `IdlePose`, `TongueRig`, `FaceMotion`), `348289ba` (`Sounds`, `SoundFx`, `PairSounds`), `c35003da` (the legs' and the frame's part of a crouch), `139f42a1`, `981be2ec` (`Crouching`), `900f9940` (bones posed over the game's, a mouth's sounds, a measured tip, each to a file of its own), `d6050f5b`, `8f47d956`, `b3314f47`, `d03fe27a` (a DPS's spots and bend out of `Dps.cs`, and their parts to files of their own), `a4db59f0` (`SurfaceLook`, `SurfaceSpots`), `b6f3d6fd` (`DrawnNow`, `LineUpBones`), `24ea580c`, `5b08e684` (`Arms`, `HandLife`, `WarmList`, `Sided`, `JsonNumbers`), `d47ecf54` (`LegSolver`), `381b7d93` (`Leaning`), `2fc2b30a` (`VoiceTakes`, `Tally`, `DpsSoundRows`, `ClimaxTimes`), `fa963937` (`Voices`, `MoanVoice`, `VoiceTakes` and `RecordedSounds`, each in a file of its name), `51afb0be` (what finds, places and writes a stand-in's bones, into `StandInBones`), `1d6ea4a4` (`IpcFields`), `f50ab6f0` to `caef36f2` (`ApplyHandSet` in parts), `e2f57642` (`HideUnheldStandIns`), `dd37b9f5` (`LookKeys`), `4432efd3` (`PropModels`, `LooseLooks`, `PropPack`, `DrawnModel`), `7b5463d6` (`ElbowPulls`), `d6351efe` (`BoneShape`, `FingerShape`), `7dad24b1` (`Degrees`), `c98d7ea2` (`HandleScreen`), `cd6126c3` (`PassedOut`, `PassedOutBubble`), `a9f6b9f6` (`FluidLooks`, `CumGroup`), `6f0d68aa` (`Contact`; two of Structure's limits are passed from there to `f862c1ba`), `e1ec4abd` (what reads the camera, what holds its zoom), `caf00846` (the phone's camera held, the shot's shape, the bar's buttons), `26ca6480` (`WrapAngle`), `cc003276` (`FaceBones`, `ExpressionStyles`, `FaceLayers`, `IdleFaces`), `722efae4` (`SignTables`, `SignText`), `0c7e0dc7` (`KeptFluid`, `KeptOwners`, `KeptAnchors`, `KeptDrawing`, `Puddles`, `Sweeps`, `CumFloors`), `c0f85a89` (`KeptPieces.cs`) |
| A new way inside, nothing meant to be seen | `9e9e95a7` (a body's bones lent to APE), `7e117066`, `8f5f531e`, `087b4bb0` (the climax sequence is one value), `8e5bff79` (no liquid through `Plugin`), `1126f9df` (reading a sign's place at the phone changes no setting), `c1f8161e`, `4cb67fa9`, `0059e499`, `55e4a5ff` (collarbone, arm bones, shoulder range and phone through APE), `26f23096` to `27bf442f` (`UpdateLead` cut into its parts), `a33e280a` (one walking list), `c05b4d49` (nothing allocated for the led each frame), `a64caf08`, `167315fa` (leashes gathered once for drawing), `b4690238` (one list of notes), `4ec03a12`, `87d00d6b`, `d2a4cc5d`, `e9c12dcc`, `a23b5884` (kissing and mouths: tables kept private, one sequence update read once), `064a290a`, `06323f79`, `8f49d7b5` (props: messages with a history of their own, one table for what is shared), `c373f420`, `792de573` (one way to change permissions), `922e06fc`, `9c209940`, `8a16ea68` (lists and arrays used again), `50c8dd4b` (checks of a fight that decided nothing), `f1c183c1` (`StateIn`, `ArmSync`: [architecture.md, 5.71](architecture.md#571-remoteplayer-what-a-pair-said)), `48396ca1`, `9be5f4b1` (answers kept in one place: [architecture.md, 5.72](architecture.md#572-consents-every-yes-and-no)), `e4fa4dde` (one writer and one reader for the ways of holding hands), `64ca430d` (unchanged toys kept, one look for who is near), `4788d9c7`, `e514902b`, `c6b5c5b5`, `1ec0670d`, `dc39714b`, `613d613b` (prop arms are shown, not handed out; one request a hand; one list of waits: [architecture.md, 5.69](architecture.md#569-prophands-and-propdoings)), `6a39ce50`, `05e9a14f`, `34478634`, `aa2420f7`, `3149095a` (carries apart from their poses: [architecture.md, 5.70](architecture.md#570-carrying-and-carryposer)), `63f82d3c`, `e1ecd146`, `33ed4822`, `7da113da` (floods, drips, jets and drool are asked and told; the jets are steps of the frame of their own: [architecture.md, 5.65](architecture.md#565-the-liquids-that-move)), `11932f14` (one order a frame for the walking: [architecture.md, 5.66](architecture.md#566-walker-what-moves-you)), `cf26ddbc` (copies are asked for, and told on: [architecture.md, 5.67](architecture.md#567-companions-the-copies-that-walk-with-you)), `53d648c` (the slots of `Overlay`), `6a7d3b9` (no locks around loose models and stand-ins), `11a650a` (`Own.MadeAt` out), `0e0de10` (the bodies, `renderFrame` and what hangs on a body are static), `b2e9b68`, `54b4d35`, `285539f`, `d2d5ec4`, `67d31e5` (`Scene`: who is with whom), `ee342ff` (an actor's look put on and taken off by one method each), `61b9f32`, `f103790` (the screen and the frame's time are each set in one place), `06147dd` (`V`, `Q` and `DpsQ` are `ToVector` and `TurnOf`), `3930b12` (reset buttons are handed the settings they are for), `1ba102f` (the state's writers are handed the settings they write: [architecture.md, 5.24](architecture.md#524-whose-settings-the-states-writers-take)), `e6646c9` (a drink's colour keeps what it knows itself), `0dca877` (what props give off: a class for each), `9c17171` (face, head and throat with a prop are asked and told; what is forgotten with somebody is a little more: [architecture.md, 5.23](architecture.md#523-propfaces-the-face-with-a-prop)), `b064ed9` (the grips kept are one object's, no longer static), `5a1667e` (the skins are told whose body is yours), `5b7ee13` (a climax that moves a body is noted on the body), `00d35f9`, `ca577b4`, `fc933f1` (where a skin is now is kept by who has it; what `Forget` covers is a little more: [architecture.md, 5.16](architecture.md#516-skins-and-measured-bodies)), `2a19a2e3`, `83adba56` (whose a sound is, a voice's take and an impact are asked for; which sounds are on is always asked of your own settings: [architecture.md, 5.15](architecture.md#515-sound)), `504611f2`, `9c150f2b`, `8e237587` (whoever is crouched is asked for. Who strokes with a hand and holds hair too is crouched once before the hands, not twice: [architecture.md, 5.27](architecture.md#527-crouching)), `27c1189c`, `63cbcc49`, `7b245a4d`, `1415dbe6`, `a9f601c4`, `bae3ae96` (mouths, holes and measured spots are told and asked; a mouth is worked out, then written: [architecture.md, 5.28](architecture.md#528-mouths-holes-and-what-goes-by-a-measured-body)), `68c04b44`, `d4fe7836`, `d7d21353`, `55617d6a`, `020c9b5e`, `46bdd251`, `da4ba8cf` (a DPS's spots, its bend and the test toy are told and asked; one bend for both shafts: [architecture.md, 5.29](architecture.md#529-a-spot-the-shaft-bent-into-it-and-the-test-toy)), `687a177d`, `08cfbfba`, `e207ed9a`, `b47cedc9`, `611d110d`, `d436c9d0`, `46d41c1a`, `ad7d7a9f`, `41ca9fb5`, `9980ea4d`, `d476b759`, `ef8213ff`, `4621796f` (one way to show and place a stand-in and to write its bones, in place of seven copies and three writers. The copies all asked first whether the model is the right one, so none of them was a cause of a plain model showing: [architecture.md, 5.8](architecture.md#58-our-own-objects)), `59338f06` (`IpcGates`: every gate registered, guarded and taken back in one place; an error in one is logged by the gate's name now), `665a99ba` (what crosses from one part of `ApplyHandSet` to the next is kept in `HandSolve`: [architecture.md, 6](architecture.md#how-a-set-of-hands-is-posed)), `ac00ed40` (`StateOut`: your state by a list of writers), `af9cb919` (`LooseModels`' fields are its own), `76f51ddb` (`Posable`: a prop posed by one thing, weapon model or stand-in. By reading, one thing differs: the pieces of a broken glass would be put in place on a stand-in too, should they ever be drawn with one), `4ca2eaa4` (fingers in a shape are handed the hand's frame), `3e5e14f2` (`HandleLens`), `43943868` (who is out is asked of `PassedOut`, on any thread), `abaf6d7d`, `8b9c6414`, `32ced620`, `81985c2c`, `8f8a5699` (the liquids' stand-ins in one table, whose look a liquid has, what flies sorted by look without new lists each frame, your group: [architecture.md, 5.40](architecture.md#540-whose-look-a-liquid-has-its-stand-ins-numbers-your-group)), `485a5b03`, `0bc1d773` (the fingers are told whose hand they wrap, and a shaft is a value: [architecture.md, 6](architecture.md#how-a-set-of-hands-is-posed)), `15fd7b67`, `7174c863`, `2f1e9e9b`, `9fe6a5dd`, `4362b1a6` (the camera; whether it's in your head is asked of the camera in front, no longer of the manager's first: [architecture.md, 5.41](architecture.md#541-the-camera)), `571ddda2`, `1a5021b3`, `d199bf76`, `dc511694`, `924814ce`, `64196ee0` (the phone's camera, mouse, photo, text and light: [architecture.md, 5.42](architecture.md#542-the-phones-camera-mouse-and-photo)), `04d7809e`, `0a93a3ce`, `2deb9d14`, `bc3d4573`, `fc238547`, `b74c684b`, `b81883a6` (faces: [architecture.md, 5.43](architecture.md#543-faces-as-they-are-worn)), `3766fdfc` (the signs' words written and read from values alone: [architecture.md, 5.44](architecture.md#544-the-signs-tables-and-their-words)), `01de2585`, `3cf451b5`, `4324701b`, `568e6bb0` (one clean-up for all liquids, what is kept in a store of its own, its drawing in parts: [architecture.md, 5.45](architecture.md#545-the-liquids-that-stay)) |
| Log and tests | `fcd6d984` (once a kiss: where both lips come from, and the gap), `13dcd75d` (`/slappy prop dev`: 7919 test props spread out), `ba7f3e2` (`/slappy prop dev`), `3ee52a7` (loose models and lights counted by `Structure`) |
| Put right before anybody used it | `67116fa7` (the merge of two branches asked for the DPS rates before they were made: the plugin didn't start), `85f49b1c` (a call that the merge of two branches had left behind: it didn't compile), `edfd669a` (with a string each, somebody's was taken off as soon as you targeted them in GPose), `205c700` (`SoundClips.Known` didn't know clips read when asked for), `4578582` (hooks made again on another device kept the last one's drawing; a renderer still being made at that moment was waited for in the frame), `8e5f41e` (the hand preview of `f7cfba5` could show at the mouse's old spot when it left between the two hands' plans and came back elsewhere within half a second) |
| Access and names only | `2b624409` (`SurfaceLook`), `88ee0a3` (internal in place of private), `9992aa7` (`Globals.cs`), `97d2abb` (`PropFaces` and its three), `4c3d484` (`SkinPointsNow`), `68f3a6b9` (`/slappy prop dev`, into `RpPropTest.cs`), `ba0d7740` (`PropPack`), `2a8c8d40` (`propPack` is private) |
| Comments only | `a0682f8`, `26851cd`, `3f23d2e` (unloading is on the game's thread; the messages of `c1505f0` and `6a7d3b9` say otherwise, and are wrong there), `b9c94910`, `cc47cb1e` |
| Follow-up without a change in behaviour | `8a68b4d` (a wrong reason taken out of `StopAll`), `bc65ca7` (rows of `StopAll` that `ByAddress` made needless), `9c25944` (`SkinNow` makes nothing anew for each point asked for; by reading, not measured), `14a30e2e` (what the arms keep is set by asking), `e5a45faf` (the arms of hands at the breasts by APE, the elbow where it was: ArmReach), `c6d273a9` (the hover's preview minds your held hand, which `24ea580c` had lost), `34381363` (a warning of the compiler) |
| Tests and checks | `fd6537a1`, `d14cf6aa`, `83d8e798` (HandSet, ArmReach), `d8769ad3` (DpsBend: a folder's name was taken for an error), `e000e173`, `b58762b5`, `4226794b`, `19175b2a`, `66290240`, `87e1cc09` (Contracts: what each tick and each "once" allows), `c9567e76`, `dd96c151` (Props: arm speeds and weights, the waits), `39a546c3` (Contracts: a yes and a no for every way of carrying), `b39ec079` (FrameSteps, Structure), `376aa11b` (Contracts: names of settings), `a766f7ba`, `2659ea3d` (`SlappyEars.dll` built here, its hash checked), `e5fe500a` (Structure: layers), `d4233bbc` (PairEmotes), `ecec12d9` (Structure), `e8752ca5` (Fluids: what is written to a stand-in's bones, by numbers), `add12c1` (Structure: each class's layer, and nine new numbers), `3be3df7` (Gone looks into the classes the plugin has), `ebc5441` (Contracts: an actor's own settings are said, not yours), `a0bf347` (order and garbage with 0.1.1933), `07a7407` (Contracts beside 0.1.1933), `180eba8` (Tumble; loops, the last stage, room for skeletons), `cd2f2c2`, `c6037b1` (Structure, `run.ps1`), `b9bfdbd`, `691513d` (Contracts), `3b428c4` (Gone), `dc3782b` (address-keyed fields), `002d72f`, `bffbd96` (Garbage), `c4f2c2b` (a race in a FilesAhead check that failed once in a while), `701df35` (Garbage counts 194 parts; 187 was written down, so up to seven could have dropped out unseen), `ce84dee` (195, with the support log's step), `2a994e3` (Structure: who makes and deletes characters), `822c26c` (Structure: static members of `Plugin` used outside it, a new limit), `71854d4` (Background: closes only once the first file has begun), `bde9845` (PlainMath), `f69b61f` (Grips), `eb3c727` (FaceTables), `80dd5e66` (Sound: who of the pairs is heard; Fluids: what `Sounds` says in the built plugin. With it the names), `8ebf1ce5` (Crouching), `714ace72` (Skeleton, for `Crouching`'s field), `66291398` (Garbage's numbers down, for `crouch before hands`), `edaeb0f2`, `30fa8388`, `5b79a7bd` (Skeleton: mouths and holes), `c5f45f83` (DpsBend), `71f76fd4` (SurfaceLook), `c4bc2d4d` (LineUps), `e593cd47` (ToysOnBodies), `157ef818`, `6e340b54` (Leaning), `4fe3d06f` (Fluids: voices and a DPS's sounds), `d6c2caa5` (the made-up body several suites share is as large as a person's: its race was read past its end, and once in some forty runs that was a Lalafell's), `95be7a7` (Skeleton: a skin posed, forgotten and asked for in the same frame), `de17f87` (PropTake: what the warm-up has), `691eb31` (the crash note has room for 280 names, was 240; one written by the version before isn't read after the update), `bf3d3694`, `c6be9ead`, `cc2bb779` (HandSet), `8ddbee0d` (PropModels), `b597d000` (Skeleton, HandleScreen), `eebcaabb`, `feeeebfb` (PassedOut), `e269f03f` (a name with a dot finds what is inside a feature), `e5c44ec0`, `588e2660` (Contracts: a reference written from an older build has the crouch, and waits for the props' pack, again), `6ff68db2` (the light's tests ask `PhoneLight`), `1f351b4b` (PhoneCamera), `8ad303cf` (Skeleton: faces as worn), `5e561e8b` (Fluids and ToysOnBodies find what faces are told), `496a069a` (Skeleton: its made-up people were too small, so race was read past their end, and about once in thirty runs one was a Lalafell and a check on faces failed), `fb2eed90` (Signs), `cc192399`, `836295d6`, `5a22899d` (Fluids: what each clean-up takes, what is kept as it is drawn, how many) |
| Limits in `tests/Structure/limits.txt` | `2368a8f` (up, for all that came with 0.1.1933), `5f49583`, `7888df2`, `2960f60`, `2e71d38`, `e084251`, `7628086`, `72ed3ec`, `8c50a04`, `7c9a68b`, `8d60f98`, `39f1389`, `0015eae` (up by one, for the statuses), `19ae5eb` (partial files up by one, for the support log), `73b73be`, `6467e85`, `77fbec7` (up by seven, static members: see `architecture.md`, 8), `4622569` (up by 15, static members: the same place; the rest down), `641d746` (up by ten, static members: the same place; the rest down), `27c249c7` (up by two, a higher layer named, and by five, static members: the same place), `f3100855`, `0e3d9193` (up by 19, static members, by three, a higher layer named, and by three, functions handed over: the same place; the rest down), `8486a6a4` (up by seven, functions handed over: the same place; the rest down), `23ac2dfc` (up by one, static members: the same place; the rest down), `3cb15845`, `ef476dd0` (up by one, static members: the same place), `213aed5d` (up by six, static members: the same place), `62d079f4`, `d61f17b3` (up by 19, static members: the same place; the rest down), `5bbccbb1`, `6ed38e04` (up by two, a higher layer named: the same place), `eb6fa20c`, `c46ac8d8`, `8fbc1970` (up by one, `Plugin`'s fields: the same place), `95944114`, `8da7a3bb`, `0ef0a725` (up by one, a file of forwards, and by four, functions handed over: the same place), `26af95b2`, `f56c7c47` (up by one, a field used in other files: the same place), `62e26a9d` (up by nine, static members, and by two, a higher layer named: the same place), `8d19a72a`, `34061aaa` (up by one, static members, and by two, a higher layer named: the same place; the rest down), `30c9d458`, `37ac9247`, `c0d45be0` (up by one, a higher layer named: the same place), `d80ef560`, `caf5a386`, `bb46ec44` (up by six, static members, and by two, a higher layer named: the same place), `2bfc1ce9`, `54beeacb` (up by eleven, static members, by three, a higher layer named, and by one each, open fields and those another class uses: the same place; the rest down) |
