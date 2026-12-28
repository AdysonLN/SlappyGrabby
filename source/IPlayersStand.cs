using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>How whoever's at something of a game's stands for it: at a pool table, down at a fuse.</summary>
internal interface IPlayersStand {
    /// <summary>Whoever's at something of the sort: how they stand is read each frame.</summary>
    void Players(List<nint> all);
    /// <summary>Where they're to stand for what they're at, and how bent. Null: that's theirs, or their hands'.</summary>
    LeanShot? ShotOf(nint who, LeanNow now, Quaternion rootTurn, Vector3 rootAt, float scale);
    /// <summary>...at it: done with it, they go back to where the game has them.</summary>
    bool Plays(nint who);
    /// <summary>...or squatting down to something: posed though they've not stepped.</summary>
    bool Squats(nint who);
}
