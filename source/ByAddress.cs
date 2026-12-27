using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What's kept by somebody's address, dropped once they've gone: the game gives the address to somebody else, who'd have it from
/// then on. A field kept so is made here instead of with new(), and that's all there is to it: no sweep of its own needed.
/// Dropped as a phase starts (Presence.cs), on the frame's own thread, never in the middle of a step: at logout everything, a loose model's as it
/// is let go of. Whoever leaves, or stays behind in another zone, only while <see cref="Presence.Acts"/> is on, and it is off: till then ask
/// Presence.Has or compare Presence.Number before what's kept is used. What must end more than an entry when somebody goes, or is handed on after,
/// isn't made here: tests/Structure/byaddress.txt says which, and why.</summary>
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

    // ---- how many

    /// <summary>Room for one more, <paramref name="next"/>: with <paramref name="most"/> of them already, those who aren't here any more are let
    /// go of. Never everyone: with more people about than there was room for, all of it was thrown away and made again, for each of them,
    /// every frame - a hole snapped shut, a jiggle started over, a bend went on twice.</summary>
    internal static void MakeRoom<T>(IDictionary<nint, T> kept, int most, nint next = 0) => MakeRoom(kept, most, next, who => Presence.Has(who));

    internal static void MakeRoom<TOther, T>(IDictionary<(nint, TOther), T> kept, int most, (nint, TOther) next = default) =>
        MakeRoom(kept, most, next, key => Presence.Has(key.Item1));

    /// <summary>(Two people's: one of them gone, and it goes.)</summary>
    internal static void MakeRoom<T>(IDictionary<(nint, nint), T> kept, int most, (nint, nint) next = default) =>
        MakeRoom(kept, most, next, key => Presence.Has(key.Item1) && Presence.Has(key.Item2));

    private static void MakeRoom<TKey, T>(IDictionary<TKey, T> kept, int most, TKey next, Func<TKey, bool> here) {
        if(kept.Count < most || kept.ContainsKey(next)) return;
        foreach(var key in new List<TKey>(kept.Keys)) if(!here(key)) kept.Remove(key);
        if(kept.Count >= Math.Max(most * 4, 1024)) kept.Clear();   // (more than there can be: something's wrong with it)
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
