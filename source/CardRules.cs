using System;
using System.Collections.Generic;
using System.Globalization;

namespace SlappyProps;

// Cards: 0 to 51, the suits one after another (spades, hearts, diamonds, clubs), in each the ace first and the king last. What a hand of them is worth,
// at poker and at blackjack, and gil as it's written: there are nine hundred and ninety-nine million of it at most on anybody.
internal static class CardRules {
    internal const int Deck = 52, Hidden = -1;
    internal const long MostGil = 999_999_999;
    internal static int Rank(int card) => card % 13;             // (0 the ace, 12 the king)
    internal static int Suit(int card) => card / 13;
    internal static bool Red(int card) => Suit(card) is 1 or 2;
    internal static readonly string[] Ranks = { "A", "2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K" }, Suits = { "\u2660", "\u2665", "\u2666", "\u2663" };
    internal static string Name(int card) => card < 0 ? "?" : Ranks[Rank(card)] + Suits[Suit(card)];

    // ---- poker

    internal enum Hand { High, Pair, TwoPair, Three, Straight, Flush, Full, Four, StraightFlush }
    private static readonly string[] Kinds = { "High card", "Pair", "Two pair", "Three of a kind", "Straight", "Flush", "Full house", "Four of a kind", "Straight flush" };
    private static readonly string[] Many = { "aces", "twos", "threes", "fours", "fives", "sixes", "sevens", "eights", "nines", "tens", "jacks", "queens", "kings" }, One = { "ace", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "jack", "queen", "king" };

    /// <summary>The best five out of up to seven: more is better, the same is the same. Its kind in the top digit, then the ranks that decide, highest first.</summary>
    internal static int Best(ReadOnlySpan<int> cards) {
        Span<int> of = stackalloc int[15], suits = stackalloc int[4]; of.Clear(); suits.Clear();
        foreach(var c in cards) { if(c < 0) continue; of[High(c)]++; suits[Suit(c)]++; }
        var flush = -1; for(var s = 0; s < 4; s++) if(suits[s] >= 5) flush = s;
        if(flush >= 0) {
            Span<int> its = stackalloc int[15]; its.Clear(); foreach(var c in cards) if(c >= 0 && Suit(c) == flush) its[High(c)] = 1;
            if(Row(its) is > 0 and var top) return Of(Hand.StraightFlush, top);
            return Of(Hand.Flush, Highest(its, 5, 0, 0));
        }
        int four = 0, three = 0, three2 = 0, pair = 0, pair2 = 0;
        for(var r = 14; r >= 2; r--) switch(of[r]) { case 4: if(four == 0) four = r; break; case 3: if(three == 0) three = r; else if(three2 == 0) three2 = r; break; case 2: if(pair == 0) pair = r; else if(pair2 == 0) pair2 = r; break; }
        if(four > 0) return Of(Hand.Four, four * 15 + Highest(of, 1, four, 0));
        if(three > 0 && (three2 > 0 || pair > 0)) return Of(Hand.Full, three * 15 + Math.Max(three2, pair));
        if(Row(of) is > 0 and var high) return Of(Hand.Straight, high);
        if(three > 0) return Of(Hand.Three, three * 225 + Highest(of, 2, three, 0));
        if(pair2 > 0) return Of(Hand.TwoPair, (pair * 15 + pair2) * 15 + Highest(of, 1, pair, pair2));
        if(pair > 0) return Of(Hand.Pair, pair * 3375 + Highest(of, 3, pair, 0));
        return Of(Hand.High, Highest(of, 5, 0, 0));
    }
    private static int High(int card) => Rank(card) == 0 ? 14 : Rank(card) + 1;
    private static int Of(Hand kind, int rest) => (int)kind * 1_000_000 + rest;   // (five ranks in fifteens: 759 374 at most)
    private static int Row(ReadOnlySpan<int> of) { for(var top = 14; top >= 5; top--) { var all = true; for(var k = 0; k < 5 && all; k++) all = of[top - k == 1 ? 14 : top - k] > 0; if(all) return top; } return 0; }
    private static int Highest(ReadOnlySpan<int> of, int many, int not, int nor) { var v = 0; for(var r = 14; r >= 2 && many > 0; r--) if(r != not && r != nor) for(var k = 0; k < of[r] && many > 0; k++, many--) v = v * 15 + r; while(many-- > 0) v *= 15; return v; }
    internal static Hand KindOf(int best) => (Hand)(best / 1_000_000);
    /// <summary>What it's called: "Pair of kings", "Full house, tens over fours".</summary>
    internal static string Called(int best) {
        var kind = KindOf(best); var v = best % 1_000_000; string all(int r) => Many[r == 14 ? 0 : r - 1]; string one(int r) => One[r == 14 ? 0 : r - 1];
        return kind switch {
            Hand.StraightFlush => v == 14 ? "Royal flush" : $"Straight flush, {one(v)} high", Hand.Four => $"Four {all(v / 15)}", Hand.Full => $"Full house, {all(v / 15)} over {all(v % 15)}",
            Hand.Flush => $"Flush, {one(v / 50625)} high", Hand.Straight => $"Straight, {one(v)} high", Hand.Three => $"Three {all(v / 225)}", Hand.TwoPair => $"Two pair, {all(v / 225)} and {all(v / 15 % 15)}",
            Hand.Pair => $"Pair of {all(v / 3375)}", _ => $"{char.ToUpperInvariant(one(v / 50625)[0])}{one(v / 50625)[1..]} high" };
    }

    internal static string KindName(Hand kind) => Kinds[(int)kind];
    /// <summary>Which of them make it: bits, your two first, then the table's.</summary>
    internal static int Making(IReadOnlyList<int> own, IReadOnlyList<int> table) {
        Span<int> all = stackalloc int[7]; all.Fill(Hidden); (all[0], all[1]) = (own[0], own[1]); for(var i = 0; i < table.Count && i < 5; i++) all[2 + i] = table[i]; var best = Best(all); var kind = KindOf(best); var many = 2 + Math.Min(5, table.Count); var found = 0; var fewest = 9; Span<int> five = stackalloc int[7];
        for(var bits = 1; bits < 1 << many; bits++) { var n = System.Numerics.BitOperations.PopCount((uint)bits); if(n > 5 || n >= fewest) continue; five.Fill(Hidden); var hidden = false; for(var i = 0; i < many; i++) if((bits >> i & 1) != 0) { five[i] = all[i]; hidden |= all[i] < 0; } if(hidden) continue; var one = Best(five); if(KindOf(one) == kind && Tells(one, kind) == Tells(best, kind)) (found, fewest) = (bits, n); }
        return found;
        // (the ranks it's made of, without what only decides between two the same)
        static int Tells(int best, Hand kind) { var v = best % 1_000_000; return kind switch { Hand.Pair => v / 3375, Hand.TwoPair => v / 15, Hand.Three => v / 225, Hand.Four => v / 15, Hand.High => v / 50625, _ => v }; }
    }
    /// <summary>How likely each kind is once all five lie there: every way it may go, or a few thousand of them while there are too many.</summary>
    internal static double[] Chances(IReadOnlyList<int> own, IReadOnlyList<int> table) {
        var sum = new int[9]; var all = new int[7]; Array.Fill(all, Hidden); (all[0], all[1]) = (own[0], own[1]); var n = Math.Min(5, table.Count); for(var i = 0; i < n; i++) all[2 + i] = table[i]; var left = new List<int>(52); for(var c = 0; c < Deck; c++) if(Array.IndexOf(all, c) < 0) left.Add(c); var rest = left.ToArray(); var need = 5 - n; var ways = 0; void Count() { sum[(int)KindOf(Best(all))]++; ways++; }
        if(need == 0) Count(); else if(need == 1) foreach(var c in rest) { all[6] = c; Count(); } else if(need == 2) for(var i = 0; i < rest.Length; i++) for(var j = i + 1; j < rest.Length; j++) { (all[5], all[6]) = (rest[i], rest[j]); Count(); }
        else { var random = new Random(own[0] * 53 + own[1]); for(var k = 0; k < 6000; k++) { for(var i = 0; i < need; i++) { var j = random.Next(i, rest.Length); (rest[i], rest[j]) = (rest[j], rest[i]); all[2 + n + i] = rest[i]; } Count(); } }
        var share = new double[9]; for(var i = 0; i < 9; i++) share[i] = sum[i] / (double)Math.Max(1, ways); return share;
    }

    // ---- blackjack

    /// <summary>What they come to, an ace as eleven as long as that's not too many. Soft: one is.</summary>
    internal static (int Total, bool Soft) Total(IReadOnlyList<int> cards) {
        int total = 0, aces = 0; foreach(var c in cards) { if(c < 0) continue; var r = Rank(c); total += r == 0 ? 11 : Math.Min(r + 1, 10); if(r == 0) aces++; }
        while(total > 21 && aces > 0) { total -= 10; aces--; }
        return (total, aces > 0);
    }
    internal static bool Natural(IReadOnlyList<int> cards) => cards.Count == 2 && Total(cards).Total == 21;
    internal static int Worth(int card) => Rank(card) == 0 ? 11 : Math.Min(Rank(card) + 1, 10);

    // ---- gil

    /// <summary>Short: 950, 12.5K, 1.25M, 340M, 1.2B. Never more than it is.</summary>
    internal static string Short(long gil) {
        if(gil < 0) return "-" + Short(-gil);
        static string Cut(double v, string by) { var f = v >= 100 ? 10 : 100; return (Math.Floor(v * f + 1e-7) / f).ToString("0.##", CultureInfo.InvariantCulture) + by; }
        return gil < 10_000 ? gil.ToString("#,0", CultureInfo.InvariantCulture) : gil < 1_000_000 ? Cut(gil / 1e3, "K") : gil < 1_000_000_000 ? Cut(gil / 1e6, "M") : Cut(gil / 1e9, "B");
    }
    /// <summary>All of it: 1,250,000.</summary>
    internal static string Full(long gil) => gil.ToString("#,0", CultureInfo.InvariantCulture);
    /// <summary>As somebody types it: "1.5m", "250k", "2,000,000", "1b". Null: that's no amount.</summary>
    internal static long? Read(string typed) {
        var t = typed.Trim().ToLowerInvariant().Replace(" ", "").Replace("gil", ""); if(t.Length == 0) return null;
        var by = 1.0; if(t[^1] is 'k' or 't') by = 1e3; else if(t[^1] == 'm') by = 1e6; else if(t[^1] == 'b') by = 1e9; if(by > 1) t = t[..^1];
        // (a comma's for thousands, unless it's the only one and a k, m or b comes after)
        if(by > 1 && !t.Contains('.') && t.Split(',').Length == 2) t = t.Replace(',', '.'); t = t.Replace(",", ""); if(by == 1 && t.Split('.').Length > 2) t = t.Replace(".", "");
        return double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v >= 0 && v * by <= 1e12 ? (long)Math.Round(v * by) : null;
    }
    /// <summary>A round number near that: 1, 2 or 5 and noughts.</summary>
    internal static long Round(double near) { if(near < 1) return 1; var ten = Math.Pow(10, Math.Floor(Math.Log10(near) + 1e-9)); var v = near / ten; return (long)Math.Round((v < 1.5 ? 1 : v < 3.5 ? 2 : v < 7.5 ? 5 : 10) * ten); }

    /// <summary>The chips a table's played with: five of them, from its smallest up - 1, 5, 25, 100 and 500 of that.</summary>
    internal static readonly int[] Chips = { 1, 5, 25, 100, 500 };
    /// <summary>An amount as piles of those, at most so many in one: the big ones first, but some small ones as well - as people have it in front of them.</summary>
    internal static void Piles(long amount, long smallest, Span<int> piles, int most, bool change) {
        piles.Clear(); var left = amount / Math.Max(1, smallest); if(left <= 0) { if(amount > 0) piles[0] = 1; return; }
        // (some change first: as much as ten of each smaller one, if there's that much)
        if(change) for(var i = 0; i < 4; i++) { var few = i == 0 ? 5 + (int)(left % 5) : 4 + (int)(left / Chips[i] % (Chips[i + 1] / Chips[i])); if(left - (long)few * Chips[i] < Chips[i + 1]) break; piles[i] = few; left -= (long)few * Chips[i]; }
        for(var i = 4; i >= 0; i--) { var n = left / Chips[i]; if(i < 4 || n <= most - piles[i]) { n = Math.Min(n, most - piles[i]); piles[i] += (int)n; left -= n * Chips[i]; } else { piles[i] = most; left = 0; } }
    }
}
