using System;
using System.Collections.Generic;
using System.Numerics;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The flood (Cum settings, /slappy flood): the hole opens and it pours out of it - a stream, heavy and slow, in a few
// gushes, falling under its own weight to the floor, where it pools - the pool spreading as more lands - then it
// runs dry and drips (the drip test's drips) as the hole closes again. The stream: points let out of the opening one
// right after another, each falling on its own, drawn as one unbroken tube through them (the strands' model - two
// stand-ins, six tubes end to end). The pool: blobs on the floor (the blobs' model - one stand-in), each growing as
// the stream lands by it; staying, they're kept with the rest (CumKeep.cs). Sent: your pairs see yours, you see theirs.
public sealed partial class Plugin {
    private static readonly nint[] FloodStreamSlots = { 34, 35 };   // (6 tubes to one)
    private static readonly nint FloodPoolSlot = 36;
    private const double FloodOpenFor = 0.6;     // (the hole opening, before it pours)
    private const float FloodEvery = 0.03f;      // (a point let out this often while it pours)
    private const int FloodMost = 40;            // (points falling at once)

    internal sealed class FloodPoint {
        public Vector3 At, Speed;
        public float Width;
        public bool Starts;                      // (the first after a pause: the stream's broken before it)
    }

    internal sealed class FloodPool {
        public Vector3 At;
        public float Volume, Turn, Streak = 1f;
        public double Born;
    }

    private int floodHole = -1;                  // (0 pussy, 1 anus - -1 none)
    private double floodAt, floodLength, floodLastPoint, floodLastAt, floodDripped;
    private float floodFloor;
    private bool floodPaused = true;
    private readonly List<FloodPoint> floodPoints = new();
    private readonly List<FloodPool> floodPools = new();
    private readonly Random floodRandom = new();

    internal bool FloodOn => floodHole >= 0;

    /// <summary>A flood out of a hole of yours (0 pussy, 1 anus) - false: that hole isn't set up (or it can't now).</summary>
    /// <summary><paramref name="extreme"/>: the extreme flood - a waterfall of it; else a real amount, let out gently.</summary>
    internal bool FloodStart(int hole, bool extreme = false) {
        if(SelfLalafell || SelfActor() is null) return false;
        hole = Math.Clamp(hole, 0, 1);
        if(MyHole(hole) is not { Set: true }) return false;
        floodExtremeNext = extreme;
        pendingFloodActor = 0;
        floodRestart = hole;
        if(hole == 1) BellyFillEmpty();   // (pushed out: the belly goes down)
        // (sent: your pairs' plugins show it too, out of your hole)
        floodSentCount++; floodSentHole = hole; floodSentExtreme = extreme;
        return true;
    }

    // (yours sent - and a pair's, shown here: out of their hole as they've set it up)
    private int floodSentCount, floodSentHole;
    private bool floodSentExtreme;
    private nint floodActor, pendingFloodActor;   // (whose flood it is - 0 yours)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(RemotePlayer Remote, int Hole, bool Extreme)> remoteFloods = new();

    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint Actor, int Hole)> gposeFloods = new();   // (actors' push-outs asked for with another's still to begin)

    private string FloodSyncState() => floodSentCount == 0 || SelfLalafell ? string.Empty :
        $",\"fd\":[{floodSentCount},{floodSentHole},{(floodSentExtreme ? 1 : 0)}]";

    private void ReceiveFloodSync(RemotePlayer remote, System.Text.Json.JsonElement d) {
        if(d.TryGetProperty("fd", out var fd) && fd.ValueKind == System.Text.Json.JsonValueKind.Array && fd.GetArrayLength() == 3 &&
           fd[0].NumInt32(out var count) && fd[1].NumInt32(out var hole) && fd[2].NumInt32(out var extreme)) {
            if(remote.FloodStarts >= 0 && count > remote.FloodStarts && remoteFloods.Count < 4) remoteFloods.Enqueue((remote, Math.Clamp(hole, 0, 1), extreme != 0));
            remote.FloodStarts = count;
        } else if(remote.FloodStarts < 0) remote.FloodStarts = 0;
    }

    /// <summary>(UI) A pair's push-out: played here, out of their hole (yours going, or another's: theirs after it's done).</summary>
    private void UpdateRemoteFloods() {
        // (...and your actors', asked for together: one after the other)
        while(!FloodOn && floodRestart < 0 && gposeFloods.TryDequeue(out var g)) {
            if(!ObjectAlive(g.Actor) || !config.Enabled || DpsHoleFor(g.Actor, g.Hole) is not { Set: true }) continue;
            floodExtremeNext = false;
            pendingFloodActor = g.Actor;
            floodRestart = g.Hole;
        }
        while(!FloodOn && floodRestart < 0 && remoteFloods.TryDequeue(out var f)) {
            var who = f.Remote.Owner;
            if(who == 0 || !ObjectAlive(who) || DrawnLalafell(who) || !config.Enabled) continue;
            if(DpsHoleFor(who, f.Hole) is not { Set: true }) continue;
            floodExtremeNext = f.Extreme;
            pendingFloodActor = who;
            floodRestart = f.Hole;
        }
    }

    private volatile bool floodExtremeNext;
    private bool floodExtreme;

    private volatile int floodRestart = -1;

    /// <summary>How hard it pours now (0..1): opening, a few gushes, running dry.</summary>
    private float FloodFlow(double t) {
        var pour = t - FloodOpenFor;
        if(pour < 0 || pour > floodLength) return 0f;
        var rise = (float)Math.Clamp(pour / 0.35, 0, 1);
        var fall = (float)Math.Clamp((floodLength - pour) / (floodLength * 0.45), 0, 1);
        if(!floodExtreme) {
            // (a real amount: a push or two, then it seeps - never more than a trickle's worth)
            var push = 0.55f + 0.45f * MathF.Pow(MathF.Max(0f, MathF.Sin((float)pour * 2.4f)), 3);
            return rise * fall * push * 0.45f;
        }
        var gush = 0.6f + 0.4f * MathF.Pow(MathF.Sin((float)pour * 3.1f), 2);
        return rise * fall * fall * gush;
    }

    /// <summary>(The bone update, after the climax) the flood a frame on: the hole held open, the stream let out and
    /// falling, the pool growing - all onto its stand-ins.</summary>
    private unsafe void ApplyFlood() {
        var now = clock.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(floodLastAt > 0 ? now - floodLastAt : 0, 0, 0.05);
        floodLastAt = now;
        if(floodRestart >= 0) {
            KeepFloodPools();   // (the last one's, still pouring: kept as theirs - before it's another's)
            floodHole = floodRestart;
            floodRestart = -1;
            floodActor = pendingFloodActor;
            floodAt = now;
            floodExtreme = floodExtremeNext;
            var amount = Math.Sqrt(Math.Clamp(CumStyleOf(floodActor).Amount, 0.25f, 3f));   // (whose it is: their amount)
            floodLength = floodExtreme ? 3.2 + 1.6 * amount : 1.4 + 0.8 * amount;
            floodPoints.Clear();
            floodPaused = true;
            floodFloor = float.NaN;
            floodDripped = 0;
        }
        if(floodHole < 0) return;
        if(!config.Enabled || SelfActor() is not { } self) { EndFlood(); return; }
        // (whose: yours - or a pair's, shown here)
        if(floodActor == 0 && SelfLalafell) { EndFlood(); return; }
        if(floodActor != 0 && !ObjectAlive(floodActor)) { EndFlood(); return; }
        var me = floodActor != 0 ? floodActor : self.Address;
        if(KeptLeftOut(me)) { EndFlood(); return; }   // (your GPose copy too)
        var t = now - floodAt;
        var flow = FloodFlow(t);
        // the hole: open while it pours (more the harder), closing as it runs dry
        var open = t < FloodOpenFor ? (float)(t / FloodOpenFor) : MathF.Max(flow, t - FloodOpenFor < floodLength ? 0.55f : 0f);
        if(!floodExtreme) open = MathF.Min(open, 0.2f + flow);   // (a real amount: it only parts a little)
        if(open > 0.01f) openHoles.Note(me, floodHole, 0.02f * open, 1f, 1.6f);
        // where it comes out
        Vector3 opening = default, way = default;
        var known = (floodActor != 0 ? DpsHoleFor(me, floodHole) : MyHole(floodHole)) is { Set: true } hole && DpsHoleWorld(me, floodHole, hole, out opening, out way);
        Vector3 mouth = default, outward = -Vector3.UnitY;
        if(known) {
            outward = SafeNormal(-way, -Vector3.UnitY);
            mouth = opening + outward * 0.004f;
            if(float.IsNaN(floodFloor)) {
                var ground = Root(me, out var rootAt, out _, out _) ? rootAt.Y : mouth.Y - 1f;
                floodFloor = CumFloor(mouth, me);
            }
        }
        // let out: a point every so often while it pours - slow, out of the hole and falling
        var floodStyle = CumStyleOf(me);   // (whose it is: their thickness, amount, colour)
        var thick = Math.Clamp(floodStyle.Thickness, 0.4f, 2.5f) * (0.85f + 0.15f * Math.Clamp(floodStyle.Amount, 0.25f, 3f));
        if(known && flow > 0.06f && CumOn) {
            if(now - floodLastPoint >= FloodEvery) {
                floodLastPoint = now;
                var jitter = new Vector3((float)floodRandom.NextDouble() - 0.5f, 0, (float)floodRandom.NextDouble() - 0.5f) * 0.12f;
                FloodOut(floodPoints, new FloodPoint {
                    // (a real amount: barely pushed - it runs out and down, more than it's shot)
                    At = mouth, Speed = SafeNormal(outward + jitter, outward) * (floodExtreme ? 0.15f + 0.55f * flow : 0.04f + 0.12f * flow),
                    Width = (floodExtreme ? 0.9f + 1.6f * flow : 0.6f + 1.2f * flow) * thick, Starts = floodPaused,
                });
                floodPaused = false;
            }
        } else floodPaused = true;
        // a frame on: falling; down on the floor - into the pool there
        for(var i = floodPoints.Count - 1; i >= 0; i--) {
            var p = floodPoints[i];
            p.Speed += new Vector3(0, -9.8f, 0) * dt;
            p.Speed *= 0.995f;
            p.At += p.Speed * dt;
            if(!float.IsNaN(floodFloor) && p.At.Y <= floodFloor + 0.002f) {
                Pool(new Vector3(p.At.X, floodFloor + 0.0012f, p.At.Z), p.Width, now);
                // (the one after it now starts the stream there - nothing reaching down to where this one was)
                floodPoints.RemoveAt(i);
            } else if(p.At.Y < floodFloor - 1f) floodPoints.RemoveAt(i);
        }
        // run dry: the drips after it (the drip test's), then it's done
        var pourDone = t > FloodOpenFor + floodLength;
        if(pourDone && floodDripped == 0) { if(floodActor == 0) { DripTestStart(floodHole); HoleDripSent(floodHole, false); } floodDripped = now; }   // (the drips after: yours)
        if(pourDone && floodPoints.Count == 0 && now - floodDripped > 1.5) {
            KeepFloodPools();
            if(floodPools.Count == 0) { floodHole = -1; return; }
        }
        DrawFlood(me, now, mouth, known);
    }

    /// <summary>One more out of the hole. Too many falling (a long way down): the oldest goes, at the far end - never the one just let out.</summary>
    internal static void FloodOut(List<FloodPoint> stream, FloodPoint point) {
        stream.Add(point);
        if(stream.Count > FloodMost) stream.RemoveRange(0, stream.Count - FloodMost);
    }

    /// <summary>The stream landing on the floor here: the pool by it grows - none near, a new one.</summary>
    private void Pool(Vector3 at, float width, double now) {
        FloodPool? near = null;
        var best = float.MaxValue;
        foreach(var pool in floodPools) {
            var far = Vector3.Distance(pool.At, at);
            var reach = 0.6f * PoolRadius(pool) * 0.005f;   // (the radius in blob units - half a centimetre each: in metres)
            if(far < reach + 0.02f && far < best) { best = far; near = pool; }
        }
        if(near == null && floodPools.Count >= 16) {
            foreach(var pool in floodPools) { var far = Vector3.Distance(pool.At, at); if(far < best) { best = far; near = pool; } }
        }
        if(near == null) {
            near = new FloodPool { At = at, Born = now, Turn = (float)(floodRandom.NextDouble() * Math.PI * 2), Streak = 1f + 0.35f * (float)floodRandom.NextDouble() };
            floodPools.Add(near);
        }
        near.Volume += width * width * 0.6f;
        // (the pool creeps a little toward where it's landing - spreading that way)
        near.At = Vector3.Lerp(near.At, at, 0.04f);
    }

    /// <summary>A pool's size (the blob model's radius times this - so 1 is half a centimetre).</summary>
    internal static float PoolRadius(FloodPool pool) => Math.Clamp(1.5f + 2.2f * MathF.Sqrt(pool.Volume), 1.5f, 34f);

    /// <summary>The pools done: kept (staying) as they lie, or let go.</summary>
    private void KeepFloodPools() {
        if(CumStays)
            foreach(var pool in floodPools) {
                var w = PoolRadius(pool);
                // (whose: a pair's kept in their look - and gone with theirs, as their shots are)
                var b = new KeptBlob {
                    Look = CumLookOf(floodActor), Shooter = ShooterOf(floodActor), Where = pool.At, Centre = pool.At, Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, pool.Turn), Stretch = new Vector3(w, MathF.Min(w * 0.05f, 0.9f), w * pool.Streak),
                };
                var key = FloorKey(b.Centre);
                KeptGroupFor(key, 0, b.Centre).Add(b);
                KeptAdded(key, b);
            }
        floodPools.Clear();
    }

    private void EndFlood() {
        floodHole = -1;
        floodPoints.Clear();
        KeepFloodPools();
    }

    /// <summary>The stream onto its tubes (end to end, unbroken but where it paused), the pools onto their blobs.</summary>
    private unsafe void DrawFlood(nint me, double now, Vector3 mouth, bool known) {
        CameraPosition(out var camera);
        // the stream, newest (at the hole) first: runs between the pauses
        using var lentPoints = Spare.List(out List<(Vector3 At, float Width)> pts);   // (all the runs, one after another)
        using var lentRuns = Spare.List(out List<int> runs);                          // (where each starts in it)
        for(var i = floodPoints.Count - 1; i >= 0; i--) {
            var p = floodPoints[i];
            if(runs.Count == 0 || (i + 1 < floodPoints.Count && floodPoints[i + 1].Starts) || Vector3.Distance(pts[^1].At, p.At) > 0.2f) {
                runs.Add(pts.Count);
                // (the newest run still pouring: it starts right at the hole)
                if(runs.Count == 1 && known && !floodPaused) pts.Add((mouth, p.Width));
            }
            pts.Add((p.At, p.Width));
        }
        // (cut into tubes of five points, each starting where the one before ended)
        using var lentTubes = Spare.List(out List<(int From, int Count)> tubes);
        for(var r = 0; r < runs.Count; r++) {
            var end = r + 1 < runs.Count ? runs[r + 1] : pts.Count;
            for(var start = runs[r]; start < end - 1 && tubes.Count < FloodStreamSlots.Length * StrandTubes; start += StrandPoints - 1)
                tubes.Add((start, Math.Min(StrandPoints, end - start)));
        }
        var anchor = known ? mouth : (Root(me, out var meAt, out _, out _) ? meAt : camera);
        for(var slot = 0; slot < FloodStreamSlots.Length; slot++) {
            var pose = FloodStandIn(me, FloodStreamSlots[slot], CumLookOf(me), anchor, out var standAt, out var toModel, out var standScale);
            if(pose == null) continue;
            FoldBlobs(pose, 0, standAt, toModel, standScale, anchor);   // (the one cum model: its blobs not used here)
            for(var tube = 0; tube < StrandTubes; tube++) {
                var index = slot * StrandTubes + tube;
                var have = index < tubes.Count ? tubes[index] : default;
                for(var k = 0; k < StrandPoints; k++) {
                    var bone = tube * 5 + k;
                    if(have.Count == 0) { PutTubeBone(pose, StrandBoneBase + bone, StrandModelSpacing, standAt, toModel, standScale, anchor, Quaternion.Identity, 0.0001f, k); continue; }
                    var last = have.Count - 1;
                    var n = Math.Min(k, last);
                    var (at, width) = pts[have.From + n];
                    var along = SafeNormal(pts[have.From + Math.Min(n + 1, last)].At - pts[have.From + Math.Max(n - 1, 0)].At, -Vector3.UnitY);
                    // (its wide side to the camera - a falling stream seen full on, not edge on)
                    var up = camera - at;
                    up -= along * Vector3.Dot(up, along);
                    up = SafeNormal(up, Vector3.Cross(along, Vector3.UnitX));
                    var across = Vector3.Cross(up, along);
                    var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, along.X, along.Y, along.Z, 0, 0, 0, 0, 1));
                    var grow = k <= last ? MathF.Max(width, 0.0001f) : 0.0001f;
                    PutTubeBone(pose, StrandBoneBase + bone, StrandModelSpacing, standAt, toModel, standScale, at, turn, grow, k);
                }
            }
        }
        // the pools
        var poolAt = floodPools.Count > 0 ? floodPools[0].At : anchor;
        var poolPose = FloodStandIn(me, FloodPoolSlot, CumLookOf(me), poolAt, out var pStandAt, out var pToModel, out var pStandScale);
        if(poolPose != null) FoldTubes(poolPose, 0, pStandAt, pToModel, pStandScale, poolAt);   // (its strands not used here)
        if(poolPose != null)
            for(var k = 0; k < ShotPerStandIn; k++) {
                if(k >= floodPools.Count) { PutShotBone(poolPose, k, pStandAt, pToModel, pStandScale, poolAt, Quaternion.Identity, new Vector3(0.0001f)); continue; }
                var pool = floodPools[k];
                var w = PoolRadius(pool) * Math.Min(1f, 0.4f + (float)(now - pool.Born) / 0.3f);
                PutShotBone(poolPose, k, pStandAt, pToModel, pStandScale, pool.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, pool.Turn),
                    new Vector3(w, MathF.Min(w * 0.05f, 0.9f), w * pool.Streak));
            }
    }

    /// <summary>A flood stand-in: wanted, shown once its model's checked, faded as the others, put by the stream.</summary>
    private unsafe FFXIVClientStructs.Havok.Animation.Rig.hkaPose* FloodStandIn(nint me, nint slot, string look, Vector3 spot, out Vector3 standAt, out Quaternion toModel, out float standScale) {
        standAt = default; toModel = Quaternion.Identity; standScale = 1f;
        WantLeashActor(me, slot, look);
        var actor = LeashActorOf(me, slot);
        if(actor == 0) return null;
        var pose = MinionPose(actor, out var skeleton);
        if(pose == null || skeleton == null) return null;
        var ready = StandInChecked(me, slot);
        if(((GameObjectStruct*)actor)->DrawObject is var shown && shown != null) {
            if(shown->IsVisible != ready) shown->IsVisible = ready;
            var model = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)shown;
            var fade = CumSolid;
            if(MathF.Abs(model->GetTransparency() - fade) > 0.005f) model->SetTransparency(fade);
        }
        PlaceStandIn(actor, skeleton, spot, 4f);
        var root = skeleton->Transform;
        standAt = (Vector3)root.Position;
        toModel = Quaternion.Inverse(root.Rotation);
        standScale = MathF.Max(root.Scale.Y, 0.01f);
        return pose;
    }
}
