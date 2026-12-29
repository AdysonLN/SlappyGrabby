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
    internal readonly record struct One(CardOwe Of) { internal string Who => Of.Who; internal string Name => Of.Name; internal long Much => Of.Much; internal long GilThen => Of.GilThen; internal bool Mine => Of.Mine; internal bool Sent => Of.Sent; internal bool Theirs => Of.Theirs; }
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

    /// <summary>What a table's game says you owe somebody, or they you: kept here too, till it's paid - whatever becomes of the table. near: you're there.</summary>
    internal void Reads(List<CardDebt> debts, string me, bool near) {
        var owed = config.RpCardOwed ??= new(); var changed = false;
        foreach(var d in debts) {
            if(d.From != me && d.To != me) continue; var mine = d.From == me; var who = mine ? d.To : d.From; var had = owed.Find(o => o.Who == who && o.Mine == mine);
            if(d.Got) { if(had != null) { owed.Remove(had); changed = true; } continue; }
            if(had == null) { owed.Add(new CardOwe { Who = who, Name = people.Name(who, true), Uid = pairs.ByCode.FirstOrDefault(r => CardLetters.Ident(r.Value.Ident) == who).Key ?? string.Empty, Much = d.Much, Mine = mine, When = DateTime.Now, GilThen = people.Gil(), Apart = !people.Around(who) }); changed = true; if(near) told = RpClock; }
            else if(had.Much != d.Much || had.Sent != d.Sent) { (had.Much, had.Sent) = (d.Much, d.Sent); changed = true; }
        }
        if(changed) save();
    }
    /// <summary>Written down with what's owed from the card tables: only here, till it's paid. Won back: struck off again.</summary>
    internal void Lost(long much, bool mine, string who) {
        if(who.Length == 0) return; var owed = config.RpCardOwed ??= new(); var back = owed.Find(o => o.Who == who && o.Mine != mine && !o.Sent); if(back != null) { var off = Math.Min(back.Much, much); back.Much -= off; much -= off; if(back.Much <= 0) owed.Remove(back); }
        if(much > 0) { var had = owed.Find(o => o.Who == who && o.Mine == mine && !o.Sent); if(had != null) had.Much += much; else owed.Add(new CardOwe { Who = who, Name = people.Name(who, true), Uid = pairs.ByCode.FirstOrDefault(r => CardLetters.Ident(r.Value.Ident) == who).Key ?? string.Empty, Much = much, Mine = mine, When = DateTime.Now, GilThen = people.Gil() }); } told = RpClock; save();
    }

    // ---- what somebody who'd dropped out owes, or gets: told them as soon as they're about again

    private readonly Dictionary<string, (long Much, double Till)> acks = new();
    private readonly HashSet<(string, long)> heard = new();   // (said once is enough: not back again after it's been struck off here)
    /// <summary>There's something to tell somebody.</summary>
    internal bool ToTell => acks.Count > 0 || (config.RpCardOwed?.Exists(o => o.Apart) ?? false);
    /// <summary>,"cw": what those owe who weren't there as it was written down, now they're about; "ck": what they've told you of.</summary>
    internal string Say(double now) {
        var text = string.Empty; if(config.RpCardOwed is { } owed) foreach(var o in owed) if(o.Apart && o.Who.Length == 4 && people.Around(o.Who)) text += $"{(text.Length > 0 ? "," : string.Empty)}\"{o.Who}\",{(o.Mine ? -o.Much : o.Much).ToString(CultureInfo.InvariantCulture)}"; if(text.Length > 0) text = $",\"cw\":[{text}]";
        var got = string.Empty; foreach(var (who, ack) in acks) if(ack.Till > now) got += $"{(got.Length > 0 ? "," : string.Empty)}\"{who}\",{ack.Much.ToString(CultureInfo.InvariantCulture)}"; return got.Length > 0 ? text + $",\"ck\":[{got}]" : text;
    }
    internal static List<(string Who, long Much)>? Read(JsonElement d, string name) {
        if(!d.TryGetProperty(name, out var l) || l.ValueKind != JsonValueKind.Array || l.GetArrayLength() is < 2 or > 48) return null; var all = new List<(string, long)>(); for(var i = 0; i + 1 < l.GetArrayLength(); i += 2) if(l[i].ValueKind == JsonValueKind.String && l[i].GetString() is { Length: 4 } who && l[i + 1].ValueKind == JsonValueKind.Number && l[i + 1].TryGetInt64(out var much) && Math.Abs(much) is > 0 and < 20_000_000_000) all.Add((who, much)); return all;
    }
    /// <summary>What a pair says of it: theirs that you didn't know, yours that they do now. Not null: news of it.</summary>
    internal string? Hear(RemotePlayer remote, double now) {
        if(remote.Games.CardOwes == null && remote.Games.CardAcks == null) return null; var me = people.Me; var who = CardLetters.Ident(remote.Ident); if(me.Length == 0 || who.Length != 4) return null; var owed = config.RpCardOwed ??= new(); var changed = false; string? news = null;
        foreach(var (to, much) in remote.Games.CardAcks ?? new()) if(to == me) foreach(var o in owed) if(o.Apart && o.Who == who && (o.Mine ? -o.Much : o.Much) == much) { o.Apart = false; changed = true; }
        foreach(var (to, much) in remote.Games.CardOwes ?? new()) {
            if(to != me) continue; acks[who] = (much, now + 20); var mine = much > 0; var had = owed.Find(o => o.Who == who && o.Mine == mine); if(had != null) { if(had.Much != Math.Abs(much) && !had.Apart) { had.Much = Math.Abs(much); changed = true; } continue; }
            if(heard.Contains((who, much))) continue; heard.Add((who, much)); owed.Add(new CardOwe { Who = who, Name = people.Name(who, true), Uid = remote.Uid, Much = Math.Abs(much), Mine = mine, When = DateTime.Now, GilThen = people.Gil(), Theirs = true }); changed = true; told = now; news = (mine ? $"While you were gone: you owe {people.Named(who)} {CardRules.Short(Math.Abs(much))}." : $"While you were gone: {people.Named(who)} owes you {CardRules.Short(Math.Abs(much))}.");
        }
        (remote.Games.CardOwes, remote.Games.CardAcks) = (null, null); if(changed) save(); return news;
    }
}
