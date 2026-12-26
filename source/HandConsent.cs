using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace GrabbySlappy;

// Accept Once lasts until your hands part. Always Accept saves your choice only, not theirs.
// Deny releases the hand and blocks another request for a little while.
// Each side sends who it accepts ("hk") and who it just denied ("hn") with its hands.
public sealed partial class Plugin {
    private static readonly Dictionary<string, string> consentTips = new() {
        ["Hands"] = "Hand holding.\nTicked: they can take your hand and walk with you without asking.\nUnticked: you get asked each time.",
        ["Leash"] = "Leash.\nTicked: they can put you on their leash without asking.\nUnticked: you get asked each time.",
        ["Carry"] = "Carry - and being dragged along by your tail.\nTicked: they can pick you up and carry you, or drag you along by your tail, without asking.\nUnticked: you get asked each time.",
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
    private bool IAcceptHands(string uid) => HandsWhitelisted(uid) || handsOnce.Contains(uid);

    /// <summary>Walking hand in hand with this pair is agreed: BOTH of you said yes. Whoever asks says yes by asking - taking
    /// the other's hand, or the hold hands key on them - so only the one asked gets the prompt (unless whitelisted).</summary>
    private bool HandsAgreed(RemotePlayer remote) =>
        (IAcceptHands(remote.Uid) || IAskHands(remote)) && (remote.Consent.AcceptsMe || TheyAskHands(remote));

    /// <summary>You're asking this pair: your hand on theirs, or your hold hands key on them.</summary>
    private bool IAskHands(RemotePlayer remote) {
        if(remote.Owner == 0) return false;
        if(IHoldHandOf(remote.Owner)) return true;
        return holdHandsDown && holdHandsWith != 0 && RemoteFor(holdHandsWith) == remote;
    }

    /// <summary>This pair is asking you: their hand on yours, or their hold hands key on you.</summary>
    private bool TheyAskHands(RemotePlayer remote) =>
        remote.Owner != 0 && (remote.Consent.AsksHands || (Objects.LocalPlayer is { } self && HoldsMyHandOnly(remote, self.Address)));

    private bool HandsAgreedWith(nint actor) => RemoteFor(actor) is { } remote && HandsAgreed(remote);

    // (far too many people about for all of it to fit into one message: only what's about those right by you - or nothing went at all, a no neither)
    // (whoever has you on their leash: always - not said, it would come off you)
    private bool ConsentSaid(RemotePlayer remote, int without) => without < StateOut.FarYes || (Objects.LocalPlayer is { } self && remote.Leashes.LeashLines.Exists(l => l.Actor == self.Address)) || (SelfActor() is { } me && Root(me.Address, out var here, out _, out _) && Root(remote.Owner, out var there, out _, out _) && Vector3.DistanceSquared(here, there) < 64);

    /// <summary>Added to your hands' state: who you accept, who you just denied (pairs around only - it's kept short).</summary>
    private void HandConsentState(StringBuilder text, int without) {
        var accepted = new StateList(text, "hk");
        foreach(var r in remotes.Values) if(r.Owner != 0 && IAcceptHands(r.Uid) && ConsentSaid(r, without)) accepted.Name(r.Uid);
        accepted.End();
        // (your whitelisted pairs here - the ones who get this; not being in it is unticking. Not the rest: who else you
        // whitelisted isn't theirs to know)
        Span<char> zone = stackalloc char[32];
        var length = 0;
        if(lastHere.Length > 0 && Objects.LocalPlayer is { } me) zone.TryWrite(CultureInfo.InvariantCulture, $"{me.CurrentWorld.RowId}:{Client.TerritoryType}", out length);
        var always = new StateList(text, "ha");
        var count = 0;
        foreach(var p in config.SyncPairs) {
            if(!p.HandsOk || !syncPeers.TryGetValue(p.Uid, out var peer) || !peer.Online || !zone[..length].SequenceEqual(peer.Zone)) continue;
            always.Name(p.Uid);
            if(++count == 40) break;
        }
        always.End();
        var now = DateTime.UtcNow;
        var unticked = new StateList(text, "hx");
        count = 0;
        foreach(var (uid, at) in handsUnticked) {
            if((now - at).TotalMinutes >= 10 || HandsWhitelisted(uid)) continue;
            unticked.Name(uid);
            if(++count == 20) break;
        }
        unticked.End();
        // (the hold hands key on a pair not agreed yet: asking them - their prompt comes up)
        if(holdHandsDown && holdHandsWith != 0 && RemoteFor(holdHandsWith) is { } asked && !HandsAgreed(asked))
            text.Append(",\"hq\":[\"").Append(asked.Uid).Append("\"]");
        var denied = new StateList(text, "hn");
        foreach(var (uid, till) in handsDenied) if(till > now) denied.Name(uid);
        denied.End();
    }

    private void ReceiveHandConsent(RemotePlayer remote, JsonElement d) {
        static bool Lists(JsonElement d, string name, string uid) {
            if(uid.Length == 0 || !d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return false;
            foreach(var e in list.EnumerateArray()) if(e.ValueKind == JsonValueKind.String && e.GetString() == uid) return true;
            return false;
        }
        var accepts = Lists(d, "hk", syncUid);
        if(accepts && !remote.Consent.AcceptsMe) Log.Event("hands", $"{APair(remote.Uid)} accepted holding hands with you");
        remote.Consent.AcceptsMe = accepts;
        // they tick you (Always Accept): that's their yes only - yours is still asked (the prompt). They untick you: theirs only
        // as well - what you've ticked for them is yours to untick
        var always = Lists(d, "ha", syncUid);
        remote.Consent.AlwaysMe = always;
        remote.Consent.HeardConsent = true;
        var denies = Lists(d, "hn", syncUid);
        if(denies && !remote.Consent.DeniesMe) {
            // they said no: your hand on theirs lets go
            Log.Event("hands", $"{APair(remote.Uid)} denied holding hands - letting go");
            if(remote.Owner != 0) {
                ReleaseHandsOn(remote.Owner);
                // (your hold hands key asking them: off)
                var real = PairOfCopy(remote.Owner) is var r and not 0 ? r : remote.Owner;
                if(holdHandsWith == real) { holdHandsMode.On = false; holdHandsWith = 0; Say($"[Slappy & Grabby] {NameOf(real)} said no to holding hands."); }
            }
        }
        remote.Consent.DeniesMe = denies;
        remote.Consent.HandDenies.Clear();
        if(d.TryGetProperty("hn", out var no) && no.ValueKind == JsonValueKind.Array)
            foreach(var e in no.EnumerateArray()) if(remote.Consent.HandDenies.Count < 100 && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 and <= 32 } one) remote.Consent.HandDenies.Add(one);
        remote.Consent.AsksHands = Lists(d, "hq", syncUid);   // (their hold hands key on you)
    }

    // ---- their Touch tick off for you: your hands and slaps don't land on them at all - not on your side, not on
    // anyone's (hand holding has its own asking). Sent: whom you've got it off for ("tx").
    private bool TouchRefused(nint actor) {
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
        return RemoteFor(real) is { } theirs && MyIdent() is { Length: > 0 } mine && theirs.Consent.Refuses(mine);
    }

    /// <summary>Their hair (or yours) set not to be grabbed: no hand lands on it.</summary>
    private bool HairRefused(nint actor) {
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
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
        return RemoteFor(real) is { Grabs.HairOff: true };
    }

    // ("*": everyone, but those in "txo" - when that's the shorter list. An older version reads the first 16 names: whose hand is on you, first)
    private string TouchState() {
        List<(bool On, string Ident)>? no = null;
        List<string>? yes = null;
        var self = SelfActor()?.Address ?? 0;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0 || IdentOf(remote.Owner) is not { Length: > 0 } ident) continue;
            if(PairTouchAllowed(remote.Uid)) { (yes ??= new()).Add(ident); continue; }
            var mine = MyIdent();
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

    private void ReceiveTouch(RemotePlayer remote, JsonElement d) {
        static void Names(JsonElement d, string name, HashSet<string> into) {
            into.Clear();
            if(!d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach(var one in list.EnumerateArray())
                if(one.ValueKind == JsonValueKind.String && one.GetString() is { Length: > 0 and <= 96 } who && into.Count < TouchNames) into.Add(who);
        }
        Names(d, "tx", remote.Consent.TouchDenies);
        Names(d, "txo", remote.Consent.TouchAllows);
    }

    /// <summary>A hand of yours on someone who's turned it off meanwhile (or their hair, set not to be grabbed): let go. The same with someone who's passed
    /// out, where nobody's hand goes then - and with someone who isn't a pair of yours any more.</summary>
    private void UpdateTouchRefused() {
        bool Refused(nint actor, int zone) => TouchRefused(actor) || (ZoneDef.All[zone].Kind == ZoneKind.Hair && HairRefused(actor)) || (LalaOff(ZoneDef.All[zone].Kind) && PassedOut.Is(actor));
        if(!Client.IsGPosing && !StrangersTest)
            foreach(var hold in hands) {
                if(hold is not { Releasing: false }) continue;
                if(hold.Actor == (SelfActor()?.Address ?? 0) || LocalOne(hold.Actor) || !IsPlayer(hold.Actor) || IsPair(hold.Actor)) { hold.Unpaired = -1; continue; }
                if(hold.Unpaired < 0) hold.Unpaired = clock.Elapsed.TotalSeconds;
                else if(clock.Elapsed.TotalSeconds - hold.Unpaired > 8) hold.LetGo(HandRelease.Refused);
            }
        foreach(var hold in hands) {
            if(hold is not { Releasing: false } || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand || !Refused(hold.Actor, hold.Zone)) continue;
            hold.LetGo(HandRelease.Refused);
        }
        if(press is { } pressed && ZoneDef.All[pressed.Target.Zone].Kind != ZoneKind.Hand && Refused(pressed.Target.Actor, pressed.Target.Zone)) Release(clock.Elapsed.TotalSeconds);
    }

    private double handNoSaidAt = -100;
    private void ReleaseHandsOn(nint actor) {
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
        var copy = PairCopyOf(real);
        for(var s = 0; s < holds.Parked.Length; s++)
            if(holds.Parked[s] is { } p && (p.Actor == real || (copy != 0 && p.Actor == copy))) holds.ForgetParked(s);
        foreach(var h in hands)
            if(h is { Releasing: false } && ZoneDef.All[h.Zone].Kind == ZoneKind.Hand && (h.Actor == real || (copy != 0 && h.Actor == copy)))
                h.LetGo(HandRelease.HandsParted);
    }

    /// <summary>Every frame: who's asking (a pair's hand on yours, not agreed yet), "once" ending as hands part, the prompt.</summary>
    private void UpdateHandConsent() {
        if(Objects.LocalPlayer is not { } self) { handsAsking = string.Empty; return; }
        var now = DateTime.UtcNow;
        string? asking = null;
        foreach(var remote in remotes.Values) {
            if(remote.Owner == 0) continue;
            // (they've just said no, and your hand's on theirs again: off again)
            if(remote.Consent.DeniesMe && IHoldHandOf(remote.Owner)) {
                ReleaseHandsOn(remote.Owner);
                // (the key still held: not taken again and again, and told once)
                if(RemoteFor(holdHandsWith) == remote) { holdHandsMode.On = false; holdHandsWith = 0; }
                if(clock.Elapsed.TotalSeconds - handNoSaidAt > 5) Say($"[Slappy & Grabby] {NameOf(remote.Owner)} said no to holding hands a moment ago.");
                handNoSaidAt = clock.Elapsed.TotalSeconds;
            }
            var theirsOnMine = HoldsMyHandOnly(remote, self.Address);   // (a hand - their leash on you is asked about on its own: LeashConsent.cs)
            if(theirsOnMine || IHoldHandOf(remote.Owner)) handsJoinedAt[remote.Uid] = now;
            // (accepted once: over once the hands have been apart a couple of seconds)
            if(handsOnce.Contains(remote.Uid) && handsJoinedAt.TryGetValue(remote.Uid, out var joined) && (now - joined).TotalSeconds > 2)
                handsOnce.Remove(remote.Uid);
            if(!(theirsOnMine || remote.Consent.AsksHands) || IAcceptHands(remote.Uid)) continue;   // (asked and not said yes yet: the prompt)
            if(handsDenied.TryGetValue(remote.Uid, out var until) && until > now) continue;
            asking ??= remote.Uid;
            if(remote.Uid == handsAsking) asking = remote.Uid;   // (the one already asked about stays)
        }
        handsAsking = asking ?? string.Empty;
        if(handsAsking.Length > 0) DrawHandsPrompt();
    }

    private void DrawHandsPrompt() {
        if(!remotes.TryGetValue(handsAsking, out var remote) || remote.Owner == 0) return;
        var name = NameOf(remote.Owner);
        // (auto deny: said no to at once - nothing shown)
        if(config.AutoDenyHands && !config.DefHandsOk) {
            handsDenied[handsAsking] = DateTime.UtcNow.AddSeconds(15);
            ReleaseHandsOn(remote.Owner);
            if(LoggingOn) Log.Trace("hands", $"{Who(remote)}: denied (auto)");
            handsAsking = string.Empty;
            return;
        }
        var message = "wants to hold hands with you.";
        var answer = ConsentPrompt("hands", remote, name, message);
        if(answer == ConsentChoice.Always) {
            // (a pair: its Hands tick; an auto pair: theirs - in the Auto-Pairs list)
            if(config.SyncPairs.FirstOrDefault(p => p.Uid == handsAsking) is { } pair) pair.HandsOk = true;
            else if(AutoPrefMakeForUid(handsAsking, name) is { } auto) { auto.HandsOk = true; auto.Own |= OwnHands; }
            else handsOnce.Add(handsAsking);
            Save();
            Log.Trace("hands", $"{Who(remote)}: accepted always");
            handsAsking = string.Empty;
        }
        if(answer == ConsentChoice.Once) {
            handsOnce.Add(handsAsking);
            handsJoinedAt[handsAsking] = DateTime.UtcNow;
            Log.Trace("hands", $"{Who(remote)}: accepted once");
            handsAsking = string.Empty;
        }
        if(answer == ConsentChoice.Deny) {
            handsDenied[handsAsking] = DateTime.UtcNow.AddSeconds(15);
            ReleaseHandsOn(remote.Owner);   // (and yours on theirs, if any)
            Log.Trace("hands", $"{Who(remote)}: denied");
            handsAsking = string.Empty;
        }
    }

    private string NameOf(nint actor) {
        var real = PairOfCopy(actor) is var r and not 0 ? r : actor;
        foreach(var obj in Objects) if(obj.Address == real) return obj.Name.TextValue;
        return "Someone";
    }
}
