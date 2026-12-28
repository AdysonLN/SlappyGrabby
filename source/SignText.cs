using System;
using System.Globalization;
using System.Numerics;
using System.Text;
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

    /// <summary>What a pointing hand points at.</summary>
    internal static string PointText(Vector3 at) => float.IsFinite(at.LengthSquared()) ? FormattableString.Invariant($",\"hspa\":[{at.X:0.###},{at.Y:0.###},{at.Z:0.###}]") : "";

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

    /// <summary>The phone's own sign (1 to 8), and where it's held.</summary>
    internal static string PhoneSignState(int sign, SignPlace p) {
        var d = SignDefault(sign);
        static bool Same(float a, float b) => MathF.Abs(a - b) < 1e-4f;
        // (where it's held only if not as it comes - pairs have the defaults themselves)
        if(sign != 5 && Same(p.Dist, d.Dist) && Same(p.Side, d.Side) && Same(p.Up, d.Up) && Same(p.Turn, d.Turn) && Same(p.Tilt, d.Tilt) && Same(p.Bulge, d.Bulge)
           && Same(p.UpperTwist, d.UpperTwist) && Same(p.ForeTwist, d.ForeTwist))
            return FormattableString.Invariant($",\"sg\":[{sign}]");
        return FormattableString.Invariant($",\"sg\":[{sign},{p.Dist:0.###},{p.Side:0.###},{p.Up:0.###},{p.Turn:0.#},{p.Tilt:0.#},{p.Bulge:0.###},{p.UpperTwist:0.#},{p.ForeTwist:0.#}]");
    }

    internal static (int Sign, SignPlace Held)? ReadPhoneSign(JsonElement d) {
        if(!d.TryGetProperty("sg", out var a) || a.ValueKind != JsonValueKind.Array || a.GetArrayLength() < 1) return null;
        var full = a.GetArrayLength() >= 7;
        float V(int i, float lo, float hi, float fallback) => (i == 0 || full) && a[i].NumSingle(out var v) && float.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;
        var sign = (int)V(0, 0, SignKeys.Length, 0);
        if(sign < 1) return null;
        var def = SignDefault(sign);
        return (sign, new SignPlace {
            Dist = V(1, -0.5f, 1.5f, def.Dist), Side = V(2, -1f, 1.5f, def.Side), Up = V(3, -1f, 1.5f, def.Up),
            Turn = V(4, -360f, 360f, def.Turn), Tilt = V(5, -180f, 180f, def.Tilt), Bulge = V(6, 0f, 1f, def.Bulge),
            UpperTwist = a.GetArrayLength() > 7 ? V(7, -180f, 180f, def.UpperTwist) : def.UpperTwist,
            ForeTwist = a.GetArrayLength() > 8 ? V(8, -180f, 180f, def.ForeTwist) : def.ForeTwist,
        });
    }

    /// <summary>The edits on the two hands of the sign that's up, and their elbows' angles.</summary>
    internal static string SignEditText(SignEditData? left, SignEditData? right) {
        var sb = new StringBuilder();
        for(var side = 0; side < 2; side++) {
            if((side == 0 ? left : right) is not { } e) continue;
            sb.Append(sb.Length == 0 ? ",\"hsga\":[" : ",").Append('[').Append(side);
            foreach(var v in new[] { e.Move.X, e.Move.Y, e.Move.Z, e.Turn.X, e.Turn.Y, e.Turn.Z, e.Turn.W, e.Elbow.X, e.Elbow.Y, e.Elbow.Z })
                sb.Append(',').Append(v.ToString("0.####", CultureInfo.InvariantCulture));
            sb.Append(']');
        }
        if(sb.Length > 0) sb.Append(']');
        SwingState(sb, "hsgw", left?.Swing ?? 0, right?.Swing ?? 0);
        return sb.ToString();
    }

    internal static ((Vector3 Move, Quaternion Turn, Vector3 Elbow)? Left, (Vector3 Move, Quaternion Turn, Vector3 Elbow)? Right) ReadSignEdits(JsonElement d) {
        (Vector3, Quaternion, Vector3)? left = null, right = null;
        if(!d.TryGetProperty("hsga", out var list) || list.ValueKind != JsonValueKind.Array) return default;
        foreach(var a in list.EnumerateArray()) {
            if(a.ValueKind != JsonValueKind.Array || a.GetArrayLength() is not (8 or 11) || !a[0].NumInt32(out var side) || side is < 0 or > 1) continue;
            var v = new float[a.GetArrayLength() - 1];
            var ok = true;
            for(var i = 0; i < v.Length; i++) ok &= a[i + 1].NumSingle(out v[i]);
            if(!ok || SignEditRead(v) is not { } e) continue;
            if(side == 0) left = (e.Move, e.Turn, e.Elbow); else right = (e.Move, e.Turn, e.Elbow);
        }
        return (left, right);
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
