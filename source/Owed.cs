using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using SlappyProps;
using CardOwe = GrabbySlappy.Plugin.CardOwe;

namespace GrabbySlappy;

/// <summary>Who owes whom from the tables and how much, till it's paid: only on your own computer, nothing's moved by the plugin.</summary>
internal sealed class Owed(Settings config, Action save, Pairs pairs, TablePeople people) {
    private double told;                                        // (when there was last something new, till it's been shown)
    internal bool Any => config.RpCardOwed is { Count: > 0 };
    /// <summary>What's owed, for whoever shows it.</summary>
    internal readonly record struct One(CardOwe Of) { internal string Who => Of.Who; internal string Name => Of.Name; internal string Table => Of.Table; internal long Much => Of.Much; internal long GilThen => Of.GilThen; internal bool Mine => Of.Mine; internal bool Sent => Of.Sent; internal bool Theirs => Of.Theirs; }
    internal One[] All => config.RpCardOwed is { } owed ? owed.Select(o => new One(o)).ToArray() : [];
    /// <summary>All you owe, all you're owed.</summary>
    internal (long Mine, long Theirs) Sums() { long mine = 0, theirs = 0; if(config.RpCardOwed is { } owed) foreach(var o in owed) if(o.Mine) mine += o.Much; else theirs += o.Much; return (mine, theirs); }
    /// <summary>There's something new since this was last asked.</summary>
    internal bool News() { var had = told > 0; told = 0; return had; }

    /// <summary>Whoever that's with, if they're about. 0: they aren't.</summary>
    internal nint Here(in One owe) { var o = owe.Of; foreach(var r in pairs.All) if(r.Owner != 0 && (o.Uid.Length > 0 && r.Uid == o.Uid || CardLetters.Ident(r.Ident) == o.Who)) return r.Owner; return 0; }
    /// <summary>The game's own trade window, asked for with them: what goes into it is yours to put there. Not null: why not.</summary>
    internal string? Trade(in One o) { var who = Here(o); if(who != 0) foreach(var obj in Objects) if(obj.Address == who) { Targets.Target = obj; ChatLines.GameCommand("/trade"); return null; } return "They aren't here."; }
    /// <summary>Paid, or got: struck off here. Paid by you, it stays till they say they've got it.</summary>
    internal void Settled(in One owe) { if(owe.Mine) owe.Of.Sent = true; else config.RpCardOwed?.Remove(owe.Of); save(); }
    internal void Forget(in One owe) { config.RpCardOwed?.Remove(owe.Of); save(); }

    private const string Boards = "board";                      // (won and lost at chess and checkers: no table says it again)
    private List<CardOwe> Kept => config.RpCardOwed ??= new();
    private CardOwe Down(string table, string who, bool mine, long much) {
        var one = new CardOwe { Table = table, Who = who, Name = people.Name(who, true), Uid = pairs.ByCode.FirstOrDefault(r => CardLetters.Ident(r.Value.Ident) == who).Key ?? string.Empty, Much = much, Mine = mine, When = DateTime.Now, GilThen = people.Gil() };
        Kept.Add(one); return one;
    }
    /// <summary>What's written down from that table between you and somebody. (From before it was said which table: that one's, if it's as much, or from this evening)</summary>
    private List<CardOwe> From(string table, string who, bool mine, long much, bool settled = false) {
        var at = Kept.FindAll(o => o.Table == table && o.Who == who && o.Mine == mine); if(at.Count > 0 || much <= 0) return at;
        if(Kept.Find(o => o.Table.Length == 0 && o.Who == who && o.Mine == mine && (o.Much == much || !settled && DateTime.Now - o.When < TimeSpan.FromHours(3))) is { } old) { old.Table = table; at.Add(old); } return at;
    }

    /// <summary>What a table's game says you owe somebody, or they you: kept here too, each table's by itself, till it's paid - whatever becomes of the table. near: you're there.</summary>
    internal void Reads(string table, List<CardDebt> debts, string me, bool near) {
        var changed = false;
        foreach(var (who, mine) in debts.Where(d => d.From == me || d.To == me).Select(d => d.From == me ? (d.To, true) : (d.From, false)).Distinct().ToArray()) {
            long open = 0, sent = 0, got = 0; foreach(var d in debts) if(mine ? d.From == me && d.To == who : d.To == me && d.From == who) { if(d.Got) got = d.Much; else if(d.Sent) sent += d.Much; else open += d.Much; }
            var had = open + sent > 0 ? From(table, who, mine, Math.Max(open, sent)) : From(table, who, mine, got, true);
            foreach(var (much, paid) in new[] { (open, false), (sent, true) }) {
                if(much <= 0) continue; var one = had.Find(o => o.Sent == paid) ?? (open > 0 && sent > 0 ? null : had.FirstOrDefault());
                if(one == null) { one = Down(table, who, mine, much); (one.Sent, one.Apart, changed) = (paid, !people.Around(who), true); if(near) told = RpClock; }
                else { had.Remove(one); if(one.Much != much || one.Sent != paid) (one.Much, one.Sent, changed) = (much, paid, true); }
            }
            // (settled at the table: off here too)
            foreach(var one in had) { Kept.Remove(one); changed = true; }
        }
        if(changed) save();
    }
    /// <summary>Written down with what's owed from the card tables: only here, till it's paid. Won back: struck off again.</summary>
    internal void Lost(long much, bool mine, string who) {
        if(who.Length == 0) return; var back = Kept.Find(o => o.Table == Boards && o.Who == who && o.Mine != mine && !o.Sent); if(back != null) { var off = Math.Min(back.Much, much); back.Much -= off; much -= off; if(back.Much <= 0) Kept.Remove(back); }
        if(much > 0) { if(Kept.Find(o => o.Table == Boards && o.Who == who && o.Mine == mine && !o.Sent) is { } had) had.Much += much; else Down(Boards, who, mine, much); } told = RpClock; save();
    }

    // ---- what somebody who'd dropped out owes, or gets: told them as soon as they're about again

    private readonly Dictionary<(string Who, bool Mine), (long Much, double Till)> acks = new();
    private readonly HashSet<(string, long, string)> heard = new();   // (said once is enough: not back again after it's been struck off here)
    /// <summary>There's something to tell somebody.</summary>
    internal bool ToTell => acks.Count > 0 || (config.RpCardOwed?.Exists(o => o.Apart) ?? false);
    /// <summary>,"cw": what those owe who weren't there as it was written down, now they're about, all of it together; "cwt": the same, each table's; "ck": what they've told you of.</summary>
    internal string Say(double now) {
        var (all, each, got) = (string.Empty, string.Empty, string.Empty); static string Number(long much) => much.ToString(CultureInfo.InvariantCulture); static string Next(string text) => text.Length > 0 ? "," : string.Empty;
        if(config.RpCardOwed is { } owed && owed.Exists(o => o.Apart)) foreach(var with in owed.Where(o => o.Apart && o.Who.Length == 4 && people.Around(o.Who)).GroupBy(o => (o.Who, o.Mine))) {
            var way = with.Key.Mine ? -1 : 1; all += $"{Next(all)}\"{with.Key.Who}\",{Number(way * with.Sum(o => o.Much))}";
            foreach(var o in with) each += $"{Next(each)}\"{o.Who}\",{Number(way * o.Much)},\"{(o.Table.All(char.IsAsciiLetterOrDigit) ? o.Table : string.Empty)}\"";
        }
        foreach(var (with, ack) in acks) if(ack.Till > now) got += $"{Next(got)}\"{with.Who}\",{Number(ack.Much)}";
        return (all.Length > 0 ? $",\"cw\":[{all}],\"cwt\":[{each}]" : string.Empty) + (got.Length > 0 ? $",\"ck\":[{got}]" : string.Empty);
    }
    internal static List<(string Who, long Much)>? Read(JsonElement d, string name) => Read(d, name, 2)?.ConvertAll(o => (o.Who, o.Much));
    /// <summary>...and which table's each of it is.</summary>
    internal static List<(string Who, long Much, string Table)>? ReadTables(JsonElement d) => Read(d, "cwt", 3);
    private static List<(string Who, long Much, string Table)>? Read(JsonElement d, string name, int each) {
        if(!d.TryGetProperty(name, out var l) || l.ValueKind != JsonValueKind.Array || l.GetArrayLength() is var n && (n < each || n > 24 * each)) return null; var all = new List<(string, long, string)>();
        for(var i = 0; i + each <= n; i += each) if(l[i].ValueKind == JsonValueKind.String && l[i].GetString() is { Length: 4 } who && l[i + 1].ValueKind == JsonValueKind.Number && l[i + 1].TryGetInt64(out var much) && much is > -20_000_000_000 and < 20_000_000_000 and not 0) {
            var table = string.Empty; if(each == 3 && (l[i + 2].ValueKind != JsonValueKind.String || l[i + 2].GetString() is not { Length: < 24 } at || !at.All(char.IsAsciiLetterOrDigit))) continue; else if(each == 3) table = l[i + 2].GetString()!; all.Add((who, much, table));
        }
        return all;
    }
    /// <summary>What a pair says of it: theirs that you didn't know, yours that they do now. Not null: news of it.</summary>
    internal string? Hear(RemotePlayer remote, double now) {
        var side = remote.Games; if(side.CardOwes == null && side.CardAcks == null) return null; var me = people.Me; var who = CardLetters.Ident(remote.Ident); if(me.Length == 0 || who.Length != 4) return null; var changed = false; string? news = null;
        foreach(var (to, much) in side.CardAcks ?? new()) if(to == me && Kept.FindAll(o => o.Apart && o.Who == who && o.Mine == much < 0) is { Count: > 0 } told_ && told_.Sum(o => o.Much) == Math.Abs(much)) { foreach(var o in told_) o.Apart = false; changed = true; }
        var each = side.CardOwesAt; foreach(var (to, much) in side.CardOwes ?? new()) {
            if(to != me) continue; acks[(who, much > 0)] = (much, now + 20); if(each?.Exists(o => o.Who == me && o.Much > 0 == much > 0) == true) continue;
            // (an older plugin has it all as one, and doesn't say from where)
            var had = Kept.FindAll(o => o.Table != Boards && o.Who == who && o.Mine == much > 0); if(had.Count == 0) New(much, string.Empty); else if(had.Count == 1) Now(had[0], much);
        }
        foreach(var (to, much, table) in each ?? new()) if(to == me) { if(From(table, who, much > 0, Math.Abs(much)) is { Count: > 0 } had) Now(had[0], much); else New(much, table); }
        (side.CardOwes, side.CardOwesAt, side.CardAcks) = (null, null, null); if(changed) save(); return news;

        void Now(CardOwe had, long much) { if(had.Much != Math.Abs(much) && !had.Apart) { had.Much = Math.Abs(much); changed = true; } }
        void New(long much, string table) {
            if(!heard.Add((who, much, table))) return; var one = Down(table, who, much > 0, Math.Abs(much)); (one.Uid, one.Theirs) = (remote.Uid, true); changed = true; told = now;
            news = much > 0 ? $"While you were gone: you owe {people.Named(who)} {CardRules.Short(Math.Abs(much))}." : $"While you were gone: {people.Named(who)} owes you {CardRules.Short(Math.Abs(much))}.";
        }
    }
}
