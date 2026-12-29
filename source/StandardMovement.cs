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

/// <summary>"Legacy" movement switched to standard while there's a reason, and put back once there's none.</summary>
// (how: LentSetting.cs, and what's handed in too)
internal sealed class StandardMovement(Settings settings, Action save, Func<ulong> who, Func<uint?> mode, Action<uint> set, Action<string> say) {
    internal const uint Standard = 0, Legacy = 1;

    private readonly LentSetting lent = new(new(
        // (written down by an older version, without whose: whoever's there first, as it did)
        me => settings.LegacyWasOn && (settings.LegacyWasOnOf.Count == 0 || settings.LegacyWasOnOf.Contains(me)) ? Legacy : null,
        (me, _) => {
            if(!settings.LegacyWasOn) settings.LegacyWasOnOf.Clear();
            if(!settings.LegacyWasOnOf.Contains(me)) settings.LegacyWasOnOf.Add(me);
            settings.LegacyWasOn = true;
            save();
        },
        me => {
            settings.LegacyWasOnOf.Remove(me);
            settings.LegacyWasOn = settings.LegacyWasOnOf.Count > 0;
            save();
            say("[walk] no reason for standard movement any more: legacy movement back on");
        }), Standard, who, new(mode, set));

    /// <summary>(Every frame, the plugin off too.)</summary>
    internal void Tick(double now, StandardWhy why) {
        if(lent.Tick(now, why != StandardWhy.None)) say($"[walk] {why}: legacy movement switched to standard for the while");
    }

    /// <summary>(Turned off, unloading) legacy movement back on now, if it was switched off here.</summary>
    internal void GiveBack() => lent.GiveBack();
}
