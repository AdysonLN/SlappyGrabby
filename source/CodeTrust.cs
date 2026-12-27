using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// A character is whoever a pair says they are: its hash is made of its name and world, which anyone can see. So the code
// first seen on a character stays its code (CodePins - Sync.cs), and another code saying it's them isn't taken by itself:
// while the known one's about, never; once it's quiet (a reinstall, another PC), only if you say it's them. And what you
// allowed someone "always" goes with their code too, not with the character alone.
internal sealed partial class KnownCodes {
    internal sealed class TrustAsk {
        public string Uid = string.Empty, Ident = string.Empty, Known = string.Empty, Here = string.Empty;   // (Here: what they said, taken once you say yes)
        public DateTime HeardAt;
    }

    private readonly List<TrustAsk> trustAsks = new();
    private readonly HashSet<string> trustRefused = new();            // (code + character: you said no - till the plugin's loaded again)
    private readonly Dictionary<string, int> trustAsked = new();      // (how often each code was asked about)
    private const int TrustAsksMost = 3;                              // (a code: someone going through characters isn't asked about over and over)
    private const double TrustAskLasts = 75;                          // (s not heard from: gone - where they are comes every 30 s)

    /// <summary>The code a character's known by still speaks as them (or did a moment ago).</summary>
    internal bool KnownCodeActive(string ident, string known, double seconds = PinQuietSeconds) =>
        pinActive.TryGetValue(ident, out var active) && active.Uid == known && (DateTime.UtcNow - active.At).TotalSeconds < seconds;

    /// <summary>Another code says it's a character you know by <paramref name="known"/>, quiet now: you're asked - only about
    /// one around you.</summary>
    private void AskTrust(string uid, string ident, string known) {
        var now = DateTime.UtcNow;
        if(trustAsks.Find(a => a.Uid == uid && a.Ident == ident) is { } had) { had.HeardAt = now; had.Known = known; return; }
        if(trustRefused.Contains(uid + ident) || !pairs.ByIdent.ContainsKey(ident) || trustAsks.Exists(a => a.Uid == uid) || trustAsks.Count >= 8) return;
        var asked = trustAsked.GetValueOrDefault(uid);
        if(asked >= TrustAsksMost) return;
        trustAsked[uid] = asked + 1;
        trustAsks.Add(new TrustAsk { Uid = uid, Ident = ident, Known = known, HeardAt = now });
        Log.Warning($"[sync] {APair(uid)} says they're a character known by another code ({known}), quiet for a while - you're asked");
    }

    /// <summary>What a code that's being asked about said: where they are, the newest.</summary>
    internal void TrustHeard(string uid, string ident, string here) {
        if(trustAsks.Find(a => a.Uid == uid && a.Ident == ident) is { } ask) ask.Here = here;
    }

    /// <summary>(UI, every frame) the question, one at a time.</summary>
    internal string? UpdateTrust() {
        if(trustAsks.Count == 0) return null;
        var now = DateTime.UtcNow;
        trustAsks.RemoveAll(a => (now - a.HeardAt).TotalSeconds > TrustAskLasts || roster.AccessOf(a.Uid) == PairAccess.None || !pairs.ByIdent.ContainsKey(a.Ident) || KnownCodeActive(a.Ident, a.Known));
        if(trustAsks.Count == 0 || !pairs.ByIdent.TryGetValue(trustAsks[0].Ident, out var actor)) return null;
        var ask = trustAsks[0];
        if(DrawTrust(ask, actor) is { } yes && AnswerTrust(ask, yes) && ask.Here.Length > 0) return ask.Here;
        return null;
    }

    private bool? DrawTrust(TrustAsk ask, nint actor) {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * new Vector2(0.5f, 0.3f), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        bool? answer = null;
        try {
            if(!ImGui.Begin("##codetrust", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse)) return null;
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), pairs.NameOf(actor));
            ImGui.SameLine(0, 4);
            ImGui.TextUnformatted("has a new sync code. Is it really them?");
            ImGui.TextDisabled($"Known code: {ask.Known}    New code: {ask.Uid}{(PairNote(ask.Uid) is { Length: > 0 } note ? $" ({note})" : string.Empty)}");
            ImGui.TextDisabled("This is normal after a reinstall or on another PC. If unsure, ask them.");
            ImGui.Spacing();
            var size = new Vector2(140 * UiScale, 0);
            ImGui.PushID(ask.Uid + ask.Ident);
            if(ImGui.Button("Yes, it's them", size)) answer = true;
            ImGui.SameLine();
            if(ImGui.Button("No", size)) answer = false;
            ImGui.PopID();
        } finally { ImGui.End(); }
        return answer;
    }

    private bool AnswerTrust(TrustAsk ask, bool yes) {
        trustAsks.Remove(ask);
        if(!yes) { trustRefused.Add(ask.Uid + ask.Ident); return false; }
        if(KnownCodeActive(ask.Ident, ask.Known)) return false;
        var now = DateTime.UtcNow;
        mainConfig.CodePins[ask.Ident] = new CodePin { Uid = ask.Uid, Seen = now };
        pinActive[ask.Ident] = (ask.Uid, now);
        codesNew = true;
        SaveKnownCodes(true);
        Log.Event("sync", $"{APair(ask.Uid)} is that character now - you said so (before: {ask.Known})");
        return true;
    }

    private string PairNote(string uid) => mainConfig.SyncPairs.FirstOrDefault(p => p.Uid == uid)?.Note ?? string.Empty;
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
