using System;
using System.Linq;

namespace GrabbySlappy;

// Who leads, hand in hand with a synced pair: whoever pressed a movement key last. You set off - you lead; they start
// moving - they lead, and the keys you were already holding are let go of (you follow); press again - you lead again.
// Nobody pressed yet: the one holding the other's hand. (Hands stay as they are - only who walks and who follows swaps.)
internal sealed partial class Leading {
    private int claimCount;               // your presses (sent with your hands: "lc")
    private DateTime claimAt;             // your last press

    internal int ClaimCount => claimCount;

    /// <summary>A movement key pressed (not held from before): you take the lead.</summary>
    internal void ClaimLead() {
        claimCount++;
        claimAt = DateTime.UtcNow;
    }

    /// <summary>Your hand holds this one's hand (or their copy's).</summary>
    internal bool IHoldHandOf(nint actor) {
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        var copy = companions.PairCopyOf(real);
        foreach(var h in hands)
            if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && (h.Actor == real || (copy != 0 && h.Actor == copy))) return true;
        return holds.ParkedOn(actor);
    }

    /// <summary>Your hand dragging this one (or their copy) by the tail (TailDrag.cs - a plain hold on a tail drags nobody),
    /// <paramref name="inHand"/>: in your hand now (not out of reach for now) - null: none.</summary>
    internal HandHold? MyTailDragOn(nint actor, bool inHand = true) {
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        var copy = companions.PairCopyOf(real);
        foreach(var h in hands)
            if(h is { Releasing: false, TailDrag: true } && (!inHand || !h.Away) && ZoneDef.All[h.Zone].Kind == ZoneKind.Tail && (h.Actor == actor || h.Actor == real || (copy != 0 && h.Actor == copy))) return h;
        return null;
    }

    /// <summary>A hand of yours dragging someone else by the tail once you walk off: in your hand now, and their tail drawn -
    /// or they're dragged by it already (a copy of them, its skin not read yet).</summary>
    internal bool TailLeadHold(HandHold? h, nint self) => h != null && Holds.TailInHand(h, self) && TailReady(h.Actor);

    private bool TailReady(nint who) => (led.TryGetValue(who, out var one) && one.ByTail) || HasTailMesh(who);

    /// <summary>Dragged by the tail only (no hand held either way - that's walking hand in hand; not each other - then
    /// whoever pressed last leads, as hand in hand): 1 you drag them, -1 they drag you, 0 neither.</summary>
    internal int TailLead(RemotePlayer remote) {
        if(remote.Owner == 0 || Objects.LocalPlayer is not { } self || IHoldHandOf(remote.Owner) || HoldsMyHandOnly(remote, self.Address)) return 0;
        var mine = MyTailDragOn(remote.Owner) != null;
        var theirs = DragsMyTail(remote, self.Address);
        return mine == theirs ? 0 : mine ? 1 : -1;
    }

    /// <summary>You lead this pair (you pressed last - or nobody has and you're the one holding their hand).</summary>
    internal bool ILead(RemotePlayer remote) {
        // (carrying: the one who carries leads - Carry.cs)
        if(carrying.ICarry(remote)) return true;
        if(carrying.CarriesMe(remote)) return false;
        // (a leash: the one holding it leads)
        // (each clipped one on the other at once: only the one that was taken - LeashCrossed; yours in free mode: theirs leads)
        if(remote.Owner != 0 && leashes.MyLeashOn(remote.Owner) && (!leashes.LeashedBy(remote.Owner) || people.LeashCrossed(remote.Uid))) return true;
        if(remote.Owner != 0 && leashes.LeashedBy(remote.Owner)) return false;
        // (dragged by the tail: the one dragging leads - the other can't lead back)
        if(TailLead(remote) is var byTail and not 0) return byTail > 0;
        // a chain (three or more hand in hand): one walking after someone else leads the rest of the line - whoever
        // pressed last among those two doesn't matter (else the middle one was "led" both ways, and the end of the
        // line stood still)
        var me = Presence.MyIdent();
        var theyFollowOther = remote.Walk.Follows.Length > 0 && remote.Walk.Follows != me;
        var iFollowOther = people.Following() is var followedOwner and not 0 && people.RemoteFor(followedOwner) != remote;
        if(iFollowOther && !theyFollowOther) return true;
        if(theyFollowOther && !iFollowOther) return false;
        var theirs = remote.Walk.ClaimAt;
        if(claimAt == default && theirs == default) return remote.Owner != 0 && IHoldHandOf(remote.Owner);
        return claimAt >= theirs;
    }

    private bool ILeadActor(nint actor) => people.RemoteFor(actor) is not { } remote || ILead(remote);
}

internal static class PairHolds {
    /// <summary>This pair's hand drags you by the tail - sent as a drag ("td"), not a plain hold (<paramref name="inHand"/>:
    /// in their hand now - not out of reach for now).</summary>
    internal static bool DragsMyTail(RemotePlayer remote, nint self, bool inHand = true) {
        foreach(var h in remote.Hands)
            if(h is { Releasing: false, TailDrag: true } && (!inHand || !h.Away) && ZoneDef.All[h.Zone].Kind == ZoneKind.Tail && h.Actor == self) return true;
        return false;
    }

    /// <summary>This pair's hand holds yours - or you're on one of their leashes (not in free mode: on it, but nobody's
    /// led, slowed or placed by it - each stays where they really are; a balloon's always is).</summary>
    internal static bool HoldsMyHand(RemotePlayer remote, nint self) {
        if(HoldsMyHandOnly(remote, self)) return true;
        foreach(var line in remote.Leashes.LeashLines) if(line.Actor == self && (remote.Leashes.LeashMode != 2 || line.Balloon)) return true;
        return false;
    }

    /// <summary>This pair's hand holds yours (a hand - not a leash).</summary>
    internal static bool HoldsMyHandOnly(RemotePlayer remote, nint self) {
        foreach(var h in remote.Hands)
            if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && h.Actor == self) return true;
        return false;
    }
}

internal sealed partial class Following {
    private DateTime followingSince;      // when the pair you follow last took the lead (your keys held from before: let go of)
    private bool followingPair;           // (last frame: walking after a pair)
    private nint followedOwner;           // (...that pair)
}

internal sealed partial class WalkSync {
    /// <summary>Added to your state: whom you walk after now - a chain's next one along follows you, not the other way.</summary>
    internal string FollowState() {
        var followedOwner = following.Owner;
        if(followedOwner == 0) return string.Empty;
        var to = people.IdentOf(followedOwner);
        return to.Length == 0 ? string.Empty : $",\"fwt\":\"{to}\"";
    }
}

public sealed partial class Plugin {
    internal RemotePlayer? RemoteFor(nint actor) {
        if(actor == 0) return null;
        var real = companions.PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && (remote.Owner == actor || remote.Owner == real || companions.PairOfCopy(remote.Owner) == real)) return remote;
        return null;
    }
}
