using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

// Test (/slappy povhead): in first person your own head - hair, face, hat and all - shrunk to nothing, on your screen
// only, so a first-person body view (POV+ and the like) sees the body and not the inside of the head. Nothing sent.
// First person: the game's own - or any camera within 30 cm of your head (a plugin that puts it at your eyes).
public sealed partial class Plugin {
    private bool povHeadTest;
    private bool povHeadShrunk;   // (shrinking now - for the log: said when it starts and stops)
    private float povHeadSink = 0.15f;   // (m: the shrunk head moved down this far, into the neck)

    /// <summary>/slappy povhead - on / off; /slappy povhead 25 - on, sunk 25 cm.</summary>
    private void TogglePovHead(string depth) {
        if(depth.Length > 0 && float.TryParse(depth, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cm) && float.IsFinite(cm)) {
            povHeadSink = Math.Clamp(cm, -50f, 100f) / 100f;
            povHeadTest = true;
        } else povHeadTest = !povHeadTest;
        Chat.Print($"[Slappy & Grabby] head shrunk in first person: {(povHeadTest ? $"on, moved down {povHeadSink * 100:0} cm" : "off")} (a test - only on your screen)");
    }

    /// <summary>The camera's in your head: the game's first person - or a camera put at your eyes.</summary>
    private static unsafe bool CameraInHead(nint me, hkaPose* pose, int head, out string how) {
        how = string.Empty;
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->Camera : null;
        if(camera != null && camera->ControlMode is FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.FirstPerson
               or FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.LockonFirstPerson
               or FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode.FirstPersonUnk) {
            how = "the game's first person";
            return true;
        }
        if(!CameraPosition(out var eye) || !Root(me, out var at, out var turn, out var scale) || !PeekModel(pose, head, out var bone)) return false;
        var headAt = at + Vector3.Transform(ToVector(bone.Translation) * scale, turn);
        var off = Vector3.Distance(eye, headAt);
        how = $"the camera {off * 100:0} cm from your head";
        return off < 0.3f;
    }

    private readonly System.Collections.Generic.Dictionary<(nint Pose, int Bone), (hkQsTransformf Base, hkQsTransformf Result)> povWritten = new();
    private readonly System.Collections.Generic.Dictionary<nint, int[]> povHeadTrees = new();

    /// <summary>(The bone update, last) the head and all on it shrunk to nothing - round where it sits on the neck - in
    /// every skeleton of yours that has it: the body's (ears), the face's and the hair's (each drawn from its own).
    /// A skeleton the game doesn't pose again each frame (the face's): shrunk from what it was, not again on top - and
    /// put back as it was once it's not wanted.</summary>
    private unsafe void ApplyPovHead() {
        var inHead = false;
        var how = string.Empty;
        Skeleton* skeleton = null;
        hkaPose* body = null;
        var head = -1;
        if(povHeadTest && SelfActor() is { } self && (body = Pose(self.Address, out skeleton)) != null) {
            head = BoneIndex(BodyFor(self.Address), body, "j_kao");
            if(head >= 0 && head < body->ModelPose.Length) inHead = CameraInHead(self.Address, body, head, out how);
        }
        SayPovHead(inHead, how);
        if(!inHead || skeleton == null) { PovHeadBack(); return; }
        var done = new System.Collections.Generic.HashSet<(nint, int)>();
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null) continue;
            var tree = PovHeadTree(pose);
            if(tree.Length == 0) continue;
            var key = (nint)pose;
            const float by = 0.01f;
            var rootNow = BoneAt(pose, tree[0], hkaPose.PropagateOrNot.DontPropagate);
            if(rootNow == null) continue;
            var pivot = ToVector((povWritten.TryGetValue((key, tree[0]), out var rootWas) && Same(*rootNow, rootWas.Result) ? rootWas.Base : *rootNow).Translation);
            var sunk = pivot - new Vector3(0, povHeadSink, 0);   // (where the shrunk head goes: down into the neck)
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

    /// <summary>The head bone and all under it, in this skeleton (none: it hasn't the head).</summary>
    private unsafe int[] PovHeadTree(hkaPose* pose) {
        var key = (nint)pose;
        var bones = pose->Skeleton->Bones;
        if(povHeadTrees.TryGetValue(key, out var tree) && (tree.Length == 0 || tree[^1] < bones.Length)) return tree;
        tree = Array.Empty<int>();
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
        return povHeadTrees[key] = tree;
    }

    /// <summary>Not wanted now: what's still as we left it put back as it was (the face's skeleton keeps it otherwise).</summary>
    private unsafe void PovHeadBack() {
        if(povWritten.Count == 0) return;
        if(SelfActor() is { } self && Pose(self.Address, out var skeleton) != null && skeleton != null)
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
