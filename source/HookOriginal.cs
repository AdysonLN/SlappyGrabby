using System;
using System.Threading;

namespace GrabbySlappy;

/// <summary>
/// The game's own function behind a hook of ours, for one another thread keeps calling. Dalamud turns a hook on for a moment
/// while it's still making it: a call in that moment is in our code before we've been given the hook, and asking the hook for
/// the game's function then crashed the game. It waits here instead - a moment, never for good: what calls has to do without
/// the game's own then (null). Kept after the hook's gone, too: a call may still be on its way through.
/// </summary>
internal sealed class HookOriginal<T> where T : Delegate {
    /// <summary>(ms) The longest the game is kept waiting for a hook that's being made - all its calls together.</summary>
    internal const int MostWait = 2000;

    private volatile T? original;
    private volatile bool failed;
    private volatile int maker;    // (the thread that's making the hook - 0: none is)
    private long waitingSince;     // (when the first call began to wait - 0: none has)
    private int said;
    private volatile Action<string>? say;

    /// <summary>The hook's being made from here on, by this thread. (Again, after one that failed or was taken off: fine.)
    /// <paramref name="tell"/>: told once if it takes too long.</summary>
    public void Begin(Action<string> tell) {
        say = tell;
        Volatile.Write(ref waitingSince, 0);
        Volatile.Write(ref said, 0);
        maker = Environment.CurrentManagedThreadId;
        failed = false;
    }

    /// <summary>The hook's made: this is the game's own.</summary>
    public void Set(T function) {
        original = function;
        maker = 0;
    }

    /// <summary>The hook couldn't be made: nobody waits for it.</summary>
    public void Fail() {
        failed = true;
        maker = 0;
    }

    /// <summary>The game's own, waited for if the hook's still being made. Null: it couldn't be, it takes too long, or this is
    /// the thread that's making it (which would wait for itself).</summary>
    public T? Wait() {
        if(original is { } known) return known;
        if(maker == Environment.CurrentManagedThreadId) return null;
        var now = Environment.TickCount64;
        var since = Interlocked.CompareExchange(ref waitingSince, now, 0);
        if(since == 0) since = now;
        var spin = new SpinWait();
        while(original == null && !failed) {
            if(Environment.TickCount64 - since >= MostWait) {
                if(Interlocked.Exchange(ref said, 1) == 0) say?.Invoke($"[hook] {typeof(T).Name}: the game's own function isn't known after {MostWait / 1000} s - left out till it is");
                break;
            }
            spin.SpinOnce(sleep1Threshold: -1);   // (a moment: never slept through)
        }
        return original;
    }
}
