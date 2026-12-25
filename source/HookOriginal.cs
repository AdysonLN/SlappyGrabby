using System;
using System.Threading;

namespace GrabbySlappy;

/// <summary>
/// The game's own function behind a hook of ours, for one another thread keeps calling. Dalamud turns a hook on for a moment
/// while it's still making it: a call in that moment is in our code before we've been given the hook, and asking the hook for
/// the game's function then crashed the game. It waits here instead. Kept after the hook's gone, too: a call may still be on
/// its way through.
/// </summary>
internal sealed class HookOriginal<T> where T : Delegate {
    private volatile T? original;
    private volatile bool failed;

    /// <summary>The hook's made: this is the game's own.</summary>
    public void Set(T function) => original = function;

    /// <summary>The hook couldn't be made: nobody waits for it.</summary>
    public void Fail() => failed = true;

    /// <summary>The game's own, waited for if the hook's still being made. Null: it couldn't be.</summary>
    public T? Wait() {
        if(original is { } known) return known;
        var spin = new SpinWait();
        while(original == null && !failed) spin.SpinOnce(sleep1Threshold: -1);   // (a moment: never slept through)
        return original;
    }
}
