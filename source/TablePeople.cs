using System;
using System.Collections.Generic;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>Who's at the tables: what each is known by there and called, whether they're about, what you have on you.</summary>
internal sealed class TablePeople(Pairs pairs) {
    private int meFrame = -1; private string me = string.Empty; private long gil; private double gilAt = -9;
    /// <summary>What you're known by at a table: four letters.</summary>
    internal string Me { get { if(meFrame != renderFrame) (meFrame, me) = (renderFrame, SelfActor() is { } you ? CardLetters.Ident(pairs.IdentOf(you.Address)) : string.Empty); return me; } }
    /// <summary>What you have on you: only read.</summary>
    internal unsafe long Gil() {
        if(RpClock - gilAt is >= 0 and < .5) return gil; gilAt = RpClock;
        try { var bags = FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance(); gil = bags == null ? 0 : Math.Min(bags->GetGil(), CardRules.MostGil); } catch(Exception) { gil = 0; } return gil;
    }

    private readonly Dictionary<string, string> known = new();   // (whoever's been at a table with you: only here, for as long as the game's open)
    /// <summary>What they're called. whole: with their second name. Seen once, they're known by it as long as the game's open.</summary>
    internal string Name(string who, bool whole = false) {
        if(who.Length == 0) return "Nobody"; if(who == Me) return "You"; foreach(var r in pairs.All) if(r.Owner != 0 && CardLetters.Ident(r.Ident) == who && pairs.NameOf(r.Owner) is { Length: > 0 } theirs and not "Someone") return Short(theirs);
        // (not a pair of yours, but at the same table: whoever's near and goes by that. Gone since: as they were called)
        foreach(var obj in Objects) if(obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter && CardLetters.Ident(pairs.IdentOf(obj.Address)) == who) return Short(obj.Name.TextValue); return known.TryGetValue(who, out var was) ? Short(was) : "Someone";
        string Short(string name) { if(name.Length > 0) { if(known.Count > 60) known.Clear(); known[who] = name; } var cut = name.IndexOf(' '); return !whole && cut > 0 ? name[..cut] : name; }
    }
    private readonly Dictionary<string, (string Name, double At)> names = new();
    internal string Named(string who) { if(names.TryGetValue(who, out var had) && RpClock - had.At < 3) return had.Name; if(names.Count > 40) names.Clear(); var name = Name(who); names[who] = (name, RpClock); return name; }
    /// <summary>Whether that one of the pairs is about at all, at the table or not.</summary>
    internal bool Around(string who) { foreach(var r in pairs.All) if(r.Owner != 0 && Environment.TickCount64 - r.Games.CardTick < 40_000 && CardLetters.Ident(r.Ident) == who) return true; return false; }
    private readonly Dictionary<string, (bool Is, double At)> afk = new(); private const uint AwayFromKeyboard = 17;   // (the game's own number for it: its OnlineStatus sheet)
    /// <summary>Whether the game shows them as away from their keyboard. Looked up once a second.</summary>
    internal bool Afk(string who) {
        if(afk.TryGetValue(who, out var had) && RpClock - had.At is >= 0 and < 1) return had.Is; nint at = 0; if(who == Me) at = SelfActor()?.Address ?? 0; else foreach(var r in pairs.All) if(r.Owner != 0 && CardLetters.Ident(r.Ident) == who) { at = r.Owner; break; }
        var is_ = false; if(at != 0) foreach(var obj in Objects) if(obj.Address == at) { is_ = obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter { OnlineStatus.RowId: AwayFromKeyboard }; break; } if(afk.Count > 40) afk.Clear(); afk[who] = (is_, RpClock); return is_;
    }
    /// <summary>What they were called when they were last seen. Null: they weren't.</summary>
    internal string? WasCalled(string who) => known.GetValueOrDefault(who);
    internal void Remember(string who, string name) => known.TryAdd(who, name);
    /// <summary>Seen while they're there: who it was, if they go.</summary>
    internal void Meets(string who) { if(who.Length > 0 && !known.ContainsKey(who)) Name(who); }
    private readonly Dictionary<string, double> elsewhere = new();   // (gone to another place, as they said themselves)
    /// <summary>A pair's gone somewhere else (not crashed): a table needn't wait for them.</summary>
    internal void WentOff(string ident) => elsewhere[CardLetters.Ident(ident)] = RpClock;
    internal bool Elsewhere(string who) => elsewhere.TryGetValue(who, out var at) && RpClock - at < 120 && !Around(who);
}
