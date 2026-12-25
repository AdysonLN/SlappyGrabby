using System;

namespace GrabbySlappy;

/// <summary>What the game's "standard" movement is needed for just now.</summary>
[Flags]
internal enum StandardWhy {
    None = 0,
    Following = 1,   // (legacy moves you by the camera - zoomed in / first person / looking away, following went all over)
    Carrying = 2,
    Phone = 4,       // (legacy turns you to the camera, the selfie camera with you)
    Fight = 8,       // (you back off still facing them, instead of turning your back)
}

/// <summary>"Legacy" movement switched to standard while there's a reason, and put back once there's none. The only one who does either:
/// asked once a frame, with all the reasons there are. No game in here (tests/Movement).</summary>
/// <param name="mode">The game's setting as it is (null: it can't be read).</param>
/// <param name="set">...changed.</param>
internal sealed class StandardMovement(Settings settings, Action save, Func<uint?> mode, Action<uint> set, Action<string> say) {
    internal const uint Standard = 0, Legacy = 1;
    internal const double After = 1.5;   // (seconds without a reason first: a lead swap back and forth doesn't flip it each time)

    private double? free;   // (no reason any more: since when)

    /// <summary>(Every frame.)</summary>
    internal void Tick(double now, StandardWhy why) {
        if(why != StandardWhy.None) {
            free = null;
            if(settings.LegacyWasOn || mode() != Legacy) return;
            settings.LegacyWasOn = true;   // (saved: put back even if the game closes meanwhile)
            save();
            set(Standard);
            say($"[walk] {why}: legacy movement switched to standard for the while");
            return;
        }
        if(!settings.LegacyWasOn) return;
        free ??= now;
        if(now - free >= After) GiveBack();
    }

    /// <summary>Legacy movement back on, if it was switched off here.</summary>
    internal void GiveBack() {
        if(!settings.LegacyWasOn) return;
        set(Legacy);
        settings.LegacyWasOn = false;
        save();
        say("[walk] no reason for standard movement any more: legacy movement back on");
    }
}
