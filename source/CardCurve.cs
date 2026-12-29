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
