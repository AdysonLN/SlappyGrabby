using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

// The bones of a stand-in: where a model of our own (a toy, a phone, a leash, a liquid) has them. Used by name alone (Globals.cs).
internal static class StandInBones {
    // (the cum model, and which bones of the leash's skeleton its pieces are on: 128 blobs on j_leash_00..127, then 24 flat tubes of five
    // bones each on j_leash_128..247. The squirt's, the milk's and the drool's have their tubes behind their drops)
    internal const int ShotPerStandIn = 128;
    internal const int StrandTubes = 24, StrandBoneBase = ShotPerStandIn;
    internal const int CumBones = ShotPerStandIn + StrandTubes * 5;
    internal const int StrandPoints = 5, StrandsMost = 6;
    internal const float StrandModelSpacing = 0.02f, StrandModelRadius = 0.0035f;
    internal const float FluidTubeSpacing = 0.02f;
    internal const float DroolSpacing = 0.0125f;   // (the model's: a strand bone every 1.25 cm)

    /// <summary>The same as Pose, for what isn't drawn as a person: a minion, a stand-in, a loose model of ours.</summary>
    internal static unsafe hkaPose* MinionPose(nint actor, out Skeleton* skeleton, [System.Runtime.CompilerServices.CallerMemberName] string reader = "") {
        skeleton = null;
        if(!Presence.Has(actor, reader)) return null;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount < 1) return null;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if(pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 512) return null;
        return pose;
    }

    // (the stand-ins' j_leash_NN bones by number, looked up once per skeleton - by name every frame it was a string made
    // for every bone it went past, and the cum stand-ins have 64 of them)
    internal static unsafe int LeashBoneN(hkaPose* pose, int k) {
        var rig = Skeletons.Of(pose);
        if(rig.LeashBones is not { } index) {
            var bones = pose->Skeleton->Bones;
            index = new int[256];
            Array.Fill(index, -1);
            for(var i = 0; i < bones.Length; i++) {
                var name = bones[i].Name.String;
                if(name != null && name.Length is 10 or 11 && name.StartsWith("j_leash_", StringComparison.Ordinal) && int.TryParse(name.AsSpan(8), out var n) && n is >= 0 and < 256) index[n] = i;
            }
            rig.LeashBones = index;
        }
        return k is >= 0 and < 256 ? index[k] : -1;
    }

    /// <summary>A stand-in put where what it draws is, at this size (its culling: where it stands, its model times the
    /// size) - this frame's skeleton placed with it, so its bones are posed against where it is now.</summary>
    internal static unsafe void PlaceStandIn(nint obj, Skeleton* skeleton, Vector3 at, float size) {
        var o = (GameObjectStruct*)obj;
        o->Position = at;
        var draw = o->DrawObject;
        if(LooseModels.IsLooseBody(obj)) {
            if(draw == null || skeleton == null) return;
            LooseModels.PlaceModel((nint)draw, skeleton, at, size);
            LooseModels.loosePosed.Add((nint)draw);
            return;
        }
        if(draw != null) {
            draw->Object.Position = at;
            draw->Object.Scale = new Vector3(size);
        }
        if(skeleton != null) {
            skeleton->Transform.Position = at;
            skeleton->Transform.Scale = new Vector3(size);
        }
    }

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

    /// <summary>One blob's bone: its middle at <paramref name="centre"/>, its own axes turned by <paramref name="turn"/> and
    /// stretched along them (world sizes - the model's blob is round, so how it rested doesn't matter).</summary>
    internal static unsafe void PutShotBone(hkaPose* pose, int bone, Vector3 standAt, Quaternion toModel, float standScale, Vector3 centre, Quaternion turn, Vector3 stretch) {
        var index = LeashBoneN(pose, bone);
        var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(b == null) return;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        stretch = Vector3.Max(stretch, new Vector3(0.0001f));
        // (the blob's middle - the model's origin - where it's wanted: the bone put back by its rest offset, stretched)
        var restLocal = Vector3.Transform(boneRest, Quaternion.Inverse(boneRestTurn));
        var world = centre + Vector3.Transform(restLocal * stretch, turn);
        var tr = Vector3.Transform(world - standAt, toModel) / standScale;
        var q = Quaternion.Normalize(toModel * turn);
        if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
        b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
        b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
        b->Scale.X = stretch.X / standScale; b->Scale.Y = stretch.Y / standScale; b->Scale.Z = stretch.Z / standScale; b->Scale.W = 1;
    }

    /// <summary>One strand bone: the tube's ring for it (z = its place along the model times the spacing) on the point, turned
    /// as given, as thick as given (the model's tube round the origin - the bone put back by its rest offset).</summary>
    internal static unsafe void PutStrandBone(hkaPose* pose, int bone, Vector3 standAt, Quaternion toModel, float standScale, Vector3 point, Quaternion turn, float grow, int ring) {
        var index = LeashBoneN(pose, StrandBoneBase + bone);
        var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(b == null) return;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        // (the model's origin, so its ring k lands on the point)
        var at = point - Vector3.Transform(new Vector3(0, 0, ring * StrandModelSpacing) * grow, turn);
        var world = at + Vector3.Transform(boneRest * grow, turn);
        var tr = Vector3.Transform(world - standAt, toModel) / standScale;
        var q = Quaternion.Normalize(toModel * turn * boneRestTurn);
        if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
        b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
        b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
        b->Scale.X = b->Scale.Y = b->Scale.Z = grow / standScale; b->Scale.W = 1;
    }

    /// <summary>One jet bone: its ring (k along the model, a tube round the origin along +Z) on the point - as PutStrandBone,
    /// for a model whose jets start past its drops' bones.</summary>
    internal static unsafe void PutFluidTubeBone(hkaPose* pose, int bone, Vector3 standAt, Quaternion toModel, float standScale, Vector3 point, Quaternion turn, float grow, int ring) {
        var index = LeashBoneN(pose, bone);
        var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(b == null) return;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        var at = point - Vector3.Transform(new Vector3(0, 0, ring * FluidTubeSpacing) * grow, turn);
        var world = at + Vector3.Transform(boneRest * grow, turn);
        var tr = Vector3.Transform(world - standAt, toModel) / standScale;
        var q = Quaternion.Normalize(toModel * turn * boneRestTurn);
        if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
        b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
        b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
        b->Scale.X = b->Scale.Y = b->Scale.Z = grow / standScale; b->Scale.W = 1;
    }

    /// <summary>A strand bone: its ring (k along the model, every 1.25 cm along +Z) on the point - as PutFluidTubeBone.</summary>
    internal static unsafe void PutDroolBone(hkaPose* pose, int bone, Vector3 standAt, Quaternion toModel, float standScale, Vector3 point, Quaternion turn, float grow, int ring) {
        var index = LeashBoneN(pose, bone);
        var b = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(b == null) return;
        var (boneRest, boneRestTurn) = DpsPropRest(pose, index);
        var at = point - Vector3.Transform(new Vector3(0, 0, ring * DroolSpacing) * grow, turn);
        var world = at + Vector3.Transform(boneRest * grow, turn);
        var tr = Vector3.Transform(world - standAt, toModel) / standScale;
        var q = Quaternion.Normalize(toModel * turn * boneRestTurn);
        if(!float.IsFinite(tr.X + tr.Y + tr.Z + q.W)) return;
        b->Translation.X = tr.X; b->Translation.Y = tr.Y; b->Translation.Z = tr.Z; b->Translation.W = 1;
        b->Rotation.X = q.X; b->Rotation.Y = q.Y; b->Rotation.Z = q.Z; b->Rotation.W = q.W;
        b->Scale.X = b->Scale.Y = b->Scale.Z = grow / standScale; b->Scale.W = 1;
    }

    /// <summary>The stand-in's blobs from <paramref name="from"/> on folded away - nothing, out of sight.</summary>
    internal static unsafe void FoldBlobs(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, int from, Vector3 standAt, Quaternion toModel, float standScale, Vector3 spot) {
        for(var k = from; k < ShotPerStandIn; k++) PutShotBone(pose, k, standAt, toModel, standScale, spot, Quaternion.Identity, new Vector3(0.0001f));
    }

    /// <summary>The stand-in's strands from tube <paramref name="from"/> on folded away.</summary>
    internal static unsafe void FoldTubes(FFXIVClientStructs.Havok.Animation.Rig.hkaPose* pose, int from, Vector3 standAt, Quaternion toModel, float standScale, Vector3 spot) {
        for(var t = from; t < StrandTubes; t++)
            for(var k = 0; k < StrandPoints; k++) PutStrandBone(pose, t * 5 + k, standAt, toModel, standScale, spot, Quaternion.Identity, 0.0001f, k);
    }
}

internal sealed partial class Rig {
    internal (Vector3 At, Quaternion Turn)[]? PropRests;                    // (DpsPropRest)
}
