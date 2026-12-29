using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>The panel beside a card table: who's in, what they've got, what your hand's worth.</summary>
internal sealed class CardPanel(GameParts parts, GameHub games) : Game(parts, games) {
    internal static string CardDid(CardAct act, long much) => act switch { CardAct.Fold => "Folds", CardAct.Check => "Checks", CardAct.Call => "Calls " + CardRules.Short(much), CardAct.Raise => "Raises to " + CardRules.Short(much), CardAct.AllIn => "All in", CardAct.Bet => much > 0 ? "Bets " + CardRules.Short(much) : string.Empty, CardAct.Hit => "Hit", CardAct.Stand => "Stand", CardAct.Double => "Doubles", CardAct.Split => "Splits", CardAct.Won => "Wins " + CardRules.Short(much), CardAct.Lost => "Loses " + CardRules.Short(much), CardAct.Even => "Even", CardAct.Gone => "Gone", _ => string.Empty };

    /// <summary>All of them, on a panel: what each does, how it came out, what they have and how far up or down they are. (At blackjack that's beside their cards.)</summary>
    internal void CardPlayers(ImDrawListPtr draw, GameRoom view, CardTables.CardLive live, float k0) {
        var g = live.Game!; if(!config.RpCardPlayers && live.Key == Games.Cards.cardMine || g.Kind == CardKind.Blackjack) return; var a = Games.Cards.Hud.cardIn; var views = config.RpGameViews ??= new(); var rows = CardPlayerRows(g); const float wide = 300, pad = 12, line = 39;
        var whole = new Vector2(wide, 38 + rows.Count * line) * k0; var (min, by) = CardHud.cardPlayersView.Place(views, view.Pos, view.Size, whole, new(26 * k0, view.Size.Y * .13f)); var k = k0 * by; GamePanels.Panel(draw, min, whole * by, k, a); float x = min.X + pad * k, end = min.X + (wide - pad) * k, y = min.Y + 17 * k; const string what = "Chips / Net";
        GamePanels.Heading(draw, "Players", new(x, y), end - x - GamePanels.Wide(what, 11 * k) - 8 * k, 14 * k, k, a); GamePanels.Text(draw, what, new(end, y), 11 * k, GamePanels.Dim, a, 1); y += 17 * k;
        foreach(var row in rows) {
            var dim = row.Dim ? .6f : 1;
            var hover = GamePanels.PlayerRow(draw, new(x, y), new(end, y + (line - 2) * k), row.Now, k, a);
            if(hover && row.Money is { } stack) GamePanels.Details(ImGui.GetMousePos() - new Vector2(0, 14 * k), row.Name, k, a,
                ("Chips", CardRules.Full(stack)), ("Session net", CardUp(row.Up ?? 0)));
            draw.PushClipRect(new(x, y), new(x + (row.Cards != null ? 160 : 211) * k, y + line * k), true);
            GamePanels.Text(draw, row.Name, new(x, y + 12 * k), 13.5f * k, GamePanels.White, a * dim, -1); GamePanels.Text(draw, row.Says, new(x, y + 27 * k), 12 * k, row.Ink, a * dim, -1);
            draw.PopClipRect();
            if(row.Cards != null) for(var i = 0; i < row.Cards.Count; i++) CardButtons.CardFace(draw, row.Cards[i], new(x + (176 + i * 23) * k, y + 18.5f * k), 31 * k, a);
            if(row.Money is { } money) GamePanels.Text(draw, CardRules.Short(money), new(end, y + 12 * k), 13.5f * k, GamePanels.White, a * dim, 1); if(row.Up is { } up) GamePanels.Text(draw, CardUp(up), new(end, y + 27 * k), 12 * k, CardUpInk(up), a * dim, 1); y += line * k;
        }
        if(CardHud.cardPlayersView.Pulled(draw, views, view.Pos, view.Size, whole, min, by, true, k0, a, out var over)) Save(); Games.Cards.Buttons.Over(over);
    }
    private static string CardUp(long up) => up == 0 ? "Even" : (up > 0 ? "+" : "-") + CardRules.Short(Math.Abs(up));
    private static Vector4 CardUpInk(long up) => up > 0 ? CardHud.CardGood : up < 0 ? CardHud.CardBad : GamePanels.Dim;
    /// <summary>Whoever deals or has the bank, then everybody by their seats.</summary>
    internal List<CardHud.CardPlayerRow> CardPlayerRows(CardGame g) {
        var rows = new List<CardHud.CardPlayerRow>(); if(g.Hosted || g.Banked) rows.Add(new(g.Host.Length > 0 ? Games.Cards.CardNamed(g.Host) : "The table", g.Banked ? "Banker" : "Dealer", GamePanels.Dim, null, g.Banked ? g.Bank : null, g.Banked ? g.Bank - g.BankBought : null, false, false)); var pays = g.Stage == CardStage.Pay;
        for(var i = 0; i < g.Seats.Length; i++) {
            var s = g.Seats[i]; if(!s.There) continue; var says = string.Empty; var ink = GamePanels.Dim; List<int>? cards = null; var turn = g.Turn == i && g.Stage < CardStage.Show; var out_ = s.Gone || s.Away && !s.In;
            if(g.Kind == CardKind.Poker) {
                // (cards that are shown: with what they make)
                var shown = s.Plays && g.Stage is CardStage.Show or CardStage.Pay && s.Hands[0].Count == 2 && s.Hands[0].TrueForAll(c => c >= 0); if(shown && s.Plays) cards = s.Hands[0]; var hand = cards != null && g.Table.Count >= 3 ? CardRules.KindName(CardNow([cards[0], cards[1]], g.Table)) : string.Empty;
                if(pays && s.Did == CardAct.Won) (says, ink) = ((hand.Length > 0 ? hand + ", wins " : "Wins ") + CardRules.Short(s.DidFor), CardHud.CardGood); else if(hand.Length > 0) (says, ink) = (hand, CardHud.CardWhite); else if(turn) (says, ink) = ("Deciding", CardHud.CardWarm); else if(s.Folded) says = "Folded"; else if(s.In && !pays) (says, ink) = (CardDid(s.Did, s.DidFor), CardHud.CardWhite); else if(!s.Away) says = g.Taken < 2 ? "Waiting for players" : "In the next hand";
            } else {
                var bet = s.Bets[0]; if(g.Stage == CardStage.Bets && s.Who == Games.Cards.CardMe && Games.Cards.cardMe is { } me) { bet = 0; foreach(var b in me.Lays) bet += b.Much; } if(pays && s.In) (says, ink) = s.Did switch { CardAct.Won => ("Wins " + CardRules.Short(s.DidFor), CardHud.CardGood), CardAct.Lost => ("Loses " + CardRules.Short(s.DidFor), CardHud.CardBad), CardAct.Even => ("Even", CardHud.CardWhite), _ => (string.Empty, ink) };
                else if(bet > 0) (says, ink) = ("Bets " + CardRules.Short(bet) + (g.Stage == CardStage.Bets && s.Done[0] ? ", ready" : string.Empty), CardHud.CardWhite); else says = g.Stage == CardStage.Bets ? "Awaiting bet" : "No bet";
            }
            if(s.Gone) (says, ink) = ("Seat reserved", CardHud.CardWarm); else if(s.Leaves) says = "Leaving after round"; else if(s.Away && !s.In) says = "Sitting out";
            rows.Add(new(Games.Cards.CardNamed(s.Who), says, ink, cards, s.Money, g.Up(i), turn, out_ || s.Folded));
        }
        return rows;
    }

    /// <summary>First person, from straight above, or neither: kept for the next time.</summary>
    internal void CardLooks(bool eyes, bool above) { (config.RpCardEye, config.RpCardAbove) = (eyes, above); Save(); Games.Cards.Camera.CardLook(eyes, above); }
    internal bool cardHands { get; private set; } internal void CardHandsShown() => cardHands ^= true; private string cardChancesOf = string.Empty; private double[] cardChances = [];

    internal void DrawPanel(ImDrawListPtr draw, GameRoom view, CardTables.CardLive live, float k0) {
        var g = live.Game!; if(g.Kind == CardKind.Roulette) return; var a = Games.Cards.Hud.cardIn; var seat = g.SeatOf(Games.Cards.CardMe); var jack = g.Kind == CardKind.Blackjack; var mine = !jack && seat >= 0 && g.Seats[seat].In && live.Heard != null ? Games.Cards.cardMe?.Cards(live.Heard) : null; var views = config.RpGameViews ??= new();
        var rows = new List<(string Name, List<int> Cards, string Says, Vector4 Ink, bool Now, string Under, long? Up)>(); if(jack) CardJackRows(g, rows); var chances = mine != null && config.RpGameHelp && !g.Seats[seat].Folded && g.Stage is >= CardStage.First and < CardStage.Show ? CardChances(mine, g.Table) : null; var many = 0; if(chances != null) for(var i = 8; i > (int)CardNow(mine!, g.Table); i--) if(chances[i] >= .005) many++; many = Math.Min(many, 4);
        const float pad = 12; var wide = jack ? 344 : 306; var more = jack && live.Care?.Extras.Terms is { } by_ && (by_.Surrender || by_.Insurance) ? 18 : 0; float tall = jack ? 94 + more + Math.Max(1, rows.Count) * 45 : 128 + (mine != null ? 24 : 0) + (chances != null ? 24 + Math.Max(1, many) * 19 : 0); var timed = Games.Cards.Moves.CardThinks(g, out var who, out var left); if(timed) tall += 27; var whole = new Vector2(wide, tall) * k0;
        var (min, by) = CardHud.cardPanelView.Place(views, view.Pos, view.Size, whole, new(view.Size.X - whole.X - 26 * k0, view.Size.Y * .13f)); var k = k0 * by; var size = whole * by; GamePanels.Panel(draw, min, size, k, a); var x = min.X + pad * k; var end = min.X + size.X - pad * k; var y = min.Y + 17 * k;
        GamePanels.Heading(draw, jack ? "Blackjack" : g.Stage switch { CardStage.Flop => "Flop", CardStage.Turn => "Turn", CardStage.River or CardStage.Show or CardStage.Pay => "River", _ => "On the table" }, new(x, y), size.X - 2 * pad * k - (g.Pot > 0 && !jack ? GamePanels.Wide("Pot " + CardRules.Short(g.Pot), 14 * k) + 8 * k : 0), 14 * k, k, a); if(!jack && g.Pot > 0) GamePanels.Text(draw, "Pot " + CardRules.Short(g.Pot), new(end, y), 14 * k, CardHud.CardWarm, a, 1); y += 17 * k;
        if(jack) {
            if(rows.Count == 0) { GamePanels.Text(draw, "Place your bets", new(x, y + 20 * k), 13 * k, GamePanels.Dim, a, -1); y += 45 * k; }
            foreach(var row in rows) {
                var hover = GamePanels.PlayerRow(draw, new(x, y), new(end, y + 43 * k), row.Now, k, a);
                if(hover && row.Up is { } net) GamePanels.Details(ImGui.GetMousePos() - new Vector2(0, 14 * k), row.Name, k, a,
                    ("Status", row.Says), ("Session net", CardUp(net)));
                draw.PushClipRect(new(x, y), new(row.Cards.Count > 0 ? x + 94 * k : end - 102 * k, y + 43 * k), true);
                GamePanels.Text(draw, row.Name, new(x, y + (row.Under.Length > 0 ? 14 : 21) * k), 13.5f * k, GamePanels.White, a, -1); GamePanels.Text(draw, row.Under, new(x, y + 30 * k), 11.5f * k, GamePanels.Dim, a, -1); draw.PopClipRect(); if(row.Up is { } up) GamePanels.Text(draw, up == 0 ? "Even" : "Net " + CardUp(up), new(end, y + 31 * k), 12 * k, CardUpInk(up), a, 1);
                var room = 92 * k; var step = MathF.Min(21 * k, room / MathF.Max(1, row.Cards.Count - 1)); for(var i = 0; i < row.Cards.Count; i++) CardButtons.CardFace(draw, row.Cards[i], new(x + 110 * k + i * step, y + 21 * k), 37 * k, a); GamePanels.Text(draw, row.Says, new(end, y + (row.Up != null ? 13 : 21) * k), 15 * k, row.Ink, a, 1); y += 45 * k;
            }
            GamePanels.Heading(draw, "Table rules", new(x, y + 15 * k), end - x, 12 * k, k, a);
            y = CardButtons.CardLines(draw, CardHouse(g, live.Care?.Extras.Terms), new(x, y + 36 * k), end - x, 12 * k, GamePanels.Dim with { W = GamePanels.Dim.W * a }); y += 4 * k;
        } else {
            var best = mine != null && g.Table.Count >= 3 ? CardRules.Making(mine, g.Table) : 0; for(var i = 0; i < 5; i++) { var at = new Vector2(x + (27 + i * 57) * k, y + 40 * k); if(i < g.Table.Count) CardButtons.CardFace(draw, g.Table[i], at, 74 * k, a * (best == 0 || (best >> 2 + i & 1) != 0 ? 1 : .55f)); else draw.AddRect(at - new Vector2(26, 37) * k, at + new Vector2(26, 37) * k, ImGui.GetColorU32(new Vector4(1, 1, 1, .16f * a)), 4 * k); } y += 88 * k;
            if(mine != null) { GamePanels.Text(draw, "You have", new(x, y + 8 * k), 13 * k, GamePanels.Dim, a, -1); Span<int> seven = stackalloc int[7]; seven.Fill(-1); (seven[0], seven[1]) = (mine[0], mine[1]); for(var i = 0; i < g.Table.Count && i < 5; i++) seven[2 + i] = g.Table[i]; GamePanels.Text(draw, g.Seats[seat].Folded ? "folded" : CardRules.Called(CardRules.Best(seven)), new(end, y + 8 * k), 14.5f * k, CardHud.CardWarm, a, 1); y += 24 * k; }
            if(chances != null) {
                GamePanels.Text(draw, many > 0 ? "What it may still become" : "It hardly gets any better", new(x, y + 10 * k), 12 * k, GamePanels.Dim, a, -1); y += 24 * k; var shown = 0;
                for(var i = 8; i > (int)CardNow(mine!, g.Table) && shown < many; i--) { if(chances[i] < .005) continue; shown++; GamePanels.Text(draw, CardRules.KindName((CardRules.Hand)i), new(x, y + 6 * k), 12.5f * k, GamePanels.White, a, -1); var from = x + 112 * k; var to = end - 40 * k; draw.AddRectFilled(new(from, y + 3 * k), new(to, y + 9 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .12f * a)), 3 * k); draw.AddRectFilled(new(from, y + 3 * k), new(from + (to - from) * (float)Math.Clamp(chances[i], .02, 1), y + 9 * k), ImGui.GetColorU32(CardHud.CardGood with { W = a }), 3 * k); GamePanels.Text(draw, chances[i] < .01 ? "<1%" : $"{chances[i] * 100:0}%", new(end, y + 6 * k), 12.5f * k, GamePanels.White, a, 1); y += 19 * k; }
                if(many == 0) y += 19 * k;
            }
        }
        // (how long whoever's turn it is still has: gone by, and it's done for them)
        if(timed) { var share = g.Timed ? Math.Clamp(left / g.Secs, 0, 1) : 1; var ink = share < .25f ? CardHud.CardBad : CardHud.CardWarm; GamePanels.Text(draw, who == Games.Cards.CardMe ? "Your turn" : who.Length == 0 ? "Bets close" : Games.Cards.CardNamed(who) + " thinks", new(x, y + 9 * k), 12.5f * k, GamePanels.White, a, -1); GamePanels.Text(draw, g.Timed ? $"{Math.Max(0, (int)MathF.Ceiling(left))} s" : "No limit", new(end, y + 9 * k), 13.5f * k, ink, a, 1); draw.AddRectFilled(new(x, y + 19 * k), new(end, y + 22 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .12f * a)), 2 * k); draw.AddRectFilled(new(x, y + 19 * k), new(x + (end - x) * share, y + 22 * k), ImGui.GetColorU32(ink with { W = a }), 2 * k); }
        if(CardHud.cardPanelView.Pulled(draw, views, view.Pos, view.Size, whole, min, by, true, k0, a, out var over)) Save(); Games.Cards.Buttons.Over(over); if(cardHands && !jack) CardHandsShown(draw, view, mine != null && !g.Seats[seat].Folded ? CardNow(mine, g.Table) : null, k0, a);
    }
    private static CardRules.Hand CardNow(int[] own, IReadOnlyList<int> table) { Span<int> seven = stackalloc int[7]; seven.Fill(-1); (seven[0], seven[1]) = (own[0], own[1]); for(var i = 0; i < table.Count && i < 5; i++) seven[2 + i] = table[i]; return CardRules.KindOf(CardRules.Best(seven)); }
    private double[] CardChances(int[] own, IReadOnlyList<int> table) { var of = string.Join(',', own) + "|" + string.Join(',', table); if(of != cardChancesOf) (cardChancesOf, cardChances) = (of, CardRules.Chances(own, table)); return cardChances; }

    /// <summary>The dealer, you, the others: their cards, what they come to; once it's over, who's won.</summary>
    private void CardJackRows(CardGame g, List<(string Name, List<int> Cards, string Says, Vector4 Ink, bool Now, string Under, long? Up)> rows) {
        if(g.Table.Count == 0) { for(var i = 0; i < g.Seats.Length; i++) if(g.Seats[i] is { There: true } s) rows.Add((Games.Cards.CardNamed(s.Who), s.Hands[0], s.Bets[0] > 0 ? "Bet " + CardRules.Short(s.Bets[0]) : s.Away ? "Sitting out" : "Awaiting bet", s.Bets[0] > 0 ? CardHud.CardWarm : GamePanels.Dim, false, string.Empty, g.Up(i))); return; } var done = g.Stage == CardStage.Pay; rows.Add((Games.Cards.cardIsDealer ? "You deal" : "Dealer", g.Table, CardComesTo(g, g.Table, false), CardRules.Total(g.Table).Total > 21 ? CardHud.CardBad : CardHud.CardWhite, g.Stage == CardStage.Dealer, string.Empty, g.Banked ? g.Bank - g.BankBought : null)); var me = g.SeatOf(Games.Cards.CardMe);
        foreach(var i in Enumerable.Range(0, g.Seats.Length).OrderBy(i => i == me ? -1 : i)) {
            var s = g.Seats[i]; if(!s.In) continue; var two = s.Hands[1].Count > 0;
            for(var h = 0; h < (two ? 2 : 1); h++) { if(s.Hands[h].Count == 0) continue; var says = CardComesTo(g, s.Hands[h], !two); var ink = CardRules.Total(s.Hands[h]).Total > 21 ? CardHud.CardBad : g.Turn == i && g.Which == h ? CardHud.CardWarm : CardHud.CardWhite; if(done && h == 0) (says, ink) = s.Did switch { CardAct.Won => ("wins " + CardRules.Short(s.DidFor), CardHud.CardGood), CardAct.Lost => ("loses " + CardRules.Short(s.DidFor), CardHud.CardBad), CardAct.Even => ("Even", CardHud.CardWhite), _ => (says, ink) }; if(s.Folded) (says, ink) = ("Surrendered", GamePanels.Dim); rows.Add(((i == me ? "You" : Games.Cards.CardNamed(s.Who)) + (two ? h == 0 ? " (1)" : " (2)" : string.Empty), s.Hands[h], says, ink, g.Turn == i && g.Which == h, s.Bets[h] > 0 ? "Bet " + CardRules.Short(s.Bets[h]) : string.Empty, h == 0 ? g.Up(i) : null)); }
        }
    }
    private static string CardComesTo(CardGame g, List<int> cards, bool natural) { var (t, soft) = CardRules.Total(cards); var hidden = cards.Any(c => c < 0); return hidden ? $"{t} + ?" : (natural || cards == g.Table) && CardRules.Natural(cards) ? "Blackjack" : t > 21 ? $"{t} bust" : cards != g.Table && g.Charlies(cards) ? $"{t}, charlie" : soft && t < 21 ? $"{t - 10} or {t}" : t.ToString(); }
    /// <summary>What's played by at that table, in a line.</summary>
    internal static string CardHouse(CardGame g, TableTerms? by = null) => "Dealer draws to 17 \u00b7 " + (g.Splits switch { 1 => "Split pairs only", 2 => "No splitting", _ => "Split equal values" }) + (g.Charlie > 0 ? $". {g.Charlie} cards win" : string.Empty) + (by?.Surrender == true ? " \u00b7 Surrender" : string.Empty) + (by?.Insurance == true ? " \u00b7 Insurance" : string.Empty);

    /// <summary>How it came out for you, big, while the table's paid.</summary>
    internal void CardResult(ImDrawListPtr draw, GameRoom view, CardGame g, float k) {
        var seat = g.SeatOf(Games.Cards.CardMe); var on = g.Stage == CardStage.Pay && (seat >= 0 && g.Seats[seat].In || !Banks(g) && g.Seats.Any(s => s.Did == CardAct.Won)); if(!on) { cardPaidAt = RpClock; return; } var since = (float)(RpClock - cardPaidAt); var a = Games.Cards.Hud.cardIn * Math.Clamp(since * 5, 0, 1) * Math.Clamp(5.5f - since, 0, 1); if(a <= .01f) return;
        string big, small = string.Empty; var ink = CardHud.CardWhite; var s = seat >= 0 ? g.Seats[seat] : null;
        if(!Banks(g)) { var won = g.Seats.Where(o => o.Did == CardAct.Won && o.Won > 0).ToArray(); if(won.Length == 0) return; var me = s is { Did: CardAct.Won, Won: > 0 }; big = me ? "You win " + CardRules.Short(s!.Won) : string.Join(" and ", won.Select(o => Games.Cards.CardNamed(o.Who))) + (won.Length > 1 ? " win " : " wins ") + CardRules.Short(won[0].Won); ink = me ? CardHud.CardGood : CardHud.CardWhite; var one = me ? s! : won[0]; if(one.Hands[0].Count == 2 && one.Hands[0].All(c => c >= 0) && g.Table.Count >= 3) small = CardRules.Called(CardBestOf(one.Hands[0], g.Table)); }
        else {
            var hands = s!.Hands; var bust = g.Kind == CardKind.Blackjack && hands[0].Count > 0 && hands.All(h => h.Count == 0 || CardRules.Total(h).Total > 21); var natural = g.Kind == CardKind.Blackjack && hands[1].Count == 0 && CardRules.Natural(hands[0]); var charlie = g.Kind == CardKind.Blackjack && hands.Any(g.Charlies);
            (big, ink) = s.Did switch { CardAct.Won => ("You win " + CardRules.Short(s.DidFor), CardHud.CardGood), CardAct.Lost or CardAct.Fold => ("You lose " + CardRules.Short(s.DidFor), CardHud.CardBad), CardAct.Even => (g.Kind == CardKind.Blackjack ? "Push" : "Break even", CardHud.CardWhite), _ => (string.Empty, CardHud.CardWhite) }; if(big.Length == 0) return; var his = CardRules.Total(g.Table).Total;
            if(g.Kind == CardKind.Blackjack) small = s.Folded ? "Surrendered: half your bet is back" : natural && s.Did == CardAct.Won ? "Blackjack pays 3 to 2" : charlie && s.Did == CardAct.Won ? $"{g.Charlie} cards and not over" : bust ? "Bust" : CardRules.Natural(g.Table) && !natural ? "Dealer blackjack" : his > 21 ? $"Dealer busts with {his}" : hands[1].Count > 0 ? $"Dealer total   {his}" : $"You  {CardRules.Total(hands[0]).Total}    Dealer  {his}" + (s.Did == CardAct.Even ? "    Bet returned" : string.Empty);
        }
        if(g.Kind == CardKind.Roulette && g.Table.Count > 0)
            small = $"Winning number   {g.Table[0]}  {Wheel.Colour(g.Table[0])}";
        var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .30f);
        GamePanels.Result(draw, mid, view.Size.X * .80f, k, a, big, small,
            ink == CardHud.CardGood ? FontAwesomeIcon.Trophy : ink == CardHud.CardBad ? FontAwesomeIcon.Flag :
            s?.Did == CardAct.Even ? FontAwesomeIcon.Handshake : FontAwesomeIcon.Coins, ink);
        static bool Banks(CardGame g) => g.Kind != CardKind.Poker;
    }
    private double cardPaidAt;
    private static int CardBestOf(IReadOnlyList<int> own, IReadOnlyList<int> table) { Span<int> seven = stackalloc int[7]; seven.Fill(-1); (seven[0], seven[1]) = (own[0], own[1]); for(var i = 0; i < table.Count && i < 5; i++) seven[2 + i] = table[i]; return CardRules.Best(seven); }
    /// <summary>Every hand there is, the best on top; yours lit.</summary>
    private void CardHandsShown(ImDrawListPtr draw, GameRoom view, CardRules.Hand? now, float k0, float a) {
        var whole = new Vector2(330, 44 + CardHud.cardHandList.Length * 39) * k0; var views = config.RpGameViews ??= new(); var (min, by) = CardHud.cardHandsView.Place(views, view.Pos, view.Size, whole, new((config.RpCardPlayers ? 338 : 26) * k0, view.Size.Y * .13f)); var k = k0 * by; GamePanels.Panel(draw, min, whole * by, k, a); GamePanels.Heading(draw, "Hand rankings", min + new Vector2(12, 18) * k, whole.X * by - 24 * k, 14 * k, k, a); var y = min.Y + 34 * k;
        for(var i = 0; i < CardHud.cardHandList.Length; i++) { var (name, what, cards, counts) = CardHud.cardHandList[i]; var lit = now is { } n && (int)n == Math.Min(8, 9 - i) && i != 0; if(lit) draw.AddRectFilled(new(min.X + 5 * k, y), new(min.X + whole.X * by - 5 * k, y + 38 * k), ImGui.GetColorU32(CardHud.CardWarm with { W = .22f * a }), 5 * k); GamePanels.Text(draw, name, new(min.X + 12 * k, y + 12 * k), 13.5f * k, lit ? CardHud.CardWarm : GamePanels.White, a, -1); GamePanels.Text(draw, lit ? "Your hand" : what, new(min.X + 12 * k, y + 27 * k), 11 * k, GamePanels.Dim, a, -1); for(var c = 0; c < 5; c++) CardButtons.CardFace(draw, cards[c], new(min.X + (194 + c * 29) * k, y + 19 * k), 35 * k, a * (c < counts ? 1 : .38f)); y += 39 * k; }
        if(CardHud.cardHandsView.Pulled(draw, views, view.Pos, view.Size, whole, min, by, true, k0, a, out var over)) Save(); Games.Cards.Buttons.Over(over);
    }
}
