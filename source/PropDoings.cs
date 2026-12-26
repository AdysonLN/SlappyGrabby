using SlappyProps;

namespace GrabbySlappy;

// What you've asked of a prop and waits its turn: one to be lit once the lighter's there, one out of its pack.
public sealed partial class Plugin {
    private (long One, long With, double Since)? rpLightNext;   // (one to be lit, as soon as the lighter lent for it is there)

    private (long One, long Pack, double Since)? rpTakeNext;   // (one to be taken out of its pack, as soon as both are there)

    /// <summary>A cigarette for this hand, out of a pack in the other one: that one's, or one brought for it. False: no hand for a pack.</summary>
    private bool RpTakeOne(nint who, int side) {
        var other = 1 - side;
        var had = RpHas(who, other);
        if(had != null ? had.P is not { Type: "rp_pack", Busy: false } : toyInHand[other] >= 0 || phoneUp && PhoneHandSide == other) return false;
        if(RpCountOf(who) + (had == null ? 2 : 1) - (RpHas(who, side) != null ? 1 : 0) > RpMost) return false;
        var pack = had ?? RpEquip(who, other, "rp_pack", 0, out rpSaid);
        if(pack == null) return false;
        if(had == null) pack.Lent = pack.P.Brought = true;
        if(RpEquip(who, side, RpSmokeOf("rp_cigarette"), 0, out rpSaid) is not { } one || !rpScene!.Tuck(one.P.Id, pack.P.Id)) { if(had == null) RpRemove(pack.P.Id); return false; }
        rpTakeNext = (one.P.Id, pack.P.Id, clock.Elapsed.TotalSeconds);
        return true;
    }
}
