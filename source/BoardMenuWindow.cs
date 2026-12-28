using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

using static GrabbySlappy.BoardTables;

namespace GrabbySlappy;

/// <summary>A board before it's played on: which game, by what rules, the clock, what for.</summary>
internal sealed class BoardMenuWindow(GameParts parts, BoardTables boards) : FitWindow(parts, "Board###GrabbySlappyBoard") {
    private static readonly int[] Clocks = { 0, 3, 5, 10, 15, 30 }, Plus = { 0, 2, 5, 10 };
    protected override void Body(float width) {
        if(!boards.boardLives.TryGetValue(boards.Games.Boards.Hud.boardAsks, out var live) || live.Keep is not { } keep || keep.Game.On || live.Off > BoardTables.BoardJoins * 3) { boards.Games.Boards.Hud.BoardAsksNoMore(); return; } var was = (config.RpBoardGame, config.RpBoardRules, config.RpBoardMinutes, config.RpBoardPlus, config.RpBoardStake, config.RpBoardMustTake);
        Look.PanelHeading("What's played", FontAwesomeIcon.Chess, width); config.RpBoardGame = Picks("game", new[] { "Chess", "Checkers" }, config.RpBoardGame == 1 ? 1 : 0, width);
        if(config.RpBoardGame == 1) { var now = config.RpBoardRules switch { 0 => 0, Checkers.Long => 1, _ => 2 }; var next = Picks("rules", new[] { "American", "Long kings", "Russian" }, now, width); if(next != now) config.RpBoardRules = next switch { 0 => 0, 1 => Checkers.Long, _ => Checkers.Long | Checkers.Back }; Note(next switch { 0 => "A king goes one square at a time, any way.", 1 => "A king goes as far as it likes.", _ => "Kings go as far as they like, men take backwards too." } + " " + (config.RpBoardMustTake ? "Whoever can take has to." : "Nobody has to take.")); var must = config.RpBoardMustTake; if(UiToggle("You have to take if you can", ref must)) config.RpBoardMustTake = must; }
        Look.PanelHeading("Clock", FontAwesomeIcon.Clock, width); config.RpBoardMinutes = Clocks[Picks("clock", new[] { "None", "3", "5", "10", "15", "30" }, Math.Max(0, Array.IndexOf(Clocks, config.RpBoardMinutes)), width)];
        if(config.RpBoardMinutes > 0) { var rest = Label("Every move adds", width); config.RpBoardPlus = Plus[Picks("plus", new[] { "0 s", "2 s", "5 s", "10 s" }, Math.Max(0, Array.IndexOf(Plus, config.RpBoardPlus)), rest)]; } else Note("Take your time.");
        Look.PanelHeading("Stakes", FontAwesomeIcon.Coins, width); config.RpBoardStake = Gil("stake", "Wager", config.RpBoardStake, 1000, CardRules.MostGil, 1000, width, "nothing"); if(config.RpBoardStake > 0) { Look.ExpressionNotice(width, "Played on trust", "The plugin only writes down who owes whom. It never moves any gil, you trade it yourselves."); if(Button("Just for fun", FontAwesomeIcon.Smile, width, Look.PanelAccent)) config.RpBoardStake = 0; } else Note("Just for fun. Won, lost and drawn are counted for as long as you two sit there.");
        if(was != (config.RpBoardGame, config.RpBoardRules, config.RpBoardMinutes, config.RpBoardPlus, config.RpBoardStake, config.RpBoardMustTake)) { boards.BoardSet(live); Save(); } ImGui.Spacing(); if(Button("Done", FontAwesomeIcon.Check, width, Look.Teal)) boards.Games.Boards.Hud.BoardAsksNoMore();
    }
}
