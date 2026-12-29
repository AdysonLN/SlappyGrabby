using System;
using System.Collections.Generic;
using System.Linq;

namespace SlappyProps;

// Roulette, as everybody at the table sees it: who's bet how much on what, which number came, who's got what for it. Played against whoever put the table up.
/// <summary>What may be bet at a roulette table, and what a number pays.</summary>
internal static class RouletteRules {
    /// <summary>The most there may be on that: as much on every number there is, whatever it's on.</summary>
    internal static long MostOn(this CardGame g, int spot) => g.Top * Wheel.Spots[spot].On.Length;
    /// <summary>The most the bank would have to put in, whichever number comes, with those bets of one of them instead of what they have.</summary>
    internal static long WorstOf(this CardGame g, int seat, IReadOnlyList<WheelBet>? own) {
        Span<long> back = stackalloc long[Wheel.Numbers]; back.Clear(); long all = 0; var seats = g.Seats;
        for(var i = 0; i < seats.Length; i++) { var l = i == seat && own != null ? own : seats[i].Lays; for(var k = 0; k < l.Count; k++) { var b = l[k]; all += b.Much; var s = Wheel.Spots[b.On]; foreach(var n in s.On) back[n] += b.Much * (s.Pays + 1); } }
        long worst = 0; foreach(var b in back) worst = Math.Max(worst, b - all); return worst;
    }
    /// <summary>Whether those bets can be made: known, not too many, enough and not too much on each, theirs to put down, for the bank to pay. What's wrong with them, else null.</summary>
    internal static string? WheelWrong(this CardGame g, int seat, IReadOnlyList<WheelBet> lays) {
        if(g.Kind != CardKind.Roulette || g.Stage != CardStage.Bets || seat < 0 || !g.Seats[seat].There) return "No more bets."; if(lays.Count > Wheel.SpotsEach) return $"{Wheel.SpotsEach} bets at most."; long sum = 0; var on = new HashSet<int>();
        foreach(var b in lays) {
            if(b.On < 0 || b.On >= Wheel.Spots.Length || !on.Add(b.On) || b.Much <= 0 || b.Much % g.Small != 0) return "That's no bet."; if(b.Much < g.Big) return $"{CardRules.Short(g.Big)} at least."; if(b.Much > g.MostOn(b.On)) return $"{CardRules.Short(g.MostOn(b.On))} at most on that."; sum += b.Much;
        }
        if(sum > g.Seats[seat].Money + g.Seats[seat].Bets[0]) return "You don't have that much in front of you."; if(g.WorstOf(seat, lays) > g.Bank) return "The bank couldn't pay that."; return null;
    }
    /// <summary>All somebody's bet, instead of what they had.</summary>
    internal static bool WheelLay(this CardGame g, string who, IReadOnlyList<WheelBet> lays, bool ready) {
        var i = g.SeatOf(who); if(g.WheelWrong(i, lays) != null) return false; var s = g.Seats[i]; long sum = 0; foreach(var b in lays) sum += b.Much; var more = sum > s.Bets[0]; var same = s.Lays.SequenceEqual(lays); if(same && s.Done[0] == ready) return true;
        s.Money += s.Bets[0] - sum; s.Bets[0] = sum; s.Done[0] = ready; if(!same) { s.Lays.Clear(); s.Lays.AddRange(lays); if(more) s.Does(CardAct.Bet, sum); } return true;
    }
    /// <summary>Everybody who's there has said that's all.</summary>
    internal static bool AllLaid(this CardGame g) => g.Seats.Any(s => s.Bets[0] > 0) && g.Seats.All(s => !s.There || s.Away || s.Leaves || s.Gone || s.Done[0] || s.Money < g.Big && s.Bets[0] == 0);
    internal static void WheelSpin(this CardGame g, int number) { g.BankRound(); foreach(var s in g.Seats) { s.In = s.Bets[0] > 0; s.Won = 0; s.Done[0] = false; } g.Table.Add(number); g.To(CardStage.Play); g.NobodysTurn(); }
    internal static void WheelPay(this CardGame g) {
        var n = g.Table[0]; foreach(var s in g.Seats) {
            if(!s.In) continue; long back = 0, bet = s.Bets[0]; foreach(var b in s.Lays) if(Wheel.Spots[b.On].Has(n)) back += b.Much * (Wheel.Spots[b.On].Pays + 1);
            s.Money += back; g.BankPays(back - bet); s.Won = back; s.Bets[0] = 0; s.Does(back > bet ? CardAct.Won : back == bet ? CardAct.Even : CardAct.Lost, Math.Abs(back - bet));
        }
        g.Past.Insert(0, n); if(g.Past.Count > 14) g.Past.RemoveAt(14); g.To(CardStage.Pay); g.NobodysTurn();
    }
}
