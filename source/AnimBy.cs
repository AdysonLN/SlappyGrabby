namespace GrabbySlappy;

/// <summary>What of somebody's animation is another plugin's just now (its IPC: Anim.Hold, Anim.HoldPlace, GPose's Timing). None of it: ours.</summary>
/// <param name="Held">It has them in an animation of its own: it places them, too.</param>
/// <param name="Timed">Where it plays from is its: not started over here.</param>
/// <param name="Speed">How fast it plays is its, too: no DPS speed, no climax sequence on it.</param>
/// <param name="Posed">In a DPS it posed in GPose: neither.</param>
/// <param name="Pace">How fast it says it plays, our speed to go on top. Null: it hasn't said, or doesn't hold them.</param>
internal readonly record struct AnimBy(bool Held, bool Timed, bool Speed, bool Posed, float? Pace);
