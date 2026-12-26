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

internal sealed partial class FluidLooks(Func<Settings> yours, Func<nint, bool> MineFor, Func<nint, RemotePlayer?> StyleFor, List<Plugin.OtherClimax> otherClimaxes, Plugin.ShotPiece[] shotPieces,
    Plugin.CumStrand[] cumStrands) {
    private Settings config => yours();
    internal const string CumShotType = "cumshot";
    internal const string CumSplatType = "cumsplat";   // (the other look: gobs with fingers, thrown-off droplets, uneven ropes - the same bones)

    internal static CumStyle MyCumStyle(Settings config) => new(
        Math.Clamp(config.CumThickness, 0.4f, 2f), Math.Clamp(config.CumAmount, 0.25f, 3f),
        Math.Clamp(MathF.Min(config.CumDistanceMin, config.CumDistanceMax), 0.1f, 1.5f), Math.Clamp(MathF.Max(config.CumDistanceMin, config.CumDistanceMax), 0.1f, 1.5f),
        Math.Clamp(MathF.Min(config.CumRopeThickMin, config.CumRopeThickMax), 0.3f, 1f), Math.Clamp(MathF.Max(config.CumRopeThickMin, config.CumRopeThickMax), 0.3f, 1f),
        config.CumDroplets, Math.Clamp(config.CumSpread, 0f, 1f), config.CumColor, CumSolid, config.CumSplats);

    // (each look's see-through: as its owner set it - the stand-ins of that look faded so)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, float> cumLookSolid = new();

    /// <summary>Whose cum it is - its look (its own colour, its own Penumbra collection): yours, or theirs as they set it.</summary>
    internal string CumLookOf(nint from) {
        var style = CumStyleOf(from);
        var look = LookKey(style.Splats ? CumSplatType : CumShotType, "silver", style.Color);
        cumLookSolid[look] = style.Solid;
        return look;
    }

    /// <summary>How solid a look is drawn: its owner's Solid (yours if unknown).</summary>
    internal float CumSolidOf(string? look) => CumSolid;   // (the same for everyone - see CumSolid)

    // (how it looks - the same for everyone, not a setting: a little glow of its own, a little see-through)
    internal const float CumGlow = 0.10f, CumSolid = 0.60f;
    // (the same for everyone too: the puddle's biggest (cm); how long a hole's used before it drips (s); it always stays -
    // who sees it how long: the keep rules)
    internal const float CumPuddleMost = 120f, CumDripAfter = 120f;
    internal const bool CumStays = true;

    /// <summary>How this one comes: yours as you set it - a pair's as they sent it (not sent: as you set yours).</summary>
    internal CumStyle CumStyleOf(nint from) {
        if(from != 0 && !MineFor(from) && StyleFor(from)?.CumStyle is { } theirs) return theirs;
        return MyCumStyle(config);
    }

    /// <summary>The most anyone coming now wants (how many of the stand-ins' pieces may be used).</summary>
    internal float CumAmountMost() {
        var most = Math.Clamp(config.CumAmount, 0.25f, 3f);
        foreach(var o in otherClimaxes) most = MathF.Max(most, CumStyleOf(o.Actor).Amount);
        return most;
    }

    internal static void CumStyleState(StringBuilder text, Settings config) {
        // (sent with your DPS switched off too: you can still come - the heart, a pair's hand - and your pairs drew it in
        // their own look then, not yours)
        if(SelfLalafell) return;
        var s = MyCumStyle(config);
        text.Append(CultureInfo.InvariantCulture, $",\"cs\":[{s.Thickness:0.##},{s.Amount:0.##},{s.DistanceMin:0.##},{s.DistanceMax:0.##},{s.RopeMin:0.##},{s.RopeMax:0.##},{(s.Droplets ? 1 : 0)},{s.Spread:0.##},{s.Color.X:0.###},{s.Color.Y:0.###},{s.Color.Z:0.###},{s.Solid:0.##}]");
        if(s.Splats) text.Append(",\"csp\":1");
    }

    internal static void ReceiveCumStyle(RemotePlayer remote, JsonElement d) {
        if(!d.TryGetProperty("cs", out var c) || c.ValueKind != JsonValueKind.Array || c.GetArrayLength() is not (8 or 12)) { remote.CumStyle = null; return; }
        var v = new float[12] { 0, 0, 0, 0, 0, 0, 0, 0, 0.93f, 0.93f, 0.90f, 0.5f };
        for(var i = 0; i < c.GetArrayLength(); i++) if(!c[i].NumSingle(out v[i]) || !float.IsFinite(v[i])) { remote.CumStyle = null; return; }
        remote.CumStyle = new CumStyle(Math.Clamp(v[0], 0.4f, 2.5f), Math.Clamp(v[1], 0.25f, 3f), Math.Clamp(MathF.Min(v[2], v[3]), 0.1f, 1.5f), Math.Clamp(MathF.Max(v[2], v[3]), 0.1f, 1.5f),
            Math.Clamp(MathF.Min(v[4], v[5]), 0.3f, 2f), Math.Clamp(MathF.Max(v[4], v[5]), 0.3f, 2f), v[6] != 0, Math.Clamp(v[7], 0f, 1f),
            new System.Numerics.Vector3(Math.Clamp(v[8], 0f, 1f), Math.Clamp(v[9], 0f, 1f), Math.Clamp(v[10], 0f, 1f)), Math.Clamp(v[11], 0.05f, 1f),
            d.TryGetProperty("csp", out var csp) && csp.ValueKind == JsonValueKind.Number && csp.TryGetInt32(out var splats) && splats != 0);
    }
}
