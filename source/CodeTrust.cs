using System;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

// A character is whoever a pair says they are: its hash is made of its name and world, which anyone can see. So the code
// first seen on a character stays its code (CodePins - Sync.cs) while it's about, and another code saying it's them isn't
// taken. Once it's quiet (a reinstall, another PC) the other one is them, and nobody's asked: they get what anybody gets,
// as what you allowed someone "always" goes with their code too, not with the character alone.
internal sealed partial class KnownCodes {
    private readonly Dictionary<string, HashSet<string>> takenOver = new();   // (by code: the characters it took over from another, till the plugin's loaded again)
    private const int TakesMost = 3;                                  // (a code: someone going through characters isn't all of them)

    /// <summary>The code a character's known by still speaks as them (or did a moment ago).</summary>
    internal bool KnownCodeActive(string ident, string known, double seconds = PinQuietSeconds) =>
        pinActive.TryGetValue(ident, out var active) && active.Uid == known && (DateTime.UtcNow - active.At).TotalSeconds < seconds;

    /// <summary>Another code says it's a character you know by <paramref name="known"/>, quiet now: it's them - one that's
    /// around you, and not one after the other.</summary>
    private bool TakesOver(string uid, string ident, string known) {
        if(!pairs.ByIdent.ContainsKey(ident)) return false;
        if(!takenOver.TryGetValue(uid, out var had)) takenOver[uid] = had = new();
        if(!had.Contains(ident) && had.Count >= TakesMost) return false;
        if(had.Add(ident)) Log.Event("sync", $"{APair(uid)} is a character known by another code till now ({known}), quiet for a while");
        return true;
    }
}

internal sealed partial class PairList {
    // ---------------------------------------------------------------- "always", by character and code

    /// <summary>The code a character goes by now: whoever's here as them, else the one they're known by.</summary>
    private string CodeOf(string ident) {
        foreach(var (uid, peer) in roster) if(peer.Online && peer.Ident == ident) return uid;
        return config.CodePins.TryGetValue(ident, out var pin) ? pin.Uid : string.Empty;
    }

    /// <summary>Choices given to another code: what was allowed isn't, for this one (as everyone's) - what was refused still is.</summary>
    private void OnlyRefusals(AutoPairPref p) {
        p.Throws &= config.DefThrows; p.Fluids &= config.DefFluids;   // (before Touch: not set yet, they go by it)
        p.HandsOk &= config.DefHandsOk; p.LeashOk &= config.DefLeashOk; p.CarryOk &= config.DefCarryOk; p.KissOk &= config.DefKissOk;
        p.UndressOk &= config.DefUndressOk; p.DpsOk &= config.DefDpsOk; p.TouchOk &= config.DefTouchOk;
        p.LewdOk = false;
        if(p.PairEmotes == Settings.EmotePolicy.Allow) p.PairEmotes = null;
        if(p.AnimSync == Settings.EmotePolicy.Allow) p.AnimSync = null;
    }

    /// <summary>An auto pair's choices as they count for this code.</summary>
    internal AutoPairPref AutoPrefAs(AutoPairPref pref, string uid) {
        if(pref.Uid == uid && uid.Length > 0) return pref;
        var other = new AutoPairPref {
            Ident = pref.Ident, Name = pref.Name, Uid = uid, Paused = pref.Paused, PairEmotes = pref.PairEmotes, AnimSync = pref.AnimSync, HandsOk = pref.HandsOk, LeashOk = pref.LeashOk,
            CarryOk = pref.CarryOk, KissOk = pref.KissOk, UndressOk = pref.UndressOk, DpsOk = pref.DpsOk, TouchOk = pref.TouchOk, Throws = pref.Throws, Fluids = pref.Fluids, Own = pref.Own, LewdOk = pref.LewdOk,
        };
        OnlyRefusals(other);
        return other;
    }

    /// <summary>...as they count for whoever that character is now (for the windows).</summary>
    internal AutoPairPref? AutoPrefShown(string ident) => AutoPrefFor(ident) is { } pref ? AutoPrefAs(pref, CodeOf(ident)) : null;

    /// <summary>(Once, from before codes were kept with them) each one's choices go to the code that character's known by.</summary>
    internal void GiveAutoPrefsCodes() {
        if(config.AutoPrefsHaveCodes) return;
        foreach(var pref in config.AutoPairPrefs) if(pref.Uid.Length == 0 && config.CodePins.TryGetValue(pref.Ident, out var pin)) pref.Uid = pin.Uid;
        config.AutoPrefsHaveCodes = true;
        Save();
    }
}
