using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using SlappyProps;
using static GrabbySlappy.HeldThings;
using static GrabbySlappy.PropDyes;

namespace GrabbySlappy;

// The RP Props window: a hand, what goes in it, what to do with it. Laid out as Signs and Toys are.
public sealed partial class Plugin {
    /// <summary>What someone's mixed and kept: a name, how it looks, how strong.</summary>
    public sealed class RpKeptMix { public string Name = string.Empty; public Vector3 Colour; public float Strength, Wakes; }

    private Window rpWindow = null!;
    private long rpPlacing;                     // (the one being put down: the next click's where)
    private bool RpPlacing => rpPlacing != 0;
    private bool RpIsPlacing(long id) => rpPlacing == id;
    private void RpStartPlacing(long id) => (rpPlacing, rpPlaceYaw) = (id, 0);
    private void RpTogglePlacing(long id) => RpStartPlacing(RpIsPlacing(id) ? 0 : id);
    private void RpStopPlacing(long? id = null) { if(id == null || rpPlacing == id) rpPlacing = 0; }

    // (which of its tabs each is on: RpTabs)
    internal enum RpTab { Bar, Cafe, Snacks, Smokes, More = 5 }   // (4 was the gifts': the numbers are kept in the settings)
    private static readonly (RpTab Tab, string Name, FontAwesomeIcon Icon)[] RpTabs = {
        (RpTab.Bar, "Bar", FontAwesomeIcon.GlassMartini), (RpTab.Cafe, "Cafe", FontAwesomeIcon.Coffee), (RpTab.Snacks, "Snacks", FontAwesomeIcon.Hamburger), (RpTab.Smokes, "Smokes", FontAwesomeIcon.Smoking), (RpTab.More, "More", FontAwesomeIcon.EllipsisH),
    };
    internal static readonly (RpTab Tab, string Title, FontAwesomeIcon Icon, (string Type, string Name)[] Props)[] RpGroups = {
        (RpTab.Bar, "Glasses", FontAwesomeIcon.GlassMartini, new[] { ("rp_rocks", "Whiskey"), ("rp_shot", "Shot"), ("rp_highball", "Highball"), ("rp_martini", "Martini"), ("rp_coupe", "Coupe"), ("rp_wine", "Wine"), ("rp_soda", "Tall glass") }),
        (RpTab.Bar, "Bottles", FontAwesomeIcon.WineBottle, new[] { ("rp_bottle", "Bourbon"), ("rp_decanter", "Decanter"), ("rp_vodka", "Vodka"), ("rp_whiskey", "Whiskey"), ("rp_liqueur", "Herbal liqueur"), ("rp_winebottle", "Red wine"), ("rp_champagne", "Champagne"), ("rp_sake", "Sake"), ("rp_syrup", "Syrup"), ("rp_juice", "Juice"), ("rp_shaker", "Shaker") }),
        (RpTab.Bar, "Beer", FontAwesomeIcon.Beer, new[] { ("rp_beer_amber", "Amber ale"), ("rp_beer_lager", "Lager"), ("rp_can_dry", "Dry lager can"), ("rp_can_stout", "Stout can"), ("rp_six_amber", "Six ales"), ("rp_six_lager", "Six lagers"), ("rp_six_dry", "Six lager cans"), ("rp_six_stout", "Six stout cans") }),
        (RpTab.Cafe, "Cups", FontAwesomeIcon.Coffee, new[] { ("rp_mug", "Mug"), ("rp_cup", "Coffee cup"), ("rp_espresso", "Espresso cup"), ("rp_teacup", "Teacup"), ("rp_latte", "Latte glass"), ("rp_togo", "Paper cup"), ("rp_iced", "Iced cup"), ("rp_shake", "Milkshake glass") }),
        (RpTab.Cafe, "Pots", FontAwesomeIcon.FillDrip, new[] { ("rp_coffeepot", "Coffee pot"), ("rp_teapot", "Teapot"), ("rp_milkjug", "Creamer") }),
        (RpTab.Cafe, "Soft drinks", FontAwesomeIcon.Tint, new[] { ("rp_can_cola", "Cola"), ("rp_can_citrus", "Citrus soda"), ("rp_can_energy", "Energy drink"), ("rp_water", "Water") }),
        (RpTab.Snacks, "Food", FontAwesomeIcon.Hamburger, new[] { ("rp_sandwich", "Club sandwich"), ("rp_burger", "Burger"), ("rp_pizza", "Pizza slice"), ("rp_hotdog", "Hot dog"), ("rp_taco", "Taco"), ("rp_onigiri", "Rice ball"), ("rp_apple", "Apple") }),
        (RpTab.Snacks, "Sweet", FontAwesomeIcon.IceCream, new[] { ("rp_lolly", "Lollipop"), ("rp_donut", "Donut"), ("rp_cookie", "Cookie"), ("rp_icecream", "Ice cream"), ("rp_chocolate", "Chocolate bar") }),
        (RpTab.Snacks, "To share", FontAwesomeIcon.ShoppingBag, new[] { ("rp_crisps", "Bag of crisps"), ("rp_popcorn", "Popcorn"), ("rp_fries", "Fries"), ("rp_pizzabox", "Pizza box") }),
        (RpTab.Smokes, "Smoking", FontAwesomeIcon.Smoking, new[] { ("rp_cigarette", "Cigarette"), ("rp_joint", "Joint"), ("rp_lighter", "Lighter"), ("rp_torch", "Blowtorch"), ("rp_pack", "Cigarette pack"), ("rp_vape", "Pod vape"), ("rp_vapepen", "Vape pen") }),
        (RpTab.Smokes, "They burn down", FontAwesomeIcon.Burn, new[] { ("rp_burn_cigarette", "Burning cigarette"), ("rp_burn_joint", "Burning joint"), ("rp_burn_cigar", "Burning cigar") }),
        (RpTab.Smokes, "Cigars", FontAwesomeIcon.Fire, new[] { ("rp_cigar", "Cigar"), ("rp_cigarbox", "Cigar box"), ("rp_cutter", "Cigar cutter"), ("rp_matchbox", "Matches"), ("rp_ashtray", "Glass ashtray"), ("rp_ashtray_big", "Marble ashtray") }),
        (RpTab.More, "Stage and camera", FontAwesomeIcon.Microphone, new[] { ("rp_mic", "Microphone"), ("rp_pressmic", "News mic"), ("rp_newscam", "News camera") }),
        (RpTab.More, "Games", FontAwesomeIcon.BasketballBall, new[] { ("rp_basketball", "Basketball"), ("rp_hoop", "Hoop"), ("rp_volleyball", "Volleyball"), ("rp_dart", "Dart"), ("rp_dartboard", "Dart board") }),
        (RpTab.More, "Gym", FontAwesomeIcon.Dumbbell, new[] { ("rp_dumbbell", "Dumbbell"), ("rp_towel", "Towel") }),
        (RpTab.More, "Little things", FontAwesomeIcon.Magic, new[] { ("rp_lipstick", "Lipstick"), ("rp_fan", "Hand fan"), ("rp_bubbles", "Soap bubbles"), ("rp_pistol", "Pistol") }),
    };

    // (what only the dev would see till it's ready: nothing, just now)
    internal static bool RpDevOnly(string type) => false;
    private const bool RpPutsDown = true;                  // (putting things down)

    /// <summary>The tab something's on.</summary>
    internal static RpTab RpTabOf(string type) {
        foreach(var group in RpGroups) foreach(var (id, _) in group.Props) if(id == type) return group.Tab;
        return RpTab.Bar;
    }

    internal static string RpName(string type) {
        foreach(var group in RpGroups) foreach(var (id, name) in group.Props) if(id == type) return name;
        return type switch { "rp_match" => "Match", "rp_spoon" => "Bar spoon", "rp_crisp" => "Crisp", "rp_popcorn_bit" => "Popcorn", "rp_fry" => "Fry", _ => type };
    }

    internal static (string Name, FontAwesomeIcon Icon, string Tip) RpUse(Use use) => use switch {
        Use.Pour => ("Pour", FontAwesomeIcon.FillDrip, (RpPutsDown ? "Into a glass: in your other hand, or put down in reach." : "Into an open glass in your other hand.") + " Hold to keep pouring, Shift for faster. A click pours a measure."),
        Use.Sip => ("Sip", FontAwesomeIcon.WineGlass, "A sip."),
        Use.Finish => ("Drink", FontAwesomeIcon.GlassCheers, "Click: a sip. Hold: keep drinking, Shift for faster."),
        Use.Uncap => ("Take cap off", FontAwesomeIcon.WineBottle, "With your other hand, if that's free. It stays off."),
        Use.Recap => ("Put cap on", FontAwesomeIcon.WineBottle, "Back on it."),
        Use.Puff => ("Puff", FontAwesomeIcon.Wind, "Click: one puff. Hold: for as long as you hold."),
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
        Use.Throw => ("Throw", FontAwesomeIcon.LocationArrow, "Aim at a spot or at someone, then click. Glass breaks. Or right-click its bubble. Of a six pack, one bottle after another."),
        Use.Toss => ("Toss", FontAwesomeIcon.Share, "Flicked away. It\'s gone a few seconds after it lands."),
        Use.Taste => ("Taste", FontAwesomeIcon.Cookie, string.Empty),
        Use.Bite => ("Bite", FontAwesomeIcon.Utensils, "One bite."),
        Use.Eat => ("Eat it", FontAwesomeIcon.Hamburger, "Bite after bite, until it's gone or you stop."),
        Use.Play => ("Play", FontAwesomeIcon.Gamepad, "In both hands, until you stop."),
        Use.Kindle => ("Light hookah", FontAwesomeIcon.Fire, "The coals of one put down in reach."),
        Use.HangUp => ("Hang up", FontAwesomeIcon.Undo, "Back on its hook."),
        Use.Stir => ("Stir", FontAwesomeIcon.UtensilSpoon, "The drink in your other hand, or one in reach."),
        Use.PutDown => ("Put down", FontAwesomeIcon.ChevronCircleDown, string.Empty),
        Use.Dribble => ("Dribble", FontAwesomeIcon.ArrowsAltV, "Bounced on the floor until you stop. You can walk with it."),
        Use.Juggle => ("Toss it up", FontAwesomeIcon.ArrowUp, "Up and caught again, until you stop."),
        Use.Curl => ("Curls", FontAwesomeIcon.Dumbbell, "Up and down until you stop. One in each hand takes turns."),
        Use.Press => ("Overhead", FontAwesomeIcon.ArrowUp, "Pressed up over your head until you stop."),
        Use.Read => ("Read", FontAwesomeIcon.BookReader, "Page after page, until you stop."),
        Use.Leaf => ("Next page", FontAwesomeIcon.ChevronRight, string.Empty),
        Use.LeafBack => ("Page back", FontAwesomeIcon.ChevronLeft, string.Empty),
        Use.Blow => ("Blow bubbles", FontAwesomeIcon.Soap, "With your other hand, until you stop."),
        Use.Fan => ("Fan yourself", FontAwesomeIcon.Fan, "Until you stop."),
        Use.Wipe => ("Wipe face", FontAwesomeIcon.Tint, "Across your brow, down your cheek and neck."),
        Use.Sling => ("On shoulder", FontAwesomeIcon.LevelUpAlt, "Over your shoulder, your hand's free again."),
        Use.Scarf => ("Round neck", FontAwesomeIcon.User, "Round your neck, your hand's free again."),
        Use.TakeOff => ("Take it off", FontAwesomeIcon.HandHolding, "Into a free hand."),
        Use.HandOver => ("Holding it out", FontAwesomeIcon.HandHolding, "Till they take it."),
        Use.LightFor => ("Giving a light", FontAwesomeIcon.Fire, string.Empty),
        Use.Feed => ("Held to their lips", FontAwesomeIcon.HandHolding, "Till they've had enough, or you have."),
        Use.Catch => ("Lit", FontAwesomeIcon.Fire, string.Empty),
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
}

internal sealed partial class PropDoings {
    internal RpItem? RpInMouth(nint who) => props.Scene?.InMouth(who) is { } p && props.Find(p.Id, out var item) ? item : null;

    /// <summary>A cigarette lit: by the lighter in a hand, or one that's only there for it. No hand for one: lit all the same.</summary>
    private void RpLight(RpItem item) {
        if(props.Scene is not { } scene || SelfActor() is not { } me) return;
        for(var side = 1; side >= 0; side--) if(props.Has(me.Address, side) is { } had && had != item && RpLighterReady(had)) { RpDo(item, Use.LightUp, had.P.Id); return; }
        foreach(var side in surfaces.Leans.HandsBy(me.Address)) {
            if(!FreeHand(me.Address, side)) continue;
            if(Equip(me.Address, side, "rp_lighter", 0) is not { } lent) return;
            lent.Lent = true;
            propWaits.Models(item.P.Id, Use.LightUp, lent.P.Id, clock.Elapsed.TotalSeconds);
            return;
        }
        scene.SetLit(me.Address, item.P.Id, true);
    }

    /// <summary>There's a lighter in a hand to light one with, or a hand free for one.</summary>
    private bool RpCanLight(nint me) {
        for(var side = 0; side < 2; side++) if(FreeHand(me, side, out var had) || had != null && RpLighterReady(had)) return true;
        return false;
    }

    /// <summary>A lighter one can be lit with: shut, or burning already.</summary>
    internal bool RpLighterReady(RpItem item) => item.P.Rig.Kind == "lighter" && (!item.P.Busy || props.Scene?.Burning(item.P.Id) == true) || RpBurnsNow(item.P) && !item.P.Busy;

    /// <summary>A puff on one that isn't lit: lit first, with a lighter - if there's a hand for it.</summary>
    private void RpLightThenPuff(RpItem item) {
        propWaits.Cancel(PropWait.Lit);
        if(SelfActor() is { } me && RpCanLight(me.Address)) {
            RpLight(item);
            if(propWaits.ToLight(item.P.Id) || props.Scene?.Doing(item.P.Id) is { Action: Use.LightUp }) propWaits.AfterLight(item.P.Id);
            return;
        }
        RpDo(item, Use.Puff);
    }

    /// <summary>The one to be puffed on now: lit, the lighter shut again. (Broken off before it was lit: none.)</summary>
    private RpItem? RpPuffDue() {
        if(propWaits.Idle(PropWait.Lit, props) is not { } item || propWaits.ToLight(item.P.Id)) return null;
        propWaits.Cancel(PropWait.Lit);
        return item.P.Lit ? item : null;
    }

    /// <summary>One of yours set doing something.</summary>
    internal void RpDo(RpItem item, Use use, long target = 0, int side = 1, bool fast = false, bool hold = false, float ml = 0, bool arrived = false) {
        Say(string.Empty);
        if(use == Use.Puff && rpPuffHold) (hold, rpPuffHold) = (RpMouseDown, false);
        if(props.Scene is not { } scene || SelfActor() is not { } me) return;
        // (something a pair holds: up to them)
        if(!arrived && target != 0 && others.UpToThem(item, use, target, () => RpDo(item, use, target, side, fast, hold && RpMouseDown, ml, arrived: true))) return;
        // (something that stands there: up to it first, if it's further than an arm)
        if(!arrived && use is Use.Pour or Use.Stir or Use.Tap or Use.StubOut or Use.Kindle && target != 0 && scene.Props.TryGetValue(target, out var stands) && stands.Placed && item.P.Side is { } with) {
            RpUpTo(stands.Grip.At, RpSide(with), () => RpDo(item, use, target, side, fast, hold && (Drinks.RpAddingFrom(item.P.Id) || RpMouseDown), ml, arrived: true),
                use == Use.Pour && propHands.RpTrack(me.Address) ? scene.PourReach(item.P.Id, target) : null);
            return;
        }
        // (poured into an empty glass: that's the drink's colour from the start - a new colour's a new stand-in, made while there's nothing in it)
        if(use == Use.Pour && scene.Props.TryGetValue(target, out var into) && into.Fill <= .001f) {
            (into.Liquid, into.Strength, into.Wakes) = (item.P.Liquid, item.P.Strength, item.P.Wakes);
            if(props.Find(target, out var glass)) { into.Fill = .002f; drinkColour.Look(glass); }
        }
        if(!scene.Start(new Request(me.Address, item.P.Id, use, target, Into: RpHand(side), Ml: ml, Fast: fast, Hold: hold))) { Say(scene.Reason); return; }
        Began(item);
        if(hold && !Drinks.RpAddingFrom(item.P.Id)) Press(item.P.Id);
    }

    /// <summary>One of its buttons pressed - in the window, on its bubble. <paramref name="hand"/>: the one it's in. Which hand it, or what
    /// comes of it, is in after. (Poured, drunk for as long as it's held: RpDo.)</summary>
    internal int RpUseIt(RpItem held, Use use, int hand) {
        if(SelfActor() is not { } me) return hand;
        Say(string.Empty);
        if(RpUseMore(held, use, ref hand)) return hand;
        switch(use) {
            case Use.LightUp: RpLight(held); return hand;
            case Use.Puff when held.P.Rig.Kind == "smoke" && !held.P.Lit: RpLightThenPuff(held); return hand;
            case Use.TakeOne:
                if(props.Has(me.Address, 1 - hand) != null) { Say("Your other hand is full."); return hand; }
                if(RpTakeOne(me.Address, 1 - hand)) return 1 - hand;
                if(Said.Length == 0) Say("Your other hand is busy.");
                return hand;
            case Use.TakeOut or Use.TakeOff: {
                var phone = others.PhoneUp() ? others.PhoneSide() : -1;
                var free = props.Held(me.Address, 1) == null && phone != 1 ? 1 : props.Held(me.Address, 0) == null && phone != 0 ? 0 : -1;
                if(free < 0) { Say("Both hands are full."); return hand; }
                RpDo(held, use, 0, free);
                return free;
            }
            case Use.Uncap or Use.Recap: RpDo(held, use, fast: !FreeHand(me.Address, 1 - hand)); return hand;
            // (a mirror in the other hand: looked in, putting on lipstick)
            case Use.Apply: RpDo(held, use, props.Held(me.Address, 1 - hand) is { } other && other.P.Type == "rp_mirror" && !other.P.Busy ? other.P.Id : 0); return hand;
            default: RpDo(held, use); return hand;
        }
    }

    internal void RpStopIt(RpItem held) {
        if(Drinks.RpMakingFor(held.P.Id)) { Drinks.RpMakingEnd(); return; }
        if(Sips.RpStopSipping(held.P.Id)) return;
        if(Auto(held)) AutoSet(held, false);
        propWaits.Cancel(PropWait.Lit);
        props.Scene?.Stop(held.P.Owner, held.P.Id);
    }

    internal void RpPoseSet(Prop prop, int pose) {
        if(props.Scene?.SetPose(prop.Owner, prop.Id, pose) != true) return;
        if(prop.Rig.Kind == "drink" && pose > 0) prop.AsGripped = null;   // (taken up some other way before: not any more)
        (config.RpPoses ??= new())[prop.Type] = pose;
        Save();
    }

    /// <summary>What floats in it is marshmallows, not ice.</summary>
    internal static bool RpFluffy(Prop p) => (GlassTops.Can(p.Rig) & Top.Fluff) != 0;

    /// <summary>One of yours to be lit: in a hand, in your lips.</summary>
    internal RpItem? RpUnlit(nint me) {
        foreach(var one in props.All) if(one.P is { Rig.Kind: "smoke", Lit: false, Busy: false, Placed: false, Pack: null } && !one.Going && one.P.Owner == me) return one;
        return null;
    }
}

public sealed partial class Plugin {
    /// <summary>The window, at what's in that hand (2: the lips).</summary>
    private void RpShowWindow(int hand) {
        if(rpWindow is not RpPropsWindow window) return;
        window.Show(hand);
        window.IsOpen = true;
    }

    internal sealed class RpPropsWindow(Plugin plugin) : CharacterListWindow("RP Props (Experimental)###GrabbySlappyRpProps") {
        internal void Show(int which) { hand = which; seek = true; }
        private bool seek = true;                              // (its tab: that of what's in the hand picked)

        private static readonly string[] SideNames = { "Left", "Right", "Lips", "Worn" };
        private int hand = 1, phoneWas = -1;
        // (as tall as all of it, with little of what's open; the size it has, was given, has been dragged to: 0 - it fits)
        private float allTall, leastTall, tall, given, made;
        private bool anyOpen, resizing, growing;
        private Vector2 at;
        private string mixName = string.Empty;

        /// <summary>What caffeine does to your own screen (Drunk and high, its effects).</summary>
        private static void CaffeineSettings(Settings config, float wide, float em, ref bool save) {
            var seen = config.RpScreenCaffeine * 100;
            if(PanelSlider("Caffeine screen", ref seen, 0, 100, 100, seen < .5f ? "off" : "%.0f%%", "Your own screen only. Too much coffee. With drink in you as well, you see less of that.", wide, ref save)) config.RpScreenCaffeine = seen / 100;
            ImGui.BeginDisabled(config.RpScreenCaffeine <= 0);
            if(ImGui.Selectable("What it looks like", false, ImGuiSelectableFlags.DontClosePopups)) ImGui.OpenPopup("##rpcaffeine");
            ImGui.EndDisabled();
            if(!PluginTip.BeginPopup("##rpcaffeine")) return;
            foreach(var (which, name, tip) in RpCaffeine.Ways) {
                var on = (config.RpCaffeineLooks & (int)which) != 0;
                if(UiToggle(name, ref on)) { config.RpCaffeineLooks ^= (int)which; save = true; }
                if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            }
            PluginTip.EndPopup();
        }

        public override void OnOpen() => plugin.propPack.Ready();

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
            var rest = listTop + FooterHeight - ImGui.GetStyle().ItemSpacing.Y + ImGui.GetStyle().WindowPadding.Y;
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
            Look.PanelFold("##section" + title, says ?? title, icon, ref open, width);
            if(open != was) { kept[title] = open; (growing, made) = (open, 0); plugin.Save(); }
            return open;
        }

        private static void Gap() => ImGui.Dummy(new Vector2(0, .3f * ImGui.GetFontSize()));

        protected override void DrawBody() {
            var p = plugin;
            var config = p.mainConfig;
            if(!config.Enabled) { ImGui.TextDisabled("Enable Slappy to hold a prop."); return; }
            if(!p.propPack.Ready()) {
                ImGui.TextDisabled(p.propPack.Problem.Length > 0 ? "The props couldn't be loaded. See /xllog." : "Getting the props ready...");
                return;
            }
            if(SelfActor() is not { } me) return;
            var em = ImGui.GetFontSize();
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var column = ListColumn();
            var width = column * 2 + ImGui.GetStyle().ScrollbarSize + gap * 2;
            var half = (width - gap) / 2;
            var lips = p.propDoings.RpInMouth(me.Address);
            var worn = p.heldThings.RpWorn(me.Address);
            if(hand == 2 && lips == null || hand == 3 && worn == null) hand = 1;
            RpItem? InIt() => hand == 3 ? p.heldThings.RpWorn(me.Address) : hand == 2 ? p.propDoings.RpInMouth(me.Address) : p.props.Has(me.Address, hand);
            var item = InIt();
            var phoneHand = p.phone.IsOut ? p.phone.HandSide : -1;
            // (the phone come into the hand picked here: the other one, where what it held is)
            if(phoneHand != phoneWas) {
                if(phoneHand == hand) { hand = 1 - phoneHand; item = InIt(); }
                phoneWas = phoneHand;
            }

            // ---- the hands
            var spots = 2 + (lips == null ? 0 : 1) + (worn == null ? 0 : 1);
            var big = new Vector2((width - (spots - 1) * gap) / spots, ImGui.GetFrameHeight() * 1.6f);
            for(var spot = 0; spot < spots; spot++) {
                var side = spot == 2 && lips == null ? 3 : spot;
                if(side > 0) ImGui.SameLine();
                var held = side == 3 ? worn : side == 2 ? lips : p.props.Has(me.Address, side);
                if(Look.ActionButton(side == 0 ? "##rpleft" : side == 1 ? "##rpright" : side == 2 ? "##rplips" : "##rpworn", spots > 2 ? null : side == 0 ? FontAwesomeIcon.HandPointLeft : FontAwesomeIcon.HandPointRight,
                    $"{SideNames[side]}: {(held != null ? RpName(held.P.Type) : side == phoneHand ? "Phone" : "empty")}", big, hand == side, Look.PanelAccent, Look.PanelSelection)) { hand = side; seek = true; p.propDoings.Say(string.Empty); }
                Outline(hand == side);
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { if(held != null) p.props.LetGo(held.P.Id); else if(side == phoneHand) p.phone.PutAway(); }
                if(!ImGui.IsItemHovered()) continue;
                if(side == 2) PluginTip.Show("Between your lips", null, ("Select", "LMB"), ("Put away", "RMB"));
                else if(side == 3) PluginTip.Show(held?.P.Worn == 3 ? "Round your neck" : "Over your shoulder", null, ("Select", "LMB"), ("Put away", "RMB"));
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
                if(Look.PanelChoice(tabs[i].Name, (width - (tabs.Length - 1) * gap) / tabs.Length, on, width > 27 * em ? tabs[i].Icon : null) && !on) { config.RpTab = (int)tabs[i].Tab; p.Save(); }
                Look.PanelOutline(on);
            }
            var tab = (RpTab)config.RpTab;

            var listTop = ImGui.GetCursorPosY();

            // ---- a drink made: the glass for it into the hand, everything in it and on it
            var bar = tab is RpTab.Bar or RpTab.Cafe;
            if(bar && Look.ToolButton("Make a drink", FontAwesomeIcon.Blender, width, Look.PanelAccent, hint: "Cocktails, coffee, tea, hot chocolate, milkshakes, sodas: the right glass, and everything poured into it.")) { p.RpShelfFor(tab == RpTab.Cafe); ImGui.OpenPopup("##rpmake"); }
            if(bar) Look.PanelOutline(false);
            if(PluginTip.BeginPopup("##rpmake")) {
                if(p.RpDrawMenu(em) is { } made) { if(hand >= 2) hand = phoneHand >= 0 ? 1 - phoneHand : p.props.Has(me.Address, 1) == null ? 1 : 0; if(phoneHand != hand) p.propDoings.Drinks.RpMakePicked(me.Address, hand, made.R, made.How); }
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
            var room = allTall <= 0 ? float.MaxValue : ImGui.GetWindowSize().Y - ImGui.GetStyle().WindowPadding.Y - listTop - heads - (FooterHeight - between) + 1;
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
                        var accent = devOnly ? new Vector4(1, .4f, .4f, 1) : Look.PanelAccent;
                        var here = item?.P.Type == type;
                        var vessel = p.propPack.Rigs!.TryGetValue(type, out var rig) && PropScene.Open(rig);
                        ImGui.BeginDisabled(phoneHand == hand);
                        if(Look.ActionButton("##" + type, null, name, size, here || devOnly, accent, devOnly ? Vector4.Lerp(Look.ActionBackground, accent, here ? .42f : .16f) : Look.PanelSelection) && !p.quickBar.Dragging) {
                            if(here) p.props.LetGo(item!.P.Id); else Take(type, vessel ? 0f : 1f);
                        }
                        p.quickBar.DragFrom("prop:" + type);
                        Look.PanelOutline(here);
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
            if(FooterHeight > 0) ImGui.SetCursorPosY(MathF.Max(ImGui.GetCursorPosY(), ImGui.GetWindowSize().Y - ImGui.GetStyle().WindowPadding.Y - (FooterHeight - between)));
            var footerStart = ImGui.GetCursorPosY();
            item = InIt();

            // ---- what the one in this hand does
            Look.PanelHeading(item == null ? "Actions" : RpName(item.P.Type), FontAwesomeIcon.HandSparkles, width);
            if(item == null) ImGui.TextDisabled("Pick a prop to use it.");
            else Actions(item);

            // ---- the ones put down
            var placed = p.props.All.Where(i => i.P.Owner == me.Address && i.P.Placed && !i.Test).ToArray();
            if(placed.Length > 0 && Section("Put down", FontAwesomeIcon.ChevronCircleDown, width, true, $"Put down ({placed.Length})")) {
                // (a bar's worth: the last few, the others scrolled to)
                var many = placed.Length > 5;
                if(many) { Array.Reverse(placed); ImGui.BeginChild("##down", new Vector2(width, 5 * ImGui.GetFrameHeightWithSpacing())); }
                foreach(var down in placed) {
                    ImGui.PushID((int)down.P.Id);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(down.P.Capacity > 0 ? $"{RpName(down.P.Type)}, {down.P.Fill * 100:0}%" : RpName(down.P.Type));
                    ImGui.SameLine(width - 2 * (ImGui.GetFrameHeight() + gap) + (many ? -ImGui.GetStyle().ScrollbarSize : ImGui.GetStyle().WindowPadding.X));
                    ImGui.BeginDisabled(item != null || down.P.Busy || hand >= 2);
                    if(Look.ToolButton("Pick up", FontAwesomeIcon.HandHolding, ImGui.GetFrameHeight(), Look.PanelAccent, true, item != null ? "That hand is full" : "Pick up"))
                        p.RpTakeUp(down, hand);
                    ImGui.EndDisabled();
                    ImGui.SameLine();
                    if(Look.ToolButton("Remove", FontAwesomeIcon.Times, ImGui.GetFrameHeight(), Look.Coral, true)) p.props.Remove(down.P.Id);
                    ImGui.PopID();
                }
                if(many) ImGui.EndChild();
            }

            Feeling();

            // ---- (its line's room kept, said or not)
            ImGui.TextDisabled(p.propDoings.Drinks.RpMakingDrink ? p.propDoings.Drinks.RpMakingSays : p.propDoings.Said.Length > 0 ? p.propDoings.Said : p.RpPlacing ? "Click where. Wheel turns it, right-click cancels." : " ");
            ImGui.BeginDisabled(!p.props.All.Any(i => i.P.Owner == me.Address));
            if(Look.ToolButton("Reset position", FontAwesomeIcon.Redo, half, Look.PanelAccent, hint: "Put this hand back where it comes for this prop.") && item != null && config.RpEdits?.Remove($"{RpHoldType(item.P)}:{hand}") == true) p.Save();
            Look.PanelOutline(false);
            ImGui.SameLine();
            if(Look.ToolButton("Put all away", FontAwesomeIcon.HandPaper, half, Look.Coral)) p.props.PutAway(me.Address);
            Look.PanelOutline(false);
            ImGui.EndDisabled();
            Measured(listTop, footerStart, all, least);

            // What's in it: a colour of its own, one of the ready ones, one you've kept.
            void Colours(Prop prop) {
                PanelLabel("Colour");
                var shown = RpShown(prop.Liquid);
                ImGui.SetNextItemWidth(ImGui.GetFrameHeight());
                if(ImGui.ColorEdit3("##rpcolour", ref shown, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel)) p.props.Scene!.SetColour(prop.Id, RpLinear(shown));
                if(ImGui.IsItemHovered()) PluginTip.Text("Any colour for it.");
                ImGui.SameLine();
                var room = (width - (ImGui.GetCursorPosX() - ImGui.GetStyle().WindowPadding.X) - gap) / 2;
                if(Look.ToolButton("Drinks", FontAwesomeIcon.Palette, room, Look.PanelAccent, hint: "Ready ones, and those you've kept.")) ImGui.OpenPopup("##rpcolours");
                Look.PanelOutline(false);
                ImGui.SameLine();
                if(Look.ToolButton("Keep this", FontAwesomeIcon.Save, room, Look.PanelAccent, hint: "Kept as a drink of yours, with this colour and strength.")) { mixName = string.Empty; ImGui.OpenPopup("##rpkeep"); }
                Look.PanelOutline(false);
                if(PluginTip.BeginPopup("##rpcolours")) {
                    var n = 0;
                    foreach(var (name, colour) in RpColours) {
                        if(n++ % 6 != 0) ImGui.SameLine();
                        if(ImGui.ColorButton("##" + name, new Vector4(colour, 1), ImGuiColorEditFlags.NoTooltip, new Vector2(1.6f * em))) p.props.Scene!.SetColour(prop.Id, RpLinear(colour));
                        if(ImGui.IsItemHovered()) PluginTip.Text(name);
                    }
                    RpKeptMix? gone = null;
                    foreach(var kept in p.mainConfig.RpMixes) {
                        ImGui.PushID(kept.Name);
                        ImGui.ColorButton("##of", new Vector4(kept.Colour, 1), ImGuiColorEditFlags.NoTooltip, new Vector2(1.2f * em));
                        ImGui.SameLine();
                        if(ImGui.Selectable(kept.Name)) { p.props.Scene!.SetColour(prop.Id, RpLinear(kept.Colour)); p.props.Scene.SetStrength(prop.Id, kept.Strength, kept.Wakes); }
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
                        if(p.mainConfig.RpMixes.Count < 40) p.mainConfig.RpMixes.Add(new RpKeptMix { Name = mixName.Trim(), Colour = shown, Strength = prop.Strength, Wakes = prop.Wakes });
                        p.Save();
                        ImGui.CloseCurrentPopup();
                    }
                    PluginTip.EndPopup();
                }
            }

            // A bag: where it is, its four colours.
            void Bag(RpItem held) {
                var prop = held.P;
                Gap();
                var wrist = RpOnWrist(prop);
                if(prop.Worn == 0) for(var i = 0; i < PropScene.BagPoses(prop.Rig); i++) {
                    var (name, icon, tip) = i switch {
                        0 => ("In the hand", FontAwesomeIcon.HandHolding, wrist ? "Held flat along your fingers." : "Down at your side."),
                        1 => wrist ? ("On the wrist", FontAwesomeIcon.ShoppingBag, "By its loop, your hand free to look at.") : ("Bend of the arm", FontAwesomeIcon.ShoppingBag, "Your forearm up, the bag swinging from it."),
                        2 => ("Over the shoulder", FontAwesomeIcon.LevelUpAlt, "Your hand up at your shoulder, the bag down your back."),
                        _ => ("Hand on the strap", FontAwesomeIcon.GripLines, "On your shoulder, your hand on its strap. \"On shoulder\" leaves your hands free."),
                    };
                    if(i % 2 == 1) ImGui.SameLine();
                    if(Look.PanelChoice(name, half, prop.Pose == i, icon)) p.propDoings.RpPoseSet(prop, i);
                    Look.PanelOutline(prop.Pose == i);
                    if(ImGui.IsItemHovered()) PluginTip.Text(tip);
                }
                Dyes(held, RpDyeNames, RpDyeSets);
            }

            // A dumbbell, a fan, a towel, a book, bubbles: how it's held, its four colours.
            void Gym(RpItem held) {
                var prop = held.P;
                var (poses, tips, dyes, sets) = RpShelfWords(prop.Type) ?? RpPlayWords(prop.Type) ?? RpGymWords(prop.Rig.Kind);
                Gap();
                if(prop.Worn == 0) for(var i = 0; i < poses.Length; i++) {
                    if(i > 0) ImGui.SameLine();
                    if(Look.PanelChoice(poses[i], (width - (poses.Length - 1) * gap) / poses.Length, prop.Pose == i)) p.propDoings.RpPoseSet(prop, i);
                    Look.PanelOutline(prop.Pose == i);
                    if(ImGui.IsItemHovered()) PluginTip.Text(tips[i]);
                }
                Dyes(held, dyes, sets);
            }

            // (where in the lips: its left the left of them)
            void InLips(Prop prop) {
                var aside = -prop.Lips * 100;
                var set = false;
                var said = MathF.Abs(aside) < .5f ? "0" : FormattableString.Invariant($"{MathF.Abs(aside):0} {(aside < 0 ? "left" : "right")}");
                if(PanelSlider("In the lips", ref aside, -100, 100, 0, said, "Where it sits in your lips: 0 is the middle, then as far to your left or right as you like.", width, ref set)) {
                    if(MathF.Abs(aside) < 3) aside = 0;
                    p.props.Scene!.SetLips(prop.Owner, prop.Id, -aside / 100);
                    if(prop.Rig.Kind == "sweet") p.config.RpLollyAt = prop.Lips; else p.config.RpLipAt = prop.Lips;
                }
                if(set) p.Save();
            }

            // A pistol: how it's held, its four colours.
            void Pistol(RpItem held) {
                var prop = held.P;
                Gap();
                for(var i = 0; i < RpPistolPoses.Length; i++) {
                    if(i % 2 == 1) ImGui.SameLine();
                    if(Look.PanelChoice(RpPistolPoses[i], half, prop.Pose == i)) p.propDoings.RpPoseSet(prop, i);
                    Look.PanelOutline(prop.Pose == i);
                    if(ImGui.IsItemHovered()) PluginTip.Text(RpPistolPoseTips[i]);
                }
                Dyes(held, RpPistolDyes, RpPistolSets);
            }

            void Dyes(RpItem held, string[] names, (string Name, string Dyes)[] sets) {
                var prop = held.P;
                Gap();
                PanelLabel("Colours");
                var dyes = RpDyesOf(held);
                for(var zone = 0; zone < names.Length; zone++) {   // (as many as it has: the rest of the four go unused)
                    if(zone > 0) ImGui.SameLine();
                    var shown = RpDyeAt(dyes, zone);
                    ImGui.SetNextItemWidth(ImGui.GetFrameHeight());
                    if(ImGui.ColorEdit3("##rpdye" + zone, ref shown, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel)) RpDye(p.config, held, RpDyeWith(dyes, zone, shown));
                    if(ImGui.IsItemDeactivatedAfterEdit()) p.Save();
                    if(ImGui.IsItemHovered()) PluginTip.Text(names[zone]);
                }
                ImGui.SameLine();
                if(Look.ToolButton("Ready ones", FontAwesomeIcon.Palette, width - (ImGui.GetCursorPosX() - ImGui.GetStyle().WindowPadding.X), Look.PanelAccent, hint: "Colours that go together, and how it comes.")) ImGui.OpenPopup("##rpdyes");
                Look.PanelOutline(false);
                if(!PluginTip.BeginPopup("##rpdyes")) return;
                bool Set(string name, string of) {
                    ImGui.PushID(name);
                    for(var zone = 0; zone < names.Length; zone++) {
                        ImGui.ColorButton("##z" + zone, new Vector4(RpDyeAt(of, zone), 1), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop, new Vector2(1.1f * em));
                        ImGui.SameLine(0, zone < names.Length - 1 ? 1 : gap);
                    }
                    var picked = ImGui.Selectable(name, dyes == of);
                    ImGui.PopID();
                    return picked;
                }
                if(Set("As it comes", string.Concat(prop.Rig.Zones))) { RpDye(p.config, held, string.Concat(prop.Rig.Zones)); p.Save(); }
                foreach(var (name, of) in sets) if(Set(name, of)) { RpDye(p.config, held, of); p.Save(); }
                PluginTip.EndPopup();
            }

            // How it's gone to your head: by what you drink and smoke.
            void Feeling() {
                if(!Section("Drunk and high", FontAwesomeIcon.Dizzy, width, true)) return;
                ImGui.TextDisabled(p.tipsiness.Feels());
                if(Look.ToolButton("Sober up", FontAwesomeIcon.Tint, half, Look.PanelAccent, hint: "A bottle of water in your hand. A few mouthfuls and you're sober.")) SoberUp();
                Look.PanelOutline(false);
                ImGui.SameLine();
                if(Look.ToolButton("Effects", FontAwesomeIcon.SlidersH, half, Look.PanelAccent, hint: "What it does to you and your screen.")) ImGui.OpenPopup("##rpeffects");
                Look.PanelOutline(false);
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
                CaffeineSettings(p.mainConfig, wide, em, ref save);
                ImGui.BeginDisabled(p.mainConfig.RpScreenDrunk <= 0 && p.mainConfig.RpScreenHigh <= 0 && p.mainConfig.RpScreenCaffeine <= 0 && (!p.mainConfig.RpEarsOn || p.mainConfig.RpEars <= 0));
                save |= UiToggle("Less motion on screen", ref p.mainConfig.RpScreenCalm);
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered()) PluginTip.Text("Only the colours and the blur: nothing swims, doubles or trails. The sound doesn't waver either.");
                Gap();
                save |= UiToggle("Drunk sound", ref p.mainConfig.RpEarsOn);
                if(ImGui.IsItemHovered()) PluginTip.Text("Drunk or high, sounds go dull, waver and echo. Only you hear it.");
                ImGui.BeginDisabled(!p.mainConfig.RpEarsOn);
                var heard = p.mainConfig.RpEars * 100;
                if(PanelSlider("How strong", ref heard, 5, 100, 100, "%.0f%%", "How much of it you hear.", wide, ref save)) p.mainConfig.RpEars = heard / 100;
                var gameSound = RpGameSound.Available(() => Data.GameData.Repositories["ffxiv"].Version);
                ImGui.BeginDisabled(!gameSound);
                save |= UiToggle("Game sounds too", ref p.mainConfig.RpEarsAll);
                ImGui.EndDisabled();
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text(gameSound
                    ? "Music, steps, voices. Turn it off if the game ever crashes while you're drunk."
                    : "Game sounds aren't available for this version of the game yet.");
                Gap();
                save |= UiToggle("Pass out", ref p.mainConfig.RpPassOut);
                if(ImGui.IsItemHovered()) PluginTip.Text("Way too much, and you're out for a minute. Then a click on the bubble gets you up.");
                ImGui.BeginDisabled(!p.mainConfig.RpPassOut);
                var dark = p.mainConfig.RpScreenOut * 100;
                if(PanelSlider("Blackout", ref dark, 0, 100, 100, dark < .5f ? "off" : "%.0f%%", "How dark and blurry your screen gets.", wide, ref save)) p.mainConfig.RpScreenOut = dark / 100;
                ImGui.EndDisabled();
                Gap();
                save |= UiToggle("Sway and heavy eyes", ref p.mainConfig.RpTipsyBody);
                if(ImGui.IsItemHovered()) PluginTip.Text("Pairs see it too.");
                save |= UiToggle("Caffeine jitters", ref p.mainConfig.RpCaffeineBody);
                if(ImGui.IsItemHovered()) PluginTip.Text("Shaky hands, a knee that won't keep still. Pairs see it too.");
                ImGui.BeginDisabled(!p.mainConfig.RpTipsyBody);
                save |= UiToggle("Drunk walk", ref p.mainConfig.RpTipsyWalk);
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered()) PluginTip.Text("Only how you're drawn: you still go exactly where you steer.");
                Gap();
                save |= UiToggle("Pairs can take what I put down", ref p.mainConfig.RpShare);
                save |= UiToggle("Pairs can light and pour for me", ref p.mainConfig.RpLetIn);
                if(ImGui.IsItemHovered()) PluginTip.Text("A light for what you smoke, more in the glass you hold. They can also take what's in your hand without you holding it out.");
                save |= UiToggle("Catch balls thrown to me", ref p.mainConfig.RpCatch);
                save |= p.propOffers.RpFedChoice();
                if(save) p.Save();
                PluginTip.EndPopup();
            }

            // Water: into a hand that's free, to be drunk.
            void SoberUp() {
                if(p.props.All.FirstOrDefault(i => i.P.Owner == me.Address && !i.Going && i.P is { Type: "rp_water", Side: not null } && i.P.Ml > 1) is { } had) { hand = RpSide(had.P.Side!.Value); p.propDoings.Say("You have water already: drink it."); return; }
                var to = hand < 2 && p.propDoings.FreeHand(me.Address, hand) ? hand : p.propDoings.FreeHand(me.Address, 1) ? 1 : p.propDoings.FreeHand(me.Address, 0) ? 0 : -1;
                if(to < 0) { p.propDoings.Say("Your hands are full. Water needs one."); return; }
                if(p.propDoings.Equip(me.Address, to, "rp_water", 1) == null) return;
                hand = to; p.propDoings.Say("Drink it: a few mouthfuls sober you up.");
            }

            void Take(string type, float fill) {
                if(hand >= 2) hand = phoneHand >= 0 ? 1 - phoneHand : p.props.Has(me.Address, 1) == null ? 1 : 0;
                p.toybox.PutAway(hand);   // (one thing in a hand)
                if(type == "rp_cigarette" && fill > 0 && p.propDoings.RpTakeOne(me.Address, hand)) return;
                if(p.propPack.Rigs?.TryGetValue(type, out var stands) == true && PropScene.Fixture(stands.Kind)) { p.RpSetUp(type); return; }
                p.propDoings.Equip(me.Address, hand, type, fill);
            }

            // The button just drawn: at its right end, one of its own for puffing on by itself. True: the mouse is on that.
            bool Loop(RpItem held, bool pressed) {
                Vector2 low = ImGui.GetItemRectMin(), high = ImGui.GetItemRectMax();
                var tall = high.Y - low.Y;
                var from = new Vector2(high.X - tall, low.Y);
                var over = ImGui.IsItemHovered() && ImGui.IsMouseHoveringRect(from, high);
                var draw = ImGui.GetWindowDrawList();
                var auto = p.propDoings.Auto(held);
                if(over || auto) draw.AddRectFilled(from + new Vector2(2), high - new Vector2(2), ImGui.GetColorU32(auto ? Look.PanelAccent with { W = over ? .42f : .30f } : new Vector4(1, 1, 1, .12f)), tall * .18f);
                Look.IconText(draw, (from + high) / 2, FontAwesomeIcon.SyncAlt, auto ? new Vector4(1) : new Vector4(1, 1, 1, over ? .9f : .45f), .72f);
                if(!over) return false;
                if(pressed) { if(auto) p.propDoings.AutoSet(held, false); else p.propDoings.RpAutoStart(held); }
                PluginTip.Text(p.propDoings.Auto(held) ? "Auto puff is on. Click to stop it." : "Auto puff: by itself, now a few in a row, now none for a while.");
                return true;
            }

            void Actions(RpItem held) {
                var scene = p.props.Scene!;
                var prop = held.P;
                var third = (width - 2 * gap) / 3;
                var n = 0;
                void Next() { if(n++ % 3 != 0) ImGui.SameLine(); }
                // (a lighter: the one in your other hand or lips that it can light)
                var unlit = p.propDoings.RpLighterReady(held) ? p.propDoings.RpUnlit(me.Address) : null;
                if(p.propDoings.Drinks.RpMakingFor(prop.Id)) {
                    if(Look.ActionButton("##rpstop", FontAwesomeIcon.Stop, "Stop making it", new Vector2(width, ImGui.GetFrameHeight() * 1.14f), true, Look.Coral, Vector4.Lerp(Look.ActionBackground, Look.Coral, .3f))) p.propDoings.Drinks.RpMakingEnd();
                    if(ImGui.IsItemHovered()) PluginTip.Text("What's in the glass stays in it.");
                } else if(scene.Doing(prop.Id) is { } doing) {
                    var (name, icon, _) = RpUse(doing.Action);
                    if(unlit != null) {
                        if(Look.PanelChoice("Light " + RpName(unlit.P.Type).ToLowerInvariant(), half, true, FontAwesomeIcon.Smoking)) p.propDoings.RpDo(unlit, Use.LightUp, prop.Id);
                        Look.PanelOutline(true);
                        if(ImGui.IsItemHovered()) PluginTip.Text("With the flame that's burning.");
                        ImGui.SameLine();
                    }
                    if(Look.ActionButton("##rpstop", FontAwesomeIcon.Stop, "Stop", new Vector2(unlit != null ? half : width, ImGui.GetFrameHeight() * 1.14f), true, Look.Coral, Vector4.Lerp(Look.ActionBackground, Look.Coral, .42f)))
                        p.propDoings.RpStopIt(held);
                    if(ImGui.IsItemHovered()) PluginTip.Action(p.propDoings.Auto(held) ? "Stop, auto puff too" : "Stop: " + name);
                } else {
                    foreach(var use in PropScene.Actions(prop)) {
                        if(prop.Pack != null) continue;      // (about to be taken out of its pack)
                        if(use is Use.Interview or Use.Film or Use.Photo) continue;   // (someone else's face: not yet. The camera: only to be held)
                        if(prop.Rig.Kind == "drink" && use is Use.Stir or Use.Dress or Use.Sip) continue;   // (further down; a sip: a click on Drink)
                        Next();
                        var (name, icon, tip) = RpUse(use);
                        var next = use == Use.LightUp && held.Fresh;   // (just out of its pack: that's what's next)
                        var chosen = Look.PanelChoice(name, third, next, icon);
                        // (held down for as long as you want more: begun as it's pressed)
                        var holds = use is Use.Finish or Use.Pour;
                        var sip = use == Use.Finish && chosen;       // (let go of before it was held: just the one)
                        if(use == Use.Finish) chosen = ImGui.IsItemActive() && ImGui.IsMouseDown(ImGuiMouseButton.Left) && ImGui.GetIO().MouseDownDuration[0] > .25f;
                        else if(holds) chosen = ImGui.IsItemActivated();
                        if(sip && !chosen) p.propDoings.RpDo(held, Use.Sip);
                        var fast = holds && ImGui.GetIO().KeyShift;
                        var loop = use == Use.Puff && Loop(held, chosen);
                        // (held down: drawn on till it's let go of)
                        if(use == Use.Puff && !loop && ImGui.IsItemActive() && PropDoings.RpMouseDown && ImGui.GetIO().MouseDownDuration[0] > .25f) p.propDoings.RpPuffHeld(held, hand);
                        if(chosen && !loop) {
                            if(use == Use.Finish) p.propDoings.RpDo(held, use, fast: fast, hold: true);
                            else if(use != Use.Pour) hand = p.propDoings.RpUseIt(held, use, hand);
                            else {
                                var into = scene.PourTargets(me.Address, prop.Id).ToArray();
                                if(into.Length == 1) p.propDoings.RpDo(held, use, into[0].Id, fast: fast, hold: true);
                                else if(into.Length == 0) p.propDoings.Say(RpPutsDown ? "Hold an open glass with room in the other hand, or put one down in reach." : "Hold an open glass with room in your other hand.");
                                else ImGui.OpenPopup("##rpinto");
                            }
                        }
                        Look.PanelOutline(next);
                        if(ImGui.IsItemHovered() && !loop) PluginTip.Text(use == Use.Puff && prop.Rig.Kind == "smoke" && !prop.Lit ? "Lit first, if your other hand's free." : tip);
                    }
                    if(PluginTip.BeginPopup("##rpinto")) {
                        foreach(var glass in scene.PourTargets(me.Address, prop.Id).ToArray())
                            if(ImGui.Selectable($"{RpName(glass.Type)}, {glass.Fill * 100:0}% ({(glass.Side is { } at ? ToyHandNames[RpSide(at)].ToLowerInvariant() : "put down")})##{glass.Id}")) p.propDoings.RpDo(held, Use.Pour, glass.Id);
                        PluginTip.EndPopup();
                    }
                    if(RpPutsDown && prop.Rig.Kind is not ("rope" or "hose") && !prop.Mouth && prop.Worn == 0) {
                        Next();
                        if(Look.PanelChoice("Put down", third, p.RpIsPlacing(prop.Id), FontAwesomeIcon.ChevronCircleDown)) { p.RpTogglePlacing(prop.Id); p.propDoings.Say(string.Empty); }
                        Look.PanelOutline(p.RpIsPlacing(prop.Id));
                        if(ImGui.IsItemHovered()) PluginTip.Text("On a table, a counter or the ground near you.");
                    }
                    // (somebody near: for them)
                    foreach(var (forThem, says, sign, tap, held_) in p.propOffers.RpForThem(held)) {
                        Next();
                        var pressed = Look.PanelChoice(forThem, third, false, sign);
                        if(held_ != null ? ImGui.IsItemActivated() : pressed) (held_ ?? tap)!();
                        Look.PanelOutline(false);
                        if(ImGui.IsItemHovered()) PluginTip.Text(says);
                    }
                    if(prop.Rig.Kind == "smoke" && prop.Lit && !prop.Mouth) {
                        Next();
                        if(Look.PanelChoice("Rest it", third, false, FontAwesomeIcon.ChevronCircleDown)) p.propDoings.RpUseIt(held, Use.RestOn, hand);
                        Look.PanelOutline(false);
                        if(ImGui.IsItemHovered()) PluginTip.Text(RpUse(Use.RestOn).Tip);
                    }
                    if(p.propDoings.Auto(held)) {
                        Gap();
                        var often = p.config.RpPuffs * 100;
                        var done = false;
                        if(PanelSlider("How often", ref often, 40, 250, 100, "%.0f%%", "Auto puff. Real smokers are at about 50.", width, ref done)) p.config.RpPuffs = often / 100;
                        if(done) p.Save();
                        n = 0;
                    }
                    if(prop.Rig.Kind == "purse") Bag(held);
                    if(prop.Rig.Kind == "pistol") Pistol(held);
                    if(prop.Rig.Kind is "vape" or "bong" && prop.Rig.Zones.Length == 4) { var (parts, looks) = RpGlassWords(prop.Type); Dyes(held, parts, looks); }
                    if(PropScene.Gym(prop) || prop.Type == "rp_lolly") Gym(held);
                    if(prop.Rig.Kind == "sweet" && prop.Lipping) { Gap(); InLips(prop); }
                    if(PropScene.BurnsDown(prop) && !prop.Mouth) {
                        Next();
                        if(Look.PanelChoice("Toss there", third, p.rpAims == prop.Id, FontAwesomeIcon.Crosshairs)) p.RpAimToss(held);
                        Look.PanelOutline(p.rpAims == prop.Id);
                        if(ImGui.IsItemHovered()) PluginTip.Text("Pick where with the mouse.");
                    }
                    // (a glass: how it's held)
                    if(prop.Rig.Kind == "drink" && TopHold.Of(prop.Type, prop.Rig) != null) {
                        Gap();
                        var each = (width - 2 * gap) / 3;
                        ImGui.BeginDisabled(prop.ByStraw);
                        for(var i = 0; i < 3; i++) {
                            if(i > 0) ImGui.SameLine();
                            if(Look.PanelChoice(RpTopNames_[i], each, prop.Pose == i)) p.propDoings.RpPoseSet(prop, i);
                            Look.PanelOutline(prop.Pose == i);
                            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text(prop.ByStraw ? "Not with a straw in it." : RpTopTips[i]);
                        }
                        ImGui.EndDisabled();
                    }
                    if(prop.Rig.Kind == "smoke") {
                        if(prop.Lit) {
                            Next();
                            if(Look.PanelChoice("Put out", third, false, FontAwesomeIcon.FireExtinguisher)) scene.SetLit(me.Address, prop.Id, false);
                            Look.PanelOutline(false);
                        }
                        Gap();
                        if(!prop.Mouth) {
                            // (how it's held)
                            var each = (width - (RpPoseOrder.Length - 1) * gap) / RpPoseOrder.Length;
                            foreach(var i in RpPoseOrder) {
                                if(i > 0) ImGui.SameLine();
                                if(Look.PanelChoice(RpPoseNames[i], each, prop.Pose == i)) p.propDoings.RpPoseSet(prop, i);
                                Look.PanelOutline(prop.Pose == i);
                                if(ImGui.IsItemHovered()) PluginTip.Text(RpPoseTips[i]);
                            }
                        }
                        InLips(prop);
                        if(PropScene.BurnsDown(prop)) p.RpBurnSettings(width, gap);
                    }
                    if(unlit != null) {
                        Next();
                        if(Look.PanelChoice("Light " + RpName(unlit.P.Type).ToLowerInvariant(), third * 1.5f, false, FontAwesomeIcon.Smoking)) p.propDoings.RpDo(unlit, Use.LightUp, prop.Id);
                        Look.PanelOutline(false);
                    }
                    // (what it can have in it and on it: ice, a straw, all of it)
                    if(GlassTops.Can(prop.Rig) != 0) {
                        Next();
                        var any = RpTopsOn(prop) != 0;
                        if(Look.PanelChoice("Toppings", third, any, FontAwesomeIcon.Lemon)) ImGui.OpenPopup("##rptops");
                        Look.PanelOutline(any);
                        if(ImGui.IsItemHovered()) PluginTip.Text("Ice, a straw, cream, a slice: your other hand puts it on.");
                        if(PluginTip.BeginPopup("##rptops")) { p.RpDrawTops(held); PluginTip.EndPopup(); }
                    }
                    // (nothing's poured into a bottle)
                    if(PropScene.PoursOut(prop.Rig) && !prop.Rig.Can && prop.Fill < .98f) {
                        Next();
                        if(Look.PanelChoice("Fill up", third, false, FontAwesomeIcon.Fill)) scene.Stock(me.Address, prop.Id, prop.Capacity, prop.Liquid);
                        Look.PanelOutline(false);
                    }
                    if(prop.Rig.Kind == "drink" && prop.Rig.Cap.Length == 0 && prop.Rig.Spout.Length == 0 && !prop.Rig.Can) {
                        Next();
                        if(Look.PanelChoice("Add", third, false, FontAwesomeIcon.EyeDropper)) ImGui.OpenPopup("##rpadd");
                        Look.PanelOutline(false);
                        if(ImGui.IsItemHovered()) PluginTip.Text("Anything from the bar or the kitchen: your other hand pours it in. The longer you hold one down, the more.");
                        if(PluginTip.BeginPopup("##rpadd")) { if(p.RpDrawAdd(em, out var slowly) is { } thing) p.propDoings.Drinks.RpAdd(held, thing, slowly); PluginTip.EndPopup(); }
                        if(prop.Fill > 0) {
                            Next();
                            if(Look.PanelChoice("Stir", third, false, FontAwesomeIcon.UtensilSpoon)) p.propDoings.RpStir(held);
                            Look.PanelOutline(false);
                        }
                    }
                    if(prop.Type == "rp_highball") {
                        Next();
                        if(Look.PanelChoice("Fizzy", third, prop.Fizzy, FontAwesomeIcon.Soap)) scene.SetFizz(me.Address, prop.Id, !prop.Fizzy);
                        Look.PanelOutline(prop.Fizzy);
                        if(ImGui.IsItemHovered()) PluginTip.Text("Bubbles in it.");
                    }
                }
                if(p.RpTumbles(prop)) p.RpBreakSettings(width, prop.Rig.Bits.Length > 0);
                if(prop.Capacity <= 0) return;
                if(prop.Rig.Kind == "drink") {
                    // (what it is, apart from what's done with it)
                    Gap();
                    if(!prop.Rig.Can) Colours(prop);
                    // (how much, how strong: by what's poured into it)
                    ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
                    ImGui.TextUnformatted(prop.Fill <= .001f ? "Empty" : prop.Strength < .005f ? FormattableString.Invariant($"{prop.Fill * 100:0}% full, no alcohol") : FormattableString.Invariant($"{prop.Fill * 100:0}% full, {RpStrength.Name(prop.Strength).ToLowerInvariant()}, {prop.Strength * 100:0.#}% alcohol") + (prop.Wakes * prop.Ml < 1 ? string.Empty : FormattableString.Invariant($", {prop.Wakes * prop.Ml:0} mg caffeine")));
                    ImGui.PopStyleColor();
                }
            }
        }
    }

    // ---- the hands' handles, and a glass being put down (while the window's open)

    private bool rpEditDirty;

    private void SetRpEdit(RpItem item, int side, SignEditData edit) {
        if(SignEditClamp(edit) is not { } e) return;
        (config.RpEdits ??= new())[$"{RpHoldType(item.P)}:{side}"] = SignEditKept(e);
        rpEditDirty = true;
    }

    private void DrawRpHandles() {
        RpShoutsDrawn();
        propBench.RpCountDrawn();
        if(RpTossAims() || RpThrowAims() || propOffers.RpTheirsHover(RpPlacing || rpSliding != 0, grabbing.GrabPressed, rpWindow is { IsOpen: true })) RpPlacedNone(); else RpPlacedHover();
        if(rpEditDirty && mouseOwner.Dragging is not (MouseOwner.Kind.PropHand or MouseOwner.Kind.Elbow)) { rpEditDirty = false; Save(); }
        // (being put down: from the bubble too, the window shut)
        if(rpPlacing != 0 && !GameGui.GameUiHidden && SelfActor() is { } placer) { mouseOwner.End(MouseOwner.Kind.PropHand); RpPlaceClick(placer.Address); return; }
        if(rpPlacing == 0 && rpSliding == 0 && Environment.TickCount64 - leanView.LastLook > 200) surfaceLook.Drop();
        if(rpWindow is not { IsOpen: true } || GameGui.GameUiHidden || SelfActor() is not { } me || !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) {
            mouseOwner.End(MouseOwner.Kind.PropHand);
            rpPlacing = 0;
            if(rpPlacedOn == 0 && rpSliding == 0 && Environment.TickCount64 - rpGrabPlaceAt > 120) DropRpGhost();
            return;
        }
        if(overlay.Has(OverlayLayer.Prop) && rpPlacedOn == 0 && rpSliding == 0 && Environment.TickCount64 - rpGrabPlaceAt > 120) DropRpGhost();
        var anyHeld = false;
        for(var side = 0; side < 2; side++) {
            var handle = new MouseOwner.Handle(MouseOwner.Kind.PropHand, me.Address, side);
            if(props.Has(me.Address, side) is not { } item || propHands.RpArmOf(me.Address, side) is not { } arm || renderFrame - arm.Joints.Frame > 3 || !mouseOwner.Allows(handle, item.P.Busy)) continue;
            var world = rootAt + Vector3.Transform(arm.GizmoAt * rootScale, rootTurn);
            if(PoseHandle(handle, world, out var move, out var turn, out var held)) {
                var frame = Quaternion.Normalize(rootTurn * arm.Heading);
                var edit = propHands.RpEditOf(item);
                SetRpEdit(item, side, edit with {
                    Move = edit.Move + Vector3.Transform(move, Quaternion.Inverse(frame)) / rootScale / MathF.Max(arm.Length, .01f),
                    Turn = Quaternion.Normalize(Quaternion.Inverse(frame) * turn * frame * edit.Turn),
                });
            }
            anyHeld |= held;
        }
        if(!anyHeld) mouseOwner.End(MouseOwner.Kind.PropHand);
        for(var side = 0; side < 2; side++)
            if(props.Held(me.Address, side) is { } item && propHands.RpArmOf(me.Address, side) is { } arm) {
                var edit = propHands.RpEditOf(item);
                if(grabbing.ElbowHandle("prop", me.Address, side, arm.Joints, edit.Swing, false, out var swing)) SetRpEdit(item, side, edit with { Swing = swing });
            }
    }

    /// <summary>A hand's handle - the hand itself lit, or a circle: dragged, turned, pushed away with the wheel. True: moved -
    /// how far and how it's turned (the world's).</summary>
    private bool PoseHandle(MouseOwner.Handle handle, Vector3 world, out Vector3 move, out Quaternion turn, out bool held) {
        (move, turn, held) = (Vector3.Zero, Quaternion.Identity, false);
        if(!GameGui.WorldToScreen(world, out var screen)) return false;
        var who = handle.Who;
        var side = handle.Side;
        var mine = mouseOwner.Owns(handle);
        var io = ImGui.GetIO();
        var scale = UiScale;
        var radius = 22 * scale;
        var off = Vector2.Distance(io.MousePos, screen) - radius;
        var own = handleGhost.HandleReady(who, side, PosePart.Hand) && handleGhost.MouseOffHand(who, side, io.MousePos, out off);
        var circle = !own || !handleGhost.HandleSeen(who, side, PosePart.Hand);
        var over = off <= 3 * scale;
        if(!mine && (off > 50 * scale || mouseOwner.BlocksGrab)) return false;
        if(own) {
            handleGhost.LightHandle(who, side, PosePart.Hand, off, over, mine);
            if(!mine && !over && !circle) return false;
        }
        ImGui.SetNextWindowPos((own && (mine || over) ? io.MousePos : screen) - new Vector2(radius), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        bool hovered = false, changed = false;
        if(ImGui.Begin($"##prophand{side}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            hovered = ImGui.IsItemHovered();
            if(ImGui.IsItemActivated() && mouseOwner.TryTake(handle, right: !ImGui.IsMouseClicked(ImGuiMouseButton.Left))) mine = true;
            held = ImGui.IsItemActive() && mine;
            if(hovered || held) {
                mouseOwner.BlockGrab();
                PluginTip.Show("Hand", null, ("Move", "LMB + drag"), ("Rotate", "RMB + drag"), ("Roll", "Shift + RMB"), ("Closer or further", "Wheel"));
            }
            if(held && io.MouseDelta != Vector2.Zero) {
                if(!mouseOwner.Right) changed = handleScreen.ScreenMove(world, io.MouseDelta, out move);
                else if(handleScreen.ScreenWays(world, out var right, out var down)) {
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
