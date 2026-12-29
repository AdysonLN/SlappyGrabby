using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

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

    // ---- what they do in each frame besides, all of them (GameHub.cs)
    private IEveryGame? every;
    internal void Do(IEveryGame done) => every = done;
    internal bool Any() => every?.Any() == true;
    internal void Before() => every?.Before();
    internal void After(PropScene scene) => every?.After(scene);
    internal void Posed(List<nint> whose) => every?.Posed(whose);
    internal void Step(float dt) => every?.Step(dt);
    internal void KeepTheirs() => every?.KeepTheirs();
    internal bool Over() => every?.Over() == true;
}

/// <summary>What's done for all the games at once.</summary>
internal interface IEveryGame {
    /// <summary>One's still on, whatever became of what it's played at.</summary>
    bool Any();
    /// <summary>(The bone update, before the arms)</summary>
    void Before();
    /// <summary>(The bone update, after what's placed)</summary>
    void After(PropScene scene);
    /// <summary>(The bone update, once all are posed)</summary>
    void Posed(List<nint> whose);
    /// <summary>(The UI, every frame, whatever's out)</summary>
    void Step(float dt);
    /// <summary>What belonged to somebody who's gone is kept for the game that's on at it.</summary>
    void KeepTheirs();
    /// <summary>One of their windows is up, or the mouse is on something of theirs: what lies under it isn't clicked, and not dragged about.</summary>
    bool Over();
}
