using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// What the balls, the hoop, the darts and the board are like to throw and to throw at, how a ball gets to a hoop, a dart to a board, what that's worth.
// Measures as the models have them (builder/sport.py). No game in here.
internal static class BallShapes {
    internal const float Basketball = .1195f, Volleyball = .1055f, RimHigh = 3.05f, RimWide = .2285f, BullHigh = 1.73f, BoardFace = -.046f, BoardWide = .342f, BoardRings = 1.74f;
    internal static readonly float[] Heights = { 0, -.62f, -1.25f };                        // (a hoop: as high as it is, lower, for the small ones)
    internal static Vector3 Rim(int pose) => new(0, -.9285f, RimHigh + Heights[Math.Clamp(pose, 0, 2)]);
    private static readonly Dictionary<(string, int, int), Tumble.Shape> made = new();
    internal static Tumble.Shape? Of(string type, float size, int pose) {
        if(type is not ("basketball" or "volleyball" or "hoop" or "dart" or "dartboard")) return null;
        var key = (type, (int)(size * 100), type == "hoop" ? pose : 0);
        lock(made) {
            if(made.TryGetValue(key, out var had)) return had;
            return made[key] = type switch {
                "basketball" => Tumble.Ball(Basketball * size, .62f, .80f, .62f, "ball"),
                "volleyball" => Tumble.Ball(Volleyball * size, .27f, .74f, .55f, "ball"),
                "dart" => Tumble.Point(new Vector3(.013f, .013f, .080f) * size, new Vector3(0, 0, -.018f) * size, .0805f * size, .024f, "wood"),
                "dartboard" => Tumble.Stands(new[] { Tumble.Piece.Box(new Vector3(0, -.018f, BullHigh) * size, new Vector3(.30f, .018f, .30f) * size, .25f) }, 2.2f * size, "wood", null, new Vector3(0, BoardFace, BullHigh) * size, BoardWide * size),
                _ => Hoop(pose, size),
            };
        }
    }
    private static Tumble.Shape Hoop(int pose, float k) {
        var up = Heights[Math.Clamp(pose, 0, 2)]; Vector3 V(float x, float y, float z) => new Vector3(x, y, z) * k; Vector3 H(float x, float y, float z) => new Vector3(x, y, z + up) * k;
        return Tumble.Stands(new[] {
            Tumble.Piece.Box(H(0, -.534f, 3.28f), V(.56f, .016f, .38f), .66f), Tumble.Piece.Ring(H(0, -.9285f, RimHigh), (RimWide + .0085f) * k, .0095f * k),
            Tumble.Piece.Box(H(0, -.625f, RimHigh - .010f), V(.055f, .070f, .008f), .55f), Tumble.Piece.Pole(V(0, 0, .15f), H(0, 0, 3.42f), .046f * k),
            Tumble.Piece.Pole(H(0, 0, 3.42f), H(0, -.50f, 3.42f), .10f * k), Tumble.Piece.Pole(H(0, 0, 3.00f), H(0, -.50f, 3.00f), .10f * k), Tumble.Piece.Box(V(0, .12f, .105f), V(.39f, .43f, .105f), .4f),
        }, 3.95f * k, "metal", new Tumble.Mesh(H(0, -.9285f, RimHigh), RimWide * k, .41f * k));
    }

    // ---- how to throw

    /// <summary>In a high bow to there: how fast. Flatter only if it's too far for that.</summary>
    internal static Vector3 Lob(Vector3 from, Vector3 to, float steep = 52) {
        const float g = 9.81f, most = 12.5f; var d = to - from; var flat = new Vector2(d.X, d.Z); var x = MathF.Max(flat.Length(), .05f); var way = flat / x;
        // (so steep it comes down on it, not under it)
        var least = MathF.Atan(MathF.Max(.9f + 2 * d.Y / x, .3f)) * 57.2958f; steep = Math.Clamp(MathF.Max(steep, least), 25, 82);
        for(var a = steep; ; a -= 2) {
            var t = MathF.Tan(a / 57.2958f); var over = x * t - d.Y;
            var c = MathF.Cos(a / 57.2958f); var v = over > .01f ? MathF.Sqrt(g * x * x / (2 * c * c * over)) : 99;
            if(v <= most || a < 40) { v = MathF.Min(v, most); return new Vector3(way.X * c, MathF.Sin(a / 57.2958f), way.Y * c) * v; }
        }
    }
    /// <summary>A little off, as anyone is: the further, the more. steady: 1 as ever, 0 hardly able to stand.</summary>
    internal static Vector3 Missed(Vector3 way, float far, float each, float steady, Random by) {
        float G() { var a = 1 - by.NextSingle(); return MathF.Sqrt(-2 * MathF.Log(a)) * MathF.Cos(MathF.Tau * by.NextSingle()); }
        var s = each * MathF.Max(far, 1) * (1 + 3.2f * (1 - Math.Clamp(steady, 0, 1))); var side = Vector3.Cross(Vector3.UnitY, way); side = side.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(side);
        return side * (G() * s) + Vector3.Normalize(Vector3.Cross(way, side)) * (G() * s);
    }

    /// <summary>A dart to there: quick and nearly straight.</summary>
    internal static Vector3 Dart(Vector3 from, Vector3 to) {
        var d = to - from; var far = d.Length(); var t = far / Math.Clamp(8.5f + far * .6f, 8.5f, 14.5f);
        return d / t + Vector3.UnitY * (9.81f * t / 2);
    }

    // ---- what it's worth

    private static readonly int[] Order = { 20, 1, 18, 4, 13, 6, 10, 15, 2, 17, 3, 19, 7, 16, 8, 11, 14, 9, 12, 5 };
    /// <summary>A dart in the board, so far to the right of the bull and above it (seen from in front; metres, the board as big as it's made).</summary>
    internal static (int Points, string Says) Worth(float x, float y) {
        // (its rings are as many times a real one's: what's below is a real one's)
        var r = MathF.Sqrt(x * x + y * y) / BoardRings;
        if(r < .00635f) return (50, "Bullseye"); if(r < .0159f) return (25, "Outer bull"); if(r > .1700f) return (0, r * BoardRings > BoardWide ? "Missed" : "No score");
        var a = MathF.Atan2(x, y) / MathF.Tau * 20 + 20.5f; var n = Order[(int)MathF.Floor(a) % 20];
        return r is > .0990f and < .1070f ? (3 * n, $"Triple {n}") : r > .1620f ? (2 * n, $"Double {n}") : (n, n.ToString());
    }
    /// <summary>Where a dart's point is on a board that stands so (right, up). Null: not in it.</summary>
    internal static Vector2? OnBoard(Vector3 dartMiddle, Quaternion dartTurn, float tip, Vector3 board, Quaternion boardTurn, float size) {
        var p = Vector3.Transform(dartMiddle + Vector3.Transform(Vector3.UnitZ * tip, dartTurn) - board, Quaternion.Conjugate(boardTurn)) / size - new Vector3(0, BoardFace, BullHigh);
        return MathF.Abs(p.Y) < .03f && new Vector2(p.X, p.Z).Length() < BoardWide ? new Vector2(p.X, p.Z) : null;
    }
    /// <summary>Whether a ball that goes from there to there has gone down through a hoop's ring.</summary>
    internal static bool In(Vector3 was, Vector3 at, Vector3 hoop, Quaternion turn, int pose, float size) {
        var back = Quaternion.Conjugate(turn); var rim = Rim(pose) * size; Vector3 a = Vector3.Transform(was - hoop, back) - rim, b = Vector3.Transform(at - hoop, back) - rim;
        if(a.Z <= 0 || b.Z > 0) return false;
        var on = Vector3.Lerp(a, b, a.Z / (a.Z - b.Z)); return new Vector2(on.X, on.Y).Length() < RimWide * size;
    }
}
