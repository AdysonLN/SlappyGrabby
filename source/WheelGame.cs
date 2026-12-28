using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SlappyProps;

// Roulette, as everybody at the table sees it: who's bet how much on what, which number came, who's got what for it. Played against whoever put the table up.
internal readonly record struct WheelBet(int On, long Much);
internal sealed partial class CardSeat { public readonly List<WheelBet> Lays = new(); }   // (roulette: what they've bet, on what)
internal sealed partial class CardGame {
    public readonly List<int> Past = new();                      // (roulette: the last numbers, newest first)
    /// <summary>Played against the dealer (or whoever put the table up): what's won comes from them.</summary>
    internal bool Banked => Kind is CardKind.Blackjack or CardKind.Roulette;
    /// <summary>The most there may be on that: as much on every number there is, whatever it's on.</summary>
    internal long MostOn(int spot) => Top * Wheel.Spots[spot].On.Length;
    /// <summary>The most the bank would have to put in, whichever number comes, with those bets of one of them instead of what they have.</summary>
    internal long WorstOf(int seat, IReadOnlyList<WheelBet>? own) {
        Span<long> back = stackalloc long[Wheel.Numbers]; back.Clear(); long all = 0; var seats = Seats;
        for(var i = 0; i < seats.Length; i++) { var l = i == seat && own != null ? own : seats[i].Lays; for(var k = 0; k < l.Count; k++) { var b = l[k]; all += b.Much; var s = Wheel.Spots[b.On]; foreach(var n in s.On) back[n] += b.Much * (s.Pays + 1); } }
        long worst = 0; foreach(var b in back) worst = Math.Max(worst, b - all); return worst;
    }
    /// <summary>Whether those bets can be made: known, not too many, enough and not too much on each, theirs to put down, for the bank to pay. What's wrong with them, else null.</summary>
    internal string? WheelWrong(int seat, IReadOnlyList<WheelBet> lays) {
        if(Kind != CardKind.Roulette || Stage != CardStage.Bets || seat < 0 || !Seats[seat].There) return "No more bets."; if(lays.Count > Wheel.SpotsEach) return $"{Wheel.SpotsEach} bets at most."; long sum = 0; var on = new HashSet<int>();
        foreach(var b in lays) {
            if(b.On < 0 || b.On >= Wheel.Spots.Length || !on.Add(b.On) || b.Much <= 0 || b.Much % Small != 0) return "That's no bet."; if(b.Much < Big) return $"{CardRules.Short(Big)} at least."; if(b.Much > MostOn(b.On)) return $"{CardRules.Short(MostOn(b.On))} at most on that."; sum += b.Much;
        }
        if(sum > Seats[seat].Money + Seats[seat].Bets[0]) return "You don't have that much in front of you."; if(WorstOf(seat, lays) > Bank) return "The bank couldn't pay that."; return null;
    }
    /// <summary>All somebody's bet, instead of what they had.</summary>
    internal bool WheelLay(string who, IReadOnlyList<WheelBet> lays, bool ready) {
        var i = SeatOf(who); if(WheelWrong(i, lays) != null) return false; var s = Seats[i]; long sum = 0; foreach(var b in lays) sum += b.Much; var more = sum > s.Bets[0]; var same = s.Lays.SequenceEqual(lays); if(same && s.Done[0] == ready) return true;
        s.Money += s.Bets[0] - sum; s.Bets[0] = sum; s.Done[0] = ready; if(!same) { s.Lays.Clear(); s.Lays.AddRange(lays); if(more) s.Does(CardAct.Bet, sum); } return true;
    }
    /// <summary>Everybody who's there has said that's all.</summary>
    internal bool AllLaid => Seats.Any(s => s.Bets[0] > 0) && Seats.All(s => !s.There || s.Away || s.Leaves || s.Gone || s.Done[0] || s.Money < Big && s.Bets[0] == 0);
    internal void WheelSpin(int number) { Round++; foreach(var s in Seats) { s.In = s.Bets[0] > 0; s.Won = 0; s.Done[0] = false; } Table.Clear(); Table.Add(number); (Stage, Turn) = (CardStage.Play, -1); }
    internal void WheelPay() {
        var n = Table[0]; foreach(var s in Seats) {
            if(!s.In) continue; long back = 0, bet = s.Bets[0]; foreach(var b in s.Lays) if(Wheel.Spots[b.On].Has(n)) back += b.Much * (Wheel.Spots[b.On].Pays + 1);
            s.Money += back; Bank -= back - bet; s.Won = back; s.Bets[0] = 0; s.Does(back > bet ? CardAct.Won : back == bet ? CardAct.Even : CardAct.Lost, Math.Abs(back - bet));
        }
        Past.Insert(0, n); if(Past.Count > 14) Past.RemoveAt(14); (Stage, Turn) = (CardStage.Pay, -1);
    }

    // ---- told
    private void WheelSay(StringBuilder t) { CardLetters.PutBits(t, Past.Count); foreach(var n in Past) CardLetters.PutBits(t, n); }
    private bool WheelHear(string t, ref int at) { if(!CardLetters.Bits(t, ref at, out var n) || n > 14) return false; for(var i = 0; i < n; i++) { if(!CardLetters.Bits(t, ref at, out var x) || x >= Wheel.Numbers) return false; Past.Add(x); } return true; }
    internal static void LaysSay(StringBuilder t, IReadOnlyList<WheelBet> lays, long small) { CardLetters.PutBits(t, lays.Count); foreach(var b in lays) { CardLetters.Put(t, b.On); CardLetters.Put(t, b.Much / small); } }
    internal static bool LaysHear(string t, ref int at, List<WheelBet> lays, long small) {
        if(!CardLetters.Bits(t, ref at, out var n) || n > Wheel.SpotsEach) return false; for(var i = 0; i < n; i++) { if(!CardLetters.Get(t, ref at, out var on, Wheel.Spots.Length - 1) || !CardLetters.Get(t, ref at, out long much, 1_000_000_000) ) return false; lays.Add(new((int)on, much * small)); } return true;
    }
}
