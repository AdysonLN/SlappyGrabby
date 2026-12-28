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
    /// <summary>What somebody's bet at roulette, and read back.</summary>
    internal static void PutLays(StringBuilder t, IReadOnlyList<WheelBet> lays, long small) { PutBits(t, lays.Count); foreach(var b in lays) { Put(t, b.On); Put(t, b.Much / small); } }
    internal static bool Lays(string t, ref int at, List<WheelBet> lays, long small) {
        if(!Bits(t, ref at, out var n) || n > Wheel.SpotsEach) return false; for(var i = 0; i < n; i++) { if(!Get(t, ref at, out var on, Wheel.Spots.Length - 1) || !Get(t, ref at, out long much, 1_000_000_000) ) return false; lays.Add(new((int)on, much * small)); } return true;
    }
    /// <summary>The last numbers at roulette, and read back.</summary>
    internal static void PutPast(StringBuilder t, IReadOnlyList<int> past) { PutBits(t, past.Count); foreach(var n in past) PutBits(t, n); }
    internal static bool Past(string t, ref int at, List<int> past) { if(!Bits(t, ref at, out var n) || n > 14) return false; for(var i = 0; i < n; i++) { if(!Bits(t, ref at, out var x) || x >= Wheel.Numbers) return false; past.Add(x); } return true; }
}
