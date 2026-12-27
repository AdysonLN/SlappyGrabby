using System.Collections.Generic;

namespace GrabbySlappy;

/// <summary>Who has a reason to moan, and what their voice goes by (Voices).</summary>
internal sealed class Moaning(Scene scene, Voices voices, Climaxes climaxes, DpsFingers dpsFingers, HandDps dpsHands, GrabbedBreasts grabbedBreasts, ToyRemote toyRemote,
    ToyPosing toyPosing, TestToy testToy, Tally tally, StatCounts statCounts) {
    /// <summary>Every frame (UI): whoever's in something that's heard or felt, and what their voice goes by. What was counted is written now and then.</summary>
    internal void Update() {
        var now = clock.Elapsed.TotalSeconds;
        // (a hand's strokes are counted with no DPS on: not written for each)
        if(tally.Due(now, scene.Dps.Count == 0 ? 5 : 30)) statCounts.Write();
        using var lent1 = Spare.Set(out HashSet<nint> inIt);
        var strokes = scene.Strokes;
        // (the one with it in their mouth: no moans from that - their sucks and gags are its sounds)
        // (fingering her - or maybe, not known yet: from the fingers really in her, not the hand on its way - HandDps.cs)
        foreach(var (from, on, which, _) in scene.Dps) {
            if(!DpsLink.Hand(which) || (dpsFingers.Fingered(from) == false && !scene.Dps.Anal(from, on, which)) || strokes.FingersIn(from)) inIt.Add(from);
            if(which is not (2 or DpsLeftHand or DpsRightHand or DpsTits)) inIt.Add(on);
        }
        foreach(var (from, _, _, finger) in strokes) if(!finger || strokes.FingersIn(from)) inIt.Add(from);   // (a stroke this game wasn't told the DPS of: a pair on themselves)
        foreach(var (_, on) in grabbedBreasts.BreastGrabs()) inIt.Add(on);   // (their breasts played with: they moan)
        foreach(var run in toyRemote.Runs) if(run.Active) inIt.Add(run.Receiver);   // (their toys buzzing on a remote - RemoteToy.cs)
        foreach(var (toyOn, toySpot) in toyPosing.Taken()) if(toySpot != 2) inIt.Add(toyOn);   // (a Toybox toy in them, a sleeve or the wand on them)
        if(testToy.Working is 0 or 1 && SelfActor() is { } propOn) inIt.Add(propOn.Address);   // (the test prop in you)
        // (a mouth busy - a shaft in it, or licking: no moans out of it, whatever's done to them meanwhile - in a 69, say;
        // its sucks, gags and licks are its sounds)
        foreach(var (from, on, which, _) in scene.Dps) if(which == 2 && from != on && on != 0) inIt.Remove(on);
        using var lent2 = Spare.Map(out Dictionary<nint, Voices.Person> people);
        foreach(var who in inIt)
            people[who] = new(Silent: !ObjectAlive(who) || LalaGuard(who), dpsHands.StrokeRate(who), climaxes.SoloPaceOf(who),
                climaxes.HasSoloPace(who) && climaxes.Of(who).SoloT is >= 0 and < SoloBuild and var since ? SoloBuild - since : double.PositiveInfinity);
        voices.Update(people);
    }
}
