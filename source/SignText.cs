using System;
using System.Numerics;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>The signs in what pairs are told, out and in, and a hand's edit as the numbers it's kept and sent as.</summary>
internal static class SignText {
    internal static string CharacterSignState(SignChoice s) => s.Kind == Gesture.None ? string.Empty :
        FormattableString.Invariant($",\"hsg\":[{(int)s.Kind},{s.ActiveSides},{(s.Animate ? 1 : 0)},{s.Height:0.#},{s.Width:0.#},{s.Reach:0.#},{s.Tilt:0.#}]") +
        (s.Face ? (SuggestiveSign(s.Kind) && s.Tongue ? ",\"hsgf\":3" : ",\"hsgf\":1") : "");

    internal static SignChoice? ReadCharacterSign(JsonElement d) {
        if(!d.TryGetProperty("hsg", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() != 7 ||
           !a[0].NumInt32(out var id) || id < 1 || id >= GestureNames.Length || GestureNames[id].Length == 0 ||
           !a[1].NumInt32(out var sides) || sides is < 1 or > 3 ||
           !a[2].NumInt32(out var motion) || motion is < 0 or > 1) return null;
        float Offset(int i, float limit) => a[i].NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, -limit, limit) : 0;
        // Old packets carry only the hand pose. Never add a face on their behalf.
        var face = d.TryGetProperty("hsgf", out var flags) &&
            flags.NumInt32(out var value) && value is 1 or 3 ? value : 0;
        return new((Gesture)id, sides, motion == 1, Offset(3, 45), Offset(4, 30), Offset(5, 35), Offset(6, 55), face != 0, face == 3);
    }

    internal static Vector3? ReadPoint(JsonElement d)
    {
        if (d.TryGetProperty("hspa", out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == 3 &&
            a[0].NumSingle(out var x) && a[1].NumSingle(out var y) && a[2].NumSingle(out var z))
        {
            var v = new Vector3(x, y, z);
            if (float.IsFinite(v.LengthSquared()) && v.LengthSquared() < 1e9f) return v;
        }
        return null;
    }

    internal static SignEditData? SignEditRead(float[]? e) {
        if(e == null || e.Length is not (7 or 10 or 11)) return null;
        return SignEditClamp(new(new Vector3(e[0], e[1], e[2]), new Quaternion(e[3], e[4], e[5], e[6]), e.Length >= 10 ? new Vector3(e[7], e[8], e[9]) : Vector3.Zero, e.Length == 11 ? e[10] : 0));
    }

    internal static SignEditData? SignEditClamp(SignEditData e) {
        var (move, turn, elbow) = (e.Move, e.Turn, e.Elbow);
        if(!float.IsFinite(move.LengthSquared()) || !float.IsFinite(turn.LengthSquared()) || turn.LengthSquared() < 1e-6f || !float.IsFinite(elbow.LengthSquared())) return null;
        if(move.Length() > 2f) move = Vector3.Normalize(move) * 2f;   // (anywhere the arm reaches - PoseSign keeps it in reach)
        if(elbow.Length() > 3f) elbow = Vector3.Normalize(elbow) * 3f;
        return new(move, Quaternion.Normalize(turn), elbow, SwingWrap(e.Swing));
    }

    internal static float[] SignEditKept(SignEditData d) => d.Swing == 0
        ? new[] { d.Move.X, d.Move.Y, d.Move.Z, d.Turn.X, d.Turn.Y, d.Turn.Z, d.Turn.W, d.Elbow.X, d.Elbow.Y, d.Elbow.Z }
        : new[] { d.Move.X, d.Move.Y, d.Move.Z, d.Turn.X, d.Turn.Y, d.Turn.Z, d.Turn.W, d.Elbow.X, d.Elbow.Y, d.Elbow.Z, d.Swing };
}
