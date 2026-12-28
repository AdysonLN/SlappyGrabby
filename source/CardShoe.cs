using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace SlappyProps;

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
