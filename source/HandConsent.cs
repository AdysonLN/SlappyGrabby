using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Accept Once lasts until your hands part. Always Accept saves your choice only, not theirs.
// Deny releases the hand and blocks another request for a little while.
// Each side sends who it accepts ("hk") and who it just denied ("hn") with its hands.
internal sealed partial class Consents {
    private static readonly Dictionary<string, string> consentTips = new() {
        ["Hands"] = "Hand holding.\nTicked: they can take your hand and walk with you without asking.\nUnticked: you get asked each time.",
        ["Leash"] = "Leash.\nTicked: they can put you on their leash without asking.\nUnticked: you get asked each time.",
        ["Carry"] = "Carry - and being dragged along by your tail.\nTicked: they can pick you up and carry you, or drag you along by your tail, without asking.\nUnticked: you get asked each time.",
        ["18+"] = "Allows upside-down carrying and crotch, nipple, plug and ring leashes without a second question.\nThey still need your permission for Carry or Leash. Allowing DPS also covers these 18+ options.",
        ["Kiss"] = "Kissing.\nTicked: they can kiss you without asking.\nUnticked: you get asked first - Accept Once, Always Accept or Deny.",
        ["Undress"] = "Undress.\nTicked: with a hand on you, their undress key takes that piece of your outfit off without asking.\nUnticked: you get asked first.\nIt happens in your own game through Glamourer; /slappy redress puts everything back.",
        ["DPS"] = "DPS.\nTicked: they can start DPS with you without asking.\nUnticked: you get asked each time.",
        ["Touch"] = "Touch.\nTicked: their grabs and slaps can land on you.\nUnticked: they can't grab or slap you at all, on anyone's screen.\nHand holding has its own setting.",
    };

    internal static void ConsentTip(string which) {
        if(ImGui.IsItemHovered() && consentTips.TryGetValue(which, out var text)) PluginTip.Text(text);
    }

    private readonly HashSet<string> handsOnce = new();                     // accepted once - till the hands part
    private readonly Dictionary<string, DateTime> handsDenied = new();      // denied - not asked again till then
    private readonly Dictionary<string, DateTime> handsJoinedAt = new();    // (hands last joined, for "once")
    private string handsAsking = string.Empty;                              // the pair being asked about now
    private readonly Dictionary<string, DateTime> handsUnticked = new();    // (whitelist ticks you took off - they're told, a while)

    private bool HandsWhitelisted(string uid) => ConsentFor(uid, static p => p.HandsOk, static a => a.HandsOk, config.DefHandsOk);

    /// <summary>You accept walking hand in hand with this pair (always, or this once).</summary>
    internal bool IAcceptHands(string uid) => HandsWhitelisted(uid) || handsOnce.Contains(uid);

    internal void HandsUnticked(string uid) => handsUnticked[uid] = DateTime.UtcNow;
    internal void EndHandsAsk() => handsAsking = string.Empty;
    internal bool HandsToldNo(string uid, DateTime now) => handsDenied.TryGetValue(uid, out var until) && until > now;

    internal void TrackHands(string uid, bool together, bool requested, DateTime now, ref string? asking) {
        if(together) handsJoinedAt[uid] = now;
        // (accepted once: over once the hands have been apart a couple of seconds)
        else if(handsOnce.Contains(uid) && handsJoinedAt.TryGetValue(uid, out var joined) && (now - joined).TotalSeconds > 2)
            handsOnce.Remove(uid);
        if(!requested || IAcceptHands(uid) || HandsToldNo(uid, now)) return;
        if(asking == null || uid == handsAsking) asking = uid;   // (the one already asked about stays)
    }

    /// <summary>Walking hand in hand with this pair is agreed: BOTH of you said yes. Whoever asks says yes by asking - taking
    /// the other's hand, or the hold hands key on them - so only the one asked gets the prompt (unless whitelisted).</summary>
    internal bool HandsAgreed(RemotePlayer remote) =>
        (IAcceptHands(remote.Uid) || around.IAskHands(remote)) && (remote.Consent.AcceptsMe || TheyAskHands(remote));

    /// <summary>This pair is asking you: their hand on yours, or their hold hands key on you.</summary>
    private bool TheyAskHands(RemotePlayer remote) =>
        remote.Owner != 0 && (remote.Consent.AsksHands || (Objects.LocalPlayer is { } self && HoldsMyHandOnly(remote, self.Address)));

    internal bool HandsAgreedWith(nint actor) => around.RemoteFor(actor) is { } remote && HandsAgreed(remote);

    // (far too many people about for all of it to fit into one message: only what's about those right by you - or nothing went at all, a no neither)
    // (whoever has you on their leash: always - not said, it would come off you)
    internal bool ConsentSaid(RemotePlayer remote, int without) => without < StateOut.FarYes || (Objects.LocalPlayer is { } self && remote.Leashes.LeashLines.Exists(l => l.Actor == self.Address)) || (SelfActor() is { } me && Root(me.Address, out var here, out _, out _) && Root(remote.Owner, out var there, out _, out _) && Vector3.DistanceSquared(here, there) < 64);

    internal void WriteHandUnticks(StringBuilder text, DateTime now) {
        var unticked = new StateList(text, "hx");
        var count = 0;
        foreach(var (uid, at) in handsUnticked) {
            if((now - at).TotalMinutes >= 10 || HandsWhitelisted(uid)) continue;
            unticked.Name(uid);
            if(++count == 20) break;
        }
        unticked.End();
    }

    internal void WriteHandDenials(StringBuilder text, DateTime now) {
        var denied = new StateList(text, "hn");
        foreach(var (uid, till) in handsDenied) if(till > now) denied.Name(uid);
        denied.End();
    }

    // ---- their Touch tick off for you: your hands and slaps don't land on them at all - not on your side, not on
    // anyone's (hand holding has its own asking). Sent: whom you've got it off for ("tx").
    internal bool TouchRefused(nint actor) {
        var real = around.PairOfCopy(actor) is var r and not 0 ? r : actor;
        return around.RemoteFor(real) is { } theirs && Presence.MyIdent() is { Length: > 0 } mine && theirs.Consent.Refuses(mine);
    }

    /// <summary>Their hair (or yours) set not to be grabbed: no hand lands on it.</summary>
    internal bool HairRefused(nint actor) {
        var real = around.PairOfCopy(actor) is var r and not 0 ? r : actor;
        if(Objects.LocalPlayer is { } self) {
            if(self.Address == real) return config.HairOff;
            // (your GPose actor: you too - as FindTargets tells it)
            if(Client.IsGPosing)
                foreach(var obj in Objects)
                    if(obj.Address == real) {
                        if(Presence.IsCopyOf(obj, self)) return config.HairOff;
                        break;
                    }
        }
        return around.RemoteFor(real) is { Grabs.HairOff: true };
    }

    // ("*": everyone, but those in "txo" - when that's the shorter list. An older version reads the first 16 names: whose hand is on you, first)
    internal string TouchState() {
        List<(bool On, string Ident)>? no = null;
        List<string>? yes = null;
        var self = SelfActor()?.Address ?? 0;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || around.IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            if(PairTouchAllowed(remote.Uid)) { (yes ??= new()).Add(ident); continue; }
            var mine = Presence.MyIdent();
            (no ??= new()).Add((self != 0 && Array.Exists(remote.Grabs.Wanted, w => w != null && w.To == mine), ident));
        }
        if(no == null) return string.Empty;
        no.Sort((a, b) => a.On != b.On ? b.On.CompareTo(a.On) : string.CompareOrdinal(a.Ident, b.Ident));
        static string List(IEnumerable<string> names) => string.Join(',', names.Select(i => $"\"{i}\""));
        if(no.Count <= 16 || no.Count <= (yes?.Count ?? 0) + 16) return ",\"tx\":[" + List(no.Select(n => n.Ident).Take(TouchNames)) + "]";
        yes?.Sort(string.CompareOrdinal);
        return ",\"tx\":[" + List(no.Select(n => n.Ident).Take(15).Append("*")) + "]" + (yes == null ? string.Empty : ",\"txo\":[" + List(yes.Take(TouchNames)) + "]");
    }
    private const int TouchNames = 120;

    internal void ReceiveTouch(RemotePlayer remote, JsonElement d) {
        static void Names(JsonElement d, string name, HashSet<string> into) {
            into.Clear();
            if(!d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach(var one in list.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } who && into.Count < TouchNames) into.Add(who);
        }
        Names(d, "tx", remote.Consent.TouchDenies);
        Names(d, "txo", remote.Consent.TouchAllows);
    }

    internal void DrawHandsPrompt(string? asking) {
        handsAsking = asking ?? string.Empty;
        if(handsAsking.Length == 0 || !remotes.TryGetValue(handsAsking, out var remote) || remote.Owner == 0) return;
        var name = around.NameOf(remote.Owner);
        // (auto deny: said no to at once - nothing shown)
        if(config.AutoDenyHands && !config.DefHandsOk) {
            DenyConsent(ConsentKind.Hands, handsAsking);
            around.ReleaseHandsOn(remote.Owner);
            if(LoggingOn) Log.Trace("hands", $"{around.Who(remote)}: denied (auto)");
            EndHandsAsk();
            return;
        }
        var message = "wants to hold hands with you.";
        var answer = ConsentPrompt("hands", remote, name, message);
        if(answer == ConsentChoice.Pending) return;
        RecordConsent(ConsentKind.Hands, answer, handsAsking, name);
        if(answer == ConsentChoice.Deny) {
            around.ReleaseHandsOn(remote.Owner);   // (and yours on theirs, if any)
            Log.Trace("hands", $"{around.Who(remote)}: denied");
        } else if(answer == ConsentChoice.Always) Log.Trace("hands", $"{around.Who(remote)}: accepted always");
        else Log.Trace("hands", $"{around.Who(remote)}: accepted once");
        EndHandsAsk();
    }

}
