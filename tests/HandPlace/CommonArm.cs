using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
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
            var rise = Headless.New("ArmRise");
            var step = rise.GetType().GetMethod("Step")!.CreateDelegate<Action<float, bool, float>>(rise);
            var clock = rise.GetType().GetProperty("At")!.GetMethod!.CreateDelegate<Func<float>>(rise);
            var share = rise.GetType().GetProperty("Share")!.GetMethod!.CreateDelegate<Func<float>>(rise);
            float at = 0, speed = 0, dt = 1f / fps;
            for(var i = 0; i < 2 * fps; i++) {
                var up = i < fps / 3 || i >= fps / 2 && i < fps;
                var takes = up ? .54f : .30f;
                speed += ((up ? 1 : -1) / takes - speed) * (1 - MathF.Exp(-dt * 11));
                at += speed * dt;
                if(at is <= 0 or >= 1) (at, speed) = (Math.Clamp(at, 0, 1), 0);
                var weights = new Vector4(Smooth(at / .94f), Smooth((at - .03f) / .94f), Smooth((at - .12f) / .88f), Smooth((at - .08f) / .90f));
                step(dt, up, takes);
                Require(MathF.Abs(at - clock()) < 1e-6f && MathF.Abs(Smooth(at) - share()) < 1e-6f &&
                    Vector4.Distance(weights, MotionMath.RiseWeights(clock())) < 1e-5f, $"rise at {fps} fps, frame {i}");
            }
        }
    }

    [Fixture]
    private static unsafe void Rider() {
        static hkQsTransformf Bone(Vector3 at, Quaternion q, float scale) {
            hkQsTransformf b = default;
            b.Translation.X = at.X; b.Translation.Y = at.Y; b.Translation.Z = at.Z;
            b.Rotation.X = q.X; b.Rotation.Y = q.Y; b.Rotation.Z = q.Z; b.Rotation.W = q.W;
            b.Scale.X = b.Scale.Y = b.Scale.Z = scale;
            return b;
        }
        static Vector3 Position(hkQsTransformf b) => new(b.Translation.X, b.Translation.Y, b.Translation.Z);
        var rig = new PoseRig("arm", [new("chest", -1, default), new("collar", 0, default), new("upper", 1, default),
            new("fore", 2, default), new("hand", 3, default), new("finger", 4, default)]);
        var blend = Headless.New("Rig+ArmBlend", ("rig", rig));
        var apply = blend.GetType().GetMethod("Apply")!.MakeGenericMethod(typeof(Quaternion));
        hkaSkeleton skeleton = default;
        hkaPose pose = default;
        hkQsTransformf* bones = stackalloc hkQsTransformf[6];
        pose.Skeleton = &skeleton;
        pose.ModelPose.Data = bones;
        skeleton.Bones.Length = pose.ModelPose.Length = pose.LocalPose.Length = 6;
        var view = Headless.View(Pointer.Box(&pose, typeof(hkaPose*)), copy: true);
        int[] tree = [1, 2, 3, 4, 5];
        var starts = new Dictionary<int, hkQsTransformf>();
        foreach(var i in tree) starts[i] = Bone(i == 3 ? .2f * X : i == 4 ? .4f * X : default, Quaternion.Identity, 1);
        HashSet<int> touched = [1, 2, 3, 4];
        var turn = Quaternion.CreateFromAxisAngle(Z, 1.1f);
        var steady = Quaternion.CreateFromAxisAngle(X, .7f);
        Func<Quaternion, int, Quaternion, Quaternion> adjust = (q, joint, local) => joint == 2 ? q : local;
        var weights = new Vector4(.5f, .2f, .3f, .1f);
        var parent = Quaternion.Slerp(Quaternion.Identity, turn, .5f);
        var wrist = .5f * Y + Vector3.Transform(Vector3.Lerp(.2f * X, .25f * X, .2f) + Vector3.Lerp(.2f * X, .25f * X, .3f), parent);
        foreach(var smooth in new[] { false, true }) {
            bones[1] = bones[2] = Bone(Y, turn, 2);
            bones[3] = Bone(Y + Vector3.Transform(.25f * X, turn), turn, 2);
            bones[4] = Bone(Y + Vector3.Transform(.5f * X, turn), turn, 2);
            bones[5] = Bone(Y + Vector3.Transform(.5f * X + .08f * Z, turn), turn, 3);
            apply.Invoke(blend, [view, tree, starts, touched, weights, 2, 3, 4, steady, smooth ? adjust : null]);
            var hand = smooth ? parent * steady : parent;
            var q = bones[5].Rotation;
            Require(Vector3.Distance(Position(bones[4]), wrist) < 1e-6f &&
                Vector3.Distance(Position(bones[5]), wrist + Vector3.Transform(.08f * Z, hand)) < 1e-6f &&
                Degrees(new(q.X, q.Y, q.Z, q.W), hand) < .001f && MathF.Abs(bones[5].Scale.X - 1.2f) < 1e-6f,
                "an untouched child rides the blended wrist without a second stretch");
        }
        bones[1] = Bone(X, turn, 1);
        bones[5].Rotation = default;
        apply.Invoke(blend, [view, tree, starts, touched, weights, 2, 3, 4, steady, null]);
        Require(Position(bones[1]) == X, "a bad last bone leaves the whole arm alone");
    }

    [Fixture]
    private static void DirectionEdges() {
        var math = Headless.Kind("PlainMath")!;
        var fromTo = math.GetMethod("FromTo", Headless.Any)!.CreateDelegate<Func<Vector3, Vector3, Quaternion>>();
        var frame = math.GetMethod("TurnFrame", Headless.Any)!.CreateDelegate<Func<Vector3, Vector3, Vector3, Vector3, Quaternion>>();
        var toward = math.GetMethod("TurnToward", Headless.Any, [typeof(Vector3), typeof(Vector3), typeof(float), typeof(Vector3)])!
            .CreateDelegate<Func<Vector3, Vector3, float, Vector3, Vector3>>();
        var arc = math.GetMethod("Slerp", Headless.Any)!.CreateDelegate<Func<Vector3, Vector3, float, Vector3, Vector3>>();
        var scale = math.GetMethod("ScaleTurn", Headless.Any)!.CreateDelegate<Func<Quaternion, float, Quaternion>>();
        Require(fromTo(Y, Y + .003f * Z) == Quaternion.Identity && fromTo(Y, Y + .006f * Z) != Quaternion.Identity,
            "small turns stop at the old cutoff");
        Require(fromTo(Y, -Y + .003f * Z).Z < -.999f && fromTo(Y, -Y + .006f * Z).X > .999f,
            "only a half turn takes the fixed axis");
        Require(Degrees(frame(X, 1e-6f * Z, Y, X), frame(X, Z, Y, X)) < .001f, "a short palm normal keeps its direction");
        Require(scale(Quaternion.CreateFromAxisAngle(X, 1e-6f), 3) == Quaternion.Identity, "a tiny turn stays still");
        Require(toward(2 * X, -3 * X, .25f, X) == -X, "a hand with no turn axis goes straight to the target");
        Require(Vector3.Distance(arc(X, -X, .75f, X), Vector3.Normalize(-X - Z)) < 1e-6f, "a half turn keeps the chosen side");
        var end = Vector3.Normalize(X + .0008f * Y);
        Require(Vector3.Distance(arc(X, end, .5f, Z), Vector3.Normalize(X + end)) < 1e-6f, "a small arc still has a midpoint");
        var old = Vector3.Transform(X, Quaternion.CreateFromAxisAngle(-Y, MathF.Acos(-end.X)));
        Require(Vector3.Distance(arc(X, -end, 1, Z), old) < 1e-6f, "a near half turn finishes in the chosen plane");
    }

    [Fixture]
    private static void PalmAndElbow() {
        var offset = Headless.Kind("Arms")!.GetMethod("ElbowOffset", Headless.Any)!.CreateDelegate<Func<Vector3, Vector3, Vector3, Vector3, Vector3>>();
        var shoulder = new Vector3(.3f, 1.2f, -.1f);
        var upper = new Vector3(.15f, -.18f, .05f);
        foreach(var folded in new[] { Z, -Y }) {
            foreach(var reach in new[] { .25f * X + .2f * Z, Vector3.Zero }) {
                var axis = reach.LengthSquared() > 1e-10f ? Vector3.Normalize(reach) : folded;
                var old = upper - axis * Vector3.Dot(upper, axis);
                Require(Vector3.Distance(old, offset(shoulder, shoulder + upper, shoulder + reach, folded)) < 1e-6f, "elbow off the reach line");
            }
        }
        foreach(var side in new[] { MotionSide.Left, MotionSide.Right }) {
            var wrist = shoulder + .4f * Z;
            var palm = PalmRest.From(side, wrist, wrist + .1f * Z, wrist + .03f * X, wrist - .03f * X);
            Require(Vector3.Distance(palm.Normal, side == MotionSide.Left ? Y : -Y) < 1e-6f && Vector3.Distance(palm.Along, .1f * Z) < 1e-6f &&
                Vector3.Distance(palm.Centre, wrist + .06f * Z) < 1e-6f, "palm side, length and contact point");
        }
    }

    [Fixture]
    private static void CollarAndElbow() {
        static float Smooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
        var shoulder = Headless.Kind("SignTables")!.GetMethod("SignShoulder", Headless.Any)!.CreateDelegate<Func<float, float, float, bool, Quaternion>>();
        foreach(var side in new[] { -1f, 1f }) {
            foreach(var lead in new[] { 0f, 6f }) {
                var lift = 31 * Smooth((.15f + .20f) / 1.08f);
                var reach = lead + 10 * Smooth((.7f - .25f) / .64f);
                var turn = Quaternion.CreateFromAxisAngle(Y, -side * reach * MathF.PI / 180) * Quaternion.CreateFromAxisAngle(Z, side * lift * MathF.PI / 180);
                Require(Degrees(turn, shoulder(.15f, .7f, side, lead != 0)) < .001f, "the collar in the chest frame");
            }
            var pole = ArmPlacer.BetweenPoles(side * X + Z, -side * X + Z, Z, .5f);
            Require(Vector3.Distance(pole, side * Y) < 1e-6f, "opposite elbows swing around the reach");
        }
    }

    [Fixture]
    private static unsafe void LimitWrites() {
        short* parents = stackalloc short[] { -1, 0, 1, 0, 2, 3 };
        hkQsTransformf* bones = stackalloc hkQsTransformf[6];
        hkaSkeleton skeleton = default;
        hkaPose pose = default;
        skeleton.ParentIndices.Data = parents;
        pose.Skeleton = &skeleton;
        pose.ModelPose.Data = bones;
        skeleton.ParentIndices.Length = skeleton.Bones.Length = pose.ModelPose.Length = pose.LocalPose.Length = 6;
        var view = Headless.View(Pointer.Box(&pose, typeof(hkaPose*)), copy: true);
        hkQsTransformf before = default;
        before.Translation.X = before.Rotation.W = before.Scale.X = before.Scale.Y = before.Scale.Z = 1;
        new Span<hkQsTransformf>(bones, 6).Fill(before);
        bones[1].Translation.X = 0;
        var hand = Headless.New("Body");
        var other = Headless.New("Body");
        var held = Read<System.Collections.IDictionary>(hand, "Last");
        var posed = Read<System.Collections.IDictionary>(other, "Last");
        held[2] = posed[4] = Headless.New("Written", ("Valid", true), ("Result", before));
        held[4] = Headless.New("Written", ("Valid", true));
        var by = Quaternion.CreateFromAxisAngle(Z, MathF.PI / 2);
        Headless.PluginType.GetMethod("TurnLimitedArm", Headless.Any)!.Invoke(null, [view, 1, Vector3.Zero, by, hand, other]);
        Require(MathF.Abs(bones[1].Rotation.Z - by.Z) < 1e-6f && MathF.Abs(bones[4].Translation.Y - 1) < 1e-6f &&
            bones[3].Translation.X == 1 && bones[5].Translation.X == 1,
            "only descendants follow the collar");
        Require(Read<hkQsTransformf>(held[2]!, "Result").Translation.Y == bones[2].Translation.Y &&
            Read<hkQsTransformf>(posed[4]!, "Result").Translation.Y == bones[4].Translation.Y &&
            Read<hkQsTransformf>(held[4]!, "Result").Rotation.W == 0, "only matching writes follow the corrected arm");
    }

    [Fixture]
    private static void Limits() {
        (string Bone, JointLimit Range)[] measured = [
            ("j_sako_l", new(new(-4.7f, 8.3f), new(-32.3f, 26f), new(-10.8f, 47.2f))),
            ("j_sako_r", new(new(-9.8f, 10.3f), new(-35.4f, 28.8f), new(-21.2f, 44.4f))),
            ("j_ude_a_l", new(new(-123.1f, 96.7f), new(-85.1f, 55.4f), new(-116.9f, 67.2f))),
            ("j_ude_a_r", new(new(-107.8f, 135.2f), new(-70.1f, 85.8f), new(-104.6f, 68.9f)))
        ];
        var shoulder = Headless.PluginType.GetMethod("ShoulderLimit", Headless.Any)!.CreateDelegate<Func<int, JointLimit>>();
        Require(shoulder(0) == measured[2].Range && shoulder(1) == measured[3].Range, "hand release uses each shoulder's own limits");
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
