using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using SurfacePick = GrabbySlappy.SkinCloud.SurfacePick;

namespace GrabbySlappy;

// What's done on the skin's surface (SkinSurfaces.cs). The mouse picks on it (SurfacePickAll): the triangle under the cursor
// nearest the camera - never skin behind it. A hand resting on the skin lands on it (AnchorSurface): on that triangle,
// facing its outside, with the skin round it walked along the surface - never through the body to the other side.

/// <summary>Where a pick hit a character's surface: the surface (another than the skin's Surface now: dropped or built
/// again since - not to be used), the triangle, its corners' weights there, and the side clicked - +1 its outside faced the
/// camera, -1 its inside (a sheet's other side, a lining). default (no Mesh): not on a surface.</summary>
internal readonly record struct SurfaceHit(SurfaceMesh? Mesh, int Tri, Vector3 Bary, int Side);

internal sealed partial class Holds {
    /// <summary>Whether one of your hands holds them or is reaching to.</summary>
    internal bool HeldBy(nint actor) {
        foreach(var hold in ActingNow.Hands) if(hold is { Releasing: false } && hold.Actor == actor) return true;
        return false;
    }
}

internal sealed partial class SkinCloud {
    /// <summary>A pick's working arrays over one surface - the UI side's own (the bone update keeps its own): made for that
    /// surface, made again when the skin's surface is another one. Each bone, patch and vertex is worked out at most once a
    /// pick (Round), whichever spot asked for it first.</summary>
    internal sealed class SurfacePick {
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
}

internal sealed partial class SkinPicker {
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
        using(perf.Time("pick: bones"))
            front = PickBonesNear(pick.Who, pick.Cloud, mesh.Patches, mesh.BonePatches, mesh.BoneBalls, mesh.LooseVerts.Length > 0, pick.Near,
                pick.At, pick.Turn, pick.Scale, spot, camera, PickCoverMargin * uiScale(), pick.State, projection);
        using(perf.Time("pick: skin")) {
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
        using(perf.Time("pick: on screen")) {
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
    internal static bool SurfaceHitAt(SurfacePick pick, Vector2 spot, ref int triangles, out int tri, out Vector3 bary, out float depth) {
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
    internal static int SurfaceSide(SurfacePick pick, int tri, Vector3 camera) {
        var corners = pick.Mesh.Tri;
        Vector3 a = pick.World[corners[tri * 3]], b = pick.World[corners[tri * 3 + 1]], c = pick.World[corners[tri * 3 + 2]];
        return Vector3.Dot(Vector3.Cross(b - a, c - a), camera - (a + b + c) / 3) >= 0 ? 1 : -1;
    }

    /// <summary>The corner of a hit that stands for it: its corners by weight, the first there to the mouse with a kept
    /// point of its own (a decimated vertex with none of its kind near hides what's behind it, but isn't picked); -1 none.</summary>
    internal static int SurfaceCorner(SurfacePick pick, int tri, Vector3 bary) {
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

    internal static int SideOfPart(string bone) => bone.EndsWith("_l", StringComparison.Ordinal) ? 0 : bone.EndsWith("_r", StringComparison.Ordinal) ? 1 : -1;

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
            var pick = cloud.Built?.Pick;
            if(pick == null || pick.Mesh != surface) continue;
            // (your own arm and hand that's reaching or resting somewhere, or slapping: Grabbing.cs, ArmsNotThere)
            var ownBody = who == pickSelf;
            // (an arm of yours that lies on a table, a wall: that's what's taken hold of there, not the arm - LeanView.cs)
            var resting = ownBody ? grabbing.RestingArms(who) : 0;
            var gone = resting | (ownBody ? grabbing.ArmsNotThere(pickHand) : 0);
            pick.Begin(who, cloud, state, BodyFor(who), at, turn, scale, pickNoHair || who == pickNoLoose || HairRefused(who), LalaGuard(who),
                (gone & 1) != 0, (gone & 2) != 0);
            pickSurfaces.Add(pick);
            pickPatchesAll += pick.Near.Length;
            int patches = pickCoverPatches, vertices = pickCoverVertices;
            var near = SurfaceCover(pick, mouse, camera, ref pickCoverPatches, ref pickCoverVertices);
            pickPatchesNear += pickCoverPatches - patches;
            pickPointsSeen += pickCoverVertices - vertices;
            if(near < bestDepth)
                using(perf.Time("pick: on screen"))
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
        var under = PickUnderCursor * uiScale();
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
            using(perf.Time("pick: skin")) any = PickSkin(pick.Who, pick.Cloud, pick.State, pickScratch);
            if(!any) continue;
            pickPointsSeen += pickScratch.Count;
            using var onScreen = perf.Time("pick: on screen");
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
            using(perf.Time("pick: on screen"))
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
        try { picked = MeshPick(screen, camera, actors ?? grabbing.Candidates(), out actor, out _, out _, out vertex, out hit); }
        finally { pickSurfaceForce = null; }
        onSurface = pickRanOnSurface;
        if(onSurface) { nearActor = pickNearWho; nearTri = pickNearTri; nearDepth = pickNearDepth; insideSeen = pickInsideSeen > 0; }
        if(!picked || vertex < 0 || Skin(actor) is not { } cloud || vertex >= cloud.Vertices.Count) return picked;
        var pose = Pose(actor, out _);
        if(pose != null && Root(actor, out var at, out var turn, out var scale) && skinNow.SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[vertex], out var model, out _))
            vertexWorld = at + Vector3.Transform(model * scale, turn);
        if(hit.Mesh != null && cloud.Built?.Pick is { } pick && pick.Mesh == hit.Mesh) {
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
}

internal sealed partial class SkinCloud {
    /// <summary>A landing's working arrays over one surface - the bone update's own (the pick keeps its own): made for that
    /// surface, made again when the skin's surface is another one. Each vertex is worked out at most once a landing (Round).</summary>
    internal sealed class SurfaceLanding {
        public readonly SurfaceMesh Mesh;
        public readonly Vector3[] Now;            // per vertex: where it is now (its character's model space; NaN: its bones not found)
        public readonly int[] VertexRound;
        public readonly Vector3[] PatchAt;        // per patch: its middle at rest (model space; NaN: its bone's rest not known)
        public readonly List<int> Flood;
        public readonly Func<int, bool>[] OffArm; // (per hand side: a vertex not on that arm's own skin - the flood's, made once)
        public readonly int[] FloodMark;          // (per vertex: FloodRound - in the flood a wheel's slide stays within)
        public readonly int[] Tris;               // (the triangles looked at for the surface nearest a spot, TriCount of them)
        public readonly sbyte[] Signs;            // (per vertex of the flood: which way it faces against the surface's outward)
        public int TriCount, Round, FloodRound;
        public (int Tri, Vector3 Bary, int Sign, int OwnArm) Walked = (-1, default, 0, -1);   // (where Flood's last walk began: FloodMark and Signs are its)
        public bool WalkedOutside;                // (...over the outside, not along one piece)

        public SurfaceLanding(SurfaceMesh mesh, SkinCloud cloud) {
            Mesh = mesh;
            Now = new Vector3[mesh.Rest.Length];
            VertexRound = new int[mesh.Rest.Length];
            Flood = new(mesh.Rest.Length);
            Tris = new int[mesh.TriCount];   // (each triangle belongs to one patch or is loose)
            FloodMark = new int[mesh.Rest.Length];
            Signs = new sbyte[mesh.Rest.Length];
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

        /// <summary>Those with all their corners found this round (Now).</summary>
        public void AddTris(int[] tris) {
            var corners = Mesh.Tri;
            foreach(var t in tris)
                if(!float.IsNaN(Now[corners[t * 3]].X + Now[corners[t * 3 + 1]].X + Now[corners[t * 3 + 2]].X)) Tris[TriCount++] = t;
        }

        /// <summary>The vertices of Flood (as it is now) marked: InFlood says yes to them and the vertices welded to them.</summary>
        public void MarkFlood() {
            if(++FloodRound == int.MaxValue) { Array.Clear(FloodMark); FloodRound = 1; }
            foreach(var v in Flood) FloodMark[v] = FloodRound;
        }

        public bool InFlood(int v) => FloodMark[Mesh.Weld[v]] == FloodRound;
    }
}

/// <summary>Tracks live deformed skin surfaces, penis cross-sections, and hand landing spots during bone updates.</summary>
internal sealed partial class SkinLanding {
    // ---------------------------------------------------------------- a hand landing on the surface (bone update)

    private const float SurfaceFloodReach = 0.16f;   // (m along the surface, at rest: the skin round a landing, for the palm and fingers)
    private const int SurfaceFloodMost = 450;        // (...thinned to this many at most)
    private const float SurfaceCloseBy = 0.095f;      // (m, at rest: of those, what a facing's read from - Contact.Around - and a little more)
    private const float SurfaceLandNear = 0.04f;     // (m: the surface nearest a spot is looked for in the patches whose ball comes this near it)
    private const float SurfaceLayers = 0.01f;       // (m: surface this much further off than the nearest is as near - of those, the one facing the shoulder)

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
            if(bone >= bones || !skinNow.SkinBoneNow(body, pose, cloud, bone, out var m)) continue;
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
    internal static bool HitFor(SurfaceHit hit, SurfaceMesh mesh, int vertex) {
        if(hit.Mesh != mesh || (uint)hit.Tri >= (uint)mesh.TriCount || vertex < 0 || !float.IsFinite(hit.Bary.X + hit.Bary.Y + hit.Bary.Z)) return false;
        for(var k = 0; k < 3; k++) if(mesh.Point[mesh.Tri[hit.Tri * 3 + k]] == vertex) return true;
        return false;
    }

    /// <summary>A surface vertex as a spot on a triangle: one using it (FirstTri), at that corner.</summary>
    internal static bool CornerOf(SurfaceMesh mesh, int v, out int tri, out Vector3 bary) {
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
    /// body) its outside, whatever side was clicked; a sheet (lined shorts) the side away from the body, else the side
    /// clicked, else the side toward <paramref name="shoulder"/> (the arm's, in their model space as <paramref name="spot"/> is). The skin round it, for the
    /// palm and fingers: walked along the outside from there, skin and clothes as one (OuterSurface: over a hem, never under
    /// it, nor onto a lining or the far side of a thin part), thinned
    /// evenly - on your own body, never onto the touching arm's own skin. False when the surface can't serve: AnchorHand then.
    /// A resting hand lands on any body skin (no kind too: the shoulder cap); a part's (breasts, butt with the thighs,
    /// balls) only on that part - the skin round it is still all of it, whatever kind.
    /// <paramref name="slid"/>: the butt's wheel slid the hand's landing (on this surface) along the skin to
    /// <paramref name="spot"/> - it lands on the surface nearest there, of the skin round that landing (before thinning)
    /// only, so never in under a hem; false: none there (that landing stays).
    /// </summary>
    internal unsafe bool AnchorSurface(HandHold hold, SkinCloud cloud, SurfaceMesh mesh, ZoneKind kind, Vector3 spot, Vector3 shoulder, bool slid = false) {
        if(slid && (hold.Spot.SurfMesh != mesh || hold.Spot.SurfCloud != cloud)) return false;
        using var timing = perf.Time("hands: landing on skin");
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        if(cloud.Built is not { } built || built.Mesh != mesh) return false;
        var scratch = built.Landing;
        var ownArm = SurfaceOwnArm(hold);
        var offArm = ownArm >= 0 ? scratch.OffArm[ownArm] : null;
        bool Takes(int v) => SurfaceTakes(mesh, kind, ownArm, v);
        // (under something with no way out, or on hair: along its own piece, all of it facing one way)
        bool Walk(int from, Vector3 at, int facing) {
            var outer = built.Outside.Flood(from, at, facing, SurfaceFloodReach, offArm, scratch.Flood, scratch.Signs) && scratch.Flood.Count >= 8;
            if(!outer) {
                mesh.Flood(from, at, SurfaceFloodReach, offArm, scratch.Flood);
                foreach(var v in scratch.Flood) scratch.Signs[v] = (sbyte)facing;
            }
            scratch.MarkFlood();
            (scratch.Walked, scratch.WalkedOutside) = ((from, at, facing, ownArm), outer);
            return outer;
        }
        var outside = false;
        int tri;
        Vector3 bary;
        var side = 0;
        string how;
        var clicked = hold.Spot.ClickedCloud == cloud && hold.Spot.ClickedVertex >= 0 && hold.Spot.ClickedVertex < cloud.Vertices.Count ? hold.Spot.ClickedVertex : -1;
        if(slid) {
            using(perf.Time("landing: flood")) {
                // (just landed there: walked already)
                outside = scratch.Walked == (hold.Spot.SurfTri, hold.Spot.SurfBary, hold.Spot.SurfSign, ownArm) ? scratch.WalkedOutside
                    : Walk(hold.Spot.SurfTri, hold.Spot.SurfBary, hold.Spot.SurfSign);
            }
            bool InFloodTakes(int v) => scratch.InFlood(v) && Takes(v);
            using(perf.Time("landing: nearest"))
                if(!SurfaceClosest(scratch, body, pose, cloud, spot, shoulder, InFloodTakes, out tri, out bary)) return false;
            how = "slid by the wheel, the surface nearest";
        } else if(HitFor(hold.Spot.ClickedHit, mesh, clicked)) {
            (tri, bary, side) = (hold.Spot.ClickedHit.Tri, hold.Spot.ClickedHit.Bary, hold.Spot.ClickedHit.Side);
            how = "the spot clicked";
        } else if(clicked >= 0 && CornerOf(mesh, built.PointToSurface[clicked], out tri, out bary)) how = "the clicked point's surface vertex";
        else {
            using(perf.Time("landing: nearest"))
                if(!SurfaceClosest(scratch, body, pose, cloud, spot, shoulder, Takes, out tri, out bary)) return false;
            how = "the surface nearest";
        }
        if(!SurfaceSpotNow(body, pose, cloud, mesh, tri, bary, 1, out var at, out var outward)) return false;
        // (slid over the outside: the walk knows which way is out there)
        var sign = outside ? scratch.Signs[mesh.Weld[mesh.Tri[tri * 3]]] : mesh.LandingSign(tri, slid ? hold.Spot.SurfSign : side, outward, shoulder - at);
        if(built.Outside.ToOutside(ref tri, ref bary, ref sign)) how += ", out from under the cloth";
        var flood = scratch.Flood;
        int flooded;
        using(perf.Time("landing: flood")) {
            Walk(tri, bary, sign);
            flooded = flood.Count;
            SurfaceMesh.Thin(flood, SurfaceFloodMost);
        }
        if(flood.Count < 8) return false;   // (too little skin round it for the palm and fingers: the points' way)
        var piece = mesh.PieceOf(tri);
        hold.Spot.SurfMesh = mesh;
        hold.Spot.SurfCloud = cloud;
        hold.Spot.SurfTri = tri;
        hold.Spot.SurfBary = bary;
        hold.Spot.SurfSign = sign;
        hold.Spot.SurfNear = flood.ToArray();
        var rest = mesh.RestAt(tri, bary);
        hold.Spot.SurfClose = Array.FindAll(hold.Spot.SurfNear, v => Vector3.Distance(mesh.Rest[v], rest) < SurfaceCloseBy);
        hold.Spot.SurfNearSign = Array.ConvertAll(hold.Spot.SurfNear, v => scratch.Signs[v]);
        hold.Spot.SurfCloseSign = Array.ConvertAll(hold.Spot.SurfClose, v => scratch.Signs[v]);
        hold.Spot.SurfFlooded = flooded;
        hold.Spot.SurfSheet = piece >= 0 && piece < mesh.Sheet.Length && mesh.Sheet[piece];
        hold.Spot.LandedHow = $"surface ({how})";
        // (the points' landing let go: a hold is on one or the other)
        hold.Spot.Anchor = hold.Spot.Near = null;
        hold.Spot.AnchorSign = hold.Spot.NearSign = null;
        hold.Spot.AnchorCloud = null;
        return true;
    }

    /// <summary>On your own body, the arm whose skin a hand's landing leaves out (its own: right by the hand, but not what it
    /// rests on, nor what the fingers of a hand on a breast find); -1 none.</summary>
    internal static int SurfaceOwnArm(HandHold hold) => hold.Spot.OwnBody && hold.Side is 0 or 1 ? hold.Side : -1;

    /// <summary>Whether a hold may land on a surface vertex: resting on the skin, any body skin (skin the points leave out -
    /// no kind: the shoulder cap - too); a part, only that part (the butt with the thighs) - never the arm <paramref name="ownArm"/>.</summary>
    internal static bool SurfaceTakes(SurfaceMesh mesh, ZoneKind kind, int ownArm, int v) {
        var also = kind == ZoneKind.Butt ? ZoneKind.Thighs : kind;
        var taken = kind == ZoneKind.Skin ? mesh.Kind[v] == SurfaceSource.NoKind || ZoneDef.Touchable((ZoneKind)mesh.Kind[v]) : mesh.Kind[v] == (byte)kind || mesh.Kind[v] == (byte)also;
        return taken && (ownArm < 0 || mesh.ArmSide[v] != ownArm);
    }

    /// <summary>
    /// No spot on the surface to land on (not clicked on it; the clicked point has no surface vertex): the surface nearest
    /// <paramref name="spot"/>, of the triangles whose corners <paramref name="takes"/> - and of those about as near
    /// (SurfaceLayers), the nearest facing <paramref name="shoulder"/> (a garment's outside, not its lining; the near side of
    /// a thin part; a sheet faces either way). Only the patches whose ball comes near the spot are worked out (a triangle
    /// costs about 50 ns: all of them would be milliseconds).
    /// </summary>
    private unsafe bool SurfaceClosest(SkinCloud.SurfaceLanding scratch, Body body, hkaPose* pose, SkinCloud cloud, Vector3 spot, Vector3 shoulder, Func<int, bool> takes,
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
                if(!float.IsFinite(middle.X) || bone >= cloud.BoneNames.Count || !skinNow.SkinBoneNow(body, pose, cloud, bone, out var m)) continue;
                var grow = MathF.Max(new Vector3(m.M11, m.M12, m.M13).Length(), MathF.Max(new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length()));
                if(Vector3.Distance(Vector3.Transform(middle, m), spot) > radius * grow + SurfaceLandNear) continue;
                (verts, tris) = (mesh.PatchVerts[p], mesh.PatchTris[p]);
            }
            foreach(var v in verts) {
                if(scratch.VertexRound[v] == round) continue;
                scratch.VertexRound[v] = round;
                // (a vertex not taken or not found: NaN, so no triangle of it is ever the nearest)
                scratch.Now[v] = takes(v) && SurfaceVertexNow(body, pose, cloud, mesh, v, out var at, out _) ? at : new Vector3(float.NaN);
            }
            scratch.AddTris(tris);
        }
        var near = new ReadOnlySpan<int>(scratch.Tris, 0, scratch.TriCount);
        var now = scratch.Now;
        var corners = mesh.Tri;
        if(!mesh.Closest(spot, near, now, null, out tri, out bary, out var nearest)) return false;
        bool Facing(int t) {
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
    /// facing as drawn now (target's model space); and the surface round it into the hand's Contact, so the palm and fingers find it as they find the points. False when the
    /// surface it landed on isn't the skin's any more (dropped, built again: it lands again). <paramref name="spotOnly"/>:
    /// the Contact's left as it is (while landing: it's filled once, after - or the hand rests: HandSolve.Rests).</summary>
    internal unsafe bool SurfaceAnchorNow(HandSolve solve, out Vector3 spot, out Vector3 facing, bool spotOnly = false) {
        using var timing = perf.Time("hands: skin under hand");
        var (hold, contact) = (solve.Hold, solve.Contact);
        spot = facing = default;
        var cloud = hold.Spot.SurfCloud;
        var mesh = hold.Spot.SurfMesh;
        var near = hold.Arm.NewArm == true && hold.Spot.SurfClose is { Length: > 30 } close ? close : hold.Spot.SurfNear;   // (the new arm finds the skin under the fingers itself)
        var signs = near == hold.Spot.SurfNear ? hold.Spot.SurfNearSign : hold.Spot.SurfCloseSign;
        if(cloud == null || mesh == null || near == null || signs == null || mesh != cloud.Surface) return false;
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        if(!SurfaceSpotNow(body, pose, cloud, mesh, hold.Spot.SurfTri, hold.Spot.SurfBary, hold.Spot.SurfSign, out spot, out facing)) return false;
        // (for the game checks: where it is, and where the spot clicked is)
        hold.Spot.SurfSpotNow = spot;
        hold.Spot.SurfFacingNow = facing;
        var hit = hold.Spot.ClickedHit;
        hold.Spot.SurfHitNow = hit.Mesh == mesh && SurfaceSpotNow(body, pose, cloud, mesh, hit.Tri, hit.Bary, 1, out var hitAt, out _) ? hitAt : new Vector3(float.NaN);
        if(spotOnly) return true;
        contact.Clear();
        for(var i = 0; i < near.Length; i++) {
            if(!SurfaceVertexNow(body, pose, cloud, mesh, near[i], out var at, out var normal) || normal == Vector3.Zero) continue;
            contact.Add(solve.ToMine(at), SafeNormal(solve.TurnToMine(normal * signs[i]), Vector3.UnitZ));
        }
        return contact.Points.Length >= 8;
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
        if(side is not (0 or 1) || holds.ActingNow.Hands[side] is not { } hold) return false;
        path = hold.Spot.LandedHow;
        if(hold.Spot.SurfMesh == null || !Root(hold.Actor, out var at, out var turn, out var scale)) return path.Length > 0;
        flooded = hold.Spot.SurfFlooded;
        kept = hold.Spot.SurfNear?.Length ?? 0;
        sheet = hold.Spot.SurfSheet;
        Vector3 World(Vector3 model) => at + Vector3.Transform(model * scale, turn);
        spot = World(hold.Spot.SurfSpotNow);
        facing = SafeNormal(Vector3.Transform(hold.Spot.SurfFacingNow, turn), new Vector3(float.NaN));
        if(float.IsFinite(hold.Spot.SurfHitNow.X)) clicked = World(hold.Spot.SurfHitNow);
        return true;
    }

    // ---------------------------------------------------------------- seating the hand (D8's second half)

    private const float SeatEase = 12f;     // (a second: how fast the lift follows what the skin asks for - never flickers)
    private const float SeatMost = 0.04f;   // (m, in the world: lifted no further than this)
    private const float SeatTiltFrom = 0.005f;  // (m, in the world: only a hand that would sink is tilted - in full with a sample this far inside as posed)
    private const float SeatTiltMost = 15f;  // (degrees: tilted onto the skin no further than this - the lift takes the rest)
    private const float SeatReach = 0.03f;  // (m, in the world: how far round a sample the skin's looked for - none that near: out of it)
    private const long SeatRetry = 1000;   // (ms: bones that weren't readable looked for again this often, not every frame)
    private bool seatReadout;   // (DebugSeat has been read: the samples' height as posed worked out too - five more lookups a frame)

    /// <summary>The heel of the hand and the four finger bases against the palm's middle (PalmCentre: 0.6 of the way from the
    /// wrist to the middle finger's base), in the hand's frame as PalmNormal reads it (x the way the fingers point, y the way
    /// the palm faces, z across), from the skeleton's reference pose - cached per skeleton and side. Null: not readable (tried
    /// again a second on).</summary>
    private unsafe Vector3[]? SeatOffsets(Body body, PoseView pose, int side) {
        if(pose.None || pose.Skeleton == null) return null;
        var seats = Skeletons.Of(pose).HandSeats;
        var count = pose.Skeleton->ReferencePose.Length;
        var now = Environment.TickCount64;
        if(seats[side] is { } known) {
            if(known.Offsets is not { } cached) { if(now - known.TriedAt < SeatRetry) return null; }
            else {
                // (FlipPalm turns the palm's facing round - and with it across: those two the other way, at once)
                if(known.Flipped != config.FlipPalm) {
                    for(var k = 0; k < cached.Length; k++) cached[k] = new Vector3(cached[k].X, -cached[k].Y, -cached[k].Z);
                    seats[side] = known with { Flipped = config.FlipPalm };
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
            var palm = PalmFrame.From(side == 0 ? MotionSide.Left : MotionSide.Right, wrist, middle, index, little);
            if(palm.Length > 0) {
                var along = palm.X;
                var normal = config.FlipPalm ? -palm.Y : palm.Y;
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
        seats[side] = new(offsets, config.FlipPalm, now);
        return offsets;
    }

    /// <summary>
    /// Seats a hand resting on the surface on the skin round it (its Contact, filled by SurfaceAnchorNow this
    /// frame): its palm's skin at the five samples (SeatOffsets, posed round <paramref name="palm"/> - the palm's middle on
    /// its bones - turned by <paramref name="face"/> and <paramref name="fingers"/>, as big as the hand's drawn
    /// (<paramref name="grow"/>), <paramref name="palmDepth"/> off the bones toward the skin) tilted onto the skin, then
    /// lifted along <paramref name="way"/> (its outward, not tilted) till none is inside it (HandSeat.Seat: SeatTiltMost,
    /// SeatMost at most), into hold.Spot.SeatSlope and hold.Spot.SeatLift, eased (SeatEase). Worked out from the palm as posed before
    /// it's seated: no feedback.
    /// <paramref name="unit"/>: the world's metre in the hand's model space, <paramref name="scale"/> back.
    /// </summary>
    internal unsafe void SeatHand(Contact contact, bool rests, HandHold hold, Body body, PoseView pose, int side, Vector3 palm, Vector3 face, Vector3 fingers, Vector3 way,
        float grow, float palmDepth, float unit, float scale, float dt) {
        using var timing = perf.Time("hands: seat");
        var step = 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * SeatEase);
        if(rests) { Ease(); return; }
        var offsets = SeatOffsets(body, pose, side);
        if(offsets == null || contact.Points.Length < 8) return;
        var at = contact.Points;
        var facing = contact.Facings;
        hold.Spot.SeatTo.Lift = HandSeat.Seat(at, facing, palm, face, fingers, offsets, grow, palmDepth, way, SeatReach * unit, SeatTiltMost * MathF.PI / 180, SeatMost * unit, out hold.Spot.SeatTo.Slope, SeatTiltFrom * unit);
        Ease();
        if(!seatReadout) return;
        // (for the readout: the samples as posed - tilted and lifted as far as they are now)
        HandSeat.Turned(face, fingers, hold.Spot.SeatSlope, out var faceNow, out var fingersNow);
        HandSeat.Frame(faceNow, fingersNow, out var along, out var faceTurned, out var across);
        var depths = hold.Spot.SeatDepths ??= new float[5];
        for(var k = 0; k < 5; k++)
            depths[k] = HandSeat.HeightAbove(at, facing, HandSeat.Place(palm, along, faceTurned, across, offsets[k], grow, palmDepth) + way * hold.Spot.SeatLift, SeatReach * unit) * scale * 100;
        void Ease() {
            hold.Spot.SeatLift += (hold.Spot.SeatTo.Lift - hold.Spot.SeatLift) * step;
            hold.Spot.SeatSlope += (hold.Spot.SeatTo.Slope - hold.Spot.SeatSlope) * step;
        }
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
        if(side is not (0 or 1) || holds.ActingNow.Hands[side] is not { } hold || !Root(SelfActor()?.Address ?? 0, out _, out _, out var scale)) return false;
        depths = hold.Spot.SeatDepths is { } d ? (float[])d.Clone() : null;
        lift = hold.Spot.SeatLift * scale.Y * 100;
        pitch = MathF.Asin(Math.Clamp(hold.Spot.SeatSlope.X, -1, 1)) * 180 / MathF.PI;
        roll = MathF.Asin(Math.Clamp(hold.Spot.SeatSlope.Y, -1, 1)) * 180 / MathF.PI;
        return true;
    }
}

internal sealed partial class Rig {
    // (each skeleton's hands, left and right: the five samples against the palm's middle, in the hand's own frame - along the
    // fingers, along the palm's facing, across - from the skeleton's reference pose, and FlipPalm as they're turned for; null:
    // the bones weren't there, at TriedAt)
    internal readonly record struct SeatSamples(Vector3[]? Offsets, bool Flipped, long TriedAt);
    internal readonly SeatSamples?[] HandSeats = new SeatSamples?[2];   // (SeatOffsets)
}
