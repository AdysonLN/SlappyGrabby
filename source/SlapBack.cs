using System;

namespace GrabbySlappy;

internal sealed partial class Holds {
    /// <summary>That hand can slap: free, or holding what it can take hold of again. (Not one that's busy in a hand DPS.)</summary>
    internal bool SlapMay(HandHold? on, bool acting) => on is not { Releasing: false } || !acting && on is { Slap: false, Leash: false, Titjob: false, Fondle: false, Test: false, TailDrag: false } && !DpsHolds(on);
}

// A slap with a hand that's holding on to somebody (hand lock): off them for it, and back on the same spot, pulled as it was, once it's done.
// (One that lies on a table, a wall: LeanAgain.cs.)
internal sealed class SlapBack(Holds holds, HandModes handModes, PropDoings propDoings, Func<nint, bool> TouchRefused) {
    private readonly HandHold?[] slapBack = new HandHold?[2];

    internal void Forget(int side) => slapBack[side] = null;
    internal bool SlapMay(HandHold? on) => holds.SlapMay(on, Acting.Current?.Actor != null);

    /// <summary>What it held, how that's pulled right now.</summary>
    internal static void SlapKeeps(HandHold? on) {
        if(on is not { Releasing: false, Slap: false, Away: false } || !bodies.TryGetValue(on.Actor, out var body) || body.Springs[on.Zone] is not { } spring) return;
        (on.Part.KeptOffset, on.Part.KeptTurn, on.Part.KeptBulge) = (spring.OffsetTarget, spring.TurnTarget, spring.BulgeTarget);
    }

    /// <summary>(It's off to slap) what's to be taken hold of after. Someone's hand is put aside by itself (ParkedHandsTick).</summary>
    internal void SlapLeaves(int side, HandHold? was) {
        if(Acting.Current?.Actor != null || was is not { Releasing: false, Slap: false }) return;     // (slapping already: what it was on before that)
        if(ZoneDef.All[was.Zone].Kind == ZoneKind.Hand) return;
        was.LetPartGo();
        if(was.DpsRest) return;     // (a new one's made there after: DpsRestHands.cs)
        was.Away = true;
        slapBack[side] = was;
    }

    /// <summary>(The UI, every frame) done slapping: back.</summary>
    internal void SlapBackTick() {
        var hands = holds.ActingNow.Hands;
        for(var side = 0; side < 2; side++) {
            if(slapBack[side] is not { } was) continue;
            // (let go of everything, the lock off, gone, not wanted there any more - or that hand put to something else)
            if(!handModes.Locked || !ObjectAlive(was.Actor) || TouchRefused(was.Actor) || propDoings.RpHandFull(side) || hands[side] is { Slap: false }) { slapBack[side] = null; continue; }
            if(hands[side] != null) continue;
            slapBack[side] = null;
            // (as one that was out of reach for a while: it takes hold as it gets there, the pull with it)
            was.TakeBack();
            (was.Weight, was.Arm.FarFor, was.Away) = (0, 0, true);
            hands.Take(side, was);
        }
    }
}
