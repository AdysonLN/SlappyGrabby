using System;
using System.Collections.Generic;
using System.Threading;

namespace GrabbySlappy;

// Stored only in the local plugin config, separately for each logged-in character.
[Serializable]
public sealed class PairAudioSettings {
    public bool AllMuted, DirectMuted, AutoMuted;
    // Direct keys are sync UIDs, auto keys are character idents. Missing means inherit.
    public Dictionary<string, bool> Overrides = new();
    public Dictionary<string, string> AutoNames = new();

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

public sealed partial class Plugin {
    private PairAudioSettings AudioPrefs {
        get {
            var owner = mainConfig.SyncOwner;
            if(!mainConfig.PairAudio.TryGetValue(owner, out var prefs))
                mainConfig.PairAudio.Add(owner, prefs = new());
            return prefs;
        }
    }

    private readonly Dictionary<string, PairChannel> pairChannels = new();
    private long nextAudioSweep;

    /// <summary>A sound of this one's may be heard, and through which channel (null: nobody's of the pairs).</summary>
    private bool AllowSound(nint source, out PairChannel? channel) {
        channel = null;
        if(source == 0 || SenderOf(source) is not { } sender) return true;
        var (key, direct) = sender;
        if(key.Length == 0 || AudioPrefs.AllMuted || AudioPrefs.Muted(key, direct, !direct && AutoConfigured(key))) return false;
        if(!pairChannels.TryGetValue(key, out channel)) pairChannels[key] = channel = new(direct);
        return true;
    }

    /// <summary>When a sound of theirs was last heard, or will have been to its end (Environment.TickCount64) - 0: none lately.</summary>
    private long HeardUntil(string key) => pairChannels.TryGetValue(key, out var channel) ? channel.Until : 0;

    /// <summary>One pair muted or not, or (null) as their group is. What's sounding of a muted one stops.</summary>
    private void SetPairMute(string key, bool? muted, string? autoName) {
        AudioPrefs.Set(key, muted, autoName);
        if(AudioPrefs.Muted(key, autoName == null, autoName != null && AutoConfigured(key))) StopPairAudio(key);
    }

    private void StopPairAudio(string key) {
        if(pairChannels.Remove(key, out var channel)) channel.Stopped = true;
    }

    private void ClearPairAudio() {
        foreach(var channel in pairChannels.Values) channel.Stopped = true;
        pairChannels.Clear();
    }

    private void RefreshPairAudio() {
        foreach(var (key, channel) in pairChannels)
            if(AudioPrefs.AllMuted || AudioPrefs.Muted(key, channel.Direct, !channel.Direct && AutoConfigured(key))) StopPairAudio(key);
    }

    private void SweepPairAudio() {
        var now = Environment.TickCount64;
        if(pairChannels.Count == 0 || now < nextAudioSweep) return;
        nextAudioSweep = now + 5000;
        foreach(var (key, channel) in pairChannels)
            if(now - Math.Max(channel.Created, channel.Until) > 30000) StopPairAudio(key);
    }

    private void PromoteAudio(string uid, string ident) {
        if(ident.Length == 0) return;
        AudioPrefs.Promote(ident, uid);
        StopPairAudio(ident);
    }
}
