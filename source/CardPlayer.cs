using System;
using System.Collections.Generic;
using System.Linq;

namespace SlappyProps;

/// <summary>Yourself at a table: what you'd like to do, till it's been seen to, and your part of the cards. The only place your two are known.</summary>
internal sealed class CardPlayer {
    internal string Me { get; } private readonly List<CardWish> wishes = new(); private int n; private readonly Dictionary<int, CardHolder> holds = new(); private byte[] own = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
    /// <summary>What you add to that round's cards, or its number.</summary>
    internal string Part(byte[]? print) => CardShoe.Part(own, print);
    internal CardPlayer(string me) { Me = me; n = (int)((DateTime.UtcNow - new DateTime(2026, 1, 1)).TotalSeconds) & 0x3FFFFFF; }   // (more than whatever was asked before a crash)
    internal int Want(CardWant what, long a = 0, long b = 0, string who = "") { if(what is CardWant.Do or CardWant.Bet or CardWant.Away or CardWant.Insure) wishes.RemoveAll(w => w.What == what); if(wishes.Count > 6) wishes.RemoveAt(0); wishes.Add(new(++n, what, a, b, who)); return n; }
    /// <summary>What you do, it being your turn.</summary>
    internal void Do(CardGame g, CardAct act, long to = 0) => Want(CardWant.Do, (long)g.TurnNo << 6 | (long)act, to);
    internal bool Waits(CardWant what) => wishes.Any(w => w.What == what);
    /// <summary>Your two, in the hand that's played.</summary>
    internal int[]? Cards(CardHeard t) => t.Now != null && holds.TryGetValue(t.Now.Id, out var h) && h.Cards[0] >= 0 && h.Cards[1] >= 0 ? h.Cards : null;

    internal CardSaid Step(CardHeard t, long gil, CardCare? care = null) {
        var g = t.Game; var said = new CardSaid { Gil = Math.Clamp(gil, 0, CardRules.MostGil), Seed = g.Banked && g.Stage != CardStage.Shuffle ? CardPromise.NoPart : Part(t.Print) }; var i = g.SeatOf(Me);
        if(i >= 0) { n = Math.Max(n, g.Seats[i].Heard); wishes.RemoveAll(w => w.N <= g.Seats[i].Heard); } else if(t.Refused == Me) wishes.RemoveAll(w => w.N <= t.RefusedN);
        // (what's not for a table I'm not at: gone after I've got up)
        said.Wishes.AddRange(wishes.TakeLast(8));
        if(g.Kind == CardKind.Roulette && i >= 0) {
            if(LayRound != g.Round) { if(Lays.Count > 0) { Last.Clear(); Last.AddRange(Lays); } Lays.Clear(); (LayRound, Ready) = (g.Round, false); }
            if(g.Stage == CardStage.Bets && t.Print != null) { said.LayRound = g.Round; said.LayReady = Ready; foreach(var b in Lays) said.Lays.Add(b with { Much = b.Much / Math.Max(1, g.Small) }); }
        }
        foreach(var (seal, playing) in new[] { (t.Now, true), (t.Next, false) }) {
            if(seal == null || seal.IndexOf(Me) < 0) continue; if(!holds.TryGetValue(seal.Id, out var h)) holds[seal.Id] = h = new CardHolder(Me, seal.Id);
            if(h.Step(seal, g, playing, care?.Needs ?? false, playing ? care : null) is { } s) said.Seals.Add(s);
        }
        foreach(var id in holds.Keys.Where(id => id != t.Now?.Id && id != t.Next?.Id).ToArray()) holds.Remove(id);
        return said;
    }
    /// <summary>This hand's pack, if you've it.</summary>
    internal byte[]? PackOf(int id) => holds.TryGetValue(id, out var h) ? h.Pack : null;
    /// <summary>Your part of the cards, for your own computer: after a crash they're yours again.</summary>
    internal string Keep() => Me + ";" + CardLetters.Of(own) + ";" + string.Join(";", holds.Values.Select(h => h.Keep()).Where(h => h != null));
    internal static CardPlayer? Kept(string t) { var p = t.Split(';'); if(p.Length < 2 || p[0].Length != 4 || CardLetters.Bytes(p[1]) is not { Length: 16 } own) return null; var c = new CardPlayer(p[0]) { own = own }; foreach(var one in p.Skip(2).Take(4)) if(CardHolder.Kept(one) is { } h) c.holds[h.Id] = h; return c; }
    // ---- roulette: what you bet this round, all of it told each time till it's been heard
    internal List<WheelBet> Lays { get; } = new(); internal List<WheelBet> Last { get; } = new(); private int LayRound = -1; internal bool Ready { get; private set; } internal void Readies() => Ready = true;
    /// <summary>So much more on that (or less). What's wrong with it, else null.</summary>
    internal string? Lay(CardGame g, int on, long more) {
        var i = g.SeatOf(Me); if(i < 0 || g.Kind != CardKind.Roulette || g.Stage != CardStage.Bets || on < 0 || on >= Wheel.Spots.Length) return "No more bets."; var had = Lays.Find(b => b.On == on); var much = had.Much + more; var next = Lays.FindAll(b => b.On != on || b.Much == 0); next.RemoveAll(b => b.On == on);
        if(more > 0 && had.Much > 0) much = Math.Min(much, Math.Max(had.Much, g.MostOn(on))); if(much > 0) next.Add(new(on, much)); return Lay(g, next);
    }
    internal string? Lay(CardGame g, List<WheelBet> next) { var i = g.SeatOf(Me); if(i < 0) return "No more bets."; if(g.WheelWrong(i, next) is { } wrong && next.Count > 0) return wrong; Lays.Clear(); Lays.AddRange(next); Ready = false; return null; }
    /// <summary>What you've still in front of you, those laid.</summary>
    internal long LeftOf(CardGame g) { var i = g.SeatOf(Me); if(i < 0) return 0; var left = g.Seats[i].Money + g.Seats[i].Bets[0]; foreach(var b in Lays) left -= b.Much; return left; }
    internal void Drop(Predicate<CardWish> which) => wishes.RemoveAll(which);
}
