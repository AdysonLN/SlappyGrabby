using System.Collections.Generic;
using System.Linq;
using System.Text;
using System;

namespace SlappyProps;

// A card table's game as everybody sees it: who sits where, with how much, what's been bet, what lies open, whose turn it is, who owes whom. Whoever put
// the table up keeps it: their plugin takes what the others say they do, sees that it's allowed, and tells the table how it is now - one line of letters.
// Nothing hidden is ever in it: a card nobody's to see yet is told as that, and theirs doesn't know it either (CardLocks.cs).
internal enum CardKind : byte { Poker, Blackjack, Roulette, Board }   // (Board: only a place to sit; its games are BoardGame.cs')
/// <summary>How far a hand has got.</summary>
internal enum CardStage : byte { Open, Shuffle, Deal, First, Flop, Turn, River, Show, Bets, Play, Dealer, Pay }
/// <summary>What somebody at a table did last.</summary>
internal enum CardAct : byte { None, Fold, Check, Call, Raise, AllIn, Blind, Bet, Hit, Stand, Double, Split, Won, Lost, Even, Gone }

/// <summary>A place at a card table: who has it, their chips and cards, what they did last.</summary>
internal sealed class CardSeat {
    public readonly List<WheelBet> Lays = new();                 // (roulette: what they've bet, on what)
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
    internal bool May => There && !Away && !Leaves && !Gone && Money > 0;   // (dealt in with the next hand)
    public long Holds => Money + Put;                            // (theirs still, whatever's out there in the middle)
    internal void Clear() { (Who, Money, Bought, Gil, Settled, Heard) = (string.Empty, 0, 0, 0, 0, 0); (Away, Leaves, Gone, Out, Did, DidFor) = (false, false, false, false, CardAct.None, 0); Round(); }
    internal void Round() { (Bet, Put, Won, In, Folded, Acted) = (0, 0, 0, false, false, false); foreach(var h in Hands) h.Clear(); Bets[0] = Bets[1] = 0; Done[0] = Done[1] = false; Lays.Clear(); }
    internal void Does(CardAct act, long much = 0) => (Did, DidFor, DidNo) = (act, much, (DidNo + 1) & 63);
}
/// <summary>Somebody owes somebody. Sent: they say it's paid; Got: the other one says so too.</summary>
internal sealed class CardDebt { public string From = string.Empty, To = string.Empty; public long Much; public bool Sent, Got; }

/// <summary>Who owes whom at a table.</summary>
internal sealed class CardDebts : List<CardDebt> {
    /// <summary>What's won and lost at it is only kept count of: nobody owes anybody.</summary>
    internal void OnlyCounts(bool so) => noGil = so; private bool noGil;
    internal void Owes(string from, string to, long much) {
        if(from == to || noGil) return;
        // (what they owe each other already goes against it)
        if(Find(d => d.From == to && d.To == from && !d.Sent) is { } back) { var off = Math.Min(back.Much, much); back.Much -= off; much -= off; if(back.Much == 0) back.Sent = back.Got = true; }   // (even: said as that, so it's struck off wherever it's been written down)
        if(much <= 0) return; if(Find(d => d.From == from && d.To == to && !d.Sent) is { } had) had.Much += much; else Add(new CardDebt { From = from, To = to, Much = much });
        if(Count > 24) RemoveAll(d => d.Got);
    }
    internal bool Paid(string who, string other, bool got) { foreach(var d in this) { if(!got && d.From == who && d.To == other && !d.Sent) { d.Sent = true; return true; } if(got && d.To == who && d.From == other && !d.Got) { d.Sent = d.Got = true; return true; } } return false; }
}

/// <summary>A card table's game as everybody at it knows it: the places, the cards, the chips, whose turn it is.</summary>
internal sealed class CardGame {
    internal const int PokerSeats = 6, JackSeats = 5;
    public int No { get; private set; } public int Round { get; private set; } public int Button { get; private set; } = -1; public int Turn { get; private set; } = -1; public int Which { get; private set; }
    public int TurnNo { get; private set; }  // (No: changed so many times. Which: a split pair's first or second hand. TurnNo: a new one for each turn)
    public CardKind Kind { get; private set; } public CardStage Stage { get; private set; } public bool Hosted { get; private set; }
    internal bool AutomaticWheel => Kind == CardKind.Roulette && !Hosted;
    public string Host { get; private set; } = string.Empty; public long HostGil { get; private set; } public long Bank { get; private set; } public long BankBought { get; private set; } private long HostSettled;   // (Bank: what the dealer plays with at blackjack)
    public long Min { get; private set; } public long Most { get; private set; } public long Small { get; private set; } public long Big { get; private set; }
    public long Top { get; private set; }                      // (to join: at least, at most (0: whatever); its smallest chip; the big blind, or the least to bet; the most to bet)
    public long High { get; private set; } private long Raise;                                     // (the highest bet this round; the least to go over it by)
    public List<int> Table { get; } = new();                     // (poker: the cards in the middle; blackjack: the dealer's)
    public CardSeat[] Seats { get; private set; } = Array.Empty<CardSeat>();
    public CardDebts Debts { get; } = new();
    internal const int LeastSeconds = 15, UsualSeconds = 30, MostSeconds = 45, NoLimit = 600;             // (the most an older plugin still reads: there it's ten minutes, here it never runs out)
    public int Secs { get; private set; } = UsualSeconds; internal bool Timed => Secs < NoLimit; // (to think)
    private int House;                                            // (blackjack: what may be split - 0 whatever's worth the same, 1 the same card only, 2 nothing; and four times how many cards win if they aren't over, 0: never)
    internal int Splits { get => House & 3; set => House = House & ~3 | Math.Clamp(value, 0, 2); }
    internal int Charlie { get => House >> 2; set => House = House & 3 | (value is >= 5 and <= 7 ? value : 0) << 2; }
    public bool Closed { get; private set; }                                          // (its owner's gone from it: only what's owed is left of it)

    internal static CardGame Make(CardKind kind, bool hosted, long min, long most, long big = 0, int secs = 0) {
        var g = new CardGame { Kind = kind, Hosted = hosted || kind == CardKind.Blackjack, Seats = Enumerable.Range(0, kind == CardKind.Poker ? hosted ? PokerSeats - 1 : PokerSeats : JackSeats).Select(_ => new CardSeat()).ToArray() };
        g.Stakes(min, most, big, secs); return g;
    }
    /// <summary>What it's played for, and how long everybody gets: at poker the blinds go by the least somebody comes with (a fiftieth), at blackjack the least to bet (a twentieth).</summary>
    internal void Stakes(long min, long most, long big = 0, int secs = 0) {
        Secs = secs <= 0 ? Kind == CardKind.Blackjack ? MostSeconds : UsualSeconds : secs > MostSeconds ? NoLimit : Math.Max(secs, LeastSeconds);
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

    // ---- what whoever keeps it does with it
    /// <summary>Another way now: told anew.</summary>
    internal void Changed(int by = 1) => No += by;
    internal void Opens(int no, string host, long gil) => (No, Host, HostGil) = (no, host, gil);
    internal void Closes() { Changed(); Closed = true; }
    internal void BankIs(long much) => Bank = BankBought = much;
    /// <summary>Paid out by the bank, or in to it.</summary>
    internal void BankPays(long much) => Bank -= much;
    internal void HostHas(long gil) => HostGil = gil;
    /// <summary>On to that; whose turn it is stays as it is.</summary>
    internal void To(CardStage stage) => Stage = stage;
    internal void NobodysTurn() => Turn = -1;
    /// <summary>A new round against the bank, nothing lying there yet.</summary>
    internal void BankRound() { Round++; Table.Clear(); Which = 0; }
    /// <summary>The same one's again: so long to think.</summary>
    internal void TurnAnew() => TurnNo = (TurnNo + 1) & 1023;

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
        if(Banked) { var won = s.Money - s.Bought; if(won > 0) Debts.Owes(Host, s.Who, won); else if(won < 0) Debts.Owes(s.Who, Host, -won); HostSettled -= won; }
        else {
            // (with whoever's as far the other way: those most of it, first)
            var left = s.Holds - s.Bought - s.Settled;
            foreach(var o in Seats.Where(o => o != s && o.There).Select(o => (Seat: o, Up: o.Holds - o.Bought - o.Settled)).Where(o => Math.Sign(o.Up) == -Math.Sign(left)).OrderByDescending(o => Math.Abs(o.Up)).ToArray()) {
                var much = Math.Min(Math.Abs(left), Math.Abs(o.Up)); if(much <= 0) break;
                if(left < 0) { Debts.Owes(s.Who, o.Seat.Who, much); o.Seat.Settled += much; left += much; } else { Debts.Owes(o.Seat.Who, s.Who, much); o.Seat.Settled -= much; left -= much; }
            }
        }
        s.Clear(); if(Button == i && Taken == 0) Button = -1;
    }
    /// <summary>Everybody up: all that's between them, in as few goes as there are.</summary>
    internal void SettleAll() { for(var again = 0; again < Seats.Length; again++) { var i = -1; long most = -1; for(var k = 0; k < Seats.Length; k++) if(Seats[k].There && Math.Abs(Seats[k].Holds - Seats[k].Bought - Seats[k].Settled) is var up && up > most) (i, most) = (k, up); if(i < 0) return; Clear(i); } }
    /// <summary>How somebody stands: up (or down) that much, with what's been agreed on already.</summary>
    internal long Up(int i) => Seats[i].Holds + (Banked ? Seats[i].Bets[0] + Seats[i].Bets[1] : 0) - Seats[i].Bought - Seats[i].Settled;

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
        BankVoid(); foreach(var s in Seats) { if(!s.There) continue; var won = s.Money - s.Bought; if(won > 0) Debts.Owes(Host, s.Who, won); else if(won < 0) Debts.Owes(s.Who, Host, -won); s.Bought = s.Money; s.Settled = 0; }
        if(SeatOf(who) is >= 0 and var i) Clear(i); money = money / Small * Small; (Host, HostGil, Bank, BankBought, HostSettled) = (who, gil, money, money, 0); Between(); Stage = CardStage.Open;
    }

    // ---- poker

    internal int[] Players() => Enumerable.Range(0, Seats.Length).Where(i => Seats[i].May).ToArray();
    private int After(int i, Func<CardSeat, bool> which) { for(var k = 1; k <= Seats.Length; k++) { var n = (i + k + Seats.Length) % Seats.Length; if(which(Seats[n])) return n; } return -1; }

    /// <summary>A new hand: the button on, the blinds in, two each. False: there aren't two of them.</summary>
    internal bool PokerStart(int[] who) {
        if(who.Length < 2 || !who.All(i => Seats[i].May)) return false;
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
        TurnAnew();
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
    internal void StreetBegins() { TurnAnew(); Turn = Seats.Count(s => s.Plays && s.Money > 0) > 1 ? After(Button, Waits) : -1; }

    /// <summary>Between two hands: who's leaving goes.</summary>
    internal void Between() { for(var i = 0; i < Seats.Length; i++) if(Seats[i] is { There: true } s && s.Leaves) Clear(i); Stage = Banked ? CardStage.Bets : CardStage.Open; foreach(var s in Seats) s.Round(); Table.Clear(); Turn = -1; }

    // ---- blackjack (what's done at it: BlackjackRules.cs)

    /// <summary>Whose go it is next: their second hand, the next one's first, the dealer.</summary>
    internal void JackNext() {
        TurnAnew();
        if(Turn >= 0 && Which == 0 && Seats[Turn].Hands[1].Count > 0 && !Seats[Turn].Done[1]) { Which = 1; return; }
        for(var i = Turn + 1; i < Seats.Length; i++) if(Seats[i].In && !Seats[i].Done[0]) { (Turn, Which) = (i, 0); return; }
        (Turn, Which, Stage) = (-1, 0, CardStage.Dealer);
    }

    // ---- told: the game as one line of letters, and read back (CardLetters.cs)

    public List<int> Past { get; } = new();                      // (roulette: the last numbers, newest first)
    /// <summary>Played against the dealer (or whoever put the table up): what's won comes from them.</summary>
    internal bool Banked => Kind is CardKind.Blackjack or CardKind.Roulette;
    private string? said; private int saidNo = -1;
    /// <summary>All of it, as it's told.</summary>
    internal string Say() {
        if(said != null && saidNo == No) return said;
        var t = new StringBuilder(260); t.Append('1'); void P(long v) => CardLetters.Put(t, v); void B(int v) => CardLetters.PutBits(t, v); void N(string w) => CardLetters.PutName(t, w);
        P(No); B((Kind == CardKind.Blackjack ? 1 : 0) | (Hosted ? 2 : 0) | (Which << 2) | (Closed ? 8 : 0) | (Kind == CardKind.Roulette ? 16 : 0)); B((int)Stage); P(Round); B(Button + 1); B(Turn + 1); P(TurnNo); N(Host); P(HostGil / 1000); P(Min); P(Most); P(Small); P(Big); P(Top); P(High); P(Kind == CardKind.Blackjack ? House : Raise); P(Secs);
        P(Table.Count); foreach(var c in Table) B(c + 1); if(Banked) { P(Bank); P(BankBought); } if(Kind == CardKind.Roulette) CardLetters.PutPast(t, Past);
        foreach(var s in Seats) {
            if(!s.There) { B(0); continue; }
            B(1 | (s.In ? 2 : 0) | (s.Folded ? 4 : 0) | (s.Acted ? 8 : 0) | (s.Away ? 16 : 0) | (s.Leaves ? 32 : 0)); N(s.Who); P(s.Money); P(s.Bought); P(s.Gil / 1000); P(Math.Abs(s.Settled) * 2 + (s.Settled < 0 ? 1 : 0)); P(s.Heard);
            B((int)s.Did); P(s.DidFor); B(s.DidNo); P(s.Won); B((s.Gone ? 1 : 0) | (s.Done[0] ? 2 : 0) | (s.Done[1] ? 4 : 0) | (s.Out ? 8 : 0)); if(Kind == CardKind.Poker) { P(s.Bet); P(s.Put); } else { P(s.Bets[0]); P(s.Bets[1]); } if(Kind == CardKind.Roulette) { CardLetters.PutLays(t, s.Lays, Small); continue; }
            for(var k = 0; k < (Kind == CardKind.Poker ? 1 : 2); k++) { B(s.Hands[k].Count); foreach(var c in s.Hands[k]) B(c + 1); }
        }
        P(Debts.Count); foreach(var d in Debts) { N(d.From); N(d.To); P(d.Much); B((d.Sent ? 1 : 0) | (d.Got ? 2 : 0)); }
        (said, saidNo) = (t.ToString(), No); return said;
    }
    /// <summary>Read back. Null: that's none.</summary>
    internal static CardGame? Hear(string t) {
        if(t.Length is < 20 or > 2600 || t[0] != '1') return null; var at = 1; var g = new CardGame(); var ok = true;
        long L(long most = 1L << 50) { if(!ok) return 0; ok = CardLetters.Get(t, ref at, out long v, most); return v; } int I(int most) => (int)L(most); int B() { if(!ok) return 0; ok = CardLetters.Bits(t, ref at, out var v); return ok ? v : 0; }
        string N() { if(!ok) return string.Empty; ok = CardLetters.Name(t, ref at, out var w); return w; } int Card() { var c = B() - 1; if(c >= CardRules.Deck) ok = false; return c; }
        const long gil = 20_000_000_000;
        g.No = I(1 << 30); var kind = B(); g.Kind = (kind & 16) != 0 ? CardKind.Roulette : (CardKind)(kind & 1); g.Hosted = (kind & 2) != 0; g.Which = kind >> 2 & 1; g.Closed = (kind & 8) != 0; g.Stage = (CardStage)Math.Min(B(), (int)CardStage.Pay); g.Round = I(1 << 30); g.Button = B() - 1; g.Turn = B() - 1; g.TurnNo = I(1023);
        g.Host = N(); g.HostGil = L(1_000_000) * 1000; g.Min = L(gil); g.Most = L(gil); g.Small = Math.Max(1, L(gil)); g.Big = L(gil); g.Top = L(gil); g.High = L(gil); g.Raise = L(gil); if(g.Kind == CardKind.Blackjack) { (g.Splits, g.Charlie) = ((int)Math.Min(g.Raise & 3, 2), (int)Math.Min(g.Raise >> 2, 99)); g.Raise = 0; } g.Secs = I(600);
        var n = I(21); for(var i = 0; i < n && ok; i++) g.Table.Add(Card()); if(g.Banked) { g.Bank = L(gil); g.BankBought = L(gil); } if(g.Kind == CardKind.Roulette && ok) ok = CardLetters.Past(t, ref at, g.Past) && g.Table.Count < 2 && (g.Table.Count == 0 || g.Table[0] is >= 0 and < Wheel.Numbers);
        g.Seats = new CardSeat[g.Banked ? JackSeats : g.Hosted ? PokerSeats - 1 : PokerSeats];
        for(var i = 0; i < g.Seats.Length; i++) {
            var s = g.Seats[i] = new CardSeat(); var f = B(); if(!ok || f == 0) continue; (s.In, s.Folded, s.Acted, s.Away, s.Leaves) = ((f & 2) != 0, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0, (f & 32) != 0);
            s.Who = N(); if(s.Who.Length == 0) ok = false; s.Money = L(gil); s.Bought = L(gil); s.Gil = L(1_000_000) * 1000; var set = L(); s.Settled = (set & 1) != 0 ? -(set >> 1) : set >> 1; s.Heard = I(1 << 30);
            s.Did = (CardAct)Math.Min(B(), (int)CardAct.Gone); s.DidFor = L(gil); s.DidNo = B(); s.Won = L(gil); f = B(); (s.Gone, s.Done[0], s.Done[1], s.Out) = ((f & 1) != 0, (f & 2) != 0, (f & 4) != 0, (f & 8) != 0); if(g.Kind == CardKind.Poker) { s.Bet = L(gil); s.Put = L(gil); } else { s.Bets[0] = L(gil); s.Bets[1] = L(gil); } if(g.Kind == CardKind.Roulette) { if(ok) ok = CardLetters.Lays(t, ref at, s.Lays, g.Small); continue; }
            for(var k = 0; k < (g.Kind == CardKind.Poker ? 1 : 2); k++) { var many = B(); if(many > 21 || g.Kind == CardKind.Poker && many is not (0 or 2)) ok = false; for(var c = 0; c < many && ok; c++) s.Hands[k].Add(Card()); }
        }
        n = I(48); for(var i = 0; i < n && ok; i++) { var d = new CardDebt { From = N(), To = N(), Much = L(gil) }; var f = B(); (d.Sent, d.Got) = ((f & 1) != 0, (f & 2) != 0); g.Debts.Add(d); }
        if(!ok || at != t.Length || g.Turn >= g.Seats.Length || g.Button >= g.Seats.Length || g.Kind == CardKind.Poker && g.Table.Count > 5) return null;
        (g.said, g.saidNo) = (t, g.No); return g;
    }
    internal bool Newer(CardGame than) => No > than.No;
}
