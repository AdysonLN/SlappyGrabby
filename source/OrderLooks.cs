namespace GrabbySlappy;

/// <summary>When to look who runs before us on the game's render: a look goes through the whole way here, by name. Once a second till there
/// have been ten, and again when another plugin has come or gone; else once a minute - one may also get on it later by itself, turned on in
/// its own settings. No game in here: tests/Garbage.</summary>
internal sealed class OrderLooks {
    internal const int Close = 10;                                  // (looks a second apart)
    internal const long Second = 1000, Seldom = 60000;              // (ms)

    private volatile bool again = true;                             // (any thread)
    private int looked;
    private long at;

    internal void Again() => again = true;

    /// <summary>Look now? (Asked, it counts as looked.)</summary>
    internal bool Due(long now) {
        if(again) (again, looked, at) = (false, 0, now - Second);
        if(now - at < (looked < Close ? Second : Seldom)) return false;
        at = now;
        looked++;
        return true;
    }
}
