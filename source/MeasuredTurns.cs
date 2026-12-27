using System.Linq;

namespace GrabbySlappy;

/// <summary>Whose bodies are measured before the others': the ones you have hold of, and whoever a shot could land on.</summary>
internal sealed class MeasuredTurns(Holds holds, Grabbing grabbing, Carrying carrying, Leashes leashes, ShotHits shotHits, Scene scene, DpsSpeeds dpsSpeeds) {
    /// <summary>Held or carried by you, or on a leash of yours (GPose: on any there).</summary>
    internal MeasuredTie Tied(nint actor) {
        if(grabbing.PressedPart?.Actor == actor || holds.ActingNow.Hands[0]?.Actor == actor || holds.ActingNow.Hands[1]?.Actor == actor || carrying.CarryInvolves(actor)) return MeasuredTie.Held;
        foreach(var (_, line) in leashes.PosedNow) if(line.Actor == actor) return MeasuredTie.Leashed;
        return leashes.LeashLineOf(actor) != null ? MeasuredTie.Leashed : MeasuredTie.None;
    }

    /// <summary>(UI) whoever a shot in the air could land on, and everyone in a DPS with you (before the first one).</summary>
    internal nint[] ShotAt() {
        var shot = shotHits.People;
        if(shot.Count == 0 && scene.Dps.Count == 0) return [];
        var group = dpsSpeeds.Group();
        if(group.Count > 0) group.Add(SelfActor()?.Address ?? 0);
        return shot.Concat(group).Distinct().Where(a => a != 0 && ObjectAlive(a)).ToArray();
    }
}
