using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>A table's own axes, in the world: metres over its cloth.</summary>
internal readonly record struct CardFrame(Vector3 At, Quaternion Turn, float High) {
    public Vector3 World(Vector2 on, float up = 0) => At + Vector3.Transform(new Vector3(on.X, on.Y, High + up), Turn);
    public Vector3 World(Vector3 on) => World(new Vector2(on.X, on.Y), on.Z);
    public Vector3 Floor(Vector2 on, float up = 0) => At + Vector3.Transform(new Vector3(on.X, on.Y, up), Turn);
    public Vector3 Way(Vector2 on, float up = 0) => Vector3.Transform(new Vector3(on.X, on.Y, up), Turn);
    public Vector3 Own(Vector3 world) => Vector3.Transform(world - At, Quaternion.Inverse(Turn)) - new Vector3(0, 0, High);
}
