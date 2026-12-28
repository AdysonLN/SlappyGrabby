using System;
using Dalamud.Game.ClientState.Keys;
using SlappyProps;

using static GrabbySlappy.CardTables;

using static GrabbySlappy.BoardTables;

using static GrabbySlappy.PoolTables;

using static GrabbySlappy.Races;

namespace GrabbySlappy;

// What all the games at a table or in a kart have in common: they go on, and let go of you, whatever becomes of what they stood on; sat at one your feet stay where they are; and a click on
// one of their windows is never one on the table under it.
internal sealed partial class GameHub {
    /// <summary>Anything of a game left that has to be seen to its end: you're at one, somebody's still sat down as they were drawn at it.</summary>
    private bool GamesOn => Races.raceLives.Count + Boards.boardLives.Count + Cards.cardLives.Count + Pool.poolLives.Count + Races.raceActs.Count + Cards.cardSits.Count + Pool.poolActs.Count > 0 || cardTops.Length > 0 || Races.raceMine.Length + Boards.boardMine.Length + Cards.cardMine.Length + Pool.poolMine.Length > 0;
    /// <summary>(The UI, every frame - with nothing out any more too: that's when whoever was at it has to get up)</summary>
    private void GamesStep(float dt) {
        Fire.FireStoops();
        // (nothing of the sort about, nobody at one: nothing to do there. The cards always: what's owed is heard of, and a table you were at comes again)
        bool board = Boards.boardLives.Count + Boards.boardMine.Length > 0, pool = Pool.poolLives.Count + Pool.poolMine.Length + Pool.poolActs.Count > 0, race = Races.raceLives.Count + Races.raceMine.Length + Races.raceActs.Count > 0;
        foreach(var item in its.Props.All) { var kind = item.P.Rig.Kind; board |= kind == "board"; pool |= kind == "pool"; race |= kind == "race"; }
        if(board) Boards.BoardStep(dt);
        Cards.CardStep(dt);
        if(pool) Pool.PoolStep(dt);
        if(race) Races.RaceStep(dt);
    }

    /// <summary>One of their windows is up, or the mouse is on something of theirs: what lies under it isn't clicked, and not dragged about.</summary>
    private bool GameWindowUp => Cards.cardOver || Cards.cardHeldSlider != 0 || Cards.cardAsks.Length > 0 || Boards.boardAsks.Length > 0 || cardStayOver || Pool.poolOver || Races.raceOver;
    private bool cardStayOver => Cards.cardBackAsk.Length > 0;

    private bool GameSat => (Cards.cardSat && Cards.cardMine.Length > 0 || Boards.boardSat && Boards.boardMine.Length > 0) && config.Enabled; private double gameTugsSince = -1, gameTugSaid = -99;
    /// <summary>(The game's asked which way you walk) Sat at a table, or at pool: nowhere, till you get up.</summary>
    private unsafe bool GameSeatHolds(float* left, float* forward, float* turn) {
        var pool = !GameSat && Pool.PoolHolds && config.Enabled; if(!GameSat && !pool) { gameTugsSince = -1; return false; } var tugs = MathF.Abs(*left) + MathF.Abs(*forward) > .2f; (*left, *forward, *turn) = (0, 0, 0); var now = RpClock;
        if(!tugs) gameTugsSince = -1; else if(gameTugsSince < 0) gameTugsSince = now; else if(now - gameTugsSince > .5 && now - gameTugSaid > 6) { gameTugSaid = now; if(pool) Pool.poolTugged = now; else Cards.CardWarns("You're sat at the table. Get up first."); } return !pool || !Pool.PoolWalking;
    }
    /// <summary>(Every game tick) no jumping off a chair either.</summary>
    private void GameSeatKeys() { if(!GameSat && !Pool.PoolHolds || its.Pressed.Typing || its.Pressed.Capturing != 0 || !GameInFront()) return; if(GrabbySlappy.Services.Keys.IsVirtualKeyValid(VirtualKey.SPACE) && GrabbySlappy.Services.Keys[VirtualKey.SPACE]) GrabbySlappy.Services.Keys[VirtualKey.SPACE] = false; }
}
