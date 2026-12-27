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
        foreach(var fps in Rates) {
            var before = new HandPlaceArm();
            var state = new ArmGuideDriver(Arm);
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
                var fit = state.Step(goal, 1f / fps);
                state.Request()?.Find();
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

    /// <summary>Hands about as they are by themselves, put up to 15 cm further on and eased there as an edit is. Where the arm is easy it's the old one
    /// to the frame. Where a search is handed out, the old arm a frame late is the measure.</summary>
    [Fixture]
    private static void Moves() {
        const int count = 150;
        var random = new Random(20);
        float In(float a, float b) => a + (float)random.NextDouble() * (b - a);
        Vector3 Way() { while(true) { var v = new Vector3(In(-1, 1), In(-1, 1), In(-1, 1)); if(v.Length() is > .1f and < 1) return Vector3.Normalize(v); } }
        ArmGuideGoal Hand() {
            while(true) {
                var at = HandPlace.Shoulder + Way() * In(.15f, .97f) * HandPlace.Arm;
                if(!HandPlace.Near(0, at) && !HandPlace.Near(1, at)) continue;
                var (f, n) = Arm.Natural(at, -1);
                var q = Quaternion.CreateFromAxisAngle(Way(), In(0, 10 * MathF.PI / 180)) * MotionMath.FrameTurn(Vector3.UnitZ, Vector3.UnitY, f, n);
                return new(at, Vector3.Transform(Vector3.UnitZ, q), Vector3.Transform(Vector3.UnitY, q));
            }
        }
        static Quaternion Turn(in ArmGuideGoal g) => MotionMath.FrameTurn(Vector3.UnitZ, Vector3.UnitY, g.Fingers, g.Palm);
        var moves = new (ArmGuideGoal From, ArmGuideGoal To)[count];
        for(var i = 0; i < count; i++) {
            var a = Hand();
            ArmGuideGoal b;
            do b = Hand(); while(Vector3.Distance(a.Grip, b.Grip) > .15f || Vector3.Dot(a.Fingers, b.Fingers) < .7f || Vector3.Dot(a.Palm, b.Palm) < .7f);
            moves[i] = (a, b);
        }
        foreach(var fps in Rates) {
            var dt = 1f / fps;
            var now = new float[count];
            var late = new float[count];
            var same = 0;
            var elsewhere = 0;
            Parallel.For(0, count, i => {
                var (from, to) = moves[i];
                ArmGuideGoal At(int frame) {
                    var u = 1 - MathF.Exp(-30 * dt * frame);
                    var q = Quaternion.Slerp(Turn(from), Turn(to), u);
                    return new(Vector3.Lerp(from.Grip, to.Grip, u), Vector3.Transform(Vector3.UnitZ, q), Vector3.Transform(Vector3.UnitY, q));
                }
                var old = new Before();
                var oldLate = new Before();
                var arm = new ArmGuideDriver(Arm);
                static float Apart(Before a, in ArmGuidePose b) => 1000 * Vector3.Distance(HandPlace.Pose(a.Now).Elbow, b.Elbow);
                var asked = false;
                for(var k = -3 * fps; k < 3 * fps / 2; k++) {
                    var goal = At(Math.Max(0, k));
                    Require(arm.Step(goal, dt).Found, $"hand {i} without an arm at {fps} fps, frame {k}");
                    var search = arm.Request();
                    old.Step(goal, dt);
                    oldLate.Step(At(Math.Max(0, k - 1)), dt);
                    if(k == -3 * fps) Require(Apart(old, Arm.Pose(arm.Now)) < .01f, $"the first frame of hand {i}");
                    var apart = Apart(old, Arm.Pose(arm.Now));
                    asked |= search != null;
                    Require(asked || apart < 2, $"hand {i} at {fps} fps, frame {k}, {apart:G4} mm off with nothing to wait for");
                    now[i] = MathF.Max(now[i], apart);
                    late[i] = MathF.Max(late[i], Apart(old, Arm.Pose(oldLate.Now)));
                    if(k == 3 * fps / 2 - 1 && apart > 2) Interlocked.Increment(ref elsewhere);
                    search?.Find();
                }
                if(!asked) Interlocked.Increment(ref same);
            });
            Array.Sort(now);
            Array.Sort(late);
            var result = $"{count} hands at {fps} fps, {same} without a search, elbow median {now[count / 2]:G3} mm, nine in ten {now[count * 9 / 10]:G3} " +
                $"(the old arm a frame late {late[count / 2]:G3} and {late[count * 9 / 10]:G3}), {elsewhere} in another arm at the end";
            Require(now[count / 2] < 2 && now[count * 9 / 10] <= late[count * 9 / 10] && elsewhere <= count / 30, result);
            Console.WriteLine($"    {result}");
        }
    }

    /// <summary>The old arm as a placed hand stepped it: left alone once it's there.</summary>
    private sealed class Before {
        private readonly HandPlaceArm arm = new();
        private ArmGuideGoal had;
        private bool solved;
        internal ReadOnlySpan<float> Now => arm.Now;
        internal void Step(in ArmGuideGoal g, float dt) {
            if(solved && arm.Settled && Vector3.DistanceSquared(g.Grip, had.Grip) < 2.5e-7f && Vector3.Dot(g.Fingers, had.Fingers) > .99999f && Vector3.Dot(g.Palm, had.Palm) > .99999f) return;
            arm.Step(g.Grip, g.Fingers, g.Palm, dt);
            (had, solved) = (g, true);
        }
    }

    [Fixture]
    private static void WakeAndStop() {
        var worker = new ReferenceArm.Worker();
        using var stop = new CancellationTokenSource();
        var running = Task.Run(() => worker.Run(stop.Token, null));
        try {
            var asked = 0;
            var p = HandPlace.Pose(HandPlaceArm.By[0]);
            for(var degrees = 0; degrees < 360; degrees += 10) {
                // (close before the throat, turned right round there)
                var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);
                var goal = new ArmGuideGoal(HandPlace.Shoulder + new Vector3(-.15f, .15f, .06f), Vector3.Transform(Vector3.UnitZ, q), Vector3.Transform(-Vector3.UnitX, q));
                var arm = new ArmGuideDriver(Arm);
                arm.Step(new(p.Grip, p.Fingers, p.Palm), .016f);
                arm.Step(goal, .016f);
                if(arm.Request() is not { } search) continue;
                asked++;
                worker.Post(search);
                // (it asks for another only once this one came back)
                Require(SpinWait.SpinUntil(() => {
                    arm.Step(goal, .016f);
                    if(arm.Request() is not { } next) return arm.Settled;
                    worker.Post(next);
                    return true;
                }, 5000), $"the worker missed a hand at {degrees} degrees");
            }
            Require(asked > 0, "no hand needed the worker");
        } finally {
            stop.Cancel();
            Require(running.Wait(5000), "the idle worker didn't stop");
        }
    }
}
