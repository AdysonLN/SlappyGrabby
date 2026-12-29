using System;

namespace GrabbySlappy;

/// <summary>A small hop up onto what somebody needs to stand on, and one down again, their head round to what they're at.</summary>
internal sealed class LeanHop {
    private const float Takes = .46f;                            // (seconds)
    private float to;
    /// <summary>The head round from the chest, degrees.</summary>
    internal float Look { get; private set; }
    /// <summary>Stood on something: so high over the floor, in the model's metres.</summary>
    internal float Rise { get; private set; }
    /// <summary>How far up onto it, 0 to 1.</summary>
    internal float Rises { get; private set; }
    internal bool On => Look != 0 || Rises > 0;

    internal void Clear() => (Look, Rise, Rises) = (0, 0, 0);

    /// <param name="high">What they're to stand on. 0: the floor.</param>
    /// <param name="look">How far round the head's to be.</param>
    /// <param name="at">They're at something.</param>
    /// <param name="unit">How big they are.</param>
    internal void Step(float high, float look, bool at, float unit, float dt) {
        if(high > 0) to = Rises <= 0 ? high : to + (high - to) * (1 - MathF.Exp(-dt * 8));
        Rises = Math.Clamp(Rises + (high > 0 ? 1 : -1) * dt / Takes, 0, 1);
        var hop = MathF.Sin(MathF.PI * Rises);
        Rise = Rises <= 0 ? 0 : to * SmoothStep(Rises) + .045f * unit * hop * hop;
        Look += (look - Look) * (1 - MathF.Exp(-dt * 7));
        if(!at && MathF.Abs(Look) < .05f) Look = 0;
    }
}
