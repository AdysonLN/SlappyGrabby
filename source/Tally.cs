namespace GrabbySlappy;

public sealed partial class Plugin {
    // (impacts counted - yours: given, taken - and saved at most every half minute, not on every one)
    private bool statsUnsaved;
    private double impactsSavedAt;

    private void CountImpact(nint from, nint on) {
        if(SelfActor() is not { } me || !mainConfig.StatsOn) return;
        if(from == me.Address) { config.StatImpactsGiven++; statsUnsaved = true; }
        if(on == me.Address) { config.StatImpactsTaken++; statsUnsaved = true; }
    }

    // (sucks: given - your mouth; received - into theirs)
    private void CountSuck(nint from, nint on) {
        if(SelfActor() is not { } me || !mainConfig.StatsOn) return;
        if(on == me.Address) { config.StatSucksGiven++; statsUnsaved = true; }
        if(from == me.Address) { config.StatSucksTaken++; statsUnsaved = true; }
    }
}
