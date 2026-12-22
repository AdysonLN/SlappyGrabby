using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

// The skin's surface (source/SkinSurface.cs) run on meshes made here: capsules standing in for a torso and an arm, the
// torso wound inside out, the torso with a saddle pressed into its back, a shirt and a lined garment round it, and a
// torso of two meshes meeting at a seam. Each is made as exported meshes are: the wrap's seam and each pole are copies of
// one vertex per column, so the welding has something to do. Made in code on purpose: a dump of a real body would put a
// body mod's geometry in the repo. No game needed.
internal static class Program {
    private const float TorsoR = 0.13f, TorsoLow = -0.25f, TorsoHigh = 0.25f;
    private const float ArmX = 0.25f, ArmR = 0.04f, ArmLow = -0.15f, ArmHigh = 0.15f;
    // bones: 0 the torso's (at its low end), 1 the arm's (at its top) - both turned, so the capsules have to be in their
    // own space to come out right
    private static readonly (Vector3 At, Quaternion Turn)[] BoneRest = {
        (new(0, TorsoLow, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f)),
        (new(ArmX, ArmHigh, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1.2f)),
    };
    private static readonly Vector3[] ChildAt = { new(0, TorsoHigh, 0), new(ArmX, ArmLow, 0) };

    private static int failed;

    private static void Check(bool ok, string what) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if(!ok) failed++;
    }

    private static int Main() {
        Orientation();
        TwoSided();
        Hits();
        Nearest();
        Floods();
        Landings();
        Capsules();
        Seating();
        HandWays();
        PelvisFit();
        Decimation();
        NoKindBand();
        Cost();
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ---- the meshes

    /// <summary>A capsule's outline, bottom to top: (height, radius) of each ring, a pole at each end.</summary>
    private static List<(float Y, float R)> CapsuleRings(float low, float high, float r, int caps, int mid) {
        var rings = new List<(float, float)>();
        for(var k = 0; k <= caps; k++) { var a = -MathF.PI / 2 + k * MathF.PI / 2 / caps; rings.Add((low + r * MathF.Sin(a), r * MathF.Cos(a))); }
        for(var k = 1; k < mid; k++) rings.Add((low + (high - low) * k / mid, r));
        for(var k = 0; k <= caps; k++) { var a = k * MathF.PI / 2 / caps; rings.Add((high + r * MathF.Sin(a), r * MathF.Cos(a))); }
        return rings;
    }

    private sealed class Maker {
        public readonly SurfaceSource Source = new();

        /// <summary>A surface turned round a line upright through <paramref name="centre"/>: each ring <paramref name="cols"/>
        /// columns and one more (a copy of the first, as a UV seam has), wound outward (bottom to top, round from the
        /// front to the left) unless <paramref name="inward"/>. <paramref name="wide"/>: stretched sideways;
        /// <paramref name="pressed"/>: how far in each spot is pushed (round the line from the front, height).
        /// <paramref name="copies"/> off: no copies at all - the wrap closes on its first column, a pole is one vertex.
        /// <paramref name="boneAt"/>: each ring's bone by its height (null: <paramref name="bone"/> for all).</summary>
        public void Revolve(List<(float Y, float R)> rings, Vector3 centre, int cols, int model, ushort bone, bool inward = false, float wide = 1,
            Func<float, float, float>? pressed = null, bool copies = true, Func<float, ushort>? boneAt = null) {
            ushort[] bones = { bone };
            byte[] weights = { 255 };
            var ids = new int[rings.Count, cols + 1];
            for(var i = 0; i < rings.Count; i++) {
                var (y, r) = rings[i];
                bones[0] = boneAt?.Invoke(y) ?? bone;
                for(var j = 0; j <= cols; j++) {
                    if(!copies && (j == cols || r < 1e-5f && j > 0)) { ids[i, j] = ids[i, j == cols ? 0 : j - 1]; continue; }
                    var u = 2 * MathF.PI * j / cols;
                    var radius = r - (pressed?.Invoke(u, y) ?? 0);
                    ids[i, j] = Source.AddVertex(centre + new Vector3(MathF.Sin(u) * radius * wide, y, MathF.Cos(u) * radius), bones, weights, 0, 0, 255, true, model, -1);
                }
            }
            void Tri(int a, int b, int c) { if(a != b && b != c && c != a) Source.AddTri(a, b, c); }
            for(var i = 0; i + 1 < rings.Count; i++)
                for(var j = 0; j < cols; j++) {
                    if(inward) {
                        Tri(ids[i, j], ids[i + 1, j], ids[i, j + 1]);
                        Tri(ids[i, j + 1], ids[i + 1, j], ids[i + 1, j + 1]);
                    } else {
                        Tri(ids[i, j], ids[i, j + 1], ids[i + 1, j]);
                        Tri(ids[i, j + 1], ids[i + 1, j + 1], ids[i + 1, j]);
                    }
                }
        }

        /// <summary>A tube through rings of points (<paramref name="at"/>: ring, column; bottom to top, each ring round the
        /// same way), closed round by a copy of the first column, open at both ends; each vertex's bone by where it is.</summary>
        public void Tube(int rings, int cols, Func<int, int, Vector3> at, int model, Func<Vector3, ushort> boneAt) {
            byte[] weights = { 255 };
            var ids = new int[rings, cols + 1];
            for(var i = 0; i < rings; i++)
                for(var j = 0; j <= cols; j++) {
                    var p = at(i, j % cols);
                    ids[i, j] = Source.AddVertex(p, new[] { boneAt(p) }, weights, 0, 0, 255, true, model, -1);
                }
            for(var i = 0; i + 1 < rings; i++)
                for(var j = 0; j < cols; j++) {
                    Source.AddTri(ids[i, j], ids[i, j + 1], ids[i + 1, j]);
                    Source.AddTri(ids[i, j + 1], ids[i + 1, j + 1], ids[i + 1, j]);
                }
        }

        public SurfaceMesh Build() => SurfaceMesh.Build(Source, b => b < BoneRest.Length ? BoneRest[b] : null);
    }

    private static List<(float Y, float R)> TorsoRings() => CapsuleRings(TorsoLow, TorsoHigh, TorsoR, 8, 16);

    // 1. a torso, and an arm beside it
    private static SurfaceSource TorsoAndArmSource() {
        var maker = new Maker();
        maker.Revolve(TorsoRings(), Vector3.Zero, 32, 0, 0);
        maker.Revolve(CapsuleRings(ArmLow, ArmHigh, ArmR, 4, 10), new Vector3(ArmX, 0, 0), 16, 1, 1);
        return maker.Source;
    }

    private static SurfaceMesh TorsoAndArm() => SurfaceMesh.Build(TorsoAndArmSource(), b => b < BoneRest.Length ? BoneRest[b] : null);

    // 2. the torso wound inside out
    private static SurfaceMesh InsideOut() {
        var maker = new Maker();
        maker.Revolve(TorsoRings(), Vector3.Zero, 32, 0, 0, inward: true);
        return maker.Build();
    }

    // 3. a saddle pressed into the torso's back: hollow across, bulging up and down at its middle, a pit above and below
    private static float Saddle(float u, float y) {
        var s = TorsoR * (u - MathF.PI);
        var q = y / 0.15f * (y / 0.15f);
        return 0.03f * MathF.Exp(-(s / 0.05f) * (s / 0.05f)) * (1 + 2 * q) * MathF.Exp(-q);
    }

    private static SurfaceMesh Hollow() {
        var maker = new Maker();
        maker.Revolve(CapsuleRings(TorsoLow, TorsoHigh, TorsoR, 8, 24), Vector3.Zero, 64, 0, 0, pressed: Saddle);
        return maker.Build();
    }

    // 4. the torso in a shirt 5 mm off it (an open tube, wound inward) and a lined skirt below that (a thin closed shell:
    //    outside, lining and the rims between, wound inward as well)
    private const float ShirtR = TorsoR + 0.005f, SkirtOut = 0.145f, SkirtIn = 0.14f, SkirtLow = -0.25f, SkirtHigh = -0.03f;

    private static SurfaceMesh Dressed() {
        var maker = new Maker();
        maker.Revolve(TorsoRings(), Vector3.Zero, 32, 0, 0);
        var shirt = new List<(float, float)>();
        for(var k = 0; k <= 10; k++) shirt.Add((0.025f * k, ShirtR));
        maker.Revolve(shirt, Vector3.Zero, 32, 1, 0, inward: true);
        var skirt = new List<(float, float)>();
        for(var k = 0; k <= 11; k++) skirt.Add((SkirtLow + (SkirtHigh - SkirtLow) * k / 11, SkirtOut));
        for(var k = 11; k >= 0; k--) skirt.Add((SkirtLow + (SkirtHigh - SkirtLow) * k / 11, SkirtIn));
        skirt.Add((SkirtLow, SkirtOut));
        maker.Revolve(skirt, Vector3.Zero, 32, 2, 0, inward: true);
        return maker.Build();
    }

    // 5. the torso as two meshes, top and bottom, each with its own copy of the ring where they meet
    private static SurfaceMesh Halves() {
        var maker = new Maker();
        var rings = TorsoRings();
        maker.Revolve(rings.Where(r => r.Y >= -1e-6f).ToList(), Vector3.Zero, 32, 0, 0);
        maker.Revolve(rings.Where(r => r.Y <= 1e-6f).ToList(), Vector3.Zero, 32, 1, 0);
        return maker.Build();
    }

    // ---- helpers

    private static Vector3 Middle(SurfaceMesh mesh, int tri) => mesh.RestAt(tri, new Vector3(1f / 3));

    private static int TriModel(SurfaceMesh mesh, int tri) => mesh.Model[mesh.Tri[tri * 3]];

    private static int[] AllTris(SurfaceMesh mesh) => Enumerable.Range(0, mesh.TriCount).ToArray();

    private static Vector3 OnSegment(Vector3 p, Vector3 a, Vector3 b) {
        var ab = b - a;
        return a + ab * Math.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
    }

    // (the way out of a capsule at a spot of its surface)
    private static Vector3 OutOf(Vector3 p, Vector3 a, Vector3 b) => Vector3.Normalize(p - OnSegment(p, a, b));

    private static Vector3 Radial(Vector3 p) => Vector3.Normalize(new Vector3(p.X, 0, p.Z));

    /// <summary>The worst agreement of the used vertices' normals (those <paramref name="which"/> takes) with the way out.</summary>
    private static float WorstNormal(SurfaceMesh mesh, Func<int, bool> which, Func<Vector3, Vector3> wayOut) {
        var worst = 1f;
        for(var v = 0; v < mesh.Rest.Length; v++)
            if(mesh.FirstTri[v] >= 0 && which(v)) worst = MathF.Min(worst, Vector3.Dot(mesh.Normal[v], wayOut(mesh.Rest[v])));
        return worst;
    }

    private readonly record struct Camera(Vector3 At, Vector3 Forward, Vector3 Right, Vector3 Up) {
        public const float Focal = 1500, MidX = 960, MidY = 540;

        public static Camera Looking(Vector3 from, Vector3 to) {
            var f = Vector3.Normalize(to - from);
            var r = Vector3.Normalize(Vector3.Cross(f, Vector3.UnitY));
            return new Camera(from, f, r, Vector3.Cross(r, f));
        }

        public bool Project(Vector3 p, out Vector2 screen, out float depth) {
            var d = p - At;
            var z = Vector3.Dot(d, Forward);
            depth = d.Length();
            screen = z > 0.01f ? new Vector2(MidX + Focal * Vector3.Dot(d, Right) / z, MidY - Focal * Vector3.Dot(d, Up) / z) : default;
            return z > 0.01f;
        }

        public Vector3 Ray(Vector2 s) => Vector3.Normalize(Forward + Right * ((s.X - MidX) / Focal) + Up * ((MidY - s.Y) / Focal));
    }

    private static void ProjectAll(SurfaceMesh mesh, Camera camera, Vector2[] screen, float[] depth, bool[] ok) {
        for(var v = 0; v < mesh.Rest.Length; v++) ok[v] = camera.Project(mesh.Rest[v], out screen[v], out depth[v]);
    }

    // (the truth to judge HitAt by: the nearest triangle a ray from the camera goes through, in 3D)
    private static int RayHit(SurfaceMesh mesh, Vector3 from, Vector3 dir, out float distance) {
        var best = -1;
        distance = float.MaxValue;
        for(var t = 0; t < mesh.TriCount; t++) {
            var (a, b, c) = mesh.Corners(t);
            Vector3 e1 = b - a, e2 = c - a, pv = Vector3.Cross(dir, e2);
            var det = Vector3.Dot(e1, pv);
            if(MathF.Abs(det) < 1e-12f) continue;
            var tv = from - a;
            var u = Vector3.Dot(tv, pv) / det;
            if(u < 0 || u > 1) continue;
            var q = Vector3.Cross(tv, e1);
            var v = Vector3.Dot(dir, q) / det;
            if(v < 0 || u + v > 1) continue;
            var d = Vector3.Dot(e2, q) / det;
            if(d > 0 && d < distance) { distance = d; best = t; }
        }
        return best;
    }

    private static bool Facing(SurfaceMesh mesh, int tri, Camera camera) => Vector3.Dot(mesh.FaceNormal(tri), camera.At - Middle(mesh, tri)) > 0;

    // ---- the checks

    private static void Orientation() {
        var one = TorsoAndArm();
        Vector3 torsoA = new(0, TorsoLow, 0), torsoB = new(0, TorsoHigh, 0), armA = new(ArmX, ArmLow, 0), armB = new(ArmX, ArmHigh, 0);
        Check(one.PieceCount == 2 && one.Sign.All(s => s == 1) && !one.Sheet.Any(s => s),
            $"torso and arm: 2 pieces, both wound out, neither a sheet ({one.PieceCount} pieces, signs {string.Join(" ", one.Sign)})");
        var worst = WorstNormal(one, v => one.Model[v] == 0, p => OutOf(p, torsoA, torsoB));
        var worstArm = WorstNormal(one, v => one.Model[v] == 1, p => OutOf(p, armA, armB));
        Check(worst > 0.9f && worstArm > 0.9f, $"torso and arm: every normal points out (worst agreement {worst:0.000} torso, {worstArm:0.000} arm)");
        var poles = WorstNormal(one, v => one.Model[v] == 0 && MathF.Abs(one.Rest[v].Y) > TorsoHigh + TorsoR - 1e-4f, p => MathF.Sign(p.Y) * Vector3.UnitY);
        Check(poles > 0.999f, $"welding: the poles' copies are one vertex - their normal is the axis ({poles:0.0000})");
        Check(one.Dropped > 0 && one.Dropped == 2 * (32 + 16),
            $"welding: the triangles at the poles with two corners at one spot are left out ({one.Dropped}, wanted {2 * (32 + 16)})");
        var firstTri = Enumerable.Range(0, one.Rest.Length).All(v => one.FirstTri[v] >= 0 &&
            Enumerable.Range(0, 3).Any(k => one.Weld[one.Tri[one.FirstTri[v] * 3 + k]] == one.Weld[v]));
        Check(firstTri, "every vertex has a triangle at its spot (FirstTri)");
        // (closed: every edge, by its welded ends, in two triangles - once each way round, the winding turned out alike)
        var edges = new Dictionary<(int, int), int>();
        for(var t = 0; t < one.TriCount; t++)
            for(var k = 0; k < 3; k++) {
                var edge = (one.Weld[one.Tri[t * 3 + k]], one.Weld[one.Tri[t * 3 + (k + 1) % 3]]);
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        var closed = edges.All(e => e.Value == 1 && edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1)) == 1);
        Check(closed, $"torso and arm are closed: each edge in two triangles, wound alike ({edges.Count} edge sides)");

        var two = InsideOut();
        var worstTwo = WorstNormal(two, _ => true, p => OutOf(p, torsoA, torsoB));
        Check(two.PieceCount == 1 && two.Sign[0] == -1 && !two.Sheet[0], $"torso inside out: turned over (sign {two.Sign[0]})");
        Check(worstTwo > 0.9f, $"torso inside out: every normal still points out (worst agreement {worstTwo:0.000})");
        var faces = Enumerable.Range(0, two.TriCount).Min(t => Vector3.Dot(two.FaceNormal(t), OutOf(Middle(two, t), torsoA, torsoB)));
        Check(faces > 0.5f, $"torso inside out: every triangle's own facing points out after the build ({faces:0.000})");

        var three = Hollow();
        // (the surface's true facing there: across its two directions)
        Vector3 SurfaceAt(float u, float y) {
            var r = TorsoR - Saddle(u, y);
            return new Vector3(MathF.Sin(u) * r, y, MathF.Cos(u) * r);
        }
        Vector3 TrueOut(Vector3 p) {
            var u = MathF.Atan2(p.X, p.Z);
            if(u < 0) u += 2 * MathF.PI;
            const float h = 1e-3f;
            var du = SurfaceAt(u + h, p.Y) - SurfaceAt(u - h, p.Y);
            var dy = SurfaceAt(u, p.Y + h) - SurfaceAt(u, p.Y - h);
            return Vector3.Normalize(Vector3.Cross(du, dy));
        }
        bool InHollow(int v) {
            var p = three.Rest[v];
            if(MathF.Abs(p.Y) >= TorsoHigh) return false;
            var u = MathF.Atan2(p.X, p.Z);
            if(u < 0) u += 2 * MathF.PI;
            return Saddle(u, p.Y) > 0.005f;
        }
        var hollow = Enumerable.Range(0, three.Rest.Length).Count(InHollow);
        var worstThree = WorstNormal(three, InHollow, TrueOut);
        var rimmed = WorstNormal(three, InHollow, Radial);
        Check(three.PieceCount == 1 && three.Sign[0] == 1 && !three.Sheet[0], $"saddle in the back: one piece, wound out (sign {three.Sign[0]})");
        Check(hollow > 50 && worstThree > 0.9f,
            $"saddle in the back: every normal in the hollow points out ({hollow} vertices, worst agreement {worstThree:0.000} with the surface's own, {rimmed:0.000} with the torso's)");

        var four = Dressed();
        int shirtPiece = four.Piece[Array.FindIndex(four.Model, m => m == 1)], skirtPiece = four.Piece[Array.FindIndex(four.Model, m => m == 2)];
        Check(four.PieceCount == 3, $"dressed: torso, shirt, skirt are 3 pieces ({four.PieceCount})");
        var shirtOut = WorstNormal(four, v => four.Model[v] == 1, Radial);
        Check(four.Sign[shirtPiece] == -1 && !four.Sheet[shirtPiece] && shirtOut > 0.9f,
            $"dressed: the open shirt (wound in) is turned out (sign {four.Sign[shirtPiece]}, worst agreement {shirtOut:0.000})");
        // (wound in, a sheet keeps that: the skirt's outside faces the body, its lining away)
        var skirtOutside = WorstNormal(four, v => four.Model[v] == 2 &&
            new Vector2(four.Rest[v].X, four.Rest[v].Z).Length() > SkirtOut - 1e-4f && four.Rest[v].Y > SkirtLow + 0.01f && four.Rest[v].Y < SkirtHigh - 0.01f, p => -Radial(p));
        var skirtLining = WorstNormal(four, v => four.Model[v] == 2 &&
            new Vector2(four.Rest[v].X, four.Rest[v].Z).Length() < SkirtIn + 1e-4f && four.Rest[v].Y > SkirtLow + 0.01f && four.Rest[v].Y < SkirtHigh - 0.01f, Radial);
        Check(four.Sheet[skirtPiece] && four.Sign[skirtPiece] == 1 && skirtOutside > 0.9f && skirtLining > 0.9f,
            $"dressed: the lined skirt is a sheet and keeps its winding (sheet {four.Sheet[skirtPiece]}, sign {four.Sign[skirtPiece]}, {skirtOutside:0.000} / {skirtLining:0.000})");

        var five = Halves();
        var worstFive = WorstNormal(five, _ => true, p => OutOf(p, torsoA, torsoB));
        Check(five.PieceCount == 1 && five.Sign[0] == 1, $"two halves meeting at a seam: one piece after welding ({five.PieceCount}), wound out");
        Check(worstFive > 0.9f, $"two halves: every normal points out, at the seam too ({worstFive:0.000})");
    }

    /// <summary>Cloth made of two layers at the same spots, one facing out and one in (many modded tops: a sleeve seen from
    /// inside too). Welded over both layers its normals were what the two left of each other, any way at all, and a hand
    /// sliding over the sleeve was turned round from spot to spot.</summary>
    private static void TwoSided() {
        var sleeve = new List<(float, float)>();
        for(var k = 0; k <= 60; k++) sleeve.Add((-0.15f + 0.005f * k, 0.045f + 0.002f * MathF.Sin(k)));
        foreach(var inFirst in new[] { false, true }) {
            var maker = new Maker();
            maker.Revolve(sleeve, Vector3.Zero, 60, 0, 0, inward: inFirst);
            maker.Revolve(sleeve, Vector3.Zero, 60, 0, 0, inward: !inFirst);
            foreach(var (what, source) in new[] { ("whole", maker.Source), ("decimated", maker.Source.Decimate(0.006f)) }) {
                var mesh = SurfaceMesh.Build(source, b => b < BoneRest.Length ? BoneRest[b] : null);
                var name = $"two-sided sleeve, {(inFirst ? "inside" : "outside")} first, {what}";
                Check(mesh.PieceCount == 1 && mesh.Backs == mesh.TriCount && !mesh.Sheet[0],
                    $"{name}: one layer left, not a sheet ({mesh.PieceCount} pieces, {mesh.TriCount} triangles, {mesh.Backs} of its back left out)");
                var worst = WorstNormal(mesh, _ => true, Radial);
                Check(worst > 0.8f, $"{name}: every normal points out ({worst:0.000})");
                // a hand slid along it, 5 mm at a time: the facing it's given
                var all = AllTris(mesh);
                Vector3 was = default;
                var turned = 0f;
                for(var y = -0.13f; y < 0.13f; y += 0.005f) {
                    mesh.Closest(new Vector3(0, y, 0.05f), all, mesh.Rest, null, out var tri, out var bary, out _);
                    var facing = mesh.NormalAt(tri, bary);
                    if(was != default) turned = MathF.Max(turned, MathF.Acos(Math.Clamp(Vector3.Dot(facing, was), -1, 1)) * 180 / MathF.PI);
                    was = facing;
                }
                Check(turned < 40, $"{name}: slid along 5 mm at a time, the facing turns at most {turned:0.0} degrees");
            }
        }
        // the back only over half of it: that goes, the sleeve stays whole
        var part = new Maker();
        part.Revolve(sleeve, Vector3.Zero, 60, 0, 0);
        part.Revolve(sleeve.Take(31).ToList(), Vector3.Zero, 60, 0, 0, inward: true);
        var half = part.Build();
        Check(half.PieceCount == 1 && half.TriCount == 60 * 60 * 2 && half.Backs == 30 * 60 * 2 && WorstNormal(half, _ => true, Radial) > 0.8f,
            $"a sleeve two-sided over half its length: the back left out, the outside whole ({half.TriCount} triangles, {half.Backs} left out)");
    }

    private static void Hits() {
        var mesh = TorsoAndArm();
        var all = AllTris(mesh);
        var screen = new Vector2[mesh.Rest.Length];
        var depth = new float[mesh.Rest.Length];
        var ok = new bool[mesh.Rest.Length];
        var sides = new (string Name, Vector3 From)[] {
            ("front", new(0, 0.1f, 1.6f)), ("back", new(0, -0.1f, -1.6f)), ("the arm's side", new(1.6f, 0.05f, 0.2f)), ("the other side", new(-1.6f, 0, -0.1f)),
        };
        foreach(var (name, from) in sides) {
            var camera = Camera.Looking(from, Vector3.Zero);
            ProjectAll(mesh, camera, screen, depth, ok);
            Vector2 low = new(float.MaxValue), high = new(float.MinValue);
            for(var v = 0; v < screen.Length; v++) { low = Vector2.Min(low, screen[v]); high = Vector2.Max(high, screen[v]); }
            bool Inside(Vector2 s) => RayHit(mesh, camera.At, camera.Ray(s), out _) >= 0;
            int spots = 0, wrong = 0;
            var worst = 0f;
            for(var y = low.Y; y <= high.Y; y += 6)
                for(var x = low.X; x <= high.X; x += 6) {
                    var s = new Vector2(x, y);
                    var truth = RayHit(mesh, camera.At, camera.Ray(s), out var far);
                    if(truth < 0) continue;
                    spots++;
                    if(!mesh.HitAt(s, all, screen, depth, ok, null, out var tri, out var bary, out _) || !Facing(mesh, tri, camera)) { wrong++; continue; }
                    var off = Vector3.Distance(mesh.RestAt(tri, bary), camera.At + camera.Ray(s) * far);
                    if(off > 0.01f) wrong++;
                    worst = MathF.Max(worst, off);
                }
            Check(spots > 500 && wrong == 0, $"HitAt from {name}: {spots} spots on the body, the near side every time ({wrong} wrong; off the true hit {worst * 1000:0.00} mm at most)");
            // (2 px inside the outline: found by halving between a spot off the body and one on it, along rows and columns)
            int edges = 0, farSide = 0;
            void Edge(Vector2 outside, Vector2 inside) {
                for(var k = 0; k < 14; k++) { var mid = (outside + inside) / 2; if(Inside(mid)) inside = mid; else outside = mid; }
                var s = inside + Vector2.Normalize(inside - outside) * 2;
                if(!Inside(s)) return;
                edges++;
                if(!mesh.HitAt(s, all, screen, depth, ok, null, out var tri, out _, out _) || !Facing(mesh, tri, camera)) farSide++;
            }
            for(var y = low.Y + 3; y < high.Y; y += 8) {
                for(var x = low.X - 4; x <= high.X + 4; x += 3) if(Inside(new(x, y))) { Edge(new(x - 3, y), new(x, y)); break; }
                for(var x = high.X + 4; x >= low.X - 4; x -= 3) if(Inside(new(x, y))) { Edge(new(x + 3, y), new(x, y)); break; }
            }
            for(var x = low.X + 3; x < high.X; x += 8) {
                for(var y = low.Y - 4; y <= high.Y + 4; y += 3) if(Inside(new(x, y))) { Edge(new(x, y - 3), new(x, y)); break; }
                for(var y = high.Y + 4; y >= low.Y - 4; y -= 3) if(Inside(new(x, y))) { Edge(new(x, y + 3), new(x, y)); break; }
            }
            Check(edges > 100 && farSide == 0, $"HitAt from {name}, 2 px inside the outline: never the far side ({edges} spots, {farSide} on the far side)");
        }

        // seen from the arm's side, the arm is in front of the torso
        {
            var camera = Camera.Looking(new Vector3(1.6f, 0, 0), Vector3.Zero);
            ProjectAll(mesh, camera, screen, depth, ok);
            camera.Project(new Vector3(ArmX + ArmR, 0.02f, 0.01f), out var s, out _);
            var onArm = mesh.HitAt(s, all, screen, depth, ok, null, out var tri, out _, out var armDepth) && TriModel(mesh, tri) == 1 && Facing(mesh, tri, camera);
            Check(onArm, "HitAt from the arm's side, on the arm: the arm's near side");
            var behind = mesh.HitAt(s, all, screen, depth, ok, t => TriModel(mesh, t) != 1, out var torso, out _, out var torsoDepth);
            Check(behind && TriModel(mesh, torso) == 0 && Facing(mesh, torso, camera) && torsoDepth > armDepth,
                "HitAt with the arm made transparent: the torso behind it, its near side");
            // (at the hit triangle's middle, so no other triangle has that spot on its edge)
            var front = tri;
            camera.Project(Middle(mesh, front), out var inMiddle, out _);
            var again = mesh.HitAt(inMiddle, all, screen, depth, ok, null, out var same, out _, out var frontDepth) && same == front;
            var through = mesh.HitAt(inMiddle, all, screen, depth, ok, t => t != front, out var back, out _, out var backDepth);
            Check(again && through && TriModel(mesh, back) == 1 && !Facing(mesh, back, camera) && backDepth > frontDepth,
                $"HitAt with the hit triangle made transparent: the one behind it, the arm's far side ({(backDepth - frontDepth) * 1000:0.0} mm further)");
            for(var v = 0; v < ok.Length; v++) if(mesh.Model[v] == 1) ok[v] = false;
            var hidden = mesh.HitAt(s, all, screen, depth, ok, null, out var under, out _, out _);
            Check(hidden && TriModel(mesh, under) == 0, "HitAt passes over a triangle with a corner not on the screen");
            var nothing = mesh.HitAt(new Vector2(-500, -500), all, screen, depth, ok, null, out var none, out _, out _);
            Check(!nothing && none == -1, "HitAt off the body: no hit");
        }
    }

    private static void Nearest() {
        var mesh = Dressed();
        var all = AllTris(mesh);
        var rest = mesh.Rest;
        // (a triangle of each layer at the front)
        mesh.Closest(new Vector3(0, 0.12f, ShirtR), all, rest, t => TriModel(mesh, t) == 1, out var shirt, out _, out _);
        mesh.Closest(new Vector3(0, 0.12f, TorsoR), all, rest, t => TriModel(mesh, t) == 0, out var torso, out _, out _);
        var outside = Middle(mesh, shirt) + mesh.FaceNormal(shirt) * 0.02f;
        var got = mesh.Closest(outside, all, rest, null, out var tri, out _, out var distance);
        Check(got && TriModel(mesh, tri) == 1 && MathF.Abs(distance - 0.02f) < 1e-4f,
            $"Closest from 2 cm outside the shirt: the shirt, {distance * 1000:0.000} mm (wanted 20)");
        var between = Middle(mesh, torso) + mesh.FaceNormal(torso) * 0.001f;
        got = mesh.Closest(between, all, rest, null, out tri, out _, out distance);
        Check(got && TriModel(mesh, tri) == 0 && MathF.Abs(distance - 0.001f) < 1e-4f,
            $"Closest from between skin and shirt, 1 mm off the skin: the skin, {distance * 1000:0.000} mm (wanted 1)");
        got = mesh.Closest(outside, all, rest, t => TriModel(mesh, t) == 0, out tri, out var bary, out distance);
        var spot = mesh.RestAt(tri, bary);
        Check(got && TriModel(mesh, tri) == 0 && MathF.Abs(Vector3.Distance(spot, outside) - distance) < 1e-5f,
            $"Closest with only the skin taken: the skin under the shirt ({distance * 1000:0.0} mm)");
        got = mesh.Closest(new Vector3(0, TorsoHigh + 0.5f, 0), all, rest, null, out tri, out bary, out distance);
        Check(got && MathF.Abs(distance - (0.5f - TorsoR)) < 0.002f && MathF.Abs(bary.X + bary.Y + bary.Z - 1) < 1e-5f,
            $"Closest above the head: the pole, {distance * 1000:0.0} mm (wanted {(0.5f - TorsoR) * 1000:0})");
    }

    private static void Floods() {
        var mesh = Dressed();
        var all = AllTris(mesh);
        var reached = new List<int>();
        // from the front of the torso, under the shirt
        mesh.Closest(new Vector3(0, 0.1f, TorsoR), all, mesh.Rest, t => TriModel(mesh, t) == 0, out var front, out var bary, out _);
        mesh.Flood(front, bary, 0.16f, null, reached);
        var back = reached.Count(v => mesh.Rest[v].Z < 0);
        var others = reached.Count(v => mesh.Model[v] != 0);
        Check(reached.Count > 30 && back == 0 && others == 0,
            $"Flood 16 cm from the torso's front: none of the back, the shirt 5 mm off or the skirt ({reached.Count} reached; {back} back, {others} worn)");
        var once = reached.Distinct().Count() == reached.Count && reached.All(v => mesh.Weld[v] == v);
        Check(once, "Flood: each spot once");
        var start = mesh.RestAt(front, bary);
        Check(reached.All(v => Vector3.Distance(mesh.Rest[v], start) <= 0.16f + 1e-4f), "Flood: nothing further in space than its reach");
        // from the skirt's outside, the middle of it: its rims are 11 cm off
        mesh.Closest(new Vector3(0, (SkirtLow + SkirtHigh) / 2, SkirtOut + 0.01f), all, mesh.Rest, t => TriModel(mesh, t) == 2, out var skirt, out bary, out _);
        mesh.Flood(skirt, bary, 0.08f, null, reached);
        var lining = reached.Count(v => new Vector2(mesh.Rest[v].X, mesh.Rest[v].Z).Length() < SkirtOut - 0.0025f);
        Check(reached.Count > 15 && lining == 0, $"Flood 8 cm on the skirt's outside: none of its lining 5 mm under it ({reached.Count} reached, {lining} lining)");
        mesh.Flood(skirt, bary, 0.2f, null, reached);
        lining = reached.Count(v => new Vector2(mesh.Rest[v].X, mesh.Rest[v].Z).Length() < SkirtOut - 0.0025f);
        Check(lining > 0, $"Flood 20 cm on the skirt's outside: round its rim onto the lining ({lining} lining)");

        var halves = Halves();
        var whole = AllTris(halves);
        halves.Closest(new Vector3(0, 0.03f, TorsoR), whole, halves.Rest, t => TriModel(halves, t) == 0, out var above, out bary, out _);
        halves.Flood(above, bary, 0.08f, null, reached);
        int top = reached.Count(v => halves.Model[v] == 0 && halves.Rest[v].Y > 1e-4f), bottom = reached.Count(v => halves.Rest[v].Y < -1e-4f);
        Check(top > 0 && bottom > 0, $"Flood from 3 cm above the seam between two meshes: across it ({top} above, {bottom} below)");
        halves.Flood(above, bary, 0.08f, v => halves.Rest[v].Y >= -1e-4f, reached);
        bottom = reached.Count(v => halves.Rest[v].Y < -1e-4f);
        Check(reached.Count > 0 && bottom == 0, $"Flood doesn't walk onto or past vertices it's told to leave ({reached.Count} reached, {bottom} below)");
    }

    // (the saddle's surface and its true facing, as Orientation has them)
    private static Vector3 HollowAt(float u, float y) {
        var r = TorsoR - Saddle(u, y);
        return new Vector3(MathF.Sin(u) * r, y, MathF.Cos(u) * r);
    }

    private static Vector3 HollowOut(float u, float y) {
        const float h = 1e-3f;
        return Vector3.Normalize(Vector3.Cross(HollowAt(u + h, y) - HollowAt(u - h, y), HollowAt(u, y + h) - HollowAt(u, y - h)));
    }

    private static void Landings() {
        // the skin round a hand in the hollow of the back, thinned: evenly over its reach, not just the nearest
        var hollow = Hollow();
        var all = AllTris(hollow);
        var reached = new List<int>();
        hollow.Closest(HollowAt(MathF.PI, 0), all, hollow.Rest, null, out var back, out var bary, out _);
        hollow.Flood(back, bary, 0.16f, null, reached);
        var start = hollow.RestAt(back, bary);
        var full = reached.ToList();
        var most = full.Count / 4;
        SurfaceMesh.Thin(reached, most);
        float Far(List<int> list) => list.Max(v => Vector3.Distance(hollow.Rest[v], start));
        float Inner(List<int> list) => (float)list.Count(v => Vector3.Distance(hollow.Rest[v], start) < 0.08f) / list.Count;
        Check(full.Count > 150 && reached.Count == most && reached[0] == full[0] && reached.Distinct().Count() == most && reached.All(full.Contains),
            $"Thin a flood of {full.Count} to {most}: that many, each once, the nearest first, all of the flood's");
        Check(Far(reached) >= 0.9f * Far(full) && MathF.Abs(Inner(reached) - Inner(full)) < 0.05f,
            $"Thin: evenly - its far edge kept ({Far(reached) * 100:0.0} of {Far(full) * 100:0.0} cm), as much within 8 cm as before ({Inner(reached):0.00} / {Inner(full):0.00})");
        var few = full.Take(10).ToList();
        SurfaceMesh.Thin(few, 450);
        Check(few.SequenceEqual(full.Take(10)), "Thin: a flood with fewer than that left as it is");

        // a hand landing in the hollow faces out - from either side clicked, or none (the body's a closed piece)
        int spots = 0, wrong = 0;
        var worst = 1f;
        for(var y = -0.12f; y <= 0.121f; y += 0.04f)
            for(var s = -0.04f; s <= 0.041f; s += 0.02f) {
                var u = MathF.PI + s / TorsoR;
                if(!hollow.Closest(HollowAt(u, y), all, hollow.Rest, null, out var tri, out var at, out _)) continue;
                spots++;
                var outward = hollow.NormalAt(tri, at);
                foreach(var side in new[] { 1, -1, 0 }) {
                    var facing = outward * hollow.LandingSign(tri, side, outward, -outward);   // (the shoulder taken inside it: still out)
                    var agree = Vector3.Dot(facing, HollowOut(u, y));
                    worst = MathF.Min(worst, agree);
                    if(agree < 0.9f) wrong++;
                }
            }
        Check(spots == 35 && wrong == 0, $"a landing in the saddle faces out whichever side was clicked ({spots} spots, {wrong} not; worst agreement {worst:0.000})");

        // a sheet (the lined skirt, wound with its outside facing the body): the side clicked; with none, the shoulder's
        var dressed = Dressed();
        var every = AllTris(dressed);
        dressed.Closest(new Vector3(0, (SkirtLow + SkirtHigh) / 2, SkirtOut + 0.01f), every, dressed.Rest, t => TriModel(dressed, t) == 2, out var skirt, out var on, out _);
        var wound = dressed.NormalAt(skirt, on);
        var front = Vector3.UnitZ;   // (the shoulder: in front of the skirt)
        var clicked = dressed.LandingSign(skirt, 1, wound, front) == 1 && dressed.LandingSign(skirt, -1, wound, front) == -1;
        var shoulders = Vector3.Dot(wound * dressed.LandingSign(skirt, 0, wound, front), front);
        Check(clicked && shoulders > 0.9f, $"a landing on a sheet: the side clicked; with none, toward the shoulder ({shoulders:0.000} that way)");
        dressed.Closest(new Vector3(0, 0.12f, ShirtR + 0.01f), every, dressed.Rest, t => TriModel(dressed, t) == 1, out var shirt, out on, out _);
        var shirtOut = dressed.NormalAt(shirt, on);
        Check(dressed.LandingSign(shirt, -1, shirtOut, -front) == 1 && Vector3.Dot(shirtOut, front) > 0.9f,
            "a landing on the open shirt (turned out, not a sheet): out, its inside clicked or not");

        // a landing too near the shoulder: moved to the nearest spot round it the arm reaches (as SurfaceReachPick asks:
        // the skin round it 8 cm along the surface, rings of 1 cm). The shoulder 10 cm above the front of the torso, 3 cm out
        dressed.Closest(new Vector3(0, 0.1f, TorsoR), every, dressed.Rest, t => TriModel(dressed, t) == 0, out var chest, out var chestAt, out _);
        var landed = dressed.RestAt(chest, chestAt);
        var shoulder = landed + new Vector3(0, 0.1f, 0.03f);
        var near = new List<int>();
        dressed.Flood(chest, chestAt, 0.08f, null, near);
        var along = new[] { 0f }.Concat(near.Select(v => Vector3.Distance(dressed.Rest[v], landed))).ToArray();
        var spotsAt = new[] { landed }.Concat(near.Select(v => dressed.Rest[v])).ToArray();
        var fromShoulder = spotsAt.Select(p => Vector3.Distance(p, shoulder)).ToArray();
        var asked = Vector3.Distance(landed, shoulder);
        int Move(float tooNear, out int tests) =>
            SurfaceMesh.NearestReached(along, fromShoulder, 0.01f, 0.08f, i => fromShoulder[i] >= asked + tooNear, out tests);
        var moved = Move(0.03f, out var movedTests);
        Check(moved > 0 && along[moved] <= 0.05f && fromShoulder[moved] >= asked + 0.03f && movedTests <= 9,
            $"a landing 3 cm too near the shoulder: moved {(moved > 0 ? along[moved] * 100 : float.NaN):0.0} cm along the surface to where it reaches ({movedTests} reach tests, {near.Count} spots round it)");
        var stays = Move(-0.01f, out var stayTests);
        Check(stays == 0 && stayTests == 1, $"a landing that reaches: not moved ({stayTests} reach test)");
        var refused = Move(0.15f, out var refusedTests);
        Check(refused == -1 && refusedTests <= 9, $"a landing 15 cm too near: none within 8 cm reaches - left as it is ({refusedTests} reach tests)");
        var again = Enumerable.Range(0, 5).Select(_ => Move(0.03f, out _)).Distinct().ToArray();
        Check(again.Length == 1 && again[0] == moved, "a landing too near: the same spot every time for the same spots");
        // (SurfaceReachSpots aims, in a run where none reaches, the spots a judging run will test: those must be all it tests)
        var aimed = new HashSet<int>();
        SurfaceMesh.NearestReached(along, fromShoulder, 0.01f, 0.08f, i => { aimed.Add(i); return false; }, out var aimedTests);
        var tested = new List<int>();
        SurfaceMesh.NearestReached(along, fromShoulder, 0.01f, 0.08f, i => { tested.Add(i); return fromShoulder[i] >= asked + 0.03f; }, out _);
        Check(tested.Count > 1 && tested.All(aimed.Contains) && aimed.Count == aimedTests,
            $"a landing too near: the spots aimed beforehand ({aimed.Count}) are all the judging tests ({tested.Count})");
    }

    // ---- seating a hand (HandSeat): skin as points with their facings, 1 cm apart over 32 cm, height y = h(x, z)

    private static (Vector3[] At, Vector3[] Facing) Skin(Func<float, float, float> h) {
        var at = new List<Vector3>();
        var facing = new List<Vector3>();
        const float e = 1e-4f;
        for(var i = -16; i <= 16; i++)
            for(var j = -16; j <= 16; j++) {
                float x = i * 0.01f, z = j * 0.01f;
                at.Add(new Vector3(x, h(x, z), z));
                var dx = (h(x + e, z) - h(x - e, z)) / (2 * e);
                var dz = (h(x, z + e) - h(x, z - e)) / (2 * e);
                facing.Add(Vector3.Normalize(new Vector3(-dx, 1, -dz)));
            }
        return (at.ToArray(), facing.ToArray());
    }

    private static void Seating() {
        // a flat hand's palm skin, its middle on the skin at the spot: the heel 5 cm back, the four finger bases 3.5 cm on,
        // 2 cm apart across - the fingers along x
        Vector3[] Hand(float y) => new[] {
            new Vector3(-0.05f, y, 0), new Vector3(0.035f, y, -0.03f), new Vector3(0.035f, y, -0.01f), new Vector3(0.035f, y, 0.01f), new Vector3(0.035f, y, 0.03f) };
        float Seat(Func<float, float, float> h, out float worst) {
            var (at, facing) = Skin(h);
            var samples = Hand(h(0, 0));
            var lift = HandSeat.Lift(at, facing, samples, Vector3.UnitY, 0.03f, 0.04f);
            worst = samples.Min(s => HandSeat.HeightAbove(at, facing, s + Vector3.UnitY * lift, 0.03f));
            return lift;
        }
        // a groove like the small of the back's: 1.5 cm deep, its sides 2 cm wide each way - across it, the heel and the
        // finger bases rest on its rims
        var groove = Seat((x, _) => -0.015f * MathF.Exp(-x * x / (2 * 0.02f * 0.02f)), out var grooveWorst);
        Check(grooveWorst >= -0.001f && groove > 0.012f && groove <= 0.016f,
            $"seated across a groove 1.5 cm deep: lifted {groove * 100:0.00} cm, no sample inside ({grooveWorst * 100:0.00} cm out at worst)");
        // a crease like between the breasts: the sides rising 0.3 a cm each way, rounded off at the bottom
        var crease = Seat((x, _) => 0.3f * MathF.Sqrt(x * x + 0.005f * 0.005f), out var creaseWorst);
        Check(creaseWorst >= -0.001f && crease > 0.008f,
            $"seated across a crease: lifted {crease * 100:0.00} cm, no sample inside ({creaseWorst * 100:0.00} cm out at worst)");
        // a dome like a belly (15 cm round): the hand on its top sits on it as it is
        var dome = Seat((x, z) => -(x * x + z * z) / (2 * 0.15f), out var domeWorst);
        Check(dome < 0.002f && domeWorst >= -0.001f, $"seated on a dome 15 cm round: lifted {dome * 1000:0.0} mm (under 2 mm), {domeWorst * 100:0.00} cm out at worst");
        // (no skin near: nothing to sit on - not lifted)
        var none = HandSeat.Lift(ReadOnlySpan<Vector3>.Empty, ReadOnlySpan<Vector3>.Empty, Hand(0), Vector3.UnitY, 0.03f, 0.04f);
        Check(none == 0, "seated with no skin round it: not lifted");
        // (its cost a frame: the skin round a hand is at most 450 points - the groove's thinned to that, every frame's lift)
        var (grooveAt, grooveFacing) = Skin((x, _) => -0.015f * MathF.Exp(-x * x / (2 * 0.02f * 0.02f)));
        var thinAt = grooveAt.Where((_, i) => i % 2 == 0).Take(450).ToArray();
        var thinFacing = grooveFacing.Where((_, i) => i % 2 == 0).Take(450).ToArray();
        var hand = Hand(-0.015f);
        var clock = Stopwatch.StartNew();
        const int runs = 2000;
        for(var r = 0; r < runs; r++) HandSeat.Lift(thinAt, thinFacing, hand, Vector3.UnitY, 0.03f, 0.04f);
        var each = clock.Elapsed.TotalMilliseconds / runs;
        Check(each < 0.2, $"seating a hand on 450 skin points across the groove: {each * 1000:0} µs a frame");
        Tilting();
    }

    // ---- tilting a hand onto the skin first, then lifting it (HandSeat.Seat, D19)

    private static void Tilting() {
        // the same hand as Seating's, as the plugin gives it: its samples against the palm's middle (along the fingers, along
        // the facing, across), the palm facing down (-y) onto the skin, the fingers along x - across is then z
        var offsets = new[] { new Vector3(-0.05f, 0, 0), new Vector3(0.035f, 0, -0.03f), new Vector3(0.035f, 0, -0.01f), new Vector3(0.035f, 0, 0.01f), new Vector3(0.035f, 0, 0.03f) };
        var down = -Vector3.UnitY;
        const float tiltMost = 15 * MathF.PI / 180;
        Vector3[] Placed(Vector3 palm, Vector2 slope, float lift) {
            HandSeat.Turned(down, Vector3.UnitX, slope, out var face, out var fingers);
            HandSeat.Frame(face, fingers, out var along, out var f, out var across);
            return offsets.Select(o => HandSeat.Place(palm, along, f, across, o, 1, 0) + Vector3.UnitY * lift).ToArray();
        }
        float Seat((Vector3[] At, Vector3[] Facing) skin, Vector3 palm, out Vector2 slope, out float lowest, out float highest) {
            var lift = HandSeat.Seat(skin.At, skin.Facing, palm, down, Vector3.UnitX, offsets, 1, 0, Vector3.UnitY, 0.03f, tiltMost, 0.04f, out slope);
            var heights = Placed(palm, slope, lift).Select(s => HandSeat.HeightAbove(skin.At, skin.Facing, s, 0.03f)).ToArray();
            (lowest, highest) = (heights.Min(), heights.Max());
            return lift;
        }
        float Degrees(Vector2 slope) => MathF.Asin(MathF.Min(1, slope.Length())) * 180 / MathF.PI;
        // (a) a flat patch 12 degrees off the palm's facing - rolled (sloping across the hand), then pitched (along it): the
        // hand turned onto it, its facing the skin's, the sample that was inside come up
        var tan12 = MathF.Tan(12 * MathF.PI / 180);
        foreach(var (name, h, skinUp) in new (string, Func<float, float, float>, Vector3)[] {
                    ("rolled", (_, z) => tan12 * z, Vector3.Normalize(new Vector3(0, 1, -tan12))),
                    ("pitched", (x, _) => tan12 * x, Vector3.Normalize(new Vector3(-tan12, 1, 0))) }) {
            var skin = Skin(h);
            var lift = Seat(skin, Vector3.Zero, out var slope, out var lowest, out var highest);
            HandSeat.Turned(down, Vector3.UnitX, slope, out var face, out _);
            var faceOff = MathF.Acos(Math.Clamp(Vector3.Dot(-face, skinUp), -1, 1)) * 180 / MathF.PI;
            Check(MathF.Abs(Degrees(slope) - 12) < 1 && faceOff < 1 && lift < 0.001f && lowest >= -0.001f && highest <= 0.001f,
                $"tilted onto a flat patch {name} 12 degrees: turned {Degrees(slope):0.0} degrees ({faceOff:0.00} off the skin's facing), lifted {lift * 1000:0.0} mm, the samples {lowest * 1000:0.0} to {highest * 1000:0.0} mm off it");
            // (the sample deepest in before - the far finger base rolled, the finger bases pitched - is higher after)
            var before = Placed(Vector3.Zero, Vector2.Zero, 0);
            var after = Placed(Vector3.Zero, slope, lift);
            var deepest = Enumerable.Range(0, 5).MinBy(k => HandSeat.HeightAbove(skin.At, skin.Facing, before[k], 0.03f));
            Check(after[deepest].Y > before[deepest].Y + 0.003f && HandSeat.HeightAbove(skin.At, skin.Facing, before[deepest], 0.03f) < -0.003f,
                $"tilted onto a flat patch {name}: the sample inside ({HandSeat.HeightAbove(skin.At, skin.Facing, before[deepest], 0.03f) * 1000:0.0} mm) came up {(after[deepest].Y - before[deepest].Y) * 1000:0.0} mm");
        }
        // (b) the groove and the crease from before, the hand centred on them (the heel and the finger bases as far from their
        // middle - 0.75 cm behind the palm's): hardly turned, lifted as the lift alone did
        const float middle = -0.0075f;
        foreach(var (name, h) in new (string, Func<float, float, float>)[] {
                    ("a groove 1.5 cm deep", (x, _) => -0.015f * MathF.Exp(-(x - middle) * (x - middle) / (2 * 0.02f * 0.02f))),
                    ("a crease", (x, _) => 0.3f * MathF.Sqrt((x - middle) * (x - middle) + 0.005f * 0.005f)) }) {
            var skin = Skin(h);
            var palm = new Vector3(0, h(0, 0), 0);
            var lift = Seat(skin, palm, out var slope, out var lowest, out _);
            var alone = HandSeat.Lift(skin.At, skin.Facing, Placed(palm, Vector2.Zero, 0), Vector3.UnitY, 0.03f, 0.04f);
            Check(Degrees(slope) < 2 && MathF.Abs(lift - alone) < 0.001f && lowest >= -0.001f,
                $"seated across {name}, centred: turned {Degrees(slope):0.00} degrees (under 2), lifted {lift * 100:0.00} cm (the lift alone {alone * 100:0.00}), {lowest * 1000:0.0} mm out at worst");
        }
        // (c) a groove 1.5 cm deep and 8 cm wide (its sides 4 cm each way), running along the fingers, the hand on its side -
        // the heel on its slope's steepest: tilted onto that slope, lying along it
        {
            Func<float, float, float> h = (_, z) => -0.015f * MathF.Exp(-(z - 0.04f) * (z - 0.04f) / (2 * 0.04f * 0.04f));
            var skin = Skin(h);
            var palm = new Vector3(0, h(0, 0), 0);
            var lift = Seat(skin, palm, out var slope, out var lowest, out var highest);
            var flatLift = HandSeat.Lift(skin.At, skin.Facing, Placed(palm, Vector2.Zero, 0), Vector3.UnitY, 0.03f, 0.04f);
            var flatHighest = Placed(palm, Vector2.Zero, flatLift).Max(s => HandSeat.HeightAbove(skin.At, skin.Facing, s, 0.03f));
            Check(lowest >= -0.001f && highest <= 0.003f,
                $"seated on a groove's side: turned {Degrees(slope):0.0} degrees, lifted {lift * 1000:0.0} mm, the samples {lowest * 1000:0.0} to {highest * 1000:0.0} mm off the skin (lifted alone: {flatLift * 1000:0.0} mm, up to {flatHighest * 1000:0.0} mm off)");
        }
        // (d) the dome (a belly, 15 cm round), the hand's middle on its top: hardly turned, not lifted
        {
            var skin = Skin((x, z) => -(x * x + z * z) / (2 * 0.15f));
            var lift = Seat(skin, Vector3.Zero, out var slope, out var lowest, out _);
            Check(Degrees(slope) < 2 && lift < 0.002f && lowest >= -0.001f,
                $"seated on a dome 15 cm round: turned {Degrees(slope):0.00} degrees, lifted {lift * 1000:0.0} mm (under 2), {lowest * 1000:0.0} mm out at worst");
            // (as the game seats it - only a hand that would sink is tilted: none of its samples is inside the dome, so not at all)
            var fits = HandSeat.Seat(skin.At, skin.Facing, Vector3.Zero, down, Vector3.UnitX, offsets, 1, 0, Vector3.UnitY, 0.03f, tiltMost, 0.04f, out var fitsSlope, 0.005f);
            Check(fitsSlope == Vector2.Zero && fits < 0.002f, $"seated on the dome, tilting only a hand that would sink: turned {Degrees(fitsSlope):0.00} degrees, lifted {fits * 1000:0.0} mm");
        }
        // (e) a flat patch 25 degrees off - steeper than the cap: turned as far as the cap, the lift takes the rest
        {
            var tan25 = MathF.Tan(25 * MathF.PI / 180);
            var skin = Skin((_, z) => tan25 * z);
            var lift = Seat(skin, Vector3.Zero, out var slope, out var lowest, out _);
            Check(MathF.Abs(Degrees(slope) - 15) < 0.1f && lift > 0.004f && lowest >= -0.001f,
                $"seated on a patch 25 degrees off: turned {Degrees(slope):0.0} degrees (the cap, 15), lifted {lift * 1000:0.0} mm, {lowest * 1000:0.0} mm out at worst");
        }
        // (no skin near: nothing to sit on - neither turned nor lifted)
        var none = HandSeat.Seat(ReadOnlySpan<Vector3>.Empty, ReadOnlySpan<Vector3>.Empty, Vector3.Zero, down, Vector3.UnitX, offsets, 1, 0, Vector3.UnitY, 0.03f, tiltMost, 0.04f, out var noSlope);
        Check(none == 0 && noSlope == Vector2.Zero, "seated with no skin round it: neither turned nor lifted");
        // (f) its cost a frame: the groove's skin thinned to 450 points, as Seating's
        {
            var (grooveAt, grooveFacing) = Skin((x, _) => -0.015f * MathF.Exp(-x * x / (2 * 0.02f * 0.02f)));
            var thinAt = grooveAt.Where((_, i) => i % 2 == 0).Take(450).ToArray();
            var thinFacing = grooveFacing.Where((_, i) => i % 2 == 0).Take(450).ToArray();
            var palm = new Vector3(0, -0.015f, 0);
            var clock = Stopwatch.StartNew();
            const int runs = 2000;
            for(var r = 0; r < runs; r++) HandSeat.Seat(thinAt, thinFacing, palm, down, Vector3.UnitX, offsets, 1, 0, Vector3.UnitY, 0.03f, tiltMost, 0.04f, out _);
            var each = clock.Elapsed.TotalMilliseconds / runs;
            Check(each < 0.2, $"tilting and seating a hand on 450 skin points across the groove: {each * 1000:0} µs a frame");
        }
    }

    // ---- the fingers' way of a hand sliding over the skin (HandWay): a waist 15 cm round its middle, the body's frame (x its
    // left, y up, z forward), the areas as TouchPresets.cs has them on the left side - the tummy, the hip (its side), the back,
    // the leg below the hip joint (no shape: the way the arm reaches) - each with its shape's way

    private static void HandWays() {
        const float radius = 0.15f, frame = 1 / 60f;
        var shoulder = new Vector3(0.18f, 0.45f, 0);
        Vector3[] shapes = {
            Vector3.Zero,                                         // 0: none - the arm's way
            Vector3.Normalize(new Vector3(-0.923f, -0.335f, 0.186f)),   // 1: the tummy
            Vector3.Normalize(new Vector3(-0.390f, -0.144f, 0.909f)),   // 2: the hip
            Vector3.Normalize(new Vector3(-0.448f, -0.859f, -0.247f)),  // 3: the back
        };
        Vector3 Outward(Vector3 p) => Vector3.Normalize(new Vector3(p.X, 0, p.Z));
        Vector3 Flat(Vector3 v, Vector3 n) => Vector3.Normalize(v - n * Vector3.Dot(v, n));
        Vector3 WayOf(int area, Vector3 p) => Flat(area == 0 ? p - shoulder : shapes[area], Outward(p));
        float Degrees(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)) * 180 / MathF.PI;
        void Slide(string name, int steps, Func<int, (float Angle, float Height, int Area)> path, bool back = false) {
            const float dt = 1 / 40f;   // (20 cm/s, 5 mm a frame)
            var c = new HandWayChoice<int>();
            var was = -Vector3.UnitY;
            var facing = Vector3.Zero;
            var turns = new float[steps + 1];
            float per5 = 0, half = 0;
            var carried = true;
            for(var k = 0; k <= steps; k++) {
                var (a, y, here) = path(k);
                var n = new Vector3(MathF.Sin(a), 0, MathF.Cos(a));
                var p = radius * n + y * Vector3.UnitY;
                var reach = Vector3.Normalize(p - shoulder);
                HandWay.Step(ref c, here, p, dt);
                carried &= c.Sliding == (k > 0);
                if(c.Sliding) was = HandWay.Carry(was, facing, n, reach, dt, ref c.WristSign);
                else {
                    var arm = HandWay.OnSkin(reach, n, was);
                    was = c.Now == 0 ? arm : HandWay.OnSkin(shapes[c.Now], n, arm);
                }
                facing = n;
                // (on a cylinder, down and round are carried exactly: any change of the angle to down is a twist)
                turns[k] = MathF.Atan2(Vector3.Dot(was, Vector3.Cross(Vector3.UnitY, n)), -was.Y) * 180 / MathF.PI;
                if(k > 0) per5 = MathF.Max(per5, MathF.Abs(turns[k] - turns[k - 1]));
                for(var j = Math.Max(0, k - 20); j < k; j++) half = MathF.Max(half, MathF.Abs(turns[k] - turns[j]));
            }
            var off = MathF.Abs(turns[steps] - turns[0]);
            Check(carried && per5 < 0.01f && half < 0.01f && (!back || off < 0.01f),
                $"sliding {name}: extra turn {per5:0.000} degrees per 5 mm, {half:0.000} in any half second" + (back ? $", back {off:0.000} degrees off" : ""));
        }
        // (along the side, 4 mm up and 3 mm round per step, each landing alternating tummy / hip)
        Slide("along a patchy border", 72, k => (1.4f + 0.02f * Math.Abs(k % 20 - 10), -0.16f + 0.004f * k, 1 + k % 2));
        Slide("from the belly round the hip to the lower back", 85, k => {
            var a = 0.15f + 0.005f * k / radius;
            return (a, -0.05f, a < 1.45f ? 1 : a < 1.75f ? 2 : 3);
        });
        // (4 cm either side of the border, three times there and back)
        Slide("across the border and back", 96, k => {
            var steps = 8 - Math.Abs(k % 32 - 16);
            return (1.45f + 0.005f * steps / radius, -0.05f, steps < 0 ? 1 : 2);
        }, back: true);
        Slide("up the thigh over the hip to the waist", 66, k => (1.4f, -0.35f + 0.005f * k, k < 35 ? 0 : 2));
        // (the finger joints take the shape in use: along a patchy edge the thumb flicked at every change)
        {
            var c = new HandWayChoice<int>();
            HandWay.Step(ref c, 1, Vector3.Zero, frame);
            var switches = 0;
            for(var k = 1; k <= 8; k++) {
                var before = c.Now;
                for(var i = 0; i < 12; i++) HandWay.Step(ref c, 1 + k % 2, Vector3.UnitY * (0.04f * k), frame);
                if(c.Now != before) switches++;
            }
            Check(switches == 0, $"sliding over 8 changes of area: {switches} changes of finger shape");
        }
        // (the hand still, the choice changed - the arm or the body moving: taken after a while, turned over time)
        {
            var c = new HandWayChoice<(int Area, int Side, bool Gate)>();
            var p = new Vector3(0.1f, 0, 0.11f);
            HandWay.Step(ref c, (1, 0, true), p, frame);
            var taken = -1f;
            float most = 0;
            var was = WayOf(1, p);
            for(var k = 1; k <= 240; k++) {
                HandWay.Step(ref c, (2, 0, true), p, frame);
                if(taken < 0 && c.Now.Area == 2) taken = k * frame;
                var fingers = c.Turned >= 1 ? WayOf(c.Now.Area, p) : HandWay.Blended(WayOf(c.From.Area, p), WayOf(c.Now.Area, p), Outward(p), c.Turned, ref c.TurnSign);
                most = MathF.Max(most, Degrees(was, fingers));
                was = fingers;
            }
            Check(!c.Sliding && taken >= HandWay.SwitchAfter - 0.02f && taken <= HandWay.SwitchAfter + 0.05f && most < 2 && Degrees(was, WayOf(2, p)) < 0.1f,
                $"the hand still, another way chosen: taken after {taken:0.00} s, turned {most:0.00} degrees a frame at most, there in the end");
        }
        // (a hand shape's way nearly along the skin's facing - the tummy's on the side of the waist, 13 degrees off it, as
        // measured in the game: laid flat, it points anywhere - the skin's facing 3 degrees off swings it by 14. OnSkin goes
        // the arm's way there; leaning off the facing as the hand slides on, it turns over to its own, smoothly)
        {
            var arm = Vector3.Normalize(new Vector3(0, -1, 0.3f));
            Vector3 Way(float sine) => new(-MathF.Sqrt(1 - sine * sine), 0.3f * sine, 0.95f * sine);
            Vector3 Facing(float wobble, float round) => Vector3.Normalize(new Vector3(1, MathF.Sin(wobble) * MathF.Cos(round), MathF.Sin(wobble) * MathF.Sin(round)));
            float rawSwing = 0, laidSwing = 0;
            var (rawAt, laidAt) = (Flat(Way(0.22f), Vector3.UnitX), HandWay.OnSkin(Way(0.22f), Vector3.UnitX, arm));
            for(var k = 0; k < 36; k++) {
                var n = Facing(3 * MathF.PI / 180, k * MathF.PI / 18);
                rawSwing = MathF.Max(rawSwing, Degrees(rawAt, Flat(Way(0.22f), n)));
                laidSwing = MathF.Max(laidSwing, Degrees(laidAt, HandWay.OnSkin(Way(0.22f), n, arm)));
            }
            float most = 0;
            var was = HandWay.OnSkin(Way(0.2f), Vector3.UnitX, arm);
            for(var k = 1; k <= 200; k++) {
                var now = HandWay.OnSkin(Way(0.2f + 0.5f * k / 200), Vector3.UnitX, arm);
                most = MathF.Max(most, Degrees(was, now));
                was = now;
            }
            Check(laidSwing < 3.5f && most < 2 && Degrees(was, Flat(Way(0.7f), Vector3.UnitX)) < 0.1f,
                $"a hand shape's way 13 degrees off the skin's facing, the facing 3 degrees off any way: laid on the skin it swings {laidSwing:0.0} degrees, about as the facing (its flat part alone: {rawSwing:0.0}); leaning off to 44 degrees, it turns over to its own {most:0.0} degrees a step at most (200 steps)");
        }
        // (the fingers as posed: turned toward what they're asked, no faster than TurnMost)
        {
            var n = Vector3.UnitX;
            var from = Vector3.UnitY;
            var to = Vector3.Transform(from, Quaternion.CreateFromAxisAngle(n, 170 * MathF.PI / 180));
            var now = from;
            float most = 0;
            var frames = 0;
            while(Degrees(now, to) > 0.5f && frames < 600) {
                var next = HandWay.TurnToward(now, to, n, 0.25f, HandWay.TurnMost * frame);
                most = MathF.Max(most, Degrees(now, next));
                now = next;
                frames++;
            }
            Check(most <= HandWay.TurnMost * frame * 180 / MathF.PI + 0.01f && frames < 600,
                $"the fingers as posed, asked to turn 170 degrees: {most:0.0} degrees a frame at most, there in {frames * frame:0.00} s");
        }
        // (held still between landings: still sliding, even after 20 cm in all. A click that far off takes the area's way)
        {
            var c = new HandWayChoice<int>();
            HandWay.Step(ref c, 1, Vector3.Zero, frame);
            for(var k = 1; k <= 120; k++) HandWay.Step(ref c, k < 60 ? 1 : 2, Vector3.UnitZ * (Math.Min(k / 6, 10) * 0.02f), frame);
            Check(c.Sliding && c.Now == 1, "slid 20 cm, paused a second in another area: still carrying the same shape");
            HandWay.Step(ref c, 3, Vector3.Zero, frame);
            Check(!c.Sliding && c.Now == 3 && c.Turned >= 1, "landed 20 cm off in one go: the new way at once");
        }
        // (a bent wrist: only the excess turned off, always the same way even across a half turn)
        {
            var n = Vector3.UnitZ;
            var way = Vector3.UnitX;
            var sign = -1;
            var straightIn = HandWay.Carry(way, n, n, Vector3.Normalize(n - 0.2f * way), frame, ref sign);
            float least = 0, most = 0;
            for(var k = 0; k < 360; k++) {
                var reach = Vector3.Normalize(new Vector3(-1, k < 60 ? (k % 2 == 0 ? 0.02f : -0.02f) : 0, 0));
                var next = HandWay.Carry(way, n, n, reach, frame, ref sign);
                var turn = MathF.Atan2(Vector3.Cross(way, next).Z, Vector3.Dot(way, next)) * 180 / MathF.PI;
                least = MathF.Min(least, turn);
                most = MathF.Max(most, turn);
                way = next;
            }
            var bend = Degrees(way, -Vector3.UnitX);
            Check(straightIn == Vector3.UnitX && least > -0.001f && most <= 0.251f && MathF.Abs(bend - 110) < 0.01f,
                $"sliding with the wrist bent right back: turned {least:0.000} to {most:0.000} degrees a frame, stopped at {bend:0.0}, kept its way with the arm straight in");
        }
        // (the palm part way round to the next facing: taking the fingers back to it mustn't twist them)
        {
            var from = Vector3.UnitZ;
            var to = Vector3.UnitX;
            var eased = Vector3.Normalize(Vector3.Lerp(from, to, 0.25f));
            var fingers = Vector3.Normalize(Vector3.UnitX - Vector3.UnitY);
            var sign = 0;
            var aim = HandWay.Carry(fingers, from, to, -Vector3.UnitY, frame, ref sign);
            var posed = HandWay.Along(aim, to, eased);
            var want = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, eased) - Vector3.UnitY);
            Check(Vector3.Distance(posed, want) < 1e-5f && Vector3.Distance(HandWay.Along(aim, to, from), fingers) < 1e-5f,
                "sliding round a right angle: the fingers keep their way on the eased palm too, and back again");
        }
        // (a half turn: always the same way round, never back across the middle)
        {
            var n = Vector3.UnitX;
            var from = Vector3.UnitY;
            var to = Vector3.Transform(from, Quaternion.CreateFromAxisAngle(n, 179.5f * MathF.PI / 180));
            var sign = 0;
            var was = from;
            float most = 0;
            for(var k = 1; k <= 100; k++) {
                // (the way it turns to wobbling a degree either side of the half turn)
                var wobble = Quaternion.CreateFromAxisAngle(n, (k % 2 == 0 ? 1 : -1) * MathF.PI / 180);
                var fingers = HandWay.Blended(from, Vector3.Transform(to, wobble), n, k / 100f, ref sign);
                most = MathF.Max(most, Degrees(was, fingers));
                was = fingers;
            }
            Check(most < 4, $"turned a half turn round, the way it turns to wobbling across it: {most:0.0} degrees a step at most (under 4)");
        }
        // (the way round a rounded part, at right angles to the arm's: kept, never swapped from landing to landing)
        {
            var round = Vector3.UnitZ;
            var kept = Vector3.Zero;
            var swaps = 0;
            for(var k = 0; k < 100; k++) {
                var reach = Vector3.Normalize(new Vector3(0, -1, (k % 2 == 0 ? 0.1f : -0.1f)));
                var way = HandWay.RoundWay((k % 3 == 0 ? -1 : 1) * round, reach, kept);
                if(kept != Vector3.Zero && Vector3.Dot(way, kept) < 0) swaps++;
                kept = way;
            }
            var clearly = HandWay.RoundWay(round, Vector3.Normalize(new Vector3(0, -0.5f, -1)), Vector3.UnitZ);
            Check(swaps == 0 && clearly.Z < 0, $"the way round a rounded part, the arm's way across it: kept ({swaps} swaps), turned only once the other's clearly nearer");
        }
    }

    private static (Vector3 A, Vector3 B, float R) Posed(BoneCapsule c) {
        var (at, turn) = BoneRest[c.Bone];
        return (at + Vector3.Transform(c.A, turn), at + Vector3.Transform(c.B, turn), c.Radius);
    }

    private static void Capsules() {
        var mesh = TorsoAndArm();
        var fittedFits = new List<CapsuleFit>();
        var fitted = BodyCapsules.Fit(mesh, new[] { "n_hara", "j_ude_a_r" }, b => BoneRest[b], b => ChildAt[b], null, fittedFits);
        Check(fitted.Length == 2 && fitted.Count(c => c.Bone == 0) == 1 && fitted.Count(c => c.Bone == 1) == 1, $"capsules: one each for torso and arm ({fitted.Length})");
        foreach(var (bone, name, a, b, r) in new[] {
                    (0, "torso", new Vector3(0, TorsoLow, 0), new Vector3(0, TorsoHigh, 0), TorsoR),
                    (1, "arm", new Vector3(ArmX, ArmLow, 0), new Vector3(ArmX, ArmHigh, 0), ArmR) }) {
            if(fitted.All(c => c.Bone != bone)) continue;
            var at = Array.FindIndex(fitted, c => c.Bone == bone);
            var (fa, fb, fr) = Posed(fitted[at]);
            var ends = MathF.Min(MathF.Max(Vector3.Distance(fa, a), Vector3.Distance(fb, b)), MathF.Max(Vector3.Distance(fa, b), Vector3.Distance(fb, a)));
            Check(MathF.Abs(fr - r) <= 0.1f * r && ends <= 0.02f && FitsSkin(fittedFits[at], 0.03f),
                $"capsule fit, {name}: radius {fr * 100:0.00} cm (made {r * 100:0.00}), ends {ends * 100:0.00} cm off the ones it was made from ({Fitted(fitted[at], fittedFits[at])})");
        }
        var posed = fitted.Select(Posed).ToArray();
        float Gap(Vector3 p) => BodyCapsules.Gap(p, posed);
        Check(Gap(new Vector3(0, 0, 0)) < -0.1f && Gap(new Vector3(ArmX, 0, 0)) < -0.03f && MathF.Abs(Gap(new Vector3(0, 0.1f, 0.2f)) - 0.07f) < 0.005f &&
              Gap(new Vector3(-0.5f, 0, 0)) > 0.3f && BodyCapsules.Gap(Vector3.Zero, ReadOnlySpan<(Vector3, Vector3, float)>.Empty) == float.MaxValue,
            $"Gap: inside below 0, outside above (torso's middle {Gap(Vector3.Zero) * 100:0.0}, arm's {Gap(new Vector3(ArmX, 0, 0)) * 100:0.0}, 7 cm in front {Gap(new Vector3(0, 0.1f, 0.2f)) * 100:0.0} cm)");

        // a pelvis wider than deep: two capsules side by side and a third between them, the surface close round them (with
        // the two alone, the front and back middle between their round ends was 2.7 cm out on this one, measured)
        var maker = new Maker();
        const float wide = 1.5f;
        maker.Revolve(TorsoRings(), Vector3.Zero, 48, 0, 0, wide: wide);
        var pelvis = maker.Build();
        var splitFits = new List<CapsuleFit>();
        var split = BodyCapsules.Fit(pelvis, new[] { "j_kosi" }, b => BoneRest[b], b => ChildAt[b], null, splitFits);
        var halves = split.Select(Posed).ToArray();
        var side = halves.Length == 3 && halves.Any(c => c.A.X < -0.01f && c.B.X < -0.01f) && halves.Any(c => c.A.X > 0.01f && c.B.X > 0.01f) && halves.Any(c => MathF.Abs(c.A.X) < 0.01f);
        var worst = 0f;
        for(var v = 0; v < pelvis.Rest.Length; v++)
            if(MathF.Abs(pelvis.Rest[v].Y) < TorsoHigh - 0.05f) worst = MathF.Max(worst, MathF.Abs(BodyCapsules.Gap(pelvis.Rest[v], halves)));
        var report = string.Join(", ", halves.Select((c, i) => $"x {(c.A.X + c.B.X) / 2 * 100:0.0} {Fitted(split[i], splitFits[i])}"));
        Check(side && worst < 0.03f && splitFits.All(f => FitsSkin(f, 0.03f)), $"capsule fit, pelvis 39 x 26 cm: three side by side ({report} cm), the skin within {worst * 100:0.0} cm of them");

        // an arm whose skin hangs off its helpers along its length (as the game's does: the shoulder cap off n_hkata, the
        // wrist's end off n_hte): counted for the arm, one capsule the arm's full length - on the arm bone alone it's short
        maker = new Maker();
        maker.Revolve(CapsuleRings(ArmLow, ArmHigh, ArmR, 4, 10), new Vector3(ArmX, 0, 0), 16, 1, 1, boneAt: y => y > 0.08f ? (ushort)2 : y < -0.03f ? (ushort)3 : (ushort)1);
        var limb = maker.Build();
        string[] limbNames = { "n_hara", "j_ude_a_r", "n_hkata_r", "n_hte_r" };
        (Vector3 At, Quaternion Turn)? LimbRest(int b) => b < BoneRest.Length ? BoneRest[b] : null;
        Vector3? LimbChild(int b) => b < ChildAt.Length ? ChildAt[b] : null;
        var foldedFits = new List<CapsuleFit>();
        var folded = BodyCapsules.Fit(limb, limbNames, LimbRest, LimbChild, new[] { 0, 1, 1, 1 }, foldedFits);
        var alone = BodyCapsules.Fit(limb, limbNames, LimbRest, LimbChild);
        var limbOk = folded.Length == 1 && folded[0].Bone == 1;
        var (la, lb, lr) = limbOk ? Posed(folded[0]) : default;
        var limbEnds = limbOk ? MathF.Min(MathF.Max(Vector3.Distance(la, new Vector3(ArmX, ArmLow, 0)), Vector3.Distance(lb, new Vector3(ArmX, ArmHigh, 0))),
            MathF.Max(Vector3.Distance(la, new Vector3(ArmX, ArmHigh, 0)), Vector3.Distance(lb, new Vector3(ArmX, ArmLow, 0)))) : float.MaxValue;
        var aloneArm = alone.Where(c => c.Bone == 1).Select(c => Vector3.Distance(c.A, c.B) + 2 * c.Radius).DefaultIfEmpty(0).Max();
        Check(limbOk && limbEnds <= 0.02f && MathF.Abs(lr - ArmR) <= 0.1f * ArmR && FitsSkin(foldedFits[0], 0.03f),
            $"capsule fit, an arm off its helpers: one capsule, radius {lr * 100:0.00} cm (made {ArmR * 100:0.00}), ends {limbEnds * 100:0.00} cm off " +
            $"({(limbOk ? Fitted(folded[0], foldedFits[0]) : "")}; {folded.Length} capsules; on the arm bone alone {aloneArm * 100:0.0} cm long in all, made {(ArmHigh - ArmLow + 2 * ArmR) * 100:0.0})");

        // a torso of real proportions (30 x 20 cm) up four spine bones 10 cm long, each turned as the game's are (along
        // their X): a bone shorter than four radii is pulled in by a quarter of its length - two capsules a bone, each with a
        // segment (not balls), the skin of each band close round them; the same with a groove down the spine
        const float spineR = 0.1f, spineWide = 1.5f, spineStep = 0.1f, spineLow = -0.2f;
        var spineTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        (Vector3 At, Quaternion Turn)? SpineRest(int b) => b < 4 ? (new Vector3(0, spineLow + spineStep * b, 0), spineTurn) : null;
        Vector3? SpineChild(int b) => b < 4 ? new Vector3(0, spineLow + spineStep * (b + 1), 0) : null;
        ushort SpineBone(float y) => (ushort)Math.Clamp((int)MathF.Floor((y - spineLow) / spineStep), 0, 3);
        (Vector3 A, Vector3 B, float R) SpinePosed(BoneCapsule c) {
            var (at, turn) = SpineRest(c.Bone)!.Value;
            return (at + Vector3.Transform(c.A, turn), at + Vector3.Transform(c.B, turn), c.Radius);
        }
        (SurfaceMesh Mesh, BoneCapsule[] Capsules, List<CapsuleFit> Fits) SpineFit(bool groove) {
            maker = new Maker();
            // (the groove: 2 cm deep down the middle of the back, some 2 cm wide)
            Func<float, float, float>? pressed = groove ? (u, _) => 0.02f * MathF.Exp(-MathF.Pow((u - MathF.PI) / 0.13f, 2)) : null;
            maker.Revolve(CapsuleRings(spineLow, spineLow + 4 * spineStep, spineR, 8, 32), Vector3.Zero, 64, 0, 0, wide: spineWide, pressed: pressed, boneAt: SpineBone);
            var built = maker.Build();
            var fits = new List<CapsuleFit>();
            return (built, BodyCapsules.Fit(built, new[] { "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c" }, SpineRest, SpineChild, null, fits), fits);
        }
        var (spine, spineFit, spineFits) = SpineFit(false);
        var (_, grooved, groovedFits) = SpineFit(true);
        var spinePosed = spineFit.Select(SpinePosed).ToArray();
        foreach(var bone in new[] { 1, 2 }) {
            var own = spineFit.Where(c => c.Bone == bone).Select(SpinePosed).ToArray();
            var shortest = own.Select(c => Vector3.Distance(c.A, c.B)).DefaultIfEmpty(0).Min();
            var pair = own.Length == 2 && own.Any(c => c.A.X < -0.01f) && own.Any(c => c.A.X > 0.01f);
            var bandWorst = 0f;
            for(var v = 0; v < spine.Rest.Length; v++)
                if(spine.FirstTri[v] >= 0 && SpineBone(spine.Rest[v].Y) == bone) bandWorst = MathF.Max(bandWorst, MathF.Abs(BodyCapsules.Gap(spine.Rest[v], spinePosed)));
            var bandReport = string.Join(", ", spineFit.Select((c, i) => (c, i)).Where(x => x.c.Bone == bone).Select(x => $"x {(SpinePosed(x.c).A.X + SpinePosed(x.c).B.X) / 2 * 100:0.0} {Fitted(x.c, spineFits[x.i])}"));
            var fitOk = spineFit.Select((c, i) => (c, i)).Where(x => x.c.Bone == bone).All(x => FitsSkin(spineFits[x.i], 0.03f));
            Check(pair && shortest >= 0.4f * spineStep && bandWorst < 0.03f && fitOk,
                $"capsule fit, spine bone {bone} of a torso 30 x 20 cm, 10 cm long: two side by side ({bandReport}), the skin within {bandWorst * 100:0.0} cm of them");
        }
        var spineMoved = Moved(spineFit, grooved, SpinePosed);
        Check(spineMoved <= 0.005f, $"capsule fit, the spine: the same with a groove down it ({spineMoved * 100:0.00} cm apart at most; with it: " +
            string.Join(", ", grooved.Select((c, i) => $"{c.Bone} {Fitted(c, groovedFits[i])}")) + ")");
    }

    // (a capsule's length x radius (and its fit: the 10th / 50th / 90th percentile of the outermost skin out past it), cm)
    private static string Fitted(BoneCapsule c, CapsuleFit f) =>
        $"{Vector3.Distance(c.A, c.B) * 100:0.0} x {c.Radius * 100:0.0} ({f.P10 * 100:0.0} / {f.P50 * 100:0.0} / {f.P90 * 100:0.0})";

    // (close round its skin: in most directions no more than 2 cm out of it, the skin no more than `most` out of it)
    private static bool FitsSkin(CapsuleFit f, float most) => f.P10 >= -0.02f && f.P90 <= most;

    // (how far two fits of the same capsules are apart: the furthest any end or radius moved, m - MaxValue, not as many)
    private static float Moved(BoneCapsule[] a, BoneCapsule[] b, Func<BoneCapsule, (Vector3 A, Vector3 B, float R)> posed) {
        if(a.Length != b.Length) return float.MaxValue;
        var most = 0f;
        for(var i = 0; i < a.Length; i++) {
            if(a[i].Bone != b[i].Bone) return float.MaxValue;
            var (aa, ab, ar) = posed(a[i]);
            var (ba, bb, br) = posed(b[i]);
            most = MathF.Max(most, MathF.Max(MathF.Max(Vector3.Distance(aa, ba), Vector3.Distance(ab, bb)), MathF.Abs(ar - br)));
        }
        return most;
    }

    // a pelvis as bodies have it, with the bones the game's skeleton has there: j_kosi at the waist's foot (its spine and
    // it start at one spot), the thighs' bones a hand lower and apart. Skin on j_kosi from the waist (1.05) down to the
    // top of the thighs (0.86), the hips wider than the waist, the belly in front; the butt bulging out behind and below
    // on its own bones (iv_shiri_l / _r, as bibo-style bodies have it); below that two thighs, on their own bones, a
    // centimetre apart at the crotch and further apart down to the knee. With inner parts: skin inside it on j_kosi (a
    // tube up the middle from the crotch, as a body mod models there) and a cleft between the butt's two bulges
    private static readonly (Vector3 At, Quaternion Turn)[] PelvisRest = {
        (new(0, 1.0f, 0), Quaternion.Normalize(new Quaternion(-0.5218f, 0.4772f, -0.5218f, 0.4772f))),   // j_kosi (turned as the game's)
        (new(0.085f, 0.9f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2)),          // j_asi_a_l
        (new(-0.085f, 0.9f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2)),         // j_asi_a_r
        (new(0.065f, 0.92f, -0.05f), Quaternion.Identity),                                              // iv_shiri_l
        (new(-0.065f, 0.92f, -0.05f), Quaternion.Identity),                                             // iv_shiri_r
    };
    private static readonly string[] PelvisNames = { "j_kosi", "j_asi_a_l", "j_asi_a_r", "iv_shiri_l", "iv_shiri_r" };
    private const float PelvisLow = 0.86f, PelvisHigh = 1.05f, KneeY = 0.545f;

    private static float Between(float y, params (float Y, float V)[] at) {
        if(y <= at[0].Y) return at[0].V;
        for(var k = 1; k < at.Length; k++)
            if(y <= at[k].Y) return at[k - 1].V + (at[k].V - at[k - 1].V) * (y - at[k - 1].Y) / (at[k].Y - at[k - 1].Y);
        return at[^1].V;
    }

    private static float Butt(float x, float y) {
        var sx = (MathF.Abs(x) - 0.07f) / 0.055f;
        var sy = (y - 0.89f) / 0.05f;
        return 0.055f * MathF.Exp(-sx * sx - sy * sy);
    }

    // (the cleft: 3 cm deep between the bulges, some 3 cm wide)
    private static float Cleft(float x, float y) => 0.03f * MathF.Exp(-MathF.Pow(x / 0.015f, 2) - MathF.Pow((y - 0.89f) / 0.05f, 2));

    private static SurfaceMesh PelvisBody(bool inner) {
        var maker = new Maker();
        const int pelvisRings = 39, cols = 96;
        Vector3 PelvisAt(int i, int j) {
            var u = 2 * MathF.PI * j / cols;
            // (behind, the butt's underside reaches down to its fold over the thighs, 0.83)
            var low = PelvisLow - 0.03f * MathF.Max(0, -MathF.Cos(u)) * MathF.Max(0, -MathF.Cos(u));
            var y = low + (PelvisHigh - low) * i / (pelvisRings - 1);
            var x = Between(y, (0.86f, 0.165f), (0.92f, 0.172f), (0.98f, 0.15f), (1.05f, 0.125f)) * MathF.Sin(u);
            var front = Between(y, (0.86f, 0.09f), (0.95f, 0.1f), (1.05f, 0.09f));
            var z = MathF.Cos(u) >= 0 ? front * MathF.Cos(u) : (0.085f + Butt(x, y) - (inner ? Cleft(x, y) : 0)) * MathF.Cos(u);
            return new Vector3(x, y, z);
        }
        maker.Tube(pelvisRings, cols, PelvisAt, 0, p => p.Z < 0 && Butt(p.X, p.Y) > 0.01f ? (ushort)(p.X >= 0 ? 3 : 4) : (ushort)0);
        // (the crotch: between the thighs' tops, from the belly's foot to the butt's, dipping to 0.83 in the middle - on j_kosi)
        const int crotchRows = 15, crotchCols = 9;
        Vector3 CrotchAt(int i, int j) {
            var z = -0.08f + 0.17f * i / (crotchRows - 1);
            var x = -0.035f + 0.07f * j / (crotchCols - 1);
            return new Vector3(x, 0.83f + 0.03f * (x / 0.035f) * (x / 0.035f) + 0.02f * (z / 0.085f) * (z / 0.085f), z);
        }
        maker.Tube(crotchRows, crotchCols, (i, j) => CrotchAt(i, j), 0, _ => 0);
        // (inside: a tube of 2 cm radius 10 cm up the middle from the crotch)
        if(inner) maker.Tube(11, 16, (i, j) => new Vector3(0.02f * MathF.Sin(2 * MathF.PI * j / 16), 0.83f + 0.01f * i, 0.02f * MathF.Cos(2 * MathF.PI * j / 16)), 0, _ => 0);
        foreach(var side in new[] { 1, -1 }) {
            const int thighRings = 21, thighCols = 48;
            Vector3 ThighAt(int i, int j) {
                var f = (float)i / (thighRings - 1);
                var y = KneeY + 0.01f + (PelvisLow - KneeY - 0.01f) * f;
                var r = 0.058f + (0.08f - 0.058f) * f;
                var u = 2 * MathF.PI * j / thighCols;
                return new Vector3(side * (0.09f - 0.005f * f) + MathF.Sin(u) * r, y, MathF.Cos(u) * r + 0.01f * (1 - f));
            }
            maker.Tube(thighRings, thighCols, ThighAt, 1, _ => side > 0 ? (ushort)1 : (ushort)2);
        }
        return SurfaceMesh.Build(maker.Source, b => b < PelvisRest.Length ? PelvisRest[b] : null);
    }

    private static (Vector3 A, Vector3 B, float R) PelvisPosed(BoneCapsule c) {
        var (at, turn) = PelvisRest[c.Bone];
        return (at + Vector3.Transform(c.A, turn), at + Vector3.Transform(c.B, turn), c.Radius);
    }

    private static void PelvisFit() {
        Vector3? Child(int b) => b == 0 ? (PelvisRest[1].At + PelvisRest[2].At) / 2 : b is 1 or 2 ? new Vector3(PelvisRest[b].At.X * 1.06f, KneeY, 0.01f) : null;
        (Vector3 At, Quaternion Turn)? Rest(int b) => b < PelvisRest.Length ? PelvisRest[b] : null;
        // (the butt counted for the pelvis, as the game's glue does: SkinSurfaceGame.cs CapsuleBoneFor)
        (BoneCapsule[] Capsules, List<CapsuleFit> Fits) FitBody(bool inner) {
            var fits = new List<CapsuleFit>();
            return (BodyCapsules.Fit(PelvisBody(inner), PelvisNames, Rest, Child, new[] { 0, 1, 2, 0, 0 }, fits), fits);
        }
        string Report((BoneCapsule[] Capsules, List<CapsuleFit> Fits) fit) =>
            string.Join("; ", fit.Capsules.Select((c, i) => $"{PelvisNames[c.Bone]} x {(PelvisPosed(c).A.X + PelvisPosed(c).B.X) / 2 * 100:0.0} {Fitted(c, fit.Fits[i])}"));
        var plain = FitBody(false);
        var full = FitBody(true);
        // (the pelvis's and the thighs' tops: the skin up to 4 cm out of them in a tenth of the directions)
        Check(full.Capsules.Count(c => c.Bone == 0) == 3 && full.Fits.All(f => FitsSkin(f, 0.04f)),
            $"capsule fit, a pelvis with hips, butt and thighs (length x radius (p10 / p50 / p90 of the skin out of it), cm): {Report(full)}");
        var moved = Moved(plain.Capsules, full.Capsules, PelvisPosed);
        Check(moved <= 0.005f, $"capsule fit, the pelvis: the same with skin inside it and the butt's cleft as without ({moved * 100:0.00} cm apart at most; without: {Report(plain)})");
    }

    // ---- decimation

    private const float Cell = 0.006f;   // (as the plugin decimates)

    /// <summary>A flat sheet of 1 mm squares, <paramref name="size"/> wide, at height <paramref name="z"/>; wound facing +Z, or -Z.</summary>
    private static void Sheet(SurfaceSource source, float size, float z, bool up, int model) {
        var n = (int)MathF.Round(size / 0.001f);
        var first = source.Rest.Count;
        ushort[] bones = { 0 };
        byte[] weights = { 255 };
        for(var i = 0; i <= n; i++)
            for(var j = 0; j <= n; j++) source.AddVertex(new Vector3(i * 0.001f, j * 0.001f, z), bones, weights, 0, 0, 255, true, model, -1);
        int Id(int i, int j) => first + i * (n + 1) + j;
        for(var i = 0; i < n; i++)
            for(var j = 0; j < n; j++) {
                if(up) { source.AddTri(Id(i, j), Id(i + 1, j), Id(i, j + 1)); source.AddTri(Id(i + 1, j), Id(i + 1, j + 1), Id(i, j + 1)); }
                else { source.AddTri(Id(i, j), Id(i, j + 1), Id(i + 1, j)); source.AddTri(Id(i + 1, j), Id(i, j + 1), Id(i + 1, j + 1)); }
            }
    }

    private static void Decimation() {
        // a ball 10 cm across, 1 mm between its vertices, made of two halves (two meshes) meeting at its middle
        const float r = 0.05f;
        const int rows = 158, cols = 314;
        var rings = new List<(float Y, float R)>();
        for(var k = 0; k <= rows; k++) { var a = -MathF.PI / 2 + MathF.PI * k / rows; rings.Add((r * MathF.Sin(a), r * MathF.Cos(a))); }
        var maker = new Maker();
        maker.Revolve(rings.GetRange(rows / 2, rows / 2 + 1), Vector3.Zero, cols, 0, 0);
        maker.Revolve(rings.GetRange(0, rows / 2 + 1), Vector3.Zero, cols, 1, 0);
        var dense = maker.Source;
        var clock = Stopwatch.StartNew();
        var small = dense.Decimate(Cell);
        var took = clock.Elapsed.TotalMilliseconds;
        var mesh = SurfaceMesh.Build(small, b => b < BoneRest.Length ? BoneRest[b] : null);
        var expected = 4 * MathF.PI * r * r / (Cell * Cell);
        Console.WriteLine($"     ball 1 mm: {dense.Rest.Count} vertices, {dense.Tri.Count / 3} triangles -> {small.Rest.Count} vertices, {small.Tri.Count / 3} triangles at {Cell * 1000:0} mm ({took:0} ms)");
        Check(small.Rest.Count >= expected / 5 && small.Rest.Count <= expected * 5,
            $"decimated ball: {small.Rest.Count} vertices, between a fifth and five times area / cell² ({expected:0})");
        var off = small.Rest.Max(p => MathF.Abs(p.Length() - r));
        Check(off < 1e-5f, $"decimated ball: every vertex on the ball's surface ({off * 1000:0.0000} mm off at most)");
        Check(mesh.PieceCount == 1 && mesh.Sign[0] == 1 && !mesh.Sheet[0],
            $"decimated ball: one piece across the seam of its two meshes, wound out ({mesh.PieceCount} pieces, sign {mesh.Sign[0]})");
        var worst = WorstNormal(mesh, _ => true, p => Vector3.Normalize(p));
        Check(worst > 0, $"decimated ball: every normal points out (worst agreement {worst:0.000})");
        var edges = new Dictionary<(int, int), int>();
        for(var t = 0; t < mesh.TriCount; t++)
            for(var k = 0; k < 3; k++) {
                var edge = (mesh.Weld[mesh.Tri[t * 3 + k]], mesh.Weld[mesh.Tri[t * 3 + (k + 1) % 3]]);
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        var open = edges.Count(e => edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1)) != e.Value);        Check(open == 0, $"decimated ball: closed - each edge as often one way round as the other ({open} edges not)");
        // the near side from four sides, within a cell of the ball's true surface
        var all = AllTris(mesh);
        var screen = new Vector2[mesh.Rest.Length];
        var depth = new float[mesh.Rest.Length];
        var ok = new bool[mesh.Rest.Length];
        foreach(var from in new[] { new Vector3(0, 0.02f, 0.3f), new Vector3(0, -0.02f, -0.3f), new Vector3(0.3f, 0.01f, 0.05f), new Vector3(-0.3f, 0, -0.04f) }) {
            var camera = Camera.Looking(from, Vector3.Zero);
            ProjectAll(mesh, camera, screen, depth, ok);
            int spots = 0, wrong = 0;
            var furthest = 0f;
            for(var y = Camera.MidY - 300; y <= Camera.MidY + 300; y += 6)
                for(var x = Camera.MidX - 300; x <= Camera.MidX + 300; x += 6) {
                    var s = new Vector2(x, y);
                    var dir = camera.Ray(s);
                    var b = Vector3.Dot(camera.At, dir);
                    var disc = b * b - (camera.At.LengthSquared() - r * r);
                    if(disc < 0) continue;
                    var truth = camera.At + dir * (-b - MathF.Sqrt(disc));
                    if(Vector3.Dot(Vector3.Normalize(truth), -dir) < 0.2f) continue;   // (the outline: the facets are inside the ball there)
                    spots++;
                    if(!mesh.HitAt(s, all, screen, depth, ok, null, out var tri, out var bary, out _) || !Facing(mesh, tri, camera)) { wrong++; continue; }
                    var distance = Vector3.Distance(mesh.RestAt(tri, bary), truth);
                    furthest = MathF.Max(furthest, distance);
                    if(distance > Cell) wrong++;
                }
            Check(spots > 1000 && wrong == 0, $"decimated ball, HitAt from {from}: the near side within a cell of the true hit ({spots} spots, {wrong} wrong, {furthest * 1000:0.00} mm off at most)");
        }

        // two sheets 3 mm apart (one mesh), facing away from each other - as a cloth and its lining, in one cube of a cell
        var layers = new SurfaceSource();
        Sheet(layers, 0.06f, 0.0045f, true, 0);
        Sheet(layers, 0.06f, 0.0015f, false, 0);
        var apart = layers.Decimate(Cell);
        bool Upper(int v) => apart.Rest[v].Z > 0.003f;
        var across = 0;
        int upper = 0, lower = 0;
        for(var t = 0; t + 2 < apart.Tri.Count; t += 3) {
            bool a = Upper(apart.Tri[t]), b = Upper(apart.Tri[t + 1]), c = Upper(apart.Tri[t + 2]);
            if(a != b || b != c) across++;
            else if(a) upper++;
            else lower++;
        }
        Console.WriteLine($"     two sheets 1 mm: {layers.Rest.Count} vertices, {layers.Tri.Count / 3} triangles -> {apart.Rest.Count} vertices, {apart.Tri.Count / 3} triangles");
        Check(across == 0 && upper > 50 && lower > 50, $"decimated sheets 3 mm apart, facing apart: two layers still, nothing merged across ({upper} / {lower} triangles, {across} across)");

        // a two-sided card: two layers at one spot (each its own vertices), wound opposite ways - both sides stay
        var card = new SurfaceSource();
        Sheet(card, 0.06f, 0.002f, true, 0);
        Sheet(card, 0.06f, 0.002f, false, 0);
        var sides = card.Decimate(Cell);
        int front = 0, behind = 0;
        for(var t = 0; t + 2 < sides.Tri.Count; t += 3) {
            var z = Vector3.Cross(sides.Rest[sides.Tri[t + 1]] - sides.Rest[sides.Tri[t]], sides.Rest[sides.Tri[t + 2]] - sides.Rest[sides.Tri[t]]).Z;
            if(z > 0) front++; else if(z < 0) behind++;
        }
        Check(front > 50 && front == behind, $"decimated two-sided card (two layers at one spot): both sides still there ({front} / {behind} triangles)");

        // two meshes half a millimetre apart, each with its own cell (as the hair is decimated coarser than the skin)
        var two = new SurfaceSource();
        Sheet(two, 0.06f, 0, true, 0);
        Sheet(two, 0.06f, 0.0005f, true, 1);
        var each = two.Decimate(Cell, out var eachTaken, model => model == 1 ? 2 * Cell : Cell);
        int fine = 0, rough = 0, mixed = 0, moved = 0;
        for(var v = 0; v < each.Rest.Count; v++) {
            if(each.Model[v] == 0) fine++; else rough++;
            if(two.Model[eachTaken[v]] != each.Model[v]) moved++;
        }
        for(var t = 0; t + 2 < each.Tri.Count; t += 3)
            if(each.Model[each.Tri[t]] != each.Model[each.Tri[t + 1]] || each.Model[each.Tri[t + 1]] != each.Model[each.Tri[t + 2]]) mixed++;
        // (60 mm in cells of 6 mm: 11 a side, the last one at the edge; of 12 mm: 6)
        Check(fine >= 81 && fine <= 150 && rough >= 16 && rough <= 49 && mixed == 0 && moved == 0,
            $"decimated with a cell per mesh: {fine} vertices at {Cell * 1000:0} mm, {rough} at {2 * Cell * 1000:0} mm, none merged across ({mixed} triangles across, {moved} moved)");

        // a mesh already coarser than a cell - its vertices further apart than a cube's diagonal everywhere, poles included: as it was
        var coarse = new Maker();
        coarse.Revolve(CapsuleRings(TorsoLow, TorsoHigh, TorsoR, 3, 8), Vector3.Zero, 12, 0, 0, copies: false);
        coarse.Revolve(CapsuleRings(ArmLow, ArmHigh, ArmR, 2, 6), new Vector3(ArmX, 0, 0), 8, 1, 1, copies: false);
        var same = coarse.Source.Decimate(Cell);
        Check(same.Rest.Count == coarse.Source.Rest.Count && same.Tri.Count == coarse.Source.Tri.Count,
            $"decimating a mesh coarser than a cell: unchanged ({coarse.Source.Rest.Count} -> {same.Rest.Count} vertices, {coarse.Source.Tri.Count / 3} -> {same.Tri.Count / 3} triangles)");
        var withCopies = TorsoAndArmSource().Decimate(Cell);
        Console.WriteLine($"     torso and arm as exported (seam and pole copies): {TorsoAndArmSource().Rest.Count} -> {withCopies.Rest.Count} vertices");
    }

    // ---- skin the points leave out (no kind: the shoulder cap, the elbow, the hands)

    private const float BandLow = 0.04f, BandHigh = 0.10f;   // (a band round the torso with no kind, as the shoulders are)

    /// <summary>A torso fine enough to be decimated (about 3 mm between its vertices) with a band of no kind round it; or,
    /// without <paramref name="band"/>, with the band's triangles left out - as the surface was built before skin with no
    /// kind went into it (a triangle with a corner that wasn't a point: none).</summary>
    private static SurfaceSource BandedTorso(bool band) {
        var maker = new Maker();
        maker.Revolve(CapsuleRings(TorsoLow, TorsoHigh, TorsoR, 40, 160), Vector3.Zero, 256, 0, 0);
        var source = maker.Source;
        bool InBand(int v) => source.Rest[v].Y > BandLow && source.Rest[v].Y < BandHigh;
        if(band) {
            for(var v = 0; v < source.Rest.Count; v++) if(InBand(v)) source.Kind[v] = SurfaceSource.NoKind;
            return source;
        }
        var kept = new List<int>();
        for(var t = 0; t + 2 < source.Tri.Count; t += 3)
            if(!InBand(source.Tri[t]) && !InBand(source.Tri[t + 1]) && !InBand(source.Tri[t + 2])) kept.AddRange(new[] { source.Tri[t], source.Tri[t + 1], source.Tri[t + 2] });
        source.Tri.Clear();
        source.Tri.AddRange(kept);
        return source;
    }

    /// <summary>Of a grid of spots (8 px apart) over a mesh seen from a camera: how many are on it, and how many of those
    /// show the inside of a piece that isn't a sheet - what the pick sees through a hole. (A triangle seen within about 12°
    /// of edge on is neither side: the grid's first column lies right on a straight view's outline, where the near and
    /// far triangles meet - measured: about 50 a view either way, the torso closed or not.)</summary>
    private static (int Spots, int Inside) InsideSeen(SurfaceMesh mesh, Camera camera) {
        var all = AllTris(mesh);
        var screen = new Vector2[mesh.Rest.Length];
        var depth = new float[mesh.Rest.Length];
        var ok = new bool[mesh.Rest.Length];
        ProjectAll(mesh, camera, screen, depth, ok);
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        for(var v = 0; v < screen.Length; v++) if(ok[v] && mesh.FirstTri[v] >= 0) { low = Vector2.Min(low, screen[v]); high = Vector2.Max(high, screen[v]); }
        int spots = 0, inside = 0;
        for(var y = low.Y; y <= high.Y; y += 8)
            for(var x = low.X; x <= high.X; x += 8) {
                if(!mesh.HitAt(new Vector2(x, y), all, screen, depth, ok, null, out var tri, out _, out _)) continue;
                spots++;
                if(Vector3.Dot(mesh.FaceNormal(tri), Vector3.Normalize(camera.At - Middle(mesh, tri))) < -0.2f && !mesh.Sheet[mesh.PieceOf(tri)]) inside++;
            }
        return (spots, inside);
    }

    private static void NoKindBand() {
        SurfaceMesh BuildOf(SurfaceSource source) => SurfaceMesh.Build(source.Decimate(Cell), b => b < BoneRest.Length ? BoneRest[b] : null);
        var mesh = BuildOf(BandedTorso(true));
        int noKind = 0, misplaced = 0;
        for(var v = 0; v < mesh.Rest.Length; v++) {
            var y = mesh.Rest[v].Y;
            var none = mesh.Kind[v] == SurfaceSource.NoKind;
            if(none) noKind++;
            // (a cell's group on the band's rim can take either: only well inside or outside it is judged)
            if(none ? y < BandLow - Cell || y > BandHigh + Cell : y > BandLow + Cell && y < BandHigh - Cell) misplaced++;
        }
        var edges = new Dictionary<(int, int), int>();
        for(var t = 0; t < mesh.TriCount; t++)
            for(var k = 0; k < 3; k++) {
                var edge = (mesh.Weld[mesh.Tri[t * 3 + k]], mesh.Weld[mesh.Tri[t * 3 + (k + 1) % 3]]);
                edges[edge] = edges.GetValueOrDefault(edge) + 1;
            }
        var open = edges.Count(e => edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1)) != e.Value);
        Check(mesh.PieceCount == 1 && mesh.Sign[0] == 1 && !mesh.Sheet[0] && open == 0 && noKind > 100 && misplaced == 0,
            $"torso with a band of no kind, decimated: one closed piece, wound out ({mesh.PieceCount} pieces, sign {mesh.Sign[0]}, {open} open edges; " +
            $"{noKind} of {mesh.Rest.Length} vertices with no kind, {misplaced} off the band)");
        // (from six sides: straight on, and from above and below, where a hole round the body is seen into)
        var froms = new[] {
            new Vector3(0, 0.07f, 1.6f), new Vector3(0, 0.07f, -1.6f), new Vector3(-1.6f, 0.07f, 0.1f), new Vector3(1.6f, 0.07f, -0.1f),
            new Vector3(0.9f, 1.3f, 0.8f), new Vector3(-0.8f, -1.2f, 0.9f),
        };
        var at = new Vector3(0, 0.07f, 0);
        var seen = froms.Select(from => InsideSeen(mesh, Camera.Looking(from, at))).ToArray();
        Check(seen.All(s => s.Spots > 500 && s.Inside == 0),
            $"torso with a band of no kind, HitAt from six sides: never a triangle's inside (spots / inside: {string.Join(", ", seen.Select(s => $"{s.Spots} / {s.Inside}"))})");
        var holed = BuildOf(BandedTorso(false));
        var through = froms.Select(from => InsideSeen(holed, Camera.Looking(from, at))).ToArray();
        Check(holed.PieceCount == 2 && through.Any(s => s.Inside > 0),
            $"the same torso with the band left out (as before): seen into through the hole ({holed.PieceCount} pieces; spots / inside: {string.Join(", ", through.Select(s => $"{s.Spots} / {s.Inside}"))})");

        // a sheet whose cells mix no kind and a kind (a few of each 6 x 6 with one): every cell comes out with the kind
        var mixed = new SurfaceSource();
        Sheet(mixed, 0.06f, 0, true, 0);
        for(var v = 0; v < mixed.Rest.Count; v++) if((v / 61 + v % 61) % 7 != 0) mixed.Kind[v] = SurfaceSource.NoKind;
        var decimated = mixed.Decimate(Cell);
        int withKind = 0, without = 0, inner = 0;
        for(var v = 0; v < decimated.Rest.Count; v++) {
            if(decimated.Kind[v] != SurfaceSource.NoKind) { withKind++; continue; }
            without++;
            // (only the far edge's cells, a row of 6 or a single vertex, can have no member with a kind)
            if(decimated.Rest[v].X < 0.0595f && decimated.Rest[v].Y < 0.0595f) inner++;
        }
        Check(withKind >= 81 && inner == 0,
            $"decimated, cells mixing no kind and a kind: the kind ({withKind} vertices with it, {without} without - {inner} of those not on the far edge)");
    }

    private static void Cost() {
        var mesh = TorsoAndArm();
        var all = AllTris(mesh);
        var screen = new Vector2[mesh.Rest.Length];
        var depth = new float[mesh.Rest.Length];
        var ok = new bool[mesh.Rest.Length];
        var camera = Camera.Looking(new Vector3(0, 0.1f, 1.6f), Vector3.Zero);
        ProjectAll(mesh, camera, screen, depth, ok);
        camera.Project(new Vector3(0.05f, 0.1f, TorsoR), out var s, out _);
        Func<int, bool> opaque = t => t >= 0;
        var p = new Vector3(0.05f, 0.1f, TorsoR + 0.02f);
        mesh.HitAt(s, all, screen, depth, ok, opaque, out _, out _, out _);
        mesh.Closest(p, all, mesh.Rest, opaque, out _, out _, out _);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for(var k = 0; k < 100; k++) {
            mesh.HitAt(s, all, screen, depth, ok, opaque, out _, out _, out _);
            mesh.Closest(p, all, mesh.Rest, opaque, out _, out _, out _);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0, $"HitAt and Closest allocate nothing ({allocated} bytes over 100 calls)");
        var clock = Stopwatch.StartNew();
        for(var k = 0; k < 2000; k++) mesh.HitAt(s, all, screen, depth, ok, null, out _, out _, out _);
        var hit = clock.Elapsed.TotalMilliseconds / 2000;
        clock.Restart();
        for(var k = 0; k < 2000; k++) mesh.Closest(p, all, mesh.Rest, null, out _, out _, out _);
        var closest = clock.Elapsed.TotalMilliseconds / 2000;
        var reached = new List<int>();
        mesh.Closest(new Vector3(0, 0.1f, TorsoR), all, mesh.Rest, null, out var tri, out var bary, out _);
        mesh.Flood(tri, bary, 0.16f, null, reached);
        clock.Restart();
        for(var k = 0; k < 200; k++) mesh.Flood(tri, bary, 0.16f, null, reached);
        var flood = clock.Elapsed.TotalMilliseconds / 200;
        // (a landing's flood on a torso as fine as the plugin decimates the skin, 6 mm: thousands reached, thinned to 450)
        var maker = new Maker();
        maker.Revolve(CapsuleRings(TorsoLow, TorsoHigh, TorsoR, 24, 84), Vector3.Zero, 136, 0, 0);
        var fine = maker.Build();
        fine.Closest(new Vector3(0, 0.1f, TorsoR), AllTris(fine), fine.Rest, null, out var fineTri, out var fineBary, out _);
        var thinned = new List<int>();
        fine.Flood(fineTri, fineBary, 0.16f, null, thinned);
        var fineReached = thinned.Count;
        clock.Restart();
        for(var k = 0; k < 50; k++) { fine.Flood(fineTri, fineBary, 0.16f, null, thinned); SurfaceMesh.Thin(thinned, 450); }
        var fineFlood = clock.Elapsed.TotalMilliseconds / 50;
        Console.WriteLine($"     a landing's flood at 6 mm: {fineReached} reached in 16 cm, thinned to {thinned.Count}: {fineFlood * 1000:0} µs");
        clock.Restart();
        TorsoAndArm();
        var build = clock.Elapsed.TotalMilliseconds;
        Console.WriteLine($"     cost on {mesh.TriCount} triangles, {mesh.Rest.Length} vertices: HitAt {hit * 1000:0.0} µs, Closest {closest * 1000:0.0} µs, " +
                          $"Flood 16 cm ({reached.Count} reached) {flood * 1000:0.0} µs, Build {build:0.0} ms; {mesh.Bytes} bytes ({(float)mesh.Bytes / mesh.Rest.Length:0} a vertex)");
    }
}
