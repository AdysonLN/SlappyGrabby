using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SlappyProps;

// Whoever put the table up runs it: takes what everybody wants, sees that it's allowed, keeps the time, goes on with the hand. And what a player's plugin says.
internal enum CardWant : byte { Sit = 1, Leave, More, Do, Bet, Away, Paid, Got, Deal, Settle, Stakes, Without, Bank, Insure }   // (Without: on without somebody who isn't back (A: 0 - rather wait). Bank: they'd be the bank, with so much. Insure: A 1 they would, 0 they wouldn't, in round B)
/// <summary>What a player asks of whoever runs the table.</summary>
internal readonly record struct CardWish(int N, CardWant What, long A, long B, string Who);

/// <summary>What a player's plugin tells the table: how much gil they have on them, what they'd like to do - each till it's been seen to -, their part of the cards.</summary>
internal sealed class CardSaid {
    public long Gil; public string Seed = string.Empty; public readonly List<CardWish> Wishes = new(); public readonly List<CardSealSaid> Seals = new();
    public int LayRound = -1; public bool LayReady; public readonly List<WheelBet> Lays = new();   // (roulette: all you bet this round, in its smallest chips; that's all of it)
    internal string Say() {
        var t = new StringBuilder(80); t.Append('1'); CardLetters.Put(t, Gil / 1000); t.Append(Seed.Length == 6 ? Seed : "AAAAAA"); CardLetters.PutBits(t, Wishes.Count);
        foreach(var w in Wishes) { CardLetters.Put(t, w.N); CardLetters.PutBits(t, (int)w.What); CardLetters.Put(t, w.A); CardLetters.Put(t, w.B); CardLetters.PutName(t, w.Who); }
        if(LayRound >= 0) { CardLetters.Put(t, LayRound); CardLetters.PutBits(t, LayReady ? 1 : 0); CardLetters.PutLays(t, Lays, 1); }
        foreach(var s in Seals) { t.Append('/'); s.Say(t); } return t.ToString();
    }
    internal static CardSaid? Hear(string line) {
        if(line.Length is < 9 or > 5200 || line[0] != '1') return null; var parts = line.Split('/'); if(parts.Length > 3) return null; var t = parts[0]; var at = 1; var s = new CardSaid(); if(!CardLetters.Get(t, ref at, out long gil, 1_000_000) || at + 7 > t.Length) return null;
        s.Gil = gil * 1000; s.Seed = t.Substring(at, 6); foreach(var c in s.Seed) if(!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) return null; at += 6; if(!CardLetters.Bits(t, ref at, out var many) || many > 8) return null;
        for(var i = 0; i < many; i++) { if(!CardLetters.Get(t, ref at, out var n, 1 << 30) || !CardLetters.Bits(t, ref at, out var what) || !CardLetters.Get(t, ref at, out long a) || !CardLetters.Get(t, ref at, out long b) || !CardLetters.Name(t, ref at, out var who)) return null; s.Wishes.Add(new(n, (CardWant)what, a, b, who)); }
        if(at < t.Length) { if(!CardLetters.Get(t, ref at, out s.LayRound, 1 << 30) || !CardLetters.Bits(t, ref at, out var all) || !CardLetters.Lays(t, ref at, s.Lays, 1)) return null; s.LayReady = all != 0; }
        for(var i = 1; i < parts.Length; i++) { if(CardSealSaid.Hear(parts[i]) is not { } seal) return null; s.Seals.Add(seal); }
        return s;
    }
}

/// <summary>Whoever put the table up runs its game: what everybody wants, whether it's allowed, the time each has.</summary>
internal sealed class CardKeeper {
    public CardGame Game { get; } private CardSeal? Now, Next; private readonly CardPromise promise = new();
    private (string Who, int N, string Why) refused = (string.Empty, 0, string.Empty);   // (somebody who couldn't sit down: who, which of their wishes, why)
    public CardCare Care { get; } = new(); public string Me { get; init; } = string.Empty;   // (who keeps it, who would next, who's waited for; whose plugin this is)
    internal const double Soon = 3.5, Waits = 30, Quiet = 20, Alone = 60;    // (seconds not heard of: gone for now; waited then before it's asked; not everybody says anything to that: those who have decide; nobody does: on without them)
    private (string Who, long Money, long Gil)? wants; private readonly Dictionary<string, string[]> hears = new(); private readonly HashSet<string> trusts = new();   // (trusts: not heard by me yet, but whoever kept it before had)
     private double hostAt, offAt, stepAt, careAt = -99; private bool hostOut; private string careSaid = string.Empty; private int careNo = -1;
    private int sealId = RandomNumberGenerator.GetInt32(1 << 20); private double till, goneAt; private readonly CardPatience patience = new(); private double turnTill { get => patience.Till; set => patience.Moves(value); } private bool dealt;
    /// <summary>(Blackjack, roulette) no more bets: now everybody's part of it is asked for, and only now, so not even the plugin of whoever's bank it is can work out what comes while there's still something to bet.
    /// True once all of those who bet have said theirs. Nothing heard from somebody: they get their bet back.</summary>
    private bool AllParts(double now) {
        if(Game.Seats.Any(s => s.Bets[0] > 0 && !promise.Has(s.Who)) && now < till + PartsTake) return false;
        foreach(var s in Game.Seats) if(s.Bets[0] > 0 && !promise.Has(s.Who)) { s.Money += s.Bets[0]; s.Bets[0] = 0; s.Lays.Clear(); }
        if(promise.Mixes(Game.Seats.Where(s => s.Bets[0] > 0).Select(s => s.Who))) return true; To(CardStage.Bets, now, .3); return false;
    }
    private void AskParts(double now) { promise.Asks(); To(CardStage.Shuffle, now, 0); }
    private const double PartsTake = 5;
    private readonly Dictionary<string, double> last = new(); private readonly Dictionary<string, int> heard = new();
    internal const double Gone = 25; internal bool HostClicks { get => clicks && !hostOut && (Me.Length == 0 || Me == Game.Host); init => clicks = value; } private bool clicks;    // (the dealer turns the cards: it waits for that, a while)
    private bool clicked; private double clickTill, calledAt;
    internal CardKeeper(CardGame game) => Game = game;
    private readonly List<WheelBet> laid = new();
    private void New() => Game.Changed();

    /// <summary>What there's to say: the game, the packs, what a number was.</summary>
    internal string Say() {
        var t = new StringBuilder(400); t.Append(Game.Say()); t.Append('/'); if(Now != null) Now.Say(t); t.Append('/'); if(Next != null) Next.Say(t); t.Append('/');
        if(promise.Print != null) t.Append(CardLetters.Of(promise.Print)); t.Append('.').Append(promise.Told); t.Append('/'); if(refused.Who.Length > 0) t.Append(refused.Who).Append(refused.N).Append(':').Append(refused.Why); return t.ToString();
    }

    /// <summary>What one of them says. (Theirs too who keeps it: the same way.)</summary>
    internal void Take(string who, CardSaid said, double now) {
        var gil = Extras.Terms.NoGil ? CardRules.MostGil : said.Gil;   // (only keeping score: nobody has to have it on them, whatever an older plugin says)
        last[who] = now; if(Game.Banked && !Care.Frozen && Game.Stage == CardStage.Shuffle) promise.Hears(who, said.Seed); var i = Game.SeatOf(who); if(i >= 0 && Math.Abs(Game.Seats[i].Gil - gil) >= 1000) { Game.Seats[i].Gil = gil; New(); } if(who == Game.Host && Math.Abs(Game.HostGil - gil) >= 1000) { Game.HostHas(gil); New(); }
        foreach(var w in said.Wishes.OrderBy(w => w.N)) {
            if(heard.TryGetValue(who, out var had) && w.N <= had) continue; heard[who] = w.N; if(Care.Frozen && w.What is CardWant.Do or CardWant.Bet or CardWant.Deal) continue; Wish(who, w, gil, now); i = Game.SeatOf(who); if(i >= 0) Game.Seats[i].Heard = w.N; New();
        }
        if(Game.Kind == CardKind.Roulette && !Care.Frozen && said.LayRound == Game.Round && Game.Stage == CardStage.Bets && (i = Game.SeatOf(who)) >= 0) {
            var s = Game.Seats[i]; laid.Clear(); foreach(var b in said.Lays) laid.Add(b with { Much = b.Much * Game.Small }); if((s.Done[0] != said.LayReady || !s.Lays.SequenceEqual(laid)) && Game.WheelLay(who, laid, said.LayReady)) New();
        }
        foreach(var s in said.Seals) foreach(var seal in new[] { Now, Next }) if(seal != null && seal.Id == s.Id && seal.Take(seal.IndexOf(who), s)) New();
    }
    private void Wish(string who, CardWish w, long gil, double now) {
        var g = Game;
        switch(w.What) {
            case CardWant.Sit: var why = who == g.Host && g.Hosted ? "You're the dealer." : who == g.Host && g.Banked ? "It's your bank they play against." : g.Sit(who, (int)Math.Min(w.A, 99), w.B, gil); if(why == CardGame.Full && g.Room > 0) { Frees(); why = g.Sit(who, -1, w.B, gil); if(why == CardGame.Full) why = "There's a seat for you as soon as this hand's over."; } if(!string.IsNullOrEmpty(why)) refused = (who, w.N, why); if(g.Kind == CardKind.Poker) Next = null; break;
            case CardWant.Leave: if(Care.Frozen) g.LeaveNow(who); else g.Leave(who); Drop(who); break;
            // (whoever's bank it is needn't ask anybody, nor wait till they've had their time)
            case CardWant.Without when w.A != 0 && who == g.Host && g.Banked && g.SeatOf(w.Who) is >= 0 and var o: Drop(w.Who); Skips(g.Seats[o]); break;
            case CardWant.Without: if(who != w.Who && Care.Of(w.Who) is { Asked: true } asks) asks.Says[who] = w.A != 0; break;
            case CardWant.Bank: if(Care.Waits.Find(q => q.Bank && q.Asked) is { } bank && who != bank.Who && w.B >= g.Small && w.B <= gil) Takes(who, w.B, gil, now); else if(who == Care.First && who != g.Host && g.Banked && w.B >= g.Small && w.B <= gil) wants = (who, w.B, gil); break;
            case CardWant.More: g.More(who, w.A); break;
            case CardWant.Away: patience.Forgets(who); if(g.SeatOf(who) is >= 0 and var i) g.Seats[i].Away = w.A != 0; break;
            // (which turn it was for: a second click isn't the next one's)
            case CardWant.Do: if((w.A >> 6) == g.TurnNo) { var act = (CardAct)(w.A & 63); if(g.Kind == CardKind.Poker ? g.Do(who, act, w.B) : g.Kind == CardKind.Blackjack && (act == CardAct.Fold ? Extras.Terms.Surrender && g.JackSurrenders(who) : g.JackDo(who, act, promise.Card))) turnTill = 0; } break;
            case CardWant.Bet: g.JackBet(who, w.B); break;
            case CardWant.Insure: if(Extras.Asking && w.B == g.Round && g.SeatOf(who) is >= 0 and var at && g.InsuresFor(at) > 0) Extras.Says(at, w.A != 0); break;
            case CardWant.Paid: g.Debts.Paid(who, w.Who, false); break;
            case CardWant.Got: g.Debts.Paid(who, w.Who, true); break;
            case CardWant.Deal: if(who == g.Host) clicked = true; break;
            case CardWant.Settle: if(who == g.Host && g.Quiet) g.SettleAll(); break;
        }
    }
    private TableExtras Extras => Care.Extras;
    /// <summary>What it's played by from the next round on.</summary>
    internal void Wants(TableTerms terms) { Extras.Wants(terms); New(); }
    private void To(CardStage stage, double now, double lasts) {
        // (what it came to lies there longer, where it's to go on slowly and nobody says when)
        if(stage == CardStage.Pay && (Extras.Terms.Pace == CardPace.Relaxed || Extras.Terms.Pace == CardPace.Dealer && !(HostClicks && Game.Hosted))) lasts += TableExtras.Rests; Game.To(stage); till = now + lasts; (dealt, clicked, clickTill) = (false, false, till + Extras.Clicks); New();
    }
    /// <summary>Long enough at it - and the dealer, if there's one, has turned the next one (or let it lie for eight seconds).</summary>
    private bool Goes(double now) { if(now < till) return false; if(!HostClicks || !Game.Hosted || clicked || now > clickTill) { clicked = false; return true; } return false; }
    /// <summary>What's waited for is the dealer.</summary>
    internal bool Asks(double now) => HostClicks && Game.Hosted && now >= till && !clicked && (Game.Kind == CardKind.Poker
        ? now <= clickTill && (Game.Turn < 0 && Game.Stage is >= CardStage.First and <= CardStage.River or CardStage.Pay or CardStage.Open)
        // At blackjack and roulette the dealer's clock starts with the first bet, even if the table sat empty.
        : Game.Stage == CardStage.Pay ? Extras.Terms.Pace == CardPace.Dealer : now <= turnTill && Game.Stage == CardStage.Bets && Game.Seats.Any(s => s.Bets[0] > 0));
    /// <summary>(Blackjack, roulette) what it came to has lain there long enough, for the dealer too if they're to say so.</summary>
    private bool Rested(double now) => now >= till && (Extras.Terms.Pace != CardPace.Dealer || Goes(now));
    /// <summary>Between two rounds, nothing on the table: the new terms. (A round of its own, so no bet still on its way counts in the old chips)</summary>
    private void Agrees() { var g = Game; if(Extras.Wanted is not { } terms || g.Stage != CardStage.Open && (g.Stage != CardStage.Bets || g.Seats.Any(s => s.Bets[0] > 0))) return; Extras.Agrees(g, terms); if(g.Stage == CardStage.Bets) g.BankRound(); New(); }
    /// <summary>(Blackjack) the dealer shows an ace: who'd insure their bet. True: that's still being asked.</summary>
    private bool Insures(double now) {
        var g = Game; if(!Extras.Terms.Insurance) return false; var open = false; for(var i = 0; i < g.Seats.Length; i++) open |= g.InsuresFor(i) > 0; if(!open) return false;
        if(!Extras.Asked(g.Round)) { Extras.Asks(g.Round); turnTill = now + Math.Min(g.Secs, InsureTakes); New(); }
        if(now < turnTill) for(var i = 0; i < g.Seats.Length; i++) if(g.InsuresFor(i) > 0 && g.Seats[i] is { Gone: false, Away: false, Leaves: false } && Extras.Says(i) == 0) return true;
        var natural = CardRules.Natural([g.Table[0], promise.Hole]); for(var i = 0; i < g.Seats.Length; i++) if(Extras.Says(i) == 2) g.JackInsured(i, natural); Extras.AsksNoMore(natural); turnTill = 0; New(); return false;
    }
    private const double InsureTakes = 20;
    internal double Left(double now) => turnTill > 0 ? Math.Max(0, turnTill - now) : 0;

    /// <summary>How long what's shown takes: the cards out, turned, the money across.</summary>
    internal static double DealTakes(int cards, float every) => every * cards + 1.35; internal const double TurnTakes = 1.5, FlopTakes = 2.1, PayTakes = 5.5, FoldTakes = 3.2, SweepTakes = .9;

    /// <param name="there">Whether they're here, and at it.</param>
    /// <param name="left">Whether they've gone elsewhere, not just gone: nobody waits for that.</param>
    /// <param name="online">Whether I am: not, and it all stands still. (It's not them who are gone, then)</param>
    /// <param name="afk">Whether they're there, but not at their keyboard.</param>
    internal void Step(double now, Func<string, bool> there, bool online = true, Func<string, bool>? left = null, Func<string, bool>? afk = null) {
        var g = Game; var by = Math.Clamp(now - stepAt, 0, 60); stepAt = now;
        if(!online) { offAt = now; Later(by); return; } if(offAt > 0) { offAt = 0; hostAt = aloneAt = now; foreach(var s in g.Seats) if(s.There) last[s.Who] = now; }
        // whoever isn't here any more: waited for a while, their seat stays theirs
        foreach(var s in g.Seats) {
            if(!s.There) continue; if(there(s.Who)) last[s.Who] = now; else if(!s.Leaves && left?.Invoke(s.Who) == true) { SealsGone(s.Who); if(Care.Frozen) g.LeaveNow(s.Who); else g.Leave(s.Who); Drop(s.Who); New(); continue; } if(!last.TryGetValue(s.Who, out var at)) last[s.Who] = at = now; var gone = now - at > Soon; if(gone == s.Gone) { if(gone) SealsGone(s.Who); continue; } s.Gone = gone; New();
            if(gone) { s.Does(CardAct.Gone); SealsGone(s.Who); if(s.Leaves) { g.Leave(s.Who); continue; } if(!s.Out) Wait(s.Who, false, now); continue; }
            // (back again: into the next hand, and it's their go afresh if it was. Their own keys are as good as the spare ones)
            s.Out = s.Away = false; Drop(s.Who); foreach(var seal in new[] { Now, Next }) if(seal?.IndexOf(s.Who) is >= 0 and var k && (seal.Lost >> k & 1) == 0) seal.Back(k); if(g.Turn >= 0 && g.Seats[g.Turn] == s) turnTill = 0; s.Does(CardAct.None);
        }
        // (kept for half an hour. Only people left at it who aren't there: for a minute)
        if(aloneAt == 0 || g.Hosted || g.Banked && there(g.Host) || g.Seats.Any(s => s.There && !(s.Gone && s.Out))) aloneAt = now;
        foreach(var s in g.Seats) if(s is { There: true, Gone: true, Out: true, Leaves: false, Plays: false } && (now - last.GetValueOrDefault(s.Who, now) > Kept || now - aloneAt > Alone)) { if(Care.Frozen) g.LeaveNow(s.Who); else g.Leave(s.Who); New(); }
        // the dealer, whoever's bank it is: the same. (Their own plugin keeps it, as a rule - this one does since theirs is gone)
        if(Me.Length > 0 && g.Host.Length > 0 && g.Host != Me && (g.Banked || g.Hosted)) {
            if(hostAt == 0 || there(g.Host)) hostAt = now; var gone = now - hostAt > Soon; if(gone && !hostOut && Care.Of(g.Host) == null) { Wait(g.Host, g.Banked, now); New(); } if(gone && Care.Of(g.Host) is { Asked: false } w && left?.Invoke(g.Host) == true) w.Till = now; if(!gone && (hostOut || Care.Of(g.Host) != null)) { hostOut = false; Drop(g.Host); New(); }
            var give = !gone && (g.Banked || g.Stage is CardStage.Open or CardStage.Pay) ? g.Host : string.Empty; if(Care.Give != give) { Care.Give = give; New(); }
        }
        if(Care.Frozen != (Me.Length > 0 && g.Banked && g.Host != Me)) { Care.Frozen ^= true; New(); }
        foreach(var s in g.Seats) if(s is { There: true, In: true, Folded: false } && Now?.IndexOf(s.Who) is >= 0 and var k && (Now.Lost >> k & 1) != 0 && g.Kind == CardKind.Poker && g.Stage is >= CardStage.First and <= CardStage.Show) { if(Now.Safe(k) && s.Money == 0) continue; g.Without(s.Who); s.Out = false; New(); }
        if(Next is { Lost: not 0 }) { Next = null; New(); }   // (somebody's come back without their part of it: another one)
        // (whoever put it up is back and would have their bank again: between two rounds)
        if(wants is { } back && (g.Stage == CardStage.Pay && now >= till || g.Stage == CardStage.Bets && !g.Seats.Any(s => s.Bets[0] > 0))) { wants = null; if(!Care.Frozen && Care.Waits.Count == 0) Takes(back.Who, back.Money, back.Gil, now); New(); }
        Asks_(now); if(Care.Frozen) { Later(by); return; } if(afk != null) Idles(now, afk); Agrees();
        if(g.Kind == CardKind.Poker) Poker(now); else if(g.Kind == CardKind.Roulette) Spins(now); else Jack(now);
    }
    private double aloneAt; private const double Kept = 1800;
    /// <summary>Somebody would sit down and it's full: the seat of whoever's been gone the longest.</summary>
    private void Frees() { CardSeat? o = null; foreach(var s in Game.Seats) if(s is { There: true, Gone: true, Out: true, Plays: false } && (o == null || last.GetValueOrDefault(s.Who) < last.GetValueOrDefault(o.Who))) o = s; if(o != null) { SealsGone(o.Who); if(Care.Frozen) Game.LeaveNow(o.Who); else Game.Leave(o.Who); New(); } }
    private void SealsGone(string who) { foreach(var seal in new[] { Now, Next }) if(seal?.IndexOf(who) is >= 0 and var k && (seal.Gone >> k & 1) == 0) { seal.Leaves(k); New(); } if(Next?.IndexOf(who) >= 0) Next = null; }
    /// <summary>All that's to happen at some time: so much later.</summary>
    private void Later(double by) { till += by; clickTill += by; patience.Later(by); if(goneAt > 0) goneAt += by; if(calledAt > 0) calledAt += by; if(offAt > 0) foreach(var w in Care.Waits) { w.Till += by; w.AskedAt += by; } }

    // ---- somebody isn't there: skipped till they are
    /// <summary>On without them: out of this round if it can be, sat out till they say they're back - or are to be seen to be.</summary>
    private void Skips(CardSeat s) {
        var g = Game; var theirs = g.Turn >= 0 && g.Seats[g.Turn] == s; if(g.Banked) { g.Without(s.Who); s.Out = s.Gone; } if(!s.Gone) { s.Away = true; patience.Skips(s.Who); } if(theirs) turnTill = 0; New();
    }
    /// <summary>Where nobody deals who could say so (poker, a wheel that spins itself) it goes on by itself without whoever holds it up and isn't at their keyboard. Back at it: they're in again.</summary>
    private void Idles(double now, Func<string, bool> afk) {
        var g = Game; foreach(var s in g.Seats) {
            if(!s.There || s.Gone) continue;
            if(s.Away) { if(patience.Back(s.Who, afk)) { s.Away = false; New(); } continue; }
            if(g.Banked && g.Hosted || !patience.Tried(now) || !(g.Kind == CardKind.Roulette ? !s.Done[0] : g.Turn >= 0 && g.Seats[g.Turn] == s)) continue; if(afk(s.Who)) Skips(s);
        }
    }

    // ---- somebody's gone
    private void Wait(string who, bool bank, double now, double had = 0) { if(Care.Of(who) == null) Care.Waits.Add(new CardWait { Who = who, Bank = bank, Till = now + Waits - Math.Clamp(had, 0, Waits - 3) }); }
    private void Drop(string who) { if(Care.Waits.RemoveAll(w => w.Who == who) > 0) New(); }
    /// <summary>Whether it's still open what's to be done about one of those who'd play now.</summary>
    private bool Waited { get { foreach(var w in Care.Waits) if(w.Who == Game.Host || Game.SeatOf(w.Who) is >= 0 and var i && !Game.Seats[i].Leaves && (Game.Seats[i].In || !Game.Seats[i].Away && Game.Seats[i].Money > 0)) return true; return false; } }
    private bool WaitedFor(int seat) => seat >= 0 && Game.Seats[seat].Gone && Care.Of(Game.Seats[seat].Who) != null;
    /// <summary>Their time's up: at poker it goes on without them, else everybody who's here is asked. On without them as soon as half of them say so; most would rather wait: that again.</summary>
    private void Asks_(double now) {
        var g = Game; for(var n = Care.Waits.Count - 1; n >= 0; n--) {
            var w = Care.Waits[n]; if(!w.Asked) { if(now >= w.Till && g.Kind == CardKind.Poker) GoesOn(n); else if(now >= w.Till) { (w.Asked, w.AskedAt, w.Till) = (true, now, now + Alone); w.Says.Clear(); New(); } continue; }
            int here = 0, goes = 0, stays = 0, goesBits = 0, staysBits = 0; void Says(string who, int bit) { here++; if(!w.Says.TryGetValue(who, out var go)) return; if(go) { goes++; goesBits |= 1 << bit; } else { stays++; staysBits |= 1 << bit; } }
            for(var i = 0; i < g.Seats.Length; i++) if(g.Seats[i] is { There: true, Gone: false, Leaves: false } s) Says(s.Who, i); if((g.Hosted || w.Says.ContainsKey(g.Host)) && g.Host != w.Who && Care.Of(g.Host) == null && !hostOut) Says(g.Host, 6);   // (a wheel that spins itself: only if they've looked on, and said something)
            if((w.Goes, w.Stays) != (goesBits, staysBits)) { (w.Goes, w.Stays) = (goesBits, staysBits); New(); } var late = now - w.AskedAt > Quiet;
            // (the bank: only once somebody else would be it)
            if(!w.Bank && (goes > 0 && (goes * 2 >= here || late && goes > stays) || goes + stays == 0 && now >= w.Till)) { GoesOn(n); continue; }
            if(stays * 2 > here || late && stays > 0 && stays >= goes) { (w.Asked, w.Till) = (false, now + Waits); w.Again++; w.Says.Clear(); (w.Goes, w.Stays) = (0, 0); New(); }
        }
    }
    private void GoesOn(int n) { var g = Game; var who = Care.Waits[n].Who; Care.Waits.RemoveAt(n); if(who == g.Host && g.SeatOf(who) < 0) hostOut = true; else g.Without(who, Now != null && Now.Safe(Now.IndexOf(who))); turnTill = 0; New(); }
    /// <summary>Somebody else is the bank: settled with the one before, and from here on it's theirs - and theirs to keep.</summary>
    private void Takes(string who, long money, long gil, double now) { var was = Game.Host; Game.NewBank(who, money, gil); Drop(was); promise.Gone(); (hostOut, hostAt) = (false, now); turnTill = calledAt = 0; To(CardStage.Open, now, .5); }
    /// <summary>What a player says of who else at it they can hear: whoever hears all of them can take over.</summary>
    internal void Hears(string who, string[] whom) { if(!hears.TryGetValue(who, out var had) || !had.AsSpan().SequenceEqual(whom)) hears[who] = whom; }
    private void Nexts() {
        var g = Game; var at = new List<(string Who, int Seat)>(); for(var i = 0; i < g.Seats.Length; i++) if(g.Seats[i] is { There: true, Gone: false } s) at.Add((s.Who, i)); if((g.Hosted || g.Banked) && g.Host != Me && !hostOut && Care.Of(g.Host) == null) at.Add((g.Host, -1));
        bool Knows(string a, string b) => a == b || (hears.TryGetValue(a, out var l) ? Array.IndexOf(l, b) >= 0 : trusts.Contains(a));
        // (whoever plays this hand first: they've the pack)
        var next = at.Where(a => a.Who != Me && at.All(b => b.Who == Me || Knows(a.Who, b.Who) && Knows(b.Who, a.Who)) && (hears.ContainsKey(a.Who) || trusts.Contains(a.Who))).OrderBy(a => a.Who == Care.First ? 0 : a.Seat >= 0 && g.Seats[a.Seat].Plays ? 1 : 2).ThenBy(a => a.Seat).Select(a => a.Who).Take(6).ToArray();
        if(!Care.Next.SequenceEqual(next)) { Care.Next.Clear(); Care.Next.AddRange(next); New(); }
    }
    /// <summary>What's told beside the table's line. (The time left in it: told again every few seconds, not each one.)</summary>
    internal string SayCare(double now) { if(Me.Length == 0) return string.Empty; Nexts(); (Care.Keeper, Care.Needs) = (Me, Now is { Locked: true, Pack.Length: 0 }); if(careNo != Game.No) { if(Now != null) Now.SayShares(Care); else { Array.Clear(Care.Need); Care.Shares = string.Empty; } } if(careNo != Game.No || now - careAt > 5 && Care.Waits.Count > 0) (careNo, careAt, careSaid) = (Game.No, now, Care.Say(now)); return careSaid; }

    // ---- taken over
    /// <summary>The table as it was told last, kept by me from now on. gone: how long whoever kept it has been gone; pack: this hand's, if I play in it; bank: what I know of the round, if it's my bank.</summary>
    internal static CardKeeper? After(string line, CardCare? care, string me, byte[]? pack, CardBankKeeps? bank, double gone, double now) {
        if(CardHeard.Of(line) is not { } t || me.Length == 0) return null; var g = t.Game; var was = gone <= 0 ? string.Empty : care?.Keeper is { Length: > 0 } w ? w : g.Host;   // (handed over, not lost: they're still there)
        var k = new CardKeeper(g) { Me = me, HostClicks = g.Hosted, stepAt = now, hostAt = now }; (k.Care.Reign, k.Care.First) = ((care?.Reign ?? 0) + 1, care?.First is { Length: > 0 } first ? first : g.Host); g.Changed(8);
        foreach(var s in g.Seats) if(s.There) { k.heard[s.Who] = s.Heard; k.last[s.Who] = s.Who == was && was != me || s.Gone ? now - Soon - .01 : now; if(s.Gone && !s.Out) k.Wait(s.Who, false, now, care?.Of(s.Who) is { } waits ? Waits - Math.Max(0, waits.Till - now) : gone); else if(s.Who == was && was != me) { s.Gone = true; s.Does(CardAct.Gone); k.Wait(was, false, now, gone); } }
        if(g.Host == was && was != me && (g.Banked || g.Hosted)) { k.hostAt = now - Soon - .01; k.Wait(was, g.Banked, now, gone); } if(care != null) foreach(var c in care.Waits) if(k.Care.Of(c.Who) is { Asked: false } own && c.Asked) (own.Asked, own.AskedAt, own.Till) = (true, now, Math.Max(c.Till, now + 10));
        if(g.Kind == CardKind.Poker) {
            k.till = now + .6; if(g.Stage == CardStage.Deal) { g.PokerVoid(); k.till = now + 1.5; } else if(g.Stage is >= CardStage.First and <= CardStage.Show && t.Now is { } seal) { seal.TakenOver(pack); k.Now = seal; if(care != null) for(var p = 0; p < seal.Many; p++) seal.Need[p] = seal.Got[p] = care.Need[p]; if(seal.IndexOf(was) is >= 0 and var i && was != me) seal.Leaves(i); } else if(g.Stage == CardStage.Pay) k.till = now + 2.5; else if(g.Stage is >= CardStage.First and <= CardStage.Show) { g.PokerVoid(); k.till = now + 1.5; } else if(g.Stage != CardStage.Open) g.To(CardStage.Open);
        } else if(g.Host == me) {
            // (my bank again, with all I knew of it: on where it stopped. Without: that round doesn't count)
            k.till = now + .8;
            if(k.promise.Is(bank, t.Print)) { if(g.Stage == CardStage.Shuffle) g.To(CardStage.Bets); if(g.Kind == CardKind.Blackjack && g.Stage is CardStage.Deal or CardStage.Play or CardStage.Dealer) k.promise.Shuffles(g.Round, Math.Max(bank!.At, g.Table.Count + g.Seats.Sum(s => s.Hands[0].Count + s.Hands[1].Count))); }
            else if(g.Stage is CardStage.Bets or CardStage.Pay or CardStage.Open) { if(g.Stage == CardStage.Bets) g.To(CardStage.Open); } else g.BankVoid();
        }
        if(care != null) foreach(var n in care.Next) if(n != me) k.trusts.Add(n); k.Care.Frozen = g.Banked && g.Host != me; if(care != null) { k.Care.Extras = care.Extras; g.Debts.OnlyCounts(care.Extras.Terms.NoGil); } return k;
    }
    /// <summary>What only this plugin knows of the round, for its own computer.</summary>
    internal CardBankKeeps? BankKeeps => promise.Keeps(Game.Round);

    private void Turns(double now) {
        var g = Game; if(g.Turn < 0) { turnTill = 0; return; } if(WaitedFor(g.Turn)) { turnTill = 0; return; }   // (their go, and they aren't here: no time runs)
        if(g.Seats[g.Turn] is { Out: true, Gone: true } o) { if(g.Kind == CardKind.Poker) g.Do(o.Who, CardAct.Fold, 0); else g.JackDo(o.Who, CardAct.Stand, promise.Card); New(); return; }
        var s = g.Seats[g.Turn]; if(!s.Away) { if(turnTill == 0) { patience.Starts(g, now); return; } if(now < turnTill) return; if(g.Kind == CardKind.Poker) Skips(s); }   // (sat out: nobody waits for that)
        turnTill = 0; if(g.Kind == CardKind.Poker) { if(!g.Do(s.Who, CardAct.Check, 0)) g.Do(s.Who, CardAct.Fold, 0); } else g.JackDo(s.Who, CardAct.Stand, promise.Card); New();
    }

    private void Poker(double now) {
        var g = Game; var who = g.Players(); var order = who.Select(i => g.Seats[i].Who).ToArray();
        // the next pack goes round, for those who'll be in it as it looks now
        if(order.Length >= 2 && (Next == null || !Next.Order.SequenceEqual(order)) && g.Stage != CardStage.Deal) { Next = new CardSeal(++sealId & 0x3FFFFFF, order); New(); } else if(order.Length < 2 && Next != null) { Next = null; New(); }
        switch(g.Stage) {
            case CardStage.Open or CardStage.Shuffle:
                if(order.Length < 2) { if(g.Stage != CardStage.Open) To(CardStage.Open, now, 0); if(g.Seats.Any(s => s.Leaves)) { g.Between(); New(); } break; }
                if(Waited) { till = Math.Max(till, now + .8); clickTill = till + Extras.Clicks; if(g.Seats.Any(s => s.Leaves)) { g.Between(); New(); } break; }   // (who's in the next one isn't known yet)
                if(g.Stage == CardStage.Open) { if(Goes(now)) To(CardStage.Shuffle, now, g.Round == 0 ? 2.5 : 1.2); break; }
                if(now >= till && Next is { Ready: true } && Next.Order.SequenceEqual(order) && g.PokerStart(who)) { (Now, Next) = (Next, null); To(CardStage.Deal, now, DealTakes(2 * order.Length, CardTable.DealEvery(g))); }
                break;
            case CardStage.Deal:
                if(g.PokerDone) { g.PokerVoid(); To(CardStage.Pay, now, 1.5); break; }
                if((Now!.Gone & ~Now.GaveHoles) != 0) { if(Waited) break; g.PokerVoid(); To(CardStage.Pay, now, 1.5); break; }
                if(now >= till && Enumerable.Range(0, Now.Many).All(i => (Now.HasCards >> i & 1) != 0 || (Now.Gone >> i & 1) != 0)) { g.PokerBlinds(); turnTill = 0; till = now; New(); }
                break;
            case CardStage.First or CardStage.Flop or CardStage.Turn or CardStage.River: Street(now); break;
            case CardStage.Show:
                // (theirs, one after the other as the keys come)
                for(var i = 0; i < g.Seats.Length; i++) if(g.Seats[i].Plays && Now!.IndexOf(g.Seats[i].Who) is >= 0 and var k) for(var c = 0; c < 2; c++) if(g.Seats[i].Hands[0][c] < 0 && Now.Open(c * Now.Many + k) is >= 0 and var card) { g.Seats[i].Hands[0][c] = card; New(); }
                if(g.PokerDone || g.Seats.All(s => !s.Plays || s.Hands[0].All(c => c >= 0))) {
                    // (nobody's left to bet, and there are cards to come: those, one round after another)
                    if(!g.PokerDone && g.Table.Count < 5) { if(now >= till) To(g.Table.Count == 0 ? CardStage.Flop : g.Table.Count == 3 ? CardStage.Turn : CardStage.River, now, 0); }
                    else if(now >= till) { var alone = g.PokerDone; var put = g.Seats.Select(s => s.Put).ToArray(); var shown = CardLosers.Shown(g); g.PokerPay(); if(shown) Extras.Dares(CardLosers.Loser(g, put)); To(CardStage.Pay, now, alone ? FoldTakes : PayTakes); }
                } else if(Waited) till = now; else if(now > till + Gone) { g.PokerVoid(); To(CardStage.Pay, now, 1.5); }
                break;
            case CardStage.Pay: if(Goes(now)) { g.Between(); Now = null; To(CardStage.Open, now, .3); } break;
        }
    }
    private void Street(double now) {
        var g = Game; var need = g.Stage switch { CardStage.Flop => 3, CardStage.Turn => 4, CardStage.River => 5, _ => 0 };
        if(g.Table.Count < need && !g.PokerDone) {
            // (whoever's gone and left no spare with anybody: it can't be finished)
            var first = 2 * Now!.Many; var ready = true; for(var k = g.Table.Count; k < need; k++) ready &= Now.Opens(first + k);
            if(ready) { for(var k = g.Table.Count; k < need; k++) g.Table.Add(Now.Open(first + k)); (dealt, till) = (true, now + (need == 3 ? FlopTakes : TurnTakes)); g.NobodysTurn(); New(); goneAt = 0; if(g.Table.Contains(CardRules.Hidden)) { g.PokerVoid(); To(CardStage.Pay, now, 1.5); } }
            else { if(goneAt == 0 || Waited) goneAt = now; if(now - goneAt > ((Now.Gone & Now.All) != 0 ? 8 : Gone + 10)) { goneAt = 0; g.PokerVoid(); To(CardStage.Pay, now, 1.5); } }
            return;
        }
        if(dealt) { if(now < till) return; dealt = false; if(g.Seats.Count(s => s.Plays && s.Money > 0) <= 1 && g.Seats.Count(s => s.Plays) > 1) { To(CardStage.Show, now, .6); return; } g.StreetBegins(); turnTill = 0; New(); }
        if(g.Turn >= 0) { Turns(now); if(g.Turn >= 0) return; till = now + .9; }
        if(now < till) return;
        // the round's over: into the middle with it, on to the next
        if(g.Seats.Any(s => s.Bet > 0)) { g.StreetEnds(); till = now + SweepTakes; (clicked, clickTill) = (false, till + Extras.Clicks); New(); return; }
        if(g.PokerDone) { To(CardStage.Show, now, 0); return; }
        if(g.Seats.Count(s => s.Plays && s.Money > 0) <= 1) { if(g.Seats.Any(s => s.Plays && s.Hands[0].Contains(CardRules.Hidden))) { To(CardStage.Show, now, .8); return; } }
        if(!Goes(now)) return;
        To(g.Stage switch { CardStage.First => CardStage.Flop, CardStage.Flop => CardStage.Turn, CardStage.Turn => CardStage.River, _ => CardStage.Show }, now, g.Stage == CardStage.River ? .8 : 0);
    }

    private void Jack(double now) {
        var g = Game;
        switch(g.Stage) {
            case CardStage.Open: promise.Promises(); To(CardStage.Bets, now, 1); break;
            case CardStage.Bets:
                if(promise.Print == null) { promise.Promises(); New(); }
                if(g.Seats.Any(s => s.Leaves)) { var keep = g.Seats.Select(s => s.Leaves ? 0 : s.Bets[0]).ToArray(); foreach(var s in g.Seats) if(s.Leaves) { s.Money += s.Bets[0]; s.Bets[0] = 0; } g.Between(); for(var i = 0; i < keep.Length; i++) if(g.Seats[i].There) g.Seats[i].Bets[0] = keep[i]; New(); }
                if(!g.Seats.Any(s => s.Bets[0] > 0)) { turnTill = 0; clicked = false; break; } if(Waited) { if(turnTill > 0) turnTill = Math.Max(turnTill, now + 6); clicked = false; break; }
                // (the dealer deals; or it's dealt once everybody's in, or the time for it is over)
                if(turnTill == 0) { patience.Starts(g, now); New(); }
                if(now < till || !(clicked || now >= turnTill || !HostClicks && g.AllBet())) break;
                clicked = false;
                turnTill = 0; AskParts(now); break;
            case CardStage.Shuffle:
                if(!AllParts(now)) break; promise.Shuffles(g.Round + 1);
                if(g.JackDeal(promise.Card)) { promise.Hides(g.Table[1]); g.Table[1] = CardRules.Hidden; To(CardStage.Deal, now, DealTakes(2 * g.Seats.Count(s => s.In) + 2, CardTable.DealEvery(g))); } break;
            case CardStage.Deal: if(now >= till && !Insures(now)) { g.JackBegins(promise.Hole); if(g.Stage == CardStage.Dealer) To(CardStage.Dealer, now, .8); turnTill = 0; New(); } break;
            case CardStage.Play: Turns(now); if(g.Stage == CardStage.Dealer) To(CardStage.Dealer, now, 1.1); break;
            case CardStage.Dealer:
                if(now < till) break;
                if(g.Table[1] < 0) { g.Table[1] = promise.Hole; till = now + 1.2; New(); break; }
                if(g.JackDealerDraws()) { g.Table.Add(promise.Card()); till = now + 1.15; New(); break; }
                promise.Tells(g.Round); g.JackPay(); Extras.Dares(CardLosers.Loser(g)); To(CardStage.Pay, now, 4.2); break;
            case CardStage.Pay: if(Rested(now)) { g.Between(); To(CardStage.Bets, now, .5); } break;
        }
    }
    private void Spins(double now) {
        var g = Game; void Promise() { promise.Promises(); New(); }
        switch(g.Stage) {
            case CardStage.Open: Promise(); To(CardStage.Bets, now, .5); break;
            case CardStage.Bets:
                if(promise.Print == null) Promise(); if(g.Seats.Any(s => s.Leaves)) { for(var i = 0; i < g.Seats.Length; i++) if(g.Seats[i].Leaves) { g.Seats[i].Money += g.Seats[i].Bets[0]; g.Seats[i].Bets[0] = 0; g.Seats[i].Lays.Clear(); } var keep = g.Seats.Select(s => (s.Bets[0], s.Done[0], s.Lays.ToArray())).ToArray(); g.Between(); for(var i = 0; i < keep.Length; i++) if(g.Seats[i].There) { (g.Seats[i].Bets[0], g.Seats[i].Done[0]) = (keep[i].Item1, keep[i].Item2); g.Seats[i].Lays.AddRange(keep[i].Item3); } New(); }
                if(!g.Seats.Any(s => s.Bets[0] > 0)) { turnTill = calledAt = 0; clicked = false; break; } if(Waited) { if(turnTill > 0) turnTill = Math.Max(turnTill, now + 6); clicked = false; calledAt = 0; break; }
                // (the dealer spins it; or it goes once everybody's said that's all, or the time for it is over)
                if(turnTill == 0) { patience.Starts(g, now); New(); } // (called: a moment for what's on its way)
                if(clicked && calledAt == 0) calledAt = now + .9; if(now < till || !(calledAt > 0 && now > calledAt || now > turnTill || g.AllLaid())) break; clicked = false; turnTill = calledAt = 0;
                AskParts(now); break;
            case CardStage.Shuffle: if(!AllParts(now)) break; g.WheelSpin(promise.Number(g.Round + 1)); To(CardStage.Play, now, Wheel.Lasts); break;
            case CardStage.Play: if(now < till) break; promise.Tells(g.Round); g.WheelPay(); Extras.Dares(CardLosers.Loser(g)); To(CardStage.Pay, now, 6.2); break;
            case CardStage.Pay: if(Rested(now)) { g.Between(); To(CardStage.Bets, now, .3); } break;
        }
    }
}

/// <summary>The table's line, taken apart again.</summary>
internal sealed class CardHeard {
    public CardGame Game { get; private set; } = null!; public CardSeal? Now { get; private set; } public CardSeal? Next { get; private set; } public byte[]? Print { get; private set; } public string Told { get; private set; } = string.Empty; public string Refused { get; private set; } = string.Empty; public string Why { get; private set; } = string.Empty; public int RefusedN { get; private set; }
    internal static CardHeard? Of(string line) {
        var p = line.Split('/'); if(p.Length != 5 || line.Length > 7000 || CardGame.Hear(p[0]) is not { } g) return null; var h = new CardHeard { Game = g };
        if(p[1].Length > 0 && (h.Now = CardSeal.Hear(p[1])) == null || p[2].Length > 0 && (h.Next = CardSeal.Hear(p[2])) == null) return null; var dot = p[3].IndexOf('.'); if(dot < 0) return null; if(dot > 0) h.Print = CardLetters.Bytes(p[3][..dot]); h.Told = p[3][(dot + 1)..];
        if(p[4].Length > 5 && p[4].IndexOf(':') is > 4 and var colon && int.TryParse(p[4][4..colon], out var n)) (h.Refused, h.RefusedN, h.Why) = (p[4][..4], n, p[4][(colon + 1)..] is { Length: < 60 } why ? why : string.Empty); return h;
    }
}
