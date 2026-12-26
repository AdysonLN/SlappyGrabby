using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace GrabbySlappy;

// The puddle under you as it drips: every drop that lands - the drip test's, the stringy drip's - adds to the one puddle
// under that hole, so it spreads wider the longer it goes on, up to a size it stops at. Moved away: a new one starts
// there (the old one left where it is). It's one of the kept floor blobs (CumKeep.cs) - grown where it lies; staying
// off, it's taken away a while after the dripping stops.
// Each one under you is sent as it lies (where, how wide), and your pairs' are laid here: whoever comes by sees it as big as it
// is now, not starting small again from the next drop.

internal sealed class DripPool {
    public KeptBlob Blob = null!;
    public string Key = string.Empty;
    public Vector3 Centre;
    public float Volume, Width, Wants;   // (how wide it is now - and how wide it's growing to: eased, not jumped)
    public float DripFor;                // (how long it's been dripped into - seconds: what it's grown by)
    public double LastAt;
}

/// <param name="mainConfig">Yours, always.</param>
/// <param name="sweptHere">Swept a little while ago: a pair's isn't put back there.</param>
internal sealed class Puddles(Settings mainConfig, Dictionary<string, RemotePlayer> remotes, KeptFluid kept, FluidLooks fluidLooks, Func<Vector3, bool> sweptHere) {
    private readonly Dictionary<int, DripPool> dripPools = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Vector3> devPuddleAsk = new();
    private const int DevPuddleKey = 99;
    private readonly Random dripRandom = new();
    private bool CumOn => mainConfig.CumOn;
    /// <summary>Yours, for your pairs: the word "pdl".</summary>
    internal string PuddleState => puddleState;
    private volatile string puddleState = string.Empty;
    private double puddleStateAt;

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
    internal void DripIntoPool(int hole, Vector3 at, float amount, nint from = 0) {
        if(!CumOn) return;
        var now = clock.Elapsed.TotalSeconds;
        if(!dripPools.TryGetValue(hole, out var pool) || Vector3.Distance(new Vector3(pool.Centre.X, 0, pool.Centre.Z), new Vector3(at.X, 0, at.Z)) > 0.35f ||
           MathF.Abs(pool.Centre.Y - at.Y) > 0.2f || !KeptStillHas(pool)) {
            pool = new DripPool { Centre = at, LastAt = now, Key = FloorKey(at) };
            pool.Blob = new KeptBlob { Centre = at, Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(dripRandom.NextDouble() * Math.PI * 2)), Stretch = new Vector3(0.0001f) };
            if(from != 0) { pool.Blob.Look = fluidLooks.LookOf(from); pool.Blob.Shooter = from; pool.Blob.Where = at; }
            kept.KeptGroupFor(pool.Key, 0, at).Add(pool.Blob);
            kept.KeptAdded(pool.Key, pool.Blob);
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
        if(LoggingOn) Log.Trace("puddle", $"{hole}: a drop at {at.X:0.00},{at.Y:0.00},{at.Z:0.00} - {pool.Volume:0.0} in it, {pool.Wants:0.0} cm wide (kept groups {kept.keptGroups.Count})");
    }

    /// <summary>Still one of the kept blobs (not cleaned up, not past the most kept).</summary>
    private bool KeptStillHas(DripPool pool) => kept.keptGroups.TryGetValue(pool.Key, out var g) && g.Blobs.Contains(pool.Blob);

    /// <summary>(The bone update) staying off: a puddle let go a while after its dripping stopped.</summary>
    internal void TidyDripPools() {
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
        SyncPuddles();   // (yours sent as they lie, theirs put down here)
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
        if(!kept.keptGroups.TryGetValue(pool.Key, out var g)) return;
        g.Blobs.Remove(pool.Blob);
        kept.keptOrder.RemoveAll(e => e.Item == pool.Blob);
        if(g.Blobs.Count == 0 && g.Strands.Count == 0) kept.keptGroups.Remove(pool.Key);
    }
    internal void CleanPuddles() => dripPools.Clear();

    // ---------------------------------------------------------------- the puddles

    private readonly Dictionary<nint, int> poolOwners = ByAddress.Map<int>();
    private int poolOwnersNext;   // (counted on past a clear: a new owner never gets a key a puddle still has)

    /// <summary>The puddle key for someone else's hole (yours: 0 pussy, 1 anus).</summary>
    internal int RemotePoolKey(nint owner, int hole) {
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
            if(remote.Owner == 0 || remote.Puddles.Length == 0 || !Presence.Has(remote.Owner) || !Root(remote.Owner, out var theyAt, out _, out _)) continue;
            foreach(var (hole, at, width) in remote.Puddles) {
                // (far from them - they may have walked on a little since: none of theirs. Far from you: nothing to see)
                if(Vector3.Distance(theyAt, at) > ForeignGone || Vector3.Distance(meAt, at) > ForeignGone) continue;
                var key = RemotePoolKey(remote.Owner, hole);
                var fresh = !dripPools.TryGetValue(key, out var pool) || Vector3.Distance(new Vector3(pool.Centre.X, 0, pool.Centre.Z), new Vector3(at.X, 0, at.Z)) > 0.35f || !KeptStillHas(pool);
                if(fresh && sweptHere(at)) continue;   // (swept up here: not put back as it was)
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
