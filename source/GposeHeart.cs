using System.Collections.Generic;

namespace GrabbySlappy;

// GPose: the actors posed there come too - and whoever's hole one came in is full, as yours is. The heart goes by the
// actor you target there: its Push out pushes theirs out, its Cum makes them come (if they have a penis on).
public sealed partial class Plugin {
    /// <summary>The GPose actor you target - the one your hands are there too (0: none, or out of GPose).</summary>
    // (...out of GPose: the actor of yours you control - Actor Controls, Actors.cs: the heart is its own the same way)
    private nint HeartGposeActor() =>
        Client.IsGPosing ? (Targets.GPoseTarget is Dalamud.Game.ClientState.Objects.Types.ICharacter { ObjectIndex: >= 200 } t ? t.Address : 0) : ActorHandsNow()?.Address ?? 0;

    /// <summary>That actor wears a penis - read off their skin (not read yet: asked for, and not till it is).</summary>
    private bool GposeActorHasPenis(nint actor) {
        if(actor == 0 || DrawnLalafell(actor)) return false;
        if(Skin(actor) is not { } cloud) { RequestSkin(actor); return penisModes.TryGetValue(actor, out var was) && was.Mode != PenisNone; }
        return PenisModeOf(actor) != PenisNone;
    }

    /// <summary>(The heart's Cum, a GPose actor targeted; an actor of yours controlled) they come, nobody else - as you do
    /// (SoloClimax): giving, in a hole, throbbing in it, else shooting; taking it, their body.</summary>
    private void GposeActorClimax(nint actor) {
        jets.ActorFluidsOnClimax(actor, fromHeartButton);   // (its liquids)
        var giving = false; var inside = false; var taking = false;
        foreach(var (from, on, which, _) in scene.Dps) {
            if(OralLicked(from, on, which) || HandFingers(from, on, which)) { if(from == actor) taking = true; continue; }   // (licked, fingered)
            var hole = !DpsLink.Hand(which) && which != DpsTits;
            if(from == actor) { giving = true; if(hole) inside = true; }
            else if(on == actor && hole) taking = true;
        }
        var shoots = giving || GposeActorHasPenis(actor);
        if(taking || !shoots) OtherReceiverStart(actor);
        if(!shoots) return;
        if(!inside && TitsComeLater(actor, () => OtherClimaxStart(actor, false))) return;
        OtherClimaxStart(actor, inside);
    }

    /// <summary>(The heart's Push out, a GPose actor targeted) theirs pushed out - the anus first, if both. False: not.</summary>
    private bool GposeActorPushOut(nint actor) {
        var hole = drips.PushOutHole(actor);
        if(hole < 0) return false;
        if(holeSpots.For(actor, hole) is not { Set: true }) { Say("[Slappy & Grabby] set up that hole first (Configure Holes)"); return false; }
        flood.AskActorFlood(actor, hole);
        drips.ActorPushedOut(actor, hole);
        return true;
    }

    /// <summary>(The GPose group climax) every posed actor giving comes with it - not you (yours is your own), not your copy.</summary>
    private void GposeGroupClimax(nint me) {
        if(!Client.IsGPosing) return;
        var came = new HashSet<nint> { me, copyForTests.Address };
        foreach(var (from, on, which, _) in scene.Dps) {
            jets.ActorFluidsOnClimax(on, fromHeartButton); jets.ActorFluidsOnClimax(from, fromHeartButton);   // (everyone in it: their liquids - each once)
            if(OralLicked(from, on, which) || !came.Add(from) || !GposeActorHasPenis(from)) continue;
            OtherClimaxStart(from, !DpsLink.Hand(which) && which != DpsTits);
        }
    }
}
