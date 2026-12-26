using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Where a skin is right now. Each of its bones is read once a frame, by whoever asks first, and kept for the rest of it: whoever poses a
/// body after that says so (Forget), or what's asked next is still where it was.</summary>
internal sealed class SkinNow {
    private const int SkinsKept = 4;   // (somebody's at once: the one they have, and those a hold is still on since they changed)

    internal sealed class Kept(List<string> bones) {
        public readonly List<string> Bones = bones;   // (the skin's own list: that's how it's known. Not the skin itself, that would keep it)
        public readonly int[] Frame = Forgotten(bones.Count);
        public readonly Matrix4x4[] Now = new Matrix4x4[bones.Count];   // (each bone's rest-to-now transform)
        public readonly bool[] Found = new bool[bones.Count];
        private static int[] Forgotten(int count) { var all = new int[count]; Array.Fill(all, -1); return all; }
    }

    private readonly Dictionary<nint, List<Kept>> kept = ByAddress.Map<List<Kept>>();
    private (nint Actor, Kept Of)? last;   // (asked for thousands of points in a row)

    /// <summary>What's known of that skin on them.</summary>
    internal Kept Of(nint actor, SkinCloud cloud) {
        if(last is { } had && had.Actor == actor && had.Of.Bones == cloud.BoneNames) return had.Of;
        if(!kept.TryGetValue(actor, out var theirs)) kept[actor] = theirs = new();
        var its = theirs.Find(one => one.Bones == cloud.BoneNames);
        if(its == null) {
            if(theirs.Count == SkinsKept) theirs.RemoveAt(0);
            theirs.Add(its = new(cloud.BoneNames));
        }
        last = (actor, its);
        return its;
    }

    /// <summary>They've been posed since: read again when next asked for.</summary>
    internal void Forget(nint actor) {
        last = null;
        if(kept.TryGetValue(actor, out var theirs)) foreach(var one in theirs) Array.Fill(one.Frame, -1);
    }

    /// <summary>...only that arm of theirs, its hand with it.</summary>
    internal void Forget(nint actor, int side) {
        last = null;
        if(!kept.TryGetValue(actor, out var theirs)) return;
        foreach(var one in theirs)
            for(var slot = 0; slot < one.Bones.Count; slot++) if(ArmOrHandSide(one.Bones[slot]) == side) one.Frame[slot] = -1;
    }

    /// <summary>Their skin's been let go of: nothing's kept of it.</summary>
    internal void Drop(nint actor) {
        last = null;
        kept.Remove(actor);
    }

    // The ghost, worked out before the hands, asks before the legs and the lean have moved the body: a real hand on it then went where the skin would
    // be without them. So what the ghost read is taken back when it's done. (Till it has a SkinNow of its own.)
    private readonly List<nint> asideOf = new();
    private readonly List<(Kept Of, int[] Frame, Matrix4x4[] Now, bool[] Found)> aside = new();

    /// <summary>What's known of them now is put back by PutBack, whatever is asked in between.</summary>
    internal void Keep(nint actor) {
        asideOf.Add(actor);
        if(!kept.TryGetValue(actor, out var theirs)) return;
        // (nothing read this frame yet - as good as always: nothing to copy)
        foreach(var one in theirs)
            if(Array.IndexOf(one.Frame, renderFrame) >= 0) aside.Add((one, (int[])one.Frame.Clone(), (Matrix4x4[])one.Now.Clone(), (bool[])one.Found.Clone()));
    }

    internal void PutBack() {
        foreach(var actor in asideOf) Forget(actor);
        foreach(var (one, frame, now, found) in aside) {
            frame.CopyTo(one.Frame, 0);
            now.CopyTo(one.Now, 0);
            found.CopyTo(one.Found, 0);
        }
        asideOf.Clear();
        aside.Clear();
    }
}
