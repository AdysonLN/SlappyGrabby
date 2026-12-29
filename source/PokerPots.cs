using System;
using System.Collections.Generic;
using System.Linq;

namespace SlappyProps;

/// <summary>The middle of a poker table: which pots there are, and whose they come to be.</summary>
internal static class PokerPots {
    internal readonly record struct Pots(long Much, int[] For);
    /// <summary>The middle, and what's beside it: each for those who put in enough for it.</summary>
    internal static List<Pots> PotsNow(this CardGame g) {
        var list = new List<Pots>(); long under = 0;
        foreach(var level in g.Seats.Where(s => s.Plays && s.Put > 0).Select(s => s.Put).Distinct().OrderBy(v => v)) {
            var much = g.Seats.Sum(s => Math.Clamp(s.Put - under, 0, level - under)); var whose = Enumerable.Range(0, g.Seats.Length).Where(i => g.Seats[i].Plays && g.Seats[i].Put >= level).ToArray();
            if(list.Count > 0 && list[^1].For.SequenceEqual(whose)) list[^1] = new(list[^1].Much + much, whose); else if(much > 0) list.Add(new(much, whose)); under = level;
        }
        // (more than any of them has in it, from somebody who folded since: with the last one)
        var rest = g.Seats.Sum(s => Math.Max(0, s.Put - under)); if(rest > 0 && list.Count > 0) list[^1] = list[^1] with { Much = list[^1].Much + rest };
        // (all of it from those who folded or left: the one who's still in it hadn't put in anything yet)
        if(rest > 0 && list.Count == 0 && g.Seats.Any(s => s.Plays)) list.Add(new(rest, Enumerable.Range(0, g.Seats.Length).Where(i => g.Seats[i].Plays).ToArray()));
        return list;
    }
    /// <summary>Whose it is: all of it to the only one left, or each pot to its best hand. What doesn't divide goes to the first left of the button.</summary>
    internal static void PokerPay(this CardGame g) {
        if(!g.Seats.Any(s => s.Plays)) { g.PokerVoid(); return; }   // (nobody's left in it: back to where it came from)
        var alone = g.Seats.Count(s => s.Plays) == 1; Span<int> seven = stackalloc int[7]; var best = new int[g.Seats.Length];
        for(var i = 0; i < g.Seats.Length; i++) if(g.Seats[i].Plays && !alone) { seven.Fill(CardRules.Hidden); for(var k = 0; k < 2; k++) seven[k] = g.Seats[i].Hands[0][k]; for(var k = 0; k < g.Table.Count && k < 5; k++) seven[2 + k] = g.Table[k]; best[i] = CardRules.Best(seven); }
        foreach(var pot in g.PotsNow()) {
            var top = pot.For.Max(i => best[i]); var win = pot.For.Where(i => best[i] == top).OrderBy(i => (i - g.Button - 1 + 2 * g.Seats.Length) % g.Seats.Length).ToArray();
            var each = pot.Much / win.Length / g.Small * g.Small; var left = pot.Much - each * win.Length;
            foreach(var i in win) { var one = Math.Min(left, g.Small); if(i == win[^1]) one = left; g.Seats[i].Won += each + one; left -= one; }
        }
        foreach(var s in g.Seats) { if(!s.In) continue; s.Money += s.Won; s.Put = 0; if(s.Won > 0) s.Does(CardAct.Won, s.Won); }
        g.To(CardStage.Pay); g.NobodysTurn();
    }
    /// <summary>All of it back to where it came from: somebody's gone, and with them the way to the cards.</summary>
    internal static void PokerVoid(this CardGame g) { foreach(var s in g.Seats) { s.Money += s.Put; s.Put = s.Bet = 0; } g.To(CardStage.Pay); g.NobodysTurn(); }
}
