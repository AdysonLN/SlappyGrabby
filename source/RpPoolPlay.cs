using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SlappyProps;

using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

// Your shot: where the white one goes, which way, how hard, with what spin on it. Three ways to look at it, the same mouse for all: along the cue, from right
// over the table, or on a little plan of it with your own camera left alone. Held down and drawn back is how hard; let go of, it's hit.
internal sealed partial class PoolTables {
    internal enum PoolEye { Plan, Cue, Above }
    internal const float PoolDraw = 190;                          // (pixels back for as hard as it goes)
    // (along the cue it turns round a spot over the white one, so far off and so far down: low enough for the white one to be at the bottom and what's shot at in the middle. It looked down as steeply as your own camera had, all of that was up behind the scoreboard)
    internal const float PoolCueFar = .523f, PoolCueUp = .205f, PoolCueTilt = .30f, PoolCueFlat = .14f, PoolCueSteep = .80f;
    private float poolTilt = PoolCueTilt;
    internal const float PoolCamHigh = 2.35f, PoolCamOn = .13f;   // (from above: over the cloth, looking that much past its middle: the scoreboard's up there)

    private PoolEye poolEye; private bool poolEyeOn;             // (on: the camera's held)
    private Vector2 poolWhite = new((float)PoolTable.Head, 0), poolAimAt, poolPressed, poolSpin;
    internal bool poolPlacing, poolHeld, poolOver, poolMayGo;
    private float poolPower, poolSet;                                       // (let go of before they were down on it: hit that hard as soon as they are)
    private float poolFine; private int poolTurnFor = -1; private Vector2 poolWay = Vector2.UnitX;   // (as it's pointed: what's drunk about it comes on top)
    private PoolStand? poolSpot; private Vector2 poolSpotWay, poolSpotBall; private float poolSpotSize;
    private Vector2 poolItemBeyond;
    private Vector3? poolRing;                                   // (where to go for it, on the floor)
    /// <summary>At a table in a game: you stay where you are. But not when you've to find your place for a shot by yourself (it isn't done for you, or something was in the way).</summary>
    internal bool PoolHolds => poolMine.Length > 0 && (poolRing == null || PoolWalksThem && poolStuck < 2.5f);
    /// <summary>...and are walked there just now: only your own keys are taken.</summary>
    internal bool PoolWalking => poolRing != null;
    internal double poolTugged = -9;                             // (somebody tried to walk off)
    private bool PoolWalksThem => config.RpPoolWalks && walkHook;
    // (what keeps them from it - a wall, a chair, a table that's really there: seen by their not getting on. First the other way round, then from as near as they've got, and if
    // that won't do either it's hit all the same: a shot's never kept waiting for the walk)
    private int poolTried; private float poolStillFor, poolSetFor; private Vector3 poolLastAt; private Vector2? poolNotBy, poolGoesBy; private bool poolJust, poolSteps; private Vector2 poolTriedWay;
    internal const float PoolGivesUp = 1.1f, PoolSetMost = 7f;    // (seconds: not getting on; let go of, and still not down on it)
    private void PoolTriesAnew() => (poolTried, poolStillFor, poolSetFor, poolNotBy, poolGoesBy, poolJust) = (0, 0, 0, null, null, false);
    private float poolBack;                                      // (stepping back to where they stand, for so long)
    private float poolStuck;                                     // (nearly there and not getting any nearer, for so long)

    /// <summary>What's in the way of the white one, that way: the first ball or cushion, and where each goes from there.</summary>
    internal readonly record struct PoolAhead(Vector2 Meets, int Ball, Vector2 Goes, Vector2 White, float Full);
    internal static PoolAhead PoolLooks(PoolBall[] balls, Vector2 from, Vector2 way) {
        const float r = (float)PoolTable.Ball, off = (float)PoolTable.Off; var ball = -1; var t = 9f;
        for(var i = 1; i < balls.Length; i++) {
            if(!balls[i].On) continue; var to = new Vector2((float)balls[i].X, (float)balls[i].Y) - from; var along = Vector2.Dot(to, way); if(along <= 0) continue;
            var side = to.LengthSquared() - along * along; if(side >= 4 * r * r) continue; var at = along - MathF.Sqrt(4 * r * r - side); if(at < t) (t, ball) = (MathF.Max(at, 0), i);
        }
        float wall(float p, float w, float half) => MathF.Abs(w) < 1e-5f ? 9 : ((w > 0 ? half - off : -half + off) - p) / w;
        float x = wall(from.X, way.X, (float)PoolTable.Length / 2), y = wall(from.Y, way.Y, (float)PoolTable.Width / 2), edge = MathF.Max(0, MathF.Min(x, y));
        if(ball < 0 || edge < t) return new(from + way * edge, -1, default, x < y ? way with { X = -way.X } : way with { Y = -way.Y }, 0);
        var meets = from + way * t; var goes = Vector2.Normalize(new Vector2((float)balls[ball].X, (float)balls[ball].Y) - meets); var full = Vector2.Dot(goes, way); var on = way - goes * full;
        return new(meets, ball, goes, on.Length() < .02f ? default : Vector2.Normalize(on), full);
    }

    private bool PoolTurnMine(PoolLive live) => live is { Run: null, Work: null } && live.Game is { Shot: null, Winner: < 0 } g && g.Who[g.Turn] == PoolMe;

    /// <summary>What the mouse is at: where it is on the cloth (or which way it's looked), pressed, held, drawn back so far.</summary>
    internal readonly record struct PoolMouse(bool On, Vector2 At, bool Moved, Vector2? Looks, bool Click, bool Held, bool Off, float Drawn, float Turns);
    private PoolMouse? poolMouse;                                // (given, not looked at: the tests)

    private PoolMouse PoolMouseNow(in PoolFrame table, float size, PoolAct act) {
        var io = ImGui.GetIO(); var mouse = io.MousePos; var free = !poolOver && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup) && !RpMoving;
        var on = PoolUnder(table, size, mouse, out var at) && free; var moved = Vector2.Distance(mouse, poolAimAt) > 5; if(moved) poolAimAt = mouse;
        Vector2? looks = null; if(poolEye == PoolEye.Cue && poolCamOn && poolCamTurns == 0 && GameCamera.LookYaw() is { } yaw) { var w = table.OwnWay(new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw))); if(w.X * w.X + w.Y * w.Y > .01f) looks = Vector2.Normalize(new(w.X, w.Y)); }
        if(free || poolHeld) ImGui.SetNextFrameWantCaptureMouse(poolHeld || on || io.MouseWheel != 0 || poolEye == PoolEye.Cue && poolCamOn);
        var click = (on || free && looks != null) && ImGui.IsMouseClicked(ImGuiMouseButton.Left); if(click) poolPressed = mouse;
        // (along the cue the camera turns, and the aim with it: by the wheel, or dragged with the right button)
        var turns = poolEye == PoolEye.Cue ? PoolCueTurns(free, looks != null, io.MouseWheel, io.KeyShift, io.MouseDelta.X) : free ? io.MouseWheel * (io.KeyShift ? .0004f : .0025f) : 0;
        if(poolDragsView && poolEye == PoolEye.Cue) poolTilt = Math.Clamp(poolTilt + io.MouseDelta.Y / UiScale * PoolDragTurn * .5f, PoolCueFlat, PoolCueSteep);   // (up and down with it: further off, nearer)
        return new(on, at, moved, looks, click, ImGui.IsMouseDown(ImGuiMouseButton.Left), ImGui.IsMouseClicked(ImGuiMouseButton.Right), poolHeld ? (Vector2.Dot(mouse - poolPressed, PoolBackOnScreen(table, size, act)) - 6 * UiScale) / (PoolDraw * UiScale) : 0, turns);
    }

    // ---- along the cue: turned
    private float poolSpun, poolToTurn; private bool poolDragsView;   // (the wheel, how much of late; still to turn, radians; the right button's down on it)
    internal const float PoolNotch = 2.2f * MathF.PI / 180, PoolNotchFine = .15f * MathF.PI / 180, PoolDragTurn = .16f * MathF.PI / 180;   // (a notch of the wheel; with Shift; a pixel across)
    /// <summary>How far a turn of the wheel goes: spun quickly, up to three times as far. spun: how much it's been turned of late.</summary>
    internal static float PoolWheelTurns(float wheel, bool fine, float spun) => wheel * (fine ? PoolNotchFine : PoolNotch * (1 + Math.Clamp((spun - 1.5f) * .5f, 0, 2)));
    /// <summary>This frame's part of it: gone over to softly, never in notches.</summary>
    private float PoolCueTurns(bool free, bool sees, float wheel, bool fine, float across) {
        var dt = Math.Clamp(lastDt, 0, .1f); poolSpun = poolSpun * MathF.Exp(-dt * 4) + MathF.Abs(wheel);
        if(poolHeld || poolSet > 0) { (poolToTurn, poolDragsView) = (0, false); return 0; }
        if(free && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) poolDragsView = true; if(!ImGui.IsMouseDown(ImGuiMouseButton.Right)) poolDragsView = false;
        if(free && wheel != 0) poolToTurn += PoolWheelTurns(wheel, fine, poolSpun);
        if(poolDragsView && across != 0) poolToTurn += -cameraTurnSign * across / UiScale * (fine ? PoolDragTurn * .15f : PoolDragTurn);
        if(!sees) return 0;
        var by = MathF.Abs(poolToTurn) < .00003f ? poolToTurn : poolToTurn * (1 - MathF.Exp(-dt * 16)); poolToTurn -= by; return by;
    }

    /// <summary>(The UI, every frame you're in a game.) What you're at.</summary>
    private void PoolPlays(nint me, PoolLive live, RpItem on, PoolAct act) {
        var g = live.Game; var size = on.P.Size; var table = PoolFrameOf(on.P); poolRing = null; poolMayGo = false; poolPower = poolSet;
        if(!PoolTurnMine(live)) {
            // (hit, or somebody else's: up again once the cue's come to rest)
            if(act.StruckFor < 0) (act.Down, act.Pull) = (false, 0);
            (poolHeld, poolPlacing, poolTurnFor, poolSet) = (false, false, -1, 0); 
            // (along the cue: till the balls lie still, then from above)
            if(poolEye == PoolEye.Cue && !(g.Who[g.Turn] == PoolMe && (g.Shot != null || live.Run != null || live.Work != null))) PoolLook(PoolEye.Above); return;
        }
        if(poolTurnFor != g.Shots * 4096 + g.Turn) {
            poolTurnFor = g.Shots * 4096 + g.Turn; (poolHeld, poolPlacing, poolSpin, poolFine, poolSet, act.Pull) = (false, g.Hand, default, 0, 0, 0);
            poolWhite = new((float)g.Balls[0].X, (float)g.Balls[0].Y); act.Way = poolWay = PoolFirstWay(g); PoolLook(PoolEyePicked);
            PoolTriesAnew(); PoolSide(table);
        }
        var m = poolMouse ?? PoolMouseNow(table, size, act);
        if(poolPlacing) {
            // (put down where the mouse is: behind the line for the break)
            act.Down = false;
            if(m.On) { var to = PoolWhiteTo(g, m.At); if(g.Room_(to.X, to.Y, 0)) poolWhite = to; }
            act.Ball = poolWhite; if(m.On && m.Click) { poolPlacing = false; act.Way = poolWay = PoolFirstWay(g); PoolPutDown(live, poolWhite); }
            return;
        }
        act.Ball = poolWhite;
        // which way
        if(!poolHeld && poolSet == 0) {
            if(m.Looks is { } looks) poolWay = looks;
            else if(m.On) { if(m.Moved) poolFine = 0; var to = m.At - poolWhite; if(to.Length() > (float)PoolTable.Ball) poolWay = PoolTurned(Vector2.Normalize(to), poolFine); }
            if(m.Turns != 0) { if(m.Looks != null) PoolTurnsCamera(m.Turns); else poolFine += m.Turns; }
        }
        // (a few drinks in you: it won't stay where you point it, drawn back or not)
        var t = (float)(RpClock % 1000); act.Way = tipsy.Drunk > .05f ? PoolTurned(poolWay, tipsy.Drunk * (.020f * MathF.Sin(t * 1.3f) + .010f * MathF.Sin(t * 2.9f + 1))) : poolWay;
        // (aimed somewhere else altogether: there may be a way to that)
        if((poolTried > 0 || poolJust) && poolSet == 0 && !poolHeld && Vector2.Dot(poolWay, poolTriedWay) < .90f) { PoolTriesAnew(); poolSpot = null; }
        // where to be for that: as soon as they're near enough, down they go
        PoolSpotFor(me, act, table, size);
        if(poolSpot is { } s && Root(me, out var at, out var turned, out var scale)) {
            var there = table.World(s.Hips, 0) with { Y = at.Y }; var far = Vector2.Distance(new(there.X, there.Z), new(at.X, at.Z)); var k = MathF.Max(scale.Y, .05f); var reach = LeanStepMost * k;
            // (walked all the way by itself, only the last of it's a step. That was up to 84 cm from wherever they'd got to: over a corner, on a small one right across it)
            var walks = PoolWalksThem && poolStuck < 2.5f; var body = its.Standing.BodyOf(me);
            var own = table.Own(at); var drawn = table.Own(PoolStood(body, at, turned, k).At); var half = PoolHalf(on.P);
            var clear = PoolRound(new(own.X, own.Y), s.Hips, half, .38f * k) == s.Hips && PoolRound(new(drawn.X, drawn.Y), s.Hips, half, .38f * k) == s.Hips
                // (right by it, its corner's edge between: that's no way through it)
                || far < .28f * k && MathF.Max(MathF.Abs(own.X) - half.X, MathF.Abs(own.Y) - half.Y) > -.02f;
            act.Down = act.StruckFor < 0 && clear && !poolJust && (act.Down ? far < reach * (poolTried > 1 ? .85f : .66f) : far < (walks && poolTried < 2 ? .34f * MathF.Max(k, .6f) : reach * .80f));
            if(act.Down) (poolBack, act.Told, act.Stand, act.StandWay, act.StandBall) = (0, true, s, act.Way, act.Ball); else if(!poolJust) poolRing = there;
            PoolGetsOn(at, walks, clear, far, reach, s);
            // (it doesn't get there: something's in the way, or the game won't walk. From where they are, then)
            poolStuck = act.Down ? 0 : clear && far < reach * .80f && body is not { Fast: > .25f } ? poolStuck + lastDt : MathF.Max(0, poolStuck - lastDt * .5f);
        }
        act.Tilt = poolSpin; poolMayGo = act.Down && act.Still > .10f || poolJust;
        // how hard: drawn back while they're still on their way too. Let go of by then, it's hit once they're down (another click, and it's not)
        if(poolSet > 0) {
            if(m.Click || m.Off) { (poolSet, act.Pull, poolSetFor) = (0, 0, 0); return; }
            poolSetFor += Math.Clamp(lastDt, 0, .1f); if(poolSetFor > PoolSetMost && !(act.Down && act.Still > .1f)) poolJust = true;
            act.Pull = act.Down && act.Still > .45f || poolJust ? MathF.Min(poolSet, act.Pull + lastDt * 1.8f) : 0;   // (a moment over it first: for whoever's watching they got there later)
            if(act.Pull >= poolSet && act.PullShown > poolSet * .9f) { poolSet = 0; PoolHit(live, poolWhite, PoolTable.Part(act.Way.X, act.Way.Y), act.Pull, poolSpin); }
            return;
        }
        if(!poolHeld) { act.Pull = 0; poolHeld = m.Click; return; }
        var pull = Math.Clamp(m.Drawn, 0, 1); act.Pull = poolMayGo ? pull : 0; poolPower = pull;
        if(m.Off) { (poolHeld, act.Pull) = (false, 0); return; }
        if(m.Held) return;
        poolHeld = false;
        if(pull <= .02f) act.Pull = 0; else if(poolMayGo && act.PullShown > pull * .8f) PoolHit(live, poolWhite, PoolTable.Part(act.Way.X, act.Way.Y), pull, poolSpin); else (poolSet, poolSetFor) = (pull, 0);
    }
    /// <summary>Not down on it yet: whether they're getting on. Not for a while: what's tried next.</summary>
    private void PoolGetsOn(Vector3 at, bool walks, bool clear, float far, float reach, PoolStand s) {
        if(poolRing == null) { poolStillFor = 0; poolLastAt = at; return; }
        // (on their own feet, or stepping back first: not stuck)
        if(!walks || poolSteps || (DateTime.UtcNow - its.Walker.MovedAt).TotalSeconds < 1 || Vector3.Distance(at, poolLastAt) > .12f) { poolStillFor = 0; poolLastAt = at; return; }
        poolStillFor += Math.Clamp(lastDt, 0, .1f); if(poolStillFor < PoolGivesUp) return;
        poolStillFor = 0; poolTried++; poolTriedWay = poolWay;
        if(poolTried == 1) { poolNotBy = poolGoesBy; if(poolNotBy == null) poolTried = 2; }
        // (from here, then: as good as it gets without going anywhere)
        if(poolTried == 2) poolSpot = null;
        if(poolTried > 2 || poolTried == 2 && far > 3.2f) poolJust = true;
        if(LoggingOn) Log.Warning($"[pool] not getting there: {far:0.00} m to go, {(clear ? "straight" : "round it")}; next: {(poolJust ? "hit from here" : poolTried == 1 ? "the other way round" : "stand here")}");
    }
    /// <summary>(Off to there) not "there already" from where they stood last: between the two of them they stayed where they were.</summary>
    internal void PoolSetsOff(Vector3 to) { if(SelfActor() is { } me && Root(me.Address, out var at, out _, out _) && new Vector2(to.X - at.X, to.Z - at.Z).Length() > .20f) its.Walker.ResetArrival(); }
    internal static Vector2 PoolTurned(Vector2 way, float by) { var (s, c) = MathF.SinCos(by); return new(way.X * c - way.Y * s, way.X * s + way.Y * c); }
    /// <summary>Where the white one may go: on the cloth, for the break behind the line.</summary>
    internal static Vector2 PoolWhiteTo(PoolGame g, Vector2 to) { const float x = (float)(PoolTable.Length / 2 - PoolTable.Ball) - .001f, y = (float)(PoolTable.Width / 2 - PoolTable.Ball) - .001f; return new(Math.Clamp(to.X, -x, g.Broken ? x : (float)PoolTable.Head), Math.Clamp(to.Y, -y, y)); }
    /// <summary>To start with: at the nearest of what's theirs.</summary>
    private Vector2 PoolFirstWay(PoolGame g) {
        var aims = g.Aims(g.Turn & 1); var best = Vector2.UnitX; var least = 9f;
        for(var i = 1; i < PoolTable.Balls; i++) if(g.Balls[i].On && (aims < 0 ? i != 8 : aims == 2 ? i == 8 : PoolGame.Kind(i) == aims)) { var to = new Vector2((float)g.Balls[i].X, (float)g.Balls[i].Y) - poolWhite; if(to.Length() < least && to.Length() > .001f) (least, best) = (to.Length(), Vector2.Normalize(to)); }
        return best;
    }

    /// <summary>The best place for that shot, wherever they are now.</summary>
    private void PoolSpotFor(nint me, PoolAct act, in PoolFrame table, float size) {
        if(!Root(me, out var at, out var turn, out var scale)) return;
        its.View.Look(Environment.TickCount64);                     // (the body's read)
        if(its.Standing.BodyOf(me) is not { } body || body.Base.Unit < .01f) return;
        if(poolSpot != null && Vector2.DistanceSquared(poolSpotWay, act.Way) < .0004f && Vector2.DistanceSquared(poolSpotBall, act.Ball) < 1e-6f && poolSpotSize == size) return;
        var k = MathF.Max(scale.Y, .05f); var own = table.Own(at); poolItemBeyond = PoolItem(poolMine) is { } on ? PoolBeyond(on.P) : default;
        var rise = body.Rises > 0 ? act.Rise : PoolRiseFor(body.Base, k, own.Z, size);
        poolSpot = PoolStandFor(new PoolBody(body.Base, k, own.Z + rise, new(own.X, own.Y), act.Hand, poolItemBeyond), size, act.Ball * size, act.Way, poolTried > 1 ? LeanStepMost * k * .55f : null, poolSpot);
        // (too far from the ball by far: no use bending down to it)
        if(poolTried > 1 && poolSpot.Lacks > .40f * k) poolJust = true;
        (poolSpotWay, poolSpotBall, poolSpotSize) = (act.Way, act.Ball, size);
    }

    /// <summary>On the way there by itself, round the table: the next corner, or the spot. Null: stays where it is. (Any key of yours, and it's yours.)</summary>
    internal Vector3? PoolWalks() {
        if(!PoolWalksThem || poolRing is not { } to || poolMine.Length == 0 || PoolItem(poolMine) is not { } on || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out var scale)) return null;
        // (stepped off to the last shot from where the game has them: back there first, then off. Turned to go at once, they were swung round through the table)
        var k = MathF.Max(scale.Y, .05f); var body = its.Standing.BodyOf(me.Address); if(body is { On: true, Fast: < .4f } && (body.Stands.Step.Length() * body.Base.Unit * k > .14f || body.Rises > 0) && poolBack < 1.6f) { poolBack += Math.Clamp(lastDt, 0, .1f); poolSteps = true; return null; }
        poolSteps = false;
        if(body is not { On: true }) poolBack = 0;
        var table = PoolFrameOf(on.P); Vector3 a = table.Own(at), b = table.Own(to);
        var next = PoolRound(new(a.X, a.Y), new(b.X, b.Y), PoolHalf(on.P), .38f * MathF.Max(scale.Y, .4f), poolNotBy);
        if(Vector2.Distance(next, new(b.X, b.Y)) > .02f) poolGoesBy = next;
        // (no way left: not straight through it, then - from where they are)
        else if(poolNotBy != null && poolTried == 1 && Vector2.Distance(PoolRound(new(a.X, a.Y), new(b.X, b.Y), PoolHalf(on.P), .38f * MathF.Max(scale.Y, .4f)), new(b.X, b.Y)) > .02f) { (poolTried, poolSpot) = (2, null); return null; }
        return table.World(next, 0) with { Y = at.Y };
    }
    /// <summary>Half of what's not to be walked through: the table, what it lies on.</summary>
    private Vector2 PoolHalf(Prop p) => new Vector2((float)(PoolTable.Length / 2 + PoolTable.Side), (float)(PoolTable.Width / 2 + PoolTable.Side)) * p.Size + PoolBeyond(p);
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

    // ---- what's under the mouse

    /// <summary>Which place on the cloth that is: on the plan, or through the camera.</summary>
    private bool PoolUnder(in PoolFrame table, float size, Vector2 mouse, out Vector2 on) {
        on = default;
        if(poolEye == PoolEye.Plan && poolPlan is { } plan) { on = (mouse - plan.Middle) / plan.Scale; on.Y = -on.Y; return MathF.Abs(on.X) < PoolTable.Length / 2 + .16 && MathF.Abs(on.Y) < PoolTable.Width / 2 + .16; }
        if(!CameraPosition(out var camera) || !GameGui.ScreenToWorld(mouse, out var seen, 30f)) return false;
        Vector3 a = table.Own(camera), b = table.OwnWay(seen - camera); if(MathF.Abs(b.Z) < 1e-4f) return false;
        var t = ((float)PoolTable.Ball * size - a.Z) / b.Z; if(t <= 0) return false; on = new Vector2(a.X + b.X * t, a.Y + b.Y * t) / size; return on.Length() < 3;
    }
    /// <summary>Which way's back on the screen: away from where the ball's going. Along the cue: down.</summary>
    private Vector2 PoolBackOnScreen(in PoolFrame table, float size, PoolAct act) {
        if(poolEye == PoolEye.Plan) return new Vector2(-act.Way.X, act.Way.Y) * poolFlip;
        if(poolEye == PoolEye.Above && GameGui.WorldToScreen(table.World(act.Ball * size, .03f), out var a) && GameGui.WorldToScreen(table.World((act.Ball - act.Way * .3f) * size, .03f), out var b) && Vector2.Distance(a, b) > 4) return Vector2.Normalize(b - a);
        return Vector2.UnitY;
    }
    private (Vector2 Middle, float Scale)? poolPlan;             // (the plan as it's drawn: below 0 it's the other way round)
    private float poolFlip = 1;                                  // (what's near you on it is low)

    // ---- the camera, held

    private float poolCamMin, poolCamMax, poolCamFar, poolCamYaw, poolCamPitch, poolCamPitchLow, poolCamPitchHigh; private nint poolCamera; internal volatile bool poolCamOn; private Vector3 poolCamAt; private int poolCamTurns;   // (how many frames yet it may take to be turned the way it's to look)

    /// <summary>How you like to see it: from above, unless you've picked another one.</summary>
    private PoolEye PoolEyePicked => config.RpPoolEye switch { 1 => PoolEye.Cue, 3 => PoolEye.Plan, _ => PoolEye.Above };
    /// <summary>Which side of it you're on: that's low on the screen. (Not asked again while the camera's held: it'd turn round between two shots.)</summary>
    private void PoolSide(in PoolFrame table) { if(!poolCamOn && CameraPosition(out var sees)) poolFlip = table.Own(sees).Y > .2f ? -1 : 1; }
    /// <summary>Just come to it: the way you like it. Along the cue only once it's your shot.</summary>
    private void PoolFirstLook(in PoolFrame table) { PoolSide(table); PoolLook(PoolEyePicked == PoolEye.Plan ? PoolEye.Plan : PoolEye.Above); }
    /// <summary>Along the cue, from above, or your own camera and the plan.</summary>
    private void PoolLook(PoolEye eye) { poolEye = eye; poolEyeOn = poolMine.Length > 0; poolCamTurns = 45; if(eye == PoolEye.Plan || !poolEyeOn) PoolCameraBack(); }

    /// <summary>(Every frame) what it turns round, how far out it is. As the phone's camera's held: PhoneCamera.cs.</summary>
    internal unsafe void PoolCameraHeld() {
        if(poolMine.Length == 0 || poolEye == PoolEye.Plan || phone.IsOut || PoolItem(poolMine) is not { } item || SelfActor() is not { } me || !poolActs.TryGetValue(me.Address, out var act)) { PoolCameraBack(); return; }
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance(); var camera = manager != null ? manager->GetActiveCamera() : null; if(camera == null) return;
        its.Camera.On();
        if(!poolCamOn || poolCamera != (nint)camera) {
            PoolCameraBack(); (poolCamMin, poolCamMax, poolCamFar, poolCamYaw, poolCamPitch, poolCamPitchLow, poolCamPitchHigh) = (camera->MinDistance, camera->MaxDistance, camera->Distance, camera->DirH, camera->DirV, camera->DirVMin, camera->DirVMax);
            (poolCamera, poolCamOn, poolCamAt) = ((nint)camera, true, default);
        }
        var table = PoolFrameOf(item.P); var size = item.P.Size; float far;
        var way = poolEye == PoolEye.Cue ? table.Way(act.Way) : table.Way(new Vector2(0, poolFlip)); Vector3 to;
        if(poolEye == PoolEye.Cue) { far = PoolCueFar * MathF.Max(size, .5f); to = table.World(act.BallShown * size, PoolCueUp * MathF.Max(size, .5f)); camera->DirVMin = camera->DirVMax = camera->DirV = -poolTilt; }
        else { far = PoolCamHigh * size; to = table.World(Vector2.Zero, 0) + way * (PoolCamOn * size); camera->DirVMin = camera->DirVMax = camera->DirV = -1.50f; }
        poolCamAt = poolCamAt == default ? to : Vector3.Lerp(poolCamAt, to, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 7));
        // (turned to look down the cue, or straight across the table: what's asked for shows a frame or two later, so not every frame)
        if(poolCamTurns > 0 && --poolCamTurns % 3 == 0 && GameCamera.LookYaw() is { } looks) { var by = WrapPi(MathF.Atan2(way.X, way.Z) - looks); if(MathF.Abs(by) < .004f) poolCamTurns = 0; else camera->DirH = WrapPi(camera->DirH + cameraTurnSign * by); }
        camera->MinDistance = camera->MaxDistance = camera->Distance = camera->InterpDistance = far; camera->DirV = Math.Clamp(camera->DirV, camera->DirVMin, camera->DirVMax);
    }
    internal unsafe void PoolCameraBack() {
        if(!poolCamOn) return; poolCamOn = false; var camera = (FFXIVClientStructs.FFXIV.Client.Game.Camera*)poolCamera; if(camera == null) return;
        (camera->DirVMin, camera->DirVMax, camera->MinDistance, camera->MaxDistance) = (poolCamPitchLow, poolCamPitchHigh, poolCamMin, poolCamMax);
        camera->Distance = camera->InterpDistance = Math.Clamp(poolCamFar, poolCamMin, MathF.Max(poolCamMin, poolCamMax)); (camera->DirH, camera->DirV) = (poolCamYaw, Math.Clamp(poolCamPitch, poolCamPitchLow, MathF.Max(poolCamPitchLow, poolCamPitchHigh)));
    }
    private unsafe void PoolTurnsCamera(float by) { if(!poolCamOn || poolCamera == 0) return; var camera = (FFXIVClientStructs.FFXIV.Client.Game.Camera*)poolCamera; camera->DirH = WrapPi(camera->DirH + by); }
    /// <summary>(The game asks what its camera turns round) The table, while it's held there.</summary>
    internal unsafe bool PoolCameraPoint(nint camera, Vector3* position) { if(!poolCamOn || camera != poolCamera || position == null || !float.IsFinite(poolCamAt.LengthSquared())) return false; *position = poolCamAt; return true; }
}
