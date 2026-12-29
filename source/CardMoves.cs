using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>What you do when it's your turn at a card table: the bets, the cards you ask for, the dealer's buttons.</summary>
internal sealed class CardMoves(GameParts parts, GameHub games) : Game(parts, games) {
    internal bool cardPeekHover { get; private set; } 
    private long cardTo, cardBetting; private int cardToFor = -1; 
    private float cardBar; 
    private (Vector2 Min, Vector2 Max) cardActsBox; 
    internal bool CardThinks(CardGame g, out string who, out float left) {
        who = string.Empty; left = 0; if(g.Turn < 0 || cardTurnFor != g.TurnNo || g.Stage is >= CardStage.Show and not CardStage.Play) return false; who = g.Seats[g.Turn].Who; left = g.Secs - (float)(RpClock - cardTurnAt); return true;
    }
    internal int cardTurnFor { get; private set; } = -1; internal double cardTurnAt { get; private set; }
    internal void CardTurnIs(CardGame g, double now) { if(g.Turn >= 0 && cardTurnFor != g.TurnNo) (cardTurnFor, cardTurnAt) = (g.TurnNo, now); }
    internal void CardPeeksNot() => cardPeekHover = false;
    internal static long CardTopUp(CardGame g, CardSeat s) => Math.Max(g.Small, Math.Min(g.Most > 0 ? g.Most - s.Money : g.Min, Math.Max(g.Min, 0)));

    /// <summary>Your cards, and what there's for you to do.</summary>
    internal void CardActs(ImDrawListPtr draw, GameRoom view, CardTables.CardLive live, float k) {
        var views = config.RpGameViews ??= new(); if(live.Game!.Kind != CardKind.Roulette || Games.Cards.cardIsDealer) k *= GameWindowTools.Scale(views, "cardacts");
        var mid = CardHud.cardActsSpot.Place(views, view, view.Pos + new Vector2(view.Size.X / 2, view.Size.Y - 168 * k), new Vector2(-285, -40) * k, new Vector2(275, 100) * k); Games.Cards.Buttons.ButtonNone(); cardActsBox = default; CardActsAt(draw, view, live, mid, k);
        // (pulled about by whatever of it isn't a button)
        if(cardActsBox == default && !CardHud.cardActsSpot.Held) return; if(CardHud.cardActsSpot.Pulled(views, view, mid, cardActsBox.Min, cardActsBox.Max, !Games.Cards.Buttons.cardButton && Games.Cards.Buttons.cardHeldSlider == 0, out var over) && CardHud.cardActsSpot.Moved) Save(); Games.Cards.Buttons.Over(over);
    }
    private void CardActsAt(ImDrawListPtr draw, GameRoom view, CardTables.CardLive live, Vector2 mid, float k) {
        var g = live.Game!; var a = Games.Cards.Hud.cardIn; var seat = g.SeatOf(Games.Cards.CardMe); if(Games.Cards.cardIsDealer) { if(!g.AutomaticWheel) CardDeals(draw, live, mid, k, a); CardSkips(draw, g, mid, k, a); return; } if(seat < 0) return; var s = g.Seats[seat]; var turn = g.Turn == seat && !(Games.Cards.cardMe?.Waits(CardWant.Do) ?? false); cardBar += ((turn || g.Kind == CardKind.Blackjack && g.Stage == CardStage.Bets ? 1 : 0) - cardBar) * .25f;
        if(s.Away) { if(Games.Cards.Buttons.CardPill(draw, "Resume", mid + new Vector2(0, 40 * k), 120 * k, k, a, true, CardHud.CardWarm, 15, 34)) Games.Cards.cardMe?.Want(CardWant.Away, 0); return; }
        if(s.Money < g.Big && g.Quiet && !s.In | g.Stage == CardStage.Bets && s.Bets[0] == 0) { CardButtons.CardText(draw, "Not enough chips", mid + new Vector2(0, 8 * k), 14 * k, new(1, 1, 1, a)); var more = CardTopUp(g, s); if(Games.Cards.Buttons.CardPill(draw, "Bring " + CardRules.Short(more) + " more", mid + new Vector2(0, 40 * k), 190 * k, k, a, Games.Cards.CardPurse(live) - s.Bought + s.Money >= more, CardHud.CardWarm, 15, 34)) Games.Cards.cardMe?.Want(CardWant.More, more); return; }
        if(g.Kind == CardKind.Roulette) { if(Games.Cards.CardItem(Games.Cards.cardMine) is not { } on) return; Games.Cards.Wheel.DrawWheel(draw, view, live, g, s, seat, on, k, a);
            if(CardHud.wheelView.Pulled(draw, config.RpGameViews!, view.Pos, view.Size, Games.Cards.Wheel.wheelBox.Whole, Games.Cards.Wheel.wheelBox.Min, Games.Cards.Wheel.wheelBox.By, !Games.Cards.Buttons.cardButton && !Games.Cards.Wheel.wheelBox.Field, k, a, out var pulls, Games.Cards.Wheel.wheelBox.Drawn)) Save(); Games.Cards.Buttons.Over(pulls); return; }
        if(g.Kind == CardKind.Poker) CardPoker(draw, live, g, s, seat, mid, turn, k, a); else CardJack(draw, live, g, s, seat, mid, turn, k, a);
    }
    private void CardPoker(ImDrawListPtr draw, CardTables.CardLive live, CardGame g, CardSeat s, int seat, Vector2 mid, bool turn, float k, float a) {
        var mine = live.Heard != null ? Games.Cards.cardMe?.Cards(live.Heard) : null; if(!s.In || g.Stage is CardStage.Open or CardStage.Shuffle) return; var high = 92 * k; var left = mid + new Vector2(-196 * k, 28 * k); var dim = s.Folded ? .45f : 1; Games.Cards.Buttons.CardHit(left, new Vector2(74, 52) * k, false, out var peeks); cardPeekHover = peeks && s.Plays; cardActsBox = (left - new Vector2(72, 54) * k, mid + new Vector2(240, 76) * k);
        for(var i = 0; i < 2; i++) CardButtons.CardFace(draw, mine?[i] ?? -1, left + new Vector2((i * 2 - 1) * 33 * k, i * 2 * k), high, a * dim, (i * 2 - 1) * .05f);
        var x = mid.X - 104 * k; var called = string.Empty; if(mine != null) { Span<int> seven = stackalloc int[7]; seven.Fill(-1); (seven[0], seven[1]) = (mine[0], mine[1]); for(var i = 0; i < g.Table.Count && i < 5; i++) seven[2 + i] = g.Table[i]; called = CardRules.Called(CardRules.Best(seven)); }
        CardButtons.CardShade(draw, new(x - 14 * k, mid.Y - 24 * k), new(x + 344 * k, mid.Y + (turn ? 70 : 30) * k), k, a);
        CardButtons.CardText(draw, s.Folded ? "Folded" : called, new(x, mid.Y - 8 * k), 16 * k, new(1, 1, 1, a), -1); if(g.Pot > 0) CardButtons.CardText(draw, "Pot " + CardRules.Short(g.Pot), new(x + 330 * k, mid.Y - 8 * k), 13 * k, CardHud.CardDim with { W = .8f * a }, 1); if(!turn) { if(g.Betting && g.Turn >= 0 && !s.Folded) CardButtons.CardText(draw, Games.Cards.CardNamed(g.Seats[g.Turn].Who) + (g.Turn == seat ? "..." : "'s turn"), new(x, mid.Y + 16 * k), 13 * k, CardHud.CardDim with { W = .8f * a }, -1); return; }
        var c = g.Choice(seat); if(cardToFor != g.TurnNo) { cardToFor = g.TurnNo; cardTo = Math.Clamp(CardButtons.CardStep_(g.High > 0 ? g.High * 2 + (g.Pot - g.High) / 2 : g.Pot * 2 / 3, g.Small, c.Least, c.Most), c.Least, c.Most); } cardTo = Math.Clamp(cardTo, c.Least, c.Most); var y = mid.Y + 22 * k; var b = a * cardBar;
        if(Games.Cards.Buttons.CardPill(draw, "Fold", new(x + 40 * k, y), 80 * k, k, b, true, CardHud.CardDim, 15, 34)) Games.Cards.cardMe!.Do(g, CardAct.Fold); if(Games.Cards.Buttons.CardPill(draw, c.Call <= 0 ? "Check" : c.Call >= s.Money ? "All in " + CardRules.Short(c.Call) : "Call " + CardRules.Short(c.Call), new(x + 146 * k, y), 122 * k, k, b, true, CardHud.CardWhite, 15, 34)) Games.Cards.cardMe!.Do(g, CardAct.Call);
        if(!c.Can) return; var all = cardTo >= c.Most; if(Games.Cards.Buttons.CardPill(draw, all ? "All in " + CardRules.Short(c.Most) : (g.High > 0 ? "Raise to " : "Bet ") + CardRules.Short(cardTo), new(x + 270 * k, y), 120 * k, k, b, true, CardHud.CardWarm, 15, 34)) Games.Cards.cardMe!.Do(g, all ? CardAct.AllIn : CardAct.Raise, cardTo);
        y += 31 * k; if(c.Most > c.Least) cardTo = Games.Cards.Buttons.CardSlide(draw, 77, new(x + 216 * k, y), 220 * k, cardTo, c.Least, c.Most, g.Small, k, b); long To(double pots) => Math.Clamp(CardButtons.CardStep_(g.High + (long)((g.Pot + c.Call) * pots), g.Small, c.Least, c.Most), c.Least, c.Most); var bx = x + 22 * k; foreach(var (says, to) in new[] { ("½ pot", To(.5)), ("Pot", To(1)) }) { var w = says.Length > 3 ? 48 : 36; if(Games.Cards.Buttons.CardPill(draw, says, new(bx, y), w * k, k, b, true, cardTo == to ? CardHud.CardWarm : CardHud.CardDim, 11.5f, 22)) cardTo = to; bx += 44 * k; }
        CardTime(draw, new(x, mid.Y + 42 * k), g, k, b);
    }
    private void CardTime(ImDrawListPtr draw, Vector2 at, CardGame g, float k, float a) { if(!g.Timed || cardTurnFor != g.TurnNo) return; var left = g.Secs - (float)(RpClock - cardTurnAt); CardButtons.CardText(draw, Math.Max(0, (int)MathF.Ceiling(left)) + " s", at + new Vector2(330 * k + 16 * k, -20 * k), 15 * k, (left < 6 ? CardHud.CardBad : CardHud.CardWarm) with { W = a }); }
    private void CardJack(ImDrawListPtr draw, CardTables.CardLive live, CardGame g, CardSeat s, int seat, Vector2 mid, bool turn, float k, float a) {
        if(g.Stage == CardStage.Bets) {
            var has = s.Bets[0]; var top = Math.Min(g.Top, s.Money + has); if(cardBetting <= 0) cardBetting = g.Big; cardBetting = Math.Clamp(cardBetting, g.Big, Math.Max(g.Big, top)); cardActsBox = (mid + new Vector2(-152, -26) * k, mid + new Vector2(152, 72) * k); CardButtons.CardShade(draw, mid + new Vector2(-152 * k, -26 * k), mid + new Vector2(152 * k, 72 * k), k, a); CardButtons.CardText(draw, has > 0 ? "You bet " + CardRules.Short(has) : "Your bet", mid + new Vector2(0, -8 * k), 16 * k, new(1, 1, 1, a)); cardBetting = Games.Cards.Buttons.CardSlide(draw, 78, mid + new Vector2(0, 16 * k), 260 * k, cardBetting, g.Big, top, g.Small, k, a);
            if(Games.Cards.Buttons.CardPill(draw, (has > 0 ? "Change to " : "Bet ") + CardRules.Short(cardBetting), mid + new Vector2(has > 0 ? -58 * k : 0, 48 * k), 150 * k, k, a, cardBetting != has, CardHud.CardWarm, 15, 34)) Games.Cards.cardMe!.Want(CardWant.Bet, 0, cardBetting); if(has > 0 && Games.Cards.Buttons.CardPill(draw, "Take it back", mid + new Vector2(82 * k, 48 * k), 116 * k, k, a, true, CardHud.CardDim, 14, 34)) Games.Cards.cardMe!.Want(CardWant.Bet, 0, 0); return;
        }
        if(!s.In) return; if(Games.Cards.ExtrasHud.DrawInsure(draw, live, g, seat, mid, k, a)) { cardActsBox = (mid + new Vector2(-152, -26) * k, mid + new Vector2(152, 72) * k); return; } var h = Math.Clamp(g.Which, 0, 1); if(g.Turn != seat) h = 0; var cards = s.Hands[h]; if(cards.Count == 0) return; var left = mid + new Vector2(-(96 + 11 * cards.Count) * k - 90 * k, 28 * k); for(var i = 0; i < cards.Count; i++) CardButtons.CardFace(draw, cards[i], left + new Vector2(i * 30 * k, 0), 86 * k, a, 0);
        var x = left.X + (cards.Count * 30 + 24) * k; var gives = turn && live.Care?.Extras.Terms.Surrender == true && g.MaySurrender(seat); var end = (gives ? 256 : 214) * k; cardActsBox = (left - new Vector2(34, 50) * k, new(x + end, mid.Y + 76 * k)); CardButtons.CardShade(draw, new(x - 14 * k, mid.Y - 26 * k), new(x + end, mid.Y + (turn && g.Stage == CardStage.Play ? 76 : 14) * k), k, a); var (t, soft) = CardRules.Total(cards); CardButtons.CardText(draw, CardRules.Natural(cards) && s.Hands[1].Count == 0 ? "Blackjack" : t > 21 ? $"{t}, too many" : soft && t < 21 ? $"{t - 10} or {t}" : t.ToString(), new(x, mid.Y - 8 * k), 18 * k, new(1, 1, 1, a), -1); if(s.Hands[1].Count > 0) CardButtons.CardText(draw, h == 0 ? "first of two" : "second of two", new(x + 200 * k, mid.Y - 8 * k), 12 * k, CardHud.CardDim with { W = .75f * a }, 1); if(!turn || g.Stage != CardStage.Play) return;
        var (twice, split) = g.JackChoice(seat); var y = mid.Y + 22 * k; var b = a * cardBar; if(Games.Cards.Buttons.CardPill(draw, "Hit", new(x + 36 * k, y), 72 * k, k, b, true, CardHud.CardWarm, 15, 34)) Games.Cards.cardMe!.Do(g, CardAct.Hit); if(Games.Cards.Buttons.CardPill(draw, "Stand", new(x + 116 * k, y), 80 * k, k, b, true, CardHud.CardWhite, 15, 34)) Games.Cards.cardMe!.Do(g, CardAct.Stand); if(gives && Games.Cards.Buttons.CardPill(draw, "Surrender", new(x + 206 * k, y), 88 * k, k, b, true, CardHud.CardDim, 13, 27)) Games.Cards.cardMe!.Do(g, CardAct.Fold); y += 35 * k; if(twice && Games.Cards.Buttons.CardPill(draw, "Double, +" + CardRules.Short(s.Bets[h]), new(x + 66 * k, y), 132 * k, k, b, true, CardHud.CardDim, 13, 27)) Games.Cards.cardMe!.Do(g, CardAct.Double); if(split && Games.Cards.Buttons.CardPill(draw, "Split", new(x + 172 * k, y), 70 * k, k, b, true, CardHud.CardDim, 13, 27)) Games.Cards.cardMe!.Do(g, CardAct.Split); CardTime(draw, new(x - 150 * k, mid.Y + 12 * k), g, k, b);
    }
    /// <summary>The dealer's: on without whoever's turn it is, once that's taken as long as the shortest turn there is. (Somebody who's gone: under who's waited for)</summary>
    private void CardSkips(ImDrawListPtr draw, CardGame g, Vector2 mid, float k, float a) {
        if(g.Kind != CardKind.Blackjack || !CardThinks(g, out var who, out _) || RpClock - cardTurnAt < CardGame.LeastSeconds || g.Seats[g.Turn].Gone) return; cardActsBox = (mid + new Vector2(-130, 6) * k, mid + new Vector2(130, 72) * k); var says = "Skip " + Games.Cards.CardNamed(who);
        if(Games.Cards.Buttons.CardPill(draw, says, mid + new Vector2(0, 34 * k), GamePanels.Wide(says, 16 * k) + 50 * k, k, a, true, CardHud.CardWarm, 16, 38)) Games.Cards.cardMe?.Want(CardWant.Without, 1, 0, who); CardButtons.CardText(draw, "They stand, and sit out until they're back", mid + new Vector2(0, 62 * k), 11.5f * k, CardHud.CardDim with { W = .6f * a });
    }
    /// <summary>The dealer's: on with it. (It goes on by itself after a while.)</summary>
    private void CardDeals(ImDrawListPtr draw, CardTables.CardLive live, Vector2 mid, float k, float a) {
        var g = live.Game!; if(live.Keep is not { } keep || !keep.Asks(RpClock)) return;
        if(g.Kind == CardKind.Blackjack && g.Stage == CardStage.Bets) {
            var min = mid + new Vector2(-110, -6) * k;
            var size = new Vector2(220, 96) * k;
            cardActsBox = (min, min + size);
            GamePanels.Panel(draw, min, size, k, a);
            if(Games.Cards.Buttons.CardPill(draw, "Deal", mid + new Vector2(0, 30) * k, 196 * k, k, a, true, Look.Teal, 19, 52))
                Games.Cards.cardMe?.Want(CardWant.Deal);
            var left = keep.Left(RpClock);
            var ink = left <= 5 ? CardHud.CardWarm : CardHud.CardDim;
            GamePanels.Text(draw, Games.Cards.Hud.tableStatus.DealCountdown(left), mid + new Vector2(0, 72) * k, 13 * k, ink, a);
            return;
        }
        cardActsBox = (mid + new Vector2(-100, 6) * k, mid + new Vector2(100, 72) * k); var says = g.Banked && g.Stage == CardStage.Pay ? "Next round" : g.Kind == CardKind.Roulette ? "Spin it" : g.Stage switch { CardStage.First => "Deal the flop", CardStage.Flop => "Deal the turn", CardStage.Turn => "Deal the river", CardStage.River => "Show the cards", _ => "Next hand" }; if(Games.Cards.Buttons.CardPill(draw, says, mid + new Vector2(0, 34 * k), GamePanels.Wide(says, 16 * k) + 50 * k, k, a, true, CardHud.CardWarm, 16, 38)) Games.Cards.cardMe?.Want(CardWant.Deal); if(g.Kind == CardKind.Poker || g.Stage == CardStage.Pay ? live.Care?.Extras.Terms.Pace != CardPace.Dealer : g.Timed) CardButtons.CardText(draw, "or it goes on by itself", mid + new Vector2(0, 62 * k), 11.5f * k, CardHud.CardDim with { W = .6f * a });
    }
}
