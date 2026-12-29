using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

namespace SlappyProps;

// Somebody drops out in the middle of it - a crash, the line gone -, whoever keeps the table too. Their seat, their chips, their name stay. Everybody sees who's
// being waited for and how long yet; then they're asked: on without them, or wait. The table's never without somebody who keeps it: who'd be next is told
// all the time, and takes it from what was told last as soon as the one who had it isn't there. (What's done about it in the game itself: CardTablesStay.cs)

/// <summary>Somebody who's being waited for.</summary>
internal sealed class CardWait {
    public string Who = string.Empty; public bool Asked, Bank;   // (Asked: it's been long enough, now everybody's asked. Bank: what's played here is played against them)
    public double Till, AskedAt; public int Again;               // (till when it's waited; asked: till it goes on by itself, if nobody says anything. How often it's been that they'd rather wait on)
    public int Goes, Stays;                                      // (who's said on without them, who'd wait: a bit for each seat, the seventh whoever deals)
    internal readonly Dictionary<string, bool> Says = new();
}

/// <summary>What's told with a table beside its game: who keeps it now, who would next, who's being waited for.</summary>
internal sealed class CardCare {
    public int Reign; public string Keeper = string.Empty, First = string.Empty, Give = string.Empty;   // (Reign: how manyth to keep it - of two who say they do it's the later one. First: whoever put it up. Give: they're to have it back)
    public bool Needs, Frozen;                                   // (whoever keeps it now hasn't got the pack themselves; it stands still till the bank's back, or somebody else is)
    public int[] Need { get; } = new int[CardGame.PokerSeats]; public string Shares = string.Empty;   // (of whoever's all in: who has a part of the key to their cards, once they all have it; those parts on their way, each locked for one)
    public List<string> Next { get; } = new(); public List<CardWait> Waits { get; } = new();
    /// <summary>(Told by itself: TableExtras.cs)</summary>
    public TableExtras Extras { get; set; } = new();
    internal CardWait? Of(string who) { foreach(var w in Waits) if(w.Who == who) return w; return null; }

    internal string Say(double now) {
        var t = new StringBuilder(60); t.Append('1'); CardLetters.Put(t, Reign); CardLetters.PutName(t, Keeper); CardLetters.PutName(t, First); CardLetters.PutName(t, Give); CardLetters.PutBits(t, (Needs ? 1 : 0) | (Frozen ? 2 : 0));
        CardLetters.PutBits(t, Next.Count); foreach(var n in Next) CardLetters.PutName(t, n); CardLetters.PutBits(t, Waits.Count);
        foreach(var w in Waits) { CardLetters.PutName(t, w.Who); CardLetters.PutBits(t, (w.Asked ? 1 : 0) | (w.Bank ? 2 : 0)); CardLetters.Put(t, (long)Math.Ceiling(Math.Max(0, w.Till - now))); CardLetters.Put(t, w.Goes); CardLetters.Put(t, w.Stays); CardLetters.PutBits(t, Math.Min(w.Again, 63)); }
        if(Shares.Length > 0 || Array.Exists(Need, n => n != 0)) { t.Append('/'); foreach(var n in Need) CardLetters.PutBits(t, n); t.Append(Shares); } return t.ToString();
    }
    /// <summary>Read back; till when it's waited: from now on. Null: that's none.</summary>
    internal static CardCare? Hear(string t, double now) {
        if(t.Length is < 16 or > 4000 || t[0] != '1') return null; var at = 1; var c = new CardCare(); if(t.IndexOf('/') is > 0 and var cut) { var more = t[(cut + 1)..]; t = t[..cut]; if(more.Length < c.Need.Length) return null; for(var i = 0; i < c.Need.Length; i++) { var a = i; if(!CardLetters.Bits(more, ref a, out c.Need[i])) return null; } c.Shares = more[c.Need.Length..]; }
        if(!CardLetters.Get(t, ref at, out c.Reign, 1 << 20) || !CardLetters.Name(t, ref at, out c.Keeper) || c.Keeper.Length == 0 || !CardLetters.Name(t, ref at, out c.First) || !CardLetters.Name(t, ref at, out c.Give) || !CardLetters.Bits(t, ref at, out var f)) return null; (c.Needs, c.Frozen) = ((f & 1) != 0, (f & 2) != 0);
        if(!CardLetters.Bits(t, ref at, out var n) || n > 8) return null; for(var i = 0; i < n; i++) { if(!CardLetters.Name(t, ref at, out var w)) return null; c.Next.Add(w); }
        if(!CardLetters.Bits(t, ref at, out n) || n > 8) return null;
        for(var i = 0; i < n; i++) { var w = new CardWait(); if(!CardLetters.Name(t, ref at, out w.Who) || !CardLetters.Bits(t, ref at, out f) || !CardLetters.Get(t, ref at, out var left, 999) || !CardLetters.Get(t, ref at, out w.Goes, 127) || !CardLetters.Get(t, ref at, out w.Stays, 127) || !CardLetters.Bits(t, ref at, out w.Again)) return null; (w.Asked, w.Bank, w.Till) = ((f & 1) != 0, (f & 2) != 0, now + left); c.Waits.Add(w); }
        return at == t.Length ? c : null;
    }
    /// <summary>Of two who say they keep it: this one? (The later one; both as late: the same one on every screen)</summary>
    internal bool Over(CardCare than) => Reign != than.Reign ? Reign > than.Reign : string.CompareOrdinal(Keeper, than.Keeper) <= 0;
}

/// <summary>What only whoever's bank it is knows of a round: with it they can go on where it stopped.</summary>
internal sealed class CardBankKeeps {
    public int Round; public byte[] Secret = Array.Empty<byte>(); public string[] Seeds = Array.Empty<string>(); public int At, Hole = CardRules.Hidden;
    internal string Say() => $"{Round}.{CardLetters.Of(Secret)}.{string.Join(",", Seeds)}.{At}.{Hole}";
    internal static CardBankKeeps? Hear(string t) { var p = t.Split('.'); if(p.Length != 5 || !int.TryParse(p[0], out var round) || CardLetters.Bytes(p[1]) is not { Length: 16 } secret || !int.TryParse(p[3], out var at) || !int.TryParse(p[4], out var hole) || at is < 0 or > 400 || hole is < -1 or >= CardRules.Deck) return null; return new() { Round = round, Secret = secret, Seeds = p[2].Length == 0 ? Array.Empty<string>() : p[2].Split(','), At = at, Hole = hole }; }
}

/// <summary>One plugin's side of a table: what it's heard of it last and from whom, whether it keeps it itself - and when it's to.</summary>
internal class CardSide {
    public CardKeeper? Keep { get; private set; } public CardHeard? Heard { get; private set; } public string Line { get; private set; } = string.Empty; public string CareLine { get; private set; } = string.Empty; public string MoreLine { get; private set; } = string.Empty; public CardCare? Care { get; private set; } private CardBankKeeps? Bank;
    public double HeardAt { get; private set; } = -99; public double LostAt { get; private set; }                         // (LostAt: since when whoever keeps it isn't heard; 0: they are)
    internal const double Silent = 11, Blink = 2, Each = 3;      // (seconds without a word: gone too; just off the line for a moment; till the next one after me would)
    /// <summary>(Yours) opened, and you keep it.</summary>
    internal void Opens(CardGame g, bool hosted, string me) { var reign = (Keep?.Care.Reign ?? Care?.Reign ?? 0) + 1; Keep = new CardKeeper(g) { HostClicks = hosted, Me = me }; (Keep.Care.Reign, Keep.Care.First, LostAt) = (reign, me, 0); }
    internal void Shuts() => Keep = null;
    /// <summary>(Yours to keep) how it stands, as everybody's told.</summary>
    internal void Tells(double now) { if(Keep == null) return; (CareLine, MoreLine, Care) = (Keep.SayCare(now), Keep.Care.Extras.Say(), Keep.Care); Line = Keep.Say(); Heard = CardHeard.Of(Line); }
    /// <summary>Told again, and nothing's new.</summary>
    internal void Still(double heard) => HeardAt = Math.Max(HeardAt, heard);
    /// <summary>What you knew as the bank, before the game went.</summary>
    internal void Banks(string kept) => Bank ??= CardBankKeeps.Hear(kept);
    /// <summary>What somebody tells of it. True: that's how it is now. owns: the table itself is theirs.</summary>
    internal bool Hears(string from, bool owns, string line, string said, double now, string more = "") {
        var care = said.Length > 0 ? CardCare.Hear(said, now) : null; if(said.Length > 0 && (care == null || care.Keeper != from)) return false;
        if(care == null) { if(!owns || Keep != null || Care != null) return false; }   // (an older plugin's: only of its own)
        else if((Keep?.Care ?? Care) is { } had && had.Keeper.Length > 0) {
            // (only somebody who's at it, or was to be next; whoever put it up, whose bank it is)
            // (whoever I knew kept it last hasn't said a word for long: an earlier one's as good then. After a crash they don't know that they ever did)
            var quiet = Keep == null && now - HeardAt > Silent; if(care.Keeper != had.Keeper && (!care.Over(had) && !quiet || (Keep?.Game ?? Heard?.Game)?.SeatOf(from) is null or < 0 && !had.Next.Contains(from) && from != had.First && from != had.Give && from != Heard?.Game.Host && !owns)) return false; if(care.Keeper == had.Keeper && care.Reign < had.Reign && !quiet) return false;
            // (I've kept it, and somebody else does since: theirs)
            if(Keep != null) { Bank = Keep.BankKeeps ?? Bank; Keep = null; }
        }
        (HeardAt, LostAt) = (now, 0); if(line != Line) { Line = line; if(CardHeard.Of(line) is { } heard) Heard = heard; } if(said != CareLine) (CareLine, Care) = (said, care); if(Care != null && (more != MoreLine || care == Care)) (MoreLine, Care.Extras) = (more, TableExtras.Hear(more)); return true;
    }
    /// <summary>Whether it's mine to keep now: whoever did isn't there and I'm next - or they give it back to me. about: whether they're to be heard at all; here: at it. others: how far the others at it have heard.</summary>
    internal bool Due(string me, Func<string, bool> about, Func<string, bool> here, bool online, double now, int others = 0) {
        if(Keep != null || Care == null || me.Length == 0 || Heard?.Game is not { Closed: false }) return false; if(!online) { (LostAt, HeardAt) = (0, now); return false; }
        if(about(Care.Keeper) && now - HeardAt < Silent) { LostAt = 0; return Care.Give == me; } if(LostAt == 0) LostAt = now; var before = 0;
        // (somebody else at it has heard more of it than I have: theirs to go on from, unless they don't)
        if(others > Heard.Game.No && now - LostAt < Blink + 4 * Each) return false;
        foreach(var n in Care.Next) { if(n == me) return now - LostAt > Blink + before * Each; if(here(n)) before++; } return false;
    }
    /// <summary>Nobody's there who could: it can only be waited for whoever kept it.</summary>
    internal bool Nobody(string me, Func<string, bool> here) => Care == null || !Care.Next.Exists(n => n == me || here(n));
    internal bool Takes(string me, CardPlayer? player, double now) {
        if(CardKeeper.After(Line, Care, me, Heard?.Now is { } seal ? player?.PackOf(seal.Id) : null, Bank, LostAt > 0 ? Math.Max(.01, now - LostAt) : 0, now) is not { } keep) return false; (Keep, Care, LostAt, Bank) = (keep, keep.Care, 0, null); return true;
    }
}
