using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

// Being put on a pair's leash only once it's agreed - like hand holding (HandConsent.cs): a pair who clips a leash on
// you gets you asked - Always Accept (whitelisted: their leashes go on you from then on), Accept Once (till it comes
// off) or Deny (it comes off, and they can't ask again for a little while). Till you accept, it isn't on you on your
// screen (nor anyone else's), and you don't walk with it. Not both ways: you whitelisting them doesn't let you leash
// them. Each side sends whose leashes it accepts ("lk") and whose it just denied ("ln").
internal sealed partial class Consents {
    private readonly HashSet<string> leashOnce = new();                     // accepted once - till it comes off
    private readonly Dictionary<string, DateTime> leashDenied = new();      // denied - not asked again till then
    private readonly Dictionary<string, DateTime> leashOnAt = new();        // (their leash last on you, for "once")
    private readonly HashSet<string> balloonOnce = new();                   // (the same two for a balloon's string: one's yes isn't the other's)
    private readonly Dictionary<string, DateTime> balloonOnAt = new();
    private string leashAsking = string.Empty;                              // the pair being asked about now
    private readonly HashSet<LeashLine> leashWaitSaid = new();              // (your leash on a pair: "waiting for them" said)

    /// <summary>This pair's grabs and slaps on you are taken (their Touch tick - on unless you took it off).</summary>
    internal bool PairTouchAllowed(string uid) => ConsentFor(uid, static p => p.TouchOk, static a => a.TouchOk, config.DefTouchOk);

    private bool LeashWhitelisted(string uid) => ConsentFor(uid, static p => p.LeashOk, static a => a.LeashOk, config.DefLeashOk);

    /// <summary>You accept being on this pair's leash (always, or this once) - or on their balloon's string (Balloon.cs),
    /// agreed as carrying is: your Carry tick, not the leash's.</summary>
    internal bool IAcceptLeash(string uid, bool balloon) {
        if(LeashSlipped(uid) || LeashCrossed(uid)) return false;
        return balloon ? CarryAccepted(uid) || balloonOnce.Contains(uid) : LeashWhitelisted(uid) || leashOnce.Contains(uid);
    }

    /// <summary>Each clipped a leash on the other at the same moment, and they took yours: theirs isn't taken, or neither
    /// could move. (On one side only - by the sync codes - or both would turn the other's away, over and over. One of them
    /// in free mode: it leads nobody - both can stay on.)</summary>
    internal bool LeashCrossed(string uid) {
        if(!remotes.TryGetValue(uid, out var remote) || remote.Owner == 0 || !remote.Leashes.LeashAcceptsMe || string.CompareOrdinal(pairs.Uid(), uid) >= 0) return false;
        foreach(var line in leashes.Lines)
            if(!leashes.FreeFor(line) && around.RemoteFor(line.Actor) == remote && TakesMine(remote, line))
                return remote.Leashes.LeashMode != 2 || (Presence.MyIdent() is { Length: > 0 } me && remote.Leashes.WantedLeashes.Exists(w => w.To == me && w.Balloon));
        return false;
    }

    // (slipped off: you let go - their leash isn't taken again for a while, whitelisted or not, whatever their side does)
    private readonly Dictionary<string, DateTime> leashSlipped = new();
    private bool LeashSlipped(string uid) => leashSlipped.TryGetValue(uid, out var until) && until > DateTime.UtcNow;

    private void SlipLeash(string uid, bool onMe) {
        if(!onMe && !leashOnce.Contains(uid) && !balloonOnce.Contains(uid)) return;
        leashOnce.Remove(uid);
        leash18Once.Remove(uid);
        balloonOnce.Remove(uid);
        leashSlipped[uid] = DateTime.UtcNow.AddSeconds(30);
        leashDenied[uid] = DateTime.UtcNow.AddSeconds(30);   // (they're told "no" - and it isn't asked again meanwhile)
    }

    /// <summary>Off every pair's leash, on your side at once - not waiting for theirs to unclip. True: you were on one.</summary>
    internal bool SlipLeashes() {
        onceKept.Clear();   // (nor by way of someone who's just gone, and comes back: ConsentRules.cs)
        var any = false;
        var self = Objects.LocalPlayer?.Address ?? 0;
        foreach(var remote in remotes.Values) {
            var onMe = false;
            foreach(var line in remote.Leashes.LeashLines) if(self != 0 && line.Actor == self) onMe = true;
            SlipLeash(remote.Uid, onMe);
            any |= onMe;
            if(onMe) remote.Leashes.LeashLines = remote.Leashes.LeashLines.Where(l => l.Actor != self).ToList();
        }
        if(any) leashes.Slipped();
        return any;
    }

    /// <summary>Your leash on this one is agreed: a pair who said yes - or not a pair (an NPC, your minion, an actor of yours; the dev test).</summary>
    internal bool LeashAcceptedBy(LeashLine line) => LeashReply(line) == true;

    internal bool LeashVisible(LeashLine line) => line.ShowWith(LeashReply(line));

    private bool? LeashReply(LeashLine line) {
        var actor = line.Actor;
        if(IsCompanion(actor) || around.LocalOne(actor)) return true;
        if(around.RemoteFor(actor) is { } remote) return TakesMine(remote, line);
        if(!around.IsPlayer(actor) || around.StrangersTest()) return true;
        return null;   // (still here, but no state from them)
    }

    private bool TakesMine(RemotePlayer remote, LeashLine line) =>
        remote.Leashes.LeashAcceptsMe && !remote.Leashes.LeashExcept.Contains((pairs.Uid(), line.Side, line.Slot));

    /// <summary>A pair's leash on someone other than you, shown here: a pair of yours - only if their own plugin says they
    /// take it. Someone you aren't paired with can't be asked: as the one holding it says.</summary>
    internal bool LeashTakenBy(nint actor, WantedLeash w, string holder) => around.RemoteFor(actor) is { } remote
        ? remote.Leashes.LeashAccepts.Contains(holder) && !remote.Leashes.LeashExcept.Contains((holder, w.Side, w.Slot)) : w.Ok;

    /// <summary>Can a leash go on this one: NPCs, your own minion, an actor of yours - other players only your pairs (anyone: the dev test).</summary>
    internal bool Leashable(Dalamud.Game.ClientState.Objects.Types.IGameObject obj) =>
        obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc || LeashablePlayer(obj.Address);

    private bool LeashablePlayer(nint actor) => around.IsPair(actor) || around.LocalOne(actor) || around.StrangersTest();

    internal bool CheckLeashTarget(nint actor) {
        if(around.IsPlayer(actor) && !LeashablePlayer(actor)) {
            Say("[Slappy & Grabby] leashes only go on your synced pairs.");
            return false;
        }
        if(around.RemoteFor(actor) is { Leashes.LeashDeniesMe: true }) {
            Say($"[Slappy & Grabby] {around.NameOf(actor)} said no just now - give it a moment.");
            return false;
        }
        return true;
    }

    /// <summary>Added to your state: whose leashes you accept, whose you just denied (pairs around only).</summary>
    internal void LeashConsentState(StringBuilder text, int without) {
        var mine = Presence.MyIdent();
        var accepted = new StateList(text, "lk");
        using var lent = Spare.List(out List<(string Holder, int Side, int Slot)> except);
        foreach(var r in remotes.Values) {
            if(r.Owner == 0 || !LeashAccepted(r, mine) || !ConsentSaid(r, without)) continue;
            accepted.Name(r.Uid);
            foreach(var w in r.Leashes.WantedLeashes)
                if(w.To == mine && !IAcceptLeash(r.Uid, w)) except.Add((r.Uid, w.Side, w.Slot));
        }
        accepted.End();
        // (older versions read lk alone. A yes on one hand or in one slot needn't go for the others)
        var skip = new StateList(text, "lx");
        foreach(var (holder, side, slot) in except) skip.Next().Append("[\"").Append(holder).Append("\",").Append(side).Append(',').Append(slot).Append(']');
        skip.End();
        WriteLeashDenials(text, DateTime.UtcNow);
    }

    private void WriteLeashDenials(StringBuilder text, DateTime now) {
        var denied = new StateList(text, "ln");
        foreach(var (uid, till) in leashDenied) if(till > now) denied.Name(uid);
        denied.End();
    }

    /// <summary>What they have on you taken: a leash or a balloon's string (nothing: whether a leash would be).</summary>
    private bool LeashAccepted(RemotePlayer r, string mine) {
        var onMe = false;
        if(mine.Length > 0)
            foreach(var w in r.Leashes.WantedLeashes) {
                if(w.To != mine) continue;
                if(IAcceptLeash(r.Uid, w)) return true;
                onMe = true;
            }
        return !onMe && IAcceptLeash(r.Uid, false);
    }

    internal void ReceiveLeashConsent(RemotePlayer remote, JsonElement d) {
        static bool Lists(JsonElement d, string name, string uid) {
            if(uid.Length == 0 || !d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return false;
            foreach(var e in list.EnumerateArray()) if(e.ValueKind == JsonValueKind.String && e.GetString() == uid) return true;
            return false;
        }
        remote.Leashes.LeashAccepts.Clear();
        if(d.TryGetProperty("lk", out var all) && all.ValueKind == JsonValueKind.Array)
            foreach(var e in all.EnumerateArray())
                if(remote.Leashes.LeashAccepts.Count < 100 && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 and <= 32 } one) remote.Leashes.LeashAccepts.Add(one);
        using var lent = Spare.List(out List<(string Holder, int Side, int Slot)> except);
        if(d.TryGetProperty("lx", out var skip) && skip.ValueKind == JsonValueKind.Array)
            foreach(var e in skip.EnumerateArray())
                if(e.ValueKind == JsonValueKind.Array && e.GetArrayLength() == 3 && e[0].ValueKind == JsonValueKind.String &&
                   e[0].GetString() is { Length: > 0 and <= 32 } holder && e[1].NumInt32(out var side) && side is 0 or 1 &&
                   e[2].NumInt32(out var slot) && slot is >= 0 and < Leashes.PerHand) except.Add((holder, side, slot));
        remote.Leashes.LeashExcept = Spare.Same(remote.Leashes.LeashExcept, except);
        var denies = Lists(d, "ln", pairs.Uid());
        var accepts = Lists(d, "lk", pairs.Uid());
        // (before lx, a new no took every line off even with lk. After a partial no, lx goes away with the refused line)
        if(denies && except.Count == 0) accepts &= remote.Leashes.LeashDeniesMe && remote.Leashes.LeashAcceptsMe;
        if(accepts && !remote.Leashes.LeashAcceptsMe) Log.Information($"[leash] {APair(remote.Uid)} accepted your leash");
        remote.Leashes.LeashAcceptsMe = accepts;
        if(accepts && remote.Owner != 0 && leashWaitSaid.Count > 0)
            foreach(var line in leashes.Lines)
                if(around.RemoteFor(line.Actor) == remote && TakesMine(remote, line) && leashWaitSaid.Remove(line))
                    Say($"[Slappy & Grabby] {around.NameOf(line.Actor)} accepted your leash.");
        if(denies && !remote.Leashes.LeashDeniesMe && remote.Owner != 0) {
            // they said no: your leash comes off them
            Log.Information($"[leash] {APair(remote.Uid)} denied your leash - taking it off");
            foreach(var line in leashes.Lines.ToList())
                if(around.RemoteFor(line.Actor) == remote && !TakesMine(remote, line)) {
                    Say($"[Slappy & Grabby] {around.NameOf(line.Actor)} said no to your leash.");
                    leashes.TakeOff(line);
                }
        }
        remote.Leashes.LeashDeniesMe = denies;
    }

    /// <summary>Every frame: who's asking (a pair's leash on you, not accepted yet), "once" ending as it comes off, the prompt.</summary>
    internal void UpdateLeashConsent() {
        if(leashWaitSaid.Count > 0) leashWaitSaid.RemoveWhere(line => !leashes.Lines.Contains(line));
        if(Objects.LocalPlayer is not { } self) { EndLeashAsk(); return; }
        // (clipped on again right after they said no: off again)
        for(var i = leashes.Lines.Count - 1; i >= 0; i--)
            if(leashes.Lines[i] is var line && around.RemoteFor(line.Actor) is { Leashes.LeashDeniesMe: true } remote && !TakesMine(remote, line)) {
                Say($"[Slappy & Grabby] {around.NameOf(line.Actor)} said no to your leash a moment ago.");
                leashes.TakeOff(line);
            }
        CheckLeashRequests(Presence.MyIdent());
    }

    private void EndLeashAsk() => leashAsking = string.Empty;

    private void CheckLeashRequests(string mine) {
        var now = DateTime.UtcNow;
        string? asking = null;
        foreach(var remote in remotes.Values) {
            if(!LeashNeedsAnswer(remote, mine, now)) continue;
            asking ??= remote.Uid;
            if(remote.Uid == leashAsking) asking = remote.Uid;   // (the one already asked about stays)
        }
        leashAsking = asking ?? string.Empty;
        KeepLewdOnce(mine);
        if(leashAsking.Length > 0) DrawLeashPrompt(mine);
    }

    private bool LeashNeedsAnswer(RemotePlayer remote, string mine, DateTime now) {
        var uid = remote.Uid;
        var open = false;
        var lewd = false;
        if(remote.Owner != 0 && mine.Length > 0)
            foreach(var w in remote.Leashes.WantedLeashes) {
                if(w.To != mine) continue;
                (w.Balloon ? balloonOnAt : leashOnAt)[uid] = now;
                lewd |= LeashLewd(w);
                open |= !IAcceptLeash(uid, w);
            }
        // (accepted once: over once it's been off a couple of seconds)
        if(leashOnce.Contains(uid) && (!leashOnAt.TryGetValue(uid, out var on) || (now - on).TotalSeconds > 2)) leashOnce.Remove(uid);
        if(leash18Once.Contains(uid) && (!leashOnce.Contains(uid) || !OnceOn('L', uid, lewd))) leash18Once.Remove(uid);
        if(balloonOnce.Contains(uid) && (!balloonOnAt.TryGetValue(uid, out var up) || (now - up).TotalSeconds > 2)) balloonOnce.Remove(uid);
        return open && !LeashCrossed(uid) && !(leashDenied.TryGetValue(uid, out var until) && until > now);
    }

    private void KeepLewdOnce(string mine) {
        // (a leash doesn't keep an 18+ carry going)
        foreach(var uid in lewdOnce) if(!OnceOn('l', uid, remotes.TryGetValue(uid, out var r) && mine.Length > 0 && r.Carry.Has(mine))) lewdOnce.Remove(uid);
    }

    private void DrawLeashPrompt(string mine) {
        if(!remotes.TryGetValue(leashAsking, out var remote) || remote.Owner == 0) return;
        var name = around.NameOf(remote.Owner);
        if(remote.Leashes.WantedLeashes.FirstOrDefault(w => w.To == mine && !IAcceptLeash(remote.Uid, w)) is not { } asked) return;
        var what = LeashTypeName(asked.Skin).ToLowerInvariant();
        var balloon = asked.Balloon;   // (a balloon: asked as carrying is - Carry's tick, Carry's auto-deny)
        var lewd = LeashLewd(asked);
        if((balloon ? config.AutoDenyCarry && !config.DefCarryOk : config.AutoDenyLeash && !config.DefLeashOk) || lewd && config.AutoDenyDps && !config.DefDpsOk) {   // (18+: as carrying upside down)
            DenyConsent(ConsentKind.Leash, leashAsking);
            if(LoggingOn) Log.Information($"[leash] {around.Who(remote)}: denied (auto)");
            EndLeashAsk();
            return;
        }
        if(lewd) what += asked.Crotch ? " at your crotch (18+)" : " (18+)";
        var message = balloon ? "wants to make you their balloon - floating above their hand on a string, walked along after them."
            : $"wants to put you on their {what} - on it they walk your character.";
        var answer = ConsentPrompt("leash", remote, name, message);
        if(answer == ConsentChoice.Pending) return;
        RecordConsent(balloon ? ConsentKind.Balloon : lewd ? ConsentKind.Leash18 : ConsentKind.Leash, answer, leashAsking, name);
        if(answer == ConsentChoice.Always) Log.Information($"[leash] {around.Who(remote)}: accepted always");
        else if(answer == ConsentChoice.Once) Log.Information($"[leash] {around.Who(remote)}: accepted once");
        else Log.Information($"[leash] {around.Who(remote)}: denied");
        EndLeashAsk();
    }

    /// <summary>True while waiting for a pair, even if the message was already shown.</summary>
    internal bool SayLeashWaiting(LeashLine line) {
        if(around.RemoteFor(line.Actor) == null || LeashAcceptedBy(line)) return false;
        if(leashWaitSaid.Add(line)) Say($"[Slappy & Grabby] asked {around.NameOf(line.Actor)} - waiting for them to accept your leash.");
        return true;
    }
}
