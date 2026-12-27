using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace GrabbySlappy;

// What's round someone about to fall: the ground at a few places, a wall if there's one. A handful of looks along the game's own collision,
// once as they go down - not every frame.
internal sealed partial class Fight {
    /// <param name="reach">How far round them (metres).</param>
    internal static void LookRound(RagWorld world, Vector3 at, float reach = 2.4f) {
        world.Clear(at);
        const int n = 5;
        Span<Vector3> p = stackalloc Vector3[n * n];
        for(var z = 0; z < n; z++) for(var x = 0; x < n; x++) {
            var here = at + new Vector3((x / (n - 1f) - .5f) * 2 * reach, 0, (z / (n - 1f) - .5f) * 2 * reach);
            // (a step up or down: as it is. A drop, a high top: level on)
            var y = BGCollisionModule.RaycastMaterialFilter(here + Vector3.UnitY * 1.1f, -Vector3.UnitY, out var hit, 2.2f) && MathF.Abs(hit.Point.Y - at.Y) < .6f ? hit.Point.Y : at.Y;
            p[z * n + x] = here with { Y = y };
        }
        for(var z = 0; z < n - 1; z++) for(var x = 0; x < n - 1; x++) {
            Vector3 a = p[z * n + x], b = p[z * n + x + 1], c = p[(z + 1) * n + x], d = p[(z + 1) * n + x + 1];
            world.Add(a, c, b); world.Add(b, c, d);
        }
        // (walls: where something's in the way at the height of a waist)
        for(var i = 0; i < 8; i++) {
            var way = Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(Vector3.UnitY, i * MathF.PI / 4));
            if(!BGCollisionModule.RaycastMaterialFilter(at + Vector3.UnitY * .9f, way, out var wall, reach)) continue;
            Vector3 a = wall.V1 - wall.V2, b = wall.V3 - wall.V2; var normal = Vector3.Cross(a, b);
            if(normal.LengthSquared() < 1e-9f) continue;
            normal = Vector3.Normalize(normal); if(Vector3.Dot(normal, way) > 0) normal = -normal;
            if(MathF.Abs(normal.Y) > .5f) continue;
            var flat = Vector3.Normalize(normal with { Y = 0 }); var side = new Vector3(flat.Z, 0, -flat.X) * 1.1f; var foot = wall.Point with { Y = at.Y - .3f };
            world.Add(foot - side, foot + side, foot + side + Vector3.UnitY * 2.4f); world.Add(foot - side, foot + side + Vector3.UnitY * 2.4f, foot - side + Vector3.UnitY * 2.4f);
        }
    }
}
