using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>Which secondary radial submenu is currently fanned out from a prop bubble.</summary>
internal enum BubbleOut { None, Held, Colour, Tops }

/// <summary>One little one. Off: why it can't now. Out: what fans out of it.</summary>
internal readonly record struct BubbleButton(string Name, FontAwesomeIcon Icon, string Glass = "cum_base", string Off = "", Action? Tap = null, Action? Hold = null, BubbleOut Out = BubbleOut.None, bool On = false, bool Cog = false, bool With = false);

/// <summary>UI state, slot, animation timers, and fill color for one floating prop action bubble.</summary>
internal sealed class PropBubble {
    public long Id;
    public int Slot;                                   // (0 the left hand, 1 the lips, 2 the right hand)
    public string Type = string.Empty, Say = string.Empty;
    public RpItem Item = null!;
    public float X, To, Open, Grow, Dim = 1, Over, Fan, Gives, Feeds;
    public double Born, Gone = -1, Last, FanKeep, SayAt = -99;
    public bool Armed, Lit;
    public float Fill = -1;                            // (how full: less than nothing - nothing to fill)
    public Vector3 Colour;
    public BubbleOut Out;
}

internal sealed partial class PropDoings {
    /// <summary>What you'd do most with it.</summary>
    internal static Use BubbleMain(Prop p) => p.Rig.Kind switch {
        "drink" => p.Rig.Spout.Length == 3 && p.Fill > .001f ? Use.Pour : Use.Sip, "shaker" => Use.Shake, "smoke" when PropScene.BurntOut(p) => p.Mouth ? Use.TakeOut : Use.Toss, "smoke" or "vape" => Use.Puff, "lighter" => Use.Flick, "pack" => Use.TakeOne, "gift" => Use.Reveal, "rope" => Use.Tug, "camera" => Use.PutDown, "lipstick" => Use.Apply,
        "sweet" => Use.Taste, "match" => p.Lit ? Use.ShakeOut : p.Fill > .9f ? Use.Strike : Use.StubOut, "box" or "crate" or "matchbox" or "bag" => Use.TakeFrom, "food" => p.Fill > .001f ? Use.Bite : Use.PutDown, "console" => Use.Play, "bong" or "hose" => Use.Puff, "spoon" => Use.Stir, "dumbbell" => Use.Curl, "ball" or "dart" => Use.Throw, "book" => p.Pose == 2 ? Use.Leaf : Use.Read, "bubbles" => Use.Blow, "fan" => Use.Fan, "sparkler" => p.Lit ? Use.Wave : p.Fill > PropScene.SparkWhole ? Use.LightUp : Use.Renew, "towel" => p.Worn > 0 ? Use.TakeOff : Use.Wipe, "cutter" or "ashtray" or "hookah" or "pistol" => Use.PutDown, "purse" => p.Worn > 0 ? Use.TakeOff : Use.PutDown,
        _ => p.Type switch { "rp_mic" or "rp_pressmic" => Use.Talk, _ => Use.Smell },
    };

    private static bool BubbleGoesOn(Use use) => use is Use.Wave or Use.Dribble or Use.Juggle or Use.Read or Use.Blow or Use.Curl or Use.Press or Use.Fan or Use.Flick or Use.Talk or Use.Film or Use.Play;

    internal readonly record struct BubbleActions(Use Main, bool Auto, bool Making, bool AtBar, bool Busy, bool Goes) {
        // (a click and a hold on the drink itself cover Sip and Finish)
        internal bool Offers(Prop p, Use use) => use != Main && RpHasButton(use) && use is not (Use.Finish or Use.Sip or Use.Dress)
            && !(use == Use.StubOut && p.Lit);
    }

    internal BubbleActions BubbleFor(RpItem item, Use? doing) {
        var p = item.P;
        var auto = Auto(item);
        var bar = Sips.RpBarAt(p.Id);
        var making = Drinks.RpMakingFor(p.Id);
        var goes = auto || bar is { Goes: true } || making || doing is { } use && BubbleGoesOn(use);
        // (a sip at the bar holds the glass busy till the hand puts it back)
        var busy = p.Busy || bar is { Resting: false };
        return new(BubbleMain(p), auto, making, bar != null, busy, goes);
    }

    /// <summary>What it'd be poured into: the open glass with room in your other hand. Null: none.</summary>
    internal long? BubblePourInto(Prop p, int hand, nint me) =>
        BubbleHas(me, 1 - hand) is { P: { Rig: { Kind: "drink", Can: false } rig, Busy: false, Fill: < .995f } glass } && glass != p && rig.Cap.Length == 0 ? glass.Id : null;

    /// <summary>Nobody drinks out of a pot. Pour into the other hand first, then a cup put down in reach.</summary>
    internal long? BubbleCup(Prop p, int hand) {
        var me = (nint)p.Owner;
        return BubblePourInto(p, hand, me) ?? RpPlacedNear(me, static q => PropScene.Open(q.Rig) && q.Fill < .995f && !q.Busy)?.P.Id;
    }

    /// <summary>What that hand has: in it, or standing there with the hand on it - till that lets go.</summary>
    internal RpItem? BubbleHas(nint me, int side) => Sips.RpBarHeld(side) ?? props.Has(me, side);
}

// A small bubble for each thing you hold, made as the climax heart is: its own picture in the glass. A click does what you'd do most with
// it, holding it down goes on with that, and hovering it brings out up to six little ones round it - its own on top, Put down, More and
// Put away under it. What two of them do together has one between them. Drag it to move it.
internal sealed class PropBubbles(Settings config, Props props, PropDoings propDoings, PlacedProps placedProps, PropOffers propOffers,
    PropSharing propSharing, PropsWindow window, PropMenus menus, Action Save, Throwing throwing, Phone phone, PropMakers makers) {
    private const float BubbleSize = 64, BubbleLips = 48, BubbleTiny = 25, BubbleLink = 30, BubbleReach = 58, BubbleGap = 18;
    private static readonly Vector2[] BubbleWays = Array.ConvertAll(new[] { -150f, -90, -30, 150, 90, 30 }, a => { var (s, c) = MathF.SinCos(a * MathF.PI / 180); return new Vector2(c, s); });
    private static readonly Vector3[] BubbleHues = { new(1, .30f, .43f), new(1, .82f, .30f), new(.36f, .84f, .42f), new(.30f, .80f, 1), new(.61f, .43f, 1), new(1, .40f, .85f) };
    private static readonly string[] BubbleColours = { "Whisky", "Red wine", "Blue", "Melon", "Pink" };

    /// <summary>Something the mouse can be on.</summary>
    private readonly record struct BubbleHit(PropBubble Of, int Kind, int Index, Vector2 At, float Reach, string Off, Action? Tap, Action? Hold, Action? Twice = null, bool Stops = false);

    private readonly List<PropBubble> bubbles = new();
    private readonly List<BubbleHit> bubbleHits = new();
    private readonly BubbleButton?[] bubbleButtons = new BubbleButton?[6];
    private readonly List<(Top Top, string Word, FontAwesomeIcon Sign)> bubbleTops = new();
    private long bubbleOpen;                               // (the one that's open, or just was: it stays where it is, the rest make room)
    private double bubbleOpenAt;
    private float bubbleShift, bubbleLinkOut;
    private (long Id, int Kind, int Index, double At, Vector2 From)? bubblePress;
    private Vector2 bubbleAt, bubbleGrab;                  // (where it is; dragged: from there to the mouse)
    private bool bubbleDragged, bubbleHolds, bubbleInput, bubblePicks, bubbleMenu;
    private (string Text, Vector2 At, int Side, bool Grey)? bubbleTip;

    internal bool Input => bubbleInput;
    internal void Clear() => bubbles.Clear();

    private static float BubbleOf(int slot) => slot == 1 ? BubbleLips : BubbleSize;

    // ---- what each does

    private (string Name, string Hold, string Off, Action? Tap, Action? HoldOn) BubbleMainOf(PropBubble b, PropDoings.BubbleActions actions) {
        var item = b.Item;
        var p = item.P;
        var use = actions.Main;
        if(actions.Making) return (propDoings.Drinks.RpMakingSays, string.Empty, string.Empty, null, null);
        if(actions.AtBar) {
            // (it stands there, your hand on it: up, a sip, down again on its spot)
            if(actions.Busy) return (use == Use.Sip ? "Sip" : RpName(p.Type), string.Empty, string.Empty, null, null);
            if(use != Use.Sip) return ("Pick it up", string.Empty, string.Empty, propDoings.Sips.RpBarPickup(item), null);
            if(p.Fill <= .001f && !p.Rig.Can) return BubbleEmpty(p);
            if(p.Fill > .001f) return (PropScene.Shut(p) ? "Open and drink" : "Sip", "Hold: keep sipping", string.Empty, () => propDoings.Sips.RpBarSip(item), () => propDoings.Sips.RpBarSip(item, true));
        }
        if(use == Use.Sip) {
            if(p.Fill <= .001f) return p.Rig.Can ? ("Empty", string.Empty, "It's empty.", null, null) : BubbleEmpty(p);
            return (PropScene.Shut(p) ? "Open and drink" : "Sip", "Hold: keep drinking", string.Empty, () => propDoings.RpDo(item, Use.Sip), () => propDoings.RpDo(item, Use.Finish, fast: ImGui.GetIO().KeyShift, hold: true));
        }
        if(use == Use.Pour) {
            if(propDoings.BubbleCup(p, b.Slot == 0 ? 0 : 1) is not { } cup) return ("Pour", string.Empty, "Hold a cup in your other hand, or put one down.", null, null);
            return ("Pour", "Hold: keep pouring", string.Empty, () => propDoings.RpDo(item, Use.Pour, cup), () => propDoings.RpDo(item, Use.Pour, cup, fast: ImGui.GetIO().KeyShift, hold: true));
        }
        if(use == Use.PutDown) return ("Put down", string.Empty, string.Empty, () => { placedProps.StartPlacing(p.Id); propDoings.Say(string.Empty); b.Armed = false; }, null);
        if(use == Use.Puff) {
            var hand = b.Slot == 0 ? 0 : 1;
            return (PropDoings.RpNeedsLight(p) ? "Light it and puff" : "Puff", "Hold: a longer one. Double click: by itself", string.Empty, () => propDoings.RpUseIt(item, Use.Puff, hand), () => propDoings.RpPuffHeld(item, hand));
        }
        var name = use switch { Use.Apply => "Put it on", Use.CheckMirror => "Look in it", _ => RpUse(use).Name };
        return (name, string.Empty, string.Empty, () => propDoings.RpUseIt(item, use, b.Slot == 0 ? 0 : 1), null);
    }

    /// <summary>Nothing in it: a drink made in a glass; a bottle's full again.</summary>
    private (string Name, string Hold, string Off, Action? Tap, Action? HoldOn) BubbleEmpty(Prop p) => PropScene.Open(p.Rig)
        ? ("Make a drink", string.Empty, string.Empty, () => (bubbleMakes, bubblePickFor) = (true, p.Id), null)
        : ("Fill it up", string.Empty, string.Empty, () => props.Scene?.Stock(p.Owner, p.Id, p.Capacity, p.Liquid), null);

    /// <summary>The little ones round it: its own on top - what the scene says can be done with it, each in its place, anything new in
    /// the first that's free - and the three that are always there.</summary>
    private void BubbleFill(PropBubble b, nint me, PropDoings.BubbleActions actions, (Top Can, Top On) tops) {
        var item = b.Item;
        var p = item.P;
        var hand = b.Slot == 0 ? 0 : 1;
        var to = bubbleButtons;
        Array.Clear(to);
        var busy = actions.Busy ? "Finish this first." : string.Empty;
        void Put(int at, BubbleButton button) {
            if(to[at] != null) at = to[1] == null ? 1 : to[0] == null ? 0 : to[2] == null ? 2 : -1;
            if(at >= 0) to[at] = button;
        }
        Action Press(Use use) => () => propDoings.RpUseIt(item, use, hand);
        if(actions.AtBar && !p.Rig.Can && p.Rig.Cap.Length == 0 && p.Rig.Spout.Length == 0)
            Put(0, new("Stir", FontAwesomeIcon.UtensilSpoon, Off: busy.Length > 0 ? busy : p.Fill <= .001f ? "Nothing in it." : string.Empty, Tap: () => propDoings.RpStir(item)));
        if(tops.Can != 0) Put(1, new("Toppings", FontAwesomeIcon.Lemon, Off: busy, Out: BubbleOut.Tops, On: tops.On != 0));
        // (nothing in it: nothing the scene has for it, but there all the same)
        if(!actions.AtBar && p.Rig.Kind == "drink" && p.Fill <= 0 && PropScene.PoursOut(p.Rig)) Put(0, new("Pour", FontAwesomeIcon.FillDrip, "clean_base", "Nothing in it."));
        if(p.Capacity > 0 && !p.Rig.Can) Put(2, new("Colour", FontAwesomeIcon.Palette, Off: busy, Out: BubbleOut.Colour));
        if(actions.AtBar) {
            to[3] = new("Pick it up", FontAwesomeIcon.HandHolding, Off: busy, Tap: propDoings.Sips.RpBarPickup(item));
            to[4] = new("More", FontAwesomeIcon.Cog, "settings_base", Off: busy, Tap: () => (bubbleMores, bubblePickFor) = (true, p.Id), Cog: true);
            to[5] = new("Let go", FontAwesomeIcon.Times, "settings_base", Off: busy, Tap: propDoings.Sips.RpBarEnd);
            return;
        }
        if(p.Rig.Kind == "smoke") {
            if(p.Lit) Put(0, new("Put out", FontAwesomeIcon.FireExtinguisher, Off: busy, Tap: () => { propDoings.AutoSet(item, false); props.Scene?.SetLit(p.Owner, p.Id, false); }));
            if(!p.Mouth && p.Pack == null) Put(2, new("How it's held", FontAwesomeIcon.HandPaper, Off: busy, Out: BubbleOut.Held));
        }
        if(p.Rig.Kind == "lighter") {
            var one = propDoings.RpUnlit(me);
            Put(1, new(one != null ? "Light " + RpName(one.P.Type).ToLowerInvariant() : "Light one", FontAwesomeIcon.Smoking, "heart_base", one == null ? "Nothing here to light." : propDoings.RpLighterReady(item) ? string.Empty : busy, one == null ? null : () => propDoings.RpDo(one, Use.LightUp, p.Id)));
        }
        foreach(var use in PropScene.Actions(p, true)) {
            if(!actions.Offers(p, use)) continue;
            switch(use) {
                case Use.Pour: {
                    var into = propDoings.BubblePourInto(p, hand, me);
                    Put(0, new("Pour", FontAwesomeIcon.FillDrip, "clean_base", busy.Length > 0 ? busy : into == null ? "Hold a glass in your other hand." : string.Empty, null, into == null ? null : () => propDoings.RpDo(item, Use.Pour, into.Value, fast: ImGui.GetIO().KeyShift, hold: true)));
                    break;
                }
                case Use.LightUp: Put(0, new("Light", FontAwesomeIcon.Fire, "heart_base", busy, Press(use))); break;
                case Use.ToLips: Put(1, new("To lips", FontAwesomeIcon.Kiss, Off: busy.Length > 0 ? busy : propDoings.RpInMouth(me) != null ? "There's one in your lips already." : string.Empty, Tap: Press(use))); break;
                case Use.TakeOut: Put(1, new("Take out", FontAwesomeIcon.HandHolding, Off: busy.Length > 0 ? busy : !propDoings.FreeHand(me, 0) && !propDoings.FreeHand(me, 1) ? "Both hands are full." : string.Empty, Tap: Press(use))); break;
                case Use.Uncap or Use.Recap: Put(1, new(RpUse(use).Name, FontAwesomeIcon.WineBottle, Off: busy, Tap: Press(use))); break;
                case Use.Present: Put(1, new(RpUse(use).Tip, FontAwesomeIcon.HandHoldingHeart, Off: busy, Tap: Press(use))); break;
                default: Put(1, new(RpUse(use).Name, RpUse(use).Icon, Off: busy, Tap: Press(use))); break;
            }
        }
        if(PropDoings.RpCanPutDown(p) && actions.Main != Use.PutDown) to[3] = new("Put down", FontAwesomeIcon.ChevronCircleDown, Off: busy, Tap: () => { placedProps.StartPlacing(p.Id); propDoings.Say(string.Empty); b.Armed = false; });
        to[4] = new("More", FontAwesomeIcon.Cog, "settings_base", Tap: () => window.Show(b.Slot == 0 ? 0 : b.Slot == 1 ? 2 : 1), Cog: true);
        to[5] = new("Put away", FontAwesomeIcon.Times, "settings_base", Tap: () => props.LetGo(p.Id));
    }

    /// <summary>What the two in your hands do together: a drink into a glass, a flame to a cigarette.</summary>
    private (BubbleButton Button, PropBubble Of)? BubbleTogether(nint me) {
        PropBubble? left = null, right = null;
        foreach(var b in bubbles) if(b.Gone < 0) { if(b.Slot == 0) left = b; else if(b.Slot == 2) right = b; }
        if(left == null || right == null || left.Item.P.Busy || right.Item.P.Busy) return propOffers.BubbleWithThem(bubbles);
        for(var way = 0; way < 2; way++) {
            var (one, other) = way == 0 ? (left, right) : (right, left);
            Prop p = one.Item.P, o = other.Item.P;
            if(p.Placed) continue;
            if((p.Rig.Kind == "shaker" || p.Rig.Kind == "drink" && (p.Rig.Cap.Length > 0 || p.Rig.Can)) && p.Fill > .001f && propDoings.BubblePourInto(p, one.Slot == 0 ? 0 : 1, me) is { } into)
                return (new("Pour it in", FontAwesomeIcon.FillDrip, "clean_base", Hold: () => propDoings.RpDo(one.Item, Use.Pour, into, fast: ImGui.GetIO().KeyShift, hold: true)), one);
            if(p.Rig.Kind == "lighter" && o is { Rig.Kind: "smoke", Lit: false, Pack: null }) return (new("Light it", FontAwesomeIcon.Fire, "heart_base", Tap: () => propDoings.RpDo(other.Item, Use.LightUp, p.Id)), one);
        }
        return propOffers.BubbleWithThem(bubbles);
    }

    // ---- which there are, and where

    private void BubbleGather(nint me, double now) {
        void Slot(int slot, RpItem? item) {
            // (lent for a moment, or on its way out of a pack: not something you've picked)
            if(item is { Lent: true } || item is { P.Pack: not null }) item = null;
            PropBubble? mine = null;
            foreach(var b in bubbles) if(item != null && b.Id == item.P.Id) mine = b;
            foreach(var b in bubbles) if(b.Slot == slot && b.Gone < 0 && b != mine) b.Gone = now;
            if(item == null) return;
            if(mine == null) bubbles.Add(mine = new PropBubble { Id = item.P.Id, Born = now, Last = now, X = float.NaN });
            else if(mine.Slot != slot) (mine.Open, mine.Armed, mine.Fan) = (0, false, 0);
            var p = item.P;
            (mine.Slot, mine.Item, mine.Type, mine.Lit, mine.Gone) = (slot, item, p.Type["rp_".Length..], p.Lit || p.Flame > .01f, -1);
            mine.Fill = p.Capacity > 0 ? p.Fill : -1;
            mine.Colour = RpShown(p.Liquid);
        }
        Slot(0, propDoings.BubbleHas(me, 0));
        Slot(1, propDoings.RpInMouth(me));
        Slot(2, propDoings.BubbleHas(me, 1));
        bubbles.RemoveAll(b => b.Gone >= 0 && now - b.Gone > .22);
        bubbles.Sort((a, b) => a.Slot != b.Slot ? a.Slot.CompareTo(b.Slot) : a.Born.CompareTo(b.Born));
    }

    /// <summary>Side by side about the middle. The open one stays where it was; the others slide away from it, and back a moment after.</summary>
    private void BubbleLay(float k, double now) {
        PropBubble? open = null, was = null, last = null;
        var x = 0f;
        foreach(var b in bubbles) {
            if(b.Gone >= 0) continue;
            if(last != null) x += (BubbleOf(last.Slot) + BubbleOf(b.Slot)) / 2 + BubbleGap;
            b.To = x;
            last = b;
            if(b.Armed) open ??= b;
            if(b.Id == bubbleOpen) was = b;
        }
        if(open != null) bubbleOpenAt = now; else if(was != null && now - bubbleOpenAt < .3) open = was;
        foreach(var b in bubbles) if(b.Gone < 0) b.To -= x / 2;
        if(open == null) bubbleOpen = 0;
        else {
            if(bubbleOpen != open.Id) (bubbleOpen, bubbleShift) = (open.Id, (float.IsNaN(open.X) ? open.To * k : open.X) / k - open.To);
            foreach(var b in bubbles) if(b.Gone < 0) b.To += bubbleShift;
            foreach(var b in bubbles)
                if(b.Gone < 0 && b != open) b.To += (b.Slot < open.Slot ? -1 : 1) * MathF.Max(0, BubbleReach + BubbleSmall / 2 + 10 + 34 * open.Fan + BubbleOf(b.Slot) / 2 - MathF.Abs(b.To - open.To));
        }
        foreach(var b in bubbles) if(b.Gone < 0) b.To *= k;
    }

    // ---- drawn

    private double bubbleSizedAt = -9; private bool bubbleSized;

    /// <summary>The wheel, on any of it: bigger or smaller, what's under the mouse staying there.</summary>
    private void BubbleWheel(double now) {
        var turn = ImGui.GetIO().MouseWheel;
        if(turn != 0 && bubbleInput && bubblePress == null) {
            var was = Math.Clamp(config.RpBubbleScale, BubbleLeast, BubbleMost);
            var to = Math.Clamp(MathF.Round(was * MathF.Pow(1.08f, Math.Clamp(turn, -4, 4)), 2), BubbleLeast, BubbleMost);
            if(to != was) {
                var by = to / was;
                var mouse = ImGui.GetMousePos() - ImGui.GetMainViewport().Pos;
                config.RpBubbleAt = mouse - (mouse - bubbleAt) * by;
                foreach(var b in bubbles) b.X *= by;
                config.RpBubbleScale = to;
            }
            (bubbleSizedAt, bubbleSized) = (now, true);
        }
        // (kept once it's left alone: not a file written for every notch)
        if(bubbleSized && now - bubbleSizedAt > .6) { bubbleSized = false; Save(); }
    }

    /// <summary>(The UI, every frame.)</summary>
    internal void Draw() {
        if(!config.Enabled || !config.RpBubble || GameGui.GameUiHidden || phone.IsOut || SelfActor() is not { } me || props.Scene == null || props.Count == 0 && bubbles.Count == 0) { bubbles.Clear(); bubblePress = null; bubbleInput = false; return; }
        var now = clock.Elapsed.TotalSeconds;
        BubbleGather(me.Address, now);
        if(bubbles.Count == 0) { bubblePress = null; bubbleInput = false; return; }
        BubbleWheel(now);
        var k = UiScale * BubbleUsual * Math.Clamp(config.RpBubbleScale, BubbleLeast, BubbleMost);
        BubbleLay(k, now);
        var view = ImGui.GetMainViewport();
        var room = (BubbleReach + BubbleSmall / 2 + 14) * k;
        // (over the heart, if that's out too. Never off the screen, none of them, with all that comes out round it - where it was left is kept)
        if(config.RpBubbleAt == new Vector2(-1)) config.RpBubbleAt = view.Size * new Vector2(.62f, .38f);
        float wide = 0; PropBubble? had = null;
        foreach(var b in bubbles) if(b.Gone < 0) { if(had != null) wide += ((BubbleOf(had.Slot) + BubbleOf(b.Slot)) / 2 + BubbleGap) * k; had = b; }
        var beside = room + 10 * k; Vector2 nearest = Vector2.Min(new Vector2(beside + wide / 2, room + 16 * k), view.Size / 2), furthest = Vector2.Max(view.Size - new Vector2(beside + wide / 2, room + 34 * k), view.Size / 2);
        if(bubblePress is { } held && bubbleDragged && ImGui.IsMouseDown(ImGuiMouseButton.Left)) config.RpBubbleAt = Vector2.Clamp(ImGui.GetMousePos() - bubbleGrab, nearest, furthest);
        bubbleAt = Vector2.Clamp(config.RpBubbleAt, nearest, furthest);
        var centre = view.Pos + bubbleAt;
        float least = 0, most = 0;
        foreach(var b in bubbles) { if(float.IsNaN(b.X)) b.X = b.To; (least, most) = (MathF.Min(least, MathF.Min(b.X, b.To)), MathF.Max(most, MathF.Max(b.X, b.To))); }
        var pad = (BubbleReach + BubbleSmall + BubbleTiny + 40) * k;
        var from = centre + new Vector2(least - pad, -pad);
        ImGui.SetNextWindowPos(from, ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(most - least + 2 * pad, 2 * pad), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(config.RpBubbleOpacity, .1f, 1f));
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
        // (only where there's something of it under the mouse: the empty room between them stays the game's)
        if(!bubbleInput) flags |= ImGuiWindowFlags.NoInputs;
        if(ImGui.Begin("##slappypropbubbles", flags)) {
            // (a menu of its own up: that has the mouse. The bubble's shut and still till it's gone - it folded in and out under it)
            bubbleMenu = bubbleMakes || bubbleMores || bubblePicks || ImGui.IsPopupOpen("##bubblemake") || ImGui.IsPopupOpen("##bubblemore") || ImGui.IsPopupOpen("##bubblecolour");
            if(bubbleMenu) bubblePress = null;
            // (over every other window, a menu's aside: under one that lay there it was gone, and not to be had again)
            var menu = bubbleMenu || ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopup);
            if(!menu) ImGuiP.BringWindowToDisplayFront(ImGuiP.GetCurrentWindow());
            var free = bubblePress != null || BubbleWindowFree(menu, static f => ImGui.IsWindowHovered(f)) ||
                !menu && !ImGui.IsAnyItemActive() && (!ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Left));
            BubbleFrame(me.Address, centre, k, now, Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f), free && !placedProps.IsPlacing && !bubbleMenu ? ImGui.GetMousePos() : new Vector2(-1e5f));
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
    }

    // (with Effects open, both checks have to see the bubble or it turns its own input off every other frame)
    private static bool BubbleWindowFree(bool menu, Func<ImGuiHoveredFlags, bool> hovered) {
        const ImGuiHoveredFlags allow = ImGuiHoveredFlags.AllowWhenBlockedByActiveItem | ImGuiHoveredFlags.AllowWhenBlockedByPopup;
        return hovered(allow) || menu && !hovered(allow | ImGuiHoveredFlags.AnyWindow);
    }

    private void BubbleFrame(nint me, Vector2 centre, float k, double now, float dt, Vector2 mouse) {
        var draw = ImGui.GetWindowDrawList();
        bubbleHits.Clear();
        bubbleTip = null;
        float Follow(float rate) => 1 - MathF.Exp(-dt * rate);
        Vector2 Of(PropBubble b) => centre + new Vector2(b.X, 0);
        var many = 0;
        foreach(var b in bubbles) if(b.Gone < 0) many++;
        (string Name, string Hold, Vector2 At, bool Grey)? caption = null;
        // (draw the open one last, keeping the bubbles themselves in hand order)
        using var lent = Spare.Array(bubbles.Count, out PropBubble[] order);
        bubbles.CopyTo(order);
        Array.Sort(order, static (a, b) => a.Open.CompareTo(b.Open));
        var anyArmed = false;
        foreach(var b in bubbles) anyArmed |= b.Armed && b.Gone < 0;
        foreach(var b in order) {
            var p = b.Item.P;
            var size = BubbleOf(b.Slot) * k;
            b.X += (b.To - b.X) * Follow(16);
            var at = Of(b);
            // (in with a little spring, out quickly)
            var born = (float)Math.Clamp((now - b.Born) / .42, 0, 1);
            var pop = b.Gone >= 0 ? MathF.Max(0, 1 - (float)((now - b.Gone) / .2)) : born < 1 ? 1 - MathF.Pow(1 - born, 3) * MathF.Cos(born * 7) : 1;
            var far = Vector2.Distance(mouse, at);
            var pressing = bubblePress != null;
            var on = b.Gone < 0 && !bubbleDragged && far < size * .47f;
            bool OnSmall(PropBubble o) {
                if(!o.Armed || o.Open < .5f) return false;
                foreach(var way in BubbleWays) if(Vector2.Distance(mouse, Of(o) + way * (BubbleReach * k)) < BubbleSmall * k * .5f) return true;
                return false;
            }
            bool others = false, elsewhere = false, dims = false;
            foreach(var o in bubbles) {
                if(o == b || o.Gone >= 0) continue;
                others |= OnSmall(o);
                elsewhere |= o.Open < .5f && Vector2.Distance(mouse, Of(o)) < BubbleOf(o.Slot) * k * .47f;
                dims |= o.Armed;
            }
            elsewhere &= !OnSmall(b);
            b.Over = on && !others ? b.Over + dt : 0;
            var near = (BubbleReach + BubbleSmall * .75f + (b.Fan > .4f ? 34 : b.Gives > .4f || b.Feeds > .4f ? 12 : 0)) * k;
            b.Armed = b.Gone < 0 && !bubbleDragged && !bubbleHolds && !placedProps.IsPlacing && (b.Over > (many > 1 ? .12f : 0) || b.Armed && far < near && !elsewhere);
            b.Open += ((b.Armed ? 1 : 0) - b.Open) * Follow(12);
            b.Grow += ((on ? 1 : 0) - b.Grow) * Follow(14);
            b.Dim += ((dims ? .45f : 1) - b.Dim) * Follow(12);
            var doing = props.Scene!.Doing(p.Id);
            var actions = propDoings.BubbleFor(b.Item, doing?.Action);
            var goes = actions.Goes;
            if(on || b.Armed || p.Busy || goes || bubbleMenu && b.Id == bubblePickFor) b.Last = now;
            if(b.Id == bubblePickFor) bubbleMenuBy = (at, size);
            var alpha = pop * b.Dim * (1 - .45f * BubbleEase((float)Math.Clamp((now - b.Last - 3.5) / 1.2, 0, 1))) * (placedProps.Placing(p.Id) ? .55f : 1);
            var fed = propOffers.BubbleFed(b.Item);
            var main = fed ?? BubbleMainOf(b, actions);
            if(b.Open > .02f && b.Gone < 0) BubbleRound(draw, b, actions, me, at, k, now, mouse, Follow); else b.Fan = 0;

            // the bubble, and what's in it
            var shakes = doing is { Action: Use.Shake } ? MathF.Sin((float)now * 40) * 2.5f * k : 0;
            var beat = actions.Auto ? 1 + .05f * MathF.Max(0, MathF.Sin((float)now * 2.4f)) : 1;
            var middle = at + new Vector2(shakes, 0);
            Image(draw, b.Lit ? "heart_base" : "cum_base", middle, size * pop, alpha);
            if(b.Lit) BubbleGlow(draw, p.Rig.Kind == "smoke" ? at + new Vector2(.235f, -.245f) * size : at - new Vector2(0, .26f * size), size, alpha, now);
            Image(draw, b.Type, middle, size * (.70f + .06f * b.Grow) * beat * pop, alpha * (b.Fill is >= 0 and <= .001f ? .6f : 1));
            if(b.Lit && p.Rig.Kind == "smoke")
                for(var i = 0; i < 3; i++) {
                    var u = (float)((now * .45 + i / 3.0) % 1);
                    draw.AddCircleFilled(at + new Vector2(.235f * size + MathF.Sin(u * 6 + i * 2) * 2.5f * k, -.26f * size - u * 20 * k), (1.2f + 2.6f * u) * k, ImGui.GetColorU32(new Vector4(.87f, .89f, .93f, alpha * .38f * MathF.Sin(u * MathF.PI))), 12);
                }
            // how full it is, round it in its own colour
            void Ring(float share, Vector4 colour, float start = -MathF.PI / 2) {
                if(share <= .002f) return;
                draw.PathArcTo(at, size * .525f, start, start + MathF.Tau * MathF.Min(share, .9999f), 48);
                draw.PathStroke(ImGui.GetColorU32(colour with { W = colour.W * alpha }), ImDrawFlags.None, 2.6f * k);
            }
            if(b.Fill >= 0) { Ring(1, new(1, 1, 1, .15f)); Ring(b.Fill, new(BubbleBright(b.Colour), 1)); }
            // (drawn on: how much of a breath that's been; otherwise what's left of it)
            var drag = props.Scene.DragGoes(p.Id);
            if(drag is { Held: true } holds) Ring(holds.Much, new(1, .69f, .40f, .95f));
            else if(goes) Ring(.28f, p.Rig.Kind == "smoke" ? new(1, .69f, .40f, .95f) : new(1, 1, 1, .95f), (float)(now * 2.6 % MathF.Tau));
            else if(drag is { } one) { if(b.Fill < 0) Ring(1 - one.Much, new(1, 1, 1, .95f)); }
            else if(doing is { } once && b.Fill < 0) Ring(1 - (float)Math.Clamp((now - once.Since) / BubbleTakes(once.Action), 0, 1), new(1, 1, 1, .95f));
            if(goes) {
                var stop = at + new Vector2(.34f * size);
                Image(draw, "settings_base", stop, 20 * k, alpha);
                draw.AddRectFilled(stop - new Vector2(3.6f * k), stop + new Vector2(3.6f * k), ImGui.GetColorU32(new Vector4(1, .56f, .49f, alpha)), 1.6f * k);
            }
            if(b.Slot == 1) {
                Image(draw, "cum_base", at + new Vector2(0, .44f * size), 19 * k, alpha);
                BubbleIcon(draw, at + new Vector2(0, .44f * size), FontAwesomeIcon.Kiss, new(1, 1, 1, alpha), 10 * k);
            }
            if(b.Gone < 0) bubbleHits.Add(new(b, 0, 0, at, size * .47f, goes ? string.Empty : main.Off, goes ? () => propDoings.RpStopIt(b.Item) : p.Busy && fed == null ? null : main.Tap, goes && !actions.Auto || p.Busy && fed == null ? null : main.HoldOn,
                goes || actions.Main != Use.Puff ? null : () => propDoings.RpAutoStart(b.Item), goes));
            var says = now - b.SayAt < 2.2;
            if(on && !others && !bubbleHolds && !says && !pressing) caption = (actions.Making ? propDoings.Drinks.RpMakingSays : goes ? "Stop" : main.Off.Length > 0 ? main.Off : main.Name, actions.Making ? "Click: stop" : goes ? string.Empty : main.Hold, at, main.Off.Length > 0 && !goes);
            if(says) BubblePill(b.Say, at + new Vector2(0, (BubbleReach + BubbleSmall / 2 + 16) * k), 0, Math.Clamp((float)(2.2 - (now - b.SayAt)) * 3, 0, 1), k, false);
        }
        BubbleBetween(draw, me, centre, k, mouse, anyArmed, Follow);
        BubbleGives(draw, centre, k, mouse, Follow);
        // (being sized: how big it is, in place of what's under the mouse)
        if(now - bubbleSizedAt < .8 && bubbles.Find(b => b.Gone < 0 && (b.Armed || Vector2.Distance(Of(b), mouse) < BubbleSize * k)) is { } sized) bubbleTip = (FormattableString.Invariant($"{config.RpBubbleScale * 100:0}%"), Of(sized) - new Vector2(0, (BubbleReach + BubbleSmall / 2 + 34) * k), 0, false);
        if(bubbleTip is { } tip) BubblePill(tip.Text, tip.At, tip.Side, 1, k, tip.Grey);
        if(caption is { } said) {
            var under = said.At + new Vector2(0, (BubbleReach + BubbleSmall / 2 + 15) * k);
            BubbleWords(said.Name, under, 14 * k, said.Grey ? .72f : 1, 1);
            if(said.Hold.Length > 0) BubbleWords(said.Hold, under + new Vector2(0, 16 * k), 11.5f * k, 1, .8f);
        }
        BubblePicker(me);
        BubbleMore(me);
        BubbleMake();
        BubbleMouse(mouse, now, k);
    }

    /// <summary>The little ones, out from under it; and what fans out of one of them.</summary>
    private void BubbleRound(ImDrawListPtr draw, PropBubble b, PropDoings.BubbleActions actions, nint me, Vector2 at, float k, double now, Vector2 mouse, Func<float, float> follow) {
        var p = b.Item.P;
        (Top Can, Top On) toppings = actions.AtBar || p.Rig.Kind == "drink" ? PropMenus.RpTops(p) : default;
        BubbleFill(b, me, actions, toppings);
        var ease = BubbleEase(b.Open);
        Vector2? fansFrom = null;
        for(var n = 0; n < 6; n++) {
            if(bubbleButtons[n] is not { } button) continue;
            var spot = at + BubbleWays[n] * (BubbleReach * k * (b.Slot == 1 ? .92f : 1) * ease);
            var over = ease > .8f && Vector2.Distance(mouse, spot) < BubbleSmall * k * .5f && !bubbleDragged && !bubbleHolds;
            var usable = button.Off.Length == 0;
            var size = BubbleSmall * k * (over && usable ? 1.1f : 1) * (.4f + .6f * ease);
            var fade = ease * (usable ? 1 : .38f);
            Image(draw, button.Glass, spot, size, fade);
            if(button.Cog) Image(draw, "settings", spot, size * .62f, fade);
            else BubbleIcon(draw, spot, button.Icon, button.Glass == "heart_base" ? new(1, .76f, .48f, fade) : new(1, 1, 1, fade), size * (button.Icon == FontAwesomeIcon.Times ? .40f : .44f));
            if(button.Out == BubbleOut.Colour) {
                var dot = spot + new Vector2(size * .30f);
                draw.AddCircleFilled(dot, 5 * k, ImGui.GetColorU32(new Vector4(b.Colour, fade)), 16);
                draw.AddCircle(dot, 5 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, fade)), 16, 1.2f * k);
            }
            if(button.On) draw.AddCircle(spot, size * .47f, ImGui.GetColorU32(new Vector4(1, 1, 1, .85f * fade)), 32, 1.6f * k);
            if(ease > .7f) bubbleHits.Add(new(b, 1, n, spot, BubbleSmall * k * .5f, button.Off, button.Tap, button.Hold));
            if(button.Out != BubbleOut.None && usable && over) (b.FanKeep, b.Out) = (now + .5, button.Out);
            if(button.Out != BubbleOut.None && button.Out == b.Out) fansFrom = spot;
            if(over && !(button.Out != BubbleOut.None && b.Fan > .3f)) {
                // (its name, away from the bubble)
                var side = n is 1 or 4 ? 0 : n is 0 or 3 ? -1 : 1;
                var pill = n == 1 ? spot - new Vector2(0, (BubbleSmall / 2 + 16) * k) : n == 4 ? spot + new Vector2(0, (BubbleSmall / 2 + 16) * k) : spot + new Vector2(side * (BubbleSmall / 2 + 4) * k, 0);
                bubbleTip = (usable ? button.Hold != null ? button.Name + "  (hold)" : button.Name : button.Off, pill, side, !usable);
            }
        }
        b.Fan += ((now < b.FanKeep && b.Open > .6f && fansFrom != null ? 1 : 0) - b.Fan) * follow(14);
        if(b.Fan <= .03f || fansFrom == null) return;
        var held = b.Out == BubbleOut.Held;
        var tops = b.Out == BubbleOut.Tops ? bubbleTops : null;
        if(tops != null) {
            tops.Clear();
            foreach(var t in Bartending.RpTopNames) if((toppings.Can & t.Top) != 0) tops.Add(t);
        }
        var count = tops?.Count ?? (held ? RpPoseOrder.Length : BubbleColours.Length + 1);
        var out_ = BubbleEase(b.Fan);
        for(var j = 0; j < count; j++) {
            var angle = (tops != null ? -MathF.PI / 2 : held ? -MathF.PI / 2 + .10f : -.86f) + (j - (count - 1) / 2f) * .28f * (count > 5 ? 1 : 1.12f);
            var way = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var spot = at + way * ((BubbleReach + 35 * out_) * k);
            var over = out_ > .7f && Vector2.Distance(mouse, spot) < BubbleTiny * k * .52f && !bubbleDragged;
            if(over) b.FanKeep = now + .5;
            var size = BubbleTiny * k * (over ? 1.12f : 1) * (.4f + .6f * out_);
            string name;
            bool now_;
            Action tap;
            if(tops != null) {
                var (top, word, sign) = tops[j];
                (name, now_) = (word, (toppings.On & top) != 0);
                var has = now_;
                tap = () => propDoings.RpDress(b.Item, top, !has);
                Image(draw, "cum_base", spot, size, out_);
                BubbleIcon(draw, spot, sign, new(1, 1, 1, out_), size * .46f);
            } else if(held) {
                var pose = RpPoseOrder[j];
                (name, now_) = (RpPoseNames[pose], p.Pose == pose);
                tap = () => propDoings.RpPoseSet(p, pose);
                Image(draw, "cum_base", spot, size, out_);
                var font = SharpFonts.For(12 * k);
                var number = (j + 1).ToString();
                var wide = BubbleWide(number, 12 * k);
                draw.AddText(font, 12 * k, spot - new Vector2(wide / 2, 6.4f * k), ImGui.GetColorU32(new Vector4(1, 1, 1, out_)), number);
            } else if(j < BubbleColours.Length) {
                name = BubbleColours[j];
                var colour = Vector3.Zero;
                foreach(var (known, looks) in RpColours) if(known == name) colour = looks;
                now_ = Vector3.Distance(colour, b.Colour) < .02f;
                tap = () => props.Scene?.SetColour(p.Id, RpLinear(colour));
                draw.AddCircleFilled(spot, size * .40f, ImGui.GetColorU32(new Vector4(colour, out_)), 24);
                Image(draw, "cum_base", spot, size, out_);
            } else {
                (name, now_) = ("Any colour", false);
                tap = () => { bubblePicks = true; bubblePickFor = p.Id; };
                for(var s = 0; s < 6; s++) {
                    draw.PathLineTo(spot);
                    draw.PathArcTo(spot, size * .40f, s * MathF.Tau / 6 - .02f, (s + 1) * MathF.Tau / 6 + .02f, 6);
                    draw.PathFillConvex(ImGui.GetColorU32(new Vector4(BubbleHues[s], out_)));
                }
                Image(draw, "cum_base", spot, size, out_);
            }
            if(now_) draw.AddCircle(spot, size * .52f, ImGui.GetColorU32(new Vector4(1, 1, 1, out_)), 32, 1.6f * k);
            if(out_ > .7f) bubbleHits.Insert(0, new(b, 2, j, spot, BubbleTiny * k * .52f, string.Empty, tap, null));
            if(over) bubbleTip = (name, spot + way * (20 * k), way.X < -.3f ? -1 : way.X > .3f ? 1 : 0, false);
        }
    }

    /// <summary>What two of them do together, between them - while neither's open.</summary>
    private void BubbleBetween(ImDrawListPtr draw, nint me, Vector2 centre, float k, Vector2 mouse, bool anyArmed, Func<float, float> follow) {
        var link = BubbleTogether(me);
        bubbleLinkOut += ((link != null && !anyArmed && !placedProps.IsPlacing && !bubbleDragged ? 1 : 0) - bubbleLinkOut) * follow(12);
        if(link is not { } l || bubbleLinkOut < .03f) return;
        float middle = 0; var lips = false;
        foreach(var b in bubbles) if(b.Gone < 0) { if(b.Slot == 1) lips = true; else middle += b.X / 2; }
        var out_ = BubbleEase(bubbleLinkOut);
        var at = centre + (l.Button.With ? new Vector2(l.Of.X, -52 * k) : new Vector2(middle, -(lips ? 44 : 21) * k));
        var over = out_ > .7f && Vector2.Distance(mouse, at) < BubbleLink * k * .5f;
        var size = BubbleLink * k * (over ? 1.12f : 1) * (.4f + .6f * out_);
        Image(draw, l.Button.Glass, at, size, out_);
        BubbleIcon(draw, at, l.Button.Icon, l.Button.Glass == "heart_base" ? new(1, .76f, .48f, out_) : new(1, 1, 1, out_), size * .44f);
        if(out_ > .7f) bubbleHits.Insert(0, new(l.Of, 3, 0, at, BubbleLink * k * .5f, string.Empty, l.Button.Tap, l.Button.Hold));
        if(over) bubbleTip = (l.Button.Hold != null ? l.Button.Name + "  (hold)" : l.Button.Name, at - new Vector2(0, 31 * k), 0, false);
    }

    /// <summary>The pair you've targeted: by each thing you hold, a little one that gives it to them, and one that holds it to their lips. They say yes, or
    /// not. While they have some of it: enough.</summary>
    private void BubbleGives(ImDrawListPtr draw, Vector2 centre, float k, Vector2 mouse, Func<float, float> follow) {
        var to = propSharing.RpGiveTo();
        foreach(var b in bubbles) {
            var item = b.Item; var here = b.Gone < 0 && !placedProps.IsPlacing && !bubbleDragged;
            var (gives, feeds, fed) = here ? propSharing.Giving(item, to != null) : (false, false, false);
            b.Gives += ((gives ? 1 : 0) - b.Gives) * follow(12); b.Feeds += ((feeds ? 1 : 0) - b.Feeds) * follow(12);
            // (out to its own side, further out while the others are; two of them: one over the other)
            var side = b.Slot == 0 ? -1 : 1; var two = MathF.Min(b.Gives, b.Feeds);
            void One(int which, float out_, bool there, float down, FontAwesomeIcon icon, string glass, string off, string says, Action tap) {
                if(out_ < .03f) return;
                var at = centre + new Vector2(b.X + side * (56 + (16 + 10 * two) * b.Open) * k, down * k);
                var much = BubbleEase(out_); var over = much > .7f && Vector2.Distance(mouse, at) < BubbleSmall * k * .5f;
                var size = BubbleSmall * k * (over ? 1.12f : 1) * (.4f + .6f * much); var ink = much * (off.Length > 0 ? .5f : 1);
                Image(draw, glass, at, size, ink);
                BubbleIcon(draw, at, icon, new(1, 1, 1, ink), size * .44f);
                if(much > .7f && there) bubbleHits.Insert(0, new(b, 4, which, at, BubbleSmall * k * .5f, off, tap, null));
                if(over) bubbleTip = (says, at - new Vector2(0, 32 * k), 0, off.Length > 0);
            }
            if(to is { } them) One(0, b.Gives, gives, -18 * two, FontAwesomeIcon.HandHoldingHeart, "heart_base", them.Off, $"Give to {them.Name}", () => propSharing.RpHandOver(item, them.Who));
            if(fed) One(1, b.Feeds, true, 0, FontAwesomeIcon.Times, "settings_base", string.Empty, "Enough", () => propDoings.RpStopIt(item));
            else if(to is { } whom) One(1, b.Feeds, feeds, 18 * two, PropOffers.RpFeedSign(item.P), item.P.Rig.Kind == "drink" ? "clean_base" : "heart_base", whom.Off, PropOffers.RpFeedWords(item.P, whom.Name), () => propSharing.RpFeed(item, whom.Who));
        }
    }

    /// <summary>Clicked, held down, or dragged off with.</summary>
    private void BubbleMouse(Vector2 mouse, double now, float k) {
        BubbleHit? under = null;
        foreach(var hit in bubbleHits) if(Vector2.Distance(mouse, hit.At) < hit.Reach) { under = hit; break; }
        var down = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        bubbleInput = under != null || bubblePress != null && down;
        BubbleHit? pressed = null;
        if(bubblePress is { } p) foreach(var hit in bubbleHits) if(hit.Of.Id == p.Id && hit.Kind == p.Kind && hit.Index == p.Index) pressed = hit;
        void Did(PropBubble b, Action act) {
            propDoings.Say(string.Empty);
            act();
            if(propDoings.Said.Length > 0) Says(b, propDoings.Said);
        }
        void Says(PropBubble b, string why) => (b.Say, b.SayAt) = (why, now);
        if(bubblePress is not { } press) {
            // (the right button, anywhere on it: thrown)
            if(under is { } thrown && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) { Did(thrown.Of, () => throwing.RpAimThrow(thrown.Of.Item)); return; }
            if(under is { } hit && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { bubblePress = (hit.Of.Id, hit.Kind, hit.Index, now, mouse); (bubbleDragged, bubbleHolds) = (false, false); }
            return;
        }
        if(down) {
            if(press.Kind == 0 && !bubbleHolds && (bubbleDragged || Vector2.Distance(ImGui.GetMousePos(), press.From) > 6 * UiScale)) {
                // (from where it was taken hold of: not the first few pixels lost. Draw moves it)
                if(!bubbleDragged) bubbleGrab = press.From - bubbleAt;
                bubbleDragged = true;
            } else if(!bubbleHolds && !bubbleDragged && pressed is { } goesOn && now - press.At > .25) {
                bubbleHolds = goesOn.Hold != null && goesOn.Off.Length == 0;
                if(bubbleHolds) Did(goesOn.Of, goesOn.Hold!);
            }
            return;
        }
        // (let go of)
        if(bubbleDragged) Save();
        else if(!bubbleHolds && pressed is { } done && Vector2.Distance(ImGui.GetMousePos(), done.At) < done.Reach * 1.2f) {
            // (twice, one right after the other: the second one's no click of its own - nor's one right after it's been stopped)
            var again = bubbleTapped is { } tapped && tapped.Id == done.Of.Id && press.Kind == 0 && now - tapped.At < .40 ? tapped : ((long, double, bool)?)null;
            bubbleTapped = null;
            if(again is { } second) { bubbleTapped = (done.Of.Id, now, true); if(!second.Item3 && done.Twice != null) Did(done.Of, done.Twice); }
            else if(done.Off.Length > 0) Says(done.Of, done.Off);
            else if(done.Tap != null) {
                if(press.Kind == 0 && (done.Twice != null || done.Stops)) bubbleTapped = (done.Of.Id, now, done.Stops);
                Did(done.Of, done.Tap);
            }
            // (clicked, what's meant to be held: a measure of it)
            else if(done.Hold != null) { Did(done.Of, done.Hold); propDoings.ReleasePress(); }
        }
        bubblePress = null;
        (bubbleDragged, bubbleHolds) = (false, false);
    }
    private (long Id, double At, bool Stopped)? bubbleTapped;   // (the last click on one: a second one soon after is a double click)

    private bool bubbleMores, bubbleMakes;
    private (Vector2 At, float Size) bubbleMenuBy;
    /// <summary>A menu of a bubble's: beside it, on the side with more room, never off the screen's top or bottom.</summary>
    private void BubbleBeside() {
        var view = ImGui.GetMainViewport();
        var (at, size) = bubbleMenuBy;
        var right = at.X - view.Pos.X < view.Size.X * .6f;
        ImGui.SetNextWindowPos(new Vector2(at.X + (right ? .62f : -.62f) * size, at.Y), ImGuiCond.Appearing, new Vector2(right ? 0 : 1, Math.Clamp((at.Y - view.Pos.Y) / MathF.Max(view.Size.Y, 1), 0, 1)));
    }
    /// <summary>What can be made in the glass there is.</summary>
    private void BubbleMake() {
        if(bubbleMakes) { ImGui.OpenPopup("##bubblemake"); bubbleMakes = false; }
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, 1f);
        if(ImGui.IsPopupOpen("##bubblemake")) BubbleBeside();
        if(PluginTip.BeginPopup("##bubblemake")) {
            if(props.Find(bubblePickFor, out var item) && !item.Going) {
                if(PropMenus.RpDrawFor(item.P.Type, ImGui.GetFontSize()) is { } made) {
                    if(item.P.Side is { } hand && !propDoings.FreeHand((nint)item.P.Owner, 1 - RpSide(hand))) propDoings.Say("Your other hand has to be free: it pours."); else propDoings.Drinks.RpMakeIn(item, made);
                    if(propDoings.Said.Length > 0 && bubbles.Find(b => b.Id == item.P.Id) is { } its) (its.Say, its.SayAt) = (propDoings.Said, clock.Elapsed.TotalSeconds);
                }
            } else ImGui.CloseCurrentPopup();
            PluginTip.EndPopup();
        }
        ImGui.PopStyleVar();
    }
    /// <summary>All there is for one that stands there: its menu.</summary>
    private void BubbleMore(nint me) {
        if(bubbleMores) { ImGui.OpenPopup("##bubblemore"); bubbleMores = false; }
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, 1f);
        if(ImGui.IsPopupOpen("##bubblemore")) BubbleBeside();
        if(PluginTip.BeginPopup("##bubblemore")) {
            if(props.Find(bubblePickFor, out var item) && item.P.Placed && !item.Going) { ImGui.TextDisabled("Owner: " + makers.NameOf(item)); menus.RpDrinkMore(item, me); } else ImGui.CloseCurrentPopup();
            PluginTip.EndPopup();
        }
        ImGui.PopStyleVar();
    }

    private long bubblePickFor;
    /// <summary>Any colour at all: a picker of its own.</summary>
    private void BubblePicker(nint me) {
        if(bubblePicks) { ImGui.OpenPopup("##bubblecolour"); bubblePicks = false; }
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, 1f);
        if(ImGui.IsPopupOpen("##bubblecolour")) BubbleBeside();
        if(PluginTip.BeginPopup("##bubblecolour")) {
            if(props.Scene?.Props.TryGetValue(bubblePickFor, out var p) == true && p.Owner == me) {
                var shown = RpShown(p.Liquid);
                ImGui.SetNextItemWidth(13 * ImGui.GetFontSize());
                if(ImGui.ColorPicker3("##any", ref shown, ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel)) props.Scene.SetColour(p.Id, RpLinear(shown));
            } else ImGui.CloseCurrentPopup();
            PluginTip.EndPopup();
        }
        ImGui.PopStyleVar();
    }
}

/// <summary>Drawing helpers, timing defaults, and color brightening for floating prop bubbles and glass pills.</summary>
internal static class BubbleArt {
    internal const float BubbleSmall = 34;
    // (how big they start, 1 on the slider)
    internal const float BubbleUsual = 1.5f;
    internal const float BubbleLeast = .4f, BubbleMost = 2.5f;

    internal static float BubbleEase(float x) => x * x * (3 - 2 * x);

    /// <summary>(About how long each takes, for the ring that runs out.)</summary>
    internal static float BubbleTakes(Use use) => use switch { Use.Shake => 4.3f, Use.LightUp => 4.2f, Use.Photo => 1.8f, Use.Uncap or Use.Recap => 3.2f, Use.ToLips or Use.TakeOut => 1.4f, _ => 2.9f };

    /// <summary>A dark drink's ring: light enough to be seen at night.</summary>
    internal static Vector3 BubbleBright(Vector3 c) {
        var most = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        if(most < .80f) c *= .80f / MathF.Max(most, .004f);
        c = Vector3.Min(c, Vector3.One);
        var light = .30f * c.X + .59f * c.Y + .11f * c.Z;
        return light < .37f ? c + (Vector3.One - c) * ((.37f - light) / (1 - light)) : c;
    }

    internal static void BubbleGlow(ImDrawListPtr draw, Vector2 at, float size, float alpha, double now) {
        var much = (.75f + .2f * MathF.Sin((float)now * 7)) * alpha;
        for(var i = 6; i >= 1; i--) draw.AddCircleFilled(at, size * .24f * i / 6, ImGui.GetColorU32(new Vector4(1, .43f + .16f * (1 - i / 6f), .08f + .12f * (1 - i / 6f), much * .20f)), 20);
    }

    internal static void BubbleIcon(ImDrawListPtr draw, Vector2 at, FontAwesomeIcon icon, Vector4 colour, float size) => Look.IconText(draw, at, icon, colour, size / MathF.Max(ImGui.GetFontSize(), 1));

    internal static float BubbleWide(string text, float size) => ImGui.CalcTextSize(text).X * size / MathF.Max(ImGui.GetFontSize(), 1);

    internal static void BubbleWords(string text, Vector2 at, float size, float grey, float alpha) {
        var draw = ImGui.GetForegroundDrawList();
        var min = at - new Vector2(BubbleWide(text, size), size) / 2;
        min = new Vector2(MathF.Round(min.X), MathF.Round(min.Y));
        var font = SharpFonts.For(size);
        draw.AddText(font, size, min + Vector2.One, ImGui.GetColorU32(new Vector4(0, 0, 0, .8f * alpha)), text);
        draw.AddText(font, size, min, ImGui.GetColorU32(new Vector4(grey, grey, grey, alpha)), text);
    }

    /// <summary>Words in the heart's glass pill: side -1 to the left of there, 1 to the right, 0 about it. Of the pill's picture only the
    /// glass itself, its ends kept round.</summary>
    internal static void BubblePill(string text, Vector2 at, int side, float alpha, float k, bool grey) {
        var size = 13 * k;
        float wide = BubbleWide(text, size) + 24 * k, high = 25 * k;
        var min = new Vector2(side < 0 ? at.X - wide : side > 0 ? at.X : at.X - wide / 2, at.Y - high / 2);
        // (never off the screen)
        var view = ImGui.GetMainViewport();
        min.X = Math.Clamp(min.X, view.Pos.X + 2, MathF.Max(view.Pos.X + 2, view.Pos.X + view.Size.X - wide - 2));
        min = new Vector2(MathF.Round(min.X), MathF.Round(min.Y));
        var draw = ImGui.GetForegroundDrawList();
        draw.AddRectFilled(min + new Vector2(2 * k), min + new Vector2(wide, high) - new Vector2(2 * k), ImGui.GetColorU32(new Vector4(.04f, .055f, .09f, .42f * alpha)), 9 * k);
        var glass = ImGui.GetColorU32(new Vector4(1, 1, 1, .95f * alpha));
        var picture = BubblePicture("pill", 256);
        const float left = 9 / 256f, width = 238 / 256f, top = 35 / 128f, tall = 56 / 128f, end = 30 / 256f;
        var cap = MathF.Min(30 * high / 56, wide / 2);
        void Piece(float x0, float x1, float u0, float u1) => draw.AddImage(picture, min + new Vector2(x0, 0), min + new Vector2(x1, high), new Vector2(u0, top), new Vector2(u1, top + tall), glass);
        Piece(0, cap, left, left + end);
        if(wide > 2 * cap) Piece(cap, wide - cap, left + end, left + width - end);
        Piece(wide - cap, wide, left + width - end, left + width);
        var ink = grey ? .69f : 1;
        draw.AddText(SharpFonts.For(size), size, new Vector2(MathF.Round(min.X + 12 * k), MathF.Round(min.Y + (high - size) / 2 - .5f * k)), ImGui.GetColorU32(new Vector4(ink, ink, ink, alpha)), text);
    }

    internal static ImTextureID BubblePicture(string name, float drawn) => HeartTexture(name, drawn).GetWrapOrEmpty().Handle;
}
