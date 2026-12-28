using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Things made once and had again by their key, the last so many: past that the one nobody's asked for the longest goes, never
/// all of them. Any thread's. No game in here: tests/Fluids.</summary>
internal sealed class Newest<TKey, T>(int most) where TKey : notnull {
    private readonly Dictionary<TKey, (T One, long Asked)> kept = new();
    private long asked;

    internal T Get(TKey key, Func<TKey, T> make) {
        lock(kept) {
            var one = kept.TryGetValue(key, out var had) ? had.One : make(key);
            if(kept.Count >= most && !kept.ContainsKey(key)) {
                var (oldest, since) = (key, long.MaxValue);
                foreach(var (k, v) in kept) if(v.Asked < since) (oldest, since) = (k, v.Asked);
                kept.Remove(oldest);
            }
            kept[key] = (one, ++asked);
            return one;
        }
    }
}
