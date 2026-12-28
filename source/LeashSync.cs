using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>The leashes, as pairs tell each other: the ones you hold in your state, theirs out of it (RemoteHands puts them on).</summary>
internal sealed class LeashSync(Settings config, Leashes leashes, LeashYanks leashYanks, Leading leading, HoldHandsKey holdHandsKey, Consents consents, Pairs pairs) {
    /// <summary>The leashes you hold, and how they sit.</summary>
    internal void State(StringBuilder text, int without) {
        var looks = without < StateOut.Looks;
        if(leashes.Count > 0) {
            text.Append(",\"ll\":[");
            var firstLine = true;
            foreach(var line in leashes.Mine) {
                var to = Objects.LocalPlayer is { } me && line.Actor == me.Address ? "self" : IsCompanion(line.Actor) && line.MinionRest != null ? "mself" : pairs.IdentOf(line.Actor);
                if(to.Length == 0) continue;   // (an NPC: nobody else sees them on it)
                if(!firstLine) text.Append(',');
                firstLine = false;
                text.Append("{\"to\":\"").Append(to).Append("\",\"s\":").Append(line.Side).Append(",\"n\":").Append(line.Slot)
                    .Append(",\"k\":\"").Append(line.Skin).Append('"');
                if(line.CuffFront) text.Append(",\"cf\":1");
                if(line.Balloon) text.Append(",\"bl\":1");
                if(line.Length < 0.995f) text.Append(FormattableString.Invariant($",\"len\":{line.Length:0.##}"));
                if(to != "mself" && consents.LeashAcceptedBy(line)) text.Append(",\"ok\":1");   // (they said yes: the others see it on them)
                if(to == "mself" && line.MinionRest is { } ms)
                    text.Append(FormattableString.Invariant($",\"ms\":[{ms.X:0.#####},{ms.Y:0.#####},{ms.Z:0.#####}]"));
                if(line.Crotch) text.Append(",\"cr\":1");
                if(line.SpotRest is { } sp) {
                    text.Append(FormattableString.Invariant($",\"sp\":[{sp.X:0.#####},{sp.Y:0.#####},{sp.Z:0.#####}]"));
                    if(line.SpotOut != 0) text.Append(FormattableString.Invariant($",\"so\":{line.SpotOut:0.####}"));
                }
                if(line.NippleRest is { } np)
                    text.Append(FormattableString.Invariant($",\"np\":[{np.X:0.#####},{np.Y:0.#####},{np.Z:0.#####}]"));
                if(line.NippleOut != 0) text.Append(FormattableString.Invariant($",\"no\":{line.NippleOut:0.####}"));
                text.Append('}');
            }
            text.Append(']');
            if(config.LeashMode is 1 or 2) text.Append(",\"lm\":").Append(config.LeashMode);
            if(looks) text.Append(FormattableString.Invariant($",\"lkb\":{Math.Clamp(config.LeashClearance, 0f, 0.5f):0.###}"));   // (how far your chains keep off their bodies)
            if(looks && MathF.Abs(config.LeashChainScale - 1) > 0.005f) text.Append(FormattableString.Invariant($",\"lsc\":{Math.Clamp(config.LeashChainScale, 0.5f, 2f):0.###}"));   // (your chains' links bigger / smaller)
            var tune = leashes.MyTune;   // (how your leashes sit - the others draw them so too)
            // (only if not as it comes - pairs have the defaults themselves)
            static bool Same(float a, float b) => MathF.Abs(a - b) < 1e-4f;
            var tuned = !(Same(tune.NippleOut, DefaultTune.NippleOut) && Same(tune.CrotchOut, DefaultTune.CrotchOut) && Same(tune.CrotchDown, DefaultTune.CrotchDown)
                          && Same(tune.RingAlong, DefaultTune.RingAlong) && Same(tune.RingSize, DefaultTune.RingSize) && Same(tune.MinionOut, DefaultTune.MinionOut) && Same(tune.Size, DefaultTune.Size));
            if(tuned && looks) text.Append(FormattableString.Invariant($",\"lt\":[{tune.NippleOut:0.####},{tune.CrotchOut:0.####},{tune.CrotchDown:0.####},{tune.RingAlong:0.####},{tune.RingSize:0.###},{tune.MinionOut:0.####},{tune.Size:0.###}]"));
            if(leashYanks.LastYank is { Count: > 0, Target: not 0 } yank && pairs.IdentOf(yank.Target) is { Length: > 0 } yanked)
                text.Append(",\"yk\":").Append(yank.Count).Append(",\"ykt\":\"").Append(yanked).Append('"');
        }
    }

    /// <summary>The leash in your hand, on nobody yet.</summary>
    internal void CarriedState(StringBuilder text) { if(leashes.Carrying) text.Append(",\"lo\":1,\"lks\":\"").Append(leashes.CarrySkin).Append('"'); }

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        remote.Leashes.LeashOut = Int(d, "lo", 0) == 1;
        var leashes = new List<WantedLeash>();
        remote.Leashes.CarrySkin = KnownSkin(Str(d, "lks"));
        static Vector3? Spot(JsonElement l, string name) {
            if(!l.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 3 ||
               !a[0].NumSingle(out var x) || !a[1].NumSingle(out var y) || !a[2].NumSingle(out var z)) return null;
            if(!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || MathF.Abs(x) >= 3 || MathF.Abs(y) >= 3 || MathF.Abs(z) >= 3) return null;
            return new Vector3(x, y, z);
        }
        if(d.TryGetProperty("ll", out var ll) && ll.ValueKind == JsonValueKind.Array)
            foreach(var l in ll.EnumerateArray()) {
                if(l.ValueKind != JsonValueKind.Object || leashes.Count >= Leashes.PerHand * 2) continue;
                var to = Str(l, "to");
                if(to.Length == 0) continue;
                leashes.Add(new WantedLeash {
                    To = to, Side = Math.Clamp(Int(l, "s", 1), 0, 1), Slot = Math.Clamp(Int(l, "n", 0), 0, Leashes.PerHand - 1), Skin = KnownSkin(Str(l, "k")),
                    CuffFront = Int(l, "cf", 0) == 1, Balloon = Int(l, "bl", 0) == 1, Crotch = Int(l, "cr", 0) == 1, Ok = Int(l, "ok", 0) == 1, Nipple = Spot(l, "np"), Minion = Spot(l, "ms"),
                    NippleOut = l.TryGetProperty("no", out var no) && no.NumSingle(out var noValue) && float.IsFinite(noValue) ? Math.Clamp(noValue, -0.03f, 0.06f) : 0f,
                    Spot = Spot(l, "sp"),
                    SpotOut = l.TryGetProperty("so", out var so) && so.NumSingle(out var soValue) && float.IsFinite(soValue) ? Math.Clamp(soValue, -0.3f, 0.3f) : 0f,
                    Length = l.TryGetProperty("len", out var len) && len.NumSingle(out var lenValue) && float.IsFinite(lenValue) ? Math.Clamp(lenValue, 0.1f, 1f) : 1f,
                });
            }
        remote.Leashes.WantedLeashes = leashes;
        remote.Leashes.Tune = null;
        if(d.TryGetProperty("lt", out var lt) && lt.ValueKind == JsonValueKind.Array && lt.GetArrayLength() >= 7) {
            float V(int i, float lo, float hi, float fallback) => lt[i].NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;
            remote.Leashes.Tune = new LeashTune(V(0, -0.03f, 0.08f, DefaultTune.NippleOut), V(1, -0.2f, 0.3f, DefaultTune.CrotchOut), V(2, -0.2f, 0.3f, DefaultTune.CrotchDown),
                V(3, 0f, 1f, DefaultTune.RingAlong), V(4, 0.3f, 3f, DefaultTune.RingSize), V(5, -0.05f, 0.1f, DefaultTune.MinionOut), V(6, 0.5f, 3f, DefaultTune.Size));
        }
        remote.Leashes.LeashMode = Int(d, "lm", 0);
        remote.Leashes.LeashClearance = d.TryGetProperty("lkb", out var lkb) && lkb.NumSingle(out var lkbValue) && float.IsFinite(lkbValue) ? Math.Clamp(lkbValue, 0f, 0.5f) : float.NaN;
        remote.Leashes.LeashChainScale = d.TryGetProperty("lsc", out var lsc) && lsc.NumSingle(out var lscValue) && float.IsFinite(lscValue) ? Math.Clamp(lscValue, 0.5f, 2f) : 1f;
        remote.Leashes.LeashFrontMode = remote.Leashes.LeashMode == 1;
    }

    internal void ReceiveYank(RemotePlayer remote, JsonElement d) {
        var theirYanks = Int(d, "yk", 0);
        var yankTo = Str(d, "ykt");
        var yankMine = Objects.LocalPlayer is { } yankSelf ? pairs.IdentOf(yankSelf.Address) : string.Empty;
        if(remote.Leashes.YankCount >= 0 && theirYanks > remote.Leashes.YankCount && remote.Owner != 0 && pairs.ByIdent.TryGetValue(yankTo, out var yankedHere) &&
           remote.Leashes.WantedLeashes.Any(w => w.To == yankTo && (yankTo == yankMine ? consents.IAcceptLeash(remote.Uid, w) : consents.LeashTakenBy(yankedHere, w, remote.Uid))) &&
           (DateTime.UtcNow - remote.Leashes.YankedAt).TotalSeconds >= 0.35) {   // (as often as your own clicks can - not a stream of them)
            remote.Leashes.YankedAt = DateTime.UtcNow;
            leashYanks.TriggerYank(remote.Owner, yankedHere);
        }
        remote.Leashes.YankCount = theirYanks;
    }

    /// <summary>They put you on their leash: your hand on theirs lets go - and your hold hands key with them goes off.</summary>
    internal void LetsGo(RemotePlayer remote) {
        if(remote.Owner != 0 && Objects.LocalPlayer is { } leashSelf && pairs.IdentOf(leashSelf.Address) is { Length: > 0 } mine)
            foreach(var w in remote.Leashes.WantedLeashes)
                if(w.To == mine && consents.IAcceptLeash(remote.Uid, w)) {
                    var real = pairs.RealOf(remote.Owner);
                    if(leading.IHoldHandOf(real)) { holdHandsKey.LetGoOf(remote.Owner); Log.Event("leash", $"{APair(remote.Uid)} put you on their leash - your hand lets go"); }
                    holdHandsKey.Stop(real);
                }
    }
}
