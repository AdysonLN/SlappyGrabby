using System;
using System.Numerics;

namespace GrabbySlappy;

// The toys in the Toybox, in the order pairs know them by.
internal static class ToyKinds {
    internal enum ToyForm { Single, Double, Sleeve, Wand }

    /// <summary>A toy as its model has it (toy-model metres, along +Z). Tip: one-sided - its tip's z; double - each end's;
    /// sleeve - its length. Joints: along it (double: each way). HandAt: where the hand's little-finger edge holds a
    /// one-sided one (the double and the sleeve are held in the middle). Radius: as thick as it is in the hand (the grip
    /// opens round it; the spots open round it). Flop: how much it sags. RigidTo: hard up to there (the wand's handle).
    /// Curl: bent as it rests (radians, end to end). HeadAt / HeadRadius: the wand's head.</summary>
    internal sealed record ToyDef(string Type, string Name, string Blurb, ToyForm Form, float Tip, int Joints, float HandAt, float Radius,
        float Flop, float RigidTo, float Curl, float HeadAt, float HeadRadius, Vector3 Color, Vector3 Accent, string AccentName, float Size,
        float Thick = 1f, float Cup = 0f, float Bottom = 0f, bool Clear = false);
    // (Thick: its thickness at 1x. Cup: held by its base, cupped - the base's radius. Bottom: how far its base sits below z 0. Clear: can be see-through)

    internal static readonly ToyDef[] Toys = {
        new("toy1", "Dildo", "one-sided", ToyForm.Single, 0.200f, 15, 0.005f, 0.0185f, 1f, 0f, 0f, 0f, 0f,
            new(1f, 0.30f, 0.62f), new(1f, 0.30f, 0.62f), "Base", 1f, Cup: 0.030f, Bottom: 0.018f, Clear: true),
        new("toy2", "Double", "double-sided", ToyForm.Double, 0.180f, 7, 0f, 0.0175f, 1f, 0f, 0f, 0f, 0f,
            new(0.62f, 0.45f, 0.95f), new(0.62f, 0.45f, 0.95f), "Heads", 1f, Clear: true),
        new("toy3", "Tentacle", "one-sided, suckers", ToyForm.Single, 0.300f, 15, 0.005f, 0.026f, 1.6f, 0f, 0.75f, 0f, 0f,
            new(0.10f, 0.72f, 0.58f), new(0.80f, 0.95f, 0.35f), "Suckers", 1f, Cup: 0.040f, Bottom: 0.022f),
        new("toy4", "Flared", "one-sided, sheath", ToyForm.Single, 0.270f, 15, 0.02f, 0.024f, 0.8f, 0f, 0f, 0f, 0f,
            new(0.70f, 0.22f, 0.25f), new(0.06f, 0.06f, 0.07f), "Sheath", 1f, Cup: 0.036f),
        new("toy5", "Sleeve", "goes over a shaft", ToyForm.Sleeve, 0.130f, 15, 0f, 0.032f, 0f, 0f, 0f, 0f, 0f,
            new(0.55f, 0.78f, 0.98f), new(1f, 0.55f, 0.72f), "Inside", 1f, Thick: 0.65f, Clear: true),
        new("toy6", "Hitachi Wand", "vibrates", ToyForm.Wand, 0.277f, 15, 0.05f, 0.016f, 0f, 0.277f, 0f, 0.253f, 0.0226f,
            new(0.86f, 0.60f, 0.53f), new(0.95f, 0.76f, 0.74f), "Head", 1f),
    };
    internal static int ToyCount => Toys.Length;
    internal static readonly string[] ToyTypes = Array.ConvertAll(Toys, t => t.Type);
    internal static readonly string[] ToyHandNames = { "Left hand", "Right hand" };
    internal static bool ToyHandSlot(nint leashed) => leashed == 56 || leashed == 57;

    internal const int ToySpotShaft = 9;                 // (a spot that's a shaft - the sleeve's)
    internal const int ToySpotBreasts = 10;              // (the wand on breasts - taking it: moans and the face, as any toy)

    private static readonly string[][] ToyEditKeys = ToyArray<string[]>(null, k => [$"{k}:0", $"{k}:1"]);
    internal static string ToyEditKey(int kind, int side) => ToyEditKeys[kind][side];

    internal static T[] ToyArray<T>(T[]? had, Func<int, T> made) {
        var all = new T[ToyCount];
        for(var k = 0; k < all.Length; k++) all[k] = had != null && k < had.Length ? had[k] : made(k);
        return all;
    }

    internal static float ToyScaleOf(float[]? set, float[]? old, int kind) =>
        set is { } s && kind < s.Length && float.IsFinite(s[kind]) ? Math.Clamp(s[kind], 0.5f, 4f) :
        old is { } o && kind < o.Length && float.IsFinite(o[kind]) ? Math.Clamp(o[kind], 0.5f, 4f) : Toys[kind].Size;

    /// <summary>Off the Toybox's list for now: the double and the sleeve (still listed while one's held).</summary>
    internal static bool ToyHidden(int kind) => Toys[kind].Form is ToyForm.Double or ToyForm.Sleeve;

    /// <summary>A toy's look: its type, its second colour as the "skin" (t + hex - Plugin.LeashSkinLook), its colour as the handle's.</summary>
    internal static string ToyLook(int kind, Vector3 color, Vector3 accent, float clear) {
        int R(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        var solid = ToySolid(Toys[kind].Clear ? clear : 0f);
        return LookKey(ToyTypes[kind], $"t{R(accent.X):x2}{R(accent.Y):x2}{R(accent.Z):x2}" + (solid < 255 ? $"g{solid:x2}" : string.Empty), color);
    }

    /// <summary>How solid a see-through toy is drawn (255: not see-through) - in steps of 5%.</summary>
    internal static byte ToySolid(float clear) => (byte)Math.Clamp((int)MathF.Round((1f - MathF.Round(Math.Clamp(clear, 0f, 0.85f) * 20f) / 20f) * 255f), 0, 255);

    /// <summary>A toy look's second colour (sRGB) - null if it isn't one.</summary>
    internal static Vector3? ToyAccentOf(string skin) {
        if(skin.Length is not (7 or 10) || skin[0] != 't' || !uint.TryParse(skin[1..7], System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return null;
        return new Vector3((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF) / 255f;
    }

    /// <summary>A see-through toy look's solidness - null: solid.</summary>
    internal static byte? ToySolidOf(string skin) =>
        skin.Length == 10 && skin[0] == 't' && skin[7] == 'g' && byte.TryParse(skin[8..], System.Globalization.NumberStyles.HexNumber, null, out var a) && a < 255 ? a : null;

    /// <summary>The spots a toy goes for: the sleeve - a shaft; the wand - a pussy, or under a shaft; the rest - a pussy, a
    /// butt, a mouth.</summary>
    internal static bool ToyGoesIn(ToyDef def, int spot) => def.Form switch {
        ToyForm.Sleeve => spot == ToySpotShaft,
        ToyForm.Wand => spot == 0 || spot == ToySpotShaft,
        _ => spot is >= 0 and <= 2,
    };

    internal static readonly string[] ToyFingers = { "hito", "naka", "kusu", "ko" };

    internal static readonly string[] ToyPatternNames = { "Smooth", "Thrust", "Pound", "Tease", "Grind", "Build up", "Random" };
    internal static readonly string[] ToyPatternTips = {
        "Steady, even strokes.", "Fast in, slow out.", "Hard thrust in, brief hold deep, then out.", "Three shallow strokes, then one deep.",
        "Short strokes held deep.", "Builds speed and depth over 12 strokes, then repeats.", "Randomizes depth and pace on each stroke.",
    };
}
