using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// The skin as a surface (SkinSurface.cs), for the few characters that need it: built when asked for (the bodies near
// the mouse, a hold's target, your own), by a second, quiet read of their models in the background, and dropped again
// when nothing has asked for it for a while: a character's models hold many more vertices than its kept skin points,
// and a busy zone has many skins read - so it's decimated (6 mm), and only built for those.
public sealed partial class Plugin {
    private const float SurfaceCell = 0.006f;            // (m: the decimation's cube)
    private const long SurfaceRetry = 30_000;            // (ms: after a failed build, not tried again for this long)
    private const long SurfaceIdle = 120_000;            // (ms: not asked for this long - dropped, but never yours)
    private const float SurfacePointNear = 0.025f;       // (m: a surface vertex stands for the nearest kept point of its kind this near, at rest)
    private const float SurfaceOfPointNear = 0.01f;      // (m: a kept point's surface vertex: the nearest of its kind this near, at rest)

    // the body's bones whose capsules the arms keep out of (not hair, breasts, fingers, the tail)
    private static readonly HashSet<string> CapsuleBones = new(StringComparer.Ordinal) {
        "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao", "j_asi_a_l", "j_asi_a_r", "j_asi_b_l", "j_asi_b_r",
        "j_asi_c_l", "j_asi_c_r", "j_ude_a_l", "j_ude_a_r", "j_ude_b_l", "j_ude_b_r",
    };

    // (the child a capsule's axis points to where a bone has several: the spine up to the head - the head itself none;
    // any other bone its only child, if it has one)
    private static readonly Dictionary<string, string?> CapsuleChild = new(StringComparer.Ordinal) {
        ["j_kosi"] = "j_sebo_a", ["j_sebo_a"] = "j_sebo_b", ["j_sebo_b"] = "j_sebo_c", ["j_sebo_c"] = "j_kubi", ["j_kubi"] = "j_kao", ["j_kao"] = null,
    };

    // the arm's own skin (upper arm, elbow, forearm, wrist): which arm a vertex is on, by the bone it follows most
    private static readonly string[] ArmBones = { "j_ude_a_", "j_ude_b_", "n_hhiji_", "n_hte_", "j_te_" };

    private long surfaceDropAt;

    private static byte ArmSideOf(string bone) {
        foreach(var arm in ArmBones)
            if(bone.StartsWith(arm, StringComparison.Ordinal) && bone.Length == arm.Length + 1)
                return bone[^1] == 'l' ? (byte)0 : bone[^1] == 'r' ? (byte)1 : (byte)255;
        return 255;
    }

    /// <summary>
    /// Asks for a character's surface (main thread): built in the background if it isn't there, isn't being built and
    /// didn't fail just now - and only with the setting on and the skin read. Every call keeps it from being dropped;
    /// once a second, the others not asked for in two minutes are dropped (never yours).
    /// </summary>
    private unsafe void RequestSurface(nint actor) {
        if(!config.SurfaceSkin || actor == 0 || !skins.TryGetValue(actor, out var cloud) || !cloud.Done) return;
        var now = Environment.TickCount64;
        cloud.SurfaceUsedAt = now;
        DropIdleSurfaces(now);
        if(cloud.Surface != null || cloud.SurfaceBuilding || now - cloud.SurfaceFailedAt < SurfaceRetry) return;
        try {
            // (what's worn changed: the skin's about to be read again anyway - its surface after that)
            if(Signature(actor) != cloud.Signature) return;
            var masks = new Dictionary<string, (uint Attributes, uint Shapes)>();
            var files = ModelFiles(actor, masks);
            if(files.Count == 0) return;
            var gamePaths = new Dictionary<string, string>();
            var objectIndex = ((GameCharacter*)actor)->GameObject.ObjectIndex;
            foreach(var file in files) if(Path.IsPathRooted(file)) gamePaths[file] = GamePathOf(file, objectIndex);
            // a second reading of the same models, with the real one's skeleton, race and masks - thrown away after
            var shadow = new SkinCloud { Signature = cloud.Signature, CheckedAt = now, Race = cloud.Race, RaceFrom = cloud.RaceFrom };
            foreach(var (name, rest) in cloud.Rest) shadow.Rest[name] = rest;
            foreach(var (name, parent) in cloud.Parents) shadow.Parents[name] = parent;
            foreach(var (file, mask) in cloud.Masks) shadow.Masks[file] = mask;
            foreach(var (file, mask) in masks) shadow.Masks.TryAdd(file, mask);
            cloud.SurfaceBuilding = true;
            var clock = Stopwatch.StartNew();
            Task.Run(() => {
                try {
                    LoadSkin(shadow, files, gamePaths, (cloud, clock));
                } finally {
                    if(cloud.Surface == null) cloud.SurfaceFailedAt = Environment.TickCount64;
                    cloud.SurfaceBuilding = false;
                }
            });
        } catch(Exception ex) {
            cloud.SurfaceFailedAt = now;
            cloud.SurfaceBuilding = false;
            Log.Warning(ex, "[skin] couldn't start building the surface");
        }
    }

    /// <summary>Drops the surfaces nothing has asked for in SurfaceIdle (at most once a second; never yours). Whatever
    /// holds on to one compares it with cloud.Surface before use, so a dropped one just means landing again.</summary>
    private void DropIdleSurfaces(long now) {
        if(now - surfaceDropAt < 1000) return;
        surfaceDropAt = now;
        var self = SelfActor()?.Address ?? 0;
        foreach(var (who, other) in skins) {
            if(who == self || other.Surface == null || now - other.SurfaceUsedAt < SurfaceIdle) continue;
            other.Surface = null;
            other.Capsules = Array.Empty<BoneCapsule>();
            other.SurfaceNote = "surface: dropped (not asked for in two minutes)";
        }
    }

    /// <summary>The nearest kept point of a kind within SurfacePointNear of a spot at rest, -1 none.</summary>
    private static int KeptNear(SkinCloud cloud, Vector3 rest, ZoneKind kind) {
        var best = -1;
        var bestDistance = SurfacePointNear * SurfacePointNear;
        foreach(var i in RestNear(cloud, rest)) {
            var kept = cloud.Vertices[i];
            if(kept.Kind != kind) continue;
            var d = Vector3.DistanceSquared(kept.Rest, rest);
            if(d < bestDistance) { bestDistance = d; best = i; }
        }
        return best;
    }

    /// <summary>
    /// The surface of a skin (<paramref name="cloud"/>) from a second reading of its models (<paramref name="shadow"/>):
    /// each drawn mesh's vertices (the skin point each became - none: not skin) and triangles (where all three corners are
    /// skin), decimated, built, its capsules fitted. Nothing of the shadow's numbering is kept: bones go by name into the
    /// real skin's, each surface vertex stands for the real skin's nearest kept point of its kind, and each kept point
    /// gets the nearest surface vertex of its kind. Published in that order - the points' Surf, the capsules, the
    /// surface last; a failure leaves the surface as it was (none). Its summary is logged, and with the pieces that matter
    /// (each own skin piece of some size, any other big one whose winding disagrees with the file's normals: how D3 is
    /// checked) it's the surface note.
    /// </summary>
    private void BuildSurface(SkinCloud cloud, SkinCloud shadow, List<(SkinVertex?[] Became, List<int>? Triangles)> meshes, Stopwatch clock) {
        var readMs = clock.Elapsed.TotalMilliseconds;
        try {
            var slotOf = new Dictionary<string, int>(StringComparer.Ordinal);
            for(var b = 0; b < cloud.BoneNames.Count; b++) slotOf.TryAdd(cloud.BoneNames[b], b);
            var source = new SurfaceSource();
            var vertices = new List<SkinVertex>();
            var bones = new ushort[SurfaceSource.Slots];
            var shares = new float[SurfaceSource.Slots];
            var weights = new byte[SurfaceSource.Slots];
            var armSide = new Dictionary<int, byte>();
            foreach(var (became, triangles) in meshes) {
                var index = new int[became.Length];
                for(var i = 0; i < became.Length; i++) {
                    index[i] = -1;
                    if(became[i] is not { } v) continue;
                    // (its bones by name in the real skin's list: one not there is left out, the rest share its weight)
                    int slots = 0, main = -1;
                    float total = 0, most = 0;
                    for(var k = 0; k < v.Bones.Length && k < v.Weights.Length && slots < SurfaceSource.Slots; k++) {
                        if((uint)v.Bones[k] >= (uint)shadow.BoneNames.Count || !(v.Weights[k] > 0) || !slotOf.TryGetValue(shadow.BoneNames[v.Bones[k]], out var slot)) continue;
                        bones[slots] = (ushort)slot;
                        shares[slots] = v.Weights[k];
                        total += v.Weights[k];
                        if(v.Weights[k] > most) { most = v.Weights[k]; main = slot; }
                        slots++;
                    }
                    if(slots == 0) continue;
                    for(var k = 0; k < slots; k++) weights[k] = (byte)Math.Clamp(MathF.Round(shares[k] / total * 255), 0, 255);
                    if(!armSide.TryGetValue(main, out var side)) armSide[main] = side = ArmSideOf(cloud.BoneNames[main]);
                    index[i] = source.AddVertex(v.Rest, bones.AsSpan(0, slots), weights.AsSpan(0, slots), (byte)v.Kind, (byte)v.Area, side, v.OwnSkin, v.Model, -1);
                    vertices.Add(v);
                }
                if(triangles == null) continue;
                for(var t = 0; t + 2 < triangles.Count; t += 3) {
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    if((uint)a >= (uint)index.Length || (uint)b >= (uint)index.Length || (uint)c >= (uint)index.Length) continue;
                    if(index[a] < 0 || index[b] < 0 || index[c] < 0) continue;
                    source.AddTri(index[a], index[b], index[c]);
                }
            }
            var small = source.Decimate(SurfaceCell, out var taken);
            for(var i = 0; i < small.Rest.Count; i++) small.Point[i] = KeptNear(cloud, small.Rest[i], (ZoneKind)small.Kind[i]);
            (Vector3 At, Quaternion Turn)? RestOf(int bone) =>
                bone < cloud.BoneNames.Count && cloud.Rest.TryGetValue(cloud.BoneNames[bone], out var rest) ? (rest.At, rest.Turn) : null;
            var mesh = SurfaceMesh.Build(small, RestOf);
            // the capsules: the body's bones only
            var children = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach(var (child, parent) in cloud.Parents) {
                if(!children.TryGetValue(parent, out var list)) children[parent] = list = new List<string>();
                list.Add(child);
            }
            Vector3? ChildAt(int bone) {
                var name = cloud.BoneNames[bone];
                var child = CapsuleChild.TryGetValue(name, out var named) ? named : children.TryGetValue(name, out var list) && list.Count == 1 ? list[0] : null;
                return child != null && cloud.Rest.TryGetValue(child, out var rest) ? rest.At : null;
            }
            var capsules = Array.FindAll(BodyCapsules.Fit(mesh, cloud.BoneNames, RestOf, ChildAt),
                c => c.Bone < cloud.BoneNames.Count && CapsuleBones.Contains(cloud.BoneNames[c.Bone]));
            // each kept point's surface vertex: the nearest of its kind (a small grid over the surface's)
            var grid = new Dictionary<long, List<int>>();
            for(var i = 0; i < mesh.Rest.Length; i++) {
                if(mesh.FirstTri[i] < 0) continue;
                var key = CubeKey(mesh.Rest[i], SurfaceOfPointNear);
                if(!grid.TryGetValue(key, out var cube)) grid[key] = cube = new List<int>();
                cube.Add(i);
            }
            var surf = new int[cloud.Vertices.Count];
            for(var n = 0; n < surf.Length; n++) {
                var kept = cloud.Vertices[n];
                var (x, y, z) = ((long)MathF.Floor(kept.Rest.X / SurfaceOfPointNear), (long)MathF.Floor(kept.Rest.Y / SurfaceOfPointNear), (long)MathF.Floor(kept.Rest.Z / SurfaceOfPointNear));
                var best = -1;
                var bestDistance = SurfaceOfPointNear * SurfaceOfPointNear;
                for(var dx = -1; dx <= 1; dx++)
                    for(var dy = -1; dy <= 1; dy++)
                        for(var dz = -1; dz <= 1; dz++) {
                            if(!grid.TryGetValue(CubeKey(x + dx, y + dy, z + dz), out var cube)) continue;
                            foreach(var i in cube) {
                                if(mesh.Kind[i] != (byte)kept.Kind) continue;
                                var d = Vector3.DistanceSquared(mesh.Rest[i], kept.Rest);
                                if(d < bestDistance) { bestDistance = d; best = i; }
                            }
                        }
                surf[n] = best;
            }
            // each piece against the file's own normals (reshaped as the points are): the share facing the same way
            var pieces = mesh.PieceCount;
            int[] size = new int[pieces], own = new int[pieces], counted = new int[pieces], agree = new int[pieces];
            for(var i = 0; i < mesh.Rest.Length; i++) {
                var p = mesh.Piece[i];
                if(p < 0) continue;
                size[p]++;
                if(mesh.OwnSkin[i]) own[p]++;
                var file = vertices[taken[i]].RestNormal;
                if(file.LengthSquared() < 1e-8f || mesh.Normal[i] == Vector3.Zero) continue;
                counted[p]++;
                if(Vector3.Dot(mesh.Normal[i], file) > 0) agree[p]++;
            }
            float Agreement(int p) => counted[p] > 0 ? 100f * agree[p] / counted[p] : 100f;
            bool Own(int p) => own[p] * 2 > size[p];
            var shown = new List<int>();
            for(var p = 0; p < pieces; p++) if(Own(p) && size[p] > 200) shown.Add(p);
            shown.Sort((a, b) => size[b].CompareTo(size[a]));
            var others = new List<int>();
            for(var p = 0; p < pieces; p++) if(!Own(p) && size[p] > 500 && Agreement(p) < 95) others.Add(p);
            others.Sort((a, b) => size[b].CompareTo(size[a]));
            shown.AddRange(others);
            if(shown.Count > 12) shown.RemoveRange(12, shown.Count - 12);
            var models = new Dictionary<int, HashSet<int>>();
            foreach(var p in shown) models[p] = new HashSet<int>();
            for(var i = 0; i < mesh.Rest.Length; i++) if(mesh.Piece[i] >= 0 && models.TryGetValue(mesh.Piece[i], out var set)) set.Add(mesh.Model[i]);
            int turned = 0, sheets = 0;
            for(var p = 0; p < pieces; p++) { if(mesh.Sign[p] < 0) turned++; if(mesh.Sheet[p]) sheets++; }
            var bytes = mesh.Bytes;
            var summary = $"surface: {mesh.Rest.Length} vertices, {mesh.TriCount} triangles (decimated at {SurfaceCell * 1000:0} mm from {source.Rest.Count} vertices, " +
                          $"{source.Tri.Count / 3} triangles; {mesh.Dropped} dropped), {pieces} pieces ({turned} turned over, {sheets} sheets), {capsules.Length} capsules, " +
                          $"{bytes / 1048576.0:0.00} MB ({bytes} bytes, {bytes / Math.Max(mesh.Rest.Length, 1)} a vertex), the shadow read took " +
                          $"{clock.Elapsed.TotalMilliseconds:0} ms in all (the surface {clock.Elapsed.TotalMilliseconds - readMs:0} ms of it)";
            var lines = new List<string> { summary };
            foreach(var p in shown)
                lines.Add($"  piece {p}: {size[p]} vertices{(Own(p) ? ", own skin" : string.Empty)}, {(mesh.Sign[p] < 0 ? "turned over" : "as wound")}" +
                          $"{(mesh.Sheet[p] ? ", a sheet" : string.Empty)}, {Agreement(p):0.0}% agree with the file's normals, {models[p].Count} meshes");
            // (published: the points' Surf, the capsules, the surface last - read only while it's there)
            for(var n = 0; n < surf.Length; n++) cloud.Vertices[n].Surf = surf[n];
            cloud.Capsules = capsules;
            cloud.Surface = mesh;
            cloud.SurfaceNote = string.Join("\n", lines);
            Log.Information($"[skin] {summary}");
        } catch(Exception ex) {
            cloud.SurfaceFailedAt = Environment.TickCount64;
            cloud.SurfaceNote = $"surface: failed ({ex.GetType().Name}: {ex.Message})";
            Log.Warning(ex, "[skin] building the surface failed - the skin's points are kept as they are");
        }
    }

    /// <summary>Your own skin's surface note (the dev window), empty while the skin isn't read.</summary>
    internal string YourSurfaceNote() {
        if(SelfActor() is not { } self || !skins.TryGetValue(self.Address, out var cloud) || !cloud.Done) return string.Empty;
        if(cloud.SurfaceNote.Length > 0) return cloud.SurfaceNote;
        return cloud.SurfaceBuilding ? "surface: being built" : "surface: not built yet (built when a hand or the mouse needs it)";
    }
}
