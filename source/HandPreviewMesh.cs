using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>Extracted hand or limb mesh triangles, wrist fade distances, and rest bone inverses for a ghost preview.</summary>
internal sealed record GhostHandMesh(HandPoint[] Vertices, float[] WristDistances, int[] Indices, float FadeLength, string[] Bones, Matrix4x4[] RestUndo, float[]? Along = null);
/// <summary>Posed bone matrices and root transform snapshot used to skin a ghost hand preview on a worker thread.</summary>
internal sealed record GhostSkin(GhostHandMesh[] Meshes, Dictionary<string, Matrix4x4> Bones,
    Vector3 RootAt, Quaternion RootTurn, Vector3 RootScale, Matrix4x4 Delta, bool Cancelling);

// (one worker at a time)
/// <summary>Reusable per-worker buffers for posed vertices, remapped indices, and edge cuts during ghost mesh skinning.</summary>
internal sealed class GhostScratch {
    public Vector3?[] Posed = Array.Empty<Vector3?>();
    public int[] Mapped = Array.Empty<int>();
    public readonly Dictionary<(int, int), int> Cuts = new();
}

internal static partial class GhostSkins {
    internal static GhostHandMesh? CollectGhostHand(SkinCloud cloud, SkinMesh mesh,
        Dictionary<string, int> handBones, int side, bool reshape) {
        if(!cloud.Rest.TryGetValue($"j_te_{SideName[side]}", out var wrist) || !cloud.Rest.TryGetValue($"j_naka_a_{SideName[side]}", out var knuckle)) return null;

        var palm = knuckle.At - wrist.At;
        if(palm.LengthSquared() < 0.00001f) return null;
        var along = Vector3.Normalize(palm);
        var cut = wrist.At - palm * 0.1f;
        return CollectGhostPart(cloud, mesh, bone => handBones.GetValueOrDefault(bone, -1) == side, reshape, palm.Length() * 0.65f, at => Vector3.Dot(at - cut, along));
    }

    /// <summary>The piece of a mesh that follows some bones, cut where <paramref name="inside"/> (of a rest point, metres) runs
    /// out and faded in over the first <paramref name="fade"/> of it. A band: inside is how far along it a point is, -1 to 1 (not a
    /// number: none of it), whole triangles kept - faded as it's drawn, this steeply.</summary>
    internal static GhostHandMesh? CollectGhostPart(SkinCloud cloud, SkinMesh mesh, Predicate<string> ours, bool reshape, float fade, Func<Vector3, float> inside, bool band = false) {
        var indices = mesh.Triangles.Span;
        if(indices.IsEmpty || !Array.Exists(mesh.Bones, ours)) return null;
        var isOurs = Array.ConvertAll(mesh.Bones, bone => ours(bone));
        var weights = new float[mesh.Vertices.Count];
        var points = new HandPoint?[mesh.Vertices.Count];
        var remap = new Dictionary<int, int>();
        var vertices = new List<HandPoint>();
        var distances = new List<float>();
        var kept = new List<int>();
        var winding = 0f;
        for(var i = 0; i < weights.Length; i++) {
            var vertex = mesh.Vertices[i];
            var total = 0f;
            for(var k = 0; k < Math.Min(vertex.Indices.Length, vertex.Weights.Length); k++) {
                if(vertex.Indices[k] >= mesh.Bones.Length) continue;
                total += vertex.Weights[k];
                if(isOurs[vertex.Indices[k]]) weights[i] += vertex.Weights[k];
            }
            if(total > 0) weights[i] /= total;
        }

        for(var j = 0; j + 2 < indices.Length; j += 3) {
            var a = indices[j]; var b = indices[j + 1]; var c = indices[j + 2];
            if((uint)a >= (uint)weights.Length || (uint)b >= (uint)weights.Length || (uint)c >= (uint)weights.Length ||
               a == b || b == c || a == c || weights[a] + weights[b] + weights[c] < 1f) continue;
            var pa = Point(a); var pb = Point(b); var pc = Point(c);
            if(pa == null || pb == null || pc == null) continue;
            var da = Distance(pa); var db = Distance(pb); var dc = Distance(pc);
            if(band ? !float.IsFinite(da + db + dc) || MathF.Min(da, MathF.Min(db, dc)) >= 1 || MathF.Max(da, MathF.Max(db, dc)) <= -1 : da < 0 && db < 0 && dc < 0) continue;
            var av = mesh.Vertices[a]; var bv = mesh.Vertices[b]; var cv = mesh.Vertices[c];
            winding += Vector3.Dot(Vector3.Cross(bv.Position - av.Position, cv.Position - av.Position), av.Normal + bv.Normal + cv.Normal);
            kept.Add(Add(a, pa, da)); kept.Add(Add(b, pb, db)); kept.Add(Add(c, pc, dc));
        }
        if(kept.Count == 0) return null;
        if(winding < 0)
            for(var i = 0; i < kept.Count; i += 3) (kept[i + 1], kept[i + 2]) = (kept[i + 2], kept[i + 1]);
        var bones = new HashSet<string>();
        foreach(var vertex in vertices) bones.UnionWith(vertex.Bones);
        string[] names = [.. bones];
        // (from the rest pose into each bone's own space: as HandPointOf puts its points there)
        var undo = Array.ConvertAll(names, name => cloud.Rest.TryGetValue(name, out var rest)
            ? Matrix4x4.CreateTranslation(-rest.At) * Matrix4x4.CreateFromQuaternion(Quaternion.Inverse(rest.Turn)) : Matrix4x4.Identity);
        var values = distances.ToArray();
        return band ? new GhostHandMesh(vertices.ToArray(), Array.ConvertAll(values, _ => 1f), kept.ToArray(), fade, names, undo, values)
            : new GhostHandMesh(vertices.ToArray(), values, kept.ToArray(), fade, names, undo);

        float Distance(HandPoint point) => inside(point.Rest);

        HandPoint? Point(int index) {
            if(points[index] is { } point) return point;
            var v = mesh.Vertices[index];
            var n = Math.Min(v.Indices.Length, v.Weights.Length);
            var top = string.Empty;
            var strongest = 0f;
            for(var k = 0; k < n; k++) {
                if(v.Weights[k] <= strongest || v.Indices[k] >= mesh.Bones.Length) continue;
                strongest = v.Weights[k];
                top = mesh.Bones[v.Indices[k]];
            }
            return points[index] = HandPointOf(cloud, mesh, index, top, reshape);
        }

        int Add(int index, HandPoint point, float distance) {
            if(remap.TryGetValue(index, out var mapped)) return mapped;
            mapped = vertices.Count;
            remap.Add(index, mapped);
            vertices.Add(point);
            distances.Add(distance);
            return mapped;
        }
    }

    internal static float GhostWristOpacity(float distance, float fadeLength) =>
        SmoothStep(Math.Clamp(distance / MathF.Max(0.001f, fadeLength), 0f, 1f));

    internal static unsafe bool CaptureGhostSkin(GhostMesh output, GhostHandMesh[] meshes, SkinCloud cloud, Body body, PoseView pose,
        Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, Matrix4x4 delta, bool cancelling, Dictionary<string, Matrix4x4>? into = null) {
        if(meshes.Length == 0) return false;
        // copy just the transforms while the scratch pose is valid
        // (into: whoever's done with it by the next pose. Else a new one: this one's handed on)
        var bones = into ?? new Dictionary<string, Matrix4x4>();
        bones.Clear();
        foreach(var mesh in meshes) {
            foreach(var name in mesh.Bones) {
                if(bones.ContainsKey(name) || !cloud.Rest.TryGetValue(name, out var rest) ||
                   !PeekModel(pose, BoneIndex(body, pose, name), out var bone)) continue;
                var scale = ToVector(bone.Scale) / Vector3.Max(rest.Scale, new Vector3(0.0001f));
                var turn = Quaternion.Normalize(new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W));
                var at = ToVector(bone.Translation);
                bones[name] = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at);
            }
        }
        if(bones.Count == 0) return false;
        output.AddSkin(new GhostSkin(meshes, bones, rootAt, rootTurn, rootScale, delta, cancelling));
        return true;
    }

    internal static void SkinGhostHand(GhostMesh output, GhostSkin skin, GhostScratch scratch) {
        Span<int> corners = stackalloc int[4];
        foreach(var mesh in skin.Meshes) {
            var countVertices = mesh.Vertices.Length;
            if(scratch.Posed.Length < countVertices) {
                scratch.Posed = new Vector3?[countVertices];
                scratch.Mapped = new int[countVertices];
            } else {
                Array.Clear(scratch.Posed, 0, countVertices);
                Array.Clear(scratch.Mapped, 0, countVertices);
            }
            var posed = scratch.Posed;
            var mapped = scratch.Mapped;
            var cuts = scratch.Cuts;
            cuts.Clear();
            for(var i = 0; i < mesh.Vertices.Length; i++) {
                var point = mesh.Vertices[i];
                var model = Vector3.Zero;
                var weight = 0f;
                for(var k = 0; k < point.Bones.Length; k++) {
                    if(!skin.Bones.TryGetValue(point.Bones[k], out var transform)) continue;
                    model += Vector3.Transform(point.Locals[k], transform) * point.Weights[k];
                    weight += point.Weights[k];
                }
                if(weight <= 0) continue;
                model /= weight;
                if(!skin.Cancelling) model = Vector3.Transform(model, skin.Delta);
                var world = skin.RootAt + Vector3.Transform(model * skin.RootScale, skin.RootTurn);
                if(float.IsFinite(world.X) && float.IsFinite(world.Y) && float.IsFinite(world.Z)) posed[i] = world;
            }

            // clip at the wrist so the cuff stops at a plane even when a triangle crosses it
            var indices = mesh.Indices;
            for(var i = 0; i < indices.Length; i += 3) {
                if(posed[indices[i]] == null || posed[indices[i + 1]] == null || posed[indices[i + 2]] == null) continue;
                var count = 0;
                for(var edge = 0; edge < 3; edge++) {
                    var from = indices[i + edge];
                    var to = indices[i + (edge + 1) % 3];
                    var a = mesh.WristDistances[from]; var b = mesh.WristDistances[to];
                    if(a >= 0) {
                        if(mapped[from] == 0)
                            mapped[from] = output.Add(new GhostVertex(posed[from]!.Value, GhostWristOpacity(a, mesh.FadeLength))) + 1;
                        corners[count++] = mapped[from] - 1;
                    }
                    if((a < 0 && b > 0) || (a > 0 && b < 0)) {
                        var key = from < to ? (from, to) : (to, from);
                        if(!cuts.TryGetValue(key, out var cut)) {
                            cut = output.Add(new GhostVertex(Vector3.Lerp(posed[from]!.Value, posed[to]!.Value, a / (a - b)), 0f));
                            cuts.Add(key, cut);
                        }
                        corners[count++] = cut;
                    }
                }
                if(count >= 3) output.Triangle(corners[0], corners[1], corners[2]);
                if(count == 4) output.Triangle(corners[0], corners[2], corners[3]);
            }
        }
    }
}
