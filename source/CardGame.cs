using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SlappyProps;

// A card table's game as everybody sees it: who sits where, with how much, what's been bet, what lies open, whose turn it is, who owes whom. Whoever put
// the table up keeps it: their plugin takes what the others say they do, sees that it's allowed, and tells the table how it is now - one line of letters.
// Nothing hidden is ever in it: a card nobody's to see yet is told as that, and theirs doesn't know it either (CardSecrets.cs).
internal enum CardKind : byte { Poker, Blackjack, Roulette, Board }   // (Board: only a place to sit; its games are BoardGame.cs')
internal enum CardStage : byte { Open, Shuffle, Deal, First, Flop, Turn, River, Show, Bets, Play, Dealer, Pay }
internal enum CardAct : byte { None, Fold, Check, Call, Raise, AllIn, Blind, Bet, Hit, Stand, Double, Split, Won, Lost, Even, Gone }

internal sealed partial class CardSeat {
    public string Who = string.Empty;                            // (four letters: PoolGame-like, what a pair's known by)
    public long Money, Bought, Gil, Settled;                     // (in front of them; brought to the table so far; all they have on them, as they say; agreed on already with somebody who left)
    public long Bet, Put, Won;                                   // (this round of betting; this hand; back out of it)
    public bool In, Folded, Acted, Away, Leaves, Gone, Out;      // (dealt in; ...; sits out; gets up once the hand's over; not to be seen any more; ...and it's gone on without them, their seat kept)
    public CardAct Did; public long DidFor; public int DidNo;    // (the last thing they did, for everybody to see: a new number each time)
    public int Heard;                                            // (which of their wishes was the last that's been seen to)
    public readonly List<int>[] Hands = { new(), new() };        // (a card nobody knows: CardRules.Hidden)
    public readonly long[] Bets = new long[2]; public readonly bool[] Done = new bool[2];
    public bool There => Who.Length > 0;
    public bool Plays => There && In && !Folded;
    public long Holds => Money + Put;                            // (theirs still, whatever's out there in the middle)
    internal void Clear() { (Who, Money, Bought, Gil, Settled, Heard) = (string.Empty, 0, 0, 0, 0, 0); (Away, Leaves, Gone, Out, Did, DidFor) = (false, false, false, false, CardAct.None, 0); Round(); }
    internal void Round() { (Bet, Put, Won, In, Folded, Acted) = (0, 0, 0, false, false, false); foreach(var h in Hands) h.Clear(); Bets[0] = Bets[1] = 0; Done[0] = Done[1] = false; Lays.Clear(); }
    internal void Does(CardAct act, long much = 0) => (Did, DidFor, DidNo) = (act, much, (DidNo + 1) & 63);
}
/// <summary>Somebody owes somebody. Sent: they say it's paid; Got: the other one says so too.</summary>
internal sealed class CardDebt { public string From = string.Empty, To = string.Empty; public long Much; public bool Sent, Got; }

internal sealed partial class CardGame {
    internal const int PokerSeats = 6, JackSeats = 5;
    public int No, Round, Button = -1, Turn = -1, Which, TurnNo;  // (No: changed so many times. Which: a split pair's first or second hand. TurnNo: a new one for each turn)
    public CardKind Kind; public CardStage Stage; public bool Hosted;
    public string Host = string.Empty; public long HostGil, Bank, BankBought, HostSettled;   // (Bank: what the dealer plays with at blackjack)
    public long Min, Most, Small, Big, Top;                      // (to join: at least, at most (0: whatever); its smallest chip; the big blind, or the least to bet; the most to bet)
    public long High, Raise;                                     // (the highest bet this round; the least to go over it by)
    public readonly List<int> Table = new();                     // (poker: the cards in the middle; blackjack: the dealer's)
    public CardSeat[] Seats = Array.Empty<CardSeat>();
    public readonly List<CardDebt> Debts = new();
    public int Secs = 30;                                        // (to think)
    public int House;                                            // (blackjack: what may be split - 0 whatever's worth the same, 1 the same card only, 2 nothing; and four times how many cards win if they aren't over, 0: never)
    internal int Splits { get => House & 3; set => House = House & ~3 | Math.Clamp(value, 0, 2); }
    internal int Charlie { get => House >> 2; set => House = House & 3 | (value is >= 5 and <= 7 ? value : 0) << 2; }
    /// <summary>So many cards and not over: won, whatever the dealer has.</summary>
    internal bool Charlies(IReadOnlyList<int> hand) => Charlie > 0 && hand.Count >= Charlie && CardRules.Total(hand).Total <= 21;
    public bool Closed;                                          // (its owner's gone from it: only what's owed is left of it)
    public bool Fair = true;                                     // (blackjack: the last round's cards were what had been promised. As it's worked out here, not told)

    internal static CardGame Make(CardKind kind, bool hosted, long min, long most, long big = 0) {
        var g = new CardGame { Kind = kind, Hosted = hosted || kind == CardKind.Blackjack, Seats = Enumerable.Range(0, kind == CardKind.Poker ? hosted ? PokerSeats - 1 : PokerSeats : JackSeats).Select(_ => new CardSeat()).ToArray() };
        g.Stakes(min, most, big); return g;
    }
    /// <summary>What it's played for: at poker the blinds go by the least somebody comes with (a fiftieth), at blackjack the least to bet (a twentieth).</summary>
    internal void Stakes(long min, long most, long big = 0) {
        Min = Math.Clamp(min, 1000, CardRules.MostGil); Most = most <= 0 ? 0 : Math.Clamp(most, Min, CardRules.MostGil);
        Big = Math.Clamp(big > 0 ? big : CardRules.Round(Min / (Kind == CardKind.Poker ? 50.0 : Kind == CardKind.Roulette ? 100.0 : 20.0)), 20, Math.Max(20, Min / 2)); Big -= Big % 2; Small = Kind == CardKind.Roulette ? Big : Math.Max(1, Big / 2);
        Top = Kind == CardKind.Blackjack ? Math.Max(Big, CardRules.Round(Min)) : Kind == CardKind.Roulette ? Math.Max(Big, CardRules.Round(Min / 20.0) / Small * Small) : 0; Min = (Min + Small - 1) / Small * Small; if(Most > 0) Most = Most / Small * Small;
    }
    internal int Taken => Seats.Count(s => s.There);
    /// <summary>How many more could sit down: a seat that's only kept for somebody who isn't there goes to whoever is.</summary>
    internal int Room => Seats.Count(s => !s.There || s is { Gone: true, Out: true, Plays: false });
    internal int SeatOf(string who) { if(who.Length > 0) for(var i = 0; i < Seats.Length; i++) if(Seats[i].Who == who) return i; return -1; }
    internal bool Quiet => Stage is CardStage.Open or CardStage.Bets or CardStage.Pay;   // (nothing's being played for this moment)
    internal bool Betting => Stage is >= CardStage.First and <= CardStage.River && Turn >= 0;
    internal long Pot => Seats.Sum(s => s.Put);
    internal long InMiddle => Seats.Sum(s => s.Put - s.Bet);

    // ---- in and out

    internal const string Full = "It's full.";
    internal string? Sit(string who, int place, long money, long gil) {
        if(who.Length == 0 || SeatOf(who) >= 0) return null; if(place < 0 || place >= Seats.Length || Seats[place].There) place = Array.FindIndex(Seats, s => !s.There);
        if(place < 0) return Full; money = Math.Min(money, CardRules.MostGil) / Small * Small;
        if(money < Min) return $"You need at least {CardRules.Short(Min)}."; if(Most > 0 && money > Most) return $"{CardRules.Short(Most)} at most."; if(gil < money) return "You don't have that much on you.";
        var s = Seats[place]; s.Clear(); (s.Who, s.Money, s.Bought, s.Gil) = (who, money, money, gil); return string.Empty;
    }
    internal bool More(string who, long money) {
        if(SeatOf(who) is not (>= 0 and var i)) return false; var s = Seats[i]; money = money / Small * Small; if(money <= 0 || s.In && !Quiet && !s.Folded || Most > 0 && s.Money + money > Most || s.Bought + money > s.Gil + Math.Max(0, s.Bought - s.Holds)) return false;
        s.Money += money; s.Bought += money; return true;
    }
    /// <summary>Gets up: at once if they aren't in it any more, else once it's over (what they have in it stays in it).</summary>
    internal void Leave(string who) {
        if(SeatOf(who) is not (>= 0 and var i)) return; var s = Seats[i]; s.Leaves = true;
        if(Kind == CardKind.Poker && s.Plays && Stage is >= CardStage.Deal and < CardStage.Show) { if(Turn == i) Do(who, CardAct.Fold, 0); else { s.Folded = true; s.Does(CardAct.Fold); Alone(); } }
        if(Banked && (Stage is CardStage.Bets or CardStage.Shuffle)) { s.Money += s.Bets[0]; s.Bets[0] = 0; s.Lays.Clear(); }
        if(Kind == CardKind.Blackjack && Stage == CardStage.Play && s.In) { s.Done[0] = s.Done[1] = true; if(Turn == i) JackNext(); }
        if(Quiet || !s.In) Clear(i);
    }
    /// <summary>Out of their seat, what's between them and the others written down.</summary>
    private void Clear(int i) {
        var s = Seats[i]; if(!s.There) return;
        if(Banked) { var won = s.Money - s.Bought; if(won > 0) Owes(Host, s.Who, won); else if(won < 0) Owes(s.Who, Host, -won); HostSettled -= won; }
        else {
            // (with whoever's as far the other way: those most of it, first)
            var left = s.Holds - s.Bought - s.Settled;
            foreach(var o in Seats.Where(o => o != s && o.There).Select(o => (Seat: o, Up: o.Holds - o.Bought - o.Settled)).Where(o => Math.Sign(o.Up) == -Math.Sign(left)).OrderByDescending(o => Math.Abs(o.Up)).ToArray()) {
                var much = Math.Min(Math.Abs(left), Math.Abs(o.Up)); if(much <= 0) break;
                if(left < 0) { Owes(s.Who, o.Seat.Who, much); o.Seat.Settled += much; left += much; } else { Owes(o.Seat.Who, s.Who, much); o.Seat.Settled -= much; left -= much; }
            }
        }
        s.Clear(); if(Button == i && Taken == 0) Button = -1;
    }
    private void Owes(string from, string to, long much) {
        if(from == to) return;
        // (what they owe each other already goes against it)
        if(Debts.Find(d => d.From == to && d.To == from && !d.Sent) is { } back) { var off = Math.Min(back.Much, much); back.Much -= off; much -= off; if(back.Much == 0) Debts.Remove(back); }
        if(much <= 0) return; if(Debts.Find(d => d.From == from && d.To == to && !d.Sent) is { } had) had.Much += much; else Debts.Add(new CardDebt { From = from, To = to, Much = much });
        if(Debts.Count > 24) Debts.RemoveAll(d => d.Got);
    }
    /// <summary>Everybody up: all that's between them, in as few goes as there are.</summary>
    internal void SettleAll() { for(var again = 0; again < Seats.Length; again++) { var i = -1; long most = -1; for(var k = 0; k < Seats.Length; k++) if(Seats[k].There && Math.Abs(Seats[k].Holds - Seats[k].Bought - Seats[k].Settled) is var up && up > most) (i, most) = (k, up); if(i < 0) return; Clear(i); } }
    /// <summary>How somebody stands: up (or down) that much, with what's been agreed on already.</summary>
    internal long Up(int i) => Seats[i].Holds + (Banked ? Seats[i].Bets[0] + Seats[i].Bets[1] : 0) - Seats[i].Bought - Seats[i].Settled;
    internal bool Paid(string who, string other, bool got) { foreach(var d in Debts) { if(!got && d.From == who && d.To == other && !d.Sent) { d.Sent = true; return true; } if(got && d.To == who && d.From == other && !d.Got) { d.Sent = d.Got = true; return true; } } return false; }

    /// <summary>(While it all stands still) up at once, what they'd bet with them.</summary>
    internal void LeaveNow(string who) { if(SeatOf(who) is not (>= 0 and var i)) return; var s = Seats[i]; s.Money += s.Bets[0] + s.Bets[1]; s.Bets[0] = s.Bets[1] = 0; s.Lays.Clear(); Clear(i); if(Turn == i) JackNext(); }
    /// <summary>On without somebody who isn't back: out of this hand, their seat and what's in front of them kept.
    /// safe: they're all in and the others can turn up their cards together: they're still in this hand.</summary>
    internal void Without(string who, bool safe = false) {
        if(SeatOf(who) is not (>= 0 and var i)) return; var s = Seats[i]; s.Out = true; if(safe && s.Plays && s.Money == 0) return;
        // (the only one left in it: it's theirs all the same)
        if(Kind == CardKind.Poker && s.Plays && Seats.Count(q => q.Plays) > 1 && Stage is >= CardStage.Deal and <= CardStage.Show) { if(Turn == i) Do(who, CardAct.Fold, 0); else { s.Folded = true; s.Does(CardAct.Fold); Alone(); } }
        if(Banked && Stage is CardStage.Bets or CardStage.Shuffle) { s.Money += s.Bets[0]; s.Bets[0] = 0; s.Lays.Clear(); }
        if(Kind == CardKind.Blackjack && Stage == CardStage.Play && s.In) { s.Done[0] = s.Done[1] = true; if(Turn == i) JackNext(); }
    }
    /// <summary>A round that can't be played out: everybody has what they'd put down back.</summary>
    internal void BankVoid() { foreach(var s in Seats) if(s.In || s.Bets[0] > 0) { s.Money += s.Bets[0] + s.Bets[1]; s.Bets[0] = s.Bets[1] = 0; s.Lays.Clear(); } foreach(var s in Seats) s.Round(); Table.Clear(); (Stage, Turn, Which) = (CardStage.Open, -1, 0); }
    /// <summary>Somebody else is the bank from now on: what it came to with the one before's written down, everybody plays on with what's in front of them.</summary>
    internal void NewBank(string who, long money, long gil) {
        BankVoid(); foreach(var s in Seats) { if(!s.There) continue; var won = s.Money - s.Bought; if(won > 0) Owes(Host, s.Who, won); else if(won < 0) Owes(s.Who, Host, -won); s.Bought = s.Money; s.Settled = 0; }
        if(SeatOf(who) is >= 0 and var i) Clear(i); money = money / Small * Small; (Host, HostGil, Bank, BankBought, HostSettled) = (who, gil, money, money, 0); Between(); Stage = CardStage.Open;
    }

    // ---- poker

    internal bool May(int i) => Seats[i] is { There: true, Away: false, Leaves: false, Gone: false } s && s.Money > 0;
    internal int[] Players() => Enumerable.Range(0, Seats.Length).Where(May).ToArray();
    private int After(int i, Func<CardSeat, bool> which) { for(var k = 1; k <= Seats.Length; k++) { var n = (i + k + Seats.Length) % Seats.Length; if(which(Seats[n])) return n; } return -1; }

    /// <summary>A new hand: the button on, the blinds in, two each. False: there aren't two of them.</summary>
    internal bool PokerStart(int[] who) {
        if(who.Length < 2 || !who.All(May)) return false;
        foreach(var s in Seats) s.Round(); Table.Clear(); Round++; (High, Raise, Turn, Which) = (0, Big, -1, 0);
        foreach(var i in who) { Seats[i].In = true; Seats[i].Hands[0].Add(CardRules.Hidden); Seats[i].Hands[0].Add(CardRules.Hidden); }
        Button = After(Button, s => s.In); Stage = CardStage.Deal; return true;
    }
    internal int SmallBlind => Seats.Count(s => s.In) == 2 ? Button : After(Button, s => s.In);
    /// <summary>The cards are out: the blinds, and it's whoever's left of them.</summary>
    internal void PokerBlinds() {
        int small = SmallBlind, big = After(small, s => s.In); Blind(small, Small); Blind(big, Big); (High, Raise, Stage) = (Big, Big, CardStage.First); Turn = -1; Next(big);
        void Blind(int i, long much) { var s = Seats[i]; much = Math.Min(much, s.Money); s.Money -= much; s.Bet += much; s.Put += much; s.Does(CardAct.Blind, much); }
    }
    private bool Waits(CardSeat s) => s.Plays && s.Money > 0 && (!s.Acted || s.Bet < High);
    private void Next(int from) {
        TurnNo = (TurnNo + 1) & 1023;
        if(Alone()) return;
        // (only one with anything left to bet, and nothing to call: it's played out)
        var can = Seats.Count(s => s.Plays && s.Money > 0); var next = After(from, Waits);
        if(next >= 0 && can == 1 && Seats[next].Bet >= High && !Seats.Any(s => s != Seats[next] && s.Plays && s.Bet > Seats[next].Bet)) next = -1;
        Turn = next;
    }
    /// <summary>All but one have folded: it's theirs.</summary>
    private bool Alone() { if(Stage is < CardStage.Deal or >= CardStage.Show || Seats.Count(s => s.Plays) > 1) return false; Turn = -1; return true; }
    internal bool PokerDone => Seats.Count(s => s.Plays) <= 1;
    /// <summary>What they've to put in to stay; the least and the most a raise goes to. Can: whether they may at all.</summary>
    internal (long Call, long Least, long Most, bool Can) Choice(int i) {
        var s = Seats[i]; var call = Math.Min(High - s.Bet, s.Money); long most = s.Bet + s.Money, least = Math.Min(High + Raise, most);
        var other = Seats.Any(o => o != s && o.Plays && o.Money > 0); return (Math.Max(0, call), least, most, !s.Acted && most > High && other);
    }
    /// <summary>What somebody does whose turn it is. (Raise: to so much, all of this round's.)</summary>
    internal bool Do(string who, CardAct act, long to) {
        if(!Betting || SeatOf(who) != Turn) return false; var i = Turn; var s = Seats[i]; var c = Choice(i);
        switch(act) {
            case CardAct.Fold: s.Folded = true; s.Does(CardAct.Fold); break;
            case CardAct.Check: if(c.Call > 0) return false; s.Does(CardAct.Check); break;
            case CardAct.Call: if(c.Call <= 0) return Do(who, CardAct.Check, 0); Puts(c.Call); s.Does(s.Money == 0 ? CardAct.AllIn : CardAct.Call, c.Call); break;
            case CardAct.AllIn: return c.Can && c.Most > High ? Do(who, CardAct.Raise, c.Most) : Do(who, CardAct.Call, 0);
            case CardAct.Raise:
                if(!c.Can || to > c.Most || to < c.Least) return false; if(to < c.Most) to = to / Small * Small; if(to < c.Least) return false;
                var over = to - High; Puts(to - s.Bet); if(over >= Raise) { Raise = over; foreach(var o in Seats) if(o != s) o.Acted = false; } High = to; s.Does(s.Money == 0 ? CardAct.AllIn : CardAct.Raise, to); break;
            default: return false;
        }
        s.Acted = true; Next(i); return true;
        void Puts(long much) { s.Money -= much; s.Bet += much; s.Put += much; }
    }
    /// <summary>A round of betting's over: what nobody went along with goes back, the rest into the middle.</summary>
    internal void StreetEnds() {
        if(Seats.Where(s => s.Bet > 0).OrderByDescending(s => s.Bet).ToArray() is { Length: > 0 } bets) { var over = bets[0].Bet - (bets.Length > 1 ? bets[1].Bet : 0); if(over > 0 && bets[0].Plays) { bets[0].Bet -= over; bets[0].Put -= over; bets[0].Money += over; } }
        foreach(var s in Seats) { s.Bet = 0; s.Acted = false; } (High, Raise, Turn) = (0, Big, -1);
    }
    internal void Street(CardStage stage, int[] cards) { Stage = stage; Table.AddRange(cards); }
    /// <summary>The cards of that round lie there: whoever's first left of the button.</summary>
    internal void StreetBegins() { TurnNo = (TurnNo + 1) & 1023; Turn = Seats.Count(s => s.Plays && s.Money > 0) > 1 ? After(Button, Waits) : -1; }

    internal readonly record struct Pots(long Much, int[] For);
    /// <summary>The middle, and what's beside it: each for those who put in enough for it.</summary>
    internal List<Pots> PotsNow() {
        var list = new List<Pots>(); long under = 0;
        foreach(var level in Seats.Where(s => s.Plays && s.Put > 0).Select(s => s.Put).Distinct().OrderBy(v => v)) {
            var much = Seats.Sum(s => Math.Clamp(s.Put - under, 0, level - under)); var whose = Enumerable.Range(0, Seats.Length).Where(i => Seats[i].Plays && Seats[i].Put >= level).ToArray();
            if(list.Count > 0 && list[^1].For.SequenceEqual(whose)) list[^1] = new(list[^1].Much + much, whose); else if(much > 0) list.Add(new(much, whose)); under = level;
        }
        // (more than any of them has in it, from somebody who folded since: with the last one)
        var rest = Seats.Sum(s => Math.Max(0, s.Put - under)); if(rest > 0 && list.Count > 0) list[^1] = list[^1] with { Much = list[^1].Much + rest };
        // (all of it from those who folded or left: the one who's still in it hadn't put in anything yet)
        if(rest > 0 && list.Count == 0 && Seats.Any(s => s.Plays)) list.Add(new(rest, Enumerable.Range(0, Seats.Length).Where(i => Seats[i].Plays).ToArray()));
        return list;
    }
    /// <summary>Whose it is: all of it to the only one left, or each pot to its best hand. What doesn't divide goes to the first left of the button.</summary>
    internal void PokerPay() {
        if(!Seats.Any(s => s.Plays)) { PokerVoid(); return; }   // (nobody's left in it: back to where it came from)
        var alone = Seats.Count(s => s.Plays) == 1; Span<int> seven = stackalloc int[7]; var best = new int[Seats.Length];
        for(var i = 0; i < Seats.Length; i++) if(Seats[i].Plays && !alone) { seven.Fill(CardRules.Hidden); for(var k = 0; k < 2; k++) seven[k] = Seats[i].Hands[0][k]; for(var k = 0; k < Table.Count && k < 5; k++) seven[2 + k] = Table[k]; best[i] = CardRules.Best(seven); }
        foreach(var pot in PotsNow()) {
            var top = pot.For.Max(i => best[i]); var win = pot.For.Where(i => best[i] == top).OrderBy(i => (i - Button - 1 + 2 * Seats.Length) % Seats.Length).ToArray();
            var each = pot.Much / win.Length / Small * Small; var left = pot.Much - each * win.Length;
            foreach(var i in win) { var one = Math.Min(left, Small); if(i == win[^1]) one = left; Seats[i].Won += each + one; left -= one; }
        }
        foreach(var s in Seats) { if(!s.In) continue; s.Money += s.Won; s.Put = 0; if(s.Won > 0) s.Does(CardAct.Won, s.Won); }
        Stage = CardStage.Pay; Turn = -1;
    }
    /// <summary>All of it back to where it came from: somebody's gone, and with them the way to the cards.</summary>
    internal void PokerVoid() { foreach(var s in Seats) { s.Money += s.Put; s.Put = s.Bet = 0; } Stage = CardStage.Pay; Turn = -1; }
    /// <summary>Between two hands: who's leaving goes.</summary>
    internal void Between() { for(var i = 0; i < Seats.Length; i++) if(Seats[i] is { There: true } s && s.Leaves) Clear(i); Stage = Banked ? CardStage.Bets : CardStage.Open; foreach(var s in Seats) s.Round(); Table.Clear(); Turn = -1; }

    // ---- blackjack

    /// <summary>Whether the dealer has enough to pay them all, that more going in: three to two at worst.</summary>
    internal bool Covers(long more) => Seats.Sum(s => s.Bets[0] + s.Bets[1]) * 3 / 2 + more * 3 / 2 <= Bank;
    internal bool JackBet(string who, long much) {
        if(Kind != CardKind.Blackjack || Stage != CardStage.Bets || SeatOf(who) is not (>= 0 and var i)) return false; var s = Seats[i]; much = much / Small * Small;
        if(much != 0 && (much < Big || much > Top || much > s.Money + s.Bets[0] || !Covers(much - s.Bets[0]))) return false;
        s.Money += s.Bets[0] - much; s.Bets[0] = much; s.Does(CardAct.Bet, much); return true;
    }
    internal bool AllBet => Seats.Any(s => s.Bets[0] > 0) && Seats.All(s => !s.There || s.Away || s.Leaves || s.Gone || s.Bets[0] > 0 || s.Money < Big);
    /// <summary>Two each, one of the dealer's face down.</summary>
    internal bool JackDeal(Func<int> card) {
        if(!Seats.Any(s => s.Bets[0] > 0)) return false; Round++; Table.Clear(); Which = 0;
        foreach(var s in Seats) { s.In = s.Bets[0] > 0; foreach(var h in s.Hands) h.Clear(); s.Done[0] = s.Done[1] = false; s.Won = 0; }
        for(var k = 0; k < 2; k++) { foreach(var s in Seats) if(s.In) s.Hands[0].Add(card()); Table.Add(card()); }
        Stage = CardStage.Deal; Turn = -1; return true;
    }
    internal void JackBegins(int hidden) {
        // (his other one looked at, if there's a ace or a ten to it: twenty-one, and it's over at once)
        Stage = CardStage.Play; Turn = -1; var his = new List<int> { Table[0], hidden };
        if(CardRules.Natural(his) || Seats.All(s => !s.In || CardRules.Natural(s.Hands[0]))) { Stage = CardStage.Dealer; return; }
        foreach(var s in Seats) if(s.In && CardRules.Natural(s.Hands[0])) s.Done[0] = true; Which = 1; JackNext();
    }
    private void JackNext() {
        TurnNo = (TurnNo + 1) & 1023;
        if(Turn >= 0 && Which == 0 && Seats[Turn].Hands[1].Count > 0 && !Seats[Turn].Done[1]) { Which = 1; return; }
        for(var i = Turn + 1; i < Seats.Length; i++) if(Seats[i].In && !Seats[i].Done[0]) { (Turn, Which) = (i, 0); return; }
        (Turn, Which, Stage) = (-1, 0, CardStage.Dealer);
    }
    internal (bool Double, bool Split) JackChoice(int i) {
        var s = Seats[i]; if(Stage != CardStage.Play || Turn != i) return default; var h = s.Hands[Which]; var more = s.Bets[Which];
        return (h.Count == 2 && s.Money >= more && Covers(more), Which == 0 && h.Count == 2 && s.Hands[1].Count == 0 && h[0] >= 0 && h[1] >= 0 && (Splits switch { 1 => CardRules.Rank(h[0]) == CardRules.Rank(h[1]), 2 => false, _ => CardRules.Worth(h[0]) == CardRules.Worth(h[1]) }) && s.Money >= more && Covers(more));
    }
    internal bool JackDo(string who, CardAct act, Func<int> card) {
        if(Stage != CardStage.Play || SeatOf(who) != Turn || Turn < 0) return false; var i = Turn; var s = Seats[i]; var h = s.Hands[Which]; var (twice, split) = JackChoice(i);
        switch(act) {
            case CardAct.Hit: h.Add(card()); s.Does(CardAct.Hit); break;
            case CardAct.Stand: s.Done[Which] = true; s.Does(CardAct.Stand); break;
            case CardAct.Double: if(!twice) return false; s.Money -= s.Bets[Which]; s.Bets[Which] *= 2; h.Add(card()); s.Done[Which] = true; s.Does(CardAct.Double, s.Bets[Which]); break;
            case CardAct.Split:
                if(!split) return false; s.Money -= s.Bets[0]; s.Bets[1] = s.Bets[0]; var aces = CardRules.Rank(h[0]) == 0; s.Hands[1].Add(h[1]); h.RemoveAt(1); h.Add(card()); s.Hands[1].Add(card());
                if(aces) s.Done[0] = s.Done[1] = true; s.Does(CardAct.Split, s.Bets[0]); break;
            default: return false;
        }
        for(var k = 0; k < 2; k++) if(s.Hands[k].Count > 0 && (CardRules.Total(s.Hands[k]).Total >= 21 || Charlies(s.Hands[k]))) s.Done[k] = true;
        if(s.Done[Which]) JackNext(); else TurnNo = (TurnNo + 1) & 1023; return true;
    }
    internal bool JackDealerDraws => Seats.Any(s => s.In && (Live(s, 0) || Live(s, 1))) && CardRules.Total(Table).Total < 17;
    private bool Live(CardSeat s, int k) => s.Hands[k].Count > 0 && CardRules.Total(s.Hands[k]).Total <= 21 && !Charlies(s.Hands[k]) && !(k == 0 && s.Hands[1].Count == 0 && CardRules.Natural(s.Hands[0]));
    internal void JackPay() {
        var his = CardRules.Total(Table).Total; var natural = CardRules.Natural(Table);
        foreach(var s in Seats) {
            if(!s.In) continue; long back = 0, bet = s.Bets[0] + s.Bets[1];
            for(var k = 0; k < 2; k++) {
                if(s.Hands[k].Count == 0) continue; var b = s.Bets[k]; var t = CardRules.Total(s.Hands[k]).Total; var own = s.Hands[1].Count == 0 && CardRules.Natural(s.Hands[0]);
                back += t > 21 ? 0 : Charlies(s.Hands[k]) ? 2 * b : own && !natural ? b + b * 3 / 2 : natural && !own ? 0 : natural || t == his ? b : his > 21 || t > his ? 2 * b : 0;
            }
            s.Money += back; Bank -= back - bet; s.Won = back; s.Bets[0] = s.Bets[1] = 0; s.Does(back > bet ? CardAct.Won : back == bet ? CardAct.Even : CardAct.Lost, Math.Abs(back - bet));
        }
        Stage = CardStage.Pay; Turn = -1;
    }
}
