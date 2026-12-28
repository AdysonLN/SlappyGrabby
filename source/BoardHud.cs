using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.CardModel;
using static GrabbySlappy.CardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// What's over a board and round it: who plays, whose move it is, the squares a piece may go to - on the board itself and on a flat one on the screen, for whoever
// can't make them out from where they stand. A piece is clicked, then its square, on either. Shares the card tables' buttons.
/// <summary>What's over a board and round it: who plays, whose move it is, where a piece may go.</summary>
internal sealed class BoardHud(GameParts parts, GameHub games) : Game(parts, games) {
    /// <summary>(Its menu.)</summary>
    internal void BoardMenu(RpItem item) {
        var key = PoolKey(item); if(!Games.Boards.boardLives.TryGetValue(key, out var live)) return; var mine = live.Keep != null; if(mine && !Games.Boards.BoardPlayed(item)) { for(var i = 0; i < BoardTables.RpBoardGamePoses.Length; i++) if(ImGui.Selectable(BoardTables.RpBoardGamePoses[i], item.P.Pose == i) && RpAdopt(item)) { props.Scene?.SetPose(item.P.Owner, item.P.Id, i); live.Scene.Anew(); } ImGui.Separator(); if(ImGui.MenuItem("Game and stakes")) { boardAsks = key; } }
        Look.PanelHeading("Player", Dalamud.Interface.FontAwesomeIcon.User, 234 * UiScale);
        if(UiToggle("Walk to seat", ref config.RpCardWalks)) Save();
        if(UiToggle("Show flat board", ref config.RpBoardFlat)) Save();
        if(Games.Boards.boardMine == key && ImGui.MenuItem("Leave table")) Games.Boards.BoardUp();
    }
    private readonly GameView chessHelp = new("chesshelp"), checkersHelp = new("checkershelp");
    internal string boardAsks { get; private set; } = string.Empty; private List<int>? boardTurns; private Vector2 boardTurnsAt; private int boardFlatHeld = -1; private float boardIn; private int boardGivesUp = -1; private double boardAwaySince, boardGivesAt;
    internal static readonly Vector4 BoardGreen = new(.55f, .92f, .62f, 1), BoardBlue = new(.50f, .74f, 1, 1);

    /// <summary>(The UI, every frame.)</summary>
    internal void DrawBoards() {
        if(!config.Enabled || Games.Boards.boardLives.Count == 0 || GameGui.GameUiHidden || phone.IsOut || Client.IsGPosing || SelfActor() is not { } me) return; Games.Cards.Buttons.OverNone(); var view = GameRoom.Now; var k = UiScale * BubbleUsual; var dt = Math.Clamp(ImGui.GetIO().DeltaTime, .0001f, .1f);
        ImGui.SetNextWindowPos(view.From); ImGui.SetNextWindowSize(view.Whole); ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero); ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoInputs;
        try { if(ImGui.Begin("##slappyboard", flags)) {
            var draw = ImGui.GetWindowDrawList(); BoardTables.BoardLive? mine = null; if(Games.Boards.boardMine.Length > 0 && Games.Boards.boardLives.TryGetValue(Games.Boards.boardMine, out var at) && at.Seen >= renderFrame - 2 && at.Game is { } g && g.SeatOf(Games.People.Me) >= 0) mine = at; boardIn += ((mine != null ? 1 : 0) - boardIn) * (1 - MathF.Exp(-dt * 10));
            foreach(var live in Games.Boards.boardLives.Values) if(live != mine && live.Seen >= renderFrame - 2 && live.Off < BoardTables.BoardSees * (live.Pose == 2 ? 2 : 1) && live.Game != null && props.Find(live.Item, out var item)) BoardOver(draw, live, item, k);
            if(mine != null && props.Find(mine.Item, out var on)) {
                GamePanels.Controls(draw, mine.Game!.Kind == BoardKind.Chess ? chessHelp : checkersHelp,
                    config, its.Save, view, "Board controls", k, boardIn, "",
                    ("LMB", "Select piece / move"), (config.RpBoardFlat ? "LMB" : "", "Drag on flat board"), ("RMB", "Options on status bar"));
                Games.Cards.Buttons.Over(GamePanels.ControlsOver);
                BoardAndTurns(draw, view, mine, k); BoardOnIt(draw, mine, on, k); BoardStrip(draw, view, mine, k); } else boardTurns = null;
        }
        } finally { ImGui.End(); ImGui.PopStyleVar(2); }
        if(Games.Cards.Buttons.cardOver || Games.Cards.Buttons.cardHeldSlider != 0) ImGui.SetNextFrameWantCaptureMouse(true);
    }
    internal static string BoardCalled(BoardGame g) => g.Kind == BoardKind.Chess ? "Chess" : "Checkers"; private string BoardNamed(BoardGame g, int seat) => Games.People.Named(g.Seats[seat].Who);
    internal static string BoardTime(double secs) { var s = (int)Math.Ceiling(secs); return secs < 10 ? $"0:0{Math.Max(0, secs):0.0}" : $"{s / 60}:{s % 60:00}"; }
    internal static string BoardFor(BoardGame g) { var clock = g.Timed ? $"{g.Minutes} minutes each" + (g.Plus > 0 ? $", {g.Plus} s more a move" : string.Empty) : string.Empty; return g.Stake > 0 ? CardRules.Full(g.Stake) + " gil" + (clock.Length > 0 ? ", " + clock : string.Empty) : clock; }

    /// <summary>Over one you're near: what's played, who plays; a click and you sit down to it.</summary>
    private void BoardOver(ImDrawListPtr draw, BoardTables.BoardLive live, RpItem item, float k) {
        var g = live.Game!; var garden = BoardTables.BoardGarden(item.P); if(boardAsks == live.Key || !GameGui.WorldToScreen(BoardTables.BoardFrameOf(item.P).World(Vector2.Zero, garden ? 1.25f : .42f), out var on)) return; var a = Math.Clamp((BoardTables.BoardSees * (garden ? 2 : 1) - live.Off) * 1.4f, 0, 1); var near = live.Off < BoardTables.BoardJoins * (garden ? 2.2f : 1); var back = g.SeatOf(Games.People.Me) >= 0; var free = back || !g.On && !(g.Seats[0].Who.Length > 0 && g.Seats[1].Who.Length > 0); var can = near && free && Games.Boards.boardMine.Length == 0 && Games.Cards.cardMine.Length == 0;
        var title = BoardCalled(g);
        var details = BoardFor(g);
        if(g.Seats.Any(s => s.There)) {
            var names = string.Join(" vs ", Enumerable.Range(0, 2).Where(i => g.Seats[i].There).Select(i => BoardNamed(g, i)));
            details = names + (details.Length > 0 ? " \u00b7 " + details : "");
        }
        var action = can ? back ? "Resume game" : "Join table" : g.On ? $"In play \u00b7 Move {g.Moves.Count / 2 + 1}"
            : !free ? "Table full" : !near ? "Move closer to play" : "Leave your table first";
        var half = GamePanels.TableHalf(title, action, details, k);
        var pressed = Games.Cards.Buttons.CardHit(on, half, can, out var over);
        GamePanels.TablePrompt(draw, on, half, k, a, title, action, details, can, over);
        if(pressed) Games.Boards.BoardJoin(live.Key, -1); if(live.Keep != null && near && !Games.Boards.BoardPlayed(item) && Games.Cards.Buttons.CardSmall(draw, on + new Vector2(half.X + 20 * k, 0), FontAwesomeIcon.Cog, "Game and stakes", k, a)) { boardAsks = live.Key; }
    }

    // ---- a piece and where it goes

    /// <summary>Clicked there: one of yours taken up, or the one that's up put down there.</summary>
    private void BoardClick(BoardTables.BoardLive live, int square, Vector2 at) {
        var g = live.Game!; var seat = g.SeatOf(Games.People.Me); if(!g.On || g.Turn != seat || Games.Boards.boardWish.Ply == g.Moves.Count || square < 0) return; var play = g.Play; boardTurns = null;
        if(Games.Boards.boardPicked >= 0 && square != Games.Boards.boardPicked) {
            var fits = new List<int>(); for(var i = 0; i < play.Moves.Count; i++) if(play.Moves[i].From == Games.Boards.boardPicked && play.Moves[i].To == square) fits.Add(i); if(fits.Count == 0) for(var i = 0; i < play.Moves.Count; i++) if(play.Moves[i].From == Games.Boards.boardPicked && Array.IndexOf(play.Moves[i].Path, square) >= 0) fits.Add(i);
            // (a pawn at the far end: into what? Two ways to jump there: the one that takes more)
            if(fits.Count > 1 && g.Kind == BoardKind.Chess) { (boardTurns, boardTurnsAt) = (fits, at); return; } if(fits.Count > 0) { BoardMoves(live, fits.OrderByDescending(i => play.Moves[i].Takes.Length).First()); return; }
        }
        var own = Math.Sign(play.At[square]) == g.Side(seat); var may = own && play.Moves.Any(m => m.From == square); if(own && !may) (boardWhy, boardWhyAt) = (play.Stuck(square).Why, RpClock); else if(Games.Boards.boardPicked >= 0 && !own && g.Kind == BoardKind.Chess && play.Stuck(Games.Boards.boardPicked).Not.Contains(square)) (boardWhy, boardWhyAt) = (Math.Abs((int)play.At[Games.Boards.boardPicked]) == 6 ? "Your king can't go there: that square's attacked." : play.Checked ? "That leaves your king in check." : "That would open your king to attack.", RpClock); else boardWhyAt = -9;
        Games.Boards.BoardPicks(square != Games.Boards.boardPicked && may ? square : -1); Games.Boards.Soon();
    }
    internal void BoardAsksNoMore() => boardAsks = string.Empty;
    /// <summary>(Up from it) nothing in the mouse's hand, nothing said about a move any more.</summary>
    internal void BoardUp() => (boardFlatHeld, boardWhy) = (-1, string.Empty);
    private void BoardMoves(BoardTables.BoardLive live, int number) { (Games.Boards.boardWish.Round, Games.Boards.boardWish.Ply, Games.Boards.boardWish.Move) = (live.Game!.Round, live.Game.Moves.Count, number); boardTurns = null; Games.Boards.Soon(); Games.Boards.BoardPicks(-1); }
    private void BoardTurnsTo(ImDrawListPtr draw, BoardTables.BoardLive live, float k) {
        var g = live.Game!; if(!g.On || g.Turn != g.SeatOf(Games.People.Me) || boardTurns!.Any(i => i >= g.Play.Moves.Count || g.Play.Moves[i].Becomes == 0)) { boardTurns = null; return; } var side = g.Play.Turn; var n = boardTurns!.Count; var size = new Vector2(n * 46 + 16, 58) * k; var min = boardTurnsAt - new Vector2(size.X / 2, size.Y + 16 * k); GamePanels.Panel(draw, min, size, k, 1); var hit = -1; var on = ImGui.GetMousePos(); boardTurnsOver = on.X > min.X && on.Y > min.Y && on.X < min.X + size.X && on.Y < min.Y + size.Y; Games.Cards.Buttons.Over(boardTurnsOver);
        for(var i = 0; i < n; i++) { var at = min + new Vector2((i * 46 + 31) * k, size.Y / 2); var pressed = Games.Cards.Buttons.CardHit(at, new(22 * k), true, out var over); if(over) draw.AddCircleFilled(at, 22 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, .20f)), 28); BoardPiece(draw, g.Play.Moves[boardTurns[i]].Becomes * side, at, 40 * k, 1); if(pressed) hit = boardTurns[i]; } if(hit >= 0) BoardMoves(live, hit); else if(!Games.Cards.Buttons.cardOver && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) boardTurns = null;
    }
    /// <summary>One of them as a picture: 1 to 6 as they're counted, below 0 the dark ones; 7 a man, 8 a king of theirs.</summary>
    internal static void BoardPiece(ImDrawListPtr draw, int piece, Vector2 at, float size, float a) { var picture = Textures.GetFromManifestResource(typeof(BoardTables).Assembly, "GrabbySlappy.Ui.chess_sheet.png").GetWrapOrEmpty(); int col = Math.Abs(piece) - 1, row = piece > 0 ? 0 : 1; Vector2 u = new(col / 8f, row / 2f), h = new(size / 2); at.Y -= (col switch { 0 => .672f, 1 => .602f, 2 => .584f, 3 => .633f, 4 => .543f, 5 => .504f, _ => .5f } - .5f) * size; draw.AddImage(picture.Handle, at - h, at + h, u, u + new Vector2(1 / 8f, .5f), ImGui.GetColorU32(new Vector4(1, 1, 1, a))); }

    /// <summary>What a pawn's to become is asked over the flat board, and has the mouse first.</summary>
    private void BoardAndTurns(ImDrawListPtr draw, GameRoom view, BoardTables.BoardLive live, float k) {
        draw.ChannelsSplit(2); try { draw.ChannelsSetCurrent(1); boardTurnsOver = false; if(boardTurns != null) BoardTurnsTo(draw, live, k); draw.ChannelsSetCurrent(0); if(config.RpBoardFlat && (live.Game!.On || live.Game.End != BoardEnd.None)) BoardFlat(draw, view, live, k); } finally { draw.ChannelsMerge(); }
    }
    private bool boardTurnsOver;
    /// <summary>On the board itself: the squares, and the mouse on them.</summary>
    private void BoardOnIt(ImDrawListPtr draw, BoardTables.BoardLive live, RpItem item, float k) {
        var g = live.Game!; var f = BoardTables.BoardFrameOf(item.P); var size = BoardTables.BoardSize(item.P); var scene = live.Scene; var seat = g.SeatOf(Games.People.Me); var mine = g.On && g.Turn == seat && Games.Boards.boardWish.Ply != g.Moves.Count; const float half = BoardScene.Square / 2;
        bool Corners(int square, float by, Span<Vector2> c) { var o = scene.Spot(square); for(var i = 0; i < 4; i++) if(!GameGui.WorldToScreen(f.World(new Vector3(o.X + (i is 0 or 3 ? -by : by), o.Y + (i < 2 ? -by : by), .0006f) * size), out c[i])) return false; return true; }
        void Fill(int square, Vector4 ink) { if(square < 0) return; Span<Vector2> c = stackalloc Vector2[4]; if(Corners(square, half, c)) draw.AddQuadFilled(c[0], c[1], c[2], c[3], ImGui.GetColorU32(ink)); } void Ring(int square, Vector4 ink, float thick) { Span<Vector2> c = stackalloc Vector2[4]; if(Corners(square, half * .93f, c)) draw.AddQuad(c[0], c[1], c[2], c[3], ImGui.GetColorU32(ink), thick * k); }
        void Dot(int square, Vector4 ink) { var o = scene.Spot(square); Span<Vector2> c = stackalloc Vector2[14]; for(var i = 0; i < 14; i++) { var (s, q) = MathF.SinCos(i * MathF.Tau / 14); if(!GameGui.WorldToScreen(f.World(new Vector3(o.X + q * .0095f, o.Y + s * .0095f, .0006f) * size), out c[i])) return; } draw.AddConvexPolyFilled(ref c[0], 14, ImGui.GetColorU32(ink)); }
        // where the mouse is: at a piece, or the square under it
        var hover = -1; var mouse = ImGui.GetMousePos(); if(!Games.Cards.Buttons.cardOver && !RpMoving && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup) && mine && CameraPosition(out var eye) && GameGui.ScreenToWorld(mouse, out var seen, 40f)) { Vector3 o = f.Own(eye) / size, d = f.Own(seen) / size - o; hover = BoardAt(scene, g, o, SafeNormal(d, Vector3.UnitZ)); }
        if(scene.From >= 0) { Fill(scene.From, CardHud.CardWarm with { W = .16f }); Fill(scene.To, CardHud.CardWarm with { W = .24f }); } if(g.On && g.Play.Checked) { for(var i = 0; i < 64; i++) if(g.Play.At[i] == 6 * g.Play.Turn) Fill(i, CardHud.CardBad with { W = .50f }); foreach(var q in g.Play.Attackers()) Ring(q, CardHud.CardBad, 2.2f); }
        if(mine) { var shown = Games.Boards.boardPicked >= 0 ? Games.Boards.boardPicked : hover >= 0 && Math.Sign(g.Play.At[hover]) == g.Side(seat) ? hover : -1; if(shown < 0 && (g.Play.Checked || g.Kind == BoardKind.Checkers && g.Play.Moves.Count > 0 && g.Play.Moves[0].Takes.Length > 0 && config.RpBoardMustTake)) foreach(var q in g.Play.Moves.Select(m => m.From).Distinct()) Ring(q, BoardGreen with { W = .75f }, 1.4f);   // (one of these it has to be)
            if(shown >= 0) { var dim = Games.Boards.boardPicked >= 0 ? 1 : .7f; Ring(shown, CardHud.CardWarm with { W = dim }, 2); foreach(var m in g.Play.Moves) if(m.From == shown) { if(m.Takes.Length > 0) Ring(m.To, CardHud.CardBad with { W = .9f * dim }, 2); else Dot(m.To, (m.RookFrom >= 0 ? CardHud.CardWarm : BoardGreen) with { W = .9f * dim }); } if(Math.Abs((int)g.Play.At[shown]) == 6 || g.Play.Moves.All(m => m.From != shown)) foreach(var q in g.Play.Stuck(shown).Not) Dot(q, CardHud.CardBad with { W = .8f * dim }); } if(hover >= 0 && (Math.Sign(g.Play.At[hover]) == g.Side(seat) || Games.Boards.boardPicked >= 0)) { Ring(hover, new(1, 1, 1, .8f), 1.4f); Games.Cards.Buttons.Over(true); if(ImGui.IsMouseClicked(ImGuiMouseButton.Left)) BoardClick(live, hover, mouse); } else if(hover >= 0) Games.Cards.Buttons.Over(true); }
    }
    /// <summary>What a line from your eye meets first: a piece (its square), else the square it comes down on. All in the board's own metres.</summary>
    internal static int BoardAt(BoardScene scene, BoardGame g, Vector3 o, Vector3 d) {
        var best = -1; var near = float.MaxValue; foreach(var p in scene.All) {
            if(p.On < 0 || p.Size <= 0) continue; var at = p.At; var r = p.Man ? .0205f : .0165f; var tall = p.Man ? BoardScene.ManHigh : BoardScene.Tall[p.Kind]; float x = o.X - at.X, y = o.Y - at.Y, a = d.X * d.X + d.Y * d.Y, b = x * d.X + y * d.Y, c = x * x + y * y - r * r; if(a < 1e-9f) continue; var q = b * b - a * c; if(q < 0) continue; var w = MathF.Sqrt(q); float t0 = (-b - w) / a, t1 = (-b + w) / a; if(t1 < 0) continue;
            float z0 = o.Z + d.Z * t0 - at.Z, z1 = o.Z + d.Z * t1 - at.Z; if(MathF.Max(z0, z1) < 0 || MathF.Min(z0, z1) > tall) continue; var t = z0 > tall && d.Z < 0 ? (tall + at.Z - o.Z) / d.Z : t0; if(t < near) (near, best) = (t, p.On);
        }
        if(d.Z < -1e-4f) { var t = -o.Z / d.Z; if(t > 0 && t < near && scene.SquareAt(new(o.X + d.X * t, o.Y + d.Y * t)) is >= 0 and var under) best = under; } return best;
    }

    /// <summary>The same board, flat, on the screen: your side at the bottom. Pulled about by its edge, made bigger by its corner.</summary>
    private void BoardFlat(ImDrawListPtr draw, GameRoom view, BoardTables.BoardLive live, float k0) {
        var g = live.Game!; var seat = g.SeatOf(Games.People.Me); var views = config.RpGameViews ??= new(); const float square_ = 35, side = 19; var whole = new Vector2(8 * square_ + 2 * side) * k0; var (min, by) = boardView.Place(views, view.Pos, view.Size, whole, new(view.Size.X - whole.X - 28 * k0, (view.Size.Y - whole.Y) / 2));
        var k = k0 * by; var one = square_ * k; var edge = side * k; var size = whole * by; var mouse = ImGui.GetMousePos(); var a = SmoothStep(boardIn); var in_ = min + new Vector2(edge); var turned = g.Side(seat) < 0; var far = in_ + new Vector2(8 * one);
        var over = !GamePanels.ControlsOver && !boardTurnsOver && !boardView.Held && mouse.X > min.X && mouse.Y > min.Y && mouse.X < min.X + size.X && mouse.Y < min.Y + size.Y; var on = mouse - in_; var square = over && on.X >= 0 && on.Y >= 0 && on.X < 8 * one && on.Y < 8 * one ? Of((int)(on.X / one), (int)(on.Y / one)) : -1; int Of(int x, int y) => turned ? y * 8 + 7 - x : (7 - y) * 8 + x; Vector2 At(int q) { int x = q & 7, y = q >> 3; return in_ + new Vector2((turned ? 7 - x : x) + .5f, (turned ? y : 7 - y) + .5f) * one; }
        GamePanels.Panel(draw, min, size, k, a);
        var dyes = BoardInk(live); var play = g.Play; var pending = g.On && Games.Boards.boardWish.Ply == g.Moves.Count && Games.Boards.boardWish.Move >= 0 && Games.Boards.boardWish.Move < play.Moves.Count ? play.Moves[Games.Boards.boardWish.Move] : null; for(var q = 0; q < 64; q++) { var c = At(q); draw.AddRectFilled(c - new Vector2(one / 2), c + new Vector2(one / 2), ImGui.GetColorU32((((q >> 3) + q & 1) == 0 ? dyes.Dark : dyes.Light) with { W = a })); }
        draw.AddRect(in_ - new Vector2(k), far + new Vector2(k), ImGui.GetColorU32(new Vector4(.05f, .04f, .04f, a)), 0, ImDrawFlags.None, 2 * k);
        void Fill(int q, Vector4 ink) { if(q >= 0) draw.AddRectFilled(At(q) - new Vector2(one / 2), At(q) + new Vector2(one / 2), ImGui.GetColorU32(ink with { W = ink.W * a })); } void Ring(int q, Vector4 ink, float thick) => draw.AddRect(At(q) - new Vector2(one / 2 - k), At(q) + new Vector2(one / 2 - k), ImGui.GetColorU32(ink with { W = ink.W * a }), 2 * k, ImDrawFlags.None, thick * k);
        void Cross(int q) { var c = At(q); var r = one * .17f; for(var w = 0; w < 2; w++) { var ink = ImGui.GetColorU32(w == 0 ? new Vector4(0, 0, 0, .55f * a) : CardHud.CardBad with { W = a }); draw.AddLine(c - new Vector2(r), c + new Vector2(r), ink, (w == 0 ? 5 : 3) * k); draw.AddLine(c + new Vector2(r, -r), c + new Vector2(-r, r), ink, (w == 0 ? 5 : 3) * k); } }
        var last = play.Last; if(pending != null) last = pending; if(last != null) { Fill(last.From, CardHud.CardWarm with { W = .34f }); Fill(last.To, CardHud.CardWarm with { W = .48f }); } var check = g.On && pending == null && play.Checked || g.End == BoardEnd.Mate; if(check) { for(var i = 0; i < 64; i++) if(play.At[i] == 6 * play.Turn) Fill(i, CardHud.CardBad with { W = .72f }); foreach(var q in play.Attackers()) Ring(q, CardHud.CardBad, 3); }
        var mine = g.On && g.Turn == seat && pending == null; if(mine && square >= 0) { Fill(square, new(1, 1, 1, .16f)); if(ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { var had = Games.Boards.boardPicked; BoardClick(live, square, mouse); boardFlatHeld = Games.Boards.boardPicked == square ? square : had == square ? -1 : boardFlatHeld; } } if(boardFlatHeld >= 0 && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) { if(square >= 0 && square != boardFlatHeld && Games.Boards.boardPicked == boardFlatHeld) { var had = Games.Boards.boardPicked; BoardClick(live, square, mouse); if(Games.Boards.boardPicked >= 0 && boardTurns == null) Games.Boards.BoardPicks(had); } boardFlatHeld = -1; }
        for(var q = 0; q < 64; q++) { var piece = play.At[q]; if(pending != null) piece = q == pending.From || pending.Takes.Contains(q) || q == pending.RookFrom ? (sbyte)0 : q == pending.To ? pending.Becomes > 0 ? (sbyte)(pending.Becomes * play.Turn) : play.At[pending.From] : q == pending.RookTo ? play.At[pending.RookFrom] : piece; if(piece == 0) continue; var held = q == boardFlatHeld && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4); BoardPiece(draw, g.Kind == BoardKind.Checkers ? piece + 6 * Math.Sign(piece) : piece, held ? mouse : At(q), one * (held ? 1.10f : .95f), a); }
        // where the one that's up may go; none's up: where the one under the mouse may
        var shown = mine ? Games.Boards.boardPicked >= 0 ? Games.Boards.boardPicked : square >= 0 && Math.Sign(play.At[square]) == g.Side(seat) ? square : -1 : -1; var dim = Games.Boards.boardPicked >= 0 ? 1 : .75f;
        if(shown >= 0) { Ring(shown, CardHud.CardWarm with { W = dim }, Games.Boards.boardPicked >= 0 ? 3 : 2); foreach(var m in play.Moves) if(m.From == shown) { if(m.Takes.Length > 0) { draw.AddCircle(At(m.To), one * .43f, ImGui.GetColorU32(CardHud.CardBad with { W = dim * a }), 28, 3 * k); if(m.Takes[0] != m.To && g.Kind == BoardKind.Chess) Ring(m.Takes[0], CardHud.CardBad with { W = dim }, 2); } else { draw.AddCircleFilled(At(m.To), one * .19f, ImGui.GetColorU32(new Vector4(0, 0, 0, .45f * dim * a)), 20); draw.AddCircleFilled(At(m.To), one * .16f, ImGui.GetColorU32((m.RookFrom >= 0 ? CardHud.CardWarm : BoardGreen) with { W = dim * a }), 20); } if(m.RookFrom >= 0) Ring(m.RookFrom, CardHud.CardWarm with { W = .7f * dim }, 2); } if(Math.Abs((int)play.At[shown]) == 6 || play.Moves.All(m => m.From != shown)) foreach(var q in play.Stuck(shown).Not) Cross(q); }
        else if(mine && (check || g.Kind == BoardKind.Checkers && play.Moves.Count > 0 && play.Moves[0].Takes.Length > 0 && config.RpBoardMustTake)) foreach(var q in play.Moves.Select(m => m.From).Distinct()) Ring(q, BoardGreen, 2);   // (one of these it has to be)
        for(var i = 0; i < 8; i++) {
            var offset = (i + .5f) * one;
            GamePanels.Text(draw, Files[turned ? 7 - i : i], new(in_.X + offset, far.Y + edge * .5f), 14 * k, GamePanels.White, a);
            GamePanels.Text(draw, Ranks[turned ? i : 7 - i], new(min.X + edge * .5f, in_.Y + offset), 14 * k, GamePanels.White, a);
        }
        // under it: what's in the way, what castling's about; else by how much one's ahead
        var says = shown >= 0 ? play.Stuck(shown).Why : string.Empty; if(says.Length == 0 && shown >= 0 && play is Chess chess && Math.Abs((int)play.At[shown]) == 6) says = chess.Castles(); if(says.Length == 0 && RpClock - boardWhyAt < 5) says = boardWhy; var warns = says.Length > 0 && (shown < 0 || play.Moves.All(m => m.From != shown));
        if(g.On && says.Length == 0 && g.Kind == BoardKind.Chess) { var sum = 0; foreach(var p in play.At) sum += Math.Sign(p) * (Math.Abs((int)p) switch { 1 => 1, 2 or 3 => 3, 4 => 5, 5 => 9, _ => 0 }); sum *= g.Side(seat);
            if(sum != 0) {
                var score = sum.ToString("+0;-0;0");
                var ink = sum > 0 ? BoardGreen : CardHud.CardWarm;
                var width = MathF.Min(size.X, 210 * k);
                var y = min.Y + size.Y + 6 * k;
                if(y + 32 * k > view.Pos.Y + view.Size.Y) y = min.Y - 38 * k;
                var start = new Vector2(min.X + (size.X - width) / 2, y);
                GamePanels.Panel(draw, start, new(width, 32 * k), k, a);
                GamePanels.Text(draw, sum > 0 ? "Material advantage" : "Material deficit", start + new Vector2(11, 16) * k, 13 * k, GamePanels.White, a, -1);
                var badge = start + new Vector2(width - 28 * k, 16 * k);
                draw.AddRectFilled(badge - new Vector2(20, 10) * k, badge + new Vector2(20, 10) * k, GamePanels.Ink(ink, .16f * a), 4 * k);
                GamePanels.Text(draw, score, badge, 14 * k, ink, a);
            }
        }
        if(says.Length > 0) { var wide = size.X - 8 * k; var tall = GamePanels.Lines(draw, says, default, wide - 20 * k, 13 * k, GamePanels.White, a, false) + 10 * k; var from = new Vector2(min.X + 4 * k, min.Y + size.Y + 3 * k); if(from.Y + tall > view.Pos.Y + view.Size.Y) from.Y = min.Y - tall - 2 * k; GamePanels.Panel(draw, from, new(wide, tall), k, a, .92f); GamePanels.Lines(draw, says, from + new Vector2(10, 5) * k, wide - 20 * k, 13 * k, warns ? CardHud.CardWarm : GamePanels.White, a); }
        if(!g.On && g.End != BoardEnd.None) {
            GamePanels.BoardResult(draw, in_ + new Vector2(4 * one), 7.6f * one, k, a, g.Winner, seat,
                BoardEnded(g, seat, g.Seats[1 - seat].There ? BoardNamed(g, 1 - seat) : "Opponent"));
        }
        Games.Cards.Buttons.Over(over); if(boardView.Pulled(draw, views, view.Pos, view.Size, whole, min, by, over && square < 0, k0, a, out var pulls)) Save(); Games.Cards.Buttons.Over(pulls && !boardTurnsOver);
    }
    private static readonly GameView boardView = new("board"); private static readonly GameSpot boardTop = new("boardtop"); private float boardWide = 300; private string boardWhy = string.Empty; private double boardWhyAt = -9; private bool boardEyeAsked;
    private static readonly string[] Files = ["A", "B", "C", "D", "E", "F", "G", "H"];
    private static readonly string[] Ranks = ["1", "2", "3", "4", "5", "6", "7", "8"];
    /// <summary>The squares' two colours, as this board has them.</summary>
    private (Vector4 Light, Vector4 Dark) BoardInk(BoardTables.BoardLive live) { var d = props.Find(live.Item, out var item) ? PropDyes.RpDyesOf(item) : null; Vector4 C(int zone, string none, float k, float add) { var hex = d is { Length: >= 24 } ? d.Substring(zone * 6, 6) : none; float V(int i) => MathF.Pow(Math.Clamp(MathF.Pow(Convert.ToInt32(hex.Substring(i * 2, 2), 16) / 255f, 2.2f) * k + add, 0, 1), 1 / 2.2f); return new(V(0), V(1), V(2), 1); } return (C(0, "e3c08c", .92f, 0), C(1, "35201a", 3.4f, .05f)); }

    /// <summary>At the top: who plays, their clocks, whose move it is; what else can be done.</summary>
    private void BoardStrip(ImDrawListPtr draw, GameRoom view, BoardTables.BoardLive live, float k) {
        var g = live.Game!; var a = SmoothStep(boardIn); var seat = g.SeatOf(Games.People.Me); var o = g.Seats[1 - seat]; var now_ = RpClock; if(!(g.On && o.Away)) boardAwaySince = now_; var n = g.Moves.Count; var mine = g.On && g.Turn == seat; var views = config.RpGameViews ??= new(); k *= GameWindowTools.Scale(views, "boardtop"); var at = boardTop.Place(views, view, new(view.Pos.X + view.Size.X / 2, view.Pos.Y + 40 * k), new(-boardWide / 2, -20 * k), new(boardWide / 2, 64 * k)); var white = new Vector4(1, 1, 1, a); var name = o.There ? BoardNamed(g, 1 - seat) : string.Empty;
        var says = g.On ? mine ? g.Play.Checked ? g.Play.Moves.Any(m => Math.Abs((int)g.Play.At[m.From]) == 6) ? "Check! Protect your king" : "Check! Block or capture" : g.Kind == BoardKind.Checkers && g.Play.Moves.Count > 0 && g.Play.Moves[0].Takes.Length > 0 && config.RpBoardMustTake ? "Capture required" : "Your move" : o.Away ? $"{name} got up, their seat's kept" : g.Play.Checked ? $"Check. {name}'s move" : $"{name}'s move" : g.End != BoardEnd.None ? config.RpBoardFlat ? "Game over" : BoardEnded(g, seat, name) : !o.There ? "Waiting for opponent" : BoardFor(g).Length > 0 ? "For " + BoardFor(g) : $"Against {name}"; if(!g.On && g.End == BoardEnd.None && o.There && g.Stake == 0 && g.Timed) says = BoardFor(g);
        // names and clocks at either side of it
        string left = o.There ? name : string.Empty, right = "You", lt = g.Timed && o.There ? BoardTime(BoardTables.BoardLeft(live, 1 - seat)) : string.Empty, rt = g.Timed ? BoardTime(BoardTables.BoardLeft(live, seat)) : string.Empty; float wl = left.Length > 0 ? GamePanels.Wide(left, 13 * k) + (lt.Length > 0 ? GamePanels.Wide(lt, 15 * k) + 10 * k : 0) + 44 * k : 14 * k, wm = GamePanels.Wide(says, 15.5f * k), wr = GamePanels.Wide(right, 13 * k) + (rt.Length > 0 ? GamePanels.Wide(rt, 15 * k) + 10 * k : 0) + 44 * k; if(!o.There) wr = 14 * k; var wide = wl + wm + wr + 28 * k; var min = at - new Vector2(wide / 2, 17 * k); var mouse = ImGui.GetMousePos();
        if(!GamePanels.ControlsOver && mouse.X > min.X && mouse.Y > min.Y && mouse.X < min.X + wide && mouse.Y < min.Y + 34 * k) { Games.Cards.Buttons.Over(true); if(ImGui.IsMouseClicked(ImGuiMouseButton.Right)) its.Handles.OpenFor(live.Item); } boardWide = wide; if(boardTop.Pulled(views, view, at, min, min + new Vector2(wide, 34 * k), true, out _) && boardTop.Moved) Save(); Games.Cards.Buttons.Over(boardTop.Held); GamePanels.Panel(draw, min, new(wide, 34 * k), k, a); CardButtons.CardText(draw, says, new(min.X + wl + 14 * k + wm / 2, at.Y), 15.5f * k, (mine || g.End != BoardEnd.None && g.Winner == seat ? CardHud.CardWarm : CardHud.CardWhite) with { W = a });
        void Dot(Vector2 on, int who) { var light = g.Side(who) > 0; draw.AddCircleFilled(on, 6 * k, ImGui.GetColorU32(light ? new Vector4(.96f, .92f, .82f, a) : new Vector4(.12f, .10f, .10f, a)), 20); draw.AddCircle(on, 6 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, .55f * a)), 20, 1.2f * k); } Vector4 Ink(int who) => BoardTables.BoardLeft(live, who) < 20 && g.On && g.Turn == who ? CardHud.CardBad with { W = a } : white;
        if(left.Length > 0) { var x = min.X + 20 * k; Dot(new(x, at.Y), 1 - seat); x += 13 * k; CardButtons.CardText(draw, left, new(x, at.Y), 13 * k, CardHud.CardDim with { W = .9f * a }, -1); if(lt.Length > 0) CardButtons.CardText(draw, lt, new(x + GamePanels.Wide(left, 13 * k) + 10 * k, at.Y), 15 * k, Ink(1 - seat), -1); x = min.X + wide - 20 * k; Dot(new(x, at.Y), seat); x -= 13 * k; CardButtons.CardText(draw, right, new(x, at.Y), 13 * k, CardHud.CardDim with { W = .9f * a }, 1); if(rt.Length > 0) CardButtons.CardText(draw, rt, new(x - GamePanels.Wide(right, 13 * k) - 10 * k, at.Y), 15 * k, Ink(seat), 1); }
        // what else: taking one back, a draw, giving up, the flat board, getting up
        var y = at.Y + 33 * k; var buttons = new List<(FontAwesomeIcon Icon, string Tip, Action Does)>(); if(g.On && (n > 1 || n == 1 && !mine)) buttons.Add((FontAwesomeIcon.Undo, "Request undo", () => { Games.Boards.boardWish.BackAt = n; Games.Boards.Soon(); })); if(g.On && n > 1) buttons.Add((FontAwesomeIcon.Handshake, "Offer a draw", () => { Games.Boards.boardWish.DrawAt = n; Games.Boards.Soon(); })); if(g.On && n > 1) buttons.Add((FontAwesomeIcon.Flag, boardGivesUp == n && RpClock - boardGivesAt < 4 ? "Click again to resign" : "Resign", () => { if(boardGivesUp == n && RpClock - boardGivesAt < 4) { Games.Boards.boardWish.Gives = true; Games.Boards.Soon(); } else (boardGivesUp, boardGivesAt) = (n, RpClock); }));
        buttons.Add((FontAwesomeIcon.ChessBoard, config.RpBoardFlat ? "Put the flat board away" : "A flat board on the screen", () => { config.RpBoardFlat ^= true; Save(); })); buttons.Add((FontAwesomeIcon.SignOutAlt, g.On && n > 1 ? "Get up. Your seat's kept for three minutes" : "Get up", Games.Boards.BoardUp)); var garden = Games.Boards.BoardItem(Games.Boards.boardMine) is { } its_ && BoardTables.BoardGarden(its_.P); var bx = at.X - (buttons.Count * 32 + (Games.Boards.boardSat ? 106 : 0) + (Games.Boards.boardSat || garden ? 92 : 0)) / 2f * k + 16 * k; foreach(var b in buttons) { if(Games.Cards.Buttons.CardSmall(draw, new(bx, y), b.Icon, b.Tip, k, a, b.Icon == FontAwesomeIcon.ChessBoard && config.RpBoardFlat)) b.Does(); bx += 32 * k; } if(Games.Boards.boardMine.Length == 0) return;
        // through your own eyes, from straight above, or neither: a button each
        if(Games.Boards.boardSat || garden) {
            if(!boardEyeAsked) { boardEyeAsked = true; Games.Cards.Camera.CardLook(config.RpBoardEye, config.RpBoardAbove); } void Looks(bool eyes, bool above) { (config.RpBoardEye, config.RpBoardAbove) = (eyes, above); Save(); Games.Cards.Camera.CardLook(eyes, above); }
            if(Games.Boards.boardSat) { if(Games.Cards.Buttons.CardPill(draw, "First person", new(bx + 34 * k, y), 100 * k, k, a, true, CardHud.CardWhite, 13, 27, selected: Games.Cards.Camera.cardEye)) Looks(!Games.Cards.Camera.cardEye, false); bx += 106 * k; }
            if(Games.Cards.Buttons.CardPill(draw, "Top down", new(bx + 27 * k, y), 86 * k, k, a, true, CardHud.CardWhite, 13, 27, selected: Games.Cards.Camera.cardAbove)) Looks(false, !Games.Cards.Camera.cardAbove);
        } else boardEyeAsked = false; y += 32 * k;
        if(g.On && o.Away) { if(now_ - boardAwaySince > BoardKeeper.Claims + 7) { if(Games.Cards.Buttons.CardPill(draw, "Claim win", new(at.X, y + 12 * k), 230 * k, k, a, true, CardHud.CardWarm, 14, 30)) { Games.Boards.boardWish.YesAt = n; Games.Boards.Soon(); } } else CardButtons.CardText(draw, "You can claim a win after one minute", new(at.X, y + 6 * k), 12.5f * k, CardHud.CardDim with { W = .85f * a }); return; }
        // nobody there: they're waited for; both there, for something: both say so; over: another one
        if(!g.On && !o.There) return;
        if(!g.On && g.End == BoardEnd.None && (g.Stake > 0 || g.Timed)) { if(g.Seats[seat].Ready || Games.Boards.boardWish.Ready) CardButtons.CardText(draw, $"Waiting for {name}", new(at.X, y + 6 * k), 13 * k, CardHud.CardDim with { W = a }); else if(Games.Cards.Buttons.CardPill(draw, "Start", new(at.X, y + 10 * k), 120 * k, k, a, true, CardHud.CardWarm, 15, 34)) { Games.Boards.boardWish.Ready = true; Games.Boards.Soon(); } if(g.Stake > 0) CardButtons.CardText(draw, "Settle the wager manually by trade.", new(at.X, y + 40 * k), 12 * k, CardHud.CardDim with { W = .8f * a }); return; }
        if(!g.On && g.End != BoardEnd.None) {
            if(!config.RpBoardFlat) {
                GamePanels.BoardResult(draw, new(at.X, y + 10 * k), view.Size.X, k, a, g.Winner, seat, "");
                y += 50 * k;
            }
            var score = $"You  {g.Seats[seat].Won}  -  {o.Won}  {name}" + (g.Drawn > 0 ? $"   Draws  {g.Drawn}" : "");
            GamePanels.KeyLine(draw, new(at.X, y + 3 * k), 13 * k, k, a, ("", score));
            var action = new Vector2(at.X, y + 40 * k);
            if((g.Offers & 16 << seat) != 0)
                GamePanels.KeyLine(draw, action, 13 * k, k, a, ("", $"Waiting for {name}"));
            else if(Games.Cards.Buttons.CardPill(draw, (g.Offers & 16 << 1 - seat) != 0 ? "Accept rematch" : "Play again",
                action, 170 * k, k, a, true, Look.Teal, 15, 34)) {
                Games.Boards.boardWish.Again = true;
                Games.Boards.Soon();
            }
            return;
        }
        // (what the other one asks)
        var asks = (g.Offers & 1 << 1 - seat) != 0 ? $"{name} offers a draw" : (g.Offers & 4 << 1 - seat) != 0 ? $"{name} requests an undo" : string.Empty; if(asks.Length > 0 && Games.Boards.boardWish.NoAt != n && Games.Boards.boardWish.YesAt != n) { var w = GamePanels.Wide(asks, 14 * k) + 190 * k; GamePanels.Panel(draw, new(at.X - w / 2, y - 4 * k), new(w, 36 * k), k, a); Games.Cards.Buttons.Over(MathF.Abs(mouse.X - at.X) < w / 2 && MathF.Abs(mouse.Y - y - 14 * k) < 18 * k); CardButtons.CardText(draw, asks, new(at.X - w / 2 + 18 * k, y + 14 * k), 14 * k, white, -1); if(Games.Cards.Buttons.CardPill(draw, "Yes", new(at.X + w / 2 - 112 * k, y + 14 * k), 64 * k, k, a, true, CardHud.CardWarm, 13.5f, 26)) { Games.Boards.boardWish.YesAt = n; Games.Boards.Soon(); } if(Games.Cards.Buttons.CardPill(draw, "No", new(at.X + w / 2 - 42 * k, y + 14 * k), 60 * k, k, a, true, CardHud.CardWhite, 13.5f, 26)) { Games.Boards.boardWish.NoAt = n; Games.Boards.Soon(); } }
        else if((g.Offers & (5 << seat)) != 0) CardButtons.CardText(draw, (g.Offers & 1 << seat) != 0 ? "You've offered a draw" : "You've asked to take it back", new(at.X, y + 4 * k), 12.5f * k, CardHud.CardDim with { W = .85f * a });
    }
    internal static string BoardEnded(BoardGame g, int seat, string name) {
        var won = g.Winner == seat;
        return g.End switch {
            BoardEnd.Mate => "Checkmate",
            BoardEnd.Out => won ? $"{name} has no legal moves" : "No legal moves left",
            BoardEnd.Stale => "Stalemate",
            BoardEnd.Thrice => "Threefold repetition",
            BoardEnd.Dull when g.Moves.Count >= BoardGame.MovesMost => "Move limit reached",
            BoardEnd.Dull => g.Kind == BoardKind.Chess ? "Fifty-move rule" : "Forty moves without a capture",
            BoardEnd.Bare => "Insufficient material",
            BoardEnd.GaveUp => won ? $"{name} resigned" : "You resigned",
            BoardEnd.Time => g.Winner == 2 ? "Time expired without mating material" : won ? $"{name} ran out of time" : "You ran out of time",
            BoardEnd.Agreed => "Draw by agreement",
            BoardEnd.Left => won ? $"{name} left the game" : "You left the game",
            _ => string.Empty
        };
    }
}
