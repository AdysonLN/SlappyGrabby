using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace SlappyProps;

/// <summary>What a player's plugin says about one pack.</summary>
internal sealed class CardSealSaid {
    public int Id, Pass; public byte[]? Pack, Public, Spare; public bool HasPack, HasSpare, HasCards, Lost;
    public List<(int Slot, byte[] Key)> Keys = new(), For = new(); public List<(int To, byte[] Part)> Shares = new(); public List<(int Of, byte[] Keys)> Parts = new(); public int HasShares;
    internal void Say(StringBuilder t) {
        CardLetters.Put(t, Id); CardLetters.Put(t, Pass); CardLetters.PutBits(t, (HasPack ? 1 : 0) | (HasSpare ? 2 : 0) | (HasCards ? 4 : 0) | (Lost ? 8 : 0)); t.Append('.').Append(Pack == null ? "" : CardLetters.Of(Pack)).Append('.').Append(Public == null ? "" : CardLetters.Of(Public)).Append('.').Append(Spare == null ? "" : CardLetters.Of(Spare)).Append('.');
        foreach(var (s, k) in Keys) { CardLetters.PutBits(t, s); t.Append(CardLetters.Of(k)); } t.Append('.'); foreach(var (s, k) in For) { CardLetters.PutBits(t, s); t.Append(CardLetters.Of(k)); }
        if(HasShares != 0 || Shares.Count > 0 || Parts.Count > 0) { t.Append('.'); CardLetters.PutBits(t, HasShares); CardLetters.PutBits(t, Shares.Count); foreach(var (to, part) in Shares) { CardLetters.PutBits(t, to); t.Append(CardLetters.Of(part)); } foreach(var (of, part) in Parts) { CardLetters.PutBits(t, of); t.Append(CardLetters.Of(part)); } }
    }
    internal static CardSealSaid? Hear(string t) {
        var part = t.Split('.'); if(part.Length is not (6 or 7)) return null; var s = new CardSealSaid(); if(part.Length == 7) { var q = 0; var x = part[6]; if(!CardLetters.Bits(x, ref q, out s.HasShares) || !CardLetters.Bits(x, ref q, out var many) || many > CardGame.PokerSeats) return null; for(var i = 0; q < x.Length; i++) { if(!CardLetters.Bits(x, ref q, out var who)) return null; var long_ = i < many ? 96 : 86; if(q + long_ > x.Length || CardLetters.Bytes(x.Substring(q, long_)) is not { } b) return null; q += long_; if(i < many) s.Shares.Add((who, b)); else s.Parts.Add((who, b)); if(i > 12) return null; } } var at = 0; if(!CardLetters.Get(part[0], ref at, out s.Id, 1 << 30) || !CardLetters.Get(part[0], ref at, out s.Pass, 99) || !CardLetters.Bits(part[0], ref at, out var f)) return null; (s.HasPack, s.HasSpare, s.HasCards, s.Lost) = ((f & 1) != 0, (f & 2) != 0, (f & 4) != 0, (f & 8) != 0);
        if(part[1].Length > 0) s.Pack = CardLetters.Bytes(part[1]); if(part[2].Length == 43) s.Public = CardLetters.Bytes(part[2]); if(part[3].Length > 0) s.Spare = CardLetters.Bytes(part[3]);
        foreach(var (list, text) in new[] { (s.Keys, part[4]), (s.For, part[5]) }) { if(text.Length % 44 != 0 || text.Length > 44 * 17) return null; for(var i = 0; i < text.Length; i += 44) { var a = i; if(!CardLetters.Bits(text, ref a, out var slot) || CardLetters.Bytes(text.Substring(i + 1, 43)) is not { Length: CardCurve.Size } key) return null; list.Add((slot, key)); } }
        return s;
    }
}

/// <summary>A player's side of one pack: works out what's theirs to do, and gives a key only where the game says that card's to be seen.</summary>
internal sealed class CardHolder {
    private readonly string me; private BigInteger secret = CardCurve.Lock(); private CardLocks? locks; private byte[]? pack, spareTheirs; private readonly byte[]?[] mineOpened = new byte[2][];
    private byte[]? spare, passed; private int passedAt = -1; private Task<byte[]?>? work; private int workAt = -1; private readonly Dictionary<int, byte[]> keys = new();
    public int Id { get; } public int[] Cards { get; } = { CardRules.Hidden, CardRules.Hidden };   // (yours: nobody else's plugin has these)
    private static bool AtOnce;                                 // (no other thread for it: the tests)
    internal CardHolder(string who, int id) => (me, Id) = (who, id);
    private byte[] Key(int slot) => keys.TryGetValue(slot, out var k) ? k : keys[slot] = locks!.Key(slot);

    /// <param name="playing">This is the hand that's being played: g goes for it.</param>
    private byte[]?[]? publics; private List<(int To, byte[] Part)>? sharesMine; private readonly byte[]?[] sharesTheirs = new byte[CardGame.PokerSeats][];
    internal CardSealSaid? Step(CardSeal s, CardGame g, bool playing, bool needs = false, CardCare? care = null) {
        var i = s.IndexOf(me); if(i < 0) return null; var many = s.Many;
        // (been away since I'd put my lock on it, and nothing's left of that here: my part of it can't be done any more)
        if(locks == null && s.Pass > i) return new CardSealSaid { Id = Id, Lost = true }; if(locks == null || locks.Many != many || locks.Me != i) { locks = new CardLocks(Id, i, many); keys.Clear(); (pack, spare, passed, passedAt) = (null, null, null, -1); }
        var said = new CardSealSaid { Id = Id, Pass = -1 < passedAt ? passedAt : 0 };
        // (my go: shuffled and locked, on another thread)
        if(!s.Locked && s.Pass % many == i && s.Pass != passedAt) {
            if(workAt != s.Pass) { (var p, var have, var l) = (s.Pass, s.Pack, locks); workAt = p; if(AtOnce) work = Task.FromResult(l.Pass(p, have)); else work = GrabbySlappy.Background.Run("cards sealed", _ => l.Pass(p, have)); }
            if(work is { IsCompletedSuccessfully: true, Result: { } done }) (passed, passedAt, work) = (done, s.Pass, null);
        }
        if(passedAt >= s.Pass && passed != null) (said.Pass, said.Pack) = (passedAt, passed);
        if(needs && playing && s.Locked && pack != null) (said.Pass, said.Pack) = (s.Pass, pack);
        if(s.Locked && pack == null && s.Pack.Length == CardLocks.Slots(many) * CardCurve.Size) pack = s.Pack;
        // (what's mine for others to lock a letter with; the next one's spare; the one before's)
        if(s.HasSpare != s.All) { said.Public = CardCurve.Times(CardCurve.Base, CardCurve.Bytes(secret)) is var pub && many > 0 ? pub : null; if(s.Locked && s.Publics[(i + 1) % many] is { } next) said.Spare = spare ??= many > 2 ? locks.Spare(secret, next) : new byte[] { 1 }; }
        var before = (i + many - 1) % many; if(spareTheirs == null && s.Spares[before] is { } theirs) spareTheirs = many > 2 && s.Publics[before] is { } from ? CardLocks.Unsealed(theirs, secret, from, Id) ?? Array.Empty<byte>() : many > 2 ? null : Array.Empty<byte>();
        if(publics == null && Array.TrueForAll(s.Publics, p => p != null)) publics = (byte[]?[])s.Publics.Clone();
        (said.HasPack, said.HasSpare) = (pack != null, spareTheirs != null);
        if(!playing || pack == null || g.Stage < CardStage.Deal) return said;
        // the keys: to the others' own cards, dealt to them; to the middle's, as they're turned; all of those once I'm out of it. To mine: never, but at the end, if I'm still in it
        var seat = g.SeatOf(me); var folded = seat < 0 || g.Seats[seat].Folded || !g.Seats[seat].In;
        if((s.GaveHoles >> i & 1) == 0) for(var k = 0; k < 2 * many; k++) if(!locks.Mine(k)) said.Keys.Add((k, Key(k)));
        var may = folded ? 5 : g.Stage switch { CardStage.Flop => 3, CardStage.Turn => 4, CardStage.River => 5, CardStage.Show => 5, _ => 0 };
        for(var k = g.Table.Count; k < may; k++) said.Keys.Add((2 * many + k, Key(2 * many + k)));
        if(MayShow(g, seat) && (s.GaveMine >> i & 1) == 0) {
            // (both ways: my key, for whoever has the others' - and one that opens it alone, for whoever's taken the table over since)
            said.Keys.Add((i, Key(i))); said.Keys.Add((many + i, Key(many + i))); for(var k = 0; k < 2; k++) if(mineOpened[k] is { } rest) said.For.Add((k * many + i, CardLocks.Together(new[] { rest, Key(k * many + i) })));
        }
        if((s.Gone >> before & 1) != 0 && spareTheirs is { Length: 5 * CardCurve.Size } kept) for(var k = g.Table.Count; k < may; k++) said.For.Add((2 * many + k, kept.AsSpan(k * CardCurve.Size, CardCurve.Size).ToArray()));
        // (mine, opened with what the others gave: here, and nowhere else)
        for(var k = 0; k < 2; k++) { var slot = k * many + i; if(Cards[k] < 0 && s.Holes[slot] is { } rest && mineOpened[k] != rest) { mineOpened[k] = rest; Cards[k] = CardLocks.Open(pack.AsSpan(slot * CardCurve.Size, CardCurve.Size), new[] { rest, Key(slot) }); } }
        said.HasCards = Cards[0] >= 0 && Cards[1] >= 0; if(care != null && publics != null) Shares(s, g, seat, i, care, said); return said;
    }
    /// <summary>All in: a part of the key to my cards for each of those I play against. What I've got of theirs: given once it's cards on the table, they're in it and not there.</summary>
    private void Shares(CardSeal s, CardGame g, int seat, int i, CardCare care, CardSealSaid said) {
        var many = s.Many; static int Lock(int id, int of) => id + (1 << 27) + (of << 28); if(sharesMine == null && seat >= 0 && g.Seats[seat] is { Plays: true, Money: 0 } && g.Stage is >= CardStage.First and < CardStage.Show && mineOpened[0] is { } one && mineOpened[1] is { } two && said.HasCards) {
            var to = Enumerable.Range(0, many).Where(j => j != i && g.SeatOf(s.Order[j]) is >= 0 and var o && g.Seats[o].Plays && !g.Seats[o].Gone).ToArray(); if(to.Length > 1) { var a = CardLocks.Parts(CardLocks.Together(new[] { one, Key(i) }), to.Length); var b = CardLocks.Parts(CardLocks.Together(new[] { two, Key(many + i) }), to.Length); sharesMine = to.Select((j, n) => (j, CardLocks.Sealed(a[n].Concat(b[n]).ToArray(), secret, publics![j]!, Lock(Id, i)))).ToList(); }
        }
        if(sharesMine != null && care.Need[i] == 0) said.Shares.AddRange(sharesMine);
        for(var at = 0; at + CardSeal.ShareLetters <= care.Shares.Length; at += CardSeal.ShareLetters) { var q = at; if(!CardLetters.Bits(care.Shares, ref q, out var of) || !CardLetters.Bits(care.Shares, ref q, out var to) || to != i || of >= many || sharesTheirs[of] != null || CardLetters.Bytes(care.Shares.Substring(q, 96)) is not { } part) continue; sharesTheirs[of] = CardLocks.Unsealed(part, secret, publics![of]!, Lock(Id, of)); }
        for(var of = 0; of < many; of++) { if(sharesTheirs[of] is not { } mine) continue; said.HasShares |= 1 << of; if(g.Stage == CardStage.Show && (s.Gone >> of & 1) != 0 && g.SeatOf(s.Order[of]) is >= 0 and var o && g.Seats[o] is { Plays: true, Money: 0 } them && them.Hands[0].Contains(CardRules.Hidden) && (g.Table.Count == 5 || g.Seats.Count(q => q.Plays && q.Money > 0) <= 1)) said.Parts.Add((of, mine)); }
    }
    /// <summary>The pack as I have it.</summary>
    internal byte[]? Pack => pack;
    /// <summary>All of my part of it, for my own computer: to be there again after a crash.</summary>
    internal string? Keep() => locks == null || passed == null ? null : string.Join(",", Id.ToString(), me, locks.Me.ToString(), locks.Many.ToString(), Of(secret), Of(locks.All), string.Concat(locks.Each.Select(Of)), passedAt.ToString(), CardLetters.Of(passed), CardLetters.Of(pack ?? Array.Empty<byte>()), CardLetters.Of(spareTheirs ?? Array.Empty<byte>()), spareTheirs == null ? "0" : "1", CardLetters.Of(mineOpened[0] ?? Array.Empty<byte>()), CardLetters.Of(mineOpened[1] ?? Array.Empty<byte>()), Cards[0].ToString(), Cards[1].ToString(), CardLetters.Of(spare ?? Array.Empty<byte>()), publics == null ? string.Empty : string.Concat(publics.Select(p => CardLetters.Of(p!))), string.Join("_", sharesTheirs.Select(p => p == null ? string.Empty : Convert.ToHexString(p))), sharesMine == null ? string.Empty : string.Join("_", sharesMine.Select(p => p.To + "x" + Convert.ToHexString(p.Part))));
    private static string Of(BigInteger v) => CardLetters.Of(CardCurve.Bytes(v)); private static byte[]? None(byte[]? b) => b is { Length: > 0 } ? b : null;
    internal static CardHolder? Kept(string t) {
        var p = t.Split(','); if(p.Length != 20 || !int.TryParse(p[0], out var id) || !int.TryParse(p[2], out var at) || !int.TryParse(p[3], out var many) || many is < 2 or > CardGame.PokerSeats || at < 0 || at >= many || p[6].Length != 43 * CardLocks.Slots(many) || !int.TryParse(p[7], out var pass) || !int.TryParse(p[14], out var one) || !int.TryParse(p[15], out var two)) return null;
        BigInteger? V(string s) => CardLetters.Bytes(s) is { Length: CardCurve.Size } b ? CardCurve.Number(b) : null; if(V(p[4]) is not { } secret || V(p[5]) is not { } all) return null; var each = new BigInteger[CardLocks.Slots(many)]; for(var i = 0; i < each.Length; i++) { if(V(p[6].Substring(43 * i, 43)) is not { } v) return null; each[i] = v; }
        var h = new CardHolder(p[1], id) { secret = secret, locks = new CardLocks(id, at, many, all, each), passedAt = pass, passed = None(CardLetters.Bytes(p[8])), pack = None(CardLetters.Bytes(p[9])), spareTheirs = p[11] == "1" ? CardLetters.Bytes(p[10]) ?? Array.Empty<byte>() : null, spare = None(CardLetters.Bytes(p[16])) };
        (h.mineOpened[0], h.mineOpened[1]) = (None(CardLetters.Bytes(p[12])), None(CardLetters.Bytes(p[13]))); (h.Cards[0], h.Cards[1]) = (Math.Clamp(one, CardRules.Hidden, CardRules.Deck - 1), Math.Clamp(two, CardRules.Hidden, CardRules.Deck - 1));
        try { if(p[17].Length == 43 * many) { h.publics = new byte[many][]; for(var i = 0; i < many; i++) h.publics[i] = CardLetters.Bytes(p[17].Substring(43 * i, 43)) is { Length: CardCurve.Size } b ? b : throw new FormatException(); } var theirs = p[18].Split('_'); for(var i = 0; i < Math.Min(theirs.Length, h.sharesTheirs.Length); i++) h.sharesTheirs[i] = theirs[i].Length == 4 * CardCurve.Size ? Convert.FromHexString(theirs[i]) : null; if(p[19].Length > 0) h.sharesMine = p[19].Split('_').Select(x => (int.Parse(x.Split('x')[0]), Convert.FromHexString(x.Split('x')[1]))).ToList(); } catch(Exception e) when(e is FormatException or IndexOutOfRangeException) { return null; } return h;
    }
    /// <summary>Cards on the table: all five are out, or nobody's left who could bet on them - and I haven't folded.</summary>
    private static bool MayShow(CardGame g, int seat) => seat >= 0 && g.Stage == CardStage.Show && g.Seats[seat].Plays && g.Seats.Count(s => s.Plays) > 1 && (g.Table.Count == 5 || g.Seats.Count(s => s.Plays && s.Money > 0) <= 1);
}
