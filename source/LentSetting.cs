using System;

namespace GrabbySlappy;

/// <summary>One of the game's own settings, on something else while there's a reason, and put back once there's none.</summary>
// The only one who does either: asked once a frame, with all the reasons there are. The setting is the character's own, so whose it was is written
// down too, and it's put back only with them there: done at the title screen, their own settings came in after it, still switched, and the note was
// gone (#48). No game in here (tests/Movement).
/// <param name="lent">What it's switched to.</param>
/// <param name="who">The character that's there (0: none, or not for sure - logging in or out, between areas).</param>
internal sealed class LentSetting(LentSetting.Notes notes, uint lent, Func<ulong> who, LentSetting.Game game) {
    /// <param name="Value">The setting as it is (null: it can't be read).</param>
    /// <param name="Set">...changed.</param>
    internal readonly record struct Game(Func<uint?> Value, Action<uint> Set);

    /// <summary>What's written down in the plugin's settings: put back even if the game closes meanwhile.</summary>
    /// <param name="Of">Theirs, as it was. Null: nothing's to be put back.</param>
    internal readonly record struct Notes(Func<ulong, uint?> Of, Action<ulong, uint> Write, Action<ulong> Done);

    internal const double After = 1.5;   // (seconds without a reason first: a lead swap back and forth doesn't flip it each time)

    private ulong lookedAt;      // (there's a reason, and theirs has been seen to: changed by yourself meanwhile, it stays so)
    private double? nextLook;    // (no reason any more: when it's looked at next)

    /// <summary>(Every frame, the plugin off too.) True: it's only now been switched.</summary>
    internal bool Tick(double now, bool reason) {
        if(!reason) lookedAt = 0; else nextLook = null;
        var me = who();
        if(me == 0) { nextLook = null; return false; }
        if(reason) return Switch(me);
        if(notes.Of(me) is not { } was) nextLook = null;
        else if(nextLook is not { } at) nextLook = now + After;
        else if(now >= at) {
            nextLook = now + After;
            // (put back, and still so by the next look: only then it's done. Something else again: your own doing)
            if(game.Value() is { } its && its != lent) { notes.Done(me); nextLook = null; } else game.Set(was);
        }
        return false;
    }

    /// <summary>(Turned off, unloading) as it was, now. Not while nobody's there for sure: then it's still written down, and put back once they are.</summary>
    internal void GiveBack() {
        if(who() is not (> 0 and var me) || notes.Of(me) is not { } was) return;
        if(game.Value() is not { } its || its == lent) game.Set(was);
        if(game.Value() is { } now && now != lent) notes.Done(me);
    }

    private bool Switch(ulong me) {
        if(lookedAt == me || game.Value() is not { } now) return false;
        lookedAt = me;
        if(now == lent) return false;
        notes.Write(me, now);   // (first)
        game.Set(lent);
        return true;
    }
}
