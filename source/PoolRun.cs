using System;
using System.Collections.Generic;

namespace SlappyProps;

// One shot, from the hit till they all lie still: worked out once, in one go, off to the side - then only played back. It's the same to the last bit
// wherever it's worked out (whole steps, only + - x / and roots), so all that's told is the shot. Balls slide, then roll; spin takes hold of the cloth and
// of the cushions; what's knocked on goes on as it should.
internal sealed class PoolRun {
    /// <summary>A ball at a moment: gone on from smoothly till its next one.</summary>
    internal readonly record struct Knot(float T, float X, float Y, float Vx, float Vy, float Wx, float Wy, float Wz);
    internal enum Sort : byte { Cue, Balls, Cushion, Pocket }
    /// <summary>Something to hear: when, what, how hard (m/s), where; which ball, what of it (the pocket, the other ball).</summary>
    internal readonly record struct Knock(float T, Sort What, float Hard, float X, float Y, int Ball, int Of);

    private readonly List<Knot>[] Path = new List<Knot>[PoolTable.Balls];
    internal List<Knock> Knocks { get; } = new();
    internal PoolBall[] Ends { get; } = new PoolBall[PoolTable.Balls];
    internal List<(int Ball, int Hole)> In { get; } = new();
    internal int First { get; private set; } = -1;                                     // (the first one the white one touches)
    private bool Rails;                                         // (a cushion after that)
    internal float Lasts { get; private set; }
    private int Steps;

    private const double G = 9.81, Slides = .20, Rolls = .0110, Twists = 10, Bounce = .960, Rub = .050, Bite = .15, R = PoolTable.Ball, D2 = 4 * R * R;
    private const double Dt = 1.0 / 1000, Marks = .040, Longest = 24;

    internal static PoolRun Of(PoolBall[] from, PoolShot shot) { var run = new PoolRun(); run.Go(from, shot.Fair); return run; }

    private readonly PoolBall[] b = new PoolBall[PoolTable.Balls];
    private readonly double[] marked = new double[PoolTable.Balls];
    private double now;

    private void Mark(int i) { ref var q = ref b[i]; (Path[i] ??= new(64)).Add(new((float)now, (float)q.X, (float)q.Y, (float)q.Vx, (float)q.Vy, (float)q.Wx, (float)q.Wy, (float)q.Wz)); marked[i] = now; }
    private void Knocked(Sort what, double hard, int ball, int of) { if(Knocks.Count < 400 && hard > .02) Knocks.Add(new((float)now, what, (float)hard, (float)b[ball].X, (float)b[ball].Y, ball, of)); }
    private void Wakes(int i) { if(b[i].Moves) return; b[i].Moves = true; Mark(i); }

    private void Go(PoolBall[] from, PoolShot shot) {
        for(var i = 0; i < b.Length; i++) b[i] = new PoolBall { X = from[i].X, Y = from[i].Y, On = from[i].On };
        if(b[0].On) {
            var (dx, dy) = PoolTable.Way(shot.Way); double v = shot.Speed / 1000.0, w = 2.5 * v / R, up = shot.Up / 60.0, aside = shot.Aside / 60.0;
            (b[0].Vx, b[0].Vy, b[0].Wx, b[0].Wy, b[0].Wz) = (dx * v, dy * v, -w * up * dy, w * up * dx, w * aside);
            b[0].Moves = true; Knocked(Sort.Cue, v, 0, 0); Mark(0);
        }
        while(now < Longest) {
            var any = false;
            for(var i = 0; i < b.Length; i++) if(b[i].On && b[i].Moves) { Cloth(i, Dt); any |= b[i].Moves; }
            if(!any) break;
            Along(Dt); Steps++;
            for(var i = 0; i < b.Length; i++) if(b[i].On && b[i].Moves && now - marked[i] >= Marks) Mark(i);
        }
        for(var i = 0; i < b.Length; i++) {
            if(b[i].On && b[i].Moves) { (b[i].Vx, b[i].Vy, b[i].Moves) = (0, 0, false); Mark(i); }
            Ends[i] = new PoolBall { X = PoolTable.Snap(b[i].X), Y = PoolTable.Snap(b[i].Y), On = b[i].On };
        }
        Lasts = (float)now;
    }

    /// <summary>The cloth's part in it: what slides is braked till it rolls, what rolls slows down.</summary>
    private void Cloth(int i, double dt) {
        ref var q = ref b[i];
        q.Wz = q.Wz > 0 ? Math.Max(0, q.Wz - Twists * dt) : Math.Min(0, q.Wz + Twists * dt);
        double ux = q.Vx - R * q.Wy, uy = q.Vy + R * q.Wx, u = Math.Sqrt(ux * ux + uy * uy);
        if(u > 1e-6) {
            var t = Math.Min(dt, u / (3.5 * Slides * G)); double a = Slides * G * t / u, w = 2.5 * a / R;
            q.Vx -= a * ux; q.Vy -= a * uy; q.Wx -= w * uy; q.Wy += w * ux; dt -= t;
        }
        if(dt <= 0) return;
        var v = Math.Sqrt(q.Vx * q.Vx + q.Vy * q.Vy); var less = Rolls * G * dt;
        if(v <= less) { (q.Vx, q.Vy, q.Wx, q.Wy, q.Wz, q.Moves) = (0, 0, 0, 0, 0, false); Mark(i); return; }
        q.Vx *= 1 - less / v; q.Vy *= 1 - less / v; (q.Wx, q.Wy) = (-q.Vy / R, q.Vx / R);
    }

    /// <summary>All of them on by that much - to the first thing that's touched, and on from there.</summary>
    private void Along(double left) {
        for(var again = 0; again < 200; again++) {
            var t = left; int hit = -1, other = -1; var kind = 0;
            for(var i = 0; i < b.Length; i++) {
                if(!b[i].On) continue;
                for(var k = i + 1; k < b.Length; k++) {
                    if(!b[k].On || !b[i].Moves && !b[k].Moves) continue;
                    double x = b[k].X - b[i].X, y = b[k].Y - b[i].Y, vx = b[k].Vx - b[i].Vx, vy = b[k].Vy - b[i].Vy, c = x * x + y * y - D2, m = x * vx + y * vy;
                    if(m >= 0) continue;
                    if(c <= 0) { (t, hit, other, kind) = (0, i, k, 1); continue; }
                    var a = vx * vx + vy * vy; var d = m * m - a * c; if(d < 0) continue;
                    var at = c / (-m + Math.Sqrt(d)); if(at < t) (t, hit, other, kind) = (at, i, k, 1);
                }
                if(!b[i].Moves || Math.Abs(b[i].X) < PoolTable.Length / 2 - .045 && Math.Abs(b[i].Y) < PoolTable.Width / 2 - .045) continue;
                for(var e = 0; e < PoolTable.Edges.Length; e++) {
                    ref readonly var q = ref PoolTable.Edges[e]; var vn = b[i].Vx * q.Nx + b[i].Vy * q.Ny; if(vn >= 0) continue;
                    var off = (b[i].X - q.X0) * q.Nx + (b[i].Y - q.Y0) * q.Ny; if(off < 0) continue;
                    var at = Math.Max(0, (PoolTable.Off - off) / vn); if(at >= t) continue;
                    var on = ((b[i].X + b[i].Vx * at - q.X0) * (q.X1 - q.X0) + (b[i].Y + b[i].Vy * at - q.Y0) * (q.Y1 - q.Y0)) / q.Long;
                    if(on >= 0 && on <= q.Long) (t, hit, other, kind) = (at, i, e, 2);
                }
                for(var e = 0; e < PoolTable.Tips.Length; e++) {
                    double x = PoolTable.Tips[e].X - b[i].X, y = PoolTable.Tips[e].Y - b[i].Y, m = -(x * b[i].Vx + y * b[i].Vy), c = x * x + y * y - PoolTable.Off * PoolTable.Off;
                    if(m >= 0) continue;
                    var a = b[i].Vx * b[i].Vx + b[i].Vy * b[i].Vy; var d = m * m - a * c; if(d < 0) continue;
                    var at = c <= 0 ? 0 : c / (-m + Math.Sqrt(d)); if(at < t) (t, hit, other, kind) = (at, i, e, 3);
                }
            }
            for(var i = 0; i < b.Length; i++) if(b[i].On && b[i].Moves) { b[i].X += b[i].Vx * t; b[i].Y += b[i].Vy * t; }
            now += t; left -= t;
            for(var i = 0; i < b.Length; i++) if(b[i].On && b[i].Moves && Falls(i) is >= 0 and var hole) {
                Knocked(Sort.Pocket, Math.Sqrt(b[i].Vx * b[i].Vx + b[i].Vy * b[i].Vy) + .3, i, hole); Mark(i); b[i].On = b[i].Moves = false; In.Add((i, hole));
                if(hit == i || kind == 1 && other == i) hit = -1;
            }
            if(hit < 0) { if(left <= 0 || kind == 0) return; continue; }
            if(kind == 1) { if(Bunch(hit, other) > 2) Pushes(hit, other); else Knocks1(hit, other); }
            else if(kind == 2) Cushion(hit, PoolTable.Edges[other].Nx, PoolTable.Edges[other].Ny);
            else { double x = b[hit].X - PoolTable.Tips[other].X, y = b[hit].Y - PoolTable.Tips[other].Y, l = Math.Sqrt(x * x + y * y) + 1e-12; Cushion(hit, x / l, y / l); }
        }
        now += left;
    }

    private int Falls(int i) {
        if(Math.Abs(b[i].X) < PoolTable.Length / 2 - .06 && Math.Abs(b[i].Y) < PoolTable.Width / 2 - .001) return -1;
        for(var h = 0; h < 6; h++) { var (hx, hy, r) = PoolTable.Holes[h]; double x = b[i].X - hx, y = b[i].Y - hy; if(x * x + y * y < (r - .004) * (r - .004)) return h; }
        // (never out of it any other way)
        return Math.Abs(b[i].X) > PoolTable.Length / 2 + .03 || Math.Abs(b[i].Y) > PoolTable.Width / 2 + .03 ? Nearest(i) : -1;
    }
    private int Nearest(int i) { var best = 0; var least = double.MaxValue; for(var h = 0; h < 6; h++) { double x = b[i].X - PoolTable.Holes[h].X, y = b[i].Y - PoolTable.Holes[h].Y; if(x * x + y * y < least) (least, best) = (x * x + y * y, h); } return best; }

    /// <summary>One ball against another.</summary>
    private void Knocks1(int i, int k) {
        Wakes(i); Wakes(k); Mark(i); Mark(k);
        ref var p = ref b[i]; ref var q = ref b[k];
        double nx = q.X - p.X, ny = q.Y - p.Y, l = Math.Sqrt(nx * nx + ny * ny); nx /= l; ny /= l;
        double vn = (p.Vx - q.Vx) * nx + (p.Vy - q.Vy) * ny, j = (1 + Bounce) / 2 * vn;
        // (how the two of them rub as they touch: across, and up and down)
        double tx = -ny, ty = nx, wx = p.Wx + q.Wx, wy = p.Wy + q.Wy, wz = p.Wz + q.Wz;
        double across = (p.Vx - q.Vx) * tx + (p.Vy - q.Vy) * ty + R * wz, high = R * (wx * ny - wy * nx), slip = Math.Sqrt(across * across + high * high);
        p.Vx -= j * nx; p.Vy -= j * ny; q.Vx += j * nx; q.Vy += j * ny;
        if(slip > 1e-9) {
            double f = Math.Min(Rub * j, slip / 7) / slip, ja = f * across, jh = f * high, w = 2.5 / R;
            p.Vx -= ja * tx; p.Vy -= ja * ty; q.Vx += ja * tx; q.Vy += ja * ty;
            p.Wz -= w * ja; q.Wz -= w * ja; p.Wx -= w * jh * ny; p.Wy += w * jh * nx; q.Wx -= w * jh * ny; q.Wy += w * jh * nx;
        }
        if(First < 0 && (i == 0 || k == 0)) First = i == 0 ? k : i;
        Knocked(Sort.Balls, vn, i, k); Mark(i); Mark(k);
    }

    // ---- a bunch of them, as they're racked: all pushed at once. One after another, the two at the far corners had got all of it
    private readonly int[] bunch = new int[PoolTable.Balls];
    private int bunched;
    /// <summary>How many as good as touch, from those two on.</summary>
    private int Bunch(int i, int k) {
        const double near = (2 * R + .0006) * (2 * R + .0006);
        (bunch[0], bunch[1], bunched) = (i, k, 2);
        for(var n = 0; n < bunched; n++) for(var m = 0; m < b.Length; m++) {
            if(!b[m].On || Array.IndexOf(bunch, m, 0, bunched) >= 0) continue;
            double x = b[m].X - b[bunch[n]].X, y = b[m].Y - b[bunch[n]].Y;
            if(x * x + y * y < near) bunch[bunched++] = m;
        }
        return bunched;
    }
    /// <summary>As hard balls do it: each a stiff spring, for the thousandth of a second it takes.</summary>
    private void Pushes(int i, int k) {
        const double step = 4e-6, stiff = 4.2e9, loses = .016;
        double nx = b[k].X - b[i].X, ny = b[k].Y - b[i].Y, l = Math.Sqrt(nx * nx + ny * ny), hard = ((b[i].Vx - b[k].Vx) * nx + (b[i].Vy - b[k].Vy) * ny) / l;
        for(var n = 0; n < bunched; n++) { Wakes(bunch[n]); Mark(bunch[n]); }
        if(First < 0 && (i == 0 || k == 0)) First = i == 0 ? k : i;
        Knocked(Sort.Balls, hard, i, k);
        var idle = 0; var heard = 0;
        for(var again = 0; again < 1000 && idle < 60; again++) {
            var any = false;
            for(var p = 0; p < bunched; p++) for(var q = p + 1; q < bunched; q++) {
                ref var one = ref b[bunch[p]]; ref var two = ref b[bunch[q]];
                double x = two.X - one.X, y = two.Y - one.Y, d2 = x * x + y * y;
                if(d2 >= D2) continue;
                var d = Math.Sqrt(d2); var deep = 2 * R - d; x /= d; y /= d;
                var into = (one.Vx - two.Vx) * x + (one.Vy - two.Vy) * y;
                var push = stiff * deep * Math.Sqrt(deep) * Math.Max(0, 1 + loses * into) * step;
                one.Vx -= push * x; one.Vy -= push * y; two.Vx += push * x; two.Vy += push * y; any = true;
                if(into > .5 && heard < 6 && again % 40 == 0) { heard++; Knocked(Sort.Balls, into, bunch[p], bunch[q]); }
            }
            for(var n = 0; n < bunched; n++) { ref var q = ref b[bunch[n]]; q.X += q.Vx * step; q.Y += q.Vy * step; }
            idle = any ? 0 : idle + 1;
        }
        for(var n = 0; n < bunched; n++) Mark(bunch[n]);
    }

    /// <summary>A ball against a cushion that looks that way.</summary>
    private void Cushion(int i, double nx, double ny) {
        Mark(i); ref var q = ref b[i];
        double vn = -(q.Vx * nx + q.Vy * ny); if(vn <= 0) return;
        double e = Math.Max(.66, .92 - .030 * vn), j = (1 + e) * vn, tx = -ny, ty = nx;
        double across = q.Vx * tx + q.Vy * ty - R * q.Wz, high = R * (q.Wx * tx + q.Wy * ty), slip = Math.Sqrt(across * across + high * high);
        q.Vx += j * nx; q.Vy += j * ny;
        if(slip > 1e-9) {
            double f = Math.Min(Bite * j, slip / 3.5) / slip, ja = -f * across, jh = -f * high, w = 2.5 / R;
            q.Vx += ja * tx; q.Vy += ja * ty; q.Wz -= w * ja; q.Wx += w * jh * tx; q.Wy += w * jh * ty;
        }
        if(First >= 0) Rails = true;
        Knocked(Sort.Cushion, vn, i, 0); Mark(i);
    }

    // ---- played back

    /// <summary>Where a ball is at that moment, how it spins. False: it's been put away (or never moved: where it was).</summary>
    internal bool At(int ball, float t, ref int from, out float x, out float y, out float wx, out float wy, out float wz) {
        (x, y, wx, wy, wz) = (0, 0, 0, 0, 0);
        if(Path[ball] is not { } p || p.Count == 0) { (x, y) = ((float)b[ball].X, (float)b[ball].Y); return b[ball].On; }
        if(from >= p.Count || from < 0 || p[from].T > t) from = 0;
        while(from + 1 < p.Count && p[from + 1].T <= t) from++;
        var a = p[from];
        if(from + 1 >= p.Count || t <= a.T) { (x, y) = (a.X, a.Y); return b[ball].On || t <= a.T; }
        var c = p[from + 1]; float h = c.T - a.T, s = h > 1e-6f ? (t - a.T) / h : 1, s2 = s * s, s3 = s2 * s;
        float h0 = 2 * s3 - 3 * s2 + 1, h1 = (s3 - 2 * s2 + s) * h, h2 = 3 * s2 - 2 * s3, h3 = (s3 - s2) * h;
        (x, y) = (h0 * a.X + h1 * a.Vx + h2 * c.X + h3 * c.Vx, h0 * a.Y + h1 * a.Vy + h2 * c.Y + h3 * c.Vy);
        (wx, wy, wz) = (a.Wx + (c.Wx - a.Wx) * s, a.Wy + (c.Wy - a.Wy) * s, a.Wz + (c.Wz - a.Wz) * s);
        return true;
    }
}
