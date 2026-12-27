using System;
using System.Numerics;
using Ape.Posing;
using static GrabbySlappy.Tests.Replay;

namespace GrabbySlappy.Tests;

// The other arm coming to meet a hand on it (ArmMeet): the sums it had before APE took them, against APE's, on a body that moves.
internal static class SpareArm {
    private static readonly Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;
    private static Vector3 SafeNormal(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;
    private static float SmoothStep(float x) => x * x * (3 - 2 * x);
    private static float Ramp(float x, float from, float to) => SmoothStep(Math.Clamp((x - from) / (to - from), 0, 1));

    /// <summary>How that arm comes for each point along it, all round.</summary>
    [Fixture]
    private static void HowTheOtherArmComes() {
        var pose = new ArmPresentation(new(45, 20, 0), new(45, 60, 30), new(.1f, .4f), new(0, .5f), new(1, 1.2f));
        foreach(var size in new[] { 1f, .55f }) foreach(var side in new[] { 0, 1 }) {
            var body = new MadeBody(size);
            var s = "lr"[side];
            var (shoulder, elbow, wrist) = (body.At($"j_ude_a_{s}"), body.At($"j_ude_b_{s}"), body.At($"j_te_{s}"));
            for(var along = -.1f; along < 2.1f; along += .05f) for(var round = 0; round < 24; round++) {
                var at = along < 1 ? Vector3.Lerp(shoulder, elbow, along) : Vector3.Lerp(elbow, wrist, along - 1);
                var normal = Vector3.Transform(Y, Quaternion.CreateFromAxisAngle(Vector3.Normalize(wrist - shoulder), round * MathF.Tau / 24));
                Vector3 upper = elbow - shoulder, fore = wrist - elbow;
                static float Share(Vector3 from, Vector3 way) => Math.Clamp(Vector3.Dot(from, way) / MathF.Max(way.LengthSquared(), 1e-6f), 0, 1);
                var outside = SafeNormal(Vector3.Cross(Z, upper) * (side == 0 ? 1 : -1), Y);
                var front = SafeNormal(Z - upper * (upper.Z / MathF.Max(upper.LengthSquared(), 1e-6f)), Z);
                var far = Share(at - shoulder, upper) + Share(at - elbow, fore);
                var facing = Vector3.Dot(normal, front + outside) / MathF.Sqrt(2);
                var to = Vector3.Lerp(new Vector3(45, 20, 0) * (Ramp(far, .1f, .4f) * Ramp(facing, 0, .5f)), new(45, 60, 30), Ramp(far, 1, 1.2f));
                var now = ArmPlacer.Presentation(shoulder, elbow, wrist, at, normal, side == 0 ? MotionSide.Left : MotionSide.Right, pose);
                // (whole degrees: one that's just at a half may go either way)
                Require(Vector3.Distance(now, to) < .87f && MathF.Abs(now.X - to.X) < .501f && MathF.Abs(now.Y - to.Y) < .501f && MathF.Abs(now.Z - to.Z) < .501f, $"at {along} along, turned {round}, side {side}: {now} for {to}");
            }
        }
    }

    /// <summary>The arm set out for a hand, sent on to another spot, waited for, taken along by the hand on it and let back, as it swings:
    /// where the hand is worked out with it, and where it's drawn.</summary>
    [Fixture]
    private static void TheOtherArmOnItsWay() {
        foreach(var size in new[] { 1f, .55f }) foreach(var side in new[] { 0, 1 }) foreach(var fps in Rates) {
            var body = new MadeBody(size);
            var arm = ArmBones.For(body.Rig, side == 0 ? PinChains.HandL : PinChains.HandR)!;
            var s = "lr"[side];
            var bones = new[] { $"j_ude_a_{s}", $"j_ude_b_{s}", $"j_te_{s}" };
            var worked = Array.ConvertAll(bones, bone => new Replay($"{bone} as worked with, size {size}, {fps} fps", 2, .5f));
            var drawn = Array.ConvertAll(bones, bone => new Replay($"{bone} as drawn, size {size}, {fps} fps", 2, .5f));
            Vector3 turn = default, shown = default, speed = default;
            var there = false;
            var history = new ArmPresentHistory();
            var moves = new ReachMove[6];
            var most = 0f;
            for(var i = 0; i < 5 * fps; i++) {
                var (t, dt) = (i / (float)fps, 1f / fps);
                body.Move(t);
                // (it hangs, but for the while its elbow's bent up, a hand on the hip)
                if(t is > 2.2f and < 2.8f) MadeBody.Turn(body.Rig, body.Model, arm.Fore, MadeBody.Degrees(X, -90 * MathF.Sin((t - 2.2f) / .6f * MathF.PI)));
                var goal = t < 1.5f ? new Vector3(45, 20, 0) : t < 3.6f ? new Vector3(40, 60, 30) : default;
                var coming = t is > .4f and < 3.6f;
                var anew = t < .4f || i == (int)(1.5f * fps);

                var start = ArmTurns.Of(arm, body.Model);
                var chest = MadeBody.Degrees(X, 8 * MathF.Sin(1.7f * t)) * MadeBody.Degrees(Y, 12 * MathF.Sin(1.1f * t));
                var (up, front, axis) = (Vector3.Transform(Y, chest), Vector3.Transform(Z, chest), Vector3.Transform(-X, chest));
                var upperWay = SafeNormal(start.Elbow - start.Shoulder, -up);
                var bent = MathF.Acos(Math.Clamp(Vector3.Dot(upperWay, SafeNormal(start.Wrist - start.Elbow, -up)), -1, 1)) * 180 / MathF.PI;
                var down = Vector3.Dot(upperWay, -up);
                var ahead = MathF.Atan2(Vector3.Dot(upperWay, front), down) * 180 / MathF.PI;
                var want = goal == default ? default : new Vector3(MathF.Max(0, goal.X - MathF.Max(0, ahead)), Math.Clamp(goal.Y - MathF.Max(0, bent - 30), 0, MathF.Max(0, 130 - bent)), goal.Z) *
                    (Ramp(down, .6f, .85f) * (1 - Ramp(bent, 60, 100)));
                if(anew) (turn, there) = (want, false);
                var fade = MathF.Exp(-10 * dt);
                if(!there) turn = want + (turn - want) * fade;
                var to = !coming ? default : there ? want : turn;
                var push = (speed + (shown - to) * 10) * dt;
                shown = to + (shown - to + push) * fade;
                speed = (speed - push * 10) * fade;
                there |= Vector3.Distance(shown, turn) < .2f;
                if(there) turn = shown;
                var room = MathF.Max(0, 130 - bent);
                (turn.Y, shown.Y) = (MathF.Min(turn.Y, room), MathF.Min(shown.Y, room));
                most = MathF.Max(most, shown.Length());

                if(anew) history = new() { Drawn = history.Drawn, Speed = history.Speed };
                Require(ArmPlacer.Present(start with { Chest = chest }, goal, history.There, coming, dt, ref history, moves.AsSpan(0, 3), moves.AsSpan(3), arm), "the other arm's read");
                Require(there == history.There, $"there at {t}: {there} before, {history.There}");
                foreach(var (replays, by, given) in new[] { (worked, turn, 0), (drawn, shown, 3) }) {
                    var (before, now) = ((MotionTransform[])body.Model.Clone(), (MotionTransform[])body.Model.Clone());
                    static Quaternion Round(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);
                    var upper = Round(axis, by.X);
                    var inward = Round(Vector3.Transform(upperWay, upper), side == 0 ? by.Z : -by.Z);
                    var fore = inward * Round(axis, by.Y) * upper;
                    MadeBody.Turn(body.Rig, before, arm.Upper, upper);
                    MadeBody.Turn(body.Rig, before, arm.Fore, Quaternion.Normalize(fore * Quaternion.Conjugate(upper)));
                    body.Put(now, moves.AsSpan(given, 3));
                    for(var b = 0; b < bones.Length; b++) replays[b].Frame(body.At(before, bones[b]), body.At(now, bones[b]));
                }
            }
            Require(most > 40, $"the arm came {most} degrees");
            foreach(var replay in worked) replay.Check();
            foreach(var replay in drawn) replay.Check();
        }
    }
}
