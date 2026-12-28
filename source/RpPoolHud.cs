using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

// What there's to see of a game of pool on the screen: over the table a glass pill to join it by, and while you're in it a scoreboard - one long pill as the
// bubbles are made: who's playing, what each still has to get in, the score, whose shot it is. With your shot a little plan of the table under it, the white
// ball to set the spin on, and how hard.
internal sealed partial class PoolTables {
    internal static readonly Vector3[] PoolInks = { new(.96f, .94f, .88f), new(.93f, .72f, .14f), new(.16f, .32f, .74f), new(.82f, .19f, .15f), new(.42f, .24f, .66f), new(.92f, .45f, .13f), new(.12f, .50f, .28f), new(.55f, .13f, .18f), new(.10f, .10f, .12f) };
    internal static Vector3 PoolInk(int ball) => ball == 0 ? PoolInks[0] : ball == 8 ? PoolInks[8] : PoolInks[(ball - 1) % 8 + 1];
    private string poolAsked = string.Empty; private double poolAskedAt = -9; private float poolBoard; private bool poolBoardDrag; private Vector2 poolBoardGrab;

    internal static string PoolWords(PoolNews news, bool own) => news switch {
        PoolNews.White => "White in: ball in hand", PoolNews.Wrong => "Wrong ball first: ball in hand", PoolNews.Nothing => "Nothing hit: ball in hand", PoolNews.Group => "Groups are set", PoolNews.BlackSpot => "Black back on its spot",
        PoolNews.BlackEarly => "The black too soon", PoolNews.Won => "Black in", PoolNews.Potted => own ? "Again" : "Potted", PoolNews.Missed => "Missed", PoolNews.Break => "Nothing in off the break", PoolNews.Skipped => "Passed on", _ => string.Empty };

    /// <summary>(A click on the table) its button, for a while.</summary>
    private void PoolAsk(RpItem item) => (poolAsked, poolAskedAt) = (PoolKey(item), RpClock);

    /// <summary>(The UI, every frame.)</summary>
    internal void DrawPool() {
        poolPlan = null; poolOver = false;
        if(!config.Enabled || props.Count == 0 || GameGui.GameUiHidden || phone.IsOut || SelfActor() is not { } me) return;
        var view = GameRoom.Now; var k = UiScale * BubbleUsual; var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f);
        ImGui.SetNextWindowPos(view.From); ImGui.SetNextWindowSize(view.Whole);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoInputs;
        try { if(ImGui.Begin("##slappypool", flags)) {
            var draw = ImGui.GetWindowDrawList();
            if(poolAsked.Length > 0 && poolMine != poolAsked) PoolJoinPill(draw, me.Address, k);
            poolBoard += ((poolMine.Length > 0 ? 1 : 0) - poolBoard) * (1 - MathF.Exp(-dt * 10));
            if(poolMine.Length > 0 && poolLives.TryGetValue(poolMine, out var live) && PoolItem(poolMine) is { } on) { PoolLines(draw, me.Address, live, on, k); PoolBoard(draw, view, me.Address, live, on, k); }
        }
        } finally { ImGui.End(); ImGui.PopStyleVar(2); }
        if(poolOver) ImGui.SetNextFrameWantCaptureMouse(true);
    }

    /// <summary>One of its buttons: the mouse on it, pressed.</summary>
    private bool PoolButton(Vector2 at, Vector2 half, bool can, out bool over) {
        var mouse = ImGui.GetMousePos(); over = MathF.Abs(mouse.X - at.X) < half.X && MathF.Abs(mouse.Y - at.Y) < half.Y && !poolHeld; poolOver |= over;
        return over && can && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
    }

    /// <summary>A long pill of the bubbles' glass: its ends round, however long and high.</summary>
    internal static void PoolGlass(ImDrawListPtr draw, Vector2 min, Vector2 size, float alpha, float dark = .46f) {
        var k = size.Y / 25; var glass = ImGui.GetColorU32(new Vector4(1, 1, 1, .95f * alpha)); var picture = BubblePicture("pill", 256);
        draw.AddRectFilled(min + new Vector2(2 * k), min + size - new Vector2(2 * k), ImGui.GetColorU32(new Vector4(.04f, .055f, .09f, dark * alpha)), size.Y * .42f);
        const float left = 9 / 256f, width = 238 / 256f, top = 35 / 128f, tall = 56 / 128f, end = 30 / 256f; var cap = MathF.Min(30 * size.Y / 56, size.X / 2);
        void Piece(float x0, float x1, float u0, float u1) => draw.AddImage(picture, min + new Vector2(x0, 0), min + new Vector2(x1, size.Y), new Vector2(u0, top), new Vector2(u1, top + tall), glass);
        Piece(0, cap, left, left + end); if(size.X > 2 * cap) Piece(cap, size.X - cap, left + end, left + width - end); Piece(size.X - cap, size.X, left + width - end, left + width);
    }
    internal static void PoolText(ImDrawListPtr draw, string text, Vector2 at, float size, Vector4 ink, int side = 0) {
        var min = at - new Vector2(side == 0 ? BubbleWide(text, size) / 2 : side > 0 ? BubbleWide(text, size) : 0, size / 2); min = new(MathF.Round(min.X), MathF.Round(min.Y)); var font = SharpFonts.For(size);
        draw.AddText(font, size, min + Vector2.One, ImGui.GetColorU32(new Vector4(0, 0, 0, .75f * ink.W)), text); draw.AddText(font, size, min, ImGui.GetColorU32(ink), text);
    }

    private void PoolJoinPill(ImDrawListPtr draw, nint me, float k) {
        var gone = RpClock - poolAskedAt; if(gone > 12 || PoolItem(poolAsked) is not { } item || !Root(me, out var at, out _, out _)) { poolAsked = string.Empty; return; }
        var table = PoolFrameOf(item.P); if(!GameGui.WorldToScreen(table.World(Vector2.Zero, .34f * MathF.Max(item.P.Size, .5f)), out var on)) return;
        var g = PoolLiveOf(poolAsked).Game; var near = PoolOff(item.P, at) <= PoolJoins; var (says, can) = PoolJoinSays(g, near, false); var fade = (float)Math.Clamp((12 - gone) * 2, 0, 1);
        float size = 15 * k, high = 31 * k, wide = BubbleWide(says, size) + 34 * k; var pressed = PoolButton(on, new Vector2(wide, high) / 2, can, out var over); if(over) poolAskedAt = RpClock - 3;
        if(over && can) (wide, high) = (wide * 1.04f, high * 1.04f);
        GamePanels.Panel(draw, on - new Vector2(wide, high) / 2, new(wide, high), k, fade, over && can ? .80f : 1); PoolText(draw, says, on, size, new(1, 1, 1, fade * (can ? 1 : .6f)));
        // (before anybody's in it: for two, or for four)
        if(g.In <= 1 && g.Shot == null) {
            var by = on + new Vector2(0, high * .5f + 15 * k); var turns = PoolButton(by, new Vector2(38 * k, 10 * k), near, out var two); PoolText(draw, g.Doubles ? "2 against 2" : "1 against 1", by, 12 * k, new(1, 1, 1, fade * (two ? 1 : .75f)));
            if(two && near) draw.AddLine(by + new Vector2(-30 * k, 8 * k), by + new Vector2(30 * k, 8 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .5f * fade)));
            if(turns && g.Set(!g.Doubles, g.Free) is { } set) { PoolPut(PoolLiveOf(poolAsked), set); PoolLiveOf(poolAsked).Told = set.Say(); poolSaidAt = 0; poolAskedAt = RpClock; }
        }
        if(pressed) { PoolJoin(poolAsked); if(poolMine == poolAsked) poolAsked = string.Empty; }
    }

    /// <summary>A ball, small and flat: a full one, a striped one, one that's in already.</summary>
    internal static void PoolDot(ImDrawListPtr draw, Vector2 at, float r, int ball, bool there, float alpha) {
        if(!there) { draw.AddCircle(at, r * .82f, ImGui.GetColorU32(new Vector4(1, 1, 1, .26f * alpha)), 16, MathF.Max(1, r * .22f)); return; }
        var ink = PoolInk(ball); var full = ball <= 8; draw.AddCircleFilled(at, r, ImGui.GetColorU32(new Vector4(full ? ink : PoolInks[0], alpha)), 18);
        if(!full) { var half = MathF.Asin(.52f); draw.PathArcTo(at, r, -half, half, 6); draw.PathArcTo(at, r, MathF.PI - half, MathF.PI + half, 6); draw.PathFillConvex(ImGui.GetColorU32(new Vector4(ink, alpha))); }
        draw.AddCircleFilled(at - new Vector2(r * .30f, r * .34f), r * .24f, ImGui.GetColorU32(new Vector4(1, 1, 1, .60f * alpha)), 8);
    }

    private string PoolName(string who) {
        if(who.Length == 0) return "Nobody"; if(who == PoolMe) return "You";
        foreach(var remote in pairs.All) if(remote.Owner != 0 && PoolGame.Ident(remote.Ident) == who) { var name = pairs.NameOf(remote.Owner); var cut = name.IndexOf(' '); return cut > 0 ? name[..cut] : name; }
        return "Someone";
    }

    private void PoolBoard(ImDrawListPtr draw, GameRoom view, nint me, PoolLive live, RpItem on, float k) {
        var g = live.Game; var a = poolBoard; var turnMine = PoolTurnMine(live); var side = g.SeatOf(PoolMe) & 1;
        float wide = (g.Free ? 224 : 326) * k, high = 48 * k;
        // (where it was left; else up on the left, the table in the middle to be seen past it)
        var at = config.RpPoolAt.X < 0 ? view.Pos + new Vector2(MathF.Max(view.Size.X * .24f, wide / 2 + 72 * k), 74 * k) : view.At(config.RpPoolAt, new(wide / 2, high));
        var min = at - new Vector2(wide, high) / 2; var mouse = ImGui.GetMousePos(); var over = mouse.X > min.X && mouse.X < min.X + wide && mouse.Y > min.Y && mouse.Y < min.Y + high && !poolHeld; poolOver |= over || poolBoardDrag;
        if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) its.Handles.OpenFor(on.P.Id);
        if(over && !poolBoardDrag) BubblePill("Right-click: options", at - new Vector2(0, high / 2 + 14 * k), 0, a, k, false);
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
        var says = g.Winner >= 0 ? g.Winner == side ? "You win" : PoolName(g.Who[g.Winner].Length > 0 ? g.Who[g.Winner] : g.Who[g.Winner + 2]) + " wins" : live.Run != null || g.Shot != null ? string.Empty : g.Alone(side) && !g.Broken ? "Waiting for someone. Play on alone if you like"
            : turnMine ? poolPlacing ? "Put the white one down" : poolRing != null ? config.RpPoolWalks ? "On your way" : "Go to the ring" : poolHeld ? "Let go to hit" : "Your shot" : PoolName(g.Who[g.Turn]) + "'s shot";
        var news = PoolWords(g.News, turnMine); var line = RpClock - poolTugged < 3.5 ? "You're playing. To walk off, leave with the cross on the right" : news.Length > 0 && says.Length > 0 ? news + ".  " + says : news + says; if(line.Length > 0) GamePanels.KeyLine(draw, at + new Vector2(0, high / 2 + 19 * k), 14 * k, k, a, (string.Empty, line));
        PoolHelp(draw, view, g, side, turnMine, k, a);
        // the little ones at its ends: how it's looked at, out of it. Once it's over: again
        var left = at - new Vector2(wide / 2 + 17 * k, 0); var right = at + new Vector2(wide / 2 + 17 * k, 0);
        if(PoolSmall(draw, right, FontAwesomeIcon.Times, "settings_base", "Leave", k, a)) { PoolLeave(); return; }
        if(g.Winner >= 0) { if(PoolSmall(draw, left, FontAwesomeIcon.Redo, "heart_base", "Play again", k, a)) PoolPut(live, g.Again()); }
        else if(PoolSmall(draw, left, poolEye switch { PoolEye.Cue => FontAwesomeIcon.Eye, PoolEye.Above => FontAwesomeIcon.ArrowDown, _ => FontAwesomeIcon.Map }, "cum_base", poolEye switch { PoolEye.Cue => "Along the cue: click for another view", PoolEye.Above => "From above: click for another view", _ => "On the plan: click for another view" }, k, a)) { var next = (PoolEye)(((int)poolEye + 1) % 3); config.RpPoolEye = next == PoolEye.Plan ? 3 : (int)next; Save(); PoolLook(next); }
        if(PoolSmall(draw, left - new Vector2(28 * k, 0), FontAwesomeIcon.Question, "settings_base", config.RpGameHelp ? "Hide the help" : "Show the help", k, a)) { config.RpGameHelp ^= true; Save(); }
        // (somebody's asleep over it)
        if(!turnMine && g.Winner < 0 && live.Run == null && g.Shot == null && RpClock - live.TurnAt > PoolSlow && PoolSmall(draw, right + new Vector2(28 * k, 0), FontAwesomeIcon.Forward, "settings_base", "Pass them over", k, a) && g.Skip() is { } skipped) PoolPut(live, skipped);
        PoolPlan(draw, view, at + new Vector2(0, high / 2 + 40 * k), at + new Vector2(wide / 2 + 58 * k, 0), live, on, me, k, a, turnMine);
    }
    private bool PoolSmall(ImDrawListPtr draw, Vector2 at, FontAwesomeIcon icon, string glass, string tip, float k, float a) {
        var pressed = PoolButton(at, new(12 * k), true, out var over); var size = 26 * k * (over ? 1.08f : 1); GamePanels.Panel(draw, at - new Vector2(size / 2), new(size), k, a, 1, 6); if(over) draw.AddRectFilled(at - new Vector2(size / 2), at + new Vector2(size / 2), ImGui.GetColorU32(new Vector4(1, 1, 1, .12f * a)), 6 * k); BubbleIcon(draw, at, icon, new(1, 1, 1, a), size * .42f);
        if(over) BubblePill(tip, at + new Vector2(0, -25 * k), 0, a, k, false); return pressed;
    }

    /// <summary>The table small and flat, to aim on; the white ball to set the spin on beside it, how hard round that.</summary>
    /// <summary>What the mouse does just now, and what it's all about: there for as long as you play, or put away with the question mark.</summary>
    private void PoolHelp(ImDrawListPtr draw, GameRoom view, PoolGame g, int side, bool mine, float k, float a) {
        if(!config.RpGameHelp || g.Winner >= 0) return; var rows = new List<(string, string)>(); var where = poolEye switch { PoolEye.Cue => string.Empty, PoolEye.Above => " on the table", _ => " on the plan" };
        if(!mine) { rows.Add(("LMB", "On the left button: another view")); rows.Add(("RMB", "On the scoreboard: options")); }
        else if(poolPlacing) rows.Add(("LMB", "Put the white ball down" + where));
        else { rows.Add(poolEye == PoolEye.Cue ? ("RMB", "Drag: turn, higher, lower") : ("Mouse", "Aim" + where)); rows.Add(("Scroll", poolEye == PoolEye.Cue ? "Turn" : "Aim finely")); rows.Add(("LMB", poolHeld ? "Pull back for power, let go to hit" : "Hold, pull back, let go: hit")); if(poolHeld) rows.Add(("RMB", "Not yet")); }
        var whose = g.Free ? string.Empty : g.GroupOf(side) switch { 0 => "You have the full ones. ", 1 => "You have the striped ones. ", _ => "Whoever pots one first has that kind: full or striped. " };
        var tip = g.Free ? "Just for fun: pot whatever you like." : (g.Aims(side) == 2 ? "Only the black one's left: pot it, and you win. " : whose + "Pot all of yours, then the black one. ") + "Miss, and it's their shot. The white one in a pocket, or somebody else's ball hit first: they may put it down where they like. The black one too early, and you've lost.";
        const float natural = 250; var rowsNow = rows.ToArray(); var whole = GamePanels.Hints(draw, default, "How to play", rowsNow, tip, natural * k, k, a, false); var views = config.RpGameViews ??= new(); var (min, by) = poolHelpView.Place(views, view.Pos, view.Size, whole, new(24 * k, poolEye == PoolEye.Plan ? MathF.Max(view.Size.Y * .34f, 176 * k + ((float)PoolTable.Width * 150 + 26) * k) : view.Size.Y * .34f));
        GamePanels.Hints(draw, min, "How to play", rowsNow, tip, natural * k * by, k * by, a); if(poolHelpView.Pulled(draw, views, view.Pos, view.Size, whole, min, by, true, k, a, out var over)) Save(); poolOver |= over && !poolHeld;
    }
    private static readonly GameView poolHelpView = new("poolhelp"), poolPlanView = new("pool");
    private void PoolPlan(ImDrawListPtr draw, GameRoom view, Vector2 top, Vector2 beside, PoolLive live, RpItem on, nint me, float k, float a, bool turnMine) {
        if(poolEye != PoolEye.Plan && !turnMine) return;
        var act = poolActs.GetValueOrDefault(me); var spin = beside;   // (no plan: next to the board)
        if(poolEye == PoolEye.Plan) {
            var k0 = k; var whole = new Vector2((float)PoolTable.Length * 150 + 26, (float)PoolTable.Width * 150 + 26) * k0; var views = config.RpGameViews ??= new(); var (low, by) = poolPlanView.Place(views, view.Pos, view.Size, whole, top - new Vector2(whole.X / 2, 0) - view.Pos); k = k0 * by; float s = 150 * k, r = MathF.Max(2.2f * k, (float)PoolTable.Ball * s * 1.12f); var half = new Vector2((float)PoolTable.Length / 2, (float)PoolTable.Width / 2) * s; var mid = low + whole * by / 2; poolPlan = (mid, s * poolFlip); var edge = new Vector2(13 * k);
            var mouse = ImGui.GetMousePos(); var dyes = on.Dyes is { Length: 24 } d ? d : RpPoolSets[0].Dyes; Vector3 Dye(int i) => new Vector3(Convert.ToInt32(dyes.Substring(i * 6, 2), 16), Convert.ToInt32(dyes.Substring(i * 6 + 2, 2), 16), Convert.ToInt32(dyes.Substring(i * 6 + 4, 2), 16)) / 255f;
            GamePanels.Shadow(draw, mid - half - edge, mid + half + edge, k, a, 8); draw.AddRectFilled(mid - half - edge, mid + half + edge, ImGui.GetColorU32(new Vector4(Dye(1), a)), 8 * k); draw.AddRect(mid - half - edge, mid + half + edge, ImGui.GetColorU32(new Vector4(0, 0, 0, .55f * a)), 8 * k, ImDrawFlags.None, 1.6f * k);
            draw.AddRectFilled(mid - half, mid + half, ImGui.GetColorU32(new Vector4(Dye(0) * 1.12f, a)), 2 * k); foreach(var (x, y, _) in PoolTable.Holes) draw.AddCircleFilled(mid + new Vector2((float)x, (float)y) * s * .985f, 8.6f * k, ImGui.GetColorU32(new Vector4(.03f, .03f, .035f, a)), 20);
            for(var i = PoolTable.Balls - 1; i >= 0; i--) { var b = live.On[i]; if(b.Z < 0) continue; var p = i == 0 && turnMine ? poolWhite : new Vector2(b.X, b.Y); PoolDot(draw, mid + new Vector2(p.X, -p.Y) * (s * poolFlip), r, i, true, a); }
            if(turnMine && act != null && !poolPlacing) PoolAims(draw, live.Game, act, p => mid + new Vector2(p.X, -p.Y) * (s * poolFlip), k, a, r);
            var onCloth = MathF.Abs(mouse.X - mid.X) < half.X && MathF.Abs(mouse.Y - mid.Y) < half.Y; if(!poolHeld) { if(poolPlanView.Pulled(draw, views, view.Pos, view.Size, whole, low, by, !turnMine || !onCloth, k0, a, out var pulls)) Save(); poolOver |= poolPlanView.Held || pulls && (!turnMine || !onCloth); } spin = mid + new Vector2(half.X + 42 * k, 0);
        }
        if(!turnMine || act == null || poolPlacing) return;
        // (the white one, seen from behind the cue: the dot's where it's hit. It says what it is)
        { var says = spin + new Vector2(17 * k + 15 * k, 0); GamePanels.Text(draw, "Spin", says - new Vector2(0, 7 * k), 13.5f * k, GamePanels.White, a, -1); GamePanels.Text(draw, "drag the dot", says + new Vector2(0, 8 * k), 11.5f * k, GamePanels.Dim, a, -1); }
        var big = 17 * k; var hit = PoolButton(spin, new(big), true, out var over); draw.AddCircleFilled(spin, big, ImGui.GetColorU32(new Vector4(PoolInks[0], .96f * a)), 40); draw.AddCircle(spin, big * .5f, ImGui.GetColorU32(new Vector4(0, 0, 0, .14f * a)), 32, k);
        if(hit) poolSpinning = true; if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) poolSpinning = false;
        if(poolSpinning) { var to = (ImGui.GetMousePos() - spin) / big; if(to.Length() < .09f) to = default; if(to.Length() > .5f) to *= .5f / to.Length(); poolSpin = new(to.X, -to.Y); poolOver = true; }
        draw.AddCircleFilled(spin + new Vector2(poolSpin.X, -poolSpin.Y) * big, 3.4f * k, ImGui.GetColorU32(new Vector4(.85f, .17f, .16f, a)), 16);
        void Ring(float share, Vector4 ink) { if(share <= .003f) return; draw.PathArcTo(spin, big + 5 * k, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * MathF.Min(share, .9999f), 48); draw.PathStroke(ImGui.GetColorU32(ink with { W = ink.W * a }), ImDrawFlags.None, 3.2f * k); }
        Ring(1, new(1, 1, 1, .16f)); var power = MathF.Max(act.Pull, poolPower); Ring(power, Vector4.Lerp(new(1, .82f, .48f, 1), new(1, .33f, .24f, 1), power)); if(over && !poolSpinning) BubblePill("Where your cue hits it. High: it rolls on. Low: it comes back", spin + new Vector2(0, big + 20 * k), 0, a, k, false);
    }
    private bool poolSpinning;

    /// <summary>The line it goes, the ball it meets, where both go from there.</summary>
    internal static void PoolAims(ImDrawListPtr draw, PoolGame g, PoolAct act, Func<Vector2, Vector2?> to, float k, float a, float r) {
        var l = PoolLooks(g.Balls, act.Ball, act.Way); void Line(Vector2 p, Vector2 q, float dim, float thick) { if(to(p) is { } u && to(q) is { } v) { draw.AddLine(u, v, ImGui.GetColorU32(new Vector4(0, 0, 0, .35f * dim * a)), thick + 1.4f * k); draw.AddLine(u, v, ImGui.GetColorU32(new Vector4(1, 1, 1, dim * a)), thick); } }
        Line(act.Ball + act.Way * (float)PoolTable.Ball, l.Meets, .85f, 1.4f * k); if(to(l.Meets) is { } at) draw.AddCircle(at, r, ImGui.GetColorU32(new Vector4(1, 1, 1, .85f * a)), 28, 1.3f * k);
        if(l.Ball >= 0) { var b = new Vector2((float)g.Balls[l.Ball].X, (float)g.Balls[l.Ball].Y); var bad = g.Aims(g.Turn & 1) is var aims && (aims == 2 ? l.Ball != 8 : aims >= 0 ? PoolGame.Kind(l.Ball) != aims : l.Ball == 8) && !g.Free && g.Broken; Line(b, b + l.Goes * (.10f + .22f * l.Full), bad ? .35f : .9f, 1.4f * k); if(l.White != default) Line(l.Meets, l.Meets + l.White * (.06f + .16f * (1 - l.Full)), .5f, 1.1f * k); }
        else Line(l.Meets, l.Meets + l.White * .14f, .45f, 1.1f * k);
    }

    /// <summary>The same in the world, over the cloth; and the ring to go to.</summary>
    private void PoolLines(ImDrawListPtr draw, nint me, PoolLive live, RpItem on, float k) {
        if(!PoolTurnMine(live) || !poolActs.TryGetValue(me, out var act)) return; var table = PoolFrameOf(on.P); var size = on.P.Size;
        Vector2? Screen(Vector2 p) => GameGui.WorldToScreen(table.World(p * size, (float)PoolTable.Ball * size), out var q) ? q : null;
        if(!poolPlacing && poolEye != PoolEye.Plan) { var r = Screen(act.Ball) is { } a && Screen(act.Ball + new Vector2((float)PoolTable.Ball, 0)) is { } b ? Vector2.Distance(a, b) : 6 * k; PoolAims(draw, live.Game, act, Screen, k, 1, MathF.Max(r, 3 * k)); }
        if(poolRing is not { } spot) return;
        for(var pass = 0; pass < 2; pass++) { for(var i = 0; i <= 28; i++) { var u = i / 28f * MathF.Tau; if(GameGui.WorldToScreen(spot + new Vector3(MathF.Cos(u), .02f, MathF.Sin(u)) * (.24f + (pass == 0 ? 0 : .05f * MathF.Sin((float)RpClock * 3))), out var q)) draw.PathLineTo(q); } draw.PathStroke(ImGui.GetColorU32(new Vector4(1, .82f, .55f, pass == 0 ? .95f : .35f)), ImDrawFlags.None, (pass == 0 ? 2.4f : 1.4f) * k); }
    }
}
