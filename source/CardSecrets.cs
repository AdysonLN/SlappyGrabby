using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace SlappyProps;

// Poker cards nobody can look at: not the dealer, not whoever's plugin runs the table, not somebody who changed theirs. Each player shuffles the pack and
// puts a lock of their own on it, one after the other; then each swaps that for a lock of its own on every card that's needed. Locks come off in any order.
// To give somebody a card, everybody else gives their key to that one card - and only they have the last. To turn one up, everybody gives theirs.
// (Shamir, Rivest and Adleman's mental poker, 1979, with a curve for the locks: Curve25519, the x of a point times a number.)
internal static class CardCurve {
    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19, L = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");
    internal const int Size = 32;
    private static readonly byte[][] cards = Enumerable.Range(0, CardRules.Deck).Select(i => Card(i)).ToArray();
    internal static byte[] Plain(int card) => cards[card];
    internal static int Which(ReadOnlySpan<byte> point) { for(var i = 0; i < cards.Length; i++) if(point.SequenceEqual(cards[i])) return i; return CardRules.Hidden; }

    // (a point for each card nobody knows a number of: from its name, on the curve, and in the part of it where locks come off again)
    private static byte[] Card(int i) {
        for(var again = 0; ; again++) {
            var h = SHA256.HashData(Encoding.ASCII.GetBytes($"slappy card {i} {again}")); h[31] &= 127; var x = new BigInteger(h, true) % P;
            var y2 = (x * x % P * x + 486662 * x % P * x + x) % P; if(BigInteger.ModPow(y2, (P - 1) / 2, P) != 1) continue;
            var point = Times(Bytes(x), Bytes(8)); if(!IsNothing(point)) return point;
        }
    }
    private static bool IsNothing(ReadOnlySpan<byte> p) { foreach(var b in p) if(b != 0) return false; return true; }
    internal static byte[] Bytes(BigInteger v) { var b = new byte[Size]; v.TryWriteBytes(b, out _, true); return b; }
    /// <summary>A lock: any number, but one that comes off.</summary>
    internal static BigInteger Lock() { while(true) { var v = new BigInteger(RandomNumberGenerator.GetBytes(40), true) % L; if(v > 1000) return v; } }
    internal static BigInteger Off(BigInteger locked) => BigInteger.ModPow(locked, L - 2, L);
    internal static BigInteger Both(BigInteger a, BigInteger b) => a * b % L;
    internal static BigInteger Number(ReadOnlySpan<byte> b) => new BigInteger(b, true) % L;
    internal static readonly byte[] Base = Bytes(9);

    // ---- a point's x times a number: Montgomery's ladder. Five parts of 51 bits
    private struct Fe { public ulong A, B, C, D, E; }
    private const ulong M = (1UL << 51) - 1;
    private static Fe Read(ReadOnlySpan<byte> s) {
        static ulong U(ReadOnlySpan<byte> b, int at) => BitConverter.ToUInt64(b.Slice(at, 8));
        return new Fe { A = U(s, 0) & M, B = U(s, 6) >> 3 & M, C = U(s, 12) >> 6 & M, D = U(s, 19) >> 1 & M, E = U(s, 24) >> 12 & M };
    }
    private static Fe Add(in Fe a, in Fe b) => new() { A = a.A + b.A, B = a.B + b.B, C = a.C + b.C, D = a.D + b.D, E = a.E + b.E };
    // (two times the prime on top first: never under nothing)
    private static Fe Sub(in Fe a, in Fe b) => Carry(new Fe { A = a.A + 0x1FFFFFFFFFFFB4 - b.A, B = a.B + 0x1FFFFFFFFFFFFC - b.B, C = a.C + 0x1FFFFFFFFFFFFC - b.C, D = a.D + 0x1FFFFFFFFFFFFC - b.D, E = a.E + 0x1FFFFFFFFFFFFC - b.E });
    private static Fe Carry(Fe r) { ulong c = r.A >> 51; r.A &= M; r.B += c; c = r.B >> 51; r.B &= M; r.C += c; c = r.C >> 51; r.C &= M; r.D += c; c = r.D >> 51; r.D &= M; r.E += c; c = r.E >> 51; r.E &= M; r.A += c * 19; return r; }
    private static Fe Mul(in Fe a, in Fe b) {
        ulong b1 = b.B * 19, b2 = b.C * 19, b3 = b.D * 19, b4 = b.E * 19;
        static UInt128 X(ulong x, ulong y) => (UInt128)Math.BigMul(x, y, out var low) << 64 | low;
        var r0 = X(a.A, b.A) + X(a.B, b4) + X(a.C, b3) + X(a.D, b2) + X(a.E, b1); var r1 = X(a.A, b.B) + X(a.B, b.A) + X(a.C, b4) + X(a.D, b3) + X(a.E, b2); var r2 = X(a.A, b.C) + X(a.B, b.B) + X(a.C, b.A) + X(a.D, b4) + X(a.E, b3);
        var r3 = X(a.A, b.D) + X(a.B, b.C) + X(a.C, b.B) + X(a.D, b.A) + X(a.E, b4); var r4 = X(a.A, b.E) + X(a.B, b.D) + X(a.C, b.C) + X(a.D, b.B) + X(a.E, b.A);
        Fe r; r1 += (ulong)(r0 >> 51); r.A = (ulong)r0 & M; r2 += (ulong)(r1 >> 51); r.B = (ulong)r1 & M; r3 += (ulong)(r2 >> 51); r.C = (ulong)r2 & M; r4 += (ulong)(r3 >> 51); r.D = (ulong)r3 & M; r.E = (ulong)r4 & M;
        r.A += (ulong)(r4 >> 51) * 19; r.B += r.A >> 51; r.A &= M; return r;
    }
    private static Fe Small(in Fe a, ulong by) => Mul(a, new Fe { A = by });
    private static Fe Invert(in Fe z) {
        Fe Many(Fe v, int n) { for(var i = 0; i < n; i++) v = Mul(v, v); return v; }
        var z2 = Mul(z, z); var z9 = Mul(Many(z2, 2), z); var z11 = Mul(z9, z2); var a = Mul(Mul(z11, z11), z9); var b = Mul(Many(a, 5), a); var c = Mul(Many(b, 10), b); var d = Mul(Many(c, 20), c); d = Mul(Many(d, 10), b); var e = Mul(Many(d, 50), d); var f = Mul(Many(e, 100), e); f = Mul(Many(f, 50), d); return Mul(Many(f, 5), z11);
    }
    private static byte[] Write(Fe v) {
        v = Carry(Carry(v)); var q = v.A + 19 >> 51; q = v.B + q >> 51; q = v.C + q >> 51; q = v.D + q >> 51; q = v.E + q >> 51; v.A += 19 * q;
        ulong c = v.A >> 51; v.A &= M; v.B += c; c = v.B >> 51; v.B &= M; v.C += c; c = v.C >> 51; v.C &= M; v.D += c; c = v.D >> 51; v.D &= M; v.E += c; v.E &= M;
        var o = new byte[Size]; BitConverter.TryWriteBytes(o.AsSpan(0), v.A | v.B << 51); BitConverter.TryWriteBytes(o.AsSpan(8), v.B >> 13 | v.C << 38); BitConverter.TryWriteBytes(o.AsSpan(16), v.C >> 26 | v.D << 25); BitConverter.TryWriteBytes(o.AsSpan(24), v.D >> 39 | v.E << 12); return o;
    }
    /// <summary>That point, that many times.</summary>
    internal static byte[] Times(ReadOnlySpan<byte> point, ReadOnlySpan<byte> number) {
        var x1 = Read(point); Fe x2 = new() { A = 1 }, z2 = default, x3 = x1, z3 = new() { A = 1 }; var swap = 0;
        for(var i = 254; i >= 0; i--) {
            var bit = number[i >> 3] >> (i & 7) & 1; if((swap ^ bit) != 0) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); } swap = bit;
            Fe a = Add(x2, z2), b = Sub(x2, z2), aa = Mul(a, a), bb = Mul(b, b), e = Sub(aa, bb), da = Mul(Sub(x3, z3), a), cb = Mul(Add(x3, z3), b), s = Add(da, cb), d = Sub(da, cb);
            x3 = Mul(s, s); z3 = Mul(x1, Mul(d, d)); x2 = Mul(aa, bb); z2 = Mul(e, Add(aa, Small(e, 121665)));
        }
        if(swap != 0) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
        return Write(Mul(x2, Invert(z2)));
    }
}

/// <summary>What one player does for one hand's cards: their locks, their keys. Nothing of it leaves here but by the ways below, and each of those says when.</summary>
internal sealed class CardLocks {
    internal readonly int Round, Me, Many;                       // (for which hand; the how manyth of how many)
    private readonly BigInteger all = CardCurve.Lock(); private readonly BigInteger[] each;
    internal CardLocks(int round, int me, int many, BigInteger all, BigInteger[] each) { (Round, Me, Many) = (round, me, many); (this.all, this.each) = (all, each); }
    internal BigInteger All => all; internal IReadOnlyList<BigInteger> Each => each;   // (for my own computer only: CardHolder.Keep)
    internal CardLocks(int round, int me, int many) { (Round, Me, Many) = (round, me, many); each = Enumerable.Range(0, Slots(many)).Select(_ => CardCurve.Lock()).ToArray(); }
    /// <summary>How many cards a hand needs: two each, five in the middle. The first card of the k-th is k, the second Many + k, then the five.</summary>
    internal static int Slots(int many) => 2 * many + 5;
    internal static int Owner(int slot, int many) => slot < 2 * many ? slot % many : -1;
    /// <summary>So many goes till it's all locked: once round to shuffle, once round to lock each by itself.</summary>
    internal static int Passes(int many) => 2 * many;

    /// <summary>My go. The pack as it's come to me (nothing: a new one).</summary>
    internal byte[]? Pass(int pass, byte[] pack) {
        if(pass % Many != Me) return null;
        if(pass < Many) {
            if(pass == 0) pack = Enumerable.Range(0, CardRules.Deck).SelectMany(CardCurve.Plain).ToArray(); if(pack.Length != CardRules.Deck * CardCurve.Size) return null;
            var order = Enumerable.Range(0, CardRules.Deck).ToArray(); for(var i = order.Length - 1; i > 0; i--) { var j = RandomNumberGenerator.GetInt32(i + 1); (order[i], order[j]) = (order[j], order[i]); }
            var by = CardCurve.Bytes(all); var o = new byte[pack.Length]; for(var i = 0; i < order.Length; i++) CardCurve.Times(pack.AsSpan(order[i] * CardCurve.Size, CardCurve.Size), by).CopyTo(o, i * CardCurve.Size); return o;
        }
        var need = Slots(Many) * CardCurve.Size; if(pack.Length < need) return null; var off = CardCurve.Off(all); var r = new byte[need];
        for(var i = 0; i < Slots(Many); i++) CardCurve.Times(pack.AsSpan(i * CardCurve.Size, CardCurve.Size), CardCurve.Bytes(CardCurve.Both(off, each[i]))).CopyTo(r, i * CardCurve.Size); return r;
    }
    /// <summary>My key to one card. (Whoever asks for it has to know that it may be given: Mine is never, but at the end.)</summary>
    internal byte[] Key(int slot) => CardCurve.Bytes(CardCurve.Off(each[slot]));
    internal bool Mine(int slot) => Owner(slot, Many) == Me;
    /// <summary>One of them opened: everybody's keys to it, one after the other or put together.</summary>
    internal static int Open(ReadOnlySpan<byte> locked, IEnumerable<byte[]> keys) => CardCurve.Which(CardCurve.Times(locked, CardCurve.Bytes(keys.Aggregate(BigInteger.One, (a, k) => CardCurve.Both(a, CardCurve.Number(k))))));
    internal static byte[] Together(IEnumerable<byte[]> keys) => CardCurve.Bytes(keys.Aggregate(BigInteger.One, (a, k) => CardCurve.Both(a, CardCurve.Number(k))));

    /// <summary>One key in so many parts that only all of them together open what it does.</summary>
    internal static byte[][] Parts(byte[] key, int many) { var left = CardCurve.Number(key); var parts = new byte[many][]; for(var i = 0; i < many - 1; i++) { var one = CardCurve.Lock(); parts[i] = CardCurve.Bytes(one); left = CardCurve.Both(left, CardCurve.Off(one)); } parts[many - 1] = CardCurve.Bytes(left); return parts; }

    // ---- a spare: the keys to the middle, for the next one along to keep. Should this one be gone all at once, the rest can still play it out

    internal byte[] Spare(BigInteger mine, byte[] theirs) { var plain = new byte[5 * CardCurve.Size]; for(var i = 0; i < 5; i++) Key(2 * Many + i).CopyTo(plain, i * CardCurve.Size); return Sealed(plain, mine, theirs, Round); }
    internal static byte[] Sealed(byte[] plain, BigInteger mine, byte[] theirs, int round) {
        var shared = CardCurve.Times(theirs, CardCurve.Bytes(mine)); var o = new byte[plain.Length + 8]; plain.CopyTo(o, 0); Over(o.AsSpan(0, plain.Length), shared, round); Tag(shared, round, o.AsSpan(0, plain.Length)).AsSpan(0, 8).CopyTo(o.AsSpan(plain.Length)); return o;
    }
    internal static byte[]? Unsealed(byte[] all, BigInteger mine, byte[] theirs, int round) {
        if(all.Length <= 8) return null; var shared = CardCurve.Times(theirs, CardCurve.Bytes(mine)); var o = all.AsSpan(0, all.Length - 8).ToArray(); if(!Tag(shared, round, o).AsSpan(0, 8).SequenceEqual(all.AsSpan(all.Length - 8))) return null; Over(o, shared, round); return o;
    }
    private static byte[] Tag(byte[] key, int round, ReadOnlySpan<byte> of) { var all = new byte[key.Length + 5 + of.Length]; key.CopyTo(all, 0); BitConverter.TryWriteBytes(all.AsSpan(key.Length), round); all[key.Length + 4] = 255; of.CopyTo(all.AsSpan(key.Length + 5)); return SHA256.HashData(all); }
    private static void Over(Span<byte> of, byte[] key, int round) { var block = new byte[key.Length + 5]; key.CopyTo(block, 0); BitConverter.TryWriteBytes(block.AsSpan(key.Length), round); for(var i = 0; i < of.Length; i++) { if(i % 32 == 0) { block[^1] = (byte)(i / 32); pad = SHA256.HashData(block); } of[i] ^= pad![i % 32]; } }
    [ThreadStatic] private static byte[]? pad;
}

/// <summary>Blackjack's pack: the dealer says beforehand what it can't take back (a print of a number only they know), everybody adds something of their own, and the
/// order comes out of all of it. After the round the number's told, and every plugin looks whether those were the cards.</summary>
internal static class CardShoe {
    internal static byte[] Print(byte[] secret) => SHA256.HashData(secret).AsSpan(0, 16).ToArray();
    internal static int[] Order(byte[] secret, int round, IEnumerable<string> added) {
        var key = SHA256.HashData(Encoding.ASCII.GetBytes(Convert.ToHexString(secret) + "|" + round + "|" + string.Join("|", added.OrderBy(a => a, StringComparer.Ordinal))));
        var order = Enumerable.Range(0, CardRules.Deck).ToArray(); var block = Array.Empty<byte>(); var at = 0; var n = 0;
        uint Next(uint under) { while(true) { if(at + 4 > block.Length) { block = SHA256.HashData(key.Concat(BitConverter.GetBytes(n++)).ToArray()); at = 0; } var v = BitConverter.ToUInt32(block, at); at += 4; if(v < uint.MaxValue / under * under) return v % under; } }
        for(var i = order.Length - 1; i > 0; i--) { var j = (int)Next((uint)i + 1); (order[i], order[j]) = (order[j], order[i]); }
        return order;
    }
    /// <summary>A number under that many, out of the same: everybody's part of it goes in.</summary>
    internal static int Number(byte[] secret, int round, IEnumerable<string> added, int under) {
        var key = SHA256.HashData(Encoding.ASCII.GetBytes("n|" + Convert.ToHexString(secret) + "|" + round + "|" + string.Join("|", added.OrderBy(a => a, StringComparer.Ordinal))));
        for(var n = 0; ; n++) { var block = SHA256.HashData(key.Concat(BitConverter.GetBytes(n)).ToArray()); for(var at = 0; at < 32; at += 4) { var v = BitConverter.ToUInt32(block, at); if(v < uint.MaxValue / (uint)under * (uint)under) return (int)(v % (uint)under); } }
    }
    /// <summary>What a player adds: another each time, that nobody can know before they've told their print.</summary>
    internal static string Part(byte[] own, byte[]? print) => CardLetters.Of(SHA256.HashData(own.Concat(print ?? Array.Empty<byte>()).ToArray()).AsSpan(0, 6))[..6];
}
