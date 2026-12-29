using System;
using System.Collections.Generic;
using System.Linq;

namespace SlappyProps;

/// <summary>What may be done at a blackjack table, and what a round pays.</summary>
internal static class BlackjackRules {
    /// <summary>So many cards and not over: won, whatever the dealer has.</summary>
    internal static bool Charlies(this CardGame g, IReadOnlyList<int> hand) => g.Charlie > 0 && hand.Count >= g.Charlie && CardRules.Total(hand).Total <= 21;
    /// <summary>Whether the dealer has enough to pay them all, that more going in: three to two at worst.</summary>
    internal static bool Covers(this CardGame g, long more) => g.Seats.Sum(s => s.Bets[0] + s.Bets[1]) * 3 / 2 + more * 3 / 2 <= g.Bank;
    internal static bool JackBet(this CardGame g, string who, long much) {
        if(g.Kind != CardKind.Blackjack || g.Stage != CardStage.Bets || g.SeatOf(who) is not (>= 0 and var i)) return false; var s = g.Seats[i]; much = much / g.Small * g.Small;
        if(much != 0 && (much < g.Big || much > g.Top || much > s.Money + s.Bets[0] || !g.Covers(much - s.Bets[0]))) return false;
        s.Money += s.Bets[0] - much; s.Bets[0] = much; s.Does(CardAct.Bet, much); return true;
    }
    internal static bool AllBet(this CardGame g) => g.Seats.Any(s => s.Bets[0] > 0) && g.Seats.All(s => !s.There || s.Away || s.Leaves || s.Gone || s.Bets[0] > 0 || s.Money < g.Big);
    /// <summary>Two each, one of the dealer's face down.</summary>
    internal static bool JackDeal(this CardGame g, Func<int> card) {
        if(!g.Seats.Any(s => s.Bets[0] > 0)) return false; g.BankRound();
        foreach(var s in g.Seats) { s.In = s.Bets[0] > 0; foreach(var h in s.Hands) h.Clear(); s.Done[0] = s.Done[1] = false; s.Won = 0; }
        for(var k = 0; k < 2; k++) { foreach(var s in g.Seats) if(s.In) s.Hands[0].Add(card()); g.Table.Add(card()); }
        g.To(CardStage.Deal); g.NobodysTurn(); return true;
    }
    internal static void JackBegins(this CardGame g, int hidden) {
        // (his other one looked at, if there's a ace or a ten to it: twenty-one, and it's over at once)
        g.To(CardStage.Play); g.NobodysTurn(); var his = new List<int> { g.Table[0], hidden };
        if(CardRules.Natural(his) || g.Seats.All(s => !s.In || CardRules.Natural(s.Hands[0]))) { g.To(CardStage.Dealer); return; }
        foreach(var s in g.Seats) if(s.In && CardRules.Natural(s.Hands[0])) s.Done[0] = true; g.JackNext();
    }
    internal static (bool Double, bool Split) JackChoice(this CardGame g, int i) {
        var s = g.Seats[i]; if(g.Stage != CardStage.Play || g.Turn != i) return default; var h = s.Hands[g.Which]; var more = s.Bets[g.Which];
        return (h.Count == 2 && s.Money >= more && g.Covers(more), g.Which == 0 && h.Count == 2 && s.Hands[1].Count == 0 && h[0] >= 0 && h[1] >= 0 && (g.Splits switch { 1 => CardRules.Rank(h[0]) == CardRules.Rank(h[1]), 2 => false, _ => CardRules.Worth(h[0]) == CardRules.Worth(h[1]) }) && s.Money >= more && g.Covers(more));
    }
    internal static bool JackDo(this CardGame g, string who, CardAct act, Func<int> card) {
        if(g.Stage != CardStage.Play || g.SeatOf(who) != g.Turn || g.Turn < 0) return false; var i = g.Turn; var s = g.Seats[i]; var h = s.Hands[g.Which]; var (twice, split) = g.JackChoice(i);
        switch(act) {
            case CardAct.Hit: h.Add(card()); s.Does(CardAct.Hit); break;
            case CardAct.Stand: s.Done[g.Which] = true; s.Does(CardAct.Stand); break;
            case CardAct.Double: if(!twice) return false; s.Money -= s.Bets[g.Which]; s.Bets[g.Which] *= 2; h.Add(card()); s.Done[g.Which] = true; s.Does(CardAct.Double, s.Bets[g.Which]); break;
            case CardAct.Split:
                if(!split) return false; s.Money -= s.Bets[0]; s.Bets[1] = s.Bets[0]; var aces = CardRules.Rank(h[0]) == 0; s.Hands[1].Add(h[1]); h.RemoveAt(1); h.Add(card()); s.Hands[1].Add(card());
                if(aces) s.Done[0] = s.Done[1] = true; s.Does(CardAct.Split, s.Bets[0]); break;
            default: return false;
        }
        for(var k = 0; k < 2; k++) if(s.Hands[k].Count > 0 && (CardRules.Total(s.Hands[k]).Total >= 21 || g.Charlies(s.Hands[k]))) s.Done[k] = true;
        if(s.Done[g.Which]) g.JackNext(); else g.TurnAnew(); return true;
    }
    /// <summary>Gives up on the first two: half of the bet back, the rest is the bank's. (It looks like a fold, to an older version too)</summary>
    internal static bool JackSurrenders(this CardGame g, string who) {
        var i = g.SeatOf(who); if(!g.MaySurrender(i)) return false; var s = g.Seats[i]; var bet = s.Bets[0]; var back = bet - bet / 2; s.Money += back; g.BankPays(back - bet); s.Bets[0] = 0; (s.Folded, s.Done[0]) = (true, true); s.Does(CardAct.Fold, bet - back); g.JackNext(); return true;
    }
    internal static bool MaySurrender(this CardGame g, int i) => g.Kind == CardKind.Blackjack && g.Stage == CardStage.Play && i >= 0 && g.Turn == i && g.Which == 0 && g.Seats[i] is { Folded: false } s && s.Hands[0].Count == 2 && s.Hands[1].Count == 0;
    /// <summary>What somebody may put beside their bet, the dealer showing an ace: half of it. 0: they can't.</summary>
    internal static long InsuresFor(this CardGame g, int i) => g.Kind == CardKind.Blackjack && i >= 0 && g.Seats[i].In && g.Table.Count > 1 && g.Table[0] >= 0 && CardRules.Rank(g.Table[0]) == 0 ? Math.Min(g.Seats[i].Bets[0] / 2, g.Seats[i].Money) : 0;
    /// <summary>...and what's come of it, straight away: two to one, or it's the bank's.</summary>
    internal static void JackInsured(this CardGame g, int i, bool natural) { var much = g.InsuresFor(i); if(natural) much *= -2; g.Seats[i].Money -= much; g.BankPays(-much); }
    internal static bool JackDealerDraws(this CardGame g) => g.Seats.Any(s => s.In && !s.Folded && (Live(g, s, 0) || Live(g, s, 1))) && CardRules.Total(g.Table).Total < 17;
    private static bool Live(CardGame g, CardSeat s, int k) => s.Hands[k].Count > 0 && CardRules.Total(s.Hands[k]).Total <= 21 && !g.Charlies(s.Hands[k]) && !(k == 0 && s.Hands[1].Count == 0 && CardRules.Natural(s.Hands[0]));
    internal static void JackPay(this CardGame g) {
        var his = CardRules.Total(g.Table).Total; var natural = CardRules.Natural(g.Table);
        foreach(var s in g.Seats) {
            if(!s.In || s.Folded) continue; long back = 0, bet = s.Bets[0] + s.Bets[1];
            for(var k = 0; k < 2; k++) {
                if(s.Hands[k].Count == 0) continue; var b = s.Bets[k]; var t = CardRules.Total(s.Hands[k]).Total; var own = s.Hands[1].Count == 0 && CardRules.Natural(s.Hands[0]);
                back += t > 21 ? 0 : g.Charlies(s.Hands[k]) ? 2 * b : own && !natural ? b + b * 3 / 2 : natural && !own ? 0 : natural || t == his ? b : his > 21 || t > his ? 2 * b : 0;
            }
            s.Money += back; g.BankPays(back - bet); s.Won = back; s.Bets[0] = s.Bets[1] = 0; s.Does(back > bet ? CardAct.Won : back == bet ? CardAct.Even : CardAct.Lost, Math.Abs(back - bet));
        }
        g.To(CardStage.Pay); g.NobodysTurn();
    }
}
