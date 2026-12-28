using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.BoardTables;
using CardOwe = GrabbySlappy.Plugin.CardOwe;

using static GrabbySlappy.PoolTables;

using static GrabbySlappy.Races;

namespace GrabbySlappy;

// The games' menus: windows as Signs, Props and Faces are. Opening a table, sitting down at one, what a board's set up for, who owes whom, the race before it starts and how it came out. Each is there for as long as there's something to say
// in it. (The in-game HUDs share GamePanels)
internal sealed partial class GameHub {
    private CardMenuWindow cardMenu = null!; private BoardMenuWindow boardMenu = null!; private OwedWindow owedMenu = null!; private RaceMenuWindow raceMenu = null!; private FireMenuWindow fireMenu = null!;
    /// <summary>The window it's all started from.</summary>
    internal ZoomWindow Window => gamesWindow;
    internal void AddWindows(Dalamud.Interface.Windowing.WindowSystem windows) {
        foreach(var w in new FitWindow[] { gamesWindow = new GamesWindow(this), cardMenu = new CardMenuWindow(this), boardMenu = new BoardMenuWindow(this), owedMenu = new OwedWindow(this), raceMenu = new RaceMenuWindow(this), fireMenu = new FireMenuWindow(this) }) windows.AddWindow(w);
    }
    /// <summary>(The UI, every frame, before the windows) there while they're needed, gone when not.</summary>
    private void GameMenusStep() {
        var on = config.Enabled && !phone.IsOut; Up(cardMenu, Cards.cardAsks.Length > 0, () => Cards.cardAsks = string.Empty); Up(boardMenu, Boards.boardAsks.Length > 0, () => Boards.boardAsks = string.Empty); Up(owedMenu, Cards.cardOwesOpen && (config.RpCardOwed?.Count ?? 0) > 0, () => Cards.cardOwesOpen = false); Up(raceMenu, RaceMenuLive() != null, () => { }); Up(fireMenu, Fire.fireAsks != 0, () => Fire.fireAsks = 0);
        // (was up, and isn't any more: they've closed it themselves)
        void Up(FitWindow w, bool wants, Action shut) { wants &= on; if(w.Was && !w.IsOpen && wants) { shut(); wants = false; } w.IsOpen = w.Was = wants; }
    }
    /// <summary>The race whose menu's up: you're in a kart, and it hasn't started or it's over.</summary>
    private RaceLive? RaceMenuLive() => Races.RaceYours(out _, out var kart) is { } live && kart >= 0 && live.World.Told.Phase is RacePhase.Waits or RacePhase.Over && !Races.RacePodiumShown(live) ? live : null;

    /// <summary>As wide as the other windows, as high as what's in it.</summary>
    internal abstract class FitWindow : CharacterListWindow {
        internal bool Was; private float tall; protected FitWindow(string name) : base(name) => SizeCondition = ImGuiCond.Always;
        /// <summary>Where it is the first time, and which point of it's there (0 to 1).</summary>
        protected virtual (Vector2 At, Vector2 Pivot) First { get { var view = ImGui.GetMainViewport(); return (view.Pos + view.Size / 2, new(.5f)); } }
        public override void PreDraw() { base.PreDraw(); var (at, pivot) = First; ImGui.SetNextWindowPos(at, ImGuiCond.FirstUseEver, pivot); if(tall <= 0) return; var width = WindowWidth(); var most = MathF.Min(tall, ImGui.GetMainViewport().WorkSize.Y); ImGui.SetNextWindowSizeConstraints(new Vector2(width, most), new Vector2(width, most)); Size = null; Flags = tall > most + 1 ? Flags & ~(ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) : Flags | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse; }
        protected sealed override void DrawBody() { Body(ImGui.GetContentRegionAvail().X); tall = MathF.Ceiling(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + ImGui.GetStyle().WindowPadding.Y); }
        protected abstract void Body(float width);

        protected static float Em => ImGui.GetFontSize(); protected static float Gap => ImGui.GetStyle().ItemSpacing.X;
        /// <summary>One of a few, side by side.</summary>
        protected static int Picks(string id, string[] names, int now, float width) { ImGui.PushID(id); var one = (width - (names.Length - 1) * Gap) / names.Length; for(var i = 0; i < names.Length; i++) { if(i > 0) ImGui.SameLine(); if(Look.PanelChoice(names[i], one, i == now)) now = i; Look.PanelOutline(i == now); } ImGui.PopID(); return now; }
        /// <summary>What a row's for, at its left. The rest of it: that wide.</summary>
        protected static float Label(string says, float width) { var wide = 7.2f * Em; ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(says); ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + wide); return width - wide; }
        protected static void Note(string says) { ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled)); ImGui.TextWrapped(says); ImGui.PopStyleColor(); }
        protected static void Bad(string says) { ImGui.PushStyleColor(ImGuiCol.Text, Look.Coral); ImGui.TextWrapped(says); ImGui.PopStyleColor(); }
        protected static bool Button(string label, FontAwesomeIcon icon, float width, Vector4 ink, bool can = true, string? hint = null) { ImGui.BeginDisabled(!can); var hit = Look.ToolButton(label, icon, width, ink, hint: hint); ImGui.EndDisabled(); Look.PanelOutline(false); return hit; }

        private string typingId = string.Empty, typed = string.Empty;
        /// <summary>So much gil: typed ("5m", "250k", "1,000,000"), or pulled along its line, bigger steps further up. none: what nothing means, if it may be nothing.</summary>
        protected long Gil(string id, string label, long value, long least, long most, long step, float width, string none = "") {
            least = Math.Max(1, least); most = Math.Max(least, most); ImGui.PushID(id); ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(label); var box = 10.5f * Em; ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + width - box); ImGui.SetNextItemWidth(box);
            var text = typingId == id ? typed : value <= 0 && none.Length > 0 ? none : CardRules.Full(value); if(ImGui.InputText("##typed", ref text, 24)) typed = text; if(ImGui.IsItemActive()) { if(typingId != id) (typingId, typed) = (id, text); } else if(typingId == id) { typingId = string.Empty; if(CardRules.Read(typed) is { } v) value = v <= 0 && none.Length > 0 ? 0 : Math.Clamp(v, least, most); }
            var span = Math.Log((double)most / least); var t = span < 1e-6 ? 1f : (float)Math.Clamp(Math.Log((double)Math.Max(value, least) / least) / span, 0, 1); ImGui.SetNextItemWidth(width); if(ImGui.SliderFloat("##line", ref t, 0, 1, "", ImGuiSliderFlags.NoInput)) value = t >= .9995f ? most : t <= .0005f ? least : CardStep_((long)(least * Math.Exp(span * t)), Math.Max(1, step), least, most); ImGui.PopID(); return value;
        }
    }

    // ---- a card table, a wheel: opened, sat down at

    internal sealed class CardMenuWindow : FitWindow {
        private readonly GameHub plugin; public CardMenuWindow(GameHub hub) : base("Table###GrabbySlappyTable") { plugin = hub; }
        protected override void Body(float width) { if(plugin.Cards.cardOpens) Opening(width); else Joining(width); }

        private void Opening(float width) {
            var p = plugin; var config = p.config; if(!p.Cards.cardLives.TryGetValue(p.Cards.cardAsks, out var live) || p.Cards.CardItem(p.Cards.cardAsks) is not { } item || live.Off > CardJoins + 1.5f) { p.Cards.cardAsks = string.Empty; return; } var jack = CardKindOf(item.P) == CardKind.Blackjack; var wheel = CardKindOf(item.P) == CardKind.Roulette; var gil = p.Cards.CardGil();
            Look.PanelHeading(wheel ? "Open a roulette table" : jack ? "Open a blackjack table" : "Open a poker table", FontAwesomeIcon.Coins, width);
            if(wheel) { var by = Picks("by", new[] { "Runs by itself", "You spin it" }, config.RpWheelHosted ? 1 : 0, width) == 1; if(by != config.RpWheelHosted) { config.RpWheelHosted = by; live.Scene.Stirs = true; p.Save(); } Note(by ? "You stand at the wheel. Up to five play against you." : "Up to five play. You're the bank all the same: it's your gil they play against."); }
            else if(!jack) { var by = Picks("by", new[] { "No dealer", "You deal" }, config.RpCardHosted ? 1 : 0, width) == 1; if(by != config.RpCardHosted) { config.RpCardHosted = by; live.Scene.Stirs = true; p.Save(); } Note(by ? "Five play. You deal, and don't see any cards either." : "Up to six play, you too if you like. It deals by itself."); }
            else {
                Note("You deal, up to five play against you."); var had = (config.RpJackSplit, config.RpJackCharlie); var rest_ = Label("Split", width); config.RpJackSplit = Picks("split", new[] { "Same value", "Pairs only", "Never" }, Math.Clamp(config.RpJackSplit, 0, 2), rest_); int[] cards = [0, 5, 6, 7]; rest_ = Label("Charlie", width); config.RpJackCharlie = cards[Picks("charlie", new[] { "Off", "5 cards", "6", "7" }, Math.Max(0, Array.IndexOf(cards, config.RpJackCharlie)), rest_)]; if(had != (config.RpJackSplit, config.RpJackCharlie)) p.Save();
                Note((config.RpJackSplit switch { 1 => "Only two of the same card may be split: king and king.", 2 => "Nobody splits.", _ => "Whatever's worth the same may be split: king and ten, too." }) + (config.RpJackCharlie > 0 ? $" {config.RpJackCharlie} cards without going over 21 win at once." : " However many cards, they still have to beat the dealer."));
            } ImGui.Spacing();
            long least = Gil("min", "To join, at least", config.RpCardMin, 1000, 500_000_000, 1000, width), most = Gil("most", "At most", config.RpCardMost, least, CardRules.MostGil, 1000, width, "any amount"), bank = config.RpCardBank; var made = CardGame.Make(CardKindOf(item.P), jack || (wheel ? config.RpWheelHosted : config.RpCardHosted), least, most, config.RpCardBig);
            if(made.Banked) { var need = CardBankLeast(made); bank = Gil("bank", wheel ? "What the bank has" : "What you play with", bank, need, Math.Max(need, gil), 1000, width, CardRules.Short(Math.Min(gil, CardBankUsual(made)))); }
            if(least != config.RpCardMin) config.RpCardBig = 0; if(most > 0 && most < least) most = least; if((least, most, bank) != (config.RpCardMin, config.RpCardMost, config.RpCardBank)) { (config.RpCardMin, config.RpCardMost, config.RpCardBank) = (least, most, bank); p.Save(); }
            var stakes = CardStakes(made); var small = made.Banked ? 0 : 3.4f * Em; ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(char.ToUpperInvariant(stakes[0]) + stakes[1..]); if(!made.Banked) { ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + width - 2 * small - Gap); if(Step("½", small, made.Big > 40, "Half the blinds")) config.RpCardBig = CardRules.Round(made.Big / 2.0); ImGui.SameLine(); if(Step("×2", small, made.Big * 2 <= made.Min / 4, "Twice the blinds")) config.RpCardBig = CardRules.Round(made.Big * 2.0); }
            ImGui.Spacing(); Look.ExpressionNotice(width, "Played on trust", made.Banked ? "What you lose, you pay; what they lose, they pay you. The plugin only counts, it never moves any gil." : "The plugin counts who owes whom. It never moves any gil."); if(made.Banked || config.RpCardHosted) Note("You have " + CardRules.Full(gil) + " on you.");
            if(Button("Open the table", FontAwesomeIcon.Check, width, Look.Teal)) { p.Cards.CardOpen(p.Cards.cardAsks); if(live.Keep is { Game.Closed: false }) p.Cards.cardAsks = string.Empty; }
            static bool Step(string says, float wide, bool can, string tip) { ImGui.BeginDisabled(!can); var hit = Look.ActionButton("##" + says, null, says, new Vector2(wide, ImGui.GetFrameHeight()), false, Look.PanelAccent, Look.PanelSelection); Look.PanelOutline(false); ImGui.EndDisabled(); if(ImGui.IsItemHovered()) PluginTip.Text(tip); return hit && can; }
        }

        private void Joining(float width) {
            var p = plugin; if(!p.Cards.cardLives.TryGetValue(p.Cards.cardAsks, out var live) || live.Game is not { Closed: false } g || live.Off > CardJoins + 1.5f || p.Cards.cardMine.Length > 0) { p.Cards.cardAsks = string.Empty; return; } var gil = p.Cards.CardGil(); var fit = CardTable.FitOf(SelfActor() is { } me ? p.Cards.CardBodyOf(me.Address) : CardTable.Body.Usual, g.Kind, false);
            Look.PanelHeading(g.Kind == CardKind.Roulette ? "Play roulette" : g.Kind == CardKind.Blackjack ? "Play blackjack" : "Play poker", FontAwesomeIcon.Coins, width);
            ImGui.TextWrapped($"{(g.Kind == CardKind.Roulette ? p.Cards.CardNamed(g.Host) + (g.Hosted ? " spins it" : "'s bank") : g.Hosted ? p.Cards.CardNamed(g.Host) + " deals" : "No dealer")}, {CardStakes(g)}, {g.Seats.Length - g.Room}/{g.Seats.Length} at it."); if(g.Kind == CardKind.Blackjack) Note(CardHouse(g) + "."); ImGui.Spacing();
            Look.ExpressionNotice(width, "This is played on trust", "Only play with people you trust, and pay what you owe. The plugin never moves any gil: at the end it tells you who owes whom, and you trade it yourselves."); Note("Everybody at the table sees how much gil you have on you."); ImGui.Spacing();
            long most = Math.Min(gil, g.Most > 0 ? g.Most : CardRules.MostGil); var can = most >= g.Min && fit.Sits; if(p.Cards.cardMoney <= 0) p.Cards.cardMoney = Math.Clamp(g.Min * (g.Most > 0 && g.Most < g.Min * 2 ? 1 : 2), g.Min, Math.Max(g.Min, most));
            if(!fit.Sits) Bad(CardTooBig(fit, false)); else if(!can) Bad($"You need at least {CardRules.Full(g.Min)} gil on you to join. You have {CardRules.Full(gil)}.");
            else { p.Cards.cardMoney = Math.Clamp(Gil("money", "You play with", p.Cards.cardMoney, g.Min, most, g.Small, width), g.Min, most); Note("At least " + CardRules.Short(g.Min) + (g.Most > 0 ? ", at most " + CardRules.Short(g.Most) : string.Empty) + ". You have " + CardRules.Short(gil) + "." + (fit.How == CardTable.How.Cushion ? " You're tall: you'll sit on the floor." : string.Empty)); }
            ImGui.Spacing(); var third = (width - Gap) * .36f; if(Button("Not now", FontAwesomeIcon.Times, third, Look.Coral)) p.Cards.cardAsks = string.Empty; ImGui.SameLine(); if(Button("I trust them, sit down", FontAwesomeIcon.Check, width - Gap - third, Look.Teal, can)) { var key = p.Cards.cardAsks; p.Cards.cardAsks = string.Empty; p.Cards.CardJoin(key, p.Cards.cardPlace, p.Cards.cardMoney); }
        }
    }

    // ---- a board: which game, by what rules, the clock, what for

    internal sealed class BoardMenuWindow : FitWindow {
        private readonly GameHub plugin; public BoardMenuWindow(GameHub hub) : base("Board###GrabbySlappyBoard") { plugin = hub; }
        private static readonly int[] Clocks = { 0, 3, 5, 10, 15, 30 }, Plus = { 0, 2, 5, 10 };
        protected override void Body(float width) {
            var p = plugin; var config = p.config; if(!p.Boards.boardLives.TryGetValue(p.Boards.boardAsks, out var live) || live.Keep is not { } keep || keep.Game.On || live.Off > BoardJoins * 3) { p.Boards.boardAsks = string.Empty; return; } var was = (config.RpBoardGame, config.RpBoardRules, config.RpBoardMinutes, config.RpBoardPlus, config.RpBoardStake, config.RpBoardMustTake);
            Look.PanelHeading("What's played", FontAwesomeIcon.Chess, width); config.RpBoardGame = Picks("game", new[] { "Chess", "Checkers" }, config.RpBoardGame == 1 ? 1 : 0, width);
            if(config.RpBoardGame == 1) { var now = config.RpBoardRules switch { 0 => 0, Checkers.Long => 1, _ => 2 }; var next = Picks("rules", new[] { "American", "Long kings", "Russian" }, now, width); if(next != now) config.RpBoardRules = next switch { 0 => 0, 1 => Checkers.Long, _ => Checkers.Long | Checkers.Back }; Note(next switch { 0 => "A king goes one square at a time, any way.", 1 => "A king goes as far as it likes.", _ => "Kings go as far as they like, men take backwards too." } + " " + (config.RpBoardMustTake ? "Whoever can take has to." : "Nobody has to take.")); var must = config.RpBoardMustTake; if(UiToggle("You have to take if you can", ref must)) config.RpBoardMustTake = must; }
            Look.PanelHeading("Clock", FontAwesomeIcon.Clock, width); config.RpBoardMinutes = Clocks[Picks("clock", new[] { "None", "3", "5", "10", "15", "30" }, Math.Max(0, Array.IndexOf(Clocks, config.RpBoardMinutes)), width)];
            if(config.RpBoardMinutes > 0) { var rest = Label("Every move adds", width); config.RpBoardPlus = Plus[Picks("plus", new[] { "0 s", "2 s", "5 s", "10 s" }, Math.Max(0, Array.IndexOf(Plus, config.RpBoardPlus)), rest)]; } else Note("Take your time.");
            Look.PanelHeading("What for", FontAwesomeIcon.Coins, width); config.RpBoardStake = Gil("stake", "Whoever loses pays", config.RpBoardStake, 1000, CardRules.MostGil, 1000, width, "nothing"); if(config.RpBoardStake > 0) { Look.ExpressionNotice(width, "Played on trust", "The plugin only writes down who owes whom. It never moves any gil, you trade it yourselves."); if(Button("Just for fun", FontAwesomeIcon.Smile, width, Look.PanelAccent)) config.RpBoardStake = 0; } else Note("Just for fun. Won, lost and drawn are counted for as long as you two sit there.");
            if(was != (config.RpBoardGame, config.RpBoardRules, config.RpBoardMinutes, config.RpBoardPlus, config.RpBoardStake, config.RpBoardMustTake)) { p.Boards.BoardSet(live); p.Save(); } ImGui.Spacing(); if(Button("Done", FontAwesomeIcon.Check, width, Look.Teal)) p.Boards.boardAsks = string.Empty;
        }
    }

    // ---- a rocket, a battery: what it does, in which colours, how high. Up as one's put out, and from its menu

    internal sealed class FireMenuWindow : FitWindow {
        private readonly GameHub plugin; public FireMenuWindow(GameHub hub) : base("Fireworks###GrabbySlappyFire") { plugin = hub; }
        protected override (Vector2 At, Vector2 Pivot) First { get { var view = GameRoom.Now; return (view.Pos + new Vector2(view.Size.X - 30 * UiScale, view.Size.Y * .4f), new(1, .5f)); } }
        private static readonly string[] Bursts = FireShow.Rockets.Select(FireShow.NameOf).ToArray();
        protected override void Body(float width) {
            var p = plugin; if(!p.its.Props.Find(p.Fire.fireAsks, out var item) || item.Going || p.its.Props.Scene is not { } scene || SelfActor() is not { } me || item.P.Rig.Kind != "firework" || !p.Fire.FireMine(item)) { p.Fire.fireAsks = 0; return; }
            var prop = item.P; var rocket = prop.Rig.Fires == "rocket"; var over = scene.FireOver(prop); var goes = prop.Lit && !over; var fire = prop.Fire; Look.PanelHeading(rocket ? "Your rocket" : "Your battery", FontAwesomeIcon.Star, width);
            ImGui.BeginDisabled(goes);
            if(rocket) { var now = Array.IndexOf(FireShow.Rockets, (FireStyle)fire.Style); var next = Grid("burst", Bursts, now, width, 3); if(next != now) p.Fire.FireSaid(item, fire with { Style = (int)FireShow.Rockets[next] }); }
            else { var next = Grid("show", FireShow.Shows, fire.Style, width, 3); if(next != fire.Style) p.Fire.FireSaid(item, fire with { Style = next }); }
            ImGui.Spacing(); fire = prop.Fire; if(Sparks("one", "Sparks", "Any", fire.A, width) is var a && a != fire.A) p.Fire.FireSaid(item, fire with { A = a, B = a < 0 ? -1 : fire.B }); fire = prop.Fire; if(fire.A >= 0 && Sparks("two", "And then", "Same", fire.B, width) is var b && b != fire.B) p.Fire.FireSaid(item, fire with { B = b });
            var rest = Label("Height", width); var high = prop.Fire.High; ImGui.SetNextItemWidth(rest); if(ImGui.SliderInt("##high", ref high, FireSet.Lowest, FireSet.Highest, "%d m")) scene.SetFire(prop.Id, prop.Fire with { High = Math.Clamp(high, FireSet.Lowest, FireSet.Highest) }); if(ImGui.IsItemDeactivatedAfterEdit()) p.Fire.FireSaid(item, prop.Fire);
            Percent("Size", prop.Fire.Wide, (f, v) => f with { Wide = v }); if(!rocket) { Percent("Speed", prop.Fire.Pace, (f, v) => f with { Pace = v }); rest = Label("Shots", width); var once = FireShow.Of("cake", prop.Fire.Style, null, null, prop.Fire.High, 1).Shots.Length; var many = Picks("shots", Enumerable.Range(1, FireSet.MostRounds).Select(i => (once * i).ToString()).ToArray(), prop.Fire.Rounds - 1, rest) + 1; if(many != prop.Fire.Rounds) p.Fire.FireSaid(item, prop.Fire with { Rounds = many }); }
            void Percent(string says, int now, Func<FireSet, int, FireSet> set) { var room = Label(says, width); var v = now; ImGui.SetNextItemWidth(room); if(ImGui.SliderInt("##" + says, ref v, FireSet.Least, FireSet.Most, "%d%%")) scene.SetFire(prop.Id, set(prop.Fire, Math.Clamp(v, FireSet.Least, FireSet.Most))); if(ImGui.IsItemDeactivatedAfterEdit()) p.Fire.FireSaid(item, prop.Fire); }
            if(Fireworks.FirePapers(prop) is { Length: > 0 } sets) { rest = Label("Paper", width); ImGui.SetNextItemWidth(rest); if(ImGui.BeginCombo("##paper", sets.FirstOrDefault(s => s.Dyes == item.Dyes).Name ?? "As it comes")) { foreach(var (name, dyes) in sets) if(ImGui.Selectable(name, dyes == item.Dyes)) p.Fire.FirePaper(item, dyes); ImGui.EndCombo(); } }
            ImGui.EndDisabled(); ImGui.Spacing(); var half = (width - Gap) / 2;
            if(goes) Note("Going off..."); else if(over) { if(Button("Light it again", FontAwesomeIcon.Fire, half, Look.Teal, hint: "There's a new one in it then.")) p.Fire.FireLight(item, p.its.Doings.RpHandFor(me.Address, prop.Grip.At)); ImGui.SameLine(); if(Button("Put a new one in", FontAwesomeIcon.Redo, half, Look.PanelAccent)) p.Fire.FireAgain(item); Note("Empty: it's gone in a few seconds, unless it's lit again."); }
            else { if(Button("Light it", FontAwesomeIcon.Fire, half, Look.Teal, hint: "By hand, with a lighter. Stand close to it.")) p.Fire.FireLight(item, p.its.Doings.RpHandFor(me.Address, prop.Grip.At)); ImGui.SameLine(); if(Button("Set it off", FontAwesomeIcon.Magic, half, Look.PanelAccent, hint: "From where you are.") && p.Fire.FireFits(item)) scene.SetLit(me.Address, prop.Id, true); }
            Note("Shift + drag moves it. The next one comes set like this.");
        }
        /// <summary>One of a few, so many to a row.</summary>
        private static int Grid(string id, string[] names, int now, float width, int row) { ImGui.PushID(id); var one = (width - (row - 1) * Gap) / row; for(var i = 0; i < names.Length; i++) { if(i % row > 0) ImGui.SameLine(); if(Look.PanelChoice(names[i], one, i == now)) now = i; Look.PanelOutline(i == now); } ImGui.PopID(); return now; }
        /// <summary>Which colour: a dot each, and none of them.</summary>
        private static int Sparks(string id, string says, string none, int now, float width) {
            ImGui.PushID(id); var rest = Label(says, width); var from = ImGui.GetCursorPosX(); var wide = 3.6f * Em; if(Look.PanelChoice(none, wide, now < 0)) now = -1; Look.PanelOutline(now < 0); var high = ImGui.GetFrameHeight(); var x = wide + Gap;
            for(var i = 0; i < FireShow.Hues.Length; i++) {
                if(x + high <= rest + .5f) { ImGui.SameLine(from + x); x += high + Gap * .6f; } else { ImGui.SetCursorPosX(from); x = high + Gap * .6f; } var (name, at) = FireShow.Hues[i];
                if(ImGui.ColorButton("##hue" + i, new Vector4(at, 1), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoAlpha | ImGuiColorEditFlags.NoDragDrop, new Vector2(high))) now = i; if(now == i) ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin() - Vector2.One, ImGui.GetItemRectMax() + Vector2.One, 0xFFFFFFFFu, 3 * UiScale, ImDrawFlags.None, 1.8f * UiScale); if(ImGui.IsItemHovered()) PluginTip.Text(name);
            }
            ImGui.PopID(); return now;
        }
    }

    // ---- who owes whom

    internal sealed class OwedWindow : FitWindow {
        private readonly GameHub plugin; public OwedWindow(GameHub hub) : base("Settle up###GrabbySlappyOwed") { plugin = hub; }
        protected override (Vector2 At, Vector2 Pivot) First { get { var view = GameRoom.Now; return (view.Pos + new Vector2(view.Size.X - 30 * UiScale, view.Size.Y * .4f), new(1, .5f)); } }
        protected override void Body(float width) {
            var p = plugin; var owed = p.config.RpCardOwed; if(owed == null || owed.Count == 0) { ImGui.TextDisabled("Nobody owes anybody."); return; } var n = 0;
            foreach(var o in owed.ToArray()) {
                ImGui.PushID(n++); if(n > 1) ImGui.Separator(); var much = CardRules.Full(o.Much); ImGui.TextUnformatted(o.Mine ? "You owe " + o.Name : o.Name + " owes you"); ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + width - ImGui.CalcTextSize(much).X); ImGui.TextColored(o.Mine ? Look.Amber : Look.Teal, much);
                var moved = o.Mine ? Math.Clamp(o.GilThen - p.Cards.CardGil(), 0, o.Much) : Math.Clamp(p.Cards.CardGil() - o.GilThen, 0, o.Much); var trades = (o.Much + 999_999) / 1_000_000; Note(o.Sent && !o.Mine ? "They say it's paid." : o.Sent ? "Waiting for them to say they've got it." : moved > 0 && moved < o.Much && owed.Count == 1 ? $"{(o.Mine ? "Gone from you" : "Come to you")} since: {CardRules.Short(moved)}." : o.Theirs ? "As their plugin has it, from while you were gone." : trades > 1 ? $"{trades} trades of a million." : "One trade.");
                if(o.Mine && o.Sent) { if(Button("Forget it", FontAwesomeIcon.Trash, width, Look.Coral)) { owed.Remove(o); p.Save(); } } else { var half = (width - Gap) / 2; if(!(o.Mine && o.Sent)) { var here = p.Cards.CardHere(o) != 0; if(Button("Send a trade", FontAwesomeIcon.HandHoldingUsd, half, Look.Amber, here) && p.Cards.CardTrade(o) is { } why) p.Cards.CardWarns(why); if(!here && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("They aren't here."); ImGui.SameLine(); } if(Button(o.Mine ? "I've paid" : "I've got it", FontAwesomeIcon.Check, half, Look.Teal)) p.Cards.CardSettled(o); } ImGui.PopID();
            }
            ImGui.Separator(); Note("Trades hold a million each. For more, use your free company's chest or sell each other something.");
        }
    }

    // ---- a race: before it, and after

    internal sealed class RaceMenuWindow : FitWindow {
        private readonly GameHub plugin; public RaceMenuWindow(GameHub hub) : base("Race###GrabbySlappyRace") { plugin = hub; ShowCloseButton = false; RespectCloseHotkey = false; }
        protected override (Vector2 At, Vector2 Pivot) First { get { var view = ImGui.GetMainViewport(); var (at, size) = GameArea(view.Pos, view.Size); return (at + new Vector2(size.X - 30 * UiScale, size.Y / 2), new(1, .5f)); } }   // (beside your kart, not over it)
        protected override void Body(float width) {
            var p = plugin; if(p.RaceMenuLive() is not { } live) return; var config = p.config; var w = live.World; var g = w.Told; var keep = live.Keep; var mine = keep != null; var draw = ImGui.GetWindowDrawList(); var k = UiScale;
            if(g.Phase == RacePhase.Over) {
                Look.PanelHeading("How it came out", FontAwesomeIcon.FlagCheckered, width); var order = w.Order().Where(i => g.Times[i] != 0).ToArray(); var high = ImGui.GetTextLineHeightWithSpacing() * 1.12f;
                for(var row = 0; row < Math.Min(order.Length, 8); row++) { var own = Array.IndexOf(order, w.Mine); var r = row == 7 && own > 7 ? own : row; var i = order[r]; var at = ImGui.GetCursorScreenPos(); if(i == w.Mine) draw.AddRectFilled(at, at + new Vector2(width, high), ImGui.GetColorU32(new Vector4(1, 1, 1, .10f)), 5 * k); var y = at.Y + (high - Em) / 2; void Says(float x, string says, Vector4 ink, bool ends = false) => draw.AddText(new Vector2(MathF.Round(at.X + x - (ends ? ImGui.CalcTextSize(says).X : 0)), MathF.Round(y)), ImGui.GetColorU32(ink), says); Says(2.4f * Em, RaceNth(r + 1), r == 0 ? Look.Amber : Vector4.One, true); draw.AddCircleFilled(at + new Vector2(3.4f * Em, high / 2), .36f * Em, ImGui.GetColorU32(RaceInkOf(i)), 20); Says(4.2f * Em, p.Races.RaceNamed(live, i), Vector4.One); Says(width - .5f * Em, r == 0 || g.Times[i] < 0 ? RaceTime(g.Times[i]) : "+" + (g.Times[i] - g.Times[order[0]]).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), new(.80f, .82f, .86f, 1), true); ImGui.Dummy(new Vector2(width, high - ImGui.GetStyle().ItemSpacing.Y)); }
                ImGui.Spacing();
            }
            // eight karts, yours to choose from (timed: whoever put it up starts it. Else an older plugin's: all of them ready)
            var starts = p.Races.RaceStarts(live); var timed = starts != null;
            Look.PanelHeading("Your kart", FontAwesomeIcon.CarSide, width); var step = width / RaceTold.Karts; var tall = 2.3f * Em; var said = string.Empty; var from = ImGui.GetCursorScreenPos();
            for(var i = 0; i < RaceTold.Karts; i++) {
                var at = from + new Vector2(step * (i + .5f), tall / 2); ImGui.SetCursorScreenPos(at - new Vector2(step, tall) / 2); var pressed = ImGui.InvisibleButton("##kart" + i, new Vector2(step, tall)); var over = ImGui.IsItemHovered(); var who = g.Who[i]; var there = g.Sits(i); var yours = i == p.Races.raceWish.Kart; var size = (yours ? .92f : over ? .88f : .80f) * Em;
                draw.AddCircleFilled(at, size, ImGui.GetColorU32(RaceInkOf(i, there && !yours ? .40f : 1)), 32); draw.AddCircle(at, size, ImGui.GetColorU32(new Vector4(1, 1, 1, yours ? 1 : .22f)), 32, yours ? 2.2f * k : 1); var nr = (i + 1).ToString(); var pale = RaceInk[i] is 0xf2f0ea or 0xf4c622 or 0xa8e6c4 or 0xffb59a or 0x93c83d; var wide = ImGui.CalcTextSize(nr); draw.AddText(new Vector2(MathF.Round(at.X - wide.X / 2), MathF.Round(at.Y - wide.Y / 2)), ImGui.GetColorU32(pale ? new Vector4(.08f, .08f, .10f, 1) : Vector4.One), nr);
                if(!timed && there && g.Ready[i]) { draw.AddCircleFilled(at + new Vector2(.62f * Em), .36f * Em, ImGui.GetColorU32(Look.Teal), 18); draw.AddCircle(at + new Vector2(.62f * Em), .36f * Em, ImGui.GetColorU32(new Vector4(0, 0, 0, .6f)), 18); } if(over) said = there ? p.Races.RaceNamed(live, i) + (!timed && g.Ready[i] ? ", ready" : string.Empty) : RaceColours[i]; if(pressed && !there) { p.Races.raceWish.Kart = i; if(!timed) p.Races.raceWish.Ready = false; config.RpRaceKart = i; p.Races.raceSaidAt = 0; p.Save(); }
            }
            ImGui.SetCursorScreenPos(from + new Vector2(0, tall + ImGui.GetStyle().ItemSpacing.Y)); var people = g.People; var ready = Enumerable.Range(0, RaceTold.Karts).Count(i => g.Sits(i) && g.Ready[i]); ImGui.TextDisabled(said.Length > 0 ? said : people <= 1 ? "Only you so far. Others can get in while you wait." : timed ? $"{people} of you" : $"{people} of you, {ready} ready"); ImGui.Spacing();
            // how it's to be: whoever put it up says
            Look.PanelHeading(mine ? "The race" : "The race, as its owner has it", FontAwesomeIcon.Cog, width); ImGui.BeginDisabled(!mine); var laps = g.Laps; var rest = Label("Laps", width); ImGui.SetNextItemWidth(rest); ImGui.SliderInt("##laps", ref laps, 1, 9); rest = Label("Speed", width); var speed = Picks("speed", new[] { "Gentle", "Quick", "Mad" }, g.Speed, rest); var things = g.Things; if(UiToggle("Item boxes", ref things)) { } ImGui.EndDisabled();
            if(mine) { laps = Math.Clamp(laps, 1, 9); var was = (config.RpRaceLaps, config.RpRacePace, config.RpRaceThings); (config.RpRaceLaps, config.RpRacePace, config.RpRaceThings) = (laps, speed, things); if(was != (laps, speed, things) || (g.Laps, g.Speed, g.Things) != (laps, speed, things)) { p.Races.RaceSet(live); p.Save(); } }
            ImGui.Spacing(); var on = p.Races.raceWish.Ready; var third = (width - Gap) * .36f; if(Button("Get out", FontAwesomeIcon.SignOutAlt, third, Look.Coral)) { p.Races.RaceLeave(); return; } ImGui.SameLine();
            if(starts is { } it) {
                var counts = it.Left >= 0; var secs = $"Starts in {Math.Ceiling(it.Left):0}"; var room = width - Gap - third;
                if(p.Races.RaceMineToStart(live)) {
                    if(Look.ToolButton(counts ? secs + ". Stop" : g.Phase == RacePhase.Over ? "Race again" : "Start race", counts ? FontAwesomeIcon.Stopwatch : FontAwesomeIcon.FlagCheckered, room, Look.Teal, active: counts)) (p.Races.raceWish.Ready, p.Races.raceWish.Race, p.Races.raceSaidAt) = (!counts, g.Race, 0); Look.PanelOutline(counts);
                    if(mine && counts && Button("Start now", FontAwesomeIcon.Play, width, Look.PanelAccent)) keep!.Go(p.Races.RaceNow);
                } else { ImGui.BeginDisabled(); Look.ToolButton(counts ? secs : it.Who.Length > 0 && g.Of(it.Who) is >= 0 and var by ? $"Waiting for {p.Races.RaceNamed(live, by)}" : "Waiting for the start", counts ? FontAwesomeIcon.Stopwatch : FontAwesomeIcon.HourglassHalf, room, Look.Teal, active: counts); ImGui.EndDisabled(); }
            } else if(Look.ToolButton(on ? people > ready ? $"Ready. Waiting for {people - ready}" : "Here we go" : g.Phase == RacePhase.Over ? "Race again" : "Ready", on ? FontAwesomeIcon.Check : FontAwesomeIcon.FlagCheckered, width - Gap - third, Look.Teal, active: on)) { p.Races.raceWish.Ready ^= true; p.Races.raceWish.Race = g.Race; p.Races.raceSaidAt = 0; } Look.PanelOutline(on);
        }
    }
}
