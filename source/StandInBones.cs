using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The bones of a stand-in: where a model of our own (a toy, a phone, a leash, a liquid) has them. Used by name alone (Globals.cs).
internal static class StandInBones {
    /// <summary>A bone of the prop's skeleton as it rests, in the model's space (its parents' rests on top of its own). Asked for every bone
    /// of every stand-in, every frame: worked out once for each skeleton.</summary>
    internal static unsafe (Vector3 At, Quaternion Turn) DpsPropRest(hkaPose* pose, int index) {
        var rig = Skeletons.Of(pose);
        if(rig.PropRests is not { } rests) {
            rests = new (Vector3 At, Quaternion Turn)[Math.Min(pose->Skeleton->ReferencePose.Length, pose->Skeleton->ParentIndices.Length)];
            for(var i = 0; i < rests.Length; i++) rests[i] = PropRestOf(pose->Skeleton, i);
            rig.PropRests = rests;
        }
        return (uint)index < (uint)rests.Length ? rests[index] : (Vector3.Zero, Quaternion.Identity);
    }

    private static unsafe (Vector3 At, Quaternion Turn) PropRestOf(FFXIVClientStructs.Havok.Animation.Rig.hkaSkeleton* skeleton, int index) {
        var at = Vector3.Zero;
        var turn = Quaternion.Identity;
        var chain = new System.Collections.Generic.List<int>();
        for(var i = index; i >= 0 && chain.Count < 64; i = skeleton->ParentIndices[i]) chain.Add(i);
        for(var c = chain.Count - 1; c >= 0; c--) {
            var local = skeleton->ReferencePose[chain[c]];
            var t = new Vector3(local.Translation.X, local.Translation.Y, local.Translation.Z);
            var q = new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W);
            at += Vector3.Transform(t, turn);
            turn = Quaternion.Normalize(turn * q);
        }
        return (at, turn);
    }
}

internal sealed partial class Rig {
    internal (Vector3 At, Quaternion Turn)[]? PropRests;                    // (DpsPropRest)
}
