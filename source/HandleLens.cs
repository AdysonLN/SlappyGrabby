using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>A lens the picture's taken through: where it is, the way out of the picture to it, the picture's right and up, how much it
/// takes in (its height, radians), and the part of the screen it fills (pixels).</summary>
internal readonly record struct HandleLens(Vector3 Eye, Vector3 Way, Vector3 Right, Vector3 Up, float Fov, Vector2 At, Vector2 Size) {
    /// <summary>Where a point of the world is in the picture, also beyond its edge, and how many pixels a metre along each world axis moves it.</summary>
    public (Vector2 Screen, Vector3 Right, Vector3 Down) Seen(Vector3 world) {
        var delta = world - Eye;
        var depth = MathF.Max(.08f, -Vector3.Dot(delta, Way));
        var pixels = Size.Y / (2 * depth * MathF.Tan(.5f * Fov));
        var right = Right * pixels;
        var down = -Up * pixels;
        return (At + Size * .5f + new Vector2(Vector3.Dot(delta, right), Vector3.Dot(delta, down)), right, down);
    }
}
