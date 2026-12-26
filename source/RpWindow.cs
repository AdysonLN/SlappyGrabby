using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using SlappyProps;

namespace GrabbySlappy;

// The RP Props window: a hand, what goes in it, what to do with it. Laid out as Signs and Toys are.
public sealed partial class Plugin {
    private Window rpWindow = null!;
    private string rpSaid = string.Empty;       // (why the last thing couldn't be done)
    private long rpPlacing;                     // (the one being put down: the next click's where)

    // (which of its tabs each is on: RpTabs)
    internal enum RpTab { Bar, Cafe, Smokes, Gifts, More }
    private static readonly (RpTab Tab, string Name, FontAwesomeIcon Icon)[] RpTabs = {
        (RpTab.Bar, "Bar", FontAwesomeIcon.GlassMartini), (RpTab.Cafe, "Cafe", FontAwesomeIcon.Coffee), (RpTab.Smokes, "Smokes", FontAwesomeIcon.Smoking), (RpTab.Gifts, "Gifts", FontAwesomeIcon.Gift), (RpTab.More, "More", FontAwesomeIcon.EllipsisH),
    };
    private static readonly (RpTab Tab, string Title, FontAwesomeIcon Icon, (string Type, string Name)[] Props)[] RpGroups = {
        (RpTab.Bar, "Glasses", FontAwesomeIcon.GlassMartini, new[] { ("rp_rocks", "Whiskey"), ("rp_shot", "Shot"), ("rp_highball", "Highball"), ("rp_martini", "Martini"), ("rp_coupe", "Coupe"), ("rp_wine", "Wine"), ("rp_soda", "Tall glass") }),
        (RpTab.Bar, "Bottles", FontAwesomeIcon.WineBottle, new[] { ("rp_bottle", "Bourbon"), ("rp_decanter", "Decanter"), ("rp_vodka", "Vodka"), ("rp_whiskey", "Whiskey"), ("rp_liqueur", "Herbal liqueur"), ("rp_winebottle", "Red wine"), ("rp_champagne", "Champagne"), ("rp_syrup", "Syrup"), ("rp_juice", "Juice"), ("rp_shaker", "Shaker") }),
        (RpTab.Bar, "Beer", FontAwesomeIcon.Beer, new[] { ("rp_beer_amber", "Amber ale"), ("rp_beer_lager", "Lager"), ("rp_can_dry", "Dry lager can"), ("rp_can_stout", "Stout can"), ("rp_six_amber", "Six ales"), ("rp_six_lager", "Six lagers"), ("rp_six_dry", "Six lager cans"), ("rp_six_stout", "Six stout cans") }),
        (RpTab.Cafe, "Cups", FontAwesomeIcon.Coffee, new[] { ("rp_mug", "Mug"), ("rp_cup", "Coffee cup"), ("rp_espresso", "Espresso cup"), ("rp_teacup", "Teacup"), ("rp_latte", "Latte glass"), ("rp_togo", "Paper cup"), ("rp_iced", "Iced cup"), ("rp_shake", "Milkshake glass") }),
        (RpTab.Cafe, "Pots", FontAwesomeIcon.FillDrip, new[] { ("rp_coffeepot", "Coffee pot"), ("rp_teapot", "Teapot"), ("rp_milkjug", "Creamer") }),
        (RpTab.Cafe, "Soft drinks", FontAwesomeIcon.Tint, new[] { ("rp_can_cola", "Cola"), ("rp_can_citrus", "Citrus soda"), ("rp_can_energy", "Energy drink"), ("rp_water", "Water") }),
        (RpTab.Smokes, "Smoking", FontAwesomeIcon.Smoking, new[] { ("rp_cigarette", "Cigarette"), ("rp_joint", "Joint"), ("rp_lighter", "Lighter"), ("rp_pack", "Cigarette pack"), ("rp_vape", "Pod vape"), ("rp_vapepen", "Vape pen") }),
        (RpTab.Smokes, "Cigars", FontAwesomeIcon.Fire, new[] { ("rp_cigar", "Cigar"), ("rp_cigarbox", "Cigar box"), ("rp_cutter", "Cigar cutter"), ("rp_matchbox", "Matches"), ("rp_ashtray", "Glass ashtray"), ("rp_ashtray_big", "Marble ashtray") }),
        (RpTab.Smokes, "Hookah and glass", FontAwesomeIcon.Burn, new[] { ("rp_hookah", "Hookah"), ("rp_bong", "Bong"), ("rp_rig", "Dab rig"), ("rp_torch", "Blowtorch") }),
        (RpTab.Gifts, "Sweets", FontAwesomeIcon.Cookie, new[] { ("rp_lolly", "Lollipop"), ("rp_lolly_swirl", "Swirl lollipop") }),
        (RpTab.Gifts, "Flowers and gifts", FontAwesomeIcon.Gift, new[] { ("rp_rose", "Rose"), ("rp_bouquet", "Rose bouquet"), ("rp_flowers", "Daisies"), ("rp_gift", "Gift"), ("rp_ringbox", "Ring box") }),
        (RpTab.More, "Stage and camera", FontAwesomeIcon.Microphone, new[] { ("rp_mic", "Microphone"), ("rp_pressmic", "News mic"), ("rp_newscam", "News camera") }),
        (RpTab.More, "Dressing table", FontAwesomeIcon.Magic, new[] { ("rp_lipstick", "Lipstick"), ("rp_brush", "Hairbrush"), ("rp_mirror", "Hand mirror") }),
        (RpTab.Gifts, "Party", FontAwesomeIcon.BirthdayCake, new[] { ("rp_balloon", "Balloon") }),
    };

    // (what's ready for everyone: all that's drunk, smoked or tasted, and what goes with it. The rest's for the dev till it is)
    internal static bool RpDevOnly(string type) => type is "rp_rose" or "rp_bouquet" or "rp_flowers" or "rp_gift" or "rp_ringbox" or "rp_mic"
        or "rp_lipstick" or "rp_brush" or "rp_mirror" or "rp_balloon" or "rp_hookah" or "rp_bong" or "rp_rig" or "rp_torch" or "rp_lolly" or "rp_lolly_swirl" or "rp_vape";
    private const bool RpPutsDown = true;                  // (putting things down)

    /// <summary>The tab something's on.</summary>
    internal static RpTab RpTabOf(string type) {
        foreach(var group in RpGroups) foreach(var (id, _) in group.Props) if(id == type) return group.Tab;
        return RpTab.Bar;
    }

    internal static string RpName(string type) {
        foreach(var group in RpGroups) foreach(var (id, name) in group.Props) if(id == type) return name;
        return type switch { "rp_match" => "Match", "rp_hose" => "Hookah hose", "rp_spoon" => "Bar spoon", _ => type };
    }

    internal static (string Name, FontAwesomeIcon Icon, string Tip) RpUse(Use use) => use switch {
        Use.Pour => ("Pour", FontAwesomeIcon.FillDrip, (RpPutsDown ? "Into a glass: in your other hand, or put down in reach." : "Into an open glass in your other hand.") + " Hold to keep pouring, Shift for faster. A click pours a measure."),
        Use.Sip => ("Sip", FontAwesomeIcon.WineGlass, "A sip."),
        Use.Finish => ("Drink", FontAwesomeIcon.GlassCheers, "Click: a sip. Hold: keep drinking, Shift for faster."),
        Use.Uncap => ("Take cap off", FontAwesomeIcon.WineBottle, "With your other hand, if that's free. It stays off."),
        Use.Recap => ("Put cap on", FontAwesomeIcon.WineBottle, "Back on it."),
        Use.Puff => ("Puff", FontAwesomeIcon.Wind, "A drag, then breathed out."),
        Use.Shake => ("Shake", FontAwesomeIcon.Blender, "With both hands, if the other one's empty."),
        Use.LightUp => ("Light", FontAwesomeIcon.Fire, "In your lips, a lighter under it. Needs your other hand empty, or a lighter in it."),
        Use.ToLips => ("To lips", FontAwesomeIcon.Kiss, "Left between your lips, your hands free."),
        Use.TakeOut => ("Take out", FontAwesomeIcon.HandHolding, "Out of your lips, into a free hand."),
        Use.Flick => ("Flick", FontAwesomeIcon.Fire, "Open and burning until you stop."),
        Use.TakeOne => ("Take one", FontAwesomeIcon.HandHolding, "One out of the pack, into your other hand."),
        Use.TakeFrom => ("Take one", FontAwesomeIcon.HandHolding, "One out of it, into your other hand."),
        Use.Snip => ("Cut the end", FontAwesomeIcon.Cut, "With a cutter in your other hand."),
        Use.Strike => ("Strike", FontAwesomeIcon.Fire, "On its box, in your other hand."),
        Use.ShakeOut => ("Shake out", FontAwesomeIcon.Wind, string.Empty),
        Use.Tap => ("Tap ash", FontAwesomeIcon.ArrowDown, "Into an ashtray in reach, or off to the side."),
        Use.StubOut => ("Stub out", FontAwesomeIcon.FireExtinguisher, "In an ashtray in reach. It stays in there."),
        Use.RestOn => ("Rest it", FontAwesomeIcon.ChevronCircleDown, "Left burning in the rim of an ashtray in reach."),
        Use.Taste => ("Taste", FontAwesomeIcon.Cookie, string.Empty),
        Use.Kindle => ("Light hookah", FontAwesomeIcon.Fire, "The coals of one put down in reach."),
        Use.HangUp => ("Hang up", FontAwesomeIcon.Undo, "Back on its hook."),
        Use.Stir => ("Stir", FontAwesomeIcon.UtensilSpoon, "The drink in your other hand, or one in reach."),
        Use.PutDown => ("Put down", FontAwesomeIcon.ChevronCircleDown, string.Empty),
        Use.Present => ("Offer", FontAwesomeIcon.HandHolding, "Held out to someone."),
        Use.Reveal => ("Open", FontAwesomeIcon.BoxOpen, "The lid lifted, then closed again."),
        Use.Smell => ("Smell", FontAwesomeIcon.Seedling, "Brought up to your nose."),
        Use.Talk => ("Talk", FontAwesomeIcon.Microphone, "Held at your mouth until you stop."),
        Use.Film => ("Record", FontAwesomeIcon.Video, "Held up filming, its red light on, until you stop."),
        Use.Photo => ("Take photo", FontAwesomeIcon.Camera, "Held up, with a flash."),
        Use.Brush => ("Brush hair", FontAwesomeIcon.Magic, "Down one side of your hair."),
        Use.Apply => ("Put on lipstick", FontAwesomeIcon.Magic, "Along your lips. With a mirror in the other hand, you look in it."),
        Use.CheckMirror => ("Look in mirror", FontAwesomeIcon.Eye, "Held up to your face."),
        Use.Tug => ("Tug", FontAwesomeIcon.ArrowDown, "A pull on the string."),
        _ => (use.ToString(), FontAwesomeIcon.Circle, string.Empty),
    };

    private static readonly string[] RpPoseNames = { "Easy", "Raised", "Pinched", "Cupped", "Reversed" };
    private static readonly int[] RpPoseOrder = { 0, 1, 2, 4, 3 };
    private static readonly string[] RpPoseTips = { "Low, between two fingers.", "Up beside your face.", "Between thumb and fingertips.", "Deep between the fingers, the hand over your mouth for a drag.", "Up by your shoulder, pinched with the lit end pointing down." };

    private RpItem? RpInMouth(nint who) => rpScene?.InMouth(who) is { } p && rpItems.TryGetValue(p.Id, out var item) ? item : null;

    /// <summary>A cigarette lit: by the lighter in a hand, or one that's only there for it. No hand for one: lit all the same.</summary>
    private void RpLight(RpItem item) {
        if(rpScene is not { } scene || SelfActor() is not { } me) return;
        for(var side = 1; side >= 0; side--) if(RpHas(me.Address, side) is { } had && had != item && RpLighterReady(had)) { RpDo(item, Use.LightUp, had.P.Id); return; }
        foreach(var side in RpHandsBy(me.Address)) {
            if(!RpFreeHand(me.Address, side)) continue;
            if(RpEquip(me.Address, side, "rp_lighter", 0, out rpSaid) is not { } lent) return;
            lent.Lent = true;
            rpLightNext = (item.P.Id, lent.P.Id, clock.Elapsed.TotalSeconds);
            return;
        }
        scene.SetLit(me.Address, item.P.Id, true);
    }

    /// <summary>Nothing in that hand of yours: no prop, no toy, no phone, nobody.</summary>
    private bool RpFreeHand(nint me, int side) => RpHas(me, side) == null && toyInHand[side] < 0 && !(phoneUp && PhoneHandSide == side) && !HandBusy(side);

    /// <summary>There's a lighter in a hand to light one with, or a hand free for one.</summary>
    private bool RpCanLight(nint me) {
        for(var side = 0; side < 2; side++) if(RpFreeHand(me, side) || RpHas(me, side) is { } had && RpLighterReady(had)) return true;
        return false;
    }

    /// <summary>A lighter one can be lit with: shut, or burning already.</summary>
    private bool RpLighterReady(RpItem item) => item.P.Rig.Kind == "lighter" && (!item.P.Busy || rpScene?.Burning(item.P.Id) == true) || RpBurnsNow(item.P) && !item.P.Busy;

    private long rpPuffNext;                               // (one to be puffed on, once it's been lit)

    /// <summary>A puff on one that isn't lit: lit first, with a lighter - if there's a hand for it.</summary>
    private void RpLightThenPuff(RpItem item) {
        rpPuffNext = 0;
        if(SelfActor() is { } me && RpCanLight(me.Address)) {
            RpLight(item);
            if(rpLightNext?.One == item.P.Id || rpScene?.Doing(item.P.Id) is { Action: Use.LightUp }) rpPuffNext = item.P.Id;
            return;
        }
        RpDo(item, Use.Puff);
    }

    /// <summary>The one to be puffed on now: lit, the lighter shut again. (Broken off before it was lit: none.)</summary>
    private RpItem? RpPuffDue() {
        if(rpPuffNext == 0) return null;
        if(!rpItems.TryGetValue(rpPuffNext, out var item) || item.Going) { rpPuffNext = 0; return null; }
        if(rpLightNext?.One == rpPuffNext || item.P.Busy) return null;
        rpPuffNext = 0;
        return item.P.Lit ? item : null;
    }

    /// <summary>One of yours set doing something.</summary>
    private long rpHeldOn;                                 // (the one drunk or poured from for as long as the mouse is down)
    private void RpDo(RpItem item, Use use, long target = 0, int side = 1, bool fast = false, bool hold = false, float ml = 0) {
        rpSaid = string.Empty;
        if(rpScene is not { } scene || SelfActor() is not { } me) return;
        // (something that stands there: up to it first, if it's further than an arm)
        if(!rpArrived && use is Use.Pour or Use.Stir or Use.Tap or Use.StubOut or Use.Kindle && target != 0 && scene.Props.TryGetValue(target, out var stands) && stands.Placed && item.P.Side is { } with) {
            RpUpTo(stands.Grip.At, RpSide(with), () => {
                rpArrived = true;
                try { RpDo(item, use, target, side, fast, hold && (rpAddPours?.From == item.P.Id || Dalamud.Bindings.ImGui.ImGui.IsMouseDown(Dalamud.Bindings.ImGui.ImGuiMouseButton.Left)), ml); } finally { rpArrived = false; }
            }, use == Use.Pour && RpTrack(me.Address) ? scene.PourReach(item.P.Id, target) : null);
            return;
        }
        // (poured into an empty glass: that's the drink's colour from the start - a new colour's a new stand-in, made while there's nothing in it)
        if(use == Use.Pour && scene.Props.TryGetValue(target, out var into) && into.Fill <= .001f) {
            (into.Liquid, into.Strength) = (item.P.Liquid, item.P.Strength);
            if(rpItems.TryGetValue(target, out var glass)) { into.Fill = .002f; RpLookOf(glass); }
        }
        if(!scene.Start(new Request(me.Address, item.P.Id, use, target, Into: RpHand(side), Ml: ml, Fast: fast, Hold: hold))) { rpSaid = scene.Reason; return; }
        item.Said++;
        if(hold && rpAddPours?.From != item.P.Id) rpHeldOn = item.P.Id;
    }

    /// <summary>One of its buttons pressed - in the window, on its bubble. <paramref name="hand"/>: the one it's in. Which hand it, or what
    /// comes of it, is in after. (Poured, drunk for as long as it's held: RpDo.)</summary>
    private int RpUseIt(RpItem held, Use use, int hand) {
        if(SelfActor() is not { } me) return hand;
        rpSaid = string.Empty;
        if(RpUseMore(held, use, ref hand)) return hand;
        switch(use) {
            case Use.LightUp: RpLight(held); return hand;
            case Use.Puff when held.P.Rig.Kind == "smoke" && !held.P.Lit: RpLightThenPuff(held); return hand;
            case Use.TakeOne:
                if(RpHas(me.Address, 1 - hand) != null) { rpSaid = "Your other hand is full."; return hand; }
                if(RpTakeOne(me.Address, 1 - hand)) return 1 - hand;
                if(rpSaid.Length == 0) rpSaid = "Your other hand is busy.";
                return hand;
            case Use.TakeOut: {
                var phone = phoneUp ? PhoneHandSide : -1;
                var free = RpHeld(me.Address, 1) == null && phone != 1 ? 1 : RpHeld(me.Address, 0) == null && phone != 0 ? 0 : -1;
                if(free < 0) { rpSaid = "Both hands are full."; return hand; }
                RpDo(held, use, 0, free);
                return free;
            }
            case Use.Uncap or Use.Recap: RpDo(held, use, fast: !RpFreeHand(me.Address, 1 - hand)); return hand;
            // (a mirror in the other hand: looked in, putting on lipstick)
            case Use.Apply: RpDo(held, use, RpHeld(me.Address, 1 - hand) is { } other && other.P.Type == "rp_mirror" && !other.P.Busy ? other.P.Id : 0); return hand;
            default: RpDo(held, use); return hand;
        }
    }

    private void RpStopIt(RpItem held) {
        if(rpMaking?.Glass == held.P.Id) { RpMakingEnd(); return; }
        // (sip after sip of what stands there: this one's finished, the hand stays)
        if(rpBar is { Goes: true } bar && bar.Id == held.P.Id) { bar.Goes = false; return; }
        if(held.Auto) RpAutoSet(held, false);
        rpPuffNext = 0;
        rpScene?.Stop(held.P.Owner, held.P.Id);
    }

    private void RpPoseSet(Prop prop, int pose) {
        if(rpScene?.SetPose(prop.Owner, prop.Id, pose) != true) return;
        (config.RpPoses ??= new())[prop.Type] = pose;
        Save();
    }

    /// <summary>What's on it, what floats in it with it.</summary>
    internal static Top RpTopsOn(Prop p) => p.Tops & ~(Top.Ice | Top.Fluff) | (p.IceOn ? GlassTops.Can(p.Rig) & (Top.Ice | Top.Fluff) : 0);
    /// <summary>All it can have on it, each on or off.</summary>
    private void RpDrawTops(RpItem item) {
        var (can, on) = (GlassTops.Can(item.P.Rig), RpTopsOn(item.P));
        foreach(var (top, word, _) in RpTopNames) {
            if((can & top) == 0) continue;
            var has = (on & top) != 0;
            if(UiToggle(word, ref has)) RpDress(item, top, has);
        }
    }
    /// <summary>What floats in it is marshmallows, not ice.</summary>
    internal static bool RpFluffy(Prop p) => (GlassTops.Can(p.Rig) & Top.Fluff) != 0;

    /// <summary>One of yours to be lit: in a hand, in your lips.</summary>
    private RpItem? RpUnlit(nint me) {
        foreach(var one in rpItems.Values) if(one.P is { Rig.Kind: "smoke", Lit: false, Busy: false, Placed: false, Pack: null } && !one.Going && one.P.Owner == me) return one;
        return null;
    }

    /// <summary>The window, at what's in that hand (2: the lips).</summary>
    private void RpShowWindow(int hand) {
        if(rpWindow is not RpPropsWindow window) return;
        window.Show(hand);
        window.IsOpen = true;
    }

    internal sealed class RpPropsWindow : CharacterListWindow {
        internal void Show(int which) { hand = which; seek = true; }
        private bool seek = true;                              // (its tab: that of what's in the hand picked)

        private static readonly string[] SideNames = { "Left", "Right", "Lips" };
        private int hand = 1, phoneWas = -1;
        // (as tall as all of it, with little of what's open; the size it has, was given, has been dragged to: 0 - it fits)
        private float allTall, leastTall, tall, given, made;
        private bool anyOpen, resizing, growing;
        private Vector2 at;
        private string mixName = string.Empty;

        public RpPropsWindow(Plugin plugin) : base(plugin, "RP Props (Experimental)###GrabbySlappyRpProps") { }

        public override void OnOpen() => plugin.RpReady();

        /// <summary>As tall as what's in it, never more: folded up it's small and stays so. With a section open it can be made shorter, what's
        /// open scrolling then under its heading - till another's opened or shut: that fits it again.</summary>
        public override void PreDraw() {
            base.PreDraw();
            if(allTall <= 0) return;
            var view = ImGui.GetMainViewport();
            var (width, room) = (WindowWidth(), view.WorkSize.Y);
            var most = MathF.Min(allTall, room);
            var least = anyOpen ? MathF.Min(leastTall, most) : most;
            // (not even that much room - a small screen, a big font: scrolled, all of it)
            Flags = leastTall > room ? Flags & ~(ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) : Flags | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
            ImGui.SetNextWindowSizeConstraints(new Vector2(width, least), new Vector2(width, most));
            if(resizing) return;
            given = made > 0 ? Math.Clamp(made, least, most) : most;
            if(MathF.Abs(given - tall) < .5f) return;
            ImGui.SetNextWindowSize(new Vector2(width, given));
            // (a section opened near the bottom of the screen: up a little, all of it to be seen)
            var end = view.WorkPos.Y + room;
            if(growing && at.X >= view.WorkPos.X && at.X < view.WorkPos.X + view.WorkSize.X && at.Y < end && at.Y + given > end) ImGui.SetNextWindowPos(new Vector2(at.X, MathF.Max(view.WorkPos.Y, end - given)));
            growing = false;
        }

        /// <summary>(What's in it drawn) how tall that makes it, how tall it's been dragged.</summary>
        private void Measured(float listTop, float footerStart, float all, float least) {
            MeasureFooter(listTop, footerStart);
            var rest = listTop + footerHeight - ImGui.GetStyle().ItemSpacing.Y + ImGui.GetStyle().WindowPadding.Y;
            (allTall, leastTall) = (MathF.Ceiling(rest + all), MathF.Ceiling(rest + least));
            (tall, at) = (ImGui.GetWindowSize().Y, ImGui.GetWindowPos());
            if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) { resizing |= anyOpen && MathF.Abs(tall - given) > 1.5f && ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows); return; }
            if(!resizing) return;
            resizing = false;
            made = tall > allTall - 2 ? 0 : tall;
        }

        /// <summary>A section's heading: open or not is kept.</summary>
        private bool Section(string title, FontAwesomeIcon icon, float width, bool usual = false, string? says = null) {
            var kept = plugin.mainConfig.RpSections;
            bool was = kept.GetValueOrDefault(title, usual), open = was;
            PanelFold("##section" + title, says ?? title, icon, ref open, width);
            if(open != was) { kept[title] = open; (growing, made) = (open, 0); plugin.Save(); }
            return open;
        }

        private static void Gap() => ImGui.Dummy(new Vector2(0, .3f * ImGui.GetFontSize()));

        protected override void DrawBody() {
            var p = plugin;
            var config = p.mainConfig;
            if(!config.Enabled) { ImGui.TextDisabled("Enable Slappy to hold a prop."); return; }
            if(!p.RpReady()) {
                ImGui.TextDisabled(p.rpProblem.Length > 0 ? "The props couldn't be loaded. See /xllog." : "Getting the props ready...");
                return;
            }
            if(SelfActor() is not { } me) return;
            var em = ImGui.GetFontSize();
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var column = ListColumn();
            var width = column * 2 + ImGui.GetStyle().ScrollbarSize + gap * 2;
            var half = (width - gap) / 2;
            var lips = p.RpInMouth(me.Address);
            if(hand == 2 && lips == null) hand = 1;
            RpItem? InIt() => hand == 2 ? p.RpInMouth(me.Address) : p.RpHas(me.Address, hand);
            var item = InIt();
            var phoneHand = p.phoneUp ? p.PhoneHandSide : -1;
            // (the phone come into the hand picked here: the other one, where what it held is)
            if(phoneHand != phoneWas) {
                if(phoneHand == hand) { hand = 1 - phoneHand; item = InIt(); }
                phoneWas = phoneHand;
            }

            // ---- the hands
            var spots = lips == null ? 2 : 3;
            var big = new Vector2((width - (spots - 1) * gap) / spots, ImGui.GetFrameHeight() * 1.6f);
            for(var side = 0; side < spots; side++) {
                if(side > 0) ImGui.SameLine();
                var held = side == 2 ? lips : p.RpHas(me.Address, side);
                if(SettingsWindow.ActionButton(side == 0 ? "##rpleft" : side == 1 ? "##rpright" : "##rplips", spots == 3 ? null : side == 0 ? FontAwesomeIcon.HandPointLeft : FontAwesomeIcon.HandPointRight,
                    $"{SideNames[side]}: {(held != null ? RpName(held.P.Type) : side == phoneHand ? "Phone" : "empty")}", big, hand == side, PanelAccent, PanelSelection)) { hand = side; seek = true; p.rpSaid = string.Empty; }
                Outline(hand == side);
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { if(held != null) p.RpLetGo(held.P.Id); else if(side == phoneHand) p.PutPhoneAway(); }
                if(!ImGui.IsItemHovered()) continue;
                if(side == 2) PluginTip.Show("Between your lips", null, ("Select", "LMB"), ("Put away", "RMB"));
                else if(held == null && side == phoneHand) PluginTip.Show(ToyHandNames[side], "Your phone is in this hand.", ("Select hand", "LMB"), ("Put away", "RMB"));
                else if(held == null) PluginTip.Show(ToyHandNames[side], "Pick a prop for it below.", ("Select hand", "LMB"));
                else PluginTip.Show(ToyHandNames[side], "Drag the hand to move it.", ("Select hand", "LMB"), ("Put away", "RMB"));
            }

            // ---- the tabs: only those with something on them
            var devTabs = p.IsDev();
            var tabs = Array.FindAll(RpTabs, t => devTabs || Array.Exists(RpGroups, g => g.Tab == t.Tab && Array.Exists(g.Props, one => !RpDevOnly(one.Type))));
            if(seek && InIt() is { } showing) config.RpTab = (int)RpTabOf(showing.P.Type);
            seek = false;
            if(!Array.Exists(tabs, t => (int)t.Tab == config.RpTab)) config.RpTab = (int)tabs[0].Tab;
            for(var i = 0; i < tabs.Length; i++) {
                if(i > 0) ImGui.SameLine();
                var on = (int)tabs[i].Tab == config.RpTab;
                if(PanelChoice(tabs[i].Name, (width - (tabs.Length - 1) * gap) / tabs.Length, on, width > 27 * em ? tabs[i].Icon : null) && !on) { config.RpTab = (int)tabs[i].Tab; p.Save(); }
                PanelOutline(on);
            }
            var tab = (RpTab)config.RpTab;

            var listTop = ImGui.GetCursorPosY();

            // ---- a drink made: the glass for it into the hand, everything in it and on it
            var bar = tab is RpTab.Bar or RpTab.Cafe;
            if(bar && OptionsWindow.ToolButton("Make a drink", FontAwesomeIcon.Blender, width, PanelAccent, hint: "Cocktails, coffee, tea, hot chocolate, milkshakes, sodas: the right glass, and everything poured into it.")) { p.RpShelfFor(tab == RpTab.Cafe); ImGui.OpenPopup("##rpmake"); }
            if(bar) PanelOutline(false);
            if(PluginTip.BeginPopup("##rpmake")) {
                if(p.RpDrawMenu(em) is { } made) { if(hand == 2) hand = phoneHand >= 0 ? 1 - phoneHand : p.RpHas(me.Address, 1) == null ? 1 : 0; if(phoneHand != hand) p.RpMakePicked(me.Address, hand, made.R, made.How); }
                PluginTip.EndPopup();
            }

            // ---- the props: every heading there to be seen, whatever's open under them - as much room for them on every tab: that of the one with most
            var dev = p.IsDev();
            var row = ImGui.GetFrameHeight() * 1.14f;
            var between = ImGui.GetStyle().ItemSpacing.Y;
            float Rows(int count) => ((count + 1) / 2) * (row + between) - between;
            // (what's on a tab; how much each open one has; the headings, the button over them, and what's between it all)
            ((RpTab Tab, string Title, FontAwesomeIcon Icon, (string Type, string Name)[] Props)[] Groups, float[] Needs, float Heads) On(RpTab on) {
                var there = Array.FindAll(RpGroups, g => g.Tab == on && (dev || Array.Exists(g.Props, one => !RpDevOnly(one.Type))));
                var each = Array.ConvertAll(there, g => config.RpSections.GetValueOrDefault(g.Title) ? Rows(dev ? g.Props.Length : g.Props.Count(one => !RpDevOnly(one.Type))) : 0);
                return (there, each, there.Length * (1.6f * em + between) + each.Count(n => n > 0) * 2 * between + (on is RpTab.Bar or RpTab.Cafe ? ImGui.GetFrameHeight() + between : 0));
            }
            var (groups, needs, heads) = On(tab);
            float all = 0, least = 0;
            anyOpen = false;
            foreach(var (other, _, _) in tabs) {
                var (_, each, fixed_) = On(other);
                (all, least) = (MathF.Max(all, fixed_ + each.Sum()), MathF.Max(least, fixed_ + each.Sum(n => MathF.Min(n, 2 * row + between))));
                anyOpen |= Array.Exists(each, n => n > 0);
            }
            // (no room for all of it: the longest give way, each scrolled by itself)
            var room = allTall <= 0 ? float.MaxValue : ImGui.GetWindowSize().Y - ImGui.GetStyle().WindowPadding.Y - listTop - heads - (footerHeight - between) + 1;
            var most = float.MaxValue;
            if(needs.Sum() > room) {
                var (left, open) = (room, needs.Where(n => n > 0).OrderBy(n => n).ToList());
                while(open.Count > 0 && open[0] <= left / open.Count) { left -= open[0]; open.RemoveAt(0); }
                most = MathF.Max(open.Count > 0 ? left / open.Count : 0, row);
            }
            for(var which = 0; which < groups.Length; which++) {
                var (_, title, icon, props) = groups[which];
                if(!Section(title, icon, width) || needs[which] <= 0) continue;
                var cut = needs[which] > most + .5f;
                if(ImGui.BeginChild("##of" + title, new Vector2(width, MathF.Min(needs[which], most)), false, cut ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)) {
                    var size = new Vector2((width - gap - (cut ? ImGui.GetStyle().ScrollbarSize : 0)) / 2, row);
                    var shown = 0;
                    for(var i = 0; i < props.Length; i++) {
                        var (type, name) = props[i];
                        var devOnly = RpDevOnly(type);
                        if(devOnly && !dev) continue;
                        if(shown++ % 2 == 1) ImGui.SameLine();
                        var accent = devOnly ? new Vector4(1, .4f, .4f, 1) : PanelAccent;
                        var here = item?.P.Type == type;
                        var vessel = p.rpRigs!.TryGetValue(type, out var rig) && PropScene.Open(rig);
                        ImGui.BeginDisabled(phoneHand == hand);
                        if(SettingsWindow.ActionButton("##" + type, null, name, size, here || devOnly, accent, devOnly ? Vector4.Lerp(SettingsWindow.ActionBackground, accent, here ? .42f : .16f) : PanelSelection) && p.quickDrag == null) {
                            if(here) p.RpLetGo(item!.P.Id); else Take(type, vessel ? 0f : 1f);
                        }
                        p.QuickDragSource("prop:" + type);
                        PanelOutline(here);
                        var packed = type == "rp_cigarette" && !here;
                        if((vessel || packed) && ImGui.IsItemClicked(ImGuiMouseButton.Right)) Take(type, vessel ? 1f : 0f);
                        ImGui.EndDisabled();
                        if(!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) continue;
                        if(phoneHand == hand) PluginTip.Text("Your phone is in that hand.");
                        else if(vessel) PluginTip.Show(name, null, (here ? "Put away" : "Hold an empty one", "LMB"), ("Hold a filled one", "RMB"));
                        else if(packed) PluginTip.Show(name, "Out of a pack, if your other hand's empty.", ("Take one", "LMB"), ("Without the pack", "RMB"));
                        else PluginTip.Show(name, null, (here ? "Put away" : "Hold", "LMB"));
                    }
                }
                ImGui.EndChild();
                ImGui.Spacing();
            }
            // (what's under them where it is on every tab: at the window's end)
            if(footerHeight > 0) ImGui.SetCursorPosY(MathF.Max(ImGui.GetCursorPosY(), ImGui.GetWindowSize().Y - ImGui.GetStyle().WindowPadding.Y - (footerHeight - between)));
            var footerStart = ImGui.GetCursorPosY();
            item = InIt();

            // ---- what the one in this hand does
            PanelHeading(item == null ? "Actions" : RpName(item.P.Type), FontAwesomeIcon.HandSparkles, width);
            if(item == null) ImGui.TextDisabled("Pick a prop to use it.");
            else Actions(item);

            // ---- the ones put down
            var placed = p.rpItems.Values.Where(i => i.P.Owner == me.Address && i.P.Placed).ToArray();
            if(placed.Length > 0 && Section("Put down", FontAwesomeIcon.ChevronCircleDown, width, true, $"Put down ({placed.Length})")) {
                // (a bar's worth: the last few, the others scrolled to)
                var many = placed.Length > 5;
                if(many) { Array.Reverse(placed); ImGui.BeginChild("##down", new Vector2(width, 5 * ImGui.GetFrameHeightWithSpacing())); }
                foreach(var down in placed) {
                    ImGui.PushID((int)down.P.Id);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(down.P.Capacity > 0 ? $"{RpName(down.P.Type)}, {down.P.Fill * 100:0}%" : RpName(down.P.Type));
                    ImGui.SameLine(width - 2 * (ImGui.GetFrameHeight() + gap) + (many ? -ImGui.GetStyle().ScrollbarSize : ImGui.GetStyle().WindowPadding.X));
                    ImGui.BeginDisabled(item != null || down.P.Busy || hand == 2);
                    if(OptionsWindow.ToolButton("Pick up", FontAwesomeIcon.HandHolding, ImGui.GetFrameHeight(), PanelAccent, true, item != null ? "That hand is full" : "Pick up"))
                        p.RpTakeUp(down, hand);
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    if(OptionsWindow.ToolButton("Remove", FontAwesomeIcon.Times, ImGui.GetFrameHeight(), SettingsWindow.Coral, true)) p.RpRemove(down.P.Id);
                    ImGui.PopID();
                }
                if(many) ImGui.EndChild();
            }

            Feeling();

            // ---- (its line's room kept, said or not)
            ImGui.TextDisabled(p.rpMaking != null ? p.RpMakingSays : p.rpSaid.Length > 0 ? p.rpSaid : p.rpPlacing != 0 ? "Click where. Wheel turns it, right-click cancels." : " ");
            ImGui.BeginDisabled(!p.rpItems.Values.Any(i => i.P.Owner == me.Address));
            if(OptionsWindow.ToolButton("Reset position", FontAwesomeIcon.Redo, half, PanelAccent, hint: "Put this hand back where it comes for this prop.") && item != null && config.RpEdits?.Remove($"{RpHoldType(item.P)}:{hand}") == true) p.Save();
            PanelOutline(false);
            ImGui.SameLine();
            if(OptionsWindow.ToolButton("Put all away", FontAwesomeIcon.HandPaper, half, SettingsWindow.Coral)) p.RpPutAway(me.Address);
            PanelOutline(false);
            ImGui.EndDisabled();
            Measured(listTop, footerStart, all, least);

            // What's in it: a colour of its own, one of the ready ones, one you've kept.
            void Colours(Prop prop) {
                PanelLabel("Colour");
                var shown = RpShown(prop.Liquid);
                ImGui.SetNextItemWidth(ImGui.GetFrameHeight());
                if(ImGui.ColorEdit3("##rpcolour", ref shown, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel)) p.rpScene!.SetColour(prop.Id, RpLinear(shown));
                if(ImGui.IsItemHovered()) PluginTip.Text("Any colour for it.");
                ImGui.SameLine();
                var room = (width - (ImGui.GetCursorPosX() - ImGui.GetStyle().WindowPadding.X) - gap) / 2;
                if(OptionsWindow.ToolButton("Drinks", FontAwesomeIcon.Palette, room, PanelAccent, hint: "Ready ones, and those you've kept.")) ImGui.OpenPopup("##rpcolours");
                PanelOutline(false);
                ImGui.SameLine();
                if(OptionsWindow.ToolButton("Keep this", FontAwesomeIcon.Save, room, PanelAccent, hint: "Kept as a drink of yours, with this colour and strength.")) { mixName = string.Empty; ImGui.OpenPopup("##rpkeep"); }
                PanelOutline(false);
                if(PluginTip.BeginPopup("##rpcolours")) {
                    var n = 0;
                    foreach(var (name, colour) in RpColours) {
                        if(n++ % 6 != 0) ImGui.SameLine();
                        if(ImGui.ColorButton("##" + name, new Vector4(colour, 1), ImGuiColorEditFlags.NoTooltip, new Vector2(1.6f * em))) p.rpScene!.SetColour(prop.Id, RpLinear(colour));
                        if(ImGui.IsItemHovered()) PluginTip.Text(name);
                    }
                    RpKeptMix? gone = null;
                    foreach(var kept in p.mainConfig.RpMixes) {
                        ImGui.PushID(kept.Name);
                        ImGui.ColorButton("##of", new Vector4(kept.Colour, 1), ImGuiColorEditFlags.NoTooltip, new Vector2(1.2f * em));
                        ImGui.SameLine();
                        if(ImGui.Selectable(kept.Name)) { p.rpScene!.SetColour(prop.Id, RpLinear(kept.Colour)); p.rpScene.SetStrength(prop.Id, kept.Strength); }
                        if(ImGui.IsItemHovered()) PluginTip.Show(kept.Name, FormattableString.Invariant($"{kept.Strength * 100:0.#}% alcohol"), ("Use", "LMB"), ("Remove", "RMB"));
                        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) gone = kept;
                        ImGui.PopID();
                    }
                    if(gone != null) { p.mainConfig.RpMixes.Remove(gone); p.Save(); }
                    PluginTip.EndPopup();
                }
                if(PluginTip.BeginPopup("##rpkeep")) {
                    ImGui.SetNextItemWidth(12 * em);
                    var done = ImGui.InputTextWithHint("##name", "Name", ref mixName, 32, ImGuiInputTextFlags.EnterReturnsTrue);
                    ImGui.SameLine();
                    done |= ImGui.Button("Keep");
                    if(done && mixName.Trim().Length > 0) {
                        p.mainConfig.RpMixes.RemoveAll(m => m.Name == mixName.Trim());
                        if(p.mainConfig.RpMixes.Count < 40) p.mainConfig.RpMixes.Add(new RpKeptMix { Name = mixName.Trim(), Colour = shown, Strength = prop.Strength });
                        p.Save();
                        ImGui.CloseCurrentPopup();
                    }
                    PluginTip.EndPopup();
                }
            }

            // How it's gone to your head: by what you drink and smoke.
            void Feeling() {
                if(!Section("Drunk and high", FontAwesomeIcon.Dizzy, width, true)) return;
                ImGui.TextDisabled(RpTipsy.Feels(p.tipsy.Drunk, p.tipsy.High));
                if(OptionsWindow.ToolButton("Sober up", FontAwesomeIcon.Tint, half, PanelAccent, hint: "A bottle of water in your hand. The more you drink of it, the more sober you are.")) SoberUp();
                PanelOutline(false);
                ImGui.SameLine();
                if(OptionsWindow.ToolButton("Effects", FontAwesomeIcon.SlidersH, half, PanelAccent, hint: "What it does to you and your screen.")) ImGui.OpenPopup("##rpeffects");
                PanelOutline(false);
                if(!PluginTip.BeginPopup("##rpeffects")) return;
                var save = false;
                var wide = 22 * em;
                var speed = p.mainConfig.RpHead * 100;
                if(PanelSlider("Goes to head", ref speed, 0, 300, 100, speed <= .5f ? "never" : "%.0f%%", "How fast a drink works. 0: you drink all night and feel nothing.", wide, ref save)) p.mainConfig.RpHead = speed <= .5f ? 0 : speed / 100;
                var wears = p.mainConfig.RpWears;
                if(PanelSlider("Wears off", ref wears, 0, 4, 1, wears <= .02f ? "never" : "%.1fx", "How fast it goes. 1: a drink in about a quarter of an hour.", wide, ref save)) p.mainConfig.RpWears = wears <= .02f ? 0 : wears;
                Gap();
                var seen = p.mainConfig.RpScreenDrunk * 100;
                if(PanelSlider("Drunk screen", ref seen, 0, 100, 100, seen < .5f ? "off" : "%.0f%%", "Your own screen only. Off by itself in cutscenes, PvP, and fights outside duties.", wide, ref save)) p.mainConfig.RpScreenDrunk = seen / 100;
                seen = p.mainConfig.RpScreenHigh * 100;
                if(PanelSlider("High screen", ref seen, 0, 100, 100, seen < .5f ? "off" : "%.0f%%", "Your own screen only. Off by itself in cutscenes, PvP, and fights outside duties.", wide, ref save)) p.mainConfig.RpScreenHigh = seen / 100;
                ImGui.BeginDisabled(p.mainConfig.RpScreenDrunk <= 0 && p.mainConfig.RpScreenHigh <= 0);
                save |= UiToggle("Less motion on screen", ref p.mainConfig.RpScreenCalm);
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered()) PluginTip.Text("Only the colours and the blur: nothing swims, doubles or trails.");
                Gap();
                save |= UiToggle("Sway and heavy eyes", ref p.mainConfig.RpTipsyBody);
                if(ImGui.IsItemHovered()) PluginTip.Text("Pairs see it too.");
                ImGui.BeginDisabled(!p.mainConfig.RpTipsyBody);
                save |= UiToggle("Drunk walk", ref p.mainConfig.RpTipsyWalk);
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered()) PluginTip.Text("Only how you're drawn: you still go exactly where you steer.");
                Gap();
                save |= UiToggle("Pairs can take what I put down", ref p.mainConfig.RpShare);
                if(save) p.Save();
                PluginTip.EndPopup();
            }

            // Water: into a hand that's free, to be drunk.
            void SoberUp() {
                if(p.rpItems.Values.FirstOrDefault(i => i.P.Owner == me.Address && !i.Going && i.P is { Type: "rp_water", Side: not null } && i.P.Ml > 1) is { } had) { hand = RpSide(had.P.Side!.Value); p.rpSaid = "You have water already: drink it."; return; }
                var to = hand < 2 && p.RpFreeHand(me.Address, hand) ? hand : p.RpFreeHand(me.Address, 1) ? 1 : p.RpFreeHand(me.Address, 0) ? 0 : -1;
                if(to < 0) { p.rpSaid = "Your hands are full. Water needs one."; return; }
                if(p.RpEquip(me.Address, to, "rp_water", 1, out p.rpSaid) == null) return;
                (hand, p.rpSaid) = (to, "Drink it: water sobers you up.");
            }

            void Take(string type, float fill) {
                if(hand == 2) hand = phoneHand >= 0 ? 1 - phoneHand : p.RpHas(me.Address, 1) == null ? 1 : 0;
                if(p.toyInHand[hand] >= 0) p.toyInHand[hand] = -1;   // (one thing in a hand)
                if(type == "rp_cigarette" && fill > 0 && p.RpTakeOne(me.Address, hand)) return;
                p.RpEquip(me.Address, hand, type, fill, out p.rpSaid);
            }

            // The button just drawn: at its right end, one of its own for puffing on by itself. True: the mouse is on that.
            bool Loop(RpItem held, bool pressed) {
                Vector2 low = ImGui.GetItemRectMin(), high = ImGui.GetItemRectMax();
                var tall = high.Y - low.Y;
                var from = new Vector2(high.X - tall, low.Y);
                var over = ImGui.IsItemHovered() && ImGui.IsMouseHoveringRect(from, high);
                var draw = ImGui.GetWindowDrawList();
                if(over || held.Auto) draw.AddRectFilled(from + new Vector2(2), high - new Vector2(2), ImGui.GetColorU32(held.Auto ? PanelAccent with { W = over ? .42f : .30f } : new Vector4(1, 1, 1, .12f)), tall * .18f);
                SettingsWindow.IconText(draw, (from + high) / 2, FontAwesomeIcon.SyncAlt, held.Auto ? new Vector4(1) : new Vector4(1, 1, 1, over ? .9f : .45f), .72f);
                if(!over) return false;
                if(pressed) { if(held.Auto) p.RpAutoSet(held, false); else p.RpAutoStart(held); }
                PluginTip.Text(held.Auto ? "Auto puff is on. Click to stop it." : "Auto puff: a drag now and then, by itself. One in each hand takes turns.");
                return true;
            }

            void Actions(RpItem held) {
                var scene = p.rpScene!;
                var prop = held.P;
                var third = (width - 2 * gap) / 3;
                var n = 0;
                void Next() { if(n++ % 3 != 0) ImGui.SameLine(); }
                // (a lighter: the one in your other hand or lips that it can light)
                var unlit = p.RpLighterReady(held) ? p.RpUnlit(me.Address) : null;
                if(p.rpMaking?.Glass == prop.Id) {
                    if(SettingsWindow.ActionButton("##rpstop", FontAwesomeIcon.Stop, "Stop making it", new Vector2(width, ImGui.GetFrameHeight() * 1.14f), true, SettingsWindow.Coral, Vector4.Lerp(SettingsWindow.ActionBackground, SettingsWindow.Coral, .3f))) p.RpMakingEnd();
                    if(ImGui.IsItemHovered()) PluginTip.Text("What's in the glass stays in it.");
                } else if(scene.Doing(prop.Id) is { } doing) {
                    var (name, icon, _) = RpUse(doing.Action);
                    if(unlit != null) {
                        if(PanelChoice("Light " + RpName(unlit.P.Type).ToLowerInvariant(), half, true, FontAwesomeIcon.Smoking)) p.RpDo(unlit, Use.LightUp, prop.Id);
                        PanelOutline(true);
                        if(ImGui.IsItemHovered()) PluginTip.Text("With the flame that's burning.");
                        ImGui.SameLine();
                    }
                    if(SettingsWindow.ActionButton("##rpstop", FontAwesomeIcon.Stop, "Stop", new Vector2(unlit != null ? half : width, ImGui.GetFrameHeight() * 1.14f), true, SettingsWindow.Coral, Vector4.Lerp(SettingsWindow.ActionBackground, SettingsWindow.Coral, .42f)))
                        p.RpStopIt(held);
                    if(ImGui.IsItemHovered()) PluginTip.Action(held.Auto ? "Stop, auto puff too" : "Stop: " + name);
                } else {
                    foreach(var use in PropScene.Actions(prop)) {
                        if(prop.Pack != null) continue;      // (about to be taken out of its pack)
                        if(use is Use.Interview or Use.Film or Use.Photo) continue;   // (someone else's face: not yet. The camera: only to be held)
                        if(prop.Rig.Kind == "drink" && use is Use.Stir or Use.Dress or Use.Sip) continue;   // (further down; a sip: a click on Drink)
                        Next();
                        var (name, icon, tip) = RpUse(use);
                        var next = use == Use.LightUp && held.Fresh;   // (just out of its pack: that's what's next)
                        var chosen = PanelChoice(name, third, next, icon);
                        // (held down for as long as you want more: begun as it's pressed)
                        var holds = use is Use.Finish or Use.Pour;
                        var sip = use == Use.Finish && chosen;       // (let go of before it was held: just the one)
                        if(use == Use.Finish) chosen = ImGui.IsItemActive() && ImGui.IsMouseDown(ImGuiMouseButton.Left) && ImGui.GetIO().MouseDownDuration[0] > .25f;
                        else if(holds) chosen = ImGui.IsItemActivated();
                        if(sip && !chosen) p.RpDo(held, Use.Sip);
                        var fast = holds && ImGui.GetIO().KeyShift;
                        var loop = use == Use.Puff && Loop(held, chosen);
                        if(chosen && !loop) {
                            if(use == Use.Finish) p.RpDo(held, use, fast: fast, hold: true);
                            else if(use != Use.Pour) hand = p.RpUseIt(held, use, hand);
                            else {
                                var into = scene.PourTargets(me.Address, prop.Id).ToArray();
                                if(into.Length == 1) p.RpDo(held, use, into[0].Id, fast: fast, hold: true);
                                else if(into.Length == 0) p.rpSaid = RpPutsDown ? "Hold an open glass with room in the other hand, or put one down in reach." : "Hold an open glass with room in your other hand.";
                                else ImGui.OpenPopup("##rpinto");
                            }
                        }
                        PanelOutline(next);
                        if(ImGui.IsItemHovered() && !loop) PluginTip.Text(use == Use.Puff && prop.Rig.Kind == "smoke" && !prop.Lit ? "Lit first, if your other hand's free." : tip);
                    }
                    if(PluginTip.BeginPopup("##rpinto")) {
                        foreach(var glass in scene.PourTargets(me.Address, prop.Id).ToArray())
                            if(ImGui.Selectable($"{RpName(glass.Type)}, {glass.Fill * 100:0}% ({(glass.Side is { } at ? ToyHandNames[RpSide(at)].ToLowerInvariant() : "put down")})##{glass.Id}")) p.RpDo(held, Use.Pour, glass.Id);
                        PluginTip.EndPopup();
                    }
                    if(RpPutsDown && prop.Rig.Kind is not ("rope" or "hose") && !prop.Mouth) {
                        Next();
                        if(PanelChoice("Put down", third, p.rpPlacing == prop.Id, FontAwesomeIcon.ChevronCircleDown)) { p.rpPlacing = p.rpPlacing == prop.Id ? 0 : prop.Id; p.rpPlaceYaw = 0; p.rpSaid = string.Empty; }
                        PanelOutline(p.rpPlacing == prop.Id);
                        if(ImGui.IsItemHovered()) PluginTip.Text("On a table, a counter or the ground near you.");
                    }
                    if(prop.Rig.Kind == "smoke" && prop.Lit && !prop.Mouth) {
                        Next();
                        if(PanelChoice("Rest it", third, false, FontAwesomeIcon.ChevronCircleDown)) p.RpUseIt(held, Use.RestOn, hand);
                        PanelOutline(false);
                        if(ImGui.IsItemHovered()) PluginTip.Text(RpUse(Use.RestOn).Tip);
                    }
                    if(prop.Rig.Kind == "smoke") {
                        if(prop.Lit) {
                            Next();
                            if(PanelChoice("Put out", third, false, FontAwesomeIcon.FireExtinguisher)) scene.SetLit(me.Address, prop.Id, false);
                            PanelOutline(false);
                        }
                        Gap();
                        if(!prop.Mouth) {
                            // (how it's held)
                            var each = (width - (RpPoseOrder.Length - 1) * gap) / RpPoseOrder.Length;
                            foreach(var i in RpPoseOrder) {
                                if(i > 0) ImGui.SameLine();
                                if(PanelChoice(RpPoseNames[i], each, prop.Pose == i)) p.RpPoseSet(prop, i);
                                PanelOutline(prop.Pose == i);
                                if(ImGui.IsItemHovered()) PluginTip.Text(RpPoseTips[i]);
                            }
                        }
                        // (where in the lips: its left the left of them)
                        var aside = -prop.Lips * 100;
                        var set = false;
                        var said = MathF.Abs(aside) < .5f ? "0" : FormattableString.Invariant($"{MathF.Abs(aside):0} {(aside < 0 ? "left" : "right")}");
                        if(PanelSlider("In the lips", ref aside, -100, 100, 0, said, "Where it sits in your lips: 0 is the middle, then as far to your left or right as you like.", width, ref set)) {
                            if(MathF.Abs(aside) < 3) aside = 0;
                            scene.SetLips(me.Address, prop.Id, -aside / 100);
                            p.config.RpLipAt = prop.Lips;
                        }
                        if(set) p.Save();
                    }
                    if(unlit != null) {
                        Next();
                        if(PanelChoice("Light " + RpName(unlit.P.Type).ToLowerInvariant(), third * 1.5f, false, FontAwesomeIcon.Smoking)) p.RpDo(unlit, Use.LightUp, prop.Id);
                        PanelOutline(false);
                    }
                    // (what it can have in it and on it: ice, a straw, all of it)
                    if(GlassTops.Can(prop.Rig) != 0) {
                        Next();
                        var any = RpTopsOn(prop) != 0;
                        if(PanelChoice("Toppings", third, any, FontAwesomeIcon.Lemon)) ImGui.OpenPopup("##rptops");
                        PanelOutline(any);
                        if(ImGui.IsItemHovered()) PluginTip.Text("Ice, a straw, cream, a slice: your other hand puts it on.");
                        if(PluginTip.BeginPopup("##rptops")) { p.RpDrawTops(held); PluginTip.EndPopup(); }
                    }
                    // (nothing's poured into a bottle)
                    if(PropScene.PoursOut(prop.Rig) && !prop.Rig.Can && prop.Fill < .98f) {
                        Next();
                        if(PanelChoice("Fill up", third, false, FontAwesomeIcon.Fill)) scene.Stock(me.Address, prop.Id, prop.Capacity, prop.Liquid);
                        PanelOutline(false);
                    }
                    if(prop.Rig.Kind == "drink" && prop.Rig.Cap.Length == 0 && prop.Rig.Spout.Length == 0 && !prop.Rig.Can) {
                        Next();
                        if(PanelChoice("Add", third, false, FontAwesomeIcon.EyeDropper)) ImGui.OpenPopup("##rpadd");
                        PanelOutline(false);
                        if(ImGui.IsItemHovered()) PluginTip.Text("Anything from the bar or the kitchen: your other hand pours it in. The longer you hold one down, the more.");
                        if(PluginTip.BeginPopup("##rpadd")) { if(p.RpDrawAdd(em, out var slowly) is { } thing) p.RpAdd(held, thing, slowly); PluginTip.EndPopup(); }
                        if(prop.Fill > 0) {
                            Next();
                            if(PanelChoice("Stir", third, false, FontAwesomeIcon.UtensilSpoon)) p.RpStir(held);
                            PanelOutline(false);
                        }
                    }
                    if(prop.Type == "rp_highball") {
                        Next();
                        if(PanelChoice("Fizzy", third, prop.Fizzy, FontAwesomeIcon.Soap)) scene.SetFizz(me.Address, prop.Id, !prop.Fizzy);
                        PanelOutline(prop.Fizzy);
                        if(ImGui.IsItemHovered()) PluginTip.Text("Bubbles in it.");
                    }
                }
                if(prop.Capacity <= 0) return;
                if(prop.Rig.Kind == "drink") {
                    // (what it is, apart from what's done with it)
                    Gap();
                    if(!prop.Rig.Can) Colours(prop);
                    // (how much, how strong: by what's poured into it)
                    ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
                    ImGui.TextUnformatted(prop.Fill <= .001f ? "Empty" : prop.Strength < .005f ? FormattableString.Invariant($"{prop.Fill * 100:0}% full, no alcohol") : FormattableString.Invariant($"{prop.Fill * 100:0}% full, {RpStrength.Name(prop.Strength).ToLowerInvariant()}, {prop.Strength * 100:0.#}% alcohol"));
                    ImGui.PopStyleColor();
                }
            }
        }
    }

    // ---- the hands' handles, and a glass being put down (while the window's open)

    private int rpDrag = -1;
    private bool rpDragTurning, rpEditDirty;

    private void SetRpEdit(RpItem item, int side, SignEditData edit) {
        if(SignEditClamp(edit) is not { } e) return;
        (config.RpEdits ??= new())[$"{RpHoldType(item.P)}:{side}"] = SignEditKept(e);
        rpEditDirty = true;
    }

    private void DrawRpHandles() {
        RpPlacedHover();
        if(rpEditDirty && rpDrag < 0 && elbowDrag == null) { rpEditDirty = false; Save(); }
        // (being put down: from the bubble too, the window shut)
        if(rpPlacing != 0 && !GameGui.GameUiHidden && SelfActor() is { } placer) { rpDrag = -1; RpPlaceClick(placer.Address); return; }
        if(rpPlacing == 0 && rpSliding == 0 && Environment.TickCount64 - leanLooks > 200) DropSurface();
        if(rpWindow is not { IsOpen: true } || GameGui.GameUiHidden || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) { rpDrag = -1; rpPlacing = 0; if(rpPlacedOn == 0 && rpSliding == 0 && Environment.TickCount64 - rpGrabPlaceAt > 120) DropRpGhost(); return; }
        if(overlay.Has(OverlayLayer.Prop) && rpPlacedOn == 0 && rpSliding == 0 && Environment.TickCount64 - rpGrabPlaceAt > 120) DropRpGhost();
        var anyHeld = false;
        for(var side = 0; side < 2; side++) {
            if(RpHas(me.Address, side) is not { } item || !rpArms.TryGetValue((me.Address, side), out var arm) || renderFrame - arm.Joints.Frame > 3 || item.P.Busy && rpDrag != side) continue;
            var world = rootAt + Vector3.Transform(arm.GizmoAt * rootScale, rootTurn);
            if(PoseHandle("prop", me.Address, side, world, rpDrag == side, ref rpDragTurning, out var move, out var turn, out var held)) {
                var frame = Quaternion.Normalize(rootTurn * arm.Heading);
                var edit = RpEditOf(item);
                SetRpEdit(item, side, edit with {
                    Move = edit.Move + Vector3.Transform(move, Quaternion.Inverse(frame)) / rootScale / MathF.Max(arm.Length, .01f),
                    Turn = Quaternion.Normalize(Quaternion.Inverse(frame) * turn * frame * edit.Turn),
                });
            }
            if(held) { rpDrag = side; anyHeld = true; }
        }
        if(!anyHeld) rpDrag = -1;
        for(var side = 0; side < 2; side++)
            if(RpHeld(me.Address, side) is { } item && rpArms.TryGetValue((me.Address, side), out var arm)) {
                var edit = RpEditOf(item);
                if(ElbowHandle("prop", me.Address, side, arm.Joints, edit.Swing, false, out var swing)) SetRpEdit(item, side, edit with { Swing = swing });
            }
    }

    /// <summary>A hand's handle - the hand itself lit, or a circle: dragged, turned, pushed away with the wheel. True: moved -
    /// how far and how it's turned (the world's).</summary>
    private bool PoseHandle(string of, nint who, int side, Vector3 world, bool mine, ref bool turning, out Vector3 move, out Quaternion turn, out bool held) {
        (move, turn, held) = (Vector3.Zero, Quaternion.Identity, false);
        if(!GameGui.WorldToScreen(world, out var screen)) return false;
        var io = ImGui.GetIO();
        var scale = UiScale;
        var radius = 22 * scale;
        var off = Vector2.Distance(io.MousePos, screen) - radius;
        var own = HandleReady(who, side, PosePart.Hand) && MouseOffHand(who, side, io.MousePos, out off);
        var circle = !own || !HandleSeen(who, side, PosePart.Hand);
        var over = off <= 3 * scale;
        if(!mine && (off > 50 * scale || signGizmoBusy)) return false;
        if(own) {
            LightHandle(who, side, PosePart.Hand, off, over, mine);
            if(!mine && !over && !circle) return false;
        }
        ImGui.SetNextWindowPos((own && (mine || over) ? io.MousePos : screen) - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        bool hovered = false, changed = false;
        if(ImGui.Begin($"##{of}hand{side}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            hovered = ImGui.IsItemHovered();
            if(ImGui.IsItemActivated()) turning = ImGui.IsMouseDown(ImGuiMouseButton.Right);
            held = ImGui.IsItemActive();
            if(hovered || held) {
                signGizmoBusy = true;
                PluginTip.Show("Hand", null, ("Move", "LMB + drag"), ("Rotate", "RMB + drag"), ("Roll", "Shift + RMB"), ("Closer or further", "Wheel"));
            }
            if(held && io.MouseDelta != Vector2.Zero) {
                if(!turning) changed = ScreenMove(world, io.MouseDelta, out move);
                else if(ScreenWays(world, out var right, out var down)) {
                    const float degrees = MathF.PI / 180 * .45f;
                    var across = Vector3.Normalize(right);
                    turn = io.KeyShift ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(right, down)), io.MouseDelta.X * degrees)
                        : Quaternion.CreateFromAxisAngle(Vector3.UnitY, io.MouseDelta.X * degrees) * Quaternion.CreateFromAxisAngle(across, io.MouseDelta.Y * degrees);
                    changed = true;
                }
            } else if(hovered && io.MouseWheel != 0 && CameraPosition(out var camera) && (world - camera).LengthSquared() > 1e-6f) {
                move = Vector3.Normalize(world - camera) * (io.MouseWheel * .02f);
                changed = true;
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        if(circle) {
            var draw = ImGui.GetForegroundDrawList();
            draw.AddCircleFilled(screen, radius, held ? 0x70FFD840u : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
            draw.AddCircle(screen, radius, held || hovered ? 0xFF40D8FFu : 0xE0FFFFFFu, 0, 2.5f * scale);
        }
        return changed;
    }
}
