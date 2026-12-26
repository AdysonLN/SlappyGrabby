using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Dalamud.Plugin.Ipc;

namespace GrabbySlappy;

// Animation sync: another plugin (Plappy) plays an animation on you and pairs at once. What it tells theirs - who takes
// which part, when it starts, never a file - goes along with your state, and is only handed on from those you've let: the
// Consent tab's Animation Sync, each pair's own, or the prompt. While it plays, timing and places are that plugin's.
public sealed partial class Plugin {
    private const int AnimVersion = 1, AnimPacketMax = 2000, AnimTitleMax = 60, AnimMost = 7;
    private const float AnimReach = 5;   // (m: nobody farther away asks, or is asked)
    private const int AnimHereFor = 5000, AnimNoFor = 3000, AnimMutedFor = 20000, AnimLostFor = 5000;
    private const int AnimNoteFor = 10000, AnimAnswerFor = 44000;   // (how an ask ended: shown; Plappy gives up on an answer after 45 s)

    /// <summary>What a plugin of someone's tells others: to whom (sync codes), about which animation.</summary>
    internal sealed record AnimTold(string[] To, int Token, string Title, string Data);

    /// <summary>A pair's side of it, as their state has it.</summary>
    internal sealed class AnimSide {
        public AnimTold? Told;
        public long Sent, Came;             // (their clock as it was sent, yours as it came)
        public (string To, int Token)[] No = Array.Empty<(string To, int Token)>();
    }

    private static readonly JsonSerializerOptions AnimJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private long animPluginAt = -AnimHereFor;                          // (when the plugin here last asked who's around)
    private AnimTold? animMine;
    private string animMineText = string.Empty;
    private long animMineAt;                                           // (when that one began)
    private readonly HashSet<int> animTokens = new();                 // (yours this session: an answer that comes late isn't an invitation)
    private readonly Dictionary<string, (int Token, string Data, long LostAt)> animOpen = new();   // (whose words are handed on, the last of them, since when they're not here)
    private readonly Dictionary<string, int> animAnswered = new();                    // (let in or refused: not asked about again)
    private readonly Dictionary<(string Uid, int Token), long> animNo = new();        // (refused: said for a moment)
    private readonly Dictionary<string, long> animMuted = new();                      // (said no to at the prompt: not asked by them again for a while)
    private readonly HashSet<(string Uid, int Token)> animNoHeard = new();
    private ICallGateProvider<string, int, string, string, long, object>? ipcAnimReceived;

    private bool AnimPluginHere => Environment.TickCount64 - animPluginAt < AnimHereFor;

    private Settings.EmotePolicy AnimPolicy(string uid) =>
        (config.SyncPairs.Find(p => p.Uid == uid) is { } pair ? pair.AnimSync : AutoPrefForUid(uid)?.AnimSync) ?? config.AnimSync;

    // ------------------------------------------------------------------ the other plugin

    private void RegisterAnimIpc() {
        void Add(Action register, Action off) { register(); ipcGposeOff.Add(off); }
        var version = Interface.GetIpcProvider<int>("GrabbySlappy.Anim.Version");
        Add(() => version.RegisterFunc(() => AnimVersion), version.UnregisterFunc);
        var peers = Interface.GetIpcProvider<string>("GrabbySlappy.Anim.Peers");
        Add(() => peers.RegisterFunc(() => IpcTry("Anim.Peers", IpcAnimPeers, "{}")), peers.UnregisterFunc);
        var send = Interface.GetIpcProvider<string[], int, string, string, string>("GrabbySlappy.Anim.Send");
        Add(() => send.RegisterFunc((uids, token, title, data) => IpcTry("Anim.Send", () => IpcAnimSend(uids, token, title, data), "Slappy & Grabby couldn't send it.")), send.UnregisterFunc);
        var hold = Interface.GetIpcProvider<int[], object>("GrabbySlappy.Anim.Hold");
        Add(() => hold.RegisterAction(indexes => IpcTry("Anim.Hold", () => IpcAnimHold(indexes, paced: false))), hold.UnregisterAction);
        // (the same, only how fast they play stays ours: the DPS speed and the climax go on. A plugin has to know of it - one
        // that keeps them in time by itself would pull against it. No new Anim.Version: they check it for that very number)
        var place = Interface.GetIpcProvider<int[], object>("GrabbySlappy.Anim.HoldPlace");
        Add(() => place.RegisterAction(indexes => IpcTry("Anim.HoldPlace", () => IpcAnimHold(indexes, paced: true))), place.UnregisterAction);
        // (which of those play at what rate by its doing: our speed goes on top of that. The others it holds - on an emote of
        // their own - keep the speed they're found at. Told as often as the hold; no one named: none any more. Called every
        // frame, both - nothing made anew for a call)
        Action<(int[] Indexes, float Rate)> setPace = IpcAnimPace;
        var pace = Interface.GetIpcProvider<int[], float, object>("GrabbySlappy.Anim.Pace");
        Add(() => pace.RegisterAction((indexes, rate) => IpcTry("Anim.Pace", setPace, (indexes, rate))), pace.UnregisterAction);
        Func<int, bool> isPaced = IpcAnimPaced;
        var paced = Interface.GetIpcProvider<int, bool>("GrabbySlappy.Anim.Paced");
        Add(() => paced.RegisterFunc(index => IpcTry("Anim.Paced", isPaced, index, false)), paced.UnregisterFunc);
        ipcAnimReceived = Interface.GetIpcProvider<string, int, string, string, long, object>("GrabbySlappy.Anim.Received");
    }

    /// <summary>Your sync code and the pairs around you: where, whether you let them, whether they have such a plugin too.</summary>
    private string IpcAnimPeers() {
        animPluginAt = Environment.TickCount64;
        var list = new List<object>();
        if(config.Enabled)
            foreach(var uid in syncPeers.Keys) {
                if(!TryGetAuthorizedOwner(uid, out var actor)) continue;
                var index = AnimNear(actor) ? Presence.At(actor)?.ObjectIndex ?? -1 : -1;
                var side = remotes.TryGetValue(uid, out var r) ? r.Anim : null;
                list.Add(new { uid, name = NameOf(actor), index, policy = AnimPolicy(uid).ToString().ToLowerInvariant(), ready = syncPeers[uid].AnimReady, token = side?.Told?.Token ?? 0 });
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
            if(!TryGetAuthorizedOwner(uid, out var actor)) return "Your partner isn't connected any more.";
            if(AnimPolicy(uid) == Settings.EmotePolicy.Deny) return $"Animation Sync is denied for {NameOf(actor)}.";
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
    private string AnimState() {
        if(!config.Enabled || !AnimPluginHere) return string.Empty;
        var text = new StringBuilder(",\"animOn\":1");
        if(animMine != null) text.Append(",\"anim\":").Append(animMineText);
        if(animNo.Count > 0) text.Append(",\"animNo\":").Append(JsonSerializer.Serialize(animNo.Keys.Select(k => new object[] { k.Uid, k.Token })));
        return text.ToString();
    }

    private string AnimStamp() => config.Enabled && AnimPluginHere && animMine != null ? FormattableString.Invariant($",\"animSent\":{DuoNow}") : string.Empty;

    private void ReceiveAnim(RemotePlayer r, JsonElement d, bool buffered) {
        var side = r.Anim;
        if(syncPeers.TryGetValue(r.Uid, out var peer)) peer.AnimReady = Int(d, "animOn", 0) == 1;
        var told = ReadAnim(d);
        // (a state kept from before: what it asks is old - unless it's about the one going on)
        if(buffered && !(told != null && (animMine?.Token == told.Token || (animOpen.TryGetValue(r.Uid, out var open) && open.Token == told.Token)))) return;
        side.Told = told;
        side.Came = DuoNow;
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
    private void UpdateAnimSync() {
        var now = Environment.TickCount64;
        foreach(var (key, until) in animNo.ToList()) if(now >= until) animNo.Remove(key);
        if(!AnimPluginHere) { animMine = null; animOpen.Clear(); return; }

        foreach(var (uid, open) in animOpen.ToList()) {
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
        foreach(var r in remotes.Values.ToList()) {
            foreach(var (to, token) in r.Anim.No)
                if(to == syncUid && animMine is { } mine && mine.Token == token && mine.To.Contains(r.Uid) && animNoHeard.Add((r.Uid, token))) {
                    AnimNote($"{AnimName(r.Uid)} declined {AnimQuoted(mine.Title)}");
                    AnimTell(r.Uid, token, "declined");
                }
            if(AnimToMe(r) is not { } told || animOpen.ContainsKey(r.Uid) || (animAnswered.TryGetValue(r.Uid, out var answered) && answered == told.Token)) continue;
            // (their answer to yours - or one that comes when yours is over)
            if(animTokens.Contains(told.Token)) {
                if(animMine?.Token == told.Token && animMine.To.Contains(r.Uid)) AnimPass(r, told);
                continue;
            }
            var policy = AnimPolicy(r.Uid);
            if(policy == Settings.EmotePolicy.Deny || (animMuted.TryGetValue(r.Uid, out var until) && now < until)) { AnimRefuse(r, told.Token); continue; }
            if(!TryGetAuthorizedOwner(r.Uid, out var owner) || owner != r.BoundActor || !AnimNear(owner) || FightActive || joined) continue;
            var ends = AnimEnds(r.Uid);
            if(policy == Settings.EmotePolicy.Allow && !ends) { AnimPass(r, told); joined = true; continue; }
            if(asked || phoneUp) continue;
            asked = true;
            var name = NameOf(owner);
            var message = $"wants to play \"{told.Title}\" with you.{(ends ? $" This ends {AnimQuoted(animMine!.Title)}." : string.Empty)}";
            switch(ConsentPrompt("anim", r, name, message, told.Token == 0 ? 1 : told.Token)) {
                case ConsentChoice.Always:
                    if(config.SyncPairs.Find(p => p.Uid == r.Uid) is { } pair) pair.AnimSync = Settings.EmotePolicy.Allow;
                    else if(AutoPrefMakeForUid(r.Uid, name) is { } pref) pref.AnimSync = Settings.EmotePolicy.Allow;
                    Save();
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

    /// <summary>Your own no: they don't get to ask again for a while.</summary>
    private void AnimDeny(RemotePlayer r, int token) {
        animMuted[r.Uid] = Environment.TickCount64 + AnimMutedFor;
        AnimRefuse(r, token);
    }

    private void AnimRefuse(RemotePlayer r, int token) {
        animAnswered[r.Uid] = token;
        foreach(var before in animNo.Keys.Where(k => k.Uid == r.Uid).ToList()) animNo.Remove(before);   // (one no each, to what they ask now: past 32 none is read)
        animNo[(r.Uid, token)] = Environment.TickCount64 + AnimNoFor;
    }

    private void AnimPass(RemotePlayer r, AnimTold told) {
        animAnswered[r.Uid] = told.Token;
        animOpen[r.Uid] = (told.Token, told.Data, 0);
        if(animMine?.Token == told.Token && AnimRead(told.Data) is { Host: false, Step: AnimStep.Failed } no)
            AnimNote($"{AnimQuoted(told.Title)} didn't start with {AnimName(r.Uid)}{(no.Why.Length > 0 ? $": {no.Why}" : string.Empty)}");
        // (when it was sent, by their clock - less however long it's waited here for your yes)
        AnimTell(r.Uid, told.Token, "data", told.Data, r.Anim.Sent + (DuoNow - r.Anim.Came));
    }

    private void AnimTell(string uid, int token, string kind, string data = "", long sent = 0) =>
        IpcTry("Anim.Received", () => ipcAnimReceived?.SendMessage(uid, token, kind, data, sent));

    // ------------------------------------------------------------------ whose timing it is

    private volatile nint[] animHeld = Array.Empty<nint>();
    private long animHeldAt;
    private volatile bool animHeldPaced;   // (held by HoldPlace: how fast they play is still ours)

    /// <summary>The other plugin times and places this one now: not started over or lined up here - nor sped up, unless it's
    /// left that to us (SpeedByIpc).</summary>
    private bool AnimHeld(nint actor) => actor != 0 && Environment.TickCount64 - animHeldAt < AnimHereFor && Array.IndexOf(animHeld, actor) >= 0;

    private float animPace = 1f;                 // (Anim.Pace: how fast some of those held by HoldPlace play by the other plugin's doing...)
    private nint[] animPaceOn = Array.Empty<nint>();   // (...which of them...)
    private long animPaceAt = -AnimHereFor;      // (...and when it last said so)

    /// <summary>The rate the other plugin plays this one at, held by HoldPlace and named with it - null: none.</summary>
    private float? AnimPaceOf(nint actor) =>
        AnimPace.Of(animPace, Environment.TickCount64 - animPaceAt < AnimHereFor, animHeldPaced && AnimHeld(actor), Array.IndexOf(animPaceOn, actor) >= 0);

    /// <summary>What of this one's animation is the other plugin's now, all of it in one answer.</summary>
    private AnimBy AnimByOther(nint actor) {
        var held = AnimHeld(actor);
        var posed = TimingIsTheirs && PoseTimedByIpc(actor);
        return new(held, held || posed, (held && !animHeldPaced) || posed, AnimPaceOf(actor));
    }

    /// <summary>(Timing just given to the other plugin - or a DPS posed while it has it) what the line-ups, the speed and the sequence
    /// have of their animations: let go of now - not at the next frame, over what it's set by then. Nothing when the timing's ours,
    /// or only how fast it plays is (Anim.HoldPlace).</summary>
    private void ReleaseTimedByIpc() {
        if(!TimingIsTheirs && animHeld.Length == 0) return;
        // (starting over, asked for and not done yet: not done)
        for(var n = animSyncs.Count; n > 0 && animSyncs.TryDequeue(out var sync); n--) if(!TimedByIpc(sync.A) && !TimedByIpc(sync.B)) animSyncs.Enqueue(sync);
        dpsSpeeds.ReleaseTimed();
        SequenceReleaseTimed();
    }

    private bool AnimHolding => animHeld.Length > 0 && Environment.TickCount64 - animHeldAt < AnimHereFor;

    /// <summary>One of the other plugin's is on, or getting there: you're in it, or you've asked someone. (Yours that failed is
    /// still told for a moment: over.)</summary>
    private bool AnimOn => AnimPluginHere && (AnimHolding || (animMine is { } mine && AnimRead(mine.Data) is not { Host: false, Step: AnimStep.Failed }));

    /// <summary>Plappy's animation over, for everyone in it - or the invitation taken back.</summary>
    private void AnimStop() {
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
        if(TryGetAuthorizedOwner(uid, out var actor)) animNames[uid] = NameOf(actor);
        return animNames.GetValueOrDefault(uid, "your partner");
    }

    internal static string AnimQuoted(string title) => title.Length > 0 ? $"\"{title}\"" : "the animation";

    private void AnimNote(string text) => animNote = (text, Environment.TickCount64 + AnimNoteFor);

    /// <summary>The one that's on or asked for, and how the last one ended.</summary>
    private List<AnimRow> AnimRows() {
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
    private List<(RemotePlayer From, int Token, string Text)> AnimAsks() {
        var asks = new List<(RemotePlayer, int, string)>();
        if(!AnimPluginHere || !config.Enabled) return asks;
        foreach(var r in remotes.Values) {
            if(AnimToMe(r) is not { } told || animOpen.ContainsKey(r.Uid) || animTokens.Contains(told.Token) ||
               (animAnswered.TryGetValue(r.Uid, out var answered) && answered == told.Token) ||
               AnimPolicy(r.Uid) is var policy && policy == Settings.EmotePolicy.Deny || !TryGetAuthorizedOwner(r.Uid, out var owner)) continue;
            var waits = FightActive ? "waits for your fight to end" : !AnimNear(owner) ? $"stand within {AnimReach:0} m of them" :
                policy == Settings.EmotePolicy.Allow && !AnimEnds(r.Uid) ? "starting" : phoneUp ? "put your phone away to answer" : "waiting for your answer";
            asks.Add((r, told.Token, $"{AnimName(r.Uid)}: {AnimQuoted(told.Title)}, {waits}"));
        }
        return asks;
    }

    /// <summary>Nothing on: whom you could ask - null: Plappy isn't running.</summary>
    private string? AnimIdle() => !AnimPluginHere ? null : AnimStatus.Idle(config.Enabled && syncUid.Length > 0,
        syncPeers.Where(p => p.Value.AnimReady && AnimPolicy(p.Key) != Settings.EmotePolicy.Deny && TryGetAuthorizedOwner(p.Key, out var actor) && AnimNear(actor))
            .Select(p => AnimName(p.Key)).ToList());

    /// <summary>Whether that pair's plugin runs too (by sync code or character) - null: not connected, so not known.</summary>
    private bool? AnimReadyFor(string key) =>
        (syncPeers.TryGetValue(key, out var peer) ? peer : syncPeers.Values.FirstOrDefault(p => p.Ident == key)) is { Online: true } found ? found.AnimReady : null;

    private void IpcAnimHold(int[] indexes, bool paced) {
        if(!Framework.IsInFrameworkUpdateThread) return;
        var held = indexes.Select(IpcActorAt).Where(a => a != 0).ToArray();
        var me = Objects.LocalPlayer?.Address ?? 0;
        var taken = me != 0 && held.Contains(me) && !AnimHeld(me);
        animHeld = held;
        animHeldPaced = paced;
        animHeldAt = Environment.TickCount64;
        if(indexes.Length == 0) animPaceAt = -AnimHereFor;   // (let go of: its rate too - not the next ones' it holds)
        if(held.Length > 0) ReleaseTimedByIpc();
        // (your place is the other plugin's as well: no offset of a line-up under it)
        if(taken) { CancelLineUp(false); ResetLineUpOffset(); }
    }

    private void IpcAnimPace((int[] Indexes, float Rate) told) {
        if(!Framework.IsInFrameworkUpdateThread) return;
        var (indexes, rate) = told;
        if(indexes.Length == 0) { animPaceAt = -AnimHereFor; return; }
        if(!AnimPace.Ok(rate)) return;
        if(animPaceOn.Length != indexes.Length) animPaceOn = new nint[indexes.Length];
        for(var i = 0; i < indexes.Length; i++) animPaceOn[i] = IpcActorAt(indexes[i]);
        animPace = rate;
        animPaceAt = Environment.TickCount64;
    }

    /// <summary>Its speed, or its time, is written here (DpsSpeeds.Paces).</summary>
    private bool IpcAnimPaced(int index) => Framework.IsInFrameworkUpdateThread && IpcActorAt(index) is var actor and not 0 && dpsSpeeds.Paces(actor);
}
