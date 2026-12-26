using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

// The liquids seen by your pairs - and theirs here - only within 8 m of you:
//  - how they look and go (spots, thickness, aim, power) and what's going on now (dripping milk, a dripping pussy) are
//    sent as they are: someone coming near sees them at once;
//  - a squirt or milk coming is sent as it starts (one counted on) - over in a few seconds.
// And the drip puddles, as they lie (DripPuddle.cs).
internal sealed partial class Jets {
    private int squirtSent, milkSent;

    /// <summary>Yours: ",\"lq\":[squirts, milks, milk dripping, pussy dripping, squirt spot set, x, y, z, milk spot set, x, y, z,
    /// squirt thick, milk thick, squirt up, squirt side, milk up, milk side, squirt power, milk power]" - and the puddles.</summary>
    internal void FluidSyncState(StringBuilder text) {
        if(SelfLalafell) return;
        var c = mainConfig;
        fluidRuns.TryGetValue(0, out var mine);
        text.Append(",\"lq\":[").Append(squirtSent).Append(',').Append(milkSent).Append(',').Append(mine.Milk?.Steady == true ? 1 : 0).Append(',').Append(mine.Squirt?.Steady == true ? 1 : 0).Append(',');
        text.Append(c.SquirtSpotSet ? 1 : 0).Append(',').Number(c.SquirtSpot.X).Append(',').Number(c.SquirtSpot.Y).Append(',').Number(c.SquirtSpot.Z).Append(',');
        text.Append(c.MilkSpotSet ? 1 : 0).Append(',').Number(c.MilkSpot.X).Append(',').Number(c.MilkSpot.Y).Append(',').Number(c.MilkSpot.Z).Append(',');
        text.Number(c.SquirtThickness).Append(',').Number(c.MilkThickness).Append(',').Number(c.SquirtAim).Append(',').Number(c.SquirtAimSide).Append(',');
        text.Number(c.MilkAim).Append(',').Number(c.MilkAimSide).Append(',').Number(c.SquirtPower).Append(',').Number(c.MilkPower);
        // (milked by hand right now: which nipples - 0: not)
        var nowAt = clock.Elapsed.TotalSeconds;
        text.Append(',').Append(mine.Milk is { } milk && nowAt < milk.HandUntil && nowAt >= milk.FullUntil ? milk.Sides & 3 : 0).Append(']').Append(puddles.PuddleState);
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Who, bool Milk)> remoteFluidStarts = new();

    internal void ReceiveFluidSync(RemotePlayer remote, JsonElement d) {
        if(d.TryGetProperty("lq", out var lq) && lq.ValueKind == JsonValueKind.Array && lq.GetArrayLength() >= 20) {
            float At(int i) => lq[i].NumSingle(out var v) && float.IsFinite(v) ? v : 0f;
            var squirts = (int)At(0);
            var milks = (int)At(1);
            if(remote.Liquids.SquirtStarts >= 0 && squirts > remote.Liquids.SquirtStarts) Started(false);
            if(remote.Liquids.MilkStarts >= 0 && milks > remote.Liquids.MilkStarts) Started(true);
            void Started(bool milk) {
                if(remote.Owner == 0) return;
                while(remoteFluidStarts.Count >= 32) remoteFluidStarts.TryDequeue(out _);   // (nobody taking them: the oldest go)
                remoteFluidStarts.Enqueue((remote.Owner, milk));
            }
            remote.Liquids.SquirtStarts = squirts;
            remote.Liquids.MilkStarts = milks;
            remote.Liquids.MilkDripping = At(2) != 0;
            remote.Liquids.MilkByHand = lq.GetArrayLength() >= 21 ? (int)At(20) & 3 : 0;
            remote.Liquids.PussyDripping = At(3) != 0;
            Vector3 Spot(int i) => new(Math.Clamp(At(i), -3f, 3f), Math.Clamp(At(i + 1), -3f, 3f), Math.Clamp(At(i + 2), -3f, 3f));
            remote.Liquids.Fluids = new FluidLook {
                SquirtSet = At(4) != 0, SquirtSpot = Spot(5), MilkSet = At(8) != 0, MilkSpot = Spot(9),
                SquirtThick = Math.Clamp(At(12), 0.3f, 6f), MilkThick = Math.Clamp(At(13), 0.3f, 6f),
                SquirtAim = Math.Clamp(At(14), -60f, 60f), SquirtSide = Math.Clamp(At(15), -60f, 60f),
                MilkAim = Math.Clamp(At(16), -60f, 60f), MilkSide = Math.Clamp(At(17), -60f, 60f),
                SquirtPower = Math.Clamp(At(18), 0.3f, 2.5f), MilkPower = Math.Clamp(At(19), 0.3f, 2.5f),
            };
        } else { remote.Liquids.MilkByHand = 0; if(remote.Liquids.SquirtStarts < 0) { remote.Liquids.SquirtStarts = 0; remote.Liquids.MilkStarts = 0; } }
        // (their puddles: where, how wide - as they lie)
        if(d.TryGetProperty("pdl", out var pd) && pd.ValueKind == JsonValueKind.Array) {
            var list = new List<(int Hole, Vector3 At, float Width)>();
            foreach(var p in pd.EnumerateArray()) {
                if(p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 5 || list.Count >= 4) continue;
                if(!p[0].NumInt32(out var hole) || !p[1].NumSingle(out var x) || !p[2].NumSingle(out var y) || !p[3].NumSingle(out var z) || !p[4].NumSingle(out var w)) continue;
                if(!float.IsFinite(x + y + z + w)) continue;
                list.Add((Math.Clamp(hole, 0, 1), new Vector3(x, y, z), Math.Clamp(w, 0f, CumPuddleMost)));
            }
            remote.Liquids.Puddles = list.ToArray();
        } else remote.Liquids.Puddles = Array.Empty<(int, Vector3, float)>();
    }

    // ---------------------------------------------------------------- one pair of runs each (0: yours)

    private readonly Dictionary<nint, (FluidRun Squirt, FluidRun Milk)> fluidRuns = ByAddress.Map<(FluidRun Squirt, FluidRun Milk)>();

    private (FluidRun Squirt, FluidRun Milk) FluidRunsOf(nint who) {
        if(!fluidRuns.TryGetValue(who, out var runs)) {
            // (MakeRoom would drop yours: 0 isn't an address)
            if(fluidRuns.Count >= 16)
                foreach(var actor in fluidRuns.Keys) if(actor != 0 && !Presence.Has(actor)) fluidRuns.Remove(actor);
            fluidRuns[who] = runs = (new FluidRun(SquirtType, FluidSlots.Squirt, 128, 12, who), new FluidRun(MilkType, FluidSlots.Milk, 108, 16, who));
        }
        return runs;
    }

    /// <summary>(The bone update) your pairs' liquids: started as they come, dripping as they say - shown within 8 m.</summary>
    internal void ApplyOthersFluids() {
        var now = clock.Elapsed.TotalSeconds;
        while(remoteFluidStarts.TryDequeue(out var start)) {
            if(!Presence.Has(start.Who) || DrawnLalafell(start.Who)) continue;
            RunStart(start.Who, start.Milk);
        }
        foreach(var remote in remotes.Values) {
            var who = remote.Owner;
            if(who == 0) continue;
            // (theirs milked by hand - their own plugin says so: shown as it goes)
            if(remote.Liquids.MilkByHand != 0 && Presence.Has(who) && !DrawnLalafell(who)) MilkByHand(who, remote.Liquids.MilkByHand);
            if(!(remote.Liquids.MilkDripping || remote.Liquids.PussyDripping) && !fluidRuns.ContainsKey(who)) continue;
            var runs = FluidRunsOf(who);
            runs.Milk.Steady = remote.Liquids.MilkDripping;
            runs.Squirt.Steady = remote.Liquids.PussyDripping;
            if(remote.Liquids.MilkDripping) runs.Milk.DripUntil = Math.Max(runs.Milk.DripUntil, now + 0.5);
            if(remote.Liquids.PussyDripping) runs.Squirt.DripUntil = Math.Max(runs.Squirt.DripUntil, now + 0.5);
        }
        foreach(var (who, runs) in fluidRuns) {
            if(who == 0) continue;   // (yours already drawn, before the actors')
            if(!Presence.Has(who)) { fluidRuns.Remove(who); continue; }
            ApplyFluid(runs.Squirt, false);
            ApplyFluid(runs.Milk, false);
            // (their spots on their skin as it's really drawn: measured while it's going)
            var look = FluidLookOf(who);
            if((look.SquirtSet || look.MilkSet) && (runs.Squirt.Busy(now) || runs.Milk.Busy(now))) {
                RecordPre(who);
                Follow(who);
            }
        }
    }
}
