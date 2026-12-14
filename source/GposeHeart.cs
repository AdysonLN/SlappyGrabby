using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace GrabbySlappy;

// GPose: the actors posed there come too - and whoever's hole one came in is full, as yours is. The heart goes by the
// actor you target there: its Push out pushes theirs out, its Cum makes them come (if they have a penis on).
public sealed partial class Plugin {
    private readonly ConcurrentDictionary<nint, bool[]> gposeFilled = new();   // (a GPose actor's pussy / anus: came in)

    /// <summary>The GPose actor you target - not the one the plugin goes by as you (0: none, or out of GPose).</summary>
    private nint HeartGposeActor() {
        if(!Client.IsGPosing || Targets.GPoseTarget is not Dalamud.Game.ClientState.Objects.Types.ICharacter t || t.ObjectIndex < 200) return 0;
        return t.Address == (SelfActor()?.Address ?? 0) ? 0 : t.Address;
    }

    /// <summary>That actor wears a penis - read off their skin (not read yet: asked for, and not till it is).</summary>
    private bool GposeActorHasPenis(nint actor) {
        if(actor == 0 || DrawnLalafell(actor)) return false;
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) { RequestSkin(actor); return penisModes.TryGetValue(actor, out var was) && was.Mode != PenisNone; }
        return PenisModeOf(actor) != PenisNone;
    }

    private bool GposeActorFilled(nint actor) => actor != 0 && gposeFilled.TryGetValue(actor, out var f) && (f[0] || f[1]);

    /// <summary>(GPose) whoever this one's in now - their pussy or anus filled.</summary>
    private void MarkGposeFilled(nint giver) {
        if(!Client.IsGPosing || giver == 0) return;
        var me = SelfActor()?.Address ?? 0;
        foreach(var (from, on, which, _) in dpsNow) {
            if(from != giver || on == me || on == giver || which is not (0 or 1)) continue;
            gposeFilled.GetOrAdd(on, _ => new bool[2])[which] = true;
            if(LoggingOn) Log.Warning($"[gpose] {NameOf(on)}: hole {which} filled");
        }
    }

    /// <summary>(The heart's Cum, a GPose actor targeted) they come - in a hole, throbbing in it; else shooting.</summary>
    private void GposeActorClimax(nint actor) {
        var inside = false;
        foreach(var (from, on, which, _) in dpsNow) if(from == actor && !DpsHand(which) && !OralLicked(from, on, which)) { inside = true; break; }
        OtherClimaxStart(actor, inside);
    }

    /// <summary>(The heart's Push out, a GPose actor targeted) theirs pushed out - the anus first, if both.</summary>
    private void GposeActorPushOut(nint actor) {
        if(!gposeFilled.TryGetValue(actor, out var f)) return;
        var hole = f[1] ? 1 : 0;
        if(DpsHoleFor(actor, hole) is not { Set: true }) { Say("[Slappy & Grabby] set up that hole first (Configure Holes)"); return; }
        floodExtremeNext = false;
        pendingFloodActor = actor;
        floodRestart = hole;
        f[hole] = false;
    }

    /// <summary>(The GPose group climax) every posed actor giving comes with it - not you (yours is your own), not your copy.</summary>
    private void GposeGroupClimax(nint me) {
        if(!Client.IsGPosing) return;
        var came = new HashSet<nint> { me, testClone };
        foreach(var (from, on, which, _) in dpsNow) {
            if(OralLicked(from, on, which) || !came.Add(from) || !GposeActorHasPenis(from)) continue;
            OtherClimaxStart(from, !DpsHand(which));
        }
    }
}
