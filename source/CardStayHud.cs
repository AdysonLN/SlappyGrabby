using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>What's asked on the screen when somebody's gone from a card table, or you've come back to one.</summary>
internal sealed class CardStayHud(GameParts parts, GameHub games) : Game(parts, games) {
    // ---- what somebody who'd dropped out owes, or gets: told them as soon as they're about again

    // ---- on the screen

    /// <summary>Under the strip: who's waited for and how long yet - and then what to do about it. Or your way back to your seat.</summary>
    internal void DrawCardStay(ImDrawListPtr draw, GameRoom view, CardTables.CardLive? playing, float k) {
        cardStayLow = 0; DrawCardWaits(draw, view, playing, k); var news = (float)(RpClock - Games.Cards.Stay.cardNewsAt); if(Games.Cards.Stay.cardNews.Length == 0 || news >= 6) return;
        // (under whatever's up already)
        var a = MathF.Min(1, (6 - news) * 2) * MathF.Min(1, news * 5); var wide = GamePanels.Wide(Games.Cards.Stay.cardNews, 14 * k) + 40 * k; if(news < .05f) cardNewsLow = cardStayLow; cardNewsLow += (cardStayLow - cardNewsLow) * (1 - MathF.Exp(-Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f) * 9));
        var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .165f + cardNewsLow * k); GamePanels.Panel(draw, mid - new Vector2(wide, 32 * k) / 2, new(wide, 32 * k), k, a); CardButtons.CardText(draw, Games.Cards.Stay.cardNews, mid, 14 * k, new(1, 1, 1, a));
    }
    internal float cardStayLow { get; private set; } private float cardNewsLow;
    private void DrawCardWaits(ImDrawListPtr draw, GameRoom view, CardTables.CardLive? playing, float k) {
        var now = RpClock; if(playing == null) { cardStay = 0; if(Games.Cards.Stay.cardBackAsk.Length > 0) CardBackPanel(draw, view, k); else if(Games.Cards.Stay.cardRests.Length > 0) CardRestPanel(draw, view, k); return; } var g = playing.Game!; var me = Games.Cards.CardMe; var keeps = playing.Care; CardWait? asks = null, waits = null; var names = string.Empty; var many = 0; var gone = playing.Keep == null && playing.LostAt > 0 && now - playing.LostAt > CardSide.Blink;
        if(gone && playing.Nobody(me, who => Games.Cards.CardThere(who, playing.Key))) { (names, many) = (Games.Cards.CardNamed(keeps?.Keeper is { Length: > 0 } by ? by : g.Host), 1); waits = cardAlone; cardAlone.Till = playing.LostAt + CardStay.CardHeldOn - 2; }
        else if(keeps != null) foreach(var w in keeps.Waits) { if(w.Who == me) continue; if(w.Asked) asks ??= w; else { many++; names += (names.Length > 0 ? " and " : string.Empty) + Games.Cards.CardNamed(w.Who); if(waits == null || w.Till < waits.Till) waits = w; } }
        var on = asks != null || waits != null; cardStay += ((on ? 1 : 0) - cardStay) * (1 - MathF.Exp(-Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f) * 11)); if(!on) { cardTakes = false; return; } var a_ = Games.Cards.Hud.cardIn * SmoothStep(cardStay); cardStayLow = 64; var top = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .165f - (1 - cardStay) * 10 * k);
        if(asks == null) {
            // Waiting for Mira to come back   0:24
            cardTakes = false; var left = Math.Max(0, (int)Math.Ceiling(waits!.Till - now)); var says = $"Waiting for {names} to come back"; var clock = $"{left / 60}:{left % 60:00}"; float size = 15 * k, wide = GamePanels.Wide(says, size) + GamePanels.Wide(clock, 17 * k) + 62 * k, high = 40 * k; var min = top - new Vector2(wide, high) / 2; GamePanels.Panel(draw, min, new(wide, high), k, a_);
            CardButtons.CardText(draw, says, new(min.X + 20 * k, top.Y - 1 * k), size, new(1, 1, 1, a_), -1); CardButtons.CardText(draw, clock, new(min.X + wide - 20 * k, top.Y - 1 * k), 17 * k, CardHud.CardWarm with { W = a_ }, 1); var share = Math.Clamp((float)((waits.Till - now) / CardKeeper.Waits), 0, 1); draw.AddRectFilled(new(min.X + 20 * k, min.Y + high - 6 * k), new(min.X + 20 * k + (wide - 40 * k) * share, min.Y + high - 4 * k), ImGui.GetColorU32(CardHud.CardWarm with { W = .85f * a_ }), k);
            CardButtons.CardText(draw, waits == cardAlone ? "Not everybody here's paired with each other, so nobody can take the table over" : CardStayWhat(g, waits), top + new Vector2(0, high / 2 + 12 * k), 12 * k, CardHud.CardDim with { W = .8f * a_ });
            if(!Games.Cards.cardIsDealer || !g.Banked || g.SeatOf(waits.Who) < 0) return; cardStayLow = 104; var skip = "Skip " + Games.Cards.CardNamed(waits.Who); if(Games.Cards.Buttons.CardPill(draw, skip, top + new Vector2(0, high / 2 + 42 * k), GamePanels.Wide(skip, 14 * k) + 40 * k, k, a_, true, CardHud.CardWarm, 14, 32)) Games.Cards.cardMe?.Want(CardWant.Without, 1, 0, waits.Who); return;
        }
        // they've had their time
        var name = Games.Cards.CardNamed(asks.Who); var seat = g.SeatOf(asks.Who); var bank = asks.Bank; float W = 440 * k, H = (bank ? cardTakes ? 176 : 150 : 132) * k; cardStayLow = H / k + 2; var at = top - new Vector2(W / 2, 20 * k); var mouse = ImGui.GetMousePos(); Games.Cards.Buttons.Over(mouse.X > at.X && mouse.Y > at.Y && mouse.X < at.X + W && mouse.Y < at.Y + H); GamePanels.Panel(draw, at, new(W, H), k, a_);
        CardButtons.CardText(draw, bank ? $"{name} had the bank, and isn't back yet" : $"{name} isn't back yet", at + new Vector2(22 * k, 24 * k), 17 * k, new(1, 1, 1, a_), -1); var y = CardButtons.CardLines(draw, CardStayAsks(g, asks, seat), at + new Vector2(22 * k, 48 * k), W - 44 * k, 12.5f * k, CardHud.CardDim with { W = .85f * a_ });
        var bit = Games.Cards.cardIsDealer ? 6 : g.SeatOf(me); var said = bit < 0 ? 0 : (asks.Goes >> bit & 1) != 0 ? 1 : (asks.Stays >> bit & 1) != 0 ? 2 : 0; if(Games.Cards.cardMe?.Waits(CardWant.Without) == true && said == 0) said = cardStaySaid; var foot = at.Y + H - 26 * k;
        if(bank) {
            var least = CardTables.CardBankLeast(g); var gil = Games.Cards.CardPurse(playing); var can = gil >= least; if(cardTakes) { if(cardTakesBank < least) cardTakesBank = Math.Min(CardTables.CardBankUsual(g), gil); cardTakesBank = Games.Cards.Buttons.CardSlide(draw, 71, new(at.X + W / 2, foot - 36 * k), W - 60 * k, cardTakesBank, least, Math.Max(least, gil), g.Small, k, a_); CardButtons.CardText(draw, "You play with " + CardRules.Full(cardTakesBank), new(at.X + W / 2, foot - 56 * k), 13.5f * k, new(1, 1, 1, a_)); }
            if(Games.Cards.Buttons.CardPill(draw, cardTakes ? "Take the bank" : "I'll be the bank", new(at.X + 104 * k, foot), 164 * k, k, a_, can, CardHud.CardWarm, 14, 32)) { if(!cardTakes) (cardTakes, cardTakesBank) = (true, 0); else { Games.Cards.cardMe?.Want(CardWant.Bank, 0, cardTakesBank); cardTakes = false; } } if(!can) CardHint(new(at.X + 104 * k, foot), 164 * k, $"You need at least {CardRules.Short(least)} on you for that");
            if(Games.Cards.Buttons.CardPill(draw, cardTakes ? "Back" : "Wait longer", new(at.X + W - 80 * k, foot), 116 * k, k, a_, true, said == 2 ? CardHud.CardWarm : CardHud.CardDim, 14, 32)) { if(cardTakes) cardTakes = false; else { cardStaySaid = 2; Games.Cards.cardMe?.Want(CardWant.Without, 0, 0, asks.Who); } } if(!cardTakes) CardButtons.CardText(draw, CardStayVotes(g, asks, now), new(at.X + W / 2 + 24 * k, foot), 11.5f * k, CardHud.CardDim with { W = .8f * a_ });
        } else {
            var go = $"Go on without {name}"; var gw = MathF.Max(164 * k, GamePanels.Wide(go, 14 * k) + 40 * k); if(Games.Cards.Buttons.CardPill(draw, go, new(at.X + 22 * k + gw / 2, foot), gw, k, a_, true, said == 1 ? CardHud.CardGood : CardHud.CardWarm, 14, 32)) { cardStaySaid = 1; Games.Cards.cardMe?.Want(CardWant.Without, 1, 0, asks.Who); }
            if(Games.Cards.Buttons.CardPill(draw, "Wait longer", new(at.X + W - 80 * k, foot), 116 * k, k, a_, true, said == 2 ? CardHud.CardGood : CardHud.CardDim, 14, 32)) { cardStaySaid = 2; Games.Cards.cardMe?.Want(CardWant.Without, 0, 0, asks.Who); } CardButtons.CardText(draw, CardStayVotes(g, asks, now), new((at.X + 22 * k + gw + at.X + W - 138 * k) / 2, foot), 11.5f * k, CardHud.CardDim with { W = .8f * a_ });
        }
        void CardHint(Vector2 on_, float wide, string what) { var m = ImGui.GetMousePos(); if(MathF.Abs(m.X - on_.X) < wide / 2 && MathF.Abs(m.Y - on_.Y) < 16 * k) GamePanels.Hint(what, on_ + new Vector2(0, 32 * k), a_, k); }
    }
    private float cardStay; private int cardStaySaid; private bool cardTakes; private long cardTakesBank; private readonly CardWait cardAlone = new();
    internal static string CardStayWhat(CardGame g, CardWait w) => w.Bank ? "It's their bank, so it all stands still" : g.Kind == CardKind.Poker ? "Then it goes on without them. Their seat and chips stay theirs" : w.Again > 0 ? "Everything of theirs stays where it is" : "Their seat, chips and cards stay theirs";
    internal static string CardStayVotes(CardGame g, CardWait w, double now) { int here = (g.Hosted || ((w.Goes | w.Stays) >> 6 & 1) != 0) && w.Who != g.Host ? 1 : 0; foreach(var s in g.Seats) if(s is { There: true, Gone: false, Leaves: false }) here++; var goes = BitOperations.PopCount((uint)w.Goes); var stays = BitOperations.PopCount((uint)w.Stays); return w.Bank ? stays > 0 ? $"{stays} of {here} would wait" : string.Empty : goes > 0 ? $"{goes} of {here} go on" : stays > 0 ? $"{stays} of {here} would wait" : $"goes on in {Math.Max(0, (int)Math.Ceiling(w.Till - now))} s"; }
    /// <summary>What it'd mean to go on.</summary>
    internal static string CardStayAsks(CardGame g, CardWait w, int seat) {
        if(w.Bank) return "One of you can be the bank from here. What it came to so far gets written down, and you play on with what's in front of you."; if(seat < 0) return "Going on, the table deals by itself until they're back."; var s = g.Seats[seat]; var has = CardRules.Short(s.Money);
        return g.Kind == CardKind.Poker && s.Plays && s.Money == 0 && g.Stage < CardStage.Show ? "They're all in: this hand's played out with them in it, and what they win is theirs. The next ones are without them." : g.Kind == CardKind.Poker && s.Plays ? $"Going on folds this hand for them. Their seat and {has} stay theirs." : g.Kind == CardKind.Blackjack && s.In && g.Stage is CardStage.Play ? $"Going on, they stand with what they have. Their seat and {has} stay theirs." : $"Going on, the next ones are without them. Their seat and {has} stay theirs.";
    }
    /// <summary>On a break: small, out of the way of whatever else you're at.   On a break   4.2m in chips   [Sit back down] [Settle up]</summary>
    private void CardRestPanel(ImDrawListPtr draw, GameRoom view, float k) {
        if(!Games.Cards.cardLives.TryGetValue(Games.Cards.Stay.cardRests, out var live) || live.Game is not { Closed: false } g || live.Seen != renderFrame || live.Off > 14 || g.SeatOf(Games.Cards.CardMe) is not (>= 0 and var seat)) return; var near = live.Off <= CardTables.CardJoins + 2;
        var says = "On a break"; var chips = CardRules.Short(g.Seats[seat].Money) + " in chips"; var back = near ? "Sit back down" : "Come closer to sit"; float bw = GamePanels.Wide(back, 13 * k) + 28 * k, sw = GamePanels.Wide("Settle up", 13 * k) + 28 * k, tw = GamePanels.Wide(says, 14 * k), cw = GamePanels.Wide(chips, 13 * k), wide = tw + cw + bw + sw + 68 * k, high = 40 * k; cardStayLow = 48;
        var mid = view.Pos + new Vector2(view.Size.X / 2, view.Size.Y * .165f); var min = mid - new Vector2(wide, high) / 2; var mouse = ImGui.GetMousePos(); Games.Cards.Buttons.Over(mouse.X > min.X && mouse.Y > min.Y && mouse.X < min.X + wide && mouse.Y < min.Y + high); GamePanels.Panel(draw, min, new(wide, high), k, 1);
        var x = min.X + 16 * k; CardButtons.CardText(draw, says, new(x, mid.Y), 14 * k, CardHud.CardWhite, -1); x += tw + 14 * k; CardButtons.CardText(draw, chips, new(x, mid.Y), 13 * k, CardHud.CardDim, -1); x += cw + 18 * k;
        if(Games.Cards.Buttons.CardPill(draw, back, new(x + bw / 2, mid.Y), bw, k, 1, near, CardHud.CardWarm, 13, 28)) Games.Cards.Stay.CardSitsAgain(live, seat); x += bw + 8 * k; if(Games.Cards.Buttons.CardPill(draw, "Settle up", new(x + sw / 2, mid.Y), sw, k, 1, true, CardHud.CardDim, 13, 28)) Games.Cards.Stay.CardRestEnds(live);
    }
    private void CardBackPanel(ImDrawListPtr draw, GameRoom view, float k) {
        if(!Games.Cards.cardLives.TryGetValue(Games.Cards.Stay.cardBackAsk, out var live) || live.Game is not { Closed: false } g || live.Seen != renderFrame) return; float W = 400 * k, H = 116 * k; cardStayLow = 118; var at = view.Pos + new Vector2((view.Size.X - W) / 2, view.Size.Y * .165f - 20 * k); var mouse = ImGui.GetMousePos(); Games.Cards.Buttons.Over(mouse.X > at.X && mouse.Y > at.Y && mouse.X < at.X + W && mouse.Y < at.Y + H); GamePanels.Panel(draw, at, new(W, H), k, 1); var foot = at.Y + H - 26 * k; var seat = g.SeatOf(Games.Cards.CardMe);
        if(Games.Cards.Stay.cardBankAsk) {
            CardButtons.CardText(draw, $"{Games.Cards.CardNamed(g.Host)} has your bank now", at + new Vector2(22 * k, 24 * k), 17 * k, CardHud.CardWhite, -1); CardButtons.CardText(draw, "You can have it back after this round.", at + new Vector2(22 * k, 50 * k), 12.5f * k, CardHud.CardDim with { W = .85f }, -1); var least = CardTables.CardBankLeast(g); var gil = Games.Cards.CardPurse(live);
            if(Games.Cards.Buttons.CardPill(draw, "Take it back", new(at.X + 92 * k, foot), 140 * k, k, 1, gil >= least, CardHud.CardWarm, 14, 32)) { Games.Cards.CardYou().Want(CardWant.Bank, 0, Math.Min(gil, config.RpCardBank > 0 ? Math.Max(config.RpCardBank, least) : CardTables.CardBankUsual(g))); Games.Cards.CardGoesFrom(live.Key); Games.Cards.Stay.CardLeavesBank(live, g); }
            if(Games.Cards.Buttons.CardPill(draw, $"Leave it with {Games.Cards.CardNamed(g.Host)}", new(at.X + W - 112 * k, foot), 180 * k, k, 1, true, CardHud.CardDim, 13, 32)) { Games.Cards.Stay.CardLeavesBank(live, g); } return;
        }
        if(seat < 0) { Games.Cards.Stay.CardAsksNoMore(); return; } CardButtons.CardText(draw, "Your seat's still yours", at + new Vector2(22 * k, 24 * k), 17 * k, CardHud.CardWhite, -1); CardButtons.CardText(draw, $"{CardRules.Short(g.Seats[seat].Money)} in front of you, just as you left it.", at + new Vector2(22 * k, 50 * k), 12.5f * k, CardHud.CardDim with { W = .85f }, -1);
        if(Games.Cards.Buttons.CardPill(draw, "Sit back down", new(at.X + 98 * k, foot), 152 * k, k, 1, live.Off <= CardTables.CardJoins + 2, CardHud.CardWarm, 14, 32)) Games.Cards.Stay.CardSitsAgain(live, seat); if(live.Off > CardTables.CardJoins + 2) CardButtons.CardText(draw, "Come up to the table", new(at.X + W / 2 + 4 * k, foot), 11.5f * k, CardHud.CardDim);
        if(Games.Cards.Buttons.CardPill(draw, "Settle up", new(at.X + W - 76 * k, foot), 108 * k, k, 1, true, CardHud.CardDim, 14, 32)) Games.Cards.Stay.CardRestEnds(live);
    }
}
