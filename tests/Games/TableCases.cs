using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

// What a card table can be opened with beside its game (TableTerms, TableExtras), by the table's own clock: how fast it goes on, dares, other rules from the next round on, surrender and insurance.
internal static class TableCases {
    private static readonly string[] all = ["anna", "bert", "carl"];
    private static object New(string type) => Activator.CreateInstance(Headless.Dll.GetType("SlappyProps." + type)!, true)!;
    private static object Value(string type, int at) => Enum.ToObject(Headless.Dll.GetType("SlappyProps." + type)!, at);
    private static dynamic Terms(int pace = 0, bool dares = false, bool noGil = false, bool surrender = false, bool insurance = false, long min = 1_000_000, int secs = 600, params string[] list) {
        var t = New("TableTerms"); foreach(var (name, value) in new (string, object)[] { ("Min", min), ("Secs", secs), ("Pace", Value("CardPace", pace)), ("ForDares", dares), ("NoGil", noGil), ("Surrender", surrender), ("Insurance", insurance), ("Dares", ((Open)Open.Kind("TableTerms").Fit(list)).It!) }) Headless.Set(t, name, value); return Open.Of(t);
    }

    /// <summary>One table, and whoever's at it.</summary>
    private sealed class Table {
        internal readonly dynamic G, K; internal double Now = 1; private int wishes = 1; private readonly bool asks;
        internal Table(int kind, dynamic terms, bool hosted = true) {
            asks = kind != 2; G = Open.Kind("CardGame").Make(kind, hosted, 1_000_000L, 0L, 0L, 600); G.Opens(1, "host", 900_000_000L); if(kind > 0) G.BankIs(800_000_000L); K = Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardKeeper")!, Headless.Any, null, [((Open)G).It], null)!); K.HostClicks = hosted;
            K.Care.Extras.Agrees(G, terms); foreach(var who in all) G.Sit(who, -1, 50_000_000L, 90_000_000L);
        }
        internal dynamic Extras => K.Care.Extras; internal string Stage => G.Stage.ToString(); internal dynamic Seat(int i) => G.Seats[i]; internal string Turn => (int)G.Turn < 0 ? "" : (string)G.Seats[(int)G.Turn].Who;
        private dynamic Said(string who) { var said = Open.Of(New("CardSaid")); said.Gil = 90_000_000L; said.Seed = who + "xy"; return said; }
        internal void Wants(string who, int what, long a, long b = 0, string whom = "") { var said = Said(who); ((IList)((Open)said.Wishes).It!).Add(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardWish")!, ++wishes, Value("CardWant", what), a, b, whom)); K.Take(who, said, Now); }
        internal void Does(string who, int act) => Wants(who, 4, (long)(int)G.TurnNo << 6 | (long)act);
        internal void Goes(double secs) { for(var till = Now + secs; Now < till;) { Now += .1; if(asks || Stage != "Bets") foreach(var who in all) K.Take(who, Said(who), Now); K.Step(Now, (Func<string, bool>)(_ => true)); } }
        internal double Till(double most, Func<bool> what) { var from = Now; while(!what() && Now - from < most) Goes(.1); return Now - from; }
        internal void Bets(long much = 0) { foreach(var who in all) Open.Kind("BlackjackRules").JackBet(G, who, much > 0 ? much : (long)G.Big); }
        internal long Money() { long sum = (long)G.Bank; for(var i = 0; i < 5; i++) sum += (long)Seat(i).Money + (long)Seat(i).Bets[0] + (long)Seat(i).Bets[1]; return sum; }
        /// <summary>As everybody hears it.</summary>
        internal dynamic Heard() => Open.Kind("CardHeard").Of((string)K.Say());
    }

    internal static void Run(Action<bool, string, object?> check) {
        // told, and heard again: quotes and all. Nothing special: nothing. Nonsense: as if nothing had been said
        var extras = Open.Kind("TableExtras"); var jack = new Table(1, Terms(2, true, true, true, true, list: ["Say \"hi\" / wave", "Tanz\u00e9 \u2665", new string('x', 90), " ", "two\nlines"]));
        jack.Extras.Dares("bert"); string line = jack.Extras.Say(); var back = extras.Hear(line); check((string)back.Say() == line && line.Length < 1000, "terms: told and heard", line);
        check((int)back.Terms.Dares.Length == 4 && (string)back.DareWho == "bert" && ((string)back.Dare).Length is > 0 and <= 60 && (bool)back.Terms.NoGil && (bool)back.Terms.Insurance && back.Terms.Pace.ToString() == "Dealer", "terms: all of it", line);
        check((string)new Table(1, Terms()).Extras.Say() == "", "nothing special: something's told", null); var random = new Random(5);
        for(var i = 0; i < 3000; i++) { var bad = line.ToCharArray(); for(var n = 0; n < 3; n++) bad[random.Next(bad.Length)] = (char)random.Next(1, 300); try { var x = extras.Hear(new string(bad)[..random.Next(bad.Length)]); _ = (string)x.Dare + (string)x.Say(); } catch(Exception ex) { check(false, "nonsense heard: thrown", ex.Message); break; } }
        // how long what a round came to lies there
        double Rests(int pace, bool hosted = true, int kind = 1) { var t = new Table(kind, Terms(pace), hosted); t.K.To(Value("CardStage", 11), t.Now, 1.0); return t.Till(200, () => t.Stage != "Pay"); }
        check((string)Value("CardStage", 11).ToString()! == "Pay", "which stage that is", Value("CardStage", 11)); check(Rests(0) is > .8 and < 1.4 && Rests(1) is > 10.8 and < 11.4 && Rests(2) >= 199, "blackjack: the pace", (Rests(0), Rests(1), Rests(2)));
        check(Rests(0, true, 0) is > 8.5 and < 9.5 && Rests(1, true, 0) is > 40 and < 41.6 && Rests(2, true, 0) >= 199, "poker with a dealer: the pace", (Rests(0, true, 0), Rests(1, true, 0), Rests(2, true, 0))); check(Rests(2, false, 0) is > 10.8 and < 11.4 && Rests(2, false, 2) is > 10.8 and < 11.4, "nobody deals: it goes on all the same", (Rests(2, false, 0), Rests(2, false, 2)));
        var waits = new Table(1, Terms(2)); waits.K.To(Value("CardStage", 11), waits.Now, 1.0); waits.Goes(20); check((bool)waits.K.Asks(waits.Now), "the dealer isn't asked to go on", null); waits.Wants("host", 9, 0); waits.Goes(.3); check(waits.Stage == "Bets", "the dealer's click", waits.Stage);
        // many rounds of blackjack, whatever they do: nothing's made or lost on the way, and the cards are always as promised
        int surrendered = 0, insured = 0, paid = 0, dared = 0, rounds = 0; var by = new Table(1, Terms(0, true, false, true, true, list: ["one", "two", "three"])); var all_ = by.Money(); byte[]? print = null; var last = 0;
        for(var again = 0; again < 1200 && rounds < 500; again++) {
            by.Till(30, () => by.Stage == "Bets"); by.Goes(1.2); foreach(var who in all) { var s = by.Seat((int)by.G.SeatOf(who)); if((long)s.Money < 10_000_000) { all_ += 40_000_000; s.Money = (long)s.Money + 40_000_000; s.Bought = (long)s.Bought + 40_000_000; } } by.Bets((long)by.G.Big * random.Next(1, 8)); by.K.clicked = true; print = ((object?)by.Heard().Print as Open)?.It as byte[];
            var from = by.Now; var asked = false; while(by.Stage != "Pay" && by.Now - from < 300) {
                by.Goes(.1); if((bool)by.Extras.Asking) { if(!asked) { asked = true; foreach(var who in all) by.Wants(who, 14, random.Next(2), (int)by.G.Round); for(var i = 0; i < 3; i++) if((int)by.Extras.Says(i) == 2) insured++; } }
                else if(by.Stage == "Play" && by.Turn is { Length: > 0 } who) { var i = (int)by.G.Turn; var may = (bool)Open.Kind("BlackjackRules").MaySurrender(by.G, i); var act = random.Next(6) switch { 0 when may => 1, 1 => 10, 2 => 11, 3 => 8, _ => 9 }; by.Does(who, act); if(act == 1) { surrendered++; if(!(bool)by.Seat(i).Folded) check(false, "surrender: refused", null); } }
                if(by.Money() != all_) { check(false, $"round {rounds}: chips made or lost, {by.Stage}", by.Money() - all_); return; }
            }
            rounds++; for(var i = 0; i < 3; i++) if((int)by.Extras.Says(i) == 3) paid++; var heard = by.Heard(); check(heard is not null, "a round, told", rounds); if((string)heard.Told is { Length: > 0 } told && Open.Kind("CardPromise").Check(print, told, heard.Game, "") is false) { check(false, $"round {rounds}: an honest one taken for a false one", told); return; }
            if((int)by.Extras.DareNo != last) { dared++; last = (int)by.Extras.DareNo; }
        }
        check(rounds == 500 && surrendered > 40 && insured > 20 && paid > 3 && dared > 300, "500 rounds: something never came up", (rounds, surrendered, insured, paid, dared));
        // surrendered: half of it back, and it stays the bank's whatever the dealer has
        (bool, long) Gives() { for(var i = 0; i < 40; i++) { var t = new Table(1, Terms(surrender: true)); t.Goes(3); t.Bets(100_000); t.K.clicked = true; t.Till(20, () => t.Stage is "Play" or "Pay"); if(t.Turn != "anna") continue; t.Does("anna", 1); var fold = (bool)t.Seat(0).Folded; t.Till(200, () => { if(t.Turn.Length > 0) t.Does(t.Turn, 9); return t.Stage == "Pay"; }); return (fold, (long)t.Seat(0).Money - 50_000_000); } return default; }
        check(Gives() is (true, -50_000), "surrender: half back", Gives()); var not = new Table(1, Terms()); not.Goes(3); not.Bets(); not.K.clicked = true; not.Till(20, () => not.Stage is "Play" or "Pay"); if(not.Turn.Length > 0) { var who = not.Turn; not.Does(who, 1); check(not.Turn == who, "surrender where it isn't played", not.Turn); }
        // everybody's: the dealer doesn't draw any more. And what insurance pays
        { var drew = 0; var seen = 0; for(var i = 0; i < 60; i++) { var t = new Table(1, Terms(surrender: true)); t.Goes(3); t.Bets(); t.K.clicked = true; t.Till(20, () => t.Stage is "Play" or "Pay"); for(var n = 0; n < 3 && t.Turn.Length > 0; n++) t.Does(t.Turn, 1); if((bool)t.Seat(0).Folded && (bool)t.Seat(1).Folded && (bool)t.Seat(2).Folded) { seen++; t.Till(30, () => t.Stage == "Pay"); if((int)t.G.Table.Count > 2) drew++; } } check(seen > 10 && drew == 0, "everybody's surrendered, and the dealer draws", (seen, drew)); }
        foreach(var natural in new[] { true, false }) { var t = new Table(1, Terms(insurance: true)); t.Goes(3); t.Bets(100_000); t.Seat(0).In = true; t.G.Table.Clear(); t.G.Table.Add(0); t.G.Table.Add(-1); long bank = t.G.Bank, had = t.Seat(0).Money; Open.Kind("BlackjackRules").JackInsured(t.G, 0, natural); check((long)t.Seat(0).Money - had == (natural ? 100_000 : -50_000) && (long)t.G.Bank - bank == (natural ? -100_000 : 50_000), natural ? "insurance, the dealer's twenty-one" : "insurance, lost", (long)t.Seat(0).Money - had); }
        // nobody answers: it isn't waited for long, and nobody's insured
        for(var i = 0; i < 300; i++) { var t = new Table(1, Terms(insurance: true)); t.Goes(3); t.Bets(); t.K.clicked = true; t.Till(20, () => (bool)t.Extras.Asking || t.Stage is "Play" or "Pay"); if(!(bool)t.Extras.Asking) continue; var took = t.Till(100, () => !(bool)t.Extras.Asking); check(took is > 18 and < 21 && (long)t.Seat(0).Money == 50_000_000 - (long)t.G.Big, "insurance: nobody answers", took); break; }
        // for dares alone nobody owes anybody; else they do
        foreach(var none in new[] { true, false }) { var t = new Table(1, Terms(0, true, none, list: ["one"])); t.Goes(2); t.Seat(0).Money = 60_000_000L; t.G.Leave("anna"); check(((int)t.G.Debts.Count == 0) == none, none ? "for dares: somebody owes something" : "for gil: nobody owes", (int)t.G.Debts.Count); }
        // whose the dare is
        var lost = new Table(1, Terms(0, true, list: ["one"])); void Came(int i, int act, long much) { var s = lost.Seat(i); s.In = true; s.Did = Value("CardAct", act); s.DidFor = much; } string Loser() => (string)Open.Kind("CardLosers").Loser(lost.G);
        Came(0, 13, 100); Came(1, 13, 300); Came(2, 14, 0); check(Loser() == "bert", "the most lost", Loser()); lost.Seat(1).Away = true; check(Loser() == "anna", "somebody who isn't there", Loser()); Came(0, 12, 900); Came(1, 12, 50); check(Loser() == "host", "the dealer's", Loser()); Came(0, 14, 0); Came(1, 14, 0); check(Loser() == "", "nobody lost", Loser());
        // other terms: not in the middle of a round, and a bet on its way in the old chips isn't one
        var other = new Table(1, Terms(secs: 30)); other.Goes(3); other.Bets(); other.K.Wants(Terms(min: 4_000_000, secs: 15)); other.Goes(1); check((int)other.G.Secs == 30 && (long)other.G.Min == 1_000_000, "new terms with bets on the table", other.G.Secs); other.K.clicked = true; other.Till(200, () => { if(other.Turn.Length > 0) other.Does(other.Turn, 9); return other.Stage == "Pay"; }); check((int)other.G.Secs == 30, "new terms before it's paid", other.G.Secs);
        other.Till(20, () => other.Stage == "Bets"); other.Goes(.3); var now = other.Heard().Game; check((int)now.Secs == 15 && (long)now.Min == 4_000_000 && other.Extras.Wanted is null, "new terms from the next round on: told", now.Secs); var wheel = new Table(2, Terms(), false); wheel.Goes(2); var round = (int)wheel.G.Round; wheel.K.Wants(Terms(min: 9_000_000)); wheel.Goes(.3); check((int)wheel.G.Round == round + 1 && (long)wheel.G.Min >= 9_000_000 && wheel.Stage == "Bets", "a wheel nobody's bet on: at once, in a round of its own", wheel.G.Round);
    }
}
