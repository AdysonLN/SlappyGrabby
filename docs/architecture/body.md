# The body: how a wish becomes moved bones

This page covers everything that moves a body: arms, hands and fingers, the back, hips and legs, the head, limbs left loose and whole poses. The plugin decides what is wanted and APE, the library in `Ape/`, works out how the joints get there. Read it before you change how anybody moves.

```mermaid
flowchart LR
  wish[Wish: click, pair, sign, prop] --> hold[What is kept: holds, hand slots]
  hold --> goal[Goal: spot, way, fingers]
  skin[Skin read off the body] --> goal
  subgraph APE
    solve[Solvers: joints for a goal]
  end
  goal --> solve
  solve --> rig[Written to the game's bones]
  rig --> late[Put on late: what follows]
```

The frame and its lists are in [core.md](core.md). Pairs and what they are told are in [pairs.md](pairs.md). Props and the phone are in [props-and-phone.md](props-and-phone.md). Damage, pleasure and lasting states are in [dps.md](dps.md).

## The one rule everything here hangs on

**Every sum that moves a body is in the library APE (`Ape/`, a submodule with its own repository), and none is in the plugin.**

The plugin says WHAT is wanted: which hand, onto which spot of whose skin, how the fingers lie, what may not be touched, how fast, and when it is over. APE says HOW the joints get there: reach, elbow, wrist, collarbone, back, hips, knees, feet, head, fingers, springs of limp limbs, walking a hand round a body, and easing from one pose to the next.

APE is general. It knows nothing of the game's bones by name, of this plugin's features, or of Dalamud. The one part of it that reads the game is `Ape.Game`. The solvers that need bone names find them in a skeleton they are handed. The plugin, Instant Pose and Instant Edit use the same code, so a sum written here would be missing in the others and would drift from theirs.

What is missing in APE is added to APE, with a test there, and then used.

Every solver is out of the plugin. What the check below still finds is listed by name in `tests/Structure/solvers.txt`, each with the reason why it is none.

### How the rule is checked

The suite `Structure` reads the plugin's source as text, without compiling it (`tests/Structure/Solvers.cs`). It flags a method or constructor that looks like a solver:

| Sign | What it looks for |
|---|---|
| lengths | the law of cosines |
| bone | a bone turned by an angle that was made from two directions |
| toward | an arc cosine or arc sine followed by a turn |
| tries | a loop that makes turns or prices them and keeps the best |
| closer | a loop that turns on from its own last turn and measures the distance left |
| halving | a search that halves its range |

All signs but the first two count only where the method or its own names speak of a part of the body.

A flagged method that `tests/Structure/solvers.txt` does not list fails the suite, with a message that names the place in APE to look at. The file has these headings: code that says what is wanted and what is in the way, and asks APE how a body does it; swings and soft things moved by their weight; things that are no bodies; and code that only reads, holds or undoes. A sum about a body's joints is never added there: it goes to APE. An entry whose sum has gone is taken out, by hand or with `dotnet run --project tests/Structure -- lower`. `dotnet run --project tests/Structure -- solvers` shows everything found, with its signs.

The check reads signs, not meaning. A bone turned by a fixed angle times a weight passes it. Such turns exist in climaxes, shaking, walking a leash and breast play. A new one is acceptable only as long as it is a gesture with its own size. As soon as it has to reach something, it is a reach, and a reach is APE's.

## 1. The boundary

The members below are the ones to ask. The last column names the classes that ask today. A class may live in a file of another name, and several classes are partial over many files. `Arms` is the hands' arm class, spread over `ArmHold.cs`, `ArmTold.cs`, `PosedArm.cs` and more.

### Arms

| What you want | What APE has for it | Who asks |
|---|---|---|
| a hand lying on measured skin, followed while both move | `ArmAsk`, `BodyData`, `BodySnapshot`, `ArmSlide`, `ArmStart`, `ArmLaid`, `ArmState` | `Arms` |
| the way from the animation to a held arm and back, round the bodies | `ArmWay`, `ArmFlow.Straight`, `ArmFlow.Push`, `ArmDriver` | `Arms` |
| the trunk leaning when no arm reaches | `ArmLean.Hand`, `TrunkLean` | `Arms` |
| a hand kept inside what an arm can do | `ArmLimits.Keep`, `ArmLimits` | `Arms` |
| what an arm must keep out of, asked while it moves | `ClearanceFrame`, `PointSurface`, `Sweep.Ball`, `ObstacleBody.Prepare`, `NearestFacing`, `SkinMath` | `Arms`, `Shafts` |
| an arm for a hand put somewhere, frame after frame | `ArmPlacer.Place`, `ArmPlacer.Solve`, `PalmGoal`, `PoseRig`, `ArmBones.For`, `HandRig.For`, `ArmPlaceState` | `Arms` |
| the elbow's preference and the arm's plane | `ArmPlacer.Pole`, `ArmPole` | `HandPoser` |
| the same for a placed arm | `ArmPlacer.ExamplePole`, `ArmPlacer.ElbowWay`, `ArmPlacer.BetweenPoles`, `GripSearch` | `Arms`, `PhonePoser`, `PlacedHands` |
| the collarbone going along with a reach | `ArmPlacer.Follow`, `ArmPlacer.Collar`, `CollarRule`, `ArmPlacer.ShoulderOver` | `Arms`, `SignTables`, `HandReach` |
| a swing that no joint is strained by, a hand kept in reach | `ArmPlacer.ComfortableSwing`, `ArmPlacer.EdgeSwing`, `ArmPlacer.Prefer`, `ArmPlacer.Adjust`, `ArmPlacer.KeepInReach` | `PhonePoser`, `LeanPoses`, `Arms`, `BoneShape` |
| a goal brought to where the arm's reach ends | `ArmPlacer.Within` | `PlacedHands`, `Signs`, `PropHands`, `PropScene`, `ToyPosing`, `LeanPlans` |
| a hand kept out of the trunk or out of the camera's sight | `ArmPlacer.Outside`, `ArmPlacer.OutsideView`, `ViewVolume`, `ArmHang`, `ArmViewHistory` | `PhonePoser`, `Arms` |
| the elbow bent for a target, nothing else | `ArmPlacer.Bend`, `ArmPlacer.ReachPalm`, `ArmTurns`, `TwoBone.Toward`, `TwoBone.Between` | `Arms`, `CarryPoser`, `Tits`, `Fight`, `PropScene`, `LooseChains`, `CardBodies`, `RaceSeat`, `Fireworks` (by `PlainMath.Bent`) |
| a slap that lands and goes back | `ArmStrike`, `ArmPlacer.Strike`, `ArmPlacer.StrikeMoves` | `SlapSwing` |
| a hand shown toward the camera | `ArmPlacer.Present`, `ArmPlacer.Presentation` | `Arms` |
| an arm after a learned example, followed over frames | `ArmGuide`, `ArmGuideDriver`, `ArmGuideSearch`, `ArmGuideFit`, `ArmGuideWay`, `ArmGuide.Easiest`, `ArmGuide.Hold` | `HandPlace`, `PlacedHands`, `PropHands`, `LeanPlans` |
| something taken from one hold into another | `ArmTransfer`, `IArmMiss` (what has to arrive), `ArmGuide.Land`, `ArmGuide.EaseTurn`, `ArmGuide.RefitTurn` | `PropHands`, `PropMotion` |
| an arm keeping pace with a moving goal, hung as the world pulls | `ArmGuide.Follow`, `ArmGuide.Travel`, `ArmGuide.AboutShoulder`, `ArmGuide.TurnHand` | `PropMotion` |
| an arm played from made samples | `ArmSample` (`ArmSample.Of`, `ArmSample.Through`, `ArmSample.Between`, `ArmSample.ForearmTurn`, `ArmSample.TurnHand`, `ArmSample.AboutShoulder`) | `PropScene`, `SceneArm`, `PropHands` |
| the elbow dragged or left swinging by the mouse | `ElbowSolver.Projected`, `ElbowSolver.Follow`, `ElbowSolver.Swung` | `ElbowPulls`, `FreeArms` |

### Hands and fingers

| What you want | What APE has for it | Who asks |
|---|---|---|
| a frame on a palm, and a wrist from a spot | `PalmFrame.Facing`, `PalmFrame.From` | `Signs`, `LeashPoints`, `LeanPoses`, `SkinLanding` |
| the palm and wrist of a hand on skin | `ArmPlacer.Palm`, `ArmPlacer.Wrist`, `PalmContact`, `PalmRest.From` | `HandPoser`, `Arms` |
| a hand's turn taken round toward a way | `HandWay` | `HandPoser`, `PropScene`, `LeanHand` |
| a grip round a handle or a bar | `ArmPlacer.Grip`, `ArmPlacer.GripFrame`, `GripArc`, `AxialSurface`, `ProfileSurface`, `RoundedBar` | `HandPoser`, `GripWork`, `ToyPosing`, `GrabRules` |
| fingers laid across a palm | `ArmPlacer.FingersAcrossPalm` | `HandPoser` |
| fingers shaped, curled, closed until they touch | `HandShapes`, `FingerBend`, `FingerLay`, `FingerMeasure`, `FingerSample.FromModel`, `FingerClosing`, `FingerConstraint`, `HandPatch`, `IPointGap` | `GripWork`, `HandPoser`, `ToyPosing`, `LeanHand`, `PoolBodies`, `Contact` |
| an open hand lying on something flat | `FlatHand.On`, `SeenPoints` | `LeanFingers`, `LeanHand` |
| a tube or an opening held by its shape | `ArmGrasp`, `ArmGrasp.Build`, `ArmGrasp.Ease`, `GraspTube`, `BodyData.Shaft`, `BodyData.ArmRegions` | `Arms` |
| a palm seated on the skin round it | `HandSeat` | `SkinLanding`, `HandPoser`, `HoleFits`, `Contact` |

### The rest of the body

| What you want | What APE has for it | Who asks |
|---|---|---|
| the mouth or a hand brought to a spot by the whole body | `BodyReach.Solve`, `BodyReach.SolvePosture`, `BodyReach.Glide`, `ReachGlide`, `ReachBounds`, `ReachGoal`, `ReachRig.Prepare` | `Stances`, `LeanMath`, `StanceReach` |
| squatting, kneeling, tiptoes, sitting on a height | `BodyReach.Squat`, `BodyReach.Kneel`, `BodyReach.Tiptoe`, `BodyReach.GlideStance`, `BodyReach.SitForHeight`, `BodyReach.SeatForHeight`, `KneelTarget`, `HipsLevel.Of` | `Stances`, `LeanMath`, `StandingBody` |
| hips moved with the feet kept | `BodyReach.PlaceHips`, `BodyReach.KeepStance`, `BodyReach.LiftHeel` | `Stances`, `PhonePoser`, `StandingBody`, `StanceReach` |
| the back bent, turned, nodded, rocked | `BodyReach.BendBack`, `BodyReach.BendToward`, `BodyReach.TurnBack`, `BodyReach.TurnFor`, `BodyReach.PitchForReach` | `Leaning`, `LeanMath`, `StanceReach`, `HandPoser`, `LeashArms` |
| what of the pose is put back after a reach, hips let down again | `BodyReach.RestoreArms`, `BodyReach.RestoreHead`, `BodyReach.RestoreNeck`, `BodyReach.Settle` | `Leaning`, `Stances`, `StandingBody` |
| a place to stand for a lean, a step taken there | `StandBody`, `BodyReach.StandFor`, `BodyReach.Step`, `BodyReach.HipsBetween` | `LeanMath`, `StandingBody` |
| two mouths meeting, both bodies bending for it | `BodyReach.Meet`, `MeetingSearch`, `ReachStay` | `Kissing`, `Stances` |
| two people meeting at one point | `BodyReach.SharedPoint`, `BodyReach.ApartFor`, `BodyReach.ApartAtMost`, `BodyReach.InReach` | `HandInHand`, `HoldPoses`, `PairEmotes`, `Leading` |
| the body lowered or a limb lined up | `BodyReach.LevelForDrop`, `BodyReach.Align` | `Tits`, `CarryPoser` |
| two body parts kept apart | `Clearance.Separate`, `ReachCapsules.Distance` | `CarryPoser`, `Shafts` |

### Head and eyes

| What you want | What APE has for it | Who asks |
|---|---|---|
| the head held on its aim while the back turns under it | `HeadSolver.Keep` | `HandPoser` |
| the head and neck turned to a spot | `HeadSolver.Follow`, `HeadSolver.Look`, `HeadSolver.PitchNeeded` | `PropHeads`, `PhonePoser`, `PropScene` |
| where the head will be | `HeadSolver.Predict`, `GazeFrame` | `PhonePoser`, `PropScene`, `PropHeads` |
| the turn shared between neck and eyes | `HeadSolver.ShareYaw`, `HeadSolver.Eyes` | `PhonePoser`, `CrowdLooks` |

### Loose parts, chains and motion

| What you want | What APE has for it | Who asks |
|---|---|---|
| a limp limb, head or tail hanging or riding | `LimpLimb.Hang`, `LimpLimb.Ride`, `LimpLimb.Within`, `LimpLimb.Step`, `LimpState` | `Dangles`, `CarryPoser`, `Shafts` |
| a joint held inside what a person can do | `JointLimits.Clamp`, `JointLimits.ClampRotationVector`, `JointLimits.KneeDirection`, `JointLimits.ArmRange`, `JointLimits.Measured` | `DangleJoints`, `Shafts`, `GrabRules`, `CarryPoser`, `ArmsHeldBack` |
| a chain bent, fitted or laid along a path | `PinSolver.BendAt`, `PinSolver.FitAxis`, `PinSolver.FollowPath`, `PinSolver.PathPoint`, `PinSolver.PathLength`, `PinSolver.ClearArc`, `PinSolver.Between`, `PinSolver.SoftDistance`, `PinChains` | `LooseChains`, `ShaftPath`, `TailFits`, `StrokeFollow`, `ToyPosing`, `PhonePoser` |
| easing that does not jump | `MotionMath`, `JumpEase`, `TurnEase`, `HandShapeEase`, `PoleSpring`, `TurnRule` | `PlacedHands`, `HandPoser`, `PropHands`, `PropMotion` |
| the other side of a pose | `MotionMirror` | `PlacedHands` |
| a whole pose kept as turns from rest | `RestPose`, `MotionTransform` | `CarryPoser`, `Skeletons` |

### Reading bodies

| What you want | What APE has for it | Who asks |
|---|---|---|
| somebody's mesh and bones as they are drawn | `BodyReader`, `Outfit`, `OutfitInput`, `IOutfitSource`, `DecodedModel`, `DecodedMesh`, `BoundMesh`, `CharacterCapture`, `DrawSnapshot`, `LivePose`, `CharacterBody`, `BodyPose` | `SkinLibrary`, `PenisMeasure`, `Arms` |
| one body kept up to date | `LiveBody` | `WarmUp` |
| many people's measures without stalling | `LiveCrowd`, `BodyMeasures.NeededBy` | `MeasuredBodies`, `SkinLibrary`, `Measured` |
| where the body's parts are | `BodyShape`, `BodySpot`, `BodyRing`, `BodyTube`, `BodyOpening`, `BodyBall`, `BodyParts`, `BodyCut` | `Measured`, `BodyView`, `MeasuredBodies` |
| a surface to hit, walk over or aim at | `SurfaceMesh`, `SurfaceSource`, `HitSurface`, `PosedHits` | `SkinLibrary`, `SkinPicker`, `ShotHits`, `Measured` |

The plugin also passes on APE's plain values without asking them anything, such as `ArmRig`, `ArmPose` and `Grip`.

### What APE has and the plugin does not ask for

Before you write a sum, look here too. Much of this is what the editors use for dragging a pose, and APE also uses some of it inside.

| Classes | What they do |
|---|---|
| `ArmSolver`, `ArmEase`, `ArmPlaces`, `Spine`, `ArmGuideState` | the arm solver itself, what goes behind it, and what a search keeps, run through the members above |
| `ArmReachSolver`, `ArmChain`, `IArmObstacle`, `ReachWay` | a whole arm dragged past its reach, helped by collarbone and back |
| `ContactArm`, `IContactArm`, `ContactBody`, `ContactFits`, `ContactSkin`, `ContactSurface`, `HandContactDrag`, `HandContactResult`, `BodySurface`, `SurfaceBuilder`, `HandDepth`, `PalmRig`, `IPalmTrials`, `ElbowDragState` | dragging a hand or an elbow over a posed mesh |
| `HipSolver`, `HipAnchor`, the drags of `HeadSolver`, `TurnSolver`, `TurnIkState`, `PinSpec`, `PinChain` | dragging hips, head or a pinned limb |
| `LimbClear`, `LimbSwing`, `LimbBones`, `PosedSurface`, `DrawnPose` | keeping a dragged limb out of bodies |
| `CapsuleBody`, `RigidSurface`, `RefinedClearance`, `SampledClearance`, `IBodyClearance`, `MeshReference` | other ways to ask how close something is, and the reference they are tested against |
| `HandRecipe`, `HandChain` | saved hand shapes |
| `HandShape` | one hand as its skin has it, measured from a mesh |
| `BodyMesh`, `BodyLimb`, `BodyLips`, `MeshView`, `ModelInput`, `SkeletonInput`, `CharacterInput`, `CrowdPerson`, `LivePerson`, `Rigged`, `SkinAnchor`, `SurfaceBuildStats` | what the reader and the crowd work with inside |
| `PosingText` | the words a solver says when it refuses a bone, which a plugin may replace with its own |
| `Fixture` and the classes named after it in `Ape/Fixtures` | recordings for APE's tests |

## 2. From a wish to a bone

### What is kept

`Holds` says who has each hand. It is one class over many files, with `Holds.ActingNow` for the person whose hands the mouse has, and collections for the other people: your own actors, pairs' partners.

`HandSlots` is the two hands of one person. A `HandHold` is one of them, and it is made of parts for what kind of hold it is: `HandSpot` for the spot on skin, `ShaftGrip`, `LooseGrip`, `JoinedHands`, `SlapRun` and `ArmRun`. `ArmRun` carries the arm's own memory between frames.

`Acting` says whose hands are being worked on now, for the code under it that does not take that as an argument.

### When it is posed

Everything that writes bones runs in the frame list `Bones` on the game's thread. The order in the list is a list of who depends on whom, and [core.md](core.md) gives it. The rules that follow from it:

- **Whole bodies are placed before hands**, because a hand must reach for a body where it finally stands. Line-ups, physics, crouching, a drunk body and a passed out body come first.
- **The waiting arms are marked before the first hand is posed.** `ArmsAhead.MarkWaitingArms` marks the arms that move later in the frame, so that an earlier hand does not keep out of an arm that is about to move away (`Body.WithoutWaitingArms`).
- **Kisses, carrying, fighting and DPS pose after the hands.** `LiveHands.ApplyHands` poses hands; a hand that has to come after a kiss is posed after it.
- **Props, the phone and signs place their arms after the hands**, so a thing in the hand is where the arm ends.

Decide in `UiOn`, pose in `Bones`. The game poses bones only during the bone update, and anything written outside it is overwritten.

### Writing the bones

`HandPoser.ApplyHandSet` runs one person's two hands in parts: first the body, then for each side `Contact.Begin`, `StepHold`, `AimPalm`, `SwingAndTurn`, `PlaceShoulder`, `SolveArm`, `BendFingers` and `FinishHand`. `HandSetBones` takes the body up before and leaves it after. A part that answers false says there is nothing more to do for that hand. What one hand's solving hands on lives in `HandSolve`. A new field goes into `HandSolve.Empty` too, because one instance is used again and again. The suite `HandSet` holds this.

There are two `HandPoser`s: the real one and one for the ghost preview. They do not share their memory of the last frame.

`Skeletons.Of` gives the `Rig` of a pose: the bone names and the data APE needs. A `Body` holds what was written to one person last time.

**Start from the game's bone, not from ours.** A frozen or paused animation leaves our own last write in the bone, and posing from it adds the turn again every frame. `Skeletons.StartOf` returns what the game had, and every write is recorded with `SkinNow.RecordPre` and `Skeletons.Follow`, which later tells who has moved the bone since.

`PosedBones` is the same idea for bones posed over the game every frame, such as an open mouth: `PosedBones.Start`, `PosedBones.PutBack`, `PosedBones.Write`.

Fingers are written only through the finger classes (`FingerBones`, `FingerShape`). A finger joint is not turned with `RotateSubtree`, because the saved shapes and the ways they are eased would not see the change.

### What is put on late

A game or another plugin may move bones after ours. The `Drawn` list repeats what has to follow the body as it is finally drawn: soft spacing, faces, prop hands, shafts. `SkeletonBones` also gives `DeltaOf`, how much another plugin, Customize+ above all, changes a bone from what we wrote.

`ArmsHeldBack.Apply` runs after all arms. It turns back a collarbone or upper arm that we have turned further than the game's own animations ever turn it, plus some room. It holds back only bones we wrote this frame, so that the game's animation and animation mods are left as they are. It does not hold the elbow or wrist, because the placers hold those themselves and a later limit fought them until the arm shook.

### What is worked out ahead

An arm search takes milliseconds, and frames have none to spare. So an arm on measured skin is asked in one frame and laid on the skin as it is by then in the next or later one (`ArmStart`, `ArmLaid`).

- While the work rests, all of it is the bone update's. From the question until it rests again it belongs to the background.
- **A pose is read by the bone update alone.** The background gets copies and meshes.
- APE starts no thread of its own. The plugin does: the arm work in `Arms`, the long searches of placed hands in `HandPlace.Worker` (inside `Background.Enter`) and the search for a lean.

`ArmsAhead.UpdateArmBody` runs every frame on the UI side and gets ready what the search needs before the first reach, also in GPose where there is no measured body.

The hand queue merges requests for the same actor in first-request order, keeping any request for skin. It feeds the skin queue even while the arm builder is busy. Hover has one replaceable slot. A hand with a surface ready but no current scene preempts work for hover alone. A hand on that same actor keeps the running job. Both queues share one arm builder.

Building a body can take a second. APE keeps the last dozen it built: the same skin read anew (a redraw, clothes put back) costs a few milliseconds. `Arms.ArmFewCores` sets APE's point layout parallelism from `Background.BatchWorkers`. The arms ask for your own body only while the grab keys are held over the world, a hand is in use (including on yourself), or a partner is needed for a reach or rest. An idle redraw waits until the next such request. Other bodies are prepared for the hands or when the mouse stays on someone **while the grab keys are held**. What is made for the mouse alone is stopped when the keys go up or the mouse has gone to somebody else. A finished one is kept as long as the surface it was made of (`SkinLibrary.SurfaceIdle`, `SurfacesKept`).

## 3. Placed arms and hands

A placed arm is one that is put somewhere and turned some way, with no skin to lie on: a sign, something held up, a phone, a toy.

| Kind | Class that places it | What is its own |
|---|---|---|
| hand signs | `Signs` | the tables in `SignTables`, poses chosen in `SignSelection`, pair emotes in `PairEmotes` |
| props | `PropHands` | carried, lifted to the mouth, poured, thrown; see [props-and-phone.md](props-and-phone.md) |
| the remote toys | `ToyPosing` | where each toy goes on a body |
| the phone | `PhonePoser` | keeps the hand out of the picture |
| leaning on things | `PropHands`, with goals from `LeanPoses` | the hand lies on a surface |
| the fist on a leash | `LeashArms` | two-bone reaches of its own |

They share this:

- **`PlacedHands`** keeps one `ArmGuideDriver` for each hand of each person, blends an arm in and out, eases edits and turns, and tells the elbow and the collarbone how to follow. `Signs`, `PropHands` and `ToyPosing` use it.
- **`HandPlace`** keeps the shared guide, turns a wrist and palm into the goal, and runs a long search on its worker while the arm shown goes on.
- **`Arms.PlaceArm`** (in `PosedArm.cs`) is the way to have an arm placed: it takes the wrist and hand, the way of the elbow and what to keep from the last frame. It gathers the obstacles, asks `ArmPlacer` and writes the result. An arm that comes out as no number is left as the game animated it (`Arms.ArmAsAnimated`).

The tables stay in the plugin: every sign's angles and spots, the grips by size, a toy's own bend. A new sign needs no new APE.

**Palm frame.** `HandPoser.PalmNormal` reads the palm from a pose. `PalmFrame.Facing` makes a frame from fingers and palm. The sign tables count the point on a hand as plus toward the little finger, APE counts plus toward the index finger, so `SignTables` mirrors it when it asks.

**Grips and finger shapes.** `GripWork` closes a hand round a prop from how it is held (`RpHow`: an `RpHoldKind` and a thickness), `Grips` keeps the results, `GripTables` holds measured numbers. `ToyPosing` and `LeanHand` ask APE's `HandShapes` the same way.

**Never average two hands.** Where two hands want different things, the body takes a share of each want (`BodyReach.ReachGoal`) and each arm then solves its own.

## 4. Hands on skin

| Class | What it does |
|---|---|
| `SkinLibrary` | reads somebody's body in the background, and keeps it while it is wanted (`SkinLibrary.RequestSkin`) |
| `SkinCloud` | sampled skin points, rest transforms, patches, the hand's mesh and the built surface of one person |
| `MeasuredBodies` | the parts of a measured body: openings, mouth, shafts, breasts; `MeasuredBodies.MeasuredFor` asks |
| `SkinNow` | where any skin point is at this moment (`SkinNow.SkinPointNow`) |
| `SkinPicker` | where on whose skin the mouse points. Mesh picking checks visibility and cursor distance before requesting a skin. |
| `SurfaceLanding`, `SkinLanding` | how a hand lands there and stays: which surface, how deep, which way the palm lies |
| `Contact` | the patch of skin a hand is touching, so that the fingers can close on it |

A spot is kept as skin, not as a place in the world. A `HandHold` stores which points it lies on, and they are read again as drawn each frame. The hand moves with the breathing, the animation and the clothes, without jumping.

**Never read a character's model or measure a body beside this.** Two readers would hold two copies, and the background work is APE's.

A shaft is not a point: each skin point knows how far along the shaft it is at rest, so the cross section at a hand is the points that far along, as drawn now.

The fingers follow the surface (`HandPoser.BendFingers`, `Contact`). Where the hand's own shape is held rather than the skin, `ArmGrasp` sets the hand from the tube or the opening itself, and pairs can make the same grasp from a few numbers without a search.

A hold that has no measured skin under it is still made. Its arm goes through the arm placer of section 3 instead of the arm solver.

## 5. The body behind the hand

A hand is rarely enough. What goes along:

- **The head and torso.** `HandPoser.HandsTwist` turns the upper body toward what the hands hold to the side or behind, shared over three spine joints, eased per person. `HandPoser.KeepHeadOnTarget` gives the head back its aim (`HeadSolver.Keep`).
- **The collarbones** move with the reach (`ArmPlacer.Follow`, `CollarRule`).
- **The legs.** `Stances` keeps who stands how and `KissLegs` asks APE for the legs: a small step down, a squat, a kneel, a rise on the toes. `HandsLegs` and `LeanLegs` are the hands' and the lean's asks.
- **Crouching.** `Crouching` keeps how far down each person is, from the key and the mouse wheel, and `CrouchFrame` poses it before and after hands and kisses. The legs glide there with the hips, the knees and the feet all at once, and back up the same way (`BodyReach.GlideStance`). `Stances` says how far down and how fast.
- **Standing bodies.** `StandingBody` handles standing for a reach and drunk swaying, before the hands (`StandingBody.PoseBeforeHands`) and late (`StandingBody.PoseLate`).

**The feet stay where the animation has them.** A leg is bent to keep the foot, because a foot that slides over the floor is seen at once.

A body moved late in the frame carries its hands with it. `StanceReach` reads the footing before the movement and puts the body back on it, and a hand in somebody's body is put back on the body after it has moved.

Where two hands, a kiss and a stance want different things, each of them states its wish and APE solves once. Writing twice over one bone makes them fight.

## 6. Leaning and kissing

### On tables, walls and people

`Leans` keeps who leans on what. The classes:

| Class | Part |
|---|---|
| `LeanPicker` | where the mouse would put a hand, and whether it can |
| `LeanPlans` | plans it: the stance, the wrist, the fingers |
| `LeanMath` | stands for the lean, pure sums that go through APE |
| `LeanPoses` | the arm's aim and the elbow as they are posed |
| `LeanHand`, `LeanFingers` | how the open hand lies flat on the thing |
| `LeanFrame` | keeps it up to date each frame |
| `LeanAgain` | puts you back where you were |
| `LeanPreview`, `LeanHandles` | the ghost and the handles |

`LeanFrame.UpdateLeans` runs on the UI side, and the arm is placed in the `Bones` list by `PropHands`.

### Kissing and mouths

`Kissing` finds the two who kiss (`Lips`, `KissMeeting`). `Leaning` brings one mouth to a spot: it reads where the lips are, asks `KissLegs` for the legs when a lean is not enough, and bends the back with APE's members. `KissFrame.Apply` runs the whole step: kisses, a mouth's own DPS, crouch, legs, phones and the hands after the kiss.

`Body.MouthTaken` says how much a lean has the mouth and the head this frame. A climax gives way by that much.

A spot too far from the mouth, when the legs do not help, is not leant to at all: `Leaning.To` answers false.

### Hugging

`Hugging` starts, updates and ends a hug. As far as bodies go it is two holds that stay together while the two are close (`Holds.TakeHug`); the arms are posed as any hands.

## 7. Head and eyes

Several things want the head. Who has it, in order of the frame:

1. **A turned back** keeps the head on its aim (`HeadSolver.Keep`, in `HandPoser`).
2. **A phone** turns it to the lens (`PhonePoser`).
3. **A kiss or a mouth's DPS** takes it over, and `Body.MouthTaken` tells the climaxes, which give way.
4. **A prop** turns it to what it looks at, unless the phone or somebody else has it (`PropHeads.Tilt`, called with `busy` and `looks`). The neck and head take a share of the way, the eyes the rest.
5. **Facing held** by a lock is written again just before drawing (`HeldPlayers.HoldHeldFacing`), because the game writes the facing too.

In first person, `PovHead` shrinks your own head and moves it into the neck, on your screen only, so that the view shows the body. Not in a cutscene, nor while the picture is taken from further off: the game's own camera stays in first person meanwhile.

## 8. Loose limbs, carried and fallen bodies, whole poses

| What | Class | How |
|---|---|---|
| limp limbs and head | `Dangles` | `LimpLimb`, held inside `DangleJoints` and the knee's hinge |
| somebody carried | `CarryPoser` | the carried one's pose from `RestPose` and `LimpLimb`, the carrier's arms placed to the carried body, clearance between them |
| somebody passed out | `PassedOut` | lies in one of several ways, on the bones `FightSkeleton` names |
| a fight | `Fight` | poses its own fighter's bones for attacks, blocks and falls |
| a grabbed or slapped part | `Springs`, `BoneSpring` | a spring per bone zone, with `ZoneDef` and `GrabRules` |
| chains: hair, tail | `LooseChains`, `TailDrag` | the springs are the plugin's, the chain geometry is `PinSolver`'s |
| somebody lined up | `LineUps` | moves the whole person, not bones |
| things thrown or dropped | `Tumbling`, `RagWorld` | things, not bodies |

A whole posed body writes many bones, so its place in the frame matters. Hands that reach for a body have to come after it. The carry is posed by the step "carry: pose", after the hands of the frame, and it places the carrier's arms itself. Where a kiss or a phone moves a body later still, the hands on it are posed again from where it then is (`LiveHands` and `CarryPoser.HandsAfterKiss`).

The fall of a knocked out fighter, a balloon's float and the walk of a leash have their own turns. They are gestures with their own size, not reaches.

## 9. What may go wrong, and what holds it

| What | What holds it |
|---|---|
| a body without a joint (a missing finger joint, ears, tail) | bone lookup answers with no bone, and that part is skipped |
| other sizes and races | APE's rigs are read from each skeleton; every length is measured, none is assumed |
| Customize+ scaled or shifted bones | drawn places are read where skin is meant (`DeltaOf`), and ours is put on over it |
| a Lalafell or a child | adult parts are left out as they are drawn (`BodyKind`) |
| somebody who is gone | the holds are dropped and nothing of theirs is written; the step "holds gone" |
| a skeleton replaced at the same address | the body's memory is thrown away when the rig changes |
| a game pose that changes in one frame | `ArmFlow`, `ArmDriver` and `ArmGuideDriver` go on from the shown arm; `JumpEase` for others |
| a number that is none | `Arms.ArmSound` leaves that arm animated; `RotateSubtree` refuses the turn |
| a frozen pose | the start is read with `Skeletons.StartOf`, so a turn is not added twice |
| a search that takes too long | the old arm is shown until the new one comes |

**A failed step is not the end of the frame.** The other steps still run, and a step of `Bones` that fails many times in a row rests for a while ([core.md](core.md)). A step that writes half of something gets a cleanup, and what a feature holds has to be let go of when the plugin unloads (`Unload.cs`, `tests/StopAll/order.txt`).

## 10. How to work on it

### APE's own tests

From the plugin's folder:

```
dotnet run --project Ape/Ape.Tests/Ape.Tests.csproj -c Debug
dotnet run --project Ape/Ape.Tests/Ape.Tests.csproj -c Debug -- posingtests
```

With no argument it runs most of the checks, and it prints `ok` or `FAIL` for each and `all passed` or the number that failed. Some groups run only when named: `posingtests`, `armtests`, `grasptests`, `bodytests`, `elbowtests`, `contacttests`, `steadytests`. The plugin's `tests/run.ps1` runs them all.

### APE and the plugin together

`Ape/` is a submodule. A change in it is a commit in its own repository first. Then the plugin commits the new pointer. Instant Pose and Instant Edit use APE too, so a change of behaviour there is a change for all of them.

### Comparing old and new motion

Each suite compares today's build with numbers written by an older one. Never rewrite them to make a change pass.

| Suite | What it compares |
|---|---|
| `ArmReach` | APE's arm on a real rig: reach, no jumping elbow, no arm from a bad number |
| `HandSet` | every bone of whole sets of hands, frame by frame |
| `HandPlace` | placed arms against the arm from before APE, at several frame rates |
| `PhoneArm` | arms, head, eyes and phone |
| `PropArms` | arms with things in the hand, bone by bone; `record` and `against` compare two builds |
| `Leaning` | legs and mouths; `show`, `frames`, `against` and `legs` compare two builds or a recording |
| `Replay` | fingers, grip rings and skin slides |
| `Signs` | the sign tables |
| `Grips` | the grip of every kind of hold |

The measures that count are the biggest jump of a bone in millimetres from one frame to the next, and how far a palm is off its spot. A change that is smoother but misses the spot is not better. Motion is also checked in the game, because no suite has a real skeleton, mesh or drawing.

## How to add ...

### A new way to hold somebody

1. A new part of the body to hold is a `ZoneDef` in `Physics.cs`, with its `ZoneKind` and `GrabRules`.
2. Add what the hold needs to `HandHold` as a part, in `Hands.cs`, and what solving carries to `HandSolve`, also in `HandSolve.Empty`.
3. Aim the palm in `HandPoser.AimPalm` (`HandPoserAim.cs`) and shape the fingers in `HandPoser.BendFingers`.
4. If another thing poses that arm, add it to `ArmsTaken.Free`, so that two do not fight for it.
5. If pairs should see it, add the word to the state; see [pairs.md](pairs.md).
6. If it needs a sum APE has not got, see below.
7. Run `tests/HandSet`, and `Contracts` when pairs are told.

### A sign's hand

1. Give it a number in `SignTables.Gesture` and a name in `SignTables.GestureNames`. The numbers are sent and saved, so never renumber what users have. The keyframes after the last gesture move up, and `Contracts` reports it.
2. Add its fingers in `SignTables.GestureShape`, and a second shape to move to in `SignTables.AccentShape`.
3. Add where the hand goes in `SignTables.SocialTarget` and the elbow's way in `SignTables.SignElbowPole`.
4. Add the face in `SignTables.GestureLook`, and the entry in the sign window's groups.
5. Do not pose the arm yourself. The goal goes through `Arms.PlaceArm`, which keeps the joints' limits. A hand that lands beside its spot usually has a goal no wrist can reach, so change the goal.
6. Run `tests/Signs` and `Contracts`.

### Something a hand lies on

- A part of somebody's skin needs nothing: the skin is read, and a hold on it works. A part that should have its own name and spring is a `ZoneDef`.
- A thing in the hand gets a shape in `RpHowOf` (`RpGrip.cs`): an `RpHoldKind` and half its thickness. `GripWork` then asks APE about the surface (`ProfileSurface`, `RoundedBar`, `AxialSurface`).
- A table or wall comes from `LeanPicker`, planned in `LeanPlans`, laid in `LeanHand` with `FlatHand.On`.
- Run `tests/Grips` for a grip, `tests/Swaying` and `tests/Leaning` for leaning.

### A sum that APE has not got

1. Ask first whether APE has it, in the tables above and in `Ape/docs/`.
2. Write it in `Ape/Ape/Posing`, or in the folder of the part it belongs to. It takes points, turns and lengths, or a `PoseRig`. It knows nothing of the plugin's features.
3. Add a test in `Ape/Ape.Tests`, then run the group it is in.
4. Commit in APE's repository.
5. Call it from the plugin, and remove the plugin's own sum and its line in `tests/Structure/solvers.txt`.
6. Commit the new submodule pointer with the plugin change.
7. Run `Structure` and the suite of the feature.
