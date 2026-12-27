using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Dalamud.Plugin.Ipc;

namespace GrabbySlappy;

/// <summary>What a plugin of someone's tells others: to whom (sync codes), about which animation.</summary>
internal sealed record AnimTold(string[] To, int Token, string Title, string Data);

/// <summary>A pair's side of it, as their state has it.</summary>
internal sealed class AnimSide {
    public AnimTold? Told;
    public long Sent, Came;             // (their clock as it was sent, yours as it came)
    public (string To, int Token)[] No = Array.Empty<(string To, int Token)>();
    public int? RefusedToken;          // (our last no on this connection)
}

// Animation sync: another plugin (Plappy) plays an animation on you and pairs at once. What it tells theirs - who takes
// which part, when it starts, never a file - goes along with your state, and is only handed on from those you've let: the
// Consent tab's Animation Sync, each pair's own, or the prompt. While it plays, timing and places are that plugin's.
internal sealed class AnimationSync(Settings config, IReadOnlyDictionary<string, PeerInfo> syncPeers, Dictionary<string, RemotePlayer> remotes,
    AnimationSync.Pairs pairs, LineUps lineUps, DpsSpeeds dpsSpeeds, AnimationSync.Timing timing) {
    private const int AnimVersion = 1, AnimPacketMax = 2000, AnimTitleMax = 60, AnimMost = 7;
    private const float AnimReach = 5;   // (m: nobody farther away asks, or is asked)
    private const int AnimHereFor = 5000, AnimNoFor = 3000, AnimMutedFor = 20000, AnimLostFor = 5000;
    private const int AnimNoteFor = 10000, AnimAnswerFor = 44000;   // (how an ask ended: shown; Plappy gives up on an answer after 45 s)

    internal delegate bool Owner(string uid, out nint actor);
    internal delegate ConsentChoice Prompt(string id, RemotePlayer remote, string name, string message, int token, Action? extra = null);
    internal sealed class Pairs {
        internal required Func<string> Uid { get; init; }
        internal required Owner Authorized { get; init; }
        internal required Func<nint, string> NameOf { get; init; }
        internal required Func<string, AutoPairPref?> AutoPref { get; init; }
        internal required Func<string, string, AutoPairPref?> MakeAutoPref { get; init; }
        internal required Func<bool> Fighting { get; init; }
        internal required Func<bool> PhoneUp { get; init; }
        internal required Prompt Ask { get; init; }
        internal required Action Save { get; init; }
    }

    internal sealed record Timing(Func<bool> External, Func<nint, bool> PoseTimed, Func<nint, bool> Posed, Action<IEnumerable<nint>> ReleaseSequence);

    private string syncUid => pairs.Uid();
    private static readonly JsonSerializerOptions AnimJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private long animPluginAt = -AnimHereFor;                          // (when the plugin here last asked who's around)
    private AnimTold? animMine;
    private string animMineText = string.Empty;
    private long animMineAt;                                           // (when that one began)
    private readonly HashSet<int> animTokens = new();                 // (yours this session: an answer that comes late isn't an invitation)
    private readonly Dictionary<string, (int Token, string Data, long LostAt)> animOpen = new();   // (whose words are handed on, the last of them, since when they're not here)
    private readonly Dictionary<string, (int Token, bool Refused)> animAnswered = new();   // (a reconnect may repeat the invitation: don't ask twice)
    private readonly Dictionary<(string Uid, int Token), long> animNo = new();        // (refused: said for a moment)
    private readonly Dictionary<string, long> animMuted = new();                      // (said no to at the prompt: not asked by them again for a while)
    private readonly HashSet<(string Uid, int Token)> animNoHeard = new();            // (their no may come again too: tell the plugin once)
    private ICallGateProvider<string, int, string, string, long, object>? ipcAnimReceived;

    private bool AnimPluginHere => Environment.TickCount64 - animPluginAt < AnimHereFor;

    private Settings.EmotePolicy AnimPolicy(string uid) =>
        (config.SyncPairs.Find(p => p.Uid == uid) is { } pair ? pair.AnimSync : pairs.AutoPref(uid)?.AnimSync) ?? config.AnimSync;

    // ------------------------------------------------------------------ the other plugin

    internal void RegisterAnimIpc(IpcGates ipcGates) {
        ipcGates.Add("Anim.Version", () => AnimVersion, AnimVersion, anyThread: true);
        // (these two have never looked at the thread)
        ipcGates.Add("Anim.Peers", IpcAnimPeers, "{}", anyThread: true);
        ipcGates.Add<string[], int, string, string, string>("Anim.Send", IpcAnimSend, "Slappy & Grabby couldn't send it.", anyThread: true);
        ipcGates.AddAction<int[]>("Anim.Hold", indexes => IpcAnimHold(indexes, paced: false));
        // (the same, only how fast they play stays ours: the DPS speed and the climax go on. A plugin has to know of it - one
        // that keeps them in time by itself would pull against it. No new Anim.Version: they check it for that very number)
        ipcGates.AddAction<int[]>("Anim.HoldPlace", indexes => IpcAnimHold(indexes, paced: true));
        // (which of those play at what rate by its doing: our speed goes on top of that. The others it holds - on an emote of
        // their own - keep the speed they're found at. Told as often as the hold; no one named: none any more)
        ipcGates.AddAction<int[], float>("Anim.Pace", IpcAnimPace);
        ipcGates.Add<int, bool>("Anim.Paced", IpcAnimPaced, false);
        ipcAnimReceived = IpcGates.Event<string, int, string, string, long>("Anim.Received");
    }

    /// <summary>Your sync code and the pairs around you: where, whether you let them, whether they have such a plugin too.</summary>
    private string IpcAnimPeers() {
        animPluginAt = Environment.TickCount64;
        var list = new List<object>();
        if(config.Enabled)
            foreach(var uid in syncPeers.Keys) {
                if(!pairs.Authorized(uid, out var actor)) continue;
                var index = AnimNear(actor) ? Presence.At(actor)?.ObjectIndex ?? -1 : -1;
                var side = remotes.TryGetValue(uid, out var r) ? r.Anim : null;
                list.Add(new { uid, name = pairs.NameOf(actor), index, policy = AnimPolicy(uid).ToString().ToLowerInvariant(), ready = syncPeers[uid].AnimReady, token = side?.Told?.Token ?? 0 });
            }
        return JsonSerializer.Serialize(new { self = config.Enabled ? syncUid : string.Empty, peers = list });
    }

    /// <summary>Told to those pairs until the next - nothing: no more. Why not, or empty.</summary>
    private string IpcAnimSend(string[] uids, int token, string title, string data) {
        if(data.Length == 0) {
            if(animMine?.Token == token) {
                var silent = animMine.To.Where(uid => !animOpen.ContainsKey(uid)).ToList();
                if(silent.Count > 0 && AnimRead(animMine.Data) is { Host: true } && Environment.TickCount64 - animMineAt >= AnimAnswerFor)
                    AnimNote($"no answer from {AnimStatus.Names(silent.Select(AnimName).ToList())} to {AnimQuoted(animMine.Title)}");
                animMine = null;
            }
            // (over here: what they still say about it isn't handed on)
            foreach(var (uid, open) in animOpen.ToList()) if(open.Token == token) animOpen.Remove(uid);
            return string.Empty;
        }
        if(!config.Enabled || syncUid.Length == 0) return "Slappy & Grabby isn't connected.";
        if(uids.Length is 0 or > AnimMost || data.Length > AnimPacketMax) return "Slappy & Grabby can't send that much.";
        foreach(var uid in uids) {
            if(!pairs.Authorized(uid, out var actor)) return "Your partner isn't connected any more.";
            if(AnimPolicy(uid) == Settings.EmotePolicy.Deny) return $"Animation Sync is denied for {pairs.NameOf(actor)}.";
        }
        if(animTokens.Count > 200) animTokens.Clear();
        animTokens.Add(token);
        if(animMine?.Token != token) { animMineAt = Environment.TickCount64; animNote = default; }
        animMine = new AnimTold(uids, token, AnimTitle(title), data);
        animMineText = JsonSerializer.Serialize(new object[] { animMine.To, token, animMine.Title, data }, AnimJson);
        return string.Empty;
    }

    internal static string AnimTitle(string title) {
        var clean = new string(title.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > AnimTitleMax ? clean[..AnimTitleMax] : clean;
    }

    // ------------------------------------------------------------------ sent and received

    /// <summary>Added to your state: that the plugin runs here, what it tells, whom you've refused.</summary>
    internal string AnimState() {
        if(!config.Enabled || !AnimPluginHere) return string.Empty;
        var text = new StringBuilder(",\"animOn\":1");
        if(animMine != null) text.Append(",\"anim\":").Append(animMineText);
        if(animNo.Count > 0) text.Append(",\"animNo\":").Append(JsonSerializer.Serialize(animNo.Keys.Select(k => new object[] { k.Uid, k.Token })));
        return text.ToString();
    }

    private static long AnimNow => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    internal string AnimStamp() => config.Enabled && AnimPluginHere && animMine != null ? FormattableString.Invariant($",\"animSent\":{AnimNow}") : string.Empty;

    internal void ReceiveAnim(RemotePlayer r, JsonElement d, bool buffered) {
        var side = r.Anim;
        if(syncPeers.TryGetValue(r.Uid, out var peer)) peer.AnimReady = Int(d, "animOn", 0) == 1;
        var told = ReadAnim(d);
        // (a state kept from before: what it asks is old - unless it's about the one going on)
        if(buffered && !(told != null && (animMine?.Token == told.Token || (animOpen.TryGetValue(r.Uid, out var open) && open.Token == told.Token)))) return;
        side.Told = told;
        side.Came = AnimNow;
        side.Sent = d.TryGetProperty("animSent", out var stamp) && stamp.ValueKind == JsonValueKind.Number && stamp.TryGetInt64(out var sent) ? sent : side.Came;
        side.No = Array.Empty<(string To, int Token)>();
        if(!d.TryGetProperty("animNo", out var no) || no.ValueKind != JsonValueKind.Array || no.GetArrayLength() > 32) return;
        side.No = no.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.Array && n.GetArrayLength() == 2 && n[0].ValueKind == JsonValueKind.String && n[1].NumInt32(out _))
            .Select(n => (n[0].GetString()!, n[1].GetInt32())).ToArray();
    }

    internal static AnimTold? ReadAnim(JsonElement d) {
        if(!d.TryGetProperty("anim", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 4 ||
           a[0].ValueKind != JsonValueKind.Array || a[0].GetArrayLength() is 0 or > AnimMost || a[0].EnumerateArray().Any(u => u.ValueKind != JsonValueKind.String) ||
           !a[1].NumInt32(out var token) || a[2].ValueKind != JsonValueKind.String || a[3].ValueKind != JsonValueKind.String ||
           a[3].GetString() is not { Length: > 0 and <= AnimPacketMax } data) return null;
        return new AnimTold(a[0].EnumerateArray().Select(u => u.GetString()!).ToArray(), token, AnimTitle(a[2].GetString()!), data);
    }

    // ------------------------------------------------------------------ let through or not

    // (by where they stand, not their body: a sync plugin putting them on anew takes that away for a moment, and they were "not here")
    private bool AnimNear(nint actor) => SelfActor() is { } me && actor != 0 && actor != me.Address &&
        Presence.At(actor) is { } them && Vector3.DistanceSquared(them.Position, me.Position) < AnimReach * AnimReach;

    /// <summary>What someone says about it to you, if they do.</summary>
    private AnimTold? AnimToMe(RemotePlayer r) => syncUid.Length > 0 && r.Anim.Told is { } told && told.To.Contains(syncUid) ? told : null;

    /// <summary>Theirs would end the one you're in: you're asked, also when they're allowed.</summary>
    private bool AnimEnds(string uid) => AnimStatus.Ends(uid, animMine?.To, animMine == null ? null : AnimRead(animMine.Data));

    /// <summary>Every frame: who's let through is handed on, who asks is answered - by what you've set, or by you.</summary>
    internal void UpdateAnimSync() {
        var now = Environment.TickCount64;
        foreach(var (key, until) in animNo) if(now >= until) animNo.Remove(key);
        foreach(var (uid, until) in animMuted) if(now >= until) animMuted.Remove(uid);
        var running = AnimPluginHere;
        if(!running) { animMine = null; animOpen.Clear(); }
        // A redraw can take away the body. Even after disconnecting, their name may still be needed for how it ended.
        lock(animNames) {
            foreach(var (uid, _) in animNames)
                if(!syncPeers.ContainsKey(uid) && !remotes.ContainsKey(uid) && !animOpen.ContainsKey(uid) && animMine?.To.Contains(uid) != true)
                    animNames.Remove(uid);
        }
        if(!running || (animOpen.Count == 0 && remotes.Count == 0)) return;

        // Telling the other plugin can change who's in it while we're going through them.
        using var lentOpen = Spare.List(animOpen, out var playing);
        foreach(var (uid, open) in playing) {
            var denied = AnimPolicy(uid) == Settings.EmotePolicy.Deny;
            var here = remotes.TryGetValue(uid, out var r);
            var told = here && !denied ? AnimToMe(r!) : null;
            if(told?.Token == open.Token) {
                if(told.Data != open.Data) AnimPass(r!, told);
                else if(open.LostAt != 0) animOpen[uid] = (open.Token, open.Data, 0);
                continue;
            }
            // (a sync plugin putting them on anew: they're gone for a moment, no more)
            if(!here && !denied) {
                if(open.LostAt == 0) animOpen[uid] = (open.Token, open.Data, now);
                if(open.LostAt == 0 || now - open.LostAt < AnimLostFor) continue;
            }
            animOpen.Remove(uid);
            if(animMine is { } on && on.Token == open.Token) AnimNote($"{AnimName(uid)} {(AnimRead(on.Data) is { Host: false } ? "ended" : "left")} {AnimQuoted(on.Title)}");
            AnimTell(uid, open.Token, "gone");
        }

        var asked = false;
        var joined = false;   // (one a frame: only by the next does Plappy say you're in it, and the others' would end it)
        using var lentPairs = Spare.List(remotes.Values, out var around);
        foreach(var r in around) {
            foreach(var (to, token) in r.Anim.No)
                if(to == syncUid && animMine is { } mine && mine.Token == token && mine.To.Contains(r.Uid) && animNoHeard.Add((r.Uid, token))) {
                    AnimNote($"{AnimName(r.Uid)} declined {AnimQuoted(mine.Title)}");
                    AnimTell(r.Uid, token, "declined");
                }
            if(AnimToMe(r) is not { } told || animOpen.ContainsKey(r.Uid)) continue;
            if(animAnswered.TryGetValue(r.Uid, out var answered) && answered.Token == told.Token) {
                // The no may have stopped going out while we were away. Say it once on the new connection.
                if(answered.Refused && r.Anim.RefusedToken != told.Token) AnimRefuse(r, told.Token);
                continue;
            }
            // (their answer to yours - or one that comes when yours is over)
            if(animTokens.Contains(told.Token)) {
                if(animMine?.Token == told.Token && animMine.To.Contains(r.Uid)) AnimPass(r, told);
                continue;
            }
            var policy = AnimPolicy(r.Uid);
            if(policy == Settings.EmotePolicy.Deny || (animMuted.TryGetValue(r.Uid, out var until) && now < until)) { AnimRefuse(r, told.Token); continue; }
            if(!pairs.Authorized(r.Uid, out var owner) || owner != r.BoundActor || !AnimNear(owner) || pairs.Fighting() || joined) continue;
            var ends = AnimEnds(r.Uid);
            if(policy == Settings.EmotePolicy.Allow && !ends) { AnimPass(r, told); joined = true; continue; }
            if(asked || pairs.PhoneUp()) continue;
            asked = true;
            var name = pairs.NameOf(owner);
            var message = $"wants to play \"{told.Title}\" with you.{(ends ? $" This ends {AnimQuoted(animMine!.Title)}." : string.Empty)}";
            switch(pairs.Ask("anim", r, name, message, told.Token == 0 ? 1 : told.Token)) {
                case ConsentChoice.Always:
                    AnimAllow(r.Uid, name);
                    AnimPass(r, told);
                    joined = true;
                    break;
                case ConsentChoice.Once:
                    AnimPass(r, told);
                    joined = true;
                    break;
                case ConsentChoice.Deny:
                    AnimDeny(r, told.Token);
                    break;
            }
        }
    }

    private void AnimAllow(string uid, string name) {
        if(config.SyncPairs.Find(p => p.Uid == uid) is { } pair) pair.AnimSync = Settings.EmotePolicy.Allow;
        else if(pairs.MakeAutoPref(uid, name) is { } pref) pref.AnimSync = Settings.EmotePolicy.Allow;
        pairs.Save();
    }

    /// <summary>Your own no: they don't get to ask again for a while.</summary>
    internal void AnimDeny(RemotePlayer r, int token) {
        animMuted[r.Uid] = Environment.TickCount64 + AnimMutedFor;
        AnimRefuse(r, token);
    }

    private void AnimRefuse(RemotePlayer r, int token) {
        animAnswered[r.Uid] = (token, true);
        r.Anim.RefusedToken = token;
        foreach(var before in animNo.Keys.Where(k => k.Uid == r.Uid).ToList()) animNo.Remove(before);   // (one no each, to what they ask now: past 32 none is read)
        animNo[(r.Uid, token)] = Environment.TickCount64 + AnimNoFor;
    }

    private void AnimPass(RemotePlayer r, AnimTold told) {
        animAnswered[r.Uid] = (told.Token, false);
        animOpen[r.Uid] = (told.Token, told.Data, 0);
        if(animMine?.Token == told.Token && AnimRead(told.Data) is { Host: false, Step: AnimStep.Failed } no)
            AnimNote($"{AnimQuoted(told.Title)} didn't start with {AnimName(r.Uid)}{(no.Why.Length > 0 ? $": {no.Why}" : string.Empty)}");
        // (when it was sent, by their clock - less however long it's waited here for your yes)
        AnimTell(r.Uid, told.Token, "data", told.Data, r.Anim.Sent + (AnimNow - r.Anim.Came));
    }

    private void AnimTell(string uid, int token, string kind, string data = "", long sent = 0) {
        try { ipcAnimReceived?.SendMessage(uid, token, kind, data, sent); } catch(Exception ex) { IpcGates.Failed("Anim.Received", ex); }
    }

    // ------------------------------------------------------------------ whose timing it is

    private volatile nint[] animHeld = Array.Empty<nint>();
    private long animHeldAt;
    private volatile bool animHeldPaced;   // (held by HoldPlace: how fast they play is still ours)

    /// <summary>The other plugin times and places this one now: not started over or lined up here - nor sped up, unless it's
    /// left that to us (HoldsSpeed).</summary>
    internal bool AnimHeld(nint actor) => actor != 0 && Environment.TickCount64 - animHeldAt < AnimHereFor && Array.IndexOf(animHeld, actor) >= 0;
    internal bool HoldsSpeed(nint actor) => (AnimHeld(actor) && !animHeldPaced) || timing.PoseTimed(actor);

    private float animPace = 1f;                 // (Anim.Pace: how fast some of those held by HoldPlace play by the other plugin's doing...)
    private nint[] animPaceOn = Array.Empty<nint>();   // (...which of them...)
    private long animPaceAt = -AnimHereFor;      // (...and when it last said so)

    /// <summary>The rate the other plugin plays this one at, held by HoldPlace and named with it - null: none.</summary>
    internal float? AnimPaceOf(nint actor) =>
        AnimPace.Of(animPace, Environment.TickCount64 - animPaceAt < AnimHereFor, animHeldPaced && AnimHeld(actor), Array.IndexOf(animPaceOn, actor) >= 0);

    /// <summary>What of this one's animation is the other plugin's now, all of it in one answer.</summary>
    internal AnimBy AnimByOther(nint actor) {
        var held = AnimHeld(actor);
        var posed = timing.PoseTimed(actor);
        return new(held, held || posed, (held && !animHeldPaced) || posed, timing.Posed(actor), AnimPaceOf(actor));
    }

    /// <summary>(Timing just given to the other plugin - or a DPS posed while it has it) what the line-ups, the speed and the sequence
    /// have of their animations: let go of now - not at the next frame, over what it's set by then. Nothing when the timing's ours,
    /// or only how fast it plays is (Anim.HoldPlace).</summary>
    internal void ReleaseTimedByIpc() {
        if(!timing.External() && animHeld.Length == 0) return;
        lineUps.ForgetTimed();
        dpsSpeeds.ReleaseTimed();
        timing.ReleaseSequence(animHeld);
    }

    private bool AnimHolding => animHeld.Length > 0 && Environment.TickCount64 - animHeldAt < AnimHereFor;

    /// <summary>One of the other plugin's is on, or getting there: you're in it, or you've asked someone. (Yours that failed is
    /// still told for a moment: over.)</summary>
    internal bool AnimOn => AnimPluginHere && (AnimHolding || (animMine is { } mine && AnimRead(mine.Data) is not { Host: false, Step: AnimStep.Failed }));

    /// <summary>Plappy's animation over, for everyone in it - or the invitation taken back.</summary>
    internal void AnimStop() {
        if(!AnimOn) return;
        try { Commands.ProcessCommand("/plappy stop"); } catch(Exception ex) { Log.Warning($"[anim] couldn't stop it: {ex}"); }
    }

    // ------------------------------------------------------------------ where it stands, for the main window

    private readonly Dictionary<string, AnimSays?> animRead = new();
    private readonly Dictionary<string, string> animNames = new();    // (as last seen: a sync plugin's redraw takes them away for a moment)
    private (string Text, long Until) animNote;                        // (how the last one ended)

    /// <summary>What Plappy's words say, each read once.</summary>
    private AnimSays? AnimRead(string data) {
        if(animRead.TryGetValue(data, out var says)) return says;
        if(animRead.Count >= 32) animRead.Clear();
        return animRead[data] = AnimStatus.Read(data);
    }

    private string AnimName(string uid) {
        var name = pairs.Authorized(uid, out var actor) ? pairs.NameOf(actor) : null;
        lock(animNames) {   // (Anim.Send can ask from another thread)
            if(name != null) animNames[uid] = name;
            return animNames.GetValueOrDefault(uid, "your partner");
        }
    }

    internal static string AnimQuoted(string title) => title.Length > 0 ? $"\"{title}\"" : "the animation";

    private void AnimNote(string text) => animNote = (text, Environment.TickCount64 + AnimNoteFor);

    /// <summary>The one that's on or asked for, and how the last one ended.</summary>
    internal List<AnimRow> AnimRows() {
        if(!AnimPluginHere) return new();
        var people = animMine?.To.Select(uid => {
            var yes = animOpen.TryGetValue(uid, out var open) && open.Token == animMine.Token;
            return new AnimPerson(AnimName(uid), yes, yes ? AnimRead(open.Data) : null, AnimReadyFor(uid));
        }).ToList();
        var rows = AnimStatus.Rows(animMine?.Title, animMine == null ? null : AnimRead(animMine.Data), people ?? new(), AnimHolding);
        if(Environment.TickCount64 < animNote.Until) rows.Add(new(AnimMark.Over, rows.Count > 0 ? string.Empty : "Animation", animNote.Text));
        return rows;
    }

    /// <summary>Who asks you and hasn't heard yet, and what it waits for.</summary>
    internal List<(RemotePlayer From, int Token, string Text)> AnimAsks() {
        var asks = new List<(RemotePlayer, int, string)>();
        if(!AnimPluginHere || !config.Enabled) return asks;
        foreach(var r in remotes.Values) {
            if(AnimToMe(r) is not { } told || animOpen.ContainsKey(r.Uid) || animTokens.Contains(told.Token) ||
               (animAnswered.TryGetValue(r.Uid, out var answered) && answered.Token == told.Token) ||
               AnimPolicy(r.Uid) is var policy && policy == Settings.EmotePolicy.Deny || !pairs.Authorized(r.Uid, out var owner)) continue;
            var waits = pairs.Fighting() ? "waits for your fight to end" : !AnimNear(owner) ? $"stand within {AnimReach:0} m of them" :
                policy == Settings.EmotePolicy.Allow && !AnimEnds(r.Uid) ? "starting" : pairs.PhoneUp() ? "put your phone away to answer" : "waiting for your answer";
            asks.Add((r, told.Token, $"{AnimName(r.Uid)}: {AnimQuoted(told.Title)}, {waits}"));
        }
        return asks;
    }

    /// <summary>Nothing on: whom you could ask - null: Plappy isn't running.</summary>
    internal string? AnimIdle() => !AnimPluginHere ? null : AnimStatus.Idle(config.Enabled && syncUid.Length > 0,
        syncPeers.Where(p => p.Value.AnimReady && AnimPolicy(p.Key) != Settings.EmotePolicy.Deny && pairs.Authorized(p.Key, out var actor) && AnimNear(actor))
            .Select(p => AnimName(p.Key)).ToList());

    /// <summary>Whether that pair's plugin runs too (by sync code or character) - null: not connected, so not known.</summary>
    internal bool? AnimReadyFor(string key) =>
        (syncPeers.TryGetValue(key, out var peer) ? peer : syncPeers.Values.FirstOrDefault(p => p.Ident == key)) is { Online: true } found ? found.AnimReady : null;

    private void IpcAnimHold(int[] indexes, bool paced) {
        var held = indexes.Select(IpcActorAt).Where(a => a != 0).ToArray();
        var me = Objects.LocalPlayer?.Address ?? 0;
        var taken = me != 0 && held.Contains(me) && !AnimHeld(me);
        animHeld = held;
        animHeldPaced = paced;
        animHeldAt = Environment.TickCount64;
        if(indexes.Length == 0) animPaceAt = -AnimHereFor;   // (let go of: its rate too - not the next ones' it holds)
        if(held.Length > 0) ReleaseTimedByIpc();
        // (your place is the other plugin's as well: no offset of a line-up under it)
        if(taken) { lineUps.Cancel(false); lineUps.ResetOffset(); }
    }

    private void IpcAnimPace(int[] indexes, float rate) {
        if(indexes.Length == 0) { animPaceAt = -AnimHereFor; return; }
        if(!AnimPace.Ok(rate)) return;
        if(animPaceOn.Length != indexes.Length) animPaceOn = new nint[indexes.Length];
        for(var i = 0; i < indexes.Length; i++) animPaceOn[i] = IpcActorAt(indexes[i]);
        animPace = rate;
        animPaceAt = Environment.TickCount64;
    }

    /// <summary>Its speed, or its time, is written here (DpsSpeeds.Paces).</summary>
    private bool IpcAnimPaced(int index) => IpcActorAt(index) is var actor and not 0 && dpsSpeeds.Paces(actor);
}
