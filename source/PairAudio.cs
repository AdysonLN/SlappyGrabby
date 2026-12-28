using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

namespace GrabbySlappy;

// Stored only in the local plugin config, separately for each logged-in character.
[Serializable]
public sealed class PairAudioSettings {
    public bool AllMuted, DirectMuted, AutoMuted;
    // Direct keys are sync UIDs, auto keys are character idents. Missing means inherit.
    public Dictionary<string, bool> Overrides = new();
    public Dictionary<string, string> AutoNames = new();

    internal static PairAudioSettings ForEdit(Settings settings) {
        if(!settings.PairAudio.TryGetValue(settings.SyncOwner, out var its)) settings.PairAudio.Add(settings.SyncOwner, its = new());
        return its;
    }

    internal bool Muted(string key, bool direct, bool configured) =>
        Overrides.TryGetValue(key, out var muted) ? muted : Inherited(direct, configured);

    internal bool Inherited(bool direct, bool configured) => direct ? DirectMuted : AutoMuted && !configured;

    internal void Set(string key, bool? muted, string? autoName = null) {
        if(muted.HasValue) {
            Overrides[key] = muted.Value;
            if(autoName != null) AutoNames[key] = autoName;
        } else {
            Overrides.Remove(key);
            AutoNames.Remove(key);
        }
    }

    internal void Promote(string ident, string uid) {
        if(Overrides.Remove(ident, out var muted)) Overrides.TryAdd(uid, muted);
        AutoNames.Remove(ident);
    }
}

/// <summary>Which of the pairs are heard: muted one by one, by their group or all of them, as this character has it. A channel for each who's
/// heard, so that what's sounding of them can be stopped, and it's known when they last were.</summary>
/// <param name="settings">The owner changes with the character.</param>
/// <param name="senderOf">Whose sounds a character's are: their key in those settings, and whether they're a direct pair. Null: no pair's. No key: not to be heard.</param>
/// <param name="configured">An auto pair (by their character) has choices of its own.</param>
internal sealed class PairSounds(Settings settings, Func<nint, (string Key, bool Direct)?> senderOf, Func<string, bool> configured) {
    private readonly Dictionary<string, PairChannel> channels = new();
    private long nextSweep;

    // Hearing a pair or opening the list shouldn't give the character a settings entry.
    private PairAudioSettings? Prefs => settings.PairAudio.GetValueOrDefault(settings.SyncOwner);
    internal bool AllMuted { get => Prefs?.AllMuted ?? false; set => PairAudioSettings.ForEdit(settings).AllMuted = value; }
    internal bool DirectMuted { get => Prefs?.DirectMuted ?? false; set => PairAudioSettings.ForEdit(settings).DirectMuted = value; }
    internal IReadOnlyDictionary<string, string> AutoNames => Prefs is { } prefs ? prefs.AutoNames : ReadOnlyDictionary<string, string>.Empty;
    internal bool? Override(string key) => Prefs is { } prefs && prefs.Overrides.TryGetValue(key, out var muted) ? muted : null;
    internal bool Muted(string key, bool direct, bool configured) => Prefs?.Muted(key, direct, configured) ?? false;
    internal bool Inherited(bool direct, bool configured) => Prefs?.Inherited(direct, configured) ?? false;

    internal void SetOverride(string key, bool? muted, string? autoName = null) {
        var prefs = muted.HasValue ? PairAudioSettings.ForEdit(settings) : Prefs;
        prefs?.Set(key, muted, autoName);
    }

    /// <summary>A sound of this one's may be heard, and through which channel (null: nobody's of the pairs).</summary>
    internal bool Allow(nint source, out PairChannel? channel) {
        channel = null;
        if(source == 0 || senderOf(source) is not { } sender) return true;
        var (key, direct) = sender;
        if(key.Length == 0) return false;
        if(Prefs is { } prefs && (prefs.AllMuted || prefs.Muted(key, direct, !direct && configured(key)))) return false;
        if(!channels.TryGetValue(key, out channel)) channels[key] = channel = new(direct);
        return true;
    }

    /// <summary>When a sound of theirs was last heard, or will have been to its end (Environment.TickCount64) - 0: none lately.</summary>
    internal long HeardUntil(string key) => channels.TryGetValue(key, out var channel) ? channel.Until : 0;

    /// <summary>One pair muted or not, or (null) as their group is. What's sounding of a muted one stops.</summary>
    internal void Mute(string key, bool? muted, string? autoName) {
        SetOverride(key, muted, autoName);
        if(Muted(key, autoName == null, autoName != null && configured(key))) Stop(key);
    }

    /// <summary>What's sounding of one stopped.</summary>
    internal void Stop(string key) {
        if(channels.Remove(key, out var channel)) channel.Stopped = true;
    }

    internal void Clear() {
        foreach(var channel in channels.Values) channel.Stopped = true;
        channels.Clear();
    }

    /// <summary>The settings have changed: whoever is muted now stopped.</summary>
    internal void Refresh() {
        if(Prefs is not { } prefs) return;
        foreach(var (key, channel) in channels)
            if(prefs.AllMuted || prefs.Muted(key, channel.Direct, !channel.Direct && configured(key))) Stop(key);
    }

    /// <summary>(Every frame) channels nothing has come through for half a minute let go of.</summary>
    internal void Sweep() {
        var now = Environment.TickCount64;
        if(channels.Count == 0 || now < nextSweep) return;
        nextSweep = now + 5000;
        foreach(var (key, channel) in channels)
            if(now - Math.Max(channel.Created, channel.Until) > 30000) Stop(key);
    }

    /// <summary>An auto pair is a direct one now: what was set for their character goes to their code.</summary>
    internal void Promote(string uid, string ident) {
        if(ident.Length == 0) return;
        Prefs?.Promote(ident, uid);
        Stop(ident);
    }
}
