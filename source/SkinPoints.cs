using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The skin's points (SkinLibrary) as they are now: moved with their bones, drawn as dots to see whether they sit on the
// real skin, kept out of by the hands and picked by the mouse.
public sealed partial class Plugin {

    internal bool ShowSkin;
    internal string SkinNote = string.Empty;



    /// <summary>A bone's current transform (model space), as posed now (springs included).</summary>
    private unsafe bool CurrentTransform(nint actor, Body body, string name, out Vector3 at, out Quaternion turn, out Vector3 scale) {
        at = default; turn = Quaternion.Identity; scale = Vector3.One;
        var pose = Pose(actor, out _);
        if(pose == null) return false;
        var index = BoneIndex(body, pose, name);
        // (not in the body's skeleton: the ears' / tail's, in the others)
        if(index < 0 && (!CachedAnyBone(actor, name, out pose, out index) || pose == null)) return false;
        // (just read - not "synced": asking the game to sync the skeleton here, from the UI, can change what the
        // bone update and Customize+ see next)
        if(!PeekModel(pose, index, out var t)) return false;
        at = ToVector(t.Translation);
        turn = new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
        scale = ToVector(t.Scale);
        return float.IsFinite(at.X) && float.IsFinite(turn.W);
    }

    /// <summary>Where a character's skin points are now (model space): each moved by all its bones, by their weights -
    /// the way the game skins the mesh.</summary>
    private bool SkinNow(nint actor, SkinCloud cloud, List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> output, ZoneKind? only = null, ZoneKind? also = null,
        List<SkinVertex>? which = null, Func<SkinVertex, bool>? keep = null) {
        output.Clear();
        which?.Clear();
        var body = BodyFor(actor);
        var count = cloud.BoneNames.Count;
        var ok = new bool[count];
        var curAt = new Vector3[count];
        var curTurn = new Quaternion[count];
        var grow = new Vector3[count];
        var restAt = new Vector3[count];
        var restUndo = new Quaternion[count];
        var spin = new Quaternion[count];
        for(var b = 0; b < count; b++) {
            var name = cloud.BoneNames[b];
            if(!cloud.Rest.TryGetValue(name, out var rest) || !CurrentTransform(actor, body, name, out var at, out var turn, out var scale)) continue;
            ok[b] = true;
            curAt[b] = at; curTurn[b] = turn;
            grow[b] = new Vector3(scale.X / MathF.Max(rest.Scale.X, 1e-4f), scale.Y / MathF.Max(rest.Scale.Y, 1e-4f), scale.Z / MathF.Max(rest.Scale.Z, 1e-4f));
            restAt[b] = rest.At; restUndo[b] = Quaternion.Inverse(rest.Turn);
            spin[b] = Quaternion.Normalize(turn * restUndo[b]);
        }
        foreach(var v in cloud.Vertices) {
            if(only != null && v.Kind != only && v.Kind != also) continue;
            if(keep != null && !keep(v)) continue;
            var sum = Vector3.Zero;
            var facing = Vector3.Zero;
            var total = 0f;
            for(var k = 0; k < v.Bones.Length; k++) {
                var b = v.Bones[k];
                if(!ok[b]) continue;
                // rest pose -> that bone's own space -> where the bone is now
                var local = Vector3.Transform(v.Rest - restAt[b], restUndo[b]);
                sum += (curAt[b] + Vector3.Transform(local * grow[b], curTurn[b])) * v.Weights[k];
                facing += Vector3.Transform(v.RestNormal, spin[b]) * v.Weights[k];
                total += v.Weights[k];
            }
            if(total <= 0.01f) continue;
            output.Add((sum / total, facing.LengthSquared() > 1e-8f ? Vector3.Normalize(facing) : Vector3.Zero, v.Kind));
            which?.Add(v);
        }
        return output.Count > 0;
    }

    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> skinScratch = new();

    /// <summary>Test view: the skin points round where your hands hold and where the mouse points, as dots over the game
    /// (only there - all of them, every frame, was a big slowdown).</summary>
    private unsafe void DrawSkin() {
        if(!ShowSkin) return;
        var self = SelfActor();
        if(self == null) return;
        var draw = ImGui.GetForegroundDrawList();
        uint butt = ImGui.GetColorU32(new Vector4(1f, 0.45f, 0.75f, 0.9f)), breasts = ImGui.GetColorU32(new Vector4(0.4f, 0.9f, 1f, 0.9f));
        uint penis = ImGui.GetColorU32(new Vector4(1f, 0.85f, 0.3f, 0.9f)), thighs = ImGui.GetColorU32(new Vector4(0.5f, 1f, 0.5f, 0.6f));
        uint torso = ImGui.GetColorU32(new Vector4(0.8f, 0.8f, 0.8f, 0.35f));
        uint loose = ImGui.GetColorU32(new Vector4(1f, 0.6f, 0.2f, 0.9f));   // ears, tail
        // your hands that hold something (white): where the bone update left their skin (already worked out there)
        var white = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.85f));
        for(var side = 0; side < 2; side++)
            if(handDebug[side] is { Valid: true, DrawnHand: { } drawnHand })
                foreach(var world in drawnHand) if(GameGui.WorldToScreen(world, out var held)) draw.AddCircleFilled(held, 1.4f, white);
        // where to show the skin: round each hand's spot, and round the spot under the mouse - that part's skin
        var focus = new List<(nint Actor, ZoneKind Kind, Vector3 World)>();
        foreach(var hold in hands)
            if(hold is { Releasing: false } && ZoneDef.All[hold.Zone].Kind != ZoneKind.Hand) focus.Add((hold.Actor, ZoneDef.All[hold.Zone].Kind, hold.SurfaceWorld));
        if(lastPick is { } pick && (DateTime.UtcNow - lastPickAt).TotalSeconds < 0.3 && skins.TryGetValue(pick.Actor, out var pickCloud) && pickCloud.Done &&
            pick.Vertex >= 0 && pick.Vertex < pickCloud.Vertices.Count) {
            var pickPose = Pose(pick.Actor, out _);
            if(pickPose != null && Root(pick.Actor, out var pickRoot, out var pickTurn, out var pickScale) &&
                SkinPointNow(BodyFor(pick.Actor), pickPose, pickCloud, pickCloud.Vertices[pick.Vertex], out var pickAt, out _))
                focus.Add((pick.Actor, pick.Kind, pickRoot + Vector3.Transform(pickAt * pickScale, pickTurn)));
        }
        var actors = new List<nint> { self.Address };
        foreach(var f in focus) if(!actors.Contains(f.Actor)) actors.Add(f.Actor);
        foreach(var actor in actors) {
            RequestSkin(actor);
            if(!skins.TryGetValue(actor, out var cloud)) continue;
            var note = cloud.Done ? cloud.Note : "Reading the models...";
            if(actor == self.Address) SkinNote = note;
            else SkinNote += $"\n\nThe character in your hand:\n{note}";
            if(!cloud.Done || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) continue;
            // this one's spots, in its model space
            var spots = new List<(ZoneKind Kind, Vector3 Model)>();
            var undo = Quaternion.Inverse(rootTurn);
            var size = MathF.Max(rootScale.Y, 0.01f);
            foreach(var f in focus) if(f.Actor == actor) spots.Add((f.Kind, Vector3.Transform(f.World - rootAt, undo) / size));
            if(spots.Count == 0) continue;
            const float Show = 0.25f, RestNear = 0.8f;   // shown this near a spot (as posed now); a first sift by the rest pose (anywhere-on-the-body only)
            var lala = LalaGuard(actor);
            bool Keep(SkinVertex v) {
                if(lala && LalaOff(v.Kind)) return false;   // (a Lalafell's - or yours one: not these)
                foreach(var (kind, model) in spots) {
                    if(kind == ZoneKind.Skin || kind == ZoneKind.Body) { if(ZoneDef.Touchable(v.Kind) && Vector3.DistanceSquared(v.Rest, model) < RestNear * RestNear) return true; }
                    else if(v.Kind == kind || (kind == ZoneKind.Butt && v.Kind == ZoneKind.Thighs)) return true;
                }
                return false;
            }
            if(!SkinNow(actor, cloud, skinScratch, keep: Keep)) continue;
            foreach(var (model, _, kind) in skinScratch) {
                var near = false;
                foreach(var spot in spots) if(Vector3.DistanceSquared(model, spot.Model) < Show * Show) { near = true; break; }
                if(!near) continue;
                var world = rootAt + Vector3.Transform(model * rootScale, rootTurn);
                if(GameGui.WorldToScreen(world, out var screen))
                    draw.AddCircleFilled(screen, kind is ZoneKind.Body or ZoneKind.Skin ? 1f : 1.6f, kind switch { ZoneKind.Butt => butt, ZoneKind.Breasts => breasts, ZoneKind.Thighs => thighs, ZoneKind.Body or ZoneKind.Skin => torso, ZoneKind.Ears or ZoneKind.Tail => loose, _ => penis });
            }
        }
    }

    // ---------------------------------------------------------------- contact: the held part's skin, for the hand

    private readonly List<Vector3> contactAt = new(), contactNormal = new();
    private bool contactOn;

    /// <summary>Whether a character's skin for that part has been read (the hand can snap to it).</summary>
    private bool SkinReady(nint actor, ZoneKind kind) {
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return false;
        foreach(var v in cloud.Vertices) if(v.Kind == kind) return true;
        return false;
    }

    /// <summary>The skin nearest a point: that spot and its facing (averaged over the few nearest, so it's smooth).</summary>
    // the skin round the hand sorted into boxes (as big as the distance past which a point counts as plainly off the
    // skin anyway): the nearest skin to a point is looked for in its box and the ones next to it - a few dozen points,
    // not all of them (asked ~20 times per finger per point, every frame: all of them was most of the plugin's time)
    private readonly Dictionary<long, List<int>> contactGrid = new();
    private readonly List<List<int>> contactGridPool = new();
    private int contactVersion, contactGridVersion = -1;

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
    private float SkinGap(Vector3 p) {
        var (at, normal) = NearestSkin(p);
        var off = p - at;
        // far from all the skin we know (past the patch round the hand): plainly outside - the facing of the patch's
        // edge says nothing about a point that far
        if(off.LengthSquared() > SkinTrust * SkinTrust) return off.Length();
        return Vector3.Dot(off, normal);
    }

    private const float SkinTrust = 0.04f;

    // ---------------------------------------------------------------- your own hand's skin, as posed right now


    /// <summary>Your hand's skin points as the hand is posed right now (mid-posing, from the pose we're writing),
    /// only those on the given bones (null: all). Model space.</summary>
    private unsafe int HandSkin(Body body, hkaPose* pose, nint self, int side, HashSet<int>? onBones, List<Vector3> output) {
        output.Clear();
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return 0;
        foreach(var hp in cloud.Hand[side]) {
            if(onBones != null && !onBones.Contains(BoneIndex(body, pose, hp.Top))) continue;
            if(HandPointNow(body, pose, hp, out var at, out _)) output.Add(at);
        }
        return output.Count;
    }

    /// <summary>As HandSkin - and which bone each point hangs off (its top one), into <paramref name="bones"/>.</summary>
    private unsafe void HandSkinOn(Body body, hkaPose* pose, nint self, int side, HashSet<int> onBones, List<Vector3> output, List<int> bones) {
        output.Clear();
        bones.Clear();
        if(!skins.TryGetValue(self, out var cloud) || !cloud.Done) return;
        var names = BoneNames(body, pose);
        foreach(var hp in cloud.Hand[side]) {
            hp.Slots(names, out var top);
            if(!onBones.Contains(top)) continue;
            if(!HandPointNow(body, pose, hp, out var at, out _)) continue;
            output.Add(at);
            bones.Add(top);
        }
    }
    private readonly List<int> fingerSkinBones = new();

    private bool HasHandSkin(nint self, int side) => skins.TryGetValue(self, out var cloud) && cloud.Done && cloud.Hand[side].Count > 20;

    /// <summary>Every zone, with the soft-bone belly / thigh variants.</summary>
    internal static IEnumerable<ZoneDef> AllZoneVariants() {
        foreach(var zone in ZoneDef.All) yield return zone;
        foreach(var zone in ZoneDef.SoftThighs) yield return zone;
    }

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

    // ---------------------------------------------------------------- picking parts on the body itself

    private readonly List<(Vector3 Model, SkinVertex Vertex)> pickScratch = new();
    private readonly List<(nint Who, SkinVertex? V, int HandSide, float Depth, float Distance, Vector2 Screen)> pickCandidates = new();
    // (picking: the nearest skin to the camera in each little square of the screen round the mouse - every skin point,
    // pickable or not - so a point hidden behind nearer skin (the far breast / cheek / thigh, the body behind an arm)
    // can't be picked through it)
    private readonly Dictionary<(int, int), float> pickDepths = new();

    /// <summary>Whether a character's skin for that part is known (then it's picked on the body, not by its circle).</summary>
    /// <summary>Their skin read, and none of it is this part (a flat chest: no breasts): nothing to grab there - not
    /// the circle round where the part's bones are. Only the parts that are skin (not ears, a tail, a prop).</summary>
    private bool SkinLacks(nint actor, ZoneKind kind) =>
        kind is ZoneKind.Breasts or ZoneKind.Butt or ZoneKind.Thighs or ZoneKind.Belly &&
        skins.TryGetValue(actor, out var cloud) && cloud.Done && cloud.Vertices.Count > 0 && !SkinCovers(actor, kind);

    private bool SkinCovers(nint actor, ZoneKind kind) {
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return false;
        foreach(var v in cloud.Vertices) if(v.Kind == kind) return true;
        return false;
    }

    /// <summary>The part under the mouse, on the characters' real skin: of the skin points right under the mouse, the
    /// one nearest the camera - the surface you see, not the side facing away (the models' own facings can't be trusted
    /// for that: some meshes have them inside out). Its character, part and side (-1: none, the penis).</summary>
    private const float PickThroughBody = 0.07f;     // (m: this far behind nearer skin - the body's other side: never picked)
    private const float PickHiddenBehind = 0.015f;   // (m: further back than nearer skin there by this - hidden)

    private readonly List<(nint Who, SkinCloud Cloud, Vector3 At, Quaternion Turn, Vector3 Scale, float Front, PickState State, SurfaceMesh? Surface)> pickBodies = new();

    private const float PatchSize = 0.09f;   // (m: a patch is the skin following one bone within a cube this big, in that bone's space)

    /// <summary>A character's skin cut into patches (once per skin): each point's patch, each patch's middle and reach.</summary>
    internal static void MakePatches(SkinCloud cloud) {
        var count = cloud.BoneNames.Count;
        var index = new Dictionary<(int, int, int, int), int>();
        var sums = new List<Vector3>();
        var members = new List<int>();
        var bones = new List<int>();
        var locals = new Vector3[cloud.Vertices.Count];
        for(var n = 0; n < cloud.Vertices.Count; n++) {
            var v = cloud.Vertices[n];
            v.MainBone = -1;
            var main = 0;
            for(var k = 1; k < v.Weights.Length && k < v.Bones.Length; k++) if(v.Weights[k] > v.Weights[main]) main = k;
            if(v.Bones.Length == 0 || v.Bones[main] < 0 || v.Bones[main] >= count) continue;
            var bone = v.Bones[main];
            if(!cloud.Rest.TryGetValue(cloud.BoneNames[bone], out var rest)) continue;
            var local = Vector3.Transform(v.Rest - rest.At, Quaternion.Inverse(rest.Turn));
            if(!float.IsFinite(local.X + local.Y + local.Z)) continue;
            locals[n] = local;
            var key = (bone, (int)MathF.Floor(local.X / PatchSize), (int)MathF.Floor(local.Y / PatchSize), (int)MathF.Floor(local.Z / PatchSize));
            if(!index.TryGetValue(key, out var patch)) { index[key] = patch = sums.Count; sums.Add(Vector3.Zero); members.Add(0); bones.Add(bone); }
            sums[patch] += local;
            members[patch]++;
            v.MainBone = patch;
        }
        var patches = new (int Bone, Vector3 Local, float Radius)[sums.Count];
        for(var p = 0; p < patches.Length; p++) patches[p] = (bones[p], sums[p] / Math.Max(members[p], 1), 0f);
        for(var n = 0; n < cloud.Vertices.Count; n++) {
            var p = cloud.Vertices[n].MainBone;
            if(p < 0) continue;
            var far = Vector3.Distance(locals[n], patches[p].Local);
            if(far > patches[p].Radius) patches[p].Radius = far;
        }
        // each patch's points; each bone's patches, and a ball round all of that bone's skin
        var points = new List<int>[patches.Length];
        var loose = new List<int>();
        for(var n = 0; n < cloud.Vertices.Count; n++) {
            var p = cloud.Vertices[n].MainBone;
            if(p < 0) loose.Add(n); else (points[p] ??= new List<int>()).Add(n);
        }
        var ofBone = new List<int>[count];
        var middles = new Vector3[count];
        var weights = new int[count];
        for(var p = 0; p < patches.Length; p++) {
            (ofBone[patches[p].Bone] ??= new List<int>()).Add(p);
            middles[patches[p].Bone] += patches[p].Local * members[p];
            weights[patches[p].Bone] += members[p];
        }
        var balls = new (Vector3 Local, float Radius)[count];
        for(var b = 0; b < count; b++) {
            if(weights[b] == 0) continue;
            var middle = middles[b] / weights[b];
            var reach = 0f;
            foreach(var p in ofBone[b]) reach = MathF.Max(reach, Vector3.Distance(patches[p].Local, middle) + patches[p].Radius);
            balls[b] = (middle, reach);
        }
        cloud.PatchPoints = Array.ConvertAll(points, list => list?.ToArray() ?? Array.Empty<int>());
        cloud.LoosePoints = loose.ToArray();
        cloud.BonePatches = Array.ConvertAll(ofBone, list => list?.ToArray() ?? Array.Empty<int>());
        cloud.BoneBalls = balls;
        cloud.PatchBoxes = Array.ConvertAll(cloud.PatchPoints, list => PatchBox(cloud, list));
        cloud.Patches = patches;
    }

    /// <summary>A patch's skin a hand can rest on: the box it's in at rest, and every bone that moves any of it.</summary>
    internal static (Vector3 Middle, Vector3 Half, int[] Bones) PatchBox(SkinCloud cloud, int[] list) {
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        var bones = new List<int>();
        foreach(var n in list) {
            var v = cloud.Vertices[n];
            if(!ZoneDef.Touchable(v.Kind)) continue;
            low = Vector3.Min(low, v.Rest);
            high = Vector3.Max(high, v.Rest);
            foreach(var bone in v.Bones) if(!bones.Contains(bone)) bones.Add(bone);
        }
        return bones.Count == 0 ? (Vector3.Zero, Vector3.Zero, Array.Empty<int>()) : ((low + high) / 2, (high - low) / 2, bones.ToArray());
    }

    /// <summary>One character's bones as they are now, for a pick: each asked for once, when it's first needed.</summary>
    internal sealed class PickState {
        public bool[] Near = Array.Empty<bool>();
        public byte[] Known = Array.Empty<byte>();   // (0: not asked yet, 1: found, 2: not found)
        public Vector3[] At = Array.Empty<Vector3>(), Grow = Array.Empty<Vector3>();
        public Quaternion[] Turn = Array.Empty<Quaternion>(), RestUndo = Array.Empty<Quaternion>();
        public Matrix4x4[] Move = Array.Empty<Matrix4x4>();   // (from the rest pose to now, in one)
        public PickState(int bones, int patches) {
            Near = new bool[patches];
            Known = new byte[bones];
            At = new Vector3[bones]; Grow = new Vector3[bones];
            Turn = new Quaternion[bones]; RestUndo = new Quaternion[bones];
            Move = new Matrix4x4[bones];
        }
    }

    private bool PickBone(nint who, Body body, SkinCloud cloud, PickState state, int bone) {
        // Keep the per-weight lookup small enough to inline. Only the first use resolves a bone.
        var known = state.Known[bone];
        return known == 1 || (known == 0 && ResolvePickBone(who, body, cloud, state, bone));
    }

    private bool ResolvePickBone(nint who, Body body, SkinCloud cloud, PickState state, int bone) {
        state.Known[bone] = 2;
        var name = cloud.BoneNames[bone];
        if(!cloud.Rest.TryGetValue(name, out var rest) || !CurrentTransform(who, body, name, out var nowAt, out var nowTurn, out var nowScale)) return false;
        state.Known[bone] = 1;
        state.At[bone] = nowAt; state.Turn[bone] = nowTurn;
        state.Grow[bone] = new Vector3(nowScale.X / MathF.Max(rest.Scale.X, 1e-4f), nowScale.Y / MathF.Max(rest.Scale.Y, 1e-4f), nowScale.Z / MathF.Max(rest.Scale.Z, 1e-4f));
        state.RestUndo[bone] = Quaternion.Inverse(rest.Turn);
        state.Move[bone] = Matrix4x4.CreateTranslation(-rest.At) * Matrix4x4.CreateFromQuaternion(state.RestUndo[bone]) *
            Matrix4x4.CreateScale(state.Grow[bone]) * Matrix4x4.CreateFromQuaternion(nowTurn) * Matrix4x4.CreateTranslation(nowAt);
        return true;
    }

    /// <summary>The skin points of the patches near the mouse (and the ones in no patch), where they are now - worked
    /// out as SkinNow does, only those.</summary>
    private bool pickNoHair;
    private nint pickNoLoose;   // (whose hair, ears and tail aren't there to this pick: yours, to your hand sliding over yourself - it goes on under them)

    private bool PickSkin(nint who, SkinCloud cloud, PickState state, List<(Vector3 Model, SkinVertex Vertex)> output) {
        output.Clear();
        var body = BodyFor(who);
        var noHair = pickNoHair || who == pickNoLoose || HairRefused(who);
        var lala = LalaGuard(who);
        void One(int n) {
            var v = cloud.Vertices[n];
            if(noHair && v.Area == TouchArea.Hair) return;   // (a kiss: the hair isn't there - the skin behind it is what's picked; or their hair's off)
            if(who == pickNoLoose && v.Kind is ZoneKind.Ears or ZoneKind.Tail) return;
            if(lala && (LalaOff(v.Kind) || v.Area == TouchArea.Hips)) return;   // (a Lalafell's - or yours one: not these)
            var sum = Vector3.Zero;
            var total = 0f;
            for(var k = 0; k < v.Bones.Length; k++) {
                var b = v.Bones[k];
                if(b < 0 || b >= state.Known.Length || !PickBone(who, body, cloud, state, b)) continue;
                sum += Vector3.Transform(v.Rest, state.Move[b]) * v.Weights[k];
                total += v.Weights[k];
            }
            if(total <= 0.01f) return;
            output.Add((sum / total, v));
        }
        for(var p = 0; p < state.Near.Length; p++) if(state.Near[p]) foreach(var n in cloud.PatchPoints[p]) One(n);
        foreach(var n in cloud.LoosePoints) One(n);
        return output.Count > 0;
    }

    // Positions already resolved every influence for this pick. Only candidates under
    // the cursor need normals. Keep the same transform and accumulation order.
    internal static Vector3 PickFacing(SkinVertex v, PickState state) {
        var facing = Vector3.Zero;
        for(var k = 0; k < v.Bones.Length; k++) {
            var b = v.Bones[k];
            if((uint)b >= (uint)state.Known.Length || state.Known[b] != 1) continue;
            facing += Vector3.Transform(Vector3.Transform(v.RestNormal, state.RestUndo[b]), state.Turn[b]) * v.Weights[k];
        }
        return facing;
    }

    /// <summary>Which patches of a character's skin could be within <paramref name="within"/> pixels of the mouse:
    /// first each bone's ball (all its skin's in it) put on the screen - the mouse nowhere near it: none of its patches;
    /// then each patch's middle of the rest (moved as its bone is now), with a circle as wide as it reaches - and half
    /// again, and a little: the skin's pulled about by the bones beside its own too. What can't be told (a bone not
    /// found, behind the camera) counts as near.</summary>
    /// <returns>How near the camera the nearest of that skin could be (m) - 0 if it can't be told; float.MaxValue if
    /// none of it is near the mouse.</returns>
    private float PickBonesNear(nint who, SkinCloud cloud, Vector3 at, Quaternion turn, Vector3 scale, Vector2 mouse, Vector3 camera, float within, PickState state, ScreenProjection projection) =>
        PickBonesNear(who, cloud, cloud.Patches!, cloud.BonePatches, cloud.BoneBalls, cloud.LoosePoints.Length > 0, state.Near, at, turn, scale, mouse, camera, within, state, projection);

    /// <summary>As above, on any patches of that skin (its points' or its surface's: SkinSurfaceGame.cs), marked in
    /// <paramref name="near"/>.</summary>
    private float PickBonesNear(nint who, SkinCloud cloud, (int Bone, Vector3 Local, float Radius)[] patches, int[][] bonePatches,
        (Vector3 Local, float Radius)[] boneBalls, bool anyLoose, bool[] near, Vector3 at, Quaternion turn, Vector3 scale, Vector2 mouse, Vector3 camera,
        float within, PickState state, ScreenProjection projection) {
        var front = float.MaxValue;
        var body = BodyFor(who);
        var size = MathF.Max(scale.Y, 0.01f);
        // (0: not near, 1: near - how near the camera it could be in "depth", 2: can't be told)
        int Ball(int bone, Vector3 local, float radius, out float depth) {
            depth = 0;
            var grow = state.Grow[bone];
            var world = at + Vector3.Transform((state.At[bone] + Vector3.Transform(local * grow, state.Turn[bone])) * scale, turn);
            if(!projection.TryProject(world, out var screen, out _)) return 2;
            var grown = MathF.Max(1f, MathF.Max(MathF.Abs(grow.X), MathF.Max(MathF.Abs(grow.Y), MathF.Abs(grow.Z))));
            var round = (radius * 1.5f * grown + 0.03f) * size;
            var sideways = SafeNormal(Vector3.Cross(SafeNormal(world - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
            if(!projection.TryProject(world + sideways * round, out var edge, out _)) return 2;
            if(Vector2.Distance(mouse, screen) > Vector2.Distance(screen, edge) + within) return 0;
            depth = MathF.Max(Vector3.Distance(camera, world) - round, 0);
            return 1;
        }
        for(var bone = 0; bone < bonePatches.Length && bone < state.Known.Length; bone++) {
            var own = bonePatches[bone];
            if(own.Length == 0) continue;
            if(!PickBone(who, body, cloud, state, bone)) { front = 0; foreach(var p in own) near[p] = true; continue; }
            var whole = Ball(bone, boneBalls[bone].Local, boneBalls[bone].Radius, out _);
            if(whole == 0) continue;   // (none of this bone's skin: its patches stay not near)
            foreach(var p in own) {
                var depth = 0f;
                var one = whole == 2 ? 2 : Ball(bone, patches[p].Local, patches[p].Radius, out depth);
                if(one == 0) continue;
                near[p] = true;
                front = one == 2 ? 0 : MathF.Min(front, depth);
            }
        }
        if(anyLoose) front = 0;   // (points in no patch: looked at whatever)
        return front;
    }

    private const float PickNearYou = 5f;   // (m from your character - further with a bigger one: nobody further off can be picked)

    /// <summary>Who's near enough to you to be picked: yourself always, others within PickNearYou. Everyone, if where you
    /// are isn't known.</summary>
    internal readonly record struct Nearby(nint Self, Vector3? At, float Reach) {
        public bool Has(nint who) => who == Self || At is not { } at || Vector3.DistanceSquared(ActorAt(who), at) <= Reach * Reach;
    }

    private Nearby NearYou() {
        var self = SelfActor()?.Address ?? 0;
        return self != 0 && Root(self, out var at, out _, out var scale) ? new(self, at, PickNearYou * MathF.Max(scale.Y, 1f)) : new(self, null, 0);
    }

    private const float PickUnderCursor = 9f;   // (px: skin this near the cursor is what's under it - the nearest of it to the camera is picked)
    private static readonly string[] OnScreenBones = { "j_kao", "j_sebo_c", "j_kosi", "j_te_l", "j_te_r", "j_asi_c_l", "j_asi_c_r", "j_asi_d_l", "j_asi_d_r" };

    /// <summary>Whether any of their body's main bones (head, chest, hips, hands, knees, feet) is on the screen.</summary>
    private bool BodyOnScreen(nint who, Vector3 at, Quaternion turn, Vector3 scale) {
        var body = BodyFor(who);
        var view = ImGui.GetMainViewport();
        Vector2 from = view.Pos - new Vector2(50), to = view.Pos + view.Size + new Vector2(50);
        var any = false;
        foreach(var bone in OnScreenBones) {
            if(!ModelPoint(who, body, bone, out var model)) continue;
            any = true;
            if(GameGui.WorldToScreen(at + Vector3.Transform(model * scale, turn), out var screen) &&
               screen.X >= from.X && screen.Y >= from.Y && screen.X <= to.X && screen.Y <= to.Y) return true;
        }
        return !any;   // (no bones to tell by: looked at as ever)
    }   // (metres from your character: further off, their skin isn't picked under the mouse)
    private long pickPatchesAll, pickPatchesNear;
    private long pickPointsSeen, pickBodiesSeen, pickCalls;   // (for the timing log: how much a pick looks at)

    /// <summary>The hand whose button is pressed now (0 left, 1 right - as a press takes it, Interaction.cs); none: -1.</summary>
    private int PickHandNow => handClicked[1] || (handDown[1] && !handDown[0]) ? 1 : handClicked[0] || handDown[0] ? 0 : -1;

    /// <param name="hit">Where on a surface it was picked (SkinSurfaceGame.cs): default when not on one - the points' pick,
    /// a hand, or a spot beside what's under the cursor.</param>
    private bool MeshPick(Vector2 mouse, Vector3 camera, IEnumerable<nint> actors, out nint actor, out ZoneKind kind, out int side, out int vertex, out SurfaceHit hit,
        int? hand = null) {
        actor = 0; kind = default; side = -1; vertex = -1; hit = default;
        if(!ScreenProjection.TryGet(out var projection)) return false;
        var pickHand = hand ?? PickHandNow;
        pickCalls++;
        // (on the skin's surface, when every body here has one - the setting on; DebugPickAt can ask for either)
        var wantSurface = pickSurfaceForce ?? config.SurfaceSkin;
        // every skin point near the mouse; the front layer is the ones within a few cm of the nearest to the camera
        // (the far side of an arm / thigh / the body is further back than that); of those, the one nearest the mouse
        var wide = Math.Clamp(config.PickDistance, 2f, 200f) * UiScale;
        pickCandidates.Clear();
        pickDepths.Clear();
        var cell = 7f * UiScale;
        void Cover(Vector2 screen, float depth) {
            var key = ((int)MathF.Floor(screen.X / cell), (int)MathF.Floor(screen.Y / cell));
            if(!pickDepths.TryGetValue(key, out var was) || depth < was) pickDepths[key] = depth;
        }
        var nearestDepth = float.MaxValue;
        var under = PickUnderCursor * UiScale;
        var nearestUnder = float.MaxValue;   // (the nearest to the camera of the skin right under the cursor, found so far)
        // whose skin could be under the mouse, and how near the camera the nearest of it could be - then looked at
        // nearest first: once one's skin is found there, in front of anything the ones behind could have, those aren't
        // looked at at all (the one in front is the one picked - two close together cost one, not two)
        pickBodies.Clear();
        // (only those near you: in a crowd, everyone on the screen near the mouse was looked at - the skin of thirty bodies,
        // a pick at a time. Yourself always; others within this far of you)
        var near = NearYou();
        var pickSelf = near.Self;
        pickNoLoose = !pickNoHair && SlidesOnSelf(pickSelf) ? pickSelf : 0;
        foreach(var who in actors) {
            if(!near.Has(who)) continue;
            RequestSkin(who);
            if(!skins.TryGetValue(who, out var cloud) || !cloud.Done || !Root(who, out var at, out var turn, out var scale)) continue;
            // (its surface once for this pick - built in the background, dropped on the UI side: either may happen meanwhile)
            var surface = wantSurface ? cloud.Surface : null;
            if(surface == null) cloud.SurfacePickScratch = null;
            // (nowhere near the mouse: not looked at at all - every one of their skin points worked out and put on the
            // screen, for everyone in reach, was most of what a held grab key cost in a crowd. All of a body's within
            // this far of its hips, whatever its pose; hips or that edge off the screen - a close-up: looked at as ever)
            // (off the screen altogether - behind the camera, or out to the side: none of their body's main bones on it -
            // not looked at)
            if(who != pickSelf && !BodyOnScreen(who, at, turn, scale)) continue;
            if(ModelPoint(who, BodyFor(who), "j_kosi", out var hipsModel)) {
                var hips = at + Vector3.Transform(hipsModel * scale, turn);
                var around = 1.7f * MathF.Max(scale.Y, 0.3f);
                var sideways = SafeNormal(Vector3.Cross(SafeNormal(hips - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
                if(projection.TryProject(hips, out var hipsScreen) && projection.TryProject(hips + sideways * around, out var edgeScreen) &&
                   Vector2.Distance(mouse, hipsScreen) > Vector2.Distance(hipsScreen, edgeScreen) + wide + cell * 2) continue;
            }
            // (and of the one under the mouse, only the skin round the bones that are near it: each bone on the screen
            // with how far its skin reaches from it - the rest of the body's points not worked out at all)
            if(cloud.Patches == null) MakePatches(cloud);
            // (its working lists kept with the skin - one skin per character - and only cleared: not made anew each frame)
            var state = cloud.PickScratch;
            if(state == null || state.Known.Length != cloud.BoneNames.Count || state.Near.Length != cloud.Patches!.Length)
                cloud.PickScratch = state = new PickState(cloud.BoneNames.Count, cloud.Patches!.Length);
            else { Array.Clear(state.Known); Array.Clear(state.Near); }
            float front;
            using(Time("pick: bones")) front = PickBonesNear(who, cloud, at, turn, scale, mouse, camera, wide + cell * 2, state, projection);
            // (someone else's hands, to hold them: not by their bones' skin - looked at whatever)
            if(HoldsHandsWith(who) && SelfActor() is { } holder && who != holder.Address) front = 0;
            if(front == float.MaxValue) continue;
            pickBodies.Add((who, cloud, at, turn, scale, front, state, surface));
            RequestSurface(who);   // (only the bodies near the mouse: their surface, built if it isn't there)
        }
        pickBodies.Sort((a, b) => a.Front.CompareTo(b.Front));
        // every body here has its surface: picked on it (one without - not built yet, or dropped: the points, as before)
        var onSurface = wantSurface && pickBodies.Count > 0;
        foreach(var body in pickBodies) if(body.Surface == null) { onSurface = false; break; }
        pickRanOnSurface = onSurface;
        if(onSurface) return SurfacePickAll(mouse, camera, wide, pickSelf, pickHand, out actor, out kind, out side, out vertex, out hit);
        foreach(var (who, cloud, at, turn, scale, front, state, _) in pickBodies) {
            // (all this one could have is behind the skin found right under the cursor already: not it - skin in front a
            // little way off the cursor doesn't rule out the one under it)
            if(front > nearestUnder + 0.05f) break;
            var firstCandidate = pickCandidates.Count;
            pickBodiesSeen++;
            pickPatchesAll += state.Near.Length;
            foreach(var isNear in state.Near) if(isNear) pickPatchesNear++;
            bool any;
            using(Time("pick: skin")) any = PickSkin(who, cloud, state, pickScratch);
            if(!any) continue;
            pickPointsSeen += pickScratch.Count;
            using var onScreen = Time("pick: on screen");
            // (your own arm and hand that's reaching or resting somewhere, or slapping: Interaction.cs, ArmsNotThere)
            var ownBody = who == pickSelf;
            var resting = ownBody && press is not { Grabbing: true, Touch.Releasing: false } ? LeanArms(who) : 0;
            // (/slappy hand demo: an upright wall through the hips, turned to the camera - only the skin on the camera's side)
            var wallOn = false;
            Vector3 wallAt = default, wallWay = default;
            if(handDemoPick >= 2) wallOn = HandDemoWall(who, at, turn, scale, camera, out wallAt, out wallWay, out _, out _);
            var gone = ownBody ? ArmsNotThere(pickHand) : 0;
            for(var i = 0; i < pickScratch.Count; i++) {
                var (model, point) = pickScratch[i];
                var partKind = point.Kind;
                // (an arm of yours that lies on a table, a wall: that's what's taken hold of there, not the arm - SurfaceHands.cs)
                if(ownBody && resting != 0 && ArmOrHandSide(point.PartBone) is var rests and >= 0 && (resting >> rests & 1) != 0) continue;
                if(gone != 0 && ArmOrHandSide(point.PartBone) is var limb and >= 0 && (gone >> limb & 1) != 0) continue;
                // (put on the screen once: near the mouse or not at all)
                var world = at + Vector3.Transform(model * scale, turn);
                if(!projection.TryProject(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide + cell * 2) continue;
                var depth = Vector3.Distance(camera, world);
                // (every point near the mouse covers what's behind it - pickable or not)
                Cover(screen, depth);
                if(distance >= wide) continue;
                // (skin facing away from the camera - the body's far side: never under the mouse. Up close the near side's
                // points are far apart on the screen: none right by the cursor to cover a far one that is, and a hand
                // slid over the tummy jumped to the back. Not the thin parts - hair, ears, a tail are seen from both sides)
                if(wallOn && Vector3.Dot(world - wallAt, wallWay) < -0.02f * MathF.Max(scale.Y, 0.3f)) continue;
                if(handDemoPick is 0 or 3 && partKind is not (ZoneKind.Hair or ZoneKind.Ears or ZoneKind.Tail) && point.Area != TouchArea.Hair) {
                    var facingModel = PickFacing(point, state);
                    if(facingModel != Vector3.Zero &&
                       Vector3.Dot(SafeNormal(Vector3.Transform(facingModel, turn), Vector3.Zero), SafeNormal(camera - world, Vector3.Zero)) < -0.15f) continue;
                }
                // (a kiss: anywhere on the skin - the face, the belly, all of it; a hand: only the parts and the touch zones)
                if(!pickNoHair) {
                    var touch = config.UseHands && ZoneDef.Touchable(partKind);
                    // (the hair: its locks taken anywhere on it - hands or not)
                    var hairLock = point.Area == TouchArea.Hair && config.ZoneOn(ZoneKind.Hair);
                    if(!touch && !hairLock && (partKind is ZoneKind.Body or ZoneKind.Skin || !config.ZoneOn(partKind))) continue;
                    // (anywhere on the skin a hand can rest - the arms, the face, the hands, all of it; the belly's its own part)
                    if(partKind == ZoneKind.Belly) continue;
                }
                nearestDepth = MathF.Min(nearestDepth, depth);
                pickCandidates.Add((who, point, -1, depth, distance, screen));
            }
            // someone else's hands: picked too - grabbed at the wrist (holding hands is the hold hands key's only)
            if(SelfActor() is { } me && who != me.Address) PickHands(who, cloud, at, turn, scale, mouse, camera, wide, ref nearestDepth);
            for(var c = firstCandidate; c < pickCandidates.Count; c++)
                if(pickCandidates[c].Distance < under) nearestUnder = MathF.Min(nearestUnder, pickCandidates[c].Depth);
        }
        // (hands: they cover what's behind them too)
        foreach(var c in pickCandidates) if(c.V == null) Cover(c.Screen, c.Depth);
        // hidden: nearer skin a little in front of it right there (its square or the ones round it) - by more than a
        // finger's thickness, as two sides of a part are
        bool Hidden(Vector2 screen, float depth, float behind = PickHiddenBehind) {
            var kx = (int)MathF.Floor(screen.X / cell);
            var ky = (int)MathF.Floor(screen.Y / cell);
            for(var dx = -1; dx <= 1; dx++)
                for(var dy = -1; dy <= 1; dy++)
                    if(pickDepths.TryGetValue((kx + dx, ky + dy), out var front) && front < depth - behind) return true;
            return false;
        }
        (nint Who, SkinVertex? V, int HandSide)? pick = null;
        // right under the cursor: the nearest to the camera of the skin there - what you see at that spot (not the most
        // forward skin anywhere round it: your own shoulder, an arm in front, a breast's tip a few cm off took the pick)
        // - but not one the whole body's in front of right by it (the far side, where the near side has no point this close)
        var bestDepth = float.MaxValue;
        foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
            if(distance < under && depth < bestDepth && !Hidden(screen, depth, PickThroughBody)) { bestDepth = depth; pick = (who, v, handSide); }
        // none that close: of the skin near it, the front layer's nearest to the mouse
        var bestDistance = float.MaxValue;
        if(pick == null)
            foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
                if(depth <= nearestDepth + 0.035f && distance < bestDistance && !Hidden(screen, depth)) { bestDistance = distance; pick = (who, v, handSide); }
        // (all of them hidden - something just in front of every one: the nearest to the camera, as before - but not one
        // the whole body's in front of: the breasts from behind aren't under the mouse on the back)
        if(pick == null)
            foreach(var (who, v, handSide, depth, distance, screen) in pickCandidates)
                if(depth <= nearestDepth + 0.035f && distance < bestDistance && !Hidden(screen, depth, PickThroughBody)) { bestDistance = distance; pick = (who, v, handSide); }
        if(pick is not { } found) return false;
        actor = found.Who;
        if(found.V == null) { kind = ZoneKind.Hand; side = found.HandSide; return true; }
        kind = found.V.Kind;
        vertex = found.V.Index;
        var bone = found.V.PartBone;
        side = bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;
        return true;
    }

    /// <summary>Picking: someone's hand skin points near the mouse (as candidates, like the body's).</summary>
    private unsafe void PickHands(nint who, SkinCloud cloud, Vector3 at, Quaternion turn, Vector3 scale, Vector2 mouse, Vector3 camera, float wide, ref float nearestDepth) {
        var pose = Pose(who, out _);
        if(pose == null) return;
        var body = BodyFor(who);
        for(var side = 0; side < 2; side++) {
            var list = cloud.Hand[side];
            // no hand points (a glove too rough to read as a hand): its bones stand in - the palm and the fingers
            if(list.Count == 0) {
                var sn = side == 0 ? "l" : "r";
                foreach(var bone in new[] { $"j_te_{sn}", $"j_hito_a_{sn}", $"j_naka_a_{sn}", $"j_kusu_a_{sn}", $"j_ko_a_{sn}", $"j_oya_b_{sn}",
                             $"j_hito_b_{sn}", $"j_naka_b_{sn}", $"j_kusu_b_{sn}", $"j_ko_b_{sn}" }) {
                    if(!Read(pose, BoneIndex(body, pose, bone), out var model, out _)) continue;
                    var world = at + Vector3.Transform(model * scale, turn);
                    if(!GameGui.WorldToScreen(world, out var screen)) continue;
                    var distance = Vector2.Distance(mouse, screen);
                    if(distance >= wide) continue;
                    var depth = Vector3.Distance(camera, world);
                    nearestDepth = MathF.Min(nearestDepth, depth);
                    pickCandidates.Add((who, null, side, depth, distance, screen));
                }
                continue;
            }
            var step = Math.Max(1, list.Count / 120);
            for(var i = 0; i < list.Count; i += step) {
                if(!HandPointNow(body, pose, list[i], out var model, out _)) continue;
                var world = at + Vector3.Transform(model * scale, turn);
                if(!GameGui.WorldToScreen(world, out var screen)) continue;
                var distance = Vector2.Distance(mouse, screen);
                if(distance >= wide) continue;
                var depth = Vector3.Distance(camera, world);
                nearestDepth = MathF.Min(nearestDepth, depth);
                pickCandidates.Add((who, null, side, depth, distance, screen));
            }
        }
    }

    private readonly Dictionary<(SkinCloud Cloud, int Side), int> wristSkin = new();

    /// <summary>The skin point at someone's wrist (the hand's own skin isn't one a hand rests on): nearest the hand's
    /// joint in the rest pose - found once a body. -1: none.</summary>
    private int WristSkin(SkinCloud cloud, int side) {
        if(wristSkin.TryGetValue((cloud, side), out var known)) return known;
        var best = -1;
        if(cloud.Rest.TryGetValue(side == 0 ? "j_te_l" : "j_te_r", out var wrist)) {
            var nearest = float.MaxValue;
            for(var i = 0; i < cloud.Vertices.Count; i++) {
                var d = Vector3.DistanceSquared(cloud.Vertices[i].Rest, wrist.At);
                if(d < nearest) { nearest = d; best = i; }
            }
        }
        if(wristSkin.Count > 64) wristSkin.Clear();
        return wristSkin[(cloud, side)] = best;
    }

    /// <summary>A spot on a character's skin as a target (the "anywhere on the body" zone): where it is now, its facing.</summary>
    private unsafe bool SkinTarget(nint actor, int vertex, out Target target) {
        target = default;
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done || vertex < 0 || vertex >= cloud.Vertices.Count) return false;
        var pose = Pose(actor, out _);
        if(pose == null || !Root(actor, out var at, out var turn, out var scale)) return false;
        if(!SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[vertex], out var model, out var normal)) return false;
        var world = at + Vector3.Transform(model * scale, turn);
        if(!GameGui.WorldToScreen(world, out var screen)) return false;
        var outward = SafeNormal(normal, Vector3.UnitZ);
        target = new Target(actor, ZoneDef.SkinZone, world, screen, 8 * UiScale,
            outward, outward, 1f, turn, scale, Vector3.Zero, Vector3.UnitY);
        return true;
    }

    /// <summary>Where a point of a reading of someone's skin sits on their body at rest - for cum still on it to be put
    /// back after the body's read again (not Known: that reading's gone).</summary>
    private KeptAnchor SkinAnchorOf(nint actor, int read, int vertex) =>
        skins.TryGetValue(actor, out var cloud) && cloud.Done && cloud.Read == read ? KeptAnchorOf(cloud, vertex) : default;

    /// <summary>(The bone update) a point of cum still on someone's skin (not kept yet), their body read again since:
    /// put on the new reading from where it sat at rest. False: no place on it (nothing that near, or something worn
    /// over it now) - let it go. True with nothing changed: the same reading, or none to put it on yet.
    /// <paramref name="own"/>: the place it's at between the points - on with it while the clothes are the same.</summary>
    private bool SkinPointStill(nint actor, ref int read, ref int vertex, ref int[] around, KeptAnchor anchor, ref OwnPoint? own) {
        // (no reading of it at all - gone, or just being swapped for a new one - or not read yet: as it was)
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done || cloud.Read == read || cloud.Vertices.Count == 0 || cloud.RestGrid == null) return true;
        vertex = KeptPlace(cloud, anchor, out _);
        around = SkinAround(cloud, vertex);
        read = cloud.Read;
        own = own?.In(cloud);
        return vertex >= 0;
    }

    /// <summary>A hand point where it is with the bones as they are (model space).</summary>
    internal static unsafe bool HandPointNow(Body body, hkaPose* pose, HandPoint hp, out Vector3 at, out int topIndex, float grow = 1) {
        at = Vector3.Zero; topIndex = -1;
        var total = 0f;
        var slots = hp.Slots(BoneNames(body, pose), out var top);
        for(var k = 0; k < slots.Length; k++) {
            var index = slots[k];
            if(!Read(pose, index, out var boneAt, out var turn)) continue;
            if(index == top) topIndex = index;
            at += (boneAt + Vector3.Transform(hp.Locals[k] * grow, turn)) * hp.Weights[k];
            total += hp.Weights[k];
        }
        if(total < 1e-4f) return false;
        at /= total;
        return true;
    }

}
