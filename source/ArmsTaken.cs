namespace GrabbySlappy;

/// <summary>What else has hold of somebody's arms and back: what the arms (Arms, ArmHold.cs) don't know themselves and are told (ArmNeeds).</summary>
internal sealed class ArmsTaken(Settings config, Holds holds, Pairs pairs, PhoneBodies phoneBodies, Kissing kissing, Scene scene, Balloons balloons, Signs signs, LeashArms leashArms,
    Fight fight, Toybox toybox, PropHands propHands, Leans leans) {
    private Holds.Slots hands => holds.ActingNow.Hands;

    /// <summary>A pair's hands are on something, or somebody's have hold of theirs.</summary>
    internal bool Holding(nint actor) => pairs.For(actor)?.Hands is { } theirs && (theirs[0] != null || theirs[1] != null) ||
        holds.Partners.TryGetValue(actor, out var held) && (held[0] != null || held[1] != null);

    /// <summary>Whether nothing else poses this arm: only then it's this one's to move.</summary>
    internal bool Free(nint actor, int side) {
        if(Client.IsGPosing || phoneBodies.InPhonePose(actor) || kissing.InPose(actor) || scene.InCarryPose(actor) || balloons.Dangles(actor) ||
           signs.InSign(actor, side) || holds.Partners.TryGetValue(actor, out var held) && held[side] != null ||
           leashArms.ArmBusy(actor, side)) return false;
        if(SelfActor()?.Address == actor ? fight.Active || hands[side] != null : pairs.For(actor)?.Fight is { } theirs && (theirs.In || theirs.Down)) return false;
        if(scene.Dps.Has(actor)) return false;
        foreach(var t in toybox.Now) if(t.Actor == actor && t.Toy.Side == side) return false;
        // (something in that hand, or it lies on a table, a wall: that's where it stays)
        return propHands.RpArmWeight(actor, side) is not > 0 && (leans.ArmsOf(actor) >> side & 1) == 0;
    }

    /// <summary>Whether you may lean for a hand: as HandsTwist asks for it.</summary>
    internal bool MayLean(nint actor) => config.GrabTwist && !scene.InCarryPose(actor) && !kissing.InPose(actor) &&
        !(hands[0] is { Stroking: true, Releasing: false } || hands[1] is { Stroking: true, Releasing: false });
}
