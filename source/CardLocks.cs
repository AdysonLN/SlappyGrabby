using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace SlappyProps;

/// <summary>What one player does for one hand's cards: their locks, their keys. Nothing of it leaves here but by the ways below, and each of those says when.</summary>
internal sealed class CardLocks {
    private readonly int Round; internal int Me { get; } internal int Many { get; }                       // (for which hand; the how manyth of how many)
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
    private static void Over(Span<byte> of, byte[] key, int round) { var block = new byte[key.Length + 5]; key.CopyTo(block, 0); BitConverter.TryWriteBytes(block.AsSpan(key.Length), round); Span<byte> pad = stackalloc byte[32]; for(var i = 0; i < of.Length; i++) { if(i % 32 == 0) { block[^1] = (byte)(i / 32); SHA256.HashData(block, pad); } of[i] ^= pad[i % 32]; } }
}
