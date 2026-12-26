namespace GrabbySlappy;

/// <summary>One DPS going: whose (<paramref name="From"/>: the shaft's - or whoever's touched by that hand, licked by that mouth) into whose spot
/// (<paramref name="On"/>: the hand's, the mouth's owner).</summary>
/// <param name="Which">The spot, by the numbers below. They're sent and saved: never others.</param>
/// <param name="Anal">A mouth or a hand that's on the butthole.</param>
/// <param name="Finger">A posed hand said to finger, whatever the body has.</param>
internal readonly record struct DpsLink(nint From, nint On, int Which, DpsHole Hole, bool Anal = false, bool Finger = false) {
    internal const int Pussy = 0, Butthole = 1, Mouth = 2, LeftHand = 3, RightHand = 4, Tits = 5;

    internal bool ByHand => Hand(Which);
    internal static bool Hand(int which) => which is LeftHand or RightHand;
    internal bool Has(nint who) => From == who || On == who;
    internal void Deconstruct(out nint from, out nint on, out int which, out DpsHole hole) => (from, on, which, hole) = (From, On, Which, Hole);
}

/// <summary>Every DPS going, and what's asked of them. Never changed once made: made anew by UpdateDps (Dps.cs) when one has, kept by nobody past
/// its frame. No game in here (tests/Scene).</summary>
internal sealed class DpsLinks : Fact<DpsLink> {
    internal static readonly DpsLinks None = new([]);
    /// <summary>One of them gone, or their yes, this long (s): it's over. Less is a redraw, or the sync.</summary>
    internal const double GraceSeconds = 6;
    private DpsLinks(DpsLink[] all) : base(all) { }
    internal static DpsLinks Of(DpsLinks was, System.Collections.Generic.List<DpsLink>? now) => was.Same(now) ? was : now is { Count: > 0 } ? new(now.ToArray()) : None;

    /// <summary>In one, on either side.</summary>
    /// <param name="hands">One into a hand too.</param>
    internal bool Has(nint who, bool hands = true) {
        foreach(var d in All) if(d.Has(who) && (hands || !d.ByHand)) return true;
        return false;
    }

    /// <summary>In one with anybody but that one (themselves: with somebody else at all).</summary>
    internal bool HasOther(nint who, nint than) {
        foreach(var d in All) if((d.From == who && d.On != than) || (d.On == who && d.From != than)) return true;
        return false;
    }

    /// <summary>These two with each other, either way round.</summary>
    internal bool Between(nint one, nint other) {
        foreach(var d in All) if((d.From == one && d.On == other) || (d.From == other && d.On == one)) return true;
        return false;
    }

    /// <summary>Whoever they're in one with: the first of them. 0: nobody.</summary>
    internal nint With(nint who) {
        foreach(var d in All) { if(d.From == who) return d.On; if(d.On == who) return d.From; }
        return 0;
    }

    /// <summary>Theirs is in somebody's spot, hand or mouth.</summary>
    internal bool Gives(nint who) {
        foreach(var d in All) if(d.From == who) return true;
        return false;
    }

    internal bool Gives(nint who, int which) {
        foreach(var d in All) if(d.From == who && d.Which == which) return true;
        return false;
    }

    /// <summary>Something's in that spot of theirs (a hand: theirs is on somebody).</summary>
    internal bool Takes(nint who, int which) {
        foreach(var d in All) if(d.On == who && d.Which == which) return true;
        return false;
    }

    /// <summary>One into such a spot, whoever's.</summary>
    internal bool Into(int which) {
        foreach(var d in All) if(d.Which == which) return true;
        return false;
    }

    /// <summary>That mouth or hand is on the butthole.</summary>
    internal bool Anal(nint from, nint on, int which) {
        foreach(var d in All) if(d.Anal && d.From == from && d.On == on && d.Which == which) return true;
        return false;
    }

    /// <summary>That posed hand was said to finger.</summary>
    internal bool Finger(nint from, nint on, int which) {
        foreach(var d in All) if(d.Finger && d.From == from && d.On == on && d.Which == which) return true;
        return false;
    }

    /// <summary>The others, that one ended.</summary>
    internal DpsLinks Without(DpsLink one) => new(System.Array.FindAll(All, d => d != one));
}
