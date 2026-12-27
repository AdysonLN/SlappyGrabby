using System;
using System.Numerics;
using static System.Numerics.Vector3;

namespace SlappyProps;

/// <summary>How a thing is turned: stood up, or from two ways of its own to two others.</summary>
internal static class PropTurns {
    internal static readonly Quaternion Upright = Quaternion.CreateFromAxisAngle(UnitX, -MathF.PI / 2);

    /// <summary>From one pair of ways to another: the first exactly there, the other as near as it goes.</summary>
    internal static Quaternion Onto(Vector3 way, Vector3 up, Vector3 toWay, Vector3 toUp) => Quaternion.Normalize(Axes(toWay, toUp) * Quaternion.Inverse(Axes(way, up)));

    /// <summary>Food that's shown or given to somebody, as the hand has it easily. Stood up straight, its elbow came up beside the shoulder and the forearm hung from that.</summary>
    internal static Quaternion FoodShown(string type, float side) => type switch {
        // (what lies open in the hand: its filling up)
        "rp_hotdog" or "rp_taco" => Onto(UnitZ, -UnitY, new(-.85f * side, .20f, .45f), UnitY),
        // (a fruit, a cone: straight)
        "rp_apple" or "rp_icecream" => Upright,
        // (the rest between thumb and fingers, its face to them)
        _ => Onto(UnitZ, -UnitY, new(-.80f * side, .55f, .25f), new(.1f * side, .2f, 1)),
    };

    private static Quaternion Axes(Vector3 z, Vector3 y) {
        z = Unit(z, UnitZ);
        y = Unit(y - z * Dot(y, z), MathF.Abs(z.Y) < .9f ? UnitY : UnitX);
        var x = Cross(y, z);
        return Quaternion.CreateFromRotationMatrix(new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
    }
    private static Vector3 Unit(Vector3 v, Vector3 fallback) => v.LengthSquared() < 1e-8f ? fallback : Normalize(v);
}
