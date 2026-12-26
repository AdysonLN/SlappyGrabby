using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// One of each at a time. A second click replaces just that wait. The frame decides which gets its turn first.
internal enum PropWait { Lighter, Both, Cut, Lit, Pack }

internal sealed class PropWaits {
    private readonly record struct Wait(long One, Use Use, long With, double Since) {
        internal bool Has(long id) => One == id || With == id;
    }
    private readonly Wait?[] waits = new Wait?[Enum.GetValues<PropWait>().Length];
    private Wait? this[PropWait kind] { get => waits[(int)kind]; set => waits[(int)kind] = value; }

    internal void Models(long one, Use use, long with, double since) {
        var kind = use switch { Use.LightUp => PropWait.Lighter, Use.TakeOne => PropWait.Pack, _ => PropWait.Both };
        this[kind] = new Wait(one, use, with, since);
    }
    internal void AfterCut(long cigar) => this[PropWait.Cut] = new Wait(cigar, Use.LightUp, 0, 0);
    internal void AfterLight(long one) => this[PropWait.Lit] = new Wait(one, Use.Puff, 0, 0);
    internal void Cancel(PropWait kind) => this[kind] = null;

    /// <summary>The one to act once both are there, e.g. the bottle to pour from.</summary>
    internal long? Together => this[PropWait.Both]?.One;
    internal bool ToLight(long id) => this[PropWait.Lighter]?.One == id;
    internal bool ToPuff(long id) => this[PropWait.Lit]?.One == id;
    internal bool BeforeAuto => this[PropWait.Lit] != null || this[PropWait.Lighter] != null || Together != null;
    internal bool NeedsHand => this[PropWait.Lighter] != null || this[PropWait.Pack] != null || Together != null || this[PropWait.Cut] != null;
    internal bool ComesOut(long id) => this[PropWait.Pack]?.One == id || Together == id;
    internal bool Needs(long id) => this[PropWait.Lighter]?.With == id || this[PropWait.Pack]?.With == id || this[PropWait.Both]?.Has(id) == true;

    internal void CancelPour(long glass) {
        if(this[PropWait.Both] is { Use: Use.Pour } next && next.With == glass) Cancel(PropWait.Both);
    }

    internal void MakeRoom(long id, PropScene? scene) {
        Cancel(PropWait.Lit);
        if(this[PropWait.Lighter]?.Has(id) == true) Cancel(PropWait.Lighter);
        if(this[PropWait.Pack] is { } take && take.Has(id)) {
            scene?.Untuck(take.One);
            Cancel(PropWait.Pack);
        }
    }

    /// <summary>A stand-in takes a moment. For a light only the lighter has to be there.</summary>
    internal (RpItem One, Use Use, RpItem With)? Ready(PropWait kind, Props props, PropModels models) {
        if(this[kind] is not { } next) return null;
        var waited = clock.Elapsed.TotalSeconds - next.Since;
        if(!props.Find(next.One, out var one) || !props.Find(next.With, out var with)) {
            Cancel(kind);
            if(kind == PropWait.Both) Cancel(PropWait.Cut);
            return null;
        }
        bool There(RpItem item) => models.ModelOf((nint)item.P.Owner, item.Slot) != 0;
        var there = There(with) && (kind == PropWait.Lighter || There(one));
        if(!(there && waited > .25 || waited > 3)) return null;
        Cancel(kind);
        return (one, next.Use, with);
    }

    /// <summary>A cut or a light has to finish first, however long it takes.</summary>
    internal RpItem? Idle(PropWait kind, Props props) {
        if(this[kind] is not { } next) return null;
        if(!props.Find(next.One, out var item) || item.Going) { Cancel(kind); return null; }
        return item.P.Busy ? null : item;
    }
}

public sealed partial class Plugin {
    private readonly PropWaits propWaits = new();
}

internal sealed partial class PropDoings {
    // Props on a surface (6.4o), and the hands that rest there (6.4n).
    internal sealed record Placed(Func<RpItem, bool> Adopt, Func<nint, Vector3, int> HandFor, Action<RpItem, int, bool> TakeUp,
        Action<long> StartPlacing, Func<long, bool> IsPlacing);
    internal sealed record Surfaces(Func<StandingBody> Body, Func<nint, IEnumerable<int>> HandsBy, PropHands.ArmForLean Arm,
        Action Look, Action<nint, Vector3, Vector2> LookWide, Action<long> LookedAt, Func<nint, int, LeanHand?> On,
        Action<nint, int, LeanHand> Rest, Action<nint, int> Remember, Func<nint, int, bool> Can, Func<nint, int, RpArmView, LeanHand, LeanSpot, bool> Put);
    internal sealed record Others(Func<bool> PhoneUp, Func<int> PhoneSide, Func<int, bool> HandBusy, Action KeepNone,
        Func<string, string> SmokeOf, Action<RpItem> Toss, Action<RpItem> AimThrow, Action<PropScene> TossStep, Func<long, bool> FromSix,
        Func<RpItem, Use, long, Action, bool> UpToThem, Action<float> SharingStep);

    private readonly Props props;
    private readonly Toybox toybox;
    private readonly PropWaits propWaits;
    private readonly PropModels propModels;
    private readonly PropHands propHands;
    private readonly DrinkColour drinkColour;
    private readonly Func<Settings> settings;
    private readonly Action Save;
    private readonly Placed placed;
    private readonly Surfaces surfaces;
    private readonly Others others;
    private Settings config => settings();
    private StandingBody standing => surfaces.Body();
    internal BarSips Sips { get; }
    internal Bartending Drinks { get; }

    internal PropDoings(Props props, Toybox toybox, PropWaits propWaits, PropModels propModels, PropHands propHands, DrinkColour drinkColour,
        Grips grips, Func<Settings> settings, Action Save, Placed placed, Surfaces surfaces, Others others) {
        (this.props, this.toybox, this.propWaits, this.propModels, this.propHands, this.drinkColour) = (props, toybox, propWaits, propModels, propHands, drinkColour);
        (this.settings, this.Save, this.placed, this.surfaces, this.others) = (settings, Save, placed, surfaces, others);
        Sips = new(this, props, propHands, grips, placed, surfaces);
        Drinks = new(this, props, toybox, propWaits, placed);
    }

    private string rpSaid = string.Empty;       // (why the last thing couldn't be done)
    internal string Said => rpSaid;
    internal void Say(string why) => rpSaid = why;

    internal RpItem? Equip(nint who, int side, string type, float fill) => props.Equip(who, side, type, fill, out rpSaid);

    private long rpHeldOn;                                 // (the one drunk or poured from for as long as the mouse is down)
    internal bool Pressing => rpHeldOn != 0;
    internal void Press(long id) => rpHeldOn = id;
    internal void ForgetPress(long id) { if(rpHeldOn == id) rpHeldOn = 0; }
    internal void ReleasePress() {
        if(!Pressing) return;
        props.Scene?.Release(rpHeldOn);
        rpHeldOn = 0;
    }

    /// <summary>Nothing in that hand of yours: no prop, no toy, no phone, nobody.</summary>
    internal bool FreeHand(nint me, int side) => FreeHand(me, side, out _);
    internal bool FreeHand(nint me, int side, out RpItem? held) {
        held = props.Has(me, side);
        return held == null && toybox.HeldIn(side) < 0 && !(others.PhoneUp() && others.PhoneSide() == side) && !others.HandBusy(side);
    }

    // What you've asked of a prop and waits its turn: one to be lit once the lighter's there, one out of its pack.
    /// <summary>A cigarette for this hand, out of a pack in the other one: that one's, or one brought for it. False: no hand for a pack.</summary>
    internal bool RpTakeOne(nint who, int side) {
        var other = 1 - side;
        var had = props.Has(who, other);
        if(had != null ? had.P is not { Type: "rp_pack", Busy: false } : toybox.HeldIn(other) >= 0 || others.PhoneUp() && others.PhoneSide() == other) return false;
        if(props.CountOf(who) + (had == null ? 2 : 1) - (props.Has(who, side) != null ? 1 : 0) > RpMost) return false;
        var pack = had ?? Equip(who, other, "rp_pack", 0);
        if(pack == null) return false;
        if(had == null) pack.Lent = pack.P.Brought = true;
        if(Equip(who, side, others.SmokeOf("rp_cigarette"), 0) is not { } one || !props.Scene!.Tuck(one.P.Id, pack.P.Id)) { if(had == null) props.Remove(pack.P.Id); return false; }
        propWaits.Models(one.P.Id, Use.TakeOne, pack.P.Id, clock.Elapsed.TotalSeconds);
        return true;
    }

    // ---------------------------------------------------------------- the UI, every frame

    /// <summary>(Whether there are any or not) the mouse let go of: what went on for as long as it was down is over.</summary>
    internal void RpLetUp() {
        if(Pressing && !RpMouseDown) ReleasePress();
        if(rpPuffHold && !RpMouseDown) rpPuffHold = false;
    }

    /// <summary>What's waited for its turn, and what goes on by itself.</summary>
    internal void RpDoingsStep() {
        if(propWaits.Ready(PropWait.Lighter, props, propModels) is { } light) RpDo(light.One, light.Use, light.With.P.Id);
        RpMoreStep(Math.Clamp(lastDt, 0, .1f));
        if(RpPuffDue() is { } puffed) RpDo(puffed, Use.Puff);
        if(SelfActor() is { } me) RpAutoPuffs(me.Address);
        propHands.RpRoomsStep();
        if(propWaits.Ready(PropWait.Pack, props, propModels) is { } take) {
            RpDo(take.One, take.Use, take.With.P.Id);
            if(!take.One.P.Busy) props.Scene?.Untuck(take.One.P.Id);
        }
    }

    /// <summary>One in a pack that's to be taken out of it yet.</summary>
    internal bool RpComesOut(long id) => propWaits.ComesOut(id);

    /// <summary>A lent one something still waits for: it isn't put away yet.</summary>
    internal bool RpWaitedFor(RpItem item) => propWaits.Needs(item.P.Id) || RpOnWay || Drinks.RpMakingDrink && item.P.Kept;
}
