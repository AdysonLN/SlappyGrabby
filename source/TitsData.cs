// (made from a pose pair - the one whose breasts they are, both hands on them; the shaft as the other has it)

using System.Numerics;

namespace GrabbySlappy;

/// <summary>Stores reference upper-body bone rotations and cleavage alignment offsets for breast-holding DPS poses.</summary>
internal static class TitsData {
    /// <summary>Each joint turned as the pose has it: against another joint of the upper body (bone, against, turn).</summary>
    internal static readonly (string Bone, string Against, Quaternion Turn)[] Pose = {
        ("j_sebo_a", "j_kosi", new(0.05869f, 0.05647f, -0.95040f, 0.30019f)),
        ("j_sebo_b", "j_sebo_a", new(-0.02370f, -0.01577f, -0.21267f, 0.97671f)),
        ("j_sebo_c", "j_sebo_b", new(-0.02129f, -0.00427f, -0.14005f, 0.98991f)),
        ("j_kubi", "j_sebo_c", new(0.00951f, 0.01173f, 0.14558f, 0.98923f)),
        ("j_kao", "j_kubi", new(-0.05085f, -0.05224f, 0.35930f, 0.93037f)),
        ("j_mune_l", "j_sebo_b", new(-0.84333f, -0.53174f, -0.02617f, 0.07318f)),
        ("j_mune_r", "j_sebo_b", new(0.84340f, 0.53319f, -0.01866f, 0.06353f)),
        ("j_sako_l", "j_sebo_c", new(-0.35828f, -0.42240f, -0.66411f, 0.50217f)),
        ("j_ude_a_l", "j_sako_l", new(-0.36779f, 0.49364f, -0.27684f, 0.73784f)),
        ("j_ude_b_l", "j_ude_a_l", new(-0.05487f, -0.02469f, -0.91936f, 0.38880f)),
        ("j_te_l", "j_ude_b_l", new(-0.21844f, 0.21100f, 0.07875f, 0.94951f)),
        ("j_oya_a_l", "j_te_l", new(0.84474f, -0.40934f, -0.32359f, 0.11895f)),
        ("j_oya_b_l", "j_oya_a_l", new(-0.01612f, -0.08212f, -0.19196f, 0.97783f)),
        ("j_hito_a_l", "j_te_l", new(0.70490f, -0.08380f, -0.01689f, 0.70414f)),
        ("j_hito_b_l", "j_hito_a_l", new(0.00001f, -0.00001f, -0.26043f, 0.96549f)),
        ("iv_hito_c_l", "j_hito_b_l", new(-0.00000f, 0.00000f, 0.00000f, 1.00000f)),
        ("j_naka_a_l", "j_te_l", new(0.71131f, -0.03899f, 0.05607f, 0.69955f)),
        ("j_naka_b_l", "j_naka_a_l", new(-0.00000f, 0.00001f, -0.31098f, 0.95042f)),
        ("iv_naka_c_l", "j_naka_b_l", new(0.00000f, -0.00000f, -0.00000f, 1.00000f)),
        ("j_kusu_a_l", "j_te_l", new(0.70041f, -0.06104f, 0.03563f, 0.71023f)),
        ("j_kusu_b_l", "j_kusu_a_l", new(-0.00000f, -0.00000f, -0.26040f, 0.96550f)),
        ("iv_kusu_c_l", "j_kusu_b_l", new(-0.00000f, 0.00001f, 0.00000f, 1.00000f)),
        ("j_ko_a_l", "j_te_l", new(0.69241f, 0.00101f, 0.10319f, 0.71409f)),
        ("j_ko_b_l", "j_ko_a_l", new(-0.00000f, 0.00000f, -0.24033f, 0.97069f)),
        ("iv_ko_c_l", "j_ko_b_l", new(0.00000f, -0.00000f, 0.00000f, 1.00000f)),
        ("j_sako_r", "j_sebo_c", new(0.53998f, 0.48333f, -0.48741f, 0.48707f)),
        ("j_ude_a_r", "j_sako_r", new(0.61900f, -0.58035f, -0.16467f, 0.50291f)),
        ("j_ude_b_r", "j_ude_a_r", new(0.11135f, -0.65219f, -0.61139f, 0.43411f)),
        ("j_te_r", "j_ude_b_r", new(-0.20224f, -0.12768f, 0.15259f, 0.95891f)),
        ("j_oya_a_r", "j_te_r", new(-0.82353f, 0.28329f, -0.27411f, 0.40792f)),
        ("j_oya_b_r", "j_oya_a_r", new(-0.00000f, 0.00000f, -0.20355f, 0.97906f)),
        ("j_hito_a_r", "j_te_r", new(-0.71288f, -0.00555f, 0.00178f, 0.70126f)),
        ("j_hito_b_r", "j_hito_a_r", new(-0.00000f, 0.00000f, -0.32036f, 0.94730f)),
        ("iv_hito_c_r", "j_hito_b_r", new(0.00000f, -0.00000f, -0.00000f, 1.00000f)),
        ("j_naka_a_r", "j_te_r", new(-0.72172f, -0.11509f, -0.05789f, 0.68009f)),
        ("j_naka_b_r", "j_naka_a_r", new(-0.00000f, 0.00001f, -0.10174f, 0.99481f)),
        ("iv_naka_c_r", "j_naka_b_r", new(0.00000f, -0.00001f, -0.13161f, 0.99130f)),
        ("j_kusu_a_r", "j_te_r", new(-0.69526f, -0.13613f, -0.13984f, 0.69175f)),
        ("j_kusu_b_r", "j_kusu_a_r", new(-0.00000f, 0.00001f, -0.06630f, 0.99780f)),
        ("iv_kusu_c_r", "j_kusu_b_r", new(0.00000f, -0.00000f, -0.13538f, 0.99079f)),
        ("j_ko_a_r", "j_te_r", new(-0.66644f, -0.15734f, -0.11815f, 0.71912f)),
        ("j_ko_b_r", "j_ko_a_r", new(-0.00000f, 0.00001f, -0.17802f, 0.98403f)),
        ("iv_ko_c_r", "j_ko_b_r", new(0.00000f, -0.00000f, -0.13984f, 0.99017f)),
    };
    /// <summary>The cleavage: where the shaft comes in under it, and the way up it - against j_sebo_c (model units).</summary>
    internal static readonly Vector3 SpotAt = new(-0.09155f, 0.05973f, -0.00091f), SpotWay = new(0.94911f, -0.30453f, 0.08038f);
    /// <summary>(Lining up) the breasts' middle from the shaft's middle bone - in the giver's facing axes.</summary>
    internal static readonly Vector3 LineUpOffset = new(0.01762f, -0.00073f, -0.05539f);
}
