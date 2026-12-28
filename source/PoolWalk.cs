using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

/// <summary>Your way round a pool table, to where the next shot's played from.</summary>
internal sealed class PoolWalk(GameParts parts, GameHub games) : Game(parts, games) {
    internal PoolStance.PoolStand? poolSpot { get; private set; } private Vector2 poolSpotWay, poolSpotBall; private float poolSpotSize;
    private Vector2 poolItemBeyond;
    internal Vector3? poolRing { get; private set; }                                   // (where to go for it, on the floor)
    /// <summary>At a table in a game: you stay where you are. But not when you've to find your place for a shot by yourself (it isn't done for you, or something was in the way).</summary>
    internal bool PoolHolds => Games.Pool.poolMine.Length > 0 && (poolRing == null || PoolWalksThem && poolStuck < 2.5f);
    /// <summary>...and are walked there just now: only your own keys are taken.</summary>
    internal bool PoolWalking => poolRing != null;
    internal double poolTugged { get; private set; } = -9;                             // (somebody tried to walk off)
    internal bool PoolWalksThem => config.RpPoolWalks && walkHook;
    // (what keeps them from it - a wall, a chair, a table that's really there: seen by their not getting on. First the other way round, then from as near as they've got, and if
    // that won't do either it's hit all the same: a shot's never kept waiting for the walk)
    internal int poolTried { get; private set; } private float poolStillFor; private float poolSetFor; private Vector3 poolLastAt; private Vector2? poolNotBy, poolGoesBy; internal bool poolJust { get; private set; } private bool poolSteps; internal Vector2 poolTriedWay { get; private set; }
    /// <summary>(Each frame, first) nowhere to go, unless it says so.</summary>
    internal void PoolStays() => poolRing = null;
    /// <summary>Their place for it: down there already, or on the way.</summary>
    internal void PoolHeadsFor(Vector3 there, bool down) { if(down) poolBack = 0; else if(!poolJust) poolRing = there; }
    internal void PoolStuck(bool down, bool nearly) => poolStuck = down ? 0 : nearly ? poolStuck + lastDt : MathF.Max(0, poolStuck - lastDt * .5f);
    /// <summary>Drawn back and let go of: from now on it waits for them.</summary>
    internal void PoolSetNow() => poolSetFor = 0;
    internal void PoolSetWaits(bool there) { poolSetFor += Math.Clamp(lastDt, 0, .1f); if(poolSetFor > PoolAim.PoolSetMost && !there) poolJust = true; }
    internal void PoolSpotAnew() { PoolTriesAnew(); poolSpot = null; }
    internal void PoolTugged(double now) => poolTugged = now;
    internal void PoolTriesAnew() => (poolTried, poolStillFor, poolSetFor, poolNotBy, poolGoesBy, poolJust) = (0, 0, 0, null, null, false);
    private float poolBack;                                      // (stepping back to where they stand, for so long)
    internal float poolStuck { get; private set; }                                     // (nearly there and not getting any nearer, for so long)
    /// <summary>Not down on it yet: whether they're getting on. Not for a while: what's tried next.</summary>
    internal void PoolGetsOn(Vector3 at, bool walks, bool clear, float far, float reach, PoolStance.PoolStand s) {
        if(poolRing == null) { poolStillFor = 0; poolLastAt = at; return; }
        // (on their own feet, or stepping back first: not stuck)
        if(!walks || poolSteps || (DateTime.UtcNow - its.Walker.MovedAt).TotalSeconds < 1 || Vector3.Distance(at, poolLastAt) > .12f) { poolStillFor = 0; poolLastAt = at; return; }
        poolStillFor += Math.Clamp(lastDt, 0, .1f); if(poolStillFor < PoolAim.PoolGivesUp) return;
        poolStillFor = 0; poolTried++; poolTriedWay = Games.Pool.Aim.poolWay;
        if(poolTried == 1) { poolNotBy = poolGoesBy; if(poolNotBy == null) poolTried = 2; }
        // (from here, then: as good as it gets without going anywhere)
        if(poolTried == 2) poolSpot = null;
        if(poolTried > 2 || poolTried == 2 && far > 3.2f) poolJust = true;
        if(LoggingOn) Log.Warning($"[pool] not getting there: {far:0.00} m to go, {(clear ? "straight" : "round it")}; next: {(poolJust ? "hit from here" : poolTried == 1 ? "the other way round" : "stand here")}");
    }
    /// <summary>(Off to there) not "there already" from where they stood last: between the two of them they stayed where they were.</summary>
    internal void PoolSetsOff(Vector3 to) { if(SelfActor() is { } me && Root(me.Address, out var at, out _, out _) && new Vector2(to.X - at.X, to.Z - at.Z).Length() > .20f) its.Walker.ResetArrival(); }

    /// <summary>The best place for that shot, wherever they are now.</summary>
    internal void PoolSpotFor(nint me, PoolBodies.PoolAct act, in PoolBodies.PoolFrame table, float size) {
        if(!Root(me, out var at, out var turn, out var scale)) return;
        its.View.Look(Environment.TickCount64);                     // (the body's read)
        if(its.Standing.BodyOf(me) is not { } body || body.Base.Unit < .01f) return;
        if(poolSpot != null && Vector2.DistanceSquared(poolSpotWay, act.Way) < .0004f && Vector2.DistanceSquared(poolSpotBall, act.Ball) < 1e-6f && poolSpotSize == size) return;
        var k = MathF.Max(scale.Y, .05f); var own = table.Own(at); poolItemBeyond = Games.Pool.PoolItem(Games.Pool.poolMine) is { } on ? Games.Pool.Bodies.PoolBeyond(on.P) : default;
        var rise = body.Rises > 0 ? act.Rise : PoolBodies.PoolRiseFor(body.Base, k, own.Z, size);
        poolSpot = PoolStance.PoolStandFor(new PoolStance.PoolBody(body.Base, k, own.Z + rise, new(own.X, own.Y), act.Hand, poolItemBeyond), size, act.Ball * size, act.Way, poolTried > 1 ? LeanStepMost * k * .55f : null, poolSpot);
        // (too far from the ball by far: no use bending down to it)
        if(poolTried > 1 && poolSpot.Lacks > .40f * k) poolJust = true;
        (poolSpotWay, poolSpotBall, poolSpotSize) = (act.Way, act.Ball, size);
    }

    /// <summary>On the way there by itself, round the table: the next corner, or the spot. Null: stays where it is. (Any key of yours, and it's yours.)</summary>
    internal Vector3? PoolWalks() {
        if(!PoolWalksThem || poolRing is not { } to || Games.Pool.poolMine.Length == 0 || Games.Pool.PoolItem(Games.Pool.poolMine) is not { } on || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out var scale)) return null;
        // (stepped off to the last shot from where the game has them: back there first, then off. Turned to go at once, they were swung round through the table)
        var k = MathF.Max(scale.Y, .05f); var body = its.Standing.BodyOf(me.Address); if(body is { On: true, Fast: < .4f } off && (off.Stands.Step.Length() * off.Base.Unit * k > .14f || off.Rises > 0) && poolBack < 1.6f) { poolBack += Math.Clamp(lastDt, 0, .1f); poolSteps = true; return null; }
        poolSteps = false;
        if(body is not { On: true }) poolBack = 0;
        var table = PoolBodies.PoolFrameOf(on.P); Vector3 a = table.Own(at), b = table.Own(to);
        var next = PoolRound(new(a.X, a.Y), new(b.X, b.Y), PoolHalf(on.P), .38f * MathF.Max(scale.Y, .4f), poolNotBy);
        if(Vector2.Distance(next, new(b.X, b.Y)) > .02f) poolGoesBy = next;
        // (no way left: not straight through it, then - from where they are)
        else if(poolNotBy != null && poolTried == 1 && Vector2.Distance(PoolRound(new(a.X, a.Y), new(b.X, b.Y), PoolHalf(on.P), .38f * MathF.Max(scale.Y, .4f)), new(b.X, b.Y)) > .02f) { (poolTried, poolSpot) = (2, null); return null; }
        return table.World(next, 0) with { Y = at.Y };
    }
    /// <summary>Half of what's not to be walked through: the table, what it lies on.</summary>
    internal Vector2 PoolHalf(Prop p) => new Vector2((float)(PoolTable.Length / 2 + PoolTable.Side), (float)(PoolTable.Width / 2 + PoolTable.Side)) * p.Size + Games.Pool.Bodies.PoolBeyond(p);
    /// <summary>From there to there without going through it: straight, or by whichever corner's shorter.</summary>
    internal static Vector2 PoolRound(Vector2 from, Vector2 to, Vector2 half, float clear, Vector2? notBy = null) {   // (notBy: there's something in the way at that corner)
        // (beside it's all right, a shot's stood for close by; closer than that where that's what they're off to)
        var h = half + new Vector2(clear * .24f);
        foreach(var end in new[] { from, to }) { var into = h - Vector2.Abs(end); if(into.X > 0 && into.Y > 0) h -= into.Y < into.X ? new Vector2(0, into.Y + .002f) : new Vector2(into.X + .002f, 0); }
        bool Through(Vector2 a, Vector2 b) {
            var d = b - a; float t0 = 0, t1 = 1;
            for(var i = 0; i < 2; i++) { float p = i == 0 ? a.X : a.Y, q = i == 0 ? d.X : d.Y, l = i == 0 ? h.X : h.Y; if(MathF.Abs(q) < 1e-6f) { if(MathF.Abs(p) > l) return false; continue; } float x = (-l - p) / q, y = (l - p) / q; if(x > y) (x, y) = (y, x); t0 = MathF.Max(t0, x); t1 = MathF.Min(t1, y); }
            return t0 < t1 - 1e-4f;
        }
        if(!Through(from, to)) return to;
        var o = half + new Vector2(clear); Span<Vector2> c = stackalloc Vector2[] { new(-o.X, -o.Y), new(o.X, -o.Y), o, new(-o.X, o.Y) };
        var best = to; var least = float.MaxValue;
        for(var i = 0; i < 4; i++) {
            if(Through(from, c[i]) || notBy is { } no && Vector2.Distance(c[i], no) < .05f) continue;
            // (one corner, or one and the next to it)
            var one = Vector2.Distance(from, c[i]) + (Through(c[i], to) ? 1e3f : Vector2.Distance(c[i], to)); if(one < least) (least, best) = (one, c[i]);
            foreach(var k in new[] { (i + 1) % 4, (i + 3) % 4 }) { if(Through(c[k], to) || notBy is { } not && Vector2.Distance(c[k], not) < .05f) continue; var two = Vector2.Distance(from, c[i]) + Vector2.Distance(c[i], c[k]) + Vector2.Distance(c[k], to); if(two < least) (least, best) = (two, c[i]); }
        }
        return Vector2.Distance(from, best) < .24f && best != to ? Next(best, c, to) : best;
        Vector2 Next(Vector2 at, Span<Vector2> all, Vector2 goal) { if(!Through(at, goal)) return goal; var b = goal; var l = float.MaxValue; foreach(var q in all) if(q != at && !Through(at, q)) { var d = Vector2.Distance(at, q) + (Through(q, goal) ? 9 : 0) + Vector2.Distance(q, goal); if(d < l) (l, b) = (d, q); } return b; }
    }
}
