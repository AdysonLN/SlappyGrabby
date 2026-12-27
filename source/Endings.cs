using System;
using System.Linq;
using static GrabbySlappy.LeftWhy;

namespace GrabbySlappy;

/// <summary>Everything that ends, when the plugin's unloaded, turned off, or you've logged out. What there is to end, in its order: Unload.cs.</summary>
internal sealed class Endings(Func<LeftWhy, Endings.Stop[]> stops) {
    /// <summary>One thing let go of, stopped or put back, and what for.</summary>
    internal sealed record Stop(string Name, Action Do, params LeftWhy[] For);

    /// <summary>Everything that ends then, in order, each on its own: one that fails doesn't leave a hook or a handler behind in code that's gone.</summary>
    internal void StopAll(LeftWhy why) {
        foreach(var stop in stops(why).Where(s => s.For.Contains(why)))
            try { stop.Do(); } catch(Exception ex) { try { Log.Warning(ex, $"[stop] {why}: '{new OurText(stop.Name)}' failed"); } catch(Exception) { } }
    }

    internal void TurnOffEverything() {
        StopAll(TurnedOff);
        Say("[Slappy & Grabby] Disabled - all interactions stopped and Sync disconnected.");
    }

    /// <summary>Logged out (to the title, a data centre visit...): everything that remembers a character let go of - none of
    /// them are there any more, and after logging in again an old address could be someone else.</summary>
    internal void OnLogout(int type, int code) => StopAll(LoggedOut);

    /// <summary>None of ours left running in code that's gone.</summary>
    internal static void BackgroundEnds() {
        if(Background.Left(TimeSpan.FromSeconds(5)) is { Length: > 0 } left) Log.Warning($"[background] unloading, and still at work: {new OurText(string.Join(", ", left))}");
    }
}
