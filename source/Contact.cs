using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>The held part's skin round the hand being posed (the hand's model space).</summary>
internal sealed class Contact {
    internal readonly List<Vector3> contactAt = new(), contactNormal = new();
    internal bool contactOn;

    /// <summary>The skin nearest a point: that spot and its facing (averaged over the few nearest, so it's smooth).</summary>
    // the skin round the hand sorted into boxes (as big as the distance past which a point counts as plainly off the
    // skin anyway): the nearest skin to a point is looked for in its box and the ones next to it - a few dozen points,
    // not all of them (asked ~20 times per finger per point, every frame: all of them was most of the plugin's time)
    private readonly Dictionary<long, List<int>> contactGrid = new();
    private readonly List<List<int>> contactGridPool = new();
    internal int contactVersion, contactGridVersion = -1;

    internal static long GridKey(int x, int y, int z) => ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
    internal static int Cell(float v) => (int)MathF.Floor(v / SkinTrust);

    private void BuildContactGrid() {
        foreach(var list in contactGrid.Values) { list.Clear(); contactGridPool.Add(list); }
        contactGrid.Clear();
        for(var i = 0; i < contactAt.Count; i++) {
            var at = contactAt[i];
            var key = GridKey(Cell(at.X), Cell(at.Y), Cell(at.Z));
            if(!contactGrid.TryGetValue(key, out var list)) {
                if(contactGridPool.Count > 0) { list = contactGridPool[^1]; contactGridPool.RemoveAt(contactGridPool.Count - 1); }
                else list = new List<int>();
                contactGrid[key] = list;
            }
            list.Add(i);
        }
        contactGridVersion = contactVersion;
    }

    // (the same boxes as one flat table, each looked up by where it sits in it - not by key, 27 times per point asked
    // about. Same boxes, same order inside each: the same nearest. Anything odd - a point that isn't one, a patch miles
    // across - the keyed boxes above, made only then)
    private bool contactBoxesOk;
    private int contactBoxesVersion = -1;
    private int contactBx, contactBy, contactBz, contactNx, contactNy, contactNz;
    private int[] contactBoxStart = Array.Empty<int>(), contactBoxFill = Array.Empty<int>(), contactBoxPoints = Array.Empty<int>(), contactPointBox = Array.Empty<int>();
    private const int ContactBoxesMost = 1 << 16;

    private void BuildContactBoxes() {
        contactBoxesVersion = contactVersion;
        contactBoxesOk = false;
        var n = contactAt.Count;
        if(n == 0) return;
        int x0 = int.MaxValue, y0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue, z1 = int.MinValue;
        for(var i = 0; i < n; i++) {
            var at = contactAt[i];
            if(!float.IsFinite(at.X + at.Y + at.Z) || MathF.Abs(at.X) > 1e4f || MathF.Abs(at.Y) > 1e4f || MathF.Abs(at.Z) > 1e4f) return;
            int x = Cell(at.X), y = Cell(at.Y), z = Cell(at.Z);
            x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); z0 = Math.Min(z0, z);
            x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); z1 = Math.Max(z1, z);
        }
        long nx = x1 - x0 + 1L, ny = y1 - y0 + 1L, nz = z1 - z0 + 1L;
        if(nx * ny * nz > ContactBoxesMost) return;
        var boxes = (int)(nx * ny * nz);
        if(contactBoxStart.Length < boxes + 1) { contactBoxStart = new int[boxes + 1]; contactBoxFill = new int[boxes]; }
        else Array.Clear(contactBoxStart, 0, boxes + 1);
        if(contactPointBox.Length < n) { contactPointBox = new int[n]; contactBoxPoints = new int[n]; }
        (contactBx, contactBy, contactBz, contactNx, contactNy, contactNz) = (x0, y0, z0, (int)nx, (int)ny, (int)nz);
        for(var i = 0; i < n; i++) {
            var at = contactAt[i];
            var box = ((Cell(at.X) - x0) * contactNy + (Cell(at.Y) - y0)) * contactNz + (Cell(at.Z) - z0);
            contactPointBox[i] = box;
            contactBoxStart[box + 1]++;
        }
        for(var b = 0; b < boxes; b++) { contactBoxStart[b + 1] += contactBoxStart[b]; contactBoxFill[b] = contactBoxStart[b]; }
        for(var i = 0; i < n; i++) contactBoxPoints[contactBoxFill[contactPointBox[i]]++] = i;   // (in order, as in the keyed boxes)
        contactBoxesOk = true;
    }

    private (Vector3 Point, Vector3 Normal) NearestSkin(Vector3 p) {
        const int K = 5;
        Span<int> best = stackalloc int[K];
        Span<float> bestD = stackalloc float[K];
        for(var k = 0; k < K; k++) { best[k] = -1; bestD[k] = float.MaxValue; }
        if(contactBoxesVersion != contactVersion) BuildContactBoxes();
        if(contactBoxesOk && float.IsFinite(p.X + p.Y + p.Z) && MathF.Abs(p.X) < 1e4f && MathF.Abs(p.Y) < 1e4f && MathF.Abs(p.Z) < 1e4f) {
            int bx = Cell(p.X) - contactBx, by = Cell(p.Y) - contactBy, bz = Cell(p.Z) - contactBz;
            for(var dx = -1; dx <= 1; dx++) {
                var x = bx + dx;
                if(x < 0 || x >= contactNx) continue;
                for(var dy = -1; dy <= 1; dy++) {
                    var y = by + dy;
                    if(y < 0 || y >= contactNy) continue;
                    for(var dz = -1; dz <= 1; dz++) {
                        var z = bz + dz;
                        if(z < 0 || z >= contactNz) continue;
                        var box = (x * contactNy + y) * contactNz + z;
                        for(var k = contactBoxStart[box]; k < contactBoxStart[box + 1]; k++) {
                            var i = contactBoxPoints[k];
                            var d = Vector3.DistanceSquared(p, contactAt[i]);
                            if(d >= bestD[K - 1]) continue;
                            var slot = K - 1;
                            while(slot > 0 && bestD[slot - 1] > d) { bestD[slot] = bestD[slot - 1]; best[slot] = best[slot - 1]; slot--; }
                            bestD[slot] = d; best[slot] = i;
                        }
                    }
                }
            }
        } else {
        if(contactGridVersion != contactVersion) BuildContactGrid();
        int cx = Cell(p.X), cy = Cell(p.Y), cz = Cell(p.Z);
        for(var dx = -1; dx <= 1; dx++)
        for(var dy = -1; dy <= 1; dy++)
        for(var dz = -1; dz <= 1; dz++) {
            if(!contactGrid.TryGetValue(GridKey(cx + dx, cy + dy, cz + dz), out var list)) continue;
            foreach(var i in list) {
                var d = Vector3.DistanceSquared(p, contactAt[i]);
                if(d >= bestD[K - 1]) continue;
                var slot = K - 1;
                while(slot > 0 && bestD[slot - 1] > d) { bestD[slot] = bestD[slot - 1]; best[slot] = best[slot - 1]; slot--; }
                bestD[slot] = d; best[slot] = i;
            }
        }
        }
        // (no skin within a box of it: plainly off the skin - as far as a box, at least)
        if(best[0] < 0) return (p - new Vector3(0, 0, SkinTrust * 1.5f), Vector3.UnitZ);
        var point = Vector3.Zero;
        var normal = Vector3.Zero;
        var n = 0;
        for(var k = 0; k < K && best[k] >= 0; k++) { point += contactAt[best[k]]; normal += contactNormal[best[k]]; n++; }
        return (point / n, normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : contactNormal[best[0]]);
    }

    /// <summary>How far a point is outside the skin (negative: inside it).</summary>
    internal float SkinGap(Vector3 p) {
        var (at, normal) = NearestSkin(p);
        var off = p - at;
        // far from all the skin we know (past the patch round the hand): plainly outside - the facing of the patch's
        // edge says nothing about a point that far
        if(off.LengthSquared() > SkinTrust * SkinTrust) return off.Length();
        return Vector3.Dot(off, normal);
    }

    private const float SkinTrust = 0.04f;

    /// <summary>The penis's real cross-section at a point along it (from the skin near the hand): the ring of skin
    /// points within <paramref name="band"/> of it, their middle and how far they sit from it.</summary>
    private bool ShaftRing(Vector3 at, Vector3 along, float band, out Vector3 centre, out float radius) {
        centre = at; radius = 0;
        var offsets = new List<Vector3>();
        foreach(var q in contactAt) {
            var off = q - at;
            var axial = Vector3.Dot(off, along);
            if(MathF.Abs(axial) > band) continue;
            offsets.Add(off - along * axial);
        }
        if(offsets.Count < 8) return false;
        var mean = Vector3.Zero;
        foreach(var o in offsets) mean += o;
        mean /= offsets.Count;
        var radii = new List<float>(offsets.Count);
        foreach(var o in offsets) radii.Add((o - mean).Length());
        radii.Sort();
        radius = radii[radii.Count / 2];
        centre = at + mean;
        return radius > 0.002f;
    }

    /// <summary>The skin round a spot (the skin points round the hand, your model space): its facing averaged over
    /// <paramref name="radius"/>, the way it curves most (round an arm / a thigh) and how rounded it is there (0 flat .. 1).</summary>
    // (only what faces the side `outward` is on: the skin round a spot goes on round a hem or a collar's edge onto the
    // cloth's other side, which faces the opposite way - averaged in, the facing went over from step to step)
    internal bool SurfaceAround(Vector3 spot, Vector3 outward, float radius, out Vector3 facing, out Vector3 roundWay, out float roundness) {
        facing = roundWay = default; roundness = 0;
        var sum = Vector3.Zero;
        var count = 0;
        for(var i = 0; i < contactAt.Count; i++) {
            var d = Vector3.Distance(contactAt[i], spot);
            if(d > radius || Vector3.Dot(contactNormal[i], outward) <= 0) continue;
            sum += contactNormal[i] * (1 - d / radius * 0.5f);
            count++;
        }
        if(count < 6 || sum.LengthSquared() < 1e-8f) return false;
        facing = Vector3.Normalize(sum);
        // how the facings spread over a wider patch: they change most going round a rounded part
        var wide = radius * 1.8f;
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        var n = 0;
        for(var i = 0; i < contactAt.Count; i++) {
            if(Vector3.Distance(contactAt[i], spot) > wide || Vector3.Dot(contactNormal[i], outward) <= 0) continue;
            var dn = contactNormal[i] - facing;
            xx += dn.X * dn.X; xy += dn.X * dn.Y; xz += dn.X * dn.Z; yy += dn.Y * dn.Y; yz += dn.Y * dn.Z; zz += dn.Z * dn.Z;
            n++;
        }
        if(n < 6) return true;
        // its biggest spread direction (a few rounds of the power method), flat to the skin
        var v = SafeNormal(Vector3.Cross(facing, Vector3.UnitY), Vector3.UnitX);
        for(var k = 0; k < 8; k++) {
            var next = new Vector3(xx * v.X + xy * v.Y + xz * v.Z, xy * v.X + yy * v.Y + yz * v.Z, xz * v.X + yz * v.Y + zz * v.Z);
            if(next.LengthSquared() < 1e-12f) return true;
            v = Vector3.Normalize(next);
        }
        roundWay = SafeNormal(v - facing * Vector3.Dot(v, facing), v);
        var spread = (xx + yy + zz) / n;                     // the facings' average squared change (radians^2, roughly)
        // (rounded one way much more than across it - an arm, a thigh, a waist; on a dome or a saddle the way it curves most
        // swaps over from spot to spot, a quarter turn: faded out toward there)
        var total = xx + yy + zz;
        var most = v.X * (xx * v.X + xy * v.Y + xz * v.Z) + v.Y * (xy * v.X + yy * v.Y + yz * v.Z) + v.Z * (xz * v.X + yz * v.Y + zz * v.Z);
        var oneWay = total > 1e-12f ? Math.Clamp((2 * most - total) / total / 0.5f, 0, 1) : 0;
        roundness = Math.Clamp((spread - 0.02f) / 0.12f, 0, 1) * oneWay;
        return true;
    }
}
