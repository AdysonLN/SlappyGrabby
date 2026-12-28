using System;
using System.Collections.Generic;
using System.Text;

namespace SlappyProps;

// The table's game as one line of letters, and read back: a pair's plugin takes it as it is, or leaves it. Six bits a letter, numbers as long as they need.
internal static class CardLetters {
    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
    private static readonly sbyte[] back = Back();
    private static sbyte[] Back() { var b = new sbyte[128]; Array.Fill(b, (sbyte)-1); for(var i = 0; i < 64; i++) b[Letters[i]] = (sbyte)i; return b; }
    internal static void Put(StringBuilder t, long v) { var u = (ulong)Math.Max(0, v); while(u >= 32) { t.Append(Letters[(int)(u & 31) | 32]); u >>= 5; } t.Append(Letters[(int)u]); }
    internal static void PutBits(StringBuilder t, int v) => t.Append(Letters[v & 63]);
    internal static void PutName(StringBuilder t, string who) => t.Append(who.Length == 4 ? who : "----");
    internal static bool Bits(string t, ref int at, out int v) { v = at < t.Length && t[at] < 128 ? back[t[at]] : -1; at++; return v >= 0; }
    internal static bool Get(string t, ref int at, out long v, long most = 1L << 50) { v = 0; for(var by = 0; by < 55; by += 5) { if(!Bits(t, ref at, out var b)) return false; v |= (long)(b & 31) << by; if(b < 32) return v <= most; } return false; }
    internal static bool Get(string t, ref int at, out int v, int most) { var ok = Get(t, ref at, out long l, most); v = (int)l; return ok; }
    internal static bool Name(string t, ref int at, out string who) { who = string.Empty; if(at + 4 > t.Length) return false; for(var i = 0; i < 4; i++) if(t[at + i] >= 128 || back[t[at + i]] < 0) return false; who = t.Substring(at, 4); at += 4; if(who == "----") who = string.Empty; return true; }
    /// <summary>Bytes as those letters: three to four.</summary>
    internal static string Of(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    internal static byte[]? Bytes(string t) { if(t.Length > 6000 || t.Length % 4 == 1) return null; var s = t.Replace('-', '+').Replace('_', '/'); s += new string('=', (4 - s.Length % 4) % 4); var b = new byte[s.Length / 4 * 3]; return Convert.TryFromBase64String(s, b, out var n) ? b.AsSpan(0, n).ToArray() : null; }
    /// <summary>A name's four letters.</summary>
    internal static string Ident(string whole) { if(whole.Length == 0) return string.Empty; var h = 1469598103934665603UL; foreach(var c in whole) h = (h ^ c) * 1099511628211UL; Span<char> four = stackalloc char[4]; for(var i = 0; i < 4; i++) { four[i] = Letters[(int)(h >> 7 + 13 * i & 63)]; } var s = new string(four); return s == "----" ? "----"[..3] + "A" : s; }
}

internal sealed partial class CardGame {
    private string? said; private int saidNo = -1;
    /// <summary>All of it, as it's told.</summary>
    internal string Say() {
        if(said != null && saidNo == No) return said;
        var t = new StringBuilder(260); t.Append('1'); void P(long v) => CardLetters.Put(t, v); void B(int v) => CardLetters.PutBits(t, v); void N(string w) => CardLetters.PutName(t, w);
        P(No); B((Kind == CardKind.Blackjack ? 1 : 0) | (Hosted ? 2 : 0) | (Which << 2) | (Closed ? 8 : 0) | (Kind == CardKind.Roulette ? 16 : 0)); B((int)Stage); P(Round); B(Button + 1); B(Turn + 1); P(TurnNo); N(Host); P(HostGil / 1000); P(Min); P(Most); P(Small); P(Big); P(Top); P(High); P(Kind == CardKind.Blackjack ? House : Raise); P(Secs);
        P(Table.Count); foreach(var c in Table) B(c + 1); if(Banked) { P(Bank); P(BankBought); } if(Kind == CardKind.Roulette) WheelSay(t);
        foreach(var s in Seats) {
            if(!s.There) { B(0); continue; }
            B(1 | (s.In ? 2 : 0) | (s.Folded ? 4 : 0) | (s.Acted ? 8 : 0) | (s.Away ? 16 : 0) | (s.Leaves ? 32 : 0)); N(s.Who); P(s.Money); P(s.Bought); P(s.Gil / 1000); P(Math.Abs(s.Settled) * 2 + (s.Settled < 0 ? 1 : 0)); P(s.Heard);
            B((int)s.Did); P(s.DidFor); B(s.DidNo); P(s.Won); B((s.Gone ? 1 : 0) | (s.Done[0] ? 2 : 0) | (s.Done[1] ? 4 : 0) | (s.Out ? 8 : 0)); if(Kind == CardKind.Poker) { P(s.Bet); P(s.Put); } else { P(s.Bets[0]); P(s.Bets[1]); } if(Kind == CardKind.Roulette) { LaysSay(t, s.Lays, Small); continue; }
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
        var n = I(21); for(var i = 0; i < n && ok; i++) g.Table.Add(Card()); if(g.Banked) { g.Bank = L(gil); g.BankBought = L(gil); } if(g.Kind == CardKind.Roulette && ok) ok = g.WheelHear(t, ref at) && g.Table.Count < 2 && (g.Table.Count == 0 || g.Table[0] is >= 0 and < Wheel.Numbers);
        g.Seats = new CardSeat[g.Banked ? JackSeats : g.Hosted ? PokerSeats - 1 : PokerSeats];
        for(var i = 0; i < g.Seats.Length; i++) {
            var s = g.Seats[i] = new CardSeat(); var f = B(); if(!ok || f == 0) continue; (s.In, s.Folded, s.Acted, s.Away, s.Leaves) = ((f & 2) != 0, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0, (f & 32) != 0);
            s.Who = N(); if(s.Who.Length == 0) ok = false; s.Money = L(gil); s.Bought = L(gil); s.Gil = L(1_000_000) * 1000; var set = L(); s.Settled = (set & 1) != 0 ? -(set >> 1) : set >> 1; s.Heard = I(1 << 30);
            s.Did = (CardAct)Math.Min(B(), (int)CardAct.Gone); s.DidFor = L(gil); s.DidNo = B(); s.Won = L(gil); f = B(); (s.Gone, s.Done[0], s.Done[1], s.Out) = ((f & 1) != 0, (f & 2) != 0, (f & 4) != 0, (f & 8) != 0); if(g.Kind == CardKind.Poker) { s.Bet = L(gil); s.Put = L(gil); } else { s.Bets[0] = L(gil); s.Bets[1] = L(gil); } if(g.Kind == CardKind.Roulette) { if(ok) ok = LaysHear(t, ref at, s.Lays, g.Small); continue; }
            for(var k = 0; k < (g.Kind == CardKind.Poker ? 1 : 2); k++) { var many = B(); if(many > 21 || g.Kind == CardKind.Poker && many is not (0 or 2)) ok = false; for(var c = 0; c < many && ok; c++) s.Hands[k].Add(Card()); }
        }
        n = I(48); for(var i = 0; i < n && ok; i++) { var d = new CardDebt { From = N(), To = N(), Much = L(gil) }; var f = B(); (d.Sent, d.Got) = ((f & 1) != 0, (f & 2) != 0); g.Debts.Add(d); }
        if(!ok || at != t.Length || g.Turn >= g.Seats.Length || g.Button >= g.Seats.Length || g.Kind == CardKind.Poker && g.Table.Count > 5) return null;
        (g.said, g.saidNo) = (t, g.No); return g;
    }
    internal bool Newer(CardGame than) => No > than.No;
}
