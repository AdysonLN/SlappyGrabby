using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy;

// A number a pair sent, read without throwing. JsonElement's TryGetSingle / TryGetInt32 / TryGetDouble throw on anything
// that isn't a number token (a string, null, an array), and a throw while reading a pair's state drops the rest of that
// message (Sync.cs). These say "not a number" instead.
internal static class JsonNumbers {
    public static bool NumSingle(this JsonElement e, out float value) {
        value = 0;
        return e.ValueKind == JsonValueKind.Number && e.TryGetSingle(out value);
    }

    public static bool NumInt32(this JsonElement e, out int value) {
        value = 0;
        return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value);
    }

    public static bool NumDouble(this JsonElement e, out double value) {
        value = 0;
        return e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out value);
    }

    /// <summary>A number from a pair, if it's one and finite (not NaN / infinite / out of float's range).</summary>
    internal static float? Finite(JsonElement v) =>
        v.ValueKind == JsonValueKind.Number && v.NumSingle(out var f) && float.IsFinite(f) ? f : null;

    internal static int Int(JsonElement e, string name, int fallback) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.NumInt32(out var i) ? i : fallback;

    internal static float Num(JsonElement e, string name, float fallback) =>
        e.TryGetProperty(name, out var v) && Finite(v) is { } f ? f : fallback;

    /// <summary>A number as it goes to a pair.</summary>
    internal static string F(float v) => float.IsFinite(v) ? v.ToString("0.###", CultureInfo.InvariantCulture) : "0";   // (never "NaN": nobody could read the state)

    /// <summary>Three numbers from a pair's array (from index <paramref name="at"/>, the array <paramref name="length"/>
    /// long) - all finite, or none.</summary>
    internal static Vector3? Vec(JsonElement a, int at, int length) {
        if(a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != length || at + 3 > length) return null;
        return Finite(a[at]) is { } x && Finite(a[at + 1]) is { } y && Finite(a[at + 2]) is { } z ? new Vector3(x, y, z) : null;
    }
}
