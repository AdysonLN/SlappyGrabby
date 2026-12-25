using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

/// <summary>Something that failed: left alone for a while, then tried again - twice as long after each time in a row, up to the longest, never for
/// good. A minute without failing: the first wait again. Seconds, by whatever clock it's asked with. No game in here (tests/FilesAhead).</summary>
internal sealed class Retry(double first = 5, double longest = 60) {
    internal const double GoodAgainAfter = 60;
    private double wait, till = double.NegativeInfinity;

    internal bool Rests(double now) => now < till;

    /// <summary>For how long it's left alone now. (Failed again while it is: that's the same time.)</summary>
    internal double Failed(double now) {
        if(Rests(now)) return wait;
        wait = Forgotten(now) ? first : Math.Min(wait * 2, longest);
        till = now + wait;
        return wait;
    }

    internal bool Forgotten(double now) => now - till >= GoodAgainAfter;
}

/// <summary>The same for several, each on its own.</summary>
internal sealed class Retries<T> where T : notnull {
    private readonly Dictionary<T, Retry> failed = new();
    internal int Count => failed.Count;

    internal bool Rests(T one, double now) => failed.TryGetValue(one, out var its) && its.Rests(now);

    internal double Failed(T one, double now) {
        foreach(var old in failed.Where(f => f.Value.Forgotten(now)).Select(f => f.Key).ToArray()) failed.Remove(old);
        if(!failed.TryGetValue(one, out var its)) failed[one] = its = new Retry();
        return its.Failed(now);
    }
}

internal static class ReadOnce {
    /// <summary>Read the first time it's asked for, and kept. One that can't be read is bad, and only that one: nothing from then on, said once.</summary>
    internal static T? Of<T>(Dictionary<string, T> kept, string name, Func<string, T?> read, Action<Exception> bad) where T : class {
        if(kept.TryGetValue(name, out var known)) return known;
        T? made = null;
        try { made = read(name); } catch(Exception ex) { bad(ex); }
        kept[name] = made!;
        return made;
    }
}
