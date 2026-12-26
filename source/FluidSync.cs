using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace GrabbySlappy;

// The liquids seen by your pairs - and theirs here - only within 8 m of you:
//  - how they look and go (spots, thickness, aim, power) and what's going on now (dripping milk, a dripping pussy) are
//    sent as they are: someone coming near sees them at once;
//  - a squirt or milk coming is sent as it starts (one counted on) - over in a few seconds.
// And the drip puddles: each one under you sent as it lies (where, how wide) - so whoever comes by sees it as big as it
// is now, not starting small again from the next drop.
public sealed partial class Plugin {
    private int squirtSent, milkSent;
    private volatile string puddleState = string.Empty;
    private double puddleStateAt;

    internal static string F2(float v) => float.IsFinite(v) ? v.ToString("0.###", CultureInfo.InvariantCulture) : "0";

    /// <summary>Yours: ",\"lq\":[squirts, milks, milk dripping, pussy dripping, squirt spot set, x, y, z, milk spot set, x, y, z,
    /// squirt thick, milk thick, squirt up, squirt side, milk up, milk side, squirt power, milk power]" - and the puddles.</summary>
    private string FluidSyncState() {
        if(SelfLalafell) return string.Empty;
        var c = mainConfig;
        var text = new StringBuilder(",\"lq\":[");
        text.Append(squirtSent).Append(',').Append(milkSent).Append(',').Append(milkRun.Steady ? 1 : 0).Append(',').Append(squirtRun.Steady ? 1 : 0).Append(',');
        text.Append(c.SquirtSpotSet ? 1 : 0).Append(',').Append(F2(c.SquirtSpot.X)).Append(',').Append(F2(c.SquirtSpot.Y)).Append(',').Append(F2(c.SquirtSpot.Z)).Append(',');
        text.Append(c.MilkSpotSet ? 1 : 0).Append(',').Append(F2(c.MilkSpot.X)).Append(',').Append(F2(c.MilkSpot.Y)).Append(',').Append(F2(c.MilkSpot.Z)).Append(',');
        text.Append(F2(c.SquirtThickness)).Append(',').Append(F2(c.MilkThickness)).Append(',').Append(F2(c.SquirtAim)).Append(',').Append(F2(c.SquirtAimSide)).Append(',');
        text.Append(F2(c.MilkAim)).Append(',').Append(F2(c.MilkAimSide)).Append(',').Append(F2(c.SquirtPower)).Append(',').Append(F2(c.MilkPower));
        // (milked by hand right now: which nipples - 0: not)
        var nowAt = clock.Elapsed.TotalSeconds;
        text.Append(',').Append(nowAt < milkRun.HandUntil && nowAt >= milkRun.FullUntil ? milkRun.Sides & 3 : 0).Append(']');
        return text.ToString() + puddleState;
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Who, bool Milk)> remoteFluidStarts = new();

    private void ReceiveFluidSync(RemotePlayer remote, JsonElement d) {
        if(d.TryGetProperty("lq", out var lq) && lq.ValueKind == JsonValueKind.Array && lq.GetArrayLength() >= 20) {
            float At(int i) => lq[i].NumSingle(out var v) && float.IsFinite(v) ? v : 0f;
            var squirts = (int)At(0);
            var milks = (int)At(1);
            if(remote.SquirtStarts >= 0 && squirts > remote.SquirtStarts) Started(false);
            if(remote.MilkStarts >= 0 && milks > remote.MilkStarts) Started(true);
            void Started(bool milk) {
                if(remote.Owner == 0) return;
                while(remoteFluidStarts.Count >= 32) remoteFluidStarts.TryDequeue(out _);   // (nobody taking them: the oldest go)
                remoteFluidStarts.Enqueue((remote.Owner, milk));
            }
            remote.SquirtStarts = squirts;
            remote.MilkStarts = milks;
            remote.MilkDripping = At(2) != 0;
            remote.MilkByHand = lq.GetArrayLength() >= 21 ? (int)At(20) & 3 : 0;
            remote.PussyDripping = At(3) != 0;
            Vector3 Spot(int i) => new(Math.Clamp(At(i), -3f, 3f), Math.Clamp(At(i + 1), -3f, 3f), Math.Clamp(At(i + 2), -3f, 3f));
            remote.Fluids = new FluidLook {
                SquirtSet = At(4) != 0, SquirtSpot = Spot(5), MilkSet = At(8) != 0, MilkSpot = Spot(9),
                SquirtThick = Math.Clamp(At(12), 0.3f, 6f), MilkThick = Math.Clamp(At(13), 0.3f, 6f),
                SquirtAim = Math.Clamp(At(14), -60f, 60f), SquirtSide = Math.Clamp(At(15), -60f, 60f),
                MilkAim = Math.Clamp(At(16), -60f, 60f), MilkSide = Math.Clamp(At(17), -60f, 60f),
                SquirtPower = Math.Clamp(At(18), 0.3f, 2.5f), MilkPower = Math.Clamp(At(19), 0.3f, 2.5f),
            };
        } else { remote.MilkByHand = 0; if(remote.SquirtStarts < 0) { remote.SquirtStarts = 0; remote.MilkStarts = 0; } }
        // (their puddles: where, how wide - as they lie)
        if(d.TryGetProperty("pdl", out var pd) && pd.ValueKind == JsonValueKind.Array) {
            var list = new List<(int Hole, Vector3 At, float Width)>();
            foreach(var p in pd.EnumerateArray()) {
                if(p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 5 || list.Count >= 4) continue;
                if(!p[0].NumInt32(out var hole) || !p[1].NumSingle(out var x) || !p[2].NumSingle(out var y) || !p[3].NumSingle(out var z) || !p[4].NumSingle(out var w)) continue;
                if(!float.IsFinite(x + y + z + w)) continue;
                list.Add((Math.Clamp(hole, 0, 1), new Vector3(x, y, z), Math.Clamp(w, 0f, CumPuddleMost)));
            }
            remote.Puddles = list.ToArray();
        } else remote.Puddles = Array.Empty<(int, Vector3, float)>();
    }

    // ---------------------------------------------------------------- theirs, here

    private readonly Dictionary<nint, (FluidRun Squirt, FluidRun Milk)> otherFluids = ByAddress.Map<(FluidRun Squirt, FluidRun Milk)>();

    private (FluidRun Squirt, FluidRun Milk) OtherFluidsOf(nint who) {
        if(!otherFluids.TryGetValue(who, out var runs)) {
            ByAddress.MakeRoom(otherFluids, 16, who);
            otherFluids[who] = runs = (new FluidRun(SquirtType, SquirtSlot, 128, 12, who), new FluidRun(MilkType, MilkSlot, 108, 16, who));
        }
        return runs;
    }

    /// <summary>(The bone update) your pairs' liquids: started as they come, dripping as they say - shown within 8 m.</summary>
    private void ApplyOthersFluids() {
        var now = clock.Elapsed.TotalSeconds;
        while(remoteFluidStarts.TryDequeue(out var start)) {
            if(!ObjectAlive(start.Who) || DrawnLalafell(start.Who)) continue;
            var runs = OtherFluidsOf(start.Who);
            RunStart(start.Milk ? runs.Milk : runs.Squirt);
        }
        foreach(var remote in remotes.Values) {
            // (theirs milked by hand - their own plugin says so: shown as it goes)
            if(remote.Owner != 0 && remote.MilkByHand != 0 && ObjectAlive(remote.Owner) && !DrawnLalafell(remote.Owner)) MilkByHand(OtherFluidsOf(remote.Owner).Milk, remote.MilkByHand);
            if(remote.Owner == 0 || !(remote.MilkDripping || remote.PussyDripping) && !otherFluids.ContainsKey(remote.Owner)) continue;
            var runs = OtherFluidsOf(remote.Owner);
            runs.Milk.Steady = remote.MilkDripping;
            runs.Squirt.Steady = remote.PussyDripping;
            if(remote.MilkDripping) runs.Milk.DripUntil = Math.Max(runs.Milk.DripUntil, now + 0.5);
            if(remote.PussyDripping) runs.Squirt.DripUntil = Math.Max(runs.Squirt.DripUntil, now + 0.5);
        }
        List<nint>? gone = null;
        foreach(var (who, runs) in otherFluids) {
            if(!ObjectAlive(who)) { (gone ??= new()).Add(who); continue; }
            ApplyFluid(runs.Squirt, false);
            ApplyFluid(runs.Milk, false);
            // (their spots on their skin as it's really drawn: measured while it's going)
            var look = FluidLookOf(who);
            if((look.SquirtSet || look.MilkSet) && (runs.Squirt.Busy(now) || runs.Milk.Busy(now))) {
                RecordPre(who);
                if(Array.IndexOf(deltaActors, who) < 0) deltaActors = [.. deltaActors, who];
            }
        }
        if(gone != null) foreach(var who in gone) otherFluids.Remove(who);
    }

    // ---------------------------------------------------------------- the puddles

    private readonly Dictionary<nint, int> poolOwners = ByAddress.Map<int>();
    private int poolOwnersNext;   // (counted on past a clear: a new owner never gets a key a puddle still has)

    /// <summary>The puddle key for someone else's hole (yours: 0 pussy, 1 anus).</summary>
    private int RemotePoolKey(nint owner, int hole) {
        if(!poolOwners.TryGetValue(owner, out var n)) {
            ByAddress.MakeRoom(poolOwners, 32, owner);
            poolOwners[owner] = n = poolOwnersNext++;
        }
        return 100 + n * 2 + Math.Clamp(hole, 0, 1);
    }

    /// <summary>(The bone update, with the puddles) yours written down to send - now and then, as they grow; theirs put
    /// down here as big as they are.</summary>
    private void SyncPuddles() {
        var now = clock.Elapsed.TotalSeconds;
        if(now - puddleStateAt > 1.0) {
            puddleStateAt = now;
            var text = new StringBuilder();
            foreach(var (hole, pool) in dripPools) {
                if(hole is not (0 or 1) || pool.Width < 2f) continue;
                text.Append(text.Length == 0 ? ",\"pdl\":[" : ",");   // ("pdl": "pd" is the soft penis's too - sent after this, it was the one read)
                // (wide to the centimetre: sent again only when it's grown that much)
                text.Append('[').Append(hole).Append(',').Append(pool.Centre.X.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                    .Append(pool.Centre.Y.ToString("0.00", CultureInfo.InvariantCulture)).Append(',').Append(pool.Centre.Z.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                    .Append(MathF.Round(pool.Width)).Append(']');
            }
            if(text.Length > 0) text.Append(']');
            puddleState = SelfLalafell ? string.Empty : text.ToString();
        }
        if(!CumOn || SelfActor() is not { } self || !Root(self.Address, out var meAt, out _, out _)) return;
        foreach(var remote in remotes.Values) {
            // (gone from the game since the UI's last pass: not read)
            if(remote.Owner == 0 || remote.Puddles.Length == 0 || !ObjectAlive(remote.Owner) || !Root(remote.Owner, out var theyAt, out _, out _)) continue;
            foreach(var (hole, at, width) in remote.Puddles) {
                // (far from them - they may have walked on a little since: none of theirs. Far from you: nothing to see)
                if(Vector3.Distance(theyAt, at) > ForeignGone || Vector3.Distance(meAt, at) > ForeignGone) continue;
                var key = RemotePoolKey(remote.Owner, hole);
                var fresh = !dripPools.TryGetValue(key, out var pool) || Vector3.Distance(new Vector3(pool.Centre.X, 0, pool.Centre.Z), new Vector3(at.X, 0, at.Z)) > 0.35f || !KeptStillHas(pool);
                if(fresh && SweptHere(at)) continue;   // (swept up here: not put back as it was)
                if(!fresh && pool!.Wants >= width - 0.5f) continue;
                DripIntoPool(key, at, 0f, remote.Owner);
                if(!dripPools.TryGetValue(key, out pool)) continue;
                pool.Wants = MathF.Max(pool.Wants, width);
                pool.DripFor = MathF.Max(pool.DripFor, PuddleFullAfter * width / MathF.Max(CumPuddleMost, 1f));
                // (new here: as big as it is at once - not spreading out from nothing)
                if(fresh) { pool.Width = pool.Wants; pool.Blob.Centre = pool.Centre = at; PuddleLaid(key, pool); }
            }
        }
    }

    // (theirs laid here, by hole: the last ones stay - one sent somewhere else each time would push out all else that's kept)
    private const int PuddlesOfTheirs = 24;
    private readonly Dictionary<int, Queue<DripPool>> puddlesLaid = new();
    private void PuddleLaid(int key, DripPool pool) {
        if(puddlesLaid.Count > 64) puddlesLaid.Clear();
        if(!puddlesLaid.TryGetValue(key, out var laid)) puddlesLaid[key] = laid = new();
        laid.Enqueue(pool);
        if(laid.Count > PuddlesOfTheirs) TakePoolAway(laid.Dequeue());
    }
}
