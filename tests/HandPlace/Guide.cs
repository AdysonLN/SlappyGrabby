using System;
using System.Linq;
using System.Numerics;
using Ape;
using Ape.Posing;
using GrabbySlappy.Tests;
using static GrabbySlappy.Tests.Replay;

namespace GrabbySlappy;

internal static partial class HandPlace {
    // The old clearance loop stopped before the two shoulders.
    internal static ArmGuide MakeGuide() {
        var (rows, valid) = Tables.Value;
        var blocks = Blocks.Take(ArmBlocks).ToArray();
        return new ArmGuide(new(Waist, Collar, Shoulder, Upper, Fore, new(GripAlong, GripOut)),
            First, new(Cell), CountX, CountY, CountZ, rows.SelectMany(r => r).ToArray(),
            valid.SelectMany(r => r).Select(b => (byte)(b ? 1 : 0)).ToArray(), HandPlaceArm.By.SelectMany(r => r).ToArray(),
            blocks.Select(b => new Sweep(b.A, b.B, b.R, b.R2)).ToArray(), blocks.Select(b => (byte)(b.Chest ? 1 : 0)).ToArray(),
            WayAt.Select((angle, i) => new Vector3(angle, MostUp[i], EasyUp[i])).ToArray());
    }
}

internal static class Guide {
    private static readonly ArmGuide Arm = HandPlace.MakeGuide();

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
            var goal = new ArmGuideGoal(p.Grip, p.Fingers, p.Palm);
            var cost = before.Try(p.Grip, p.Fingers, p.Palm);
            var bounded = before.Try(p.Grip, p.Fingers, p.Palm, cost * .1f);
            Require(MathF.Abs(Arm.Estimate(goal, -1) - cost) < .02f && MathF.Abs(Arm.Estimate(goal, -1, cost * .1f) - bounded) < .02f,
                $"estimate and cutoff at {p.Grip}");
        }
    }

    [Fixture]
    private static void Crossing() {
        foreach(var fps in Rates) {
            var before = new HandPlaceArm();
            var state = new ArmGuideState();
            var candidate = new float[ArmGuide.Joints];
            var via = new float[ArmGuide.Joints];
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
                Require(Arm.Aim(goal, state, candidate).Found, $"no candidate at {fps} fps, frame {i}");
                var curved = Arm.Plan(state.Now, candidate, via, out _);
                var fit = Arm.Step(goal, state, 1f / fps, candidate, curved ? via : [], candidate);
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
}
