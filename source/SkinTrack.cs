using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Following the real mesh, exactly, in the same frame:
//  - where every skin point is right now: SkinNow.cs;
//  - the penis: every skin point knows how far along the shaft it is (from the rest pose), so the cross-section at
//    the hand is simply the points that far along - their middle, direction and thickness, as they are now;
//  - breasts / butt: the hand sticks to the skin points it landed on (they move, it moves with them - no jumping);
//  - the palm: its depth is measured from your hand's mesh, and again if the palm flips.
internal sealed partial class SkinLanding(Settings config, SkinNow skinNow, Perf perf, Holds holds, HandPreviewPlan? previewPlan = null) {
    internal static bool Close(Matrix4x4 a, Matrix4x4 b) {
        const float e = 1e-3f;
        return MathF.Abs(a.M11 - b.M11) < e && MathF.Abs(a.M12 - b.M12) < e && MathF.Abs(a.M13 - b.M13) < e &&
               MathF.Abs(a.M21 - b.M21) < e && MathF.Abs(a.M22 - b.M22) < e && MathF.Abs(a.M23 - b.M23) < e &&
               MathF.Abs(a.M31 - b.M31) < e && MathF.Abs(a.M32 - b.M32) < e && MathF.Abs(a.M33 - b.M33) < e;
    }

    // ---------------------------------------------------------------- the penis's cross-section at the hand

    /// <summary>The shaft where the hand is, from the skin points that far along it (as drawn now, its character's
    /// model space): the middle, which way it runs, and how thick it is there.</summary>
    internal unsafe bool PenisRing(HandHold hold, SkinCloud cloud, out Vector3 centre, out Vector3 axis, out float radius) {
        centre = axis = default; radius = 0;
        var chain = hold.Grip.ChainIndex;
        if(chain < 0 || chain >= cloud.ChainLength.Length || cloud.ChainLength[chain] <= 0) return false;
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        // The band and distances are both fractions of the rest length, even when the shaft bends.
        var band = 0.02f / cloud.ChainLength[chain];
        var (points, distances) = ringScratch;
        void Section(float t) {
            points.Clear();
            distances.Clear();
            foreach(var v in cloud.Vertices) {
                if(v.Chain != chain) continue;
                var distance = v.T - t;
                if(MathF.Abs(distance) >= band) continue;
                if(!skinNow.SkinPointNow(body, pose, cloud, v, out var at, out _)) continue;
                points.Add(at);
                distances.Add(distance);
            }
        }
        bool Measure(Vector3 direction, out Vector3 middle, out float width) =>
            HandSeat.Ring(CollectionsMarshal.AsSpan(points), default, direction, band, out middle, out width, CollectionsMarshal.AsSpan(distances));

        // With distances supplied the axis only affects the radius. Find the centres first, up to the tip.
        var t0 = hold.Grip.GripT;
        Section(Math.Max(t0 - 0.08f, 0.02f));
        if(!Measure(Vector3.UnitZ, out var behind, out _)) return false;
        Section(t0 + 0.08f);
        var hasAhead = Measure(Vector3.UnitZ, out var ahead, out _) && Vector3.DistanceSquared(behind, ahead) > 1e-8f;
        Section(t0);
        if(!hasAhead && (!Measure(Vector3.UnitZ, out ahead, out _) || Vector3.DistanceSquared(behind, ahead) <= 1e-8f)) return false;
        axis = Vector3.Normalize(ahead - behind);
        return Measure(axis, out centre, out radius) && radius > 0.002f;
    }

    private readonly (List<Vector3> Points, List<float> Distances) ringScratch = (new(512), new(512));
    private const float LocalReach = 0.06f;   // the skin round a point that tells its outside

    // ---------------------------------------------------------------- breasts / butt: stuck to the skin it landed on

    // Scratch for sequential hand landings in the bone hook. Only the final
    // anchor and contact arrays escape to HandHold.
    private readonly List<(int Index, Vector3 At, Vector3 Normal)> landingPoints = new();
    private float[] landingDistances = Array.Empty<float>();

    // Keep the entire order for the 450-point finger sample, including points beyond the anchor.
    private void SortLandingPoints(Vector3 spot) {
        var points = CollectionsMarshal.AsSpan(landingPoints);
        if(landingDistances.Length < points.Length) landingDistances = new float[landingPoints.Capacity];
        var distances = landingDistances.AsSpan(0, points.Length);
        for(var i = 0; i < points.Length; i++) distances[i] = Vector3.DistanceSquared(points[i].At, spot);
        distances.Sort(points);
    }

    internal void ForgetPreview() => previewLandingCloud = null;

    // Both preview hands see the same target pose during one ApplyHandSet.
    // Preserve the unsorted points: each hand still sorts around its own spot.
    private readonly List<(int Index, Vector3 At, Vector3 Normal)> previewLandingPoints = new();
    private SkinCloud? previewLandingCloud;
    private ZoneKind previewLandingKind;
    private Vector3 previewLandingSum;
    private readonly List<(int Index, Vector3 At, Vector3 Normal)> landingInner = new(12);
    private readonly List<int> landingNear = new();
    private readonly Dictionary<string, Vector3?> landingBones = new();
    private int[] landingByVertex = Array.Empty<int>();

    // A bit per sorted point in each axis bin. Adjacent bins overlap by one
    // cell, so a query needs only three masks. Wrapping can add candidates
    // but the exact distance test still decides which points contribute.
    private const int LandingBins = 32;
    private ulong[] landingMasks = Array.Empty<ulong>();
    private int landingWords;
    private Vector3 landingSum;

    // 1/16 m is just wider than LocalReach, so no neighbour is over one cell away.
    private const float LandingScale = 16f;
    internal static int LandingBin(float value) => (int)MathF.Floor(value * LandingScale) & (LandingBins - 1);

    private void BuildLandingMasks() {
        landingWords = 0;
        if(landingPoints.Count < 256) return;
        // A compact patch can occupy only adjacent bins, making every point
        // a candidate. The original linear scan is faster in that case.
        var min = landingPoints[0].At;
        var max = min;
        foreach(var point in landingPoints) {
            var at = point.At;
            if(!(Vector3.Abs(at).LengthSquared() < 1e12f)) return;
            min = Vector3.Min(min, at);
            max = Vector3.Max(max, at);
        }
        // The bounding box diagonal bounds every pairwise distance. If the
        // entire patch fits, each query has the same sum in the same order.
        if(Vector3.DistanceSquared(min, max) <= LocalReach * LocalReach) {
            landingSum = Vector3.Zero;
            foreach(var point in landingPoints) landingSum += point.At;
            landingWords = -1;
            return;
        }
        var span = (max - min) * LandingScale;
        if(MathF.Max(span.X, MathF.Max(span.Y, span.Z)) <= 1f) return;
        var words = (landingPoints.Count + 63) / 64;
        var length = 3 * LandingBins * words;
        if(landingMasks.Length < length) landingMasks = new ulong[length];
        else Array.Clear(landingMasks, 0, length);
        for(var i = 0; i < landingPoints.Count; i++) {
            var at = landingPoints[i].At;
            var bit = 1UL << (i & 63);
            for(var axis = 0; axis < 3; axis++) {
                var cell = LandingBin(at[axis]);
                var offset = axis * LandingBins * words + (i >> 6);
                for(var d = -1; d <= 1; d++)
                    landingMasks[offset + ((cell + d) & (LandingBins - 1)) * words] |= bit;
            }
        }
        landingWords = words;
    }

    private int LandingNeighbours(Vector3 at, out Vector3 around) => LandingNeighbours(at, default, out around, out _);

    /// <summary>The landing's skin points within <see cref="LocalReach"/> of a point: how many, and their sum. With the
    /// point's own facing given, also whether skin right by it (2.5 cm) faces the other way - a lining, a hem's inside.</summary>
    private int LandingNeighbours(Vector3 at, Vector3 normal, out Vector3 around, out bool opposed) {
        around = Vector3.Zero;
        opposed = false;
        var count = 0;
        int close = 0, against = 0;
        var facings = normal != Vector3.Zero;
        const float closeBy = 0.025f * 0.025f;
        var words = landingWords;
        if(words < 0 && !facings) {
            around = landingSum;
            return landingPoints.Count;
        }
        if(words <= 0) {
            foreach(var q in landingPoints) {
                var d = Vector3.DistanceSquared(q.At, at);
                if(d > LocalReach * LocalReach) continue;
                around += q.At;
                count++;
                if(facings && d < closeBy) { close++; if(Vector3.Dot(q.Normal, normal) < -0.3f) against++; }
            }
            opposed = against * 5 > close;
            return count;
        }
        var x = LandingBin(at.X) * words;
        var y = (LandingBins + LandingBin(at.Y)) * words;
        var z = (2 * LandingBins + LandingBin(at.Z)) * words;
        for(var w = 0; w < words; w++) {
            var bits = landingMasks[x + w] & landingMasks[y + w] & landingMasks[z + w];
            // Low bits first preserves the original floating-point summation order.
            while(bits != 0) {
                var q = landingPoints[(w << 6) + BitOperations.TrailingZeroCount(bits)];
                bits &= bits - 1;
                var d = Vector3.DistanceSquared(q.At, at);
                if(d > LocalReach * LocalReach) continue;
                around += q.At;
                count++;
                if(facings && d < closeBy) { close++; if(Vector3.Dot(q.Normal, normal) < -0.3f) against++; }
            }
        }
        opposed = against * 5 > close;
        return count;
    }

    private const float LandingReach = 0.35f;   // (m: a hand resting anywhere lands on skin this near its spot)
    private byte[] landingPatches = Array.Empty<byte>();   // (this landing's patches: 0 not asked yet, 1 may be near, 2 too far)

    /// <summary>Whether none of a patch's skin can be within a landing's reach of the spot. A skin point is a mix of where
    /// each of its bones takes it, so it's always inside the box round where all of them take the patch: only skin that
    /// would be dropped anyway is left out.</summary>
    private unsafe bool PatchTooFar(Body body, hkaPose* pose, SkinCloud cloud, int patch, Vector3 spot) {
        ref var known = ref landingPatches[patch];
        if(known != 0) return known == 2;
        known = 1;
        var (middle, half, bones) = cloud.PatchBoxes[patch];
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        foreach(var slot in bones) {
            if(!skinNow.SkinBoneNow(body, pose, cloud, slot, out var m)) continue;   // (not there: it moves no skin either)
            var at = Vector3.Transform(middle, m);
            var size = Vector3.Abs(new Vector3(m.M11, m.M12, m.M13)) * half.X + Vector3.Abs(new Vector3(m.M21, m.M22, m.M23)) * half.Y +
                Vector3.Abs(new Vector3(m.M31, m.M32, m.M33)) * half.Z;
            if(!float.IsFinite(at.X + at.Y + at.Z + size.X + size.Y + size.Z)) return false;
            low = Vector3.Min(low, at - size);
            high = Vector3.Max(high, at + size);
        }
        // (a millimetre over, for rounding)
        if(Vector3.DistanceSquared(Vector3.Clamp(spot, low, high), spot) <= (LandingReach + 0.001f) * (LandingReach + 0.001f)) return false;
        known = 2;
        return true;
    }

    /// <summary>Picks the skin points the hand lands on (the dozen nearest the grip's spot) and the skin around them
    /// (for the fingers). Spots in the target's model space.</summary>
    internal unsafe bool AnchorHand(HandHold hold, SkinCloud cloud, ZoneKind kind, Vector3 spot) {
        using var timing = perf.Time("hands: landing on skin");
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        var also = kind == ZoneKind.Butt ? ZoneKind.Thighs : kind;
        var touch = kind == ZoneKind.Skin;   // resting anywhere: any touchable skin, near the spot
        // (a rebuilt arm's hand, yours or a pair's, slid onto a breast or the butt: that's skin like the rest)
        var glides = touch && hold.Arm.Told != null && hold.Spot.ClickedCloud == cloud && GrabMesh.SlidOnto(hold) != ZoneKind.Skin && !LalaGuard(hold.Actor);
        var points = landingPoints;
        points.Clear();
        var part = perf.Time("landing: skin now");
        var middle = Vector3.Zero;
        var pairedPreview = hold.Ghost.PreviewStep > 0 && !touch && previewPlan?.Paired == true;
        if(pairedPreview && previewLandingCloud == cloud && previewLandingKind == kind) {
            points.AddRange(previewLandingPoints);
            middle = previewLandingSum;
        } else {
            // (resting anywhere: whole patches of skin too far from the spot aren't worked out - the skin not cut into
            // patches yet: all of it)
            var patches = touch && cloud.Patches != null ? cloud.PatchBoxes.Length : 0;
            if(landingPatches.Length < patches) landingPatches = new byte[patches];
            Array.Clear(landingPatches, 0, patches);
            for(var i = 0; i < cloud.Vertices.Count; i++) {
                var v = cloud.Vertices[i];
                if(touch ? !(ZoneDef.Touchable(v.Kind) || glides && ZoneDef.GlidesOver(v.Kind)) : v.Kind != kind && v.Kind != also) continue;
                // (on your own body: not the touching arm's own skin - it's right by the hand, but not what it rests on)
                if(touch && hold.Spot.OwnBody && ArmSide(v.PartBone) == hold.Side) continue;
                if(v.MainBone >= 0 && v.MainBone < patches && PatchTooFar(body, pose, cloud, v.MainBone, spot)) continue;
                if(!skinNow.SkinPointNow(body, pose, cloud, v, out var at, out var normal) || normal == Vector3.Zero) continue;
                if(touch && Vector3.DistanceSquared(at, spot) > LandingReach * LandingReach) continue;
                points.Add((i, at, normal));
                middle += at;
            }
            if(pairedPreview) {
                previewLandingPoints.Clear();
                previewLandingPoints.AddRange(points);
                previewLandingSum = middle;
                previewLandingKind = kind;
                previewLandingCloud = cloud;
            }
        }
        part.Dispose();
        if(points.Count < 12) return false;
        middle /= points.Count;
        part = perf.Time("landing: sort");
        SortLandingPoints(spot);
        part.Dispose();
        using(perf.Time("landing: index")) BuildLandingMasks();
        part = perf.Time("landing: edges, near");
        // the deadzone: not on the part's very edge (the skin round a point there is all to one side - which way is
        // out can't be told, the palm would flip) - the hand lands on the nearest skin a little way in from it
        bool Edge(Vector3 at, Vector3 normal) {
            var count = LandingNeighbours(at, out var around);
            if(count < 6) return true;
            var off = around / count - at;
            var n = SafeNormal(normal, Vector3.UnitZ);
            off -= n * Vector3.Dot(off, n);   // (along the skin only - a bulge's own curve doesn't count)
            return off.Length() > LocalReach * 0.3f;
        }
        // (nearest first: the first 12 off the edge are all that's used - checked in order, stopping there, not every
        // point against every other: that was millions of checks each time a hand landed - every frame, dragging one)
        var inner = points;
        if(!touch) {
            var found = landingInner;
            found.Clear();
            foreach(var p in points) {
                if(Edge(p.At, p.Normal)) continue;
                found.Add(p);
                if(found.Count >= 12) break;
            }
            if(found.Count >= 12) inner = found;
        }
        var anchor = new int[12];
        var anchorAt = Vector3.Zero;
        for(var k = 0; k < anchor.Length; k++) { anchor[k] = inner[k].Index; anchorAt += inner[k].At; }
        anchorAt /= anchor.Length;
        // the skin round it, for the fingers to touch
        var near = landingNear;
        near.Clear();
        var reach = 0.16f * 0.16f;
        foreach(var p in points) if(Vector3.DistanceSquared(p.At, anchorAt) < reach) near.Add(p.Index);
        if(near.Count > 450) {
            var step = near.Count / 450f;
            var kept = 0;
            for(var f = 0f; f < near.Count; f += step) near[kept++] = near[(int)f];
            near.RemoveRange(kept, near.Count - kept);
        }
        // each point's outside, from its own neighbourhood: a breast / cheek / shaft bulges, so the outside is away from
        // the middle of the skin round it (one guess for the whole part goes wrong on its far sides)
        // Only indices from this landing's points are queried.
        if(landingByVertex.Length < cloud.Vertices.Count) landingByVertex = new int[cloud.Vertices.Count];
        for(var i = 0; i < points.Count; i++) landingByVertex[points[i].Index] = i;
        // (a breast / cheek: away from its own bone inside it, where that's clear - right to its edges)
        var boneAt = landingBones;
        boneAt.Clear();
        Vector3? BoneOf(int index) {
            var name = cloud.Vertices[index].PartBone;
            if(touch || string.IsNullOrEmpty(name)) return null;
            if(boneAt.TryGetValue(name, out var known)) return known;
            Vector3? found = Read(pose, BoneIndex(body, pose, name), out var b, out _) ? b : null;
            boneAt[name] = found;
            return found;
        }
        // (a hand resting on plain skin: which way is out by the bone inside it - away from the line of the bone the skin
        // follows most (it to the bone it hangs on: the spine, an arm, a thigh). The middle of the skin round a point says
        // it wrong in a hollow - the small of the back, by the collarbone, the neck: there the palm landed facing away)
        var lineOf = new Dictionary<int, (Vector3 A, Vector3 B)?>();
        (Vector3 A, Vector3 B)? BoneLine(int index) {
            var v = cloud.Vertices[index];
            var most = -1;
            for(var k = 0; k < v.Bones.Length; k++) if(most < 0 || v.Weights[k] > v.Weights[most]) most = k;
            if(most < 0 || v.Bones[most] < 0 || v.Bones[most] >= cloud.BoneNames.Count) return null;
            var id = v.Bones[most];
            if(lineOf.TryGetValue(id, out var known)) return known;
            (Vector3, Vector3)? line = null;
            var bone = BoneIndex(body, pose, cloud.BoneNames[id]);
            if(bone >= 0 && Read(pose, bone, out var a, out _)) {
                int parent = bone < pose->Skeleton->ParentIndices.Length ? pose->Skeleton->ParentIndices[bone] : -1;
                line = parent >= 0 && Read(pose, parent, out var b, out _) ? (a, b) : (a, a);
            }
            lineOf[id] = line;
            return line;
        }
        float SignOf(int index) {
            var (_, at, normal) = points[landingByVertex[index]];
            if(touch) {
                if(BoneLine(index) is { } line && normal.LengthSquared() > 1e-8f) {
                    var along = line.B - line.A;
                    var t = along.LengthSquared() > 1e-8f ? Math.Clamp(Vector3.Dot(at - line.A, along) / along.LengthSquared(), 0f, 1f) : 0f;
                    var away = at - (line.A + along * t);
                    if(away.LengthSquared() > 1e-6f) {
                        var lean = Vector3.Dot(Vector3.Normalize(normal), Vector3.Normalize(away));
                        if(MathF.Abs(lean) > 0.2f) return lean < 0 ? -1 : 1;
                    }
                }
                return 1;   // (not clear by the bone: the skin's own facing, as the model has it)
            }
            if(BoneOf(index) is { } inside) {
                var away = at - inside;
                if(away.LengthSquared() > 1e-8f && normal.LengthSquared() > 1e-8f) {
                    var lean = Vector3.Dot(Vector3.Normalize(normal), Vector3.Normalize(away));
                    if(MathF.Abs(lean) > 0.25f) return lean < 0 ? -1 : 1;
                }
            }
            // resting on the skin: the skin's own facing is its outside. Told from the skin round it (below), every hollow
            // came out inside out - the small of the back, an armpit, between the breasts: a fifth of the back's points, half
            // the chest's sides (measured) - and the hand lay palm up, inside the body. So the body's own skin as it faces;
            // something worn too, unless skin right by it faces the other way (a lining, a hem's inside: those from the skin
            // round them, as before - and hair, whose cards face anywhere)
            var vertex = cloud.Vertices[index];
            var faced = touch && vertex.Area != TouchArea.Hair;
            if(faced && vertex.OwnSkin) return 1;
            var count = LandingNeighbours(at, faced ? normal : default, out var around, out var opposed);
            if(faced && !opposed) return 1;
            if(count < 4) return Vector3.Dot(normal, at - middle) < 0 ? -1 : 1;
            return Vector3.Dot(normal, at - around / count) < 0 ? -1 : 1;
        }
        part.Dispose();
        part = perf.Time("landing: facings");
        hold.Spot.Anchor = anchor;
        hold.Spot.AnchorFacing = Vector3.Zero;   // (a new landing: its own facing)
        hold.Spot.AnchorSign = Array.ConvertAll(anchor, SignOf);
        hold.Spot.Near = near.ToArray();
        hold.Spot.NearSign = Array.ConvertAll(hold.Spot.Near, SignOf);
        hold.Spot.AnchorCloud = cloud;
        part.Dispose();
        return true;
    }

    /// <summary>The anchored skin as drawn now (target's model space): its spot and facing; and the skin round it
    /// into the hand's Contact (not with <paramref name="spotOnly"/>).</summary>
    internal unsafe bool AnchorNow(HandSolve solve, out Vector3 spot, out Vector3 facing, bool spotOnly = false) {
        using var timing = perf.Time("hands: skin under hand");
        var (hold, contact) = (solve.Hold, solve.Contact);
        spot = facing = default;
        var cloud = hold.Spot.AnchorCloud;
        if(cloud == null || hold.Spot.Anchor == null || hold.Spot.Near == null) return false;
        var pose = Pose(hold.Actor, out _);
        if(pose == null) return false;
        var body = BodyFor(hold.Actor);
        var n = 0;
        for(var k = 0; k < hold.Spot.Anchor.Length; k++) {
            if(!skinNow.SkinPointNow(body, pose, cloud, cloud.Vertices[hold.Spot.Anchor[k]], out var at, out var normal)) continue;
            spot += at; facing += normal * (hold.Spot.AnchorSign?[k] ?? 1); n++;
        }
        if(n == 0) return false;
        spot /= n;
        // (the points' facings cancelling - nearly none left between them: the last clear one kept, not the model's +Z -
        // on a back that's into the body, and the palm turned over for that frame)
        if(facing.Length() / n > 0.35f) hold.Spot.AnchorFacing = facing = Vector3.Normalize(facing);
        else facing = hold.Spot.AnchorFacing != Vector3.Zero ? hold.Spot.AnchorFacing : facing.LengthSquared() > 1e-10f ? Vector3.Normalize(facing) : Vector3.UnitZ;
        if(spotOnly) return true;
        contact.Clear();
        for(var k = 0; k < hold.Spot.Near.Length; k++) {
            if(!skinNow.SkinPointNow(body, pose, cloud, cloud.Vertices[hold.Spot.Near[k]], out var at, out var normal) || normal == Vector3.Zero) continue;
            contact.Add(solve.ToMine(at), SafeNormal(solve.TurnToMine(normal * (hold.Spot.NearSign?[k] ?? 1)), Vector3.UnitZ));
        }
        return true;   // (the spot's found - few points round it for the fingers or not: that sent the hand off the skin)
    }

    // ---------------------------------------------------------------- your palm's skin

    /// <summary>How far your palm's skin sits out from the palm's middle (between the wrist and the middle knuckle),
    /// along the palm's facing - from your hand's mesh (rest pose). 0 if unknown.</summary>
    internal float PalmDepth(nint self, int side) {
        if(Skin(self) is not { } cloud) return 0;
        var flipped = config.FlipPalm;
        cloud.CheckPalmFacing(flipped);
        if(cloud.PalmDepth[side] >= 0) return cloud.PalmDepth[side];
        var s = SideName[side];
        if(!cloud.Rest.TryGetValue($"j_te_{s}", out var wrist) || !cloud.Rest.TryGetValue($"j_naka_a_{s}", out var middle) ||
            !cloud.Rest.TryGetValue($"j_hito_a_{s}", out var index) || !cloud.Rest.TryGetValue($"j_ko_a_{s}", out var little)) {
            cloud.PalmDepth[side] = 0;
            return 0;
        }
        var centre = Vector3.Lerp(wrist.At, middle.At, 0.6f);
        var normal = PalmFrame.From(side == 0 ? MotionSide.Left : MotionSide.Right, wrist.At, middle.At, index.At, little.At).Y;
        if(flipped) normal = -normal;
        var depths = new List<float>();
        foreach(var hp in cloud.Hand[side]) {
            if(hp.Top != $"j_te_{s}") continue;
            var at = hp.Rest;
            var off = at - centre;
            // the palm's own skin: on its side, close to the middle (not the thumb's ball or the wrist)
            if(Vector3.Dot(off, normal) <= 0 || (off - normal * Vector3.Dot(off, normal)).Length() > 0.035f) continue;
            depths.Add(Vector3.Dot(off, normal));
        }
        if(depths.Count < 5) { cloud.PalmDepth[side] = 0; return 0; }
        depths.Sort();
        cloud.PalmDepth[side] = depths[(int)(depths.Count * 0.8f)];
        return cloud.PalmDepth[side];
    }
}

internal sealed partial class SkinCloud {
    private bool palmDepthFlipped;

    internal void CheckPalmFacing(bool flipped) {
        if(palmDepthFlipped == flipped) return;
        Array.Fill(PalmDepth, -1f);
        palmDepthFlipped = flipped;
    }
}
