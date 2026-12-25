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
/// asked once a frame, with all the reasons there are. The setting is the character's own, so whose it was is written down too, and it's put back
/// only with them there: done at the title screen, their own settings came in after it, still standard, and the note was gone (#48).
/// No game in here (tests/Movement).</summary>
/// <param name="who">The character that's there (0: none, or not for sure - logging in or out, between areas).</param>
/// <param name="mode">The game's setting as it is (null: it can't be read).</param>
/// <param name="set">...changed.</param>
internal sealed class StandardMovement(Settings settings, Action save, Func<ulong> who, Func<uint?> mode, Action<uint> set, Action<string> say) {
    internal const uint Standard = 0, Legacy = 1;
    internal const double After = 1.5;   // (seconds without a reason first: a lead swap back and forth doesn't flip it each time)

    private ulong lookedAt;      // (there's a reason, and theirs has been seen to: set back to legacy by yourself meanwhile, it stays so)
    private double? nextLook;    // (no reason any more: when it's looked at next)

    /// <summary>(Every frame, the plugin off too.)</summary>
    internal void Tick(double now, StandardWhy why) {
        if(why == StandardWhy.None) lookedAt = 0; else nextLook = null;
        if(why == StandardWhy.None && !settings.LegacyWasOn) { nextLook = null; return; }
        var me = who();
        if(me == 0) { nextLook = null; return; }
        if(why != StandardWhy.None) Switch(me, why);
        else if(!Owed(me)) nextLook = null;
        else if(nextLook is not { } at) nextLook = now + After;
        else if(now >= at) {
            nextLook = now + After;
            // (put back, and still so by the next look: only then it's done)
            if(mode() == Legacy) Done(me); else set(Legacy);
        }
    }

    /// <summary>(Turned off, unloading) legacy movement back on now, if it was switched off here. Not while nobody's there for sure: then it's still
    /// written down, and put back once they are.</summary>
    internal void GiveBack() {
        if(!settings.LegacyWasOn || who() is not (> 0 and var me) || !Owed(me)) return;
        if(mode() != Legacy) set(Legacy);
        if(mode() == Legacy) Done(me);
    }

    private void Switch(ulong me, StandardWhy why) {
        if(lookedAt == me || mode() is not { } now) return;
        lookedAt = me;
        if(now != Legacy) return;
        // (written down first: put back even if the game closes meanwhile)
        if(!settings.LegacyWasOn) settings.LegacyWasOnOf.Clear();
        if(!settings.LegacyWasOnOf.Contains(me)) settings.LegacyWasOnOf.Add(me);
        settings.LegacyWasOn = true;
        save();
        set(Standard);
        say($"[walk] {why}: legacy movement switched to standard for the while");
    }

    /// <summary>Theirs is to be put back. (Written down by an older version, without whose: whoever's there first, as it did.)</summary>
    private bool Owed(ulong me) => settings.LegacyWasOn && (settings.LegacyWasOnOf.Count == 0 || settings.LegacyWasOnOf.Contains(me));

    private void Done(ulong me) {
        settings.LegacyWasOnOf.Remove(me);
        settings.LegacyWasOn = settings.LegacyWasOnOf.Count > 0;
        save();
        nextLook = null;
        say("[walk] no reason for standard movement any more: legacy movement back on");
    }
}
