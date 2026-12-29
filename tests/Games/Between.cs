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

    /// <summary>Who owes whom, written down from more than one table: nothing of it gets lost, nothing's there twice.</summary>
    private static class OwedCases {
        private static dynamic Owes => games.Owes;
        private static string All() => string.Join(" ", ((IEnumerable?)((h.Settings.GetType().GetField("RpCardOwed", Headless.Any)!.GetValue(h.Settings))) ?? Array.Empty<object>()).Cast<object>().Select(o => { var d = Open.Of(o); return $"{d.Table}:{((bool)d.Mine ? "-" : "+")}{d.Much}{((bool)d.Sent ? "s" : "")}"; }).OrderBy(s => s, StringComparer.Ordinal));
        private static object Debts(params (string From, string To, long Much, int Flags)[] debts) {
            var all = Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardDebts")!, true)!; foreach(var (from, to, much, flags) in debts) { var d = Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardDebt")!, true)!; Headless.Set(d, "From", from); Headless.Set(d, "To", to); Headless.Set(d, "Much", much); Headless.Set(d, "Sent", (flags & 1) != 0); Headless.Set(d, "Got", (flags & 2) != 0); ((IList)all).Add(d); } return all;
        }
        private static void Reads(string table, params (string From, string To, long Much, int Flags)[] debts) => ((object)((Open)Owes).It!).GetType().GetMethod("Reads", Headless.Any)!.Invoke(((Open)Owes).It, [table, Debts(debts), "me__", true]);
        private static void Is(string want, string what) => Check(All() == want, what, All());

        internal static void Run() {
            h.Setting("RpCardOwed", null);
            Reads("T1", ("me__", "mira", 100, 0)); Reads("T2", ("me__", "mira", 50, 0)); Is("T1:-100 T2:-50", "two tables: the second instead of the first"); Reads("T1", ("me__", "mira", 100, 0)); Reads("T2", ("me__", "mira", 70, 0)); Is("T1:-100 T2:-70", "one of them goes on"); var (mine, theirs) = ((long, long))((Open)Owes.Sums()).It!; Check((mine, theirs) == (170, 0), "all together", mine);
            Owes.Lost(30L, true, "mira"); Reads("T1", ("me__", "mira", 100, 0)); Is("T1:-100 T2:-70 board:-30", "chess, and a table's changed after it"); Owes.Lost(45L, false, "mira"); Is("T1:-100 T2:-70 board:+15", "won back at chess: from what's owed at the cards"); Owes.Lost(15L, true, "mira"); Is("T1:-100 T2:-70", "even at chess");
            // paid at one table; more lost at it since; that one's got; even
            Reads("T1", ("me__", "mira", 100, 1)); Is("T1:-100s T2:-70", "paid: the wrong one"); Reads("T1", ("me__", "mira", 100, 1), ("me__", "mira", 20, 0)); Is("T1:-100s T1:-20 T2:-70", "paid, and lost more since"); Reads("T1", ("me__", "mira", 100, 1), ("me__", "mira", 20, 0)); Is("T1:-100s T1:-20 T2:-70", "...said again");
            Reads("T1", ("me__", "mira", 100, 3), ("me__", "mira", 20, 0)); Is("T1:-20 T2:-70", "they've got it"); Reads("T1", ("me__", "mira", 100, 3), ("me__", "mira", 20, 3)); Is("T2:-70", "all of that table's settled"); Reads("T2"); Is("T2:-70", "a table that's been opened anew says nothing of it");
            var debts = Open.Of(Activator.CreateInstance(Headless.Dll.GetType("SlappyProps.CardDebts")!, true)!); debts.Owes("me__", "mira", 70L); debts.Owes("mira", "me__", 70L); ((object)((Open)Owes).It!).GetType().GetMethod("Reads", Headless.Any)!.Invoke(((Open)Owes).It, ["T2", ((Open)debts).It, "me__", true]); Is("", "won back at the same table, and still written down");
            debts.Owes("mira", "me__", 9L); ((object)((Open)Owes).It!).GetType().GetMethod("Reads", Headless.Any)!.Invoke(((Open)Owes).It, ["T2", ((Open)debts).It, "me__", true]); Is("T2:+9", "...and on from there");
            // from before it was said which table
            void Old(long much, double hours) { h.Setting("RpCardOwed", null); Owes.Lost(much, true, "mira"); var one = Open.Of(((IEnumerable)h.Settings.GetType().GetField("RpCardOwed", Headless.Any)!.GetValue(h.Settings)!).Cast<object>().Single()); one.Table = ""; one.When = DateTime.Now.AddHours(-hours); }
            Old(100, 50); Reads("T3", ("me__", "mira", 100, 0)); Is("T3:-100", "an old one, as much: twice"); Old(100, 50); Reads("T3", ("me__", "mira", 40, 0)); Is(":-100 T3:-40", "an old one, of another day: gone"); Old(100, 1); Reads("T3", ("me__", "mira", 140, 0)); Is("T3:-140", "one of this evening's, still going on: twice");
            // told somebody who wasn't there, and heard
            string me = games.People.Me, them = Open.Kind("CardLetters").Ident((string)Open.Of(remote).Ident); Check(me.Length == 4 && them.Length == 4, "who's who", me + them); h.Setting("RpCardOwed", null); remote.GetType(); Headless.Set(remote, "Owner", pal); Open.Of(remote).Games.CardTick = Environment.TickCount64;
            Reads2("T4", me, them, 60); Reads2("T5", me, them, 25); foreach(var o in ((IEnumerable)h.Settings.GetType().GetField("RpCardOwed", Headless.Any)!.GetValue(h.Settings)!).Cast<object>()) Headless.Set(o, "Apart", true);
            string said = Owes.Say(5.0); Check(said.Contains($"\"cw\":[\"{them}\",-85]") && said.Contains($"\"{them}\",-60,\"T4\"") && said.Contains($"\"{them}\",-25,\"T5\""), "told", said);
            // (as their plugin hears it, the same line the other way round; an older one says it as one)
            var line = System.Text.Json.JsonDocument.Parse("{" + said[1..].Replace(them, me).Replace("-", "") + "}").RootElement; h.Setting("RpCardOwed", null); Reads2("T4", me, them, 10); Hears(line); Is("T4:-60 T5:-25", "heard: which table's what"); Hears(line); Is("T4:-60 T5:-25", "heard again");
            var old = System.Text.Json.JsonDocument.Parse($"{{\"cw\":[\"{me}\",85]}}").RootElement; h.Setting("RpCardOwed", null); Owes.Lost(7L, true, them); Hears(old); Is(":-85 board:-7", "heard from an older plugin"); Check(((string)Owes.Say(6.0)).Contains($"\"ck\":[\"{them}\",85]"), "and answered", (string)Owes.Say(6.0));
            // they've heard: not said any more
            h.Setting("RpCardOwed", null); Reads2("T4", me, them, 60); Reads2("T5", me, them, 25); foreach(var o in ((IEnumerable)h.Settings.GetType().GetField("RpCardOwed", Headless.Any)!.GetValue(h.Settings)!).Cast<object>()) Headless.Set(o, "Apart", true); Hears(System.Text.Json.JsonDocument.Parse($"{{\"ck\":[\"{me}\",-85]}}").RootElement); Check(!((string)Owes.Say(7.0)).Contains("cw"), "they've heard, and it's said on", (string)Owes.Say(7.0));
            h.Setting("RpCardOwed", null); games.Cards.Hud.cardOwesOpen = false; Frames(2);
        }
        private static void Reads2(string table, string me, string them, long much) => ((object)((Open)Owes).It!).GetType().GetMethod("Reads", Headless.Any)!.Invoke(((Open)Owes).It, [table, Debts((me, them, much, 0)), me, true]);
        private static void Hears(System.Text.Json.JsonElement said) { Headless.Dll.GetType("GrabbySlappy.CardWire")!.GetMethod("CardHeardFrom", Headless.Any)!.Invoke(null, [remote, said]); ((object)((Open)Owes).It!).GetType().GetMethod("Hear", Headless.Any)!.Invoke(((Open)Owes).It, [remote, 5.0]); }
    }
}
