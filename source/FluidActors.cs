using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// Your actors' liquids (GPose, Actor Control): each by its own Liquids settings (edited with the actor picked) - squirting
// and milk as it comes, dripping in a DPS as you do. Not your pairs' (theirs come from them), not your own copy.
public sealed partial class Plugin {
    private readonly List<(nint Who, bool Milk, double At)> actorFluidPending = new();
    private readonly Dictionary<nint, (double Fingered, double Dps)> actorDripSince = ByAddress.Map<(double Fingered, double Dps)>();

    /// <summary>An actor of yours that has liquids of its own: posed in GPose or one you've brought out - not you, not a
    /// pair, not a Lalafell.</summary>
    private unsafe bool FluidActor(nint who) {
        if(who == 0 || !SceneMode || who == (SelfActor()?.Address ?? 0) || !ObjectAlive(who) || DrawnLalafell(who)) return false;
        if(RemoteFor(who) != null || gposePairs.ContainsKey(who)) return false;
        if(gposeSettings.TryGetValue(who, out var own) && ReferenceEquals(own, mainConfig)) return false;   // (your own character, posed as someone else)
        if(Array.IndexOf(actorAddresses, who) >= 0) return true;
        return Client.IsGPosing && ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)who)->ObjectIndex >= 200;
    }

    /// <summary>The actor squirts (false: no pussy spot or hole set up on it).</summary>
    internal bool ActorSquirtStart(nint who) {
        if(!CumOn || !FluidActor(who)) return false;
        if(!SettingsFor(who).SquirtSpotSet && DpsHoleFor(who, 0) is not { Set: true }) return false;
        RunStart(OtherFluidsOf(who).Squirt);
        return true;
    }

    /// <summary>The actor's breasts squirt milk.</summary>
    internal bool ActorMilkStart(nint who) {
        if(!CumOn || !FluidActor(who)) return false;
        RunStart(OtherFluidsOf(who).Milk);
        return true;
    }

    internal bool ActorMilkFlowing(nint who) => otherFluids.TryGetValue(who, out var runs) && runs.Milk.Flowing(clock.Elapsed.TotalSeconds);

    /// <summary>An actor came: squirting (a pussy, ticked) and milk (ticked - not when it's the heart's Cum / Squirt button).</summary>
    private void ActorFluidsOnClimax(nint who, double delay = 0.3) {
        if(!CumOn || !FluidActor(who)) return;
        var s = SettingsFor(who);
        var now = clock.Elapsed.TotalSeconds;
        var runs = OtherFluidsOf(who);
        bool Waiting(bool milk) => actorFluidPending.Exists(p => p.Who == who && p.Milk == milk);
        if(s.SquirtOnClimax && FingeredInWords(who) && !runs.Squirt.Flowing(now) && !Waiting(false)) actorFluidPending.Add((who, false, now + delay));
        if(s.LactateOnClimax && !fromHeartButton && !runs.Milk.Flowing(now) && !Waiting(true)) actorFluidPending.Add((who, true, now + delay));
    }

    /// <summary>(The bone update, before the pairs') your actors' liquids: started when their climax peaks; dripping in a
    /// DPS as yours do - milk round a shaft or half a minute in, the pussy fingered half a minute.</summary>
    private void ApplyActorFluids() {
        var now = clock.Elapsed.TotalSeconds;
        for(var i = actorFluidPending.Count - 1; i >= 0; i--) {
            var (who, milk, at) = actorFluidPending[i];
            if(now < at) continue;
            actorFluidPending.RemoveAt(i);
            if(milk) ActorMilkStart(who); else ActorSquirtStart(who);
        }
        if(!SceneMode) { actorDripSince.Clear(); return; }
        var ok = config.Enabled && CumOn;
        var inOne = new HashSet<nint>();
        foreach(var (from, on, _, _) in scene.Dps) { inOne.Add(from); inOne.Add(on); }
        foreach(var (_, on) in grabTitsNow) inOne.Add(on);   // (Grab Tits on one: drips as in a titjob)
        foreach(var who in inOne) {
            if(!FluidActor(who)) continue;
            var s = SettingsFor(who);
            var titjob = ok && s.MilkDrips && TakingTits(who);
            var inDps = ok && s.MilkDripsDps && InOwnDps(who);
            var fingered = ok && s.PussyDrips && FingeredInWords(who) && PussyFingered(who);
            var (fingeredSince, dpsSince) = actorDripSince.TryGetValue(who, out var was) ? was : (-1.0, -1.0);
            fingeredSince = fingered ? (fingeredSince < 0 ? now : fingeredSince) : -1;
            dpsSince = inDps ? (dpsSince < 0 ? now : dpsSince) : -1;
            ByAddress.MakeRoom(actorDripSince, 32, who);
            actorDripSince[who] = (fingeredSince, dpsSince);
            if(!(titjob || inDps || fingered) && !otherFluids.ContainsKey(who)) continue;
            var runs = OtherFluidsOf(who);
            runs.Milk.Steady = titjob || (inDps && now - dpsSince >= 30);
            if(runs.Milk.Steady) runs.Milk.DripUntil = Math.Max(runs.Milk.DripUntil, now + 0.5);
            runs.Squirt.Steady = fingered && now - fingeredSince >= 30;
            if(runs.Squirt.Steady && (s.SquirtSpotSet || DpsHoleFor(who, 0) is { Set: true })) runs.Squirt.DripUntil = Math.Max(runs.Squirt.DripUntil, now + 0.5);
        }
        // (out of every DPS: no more dripping on and on)
        foreach(var (who, runs) in otherFluids) {
            if(inOne.Contains(who) || !FluidActor(who)) continue;
            runs.Milk.Steady = runs.Squirt.Steady = false;
            actorDripSince.Remove(who);
        }
    }

    /// <summary>(Dev) how many stand-in actors the cum has on screen now - and how many pieces they carry.</summary>
    internal void SayCumActors() {
        var (made, ready, shown, kept) = propModels.Liquids();
        int flying = 0, settling = 0, strands = 0;
        foreach(var p in shotPieces) { if(p.Stage == 1) flying++; else if(p.Stage is 2 or 3 or 4 or 5) settling++; }
        foreach(var s in cumStrands) if(s.On) strands++;
        Chat.Print($"[Slappy & Grabby] cum actors: {shown} shown ({ready} ready, {made} made - {kept} of them for what's kept). Pieces: {keptFluid.Count} kept, {flying} flying, {settling} settling, {strands} strands.");
    }
}
