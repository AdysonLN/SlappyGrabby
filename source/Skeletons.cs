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
internal static unsafe class Skeletons {
    private const int Most = 1024;   // (a crowd's: bodies, faces, hair, hats)
    private static readonly ConcurrentDictionary<nint, Rig> known = new();

    internal static int Count => known.Count;

    internal static Rig Of(hkaPose* pose) => Of(pose->Skeleton);

    internal static Rig Of(hkaSkeleton* skeleton) {
        var had = known.TryGetValue((nint)skeleton, out var rig);
        if(had && rig!.IsNow(skeleton)) return rig;
        var now = RestPrint.Of(skeleton);
        if(had && rig!.Print == now) { rig.AskedIn = Presence.AsOf; return rig; }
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
