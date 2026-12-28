using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>A prop's model, bone by bone.</summary>
internal static class PropBones {
    /// <summary>A model's bones set so its prop's grip is there, turned so. (Integration.md's adapter.)</summary>
    internal static unsafe bool Put(RpItem kept, Posable by, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size) {
        var pose = by.Pose(out var skeleton);
        if(pose == null || skeleton == null || pose->Skeleton == null || !float.IsFinite(grip.LengthSquared() + turn.LengthSquared())) return false;
        // (a plain one: it goes there as a whole - in a hand too, till its own model's there. RpBaking.cs)
        if(PlainModels.RpPutPlain(by, pose, skeleton, grip, turn, size)) { by.Show(true); return true; }
        if(!Know(kept, pose, parts.Length)) return false;
        by.Place(skeleton, rig.Kind == "rope" ? grip + Vector3.UnitY * (.6f * size) : grip, 3f);
        // (a race track reaches further than any leash: in sight as long as any of it is)
        if(rig.Kind == "race" && rig.Box.Length == 6) {
            Vector3 lo = new(rig.Box[0], rig.Box[1], rig.Box[2]), hi = new(rig.Box[3], rig.Box[4], rig.Box[5]);
            Sights.SightRound(by.Model, grip + Vector3.Transform((lo + hi) / 2 * size, turn), (hi - lo).Length() / 2 * size + .3f, out _);
        }
        by.Show(true);
        Set(kept, pose, skeleton, rig, parts, grip, turn, size);
        return true;
    }

    /// <summary>The bones a prop has in that skeleton, and where they are at rest.</summary>
    internal static unsafe bool Know(RpItem kept, hkaPose* pose, int count) {
        var rig = Skeletons.Of(pose);
        if(kept.Rig == rig && kept.Bones.Length == count) return true;
        kept.Bones = new int[count];
        kept.Rest = new Part[count];
        for(var i = 0; i < count; i++) {
            kept.Bones[i] = LeashBoneN(pose, i);
            if(kept.Bones[i] < 0) { kept.Rig = null; kept.Bones = Array.Empty<int>(); return false; }
            var rest = RestTransform(pose, kept.Bones[i]);
            kept.Rest[i] = new Part(rest.At, rest.Turn, rest.Scale);
        }
        kept.Rig = rig;
        return true;
    }

    private static unsafe void Set(RpItem kept, hkaPose* pose, FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton* skeleton, PropRig rig, Part[] parts, Vector3 grip, Quaternion turn, float size) {
        var root = skeleton->Transform;
        Quaternion rootTurn = root.Rotation;
        var back = Quaternion.Inverse(rootTurn);
        var scale = MathF.Max(.01f, root.Scale.Y);
        var anchor = Vector3.Transform(grip - (Vector3)root.Position, back) / scale;
        var q = Quaternion.Normalize(back * turn);
        for(var i = 0; i < parts.Length; i++) {
            // (the first the way it's always done: the pose is up to date after that, and the rest go straight in - as PropCalm has it)
            var bone = i == 0 || pose->ModelInSync == 0 || kept.Bones[i] >= pose->ModelPose.Length ? BoneAt(pose, kept.Bones[i], hkaPose.PropagateOrNot.DontPropagate) : pose->ModelPose.Data + kept.Bones[i];
            if(bone == null) return;
            var b = rig.Bone(kept.Rest[i], parts[i], anchor, q, size / scale);
            bone->Translation.X = b.Offset.X; bone->Translation.Y = b.Offset.Y; bone->Translation.Z = b.Offset.Z; bone->Translation.W = 1;
            bone->Rotation.X = b.Turn.X; bone->Rotation.Y = b.Turn.Y; bone->Rotation.Z = b.Turn.Z; bone->Rotation.W = b.Turn.W;
            bone->Scale.X = b.Scale.X; bone->Scale.Y = b.Scale.Y; bone->Scale.Z = b.Scale.Z; bone->Scale.W = 1;
        }
    }
}
