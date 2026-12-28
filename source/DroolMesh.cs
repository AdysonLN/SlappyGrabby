using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>Extracts lip and tongue triangles from character meshes and resolves saved drool anchor points.</summary>
internal static class DroolMesh {
    internal const string TongueEnd = "j_f_bero_03";   // (the tongue's last bone)

    // The face is read with the same model masks, rest skeleton and race
    // deformations as the body. Keep its selectable surfaces separate.
    internal sealed class DroolSurface {
        public readonly List<HandPoint> Points = new();
        public readonly List<Vector3> WireRest = new();
        public readonly List<(int A, int B, int C)> Triangles = new();
        public Vector3 Saved;
        public DroolHit Resolved;
    }

    internal readonly record struct DroolHit(int A, int B, int C, Vector3 Blend) {
        public Vector3 Rest(DroolSurface surface) => surface.WireRest[A] * Blend.X +
            surface.WireRest[B] * Blend.Y + surface.WireRest[C] * Blend.Z;
        public Vector3 Position(Vector3[] points) => points[A] * Blend.X + points[B] * Blend.Y + points[C] * Blend.Z;
    }

    internal static bool ValidDroolRest(Vector3 p) => p.LengthSquared() is > 0 and < 25;

    internal static bool IsTongueBone(string name) =>
        name.StartsWith("j_f_bero_", StringComparison.Ordinal) || name.StartsWith("j_bero_", StringComparison.Ordinal);
    internal static bool IsDroolBone(string name) => IsTongueBone(name) ||
        (name.StartsWith("j_", StringComparison.Ordinal) && name.Contains("lip_", StringComparison.Ordinal));

    internal static void CollectDroolMesh(SkinCloud cloud, SkinMesh mesh, bool reshaped, Func<string, SkinRaces.Affine>? oldShape) {
        var kinds = Array.ConvertAll(mesh.Bones, b => IsTongueBone(b) ? 2 : IsDroolBone(b) ? 1 : 0);
        var map = new int[mesh.Vertices.Count]; // positive lip, negative tongue, zero outside
        for(var i = 0; i < map.Length; i++) {
            var vertex = mesh.Vertices[i];
            var slots = vertex.Indices;
            var weights = vertex.Weights;
            var count = Math.Min(slots.Length, weights.Length);
            float lip = 0, tongue = 0;
            for(var k = 0; k < count; k++) {
                if(slots[k] >= kinds.Length) continue;
                if(kinds[slots[k]] == 2) tongue += weights[k];
                else if(kinds[slots[k]] == 1) lip += weights[k];
            }
            if(Math.Max(lip, tongue) < .20f) continue;
            var point = HandPointOf(cloud, mesh, i, string.Empty, reshaped);
            if(point == null || !ValidDroolRest(point.Rest) || !Array.Exists(point.Bones, IsDroolBone)) continue;
            // Undo the rest scale too, before applying the live scale for each bone.
            for(var k = 0; k < point.Bones.Length; k++) point.Locals[k] /= cloud.Rest[point.Bones[k]].Scale;
            var surface = tongue > lip ? cloud.Tongue : cloud.Lip;
            surface.Points.Add(point);
            surface.WireRest.Add(SavedRest(point, vertex.Position, oldShape));
            map[i] = tongue > lip ? -surface.Points.Count : surface.Points.Count;
        }
        var indices = mesh.Triangles.Span;
        for(var i = 0; i + 2 < indices.Length; i += 3) {
            var a = indices[i]; var b = indices[i + 1]; var c = indices[i + 2];
            if(a < 0 || b < 0 || c < 0) continue;
            a = map[a]; b = map[b]; c = map[c];
            if(a > 0 && b > 0 && c > 0) cloud.Lip.Triangles.Add((a - 1, b - 1, c - 1));
            if(a < 0 && b < 0 && c < 0) cloud.Tongue.Triangles.Add((-a - 1, -b - 1, -c - 1));
        }
    }

    // Project onto the triangle plane. Works in rest space and in screen XY.
    internal static bool DroolWeights(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 blend) {
        var ab = b - a; var ac = c - a; var ap = p - a;
        var normal = Vector3.Cross(ab, ac);
        var area = normal.LengthSquared();
        blend = default;
        if(!(area > 1e-22f)) return false;
        var v = Vector3.Dot(Vector3.Cross(ap, ac), normal) / area;
        var w = Vector3.Dot(Vector3.Cross(ab, ap), normal) / area;
        blend = new(1 - v - w, v, w);
        // A saved point on a shared edge may round just outside the triangle.
        if(!(blend.X >= -.0001f && v >= -.0001f && w >= -.0001f)) return false;
        blend = Vector3.Max(blend, Vector3.Zero);
        blend /= blend.X + blend.Y + blend.Z;
        return true;
    }

    // Only the rest position is persisted. Rebind once after a skin reload,
    // keeping the exact sub-triangle position when the same mesh is available.
    internal static DroolHit ResolveDroolHit(DroolSurface surface, Vector3 rest) {
        if(surface.Saved == rest) return surface.Resolved;
        var points = surface.WireRest;
        var best = float.MaxValue;
        var hit = default(DroolHit);
        for(var i = 0; i < points.Count; i++) {
            var distance = Vector3.DistanceSquared(rest, points[i]);
            if(distance < best) { best = distance; hit = new(i, i, i, Vector3.UnitX); }
        }
        foreach(var (a, b, c) in surface.Triangles) {
            if(!DroolWeights(rest, points[a], points[b], points[c], out var blend)) continue;
            var test = new DroolHit(a, b, c, blend);
            var distance = Vector3.DistanceSquared(rest, test.Rest(surface));
            if(distance < best) { best = distance; hit = test; }
        }
        surface.Saved = rest;
        return surface.Resolved = hit;
    }

    // Read the face after it's worn, even if a body picker cached earlier transforms.
    internal static unsafe Vector3 DroolVertex(nint actor, hkaPose* pose, Dictionary<string, int> names, HandPoint point) {
        var result = Vector3.Zero;
        var total = 0f;
        for(var k = 0; k < point.Bones.Length; k++) {
            var name = point.Bones[k];
            Vector3 at, scale;
            Quaternion turn;
            if(names.TryGetValue(name, out var index) && PeekModel(pose, index, out var bone)) {
                at = ToVector(bone.Translation); scale = ToVector(bone.Scale); turn = TurnOf(bone);
            } else if(!CurrentTransform(actor, BodyFor(actor), name, out at, out turn, out scale)) continue;
            result += (at + Vector3.Transform(point.Locals[k] * scale, turn)) * point.Weights[k];
            total += point.Weights[k];
        }
        return total > 0 ? result / total : new Vector3(float.NaN);
    }
}
