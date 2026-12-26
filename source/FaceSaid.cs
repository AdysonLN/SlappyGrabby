using System;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy;

// What pairs are told of a face, and what's heard of theirs: a DPS's own and the idle one. Used by name alone (Globals.cs).
internal static class FaceSaid {
    internal const float TongueLiftMost = 30f;   // (degrees up or down)
    internal static float TongueTurn(float degrees) => float.IsFinite(degrees) ? Math.Clamp(degrees, -TongueLiftMost, TongueLiftMost) : 0;

    // Keep fm exactly two values for older clients.
    internal static string FaceMoodState(Settings s) {
        if(!s.DpsOn || SelfLalafell) return string.Empty;
        var state = FormattableString.Invariant($",\"fm\":[{(s.FacesOn ? 1 : 0)},{Math.Clamp(s.FaceStrength, 0f, 1.5f):0.##}]");
        if(s.FacesOn && s.FaceTongue) state += ",\"fmtg\":1";
        if(s.FacesOn && MathF.Abs(s.FaceTongueLift) >= 0.5f) state += FormattableString.Invariant($",\"fmtl\":{Math.Clamp(s.FaceTongueLift, -TongueLiftMost, TongueLiftMost):0.#}");
        if(s.FacesOn && MathF.Abs(s.FaceTongueSide) >= 0.5f) state += FormattableString.Invariant($",\"fmts\":{Math.Clamp(s.FaceTongueSide, -TongueLiftMost, TongueLiftMost):0.#}");
        if(s.FacesOn && s.FaceDrool) {
            state += ",\"fmd\":1";
            state += DroolRestState("fmlp", s.FaceLipRest) + DroolRestState("fmtp", s.FaceTongueRest);
        }
        if(!s.FacesOn) return state;
        var receiver = ReactiveStyle(s.FaceStyle)?.Id ?? 0;
        var giver = ReactiveStyle(s.FaceGiverStyle)?.Id ?? 0;
        if(receiver != 0) state += FormattableString.Invariant($",\"fms\":{receiver}");
        if(giver != receiver || s.FaceGiverTongue != s.FaceTongue)
            state += FormattableString.Invariant($",\"fmg\":[{giver},{(s.FaceGiverTongue ? 1 : 0)}]");
        return state;
    }

    internal static void ReceiveFaceMood(RemotePlayer remote, JsonElement d) {
        remote.Expression.Faces = null;
        remote.Expression.FaceLipRest = remote.Expression.FaceTongueRest = default;
        remote.Expression.FaceTongueSide = d.TryGetProperty("fmts", out var tsd) && tsd.ValueKind == JsonValueKind.Number && tsd.TryGetSingle(out var swungTo) && float.IsFinite(swungTo)
            ? Math.Clamp(swungTo, -TongueLiftMost, TongueLiftMost) : 0f;
        remote.Expression.FaceTongueLift = d.TryGetProperty("fmtl", out var tl) && tl.ValueKind == JsonValueKind.Number && tl.TryGetSingle(out var tipped) && float.IsFinite(tipped)
            ? Math.Clamp(tipped, -TongueLiftMost, TongueLiftMost) : 0f;
        if(!d.TryGetProperty("fm", out var f) || f.ValueKind != JsonValueKind.Array || f.GetArrayLength() != 2) return;
        if(f[0].ValueKind != JsonValueKind.Number || f[1].ValueKind != JsonValueKind.Number ||
            !f[0].TryGetInt32(out var on) || !f[1].TryGetSingle(out var strength) || !float.IsFinite(strength)) return;
        var id = d.TryGetProperty("fms", out var tag) && tag.ValueKind == JsonValueKind.Number && tag.TryGetInt32(out var value)
            ? ReactiveStyle(value)?.Id ?? 0 : 0;
        var tongue = on != 0 && d.TryGetProperty("fmtg", out var tg) && tg.ValueKind == JsonValueKind.Number &&
            tg.TryGetInt32(out var tongueBit) && tongueBit == 1;
        var drool = on != 0 && d.TryGetProperty("fmd", out var flag) && flag.ValueKind == JsonValueKind.Number &&
            flag.TryGetInt32(out var bit) && bit == 1;
        if(drool) {
            remote.Expression.FaceLipRest = ReadDroolRest(d, "fmlp");
            remote.Expression.FaceTongueRest = ReadDroolRest(d, "fmtp");
        }
        // A peer with only the original fields uses the same expression in both roles.
        var giver = id;
        var giverTongue = tongue;
        if(d.TryGetProperty("fmg", out var g) && g.ValueKind == JsonValueKind.Array && g.GetArrayLength() == 2 &&
           g[0].ValueKind == JsonValueKind.Number && g[0].TryGetInt32(out var style) &&
           g[1].ValueKind == JsonValueKind.Number && g[1].TryGetInt32(out var enabled)) {
            giver = ReactiveStyle(style)?.Id ?? 0;
            giverTongue = on != 0 && enabled == 1;
        }
        remote.Expression.Faces = (on != 0, Math.Clamp(strength, 0f, 1.5f), id, tongue, drool, giver, giverTongue);
    }

    // ---------------------------------------------------------------- the idle face

    /// <param name="phoneFace">One picked for the phone: that's worn while it's out.</param>
    internal static string IdleFaceState(Settings s, bool phoneUp, bool phoneFace) {
        if(phoneUp && phoneFace) return string.Empty;
        var combined = CombinedMouth(s);
        var eyes = IdleLookFor(s.IdleFace) != null ? s.IdleFace : 0;
        if(!s.Enabled || (eyes == 0 && combined <= 0)) return string.Empty;
        // Keep the original payload for linked expressions. Older clients ignore the optional values after the fifth:
        // the mouth's and the cheeks' strengths (unlinked or combined), then the mouth's own expression (combined: 0 -
        // none). Eyes 0 (only a mouth): older ones show nothing
        var mouth = s.IdleFaceLinked && combined < 0 ? "" : FormattableString.Invariant(
            $",{(s.IdleFaceLinked ? ClampIdleStrength(s.IdleFaceStrength) : MouthStrength(s.IdleMouthStrength)):0.##},{(s.IdleFaceLinked ? ClampIdleStrength(s.IdleFaceStrength) : MouthStrength(s.IdleCheekStrength)):0.##}");
        if(combined >= 0) mouth += FormattableString.Invariant($",{combined}");
        var state = FormattableString.Invariant($",\"idf\":[{eyes},{ClampIdleStrength(s.IdleFaceStrength):0.##},{(s.IdleFaceTongue ? 1 : 0)},{(s.IdleFaceDrool ? 1 : 0)},{Math.Clamp(s.IdleFaceTongueLift, -TongueLiftMost, TongueLiftMost):0.#}{mouth}]");
        // (gives way to an animation's own expression: its own key - not said, older ones': worn over it, as ever)
        if(!s.IdleFaceInEmotes && !phoneUp) state += ",\"idfe\":0";
        // (the tongue swung left / right: its own key - older ones leave it)
        if(MathF.Abs(s.IdleFaceTongueSide) >= 0.5f) state += FormattableString.Invariant($",\"idts\":{Math.Clamp(s.IdleFaceTongueSide, -TongueLiftMost, TongueLiftMost):0.#}");
        // (the drool's spots: the same ones the DPS face uses - sent here only when that doesn't send them already)
        if(s.IdleFaceDrool && !(s.DpsOn && s.FacesOn && s.FaceDrool))
            state += DroolRestState("fmlp", s.FaceLipRest) + DroolRestState("fmtp", s.FaceTongueRest);
        return state;
    }

    internal static void ReceiveIdleFace(RemotePlayer remote, JsonElement d) {
        remote.Expression.IdleFace = null;
        remote.Expression.IdleTongueLift = 0;
        remote.Expression.IdleFaceInEmotes = !(d.TryGetProperty("idfe", out var through) && through.NumInt32(out var over) && over == 0);
        remote.Expression.IdleTongueSide = d.TryGetProperty("idts", out var ts) && ts.ValueKind == JsonValueKind.Number && ts.TryGetSingle(out var swung) && float.IsFinite(swung)
            ? Math.Clamp(swung, -TongueLiftMost, TongueLiftMost) : 0f;
        if(!d.TryGetProperty("idf", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() < 2) return;
        if(!a[0].NumInt32(out var id) || !a[1].NumSingle(out var strength) || !float.IsFinite(strength)) return;
        // (combined: the mouth's own expression - 0 none; -1 not combined)
        var mouthStyle = a.GetArrayLength() > 7 && a[7].NumInt32(out var other) ? (IdleLookFor(other) != null ? other : 0) : -1;
        if(mouthStyle > 0 && mouthStyle == id) mouthStyle = -1;
        if(IdleLookFor(id) == null && mouthStyle <= 0) return;
        var tongue = a.GetArrayLength() > 2 && a[2].NumInt32(out var t) && t == 1;
        var drool = a.GetArrayLength() > 3 && a[3].NumInt32(out var dr) && dr == 1;
        var mouth = a.GetArrayLength() > 5 && a[5].NumSingle(out var blend) && float.IsFinite(blend)
            ? MouthStrength(blend) : ClampIdleStrength(strength);
        // (the cheeks: their own - else with the upper face, as before they had one)
        var cheeks = a.GetArrayLength() > 6 && a[6].NumSingle(out var puff) && float.IsFinite(puff)
            ? MouthStrength(puff) : ClampIdleStrength(strength);
        remote.Expression.IdleFace = (id, ClampIdleStrength(strength), tongue, drool, mouth, cheeks, mouthStyle);
        if(a.GetArrayLength() > 4 && a[4].NumSingle(out var tipped) && float.IsFinite(tipped)) remote.Expression.IdleTongueLift = Math.Clamp(tipped, -TongueLiftMost, TongueLiftMost);
        // (the drool's spots, when only the idle face sent them)
        if(drool && remote.Expression.FaceLipRest == default && remote.Expression.FaceTongueRest == default) {
            remote.Expression.FaceLipRest = ReadDroolRest(d, "fmlp");
            remote.Expression.FaceTongueRest = ReadDroolRest(d, "fmtp");
        }
    }

    // ---------------------------------------------------------------- where the drool hangs

    internal static bool ValidDroolRest(Vector3 p) => p.LengthSquared() is > 0 and < 25;

    internal static string DroolRestState(string key, Vector3 p) => ValidDroolRest(p)
        ? FormattableString.Invariant($",\"{key}\":[{p.X:0.########},{p.Y:0.########},{p.Z:0.########}]") : string.Empty;

    internal static Vector3 ReadDroolRest(JsonElement d, string key) {
        if(!d.TryGetProperty(key, out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 3 ||
           a[0].ValueKind != JsonValueKind.Number || !a[0].TryGetSingle(out var x) ||
           a[1].ValueKind != JsonValueKind.Number || !a[1].TryGetSingle(out var y) ||
           a[2].ValueKind != JsonValueKind.Number || !a[2].TryGetSingle(out var z)) return default;
        var p = new Vector3(x, y, z);
        return ValidDroolRest(p) ? p : default;
    }
}
