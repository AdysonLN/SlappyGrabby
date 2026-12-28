using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy;

/// <summary>Your choices for one auto pair (by their character - kept for next time you meet).</summary>
[Serializable]
public sealed class AutoPairPref {
    public Settings.EmotePolicy? PairEmotes, AnimSync;
    public string Ident = string.Empty;  // their character's hash
    public string Uid = string.Empty;    // the sync code these were given to (another code on that character: asked again - CodeTrust.cs)
    public string Name = string.Empty;   // (as last seen - for the list)
    public bool Paused;                  // not auto-paired with them
    public bool HandsOk;                 // whitelisted for walking hand in hand (no asking) - like a pair's
    public bool LeashOk;                 // whitelisted to put you on their leashes (no asking) - like a pair's
    public bool KissOk;                  // whitelisted to kiss you (no asking)
    public bool CarryOk;                 // whitelisted to pick you up and carry you (no asking)
    public bool TouchOk = true;          // their grabs and slaps on you are shown (off: not - their hand holding / leash asks as ever)
    public bool? ThrowOk, FluidsOk;      // what they throw may hit you, their 18+ fluids may land on you (null: saved before these were apart from Touch - as that)
    internal bool Throws { get => ThrowOk ?? TouchOk; set => ThrowOk = value; }
    internal bool Fluids { get => FluidsOk ?? TouchOk; set => FluidsOk = value; }
    public bool UndressOk;               // they can take your clothes off (the undress key) without you being asked
    public bool DpsOk;                   // DPS with you (their /slappy pussy | butthole | mouth) without you being asked
    public bool LewdOk;                  // (carrying you, their leashes: the 18+ ways too, no asking)
    public int Own = -1;                 // which of those you set for them yourself (the rest go by the Consent tab, as it is) - -1: from before that was kept (ConsentRules.cs)
}

/// <summary>One of your characters' sync: its own secret (its own code) and its own pairs.</summary>
[Serializable]
public sealed class CharacterSync {
    public string Key = string.Empty;
    public List<SyncPair> Pairs = new();
}

/// <summary>A character's sync code as first seen - and when last.</summary>
[Serializable]
public sealed class CodePin {
    public string Uid = string.Empty;
    public DateTime Seen;
}

/// <summary>Someone you added by their sync code.</summary>
[Serializable]
public sealed class SyncPair {
    public Settings.EmotePolicy? PairEmotes, AnimSync;
    public string Uid = string.Empty;
    public string Note = string.Empty;
    public bool HandsOk;                 // whitelisted for walking hand in hand (your yes - they still give theirs)
    public bool LeashOk;                 // whitelisted to put you on their leashes (yours only - not both ways)
    public bool LewdOk;                  // (carrying you, their leashes: the 18+ ways too, no asking - ConsentRules.cs)
    public bool KissOk;                  // whitelisted to kiss you (no asking)
    public bool CarryOk;                 // whitelisted to pick you up and carry you (no asking)
    public bool TouchOk = true;          // their grabs and slaps on you are shown (off: not)
    public bool? ThrowOk, FluidsOk;      // what they throw may hit you, their 18+ fluids may land on you (null: saved before these were apart from Touch - as that)
    internal bool Throws { get => ThrowOk ?? TouchOk; set => ThrowOk = value; }
    internal bool Fluids { get => FluidsOk ?? TouchOk; set => FluidsOk = value; }
    public bool UndressOk;               // they can take your clothes off (the undress key) without you being asked
    public bool DpsOk;                   // DPS with you (their /slappy pussy | butthole | mouth) without you being asked
    public bool Paused;                  // paused: not paired for now (the server isn't told about them) - kept in the list
}

/// <summary>Validates, cleans, and formats sync codes and computes local character content IDs and ident hashes.</summary>
internal static class SyncCodes {
    /// <summary>The character logged in (its content id - the same across renames / world visits); 0: none.</summary>
    internal static unsafe ulong LocalCharacterId() {
        if(Objects.LocalPlayer == null) return 0;
        var state = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        return state != null && state->IsLoaded ? state->ContentId : 0;
    }

    internal static JsonSerializerOptions SyncFileJson { get; } = new() { IncludeFields = true };

    internal static bool ValidSyncUid(string uid) {
        if(uid.Length != 10) return false;
        foreach(var c in uid)
            if(c is 'I' or 'O' || c is not (>= 'A' and <= 'Z' or >= '2' and <= '9')) return false;
        return true;
    }

    // (text from the server / pairs: at most this long - an ident, a code, a key; nothing longer is ever sent)
    internal static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: <= 200 } text ? text : string.Empty;

    internal static string CharacterIdent(string name, uint homeWorld) {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"slappygrabby-char:{name}@{homeWorld}"));
        return Convert.ToHexString(hash, 0, 12);
    }

    internal static string FormatUid(string uid) => uid.Length == 10 ? uid[..5] + "-" + uid[5..] : uid;

    internal static string CleanUid(string text) {
        var clean = new string(text.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        return ValidSyncUid(clean) ? clean : string.Empty;
    }
}

/// <summary>Online presence, character ident, zone, and Plappy readiness reported by the sync server for one peer.</summary>
internal sealed class PeerInfo {
    public bool Online;
    public string Ident = string.Empty, Zone = string.Empty;
    public bool AnimReady;   // (a plugin like Plappy runs there - kept here: a remote is dropped with each new body, and their next state may be 30 s off - AnimSync.cs)
}

/// <summary>Relationship level granting sync access to a peer: none, direct pair, or nearby auto-pair.</summary>
internal enum PairAccess { None, Direct, Auto }

internal sealed partial class PairRoster(Settings config, AutoPairs autoPairs, Pairs pairs) {
    private string syncUid = string.Empty;                       // ours, from the server
    private readonly Dictionary<string, PeerInfo> syncPeers = new();

    internal string Uid => syncUid;
    internal IReadOnlyDictionary<string, PeerInfo> Peers => syncPeers;
    internal Dictionary<string, PeerInfo>.KeyCollection Codes => syncPeers.Keys;
    public Dictionary<string, PeerInfo>.Enumerator GetEnumerator() => syncPeers.GetEnumerator();

    internal void SetUid(string uid) => syncUid = uid;
    internal void ClearPeers() => syncPeers.Clear();
    internal void Forget(string uid) => syncPeers.Remove(uid);

    internal PeerInfo Peer(string uid) {
        if(!syncPeers.TryGetValue(uid, out var peer)) syncPeers[uid] = peer = new PeerInfo();
        return peer;
    }

    internal PairAccess AccessOf(string uid) {
        if(!config.Enabled || !config.SyncEnabled || syncUid.Length == 0 || uid == syncUid || !ValidSyncUid(uid)) return PairAccess.None;
        var direct = false;
        foreach(var pair in config.SyncPairs) {
            if(pair.Uid != uid) continue;
            if(pair.Paused) return PairAccess.None;
            direct = true;
        }
        if(direct) return PairAccess.Direct;
        return config.AutoPair && autoPairUids.Contains(uid) ? PairAccess.Auto : PairAccess.None;
    }

    internal bool OwnerOf(string uid, out nint owner) {
        owner = 0;
        var access = AccessOf(uid);
        if(access == PairAccess.None || !syncPeers.TryGetValue(uid, out var peer) || !peer.Online ||
           peer.Ident.Length == 0 || !pairs.ByIdent.TryGetValue(peer.Ident, out var actor) || actor == 0) return false;
        if(access == PairAccess.Auto && !autoPairs.IsLocalAutoPair(peer.Ident, actor)) return false;
        owner = actor;
        return true;
    }

    /// <summary>A paired player (sync) - they follow you for real.</summary>
    internal bool IsPair(nint actor) {
        actor = pairs.RealOf(actor);
        foreach(var (uid, peer) in syncPeers)
            if(pairs.ByIdent.TryGetValue(peer.Ident, out var here) && here == actor && OwnerOf(uid, out _)) return true;
        return false;
    }

    /// <summary>The sync code of the pair playing this character (by its hash), if sync has them here with you -
    /// else why not, in words for the chat.</summary>
    internal string? UidHere(string ident, out string why) {
        why = string.Empty;
        if(!config.SyncEnabled || syncUid.Length == 0) { why = "you aren't connected to sync (the settings' Sync section)."; return null; }
        var online = 0;
        foreach(var (uid, peer) in syncPeers) {
            if(!OwnerOf(uid, out _)) continue;
            online++;
            if(peer.Ident == ident) return uid;
        }
        why = online == 0
            ? "none of your pairs is online with you here. Both of you need the other's code added (or auto-pair on both sides), sync connected, and to be in the same place."
            : "sync has pairs of yours here, but not on this character. They may not have added your code, be paused, or have only just arrived - give it a few seconds.";
        return null;
    }
}

internal sealed partial class PairList(SettingsStore store, PairRoster roster, Action Save, Action clearSounds) {
    private Settings config => store.Mine;
    private ulong syncFileFor;
    private string SyncFileOf(ulong character) => System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "sync", character.ToString() + ".json");

    private DateTime syncFileBusyAt;
    private ulong syncFileBusySaid;

    internal bool LoadSyncFile(ulong character, ref string problem) {
        if(character == syncFileFor) return true;
        // (its own file first: written only by the game this character's logged in on - with the game open twice,
        // the other one saving the shared settings can't take this one's code away)
        // (there, but not to be read right now - a backup, a virus scanner has it: tried again in a second. Not gone on
        // without it: an older or a new code would be written over it)
        if((DateTime.UtcNow - syncFileBusyAt).TotalSeconds < 1) return false;
        var own = ReadSyncFile(character, out var busy);
        if(busy) {
            problem = "Can't read this character's sync file right now - retrying.";
            syncFileBusyAt = DateTime.UtcNow;
            return false;
        }
        if(own is { Key.Length: > 0 }) { config.SyncKey = own.Key; config.SyncPairs = own.Pairs ?? new List<SyncPair>(); }
        syncFileFor = character;
        store.SyncFileRead();
        return true;
    }

    internal string SyncKeyForConnection() {
        if(string.IsNullOrEmpty(config.SyncKey)) {
            config.SyncKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            Save();
            store.Flush();   // (at once: the server knows you by it from here on)
        }
        return config.SyncKey;
    }

    /// <summary>This character's own file (null: none, or damaged). <paramref name="busy"/>: it's there, but couldn't be
    /// opened now.</summary>
    private CharacterSync? ReadSyncFile(ulong character, out bool busy) {
        busy = false;
        var path = SyncFileOf(character);
        try {
            if(!System.IO.File.Exists(path)) return null;
            return JsonSerializer.Deserialize<CharacterSync>(System.IO.File.ReadAllText(path), SyncFileJson);
        } catch(Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException) {
            busy = true;
            if(syncFileBusySaid != character) { syncFileBusySaid = character; Log.Warning($"[sync] this character's sync file can't be read right now - tried again till it can: {ex}"); }
            return null;
        } catch(Exception ex) {
            // (damaged: it won't get better - put aside, the shared settings' code and pairs used)
            Log.Warning($"[sync] this character's sync file is damaged - kept as .bad: {ex}");
            try { System.IO.File.Copy(path, path + ".bad", true); } catch(Exception) { }
            return null;
        }
    }

    /// <summary>(With every save) this character's code and pairs, for its own file. Null: nobody's to write.</summary>
    internal (string Path, string Text)? SyncFileNow() {
        if(syncFileFor == 0 || syncFileFor != config.SyncOwner || config.SyncKey.Length == 0) return null;
        return (SyncFileOf(syncFileFor), JsonSerializer.Serialize(new CharacterSync { Key = config.SyncKey, Pairs = config.SyncPairs }, SyncFileJson));
    }

    /// <summary>The sync code and pairs of this character in config.SyncKey / SyncPairs (the last one's put away) -
    /// true if they changed. The first character you log in with keeps the code from before codes were per character.</summary>
    internal bool SwitchSyncCharacter(ulong character) {
        if(config.SyncOwner == character) return false;
        clearSounds();
        if(config.SyncOwner == 0) {
            config.SyncOwner = character;
            Save();
            Log.Trace("sync", "this character keeps the sync code from before (codes are per character now)");
            return false;
        }
        store.Flush();   // (the last one's own file: written while they're still the owner)
        config.CharacterSyncs[config.SyncOwner.ToString()] = new CharacterSync { Key = config.SyncKey, Pairs = config.SyncPairs };
        var mine = config.CharacterSyncs.TryGetValue(character.ToString(), out var kept) ? kept : new CharacterSync();
        config.CharacterSyncs.Remove(character.ToString());
        config.SyncKey = mine.Key;
        config.SyncPairs = mine.Pairs ?? new List<SyncPair>();
        config.SyncOwner = character;
        Save();
        Log.Event("sync", $"another character - its own sync code ({config.SyncPairs.Count} pairs)");
        return true;
    }

    internal SyncPair RegisterDirectPair(string uid) {
        // (starting from your defaults: the cog's Consent tab)
        var pair = new SyncPair {
            Uid = uid, HandsOk = config.DefHandsOk, LeashOk = config.DefLeashOk, CarryOk = config.DefCarryOk, KissOk = config.DefKissOk,
            UndressOk = config.DefUndressOk, DpsOk = config.DefDpsOk, TouchOk = config.DefTouchOk, Throws = config.DefThrows, Fluids = config.DefFluids,
        };
        config.SyncPairs.Add(pair);
        return pair;
    }

    internal static bool SetPairNote(SyncPair pair, string note) {
        if(pair.Note == note) return false;
        pair.Note = note;
        return true;
    }

    internal void PromoteAudio(PairSounds pairSounds, string uid, string ident) {
        pairSounds.Promote(uid, ident);
        Save();
    }

    internal void Remove(SyncPair pair) => config.SyncPairs.Remove(pair);
    internal void SetPaused(SyncPair pair, bool paused) => pair.Paused = paused;
    internal void SetPaused(AutoPairPref pref, bool paused) => pref.Paused = paused;
    internal void ForgetAuto(string ident) => config.AutoPairPrefs.RemoveAll(p => p.Ident == ident);

    /// <summary>What you've set for someone: a pair's own ticks - an auto pair's - and for anyone you've set nothing for
    /// yet, your default (the cog's Consent tab).</summary>
    internal bool Chosen(string uid, Func<SyncPair, bool> pair, Func<AutoPairPref, bool> auto, bool unset) {
        foreach(var p in config.SyncPairs) if(p.Uid == uid) return pair(p);
        return AutoPrefForUid(uid) is { } known ? auto(known) : unset;
    }
}

internal sealed partial class KnownCodes {
    /// <summary>A pair says they're this character: taken if it's the code first seen on them, or one you said is theirs
    /// now - else not (someone else claiming to be them), said once.</summary>
    internal string PinnedIdent(string uid, string ident) {
        if(ident.Length == 0 || uid.Length == 0) return ident;
        // (nobody else is your own character: a pair saying so isn't taken - their hands would be drawn as yours)
        if(ident == Presence.MyIdent()) {
            if(pinSaid.Add(uid + ident)) Log.Warning($"[sync] {APair(uid)} says they're your own character - not taken");
            return string.Empty;
        }
        var now = DateTime.UtcNow;
        if(mainConfig.CodePins.TryGetValue(ident, out var pin) && pin.Uid != uid && (now - pin.Seen).TotalDays < PinDays) {
            // (two codes on the one character at once: one of them's pretending, and the known one stays. The known one
            // quiet - reinstalled, another PC: it's them, with what's allowed to anybody - CodeTrust.cs)
            var active = KnownCodeActive(ident, pin.Uid);
            if(!active && !TakesOver(uid, ident, pin.Uid)) return string.Empty;
            if(active && pinSaid.Add(uid + ident)) {
                Log.Warning($"[sync] {APair(uid)} says they're a character first seen with another code ({pin.Uid}) - not taken");
                Say("[Slappy & Grabby] Someone claimed to be a character that has a different sync code - ignored.");
            }
            if(active) return string.Empty;
        }
        // (only one around you, or known as theirs: made-up ones don't fill this)
        if(pairs.ByIdent.ContainsKey(ident) || pin?.Uid == uid) {
            if(pinActive.Count > 3000) pinActive.Clear();
            pinActive[ident] = (uid, now);
        }
        PinHere(uid, ident);
        return ident;
    }

    /// <summary>A character written down as this code's: only one really around you - a made-up one never is - and only so
    /// many new ones a code (else one pair could fill the list, and push the real ones out).</summary>
    private void PinHere(string uid, string ident) {
        if(ident.Length == 0 || !pairs.ByIdent.ContainsKey(ident)) return;
        var now = DateTime.UtcNow;
        var known = mainConfig.CodePins.TryGetValue(ident, out var pin) && pin.Uid == uid;
        if(known && (now - pin!.Seen).TotalDays <= 1) return;
        if(!known) {
            var made = pinsMade.GetValueOrDefault(uid);
            if(made >= PinsMost) return;
            pinsMade[uid] = made + 1;
        }
        mainConfig.CodePins[ident] = new CodePin { Uid = uid, Seen = now };
        if(mainConfig.CodePins.Count > 3000)
            foreach(var old in mainConfig.CodePins.OrderBy(p => p.Value.Seen).Take(500).Select(p => p.Key).ToList()) mainConfig.CodePins.Remove(old);
        codesNew = true;   // (written within a minute, and on unloading: KnownCodes.cs)
    }

    private const int PinsMost = 20;   // (new characters one code can be written down for, till the plugin's loaded again)
    private readonly Dictionary<string, int> pinsMade = new();
    internal const double PinDays = 90;   // (a character not seen this long: their code may be claimed afresh)
    private readonly HashSet<string> pinSaid = new();
    private const double PinQuietSeconds = 120;   // (the code a character's pinned to, last heard this long ago: another may take it over)
    private readonly Dictionary<string, (string Uid, DateTime At)> pinActive = new();   // (who last spoke as each character, and when - this session)
}

/// <summary>
/// Sync: a connection to the relay server. Players who add each other's sync code are paired; the server tells each
/// one when the other is connected and where (only to pairs), and passes on what each one's hands hold (RemoteHands.cs).
/// </summary>
internal sealed partial class ServerLink(Settings config, PairRoster roster, AutoPairs autoPairs, KnownCodes knownCodes, PairList pairList,
    PairSounds pairSounds, Consents consents, Pairs pairs, RemoteStates remoteStates, StateIn stateIn, StateOut stateOut, SyncEndpoint? initialEndpoint,
    RemoteHands remoteHands, PairEmotes pairEmotes, Holds holds) {
    private volatile SyncEndpoint? syncEndpoint = initialEndpoint;
    internal string SyncStatus => syncEndpoint == null ? "Invalid sync server" : sync?.Status ?? "Waiting for your character";

    private SyncClient? sync;
    private string syncProblem = string.Empty;
    private string lastHere = string.Empty;
    private DateTime hereAt, hereSentAt;
    // (another number with each connection, in your state: a pair back within moments - reloaded, updated - was never gone
    // on your screen, but has nothing of yours any more. Theirs a new one: yours sent again, not up to 30 s later)
    private int syncSession = NewSyncSession();
    private readonly Dictionary<string, int> pairSessions = new();   // (0: an older version, which has none)
    private bool hereAgain;

    internal bool Active => sync != null;
    internal string? Status => sync?.Status;
    internal SyncEndpoint? Endpoint => syncEndpoint;
    internal string Problem => syncProblem;
    internal int Session => syncSession;
    internal bool Replaying => autoReplaying || directReplaying;
    internal bool SaidHere => lastHere.Length > 0;
    internal void Send(string json) => sync?.Send(json);
    /// <summary>The server passes quick little messages on, besides everybody's state (version 2 of it: a race with more than six of you).</summary>
    internal bool Quicker => sync?.Quicker == true;
    /// <summary>One of those, from a pair: their code, and what it says.</summary>
    internal event Action<string, string>? Quick;
    /// <summary>A pair's gone from one area to another: their character.</summary>
    internal event Action<string>? Moved;

    private DateTime identsAt;

    /// <summary>Every frame (UI thread): connect / disconnect as the setting says, handle what the server sent.</summary>
    internal void UpdateSync() {
        if(ConnectSync() is not { } client) return;
        var pending = Math.Min(200, client.Pending);
        if(pending > 0 || pairs.ByCode.Count > 0 || (DateTime.UtcNow - identsAt).TotalSeconds > 0.25) {
            identsAt = DateTime.UtcNow;
            pairs.RefreshIdents();
        }
        ReadInbox(client, pending);
        UpdateAutoPairs();
        RetryAutoHeld();
        RetryDirectHeld();
        remoteHands.Update();
        if(SendState(holds.ActingNow.Hands) && config.Enabled) pairEmotes.TraceDuoSent();
        SendHere(client);
    }

    /// <summary>Your state, if there's something new in it or its time has come.</summary>
    /// <returns>It went out.</returns>
    private bool SendState(HandSlots hands) => Active && roster.Uid.Length > 0 && stateOut.Send((hands[0], hands[1], hands[0]?.Releasing, hands[1]?.Releasing));

    private SyncClient? ConnectSync() {
        // (the code is the character's: none logged in - not connected; another one - their own code and pairs)
        var character = config.SyncEnabled ? LocalCharacterId() : 0;
        if(character == 0) { if(sync != null) StopSync(); return null; }
        if(pairList.SwitchSyncCharacter(character) && sync != null) StopSync();
        var before = config.SyncKey;
        if(!pairList.LoadSyncFile(character, ref syncProblem)) return null;
        if(sync != null && config.SyncKey != before) StopSync();
        if(sync != null) return sync;
        var endpoint = syncEndpoint;
        if(endpoint == null) return null;
        var key = pairList.SyncKeyForConnection();
        sync = new SyncClient();
        sync.Start(endpoint, key);
        return sync;
    }

    private void ReadInbox(SyncClient client, int pending) {
        // (a pile of them, after a loading screen or with a crowd of pairs: over a few frames, not all in this one)
        var takingFrom = System.Diagnostics.Stopwatch.GetTimestamp();
        while(pending-- > 0 && (client.Pending > 400 || System.Diagnostics.Stopwatch.GetElapsedTime(takingFrom).TotalMilliseconds < 1.5) && client.Next() is { } message) TakeSync(message);
    }

    private void SendHere(SyncClient client) {
        // where we are: now and then, and whenever it changes
        // (and again every 30 s unchanged: the server takes zone / character changes only so often - one it didn't take
        // goes in then. Not while loading: you're still who / where you were)
        if(roster.Uid.Length > 0 && Objects.LocalPlayer != null && (DateTime.UtcNow - hereAt).TotalSeconds > 1) {
            hereAt = DateTime.UtcNow;
            var here = HereMessage();
            // (several back at once: one for them all)
            if(here != lastHere || (DateTime.UtcNow - hereSentAt).TotalSeconds > (hereAgain ? 2 : 30)) {
                hereAgain = false;
                var moved = here != lastHere;
                if(moved) Log.Trace("sync", $"you are here: {here}");
                lastHere = here;
                hereSentAt = DateTime.UtcNow;
                client.Send(here);
                // (somewhere new: the server forgets what you'd sent for the old place - sent again, after this, so the
                // pairs here have it without waiting for something of yours to change)
                // (and with the 30 s repeat too: a zone change the server didn't take then takes now - and needs it again)
                stateOut.Again();
            }
        }
    }

    internal void SetSyncEnabled(bool enabled) {
        config.SyncEnabled = enabled;
        if(!enabled) StopSync();
    }

    internal void SetSyncServer(string server, SyncEndpoint endpoint) {
        StopSync();
        config.SyncServer = server;
        syncEndpoint = endpoint;
        syncProblem = string.Empty;
    }

    internal void StopSync() {
        sync?.Dispose();
        sync = null;
        ResetSyncSession();
    }

    private void ResetSyncSession() {
        roster.SetUid(string.Empty);
        lastHere = string.Empty;
        stateOut.Anew();
        syncSession = NewSyncSession();
        roster.ClearPeers();
        directWaiting.Clear();
        remoteStates.DropAll();
        SayAutoOff();
    }

    internal static int NewSyncSession() => Random.Shared.Next(1, int.MaxValue);

    /// <summary>A pair's state, and the connection it's from: a new one has nothing of yours yet. (Someone new to you gets
    /// it anyway if they're an auto pair - ReceiveAutoPairs.)</summary>
    private bool NotePairSession(string uid, int session) {
        var known = pairSessions.TryGetValue(uid, out var last);
        if(known ? last != session : roster.AccessOf(uid) == PairAccess.Direct) hereAgain = true;
        if(!known && pairSessions.Count >= 500) pairSessions.Clear();
        pairSessions[uid] = session;
        return known && last != session;
    }

    private void ForgetPeer(string uid) {
        roster.Forget(uid);
        directWaiting.Remove(uid);
        remoteStates.Drop(uid);
    }

    // A direct pair's state that came while their character wasn't here yet (still loading in, out of sight): the newest
    // one held, and taken once they are. It was dropped - what they'd set (their looks, their liquids, how they jiggle)
    // showed only with their next one, up to 30 s on, and the first thing they did in between (a climax) was taken as how
    // it already was. (An auto pair's are held the same way: AutoPair.cs)
    private readonly Dictionary<string, (string State, DateTime At)> directWaiting = new(StringComparer.Ordinal);
    private bool directReplaying;
    private DateTime directWaitTriedAt;
    private const double DirectWaitSeconds = 45;   // (theirs comes again every 30 s anyway: a newer one by then)

    private void DirectHold(string uid, string text) {
        if(directReplaying || roster.AccessOf(uid) != PairAccess.Direct) return;
        if(!directWaiting.ContainsKey(uid) && directWaiting.Count >= 32) directWaiting.Remove(directWaiting.MinBy(w => w.Value.At).Key);
        directWaiting[uid] = (text, DateTime.UtcNow);
    }

    private void RetryDirectHeld() {
        if(directWaiting.Count == 0 || (DateTime.UtcNow - directWaitTriedAt).TotalSeconds < 0.25) return;
        directWaitTriedAt = DateTime.UtcNow;
        foreach(var (uid, held) in directWaiting.ToArray()) {
            if((DateTime.UtcNow - held.At).TotalSeconds > DirectWaitSeconds || roster.AccessOf(uid) != PairAccess.Direct) { directWaiting.Remove(uid); continue; }
            if(!roster.OwnerOf(uid, out _)) continue;
            directWaiting.Remove(uid);
            directReplaying = true;
            try { TakeSync(held.State); } finally { directReplaying = false; }
        }
    }

    /// <summary>A message taken - one that can't be read: only that one left out, not the rest of what sync does.</summary>
    internal void TakeSync(string text) {
        try { HandleSync(text); }
        catch(Exception ex) when(ex is InvalidOperationException or FormatException or ArgumentException or OverflowException or KeyNotFoundException) {
            stateIn.Skipped(string.Empty, ex);
        }
    }

    private void HandleSync(string text) {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); } catch(JsonException) { return; }
        using(doc) {
            var root = doc.RootElement;
            if(root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("t", out var t) || t.ValueKind != JsonValueKind.String) return;
            switch(t.GetString()) {
                case "_closed":
                    Log.Event("sync", "disconnected");
                    ResetSyncSession();
                    break;
                case "welcome": ReceiveWelcome(root); break;
                case "pairs": ReceivePairs(root); break;
                case "here": ReceiveHere(root, text); break;
                case "gone": ReceiveGone(root); break;
                case "state": TakePairState(root, text); break;
                case "autopairs": ReceiveAutoPairs(root); break;
                case "quick": ReceiveQuick(root); break;
                case "error":
                    syncProblem = Str(root, "msg");
                    Log.Warning($"[sync] server says: {syncProblem}");
                    break;
            }
        }
    }

    private void ReceiveWelcome(JsonElement root) {
        ResetSyncSession();
        var localUid = Str(root, "uid");
        if(!ValidSyncUid(localUid)) return;
        roster.SetUid(localUid);
        var quicker = root.TryGetProperty("v", out var talks) && talks.ValueKind == JsonValueKind.Number && talks.TryGetInt32(out var version) && version >= 2;
        Log.Event("sync", $"connected as {new Someone(roster.Uid, "you")}");
        syncProblem = string.Empty;
        sync?.Connected(quicker);
        SendPairs();
    }

    private void ReceiveQuick(JsonElement root) {
        var uid = Str(root, "from");
        if(roster.OwnerOf(uid, out _) && root.TryGetProperty("d", out var what) && what.ValueKind == JsonValueKind.String && what.GetString() is { Length: > 0 and < 1000 } said) Quick?.Invoke(uid, said);
    }

    private void ReceivePairs(JsonElement root) {
        if(!root.TryGetProperty("pairs", out var pairs) || pairs.ValueKind != JsonValueKind.Array) return;
        foreach(var pair in pairs.EnumerateArray()) {
            if(pair.ValueKind != JsonValueKind.Object) continue;
            var uid = Str(pair, "uid");
            if(roster.AccessOf(uid) != PairAccess.Direct) continue;
            var online = pair.TryGetProperty("online", out var on) && on.ValueKind == JsonValueKind.True;
            if(online) roster.Peer(uid).Online = true;
            else ForgetPeer(uid);
            Log.Event("sync", $"{APair(uid)}: {(online ? "online" : "offline")}");
        }
    }

    private void ReceiveHere(JsonElement root, string text) {
        var uid = Str(root, "from");
        var access = roster.AccessOf(uid);
        if(access == PairAccess.None) return;
        var ident = Str(root, "ident");
        var zone = Str(root, "zone");
        var valid = ident.Length == 24 && ident.All(char.IsAsciiHexDigitUpper);
        if(!valid || (access == PairAccess.Auto && (!pairs.ByIdent.TryGetValue(ident, out var actor) || !autoPairs.IsLocalAutoPair(ident, actor))) ||
           knownCodes.PinnedIdent(uid, ident).Length == 0) {
            ForgetPeer(uid);
            if(valid) AutoHold(uid, text, false);
            return;
        }
        var peer = roster.Peer(uid);
        // (an auto pair just come in: where you are sent again, so theirs has you too - had yours come too early)
        if(!peer.Online && access == PairAccess.Auto) hereAt = hereSentAt = DateTime.MinValue;
        if(ident != peer.Ident || zone != peer.Zone) {
            if(ident == peer.Ident && zone.Length > 0 && peer.Zone.Length > 0) Moved?.Invoke(ident);
            remoteStates.Drop(uid);
            directWaiting.Remove(uid);   // (what they had where they were: theirs from here comes after this)
            Log.Trace("sync", $"{APair(uid)} is here: zone {zone}, character {(pairs.ByIdent.ContainsKey(ident) ? "around you" : "not around you")}");
        }
        peer.Online = true;
        if(peer.Ident != ident) peer.AnimReady = false;
        if(access == PairAccess.Direct && peer.Ident != ident && pairSounds.Override(ident).HasValue) {
            pairList.PromoteAudio(pairSounds, uid, ident);
        }
        peer.Ident = ident;
        peer.Zone = zone;
    }

    private void ReceiveGone(JsonElement root) {
        var uid = Str(root, "from");
        if(roster.Peers.ContainsKey(uid)) Log.Event("sync", $"{APair(uid)} went offline");
        roster.RemoveAuto(uid);
        autoPairSaid.Remove(uid);
        autoWaiting.Remove(uid);   // (if they come back, wait for their new character and state)
        ForgetPeer(uid);
    }

    private void TakePairState(JsonElement root, string text) {
        var uid = Str(root, "from");
        if(!roster.OwnerOf(uid, out var owner)) {
            remoteStates.Drop(uid);
            AutoHold(uid, text, true);
            DirectHold(uid, text);
            return;
        }
        directWaiting.Remove(uid);   // (this one's newer than any held)
        autoWaiting.Remove(uid);
        // (they told you who they are before you saw them: gone by only now that you do - written down as theirs,
        // or turned away if it's someone else's. Asked again now and then, not with every one of theirs)
        if(roster.Peers.TryGetValue(uid, out var from) && !knownCodes.KnownCodeActive(from.Ident, uid, 30) &&
           knownCodes.PinnedIdent(uid, from.Ident).Length == 0) { ForgetPeer(uid); return; }
        try { ReceiveState(uid, owner, root); }
        catch(Exception ex) when(ex is InvalidOperationException or FormatException or ArgumentException or OverflowException or KeyNotFoundException) {
            stateIn.Skipped(uid, ex);
        }
    }

    private void ReceiveState(string uid, nint owner, JsonElement root) {
        if(uid.Length == 0 || !root.TryGetProperty("d", out var d) || d.ValueKind != JsonValueKind.Object) return;
        if(!d.TryGetProperty("h", out var list) || list.ValueKind != JsonValueKind.Array) return;
        if(NotePairSession(uid, Int(d, "ses", 0))) remoteStates.Restarted(uid);
        remoteStates.Take(uid, owner, d);
    }

    private void SendPairs() {
        if(sync == null || roster.Uid.Length == 0) return;
        var uids = string.Join(",", config.SyncPairs.Where(p => !p.Paused).Select(p => "\"" + p.Uid + "\""));
        sync.Send("{\"t\":\"pairs\",\"uids\":[" + uids + "]}");
    }

    /// <summary>Who we are (a hash of the character, so pairs can find us among the players around them) and where.</summary>
    private string HereMessage() {
        var me = Objects.LocalPlayer;
        var ident = me == null ? string.Empty : CharacterIdent(me.Name.TextValue, me.HomeWorld.RowId);
        var zone = me == null ? string.Empty : $"{me.CurrentWorld.RowId}:{Client.TerritoryType}";
        return "{\"t\":\"here\",\"ident\":\"" + ident + "\",\"zone\":\"" + zone + "\"}";
    }

    internal string AddDirectPair(string uid) {
        if(uid.Length == 0) return "Invalid sync code (must be 10 letters/digits).";
        if(uid == roster.Uid) return "That's your own code.";
        if(config.SyncPairs.Any(p => p.Uid == uid)) return "Already added.";
        if(config.SyncPairs.Count >= 200) return "Maximum number of pairs reached (200).";
        foreach(var (ident, pin) in config.CodePins)
            if(pin.Uid == uid && (DateTime.UtcNow - pin.Seen).TotalDays < KnownCodes.PinDays) pairSounds.Promote(uid, ident);
        if(roster.RemoveAuto(uid)) ForgetPeer(uid);
        var pair = pairList.RegisterDirectPair(uid);
        Log.Act("pairs", $"{APair(uid)} added");
        consents.TakeAutoChoices(pair);   // (what you'd set for them as an auto pair)
        SendPairs();
        return string.Empty;
    }

    internal void SetDirectPaused(SyncPair pair, bool paused) {
        if(pair.Paused == paused) return;
        pairList.SetPaused(pair, paused);
        Log.Act("pairs", $"{APair(pair.Uid)} {(paused ? "paused" : "resumed")}");
        consents.ForgetOnce(pair.Uid);
        if(paused) {
            roster.RemoveAuto(pair.Uid);
            remoteStates.Drop(pair.Uid);
            consents.ForgetOnce(pair.Uid);   // (nothing you'd said yes to once outlasts that)
            if(roster.Peers.TryGetValue(pair.Uid, out var peer)) peer.Online = false;
        } else ForgetPeer(pair.Uid);   // resume needs a fresh presence
        SendPairs();
    }

    internal void RemoveDirectPair(SyncPair pair) {
        pairSounds.SetOverride(pair.Uid, null);
        pairSounds.Stop(pair.Uid);
        consents.LeaveRefusals(pair);
        pairList.Remove(pair);
        Log.Act("pairs", $"{APair(pair.Uid)} removed");
        roster.RemoveAuto(pair.Uid);
        ForgetPeer(pair.Uid);
        consents.ForgetOnce(pair.Uid);
        // (an auto pair all along: one again - the server only says so when that changes)
        if(config.AutoPair && autoPairSaid.Contains(pair.Uid)) { roster.RestoreAuto(pair.Uid); hereAt = hereSentAt = DateTime.MinValue; }
        SendPairs();
    }
}

// ------------------------------------------------------------------ the connection (its own thread)

/// <summary>Maintains the background WebSocket connection, reconnect backoff, and message queues for the sync server.</summary>
internal sealed class SyncClient : IDisposable {
    private volatile string status = "Connecting...";
    private readonly ConcurrentQueue<string> inbox = new();
    private readonly ConcurrentQueue<string> outbox = new();
    private readonly SemaphoreSlim wake = new(0);
    private readonly CancellationTokenSource cancel = new();

    private Task running = Task.CompletedTask;
    private bool over;

    internal string Status => status;
    /// <summary>It passes quick little messages on.</summary>
    internal bool Quicker { get; private set; }
    internal void Connected(bool quicker) => (status, Quicker) = ("Connected", quicker);
    internal int Pending => inbox.Count;
    internal string? Next() => inbox.TryDequeue(out var text) ? text : null;

    public void Start(SyncEndpoint endpoint, string key) => running = Background.Run("sync", _ => Loop(endpoint, key, cancel.Token));   // (ends with StopSync, unloading too: the pairs see you gone)

    public void Send(string json) {
        if(over || outbox.Count > 256) return;
        outbox.Enqueue(json);
        wake.Release();
    }

    /// <summary>(The game's thread, as Start and Send.) What it runs on is let go of once it has said goodbye.</summary>
    public void Dispose() {
        if(over) return;
        over = true;
        cancel.Cancel();
        status = "Off";
        running.ContinueWith(_ => { cancel.Dispose(); wake.Dispose(); }, TaskScheduler.Default);
    }

    private async Task Loop(SyncEndpoint endpoint, string key, CancellationToken token) {
        using var transport = new System.Net.Http.HttpMessageInvoker(SyncEndpoint.CreateHandler());
        var wait = 2.0;
        while(!token.IsCancellationRequested) {
            using(var socket = new ClientWebSocket())
            using(var connection = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                try {
                    status = "Connecting...";
                    using(var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        timeout.CancelAfter(TimeSpan.FromSeconds(15));
                        await socket.ConnectAsync(endpoint.Socket, transport, timeout.Token);
                    }
                    var connectedAt = DateTime.UtcNow;
                    while(outbox.TryDequeue(out _)) { }          // anything queued while away is stale
                    status = "Signing in...";
                    await SendText(socket, "{\"t\":\"hello\",\"v\":1,\"key\":\"" + key + "\"}", token);
                    var receiving = Receive(socket, connection.Token);
                    var sending = SendQueued(socket, connection.Token);
                    // (dropped without a goodbye - Wi-Fi, sleep, Cloudflare: the error read and noted quietly, not left
                    // for the finalizer to shout about; we're back in a few seconds either way)
                    _ = receiving.ContinueWith(job => Log.Debug($"Sync connection dropped: {job.Exception?.GetBaseException().Message}"), TaskContinuationOptions.OnlyOnFaulted);
                    _ = sending.ContinueWith(job => Log.Debug($"Sync send stopped: {job.Exception?.GetBaseException().Message}"), TaskContinuationOptions.OnlyOnFaulted);
                    await Task.WhenAny(receiving, sending);
                    connection.Cancel();
                    // (it held a while: back quickly; closed on us straight away - refused, say: slower each time)
                    if((DateTime.UtcNow - connectedAt).TotalSeconds > 30) wait = 2;
                    try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
                } catch(OperationCanceledException) when(token.IsCancellationRequested) {
                    break;
                } catch(Exception ex) {
                    Log.Debug($"Sync connection: {ex}");
                }
            }
            inbox.Enqueue("{\"t\":\"_closed\"}");
            if(token.IsCancellationRequested) break;
            var seconds = wait + Random.Shared.NextDouble() * wait;     // spread out, so everyone doesn't come back at once
            status = $"Disconnected - retrying in {seconds:0} s";
            try { await Task.Delay(TimeSpan.FromSeconds(seconds), token); } catch(OperationCanceledException) { break; }
            wait = Math.Min(wait * 2, 60);
        }
    }

    private async Task Receive(ClientWebSocket socket, CancellationToken token) {
        var messages = new SyncMessages(socket);
        while(socket.State == WebSocketState.Open && !token.IsCancellationRequested) {
            if(await messages.Next(token) is not { } message) return;
            if(message.Length == 0) Log.Debug("Sync: a message left out (too long, or no text)");
            else if(inbox.Count < 1000) inbox.Enqueue(message);
        }
    }

    private async Task SendQueued(ClientWebSocket socket, CancellationToken token) {
        while(socket.State == WebSocketState.Open && !token.IsCancellationRequested) {
            await wake.WaitAsync(token);
            while(outbox.TryDequeue(out var message)) await SendText(socket, message, token);
        }
    }

    private static Task SendText(ClientWebSocket socket, string text, CancellationToken token) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, token);
}
