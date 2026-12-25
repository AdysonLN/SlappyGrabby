namespace GrabbySlappy;

/// <summary>The climax sequence of a DPS (TimelineSequence.cs) is played by everyone in it: what of it is yours.</summary>
internal sealed class SharedClimax {
    /// <summary>The heart again from then.</summary>
    internal double ReadyAt { get; private set; }
    private double cameFor = -1;   // (the climax whose coming the wait's been started from)
    private bool wasOn;            // (your climax sequence playing last frame - its end starts the wait)

    /// <summary>(Every frame, the heart drawn or not) the wait: 15 seconds from when you came in it, or from when it was
    /// stopped before that - while it plays, nothing to click, nothing greyed. One that's not yours: no wait.</summary>
    internal void Wait(double now, bool mine, double startedAt, double build) {
        if(mine && now - startedAt >= build && cameFor != startedAt) { cameFor = startedAt; ReadyAt = startedAt + build + 15; }
        if(wasOn && !mine && cameFor < 0) ReadyAt = now + 15;   // (stopped before coming)
        if(!mine) cameFor = -1;
        wasOn = mine;
    }
}
