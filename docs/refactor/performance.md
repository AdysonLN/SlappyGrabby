# Performance: what was measured, how, and what wasn't

Checked against `main` at adb698a, sound (2.6) at 205c700, the drawing's lines in 3.3 and 3.4 at 4578582 (by reading), the skins' in 3.3 and 3.4 at 292983a (by reading), `Scene`'s garbage (3.1) at 68e74d5, a bone by name (3.4) at 203fef2. In the game nothing after 36fe582 is in here but the hand preview's cost (2.7) and taking props (2.3) on 7a50d83, both before their fix, and an actor's first look (2.3) on the same build; offline the first uses (an actor's first look at 1d188cc), a glass's ice and taking a prop (2.3), a hold's new `ArmSlide` (1.5, 34dbfe8), the support log (2.5), sound (2.6) and the hand preview (2.7).
Start with [README.md](README.md).

## 0. Read this first

| Question | Answer |
|---|---|
| Is APE's arm better than PR 96's? | In most of what was measured, not in all of it. Section 1.3 lists where PR 96's arm was better. |
| Was that measured on the refactored build? | **Yes, on c4f2c2b (1.9).** It is as good as before the refactor, within the scatter. All else in section 1 is from Slappy before the refactor. |
| Is the refactored plugin faster in the game? | **Not shown.** After stage 1 one run of each of two builds, on c4f2c2b three (2.1). Each time the held hand was cheaper and idle, props and phone mostly dearer, by up to .3 ms, and the builds differ by more than the refactor. From c4f2c2b to 36fe582, back to back, a held hand costs the same. |
| Has stage 2 been measured in the game? | Yes, on c4f2c2b (2.1). No scene is clearly better or worse than after stage 1. |
| What is certain? | Garbage of the frame steps without a skeleton, counted offline (3.1). |
| Known and not fixed | First look put on an actor 72 to 214 ms (2.3). Posing props about 1.1 ms a frame with eight out (2.1). |

Words used here:

- **ours**: the time all of the plugin's own steps take on the game's thread in a frame. Work on other threads is not in it.
- **median** / **p90** / **p99**: half, 9 in 10, 99 in 100 of the values are at or below it.
- **Debug** / **Release**: the build configuration. "Not recorded" means just that: don't compare such a number with one of your own.
- **by script**: clicks and drags were made by a script inside the game, on the same spots for both arms.

## 1. The arm

### 1.1 What was compared

| | APE's arm | PR 96's arm |
|---|---|---|
| What | `ArmSolver`, `ArmSlide`, `ArmWay`, `ArmEase`, `ArmFlow`, `ArmLean`, `ArmToward` in the submodule `Ape`; used by `source/ArmHold.cs` | pull request 96, upstream d4ec561 |
| Final state measured | Slappy 37b5aec with Ape 4adf1a2 | the "off" side of the switch "New arm movement", added by ece6623 |
| On `main` now | the only live arm. `Ape` is at ee9eb54: after 4adf1a2 came the elbow drag with arms placed from the skeleton (6b96f6c) and the side a roll past a half turn is kept on | not built. Source in `backup/old-arm/Pr96`. Last commit where it ran: tag `old-arm-last` (03bfa75) |

The numbers cover **hands resting on measured skin** (`ArmHold.cs`). They don't cover the holds that go through `PlaceArm`
(`PosedArm.cs`): grips, breasts, butt, tail, ears, hair, holding hands, slaps, GPose, anyone without a measured mesh. 064c834 moved
those from the older arms to APE's `ArmPlacer`. No comparison of them exists.

### 1.2 The comparison in the game

Conditions of the table: 2026-12-25, by script, one bare body, the other a copy of it 45 cm ahead, standing, about
27 fps, Debug. Both arms on the same day with the same scripts. Drags on another body: 3 runs of 16 drags for APE's arm, 2 for
PR 96's. For the other rows the number of runs isn't recorded: take them as single runs. **Bold** is the better one.

| | Own body, APE | Own body, PR 96 | On another, APE | On another, PR 96 |
|---|---|---|---|---|
| Clicks that end within 5 cm of touching | **32 of 40** | 28 of 40 | 23 of 24 | **24 of 24** |
| Palm bone to the spot, median, cm | **3.1** | 3.5 | **2.5** | 2.6 |
| ... p90, cm | **13.4** | 16.4 | 5.2 | **3.0** |
| ... most, cm | 20.9 | **20.8** | 9.0 | **3.1** |
| Drags: frames in which the elbow changes its move by over 5 mm | .37 % | **.24 %** | **.93 %** | .99 % |
| ... by over 10 mm | **0** | .05 % | **.03 %** | .27 % |
| ... the most, mm | **7.6** | 13.4 | **10.9** | 18.0 |
| Drags: the most the hand turns in one frame | 6° | **5°** | **11°** | 75° |
| Drags: way of the elbow for each metre of the spot | 1.20 | **.95** | 1.03 | **.95** |
| Drags: palm to the mouse, median, cm | **5.1** | 5.4 | 6.2 | **5.0** |
| ... p90, cm | 9.4 | **8.4** | 11.9 | **11.5** |
| Until the hand is there, median, s | **.32** | .55 | .29 | **.22** |
| Hands' steps on the game's thread, mean, ms a frame | **.34** | 5.2 | **.48** | .86 |
| ... p99, ms | **.83** | 28.7 | **.86** | 3.9 |

"Changes its move": the step of one frame against the step of the frame before. It is what the eye sees as a jerk.
**.93 against .99 % is no difference**: the three runs behind .93 gave .63, .77 and 1.40 %.

**The last two rows aren't the whole cost of APE's arm.** It is worked out on a pool thread (`ArmWork`), which is not in them. When
that was built, one question took the pool thread 1 to 2 ms at rest and 9 to 17 ms while searching (Debug, in the game, an earlier
state on the same day). PR 96's arm did all its work on the game's thread.

More cases, same day, by script. Number of runs and frame rate not recorded, apart from the first row:

| Case | APE | PR 96 |
|---|---|---|
| Somebody 65 cm away: palm or fingertips on the spot (about 27 fps, Debug, the round before the last changes) | **37 of 40** | 18 of 40 |
| Own other arm: palm on the spot | **30 of 36** | 24 of 36 |
| Both hands round somebody's back, 30 to 60 cm away | **9 of 12** | 6 of 12 |

At 65 cm PR 96's hand arrived sooner, but short: .22 s on average and 9.5 cm off the spot. APE's took .57 s on average there, with the
upper body leaning along (.94 s before arm and lean set off together). Those come from different rounds of that day.

### 1.3 Where PR 96's arm was better

- **Clicked hands on another body**: 24 of 24 against 23, sooner (.22 against .29 s), and much nearer in the worst cases (3.0 against
  5.2 cm at p90, 3.1 against 9.0 at most).
- **Small changes of the elbow in drags on your own body**: .24 against .37 % of frames over 5 mm. Its large ones were worse.
- **The elbow travels less** in drags, on both bodies.
- **The palm keeps closer to the mouse** at p90 on both bodies, and at the median on another.
- **Less deep in the body while dragged on yourself**: over 30 mm deep in 5 % of the measured frames against 17 % for APE's (60 fps, one
  run, Slappy 8dfa821 with Ape faa17e8; not repeated for the final state). `ArmSolver.Buried` allows 8 cm to take an arm, `Deeper` 2 cm
  more to keep it. A cap of 3 cm costs reach: clicks were then 18.7 instead of 13.0 cm off at p90.
- **It never refuses.** In exchange it stretches or twists the arm: 58 % of its resting arms failed APE's joint limits offline, and its
  nearer palm at a few spots came from an elbow turned 60 to 88 degrees sideways past its hinge. Those can't be copied with joint
  limits that hold.

### 1.4 How it got there

| State | Conditions | APE | PR 96 |
|---|---|---|---|
| Before any easing (Ape 58c9619) | in the game, own bare body, 40 clicks, about 50 fps, number of runs not recorded | 27 held, 24 near the spot; elbow over 5 mm in 5.4 % of drag frames; not held in 21 % of them; restless at rest (2.3 %) | 40 held, 29 near; 2.8 %; 4.6 %; 0 |
| Eased twice (Slappy 8dfa821, Ape faa17e8) | the same 40 clicks and 8 drags, 60 fps, one run | 31 on the spot; .29 %; frame p90 / p99 17.5 / 19.6 ms. On another body it was the rougher one: 93 changes over 5 mm in the drags | 29; .67 %; 20.5 / 23.8 ms. On another body 50 changes over 5 mm |
| Beside the frames, leaning, reaching out (fc608fe, Ape 10481fa) | about 27 fps, one run each | own .29 %, another .63 %; clicks 32 of 40, 23 of 24 | .24 %, 1.01 %; 28 of 40, 24 of 24 |
| Clicks pushed harder (37b5aec, Ape 4adf1a2) | the table in 1.2 | until there: own .57 to .32 s, another .50 to .29 s | |

APE's arm was much the worse one before the easing. PR 96's was smooth because it eased; without its easing it was about three times
rougher than APE's was (offline).

### 1.5 What made it smooth, and what must stay

| What | Where | Measured |
|---|---|---|
| Two easings: a held arm goes after a leading one on a spring and is tested itself; a last step carries the speed on where what comes jumps | `ArmEase`, `ArmFlow` | offline drags: hitches from about 16 % of frames to .4 to .7 %. Either alone left visible jerks |
| Depth in the body is a price up to a cap, joints stay hard | `ArmSolver.Buried`, `ArmLimits` | cap 8 instead of 3 cm: clicks 13.0 instead of 18.7 cm off at p90, drags 5.3 instead of 11.9; but over 30 mm deep in 13 % of frames instead of none (offline, on spots recorded in the game) |
| Another spot is looked for up to 60 cm round the clicked one | `ArmFar` (`ArmHold.cs`) | offline, 1,636 clicks: refused 392 to 17 |
| One queue, cheapest first | `ArmSolver` | offline: an arm found with 104 queries instead of 386 at the median, given up after 250 instead of 4,000 to 5,000, same spots |
| The arm worked out beside the frame, one frame behind; the frame puts last frame's arm on the skin as it is now | `ArmWork` (`ArmHold.cs`), `ArmLaid` | in the game, Debug, hands' steps mean / p99 / most: own body 1.3 / 8.1 / 14.8 to .53 / 1.0 / 3.4 ms; another 2.1 / 7.4 / 29 to .64 / 1.2 / 5 ms |
| A way paced frame by frame, from the speed the hand has | `ArmWay.Go` | in the game, in that round's runs: no change of step over 10 mm any more (the final runs in 1.2 have .03 % of drag frames on another body). Offline, 450 ways: the longest 9.9 to 1.7 s, over 1 s 40 to 31 |
| The end of a way isn't taken for a jump | `ArmWay.Pushed` | before, the hand went past its spot by 48 mm at 20 fps, 31 at 30, 12 at 60 |
| A click pushes three times harder than a hand-over by itself | `ArmHurry` (`ArmHold.cs`) | see 1.4 |
| Changes of arm in a drag must pay: nearer by .3 of the way elbow or wrist go | `ArmSlide` | offline: way of the elbow by changes of arm .84 to .63 m for each metre of the spot, changes over 5 mm 150 to 132 of 18,628 frames. At rest they rose from 11 to 30 |
| Resting hands: no step that lifts the palm or straightens the arm, looks in vain come ever more rarely, a new arm must gain 4 mm and half the elbow's swing | `ArmSlide`, `ArmSolver` | next table |
| Each hold taken anew has an `ArmSlide` of its own, so nothing is left of the one before (34dbfe8) | `ArmWork` (`ArmHold.cs`) | outside the game, on the made-up body of `tests/Contracts/ArmAnew.cs`, 3 times 200, all cores busy: 1.6 MB each, .06 to .09 ms at the median, 14.6 ms at most. It's made beside the frame. What it does to garbage collections in the game isn't measured |

Resting hands, offline (`sway` bench, both bodies swaying, right / left arm):

| | Moves over 12 mm a frame, a minute, before | After | Off the spot on average before, mm | After, mm |
|---|---|---|---|---|
| 45 cm | 17.5 / 19.7 | 3.7 / 5.7 | 54 / 59 | 69 / 78 |
| 65 cm | 47.0 / 45.8 | 7.7 / 6.9 | 138 / 138 | 167 / 167 |

Calm was paid for with distance. ("Off the spot after" is from one change before the last; it wasn't written down for the final state.)

What the hard rules cost, offline, on your own skin (548 spots, 160 drags, before any easing): frames with a hitch 3,379 with all rules,
3,345 without the body's, 2,927 without the joints', 1,203 with arm length only. So the "stay out of the body" rule was not what made
the arm jerk; 70 % of the hitches were one-frame jumps to another arm. The rule was the largest cause of refusals after plain arm length.

### 1.6 Tried in vain

Don't try these again without a new idea.

| Tried | What came of it |
|---|---|
| Easing the settings only, no second step | 907 hitches instead of 3,379, but 16 leaps over 40 mm and 8.4 % of poses past the joint limits |
| A polish between the places of the search grid | 3 of 225 spots for 4,000 queries a refusal |
| Another arm in the very frame a hold is lost | dropped |
| 300 instead of 600 queries for the first hold | every click held .12 s later, frames hardly shorter |
| A movement limit that grows with the frame time; a hard joint limit in `ArmFlow` | dropped |
| A stiffer spring for the follower (36 to 45, 55, 70 a second) | twice the hitches, no less lag |
| All four choices in one damped least-squares step | drags smoother (93 against 113), restless on swaying bodies (5.4 / 5.6 and 9.7 / 11.5 against 3.7 / 5.7 and 7.7 / 6.9) |
| Fitting the palm at every reseating of a sliding hand | drags worse: 200 against 113 |
| The elbow's shortest way by relaxation | 15 % less travel, but more ways in the body, and longer ones |
| Pacing a way by its length or by an even share | jerked about twice as much as the pace used now |
| Bent knees to reach more | reached more, decided against by the maintainer |

Known and not cured: for a few frames of a hand-over a joint can be up to 4 times past its limit. A hand-over between far spots can take
up to 1.25 s.

### 1.7 The first click

The first click after a start stood still for **90 to 120 ms**. The cause was .NET compiling methods as they were first used.

- `WarmMethods` (`WarmList.cs`) finds what `Warm.cs` compiles: it goes through every method of an assembly ahead, generic ones made with structs too, plain numbers and addresses among them (cf64ca6): no assembly has those compiled.
- `WarmArm` (`ArmHold.cs`) does that for APE and then takes hold of the belly once on the resting body, unseen, in the background.
- Taking hold once alone brought it to 25 ms. With everything compiled: first frames 1.3 ms on your own body (3.6 to 4.2 before), 5 ms on
  another (8.9 before). In the game, Debug, Slappy before fc608fe, runs not recorded.

New code that first runs on a click gets this for free as long as it is a method of an assembly that is warmed. A new library has to be
added to `WarmLibraries`. Code that a library writes while it runs (Newtonsoft's getters) isn't reached by that: it has to be run once
(2.3).

### 1.8 The arm on another screen, and crowds

A pair's client doesn't solve anything. It is told the finished arm in 23 numbers (`na`) and rebuilds it from bones (`ArmTold.cs`).

| What | Measured | Conditions |
|---|---|---|
| Wrists apart, sender against receiver | .5 to 1.2 mm; .3 to 1.3 mm at the median in a second run | in the game, one client, a second copy standing in for the pair, Slappy 4213bd5 |
| Elbows apart | 12 to 30 mm; the shoulders themselves were 24 to 39 mm apart, idling out of step | the same |
| Cost a hand | .12 to .13 ms, .36 at most | the same, Debug |
| Told again at rest | 1 to 2 times a second (at most 10) | the same |
| Both arms of one person | .24 to .11 ms (Debug), .055 optimised | in the game, 2d486b0 |
| **The same, times 48** | 11.4 to 5.1 ms (Debug); 2.6 to 2.9 ms optimised | 2d486b0, processor 70 to 100 % busy |
| A person with both hands on one body, everything of ours for them | .14 ms a frame; the older scored arm (not PR 96's) .47 | in the game, 8 copies, Release, 2026-12-23. For 48 that would be 6.7 against 22.6 ms: reckoned, not measured |

- **The crowd of 48 was never 48 different people.** One person's two arms were taken 48 times.
- 11.4 is a Debug number, 2.6 to 2.9 an optimised one. Like for like it is 11.4 to 5.1.
- What saved it: only the arm and the bone it hangs from are read, not the whole skeleton once a hand; at most 8 ways are looked for in
  a frame for everybody together (`ToldWaysMost`).
- fc608fe later put told arms on the same motion code as your own (`ArmMoves`). **Neither the cost nor the distances were measured again.**
- Never tried between two real clients.

Your own arms were dearer than upstream's before they moved to the background. Whole plugin, mean ms a frame, 60 fps, 2 runs each,
2026-12-23, against the upstream of that day (before PR 96). Debug or Release isn't recorded:

| | APE | Upstream |
|---|---|---|
| Idle | .17 | .18 |
| One hand on yourself, at rest / sliding | .89 / 1.09 | .51 / .63 |
| Both hands on yourself | 1.41 | .73 |
| One hand on another, at rest / sliding | 1.34 / 1.47 | .49 / .48 |

The worst case was sliding on another: 1 frame in 100 took over 3.3 ms, upstream's 1.4. This wasn't repeated after the arm moved to the
background.

Other costs brought down on the way (in the game, Debug, before the refactor):

| What | Before | After | Commit |
|---|---|---|---|
| Undoing Customize+ on the arms, 3 people | 541 µs a frame | 301 µs | 1cec09b: turns instead of inverted matrices; 77,400 bones within 4e-7 of the old formula |
| Dragging over somebody for 40 s, hands' steps p99 / most | 12.9 / 16.2 ms | 7.2 / 11.2 ms | 199a183. Superseded by the background work |

### 1.9 Repeated on the refactored build

2026-12-26, one script for all three, one after another and then once more in the same order. **A** is Slappy 37b5aec with APE's arm, the
final state of 1.2; **B** the same build with PR 96's; **C** is the refactor at c4f2c2b (Debug; the configuration of the other build isn't
recorded). One character, dressed, and a copy of it 45 cm ahead. 34 to 35 ms a frame in every run. 18 clicks on the own body and 16 on the
copy, once; 96 drags in a cell, 6 runs of 16. In brackets the lowest and highest run.

| | Own, A | Own, B | Own, C | Copy, A | Copy, B | Copy, C |
|---|---|---|---|---|---|---|
| Clicks held | 18 of 18 | 18 | 18 | 16 of 16 | 16 | 16 |
| ... hand within 8 cm | 18 | 17 | 18 | 16 | 16 | 16 |
| Palm to the spot, median / p90 / most, cm | 2.5 / 3.9 / 7.1 | 2.7 / 7.0 / 12.5 | 2.5 / 4.2 / 7.0 | 2.4 / 3.8 / 6.1 | 2.9 / 3.2 / 3.3 | 2.4 / 3.8 / 6.1 |
| Until the hand is there, median, s | .43 | .61 | .44 | .38 | .21 | .36 |
| Drags: elbow changes its move by over 5 mm, % of frames | 1.90 [1.02-2.99] | .41 [.18-.55] | 1.55 [1.11-2.13] | .47 [0-1.02] | 2.71 [2.36-3.09] | .36 [.17-.60] |
| ... by over 10 mm, %; the most, mm | 0; 9.9 | 0; 9.2 | .01; 11.1 | 0; 9.9 | .73; 30.7 | 0; 8.4 |
| Drags: the most the hand turns in one frame | 11° | 6° | 8° | 7° | 73° | 7° |
| Drags: way of the elbow for each metre of the spot | 1.51 | .60 | 1.42 | 1.18 | 1.50 | 1.16 |
| Drags: palm to the mouse, median / p90, cm | 6.9 / 17.1 | 5.8 / 18.7 | 7.0 / 16.6 | 5.0 / 9.9 | 3.9 / 8.5 | 5.1 / 9.7 |
| Hands' steps on the game's thread, mean / p99, ms | .57 / 3.25 | 7.37 / 34.59 | .58 / 3.61 | .68 / 3.26 | .82 / 4.79 | .65 / 2.98 |

- **C is no worse than A** by more than the runs scatter: the refactor didn't change the arm.
- **Where APE's arm is worse than PR 96's**, on both builds: small changes of the elbow and its way on your own body, about 1 cm further
  from the mouse, and later there on another. PR 96's is far worse at clicks and cost on your own body, and at jerks and turns on another.
- **Don't compare this table with 1.2.** Other spots and paths (neutral ones only: upper arm, forearm, shoulder to neck, collarbones), a
  dressed body, another frame rate.
- Before that, at about 27 fps, c4f2c2b was measured beside the Slappy build of that day, also the same within the scatter. There the
  forearm dragged back on the copy jerked by up to 21.5 mm on the refactor and 17.7 mm on Slappy, in some runs. In the table above it didn't.
- Not measured: 65 cm, drags over chest, hips and thighs, the depth in the body, fingertips, and every hold of `PlaceArm`.

Of 3.1, 3.2 and the rest since c4f2c2b nothing was meant to change the arm. That is no measurement.

The scripts that clicked and dragged are not in the repository. To do the same:

1. A bare body you can bring back exactly, a copy of it 45 cm ahead, then 65 cm. Bodies that breathe, not frozen ones.
2. 40 fixed spots on your own body, 24 on the other, clicked one after another through the plugin's own way in (a click, not a hold set by hand).
3. 8 drags on your own body, 16 on the other, at least 3 runs.
4. Each frame note the drawn bones of upper arm, forearm and hand, the asked spot, and the time of the hands' steps.
5. Compare with 1.2 at a like frame rate (about 27 fps). PR 96's arm can be measured only at `old-arm-last`.

If a later build is worse than C, beside C on the same day, it's a fault of the refactor.

## 2. The whole plugin in the game

### 2.1 Frame times

**After stage 1, one run each.**
2026-12-25, the same script for both builds, 15 s a part, 60 fps cap, game window in front, indoors, sync off, logging and timings on,
one character and a test copy of it. Recorded with the plugin's own recorder (4.2).

| | This refactor | The build before |
|---|---|---|
| Build | b897906, after stage 1 | 0.1.1824, a development build of Slappy; commit not recorded |
| Configuration | Debug by the test plan | not recorded |

**The difference is not the refactor's alone.** b897906 also has upstream 0.1.1885 merged and the older arm taken out. Neither
of the two builds the refactor started from (e81d70f, 4787f92) was measured, nor 03bfa75. (7997df4 has the same source as b897906.) Everything of stage 2 came later.

Ours, ms a frame. The game's own usual frame was 16.63 to 16.67 ms in every part of both runs.

| Part | Refactor: median / mean / p99 | Before: median / mean / p99 | Like for like? |
|---|---|---|---|
| Idle | .41 / .51 / 1.18 | .33 / .48 / 1.30 | yes. Median **worse** by .08 |
| One hand held on the copy | 1.00 / 1.15 / 1.98 | 1.20 / 1.33 / 2.50 | yes. Better |
| ... with a smoking cigarette and a glass | 1.85 / 1.93 / 3.23 | 1.53 / 1.63 / 2.49 | nearly: the report counts 2 drawn players against 4 before. **Worse** by .3 |
| ... with more props | 2.20 / 2.21 / 2.73 (8 props) | 1.24 / 1.27 / 1.49 | **no**: the older build refused more than 6 |
| ... with the liquids' colour changing | 2.37 / 2.47 / 3.78 | 1.36 / 1.36 / 1.70 | **no**, for the same reason |

- In both runs the hands' steps still ran in about a third of the "idle" frames, so idle is not quite idle.
- **What grows is posing props**, step `rp props: pose`: .80 ms with 2 props, 1.07 with 8, 1.13 with 8 and colours. Once 12.6 ms, as the
  second prop was first used. Not changed since but for the garbage in 3.1.
- Garbage of ours a frame, mean: 20 / 65 / 87 / 85 / 86 KB against 27 / 73 / 88 / 87 / 87 KB in the order of the table. The whole game
  with all its plugins made 320 to 460 KB.

| Slow frames in the whole run | Refactor | Before |
|---|---|---|
| Frames over 40 ms | 2 (worst 44.9 ms) | 4 (worst 58.7 ms) |
| Spikes by cause: garbage collection, shared by all plugins | 6, worst 44.9 ms | 6, worst 46.3 ms |
| ... the game or other plugins | 5, worst 31.6 ms | 2, worst 30.3 ms |
| ... ours | 1, 26.6 ms (`rp props: pose` 11.1) | 0 |
| ... our code's first use | 0 | 2, worst 58.7 ms |

A spike is a frame half as long again as usual and at least 5 ms over.

**On c4f2c2b, three runs each.** 2026-12-25, the same scenes, 12 s a part, 60 fps cap, game window in front, Debug. Beside it Slappy's
development build of that day (0.1.1824). Ours, ms a frame. The game's usual frame was 16.65 ms throughout.

| Part | c4f2c2b: median, the three runs | ... p99 | c4f2c2b: mean | Slappy: mean |
|---|---|---|---|---|
| Idle | .44 / .62 / .60 | 1.19 / 1.39 / 1.55 | .58 / .72 / .73 | .61 / .52 / .57 |
| One hand held on the copy | 1.14 / 1.15 / 1.23 | 2.23 / 2.23 / 2.18 | 1.27 / 1.35 / 1.39 | 1.61 / 1.45 / 1.53 |
| ... with a smoking cigarette and a glass | 1.76 / 1.99 / 1.94 | 2.75 / 3.01 / 3.39 | 1.86 / 2.08 / 2.08 | 1.85 / 1.84 / 1.80 |
| ... with eight props | 2.02 / 2.19 / 2.20 | 2.72 / 2.62 / 2.94 | not recorded | not comparable, it refuses more than 6 |
| Phone in the hand | 1.20 / 1.17 / 1.17 | 1.54 / 1.46 / 1.38 | 1.21 / 1.19 / 1.18 | 1.09 / 1.06 / 1.04 |

- Held hand cheaper than Slappy's; idle, props and phone mostly dearer, by up to .3 ms.
- `rp props: pose` took 11.0 to 13.6 ms about twice in every run with smoke and a glass (frames of 27 to 29 ms). Slappy's report has no
  such step and no such spike there. Neither the smoke nor that glass: the part goes on to take more props, and both frames are a mug
  being taken. Changed since (bbafef2), see 2.3.
- The other long frames were garbage collections, and the first save (2.3).
- `/slappy perf test` ran through its seven parts by itself, with nobody at the mouse: ours .37 median.

**On 36fe582, three runs.** 2026-12-26, the same scenes, 60 fps cap, Debug, the PC 12 to 58% busy with other work.

| Part | Median | p99 | Mean |
|---|---|---|---|
| Idle | .44 / .41 / .64 | 3.88 / 3.31 / 3.59 | .79 / .73 / .92 |
| One hand held on the copy | 2.08 / 2.37 / 2.57 | 4.00 / 4.08 / 4.06 | 2.28 / 2.16 / 2.31 |
| ... with a smoking cigarette and a glass | 3.07 / 3.03 / 3.16 | 4.66 / 4.75 / 4.79 | 2.86 / 2.88 / 3.00 |
| ... with eight props | 2.14 / 2.18 / 2.26 | 4.73 / 5.09 / 4.63 | 2.32 / 2.37 / 2.40 |
| Phone in the hand | 1.19 / 1.18 / 1.16 | 1.50 / 1.39 / 1.40 | 1.21 / 1.20 / 1.17 |

The held hand looks about 1 ms dearer than on c4f2c2b above. **It isn't:** the camera was nearer. Fingers are only wrapped where they
are seen, within 3.5 m. So both builds were run back to back, three fresh loads each in turn, 12 s, the same camera:

| Held hand, mean | c4f2c2b | 36fe582 |
|---|---|---|
| Camera 2.0 m from the hand | 1.99 / 1.98 / 2.04 | 1.98 / 2.04 / 1.94 |
| Camera 6.65 m from the hand, fingers not wrapped | 1.09 / 1.01 / 1.05 | .99 / 1.01 / .95 |

- The same cost within the scatter. Wrapping (`wrap: touch search`) is about .9 ms of it on both builds.
- Since `f862c1ba` each hand has its own points for it (step 4.3). Offline, a Debug build on a busy PC, four made-up patches of skin, old and new by
  turns, two runs each: the median of `WrapFingers` .24 to 1.04 ms before, .24 to 1.03 now, by patch. Not measured in the game.
- **For whoever measures:** note how far the camera is from the hand. Wrapping runs every other frame, so the median flips between two
  values: compare means.

A crowd, GPose with posed actors, a DPS, a leash, kept fluids and a real pair were **not measured** on any build.

### 2.2 Loading and unloading

b897906, in the game, ten reloads in a row with an actor, a copy, a held hand, a leash and smoke out: loading .89 to 1.55 s, unloading
1.02 to 1.05 s.

c4f2c2b, ten reloads with an actor, a leash and five props out: loading 1.20 to 1.32 s, unloading 1.03 to 1.15 s.

36fe582 (with 3.2's one wait), ten reloads with an actor, a leash, a copy, three props and the phone out: loading 1.50 to 1.80 s,
unloading 1.04 to 1.06 s. With a hand on the copy 1.02 to 1.03 s, right after loading 1.03 to 1.06 s, while a skin's surface was built
1.03 to 1.58 s. Loading is .3 to .5 s longer than on c4f2c2b; the scenes differ, and nobody looked for the cause. Unloaded right after a photo it was 6.05 and 6.04 s
in two of three: a wait for a frame that couldn't come, taken out in 9528fe0 and not timed since. About 1 s of each unload is probably Dalamud's own
wait, not ours: a reload that Dalamud did by itself unloaded in 19 ms.

46ca094, five loads with logging on:

| | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|
| Loading, s | 1.19 | 1.14 | 1.11 | 1.17 | 1.22 |
| Longest frame in 9 s, ms | 561 | 510 | 522 | 553 | 604 |
| Frames over 40 ms | 6 | 7 | 6 | 8 | 6 |

- **Don't read the longest frame as ours.** At the first of these loads the log names another plugin for a frame of 549.8 ms, and no
  slow step of ours was logged at any of them. For loads 2 to 5 it isn't proven, and the build before wasn't loaded five times to compare.
- The steps' first runs went as meant (a2ed58f): 78 parts, 2 to 3 ms at most in one frame.
- Compiling ahead took 948 to 1,365 ms on other threads.
- Idle on the same day for comparison: longest frame 66 ms, 2 over 40 ms in 4 s.

### 2.3 Single hitches seen

| What | Measured | Build | State |
|---|---|---|---|
| First save after a load | 78 ms, 55 of it compiling | 46ca094, once | **gone** (f3fb6c8): on 36fe582 no hitch, longest frame 20 to 31 ms after three loads |
| First save after a load | 68 ms; 77 ms, 72 of it compiling | c4f2c2b, twice | the same, before the fix too |
| First phone after a load | step `phone` 89 ms | 46ca094, once | **gone** (2f16f9b): on 36fe582 step `phone` .50 to .97 ms after three loads |
| First phone after a load | 80 ms, .9 of the frame's compiling | c4f2c2b, once | the same, before the fix too |
| First phone after a load | 63.2 ms frame, phone 24.2 ms | b897906, once | the same case, another build |
| First look put on an actor | 214 ms, 97 of it compiling, then 98 ms .3 s later | 46ca094, once | **open**. Was listed here as the first phone, wrongly: that build's step `phone` also ran the actors ([fixes.md](fixes.md#seen-in-the-game)) |
| First look put on an actor | 122 ms, 1 of it compiling | c4f2c2b, once | **open**. For both: 3d3457c takes about 3 to 4 ms off, below |
| First look put on an actor | two frames of 72 ms; its calls below | 7a50d83, once, after a fresh start of the game | left: it is the other plugins' compiling |
| A mug taken | step `rp props: pose` 11.0 to 13.6 ms | c4f2c2b, about twice in each of three runs | its ice is off the frame since (bbafef2), below |
| A highball taken | the same step, 6.1 to 6.3 ms | c4f2c2b | the same |
| Cup, mug, rose and a second highball taken | the same step, worst frame of each of eight takes 4.4 to 7.6 ms, 1 to 3 frames over 3 | 7a50d83, one run | cheaper since (76ea337), below. **Not measured again in the game** |
| The first highball after a load | the same step, 13.1 ms, 7.6 of it compiling | 7a50d83, once | partly (cf64ca6), below. **Not measured again in the game** |
| Step `hair start` | 49 ms, once | 46ca094 | open, cause not looked for |
| First frame of our windows after a load | over 100 ms 17 times in two logs; 133 and 157 ms at two starts of the game | builds before a2ed58f | spread since (3.3). **A game's start hasn't been measured since** |
| First hover | step `interaction` 45 to 54 ms | builds before 37b54c2 | taken off the frame since. Not measured again |

What the first uses compile, outside the game, on the built Debug dll (`tests/FirstUse`, made for this):

| First use | Before (c4f2c2b) | After (2f16f9b) |
|---|---|---|
| Settings made into text | 1040 to 1042 methods, 61 to 78 ms; 156 ms in one slower run | 1 method, about 1 ms |
| Sync file made into text | 101 methods, 11 ms (one run) | 2 methods, about 1 ms |
| Search for the camera's collision | 22 ms, in the first phone's frame | none in the frame |

The first look put on an actor, the same way, through Dalamud's real gates with somebody made up behind them. What Penumbra, Glamourer and Customize+ do themselves is **not** in it, and that is most of what was seen in the game:

| Part of the look | Without `WarmGates` | With it (3d3457c) |
|---|---|---|
| Its files given to Penumbra | 36 methods | 21 methods |
| What it wears and its sizes | 61 methods | 26 methods |
| Looked at again | 6 methods | 0 methods |
| All three | about 9.4 ms, one run | about 6.0 and 4.5 ms, one run each |

The calls themselves, in the game: 7a50d83 (Debug), one run after a fresh start of the game, from the log lines of 1d188cc. In brackets what of it was compiling, in ms:

| Actor | Collection made | Mods taken | Given to it | Glamourer's look |
|---|---|---|---|---|
| First | 11.7 (10.9) | 49.3 (40.7) | 9.1 (8.9) | 47.6 (46.0) |
| Second | .1 (0) | 7.6 (.2) | 0 (0) | .8 (0) |

So 107 of the first one's 118 ms are compiling. What every look costs is Penumbra taking the mods. Customize+ isn't timed.

- The after values of the first table held in six more runs. The suite checks the methods, not the time.
- The search was 22 ms offline and the first phone 80 and 89 ms in the game. What the rest was isn't known, but it is gone too: the
  step took under 1 ms on 36fe582. The hook of the phone's camera is still made in that frame.
- The warm-up has that much more to do. Before, it took 871 to 1,365 ms; on 36fe582 973 to 1,114 ms for 22069 methods.
- A first save made in GPose also copies the settings (`SettingsToSave`). The suite doesn't measure that.

A glass's ice (`GlassIce`), outside the game, Debug, by a timer made for it that isn't in the repository:

| | Time |
|---|---|
| Settling a mug's six marshmallows, once | 12.0 ms |
| Settling a highball's four cubes, once | 6.5 ms |
| Settling, over the glasses that have ice, median of 7 | 4.3 to 12.0 ms |
| Ice that is shown, each frame and glass | .05 to .14 ms |

- Since bbafef2 the settling is on another thread, and only for ice that is asked for. `tests/Ice` checks that it isn't done in the frame,
  not the time.
- The last row is still in the frame, as before.

Taking a prop, outside the game, Debug, by `tests/PropTake` with `-- times <dll>`: the worst frame of `rp props: pose` in a take, cdd3213 against 76ea337 with cf64ca6 (measured before the rebase, the same changes). Timed twice, both builds each time; the ranges are over both:

| | Before | After |
|---|---|---|
| Mug, and a cup but for the first | 2.1 to 4.3 ms | .6 to .9 ms |
| The first cup | not noted apart | 1.5 ms, in one of the two |
| Rose, lighter | 3.1 to 4.2 ms | 2.0 to 3.0 ms |
| First highball, compiling in its first two frames | 16.2 ms | 10.9 ms, in one of the two |
| First highball, its first frame | not noted apart | 9.2 to 9.9 ms, 6.9 to 7.5 of it compiling |

- The rose took 4.5 to 7.6 ms in the game where it took 3.1 to 4.2 outside with the old code. So it may still go over 3 ms there.
- Outside the game nothing else of ours has run before the first highball. How much of its compiling is left in the game isn't known.
- The warm-up compiles 35419 methods in place of 30250, 4.6 s in place of 4.9 on one thread, one run each outside the game: no slower. Loading and memory in the game weren't measured.

### 2.4 Looking who is there

`Presence` goes through the game's list as each phase starts, three times a frame.

| | A look |
|---|---|
| In the game, 46ca094, indoors with few people | 8 to 11 µs on average, 421 µs at most. One load's average was 33.5 µs, over very few looks |
| Offline, a made-up list of 400 (the game's own list not read) | 4 to 5 µs, nothing allocated |

In a crowd in the game: **not measured**. Aim: under 15 µs on average.

### 2.5 The support log

It is always on, so its cost counts for everybody. Measured offline, by `tests/SupportLog` in Debug, on ce84dee: four runs, the first right after all other suites.

| | Time |
|---|---|
| 60 things going on, shown to `ActionWatch` in one frame | 5.3 to 5.4 µs in three runs, 12 µs in the first. Nothing allocated |
| One line written (`Log.Act`), on the caller's thread | .54 to .58 µs |
| One line held back, as its place says too much | .59 to .68 µs |
| A `Log.Trace` with logging off | .018 µs |

What `WatchActions` reads of the game for it isn't in these numbers. In the game, on 36fe582 and without a crowd, the whole step `action watch` took .01 to .02 ms a frame.

### 2.6 Sound

Step 3.5. **Offline only**, on one PC, while it was built. Nothing of it was measured in the game.

| | Before | Now | How |
|---|---|---|---|
| The reverb, a second of silence, Release | 1.7 to 2.2 ms | .07 ms | `tests/Sound` prints it: the median of 15, beside the old reverb kept there |
| The same, Debug | 11 to 12 ms | .05 to .08 ms | the same |
| The reverb, a second of sound | the same | the same | the same |
| The low-delay output opened | in the frame | off the frame, 7 to 54 ms, the first time the longest | `dotnet run --project tests/Sound -- device`, a real output, silent |
| Let go of | in the frame | off the frame, 5 to 12 ms | the same |
| The 297 short clips read | one by one, in the frame that first wanted each | .3 to .4 s, once, on the warm-up's thread | outside the game |
| Kept in memory for them | what had been played | 20 MB from loading on. All voices and `dps_` sets would be 143 MB more | worked out from the length of the files |

The reverb runs on the output's own thread, so it was never in "ours".
**Dearer:** the 20 MB, and the libraries' warm-up, which the measuring of bodies waits for, begins .3 to .4 s later, as it comes after the clips on the same thread. The second is by reading.

### 2.7 The hand preview on objects

The grab key held, the mouse on something near you, no prop out. In the game on 7a50d83, before the fix, Debug, 10 s a run, four runs with
the mouse on the floor and three beside a copy:

| Ours, a frame | Time |
|---|---|
| Mean | 14.3 to 16.2 ms |
| Median | 10.7 to 12 ms |
| p99 | 25 to 28 ms |
| Step `rp props: pose` | 8.3 to 9.2 ms, every frame |
| Step `interaction` | 5 to 6 ms, 16 to 29 at worst |
| For comparison: the mouse on your own back / on a far wall, no preview / no key | 4.3 / 1.65 / .46 ms |

Outside the game, Debug, by `tests/LeanPreview` with `-- plans <dll>`, on made-up bodies and places, 6aadc4c against f7cfba5:

| | Before | After |
|---|---|---|
| Props posed with nothing held, both arms asked for | 10.1 ms | .13 ms |
| One hand planned on a floor, table, slope or wall, mean | 7.0 ms | 2.6 ms, 6.6 at worst |
| One hand planned round a rail, mean | 12.3 ms | 3.8 ms, 9.4 at worst |

- All 290 plans compared are the same to the last digit.
- Besides, a plan is made less often: with nothing moving the suite allows at most 10 hands planned in two seconds. By count it was some 80.
- **The fix wasn't measured in the game.** The aim: both steps together under 2 ms with the mouse still, no frame of ours over 8 ms while
  it moves. The dearest rail plan is over that by itself, so along a rail a single frame may be too.

## 3. What the refactor made cheaper

Only what is on `main`. "Counted" means counted in the code, not timed.

### 3.1 Work nobody needs (step 2.6)

Landed as e2fd464 to bffbd96. **No time was measured in the game for any of it.**

What the steps of one frame leave for the garbage collector, by `tests/Garbage`. Debug build, outside the game, bytes a frame. Nobody has
a skeleton there, and there's no prop, toy or leash: so this is the plugin with **nothing going on**, not a busy scene. "Before" is 002d72f,
"After" is 39f1389. e2fd464 and 417fd82 were already in "Before", so what they saved isn't in these two tables.

| Whole frame | Before | After |
|---|---|---|
| Alone | 12,120 | 9,720 |
| With a pair | 12,672 | 9,800 |

| Step | Before | After | Commit |
|---|---|---|---|
| `leash` | 752 | 368 | 52d661e, 6e7a4a8, 1226304 |
| `fluids` | 488 | 352 | eff3dd1 |
| `dps`, alone / with a pair | 456 / 488 | 64 / 64 | e07ab8e |
| `hand dps` | 424 | 0 | 6e7a4a8 |
| `soft`, alone / with a pair | 280 / 568 | 56 / 96 | e07ab8e |
| `hands` | 232 | 0 | 6e7a4a8 |
| `leash actors` | 232 | 0 | 52d661e |
| `watching pairs` | 136 | 0 | 52d661e |
| `toybox` | 96 | 0 | 752c176 |
| `carried weapons` | 64 | 0 | 52d661e |
| `balloon` | 32 | 0 | 52d661e |

Since then, counted the same way: `deleting objects` 184 to 0 (c298b00), `emote record` 24 to 0, alone and with a pair (`Scene`, b2e9b68 to 2bc0a36).

After the first batch of steps 4 to 7 (`a1956bb9`): 7,216 to 6,624 bytes alone, 7,296 to 6,704 with a pair, though 217 steps run instead of 209. `fluids` 352 to 0, `carry` 200 to 0,
`pull out` 40 to 0. "Before" is what `garbage.txt` allowed until then. No other step leaves more or less.

Set against the 20 to 87 KB a frame of ours in the game (2.1) these are small. The larger savings should be where something is going on,
and those were only counted:

| What | Before | After | Commit |
|---|---|---|---|
| Debug data of your own hands, for each hand and frame | 3.6 KB, 12 bytes a skin point and two texts | none unless the test views are open | 0c33aa4 |
| One toy in the hand, a frame | 16 arrays, 19 names, 9 lists, up to 16 looks through every bone's name | 0 | 752c176 |
| One open mouth, a frame | about 15 looks through all bone names, 6 maps and lists, 66 matrices or more | 0 | f75c687 |
| One prop out, a frame | 5 queries, 1 set, 3 lists, 4 copies, a comparer | 0 | e7caa6b |
| A worn face, a frame | about 200 bytes a bone of the face | 0 | e07ab8e |
| Anything of fluids kept, a frame | 17 collections and more for each colour, body and stand-in | 0 | a5821ba |
| A shot in the air | everybody near looked through twice | once | 0742ec1 |
| Weapons noted (`FirstTouch`) | for everybody there, twice a frame | for bodies something of ours asks for | 417fd82 |
| Who runs before us on the render (`OrderLooks`) | a stack trace every second | ten, then one a minute; ten again when a plugin comes or goes | e2fd464 |
| A second hand's grip on a prop | worked out inside the frame | by a worker | d48b9cc |
| Exported poses, recordings | the file written inside the bone update | by a worker. The text of a recording is still made in the frame | b701626 |
| GPose: your copy looked for | at least 4 times a frame | once a phase | 7d8ce4e |

Most garbage left with nothing going on, and not looked into: `climax` 2,080, `frame start` 1,440, `toys` 1,280, `arm body` 760, `sounds`
648 (680 before 3.5), `dps speed` 512 bytes a frame.

Since `81985c2c` sorting what flies by look leaves nothing but the looks' names (`tests/Fluids`, `LookCases.cs`): a text for each one
who shoots, each frame. A whole frame with something flying wasn't measured; `Garbage` has none.

The rules that come with it (lent lists, shared lists, `FirstTouch`): [architecture.md, 5.10](architecture.md#510-small-helpers).

### 3.2 Caches by skeleton (step 2.4)

cd92091, 68d9f00, 9bbc637, beb28bf. Made for correctness (see [fixes.md](fixes.md)); **the time was not measured**.

| What | Before | After |
|---|---|---|
| Whether a skeleton is still the same | address, sometimes the bone count | `Skeletons.Of`: once a phase, count, addresses of its lists and 16 bones |
| A stand-in's rest pose | every bone walked up to the root, every frame | once for each skeleton |
| A bone's number by its name | looked through again by several features | one map for each skeleton, `Rig.Names` |
| A full cache | mostly emptied whole, then all worked out again | those of people who have gone are dropped (beb28bf); of what was written on bones, the entries unused for the longest (9bbc637) |

The check itself is a new cost: each skeleton asked for, once a phase.

### 3.3 Off the game's thread, or spread

| What | Before | Now | Measured? |
|---|---|---|---|
| Settings (`SettingsStore`, c7bc930) | every `Save()` wrote all settings and the sync file on the game's thread | text made at most once a second after a change (10 s at the latest while it keeps changing), written by a worker | written 1.06 s after a change, 10.1 s while it kept changing (46ca094, in the game). Making the text is still on the game's thread: about 1 ms outside the game, with nearly empty settings; not measured with full ones. For the first save see 2.3 |
| First runs of the windows' steps (`FirstRuns`, a2ed58f) | all in one frame | about 8 ms a frame, the rest waits | 2.2 |
| First hover (`ModPaths`, 37b54c2) | Penumbra asked file by file, `human.pbd` read, in the frame | only the collection is asked for there; the rest by a worker | not measured |
| A stand-in's look (`WrittenFiles`, 7c33e1d) | material, model and textures written in the frame | by a worker; the stand-in comes some frames later | not measured |
| Letting go of a failed renderer (`OverlaySwap`, 1c3ccec) | in the frame | by a worker | not measured |
| The bones of a pose's lit handle and of the leaning hand (`GhostKept`, 7a95bbd) | a new map each frame | one that is kept | not measured |
| Undressing (63d930c) | Glamourer's state read twice | once | not measured |
| The sound output and the clips (bc858c3, bba1f67) | opened, stopped and read in the frame | in `Background`; short clips as the plugin loads | offline: 2.6 |
| Skins read (c836f9f) | all asked for at once | two at a time | not measured |
| A character's models (bab2e9a) | read and parsed for the points, again for the surface, again for the shaft | once | not measured |
| A skin's surface asked for (611519c) | every bone's rest and parent copied in the frame, the models gone over again | by a worker | not measured |
| What somebody wears (e8afe73) | gone over by each who asked, for everybody in one frame | twice a second for each, two people a frame | not measured |

### 3.4 What may have become dearer

None of these was timed in the game against the build before it.

- `Presence`: three looks a frame (2.4).
- `FrameSteps`: each step has a guard and a note in the crash file.
- `Overlay` (3.3): the swapchain's and the context's address are compared every frame once the hooks are there. While something is shown the
  camera is looked up once more, and each fresh frame is copied with it.
- Who is followed (4d7fb78): a set emptied and copied once each bone update, in place of an array made only when it changed. It is asked by hash,
  not gone through. Nothing more is left for the garbage collector (`garbage.txt` unchanged). In GPose with nobody held, those held before aren't measured any more.
- Bones moved (14547e4): one check of the numbers for each move, not for each bone.
- A bone by name found again (`CachedAnyBone`, 203fef2): 205 ns a call instead of 157, since it asks first whether somebody is there. Offline, Debug, made-up
  skeletons, the fastest of twelve rounds of a million, with the processor at 90 to 97 %. Its share of a frame wasn't measured.
- Models read (bab2e9a): every mesh's triangles are read, and up to 64 parsed models stay for up to 10 s. In a crowd the memory at its peak can be higher than before.
  Skins of people in other clothes, 16 at most, stay 10 s longer (1680c6b).
- The phone's light (c1505f0): while it is on, the list of all that is in the world is walked once a frame to see that it is still there.
- Hits by the body as drawn (bca6342, PR 110): bones of everybody a shot could land on are asked for in every frame of it. The pull
  request's author measured .03 ms for two people; not measured here.
- Stand-ins are looked at .6 s after they are drawn at the earliest (7744302, d0f706f), so with loose models off, phone, toys and leashes
  appear that much later. That is a delay, not a cost a frame.

## 4. How to measure

### 4.1 Offline

| Tool | What it tells | Run |
|---|---|---|
| `tests/run.ps1` | builds Debug, runs every suite but `PerfBench` | PowerShell 7: `tests\run.ps1`, or with names: `tests\run.ps1 Garbage,Structure` |
| `tests/Garbage` | bytes each frame step leaves with nothing going on. `garbage.txt` is the most each may leave; one that throws fails too | `dotnet run --project tests/Garbage`; `-- write` after one leaves less or a step was taken out; `-- show <dll>` for another build |
| `tests/SkinSurface` | among others, seating a hand on 450 points under .2 ms a frame | `dotnet run --project tests/SkinSurface` |
| `tests/Presence` | a look at 400 people: prints the time, fails if it allocates | `dotnet run --project tests/Presence` |
| `tests/PoseCompare` | whether two recorded scenes are posed alike: looks, not time | see [testing.md](testing.md) |
| APE's benches | the arm on a recorded body: `motion` (reach, drags, moving body), `sway` (hands at rest), `lean`, `toward`, `way`, `slide`, `otherarm`, `pair`, `armcost` | in `Ape`: `dotnet run --project Ape.Tests -c Release -- motion <recording>` |

APE's benches need a recording of a body (`Ape/docs/fixture-format.md`). The ones behind the offline numbers here **are not in the
repository**. `tests/PerfBench` isn't either: the script names it, the folder was taken out in 8b92389.

### 4.2 In the game

| Command | What it does |
|---|---|
| `/slappy perf` | the timing window |
| `/slappy perf test` | guided, seven parts of 15 s: idle, preview, sliding, both hands |
| `/slappy perf test crowd` / `gpose` / `props` | the same for a scene set up first: a crowd in sight, four posed actors, eight props. 20 s a part |
| `/slappy perf start`, `mark <what>`, `stop` | a run by hand, with parts of your own |

A run writes `perf\<build>_<time>_report.txt` and `_frames.csv` into the plugin's config folder. The report has for each part fps, ours
(mean, median, p99), frames over 40 ms, garbage, where the spikes came from, and the 20 dearest steps. No names are in it, but the kind
of processor and the picture's size are.

With logging on (`/slappy debug`) the log has, without a run:

| Line | Meaning |
|---|---|
| `[hitch] '<step>' took N ms` | one step took 40 ms or more (in the support log also with logging off, as the next one) |
| `[freeze] our drawing took N ms: compiling ..., garbage ...` | a long frame of ours, split by cause |
| `[spike] ...` | a slow frame with its cause (timings on) |
| `[warm] ...` | how the compiling ahead and the first runs went |

What a step may cost, as set for the refactor: median not over .05 ms worse than the build before, no new frame over 40 ms.

### 4.3 Traps

- **One run proves little.** The same arm gave .63, .77 and 1.40 % in three runs of 16 drags. Make at least three, or compare differences of
  several times that.
- **Bodies that stand still flatter.** Searches that ended well on frozen bodies ran for ever between two breathing ones. Several faults
  of the arm showed only at one distance or one frame rate: use 45 and 65 cm, 30 and 60 fps.
- **Checks with a time limit fail under load.** `SkinSurface` (.2 ms) and `Hooks` (a wait of 2 s) have such. If only those fail while the
  processor is busy, it says nothing; on a calm one it does.
- **Debug against Release.** The told arms took .11 ms in one and .055 in the other.
- **Compare the same scene.** Look at the counts under each part of the report (players, props, hands): 2.1 has two parts that can't be compared.
- **A slow frame is often not ours.** Of the 12 spikes in the refactor's run, 6 were garbage collections of the whole process and 5 the game
  or other plugins. Look at `GC.GetTotalPauseDuration()` before blaming a step.
- **Times on the game's thread miss the workers.** The arm's search isn't in "ours".
- **Totals, not single step names, across versions.** The bone update's steps are timed one by one since 268c397, and names have changed.
- **Look at the drawn bones, not at what the solver says.** What jumped was often behind the solver.
- **The first use after a load is another measurement.** Do each thing once before you time it, or time only that.

## 5. Still to be measured

| What | How | Why |
|---|---|---|
| The arm at 65 cm and over the rest of the body | 1.9 | 1.9 has neutral spots at 45 cm only |
| Frame times of `main` now against c4f2c2b, e81d70f and 4787f92, same configuration, three runs | `perf test`, `crowd`, `gpose`, `props` | 2.1 mixes the refactor with upstream's changes, and nothing since 36fe582 is in it. The same camera each time |
| How long unloading takes right after a photo | five photos, each unloaded in the same second | 6 s before 9528fe0 |
| Why loading takes .3 to .5 s longer than on c4f2c2b | both builds in turn, the same scene | 2.2 compares different scenes |
| `rp props: pose` as cup, mug, rose, lighter and highball are taken, the first highball after a load by itself | the takes in [testing.md, 9](testing.md#9-not-checked-in-the-game-yet) | the aim is about 3 ms at most. On 7a50d83 it was over; not measured since 76ea337, 2.3 |
| The warm-up's time, and memory after a load | the `[warm]` line, both builds in turn | since cf64ca6 it compiles more |
| The hand preview on floor, near wall, table's edge and rail, the mouse still and moving, beside `6aadc4c` | `/slappy perf`, grab key held, 10 s each | the aims in 2.7 are only worked out from parts |
| A crowd of 40 or more, with somebody held | `perf test crowd` | `Presence`, `FirstTouch`, `Skeletons` go by the number of people. For 3.6 beside `fbec079` |
| The first grab on somebody, alone and in a crowd: time until the hand lies there, `[hitch]` lines | beside `7f66ede`, logging on | 3.7 took a part of it off the frame, the landing is still in it. It was never timed |
| The frame time in a DPS, alone and with a pair | beside `34dbfe8`, the build before `Scene`: the median not over .05 ms worse | the questions of 5.1 were never timed |
| Memory with the mouse swept over a crowd, at its peak and 15 s later, and after half an hour in a city | beside `7f66ede`; `skins read` in the perf note | parsed models stay for 10 s now (3.4) |
| Holds that go through `PlaceArm` | by eye and by pose recording | never compared |
| Told arms with the present motion code, between two clients | | 1.8 is older than that code |
| First hover, first stand-in; a game's start with the plugin on | the log lines in 4.2, three fresh loads | moved off the frame, at least in part |
| What Animation Sync leaves for the garbage collector with nothing going on | `tests/Garbage`, alone and with a pair | none by reading since 9b90bc0a. Its two lines are out of `garbage.txt`, so anything it leaves fails there |
| `/slappy perf` before and since it is a class (a298c061) | the same scene, both builds | whether the reports can be compared |
| The step `action watch` in a crowd | `perf test`, `crowd` | always on, only measured with few people (2.5) |
| The frame after Penumbra is back, with several actors out | `/slappy perf`, Penumbra off and on with one, three and six actors | since b3a947a all their mods are given in that one frame |
| First look put on an actor, Penumbra's and Glamourer's calls apart | the times at the end of the two `[actor]` lines (1d188cc), after a fresh start of the game, first and second actor | done once, on 7a50d83 (2.3); not since the looks are a class (650cb0d) |

Planned, not done: the cost of posing props (stage 6). See [architecture.md](architecture.md).
