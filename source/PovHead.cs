using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

// POV (General tab): in first person your own head - hair, face, hat and all - shrunk and moved down into the neck, on
// your screen only, so a first-person body view (POV+ and the like) sees the body and not the inside of the head. Nothing
// sent. First person: the game's own - or a camera that close to your head (a plugin that puts it at your eyes).
public sealed partial class Plugin {
    private bool povHeadShrunk;   // (shrinking now - for the log: said when it starts and stops)

    /// <summary>The camera's in your head: the game's first person - or a camera put at your eyes.</summary>
    internal static unsafe bool CameraInHead(nint me, hkaPose* pose, int head, float near, out string how) {
        how = string.Empty;
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->Camera : null;
        if(camera != null && camera->ControlMode is FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.FirstPerson
               or FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.LockonFirstPerson
               or FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.FirstPersonUnk) {
            how = "the game's first person";
            return true;
        }
        return false;   // (the game's first person only - a camera zoomed in close isn't it)
    }

    private readonly System.Collections.Generic.Dictionary<(nint Pose, int Bone), (hkQsTransformf Base, hkQsTransformf Result)> povWritten = new();
    private nint povWrittenOn;   // (whose: in GPose "you" is another one, your copy there)
    private readonly System.Collections.Generic.Dictionary<nint, (nint Skeleton, int Count, int[] Tree)> povHeadTrees = new();   // (with the skeleton it was found in: another at that pose's address, found again)

    /// <summary>(The bone update, last) the head and all on it shrunk to nothing - round where it sits on the neck - in
    /// every skeleton of yours that has it: the body's (ears), the face's and the hair's (each drawn from its own).
    /// A skeleton the game doesn't pose again each frame (the face's): shrunk from what it was, not again on top - and
    /// put back as it was once it's not wanted.</summary>
    private unsafe void ApplyPovHead() {
        var me = SelfActor()?.Address ?? 0;
        if(povWritten.Count > 0 && me != povWrittenOn) PovHeadBack();
        var inHead = false;
        var how = string.Empty;
        Skeleton* skeleton = null;
        hkaPose* body = null;
        var head = -1;
        if(mainConfig.PovHead && mainConfig.Enabled && SelfActor() is { } self && (body = Pose(self.Address, out skeleton)) != null) {
            head = BoneIndex(BodyFor(self.Address), body, "j_kao");
            if(head >= 0 && head < body->ModelPose.Length) inHead = CameraInHead(self.Address, body, head, 0.3f, out how);
        }
        SayPovHead(inHead, how);
        if(!inHead || skeleton == null) { PovHeadBack(); return; }
        povWrittenOn = me;
        var done = new System.Collections.Generic.HashSet<(nint, int)>();
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null) continue;
            var tree = PovHeadTree(pose);
            if(tree.Length == 0) continue;
            var key = (nint)pose;
            var by = Math.Clamp(mainConfig.PovHeadSize, 1f, 100f) / 100f;
            var rootNow = BoneAt(pose, tree[0], hkaPose.PropagateOrNot.DontPropagate);
            if(rootNow == null) continue;
            var pivot = ToVector((povWritten.TryGetValue((key, tree[0]), out var rootWas) && Same(*rootNow, rootWas.Result) ? rootWas.Base : *rootNow).Translation);
            var sunk = pivot - new Vector3(0, Math.Clamp(mainConfig.PovHeadSink, -50f, 100f) / 100f, 0);   // (where the shrunk head goes: down into the neck)
            foreach(var index in tree) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                var current = *bone;
                var start = povWritten.TryGetValue((key, index), out var last) && Same(current, last.Result) ? last.Base : current;
                var shrunk = start;
                var at = sunk + (ToVector(start.Translation) - pivot) * by;
                shrunk.Translation.X = at.X; shrunk.Translation.Y = at.Y; shrunk.Translation.Z = at.Z;
                shrunk.Scale.X *= by; shrunk.Scale.Y *= by; shrunk.Scale.Z *= by;
                *bone = shrunk;
                povWritten[(key, index)] = (start, shrunk);
                done.Add((key, index));
            }
        }
        // (a skeleton gone or swapped: forgotten)
        if(povWritten.Count > done.Count) foreach(var gone in new System.Collections.Generic.List<(nint, int)>(povWritten.Keys)) if(!done.Contains(gone)) povWritten.Remove(gone);
    }

    /// <summary>(The bone update) this bone's one of your hidden head's: shrunk at the end of the last frame - or of this one, from
    /// ApplyPovHead on. What's been measured on it as drawn has that in it.</summary>
    private unsafe bool PovHidden(hkaPose* pose, int index) => OnBoneThread && povWritten.ContainsKey(((nint)pose, index));

    /// <summary>(The bone update) a bone as read, but still shrunk from the last frame (the face's, not posed again since): as it was before.</summary>
    private unsafe hkQsTransformf PovUnhidden(hkaPose* pose, int index, in hkQsTransformf now) =>
        OnBoneThread && povWritten.TryGetValue(((nint)pose, index), out var last) && Same(now, last.Result) ? last.Base : now;

    /// <summary>The head bone and all under it, in this skeleton (none: it hasn't the head).</summary>
    private unsafe int[] PovHeadTree(hkaPose* pose) {
        var key = (nint)pose;
        var bones = pose->Skeleton->Bones;
        if(povHeadTrees.TryGetValue(key, out var was) && was.Skeleton == (nint)pose->Skeleton && was.Count == bones.Length) return was.Tree;
        var tree = Array.Empty<int>();
        var parents = pose->Skeleton->ParentIndices;
        var head = -1;
        for(var i = 0; i < bones.Length && head < 0; i++) if(bones[i].Name.String == "j_kao") head = i;
        if(head >= 0) {
            var inside = new bool[bones.Length];
            var list = new System.Collections.Generic.List<int> { head };
            inside[head] = true;
            for(var i = head + 1; i < bones.Length && i < parents.Length; i++) { int parent = parents[i]; if(parent >= 0 && inside[parent]) { inside[i] = true; list.Add(i); } }
            tree = list.ToArray();
        }
        if(povHeadTrees.Count > 32) povHeadTrees.Clear();
        povHeadTrees[key] = ((nint)pose->Skeleton, bones.Length, tree);
        return tree;
    }

    /// <summary>Not wanted now: what's still as we left it put back as it was (the face's skeleton keeps it otherwise).</summary>
    private unsafe void PovHeadBack() {
        if(povWritten.Count == 0) return;
        if(ObjectAlive(povWrittenOn) && Pose(povWrittenOn, out var skeleton) != null && skeleton != null)
            for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
                var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
                if(pose == null || pose->Skeleton == null) continue;
                var key = (nint)pose;
                foreach(var index in PovHeadTree(pose)) {
                    if(!povWritten.TryGetValue((key, index), out var last)) continue;
                    var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                    if(bone != null && Same(*bone, last.Result)) *bone = last.Base;
                }
            }
        povWritten.Clear();
    }

    private void SayPovHead(bool shrunk, string how) {
        if(shrunk == povHeadShrunk) return;
        povHeadShrunk = shrunk;
        if(LoggingOn) Log.Warning(shrunk ? $"[povhead] head shrunk ({how})" : "[povhead] head back");
    }
}
