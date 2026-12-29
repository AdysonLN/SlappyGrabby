using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace SlappyProps;

// One pack for one hand of poker on its way round the table (CardLocks.cs), as whoever keeps the table has it - and what each player's plugin does for it.
// While one hand's played the next one's pack goes round already: nobody waits for it but before the very first.
internal sealed class CardSeal {
    public int Id { get; private set; } public int Pass { get; private set; } public string[] Order { get; private set; } = Array.Empty<string>();
    public byte[] Pack { get; private set; } = Array.Empty<byte>(); public byte[]?[] Publics { get; } public byte[]?[] Spares { get; } private readonly byte[]?[,] Keys; public byte[]?[] Holes { get; }
    public int HasPack { get; private set; } public int HasSpare { get; private set; } public int HasCards { get; private set; } public int GaveHoles { get; private set; } public int GaveMine { get; private set; } public int Gone { get; private set; }   // (a bit each)
    /// <summary>One of them isn't there any more, or is again: the spare key stands for theirs, or needn't.</summary>
    internal void Leaves(int i) => Gone |= 1 << i; internal void Back(int i) => Gone &= ~(1 << i);
    public int Many => Order.Length; public int All => (1 << Many) - 1; public bool Locked => Pass >= CardLocks.Passes(Many);
    /// <summary>All of it's done that has to be before a card's dealt.</summary>
    public bool Ready => Locked && HasPack == All && HasSpare == All;
    internal CardSeal(int id, string[] order) { (Id, Order) = (id, order); Publics = new byte[order.Length][]; Spares = new byte[order.Length][]; Keys = new byte[order.Length, CardLocks.Slots(order.Length)][]; Holes = new byte[2 * order.Length][]; Whole = new byte[2 * order.Length][]; }
    internal int IndexOf(string who) => Array.IndexOf(Order, who);
    private readonly byte[]?[] Whole; public int Lost { get; private set; }            // (one key that opens that card by itself, from whoever's it is; who's come back without their part of it)
    /// <summary>Taken over by somebody else in the middle of a hand: they've the pack if they play in it, and ask for what opens the rest.</summary>
    internal void TakenOver(byte[]? pack) { Pack = pack ?? Array.Empty<byte>(); GaveMine = 0; Array.Clear(Keys); Array.Clear(Whole); }
    // (somebody all in can't be asked for their cards if they're gone by then: each of those they play against has a part of the key to them. All of the parts, and only then, open them)
    public int[] Need { get; } = new int[CardGame.PokerSeats]; public int[] Got { get; } = new int[CardGame.PokerSeats]; private readonly Dictionary<(int Of, int For), byte[]> shares = new(), parts = new();
    internal bool Safe(int of) => of >= 0 && Need[of] != 0 && (Got[of] & Need[of]) == Need[of];
    /// <summary>What's told of that: those parts still on their way.</summary>
    internal void SayShares(CardCare care) { Array.Clear(care.Need); var t = new StringBuilder(); for(var p = 0; p < Many; p++) { if(Safe(p)) { care.Need[p] = Need[p]; continue; } for(var j = 0; j < Many; j++) if((Need[p] >> j & 1) != 0 && (Got[p] >> j & 1) == 0 && shares.TryGetValue((p, j), out var part)) { CardLetters.PutBits(t, p); CardLetters.PutBits(t, j); t.Append(CardLetters.Of(part)); } } care.Shares = t.ToString(); }
    internal const int ShareLong = 2 * CardCurve.Size + 8, ShareLetters = 2 + 96;

    internal void Say(StringBuilder t) {
        CardLetters.Put(t, Id); CardLetters.PutBits(t, Many); foreach(var o in Order) CardLetters.PutName(t, o); CardLetters.Put(t, Pass); foreach(var b in new[] { HasPack, HasSpare, HasCards, GaveHoles, GaveMine, Gone }) CardLetters.PutBits(t, b);
        t.Append('.'); if(!Locked || HasPack != All) t.Append(CardLetters.Of(Pack));
        t.Append('.'); if(HasSpare != All && Publics.All(p => p != null)) foreach(var p in Publics) t.Append(CardLetters.Of(p));
        t.Append('.'); if(HasSpare != All) for(var i = 0; i < Many; i++) { if(i > 0) t.Append(','); if(Spares[i] is { } s && (HasSpare >> (i + 1) % Many & 1) == 0) t.Append(CardLetters.Of(s)); }
        t.Append('.'); if(HasCards != All) for(var i = 0; i < 2 * Many; i++) { if(i > 0) t.Append(','); if(Holes[i] is { } h && (HasCards >> i % Many & 1) == 0) t.Append(CardLetters.Of(h)); }
    }
    internal static CardSeal? Hear(string t) {
        var part = t.Split('.'); if(part.Length != 5) return null; var at = 0; var h = part[0]; if(!CardLetters.Get(h, ref at, out var id, 1 << 30) || !CardLetters.Bits(h, ref at, out var many) || many is < 2 or > CardGame.PokerSeats) return null;
        var order = new string[many]; for(var i = 0; i < many; i++) if(!CardLetters.Name(h, ref at, out order[i]) || order[i].Length == 0) return null;
        var s = new CardSeal(id, order); if(!CardLetters.Get(h, ref at, out var pass, 2 * many) || !CardLetters.Bits(h, ref at, out var hasPack) || !CardLetters.Bits(h, ref at, out var hasSpare) || !CardLetters.Bits(h, ref at, out var hasCards) || !CardLetters.Bits(h, ref at, out var gaveHoles) || !CardLetters.Bits(h, ref at, out var gaveMine) || !CardLetters.Bits(h, ref at, out var gone)) return null;
        (s.Pass, s.HasPack, s.HasSpare, s.HasCards, s.GaveHoles, s.GaveMine, s.Gone) = (pass, hasPack, hasSpare, hasCards, gaveHoles, gaveMine, gone);
        if(part[1].Length > 0) { if(CardLetters.Bytes(part[1]) is not { } pack || pack.Length % CardCurve.Size != 0) return null; s.Pack = pack; }
        if(part[2].Length > 0) { if(part[2].Length != 43 * many) return null; for(var i = 0; i < many; i++) if(CardLetters.Bytes(part[2].Substring(43 * i, 43)) is { Length: CardCurve.Size } p) s.Publics[i] = p; }
        var list = part[3].Split(','); if(list.Length == many) for(var i = 0; i < many; i++) if(list[i].Length > 0) s.Spares[i] = CardLetters.Bytes(list[i]);
        list = part[4].Split(','); if(list.Length == 2 * many) for(var i = 0; i < 2 * many; i++) if(list[i].Length > 0 && CardLetters.Bytes(list[i]) is { Length: CardCurve.Size } k) s.Holes[i] = k;
        return s;
    }

    // ---- the keeper's

    /// <summary>What one of them says about it. True: something's new.</summary>
    internal bool Take(int i, CardSealSaid said) {
        var was = (Pass, HasPack, HasSpare, HasCards, GaveHoles, GaveMine); var news = false; if(i < 0) return false;
        if(said.Pack is { } pack && said.Pass == Pass && Pass % Many == i && !Locked && pack.Length == (Pass < Many ? CardRules.Deck : CardLocks.Slots(Many)) * CardCurve.Size) { Pack = pack; Pass++; }
        if(said.Lost && (Lost >> i & 1) == 0) { Lost |= 1 << i; Gone |= 1 << i; news = true; } if(said.Lost) return news;
        if(Locked && Pack.Length == 0 && said.Pass == Pass && said.Pack is { } kept && kept.Length == CardLocks.Slots(Many) * CardCurve.Size) { Pack = kept; news = true; }
        foreach(var (slot, key) in said.For) if(slot < 2 * Many && slot % Many == i && Whole[slot] == null) { Whole[slot] = key; news = true; }
        if(said.Shares.Count > 0 && Need[i] == 0) { foreach(var (to, part) in said.Shares) if(to < Many && to != i && part.Length == ShareLong) { Need[i] |= 1 << to; shares[(i, to)] = part; } news |= Need[i] != 0; }
        for(var of = 0; of < Many; of++) if((said.HasShares >> of & 1) != 0 && (Need[of] >> i & 1) != 0 && (Got[of] >> i & 1) == 0) { Got[of] |= 1 << i; shares.Remove((of, i)); news = true; }
        foreach(var (of, part) in said.Parts) if(of < Many && (Need[of] >> i & 1) != 0 && part.Length == 2 * CardCurve.Size && parts.TryAdd((of, i), part) && Enumerable.Range(0, Many).All(j => (Need[of] >> j & 1) == 0 || parts.ContainsKey((of, j)))) {
            for(var k = 0; k < 2; k++) Whole[k * Many + of] ??= CardLocks.Together(Enumerable.Range(0, Many).Where(j => (Need[of] >> j & 1) != 0).Select(j => parts[(of, j)].AsSpan(k * CardCurve.Size, CardCurve.Size).ToArray())); news = true; }
        if(said.Public is { } p && Publics[i] == null) { Publics[i] = p; news = true; } if(said.Spare is { } spare && Spares[i] == null && spare.Length < 400) { Spares[i] = spare; news = true; }
        // (what they've once had and haven't any more - back after a crash, from a moment before: told them again)
        if(Locked) { var bit = 1 << i; HasPack = said.HasPack ? HasPack | bit : HasPack & ~bit; HasSpare = said.HasSpare ? HasSpare | bit : HasSpare & ~bit; HasCards = said.HasCards ? HasCards | bit : HasCards & ~bit; }
        foreach(var (slot, key) in said.Keys) if(slot < CardLocks.Slots(Many) && Keys[i, slot] == null) { Keys[i, slot] = key; news = true; }
        foreach(var (slot, key) in said.For) { var gone = (i + Many - 1) % Many; if((Gone >> gone & 1) != 0 && slot >= 2 * Many && slot < CardLocks.Slots(Many) && Keys[gone, slot] == null) { Keys[gone, slot] = key; news = true; } }
        if((GaveHoles >> i & 1) == 0 && Enumerable.Range(0, 2 * Many).All(s => s % Many == i || Keys[i, s] != null)) GaveHoles |= 1 << i;
        if(Keys[i, i] != null && Keys[i, Many + i] != null) GaveMine |= 1 << i;
        for(var s = 0; s < 2 * Many; s++) if(Holes[s] == null && Enumerable.Range(0, Many).All(k => k == s % Many || Keys[k, s] != null)) { Holes[s] = CardLocks.Together(Enumerable.Range(0, Many).Where(k => k != s % Many).Select(k => Keys[k, s]!)); news = true; }
        return news || was != (Pass, HasPack, HasSpare, HasCards, GaveHoles, GaveMine);
    }
    /// <summary>One of them opened, if all the keys to it are there.</summary>
    internal int Open(int slot) { if(Pack.Length == 0) return CardRules.Hidden; if(slot < Whole.Length && Whole[slot] is { } own) return CardLocks.Open(Pack.AsSpan(slot * CardCurve.Size, CardCurve.Size), new[] { own }); for(var i = 0; i < Many; i++) if(Keys[i, slot] == null) return CardRules.Hidden; return CardLocks.Open(Pack.AsSpan(slot * CardCurve.Size, CardCurve.Size), Enumerable.Range(0, Many).Select(i => Keys[i, slot]!)); }
    internal bool Opens(int slot) { if(Pack.Length == 0) return false; for(var i = 0; i < Many; i++) if(Keys[i, slot] == null) return false; return true; }
}
