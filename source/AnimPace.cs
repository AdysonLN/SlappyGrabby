namespace GrabbySlappy;

/// <summary>Which speed is an animation's own, under the DPS speed and the climax sequence: as it was found - or, while the
/// other plugin that holds them says how fast they play (Anim.Pace), that. Nothing of the game in it: tests/AnimPace.</summary>
internal static class AnimPace {
    private const float Least = 0.05f, Most = 8f;

    /// <summary>A rate it can give (anything else: as if it hadn't).</summary>
    public static bool Ok(float rate) => rate is >= Least and <= Most;   // (no number, no end to it: neither)

    /// <summary>The rate one plays at by its doing - null: none told lately, or it doesn't hold this one, or hasn't named it (one
    /// it holds in place only, playing something of their own).</summary>
    public static float? Of(float rate, bool told, bool held, bool named) => told && held && named ? rate : null;

    /// <summary>What's kept as its own: what it was found at - but never a rate of the other plugin's, that's 1.</summary>
    public static float Own(float? pace, float found) => pace == null && float.IsFinite(found) && found > 0 ? found : 1f;

    /// <summary>What it's sped up from now: the rate as it is now, else its own as kept.</summary>
    public static float From(float? pace, float own) => pace ?? own;

    /// <summary>What it's put back at: the same - but one on its way out isn't the other plugin's any more (the emote before
    /// its animation), and nobody would take the rate off it again: its own.</summary>
    public static float Back(float? pace, float own, bool leaving) => leaving ? own : From(pace, own);
}
