using System;
using System.Numerics;
using Ape.Posing;
using static GrabbySlappy.Tests.Replay;

namespace GrabbySlappy.Tests;

internal static class CommonArm {
    private static readonly Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;

    private static T Read<T>(object on, string name) => (T)Headless.Field(on.GetType(), name)!.GetValue(on)!;

    [Fixture]
    private static void SavedEdits() {
        var h = Headless.Start();
        var read = Headless.Kind("SignText")!.GetMethod("SignEditRead", Headless.Any)!;
        object Saved(params float[] values) => read.Invoke(null, [values])!;
        static float Wrap(float a) => a - MathF.Tau * MathF.Round(a / MathF.Tau);
        var wrist = .8f * Z;
        var plain = Saved(0, 0, 0, 0, 0, 0, 1);
        var turned = Quaternion.CreateFromAxisAngle(Y, .24f);
        var first = Saved(0, 0, .35f, 0, 0, 0, 1, .2f, 0, 0, 3.1f);
        var other = Saved(.02f, 0, .32f, 0, turned.Y, 0, turned.W, 0, 0, 0, -3.1f);
        foreach(var fps in Rates) {
            var hand = Headless.New("PlacedHand");
            var dt = 1f / fps;
            h["lastDt"] = dt;
            h["renderFrame"] = 100;
            h.Call("placedHands.EaseEdit", hand, first, wrist);
            h.Call("placedHands.EaseShare", hand, 1f, true);
            var body = dt / .35f;
            Require(MathF.Abs(Read<float>(hand, "Body") - body) < 1e-6f, "the body starts to follow");
            h["renderFrame"] = 101;
            h.Call("placedHands.EaseEdit", hand, other, wrist);
            var shown = Read<object>(hand, "Shown");
            var goal = Vector3.Normalize(wrist + new Vector3(.02f, 0, .32f)) * (.97f + .08f * body) - wrist;
            var k = 1 - MathF.Exp(-dt * 30);
            Require(Vector3.Distance(Read<Vector3>(shown, "Move"), Vector3.Lerp(.17f * Z, goal, k)) < 1e-6f &&
                Degrees(Read<Quaternion>(shown, "Turn"), Quaternion.Slerp(Quaternion.Identity, turned, k)) < .001f &&
                Vector3.Distance(Read<Vector3>(shown, "Elbow"), .2f * (1 - k) * X) < 1e-6f &&
                MathF.Abs(Read<float>(shown, "Swing") - Wrap(3.1f + Wrap(-6.2f) * k)) < 1e-6f, $"saved elbow and swing at {fps} fps");

            var half = Saved(.11f, 0, 0, 0, 0, 0, 1, .2f, 0, 0);
            var share = (float)h.Call("placedHands.MovedShare", half, plain)!;
            h.Call("placedHands.EaseShare", hand, share, false);
            Require(MathF.Abs(share - .5f) < 1e-6f && MathF.Abs(Read<float>(hand, "Share") - (1 - dt / .25f)) < 1e-6f &&
                Read<float>(hand, "Body") == 0, "the body lets go while the arm eases back");
        }

        foreach(var move in new[] { .173f, .175f }) {
            var hand = Headless.New("PlacedHand");
            h.Call("placedHands.EaseEdit", hand, Saved(0, 0, move, 0, 0, 0, 1), wrist);
            var taken = (Vector3)hand.GetType().GetMethod("Taken")!.Invoke(hand, [move * Z])!;
            Require(Vector3.Distance(taken, (move < .174f ? move : .17f) * Z) < 1e-6f, $"edit {move} at the .004 limit");
        }
    }

    [Fixture]
    private static void RiseAndReverse() {
        static float Smooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * x * (10 - 15 * x + 6 * x * x); }
        foreach(var fps in Rates) {
            float at = 0, speed = 0, now = 0, velocity = 0, dt = 1f / fps;
            for(var i = 0; i < 2 * fps; i++) {
                var up = i < fps / 3 || i >= fps / 2 && i < fps;
                var takes = up ? .54f : .30f;
                speed += ((up ? 1 : -1) / takes - speed) * (1 - MathF.Exp(-dt * 11));
                at += speed * dt;
                if(at is <= 0 or >= 1) (at, speed) = (Math.Clamp(at, 0, 1), 0);
                var weights = new Vector4(Smooth(at / .94f), Smooth((at - .03f) / .94f), Smooth((at - .12f) / .88f), Smooth((at - .08f) / .90f));
                now = MotionMath.Rise(now, ref velocity, up ? 1 : 0, takes, dt);
                Require(MathF.Abs(at - now) < 1e-6f && Vector4.Distance(weights, MotionMath.RiseWeights(now)) < 1e-5f, $"rise at {fps} fps, frame {i}");
            }
        }
    }

    [Fixture]
    private static void Rider() {
        var turn = Quaternion.CreateFromAxisAngle(Z, 1.1f);
        MotionTransform[] start = [MotionTransform.Identity, new(.2f * X, Quaternion.Identity, Vector3.One), MotionTransform.Identity];
        MotionTransform[] goal = [new(Y, turn, new(2)), new(Y + Vector3.Transform(.25f * X, turn), turn, new(2)),
            new(Y + Vector3.Transform(.25f * X + .08f * Z, turn), turn, new(3))];
        var result = new MotionTransform[3];
        MotionMath.BlendBranch([-1, 0, 1], [0, 1, 2], start, goal, [1, 1, 0], [.5f, .2f, .1f], result);
        var parent = Quaternion.Slerp(Quaternion.Identity, turn, .5f);
        var wrist = .5f * Y + Vector3.Transform(Vector3.Lerp(.2f * X, .25f * X, .2f), parent);
        Require(Vector3.Distance(result[1].Position, wrist) < 1e-6f &&
            Vector3.Distance(result[2].Position, wrist + Vector3.Transform(.08f * Z, parent)) < 1e-6f &&
            Degrees(result[2].Rotation, parent) < .001f && Vector3.Distance(result[2].Scale, new(1.2f)) < 1e-6f,
            "an untouched child rides the blended wrist without a second stretch");
    }

    [Fixture]
    private static void CollarAndElbow() {
        static float Smooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
        foreach(var side in new[] { -1f, 1f }) {
            foreach(var lead in new[] { 0f, 6f }) {
                var lift = 31 * Smooth((.15f + .20f) / 1.08f);
                var reach = lead + 10 * Smooth((.7f - .25f) / .64f);
                var turn = Quaternion.CreateFromAxisAngle(Y, -side * reach * MathF.PI / 180) * Quaternion.CreateFromAxisAngle(Z, side * lift * MathF.PI / 180);
                Require(Degrees(turn, ArmPlacer.Collar(side * X, .15f, .7f, 31, 10, lead)) < .001f, "the collar in the chest frame");
            }
            var pole = ArmPlacer.BetweenPoles(side * X + Z, -side * X + Z, Z, .5f);
            Require(Vector3.Distance(pole, side * Y) < 1e-6f, "opposite elbows swing around the reach");
        }
    }

    [Fixture]
    private static void Limits() {
        (string Bone, JointLimit Range)[] measured = [
            ("j_sako_l", new(new(-4.7f, 8.3f), new(-32.3f, 26f), new(-10.8f, 47.2f))),
            ("j_sako_r", new(new(-9.8f, 10.3f), new(-35.4f, 28.8f), new(-21.2f, 44.4f))),
            ("j_ude_a_l", new(new(-123.1f, 96.7f), new(-85.1f, 55.4f), new(-116.9f, 67.2f))),
            ("j_ude_a_r", new(new(-107.8f, 135.2f), new(-70.1f, 85.8f), new(-104.6f, 68.9f)))
        ];
        var rest = Quaternion.CreateFromAxisAngle(Y, -.32f);
        foreach(var (bone, range) in measured) {
            Require(JointLimits.Measured(bone) == range, bone);
            foreach(var room in new[] { 5f, 15f }) {
                var edge = range.Twist.Hi + room;
                var inside = JointLimits.FromAngles(rest, edge * X);
                var outside = JointLimits.FromAngles(rest, (edge + 4) * X);
                Require(!JointLimits.ClampLocal(rest, inside, range, room, out _) &&
                    JointLimits.ClampLocal(rest, outside, range, room, out var kept) && Degrees(kept, inside) < .001f, $"{bone} with {room} degrees of room");
            }
        }
        foreach(var (upper, fore, share) in new[] { (.2492f, .2112f, .995f), (.25f, .25f, .1f), (2f, .02f, 1f) }) {
            var inside = MathF.PI - 148f * MathF.PI / 180;
            var fold = MathF.Sqrt(upper * upper + fore * fore - 2 * upper * fore * MathF.Cos(inside));
            var most = (upper + fore) * share;
            var least = MathF.Min(most, MathF.Max(fold, MathF.Abs(upper - fore) + .001f));
            Require(JointLimits.ArmRange(upper, fore, share, 148, out var near, out var far) &&
                MathF.Abs(near - least) < 1e-6f && far == most, $"fold of {upper} and {fore}");
        }
        Require(!JointLimits.ArmRange(.25f, 20, .995f, 148, out _, out _), "impossible lengths during redraw");
    }
}
