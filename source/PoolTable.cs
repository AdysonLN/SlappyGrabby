using System;

namespace SlappyProps;

// A pool table's measures, at size 1: a seven-foot one, as they stand in bars. Its own axes: x along it, y across, its middle at 0. Made bigger or
// smaller, all of it is - the balls too - so a game on it goes the same whatever its size.
internal static class PoolTable {
    internal const double Length = 1.98, Width = .99;            // (from cushion to cushion)
    internal const double Ball = .028575, Side = .19;            // (half a ball; from a cushion to the outside)
    internal const double Bed = .760, Rail = .0425, Thick = .090; // (the cloth over the floor; the wood over the cloth; the cloth over what only the top stands on)
    internal const double Corner = .126, Middle = .134;          // (how wide the pockets are)
    internal const double Off = .963 * Ball;                     // (a ball's middle off a cushion as it touches: the nose is higher than that)
    internal const int Balls = 16;                               // (0: the white one, 8: the black one)

    /// <summary>A cushion's edge: from, to, which way it looks.</summary>
    internal readonly record struct Edge(double X0, double Y0, double X1, double Y1, double Nx, double Ny, double Long);
    internal static readonly Edge[] Edges = MakeEdges();
    internal static readonly (double X, double Y)[] Tips = MakeTips();
    internal static readonly (double X, double Y, double R)[] Holes = MakeHoles();

    private const double A = Corner / 1.4142135623730951;
    // (a corner's cut 142 degrees, a middle one's 104: how that goes on from the cushion)
    private const double CornerAlong = .788010753606722, CornerOut = .615661475325658, MiddleAlong = .241921895599668, MiddleOut = .970295726275996;

    private static Edge Line(double x0, double y0, double x1, double y1) {
        double x = x1 - x0, y = y1 - y0, l = Math.Sqrt(x * x + y * y), nx = -y / l, ny = x / l;
        // (toward the middle of the table)
        if(nx * (0 - (x0 + x1) / 2) + ny * (0 - (y0 + y1) / 2) < 0) (nx, ny) = (-nx, -ny);
        return new(x0, y0, x1, y1, nx, ny, l);
    }
    private static Edge[] MakeEdges() {
        const double L = Length / 2, W = Width / 2, S = Middle / 2, D = .050;
        var e = new Edge[18]; var n = 0;
        for(var y = -1; y <= 1; y += 2) for(var x = -1; x <= 1; x += 2) {
            e[n++] = Line(x * S, y * W, x * (L - A), y * W);
            double c = D / CornerOut, m = D / MiddleOut;
            e[n++] = Line(x * (L - A), y * W, x * (L - A + CornerAlong * c), y * (W + D));
            e[n++] = Line(x * S, y * W, x * (S - MiddleAlong * m), y * (W + D));
            e[n++] = Line(x * L, y * (W - A), x * (L + D), y * (W - A + CornerAlong * c));
        }
        for(var x = -1; x <= 1; x += 2) e[n++] = Line(x * L, -(W - A), x * L, W - A);
        // (the cuts look into their pocket: the other way round where the middle of the table's behind them)
        for(var i = 0; i < 16; i++) if(i % 4 != 0) {
            var c = e[i]; var hole = i % 4 == 2 ? (X: 0d, Y: Math.Sign(c.Y0) * W) : (X: Math.Sign(c.X0) * L, Y: Math.Sign(c.Y0) * W);
            if(c.Nx * (hole.X - (c.X0 + c.X1) / 2) + c.Ny * (hole.Y - (c.Y0 + c.Y1) / 2) < 0) e[i] = c with { Nx = -c.Nx, Ny = -c.Ny };
        }
        return e;
    }
    private static (double, double)[] MakeTips() {
        const double L = Length / 2, W = Width / 2, S = Middle / 2; var t = new (double, double)[12]; var n = 0;
        for(var y = -1; y <= 1; y += 2) for(var x = -1; x <= 1; x += 2) { t[n++] = (x * S, y * W); t[n++] = (x * (L - A), y * W); t[n++] = (x * L, y * (W - A)); }
        return t;
    }
    private static (double, double, double)[] MakeHoles() {
        const double L = Length / 2 + .0255, W = Width / 2 + .0255;
        return new[] { (-L, -W, .062), (0d, -(Width / 2 + .062), .058), (L, -W, .062), (L, W, .062), (0d, Width / 2 + .062, .058), (-L, W, .062) };
    }

    // ---- the same number on every machine: only + - x / and roots

    /// <summary>A way round, of so many parts to a full turn: its sine and cosine.</summary>
    internal const int Turns = 1 << 22;
    internal static (double X, double Y) Way(int part) {
        var a = (part & Turns - 1) * (6.283185307179586 / Turns); var x = a > 3.141592653589793 ? a - 6.283185307179586 : a;
        // (halved three times, a short row, doubled back)
        x /= 8; var q = x * x; var s = x * (1 - q / 6 * (1 - q / 20 * (1 - q / 42))); var c = 1 - q / 2 * (1 - q / 12 * (1 - q / 30 * (1 - q / 56)));
        for(var i = 0; i < 3; i++) (s, c) = (2 * s * c, c * c - s * s);
        return (c, s);
    }
    internal static int Part(double x, double y) => (int)Math.Round(Math.Atan2(y, x) / 6.283185307179586 * Turns) & Turns - 1;   // (only ever asked for by the one who aims)

    /// <summary>Where the white one goes to start with, where the first of the others does.</summary>
    internal const double Head = -Length / 4, Foot = Length / 4;

    /// <summary>All of them on their spots: the black one in the middle, one of each kind in the far corners, the rest as it comes - the same for the same number.</summary>
    internal static void Rack(PoolBall[] b, uint seed) {
        uint Next() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return seed; }
        if(seed == 0) seed = 1; for(var i = 0; i < 4; i++) Next();
        var order = new int[15]; for(var i = 0; i < 15; i++) order[i] = i + 1;
        for(var i = 14; i > 0; i--) { var k = (int)(Next() % (uint)(i + 1)); (order[i], order[k]) = (order[k], order[i]); }
        void Set(int at, Predicate<int> what) { if(what(order[at])) return; for(var i = 0; i < 15; i++) if(i != 4 && i != at && !(at == 14 && i == 10) && what(order[i])) { (order[i], order[at]) = (order[at], order[i]); return; } }
        for(var i = 0; i < 15; i++) if(order[i] == 8) (order[i], order[4]) = (order[4], order[i]);
        Set(10, k => k < 8); Set(14, k => k > 8);
        b[0] = new PoolBall { X = Head, Y = 0, On = true };
        var n = 0;
        for(var row = 0; row < 5; row++) for(var i = 0; i <= row; i++) {
            // (never quite touching: how each one's knocked on by the last is as it comes, too)
            double gx = (Next() % 1000) * 1.2e-7, gy = ((int)(Next() % 1000) - 500) * 1.2e-7;
            b[order[n++]] = new PoolBall { X = Snap(Foot + row * (Ball * 1.7320508 + .00012) + gx), Y = Snap((i - row / 2.0) * (Ball * 2 + .00012) + gy), On = true };
        }
    }

    /// <summary>To the nearest fiftieth of a millimetre: as finely as it's told.</summary>
    internal const double Grid = .00002;
    internal static double Snap(double v) => Math.Floor(v / Grid + .5) * Grid;
}

/// <summary>A ball: where, how fast, how it spins (z up). On: on the table.</summary>
internal struct PoolBall { public double X, Y, Vx, Vy, Wx, Wy, Wz; public bool On, Moves; }

/// <summary>What the white one's hit with. Way: PoolTable.Turns parts to a turn; Speed: mm/s; Aside, Up: off its middle, sixtieths of half a ball.</summary>
internal readonly record struct PoolShot(int Way, int Speed, int Aside, int Up) {
    internal const int Most = 8200, Least = 250, Spin = 30;     // (a hard break; a nudge; half way out: further, the tip slips off)
    internal PoolShot Fair => new(Way & PoolTable.Turns - 1, Math.Clamp(Speed, Least, Most), Math.Clamp(Aside, -Spin, Spin), Math.Clamp(Up, -Spin, Spin));
}
