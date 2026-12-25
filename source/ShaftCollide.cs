using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A shaft in nobody bends off the bodies it meets, instead of going through them - hard or soft, its physics on or
// not. Not off whoever it's in a DPS or a stroke with: that has it.
// What a body is, to a shaft: its own skin, thinned out - one point for every few centimetres of it (its models read
// once per look), each carried every frame by the bones that carry the skin there, by their weights, as they're drawn
// (so Customize+, the body's sliders, a breast held, a belly swollen all show), with a ball tucked under the skin at
// each: together, the body's own shape to within a few millimetres. Arms, hands, face and hair left out. And a shown
// shaft: a stick from joint to joint, as thick as its model was measured - another's bends off it.
// Looked at by the UI every frame (a frame old to the bone update, which bodies standing about don't show); each
// screen works it out by itself. A shaft only ever looks at what's within its own length of its base.
public sealed partial class Plugin {
    private volatile nint[] collideBodies = Array.Empty<nint>();   // (who's near enough to bump into - the UI's, read by the bone update)
    private const float CollideNear = 4f;        // (m from you: looked at)
    private const float CollideReach = 0.9f;     // (m from a shaft's base: bumped into)
    private const int CollideMost = 10;

    private sealed class CollideShape {
        public (Vector3 A, Vector3 B, float RA, float RB)[] Sticks = Array.Empty<(Vector3, Vector3, float, float)>();   // (its own model space, as drawn)
        public Vector4[] Balls = Array.Empty<Vector4>();   // (its skin: each ball's middle and how big - its own model space, as drawn)
        public int BallCount;
        public Vector4[] Spare = Array.Empty<Vector4>();   // (last frame's, written over next)
        public float ShaftR;   // (its shaft, half across - model; 0: not known)
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, CollideShape> collideShapes = new();
    private bool collideMeasuredNow;

    // (where a body's skin wasn't measured - no skin read yet: each stick from one bone to another, this thick)
    private static readonly (string A, string B, float R)[] CollideSticks = {
        ("j_kosi", "j_sebo_b", 0.09f), ("j_sebo_b", "j_kubi", 0.1f),
        ("j_asi_a_l", "j_asi_b_l", 0.065f), ("j_asi_a_r", "j_asi_b_r", 0.065f),
        ("j_asi_b_l", "j_asi_d_l", 0.045f), ("j_asi_b_r", "j_asi_d_r", 0.045f),
    };

    /// <summary>A body's skin thinned out, at rest: the points, each with the bones that carry it.</summary>
    private sealed class CollideSkin {
        public int[] Bones = Array.Empty<int>();            // (the bones any point's on: into the cloud's names)
        public (int From, int Count, Vector3 Normal, int Main, float R)[] Points = Array.Empty<(int, int, Vector3, int, float)>();   // (R: the ball under it)
        public (int Bone, float Weight, Vector3 Local)[] Carried = Array.Empty<(int, float, Vector3)>();   // (each point's bones: which of Bones, how much, where against it)
    }
    private readonly Dictionary<SkinCloud, CollideSkin> collideSkins = new();
    private const float CollideCell = 0.04f, CollideBall = 0.03f;         // (m: one point for each stretch of skin this big, the ball under each)
    private const float CollideCellFine = 0.016f, CollideBallFine = 0.011f;   // (the same between the legs and over the buttocks: where a shaft lies - small enough to lie in the cleft)
    private const float CollideFineWithin = 0.23f;   // (m from between the legs: the fine part)

    // (put by for now: off for everyone, whatever's set - to be come back to)
    private static readonly bool CollideBuilt = false;
    private bool CollideOn => CollideBuilt && config.PenisCollides;

    /// <summary>(Every frame, UI) the characters near you - players, your copy, the actors posed in GPose - and each
    /// one's sticks as it's drawn now.</summary>
    private void UpdateCollideBodies() {
        if(!config.Enabled || !CollideOn || Objects.LocalPlayer is not { } self) {
            if(collideBodies.Length > 0) collideBodies = Array.Empty<nint>();
            if(!collideShapes.IsEmpty) collideShapes.Clear();
            return;
        }
        var near = new List<(nint Who, float Far, Vector3 At)>();
        foreach(var obj in Objects) {
            if(obj is not ICharacter || obj.Address == 0) continue;
            var isCopy = obj.Address == testClone;
            if(!isCopy && obj is not IPlayerCharacter && !(Client.IsGPosing && obj.ObjectIndex >= 200)) continue;
            var far = Vector3.Distance(obj.Position, self.Position);
            if(far <= CollideNear) near.Add((obj.Address, far, obj.Position));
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
        // (a body's skin is only worked out while someone else's shown shaft is near it - or the dev's view is up)
        var shafted = new bool[near.Count];
        for(var i = 0; i < near.Count; i++) shafted[i] = PenisShown(near[i].Who) == true;
        for(var i = 0; i < near.Count; i++) {
            var wanted = collideShown;
            for(var o = 0; o < near.Count && !wanted; o++) wanted = o != i && shafted[o] && Vector3.Distance(near[o].At, near[i].At) < 2.4f;
            try { CollideShapeOf(near[i].Who, wanted); } catch(Exception ex) { if(LoggingOn) Log.Warning($"[collide] {ex.Message}"); }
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
            for(var i = 0; i < Math.Min(shape.BallCount, shape.Balls.Length); i++) {
                var ball = shape.Balls[i];
                var at = World(new Vector3(ball.X, ball.Y, ball.Z));
                if(!GameGui.WorldToScreen(at, out var centre) || !GameGui.WorldToScreen(at + Vector3.UnitY * (ball.W * size), out var edge)) continue;
                var pixels = Vector2.Distance(centre, edge);
                if(pixels is > 1f and < 2000f) draw.AddCircle(centre, pixels, colour & 0x80FFFFFFu, 14, 1f);
            }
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

    /// <summary>(UI) one body as drawn: its thinned-out skin carried by its bones as they are now, a ball under each
    /// point; and its shaft, joint to joint. Its skin not read yet: a few plain sticks meanwhile.</summary>
    private unsafe void CollideShapeOf(nint who, bool wanted) {
        var pose = Pose(who, out _);
        if(pose == null || pose->Skeleton == null) { collideShapes.TryRemove(who, out _); return; }
        var body = HandBody(who);
        collideShapes.TryGetValue(who, out var before);
        // (its skin, read once per look - asked for here, thinned out when it's there: one body a frame at the most)
        RequestSkin(who);
        CollideSkin? skin = null;
        if(skins.TryGetValue(who, out var cloud) && cloud.Done && !collideSkins.TryGetValue(cloud, out skin) && !collideMeasuredNow) {
            collideMeasuredNow = true;
            if(collideSkins.Count > 48) collideSkins.Clear();
            collideSkins[cloud] = skin = CollideThin(cloud);
        }
        var sticks = new List<(Vector3, Vector3, float, float)>(8);
        var balls = before?.Spare ?? Array.Empty<Vector4>();
        var count = 0;
        if(!wanted) { }   // (no shaft near it but its own: nothing would bump into it - its skin left alone)
        else if(skin != null && skin.Points.Length > 0 && cloud != null) {
            var n = skin.Bones.Length;
            if(collideAt.Length < n) { collideAt = new Vector3[n]; collideTurn = new Quaternion[n]; collideGrow = new Vector3[n]; collideSpin = new Quaternion[n]; collideOk = new bool[n]; }
            for(var b = 0; b < n; b++) {
                var name = cloud.BoneNames[skin.Bones[b]];
                collideOk[b] = cloud.Rest.TryGetValue(name, out var rest) & CurrentTransform(who, body, name, out collideAt[b], out collideTurn[b], out var sc);
                if(!collideOk[b]) continue;
                collideGrow[b] = new Vector3(sc.X / MathF.Max(rest.Scale.X, 1e-4f), sc.Y / MathF.Max(rest.Scale.Y, 1e-4f), sc.Z / MathF.Max(rest.Scale.Z, 1e-4f));
                collideSpin[b] = Quaternion.Normalize(collideTurn[b] * Quaternion.Inverse(rest.Turn));
            }
            if(balls.Length < skin.Points.Length) balls = new Vector4[skin.Points.Length];
            foreach(var (first, many, normal, main, ball) in skin.Points) {
                var at = Vector3.Zero;
                var total = 0f;
                for(var k = first; k < first + many; k++) {
                    var (b, w, local) = skin.Carried[k];
                    if(!collideOk[b]) continue;
                    at += (collideAt[b] + Vector3.Transform(local * collideGrow[b], collideTurn[b])) * w;
                    total += w;
                }
                if(total < 0.3f || !collideOk[main]) continue;
                at /= total;
                var facing = Vector3.Transform(normal, collideSpin[main]);   // (which way it faces: as its main bone's turned)
                var r = ball * Math.Clamp(Mean(collideGrow[main]), 0.5f, 2f);
                var middle = at - Vector3.Normalize(facing) * r;
                if(float.IsFinite(middle.X + middle.Y + middle.Z)) balls[count++] = new Vector4(middle, r);
            }
        } else {
            foreach(var (a, b, usual) in CollideSticks)
                if(CurrentTransform(who, body, a, out var pa, out _, out _) && CurrentTransform(who, body, b, out var pb, out _, out _)) sticks.Add((pa, pb, usual, usual));
            if(CurrentTransform(who, body, "j_kao", out var head, out _, out _)) sticks.Add((head + Vector3.UnitY * 0.07f, head + Vector3.UnitY * 0.07f, 0.095f, 0.095f));
        }
        // (its shaft: as thick as its model was measured (asked for here), grown as its middle's drawn - and, shown, a
        // stick from joint to joint of it: another's shaft bends off it too)
        var shaft = 0f;
        var shown = PenisShown(who) == true && PenisModeOf(who) == PenisErect;
        if(MeasuredRadius(who) is var r0 and > 0.002f && CurrentTransform(who, body, ErectBones[2], out _, out _, out var ms)) {
            var across = (MathF.Abs(ms.X) + MathF.Abs(ms.Y) + MathF.Abs(ms.Z) - MathF.Max(MathF.Abs(ms.X), MathF.Max(MathF.Abs(ms.Y), MathF.Abs(ms.Z)))) / 2f;
            if(float.IsFinite(across)) shaft = r0 * Math.Clamp(across, 0.3f, 5f);
        }
        if(shown) {
            var thick = shaft > 0f ? shaft : ShaftRadius;
            var was = Vector3.Zero;
            var any = false;
            for(var k = 0; k < ErectBones.Length; k++) {
                if(!CurrentTransform(who, body, ErectBones[k], out var at, out _, out _)) break;
                if(any) sticks.Add((was, at, thick, thick));
                // (past the last joint: the tip)
                if(k == ErectBones.Length - 1 && any && Vector3.Distance(was, at) > 1e-4f) sticks.Add((at, at + Vector3.Normalize(at - was) * 0.03f, thick, thick * 0.9f));
                was = at; any = true;
            }
        }
        collideShapes[who] = new CollideShape { Sticks = sticks.ToArray(), Balls = balls, BallCount = count, Spare = before?.Balls ?? Array.Empty<Vector4>(), ShaftR = shaft };
    }
    private Vector3[] collideAt = Array.Empty<Vector3>(), collideGrow = Array.Empty<Vector3>();
    private Quaternion[] collideTurn = Array.Empty<Quaternion>(), collideSpin = Array.Empty<Quaternion>();
    private bool[] collideOk = Array.Empty<bool>();

    private static float Mean(Vector3 v) => (MathF.Abs(v.X) + MathF.Abs(v.Y) + MathF.Abs(v.Z)) / 3f;

    /// <summary>A body's skin thinned out, at rest: its points gathered a few centimetres at a time (each side of a thin
    /// part - facing the other way - its own), one point for each lot: where their middle is, which way they face, and
    /// the bones that carry them (the four that carry most). Arms, hands, face, hair, ears, tails and its own shaft
    /// left out.</summary>
    private CollideSkin CollideThin(SkinCloud cloud) {
        var names = cloud.BoneNames;
        var skip = new bool[names.Count];
        for(var b = 0; b < skip.Length; b++) {
            var n = names[b];
            skip[b] = n.Contains("ude") || n.Contains("_te_") || n.Contains("yubi") || n.Contains("sako") || n.Contains("kata") || n.Contains("kami") || n.Contains("sippo") || n.Contains("mimi") ||
                n.Contains("ochinko") || n.Contains("kougan") || n.StartsWith("j_f_", StringComparison.Ordinal) || n.Contains("kao") || n.Contains("ago");
        }
        // (its own shaft and balls: never - nor any skin they carry a part of, the root of them)
        var own = new bool[names.Count];
        for(var b = 0; b < own.Length; b++) own[b] = names[b].Contains("ochinko") || names[b].Contains("kougan") || names[b].Contains("kintama");
        for(var b = 0; b < skip.Length; b++) skip[b] |= own[b] || names[b].StartsWith("j_ex_", StringComparison.Ordinal) || names[b].Contains("_ke_");
        // (nothing above the neck: the head's a shaft's to go past - hair and what's worn on it stood well off it)
        var top = cloud.Rest.TryGetValue("j_kubi", out var neck) ? neck.At.Y + 0.02f : float.MaxValue;
        // (between the legs: fine from there out to over the buttocks)
        var fineFrom = cloud.Rest.TryGetValue("j_kosi", out var hips) ? hips.At - Vector3.UnitY * 0.09f : new Vector3(0, -100, 0);
        var cells = new Dictionary<(int, int, int, int), (Vector3 At, Vector3 Normal, int Count, Dictionary<int, float> Bones)>();
        foreach(var v in cloud.Vertices) {
            if(v.ArmEnd) continue;
            var main = -1; var most = 0f; var ownShare = 0f;
            for(var k = 0; k < v.Bones.Length; k++) {
                if(v.Weights[k] > most) { most = v.Weights[k]; main = v.Bones[k]; }
                if(v.Bones[k] >= 0 && v.Bones[k] < own.Length && own[v.Bones[k]]) ownShare += v.Weights[k];
            }
            if(main < 0 || main >= skip.Length || skip[main] || ownShare > 0.08f || v.Rest.Y > top) continue;
            if(v.Kind is ZoneKind.Penis or ZoneKind.Balls or ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) continue;
            var fine = Vector3.Distance(v.Rest, fineFrom) < CollideFineWithin;
            var cell = fine ? CollideCellFine : CollideCell;
            var facing = (v.RestNormal.X < 0 ? 1 : 0) | (v.RestNormal.Y < 0 ? 2 : 0) | (v.RestNormal.Z < 0 ? 4 : 0) | (fine ? 8 : 0);
            var key = ((int)MathF.Floor(v.Rest.X / cell), (int)MathF.Floor(v.Rest.Y / cell), (int)MathF.Floor(v.Rest.Z / cell), facing);
            if(!cells.TryGetValue(key, out var c)) c = (Vector3.Zero, Vector3.Zero, 0, new Dictionary<int, float>());
            for(var k = 0; k < v.Bones.Length; k++) c.Bones[v.Bones[k]] = (c.Bones.TryGetValue(v.Bones[k], out var w) ? w : 0f) + v.Weights[k];
            cells[key] = (c.At + v.Rest, c.Normal + v.RestNormal, c.Count + 1, c.Bones);
        }
        var used = new List<int>();
        var points = new List<(int, int, Vector3, int, float)>();
        var carried = new List<(int, float, Vector3)>();
        foreach(var (cellKey, c) in cells) {
            if(c.Normal.LengthSquared() < 1e-6f) continue;
            var at = c.At / c.Count;
            var most4 = new List<KeyValuePair<int, float>>(c.Bones);
            most4.Sort((x, y) => y.Value.CompareTo(x.Value));
            if(most4.Count > 4) most4.RemoveRange(4, most4.Count - 4);
            var sum = 0f;
            foreach(var t in most4) sum += t.Value;
            if(sum <= 0f) continue;
            var first = carried.Count;
            var mainAt = -1;
            foreach(var t in most4) {
                if(!cloud.Rest.TryGetValue(names[t.Key], out var rest)) continue;
                var slot = used.IndexOf(t.Key);
                if(slot < 0) { slot = used.Count; used.Add(t.Key); }
                if(mainAt < 0) mainAt = slot;
                carried.Add((slot, t.Value / sum, Vector3.Transform(at - rest.At, Quaternion.Inverse(rest.Turn))));
            }
            if(carried.Count > first) points.Add((first, carried.Count - first, Vector3.Normalize(c.Normal), mainAt, (cellKey.Item4 & 8) != 0 ? CollideBallFine : CollideBall));
        }
        if(LoggingOn) Log.Warning($"[collide] a body's skin thinned out: {cloud.Vertices.Count} points to {points.Count}, on {used.Count} bones");
        return new CollideSkin { Bones = used.ToArray(), Points = points.ToArray(), Carried = carried.ToArray() };
    }

    /// <summary>Whether anyone's near enough to this one's shaft to bump into (not itself, not who it's with).</summary>
    private bool CollideAnyNear(nint actor) {
        if(!CollideOn || !Root(actor, out var at, out _, out _)) return false;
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

    private readonly Vector3[] collideChain = new Vector3[6], collideChainTheirs = new Vector3[6];

    /// <summary>(The bone update, a shaft's swing) what of the others is right by this shaft as it lay last (its joints,
    /// this one's own model space) - added to what its swing keeps out of.</summary>
    private void CollideObstacles(nint actor, Vector3 rootAt, Quaternion toModel, float size, Vector3[] chain) {
        if(!CollideOn) return;
        var bodies = collideBodies;
        var toWorld = Quaternion.Inverse(toModel);
        var baseWorld = rootAt + Vector3.Transform(chain[0] * size, toWorld);
        const float by = 0.04f;   // (m past what it reaches: looked at)
        foreach(var other in bodies) {
            if(other == actor || other == 0 || !collideShapes.TryGetValue(other, out var shape) || !ObjectAlive(other) || CollideWith(actor, other)) continue;
            if(!Root(other, out var theirAt, out var theirTurn, out var theirScale)) continue;
            if(Vector3.Distance(theirAt, baseWorld) > 2.6f) continue;
            var theirSize = MathF.Max(theirScale.Y, 0.01f);
            var grow = theirSize / size;
            // (looked for in their own space: only what's by the shaft is brought over)
            var undo = Quaternion.Inverse(theirTurn);
            for(var k = 0; k < 6; k++) collideChainTheirs[k] = Vector3.Transform(rootAt + Vector3.Transform(chain[k] * size, toWorld) - theirAt, undo) / theirSize;
            // (whatever it could reach, bent any way: within its length of its base)
            var length = 0f;
            for(var k = 0; k < 5; k++) length += Vector3.Distance(collideChainTheirs[k], collideChainTheirs[k + 1]);
            var near = length * 1.1f + by / theirSize;
            var from = collideChainTheirs[0];
            var balls = shape.Balls;
            var count = Math.Min(shape.BallCount, balls.Length);
            for(var i = 0; i < count && softObstacles.Count < 512; i++) {
                var ball = balls[i];
                var at = new Vector3(ball.X, ball.Y, ball.Z);
                var reach = near + ball.W;
                if(Vector3.DistanceSquared(at, from) > reach * reach) continue;
                var mine = Vector3.Transform(theirAt + Vector3.Transform(at * theirScale, theirTurn) - rootAt, toModel) / size;
                softObstacles.Add((mine, mine, ball.W * grow, ball.W * grow));
            }
            foreach(var (a, b, ra, rb) in shape.Sticks) {
                var ab = b - a;
                var t = ab.LengthSquared() < 1e-10f ? 0f : Math.Clamp(Vector3.Dot(from - a, ab) / ab.LengthSquared(), 0f, 1f);
                var reach = near + MathF.Max(ra, rb);
                if(Vector3.DistanceSquared(from, a + ab * t) > reach * reach) continue;
                var ma = Vector3.Transform(theirAt + Vector3.Transform(a * theirScale, theirTurn) - rootAt, toModel) / size;
                var mb = Vector3.Transform(theirAt + Vector3.Transform(b * theirScale, theirTurn) - rootAt, toModel) / size;
                if(softObstacles.Count < 560) softObstacles.Add((ma, mb, ra * grow, rb * grow));
            }
        }
    }
}

public sealed partial class Plugin {
    // ---------------------------------------------------------------- a recording (/slappy bend log): off unless asked for

    private System.Text.StringBuilder? bendLog;
    private long bendLogUntil;

    /// <summary>(/slappy bend log [seconds]) What a shaft's bend off bodies does, frame by frame, for a few seconds: into a
    /// file and onto the clipboard.</summary>
    private void BendLogStart(float seconds) {
        if(bendLog != null) { Say("[Slappy & Grabby] Bend: already recording."); return; }
        seconds = float.IsFinite(seconds) ? Math.Clamp(seconds, 0.5f, 10f) : 3f;
        var log = new System.Text.StringBuilder();
        log.Append("bend log ").Append(typeof(Plugin).Assembly.GetName().Version).Append(" - f frame, who, dt, soft, phys | own/others: what it's kept off (its own, other bodies) | pass: how many ways it tried, first = the way round it took (degrees from up, -1 none) / how deep it lay in one (m), left = still in after (m) | base, root | bend: each joint's, degrees | axis: the base's | tip: as bent, as left | near: the body ball nearest its tip (which, how far from its skin, where, across)\n");
        bendLogUntil = Environment.TickCount64 + (long)(seconds * 1000);
        bendLog = log;
        Say($"[Slappy & Grabby] Bend: recording for {seconds:0.#} s...");
    }

    private void BendLogTick() {
        if(bendLog == null || Environment.TickCount64 < bendLogUntil) return;
        var text = bendLog.ToString();
        bendLog = null;
        try {
            var path = System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "bend_log.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, text);
            Say($"[Slappy & Grabby] Bend: recorded ({text.Length / 1024} KB) - in {path}");
        } catch(Exception ex) { Say($"[Slappy & Grabby] Bend: the recording couldn't be saved - {ex.Message}"); }
    }

    /// <summary>(Render) One shaft's frame into the recording.</summary>
    private void BendLogLine(nint actor, float dt, float eased, bool physics, int own, Vector3 rootAt, SoftState s, int passes, int first, float firstDeep, int last, float left, int clamps) {
        var log = bendLog;
        if(log == null) return;
        var others = softObstacles.Count - own;
        // (as bent: its joints from the bends alone - before the swing)
        var bentTip = swingPosed[0];
        for(var k = 0; k < 5; k++) bentTip += Vector3.Transform(swingPosed[k + 1] - swingPosed[k], s.BendNow[k]);
        log.Append("f=").Append(renderFrame).Append(" who=").Append(((long)actor & 0xFFFF).ToString("X4")).Append(" dt=").Append(LogN(dt)).Append(" soft=").Append(LogN(eased)).Append(" phys=").Append(physics ? 1 : 0)
           .Append(" | own=").Append(own).Append(" others=").Append(others)
           .Append(" | pass=").Append(passes).Append(" first=").Append(first).Append('/').Append(LogN(firstDeep)).Append(" last=").Append(last).Append(" left=").Append(LogN(left)).Append(" lim=").Append(clamps)
           .Append(" | base=").Append(LogV(swingPosed[0])).Append(" root=").Append(LogV(rootAt)).Append(" | bend=[");
        for(var k = 0; k < 5; k++) log.Append(k > 0 ? "," : string.Empty).Append(LogN(2f * MathF.Acos(Math.Clamp(MathF.Abs(s.Bend[k].W), 0f, 1f)) * 180f / MathF.PI));
        var axis = new Vector3(s.Bend[0].X, s.Bend[0].Y, s.Bend[0].Z);
        log.Append("] axis=").Append(LogV(axis.LengthSquared() > 1e-10f ? Vector3.Normalize(axis) * MathF.Sign(s.Bend[0].W == 0f ? 1f : s.Bend[0].W) : Vector3.Zero))
           .Append(" | tip=").Append(LogV(bentTip)).Append(' ').Append(LogV(swingAt[5]));
        int nearest = -1; var nearestBy = float.MaxValue;
        for(var o = own; o < softObstacles.Count; o++) {
            var (a, b, r, r2) = softObstacles[o];
            var ab = b - a;
            var t = ab.LengthSquared() < 1e-10f ? 0f : Math.Clamp(Vector3.Dot(swingAt[5] - a, ab) / ab.LengthSquared(), 0f, 1f);
            var by = (swingAt[5] - (a + ab * t)).Length() - (r + (r2 - r) * t);
            if(by < nearestBy) { nearestBy = by; nearest = o; }
        }
        if(nearest >= 0) log.Append(" | near=").Append(nearest - own).Append(' ').Append(LogN(nearestBy)).Append(' ').Append(LogV(softObstacles[nearest].Item1)).Append(' ').Append(LogN(softObstacles[nearest].Item3));
        log.Append('\n');
    }
}

public sealed partial class Plugin {
    // ---------------------------------------------------------------- a recording (/slappy soft log): off unless asked for

    private System.Text.StringBuilder? softLog;
    private long softLogUntil;
    private nint softLogWho;
    private int softLogLimits, softLogPushes, softLogCalls;
    private long softLogFrame = -1;

    /// <summary>(/slappy soft log [seconds]) What a soft shaft's swing does, frame by frame, for a few seconds - your
    /// target's, or yours: into a file.</summary>
    private void SoftLogStart(float seconds) {
        if(softLog != null) { Say("[Slappy & Grabby] Soft: already recording."); return; }
        seconds = float.IsFinite(seconds) ? Math.Clamp(seconds, 0.5f, 10f) : 3f;
        softLogWho = Targets.Target?.Address ?? SelfActor()?.Address ?? 0;
        var log = new System.Text.StringBuilder();
        log.Append("soft log ").Append(typeof(Plugin).Assembly.GetName().Version).Append(" - pairs shown: ").Append(remotes.Count)
           .Append(" - S (the swing): f frame, n = which time this frame, dt as used / as the frame took, soft, free, phys | hips: how fast, speeding up by | shove, hang, stiff | own = what it's kept off, lim = stretches at their limit, push = pushed off its own body | base, straight tip (as posed before the swing) | each stretch: the way it's wanted / the way it goes / how fast it turns | tip as left. U (as drawn, after everything): hips, the shaft's base and tip, tip from base\n");
        softLogUntil = Environment.TickCount64 + (long)(seconds * 1000);
        softLogFrame = -1;
        softLog = log;
        Say($"[Slappy & Grabby] Soft: recording for {seconds:0.#} s...");
    }

    private void SoftLogTick() {
        var log = softLog;
        if(log == null) return;
        // (as drawn: after all that's done to the bones this frame)
        if(softLogWho != 0 && ObjectAlive(softLogWho) && log.Length < 2_000_000) {
            var body = HandBody(softLogWho);
            if(CurrentTransform(softLogWho, body, "j_kosi", out var hips, out _, out _) && CurrentTransform(softLogWho, body, ErectBones[0], out var first, out _, out _) && CurrentTransform(softLogWho, body, ErectBones[5], out var last, out _, out _))
                log.Append("U f=").Append(renderFrame).Append(" hips=").Append(LogV(hips)).Append(" base=").Append(LogV(first)).Append(" tip=").Append(LogV(last)).Append(" off=").Append(LogV(last - first)).Append('\n');
        }
        if(Environment.TickCount64 < softLogUntil) return;
        var text = log.ToString();
        softLog = null;
        try {
            var path = System.IO.Path.Combine(Interface.GetPluginConfigDirectory(), "soft_log.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, text);
            Say($"[Slappy & Grabby] Soft: recorded ({text.Length / 1024} KB) - in {path}");
        } catch(Exception ex) { Say($"[Slappy & Grabby] Soft: the recording couldn't be saved - {ex.Message}"); }
    }

    /// <summary>(Render) One shaft's swing this frame into the recording.</summary>
    private void SoftLogLine(nint actor, SoftState s, float eased, float dt, float free, bool physics, int own, Vector3 shove, float hang, float stiff) {
        var log = softLog;
        var limits = softLogLimits; var pushes = softLogPushes;
        softLogLimits = 0; softLogPushes = 0;
        if(log == null || actor != softLogWho || log.Length > 2_000_000) return;
        if(softLogFrame != renderFrame) { softLogFrame = renderFrame; softLogCalls = 0; }
        softLogCalls++;
        log.Append("S f=").Append(renderFrame).Append(" n=").Append(softLogCalls).Append(" dt=").Append(LogN(dt)).Append('/').Append(LogN(lastDtReal)).Append(" soft=").Append(LogN(eased)).Append(" free=").Append(LogN(free)).Append(" phys=").Append(physics ? 1 : 0)
           .Append(" | hips=").Append(LogV(s.HipsSpeed)).Append(' ').Append(LogV(s.Accel))
           .Append(" | shove=").Append(LogV(shove)).Append(" hang=").Append(LogN(hang)).Append(" stiff=").Append(LogN(stiff))
           .Append(" | own=").Append(own).Append(" lim=").Append(limits).Append(" push=").Append(pushes)
           .Append(" | base=").Append(LogV(swingPosed[0])).Append(" straight=").Append(LogV(swingPosed[5])).Append(" |");
        for(var k = 0; k < 5; k++) log.Append(' ').Append(LogV(s.Dir[k])).Append('/').Append(LogN(s.Spin[k].Length()));
        log.Append(" | tip=").Append(LogV(swingAt[5])).Append('\n');
    }
}
