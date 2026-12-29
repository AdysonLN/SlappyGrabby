using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

// Your shot: where the white one goes, which way, how hard, with what spin on it. Three ways to look at it, the same mouse for all: along the cue, from right
// over the table, or on a little plan of it with your own camera left alone. Held down and drawn back is how hard; let go of, it's hit.
/// <summary>Your shot: where the cue points, how hard it's drawn back, the white ball put down by hand.</summary>
internal sealed class PoolAim(GameParts parts, GameHub games) : Game(parts, games) {
    internal enum PoolEye { Plan, Cue, Above }
    internal const float PoolDraw = 190;                          // (pixels back for as hard as it goes)
    // (along the cue it turns round a spot over the white one, so far off and so far down: low enough for the white one to be at the bottom and what's shot at in the middle. It looked down as steeply as your own camera had, all of that was up behind the scoreboard)
    internal const float PoolCueFar = .523f, PoolCueUp = .205f, PoolCueTilt = .30f; internal const float PoolCueFlat = .14f, PoolCueSteep = .80f;
    internal const float PoolCamHigh = 2.35f, PoolCamOn = .13f;   // (from above: over the cloth, looking that much past its middle: the scoreboard's up there)
    internal Vector2 poolWhite { get; private set; } = new((float)PoolTable.Head, 0); internal Vector2 poolSpin { get; private set; } private Vector2 poolAimAt, poolPressed;
    internal bool poolPlacing { get; private set; } internal bool poolHeld { get; private set; } internal bool poolOver { get; private set; } private bool poolMayGo;
    internal float poolPower { get; private set; } private float poolSet;                                       // (let go of before they were down on it: hit that hard as soon as they are)
    private float poolFine; private int poolTurnFor = -1; 
    internal const float PoolGivesUp = 1.1f; internal const float PoolSetMost = 7f;    // (seconds: not getting on; let go of, and still not down on it)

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

    internal bool PoolTurnMine(PoolTables.PoolLive live) => live is { Run: null, Work: null } && live.Game is { Shot: null, Winner: < 0 } g && g.Who[g.Turn] == Games.Pool.PoolMe;

    /// <summary>What the mouse is at: where it is on the cloth (or which way it's looked), pressed, held, drawn back so far.</summary>
    internal readonly record struct PoolMouse(bool On, Vector2 At, bool Moved, Vector2? Looks, bool Click, bool Held, bool Off, float Drawn, float Turns);
    private PoolMouse? poolMouse;                                // (given, not looked at: the tests)

    private PoolMouse PoolMouseNow(in PoolBodies.PoolFrame table, float size, PoolBodies.PoolAct act) {
        var io = ImGui.GetIO(); var mouse = io.MousePos; var free = !poolOver && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup) && !RpMoving;
        var on = Games.Pool.Camera.PoolUnder(table, size, mouse, out var at) && free; var moved = Vector2.Distance(mouse, poolAimAt) > 5; if(moved) poolAimAt = mouse;
        Vector2? looks = null; if(Games.Pool.Camera.poolEye == PoolEye.Cue && Games.Pool.Camera.poolCam.Held && Games.Pool.Camera.poolCamTurns == 0 && GameCamera.LookYaw() is { } yaw) { var w = table.OwnWay(new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw))); if(w.X * w.X + w.Y * w.Y > .01f) looks = Vector2.Normalize(new(w.X, w.Y)); }
        if(free || poolHeld) ImGui.SetNextFrameWantCaptureMouse(poolHeld || on || io.MouseWheel != 0 || Games.Pool.Camera.poolEye == PoolEye.Cue && Games.Pool.Camera.poolCam.Held);
        var click = (on || free && looks != null) && ImGui.IsMouseClicked(ImGuiMouseButton.Left); if(click) poolPressed = mouse;
        // (along the cue the camera turns, and the aim with it: by the wheel, or dragged with the right button)
        var wheel = io.KeyCtrl ? 0 : io.MouseWheel;
        var turns = Games.Pool.Camera.poolEye == PoolEye.Cue ? PoolCueTurns(free, looks != null, wheel, io.KeyShift, io.MouseDelta.X) : free ? wheel * (io.KeyShift ? .0004f : .0025f) : 0;
        if(poolDragsView && Games.Pool.Camera.poolEye == PoolEye.Cue) Games.Pool.Camera.PoolTilts(io.MouseDelta.Y / UiScale * PoolDragTurn * .5f);   // (up and down with it: further off, nearer)
        return new(on, at, moved, looks, click, ImGui.IsMouseDown(ImGuiMouseButton.Left), ImGui.IsMouseClicked(ImGuiMouseButton.Right), poolHeld ? (Vector2.Dot(mouse - poolPressed, Games.Pool.Camera.PoolBackOnScreen(table, size, act)) - 6 * UiScale) / (PoolDraw * UiScale) : 0, turns);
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
    internal void PoolPlays(nint me, PoolTables.PoolLive live, RpItem on, PoolBodies.PoolAct act) {
        var g = live.Game; var size = on.P.Size; var table = PoolBodies.PoolFrameOf(on.P); Games.Pool.Walk.PoolStays(); poolMayGo = false; poolPower = poolSet;
        if(!PoolTurnMine(live)) {
            // (hit, or somebody else's: up again once the cue's come to rest)
            if(act.StruckFor < 0) (act.Down, act.Pull) = (false, 0);
            (poolHeld, poolPlacing, poolTurnFor, poolSet) = (false, false, -1, 0); 
            // (along the cue: till the balls lie still, then from above)
            if(Games.Pool.Camera.poolEye == PoolEye.Cue && !(g.Who[g.Turn] == Games.Pool.PoolMe && (g.Shot != null || live.Run != null || live.Work != null))) Games.Pool.Camera.PoolLook(PoolEye.Above); return;
        }
        if(poolTurnFor != g.Shots * 4096 + g.Turn) {
            poolTurnFor = g.Shots * 4096 + g.Turn; (poolHeld, poolPlacing, poolSpin, poolFine, poolSet, act.Pull) = (false, g.Hand, default, 0, 0, 0);
            poolWhite = new((float)g.Balls[0].X, (float)g.Balls[0].Y); act.Way = poolWay = PoolFirstWay(g); Games.Pool.Camera.PoolLook(Games.Pool.Camera.PoolEyePicked);
            Games.Pool.Walk.PoolTriesAnew(); Games.Pool.Camera.PoolSide(table);
        }
        var m = poolMouse ?? PoolMouseNow(table, size, act);
        if(poolPlacing) {
            // (put down where the mouse is: behind the line for the break)
            act.Down = false;
            if(m.On) { var to = PoolWhiteTo(g, m.At); if(g.Room_(to.X, to.Y, 0)) poolWhite = to; }
            act.Ball = poolWhite; if(m.On && m.Click) { poolPlacing = false; act.Way = poolWay = PoolFirstWay(g); Games.Pool.PoolPutDown(live, poolWhite); }
            return;
        }
        act.Ball = poolWhite;
        // which way
        if(!poolHeld && poolSet == 0) {
            if(m.Looks is { } looks) poolWay = looks;
            else if(m.On) { if(m.Moved) poolFine = 0; var to = m.At - poolWhite; if(to.Length() > (float)PoolTable.Ball) poolWay = PoolTurned(Vector2.Normalize(to), poolFine); }
            if(m.Turns != 0) { if(m.Looks != null) Games.Pool.Camera.poolCam.Turn(m.Turns); else poolFine += m.Turns; }
        }
        // (a few drinks in you: it won't stay where you point it, drawn back or not)
        var t = (float)(RpClock % 1000); act.Way = tipsy.Drunk > .05f ? PoolTurned(poolWay, tipsy.Drunk * (.020f * MathF.Sin(t * 1.3f) + .010f * MathF.Sin(t * 2.9f + 1))) : poolWay;
        // (aimed somewhere else altogether: there may be a way to that)
        if((Games.Pool.Walk.poolTried > 0 || Games.Pool.Walk.poolJust) && poolSet == 0 && !poolHeld && Vector2.Dot(poolWay, Games.Pool.Walk.poolTriedWay) < .90f) { Games.Pool.Walk.PoolSpotAnew(); }
        // where to be for that: as soon as they're near enough, down they go
        Games.Pool.Walk.PoolSpotFor(me, act, table, size);
        if(Games.Pool.Walk.poolSpot is { } s && Root(me, out var at, out var turned, out var scale)) {
            var there = table.World(s.Hips, 0) with { Y = at.Y }; var far = Vector2.Distance(new(there.X, there.Z), new(at.X, at.Z)); var k = MathF.Max(scale.Y, .05f); var reach = LeanStepMost * k;
            // (walked all the way by itself, only the last of it's a step. That was up to 84 cm from wherever they'd got to: over a corner, on a small one right across it)
            var walks = Games.Pool.Walk.PoolWalksThem && Games.Pool.Walk.poolStuck < 2.5f; var body = its.Standing.BodyOf(me);
            var own = table.Own(at); var drawn = table.Own(PoolBodies.PoolStood(body, at, turned, k).At); var half = Games.Pool.Walk.PoolHalf(on.P);
            var clear = PoolWalk.PoolRound(new(own.X, own.Y), s.Hips, half, .38f * k) == s.Hips && PoolWalk.PoolRound(new(drawn.X, drawn.Y), s.Hips, half, .38f * k) == s.Hips
                // (right by it, its corner's edge between: that's no way through it)
                || far < .28f * k && MathF.Max(MathF.Abs(own.X) - half.X, MathF.Abs(own.Y) - half.Y) > -.02f;
            act.Down = act.StruckFor < 0 && clear && !Games.Pool.Walk.poolJust && (act.Down ? far < reach * (Games.Pool.Walk.poolTried > 1 ? .85f : .66f) : far < (walks && Games.Pool.Walk.poolTried < 2 ? .34f * MathF.Max(k, .6f) : reach * .80f));
            if(act.Down) (act.Told, act.Stand, act.StandWay, act.StandBall) = (true, s, act.Way, act.Ball); Games.Pool.Walk.PoolHeadsFor(there, act.Down);
            Games.Pool.Walk.PoolGetsOn(at, walks, clear, far, reach, s);
            // (it doesn't get there: something's in the way, or the game won't walk. From where they are, then)
            Games.Pool.Walk.PoolStuck(act.Down, clear && far < reach * .80f && body is not { Fast: > .25f });
        }
        act.Tilt = poolSpin; poolMayGo = act.Down && act.Still > .10f || Games.Pool.Walk.poolJust;
        // how hard: drawn back while they're still on their way too. Let go of by then, it's hit once they're down (another click, and it's not)
        if(poolSet > 0) {
            if(m.Click || m.Off) { (poolSet, act.Pull) = (0, 0); Games.Pool.Walk.PoolSetNow(); return; }
            Games.Pool.Walk.PoolSetWaits(act.Down && act.Still > .1f);
            act.Pull = act.Down && act.Still > .45f || Games.Pool.Walk.poolJust ? MathF.Min(poolSet, act.Pull + lastDt * 1.8f) : 0;   // (a moment over it first: for whoever's watching they got there later)
            if(act.Pull >= poolSet && act.PullShown > poolSet * .9f) { poolSet = 0; Games.Pool.PoolHit(live, poolWhite, PoolTable.Part(act.Way.X, act.Way.Y), act.Pull, poolSpin); }
            return;
        }
        if(!poolHeld) { act.Pull = 0; poolHeld = m.Click; return; }
        var pull = Math.Clamp(m.Drawn, 0, 1); act.Pull = poolMayGo ? pull : 0; poolPower = pull;
        if(m.Off) { (poolHeld, act.Pull) = (false, 0); return; }
        if(m.Held) return;
        poolHeld = false;
        if(pull <= .02f) act.Pull = 0; else if(poolMayGo && act.PullShown > pull * .8f) Games.Pool.PoolHit(live, poolWhite, PoolTable.Part(act.Way.X, act.Way.Y), pull, poolSpin); else { poolSet = pull; Games.Pool.Walk.PoolSetNow(); }
    }
    internal Vector2 poolWay { get; private set; } = Vector2.UnitX;   // (as it's pointed: what's drunk about it comes on top)
    /// <summary>(Drawn anew) the mouse on nothing of it yet.</summary>
    internal void PoolAnew() => (poolPlan, poolOver) = (null, false);
    internal void PoolOver(bool on) => poolOver |= on;
    /// <summary>Where the cue meets it, picked with the mouse.</summary>
    internal void PoolSpins(Vector2 at) => (poolSpin, poolOver) = (at, true);
    internal void PoolPlanAt(Vector2 middle, float scale) => poolPlan = (middle, scale);
    internal static Vector2 PoolTurned(Vector2 way, float by) { var (s, c) = MathF.SinCos(by); return new(way.X * c - way.Y * s, way.X * s + way.Y * c); }
    /// <summary>Where the white one may go: on the cloth, for the break behind the line.</summary>
    internal static Vector2 PoolWhiteTo(PoolGame g, Vector2 to) { const float x = (float)(PoolTable.Length / 2 - PoolTable.Ball) - .001f, y = (float)(PoolTable.Width / 2 - PoolTable.Ball) - .001f; return new(Math.Clamp(to.X, -x, g.Broken ? x : (float)PoolTable.Head), Math.Clamp(to.Y, -y, y)); }
    /// <summary>To start with: at the nearest of what's theirs.</summary>
    private Vector2 PoolFirstWay(PoolGame g) {
        var aims = g.Aims(g.Turn & 1); var best = Vector2.UnitX; var least = 9f;
        for(var i = 1; i < PoolTable.Balls; i++) if(g.Balls[i].On && (aims < 0 ? i != 8 : aims == 2 ? i == 8 : PoolGame.Kind(i) == aims)) { var to = new Vector2((float)g.Balls[i].X, (float)g.Balls[i].Y) - poolWhite; if(to.Length() < least && to.Length() > .001f) (least, best) = (to.Length(), Vector2.Normalize(to)); }
        return best;
    }
    internal (Vector2 Middle, float Scale)? poolPlan { get; private set; }             // (the plan as it's drawn: below 0 it's the other way round)
}
