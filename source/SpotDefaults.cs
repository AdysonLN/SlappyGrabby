using System.Numerics;

namespace GrabbySlappy;

/// <summary>DPS: the spots as they come, before anybody has set theirs up, and the bones they go by.</summary>
internal static class SpotDefaults {
    internal static readonly DpsHole DpsHandSpot = new() { Set = true };

    internal const int DpsTits = DpsLink.Tits;
    // (the point between the spot and the inside one almost at the inside one: the shaft only bunches up past that - 30 cm and
    // more up the cleavage, never reached - so the tip goes on out the top as it is)
    internal static readonly DpsHole DpsTitsSpot = new() { Set = true, At = TitsData.SpotAt, Way = TitsData.SpotWay, MidAlong = 0.95f };

    // (each breast's front from its bone, in the bone's own axes - with its size: m at scale 1, as the pose's body has it)
    internal static readonly Vector3 TitsFrontL = new(0.991f, 0.055f, -0.121f), TitsFrontR = new(0.991f, 0.055f, 0.121f);
    internal const float TitsBreastLength = 0.1193f;

    internal static string DpsBone(int which) => which == 2 ? "j_kao" : which == DpsLink.Tits ? "j_sebo_c" : "j_kosi";
    /// <summary>The bone inside the body a spot's way in heads for: the mid spine's (as the animations' rigs have the
    /// shaft's end follow), the neck's for the mouth.</summary>
    internal static string DpsInside(int which) => which == 2 ? "j_kubi" : which == DpsLink.Tits ? string.Empty : "j_sebo_b";   // (the breasts: none - straight up the cleavage)

    /// <summary>A spot as it comes (set up on one body - near enough on most; clicked / tuned on your own where not).</summary>
    internal static DpsHole DpsDefault(int which) => which switch {
        0 => new DpsHole { Set = true, At = new(0.18637f, -0.0107f, 0.00021f), Way = new(-0.99694f, 0.03958f, -0.06738f), StartBy = new(0f, 0f, -0.025f), MidAlong = 0.13f, Mid = new(0f, 0f, -0.006f) },
        1 => new DpsHole { Set = true, At = new(0.1739f, 0.04225f, -0.00756f), Way = new(-0.63795f, -0.18798f, -0.74678f), StartBy = new(0.007f, 0f, -0.005f), MidAlong = 0.13f, Mid = new(0f, 0f, 0.012f) },
        _ => new DpsHole { Set = true, At = new(0.06193f, 0.01775f, 0.00254f), Way = new(-0.13414f, -0.97653f, -0.16851f), InOut = 0f,
            StartBy = new(0f, -0.014f, 0f), Inside = new(0.008f, 0.164f, 0.060f), MidAlong = 0.05f, Mid = new(0f, 0.023f, -0.052f) },
    };

    internal static readonly DpsHole[] dpsDefaults = { DpsDefault(0), DpsDefault(1), DpsDefault(2) };

    // (where the way in heads for, against the spine bone: a little under and in front of it - as the animations' rigs
    // have the shaft's end; the mouth: the neck bone itself)
    internal static Vector3 DpsInsideAt(int which) => which == 2 ? Vector3.Zero : new Vector3(0f, -0.035f, 0.04f);
}
