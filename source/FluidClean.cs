namespace GrabbySlappy;

/// <summary>Cleaning up: every liquid there is, each asked in turn. One made anew goes in here.</summary>
internal sealed class FluidClean(KeptFluid keptFluid, CumEyes cumEyes, PullOutRope pullOutRope, Shots shots, Puddles puddles, Flood flood, Drips drips, Strings strings) {
    /// <summary>(The bone update) the one clean-up there is: each of the liquids lets go of its own.</summary>
    /// <param name="who">Whose. 0: everybody's.</param>
    internal void CleanFluids(nint who, CleanOf of) {
        keptFluid.CleanKept(who);
        cumEyes.ClearCumEyes(who);
        if(of is CleanOf.All or CleanOf.Self) pullOutRope.ClearHoleUse();
        shots.CleanShots(who);
        if(of != CleanOf.Pair) shots.CleanStrands(who);   // (a pair's goes on settling here: once it's kept it's off with their next set, or its time's up)
        if(who != 0) return;
        // (on nobody: on the floor, or still coming out of somebody)
        puddles.CleanPuddles();
        flood.CleanFlood();
        drips.CleanDrips();
        strings.CleanString();
        pullOutRope.CleanRope();
    }
}
