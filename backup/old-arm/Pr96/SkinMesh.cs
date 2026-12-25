using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Your own skin as it's drawn: its triangles, for your own hand to lie on. The skin points (SkinCloud.Vertices) are
// thinned to one every 12 mm: fine to pick a spot with, but how far off the skin a fingertip is came out 3 to 6 mm wrong
// for one reading in five near it, whichever way they were averaged (measured 2026-12-21 against the triangles of a worn
// outfit) - and a hand laid by the lowest of many such readings hovered. Only your own body's are kept, and only the
// patches under the hand are worked out each frame.
public sealed partial class Plugin {
    private sealed class SkinMesh {
        // the points at rest, each with where its bones start in Bones / Weights (one more start at the end)
        public readonly List<Vector3> Rest = new(), Normal = new();
        public readonly List<int> From = new() { 0 }, Bones = new(), Model = new(), Side = new();
        public readonly List<float> Weights = new();
        public readonly List<bool> ArmEnd = new();
        public readonly List<int> Triangles = new();
        public SkinPatch[] Patches = Array.Empty<SkinPatch>();
        public (int Side, bool ArmEnd, float Radius)[] PatchIs = Array.Empty<(int, bool, float)>();   // (theirs, in a row: a landing goes through them all)
        // (the bones moved from rest to now, of the patches under a hand: by their place in SkinCloud.BoneNames)
        public Matrix4x4[] Moved = Array.Empty<Matrix4x4>();
        public bool[] MovedOk = Array.Empty<bool>();
        // (the points once more, one patch's after another - SkinPatch.First: read in a row when a patch is posed)
        public BoundPoints Laid = BoundPoints.None, Middles = BoundPoints.None;   // (...and each patch's middle point)

        public int Add(Vector3 rest, Vector3 normal, List<int> bones, List<float> weights, int model, int side, bool armEnd) {
            Rest.Add(rest); Normal.Add(normal); Model.Add(model); Side.Add(side); ArmEnd.Add(armEnd);
            Bones.AddRange(bones); Weights.AddRange(weights);
            From.Add(Bones.Count);
            return Rest.Count - 1;
        }

        /// <summary>A point as its bones have it now.</summary>
        public Vector3 Now(int point) {
            Vector3 at = default, rest = Rest[point];
            var total = 0f;
            var end = From[point + 1];
            for(var k = From[point]; k < end; k++) {
                var bone = Bones[k];
                if(!MovedOk[bone]) continue;
                var weight = Weights[k];
                at += Vector3.Transform(rest, Moved[bone]) * weight;
                total += weight;
            }
            return total > 0.01f ? at / total : new Vector3(float.NaN);
        }

        /// <summary>...and which way it faces (not of length one).</summary>
        public Vector3 Facing(int point) {
            var facing = Vector3.Zero;
            for(var k = From[point]; k < From[point + 1]; k++)
                if(MovedOk[Bones[k]]) facing += Vector3.TransformNormal(Normal[point], Moved[Bones[k]]) * Weights[k];
            return facing;
        }
    }

    // points at rest and the bones each hangs on, in a row: Bones / Weights from From[k] up to From[k + 1]
    private sealed class BoundPoints {
        public static readonly BoundPoints None = new(Array.Empty<Vector3>(), new[] { 0 }, Array.Empty<int>(), Array.Empty<float>());
        public readonly Vector3[] Rest;
        public readonly int[] From, Bones;
        public readonly float[] Weights;
        public BoundPoints(Vector3[] rest, int[] from, int[] bones, float[] weights) { Rest = rest; From = from; Bones = bones; Weights = weights; }

        /// <summary>These of a mesh's points.</summary>
        public static BoundPoints Of(SkinMesh mesh, List<int> points) => Of(points.ConvertAll(p =>
            (mesh.Rest[p], mesh.Bones.GetRange(mesh.From[p], mesh.From[p + 1] - mesh.From[p]).ToArray(), mesh.Weights.GetRange(mesh.From[p], mesh.From[p + 1] - mesh.From[p]).ToArray())));

        public static BoundPoints Of(List<(Vector3 At, int[] Bones, float[] Weights)> points) {
            var from = new int[points.Count + 1];
            var bones = new List<int>();
            var weights = new List<float>();
            for(var k = 0; k < points.Count; k++) {
                bones.AddRange(points[k].Bones);
                weights.AddRange(points[k].Weights.AsSpan(0, points[k].Bones.Length));
                from[k + 1] = bones.Count;
            }
            return new BoundPoints(points.ConvertAll(p => p.At).ToArray(), from, bones.ToArray(), weights.ToArray());
        }

        /// <summary>A point as its bones have it now (SkinMesh.Now).</summary>
        public Vector3 Now(int k, Matrix4x4[] moved, bool[] movedOk) {
            Vector4 at = default;
            var rest = Rest[k];
            var total = 0f;
            var end = From[k + 1];
            for(var b = From[k]; b < end; b++) {
                var bone = Bones[b];
                if(!movedOk[bone]) continue;
                var weight = Weights[b];
                at += Moved(rest, ref moved[bone]) * weight;
                total += weight;
            }
            return total > 0.01f ? (at / total).AsVector3() : new Vector3(float.NaN);
        }
    }

    // balls eight at a time (eight x, eight y, eight z, eight radii, the next eight...; the last eight filled up with none): which of
    // them could matter is seen in one go. Only a sieve - it lets through a hair more than it has to, what's let through is looked at as before
    private static class Balls8 {
        public const float More = 1.0001f, Hair = 1e-5f;

        public static float[] Make(int count) {
            var eights = new float[(count + 7) / 8 * 32];
            Array.Fill(eights, float.NaN);
            return eights;
        }

        public static void Set(float[] eights, int k, Vector3 at, float radius) {
            var i = (k >> 3) * 32 + (k & 7);
            (eights[i], eights[i + 8], eights[i + 16], eights[i + 24]) = (at.X, at.Y, at.Z, radius);
        }

        /// <summary>Which of the eight from <paramref name="i"/> on come nearer to a point than <paramref name="best"/> (a bit each).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Nearer(float[] eights, int i, Vector3 p, float best) {
            var (x, y, z, r) = Off(eights, i, p);
            var reach = r + Vector256.Create(best);
            return Vector256.LessThan(x * x + y * y + z * z, reach * reach * More).ExtractMostSignificantBits();
        }

        /// <summary>...which a line from a point meets, from <paramref name="least"/> to <paramref name="most"/> along it.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Met(float[] eights, int i, Vector3 p, Vector3 way, float least, float most) {
            var (x, y, z, r) = Off(eights, i, p);
            var along = x * way.X + y * way.Y + z * way.Z;
            var far = x * x + y * y + z * z;
            var hair = Vector256.Create(Hair);
            return (Vector256.LessThan(along - r, Vector256.Create(most) + hair) & Vector256.GreaterThan(along + r, Vector256.Create(least) - hair) &
                Vector256.LessThan(far - along * along, r * r + far * Hair + hair * Hair)).ExtractMostSignificantBits();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static (Vector256<float> X, Vector256<float> Y, Vector256<float> Z, Vector256<float> R) Off(float[] eights, int i, Vector3 p) {
            ref var eight = ref eights.AsSpan(i, 32)[0];
            return (Vector256.LoadUnsafe(ref eight) - Vector256.Create(p.X), Vector256.LoadUnsafe(ref eight, 8) - Vector256.Create(p.Y), Vector256.LoadUnsafe(ref eight, 16) - Vector256.Create(p.Z),
                Vector256.LoadUnsafe(ref eight, 24));
        }
    }

    // the patches of your skin round where a hand lies, their middles in a row: every pad of the hand looks through all of them, each frame
    private sealed class SkinNear {
        public int[] Patches = Array.Empty<int>();     // (into the mesh's)
        public int[] Bones = Array.Empty<int>();       // (all their points hang on)
        public Vector4[] Middle = Array.Empty<Vector4>();   // (each one's middle now, and how far its points are from it)
        public float[] Eights = Array.Empty<float>();       // (the same: Balls8)

        /// <summary>How near anything of one of them could be to a point.</summary>
        public float CouldBe(int k, Vector3 p) => Vector3.Distance(p, Middle[k].AsVector3()) - Middle[k].W;
    }

    // a few square cm of it, on one piece and one limb: what's worked out, or left alone, at a time
    private sealed class SkinPatch {
        public int[] Points = Array.Empty<int>();      // (into the mesh's)
        public int[] Triangles = Array.Empty<int>();   // (three each, into Points)
        public int[] Bones = Array.Empty<int>();       // (all its points hang on)
        public int Middle, Side;                       // the point in its middle (into the mesh's); whose arm it's on (0 left, 1 right; -1 neither)
        public bool ArmEnd;                            // (SkinVertex.ArmEnd: there only for a hand on that arm)
        public float Radius;                           // ...and how far from that its furthest point is
        public int First;                              // (its points' place in the mesh's Laid)
        public int PosedFor = -1;                      // (worked out for this reading of the skin under a hand)
        public Vector3[] At = Array.Empty<Vector3>();
        public Vector4[] Balls = Array.Empty<Vector4>();   // (each triangle's middle, and how far its corners are from it)
        public float[] Eights = Array.Empty<float>();      // (the same: Balls8)
    }

    private const float SkinPatchSize = 0.024f;     // (a patch: a cube this big at rest)
    private const float SkinPatchStretch = 1.25f;   // (skin stretched over a bent joint: its points this much further apart at most)
    private const float MeshReach = LayGiveUp;      // skin further off than this isn't looked for: nothing of the hand goes for it

    /// <summary>The kept triangles made into patches, those another piece lies over left out (the skin under a top: the
    /// hand lies on the top). Off the game's thread, once.</summary>
    private static void MakeSkinPatches(SkinMesh mesh) {
        var rest = CollectionsMarshal.AsSpan(mesh.Rest);
        var triangles = CollectionsMarshal.AsSpan(mesh.Triangles);
        const float Cube = 0.02f;
        static int At(float v) => (int)MathF.Floor(v / Cube);
        var byCube = new Dictionary<long, List<int>>();
        for(var t = 0; t < triangles.Length; t += 3) {
            Vector3 a = rest[triangles[t]], b = rest[triangles[t + 1]], c = rest[triangles[t + 2]];
            Vector3 low = Vector3.Min(a, Vector3.Min(b, c)), high = Vector3.Max(a, Vector3.Max(b, c));
            if(Vector3.DistanceSquared(low, high) > 0.2f * 0.2f) continue;   // (one that big isn't skin)
            for(var x = At(low.X); x <= At(high.X); x++) for(var y = At(low.Y); y <= At(high.Y); y++) for(var z = At(low.Z); z <= At(high.Z); z++) {
                var key = GridKey(x, y, z);
                if(!byCube.TryGetValue(key, out var there)) byCube[key] = there = new();
                there.Add(t);
            }
        }
        // (straight out of the skin from here: another piece's triangle in the way, facing out too)
        bool Covered(Vector3 from, Vector3 outward, int model) {
            Span<long> seen = stackalloc long[4];
            var count = 0;
            for(var step = 0; step < 4; step++) {
                var p = from + outward * (CoverLeast + (CoverMost - CoverLeast) * step / 3f);
                var key = GridKey(At(p.X), At(p.Y), At(p.Z));
                var known = false;
                for(var k = 0; k < count; k++) known |= seen[k] == key;
                if(known) continue;
                seen[count++] = key;
                if(!byCube.TryGetValue(key, out var there)) continue;
                foreach(var t in there) {
                    if(mesh.Model[mesh.Triangles[t]] == model) continue;
                    Vector3 a = mesh.Rest[mesh.Triangles[t]], b = mesh.Rest[mesh.Triangles[t + 1]], c = mesh.Rest[mesh.Triangles[t + 2]];
                    Vector3 ab = b - a, ac = c - a;
                    var h = Vector3.Cross(outward, ac);
                    var det = Vector3.Dot(ab, h);
                    if(MathF.Abs(det) < 1e-12f) continue;
                    var s = from - a;
                    var u = Vector3.Dot(s, h) / det;
                    if(u < 0 || u > 1) continue;
                    var q = Vector3.Cross(s, ab);
                    var v = Vector3.Dot(outward, q) / det;
                    if(v < 0 || u + v > 1) continue;
                    var over = Vector3.Dot(ac, q) / det;
                    if(over >= CoverLeast && over <= CoverMost && Vector3.Dot(mesh.Normal[mesh.Triangles[t]], outward) > 0.3f) return true;
                }
            }
            return false;
        }
        var patches = new Dictionary<(long Cube, int Model, int Side, bool ArmEnd), List<int>>();
        for(var t = 0; t < triangles.Length; t += 3) {
            var middle = (rest[triangles[t]] + rest[triangles[t + 1]] + rest[triangles[t + 2]]) / 3;
            var outward = mesh.Normal[triangles[t]] + mesh.Normal[triangles[t + 1]] + mesh.Normal[triangles[t + 2]];
            if(outward.LengthSquared() < 1e-6f || !float.IsFinite(middle.X + middle.Y + middle.Z)) continue;
            var model = mesh.Model[triangles[t]];
            if(Covered(middle, Vector3.Normalize(outward), model)) continue;
            var key = (GridKey((int)MathF.Floor(middle.X / SkinPatchSize), (int)MathF.Floor(middle.Y / SkinPatchSize), (int)MathF.Floor(middle.Z / SkinPatchSize)), model, mesh.Side[triangles[t]],
                mesh.ArmEnd[triangles[t]] || mesh.ArmEnd[triangles[t + 1]] || mesh.ArmEnd[triangles[t + 2]]);
            if(!patches.TryGetValue(key, out var mine)) patches[key] = mine = new();
            mine.Add(t);
        }
        var made = new List<SkinPatch>(patches.Count);
        var laid = new List<int>();
        var place = new Dictionary<int, int>();
        foreach(var (key, mine) in patches) {
            place.Clear();
            var points = new List<int>();
            var corners = new int[mine.Count * 3];
            var bones = new HashSet<int>();
            var middle = Vector3.Zero;
            for(var t = 0; t < mine.Count; t++) for(var c = 0; c < 3; c++) {
                var point = mesh.Triangles[mine[t] + c];
                if(!place.TryGetValue(point, out var at)) {
                    place[point] = at = points.Count;
                    points.Add(point);
                    middle += mesh.Rest[point];
                    for(var k = mesh.From[point]; k < mesh.From[point + 1]; k++) bones.Add(mesh.Bones[k]);
                }
                corners[t * 3 + c] = at;
            }
            middle /= points.Count;
            var patch = new SkinPatch { Points = points.ToArray(), Triangles = corners, Bones = [.. bones], Side = key.Side, ArmEnd = key.ArmEnd, Middle = points[0] };
            foreach(var point in points) if(Vector3.DistanceSquared(mesh.Rest[point], middle) < Vector3.DistanceSquared(mesh.Rest[patch.Middle], middle)) patch.Middle = point;
            foreach(var point in points) patch.Radius = MathF.Max(patch.Radius, Vector3.Distance(mesh.Rest[point], mesh.Rest[patch.Middle]));
            patch.Radius *= SkinPatchStretch;
            patch.At = new Vector3[points.Count];
            patch.Balls = new Vector4[mine.Count];
            patch.Eights = Balls8.Make(mine.Count);
            patch.First = laid.Count;
            laid.AddRange(points);
            made.Add(patch);
        }
        mesh.Laid = BoundPoints.Of(mesh, laid);
        mesh.Middles = BoundPoints.Of(mesh, made.ConvertAll(p => p.Middle));
        mesh.PatchIs = made.ConvertAll(p => (p.Side, p.ArmEnd, p.Radius)).ToArray();
        mesh.Patches = made.ToArray();
    }

    private SkinMesh? underMesh;            // the skin under the hand being posed (none: its points - contactAt)
    private SkinNear underNear = new();     // (...the patches of it there)
    private int underReading;               // (a new number each time it's read)

    /// <summary>The patches of your own skin near where a hand landed (not its own arm's; the other one's hand and wrist: only with the
    /// hand <paramref name="onArm"/>); null: no triangles kept.</summary>
    private unsafe SkinNear? SkinPatchesNear(Body body, hkaPose* pose, SkinCloud cloud, Vector3 at, int side, bool onArm) {
        if(cloud.Mesh is not { } mesh) return null;
        var near = new List<int>();
        var bones = new List<int>();
        var seen = new bool[cloud.BoneNames.Count];
        for(var i = 0; i < mesh.PatchIs.Length; i++) {
            var patch = mesh.PatchIs[i];
            if(patch.Side == side || (patch.ArmEnd && !onArm)) continue;
            for(var k = mesh.Middles.From[i]; k < mesh.Middles.From[i + 1]; k++) {
                if(seen[mesh.Middles.Bones[k]]) continue;
                seen[mesh.Middles.Bones[k]] = true;
                MoveBones(body, pose, cloud, mesh, mesh.Middles.Bones, k, k + 1);
            }
            if(Vector3.Distance(mesh.Middles.Now(i, mesh.Moved, mesh.MovedOk), at) < SurfaceNearReach + patch.Radius) near.Add(i);
        }
        Array.Clear(seen);
        foreach(var i in near) foreach(var bone in mesh.Patches[i].Bones) if(!seen[bone]) { seen[bone] = true; bones.Add(bone); }
        var found = new SkinNear {
            Patches = near.ToArray(), Bones = bones.ToArray(),
            Middle = new Vector4[near.Count], Eights = Balls8.Make(near.Count),
        };
        return found;
    }

    /// <summary>Where these bones have moved to from rest, as they are this moment.</summary>
    private unsafe bool MoveBones(Body body, hkaPose* pose, SkinCloud cloud, SkinMesh mesh, IReadOnlyList<int> bones, int from, int to) {
        if(mesh.Moved.Length != cloud.BoneNames.Count) { mesh.Moved = new Matrix4x4[cloud.BoneNames.Count]; mesh.MovedOk = new bool[cloud.BoneNames.Count]; }
        var any = false;
        for(var k = from; k < to; k++) any |= mesh.MovedOk[bones[k]] = SkinBoneNow96(body, pose, cloud, bones[k], out mesh.Moved[bones[k]]);
        return any;
    }

    /// <summary>Your skin under a hand, read anew: from here on MeshGap says how far off it something is.</summary>
    private unsafe void SkinUnder(Body body, hkaPose* pose, SkinCloud cloud, SkinNear? near) {
        underMesh = near is { Patches.Length: > 0 } ? cloud.Mesh : null;
        if(underMesh is not { } mesh || near == null) return;
        underNear = near;
        underReading++;
        MoveBones(body, pose, cloud, mesh, near.Bones, 0, near.Bones.Length);
        for(var k = 0; k < near.Patches.Length; k++) {
            var middle = mesh.Middles.Now(near.Patches[k], mesh.Moved, mesh.MovedOk);
            near.Middle[k] = new Vector4(middle, mesh.PatchIs[near.Patches[k]].Radius);
            Balls8.Set(near.Eights, k, middle, near.Middle[k].W);
        }
    }

    private static void PosePatch(SkinMesh mesh, SkinPatch patch) {
        for(var k = 0; k < patch.At.Length; k++) patch.At[k] = mesh.Laid.Now(patch.First + k, mesh.Moved, mesh.MovedOk);
        for(var t = 0; t < patch.Balls.Length; t++) {
            Vector3 a = patch.At[patch.Triangles[t * 3]], b = patch.At[patch.Triangles[t * 3 + 1]], c = patch.At[patch.Triangles[t * 3 + 2]];
            var middle = (a + b + c) / 3;
            patch.Balls[t] = new Vector4(middle, MathF.Sqrt(MathF.Max(Vector3.DistanceSquared(a, middle), MathF.Max(Vector3.DistanceSquared(b, middle), Vector3.DistanceSquared(c, middle)))));
            Balls8.Set(patch.Eights, t, middle, patch.Balls[t].W);
        }
    }

    /// <summary>How far a point is off your drawn skin (negative: in it), and which way the skin faces there: to the
    /// nearest place on any of its triangles under the hand.</summary>
    private float MeshGap(SkinMesh mesh, Vector3 p, out Vector3 normal) {
        if(!MeshNearest(mesh, p, out var at, out normal, out var best)) return SurfaceFar;
        return Vector3.Dot(p - at, normal) < 0 ? -best : best;
    }

    /// <summary>How far a part of a finger is off your drawn skin (negative: in it), and which way is out of it from there. In or out by the
    /// skin met on the finger's own way out (MeshAlong), how far by the nearest skin: the one alone jumped centimetres wherever that way
    /// just missed an edge - a jaw, the fold of an armpit - the other had it in or out by whichever piece was a hair nearer. (In only if the
    /// nearest says so too: from under a jaw the way out went through the seam at the neck, and met the inside of a face 4 cm off.)</summary>
    private float MeshOff(SkinMesh mesh, Vector3 p, Vector3 way, out Vector3 normal) {
        normal = way;
        var found = MeshNearest(mesh, p, out var at, out var facing, out var near);
        var off = p - at;
        // (the way out asked only where the nearest has it in: that's half the time a hand takes)
        var along = found && Vector3.Dot(off, facing) >= 0 ? SurfaceFar : MeshAlong(mesh, p, way);
        if(!found) return along < 0 ? along : SurfaceFar;
        // (a way that doesn't lead out of the skin there tells nothing: a finger bent straight down into it, well in, counted as off it and went on in)
        if(along >= 0 && Vector3.Dot(off, facing) < 0 && Vector3.Dot(way, facing) < AlongFlat) { normal = near > 1e-4f ? -off / near : facing; return -near; }
        if(along >= 0) { normal = near > 1e-4f ? off / near : facing; return near; }
        // (well in, the nearest way out may be the far side of something thin: the finger's own way then)
        var deep = SmoothStep(Math.Clamp((near - MeshOwnWay) / MeshOwnWay, 0f, 1f));
        normal = SafeNormal(Vector3.Lerp(near > 1e-4f ? -off / near : facing, way, deep), way);
        return -(near + (MathF.Max(near, -along) - near) * deep);
    }
    private const float MeshOwnWay = 0.004f;

    /// <summary>The nearest place on any of the triangles under the hand, which way the skin faces there, and how far it is.</summary>
    private bool MeshNearest(SkinMesh mesh, Vector3 p, out Vector3 at, out Vector3 normal, out float best) {
        normal = Vector3.UnitZ;
        best = MeshReach;
        at = Vector3.Zero;
        var near8 = underNear;
        var first = -1;
        var firstCould = best;
        for(var i = 0; i < near8.Eights.Length; i += 32)
            for(var bits = Balls8.Nearer(near8.Eights, i, p, firstCould + Balls8.Hair); bits != 0; bits &= bits - 1) {   // (well in a patch's ball that's below 0)
                var k = i / 4 + BitOperations.TrailingZeroCount(bits);
                var could = near8.CouldBe(k, p);
                if(could < firstCould) (first, firstCould) = (k, could);
            }
        SkinPatch? on = null;       // (the nearest triangle: its patch, its number, the place on it)
        var triangle = 0;
        float inB = 0, inC = 0;
        // (the likeliest patch first: then most of the others can't have anything nearer)
        for(var g = -32; g < near8.Eights.Length && first >= 0; g += 32) for(var some = g < 0 ? 1 : Balls8.Nearer(near8.Eights, g, p, best); some != 0; some &= some - 1) {
            var k = g < 0 ? first : g / 4 + BitOperations.TrailingZeroCount(some);
            if(g >= 0 && (k == first || !(near8.CouldBe(k, p) < best))) continue;
            var patch = mesh.Patches[near8.Patches[k]];
            if(patch.PosedFor != underReading) { patch.PosedFor = underReading; PosePatch(mesh, patch); }
            for(var i = 0; i < patch.Eights.Length; i += 32) for(var bits = Balls8.Nearer(patch.Eights, i, p, best); bits != 0; bits &= bits - 1) {
                var t = i / 4 + BitOperations.TrailingZeroCount(bits);
                var ball = patch.Balls[t];
                var reach = best + ball.W;
                if(!(Vector3.DistanceSquared(p, new Vector3(ball.X, ball.Y, ball.Z)) < reach * reach)) continue;
                int a = patch.Triangles[t * 3], b = patch.Triangles[t * 3 + 1], c = patch.Triangles[t * 3 + 2];
                var near = NearestOnTriangle(p, patch.At[a], patch.At[b], patch.At[c], out var v, out var w);
                var d = Vector3.Distance(p, near);
                if(!(d < best)) continue;
                best = d;
                (at, on, triangle, inB, inC) = (near, patch, t * 3, v, w);
            }
        }
        if(on == null) return false;
        var facing = mesh.Facing(on.Points[on.Triangles[triangle]]) * (1 - inB - inC) + mesh.Facing(on.Points[on.Triangles[triangle + 1]]) * inB +
            mesh.Facing(on.Points[on.Triangles[triangle + 2]]) * inC;
        if(facing.LengthSquared() < 1e-10f) return false;
        normal = Vector3.Normalize(facing);
        return true;
    }

    private const float AlongOut = 0.05f, AlongFlat = 0.15f;   // (m: looked for this far out; skin edge-on to the way less than this isn't in the way)

    /// <summary>How far a part of the hand is off your drawn skin along the one way it can give (<paramref name="way"/>: a finger opening, the
    /// palm lifting) - negative: this far in. Out that way the first skin met is seen from inside: it's in. By the nearest triangle instead
    /// it was in or out by whichever of two pieces was a hair nearer, and a fingertip went to and fro 30 degrees a frame.</summary>
    private float MeshAlong(SkinMesh mesh, Vector3 p, Vector3 way) {
        float outAt = AlongOut, inAt = -MeshReach;   // (the nearest skin out that way, and back the other)
        var under = false;
        var near = underNear;
        for(var j = 0; j < near.Eights.Length; j += 32) for(var some = Balls8.Met(near.Eights, j, p, way, inAt, outAt); some != 0; some &= some - 1) {
            var k = j / 4 + BitOperations.TrailingZeroCount(some);
            var patch = mesh.Patches[near.Patches[k]];
            var to = near.Middle[k].AsVector3() - p;
            var along = Vector3.Dot(to, way);
            if(!(along - patch.Radius < outAt) || along + patch.Radius < inAt || to.LengthSquared() - along * along > patch.Radius * patch.Radius) continue;
            if(patch.PosedFor != underReading) { patch.PosedFor = underReading; PosePatch(mesh, patch); }
            for(var i = 0; i < patch.Eights.Length; i += 32) for(var bits = Balls8.Met(patch.Eights, i, p, way, inAt, outAt); bits != 0; bits &= bits - 1) {
                var t = i / 4 + BitOperations.TrailingZeroCount(bits);
                var ball = patch.Balls[t];
                to = new Vector3(ball.X, ball.Y, ball.Z) - p;
                along = Vector3.Dot(to, way);
                if(!(to.LengthSquared() - along * along <= ball.W * ball.W) || along - ball.W >= outAt || along + ball.W <= inAt) continue;
                int a = patch.Triangles[t * 3], b = patch.Triangles[t * 3 + 1], c = patch.Triangles[t * 3 + 2];
                Vector3 ab = patch.At[b] - patch.At[a], ac = patch.At[c] - patch.At[a], h = Vector3.Cross(way, ac);
                var det = Vector3.Dot(ab, h);
                if(MathF.Abs(det) < 1e-14f) continue;
                var s = p - patch.At[a];
                var u = Vector3.Dot(s, h) / det;
                if(u < 0 || u > 1) continue;
                var q = Vector3.Cross(s, ab);
                var v = Vector3.Dot(way, q) / det;
                if(v < 0 || u + v > 1) continue;
                var at = Vector3.Dot(ac, q) / det;
                if(at >= 0 ? at >= outAt : at <= inAt) continue;
                var facing = mesh.Facing(patch.Points[a]) * (1 - u - v) + mesh.Facing(patch.Points[b]) * u + mesh.Facing(patch.Points[c]) * v;
                var flat = Vector3.Dot(facing, way) / MathF.Max(facing.Length(), 1e-6f);
                if(MathF.Abs(flat) < AlongFlat) continue;
                if(at >= 0) { outAt = at; under = flat > 0; }
                else if(flat > 0) inAt = at;
            }
        }
        return under ? -outAt : inAt > -MeshReach ? -inAt : SurfaceFar;
    }

    /// <summary>The place on a triangle nearest to a point (Ericson, Real-Time Collision Detection 5.1.5): at a + v (b - a) + w (c - a).</summary>
    private static Vector3 NearestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out float v, out float w) {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if(d1 <= 0 && d2 <= 0) { v = w = 0; return a; }
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if(d3 >= 0 && d4 <= d3) { v = 1; w = 0; return b; }
        var vc = d1 * d4 - d3 * d2;
        if(vc <= 0 && d1 >= 0 && d3 <= 0) { v = d1 / (d1 - d3); w = 0; return a + ab * v; }
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if(d6 >= 0 && d5 <= d6) { v = 0; w = 1; return c; }
        var vb = d5 * d2 - d1 * d6;
        if(vb <= 0 && d2 >= 0 && d6 <= 0) { v = 0; w = d2 / (d2 - d6); return a + ac * w; }
        var va = d3 * d6 - d5 * d4;
        if(va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { w = (d4 - d3) / (d4 - d3 + (d5 - d6)); v = 1 - w; return b + (c - b) * w; }
        var whole = 1 / (va + vb + vc);
        v = vb * whole;
        w = vc * whole;
        return a + ab * v + ac * w;
    }
}
