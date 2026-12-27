using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

/// <summary>Lists, sets, maps and arrays lent for the length of a block, empty, and lent again after it: what's worked out every frame needs
/// them for a moment only, and new ones each time are what the garbage collector stops the game for. One that's kept past the block - in a
/// field, in what's given back, by a task - has to be a new one. Each thread has its own.
///     using var lent = Spare.List(out List&lt;nint&gt; posed);
/// No game in here: tests/Garbage.</summary>
internal static class Spare {
    private const int Most = 16;                                    // (of a kind, a thread: past that they're let go of)

    internal static Lent<List<T>> List<T>(out List<T> list) => new(list = Pool<List<T>>.Take() ?? new(), static l => l.Clear());
    /// <summary>With these in it: gone through while the ones they're from change.</summary>
    internal static Lent<List<T>> List<T>(IEnumerable<T> of, out List<T> list) {
        var lent = List(out list);
        list.AddRange(of);
        return lent;
    }
    internal static Lent<HashSet<T>> Set<T>(out HashSet<T> set) => new(set = Pool<HashSet<T>>.Take() ?? new(), static s => s.Clear());
    internal static Lent<Dictionary<TKey, T>> Map<TKey, T>(out Dictionary<TKey, T> map) where TKey : notnull => new(map = Pool<Dictionary<TKey, T>>.Take() ?? new(), static m => m.Clear());

    /// <summary>A map of lists, each lent with it: <see cref="Under"/> gives the one a key has.</summary>
    internal static Lent<Dictionary<TKey, List<T>>> Lists<TKey, T>(out Dictionary<TKey, List<T>> map) where TKey : notnull => new(map = Pool<Dictionary<TKey, List<T>>>.Take() ?? new(), static m => Empty(m));
    /// <summary>...one that's somebody's own: its lists given back, to be filled anew.</summary>
    internal static void Empty<TKey, T>(Dictionary<TKey, List<T>> map) where TKey : notnull {
        foreach(var list in map.Values) { list.Clear(); Pool<List<T>>.Back(list); }
        map.Clear();
    }
    internal static List<T> Under<TKey, T>(Dictionary<TKey, List<T>> lists, TKey key) where TKey : notnull =>
        lists.TryGetValue(key, out var list) ? list : lists[key] = Pool<List<T>>.Take() ?? new();

    /// <summary>One of exactly that length, nothing in it.</summary>
    internal static LentArray<T> Array<T>(int length, out T[] array) {
        array = Arrays<T>.Take(length);
        return new(array);
    }

    /// <summary>What's in the list, as an array others keep: the one from before while that has the same in it.</summary>
    internal static T[] Same<T>(T[] was, List<T> now) => was.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(now)) ? was : now.ToArray();

    /// <summary>...a set and a map others keep: the same, whatever the order.</summary>
    internal static HashSet<T> Same<T>(HashSet<T> was, HashSet<T> now) => was.SetEquals(now) ? was : new(now);
    internal static Dictionary<TKey, T> Same<TKey, T>(Dictionary<TKey, T> was, Dictionary<TKey, T> now) where TKey : notnull {
        if(was.Count != now.Count) return new(now);
        foreach(var (key, one) in now) if(!was.TryGetValue(key, out var had) || !EqualityComparer<T>.Default.Equals(had, one)) return new(now);
        return was;
    }

    private static class Pool<TOne> where TOne : class {
        [ThreadStatic] private static Stack<TOne>? free;
        internal static TOne? Take() => free is { Count: > 0 } some ? some.Pop() : null;
        internal static void Back(TOne one) { if((free ??= new()).Count < Most) free.Push(one); }
    }

    private static class Arrays<T> {
        [ThreadStatic] private static Dictionary<int, Stack<T[]>>? free;
        internal static T[] Take(int length) => length == 0 ? [] : free != null && free.TryGetValue(length, out var some) && some.Count > 0 ? some.Pop() : new T[length];
        internal static void Back(T[] one) {
            if(one.Length == 0) return;
            System.Array.Clear(one);
            free ??= new();
            if(!free.TryGetValue(one.Length, out var some)) {
                if(free.Count >= 64) free.Clear();                  // (lengths nobody asks for any more)
                free[one.Length] = some = new();
            }
            if(some.Count < Most) some.Push(one);
        }
    }

    internal readonly struct Lent<TOne>(TOne one, Action<TOne> empty) : IDisposable where TOne : class {
        public void Dispose() { empty(one); Pool<TOne>.Back(one); }
    }
    internal readonly struct LentArray<T>(T[] one) : IDisposable {
        public void Dispose() => Arrays<T>.Back(one);
    }
}
