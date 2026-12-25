using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What's kept by somebody's address, dropped once they've gone: the game gives the address to somebody else, who'd have it from
/// then on. A field kept so is made here instead of with new(), and that's all there is to it: no sweep of its own needed.
/// Dropped as a phase starts (Presence.cs), on the frame's own thread, never in the middle of a step. What must end more than an entry when
/// somebody goes, or is handed on after, isn't made here: tests/Structure/byaddress.txt says which, and why.
/// No game in here: tests/Presence.</summary>
internal static class ByAddress {
    // (weak: whoever has it says how long it lives)
    private static readonly List<(WeakReference<object> Map, Action<object, Func<nint, bool>> Drop)> all = new();

    internal static Dictionary<nint, TValue> Map<TValue>() => Map<nint, TValue>(who => who);

    /// <param name="about">Whose addresses are in a key: one of them gone, and what's kept by it goes.</param>
    internal static Dictionary<TKey, TValue> Map<TKey, TValue>(params Func<TKey, nint>[] about) where TKey : notnull =>
        Kept(new Dictionary<TKey, TValue>(), (map, gone) => { foreach(var key in map.Keys) if(About(about, key, gone)) map.Remove(key); });

    /// <summary>The same, for what other threads use too.</summary>
    internal static ConcurrentDictionary<nint, TValue> Shared<TValue>() => Shared<nint, TValue>(who => who);
    internal static ConcurrentDictionary<TKey, TValue> Shared<TKey, TValue>(params Func<TKey, nint>[] about) where TKey : notnull =>
        Kept(new ConcurrentDictionary<TKey, TValue>(), (map, gone) => { if(!map.IsEmpty) foreach(var (key, _) in map) if(About(about, key, gone)) map.TryRemove(key, out _); });

    internal static HashSet<nint> Set() => Set<nint>(who => who);
    internal static HashSet<TKey> Set<TKey>(params Func<TKey, nint>[] about) =>
        Kept(new HashSet<TKey>(), (set, gone) => { foreach(var key in set) if(About(about, key, gone)) set.Remove(key); });

    private static bool About<TKey>(Func<TKey, nint>[] about, TKey key, Func<nint, bool> gone) {
        foreach(var of in about) if(gone(of(key))) return true;
        return false;
    }

    private static T Kept<T>(T map, Action<T, Func<nint, bool>> drop) where T : class {
        lock(all) all.Add((new(map), (one, gone) => drop((T)one, gone)));
        return map;
    }

    /// <summary>All that's kept by an address <paramref name="gone"/> says yes to: dropped. One that fails doesn't keep the others from it.</summary>
    internal static void Drop(Func<nint, bool> gone, Action<Exception> failed) {
        lock(all) {
            var dead = false;
            foreach(var (map, drop) in all) {
                if(!map.TryGetTarget(out var one)) { dead = true; continue; }
                // (some are used under a lock on themselves)
                try { lock(one) drop(one, gone); } catch(Exception ex) { failed(ex); }
            }
            if(dead) all.RemoveAll(a => !a.Map.TryGetTarget(out _));
        }
    }
}
