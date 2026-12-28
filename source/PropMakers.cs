using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy;

/// <summary>Who put each prop there in the first place. Whoever takes it up after that: it's still said to be theirs (its menu).</summary>
internal sealed class PropMakers(Props props, Pairs pairs) {
    /// <summary>What's told and kept of somebody: the beginning of their character's hash. Never a name.</summary>
    internal const int Long = 8;
    private readonly Dictionary<string, string> names = new();   // (as they were called when last seen: only here, for as long as the game's open)

    internal static string Short(string ident) => ident.Length >= Long ? ident[..Long] : string.Empty;
    internal static bool Fits(string said) => said.Length == Long && said.All(char.IsAsciiHexDigitUpper);
    private static string mineOf = string.Empty, mine = string.Empty;
    private static string Mine {
        get { var ident = Presence.MyIdent(); if(!ReferenceEquals(ident, mineOf)) (mineOf, mine) = (ident, Short(ident)); return mine; }
    }
    private static bool Is(string ident, string by) => ident.Length >= Long && ident.StartsWith(by, StringComparison.Ordinal);

    /// <summary>(Just there) one of yours.</summary>
    internal void Made(RpItem item) { if(!item.Test && (nint)item.P.Owner == props.Me) item.Whose.Made(Mine); }

    /// <summary>A pair's: whose they say it is - nobody's: their own. Known once, that's how it stays.</summary>
    internal void Heard(RpItem item, RemotePlayer remote, string by) {
        if(item.Whose.By.Length > 0) return;
        item.Whose.Made(by.Length > 0 ? by : Short(remote.Ident));
        Look(item.Whose.By);   // (while they're still about)
    }

    /// <summary>What pairs are told of it: only if it isn't yours.</summary>
    internal static string Says(RpItem item) => item.Whose.By.Length == Long && item.Whose.By != Mine ? item.Whose.By : string.Empty;

    /// <summary>What they're called.</summary>
    internal string NameOf(RpItem item) {
        if(item.Whose.By.Length == 0 ? item.From.Length == 0 : item.Whose.By == Mine) return "You";
        return Look(item.Whose.By) ?? "Somebody who isn't here";
    }

    private string? Look(string by) {
        if(by.Length == 0) return null;
        foreach(var remote in pairs.All) if(remote.Owner != 0 && Is(remote.Ident, by) && pairs.NameOf(remote.Owner) is { Length: > 0 } name and not "Someone") return Keep(name);
        // (no pair of yours, but they had it first: whoever's near and goes by that. Gone since: as they were called)
        foreach(var one in Objects) if(one is IPlayerCharacter && one.ObjectIndex < 200 && Is(pairs.IdentOf(one.Address), by) && one.Name.TextValue is { Length: > 0 } name) return Keep(name);
        return names.GetValueOrDefault(by);
        string Keep(string name) { if(names.Count > 200) names.Clear(); return names[by] = name; }
    }
}
