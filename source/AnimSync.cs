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

    /// <summary>What a plugin of someone's tells others: to whom (sync codes), about which animation.</summary>
    private sealed record AnimTold(string[] To, int Token, string Title, string Data);

    /// <summary>A pair's side of it, as their state has it.</summary>
    private sealed class AnimSide {
        public AnimTold? Told;
        public long Sent, Came;             // (their clock as it was sent, yours as it came)
        public (string To, int Token)[] No = Array.Empty<(string To, int Token)>();
    }

    private static readonly JsonSerializerOptions AnimJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private long animPluginAt = -AnimHereFor;                          // (when the plugin here last asked who's around)
    private AnimTold? animMine;
    private string animMineText = string.Empty;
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
        Add(() => hold.RegisterAction(indexes => IpcTry("Anim.Hold", () => IpcAnimHold(indexes))), hold.UnregisterAction);
        ipcAnimReceived = Interface.GetIpcProvider<string, int, string, string, long, object>("GrabbySlappy.Anim.Received");
    }

    /// <summary>Your sync code and the pairs around you: where, whether you let them, whether they have such a plugin too.</summary>
    private string IpcAnimPeers() {
        animPluginAt = Environment.TickCount64;
        var list = new List<object>();
        if(config.Enabled)
            foreach(var uid in syncPeers.Keys) {
                if(!TryGetAuthorizedOwner(uid, out var actor)) continue;
                var index = AnimNear(actor) ? Objects.FirstOrDefault(o => o.Address == actor)?.ObjectIndex ?? -1 : -1;
                var side = remotes.TryGetValue(uid, out var r) ? r.Anim : null;
                list.Add(new { uid, name = NameOf(actor), index, policy = AnimPolicy(uid).ToString().ToLowerInvariant(), ready = syncPeers[uid].AnimReady, token = side?.Told?.Token ?? 0 });
            }
        return JsonSerializer.Serialize(new { self = config.Enabled ? syncUid : string.Empty, peers = list });
    }

    /// <summary>Told to those pairs until the next - nothing: no more. Why not, or empty.</summary>
    private string IpcAnimSend(string[] uids, int token, string title, string data) {
        if(data.Length == 0) {
            if(animMine?.Token == token) animMine = null;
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
        animMine = new AnimTold(uids, token, AnimTitle(title), data);
        animMineText = JsonSerializer.Serialize(new object[] { animMine.To, token, animMine.Title, data }, AnimJson);
        return string.Empty;
    }

    private static string AnimTitle(string title) {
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

    private static AnimTold? ReadAnim(JsonElement d) {
        if(!d.TryGetProperty("anim", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 4 ||
           a[0].ValueKind != JsonValueKind.Array || a[0].GetArrayLength() is 0 or > AnimMost || a[0].EnumerateArray().Any(u => u.ValueKind != JsonValueKind.String) ||
           !a[1].NumInt32(out var token) || a[2].ValueKind != JsonValueKind.String || a[3].ValueKind != JsonValueKind.String ||
           a[3].GetString() is not { Length: > 0 and <= AnimPacketMax } data) return null;
        return new AnimTold(a[0].EnumerateArray().Select(u => u.GetString()!).ToArray(), token, AnimTitle(a[2].GetString()!), data);
    }

    // ------------------------------------------------------------------ let through or not

    // (by where they stand, not their body: a sync plugin putting them on anew takes that away for a moment, and they were "not here")
    private bool AnimNear(nint actor) => SelfActor() is { } me && actor != 0 && actor != me.Address &&
        Objects.FirstOrDefault(o => o.Address == actor) is { } them && Vector3.DistanceSquared(them.Position, me.Position) < AnimReach * AnimReach;

    /// <summary>What someone says about it to you, if they do.</summary>
    private AnimTold? AnimToMe(RemotePlayer r) => syncUid.Length > 0 && r.Anim.Told is { } told && told.To.Contains(syncUid) ? told : null;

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
            AnimTell(uid, open.Token, "gone");
        }

        var asked = false;
        foreach(var r in remotes.Values.ToList()) {
            foreach(var (to, token) in r.Anim.No)
                if(to == syncUid && animMine is { } mine && mine.Token == token && mine.To.Contains(r.Uid) && animNoHeard.Add((r.Uid, token))) AnimTell(r.Uid, token, "declined");
            if(AnimToMe(r) is not { } told || animOpen.ContainsKey(r.Uid) || (animAnswered.TryGetValue(r.Uid, out var answered) && answered == told.Token)) continue;
            // (their answer to yours - or one that comes when yours is over)
            if(animTokens.Contains(told.Token)) {
                if(animMine?.Token == told.Token && animMine.To.Contains(r.Uid)) AnimPass(r, told);
                continue;
            }
            var policy = AnimPolicy(r.Uid);
            if(policy == Settings.EmotePolicy.Deny || (animMuted.TryGetValue(r.Uid, out var until) && now < until)) { AnimRefuse(r, told.Token); continue; }
            if(!TryGetAuthorizedOwner(r.Uid, out var owner) || owner != r.BoundActor || !AnimNear(owner) || FightActive) continue;
            if(policy == Settings.EmotePolicy.Allow) { AnimPass(r, told); continue; }
            if(asked || phoneUp) continue;
            asked = true;
            var name = NameOf(owner);
            switch(ConsentPrompt("anim", r, name, $"wants to play \"{told.Title}\" with you.", told.Token == 0 ? 1 : told.Token)) {
                case ConsentChoice.Always:
                    if(config.SyncPairs.Find(p => p.Uid == r.Uid) is { } pair) pair.AnimSync = Settings.EmotePolicy.Allow;
                    else if(AutoPrefMakeForUid(r.Uid, name) is { } pref) pref.AnimSync = Settings.EmotePolicy.Allow;
                    Save();
                    AnimPass(r, told);
                    break;
                case ConsentChoice.Once:
                    AnimPass(r, told);
                    break;
                case ConsentChoice.Deny:
                    animMuted[r.Uid] = now + AnimMutedFor;
                    AnimRefuse(r, told.Token);
                    break;
            }
        }
    }

    private void AnimRefuse(RemotePlayer r, int token) {
        animAnswered[r.Uid] = token;
        animNo[(r.Uid, token)] = Environment.TickCount64 + AnimNoFor;
    }

    private void AnimPass(RemotePlayer r, AnimTold told) {
        animAnswered[r.Uid] = told.Token;
        animOpen[r.Uid] = (told.Token, told.Data, 0);
        // (when it was sent, by their clock - less however long it's waited here for your yes)
        AnimTell(r.Uid, told.Token, "data", told.Data, r.Anim.Sent + (DuoNow - r.Anim.Came));
    }

    private void AnimTell(string uid, int token, string kind, string data = "", long sent = 0) =>
        IpcTry("Anim.Received", () => ipcAnimReceived?.SendMessage(uid, token, kind, data, sent));

    // ------------------------------------------------------------------ whose timing it is

    private volatile nint[] animHeld = Array.Empty<nint>();
    private long animHeldAt;

    /// <summary>The other plugin times and places this one now: not started over, sped up or lined up here.</summary>
    private bool AnimHeld(nint actor) => actor != 0 && Environment.TickCount64 - animHeldAt < AnimHereFor && Array.IndexOf(animHeld, actor) >= 0;

    /// <summary>The other plugin's animation you're in, or that waits for someone's yes. The title: empty when it plays only here.</summary>
    private (string Title, bool Waiting)? AnimNow {
        get {
            if(!AnimPluginHere) return null;
            if(animHeld.Length > 0 && Environment.TickCount64 - animHeldAt < AnimHereFor) return (animMine?.Title ?? string.Empty, false);
            return animMine is { } mine && mine.To.Any(uid => !animOpen.ContainsKey(uid)) ? (mine.Title, true) : null;
        }
    }

    /// <summary>Plappy's animation over, for everyone in it - or the invitation taken back.</summary>
    private void AnimStop() {
        if(AnimNow == null) return;
        try { Commands.ProcessCommand("/plappy stop"); } catch(Exception ex) { Log.Warning($"[anim] couldn't stop it: {ex.Message}"); }
    }

    /// <summary>Whether that pair's plugin runs too (by sync code or character) - null: not connected, so not known.</summary>
    private bool? AnimReadyFor(string key) =>
        (syncPeers.TryGetValue(key, out var peer) ? peer : syncPeers.Values.FirstOrDefault(p => p.Ident == key)) is { Online: true } found ? found.AnimReady : null;

    private void IpcAnimHold(int[] indexes) {
        if(!Framework.IsInFrameworkUpdateThread) return;
        var held = indexes.Select(IpcActorAt).Where(a => a != 0).ToArray();
        var me = Objects.LocalPlayer?.Address ?? 0;
        var taken = me != 0 && held.Contains(me) && !AnimHeld(me);
        animHeld = held;
        animHeldAt = Environment.TickCount64;
        if(held.Length > 0) ReleaseTimedByIpc();
        // (your place is the other plugin's as well: no offset of a line-up under it)
        if(taken) { CancelLineUp(false); ResetLineUpOffset(); }
    }
}
