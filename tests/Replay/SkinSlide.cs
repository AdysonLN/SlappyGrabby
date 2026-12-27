using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Reflection;
using Ape;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy.Tests;

// A slide on the back of a sheet. A nearer triangle hides it until two corners are masked.
// The picked weights stay in rest space while one corner follows a second bone by two thirds.
internal sealed class SkinSlide : Replay {
    protected override unsafe string Play(int fps) {
        var actor = Headless.Someone(string.Empty, 0, default);
        Headless.Around(actor);
        var h = Headless.Start();
        var pose = new Figure(actor, default).Pose;
        var body = h.Call("BodyFor", actor.Address);
        var skinNow = h.Get("skinNow");
        var cloud = Headless.New("SkinCloud");
        var names = (List<string>)Headless.Field(cloud.GetType(), "BoneNames")!.GetValue(cloud)!;
        names.AddRange(["n_root", "n_hara"]);

        var source = new SurfaceSource();
        foreach(var z in new[] { .02f, 0f }) {
            source.AddVertex(new(0, 0, z), [0], [255], 0, 0, 255, true, 0, 0);
            source.AddVertex(new(.1f, 0, z), [0, 1], [85, 170], 0, 0, 255, true, 0, 1);
            source.AddVertex(new(0, .1f, z), [0], [255], 0, 0, 255, true, 0, 2);
        }
        source.AddTri(0, 1, 2);
        source.AddTri(3, 5, 4);
        var mesh = SurfaceMesh.Build(source, _ => null);
        var pick = Headless.New("SurfacePick", ("mesh", mesh), ("boneNames", names));
        T[] Of<T>(string name) => (T[])Headless.Field(pick.GetType(), name)!.GetValue(pick)!;
        mesh.Rest.CopyTo(Of<Vector3>("World"), 0);
        Array.Fill(Of<bool>("Ok"), true);
        var screen = Of<Vector2>("Screen");
        var depth = Of<float>("Depth");
        for(var i = 0; i < mesh.Rest.Length; i++) {
            var p = mesh.Rest[i];
            screen[i] = new Vector2(p.X, p.Y) * 1000;
            depth[i] = 1 - p.Z;
        }
        Vector3 Pick(float x, int triangle) {
            object?[] hit = [pick, new Vector2(x, 20), 0, null, null, null];
            if(h.Call("SurfaceHitAt", hit) is not true || !Equals(hit[3], triangle))
                throw new InvalidDataException($"Pick at {x} expected triangle {triangle}, got {hit[3]}");
            return (Vector3)hit[4]!;
        }
        var clear = Of<bool>("Clear");
        clear[0] = true;
        Pick(30, 0);
        clear[1] = true;
        var side = (int)h.Call("SurfaceSide", pick, 1, Vector3.UnitZ)!;
        if(side != -1) throw new InvalidDataException("Lost the sheet's winding");

        var contact = Headless.New("Contact");
        var reset = contact.GetType().GetMethod("Clear")!.CreateDelegate<Action>(contact);
        var add = contact.GetType().GetMethod("Add")!.CreateDelegate<Action<Vector3, Vector3>>(contact);
        var prepare = contact.GetType().GetMethod("Patch")!.CreateDelegate<Func<Ape.Posing.HandPatch>>(contact);
        var before = new Sample[fps + 1];
        var after = new Sample[before.Length];
        h.Call("BeginBoneUpdate");
        try {
            for(var i = 0; i < before.Length; i++) {
                h.Call("BoneUpdate");
                var t = MathF.Tau * i / fps;
                var x = 30 + 20 * MathF.Sin(2 * t);
                var bary = Pick(x, 1);
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .4f * MathF.Sin(t));
                var shift = new Vector3(.06f * MathF.Cos(t), 1, 0);
                var stretch = Vector3.UnitY * (.03f * MathF.Sin(t));
                pose->ModelPose.Data[0] = Figure.Bone(shift, turn);
                pose->ModelPose.Data[1] = Figure.Bone(shift + stretch, turn);
                object?[] anchor = [skinNow, body, Pointer.Box(pose, typeof(hkaPose*)), cloud, mesh, 1, bary, side, null, null];
                if(h.Call("SurfaceSpotNow", anchor) is not true) throw new InvalidDataException($"Lost anchor at frame {i}");
                var at = (Vector3)anchor[8]!;
                var facing = (Vector3)anchor[9]!;
                var expected = shift + Vector3.Transform(new Vector3(x / 1000, .02f, 0), turn) + stretch * (x / 100 * 2 / 3);
                var normal = Vector3.Transform(Vector3.UnitZ, turn);
                var offset = .006f * MathF.Cos(3 * t);
                // Five samples straddle the anchor. A sixth, further away, mustn't pull the contact inwards.
                reset();
                for(var k = -2; k <= 2; k++) add(at + Vector3.UnitY * (.004f * k), facing);
                add(at - facing * .025f, facing);
                before[i] = new(i, expected, normal, offset);
                after[i] = new(i, at, facing, prepare().Gap(expected + normal * offset));
            }
        } finally { h.Call("EndBoneUpdate"); }
        return Compare(before, after, mm: 1, degrees: .25f, contactMm: .5f);
    }
}
