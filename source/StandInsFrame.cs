namespace GrabbySlappy;

/// <summary>The stand-ins, frame by frame, and what's done again for all we've made once Penumbra has started again.</summary>
internal sealed class StandInsFrame(StandIns standIns, PropModels propModels, ActorLooks actorLooks, Companions companions, TestCopy copyForTests, Actors ownActors) {
    /// <summary>Every frame (UI): the stand-ins. Penumbra started again: whatever of ours it had is given to it again.</summary>
    internal void Update() {
        if(PluginStarts.Penumbra()) {
            propModels.PenumbraStarted();                // (the props' too: RpWeapon.cs)
            Log.Information("[leash] Penumbra started again - every stand-in made again");
            actorLooks.PenumbraStarted();
            LinksAgain();
            standIns.PenumbraStarted();
        }
        standIns.Update();
    }

    /// <summary>(Penumbra started again: it doesn't know any more whose copy each is, nor do Glamourer and Customize+, which ask it) every copy
    /// linked as it was made: the test copy and an actor that follows your look to you, a pair's to them.</summary>
    private void LinksAgain() {
        if(Objects.LocalPlayer is { } self) {
            companions.LinkAgain(copyForTests.Address, self.Address);
            foreach(var a in ownActors.All) if(a is { Name.Length: 0, Look: null }) companions.LinkAgain(a.Address, self.Address);
        }
        companions.LinkPairsAgain();
    }
}
