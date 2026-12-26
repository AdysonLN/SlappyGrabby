using System;
using System.Threading.Tasks;

namespace GrabbySlappy;

// The parts of the drawing in the game's picture that need no game and no graphics card (tests/OverlayGate).

/// <summary>What it's drawn with now, and those done with. One that failed is taken out at once and let go of on another thread: that waits for
/// what's still being made for it, seconds maybe, and it's a frame of the game's that finds out. By one thread at a time (the host's gate).</summary>
/// <param name="handsOff">What of it can't wait, done there and then.</param>
/// <param name="letGo">All the rest of it: another thread.</param>
/// <param name="failed">Either went wrong. Any thread.</param>
internal sealed class OverlaySwap<T>(Action<T> handsOff, Action<T> letGo, Action<Exception> failed) where T : class {
    private Task going = Task.CompletedTask;

    internal T? Now;

    /// <summary>The one there is now is done with. Throws nothing, waits for nothing.</summary>
    internal void Retire() {
        if(Now is not { } old) return;
        Now = null;   // (first: whatever happens, it isn't drawn with again)
        try { handsOff(old); } catch(Exception ex) { failed(ex); }
        var its = Background.Surely("drawing let go of", () => { try { letGo(old); } catch(Exception ex) { failed(ex); } });
        going = going.IsCompleted ? its : Task.WhenAll(going, its);
    }

    /// <summary>(Unloading) waits till all of them are let go of. False: not yet, after that long.</summary>
    internal bool Gone(TimeSpan most) => going.Wait(most);
}

/// <summary>One limit for several waits, one after another: what's left of it.</summary>
internal readonly struct OverlayLimit(TimeSpan most) {
    private readonly long till = Environment.TickCount64 + (long)most.TotalMilliseconds;
    internal TimeSpan Left => TimeSpan.FromMilliseconds(Math.Max(0, till - Environment.TickCount64));
}

internal static class OverlayLayers {
    internal const long FreshFor = 150;   // (ms: what's to be seen is said anew every frame. Older: whoever said it has stopped)

    /// <summary>The first that isn't old.</summary>
    internal static T? First<T>(long now, Func<T, long> at, params ReadOnlySpan<T?> byRank) where T : class {
        foreach(var one in byRank) if(one != null && at(one) > now - FreshFor) return one;
        return null;
    }
}
