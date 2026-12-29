using System;
using System.Security.Cryptography;
using System.Text;

namespace SlappyProps;

/// <summary>What's told of a table beside its game and who keeps it: its terms, the last dare, who's insured. Apart from the rest, so an older version plays on without it.</summary>
internal sealed class TableExtras {
    internal TableTerms Terms { get; private set; } = new();
    /// <summary>(Whoever keeps it) what it's to be from the next round on.</summary>
    internal TableTerms? Wanted { get; private set; }
    /// <summary>The last dare: a new number each time, whose it is, which on the list.</summary>
    internal int DareNo { get; private set; } internal string DareWho { get; private set; } = string.Empty; private int dareWhich = -1;
    internal string Dare => dareWhich >= 0 && dareWhich < Terms.Dares.Length ? Terms.Dares[dareWhich] : string.Empty;
    /// <summary>The dealer shows an ace, and everybody's asked whether they'd insure their bet.</summary>
    internal bool Asking { get; private set; } private int askedRound = -1; private readonly int[] says = new int[CardGame.JackSeats];   // (0: nothing yet, 1: no, 2: yes; once the dealer's looked 3: paid, 4: lost)

    internal void Wants(TableTerms terms) => Wanted = terms;
    /// <summary>From now on it's played by those.</summary>
    internal void Agrees(CardGame g, TableTerms terms) {
        (Terms, Wanted) = (terms, null); g.Stakes(terms.Min, terms.Most, terms.Big, terms.Secs); if(g.Kind == CardKind.Blackjack) (g.Splits, g.Charlie) = (terms.Splits, terms.Charlie); g.Debts.OnlyCounts(terms.NoGil);
    }
    /// <summary>Somebody's lost: one of the list for them, not the one there was last.</summary>
    internal void Dares(string who) {
        if(!Terms.ForDares || Terms.Dares.Length == 0 || who.Length == 0) return; var many = Terms.Dares.Length; var next = RandomNumberGenerator.GetInt32(many); if(many > 1 && next == dareWhich) next = (next + 1 + RandomNumberGenerator.GetInt32(many - 1)) % many;
        (DareNo, DareWho, dareWhich) = (DareNo % 1023 + 1, who, next);
    }
    internal bool Asked(int round) => askedRound == round;
    internal void Asks(int round) { (Asking, askedRound) = (true, round); Array.Clear(says); }
    /// <summary>The dealer's looked: paid, or it's the bank's.</summary>
    internal void AsksNoMore(bool paid) { Asking = false; for(var i = 0; i < says.Length; i++) if(says[i] == 2) says[i] = paid ? 3 : 4; }
    internal int Says(int seat) => seat >= 0 && seat < says.Length ? says[seat] : 0;
    internal void Says(int seat, bool yes) { if(seat >= 0 && seat < says.Length) says[seat] = yes ? 2 : 1; }

    /// <summary>How long a dealer may take before it goes on by itself; how much longer what a round came to stays there.</summary>
    internal double Clicks => Terms.Pace switch { CardPace.Relaxed => 30, CardPace.Dealer => double.PositiveInfinity, _ => 8 };
    internal const double Rests = 10;

    // ---- told, and heard: after the table's line and who keeps it. Nothing special about it: nothing

    internal string Say() {
        if(Terms.Plain) return string.Empty; var t = new StringBuilder(80); t.Append('1'); CardLetters.PutBits(t, (int)Terms.Pace);
        CardLetters.PutBits(t, (Terms.ForDares ? 1 : 0) | (Terms.NoGil ? 2 : 0) | (Terms.Surrender ? 4 : 0) | (Terms.Insurance ? 8 : 0) | (Asking ? 16 : 0)); CardLetters.Put(t, DareNo); CardLetters.PutName(t, DareWho); CardLetters.PutBits(t, dareWhich + 1);
        foreach(var s in says) CardLetters.PutBits(t, s); t.Append('/'); if(Terms.ForDares) t.Append(string.Join('\n', Terms.Dares)); return t.ToString();
    }
    /// <summary>Read back. Nothing, or nothing of the sort: as every table was before.</summary>
    internal static TableExtras Hear(string t) {
        var none = new TableExtras(); if(t.Length is < 12 or > 1000 || t[0] != '1' || t.IndexOf('/') is not (> 0 and var cut)) return none; var x = new TableExtras(); var at = 1; var told = t[..cut];
        if(!CardLetters.Bits(told, ref at, out var pace) || !CardLetters.Bits(told, ref at, out var f) || !CardLetters.Get(told, ref at, out var no, 1023) || !CardLetters.Name(told, ref at, out var who) || !CardLetters.Bits(told, ref at, out var which)) return none;
        for(var i = 0; i < x.says.Length; i++) if(!CardLetters.Bits(told, ref at, out x.says[i])) return none;
        x.Terms = new() { Pace = (CardPace)Math.Min(pace, (int)CardPace.Dealer), ForDares = (f & 1) != 0, NoGil = (f & 2) != 0, Surrender = (f & 4) != 0, Insurance = (f & 8) != 0, Dares = TableTerms.Fit(t[(cut + 1)..].Split('\n')) };
        (x.Asking, x.DareNo, x.DareWho, x.dareWhich) = ((f & 16) != 0, no, who, which - 1); return x;
    }
}
