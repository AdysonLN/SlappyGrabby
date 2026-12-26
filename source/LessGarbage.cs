using System;
using System.Collections.Generic;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Less garbage in the bone update: the same work, without new sets and arrays for each go. Garbage is cleared by stopping
// every plugin at once, so what's made each frame comes back as a hitch now and then - worse on a slow processor.
// (Bones' names put together where they're asked for ($"j_te_{side}") were tried without the strings too, three ways: each
// took longer than making the string. Left as they are.)
public sealed partial class Plugin {
    // ---- the hands' sets, one after another (yours, your pairs', the ghost's) - handed back emptied, used again

    private readonly Stack<HashSet<int>> spareSets = new();
    private readonly Stack<Dictionary<int, hkQsTransformf>> spareStarts = new();
    internal HashSet<int> SpareSet() => spareSets.TryPop(out var set) ? set : new HashSet<int>();
    internal Dictionary<int, hkQsTransformf> SpareStarts() => spareStarts.TryPop(out var starts) ? starts : new Dictionary<int, hkQsTransformf>();
    internal void HandBack(HashSet<int> set) { set.Clear(); if(spareSets.Count < 16) spareSets.Push(set); }
    internal void HandBack(Dictionary<int, hkQsTransformf> starts) { starts.Clear(); if(spareStarts.Count < 16) spareStarts.Push(starts); }

    /// <summary>A few arrays taken in turn: what was given out the last few times is left as it is (last frame's is still
    /// read while this frame's is written), an older one is written over. The count changed: new ones.</summary>
    internal sealed class Turns<T> {
        private readonly T[]?[] kept = new T[]?[4];
        private int at;
        public T[] Next(int length) {
            at = (at + 1) % kept.Length;
            return kept[at] is { } had && had.Length == length ? had : kept[at] = new T[length];
        }
    }
}
