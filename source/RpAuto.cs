using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using SlappyProps;

namespace GrabbySlappy;

// Puffed on by itself: when and how is the habit's (RpHabit.cs), this does it. One in each hand: first the one, then the other - but a few in a row are
// all on the same one.
public sealed partial class Plugin {
    private double rpAutoAt;                               // (the next one; 0: not said yet)
    private long rpAutoLast, rpAutoTo;                     // (whose turn it was, whose it is)
    private DragSaid.Sort rpAutoSort;                      // (...and what kind of one)
    private bool rpAutoSoon;                               // (one just turned on: not long till its first)
    private (long Id, double At)? rpAutoAsh;               // (its ash to be knocked off, in between)
    private bool rpAutoTaps;                               // (that's what a hand's at)

    private void RpAutoSet(RpItem item, bool on) {
        (item.Auto, item.AutoLit) = (on, false);
        if(!on && rpPuffNext == item.P.Id) rpPuffNext = 0;
    }

    /// <summary>The one whose turn it is now, if it's time. (The wait starts once all of theirs are done with.)</summary>
    private RpItem? RpAutoNext(nint who, double now, Random by) {
        RpItem? first = null, next = null, last = null;
        var many = 0;
        var busy = false;
        foreach(var item in rpItems.Values) {
            if(item.P.Owner != who) continue;
            busy |= item.P.Busy;
            if(!item.Auto || item.Going || item.P.Placed || item.P.Pack != null) continue;
            many++;
            if(item.P.Id == rpAutoLast) last = item;
            if(first == null || item.P.Id < first.P.Id) first = item;
            if(item.P.Id > rpAutoLast && (next == null || item.P.Id < next.P.Id)) next = item;
        }
        if(many == 0 || rpPuffNext != 0 || rpLightNext != null || rpWithNext != null) { (rpAutoAt, rpAutoAsh, rpAutoTaps) = (0, null, false); return null; }
        // (ash knocked off: that's in between, the wait goes on. Anything else: from its end)
        if(busy) { rpAutoAt = rpAutoTaps && rpAutoAt != 0 ? Math.Max(rpAutoAt, now + .4) : 0; if(!rpAutoTaps) rpAutoAsh = null; return null; }
        rpAutoTaps = false;
        next ??= first!;
        if(rpAutoAt == 0) {
            if(rpAutoSoon) (rpAutoAt, rpAutoSort, rpAutoTo) = (now + .35 + .6 * by.NextDouble(), DragSaid.Sort.Usual, next.P.Id);
            else {
                var had = last ?? next;
                var then = (had.Habit ??= new RpHabit(by)).After(had.P, config.RpPuffs, many, by);
                (rpAutoAt, rpAutoSort, rpAutoTo) = (now + then.Wait, then.Sort, (then.Again ? had : next).P.Id);
                // (a burning one's: only what there is of it)
                if(then.Ash && then.Wait > 3.6f && had.P is { Side: not null, Lit: true } it && (!PropScene.BurnsDown(it) || it.Ash > .22f)) rpAutoAsh = (it.Id, now + .5 + 1.2 * by.NextDouble());
            }
            rpAutoSoon = false;
        }
        if(now < rpAutoAt) return null;
        return rpItems.TryGetValue(rpAutoTo, out var to) && to.Auto && !to.Going && !to.P.Placed && to.P.Pack == null ? to : next;
    }

    /// <summary>(The UI, every frame) yours that puff by themselves.</summary>
    private void RpAutoPuffs(nint me) {
        var now = clock.Elapsed.TotalSeconds;
        var due = RpAutoNext(me, now, Random.Shared);
        if(rpAutoAsh is { } ash && now >= ash.At) {
            rpAutoAsh = null;
            if(due == null && rpItems.TryGetValue(ash.Id, out var burnt) && RpAutoKnocks(me, burnt)) { rpAutoTaps = true; return; }
        }
        if(due is not { } item) return;
        rpAutoAt = 0;
        rpAutoLast = item.P.Id;
        var burns = item.P.Rig.Kind == "smoke";
        var hand = item.P.Side is { } side ? RpSide(side) : 1;
        // (put out: that's the end of it. Never lit yet: lit first, its end cut off before that)
        if(burns && !item.P.Lit) {
            if(item.AutoLit) RpAutoSet(item, false); else { (item.AutoLit, item.Habit) = (true, null); RpUseIt(item, Use.Puff, hand); }
            return;
        }
        item.AutoLit = burns;
        // (a bowl: a flame in the other hand, if that's free for it. Not now: a while later)
        if(item.P.Rig.Kind == "bong") { RpUseIt(item, Use.Puff, hand); if(rpSaid.Length > 0) { rpAutoAt = now + 8; rpAutoTo = item.P.Id; } return; }
        // (the hand's on someone: a little later)
        if(item.P.Side != null && HandBusy(hand) || !rpScene!.Start(new Request(me, item.P.Id, Use.Puff, Drag: rpScene.PickDrag(item.P, rpAutoSort)))) { (rpAutoAt, rpAutoTo) = (now + 1.5 + 2 * Random.Shared.NextDouble(), item.P.Id); return; }
        item.Said++;
    }

    /// <summary>Its ash knocked off: into a tray that's right there, or beside you. Nobody goes anywhere for it.</summary>
    private bool RpAutoKnocks(nint me, RpItem item) {
        if(item.P is not { Side: { } side, Lit: true, Busy: false } || item.Going || rpScene is not { } scene || HandBusy(RpSide(side))) return false;
        if(!(RpTrayNear(me) is { P.Busy: false } tray && scene.Start(new Request(me, item.P.Id, Use.Tap, tray.P.Id))) && !scene.Start(new Request(me, item.P.Id, Use.Tap))) return false;
        item.Said++;
        return true;
    }

    // ---- held on to: for as long as you hold
    private bool rpPuffHold;                               // (one's to be drawn on for as long as the mouse is down, once it's lit and all that)

    private void RpPuffHeld(RpItem item, int hand) {
        if(rpPuffHold || item.P.Busy) return;
        rpPuffHold = true;
        RpUseIt(item, Use.Puff, hand);
        if(rpSaid.Length > 0) rpPuffHold = false;
    }
    private static bool RpMouseDown => ImGui.IsMouseDown(ImGuiMouseButton.Left);

    /// <summary>All you hold - props, toys - put away: the hands down with them, nothing puffed on by itself any more.</summary>
    internal void PutPropsAway(bool toysToo = true) {
        (rpPuffNext, rpAutoAt, rpAutoSoon, rpAutoAsh, rpPuffHold) = (0, 0, false, null, false);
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
        (rpAutoAt, rpAutoAsh) = (0, null);
        // (at one already: that was its first)
        rpAutoSoon = !item.P.Busy;
        item.Habit = null;
        if(item.P.Busy) { (item.AutoLit, rpAutoLast) = (item.P.Lit, item.P.Id); return; }
        // (its turn, not the other one's again)
        rpAutoLast = 0;
        foreach(var other in rpItems.Values) if(other.Auto && other != item && other.P.Owner == item.P.Owner && other.P.Id < item.P.Id) rpAutoLast = Math.Max(rpAutoLast, other.P.Id);
    }
}
