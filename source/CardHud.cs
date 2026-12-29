using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// Card tables on the screen: what's played there and for how much over each one near you; what you're told before you sit down;
// over each seat only the chips committed to this table; and, once it's your turn, your cards and what you can do. All of it one window that lets the mouse through.
// A roulette table, in the game: its parts as they stand, the hands at it, what you bet with - on a plan of the field, or straight on the cloth. All else (who's at it,
// sitting down, the money, who owes whom) is the card tables' (CardTables.cs).
/// <summary>What's on the screen of a card table: what's over it to click, the names, the strip along the bottom, what's owed.</summary>
internal sealed class CardHud(GameParts parts, GameHub games) : Game(parts, games) {
    internal static readonly Vector4 CardWhite = Vector4.One, CardDim = new(1, 1, 1, .70f), CardWarm = new(1, .80f, .50f, 1), CardBad = new(1, .55f, .46f, 1), CardGood = new(.62f, .95f, .66f, 1);
    internal string cardAsks { get; private set; } = string.Empty; internal bool cardOpens { get; private set; } internal bool cardOwesOpen { get; private set; } private bool cardStripDrag; internal int cardPlace { get; private set; } = -1; internal long cardMoney { get; private set; } 
    /// <summary>The table you look on at without a seat: what lies there, whose turn it is. Empty: none.</summary>
    private string cardWatches = string.Empty; private const float CardWatched = 14;
    private Vector2 cardStripGrab; internal float cardIn { get; private set; } private int cardTyping;

    internal static string CardStakes(CardGame g) => g.Kind == CardKind.Poker ? $"Blinds {CardRules.Short(g.Small)} / {CardRules.Short(g.Big)}" : g.Kind == CardKind.Roulette ? $"Chip {CardRules.Short(g.Big)} \u00b7 Limit {CardRules.Short(g.Top)}" : $"Bets {CardRules.Short(g.Big)} \u2013 {CardRules.Short(g.Top)}";
    internal static string CardCalled(CardKind kind) => kind switch { CardKind.Poker => "Poker", CardKind.Blackjack => "Blackjack", _ => "Roulette" };
    private readonly GameView pokerHelp = new("pokerhelp"), blackjackHelp = new("blackjackhelp"), rouletteHelp = new("roulettehelp");

    internal void CardAsksNoMore() => cardAsks = string.Empty;
    internal void CardOwesShut() => cardOwesOpen = false;
    /// <summary>What you'd sit down with.</summary>
    internal void CardBrings(long money) => cardMoney = money;
    /// <summary>Getting up, asked once already: that's forgotten.</summary>
    internal void CardLeavesNot() => cardLeaveAt = -9;

    private void CardControls(ImDrawListPtr draw, CardGame game, GameRoom view, float k) {
        var panel = game.Kind switch { CardKind.Roulette => rouletteHelp, CardKind.Blackjack => blackjackHelp, _ => pokerHelp };
        var wheel = game.Kind == CardKind.Roulette && !Games.Cards.cardIsDealer;
        GamePanels.Controls(draw, panel, config, its.Save, view, "Table controls", k, cardIn, "",
            ("LMB", wheel ? "Select chip / place bet" : Games.Cards.cardIsDealer && game.AutomaticWheel ? "Watch / leave seat" : "Choose action"),
            (wheel ? "RMB" : "", "Remove chip"),
            (wheel || Games.Cards.cardIsDealer ? "" : "Scroll", "Adjust bet on slider"),
            ("RMB", "Options on status bar"));
        Games.Cards.Buttons.Over(GamePanels.ControlsOver);
    }

    // ---- drawn

    /// <summary>(The UI, every frame.)</summary>
    internal void DrawCards() {
        Games.Cards.Buttons.OverNone(); cardTyping = 0; Games.Cards.Moves.CardPeeksNot(); if(!config.Enabled || GameGui.GameUiHidden || phone.IsOut || Client.IsGPosing || SelfActor() is not { } me || Games.Cards.cardLives.Count == 0 && !Games.Owes.Any) return;
        var view = GameRoom.Now; var k = UiScale * BubbleUsual; var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f); ImGui.SetNextWindowPos(view.From); ImGui.SetNextWindowSize(view.Whole); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoInputs;
        try { if(ImGui.Begin("##slappycards", flags)) {
            var draw = ImGui.GetWindowDrawList(); var playing = Games.Cards.cardMine.Length > 0 && Games.Cards.cardLives.TryGetValue(Games.Cards.cardMine, out var at) && at.Game is { Closed: false } && (Games.Cards.cardIsDealer || at.Game.SeatOf(Games.Cards.CardMe) >= 0) ? at : null; if(playing != null || cardWatches.Length > 0 && !(Games.Cards.cardLives.TryGetValue(cardWatches, out var seen) && seen is { Game.Closed: false, Off: < CardWatched } && seen.Seen == renderFrame)) cardWatches = string.Empty; var shown = playing ?? (cardWatches.Length > 0 ? Games.Cards.cardLives[cardWatches] : null); cardIn += ((shown != null ? 1 : 0) - cardIn) * (1 - MathF.Exp(-dt * 10));
            if(playing != null) CardControls(draw, playing.Game!, view, k);
            foreach(var live in Games.Cards.cardLives.Values) if(live.Seen == renderFrame && live.Off < CardTables.CardSees && live != playing) CardPillOver(draw, live, k);
            if(playing != null && Games.Cards.CardItem(Games.Cards.cardMine) is { } item) { CardTags(draw, playing, item, k); CardStrip(draw, view, playing, k); Games.Cards.Moves.CardActs(draw, view, playing, k); Games.Cards.Panel.DrawPanel(draw, view, playing, k); Games.Cards.Panel.CardPlayers(draw, view, playing, k); Games.Cards.Panel.CardResult(draw, view, playing.Game!, k); }
            else if(playing == null && shown != null && props.Find(shown.Item, out var there)) { CardTags(draw, shown, there, k); Games.Cards.Panel.DrawPanel(draw, view, shown, k); Games.Cards.Panel.CardPlayers(draw, view, shown, k); }
            Games.Cards.StayHud.DrawCardStay(draw, view, playing, k);
            if(shown != null) { Games.Cards.ExtrasHud.Reads(shown, shown.Game!); Games.Cards.ExtrasHud.DrawDare(draw, view, shown, k); } else Games.Cards.ExtrasHud.Leaves();
            CardDebts(draw, view, k, playing != null); var warn = (float)(RpClock - Games.Cards.cardWarnAt); if(Games.Cards.cardWarn.Length > 0 && warn < 7) { var a = MathF.Min(1, (7 - warn) * 2) * MathF.Min(1, warn * 5); var wide = GamePanels.Wide(Games.Cards.cardWarn, 14 * k) + 40 * k; var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .20f); GamePanels.Panel(draw, mid - new Vector2(wide, 32 * k) / 2, new(wide, 32 * k), k, a); CardButtons.CardText(draw, Games.Cards.cardWarn, mid, 14 * k, CardBad with { W = a }); }
        }
        } finally { ImGui.End(); ImGui.PopStyleVar(2); }   // (whatever happens in there: nothing of ours left on the next window)
        if(Games.Cards.Buttons.cardOver || Games.Cards.Buttons.cardHeldSlider != 0) ImGui.SetNextFrameWantCaptureMouse(true);
    }

    /// <summary>Over a table you're near: what it is, what you need for it, who's at it.</summary>
    private void CardPillOver(ImDrawListPtr draw, CardTables.CardLive live, float k) {
        if(!props.Find(live.Item, out var item) || !GameGui.WorldToScreen(CardTables.CardFrameOf(item.P).World(Vector2.Zero, .62f), out var on)) return; var a = Math.Clamp((CardTables.CardSees - live.Off) * 1.6f, 0, 1); var g = live.Game is { Closed: false } open ? open : null; var near = live.Off <= CardTables.CardJoins; if(cardAsks == live.Key) return;
        if(g == null) {
            var can = live.Mine && near;
            var hintText = !live.Mine ? "Table closed" : near ? "Open table" : "Move closer to open";
            var title = CardCalled(CardTables.CardKindOf(item.P));
            var area = GamePanels.TableHalf(title, hintText, "", k);
            var clicked = Games.Cards.Buttons.CardHit(on, area, can, out var hot);
            GamePanels.TablePrompt(draw, on, area, k, a, title, hintText, "", can, hot);
            if(clicked) { cardAsks = live.Key; cardOpens = true; cardMoney = 0; }
            return;
        }
        var watch = g.AutomaticWheel && g.Host == Games.Cards.CardMe;
        var rests = Games.Cards.Stay.cardRests == live.Key; var join = near && (watch || rests || g.Room > 0) && Games.Cards.cardMine.Length == 0;
        var edit = live.Mine && live.Keep != null && !g.Hosted && near && g.Taken == 0;
        var name = CardCalled(g.Kind);
        var details = $"Min. {CardRules.Short(g.Min)} \u00b7 {g.Seats.Length - g.Room}/{g.Seats.Length} seats";
        var hint = Games.Cards.cardMine.Length > 0 ? CardStakes(g) : !near ? "Move closer to join" :
            rests ? "Sit back down" : watch ? "Watch from dealer seat" : g.Room == 0 ? "Table full" : "Join table";
        var half = GamePanels.TableHalf(name, hint, details, k);
        var pressed = Games.Cards.Buttons.CardHit(on, half, join, out var hover);
        GamePanels.TablePrompt(draw, on, half, k, a, name, hint, details, join, hover);
        if(pressed && rests) Games.Cards.Stay.CardSitsAgain(live, g.SeatOf(Games.Cards.CardMe)); else if(pressed && watch) Games.Cards.CardJoin(live.Key, -1, 0);
        else if(pressed) (cardAsks, cardOpens, cardPlace, cardMoney) = (live.Key, false, -1, 0);
        if(edit && Games.Cards.Buttons.CardSmall(draw, on + new Vector2(half.X + 20 * k, 0), FontAwesomeIcon.Cog, "Table settings", k, a)) {
            cardAsks = live.Key; cardOpens = true;
        }
        if(Games.Cards.cardMine.Length == 0 && Games.Cards.Buttons.CardSmall(draw, on + new Vector2(half.X + (edit ? 48 : 20) * k, 0), FontAwesomeIcon.Eye, cardWatches == live.Key ? "Stop watching" : "Watch the game", k, a, cardWatches == live.Key)) cardWatches = cardWatches == live.Key ? string.Empty : live.Key;
    }
    // ---- everybody at it, and how they stand

    internal static readonly GameView cardPlayersView = new("players"), wheelView = new("wheelplan"); internal static readonly GameSpot cardActsSpot = new("cardacts"); private static readonly GameSpot cardOwedSpot = new("owed");
    /// <summary>Somebody at the table, as they're told of: what they do or how it came out for them, what's in front of them, how far up or down they are since they sat down.</summary>
    internal readonly record struct CardPlayerRow(string Name, string Says, Vector4 Ink, List<int>? Cards, long? Money, long? Up, bool Now, bool Dim);

    // ---- while you play

    // ---- what lies there, what it comes to, whose turn it is and for how long: on a panel to pull about and make bigger

    internal static readonly GameView cardPanelView = new("cards"), cardHandsView = new("pokerhands"); 

    internal static readonly (string Name, string What, int[] Cards, int Counts)[] cardHandList = {   // (Counts: that many of them make it)
        ("Royal flush", "Ten to ace, one suit", [13, 25, 24, 23, 22], 5), ("Straight flush", "Five in a row, one suit", [8, 7, 6, 5, 4], 5), ("Four of a kind", "Four the same", [11, 24, 37, 50, 2], 4), ("Full house", "Three and a pair", [9, 22, 35, 7, 46], 5), ("Flush", "Five of one suit", [26, 36, 34, 31, 28], 5),
        ("Straight", "Five in a row", [9, 21, 33, 45, 5], 5), ("Three of a kind", "Three the same", [6, 19, 45, 38, 1], 3), ("Two pair", "Twice two the same", [10, 23, 29, 42, 13], 4), ("Pair", "Two the same", [8, 34, 13, 51, 4], 2), ("High card", "Nothing: the highest counts", [13, 11, 34, 43, 2], 1) };

    /// <summary>Over everybody at it: who they are, what they've in front of them, what they just did; over the chips, how much that is.</summary>
    private void CardTags(ImDrawListPtr draw, CardTables.CardLive live, RpItem item, float k) {
        var g = live.Game!; var a = cardIn; var table = CardTables.CardFrameOf(item.P); var now = RpClock;
        for(var i = g.Hosted || g.AutomaticWheel ? -1 : 0; i < g.Seats.Length; i++) {
            var s = i < 0 ? null : g.Seats[i]; if(i >= 0 && !s!.There) continue; var who = i < 0 ? g.Host : s!.Who; var mine = who == Games.Cards.CardMe; if(mine && Games.Cards.Camera.cardEye) continue; CardBodies.CardSitter? sits = null; foreach(var o in Games.Cards.Bodies.cardSits.Values) if(o.Key == live.Key && o.Seat == i) sits = o; var place = CardTable.At(g.Kind, g.Hosted, i);
            if(i < 0 && g.AutomaticWheel && sits is not { W: > .5f }) continue;
            var over = sits is { Eye: var eye, W: > .5f } && eye != default ? eye + Vector3.UnitY * (.20f * sits.Body.Hips + .04f) : table.World(place.Seat, .75f); if(!GameGui.WorldToScreen(over, out var on)) continue; on.Y -= 12 * k; var turn = i >= 0 && g.Turn == i; var name = Games.Cards.CardNamed(who); var holds = i < 0 ? g.Banked ? CardRules.Short(g.Bank) : "Dealer" : CardRules.Short(s!.Money);
            var gone = live.Care?.Of(who);
            var away = s is { Gone: true } || gone != null;
            var dim = away ? .55f : s is { In: false } && g.Stage is > CardStage.Shuffle and not CardStage.Bets || s is { Folded: true } ? .60f : 1;
            var detail = away ? gone == null ? "Seat reserved" : gone.Asked ? "Not back yet" :
                $"Back in {Math.Max(0, (int)Math.Ceiling(gone.Till - now))} s?" : "";
            var left = !turn || !g.Timed ? -1 : Games.Cards.Moves.cardTurnFor == g.TurnNo ? Math.Clamp(1 - (float)(now - Games.Cards.Moves.cardTurnAt) / g.Secs, 0, 1) : 1;
            var half = GamePanels.Nameplate(draw, on, name, 13 * k, k, a, turn ? CardWarm : mine ? Look.Teal : CardWhite, holds, detail, dim, left);
            Games.Cards.Buttons.CardHit(on, half, false, out var hover);
            if(hover && (i >= 0 || g.Banked)) GamePanels.Details(on - new Vector2(0, 18 * k), name, k, a,
                (i < 0 ? "Table bank" : "Chips", CardRules.Short(i < 0 ? g.Bank : s!.Money)), ("Buy-in", CardRules.Short(i < 0 ? g.BankBought : s!.Bought)));
            if(s is { Gone: false } && live.Scene != null) { var says = s.Away ? "Sitting out" : s.Leaves ? "Leaving after this round" : CardPanel.CardDid(s.Did, s.DidFor); if(!cardDone.TryGetValue(who, out var did) || did.No != s.DidNo) cardDone[who] = did = (s.DidNo, now); var ago = (float)(now - did.At); if(says.Length > 0 && (ago < 3.2f || s.Away || s.Did == CardAct.AllIn && s.Plays || s.Did == CardAct.Fold && s.Folded) && !hover) { var fade = s.Away || s.Folded || s.Did == CardAct.AllIn ? 1 : Math.Clamp((3.2f - ago) * 2, 0, 1); GamePanels.Hint(says, on - new Vector2(0, 28 * k), a * fade * (s.Folded ? .75f : 1), k, s.Folded); } }
        }
        Games.Cards.Moves.CardTurnIs(g, now);
        if(live.Scene == null) return;
        // how much lies where
        void Much(Vector2 at, long much, string before = "") { if(much > 0 && GameGui.WorldToScreen(table.World(at, .055f), out var on)) GamePanels.Nameplate(draw, on + new Vector2(0, -8 * k), before + CardRules.Short(much), 12 * k, k, a, CardWarm); }
        for(var i = 0; i < g.Seats.Length; i++) if(!live.Scene.Chips[6 + i].Flies) Much(CardTable.BetAt(CardTable.At(g.Kind, g.Hosted, i), g.Kind, live.Nears[i]), live.Scene.Chips[6 + i].Shows); Much(CardTable.PotAt, live.Scene.Chips[CardScene.Pot].Shows, "Pot ");
        if(g.Kind == CardKind.Blackjack) { for(var i = 0; i < g.Seats.Length; i++) for(var h = 0; h < 2; h++) if(g.Seats[i].Hands[h].Count > 0 && (g.Seats[i].Who != Games.Cards.CardMe || g.Seats[i].Hands[1].Count > 0)) { var (at, _) = CardTable.JackAt(CardTable.At(g.Kind, true, i), h, g.Seats[i].Hands[h].Count - 1, g.Seats[i].Hands[1].Count > 0); Total(at, g.Seats[i].Hands[h], g.Turn == i && g.Which == h); } if(g.Table.Count > 0) Total(CardTable.DealersAt(g.Table.Count - 1).At, g.Table, false); }
        void Total(Vector2 at, List<int> cards, bool turn) { if(!GameGui.WorldToScreen(table.World(at, .03f), out var on)) return; var (t, soft) = CardRules.Total(cards); var known = cards.Count(c => c >= 0); if(known == 0) return; var says = known == cards.Count && CardRules.Natural(cards) ? "Blackjack" : t > 21 ? $"{t} bust" : soft && t < 21 ? $"{t - 10}/{t}" : t.ToString(); GamePanels.Nameplate(draw, on + new Vector2(0, -17 * k), says, 13 * k, k, a, t > 21 ? CardBad : turn ? CardWarm : CardWhite); }
    }
    private readonly Dictionary<string, (int No, double At)> cardDone = new(); 

    /// <summary>What's played, for how much, how you stand; the ways of looking at it and out of it.</summary>
    internal TableStatus tableStatus { get; } = new();
    private void CardStrip(ImDrawListPtr draw, GameRoom view, CardTables.CardLive live, float k) {
        var views = config.RpGameViews ??= new();
        var zoom = GameWindowTools.Scale(views, "cardstrip");
        k *= zoom;
        var g = live.Game!; var a = cardIn; var seat = g.SeatOf(Games.Cards.CardMe); var up = Games.Cards.cardIsDealer ? g.Banked ? g.Bank - g.BankBought : 0 : seat >= 0 ? g.Up(seat) : 0; string first = CardCalled(g.Kind), mid = CardStakes(g), last = Games.Cards.cardIsDealer && g.Kind == CardKind.Poker ? "Dealer" : (up >= 0 ? "+" : "-") + CardRules.Short(Math.Abs(up)); float wide = GamePanels.Wide(first, 15 * k) + GamePanels.Wide(mid, 13 * k) + GamePanels.Wide(last, 15 * k) + 118 * k, high = 34 * k;
        var says = (!Games.Cards.cardIsDealer || g.AutomaticWheel) && !Games.Cards.cardSat
            ? Games.Cards.Walk.cardRing == null ? "Stand still to sit down" : config.RpCardWalks ? "Walking to seat" : "Go to your seat"
            : g.Kind switch {
                CardKind.Poker when g.Taken < 2 => "Waiting for players",
                CardKind.Poker when g.Stage is CardStage.Open or CardStage.Shuffle => "Shuffling",
                _ when g.Stage == CardStage.Bets && Games.Cards.cardIsDealer => g.Taken == 0 ? "Waiting for players" : "Waiting for bets",
                _ => string.Empty
            };
        var extra = (tableStatus.ExtraHeight + (says.Length > 0 ? 26 : 0)) * k;
        var at = config.RpCardAt.X < 0 ? view.Pos + new Vector2(view.Size.X / 2, 46 * k) : view.At(config.RpCardAt, new(wide / 2 + 32 * k, high / 2 + extra)); at.X = MathF.Max(at.X, view.Pos.X + MathF.Min(wide / 2 + 164 * k, view.Size.X / 2 + 90 * k)); var mouse = ImGui.GetMousePos(); var toggle = at + new Vector2(wide / 2 - 16 * k, 0);
        var expand = Games.Cards.Buttons.CardHit(toggle, new(12 * k), true, out var hover);
        var over = !GamePanels.ControlsOver && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow) && MathF.Abs(mouse.X - at.X) < wide / 2 && mouse.Y > at.Y - high / 2 && mouse.Y < at.Y + high / 2 + extra && Games.Cards.Buttons.cardHeldSlider == 0; Games.Cards.Buttons.Over(over || cardStripDrag);
        var corner = at - new Vector2(wide, high) / 2;
        if(GameWindowTools.Zoom(views, "cardstrip", corner, corner + new Vector2(wide, high + extra), zoom, over && !cardStripDrag)) Save();
        if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) its.Handles.OpenFor(live.Item); if(over && !hover && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) (cardStripDrag, cardStripGrab) = (true, at - mouse); if(cardStripDrag) { if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) config.RpCardAt = mouse + cardStripGrab - view.From; else { cardStripDrag = false; Save(); } }
        tableStatus.Draw(draw, g, at, wide, k, a, first, mid, last, up, says, hover, expand);
        var x = at.X + wide / 2 + 17 * k;
        var leave = new Vector2(x, at.Y);
        var confirm = cardLeaveAt > 0 && RpClock - cardLeaveAt < 4;
        if(Games.Cards.Buttons.CardHit(leave, new(12 * k), true, out var overLeave)) {
            if(confirm) { cardLeaveAt = 0; Games.Cards.CardGetUp(); return; }
            cardLeaveAt = RpClock;
            confirm = true;
        }
        var tip = Games.Cards.cardIsDealer ? g.AutomaticWheel ? "Leave dealer seat" : "Close table and settle bets"
            : g.Quiet || seat >= 0 && !g.Seats[seat].Plays ? "Leave and settle bets" : "Fold and leave";
        if(confirm) tip = Games.Cards.cardIsDealer && !g.AutomaticWheel ? "Click again to close table" : "Click again to leave";
        GamePanels.Tool(draw, leave, FontAwesomeIcon.Times, tip, k, a, overLeave, confirm, confirm);
        x = at.X - wide / 2 - 17 * k; Vector2 Next() { var on = new Vector2(x, at.Y); x -= 28 * k; return on; } if(Games.Cards.cardSat && !cardEyeAsked) { cardEyeAsked = true; Games.Cards.Camera.CardLook(config.RpCardEye, config.RpCardAbove); } if(!Games.Cards.cardSat) cardEyeAsked = false;
        if(Games.Cards.Buttons.CardSmall(draw, Next(), FontAwesomeIcon.Eye, Games.Cards.Camera.cardEye ? "Exit first person" : "First person", k, a, Games.Cards.Camera.cardEye)) Games.Cards.Panel.CardLooks(!Games.Cards.Camera.cardEye, false); if(Games.Cards.Buttons.CardSmall(draw, Next(), FontAwesomeIcon.ArrowDown, Games.Cards.Camera.cardAbove ? "Exit top-down view" : "Top-down view", k, a, Games.Cards.Camera.cardAbove)) Games.Cards.Panel.CardLooks(false, !Games.Cards.Camera.cardAbove);
        if(seat >= 0) { var s = g.Seats[seat]; if(Games.Cards.Buttons.CardSmall(draw, Next(), s.Away ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause, s.Away ? "Resume" : "Sit out", k, a, s.Away)) Games.Cards.cardMe?.Want(CardWant.Away, s.Away ? 0 : 1); if(Games.Cards.Buttons.CardSmall(draw, Next(), FontAwesomeIcon.Walking, s.Plays && !g.Quiet ? "Take a break: your seat stays, this hand ends" : "Take a break: your seat stays", k, a)) { Games.Cards.Stay.CardRest(); return; } }
        if(live.Keep is { } keeps && (Games.Cards.cardIsDealer || keeps.Care.First == Games.Cards.CardMe) && Games.Cards.Buttons.CardSmall(draw, Next(), FontAwesomeIcon.Cog, "Change the rules", k, a)) (cardAsks, cardOpens) = (live.Key, true);
        if(g.Kind != CardKind.Blackjack && Games.Cards.Buttons.CardSmall(draw, Next(), FontAwesomeIcon.Users, config.RpCardPlayers ? "Hide players" : "Show players", k, a, config.RpCardPlayers)) { config.RpCardPlayers ^= true; Save(); }
        if(g.Kind == CardKind.Poker && Games.Cards.Buttons.CardSmall(draw, Next(), FontAwesomeIcon.Question, Games.Cards.Panel.cardHands ? "Hide hand rankings" : "Show hand rankings", k, a, Games.Cards.Panel.cardHands)) Games.Cards.Panel.CardHandsShown();
        if(seat >= 0) { var s = g.Seats[seat]; if(g.Quiet && Games.Cards.CardGil() > s.Money && (g.Most == 0 || s.Money < g.Most) && Games.Cards.Buttons.CardSmall(draw, Next(), FontAwesomeIcon.Plus, "Bring " + CardRules.Short(CardMoves.CardTopUp(g, s)) + " more", k, a)) Games.Cards.cardMe?.Want(CardWant.More, CardMoves.CardTopUp(g, s)); }
        var under = 14 + (says.Length > 0 ? 26 : 0) + tableStatus.ExtraHeight; if(g.Kind == CardKind.Roulette && g.Past.Count > 0) { CardWheel.WheelPast(draw, at + new Vector2(0, high / 2 + (under + 4) * k), g, k, a); under += 26; }
        if(g.Banked && live.Checked) { var by = at + new Vector2(0, high / 2 + under * k); GamePanels.Nameplate(draw, by, live.Fair ? "Last round verified" : "Last round failed verification", 12 * k, k, a, live.Fair ? CardGood : CardBad); }
    }
    private double cardLeaveAt = -9; private bool cardEyeAsked;

    /// <summary>Who owes whom, till it's paid.</summary>
    private void CardDebts(ImDrawListPtr draw, GameRoom view, float k, bool playing) {
        if(!Games.Owes.Any) { cardOwesOpen = false; return; } if(Games.Owes.News()) cardOwesOpen = !playing; var (mine, theirs) = Games.Owes.Sums(); var views = config.RpGameViews ??= new();
        if(!cardOwesOpen) { k *= GameWindowTools.Scale(views, "owed"); var says = mine > 0 && theirs > 0 ? $"You owe {CardRules.Short(mine)}, get {CardRules.Short(theirs)}" : mine > 0 ? "You owe " + CardRules.Short(mine) : "You get " + CardRules.Short(theirs); var half = new Vector2(GamePanels.Wide(says, 14 * k) + 34 * k, 30 * k) / 2; var at = cardOwedSpot.Place(views, view, view.Pos + new Vector2(view.Size.X - 150 * k, view.Size.Y * .40f), -half, half); Games.Cards.Buttons.CardPill(draw, says, at, half.X * 2, k, .92f, true, mine > 0 ? CardWarm : CardGood); if(cardOwedSpot.Pulled(views, view, at, at - half, at + half, true, out var over)) { if(cardOwedSpot.Moved) Save(); else cardOwesOpen = true; } Games.Cards.Buttons.Over(over); return; }
    }
    internal static readonly Vector4[] WheelInks = { new(.77f, .20f, .42f, 1), new(.18f, .38f, .72f, 1), new(.85f, .63f, .11f, 1), new(.17f, .56f, .36f, 1), new(.48f, .25f, .71f, 1) };
    internal static readonly Vector4 WheelRed = new(.70f, .11f, .15f, 1), WheelBlack = new(.09f, .09f, .11f, 1), WheelGreen = new(.10f, .42f, .26f, 1);
    internal static readonly string[] WheelNames = Enumerable.Range(0, Wheel.Numbers).Select(n => n.ToString()).ToArray();
}
