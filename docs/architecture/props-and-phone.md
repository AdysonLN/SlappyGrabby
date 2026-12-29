# Props and Phone

The props system lets characters hold, place, throw, break, drink, eat, smoke, play with and exchange 3D items. It drives arms, fingers, mouths, throats, particles, screen effects, sound filters and the intoxication state, for you and for pairs. The phone system puts a phone, and optionally a selfie stick, into a character's hand, with its own camera, framing, captions, photo capture, a local crowd poser and a remote-toy handoff.

Frame scheduling, shutdown and model hosting are in [core.md](core.md). Pair networking and consent are in [pairs.md](pairs.md). Window chrome and `ZoomWindow` scaling are in [windows.md](windows.md). The APE solvers are in [body.md](body.md). Actor tracking and knockback yanks are in [people.md](people.md). Remote-toy behaviour in a DPS is in [dps.md](dps.md).

`SlappyProps` is not a project of its own: it is the namespace of the prop code that knows nothing of the game, in files under `source/`, compiled into the plugin's one assembly, `GrabbySlappy`, by `source/GrabbySlappy.csproj`.

```mermaid
flowchart LR
    UI["PropsWindow / PropBubbles / PropHandles"] --> Doings["PropDoings & PropOwners"]
    Doings --> Props["Props & PropScene (SlappyProps)"]
    Props --> Frame["PropsFrame / PropsDrawn / PropHands / PropFaces"]
    Props --> Effects["PropEffects / PropSounds"]
    Props --> Tumble["Throwing / Tumbling / BallGame / Wrecks"]
    Props --> BodyFX["Tipsiness / StandingBody / PassedOut / Ears"]
    Frame --> Models["PropModels (LooseModels / StandIns)"]
    PhoneUI["PhoneToolbar / PhoneButtons / ToyRemote"] --> Phone["Phone / PhoneCamera / PhoneCrowd"]
    Phone --> PhonePoser["PhonePoser & PhoneInHand"]
    PhonePoser --> Models
    Frame --> APE["APE solvers"]
    PhonePoser --> APE
    BodyFX --> APE
```

---

## 1. Frame Schedule, Shutdown, and Pair Sync

Props and phone steps are wired into `Frame.cs`, `Unload.cs` and `StateTable.cs` with the rest of the plugin. The order within a list keeps camera hooks, body turns, hand poses, model placement and cleanup consistent within a frame.

### Frame steps (`source/Frame.cs`)

| Phase | Step name | Entry point | Failure action or ordering note |
|---|---|---|---|
| `Tick` | `loose models` | `looseModels.UpdateLoose` | Looks after loose weapon models before the game's own update. |
| `Tick` | `phone mouse` | `phoneMouse.On` | Puts the window subclass on, on the game's thread, which owns the window. |
| `Tick` | `passed out keys` | `passedOut.KeysTick(...)` | Blocks movement keys while out; `passedOut.KeysFailed` on error. |
| `Tick` | `photo key` | `photoKey.Tick` | Tracks held Space while the phone is out. |
| `Bones` | `tipsy` | `standing.PoseBeforeHands` | Drunk and wired sway and walk before arm posing. |
| `Bones` | `passed out bodies` | `passedOut.Pose` | Plays the fall, out and rise poses before hands. |
| `Bones` | `hands before` | `phonePoser.ForgetPhoneHands()` | Clears the deferred records of hands on phone-turned bodies. |
| `Bones` | `hands` | `liveHands.ApplyHands` | Defers hands on phone-turned bodies (`HandsWaitForPhone`). |
| `Bones` | `phones` | `phonePoser.ApplyPhones(held)` | Poses phone arms, body and head turns, and records held stand-ins. |
| `Bones` | `crowd` | `crowdLooks.Apply(phone.IsOut)` | Turns local crowd actors toward the phone lens. |
| `Bones` | `hands after phones` | `phonePoser.HandsAfterPhones` | Applies the deferred hands to phone-turned bodies. |
| `Bones` | `kiss: pose` | `kissFrame.Apply` | Calls `ApplyPhonesLate` for holders that were moved late. |
| `Bones` | `tipsy late` | `standing.PoseLate` | Late sway and head adjustments after carries and kisses. |
| `Bones` | `rp props: pose` | `propsFrame.Pose` | Steps `PropScene`, poses prop arms and hands, places models, writes bones. |
| `Bones` | `throats` | `propFaces.Throats` | Writes the swallowing neck motion after the step `mouth`. |
| `Bones` | `loose models unposed` | `looseModels.LooseUnposed` | Hides loose models that were not placed this frame. |
| `Drawn` | `prop hands as drawn` | `propHands.RecordRpHeads(); propHands.RecordRpHands();` | Samples heads and hands after Customize+, for the next frame. |
| `UiOn` | `phone crowd` | `phoneCrowd.Find(phone.IsOut)` | Looks for nearby actors to pose as a crowd. |
| `UiOn` | `standard movement` | `walker.GameSettingsTick(...)` | Forces standard movement while the phone is out, and keeps the game's camera from swinging round after you. |
| `UiOn` | `phone` | `phone.Update` | Applies a wished mode, the camera state and sync. |
| `UiOn` | `rp props` | `propWords.UpdateRpPairs`, `propDoings.RpLetUp`, `propsFrame.Update`, `propBench.UpdateRpTest` | Calls `props.Clear` on an unhandled error. |
| `UiOn` | `rp tumble` | `throwing.UpdateRpTumble` | Kept apart from `rp props`; calls `throwing.RpTumbleClear` on error. |
| `UiOn` | `leans and tipsy` | `leanFrame.UpdateLeans`, `tipsiness.Update`, `standing.Update`, `tipsyScreen.Update`, `ears.Update` | Calls `leans.Clear`, `tipsiness.Forget`, `standing.Clear` on error. |
| `UiOn` | `passed out` | `passedOut.Update` | Calls `passedOut.Clear` on error. |
| `UiOn` | `sign handles` | `ballGame.RpShoutsDrawn`, `propBench.RpCountDrawn`, `propHandles.Draw` | Draws score shouts, the draw counter and prop gizmos. |
| `UiOn` | `prop bubbles` | `propBubbles.Draw` | Calls `propBubbles.Clear` on error. |
| `UiOn` | `prop offers` | `propOffers.DrawRpOffers` | Draws the floating offer and feed prompts of pairs. |
| `UiOn` | `passed out bubble` | `passedOutBubble.Draw` | Draws the recovery bubble while passed out. |
| `UiOn` | `interaction` | `placeByGrab.Place` (through `ownActors`) | Left out while `PassedOut.Me` is true. |
| `UiLast` | `phone screen` | `phoneToolbar.Draw` | Calls `phone.PutAway` on error. |

### Shutdown order (`source/Unload.cs`)

`Unload.cs` lists what ends things, and `tests/StopAll/order.txt` pins the order. The entries for props and phone, in the order they run:

| Entry of `Unload.cs` | What it does | When |
|---|---|---|
| "ears given back" | `ears.GiveBack`: what is heard fades back to how it is | unload, turned off, logout |
| "loose models" | `propModels.End`: destroys loose models and the phone's fill light | unload |
| "props" | `props.Clear` | unload, turned off |
| "passed out" | `passedOut.Clear` | unload, turned off, logout |
| "toy remote", "toy remotes felt" | `toyRemote.Stop`, `toyRemote.Logout` | turned off and logout; logout |
| "draw count", "draw count rested" | `propBench.RpCountGone`, `propBench.RpCountStop` | unload; turned off |
| the phone's five hooks | `phoneCollision`, `phoneCamera`, `phoneFlipCamera`, `phoneSnap`, `phoneMouse` come off | unload |
| "phone" | `phone.PutAway` | unload, turned off, logout |
| "camera zoom" | `cameraZoom.LetGo` | unload, turned off |
| "loose bodies" | `LooseModels.LooseBodiesGone` | unload |
| "tipsy" | `tipsiness.Clear` and `standing.Clear` | logout |
| "background work", then "ears" | the end of all background work, then `ears.Dispose` | unload |

Three orders matter:

- Loose models and the phone's light go before the bone update is unhooked, while the game's thread still runs our code.
- The phone is put away before the camera zoom is let go, because the phone never has the camera while the zoom holds it.
- The ears go after the background work, because sounds end in the background and go through them until then.

### Sync wire summary (`source/StateTable.cs`)

| Key(s) | Owner | Payload |
|---|---|---|
| `rpp`, `rps`, `rpd`, `rpa`, `rpk` | `PropWords` | Up to 8 active, held, busy and recent prop arrays with `RpMoreSaid` tags in `rpp`; the remaining IDs in `rps`; full records trickled in `rpd`; a request for a missing ID in `rpa`; a budget hold in `rpk`. |
| `rph` | `PropSharing` | A short-lived exchange signal: what it is about, what is done (a hand on its way to it, a flame at it, not now), and a counter. |
| `rpt` | `Tipsiness` | `[drunk, high, seed, walks]`, with `wired` appended when there is any. |
| `rpo` | `PassedOut` | `[0, wave]` while the waking wave lasts, or `[stage, way, mirror, ageSeconds, shiftY]` while going, out or waking. |
| `ph`, `pht`, `phk`, `phm`, `phw`, `phb`, `phd`, `phr`, `phz`, `phs`, `phx`, `phy`, `phf` | `Phone` | Head-relative offset (`ph`), timestamp (`pht`), look key (`phk`), full pose array (`phm`), baseline flag (`phw`), chest frame flag (`phb`), sparse index and value diff (`phd`), filming flag (`phr`), phone size (`phz`), right-hand flag (`phs`), stick vector (`phx`), stick elbow swing (`phy`), screen facing (`phf`). |

`RpMoreSaid` (`source/RpMore.cs`) appends optional `;`-separated tags after a `~` inside each `rpp` or `rpd` record, so that uncommon state costs nothing when unused:

| Group | Tags |
|---|---|
| Drink, smoke and look | `f` (fill), `c` (count), `x` (cut), `a` (ash), `e` (ashtray ends), `k` (dyes), `Y` (caffeine), `p` (toppings), `S` (placed size), `d` (burn duration), `R` (drag). |
| Bartending and tools | `b` (making stage), `h` (pour ingredient), `l` (pour slowly), `m` (pour amount), `o` (attached on a key), `g` (as gripped), `s` (returns to the pack). |
| Sharing and feeding | `t` (target prop key), `n` (lets in), `u` (partner), `F` (feed). |
| Throwing and shatter | `j` (toss), `w` (wind), `q` (tumble turn), `v` (flight), `i` (through a hoop), `y` (hit), `z` (smash). |

---

## 2. Props: Pack, Models, Slots, and Lifetime

`SlappyProps` holds the simulation without the game (`PropScene`, `Prop`, `PropRig`, `PropFiles`, `PropBaker`, `HoseRope`, `BodyRoom`, `EffectCues`). `GrabbySlappy` owns the game integration: bone posing, rendering, UI and pair sync.

Every prop is described by a `PropRig` loaded from `rigs.json` in the prop pack (`PropPack`). It says its `Kind` (such as `drink`, `smoke`, `food`, `bag`, `ball`, `rope`), grip anchor, bounding box, bone geometry and asset paths.

| Class | File | What |
|---|---|---|
| `PropPack` | `source/PropPack.cs` | Loads `rigs.json` in the background, validates prop types, writes the variant `.mtrl` and `.mdl` paths for looks. |
| `PropFiles` | `source/RpFiles.cs` | Builds the material and model variants of each look, with cloudy drink textures and shatter pieces. |
| `Props` | `source/RpProps.cs` | Owns the live `PropScene`, the map of items, slot allocation, lifecycle events and the backoff after errors. |
| `RpItem` | `source/RpProps.cs` | One active prop. |
| `PropSlots` | `source/PropSlots.cs` | Reserves ranges of object slots for props, flash, wrecks and dev tests. |
| `PropScene` | `source/RpScene.cs` and its other parts | The simulation of holds, actions, gestures, fill levels, faces, throats and effect cues. |
| `Prop` | `source/RpScene.cs` | One prop in the scene. |
| `PropRig` | `source/RpRig.cs` | A prop's metadata and its base bone animation. |
| `PropModels` | `source/RpWeapon.cs` | Draws props, phones, toys, leashes and liquids as loose weapon models, or as `StandIns` when Penumbra's default collection refuses files. |
| `LooseLooks` | `source/RpWeapon.cs` | The looks of those loose models. |
| `PropsFrame` | `source/PropsFrame.cs` | Steps the scene and blends pickups and handovers. |
| `PropsDrawn` | `source/PropsDrawn.cs` | Updates drink levels, ice, toppings, hoses and cloth, and notices spills (`TurnedOver`). |
| `PropBones` | `source/PropBones.cs` | Writes the posed bones onto the models. |
| `PropsKept` | `source/PropsKept.cs` | Keeps what you hold, have at the lips or wear before a zone change and equips it again on arrival. |
| `PropRoom` | `source/RpRoom.cs` | Budgets loaded models and culls by distance. |
| `PropSight` | `source/RpUnseen.cs` | Leaves out arms, fingers, liquid and smoke for owners far away, while the scene's timers run on. |
| `PlainModels` | `source/RpBaking.cs` | Dev: one-bone models for props that stand still. |
| `PropBaker` | `source/PropBaker.cs` | Makes those models. |
| `PropCalm` | `source/RpCalm.cs` | Keeps the bones of a still prop and writes them again, because the game resets loose weapon bones every frame. |
| `PropBench` | `source/RpPropTest.cs`, `source/RpPropCount.cs` | Dev stress spawner and draw counter. |

**A prop from start to screen:**

1. `Props.Equip` checks `PropPack.Ready`, takes a slot from `PropSlots`, creates the `Prop` in `PropScene`, fires `Props.Taken` and registers the `RpItem`.
2. On `UiOn`, the step `rp props` runs pairs' news, `PropsFrame.Update` (room budgets, visibility, `PropsKept.Take`) and the dev bench.
3. On `Bones`, `PropsFrame.Pose` advances `PropScene.Tick`, poses arms (`PropHands`), places the models (`PropsDrawn.Place`) and writes their bones (`PropBones.Put`).
4. On `Drawn`, `PropHands.RecordRpHeads` and `PropHands.RecordRpHands` record where heads and hands were drawn.

**Lifetime.** A prop enters through `Props.Equip`, from you, a pair or `PropsKept.Take`, and blends in. It stays until `Props.LetGo`, which lets the arm lower first, or `Props.Remove`, which is immediate.

Between zones `PropsKept.Keep` keeps what is held, at the mouth or worn. Mouth and worn items come back before hand items, because they pass through a hand first.

`Plugin.HearProps()` wires the cleanup of the other systems to the events of `Props`:

| Event | Subscribers |
|---|---|
| `Props.Taken` | `drinkColour.Look` builds the first material look. |
| `Props.Leaves` | `placedProps.StopPlacing` cancels placing that prop. |
| `Props.Gone` | Frees the loose model and drops the per-prop state of colour, messages, exchanges, flights, throwing, games, held things, hand edits and placing. |
| `Props.Clearing` | Stops tumbling (`throwing.RpTumbleStops`) and clears shards (`wrecks.RpWrecksClear`). |
| `Props.Cleared` | Clears plain models, prop hands, leans, placing, faces and effects. |
| `Props.Failed` | `propHands.RpArmsBack` releases the arms of the failing actor. |
| `Props.Forgot` | Clears the per-actor state of effects, faces and arms. |

**Failure guards.**

- `Props.PutOff(who, ex)` puts one actor off with a growing pause, so that one broken actor never disables the bone hook.
- `Props.PutOff(ex)` clears all props on a failure that is nobody's in particular.
- `PropRoom.None` drops far pair stand-ins when the object table is full.
- The dev bench stops spawning when there is no room for skeletons or frames stay slow.

**Test suites:** `Props`, `PropTake`, `PropModels`, `FrameSteps`, `StopAll`, `Garbage`, `Gone`, `OwnObjects`, `Structure`.

---

## 3. Holding, Grips, Body Clearance, Motion, and Hand Edits

`PropScene` has a character's left hand at `-X`. `GrabbySlappy` and the game's actor space have left at `+X`. `Props.RpHand` and `Props.RpSide` swap at every border.

| Class | File | What |
|---|---|---|
| `PropHands` | `source/PropHands.cs` and its other parts (`RpBringing.cs`, `RpCarry.cs`, `RpEven.cs`, `RpEasy.cs` and more) | Keeps each arm that has a prop, measures the hand, chooses where the hand goes, writes collar, arm and fingers, places props at drawn hands. |
| `GripWork` | `source/RpGrip.cs` and its other parts | Turns a prop and a pose into a hold: finger shapes and contact points, with APE's `HandShapes`. |
| `RpHow` | `source/RpGrip.cs` | How a thing is held: a kind of hold and a thickness. |
| `RpGripped` | `source/RpGrip.cs` | A worked-out hold. |
| `Grips` | `source/RpGripsKept.cs` | Keeps worked-out holds and solves new ones in the background, with a plain fallback for a hand that cannot be measured. |
| `RpCarry` | `source/RpCarry.cs` | The arm that carries something, inside `PropHands`. |
| `PropMotion` | `source/RpMotion.cs` | The way to the lips and back: how far along it is, and the arm for it, worked out by APE. |
| `PropLife` | `source/RpMotion.cs` | The little movement there always is in an arm that holds something, from one seed and the time, so that pairs see the same. |
| `PropArms` | `source/RpMotionData.cs` | The fitted arm tables for resting and at the lips. |
| `BodyRoom` | `source/RpClear.cs` | A height profile of the holder's skin, so that bulky props stay clear of the body and its clothes. |
| `PropOver` | `source/PropOver.cs` | Smooths a prop's change from one grip or hand to another. |
| `PropWay` | `source/RpEven.cs` | A prop on its way from where it was to where it is had now. |
| `EvenHand` | `source/RpEven.cs` | A hand on its way through all it is told to do, so that nothing jumps. |
| `EvenRise` | `source/RpEven.cs` | The arm's bones on the way up from hanging and down again. |
| `RpEditSeen` | `source/RpEditSeen.cs` | Smooths a pair's hand edits. |
| `HeldThings` | `source/RpGymHold.cs` and its other parts (`RpShoulder.cs` among them) | How a held or worn prop is drawn, and what swings on it. |
| `PurseSwing` | `source/RpPurse.cs` | Swinging handbags, with leg, hip and back collisions. |
| `TowelCloth` | `source/RpTowel.cs` | Cloth towels. |
| `TorsoShape` | `source/RpTowel.cs` | The torso that cloth lies on. |
| `PropDyes` | `source/RpPurseHold.cs` | Dyes for bags, pistols, vapes and other props. |
| `PropHandles` | `source/RpGhost.cs`, `source/RpPlaced.cs`, `source/RpWindow.cs` | In-world gizmos to move and turn the hand and swing the elbow, saved per hold and side in `config.RpEdits`. |

The sling of a bag is `ShoulderStrap`, a class inside `HeldThings` (`source/RpShoulder.cs`). The same file holds the part of `PropScene` for wearing things.

**Where the arm comes from.** `PropHands.RpAim` says where the hand goes. The arm then comes from one of these:

| Arm | Used for | Plugin's part | APE's part |
|---|---|---|---|
| Carried, lifted to the lips | drinks, smokes, vapes, sweets | `RpCarry`, `PropMotion`, `PropArms` | `ArmGuide.Land`, `ArmGuide.Travel`, `ArmGuide.Follow` |
| A scene's arm | throws, lifts, fans, a swung bag, gym and book scenes | `PropScene` sets `Prop.Arm`; `SceneArm` times it | `ArmSample.Between`, `ArmSample.Through`, `ArmSample.ForearmTurn` |
| Taken from one hold to another | off a table, from a hand, broken off half way | `RpBringing` | `ArmTransfer` |
| Everything else, placing, two hands, feeding | the rest | `PlacedHands` | `ArmGuide` through `HandPlace.Guide` |

**The work of one hold:**

1. When a prop is equipped, `Grips` works out the finger shapes for the actor's measured hand in the background.
2. On `UiOn`, `PropHands.RpRoomsStep` samples one holder's skin at a time into `BodyRoom`, the purse's room and the torso shape.
3. In `PropsFrame.Pose`, `PropHands` first checks for a changed body (`RpNewBody`) and then runs `RpAim`.
4. `RpPoseArm` writes the collar, arm and fingers, and `EvenRise` blends a pickup or putting away.
5. `RpAtHand` reads the drawn hand, corrected by what `RecordRpHands` saw last frame, so that props stay in hands when Customize+ scales or moves the arm.

`PropHands.RpSizeBy` scales props with the arm's length. Props that are not bags keep their size for a Lalafell.

**Guards.**

- Cached arms, holds, body rooms and held things are cleared per actor on a new body or `Props.Forgot`, and all on `Props.Cleared`.
- A hold that is not worked out yet is waited for (`Grips.Next`): the hand goes on with the one it has. Only a hand with none at all has it worked out in the frame.
- An arm that is not up yet and whose hold is not ready stays as the game has it (`RpArmBack`).
- `RpPoseArm` refuses numbers that are none and keeps the wrist within reach (`ArmPlacer.Within`).
- `BodyRoom` grows at once and shrinks slowly, so that breathing and walking do not shake held boxes.

**Test suites:** `Grips`, `PropArms`, `HandleScreen`, `Props`.

---

## 4. Placing, Sliding, and Shared Ownership

Props can be put down on any visible flat surface from `PropsWindow`, `PropBubbles` or with `PlaceByGrab`. A placed prop can be hovered, picked up, poured into, slid, lifted with Shift and drag, or opened with a right click.

| Class | File | What |
|---|---|---|
| `PlacedProps` | `source/RpPlaced.cs` | Placing and sliding modes, and how long placed props stay. |
| `PropGhost` | `source/RpGhost.cs` | The preview of a prop being placed, from its model, with a ray cast as fallback. |
| `SurfaceLook` | `source/RpSurface.cs` | Looks at the depth round the mouse through Aftertouch's `DepthProbe`, fits a plane, checks the edges and refuses actors. |
| `SurfaceSpots` | `source/RpSurface.cs` | Judges a spot by what was seen: flat, roomy and going on far enough. |
| `PlaceByGrab` | `source/PlaceByGrab.cs` | Puts a held prop down with a click while the grab key is held. |
| `PropKeys` | `source/RpPlaced.cs` | Makes keys for shared props. |
| `PropOwners` | `source/RpSync.cs` and its other parts | Settles who owns a shared prop. |
| `RpPlacedPick` | `source/RpPlacedPick.cs` | Picking with the mouse, with walls in the way, hover text, take, pour, drag, lift and menu. |

**Placing a prop:**

1. `PlacedProps.StartPlacing` enters the mode.
2. `PropHandles.RpPlaceClick` takes the mouse, asks `SurfaceLook.SpotFor` for the spot (through `TipsyScreen.Mouse`, so that aiming works under a drunk screen) and turns the head to it (`PropHeads.LookAt`).
3. The ghost is drawn green where the prop can go and red where not; without ghosts a ring is drawn.
4. A click calls `PropScene.Place`; `PropScene.LetGoAt` tips flat things down without over-bending the wrist.
5. With Shift held, placing becomes throwing (`Throwing.RpThrowAim`).

**Sharing.** A pair that takes or edits a shared placed prop raises its touch count above the previous owner's and names itself host (`PropOwners.RpAdopt`). The higher count wins, and a tie goes to the lower host. `PropOwners.RpWhoseIsIt` drops the local copy as soon as a pair reports a newer one.

**Guards.**

- `PlacedProps.RpPlacedLeft` removes placed props left far behind, and thrown ones some seconds after they rest.
- `PropOwners.RpCountAbove` makes a new key when the touch count reaches the most a pair can be told (`RpNumbersUnder`).
- `SurfaceLook` rests when the overlay can't look, and collision is used until it can.

**Test suites:** `SurfaceLook`, `Props`, `Gone`.

---

## 5. Throwing, Breaking, and Games

Any rigid prop that is not fixed (`RpTumbles`) can be aimed and thrown, dropped (`/slappy drop`) or lifted and flung. Balls, hoops, darts, burning smokes, gym things, books, soap bubbles and consoles have their own play on the same scene and physics.

| Class | File | What |
|---|---|---|
| `Throwing` | `source/RpThrow.cs` and its other parts (`RpTumble.cs`, `RpTossing.cs`, `RpHitThem.cs`) | Aim and preview of the path, the wind-up, `/slappy throw`, aiming at people. |
| `Tumbling` | `source/RpTumble.cs` and its other parts (`RpBreaking.cs`, `RpHitThem.cs`) | Joins `TumbleRun` with `PropScene`: lifting, shattering, knockback. |
| `PropFlights` | `source/RpTumble.cs` | What is known of thrown things in flight and at rest. |
| `Tumble` | `source/Tumble.cs`, `source/TumbleBalls.cs` | Rigid bodies, spheres, hoops, nets and darts. |
| `TumbleRun` | `source/TumbleRun.cs` | Runs them over the world's triangles (`RagWorld`), ahead of time and in slices. |
| `TumbleShapes` | `source/TumbleShapes.cs` | Mass, inertia and shape of each prop. |
| `TumbleWords` | `source/TumbleWords.cs` | The short encoding of turns, flights, smashes and hits for pairs. |
| `BallGame` | `source/RpBallGame.cs`, `source/RpBallHold.cs` | Hoops and dartboards, dribbling, shots, dart scoring, score shouts. |
| `BallShapes` | `source/BallShapes.cs` | The shapes of balls and their targets. |
| `Wrecks` | `source/RpBreaking.cs` | The shards of broken things. |
| `Shatter` | `source/Shatter.cs` | How they fly apart. |
| `PropScene` | `source/RpWindUp.cs`, `source/RpToss.cs`, `source/RpGym.cs`, `source/RpBooks.cs`, `source/RpSnack.cs` | Wind-up arms, flicked smokes, gym, fan, towel, book, console and bubble wand. |
| `PropSoap` | `source/PropSoap.cs` | Soap bubbles from the wand. |
| `SoapBubbles` | `source/SoapBubbles.cs` | Draws them. |

**A throw:**

1. Throw, a right click on a bubble, or a Shift-click while placing draws the arm back (`PropScene.Wind`).
2. The preview steps the same curve the throw will take, against the world, placed props, hoops and people (`RpPersonUnder`).
3. A click swings, releases into `TumbleRun.Throw` and computes the whole path ahead in slices.
4. When all is at rest, `Tumbling.RpFellTo` encodes start, landing, smash and hit once into the prop's sync payload.
5. Every other screen replays that flight and bends its end to match (`TumbleRun.Bend`).

Hitting a consenting person (`IPropConsent.MayHit`) knocks them back (`LeashYanks.KnockBack`). A tossed smoke uses a lighter stick physics (`PropScene.Fling`) and fades after `config.RpTossStays` seconds.

**Guards.**

- Walking into placed props does not kick them (`Tumbling.RpKicks` is false).
- `TumbleRun` shifts coordinates near the bodies, so that precision holds far from the map's origin, and drops what falls far below its start.
- `Tumbling.RpAllDown` settles flying props on their computed ends whenever tumbling stops.
- No knockback in combat, on somebody passed out, or where consent refuses touch.

**Test suites:** `Tumble`, `Props`, `Contracts`, `OwnObjects`.

### Cards, boards, pool, the race and fireworks

What is played at a table, on the track or with a sparkler is a class of its own. The props know none of them: they ask `GameList` for whoever has a thing of that sort.

| Class | File | What |
|---|---|---|
| `TableGame` | `source/TableGame.cs` | What the props ask of a game: putting up, bones, menu, hands, what pairs are told of the thing. |
| `Game` | `source/Game.cs` | The base of each game, with the rest of the plugin (`GameParts`) under short names. |
| `GameHub` | `source/GameHub.cs` | Makes the games and joins them to the frame, the cameras, the walking, the windows and pair sync. |
| `CardTables`, `BoardTables`, `PoolTables`, `Races`, `Fireworks` | the file of that name and its other parts (`...Hud`, `...Body` and so on) | The games, with your place in each. |
| `CardGame`, `BoardGame`, `PoolGame`, `RaceWorld` | the file of that name | The rules and the state alone, without the game around them. A rule is changed here. |
| `CardKeeper` | `source/CardKeeper.cs` | Runs a card table for whoever put it up. |
| `TablePeople`, `TableSeats`, `TableTops` | the file of that name | Who is at the tables, who sits, and what lies on the tops: asked by more than one game. |
| `PoolNear` | `source/PoolNear.cs` | Looking on at pool from within 4 m: the cue by quick messages between those who are close. The balls are worked out there too (`PoolTables`). |
| `Owed` | `source/Owed.cs` | Who owes whom, each table's by itself. Only on your own computer. |
| `BorrowedCamera` | `source/BorrowedCamera.cs` | The game's camera while a game turns it, and what it was before. |

- A game takes the camera with `BorrowedCamera.Take` and gives it back with `Back`. It never keeps the camera's address itself: after a loading screen or a logout that camera is gone.
- The layer below asks every game at once through an interface that `GameHub` answers: `IEveryGame` (the frame, the bones, the mouse) and `IPlayersStand` (how a player stands, for `StandingBody`).
- What the rules of each card game do is beside `CardGame`: `PokerPots`, `BlackjackRules`, `RouletteRules`.
- How long a turn or the betting takes is chosen as the table's opened (`Settings.RpCardSecs`), told as `CardGame.Secs` and kept by `CardKeeper`. No limit is told as `CardGame.NoLimit`, the most an older version still reads: ask `CardGame.Timed` before you show or count a time.
- Whoever isn't there is skipped, and sits out till they're back (`CardKeeper.Skips`, `CardPatience`). At blackjack and a wheel that's spun by hand the dealer says so. At poker and a wheel that spins itself it happens by itself: gone, once they've had their time; sat there, once the game shows them as away from their keyboard (`TablePeople.Afk`).
- What a table is played by beside its game (pace, dares, surrender, insurance) is `TableTerms`, made of your settings by `CardTerms`. `TableExtras` tells it: a string of its own after the two an older version reads, and none at all where nothing's special. Something new about a table goes there, not into `CardGame.Say`, which has to be read to its last letter.
- Other terms wait in `TableExtras.Wanted` till nothing's on the table (`CardKeeper.Agrees`), and begin with a round of their own, so that a bet on its way isn't taken for one in the new chips. Gil or no gil stays as the table was opened.
- For dares alone the chips only keep score: `CardDebts.OnlyCounts`. Nobody has to have any gil on them there (`CardTables.CardPurse`). Whoever ends a table from what was last told has to say so again, it isn't in the game's own line. A dare's a text on the screen, and nothing else.
- Surrendered is told as a fold, and the seat stays `In`: `CardPromise.Check` counts the cards of everybody who had some.
- On a break (`CardStay.CardRest`) you've got up and keep your seat: `cp` is told on with that table's key, so whoever keeps it knows you're about, an older version too. You may be at another game meanwhile, and sit down again once you've left that (`CardTables.CardBusy`): one game at a time.
- What's owed is written down by the table it's from (`CardOwe.Table`), so two tables with the same people are two debts. `cwt` tells somebody who wasn't there which is which, `cw` has all of it as one, for an older version.
- A click is only the game's if nothing else has the mouse: ask `GamePanels.MouseTaken`, which knows of the panel with the keys, an open menu and any window over it.
- A card table, a wheel and a board may be up to twice as big (`TableSizing`, `Prop.Size`). Everything on it and at it stays in the table's own metres, as if it had the usual size: `CardFrame` takes them to the world and back. Whoever sits there is that much smaller by them (`CardTable.FitAt`, `CardSitter.Size`), so the chairs and the reach fit by themselves. What's as thick or as long as a hand is divided by the size.
- Whoever looks on (`CardHud`) sees what everybody's told, and that never has a hidden card in it.
- How a player's body does it is asked of APE: elbows and knees `TwoBone.Toward`, the bend over a shot `BodyReach.PitchForReach`, the fingers on the cloth `HandShapes.Lay`.
- A new game is a class that inherits `Game`, a field and a place in `Join`, `Step`, `Off`, `Say` and `Hear` of `GameHub`, and a suite of checks in `tests/Games`.

**Test suites:** `Games`, `Camera`, `StopAll`, `Contracts`.

---

## 6. Drinking, Eating, Smoking, and Pair Sharing

`PropScene` runs one job at a time per prop (`RpActions.cs`, `RpBottle.cs`, `RpKit.cs`, `RpPipes.cs`, `RpSmoking.cs`, `RpSnack.cs`, `RpTaking.cs`, `RpTogether.cs`, `RpFeeding.cs`, `RpBurning.cs`, `RpDrag.cs`). A job coordinates one or both hands, the mouth, the face, the head, the swallow, the drink, a hose and pair exchanges.

| Class | File | What |
|---|---|---|
| `DrinkLevel` | `source/RpLevel.cs` | The tilted surface of the liquid. |
| `Slosh` | `source/RpLevel.cs` | Its sloshing. |
| `IceInGlass` | `source/IceInGlass.cs` | Floating ice. |
| `GlassIce` | `source/RpIce.cs` | Ice cubes that float, push each other and tip with the drink; only to look at, never synced. |
| `GlassTops` | `source/RpTops.cs` | Straws, cream, fruit and other toppings. |
| `DrinkTip` | `source/RpTip.cs` | How far a glass tilts for what is left in it. |
| `DrinkSips` | `source/RpTip.cs` | Mouthfuls by pace. |
| `RpFlow` | `source/RpFlow.cs` | The pour from a neck or spout. |
| `RpGulp` | `source/RpGulp.cs` | One swallow. |
| `PropThroats` | `source/RpThroat.cs` | The swallow in the neck's bones. |
| `HoseRope` | `source/RpHose.cs` | A hookah's hose, a rope of the plugin's own that drapes over floor and table. It is not synced. |
| `RpRecipes` | `source/RpRecipes.cs` | The recipes. |
| `RpMix` | `source/RpMix.cs` | Colour and layers of a mix. |
| `DrinkColour` | `source/DrinkColour.cs` | Rewrites the colour table of the live model. |
| `DrinkTables` | `source/RpLook.cs` | The tables it writes. |
| `Bartending` | `source/RpMaking.cs`, `source/RpAtTheBar.cs` | Making a drink in stages. |
| `BarSips` | `source/RpAtTheBar.cs` | Sipping from a placed glass. |
| `PropMenus` | `source/RpMake.cs` | Recipe, add and topping menus. |
| `RpHabit` | `source/RpHabit.cs` | Irregular puffs of their own accord. |
| `DragRun` | `source/RpDrag.cs` | A drag that lasts as long as it is held. |
| `DragSaid` | `source/RpDrag.cs` | What a pair is told of it. |
| `PropMouths` | `source/RpMouth.cs` | Reads the lips of a face model in the background. |
| `PropHeads` | `source/RpHead.cs` | Head tilt and gaze. |
| `PropFaces` | `source/RpFaces.cs` | Mouth, cheek and lid layers. |
| `PropSharing` | `source/RpSharing.cs`, `source/RpFeed.cs` | Handing over, lighting, pouring and feeding between pairs. |
| `PropExchanges` | `source/RpSharing.cs`, `source/RpSharingHold.cs` | The exchanges that run. |
| `PropOffers` | `source/RpSharing.cs`, `source/RpFeed.cs` | The floating offer buttons. |
| `Consents` | `source/ConsentRules.cs` and its other parts | What a pair may do to you. |
| `PropWords` | `source/RpSync.cs` and its other parts | Writes and reads `rpp`, `rps`, `rpd` and `rpa`. |
| `PropMessages` | `source/RpSync.cs`, `source/RpTold.cs` | Applies what a pair said. |
| `RpSaid` | `source/RpSync.cs` | One prop as told. |
| `RpMoreSaid` | `source/RpMore.cs` | The optional tags. |

**An action:**

1. A click calls `PropDoings.RpUseIt` or `RpDo`. For a placed or a pair's target you walk closer first (`PropDoings.RpUpTo`). A lighter, cutter, spoon or bottle that is needed is lent and waited for (`PropWaits`).
2. `PropScene.Start` creates the job.
3. Each bone tick, `PropScene.Tick` updates grip, parts, faces, throats and effects, and fires `Drank` and `Dragged`.
4. `DrinkColour` writes the drink's colours into the live model. A mix you saved is kept in the settings (`Plugin.RpKeptMix`).

**Feeding.** The giver holds the prop to the pair's lips. The pair's side accepts, asks or declines by `config.RpFed`. What is taken in counts for the one fed, not the giver.

How somebody is fed is chosen in `PickFeed`, by their face, a burning end and the arm together, a few ways a frame. APE is asked only what the arm costs (`ArmGuide.Hold`), and where the head will be (`HeadSolver.Predict`).

**Guards.**

- `PropSharing.RpAllows` enforces consent: `config.RpLetIn` for lighting and pouring, `config.RpFed` for feeding, and nobody passed out.
- `RpMouthFree` refuses feeding somebody carried or with a busy mouth.
- An unlit smoke is lit first on Puff, and an uncut cigar is cut first (`PropWaits.AfterLight`, `PropWaits.AfterCut`).
- `PropMouths.Wanted` records "no lips" only after several failed reads, so that newly loaded face mods are tried again.
- A hose stretched past its length hangs itself back up, as does one whose hookah vanished.
- `PropsDrawn.TurnedOver` empties an open glass tipped past its rim.

**Test suites:** `Props`, `PropFaces`, `Ice`, `Contracts`.

---

## 7. Effects, Liquids, Smoke, and Sounds

Effects of props are driven by the cues of `PropScene` and by live bone positions, not by messages of their own. Every screen therefore renders them from the synced prop state.

| Class | File | What |
|---|---|---|
| `PropEffects` | `source/PropEffects.cs` | Runs all particles and overlays in a fixed order: air, pours, smoke and steam, soap, breaths, drawing. |
| `EffectCues` | `source/RpCues.cs` | Sums without the game: volumes, socket places and cue geometry. |
| `SmokeAir` | `source/SmokeAir.cs` | The shared wind and turbulence. |
| `SmokeFit` | `source/SmokeFit.cs` | The budget of puffs. |
| `PropSmoke` | `source/PropSmoke.cs` | Ember glow, rising smoke, breathed smoke and the torch's jet. |
| `PropPours` | `source/PropPours.cs` | Pours and spills. |
| `RpStream` | `source/RpStream.cs` | One ballistic stream of liquid with its splash. |
| `PropSteam` | `source/PropSteam.cs` | Steam from hot drinks. |
| `PropSparks` | `source/PropSparks.cs` | Falling ember and ash. |
| `PropFlash` | `source/PropFlash.cs` | The camera's flash. |
| `PropSounds` | `source/PropSounds.cs` | Single sounds and loops. |

`PropEffects.Forget`, `Props.Gone` and `Props.Cleared` release streams, puffs, flashes and loops, so that a looping sound never outlives its prop. `SmokeFit.Fits` limits what is drawn. The overlay layers for smoke and pours are hidden when nothing is alive.

**Test suites:** `Props`, `OwnObjects`.

---

## 8. Intoxication, Caffeine, Passing Out, and Ears

Alcohol, joints and bongs, and caffeine feed a local model of how you are. Its levels go to pairs (`rpt`, `rpo`), so that everyone sees the same sway, walk, jitters and passing out. Screen distortion and sound filters stay local.

| Class | File | What |
|---|---|---|
| `Tipsiness` | `source/RpDrunk.cs` | How drunk, high and wired you are, and the seed; syncs `rpt`. |
| `RpTipsy` | `source/RpTipsy.cs` | The rules of those levels; water sobers. |
| `RpStrength` | `source/RpStrength.cs` | How much of a drink is alcohol, shared out when drinks are poured together. |
| `RpCaffeine` | `source/RpCaffeine.cs` | Caffeine's rise and fall, and the screen's flicker and heartbeat. |
| `Jittery` | `source/RpJittery.cs` | Restless heel (`BodyReach.LiftHeel`), shrugs, shaking hands, drumming fingers. |
| `StandingBody` | `source/RpTipsyBody.cs`, `source/SurfaceBody.cs` | Hips, pinned feet, spine, neck and head for sway, drunk walk, caffeine and leans. |
| `RpTipsyWalk` | `source/RpTipsyWalk.cs` | The drunk gait. |
| `TipsyScreen` | `source/RpMood.cs` | The screen effects, off in cutscenes, duties and the phone's camera; `TipsyScreen.Mouse` undoes the warp for picking. |
| `RpSleepy` | `source/RpSleepy.cs` | The stages of passing out. |
| `PassedOut` | `source/RpPassOut.cs` | Who is out, and what that stops. |
| `RpOutPose` | `source/RpOutPose.cs` | The fall and rise poses, breathing and twitches. |
| `RpOutData` | `source/RpOutData.cs` | The pose data. |
| `PassedOutBubble` | `source/RpOutBubble.cs` | The recovery bubble. |
| `Ears` | `source/RpEars.cs` | Loads the sound library in the background when there is something to hear, and feeds the plugin's sounds through it. |
| `RpHearing` | `source/RpHearing.cs` | What drink and smoke do to what you hear. |
| `EarsDll` | `source/Ears/EarsDll.cs` | The calls into `SlappyEars.dll`. |
| `RpGameSound` | `source/RpGameSound.cs` | An optional hook into the game's sound, off while no game version is known to be safe (`KnownOn`). |

**Passing out** has four stages, and the moving ones go to pairs in `rpo`:

| Stage | Behaviour |
|---|---|
| `Awake` | Fatigue builds while very drunk; a wave after waking is synced while it lasts. |
| `Going` | Everything registered in `PassedOut.End` is ended (props, phone, grabs, DPS), the room is checked (`RoundThem`), and the fall plays. |
| `Out` | The fallen pose with breathing and twitches, movement keys blocked, screen dark and sound muffled. A pair's touches and slaps speed up the recovery. |
| `Waking` | Begun by a click on the bubble, or at once on combat, duty, GPose or another plugin's animation with you in it; plays the rise. |

**The flow:**

1. `PropScene.Drank` and `PropScene.Dragged` call into `Tipsiness`.
2. On `UiOn`, the step `leans and tipsy` updates the levels, the body, the screen and the ears, and then `passed out`.
3. On `Tick`, `PassedOut.KeysTick` swallows movement keys while out. It always swallows Space and leaves modified keys alone.
4. On `Bones`, the sway and the passed out body are posed before the hands, and the late sway after kisses and carries.

**Guards.**

- `PassedOut.Is` and `PassedOut.Me` read one unchanging snapshot (`Cold`), so any thread may ask.
- Screen, sound and passing out are suppressed in duties, PvP, cutscenes and combat.
- While another plugin holds somebody in an animation it lines up (`AnimationSync.AnimHeld`), they don't sway, jitter or pass out, or they would no longer fit the others in it (`StandingBody.Around.LinedUp`, `PassedOut.Around.Kept`).
- `RpGameSound` hooks no game version it has not been verified on, never rewrites a table in use, and waits on unload for the sound threads to leave.

**Test suites:** `Swaying`, `PassedOut`, `LeanPreview`, `Sound`, `Contracts`, `FrameSteps`, `StopAll`.

---

## 9. Props Window and Bubbles

`PropsWindow` and `PropBubbles` are edges of the UI that start prop actions and own no simulation state.

| Class | File | What |
|---|---|---|
| `PropsWindow` | `source/RpWindow.cs` and its other parts | The catalogue, hand switcher, actions, pose, dye and colour controls, placed props and sharing settings. |
| `PropNames` | `source/RpWindow.cs`, `source/RpGlass.cs` | Names, tabs and groups. |
| `PropBubbles` | `source/PropBubble.cs` | The floating bubbles for both hands, lips and bar sipping. |
| `PropBubble` | `source/PropBubble.cs` | One bubble. |
| `BubbleArt` | `source/PropBubble.cs` | Its drawing. |
| `PropDoings` | `source/PropDoings.cs` and its other parts | Turns clicks into calls on `Props` and `PropScene`, tracks a held press, and swaps a prop against the phone's hand. |
| `PropWaits` | `source/PropDoings.cs` | Waits for a lent prop before an action. |

Choosing a prop in `PropsWindow` puts away a toy in that hand and equips it. A pack of cigarettes hands out one, and a hoop or dartboard is set up.

A bubble or an action button goes through `PropDoings`, which waits when a second model must load first. It then tells `PropMessages` that something was done, which raises the count that pairs watch.

If drawing a bubble fails, `Frame.cs` clears the bubbles and leaves the props.

**Test suites:** `PropTake`, `AdultOptions`.

---

## 10. Phone: Modes, Camera, Posing, Crowd, and Toy Remote

The phone is held in either hand in three modes: Selfie (arm out, the camera looks at you), Back (the camera looks forward) and Me (your own third-person camera, the phone held to look at or for remote toys). It has a selfie stick, framing masks, a fill light, captions, photo capture without the UI and a local crowd poser.

| Class | File | What |
|---|---|---|
| `Phone` | `source/Phone.cs` and its other parts | The state, mode switching, aim, pan, framing, hands and throttled pair sync. |
| `PhoneSaid` | `source/PhoneGlide.cs` | What a pair says of its phone. |
| `PhoneUse` | `source/Phone.cs` | Away, mine or remote. |
| `PhoneCamera` | `source/PhoneCamera.cs` | The hook on the world camera's `GetCameraPositionDelegate`, and what the camera shows. |
| `CameraHold` | `source/CameraHold.cs` | Holds the game's camera at the phone's distance and view, and puts back what was before. |
| `PhoneCollision` | `source/PhoneCollision.cs` | The camera's collision patch, working with Cammy. |
| `PhoneFlipCamera` | `source/PhoneFlipCamera.cs` | A roll hook. Its `On` has no caller. |
| `PhoneMouse` | `source/PhoneMouse.cs` | The window subclass: right click swaps hands, the wheel zooms, extends the stick and crouches. |
| `PhonePoser` | `source/PhoneCarry.cs` and its other parts | Poses phone arms, body and head, yours and pairs'. |
| `PhoneHolder` | `source/PhoneMotion.cs` | One holder's arm on its way up or from one hand to the other. |
| `PhoneBodies` | `source/Phone.cs` and its other parts | What is kept per person while phones are out, and the turns of the body. |
| `PhoneGlide` | `source/PhoneGlide.cs` | Plays a pair's phone a little behind, smoothly. |
| `PhoneModel` | `source/PhoneGrip.cs` and its other parts (`SelfieStick.cs` among them) | The finger grips on the phone and the stick. |
| `PhoneInHand` | `source/RpPhone.cs` | The handover between a prop and the phone. |
| `Arms` | `source/StickArm.cs` | The arm on the selfie stick, from tables, with the fist kept clear of legs and a carried partner. |
| `PhoneShape` | `source/PhoneShape.cs` | The aspect ratios. |
| `PhoneToolbar` | `source/PhoneToolbar.cs` and its other parts | The toolbar and the pose bar. |
| `PhoneControls` | `source/PhoneStick.cs` | The on-screen aim stick. |
| `PhoneCaption` | `source/PhoneCaption.cs` | The caption. |
| `PhoneLight` | `source/PhoneLight.cs` | The fill light. |
| `PhoneSnap` | `source/PhoneSnap.cs` | The photo: hides the UI, adds the caption, saves it and copies it. |
| `PhotoKey` | `source/PhotoKey.cs` | The held Space key. |
| `PhoneButtons` | `source/PhoneButtons.cs` | Buttons. |
| `PhoneDevPage` | `source/PhoneDev.cs` | Dev controls. |
| `PhoneCrowd` | `source/PhoneCrowd.cs` | Local crowd of players and NPCs nearby. |
| `CrowdLooks` | `source/PhoneCrowd.cs` | Turns them toward the lens. |
| `CrowdList` | `source/PhoneCrowdUi.cs` | Their list. |
| `PickList` | `source/PhonePick.cs` | The lists to pick signs and faces from. |
| `PhoneFaces` | `source/PhonePoses.cs` | The faces that go with the phone's signs. |
| `WornFace` | `source/WornFace.cs` | A face somebody of the crowd wears. |
| `ToyRemote` | `source/RemoteToy.cs` | Takes out the phone for a remote toy session and puts it away. |
| `RemoteToyWindow` | `source/RemoteToyWindow.cs` | The remote's window. `DrawRemotePhone` has no caller. |

The selfie stick's own code is in `source/SelfieStick.cs`, part of `PhoneModel` and `PhonePoser`.

**Modes.** A change is queued with `Phone.WishMode` and committed in `Phone.ApplyPhoneMode`.

| Mode | Camera and input | Arm, stick and screen |
|---|---|---|
| Selfie | The camera is held at the front lens; right click swaps hands; the wheel zooms, extends the stick or crouches; no drunk screen. | The arm holds the phone or stick toward the camera; the arm can be hidden from the shot. |
| Back | The camera looks out of the back lens; wheel zoom and crouch; no drunk screen. | The arm holds the phone forward at filming height; no stick. |
| Me | The game's camera stays free. | The phone is held in front of you, or for the remote. |

**The flow:**

1. `Phone.Toggle` drops a carried leash, makes room in a hand (`PropDoings.PhoneMakeRoom`, `PhoneInHand`), takes up a one-handed sign (`PhoneFaces.TakeUp`) and enters the phone.
2. `Phone.Update` applies a wished mode, so that the camera hook and the arm switch in the same frame.
3. On `Bones`, hands on phone-turned bodies wait, `phones` poses the holders, `crowd` turns the crowd and `hands after phones` applies the waiting hands.
4. Holders who are carried or kissing are posed again after that, in `ApplyPhonesLate`.
5. On `UiLast`, `PhoneToolbar.Draw` draws the mask, guides, caption, crowd list, aim stick and pose bar.

**Pair sync.** `Phone.State` writes the `ph` words of section 1. A diff (`phd`) is made against fixed baselines (`PhonePose.WireSeen`, `PhonePose.WireMe`), so that older clients decode it even when presets change. `PhonePose.ToSync` only appends new entries. `Phone.Receive` feeds `PhoneGlide`. The crowd is never synced.

**Guards.**

- `Unload.cs` takes the five hooks off, and puts the phone away on unload, turned off and logout, before the zoom is let go.
- `PhoneCamera` acts only on the game's own world camera in third person.
- `PhoneLight` never destroys its light in the middle of a frame.
- `Phone.PutRemoteAway` puts away only a phone taken out for the remote, never your own.

**Test suites:** `PhoneArm`, `PhoneCamera`, `PhoneCrowd`, `Camera`, `FirstUse`, `Contracts`, `FrameSteps`, `StopAll`, `Gone`, `OwnObjects`.

---

## 11. Boundary with APE

The plugin decides **what** a body should do: which prop or mode, which spot, which hold, how level, how long, how quickly a jump may be closed. APE works out **how** the joints get there. A new prop needs no new APE.

| Area | Plugin's wish | APE's work |
|---|---|---|
| Prop grips | `GripWork`, `Grips`: the kind of hold, contact radius, the prop's frame. | `HandShapes`, `FingerMeasure`, `FingerBend`. |
| Taken from one arm to another | `RpBringing`. | `ArmTransfer`. |
| To the lips, carried level, a hand's small movements | `PropMotion`, `PropLife`. | `ArmGuide.Land`, `ArmGuide.Travel`, `ArmGuide.Follow`, `ArmGuide.AboutShoulder`, `ArmGuide.TurnHand`. |
| Which way to put something down is easiest | `PropHands.RpEasiest`. | `ArmGuide.Easiest`. |
| What is held, turned round so that the wrist is easier | `PropHands.RpRollFor`, `RpCarry`. | `ArmGuide.EaseTurn`, `ArmGuide.RefitTurn`. |
| A jump of hand, thing or fingers closed smoothly | `RpEven.cs`. | `JumpEase`, `TurnEase`, `HandShapeEase`, `MotionMath.SoftLimit`. |
| The elbow swinging after | `RpElbowOut` in `RpEven.cs`. | `PoleSpring`. |
| A hand kept within reach | `RpCarry`, `RpPoseArm`, the scenes. | `ArmPlacer.Within`. |
| The arm of a scene | `PropScene`, `SceneArm` (`RpGym.cs`). | `ArmSample`. |
| Head and gaze | `PropHeads.Tilt`, `LookAt`, `FaceCue.Look`. | `HeadSolver.Follow`, `HeadSolver.Predict`. |
| Sway, walk and jitters | `StandingBody`, `RpTipsyWalk`, `Jittery`. | `BodyReach.PlaceHips`, `BodyReach.Kneel`, `BodyReach.LiftHeel`. |
| Phone body, head and arm | `PhonePoser`: mode, aim, shares of hips, back and head, stick. | `HeadSolver.ShareYaw`, `HeadSolver.Look`, `HeadSolver.Eyes`, `BodyReach.PlaceHips`, `BodyReach.TurnBack`, `PinSolver.SoftDistance`, `ArmPlacer.FitAxis`, `ArmPlacer.ComfortableSwing`, `ArmPlacer.ElbowWay`, `ArmPlacer.Outside`, `ArmPlacer.OutsideView`. |

The hose's rope is the plugin's own. APE only turns each of its bones toward the next (`TwoBone.Between`).

---

## 12. Rules

- **Never** pass a plugin hand side (`0` left, `1` right) into `PropScene`, because `PropScene` has left and right the other way round; convert with `Props.RpHand` and `Props.RpSide`.
- **Never** work out a hold in the frame for a hand that already has one, because a finger search takes too long; wait for it with `Grips.Next` (`source/RpGripsKept.cs`).
- **Never** skip writing the kept bones of a still loose model, because the game resets loose weapon poses every frame (`source/RpCalm.cs`).
- **Never** place a held prop from arm bones as we wrote them, because Customize+ moves them; use the drawn hand and last frame's `RecordRpHands` (`source/PropHands.cs`).
- **Never** send a number that is none in a prop message, because one bad token breaks the whole state; format every wire number with `F` (`source/RpSync.cs`).
- **Never** change the baselines `PhonePose.WireMe` or `PhonePose.WireSeen`, or reorder `PhonePose.ToSync`, because older clients rebuild `phd` against them (`source/PhonePose.cs`).
- **Never** rewrite a sound table that a sound thread may still be calling, and never add a game version to `RpGameSound.KnownOn` before its swap has been verified (`source/RpGameSound.cs`).
- **Never** destroy the phone's light or a loose model in the middle of a frame or off the game's thread, because the render side still reads them; retire them through `OwnObjects` and `PropModels.End`.
- **Never** switch the camera mode straight from a UI click, because camera and arm would disagree for a frame; call `Phone.WishMode`.
- **Never** sync the crowd or leave it posed after `Phone.PutAway`, because it is local only.
- **Never** warp the screen while looking through the phone's camera, because the lens is not drunk (`source/RpMood.cs`).
- **Never** let a `PropScene` or `TumbleRun` exception go unhandled in a step, because one prop must not take the bone hook down; use `Props.PutOff` or `Throwing.RpTumbleClear`.

---

## 13. How to Add...

### A prop

1. Add its model, skeleton, material and texture files under the pack's `assets/<type>/` folder and its entry to `rigs.json` (`PropRig`).
2. Add its name and tab to `PropNames.RpGroups`, or `RpName` for one only another prop spawns (`source/RpWindow.cs`).
3. Say how it is held in `GripWork.RpHowOf` (`source/RpGrip.cs`).
4. If it is carried smoothly to the lips, add its row to `PropArms.All`. If it rests in the hand or lies flat, add rows to `PropScene.TwoHands.Idle` and `PropScene.Laid`.
5. For bone animation beyond `PropRig.Sample`, use `PropScene.SampleMore`, and `HeldThings.Parts` or `PropsDrawn.RpManyParts` for cloth, swing, tassels and hoses.
6. If it can be thrown, add its row to `TumbleShapes.Data`. A drink recipe is a row in `RpRecipes.All`.
7. Run `Props`, `PropTake`, `PropModels`, `Grips`, `Tumble`, `Structure`.

### A way of holding

1. Add a value to `RpHoldKind`, or a pose index or flag on `RpHow`.
2. Write the finger and contact work in `GripWork` with APE's `HandShapes`, and a fallback in `Grips.Plain` if it needs one.
3. Return it from `GripWork.RpHowOf` and give it its own key in `GripWork.RpHoldType`.
4. If the user picks it, allow it in `PropScene.SetPose` and show it in `PropsWindow` and `PropBubbles`. An arm of its own is a scene's arm (`PropScene.GymPose`).
5. Run `Grips`, `PropArms`, `Props`, `Structure`.

### Something a prop does

1. Add the value to `Use` in `source/RpScene.cs` and list it in `PropScene.Actions`.
2. Check its start in `PropScene.Start` and run it per tick in `PropScene`, with its face, effect, sound and throat output.
3. Add its label and icon to `PropNames.RpUse`, any special setup to `PropDoings.RpUseIt`, and `PropDoings.BubbleFor` if bubbles show it.
4. Add it to the sync in `PropWords.RpTell`, `PropWords.ActionFrom` and `PropWords.Begin`, and to `RpSayMore` and `RpReadMore` for extra values.
5. Run `Props`, `PropFaces`, `PropTake`, `Contracts`, `Structure`.

### A phone mode or pose

1. A pose preset goes into `PhonePoses` and the pose bar. It is sent by `Phone.State` against the baselines without further work.
2. A camera mode goes into `Phone.ApplyPhoneMode`, `Phone.Update`, `Phone.State` and `Phone.Receive`, the toolbar, `PhoneCamera` and `PhonePoser`.
3. If it changes mouse behaviour or suppression, change `PhoneMouse` and `TipsyScreen.Around.ThroughPhone`.
4. Run `PhoneArm`, `PhoneCamera`, `PhoneCrowd`, `Camera`, `Contracts`, `Structure`.
