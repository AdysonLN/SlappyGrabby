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
    private readonly List<string> autoFound = new();             // which sync plugins answered
    private readonly Dictionary<string, (nint Address, string Name)> autoNearby = new();   // synced around you: hash -> who
    private DateTime autoAskedAt;
    private string autoSent = string.Empty;

    private volatile HashSet<nint> autoHandledFound = new();     // (asked in the game's update - see below)
    // (the last time a sync plugin said it syncs each one - and who they were then: their plugin drops them for a moment
    // whenever it applies them again (new clothes, mods, undressing), kept as an auto pair through that)
    private readonly Dictionary<nint, (string Ident, DateTime At)> autoSeen = new();
    private const double AutoKeepSeconds = 30;
    private volatile List<string> autoFoundNow = new();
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
        EnsurePhoneMouse();   // (the selfie's right mouse button kept from the game: put on from the window's own thread)
        FightKeysTick();      // (a fight's keys: read, and kept from the game, before it reads them)
        ComboKeysTick();      // (a key combo held: its key kept from the game - KeyCombos.cs)
        CheckBoneUpdatesPerFrame();
        try {
            if(!config.AutoPair || sync == null || (DateTime.UtcNow - autoQueriedAt).TotalSeconds < 2) return;
            autoQueriedAt = DateTime.UtcNow;
            var found = new HashSet<nint>();
            var names = new List<string>();
            if(!Client.IsGPosing)
                foreach(var (name, gate) in SyncPlugins) {
                    try {
                        var addresses = Interface.GetIpcSubscriber<List<nint>>(gate).InvokeFunc();
                        if(addresses == null) continue;
                        if(!names.Contains(name)) names.Add(name);
                        foreach(var a in addresses) if(a != 0) found.Add(a);
                    } catch(Exception) { }   // (not installed / not ready / an older version without it)
                }
            autoHandledFound = found;
            autoFoundNow = names;
        } catch(Exception ex) {
            autoHandledFound = new();
            Log.Warning($"[auto] asking the sync plugins failed ({ex.Message})");
        }
    }

    /// <summary>Every couple of seconds: who the other sync plugins sync around you - sent to the server (their hashes).</summary>
    private void UpdateAutoPairs() {
        if(sync == null || syncUid.Length == 0) return;
        if((DateTime.UtcNow - autoAskedAt).TotalSeconds < 2) return;
        autoAskedAt = DateTime.UtcNow;
        autoFound.Clear();
        var fresh = new HashSet<nint>();
        if(config.AutoPair) {
            foreach(var a in autoHandledFound) fresh.Add(a);
            autoFound.AddRange(autoFoundNow);
        } else autoSeen.Clear();
        // their hashes (players only - the same as pairs find each other by)
        var idents = new SortedSet<string>(StringComparer.Ordinal);
        var paused = config.SyncPairs.Where(p => p.Paused && syncPeers.TryGetValue(p.Uid, out var pp) && pp.Ident.Length > 0).Select(p => syncPeers[p.Uid].Ident).ToHashSet();
        foreach(var pref in config.AutoPairPrefs) if(pref.Paused) paused.Add(pref.Ident);   // (auto pairs you paused)
        autoNearby.Clear();
        var seenNow = DateTime.UtcNow;
        if(config.AutoPair && (fresh.Count > 0 || autoSeen.Count > 0)) {
            var here = new HashSet<nint>();
            foreach(var obj in Objects) {
                if(obj.ObjectKind != ObjectKind.Pc || obj is not IPlayerCharacter pc) continue;
                var ident = CharacterIdent(pc.Name.TextValue, pc.HomeWorld.RowId);
                here.Add(obj.Address);
                // (synced now: noted - not said for a while, or someone else there now: not kept)
                if(fresh.Contains(obj.Address)) autoSeen[obj.Address] = (ident, seenNow);
                else if(autoSeen.TryGetValue(obj.Address, out var seen) && (seen.Ident != ident || (seenNow - seen.At).TotalSeconds > AutoKeepSeconds)) autoSeen.Remove(obj.Address);
                if(!autoSeen.ContainsKey(obj.Address)) continue;
                if(idents.Count >= 100) continue;
                autoNearby[ident] = (obj.Address, pc.Name.TextValue);
                if(!paused.Contains(ident)) idents.Add(ident);   // (paused: not this way either)
            }
            // (not around you for a moment - a redraw takes them away and back: kept the same while, then dropped)
            foreach(var gone in autoSeen.Where(e => !here.Contains(e.Key) && (seenNow - e.Value.At).TotalSeconds > AutoKeepSeconds).Select(e => e.Key).ToList()) autoSeen.Remove(gone);
        }
        var message = "{\"t\":\"auto\",\"idents\":[" + string.Join(',', idents.Select(i => $"\"{i}\"")) + "]}";
        if(message == autoSent) return;
        autoSent = message;
        sync.Send(message);
        Log.Warning($"[auto] {idents.Count} synced through {(autoFound.Count > 0 ? string.Join(" / ", autoFound) : "nothing")} around you - sent");
    }

    private void ReceiveAutoPairs(JsonElement root) {
        var next = new HashSet<string>(StringComparer.Ordinal);
        if(config.AutoPair && syncUid.Length > 0 && root.TryGetProperty("uids", out var uids) && uids.ValueKind == JsonValueKind.Array)
            foreach(var u in uids.EnumerateArray()) {
                if(u.ValueKind != JsonValueKind.String || u.GetString() is not { } uid || !ValidSyncUid(uid) || uid == syncUid) continue;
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
        Log.Warning($"[auto] {autoPairUids.Count} auto pair(s) now");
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
                if(held.Here.Length > 0 && !(syncPeers.TryGetValue(uid, out var p) && p.Online)) HandleSync(held.Here);
                if(!(syncPeers.TryGetValue(uid, out var peer) && peer.Online && TryGetAuthorizedOwner(uid, out _))) continue;
                if(held.State.Length > 0) HandleSync(held.State);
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

    private void SayAutoOff() {
        foreach(var uid in autoPairUids)
            if(!config.SyncPairs.Any(p => p.Uid == uid)) ForgetPeer(uid);
        autoPairUids.Clear();
        autoWaiting.Clear();
        autoNearby.Clear();
        autoSeen.Clear();
        autoHandledFound = new();
        autoQueriedAt = default;
        autoSent = string.Empty;
        autoAskedAt = default;
    }

    /// <summary>(Settings, under "Connect to sync":) the toggle, and which sync plugins were found.</summary>
    private bool DrawAutoPairToggle() {
        var changed = false;
        if(ImGui.Checkbox("Auto-pair with sync plugin pairs around you", ref config.AutoPair)) { changed = true; SayAutoOff(); }
        if(ImGui.IsItemHovered())
            ImGui.SetTooltip("People around you that Lightless, Snowcloak or PlayerSync syncs you with (a pair or a syncshell)\n" +
                "are paired here too, while you're near each other - if they have this on as well.\n" +
                "Not added to your pairs list. Hand holding and leashes still ask first.");
        if(!config.AutoPair) return changed;
        var found = autoFound.Count > 0 ? $"({string.Join(", ", autoFound.Distinct())})" : "(no sync plugin found)";
        ImGui.SameLine();
        // (past the card's edge beside the toggle: under it)
        if(layoutWidth > 0 && ImGui.CalcTextSize(found).X > ToCardEdge()) ImGui.NewLine();
        ImGui.TextDisabled(found);
        return changed;
    }

    private AutoPairPref? AutoPrefFor(string ident) => ident.Length == 0 ? null : config.AutoPairPrefs.FirstOrDefault(p => p.Ident == ident);

    private void SetAutoPaused(AutoPairPref pref, bool paused) {
        if(pref.Paused == paused) return;
        pref.Paused = paused;
        if(paused) {
            foreach(var uid in autoPairUids)
                if(AutoOnly(uid) && syncPeers.TryGetValue(uid, out var peer) && peer.Ident == pref.Ident) ForgetPeer(uid);
        }
        autoAskedAt = default;
    }

    private AutoPairPref AutoPrefMake(string ident, string name) {
        var pref = AutoPrefFor(ident);
        if(pref == null) { config.AutoPairPrefs.Add(pref = new AutoPairPref { Ident = ident, HandsOk = config.DefHandsOk, LeashOk = config.DefLeashOk, CarryOk = config.DefCarryOk, KissOk = config.DefKissOk, UndressOk = config.DefUndressOk, DpsOk = config.DefDpsOk, TouchOk = config.DefTouchOk }); if(config.AutoPairPrefs.Count > 500) config.AutoPairPrefs.RemoveAt(0); }
        if(name.Length > 0) pref.Name = name;
        return pref;
    }

    /// <summary>An auto pair's own choices (their character's), if they're one - null otherwise.</summary>
    private AutoPairPref? AutoPrefForUid(string uid) =>
        AutoOnly(uid) && syncPeers.TryGetValue(uid, out var peer) ? AutoPrefFor(peer.Ident) : null;

    /// <summary>(The consent prompt's Accept Always, for an auto pair:) their choices, made if need be.</summary>
    private AutoPairPref? AutoPrefMakeForUid(string uid, string name) =>
        AutoOnly(uid) && syncPeers.TryGetValue(uid, out var peer) && peer.Ident.Length > 0 ? AutoPrefMake(peer.Ident, name) : null;

    /// <summary>Anything set for them that isn't what everyone gets (the Consent tab's defaults).</summary>
    private bool AutoPrefSet(AutoPairPref p) =>
        p.HandsOk != config.DefHandsOk || p.LeashOk != config.DefLeashOk || p.CarryOk != config.DefCarryOk || p.KissOk != config.DefKissOk ||
        p.UndressOk != config.DefUndressOk || p.DpsOk != config.DefDpsOk || p.TouchOk != config.DefTouchOk;

    /// <summary>The auto pairs' rows: who (click: target them), online / paused / offline, and whether you've set anything for them.</summary>
    private List<(string Ident, string Name, nint Address, int Status, bool Set)> AutoRows() {
        var rows = new List<(string, string, nint, int, bool)>();
        var seen = new HashSet<string>();
        foreach(var uid in autoPairUids) {
            if(!AutoOnly(uid) || !syncPeers.TryGetValue(uid, out var peer) || peer.Ident.Length == 0 || !seen.Add(peer.Ident)) continue;
            var at = byIdent.TryGetValue(peer.Ident, out var a) ? a : 0;
            var name = autoNearby.TryGetValue(peer.Ident, out var near) ? near.Name : at != 0 ? NameOf(at) : AutoPrefFor(peer.Ident)?.Name ?? "someone nearby";
            var pref = AutoPrefFor(peer.Ident);
            rows.Add((peer.Ident, name, at, 0, pref != null && AutoPrefSet(pref)));
        }
        // (paused ones - around or not - to resume; and anyone you've set anything for, gone: still there to change back)
        foreach(var pref in config.AutoPairPrefs) {
            if(seen.Contains(pref.Ident) || !(pref.Paused || AutoPrefSet(pref))) continue;
            seen.Add(pref.Ident);
            var near = autoNearby.TryGetValue(pref.Ident, out var n) ? n : (Address: (nint)0, Name: string.Empty);
            rows.Add((pref.Ident, near.Name.Length > 0 ? near.Name : pref.Name.Length > 0 ? pref.Name : "someone", near.Address, pref.Paused ? 1 : 2, AutoPrefSet(pref)));
        }
        // (online first, then paused, then offline - each by name)
        rows.Sort((x, y) => x.Item4 != y.Item4 ? x.Item4.CompareTo(y.Item4) : string.Compare(x.Item2, y.Item2, StringComparison.OrdinalIgnoreCase));
        return rows;
    }

    /// <summary>(Settings, under the pairs:) "Auto-Pairs" - the ones you've set nothing for; and "Configured Auto-Pairs" -
    /// the ones you have, online or not, each with a button that puts them back to your defaults.</summary>
    private bool DrawAutoPairs() {
        var changed = false;
        if(!config.AutoPair) return changed;
        var rows = AutoRows();
        var plain = rows.FindAll(r => !r.Set);
        var set = rows.FindAll(r => r.Set);
        if(ImGui.CollapsingHeader($"Auto-Pairs ({plain.Count(r => r.Status == 0)})###autopairs")) {
            if(plain.Count == 0) ImGui.TextDisabled("Nobody synced with you around who has auto-pair on.");
            else changed |= DrawAutoTable("##autopairs", plain, false);
        }
        if(set.Count > 0 && ImGui.CollapsingHeader($"Configured Auto-Pairs ({set.Count(r => r.Status == 0)}/{set.Count})###autoconfigured"))
            changed |= DrawAutoTable("##autoconfigured", set, true);
        return changed;
    }

    private bool DrawAutoTable(string id, List<(string Ident, string Name, nint Address, int Status, bool Set)> rows, bool resettable) {
        var changed = false;
        const int shown = 8;
        var scroll = rows.Count > shown;
        var rowHeight = ImGui.GetFrameHeight() + ImGui.GetStyle().CellPadding.Y * 2;
        var flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit | (scroll ? ImGuiTableFlags.ScrollY : ImGuiTableFlags.None);
        if(!ImGui.BeginTable(id, 3, flags, new Vector2(PairsTableWidth(400 * UiScale), scroll ? rowHeight * shown : 0))) return changed;
        // (the name: whatever's left - the buttons always in view, narrow window or not)
        var buttonsWidth = IconButtonWidth(FontAwesomeIcon.Cog) + IconButtonWidth(FontAwesomeIcon.Pause) + IconButtonWidth(FontAwesomeIcon.Trash) + ImGui.GetStyle().ItemSpacing.X * 2;
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, buttonsWidth);
        string? reset = null;
        foreach(var (ident, name, address, status, configured) in rows) {
            var paused = status == 1;
            var canReset = resettable || configured;   // (a configured one: its reset too - in a search's list as well)
            ImGui.PushID(ident);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            // their name: click - they're your target
            if(ImGui.Selectable(name, false, ImGuiSelectableFlags.None, new Vector2(0, ImGui.GetFrameHeight())) && address != 0)
                foreach(var obj in Objects) if(obj.Address == address) { Targets.Target = obj; break; }
            if(ImGui.IsItemHovered() && address != 0) ImGui.SetTooltip("Target them");
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            if(paused) ImGui.TextColored(new Vector4(1f, 0.75f, 0.35f, 1f), "Paused");
            else if(status == 2) ImGui.TextColored(new Vector4(0.6f, 0.6f, 0.6f, 1f), "Offline");
            else ImGui.TextColored(new Vector4(0.5f, 1f, 0.5f, 1f), "Online");
            ImGui.TableNextColumn();
            // (the buttons over at the right: settings, pause / resume - and, configured ones, back to your defaults)
            var buttons = IconButtonWidth(FontAwesomeIcon.Cog) + IconButtonWidth(FontAwesomeIcon.Pause) + ImGui.GetStyle().ItemSpacing.X
                          + (canReset ? IconButtonWidth(FontAwesomeIcon.Trash) + ImGui.GetStyle().ItemSpacing.X : 0f);
            var from = ImGui.GetCursorPosX();
            ImGui.SetCursorPosX(MathF.Max(from, from + ImGui.GetContentRegionAvail().X - buttons));
            if(IconButton("settings", FontAwesomeIcon.Cog)) ImGui.OpenPopup("##autosettings");
            if(ImGui.BeginPopup("##autosettings")) {
                var pref = AutoPrefMake(ident, name);
                if(ImGui.Checkbox("Hands", ref pref.HandsOk)) changed = true; ConsentTip("Hands");
                if(ImGui.Checkbox("Leash", ref pref.LeashOk)) changed = true; ConsentTip("Leash");
                if(ImGui.Checkbox("Carry", ref pref.CarryOk)) changed = true; ConsentTip("Carry");
                if(ImGui.Checkbox("Kiss", ref pref.KissOk)) changed = true; ConsentTip("Kiss");
                if(ImGui.Checkbox("Undress", ref pref.UndressOk)) changed = true; ConsentTip("Undress");
                if(ImGui.Checkbox("DPS", ref pref.DpsOk)) changed = true; ConsentTip("DPS");
                if(ImGui.Checkbox("Touch", ref pref.TouchOk)) changed = true; ConsentTip("Touch");
                ImGui.Separator();
                if(ImGui.Button("Reset to defaults##autoreset")) {
                    pref.HandsOk = config.DefHandsOk; pref.LeashOk = config.DefLeashOk; pref.CarryOk = config.DefCarryOk; pref.KissOk = config.DefKissOk;
                    pref.UndressOk = config.DefUndressOk; pref.DpsOk = config.DefDpsOk; pref.TouchOk = config.DefTouchOk;
                    changed = true;
                }
                ImGui.EndPopup();
            }
            ImGui.SameLine();
            if(IconButton("pause", paused ? FontAwesomeIcon.Play : FontAwesomeIcon.Pause)) {
                SetAutoPaused(AutoPrefMake(ident, name), !paused);
                changed = true;
            }
            if(canReset) {
                ImGui.SameLine();
                if(IconButton("reset", FontAwesomeIcon.Trash, new Vector4(1f, 0.35f, 0.35f, 1f))) ImGui.OpenPopup("##autoreset");
                if(ImGui.BeginPopup("##autoreset")) {
                    ImGui.TextUnformatted($"Put {name} back to your default consent settings?");
                    ImGui.Spacing();
                    if(ImGui.Button("Reset##yes", new Vector2(90 * UiScale, 0))) { reset = ident; ImGui.CloseCurrentPopup(); }
                    ImGui.SameLine();
                    if(ImGui.Button("Cancel##no", new Vector2(90 * UiScale, 0))) ImGui.CloseCurrentPopup();
                    ImGui.EndPopup();
                }
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
        // (back to the defaults: their own settings forgotten - and not paused any more)
        if(reset != null) {
            config.AutoPairPrefs.RemoveAll(p => p.Ident == reset);
            autoAskedAt = default;
            changed = true;
        }
        return changed;
    }
}
