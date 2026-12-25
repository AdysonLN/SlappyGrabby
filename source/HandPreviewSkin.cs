using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

// The ghost hand posed by the graphics card: its mesh (cut at the wrist, which only the rest pose decides) made once and
// kept there, and each pose sent as its bones alone. The same points as SkinGhostHand makes on the processor, in the same
// order - that one stands in when this can't.
public sealed partial class Plugin {
    /// <summary>A point of the ghost: one of the mesh's, or part way (Cut) between two of them at the wrist.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct GhostSkinVertex {
        public Vector3 RestA; public fixed byte BonesA[8]; public fixed float WeightsA[8];
        public Vector3 RestB; public fixed byte BonesB[8]; public fixed float WeightsB[8];
        public float Cut, Opacity;
    }

    /// <summary>One or two hands' mesh as it stays on the card. Bones: (which hand's, the bone, from the rest pose into the
    /// bone's own space). Middle / Reach: the box of the rest points each bone moves.</summary>
    internal sealed class GhostSkinMesh {
        public GhostHandMesh[][] From = Array.Empty<GhostHandMesh[]>();
        public (int Hand, string Name, Matrix4x4 RestUndo)[] Bones = Array.Empty<(int, string, Matrix4x4)>();
        public int[] BonesKnown = Array.Empty<int>();   // (per hand: how many bones its pose had)
        public Vector3[] Middle = Array.Empty<Vector3>(), Reach = Array.Empty<Vector3>();
        public GhostSkinVertex[] Vertices = Array.Empty<GhostSkinVertex>();
        public int[] Indices = Array.Empty<int>();
        public float Fade;                              // (a band's: Opacity is how far along it, -1 to 1 - faded this steeply at its ends; 0: a hand's)
    }

    internal sealed record GhostSkinPose(GhostSkinMesh Mesh, Matrix4x4[] Bones);
    private const int GhostSkinBones = 256, GhostSkinWeights = 8;

    internal static bool GhostSkinFits(GhostSkinMesh mesh, List<GhostSkin> skins) {
        if(mesh.From.Length != skins.Count) return false;
        for(var h = 0; h < skins.Count; h++)
            if(!ReferenceEquals(mesh.From[h], skins[h].Meshes) || mesh.BonesKnown[h] != skins[h].Bones.Count) return false;
        foreach(var (hand, name, _) in mesh.Bones) if(!skins[hand].Bones.ContainsKey(name)) return false;
        return true;
    }

    /// <summary>Each point's way out of the skin (points at the same place - a seam - all the same way: it stays shut).</summary>
    internal static Dictionary<Vector3, Vector3> GhostOutward(GhostHandMesh mesh) {
        var outward = new Dictionary<Vector3, Vector3>(mesh.Vertices.Length);
        for(var i = 0; i + 2 < mesh.Indices.Length; i += 3) {
            Vector3 a = mesh.Vertices[mesh.Indices[i]].Rest, b = mesh.Vertices[mesh.Indices[i + 1]].Rest, c = mesh.Vertices[mesh.Indices[i + 2]].Rest;
            var n = Vector3.Cross(b - a, c - a);
            outward[a] = outward.GetValueOrDefault(a) + n;
            outward[b] = outward.GetValueOrDefault(b) + n;
            outward[c] = outward.GetValueOrDefault(c) + n;
        }
        return outward;
    }

    /// <summary>The ghost's mesh for these hands (grown this much past the skin, metres) - null: more than the card's side takes (the processor poses it then).</summary>
    internal static unsafe GhostSkinMesh? MakeGhostSkin(List<GhostSkin> skins, float grow = 0f) {
        var bones = new List<(int, string, Matrix4x4)>();
        var least = new List<Vector3>();
        var most = new List<Vector3>();
        var vertices = new List<GhostSkinVertex>();
        var indices = new List<int>();
        var known = new int[skins.Count];
        var from = new GhostHandMesh[skins.Count][];
        Span<int> corners = stackalloc int[4];
        for(var h = 0; h < skins.Count; h++) {
            var skin = skins[h];
            from[h] = skin.Meshes;
            known[h] = skin.Bones.Count;
            var slots = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach(var mesh in skin.Meshes) {
                for(var b = 0; b < mesh.Bones.Length; b++) {
                    if(slots.ContainsKey(mesh.Bones[b]) || !skin.Bones.ContainsKey(mesh.Bones[b])) continue;
                    slots[mesh.Bones[b]] = bones.Count;
                    bones.Add((h, mesh.Bones[b], mesh.RestUndo[b]));
                    least.Add(new Vector3(float.PositiveInfinity));
                    most.Add(new Vector3(float.NegativeInfinity));
                }
                if(bones.Count > GhostSkinBones) return null;
                // (each point's bones and weights, the ones not in the pose left out and the rest made whole again)
                var points = new GhostSkinVertex[mesh.Vertices.Length];
                var there = new bool[mesh.Vertices.Length];
                var outward = grow > 0f ? GhostOutward(mesh) : null;
                for(var i = 0; i < points.Length; i++) {
                    var point = mesh.Vertices[i];
                    ref var made = ref points[i];
                    made.RestA = outward == null ? point.Rest : point.Rest + SafeNormal(outward.GetValueOrDefault(point.Rest), Vector3.Zero) * grow;
                    var n = 0;
                    var total = 0f;
                    for(var k = 0; k < point.Bones.Length; k++) {
                        if(!slots.TryGetValue(point.Bones[k], out var slot)) continue;
                        if(n == GhostSkinWeights) return null;
                        made.BonesA[n] = (byte)slot;
                        made.WeightsA[n++] = point.Weights[k];
                        total += point.Weights[k];
                        least[slot] = Vector3.Min(least[slot], made.RestA);
                        most[slot] = Vector3.Max(most[slot], made.RestA);
                    }
                    if(total <= 0) continue;
                    for(var k = 0; k < n; k++) made.WeightsA[k] /= total;
                    there[i] = true;
                }
                // (cut at the wrist: as SkinGhostHand)
                var mapped = new int[points.Length];
                var cuts = new Dictionary<(int, int), int>();
                for(var i = 0; i < mesh.Indices.Length; i += 3) {
                    if(!there[mesh.Indices[i]] || !there[mesh.Indices[i + 1]] || !there[mesh.Indices[i + 2]]) continue;
                    var count = 0;
                    for(var edge = 0; edge < 3; edge++) {
                        int p = mesh.Indices[i + edge], q = mesh.Indices[i + (edge + 1) % 3];
                        float a = mesh.WristDistances[p], b = mesh.WristDistances[q];
                        if(a >= 0) {
                            if(mapped[p] == 0) {
                                var whole = points[p];
                                whole.Opacity = mesh.Along != null ? mesh.Along[p] : GhostWristOpacity(a, mesh.FadeLength);
                                vertices.Add(whole);
                                mapped[p] = vertices.Count;
                            }
                            corners[count++] = mapped[p] - 1;
                        }
                        if((a < 0 && b > 0) || (a > 0 && b < 0)) {
                            var key = p < q ? (p, q) : (q, p);
                            if(!cuts.TryGetValue(key, out var cut)) {
                                var between = points[p];
                                ref var other = ref points[q];
                                between.RestB = other.RestA;
                                for(var k = 0; k < GhostSkinWeights; k++) { between.BonesB[k] = other.BonesA[k]; between.WeightsB[k] = other.WeightsA[k]; }
                                between.Cut = a / (a - b);
                                cut = vertices.Count;
                                vertices.Add(between);
                                cuts.Add(key, cut);
                            }
                            corners[count++] = cut;
                        }
                    }
                    if(count >= 3) { indices.Add(corners[0]); indices.Add(corners[1]); indices.Add(corners[2]); }
                    if(count == 4) { indices.Add(corners[0]); indices.Add(corners[2]); indices.Add(corners[3]); }
                }
            }
        }
        if(indices.Count == 0) return null;
        var middle = new Vector3[bones.Count];
        var reach = new Vector3[bones.Count];
        for(var b = 0; b < bones.Count; b++) {
            var any = least[b].X <= most[b].X;
            middle[b] = any ? (least[b] + most[b]) / 2 : Vector3.Zero;
            reach[b] = any ? (most[b] - least[b]) / 2 : new Vector3(-1);   // (moves nothing)
        }
        return new GhostSkinMesh { From = from, Bones = bones.ToArray(), BonesKnown = known, Middle = middle, Reach = reach, Vertices = vertices.ToArray(), Indices = indices.ToArray(),
            Fade = skins[0].Meshes[0].Along != null ? skins[0].Meshes[0].FadeLength : 0f };
    }

    /// <summary>The bones of a pose, each from the rest pose to the world round the anchor. False: not a number in it.</summary>
    internal static bool GhostSkinBonesOf(GhostSkinMesh mesh, List<GhostSkin> skins, Vector3 anchor, out Matrix4x4[] bones) {
        bones = new Matrix4x4[mesh.Bones.Length];
        Span<Matrix4x4> toWorld = stackalloc Matrix4x4[skins.Count];
        for(var h = 0; h < skins.Count; h++) {
            var skin = skins[h];
            var root = Matrix4x4.CreateScale(skin.RootScale) * Matrix4x4.CreateFromQuaternion(skin.RootTurn) * Matrix4x4.CreateTranslation(skin.RootAt - anchor);
            toWorld[h] = skin.Cancelling ? root : skin.Delta * root;
        }
        for(var b = 0; b < bones.Length; b++) {
            var (hand, name, undo) = mesh.Bones[b];
            var m = undo * skins[hand].Bones[name] * toWorld[hand];
            if(!float.IsFinite(m.M11 + m.M12 + m.M13 + m.M21 + m.M22 + m.M23 + m.M31 + m.M32 + m.M33 + m.M41 + m.M42 + m.M43)) return false;
            bones[b] = m;
        }
        return true;
    }

    /// <summary>The box the posed ghost is in (round the anchor): each bone's points can't be outside its own box, and a
    /// point moved by several is between them.</summary>
    internal static void GhostSkinBox(GhostSkinMesh mesh, Matrix4x4[] bones, out Vector3 min, out Vector3 max) {
        min = new Vector3(float.PositiveInfinity);
        max = new Vector3(float.NegativeInfinity);
        for(var b = 0; b < bones.Length; b++) {
            var reach = mesh.Reach[b];
            if(reach.X < 0) continue;
            ref var m = ref bones[b];
            var at = Vector3.Transform(mesh.Middle[b], m);
            var far = Vector3.Abs(new Vector3(m.M11, m.M12, m.M13)) * reach.X + Vector3.Abs(new Vector3(m.M21, m.M22, m.M23)) * reach.Y + Vector3.Abs(new Vector3(m.M31, m.M32, m.M33)) * reach.Z;
            min = Vector3.Min(min, at - far);
            max = Vector3.Max(max, at + far);
        }
    }
}
