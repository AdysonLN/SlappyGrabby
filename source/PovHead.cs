using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using Skeleton = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Skeleton;

namespace GrabbySlappy;

// POV (General tab): in first person your own head - hair, face, hat and all - shrunk and moved down into the neck, on
// your screen only, so a first-person body view (POV+ and the like) sees the body and not the inside of the head. Nothing
// sent.
/// <param name="settings">Your own.</param>
/// <param name="self">You, as drawn: in GPose your copy there. 0: nobody.</param>
internal sealed unsafe class PovHead(Settings settings, Func<nint> self) {
    /// <summary>At a table you see through your own eyes (CardTablesEye.cs).</summary>
    private Func<bool> sat = static () => false;
    internal void Also(Func<bool> asked) => sat = asked;

    private bool shrunk;   // (shrinking now - for the log: said when it starts and stops)
    private nint on;       // (whose: in GPose "you" is another one, your copy there)

    /// <summary>(The bone update, last) the head and all on it shrunk to nothing - round where it sits on the neck - in
    /// every skeleton of yours that has it: the body's (ears), the face's and the hair's (each drawn from its own).
    /// A skeleton the game doesn't pose again each frame (the face's): shrunk from what it was, not again on top - and
    /// put back as it was once it's not wanted.</summary>
    internal void Apply() {
        var me = self();
        if(HiddenHead.Any && me != on) Back();
        var inHead = false;
        Skeleton* skeleton = null;
        hkaPose* body = null;
        if((settings.PovHead || sat()) && settings.Enabled && me != 0 && (body = Pose(me, out skeleton)) != null) {
            var head = BoneIndex(BodyFor(me), body, "j_kao");
            if(head >= 0 && head < body->ModelPose.Length) inHead = sat() || GameCamera.FirstPerson() && Seen(me, body, head);   // (the game's own only - a camera zoomed in close isn't it)
        }
        Said(inHead);
        if(!inHead || skeleton == null) { Back(); return; }
        on = me;
        var done = new HashSet<(nint, int)>();
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
            var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(pose == null || pose->Skeleton == null) continue;
            var tree = Tree(pose);
            if(tree.Length == 0) continue;
            var by = Math.Clamp(settings.PovHeadSize, 1f, 100f) / 100f;
            var rootNow = BoneAt(pose, tree[0], hkaPose.PropagateOrNot.DontPropagate);
            if(rootNow == null) continue;
            var pivot = ToVector(HiddenHead.Before(pose, tree[0], *rootNow).Translation);
            var sunk = pivot - new Vector3(0, Math.Clamp(settings.PovHeadSink, -50f, 100f) / 100f, 0);   // (where the shrunk head goes: down into the neck)
            foreach(var index in tree) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                var start = HiddenHead.Before(pose, index, *bone);
                var small = start;
                var at = sunk + (ToVector(start.Translation) - pivot) * by;
                small.Translation.X = at.X; small.Translation.Y = at.Y; small.Translation.Z = at.Z;
                small.Scale.X *= by; small.Scale.Y *= by; small.Scale.Z *= by;
                *bone = small;
                HiddenHead.Note(pose, index, start, small);
                done.Add(((nint)pose, index));
            }
        }
        HiddenHead.Only(done);   // (a skeleton gone or swapped: forgotten)
    }

    private const float Near = 2.5f;   // (metres from the head, for somebody as tall as most: lain down, the game's own is still that far over it)
    /// <summary>Whether the picture's really from your head. The game's camera stays in first person while a cutscene, or somebody you talk to, is shown by another.</summary>
    private static bool Seen(nint me, hkaPose* body, int head) {
        if(InCutscene && !Client.IsGPosing) return false;   // (GPose counts as one)
        if(!GameCamera.CameraPosition(out var from) || !Root(me, out var at, out var turn, out var scale) || !PeekModel(body, head, out var bone)) return true;
        return Vector3.Distance(from, at + Vector3.Transform(ToVector(bone.Translation) * scale, turn)) < Near * MathF.Max(1, scale.Y);
    }

    /// <summary>The head bone and all under it, in this skeleton (none: it hasn't the head).</summary>
    internal static int[] Tree(hkaPose* pose) {
        var rig = Skeletons.Of(pose);
        if(rig.HeadTree is { } known) return known;
        var bones = pose->Skeleton->Bones;
        var tree = Array.Empty<int>();
        var parents = pose->Skeleton->ParentIndices;
        var head = -1;
        for(var i = 0; i < bones.Length && head < 0; i++) if(bones[i].Name.String == "j_kao") head = i;
        if(head >= 0) {
            var inside = new bool[bones.Length];
            var list = new List<int> { head };
            inside[head] = true;
            for(var i = head + 1; i < bones.Length && i < parents.Length; i++) { int parent = parents[i]; if(parent >= 0 && inside[parent]) { inside[i] = true; list.Add(i); } }
            tree = list.ToArray();
        }
        return rig.HeadTree = tree;
    }

    /// <summary>Not wanted now: what's still as we left it put back as it was (the face's skeleton keeps it otherwise).</summary>
    internal void Back() {
        if(!HiddenHead.Any) return;
        if(Presence.Has(on) && Pose(on, out var skeleton) != null && skeleton != null)
            for(var p = 0; p < skeleton->PartialSkeletonCount; p++) {
                var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
                if(pose == null || pose->Skeleton == null) continue;
                foreach(var index in Tree(pose)) {
                    if(!HiddenHead.Has(pose, index)) continue;
                    var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                    if(bone != null) *bone = HiddenHead.Before(pose, index, *bone);
                }
            }
        HiddenHead.Forget();
    }

    private void Said(bool now) {
        if(now == shrunk) return;
        shrunk = now;
        if(now) Log.Trace("povhead", "head shrunk (the game's first person)");
        else Log.Trace("povhead", "head back");
    }
}

internal sealed partial class Rig {
    internal int[]? HeadTree;                                               // (the head and all under it, none: it hasn't one)
}
