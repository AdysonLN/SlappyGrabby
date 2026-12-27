using System;
using System.Linq;
using Ape.Posing;

namespace GrabbySlappy;

// Holding something round by its size (Grip hand logic / Grip cup, GripTableData.cs): a bar (a toy's shaft, a body's
// shaft) or a cup (a toy's base, from its flat end). Its width - diameter / hand length (2.11 x wrist to middle knuckle) -
// looks up the hand's shape: every finger and thumb bone's way and its pad's facing in the hand's frame, mixed between the
// two nearest rows by log(width); and where the thing sits in that hand. Both hands, any size: the hand's own frame (APE's PalmFrame: x
// along the fingers, y out of the palm, z to its thumb's side) from its bones. APE mixes the rows and aims the joints. Eased: the width, and the thumb (a bar: round it
// below 0.55, along it from 0.58) / the whole hand (a cup: hooked over the edge below 1.06, flat from 1.18) swapped over.
// Put on a hand's bones: HandPoser.TableGrip.
internal sealed record GripRow(float Size, float[] Bones, float[] ThumbAlong, float[] Place);

/// <summary>The rows of one table one after another, as APE's HandShapes.Sample takes them.</summary>
internal sealed class GripTable(GripRow[] rows, string[] joints) {
    internal readonly float[] Sizes = Array.ConvertAll(rows, r => r.Size), Bones = rows.SelectMany(r => r.Bones).ToArray(),
        ThumbAlong = rows.SelectMany(r => r.ThumbAlong).ToArray(), Place = rows.SelectMany(r => r.Place).ToArray();
    internal readonly (HandFinger Finger, int Joint)[] Joints = Array.ConvertAll(joints, FingerBones.Of);

    /// <summary>One row's numbers for this width (diameter / hand length), mixed between the two nearest by log width.</summary>
    internal void Mix(float[] of, float width, Span<float> mixed) => HandShapes.Sample(Sizes, of, of.Length / Sizes.Length, width, true, mixed);
}

/// <summary>Provides precomputed bar and cup hand-grip tables for two-bone and three-bone finger rigs.</summary>
internal static partial class GripTables {
    internal static readonly string[] GripBones3 = { "j_hito_a", "j_hito_b", "iv_hito_c", "j_naka_a", "j_naka_b", "iv_naka_c", "j_kusu_a", "j_kusu_b", "iv_kusu_c",
                                                    "j_ko_a", "j_ko_b", "iv_ko_c", "j_oya_a", "j_oya_b" };
    internal static readonly string[] GripBones2 = { "j_hito_a", "j_hito_b", "j_naka_a", "j_naka_b", "j_kusu_a", "j_kusu_b", "j_ko_a", "j_ko_b", "j_oya_a", "j_oya_b" };

    // (made once the rows above are there: they're in a file of their own)
    private static readonly GripTable Bar3, Bar2, Cup3, Cup2;
    static GripTables() => (Bar3, Bar2, Cup3, Cup2) = (new(BarRows3, GripBones3), new(BarRows2, GripBones2), new(CupRows3, GripBones3), new(CupRows2, GripBones2));

    /// <summary>The table for a hand whose fingers have three bones each, or two.</summary>
    internal static GripTable GripTableOf(bool cup, bool three) => cup ? three ? Cup3 : Cup2 : three ? Bar3 : Bar2;

    /// <summary>Where the thing sits in the hand, mixed (palm lengths, degrees - GripRow.Place).</summary>
    internal static float[] GripPlaceAt(bool cup, float width) {
        var place = new float[5];
        GripPlaceAt(cup, width, place);
        return place;
    }
    internal static void GripPlaceAt(bool cup, float width, Span<float> place) {
        var table = GripTableOf(cup, true);
        table.Mix(table.Place, MathF.Max(width, 1e-3f), place);
    }
}
