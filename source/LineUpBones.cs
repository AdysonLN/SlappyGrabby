using System.Numerics;

namespace GrabbySlappy;

/// <summary>What two are lined up by: a shaft's bone, a spot's.</summary>
internal static class LineUpBones {
    // (the mouth: the lips' middle this far from the shaft's tip - in the giver's facing axes, as made in Blender)
    internal static readonly Vector3 LineUpMouthOffset = new(-0.00447f, -0.01078f, -0.00143f);
    internal static readonly string[] LineUpLips = { "j_f_ulip_01_l", "j_f_ulip_01_r", "j_f_dlip_01_l", "j_f_dlip_01_r" };

    internal static string[] LineUpShaft(int which) => new[] { which == 2 ? "iv_ochinko_f" : "iv_ochinko_d" };
    internal static string[] LineUpHole(int which) => which switch { 0 => new[] { "iv_omanko" }, 1 => new[] { "iv_koumon" }, DpsLink.Tits => new[] { "j_mune_l", "j_mune_r" }, _ => LineUpLips };
}
