using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using SlappyProps;

namespace GrabbySlappy;

// Beer, cigars, matches, sweets, a hookah, a bong - what's asked of the plugin for them: the thing that's needed for another put in the
// free hand for as long as it takes, one thing done after the other, what's put down used where it stands, and pairs told of it.
public sealed partial class Plugin {
    // ---- something done with two of them, as soon as both are there to be seen
    private (long One, long With, Use Use, bool Lent, double Since)? rpWithNext;
    private long rpCutNext;                                // (a cigar to be lit and puffed on, once its end's off)

    private bool RpHeldAs(nint me, Func<Prop, bool> right, out RpItem item) {
        for(var side = 1; side >= 0; side--) if(props.Has(me, side) is { } had && right(had.P)) { item = had; return true; }
        item = null!;
        return false;
    }

    internal static bool RpBurnsNow(Prop p) => p.Rig.Kind == "match" && p.Lit && p.Fill > .3f;

    /// <summary>Done with that in the other hand: what's there already, or one lent for it.</summary>
    private bool RpWith(RpItem one, Use use, string lends, Func<Prop, bool> right) {
        if(SelfActor() is not { } me || props.Scene == null) return false;
        if(RpHeldAs(me.Address, p => p.Id != one.P.Id && right(p), out var had)) { RpDo(one, use, had.P.Id); return true; }
        foreach(var side in RpHandsBy(me.Address)) {
            if(!RpFreeHand(me.Address, side)) continue;
            if(props.Equip(me.Address, side, lends, 0, out rpSaid) is not { } lent) return false;
            lent.Lent = true;
            rpWithNext = (one.P.Id, lent.P.Id, use, true, clock.Elapsed.TotalSeconds);
            return true;
        }
        rpSaid = "Your other hand is full.";
        return false;
    }

    /// <summary>One taken out of what's in the other hand, or put down.</summary>
    private bool RpTakeFrom(RpItem from, int side) {
        if(SelfActor() is not { } me || props.Scene is not { } scene) return false;
        var rig = from.P.Rig;
        var hookah = rig.Kind == "hookah";
        var slot = hookah ? PropScene.FreePort(from.P) : 0;
        if(from.P.Busy) { rpSaid = "Finish this first."; return false; }
        if(hookah ? slot < 0 : from.P.Count <= 0) { rpSaid = hookah ? "Both hoses are taken." : "It's empty."; return false; }
        if(!RpFreeHand(me.Address, side)) { rpSaid = "Your hand is full."; return false; }
        if(props.Equip(me.Address, side, hookah ? "rp_hose" : RpSmokeOf(rig.Gives), 1, out rpSaid) is not { } one) return false;
        // (seen in there first, then taken)
        if(!scene.TuckIn(one.P.Id, from.P.Id, slot)) { props.Remove(one.P.Id); return false; }
        rpWithNext = (one.P.Id, from.P.Id, Use.TakeFrom, false, clock.Elapsed.TotalSeconds);
        return true;
    }

    /// <summary>The nearest one put down that a hand gets to. Null: none.</summary>
    private RpItem? RpPlacedNear(nint me, Func<Prop, bool> right) {
        if(!Root(me, out var at, out _, out _)) return null;
        RpItem? best = null;
        var near = 1.35f;
        foreach(var item in props.All) {
            if(!item.P.Placed || item.Going || !right(item.P)) continue;
            var off = item.P.Grip.At - at;
            var far = new Vector2(off.X, off.Z).Length();
            if(far < near && MathF.Abs(off.Y) < 1.9f) (near, best) = (far, item);
        }
        return best;
    }

    private RpItem? RpTrayNear(nint me) => RpHeldAs(me, p => p.Rig.Kind == "ashtray", out var held) ? held : RpPlacedNear(me, p => p.Rig.Kind == "ashtray");

    /// <summary>(One of the new ones' buttons) true: seen to. <paramref name="hand"/>: which has what comes of it.</summary>
    private bool RpUseMore(RpItem held, Use use, ref int hand) {
        if(SelfActor() is not { } me || props.Scene is not { } scene) return false;
        var p = held.P;
        switch(use) {
            case Use.Eat when p.Rig.Kind == "bag": rpMunch = rpMunch == p.Id ? 0 : p.Id; return true;
            case Use.TakeFrom: if(RpTakeFrom(held, 1 - hand)) hand = 1 - hand; return true;
            case Use.Snip: RpWith(held, use, "rp_cutter", q => q.Rig.Kind == "cutter"); return true;
            case Use.Strike: RpWith(held, use, "rp_matchbox", q => q.Rig.Kind == "matchbox"); return true;
            // (a cigar with its end on: that off first, then a light, then a puff)
            case Use.Puff when p.Rig.Burns.Length == 3 && !p.Cut: if(RpWith(held, Use.Snip, "rp_cutter", q => q.Rig.Kind == "cutter")) rpCutNext = p.Id; return true;
            case Use.Puff when p.Rig.Kind == "bong":
                if(p.Rig.Quartz != 0) RpWith(held, use, "rp_torch", q => q.Rig.Jet.Length == 3);
                else RpWith(held, use, "rp_lighter", q => q.Rig.Kind == "lighter" || RpBurnsNow(q));
                return true;
            case Use.Kindle: if(RpPlacedNear(me.Address, q => q.Rig.Kind == "hookah" && !q.Lit) is { } pipe) RpDo(held, use, pipe.P.Id); else rpSaid = "Put a hookah down in reach."; return true;
            case Use.Tap: RpDo(held, use, RpTrayNear(me.Address)?.P.Id ?? 0); return true;
            case Use.StubOut: if(RpTrayNear(me.Address) is { } tray) RpDo(held, use, tray.P.Id); else { rpSaid = "No ashtray in reach."; if(p.Rig.Kind == "smoke") scene.SetLit(me.Address, p.Id, false); } return true;
            case Use.RestOn: RpRest(held); return true;
            case Use.Toss: RpTossIt(held); return true;
            case Use.Throw: RpAimThrow(held); return true;
            case Use.Stir when p.Rig.Kind == "spoon":
                if(RpHeldAs(me.Address, RpStirs, out var glass) || RpPlacedNear(me.Address, RpStirs) is { } there && (glass = there) != null) RpDo(held, use, glass.P.Id); else rpSaid = "Hold a drink in the other hand.";
                return true;
            case Use.Stir: RpStir(held); return true;
            default: return false;
        }
    }

    internal static bool RpStirs(Prop p) => p.Rig.Kind == "drink" && p.Rig.Cap.Length == 0 && !p.Rig.Can && p.Fill > 0;

    /// <summary>Left burning in an ashtray that's put down.</summary>
    private void RpRest(RpItem held) {
        if(SelfActor() is not { } me || props.Scene is not { } scene) return;
        if(RpPlacedNear(me.Address, q => q.Rig.Kind == "ashtray") is not { } tray) { rpSaid = "Put an ashtray down in reach."; return; }
        if(!scene.RestIn(me.Address, held.P.Id, tray.P.Id)) { rpSaid = scene.Reason; return; }
        held.Said++;
    }

    /// <summary>A drink stirred: with its straw, with a spoon there is or one lent for it - by itself, if there's no hand for that.</summary>
    private void RpStir(RpItem held) {
        if(SelfActor() is not { } me || props.Scene is not { } scene || held.P.Busy) return;
        var side = held.P.Side is { } hand ? 1 - RpSide(hand) : RpHandFor(me.Address, held.P.Grip.At);
        if(RpHeldAs(me.Address, p => p.Rig.Kind == "spoon", out var spoon)) { RpDo(spoon, Use.Stir, held.P.Id); return; }
        if(side < 0 || !RpFreeHand(me.Address, side)) { scene.StirIt(me.Address, held.P.Id); rpSaid = "Stirred."; return; }
        if(held.P.ByStraw && held.P.Side != null) { RpDo(held, Use.Stir); return; }
        RpHandOff(me.Address, side);
        if(props.Equip(me.Address, side, "rp_spoon", 0, out rpSaid) is not { } lent) return;
        lent.Lent = true;
        rpWithNext = (lent.P.Id, held.P.Id, Use.Stir, true, clock.Elapsed.TotalSeconds);
    }

    /// <summary>Something put on it, taken off it: by the other hand, if that's free. It stands there: up to it first.</summary>
    private void RpDress(RpItem held, Top top, bool on) {
        if(SelfActor() is not { } me || props.Scene is not { } scene) return;
        rpSaid = string.Empty;
        if(held.P.Placed && !RpAdopt(held)) return;
        // (ice as you had it last: so the next one comes)
        if(top == Top.Ice && rpMaking == null && config.RpIce != on) { config.RpIce = on; Save(); }
        var side = held.P.Side is { } hand ? 1 - RpSide(hand) : RpHandFor(me.Address, held.P.Grip.At);
        if(!on || side < 0 || held.P.Busy || !RpFreeHand(me.Address, side)) { scene.SetTop(me.Address, held.P.Id, top, on); return; }
        void Now() {
            if(!scene.Props.ContainsKey(held.P.Id)) return;
            if(held.P.Placed) RpHandOff(me.Address, side);
            if(!scene.Start(new Request(me.Address, held.P.Id, Use.Dress, Into: RpHand(side), Top: top, Hold: true))) { if(held.P.Placed) rpSaid = scene.Reason; else scene.SetTop(me.Address, held.P.Id, top, true); return; }
            held.Said++;
        }
        if(held.P.Placed) RpUpTo(held.P.Grip.At, side, Now); else Now();
    }

    /// <summary>What's left hanging on a cigarette burns down with it: a moment on, every frame (the UI).</summary>
    private void RpMoreStep(float dt) {
        RpStepOn();
        RpSharingStep(dt);
        if(props.Scene != null) RpTossStep(props.Scene);
        RpBarOn();
        RpAddOn(dt);
        RpMakingOn();
        if(rpWithNext is { } next) {
            var waited = clock.Elapsed.TotalSeconds - next.Since;
            if(!props.Find(next.One, out var one) || !props.Find(next.With, out var with)) (rpWithNext, rpCutNext) = (null, 0);
            else if(propModels.ModelOf((nint)with.P.Owner, with.Slot) != 0 && propModels.ModelOf((nint)one.P.Owner, one.Slot) != 0 && waited > .25 || waited > 3) {
                rpWithNext = null;
                var add = next.Use == Use.Pour && rpAddPours?.From == next.One ? rpAddPours : null;
                RpDo(one, next.Use, next.With, fast: next.Use == Use.TakeFrom && rpSix.One == next.One || next.Use == Use.Pour && (add != null ? RpAddRuns(with.P, add.Slowly) > PropScene.Runs : rpPourMl > 90), hold: add != null, ml: next.Use == Use.Pour && add == null ? rpPourMl : 0);
                if(!one.P.Busy && rpStep == null) { rpCutNext = 0; if(next.Use == Use.TakeFrom) props.Remove(next.One); }
            }
        }
        if(rpCutNext != 0 && rpWithNext == null) {
            if(!props.Find(rpCutNext, out var cigar) || cigar.Going) rpCutNext = 0;
            else if(!cigar.P.Busy) {
                // (its cutter down first: a lighter's to go in that hand)
                if(!cigar.P.Cut) rpCutNext = 0;
                else if(SelfActor() is { } me && (RpCanLight(me.Address) || !props.All.Any(i => i.Lent))) { rpCutNext = 0; RpLightThenPuff(cigar); }
            }
        }
        RpMunchOn();
        RpSixesGone();
        // (stubbed out, burnt down, hung up again: nothing of it left)
        foreach(var id in props.All.Where(i => i.From.Length == 0 && i.P is { Spent: true, Busy: false }).Select(i => i.P.Id).ToArray()) props.Remove(id);
        foreach(var hose in props.All.Where(i => i.From.Length == 0 && i.P is { Rig.Kind: "hose", Busy: false, Pack: null }).ToArray()) {
            // (no longer than it is: gone too far, it's back on its hook)
            var pipe = hose.P.On != null && props.Find(hose.P.On.Id, out var at) ? at : null;
            var far = pipe != null && Vector3.Distance(hose.DrawnAt, pipe.P.World(new Vector3(pipe.P.Rig.Ports[hose.P.Notch][0], pipe.P.Rig.Ports[hose.P.Notch][1], pipe.P.Rig.Ports[hose.P.Notch][2]))) > hose.P.Rig.Chain[2] * hose.P.Size;
            hose.Astray = pipe == null || far && hose.Shown ? hose.Astray + dt : 0;
            if(hose.Astray < (pipe == null ? 2f : .4f)) continue;
            rpSaid = pipe == null ? "The hookah is gone." : "Too far for the hose.";
            props.LetGo(hose.P.Id);
        }
    }

    // ---- what's put down, used where it is
    /// <summary>What a click on it does, before it's just taken up. Null: only that.</summary>
    private (string Name, Action Does)? RpPlacedFirst(RpItem item, nint me, int free) {
        var p = item.P;
        if(p.Lies != null) return null;                      // (knocked over: picked up first)
        if(p.Rig.Kind == "dartboard") return RpDartsOf(me) > 0 ? ("Take the darts out", () => RpDartsOut(me, free)) : null;
        switch(p.Rig.Kind) {
            case "hookah":
                if(!p.Lit && RpHeldAs(me, q => q.Rig.Kind == "lighter" || RpBurnsNow(q), out var flame)) return ("Light it", () => RpDo(flame, Use.Kindle, p.Id));
                if(!p.Lit && free >= 0) return ("Light it", () => RpKindle(item, free));
                return free >= 0 ? ("Take a hose", () => RpTakeFrom(item, free)) : null;
            case "crate" or "box" or "matchbox" or "bag": return free >= 0 && p.Count > 0 ? ("Take one", () => RpTakeFrom(item, free)) : null;
            case "ashtray":
                if(RpHeldAs(me, q => q is { Rig.Kind: "smoke", Lit: true }, out var lit)) return ("Tap the ash off", () => RpDo(lit, Use.Tap, p.Id));
                if(RpHeldAs(me, q => q.Rig.Kind == "match" && q.Fill < .9f, out var match)) return ("Put it in", () => RpDo(match, Use.StubOut, p.Id));
                return null;
            case "drink" when RpStirs(p) && RpHeldAs(me, q => q.Rig.Kind == "spoon", out var spoon): return ("Stir it", () => RpDo(spoon, Use.Stir, p.Id));
            default: return null;
        }
    }

    /// <summary>A hookah's coals lit: a lighter lent for it.</summary>
    private void RpKindle(RpItem pipe, int side) {
        if(SelfActor() is not { } me) return;
        if(RpHeldAs(me.Address, q => q.Rig.Kind == "lighter" || RpBurnsNow(q), out var flame)) { RpDo(flame, Use.Kindle, pipe.P.Id); return; }
        if(props.Equip(me.Address, side, "rp_lighter", 0, out rpSaid) is not { } lent) return;
        lent.Lent = true;
        rpWithNext = (lent.P.Id, pipe.P.Id, Use.Kindle, true, clock.Elapsed.TotalSeconds);
    }

    /// <summary>What else there is on its menu.</summary>
    private void RpPlacedMore(RpItem item, nint me) {
        var p = item.P;
        var free = RpHandFor(me, p.Grip.At);
        void Line(string name, bool can, Action does) { ImGui.BeginDisabled(!can); if(ImGui.Selectable(name)) does(); ImGui.EndDisabled(); }
        switch(p.Rig.Kind) {
            case "hookah":
                Line("Take a hose", free >= 0 && PropScene.FreePort(p) >= 0, () => RpTakeFrom(item, free));
                if(!p.Lit) Line("Light the coals", free >= 0 || RpHeldAs(me, q => q.Rig.Kind == "lighter", out _), () => RpKindle(item, free));
                else Line("Put the coals out", true, () => { if(RpAdopt(item)) props.Scene?.SetLit(me, p.Id, false); });
                break;
            case "crate" or "box" or "matchbox" or "bag":
                Line("Take one", free >= 0 && p.Count > 0, () => RpTakeFrom(item, free));
                Line("Fill it up", p.Count < p.Rig.Holds, () => { if(RpAdopt(item)) props.Scene?.Refill(p.Id); });
                break;
            case "drink": RpDrinkMore(item, me); break;
            case "hoop" or "dartboard": RpStandMenu(item, me); break;
            case "ashtray":
                var smokes = RpHeldAs(me, q => q.Rig.Kind == "smoke", out var one);
                Line("Rest it here", smokes, () => RpRest(one));
                Line("Stub it out", smokes, () => RpDo(one, Use.StubOut, p.Id));
                Line("Empty it", p.Fill > 0 || p.Ends.Length > 0, () => { if(RpAdopt(item)) props.Scene?.EmptyTray(me, p.Id); });
                break;
        }
    }

    // ---- parts of a big one: its glass and what's behind it, the hose a rope of its own
    private Part[] RpManyParts(RpItem item, Vector3 at, Quaternion turn) {
        var p = item.P;
        if(p.Rig.Kind == "purse") return RpPurseParts(item, at, turn);
        if(p.Rig.Kind == "towel") return RpTowelParts(item, at, turn);
        if(item.DrinkParts == null) { item.DrinkParts = new Part[DrinkLevel.Bones]; Array.Fill(item.DrinkParts, Part.Identity); }
        Array.Copy(p.Parts, item.DrinkParts, p.Parts.Length);
        if(p.Rig.Kind == "book") return RpFanParts(item, at, turn);   // (its ribbon hangs as a fan's tassel does)
        if(p.Rig.Kind != "hose") return item.DrinkParts;
        var rope = item.Rope ??= new HoseRope(p.Rig);
        if(p.On == null || p.Pack != null || !props.Find(p.On.Id, out var pipe) || !pipe.Shown) return item.DrinkParts;
        var port = p.On.Rig.Ports[p.Notch];
        Vector3 World(Vector3 socket) => pipe.DrawnAt + Vector3.Transform((socket - p.On.Rig.Anchor) * p.On.Size, pipe.DrawnTurn);
        var end = at + Vector3.Transform((new Vector3(0, 0, p.Rig.Chain[1]) - p.Rig.Anchor) * p.Size, turn);
        rope.Step(lastDtRp, end, Vector3.Transform(Vector3.UnitZ, turn), World(new(port[0], port[1], port[2])), Vector3.Transform(Vector3.Normalize(new(port[3], port[4], port[5])), pipe.DrawnTurn), p.Size, v => RpUnder(item, v));
        rope.Pose(item.DrinkParts, p.Rig, at, turn, p.Size);
        return item.DrinkParts;
    }

    /// <summary>What's under a hose there: looked for now and then, a hand's breadth at a time, and kept.</summary>
    private unsafe float RpUnder(RpItem item, Vector3 at) {
        var spot = ((int)MathF.Floor(at.X / .06f), (int)MathF.Floor(at.Z / .06f));
        if(item.Under.TryGetValue(spot, out var had) && had.At > renderFrame - 90 && at.Y > had.Y - .10f) return had.Y;
        if(item.UnderAt != renderFrame) (item.UnderAt, item.UnderN) = (renderFrame, 0);
        if(item.UnderN++ >= 6) return item.Under.TryGetValue(spot, out had) ? had.Y : -1e6f;   // (so many a frame, no more)
        if(item.Under.Count > 400) item.Under.Clear();
        var y = BGCollisionModule.RaycastMaterialFilter(at + Vector3.UnitY * .12f, -Vector3.UnitY, out var hit, 4f) ? hit.Point.Y : -1e6f;
        item.Under[spot] = (y, renderFrame);
        return y;
    }

    // ---- pairs: what there is to say of one that's no drink, after what's said of one that is
    private string RpSayMore(RpItem item, long target) {
        var p = item.P;
        var text = new StringBuilder();
        void Add(char what, string v) => text.Append(text.Length == 0 ? "~" : ";").Append(what).Append(v);
        string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        if(p.Rig.Kind is not ("drink" or "shaker")) {
            Add('f', N(PropScene.FillSaid(p)));
            if(p.Rig.Holds > 0) Add('c', p.Count.ToString(CultureInfo.InvariantCulture));
            if(p.Cut) Add('x', "1");
            if(p.Ash > .05f) Add('a', N(MathF.Round(p.Ash * 5) / 5));
            if(p.Ends.Length > 0) Add('e', p.Ends);
            if(p.Rig.Zones.Length == 4 && item.Dyes.Length > 0) Add('k', item.Dyes);
            RpTossSay(item, Add);
        }
        if(p.Wakes > 0) Add('Y', N(MathF.Round(p.Wakes * 100) / 100));
        // (a drink's being made in it; lent for one)
        if(p.GoesBack && !p.Placed) Add('s', "1");           // (had up from where it stood, and back there)
        if(p.Making) Add('b', p.Kept ? "2" : "1");
        if(p.AsGripped is { } roll) Add('g', N(MathF.Round(roll * 100) / 100));
        if(p.On != null && props.Find(p.On.Id, out var on) && on.Key.Length > 0) Add('o', $"{on.Key}:{p.Notch}");
        // (what's not yours has no number of yours: it's called what it's called everywhere)
        if(target != 0 && props.Find(target, out var at) && at.Key.Length > 0) Add('t', at.Key);
        // (light it, pour into it: they may; who it's done with - an ident)
        if(config.RpLetIn) Add('n', "1");
        if(props.Scene?.WithWhom(p.Id) is > 0 and var other && IdentOf((nint)other) is { Length: > 0 } whom) Add('u', whom);
        // (held to their lips: how many sips or puffs so far, how it's held)
        if(props.Scene?.FeedSaid(p.Id) is { } fed) Add('F', string.Create(CultureInfo.InvariantCulture, $"{fed.Goes}:{fed.Pick}"));
        // (what's poured, how much of it if that's settled, and whether slowly)
        if(p.Of.Length > 0) Add('h', p.Of);
        if(p.Of.Length > 0 && p.Gently) Add('l', "1");
        if(props.Scene?.PourMl(p.Id) is > 0 and var ml) Add('m', N(MathF.Round(ml)));
        // (a puff: how long it's drawn on - 0: as long as they hold it - and what the rest comes from)
        if(props.Scene?.DragOf(p.Id) is { Seed: > 0 } drag) Add('R', string.Create(CultureInfo.InvariantCulture, $"{(int)MathF.Round(drag.Pull * 100)}:{drag.Times}:{drag.Seed}"));
        if(props.Scene?.TopOf(p.Id) is { } top) Add('p', ((int)top).ToString(CultureInfo.InvariantCulture));
        // (as big as whoever put it there has it: not as big as it'd be for whoever's it is now, or for how they look here)
        if(p.Placed && !PropScene.Fixture(p.Rig.Kind)) Add('S', N(p.Size));
        RpTumbleSay(item, Add);                              // (fallen: how it lies, how it got there)
        return text.ToString();
    }

    internal readonly record struct RpMoreSaid(float Fill, int Count, bool Cut, float Ash, string Ends, string On, int Notch, string Target, int Top, float? Gripped = null, string Of = "", bool Slowly = false, float Ml = 0, int Made = 0, bool Back = false, string Dyes = "", float Size = 0, bool Lets = false, int Fed = 0, int FedSo = -1, string With = "", float Lasts = 0, float Wakes = 0, DragSaid Drag = default, float[]? Toss = null, string Lies = "", string Flies = "", bool Winds = false, bool Swings = false, Vector2 Aims = default, string Broke = "", string Hits = "", string Pass = "", string Via = "");

    internal static (string Drink, string More) RpSplit(string said) => said.IndexOf('~') is var i and >= 0 ? (said[..i], said[(i + 1)..]) : (said, string.Empty);

    internal static RpMoreSaid RpReadMore(string more) {
        var said = new RpMoreSaid(-1, -1, false, 0, string.Empty, string.Empty, 0, string.Empty, 0);
        foreach(var one in more.Split(';')) {
            if(one.Length < 2) continue;
            var v = one[1..];
            var is_ = float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n);
            switch(one[0]) {
                case 'f' when is_: said = said with { Fill = Math.Clamp(n, 0, 1) }; break;
                case 'c' when is_: said = said with { Count = (int)Math.Clamp(n, 0, 99) }; break;
                case 'Y' when is_: said = said with { Wakes = Math.Clamp(n, 0, 4) }; break;
                case 'x': said = said with { Cut = true }; break;
                case 'd' when is_: said = said with { Lasts = Math.Clamp(n, .5f, 60) }; break;
                case 'j': said = said with { Toss = RpTossRead(v) }; break;
                case 'a' when is_: said = said with { Ash = Math.Clamp(n, 0, 1) }; break;
                case 'e' when v.Length <= 16 && v.All(c => c is 'c' or 'g' or 'm'): said = said with { Ends = v }; break;
                case 'o' when v.Split(':') is [{ Length: > 0 and < 24 } key, { } notch] && int.TryParse(notch, NumberStyles.None, CultureInfo.InvariantCulture, out var at): said = said with { On = key, Notch = Math.Clamp(at, 0, 9) }; break;
                case 't' when v.Length < 24: said = said with { Target = v }; break;
                case 's': said = said with { Back = true }; break;
                case 'S' when is_: said = said with { Size = Math.Clamp(n, .3f, 1.8f) }; break;
                case 'k' when RpDyesFit(v): said = said with { Dyes = v }; break;
                case 'b' when is_: said = said with { Made = Math.Clamp((int)n, 0, 2) }; break;
                case 'g' when is_: said = said with { Gripped = SwingWrap(n) }; break;
                case 'h' when RpRecipes.Things.ContainsKey(v): said = said with { Of = v }; break;
                case 'l': said = said with { Slowly = true }; break;
                case 'n': said = said with { Lets = true }; break;
                case 'F' when v.Split(':') is [{ } goes, { } so] && int.TryParse(goes, NumberStyles.None, CultureInfo.InvariantCulture, out var had) && int.TryParse(so, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var how): said = said with { Fed = Math.Clamp(had, 0, 9999), FedSo = Math.Clamp(how, -1, PropScene.FeedPicks - 1) }; break;
                case 'u' when v.Length <= 40: said = said with { With = v }; break;
                case 'm' when is_: said = said with { Ml = Math.Clamp(n, 0, 2000) }; break;
                case 'R' when v.Split(':') is [{ } pull, { } times, { } seed] && int.TryParse(pull, NumberStyles.None, CultureInfo.InvariantCulture, out var hundredths) && int.TryParse(times, NumberStyles.None, CultureInfo.InvariantCulture, out var again) && int.TryParse(seed, NumberStyles.None, CultureInfo.InvariantCulture, out var from):
                    said = said with { Drag = new(Math.Clamp(hundredths, 0, 1000) / 100f, Math.Clamp(again, 1, 3), Math.Clamp(from, 1, 10000)) };
                    break;
                case 'p' when is_: said = said with { Top = (int)n }; break;
                case 'q' when v.Length == TumbleWords.Turned: said = said with { Lies = v }; break;
                case 'v' when v.Length == TumbleWords.Thrown: said = said with { Flies = v }; break;
                case 'w': { var w = v.Split(':'); float A(int i) => w.Length > i && float.TryParse(w[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && float.IsFinite(a) ? Math.Clamp(a, -2, 2) : 0; said = said with { Winds = true, Swings = w[0] == "2", Aims = new(A(1), A(2)) }; break; }
                case 'y' when v.Length is > TumbleWords.Hit and <= TumbleWords.Hit + 32: said = said with { Hits = v }; break;
                case 'i' when v.Length == TumbleWords.Thrown: said = said with { Via = v }; break;
                case 'r' when v.Length == 8: said = said with { Pass = v }; break;
                case 'z' when v.Length == TumbleWords.Broken: said = said with { Broke = v }; break;
            }
        }
        return said;
    }

    private long RpByKey(string key) {
        if(key.Length > 0) foreach(var item in props.All) if(item.Key == key && !item.Going) return item.P.Id;
        return 0;
    }

    /// <summary>A pair's, not at anything: as they've said it is.</summary>
    private void RpHearMore(RpItem item, string more, in RpMoreSaid said) {
        if(item.P.Rig.Zones.Length == 4) item.Dyes = said.Dyes;
        if(props.Scene is not { } scene || item.P.Busy) return;
        if(said.Size > 0 && item.P.Placed && MathF.Abs(item.P.Size - said.Size) > .002f) item.P.Size = said.Size;
        // (only what's new: what's been seen done here since is ahead of what was said)
        if(item.SaidMore != more) {
            item.SaidMore = more;
            scene.SetMore(item.P.Id, said.Fill, said.Count, said.Cut, said.Ash, said.Ends);
        }
        var on = RpByKey(said.On);
        if((item.P.On?.Id ?? 0) != on && (on != 0 || said.On.Length == 0)) { if(on != 0) scene.PutIn(item.P.Id, on, said.Notch); else scene.TakeOff(item.P.Id); }
    }
}
