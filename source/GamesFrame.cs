using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using SlappyProps;

namespace GrabbySlappy;

// Where the games come in: what each step of the frame does for them, what the cameras, the walking, the arms and the bodies ask, what pairs are told. What each does with it is in
// their own files.
internal sealed partial class GameHub {
    /// <summary>All of them, to those who ask. (Once, as everything's there.)</summary>
    internal void Join() {
        var games = its.Props.Games;
        games.Are(Pool, Cards, Boards, Races, Fire);
        (games.Any, games.Before, games.After) = (() => GamesOn || Fire.RpSkyAny, Pool.PoolCues, Fire.RpFireStep);
        (games.Posed, games.Step, games.KeepTheirs, games.Over) = (Cards.CardPosedToo, GamesStep, Cards.CardCatchThem, () => GameWindowUp);
        its.Standing.Shot = Pool.PoolLeansOf;
        (its.Standing.Players, its.Standing.Plays, its.Standing.Squats) = (Players, Pool.poolActs.ContainsKey, Fire.FireSquats);
        its.Effects.Also(() => Fire.rpTrails, Fire.RpFireTrails);
        its.Effects.Also(() => Races.RaceBubbled, Races.RaceBubbles);
        unsafe {
            its.Camera.Games = (nint camera, ref Vector3 at) => { fixed(Vector3* to = &at) return Races.RaceCameraPoint(camera, to) || Pool.PoolCameraPoint(camera, to) || Cards.CardCameraPoint(camera, to); };
            its.Walker.Takes = (ref float left, ref float forward, ref float turn, bool more) => { fixed(float* l = &left, f = &forward, t = &turn) return Races.RaceWalks(l, f, t, more) || GameSeatHolds(l, f, t); };
        }
        its.Eye.Race = Races.RaceEyeSets;
        its.Server.Quick += Races.RaceQuick;
        its.Server.Moved += Cards.CardGoneOff;
    }
    private void Players(List<nint> all) { foreach(var who in Pool.poolActs.Keys) all.Add(who); foreach(var who in Fire.fireSquats.Keys) all.Add(who); }

    /// <summary>(Every game tick, before the game reads its keys)</summary>
    internal void Tick() { GameSeatKeys(); Races.RaceKeysTick(); }
    /// <summary>(First of all, in the bone update and the UI) whoever's been put somewhere else for the picture: where they stand.</summary>
    internal void Raise() => Pool.PoolRaises();
    /// <summary>(The bone update, before the hands) whoever's sat at a table.</summary>
    internal void Bodies() => Cards.CardBodies();
    /// <summary>(The bone update, before what nobody's posed isn't seen) nothing in the hands of whoever's in a kart, or in the way at a pool table.</summary>
    internal void HideHeld() { Pool.PoolHidesHeld(); Races.RaceHidesHeld(); }
    /// <summary>(The bone update, last of all) as small as a kart takes them; whoever's in the way at a pool table out of the picture.</summary>
    internal void Shrink() { Races.RaceShrinks(); Pool.PoolLowers(); }

    /// <summary>(The UI, every frame) all of it that's on the screen.</summary>
    internal void Draw() { Races.DrawRaces(); Cards.CardCameraHeld(); Cards.DrawCards(); Boards.DrawBoards(); Pool.PoolCameraHeld(); Pool.PoolHides(); Pool.DrawPool(); }
    /// <summary>(The UI, before the props) the game's bars.</summary>
    internal void Bars() => GameBarsStep();
    /// <summary>(The UI, before the windows)</summary>
    internal void Menus() => GameMenusStep();

    /// <summary>Where you're to walk, if nobody has you walk anywhere else: round a pool table to your next shot, to your seat.</summary>
    internal Vector3? Walks() {
        if((Pool.PoolWalks() ?? Cards.CardWalks() ?? Boards.BoardWalks()) is not { } to) return null;
        Pool.PoolSetsOff(to);
        return to;
    }
    /// <summary>Through your own eyes, at a card table: your head's out of the way.</summary>
    internal bool InHead() => Cards.CardInHead;
    /// <summary>How they look, sat at a table. Null: as they do else.</summary>
    internal SignExpression? FaceFor(nint who) => Cards.CardFaceFor(who);

    /// <summary>(Unloaded, turned off, logged out) everybody up, every camera back, the bars there again.</summary>
    internal void Off() {
        foreach(var end in new Action[] { Pool.PoolCameraBack, Races.RaceCameraBack, Pool.PoolRaises, Cards.CardsOff, GameBarsBack, Fire.RpFireClear }) try { end(); } catch(Exception ex) { Log.Warning(ex, "[games] one of them couldn't be let go of"); }
    }

    // ---- pairs
    /// <summary>What pairs are told of what's on: a word each, only while there's something.</summary>
    internal string Say() => Races.RaceSay() + Boards.BoardSay() + Cards.CardSay() + Pool.PoolSay();
    internal static void Hear(RemotePlayer remote, JsonElement d) { Races.RaceHeardFrom(remote, d); BoardTables.BoardHeardFrom(remote, d); CardTables.CardHeardFrom(remote, d); PoolTables.PoolHeardFrom(remote, d); }
}
