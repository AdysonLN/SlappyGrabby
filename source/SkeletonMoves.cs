using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Ape.Posing;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// Bones moved with all that hangs on them: what's below, and their other skeletons.
internal static unsafe partial class Skeletons {
    internal static unsafe int[] Subtree(Body body, PoseView pose, int root) {
        if(body.Subtrees.TryGetValue(root, out var cached)) return cached;
        var parents = pose.Skeleton->ParentIndices;
        var list = new List<int> { root };
        // bones come after their parents, so one pass collects every descendant
        var inTree = new HashSet<int> { root };
        for(var i = root + 1; i < parents.Length; i++)
            if(inTree.Contains(parents[i])) { inTree.Add(i); list.Add(i); }
        return body.Subtrees[root] = list.ToArray();
    }

    /// <summary>A bone turned by <paramref name="turn"/> and grown by <paramref name="grow"/> round
    /// <paramref name="pivot"/>, which itself moves to <paramref name="movedPivot"/>.</summary>
    internal static hkQsTransformf Moved(hkQsTransformf start, Vector3 pivot, Vector3 movedPivot, Quaternion turn, float grow) {
        var result = start;
        var at = movedPivot + Vector3.Transform((ToVector(start.Translation) - pivot) * grow, turn);
        result.Translation.X = at.X; result.Translation.Y = at.Y; result.Translation.Z = at.Z;
        var rotation = Quaternion.Normalize(turn * new Quaternion(start.Rotation.X, start.Rotation.Y, start.Rotation.Z, start.Rotation.W));
        result.Rotation.X = rotation.X; result.Rotation.Y = rotation.Y;
        result.Rotation.Z = rotation.Z; result.Rotation.W = rotation.W;
        result.Scale.X *= grow; result.Scale.Y *= grow; result.Scale.Z *= grow;
        return result;
    }

    private static readonly HashSet<string> refusedMoves = new();   // (whose: told once each)

    /// <summary>A number gone wrong never gets to the bones: such a move isn't made, none of it - some of the bones moved and some not would tear
    /// them apart. (A turn of all zeros is no turn either: it has no direction, and made one of no length gives no numbers.)</summary>
    private static bool Moves(Quaternion turn, Vector3 from, Vector3 to, string reader) {
        if(float.IsFinite(turn.LengthSquared() + from.LengthSquared() + to.LengthSquared()) && turn.LengthSquared() > 1e-12f) return true;
        if(refusedMoves.Add(reader)) Log.Warning($"[bones] {new OurText(reader)}: moves bones by what isn't a number - not moved (told once)");
        return false;
    }

    internal static unsafe void ResetToReference(Body body, PoseView pose, int root, HashSet<int> touched, float rootGrow = 1) {
        // only the TURNS go back to the skeleton's rest: each bone's place against its parent (its length) and its size
        // stay as they are (the animation's, the body's, Customize+'s) - set from the rest too, the fingers came out
        // shorter and the palm bigger than drawn
        var parents = pose.Skeleton->ParentIndices;
        var reference = pose.Skeleton->ReferencePose;
        var tree = Subtree(body, pose, root);
        // (each bone against its parent as they are now - read all before any is moved)
        // (by its place in the tree, nothing made for it: this runs some 10 times for each hand every frame)
        var kept = tree.Length <= 256 ? stackalloc (Vector3 At, Vector3 Scale)[tree.Length] : new (Vector3 At, Vector3 Scale)[tree.Length];
        for(var i = 0; i < tree.Length; i++) {
            var index = tree[i];
            kept[i].Scale.X = float.NaN;   // (not read)
            int parentIndex = parents[index];
            if(parentIndex < 0 || index >= reference.Length) continue;
            var parent = BoneAt(pose, parentIndex, hkaPose.PropagateOrNot.DontPropagate);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(parent == null || bone == null) continue;
            var parentTurn = new Quaternion(parent->Rotation.X, parent->Rotation.Y, parent->Rotation.Z, parent->Rotation.W);
            var parentScale = Vector3.Max(ToVector(parent->Scale), new Vector3(1e-4f));
            var at = Vector3.Transform(ToVector(bone->Translation) - ToVector(parent->Translation), Quaternion.Inverse(parentTurn)) / parentScale;
            kept[i] = (at, ToVector(bone->Scale) / parentScale);
        }
        for(var i = 0; i < tree.Length; i++) {
            var (index, own) = (tree[i], kept[i]);
            if(float.IsNaN(own.Scale.X)) continue;
            var parent = BoneAt(pose, parents[index], hkaPose.PropagateOrNot.DontPropagate);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(parent == null || bone == null) continue;
            var local = reference[index];
            var parentTurn = new Quaternion(parent->Rotation.X, parent->Rotation.Y, parent->Rotation.Z, parent->Rotation.W);
            var parentScale = ToVector(parent->Scale);
            var at = ToVector(parent->Translation) + Vector3.Transform(own.At * parentScale, parentTurn);
            var turn = Quaternion.Normalize(parentTurn * new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W));
            var scale = parentScale * own.Scale * (index == root ? rootGrow : 1);
            if(!float.IsFinite(at.X) || !float.IsFinite(scale.X)) continue;
            bone->Translation.X = at.X; bone->Translation.Y = at.Y; bone->Translation.Z = at.Z;
            bone->Rotation.X = turn.X; bone->Rotation.Y = turn.Y; bone->Rotation.Z = turn.Z; bone->Rotation.W = turn.W;
            bone->Scale.X = scale.X; bone->Scale.Y = scale.Y; bone->Scale.Z = scale.Z;
            touched.Add(index);
        }
    }

    /// <summary>Turns a bone and everything hanging off it round <paramref name="pivot"/> (model space).</summary>
    internal static unsafe void RotateSubtree(Body body, PoseView pose, int root, Vector3 pivot, Quaternion turn, HashSet<int> touched, [CallerMemberName] string reader = "") {
        if(turn == Quaternion.Identity || !Moves(turn, pivot, pivot, reader)) return;
        foreach(var index in Subtree(body, pose, root)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            touched.Add(index);
            var was = *bone;
            var at = pivot + Vector3.Transform(ToVector(bone->Translation) - pivot, turn);
            bone->Translation.X = at.X; bone->Translation.Y = at.Y; bone->Translation.Z = at.Z;
            var rotation = Quaternion.Normalize(turn * new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
            bone->Rotation.X = rotation.X; bone->Rotation.Y = rotation.Y; bone->Rotation.Z = rotation.Z; bone->Rotation.W = rotation.W;
            // (a lock of hair on the body's j_kami bones, bent before this turned it: noted as it is now - not taken for
            // new animation next frame, and bent again on top, if the pose stays frozen)
            if(!pose.Copied && looseWritten.Count > 0 && looseWritten.TryGetValue(pose.Live, index, out var loose) && loose.Valid && Same(was, loose.Result))
                looseWritten[pose.Live, index] = loose with { Result = *bone };
        }
    }

    internal static unsafe void MoveSubtree(Body body, PoseView pose, int root, Vector3 by, HashSet<int> touched, [CallerMemberName] string reader = "") {
        if(by == Vector3.Zero || !Moves(Quaternion.Identity, by, by, reader)) return;
        foreach(var index in Subtree(body, pose, root)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            touched.Add(index);
            bone->Translation.X += by.X; bone->Translation.Y += by.Y; bone->Translation.Z += by.Z;
        }
    }

    /// <summary>One of the moves APE worked out. They come parents first: each joint turns where the ones before it have left it.</summary>
    internal static unsafe void PutMove(Body body, PoseView pose, in ReachMove move, HashSet<int> touched, [CallerMemberName] string reader = "") {
        MoveSubtree(body, pose, move.Bone, move.Translation, touched, reader);
        if(move.Rotation != Quaternion.Identity && Read(pose, move.Bone, out var pivot, out _))
            RotateSubtree(body, pose, move.Bone, pivot, move.Rotation, touched, reader);
    }

    private static readonly Dictionary<nint, int> hungMovedFrame = new();   // (each hung skeleton: the frame it was last moved in)
    private static readonly Dictionary<nint, hkQsTransformf> hungFollowed = new();   // (...and where its body bone was taken to be, after that move)

    /// <summary>The character's other skeletons - the face's, the hair's, a hat's, ears - each hung on a body bone: if
    /// that bone was moved here, the whole skeleton moved with it (they're placed off it before we pose, so they don't
    /// follow by themselves: the head and the bunny ears stayed up while the body bent).</summary>
    internal static unsafe void MoveHungSkeletons(nint actor, hkaPose* bodyPose, Dictionary<int, hkQsTransformf> before, [CallerMemberName] string reader = "") {
        if(!Presence.Has(actor)) return;
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        for(var p = 1; p < skeleton->PartialSkeletonCount; p++) {
            ref var hung = ref skeleton->PartialSkeletons[p];
            int on = hung.ConnectedParentBoneIndex;
            if(on < 0 || !before.TryGetValue(on, out var was)) continue;
            var now = BoneAt(bodyPose, on, hkaPose.PropagateOrNot.DontPropagate);
            if(now == null) continue;
            var partial = hung.GetHavokPose(0);
            if(partial == null || partial->Skeleton == null || partial->ModelInSync == 0) continue;
            var key = (nint)partial;
            // (moved already this frame - by an earlier stage, the dangling, say: this one's move goes on top of that, from
            // where that one left the bone - not from what this stage was handed. Some hand over the bone as it was before
            // the frame's first move (a kiss, its legs after: the same lot), and moved from there the head went twice as far:
            // off the body)
            var again = hungMovedFrame.TryGetValue(key, out var movedIn) && movedIn == renderFrame;
            if(again && hungFollowed.TryGetValue(key, out var followed)) was = followed;
            // the bone's move: from where it was to where it is now
            var wasTurn = Quaternion.Normalize(new Quaternion(was.Rotation.X, was.Rotation.Y, was.Rotation.Z, was.Rotation.W));
            var nowTurn = Quaternion.Normalize(new Quaternion(now->Rotation.X, now->Rotation.Y, now->Rotation.Z, now->Rotation.W));
            var turn = Quaternion.Normalize(nowTurn * Quaternion.Inverse(wasTurn));
            Vector3 pivot = ToVector(was.Translation), movedPivot = ToVector(now->Translation);
            if(!Moves(turn, pivot, movedPivot, reader)) continue;   // (and not noted as followed: the next one's from where it still is)
            hungMovedFrame[key] = renderFrame;
            hungFollowed[key] = *now;
            var count = partial->Skeleton->Bones.Length;
            for(var index = 0; index < count; index++) {
                var bone = BoneAt(partial, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                var current = *bone;
                var known = leashFaceWritten.TryGetValue(partial, index, out var last) && last.Valid;
                var start = again ? current : known && Same(current, last.Result) ? last.Base : current;
                var moved = Moved(start, pivot, movedPivot, turn, 1);
                *bone = moved;
                leashFaceWritten[partial, index] = new Written { Valid = true, Base = again && known ? last.Base : start, Result = moved };
            }
        }
        // (never those of this frame: one moved twice would go twice as far)
        if(hungMovedFrame.Count > 256) foreach(var (old, frame) in hungMovedFrame) if(frame != renderFrame) { hungMovedFrame.Remove(old); hungFollowed.Remove(old); }
    }
}
