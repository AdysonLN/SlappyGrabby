namespace GrabbySlappy;

/// <summary>The climax sequence of a DPS (TimelineSequence.cs) is played by everyone in it, as their animations go together -
/// but it's the climax of whoever pressed their heart, nobody else's: what of it is yours.</summary>
internal sealed class SharedClimax {
    /// <summary>You come with it: your own heart pressed - it started it, or was pressed while someone else's built up.</summary>
    internal bool Yours { get; private set; }
    // (the pair whose heart started it here: only ever compared with who's in it, and gone when it's over. Passed on by one
    // between you: that one - nothing sent says whose it was first)
    private nint askedBy;

    internal void Begin(nint by) { Yours = by == 0; askedBy = by; }
    internal void Join() => Yours = true;
    internal void Over() { Yours = false; askedBy = 0; }

    /// <summary>This one's brought to it here. A pair never is: their own plugin does it, and says so.
    /// <paramref name="scene"/>: yours to bring - in GPose everyone posed, out of it another plugin's own characters.</summary>
    internal bool BroughtHere(nint actor, nint me, bool scene) => Yours && actor != 0 && (scene || actor == me);

    /// <summary>How far gone this one looks through it: all the way whose climax it is - else only going along with it.</summary>
    internal float Mood(float mood, nint actor, nint me, bool scene) =>
        IsOf(actor, me, scene) ? mood : mood < 0 ? 0.4f : System.Math.Min(mood, 0.75f);

    /// <summary>It's this one's climax, brought on here or by their own plugin.</summary>
    internal bool IsOf(nint actor, nint me, bool scene) => BroughtHere(actor, me, scene) || (actor != 0 && actor == askedBy);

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
