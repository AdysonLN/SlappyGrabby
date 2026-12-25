using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// The skin as a surface of triangles, beside the points of SkinCloud (SkinPoints.cs): where the surface is, which side of
// it is outside, what is under a spot on the screen, and which skin is round a spot along the surface. Pure: the models
// are read and the bones posed in the plugin; tests/SkinSurface runs it on meshes made in code.
//  - SurfaceSource.Decimate: fewer vertices first (a cell of a few millimetres), each layer and each mesh kept apart.
//  - Build: vertices at the same rest position are one (welded, across meshes too: the body's top and legs join at the
//    waist), triangles are joined over the edges they share, and each connected piece is turned outward as a whole by
//    its volume - not by the files' own normals (inverted in some mods) or by the shape round a spot (that turned over
//    18% of the lower back, measured 2026-12-20). A piece too flat to tell (hair cards, a lined garment's thin shell)
//    keeps its winding.
//  - HitAt: the triangle under a spot on the screen nearest the camera. Closest: the nearest point of the surface.
//  - Flood: the skin round a spot within a path along the surface - so never the far side of a thin part or a lining,
//    however near they are in space.
//  - BodyCapsules: capsules fitted to the skin following each bone, for the arms' model (ArmReach.cs).

/// <summary>What the models give for a character's surface: each vertex drawn, and the triangles (filled by the reader).</summary>
internal sealed class SurfaceSource {
    public const int Slots = 8;                                 // (bones a vertex, as the game blends them)
    public readonly List<Vector3> Rest = new();                 // rest pose (model space), already reshaped to the race
    public readonly List<ushort> Bones = new();                 // Slots a vertex, into SkinCloud.BoneNames
    public readonly List<byte> Weights = new();                 // Slots a vertex, out of 255 (0: the slot's unused)
    public const byte NoKind = 255;                             // (Kind of drawn skin the points leave out: it hides what's behind it, it's never picked)
    public readonly List<byte> Kind = new(), Area = new();      // (ZoneKind or NoKind, TouchArea: the enums live in the plugin)
    public readonly List<byte> ArmSide = new();                 // the arm it's on: 0 left, 1 right, 255 neither
    public readonly List<bool> OwnSkin = new();
    public readonly List<int> Model = new(), Point = new();     // Point: the kept skin point for it (SkinCloud.Vertices), -1 none
    public readonly List<int> Tri = new();                      // 3 a triangle, into the lists above

    /// <summary>A vertex; <paramref name="bones"/> / <paramref name="weights"/> up to <see cref="Slots"/> (the rest unused). Its index.</summary>
    public int AddVertex(Vector3 rest, ReadOnlySpan<ushort> bones, ReadOnlySpan<byte> weights, byte kind, byte area, byte armSide, bool ownSkin,
        int model, int point) {
        Rest.Add(rest);
        for(var k = 0; k < Slots; k++) {
            var used = k < bones.Length && k < weights.Length;
            Bones.Add(used ? bones[k] : (ushort)0);
            Weights.Add(used ? weights[k] : (byte)0);
        }
        Kind.Add(kind); Area.Add(area); ArmSide.Add(armSide); OwnSkin.Add(ownSkin); Model.Add(model); Point.Add(point);
        return Rest.Count - 1;
    }

    public void AddTri(int a, int b, int c) { Tri.Add(a); Tri.Add(b); Tri.Add(c); }

    private static T At<T>(List<T> list, int i, T missing) => i < list.Count ? list[i] : missing;

    /// <summary>The same surface with fewer vertices (vertex clustering): <see cref="Decimate(float, out int[])"/>.</summary>
    public SurfaceSource Decimate(float cell) => Decimate(cell, out _);

    /// <summary>
    /// The same surface with fewer vertices, for picking and landing (measured 2026-12-20: a character's models have
    /// 190,000 vertices - hair, face and a necklace most of them - against 13,000 kept skin points; all of them would be
    /// about 25 MB a character and a pick ten times slower). Vertices are grouped by mesh (Model), by the cube of side
    /// <paramref name="cell"/> they are in at rest, and by the octant their normal points into (from their triangles as
    /// wound, area-weighted). Two layers nearer than a cell - a cloth and its lining, a hair card's two sides - face
    /// opposite ways, so they stay two; cloth just over the skin is another mesh, so it never merges with the skin. Each
    /// group becomes its member nearest the group's middle, taken whole (its own position, bones and weights: real
    /// weights, not blended ones) - of its members with a kind, if it has any (a group on the rim of the skin the points
    /// leave out stays pickable, <see cref="NoKind"/>). A vertex at the same spot as another mesh's (the body's top and
    /// legs meeting at the waist) is kept as it is, so the two still weld there; copies at one spot within a mesh (a UV
    /// seam) are one.
    /// Triangles with two corners in one group are left out; each set of three groups is made once, the way most of
    /// its triangles go round (repeats are one, opposite ways cancel out); a vertex no triangle uses is left out.
    /// <paramref name="taken"/>: for each vertex of the result, the vertex of this source it is. <paramref name="cellOf"/>:
    /// each mesh's own cell, by Model (hair coarser than the skin); null: <paramref name="cell"/> for all.
    /// </summary>
    public SurfaceSource Decimate(float cell, out int[] taken, Func<int, float>? cellOf = null) {
        var n = Rest.Count;
        var cells = new Dictionary<int, float>();
        float CellOf(int model) {
            if(cellOf == null) return cell;
            if(!cells.TryGetValue(model, out var its)) cells[model] = its = cellOf(model);
            return its;
        }
        var count = Tri.Count / 3 * 3;
        bool Corner(int i) => (uint)Tri[i] < (uint)n;
        // (copies at one spot - a UV seam's - are one vertex here: grouped apart they'd leave a crack along the seam,
        // measured on a ball's seam)
        var rest = Rest.ToArray();
        var weld = SurfaceMesh.WeldAll(rest);
        // each vertex's facing from its triangles as they're wound (no turning out yet), and each spot's: its copies'
        // together - unless they face opposite ways (a two-sided card made of two layers at one spot: each copy then by
        // its own, or its two sides would be one vertex and cancel out below)
        var own = new Vector3[n];
        for(var t = 0; t < count; t += 3) {
            if(!Corner(t) || !Corner(t + 1) || !Corner(t + 2)) continue;
            int a = Tri[t], b = Tri[t + 1], c = Tri[t + 2];
            var cross = Vector3.Cross(Rest[b] - Rest[a], Rest[c] - Rest[a]);
            if(!float.IsFinite(cross.X + cross.Y + cross.Z)) continue;
            own[a] += cross; own[b] += cross; own[c] += cross;
        }
        var together = new Vector3[n];
        var size = new float[n];
        for(var v = 0; v < n; v++) { together[weld[v]] += own[v]; size[weld[v]] += own[v].Length(); }
        Vector3 Facing(int v) => together[weld[v]].Length() >= 0.5f * size[weld[v]] ? together[weld[v]] : own[v];
        // (a spot another mesh has a vertex at too: kept whole there, so the meshes still weld)
        var shared = new bool[n];
        for(var v = 0; v < n; v++) if(At(Model, v, -1) != At(Model, weld[v], -1)) shared[weld[v]] = true;
        // the groups
        var groupOf = new int[n];
        var groups = new Dictionary<(int, int, int, int, int), int>();
        var sums = new List<Vector3>();
        var members = new List<int>();
        static int Cell(float x, float size) => (int)MathF.Floor(Math.Clamp(x / size, -1e9f, 1e9f));
        for(var v = 0; v < n; v++) {
            var p = rest[v];
            var finite = float.IsFinite(p.X + p.Y + p.Z);
            var model = At(Model, v, -1);
            var side = CellOf(model);
            if(!finite || shared[weld[v]] || !(side > 0)) {
                groupOf[v] = sums.Count;
                sums.Add(finite ? p : Vector3.Zero);
                members.Add(1);
                continue;
            }
            var f = Facing(v);
            var at = rest[weld[v]];
            var octant = (f.X < 0 ? 1 : 0) | (f.Y < 0 ? 2 : 0) | (f.Z < 0 ? 4 : 0);
            var key = (model, Cell(at.X, side), Cell(at.Y, side), Cell(at.Z, side), octant);
            if(!groups.TryGetValue(key, out var group)) { groups[key] = group = sums.Count; sums.Add(Vector3.Zero); members.Add(0); }
            groupOf[v] = group;
            sums[group] += p;
            members[group]++;
        }
        // each group's member nearest its middle - of those with a kind, if any
        var pick = new int[sums.Count];
        var nearest = new float[sums.Count];
        Array.Fill(pick, -1);
        var kinded = new bool[sums.Count];
        for(var v = 0; v < n; v++) if(At(Kind, v, (byte)0) != NoKind) kinded[groupOf[v]] = true;
        for(var v = 0; v < n; v++) {
            var g = groupOf[v];
            if(kinded[g] && At(Kind, v, (byte)0) == NoKind) continue;
            var d = Vector3.DistanceSquared(rest[v], sums[g] / members[g]);
            if(pick[g] < 0 || d < nearest[g]) { pick[g] = v; nearest[g] = d; }
        }
        // the triangles between groups, each once
        var result = new SurfaceSource();
        var index = new int[sums.Count];
        Array.Fill(index, -1);
        var from = new List<int>();
        var seen = new Dictionary<(int, int, int), int>();
        var made = new List<((int A, int B, int C) Corners, int Net)>();
        int Vertex(int g) {
            if(index[g] >= 0) return index[g];
            var v = pick[g];
            result.Rest.Add(rest[v]);
            for(var k = 0; k < Slots; k++) {
                result.Bones.Add(At(Bones, v * Slots + k, (ushort)0));
                result.Weights.Add(At(Weights, v * Slots + k, (byte)0));
            }
            result.Kind.Add(At(Kind, v, (byte)0)); result.Area.Add(At(Area, v, (byte)0)); result.ArmSide.Add(At(ArmSide, v, (byte)255));
            result.OwnSkin.Add(At(OwnSkin, v, false)); result.Model.Add(At(Model, v, -1)); result.Point.Add(At(Point, v, -1));
            from.Add(v);
            return index[g] = result.Rest.Count - 1;
        }
        for(var t = 0; t < count; t += 3) {
            if(!Corner(t) || !Corner(t + 1) || !Corner(t + 2)) continue;
            int a = groupOf[Tri[t]], b = groupOf[Tri[t + 1]], c = groupOf[Tri[t + 2]];
            if(a == b || b == c || c == a) continue;
            // (its three groups from the smallest, and which way round: one key for all six orders)
            var (s, x, y) = b < a && b < c ? (b, c, a) : c < a && c < b ? (c, a, b) : (a, b, c);
            var key = (s, Math.Min(x, y), Math.Max(x, y));
            var way = x < y ? 1 : -1;
            if(seen.TryGetValue(key, out var again)) made[again] = (key, made[again].Net + way);
            else { seen[key] = made.Count; made.Add((key, way)); }
        }
        // each set of three groups once, the way most of its triangles go round: repeats are one, and one way round
        // against the other cancels out - a fold, where groups crowd (as round a pole: many thin triangles in one cube).
        // Kept as a sum, every edge stays as often one way round as the other: still closed (measured: dropping only the
        // repeats, or the triangles turned over, left a pole's fold open)
        foreach(var ((a, lo, hi), net) in made) {
            if(net > 0) result.AddTri(Vertex(a), Vertex(lo), Vertex(hi));
            else if(net < 0) result.AddTri(Vertex(a), Vertex(hi), Vertex(lo));
        }
        taken = from.ToArray();
        return result;
    }
}

/// <summary>A character's skin as a surface (<see cref="Build"/> once per skin read, in the background). Every array is
/// read only after the build; <see cref="HitAt"/> and <see cref="Closest"/> keep nothing, <see cref="Flood"/> keeps its
/// own scratch under a lock - any thread may call them.</summary>
internal sealed class SurfaceMesh {
    public const int Slots = SurfaceSource.Slots;
    public const float WeldDistance = 0.0001f;   // (m: vertices this near at rest are one)
    public const float SheetVolume = 0.02f;      // (a piece holding less than this times its area^1.5 is flat: its winding's kept)
    public const float PatchSize = 0.09f;        // (m: a patch is the surface following one bone within a cube this big, in that bone's space)

    // per vertex, as many as the source had (triangles never use one of them that had broken data)
    public Vector3[] Rest = Array.Empty<Vector3>();
    public Vector3[] Normal = Array.Empty<Vector3>();     // outward, from the turned triangles round it (area-weighted); zero: in no triangle
    public ushort[] Bones = Array.Empty<ushort>();         // Slots a vertex
    public byte[] Weights = Array.Empty<byte>();           // Slots a vertex (0: unused)
    public byte[] Kind = Array.Empty<byte>(), Area = Array.Empty<byte>(), ArmSide = Array.Empty<byte>();
    public bool[] OwnSkin = Array.Empty<bool>();
    public int[] Model = Array.Empty<int>(), Point = Array.Empty<int>();
    public int[] Weld = Array.Empty<int>();                // the first vertex at its rest position facing its way (itself, if none came before it) - see WeldSides
    public int[] FirstTri = Array.Empty<int>();            // a triangle using it (or another vertex welded to it), -1 none
    public int[] Piece = Array.Empty<int>();               // its connected piece, -1 none
    // per triangle: its corners, wound so their normal (b - a) x (c - a) points out - a piece with Sign -1 had its
    // triangles turned over at the build (nothing walks from triangle to triangle: the triangles over each edge, and
    // each triangle's piece, are only kept while building - PieceOf for the piece)
    public int[] Tri = Array.Empty<int>();                 // 3 a triangle
    // per piece
    public sbyte[] Sign = Array.Empty<sbyte>();            // -1: its winding pointed in (turned over at the build)
    public bool[] Sheet = Array.Empty<bool>();             // too flat to tell: its winding kept as it was
    // patches (for culling, as SkinPoints.cs MakePatches does for the points): each patch's bone, middle and reach in that
    // bone's rest space, its triangles and their vertices; each bone's patches and a ball round all of them; and what
    // follows no bone that's known
    public (int Bone, Vector3 Local, float Radius)[] Patches = Array.Empty<(int, Vector3, float)>();
    public int[][] PatchTris = Array.Empty<int[]>(), PatchVerts = Array.Empty<int[]>();
    public int[][] BonePatches = Array.Empty<int[]>();
    public (Vector3 Local, float Radius)[] BoneBalls = Array.Empty<(Vector3, float)>();
    public int[] LooseTris = Array.Empty<int>(), LooseVerts = Array.Empty<int>();
    public int Dropped;                                    // the source's triangles left out (corners out of range, at one spot, no area)
    public int Backs;                                      // ...and those of two-sided cloth's backs (FindBacks)

    // each welded vertex's neighbours over the triangles' edges: Links[LinkStart[v] .. LinkStart[v + 1]]
    private int[] linkStart = Array.Empty<int>(), links = Array.Empty<int>();
    private readonly object floodLock = new();
    private readonly PriorityQueue<int, float> floodQueue = new();
    private float[]? floodDistance;
    private int[]? floodSeen;
    private int floodRound;

    public int TriCount => Tri.Length / 3;
    public int PieceCount => Sign.Length;

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static T[] Copy<T>(List<T> list, int count, T missing) {
        var array = new T[count];
        for(var i = 0; i < count; i++) array[i] = i < list.Count ? list[i] : missing;
        return array;
    }

    /// <summary>The surface of a character's skin. <paramref name="boneRest"/>: a bone's rest position and turn (model
    /// space), null if not known (its triangles then go in no patch). Broken data (indices past the vertices, positions
    /// not finite, lists of different lengths) is left out, never thrown on.</summary>
    public static SurfaceMesh Build(SurfaceSource source, Func<int, (Vector3 At, Quaternion Turn)?> boneRest) {
        var m = new SurfaceMesh();
        var n = source.Rest.Count;
        m.Rest = source.Rest.ToArray();
        m.Bones = new ushort[n * Slots];
        m.Weights = new byte[n * Slots];
        for(var i = 0; i < n * Slots && i < source.Bones.Count && i < source.Weights.Count; i++) { m.Bones[i] = source.Bones[i]; m.Weights[i] = source.Weights[i]; }
        m.Kind = Copy(source.Kind, n, (byte)0);
        m.Area = Copy(source.Area, n, (byte)0);
        m.ArmSide = Copy(source.ArmSide, n, (byte)255);
        m.OwnSkin = Copy(source.OwnSkin, n, false);
        m.Model = Copy(source.Model, n, -1);
        m.Point = Copy(source.Point, n, -1);
        var spot = WeldAll(m.Rest);
        // the triangles: none with a corner out of range or not finite, none with two corners at one spot, none without area
        var kept = new List<int>(source.Tri.Count);
        for(var t = 0; t + 2 < source.Tri.Count; t += 3) {
            int a = source.Tri[t], b = source.Tri[t + 1], c = source.Tri[t + 2];
            if((uint)a >= (uint)n || (uint)b >= (uint)n || (uint)c >= (uint)n) { m.Dropped++; continue; }
            if(spot[a] == spot[b] || spot[b] == spot[c] || spot[c] == spot[a]) { m.Dropped++; continue; }
            var cross = Vector3.Cross(m.Rest[b] - m.Rest[a], m.Rest[c] - m.Rest[a]);
            if(!(cross.LengthSquared() > 1e-20f)) { m.Dropped++; continue; }   // (also not finite)
            kept.Add(a); kept.Add(b); kept.Add(c);
        }
        m.Tri = kept.ToArray();
        m.Weld = WeldSides(m.Rest, m.Tri, spot);
        var count = m.TriCount;
        // the edges, by the welded vertices at their ends: the ones in a row after sorting are one edge
        var keys = new long[count * 3];
        var ids = new int[count * 3];
        for(var e = 0; e < keys.Length; e++) {
            int wa = m.Weld[m.Tri[e]], wb = m.Weld[m.Tri[e - e % 3 + (e % 3 + 1) % 3]];
            keys[e] = ((long)Math.Min(wa, wb) << 32) | (uint)Math.Max(wa, wb);
            ids[e] = e;
        }
        Array.Sort(keys, ids);
        // the connected pieces: triangles joined over every edge they share
        var up = new int[count];
        for(var t = 0; t < count; t++) up[t] = t;
        int Root(int t) {
            while(up[t] != t) { up[t] = up[up[t]]; t = up[t]; }
            return t;
        }
        for(var s = 0; s < keys.Length;) {
            var e = s + 1;
            while(e < keys.Length && keys[e] == keys[s]) e++;
            for(var i = s + 1; i < e; i++) { int ra = Root(ids[s] / 3), rb = Root(ids[i] / 3); if(ra != rb) up[rb] = ra; }
            s = e;
        }
        var triPiece = new int[count];
        var pieceOf = new int[count];
        Array.Fill(pieceOf, -1);
        var pieces = 0;
        for(var t = 0; t < count; t++) {
            var root = Root(t);
            if(pieceOf[root] < 0) pieceOf[root] = pieces++;
            triPiece[t] = pieceOf[root];
        }
        // each piece turned out as a whole: its signed volume about its own middle (the sum of area * normal * (the
        // triangle's middle - the piece's) is three times it, positive with the normals pointing out)
        var area = new double[pieces];
        var middle = new Vector3[pieces];
        for(var t = 0; t < count; t++) {
            var (a, b, c) = m.Corners(t);
            var size = Vector3.Cross(b - a, c - a).Length() * 0.5f;
            area[triPiece[t]] += size;
            middle[triPiece[t]] += (a + b + c) / 3 * size;
        }
        for(var p = 0; p < pieces; p++) middle[p] = area[p] > 0 ? middle[p] / (float)area[p] : Vector3.Zero;
        var volume = new double[pieces];
        for(var t = 0; t < count; t++) {
            var (a, b, c) = m.Corners(t);
            var p = triPiece[t];
            volume[p] += Vector3.Dot(Vector3.Cross(b - a, c - a) * 0.5f, (a + b + c) / 3 - middle[p]) / 3.0;
        }
        // two-sided cloth's backs left out, the pieces numbered anew
        if(FindBacks(m.Tri, spot, triPiece, volume) is { } back) {
            var number = new int[pieces];
            var some = 0;
            for(var p = 0; p < pieces; p++) {
                if(back[p]) continue;
                (area[some], volume[some]) = (area[p], volume[p]);
                number[p] = some++;
            }
            pieces = some;
            some = 0;
            for(var t = 0; t < count; t++) {
                if(back[triPiece[t]]) continue;
                for(var k = 0; k < 3; k++) m.Tri[some * 3 + k] = m.Tri[t * 3 + k];
                triPiece[some++] = number[triPiece[t]];
            }
            m.Backs = count - some;
            count = some;
            Array.Resize(ref m.Tri, count * 3);
        }
        m.Sign = new sbyte[pieces];
        m.Sheet = new bool[pieces];
        for(var p = 0; p < pieces; p++) {
            m.Sheet[p] = Math.Abs(volume[p]) <= SheetVolume * Math.Pow(area[p], 1.5);
            m.Sign[p] = (sbyte)(m.Sheet[p] || volume[p] > 0 ? 1 : -1);
        }
        for(var t = 0; t < count; t++)
            if(m.Sign[triPiece[t]] < 0) (m.Tri[t * 3 + 1], m.Tri[t * 3 + 2]) = (m.Tri[t * 3 + 2], m.Tri[t * 3 + 1]);
        // normals: each welded vertex's from the turned triangles round it, weighted by their area; a triangle at each vertex
        var sum = new Vector3[n];
        m.FirstTri = new int[n];
        Array.Fill(m.FirstTri, -1);
        var weldTri = new int[n];
        Array.Fill(weldTri, -1);
        for(var t = 0; t < count; t++) {
            var (a, b, c) = m.Corners(t);
            var cross = Vector3.Cross(b - a, c - a);
            for(var k = 0; k < 3; k++) {
                var v = m.Tri[t * 3 + k];
                sum[m.Weld[v]] += cross;
                if(m.FirstTri[v] < 0) m.FirstTri[v] = t;
                if(weldTri[m.Weld[v]] < 0) weldTri[m.Weld[v]] = t;
            }
        }
        m.Normal = new Vector3[n];
        m.Piece = new int[n];
        for(var v = 0; v < n; v++) {
            var s = sum[m.Weld[v]];
            m.Normal[v] = s.LengthSquared() > 1e-30f ? Vector3.Normalize(s) : Vector3.Zero;
            if(m.FirstTri[v] < 0) m.FirstTri[v] = weldTri[m.Weld[v]];
            m.Piece[v] = m.FirstTri[v] >= 0 ? triPiece[m.FirstTri[v]] : -1;
        }
        // the walk's links: each edge once, both ways
        var linkCount = new int[n + 1];
        for(var s = 0; s < keys.Length;) {
            var e = s + 1;
            while(e < keys.Length && keys[e] == keys[s]) e++;
            linkCount[(int)(keys[s] >> 32)]++;
            linkCount[(int)(keys[s] & 0xffffffff)]++;
            s = e;
        }
        m.linkStart = new int[n + 1];
        for(var v = 0; v < n; v++) m.linkStart[v + 1] = m.linkStart[v] + linkCount[v];
        m.links = new int[m.linkStart[n]];
        var fill = new int[n];
        Array.Copy(m.linkStart, fill, n);
        for(var s = 0; s < keys.Length;) {
            var e = s + 1;
            while(e < keys.Length && keys[e] == keys[s]) e++;
            int a = (int)(keys[s] >> 32), b = (int)(keys[s] & 0xffffffff);
            m.links[fill[a]++] = b;
            m.links[fill[b]++] = a;
            s = e;
        }
        m.MakePatches(boneRest);
        return m;
    }

    /// <summary>The vertices at one spot (<paramref name="spot"/>: WeldAll) welded only as far as they face alike, by the
    /// triangles as wound. Two-sided cloth is two layers at the same spots, one facing out and one in: welded over both, a
    /// vertex's normal was what the two left of each other - any way at all - and a hand sliding along such a sleeve was
    /// turned round from spot to spot (measured on a shirt: 77 degrees each 5 mm).</summary>
    private static int[] WeldSides(Vector3[] rest, int[] tri, int[] spot) {
        const float opposite = -0.5f;   // (past 120 degrees: the other side of the cloth, not a sharp edge's copies)
        var n = rest.Length;
        var facing = new Vector3[n];
        for(var t = 0; t < tri.Length; t += 3) {
            var cross = Vector3.Cross(rest[tri[t + 1]] - rest[tri[t]], rest[tri[t + 2]] - rest[tri[t]]);
            for(var k = 0; k < 3; k++) facing[tri[t + k]] += cross;
        }
        for(var v = 0; v < n; v++) if(facing[v].LengthSquared() > 1e-30f) facing[v] = Vector3.Normalize(facing[v]);
        var weld = new int[n];
        var next = new int[n];   // (the first vertices of the sides at one spot, one after the other)
        for(var v = 0; v < n; v++) {
            weld[v] = v;
            next[v] = -1;
            if(spot[v] == v) continue;
            var best = spot[v];
            for(var w = best; w >= 0; w = next[w]) if(Vector3.Dot(facing[v], facing[w]) > Vector3.Dot(facing[v], facing[best])) best = w;
            if(Vector3.Dot(facing[v], facing[best]) > opposite) weld[v] = best;
            else (next[v], next[spot[v]]) = (next[spot[v]], v);
        }
        return weld;
    }

    /// <summary>Which pieces are only the back of two-sided cloth: nearly all their triangles lie on another piece's, wound
    /// the other way. That other piece alone is the cloth. Of two that are each other's back the one wound in goes (the
    /// smaller <paramref name="volume"/>). Null: none.</summary>
    private static bool[]? FindBacks(int[] tri, int[] spot, int[] triPiece, double[] volume) {
        const float nearly = 0.8f;   // (a layer thinned out by itself doesn't meet the other everywhere: 96% on a sleeve)
        var at = new Dictionary<(int, int, int), List<int>>(triPiece.Length);
        var ways = new sbyte[triPiece.Length];
        var keys = new (int, int, int)[triPiece.Length];
        var size = new int[volume.Length];
        for(var t = 0; t < triPiece.Length; t++) {
            int a = spot[tri[t * 3]], b = spot[tri[t * 3 + 1]], c = spot[tri[t * 3 + 2]];
            var (s, x, y) = b < a && b < c ? (b, c, a) : c < a && c < b ? (c, a, b) : (a, b, c);
            ways[t] = (sbyte)(x < y ? 1 : -1);
            keys[t] = (s, Math.Min(x, y), Math.Max(x, y));
            if(!at.TryGetValue(keys[t], out var list)) at[keys[t]] = list = new List<int>(2);
            list.Add(t);
            size[triPiece[t]]++;
        }
        var order = new int[volume.Length];
        for(var p = 0; p < order.Length; p++) order[p] = p;
        Array.Sort((double[])volume.Clone(), order);
        var ofPiece = new List<int>[volume.Length];
        for(var p = 0; p < ofPiece.Length; p++) ofPiece[p] = new List<int>();
        for(var t = 0; t < triPiece.Length; t++) if(at[keys[t]].Count > 1) ofPiece[triPiece[t]].Add(t);
        bool[]? back = null;
        foreach(var p in order) {
            var covered = 0;
            foreach(var t in ofPiece[p])
                foreach(var other in at[keys[t]])
                    if(ways[other] != ways[t] && triPiece[other] != p && back?[triPiece[other]] != true) { covered++; break; }
            if(covered >= nearly * size[p]) (back ??= new bool[volume.Length])[p] = true;
        }
        return back;
    }

    // (a grid of cells as big as the weld distance: a vertex near one before it is in its cell or one next to it)
    internal static int[] WeldAll(Vector3[] rest) {
        var n = rest.Length;
        var weld = new int[n];
        var next = new int[n];
        var cells = new Dictionary<(int, int, int), int>();
        static int Cell(float x) => (int)MathF.Floor(Math.Clamp(x / WeldDistance, -1e9f, 1e9f));
        for(var v = 0; v < n; v++) {
            weld[v] = v;
            next[v] = -1;
            var p = rest[v];
            if(!Finite(p)) continue;
            int cx = Cell(p.X), cy = Cell(p.Y), cz = Cell(p.Z);
            var found = -1;
            for(var dx = -1; dx <= 1 && found < 0; dx++)
                for(var dy = -1; dy <= 1 && found < 0; dy++)
                    for(var dz = -1; dz <= 1 && found < 0; dz++) {
                        if(!cells.TryGetValue((cx + dx, cy + dy, cz + dz), out var w)) continue;
                        for(; w >= 0; w = next[w])
                            if(Vector3.DistanceSquared(rest[w], p) <= WeldDistance * WeldDistance) { found = w; break; }
                    }
            if(found >= 0) { weld[v] = found; continue; }
            next[v] = cells.TryGetValue((cx, cy, cz), out var head) ? head : -1;
            cells[(cx, cy, cz)] = v;
        }
        return weld;
    }

    /// <summary>A triangle's corners at rest.</summary>
    public (Vector3 A, Vector3 B, Vector3 C) Corners(int tri) => (Rest[Tri[tri * 3]], Rest[Tri[tri * 3 + 1]], Rest[Tri[tri * 3 + 2]]);

    /// <summary>The spot at <paramref name="bary"/> (the corners' weights) on a triangle, at rest.</summary>
    public Vector3 RestAt(int tri, Vector3 bary) => Rest[Tri[tri * 3]] * bary.X + Rest[Tri[tri * 3 + 1]] * bary.Y + Rest[Tri[tri * 3 + 2]] * bary.Z;

    /// <summary>The outward facing at <paramref name="bary"/> on a triangle, at rest: its corners' normals blended.</summary>
    public Vector3 NormalAt(int tri, Vector3 bary) {
        var n = Normal[Tri[tri * 3]] * bary.X + Normal[Tri[tri * 3 + 1]] * bary.Y + Normal[Tri[tri * 3 + 2]] * bary.Z;
        return n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : FaceNormal(tri);
    }

    /// <summary>A triangle's own outward facing, at rest.</summary>
    public Vector3 FaceNormal(int tri) {
        var (a, b, c) = Corners(tri);
        var n = Vector3.Cross(b - a, c - a);
        return n.LengthSquared() > 1e-30f ? Vector3.Normalize(n) : Vector3.UnitY;
    }

    /// <summary>A triangle's piece (its first corner's).</summary>
    public int PieceOf(int tri) => Piece[Tri[tri * 3]];

    /// <summary>The corner of a triangle weighted most at <paramref name="bary"/> (a vertex index).</summary>
    public int NearestCorner(int tri, Vector3 bary) =>
        Tri[tri * 3 + (bary.X >= bary.Y && bary.X >= bary.Z ? 0 : bary.Y >= bary.Z ? 1 : 2)];

    /// <summary>The bone a vertex follows most, -1 none.</summary>
    public int MainBone(int vertex) {
        var best = -1;
        var most = 0;
        for(var k = 0; k < Slots; k++) {
            var w = Weights[vertex * Slots + k];
            if(w > most) { most = w; best = Bones[vertex * Slots + k]; }
        }
        return best;
    }

    // the patches: each triangle goes with the bone its corners follow most, in a cube of that bone's rest space
    private void MakePatches(Func<int, (Vector3 At, Quaternion Turn)?> boneRest) {
        var boneCount = 0;
        for(var i = 0; i < Weights.Length; i++) if(Weights[i] > 0) boneCount = Math.Max(boneCount, Bones[i] + 1);
        var restAt = new Vector3[boneCount];
        var undo = new Quaternion[boneCount];
        var known = new bool[boneCount];
        for(var b = 0; b < boneCount; b++) {
            if(boneRest(b) is not { } rest || !Finite(rest.At)) continue;
            var turn = rest.Turn;
            if(!float.IsFinite(turn.X + turn.Y + turn.Z + turn.W) || turn.LengthSquared() < 1e-12f) continue;
            known[b] = true;
            restAt[b] = rest.At;
            undo[b] = Quaternion.Inverse(Quaternion.Normalize(turn));
        }
        Vector3 Local(int bone, Vector3 p) => Vector3.Transform(p - restAt[bone], undo[bone]);
        var weight = new float[boneCount];
        var index = new Dictionary<(int, int, int, int), int>();
        var bones = new List<int>();
        var tris = new List<List<int>>();
        var loose = new List<int>();
        for(var t = 0; t < TriCount; t++) {
            var main = -1;
            var most = 0f;
            for(var pass = 0; pass < 2; pass++)
                for(var k = 0; k < 3; k++) {
                    var v = Tri[t * 3 + k];
                    for(var s = 0; s < Slots; s++) {
                        var w = Weights[v * Slots + s];
                        if(w == 0) continue;
                        var b = Bones[v * Slots + s];
                        if(pass == 0) weight[b] += w;
                        else {
                            if(weight[b] > most) { most = weight[b]; main = b; }
                            weight[b] = 0;
                        }
                    }
                }
            // (each bone's sum is looked at on its first slot in the second pass, then cleared - the first bone of the
            // most wins)
            if(main < 0 || !known[main]) { loose.Add(t); continue; }
            var (a, bb, c) = Corners(t);
            var local = Local(main, (a + bb + c) / 3);
            if(!Finite(local)) { loose.Add(t); continue; }
            var key = (main, (int)MathF.Floor(local.X / PatchSize), (int)MathF.Floor(local.Y / PatchSize), (int)MathF.Floor(local.Z / PatchSize));
            if(!index.TryGetValue(key, out var patch)) { index[key] = patch = bones.Count; bones.Add(main); tris.Add(new List<int>()); }
            tris[patch].Add(t);
        }
        // each patch's vertices (each once), middle and reach
        var seen = new int[Rest.Length];
        Array.Fill(seen, -1);
        var verts = new List<int>();
        Patches = new (int, Vector3, float)[bones.Count];
        PatchTris = new int[bones.Count][];
        PatchVerts = new int[bones.Count][];
        var members = new int[bones.Count];
        for(var p = 0; p < bones.Count; p++) {
            verts.Clear();
            foreach(var t in tris[p])
                for(var k = 0; k < 3; k++) { var v = Tri[t * 3 + k]; if(seen[v] != p) { seen[v] = p; verts.Add(v); } }
            var bone = bones[p];
            var middle = Vector3.Zero;
            foreach(var v in verts) middle += Local(bone, Rest[v]);
            middle /= Math.Max(verts.Count, 1);
            var reach = 0f;
            foreach(var v in verts) reach = MathF.Max(reach, Vector3.Distance(Local(bone, Rest[v]), middle));
            Patches[p] = (bone, middle, reach);
            PatchTris[p] = tris[p].ToArray();
            PatchVerts[p] = verts.ToArray();
            members[p] = verts.Count;
        }
        LooseTris = loose.ToArray();
        verts.Clear();
        foreach(var t in loose)
            for(var k = 0; k < 3; k++) { var v = Tri[t * 3 + k]; if(seen[v] != -2) { seen[v] = -2; verts.Add(v); } }
        LooseVerts = verts.ToArray();
        // each bone's patches, and a ball round all of them
        var ofBone = new List<int>?[boneCount];
        var middles = new Vector3[boneCount];
        var counts = new int[boneCount];
        for(var p = 0; p < Patches.Length; p++) {
            var b = Patches[p].Bone;
            (ofBone[b] ??= new List<int>()).Add(p);
            middles[b] += Patches[p].Local * members[p];
            counts[b] += members[p];
        }
        BonePatches = new int[boneCount][];
        BoneBalls = new (Vector3, float)[boneCount];
        for(var b = 0; b < boneCount; b++) {
            BonePatches[b] = ofBone[b]?.ToArray() ?? Array.Empty<int>();
            if(counts[b] == 0) continue;
            var middle = middles[b] / counts[b];
            var reach = 0f;
            foreach(var p in BonePatches[b]) reach = MathF.Max(reach, Vector3.Distance(Patches[p].Local, middle) + Patches[p].Radius);
            BoneBalls[b] = (middle, reach);
        }
    }

    private static float Cross2(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>
    /// The triangle under <paramref name="at"/> on the screen nearest the camera, of <paramref name="tris"/>. Each vertex's
    /// spot on the screen, its distance from the camera and whether it's on the screen at all are in
    /// <paramref name="screen"/>, <paramref name="depth"/> and <paramref name="ok"/> (by vertex; only the corners of
    /// <paramref name="tris"/> are read). A triangle with a corner not on the screen is passed over, and so is one
    /// <paramref name="opaque"/> says no to (asked only of a triangle that would be the nearest yet). The hit's weights
    /// are the corners' on the screen, its depth blended by them. Allocates nothing.
    /// </summary>
    public bool HitAt(Vector2 at, ReadOnlySpan<int> tris, Vector2[] screen, float[] depth, bool[] ok, Func<int, bool>? opaque,
        out int tri, out Vector3 bary, out float hitDepth) {
        const float edge = 1e-5f;   // (a spot right on an edge between two triangles is in both - never in neither)
        tri = -1;
        bary = default;
        hitDepth = float.MaxValue;
        var count = (uint)TriCount;
        var corners = Tri;
        foreach(var t in tris) {
            if((uint)t >= count) continue;
            int a = corners[t * 3], b = corners[t * 3 + 1], c = corners[t * 3 + 2];
            if(!ok[a] || !ok[b] || !ok[c]) continue;
            Vector2 pa = screen[a], pb = screen[b], pc = screen[c];
            if(at.X < MathF.Min(pa.X, MathF.Min(pb.X, pc.X)) || at.X > MathF.Max(pa.X, MathF.Max(pb.X, pc.X)) ||
               at.Y < MathF.Min(pa.Y, MathF.Min(pb.Y, pc.Y)) || at.Y > MathF.Max(pa.Y, MathF.Max(pb.Y, pc.Y))) continue;
            var size = Cross2(pb - pa, pc - pa);
            if(MathF.Abs(size) < 1e-6f) continue;   // (edge on: nothing to hit)
            var wa = Cross2(pb - at, pc - at) / size;
            var wb = Cross2(pc - at, pa - at) / size;
            var wc = 1 - wa - wb;
            if(wa < -edge || wb < -edge || wc < -edge) continue;
            var d = wa * depth[a] + wb * depth[b] + wc * depth[c];
            if(!(d < hitDepth)) continue;
            if(opaque != null && !opaque(t)) continue;
            tri = t;
            hitDepth = d;
            wa = MathF.Max(wa, 0); wb = MathF.Max(wb, 0); wc = MathF.Max(wc, 0);
            var all = wa + wb + wc;
            bary = new Vector3(wa, wb, wc) / all;
        }
        return tri >= 0;
    }

    /// <summary>The point of <paramref name="tris"/> nearest <paramref name="p"/>, with the corners where they are now
    /// (<paramref name="now"/>, by vertex): the triangle, its corners' weights there and how far it is. Only triangles
    /// <paramref name="take"/> says yes to (all: null). Allocates nothing.</summary>
    public bool Closest(Vector3 p, ReadOnlySpan<int> tris, Vector3[] now, Func<int, bool>? take, out int tri, out Vector3 bary, out float distance) {
        tri = -1;
        bary = default;
        var best = float.MaxValue;
        var reach = float.MaxValue;   // (the nearest yet: a triangle whose box is further off than that is passed over)
        var count = (uint)TriCount;
        var corners = Tri;
        foreach(var t in tris) {
            if((uint)t >= count) continue;
            Vector3 a = now[corners[t * 3]], b = now[corners[t * 3 + 1]], c = now[corners[t * 3 + 2]];
            if(p.X + reach < MathF.Min(a.X, MathF.Min(b.X, c.X)) || p.X - reach > MathF.Max(a.X, MathF.Max(b.X, c.X)) ||
               p.Y + reach < MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) || p.Y - reach > MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) ||
               p.Z + reach < MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) || p.Z - reach > MathF.Max(a.Z, MathF.Max(b.Z, c.Z))) continue;
            var w = ClosestOn(p, a, b, c);
            var d = Vector3.DistanceSquared(p, a * w.X + b * w.Y + c * w.Z);
            if(!(d < best)) continue;
            if(take != null && !take(t)) continue;
            best = d;
            reach = MathF.Sqrt(d);
            tri = t;
            bary = w;
        }
        distance = tri >= 0 ? MathF.Sqrt(best) : float.MaxValue;
        return tri >= 0;
    }

    // (the weights of the point of a triangle nearest p: Ericson, Real-Time Collision Detection 5.1.5)
    private static Vector3 ClosestOn(Vector3 p, Vector3 a, Vector3 b, Vector3 c) {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if(d1 <= 0 && d2 <= 0) return new Vector3(1, 0, 0);
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if(d3 >= 0 && d4 <= d3) return new Vector3(0, 1, 0);
        var vc = d1 * d4 - d3 * d2;
        if(vc <= 0 && d1 >= 0 && d3 <= 0) { var v = d1 / (d1 - d3); return new Vector3(1 - v, v, 0); }
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if(d6 >= 0 && d5 <= d6) return new Vector3(0, 0, 1);
        var vb = d5 * d2 - d1 * d6;
        if(vb <= 0 && d2 >= 0 && d6 <= 0) { var w = d2 / (d2 - d6); return new Vector3(1 - w, 0, w); }
        var va = d3 * d6 - d5 * d4;
        if(va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { var w = (d4 - d3) / (d4 - d3 + (d5 - d6)); return new Vector3(0, 1 - w, w); }
        var all = va + vb + vc;
        if(!(MathF.Abs(all) > 1e-30f)) return new Vector3(1, 0, 0);
        float vv = vb / all, ww = vc / all;
        return new Vector3(1 - vv - ww, vv, ww);
    }

    /// <summary>
    /// The vertices reached from the spot at <paramref name="bary"/> on <paramref name="tri"/> by walking along the
    /// triangles' edges (at rest, over welded vertices) no further than <paramref name="reach"/>, nearest first - one
    /// vertex for each spot (the first at it, <see cref="Weld"/>). A vertex <paramref name="takeVertex"/> says no to is
    /// not walked onto, nor past. The far side of a thin part, or a lining, is only reached round its edge.
    /// <paramref name="vertices"/> is cleared first.
    /// </summary>
    public void Flood(int tri, Vector3 bary, float reach, Func<int, bool>? takeVertex, List<int> vertices) {
        vertices.Clear();
        if(tri < 0 || tri >= TriCount || !(reach >= 0)) return;
        lock(floodLock) {
            var distance = floodDistance ??= new float[Rest.Length];
            var seen = floodSeen ??= new int[Rest.Length];
            if(++floodRound == int.MaxValue) { Array.Clear(seen); floodRound = 1; }
            var round = floodRound;
            var queue = floodQueue;
            queue.Clear();
            void Step(int v, float d) {
                if(d > reach || seen[v] == round && distance[v] <= d) return;
                if(takeVertex != null && !takeVertex(v)) return;
                seen[v] = round;
                distance[v] = d;
                queue.Enqueue(v, d);
            }
            var start = RestAt(tri, bary);
            for(var k = 0; k < 3; k++) { var v = Weld[Tri[tri * 3 + k]]; Step(v, Vector3.Distance(start, Rest[v])); }
            while(queue.TryDequeue(out var v, out var d)) {
                if(d > distance[v]) continue;   // (reached again by a shorter way after this was queued - or already taken)
                distance[v] = -1;
                vertices.Add(v);
                for(var l = linkStart[v]; l < linkStart[v + 1]; l++) {
                    var w = links[l];
                    if(seen[w] == round && distance[w] < 0) continue;
                    Step(w, d + Vector3.Distance(Rest[v], Rest[w]));
                }
            }
        }
    }

    /// <summary>
    /// A flood (<see cref="Flood"/>: nearest first) thinned to at most <paramref name="most"/> vertices, evenly over its
    /// whole reach: every so many taken, from the nearest on - so as much of its far edge is left as of its middle (the
    /// nearest <paramref name="most"/> alone would leave the hand's far side with no skin under it). In place; allocates nothing.
    /// </summary>
    public static void Thin(List<int> vertices, int most) {
        if(most <= 0) { vertices.Clear(); return; }
        if(vertices.Count <= most) return;
        var step = (double)vertices.Count / most;
        var kept = 0;
        for(var k = 0; k < most; k++) vertices[kept++] = vertices[(int)(k * step)];
        vertices.RemoveRange(kept, vertices.Count - kept);
    }

    /// <summary>
    /// Which way a hand landing on a triangle faces, against the surface's outward there: +1 along it, -1 against. A closed
    /// piece's outward is its outside, whatever side of it was clicked (the body: one closed piece, measured). A sheet's
    /// winding says nothing (hair cards, overlays, a lined garment's thin shell: their files' normals agree 70 to 90%), so
    /// it's the side clicked (<paramref name="side"/>, as <c>SurfaceHit.Side</c>: +1 its outside, -1 its inside) - or, with
    /// none (0), the side <paramref name="toward"/> points to from the spot (the way to the shoulder the arm comes from)
    /// against <paramref name="facing"/>, the surface's outward there (as posed, both in one space).
    /// </summary>
    public int LandingSign(int tri, int side, Vector3 facing, Vector3 toward) {
        var piece = (uint)tri < (uint)TriCount ? PieceOf(tri) : -1;
        if(piece < 0 || piece >= Sheet.Length || !Sheet[piece]) return 1;
        if(side != 0) return side > 0 ? 1 : -1;
        return Vector3.Dot(facing, toward) < 0 ? -1 : 1;
    }

    /// <summary>
    /// A landing the arm can't reach (too near its shoulder): of the spots round it - <paramref name="along"/> how far each
    /// is from it along the surface (the landing itself first, at 0), <paramref name="fromShoulder"/> how far from the
    /// shoulder - the nearest one <paramref name="reaches"/> says yes to. The landing's own first; then ring by ring,
    /// <paramref name="ring"/> wide, out to <paramref name="most"/>, in each the spot furthest from the shoulder (the one
    /// likeliest to reach, a tie the first) - one test a ring, so at most 1 + most / ring (<paramref name="tests"/>: how many
    /// were). -1: none does. The same spots give the same answer.
    /// </summary>
    public static int NearestReached(ReadOnlySpan<float> along, ReadOnlySpan<float> fromShoulder, float ring, float most, Func<int, bool> reaches, out int tests) {
        tests = 0;
        if(along.Length == 0 || along.Length != fromShoulder.Length || !(ring > 0)) return -1;
        tests++;
        if(reaches(0)) return 0;
        var rings = (int)MathF.Ceiling(most / ring);
        for(var k = 1; k <= rings; k++) {
            float low = (k - 1) * ring, high = MathF.Min(k * ring, most);
            var best = -1;
            for(var i = 1; i < along.Length; i++) {
                if(!(along[i] > low && along[i] <= high)) continue;
                if(best < 0 || fromShoulder[i] > fromShoulder[best]) best = i;
            }
            if(best < 0) continue;
            tests++;
            if(reaches(best)) return best;
        }
        return -1;
    }

    /// <summary>About how much memory the surface holds (bytes).</summary>
    public long Bytes {
        get {
            long bytes = Rest.Length * 24L + Bones.Length * 2L + Weights.Length + Kind.Length * 3L + OwnSkin.Length +
                         (Model.Length + Point.Length + Weld.Length + FirstTri.Length + Piece.Length) * 4L +
                         Tri.Length * 4L + Sign.Length + Sheet.Length +
                         Patches.Length * 24L + BoneBalls.Length * 16L + (LooseTris.Length + LooseVerts.Length) * 4L +
                         (linkStart.Length + links.Length) * 4L;
            foreach(var list in PatchTris) bytes += 24 + list.Length * 4L;
            foreach(var list in PatchVerts) bytes += 24 + list.Length * 4L;
            foreach(var list in BonePatches) bytes += 24 + list.Length * 4L;
            if(floodDistance != null) bytes += floodDistance.Length * 8L;
            return bytes;
        }
    }
}

/// <summary>
/// Seating a hand on the skin round it (D8's second half, D19): a few points of the palm's skin (the heel of the hand, the
/// four finger bases) against the skin's points round the hand - their spots and outward facings, the hand's model space.
/// The hand is tilted onto the skin first (a hand resting on it lies along it: the skin under a palm on the back or the
/// waist slopes some 10 degrees off the spot's own facing), then lifted for what's left - so it bridges a hollow (the small
/// of the back) instead of sinking its heel and fingers into the rims. No triangles: the skin round the hand is dense
/// enough (some 450 points over 16 cm).
/// </summary>
internal static class HandSeat {
    private const int Nearest = 4;   // (a sample's height: from this many of the skin's points nearest it)
    private const float Spread = 0.05f;   // (the samples with skin near: spread over the palm this well at least, for a plane - see Seat)

    /// <summary>How far <paramref name="p"/> is out of the skin (below 0: inside it), from the skin's points within
    /// <paramref name="reach"/> of it - each one's height along its own facing, the nearest counting most. NaN: none that near.</summary>
    public static float HeightAbove(ReadOnlySpan<Vector3> at, ReadOnlySpan<Vector3> facing, Vector3 p, float reach) {
        Span<int> best = stackalloc int[Nearest];
        Span<float> bestD = stackalloc float[Nearest];
        var found = 0;
        var most = reach * reach;
        // (written out by component: a Debug build calls each Vector3 operator, and this runs some 2000 times a hand)
        var length = Math.Min(at.Length, facing.Length);
        for(var i = 0; i < length; i++) {
            var q = at[i];
            float dx = p.X - q.X, dy = p.Y - q.Y, dz = p.Z - q.Z;
            var d2 = dx * dx + dy * dy + dz * dz;
            if(d2 >= most) continue;
            // (kept nearest first; all kept: it takes the furthest one's place - nearer than that, as `most` says)
            var k = found < Nearest ? found++ : Nearest - 1;
            while(k > 0 && bestD[k - 1] > d2) { best[k] = best[k - 1]; bestD[k] = bestD[k - 1]; k--; }
            best[k] = i;
            bestD[k] = d2;
            if(found == Nearest) most = bestD[Nearest - 1];
        }
        if(found == 0) return float.NaN;
        float sum = 0, weights = 0;
        for(var k = 0; k < found; k++) {
            var i = best[k];
            var w = 1 / (MathF.Sqrt(bestD[k]) + reach * 0.1f);
            sum += w * Vector3.Dot(p - at[i], facing[i]);
            weights += w;
        }
        return sum / weights;
    }

    /// <summary>The hand's frame from its palm's facing (toward the skin) and its fingers' way: <paramref name="along"/> the
    /// fingers (flat to the palm), <paramref name="face"/> the facing, <paramref name="across"/> = face x along.</summary>
    public static void Frame(Vector3 palmFace, Vector3 fingers, out Vector3 along, out Vector3 face, out Vector3 across) {
        face = Unit(palmFace, -Vector3.UnitY);
        along = Unit(fingers - face * Vector3.Dot(fingers, face), Unit(Vector3.Cross(face, Vector3.UnitX), Vector3.UnitZ));
        across = Vector3.Cross(face, along);
    }

    /// <summary>A sample of the palm's skin: <paramref name="offset"/> (along the fingers, along the facing, across - from
    /// the palm's middle on its bones) in the frame (Frame), <paramref name="grow"/> as big, <paramref name="depth"/> off the
    /// bones toward the skin.</summary>
    public static Vector3 Place(Vector3 palm, Vector3 along, Vector3 face, Vector3 across, Vector3 offset, float grow, float depth) =>
        palm + (along * offset.X + face * offset.Y + across * offset.Z) * grow + face * depth;

    /// <summary>A hand tilted onto skin sloping by <paramref name="slope"/> under it (Seat's): its facing and fingers' way
    /// turned so its palm's outward is the skin's - about the palm's middle, which stays where it is.</summary>
    public static void Turned(Vector3 palmFace, Vector3 fingers, Vector2 slope, out Vector3 faceTurned, out Vector3 fingersTurned) {
        if(slope.LengthSquared() < 1e-12f) { (faceTurned, fingersTurned) = (palmFace, fingers); return; }
        Frame(palmFace, fingers, out var along, out var face, out var across);
        var turn = TurnOf(along, face, across, slope);
        faceTurned = Vector3.Transform(palmFace, turn);
        fingersTurned = Vector3.Transform(fingers, turn);
    }

    // (the palm's outward, -face, turned to the skin's under it: its slope's sines along the fingers and across are that
    // outward's parts along them - so the far end of an axis sloping up comes down onto the skin)
    private static Quaternion TurnOf(Vector3 along, Vector3 face, Vector3 across, Vector2 slope) {
        var up = -face;
        var level = MathF.Sqrt(MathF.Max(0, 1 - slope.X * slope.X - slope.Y * slope.Y));
        var upThere = Unit(along * slope.X + up * level + across * slope.Y, up);
        var axis = Vector3.Cross(up, upThere);
        var sin = axis.Length();
        if(sin < 1e-7f) return Quaternion.Identity;
        return Quaternion.CreateFromAxisAngle(axis / sin, MathF.Atan2(sin, Vector3.Dot(up, upThere)));
    }

    /// <summary>
    /// Seats a hand on the skin. Its samples (<paramref name="offsets"/>, placed round <paramref name="palm"/> as Place does,
    /// in the frame of <paramref name="palmFace"/> and <paramref name="fingers"/>) are tilted onto the skin first: the
    /// least-squares plane of their heights over the palm (h = a + b along + c across - over a flat patch b and c are the
    /// sines of its slope) made level, turned about the palm's middle, <paramref name="tiltMost"/> (radians) at most - that
    /// slope (b, c) is <paramref name="slope"/>, as Turned takes it. Fewer than three with skin near, or not spread over the
    /// palm (in a line - the four finger bases alone): not tilted. Then lifted along <paramref name="way"/> till none is
    /// inside it (Lift, <paramref name="most"/> at most): returned. <paramref name="reach"/>: how far round a sample the skin
    /// is looked for. <paramref name="tiltFrom"/>: only a hand that would sink is tilted - in full with its deepest sample
    /// this far inside the skin as posed, less the less it is, not at all with none inside (a hand that fits as it's aimed,
    /// on a dome, a cheek, stays as aimed); 0: always in full.
    /// </summary>
    public static float Seat(ReadOnlySpan<Vector3> at, ReadOnlySpan<Vector3> facing, Vector3 palm, Vector3 palmFace, Vector3 fingers, ReadOnlySpan<Vector3> offsets,
        float grow, float depth, Vector3 way, float reach, float tiltMost, float most, out Vector2 slope, float tiltFrom = 0) {
        slope = Vector2.Zero;
        var lowest = 0f;
        var count = Math.Min(offsets.Length, 8);
        Frame(palmFace, fingers, out var along, out var face, out var across);
        Span<Vector3> placed = stackalloc Vector3[count];
        Span<float> x = stackalloc float[count], z = stackalloc float[count], h = stackalloc float[count];
        var n = 0;
        float mx = 0, mz = 0, mh = 0;
        for(var k = 0; k < count; k++) {
            placed[k] = Place(palm, along, face, across, offsets[k], grow, depth);
            var height = HeightAbove(at, facing, placed[k], reach);
            if(!float.IsFinite(height)) continue;
            if(height < lowest) lowest = height;
            var off = placed[k] - palm;
            (x[n], z[n], h[n]) = (Vector3.Dot(off, along), Vector3.Dot(off, across), height);
            (mx, mz, mh) = (mx + x[n], mz + z[n], mh + h[n]);
            n++;
        }
        if(n >= 3) {
            (mx, mz, mh) = (mx / n, mz / n, mh / n);
            float xx = 0, xz = 0, zz = 0, xh = 0, zh = 0;
            for(var k = 0; k < n; k++) {
                float u = x[k] - mx, w = z[k] - mz, d = h[k] - mh;
                xx += u * u; xz += u * w; zz += w * w; xh += u * d; zh += w * d;
            }
            var det = xx * zz - xz * xz;
            // (det / (xx + zz)^2: about the narrow way's spread against the wide way's - 0 for samples in a line; the five
            // 0.19, the four finger bases alone (a shallow arc) about 0.01)
            if(det > Spread * (xx + zz) * (xx + zz) && det > 1e-20f) {
                slope = new Vector2((xh * zz - zh * xz) / det, (zh * xx - xh * xz) / det);
                var sinMost = MathF.Sin(Math.Clamp(tiltMost, 0, MathF.PI / 2));
                var steep = slope.Length();
                if(!float.IsFinite(steep)) slope = Vector2.Zero;
                else if(steep > sinMost) slope *= sinMost / steep;
                if(tiltFrom > 0) slope *= Math.Clamp(-lowest / tiltFrom, 0, 1);
            }
        }
        if(slope != Vector2.Zero) {
            var turn = TurnOf(along, face, across, slope);
            for(var k = 0; k < count; k++) placed[k] = palm + Vector3.Transform(placed[k] - palm, turn);
        }
        return Lift(at, facing, placed, way, reach, most);
    }

    private static Vector3 Unit(Vector3 v, Vector3 fallback) {
        var l = v.Length();
        return l > 1e-8f && float.IsFinite(l) ? v / l : fallback;
    }

    /// <summary>How far to lift a hand along <paramref name="way"/> (its palm's outward) so none of <paramref name="samples"/>
    /// (points of its palm's skin, as posed) is inside the skin: the deepest one's depth, taken again from where that puts
    /// them (a groove's sides slope - a few rounds), <paramref name="most"/> at most. <paramref name="reach"/>: how far round
    /// a sample the skin is looked for (one with none that near counts as out of it).</summary>
    public static float Lift(ReadOnlySpan<Vector3> at, ReadOnlySpan<Vector3> facing, ReadOnlySpan<Vector3> samples, Vector3 way, float reach, float most) {
        // (first, for each sample, the skin's points that can be near it however far it's lifted - within reach of the way it
        // goes up: a few dozen of the 450, so the rounds after look through those only. More than room for: all of them)
        const int Room = 64;
        var count = Math.Min(samples.Length, 8);
        Span<Vector3> nearAt = stackalloc Vector3[8 * Room];
        Span<Vector3> nearFacing = stackalloc Vector3[8 * Room];
        Span<int> found = stackalloc int[8];
        found.Clear();
        var reach2 = reach * reach;
        var length = Math.Min(at.Length, facing.Length);
        float wx = way.X, wy = way.Y, wz = way.Z;
        for(var k = 0; k < count; k++) {
            var s = samples[k];
            float sx = s.X, sy = s.Y, sz = s.Z;
            var n = 0;
            for(var i = 0; i < length && n <= Room; i++) {
                var q = at[i];
                float ox = q.X - sx, oy = q.Y - sy, oz = q.Z - sz;
                var t = ox * wx + oy * wy + oz * wz;
                t = t < 0 ? 0 : t > most ? most : t;
                float dx = ox - wx * t, dy = oy - wy * t, dz = oz - wz * t;
                if(dx * dx + dy * dy + dz * dz >= reach2) continue;
                if(n < Room) { nearAt[k * Room + n] = q; nearFacing[k * Room + n] = facing[i]; }
                n++;
            }
            found[k] = n;
        }
        float HeightOf(int k, Vector3 p, ReadOnlySpan<Vector3> allAt, ReadOnlySpan<Vector3> allFacing, Span<Vector3> someAt, Span<Vector3> someFacing, Span<int> some) =>
            some[k] > Room ? HeightAbove(allAt, allFacing, p, reach) : HeightAbove(someAt.Slice(k * Room, some[k]), someFacing.Slice(k * Room, some[k]), p, reach);
        var lift = 0f;
        for(var round = 0; round < 4; round++) {
            var deepest = 0f;
            for(var k = 0; k < samples.Length; k++) {
                var p = samples[k] + way * lift;
                var h = k < count ? HeightOf(k, p, at, facing, nearAt, nearFacing, found) : HeightAbove(at, facing, p, reach);
                if(float.IsFinite(h) && -h > deepest) deepest = -h;
            }
            if(deepest <= 1e-4f || lift >= most) break;
            lift = MathF.Min(most, lift + deepest);
        }
        return lift;
    }
}

/// <summary>A capsule round the skin following a bone: its ends in the bone's own rest space, its radius (model units).</summary>
internal readonly record struct BoneCapsule(int Bone, Vector3 A, Vector3 B, float Radius);

/// <summary>How well a capsule fits its skin (BodyCapsules.Fit): over the directions round its line that count, the 10th, 50th
/// and 90th percentile of how far the outermost skin is out past the capsule's surface (m; below 0 the capsule stands out of
/// the skin there).</summary>
internal readonly record struct CapsuleFit(float P10, float P50, float P90);

/// <summary>Capsules fitted to a body's surface, one a bone (two side by side for the spine and three for the pelvis, which
/// are wider than deep), for the arms' model to keep out of.</summary>
internal static class BodyCapsules {
    public const int Fewest = 40;   // (a bone with fewer vertices of its own gets none - a half of a split one, half that)
    private static readonly string[] SideBySide = { "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c" };
    private const float MergeWithin = 0.03f;   // (m: two halves whose lines are closer than this are one capsule)
    private const int Round = 16;              // (the envelope's bins round a capsule's line)
    private const float Slice = 0.025f;        // (m: and along it)
    // (a capsule's radius: this percentile of its envelope - inside the skin in most directions, the skin a few cm out of it
    // in the rest; at the 40th the pelvis's middle one stood 2.2 cm out of the crotch in a tenth of them, on a test body)
    private const float RadiusAt = 0.35f;

    /// <summary>
    /// The capsules of a surface. Per bone: the vertices that follow it most (its own skin, if it has any; else all);
    /// the axis the way to its child at rest (<paramref name="childAt"/>: the child's rest position, model space; null:
    /// the way the vertices spread most); the segment from the 5th to the 95th percentile along it, pulled in by the radius
    /// at each end (a bone shorter than four radii by a quarter of its length: see FitOne). The axis runs through the
    /// middle of the vertices' spread across it (5th to 95th percentile) - for a half of the pelvis or the spine, the
    /// depth's half in from its outer side, so the two round ends fill a body wider than deep (the pelvis a third between
    /// them; two whose lines are within MergeWithin one). The radius is fitted to the outer skin only (see FitOne).
    /// <paramref name="countsFor"/>: per bone, the bone its vertices count for (a limb's helper bones: its limb's; null, or
    /// a bone past its end: each its own). <paramref name="fits"/>: how well each capsule fits its skin, in the same order.
    /// </summary>
    public static BoneCapsule[] Fit(SurfaceMesh mesh, IReadOnlyList<string> boneNames, Func<int, (Vector3 At, Quaternion Turn)?> boneRest,
        Func<int, Vector3?> childAt, IReadOnlyList<int>? countsFor = null, List<CapsuleFit>? fits = null) {
        var bones = mesh.BonePatches.Length;
        if(countsFor != null) foreach(var to in countsFor) bones = Math.Max(bones, to + 1);
        var all = new List<int>?[bones];
        var own = new List<int>?[bones];
        for(var v = 0; v < mesh.Rest.Length; v++) {
            if(mesh.Weld[v] != v || mesh.FirstTri[v] < 0) continue;   // (each spot of the surface once)
            var bone = mesh.MainBone(v);
            if(countsFor != null && bone >= 0 && bone < countsFor.Count && countsFor[bone] >= 0) bone = countsFor[bone];
            if(bone < 0 || bone >= bones) continue;
            (all[bone] ??= new List<int>()).Add(v);
            if(mesh.OwnSkin[v]) (own[bone] ??= new List<int>()).Add(v);
        }
        var made = new List<(BoneCapsule Capsule, CapsuleFit Fit)>();
        var points = new List<Vector3>();
        for(var bone = 0; bone < bones; bone++) {
            var list = own[bone] is { Count: > 0 } ? own[bone]! : all[bone];
            if(list == null || list.Count < Fewest || boneRest(bone) is not { } rest) continue;
            var undo = Quaternion.Inverse(Quaternion.Normalize(rest.Turn));
            points.Clear();
            foreach(var v in list) points.Add(mesh.Rest[v]);
            var axis = childAt(bone) is { } child && Vector3.Distance(child, rest.At) > 0.001f ? Vector3.Normalize(child - rest.At) : Spread(points);
            // (across: the body's left and right, square to the axis)
            var across = Vector3.UnitX - axis * Vector3.Dot(Vector3.UnitX, axis);
            if(across.LengthSquared() < 0.01f) across = Vector3.UnitZ - axis * Vector3.Dot(Vector3.UnitZ, axis);
            across = Vector3.Normalize(across);
            var name = bone < boneNames.Count ? boneNames[bone] : "";
            if(Array.IndexOf(SideBySide, name) >= 0) {
                for(var side = -1; side <= 1; side += 2) {
                    var half = new List<Vector3>();
                    foreach(var p in points) if(Vector3.Dot(p - rest.At, across) >= 0 == side > 0) half.Add(p);
                    if(half.Count >= Fewest / 2) made.Add(FitOne(bone, half, rest.At, undo, axis, across, side));
                }
                if(made.Count < 2 || made[^1].Capsule.Bone != bone || made[^2].Capsule.Bone != bone) continue;
                var turn = Quaternion.Normalize(rest.Turn);
                float Line(BoneCapsule c) => Vector3.Dot(Vector3.Transform(c.A, turn), across);
                float left = Line(made[^2].Capsule), right = Line(made[^1].Capsule);
                // (two whose lines are this near are one: one round both stands hardly further out of the skin - and each
                // the arm's model tests costs, measured 2026-12-20)
                if(right - left < MergeWithin) {
                    made.RemoveRange(made.Count - 2, 2);
                    made.Add(FitOne(bone, points, rest.At, undo, axis, across, 0));
                    continue;
                }
                // (the pelvis a third between them, on the skin between their lines, fitted to the front and back only:
                // the belly and the butt are out past the two round ends in the middle - with two, a fifth of the pelvis's
                // skin was 3 to 6 cm out of them, measured 2026-12-20 on a test body)
                if(name == "j_kosi") {
                    var middle = new List<Vector3>();
                    foreach(var p in points) {
                        var a = Vector3.Dot(p - rest.At, across);
                        if(a > left && a < right) middle.Add(p);
                    }
                    if(middle.Count >= Fewest / 2) made.Add(FitOne(bone, middle, rest.At, undo, axis, across, 0, frontAndBack: true));
                }
            } else made.Add(FitOne(bone, points, rest.At, undo, axis, across, 0));
        }
        var capsules = new BoneCapsule[made.Count];
        for(var i = 0; i < made.Count; i++) {
            capsules[i] = made[i].Capsule;
            fits?.Add(made[i].Fit);
        }
        return capsules;
    }

    /// <summary>
    /// One capsule round <paramref name="points"/>. The radius is fitted to the outer skin: the envelope round its line -
    /// in bins round it (Round) and along it (Slice), each the furthest of its vertices from the segment - and the radius
    /// RadiusAt of the bins that count: a half's, not those facing the midline (the other half is there, and the cut down
    /// the middle); <paramref name="frontAndBack"/> (the pelvis's middle one), only those facing front and back. Skin
    /// inside the body is never the furthest out in any direction, so it's left out: fitted to all the vertices, a
    /// body's crotch, what a body mod models inside it, the butt's cleft and the spine's groove counted as skin (kept
    /// inside them, the pelvis's capsules came out balls of 3.7 cm, the skin up to 15 cm out of them: measured in game
    /// 2026-12-20). <paramref name="side"/>: a half's (-1 / +1, the line its depth's half in from its outer side) or 0.
    /// </summary>
    private static (BoneCapsule, CapsuleFit) FitOne(int bone, List<Vector3> points, Vector3 at, Quaternion undo, Vector3 axis, Vector3 across, int side,
        bool frontAndBack = false) {
        var deep = Vector3.Cross(axis, across);
        var n = points.Count;
        float[] along = new float[n], side1 = new float[n], side2 = new float[n];
        for(var i = 0; i < n; i++) {
            var d = points[i] - at;
            along[i] = Vector3.Dot(d, axis);
            side1[i] = Vector3.Dot(d, across);
            side2[i] = Vector3.Dot(d, deep);
        }
        float acrossLow = Percentile(side1, 0.05f), acrossHigh = Percentile(side1, 0.95f);
        float deepLow = Percentile(side2, 0.05f), deepHigh = Percentile(side2, 0.95f);
        var deepMid = (deepLow + deepHigh) / 2;
        var depth = (deepHigh - deepLow) / 2;
        var acrossMid = side > 0 ? MathF.Max(acrossHigh - depth, 0) : side < 0 ? MathF.Min(acrossLow + depth, 0) : (acrossLow + acrossHigh) / 2;
        bool Counts(int k) {
            var way = (k + 0.5f) * 2 * MathF.PI / Round;
            return frontAndBack ? MathF.Abs(MathF.Sin(way)) > 0.7f : side * MathF.Cos(way) >= -0.5f;
        }
        float low = Percentile(along, 0.05f), high = Percentile(along, 0.95f);
        var radius = Percentile(Envelope(along, side1, side2, acrossMid, deepMid, low, high, Counts), RadiusAt);
        // (pulled in by the radius, the round ends end where the skin does - but a bone shorter than four radii (the
        // spine's, the neck's, the pelvis's: wider than long) only by a quarter of its length, so half of it stays a
        // segment and its round ends reach into the next bone's: pulled in by the radius each was a ball (measured
        // 2026-12-20), and between two balls up the spine the skin is a few centimetres out of both)
        var pull = MathF.Min(radius, MathF.Max(high - low, 0) / 4);
        low += pull;
        high -= pull;
        if(low > high) low = high = (low + high) / 2;
        // (and again round the segment it ends up with: past its ends the skin is measured from them)
        var envelope = Envelope(along, side1, side2, acrossMid, deepMid, low, high, Counts);
        radius = Percentile(envelope, RadiusAt);
        for(var i = 0; i < envelope.Length; i++) envelope[i] -= radius;
        var fit = new CapsuleFit(Percentile(envelope, 0.1f), Percentile(envelope, 0.5f), Percentile(envelope, 0.9f));
        var line = at + across * acrossMid + deep * deepMid;
        return (new BoneCapsule(bone, Vector3.Transform(line + axis * low - at, undo), Vector3.Transform(line + axis * high - at, undo), radius), fit);
    }

    // the outer skin round a line (at acrossMid, deepMid across it) from low to high along it: per bin round it and slice
    // along it, the furthest of the vertices in it from that segment - the bins that count, any with vertices in them
    // (none counting: all of them)
    private static float[] Envelope(float[] along, float[] side1, float[] side2, float acrossMid, float deepMid, float low, float high, Func<int, bool> counts) {
        var first = float.MaxValue;
        foreach(var a in along) first = MathF.Min(first, a);
        var bins = new Dictionary<int, float>();
        for(var i = 0; i < along.Length; i++) {
            float x = side1[i] - acrossMid, y = side2[i] - deepMid;
            var way = MathF.Atan2(y, x);
            if(way < 0) way += 2 * MathF.PI;
            var k = Math.Min((int)(way / (2 * MathF.PI) * Round), Round - 1);
            var past = along[i] - Math.Clamp(along[i], low, high);
            var far = MathF.Sqrt(past * past + x * x + y * y);
            var key = (int)((along[i] - first) / Slice) * Round + k;
            bins[key] = bins.TryGetValue(key, out var was) ? MathF.Max(was, far) : far;
        }
        var counted = new List<float>();
        foreach(var (key, far) in bins) if(counts(key % Round)) counted.Add(far);
        if(counted.Count == 0) counted.AddRange(bins.Values);
        return counted.ToArray();
    }

    private static float Percentile(float[] values, float q) {
        var sorted = (float[])values.Clone();
        Array.Sort(sorted);
        return sorted[Math.Clamp((int)MathF.Round(q * (sorted.Length - 1)), 0, sorted.Length - 1)];
    }

    // the way a set of points spreads most (the covariance's largest axis, by power iteration)
    private static Vector3 Spread(List<Vector3> points) {
        var mean = Vector3.Zero;
        foreach(var p in points) mean += p;
        mean /= points.Count;
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach(var p in points) {
            var d = p - mean;
            xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z; yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
        }
        var way = xx >= yy && xx >= zz ? Vector3.UnitX : yy >= zz ? Vector3.UnitY : Vector3.UnitZ;
        for(var k = 0; k < 32; k++) {
            var next = new Vector3(xx * way.X + xy * way.Y + xz * way.Z, xy * way.X + yy * way.Y + yz * way.Z, xz * way.X + yz * way.Y + zz * way.Z);
            if(next.LengthSquared() < 1e-30f) break;
            way = Vector3.Normalize(next);
        }
        return way;
    }

    /// <summary>How far <paramref name="p"/> is outside the nearest of the capsules (posed: in one space with it): above 0
    /// outside, below inside. float.MaxValue with none.</summary>
    public static float Gap(Vector3 p, ReadOnlySpan<(Vector3 A, Vector3 B, float R)> posed) {
        var gap = float.MaxValue;
        foreach(var c in posed) {
            var ab = c.B - c.A;
            var l = ab.LengthSquared();
            var t = l < 1e-12f ? 0 : Math.Clamp(Vector3.Dot(p - c.A, ab) / l, 0, 1);
            gap = MathF.Min(gap, Vector3.Distance(p, c.A + ab * t) - c.R);
        }
        return gap;
    }
}
