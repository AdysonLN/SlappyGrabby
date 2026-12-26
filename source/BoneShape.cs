using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>One bone changed and nothing that hangs off it. Used by name alone (Globals.cs).</summary>
internal static class BoneShape {
    /// <summary>A bone twisted round its own length (toward <paramref name="next"/>) - only it, its skin: what hangs
    /// off it stays exactly where it is.</summary>
    internal static unsafe void TwistBoneAlone(hkaPose* pose, int index, int next, float degrees, HashSet<int> touched) {
        if(degrees == 0 || !Read(pose, index, out var from, out _) || !Read(pose, next, out var to, out _)) return;
        var length = to - from;
        if(length.LengthSquared() < 1e-8f) return;
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return;
        var twist = Degrees(Vector3.Normalize(length), Math.Clamp(degrees, -180, 180));
        var rotation = Quaternion.Normalize(twist * new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
        bone->Rotation.X = rotation.X; bone->Rotation.Y = rotation.Y; bone->Rotation.Z = rotation.Z; bone->Rotation.W = rotation.W;
        touched.Add(index);
    }

    /// <summary>A bone grown round (its two short ways) - only it, its skin: what hangs off it stays put.</summary>
    internal static unsafe void BulgeBone(hkaPose* pose, int index, int next, float amount, HashSet<int> touched) {
        if(!Read(pose, index, out var from, out var turn) || !Read(pose, next, out var to, out _)) return;
        var length = SafeNormal(to - from, Vector3.UnitX);
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return;
        // (which of its own ways runs along it)
        float ax = MathF.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitX, turn), length));
        float ay = MathF.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitY, turn), length));
        float az = MathF.Abs(Vector3.Dot(Vector3.Transform(Vector3.UnitZ, turn), length));
        var round = 1 + amount;
        var along = 1 + amount * 0.1f;
        bone->Scale.X *= ax >= ay && ax >= az ? along : round;
        bone->Scale.Y *= ay > ax && ay >= az ? along : round;
        bone->Scale.Z *= az > ax && az > ay ? along : round;
        touched.Add(index);
    }
}
