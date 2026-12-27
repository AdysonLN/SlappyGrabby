using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Dalamud.Bindings.ImGui;
using SlappyProps;

namespace GrabbySlappy;

// At a bar: up to what stands there before something's done with it, a sip and back down on its spot with the hand left on it, more of
// something poured in out of its own bottle, and what's in a hand set down where you click with the grab key.
internal sealed partial class PropDoings {
    // ---- up to it first (the steps are SurfaceBody.cs's: only how it's drawn, and you stay there till you walk off)

    private (Vector3 At, int Side, Action Does, double Since, bool Went, Vector3? Hand)? rpStep;
    internal bool RpOnWay => rpStep != null;

    /// <summary>Does that hand get there from where you are?</summary>
    private bool RpArmGets(nint me, int side, Vector3 at, float share = .80f) =>
        propHands.RpTrack(me) && propHands.RpArmOf(me, side) is { } arm && LeanPoses.LeanArm(me, side, arm) is { } b && Vector3.Distance(at, b.Shoulder) <= share * arm.Length * b.Scale;

    /// <summary>hand: where that wrist's to be for it, if that's not just over it (a bottle's beside the glass it's poured into, not above it).</summary>
    internal void RpUpTo(Vector3 at, int side, Action does, Vector3? hand = null) {
        if(SelfActor() is not { } me || !config.GrabObjects || standing.StayOff || side is not (0 or 1) || (hand is { } there ? RpArmGets(me.Address, side, there, .90f) : RpArmGets(me.Address, side, at + Vector3.UnitY * .18f))) { rpStep = null; does(); return; }
        rpStep = (at, side, does, clock.Elapsed.TotalSeconds, false, hand);
    }

    /// <summary>(The UI, every frame) on the way there.</summary>
    private void RpStepOn() {
        if(rpStep is not { } step) return;
        if(SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) { rpStep = null; return; }
        var waited = clock.Elapsed.TotalSeconds - step.Since;
        surfaces.View.Look(Environment.TickCount64);                 // (the body's read, what stands there's looked at)
        if(step.Hand is { } to) standing.Reaches(me.Address, step.Side, to);
        if(!step.Went) {
            if(GameGui.WorldToScreen(step.At, out var on)) surfaces.View.LookAt(me.Address, step.At, on);
            var known = standing.Known(me.Address);
            if(waited < .22 || !known && waited < 1) return;
            if(!known || !standing.Free(me.Address)) { rpStep = null; step.Does(); return; }
            var scale = MathF.Max(rootScale.Y, .05f);
            var wrist = Vector3.Transform((step.Hand ?? step.At + Vector3.UnitY * (.18f * scale)) - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            standing.GoTo(me.Address, step.Side, wrist, step.At, scale);
            rpStep = step with { Went = true, Since = clock.Elapsed.TotalSeconds };
            return;
        }
        // (walked off instead)
        if(!standing.Known(me.Address) || standing.Walks(me.Address)) { rpStep = null; return; }
        if(waited < 3 && (waited < .1 || !standing.Arrived(me.Address))) return;
        rpStep = null;
        step.Does();
    }
}

internal sealed class BarSips(PropDoings propDoings, Props props, PropHands propHands, Grips grips, PropDoings.Placed placed, PropDoings.Surfaces surfaces) {
    private StandingBody standing => surfaces.Body();
    // ---- a sip of what stands there: taken up, drunk from, down again on the same spot, the hand left round it

    private sealed class BarSip { public long Id; public int Side, Stage, Tries; public Vector3 At; public float Yaw; public double Since, Next; public bool Goes, Only; public LeanHand? Hand; public Vector3 Wrist; }
    private BarSip? rpBar;

    internal (bool Resting, bool Goes)? RpBarAt(long id) => rpBar is { } bar && bar.Id == id ? (bar.Stage == 5, bar.Goes) : null;
    internal RpItem? RpBarHeld(int side) => rpBar is { } bar && bar.Side == side && props.Find(bar.Id, out var item) && !item.Going ? item : null;

    /// <summary>The hand may come back to this grip, if the glass is still there and nothing else has taken its place.</summary>
    internal Func<bool>? RpBarReturn(int side) {
        if(rpBar is not { Stage: 5 } bar || bar.Side != side) return null;
        var grip = props.Find(bar.Id, out var held) ? held.P.AsGripped : null;
        return () => {
            if(!props.Find(bar.Id, out var cup) || !cup.P.Placed || cup.Going || Vector3.Distance(cup.P.PutAt, bar.At) > .02f || rpBar != null) return false;
            cup.P.AsGripped = grip;
            (rpBar, bar.Stage, bar.Since, bar.Tries) = (bar, 5, clock.Elapsed.TotalSeconds, 0);
            return true;
        };
    }

    /// <summary>Finish this sip and leave the hand on the glass.</summary>
    internal bool RpStopSipping(long id) {
        if(rpBar is not { Goes: true } bar || bar.Id != id) return false;
        bar.Goes = false;
        return true;
    }

    internal static bool RpSips(Prop p) => p.Rig.Kind == "drink" && p.Rig.Spout.Length == 0 && p.Fill > .001f;

    /// <summary>goes: one sip after another by itself, now and then. only: just the hand on it.</summary>
    internal void RpBarSip(RpItem item, bool goes = false, bool only = false) {
        if(SelfActor() is not { } me) return;
        propDoings.Say(string.Empty);
        // (the hand that's on it already: that one)
        if(rpBar is { } had && had.Id == item.P.Id && had.Stage == 5) { (had.Goes, had.Next) = (goes, 0); if(!only) (had.Stage, had.Since) = (1, clock.Elapsed.TotalSeconds); return; }
        var side = propDoings.RpHandFor(me.Address, item.P.Grip.At);
        if(side < 0) { propDoings.Say("Your hands are full."); return; }
        if(!placed.Adopt(item)) return;
        RpBarEnd();
        rpBar = new BarSip { Id = item.P.Id, Side = side, At = item.P.PutAt, Yaw = item.P.PutYaw, Since = clock.Elapsed.TotalSeconds, Goes = goes, Only = only };
    }

    /// <summary>The hand off it.</summary>
    internal void RpBarEnd() {
        if(rpBar is { } bar && SelfActor() is { } me && surfaces.Leans.At(me.Address, bar.Side) is { } lean && lean.Bar == bar.Id) lean.LetGo();
        if(rpBar is { } over && props.Find(over.Id, out var item)) { item.P.GoesBack = false; if(item.P.Placed) item.P.AsGripped = null; }
        rpBar = null;
    }

    /// <summary>A hand wanted for something else: off what it's on.</summary>
    internal void RpHandOff(nint me, int side) {
        surfaces.Remember(me, side);
        if(surfaces.Leans.At(me, side) is { } lean) lean.LetGo();
        if(rpBar is { } bar && bar.Side == side) RpBarEnd();
    }

    /// <summary>A click on an old bubble doesn't take up a glass the hand has since let go of.</summary>
    internal Action RpBarPickup(RpItem item) {
        var then = rpBar;
        return () => { if(rpBar == then) RpBarTake(item); };
    }

    /// <summary>Taken up for good, in the grip it's in.</summary>
    internal void RpBarTake(RpItem item) {
        if(rpBar is not { } bar || bar.Id != item.P.Id || !item.P.Placed) return;
        propDoings.RpTakeUp(item, bar.Side, true);
        if(item.P.Placed) return;
        item.P.GoesBack = false;
        if(surfaces.Leans.At((nint)item.P.Owner, bar.Side) is { } lean && lean.Bar == bar.Id) lean.LetGo();
        rpBar = null;
    }

    /// <summary>A hand round what stands there. False: not yet, or it doesn't get there.</summary>
    private bool RpBarHand(nint me, RpItem item, int side) {
        if(!propHands.RpTrack(me) || propHands.RpArmOf(me, side) is not { } arm || !surfaces.Can(me, side) || !Root(me, out var rootAt, out var rootTurn, out _)) return false;
        var p = item.P;
        var at = p.Grip.At;
        var out_ = SafeNormal(new Vector3(rootAt.X - at.X, 0, rootAt.Z - at.Z), Vector3.Transform(-Vector3.UnitZ, rootTurn));
        var spot = new LeanSpot(at, out_, Array.Empty<Vector3>(), Array.Empty<Vector3>(), RpRound(p), Vector3.UnitY) { Seen = at, Keep = standing.Keep(me, at), Upright = true };
        var lean = new LeanHand { Bar = p.Id };
        if(!surfaces.Put(me, side, arm, lean, spot)) return false;
        // (which way round it is in that hand: taken up, it's to stay so)
        p.AsGripped = RpRollIn(lean.Fingers, p.Grip.Turn);
        grips.Ready(RpCupHow(p), arm.Form!, arm.HandLength * arm.WorldScale, p.Size, p.Rig.Anchor.Z);
        surfaces.Leans.Rest(me, side, lean);
        return true;
    }

    /// <summary>How far round itself something that stands there is from the side a hand has it by (radians).</summary>
    internal static float RpRollIn(Vector3 side, Quaternion turn) { var q = Quaternion.Normalize(Quaternion.Inverse(RpCarry.Turned(Vector3.UnitY, side)) * turn); return SwingWrap(2 * MathF.Atan2(q.Z, q.W)); }

    /// <summary>How thick it is where it's held (half), as a hand can be closed round.</summary>
    internal static float RpRound(Prop p) => RpRound(p, p.Rig.Anchor.Z);
    internal static float RpRound(Prop p, float z) {
        var inner = p.Rig.Inner;
        var r = inner.Length == 0 ? .02f : inner[^1][1];
        for(var i = 1; i < inner.Length; i++) if(z <= inner[i][0]) { r = inner[i - 1][1] + (inner[i][1] - inner[i - 1][1]) * Math.Clamp((z - inner[i - 1][0]) / MathF.Max(inner[i][0] - inner[i - 1][0], 1e-6f), 0, 1); break; }
        return Math.Clamp((r + p.Rig.Shell) * p.Size, .006f, .048f);
    }

    /// <summary>(The UI, every frame) one thing after the other.</summary>
    internal void RpBarOn() {
        if(rpBar is not { } bar) return;
        if(SelfActor() is not { } me || props.Scene is not { } scene || !props.Find(bar.Id, out var item) || item.Going || item.From.Length > 0) { RpBarEnd(); return; }
        var p = item.P;
        var now = clock.Elapsed.TotalSeconds;
        var waited = now - bar.Since;
        surfaces.View.LookedAt(Environment.TickCount64 - (bar.Stage is 0 or 4 ? 0 : 1000));
        void To(int stage) => (bar.Stage, bar.Since, bar.Tries) = (stage, now, 0);
        var lean = surfaces.Leans.At(me.Address, bar.Side);
        var on = lean is { Going: false } && lean.Bar == bar.Id;
        var arm = propHands.RpArmOf(me.Address, bar.Side);
        // (only had up for it: held from where it stands, and they stay leant to that)
        p.GoesBack = bar.Stage is 1 or 2 or 3 or 4;
        if(on && arm is { } up && bar.Stage is 0 or 1 or 5) bar.Wrist = up.WristWorld;
        if(bar.Stage is 1 or 2 or 3 or 4 && bar.Wrist != Vector3.Zero) standing.Reaches(me.Address, bar.Side, bar.Wrist);
        switch(bar.Stage) {
            case 0:                                          // the hand to it, and you
                if(!on) { if(waited > .12) RpBarHand(me.Address, item, bar.Side); if(waited > 2.2) To(bar.Only ? 9 : 1); break; }
                if(bar.Only) { To(5); break; }
                if(arm is { Weight: > .96f } && standing.ToGo(me.Address) < .06f || waited > 4) To(1);
                break;
            case 1:                                          // up with it
                if(!p.Placed) { To(2); break; }
                // (in the grip it's in: how, known by now - else as any is)
                if(on && arm is { Form: { } form } ready && !grips.Ready(RpCupHow(p), form, ready.HandLength * ready.WorldScale, p.Size, p.Rig.Anchor.Z) && waited < 1.5) break;
                if(on) { bar.Hand = lean; lean!.LetGo(); }
                if(on || waited > .05) { propDoings.RpTakeUp(item, bar.Side, on); if(p.Placed && ++bar.Tries > 4) To(9); else if(!p.Placed) To(2); }
                break;
            case 2:                                          // drunk from
                if(p.Side == null) { To(9); break; }
                if(!p.Busy && item.Way.Over >= 1 && arm is { Weight: > .9f } || waited > 2) { propDoings.RpDo(item, Use.Sip); To(3); }
                break;
            case 3:                                          // down again
                if(p.Busy || waited < .1) break;
                if(p.Side == null) { To(4); break; }
                if(!scene.Place(me.Address, p.Id, bar.At, bar.Yaw) && ++bar.Tries > 30) To(9);
                else if(p.Busy) To(4);
                break;
            case 4:                                          // and the hand stays
                if(!p.Placed) { if(waited > 4) To(9); break; }
                // (the very same grip as before, not another found for it)
                if(!on && bar.Hand is { } same && p.AsGripped != null && surfaces.Can(me.Address, bar.Side)) { same.Resume(); surfaces.Leans.Rest(me.Address, bar.Side, same); bar.Hand = null; on = true; }
                if(on || RpBarHand(me.Address, item, bar.Side)) { To(5); bar.Next = now + 9 + 16 * Random.Shared.NextDouble(); }
                else if(waited > 2.2) To(9);
                break;
            case 5:
                if(!on || !p.Placed || Vector3.Distance(p.PutAt, bar.At) > .02f) { RpBarEnd(); break; }
                if(!bar.Goes) break;
                if(!RpSips(p)) bar.Goes = false; else if(bar.Next > 0 && now > bar.Next && !p.Busy) To(1);
                break;
            default: RpBarEnd(); break;
        }
    }
}

internal sealed partial class Bartending {
    // ---- some more of something: out of its bottle, by the other hand

    /// <summary>Something to go in a glass: for as long as it was pressed, that much of it.</summary>
    private sealed class RpAdding {
        public long Into, From;                              // (From: the bottle out for it)
        public required string Thing;
        public bool Slowly, Pressed = true, Bare;            // (Bare: no hand to pour it)
        public float Ml = RpSplash, Had, Since, In;          // (how much, how much there'll be in it before; In: gone in with no hand)
    }
    private const float RpSplash = 15;                       // (ml: a click's worth)
    private readonly Queue<RpAdding> rpAdds = new();
    private RpAdding? rpAddNow, rpAddPours;                  // (the one pressed, the one being poured)
    private static bool RpPressed => ImGui.IsMouseDown(ImGuiMouseButton.Left);

    /// <summary>What it comes out of.</summary>
    internal static string RpComesIn(string thing) => thing switch {
        "vodka" or "gin" or "rum" or "tequila" => "rp_vodka",
        "whiskey" or "brandy" or "darkrum" => "rp_whiskey",
        "herbal" or "coffeeliqueur" or "bitterorange" or "redvermouth" or "dryvermouth" or "amaretto" or "orangeliqueur" or "blueliqueur" or "irishcream" or "melonliqueur" or "peachliqueur" or "elderflower" or "mintliqueur" or "absinthe" => "rp_liqueur",
        "redwine" or "whitewine" or "rose" => "rp_winebottle", "champagne" => "rp_champagne", "sake" => "rp_sake", "beer" or "cider" => "rp_beer_lager", "stout" => "rp_beer_amber",
        "espresso" or "coffee" or "coldbrew" => "rp_coffeepot",
        "blacktea" or "greentea" or "herbtea" or "fruittea" or "mintea" or "chai" or "matcha" or "hotwater" => "rp_teapot",
        "milk" or "foam" or "creamy" or "oatmilk" or "coconut" or "icecream" or "cocoa" or "whitecocoa" or "taro" or "cookie" => "rp_milkjug",
        "cola" or "creamsoda" => "rp_can_cola", "lemonade" or "gingerale" or "orangesoda" => "rp_can_citrus", "energy" => "rp_can_energy", "water" or "soda" or "tonic" => "rp_water",
        "sugar" or "vanilla" or "caramel" or "chocsyrup" or "honey" or "mintsyrup" or "melonsyrup" or "grenadine" or "bluerasp" => "rp_syrup",
        _ => "rp_juice",
    };

    internal void RpAdd(RpItem into, string thing, bool slowly) {
        if(SelfActor() is not { } me || props.Scene is not { } scene) return;
        propDoings.Say(string.Empty);
        if(into.P.Fill >= .995f) { propDoings.Say("It's full."); return; }
        // (no hand for it: it's in there all the same)
        var had = into.P.Ml;
        foreach(var one in rpAdds) if(one.Into == into.P.Id) had += one.Ml;
        if(rpAddPours is { } pours && pours.Into == into.P.Id) had += MathF.Max(0, pours.Ml - scene.PouredMl(pours.From));
        if(had > into.P.Capacity - 1) { propDoings.Say("It's full."); return; }
        var add = new RpAdding { Into = into.P.Id, Thing = thing, Slowly = slowly, Had = had, Bare = rpAdds.Count == 0 && rpAddPours == null && !into.P.Busy && RpAddHand(me.Address, into) < 0 };
        add.Ml = MathF.Min(RpSplash, into.P.Capacity - had);
        if(!add.Bare) { if(rpAdds.Count >= 8) return; rpAdds.Enqueue(add); }
        rpAddNow = add;
    }

    /// <summary>How fast it goes in (ml a second): a lot at once into a big one, a thread of it into a shot or down the side.</summary>
    internal static float RpAddRuns(Prop into, bool slowly) => slowly || into.Capacity < 150 ? PropScene.Runs : PropScene.RunsFast;

    /// <summary>(The UI, every frame) the one that's pressed: more and more of it, how full that makes it by the mouse. Let go of: that much.</summary>
    private void RpAddHolds(nint me, PropScene scene, float dt) {
        if(rpAddNow is { } now) {
            if(!props.Find(now.Into, out var into) || into.Going) { rpAddNow = null; now.Pressed = false; return; }
            var p = into.P;
            now.Pressed = RpPressed;
            // (a click's a click)
            if(now.Pressed && (now.Since += dt) > .25f) now.Ml = MathF.Min(now.Ml + RpAddRuns(p, now.Slowly) * dt, p.Capacity - now.Had);
            if(now.Bare && now.Ml - now.In is var owed && (owed >= 1.5f || !now.Pressed && owed >= .5f)) {
                if(!scene.AddTo(me, now.Into, now.Thing, owed, now.Slowly)) { propDoings.Say(scene.Reason); rpAddNow = null; return; }
                now.In = now.Ml;
            }
            var full = Math.Clamp((now.Had + now.Ml) / p.Capacity, 0, 1);
            if(now.Pressed) RpAddSays(FormattableString.Invariant($"{RpRecipes.Things[now.Thing].Name}: {full * 100:0}% full"), full >= .995f ? "To the brim" : "Let go when it's enough");
            else rpAddNow = null;
        }
        // (its bottle: poured till that much is in, however long it took to get there)
        if(rpAddPours is not { } pours || propWaits.Together == pours.From || propDoings.RpOnWay) return;
        if(props.Find(pours.From, out var from) && !from.Going && scene.Doing(pours.From) is { Action: Use.Pour }) { scene.PourUpto(pours.From, pours.Pressed ? float.PositiveInfinity : pours.Ml); pours.In = scene.PouredMl(pours.From); return; }
        rpAddPours = null;
        // (it ran out before that: another one)
        if(from is { P.Ml: < 1 } && pours.Ml - pours.In > 2) { pours.Ml -= pours.In; pours.Had += pours.In; pours.In = 0; pours.From = 0; rpAdds.Enqueue(pours); }
    }
    internal static void RpAddSays(string much, string what) => PluginTip.Show(much, what);
    private int RpAddHand(nint me, RpItem into) => into.P.Side is { } hand ? propDoings.FreeHand(me, 1 - RpSide(hand)) ? 1 - RpSide(hand) : -1 : propDoings.RpHandFor(me, into.P.Grip.At);

    /// <summary>(The UI, every frame) the next of them, once the last's put away.</summary>
    internal void RpAddOn(float dt) {
        if(rpAddNow != null || rpAddPours != null) { if(SelfActor() is { } self && props.Scene is { } on) RpAddHolds(self.Address, on, dt); else rpAddNow = rpAddPours = null; }
        if(rpAdds.Count == 0 || propWaits.Together != null || propDoings.RpOnWay || rpAddPours != null) return;
        if(SelfActor() is not { } me || props.Scene is not { } scene) { rpAdds.Clear(); return; }
        if(props.All.Any(i => i.Lent && i.P.Owner == me.Address)) return;
        var add = rpAdds.Peek();
        if(!props.Find(add.Into, out var into) || into.Going || into.P.Owner != me.Address && !into.P.Placed || into.P.Fill >= .995f) { rpAdds.Dequeue(); return; }
        if(into.P.Busy) return;
        rpAdds.Dequeue();
        RpPourSome(me.Address, scene, into, add.Thing, add.Ml, add.Slowly, add);
    }

    private float rpPourMl;                                  // (how much of it the next one lent pours)

    internal bool RpAddingFrom(long id) => rpAddPours?.From == id;

    /// <summary>A bottle lent for a recipe pours a set amount. For a press, how much is decided as it goes.</summary>
    internal (bool Fast, bool Hold, float Ml) RpPourFor(long from, Prop into) =>
        rpAddPours is { } add && add.From == from ? (RpAddRuns(into, add.Slowly) > PropScene.Runs, true, 0f) : (rpPourMl > 90, false, rpPourMl);

    /// <summary>So much of something out of its bottle, by the hand that's free. add: as much as it's pressed for. No hand for it: it's in there all the same.</summary>
    private void RpPourSome(nint me, PropScene scene, RpItem into, string thing, float ml, bool slowly, RpAdding? add = null) {
        var side = RpAddHand(me, into);
        if(side < 0 || into.P.Placed && !placed.Adopt(into)) { scene.AddTo(me, into.P.Id, thing, ml, slowly); return; }
        propDoings.Sips.RpHandOff(me, side);
        if(propDoings.Equip(me, side, RpComesIn(thing), ml > 60 || add != null ? .95f : .7f) is not { } from) { scene.AddTo(me, into.P.Id, thing, ml, slowly); return; }
        from.Lent = true;
        from.Has = thing;
        scene.Holds(from.P.Id, thing, slowly);
        scene.Make(from.P.Id, true, true);                   // (up from their back with it, not from nowhere)
        rpPourMl = ml;
        if(add != null) (add.From, rpAddPours) = (from.P.Id, add);
        propWaits.Models(from.P.Id, Use.Pour, into.P.Id, clock.Elapsed.TotalSeconds);
    }
}

public sealed partial class Plugin {
    // ---- the grab key, and a click where it's to stand

    private long rpGrabPlaceAt;                              // (being shown there now)

    /// <summary>(The grab key held, nobody under the mouse) what's in a hand shown where it'd stand; that hand's button: put there. False: nothing of the kind.</summary>
    private bool RpPlaceByGrab(Vector2 mouse) {
        if(props.Scene is not { } scene || placedProps.IsPlacing || propDoings.RpOnWay || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out _, out _)) return false;
        RpItem? In(int side) => props.Has(me.Address, side) is { Lent: false, P: { Busy: false, Pack: null } } item && item.P.Rig.Kind is not ("rope" or "hose") ? item : null;
        var clicked = grabbing.HandClicked(1) ? 1 : grabbing.HandClicked(0) ? 0 : -1;
        var item = clicked >= 0 ? In(clicked) : In(1) ?? In(0);
        if(item == null) return false;
        leanView.Look(Environment.TickCount64);
        var p = item.P;
        var flat = surfaceLook.SpotFor(mouse, rootAt, p, false, out var spot, out var why);
        var near = Vector3.Distance(spot, rootAt) < PropScene.PutReach - .6f;
        if(!flat) { if(clicked >= 0) propDoings.Say(why); if(overlay.Has(OverlayLayer.Prop)) propGhost.Drop(); return clicked >= 0; }
        var toMe = rootAt - spot;
        var yaw = MathF.Atan2(toMe.X, toMe.Z) + PropScene.LaidBy(p);
        propGhost.Show(p, PropScene.Resting(p.Rig, p.Size, spot, PropScene.PutWay(p, yaw)), near);
        rpGrabPlaceAt = Environment.TickCount64;
        if(near) propFaces.Heads.LookAt(me.Address, spot, .25f);
        leanPicker.HideWish();
        if(clicked < 0) return true;
        if(!near) { propDoings.Say("Too far away. Step closer."); return true; }
        propDoings.Say(string.Empty);
        propDoings.RpUpTo(spot, clicked, () => { if(!scene.Place(me.Address, p.Id, spot, yaw)) propDoings.Say(scene.Reason); });
        return true;
    }
}

internal sealed partial class PropDoings {
    /// <summary>There's a prop in that hand of yours: it neither grabs nor slaps anyone.</summary>
    internal bool RpHandFull(int side) => props.Scene != null && SelfActor() is { } me && props.Has(me.Address, side) != null;

    private long rpFullAt;
    private int rpFullSide;

    /// <summary>(As a press begins) whether that hand can't for what's in it: said by the mouse for a moment.</summary>
    internal bool RpFullPress(int side) {
        if(!config.UseHands || !RpHandFull(side)) return false;
        (rpFullAt, rpFullSide) = (Environment.TickCount64, side);
        return true;
    }

    internal void RpFullSay() {
        if(Environment.TickCount64 - rpFullAt < 1600) PluginTip.Text($"Your {(rpFullSide == 0 ? "left" : "right")} hand is full.");
    }
}

public sealed partial class Plugin {
    /// <summary>That hand's on someone: what's in it is out of the way till it's back.</summary>
    private bool RpStowed(nint who, int side) {
        var held = SelfActor()?.Address == who ? hands : RemoteFor(who)?.Hands;
        return held != null && held[side] is { Releasing: false };
    }
}
