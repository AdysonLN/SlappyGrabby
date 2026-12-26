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

/// <summary>The game's picture the hooks are for: addresses, compared and never read. (A display mode or a tool that comes between can put another one in its place.)</summary>
/// <param name="Context">The device's own drawing context: another one, another device.</param>
/// <param name="More">The same chain as its newer kind (IDXGISwapChain3), which has one more way to be resized. 0: it's an older one.</param>
/// <param name="Targets">From here on the functions hooked: many chains share theirs.</param>
internal sealed record OverlayChain(nint Context, nint Chain, nint More, nint Targets, nint Shown, nint Resized, nint ResizedMore) {
    internal static readonly OverlayChain None = new(0, 0, 0, 0, 0, 0, 0);

    /// <summary>What was made for this one can't be drawn with on the other.</summary>
    internal bool OtherDevice(OverlayChain than) => Context != than.Context;
    /// <summary>The hooks on this one's functions aren't called by the other.</summary>
    internal bool OtherFunctions(OverlayChain than) =>
        (Targets, Shown, Resized, ResizedMore) != (than.Targets, than.Shown, than.Resized, than.ResizedMore);
}

/// <summary>One limit for several waits, one after another: what's left of it.</summary>
internal readonly struct OverlayLimit(TimeSpan most) {
    private readonly long till = Environment.TickCount64 + (long)most.TotalMilliseconds;
    internal TimeSpan Left => TimeSpan.FromMilliseconds(Math.Max(0, till - Environment.TickCount64));
}
