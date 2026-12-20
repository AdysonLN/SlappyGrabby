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
}
