using System;
using System.Collections.Generic;

namespace SlappyProps;

// How strong a drink is, as on its label: 0 to 1, how much of it's alcohol. Poured together, it's shared out by how much there is
// of each. What gets you drunk is how much of that you've swallowed: 18 ml of vodka does what 144 ml of beer does.
internal static class RpStrength {
    /// <summary>What's in one when it's first taken out.</summary>
    internal static float Of(string type, float own = 0) => own > 0 ? own : Known.GetValueOrDefault(type);
    private static readonly Dictionary<string, float> Known = new() {
        ["rp_rocks"] = .40f, ["rp_shot"] = .40f, ["rp_bottle"] = .45f, ["rp_decanter"] = .40f, ["rp_martini"] = .28f, ["rp_coupe"] = .20f,
        ["rp_wine"] = .13f, ["rp_highball"] = .10f, ["rp_shaker"] = .22f,
    };

    /// <summary>How strong it is once more's gone in.</summary>
    internal static float Mixed(float ml, float strength, float added, float addedStrength) =>
        ml + added < 1e-4f ? addedStrength : (ml * strength + added * addedStrength) / (ml + added);

    private const float DrinkMl = 18;                      // (so much alcohol counts as one drink: a game's measure, not a doctor's)
    /// <summary>What a mouthful comes to, in drinks. <paramref name="mood"/>: how fast it goes to your head, 1 as it is, 0 never.</summary>
    internal static float Drinks(float ml, float strength, float mood) => MathF.Max(0, ml) * Math.Clamp(strength, 0, 1) / DrinkMl * mood;
    /// <summary>A glass of water's worth of something soft takes half a drink off.</summary>
    internal static float Sobers(float ml, float strength) => strength < .005f ? ml / 250 * .5f : 0;

    internal static string Name(float s) => s switch { < .005f => "No alcohol", < .08f => "Light", < .16f => "Medium", < .30f => "Strong", _ => "Very strong" };
}
