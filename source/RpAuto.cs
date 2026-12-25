using System;
using System.Collections.Generic;
using SlappyProps;

namespace GrabbySlappy;

// Puffed on by itself, now and then: the way someone does who's got one in their hand and isn't thinking of it. One in each
// hand: first the one, then the other.
public sealed partial class Plugin {
    private double rpAutoAt;                               // (the next one; 0: not said yet)
    private long rpAutoLast;                               // (whose turn it was)
    private bool rpAutoSoon;                               // (one just turned on: not long till its first)

    /// <summary>How long till the next: mostly a quarter of a minute to most of one, now and then another drag right after. With more
    /// of them, a little less between.</summary>
    internal static double RpAutoWait(Random by, int many) => by.NextDouble() < .14 ? 1.6 + 2.6 * by.NextDouble() : (11 + 34 * Math.Pow(by.NextDouble(), 1.6)) / (1 + .35 * (many - 1));

    private void RpAutoSet(RpItem item, bool on) {
        (item.Auto, item.AutoLit) = (on, false);
        if(!on && rpPuffNext == item.P.Id) rpPuffNext = 0;
    }

    /// <summary>The one whose turn it is now, if it's time. (The wait starts once all of theirs are done with.)</summary>
    private RpItem? RpAutoNext(nint who, double now, Random by) {
        RpItem? first = null, next = null;
        var many = 0;
        var busy = false;
        foreach(var item in rpItems.Values) {
            if(item.P.Owner != who) continue;
            busy |= item.P.Busy;
            if(!item.Auto || item.Going || item.P.Placed || item.P.Pack != null) continue;
            many++;
            if(first == null || item.P.Id < first.P.Id) first = item;
            if(item.P.Id > rpAutoLast && (next == null || item.P.Id < next.P.Id)) next = item;
        }
        if(many == 0 || busy || rpPuffNext != 0 || rpLightNext != null) { rpAutoAt = 0; return null; }
        if(rpAutoAt == 0) {
            rpAutoAt = now + (rpAutoSoon ? .5 + by.NextDouble() : RpAutoWait(by, many));
            rpAutoSoon = false;
        }
        return now >= rpAutoAt ? next ?? first : null;
    }

    /// <summary>(The UI, every frame) yours that puff by themselves.</summary>
    private void RpAutoPuffs(nint me) {
        var now = clock.Elapsed.TotalSeconds;
        if(RpAutoNext(me, now, Random.Shared) is not { } item) return;
        rpAutoAt = 0;
        rpAutoLast = item.P.Id;
        var burns = item.P.Rig.Kind == "smoke";
        // (put out: that's the end of it. Never lit yet: lit first)
        if(burns && !item.P.Lit) {
            if(item.AutoLit) RpAutoSet(item, false); else { item.AutoLit = true; RpLightThenPuff(item); }
            return;
        }
        item.AutoLit = burns;
        // (the hand's on someone: a little later)
        if(item.P.Side is { } hand && HandBusy(RpSide(hand)) || !rpScene!.Start(new Request(me, item.P.Id, Use.Puff))) { rpAutoAt = now + 1.5 + 2 * Random.Shared.NextDouble(); return; }
        item.Said++;
    }

    /// <summary>All you hold - props, toys - put away: the hands down with them, nothing puffed on by itself any more.</summary>
    internal void PutPropsAway(bool toysToo = true) {
        (rpPuffNext, rpAutoAt, rpAutoSoon) = (0, 0, false);
        (rpLightNext, rpKept) = (null, null);
        if(SelfActor() is { } me) RpPutAway(me.Address);
        if(toysToo) toyInHand[0] = toyInHand[1] = -1;
    }

    /// <summary>What you hold now, by name.</summary>
    internal string RpMineNamed() {
        if(rpItems.Count == 0 || SelfActor() is not { } me) return string.Empty;
        var names = new List<string>();
        foreach(var item in rpItems.Values) if(item.P.Owner == me.Address && !item.Going && !item.Lent) names.Add(RpName(item.P.Type));
        return string.Join(", ", names);
    }

    /// <summary>Turned on: its first one in a moment - after the other's, if that's at it.</summary>
    private void RpAutoStart(RpItem item) {
        RpAutoSet(item, true);
        rpAutoAt = 0;
        rpAutoSoon = true;
        // (its turn, not the other one's again)
        rpAutoLast = 0;
        foreach(var other in rpItems.Values) if(other.Auto && other != item && other.P.Owner == item.P.Owner && other.P.Id < item.P.Id) rpAutoLast = Math.Max(rpAutoLast, other.P.Id);
    }
}
