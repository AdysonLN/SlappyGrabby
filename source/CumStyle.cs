using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

// Each one comes their own way: how thick, how much, how far, how thick the ropes, drops or ropes only, how scattered -
// your Cum settings for yours, sent along so the others' plugins shoot yours the same; theirs, as they sent them, for
// theirs (your copy - no plugin of its own - comes as you've set it).
internal sealed record CumStyle(float Thickness, float Amount, float DistanceMin, float DistanceMax, float RopeMin, float RopeMax, bool Droplets, float Spread, System.Numerics.Vector3 Color, float Solid, bool Splats = false);

/// <summary>Identifies fluid stand-in model types and distinguishes full cum-skeleton types from simple drips.</summary>
internal static class FluidTypes {
    internal static bool CumType(string type) => type == Drips.DripType || type == CumShotType || type == CumSplatType || type == Shots.CumStrandType || type == Jets.SquirtType || type == Jets.MilkType || type == Drool.DroolType;
    internal static bool CumBigType(string type) => type == CumShotType || type == CumSplatType || type == Jets.SquirtType || type == Jets.MilkType || type == Drool.DroolType;   // (on the cum skeleton: all its bones)
}

/// <summary>Whose look a liquid has, how much of it there may be, and which stand-ins a look has now (CumLooks.cs).</summary>
internal sealed partial class FluidLooks(ActorSettings whose) {
    internal const string CumShotType = "cumshot";
    internal const string CumSplatType = "cumsplat";   // (the other look: gobs with fingers, thrown-off droplets, uneven ropes - the same bones)

    internal string CumShotLook() {
        var config = whose.Yours();
        return LookKey(config.CumSplats ? CumSplatType : CumShotType, "silver", config.CumColor);
    }

    internal static readonly string[] CumStyleNames = { "Ropes", "Ropes+Droplets" };
    internal static readonly string[] CumShapeNames = { "Smooth", "Splats" };

    internal static readonly string[] CageSquirtStyles = { "Stream", "Splash" };

    private static CumStyle Yours(Settings config) => new(
        Math.Clamp(config.CumThickness, 0.4f, 2f), Math.Clamp(config.CumAmount, 0.25f, 3f),
        Math.Clamp(MathF.Min(config.CumDistanceMin, config.CumDistanceMax), 0.1f, 1.5f), Math.Clamp(MathF.Max(config.CumDistanceMin, config.CumDistanceMax), 0.1f, 1.5f),
        Math.Clamp(MathF.Min(config.CumRopeThickMin, config.CumRopeThickMax), 0.3f, 1f), Math.Clamp(MathF.Max(config.CumRopeThickMin, config.CumRopeThickMax), 0.3f, 1f),
        config.CumDroplets, Math.Clamp(config.CumSpread, 0f, 1f), config.CumColor, CumSolid, config.CumSplats);

    /// <summary>Whose cum it is - its look (its own colour, its own Penumbra collection): yours, or theirs as they set it.</summary>
    internal string LookOf(nint from) {
        var style = StyleOf(from);
        return LookKey(style.Splats ? CumSplatType : CumShotType, "silver", style.Color);
    }

    // (how it looks - the same for everyone, not a setting: a little glow of its own, a little see-through)
    internal const float CumGlow = 0.10f, CumSolid = 0.60f;
    // (the same for everyone too: the puddle's biggest (cm); how long a hole's used before it drips (s); it always stays -
    // who sees it how long: the keep rules)
    internal const float CumPuddleMost = 120f, CumDripAfter = 120f;
    internal const bool CumStays = true;

    /// <summary>How this one comes: yours as you set it - a pair's as they sent it (not sent: as you set yours).</summary>
    internal CumStyle StyleOf(nint from) {
        if(from != 0 && !whose.Mine(from) && whose.StyleOf(from)?.Climax.CumStyle is { } theirs) return theirs;
        return Yours(whose.Yours());
    }

    /// <summary>The most anyone coming now wants (how many of the stand-ins' pieces may be used).</summary>
    /// <param name="coming">Everybody who is, but you.</param>
    internal float AmountMost(List<nint> coming) {
        var most = Math.Clamp(whose.Yours().CumAmount, 0.25f, 3f);
        foreach(var who in coming) most = MathF.Max(most, StyleOf(who).Amount);
        return most;
    }

    internal static void State(StringBuilder text, Settings config) {
        // (sent with your DPS switched off too: you can still come - the heart, a pair's hand - and your pairs drew it in
        // their own look then, not yours)
        if(SelfLalafell) return;
        var s = Yours(config);
        text.Append(CultureInfo.InvariantCulture, $",\"cs\":[{s.Thickness:0.##},{s.Amount:0.##},{s.DistanceMin:0.##},{s.DistanceMax:0.##},{s.RopeMin:0.##},{s.RopeMax:0.##},{(s.Droplets ? 1 : 0)},{s.Spread:0.##},{s.Color.X:0.###},{s.Color.Y:0.###},{s.Color.Z:0.###},{s.Solid:0.##}]");
        if(s.Splats) text.Append(",\"csp\":1");
    }

    internal static void Receive(RemotePlayer remote, JsonElement d) {
        if(!d.TryGetProperty("cs", out var c) || c.ValueKind != JsonValueKind.Array || c.GetArrayLength() is not (8 or 12)) { remote.Climax.CumStyle = null; return; }
        var v = new float[12] { 0, 0, 0, 0, 0, 0, 0, 0, 0.93f, 0.93f, 0.90f, 0.5f };
        for(var i = 0; i < c.GetArrayLength(); i++) if(!c[i].NumSingle(out v[i]) || !float.IsFinite(v[i])) { remote.Climax.CumStyle = null; return; }
        remote.Climax.CumStyle = new CumStyle(Math.Clamp(v[0], 0.4f, 2.5f), Math.Clamp(v[1], 0.25f, 3f), Math.Clamp(MathF.Min(v[2], v[3]), 0.1f, 1.5f), Math.Clamp(MathF.Max(v[2], v[3]), 0.1f, 1.5f),
            Math.Clamp(MathF.Min(v[4], v[5]), 0.3f, 2f), Math.Clamp(MathF.Max(v[4], v[5]), 0.3f, 2f), v[6] != 0, Math.Clamp(v[7], 0f, 1f),
            new System.Numerics.Vector3(Math.Clamp(v[8], 0f, 1f), Math.Clamp(v[9], 0f, 1f), Math.Clamp(v[10], 0f, 1f)), Math.Clamp(v[11], 0.05f, 1f),
            d.TryGetProperty("csp", out var csp) && csp.ValueKind == JsonValueKind.Number && csp.TryGetInt32(out var splats) && splats != 0);
    }
}
