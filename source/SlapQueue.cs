namespace GrabbySlappy;

/// <summary>Slap fights: which click goes when. Each hand waits only for its own last slap to land, never for the other's. A click while that
/// one's still on its way isn't lost: it goes as it lands. One waits per hand, more than an arm can keep up with are dropped.</summary>
internal sealed class SlapQueue {
    /// <summary>Longer than any swing takes to land (s): a click that has waited longer isn't meant any more.</summary>
    internal const double WaitMost = .6;
    /// <summary>Without a hand to swing (s): no quicker than one would.</summary>
    internal const double Gap = .28;

    /// <summary>A click as it was made: on what, with which hand (0 left, 1 right; a pair: both), exactly where, by whom, and what the hands had then.
    /// Brief: a hand there and gone again, meant as a slap - by hand or not at all.</summary>
    internal sealed record Click(Plugin.Target Target, Plugin.Target? Pair, int Side, int Vertex, SurfaceHit Hit, bool Brief, nint By, double At,
        Plugin.HandHold? Left, Plugin.HandHold? Right) {
        public bool Needs(int side) => Pair != null || Side == side;
        public Plugin.HandHold? Had(int side) => side == 0 ? Left : Right;
    }

    private readonly Click?[] waiting = new Click?[2];
    private readonly double[] nextAt = new double[2];

    public Click? Waiting(int side) => waiting[side];

    /// <summary>True: not now - kept till its hand's free, or dropped, with one waiting there already.
    /// <paramref name="swinging"/>: the hands whose slap hasn't landed yet (1 left, 2 right).</summary>
    public bool Waits(Click click, int swinging, double now) {
        if(waiting[click.Side] == null && !Busy(click, swinging, now)) return false;
        waiting[click.Side] ??= click;
        return true;
    }

    /// <summary>The one waiting with that hand, if it goes now - it's off the list then. <paramref name="meant"/>: it still may.</summary>
    public Click? Next(int side, int swinging, bool meant, double now) {
        if(waiting[side] is not { } click) return null;
        if(!meant || now - click.At > WaitMost) { waiting[side] = null; return null; }
        if(Busy(click, swinging, now)) return null;
        waiting[side] = null;
        return click;
    }

    /// <summary>It went without a hand.</summary>
    public void Handless(Click click, double now) {
        for(var side = 0; side < 2; side++) if(click.Needs(side)) nextAt[side] = now + Gap;
    }

    public void Clear() => waiting[0] = waiting[1] = null;

    private bool Busy(Click click, int swinging, double now) {
        for(var side = 0; side < 2; side++) if(click.Needs(side) && ((swinging >> side & 1) != 0 || now < nextAt[side])) return true;
        return false;
    }
}