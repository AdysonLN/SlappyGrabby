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
public sealed partial class Plugin {
    private sealed class TrustAsk {
        public string Uid = string.Empty, Ident = string.Empty, Known = string.Empty, Here = string.Empty;   // (Here: what they said, taken once you say yes)
        public DateTime HeardAt;
    }

    private readonly List<TrustAsk> trustAsks = new();
    private readonly HashSet<string> trustRefused = new();            // (code + character: you said no - till the plugin's loaded again)
    private readonly Dictionary<string, int> trustAsked = new();      // (how often each code was asked about)
    private const int TrustAsksMost = 3;                              // (a code: someone going through characters isn't asked about over and over)
    private const double TrustAskLasts = 75;                          // (s not heard from: gone - where they are comes every 30 s)

    /// <summary>The code a character's known by still speaks as them (or did a moment ago).</summary>
    private bool KnownCodeActive(string ident, string known) =>
        pinActive.TryGetValue(ident, out var active) && active.Uid == known && (DateTime.UtcNow - active.At).TotalSeconds < PinQuietSeconds;

    /// <summary>Another code says it's a character you know by <paramref name="known"/>, quiet now: you're asked - only about
    /// one around you.</summary>
    private void AskTrust(string uid, string ident, string known) {
        var now = DateTime.UtcNow;
        if(trustAsks.Find(a => a.Uid == uid && a.Ident == ident) is { } had) { had.HeardAt = now; had.Known = known; return; }
        if(trustRefused.Contains(uid + ident) || !byIdent.ContainsKey(ident) || trustAsks.Exists(a => a.Uid == uid) || trustAsks.Count >= 8) return;
        var asked = trustAsked.GetValueOrDefault(uid);
        if(asked >= TrustAsksMost) return;
        trustAsked[uid] = asked + 1;
        trustAsks.Add(new TrustAsk { Uid = uid, Ident = ident, Known = known, HeardAt = now });
        Log.Warning($"[sync] {uid} says they're a character known by another code ({known}), quiet for a while - you're asked");
    }

    /// <summary>What a code that's being asked about said: where they are, the newest.</summary>
    private void TrustHeard(string uid, string ident, string here) {
        if(trustAsks.Find(a => a.Uid == uid && a.Ident == ident) is { } ask) ask.Here = here;
    }

    /// <summary>(UI, every frame) the question, one at a time.</summary>
    private void UpdateTrust() {
        if(trustAsks.Count == 0) return;
        var now = DateTime.UtcNow;
        trustAsks.RemoveAll(a => (now - a.HeardAt).TotalSeconds > TrustAskLasts || SenderAccess(a.Uid) == PairAccess.None || !byIdent.ContainsKey(a.Ident) || KnownCodeActive(a.Ident, a.Known));
        if(trustAsks.Count == 0 || !byIdent.TryGetValue(trustAsks[0].Ident, out var actor)) return;
        var ask = trustAsks[0];
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * new Vector2(0.5f, 0.3f), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        var answer = 0;
        try {
            if(!ImGui.Begin("##codetrust", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse)) return;
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.85f, 1f), NameOf(actor));
            ImGui.SameLine(0, 4);
            ImGui.TextUnformatted("has a new sync code. Is it really them?");
            ImGui.TextDisabled($"Known code: {ask.Known}    New code: {ask.Uid}{(PairNote(ask.Uid) is { Length: > 0 } note ? $" ({note})" : string.Empty)}");
            ImGui.TextDisabled("Normal after a reinstall or on another PC. Not sure: ask them.");
            ImGui.Spacing();
            var size = new Vector2(140 * UiScale, 0);
            ImGui.PushID(ask.Uid + ask.Ident);
            if(ImGui.Button("Yes, it's them", size)) answer = 1;
            ImGui.SameLine();
            if(ImGui.Button("No", size)) answer = 2;
            ImGui.PopID();
        } finally { ImGui.End(); }
        if(answer != 0) AnswerTrust(ask, answer == 1);
    }

    private void AnswerTrust(TrustAsk ask, bool yes) {
        trustAsks.Remove(ask);
        if(!yes) { trustRefused.Add(ask.Uid + ask.Ident); return; }
        if(KnownCodeActive(ask.Ident, ask.Known)) return;
        var now = DateTime.UtcNow;
        config.CodePins[ask.Ident] = new CodePin { Uid = ask.Uid, Seen = now };
        pinActive[ask.Ident] = (ask.Uid, now);
        Save();
        Log.Warning($"[sync] {ask.Uid} is that character now - you said so (before: {ask.Known})");
        if(ask.Here.Length > 0) TakeSync(ask.Here);
    }

    private string PairNote(string uid) => config.SyncPairs.FirstOrDefault(p => p.Uid == uid)?.Note ?? string.Empty;

    /// <summary>Who's really asking, under a request: which of your pairs, and their code - the name above it is only the
    /// character they say they are.</summary>
    private string ConsentWho(RemotePlayer remote) =>
        !config.SyncPairs.Exists(p => p.Uid == remote.Uid) ? $"Auto pair - sync code {remote.Uid}"
        : PairNote(remote.Uid) is { Length: > 0 } note ? $"Your pair \"{note}\" - sync code {remote.Uid}" : $"Your pair - sync code {remote.Uid}";

    // ---------------------------------------------------------------- "always", by character and code

    /// <summary>The code a character goes by now: whoever's here as them, else the one they're known by.</summary>
    private string CodeOf(string ident) {
        foreach(var (uid, peer) in syncPeers) if(peer.Online && peer.Ident == ident) return uid;
        return config.CodePins.TryGetValue(ident, out var pin) ? pin.Uid : string.Empty;
    }

    /// <summary>Choices given to another code: what was allowed isn't, for this one (as everyone's) - what was refused still is.</summary>
    private void OnlyRefusals(AutoPairPref p) {
        p.HandsOk &= config.DefHandsOk; p.LeashOk &= config.DefLeashOk; p.CarryOk &= config.DefCarryOk; p.KissOk &= config.DefKissOk;
        p.UndressOk &= config.DefUndressOk; p.DpsOk &= config.DefDpsOk; p.TouchOk &= config.DefTouchOk;
        if(p.PairEmotes == Settings.EmotePolicy.Allow) p.PairEmotes = null;
    }

    /// <summary>An auto pair's choices as they count for this code.</summary>
    private AutoPairPref AutoPrefAs(AutoPairPref pref, string uid) {
        if(pref.Uid == uid && uid.Length > 0) return pref;
        var other = new AutoPairPref {
            Ident = pref.Ident, Name = pref.Name, Uid = uid, Paused = pref.Paused, PairEmotes = pref.PairEmotes, HandsOk = pref.HandsOk, LeashOk = pref.LeashOk,
            CarryOk = pref.CarryOk, KissOk = pref.KissOk, UndressOk = pref.UndressOk, DpsOk = pref.DpsOk, TouchOk = pref.TouchOk,
        };
        OnlyRefusals(other);
        return other;
    }

    /// <summary>...as they count for whoever that character is now (for the windows).</summary>
    private AutoPairPref? AutoPrefShown(string ident) => AutoPrefFor(ident) is { } pref ? AutoPrefAs(pref, CodeOf(ident)) : null;

    /// <summary>(Once, from before codes were kept with them) each one's choices go to the code that character's known by.</summary>
    private void GiveAutoPrefsCodes() {
        if(config.AutoPrefsHaveCodes) return;
        foreach(var pref in config.AutoPairPrefs) if(pref.Uid.Length == 0 && config.CodePins.TryGetValue(pref.Ident, out var pin)) pref.Uid = pin.Uid;
        config.AutoPrefsHaveCodes = true;
        Save();
    }
}
