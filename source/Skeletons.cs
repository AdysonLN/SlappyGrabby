using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>What's known of a skeleton, by where it is. The game puts the next one where the last one was - another race, another face with
/// as many bones - so where it is and how many bones it has don't tell them apart: how it rests does. Looked at again once a phase
/// (Presence.AsOf), and another one gets a new Rig: whatever was kept on the last goes with it.
/// So nothing's kept by a skeleton's address anywhere else: it's a field of Rig, or holds the Rig it was made for and compares that.</summary>
internal static unsafe partial class Skeletons {
    [ThreadStatic] private static bool inBoneUpdate;   // (inside the bone update, on its thread - the UI may be the same thread)
    internal static bool OnBoneThread => inBoneUpdate;
    internal static void BeginBoneUpdate() => inBoneUpdate = true;
    internal static void EndBoneUpdate() => inBoneUpdate = false;

    private const int Most = 1024;   // (a crowd's: bodies, faces, hair, hats)
    private static readonly ConcurrentDictionary<nint, Rig> known = new();

    internal static int Count => known.Count;

    internal static Rig Of(PoseView pose) => Of(pose.Skeleton);

    internal static Rig Of(hkaSkeleton* skeleton) => FindRig(skeleton, make: true)!;

    internal static Rig? FindRig(hkaSkeleton* skeleton, bool make) {
        var had = known.TryGetValue((nint)skeleton, out var rig);
        if(had && rig!.IsNow(skeleton)) return rig;
        var now = RestPrint.Of(skeleton);
        if(had && rig!.Print == now) { rig.AskedIn = Presence.AsOf; return rig; }
        if(!make) return null;
        if(!had) MakeRoom();
        return known[(nint)skeleton] = new Rig(skeleton, now) { AskedIn = Presence.AsOf };
    }

    /// <summary>Full: the quarter that wasn't asked for the longest goes - never one of this phase, it may be in use.</summary>
    private static void MakeRoom() {
        if(known.Count < Most) return;
        var now = Presence.AsOf;
        foreach(var (at, _) in known.Where(k => k.Value.AskedIn != now).OrderByDescending(k => unchecked(now - k.Value.AskedIn)).Take(Most / 4).ToList()) known.TryRemove(at, out _);
    }
}

/// <summary>What was last written on the bones of a pose, for when the game doesn't pose them again: known by the pose and its skeleton. Another
/// skeleton's pose at the same address starts with nothing. (That what was written is still on the bone is for whoever asks to see.)</summary>
internal sealed unsafe class WrittenOn<T> where T : struct {
    private const int Most = 256;   // (poses)
    private sealed class One { public Rig Rig = null!; public int At; public readonly Dictionary<int, T> Bones = new(); }
    private readonly Dictionary<nint, One> kept = new();

    /// <summary>How many poses have something.</summary>
    internal int Count => kept.Count;

    private Dictionary<int, T>? On(hkaPose* pose) {
        if(!kept.TryGetValue((nint)pose, out var one)) return null;
        if(one.Rig.IsNow(pose->Skeleton) || one.Rig == Skeletons.Of(pose)) return one.Bones;
        kept.Remove((nint)pose);
        return null;
    }

    internal bool TryGetValue(hkaPose* pose, int bone, out T was) {
        if(On(pose) is { } bones) return bones.TryGetValue(bone, out was);
        was = default;
        return false;
    }

    internal T this[hkaPose* pose, int bone] {
        set {
            if(On(pose) is null) {
                if(kept.Count >= Most) MakeRoom();
                kept[(nint)pose] = new One { Rig = Skeletons.Of(pose) };
            }
            var one = kept[(nint)pose];
            one.At = Presence.AsOf;
            one.Bones[bone] = value;
        }
    }

    internal bool Remove(hkaPose* pose, int bone, out T was) {
        was = default;
        return On(pose) is { } bones && bones.Remove(bone, out was);
    }

    /// <summary>Full: the quarter not written on the longest goes.</summary>
    private void MakeRoom() {
        var now = Presence.AsOf;
        foreach(var (pose, _) in kept.OrderByDescending(k => unchecked(now - k.Value.At)).Take(Most / 4).ToList()) kept.Remove(pose);
    }
}

/// <summary>How a skeleton rests, told by a few of its bones: another one's differ, even with as many at the same place.</summary>
internal readonly unsafe record struct RestPrint(int Count, nint Bones, nint Rest, nint Parents, int Some) {
    private const int Looked = 16;

    internal static RestPrint Of(hkaSkeleton* skeleton) {
        var count = Math.Min(skeleton->Bones.Length, Math.Min(skeleton->ReferencePose.Length, skeleton->ParentIndices.Length));
        var some = new HashCode();
        // (spread over all of them, the last one too)
        for(var k = 0; k < Looked && count > 0; k++) {
            var i = (int)((long)k * (count - 1) / (Looked - 1));
            some.AddBytes(MemoryMarshal.AsBytes(new ReadOnlySpan<FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf>(skeleton->ReferencePose.Data + i, 1)));
            some.Add(skeleton->ParentIndices.Data[i]);
            some.Add((nint)skeleton->Bones.Data[i].Name.StringAndFlag);
        }
        return new(skeleton->Bones.Length, (nint)skeleton->Bones.Data, (nint)skeleton->ReferencePose.Data, (nint)skeleton->ParentIndices.Data, some.ToHashCode());
    }

    /// <summary>What's told without looking at a bone: nearly always enough to see that it's another one.</summary>
    internal bool Near(hkaSkeleton* skeleton) =>
        Count == skeleton->Bones.Length && Bones == (nint)skeleton->Bones.Data && Rest == (nint)skeleton->ReferencePose.Data && Parents == (nint)skeleton->ParentIndices.Data;
}

/// <summary>One skeleton, and all that was found out about it. Each file adds what it keeps (at its end), made when it's first asked for and
/// put in place whole: null, not looked for yet. The same Rig, the same skeleton; another one is never the same Rig.</summary>
internal sealed unsafe partial class Rig(hkaSkeleton* at, RestPrint print) {
    internal readonly hkaSkeleton* At = at;
    internal readonly RestPrint Print = print;
    internal int AskedIn;                          // (Presence.AsOf, when last seen to be this one)
    internal SlappyProps.RaceSeat? RaceSeat;                 // (sat in a kart: worked out once for each skeleton)

    /// <summary>Already seen this phase to be what's there. (No: ask Skeletons.Of.)</summary>
    internal bool IsNow(hkaSkeleton* skeleton) => At == skeleton && AskedIn == Presence.AsOf && Print.Near(skeleton);

    private Dictionary<string, int>? names;

    /// <summary>Every bone's name and its index: the first of two with the same name.</summary>
    internal Dictionary<string, int> Names {
        get {
            if(names is { } made) return made;
            var bones = At->Bones;
            made = new Dictionary<string, int>(bones.Length, StringComparer.Ordinal);
            for(var i = 0; i < bones.Length; i++) if(bones[i].Name.String is { } name) made.TryAdd(name, i);
            return names = made;
        }
    }
}
