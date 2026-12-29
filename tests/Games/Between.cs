using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy.Tests;

// What lies between two games, two people or two windows: heard from one another, one at a time, a click that's only for one of them.
internal static unsafe partial class Program {
    private static uint hasGil = 60_000_000;

    /// <summary>A pool game told and heard is the same one, as far along: somebody who joins, somebody's shot, are later than what you had.</summary>
    private static void PoolTold() {
        var kind = Open.Kind("PoolGame"); dynamic Of(int shots, int seq) { var g = kind.Fresh(5u); g.Shots = shots; g.Seq = seq; return g; } dynamic Heard(dynamic g) => kind.Hear((string)g.Say());
        var back = Heard(Of(5, 7)); Check((int)back.Shots == 5 && (int)back.Seq == 7, "told, and heard as another", $"{back.Shots} {back.Seq}");
        Check((bool)Heard(Of(0, 2)).Newer(Of(0, 1)), "somebody's joined, and it isn't taken"); Check((bool)Heard(Of(2, 1)).Newer(Of(1, 9)), "a shot of theirs isn't taken"); Check(!(bool)Heard(Of(1, 3)).Newer(Of(2, 1)), "an older one's taken");
    }

    /// <summary>A break from the cards is for something else. Back at them only once that's left.</summary>
    private static void Busy() {
        var roster = Open.Of(h.Get("roster")!); string uid = roster.syncUid ?? ""; roster.syncUid = "CODEAAAAAA"; var cards = games.Cards; h.Setting("RpCardHosted", false);
        var item = Up("rp_cardtable", Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; var seat = Seat(item, "poker"); stands = new(seat.X, Stood.Y, seat.Z); Frames(3); cards.CardOpen(key); Frames(3); Join(cards, key, "poker"); Check(Till(8, () => (bool)cards.cardSat), "sat down"); cards.Stay.CardRest(); Frames(20);
        var pool = Up("rp_pooltable", stands + new Vector3(0, 0, -1.6f)); Frames(5); games.Pool.PoolJoin((string)pool.Key); Frames(10); Check((string)games.Pool.poolMine == (string)pool.Key, "on a break: pool", games.Pool.poolMine);
        var live = cards.cardLives[key]; cards.Stay.CardSitsAgain(live, (int)live.Game.SeatOf(cards.CardMe)); Frames(5); Check((string)cards.cardMine == "" && (string)cards.Stay.cardRests == key && ((string)cards.cardWarn).Contains("pool"), "in two games at once", cards.cardMine);
        games.Pool.PoolLeave(); Frames(5); cards.Stay.CardSitsAgain(live, (int)live.Game.SeatOf(cards.CardMe)); Check(Till(8, () => (bool)cards.cardSat), "pool's left, and still not back at the cards", cards.cardWarn);
        Gone(pool); Gone(item); Check(Till(26, () => !AnyLeft()), "something's still on"); roster.syncUid = uid; stands = Stood; games.Cards.Hud.cardOwesOpen = false; h.Setting("RpCardOwed", null); Frames(3);
    }

    /// <summary>For dares alone the chips only keep score: nobody has to have them on them, neither whoever puts it up nor whoever sits down.</summary>
    private static void ScoreOnly() {
        var cards = games.Cards; hasGil = 12; h.Setting("RpCardHosted", false);
        try {
            foreach(var plays in new[] { 0, 1 }) {
                h.Setting("RpCardPlays", plays); var jack = Up("rp_cardtable", Stood + new Vector3(0, 0, 3), pose: 1); Frames(5); cards.CardOpen((string)jack.Key); Frames(5); var up = cards.cardLives[(string)jack.Key].Keep is not null; Check(up == (plays == 1), plays == 1 ? "for dares: twelve gil, and no table" : "for gil: a bank without any", cards.cardWarn);
                Gone(jack); Till(26, () => !AnyLeft()); Frames(3); var item = Up("rp_cardtable", Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; var seat = Seat(item, "poker"); stands = new(seat.X, Stood.Y, seat.Z); Frames(3); cards.CardOpen(key); Frames(3); Join(cards, key, "poker"); var sat = Till(plays == 1 ? 8 : 1, () => (bool)cards.cardSat); Check(sat == (plays == 1), plays == 1 ? "for dares: twelve gil, and no seat" : "for gil: sat down without any", cards.cardWarn);
                if(plays == 1) { cards.Hud.cardAsks = ""; Check((long)cards.cardLives[key].Game.Seats[(int)cards.cardLives[key].Game.SeatOf(cards.CardMe)].Gil > 900_000_000, "what you really have is told"); }
                Gone(item); Check(Till(26, () => !AnyLeft()), "something's still on"); stands = Stood; Frames(3);
            }
        } finally { hasGil = 60_000_000; h.Setting("RpCardPlays", 0); games.Cards.Hud.cardOwesOpen = false; h.Setting("RpCardOwed", null); }
    }

    /// <summary>A menu open over the flat board: a click on it is only for it, not for the square underneath too.</summary>
    private static void MenuOver() {
        var io = ImGui.GetIO(); var item = Up("rp_chess", Stood + new Vector3(0, 0, 3)); Frames(5); string key = item.Key; h.Setting("RpBoardFlat", true); if(Open.Of(h.Settings).RpGameViews is null) h.Setting("RpGameViews", new Dictionary<string, Vector3>()); var views = (Dictionary<string, Vector3>)((Open)Open.Of(h.Settings).RpGameViews).It!;
        void Click(Vector2 at, int button) { io.MousePos = at; io.MouseDown[button] = false; Frame(); Frame(); io.MouseDown[button] = true; Frame(); io.MouseDown[button] = false; Frame(); }
        for(var side = 0; side < 2; side++) {
            var seat = (Vector3)Open.Kind("BoardTables").BoardSeat(item, side, 0); stands = new(seat.X, Stood.Y, seat.Z); Frames(10); games.Boards.BoardJoin(key, side); Against(key); Till(6, () => (bool)games.Boards.boardSat && (bool)games.Boards.boardLives[key].Game.On); Frames(60);
            var g = games.Boards.boardLives[key].Game; if(!(bool)g.On || (int)g.Turn != (int)g.SeatOf((string)games.People.Me)) { games.Boards.BoardUp(); Frames(60); continue; }
            views["board"] = new(.6f, .5f, 1); Frames(3); Vector2? own = null; for(var y = 660; y > 100 && own == null; y -= 26) for(var x = 1080; x > 500 && own == null; x -= 26) { Click(new(x, y), 0); if((int)games.Boards.boardPicked >= 0) { own = new Vector2(x, y); Click(own.Value, 0); } }
            Check(own != null, "none of your pieces can be picked on the flat board"); if(own is not { } mine) break; int pressed = 0, through = 0;
            foreach(var by in new Vector2[] { new(40, 16), new(60, 18), new(80, 20) }) { games.Boards.BoardPicks(-1); views["board"] = new(.6f, .5f, 1); Frames(2); Click(mine - by, 1); Frames(2); Click(mine, 0); if(!views.TryGetValue("board", out var v) || v.X < 0) pressed++; if((int)games.Boards.boardPicked >= 0) through++; Click(new(20, 20), 0); Click(new(20, 20), 0); }
            Check(pressed > 0 && through == 0, "the menu's button and the piece under it, with one click", $"{pressed} pressed, {through} picked"); views["board"] = new(.6f, .5f, 1); Frames(2); Click(mine, 0); Check((int)games.Boards.boardPicked >= 0, "the menu's gone, and nothing can be picked"); break;
        }
        io.MousePos = new(-50, -50); views.Remove("board"); games.Boards.BoardUp(); Gone(item); Check(Till(12, () => !AnyLeft()), "something's still on"); stands = Stood; Frames(3);
    }
}
