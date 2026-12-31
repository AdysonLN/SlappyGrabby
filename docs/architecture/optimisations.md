# Startup and interaction optimisations

The goal is to keep the game responsive during plugin load, character redraws and the first grab. Work that the bone update needs immediately is compiled ahead. Expensive geometry waits for an interaction. Repeated requests for the same character share work.

## What caused the stalls

Compiling most of the plugin and APE at startup kept several CPU cores busy for seconds. Deferring too much moved compilation into the first frame that needed a hand pose, soft physics or a prop.

An in-game trace recorded a 147 ms bone update during hand preview. The runtime attributed 126 ms to compilation and 21 ms to garbage collection. Other slow steps included soft physics at 44 ms, prop updates at 54 ms and prop posing at 43 ms. These timings describe individual steps and can overlap with the enclosing frame.

The useful distinction is **where the first call runs**. A surface builder can compile a method on a worker. A hand preview needs its answer in the current bone update.

## Startup order

| Stage | Work | What can proceed afterwards |
|---|---|---|
| Main batch | Plugin entry points, selected frame helpers, the Ape.Game adapter, common poses and measurements, game tables, serialisation and IPC setup | The plugin can begin frame and bone updates once `CodeReady` opens. |
| Rendering | Aftertouch.Render on one background worker | Drawing and body measurement can start once `LibrariesReady` opens. |
| Audio | Short clips on the same worker | Clips become available as they are read. Neither readiness check waits for audio. |
| First interaction | Surface construction, collision layout and the first practice hold | The prepared scene can serve subsequent requests while the body remains current. |

[WarmUp](../../source/Warm.cs) runs the main batch on at most two low-priority workers, including the worker that handles setup. Each worker pauses for about 10 ms after roughly 10 ms of compilation. Pauses happen between methods. A long method can exceed this budget.

Pacing ends 12 seconds after startup for the main batch and 24 seconds after startup for rendering. The corresponding readiness timeouts are 20 and 30 seconds from startup. If a timeout opens a gate early, a first use can still encounter compilation. The game thread and interactive layout workers never take these warm-up pauses.

### Selecting methods

[WarmList](../../source/WarmList.cs) keeps constructors, feature entry points, compiler callbacks and direct generic calls involving value types. It also prepares common collection operations such as lookup, insertion and resizing. Selected bulk copies, set operations and generated record comparison wrappers wait for first use.

Most private instance helpers on top-level plugin classes are deferred. `FrameHelpers` identifies exceptions used synchronously by hand previews, soft physics and props. The selected APE types include the wrist pose, arm guidance, finger placement and nested grip searches. They enter the main batch because the bone hook can run before rendering is ready.

APE uses an explicit type list and skips the assembly-wide generic scan. Point layouts, surface construction and the remaining solver paths compile when needed. The first local practice hold exercises the solver on the arm worker. It does not scan APE again.

## Interaction queues

[ArmsAhead](../../source/ArmsAhead.cs) collects current demand each frame. [Arms](../../source/ArmHold.cs) schedules the heavy work. The priorities below share one arm builder, so adding a target does not create another concurrent scene build.

| Request | Scheduling rule |
|---|---|
| Local body | Prepare while grab keys are held over the world, a hand is active, or a reach or rest needs a partner. A self-hold still counts after key release. |
| Active hands and resting partner | Merge requests by actor, preserve the first position and retain any request for skin. |
| Skin and surface reads | Feed [WornLooks](../../source/WornLooks.cs) while the arm builder is busy. The next hand can obtain its surface before the current scene finishes. |
| Hover | Keep one replaceable target. Begin speculative scene preparation after 250 ms on the target with grab keys held. |

A hand with a surface ready and no current scene takes priority over an unrelated hover build. If the hand takes the hovered character, the existing job continues. Releasing the keys or settling on another target cancels work needed only for hover. A cancelled request can be retried.

An idle outfit change or redraw no longer starts a new arm layout by itself. Other features, including [measured bodies](../../source/MeasuredBodies.cs), can still request character data independently. APE retains recent layouts for matching body content. A reused layout still needs a current pose and a valid character. Keep the existing identity, draw, mesh and rig checks when changing cache behaviour.

[Background](../../source/Background.cs) limits each interactive point layout to one third of the logical processors available to the runtime, rounded up and capped at four. This limit is independent of the two-worker startup cap. Neither limit describes total CPU use across the game.

## Measured trade-offs

The following offline measurements compare broad deferral with selective warm-up of frame-critical methods. Each row describes a specific test, not a general performance guarantee.

| Measurement | Broad deferral | Selective warm-up |
|---|---:|---:|
| First synthetic two-hand ghost pose | 135.46 ms | 6.43 ms |
| Compilation within that pose | 134.27 ms | 5.82 ms |
| Worst pose frame for the first highball prop | 50.9 ms | 10.6 ms |
| Time from constructor return to library readiness | 9.99 s | 11.26 s |
| Mean CPU cores used during main warm-up after constructor return | 1.01 | 1.05 |

The startup probe used a collectible assembly load context. An ordinary load context gave substantially different compilation timings. The pose and prop comparisons used separate processes with tiered compilation disabled. The ghost measurement covered `PoseGhost` on a synthetic pose, while the in-game hand preview also plans the interaction and prepares the mesh.

Selective warm-up added about 1.3 seconds to library readiness in this comparison. The first-use results still need confirmation in a crowded game scene. CPU time and elapsed time alone cannot establish a temperature change.

## Regression checks

1. Keep the location, camera, frame cap, outfit and background workload as consistent as possible. Record the starting CPU temperature and compare several cold loads separately from repeat interactions.
2. Load the plugin without holding grab keys. Record the main batch, rendering and audio timings from `[warm]`. Setup is included in the batch. Avoid adding it twice.
3. Change clothes and redraw while idle. Check for unexpected `[arm]` scene builds. Repeat with a hand held on the local character to verify that active demand survives key release.
4. Preview a hand over a new character, then repeat on the same outfit. Record both the worst frame and the time until the hand is ready. A background surface duration is a different measurement from a blocked frame.
5. Move between targets, release the keys during a build and turn a hover into a grab. Confirm that obsolete work stops, the active target keeps its progress and a cancelled target can be requested again.
6. Equip a prop for the first time, open an optional window and repeat both actions. Check `[hitch]` and `[freeze]` for compilation and garbage collection separately. Also check unloading during warm-up.

| Suite | Coverage |
|---|---|
| [FirstUse](../../tests/FirstUse/Program.cs) | Main-batch membership, deferred work, collection helpers and first-use setup |
| [Contracts](../../tests/Contracts/ArmBodiesStop.cs) | Idle demand, cancellation, merged requests and skin requests while the builder is busy |
| [HandSet](../../tests/HandSet/Program.cs) | Pose regression checks and independence of preview and live hands |
| [PropTake](../../tests/PropTake/Program.cs) | Prop handling and optional per-frame timing with compilation counts |
| [Structure](../../tests/Structure) | Ownership, layer boundaries and architecture checks |

When a new hitch appears, identify the slow frame step and measure its compilation time first. Trace the methods compiled during that step, then add only the synchronous dependencies to the relevant warm-up group. Recheck cold startup, first use and repeat use together. If compilation accounts for little of the delay, investigate allocations, geometry or waiting before expanding the queue.
