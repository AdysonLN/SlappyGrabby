using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace GrabbySlappy.Tests;

// The outer rings start 10 mm from the grip in a 20 mm band. Each still counts a quarter
// as much after the bones stretch apart. Radii 30, 12, 30 mm give 18 mm throughout.
internal sealed class GripRing : Replay {
    protected override unsafe string Play(int fps) {
        var actor = Headless.Someone(string.Empty, 0, default);
        Headless.Around(actor);
        var h = Headless.Start();
        var pose = new Figure(actor, default).Pose;
        Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
        var hold = Headless.New("HandHold", ("Actor", actor.Address), ("ChainIndex", 0), ("GripT", .5f));
        var cloud = Headless.New("SkinCloud", ("ChainLength", new[] { .2f }));
        var names = (List<string>)Headless.Field(cloud.GetType(), "BoneNames")!.GetValue(cloud)!;
        names.AddRange(["n_root", "n_hara", "j_kosi"]);
        var points = (IList)Headless.Field(cloud.GetType(), "Vertices")!.GetValue(cloud)!;
        for(var ring = -1; ring <= 1; ring++)
            for(var k = 0; k < 8; k++) {
                var (sin, cos) = MathF.SinCos(k * MathF.Tau / 8);
                var normal = new Vector3(cos, sin, 0);
                var at = Vector3.UnitZ * (.1f + .01f * ring) + normal * (ring == 0 ? .012f : .03f);
                points.Add(Headless.New("SkinVertex", ("Rest", at), ("RestNormal", normal), ("Chain", 0),
                    ("T", .5f + .05f * ring), ("Bones", new[] { ring + 1 }), ("Weights", new[] { 1f })));
            }
        var skinNow = h.Get("skinNow");
        var before = new Sample[fps + 1];
        var after = new Sample[before.Length];
        h.Call("BeginBoneUpdate");
        try {
            for(var i = 0; i < before.Length; i++) {
                h.Call("BoneUpdate");
                var t = MathF.Tau * i / fps;
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, .5f * MathF.Sin(t));
                var axis = Vector3.Transform(Vector3.UnitZ, turn);
                for(var ring = -1; ring <= 1; ring++)
                    pose->ModelPose.Data[ring + 1] = Figure.Bone(axis * (.01f * ring * (1 - MathF.Cos(t))), turn);
                object?[] section = [skinNow, hold, cloud, null, null, null];
                if(h.Call("PenisRing", section) is not true) throw new InvalidDataException($"Lost ring at frame {i}");
                before[i] = new(i, axis * .1f, axis, 0);
                after[i] = new(i, (Vector3)section[3]!, (Vector3)section[4]!, .018f - (float)section[5]!);
            }
        } finally { h.Call("EndBoneUpdate"); }
        return Compare(before, after, mm: 1, degrees: .25f, contactMm: .5f);
    }
}
