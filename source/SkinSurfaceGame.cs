using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace GrabbySlappy;

// The skin as a surface (SkinSurface.cs), for the few characters that need it: built when asked for (the bodies near
// the mouse, a hold's target, your own), by a second, quiet read of their models in the background, and dropped again
// when nothing has asked for it for a while: a character's models hold many more vertices than its kept skin points,
// and a busy zone has many skins read - so it's decimated (6 mm, the hair 12 mm), and only built for those (one at a
// time, at most SurfacesKept of others' at once). The mouse picks on it (SurfacePickAll): the triangle under the cursor
// nearest the camera - never skin behind it. A hand resting on the skin lands on it (AnchorSurface): on that triangle,
// facing its outside, with the skin round it walked along the surface - never through the body to the other side.

/// <summary>Where a pick hit a character's surface: the surface (another than the skin's Surface now: dropped or built
/// again since - not to be used), the triangle, its corners' weights there, and the side clicked - +1 its outside faced the
/// camera, -1 its inside (a sheet's other side, a lining). default (no Mesh): not on a surface.</summary>
internal readonly record struct SurfaceHit(SurfaceMesh? Mesh, int Tri, Vector3 Bary, int Side);

public sealed partial class Plugin {
    private const float SurfaceCell = 0.006f;            // (m: the decimation's cube)
    private const float SurfaceHairCell = 0.012f;        // (m: the hair's - a sheet of many cards, most of a character's vertices)
    private const int SurfacesKept = 6;                  // (others' surfaces at once, besides yours: past that, the one asked for longest ago is dropped)
    private const long SurfaceRetry = 30_000;            // (ms: after a failed build, not tried again for this long)
    private const long SurfaceIdle = 120_000;            // (ms: not asked for this long - dropped, but never yours)
    private const float SurfacePointNear = 0.025f;       // (m: a surface vertex stands for the nearest kept point of its kind this near, at rest)
    private const float SurfaceOfPointNear = 0.01f;      // (m: a kept point's surface vertex: the nearest of its kind this near, at rest)

    // the body's bones whose capsules the arms keep out of (not hair, breasts, fingers, the tail)
    private static readonly HashSet<string> CapsuleBones = new(StringComparer.Ordinal) {
        "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao", "j_asi_a_l", "j_asi_a_r", "j_asi_b_l", "j_asi_b_r",
        "j_asi_c_l", "j_asi_c_r", "j_ude_a_l", "j_ude_a_r", "j_ude_b_l", "j_ude_b_r",
    };

    // (the child a capsule's axis points to where a bone has several - the middle of them if more than one is named: the
    // spine up to the head, the head itself none; the pelvis down to between the thighs (the spine starts where it is); the
    // arms and legs down their chain, not to their helpers. Any other bone its only child, if it has one)
    private static readonly Dictionary<string, string[]> CapsuleChild = new(StringComparer.Ordinal) {
        ["j_kosi"] = new[] { "j_asi_a_l", "j_asi_a_r" }, ["j_sebo_a"] = new[] { "j_sebo_b" }, ["j_sebo_b"] = new[] { "j_sebo_c" },
        ["j_sebo_c"] = new[] { "j_kubi" }, ["j_kubi"] = new[] { "j_kao" }, ["j_kao"] = Array.Empty<string>(),
        ["j_ude_a_l"] = new[] { "j_ude_b_l" }, ["j_ude_a_r"] = new[] { "j_ude_b_r" }, ["j_ude_b_l"] = new[] { "j_te_l" }, ["j_ude_b_r"] = new[] { "j_te_r" },
        ["j_asi_a_l"] = new[] { "j_asi_b_l" }, ["j_asi_a_r"] = new[] { "j_asi_b_r" }, ["j_asi_b_l"] = new[] { "j_asi_c_l" }, ["j_asi_b_r"] = new[] { "j_asi_c_r" },
        ["j_asi_c_l"] = new[] { "j_asi_d_l" }, ["j_asi_c_r"] = new[] { "j_asi_d_r" },
    };

    /// <summary>The capsule bone a bone's skin counts for: itself; a limb's helper (n_hkata, n_hhiji, n_hte, n_hizasoubi...,
    /// and the iv_ bones of an arm or leg) its nearest capsule bone up through helpers only; null: none. Fitted on the limb
    /// bone alone, a limb whose skin hangs off its helpers came out far too short (the forearm 2.8 cm, measured 2026-12-20).
    /// The butt's (iv_shiri_l / _r) count for the pelvis: left out, the butt was 4 to 6 cm out of the pelvis's capsules on a
    /// test body (2026-12-20), counted the pelvis's still stay inside its skin. The body's other iv_ bones (a penis's) are
    /// left out: they'd stretch the pelvis.</summary>
    private static string? CapsuleBoneFor(string bone, Dictionary<string, string> parents) {
        if(CapsuleBones.Contains(bone)) return bone;
        static bool Helper(string name) => name.StartsWith("n_h", StringComparison.Ordinal) || name.StartsWith("iv_", StringComparison.Ordinal);
        if(!Helper(bone)) return null;
        var at = bone;
        for(var guard = 0; guard < 16 && parents.TryGetValue(at, out var up); guard++) {
            if(CapsuleBones.Contains(up))
                return bone.StartsWith("n_h", StringComparison.Ordinal) || up.StartsWith("j_ude_", StringComparison.Ordinal) || up.StartsWith("j_asi_", StringComparison.Ordinal)
                    || up == "j_kosi" && bone.StartsWith("iv_shiri", StringComparison.Ordinal) ? up : null;
            if(!Helper(up)) return null;
            at = up;
        }
        return null;
    }

    private long surfaceDropAt;
    private int surfaceBuilds;                           // (being built now - one at a time, but yours and a hold's target)
    private readonly object surfaceTrim = new();

    /// <summary>
    /// Asks for a character's surface (main thread): built in the background if it isn't there, isn't being built and
    /// didn't fail just now - and only with the setting on and the skin read. One is built at a time: while another is,
    /// this one waits for a later call (the callers ask every frame) - but yours and a hold's target never wait (they're
    /// few). Every call keeps it from being dropped; once a second, the others not asked for in two minutes are dropped,
    /// and the ones asked for longest ago past SurfacesKept (never yours).
    /// </summary>
    private unsafe void RequestSurface(nint actor) {
        if(!config.SurfaceSkin || actor == 0 || !skins.TryGetValue(actor, out var cloud) || !cloud.Done || cloud.By96) return;
        var now = Environment.TickCount64;
        cloud.SurfaceUsedAt = now;
        DropIdleSurfaces(now);
        if(cloud.Surface != null || cloud.SurfaceBuilding || now - cloud.SurfaceFailedAt < SurfaceRetry) return;
        // (sweeping the mouse over a crowd: not a build for everyone at once)
        var self = SelfActor()?.Address ?? 0;
        if(Volatile.Read(ref surfaceBuilds) > 0 && actor != self && !HeldBy(actor)) return;
        var started = false;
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
            Interlocked.Increment(ref surfaceBuilds);
            started = true;
            var clock = Stopwatch.StartNew();
            Task.Run(() => {
                try {
                    LoadSkin(shadow, files, gamePaths, Array.Empty<BaseHandFile>(), (cloud, clock));
                } finally {
                    if(cloud.Surface == null) cloud.SurfaceFailedAt = Environment.TickCount64;
                    cloud.SurfaceBuilding = false;
                    Interlocked.Decrement(ref surfaceBuilds);
                    TrimSurfaces(Environment.TickCount64, self);
                }
            });
        } catch(Exception ex) {
            cloud.SurfaceFailedAt = now;
            cloud.SurfaceBuilding = false;
            if(started) Interlocked.Decrement(ref surfaceBuilds);
            Log.Warning(ex, "[skin] couldn't start building the surface");
        }
    }

    /// <summary>Whether one of your hands holds them (or is reaching to).</summary>
    private bool HeldBy(nint actor) {
        foreach(var hold in hands) if(hold is { Releasing: false } && hold.Actor == actor) return true;
        return false;
    }

    /// <summary>Drops the surfaces nothing has asked for in SurfaceIdle, and the ones past SurfacesKept (at most once a
    /// second; never yours). Whatever holds on to one compares it with cloud.Surface before use, so a dropped one just
    /// means landing again.</summary>
    private void DropIdleSurfaces(long now) {
        if(now - surfaceDropAt < 1000) return;
        surfaceDropAt = now;
        var self = SelfActor()?.Address ?? 0;
        foreach(var (who, other) in skins) {
            if(who == self || other.Surface == null || now - other.SurfaceUsedAt < SurfaceIdle) continue;
            DropSurface(other, "surface: dropped (not asked for in two minutes)");
        }
        TrimSurfaces(now, self);
    }

    /// <summary>While more than SurfacesKept others have a surface: the one asked for longest ago is dropped - never yours
    /// (<paramref name="self"/>), never one asked for within the last second. Any thread (a build ends in the background).</summary>
    private void TrimSurfaces(long now, nint self) {
        lock(surfaceTrim) {
            while(true) {
                var others = 0;
                SkinCloud? oldest = null;
                foreach(var (who, other) in skins) {
                    if(who == self || other.Surface == null) continue;
                    others++;
                    if(now - other.SurfaceUsedAt < 1000) continue;
                    if(oldest == null || other.SurfaceUsedAt < oldest.SurfaceUsedAt) oldest = other;
                }
                if(others <= SurfacesKept || oldest == null) return;
                DropSurface(oldest, $"surface: dropped (more than {SurfacesKept} others had one; not asked for since longest)");
            }
        }
    }

    /// <summary>A skin's surface let go. Its capsules stay (a reader on another thread may have just read the surface;
    /// they're only used while it's there, and the next build replaces them), the pick's and the landing's arrays over it
    /// go (each reads its own into a local once, and makes it again for the surface there then).</summary>
    private static void DropSurface(SkinCloud cloud, string note) {
        cloud.Surface = null;
        cloud.SurfacePickScratch = null;
        cloud.SurfaceLandScratch = null;
        cloud.SurfaceNote = note;
    }

    /// <summary>The nearest kept point of a kind and touch zone within SurfacePointNear of a spot at rest, -1 none (never
    /// one of another zone: a hair card's vertex doesn't stand for the forehead under it).</summary>
    private static int KeptNear(SkinCloud cloud, Vector3 rest, ZoneKind kind, TouchArea area) {
        var best = -1;
        var bestDistance = SurfacePointNear * SurfacePointNear;
        foreach(var i in RestNear(cloud, rest)) {
            var kept = cloud.Vertices[i];
            if(kept.Kind != kind || kept.Area != area) continue;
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
    private void BuildSurface(SkinCloud cloud, SkinCloud shadow, List<(SkinVertex?[] Became, List<int>? Triangles, bool Hair)> meshes, Stopwatch clock) {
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
            var hairModels = new HashSet<int>();   // (the hair's meshes, by SkinVertex.Model: decimated coarser)
            var unposed = 0;                       // (skin the points leave out, with a bone the real skin's points don't use: left out)
            foreach(var (became, triangles, hair) in meshes) {
                var index = new int[became.Length];
                for(var i = 0; i < became.Length; i++) {
                    index[i] = -1;
                    if(became[i] is not { } v) continue;
                    if(hair) hairModels.Add(v.Model);
                    // (its bones by name in the real skin's list: one not there is left out, the rest share its weight - but
                    // skin only the surface has is left out whole then: posed by the rest of its bones it would stand where
                    // no skin is, a finger held straight by the hand's bone)
                    int slots = 0, main = -1;
                    float total = 0, most = 0;
                    var lost = false;
                    for(var k = 0; k < v.Bones.Length && k < v.Weights.Length && slots < SurfaceSource.Slots; k++) {
                        if(!(v.Weights[k] > 0)) continue;
                        if((uint)v.Bones[k] >= (uint)shadow.BoneNames.Count || !slotOf.TryGetValue(shadow.BoneNames[v.Bones[k]], out var slot)) { lost = true; continue; }
                        bones[slots] = (ushort)slot;
                        shares[slots] = v.Weights[k];
                        total += v.Weights[k];
                        if(v.Weights[k] > most) { most = v.Weights[k]; main = slot; }
                        slots++;
                    }
                    if(v.SurfaceOnly && lost) { unposed++; continue; }
                    if(slots == 0) continue;
                    for(var k = 0; k < slots; k++) weights[k] = (byte)Math.Clamp(MathF.Round(shares[k] / total * 255), 0, 255);
                    // (the arm or hand it's on, as the rest of the plugin tells it: the shoulder cap and the hands are in now)
                    if(!armSide.TryGetValue(main, out var side)) armSide[main] = side = ArmOrHandSide(cloud.BoneNames[main]) is var limb and >= 0 ? (byte)limb : (byte)255;
                    // (skin the points leave out: no kind, no touch zone - it hides what's behind it, it's never the pick)
                    index[i] = v.SurfaceOnly
                        ? source.AddVertex(v.Rest, bones.AsSpan(0, slots), weights.AsSpan(0, slots), SurfaceSource.NoKind, 0, side, v.OwnSkin, v.Model, -1)
                        : source.AddVertex(v.Rest, bones.AsSpan(0, slots), weights.AsSpan(0, slots), (byte)v.Kind, (byte)v.Area, side, v.OwnSkin, v.Model, -1);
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
            var small = source.Decimate(SurfaceCell, out var taken, model => hairModels.Contains(model) ? SurfaceHairCell : SurfaceCell);
            for(var i = 0; i < small.Rest.Count; i++)
                small.Point[i] = small.Kind[i] == SurfaceSource.NoKind ? -1 : KeptNear(cloud, small.Rest[i], (ZoneKind)small.Kind[i], (TouchArea)small.Area[i]);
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
                var named = CapsuleChild.TryGetValue(name, out var listed) ? listed : children.TryGetValue(name, out var list) && list.Count == 1 ? new[] { list[0] } : null;
                if(named == null || named.Length == 0) return null;
                var sum = Vector3.Zero;
                foreach(var child in named) {
                    if(!cloud.Rest.TryGetValue(child, out var rest)) return null;
                    sum += rest.At;
                }
                return sum / named.Length;
            }
            // (a limb's helper bones count for the limb)
            var countsFor = new int[cloud.BoneNames.Count];
            for(var b = 0; b < countsFor.Length; b++)
                countsFor[b] = CapsuleBoneFor(cloud.BoneNames[b], cloud.Parents) is { } to && slotOf.TryGetValue(to, out var toSlot) ? toSlot : b;
            var fitAll = new List<CapsuleFit>();
            var capsuleList = new List<BoneCapsule>();
            var fitList = new List<CapsuleFit>();
            var fitted = BodyCapsules.Fit(mesh, cloud.BoneNames, RestOf, ChildAt, countsFor, fitAll);
            for(var c = 0; c < fitted.Length; c++)
                if(fitted[c].Bone < cloud.BoneNames.Count && CapsuleBones.Contains(cloud.BoneNames[fitted[c].Bone])) {
                    capsuleList.Add(fitted[c]);
                    fitList.Add(fitAll[c]);
                }
            var capsules = capsuleList.ToArray();
            // each kept point's surface vertex: the nearest of its kind and touch zone (a small grid over the surface's) - a
            // forehead point never gets a hair card's vertex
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
                                if(mesh.Kind[i] != (byte)kept.Kind || mesh.Area[i] != (byte)kept.Area) continue;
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
            // (how much of each stands for the other: of the same kind and zone only)
            int withPoint = 0, onIt = 0, noKind = 0;
            foreach(var point in mesh.Point) if(point >= 0) withPoint++;
            foreach(var s in surf) if(s >= 0) onIt++;
            foreach(var k in mesh.Kind) if(k == SurfaceSource.NoKind) noKind++;
            var bytes = mesh.Bytes;
            var summary = $"surface: {mesh.Rest.Length} vertices, {mesh.TriCount} triangles (decimated at {SurfaceCell * 1000:0} mm, the hair at {SurfaceHairCell * 1000:0} mm, from {source.Rest.Count} vertices, " +
                          $"{source.Tri.Count / 3} triangles; {mesh.Dropped} dropped), {withPoint} of {mesh.Rest.Length} with a point, " +
                          $"{noKind} with no kind (skin the points leave out; {unposed} more left out - a bone the points don't use), {onIt} of {surf.Length} points on it, " +
                          $"{pieces} pieces ({turned} turned over, {sheets} sheets), {capsules.Length} capsules, " +
                          $"{bytes / 1048576.0:0.00} MB ({bytes} bytes, {bytes / Math.Max(mesh.Rest.Length, 1)} a vertex), the shadow read took " +
                          $"{clock.Elapsed.TotalMilliseconds:0} ms in all (the surface {clock.Elapsed.TotalMilliseconds - readMs:0} ms of it)";
            var lines = new List<string> { summary };
            // (each capsule's bone, length and radius: what the arms keep out of - DebugCapsules has them posed)
            if(capsules.Length > 0)
                lines.Add("  capsules (bone length x radius, cm): " + string.Join(", ", Array.ConvertAll(capsules,
                    c => FormattableString.Invariant($"{cloud.BoneNames[c.Bone]} {Vector3.Distance(c.A, c.B) * 100:0.0}x{c.Radius * 100:0.0}"))));
            foreach(var p in shown)
                lines.Add($"  piece {p}: {size[p]} vertices{(Own(p) ? ", own skin" : string.Empty)}, {(mesh.Sign[p] < 0 ? "turned over" : "as wound")}" +
                          $"{(mesh.Sheet[p] ? ", a sheet" : string.Empty)}, {Agreement(p):0.0}% agree with the file's normals, {models[p].Count} meshes");
            // (published: the points' Surf, the capsules, the surface last - read only while it's there)
            for(var n = 0; n < surf.Length; n++) cloud.Vertices[n].Surf = surf[n];
            cloud.Capsules = capsules;
            cloud.CapsuleFits = fitList.ToArray();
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

    // ---------------------------------------------------------------- the capsules round the body (bone update)

    /// <summary>A capsule of a skin (cloud.Capsules) where it is now, in its character's model space: its ends through its
    /// bone as it is this frame (SkinBoneNow - as the skin following that bone moves), its radius grown as the bone is.
    /// False: the bone not found.</summary>
    private unsafe bool CapsuleNow(Body body, hkaPose* pose, SkinCloud cloud, BoneCapsule c, out Vector3 a, out Vector3 b, out float r) {
        a = b = default;
        r = 0;
        if((uint)c.Bone >= (uint)cloud.BoneNames.Count || !cloud.Rest.TryGetValue(cloud.BoneNames[c.Bone], out var rest) ||
           !SkinBoneNow(body, pose, cloud, c.Bone, out var m)) return false;
        // (its ends are in the bone's own rest space, turned but not grown: back into the rest pose, then on as the skin goes)
        var turn = Quaternion.Normalize(rest.Turn);
        a = Vector3.Transform(rest.At + Vector3.Transform(c.A, turn), m);
        b = Vector3.Transform(rest.At + Vector3.Transform(c.B, turn), m);
        r = c.Radius * (new Vector3(m.M11, m.M12, m.M13).Length() + new Vector3(m.M21, m.M22, m.M23).Length() + new Vector3(m.M31, m.M32, m.M33).Length()) / 3;
        return float.IsFinite(a.X + a.Y + a.Z + b.X + b.Y + b.Z + r);
    }

    /// <summary>
    /// Dev only (for the game checks; goes in S9): a character's capsules - each one's bone, its length and radius at rest
    /// (cm), and where it is now in the world (its two ends, its radius, m), as the arms' model poses them; NaN ends: its bone
    /// not found. Empty: no surface (or none fitted) - the arms keep out of the torso's one capsule then.
    /// </summary>
    internal unsafe List<(string Bone, float Length, float Radius, Vector3 A, Vector3 B, float R)> DebugCapsules(nint actor) {
        var list = new List<(string, float, float, Vector3, Vector3, float)>();
        if(!skins.TryGetValue(actor, out var cloud) || cloud.Surface == null) return list;
        var pose = Pose(actor, out _);
        var rooted = Root(actor, out var at, out var turn, out var scale);
        foreach(var c in cloud.Capsules) {
            Vector3 a = new(float.NaN), b = new(float.NaN);
            var r = float.NaN;
            if(pose != null && rooted && CapsuleNow(BodyFor(actor), pose, cloud, c, out var ma, out var mb, out var mr)) {
                a = at + Vector3.Transform(ma * scale, turn);
                b = at + Vector3.Transform(mb * scale, turn);
                r = mr * (scale.X + scale.Y + scale.Z) / 3;
            }
            list.Add((c.Bone < cloud.BoneNames.Count ? cloud.BoneNames[c.Bone] : $"#{c.Bone}", Vector3.Distance(c.A, c.B) * 100, c.Radius * 100, a, b, r));
        }
        return list;
    }

    /// <summary>
    /// Dev only (for the game checks; goes in S9): how well a character's capsules fit its skin - each one's bone, length and
    /// radius at rest, and the 10th / 50th / 90th percentile of how far its outer skin is out past it (cm; below 0 the capsule
    /// stands out of the skin: BodyCapsules.Fit). Empty: no surface (or none fitted).
    /// </summary>
    internal List<(string Bone, float Length, float Radius, float P10, float P50, float P90)> DebugCapsuleFit(nint actor) {
        var list = new List<(string, float, float, float, float, float)>();
        if(!skins.TryGetValue(actor, out var cloud) || cloud.Surface == null) return list;
        // (read once each: a build may replace them meanwhile)
        var capsules = cloud.Capsules;
        var fits = cloud.CapsuleFits;
        for(var i = 0; i < Math.Min(capsules.Length, fits.Length); i++) {
            var (c, f) = (capsules[i], fits[i]);
            list.Add((c.Bone < cloud.BoneNames.Count ? cloud.BoneNames[c.Bone] : $"#{c.Bone}", Vector3.Distance(c.A, c.B) * 100, c.Radius * 100, f.P10 * 100, f.P50 * 100, f.P90 * 100));
        }
        return list;
    }

    // ---------------------------------------------------------------- picking on the surface

    private const float PickCoverMargin = 3f;   // (px: a patch covers a spot on the screen when its ball, put on the screen, reaches this near it)
    private const int PickTries = 8;            // (beside what's under the cursor: this many of the points nearest it checked for being hidden, at most)

    private bool? pickSurfaceForce;             // (DebugPickAt: the surface's pick or the points', whatever the setting)
    private bool pickRanOnSurface;              // (the last MeshPick was the surface's)
    private readonly List<SurfacePick> pickSurfaces = new();   // (the bodies a pick looked at, nearest first)
    // what the last surface pick worked out (for the game checks to read): under the cursor - patches, vertices, triangles;
    // beside it - the points tried, and the patches, vertices and triangles worked out for them
    private int pickCoverPatches, pickCoverVertices, pickCoverTriangles;
    private int pickBesideTried, pickBesidePatches, pickBesideVertices, pickBesideTriangles;
    private int pickInsideSeen;                 // (under the cursor the inside of a closed piece: seen through an opening - not a result)
    private nint pickNearWho;                   // (and the hit under the cursor nearest the camera: whose, its triangle (-1 none), how far)
    private int pickNearTri;
    private float pickNearDepth;

    /// <summary>A pick's working arrays over one surface - the UI side's own (the bone update keeps its own): made for that
    /// surface, made again when the skin's surface is another one. Each bone, patch and vertex is worked out at most once a
    /// pick (Round), whichever spot asked for it first.</summary>
    private sealed class SurfacePick {
        public readonly SurfaceMesh Mesh;
        public readonly Vector3[] World;          // per vertex: where it is now (world)
        public readonly Vector2[] Screen;
        public readonly float[] Depth;            // (m from the camera)
        public readonly bool[] Ok;                // worked out, and in front of the camera
        public readonly bool[] Clear;             // not there to the mouse: your arm that's busy, the hair in a kiss or refused, a Lalafell's parts
        public readonly sbyte[] Limb;             // the arm (or its hand) it's on: 0 left, 1 right, -1 neither
        public readonly int[] VertexRound, PatchRound, BoneRound;
        public readonly Matrix4x4[] Bone;         // per bone: from the rest pose to where it is now, in the world
        public readonly bool[] BoneOk;
        public readonly bool[] Near;              // per patch: covers the spot looked at now
        public readonly int[] Fresh;              // the vertices just worked out, to put on the screen
        public readonly Func<int, bool> Opaque;   // (a triangle with two or more corners Clear: not there - the skin behind it is)
        public int Round, FreshCount;
        public bool LooseDone;
        // this pick's
        public nint Who;
        public SkinCloud Cloud = null!;
        public PickState State = null!;
        public Body Body = null!;
        public Vector3 At, Scale;
        public Quaternion Turn;
        public Matrix4x4 Root;
        public bool NoHair, Lala, BusyLeft, BusyRight;

        public SurfacePick(SurfaceMesh mesh, List<string> boneNames) {
            Mesh = mesh;
            var n = mesh.Rest.Length;
            World = new Vector3[n]; Screen = new Vector2[n]; Depth = new float[n];
            Ok = new bool[n]; Clear = new bool[n]; Limb = new sbyte[n]; VertexRound = new int[n]; Fresh = new int[n];
            Near = new bool[mesh.Patches.Length]; PatchRound = new int[mesh.Patches.Length];
            var bones = boneNames.Count;
            Bone = new Matrix4x4[bones]; BoneOk = new bool[bones]; BoneRound = new int[bones];
            var sides = new sbyte[bones];
            for(var b = 0; b < bones; b++) sides[b] = (sbyte)ArmOrHandSide(boneNames[b]);
            for(var v = 0; v < n; v++) { var main = mesh.MainBone(v); Limb[v] = main >= 0 && main < bones ? sides[main] : (sbyte)-1; }
            Opaque = t => {
                var tri = Mesh.Tri;
                return (Clear[tri[t * 3]] ? 1 : 0) + (Clear[tri[t * 3 + 1]] ? 1 : 0) + (Clear[tri[t * 3 + 2]] ? 1 : 0) < 2;
            };
        }

        public void Begin(nint who, SkinCloud cloud, PickState state, Body body, Vector3 at, Quaternion turn, Vector3 scale, bool noHair, bool lala,
            bool busyLeft, bool busyRight) {
            if(++Round == int.MaxValue) { Array.Clear(VertexRound); Array.Clear(PatchRound); Array.Clear(BoneRound); Round = 1; }
            FreshCount = 0;
            LooseDone = false;
            Who = who; Cloud = cloud; State = state; Body = body;
            At = at; Turn = turn; Scale = scale;
            Root = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at);
            NoHair = noHair; Lala = lala; BusyLeft = busyLeft; BusyRight = busyRight;
        }
    }

    /// <summary>A bone of a pick's body, from the rest pose to where it is now in the world (once a pick).</summary>
    private bool SurfaceBoneNow(SurfacePick pick, int bone) {
        if((uint)bone >= (uint)pick.Bone.Length) return false;
        if(pick.BoneRound[bone] == pick.Round) return pick.BoneOk[bone];
        pick.BoneRound[bone] = pick.Round;
        var state = pick.State;
        var ok = bone < state.Known.Length && PickBone(pick.Who, pick.Body, pick.Cloud, state, bone);
        pick.BoneOk[bone] = ok;
        // (as PickSkin moves a point: into the bone's own rest space, grown as it is now, to where it is now - then the body's root)
        if(ok) pick.Bone[bone] = state.Move[bone] * pick.Root;
        return ok;
    }

    /// <summary>A surface vertex where it is now (once a pick), and whether it's there to the mouse.</summary>
    private void SurfaceSkinVertex(SurfacePick pick, int v) {
        if(pick.VertexRound[v] == pick.Round) return;
        pick.VertexRound[v] = pick.Round;
        pick.Ok[v] = false;
        var mesh = pick.Mesh;
        var area = (TouchArea)mesh.Area[v];
        pick.Clear[v] = pick.NoHair && area == TouchArea.Hair || pick.Lala && (LalaOff((ZoneKind)mesh.Kind[v]) || area == TouchArea.Hips) ||
                        pick.Who == pickNoLoose && (ZoneKind)mesh.Kind[v] is ZoneKind.Ears or ZoneKind.Tail ||
                        pick.Limb[v] == 0 && pick.BusyLeft || pick.Limb[v] == 1 && pick.BusyRight;
        var sum = Vector3.Zero;
        var total = 0f;
        var rest = mesh.Rest[v];
        for(var k = 0; k < SurfaceMesh.Slots; k++) {
            var w = mesh.Weights[v * SurfaceMesh.Slots + k];
            if(w == 0 || !SurfaceBoneNow(pick, mesh.Bones[v * SurfaceMesh.Slots + k])) continue;
            sum += Vector3.Transform(rest, pick.Bone[mesh.Bones[v * SurfaceMesh.Slots + k]]) * w;
            total += w;
        }
        if(total <= 2.55f) return;   // (none of its bones found: as PickSkin, under a hundredth of its weight)
        pick.World[v] = sum / total;
        pick.Fresh[pick.FreshCount++] = v;
    }

    /// <summary>
    /// The patches of a pick's surface that cover a spot on the screen - each patch's ball put on the screen, as
    /// PickBonesNear does for the mouse, only a few pixels round the spot - worked out and put on the screen (each once a
    /// pick, whichever spot asked first), and the vertices in no patch. Adds what it worked out to the counts.
    /// </summary>
    /// <returns>How near the camera the nearest of them could be (m); float.MaxValue: none covers it.</returns>
    private float SurfaceCover(SurfacePick pick, Vector2 spot, Vector3 camera, ref int patches, ref int vertices) {
        var mesh = pick.Mesh;
        Array.Clear(pick.Near);
        if(!ScreenProjection.TryGet(out var projection)) return float.MaxValue;
        float front;
        using(Time("pick: bones"))
            front = PickBonesNear(pick.Who, pick.Cloud, mesh.Patches, mesh.BonePatches, mesh.BoneBalls, mesh.LooseVerts.Length > 0, pick.Near,
                pick.At, pick.Turn, pick.Scale, spot, camera, PickCoverMargin * UiScale, pick.State, projection);
        using(Time("pick: skin")) {
            for(var p = 0; p < pick.Near.Length; p++) {
                if(!pick.Near[p] || pick.PatchRound[p] == pick.Round) continue;
                pick.PatchRound[p] = pick.Round;
                patches++;
                foreach(var v in mesh.PatchVerts[p]) SurfaceSkinVertex(pick, v);
            }
            if(!pick.LooseDone) {
                pick.LooseDone = true;
                foreach(var v in mesh.LooseVerts) SurfaceSkinVertex(pick, v);
            }
        }
        vertices += pick.FreshCount;
        using(Time("pick: on screen")) {
            for(var i = 0; i < pick.FreshCount; i++) {
                var v = pick.Fresh[i];
                var world = pick.World[v];
                // (off the screen's edge still counts - a triangle under the cursor may have a corner out there; behind the camera not)
                pick.Ok[v] = GameGui.WorldToScreen(world, out var screen, out _) && float.IsFinite(screen.X + screen.Y);
                pick.Screen[v] = screen;
                pick.Depth[v] = Vector3.Distance(camera, world);
            }
            pick.FreshCount = 0;
        }
        return front;
    }

    /// <summary>The triangle under a spot nearest the camera, of the patches covering it (SurfaceCover first) and the ones in
    /// no patch - not one Opaque says isn't there.</summary>
    private static bool SurfaceHitAt(SurfacePick pick, Vector2 spot, ref int triangles, out int tri, out Vector3 bary, out float depth) {
        var mesh = pick.Mesh;
        tri = -1; bary = default; depth = float.MaxValue;
        for(var p = 0; p < pick.Near.Length; p++) {
            if(!pick.Near[p]) continue;
            var tris = mesh.PatchTris[p];
            triangles += tris.Length;
            if(mesh.HitAt(spot, tris, pick.Screen, pick.Depth, pick.Ok, pick.Opaque, out var t, out var b, out var d) && d < depth) { tri = t; bary = b; depth = d; }
        }
        triangles += mesh.LooseTris.Length;
        if(mesh.LooseTris.Length > 0 && mesh.HitAt(spot, mesh.LooseTris, pick.Screen, pick.Depth, pick.Ok, pick.Opaque, out var lt, out var lb, out var ld) && ld < depth) {
            tri = lt; bary = lb; depth = ld;
        }
        return tri >= 0;
    }

    /// <summary>Which side of a triangle the camera sees: +1 its outside (its winding, turned out at the build), -1 its
    /// inside - by its corners as posed now, not the stored normals (a sheet's can't be trusted).</summary>
    private static int SurfaceSide(SurfacePick pick, int tri, Vector3 camera) {
        var corners = pick.Mesh.Tri;
        Vector3 a = pick.World[corners[tri * 3]], b = pick.World[corners[tri * 3 + 1]], c = pick.World[corners[tri * 3 + 2]];
        return Vector3.Dot(Vector3.Cross(b - a, c - a), camera - (a + b + c) / 3) >= 0 ? 1 : -1;
    }

    /// <summary>The corner of a hit that stands for it: its corners by weight, the first there to the mouse with a kept
    /// point of its own (a decimated vertex with none of its kind near hides what's behind it, but isn't picked); -1 none.</summary>
    private static int SurfaceCorner(SurfacePick pick, int tri, Vector3 bary) {
        var corners = pick.Mesh.Tri;
        float Weight(int k) => k == 0 ? bary.X : k == 1 ? bary.Y : bary.Z;
        int first = bary.X >= bary.Y && bary.X >= bary.Z ? 0 : bary.Y >= bary.Z ? 1 : 2;
        int second = (first + 1) % 3, third = (first + 2) % 3;
        if(Weight(third) > Weight(second)) (second, third) = (third, second);
        for(var i = 0; i < 3; i++) {
            var v = corners[tri * 3 + (i == 0 ? first : i == 1 ? second : third)];
            if(!pick.Clear[v] && pick.Mesh.Point[v] >= 0 && pick.Mesh.Point[v] < pick.Cloud.Vertices.Count) return v;
        }
        return -1;
    }

    /// <summary>Whether a spot of that part and touch zone can be picked (as the points' pick has it: a kiss anywhere; a hand
    /// the parts that are on and the touch zones; the hair's locks anywhere on it; never the belly here).</summary>
    private bool PickTakes(ZoneKind partKind, TouchArea area) {
        if(pickNoHair) return true;
        var touch = config.UseHands && ZoneDef.Touchable(partKind);
        var hairLock = area == TouchArea.Hair && config.ZoneOn(ZoneKind.Hair);
        if(!touch && !hairLock && (partKind is ZoneKind.Body or ZoneKind.Skin || !config.ZoneOn(partKind))) return false;
        return partKind != ZoneKind.Belly;
    }

    private static int SideOfPart(string bone) => bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;

    /// <summary>
    /// MeshPick on the bodies' surfaces (every body in pickBodies has one, nearest first). Under the cursor: only the patches
    /// covering it are worked out, and of their triangles the one nearest the camera is what's there - nothing behind it can
    /// be picked through it. Someone's hand right under the cursor wins unless a surface covers it by more than
    /// PickHiddenBehind (the hand's own skin is in the surface too). The hit's kept point is the result, if it can be
    /// picked and the camera sees its outside (a closed piece's inside is seen only through an opening: the neck, a hem);
    /// if not, or there's no hit (beside the body): SurfacePickBeside.
    /// </summary>
    private bool SurfacePickAll(Vector2 mouse, Vector3 camera, float wide, nint pickSelf, int pickHand, out nint actor, out ZoneKind kind, out int side, out int vertex,
        out SurfaceHit hit) {
        actor = 0; kind = default; side = -1; vertex = -1; hit = default;
        pickCoverPatches = pickCoverVertices = pickCoverTriangles = 0;
        pickBesideTried = pickBesidePatches = pickBesideVertices = pickBesideTriangles = 0;
        pickInsideSeen = 0;
        pickSurfaces.Clear();
        SurfacePick? best = null;
        var bestTri = -1;
        var bestBary = Vector3.Zero;
        var bestDepth = float.MaxValue;
        var handsDepth = float.MaxValue;   // (PickHands' own nearest: not used here)
        foreach(var (who, cloud, at, turn, scale, front, state, surface) in pickBodies) {
            // (all this one could have is behind the skin found under the cursor already: not it, nor the ones after it)
            if(front > bestDepth) break;
            pickBodiesSeen++;
            var pick = cloud.SurfacePickScratch;
            if(pick == null || pick.Mesh != surface) cloud.SurfacePickScratch = pick = new SurfacePick(surface!, cloud.BoneNames);
            // (your own arm and hand that's reaching or resting somewhere: not there to that hand's own button - what's under
            // it is; to the other hand's button, and with none pressed, it's there - as on the points, MeshPick)
            var ownBody = who == pickSelf;
            // (an arm of yours that lies on a table, a wall: that's what's taken hold of there, not the arm - SurfaceHands.cs)
            var resting = ownBody && press is not { Grabbing: true, Touch.Releasing: false } ? LeanArms(who) : 0;
            pick.Begin(who, cloud, state, BodyFor(who), at, turn, scale, pickNoHair || who == pickNoLoose || HairRefused(who), LalaGuard(who),
                ownBody && pickHand == 0 && hands[0] is { Releasing: false } || (resting & 1) != 0, ownBody && pickHand == 1 && hands[1] is { Releasing: false } || (resting & 2) != 0);
            pickSurfaces.Add(pick);
            pickPatchesAll += pick.Near.Length;
            int patches = pickCoverPatches, vertices = pickCoverVertices;
            var near = SurfaceCover(pick, mouse, camera, ref pickCoverPatches, ref pickCoverVertices);
            pickPatchesNear += pickCoverPatches - patches;
            pickPointsSeen += pickCoverVertices - vertices;
            if(near < bestDepth)
                using(Time("pick: on screen"))
                    if(SurfaceHitAt(pick, mouse, ref pickCoverTriangles, out var tri, out var bary, out var depth) && depth < bestDepth) {
                        best = pick; bestTri = tri; bestBary = bary; bestDepth = depth;
                    }
            // someone else's hands: picked too - grabbed at the wrist (holding hands is the hold hands key's only)
            if(pickSelf != 0 && who != pickSelf) PickHands(who, cloud, at, turn, scale, mouse, camera, wide, ref handsDepth);
        }
        pickNearWho = best?.Who ?? 0;
        pickNearTri = bestTri;
        pickNearDepth = bestDepth;
        // someone's hand right under the cursor, not hidden behind the skin there (its own skin is a few mm either side of
        // the hand's spot: only a surface in front by more than that hides it)
        var under = PickUnderCursor * UiScale;
        var hand = -1;
        var handDepth = float.MaxValue;
        for(var c = 0; c < pickCandidates.Count; c++)
            if(pickCandidates[c].Distance < under && pickCandidates[c].Depth < bestDepth + PickHiddenBehind && pickCandidates[c].Depth < handDepth) {
                handDepth = pickCandidates[c].Depth;
                hand = c;
            }
        if(hand >= 0) {
            actor = pickCandidates[hand].Who;
            kind = ZoneKind.Hand;
            side = pickCandidates[hand].HandSide;
            return true;
        }
        // the skin under the cursor: its kept point, if it can be picked there - and not the inside of a closed piece (seen
        // through an opening: the neck, the mouth, a hem - the near skin is beside it)
        var hitSide = best != null ? SurfaceSide(best, bestTri, camera) : 0;
        if(best != null && hitSide < 0 && !best.Mesh.Sheet[best.Mesh.PieceOf(bestTri)]) pickInsideSeen++;
        else if(best != null && SurfaceCorner(best, bestTri, bestBary) is var corner and >= 0 &&
           PickTakes((ZoneKind)best.Mesh.Kind[corner], (TouchArea)best.Mesh.Area[corner])) {
            var point = best.Cloud.Vertices[best.Mesh.Point[corner]];
            actor = best.Who;
            kind = point.Kind;
            vertex = point.Index;
            side = SideOfPart(point.PartBone);
            hit = new SurfaceHit(best.Mesh, bestTri, bestBary, hitSide);
            return true;
        }
        return SurfacePickBeside(mouse, camera, wide, out actor, out kind, out side, out vertex);
    }

    /// <summary>
    /// Nothing to pick right under the cursor (beside the body, or on what can't be taken): of the skin points near it that
    /// can be picked (found as the points' pick finds them) and the hands, the one nearest the cursor that no surface covers
    /// there by more than PickHiddenBehind - checked on only the patches covering its spot. At most PickTries are checked.
    /// No exact hit (the spot isn't under the cursor).
    /// </summary>
    private bool SurfacePickBeside(Vector2 mouse, Vector3 camera, float wide, out nint actor, out ZoneKind kind, out int side, out int vertex) {
        actor = 0; kind = default; side = -1; vertex = -1;
        foreach(var pick in pickSurfaces) {
            bool any;
            using(Time("pick: skin")) any = PickSkin(pick.Who, pick.Cloud, pick.State, pickScratch);
            if(!any) continue;
            pickPointsSeen += pickScratch.Count;
            using var onScreen = Time("pick: on screen");
            for(var i = 0; i < pickScratch.Count; i++) {
                var (model, v) = pickScratch[i];
                if((pick.BusyLeft || pick.BusyRight) && ArmOrHandSide(v.PartBone) is var limb and >= 0 && (limb == 0 ? pick.BusyLeft : pick.BusyRight)) continue;
                if(!PickTakes(v.Kind, v.Area)) continue;
                var world = pick.At + Vector3.Transform(model * pick.Scale, pick.Turn);
                if(!GameGui.WorldToScreen(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide) continue;
                pickCandidates.Add((pick.Who, v, -1, Vector3.Distance(camera, world), distance, screen));
            }
        }
        for(var tried = 0; tried < PickTries; tried++) {
            var next = -1;
            var nearest = float.MaxValue;
            for(var c = 0; c < pickCandidates.Count; c++) if(pickCandidates[c].Distance < nearest) { nearest = pickCandidates[c].Distance; next = c; }
            if(next < 0) return false;
            var found = pickCandidates[next];
            var mark = found;
            mark.Distance = float.MaxValue;   // (tried)
            pickCandidates[next] = mark;
            pickBesideTried++;
            if(SurfaceCovered(found.Screen, found.Depth - PickHiddenBehind, camera)) continue;
            actor = found.Who;
            if(found.V == null) { kind = ZoneKind.Hand; side = found.HandSide; return true; }
            kind = found.V.Kind;
            vertex = found.V.Index;
            side = SideOfPart(found.V.PartBone);
            return true;
        }
        return false;
    }

    /// <summary>Whether any of the pick's surfaces has a triangle at a spot on the screen nearer the camera than
    /// <paramref name="depth"/>.</summary>
    private bool SurfaceCovered(Vector2 spot, float depth, Vector3 camera) {
        foreach(var pick in pickSurfaces) {
            if(SurfaceCover(pick, spot, camera, ref pickBesidePatches, ref pickBesideVertices) >= depth) continue;   // (none of it that near)
            using(Time("pick: on screen"))
                if(SurfaceHitAt(pick, spot, ref pickBesideTriangles, out _, out _, out var front) && front < depth) return true;
        }
        return false;
    }

    /// <summary>
    /// Dev only (for the game checks; goes when the points' pick does): the pick at a spot on the screen, on the surface or
    /// on the points whatever the setting, so the two can be compared. <paramref name="actors"/>: whose skin (null: everyone
    /// the mouse picks on now). <paramref name="onSurface"/>: the surface's pick ran (asked for, but a body there had none
    /// yet: the points' ran - asked again a moment later, it's being built). <paramref name="vertexWorld"/>: the picked
    /// skin point where it is now; <paramref name="hitWorld"/>: the spot on the hit triangle (NaN: none).
    /// </summary>
    internal bool DebugPickAt(Vector2 screen, bool surface, out nint actor, out int vertex, out Vector3 vertexWorld, out bool onSurface,
        out Vector3 hitWorld, IEnumerable<nint>? actors = null) =>
        DebugPickAt(screen, surface, out actor, out vertex, out vertexWorld, out onSurface, out hitWorld, out _, out _, out _, out _, actors);

    /// <summary>The same, and what the surface's pick found right under the cursor whatever it picked in the end (for
    /// DebugPickBrute to be compared with): whose surface, the triangle nearest the camera (-1 none - or not the surface's
    /// pick) and how far (m), and whether it was the inside of a closed piece (then not the result: beside it was).</summary>
    internal unsafe bool DebugPickAt(Vector2 screen, bool surface, out nint actor, out int vertex, out Vector3 vertexWorld, out bool onSurface,
        out Vector3 hitWorld, out nint nearActor, out int nearTri, out float nearDepth, out bool insideSeen, IEnumerable<nint>? actors = null) {
        actor = 0; vertex = -1; vertexWorld = hitWorld = new Vector3(float.NaN); onSurface = false;
        nearActor = 0; nearTri = -1; nearDepth = float.MaxValue; insideSeen = false;
        if(!CameraPosition(out var camera)) return false;
        bool picked;
        SurfaceHit hit;
        pickSurfaceForce = surface;
        try { picked = MeshPick(screen, camera, actors ?? pickActors, out actor, out _, out _, out vertex, out hit); }
        finally { pickSurfaceForce = null; }
        onSurface = pickRanOnSurface;
        if(onSurface) { nearActor = pickNearWho; nearTri = pickNearTri; nearDepth = pickNearDepth; insideSeen = pickInsideSeen > 0; }
        if(!picked || vertex < 0 || !skins.TryGetValue(actor, out var cloud) || vertex >= cloud.Vertices.Count) return picked;
        var pose = Pose(actor, out _);
        if(pose != null && Root(actor, out var at, out var turn, out var scale) && SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[vertex], out var model, out _))
            vertexWorld = at + Vector3.Transform(model * scale, turn);
        if(hit.Mesh != null && cloud.SurfacePickScratch is { } pick && pick.Mesh == hit.Mesh) {
            var corners = hit.Mesh.Tri;
            hitWorld = pick.World[corners[hit.Tri * 3]] * hit.Bary.X + pick.World[corners[hit.Tri * 3 + 1]] * hit.Bary.Y + pick.World[corners[hit.Tri * 3 + 2]] * hit.Bary.Z;
        }
        return true;
    }

    /// <summary>
    /// Dev only (the game checks): the triangle under a spot on the screen nearest the camera, of ALL of one character's
    /// surface - every vertex worked out and put on the screen, not only the patches covering the spot - with the same
    /// transparency as the pick (a pick at the spot on that character first, for the bones and the scratch). Its triangle
    /// and how far (m), the side the camera sees (+1 outside, -1 inside), whether its piece is a sheet, and the kind byte
    /// of its corner weighted most (SurfaceSource.NoKind: skin the points leave out). False: no hit, or no surface there.
    /// </summary>
    internal bool DebugPickBrute(Vector2 screen, nint actor, out int tri, out float depth, out int side, out bool sheet, out int kind) {
        tri = -1; depth = float.MaxValue; side = 0; sheet = false; kind = -1;
        if(!CameraPosition(out var camera)) return false;
        pickSurfaceForce = true;
        try { MeshPick(screen, camera, new[] { actor }, out _, out _, out _, out _, out _); }
        finally { pickSurfaceForce = null; }
        if(!pickRanOnSurface) return false;
        var pick = pickSurfaces.Find(p => p.Who == actor);
        if(pick == null) return false;
        var mesh = pick.Mesh;
        // (in the same round as that pick: what it worked out already stays, the rest is worked out now)
        for(var v = 0; v < mesh.Rest.Length; v++) SurfaceSkinVertex(pick, v);
        for(var i = 0; i < pick.FreshCount; i++) {
            var v = pick.Fresh[i];
            var world = pick.World[v];
            pick.Ok[v] = GameGui.WorldToScreen(world, out var onScreen, out _) && float.IsFinite(onScreen.X + onScreen.Y);
            pick.Screen[v] = onScreen;
            pick.Depth[v] = Vector3.Distance(camera, world);
        }
        pick.FreshCount = 0;
        var all = new int[mesh.TriCount];
        for(var t = 0; t < all.Length; t++) all[t] = t;
        if(!mesh.HitAt(screen, all, pick.Screen, pick.Depth, pick.Ok, pick.Opaque, out tri, out var bary, out depth)) return false;
        side = SurfaceSide(pick, tri, camera);
        sheet = mesh.Sheet[mesh.PieceOf(tri)];
        kind = mesh.Kind[mesh.NearestCorner(tri, bary)];
        return true;
    }

    // ---------------------------------------------------------------- a hand landing on the surface (bone update)

    private const float SurfaceFloodReach = 0.16f;   // (m along the surface, at rest: the skin round a landing, for the palm and fingers)
    private const int SurfaceFloodMost = 450;        // (...thinned to this many at most)
    private const float SurfaceCloseBy = 0.095f;      // (m, at rest: of those, what a facing's read from - SurfaceAround - and a little more)
    private const float SurfaceLandNear = 0.04f;     // (m: the surface nearest a spot is looked for in the patches whose ball comes this near it)
    private const float SurfaceLayers = 0.01f;       // (m: surface this much further off than the nearest is as near - of those, the one facing the shoulder)

    /// <summary>A landing's working arrays over one surface - the bone update's own (the pick keeps its own): made for that
    /// surface, made again when the skin's surface is another one. Each vertex is worked out at most once a landing (Round).</summary>
    private sealed class SurfaceLanding {
        public readonly SurfaceMesh Mesh;
        public readonly Vector3[] Now;            // per vertex: where it is now (its character's model space; NaN: its bones not found)
        public readonly int[] VertexRound;
        public readonly Vector3[] PatchAt;        // per patch: its middle at rest (model space; NaN: its bone's rest not known)
        public readonly List<int> Flood = new();
        public readonly Func<int, bool>[] OffArm; // (per hand side: a vertex not on that arm's own skin - the flood's, made once)
        public readonly int[] FloodMark;          // (per vertex: FloodRound - in the flood a wheel's slide stays within)
        public int[] Tris = new int[1024];        // (the triangles looked at for the surface nearest a spot, TriCount of them)
        public int TriCount, Round, FloodRound;

        public SurfaceLanding(SurfaceMesh mesh, SkinCloud cloud) {
            Mesh = mesh;
            Now = new Vector3[mesh.Rest.Length];
            VertexRound = new int[mesh.Rest.Length];
            FloodMark = new int[mesh.Rest.Length];
            PatchAt = new Vector3[mesh.Patches.Length];
            for(var p = 0; p < PatchAt.Length; p++) {
                var (bone, local, _) = mesh.Patches[p];
                PatchAt[p] = bone < cloud.BoneNames.Count && cloud.Rest.TryGetValue(cloud.BoneNames[bone], out var rest)
                    ? rest.At + Vector3.Transform(local, rest.Turn) : new Vector3(float.NaN);
            }
            OffArm = new Func<int, bool>[] { v => mesh.ArmSide[v] != 0, v => mesh.ArmSide[v] != 1 };
        }

        public void Begin() {
            if(++Round == int.MaxValue) { Array.Clear(VertexRound); Round = 1; }
            TriCount = 0;
        }

        public void AddTris(int[] tris) {
            if(TriCount + tris.Length > Tris.Length) Array.Resize(ref Tris, Math.Max(Tris.Length * 2, TriCount + tris.Length));
            Array.Copy(tris, 0, Tris, TriCount, tris.Length);
            TriCount += tris.Length;
        }

        /// <summary>The vertices of Flood (as it is now) marked: InFlood says yes to them and the vertices welded to them.</summary>
        public void MarkFlood() {
            if(++FloodRound == int.MaxValue) { Array.Clear(FloodMark); FloodRound = 1; }
            foreach(var v in Flood) FloodMark[v] = FloodRound;
        }

        public bool InFlood(int v) => FloodMark[Mesh.Weld[v]] == FloodRound;
    }

    /// <summary>A surface vertex where it's drawn now and its outward facing (its character's model space), from its bones
    /// as they are this frame (SkinBoneNow, as SkinPointNow moves a skin point). False if none of its bones is found.</summary>
    private unsafe bool SurfaceVertexNow(Body body, hkaPose* pose, SkinCloud cloud, SurfaceMesh mesh, int v, out Vector3 at, out Vector3 normal) {
        at = normal = default;
        var sum = Vector3.Zero;
        var facing = Vector3.Zero;
        var total = 0f;
        var rest = mesh.Rest[v];
        var restNormal = mesh.Normal[v];
        var bones = cloud.BoneNames.Count;
        for(var k = 0; k < SurfaceMesh.Slots; k++) {
            var w = mesh.Weights[v * SurfaceMesh.Slots + k];
            if(w == 0) continue;
            int bone = mesh.Bones[v * SurfaceMesh.Slots + k];
            if(bone >= bones || !SkinBoneNow(body, pose, cloud, bone, out var m)) continue;
            sum += Vector3.Transform(rest, m) * w;
            facing += Vector3.TransformNormal(restNormal, m) * w;
            total += w;
        }
        if(total <= 2.55f) return false;   // (as the pick has it: under a hundredth of its weight found)
        at = sum / total;
        normal = facing.LengthSquared() > 1e-10f ? Vector3.Normalize(facing) : Vector3.Zero;
        return true;
    }

    /// <summary>The spot at <paramref name="bary"/> on a surface triangle as drawn now, and its facing: its corners' outward
    /// blended, times <paramref name="sign"/> (the triangle's own facing where they cancel out - a two-sided card).</summary>
    private unsafe bool SurfaceSpotNow(Body body, hkaPose* pose, SkinCloud cloud, SurfaceMesh mesh, int tri, Vector3 bary, int sign, out Vector3 at, out Vector3 facing) {
        at = facing = default;
        if((uint)tri >= (uint)mesh.TriCount) return false;
        var corners = mesh.Tri;
        if(!SurfaceVertexNow(body, pose, cloud, mesh, corners[tri * 3], out var a, out var na) ||
           !SurfaceVertexNow(body, pose, cloud, mesh, corners[tri * 3 + 1], out var b, out var nb) ||
           !SurfaceVertexNow(body, pose, cloud, mesh, corners[tri * 3 + 2], out var c, out var nc)) return false;
        at = a * bary.X + b * bary.Y + c * bary.Z;
        var n = na * bary.X + nb * bary.Y + nc * bary.Z;
        var face = Vector3.Cross(b - a, c - a);
        if(n.LengthSquared() < 1e-8f || Vector3.Dot(n, face) < 0) n = face;   // (a thin strap's corners can lean over to its other side)
        facing = SafeNormal(n * sign, Vector3.UnitZ);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>Whether a pick's hit is on <paramref name="mesh"/> and stands for <paramref name="vertex"/> (one of its
    /// corners' kept point: what the pick gave with it) - a hit left over from another spot is never used.</summary>
    private static bool HitFor(SurfaceHit hit, SurfaceMesh mesh, int vertex) {
        if(hit.Mesh != mesh || (uint)hit.Tri >= (uint)mesh.TriCount || vertex < 0 || !float.IsFinite(hit.Bary.X + hit.Bary.Y + hit.Bary.Z)) return false;
        for(var k = 0; k < 3; k++) if(mesh.Point[mesh.Tri[hit.Tri * 3 + k]] == vertex) return true;
        return false;
    }

    /// <summary>A surface vertex as a spot on a triangle: one using it (FirstTri), at that corner.</summary>
    private static bool CornerOf(SurfaceMesh mesh, int v, out int tri, out Vector3 bary) {
        tri = -1;
        bary = default;
        if((uint)v >= (uint)mesh.Rest.Length) return false;
        var t = mesh.FirstTri[v];
        if((uint)t >= (uint)mesh.TriCount) return false;
        for(var k = 0; k < 3; k++)
            if(mesh.Weld[mesh.Tri[t * 3 + k]] == mesh.Weld[v]) {
                tri = t;
                bary = k == 0 ? Vector3.UnitX : k == 1 ? Vector3.UnitY : Vector3.UnitZ;
                return true;
            }
        return false;
    }

    /// <summary>
    /// D6: a hand lands on the skin's surface - on a triangle, at its corners' weights: the spot clicked (the hold's hit),
    /// else the clicked skin point's own surface vertex (a pair's click, the group grab's mirrored hand...), else the surface
    /// nearest <paramref name="spot"/> (SurfaceClosest). Which way it faces: SurfaceMesh.LandingSign - a closed piece (the
    /// body) its outside, whatever side was clicked; a sheet the side clicked, else the side toward
    /// <paramref name="shoulder"/> (the arm's, in their model space as <paramref name="spot"/> is). The skin round it, for the
    /// palm and fingers: walked along the surface from there (never the far side of a thin part, nor a lining), thinned
    /// evenly - on your own body, never onto the touching arm's own skin. False when the surface can't serve: AnchorHand then.
    /// A resting hand lands on any body skin (no kind too: the shoulder cap); a part's (breasts, butt with the thighs,
    /// balls) only on that part - the skin round it is still all of it, whatever kind.
    /// <paramref name="slid"/>: the butt's wheel slid the hand's landing (on this surface) along the skin to
    /// <paramref name="spot"/> - it lands on the surface nearest there, of the skin round that landing (before thinning)
    /// only, so never onto another layer; false: none there (that landing stays). <paramref name="moveTo"/>: the landing (on
    /// this surface) moved to that surface vertex, where the arm reaches (SurfaceReachPick). Any other landing is checked once
    /// for that (ReachMoveDue).
    /// </summary>
    private unsafe bool AnchorSurface(HandHold hold, SkinCloud cloud, SurfaceMesh mesh, ZoneKind kind, Vector3 spot, Vector3 shoulder, bool slid = false, int moveTo = -1) {
        if(handsCheapNow) return false;   // (a pair's hand some way off: on its spot, not stuck to the skin)
        if((slid || moveTo >= 0) && (hold.SurfMesh != mesh || hold.SurfCloud != cloud)) return false;
        using var timing = Time("hands: landing on skin");
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        var scratch = cloud.SurfaceLandScratch;
        if(scratch == null || scratch.Mesh != mesh) cloud.SurfaceLandScratch = scratch = new SurfaceLanding(mesh, cloud);
        var ownArm = SurfaceOwnArm(hold);
        var offArm = ownArm >= 0 ? scratch.OffArm[ownArm] : null;
        bool Takes(int v) => SurfaceTakes(mesh, kind, ownArm, v);
        int tri;
        Vector3 bary;
        var side = 0;
        string how;
        var clicked = hold.ClickedCloud == cloud && hold.ClickedVertex >= 0 && hold.ClickedVertex < cloud.Vertices.Count ? hold.ClickedVertex : -1;
        if(moveTo >= 0) {
            if(!CornerOf(mesh, moveTo, out tri, out bary)) return false;
            how = "moved to where the arm reaches";
        } else if(slid) {
            using(Time("landing: flood")) {
                mesh.Flood(hold.SurfTri, hold.SurfBary, SurfaceFloodReach, offArm, scratch.Flood);
                scratch.MarkFlood();
            }
            bool InFloodTakes(int v) => scratch.InFlood(v) && Takes(v);
            using(Time("landing: nearest"))
                if(!SurfaceClosest(scratch, body, pose, cloud, spot, shoulder, InFloodTakes, out tri, out bary)) return false;
            how = "slid by the wheel, the surface nearest";
        } else if(HitFor(hold.ClickedHit, mesh, clicked)) {
            (tri, bary, side) = (hold.ClickedHit.Tri, hold.ClickedHit.Bary, hold.ClickedHit.Side);
            how = "the spot clicked";
        } else if(clicked >= 0 && CornerOf(mesh, cloud.Vertices[clicked].Surf, out tri, out bary)) how = "the clicked point's surface vertex";
        else {
            using(Time("landing: nearest"))
                if(!SurfaceClosest(scratch, body, pose, cloud, spot, shoulder, Takes, out tri, out bary)) return false;
            how = "the surface nearest";
        }
        if(!SurfaceSpotNow(body, pose, cloud, mesh, tri, bary, 1, out var at, out var outward)) return false;
        // (slid or moved: still on the piece it was on - facing as it did there)
        var sign = slid || moveTo >= 0 ? hold.SurfSign : mesh.LandingSign(tri, side, outward, shoulder - at);
        var flood = scratch.Flood;
        int flooded;
        using(Time("landing: flood")) {
            mesh.Flood(tri, bary, SurfaceFloodReach, offArm, flood);
            flooded = flood.Count;
            SurfaceMesh.Thin(flood, SurfaceFloodMost);
        }
        if(flood.Count < 8) return false;   // (too little skin round it for the palm and fingers: the points' way)
        var piece = mesh.PieceOf(tri);
        hold.SurfMesh = mesh;
        hold.SurfCloud = cloud;
        hold.SurfTri = tri;
        hold.SurfBary = bary;
        hold.SurfSign = sign;
        hold.SurfNear = flood.ToArray();
        var rest = mesh.Rest[mesh.Tri[tri * 3]] * bary.X + mesh.Rest[mesh.Tri[tri * 3 + 1]] * bary.Y + mesh.Rest[mesh.Tri[tri * 3 + 2]] * bary.Z;
        hold.SurfClose = Array.FindAll(hold.SurfNear, v => Vector3.Distance(mesh.Rest[v], rest) < SurfaceCloseBy);
        hold.SurfFlooded = flooded;
        hold.SurfSheet = piece >= 0 && piece < mesh.Sheet.Length && mesh.Sheet[piece];
        hold.LandedHow = $"surface ({how})";
        hold.ReachMoveDue = moveTo < 0;
        (hold.ReachSearchDue, hold.ReachDueFor, hold.ReachDueFrames) = (false, 0, 0);
        if(moveTo < 0) (hold.ReachMoved, hold.ReachAskTri, hold.ReachAskBary) = (0, tri, bary);
        // (the points' landing let go: a hold is on one or the other)
        hold.Anchor = hold.Near = null;
        hold.AnchorSign = hold.NearSign = null;
        hold.AnchorCloud = null;
        return true;
    }

    /// <summary>On your own body, the arm whose skin a hand's landing leaves out (its own: right by the hand, but not what it
    /// rests on, nor what the fingers of a hand on a breast find); -1 none.</summary>
    private static int SurfaceOwnArm(HandHold hold) => hold.OwnBody && hold.Side is 0 or 1 ? hold.Side : -1;

    /// <summary>Whether a hold may land on a surface vertex: resting on the skin, any body skin (skin the points leave out -
    /// no kind: the shoulder cap - too); a part, only that part (the butt with the thighs) - never the arm <paramref name="ownArm"/>.</summary>
    private static bool SurfaceTakes(SurfaceMesh mesh, ZoneKind kind, int ownArm, int v) {
        var also = kind == ZoneKind.Butt ? ZoneKind.Thighs : kind;
        var taken = kind == ZoneKind.Skin ? mesh.Kind[v] == SurfaceSource.NoKind || ZoneDef.Touchable((ZoneKind)mesh.Kind[v]) : mesh.Kind[v] == (byte)kind || mesh.Kind[v] == (byte)also;
        return taken && (ownArm < 0 || mesh.ArmSide[v] != ownArm);
    }

    private const float ReachMoveShort = 0.06f;   // (model units: a landing nearer the shoulder than the arm folds by more than this is not moved - too far off what was asked)
    private const float ReachMoveMost = 0.08f;    // (m along the surface, at rest: as far as a landing is moved to where the arm reaches)
    private const float ReachMoveRing = 0.01f;    // (m: ...looked for ring by ring, this wide - one reach test a ring)
    private const int ReachMoveAgain = 2;         // (moved: checked again the next frame, at most this many times a landing)
    private const float ReachFromAsked = 0.10f;   // (m, in the world: never moved further than this from the spot first asked for)
    private const float ReachMoveUnder = 0.4f;    // (a spot it moves to: judged this well in reach at least - a margin under ArmReaching.SlideUnder)
    private const float ReachWaitMost = 0.75f;    // (s: a landing's check waits this long at most for an aim that's settled - the hold blends in in ReachTime)
    private const float ReachSettleWithin = 0.002f;   // (m, in the world: settled once the palm's later changes moved by no more than this since last frame)
    // (the spots round a landing it may move to - the bone update's only, built in a hand's landing section and judged in its
    // arm solve the same frame: surface vertex, along the surface, from the shoulder, where it is now and its outward (the
    // hand's model space), and the aim there of those NearestReached will test (null: not tested) - for reachMoveFor, then)
    private readonly List<int> reachMoveVertex = new();
    private readonly List<float> reachMoveAlong = new(), reachMoveFrom = new();
    private readonly List<Vector3> reachMoveAt = new(), reachMoveOut = new();
    private readonly List<(Vector3 Palm, Vector3 Face, Vector3 Fingers)?> reachMoveAim = new();
    private HandHold? reachMoveFor;
    private int reachMoveFrame = -1;
    private Vector3 reachMoveShoulder;   // (the arm's shoulder, in the held body's model space: for landing there)

    /// <summary>
    /// A hand just landed on the surface (AnchorSurface), checked once (ReachMoveDue) for being out of the arm's reach for
    /// being too near its own shoulder - the short term alone puts it out (nearer than the arm folds, by no more than
    /// ReachMoveShort; a folded arm may have its wrist a little past its stop too, and that's judged at the spot it moves to).
    /// One judge: <paramref name="score"/> and <paramref name="shortBy"/> (model units) are the frame's own judging of the
    /// anchor (Hands.cs: what lets go of it too), on the first frame whose aim has settled (<paramref name="settled"/>: false,
    /// it waited ReachWaitMost for that), <paramref name="frame"/> frames after the landing. True: too near - the spots round
    /// it are aimed next frame (SurfaceReachSpots) and the nearest the arm reaches taken (SurfaceReachPick). Checked again
    /// after a move: not well in reach there (SlideUnder, the short term in it), it's looked round again. What it decided
    /// goes into hold.ReachMoveNote (<paramref name="scale"/>: the hand's model space to the world, for the note).
    /// </summary>
    private bool SurfaceReachGate(HandHold hold, float score, float shortBy, float scale, int frame, bool settled) {
        var when = FormattableString.Invariant($"frame {frame}{(settled ? "" : ", not settled")}");
        var shortCm = shortBy * scale * 100;
        if(hold.ReachMoved > 0) {
            if(score <= ArmReaching.SlideUnder || shortBy <= 0) { SurfaceReachDone(hold, FormattableString.Invariant($"stays ({score:0.00}) after the move, {when}")); return false; }
        } else {
            if(score <= ArmReaching.OutPast) { SurfaceReachDone(hold, FormattableString.Invariant($"reaches ({score:0.00}), {when}")); return false; }
            if(shortBy / ArmReaching.ShortMost <= ArmReaching.OutPast) {
                SurfaceReachDone(hold, FormattableString.Invariant($"not too near (score {score:0.00}, short {shortCm:0.0} cm), {when}"));
                return false;
            }
        }
        if(shortBy > ReachMoveShort) { SurfaceReachDone(hold, FormattableString.Invariant($"too far too near (short {shortCm:0.0} cm), {when}")); return false; }
        (hold.ReachGateScore, hold.ReachGateWhen) = (score, when);
        return true;
    }

    /// <summary>A landing's check done (no move): what it decided, added on after "; " to a check after a move.</summary>
    private static void SurfaceReachDone(HandHold hold, string note) {
        hold.ReachMoveDue = hold.ReachSearchDue = false;
        SurfaceReachNote(hold, note);
    }

    private static void SurfaceReachNote(HandHold hold, string note) =>
        hold.ReachMoveNote = hold.ReachMoved > 0 && hold.ReachMoveNote.Length > 0 ? $"{hold.ReachMoveNote}; {note}" : note;

    /// <summary>
    /// A landing judged too near its shoulder (SurfaceReachGate): the spots round it it may move to - of the skin round it the
    /// hold may land on (the same piece, a part on its part; resting on the skin, the kinds it rests on now or was first
    /// asked onto too), at most ReachMoveMost away along it and ReachFromAsked from the spot first asked for - and of those
    /// the ones SurfaceMesh.NearestReached will test (the landing first, then the one furthest from the shoulder in each
    /// ring) aimed by <paramref name="aim"/> (a spot on the skin and its outward, the hand's model space: the palm, its
    /// facing and the fingers - Hands.cs AimOn), in the landing section as the anchor is. Judged in the arm solve the same
    /// frame (SurfaceReachPick). <paramref name="shoulderMine"/>, <paramref name="shoulderTheirs"/>: the arm's shoulder in
    /// the hand's model space and in the held body's; <paramref name="scale"/>: the hand's model space to the world.
    /// </summary>
    private unsafe bool SurfaceReachSpots(HandHold hold, ZoneKind kind, Func<Vector3, Vector3> toMine, Func<Vector3, Vector3> turnToMine, Vector3 shoulderMine,
        Vector3 shoulderTheirs, float scale, Func<Vector3, Vector3, (Vector3 Palm, Vector3 Face, Vector3 Fingers)> aim) {
        reachMoveFor = null;
        var cloud = hold.SurfCloud;
        var mesh = hold.SurfMesh;
        if(cloud == null || mesh == null || mesh != cloud.Surface || cloud.SurfaceLandScratch is not { } scratch || scratch.Mesh != mesh) return false;
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        if(!SurfaceSpotNow(body, pose, cloud, mesh, hold.SurfTri, hold.SurfBary, hold.SurfSign, out var landedAt, out var landedOut)) return false;
        using var timing = Time("landing: reach move");
        var landedAtMine = toMine(landedAt);
        var landedOutMine = SafeNormal(turnToMine(landedOut), Vector3.UnitZ);
        reachMoveVertex.Clear(); reachMoveAlong.Clear(); reachMoveFrom.Clear(); reachMoveAt.Clear(); reachMoveOut.Clear(); reachMoveAim.Clear();
        reachMoveVertex.Add(-1); reachMoveAlong.Add(0); reachMoveFrom.Add(Vector3.Distance(landedAtMine, shoulderMine)); reachMoveAt.Add(landedAtMine); reachMoveOut.Add(landedOutMine);
        reachMoveAim.Add(null);
        var ownArm = SurfaceOwnArm(hold);
        // (over the skin the hold may land on, and skin of the kinds it rests on now or was first asked onto - a hand resting on
        // the skin, clicked on a breast, lands on the breast itself: it may move over that too. Never a part onto no kind)
        var restKind = new List<byte>(6);
        // (a part's hold stays on its part: only a hand resting on the skin)
        if(kind == ZoneKind.Skin) foreach(var t in new[] { hold.SurfTri, hold.ReachAskTri })
            if((uint)t < (uint)mesh.TriCount)
                for(var k = 0; k < 3; k++) if(mesh.Kind[mesh.Tri[t * 3 + k]] is var rk && rk != SurfaceSource.NoKind) restKind.Add(rk);
        bool MayMoveOnto(int v) => SurfaceTakes(mesh, kind, ownArm, v) || restKind.Contains(mesh.Kind[v]) && (ownArm < 0 || mesh.ArmSide[v] != ownArm);
        var askedFirstMine = (uint)hold.ReachAskTri < (uint)mesh.TriCount && SurfaceSpotNow(body, pose, cloud, mesh, hold.ReachAskTri, hold.ReachAskBary, hold.SurfSign, out var askedFirst, out _)
            ? toMine(askedFirst) : landedAtMine;
        var flood = scratch.Flood;
        mesh.Flood(hold.SurfTri, hold.SurfBary, ReachMoveMost, MayMoveOnto, flood);
        var start = mesh.RestAt(hold.SurfTri, hold.SurfBary);
        foreach(var v in flood) {
            if(!SurfaceVertexNow(body, pose, cloud, mesh, v, out var at, out var normal) || normal == Vector3.Zero) continue;
            var atMine = toMine(at);
            if(Vector3.Distance(atMine, askedFirstMine) * scale > ReachFromAsked) continue;
            reachMoveVertex.Add(v);
            // (the flood walks along the surface, nearest first: as the crow flies at rest is about that, this near)
            reachMoveAlong.Add(Vector3.Distance(mesh.Rest[v], start));
            reachMoveFrom.Add(Vector3.Distance(atMine, shoulderMine));
            reachMoveAt.Add(atMine);
            reachMoveOut.Add(SafeNormal(turnToMine(normal * hold.SurfSign), landedOutMine));
            reachMoveAim.Add(null);
        }
        // (the ones it'll test: the same spots give the same choice - aimed now, judged with the arm)
        SurfaceMesh.NearestReached(CollectionsMarshal.AsSpan(reachMoveAlong), CollectionsMarshal.AsSpan(reachMoveFrom), ReachMoveRing, ReachMoveMost, i => {
            if(i > 0) reachMoveAim[i] = aim(reachMoveAt[i], reachMoveOut[i]);
            return false;
        }, out _);
        (reachMoveFor, reachMoveFrame, reachMoveShoulder) = (hold, renderFrame, shoulderTheirs);
        return true;
    }

    /// <summary>
    /// The spots round a landing judged too near its shoulder (SurfaceReachSpots, this frame): moved to the nearest one
    /// <paramref name="reach"/> says is well in reach (ReachMoveUnder: a margin under ArmReaching.SlideUnder) -
    /// <paramref name="reach"/> judges an aim (the palm, its facing, the fingers: the hand's model space) as the frame judges
    /// the anchor. Gliding over, as a landing does; checked again from the next frame (ReachMoveAgain times at most). True if
    /// it moved (<paramref name="reached"/>: there). What it decided goes into hold.ReachMoveNote (<paramref name="frame"/>:
    /// frames since the landing; <paramref name="scale"/>: the hand's model space to the world).
    /// </summary>
    private unsafe bool SurfaceReachPick(HandHold hold, ZoneKind kind, float scale, int frame, Func<Vector3, Vector3, Vector3, ArmReached> reach, out ArmReached reached) {
        reached = default;
        var built = reachMoveFor == hold && reachMoveFrame == renderFrame;
        reachMoveFor = null;
        var cloud = hold.SurfCloud;
        var mesh = hold.SurfMesh;
        var pose = Pose(hold.Actor, out _);
        if(!built || cloud == null || mesh == null || mesh != cloud.Surface || pose == null) {
            SurfaceReachDone(hold, FormattableString.Invariant($"couldn't look round it, frame {frame}"));
            return false;
        }
        using var timing = Time("landing: reach move");
        var body = BodyFor(hold.Actor);
        ArmReached found = default;
        var best = float.MaxValue;
        bool Reaches(int i) {
            if(i == 0 || reachMoveAim[i] is not { } there) return false;   // (the landing's own: judged by the frame)
            var judged = reach(there.Palm, there.Face, there.Fingers);
            best = MathF.Min(best, judged.Score);
            if(judged.Score > ReachMoveUnder) return false;
            found = judged;
            return true;
        }
        var chosen = SurfaceMesh.NearestReached(CollectionsMarshal.AsSpan(reachMoveAlong), CollectionsMarshal.AsSpan(reachMoveFrom), ReachMoveRing, ReachMoveMost, Reaches, out var tests);
        if(chosen <= 0) {
            SurfaceReachDone(hold, tests > 1 ? FormattableString.Invariant($"none of {tests - 1} reaches (best {best:0.00}), {hold.ReachGateWhen}") : $"none round it to try, {hold.ReachGateWhen}");
            return false;
        }
        var moved = Vector3.Distance(reachMoveAt[0], reachMoveAt[chosen]) * scale;   // (m, in the world)
        var hadSpot = SurfaceSpotNow(body, pose, cloud, mesh, hold.SurfTri, hold.SurfBary, hold.SurfSign, out var landedAt, out var landedOut);
        if(!AnchorSurface(hold, cloud, mesh, kind, default, reachMoveShoulder, moveTo: reachMoveVertex[chosen])) {
            SurfaceReachDone(hold, FormattableString.Invariant($"couldn't land there, frame {frame}"));
            return false;
        }
        hold.ReachMoved++;
        hold.ReachMoveDue = hold.ReachMoved <= ReachMoveAgain;   // (checked again from next frame, round the new landing)
        hold.LandedHow = FormattableString.Invariant($"surface (moved {moved * 100:0.0} cm to where the arm reaches)");
        var nth = hold.ReachMoved == 2 ? "nd" : hold.ReachMoved == 3 ? "rd" : "th";
        var note = hold.ReachMoved > 1
            ? FormattableString.Invariant($"moved again {moved * 100:0.0} cm: {hold.ReachGateScore:0.00} -> {found.Score:0.00} ({hold.ReachMoved}{nth}), judged {hold.ReachGateWhen}, moved frame {frame}")
            : FormattableString.Invariant($"moved {moved * 100:0.0} cm: {hold.ReachGateScore:0.00} -> {found.Score:0.00}, {tests} tests, judged {hold.ReachGateWhen}, moved frame {frame}");
        hold.ReachMoveNote = hold.ReachMoved > 1 && hold.ReachMoveNote.Length > 0 ? $"{hold.ReachMoveNote}; {note}" : note;
        // glide over from where it was (as a landing does)
        if(hadSpot && SurfaceSpotNow(body, pose, cloud, mesh, hold.SurfTri, hold.SurfBary, hold.SurfSign, out var newAt, out var newOut)) {
            hold.SpotLag += landedAt - newAt;
            hold.FacingFrom = SafeNormal(Vector3.Lerp(landedOut, newOut, hold.FacingBlend), newOut);
            hold.FacingBlend = 0;
        }
        reached = found;
        return true;
    }

    /// <summary>
    /// No spot on the surface to land on (not clicked on it; the clicked point has no surface vertex): the surface nearest
    /// <paramref name="spot"/>, of the triangles whose corners <paramref name="takes"/> - and of those about as near
    /// (SurfaceLayers), the nearest facing <paramref name="shoulder"/> (a garment's outside, not its lining; the near side of
    /// a thin part; a sheet faces either way). Only the patches whose ball comes near the spot are worked out (a triangle
    /// costs about 50 ns: all of them would be milliseconds).
    /// </summary>
    private unsafe bool SurfaceClosest(SurfaceLanding scratch, Body body, hkaPose* pose, SkinCloud cloud, Vector3 spot, Vector3 shoulder, Func<int, bool> takes,
        out int tri, out Vector3 bary) {
        tri = -1;
        bary = default;
        var mesh = scratch.Mesh;
        scratch.Begin();
        var round = scratch.Round;
        for(var p = 0; p <= mesh.Patches.Length; p++) {
            int[] verts, tris;
            if(p == mesh.Patches.Length) { verts = mesh.LooseVerts; tris = mesh.LooseTris; }   // (the ones in no patch: always)
            else {
                var (bone, _, radius) = mesh.Patches[p];
                var middle = scratch.PatchAt[p];
                if(!float.IsFinite(middle.X) || bone >= cloud.BoneNames.Count || !SkinBoneNow(body, pose, cloud, bone, out var m)) continue;
                var grow = MathF.Max(new Vector3(m.M11, m.M12, m.M13).Length(), MathF.Max(new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length()));
                if(Vector3.Distance(Vector3.Transform(middle, m), spot) > radius * grow + SurfaceLandNear) continue;
                (verts, tris) = (mesh.PatchVerts[p], mesh.PatchTris[p]);
            }
            foreach(var v in verts) {
                if(scratch.VertexRound[v] == round) continue;
                scratch.VertexRound[v] = round;
                // (a vertex not found: NaN, so no triangle of it is ever the nearest)
                scratch.Now[v] = SurfaceVertexNow(body, pose, cloud, mesh, v, out var at, out _) ? at : new Vector3(float.NaN);
            }
            scratch.AddTris(tris);
        }
        var near = new ReadOnlySpan<int>(scratch.Tris, 0, scratch.TriCount);
        var now = scratch.Now;
        var corners = mesh.Tri;
        bool Taken(int t) => takes(corners[t * 3]) && takes(corners[t * 3 + 1]) && takes(corners[t * 3 + 2]);
        if(!mesh.Closest(spot, near, now, Taken, out tri, out bary, out var nearest)) return false;
        bool Facing(int t) {
            if(!Taken(t)) return false;
            var piece = mesh.PieceOf(t);
            if(piece >= 0 && piece < mesh.Sheet.Length && mesh.Sheet[piece]) return true;
            Vector3 a = now[corners[t * 3]], b = now[corners[t * 3 + 1]], c = now[corners[t * 3 + 2]];
            return Vector3.Dot(Vector3.Cross(b - a, c - a), shoulder - (a + b + c) / 3) > 0;
        }
        if(mesh.Closest(spot, near, now, Facing, out var facingTri, out var facingBary, out var facingDistance) && facingDistance <= nearest + SurfaceLayers)
            (tri, bary) = (facingTri, facingBary);
        return true;
    }

    /// <summary>The counterpart of AnchorNow for a hand landed on the surface (AnchorSurface): the spot it landed on and its
    /// facing as drawn now (target's model space); and the surface round it into contactAt / contactNormal (the hand's model
    /// space, through <paramref name="toMine"/>), so the palm and fingers find it as they find the points. False when the
    /// surface it landed on isn't the skin's any more (dropped, built again: it lands again).</summary>
    private unsafe bool SurfaceAnchorNow(HandHold hold, Func<Vector3, Vector3> toMine, Func<Vector3, Vector3> turnToMine, out Vector3 spot, out Vector3 facing) {
        using var timing = Time("hands: skin under hand");
        spot = facing = default;
        var cloud = hold.SurfCloud;
        var mesh = hold.SurfMesh;
        var near = hold.NewArm == true && hold.SurfClose is { Length: > 30 } close ? close : hold.SurfNear;   // (the new arm finds the skin under the fingers itself)
        if(cloud == null || mesh == null || near == null || mesh != cloud.Surface) return false;
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        if(!SurfaceSpotNow(body, pose, cloud, mesh, hold.SurfTri, hold.SurfBary, hold.SurfSign, out spot, out facing)) return false;
        // (for the game checks: where it is, and where the spot clicked is)
        hold.SurfSpotNow = spot;
        hold.SurfFacingNow = facing;
        var hit = hold.ClickedHit;
        hold.SurfHitNow = hit.Mesh == mesh && SurfaceSpotNow(body, pose, cloud, mesh, hit.Tri, hit.Bary, 1, out var hitAt, out _) ? hitAt : new Vector3(float.NaN);
        contactAt.Clear();
        contactNormal.Clear();
        var sign = hold.SurfSign;   // (the flood is all of one piece: one way for all of it)
        foreach(var v in near) {
            if(!SurfaceVertexNow(body, pose, cloud, mesh, v, out var at, out var normal) || normal == Vector3.Zero) continue;
            contactAt.Add(toMine(at));
            contactNormal.Add(SafeNormal(turnToMine(normal * sign), Vector3.UnitZ));
        }
        contactVersion++;   // (the grid for finding the nearest of them is made again when next asked)
        return contactAt.Count >= 8;
    }

    /// <summary>Where a hold asked to go to skin point <paramref name="vertex"/> would land on <paramref name="mesh"/> (the
    /// skin's surface now), as AnchorSurface lands it, drawn now, and which way a hand there faces (target's model space):
    /// the pick's hit if it stands for the point, else the point's own surface vertex - a closed piece its outside, a sheet
    /// the side clicked, else the side <paramref name="shoulder"/> is on. False if neither (AnchorSurface would look for the
    /// surface nearest it).</summary>
    private unsafe bool SurfaceLandingNow(nint actor, SkinCloud cloud, SurfaceMesh mesh, SurfaceHit hit, int vertex, Vector3 shoulder, out Vector3 at, out Vector3 facing) {
        at = facing = default;
        int tri;
        Vector3 bary;
        var side = 0;
        if(HitFor(hit, mesh, vertex)) (tri, bary, side) = (hit.Tri, hit.Bary, hit.Side);
        else if(vertex < 0 || vertex >= cloud.Vertices.Count || !CornerOf(mesh, cloud.Vertices[vertex].Surf, out tri, out bary)) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !SurfaceSpotNow(BodyFor(actor), pose, cloud, mesh, tri, bary, 1, out at, out facing)) return false;
        facing *= mesh.LandingSign(tri, side, facing, shoulder - at);
        return true;
    }

    /// <summary>
    /// Dev only (for the game checks; goes in S9): how a hand's last landing on the skin went - <paramref name="path"/>
    /// "surface (how its spot was found)" or "points" (empty: none yet) - and, on the surface, the spot it landed on and its
    /// facing now, the spot clicked now (world; NaN: not known, or no spot clicked on the surface), the skin round it
    /// walked along the surface before and after thinning, and whether the piece it's on is a sheet.
    /// </summary>
    internal bool DebugHandAnchor(int side, out string path, out Vector3 spot, out Vector3 facing, out Vector3 clicked, out int flooded, out int kept, out bool sheet) {
        path = string.Empty;
        spot = facing = clicked = new Vector3(float.NaN);
        flooded = kept = 0;
        sheet = false;
        if(side is not (0 or 1) || hands[side] is not { } hold) return false;
        path = hold.LandedHow;
        if(hold.SurfMesh == null || !Root(hold.Actor, out var at, out var turn, out var scale)) return path.Length > 0;
        flooded = hold.SurfFlooded;
        kept = hold.SurfNear?.Length ?? 0;
        sheet = hold.SurfSheet;
        Vector3 World(Vector3 model) => at + Vector3.Transform(model * scale, turn);
        spot = World(hold.SurfSpotNow);
        facing = SafeNormal(Vector3.Transform(hold.SurfFacingNow, turn), new Vector3(float.NaN));
        if(float.IsFinite(hold.SurfHitNow.X)) clicked = World(hold.SurfHitNow);
        return true;
    }

    private bool reachReadout;   // (DebugReach has been read: the frame's judging of the anchor gets its Past worked out too - one more reach test a frame)

    /// <summary>
    /// Dev only (for the game checks; goes in S9): a hand's reach as last judged. <paramref name="move"/>: what the check of
    /// its last surface landing decided, and on which frame after the landing / the move ("frame 16"; ", not settled": it
    /// waited ReachWaitMost for a settled aim) - SurfaceReachGate: "reaches (0.42), frame 16", "not too near (score 1.30,
    /// short 0.4 cm), ...", "too far too near (short 7.1 cm), ..."; SurfaceReachPick: "moved 3.1 cm: 2.10 -> 0.35, 4 tests,
    /// judged frame 16, moved frame 17", "none of 8 reaches (best 0.92), frame 16", "none round it to try, ...", "couldn't
    /// land there, ...", "couldn't look round it, ..."; "not checked (couldn't be judged in 0.75 s), ...", "not looked round
    /// (couldn't be judged), ..."; checked again after a move, added on after "; ": "stays (0.61) after the move, frame 1",
    /// "moved again 2.1 cm: 0.92 -> 0.30 (2nd), ..." or any of those; empty: none yet. The frame's own judging of the spot
    /// it's anchored on: <paramref name="score"/>, <paramref name="shortBy"/> (m, model space: how much nearer the shoulder
    /// than the arm folds), <paramref name="past"/> (the shoulder, wrist and body part alone: NaN until read once - from
    /// then on worked out every frame), the wrist it judged (<paramref name="wrist"/>, world; NaN: none yet), the hand's turn
    /// it judged (<paramref name="fingers"/>, <paramref name="face"/>: world), <paramref name="armNear"/> (m, model space: as
    /// near the shoulder as the arm folds) and <paramref name="undoBy"/> (m, world: how far the palm's later changes - the
    /// other hand under it, Customize+'s undo - moved the palm it judged). The slide judge's last:
    /// <paramref name="slideThere"/> (NaN: none yet) and whether it let the slide through.
    /// </summary>
    internal bool DebugReach(int side, out string move, out float score, out float shortBy, out float past, out float slideThere, out bool slideTaken,
        out Vector3 wrist, out Vector3 fingers, out Vector3 face, out float armNear, out float undoBy) {
        reachReadout = true;
        move = string.Empty;
        score = shortBy = armNear = undoBy = 0;
        past = slideThere = float.NaN;
        slideTaken = false;
        wrist = new Vector3(float.NaN);
        fingers = face = Vector3.Zero;
        if(side is not (0 or 1) || hands[side] is not { } hold) return false;
        move = hold.ReachMoveNote;
        (score, shortBy, past) = (hold.JudgedScore, hold.JudgedShort, hold.JudgedPast);
        (slideThere, slideTaken) = (hold.SlideThere, hold.SlideTaken);
        (wrist, fingers, face, armNear, undoBy) = (hold.JudgedWrist, hold.JudgedFingers, hold.JudgedFace, hold.JudgedNear, hold.JudgedUndo);
        return true;
    }

    /// <summary>Dev only: DebugReach as it was (the earlier test scripts).</summary>
    internal bool DebugReach(int side, out string move, out float score, out float shortBy, out float past, out float slideThere, out bool slideTaken) =>
        DebugReach(side, out move, out score, out shortBy, out past, out slideThere, out slideTaken, out _, out _, out _, out _, out _);

    // ---------------------------------------------------------------- seating the hand (D8's second half)

    private const float SeatEase = 12f;     // (a second: how fast the lift follows what the skin asks for - never flickers)
    private const float SeatMost = 0.04f;   // (m, in the world: lifted no further than this)
    private const float SeatTiltFrom = 0.005f;  // (m, in the world: only a hand that would sink is tilted - in full with a sample this far inside as posed)
    private const float SeatTiltMost = 15f;  // (degrees: tilted onto the skin no further than this - the lift takes the rest)
    private const float SeatReach = 0.03f;  // (m, in the world: how far round a sample the skin's looked for - none that near: out of it)
    private static readonly string[] SeatBones = { "j_hito_a", "j_naka_a", "j_kusu_a", "j_ko_a" };
    // (each skeleton's hands, left and right: the five samples against the palm's middle, in the hand's own frame - along the
    // fingers, along the palm's facing, across - from the skeleton's reference pose, with its bone count then (another count:
    // another skeleton at that spot - read again) and FlipPalm as they're turned for; null: the bones weren't there, at TriedAt)
    private readonly Dictionary<(nint Skeleton, int Side), (Vector3[]? Offsets, int Bones, bool Flipped, long TriedAt)> seatOffsets = new();
    private const long SeatRetry = 1000;   // (ms: bones that weren't readable looked for again this often, not every frame)
    private bool seatReadout;   // (DebugSeat has been read: the samples' height as posed worked out too - five more lookups a frame)

    /// <summary>The heel of the hand and the four finger bases against the palm's middle (PalmCentre: 0.6 of the way from the
    /// wrist to the middle finger's base), in the hand's frame as PalmNormal reads it (x the way the fingers point, y the way
    /// the palm faces, z across), from the skeleton's reference pose - cached per skeleton and side. Null: not readable (tried
    /// again a second on).</summary>
    private unsafe Vector3[]? SeatOffsets(Body body, hkaPose* pose, int side) {
        if(pose == null || pose->Skeleton == null) return null;
        var key = ((nint)pose->Skeleton, side);
        var count = pose->Skeleton->ReferencePose.Length;
        var now = Environment.TickCount64;
        if(seatOffsets.TryGetValue(key, out var known) && known.Bones == count) {
            if(known.Offsets is not { } cached) { if(now - known.TriedAt < SeatRetry) return null; }
            else {
                // (FlipPalm turns the palm's facing round - and with it across: those two the other way, at once)
                if(known.Flipped != config.FlipPalm) {
                    for(var k = 0; k < cached.Length; k++) cached[k] = new Vector3(cached[k].X, -cached[k].Y, -cached[k].Z);
                    seatOffsets[key] = (cached, count, config.FlipPalm, known.TriedAt);
                }
                return cached;
            }
        }
        Vector3[]? offsets = null;
        var s = SideName[side];
        bool RestAt(string name, out Vector3 at) {
            var index = BoneIndex(body, pose, name);
            at = index >= 0 && index < count ? RestTransform(pose, index).At : default;
            return index >= 0 && index < count;
        }
        if(RestAt($"j_te_{s}", out var wrist) && RestAt($"j_hito_a_{s}", out var index) && RestAt($"j_naka_a_{s}", out var middle) &&
           RestAt($"j_kusu_a_{s}", out var ring) && RestAt($"j_ko_a_{s}", out var little)) {
            var along = middle - wrist;
            var normal = Vector3.Cross(along, index - little) * (side == 0 ? 1 : -1) * (config.FlipPalm ? -1 : 1);
            if(along.LengthSquared() > 1e-10f && normal.LengthSquared() > 1e-10f) {
                along = Vector3.Normalize(along);
                normal = Vector3.Normalize(normal);
                var across = Vector3.Cross(normal, along);
                var centre = Vector3.Lerp(wrist, middle, 0.6f);
                // (the heel: near the wrist, on the palm's line)
                var heel = Vector3.Lerp(wrist, middle, 0.15f);
                offsets = new Vector3[5];
                var k = 0;
                foreach(var p in new[] { heel, index, middle, ring, little }) {
                    var off = p - centre;
                    offsets[k++] = new Vector3(Vector3.Dot(off, along), Vector3.Dot(off, normal), Vector3.Dot(off, across));
                }
            }
        }
        seatOffsets[key] = (offsets, count, config.FlipPalm, now);
        return offsets;
    }

    /// <summary>
    /// Seats a hand resting on the surface on the skin round it (contactAt / contactNormal, filled by SurfaceAnchorNow this
    /// frame): its palm's skin at the five samples (SeatOffsets, posed round <paramref name="palm"/> - the palm's middle on
    /// its bones - turned by <paramref name="face"/> and <paramref name="fingers"/>, as big as the hand's drawn
    /// (<paramref name="grow"/>), <paramref name="palmDepth"/> off the bones toward the skin) tilted onto the skin, then
    /// lifted along <paramref name="way"/> (its outward, not tilted) till none is inside it (HandSeat.Seat: SeatTiltMost,
    /// SeatMost at most), into hold.SeatSlope and hold.SeatLift, eased (SeatEase). Worked out from the palm as posed before
    /// it's seated: no feedback.
    /// <paramref name="unit"/>: the world's metre in the hand's model space, <paramref name="scale"/> back.
    /// </summary>
    private unsafe void SeatHand(HandHold hold, Body body, hkaPose* pose, int side, Vector3 palm, Vector3 face, Vector3 fingers, Vector3 way,
        float grow, float palmDepth, float unit, float scale, float dt) {
        using var timing = Time("hands: seat");
        var offsets = SeatOffsets(body, pose, side);
        if(offsets == null || contactAt.Count < 8) return;
        var at = CollectionsMarshal.AsSpan(contactAt);
        var facing = CollectionsMarshal.AsSpan(contactNormal);
        var want = HandSeat.Seat(at, facing, palm, face, fingers, offsets, grow, palmDepth, way, SeatReach * unit, SeatTiltMost * MathF.PI / 180, SeatMost * unit, out var slope, SeatTiltFrom * unit);
        var step = 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * SeatEase);
        hold.SeatLift += (want - hold.SeatLift) * step;
        hold.SeatSlope += (slope - hold.SeatSlope) * step;
        if(!seatReadout) return;
        // (for the readout: the samples as posed - tilted and lifted as far as they are now)
        HandSeat.Turned(face, fingers, hold.SeatSlope, out var faceNow, out var fingersNow);
        HandSeat.Frame(faceNow, fingersNow, out var along, out var faceTurned, out var across);
        var depths = hold.SeatDepths ??= new float[5];
        for(var k = 0; k < 5; k++)
            depths[k] = HandSeat.HeightAbove(at, facing, HandSeat.Place(palm, along, faceTurned, across, offsets[k], grow, palmDepth) + way * hold.SeatLift, SeatReach * unit) * scale * 100;
    }

    /// <summary>Dev only (for the game checks; goes in S9): a hand seated on the surface - its five samples' height out of the
    /// skin as posed (<paramref name="depths"/>, cm in the world, below 0 inside; the heel of the hand, then the index, middle,
    /// ring and little fingers' bases; NaN: no skin near; null: not seated, or not read yet - from the first read on worked
    /// out every frame) and how far it's lifted (<paramref name="lift"/>, cm in the world, eased).</summary>
    internal bool DebugSeat(int side, out float[]? depths, out float lift) => DebugSeat(side, out depths, out lift, out _, out _);

    /// <summary>DebugSeat, and how far the hand's tilted onto the skin (eased): <paramref name="pitch"/> (degrees, + the
    /// fingers' end toward the skin) and <paramref name="roll"/> (degrees, + the side the palm's facing x the fingers' way
    /// points to toward the skin; HandSeat.Frame's axes).</summary>
    internal bool DebugSeat(int side, out float[]? depths, out float lift, out float pitch, out float roll) {
        seatReadout = true;
        depths = null;
        lift = pitch = roll = 0;
        if(side is not (0 or 1) || hands[side] is not { } hold || !Root(SelfActor()?.Address ?? 0, out _, out _, out var scale)) return false;
        depths = hold.SeatDepths is { } d ? (float[])d.Clone() : null;
        lift = hold.SeatLift * scale.Y * 100;
        pitch = MathF.Asin(Math.Clamp(hold.SeatSlope.X, -1, 1)) * 180 / MathF.PI;
        roll = MathF.Asin(Math.Clamp(hold.SeatSlope.Y, -1, 1)) * 180 / MathF.PI;
        return true;
    }
}
