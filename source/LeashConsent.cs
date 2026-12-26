using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Dalamud.Interface.Utility;

namespace GrabbySlappy;

// Being put on a pair's leash only once it's agreed - like hand holding (HandConsent.cs): a pair who clips a leash on
// you gets you asked - Always Accept (whitelisted: their leashes go on you from then on), Accept Once (till it comes
// off) or Deny (it comes off, and they can't ask again for a little while). Till you accept, it isn't on you on your
// screen (nor anyone else's), and you don't walk with it. Not both ways: you whitelisting them doesn't let you leash
// them. Each side sends whose leashes it accepts ("lk") and whose it just denied ("ln").
public sealed partial class Plugin {
    /// <summary>How a holder's leashes sit (their Dev-window tuning) - sent with their leashes, so everyone draws them
    /// the same as on the holder's screen.</summary>
    internal readonly record struct LeashTune(float NippleOut, float CrotchOut, float CrotchDown, float RingAlong, float RingSize, float MinionOut, float Size);

    private static readonly LeashTune DefaultTune = new(0.006f, 0.03f, 0f, 0.12f, 1f, 0.003f, 1.5f);

    private LeashTune MyTune => new(config.LeashNippleSkinOut, config.LeashCrotchOut, config.LeashCrotchDown, config.LeashRingAlong, config.LeashRingSize, config.LeashMinionOut, config.LeashSize);

    /// <summary>The tuning of whoever holds this leash: yours, a pair's (as they sent it), or the defaults.</summary>
    private LeashTune TuneFor(nint holder) {
        if(holder == 0 || (SelfActor() is { } me && me.Address == holder)) return MyTune;
        return RemoteFor(holder)?.Tune ?? DefaultTune;
    }

    private readonly HashSet<string> leashOnce = new();                     // accepted once - till it comes off
    private readonly Dictionary<string, DateTime> leashDenied = new();      // denied - not asked again till then
    private readonly Dictionary<string, DateTime> leashOnAt = new();        // (their leash last on you, for "once")
    private readonly HashSet<string> balloonOnce = new();                   // (the same two for a balloon's string: one's yes isn't the other's)
    private readonly Dictionary<string, DateTime> balloonOnAt = new();
    private string leashAsking = string.Empty;                              // the pair being asked about now
    private readonly HashSet<nint> leashWaitSaid = ByAddress.Set();                   // (your leash on a pair: "waiting for them" said)

    /// <summary>This pair's grabs and slaps on you are taken (their Touch tick - on unless you took it off).</summary>
    private bool PairTouchAllowed(string uid) {
        foreach(var p in config.SyncPairs) if(p.Uid == uid) return p.TouchOk;
        return AutoPrefForUid(uid)?.TouchOk ?? config.DefTouchOk;
    }

    private bool LeashWhitelisted(string uid) => ConsentFor(uid, static p => p.LeashOk, static a => a.LeashOk, config.DefLeashOk);

    /// <summary>You accept being on this pair's leash (always, or this once) - or on their balloon's string (Balloon.cs),
    /// agreed as carrying is: your Carry tick, not the leash's.</summary>
    private bool IAcceptLeash(string uid, bool balloon) {
        if(LeashSlipped(uid) || LeashCrossed(uid)) return false;
        return balloon ? CarryAccepted(uid) || balloonOnce.Contains(uid) : LeashWhitelisted(uid) || leashOnce.Contains(uid);
    }

    /// <summary>Each clipped a leash on the other at the same moment, and they took yours: theirs isn't taken, or neither
    /// could move. (On one side only - by the sync codes - or both would turn the other's away, over and over. One of them
    /// in free mode: it leads nobody - both can stay on.)</summary>
    private bool LeashCrossed(string uid) =>
        remotes.TryGetValue(uid, out var remote) && remote.Owner != 0 && remote.LeashAcceptsMe && string.CompareOrdinal(syncUid, uid) < 0 &&
        LeashLineOf(remote.Owner) is { } mine && !FreeFor(mine) &&
        (remote.LeashMode != 2 || (MyIdent() is { Length: > 0 } me && remote.WantedLeashes.Exists(w => w.To == me && w.Balloon)));

    // (slipped off: you let go - their leash isn't taken again for a while, whitelisted or not, whatever their side does)
    private readonly Dictionary<string, DateTime> leashSlipped = new();
    private bool LeashSlipped(string uid) => leashSlipped.TryGetValue(uid, out var until) && until > DateTime.UtcNow;

    /// <summary>Off every pair's leash, on your side at once - not waiting for theirs to unclip. True: you were on one.</summary>
    private bool SlipLeashes() {
        onceKept.Clear();   // (nor by way of someone who's just gone, and comes back: ConsentRules.cs)
        var any = false;
        var self = Objects.LocalPlayer?.Address ?? 0;
        foreach(var remote in remotes.Values) {
            var onMe = false;
            foreach(var line in remote.LeashLines) if(self != 0 && line.Actor == self) onMe = true;
            if(!onMe && !leashOnce.Contains(remote.Uid) && !balloonOnce.Contains(remote.Uid)) continue;
            any |= onMe;
            leashOnce.Remove(remote.Uid);
            lewdOnce.Remove(remote.Uid);
            balloonOnce.Remove(remote.Uid);
            leashSlipped[remote.Uid] = DateTime.UtcNow.AddSeconds(30);
            leashDenied[remote.Uid] = DateTime.UtcNow.AddSeconds(30);   // (they're told "no" - and it isn't asked again meanwhile)
            if(onMe) remote.LeashLines = remote.LeashLines.Where(l => l.Actor != self).ToList();
        }
        if(any) { leashedByPair = false; onPairLeash = false; }
        return any;
    }

    /// <summary>Your leash on this one is agreed: a pair who said yes - or not a pair (an NPC, your minion, an actor of yours; the dev test).</summary>
    private bool LeashAcceptedBy(nint actor) {
        if(IsCompanion(actor) || LocalOne(actor)) return true;
        if(RemoteFor(actor) is { } remote) return remote.LeashAcceptsMe;
        return !IsPlayer(actor) || StrangersTest;
    }

    /// <summary>A pair's leash on someone other than you, shown here: a pair of yours - only if their own plugin says they
    /// take it. Someone you aren't paired with can't be asked: as the one holding it says.</summary>
    private bool LeashTakenBy(nint actor, WantedLeash w, string holder) => RemoteFor(actor) is { } remote ? remote.LeashAccepts.Contains(holder) : w.Ok;

    private bool IsPlayer(nint actor) {
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var obj in Objects) if(obj.Address == real) return obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc;
        return false;
    }

    /// <summary>Can a leash go on this one: NPCs, your own minion, an actor of yours - other players only your pairs (anyone: the dev test).</summary>
    private bool Leashable(Dalamud.Game.ClientState.Objects.Types.IGameObject obj) =>
        obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc || IsPair(obj.Address) || LocalOne(obj.Address) || StrangersTest;

    /// <summary>Walking together with this pair is agreed - hand in hand, or on a leash (theirs on you, or yours on them).</summary>
    private bool WalkAgreed(RemotePlayer remote) {
        if(HandsAgreed(remote)) return true;
        if(ICarry(remote) || CarriesMe(remote)) return true;   // (carrying: said yes to - Carry.cs)
        if(TailDragAgreed(remote)) return true;                 // (dragged by the tail: said yes to as carrying is - TailDrag.cs)
        if(remote.Owner == 0 || Objects.LocalPlayer is not { } self) return false;
        foreach(var line in remote.LeashLines) if(line.Actor == self.Address) return true;   // (only there once you accepted)
        if(remote.LeashAcceptsMe) foreach(var line in leashLines) if(RemoteFor(line.Actor) == remote) return true;
        return false;
    }

    private bool WalkAgreedWith(nint actor) => RemoteFor(actor) is { } remote && WalkAgreed(remote);

    /// <summary>Added to your state: whose leashes you accept, whose you just denied (pairs around only).</summary>
    private string LeashConsentState(int without) {
        var text = new StringBuilder();
        // (what they have on you: a leash or a balloon's string - nothing: whether a leash would be taken)
        var mine = MyIdent();
        bool Accepts(RemotePlayer r) {
            var onMe = r.WantedLeashes.Where(w => mine.Length > 0 && w.To == mine).ToList();
            return onMe.Count > 0 ? onMe.Any(w => IAcceptLeash(r.Uid, w)) : IAcceptLeash(r.Uid, false);
        }
        var accepted = remotes.Values.Where(r => r.Owner != 0 && Accepts(r) && ConsentSaid(r, without)).Select(r => r.Uid).ToList();
        var now = DateTime.UtcNow;
        var denied = leashDenied.Where(d => d.Value > now).Select(d => d.Key).ToList();
        if(accepted.Count > 0) text.Append(",\"lk\":[").Append(string.Join(',', accepted.Select(u => $"\"{u}\""))).Append(']');
        if(denied.Count > 0) text.Append(",\"ln\":[").Append(string.Join(',', denied.Select(u => $"\"{u}\""))).Append(']');
        return text.ToString();
    }

    private void ReceiveLeashConsent(RemotePlayer remote, JsonElement d) {
        static bool Lists(JsonElement d, string name, string uid) {
            if(uid.Length == 0 || !d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return false;
            foreach(var e in list.EnumerateArray()) if(e.ValueKind == JsonValueKind.String && e.GetString() == uid) return true;
            return false;
        }
        remote.LeashAccepts.Clear();
        if(d.TryGetProperty("lk", out var all) && all.ValueKind == JsonValueKind.Array)
            foreach(var e in all.EnumerateArray())
                if(remote.LeashAccepts.Count < 100 && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 and <= 32 } one) remote.LeashAccepts.Add(one);
        var accepts = Lists(d, "lk", syncUid);
        if(accepts && !remote.LeashAcceptsMe) {
            Log.Information($"[leash] {APair(remote.Uid)} accepted your leash");
            foreach(var line in leashLines)
                if(remote.Owner != 0 && RemoteFor(line.Actor) == remote && leashWaitSaid.Remove(line.Actor))
                    Say($"[Slappy & Grabby] {NameOf(line.Actor)} accepted your leash.");
        }
        remote.LeashAcceptsMe = accepts;
        var denies = Lists(d, "ln", syncUid);
        if(denies && !remote.LeashDeniesMe && remote.Owner != 0) {
            // they said no: your leash comes off them
            Log.Information($"[leash] {APair(remote.Uid)} denied your leash - taking it off");
            foreach(var line in leashLines.ToList())
                if(RemoteFor(line.Actor) == remote) {
                    Say($"[Slappy & Grabby] {NameOf(line.Actor)} said no to your leash.");
                    TakeLeashOff(line, quiet: true);
                }
        }
        remote.LeashDeniesMe = denies;
    }

    /// <summary>Every frame: who's asking (a pair's leash on you, not accepted yet), "once" ending as it comes off, the prompt.</summary>
    private void UpdateLeashConsent() {
        leashWaitSaid.RemoveWhere(actor => LeashLineOf(actor) == null);
        if(Objects.LocalPlayer is not { } self) { leashAsking = string.Empty; return; }
        // (clipped on again right after they said no: off again)
        for(var i = leashLines.Count - 1; i >= 0; i--)
            if(leashLines[i] is var line && RemoteFor(line.Actor) is { LeashDeniesMe: true, LeashAcceptsMe: false }) {
                Say($"[Slappy & Grabby] {NameOf(line.Actor)} said no to your leash a moment ago.");
                TakeLeashOff(line, quiet: true);
            }
        var mine = MyIdent();
        var now = DateTime.UtcNow;
        string? asking = null;
        foreach(var remote in remotes.Values) {
            var open = false;
            if(remote.Owner != 0 && mine.Length > 0)
                foreach(var w in remote.WantedLeashes) {
                    if(w.To != mine) continue;
                    (w.Balloon ? balloonOnAt : leashOnAt)[remote.Uid] = now;
                    open |= !IAcceptLeash(remote.Uid, w);
                }
            // (accepted once: over once it's been off a couple of seconds)
            if(leashOnce.Contains(remote.Uid) && (!leashOnAt.TryGetValue(remote.Uid, out var on) || (now - on).TotalSeconds > 2))
                leashOnce.Remove(remote.Uid);
            if(balloonOnce.Contains(remote.Uid) && (!balloonOnAt.TryGetValue(remote.Uid, out var up) || (now - up).TotalSeconds > 2))
                balloonOnce.Remove(remote.Uid);
            if(!open || LeashCrossed(remote.Uid)) continue;
            if(leashDenied.TryGetValue(remote.Uid, out var until) && until > now) continue;
            asking ??= remote.Uid;
            if(remote.Uid == leashAsking) asking = remote.Uid;   // (the one already asked about stays)
        }
        leashAsking = asking ?? string.Empty;
        // (a "once" to an 18+ way of it: as long as they have you on a leash, or carry you)
        foreach(var uid in lewdOnce) if(!OnceOn('l', uid, remotes.TryGetValue(uid, out var r) && mine.Length > 0 && (LeashWanted(r, mine) || r.Carry.Has(mine)))) lewdOnce.Remove(uid);
        if(leashAsking.Length > 0) DrawLeashPrompt(mine);
    }

    private static bool LeashWanted(RemotePlayer theirs, string on) => theirs.WantedLeashes.Exists(w => w.To == on);

    private void DrawLeashPrompt(string mine) {
        if(!remotes.TryGetValue(leashAsking, out var remote) || remote.Owner == 0) return;
        var name = NameOf(remote.Owner);
        if(remote.WantedLeashes.FirstOrDefault(w => w.To == mine && !IAcceptLeash(remote.Uid, w)) is not { } asked) return;
        var what = LeashTypeName(asked.Skin).ToLowerInvariant();
        var balloon = asked.Balloon;   // (a balloon: asked as carrying is - Carry's tick, Carry's auto-deny)
        if((balloon ? config.AutoDenyCarry && !config.DefCarryOk : config.AutoDenyLeash && !config.DefLeashOk) || LeashLewd(asked) && config.AutoDenyDps && !config.DefDpsOk) {   // (18+: as carrying upside down)
            leashDenied[leashAsking] = DateTime.UtcNow.AddSeconds(15);
            if(LoggingOn) Log.Information($"[leash] {Who(remote)}: denied (auto)");
            leashAsking = string.Empty;
            return;
        }
        var message = balloon ? "wants to make you their balloon - floating above their hand on a string, walked along after them."
            : $"wants to put you on their {what} - on it they walk your character.";
        var answer = ConsentPrompt("leash", remote, name, message);
        if(answer != ConsentChoice.Pending && LeashLewd(asked) && answer != ConsentChoice.Deny) { if(answer == ConsentChoice.Always) LewdAlways(leashAsking, name); else lewdOnce.Add(leashAsking); }
        if(answer == ConsentChoice.Always) {
            // (a pair: its Leash tick; an auto pair: theirs - in the Auto-Pairs list)
            if(config.SyncPairs.FirstOrDefault(p => p.Uid == leashAsking) is { } pair) { if(balloon) pair.CarryOk = true; else pair.LeashOk = true; }
            else if(AutoPrefMakeForUid(leashAsking, name) is { } auto) { if(balloon) { auto.CarryOk = true; auto.Own |= OwnCarry; } else { auto.LeashOk = true; auto.Own |= OwnLeash; } }
            else (balloon ? balloonOnce : leashOnce).Add(leashAsking);
            Save();
            Log.Information($"[leash] {Who(remote)}: accepted always");
            leashAsking = string.Empty;
        }
        if(answer == ConsentChoice.Once) {
            (balloon ? balloonOnce : leashOnce).Add(leashAsking);
            (balloon ? balloonOnAt : leashOnAt)[leashAsking] = DateTime.UtcNow;
            Log.Information($"[leash] {Who(remote)}: accepted once");
            leashAsking = string.Empty;
        }
        if(answer == ConsentChoice.Deny) {
            leashDenied[leashAsking] = DateTime.UtcNow.AddSeconds(15);
            Log.Information($"[leash] {Who(remote)}: denied");
            leashAsking = string.Empty;
        }
    }

    /// <summary>Your leash just clipped on a pair who hasn't accepted yet: say so.</summary>
    private void SayLeashWaiting(nint who) {
        if(LeashAcceptedBy(who) || RemoteFor(who) == null || !leashWaitSaid.Add(who)) return;
        Say($"[Slappy & Grabby] asked {NameOf(who)} - waiting for them to accept your leash.");
    }
}
