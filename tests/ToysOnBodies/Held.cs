using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy.Tests;

// The toys in the hands (source/ToyPosing.cs), frame by frame on a body that turns and swings its arms: held and put elsewhere, going in and out of a spot that
// moves, from one hand to the other, thick and thin, on short arms too. held.txt is what the build before APE had their sums (c95215f6) made of it, now and then.
//   dotnet run -- held <file> [dll]   every frame of it by that build, today's without one
internal static unsafe partial class Program {
    private sealed record Held(string Name, float Arm, Func<float, (int Side, (string, object?)[] Toy)[]> Toys);

    private const int Dildo = 0, Double = 1, Tentacle = 2, Flared = 3, Sleeve = 4, Wand = 5;
    private const float Seconds = 3;
    private static readonly string[] ArmBones = ["j_sako", "j_ude_a", "j_ude_b", "j_te", "j_oya_b", "j_hito_a", "j_hito_b", "j_naka_a", "j_naka_b", "j_kusu_b", "j_ko_a", "j_ko_b"];

    // (an elbow put by its own handle: without one the arm's looked for beside the frames, and is there when it is)
    private static object Edit(Vector3 move, float yaw, float pitch, float elbow = .3f) => Activator.CreateInstance(Headless.Kind("SignEditData")!, move, Quaternion.CreateFromYawPitchRoll(yaw, pitch, .3f * yaw), new Vector3(.3f, -.2f, elbow), 0f)!;

    private static (string, object?)[] A(int kind, object edit, params (string, object?)[] with) => [("Kind", kind), ("Edit", edit), .. with];

    /// <summary>Going in and out of a spot in front of them that moves about, a pair's way.</summary>
    private static (string, object?)[] Into(int kind, float t, params (string, object?)[] with) => A(kind, Edit(default, .2f, -.1f),
        [("Motion", true), ("Fixed", true), ("Speed", 80f), ("FixedAt", Stood + new Vector3(.1f + .05f * MathF.Sin(2 * t), 1.02f + .04f * MathF.Cos(3 * t), .42f)), ("FixedWay", Vector3.Normalize(new Vector3(.3f * MathF.Sin(t), .4f, 1))), .. with]);

    private static readonly Held[] held = [
        new("held and put about", 1, t => [
            (0, A(Dildo, Edit(new(.3f * MathF.Sin(3 * t), .4f * MathF.Sin(2 * t), .8f * MathF.Sin(t)), MathF.Sin(2 * t), .8f * MathF.Cos(3 * t)))),     // (out past the arm's reach too)
            (1, A(Wand, Edit(new(-.2f, .3f * MathF.Cos(2 * t), 0), .9f * MathF.Cos(t), .5f), ("Vibe", .5f)))]),
        new("in and out", 1, t => t < 2 ? [(0, Into(Dildo, t)), (1, Into(Flared, t + 1, ("Pattern", 2), ("Arch", 2f)))] : [(0, A(Dildo, Edit(default, .2f, -.1f))), (1, A(Flared, Edit(default, .2f, -.1f)))]),
        new("the other end", 1, t => [(1, Into(Double, t, ("End", -1), ("DepthMin", 0f), ("DepthMax", 1f)))]),
        new("from hand to hand", 1, t => [((int)(t / .9f) % 2, A((int)(t / .9f) == 2 ? Sleeve : Tentacle, Edit(default, 0, .2f)))]),
        new("thin to thick", 1, t => [(0, A(Flared, Edit(default, 0, 0), ("Width", .3f + .9f * t))), (1, A(Dildo, Edit(default, 0, 0), ("Width", 3 - .9f * t), ("Length", .5f + .8f * t)))]),
        new("short arms", .55f, t => [(0, Into(Tentacle, t, ("Arch", 2f))), (1, A(Double, Edit(new(0, .5f * MathF.Sin(3 * t), .6f), .5f, .2f)))]),
    ];

    /// <summary>What's asked for in turn, and every frame of it as posed: millimetres and turns, each arm bone's.</summary>
    private static IEnumerable<(string Name, int Fps, int Frame, float[] Numbers)> HeldFrames() {
        var posing = h.Get("toyPosing")!;
        var apply = posing.GetType().GetMethod("ApplyToybox", Headless.Any)!;
        var each = apply.GetParameters()[0].ParameterType.GetElementType()!;
        var nobody = Array.CreateInstance(apply.GetParameters()[1].ParameterType.GetElementType()!, 0);
        var clock = (Stopwatch)Headless.Kind("FrameTime")!.GetField("clock", Headless.Any)!.GetValue(null)!;
        var elapsed = typeof(Stopwatch).GetField("_elapsed", Headless.Any)!;
        var now = 5000d;
        var others = Of(posing, "others")!;
        others.GetType().GetProperty("RpClock", Headless.Any)!.SetValue(others, (Func<double>)(() => now));
        clock.Stop();
        Headless.Answer("IPluginLog.Warning", args => args[0] is string said && said.StartsWith("[toybox]") ? throw new InvalidDataException(said) : null);
        foreach(var one in held) foreach(var fps in new[] { 30, 60, 144 }) {
            var who = Headless.Someone("Testa Probe", 0, Stood);
            Headless.Around(who);
            Drawn(who.Address, one.Arm);
            now = Math.Ceiling(now) + 10;
            for(var i = 0; i < Seconds * fps; i++) {
                var t = (float)i / fps;
                now += 1d / fps;
                elapsed.SetValue(clock, (long)(now * Stopwatch.Frequency));
                NextFrame();
                h["lastDt"] = h["lastDtReal"] = 1f / fps;
                ((IDictionary)h.Get("handsPosedNow")!).Clear();   // (as the hands' step begins)
                Shorten(one.Arm, rest: false);
                Swing(t);
                var toys = one.Toys(t).Select(x => Activator.CreateInstance(each, who.Address, false, Headless.New("ToyHeld", [("Side", x.Side), .. x.Toy]))).ToArray();
                var list = Array.CreateInstance(each, toys.Length);
                for(var k = 0; k < toys.Length; k++) list.SetValue(toys[k], k);
                h["inBoneUpdate"] = true;
                apply.Invoke(posing, [list, nobody]);
                h["inBoneUpdate"] = false;
                if(((IDictionary)Of(posing, "toyboxRuns")!).Values.Cast<object>().Count(run => (bool)Of(run, "HandKnown")!) < toys.Length) throw new InvalidDataException($"{one.Name}, frame {i}: a toy that isn't held");
                yield return (one.Name, fps, i, Posed());
            }
            Empty();
        }
        clock.Start();

        void Empty() => apply.Invoke(posing, [Array.CreateInstance(each, 0), nobody]);
    }

    private static void Drawn(nint who, float arm) {
        Body.Give(who, Stood);
        Shorten(arm, rest: true);
        Phase();
        var rig = Headless.Kind("Skeletons")!.GetMethod("Of", Headless.Any, [Headless.Kind("PoseView")!])!.Invoke(null, [Headless.View(Pointer.Box(Body.Pose, typeof(hkaPose*)))])!;
        rig.GetType().GetMethod("PrepareArms", Headless.Any)!.Invoke(rig, null);
    }

    private static int Number(string bone) {
        for(var i = 0; i < Body.Pose->Skeleton->Bones.Length; i++) if(Body.Pose->Skeleton->Bones[i].Name.String == bone) return i;
        throw new InvalidDataException($"no {bone}");
    }
    private static bool Under(int bone, int top) { while(bone > top) bone = Body.Pose->Skeleton->ParentIndices[bone]; return bone == top; }

    private static float[] Posed() => new[] { "l", "r" }.SelectMany(s => ArmBones.Select(b => Number($"{b}_{s}"))).SelectMany(i => {
        var (at, turn) = (Body.Pose->ModelPose.Data[i].Translation, Body.Pose->ModelPose.Data[i].Rotation);
        var sign = turn.W < 0 ? -1 : 1;
        return new[] { at.X, at.Y, at.Z, turn.X * sign, turn.Y * sign, turn.Z * sign, turn.W * sign };
    }).ToArray();

    /// <summary>Arms and hands that much of their length.</summary>
    private static void Shorten(float to, bool rest) {
        if(to == 1) return;
        foreach(var s in new[] { "l", "r" }) {
            var top = Number($"j_ude_a_{s}");
            var from = Body.Pose->ModelPose.Data[top].Translation;
            for(var i = top + 1; i < Body.Pose->ModelPose.Length; i++) {
                if(!Under(i, top)) continue;
                ref var at = ref rest ? ref Body.Pose->Skeleton->ReferencePose.Data[i].Translation : ref Body.Pose->ModelPose.Data[i].Translation;
                (at.X, at.Y, at.Z) = rest ? (at.X * to, at.Y * to, at.Z * to) : (from.X + (at.X - from.X) * to, from.Y + (at.Y - from.Y) * to, from.Z + (at.Z - from.Z) * to);
            }
        }
    }

    private static void Swing(float t) {
        Body.Skeleton->Transform.Position = Stood + new Vector3(.05f * MathF.Sin(t), 0, 0);
        Body.Skeleton->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .15f * MathF.Sin(2 * t));
        Turn("j_sebo_a", .3f * MathF.Sin(2 * t), .15f * MathF.Cos(3 * t));
        Turn("j_ude_a_l", .4f * MathF.Sin(3 * t), .3f);
        Turn("j_ude_a_r", .4f * MathF.Cos(3 * t), -.3f * MathF.Sin(4 * t));

        static void Turn(string bone, float yaw, float pitch) {
            var top = Number(bone);
            var by = Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0);
            var pivot = Body.Pose->ModelPose.Data[top].Translation;
            var about = new Vector3(pivot.X, pivot.Y, pivot.Z);
            for(var i = top; i < Body.Pose->ModelPose.Length; i++) {
                if(!Under(i, top)) continue;
                ref var b = ref Body.Pose->ModelPose.Data[i];
                var at = about + Vector3.Transform(new Vector3(b.Translation.X, b.Translation.Y, b.Translation.Z) - about, by);
                var turn = Quaternion.Normalize(by * new Quaternion(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W));
                (b.Translation.X, b.Translation.Y, b.Translation.Z) = (at.X, at.Y, at.Z);
                (b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
            }
        }
    }

    private static string Row((string Name, int Fps, int Frame, float[] Numbers) f, string how) =>
        $"{f.Name} at {f.Fps}, {f.Frame}: {string.Join(' ', f.Numbers.Select(n => n.ToString(how, CultureInfo.InvariantCulture)))}";

    private static void HeldToys() {
        var were = File.ReadLines(Path.Combine(Headless.Meta("Here"), "held.txt")).Select(l => l.Split(": ")).ToDictionary(l => l[0], l => l[1].Split(' ').Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray());
        var worst = new Dictionary<string, (float Mm, float Degrees)>();
        var seen = 0;
        foreach(var f in HeldFrames()) {
            if(!were.TryGetValue(Row(f, "R").Split(": ")[0], out var was)) continue;
            seen++;
            var (mm, degrees) = worst.GetValueOrDefault(f.Name);
            for(var b = 0; b < was.Length; b += 7) {
                var turn = Quaternion.Normalize(new(was[b + 3], was[b + 4], was[b + 5], was[b + 6]));
                var off = Quaternion.Inverse(turn) * new Quaternion(f.Numbers[b + 3], f.Numbers[b + 4], f.Numbers[b + 5], f.Numbers[b + 6]);
                mm = MathF.Max(mm, Vector3.Distance(new(was[b], was[b + 1], was[b + 2]), new(f.Numbers[b], f.Numbers[b + 1], f.Numbers[b + 2])) * 1000);
                degrees = MathF.Max(degrees, 2 * MathF.Atan2(new Vector3(off.X, off.Y, off.Z).Length(), MathF.Abs(off.W)) * 180 / MathF.PI);
            }
            worst[f.Name] = (mm, degrees);
        }
        Check(seen == were.Count && worst.Count == held.Length, "the toys held: the frames are those of held.txt", seen);
        // (a finger's curl is looked for in steps of half a degree: one can fall the other way)
        foreach(var (name, (mm, degrees)) in worst) Check(mm < .1f && degrees < .5f, $"held, {name}: the arm and the fingers as they were ({mm:0.000} mm, {degrees:0.000} degrees)");
    }

    private static int WriteHeld(string file) {
        Start();
        File.WriteAllLines(file, HeldFrames().Select(f => Row(f, "0.#####")));
        return 0;
    }
}
