using System;
using System.Collections.Generic;
using Dalamud.Hooking;

namespace GrabbySlappy;

/// <summary>Our hooks on the game's functions: made here and nowhere else (tests/Structure).</summary>
internal static class GameHooks {
    private static volatile bool closed;
    internal static bool Closed => closed;

    /// <summary>Unloading: none made from here on. (The windows and the tick still run for a while, and would make those just given back anew.)</summary>
    internal static void Close() => closed = true;

    // (every one that's there, turned on or not: its name, and how it's given back)
    private static readonly Dictionary<object, (string Name, Action Off)> there = new();
    internal static void Made(object hook, string name, Action off) { lock(there) there[hook] = (name, off); }
    internal static void Gone(object hook) { lock(there) there.Remove(hook); }

    /// <summary>The end of unloading: whatever is still there given back, and said. That should be none - each has its own place in Unload.cs.</summary>
    internal static void GiveBackLeft() {
        (string Name, Action Off)[] left;
        lock(there) { left = new (string, Action)[there.Count]; there.Values.CopyTo(left, 0); }
        foreach(var (name, off) in left) {
            Log.Error($"[hook] {new OurText(name)} was still there at the end of unloading: given back now");
            try { off(); } catch(Exception ex) { Log.Error(ex, $"[hook] {new OurText(name)} couldn't be given back"); }
        }
    }

    /// <summary>A hook on what another thread may be calling right now (we're loaded beside the game's own, the drawing has
    /// its own): the game's function is told to <paramref name="original"/>, for a detour that's run before this returns.</summary>
    internal static Hook<T> Hooked<T>(HookOriginal<T> original, nint address, T detour) where T : Delegate {
        original.Begin(text => Log.Warning($"{new OurText(text)}"));
        try {
            var hook = Interop.HookFromAddress(address, detour);
            original.Set(hook.Original);
            return hook;
        } catch {
            original.Fail();
            throw;
        }
    }
}

/// <summary>One hook of ours: made when it's first wanted, turned on and off, given back. One that couldn't be made is tried again after a
/// while, never off for good.</summary>
/// <param name="name">What it's on, for the log.</param>
internal sealed class GameHook<T>(string name) where T : Delegate {
    private readonly HookOriginal<T> original = new();
    // (the function itself not found: a game update moved it, and looking goes through the whole of the game's program)
    private readonly Retry failed = new(), notFound = new(3600, 3600);
    private Hook<T>? hook;
    private volatile bool on;

    internal bool IsOn => on;
    /// <summary>On, or left alone for now: nothing for Ready to do. (Asked first every frame: what Ready is given is made anew each time.)</summary>
    internal bool Settled(double now) => on || GameHooks.Closed || failed.Rests(now) || notFound.Rests(now);

    /// <summary>The game's own function, for the detour. Null: not known, so without it (HookOriginal.cs). Once known it stays, given back or not:
    /// a call may still be on its way through.</summary>
    internal T? Original => original.Wait();

    /// <summary>On - made first, if it isn't there. False: not now. What went wrong is said, and it's left alone for a while.</summary>
    /// <param name="now">Seconds.</param>
    /// <param name="address">Where the function is. 0: not known yet, which is no failure.</param>
    internal bool Ready(double now, Func<nint> address, T detour) {
        if(Settled(now)) return on;
        nint at = 0;
        if(hook == null) {
            try { at = address(); } catch(Exception ex) { return NotNow(notFound, now, ex); }
            if(at == 0) return false;
        }
        try {
            Make(at, detour);
            On();
            return true;
        } catch(Exception ex) {
            try { Off(); } catch(Exception) { }   // (half made: anew the next time)
            return !GameHooks.Closed && NotNow(failed, now, ex);
        }
    }

    private bool NotNow(Retry which, double now, Exception ex) {
        var wait = which.Failed(now);
        Log.Error(ex, $"[hook] {new OurText(name)} couldn't be hooked, tried again in {wait:0} s");
        return false;
    }

    /// <summary>Made, not on yet. There already: as it is. Throws if it can't be.</summary>
    internal void Make(nint address, T detour) {
        if(hook != null) return;
        if(GameHooks.Closed) throw new InvalidOperationException("unloading: no more hooks");
        hook = GameHooks.Hooked(original, address, detour);
        GameHooks.Made(this, name, Off);
        if(!GameHooks.Closed) return;
        Off();   // (unloading began meanwhile: whoever gives them back may have been by already)
        throw new InvalidOperationException("unloading: no more hooks");
    }

    internal void On() {
        hook!.Enable();
        on = true;
    }

    /// <summary>Off for now, still there.</summary>
    internal void Rest() {
        on = false;
        hook?.Disable();
    }

    /// <summary>Given back. Again: nothing more to do.</summary>
    internal void Off() {
        if(hook is not { } mine) return;
        on = false;
        try { mine.Disable(); } finally {
            mine.Dispose();
            // (gone, also if it couldn't be turned off first: kept, it would be turned on again and again, and none made anew)
            hook = null;
            GameHooks.Gone(this);
        }
    }
}
