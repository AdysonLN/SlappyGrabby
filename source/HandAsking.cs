using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>Holding hands with a pair is asked for: what the two of you tell each other about it, and your hands going off whoever doesn't want them
/// (any more). What you said yes to is the Consents'.</summary>
internal sealed class HandAsking(Settings config, Pairs pairs, PairRoster roster, Holds holds, HoldHandsKey holdHandsKey, Leading leading, Leading.People people,
    Leashes leashes, Carrying carrying, TailDrag tailDrag, Grabbing grabbing, Actors ownActors, Consents consents, Func<bool> saidHere) {
    private HandSlots hands => holds.ActingNow.Hands;
    private double handNoSaidAt = -100;

    /// <summary>You're asking this pair: your hand on theirs, or your hold hands key on them.</summary>
    internal bool IAsk(RemotePlayer remote) {
        if(remote.Owner == 0) return false;
        if(leading.IHoldHandOf(remote.Owner)) return true;
        return holdHandsKey.Down && holdHandsKey.With != 0 && pairs.For(holdHandsKey.With) == remote;
    }

    /// <summary>Added to your hands' state: who you accept, who you just denied (pairs around only - it's kept short).</summary>
    internal void State(StringBuilder text, int without) {
        var accepted = new StateList(text, "hk");
        foreach(var r in pairs.All) if(r.Owner != 0 && consents.IAcceptHands(r.Uid) && consents.ConsentSaid(r, without)) accepted.Name(r.Uid);
        accepted.End();
        // (your whitelisted pairs here - the ones who get this; not being in it is unticking. Not the rest: who else you
        // whitelisted isn't theirs to know)
        Span<char> zone = stackalloc char[32];
        var length = 0;
        if(saidHere() && Objects.LocalPlayer is { } me) zone.TryWrite(CultureInfo.InvariantCulture, $"{me.CurrentWorld.RowId}:{Client.TerritoryType}", out length);
        var always = new StateList(text, "ha");
        var count = 0;
        foreach(var p in config.SyncPairs) {
            if(!p.HandsOk || !roster.Peers.TryGetValue(p.Uid, out var peer) || !peer.Online || !zone[..length].SequenceEqual(peer.Zone)) continue;
            always.Name(p.Uid);
            if(++count == 40) break;
        }
        always.End();
        var now = DateTime.UtcNow;
        consents.WriteHandUnticks(text, now);
        // (the hold hands key on a pair not agreed yet: asking them - their prompt comes up)
        if(holdHandsKey.Down && holdHandsKey.With != 0 && pairs.For(holdHandsKey.With) is { } asked && !consents.HandsAgreed(asked))
            text.Append(",\"hq\":[\"").Append(asked.Uid).Append("\"]");
        consents.WriteHandDenials(text, now);
    }

    internal void Receive(RemotePlayer remote, JsonElement d) {
        static bool Lists(JsonElement d, string name, string uid) {
            if(uid.Length == 0 || !d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return false;
            foreach(var e in list.EnumerateArray()) if(e.ValueKind == JsonValueKind.String && e.GetString() == uid) return true;
            return false;
        }
        static void Codes(JsonElement d, string name, HashSet<string> into) {
            into.Clear();
            if(!d.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return;
            foreach(var e in list.EnumerateArray()) if(into.Count < 100 && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 and <= 32 } one) into.Add(one);
        }
        var accepts = Lists(d, "hk", roster.Uid);
        if(accepts && !remote.Consent.AcceptsMe) Log.Event("hands", $"{APair(remote.Uid)} accepted holding hands with you");
        remote.Consent.AcceptsMe = accepts;
        // they tick you (Always Accept): that's their yes only - yours is still asked (the prompt). They untick you: theirs only
        // as well - what you've ticked for them is yours to untick
        var always = Lists(d, "ha", roster.Uid);
        remote.Consent.AlwaysMe = always;
        remote.Consent.HeardConsent = true;
        var denies = Lists(d, "hn", roster.Uid);
        if(denies && !remote.Consent.DeniesMe) {
            // they said no: your hand on theirs lets go
            Log.Event("hands", $"{APair(remote.Uid)} denied holding hands - letting go");
            if(remote.Owner != 0) {
                holdHandsKey.LetGoOf(remote.Owner);
                // (your hold hands key asking them: off)
                var real = pairs.RealOf(remote.Owner);
                if(holdHandsKey.Stop(real)) Say($"[Slappy & Grabby] {pairs.NameOf(real)} declined to hold hands.");
            }
        }
        remote.Consent.DeniesMe = denies;
        Codes(d, "hn", remote.Consent.HandDenies);
        Codes(d, "hk", remote.Consent.HandAccepts);
        remote.Consent.AsksHands = Lists(d, "hq", roster.Uid);   // (their hold hands key on you)
    }

    /// <summary>They pressed "let go of everything": your hands on them let go.</summary>
    internal void ReceiveLetGo(RemotePlayer remote, JsonElement d) {
        var letGo = Int(d, "lg", -1);
        if(letGo >= 0) {
            if(remote.Grabs.LetGoCount >= 0 && letGo > remote.Grabs.LetGoCount && remote.Owner != 0) {
                holdHandsKey.LetGoOf(remote.Owner, all: true);
                // (your hold hands key on toggle, holding hands with them: off too)
                var real = pairs.RealOf(remote.Owner);
                if(grabbing.PressedPart is { } pressed && pairs.RealOf(pressed.Actor) == real) grabbing.Release(clock.Elapsed.TotalSeconds);
                holdHandsKey.Stop(real);
                // (on your leash: they slipped off it)
                foreach(var line in leashes.Mine.ToList())
                    if(pairs.For(line.Actor) == remote) {
                        Say($"[Slappy & Grabby] {pairs.NameOf(line.Actor)} let go of everything - off your leash.");
                        leashes.TakeOff(line, quiet: true);
                    }
                Log.Event("let go", $"{APair(remote.Uid)} let go of everything - your hands on them let go");
            }
            remote.Grabs.LetGoCount = letGo;
        }
    }

    /// <summary>A hand of yours on someone who's turned it off meanwhile (or their hair, set not to be grabbed): let go. The same with someone who's passed
    /// out, where nobody's hand goes then - and with someone who isn't a pair of yours any more.</summary>
    internal void LetGoOfRefused() {
        bool Refused(nint actor, int zone) => consents.Touch.TouchRefused(actor) || (ZoneDef.All[zone].Kind == ZoneKind.Hair && consents.HairRefused(actor)) || (LalaOff(ZoneDef.All[zone].Kind) && PassedOut.Is(actor));
        if(!Client.IsGPosing && !people.DevKey.StrangersTest)
            foreach(var hold in hands) {
                if(hold is not { Releasing: false }) continue;
                if(hold.Actor == (SelfActor()?.Address ?? 0) || ownActors.IsLocal(hold.Actor) || !pairs.IsPlayer(hold.Actor) || roster.IsPair(hold.Actor)) { hold.Unpaired = -1; continue; }
                if(hold.Unpaired < 0) hold.Unpaired = clock.Elapsed.TotalSeconds;
                else if(clock.Elapsed.TotalSeconds - hold.Unpaired > 8) hold.LetGo(HandRelease.Refused);
            }
        foreach(var hold in hands) {
            if(hold is not { Releasing: false } || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand || !Refused(hold.Actor, hold.Zone)) continue;
            hold.LetGo(HandRelease.Refused);
        }
        if(grabbing.PressedPart is { } pressed && ZoneDef.All[pressed.Zone].Kind != ZoneKind.Hand && Refused(pressed.Actor, pressed.Zone)) grabbing.Release(clock.Elapsed.TotalSeconds);
    }

    /// <summary>Every frame, once your hands have taken hold: one on a pair's hand isn't shown before they've agreed. (In GPose it's your own picture.)</summary>
    internal void WaitForYes() {
        var self = SelfActor()?.Address ?? 0;
        foreach(var hold in hands)
            if(hold is { Releasing: false, Leash: false } && hold.Actor != self && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand) hold.AwaitsYes(!Client.IsGPosing && consents.HandWaits(hold));
    }

    /// <summary>Every frame: who's asking (a pair's hand on yours, not agreed yet), "once" ending as hands part, the prompt.</summary>
    internal void Update() {
        if(Objects.LocalPlayer is not { } self) { consents.EndHandsAsk(); return; }
        var now = DateTime.UtcNow;
        string? asking = null;
        foreach(var remote in pairs.All) {
            if(remote.Owner == 0) continue;
            // (they've just said no, and your hand's on theirs again: off again)
            if(remote.Consent.DeniesMe && leading.IHoldHandOf(remote.Owner)) {
                holdHandsKey.LetGoOf(remote.Owner);
                // (the key still held: not taken again and again, and told once)
                if(pairs.For(holdHandsKey.With) == remote) holdHandsKey.Stop(holdHandsKey.With);
                if(clock.Elapsed.TotalSeconds - handNoSaidAt > 5) Say($"[Slappy & Grabby] {pairs.NameOf(remote.Owner)} said no to holding hands a moment ago.");
                handNoSaidAt = clock.Elapsed.TotalSeconds;
            }
            var theirsOnMine = HoldsMyHandOnly(remote, self.Address);   // (a hand - their leash on you is asked about on its own: LeashConsent.cs)
            consents.TrackHands(remote.Uid, theirsOnMine || leading.IHoldHandOf(remote.Owner), theirsOnMine || remote.Consent.AsksHands, now, ref asking);
        }
        consents.DrawHandsPrompt(asking);
    }

    /// <summary>Walking together with this pair is agreed - hand in hand, or on a leash (theirs on you, or yours on them).</summary>
    internal bool WalkAgreed(RemotePlayer remote) {
        if(consents.HandsAgreed(remote)) return true;
        if(carrying.ICarry(remote) || carrying.CarriesMe(remote)) return true;   // (carrying: said yes to - Carry.cs)
        if(tailDrag.Agreed(remote)) return true;                // (dragged by the tail: said yes to as carrying is - TailDrag.cs)
        if(remote.Owner == 0 || Objects.LocalPlayer is not { } self) return false;
        foreach(var line in remote.Leashes.LeashLines) if(line.Actor == self.Address) return true;   // (only there once you accepted)
        foreach(var line in leashes.Mine) if(pairs.For(line.Actor) == remote && consents.LeashAcceptedBy(line)) return true;
        return false;
    }

    internal bool WalkAgreedWith(nint actor) => pairs.For(actor) is { } remote && WalkAgreed(remote);
}
