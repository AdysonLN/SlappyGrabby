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
public sealed partial class Plugin {
    // ---- up to it first (the steps are SurfaceBody.cs's: only how it's drawn, and you stay there till you walk off)

    private (Vector3 At, int Side, Action Does, double Since, bool Went, Vector3? Hand)? rpStep;
    private bool rpArrived;

    /// <summary>Does that hand get there from where you are?</summary>
    private bool RpArmGets(nint me, int side, Vector3 at, float share = .80f) =>
        RpTrack(me) && rpArms.TryGetValue((me, side), out var arm) && LeanArm(me, side, arm) is { } b && Vector3.Distance(at, b.Shoulder) <= share * arm.Length * b.Scale;

    /// <summary>hand: where that wrist's to be for it, if that's not just over it (a bottle's beside the glass it's poured into, not above it).</summary>
    private void RpUpTo(Vector3 at, int side, Action does, Vector3? hand = null) {
        if(SelfActor() is not { } me || !config.GrabObjects || leanStayOff || side is not (0 or 1) || (hand is { } there ? RpArmGets(me.Address, side, there, .90f) : RpArmGets(me.Address, side, at + Vector3.UnitY * .18f))) { rpStep = null; does(); return; }
        rpStep = (at, side, does, clock.Elapsed.TotalSeconds, false, hand);
    }

    /// <summary>(The UI, every frame) on the way there.</summary>
    private void RpStepOn() {
        if(rpStep is not { } step) return;
        if(SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) { rpStep = null; return; }
        var waited = clock.Elapsed.TotalSeconds - step.Since;
        leanLooks = Environment.TickCount64;                 // (the body's read, what stands there's looked at)
        if(step.Hand is { } to) rpReaches[(me.Address, step.Side)] = (to, Environment.TickCount64);
        if(!step.Went) {
            if(GameGui.WorldToScreen(step.At, out var on)) { overlay.Show(OverlayLayer.Surface, new SurfaceWish(SurfaceUv(on), .05f, step.At, leanLooks, OverlayView())); LeanLookWide(me.Address, step.At); }
            if(waited < .22 || !leanBodies.TryGetValue(me.Address, out var body) && waited < 1) return;
            if(body == null || !LeanFree(me.Address)) { rpStep = null; step.Does(); return; }
            var scale = MathF.Max(rootScale.Y, .05f);
            var wrist = Vector3.Transform((step.Hand ?? step.At + Vector3.UnitY * (.18f * scale)) - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            var stands = LeanStands(body.Base, step.Side == 0 ? wrist : null, step.Side == 1 ? wrist : null, LeanGoes(body.Base, wrist, LeanKeep(me.Address, step.At) / scale));
            if(stands.To(body.Goal) > .03f) (body.Goal, body.Stays) = (stands, true);
            rpStep = step with { Went = true, Since = clock.Elapsed.TotalSeconds };
            return;
        }
        // (walked off instead)
        if(!leanBodies.TryGetValue(me.Address, out var now) || now.Fast > .5f) { rpStep = null; return; }
        if(waited < 3 && (waited < .1 || now.ToGo > .04f || now.Feet[0].Done < 1 || now.Feet[1].Done < 1)) return;
        rpStep = null;
        step.Does();
    }

    // ---- a sip of what stands there: taken up, drunk from, down again on the same spot, the hand left round it

    internal sealed class BarSip { public long Id; public int Side, Stage, Tries; public Vector3 At; public float Yaw; public double Since, Next; public bool Goes, Only; public LeanHand? Hand; public Vector3 Wrist; }
    private BarSip? rpBar;

    internal static bool RpSips(Prop p) => p.Rig.Kind == "drink" && p.Rig.Spout.Length == 0 && p.Fill > .001f;

    /// <summary>goes: one sip after another by itself, now and then. only: just the hand on it.</summary>
    private void RpBarSip(RpItem item, bool goes = false, bool only = false) {
        if(SelfActor() is not { } me) return;
        rpSaid = string.Empty;
        // (the hand that's on it already: that one)
        if(rpBar is { } had && had.Id == item.P.Id && had.Stage == 5) { (had.Goes, had.Next) = (goes, 0); if(!only) (had.Stage, had.Since) = (1, clock.Elapsed.TotalSeconds); return; }
        var side = RpHandFor(me.Address, item.P.Grip.At);
        if(side < 0) { rpSaid = "Your hands are full."; return; }
        if(!RpAdopt(item)) return;
        RpBarEnd();
        rpBar = new BarSip { Id = item.P.Id, Side = side, At = item.P.PutAt, Yaw = item.P.PutYaw, Since = clock.Elapsed.TotalSeconds, Goes = goes, Only = only };
    }

    /// <summary>The hand off it.</summary>
    private void RpBarEnd() {
        if(rpBar is { } bar && SelfActor() is { } me && leans.TryGetValue((me.Address, bar.Side), out var lean) && lean.Bar == bar.Id) lean.Going = true;
        if(rpBar is { } over && rpItems.TryGetValue(over.Id, out var item)) { item.P.GoesBack = false; if(item.P.Placed) item.P.AsGripped = null; }
        rpBar = null;
    }

    /// <summary>A hand wanted for something else: off what it's on.</summary>
    private void RpHandOff(nint me, int side) {
        LeanRemember(me, side);
        if(leans.TryGetValue((me, side), out var lean)) lean.Going = true;
        if(rpBar is { } bar && bar.Side == side) RpBarEnd();
    }

    /// <summary>Taken up for good, in the grip it's in.</summary>
    private void RpBarTake(RpItem item, BarSip bar) {
        if(rpBar != bar || !item.P.Placed) return;
        RpTakeUp(item, bar.Side, true);
        if(item.P.Placed) return;
        item.P.GoesBack = false;
        if(leans.TryGetValue(((nint)item.P.Owner, bar.Side), out var lean) && lean.Bar == bar.Id) lean.Going = true;
        rpBar = null;
    }

    /// <summary>A hand round what stands there. False: not yet, or it doesn't get there.</summary>
    private bool RpBarHand(nint me, RpItem item, int side) {
        if(!RpTrack(me) || !rpArms.TryGetValue((me, side), out var arm) || !LeanCan(me, side) || !Root(me, out var rootAt, out var rootTurn, out _)) return false;
        var p = item.P;
        var at = p.Grip.At;
        var out_ = SafeNormal(new Vector3(rootAt.X - at.X, 0, rootAt.Z - at.Z), Vector3.Transform(-Vector3.UnitZ, rootTurn));
        var spot = new LeanSpot(at, out_, Array.Empty<Vector3>(), Array.Empty<Vector3>(), RpRound(p), Vector3.UnitY) { Seen = at, Keep = LeanKeep(me, at), Upright = true };
        var lean = new LeanHand { Bar = p.Id };
        if(!LeanPut(me, side, arm, lean, spot)) return false;
        // (which way round it is in that hand: taken up, it's to stay so)
        p.AsGripped = RpRollIn(lean.Fingers, p.Grip.Turn);
        grips.Ready(RpCupHow(p), arm.Form!, arm.HandLength * arm.WorldScale, p.Size, p.Rig.Anchor.Z);
        leans[(me, side)] = lean;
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
    private void RpBarOn() {
        if(rpBar is not { } bar) return;
        if(SelfActor() is not { } me || rpScene is not { } scene || !rpItems.TryGetValue(bar.Id, out var item) || item.Going || item.From.Length > 0) { RpBarEnd(); return; }
        var p = item.P;
        var now = clock.Elapsed.TotalSeconds;
        var waited = now - bar.Since;
        leanLooks = Math.Max(leanLooks, Environment.TickCount64 - (bar.Stage is 0 or 4 ? 0 : 1000));
        void To(int stage) => (bar.Stage, bar.Since, bar.Tries) = (stage, now, 0);
        leans.TryGetValue((me.Address, bar.Side), out var lean);
        var on = lean is { Going: false } && lean.Bar == bar.Id;
        var arm = rpArms.GetValueOrDefault((me.Address, bar.Side));
        // (only had up for it: held from where it stands, and they stay leant to that)
        p.GoesBack = bar.Stage is 1 or 2 or 3 or 4;
        if(on && arm != null && bar.Stage is 0 or 1 or 5) bar.Wrist = arm.WristWorld;
        if(bar.Stage is 1 or 2 or 3 or 4 && bar.Wrist != Vector3.Zero) rpReaches[(me.Address, bar.Side)] = (bar.Wrist, Environment.TickCount64);
        switch(bar.Stage) {
            case 0:                                          // the hand to it, and you
                if(!on) { if(waited > .12) RpBarHand(me.Address, item, bar.Side); if(waited > 2.2) To(bar.Only ? 9 : 1); break; }
                if(bar.Only) { To(5); break; }
                if(arm is { Weight: > .96f } && (!leanBodies.TryGetValue(me.Address, out var body) || body.ToGo < .06f) || waited > 4) To(1);
                break;
            case 1:                                          // up with it
                if(!p.Placed) { To(2); break; }
                // (in the grip it's in: how, known by now - else as any is)
                if(on && arm is { Form: { } form } && !grips.Ready(RpCupHow(p), form, arm.HandLength * arm.WorldScale, p.Size, p.Rig.Anchor.Z) && waited < 1.5) break;
                if(on) (bar.Hand, lean!.Going) = (lean, true);
                if(on || waited > .05) { RpTakeUp(item, bar.Side, on); if(p.Placed && ++bar.Tries > 4) To(9); else if(!p.Placed) To(2); }
                break;
            case 2:                                          // drunk from
                if(p.Side == null) { To(9); break; }
                if(!p.Busy && item.Over >= 1 && arm is { Weight: > .9f } || waited > 2) { RpDo(item, Use.Sip); To(3); }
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
                if(!on && bar.Hand is { } same && p.AsGripped != null && LeanCan(me.Address, bar.Side)) { (same.Going, same.GoneFor, same.FarFor) = (false, 0, 0); leans[(me.Address, bar.Side)] = same; bar.Hand = null; on = true; }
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

    // ---- some more of something: out of its bottle, by the other hand

    /// <summary>Something to go in a glass: for as long as it was pressed, that much of it.</summary>
    internal sealed class RpAdding {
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

    private void RpAdd(RpItem into, string thing, bool slowly) {
        if(SelfActor() is not { } me || rpScene is not { } scene) return;
        rpSaid = string.Empty;
        if(into.P.Fill >= .995f) { rpSaid = "It's full."; return; }
        // (no hand for it: it's in there all the same)
        var had = into.P.Ml;
        foreach(var one in rpAdds) if(one.Into == into.P.Id) had += one.Ml;
        if(rpAddPours is { } pours && pours.Into == into.P.Id) had += MathF.Max(0, pours.Ml - scene.PouredMl(pours.From));
        if(had > into.P.Capacity - 1) { rpSaid = "It's full."; return; }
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
            if(!rpItems.TryGetValue(now.Into, out var into) || into.Going) { rpAddNow = null; now.Pressed = false; return; }
            var p = into.P;
            now.Pressed = RpPressed;
            // (a click's a click)
            if(now.Pressed && (now.Since += dt) > .25f) now.Ml = MathF.Min(now.Ml + RpAddRuns(p, now.Slowly) * dt, p.Capacity - now.Had);
            if(now.Bare && now.Ml - now.In is var owed && (owed >= 1.5f || !now.Pressed && owed >= .5f)) {
                if(!scene.AddTo(me, now.Into, now.Thing, owed, now.Slowly)) { rpSaid = scene.Reason; rpAddNow = null; return; }
                now.In = now.Ml;
            }
            var full = Math.Clamp((now.Had + now.Ml) / p.Capacity, 0, 1);
            if(now.Pressed) RpAddSays(FormattableString.Invariant($"{RpRecipes.Things[now.Thing].Name}: {full * 100:0}% full"), full >= .995f ? "To the brim" : "Let go when it's enough");
            else rpAddNow = null;
        }
        // (its bottle: poured till that much is in, however long it took to get there)
        if(rpAddPours is not { } pours || rpWithNext?.One == pours.From || rpStep != null) return;
        if(rpItems.TryGetValue(pours.From, out var from) && !from.Going && scene.Doing(pours.From) is { Action: Use.Pour }) { scene.PourUpto(pours.From, pours.Pressed ? float.PositiveInfinity : pours.Ml); pours.In = scene.PouredMl(pours.From); return; }
        rpAddPours = null;
        // (it ran out before that: another one)
        if(from is { P.Ml: < 1 } && pours.Ml - pours.In > 2) { pours.Ml -= pours.In; pours.Had += pours.In; pours.In = 0; pours.From = 0; rpAdds.Enqueue(pours); }
    }
    internal static void RpAddSays(string much, string what) => PluginTip.Show(much, what);
    private int RpAddHand(nint me, RpItem into) => into.P.Side is { } hand ? RpFreeHand(me, 1 - RpSide(hand)) ? 1 - RpSide(hand) : -1 : RpHandFor(me, into.P.Grip.At);

    /// <summary>(The UI, every frame) the next of them, once the last's put away.</summary>
    private void RpAddOn(float dt) {
        if(rpAddNow != null || rpAddPours != null) { if(SelfActor() is { } self && rpScene is { } on) RpAddHolds(self.Address, on, dt); else rpAddNow = rpAddPours = null; }
        if(rpAdds.Count == 0 || rpWithNext != null || rpStep != null || rpAddPours != null) return;
        if(SelfActor() is not { } me || rpScene is not { } scene) { rpAdds.Clear(); return; }
        if(rpItems.Values.Any(i => i.Lent && i.P.Owner == me.Address)) return;
        var add = rpAdds.Peek();
        if(!rpItems.TryGetValue(add.Into, out var into) || into.Going || into.P.Owner != me.Address && !into.P.Placed || into.P.Fill >= .995f) { rpAdds.Dequeue(); return; }
        if(into.P.Busy) return;
        rpAdds.Dequeue();
        RpPourSome(me.Address, scene, into, add.Thing, add.Ml, add.Slowly, add);
    }

    private float rpPourMl;                                  // (how much of it the next one lent pours)

    /// <summary>So much of something out of its bottle, by the hand that's free. add: as much as it's pressed for. No hand for it: it's in there all the same.</summary>
    private void RpPourSome(nint me, PropScene scene, RpItem into, string thing, float ml, bool slowly, RpAdding? add = null) {
        var side = RpAddHand(me, into);
        if(side < 0 || into.P.Placed && !RpAdopt(into)) { scene.AddTo(me, into.P.Id, thing, ml, slowly); return; }
        RpHandOff(me, side);
        if(RpEquip(me, side, RpComesIn(thing), ml > 60 || add != null ? .95f : .7f, out rpSaid) is not { } from) { scene.AddTo(me, into.P.Id, thing, ml, slowly); return; }
        from.Lent = true;
        from.Has = thing;
        scene.Holds(from.P.Id, thing, slowly);
        scene.Make(from.P.Id, true, true);                   // (up from their back with it, not from nowhere)
        rpPourMl = ml;
        if(add != null) (add.From, rpAddPours) = (from.P.Id, add);
        rpWithNext = (from.P.Id, into.P.Id, Use.Pour, true, clock.Elapsed.TotalSeconds);
    }

    /// <summary>What's to be done with a drink that's put down (its menu).</summary>
    private void RpDrinkMore(RpItem item, nint me) {
        var p = item.P;
        var free = RpHandFor(me, p.Grip.At) >= 0 || rpBar?.Id == p.Id;
        void Line(string name, bool can, Action does) { ImGui.BeginDisabled(!can); if(ImGui.Selectable(name)) does(); ImGui.EndDisabled(); }
        var shut = p.Rig.Cap.Length > 0 || p.Rig.Tab.Length > 0;
        if(shut && !p.Uncapped) Line("Open it", true, () => { if(RpAdopt(item)) rpScene?.SetCap(p.Id, true); });
        if(p.Rig.Spout.Length == 0) {
            Line("Sip", free && RpSips(p), () => RpBarSip(item));
            if(rpBar is { Goes: true } bar && bar.Id == p.Id) Line("Stop sipping", true, () => bar.Goes = false);
            else Line("Keep sipping", free && RpSips(p), () => RpBarSip(item, true));
        }
        if(rpBar?.Id == p.Id) Line("Hand off it", true, RpBarEnd); else Line("Hand on it", free, () => RpBarSip(item, only: true));
        if(!p.Rig.Can && !shut && p.Rig.Spout.Length == 0) {
            Line("Stir it", p.Fill > 0, () => { if(RpAdopt(item)) RpStir(item); });
            if(ImGui.BeginMenu("Add")) { if(RpDrawAdd(ImGui.GetFontSize(), out var slowly, true) is { } thing && RpAdopt(item)) RpAdd(item, thing, slowly); ImGui.EndMenu(); }
            if(GlassTops.Can(p.Rig) != 0 && ImGui.BeginMenu("Toppings")) { RpDrawTops(item); ImGui.EndMenu(); }
            if(rpMaking?.Glass == p.Id) Line("Stop making it", true, RpMakingEnd);
            else if(ImGui.BeginMenu("Make a drink")) { if(RpDrawFor(p.Type, ImGui.GetFontSize()) is { } made) RpMakeIn(item, made); ImGui.EndMenu(); }
        }
        // (nothing's poured into a bottle, a pot)
        if(PropScene.PoursOut(p.Rig) && !p.Rig.Can) Line("Fill it up", p.Fill < .98f, () => { if(RpAdopt(item)) rpScene?.Stock(me, p.Id, p.Capacity, p.Liquid); });
        ImGui.Separator();
    }

    // ---- the grab key, and a click where it's to stand

    private long rpGrabPlaceAt;                              // (being shown there now)

    /// <summary>(The grab key held, nobody under the mouse) what's in a hand shown where it'd stand; that hand's button: put there. False: nothing of the kind.</summary>
    private bool RpPlaceByGrab(Vector2 mouse) {
        if(rpScene is not { } scene || rpPlacing != 0 || rpStep != null || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out _, out _)) return false;
        RpItem? In(int side) => RpHas(me.Address, side) is { Lent: false, P: { Busy: false, Pack: null } } item && item.P.Rig.Kind is not ("rope" or "hose") ? item : null;
        var clicked = handClicked[1] ? 1 : handClicked[0] ? 0 : -1;
        var item = clicked >= 0 ? In(clicked) : In(1) ?? In(0);
        if(item == null) return false;
        leanLooks = Environment.TickCount64;
        var p = item.P;
        var flat = surfaceLook.RpSpotFor(mouse, rootAt, p, false, out var spot, out var why);
        var near = Vector3.Distance(spot, rootAt) < PropScene.PutReach - .6f;
        if(!flat) { if(clicked >= 0) rpSaid = why; if(overlay.Has(OverlayLayer.Prop)) DropRpGhost(); return clicked >= 0; }
        var toMe = rootAt - spot;
        var yaw = MathF.Atan2(toMe.X, toMe.Z) + PropScene.LaidBy(p);
        ShowRpGhost(p, PropScene.Resting(p.Rig, p.Size, spot, PropScene.PutWay(p, yaw)), near);
        rpGrabPlaceAt = Environment.TickCount64;
        if(near) propFaces.Heads.LookAt(me.Address, spot, .25f);
        leanWish = null;
        if(clicked < 0) return true;
        if(!near) { rpSaid = "Too far away. Step closer."; return true; }
        rpSaid = string.Empty;
        RpUpTo(spot, clicked, () => { if(!scene.Place(me.Address, p.Id, spot, yaw)) rpSaid = scene.Reason; });
        return true;
    }

    /// <summary>There's a prop in that hand of yours: it neither grabs nor slaps anyone.</summary>
    private bool RpHandFull(int side) => rpScene != null && SelfActor() is { } me && RpHas(me.Address, side) != null;

    private long rpFullAt;
    private int rpFullSide;

    /// <summary>(As a press begins) whether that hand can't for what's in it: said by the mouse for a moment.</summary>
    private bool RpFullPress(int side) {
        if(!config.UseHands || !RpHandFull(side)) return false;
        (rpFullAt, rpFullSide) = (Environment.TickCount64, side);
        return true;
    }

    private void RpFullSay() {
        if(Environment.TickCount64 - rpFullAt < 1600) PluginTip.Text($"Your {(rpFullSide == 0 ? "left" : "right")} hand is full.");
    }

    /// <summary>That hand's on someone: what's in it is out of the way till it's back.</summary>
    private bool RpStowed(nint who, int side) {
        var held = SelfActor()?.Address == who ? hands : RemoteFor(who)?.Hands;
        return held != null && held[side] is { Releasing: false };
    }
}
