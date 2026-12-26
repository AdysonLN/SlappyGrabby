using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace GrabbySlappy;

// What's round a limp body or a prop: the triangles of the world near it, sorted into squares, so each round bit only looks at a few.
internal sealed class RagWorld {
    private struct Tri { public Vector3 A, B, C, N, Low, High, Moves; }
    private readonly List<Tri> tris = new(256);
    private const float Cell = .5f;
    private const int Side = 32;                               // (16 m each way)
    private Vector3 corner;
    // (kept as told from a place near by, in whole metres: far from the middle of the map there's no telling small things apart in the map's own numbers)
    private Vector3 middle, shift;
    internal static Vector3 Whole(Vector3 v) => new(MathF.Round(v.X), MathF.Round(v.Y), MathF.Round(v.Z));
    /// <summary>What it's asked from here on is told from there. (As it comes: from the middle of the map.)</summary>
    internal Vector3 From { set => shift = value - middle; }
    private readonly int[] first = new int[Side * Side + 1];
    private int[] sorted = new int[1024];
    private bool dirty = true;
    internal int Size => tris.Count;

    private int low = 0, high = Side - 1;                      // (squares further off than what's asked for: nothing in them)
    /// <param name="reach">Nothing's looked for further from there than that.</param>
    internal void Clear(Vector3 round, float reach = 8) {
        tris.Clear(); middle = Whole(round); shift = -middle; corner = round - middle - new Vector3(Cell * Side / 2); dirty = true;
        (low, high) = (Math.Clamp((int)((Cell * Side / 2 - reach) / Cell), 0, Side - 1), Math.Clamp((int)((Cell * Side / 2 + reach) / Cell), 0, Side - 1));
    }
    internal void Add(Vector3 a, Vector3 b, Vector3 c, Vector3 moves = default) {
        (a, b, c) = (a - middle, b - middle, c - middle);
        var n = Vector3.Cross(b - a, c - a); var l = n.Length();
        if(l < 1e-9f) return;
        tris.Add(new Tri { A = a, B = b, C = c, N = n / l, Low = Vector3.Min(a, Vector3.Min(b, c)), High = Vector3.Max(a, Vector3.Max(b, c)), Moves = moves });
        dirty = true;
    }
    internal void AddBox(Vector3 at, Vector3 half, Quaternion turn, Vector3 moves = default) {
        Span<Vector3> p = stackalloc Vector3[8];
        for(var i = 0; i < 8; i++) p[i] = at + Vector3.Transform(new Vector3((i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y, (i & 4) == 0 ? -half.Z : half.Z), turn);
        ReadOnlySpan<byte> q = stackalloc byte[] { 0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5 };
        for(var f = 0; f < 24; f += 4) { Add(p[q[f]], p[q[f + 1]], p[q[f + 2]], moves); Add(p[q[f]], p[q[f + 2]], p[q[f + 3]], moves); }
    }
    private void Sort() {
        dirty = false;
        Array.Clear(first);
        for(var pass = 0; pass < 2; pass++) {
            for(var t = 0; t < tris.Count; t++) {
                var r = Range(tris[t].Low, tris[t].High);
                for(var z = r.Z0; z <= r.Z1; z++) for(var x = r.X0; x <= r.X1; x++) if(pass == 0) first[z * Side + x + 1]++; else sorted[first[z * Side + x]++] = t;
            }
            if(pass == 0) { for(var i = 0; i < Side * Side; i++) first[i + 1] += first[i]; if(sorted.Length < first[^1]) sorted = new int[first[^1] * 2]; }
            else { for(var i = Side * Side; i > 0; i--) first[i] = first[i - 1]; first[0] = 0; }
        }
    }
    private (int X0, int X1, int Z0, int Z1) Range(Vector3 low, Vector3 high) {
        int C(float v) => Math.Clamp((int)(v / Cell), this.low, this.high);
        return (C(low.X - corner.X), C(high.X - corner.X), C(low.Z - corner.Z), C(high.Z - corner.Z));
    }

    /// <summary>Which triangles a ball so big could touch: put in the list, how many come back.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal int Near<T>(Vector3 at, float reach, int ball, Span<T> into, Func<int, int, T> make) {
        if(dirty) Sort();
        at += shift;
        var n = 0; var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tris);
        Vector3 low = at - new Vector3(reach), high = at + new Vector3(reach);
        var r = Range(low, high);
        Span<int> seen = stackalloc int[into.Length];
        for(var z = r.Z0; z <= r.Z1; z++) for(var x = r.X0; x <= r.X1; x++) for(var k = first[z * Side + x]; k < first[z * Side + x + 1]; k++) {
            var t = sorted[k]; ref var tri = ref span[t];
            if(tri.High.X < low.X || tri.Low.X > high.X || tri.High.Y < low.Y || tri.Low.Y > high.Y || tri.High.Z < low.Z || tri.Low.Z > high.Z) continue;
            var over = Vector3.Dot(tri.N, at - tri.A);
            if(over > reach || over < -reach) continue;
            var had = false; for(var i = 0; i < n; i++) if(seen[i] == t) { had = true; break; }
            if(had) continue;
            if(n >= into.Length) return n;
            seen[n] = t; into[n++] = make(ball, t);
        }
        return n;
    }

    /// <summary>Which way one of them faces.</summary>
    internal Vector3 Way(int which) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tris)[which].N;
    /// <summary>How far a place is in front of it.</summary>
    internal float Over(int which, Vector3 at) { at += shift; ref var t = ref System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tris)[which]; return Vector3.Dot(t.N, at - t.A); }
    /// <summary>How deep a ball is in one of them, and which way's out.</summary>
    /// <param name="was">Where it was a moment ago: from behind it's nothing, however thin a thing is.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal bool Depth(int which, Vector3 at, float r, Vector3 was, out float deep, out Vector3 n, out Vector3 moves) {
        ref var t = ref System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tris)[which];
        deep = 0; n = t.N; moves = t.Moves; at += shift; was += shift;
        var over = Vector3.Dot(t.N, at - t.A);
        if(over > r || over < 0 && Vector3.Dot(t.N, was - t.A) < -.012f) return false;
        var on = at - t.N * over;
        if(Inside(on, t.A, t.B, t.N) && Inside(on, t.B, t.C, t.N) && Inside(on, t.C, t.A, t.N)) { deep = r - over; return true; }
        if(over < 0) return false;
        // past its edge: the nearest place on it
        var best = float.MaxValue; var near = on;
        Edge(at, t.A, t.B, ref best, ref near); Edge(at, t.B, t.C, ref best, ref near); Edge(at, t.C, t.A, ref best, ref near);
        if(best >= r * r || best < 1e-10f) return false;
        var d = MathF.Sqrt(best);
        n = (at - near) / d; deep = r - d;
        return true;
    }
    private static bool Inside(Vector3 p, Vector3 a, Vector3 b, Vector3 n) => Vector3.Dot(Vector3.Cross(b - a, p - a), n) >= 0;
    private static void Edge(Vector3 p, Vector3 a, Vector3 b, ref float best, ref Vector3 near) {
        var ab = b - a; var on = a + ab * Math.Clamp(Vector3.Dot(p - a, ab) / Vector3.Dot(ab, ab), 0, 1); var d = (p - on).LengthSquared();
        if(d < best) { best = d; near = on; }
    }
}
