namespace GrabbySlappy;

/// <summary>What's counted of a DPS (the statistics): yours only, given and taken. There's one with every impact, so they aren't written one by
/// one: what waits is taken now and then, and as the plugin's unloaded (StatCounts).</summary>
/// <param name="yours">Your settings: the counts are kept in there.</param>
internal sealed class Tally(Settings yours) {
    /// <summary>Something's counted that nobody has written yet.</summary>
    internal bool Waiting { get; private set; }
    private double takenAt;

    /// <summary>An impact: whose shaft, on whom.</summary>
    internal void Impact(nint from, nint on) {
        if(You() is not { } me) return;
        if(from == me) Counted(ref yours.StatImpactsGiven);
        if(on == me) Counted(ref yours.StatImpactsTaken);
    }

    /// <summary>Your mouth on theirs: given. Yours in a mouth: received.</summary>
    internal void Suck(nint from, nint on) {
        if(You() is not { } me) return;
        if(on == me) Counted(ref yours.StatSucksGiven);
        if(from == me) Counted(ref yours.StatSucksTaken);
    }

    /// <summary>Your hand on someone else's: given. Any hand on yours, your own too: received.</summary>
    internal void Stroke(nint from, nint on) {
        if(You() is not { } me) return;
        if(from == me) Counted(ref yours.StatStrokesTaken);
        else if(on == me) Counted(ref yours.StatStrokesGiven);
    }

    /// <summary>One more.</summary>
    private void Counted(ref int count) { count++; Waiting = true; }

    private nint? You() => yours.StatsOn ? SelfActor()?.Address : null;

    /// <summary>Something waits, and nothing's been taken for so many seconds.</summary>
    internal bool Due(double now, double every) => Waiting && now - takenAt > every;

    /// <summary>All of it is being written: nothing waits any more.</summary>
    internal void Take(double now) { Waiting = false; takenAt = now; }
}
