using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;

namespace GrabbySlappy;

// Auto pairs: people around you that another sync plugin (Lightless, Snowcloak, PlayerSync / Mare) syncs you with -
// a direct pair or a syncshell, either - are paired with you here too, for as long as you're near each other, if you
// both have "auto-pair" on. Nothing's added to your pairs list: the server matches you (each lists the other) and
// it ends when one of you leaves or turns it off. Hand holding and leashes still ask first (no whitelist for them).
public sealed partial class Plugin {
    // (each sync plugin's "who are you syncing around me" - their characters' addresses; Mare's offshoots all have it)
    private static readonly (string Name, string Gate)[] SyncPlugins = {
        ("Lightless", "LightlessSync.GetHandledAddresses"),
        ("Snowcloak", "Snowcloak.GetHandledAddresses"),
        ("PlayerSync", "MareSynchronos.GetHandledAddresses"),
        ("PlayerSync", "MareSempiterne.GetHandledAddresses"),
        ("PlayerSync", "PlayerSync.GetHandledAddresses"),
    };

    private readonly HashSet<string> autoPairUids = new();       // auto pairs now (the server says)
    private readonly HashSet<string> autoPairSaid = new();       // (...with those who are direct pairs as well)
    private readonly List<string> autoFound = new();             // which sync plugins answered
    private readonly Dictionary<string, (nint Address, string Name)> autoNearby = new();   // synced around you: hash -> who
    private DateTime autoAskedAt;
    private string autoSent = string.Empty;

    private volatile HashSet<nint> autoHandledFound = new();     // (asked in the game's update - see below)
    // (the last time a sync plugin said it syncs each one - and who they were then: their plugin drops them for a moment
    // whenever it applies them again (new clothes, mods, undressing), kept as an auto pair through that)
    private readonly Dictionary<nint, (string Ident, DateTime At)> autoSeen = new();
    private const double AutoKeepSeconds = 30;
    internal sealed record AutoReport(List<string> Responded, List<string> Active, DateTime At);
    private volatile AutoReport autoReport = new(new(),new(),default);
    private DateTime autoQueriedAt;

    /// <summary>The game's update (its main loop): the sync plugins asked who they sync around you - they only answer
    /// there (PlayerSync gives an empty list anywhere else).</summary>
    // (debug) the bone update should run once a game frame: twice (or none) and the hands, eased per run, could shake
    private int renderFrameAtTick, oddTicks, oddTwice, oddNone;
    private DateTime oddSaidAt;
    private void CheckBoneUpdatesPerFrame() {
        var runs = renderFrame - renderFrameAtTick;
        renderFrameAtTick = renderFrame;
        if(!LoggingOn) return;
        if(runs > 1) { oddTicks++; oddTwice++; } else if(runs == 0) { oddTicks++; oddNone++; }
        if(oddTicks > 0 && (DateTime.UtcNow - oddSaidAt).TotalSeconds > 10) {
            oddSaidAt = DateTime.UtcNow;
            Log.Warning($"[frames] bone update not once a frame in the last 10 s: {oddTwice} frames twice or more, {oddNone} frames none");
            oddTicks = oddTwice = oddNone = 0;
        }
    }

    private void OnFrameworkUpdate(Dalamud.Plugin.Services.IFramework framework) {
        overlay.Ticked();
        if(!CodeReady) return;   // (loading - Warm.cs)
        using var noted = CrashNote.Now?.During(CrashNote.Phase.Tick);
        Presence.Begin("the tick");
        using var allUpdate = Time("all: update");
        frameLists!.Tick.Run();   // (there: CodeReady)
    }

    /// <summary>Who the other sync plugins sync around you, asked every other second.</summary>
    private void AskSyncPlugins() {
        if(!config.AutoPair || sync == null || (DateTime.UtcNow - autoQueriedAt).TotalSeconds < 2) return;
        autoQueriedAt = DateTime.UtcNow;
        var found = new HashSet<nint>();
        var names = new List<string>();
        var active = new List<string>();
        if(!Client.IsGPosing)
            foreach(var (name, gate) in SyncPlugins) {
                try {
                    var addresses = Interface.GetIpcSubscriber<List<nint>>(gate).InvokeFunc();
                    if(addresses == null) continue;
                    if(!names.Contains(name)) names.Add(name);
                    var any = false;
                    foreach(var a in addresses) if(a != 0) { found.Add(a); any = true; }
                    if(any && !active.Contains(name)) active.Add(name);
                } catch(Exception) { }   // (not installed / not ready / an older version without it)
            }
        autoHandledFound = found;
        autoReport = new(names,active,Client.IsGPosing ? default : DateTime.UtcNow);
    }
    private void ForgetSyncPlugins() => autoHandledFound = new();   // (asking failed: nobody)

    /// <summary>Every couple of seconds: who the other sync plugins sync around you - sent to the server (their hashes).</summary>
    private void UpdateAutoPairs() {
        if(sync == null || syncUid.Length == 0 || AutoIdents(syncPeers) is not { } idents) return;
        var message = "{\"t\":\"auto\",\"idents\":[" + string.Join(',', idents.Select(i => $"\"{i}\"")) + "]}";
        if(message == autoSent) return;
        autoSent = message;
        sync.Send(message);
        Log.Trace("auto", $"{idents.Count} synced through {(autoFound.Count > 0 ? string.Join(" / ", autoFound) : "nothing")} around you - sent");
    }

    private SortedSet<string>? AutoIdents(IReadOnlyDictionary<string, PeerInfo> peers) {
        if((DateTime.UtcNow - autoAskedAt).TotalSeconds < 2) return null;
        autoAskedAt = DateTime.UtcNow;
        autoFound.Clear();
        var fresh = new HashSet<nint>();
        if(config.AutoPair) {
            foreach(var a in autoHandledFound) fresh.Add(a);
            autoFound.AddRange(autoReport.Responded);
        } else autoSeen.Clear();
        // their hashes (players only - the same as pairs find each other by)
        var idents = new SortedSet<string>(StringComparer.Ordinal);
        var paused = new HashSet<string>();
        foreach(var pair in config.SyncPairs)
            if(pair.Paused && peers.TryGetValue(pair.Uid, out var peer) && peer.Ident.Length > 0) paused.Add(peer.Ident);
        foreach(var pref in config.AutoPairPrefs) if(pref.Paused) paused.Add(pref.Ident);   // (auto pairs you paused)
        autoNearby.Clear();
        if(config.AutoPair && (fresh.Count > 0 || autoSeen.Count > 0)) {
            var seenNow = DateTime.UtcNow;
            var here = new HashSet<nint>();
            foreach(var obj in Objects) {
                if(obj.ObjectKind != ObjectKind.Pc || obj is not IPlayerCharacter pc) continue;
                var (name, ident) = Presence.IdentOf(pc);
                here.Add(obj.Address);
                // (synced now: noted - not said for a while, or someone else there now: not kept)
                if(fresh.Contains(obj.Address)) autoSeen[obj.Address] = (ident, seenNow);
                else if(autoSeen.TryGetValue(obj.Address, out var seen) && (seen.Ident != ident || (seenNow - seen.At).TotalSeconds > AutoKeepSeconds)) autoSeen.Remove(obj.Address);
                if(!autoSeen.ContainsKey(obj.Address)) continue;
                if(idents.Count >= 100) continue;
                autoNearby[ident] = (obj.Address, name);
                if(!paused.Contains(ident)) idents.Add(ident);   // (paused: not this way either)
            }
            // (not around you for a moment - a redraw takes them away and back: kept the same while, then dropped)
            foreach(var gone in autoSeen.Where(e => !here.Contains(e.Key) && (seenNow - e.Value.At).TotalSeconds > AutoKeepSeconds).Select(e => e.Key).ToList()) autoSeen.Remove(gone);
        }
        return idents;
    }

    private void ReceiveAutoPairs(JsonElement root) {
        var next = new HashSet<string>(StringComparer.Ordinal);
        autoPairSaid.Clear();
        if(config.AutoPair && syncUid.Length > 0 && root.TryGetProperty("uids", out var uids) && uids.ValueKind == JsonValueKind.Array)
            foreach(var u in uids.EnumerateArray()) {
                if(u.ValueKind != JsonValueKind.String || u.GetString() is not { } uid || !ValidSyncUid(uid) || uid == syncUid) continue;
                autoPairSaid.Add(uid);
                if(!config.SyncPairs.Any(p => p.Uid == uid)) next.Add(uid);
            }
        // Each roster replaces the last. Revoke before handling the next queued message.
        foreach(var uid in autoPairUids)
            if(!next.Contains(uid) && !config.SyncPairs.Any(p => p.Uid == uid)) ForgetPeer(uid);
        var added = next.Any(uid => !autoPairUids.Contains(uid));
        autoPairUids.Clear();
        autoPairUids.UnionWith(next);
        foreach(var uid in autoWaiting.Keys.ToArray()) if(!next.Contains(uid)) autoWaiting.Remove(uid);
        // (someone new: where you are sent again now - with what you hold - so they have you without the 30 s wait)
        if(added) { hereAt = hereSentAt = DateTime.MinValue; }
        Log.Trace("auto", $"{autoPairUids.Count} auto pair(s) now");
    }

    private bool AutoOnly(string uid) => SenderAccess(uid) == PairAccess.Auto;

    // An auto pair's "here" / "state" that came a moment before they were allowed (the server's list, or your sync plugin,
    // not caught up yet): held a short while, and taken again once they are - not dropped until their next one.
    private readonly Dictionary<string, (string Here, string State, DateTime At)> autoWaiting = new(StringComparer.Ordinal);
    private bool autoReplaying;
    private DateTime autoWaitTriedAt;
    private const double AutoWaitSeconds = 35;

    private void AutoHold(string uid, string text, bool state) {
        if(autoReplaying || !config.AutoPair || !ValidSyncUid(uid) || uid == syncUid) return;
        if(!autoWaiting.TryGetValue(uid, out var held)) {
            if(autoWaiting.Count >= 16) autoWaiting.Remove(autoWaiting.MinBy(w => w.Value.At).Key);   // (the oldest makes room)
            held = (string.Empty, string.Empty, DateTime.UtcNow);
        }
        autoWaiting[uid] = state ? (held.Here, text, held.At) : (text, held.State, DateTime.UtcNow);
    }

    private void RetryAutoHeld() {
        if(autoWaiting.Count == 0 || (DateTime.UtcNow - autoWaitTriedAt).TotalSeconds < 0.25) return;
        autoWaitTriedAt = DateTime.UtcNow;
        foreach(var (uid, held) in autoWaiting.ToArray()) {
            if((DateTime.UtcNow - held.At).TotalSeconds > AutoWaitSeconds || !config.AutoPair) { autoWaiting.Remove(uid); continue; }
            if(SenderAccess(uid) != PairAccess.Auto) continue;
            autoReplaying = true;
            try {
                if(held.Here.Length > 0 && !(syncPeers.TryGetValue(uid, out var p) && p.Online)) TakeSync(held.Here);
                if(!(syncPeers.TryGetValue(uid, out var peer) && peer.Online && TryGetAuthorizedOwner(uid, out _))) continue;
                if(held.State.Length > 0) TakeSync(held.State);
                autoWaiting.Remove(uid);
            } finally { autoReplaying = false; }
        }
    }

    // The redraw grace period is for discovery only. Permission needs the latest local IPC result.
    private bool IsLocalAutoPair(string ident, nint actor) {
        if(actor == 0 || !autoHandledFound.Contains(actor) || !autoNearby.TryGetValue(ident, out var near) ||
           near.Address != actor) return false;
        foreach(var pref in config.AutoPairPrefs)
            if(pref.Paused && pref.Ident == ident) return false;
        return true;
    }

    private void SetAutoPair(bool enabled) {
        config.AutoPair = enabled;
        SayAutoOff();
    }

    private void SayAutoOff() {
        foreach(var uid in autoPairUids)
            if(!config.SyncPairs.Any(p => p.Uid == uid)) ForgetPeer(uid);
        autoPairUids.Clear();
        autoPairSaid.Clear();
        autoWaiting.Clear();
        autoSent = string.Empty;
        ResetDiscovery();
    }

    private void ResetDiscovery() {
        autoNearby.Clear();
        autoSeen.Clear();
        autoHandledFound = new();
        autoQueriedAt = default;
        autoReport = new(new(),new(),default);
        autoAskedAt = default;
    }

    private AutoPairPref? AutoPrefFor(string ident) => ident.Length == 0 ? null : config.AutoPairPrefs.FirstOrDefault(p => p.Ident == ident);

    private void SetAutoPaused(AutoPairPref pref, bool paused) {
        if(pref.Paused == paused) return;
        pref.Paused = paused;
        Log.Act("pairs", $"an auto-pair {(paused ? "paused" : "resumed")}");
        if(paused) {
            foreach(var uid in autoPairUids)
                if(AutoOnly(uid) && syncPeers.TryGetValue(uid, out var peer) && peer.Ident == pref.Ident) { ForgetPeer(uid); consents.ForgetOnce(uid); }
        }
        AskAutoAgain();
    }

    private void AskAutoAgain() => autoAskedAt = default;

    // (back to the defaults: their own settings forgotten - and not paused any more)
    private void ResetAutoPair(string ident) {
        pairSounds.Prefs.Set(ident, null);
        config.AutoPairPrefs.RemoveAll(p => p.Ident == ident);
        AskAutoAgain();
    }

    private AutoPairPref AutoPrefMake(string ident, string name) {
        var pref = AutoPrefFor(ident);
        if(pref == null) {
            AutoPrefsRoom();
            config.AutoPairPrefs.Add(pref = new AutoPairPref { Ident = ident, HandsOk = config.DefHandsOk, LeashOk = config.DefLeashOk, CarryOk = config.DefCarryOk, KissOk = config.DefKissOk, UndressOk = config.DefUndressOk, DpsOk = config.DefDpsOk, TouchOk = config.DefTouchOk, Own = 0 });
        }
        if(name.Length > 0) pref.Name = name;
        if(CodeOf(ident) is { Length: > 0 } code && pref.Uid != code) { OnlyRefusals(pref); pref.Uid = code; }   // (given to another code: not this one's)
        return pref;
    }

    private const int AutoPrefsMost = 500;

    /// <summary>Room for one more's choices: the oldest that are only what everyone gets go, then the oldest that refuse nothing - those are asked
    /// about again, and it's said. Never a refusal: with nothing else left there are more of them.</summary>
    private void AutoPrefsRoom() {
        var all = config.AutoPairPrefs;
        while(all.Count >= AutoPrefsMost) {
            var plain = all.FindIndex(p => !p.Paused && !AutoPrefSet(p));
            var goes = plain >= 0 ? plain : all.FindIndex(p => !AutoPrefRefuses(p));
            if(goes < 0) return;
            if(plain < 0) Say($"[Slappy & Grabby] choices for more than {AutoPrefsMost} auto-pairs: what {(all[goes].Name is { Length: > 0 } name ? name : "the oldest of them")} may do is forgotten - you're asked again.");
            all.RemoveAt(goes);
        }
    }

    /// <summary>Anything kept from them that everyone else gets, or paused, or a "no" of its own.</summary>
    private bool AutoPrefRefuses(AutoPairPref p) =>
        p.Paused || p.PairEmotes is not (null or Settings.EmotePolicy.Allow) || p.AnimSync is not (null or Settings.EmotePolicy.Allow) || !p.TouchOk ||
        !p.HandsOk && config.DefHandsOk || !p.LeashOk && config.DefLeashOk || !p.CarryOk && config.DefCarryOk || !p.KissOk && config.DefKissOk ||
        !p.UndressOk && config.DefUndressOk || !p.DpsOk && config.DefDpsOk ||
        p.Own > 0 && ((p.Own & OwnHands) != 0 && !p.HandsOk || (p.Own & OwnLeash) != 0 && !p.LeashOk || (p.Own & OwnCarry) != 0 && !p.CarryOk || (p.Own & OwnKiss) != 0 && !p.KissOk ||
            (p.Own & OwnUndress) != 0 && !p.UndressOk || (p.Own & OwnDps) != 0 && !p.DpsOk);

    /// <summary>An auto pair's own choices (their character's), if they're one - null otherwise.</summary>
    private AutoPairPref? AutoPrefForUid(string uid) =>
        AutoOnly(uid) && syncPeers.TryGetValue(uid, out var peer) && AutoPrefFor(peer.Ident) is { } pref ? AutoPrefAs(pref, uid) : null;

    /// <summary>(The consent prompt's Accept Always, for an auto pair:) their choices, made if need be.</summary>
    private AutoPairPref? AutoPrefMakeForUid(string uid, string name) =>
        AutoOnly(uid) && syncPeers.TryGetValue(uid, out var peer) && peer.Ident.Length > 0 ? AutoPrefMake(peer.Ident, name) : null;

    /// <summary>Anything set for them that isn't what everyone gets (the Consent tab's defaults).</summary>
    private bool AutoPrefSet(AutoPairPref p) =>
        p.PairEmotes.HasValue || p.AnimSync.HasValue || p.Own > 0 || p.LewdOk ||
        p.HandsOk != config.DefHandsOk || p.LeashOk != config.DefLeashOk || p.CarryOk != config.DefCarryOk || p.KissOk != config.DefKissOk ||
        p.UndressOk != config.DefUndressOk || p.DpsOk != config.DefDpsOk || p.TouchOk != config.DefTouchOk;

    /// <summary>An auto pair's character has choices of its own.</summary>
    private bool AutoConfigured(string ident) => AutoPrefFor(ident) is { } pref && AutoPrefSet(pref);

    /// <summary>Whose sounds a character's are, as the pairs' sound settings know them: a direct pair by their code, an auto pair by their character.
    /// Null: no pair's. No key: a pair who may send nothing (any more), or whose character isn't known.</summary>
    private (string Key, bool Direct)? SenderOf(nint actor) {
        if(RemoteFor(actor) is not { } remote) return null;
        return SenderAccess(remote.Uid) switch {
            PairAccess.Direct => (remote.Uid, true),
            PairAccess.Auto when syncPeers.TryGetValue(remote.Uid, out var peer) => (peer.Ident, false),
            _ => (string.Empty, false),
        };
    }

    internal enum PairState { Online, Offline, Paused }
    internal readonly record struct PairRow(string Ident, string Name, nint Address, PairState Status, SyncPair? Direct = null, bool CustomPermissions = false) {
        internal string AudioKey => Direct?.Uid ?? Ident;
    }
    private readonly List<PairRow> visiblePairs = new(), configuredPairs = new();
    private readonly List<SyncPair> directRows = new();
    private readonly HashSet<string> listedIdents = new();
    private readonly HashSet<string> directUids = new();

    // Code pins and saved preferences identify a character, but only live Slappy presence
    // qualifies a nearby actor for Visible and its bulk audio controls.
    private void CollectPairRows(string find) {
        visiblePairs.Clear();
        configuredPairs.Clear();
        listedIdents.Clear();
        directUids.Clear();
        var now = DateTime.UtcNow;
        foreach(var pair in config.SyncPairs) {
            directUids.Add(pair.Uid);
            if(!syncPeers.TryGetValue(pair.Uid,out var peer) || !peer.Online || peer.Ident.Length == 0 ||
               !byIdent.TryGetValue(peer.Ident,out var address) || address == 0 || !listedIdents.Add(peer.Ident)) continue;
            var name = NearbyName(peer.Ident,address,pair.Note);
            if(find.Length == 0 || DirectMatch(pair,find,name))
                visiblePairs.Add(new(peer.Ident,name,address,pair.Paused ? PairState.Paused : PairState.Online,pair));
        }

        var audio = pairSounds.Prefs;
        foreach(var uid in autoPairUids) {
            if(!AutoOnly(uid) || !syncPeers.TryGetValue(uid,out var peer) || !peer.Online || peer.Ident.Length == 0) continue;
            AddAuto(peer.Ident,AutoPrefFor(peer.Ident),true);
        }
        foreach(var pref in config.AutoPairPrefs) AddAuto(pref.Ident,pref,false);
        foreach(var ident in audio.AutoNames.Keys) AddAuto(ident,null,false);

        void AddAuto(string ident,AutoPairPref? pref,bool online) {
            if(!listedIdents.Add(ident)) return;
            if(mainConfig.CodePins.TryGetValue(ident,out var pin) && directUids.Contains(pin.Uid) &&
                (now-pin.Seen).TotalDays < PinDays) return;
            var paused = pref?.Paused == true;
            var custom = pref != null && AutoPrefSet(pref);
            var configured = paused || custom || audio.Overrides.ContainsKey(ident);
            if(!online && !configured) return;
            byIdent.TryGetValue(ident,out var address);
            var fallback = pref?.Name is { Length: > 0 } saved ? saved : audio.AutoNames.GetValueOrDefault(ident,"someone");
            var name = NearbyName(ident,address,fallback);
            if(find.Length != 0 && !name.Contains(find,StringComparison.OrdinalIgnoreCase)) return;
            var row = new PairRow(ident,name,address,paused ? PairState.Paused : online ? PairState.Online : PairState.Offline,CustomPermissions: custom);
            if(online && address != 0) visiblePairs.Add(row);
            if(configured) configuredPairs.Add(row);
        }
        static int Compare(PairRow a, PairRow b) => a.Status != b.Status ? (int)a.Status - (int)b.Status :
            string.Compare(a.Name,b.Name,StringComparison.OrdinalIgnoreCase);
        visiblePairs.Sort(Compare);
        configuredPairs.Sort(Compare);
    }

    private string NearbyName(string ident,nint address,string fallback) =>
        Presence.NameAt(address,ident) ?? (autoNearby.TryGetValue(ident,out var near) ? near.Name : fallback);

    internal static bool DirectMatch(SyncPair pair,string find,string name) =>
        name.Contains(find,StringComparison.OrdinalIgnoreCase) || pair.Note.Contains(find,StringComparison.OrdinalIgnoreCase) ||
        pair.Uid.Contains(find,StringComparison.OrdinalIgnoreCase) || FormatUid(pair.Uid).Contains(find,StringComparison.OrdinalIgnoreCase);

    private bool DrawPairLists(string find, bool searchChanged) {
        var filtering = find.Length > 0;
        var sections = filtering ? searchSections : pairSections;
        if(filtering && searchChanged) sections.Direct = sections.Visible = sections.Configured = true;
        CollectPairRows(find);
        var changed = false;
        if((!filtering || visiblePairs.Count > 0) && PairHeader("Visible", FontAwesomeIcon.Eye,
            visiblePairs.Count(r => r.Status == PairState.Online), visiblePairs.Count, ref sections.Visible, false, ref changed)) {
            if(visiblePairs.Count == 0) EmptyPairList("No visible pairs");
            else changed |= DrawPairRows("##visiblePairs",visiblePairs);
        }

        // Stable partition without rearranging the saved list or moving a row during a click.
        var direct = directRows;
        direct.Clear();
        foreach(var pair in config.SyncPairs)
            if(!pair.Paused && (!filtering || DirectMatch(pair,find,DirectName(pair)))) direct.Add(pair);
        foreach(var pair in config.SyncPairs)
            if(pair.Paused && (!filtering || DirectMatch(pair,find,DirectName(pair)))) direct.Add(pair);
        if(filtering && direct.Count == 0 && visiblePairs.Count == 0 && configuredPairs.Count == 0)
            EmptyPairList("No matching pairs");
        if((!filtering || direct.Count > 0) && PairHeader("Direct Pairs", FontAwesomeIcon.UserFriends,
            direct.Count(DirectOnline), direct.Count, ref sections.Direct, true, ref changed)) {
            if(direct.Count == 0) EmptyPairList("No direct pairs");
            else changed |= DirectPairsTable(direct);
        }
        if((!filtering || configuredPairs.Count > 0) && PairHeader("Configured Auto-Pairs", FontAwesomeIcon.UserCog,
            configuredPairs.Count(r => r.Status == PairState.Online), configuredPairs.Count, ref sections.Configured, null, ref changed)) {
            if(configuredPairs.Count == 0) EmptyPairList("No configured pairs");
            else changed |= DrawPairRows("##autoconfigured",configuredPairs);
        }
        return changed;
    }

    private bool DrawPairRows(string id,List<PairRow> rows) {
        var changed = false;
        var width = ImGui.GetContentRegionAvail().X;
        var labelX = ImGui.GetCursorScreenPos().X + PairLabelInset;
        if(!BeginPairsTable(id, false)) return false;
        string? reset = null;
        SyncPair? remove = null;
        foreach(var (ident,name,address,status,direct,custom) in rows) {
            ImGui.PushID(ident);
            BeginPairRow(width);
            if(PairName(name, labelX) && address != 0) TargetPair(address);
            if(ImGui.IsItemHovered() && address != 0) PluginTip.Action("Target player");
            if(direct != null) {
                changed |= DirectPairControls(direct,ref remove);
                ImGui.PopID();
                continue;
            }
            var paused = status == PairState.Paused;
            ImGui.TableNextColumn();
            PairStatus(paused, status == PairState.Online);
            var muted = PairIndicators(ident, null, ref changed, name);
            ImGui.TableNextColumn();
            var configured = paused || custom || pairSounds.Prefs.Overrides.ContainsKey(ident);
            changed |= PairSettingsMenu(ident, null, out var forget, name, configured);
            if(forget) reset = ident;
            changed |= PairSpeaker(ident, muted, name);
            ImGui.SameLine();
            if(PairPauseButton(paused)) {
                SetAutoPaused(AutoPrefMake(ident, name), !paused);
                changed = true;
            }
            if(ImGui.IsItemHovered()) PluginTip.Action(paused ? "Resume sync" : "Pause sync");
            ImGui.PopID();
        }
        ImGui.EndTable();
        if(remove != null) { RemoveDirectPair(remove); changed = true; }
        if(reset != null) { ResetAutoPair(reset); changed = true; }
        if(changed) pairSounds.Refresh();
        return changed;
    }

    private static void TargetPair(nint address) {
        foreach(var obj in Objects) if(obj.Address == address) { Targets.Target = obj; break; }
    }
}
