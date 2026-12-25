using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// A hand that lay on something and was wanted for a moment - a lighter, a pack, a spoon, a bottle to pour from, a slap: back to the same spot once that's gone.
public sealed partial class Plugin {
    /// <summary>What it was on, and - a cup that stands there - how it had that.</summary>
    internal sealed record LeanWas(LeanHand On, Vector3 At, double Since, BarSip? Bar, float? Grip);
    private readonly LeanWas?[] leanWas = new LeanWas?[2];
    private const double LeanWaits = 90;                         // (seconds: a drink made with it takes a while)

    /// <summary>Those that rest on nothing first: a hand for something.</summary>
    private IEnumerable<int> RpHandsBy(nint me) {
        bool Rests(int side) => leans.TryGetValue((me, side), out var on) && !on.Going;
        var first = Rests(1) && !Rests(0) ? 0 : 1;
        yield return first;
        yield return 1 - first;
    }

    /// <summary>A hand of yours goes off what it's on for something that's soon done: remembered.</summary>
    private void LeanRemember(nint me, int side) {
        if(!leans.TryGetValue((me, side), out var on) || on.Going || on.Theirs || !Root(me, out var at, out _, out _)) return;
        var bar = rpBar is { Stage: 5 } its && its.Side == side ? its : null;
        if(on.Bar != 0 && bar == null) return;                   // (a cup that's on its way to the lips: that's seen to there)
        leanWas[side] = new LeanWas(on, at, clock.Elapsed.TotalSeconds, bar, bar != null && rpItems.TryGetValue(bar.Id, out var cup) ? cup.P.AsGripped : null);
    }

    /// <summary>(The UI, every frame) hands of yours that are wanted elsewhere come off; those that are done come back.</summary>
    private void LeanAgain(nint me) {
        for(var side = 0; side < 2; side++) {
            var held = RpHeld(me, side);
            if(leans.TryGetValue((me, side), out var on) && !on.Going && !on.Theirs) {
                // (put on something anew: that, then)
                if(leanWas[side] is { } old && !ReferenceEquals(old.On, on)) leanWas[side] = null;
                if(LeanCan(me, side)) { leanWas[side] = null; continue; }
                if(held is { Lent: true } or { P.Brought: true } || hands[side] is { Slap: true }) LeanRemember(me, side); else leanWas[side] = null;
                on.Going = true;
            }
            if(leanWas[side] is not { } was) continue;
            // (walked off, or it's been put to something else meanwhile)
            var stays = leanBodies.TryGetValue(me, out var body) && body.Stays && body.Fast < .5f;
            if(!stays || leanStayOff || !Root(me, out var at, out _, out _) || Vector3.Distance(at, was.At) > .25f || clock.Elapsed.TotalSeconds - was.Since > LeanWaits || hands[side] is { Slap: false, Releasing: false } || toyInHand[side] >= 0 || held is { Lent: false, Going: false, P.Brought: false }) { leanWas[side] = null; continue; }
            if(held != null || hands[side] != null || LeanWanted(me, side) || !LeanCan(me, side)) continue;
            leanWas[side] = null;
            if(was.Bar is { } bar) {
                if(!rpItems.TryGetValue(bar.Id, out var cup) || !cup.P.Placed || cup.Going || Vector3.Distance(cup.P.PutAt, bar.At) > .02f || rpBar != null) continue;
                cup.P.AsGripped = was.Grip;
                (rpBar, bar.Stage, bar.Since, bar.Tries) = (bar, 5, clock.Elapsed.TotalSeconds, 0);
            }
            (was.On.Going, was.On.GoneFor, was.On.FarFor, was.On.Loose) = (false, 0, 0, null);
            if(!rpArms.TryGetValue((me, side), out var arm) || arm.Weight <= 0) was.On.Shown = false;   // (from beside it, onto it)
            leans[(me, side)] = was.On;
        }
    }

    /// <summary>What it's off for isn't done yet.</summary>
    private bool LeanWanted(nint me, int side) {
        if(rpLightNext != null || rpTakeNext != null || rpWithNext != null || rpStep != null || rpMaking != null || rpAdds.Count > 0 || rpCutNext != 0) return true;
        if(rpScene is not { } scene) return false;
        if(scene.CapOf(me, RpHand(side)) != null || scene.AssistOf(me, RpHand(side)) != null) return true;
        foreach(var item in rpItems.Values) if(item.P.Owner == me && (item.Lent || item.P.Brought || item.P.Busy && item.P.Placed)) return true;
        return false;
    }
}
