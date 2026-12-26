using System;
using System.Numerics;

namespace GrabbySlappy;

// Holding something round by its size (Grip hand logic / Grip cup, GripTableData.cs): a bar (a toy's shaft, a body's
// shaft) or a cup (a toy's base, from its flat end). Its width - diameter / hand length (2.11 x wrist to middle knuckle) -
// looks up the hand's shape: every finger and thumb bone's way and its pad's facing in the hand's frame, mixed between the
// two nearest rows by log(width); and where the thing sits in that hand. Both hands, any size: the hand's own frame (x along
// the fingers, y out of the palm, z to its thumb's side) from its bones. Eased: the width, and the thumb (a bar: round it
// below 0.55, along it from 0.58) / the whole hand (a cup: hooked over the edge below 1.06, flat from 1.18) swapped over.
// Put on a hand's bones: HandPoser.TableGrip.
internal sealed record GripRow(float Size, float[] Bones, float[] ThumbAlong, float[] Place);

internal static partial class GripTables {
    internal static readonly string[] GripBones3 = { "j_hito_a", "j_hito_b", "iv_hito_c", "j_naka_a", "j_naka_b", "iv_naka_c", "j_kusu_a", "j_kusu_b", "iv_kusu_c",
                                                    "j_ko_a", "j_ko_b", "iv_ko_c", "j_oya_a", "j_oya_b" };
    internal static readonly string[] GripBones2 = { "j_hito_a", "j_hito_b", "j_naka_a", "j_naka_b", "j_kusu_a", "j_kusu_b", "j_ko_a", "j_ko_b", "j_oya_a", "j_oya_b" };

    /// <summary>A row's numbers mixed between the two nearest rows (by log width).</summary>
    internal static void GripMix(GripRow[] rows, float logWidth, out GripRow a, out GripRow b, out float t) {
        var w = MathF.Exp(logWidth);
        if(w <= rows[0].Size) { a = b = rows[0]; t = 0; return; }
        if(w >= rows[^1].Size) { a = b = rows[^1]; t = 0; return; }
        var i = 0;
        while(i < rows.Length - 2 && rows[i + 1].Size < w) i++;
        a = rows[i];
        b = rows[i + 1];
        t = Math.Clamp((logWidth - MathF.Log(a.Size)) / (MathF.Log(b.Size) - MathF.Log(a.Size)), 0f, 1f);
    }

    /// <summary>The bone `k`'s way and pad (hand frame) at a width - limited to one side of a jump (lo..hi).</summary>
    internal static (Vector3 Dir, Vector3 Pad) GripBoneAt(GripRow[] rows, float logWidth, int k, bool along, float lo = 0f, float hi = float.PositiveInfinity) {
        var lw = Math.Clamp(logWidth, lo > 0 ? MathF.Log(lo) : float.NegativeInfinity, float.IsPositiveInfinity(hi) ? float.PositiveInfinity : MathF.Log(hi));
        GripMix(rows, lw, out var a, out var b, out var t);
        float[] A = along ? a.ThumbAlong : a.Bones, B = along ? b.ThumbAlong : b.Bones;
        var o = k * 6;
        var dir = Vector3.Lerp(new Vector3(A[o], A[o + 1], A[o + 2]), new Vector3(B[o], B[o + 1], B[o + 2]), t);
        var pad = Vector3.Lerp(new Vector3(A[o + 3], A[o + 4], A[o + 5]), new Vector3(B[o + 3], B[o + 4], B[o + 5]), t);
        dir = SafeNormal(dir, Vector3.UnitX);
        pad = SafeNormal(pad - dir * Vector3.Dot(pad, dir), Vector3.UnitY);
        return (dir, pad);
    }

    /// <summary>Where the thing sits in the hand, mixed (palm lengths, degrees - GripRow.Place).</summary>
    internal static float[] GripPlaceAt(bool cup, float width) {
        var rows = cup ? CupRows3 : BarRows3;
        GripMix(rows, MathF.Log(MathF.Max(width, 1e-3f)), out var a, out var b, out var t);
        var place = new float[5];
        for(var i = 0; i < 5; i++) place[i] = a.Place[i] + (b.Place[i] - a.Place[i]) * t;
        return place;
    }
}
