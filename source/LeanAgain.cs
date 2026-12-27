using System;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// A hand that lay on something and was wanted for a moment - a lighter, a pack, a spoon, a bottle to pour from, a slap: back to the same spot once that's gone.
internal sealed class LeanAgain(Leans leans, Props props, Toybox toybox, Holds holds, PropHands propHands, PropDoings propDoings,
    StandingBody standing, Func<int, bool> onPhone, Func<int, bool> handBusy, Action<int> forgetSlap) {
    private Holds.Slots hands => holds.ActingNow.Hands;

    /// <summary>What it was on, and - a cup that stands there - how it had that.</summary>
    private sealed record LeanWas(LeanHand On, Vector3 At, double Since, Func<bool>? ReturnToGlass);
    private readonly LeanWas?[] leanWas = new LeanWas?[2];
    private const double LeanWaits = 90;                         // (seconds: a drink made with it takes a while)

    /// <summary>That hand of yours has nothing else to do.</summary>
    internal bool Can(nint me, int side) => props.Held(me, side) == null && toybox.HeldIn(side) < 0 && !onPhone(side) && !handBusy(side);

    /// <summary>A hand of yours with nothing else to do (Can) - or it's on somebody, and can go from there straight to something else. (Not a leash, a hand that's held, what isn't by the mouse.)</summary>
    internal bool May(nint me, int side) => Can(me, side) || props.Held(me, side) == null && toybox.HeldIn(side) < 0 && !onPhone(side) && holds.SlapMay(hands[side], Acting.Current?.Actor != null) && hands[side] is { } on && ZoneDef.All[on.Zone].Kind != ZoneKind.Hand;

    /// <summary>What it held on somebody, let go of.</summary>
    internal void LeanLeaves(int side) {
        forgetSlap(side);
        if(hands[side] is not { } on) return;
        on.LetGo(HandRelease.Lean);
    }

    /// <summary>A hand of yours goes off what it's on for something that's soon done: remembered.</summary>
    internal void Remember(nint me, int side) {
        if(leans.At(me, side) is not { Going: false, Theirs: false } on || !Root(me, out var at, out _, out _)) return;
        var back = propDoings.Sips.RpBarReturn(side);
        if(on.Bar != 0 && back == null) return;                   // (a cup that's on its way to the lips: that's seen to there)
        leanWas[side] = new LeanWas(on, at, clock.Elapsed.TotalSeconds, back);
    }

    /// <summary>(The UI, every frame) hands of yours that are wanted elsewhere come off; those that are done come back.</summary>
    internal void PutBack(nint me) {
        for(var side = 0; side < 2; side++) {
            var held = props.Held(me, side);
            if(leans.At(me, side) is { Going: false, Theirs: false } on) {
                // (put on something anew: that, then)
                if(leanWas[side] is { } old && !ReferenceEquals(old.On, on)) leanWas[side] = null;
                if(Can(me, side)) { leanWas[side] = null; continue; }
                if(held is { Lent: true } or { P.Brought: true } || hands[side] is { Slap: true }) Remember(me, side); else leanWas[side] = null;
                on.Going = true;
            }
            if(leanWas[side] is not { } was) continue;
            // (walked off, or it's been put to something else meanwhile)
            var stays = standing.There(me) && !standing.Walks(me);
            if(!stays || standing.StayOff || !Root(me, out var at, out _, out _) || Vector3.Distance(at, was.At) > .25f || clock.Elapsed.TotalSeconds - was.Since > LeanWaits || hands[side] is { Slap: false, Releasing: false } || toybox.HeldIn(side) >= 0 || held is { Lent: false, Going: false, P.Brought: false }) { leanWas[side] = null; continue; }
            if(held != null || hands[side] != null || propDoings.LeanWanted(me, side) || !Can(me, side)) continue;
            leanWas[side] = null;
            if(was.ReturnToGlass != null && !was.ReturnToGlass()) continue;
            (was.On.Going, was.On.GoneFor, was.On.FarFor) = (false, 0, 0);
            was.On.ForgetLift();
            if(propHands.RpArmWeight(me, side) is null or <= 0) was.On.Shown = false;   // (from beside it, onto it)
            leans.Rest(me, side, was.On);
        }
    }
}

internal sealed partial class PropDoings {
    /// <summary>What it's off for isn't done yet.</summary>
    internal bool LeanWanted(nint me, int side) {
        if(propWaits.NeedsHand || RpOnWay || Drinks.RpDrinkNeedsHand) return true;
        if(props.Scene is not { } scene) return false;
        if(scene.CapOf(me, RpHand(side)) != null || scene.AssistOf(me, RpHand(side)) != null) return true;
        foreach(var item in props.All) if(item.P.Owner == me && (item.Lent || item.P.Brought || item.P.Busy && item.P.Placed)) return true;
        return false;
    }
}
