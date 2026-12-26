using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// The phone and the props, one thing in a hand: the phone comes out into the hand without a prop, and as it changes hands
// a prop in its way changes too. Both hands full: one of the props is put away for it.
public sealed partial class Plugin {
    /// <summary>The phone's in that hand - yours, a pair's.</summary>
    private bool PhoneIn(nint who, int side) => phoneWeight.TryGetValue(who, out var up) && up > 0 && PhoneSideOf(who) == side;

    /// <summary>Which hand the phone comes out into, with your props about - null: no prop in a hand, it's as ever. The prop
    /// in that hand (both of them full) is on its way out by then.</summary>
    private int? PhoneSideWithProps(nint me) {
        var held = new[] { props.Has(me, 0), props.Has(me, 1) };
        if(held[0] == null && held[1] == null) return null;
        bool Taken(int side) => held[side] != null || HandBusy(side) || toybox.HeldIn(side) >= 0;
        if(!Taken(0) || !Taken(1)) return Taken(0) ? 1 : 0;
        // (one that's only there for the other - a pack, a lighter lent - rather than what it's there for)
        var some = new List<int>();
        for(var side = 0; side < 2; side++) if(held[side] is { Lent: true }) some.Add(side);
        if(some.Count == 0) for(var side = 0; side < 2; side++) if(held[side] != null) some.Add(side);
        return some[Random.Shared.Next(some.Count)];
    }

    /// <summary>The phone coming out: its hand chosen, nothing else left in it.</summary>
    private void PhoneMakeRoom() {
        if(SelfActor() is not { } me || PhoneSideWithProps(me.Address) is not { } side) return;
        config.PhoneRightHand = side == 1;
        RpClearHand(me.Address, side);
    }

    /// <summary>What you have in that hand put away for the phone, whatever it was doing.</summary>
    private void RpClearHand(nint me, int side) {
        if(props.Has(me, side) is not { } item) return;
        var id = item.P.Id;
        rpPuffNext = 0;
        if(rpLightNext is { } light && (light.One == id || light.With == id)) rpLightNext = null;
        if(rpTakeNext is { } take && (take.One == id || take.Pack == id)) {
            props.Scene?.Untuck(take.One);
            rpTakeNext = null;
        }
        if(item.P.Busy) props.Scene?.Break(id);
        props.LetGo(id);
    }

    /// <summary>The phone into the other hand; a prop there into the one the phone was in.</summary>
    private void SwapPhoneHand() {
        var was = PhoneHandSide;
        config.PhoneRightHand = !config.PhoneRightHand;
        Save();
        if(SelfActor() is { } me) RpOutOfPhonesWay(me.Address, was);
    }

    /// <summary>(The phone in your other hand now, not this one) what that had, into this one.</summary>
    private void RpOutOfPhonesWay(nint me, int free) {
        if(props.Has(me, 1 - free) is { } item && (toybox.HeldIn(free) >= 0 || !RpToHand(item, free))) RpClearHand(me, 1 - free);
    }

    /// <summary>A prop into its holder's other hand. What it was doing's over. False: it couldn't be.</summary>
    private bool RpToHand(RpItem item, int side) {
        if(props.Scene is not { } scene) return false;
        var p = item.P;
        // (one only just being put away there: gone, then)
        if(props.Held((nint)p.Owner, side) is { Going: true } old) props.Remove(old.P.Id);
        rpPuffNext = 0;
        if(p.Busy) scene.Break(p.Id);
        return scene.ToHand(p.Owner, p.Id, RpHand(side));
    }

    /// <summary>(The props posed) the phone kept in its hand, while that's still on its way over from what it held.</summary>
    private unsafe void RpCarryPhone(nint who, int side) {
        if(!PhoneIn(who, side) || !phonePlaced.TryGetValue(who, out var placed) || stickEnds.ContainsKey(who)) return;
        var pose = Pose(who, out _);
        if(pose == null || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) return;
        var hand = BoneIndex(HandBody(who), pose, $"j_te_{SideName[side]}");
        if(propHands.RpHandStart(who, side, hand) is not { } start || !Read(pose, hand, out var at, out var turn)) return;
        Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        var (to, way) = RpAlong((placed.At, placed.Turn), (World(ToVector(start.Translation)), rootTurn * TurnOf(start)), (World(at), rootTurn * turn));
        if(float.IsFinite(to.LengthSquared() + way.LengthSquared()) && PlacePhone(placed.Phone, who, to, way)) phonePlaced[who] = (placed.Phone, to, way);
    }

    /// <summary>Something in a hand, that hand gone from one place to another.</summary>
    internal static (Vector3 At, Quaternion Turn) RpAlong((Vector3 At, Quaternion Turn) thing, (Vector3 At, Quaternion Turn) from, (Vector3 At, Quaternion Turn) to) {
        var by = Quaternion.Normalize(to.Turn * Quaternion.Inverse(from.Turn));
        return (to.At + Vector3.Transform(thing.At - from.At, by), Quaternion.Normalize(by * thing.Turn));
    }
}
