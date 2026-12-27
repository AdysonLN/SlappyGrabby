namespace GrabbySlappy;

internal sealed partial class ClimaxHearts {
    /// <summary>The heart (0), its Cum (1), Clean up (2) or Push out (3) pressed - done as the next frame's drawn: who's in
    /// whom is looked at anew there, one of the last frame may be gone by now.</summary>
    internal bool Press(int what) {
        var can = Ask();
        if(what is < 0 or > 3 || (can & 1 << what) == 0) return false;
        return QueuePress(what);
    }

    /// <summary>As the heart's Cum with that actor targeted.</summary>
    internal bool GposeActorCum(nint actor) {
        if(actor == 0) return false;
        var me = SelfActor()?.Address ?? 0;
        var now = clock.Elapsed.TotalSeconds;
        if(actor == me && (climaxes.ClimaxOn || climaxes.SoloSeqOn)) return false;
        climaxes.HeartCumFor(actor, me, now);
        return true;
    }

    internal bool GposePushOut(nint actor) => actor != 0 && drips.GposeActorFilled(actor) && GposeActorPushOut(actor);

    internal bool GposeCleanUp(nint actor) {
        if(actor == 0) return false;
        keptFluid.AskClean(actor);
        return true;
    }

    /// <summary>As the big heart in a DPS: everyone posed in one comes together.</summary>
    internal bool StartGposeGroupClimax() {
        if(SelfActor() == null || SelfLalafell || sequence.SequenceOn || dpsSpeeds.Group().Count == 0) return false;
        HeartClimax(true, clock.Elapsed.TotalSeconds);
        return sequence.SequenceOn;
    }
}
