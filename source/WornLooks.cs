using System;
using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>What everybody's drawn with, looked at for whoever asks: each one once in half a second, and two of them in a frame. It goes over every
/// model somebody wears, and in a crowd everybody was asked for in the same frame. Asked for past that: as it was last seen, and looked at in one of
/// the next frames. The game's own thread. No game in here (tests/SkinKeeper).</summary>
/// <param name="look">Looks at one. Empty: they aren't there.</param>
/// <param name="now">Milliseconds.</param>
/// <param name="number">Which one it is that's at an address: another number, another one. 0: can't be told (Presence.Number).</param>
/// <param name="known">Where it's kept, by address: dropped with who was there (ByAddress.cs).</param>
internal sealed class WornLooks(Func<nint, string> look, Func<long> now, Func<nint, uint> number, Dictionary<nint, (string Worn, long At, uint Number)> known) {
    internal const long FreshMs = 500;
    internal const int AFrame = 2;

    private readonly Queue<nint> late = new();   // (asked for with no look left: first in, first looked at - in a big crowd the same few had them all)
    private int left = AFrame;

    /// <summary>What they're drawn with, half a second old at most - older if there was no look left. Null: not looked at yet.</summary>
    internal string? Of(nint who) {
        var had = Seen(who, out var last);
        if(had && now() - last.At < FreshMs) return last.Worn;
        if(left > 0) return Look(who);
        if(!late.Contains(who)) late.Enqueue(who);
        return had ? last.Worn : null;
    }

    /// <summary>As they were last looked at. Somebody else at the address by now: not looked at yet.</summary>
    private bool Seen(nint who, out (string Worn, long At, uint Number) last) {
        if(!known.TryGetValue(who, out last)) return false;
        var its = number(who);
        if(its == 0 || its == last.Number) return true;
        if(last.Number != 0) return false;
        known[who] = last with { Number = its };   // (come since the phase began, as they were looked at)
        return true;
    }

    /// <summary>The same as it is this moment.</summary>
    internal string Look(nint who) {
        left--;
        var worn = look(who);
        // (the same words again: the same string, so that comparing them all day costs nothing)
        if(known.TryGetValue(who, out var last) && last.Worn == worn) worn = last.Worn;
        ByAddress.MakeRoom(known, 256, who);
        known[who] = (worn, now(), number(who));
        return worn;
    }

    /// <summary>Each frame: its looks. One for those who came too late in the frames before.</summary>
    internal void Frame() {
        left = AFrame;
        while(left == AFrame && late.TryDequeue(out var who)) if(!Seen(who, out var last) || now() - last.At >= FreshMs) Look(who);
    }
}
