using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>An arm's bones twisted or grown, their skin more than their place. Used by name alone (Globals.cs).</summary>
internal static class BoneShape {
    /// <summary>An arm as posed twisted round its own lengths (degrees, outward on either side), by APE: the upper arm's bone alone, its skin, all that hangs
    /// off it stays where it is; the forearm with the hand and fingers on it, the wrist stays where it is.</summary>
    internal static unsafe void TwistArm(Body body, PoseView pose, int side, float upper, float fore, HashSet<int> touched) {
        if(upper == 0 && fore == 0 || Arms.ArmBonesOf(body, pose, side) is not { } arm || !Arms.ReadArm(pose, arm, out var now, out _)) return;
        var to = ArmPlacer.Adjust(arm, new PlacedArm(now, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, 0, default, default), default, new Vector2(upper, fore));
        if(!to.Found) return;
        var bone = upper == 0 ? null : BoneAt(pose, arm.Upper, hkaPose.PropagateOrNot.DontPropagate);
        if(bone != null) {
            var turn = to.Arm.Upper;
            (bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W) = (turn.X, turn.Y, turn.Z, turn.W);
            touched.Add(arm.Upper);
        }
        if(fore != 0) Arms.TurnTo(body, pose, arm.Fore, to.Arm.Fore, touched);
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
