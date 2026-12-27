using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// Somebody's bones in the game's memory: found, and read. Whatever reads or poses one comes through here.
internal static unsafe partial class Skeletons {
    /// <summary>The body's pose (the main skeleton: everything we touch is in it). Null: not drawn as a person, or not there
    /// any more - whatever address is kept somewhere, nobody gone is read. (<paramref name="reader"/>: for the log.)</summary>
    internal static unsafe hkaPose* Pose(nint actor, out Skeleton* skeleton, [CallerMemberName] string reader = "") {
        skeleton = null;
        if(!Presence.Has(actor, reader)) return null;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return null;
        skeleton = characterBase->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount < 1) return null;
        var pose = skeleton->PartialSkeletons[0].GetHavokPose(0);
        if(pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 4096) return null;
        FirstTouch.Of(actor);
        return pose;
    }

    /// <summary>The character's root (model space to world): position, turn and scale.</summary>
    internal static unsafe bool Root(nint actor, out Vector3 position, out Quaternion rotation, out Vector3 scale, [CallerMemberName] string reader = "") =>
        Root(actor, null, out position, out rotation, out scale, reader);

    /// <summary>...as if they stood there, if it's them who <paramref name="stance"/> is for.</summary>
    internal static unsafe bool Root(nint actor, Stance? stance, out Vector3 position, out Quaternion rotation, out Vector3 scale, [CallerMemberName] string reader = "") {
        position = default; rotation = Quaternion.Identity; scale = Vector3.One;
        if(Pose(actor, out var skeleton, reader) == null || skeleton == null) return false;
        var transform = skeleton->Transform;
        position = (Vector3)transform.Position;
        rotation = transform.Rotation;
        if(stance?.Actor == actor) (position, rotation) = (stance.At, stance.Turn);
        scale = (Vector3)transform.Scale;
        return float.IsFinite(position.X) && float.IsFinite(rotation.W) && scale.Y > 0.01f;
    }

    /// <summary>A bone of the pose to change - null when the index isn't one of its bones. (The game's own call doesn't
    /// check: an index from a skeleton that's since been swapped for a smaller one - a pair redrawn by a mod sync, made
    /// again where the old one was - wrote past the pose, into the game's animation data, and the game crashed later.)</summary>
    internal static unsafe hkQsTransformf* BoneAt(PoseView pose, int index, hkaPose.PropagateOrNot propagate) {
        if(pose.None || index < 0 || pose.Skeleton == null) return null;
        if(index >= pose.ModelPose.Length || index >= pose.LocalPose.Length || index >= pose.Skeleton->Bones.Length) return null;
        return pose.Copied ? pose.ModelPose.Data + index : pose.Live->AccessBoneModelSpace(index, propagate);
    }

    /// <summary>A bone's model-space transform, only read (nothing in the skeleton is touched or synced).</summary>
    internal static unsafe bool PeekModel(PoseView pose, int index, out hkQsTransformf t) {
        t = default;
        if(pose.None || index < 0 || index >= pose.ModelPose.Length) return false;
        t = pose.ModelPose[index];
        return float.IsFinite(t.Translation.X);
    }

    internal static unsafe bool Read(PoseView pose, int index, out Vector3 at, out Quaternion rotation) {
        at = default; rotation = Quaternion.Identity;
        if(index < 0 || pose.None) return false;
        // only read, when the skeleton's in sync (the "access" call is for changing a bone: it marks it changed - from
        // the UI, on someone else's hands while picking, that disturbed what Customize+ and the bone update saw next)
        if(pose.ModelInSync != 0 && PeekModel(pose, index, out var peeked)) {
            at = ToVector(peeked.Translation);
            rotation = new Quaternion(peeked.Rotation.X, peeked.Rotation.Y, peeked.Rotation.Z, peeked.Rotation.W);
            return float.IsFinite(rotation.W);
        }
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        at = ToVector(bone->Translation);
        rotation = new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W);
        return true;
    }

    /// <summary>A bone's position in model space, as posed now.</summary>
    internal static unsafe bool ModelPoint(nint actor, Body body, string name, out Vector3 position) {
        position = default;
        var pose = Pose(actor, out _);
        if(pose == null) return false;
        var index = BoneIndex(body, pose, name);
        if(index < 0) return false;
        // only looked at - never "synced": asked from the UI (the circles, every frame while the key's held), a sync
        // there changed how Customize+ turned the arms afterwards (the hands moved while the key was held)
        if(!PeekModel(pose, index, out var bone)) return false;
        var t = bone.Translation;
        position = new Vector3(t.X, t.Y, t.Z);
        return float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
    }

    /// <summary>A bone's rest transform (model space), from the skeleton's reference pose.</summary>
    internal static unsafe (Vector3 At, Quaternion Turn, Vector3 Scale) RestTransform(PoseView pose, int index) => RestTransform(pose.Skeleton, index);
    internal static unsafe (Vector3 At, Quaternion Turn, Vector3 Scale) RestTransform(hkaSkeleton* skeleton, int index) {
        var parents = skeleton->ParentIndices;
        var reference = skeleton->ReferencePose;
        // (asked for fifty times a frame and arm: no list made for it. No skeleton goes a hundred bones deep)
        Span<int> chain = stackalloc int[128];
        var deep = 0;
        for(var i = index; i >= 0 && deep < chain.Length; i = parents[i]) chain[deep++] = i;
        var at = Vector3.Zero;
        var turn = Quaternion.Identity;
        var scale = Vector3.One;
        for(var k = deep - 1; k >= 0; k--) {
            var local = reference[chain[k]];
            at += Vector3.Transform(ToVector(local.Translation) * scale, turn);
            turn = Quaternion.Normalize(turn * new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W));
            scale *= ToVector(local.Scale);
        }
        return (at, turn, scale);
    }

    internal static unsafe Quaternion RestTurn(PoseView pose, int index) => RestTurns(pose) is var turns && (uint)index < (uint)turns.Length ? turns[index] : Quaternion.Identity;

    /// <summary>Each bone's turn at rest (model space).</summary>
    internal static unsafe Quaternion[] RestTurns(PoseView pose) {
        var rig = Skeletons.Of(pose);
        if(rig.RestTurns is not { } turns) {
            turns = new Quaternion[Math.Min(pose.Skeleton->ParentIndices.Length, pose.Skeleton->ReferencePose.Length)];
            for(var i = 0; i < turns.Length; i++) turns[i] = RestTransform(pose, i).Turn;
            rig.RestTurns = turns;
        }
        return turns;
    }

    /// <summary>A body to be put in a pose kept as turns from rest: how it stands now, and where it's posed.</summary>
    internal static unsafe RestPose PoseFromRest(hkaPose* pose, int count, ReadOnlySpan<MotionTransform> start, Span<MotionTransform> posed) =>
        new(new(pose->Skeleton->ParentIndices.Data, count), RestTurns(pose), start, posed);

    /// <summary>A bone's turn at the skeleton's rest (model space): its parents' rest turns and its own, all the way up.</summary>
    internal static unsafe bool ReferenceModelTurn(PoseView pose, int index, out Quaternion turn) {
        turn = Quaternion.Identity;
        if(pose.None || pose.Skeleton == null || index < 0) return false;
        var parents = pose.Skeleton->ParentIndices;
        var reference = pose.Skeleton->ReferencePose;
        if(index >= reference.Length) return false;
        for(var i = index; i >= 0 && i < reference.Length; i = parents[i]) {
            var local = reference[i].Rotation;
            turn = Quaternion.Normalize(new Quaternion(local.X, local.Y, local.Z, local.W) * turn);
        }
        return float.IsFinite(turn.W);
    }

    // ---------------------------------------------------------------- by name, in any of their skeletons

    internal static unsafe byte* BoneText(hkaPose* pose, int bone) => (byte*)((nint)pose->Skeleton->Bones[bone].Name.StringAndFlag & ~1);

    /// <summary>The face's skeleton (the one with the jaw on it).</summary>
    internal static unsafe hkaPose* FacePose(nint actor, bool alternateJaw = false, [System.Runtime.CompilerServices.CallerMemberName] string reader = "") {
        if(!Presence.Has(actor, reader)) return null;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return null;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return null;
        for(var p = 1; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null || pose->ModelInSync == 0) continue;
            if(FaceBone(pose, "j_f_ago") >= 0) return pose;
            if(alternateJaw && FaceBone(pose, "j_jaw") >= 0 && FaceBone(pose, "j_bero_01") >= 0) return pose;
        }
        return null;
    }

    /// <summary>A bone of this skeleton by its name (the first of it, and no other names tried). -1: it has none.</summary>
    internal static unsafe int FaceBone(hkaPose* pose, string name) {
        var rig = Skeletons.Of(pose);
        if(rig.Named is not { } named) {
            named = new();
            var bones = pose->Skeleton->Bones;
            for(var i = 0; i < bones.Length; i++) if(bones[i].Name.String is { } its) named.TryAdd(its, i);
            rig.Named = named;
        }
        return named.TryGetValue(name, out var index) ? index : -1;
    }

    /// <summary>A bone by name in any of the character's skeletons (the body's, the face's, the hair's, the tail's...).</summary>
    internal static unsafe bool FindAnyBone(nint actor, string name, out hkaPose* pose, out int index) {
        pose = null; index = -1;
        if(!Presence.Has(actor)) return false;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var characterBase = (CharacterBase*)draw;
        if(characterBase->GetModelType() != CharacterBase.ModelType.Human) return false;
        var skeleton = characterBase->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return false;
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var partial = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(partial == null || partial->Skeleton == null || partial->Skeleton->Bones.Length > 4096) continue;
            var bones = partial->Skeleton->Bones;
            for(var i = 0; i < bones.Length; i++)
                if(BoneName.Is(BoneText(partial, i), name)) { pose = partial; index = i; return true; }
        }
        return false;
    }

    // a bone of the other skeletons, found by name once (looked for again only if its skeleton's gone - a redraw)
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Actor, string Name), (nint Pose, int Index)> anyBoneCache = ByAddress.Shared<(nint Actor, string Name), (nint Pose, int Index)>(k => k.Actor);   // (asked from the bone update too)
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<(nint Actor, string Name), long> anyBoneMissing = ByAddress.Shared<(nint Actor, string Name), long>(k => k.Actor);

    /// <summary>Like <see cref="FindAnyBone"/>, remembered (it's asked every frame by the skin points).</summary>
    internal static unsafe bool CachedAnyBone(nint actor, string name, out hkaPose* pose, out int index) {
        pose = null; index = -1;
        if(!Presence.Has(actor)) return false;   // (not noted as missing: the next one at that address may have it)
        if(anyBoneCache.TryGetValue((actor, name), out var known) && known.Pose != 0 && StillPartial(actor, known.Pose) && StillBone((hkaPose*)known.Pose, known.Index, name)) {
            pose = (hkaPose*)known.Pose;
            index = known.Index;
            return index >= 0;
        }
        // (not found: not looked for again for a couple of seconds)
        if(anyBoneMissing.TryGetValue((actor, name), out var missedAt) && Environment.TickCount64 - missedAt < 2000) return false;
        var found = FindAnyBone(actor, name, out pose, out index);
        if(found) { anyBoneCache[(actor, name)] = ((nint)pose, index); anyBoneMissing.TryRemove((actor, name), out _); }
        else { anyBoneCache.TryRemove((actor, name), out _); anyBoneMissing[(actor, name)] = Environment.TickCount64; }
        return found;
    }

    /// <summary>Whether that bone's still the one of that name. (Someone turned into another race can have their new face's pose
    /// right where the old one was, its bones in another order: the lips were then found up by the nose, a cigarette with them.)</summary>
    internal static unsafe bool StillBone(hkaPose* pose, int index, string name) =>
        pose->Skeleton != null && index >= 0 && index < pose->Skeleton->Bones.Length &&
        BoneName.Is((byte*)((nint)pose->Skeleton->Bones[index].Name.StringAndFlag & ~1), name);

    /// <summary>Whether that's still one of the character's skeletons' poses.</summary>
    internal static unsafe bool StillPartial(nint actor, nint pose) {
        if(!Presence.Has(actor)) return false;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return false;
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++)
            if((nint)skeleton->PartialSkeletons[p].GetHavokPose(0) == pose) return true;
        return false;
    }

    // ---------------------------------------------------------------- one bone's numbers

    internal static Vector3 ToVector(in FFXIVClientStructs.Havok.Common.Base.Math.Vector.hkVector4f v) => new(v.X, v.Y, v.Z);
    /// <summary>A bone put there and turned so. Its size stays its own.</summary>
    internal static unsafe void Place(hkQsTransformf* bone, in MotionTransform to) {
        (bone->Translation.X, bone->Translation.Y, bone->Translation.Z) = (to.Position.X, to.Position.Y, to.Position.Z);
        (bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W) = (to.Rotation.X, to.Rotation.Y, to.Rotation.Z, to.Rotation.W);
    }

    internal static Quaternion TurnOf(in hkQsTransformf t) => new(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);

    /// <summary>A bone against its parent (both model space).</summary>
    internal static hkQsTransformf LocalOf(hkQsTransformf parent, hkQsTransformf child) {
        var undo = Quaternion.Inverse(TurnOf(parent));
        var ps = Vector3.Max(ToVector(parent.Scale), new Vector3(1e-4f));
        var at = Vector3.Transform(ToVector(child.Translation) - ToVector(parent.Translation), undo) / ps;
        var turn = Quaternion.Normalize(undo * TurnOf(child));
        var scale = ToVector(child.Scale) / ps;
        var result = child;
        result.Translation.X = at.X; result.Translation.Y = at.Y; result.Translation.Z = at.Z;
        result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
        result.Scale.X = scale.X; result.Scale.Y = scale.Y; result.Scale.Z = scale.Z;
        return result;
    }

    /// <summary>A bone put back on its parent (model space) from how it was against it.</summary>
    internal static hkQsTransformf ComposeWith(hkQsTransformf parent, hkQsTransformf local) {
        var pt = TurnOf(parent);
        var ps = ToVector(parent.Scale);
        var at = ToVector(parent.Translation) + Vector3.Transform(ToVector(local.Translation) * ps, pt);
        var turn = Quaternion.Normalize(pt * TurnOf(local));
        var scale = ps * ToVector(local.Scale);
        var result = local;
        result.Translation.X = at.X; result.Translation.Y = at.Y; result.Translation.Z = at.Z;
        result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
        result.Scale.X = scale.X; result.Scale.Y = scale.Y; result.Scale.Z = scale.Z;
        return result;
    }

    internal static bool Near(in hkQsTransformf a, in hkQsTransformf b) {
        const float at = 2e-4f, size = 1e-4f;
        if(MathF.Abs(a.Translation.X - b.Translation.X) > at || MathF.Abs(a.Translation.Y - b.Translation.Y) > at ||
           MathF.Abs(a.Translation.Z - b.Translation.Z) > at) return false;
        if(MathF.Abs(a.Scale.X - b.Scale.X) > size || MathF.Abs(a.Scale.Y - b.Scale.Y) > size || MathF.Abs(a.Scale.Z - b.Scale.Z) > size) return false;
        var dot = a.Rotation.X * b.Rotation.X + a.Rotation.Y * b.Rotation.Y + a.Rotation.Z * b.Rotation.Z + a.Rotation.W * b.Rotation.W;
        return MathF.Abs(dot) > 1 - 2e-6f;
    }

    internal static bool Same(in hkQsTransformf a, in hkQsTransformf b) =>
        a.Translation.X == b.Translation.X && a.Translation.Y == b.Translation.Y && a.Translation.Z == b.Translation.Z &&
        a.Rotation.X == b.Rotation.X && a.Rotation.Y == b.Rotation.Y && a.Rotation.Z == b.Rotation.Z && a.Rotation.W == b.Rotation.W &&
        a.Scale.X == b.Scale.X && a.Scale.Y == b.Scale.Y && a.Scale.Z == b.Scale.Z;
}

/// <summary>A bone at rest: its parent (an index, -1: none), where it is on the model, and how it sits on its parent.</summary>
internal readonly record struct RestBone(string Name, int Parent, (Vector3 At, Quaternion Turn, Vector3 Scale) Model, (Vector3 At, Quaternion Turn, Vector3 Scale) Local);

internal sealed unsafe partial class Rig {
    internal Quaternion[]? RestTurns;                                    // (each bone's turn at rest: RestTurn)
    internal Dictionary<string, int>? Named;                                // (every bone, the first of its name: FaceBone)
    private RestBone[]? rest;

    /// <summary>All of its bones at rest, by index. (A name that isn't there: empty.)</summary>
    internal RestBone[] Rest {
        get {
            if(rest is { } made) return made;
            made = new RestBone[Math.Min(At->Bones.Length, Math.Min(At->ReferencePose.Length, At->ParentIndices.Length))];
            for(var i = 0; i < made.Length; i++) {
                var (local, parent) = (At->ReferencePose[i], (int)At->ParentIndices[i]);
                made[i] = new(At->Bones[i].Name.String ?? string.Empty, parent < made.Length ? parent : -1, Skeletons.RestTransform(At, i),
                    (Skeletons.ToVector(local.Translation), new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W), Skeletons.ToVector(local.Scale)));
            }
            return rest = made;
        }
    }
}
