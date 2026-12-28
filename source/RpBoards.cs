using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using CardOwe = GrabbySlappy.Plugin.CardOwe;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

// Chess and checkers, in the game: a table with two seats, the board alone (on a table that's there, on the floor), or as big as in a garden. Whoever put it up
// keeps it (BoardKeeper); the two at it say what they'd like, everybody else is told the moves.
internal sealed partial class BoardTables(GameParts parts) : Game(parts) {
    // ---- what the props ask (Games.cs)
    internal override bool Has(string kind) => kind == "board";
    /// <summary>Yours stands there already: it's only what's played on it.</summary>
    internal override bool Chosen(string id, string type) {
        var game = id == RpCheckers ? 1 : 0;
        if(config.RpBoardGame == game) return false;
        foreach(var stands in props.All) {
            if(stands.From.Length > 0 || stands.Going || stands.P.Type != type || !stands.P.Placed) continue;
            if(BoardPlayed(stands)) { rpSaid = "There's a game on at yours."; return true; }
            config.RpBoardGame = game;
            Save();
            if(boardLives.TryGetValue(PoolKey(stands), out var live)) BoardSet(live);
            rpSaid = game == 1 ? "Your board's set up for checkers." : "Your board's set up for chess.";
            return true;
        }
        config.RpBoardGame = game;
        Save();
        return false;
    }
    internal override string PutUpSays(string type) => "Shift + drag moves it. Click what's over it to sit down.";
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => (RpBoardGamePoses, RpBoardGameTips, RpBoardGameDyes, RpBoardGameSets);
    internal override bool Stirs(RpItem item) => BoardStirs(item);
    internal override bool Played(RpItem item) => BoardPlayed(item);
    internal override bool MineIs(RpItem item) => BoardMineIs(item);
    internal override Part[]? Parts(RpItem item) => BoardParts(item);
    internal override void Menu(RpItem item, nint me) => BoardMenu(item);
    /// <summary>The board you're at. Empty: none.</summary>
    internal string Mine => boardMine;

    internal const float BoardJoins = 3.2f, BoardSees = 7f, BoardStays = 3.2f, GardenIs = 8f; internal const double BoardSays = .2;
    internal sealed class BoardLive {
        public string Key = string.Empty, Line = string.Empty; public long Item; public int Seen; public double SeenAt, HeardAt; public BoardKeeper? Keep; public BoardGame? Game; public readonly BoardScene Scene = new(); public Part[]? Parts; public float Off = 99;
        public readonly bool[] Hands = new bool[4]; public readonly float[] Offs = new float[4]; public readonly bool[] Far = new bool[2]; public readonly int[] Up = { -1, -1 }; public readonly CardTable.Fit[] Fits = new CardTable.Fit[2]; public readonly float[] Highs = { BoardScene.TableHigh, BoardScene.TableHigh }; public int EndSeen = -1, OwedFor = -1, SawOn = -1, Pose = -1, SeatsNow = -1; public string Me = string.Empty; public List<int>? Shown; public double WarnedAt = -9;
    }
    internal readonly Dictionary<string, BoardLive> boardLives = new(); internal string boardMine = string.Empty, boardSaid = string.Empty; private BoardWish boardWish = new(); internal bool boardSat, boardWalked; private double boardSaidAt, boardAskedAt; private float boardAway, boardStill; private Vector3? boardRing; private int boardPicked = -1; private Vector3 boardWas; private float boardMoves;

    internal static bool BoardGarden(Prop p) => p.Pose == 2; internal static float BoardSize(Prop p) => BoardGarden(p) ? GardenIs : 1;
    /// <summary>The board's own axes in the world: metres on it, over its squares.</summary>
    internal static CardFrame BoardFrameOf(Prop p) { var high = p.Pose == 0 ? BoardScene.TableHigh : 0; return new(p.Grip.At, p.Grip.Turn, high + BoardScene.High * BoardSize(p)); }
    private RpItem? BoardItem(string key) { foreach(var i in props.All) if(i.P.Rig.Kind == "board" && !i.Going && PoolKey(i) == key) return i; return null; }
    private bool BoardMineIs(RpItem item) => boardMine.Length > 0 && item.P.Rig.Kind == "board" && boardMine == PoolKey(item);
    /// <summary>Somebody's at it: it stays where it is.</summary>
    internal bool BoardPlayed(RpItem item) => boardLives.TryGetValue(PoolKey(item), out var live) && live.Game is { } g && (g.Seats[0].Who.Length > 0 || g.Seats[1].Who.Length > 0);
    private bool BoardStirs(RpItem item) => boardLives.TryGetValue(PoolKey(item), out var live) && (live.Parts == null || live.Scene.Stirs || BoardPlayed(item));
    private nint BoardWho(string who) { if(who.Length == 0) return 0; if(who == Games.Cards.CardMe) return SelfActor()?.Address ?? 0; foreach(var r in pairs.All) if(r.Owner != 0 && CardLetters.Ident(r.Ident) == who) return r.Owner; return 0; }
    private RemotePlayer? BoardPair(string who) { foreach(var r in pairs.All) if(r.Owner != 0 && CardLetters.Ident(r.Ident) == who) return r; return null; }
    /// <summary>What's left on that seat's clock, seconds.</summary>
    internal static double BoardLeft(BoardLive live, int seat) { var g = live.Game!; return Math.Max(0, g.Seats[seat].Left - (g.On && g.Turn == seat && g.Moves.Count >= 2 ? RpClock - live.HeardAt : 0)); }

    // ---- going on

    /// <summary>(The UI, every frame.)</summary>
    internal void BoardStep(float dt) {
        if(props.Count == 0 && boardLives.Count == 0) return; var now = RpClock; var frame = renderFrame; var me = SelfActor()?.Address ?? 0; Vector3 at = default; var there = me != 0 && Root(me, out at, out _, out _);
        foreach(var item in props.All) if(item.P.Rig.Kind == "board" && !item.Going && item.P.Placed) {
            var key = PoolKey(item); if(!boardLives.TryGetValue(key, out var live)) boardLives[key] = live = new BoardLive { Key = key }; (live.Item, live.Seen, live.SeenAt) = (item.P.Id, frame, now); live.Off = there ? Vector3.Distance(at, item.P.Grip.At) : 99; if(live.Pose != item.P.Pose) (live.Pose, live.Scene.Stirs) = (item.P.Pose, true);
            if(item.From.Length == 0 && live.Keep == null) { live.Keep = new BoardKeeper(); live.Game = null; BoardSet(live); } else if(item.From.Length > 0 && live.Keep != null) { (live.Keep, live.Game, live.Line) = (null, null, string.Empty); }
        }
        BoardHears(now); List<string>? gone = null;
        foreach(var (key, live) in boardLives) {
            if(now - live.SeenAt > 20) { (gone ??= new()).Add(key); continue; } if(live.Seen != frame || !props.Find(live.Item, out var on)) continue;   // (gone, in a loading screen: no bone update that'd count on)
            if(live.Keep is { } keep) {
                foreach(var r in pairs.All) if(r.Games.BoardFresh) (r.Games.BoardFresh, r.Games.BoardHeard) = (false, now);   // (they say it again every few seconds: not heard for longer, and they're not there)
                foreach(var r in pairs.All) if(r.Owner != 0 && now - r.Games.BoardHeard < 14 && r.Games.BoardSaid is { } said && said.Key == key && CardLetters.Ident(r.Ident) is { Length: 4 } who && who != Games.Cards.CardMe && (r.Games.BoardRead != said.Line || now - r.Games.BoardAt > 1)) { r.Games.BoardAt = now; r.Games.BoardRead = said.Line; if(r.Games.BoardWish is { } w) keep.Take(who, w, now); }
                if(boardMine == key) keep.Take(Games.Cards.CardMe, boardWish, now); else if(keep.Game.SeatOf(Games.Cards.CardMe) >= 0) keep.Take(Games.Cards.CardMe, new BoardWish(), now); keep.Step(now, who => who == Games.Cards.CardMe ? boardMine == key : BoardPair(who) is { } pair && pair.Games.BoardSaid?.Key == key && now - pair.Games.BoardHeard < 14);
                if(live.Game == null || keep.Game.No != live.Game.No) { live.Line = keep.Game.Say(); BoardTakes(live, now); boardSaidAt = 0; }
            }
            if(live.Game is { } g && live.Off < 30) BoardShown(live, g, on, dt, now);
        }
        if(gone != null) foreach(var key in gone) { boardLives.Remove(key); if(boardMine == key) { BoardUp(); Games.Cards.CardWarns("The board's gone."); } }
        if(me != 0 && there) BoardSelf(me, at, dt, now);
    }
    internal void BoardSet(BoardLive live) => live.Keep?.Set((BoardKind)Math.Clamp(config.RpBoardGame, 0, 1), config.RpBoardGame == 1 ? config.RpBoardRules & 3 | (config.RpBoardMustTake ? 0 : Checkers.Free) : 0, config.RpBoardMinutes, config.RpBoardMinutes > 0 ? config.RpBoardPlus : 0, config.RpBoardStake);
    internal static void BoardTakes(BoardLive live, double now) { if(BoardGame.Hear(live.Line, live.Game) is not { } g) return; live.Game = g; live.HeardAt = now; }
    /// <summary>What's on it, on its way, and what's heard of it; a game that's over: who owes whom.</summary>
    private void BoardShown(BoardLive live, BoardGame g, RpItem item, float dt, double now) {
        Array.Clear(live.Hands); (live.Up[0], live.Up[1]) = (-1, -1);
        for(var i = 0; i < 2; i++) { var who = g.Seats[i].Who; if(who.Length == 0) continue; var turn = g.On && g.Turn == i; if(who == Games.Cards.CardMe) live.Up[i] = turn && boardWish.Ply != g.Moves.Count ? boardPicked : -1; else if(turn && BoardPair(who) is { Games.BoardWish: { } w } && w.Round == g.Round) live.Up[i] = w.Up; if(Games.Cards.cardSits.TryGetValue(BoardWho(who), out var s) && s.Key == live.Key && s.Seat == i && s.W > .8f && s.Shown) { (live.Hands[i * 2], live.Hands[i * 2 + 1]) = (s.Free[s.Lead], s.Free[0] && s.Free[1]); (live.Offs[i * 2], live.Offs[i * 2 + 1]) = live.Far[i] ? (0, 0) : (BoardOff(BoardWho(who), s.Lead), BoardOff(BoardWho(who), 1 - s.Lead)); live.Far[i] = false; for(var h = 0; h < 2; h++) if(live.Scene.HandAt(i, h, now) is { } hand) live.Far[i] |= BoardFar(s, live.Scene.Far(i) ?? hand.At); } }
        // (your own move's seen at once, not only once it's been taken)
        var seat = g.SeatOf(Games.Cards.CardMe); var moves = g.Moves; if(seat >= 0 && live.Key == boardMine && g.On && g.Turn == seat && boardWish.Ply == g.Moves.Count && boardWish.Move >= 0 && boardWish.Move < g.Play.Moves.Count) { live.Shown ??= new(); live.Shown.Clear(); live.Shown.AddRange(g.Moves); live.Shown.Add(boardWish.Move); moves = live.Shown; }
        if(renderFrame % 60 == 0) foreach(var q in g.Seats) if(q.Who.Length > 0 && !Games.Cards.cardKnown.ContainsKey(q.Who)) Games.Cards.CardName(q.Who);   // (while they're there: who it was, if they go)
        live.Scene.Step(g, moves, live.Hands, live.Offs, live.Up, dt, now); var many = 0; var frame = BoardFrameOf(item.P); var size = BoardSize(item.P);
        foreach(var (what, on, loud) in live.Scene.Noises) if(many++ < 3 && live.Off < 14) PlaySound(what == BoardNoise.Take ? "rp_piece_take" : "rp_piece_down_" + (1 + (int)(now * 97) % 3), frame.World(on * size), loud * (size > 2 ? 1.2f : .9f), far: size > 2 ? 18 : 10, source: (nint)item.P.Owner); live.Scene.Noises.Clear();
        if(g.End != BoardEnd.None && live.EndSeen != g.Round) { live.EndSeen = g.Round; var had = Array.IndexOf(g.Played, Games.Cards.CardMe); if(g.Stake > 0 && had >= 0 && g.Winner is 0 or 1 && live.OwedFor != g.Round && live.SawOn == g.Round) { live.OwedFor = g.Round; BoardOwes(g, g.Winner != had, g.Played[1 - had]); } } if(g.On) (live.EndSeen, live.SawOn) = (-1, g.Round);
    }
    /// <summary>Written down with what's owed from the card tables: only here, till it's paid. Won back: struck off again.</summary>
    private void BoardOwes(BoardGame g, bool mine, string who) {
        if(who.Length == 0) return; var owed = config.RpCardOwed ??= new(); var much = g.Stake; var back = owed.Find(o => o.Who == who && o.Mine != mine && !o.Sent); if(back != null) { var off = Math.Min(back.Much, much); back.Much -= off; much -= off; if(back.Much <= 0) owed.Remove(back); }
        if(much > 0) { var had = owed.Find(o => o.Who == who && o.Mine == mine && !o.Sent); if(had != null) had.Much += much; else owed.Add(new CardOwe { Who = who, Name = Games.Cards.CardName(who, true), Uid = pairs.ByCode.FirstOrDefault(r => CardLetters.Ident(r.Value.Ident) == who).Key ?? string.Empty, Much = much, Mine = mine, When = DateTime.Now, GilThen = Games.Cards.CardGil() }); } Games.Cards.cardTold = RpClock; Save();
    }

    // ---- you, at one

    private void BoardJoin(string key, int seat) {
        if(BoardItem(key) is not { } item || !boardLives.TryGetValue(key, out var live) || live.Game is not { } g || SelfActor() is not { } me) return; if(live.Off > BoardJoins * (BoardGarden(item.P) ? 2.2f : 1)) { Games.Cards.CardWarns("Come up to the board."); return; } if(Mounted(me.Address)) { Games.Cards.CardWarns("Get off your mount first."); return; } if(Games.Pool.poolMine.Length > 0) { Games.Cards.CardWarns("You're in a game of pool. Leave that first."); return; } if(Games.Cards.cardMine.Length > 0) { Games.Cards.CardWarns("You're at a card table. Get up from that first."); return; } if(Games.Races.raceMine.Length > 0) { Games.Cards.CardWarns("You're in a race. Get out of the kart first."); return; }
        if(g.Seats[0].There && g.Seats[1].There && g.SeatOf(Games.Cards.CardMe) < 0) { Games.Cards.CardWarns("Two play already."); return; } if(boardMine.Length > 0 && boardMine != key) BoardUp();
        boardMine = key; boardWish = new BoardWish { Seat = seat < 0 ? 1 : seat + 2, Round = g.Round }; (boardSat, boardWalked, boardAway, boardStill, boardPicked, boardAskedAt, boardSaidAt) = (false, false, 0, 0, -1, RpClock, 0);
    }
    /// <summary>Up from it. In the middle of a game the seat's kept for three minutes: back to it, and on it goes.</summary>
    private void BoardUp() { boardMine = string.Empty; boardWish = new(); (boardSat, boardPicked, boardRing, boardSaidAt, boardFlatHeld, boardWhy) = (false, -1, null, 0, -1, string.Empty); Games.Cards.CardLook(false); }
    private void BoardSelf(nint me, Vector3 at, float dt, double now) {
        boardRing = null; var by = Vector3.Distance(at, boardWas) / MathF.Max(dt, .001f); boardWas = at; boardMoves = by is > .35f and < 30 ? .25f : MathF.Max(0, boardMoves - dt); if(boardMine.Length == 0) return;
        if(!boardLives.TryGetValue(boardMine, out var live) || live.Game is not { } g || BoardItem(boardMine) is not { } item) { if(live == null || live.Keep != null || now - live.SeenAt > 4) BoardUp(); boardSat = false; return; }
        var seat = g.SeatOf(Games.Cards.CardMe); if(seat < 0) { if(now - boardAskedAt > 14) { BoardUp(); Games.Cards.CardWarns("The board doesn't answer. Is whoever put it up still here?"); } return; } live.Me = Games.Cards.CardMe;
        // what you say: always for the game that's on
        if(boardWish.Round != g.Round) { boardWish = new BoardWish { Seat = seat + 2, Round = g.Round }; boardPicked = -1; } boardWish.Seat = seat + 2; if(g.On) boardWish.Ready = false; var n = g.Moves.Count;
        if(boardWish.Ply >= 0 && boardWish.Ply < n) (boardWish.Ply, boardWish.Move) = (-1, -1); if(!g.On || g.Turn != seat) boardPicked = -1; boardWish.Up = g.On && g.Turn == seat ? boardPicked : -1;
        // on their way to the seat; sat; walked off
        var garden = BoardGarden(item.P); var own = Seated0(me); var spot = BoardSeat(item, seat, at.Y); var far = Vector2.Distance(new(spot.X, spot.Z), new(at.X, at.Z)); if(garden) { boardSat = false; if(!boardWalked && config.RpCardWalks) { if(far < .5f || boardStill > 6 || boardMoves <= 0 && boardStill > 2) boardWalked = true; else boardRing = spot; boardStill += dt; } boardAway = live.Off > 14 ? boardAway + dt : 0; }
        else {
            var moves = boardMoves > 0; var walks = config.RpCardWalks && !boardWalked && !own; boardSat = own ? live.Off < 2.2f : boardSat ? far < CardStays && !moves : !moves && far < (walks ? .30f : 1.3f); if(boardSat) (boardWalked, boardStill) = (false, 0); else if(far > .30f && !own) boardRing = spot;
            if(boardRing != null && walks && (walkHook || Games.Cards.cardTestWalks)) { boardStill = moves ? 0 : boardStill + dt; if(boardStill > CardGivesUp) { boardStill = 0; boardWalked = true; if(far > 1.3f) Games.Cards.CardWarns("Something's in the way. Go to your seat yourself."); } }
            boardAway = far > BoardStays ? boardAway + dt : 0;
        }
        if(boardAway > 2 && g.On && n > 1 && now - live.WarnedAt > 20) { live.WarnedAt = now; Games.Cards.CardWarns("Come back to the board: your seat's kept, but not for long."); } if(boardAway > (g.On ? 22 : 8)) { var on = g.On && n > 1; BoardUp(); Games.Cards.CardWarns(on ? "You've left the board. Your seat's kept for three minutes: click the board to go on." : "You walked off: you've left the board."); }
    }
    /// <summary>The board you're sat at. Null: you aren't.</summary>
    internal RpItem? BoardSatAt() => boardMine.Length > 0 && boardSat && BoardItem(boardMine) is { } item && !BoardGarden(item.P) ? item : null;
    /// <summary>Straight across it, from that seat.</summary>
    internal (Vector3 To, Vector3 Up, float Far)? BoardFromAbove() { if(BoardItem(boardMine) is not { } item || !(boardSat || BoardGarden(item.P)) || !boardLives.TryGetValue(boardMine, out var live) || live.Game?.SeatOf(Games.Cards.CardMe) is not (>= 0 and var seat)) return null; var f = BoardFrameOf(item.P); return (f.World(Vector2.Zero), f.Way(new Vector2(0, seat == 0 ? 1 : -1)), BoardAboveFar * BoardSize(item.P)); }
    internal const float BoardAboveFar = .80f;   // (all of it, and some of what stands round it)
    internal Vector3 BoardAhead(RpItem item, int seat, float high) => BoardFrameOf(item.P).Way(BoardPlace(seat, high).Ahead);
    /// <summary>Where that seat is on the floor.</summary>
    internal static Vector3 BoardSeat(RpItem item, int seat, float floor) { var f = BoardFrameOf(item.P); if(BoardGarden(item.P)) return f.Floor(new Vector2(0, (seat == 0 ? -1 : 1) * ((BoardScene.Half + BoardScene.Frame) * GardenIs + .55f))) with { Y = floor }; return f.Floor(BoardPlace(seat, item.P.Pose == 0 ? BoardScene.TableHigh : item.P.Grip.At.Y - floor).Seat) with { Y = floor }; }
    /// <summary>...at the board: nearer to it on the floor than at a table.</summary>
    internal static CardTable.Place BoardPlace(int seat, float high) => CardTable.At(CardKind.Board, high < .28f, seat);
    /// <summary>On the way there by itself. Null: stays where it is.</summary>
    internal Vector3? BoardWalks() {
        if(!config.RpCardWalks || boardWalked || boardSat || boardRing is not { } to || BoardItem(boardMine) is not { } on || SelfActor() is not { } me || !Root(me.Address, out var at, out _, out _)) return null; var f = BoardFrameOf(on.P); Vector3 a = f.Own(at), b = f.Own(to); if(Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y)) < .16f) return null;
        if(BoardGarden(on.P)) return f.Floor(PoolRound(new(a.X, a.Y), new(b.X, b.Y), new Vector2(BoardScene.Half + BoardScene.Frame + BoardScene.Tray, BoardScene.Half + BoardScene.Frame) * GardenIs, .35f)) with { Y = at.Y }; return f.Floor(CardTable.Way(CardKind.Board, new(a.X, a.Y), new(b.X, b.Y), .16f)) with { Y = at.Y };
    }

    // ---- its bones (chess.py)

    internal static readonly string[] RpBoardGamePoses = { "Table and seats", "Only the board", "Garden size" }, RpBoardGameDyes = { "Light", "Dark", "Table", "Seats" }; internal static readonly string[] RpBoardGameTips = { "Two play. Click it to sit down.", "For a table that's there already, or the floor.", "As big as you are. The pieces move by themselves." };
    internal static readonly (string Name, string Dyes)[] RpBoardGameSets = { ("Classic", "e3c08c35201a6b3f262f4a43"), ("Ebony and ivory", "f1e8d61412143a2a226e1f2a"), ("Rose", "fbe9eec2557ff3dfe2e79ab5"), ("Marble", "f0f0ee3b40468d90942e3338"), ("Red and cream", "f3e4c29c24204a2a1c7a1d1a"), ("Mint", "f5efdf3f8f78c9b48c5fae97"), ("Midnight", "d9b24e1d27471a1c2c2b335c") };
    private Part[] BoardParts(RpItem item) {
        var p = item.P; var key = PoolKey(item); var parts = item.DrinkParts; var made = parts?.Length == BoardScene.Bones; if(!made) item.DrinkParts = parts = new Part[BoardScene.Bones]; boardLives.TryGetValue(key, out var live); if(made && live != null && live.Parts == parts && !live.Scene.Stirs) return parts!; Array.Fill(parts!, CardHidden); parts![0] = Part.Identity;
        var garden = BoardGarden(p); var size = BoardSize(p); var high = p.Pose == 0 ? BoardScene.TableHigh : 0; if(p.Pose == 0) parts[1] = Part.Identity; var first = live?.Scene.First ?? 0; parts[2] = Part.Map(Vector3.Zero, new(0, 0, high), CardSpin(first == 0 ? 0 : MathF.PI), new(size)); if(live == null) return parts; live.Parts = parts; live.Scene.Stirs = false; var top = high + BoardScene.High * size;
        foreach(var x in live.Scene.All) {
            if(x.Size <= 0) continue; var at = BoardScene.Where(x) * size; var turn = CardSpin(x.Turn + (x.Man ? x.Bone * 1.7f : 0)); if(x.Flip > 0) { var over = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * x.Flip); turn = Quaternion.Normalize(turn * over); var mid = new Vector3(0, 0, BoardScene.ManHigh / 2 * size); at += mid - Vector3.Transform(mid, turn); }
            parts[x.Bone] = Part.Map(x.Rest, at with { Z = at.Z + top }, turn, new(size * x.Size));
        }
        if(garden) return parts; live.SeatsNow = 0;
        for(var i = 0; i < 2; i++) {
            // (the board alone: only for whoever sits down to it without a seat of their own)
            var who = live.Game?.Seats[i].Who ?? string.Empty; CardSitter? s = null; foreach(var o in Games.Cards.cardSits.Values) if(o.Board == live && o.Seat == i) s = o; if(p.Pose == 1 && (s == null || s.Fit.How == CardTable.How.Own)) continue; if(s != null) (live.Fits[i], live.Highs[i]) = (s.Fit, s.High); else if(!(live.Fits[i].Sits && live.Fits[i].Seat > 0) || who.Length == 0) (live.Fits[i], live.Highs[i]) = (CardTable.FitOf(CardTable.Body.Usual, CardKind.Board, false, BoardScene.TableHigh), BoardScene.TableHigh); var fit = live.Fits[i]; if(fit.How == CardTable.How.Own) continue;
            var place = BoardPlace(i, live.Highs[i]); var turn = CardSpin(place.Turn); var rest = BoardScene.ChairRest(i); var on = place.Edge + place.Away * fit.Out; var b = 65 + i * 5; var wide = fit.Broad; var low = high - live.Highs[i]; live.SeatsNow |= 1 << i;
            if(fit.How == CardTable.How.Cushion) { parts[b + 4] = Part.Map(BoardScene.CushionRest(i), new(on.X, on.Y, low + fit.Seat), turn, new(wide, wide, fit.Seat / .08f)); continue; }
            parts[b] = Part.Map(rest + new Vector3(0, 0, .50f), new(on.X, on.Y, low + fit.Seat), turn, new(wide, wide, 1)); parts[b + 1] = Part.Map(rest, new(on.X, on.Y, low), turn, new(1, 1, (fit.Seat - .05f) / .45f)); parts[b + 2] = Part.Map(rest, new(on.X, on.Y, low), turn, new(MathF.Max(1, wide * .9f), MathF.Max(1, wide * .9f), 1)); if(fit.Foot > 0) parts[b + 3] = Part.Map(rest + new Vector3(0, 0, .20f), new(on.X, on.Y, low + fit.Foot - .012f), turn, new(MathF.Min(wide, 1.1f), MathF.Min(wide, 1.1f), 1));
        }
        return parts;
    }

    // ---- told and heard

    /// <summary>,"bw": the boards you keep; "bp": what you say to the one you're at, and whether you've sat down.</summary>
    internal string BoardSay() {
        var now = RpClock; if(boardLives.Count == 0) return boardSaid = string.Empty; if(now - boardSaidAt is >= 0 and < BoardSays) return boardSaid; boardSaidAt = now; var text = new StringBuilder(400); var any = false;
        foreach(var live in boardLives.Values) { if(live.Keep == null || live.Line.Length == 0 || live.Key[0] == '#' || live.Seen < renderFrame - 5) continue; text.Append(any ? "," : ",\"bw\":[").Append("[\"").Append(live.Key).Append("\",\"").Append(live.Line).Append("\",").Append((int)(now / 6) & 63).Append(']'); any = true; } if(any) text.Append(']');
        if(boardMine.Length > 0) text.Append(",\"bp\":[\"").Append(boardMine).Append("\",\"").Append(boardWish.Say()).Append("\",").Append(boardSat ? 1 : 0).Append(',').Append((int)(now / 4) & 63).Append(']'); return boardSaid = text.ToString();
    }
    internal static void BoardHeardFrom(RemotePlayer remote, JsonElement d) {
        remote.Games.Boards = null; remote.Games.BoardFresh = true; if(d.TryGetProperty("bw", out var list) && list.ValueKind == JsonValueKind.Array) foreach(var one in list.EnumerateArray()) { if((remote.Games.Boards?.Count ?? 0) >= 3) break; if(Pair(one, 1700) is { } said) (remote.Games.Boards ??= new()).Add(said); }
        if(d.TryGetProperty("bp", out var at) && Pair(at, 64) is { } wish) { if(remote.Games.BoardSaid?.Line != wish.Line) remote.Games.BoardWish = BoardWish.Hear(wish.Line); remote.Games.BoardSaid = wish; remote.Games.BoardSat = at.GetArrayLength() > 2 && at[2].ValueKind == JsonValueKind.Number && at[2].TryGetInt32(out var sat) && sat == 1; } else { remote.Games.BoardSaid = null; remote.Games.BoardWish = null; remote.Games.BoardSat = false; }
        static (string Key, string Line)? Pair(JsonElement one, int most) => one.ValueKind == JsonValueKind.Array && one.GetArrayLength() >= 2 && one[0].ValueKind == JsonValueKind.String && one[1].ValueKind == JsonValueKind.String && one[0].GetString() is { Length: > 0 and < 24 } key && one[1].GetString() is { } line && line.Length < most ? (key, line) : null;
    }
    /// <summary>The boards of pairs, as they tell them: each only of its own.</summary>
    private void BoardHears(double now) { foreach(var (uid, r) in pairs.ByCode) if(r.Games.Boards is { } list) foreach(var (key, line) in list) if(boardLives.TryGetValue(key, out var live) && live.Keep == null && live.Line != line && props.Find(live.Item, out var item) && item.From == uid) { live.Line = line; BoardTakes(live, now); } }

    /// <summary>(Its menu.)</summary>
    private void BoardMenu(RpItem item) {
        var key = PoolKey(item); if(!boardLives.TryGetValue(key, out var live)) return; var mine = live.Keep != null; if(mine && !BoardPlayed(item)) { for(var i = 0; i < RpBoardGamePoses.Length; i++) if(ImGui.Selectable(RpBoardGamePoses[i], item.P.Pose == i) && RpAdopt(item)) { props.Scene?.SetPose(item.P.Owner, item.P.Id, i); live.Scene.Stirs = true; } ImGui.Separator(); if(ImGui.MenuItem("What's played, for how much")) { boardAsks = key; Games.Cards.cardAcceptAt = RpClock; } }
        if(ImGui.MenuItem("Walk to my seat", string.Empty, config.RpCardWalks)) { config.RpCardWalks ^= true; Save(); } if(ImGui.MenuItem("The board on my screen too", string.Empty, config.RpBoardFlat)) { config.RpBoardFlat ^= true; Save(); } if(boardMine == key && ImGui.MenuItem("Get up")) BoardUp();
    }
}
