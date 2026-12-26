using System;
using System.Linq;

namespace GrabbySlappy;

/// <summary>Which bones a body's shaft is made of.</summary>
internal static class ShaftBones {
    internal const int PenisNone = -1, PenisErect = 0, PenisFlaccid = 1;
    internal const float TipPointMost = 0.3f;     // (the clicked tip: this far from its bone at most, m)
    internal static string TipBone(int mode) => mode == PenisFlaccid ? "iv_funyachin_phy_d" : "iv_ochinko_f";

    internal static readonly string[] ErectBones = { "iv_ochinko_a", "iv_ochinko_b", "iv_ochinko_c", "iv_ochinko_d", "iv_ochinko_e", "iv_ochinko_f" };
    internal static readonly string[] FlaccidBones = { "iv_funyachin_phy_a", "iv_funyachin_phy_b", "iv_funyachin_phy_c", "iv_funyachin_phy_d" };
    internal static int PenisZone { get; } = Array.FindIndex(ZoneDef.All, z => z.Kind == ZoneKind.Penis);

    /// <summary>The shaft's bones, base to tip - the erect ones, unless they're shrunk away (then the soft ones).</summary>
    internal static bool DpsChain(nint actor, out int[] chain) => DpsChain(actor, out chain, out _);

    internal static unsafe bool DpsChain(nint actor, out int[] chain, out int which) {
        chain = [];
        which = 0;
        var pose = Pose(actor, out _);
        if(pose == null) return false;
        var names = BoneNames(HandBody(actor), pose);
        var rig = Skeletons.Of(pose);
        var chains = rig.ShaftChains ??= ShaftNames.Select(c => c.Where(names.ContainsKey).Select(n => names[n]).ToArray()).ToArray();
        for(var c = 0; c < chains.Length; c++) {
            if(chains[c].Length < 3) continue;
            if(PeekModel(pose, chains[c][0], out var first) && MathF.Abs(first.Scale.X) < 0.2f) continue;   // (not the one showing)
            (chain, which) = (chains[c], c);
            return true;
        }
        return false;
    }
    private static readonly string[][] ShaftNames = ZoneDef.All.First(z => z.Kind == ZoneKind.Penis).Chains!;
}

internal sealed partial class Rig {
    internal int[][]? ShaftChains;                    // (ShaftBones.DpsChain: the shaft's bones, the erect one's and the soft one's)
}
