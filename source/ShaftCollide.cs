using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A shaft in nobody bends off the bodies it meets, instead of going through them: everyone near stood in for by a few
// rounded sticks (the trunk, the upper and lower legs, the head), and the shaft's own swing (PenisSoft.cs) kept out of
// them - hard or soft, its physics on or not. Not off whoever it's in a DPS or a stroke with: that has it.
// How thick each stick is: measured, once per body, off its own skin as its models have it at rest - each end of each
// stick its own - then grown each frame as that bone is drawn (Customize+, the body's sliders). Where the sticks are:
// the bones as drawn (after Customize+ & co), looked at every frame by the UI - a frame old by the bone update, which
// bodies standing about don't show. The shaft: as thick as its own model was measured, as drawn. Each screen works it
// out by itself; nothing's measured every frame.
public sealed partial class Plugin {
    private volatile nint[] collideBodies = Array.Empty<nint>();   // (who's near enough to bump into - the UI's, read by the bone update)
    private const float CollideNear = 4f;        // (m from you: looked at)
    private const float CollideReach = 0.9f;     // (m from a shaft's base: bumped into)
    private const int CollideMost = 10;

    private sealed class CollideShape {
        public (Vector3 A, Vector3 B, float RA, float RB)[] Sticks = Array.Empty<(Vector3, Vector3, float, float)>();   // (its own model space, as drawn)
        public float ShaftR;   // (its shaft, half across - model; 0: not known)
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, CollideShape> collideShapes = new();
    // (a body's skin measured: each stick's two ends, at rest - model units; not a number: not measured, the usual)
    private readonly Dictionary<SkinCloud, float[]> collideMeasured = new();
    private bool collideMeasuredNow;

    // (each stick: from one bone to another, and how thick where a body's skin wasn't measured)
    private static readonly (string A, string B, float R)[] CollideSticks = {
        ("j_kosi", "j_sebo_b", 0.105f), ("j_sebo_b", "j_kubi", 0.115f),
        ("j_asi_a_l", "j_asi_b_l", 0.068f), ("j_asi_a_r", "j_asi_b_r", 0.068f),
        ("j_asi_b_l", "j_asi_c_l", 0.045f), ("j_asi_b_r", "j_asi_c_r", 0.045f),
        ("j_kao", "j_kao", 0.095f),
    };

    /// <summary>(Every frame, UI) the characters near you - players, your copy, the actors posed in GPose - and each
    /// one's sticks as it's drawn now.</summary>
    private void UpdateCollideBodies() {
        if(!config.Enabled || !config.PenisCollides || Objects.LocalPlayer is not { } self) {
            if(collideBodies.Length > 0) collideBodies = Array.Empty<nint>();
            if(!collideShapes.IsEmpty) collideShapes.Clear();
            return;
        }
        var near = new List<(nint Who, float Far)>();
        foreach(var obj in Objects) {
            if(obj is not ICharacter || obj.Address == 0) continue;
            var isCopy = obj.Address == testClone;
            if(!isCopy && obj is not IPlayerCharacter && !(Client.IsGPosing && obj.ObjectIndex >= 200)) continue;
            var far = Vector3.Distance(obj.Position, self.Position);
            if(far <= CollideNear) near.Add((obj.Address, far));
        }
        near.Sort((a, b) => a.Far.CompareTo(b.Far));
        if(near.Count > CollideMost) near.RemoveRange(CollideMost, near.Count - CollideMost);
        var list = new nint[near.Count];
        for(var i = 0; i < list.Length; i++) list[i] = near[i].Who;
        var same = list.Length == collideBodies.Length;
        for(var i = 0; same && i < list.Length; i++) same = list[i] == collideBodies[i];
        if(!same) collideBodies = list;
        // (nobody near but you: nothing to bump into, nothing looked at)
        if(list.Length < 2 && !collideShown) { if(!collideShapes.IsEmpty) collideShapes.Clear(); return; }
        collideMeasuredNow = false;
        foreach(var who in list) {
            try { CollideShapeOf(who); } catch(Exception ex) { if(LoggingOn) Log.Warning($"[collide] {ex.Message}"); }
        }
        if(collideShapes.Count > list.Length) foreach(var key in collideShapes.Keys) if(Array.IndexOf(list, key) < 0) collideShapes.TryRemove(key, out _);
        if(collideShown) DrawCollideShapes();
    }

    internal bool collideShown;   // (the dev's: the sticks drawn over the game)

    /// <summary>(The dev's view) every body's sticks drawn where the shafts take them to be: each one's line, and rings
    /// round it as thick as it is there.</summary>
    private void DrawCollideShapes() {
        var draw = ImGui.GetBackgroundDrawList();
        var n = 0;
        foreach(var (who, shape) in collideShapes) {
            if(!ObjectAlive(who) || !Root(who, out var rootAt, out var rootTurn, out var rootScale)) continue;
            var colour = (n++ % 3) switch { 0 => 0xFF40E0FFu, 1 => 0xFFFF9040u, _ => 0xFF60FF60u };
            Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
            var size = MathF.Max(rootScale.Y, 0.01f);
            foreach(var (a, b, ra, rb) in shape.Sticks) {
                Vector3 wa = World(a), wb = World(b);
                if(GameGui.WorldToScreen(wa, out var sa) && GameGui.WorldToScreen(wb, out var sb)) draw.AddLine(sa, sb, colour, 1.5f);
                var rings = a == b ? 1 : 5;
                for(var i = 0; i < rings; i++) {
                    var t = rings == 1 ? 0f : i / (rings - 1f);
                    var at = Vector3.Lerp(wa, wb, t);
                    var r = (ra + (rb - ra) * t) * size;
                    // (how big that is on the screen: a point that far above it)
                    if(!GameGui.WorldToScreen(at, out var centre) || !GameGui.WorldToScreen(at + Vector3.UnitY * r, out var edge)) continue;
                    var pixels = Vector2.Distance(centre, edge);
                    if(pixels is > 1f and < 2000f) draw.AddCircle(centre, pixels, colour, 28, 1.2f);
                }
            }
            if(shape.ShaftR > 0f && GameGui.WorldToScreen(rootAt + Vector3.UnitY * (1.9f * size), out var label))
                draw.AddText(label, colour, FormattableString.Invariant($"shaft {shape.ShaftR * size * 200:0.0} cm"));
        }
    }

    /// <summary>(UI) one body's sticks as drawn: where its bones are, how thick its skin was measured there - grown as
    /// each bone is drawn against how it rests.</summary>
    private unsafe void CollideShapeOf(nint who) {
        var pose = Pose(who, out _);
        if(pose == null || pose->Skeleton == null) { collideShapes.TryRemove(who, out _); return; }
        var body = HandBody(who);
        // (its skin, read once per look - asked for here, measured when it's there: one body a frame at the most)
        RequestSkin(who);
        float[]? measured = null;
        SkinCloud? cloud = null;
        if(skins.TryGetValue(who, out cloud) && cloud.Done && !collideMeasured.TryGetValue(cloud, out measured) && !collideMeasuredNow) {
            collideMeasuredNow = true;
            if(collideMeasured.Count > 48) collideMeasured.Clear();
            collideMeasured[cloud] = measured = CollideMeasure(cloud);
        }
        var sticks = new (Vector3, Vector3, float, float)[CollideSticks.Length];
        var n = 0;
        for(var i = 0; i < CollideSticks.Length; i++) {
            var (a, b, usual) = CollideSticks[i];
            if(!CurrentTransform(who, body, a, out var pa, out _, out var sa) || !CurrentTransform(who, body, b, out var pb, out _, out var sb)) continue;
            float ra = usual, rb = usual;
            if(measured != null && cloud != null) {
                // (as that bone's drawn against how it rests: Customize+ and the like grow it - and its skin with it)
                float Grown(string bone, Vector3 now) => cloud.Rest.TryGetValue(bone, out var rest) && Mean(rest.Scale) > 0.05f ? Math.Clamp(Mean(now) / Mean(rest.Scale), 0.3f, 4f) : 1f;
                if(float.IsFinite(measured[i * 2])) ra = measured[i * 2] * Grown(a, sa);
                if(float.IsFinite(measured[i * 2 + 1])) rb = measured[i * 2 + 1] * Grown(b, sb);
            }
            if(a == b) pb = pa = pa + Vector3.UnitY * 0.07f;   // (the head: a ball above its bone)
            sticks[n++] = (pa, pb, ra, rb);
        }
        if(n < sticks.Length) Array.Resize(ref sticks, n);
        // (its shaft: as thick as its model was measured, grown as its middle's drawn)
        var shaft = 0f;
        if(MeasuredRadius(who) is var r and > 0.002f && CurrentTransform(who, body, ErectBones[2], out _, out _, out var ms)) {
            var across = (MathF.Abs(ms.X) + MathF.Abs(ms.Y) + MathF.Abs(ms.Z) - MathF.Max(MathF.Abs(ms.X), MathF.Max(MathF.Abs(ms.Y), MathF.Abs(ms.Z)))) / 2f;
            if(float.IsFinite(across)) shaft = r * Math.Clamp(across, 0.3f, 5f);
        }
        collideShapes[who] = new CollideShape { Sticks = sticks, ShaftR = shaft };
    }

    private static float Mean(Vector3 v) => (MathF.Abs(v.X) + MathF.Abs(v.Y) + MathF.Abs(v.Z)) / 3f;

    /// <summary>A body's skin measured, at rest: for each stick, how far the skin round each of its halves stands off its
    /// line - most of it (three quarters of the points), so a fold or a stray point doesn't decide. Arms, hands, hair,
    /// ears and tails left out; each skin point counted for the stick it's nearest.</summary>
    private float[] CollideMeasure(SkinCloud cloud) {
        var result = new float[CollideSticks.Length * 2];
        Array.Fill(result, float.NaN);
        var from = new Vector3[CollideSticks.Length];
        var to = new Vector3[CollideSticks.Length];
        var ok = new bool[CollideSticks.Length];
        for(var i = 0; i < CollideSticks.Length; i++) {
            var (a, b, _) = CollideSticks[i];
            if(a == b) continue;   // (the head: a ball, as usual)
            if(cloud.Rest.TryGetValue(a, out var ra) && cloud.Rest.TryGetValue(b, out var rb) && Vector3.Distance(ra.At, rb.At) > 0.02f) { from[i] = ra.At; to[i] = rb.At; ok[i] = true; }
        }
        // (the bones whose skin isn't the trunk's or the legs')
        var skip = new bool[cloud.BoneNames.Count];
        for(var b = 0; b < skip.Length; b++) {
            var name = cloud.BoneNames[b];
            skip[b] = name.Contains("ude") || name.Contains("_te_") || name.Contains("yubi") || name.Contains("sako") || name.Contains("kata") || name.Contains("kami") ||
                name.Contains("sippo") || name.Contains("mimi") || name.Contains("ochinko") || name.Contains("kougan") || name.StartsWith("j_f_") || name.Contains("kao") || name.Contains("ago");
        }
        var lists = new List<float>[CollideSticks.Length * 2];
        for(var i = 0; i < lists.Length; i++) lists[i] = new List<float>();
        foreach(var v in cloud.Vertices) {
            var main = -1; var most = 0f;
            for(var k = 0; k < v.Bones.Length; k++) if(v.Weights[k] > most) { most = v.Weights[k]; main = v.Bones[k]; }
            if(main < 0 || main >= skip.Length || skip[main]) continue;
            var best = -1; var bestOff = 0.3f; var bestT = 0f;
            for(var i = 0; i < CollideSticks.Length; i++) {
                if(!ok[i]) continue;
                var ab = to[i] - from[i];
                var t = Vector3.Dot(v.Rest - from[i], ab) / ab.LengthSquared();
                if(t < 0.05f || t > 0.95f) continue;
                var off = Vector3.Distance(v.Rest, from[i] + ab * t);
                if(off < bestOff) { bestOff = off; best = i; bestT = t; }
            }
            if(best >= 0) lists[best * 2 + (bestT < 0.5f ? 0 : 1)].Add(bestOff);
        }
        for(var i = 0; i < lists.Length; i++) {
            if(lists[i].Count < 12) continue;
            lists[i].Sort();
            var r = lists[i][lists[i].Count * 3 / 4];
            if(r is > 0.015f and < 0.28f) result[i] = r;
        }
        if(LoggingOn) Log.Warning(FormattableString.Invariant($"[collide] a body measured ({cloud.Vertices.Count} skin points): trunk {result[0] * 100:0.0}/{result[1] * 100:0.0}, chest {result[2] * 100:0.0}/{result[3] * 100:0.0}, thighs {result[4] * 100:0.0}/{result[5] * 100:0.0} and {result[6] * 100:0.0}/{result[7] * 100:0.0}, shins {result[8] * 100:0.0}/{result[9] * 100:0.0} and {result[10] * 100:0.0}/{result[11] * 100:0.0} cm off their lines"));
        return result;
    }

    /// <summary>Whether anyone's near enough to this one's shaft to bump into (not itself, not who it's with).</summary>
    private bool CollideAnyNear(nint actor) {
        if(!config.PenisCollides || !Root(actor, out var at, out _, out _)) return false;
        foreach(var other in collideBodies)
            if(other != actor && other != 0 && !CollideWith(actor, other) && Root(other, out var theirs, out _, out _) && Vector3.Distance(at, theirs) < 2.2f) return true;
        return false;
    }

    /// <summary>The two are at it together - a DPS, a stroke: neither's shaft is kept off the other.</summary>
    private bool CollideWith(nint actor, nint other) {
        foreach(var (from, on, _, _) in dpsNow) if((from == actor && on == other) || (from == other && on == actor)) return true;
        foreach(var (from, on, _, _) in handStrokesNow) if((from == actor && on == other) || (from == other && on == actor)) return true;
        return false;
    }

    /// <summary>(The bone update) how thick this one's own shaft is, half across - its model's measure (0: not known, the usual).</summary>
    private float CollideShaftRadius(nint actor) => collideShapes.TryGetValue(actor, out var mine) ? mine.ShaftR : 0f;

    /// <summary>(The bone update, a shaft's swing) the others near it, as sticks in this one's own model space - added to
    /// what its swing keeps out of.</summary>
    private void CollideObstacles(nint actor, Vector3 rootAt, Quaternion toModel, float size, Vector3 baseAt) {
        if(!config.PenisCollides) return;
        var bodies = collideBodies;
        var reach = CollideReach / MathF.Max(size, 0.3f);
        foreach(var other in bodies) {
            if(other == actor || other == 0 || !collideShapes.TryGetValue(other, out var shape) || !ObjectAlive(other) || CollideWith(actor, other)) continue;
            if(!Root(other, out var theirAt, out var theirTurn, out var theirScale)) continue;
            if(Vector3.Distance(Vector3.Transform(theirAt - rootAt, toModel) / size, baseAt) > 2.4f / MathF.Max(size, 0.3f)) continue;
            var grow = MathF.Max(theirScale.Y, 0.01f) / size;
            foreach(var (a, b, ra, rb) in shape.Sticks) {
                var ma = Vector3.Transform(theirAt + Vector3.Transform(a * theirScale, theirTurn) - rootAt, toModel) / size;
                var mb = Vector3.Transform(theirAt + Vector3.Transform(b * theirScale, theirTurn) - rootAt, toModel) / size;
                if(MathF.Min(Vector3.Distance(ma, baseAt), Vector3.Distance(mb, baseAt)) > reach + Vector3.Distance(ma, mb)) continue;
                if(softObstacles.Count < 48) softObstacles.Add((ma, mb, ra * grow, rb * grow));
            }
        }
    }
}
