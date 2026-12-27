using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Ape.Posing;
using ReferenceArm = GrabbySlappy.HandPlace;
using static GrabbySlappy.Tests.Replay;

namespace GrabbySlappy.Tests;

internal static class Guide {
    private static readonly ArmGuide Arm = ReferenceArm.Guide;

    [Fixture]
    private static void Grid() {
        Span<float> row = stackalloc float[HandPlace.Columns];
        foreach(var sheet in new[] { 0, 1 })
        for(var x = 0; x < 14; x++)
        for(var y = 0; y < 18; y++)
        for(var z = 0; z < 16; z++) {
            var offset = new Vector3(x, y, z);
            if((x + y + z) % 2 != 0) offset += new Vector3(.3f, .5f, .7f);
            var at = HandPlace.Shoulder + new Vector3(-.42f, -.63f, -.49f) + .07f * offset;
            var which = HandPlace.Near(sheet, at) ? sheet : HandPlace.Near(0, at) ? 0 : HandPlace.Near(1, at) ? 1 : 0;
            HandPlace.Look(which, at, null, row);
            var (f, n) = Arm.Natural(at, sheet);
            Require(Vector3.Distance(f, new(row[8], row[9], row[10])) < 1e-5f && Vector3.Distance(n, new(row[11], row[12], row[13])) < 1e-5f,
                $"sheet {sheet}, cell {offset}");
        }

        var before = new HandPlaceArm();
        foreach(var by in HandPlaceArm.By) {
            var p = HandPlace.Pose(by);
            var goal = ReferenceArm.Goal(p.Wrist, p.Fingers, p.Palm);
            var cost = before.Try(p.Grip, p.Fingers, p.Palm);
            var bounded = before.Try(p.Grip, p.Fingers, p.Palm, cost * .1f);
            Require(MathF.Abs(Arm.Estimate(goal, -1) - cost) < .02f && MathF.Abs(Arm.Estimate(goal, -1, cost * .1f) - bounded) < .02f,
                $"estimate and cutoff at {p.Grip}");
        }
    }

    private delegate float Solve(Vector3 wrist, Vector3 fingers, Vector3 palm, ReadOnlySpan<float> near, float keep, Span<float> best, bool rough);

    [Fixture]
    private static void FixedTrunk() {
        var solve = Headless.Kind("PropMotion")!.GetMethod("Solve", Headless.Any)!.CreateDelegate<Solve>();
        const float degree = MathF.PI / 180;
        var near = HandPlaceArm.By[0];
        Span<float> row = stackalloc float[HandPlace.Columns], q = stackalloc float[HandPlace.Joints];
        Span<float> best = stackalloc float[HandPlace.Joints], now = stackalloc float[HandPlace.Joints];
        foreach(var by in HandPlaceArm.By)
        foreach(var rough in new[] { true, false }) {
            var hand = HandPlace.Pose(by);
            var at = hand.Wrist + hand.Fingers * HandPlace.GripAlong + hand.Palm * HandPlace.GripOut;
            var keep = rough ? 0 : .12f;
            var least = float.MaxValue;
            var any = HandPlace.Near(0, at) || HandPlace.Near(1, at);
            for(var table = 0; table < 2; table++) {
                if(any && !HandPlace.Near(table, at)) continue;
                for(var corner = -1; corner < (rough ? 0 : 8); corner++) {
                    if(corner < 0) HandPlace.Look(table, at, null, row); else HandPlace.Corner(table, at, corner).CopyTo(row);
                    row[..3].Clear();
                    HandPlace.Give(at, row, hand.Fingers, hand.Palm, 180 * degree, 0, 0, q, out _);
                    var (cost, deep) = HandPlace.Uneasy(q);
                    var p = HandPlace.Pose(q);
                    var off = MathF.Acos(Math.Clamp(Vector3.Dot(hand.Fingers, p.Fingers), -1, 1)) + MathF.Acos(Math.Clamp(Vector3.Dot(hand.Palm, p.Palm), -1, 1));
                    var apart = 0f;
                    for(var i = 3; i < q.Length; i++) apart += MathF.Abs(q[i] - near[i]) * (i >= 9 ? 2 : 1);
                    cost = cost + 3000 * MathF.Max(0, deep - .004f) + .25f * off / degree + 400 * MathF.Max(0, Vector3.Distance(p.Grip, at) - .001f);
                    cost += keep * (apart / degree);
                    if(cost >= least) continue;
                    least = cost;
                    q.CopyTo(best);
                }
            }
            var got = solve(hand.Wrist, hand.Fingers, hand.Palm, near, keep, now, rough);
            Require(MathF.Abs(got - least) < .02f, $"fixed trunk at {at}, rough {rough}, cost {least} to {got}");
            for(var i = 0; i < best.Length; i++) Require(MathF.Abs(now[i] - best[i]) < .25f * degree, $"fixed trunk at {at}, rough {rough}, joint {i}");
        }
    }

    [Fixture]
    private static void Crossing() {
        var worker = new ReferenceArm.Worker();
        foreach(var fps in Rates) {
            var before = new HandPlaceArm();
            var state = new ReferenceArm.Motion(worker);
            var wrist = new Replay($"wrist at {fps} fps");
            var elbow = new Replay($"elbow at {fps} fps", 2, .5f);
            var shoulder = new Replay($"shoulder at {fps} fps", 2, .5f);
            for(var i = 0; i < 2 * fps; i++) {
                var t = (float)i / fps;
                var grip = HandPlace.Shoulder + (t < .25f ? new Vector3(.13f, -.32f, .19f)
                    : t < 1 ? new Vector3(.16f, .37f, .18f) : new Vector3(.18f, -.22f, -.23f));
                grip.X += .03f * MathF.Sin(5 * t);
                var goal = new ArmGuideGoal(grip, Vector3.UnitZ, -Vector3.UnitX);
                before.Step(grip, goal.Fingers, goal.Palm, 1f / fps);
                // Deliver on this frame to compare the sums independently of scheduling.
                state.Ask(goal);
                worker.Batch();
                var fit = state.Advance(goal, 1f / fps);
                Require(fit.Found, $"no step at {fps} fps, frame {i}");
                var a = HandPlace.Pose(before.Now);
                var b = Arm.Pose(state.Now);
                static Quaternion Turn(Vector3 f, Vector3 n) => MotionMath.FrameTurn(Vector3.UnitZ, Vector3.UnitY, f, n);
                static int Phase(bool moving, bool settled) => moving ? 1 : settled ? 2 : 0;
                wrist.Frame(new(a.Wrist, Turn(a.Fingers, a.Palm), Vector3.Distance(a.Grip, grip), HandPlace.Uneasy(before.Now).Deep, Phase(before.Over, before.Settled)),
                    new(b.Wrist, Turn(b.Fingers, b.Palm), fit.Miss, fit.Depth, Phase(state.Moving, state.Settled)));
                elbow.Frame(new(a.Elbow, Turn(a.Wrist - a.Elbow, a.Elbow - a.Shoulder)), new(b.Elbow, Turn(b.Wrist - b.Elbow, b.Elbow - b.Shoulder)));
                shoulder.Frame(new(a.Shoulder, Turn(a.Elbow - a.Shoulder, a.Wrist - a.Elbow)), new(b.Shoulder, Turn(b.Elbow - b.Shoulder, b.Wrist - b.Elbow)));
            }
            Require(before.Overs > 0, "the jump must make the old arm plan a crossing");
            wrist.Check();
            elbow.Check();
            shoulder.Check();
        }
    }

    [Fixture]
    private static void LateAnswers() {
        var worker = new ReferenceArm.Worker();
        var low = new ArmGuideGoal(HandPlace.Shoulder + new Vector3(.13f, -.32f, .19f), Vector3.UnitZ, -Vector3.UnitX);
        var high = low with { Grip = low.Grip + .69f * Vector3.UnitY };
        foreach(var fps in Rates) {
            var a = new ReferenceArm.Motion(worker);
            var b = new ReferenceArm.Motion(worker);
            var dt = 1f / fps;
            Require(a.Step(low, dt).Found && b.Step(high, dt).Found && !a.Settled && !b.Settled, "cold arms need guidance");
            var first = a.Now.ToArray();
            a.Reset();
            b.Step(low, dt);
            worker.Batch();
            // Same grip after a reset, and a jump that came back before its answer arrived.
            a.Step(low, dt);
            b.Step(high, dt);
            Require(a.Sheet == -1 && b.Sheet == -1 && a.Now.SequenceEqual(first), "an obsolete answer was used");
            worker.Batch();
            a.Step(low, dt);
            Require(a.Sheet >= 0, "the replacement was never accepted");
            b.From(HandPlaceArm.By[0]);
            b.Step(high, dt);
            Require(b.Sheet == -1, "an old answer survived a new starting arm");
            worker.Batch();
        }
    }

    [Fixture]
    private static void Delayed() {
        var worker = new ReferenceArm.Worker();
        var start = HandPlaceArm.By[0];
        var pose = HandPlace.Pose(start);
        var goal = new ArmGuideGoal(pose.Grip, pose.Fingers, pose.Palm);
        foreach(var fps in Rates) {
            var arm = new ReferenceArm.Motion(worker);
            arm.From(start);
            var dt = 1f / fps;
            for(var i = 0; i < 4; i++) {
                var fit = arm.Step(goal, dt);
                var now = Arm.Pose(arm.Now);
                Require(fit.Found && arm.Sheet == -1 && !arm.Settled && Vector3.Distance(now.Wrist, pose.Wrist) < .001f &&
                    Vector3.Distance(now.Elbow, pose.Elbow) < .002f && fit.Depth <= HandPlace.Uneasy(start).Deep + .0005f, "drift while waiting");
            }
            worker.Batch();
            Require(arm.Step(goal, dt).Found && arm.Sheet >= 0, $"answer after four frames at {fps} fps");
            worker.Batch();
        }
    }

    [Fixture]
    private static void WakeAndStop() {
        var worker = new ReferenceArm.Worker();
        using var stop = new CancellationTokenSource();
        var running = Task.Run(() => worker.Run(stop.Token, null));
        try {
            var job = new ReferenceArm.Search();
            foreach(var by in HandPlaceArm.By) {
                var p = HandPlace.Pose(by);
                job.Set(1, new(p.Grip, p.Fingers, p.Palm), by);
                worker.Post(job);
                Require(SpinWait.SpinUntil(() => job.Ready, 5000) && job.Sheet >= 0, "the worker missed a hand");
            }
        } finally {
            stop.Cancel();
            Require(running.Wait(5000), "the idle worker didn't stop");
        }
    }

    [Fixture]
    private static void Publication() {
        var worker = new ReferenceArm.Worker();
        var a = new ReferenceArm.Motion(worker);
        var b = new ReferenceArm.Motion(worker);
        var goal = new ArmGuideGoal(HandPlace.Shoulder + new Vector3(.13f, -.32f, .19f), Vector3.UnitZ, -Vector3.UnitX);
        for(var i = 0; i < 10; i++) {
            var to = goal with { Grip = goal.Grip + (i % 4 < 2 ? .01f : -.01f) * Vector3.UnitY };
            var start = GC.GetAllocatedBytesForCurrentThread();
            var first = a.Step(goal, .016f);
            var second = b.Step(to, .016f);
            worker.Batch();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Require(first.Found && second.Found && (i < 2 || bytes == 0), $"two arms, frame {i}, {bytes} bytes");
        }
        Require(a.Sheet >= 0 && b.Sheet >= 0, "a hand was lost in the batch");
    }
}
