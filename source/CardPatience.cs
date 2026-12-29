using System;
using System.Collections.Generic;

namespace SlappyProps;

/// <summary>How long a table waits for those sat at it: the time they've got, and whoever it's gone on without.</summary>
internal sealed class CardPatience {
    /// <summary>Till when it waits for whoever's turn it is, or for the bets. 0: it hasn't begun; no limit: for ever.</summary>
    internal double Till { get; private set; }
    private double from; private readonly Dictionary<string, bool> skipped = new();   // (skipped: whether they've been away from their keyboard since)
    internal void Starts(CardGame g, double now) => (from, Till) = (now, g.Timed ? now + g.Secs : double.PositiveInfinity);
    /// <summary>To another time; 0: it's over, the next one begins afresh.</summary>
    internal void Moves(double till) => Till = till;
    /// <summary>It's all stood still: so much later.</summary>
    internal void Later(double by) { if(Till > 0) { Till += by; from += by; } }
    /// <summary>Whether it's waited at least as long as the shortest turn there is: nobody's skipped sooner, away or not.</summary>
    internal bool Tried(double now) => Till > 0 && now - from >= CardGame.LeastSeconds;

    internal void Skips(string who) => skipped[who] = false;
    /// <summary>They've said themselves whether they're in it.</summary>
    internal void Forgets(string who) => skipped.Remove(who);
    /// <summary>Whether somebody who was skipped has been away from their keyboard, and isn't any more. (Never away: they've to say so)</summary>
    internal bool Back(string who, Func<string, bool> afk) {
        if(!skipped.TryGetValue(who, out var was)) return false; if(afk(who)) { skipped[who] = true; return false; }
        if(was) skipped.Remove(who); return was;
    }
}
