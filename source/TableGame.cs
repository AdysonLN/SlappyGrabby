using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// What there is to play: pool, cards, chess and checkers, the little race track, fireworks. Each is a class of its own (PoolTables.cs, CardTables.cs, BoardTables.cs,
// Races.cs, Fireworks.cs). The props know none of them: they ask whoever has something like that.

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

    /// <summary>(The props' window) its colours, to pick from.</summary>
    internal virtual void Hues(RpItem item) { }

    // ---- the hands
    /// <summary>That hand's the game's, if nothing's in it: on a cue, at the cards.</summary>
    internal virtual bool Holds(nint who, int side) => false;
    /// <summary>...and where it goes (null: nowhere now). False: how it's held isn't worked out yet.</summary>
    internal virtual bool Aim(nint who, int side, in RpArmView arm, out LaidHand? to) { to = null; return true; }
    /// <summary>How fast it comes up, a second.</summary>
    internal virtual float Comes => 2.2f;
    /// <summary>Whoever's at it, with nothing of the props' in hand.</summary>
    internal virtual void Owners(HashSet<nint> owners) { }
}
