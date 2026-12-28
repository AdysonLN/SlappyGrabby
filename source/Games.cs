using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// What there is to play: pool, cards, chess and checkers, the little race track, fireworks. Each is a class of its own (RpPool.cs, RpCards.cs, RpBoards.cs,
// RpRaces.cs, RpFireworks.cs). The props know none of them: they ask whoever has something like that.

/// <summary>What the props ask of what's played at one of them. What isn't its own: nothing.</summary>
internal abstract class TableGame {
    /// <summary>Played at things of that sort (PropRig.Kind).</summary>
    internal abstract bool Has(string kind);

    // ---- put up, moved
    /// <summary>(A button) more to it than putting one up: seen to already.</summary>
    internal virtual bool Chosen(string id, string type) => false;
    /// <summary>As many as you like of them, not one of each.</summary>
    internal virtual bool Several => false;
    /// <summary>How far ahead of you it's put.</summary>
    internal virtual float Ahead => 2.4f;
    /// <summary>...or a little beside that.</summary>
    internal virtual Vector3 Beside(Vector3 spot, Quaternion turn) => spot;
    /// <summary>Just put up.</summary>
    internal virtual void PutUp(RpItem item) { }
    /// <summary>What came later than that, for whoever knows of it. Older ones leave it out.</summary>
    internal virtual string SaysMore(RpItem item) => string.Empty;
    /// <summary>What's said then.</summary>
    internal virtual string PutUpSays(string type) => "Shift + drag moves it.";
    /// <summary>Stood there by the game itself. False: as anything is.</summary>
    internal virtual bool Stands(PropScene scene, RpItem item, Vector3 spot, float yaw, bool sliding) => false;
    /// <summary>How far over the floor it's put (a race track of yours: up on its stand).</summary>
    internal virtual float Over(RpItem item) => 0;
    /// <summary>Its colours, and the ways it can be.</summary>
    internal virtual (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? Words(string type) => null;

    // ---- as it is
    /// <summary>Something on it moves, or may: its bones are written again.</summary>
    internal virtual bool Stirs(RpItem item) => false;
    /// <summary>Somebody's at it: it stays where it is, as big as it is.</summary>
    internal virtual bool Played(RpItem item) => false;
    /// <summary>You're at it: not lit up, nothing on it to click.</summary>
    internal virtual bool MineIs(RpItem item) => false;
    /// <summary>Its bones. Null: as it's made.</summary>
    internal virtual Part[]? Parts(RpItem item) => null;

    /// <summary>What pairs are told of it besides, and what's heard of theirs.</summary>
    internal virtual string Says(RpItem item) => string.Empty;
    internal virtual void Hears(RpItem item, string said) { }
    /// <summary>(A pair's isn't told of any more) kept here for a while, for the game that's on at it.</summary>
    internal virtual bool Keeps(RpItem item) => false;
    /// <summary>One that's been kept, and is this pair's now. Null: none.</summary>
    internal virtual RpItem? KeptFor(RemotePlayer remote, in RpSaid said) => null;
    /// <summary>(Its button) as new again.</summary>
    internal virtual void Again(RpItem item) { }

    // ---- the mouse
    /// <summary>What a click on it does. Null: nothing, or there's something of its own over it to click.</summary>
    internal virtual (string Name, Action Does)? First(RpItem item, int free) => null;
    /// <summary>What's in its menu, whoever's it is.</summary>
    internal virtual void Menu(RpItem item, nint me) { }
    /// <summary>...and how yours is set.</summary>
    internal virtual void MenuOfYours(RpItem item, nint me) { }

    // ---- the hands
    /// <summary>That hand's the game's, if nothing's in it: on a cue, at the cards.</summary>
    internal virtual bool Holds(nint who, int side) => false;
    /// <summary>...and where it goes. False: how it's held isn't worked out yet.</summary>
    internal virtual bool Aim(nint who, int side, PropHands.RpArm arm) => true;
    /// <summary>How fast it comes up, a second.</summary>
    internal virtual float Comes => 2.2f;
    /// <summary>Whoever's at it, with nothing of the props' in hand.</summary>
    internal virtual void Owners(HashSet<nint> owners) { }
}

/// <summary>Whom the props ask: every game there is.</summary>
internal sealed class GameList {
    private TableGame[] all = [];
    internal void Are(params TableGame[] games) => all = games;

    internal TableGame? Of(string kind) { foreach(var game in all) if(game.Has(kind)) return game; return null; }
    internal TableGame? Of(RpItem item) => Of(item.P.Rig.Kind);
    /// <summary>Whose that hand is, with nothing of the props' in it.</summary>
    internal TableGame? Holding(nint who, int side) { foreach(var game in all) if(game.Holds(who, side)) return game; return null; }
    internal RpItem? KeptFor(RemotePlayer remote, in RpSaid said) { foreach(var game in all) if(game.KeptFor(remote, said) is { } item) return item; return null; }
    internal void Owners(HashSet<nint> owners) { foreach(var game in all) game.Owners(owners); }

    /// <summary>A hoop, a board, a pool table somebody else has put up: it stays theirs, whoever's at it.</summary>
    internal static bool NotYours(RpItem item) => item.From.Length > 0 && PropScene.Fixture(item.P.Rig.Kind);
    internal bool Played(RpItem item) => Of(item)?.Played(item) == true;
    /// <summary>...and one that's not to be moved now, by anybody.</summary>
    internal bool HeldFast(RpItem item) => PropScene.Fixture(item.P.Rig.Kind) && (item.Locked || Played(item));

    // ---- what they do in each frame besides, all of them (GameHub, GamesHold.cs)
    /// <summary>One's still on, whatever became of what it's played at.</summary>
    internal Func<bool> Any { get; set; } = static () => false;
    /// <summary>(The bone update) before the arms, after what's placed, once all are posed.</summary>
    internal Action Before { get; set; } = static () => { };
    internal Action<PropScene> After { get; set; } = static _ => { };
    internal Action<List<nint>> Posed { get; set; } = static _ => { };
    /// <summary>(The UI, every frame, whatever's out) a moment on.</summary>
    internal Action<float> Step { get; set; } = static _ => { };
    /// <summary>(The UI) what belonged to somebody who's gone: kept for the game that's on at it.</summary>
    internal Action KeepTheirs { get; set; } = static () => { };

    /// <summary>One of their windows is up, or the mouse is on something of theirs: what lies under it isn't clicked, and not dragged about.</summary>
    internal Func<bool> Over { get; set; } = static () => false;
}
