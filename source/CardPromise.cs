using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace SlappyProps;

/// <summary>What a round against the bank comes from: a number whose print's told before the bets, and everybody's part, asked for after them.</summary>
internal sealed class CardPromise {
    internal const string NoPart = "AAAAAA";
    private byte[]? secret; internal byte[]? Print { get; private set; }   // (the number for this round, and its print, told before)
    internal string? Told { get; private set; }                   // (the last round's number, for everybody to check: "round.secret.seeds")
    private string[] seeds = Array.Empty<string>(); private readonly Dictionary<string, string> seedOf = new();
    private int[] shoe = Array.Empty<int>(); private int shoeAt; internal int Hole { get; private set; } = CardRules.Hidden;

    internal void Promises() { secret = RandomNumberGenerator.GetBytes(16); Print = CardShoe.Print(secret); }
    /// <summary>(Somebody else's bank) nothing of it any more.</summary>
    internal void Gone() => (secret, Print, Told) = (null, null, null);

    // ---- everybody's part of it
    internal void Asks() => seedOf.Clear();
    internal void Hears(string who, string part) { if(part != NoPart) seedOf[who] = part; }
    internal bool Has(string who) => seedOf.ContainsKey(who);
    /// <summary>All of theirs together. False: there's nobody.</summary>
    internal bool Mixes(IEnumerable<string> who) { Told = null; seeds = who.Select(w => w + seedOf[w]).ToArray(); return seeds.Length > 0; }

    // ---- what comes of it
    internal void Shuffles(int round, int at = 0) => (shoe, shoeAt) = (CardShoe.Order(secret!, round, seeds), at);
    internal int Card() => shoeAt < shoe.Length ? shoe[shoeAt++] : shoe[shoeAt++ % shoe.Length];
    /// <summary>The dealer's other card, till it's turned.</summary>
    internal void Hides(int card) => Hole = card;
    internal int Number(int round) => CardShoe.Number(secret!, round, seeds, Wheel.Numbers);
    /// <summary>It's over: now everybody may know, and the next round has another.</summary>
    internal void Tells(int round) { Told = round + "." + CardLetters.Of(secret!) + "." + string.Join(",", seeds); (secret, Print) = (null, null); }

    // ---- after a crash
    internal CardBankKeeps? Keeps(int round) => secret == null ? null : new() { Round = round, Secret = secret, Seeds = seeds, At = shoeAt, Hole = Hole };
    /// <summary>The same as before, if it's that round's.</summary>
    internal bool Is(CardBankKeeps? kept, byte[]? print) {
        if(kept == null || print == null || !CardShoe.Print(kept.Secret).AsSpan().SequenceEqual(print)) return false;
        (secret, Print, seeds, Hole) = (kept.Secret, print, kept.Seeds, kept.Hole); return true;
    }

    /// <summary>Whether a round's cards were what the print promised: worked out by everybody for themselves from the number, once that's told.</summary>
    internal static bool? Check(byte[]? print, string told, CardGame g, string mine = "") {
        var p = told.Split('.'); if(p.Length != 3 || !int.TryParse(p[0], out var round) || round != g.Round || CardLetters.Bytes(p[1]) is not { Length: 16 } secret) return null; if(print != null && !CardShoe.Print(secret).AsSpan().SequenceEqual(print)) return false;
        // (your own part of it: as you'd said it, after the print)
        if(mine.Length == 10 && p[2].Split(',').FirstOrDefault(s => s.StartsWith(mine[..4], StringComparison.Ordinal)) is var own && (own ?? mine) != mine) return false;
        if(g.Kind == CardKind.Roulette) return g.Table.Count == 1 && g.Table[0] == CardShoe.Number(secret, round, p[2].Split(','), Wheel.Numbers);
        // (somebody who was dealt to has left since: which cards were theirs can't be told anymore)
        foreach(var w in p[2].Split(',')) if(w.Length < 4 || !g.Seats.Any(s => s.In && s.Who == w[..4])) return null;
        var order = CardShoe.Order(secret, round, p[2].Split(',')); var at = 0; int Next() => order[at++ % order.Length]; for(var k = 0; k < 2; k++) { foreach(var s in g.Seats) if(s.In && s.Hands[0].Count > 0) { var c = Next(); if(k == 0 && s.Hands[0][0] != c || k == 1 && s.Hands[1].Count == 0 && s.Hands[0].Count > 1 && s.Hands[0][1] != c) return false; } if(g.Table.Count > k && g.Table[k] != Next()) return false; }
        var used = new HashSet<int>(order.Take(at)); foreach(var c in g.Table.Skip(2)) if(c != order[at] && !order.Skip(at).Take(20).Contains(c)) return false; return true;
    }
}
