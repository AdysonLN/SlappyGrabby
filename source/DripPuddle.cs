using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The puddle under you as it drips: every drop that lands - the drip test's, the stringy drip's - adds to the one puddle
// under that hole, so it spreads wider the longer it goes on, up to a size it stops at. Moved away: a new one starts
// there (the old one left where it is). It's one of the kept floor blobs (CumKeep.cs) - grown where it lies; staying
// off, it's taken away a while after the dripping stops.
public sealed partial class Plugin {
    internal sealed class DripPool {
        public KeptBlob Blob = null!;
        public string Key = string.Empty;
        public Vector3 Centre;
        public float Volume, Width, Wants;   // (how wide it is now - and how wide it's growing to: eased, not jumped)
        public float DripFor;                // (how long it's been dripped into - seconds: what it's grown by)
        public double LastAt;
    }

    private readonly Dictionary<int, DripPool> dripPools = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Vector3> devPuddleAsk = new();
    private const int DevPuddleKey = 99;

    /// <summary>(Dev) A full-size puddle on the floor under you.</summary>
    internal void DevPuddle() {
        if(SelfActor() is not { } self) return;
        var at = self.Position;
        devPuddleAsk.Enqueue(new Vector3(at.X, CumFloor(at + new Vector3(0, 0.3f, 0), self.Address) + 0.0012f, at.Z));
    }
    private const float PuddleFullAfter = 3600f;   // (seconds dripped into: at its widest)
    private double dripPoolsLastAt;   // (its widest: the blob model's radius times this - about 18 cm across each way)

    /// <summary>A drop landed here (from hole 0 pussy, 1 anus): into the puddle under it - grown by this much.
    /// <paramref name="from"/>: whose (0: yours) - in their look.</summary>
    private void DripIntoPool(int hole, Vector3 at, float amount, nint from = 0) {
        if(!CumOn) return;
        var now = clock.Elapsed.TotalSeconds;
        if(!dripPools.TryGetValue(hole, out var pool) || Vector3.Distance(new Vector3(pool.Centre.X, 0, pool.Centre.Z), new Vector3(at.X, 0, at.Z)) > 0.35f ||
           MathF.Abs(pool.Centre.Y - at.Y) > 0.2f || !KeptStillHas(pool)) {
            pool = new DripPool { Centre = at, LastAt = now, Key = FloorKey(at) };
            pool.Blob = new KeptBlob { Centre = at, Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(dripRandom.NextDouble() * Math.PI * 2)), Stretch = new Vector3(0.0001f) };
            if(from != 0) { pool.Blob.Look = fluidLooks.CumLookOf(from); pool.Blob.Shooter = from; pool.Blob.Where = at; }
            KeptGroupFor(pool.Key, 0, at).Add(pool.Blob);
            KeptAdded(pool.Key, pool.Blob);
            dripPools[hole] = pool;
        }
        pool.Volume += amount;
        // (the time since the last drop counts - a gap of a few seconds between drops is still dripping)
        pool.DripFor += (float)Math.Min(now - pool.LastAt, 3.0);
        pool.LastAt = now;
        // (it creeps a little toward where the drops fall - as a puddle being fed would)
        pool.Centre = Vector3.Lerp(pool.Centre, at, 0.06f);
        // (its widest as set - cm across, the blob model's own size being a centimetre: by how long it's been dripped
        // into - steadily, its widest after an hour of it, half that after half an hour)
        var most = CumPuddleMost;
        pool.Wants = MathF.Max(2.4f, MathF.Min(most, most * pool.DripFor / PuddleFullAfter));
        if(LoggingOn) Log.Trace("puddle", $"{hole}: a drop at {at.X:0.00},{at.Y:0.00},{at.Z:0.00} - {pool.Volume:0.0} in it, {pool.Wants:0.0} cm wide (kept groups {keptGroups.Count})");
    }

    /// <summary>Still one of the kept blobs (not cleaned up, not past the most kept).</summary>
    private bool KeptStillHas(DripPool pool) => keptGroups.TryGetValue(pool.Key, out var g) && g.Blobs.Contains(pool.Blob);

    /// <summary>(The bone update) staying off: a puddle let go a while after its dripping stopped.</summary>
    private void TidyDripPools() {
        // (the Dev tab's: a full-size puddle under you, at once)
        while(devPuddleAsk.TryDequeue(out var at)) {
            DripIntoPool(DevPuddleKey, at, 400f);
            if(dripPools.TryGetValue(DevPuddleKey, out var full)) { full.DripFor = PuddleFullAfter; full.Wants = CumPuddleMost; }
            if(dripPools.TryGetValue(DevPuddleKey, out var made)) {
                made.Width = made.Wants;
                made.Blob.Centre = made.Centre;
                made.Blob.Stretch = new Vector3(made.Width, MathF.Min(0.25f + made.Width * 0.03f, 0.9f), made.Width * 1.12f);
            }
            dripPools.Remove(DevPuddleKey);   // (let go of: it stays where it lies, as a puddle left behind)
        }
        SyncPuddles();   // (yours sent as they lie, theirs put down here - FluidSync.cs)
        if(dripPools.Count == 0) return;
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(now - dripPoolsLastAt, 0, 0.1);
        dripPoolsLastAt = now;
        // (each spreading out to its size over a second or so - each drop's share creeping in, not popping)
        foreach(var pool in dripPools.Values) {
            pool.Width += (pool.Wants - pool.Width) * (1f - MathF.Exp(-dt / 0.6f));
            var w = MathF.Max(pool.Width, 0.0001f);
            pool.Blob.Centre += (pool.Centre - pool.Blob.Centre) * (1f - MathF.Exp(-dt / 0.6f));
            pool.Blob.Stretch = new Vector3(w, MathF.Min(0.25f + w * 0.03f, 0.9f), w * 1.12f);
        }
        foreach(var (hole, pool) in new List<KeyValuePair<int, DripPool>>(dripPools)) {
            if(!KeptStillHas(pool)) { dripPools.Remove(hole); continue; }
            if(CumStays || now - pool.LastAt < 12) continue;
            TakePoolAway(pool);
            dripPools.Remove(hole);
        }
    }

    private void TakePoolAway(DripPool pool) {
        if(!keptGroups.TryGetValue(pool.Key, out var g)) return;
        g.Blobs.Remove(pool.Blob);
        keptOrder.RemoveAll(e => e.Item == pool.Blob);
        if(g.Blobs.Count == 0 && g.Strands.Count == 0) keptGroups.Remove(pool.Key);
    }
}
