using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy.Tests;

/// <summary>The built plugin's own soft shaft, on a body made up here: hips, chest, a leg lying across below it, and the shaft.</summary>
internal static unsafe class Built {
    internal const int Joints = 6, First = 4;
    private const float Apart = 0.024f;
    private static readonly string[] Names = ["j_kosi", "j_sebo_b", "j_asi_a_l", "j_asi_b_l", .. Enumerable.Range(0, Joints).Select(k => "iv_ochinko_" + (char)('a' + k))];
    private static readonly Vector3 Base = new(0, 1, 0.1f), Hip = new(-0.2f, 0.79f, 0.16f), Knee = new(0.2f, 0.79f, 0.16f);
    private static readonly Vector3[] Rest = [new(0, 1, 0), new(0, 1.3f, 0), Hip, Knee, .. Enumerable.Range(0, Joints).Select(k => Base + Vector3.UnitZ * Apart * k)];
    private static Headless h = null!;
    private static hkaPose* pose;

    private static Type Of(string type) => Headless.Dll.GetType("GrabbySlappy." + type, true)!;
    internal static string[] ShaftNames => Names[First..];
    internal static hkaPose* Its => pose;
    internal static object Ptr => Pointer.Box(pose, typeof(hkaPose*));

    private static void Make() {
        var n = Names.Length;
        T* Room<T>(int count) where T : unmanaged { var at = (T*)NativeMemory.AlignedAlloc((nuint)(sizeof(T) * count), 16); NativeMemory.Clear(at, (nuint)(sizeof(T) * count)); return at; }
        var skeleton = Room<hkaSkeleton>(1);
        pose = Room<hkaPose>(1);
        var bones = Room<hkaBone>(n);
        var parents = Room<short>(n);
        hkQsTransformf* rest = Room<hkQsTransformf>(n), model = Room<hkQsTransformf>(n), local = Room<hkQsTransformf>(n);
        for(var i = 0; i < n; i++) {
            var name = Encoding.UTF8.GetBytes(Names[i] + "\0");
            var text = Room<byte>(name.Length);
            name.CopyTo(new Span<byte>(text, name.Length));
            *(nint*)&bones[i].Name = (nint)text;
            parents[i] = (short)(i is 0 ? -1 : i is 1 or 2 or First ? 0 : i - 1);
            // (against its parent)
            rest[i] = At(Rest[i] - (parents[i] < 0 ? Vector3.Zero : Rest[parents[i]]));
        }
        skeleton->Bones.Data = bones; skeleton->Bones.Length = n;
        skeleton->ReferencePose.Data = rest; skeleton->ReferencePose.Length = n;
        skeleton->ParentIndices.Data = parents; skeleton->ParentIndices.Length = n;
        pose->ModelPose.Data = model; pose->ModelPose.Length = n;
        pose->LocalPose.Data = local; pose->LocalPose.Length = n;
        pose->Skeleton = skeleton;
        pose->ModelInSync = 1;
        Pose();
    }

    private static hkQsTransformf At(Vector3 at) {
        hkQsTransformf t = default;
        (t.Translation.X, t.Translation.Y, t.Translation.Z, t.Rotation.W) = (at.X, at.Y, at.Z, 1);
        (t.Scale.X, t.Scale.Y, t.Scale.Z) = (1, 1, 1);
        return t;
    }

    /// <summary>As the game poses it, anew each frame: hard, straight ahead.</summary>
    internal static void Pose() { for(var i = 0; i < Rest.Length; i++) pose->ModelPose.Data[i] = At(Rest[i]); }

    internal static Vector3[] Shaft() => Enumerable.Range(First, Joints).Select(i => pose->ModelPose.Data[i].Translation).Select(t => new Vector3(t.X, t.Y, t.Z)).ToArray();

    /// <summary>...with Customize+ on it.</summary>
    private static Vector3[] Drawn(float longer) { var at = Shaft(); return at.Select(p => at[0] + (p - at[0]) * longer).ToArray(); }

    /// <summary>How near it comes to the leg's line, anywhere along it.</summary>
    private static float OffLeg(Vector3[] joints) => Enumerable.Range(0, (Joints - 1) * 10 + 1).Select(i => i == (Joints - 1) * 10 ? joints[^1] : Vector3.Lerp(joints[i / 10], joints[i / 10 + 1], i % 10 / 10f)).Min(p => Vector3.Distance(p, new(Math.Clamp(p.X, Hip.X, Knee.X), Hip.Y, Hip.Z)));

    /// <summary>The shaft all the way soft, for two seconds. <paramref name="longer"/>: measured as drawn so many times as long.</summary>
    private static void Hang(float longer) {
        var body = Headless.New("Body");
        var state = Headless.New("SoftState");
        for(var i = 0; i < 120; i++) {
            Of("Presence").GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
            Pose();
            Measured(longer);
            h.Call("SoftSwing", (nint)0, body, Ptr, state, 1f, 1 / 60f, 1f, Quaternion.Identity, false);
        }
    }

    private static object Measured(float longer) {
        var on = h.Get("shaftsDrawn")!;
        var rig = Of("Skeletons").GetMethod("Of", Headless.Any, [Headless.Kind("PoseView")!])!.Invoke(null, [Headless.View(Ptr)])!;
        var shaft = on.GetType().GetMethod("Of", Headless.Any)!.Invoke(on, [(nint)0, 0, rig, Joints])!;
        Array.Fill((float[])Headless.Field(shaft.GetType(), "Longer")!.GetValue(shaft)!, longer);
        return shaft;
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly] private static hkQsTransformf* ModelBone(hkaPose* pose, int bone, int propagate) => pose->ModelPose.Data + bone;

    /// <summary>The plugin started, and the body there.</summary>
    internal static Headless Begin() {
        Headless.Around(Headless.Someone("Testa Probe", 0, new(100, 5, 80)));
        h = Headless.Start();
        Make();
        Headless.Asked(typeof(hkaPose), "AccessBoneModelSpace", (nint)(delegate* unmanaged<hkaPose*, int, int, hkQsTransformf*>)&ModelBone);
        return h;
    }

    internal static void Run() {
        Begin();

        Program.Case("a free link keeps its swing and speed between frames", () => {
            var state = Headless.New("SoftState");
            var body = Headless.New("Body");
            var dirs = (Vector3[])Headless.Field(state.GetType(), "Dir")!.GetValue(state)!;
            var spins = (Vector3[])Headless.Field(state.GetType(), "Spin")!.GetValue(state)!;
            var angle = .9f * .8f * MathF.PI / 2;
            var want = new Vector3(0, -MathF.Sin(angle), MathF.Cos(angle));
            var dir = Vector3.UnitZ;
            var spin = Vector3.Zero;
            for(var i = 0; i < 8; i++) {
                Of("Presence").GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
                Pose();
                Measured(1);
                h.Call("SoftSwing", (nint)0, body, Ptr, state, 1f, .01f, 1f, Quaternion.Identity, true);
                // At 100 Hz the old spring took one step per frame.
                spin += ((want - dir) * 160 - spin * (.36f * MathF.Sqrt(160))) * .01f;
                dir = Vector3.Normalize(dir + spin * .01f);
                if(!(Vector3.Distance(dir, dirs[0]) < 1e-5f && Vector3.Distance(spin, spins[0]) < 1e-4f)) return (false, (i, dirs[0], spins[0]));
            }
            return (true, dirs[0]);
        });

        // (a leg's kept 7.7 cm off its line at the end of each stretch: 4.5 of its own, 1.2 of the shaft's, a gap of 2)
        Program.Case("soft, as its model has it: hangs down free of the leg below", () => { Hang(1); var at = Shaft(); return (at[^1].Y < 0.92f && OffLeg(at) > 0.07f, $"{at[^1]}, {OffLeg(at)} m off"); });
        Program.Case("...drawn 2.6 times as long: its end as drawn is kept off the leg", () => { Hang(2.6f); var at = Drawn(2.6f); return (OffLeg(at) > 0.057f, $"{at[^1]}, {OffLeg(at)} m off"); });
        Program.Case("...which it isn't with the length it's posed with (what was wrong)", () => { Hang(1); return (OffLeg(Drawn(2.6f)) < 0.057f, OffLeg(Drawn(2.6f))); });
        Program.Case("where a hand finds its joints (world): as they'll be drawn", () => {
            Pose();
            Measured(2.6f);
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1);
            var joints = (Vector3[])h.Call("ShaftJoints", (nint)0, 0, Names[First..], Headless.New("Body"), Ptr, new Vector3(10, 0, 5), turn, Vector3.One * 1.1f)!;
            var right = Drawn(2.6f).Select(p => new Vector3(10, 0, 5) + Vector3.Transform(p * 1.1f, turn)).ToArray();
            return (joints.Length == Joints && joints.Zip(right).All(p => Vector3.Distance(p.First, p.Second) < 1e-4f), joints[^1]);
        });
        Program.Case("a measured curve lifts just clear at the drawn length, with its middle above the bones", Obstructed);
    }

    private static (bool, object?) Obstructed() {
        Pose();
        Measured(1.5f);
        var skin = Headless.New("SkinCloud", ("Done", true), ("EveShaft", true), ("BoneNames", new List<string> { "j_kosi" }));
        var rest = (Dictionary<string, (Vector3, Quaternion, Vector3)>)Headless.Field(skin.GetType(), "Rest")!.GetValue(skin)!;
        var points = (IList)Headless.Field(skin.GetType(), "Vertices")!.GetValue(skin)!;
        var obstacle = Base + new Vector3(0, -.026f, .066f);
        rest["j_kosi"] = (Rest[0], Quaternion.Identity, Vector3.One);
        for(var i = First; i < Names.Length; i++) {
            rest[Names[i]] = (Rest[i], Quaternion.Identity, Vector3.One);
            for(var side = -1; side <= 1; side += 2)
                for(var j = 0; j < 4; j++)
                    points.Add(Headless.New("SkinVertex", ("Kind", Enum.Parse(Of("ZoneKind"), "Penis")), ("Chain", 0),
                        ("Rest", Rest[i] + new Vector3(side * .012f, .003f, 0))));
        }
        for(var j = 0; j < 8; j++)
            points.Add(Headless.New("SkinVertex", ("Kind", Enum.Parse(Of("ZoneKind"), "Balls")), ("Rest", obstacle),
                ("Bones", new[] { 0 }), ("Weights", new[] { 1f })));
        Headless.Set(skin, "Fit", h.Call("FitShaft", skin));
        var skins = (IDictionary)h.Get("skins.there")!;
        var state = Headless.New("SoftState");
        skins[(nint)0] = skin;
        try {
            h.Call("SoftSwing", (nint)0, Headless.New("Body"), Ptr, state, 1f, 1 / 60f, 1f, Quaternion.Identity, false);
        } finally { skins.Remove((nint)0); }
        var angle = (float)Headless.Field(state.GetType(), "ArcStart")!.GetValue(state)!;
        // Only the second link's end can touch. The old search brackets it in one step.
        const float rad = MathF.PI / 180;
        bool Clear(float first) {
            var second = first + (81 * rad - first) * .325f;
            Vector3 Way(float a) => new(0, -MathF.Sin(a), MathF.Cos(a));
            var end = Base + (Way(first) + Way(second)) * (Apart * 1.5f);
            var middle = end + new Vector3(0, MathF.Cos(second), MathF.Sin(second)) * .003f;
            return Vector3.Distance(middle, obstacle) >= .012f * .65f;
        }
        float blocked = 10 * rad, free = blocked - 6 * rad;
        if(Clear(blocked) || !Clear(free)) return (false, "bad bracket");
        while(blocked - free > .25f * rad) {
            var mid = (blocked + free) * .5f;
            if(Clear(mid)) free = mid; else blocked = mid;
        }
        return (MathF.Abs(angle - free) < 1e-5f, (angle, free));
    }
}
