using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;

namespace GrabbySlappy;

// The skin as a surface (SkinSurface.cs), for the few characters that need it: built when asked for (the bodies near
// the mouse, a hold's target, your own), from their labelled meshes in the background, and dropped again
// when nothing has asked for it for a while: a character's models hold many more vertices than its kept skin points,
// and a busy zone has many skins read - so it's decimated (6 mm, the hair 12 mm), and only built for those (one at a
// time, at most SurfacesKept of others' at once).
internal static unsafe partial class SkinLibrary {
    private const float SurfaceCell = 0.006f;            // (m: the decimation's cube)
    private const float SurfaceHairCell = 0.012f;        // (m: the hair's - a sheet of many cards, most of a character's vertices)
    private const int SurfacesKept = 6;                  // (others' surfaces at once, besides yours: past that, the one asked for longest ago is dropped)
    private const long SurfaceRetry = 30_000;            // (ms: after a failed build, not tried again for this long)
    private const long SurfaceIdle = 120_000;            // (ms: not asked for this long - dropped, but never yours)
    private const float SurfacePointNear = 0.025f;       // (m: a surface vertex stands for the nearest kept point of its kind this near, at rest)
    private const float SurfaceOfPointNear = 0.01f;      // (m: a kept point's surface vertex: the nearest of its kind this near, at rest)

    private static long surfaceDropAt;
    private static readonly List<SurfaceJob> surfaceJobs = new();

    /// <summary>
    /// Asks for a character's surface (main thread): built in the background if it isn't there, isn't being built and
    /// didn't fail just now - and only with the setting on and the skin read. One is built at a time: while another is,
    /// this one waits for a later call (the callers ask every frame) - but yours and a hold's target never wait (they're
    /// few). Every call keeps it from being dropped; once a second, the others not asked for in two minutes are dropped,
    /// and the ones asked for longest ago past SurfacesKept (never yours).
    /// </summary>
    internal static void RequestSurface(nint actor) {
        if(surfacesOn()) looks.Ask(actor, WornLooks.Need.Skin | WornLooks.Need.Surface);
    }

    private static void StartSurface(nint actor) {
        if(!surfacesOn() || actor == 0 || Skin(actor) is not { } cloud) return;
        var now = Environment.TickCount64;
        cloud.SurfaceUsedAt = now;
        if(cloud.Surface != null || cloud.SurfaceBuilding || now - cloud.SurfaceFailedAt < SurfaceRetry) return;
        // (sweeping the mouse over a crowd: not a build for everyone at once)
        if(surfaceJobs.Count > 0 && actor != YourBody() && !heldBy(actor)) return;
        if(cloud.Input is not { } input || cloud.Draw is not { } look || !looks.Current(actor, look)) return;
        var obj = ObjectAt(actor);
        if(obj == null) return;
        var draw = new SkinDraw(actor, cloud.Number, obj->ObjectIndex, (nint)obj->DrawObject, look);
        if(!draw.Current()) return;
        var job = new SurfaceJob(draw, cloud, input);
        job.Start();
        surfaceJobs.Add(job);
        cloud.SurfaceBuilding = true;
    }

    private static void PublishSurfaces() {
        for(var i = surfaceJobs.Count - 1; i >= 0; i--)
            if(surfaceJobs[i].Publish()) surfaceJobs.RemoveAt(i);
    }

    // A cached cloud can come back at another address while this runs. Only the frame can publish the result.
    private sealed class SurfaceJob(SkinDraw draw, SkinCloud cloud, Ape.OutfitInput input) {
        private Task work = null!;
        private ModPaths.Step step;
        private bool unchanged;
        private SkinCloud.BuiltSurface? built;
        private string note = string.Empty;

        internal void Start() => work = Background.Run("skin's surface", _ => {
            var files = FilesOf(input);
            if(files.Revision != draw.Look.Version.Files) return;
            (built, note) = BuildSurface(cloud);
            unchanged = files.Still();
        });

        internal void CheckCollection() {
            if(step != ModPaths.Step.Later || !work.IsCompleted) return;
            if(Skin(draw.Actor) != cloud || draw.Collection() is not { } source) { step = ModPaths.Step.Gone; return; }
            if(source != cloud.Collection) { draw.Look.Invalidate(); step = ModPaths.Step.Gone; }
            else step = ModPaths.Step.Ready;
        }

        internal bool Publish() {
            if(step != ModPaths.Step.Gone && (Background.Stopping.IsCancellationRequested || Skin(draw.Actor) != cloud || !draw.Current()))
                step = ModPaths.Step.Gone;
            if(step == ModPaths.Step.Later || !work.IsCompleted) return false;
            cloud.SurfaceBuilding = false;
            if(step == ModPaths.Step.Gone) return true;
            if(work.IsCompletedSuccessfully && !unchanged) { draw.Look.Invalidate(); return true; }
            if(!work.IsCompletedSuccessfully || built == null) {
                cloud.SurfaceFailedAt = Environment.TickCount64;
                cloud.SurfaceNote = note;
                return true;
            }
            cloud.SurfaceNote = note;
            cloud.Built = built;
            return true;
        }
    }

    /// <summary>Drops the surfaces nothing has asked for in SurfaceIdle, and the ones past SurfacesKept (at most once a
    /// second; never yours). Whatever holds on to one compares it with cloud.Surface before use, so a dropped one just
    /// means landing again.</summary>
    internal static void DropIdleSurfaces(long now) {
        if(now - surfaceDropAt < 1000) return;
        surfaceDropAt = now;
        if(skins.Count == 0) return;
        var self = YourBody();
        foreach(var (who, other) in skins.All) {
            if(who == self || other.Surface == null || now - other.SurfaceUsedAt < SurfaceIdle) continue;
            DropSurface(other, "surface: dropped (not asked for in two minutes)");
        }
        TrimSurfaces(now, self);
    }

    /// <summary>While more than SurfacesKept others have a surface: the one asked for longest ago is dropped - never yours
    /// (<paramref name="self"/>), never one asked for within the last second.</summary>
    internal static void TrimSurfaces(long now, nint self) {
        while(true) {
            var others = 0;
            SkinCloud? oldest = null;
            foreach(var (who, other) in skins.All) {
                if(who == self || other.Surface == null) continue;
                others++;
                if(now - other.SurfaceUsedAt < 1000) continue;
                if(oldest == null || other.SurfaceUsedAt < oldest.SurfaceUsedAt) oldest = other;
            }
            if(others <= SurfacesKept || oldest == null) return;
            DropSurface(oldest, $"surface: dropped (more than {SurfacesKept} others had one; not asked for since longest)");
        }
    }

    /// <summary>Let go of a surface together with the pick's and landing's arrays over it.</summary>
    internal static void DropSurface(SkinCloud cloud, string note) {
        cloud.Built = null;
        cloud.SurfaceNote = note;
    }

    /// <summary>The nearest kept point of a kind and touch zone within SurfacePointNear of a spot at rest, -1 none (never
    /// one of another zone: a hair card's vertex doesn't stand for the forehead under it).</summary>
    internal static int KeptNear(SkinCloud cloud, Vector3 rest, ZoneKind kind, TouchArea area) {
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

    // Corners index the drawn view. An incomplete triangle at a part's end can't borrow the next part's corners.
    private static void AddFaces(SurfaceSource source, SkinCloud.LabelledMesh skin, int[] index) {
        void Add(ReadOnlySpan<int> corners) {
            for(var t = 0; t + 2 < corners.Length; t += 3) {
                int a = corners[t], b = corners[t + 1], c = corners[t + 2];
                if((uint)a >= (uint)index.Length || (uint)b >= (uint)index.Length || (uint)c >= (uint)index.Length) continue;
                if(index[a] < 0 || index[b] < 0 || index[c] < 0) continue;
                source.AddTri(index[a], index[b], index[c]);
            }
        }

        var drawn = skin.Mesh.Drawn.Corners.Span;
        var parts = skin.Mesh.Source.Parts.Span;
        if(parts.IsEmpty) { Add(drawn); return; }
        foreach(var part in parts) {
            if((part.Attributes & ~skin.Attributes) != 0) continue;
            Add(drawn[..part.Count]);
            drawn = drawn[part.Count..];
        }
    }

    /// <summary>Decimate the labelled meshes and map the kept points both ways. A dropped surface
    /// leaves the classification and the outfit in the cloud for the next build.</summary>
    private static (SkinCloud.BuiltSurface? Built, string Note) BuildSurface(SkinCloud cloud) {
        var clock = Stopwatch.StartNew();
        try {
            var source = new SurfaceSource();
            var normals = new List<Vector3>();
            var bones = new ushort[SurfaceSource.Slots];
            var shares = new float[SurfaceSource.Slots];
            var weights = new byte[SurfaceSource.Slots];
            var armSide = new byte[cloud.BoneNames.Count];
            for(var b = 0; b < armSide.Length; b++) armSide[b] = ArmOrHandSide(cloud.BoneNames[b]) is var limb and >= 0 ? (byte)limb : (byte)255;
            var hairModels = new HashSet<int>();
            var unposed = 0;
            foreach(var skin in cloud.Meshes) {
                if(skin.HiddenBody) continue;
                var bound = skin.Mesh;
                var index = new int[skin.Labels.Length];
                Array.Fill(index, -1);
                for(var i = 0; i < index.Length; i++) {
                    var label = skin.Labels[i];
                    if(label.Kind == SkinCloud.Label.Excluded) continue;
                    if(skin.Hair) hairModels.Add(skin.Model);
                    var v = bound.Vertices.Span[i];
                    var influences = bound.Influences.Span.Slice(v.FirstInfluence, v.Count);
                    var first = bound.Drawn.OriginalVertices.Span[i] * bound.Source.Slots;
                    // Every point candidate numbered all its bones. A surface-only finger missing even one
                    // would stand straight out from the hand instead of bending, so leave it out whole.
                    int slots = 0, main = 0;
                    var total = 0f;
                    foreach(var influence in influences) {
                        var slot = cloud.PointBones[influence.Bone];
                        if(slot < 0) break;
                        bones[slots] = (ushort)slot;
                        shares[slots] = bound.Source.Weights.Span[first + influence.Slot] / 255f;
                        total += shares[slots];
                        if(shares[slots] > shares[main]) main = slots;
                        slots++;
                    }
                    if(slots != influences.Length || slots == 0) { unposed++; continue; }
                    // Keep the point reader's float rounding before the surface packs the shares into bytes.
                    var sum = 0f;
                    for(var k = 0; k < slots; k++) { shares[k] /= total; sum += shares[k]; }
                    for(var k = 0; k < slots; k++) weights[k] = (byte)Math.Clamp(MathF.Round(shares[k] / sum * 255), 0, 255);
                    index[i] = source.AddVertex(v.Rest, bones.AsSpan(0, slots), weights.AsSpan(0, slots), label.Kind,
                        (byte)label.Area, armSide[bones[main]], skin.OwnSkin, skin.Model, -1);
                    normals.Add(v.Normal);
                }
                AddFaces(source, skin, index);
            }
            var small = source.Decimate(SurfaceCell, out var taken, model => hairModels.Contains(model) ? SurfaceHairCell : SurfaceCell);
            for(var i = 0; i < small.Rest.Count; i++)
                small.Point[i] = small.Kind[i] == SurfaceSource.NoKind ? -1 : KeptNear(cloud, small.Rest[i], (ZoneKind)small.Kind[i], (TouchArea)small.Area[i]);
            (Vector3 At, Quaternion Turn)? RestOf(int bone) =>
                bone < cloud.BoneNames.Count && cloud.Rest.TryGetValue(cloud.BoneNames[bone], out var rest) ? (rest.At, rest.Turn) : null;
            var mesh = SurfaceMesh.Build(small, RestOf);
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
                var file = normals[taken[i]];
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
                          $"{pieces} pieces ({turned} turned over, {sheets} sheets), " +
                          $"{bytes / 1048576.0:0.00} MB ({bytes} bytes, {bytes / Math.Max(mesh.Rest.Length, 1)} a vertex), built in {clock.Elapsed.TotalMilliseconds:0} ms";
            var lines = new List<string> { summary };
            foreach(var p in shown)
                lines.Add($"  piece {p}: {size[p]} vertices{(Own(p) ? ", own skin" : string.Empty)}, {(mesh.Sign[p] < 0 ? "turned over" : "as wound")}" +
                          $"{(mesh.Sheet[p] ? ", a sheet" : string.Empty)}, {Agreement(p):0.0}% agree with the file's normals, {models[p].Count} meshes");
            Log.Information($"[skin] {summary}");
            return (new SkinCloud.BuiltSurface(mesh, surf, new(mesh, cloud.BoneNames), new(mesh, cloud)), string.Join("\n", lines));
        } catch(Exception ex) {
            Log.Warning(ex, "[skin] building the surface failed - the skin's points are kept as they are");
            return (null, $"surface: failed ({ex.GetType().Name}: {ex.Message})");
        }
    }

    /// <summary>Your own skin's surface note (the dev window), empty while the skin isn't read.</summary>
    internal static string YourSurfaceNote() {
        if(Skin(YourBody()) is not { } cloud) return string.Empty;
        if(cloud.SurfaceNote.Length > 0) return cloud.SurfaceNote;
        return cloud.SurfaceBuilding ? "surface: being built" : "surface: not built yet (built when a hand or the mouse needs it)";
    }
}
