using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

// One carried by another while the way of carrying changes, through the plugin's own ease (CarryPoser.EaseCarries) and in frames of any length.
// Bones only turn at their joints, so whatever is asked each stays as far from its parent as it was: a number gone wrong shows there at once.
internal static unsafe partial class Program {
    private static readonly float[] Uneven = [0, 1e-6f, 1 / 144f, 1 / 60f, 1 / 60f, 1 / 30f, .1f, .5f];

    [UnmanagedCallersOnly] private static nint NoGround(nint a, nint b, nint c, nint d) => 0;

    /// <summary>No camera: nobody's too far from it. No ground to be found either: dragged along at the carrier's height.</summary>
    private static void NoGame() {
        Headless.Asked(typeof(CameraManager), "Instance", (nint)NativeMemory.AllocZeroed((nuint)sizeof(nint)));
        var game = (nint*)NativeMemory.AllocZeroed((nuint)sizeof(nint));
        *game = (nint)NativeMemory.AllocZeroed((nuint)sizeof(Framework));
        ((Framework*)*game)->BGCollisionModule = (BGCollisionModule*)NativeMemory.AllocZeroed(0x1000);
        Headless.Asked(typeof(Framework), "Instance", (nint)game);
        Headless.Asked(typeof(BGCollisionModule), "RaycastMaterialFilter", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint>)&NoGround);
    }

    private static void CarryChanges() {
        NoGame();
        var random = new Random(15);
        float R(float a, float b) => a + (b - a) * random.NextSingle();
        var active = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(Headless.Kind("CarryPoser+ActiveCarry")!))!;
        string[] joints = ["j_ude_a_l", "j_ude_a_r", "j_ude_b_l", "j_ude_b_r", "j_sebo_a", "j_sebo_c", "j_asi_a_l", "j_te_r"];
        int frames = 0, changes = 0, posed = 0;
        float longest = 0, unit = 0;
        var where = "";
        for(var n = 0; n < 260; n++) {
            var two = new Two(R(.55f, 1.5f), R(.55f, 1.5f), 0);
            var one = Headless.New("CarryOne", ("Target", Pal.Address), ("Kind", random.Next(15)), ("On", true));
            var kind = Headless.Field(one.GetType(), "Kind")!;
            var fit = Headless.Field(one.GetType(), "Fit")!;
            h.Put("carrying.carries", one);
            var still = n % 5 == 4;   // (a paused pose: they stay as they were left)
            double now = 0;
            var next = random.Next(3, 12);
            var axes = joints.Select(_ => Vector3.Normalize(new Vector3(R(-1, 1), R(-1, 1), R(.1f, 1)))).ToArray();
            var by = joints.Select(_ => R(-1.5f, 1.5f)).ToArray();
            // (every third: right inside one another)
            var spot = n % 3 == 0 ? default : new Vector3(R(-.6f, .6f), 0, R(-.6f, .6f));
            two.Go(90, t => {
                var dt = Uneven[random.Next(Uneven.Length)];
                now += dt;
                h["lastDt"] = dt;
                t.Theirs.Go(Here + spot, n % 3 == 0 ? 0 : 40 * n);
                Figure[] bodies = [t.Mine, t.Theirs];
                foreach(var body in bodies) {
                    if(still && t.Frame > 0) break;
                    var swung = new OldPose(body);
                    for(var j = 0; j < joints.Length; j++) swung.Rotate(joints[j], swung.At(joints[j]), Quaternion.CreateFromAxisAngle(axes[j], by[j] * MathF.Sin((float)now * 4 + j)));
                    swung.Bones.CopyTo(Bones(body));
                }
                if(--next <= 0) {
                    // (now and then again before the last has eased out)
                    next = random.Next(4) == 0 ? 1 : random.Next(2, 25);
                    kind.SetValue(one, random.Next(15));
                    changes++;
                }
                // (every other run: the hands sent to any spot at all, their own shoulder and the joint itself among them)
                if(n % 2 == 1 && fit.GetValue(one) is { } spots && random.Next(6) == 0) {
                    var i = random.Next(4);
                    ((string[])Headless.Field(spots.GetType(), "Joint")!.GetValue(spots)!)[i] = joints[random.Next(joints.Length)];
                    ((Vector3[])Headless.Field(spots.GetType(), "At")!.GetValue(spots)!)[i] = random.Next(2) == 0 ? default : new(R(-.4f, .4f), R(-.4f, .4f), R(-.4f, .4f));
                    ((Vector3[])Headless.Field(spots.GetType(), "Out")!.GetValue(spots)!)[i] = random.Next(3) == 0 ? default : axes[i];
                }
                var lengths = bodies.Select(Lengths).ToArray();
                var hips = Position(Bones(t.Theirs)[1]);
                active.Clear();
                active.Add(Activator.CreateInstance(active.GetType().GetGenericArguments()[0], Me.Address, Pal.Address, kind.GetValue(one), fit.GetValue(one)));
                h.Call("carrying.UpdateCarryPoses", Me.Address, now, dt, active);
                h.Call("carryPoser.ApplyCarry");
                frames++;
                if(Position(Bones(t.Theirs)[1]) != hips) posed++;
                for(var b = 0; b < 2; b++) {
                    var bones = Bones(bodies[b]);
                    var after = Lengths(bodies[b]);
                    for(var i = 0; i < bones.Length; i++) {
                        // (the hips are put where they hang)
                        var off = i <= 1 ? 0 : MathF.Abs(after[i] - lengths[b][i]);
                        var round = MathF.Abs(Turn(bones[i]).Length() - 1);
                        if(!float.IsFinite(Position(bones[i]).LengthSquared() + round) || Position(bones[i]).Length() > 8) off = float.PositiveInfinity;
                        if(off > longest) (longest, where) = (off, $"body {b}, bone {i}, run {n}, frame {t.Frame}, way {kind.GetValue(one)}, {dt} s");
                        unit = MathF.Max(unit, round);
                    }
                }
            }, !still);
        }
        Console.WriteLine($"     {frames} frames, the carried one posed in {posed}, the way changed {changes} times: a bone's length kept to {1000 * longest:0.0000} mm");
        // (a bone within .2 mm of what was written last frame counts as not posed again, and starts from that frame's: Skeletons.Near)
        Check("no bone goes astray while the way of carrying changes, in frames of any length", longest < 7e-4f && unit < 1e-5f && changes > 1500 && posed > frames / 2,
            $"{1000 * longest} mm at {where}, turns off by {unit}, {changes} changes, {posed} posed of {frames}");

        static Span<hkQsTransformf> Bones(Figure f) => new(f.Pose->ModelPose.Data, f.Pose->ModelPose.Length);

        static float[] Lengths(Figure f) {
            var all = new float[f.Pose->ModelPose.Length];
            for(var i = 1; i < all.Length; i++) all[i] = Vector3.Distance(Position(Bones(f)[i]), Position(Bones(f)[f.Pose->Skeleton->ParentIndices[i]]));
            return all;
        }
    }
}
