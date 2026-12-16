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
        public int ShaftFrom;  // (which of its sticks are its shaft's: from this one on)
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, CollideShape> collideShapes = new();
    private bool collideMeasuredNow;

    // (where a body's skin wasn't measured - no skin read yet: each stick from one bone to another, this thick)
    private static readonly (string A, string B, float R)[] CollideSticks = {
        ("j_kosi", "j_sebo_b", 0.09f), ("j_sebo_b", "j_kubi", 0.1f),
        ("j_asi_a_l", "j_asi_b_l", 0.065f), ("j_asi_a_r", "j_asi_b_r", 0.065f),
        ("j_asi_b_l", "j_asi_d_l", 0.045f), ("j_asi_b_r", "j_asi_d_r", 0.045f),
    };

    /// <summary>One measured piece of a body: a rounded stick from a point by one bone to a point by another (each in its
    /// bone's own space, at rest), as thick at each end as the skin round it stands off it - or a ball (both ends one).</summary>
    private sealed class CollidePart {
        public string BoneA = string.Empty, BoneB = string.Empty;
        public Vector3 LocalA, LocalB;
        public float RA, RB;
        public string What = string.Empty;
    }
    private readonly Dictionary<SkinCloud, List<CollidePart>> collideParts = new();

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
                var rings = a == b ? 1 : 3;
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

    /// <summary>(UI) one body's pieces as drawn: each measured piece carried by its bones as they are now, grown as each
    /// is drawn against how it rests (Customize+, the body's sliders); the head; and its shaft, joint to joint.</summary>
    private unsafe void CollideShapeOf(nint who) {
        var pose = Pose(who, out _);
        if(pose == null || pose->Skeleton == null) { collideShapes.TryRemove(who, out _); return; }
        var body = HandBody(who);
        // (its skin, read once per look - asked for here, measured when it's there: one body a frame at the most)
        RequestSkin(who);
        List<CollidePart>? parts = null;
        if(skins.TryGetValue(who, out var cloud) && cloud.Done && !collideParts.TryGetValue(cloud, out parts) && !collideMeasuredNow) {
            collideMeasuredNow = true;
            if(collideParts.Count > 48) collideParts.Clear();
            collideParts[cloud] = parts = CollideMeasure(cloud);
        }
        var sticks = new List<(Vector3, Vector3, float, float)>(24);
        if(parts != null && parts.Count > 0 && cloud != null) {
            bool End(string bone, Vector3 local, float r, out Vector3 at, out float thick) {
                at = default; thick = r;
                if(!CurrentTransform(who, body, bone, out var boneAt, out var turn, out var scale)) return false;
                var grow = Vector3.One;
                if(cloud.Rest.TryGetValue(bone, out var rest))
                    grow = new Vector3(Math.Clamp(MathF.Abs(scale.X) / MathF.Max(MathF.Abs(rest.Scale.X), 0.05f), 0.3f, 4f), Math.Clamp(MathF.Abs(scale.Y) / MathF.Max(MathF.Abs(rest.Scale.Y), 0.05f), 0.3f, 4f),
                        Math.Clamp(MathF.Abs(scale.Z) / MathF.Max(MathF.Abs(rest.Scale.Z), 0.05f), 0.3f, 4f));
                at = boneAt + Vector3.Transform(local * grow, turn);
                thick = r * Mean(grow);
                return float.IsFinite(at.X + at.Y + at.Z + thick);
            }
            foreach(var p in parts)
                if(End(p.BoneA, p.LocalA, p.RA, out var a, out var ra) && End(p.BoneB, p.LocalB, p.RB, out var b, out var rb)) sticks.Add((a, b, ra, rb));
        } else {
            foreach(var (a, b, usual) in CollideSticks)
                if(CurrentTransform(who, body, a, out var pa, out _, out _) && CurrentTransform(who, body, b, out var pb, out _, out _)) sticks.Add((pa, pb, usual, usual));
        }
        // (the head: a ball above its bone)
        if(CurrentTransform(who, body, "j_kao", out var head, out var headTurn, out var headScale)) {
            var top = head + Vector3.Transform(Vector3.UnitY * 0.07f, Quaternion.Identity);
            sticks.Add((top, top, 0.095f * Math.Clamp(Mean(headScale), 0.5f, 2f), 0.095f * Math.Clamp(Mean(headScale), 0.5f, 2f)));
        }
        // (its shaft: as thick as its model was measured, grown as its middle's drawn - and, shown, a stick from joint to
        // joint of it: another's shaft bends off it too)
        var shaft = 0f;
        if(MeasuredRadius(who) is var r0 and > 0.002f && CurrentTransform(who, body, ErectBones[2], out _, out _, out var ms)) {
            var across = (MathF.Abs(ms.X) + MathF.Abs(ms.Y) + MathF.Abs(ms.Z) - MathF.Max(MathF.Abs(ms.X), MathF.Max(MathF.Abs(ms.Y), MathF.Abs(ms.Z)))) / 2f;
            if(float.IsFinite(across)) shaft = r0 * Math.Clamp(across, 0.3f, 5f);
        }
        var shaftFrom = sticks.Count;
        if(shaft > 0f && PenisShown(who) == true && PenisModeOf(who) == PenisErect) {
            var was = Vector3.Zero;
            var any = false;
            for(var k = 0; k < ErectBones.Length; k++) {
                if(!CurrentTransform(who, body, ErectBones[k], out var at, out _, out _)) break;
                if(any) sticks.Add((was, at, shaft, shaft));
                // (past the last joint: the tip)
                if(k == ErectBones.Length - 1 && any && Vector3.Distance(was, at) > 1e-4f) sticks.Add((at, at + Vector3.Normalize(at - was) * 0.03f, shaft, shaft * 0.9f));
                was = at; any = true;
            }
        }
        collideShapes[who] = new CollideShape { Sticks = sticks.ToArray(), ShaftR = shaft, ShaftFrom = shaftFrom };
    }

    private static float Mean(Vector3 v) => (MathF.Abs(v.X) + MathF.Abs(v.Y) + MathF.Abs(v.Z)) / 3f;

    /// <summary>A body's skin measured, at rest, into pieces that follow it:
    /// - each breast and each buttock (the skin their own bones carry): a ball round its middle;
    /// - the trunk, lower and upper, each side of it its own stick (a trunk's wider than it's deep - one stick round all
    ///   of it stood well out in front and behind); each thigh, each shin: a stick;
    /// each stick put where its skin's middle is (not on the bone - the spine's at the back of a body, not its middle),
    /// each end as thick as most of the skin round that half stands off it. Arms, hands, hair, ears, tails left out.</summary>
    private List<CollidePart> CollideMeasure(SkinCloud cloud) {
        var parts = new List<CollidePart>();
        var names = cloud.BoneNames;
        // (what each bone's skin is)
        const int Skip = -1, Trunk = 0, LegL = 1, LegR = 2, BreastL = 3, BreastR = 4, ButtL = 5, ButtR = 6;
        var kind = new int[names.Count];
        for(var b = 0; b < kind.Length; b++) {
            var n = names[b];
            bool left = n.EndsWith("_l", StringComparison.Ordinal), right = n.EndsWith("_r", StringComparison.Ordinal);
            if(n.Contains("ude") || n.Contains("_te_") || n.Contains("yubi") || n.Contains("sako") || n.Contains("kata") || n.Contains("kami") || n.Contains("sippo") || n.Contains("mimi") ||
               n.Contains("ochinko") || n.Contains("kougan") || n.StartsWith("j_f_", StringComparison.Ordinal) || n.Contains("kao") || n.Contains("ago") || n.Contains("kubi")) kind[b] = Skip;
            else if(n.Contains("mune") && (left || right)) kind[b] = left ? BreastL : BreastR;
            else if(n.Contains("shiri") && (left || right)) kind[b] = left ? ButtL : ButtR;
            else if(n.Contains("asi") && (left || right)) kind[b] = left ? LegL : LegR;
            else kind[b] = Trunk;
        }
        Vector3 Local(string bone, Vector3 model) => cloud.Rest.TryGetValue(bone, out var rest) ? Vector3.Transform(model - rest.At, Quaternion.Inverse(rest.Turn)) : model;
        // ---- the balls
        var ballPoints = new List<Vector3>[4];
        for(var i = 0; i < 4; i++) ballPoints[i] = new List<Vector3>();
        // ---- the sticks: (from, to, whose skin, each side of it its own)
        var defs = new (string A, string B, int Kind, bool Sides)[] {
            ("j_kosi", "j_sebo_b", Trunk, true), ("j_sebo_b", "j_kubi", Trunk, true),
            ("j_asi_a_l", "j_asi_b_l", LegL, false), ("j_asi_b_l", "j_asi_d_l", LegL, false),
            ("j_asi_a_r", "j_asi_b_r", LegR, false), ("j_asi_b_r", "j_asi_d_r", LegR, false),
        };
        var from = new Vector3[defs.Length]; var to = new Vector3[defs.Length]; var ok = new bool[defs.Length];
        for(var i = 0; i < defs.Length; i++)
            if(cloud.Rest.TryGetValue(defs[i].A, out var ra) && cloud.Rest.TryGetValue(defs[i].B, out var rb) && Vector3.Distance(ra.At, rb.At) > 0.03f) { from[i] = ra.At; to[i] = rb.At; ok[i] = true; }
        // (per stick, per side (0: all / left, 1: right), per half: each skin point's place off the stick's line)
        var off = new List<Vector3>[defs.Length, 2, 2];
        for(var i = 0; i < defs.Length; i++) for(var s2 = 0; s2 < 2; s2++) for(var h = 0; h < 2; h++) off[i, s2, h] = new List<Vector3>();
        foreach(var v in cloud.Vertices) {
            var main = -1; var most = 0f;
            for(var k = 0; k < v.Bones.Length; k++) if(v.Weights[k] > most) { most = v.Weights[k]; main = v.Bones[k]; }
            if(main < 0 || main >= kind.Length || kind[main] == Skip) continue;
            var what = kind[main];
            // (a breast's, a buttock's: carried a good part by its own bones - wherever most of it hangs)
            var soft = -1; var softMost = 0.3f;
            for(var which = BreastL; which <= ButtR; which++) {
                var w = 0f;
                for(var k = 0; k < v.Bones.Length; k++) if(v.Bones[k] < kind.Length && kind[v.Bones[k]] == which) w += v.Weights[k];
                if(w > softMost) { softMost = w; soft = which; }
            }
            if(soft >= 0) { ballPoints[soft - BreastL].Add(v.Rest); continue; }
            if(what >= BreastL) what = Trunk;
            var best = -1; var bestFar = 0.35f; var bestT = 0f; var bestOff = Vector3.Zero;
            for(var i = 0; i < defs.Length; i++) {
                if(!ok[i] || defs[i].Kind != what) continue;
                var ab = to[i] - from[i];
                var t = Math.Clamp(Vector3.Dot(v.Rest - from[i], ab) / ab.LengthSquared(), -0.15f, 1.15f);
                var away = v.Rest - (from[i] + ab * t);
                if(away.Length() < bestFar) { bestFar = away.Length(); best = i; bestT = t; bestOff = away; }
            }
            if(best < 0) continue;
            var side = defs[best].Sides && bestOff.X < 0f ? 1 : 0;
            off[best, side, bestT < 0.5f ? 0 : 1].Add(bestOff);
        }
        string[] ballBones = { "j_mune_l", "j_mune_r", "iv_shiri_l", "iv_shiri_r" };
        string[] ballNames = { "breast", "breast", "buttock", "buttock" };
        for(var i = 0; i < 4; i++) {
            var pts = ballPoints[i];
            if(pts.Count < 12 || !cloud.Rest.ContainsKey(ballBones[i])) continue;
            var mid = Vector3.Zero;
            foreach(var p in pts) mid += p;
            mid /= pts.Count;
            var far = new List<float>(pts.Count);
            foreach(var p in pts) far.Add(Vector3.Distance(p, mid));
            far.Sort();
            var r = far[far.Count * 4 / 5];
            if(r is < 0.02f or > 0.3f) continue;
            var local = Local(ballBones[i], mid);
            parts.Add(new CollidePart { BoneA = ballBones[i], BoneB = ballBones[i], LocalA = local, LocalB = local, RA = r, RB = r, What = ballNames[i] });
        }
        for(var i = 0; i < defs.Length; i++) {
            if(!ok[i]) continue;
            for(var side = 0; side < (defs[i].Sides ? 2 : 1); side++) {
                var ends = new Vector3[2]; var thick = new float[2]; var good = true;
                for(var h = 0; h < 2 && good; h++) {
                    var list = off[i, side, h];
                    if(list.Count < 10) { good = false; break; }
                    var mid = Vector3.Zero;
                    foreach(var o in list) mid += o;
                    mid /= list.Count;
                    var far = new List<float>(list.Count);
                    foreach(var o in list) far.Add(Vector3.Distance(o, mid));
                    far.Sort();
                    thick[h] = far[far.Count * 7 / 10];
                    ends[h] = (h == 0 ? from[i] : to[i]) + mid;
                    if(thick[h] is < 0.012f or > 0.25f) good = false;
                }
                if(!good) continue;
                parts.Add(new CollidePart { BoneA = defs[i].A, BoneB = defs[i].B, LocalA = Local(defs[i].A, ends[0]), LocalB = Local(defs[i].B, ends[1]), RA = thick[0], RB = thick[1],
                    What = defs[i].Kind == Trunk ? (i == 0 ? "belly" : "chest") : (i is 2 or 4 ? "thigh" : "shin") });
            }
        }
        if(LoggingOn) {
            var text = new System.Text.StringBuilder();
            foreach(var p in parts) text.Append(FormattableString.Invariant($" {p.What} {p.RA * 100:0.0}/{p.RB * 100:0.0}"));
            Log.Warning($"[collide] a body measured ({cloud.Vertices.Count} skin points, {parts.Count} pieces, cm thick):{text}");
        }
        return parts;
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
                if(softObstacles.Count < 96) softObstacles.Add((ma, mb, ra * grow, rb * grow));
            }
        }
    }
}
