using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy;

// GPose: the actors posed there come too - and whoever's hole one came in is full, as yours is. The heart goes by the
// actor you target there: its Push out pushes theirs out, its Cum makes them come (if they have a penis on).
public sealed partial class Plugin {
    private readonly ConcurrentDictionary<nint, bool[]> gposeFilled = ByAddress.Shared<bool[]>();   // (a GPose actor's pussy / anus: came in)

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

    private bool GposeActorFilled(nint actor) => actor != 0 && gposeFilled.TryGetValue(actor, out var f) && (f[0] || f[1]);

    private int PushOutHole(nint actor) => gposeFilled.TryGetValue(actor, out var f) ? (f[1] ? 1 : 0) : -1;

    private void ActorPushedOut(nint actor, int hole) {
        if(gposeFilled.TryGetValue(actor, out var f)) f[hole] = false;
        FillDripStop(actor, hole);
    }

    private void ForgetFills() {
        gposeFilled.Clear();
        fillDrips.Clear();
    }

    /// <summary>Whoever this one's in now - their pussy or anus filled, and dripping from it a while (yours: done where
    /// you're filled; a pair's: their own plugin drips theirs and sends it - GPose, or no plugin of their own: here).</summary>
    private void MarkGposeFilled(nint giver) {
        if(giver == 0) return;
        var me = SelfActor()?.Address ?? 0;
        foreach(var (from, on, which, _) in scene.Dps) {
            if(from != giver || on == giver || which is not (0 or 1) || (on == me && !Client.IsGPosing)) continue;   // (GPose: whoever's yours as posed too - kept by actor)
            if(Client.IsGPosing || IsActor(on)) gposeFilled.GetOrAdd(on, _ => new bool[2])[which] = true;   // (an actor of yours, out of GPose: kept the same way)
            else if(RemoteFor(on) != null) continue;
            FillDripStart(on, which);
            Log.Event("fill", $"{Who(on)}: hole {which} filled");
        }
    }

    // ---------------------------------------------------------------- filled: it drips out a while after

    private const double FillDripFor = 60;
    private readonly ConcurrentDictionary<(nint Actor, int Hole), (double Until, double Next)> fillDrips = ByAddress.Shared<(nint Actor, int Hole), (double Until, double Next)>(k => k.Actor);
    private readonly Random fillRandom = new();

    /// <summary>A hole just filled: it drips - now, and every few seconds for a minute (till it's pushed out).</summary>
    private void FillDripStart(nint actor, int hole) {
        if(actor == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        fillDrips[(actor, hole)] = (now + FillDripFor, now + 1.5);
    }

    private void FillDripStop(nint actor, int hole) => fillDrips.TryRemove((actor, hole), out _);

    /// <summary>(The bone update) the filled holes dripping - one drip going at a time, so one started a frame.</summary>
    private void StepFillDrips(double now, bool flooding, int ropeHole) {
        if(fillDrips.IsEmpty) return;
        var me = SelfActor()?.Address ?? 0;
        foreach(var (key, (until, next)) in fillDrips) {
            if(now > until || !config.Enabled || (key.Actor != me && !ObjectAlive(key.Actor))) { fillDrips.TryRemove(key, out _); continue; }
            if(now < next || DripTestBusy || StringDripOn || flooding || (key.Actor == me && ropeHole == key.Hole)) continue;
            if(key.Actor == me && !Client.IsGPosing) {
                if(SelfLalafell || MyHole(key.Hole) is not { Set: true }) { fillDrips.TryRemove(key, out _); continue; }
                DripTestStart(key.Hole);
                HoleDripSent(key.Hole, false);   // (sent: your pairs see yours)
            } else {
                if(DrawnLalafell(key.Actor) || DpsHoleFor(key.Actor, key.Hole) is not { Set: true }) { fillDrips.TryRemove(key, out _); continue; }
                DripStartFor(key.Actor, key.Hole);
            }
            fillDrips[key] = (until, now + 4 + fillRandom.NextDouble() * 4);
            break;
        }
    }

    /// <summary>(The heart's Cum, a GPose actor targeted; an actor of yours controlled) they come, nobody else - as you do
    /// (SoloClimax): giving, in a hole, throbbing in it, else shooting; taking it, their body.</summary>
    private void GposeActorClimax(nint actor) {
        ActorFluidsOnClimax(actor);   // (its liquids)
        var giving = false; var inside = false; var taking = false;
        foreach(var (from, on, which, _) in scene.Dps) {
            if(OralLicked(from, on, which) || HandFingers(from, on, which)) { if(from == actor) taking = true; continue; }   // (licked, fingered)
            var hole = !DpsHand(which) && which != DpsTits;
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
        var hole = PushOutHole(actor);
        if(hole < 0) return false;
        if(DpsHoleFor(actor, hole) is not { Set: true }) { Say("[Slappy & Grabby] set up that hole first (Configure Holes)"); return false; }
        AskActorFlood(actor, hole);
        ActorPushedOut(actor, hole);
        return true;
    }

    /// <summary>(The GPose group climax) every posed actor giving comes with it - not you (yours is your own), not your copy.</summary>
    private void GposeGroupClimax(nint me) {
        if(!Client.IsGPosing) return;
        var came = new HashSet<nint> { me, copyForTests.Address };
        foreach(var (from, on, which, _) in scene.Dps) {
            ActorFluidsOnClimax(on); ActorFluidsOnClimax(from);   // (everyone in it: their liquids - each once)
            if(OralLicked(from, on, which) || !came.Add(from) || !GposeActorHasPenis(from)) continue;
            OtherClimaxStart(from, !DpsHand(which) && which != DpsTits);
        }
    }
}
