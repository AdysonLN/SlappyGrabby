using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A face against the one a shape was made on: how it's turned, how big it is, and whether its left and right are the other way round. Used by name
// alone (Globals.cs).
internal static class FaceMath {
    /// <summary>The face's directions here against the shape's (<paramref name="o"/>: the shape's left / up / out, as
    /// they are here), how big it is against it, and whether its left and right are the other way round.</summary>
    internal static bool MouthFit(List<(Vector3 Here, Vector3 There)> fit, out M3 o, out float big, out bool flipped) {
        o = default; big = 1f; flipped = false;
        if(fit.Count < 4) return false;
        Vector3 hc = Vector3.Zero, tc = Vector3.Zero;
        foreach(var (h, t) in fit) { hc += h; tc += t; }
        hc /= fit.Count; tc /= fit.Count;
        M3 hm = default, am = default;
        foreach(var (h0, t0) in fit) {
            var h = h0 - hc; var t = t0 - tc;
            ReadOnlySpan<double> hv = [h.X, h.Y, h.Z], tv = [t.X, t.Y, t.Z];
            for(var r = 0; r < 3; r++) for(var c = 0; c < 3; c++) { hm[r, c] += hv[r] * tv[c]; am[r, c] += tv[r] * tv[c]; }
        }
        if(!M3Inv(am, out var ai)) return false;
        var m = M3Mul(hm, ai);
        var det = M3Det(m);
        if(!double.IsFinite(det) || Math.Abs(det) < 1e-9) return false;
        // (the turn in it, without the size: m and its inverse's transpose averaged till they meet)
        o = m;
        for(var n = 0; n < 20; n++) { if(!M3Inv(o, out var oi)) return false; var ot = M3T(oi); for(var r = 0; r < 3; r++) for(var c = 0; c < 3; c++) o[r, c] = 0.5 * (o[r, c] + ot[r, c]); }
        big = (float)Math.Clamp(Math.Cbrt(Math.Abs(det)), 0.3, 3.0);
        flipped = M3Det(o) < 0;
        return true;
    }

    /// <summary>A turn in the shape's directions, as it is here.</summary>
    internal static Quaternion MouthTurnHere(in M3 o, Quaternion q) {
        double x = q.X, y = q.Y, z = q.Z, w = q.W;
        var rq = new M3(
            1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
            2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
            2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y));
        var rm = M3Mul(M3Mul(o, rq), M3T(o));
        var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            (float)rm[0, 0], (float)rm[1, 0], (float)rm[2, 0], 0,
            (float)rm[0, 1], (float)rm[1, 1], (float)rm[2, 1], 0,
            (float)rm[0, 2], (float)rm[1, 2], (float)rm[2, 2], 0, 0, 0, 0, 1));
        return float.IsFinite(turn.W) ? Quaternion.Normalize(turn) : Quaternion.Identity;
    }

    /// <summary>Three rows of three, by value: many a frame for one mouth.</summary>
    internal unsafe struct M3 {
        private fixed double at[9];
        internal M3(double a, double b, double c, double d, double e, double f, double g, double h, double i) {
            (at[0], at[1], at[2], at[3], at[4], at[5], at[6], at[7], at[8]) = (a, b, c, d, e, f, g, h, i);
        }
        internal double this[int r, int c] {
            readonly get => at[r * 3 + c];
            set => at[r * 3 + c] = value;
        }
    }

    internal static M3 M3Mul(in M3 a, in M3 b) {
        M3 r = default;
        for(var i = 0; i < 3; i++) for(var j = 0; j < 3; j++) r[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
        return r;
    }
    internal static M3 M3T(in M3 a) {
        M3 r = default;
        for(var i = 0; i < 3; i++) for(var j = 0; j < 3; j++) r[i, j] = a[j, i];
        return r;
    }
    internal static double M3Det(in M3 a) =>
        a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) - a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0]) + a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
    internal static bool M3Inv(in M3 a, out M3 r) {
        r = default;
        var det = M3Det(a);
        if(!double.IsFinite(det) || Math.Abs(det) < 1e-15) return false;
        r[0, 0] = (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) / det; r[0, 1] = (a[0, 2] * a[2, 1] - a[0, 1] * a[2, 2]) / det; r[0, 2] = (a[0, 1] * a[1, 2] - a[0, 2] * a[1, 1]) / det;
        r[1, 0] = (a[1, 2] * a[2, 0] - a[1, 0] * a[2, 2]) / det; r[1, 1] = (a[0, 0] * a[2, 2] - a[0, 2] * a[2, 0]) / det; r[1, 2] = (a[0, 2] * a[1, 0] - a[0, 0] * a[1, 2]) / det;
        r[2, 0] = (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]) / det; r[2, 1] = (a[0, 1] * a[2, 0] - a[0, 0] * a[2, 1]) / det; r[2, 2] = (a[0, 0] * a[1, 1] - a[0, 1] * a[1, 0]) / det;
        return true;
    }
}
