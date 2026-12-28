using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace GrabbySlappy;

// The world a limp body or a loose prop falls on: the game's own collision, the triangles of it near a place. Floors, stairs, walls, tables,
// placed furniture - whatever you'd bump into yourself. Read, never written, and only when something needs it: once as it starts, and again
// when it's gone a way.
internal static unsafe class RagAround {
    private const ulong Layer = 1, Solid = 0x4000;             // (what the game's own look along it goes by, for walking)
    private static readonly HashSet<nint> had = new();
    private static readonly List<(float Far, Vector3 A, Vector3 B, Vector3 C)> found = new(1024);
    /// <summary>How the last one went: what was looked through, what was near, how many triangles.</summary>
    internal static (int Colliders, int Near, int Triangles) Last;

    internal static (Vector3 At, Vector3 Normal)? RpHits(Vector3 from, Vector3 way, float far) =>
        CardTables.CardFlat(from, way, far, out var top) && !(BGCollisionModule.RaycastMaterialFilter(from, way, out var first, far) && Vector3.Distance(from, first.Point) < Vector3.Distance(from, top)) ? (top, Vector3.UnitY) :   // (a card table's top isn't the game's own)
        BGCollisionModule.RaycastMaterialFilter(from, way, out var hit, far) ? (hit.Point, PropGhost.RpNormal(hit, way)) : null;

    internal static void Look(RagWorld world, Vector3 at, float reach) {
        if(Gather(world, at, reach)) return;
        // (some floors have no triangles we can read. Over an edge even the ray misses, and it falls on)
        if(RpHits(at + Vector3.UnitY * .3f, -Vector3.UnitY, reach + .4f) is { } under) Fight.LookRound(world, at with { Y = under.At.Y });
        else world.Clear(at, reach);
    }

    /// <param name="most">Not more triangles than that: the nearest ones.</param>
    /// <returns>Whether there was anything.</returns>
    private static bool Gather(RagWorld world, Vector3 at, float reach, int most = 1200) {
        Presence.OnThread("the map's collision");
        var module = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance() is var f && f != null ? f->BGCollisionModule : null;
        if(module == null || module->SceneManager == null || module->LoadInProgressCounter > 0) return false;
        return Gather(module->SceneManager->FirstScene, world, at, reach, most);
    }

    private static bool Gather(SceneWrapper* first, RagWorld world, Vector3 at, float reach, int most) {
        world.Clear(at, reach);
        found.Clear(); had.Clear();
        int seen = 0, near = 0;
        for(var wrapper = first; wrapper != null; wrapper = (SceneWrapper*)wrapper->Next) {
            if(wrapper->Scene == null) continue;
            for(var c = wrapper->Scene->FirstCollider; c != null; c = (Collider*)c->Next) {
                if(++seen > 60000) break;                      // (never round and round)
                if((c->VisibilityFlags & 1) == 0 || (c->LayerMask & Layer) == 0) continue;
                near += One(c, at, reach) ? 1 : 0;
            }
        }
        if(found.Count > most) { found.Sort(static (a, b) => a.Far.CompareTo(b.Far)); found.RemoveRange(most, found.Count - most); }
        foreach(var t in found) world.Add(t.A, t.B, t.C);
        Last = (seen, near, found.Count);
        return found.Count > 0;
    }

    private static bool One(Collider* c, Vector3 at, float reach) {
        switch(c->GetColliderType()) {
            case ColliderType.Streamed: {
                var s = (ColliderStreamed*)c;
                if(s->Header == null || s->Elements == null) return false;
                var any = false;
                for(var i = 0; i < Math.Min(s->Header->NumMeshes, 4096); i++) {
                    ref var e = ref s->Elements[i];
                    if(e.Mesh != null && e.MinX < at.X + reach && e.MaxX > at.X - reach && e.MinZ < at.Z + reach && e.MaxZ > at.Z - reach) any |= OfMesh(e.Mesh, at, reach);
                }
                return any;
            }
            case ColliderType.Mesh: return OfMesh((ColliderMesh*)c, at, reach);
            case ColliderType.Box: { var b = (ColliderBox*)c; return Near(b->Translation, b->Scale, at, reach) && Passes(c) && Box(Whole(b->World), at, reach); }
            case ColliderType.Cylinder: { var b = (ColliderCylinder*)c; return Near(b->Translation, b->Scale, at, reach) && Passes(c) && Cylinder(Whole(b->World), at, reach); }
            case ColliderType.Sphere: { var b = (ColliderSphere*)c; return Near(b->Translation, b->Scale, at, reach) && Passes(c) && Sphere(b->Translation, b->Scale.X, at, reach); }
            default: return false;                             // (planes: zone lines and the like, nothing to lie on)
        }
    }
    private static Matrix4x4 Whole(in FFXIVClientStructs.FFXIV.Common.Component.BGCollision.Math.Matrix4x3 m) => new(m.M11, m.M12, m.M13, 0, m.M21, m.M22, m.M23, 0, m.M31, m.M32, m.M33, 0, m.M41, m.M42, m.M43, 1);
    private static bool Passes(Collider* c) => (c->ObjectMaterialValue & Solid) != 0 || (c->ObjectMaterialMask & Solid) == 0;
    private static bool Near(Vector3 middle, Vector3 half, Vector3 at, float reach) => (middle - at).LengthSquared() < MathF.Pow(half.Length() + reach, 2);

    private static bool OfMesh(ColliderMesh* m, Vector3 at, float reach) {
        if(!m->Loaded || m->MeshIsSimple || m->Mesh == null || !had.Add((nint)m)) return false;
        ref var box = ref m->WorldBoundingBox;
        if(box.Min.X > at.X + reach || box.Max.X < at.X - reach || box.Min.Y > at.Y + reach || box.Max.Y < at.Y - reach || box.Min.Z > at.Z + reach || box.Max.Z < at.Z - reach) return false;
        var root = ((MeshPCB*)m->Mesh)->RootNode;
        if(root == null) return false;
        // the place, in the mesh's own axes: a ball round it, as big as the least it's scaled by makes it
        var world = Whole(m->World);
        if(!Matrix4x4.Invert(world, out var back)) return false;
        var smallest = MathF.Min(new Vector3(world.M11, world.M12, world.M13).Length(), MathF.Min(new Vector3(world.M21, world.M22, world.M23).Length(), new Vector3(world.M31, world.M32, world.M33).Length()));
        if(!(smallest > 1e-4f)) return false;
        var before = found.Count; var nodes = 0;
        Node(root, world, Vector3.Transform(at, back), reach / smallest, at, reach, m->Collider.ObjectMaterialValue, m->Collider.ObjectMaterialMask, ref nodes, 0);
        return found.Count > before;
    }
    private static void Node(MeshPCB.FileNode* n, in Matrix4x4 world, Vector3 local, float far, Vector3 at, float reach, ulong value, ulong mask, ref int nodes, int deep) {
        if(n == null || deep > 40 || ++nodes > 20000) return;
        ref var b = ref n->LocalBounds;
        if((Vector3.Clamp(local, b.Min, b.Max) - local).LengthSquared() > far * far) return;
        if(n->NumPrims > 0) {
            var v = stackalloc Vector3[256]; Span<bool> there = stackalloc bool[256]; there.Clear();
            Vector3 low = at - new Vector3(reach), high = at + new Vector3(reach);
            foreach(ref var p in n->Primitives) {
                if((((p.Material & ~mask) | value) & Solid) == 0) continue;
                for(var i = 0; i < 3; i++) { var k = i == 0 ? p.V1 : i == 1 ? p.V2 : p.V3; if(!there[k]) { there[k] = true; v[k] = Vector3.Transform(n->Vertex(k), world); } }
                // (mirrored: its triangles go round the other way, and would face into the ground)
                if(world.GetDeterminant() < 0) Put(v[p.V1], v[p.V3], v[p.V2], low, high, at); else Put(v[p.V1], v[p.V2], v[p.V3], low, high, at);
            }
        }
        Node(n->Child1, world, local, far, at, reach, value, mask, ref nodes, deep + 1);
        Node(n->Child2, world, local, far, at, reach, value, mask, ref nodes, deep + 1);
    }

    private static void Put(Vector3 a, Vector3 b, Vector3 c, Vector3 low, Vector3 high, Vector3 at) {
        Vector3 least = Vector3.Min(a, Vector3.Min(b, c)), most = Vector3.Max(a, Vector3.Max(b, c));
        if(least.X > high.X || most.X < low.X || least.Y > high.Y || most.Y < low.Y || least.Z > high.Z || most.Z < low.Z) return;
        if(!float.IsFinite(least.X + least.Y + least.Z + most.X + most.Y + most.Z)) return;
        found.Add(((Vector3.Clamp(at, least, most) - at).LengthSquared(), a, b, c));
    }

    // ---- what isn't a mesh: made one. (Each a unit thing, -1 to 1, wherever its own axes put it)
    private static bool Box(in Matrix4x4 m, Vector3 at, float reach) {
        Span<Vector3> p = stackalloc Vector3[8];
        for(var i = 0; i < 8; i++) p[i] = Vector3.Transform(new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1), m);
        ReadOnlySpan<byte> q = stackalloc byte[] { 0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5 };
        Vector3 low = at - new Vector3(reach), high = at + new Vector3(reach), mid = (p[0] + p[7]) / 2; var before = found.Count;
        for(var f = 0; f < 24; f += 4) { Out(p[q[f]], p[q[f + 1]], p[q[f + 2]], mid, low, high, at); Out(p[q[f]], p[q[f + 2]], p[q[f + 3]], mid, low, high, at); }
        return found.Count > before;
    }
    private static bool Cylinder(in Matrix4x4 m, Vector3 at, float reach) {
        const int sides = 12;
        Vector3 low = at - new Vector3(reach), high = at + new Vector3(reach), mid = Vector3.Transform(Vector3.Zero, m), top = Vector3.Transform(Vector3.UnitY, m), foot = Vector3.Transform(-Vector3.UnitY, m); var before = found.Count;
        Vector3 On(int i, float y, in Matrix4x4 w) { var a = i * MathF.Tau / sides; return Vector3.Transform(new Vector3(MathF.Cos(a), y, MathF.Sin(a)), w); }
        for(var i = 0; i < sides; i++) {
            Vector3 a = On(i, -1, m), b = On(i + 1, -1, m), c = On(i, 1, m), d = On(i + 1, 1, m);
            Out(a, b, c, mid, low, high, at); Out(b, d, c, mid, low, high, at); Out(top, c, d, mid, low, high, at); Out(foot, a, b, mid, low, high, at);
        }
        return found.Count > before;
    }
    private static bool Sphere(Vector3 mid, float r, Vector3 at, float reach) {
        const int round = 10, rows = 6;
        Vector3 low = at - new Vector3(reach), high = at + new Vector3(reach); var before = found.Count;
        Vector3 On(int i, int k) { float a = i * MathF.Tau / round, b = k * MathF.PI / rows; return mid + new Vector3(MathF.Sin(b) * MathF.Cos(a), MathF.Cos(b), MathF.Sin(b) * MathF.Sin(a)) * r; }
        for(var i = 0; i < round; i++) for(var k = 0; k < rows; k++) { Out(On(i, k), On(i + 1, k), On(i, k + 1), mid, low, high, at); Out(On(i + 1, k), On(i + 1, k + 1), On(i, k + 1), mid, low, high, at); }
        return found.Count > before;
    }
    /// <summary>A side of something solid: turned to face out of it.</summary>
    private static void Out(Vector3 a, Vector3 b, Vector3 c, Vector3 mid, Vector3 low, Vector3 high, Vector3 at) {
        if(Vector3.Dot(Vector3.Cross(b - a, c - a), a - mid) < 0) (b, c) = (c, b);
        Put(a, b, c, low, high, at);
    }

    /// <summary>Whether the game's triangles face the way their corners go round, or the other: seen by one it has under someone's feet.</summary>
    internal static bool? Turned;
    internal static void Learn(Vector3 at) {
        if(Turned != null || !BGCollisionModule.RaycastMaterialFilter(at + Vector3.UnitY, -Vector3.UnitY, out var hit, 4f)) return;
        var n = Vector3.Cross(hit.V2 - hit.V1, hit.V3 - hit.V1);
        if(MathF.Abs(n.Y) > 1e-6f) Turned = n.Y < 0;
    }
}
