using System;
using Dalamud.Bindings.ImGui;
using SlappyProps;

namespace GrabbySlappy;

// What you've asked of a prop and waits its turn: one to be lit once the lighter's there, one out of its pack.
public sealed partial class Plugin {
    private (long One, long With, double Since)? rpLightNext;   // (one to be lit, as soon as the lighter lent for it is there)

    private (long One, long Pack, double Since)? rpTakeNext;   // (one to be taken out of its pack, as soon as both are there)

    /// <summary>A cigarette for this hand, out of a pack in the other one: that one's, or one brought for it. False: no hand for a pack.</summary>
    private bool RpTakeOne(nint who, int side) {
        var other = 1 - side;
        var had = props.Has(who, other);
        if(had != null ? had.P is not { Type: "rp_pack", Busy: false } : toybox.HeldIn(other) >= 0 || phoneUp && PhoneHandSide == other) return false;
        if(props.CountOf(who) + (had == null ? 2 : 1) - (props.Has(who, side) != null ? 1 : 0) > RpMost) return false;
        var pack = had ?? props.Equip(who, other, "rp_pack", 0, out rpSaid);
        if(pack == null) return false;
        if(had == null) pack.Lent = pack.P.Brought = true;
        if(props.Equip(who, side, RpSmokeOf("rp_cigarette"), 0, out rpSaid) is not { } one || !props.Scene!.Tuck(one.P.Id, pack.P.Id)) { if(had == null) props.Remove(pack.P.Id); return false; }
        rpTakeNext = (one.P.Id, pack.P.Id, clock.Elapsed.TotalSeconds);
        return true;
    }

    // ---------------------------------------------------------------- the UI, every frame

    /// <summary>(Whether there are any or not) the mouse let go of: what went on for as long as it was down is over.</summary>
    private void RpLetUp() {
        if(rpHeldOn != 0 && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) { props.Scene?.Release(rpHeldOn); rpHeldOn = 0; }
        if(rpPuffHold && !RpMouseDown) rpPuffHold = false;
    }

    /// <summary>What's waited for its turn, and what goes on by itself.</summary>
    private void RpDoingsStep() {
        // (a lighter lent to light one with: done with)
        if(rpLightNext is { } next) {
            // (there to be seen first: a stand-in takes a moment)
            var waited = clock.Elapsed.TotalSeconds - next.Since;
            if(!props.Find(next.One, out var one) || !props.Find(next.With, out var with)) rpLightNext = null;
            else if(propModels.ModelOf((nint)with.P.Owner, with.Slot) != 0 && waited > .25 || waited > 3) { rpLightNext = null; RpDo(one, Use.LightUp, next.With); }
        }
        RpMoreStep(Math.Clamp(lastDt, 0, .1f));
        if(RpPuffDue() is { } puffed) RpDo(puffed, Use.Puff);
        if(SelfActor() is { } me) RpAutoPuffs(me.Address);
        propHands.RpRoomsStep();
        if(rpTakeNext is { } take) {
            var waited = clock.Elapsed.TotalSeconds - take.Since;
            if(!props.Find(take.One, out var one) || !props.Find(take.Pack, out var pack)) rpTakeNext = null;
            else if(propModels.ModelOf((nint)pack.P.Owner, pack.Slot) != 0 && propModels.ModelOf((nint)one.P.Owner, one.Slot) != 0 && waited > .25 || waited > 3) {
                rpTakeNext = null;
                RpDo(one, Use.TakeOne, take.Pack);
                if(!one.P.Busy) props.Scene?.Untuck(take.One);
            }
        }
    }

    /// <summary>One in a pack that's to be taken out of it yet.</summary>
    private bool RpComesOut(long id) => rpTakeNext?.One == id || rpWithNext?.One == id;

    /// <summary>A lent one something still waits for: it isn't put away yet.</summary>
    private bool RpWaitedFor(RpItem item) => item.P.Id is var id && (rpLightNext?.With == id || rpTakeNext?.Pack == id || rpWithNext?.With == id || rpWithNext?.One == id) || rpStep != null || rpMaking != null && item.P.Kept;
}
