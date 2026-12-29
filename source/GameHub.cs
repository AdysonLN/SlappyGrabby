using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Game.ClientState.Keys;
using SlappyProps;

using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

/// <summary>All the games, for one another and for the rest of the plugin: what each step of the frame does for them, what the cameras, the walking and the bodies ask, what pairs are told.</summary>
internal sealed class GameHub : IEveryGame, IPlayersStand {
    private readonly GameParts its;
    private readonly GameScreen screen;
    internal PoolTables Pool { get; }
    internal CardTables Cards { get; }
    internal BoardTables Boards { get; }
    internal Races Races { get; }
    internal Fireworks Fire { get; }
    internal TablePeople People { get; }
    internal Owed Owes { get; }

    internal GameHub(GameParts parts) {
        its = parts;
        screen = new(parts.Config, parts.Phone);
        Owes = new(parts.Config, parts.Save, parts.Pairs, People = new(parts.Pairs));
        (Pool, Cards, Boards, Races, Fire) = (new(parts, this), new(parts, this), new(parts, this), new(parts, this), new(parts, this));
    }

    private Settings config => its.Config;
    private void Save() => its.Save();
    private Phone phone => its.Phone;
    private Props props => its.Props;

    /// <summary>All of them, to those who ask. (Once, as everything's there.)</summary>
    internal void Join() {
        var games = its.Props.Games;
        games.Are(new PoolProps(its, this), new CardProps(its, this), new BoardProps(its, this), new RaceProps(its, this), new FireProps(its, this));
        games.Do(this);
        its.Standing.Also(this);
        its.Effects.Also(() => Fire.rpTrails, Fire.RpFireTrails);
        its.Effects.Also(() => Races.Podium.RaceBubbled, Races.Podium.RaceBubbles);
        unsafe {
            its.Camera.Also((nint camera, ref Vector3 at) => { fixed(Vector3* to = &at) return Races.Camera.RaceCameraPoint(camera, to) || Pool.Camera.PoolCameraPoint(camera, to) || Cards.Camera.CardCameraPoint(camera, to); });
            its.Walker.Also((ref float left, ref float forward, ref float turn, bool more) => { fixed(float* l = &left, f = &forward, t = &turn) return Races.Keys.RaceWalks(l, f, t, more) || GameSeatHolds(l, f, t); });
        }
        its.Eye.Also(Races.Camera.RaceEyeSets);
        its.Server.Quick += Races.RaceQuick;
        its.Server.Quick += Pool.Near.Hears;
        its.Server.Moved += People.WentOff;
    }
    bool IEveryGame.Any() => GamesOn || Fire.RpSkyAny;
    void IEveryGame.Before() => Pool.Bodies.PoolCues();
    void IEveryGame.After(PropScene scene) => Fire.RpFireStep(scene);
    void IEveryGame.Posed(List<nint> whose) => Cards.Bodies.CardPosedToo(whose);
    void IEveryGame.KeepTheirs() => Cards.Stay.CardCatchThem();
    LeanShot? IPlayersStand.ShotOf(nint who, LeanNow now, Quaternion rootTurn, Vector3 rootAt, float scale) => Pool.Bodies.PoolLeansOf(who, now, rootTurn, rootAt, scale);
    bool IPlayersStand.Plays(nint who) => Pool.Bodies.poolActs.ContainsKey(who);
    bool IPlayersStand.Squats(nint who) => Fire.FireSquats(who);
    void IPlayersStand.Players(List<nint> all) { foreach(var who in Pool.Bodies.poolActs.Keys) all.Add(who); foreach(var who in Fire.fireSquats.Keys) all.Add(who); }

    /// <summary>(Every game tick, before the game reads its keys)</summary>
    internal void Tick() { GameSeatKeys(); Races.Keys.RaceKeysTick(); }
    /// <summary>(First of all, in the bone update and the UI) whoever's been put somewhere else for the picture: where they stand.</summary>
    internal void Raise() => Pool.Hide.PoolRaises();
    /// <summary>(The bone update, before the hands) whoever's sat at a table.</summary>
    internal void Bodies() => Cards.Bodies.PoseSitters();
    /// <summary>(The bone update, before what nobody's posed isn't seen) nothing in the hands of whoever's in a kart, or in the way at a pool table.</summary>
    internal void HideHeld() { Pool.Hide.PoolHidesHeld(); Races.Riders.RaceHidesHeld(); }
    /// <summary>(The bone update, last of all) as small as a kart takes them; whoever's in the way at a pool table out of the picture.</summary>
    internal void Shrink() { Races.Riders.RaceShrinks(); Pool.Hide.PoolLowers(); }

    /// <summary>(The UI, every frame) all of it that's on the screen.</summary>
    internal void Draw() { Races.Hud.DrawRaces(); Cards.Camera.CardCameraHeld(); Cards.Hud.DrawCards(); Boards.Hud.DrawBoards(); Pool.Camera.PoolCameraHeld(); Pool.Hide.PoolHides(); Pool.Hud.DrawPool(); }
    private bool GameOnScreen => Races.raceMine.Length > 0 && Races.Camera.RaceSits || Pool.poolMine.Length > 0 && Pool.Camera.PoolCamHeld || Boards.boardMine.Length > 0 && Boards.boardSat || Cards.cardMine.Length > 0 && Cards.cardSat;
    /// <summary>(The UI, before the props) the game's bars.</summary>
    internal void Bars() => screen.Step(GameOnScreen);
    /// <summary>(The UI, before the windows)</summary>
    internal void Menus() => GameMenusStep();

    /// <summary>Where you're to walk, if nobody has you walk anywhere else: round a pool table to your next shot, to your seat.</summary>
    internal Vector3? Walks() {
        if((Pool.Walk.PoolWalks() ?? Cards.Walk.CardWalks() ?? Boards.BoardWalks()) is not { } to) return null;
        Pool.Walk.PoolSetsOff(to);
        return to;
    }
    /// <summary>You're in a kart, sat at a table or at pool: the game has you, or the camera.</summary>
    internal bool HasYou => GameOnScreen || GameSat || Pool.Walk.PoolHolds;
    /// <summary>Through your own eyes, at a card table: your head's out of the way.</summary>
    internal bool InHead() => Cards.Camera.CardInHead;
    /// <summary>How they look, sat at a table. Null: as they do else.</summary>
    internal SignExpression? FaceFor(nint who) => Cards.Bodies.CardFaceFor(who);

    /// <summary>(Unloaded, turned off, logged out) everybody up, every camera back, the bars there again.</summary>
    internal void Off() {
        foreach(var end in new Action[] { Pool.Camera.PoolCameraBack, Races.Camera.RaceCameraBack, Pool.Hide.PoolRaises, Cards.Bodies.CardsOff, screen.Back, Fire.RpFireClear }) try { end(); } catch(Exception ex) { Log.Warning(ex, "[games] one of them couldn't be let go of"); }
    }

    // ---- pairs
    /// <summary>What pairs are told of what's on: a word each, only while there's something.</summary>
    internal string Say() => Races.RaceSay() + Boards.BoardSay() + Cards.Wire.CardSay() + Pool.PoolSay();
    internal static void Hear(RemotePlayer remote, JsonElement d) { Races.RaceHeardFrom(remote, d); BoardTables.BoardHeardFrom(remote, d); CardWire.CardHeardFrom(remote, d); PoolTables.PoolHeardFrom(remote, d); }

    // ---- in common: they go on, and let go of you, whatever becomes of what they stood on; sat at one your feet stay where they are; and a click on
    // one of their windows is never one on the table under it

    /// <summary>Anything of a game left that has to be seen to its end: you're at one, somebody's still sat down as they were drawn at it.</summary>
    private bool GamesOn => Races.raceLives.Count + Boards.boardLives.Count + Cards.cardLives.Count + Pool.poolLives.Count + Races.Riders.raceActs.Count + Cards.Bodies.cardSits.Count + Pool.Bodies.poolActs.Count > 0 || TableTops.All.Count > 0 || Races.raceMine.Length + Boards.boardMine.Length + Cards.cardMine.Length + Pool.poolMine.Length > 0;
    /// <summary>(The UI, every frame - with nothing out any more too: that's when whoever was at it has to get up)</summary>
    void IEveryGame.Step(float dt) {
        Fire.FireStoops();
        // (nothing of the sort about, nobody at one: nothing to do there. The cards always: what's owed is heard of, and a table you were at comes again)
        bool board = Boards.boardLives.Count + Boards.boardMine.Length > 0, pool = Pool.poolLives.Count + Pool.poolMine.Length + Pool.Bodies.poolActs.Count > 0, race = Races.raceLives.Count + Races.raceMine.Length + Races.Riders.raceActs.Count > 0;
        foreach(var item in its.Props.All) { var kind = item.P.Rig.Kind; board |= kind == "board"; pool |= kind == "pool"; race |= kind == "race"; }
        if(board) Boards.BoardStep(dt);
        Cards.CardStep(dt);
        if(pool) Pool.PoolStep(dt);
        if(race) Races.RaceStep(dt);
    }

    /// <summary>One of their windows is up, or the mouse is on something of theirs: what lies under it isn't clicked, and not dragged about.</summary>
    bool IEveryGame.Over() => Cards.Buttons.cardOver || Cards.Buttons.cardHeldSlider != 0 || Cards.Hud.cardAsks.Length > 0 || Boards.Hud.boardAsks.Length > 0 || cardStayOver || Pool.Aim.poolOver || Races.Hud.raceOver;
    private bool cardStayOver => Cards.Stay.cardBackAsk.Length > 0;

    private bool GameSat => (Cards.cardSat && Cards.cardMine.Length > 0 || Boards.boardSat && Boards.boardMine.Length > 0) && config.Enabled; private double gameTugsSince = -1, gameTugSaid = -99;
    /// <summary>(The game's asked which way you walk) Sat at a table, or at pool: nowhere, till you get up.</summary>
    private unsafe bool GameSeatHolds(float* left, float* forward, float* turn) {
        var pool = !GameSat && Pool.Walk.PoolHolds && config.Enabled; if(!GameSat && !pool) { gameTugsSince = -1; return false; } var tugs = MathF.Abs(*left) + MathF.Abs(*forward) > .2f; (*left, *forward, *turn) = (0, 0, 0); var now = RpClock;
        if(!tugs) gameTugsSince = -1; else if(gameTugsSince < 0) gameTugsSince = now; else if(now - gameTugsSince > .5 && now - gameTugSaid > 6) { gameTugSaid = now; if(pool) Pool.Walk.PoolTugged(now); else Cards.CardWarns("You're sat at the table. Get up first."); } return !pool || !Pool.Walk.PoolWalking;
    }
    /// <summary>(Every game tick) no jumping off a chair either.</summary>
    private void GameSeatKeys() { if(!GameSat && !Pool.Walk.PoolHolds || its.Pressed.Typing || its.Pressed.Capturing != 0 || !GameInFront()) return; if(GrabbySlappy.Services.Keys.IsVirtualKeyValid(VirtualKey.SPACE) && GrabbySlappy.Services.Keys[VirtualKey.SPACE]) GrabbySlappy.Services.Keys[VirtualKey.SPACE] = false; }

    // ---- the windows: each there for as long as there's something to say in it

    private GamesWindow gamesWindow = null!;
    private CardMenuWindow cardMenu = null!; private BoardMenuWindow boardMenu = null!; private OwedWindow owedMenu = null!; private RaceMenuWindow raceMenu = null!; private FireMenuWindow fireMenu = null!;
    /// <summary>The window it's all started from.</summary>
    internal ZoomWindow Window => gamesWindow;
    internal void AddWindows(Dalamud.Interface.Windowing.WindowSystem windows) {
        foreach(var w in new FitWindow[] { gamesWindow = new GamesWindow(its, Pool), cardMenu = new CardMenuWindow(its, Cards, People), boardMenu = new BoardMenuWindow(its, Boards), owedMenu = new OwedWindow(its, Cards, People, Owes), raceMenu = new RaceMenuWindow(its, Races), fireMenu = new FireMenuWindow(its, Fire) }) windows.AddWindow(w);
    }
    /// <summary>(The UI, every frame, before the windows) there while they're needed, gone when not.</summary>
    private void GameMenusStep() {
        var on = config.Enabled && !phone.IsOut; cardMenu.Up(on && Cards.Hud.cardAsks.Length > 0, () => Cards.Hud.CardAsksNoMore()); boardMenu.Up(on && Boards.Hud.boardAsks.Length > 0, () => Boards.Hud.BoardAsksNoMore()); owedMenu.Up(on && Cards.Hud.cardOwesOpen && Owes.Any, () => Cards.Hud.CardOwesShut()); raceMenu.Up(on && raceMenu.Live() != null, static () => { }); fireMenu.Up(on && Fire.fireAsks != 0, () => Fire.FireAsksNoMore());
    }
    /// <summary>One of them's out, or there's a fight on.</summary>
    internal bool GamesAny { get { if(its.Fight.On) return true; foreach(var i in props.All) if(i.From.Length == 0 && !i.Going && !i.Test && GamesWindow.RpIsGame(i.P.Type)) return true; return false; } }
}
