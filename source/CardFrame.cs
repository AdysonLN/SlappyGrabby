using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>A table's own axes, in the world: metres over its cloth, as they are at a table of the usual size. Whoever's at a bigger one is that much smaller by them (CardTable.Body.Times).</summary>
internal readonly record struct CardFrame(Vector3 At, Quaternion Turn, float High, float Size = 1) {
    public Vector3 World(Vector2 on, float up = 0) => At + Vector3.Transform(new Vector3(on.X, on.Y, High + up) * Size, Turn);
    public Vector3 World(Vector3 on) => World(new Vector2(on.X, on.Y), on.Z);
    public Vector3 Floor(Vector2 on, float up = 0) => At + Vector3.Transform(new Vector3(on.X, on.Y, up) * Size, Turn);
    /// <summary>How high its cloth is, in the world.</summary>
    public float Top => At.Y + High * Size;
    /// <summary>(Which way that is, not how far)</summary>
    public Vector3 Way(Vector2 on, float up = 0) => Vector3.Transform(new Vector3(on.X, on.Y, up), Turn);
    public Vector3 Own(Vector3 world) => Vector3.Transform(world - At, Quaternion.Inverse(Turn)) / Size - new Vector3(0, 0, High);
}
