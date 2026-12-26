using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GrabbySlappy;

/// <summary>Files written (and read, hashed, looked for) off the game's thread, one lot after another: two never at the same one. No game in here (tests/FilesAhead).</summary>
/// <param name="name">Whose they are, for Background.</param>
internal sealed class FilesAhead(string name = "files") {
    private readonly object one = new();
    private Task last = Task.CompletedTask;
    private volatile bool stopped;

    /// <summary>A cancelled one, once it's unloading: it's not there and won't be.</summary>
    internal Task<T> Later<T>(Func<T> work) {
        lock(one) {
            var made = Background.Run(name, _ => stopped ? throw new OperationCanceledException("unloading") : work(), last);
            if(!made.IsCanceled) last = made;   // (not begun at all: what's written after it still waits for the one before)
            return made;
        }
    }

    /// <summary>What someone made and would miss: written also when it's unloading by then. (Asked for after that: at once.)</summary>
    internal Task Surely(Action work) {
        lock(one) {
            if(!stopped) return last = Background.Surely(name, work, last);
        }
        work();
        return Task.CompletedTask;
    }

    /// <summary>(Unloading) what's begun ends, and what's to be written for sure; nothing else does. False: it's still at it.</summary>
    internal bool Stop(TimeSpan wait) {
        stopped = true;
        try { return last.Wait(wait); } catch(AggregateException) { return true; }
    }
}

/// <summary>What's asked for every frame till it's there, by name. (All on the game's thread, but what's done.) Nobody asks any more - they've gone, or want
/// something else: it's let go of.</summary>
internal sealed class AskedAhead<T>(FilesAhead files) where T : class {
    private readonly Dictionary<string, (Task<T> Work, double AskedAt)> asked = new();
    internal int Count => asked.Count;
    internal bool Has(string name) => asked.ContainsKey(name);
    internal string[] Names() => [.. asked.Keys];

    /// <summary>Null: not yet. begin: only the first time, on this thread - what it needs that others change is taken there, what it gives back is what's
    /// done off it. What went wrong is thrown here, once: asked again, it's done again.</summary>
    internal T? Take(string name, double now, Func<Func<T>> begin) {
        var work = asked.TryGetValue(name, out var its) ? its.Work : files.Later(begin());
        if(!work.IsCompleted) { asked[name] = (work, now); return null; }
        asked.Remove(name);
        return work.IsCanceled ? null : work.GetAwaiter().GetResult();   // (unloading: it isn't there, and nothing's wrong)
    }

    /// <summary>Those it goes for would come out another way now.</summary>
    internal void Drop(Predicate<string> which) { foreach(var name in new List<string>(asked.Keys)) if(which(name)) asked.Remove(name); }

    internal void Tidy(double now, double after) {
        if(asked.Count > 0) foreach(var (name, its) in new List<KeyValuePair<string, (Task<T> Work, double AskedAt)>>(asked)) if(now - its.AskedAt > after) asked.Remove(name);
    }
}
