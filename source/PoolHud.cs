using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

// Pool scoreboard, table plan and draggable controls.
/// <summary>What's on the screen of a game of pool: the panel, the cue ball from above, the lines on the cloth.</summary>
internal sealed class PoolHud(GameParts parts, GameHub games) : Game(parts, games) {
    internal static readonly Vector3[] PoolInks = { new(.96f, .94f, .88f), new(.93f, .72f, .14f), new(.16f, .32f, .74f), new(.82f, .19f, .15f), new(.42f, .24f, .66f), new(.92f, .45f, .13f), new(.12f, .50f, .28f), new(.55f, .13f, .18f), new(.10f, .10f, .12f) };
    internal static Vector3 PoolInk(int ball) => ball == 0 ? PoolInks[0] : ball == 8 ? PoolInks[8] : PoolInks[(ball - 1) % 8 + 1];
    private string poolAsked = string.Empty; private double poolAskedAt = -9; private float poolBoard; private bool poolBoardDrag; private Vector2 poolBoardGrab;

    internal static string PoolWords(PoolNews news, bool own) => news switch {
        PoolNews.White => "Scratch. Ball in hand", PoolNews.Wrong => "Wrong ball first: ball in hand", PoolNews.Nothing => "Nothing hit: ball in hand", PoolNews.Group => "Groups are set", PoolNews.BlackSpot => "8-ball respotted",
        PoolNews.BlackEarly => "8-ball pocketed early", PoolNews.Won => "8-ball pocketed", PoolNews.Potted => own ? "Again" : "Potted", PoolNews.Missed => "Missed", PoolNews.Break => "Dry break", PoolNews.Skipped => "Turn skipped", _ => string.Empty };

    /// <summary>(A click on the table) its button, for a while.</summary>
    internal void PoolAsk(RpItem item) => (poolAsked, poolAskedAt) = (PoolKey(item), RpClock);

    /// <summary>(The UI, every frame.)</summary>
    internal void DrawPool() {
        Games.Pool.Aim.PoolAnew();
        if(!config.Enabled || props.Count == 0 || GameGui.GameUiHidden || phone.IsOut || SelfActor() is not { } me) return;
        var view = GameRoom.Now; var k = UiScale * BubbleUsual; var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f);
        ImGui.SetNextWindowPos(view.From); ImGui.SetNextWindowSize(view.Whole);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoInputs;
        try { if(ImGui.Begin("##slappypool", flags)) {
            var draw = ImGui.GetWindowDrawList();
            if(poolAsked.Length > 0 && Games.Pool.poolMine != poolAsked) PoolJoinPill(draw, me.Address, k);
            poolBoard += ((Games.Pool.poolMine.Length > 0 ? 1 : 0) - poolBoard) * (1 - MathF.Exp(-dt * 10));
            if(Games.Pool.poolMine.Length > 0 && Games.Pool.poolLives.TryGetValue(Games.Pool.poolMine, out var live) && Games.Pool.PoolItem(Games.Pool.poolMine) is { } on) { PoolLines(draw, me.Address, live, on, k); PoolBoard(draw, view, me.Address, live, on, k); }
        }
        } finally { ImGui.End(); ImGui.PopStyleVar(2); }
        if(Games.Pool.Aim.poolOver) ImGui.SetNextFrameWantCaptureMouse(true);
    }

    /// <summary>One of its buttons: the mouse on it, pressed.</summary>
    private bool PoolButton(Vector2 at, Vector2 half, bool can, out bool over) {
        var mouse = ImGui.GetMousePos(); over = !GamePanels.ControlsOver && MathF.Abs(mouse.X - at.X) < half.X && MathF.Abs(mouse.Y - at.Y) < half.Y && !Games.Pool.Aim.poolHeld; Games.Pool.Aim.PoolOver(over);
        return over && can && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
    }

    internal static void PoolText(ImDrawListPtr draw, string text, Vector2 at, float size, Vector4 ink, int side = 0) =>
        GamePanels.Text(draw, text, at, size, ink, 1, side);

    private void PoolJoinPill(ImDrawListPtr draw, nint me, float k) {
        var gone = RpClock - poolAskedAt; if(gone > 12 || Games.Pool.PoolItem(poolAsked) is not { } item || !Root(me, out var at, out _, out _)) { poolAsked = string.Empty; return; }
        var table = PoolBodies.PoolFrameOf(item.P); if(!GameGui.WorldToScreen(table.World(Vector2.Zero, .34f * MathF.Max(item.P.Size, .5f)), out var on)) return;
        var g = Games.Pool.PoolLiveOf(poolAsked).Game; var near = PoolTables.PoolOff(item.P, at) <= PoolTables.PoolJoins; var (says, can) = PoolTables.PoolJoinSays(g, near, false); var fade = (float)Math.Clamp((12 - gone) * 2, 0, 1);
        var half = GamePanels.TableHalf("Pool", says, "", k);
        var pressed = PoolButton(on, half, can, out var over);
        if(over) poolAskedAt = RpClock - 3;
        GamePanels.TablePrompt(draw, on, half, k, fade, "Pool", says, "", can, over);
        // (before anybody's in it: for two, or for four)
        if(g.In <= 1 && g.Shot == null) {
            var by = on + new Vector2(0, half.Y + 15 * k); var turns = PoolButton(by, new Vector2(38 * k, 10 * k), near, out var two); PoolText(draw, g.Doubles ? "2 against 2" : "1 against 1", by, 12 * k, new(1, 1, 1, fade * (two ? 1 : .75f)));
            if(two && near) draw.AddLine(by + new Vector2(-30 * k, 8 * k), by + new Vector2(30 * k, 8 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .5f * fade)));
            if(turns && g.Set(!g.Doubles, g.Free) is { } set) { Games.Pool.PoolPut(Games.Pool.PoolLiveOf(poolAsked), set); Games.Pool.PoolLiveOf(poolAsked).Told = set.Say(); Games.Pool.Soon(); poolAskedAt = RpClock; }
        }
        if(pressed) { Games.Pool.PoolJoin(poolAsked); if(Games.Pool.poolMine == poolAsked) poolAsked = string.Empty; }
    }

    /// <summary>A ball, small and flat: a full one, a striped one, one that's in already.</summary>
    internal static void PoolDot(ImDrawListPtr draw, Vector2 at, float r, int ball, bool there, float alpha) {
        if(!there) { draw.AddCircle(at, r * .82f, ImGui.GetColorU32(new Vector4(1, 1, 1, .26f * alpha)), 16, MathF.Max(1, r * .22f)); return; }
        var ink = PoolInk(ball); var full = ball <= 8; draw.AddCircleFilled(at, r, ImGui.GetColorU32(new Vector4(full ? ink : PoolInks[0], alpha)), 18);
        if(!full) { var half = MathF.Asin(.52f); draw.PathArcTo(at, r, -half, half, 6); draw.PathArcTo(at, r, MathF.PI - half, MathF.PI + half, 6); draw.PathFillConvex(ImGui.GetColorU32(new Vector4(ink, alpha))); }
        draw.AddCircleFilled(at - new Vector2(r * .30f, r * .34f), r * .24f, ImGui.GetColorU32(new Vector4(1, 1, 1, .60f * alpha)), 8);
    }

    private string PoolName(string who) {
        if(who.Length == 0) return "Nobody"; if(who == Games.Pool.PoolMe) return "You";
        foreach(var remote in pairs.All) if(remote.Owner != 0 && PoolGame.Ident(remote.Ident) == who) { var name = pairs.NameOf(remote.Owner); var cut = name.IndexOf(' '); return cut > 0 ? name[..cut] : name; }
        return "Someone";
    }

    private void PoolBoard(ImDrawListPtr draw, GameRoom view, nint me, PoolTables.PoolLive live, RpItem on, float k) {
        var g = live.Game; var a = poolBoard; var turnMine = Games.Pool.Aim.PoolTurnMine(live); var side = g.SeatOf(Games.Pool.PoolMe) & 1;
        PoolHelp(draw, view, g, side, turnMine, k, a);
        var views = config.RpGameViews ??= new();
        var original = k;
        var zoom = GameWindowTools.Scale(views, "poolscore");
        k *= zoom;
        float wide = (g.Free ? 224 : 326) * k, high = 48 * k;
        // (where it was left; else up on the left, the table in the middle to be seen past it)
        var at = config.RpPoolAt.X < 0 ? view.Pos + new Vector2(MathF.Max(view.Size.X * .24f, wide / 2 + 72 * k), 74 * k) : view.At(config.RpPoolAt, new(wide / 2, high));
        var min = at - new Vector2(wide, high) / 2; var mouse = ImGui.GetMousePos(); var over = !GamePanels.ControlsOver && mouse.X > min.X && mouse.X < min.X + wide && mouse.Y > min.Y && mouse.Y < min.Y + high && !Games.Pool.Aim.poolHeld; Games.Pool.Aim.PoolOver(over || poolBoardDrag);
        over &= !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        if(GameWindowTools.Zoom(views, "poolscore", min, min + new Vector2(wide, high), zoom, over && !poolBoardDrag)) Save();
        if(GameWindowTools.ResetMenu("poolscore", over && !poolBoardDrag && ImGui.IsMouseClicked(ImGuiMouseButton.Right), out var options)) {
            config.RpPoolAt = new(-1, -1);
            Save();
        }
        if(options) its.Handles.OpenFor(on.P.Id);
        if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) (poolBoardDrag, poolBoardGrab) = (true, at - mouse);
        if(poolBoardDrag) { if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) config.RpPoolAt = mouse + poolBoardGrab - view.From; else { poolBoardDrag = false; Save(); } }
        GamePanels.Panel(draw, min, new(wide, high), k, a);
        for(var s = 0; s < 2; s++) {
            // (yours on the left)
            var who = s == 0 ? side : 1 - side; var out_ = s == 0 ? -1f : 1f; var x = at.X + out_ * (wide / 2 - 28 * k); var turn = g.Winner < 0 && (g.Turn & 1) == who; var bright = g.Winner >= 0 ? g.Winner == who : turn;
            var name = PoolName(g.Who[turn ? g.Turn : g.Who[who].Length > 0 ? who : who + 2]); if(g.Doubles && !turn && g.Who[who].Length > 0 && g.Who[who + 2].Length > 0) name += " +1";
            PoolText(draw, name, new(x, at.Y - (g.Free ? 0 : 5.6f) * k), 13.5f * k, new(1, 1, 1, a * (bright ? 1 : .74f)), s == 0 ? -1 : 1);
            if(turn) { var u = .75f + .25f * MathF.Sin((float)RpClock * 4); draw.AddRectFilled(new(MathF.Min(x, x - out_ * 96 * k), at.Y + high * .5f - 6.6f * k), new(MathF.Max(x, x - out_ * 96 * k), at.Y + high * .5f - 5 * k), ImGui.GetColorU32(new Vector4(1, .76f, .48f, a * (turnMine && who == side ? u : .55f))), k); }
            if(g.Free) continue;
            var kind = g.GroupOf(who); var aims = g.Aims(who); var d = 12.2f * k;
            for(var i = 0; i < 7; i++) { var ball = kind < 0 ? 0 : kind * 8 + 1 + i; PoolDot(draw, new(x - out_ * (4.8f * k + i * d), at.Y + 9.4f * k), 4.8f * k, ball, kind >= 0 && g.Balls[ball].On, a); }
            if(aims == 2 && g.Winner < 0) PoolDot(draw, new(x - out_ * (4.8f * k + 7.4f * d), at.Y + 9.4f * k), 5.6f * k, 8, true, a);
        }
        if(!g.Free) { PoolText(draw, $"{g.Won[side]} : {g.Won[1 - side]}", at - new Vector2(0, 1 * k), 20 * k, new(1, 1, 1, a)); }
        // under it: what just happened, whose shot it is
        var news = PoolWords(g.News, turnMine);
        if(g.Winner >= 0) {
            var won = g.Winner == side;
            GamePanels.Result(draw, at + new Vector2(0, high / 2 + 46 * k), view.Size.X, k, a,
                won ? "Victory" : "Defeat", news, won ? FontAwesomeIcon.Trophy : FontAwesomeIcon.Flag, won ? Look.Teal : Look.Coral);
        } else {
            var says = live.Run != null || g.Shot != null ? string.Empty : g.Alone(side) && !g.Broken ? "Waiting for a player. Practice while you wait."
                : turnMine ? Games.Pool.Aim.poolPlacing ? "Place the cue ball" : Games.Pool.Walk.poolRing != null ? config.RpPoolWalks ? "Walking to shot" : "Move to the ring" : Games.Pool.Aim.poolHeld ? "Release to shoot" : "Your shot" : PoolName(g.Who[g.Turn]) + "'s shot";
            var line = RpClock - Games.Pool.Walk.poolTugged < 3.5 ? "Use the close button to leave the table" : news.Length > 0 && says.Length > 0 ? news + ".  " + says : news + says;
            if(line.Length > 0) GamePanels.KeyLine(draw, at + new Vector2(0, high / 2 + 19 * k), 14 * k, k, a, (string.Empty, line));
        }
        // the little ones at its ends: how it's looked at, out of it. Once it's over: again
        var left = at - new Vector2(wide / 2 + 17 * k, 0); var right = at + new Vector2(wide / 2 + 17 * k, 0);
        if(PoolSmall(draw, right, FontAwesomeIcon.Times, "Leave", k, a)) { Games.Pool.PoolLeave(); return; }
        if(g.Winner >= 0) { if(PoolSmall(draw, left, FontAwesomeIcon.Redo, "Play again", k, a)) Games.Pool.PoolPut(live, g.Again()); }
        else if(PoolSmall(draw, left, Games.Pool.Camera.poolEye switch { PoolAim.PoolEye.Cue => FontAwesomeIcon.Eye, PoolAim.PoolEye.Above => FontAwesomeIcon.ArrowDown, _ => FontAwesomeIcon.Map }, Games.Pool.Camera.poolEye switch { PoolAim.PoolEye.Cue => "Along the cue: click for another view", PoolAim.PoolEye.Above => "From above: click for another view", _ => "On the plan: click for another view" }, k, a)) { var next = (PoolAim.PoolEye)(((int)Games.Pool.Camera.poolEye + 1) % 3); config.RpPoolEye = next == PoolAim.PoolEye.Plan ? 3 : (int)next; Save(); Games.Pool.Camera.PoolLook(next); }
        if(PoolSmall(draw, left - new Vector2(28 * k, 0), FontAwesomeIcon.Question, config.RpGameHelp ? "Hide rules" : "Show rules", k, a)) { config.RpGameHelp ^= true; Save(); }
        // (somebody's asleep over it)
        if(!turnMine && g.Winner < 0 && live.Run == null && g.Shot == null && RpClock - live.TurnAt > PoolTables.PoolSlow && PoolSmall(draw, right + new Vector2(28 * k, 0), FontAwesomeIcon.Forward, "Skip inactive player", k, a) && g.Skip() is { } skipped) Games.Pool.PoolPut(live, skipped);
        PoolPlan(draw, view, at + new Vector2(0, high / 2 + (g.Winner >= 0 ? 94 : 40) * k), at + new Vector2(wide / 2 + 58 * k, 0), live, on, me, original, a, turnMine);
    }
    private bool PoolSmall(ImDrawListPtr draw, Vector2 at, FontAwesomeIcon icon, string tip, float k, float a) {
        var pressed = PoolButton(at, new(12 * k), true, out var over);
        GamePanels.Tool(draw, at, icon, tip, k, a, over, icon == FontAwesomeIcon.Question && config.RpGameHelp);
        return pressed;
    }

    private void PoolHelp(ImDrawListPtr draw, GameRoom view, PoolGame g, int side, bool mine, float k, float a) {
        if(g.Winner >= 0) return;
        var aim = mine && !Games.Pool.Aim.poolPlacing;
        var cue = Games.Pool.Camera.poolEye == PoolAim.PoolEye.Cue;
        var tip = !config.RpGameHelp ? "" : g.Free ? "Free play. Pot any ball." :
            (g.Aims(side) == 2 ? "Pot the black ball to win." :
            g.GroupOf(side) switch {
                0 => "Pot the solids, then the black ball.",
                1 => "Pot the stripes, then the black ball.",
                _ => "The first ball potted decides solids or stripes. Clear your group, then pot black."
            }) + " Miss, and it's their shot. Pot the white ball or hit a wrong ball first, and they place it anywhere." + (g.Aims(side) == 2 ? "" : " Pot black too early, and you lose.");
        GamePanels.Controls(draw, poolHelpView, config, its.Save, view, "Pool controls", k, a, tip,
            (aim ? cue ? "RMB" : "Mouse" : "", cue ? "Drag to aim" : Games.Pool.Camera.poolEye == PoolAim.PoolEye.Above ? "Aim on table" : "Aim on plan"),
            (aim ? "Scroll" : "", cue ? "Turn" : "Fine aim"),
            (mine ? "LMB" : "", Games.Pool.Aim.poolPlacing ? "Place cue ball" : "Pull back, release to shoot"),
            (Games.Pool.Aim.poolHeld ? "RMB" : "", "Cancel shot"),
            ("LMB", "Switch view on scoreboard"),
            ("RMB", "Options on scoreboard"));
        Games.Pool.Aim.PoolOver(GamePanels.ControlsOver && !Games.Pool.Aim.poolHeld);
    }
    private static readonly GameView poolHelpView = new("poolhelp"), poolPlanView = new("pool");
    private void PoolPlan(ImDrawListPtr draw, GameRoom view, Vector2 top, Vector2 beside, PoolTables.PoolLive live, RpItem on, nint me, float k, float a, bool turnMine) {
        if(Games.Pool.Camera.poolEye != PoolAim.PoolEye.Plan && !turnMine) return;
        var act = Games.Pool.Bodies.poolActs.GetValueOrDefault(me); var spin = beside;   // (no plan: next to the board)
        if(Games.Pool.Camera.poolEye == PoolAim.PoolEye.Plan) {
            var k0 = k; var whole = new Vector2((float)PoolTable.Length * 150 + 26, (float)PoolTable.Width * 150 + 26) * k0; var views = config.RpGameViews ??= new(); var (low, by) = poolPlanView.Place(views, view.Pos, view.Size, whole, top - new Vector2(whole.X / 2, 0) - view.Pos); k = k0 * by; float s = 150 * k, r = MathF.Max(2.2f * k, (float)PoolTable.Ball * s * 1.12f); var half = new Vector2((float)PoolTable.Length / 2, (float)PoolTable.Width / 2) * s; var mid = low + whole * by / 2; Games.Pool.Aim.PoolPlanAt(mid, s * Games.Pool.Camera.poolFlip); var edge = new Vector2(13 * k);
            var mouse = ImGui.GetMousePos(); var dyes = on.Dyes is { Length: 24 } d ? d : PoolTables.RpPoolSets[0].Dyes; Vector3 Dye(int i) => new Vector3(Convert.ToInt32(dyes.Substring(i * 6, 2), 16), Convert.ToInt32(dyes.Substring(i * 6 + 2, 2), 16), Convert.ToInt32(dyes.Substring(i * 6 + 4, 2), 16)) / 255f;
            GamePanels.Shadow(draw, mid - half - edge, mid + half + edge, k, a, 8); draw.AddRectFilled(mid - half - edge, mid + half + edge, ImGui.GetColorU32(new Vector4(Dye(1), a)), 8 * k); draw.AddRect(mid - half - edge, mid + half + edge, ImGui.GetColorU32(new Vector4(0, 0, 0, .55f * a)), 8 * k, ImDrawFlags.None, 1.6f * k);
            draw.AddRectFilled(mid - half, mid + half, ImGui.GetColorU32(new Vector4(Dye(0) * 1.12f, a)), 2 * k); foreach(var (x, y, _) in PoolTable.Holes) draw.AddCircleFilled(mid + new Vector2((float)x, (float)y) * s * .985f, 8.6f * k, ImGui.GetColorU32(new Vector4(.03f, .03f, .035f, a)), 20);
            for(var i = PoolTable.Balls - 1; i >= 0; i--) { var b = live.On[i]; if(b.Z < 0) continue; var p = i == 0 && turnMine ? Games.Pool.Aim.poolWhite : new Vector2(b.X, b.Y); PoolDot(draw, mid + new Vector2(p.X, -p.Y) * (s * Games.Pool.Camera.poolFlip), r, i, true, a); }
            if(turnMine && act != null && !Games.Pool.Aim.poolPlacing) PoolAims(draw, live.Game, act, p => mid + new Vector2(p.X, -p.Y) * (s * Games.Pool.Camera.poolFlip), k, a, r);
            var onCloth = MathF.Abs(mouse.X - mid.X) < half.X && MathF.Abs(mouse.Y - mid.Y) < half.Y; if(!Games.Pool.Aim.poolHeld) { if(poolPlanView.Pulled(draw, views, view.Pos, view.Size, whole, low, by, !turnMine || !onCloth, k0, a, out var pulls)) Save(); Games.Pool.Aim.PoolOver(poolPlanView.Held || pulls && (!turnMine || !onCloth)); } spin = mid + new Vector2(half.X + 42 * k, 0);
        }
        if(!turnMine || act == null || Games.Pool.Aim.poolPlacing) return;
        // (the white one, seen from behind the cue: the dot's where it's hit. It says what it is)
        { var says = spin + new Vector2(17 * k + 15 * k, 0); GamePanels.Text(draw, "Spin", says - new Vector2(0, 7 * k), 13.5f * k, GamePanels.White, a, -1); GamePanels.Text(draw, "drag the dot", says + new Vector2(0, 8 * k), 11.5f * k, GamePanels.Dim, a, -1); }
        var big = 17 * k; var hit = PoolButton(spin, new(big), true, out var over); draw.AddCircleFilled(spin, big, ImGui.GetColorU32(new Vector4(PoolInks[0], .96f * a)), 40); draw.AddCircle(spin, big * .5f, ImGui.GetColorU32(new Vector4(0, 0, 0, .14f * a)), 32, k);
        if(hit) poolSpinning = true; if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) poolSpinning = false;
        if(poolSpinning) { var to = (ImGui.GetMousePos() - spin) / big; if(to.Length() < .09f) to = default; if(to.Length() > .5f) to *= .5f / to.Length(); Games.Pool.Aim.PoolSpins(new(to.X, -to.Y)); }
        draw.AddCircleFilled(spin + new Vector2(Games.Pool.Aim.poolSpin.X, -Games.Pool.Aim.poolSpin.Y) * big, 3.4f * k, ImGui.GetColorU32(new Vector4(.85f, .17f, .16f, a)), 16);
        void Ring(float share, Vector4 ink) { if(share <= .003f) return; draw.PathArcTo(spin, big + 5 * k, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * MathF.Min(share, .9999f), 48); draw.PathStroke(ImGui.GetColorU32(ink with { W = ink.W * a }), ImDrawFlags.None, 3.2f * k); }
        Ring(1, new(1, 1, 1, .16f)); var power = MathF.Max(act.Pull, Games.Pool.Aim.poolPower); Ring(power, Vector4.Lerp(new(1, .82f, .48f, 1), new(1, .33f, .24f, 1), power)); if(over && !poolSpinning) GamePanels.Hint("Aim high for topspin or low for backspin", spin + new Vector2(0, big + 20 * k), a, k);
    }
    private bool poolSpinning;

    /// <summary>The line it goes, the ball it meets, where both go from there.</summary>
    internal static void PoolAims(ImDrawListPtr draw, PoolGame g, PoolBodies.PoolAct act, Func<Vector2, Vector2?> to, float k, float a, float r) {
        var l = PoolAim.PoolLooks(g.Balls, act.Ball, act.Way); void Line(Vector2 p, Vector2 q, float dim, float thick) { if(to(p) is { } u && to(q) is { } v) { draw.AddLine(u, v, ImGui.GetColorU32(new Vector4(0, 0, 0, .35f * dim * a)), thick + 1.4f * k); draw.AddLine(u, v, ImGui.GetColorU32(new Vector4(1, 1, 1, dim * a)), thick); } }
        Line(act.Ball + act.Way * (float)PoolTable.Ball, l.Meets, .85f, 1.4f * k); if(to(l.Meets) is { } at) draw.AddCircle(at, r, ImGui.GetColorU32(new Vector4(1, 1, 1, .85f * a)), 28, 1.3f * k);
        if(l.Ball >= 0) { var b = new Vector2((float)g.Balls[l.Ball].X, (float)g.Balls[l.Ball].Y); var bad = g.Aims(g.Turn & 1) is var aims && (aims == 2 ? l.Ball != 8 : aims >= 0 ? PoolGame.Kind(l.Ball) != aims : l.Ball == 8) && !g.Free && g.Broken; Line(b, b + l.Goes * (.10f + .22f * l.Full), bad ? .35f : .9f, 1.4f * k); if(l.White != default) Line(l.Meets, l.Meets + l.White * (.06f + .16f * (1 - l.Full)), .5f, 1.1f * k); }
        else Line(l.Meets, l.Meets + l.White * .14f, .45f, 1.1f * k);
    }

    /// <summary>The same in the world, over the cloth; and the ring to go to.</summary>
    private void PoolLines(ImDrawListPtr draw, nint me, PoolTables.PoolLive live, RpItem on, float k) {
        if(!Games.Pool.Aim.PoolTurnMine(live) || !Games.Pool.Bodies.poolActs.TryGetValue(me, out var act)) return; var table = PoolBodies.PoolFrameOf(on.P); var size = on.P.Size;
        Vector2? Screen(Vector2 p) => GameGui.WorldToScreen(table.World(p * size, (float)PoolTable.Ball * size), out var q) ? q : null;
        if(!Games.Pool.Aim.poolPlacing && Games.Pool.Camera.poolEye != PoolAim.PoolEye.Plan) { var r = Screen(act.Ball) is { } a && Screen(act.Ball + new Vector2((float)PoolTable.Ball, 0)) is { } b ? Vector2.Distance(a, b) : 6 * k; PoolAims(draw, live.Game, act, Screen, k, 1, MathF.Max(r, 3 * k)); }
        if(Games.Pool.Walk.poolRing is not { } spot) return;
        for(var pass = 0; pass < 2; pass++) { for(var i = 0; i <= 28; i++) { var u = i / 28f * MathF.Tau; if(GameGui.WorldToScreen(spot + new Vector3(MathF.Cos(u), .02f, MathF.Sin(u)) * (.24f + (pass == 0 ? 0 : .05f * MathF.Sin((float)RpClock * 3))), out var q)) draw.PathLineTo(q); } draw.PathStroke(ImGui.GetColorU32(new Vector4(1, .82f, .55f, pass == 0 ? .95f : .35f)), ImDrawFlags.None, (pass == 0 ? 2.4f : 1.4f) * k); }
    }
}
