using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.CardModel;
using static GrabbySlappy.CardTables;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>What the props ask of a chess or checkers board.</summary>
internal sealed class BoardProps(GameParts its, GameHub Games) : TableGame {
    private Settings config => its.Config;

    internal override bool Has(string kind) => kind == "board";
    /// <summary>Yours stands there already: it's only what's played on it.</summary>
    internal override bool Chosen(string id, string type) {
        var game = id == RpCheckers ? 1 : 0;
        if(config.RpBoardGame == game) return false;
        foreach(var stands in its.Props.All) {
            if(stands.From.Length > 0 || stands.Going || stands.P.Type != type || !stands.P.Placed) continue;
            if(Games.Boards.BoardPlayed(stands)) { its.Doings.Say("There's a game on at yours."); return true; }
            config.RpBoardGame = game;
            its.Save();
            if(Games.Boards.boardLives.TryGetValue(Game.PoolKey(stands), out var live)) Games.Boards.BoardSet(live);
            its.Doings.Say(game == 1 ? "Your board's set up for checkers." : "Your board's set up for chess.");
            return true;
        }
        config.RpBoardGame = game;
        its.Save();
        return false;
    }
    internal override string PutUpSays(string type) => "Shift + drag moves it. Click what's over it to sit down.";
    internal override float Ahead => base.Ahead + .8f * (TableSizing.Fair(config.RpBoardSize) - 1);
    internal override void PutUp(RpItem item) => item.P.Size = TableSizing.Fair(config.RpBoardSize);
    internal override void MenuOfYours(RpItem item, nint me) => TableSizing.Menu(its, item, "Board", ref config.RpBoardSize);
    internal override (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => (BoardTables.RpBoardGamePoses, BoardTables.RpBoardGameTips, BoardTables.RpBoardGameDyes, BoardTables.RpBoardGameSets);
    internal override bool Stirs(RpItem item) => Games.Boards.BoardStirs(item);
    internal override bool Played(RpItem item) => Games.Boards.BoardPlayed(item);
    internal override bool MineIs(RpItem item) => Games.Boards.BoardMineIs(item);
    internal override Part[]? Parts(RpItem item) => Games.Boards.BoardParts(item);
    internal override void Menu(RpItem item, nint me) => Games.Boards.Hud.BoardMenu(item);
}
