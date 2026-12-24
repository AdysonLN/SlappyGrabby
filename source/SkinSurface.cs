using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The skin under a resting hand as one smooth surface, and the hand laid on it. The skin is a cloud of points; "how far
// off the skin is this" was the average of the five nearest, which steps each time one of the five changes (measured
// 2026-12-21 along straight lines over a head: steps of 35-76 mm, the facing turning 100-150 degrees in one). Here every
// point within reach counts, less the further off it is, down to nothing at its reach: the answer changes smoothly
// wherever you ask. That's still a few millimetres off for one spot in five: your own skin is read by its drawn triangles
// where they're kept (SkinMesh.cs). On it: the palm is seated on the skin under the whole of it (turned, lifted, pressed
// in a little), and each finger bent, all its joints at once, to where its pads come nearest the skin with it still bent
// as a finger bends - so it follows a curve instead of touching with one point.
public sealed partial class Plugin {
    private bool surfaceOn = true;                  // (off: the five nearest points and one curl per finger, as before)

    /// <summary>Whether a hold is laid on the skin's surface as here: a hand resting on its owner's own skin. (Not a grip,
    /// and not a hand on someone else: those are as they were.)</summary>
    private bool OnSurface(HandHold hold, nint owner) => surfaceOn && hold.Actor == owner && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin;

    private const float SurfaceReach = 0.03f;       // a skin point counts this far round it (no further than SkinTrust: the boxes they're sorted into)
    private const float SurfaceFar = 0.06f;         // (nothing within a box of a point: plainly off the skin - this far, at least)
    private const float SurfaceNearReach = 0.17f;   // the skin kept under a hand: this far round where it landed (at 13 cm the little finger's tip was past its edge, reading no skin)
    private const int SurfaceNearMost = 2000;       // (...the nearest this many of it)
    private const float SurfaceCube = 0.012f;       // (...one point a cube this big, of each piece)
    private const float CoverLeast = 0.002f, CoverMost = 0.02f, CoverAcross = 0.012f;   // skin with another piece this far over it, this near across: covered
    private const float CoverFar = CoverMost + CoverAcross;   // (...so none further off than this)

    /// <summary>How far a point is off the skin under the hand (negative: in it), and which way the skin faces there: your
    /// own by its drawn triangles (SkinMesh.cs), else by its points.</summary>
    private float SurfaceGap(Vector3 p, out Vector3 normal) {
        if(underMesh is not { } drawn) return PointsGap(p, out normal);
        normal = Vector3.UnitZ;
        return float.IsFinite(p.X + p.Y + p.Z) ? MeshGap(drawn, p, out normal) : SurfaceFar;
    }

    /// <summary>...a part of the hand that gives one way only (a finger opening, the palm lifting): how far off the skin along that.</summary>
    private float SurfaceAlong(Vector3 p, Vector3 way, out Vector3 normal) {
        if(underMesh is not { } drawn) return PointsGap(p, out normal);
        normal = way;
        return float.IsFinite(p.X + p.Y + p.Z + way.X + way.Y + way.Z) ? MeshAlong(drawn, p, way) : SurfaceFar;
    }

    /// <summary>...a part of a finger: how far off the skin, and which way is out of it.</summary>
    private float SurfaceOff(Vector3 p, Vector3 way, out Vector3 normal) {
        if(underMesh is not { } drawn) return PointsGap(p, out normal);
        normal = way;
        return float.IsFinite(p.X + p.Y + p.Z + way.X + way.Y + way.Z) ? MeshOff(drawn, p, way, out normal) : SurfaceFar;
    }

    /// <summary>How far a point is off the skin round the hand (negative: in it), and which way the skin faces there.
    /// Smooth: the skin points within reach of it, each for its own flat patch, the nearer the more.</summary>
    private float PointsGap(Vector3 p, out Vector3 normal) {
        normal = Vector3.UnitZ;
        ContactsAll();
        if(contactBoxesVersion != contactVersion) BuildContactBoxes();
        if(!contactBoxesOk || !float.IsFinite(p.X + p.Y + p.Z) || MathF.Abs(p.X) > 1e4f || MathF.Abs(p.Y) > 1e4f || MathF.Abs(p.Z) > 1e4f) return SurfaceFar;
        const int Most = 256;   // (within reach of one spot: a few dozen a layer, as SurfaceNear thins them)
        const float reach2 = SurfaceReach * SurfaceReach;
        Span<int> within = stackalloc int[Most];
        Span<float> weight = stackalloc float[Most];
        var count = 0;
        var first = -1;
        var firstD = float.MaxValue;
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
                        if(d < firstD) { firstD = d; first = i; }
                        if(d >= reach2 || count >= Most) continue;
                        var u = 1 - d / reach2;
                        within[count] = i;
                        weight[count++] = u * u * u;
                    }
                }
            }
        }
        if(first < 0) return SurfaceFar;
        // (by its nearest point alone: how far over that point's own flat patch - and, off to its side, half of how far
        // that is on top: past an edge it reads off the skin, more the further. One number that runs on into the smooth
        // one below: "this far off" or "that far in" by which side of the patch it was, a finger over thin skin - a
        // scalp under hair - read 3 cm off, closed, read in, opened, each frame)
        var facing = contactNormal[first];
        var distance = MathF.Sqrt(firstD);
        var over = Vector3.Dot(p - contactAt[first], facing);
        var plain = over + (distance - MathF.Abs(over)) * 0.5f;
        normal = facing;
        if(count == 0) return plain;
        // (which way the skin faces here: the nearest points', the nearest by far the most. By the single nearest one's
        // alone it turned all at once wherever that became another - over a crease, round an ear - and everything read
        // from it stepped with it)
        var lead = Vector3.Zero;
        var leadAll = 0f;
        for(var k = 0; k < count; k++) {
            var w = weight[k] * weight[k];
            w *= w;
            lead += contactNormal[within[k]] * w;
            leadAll += w;
        }
        if(lead.LengthSquared() > 0.09f * leadAll * leadAll) facing = Vector3.Normalize(lead);
        // (only the skin facing that way: the far side of something thin - a hand, an ear - would say "in the skin" for
        // a point lying on this side of it)
        float total = 0, gap = 0;
        var sum = Vector3.Zero;
        for(var k = 0; k < count; k++) {
            var n = contactNormal[within[k]];
            var same = Vector3.Dot(n, facing);
            if(same <= 0) continue;
            var w = weight[k] * same * same;
            total += w;
            gap += w * Vector3.Dot(p - contactAt[within[k]], n);
            sum += n * w;
        }
        if(total < 1e-6f) return plain;
        gap /= total;
        if(sum.LengthSquared() > 1e-10f) normal = Vector3.Normalize(sum);
        // (well off the skin few points are left within reach: over to the nearest one's say)
        var t = Math.Clamp((distance - SurfaceReach * 0.5f) / (SurfaceReach * 0.4f), 0f, 1f);
        t = t * t * (3 - 2 * t);
        return gap + (plain - gap) * t;
    }

    // ---------------------------------------------------------------- the skin kept under the hand

    private readonly List<(float D, int At)> surfacePicked = new();
    private (Vector3 At, Vector3 Normal, int Piece, int Index)[] surfaceLay = Array.Empty<(Vector3, Vector3, int, int)>();
    private int[] surfaceOfPiece = Array.Empty<int>();

    /// <summary>The skin for the hand to lie on, round where it landed: all of it near enough (not every n-th of a wider
    /// patch - under the fingers that left a point every few cm), the breasts and the butt too (<paramref name="glides"/>: with the
    /// points already. No hand comes to rest on a Lalafell's, but they're there under its fingers), and none that another piece lies over (the skin under a top:
    /// the hand lies on the top).</summary>
    private unsafe void SurfaceNear(Body body, hkaPose* pose, SkinCloud cloud, List<(int Index, Vector3 At, Vector3 Normal)> points, Vector3 anchorAt, List<int> near, bool glides) {
        var reach = SurfaceNearReach * SurfaceNearReach;
        for(var i = 0; i < cloud.Vertices.Count && !glides; i++) {
            var v = cloud.Vertices[i];
            if(v.Kind != ZoneKind.Breasts && v.Kind != ZoneKind.Butt) continue;
            if(!SkinPointNow(body, pose, cloud, v, out var at, out var normal) || normal == Vector3.Zero) continue;
            if(Vector3.DistanceSquared(at, anchorAt) < reach) points.Add((i, at, normal));
        }
        // one point a small cube of each piece (cubes at rest: the same ones wherever it lands, however it's posed) -
        // a belly has several to the cm, a forearm one: evened out, so no spot counts for more by being crowded
        var picked = surfacePicked;
        picked.Clear();
        var row = RowOf(cloud);
        row.Taking++;
        for(var k = 0; k < points.Count; k++) {
            var d = Vector3.DistanceSquared(points[k].At, anchorAt);
            if(d >= reach) continue;
            ref var taken = ref row.CubeSeen[row.Cube[points[k].Index]];
            if(taken == row.Taking) continue;
            taken = row.Taking;
            picked.Add((d, k));
        }
        if(picked.Count > SurfaceNearMost) {
            picked.Sort((a, b) => a.D.CompareTo(b.D));
            picked.RemoveRange(SurfaceNearMost, picked.Count - SurfaceNearMost);
        }
        // (side by side along one line, and each piece's own places in that, a piece at a time: each is only checked against the few next
        // to it of the other pieces)
        SortRoom(picked.Count);
        for(var u = 0; u < picked.Count; u++) sortBy[u] = points[picked[u].At].At.X;
        var along = SortBy(picked.Count);
        if(surfaceLay.Length < picked.Count) (surfaceLay, surfaceOfPiece) = (new (Vector3, Vector3, int, int)[SurfaceNearMost], new int[SurfaceNearMost]);
        var lay = surfaceLay.AsSpan(0, picked.Count);
        Span<int> from = stackalloc int[row.Pieces + 1], end = stackalloc int[row.Pieces + 1];
        from.Clear();
        for(var u = 0; u < lay.Length; u++) {
            var (index, at, normal) = points[picked[along[u]].At];
            lay[u] = (at, normal, row.Piece[index], index);
            from[lay[u].Piece + 1]++;
        }
        for(var p = 0; p < row.Pieces; p++) from[p + 1] += from[p];
        from.CopyTo(end);
        for(var u = 0; u < lay.Length; u++) surfaceOfPiece[end[lay[u].Piece]++] = u;
        foreach(var (at, normal, piece, index) in lay) {
            var covered = false;
            for(var p = 0; p < row.Pieces && !covered; p++) {
                if(p == piece) continue;
                while(from[p] < end[p] && lay[surfaceOfPiece[from[p]]].At.X < at.X - CoverFar) from[p]++;
                for(var w = from[p]; w < end[p] && !covered; w++) {
                    ref readonly var other = ref lay[surfaceOfPiece[w]];
                    var off = other.At - at;
                    if(off.X > CoverFar) break;
                    if(off.LengthSquared() > CoverFar * CoverFar) continue;
                    var over = Vector3.Dot(off, normal);
                    if(over < CoverLeast || over > CoverMost || Vector3.Dot(other.Normal, normal) < 0.3f) continue;
                    covered = !((off - normal * over).LengthSquared() > CoverAcross * CoverAcross);
                }
            }
            if(!covered) near.Add(index);
        }
    }

    // ---------------------------------------------------------------- the hand's own pads

    // what of a hand touches first, from its own skin at rest: the palm's skin standing furthest out in each of 3 x 3
    // patches (along the fingers, across, out of the palm - from the palm's middle), and up to three spots along the
    // underside of each finger bone
    private sealed class HandPads {
        public Vector3[] Palm = Array.Empty<Vector3>();
        public int Side;
        public bool Flip;   // (the palm's side as the setting had it when these were found)
        public readonly (HandPoint Point, int Part)[][] Digit = new (HandPoint, int)[5][];
    }

    private sealed class LaidHand {
        public readonly float[] Turn = new float[15];   // each digit's knuckle, middle and tip joint: turned this far off the hand shape's (radians, + onto the skin)
        public readonly float[] Held = new float[15];    // ...as kept: with the hand at rest it follows only once it's well off
        public readonly float[] Drawn = new float[15], Speed = new float[15];   // ...as drawn: eased there
        public float Still;                              // how much at rest the hand is (0 sliding or just come, 1 at rest)
        public readonly int[] PutOut = new int[5];       // ...and how many times each digit was put out of the skin since it is
        public readonly float[] Step = new float[15];    // how far each joint may be sent in a frame, with the way it was sent last (its sign)
        public readonly float[] Bends = Array.ConvertAll(new float[15], _ => float.NaN);   // ...and how far it's bent in all, as drawn (degrees; the fingers')
        public readonly float[] Most = Array.ConvertAll(new float[15], _ => float.NaN);    // ...and may be, by the fingers beside it
        public bool Near;                                // (any finger with skin near it, last frame)
        public Vector3 SeatTurn;                         // the palm's seat on the skin: turned this much off the spot's own facing (a turn's axis times its angle, the hand's model space)
        public float SeatLift;                           // ...and lifted this far off where the spot alone puts it
        public Vector3 SeatTurnSpeed;                    // (...how fast either's changing)
        public float SeatSpeed;
        public Vector3? SeatAt;                          // ...which was here at the last frame (far from there: another spot)
        public Vector3 TurnSpeed;                        // the whole hand's turn to a new way: how fast it's going (radians a second)
        // the hand shape eased from the last one to the one it has now
        public (string Joint, Quaternion K)[]? ShapeTo, ShapeNow;
        public readonly Dictionary<string, Quaternion> ShapeFrom = new();
        public float ShapeT = 1;
        public float Open, OpenFrom;                     // (how much of it is no shape: 1 all, eased along with it)
        public bool ShapeSeen;
    }

    private const float ShapeEase = 0.3f;   // (seconds from one hand shape to the next)

    /// <summary>The hand shape to pose this frame: the hold's, eased over from the one before it - one area's shape to
    /// the next sliding across them, or no shape (null: the fingers as the animation has them) to one. Set all at once
    /// a finger joint jumped up to 58 degrees in a frame (measured sliding over a tummy, 2026-12-21).</summary>
    private unsafe (string Joint, Quaternion K)[]? EasedShape(Body body, hkaPose* pose, int side, HandHold hold, (string Joint, Quaternion K)[]? shape, float dt) {
        var laid = laidHands.GetOrCreateValue(hold);
        if(!laid.ShapeSeen) { laid.ShapeSeen = true; laid.ShapeTo = laid.ShapeNow = shape; laid.ShapeT = 1; laid.Open = shape == null ? 1 : 0; }
        if(!ReferenceEquals(laid.ShapeTo, shape)) {
            laid.ShapeFrom.Clear();
            if(laid.ShapeNow != null) foreach(var (joint, k) in laid.ShapeNow) laid.ShapeFrom[joint] = k;
            laid.ShapeTo = shape;
            laid.ShapeT = 0;
            laid.OpenFrom = laid.Open;
        }
        if(laid.ShapeT >= 1) return laid.ShapeNow = shape;
        laid.ShapeT = MathF.Min(1, laid.ShapeT + Math.Clamp(dt, 0, 0.1f) / ShapeEase);
        var t = laid.ShapeT * laid.ShapeT * (3 - 2 * laid.ShapeT);
        laid.Open = laid.OpenFrom + ((shape == null ? 1 : 0) - laid.OpenFrom) * t;
        // (a joint only one of the two sets: from, or to, where the animation has it now. No turn at all isn't that: it
        // poses the joint as the skeleton rests)
        var s = SideName[side];
        var hand = BoneIndex(body, pose, $"j_te_{s}");
        if(!Read(pose, hand, out _, out var handNow)) return laid.ShapeNow = shape;
        var back = Quaternion.Inverse(handNow * Quaternion.Inverse(RestTurn(pose, hand)));
        static bool Sets((string Joint, Quaternion K)[]? shape, string joint) {
            if(shape != null) foreach(var entry in shape) if(entry.Joint == joint) return true;
            return false;
        }
        var count = shape?.Length ?? 0;
        foreach(var joint in laid.ShapeFrom.Keys) if(!Sets(shape, joint)) count++;
        var mixed = new (string Joint, Quaternion K)[count];
        var at = 0;
        if(shape != null)
            foreach(var (joint, k) in shape)
                mixed[at++] = (joint, Quaternion.Slerp(laid.ShapeFrom.TryGetValue(joint, out var from) ? from : AsPosed(body, pose, back, $"{joint}_{s}"), k, t));
        foreach(var (joint, from) in laid.ShapeFrom)
            if(!Sets(shape, joint)) mixed[at++] = (joint, Quaternion.Slerp(from, AsPosed(body, pose, back, $"{joint}_{s}"), t));
        return laid.ShapeNow = mixed;
    }

    /// <summary>(A finger joint as it's posed now, as a hand shape would say it: against the hand, off its rest.)</summary>
    private unsafe Quaternion AsPosed(Body body, hkaPose* pose, Quaternion back, string name) {
        var bone = BoneIndex(body, pose, name);
        return Read(pose, bone, out _, out var now) ? Quaternion.Normalize(back * now * Quaternion.Inverse(RestTurn(pose, bone))) : Quaternion.Identity;
    }

    private readonly ConditionalWeakTable<SkinCloud, HandPads?[]> handPads = new();
    private readonly ConditionalWeakTable<HandHold, LaidHand> laidHands = new();
    private static readonly string[] Digits = { "hito", "naka", "kusu", "ko", "oya" };

    private HandPads? PadsOf(nint actor, int side) {
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done || cloud.Hand[side].Count <= 20) return null;
        var both = handPads.GetValue(cloud, _ => new HandPads?[2]);
        if(both[side] is { } has && has.Flip == config.FlipPalm) return has;
        return both[side] = MakePads(cloud, side);
    }

    private HandPads MakePads(SkinCloud cloud, int side) {
        var pads = new HandPads { Side = side, Flip = config.FlipPalm };
        for(var i = 0; i < 5; i++) pads.Digit[i] = Array.Empty<(HandPoint, int)>();
        var s = SideName[side];
        var hand = $"j_te_{s}";
        if(!cloud.Rest.TryGetValue(hand, out var wrist) || !cloud.Rest.TryGetValue($"j_naka_a_{s}", out var middle) ||
           !cloud.Rest.TryGetValue($"j_hito_a_{s}", out var index) || !cloud.Rest.TryGetValue($"j_ko_a_{s}", out var little)) return pads;
        // (the palm's frame as PalmNormal makes it, on the rest pose)
        var f = middle.At - wrist.At;
        var length = f.Length();
        var n = Vector3.Cross(f, index.At - little.At);
        if(length < 1e-4f || n.LengthSquared() < 1e-10f) return pads;
        f /= length;
        n = Vector3.Normalize(n) * (side == 0 ? 1 : -1) * (config.FlipPalm ? -1 : 1);
        var across = Vector3.Cross(n, f);
        var centre = Vector3.Lerp(wrist.At, middle.At, 0.6f);
        var palm = new List<Vector3>();
        float y0 = float.MaxValue, y1 = float.MinValue;
        foreach(var hp in cloud.Hand[side]) {
            if(hp.Top != hand) continue;
            var rel = hp.Rest - centre;
            var at = new Vector3(Vector3.Dot(rel, f), Vector3.Dot(rel, across), Vector3.Dot(rel, n));
            if(at.Z <= 0 || at.X < -0.6f * length || at.X > 0.45f * length) continue;   // (the palm's side, wrist to knuckles)
            palm.Add(at);
            y0 = MathF.Min(y0, at.Y); y1 = MathF.Max(y1, at.Y);
        }
        if(palm.Count >= 9 && y1 - y0 > 1e-4f) {
            var best = new Vector3?[9];
            foreach(var at in palm) {
                var cell = Math.Min(2, (int)((at.X + 0.6f * length) / (1.05f * length) * 3)) * 3 + Math.Min(2, (int)((at.Y - y0) / (y1 - y0) * 3));
                if(best[cell] is not { } has || at.Z > has.Z) best[cell] = at;
            }
            var found = new List<Vector3>();
            foreach(var at in best) if(at is { } pad) found.Add(pad);
            // (...and the roots of the four fingers: they go where the palm does - left out, the palm came down on a round
            // shoulder with the little finger's side a centimetre in it)
            for(var i = 0; i < 4; i++) {
                string root = $"j_{Digits[i]}_a_{s}", next = $"j_{Digits[i]}_b_{s}";
                if(!cloud.Rest.TryGetValue(root, out var from) || !cloud.Rest.TryGetValue(next, out var to)) continue;
                var line = to.At - from.At;
                Vector3? lowest = null;
                foreach(var hp in cloud.Hand[side]) {
                    if(hp.Top != root) continue;
                    var t = Vector3.Dot(hp.Rest - from.At, line) / MathF.Max(line.LengthSquared(), 1e-8f);
                    if(t < 0 || t > 0.4f) continue;
                    var rel = hp.Rest - centre;
                    var at = new Vector3(Vector3.Dot(rel, f), Vector3.Dot(rel, across), Vector3.Dot(rel, n));
                    if(at.Z > 0 && (lowest is not { } has || at.Z > has.Z)) lowest = at;
                }
                if(lowest is { } pad) found.Add(pad);
            }
            pads.Palm = found.ToArray();
        }
        for(var i = 0; i < 5; i++) {
            string nameA = $"j_{Digits[i]}_a_{s}", nameB = $"j_{Digits[i]}_b_{s}", nameC = $"iv_{Digits[i]}_c_{s}";
            if(!cloud.Rest.TryGetValue(nameA, out var a) || !cloud.Rest.TryGetValue(nameB, out var b)) continue;
            var hasC = cloud.Rest.TryGetValue(nameC, out var c);
            var found = new List<(HandPoint, int)>();
            for(var part = 0; part < (hasC ? 3 : 2); part++) {
                var name = part == 0 ? nameA : part == 1 ? nameB : nameC;
                var from = part == 0 ? a.At : part == 1 ? b.At : c.At;
                // its line: to the next joint - the last bone's, to its skin furthest from its joint
                var to = part == 0 ? b.At : c.At;
                if(part == (hasC ? 2 : 1)) {
                    var furthest = 0f;
                    to = from;
                    foreach(var hp in cloud.Hand[side]) {
                        if(hp.Top != name) continue;
                        var d = Vector3.DistanceSquared(hp.Rest, from);
                        if(d > furthest) { furthest = d; to = hp.Rest; }
                    }
                }
                var line = to - from;
                var span = line.Length();
                if(span < 1e-4f) continue;
                line /= span;
                // (not the skin right at the knuckle: that sits where the palm is whatever the finger does)
                var low = part == 0 ? 0.4f : 0.15f;
                var bins = new (HandPoint? Point, float Out)[3];
                foreach(var hp in cloud.Hand[side]) {
                    if(hp.Top != name) continue;
                    var rel = hp.Rest - from;
                    var t = Vector3.Dot(rel, line) / span;
                    if(t < low || t > 1.05f) continue;
                    var bin = Math.Min(2, (int)((t - low) / (1.05f - low) * 3));
                    var outOf = Vector3.Dot(rel, n);
                    if(bins[bin].Point == null || outOf > bins[bin].Out) bins[bin] = (hp, outOf);
                }
                foreach(var bin in bins) if(bin.Point != null) found.Add((bin.Point, part));
            }
            pads.Digit[i] = found.ToArray();
        }
        return pads;
    }

    // ---------------------------------------------------------------- the palm seated on the skin

    /// <summary>Seats the palm on the skin under the whole of it: from where it would go by the spot alone (the palm's
    /// middle at <paramref name="palmAt"/>, the skin facing <paramref name="outWay"/>), turned to the skin as it lies
    /// under the palm's pads and lifted (or let down) until they rest on it - <paramref name="lift"/> off it. Kept from
    /// frame to frame and eased: each frame only what's still wrong is put right, a part of it. Worked out whole each
    /// frame it came out one way, then the other, the hand shaking on a head at rest - and stepped with every new spot
    /// slid to. Everything in the hand's model space.</summary>
    private void SeatPalm(nint actor, int side, HandHold hold, Vector3 fingerWay, float lift, float grow, float dt, ref Vector3 palmAt, ref Vector3 outWay) {
        if(PadsOf(actor, side) is not { } pads || pads.Palm.Length < 4) return;
        using var timing = Time("hands: palm on skin");
        var laid = laidHands.GetOrCreateValue(hold);
        if(hold.SmoothFingers != Vector3.Zero) fingerWay = hold.SmoothFingers;   // (the fingers as drawn)
        // (another spot - clicked, or a resting spot picked or hopped to: seated there at once, before the hand sets off
        // for it. Eased there too, the way's end crept on 2 cm under the hand coming to it, measured)
        var moved = laid.SeatAt is { } was ? Vector3.Distance(was, palmAt) : float.MaxValue;
        var fresh = moved > SeatNew;
        laid.SeatAt = palmAt;
        laid.Still = fresh || !laid.Near ? 0 : Math.Clamp(laid.Still + (moved > LaySlides * dt ? -dt / LayStirs : dt / LaySettles), 0, 1);
        if(laid.Still <= 0) Array.Clear(laid.PutOut);
        laid.Near = false;
        if(fresh) {
            (laid.SeatTurn, laid.SeatLift, laid.SeatTurnSpeed, laid.SeatSpeed) = (Vector3.Zero, 0, Vector3.Zero, 0);
            for(var left = SeatAtOnce; left > 0; left--) SeatStep(pads, laid, fingerWay, lift, grow, 0.5f, palmAt, outWay);
        } else {
            // (sprung, not a part of the way each frame: over an ear or a jaw what's wrong changes all at once, and the hand jolted)
            var (turnWas, liftWas) = (laid.SeatTurn, laid.SeatLift);
            SeatStep(pads, laid, fingerWay, lift, grow, 1, palmAt, outWay);
            var (turnTo, liftTo) = (laid.SeatTurn, laid.SeatLift);
            dt = Math.Clamp(dt, 0, 0.1f);
            Ease(ref liftWas, ref laid.SeatSpeed, liftTo, SeatRate, dt);
            for(var k = 0; k < 3; k++) {
                float at = turnWas[k], speed = laid.SeatTurnSpeed[k];
                Ease(ref at, ref speed, turnTo[k], SeatRate, dt);
                turnWas[k] = at;
                laid.SeatTurnSpeed[k] = speed;
            }
            (laid.SeatTurn, laid.SeatLift) = (turnWas, liftWas);
        }
        outWay = SeatTurned(laid, outWay);
        palmAt += outWay * laid.SeatLift;
    }

    // (a way, as the palm's seated so far)
    private static Vector3 SeatTurned(LaidHand laid, Vector3 way) {
        var angle = laid.SeatTurn.Length();
        return angle > 1e-5f ? Vector3.Transform(way, Quaternion.CreateFromAxisAngle(laid.SeatTurn / angle, angle)) : way;
    }

    /// <summary>One step of the palm's seat: <paramref name="part"/> of what's still wrong with it put right.</summary>
    private void SeatStep(HandPads pads, LaidHand laid, Vector3 fingerWay, float lift, float grow, float part, Vector3 palmAt, Vector3 outWay) {
        var seated = SeatTurned(laid, outWay);
        var at = palmAt + seated * laid.SeatLift;
        var f = fingerWay - seated * Vector3.Dot(fingerWay, seated);
        if(f.LengthSquared() < 1e-6f) return;
        f = Vector3.Normalize(f);
        var n = -seated;
        var across = Vector3.Cross(n, f);
        // each pad's gap, and the flat that fits them best: gap = a + b x + c y
        Span<float> lowest = stackalloc float[16];   // (every pad's gap, the lowest first)
        var pressed = 0;
        float count = 0, sx = 0, sy = 0, sxx = 0, sxy = 0, syy = 0, sg = 0, sgx = 0, sgy = 0;
        foreach(var pad in pads.Palm) {
            float x = pad.X * grow, y = pad.Y * grow;
            var g = SurfaceAlong(at + f * x + across * y + n * (pad.Z * grow), seated, out _);
            if(g >= SurfaceReach || pressed >= lowest.Length) continue;   // (no skin under that pad: off the body's edge - no say)
            var slot = pressed++;
            while(slot > 0 && lowest[slot - 1] > g) { lowest[slot] = lowest[slot - 1]; slot--; }
            lowest[slot] = g;
            count++; sx += x; sy += y; sxx += x * x; sxy += x * y; syy += y * y; sg += g; sgx += g * x; sgy += g * y;
        }
        var det = count * (sxx * syy - sxy * sxy) - sx * (sx * syy - sxy * sy) + sy * (sx * sxy - sxx * sy);
        // (most of the palm with skin under it: half off an edge, or in a fold, the flat through what's left of it says
        // little - turned by that the palm tipped over as far as it could, and the hand went into the skin fingers first)
        if(count >= SeatPadsLeast && MathF.Abs(det) > 1e-12f) {
            var b = (count * (sgx * syy - sxy * sgy) - sg * (sx * syy - sxy * sy) + sy * (sx * sgy - sgx * sy)) / det;
            var c = (count * (sxx * sgy - sgx * sxy) - sx * (sx * sgy - sgx * sy) + sg * (sx * sxy - sxx * sy)) / det;
            // (the skin falling away toward the fingers: it faces that way - the palm turns onto it. By 20 degrees at most)
            laid.SeatTurn += Vector3.Cross(seated, f * Math.Clamp(b, -0.6f, 0.6f) + across * Math.Clamp(c, -0.6f, 0.6f)) * part;
            var angle = laid.SeatTurn.Length();
            if(angle > SeatTurnMost) laid.SeatTurn *= SeatTurnMost / angle;
        } else laid.SeatTurn *= 1 - part;   // (nothing to go by: back to the spot's own facing)
        if(pressed > 0) {
            // (seated on its middle pad, by height: on the lowest ones, the ball of the thumb alone held the whole palm a
            // centimetre off the skin, and the fingers had to reach down for it. The lowest no deeper in than this: on a
            // head - an ear, a jaw under the palm - it went a centimetre in)
            var up = lift + MathF.Max(PalmRests - lowest[pressed / 2], -PalmSinks - lowest[0]);
            // (...but half the pads no further off the skin than this: in a fold - the top of a thigh against the hip - a
            // corner of the palm is in the one side of it whatever's done, and going by that corner alone the whole
            // hand hung in the air over the other)
            up = MathF.Min(up, PalmFloats + lift - lowest[pressed / 2]);
            laid.SeatLift = Math.Clamp(laid.SeatLift + up * part, -0.025f, 0.025f);
        } else laid.SeatLift *= 1 - part;
    }

    /// <summary>The part of a turn of the whole hand taken this frame, sprung: it sets off gently and keeps its speed
    /// from one frame to the next. Faded in plainly, every new way for the hand (a spot slid to, another way for the
    /// fingers) began at full speed - a jolt each time.</summary>
    private Quaternion TurnSprung(HandHold hold, Quaternion whole, float dt) {
        var laid = laidHands.GetOrCreateValue(hold);
        whole = Quaternion.Normalize(whole);
        if(whole.W < 0) whole = Quaternion.Negate(whole);   // (the short way round)
        var sinHalf = MathF.Sqrt(MathF.Max(0, 1 - whole.W * whole.W));
        var togo = sinHalf > 1e-6f ? new Vector3(whole.X, whole.Y, whole.Z) / sinHalf * (2 * MathF.Acos(Math.Clamp(whole.W, -1, 1))) : Vector3.Zero;
        // (a long way round: no faster than a hand turns over - as if only this much were left, till it is)
        var far = togo.Length();
        if(far > HandTurnLead) togo *= HandTurnLead / far;
        // (critically damped, exact over the frame: off the goal by -togo now)
        var fade = MathF.Exp(-HandTurnSpring * dt);
        var pull = laid.TurnSpeed - togo * HandTurnSpring;
        var step = (pull * dt - togo) * fade + togo;
        laid.TurnSpeed = (laid.TurnSpeed - pull * (HandTurnSpring * dt)) * fade;
        var size = step.Length();
        return size > 1e-7f ? Quaternion.CreateFromAxisAngle(step / size, size) : Quaternion.Identity;
    }

    /// <summary>(The hand's turn set outright: no speed left over from before.)</summary>
    private void TurnStill(HandHold hold) {
        if(laidHands.TryGetValue(hold, out var laid)) laid.TurnSpeed = Vector3.Zero;
    }

    // ---------------------------------------------------------------- the fingers laid on the skin

    // how far each joint turns off the hand shape's own (degrees): the knuckle, the middle joint, the tip
    private static readonly float[] LayLowFinger = { -20, -20, -8 }, LayHighFinger = { 36, 42, 26 }, LayLowThumb = { -40, -15, -8 }, LayHighThumb = { 32, 36, 32 };
    private const float LayStepHold = 0.02f;                                        // (a radian of a joint's step counts as a pad this far off)
    private const float LayStepMore = 1.01f;                                       // (...at rest, this much further each frame it's sent the same way: any faster it ran into the skin again and again)
    private const float LayStepMost = 0.3f, LayStepLeast = 0.002f;                  // (radians: a joint goes for a place no further off than this)
    private const float LayChase = 0.015f, LayGiveUp = 0.035f;                      // skin this near is gone for; from here on less, none past this
    private const float LayPastStraight = 22f;                                      // (degrees a knuckle opens past straight at most)
    private const float LayDeep = 0.005f;                                          // (a pad this far in: opened, less and less by which way the skin nearest it faces - not at all from twice this)
    private const float LayGives = 0.0025f;                                        // (how little a pad gives way into the skin for what else the finger wants: none, all but)
    // with the hand at rest a finger keeps where it is till it's this far off where it'd go (degrees: closed too far, open too far). The body
    // breathes under it, a millimetre or two: followed, the fingers ticked like a clock
    private const float LayRestIn = 0.6f, LayRestOut = 3.5f, LayRestSinks = 2.5f;  // (...and goes the rest of the way at this many degrees a second)
    private const float LayRestShy = 0.25f, LayShoved = 1f;                        // (...this much of that each time it was put out of the skin by more than so many degrees: in a crease it went in and was put out for ever)
    private const float LaySlides = 0.045f, LayStirs = 0.1f, LaySettles = 0.5f;    // (the palm's spot moving faster than this, m a second: sliding; seconds till it's all that; ...and till it's at rest)
    private const float LayThumbBehind = 10f, LayThumbOver = 45f;                  // (degrees the thumb opens past the palm's flat at most, and closes over the palm...)
    private const float LayThumbOut = 45f, LayThumbTip = 40f;                      // (...and stands out from the fingers' way, and its tip bends. The game's own open hands: 38, 26 in nine of ten)
    // one hand, not four fingers: a joint never closed more than so many degrees further than the same one of the finger beside it (the
    // knuckle, the middle joint, the tip), and a knuckle no more than this ahead of its own middle joint - as 98 in 100 of the game's own
    // hands have it. Only ever by opening the one that's closed further: that's off the skin, whatever's under it
    private static readonly float[] LayApart = { 14, 18, 18 }, LayAcross = { 0, 1, 1.6f, 2.1f };   // (...this many times that to one so many fingers off)
    private const float LayApartSlack = 3f;                                        // (...let go again only once they've closed by more than this: with none, one finger's small moves were all four's)
    private const float LayLeads = 40f, LayLeadsArm = 0.05f;                       // (...weighed as a pad this far from the joint, metres)
    // what holds a joint back: a radian of it counts as a pad this far off the skin (metres)...
    private const float LayOwnPose = 0.004f;                                       // ...off the hand shape's own bend
    private const float LayTogether = 0.03f, LayTipShare = 0.5f;                   // ...the tip off this share of the middle joint's
    private const float LayAlike = 0.04f;                                          // ...off the finger beside it
    private const float LayDrawRate = 18f;                                         // (the drawn joint's ease to where it's worked out to be)
    private const float SeatRate = 14f;                                            // (a second: how quickly the palm's seat is put right)
    private const float LayClearHold = 0.002f;              // (a pad further in than this: out at once; a radian of a joint counts as this far off, doing so)
    private const int LayClearSteps = 2;
    private const float LayClearLeast = 0.001f;
    private const float LayOutMost = 5f;                                                 // (radians a second: ...no quicker than this)
    private const float LayOutRest = 0.1f;                                         // (...at rest this much of that: put out of a breath's worth of skin at full speed, a finger on a still hand jumped)
    private const float SeatNew = 0.03f;                                           // (the spot this far from the last frame's: another spot, the palm seated on it at once...)
    private const int SeatAtOnce = 10;                                             // (...in this many steps, half of what's wrong each)
    private const float SeatTurnMost = 0.35f;                                      // (radians: turned this far off the spot's own facing at most)
    private const int SeatPadsLeast = 9;                                           // (of the palm's thirteen pads: this many with skin under them, or it isn't turned by them)
    private const float PalmFloats = 0.01f;                                        // (half the palm's pads: this far off the skin at most)
    private const float HandTurnSpring = 22f;                                      // (a second: the whole hand's turn to a new way - your own hand)
    private const float HandTurnLead = 0.65f;                                      // (radians: ...and further off than this it goes no faster - 300 degrees a second)
    private const float PalmRests = 0.001f;                                        // (the palm's middle pad, by height: this far off the skin...)
    private const float PalmSinks = 0.005f;                                        // (...and its lowest this far into it at most)
    private HandPads? layPads;
    private LaidHand? layHand;

    /// <summary>Whether this hand's fingers are laid on the skin joint by joint (its own skin read, the hold's kept turns at hand).</summary>
    private bool LayStart(nint actor, int side, HandHold hold) {
        layPads = PadsOf(actor, side);
        if(layPads == null) return false;
        layHand = laidHands.GetOrCreateValue(hold);
        return true;
    }

    /// <summary>A digit as the hand shape has it: its joints, and the axes they bend round.</summary>
    private struct DigitLine {
        public Vector3 A, B, C, End, HingeA, HingeB;   // (End: the way its last bone points)
        public int Joints;
        public bool Thumb;

        /// <summary>Where its joints and their axes are with each turned so far on, and the way each bone goes as the digit opens (off its back).</summary>
        public readonly void Turned(float a, float b, float c, Span<Vector3> pivots, Span<Vector3> hinges, Span<Vector3> opens, out Quaternion turnA, out Quaternion turnB, out Quaternion turnC) {
            turnA = Quaternion.CreateFromAxisAngle(HingeA, a);
            var atB = A + Vector3.Transform(B - A, turnA);
            var hingeB = SafeNormal(Vector3.Transform(HingeB, turnA), HingeB);
            turnB = Quaternion.CreateFromAxisAngle(hingeB, b);
            var hingeC = SafeNormal(Vector3.Transform(hingeB, turnB), HingeB);
            turnC = Joints > 2 ? Quaternion.CreateFromAxisAngle(hingeC, c) : Quaternion.Identity;
            (pivots[0], pivots[1], pivots[2]) = (A, atB, Joints > 2 ? atB + Vector3.Transform(A + Vector3.Transform(C - A, turnA) - atB, turnB) : atB);
            (hinges[0], hinges[1], hinges[2]) = (HingeA, hingeB, hingeC);
            var last = Vector3.Transform(Vector3.Transform(Vector3.Transform(End, turnA), turnB), turnC);
            for(var j = 0; j < Joints; j++) opens[j] = SafeNormal(Vector3.Cross(j < Joints - 1 ? pivots[j + 1] - pivots[j] : last, hinges[j]), Vector3.UnitY);
        }
    }

    /// <summary>The best step for three joints (m x = v, m symmetric) with each within what it has left. The limits put on after it
    /// instead, a finger open as far as it goes had its tip closed to make up for that - further into the skin.</summary>
    private static Vector3 Within(Vector3 m0, Vector3 m1, Vector3 m2, Vector3 v, Vector3 least, Vector3 most) {
        var x = Vector3.Zero;
        for(var round = 0; round < 16; round++) {
            if(m0.X > 1e-12f) x.X = Math.Clamp((v.X - m0.Y * x.Y - m0.Z * x.Z) / m0.X, least.X, most.X);
            if(m1.Y > 1e-12f) x.Y = Math.Clamp((v.Y - m1.X * x.X - m1.Z * x.Z) / m1.Y, least.Y, most.Y);
            if(m2.Z > 1e-12f) x.Z = Math.Clamp((v.Z - m2.X * x.X - m2.Y * x.Y) / m2.Z, least.Z, most.Z);
        }
        return x;
    }

    /// <summary>...with no pad of the digit in the skin, before anything it wants: <paramref name="offs"/>, how far each is off the skin;
    /// <paramref name="ways"/>, how much further off a radian of each joint takes it. (Weighed against the rest instead, it came to
    /// lie a little in the skin, was put out of it, went back in: a finger to and fro on a hand at rest.) The joints' limits before that.</summary>
    private static Vector3 WithinClear(Vector3 m0, Vector3 m1, Vector3 m2, Vector3 v, Vector3 least, Vector3 most, ReadOnlySpan<Vector3> ways, ReadOnlySpan<float> offs) {
        Vector3 c0 = Vector3.Cross(m1, m2), c1 = Vector3.Cross(m2, m0), c2 = Vector3.Cross(m0, m1);
        var det = Vector3.Dot(m0, c0);
        if(!(det > 1e-24f)) return Within(m0, m1, m2, v, least, most);
        (c0, c1, c2) = (c0 / det, c1 / det, c2 / det);   // (m's inverse, symmetric as well)
        var x = c0 * v.X + c1 * v.Y + c2 * v.Z;
        Span<float> push = stackalloc float[ways.Length];
        Vector3 stop = default;
        push.Clear();
        for(var round = 0; round < 12; round++) {
            // (each pad pushes only as hard as keeps it out, and never pulls)
            for(var k = 0; k < ways.Length; k++) {
                var w = ways[k];
                var moves = c0 * w.X + c1 * w.Y + c2 * w.Z;
                var was = push[k];
                push[k] = MathF.Max(0, was - (offs[k] + Vector3.Dot(w, x) + LayGives * was) / (Vector3.Dot(w, moves) + LayGives));
                x += moves * (push[k] - was);
            }
            for(var j = 0; j < 3; j++) {
                var moves = j == 0 ? c0 : j == 1 ? c1 : c2;
                var free = x[j] - stop[j] * moves[j];
                var now = (Math.Clamp(free, least[j], most[j]) - free) / moves[j];
                x += moves * (now - stop[j]);
                stop[j] = now;
            }
        }
        return Vector3.Clamp(x, least, most);
    }

    /// <summary>How much of being in the skin this far a digit is asked to put right: all of it where bending takes the pad out, none where it only
    /// goes along the skin (<paramref name="way"/>, how much further off a radian takes it, against <paramref name="moves"/>, how far it goes).
    /// Beside an edge - in under a sheet of hair, between arm and chest - it flew open for a millimetre no bend of it could put right.</summary>
    private static float ByBending(float off, Vector3 way, float moves) => off >= 0 ? off : off * SmoothStep(Math.Clamp((way.Length() / MathF.Max(moves, 1e-5f) - 0.2f) / 0.4f, 0, 1));

    /// <summary>A digit as it's about to be drawn, turned out of the skin this frame - as little as takes every pad out of it,
    /// each joint within what it opens.</summary>
    private void LayClear(in DigitLine line, (HandPoint Point, int Part)[] pads, ReadOnlySpan<Vector3> padAt, int i, ReadOnlySpan<float> low, Vector3 was, float most) {
        const float rad = MathF.PI / 180;
        Span<Vector3> pivots = stackalloc Vector3[3];
        Span<Vector3> hinges = stackalloc Vector3[3];
        Span<Vector3> opens = stackalloc Vector3[3];
        Span<Vector3> ways = stackalloc Vector3[pads.Length];
        Span<float> offs = stackalloc float[pads.Length];
        for(var left = LayClearSteps; left > 0; left--) {
            var x = new Vector3(layHand!.Drawn[i * 3], layHand.Drawn[i * 3 + 1], layHand.Drawn[i * 3 + 2]);
            line.Turned(x.X, x.Y, x.Z, pivots, hinges, opens, out var turnA, out var turnB, out var turnC);
            const float hold = LayClearHold * LayClearHold;
            var any = false;
            var count = 0;
            for(var k = 0; k < pads.Length; k++) {
                var bone = Math.Min(pads[k].Part, line.Joints - 1);
                if((line.Thumb && bone == 0) || float.IsNaN(padAt[k].X)) continue;
                var q = line.A + Vector3.Transform(padAt[k] - line.A, turnA);
                if(bone >= 1) q = pivots[1] + Vector3.Transform(q - pivots[1], turnB);
                if(bone >= 2) q = pivots[2] + Vector3.Transform(q - pivots[2], turnC);
                var g = SurfaceOff(Vector3.Transform(q, fingerDelta), SafeNormal(Vector3.TransformNormal(opens[line.Thumb ? 0 : bone], fingerDelta), Vector3.UnitY), out var skinOut) + LayClearLeast;
                if(g >= LayGiveUp) continue;
                any |= g < 0;
                var deep = underMesh != null ? 0 : Math.Clamp((-g - LayDeep) / LayDeep, 0, 1);   // (well inside: opened, whichever way the nearest skin faces)
                Vector3 way = default;
                var far = 0f;
                for(var j = 0; j <= bone; j++) {
                    var moves = Vector3.Cross(hinges[j], q - pivots[j]);
                    way[j] = Vector3.Dot(skinOut, moves) * (1 - deep) - moves.Length() * deep;
                    far += moves.LengthSquared();
                }
                g = ByBending(g, way, MathF.Sqrt(far));
                (ways[count], offs[count++]) = (way, g);
            }
            if(!any) return;
            // (only ever opened)
            var step = WithinClear(Vector3.UnitX * hold, Vector3.UnitY * hold, Vector3.UnitZ * hold, Vector3.Zero,
                Vector3.Min(Vector3.Zero, Vector3.Max(new Vector3(low[0], low[1], low[2]) * rad, was - new Vector3(most)) - x), Vector3.Zero, ways[..count], offs[..count]);
            if(layHand.Still >= 1 && MathF.Min(step.X, MathF.Min(step.Y, step.Z)) < -LayShoved * rad) layHand.PutOut[i]++;
            for(var j = 0; j < line.Joints; j++) {
                var at = i * 3 + j;
                layHand.Drawn[at] = x[j] + step[j];
                if(step[j] > -1e-5f) continue;
                layHand.Speed[at] = MathF.Min(layHand.Speed[at], 0);
                layHand.Held[at] = MathF.Min(layHand.Held[at], layHand.Drawn[at]);   // (and kept there: not straight back in)
            }
        }
    }

    /// <summary>One digit laid on the skin: its joints turned, together, to where all its pads come nearest the skin with
    /// it still bent as a finger bends (the tip with the middle joint, like the fingers beside it, no further off the
    /// hand shape than it has to) - a part of the way there each frame. Each joint for its own bone alone, the knuckle
    /// gave up on a round tummy and the tips went down by themselves: one finger hooked, the next one straight.
    /// Nothing near enough to lie on: back to the hand shape's own pose.</summary>
    private unsafe void LayDigit(Body body, hkaPose* pose, string s, int i, string digit, int a, int b, Vector3 pivotA, Vector3 pivotB,
        Vector3 hingeA, Vector3 hingeB, HashSet<int> touched, float dt, bool seen) {
        const float rad = MathF.PI / 180;
        var turns = layHand!.Turn;
        var c = BoneIndex(body, pose, $"iv_{digit}_c_{s}");
        if(!Read(pose, c, out var pivotC, out _)) c = -1;
        var joints = c >= 0 ? 3 : 2;
        var thumb = i == 4;
        Span<float> low = stackalloc float[3], high = stackalloc float[3];
        (thumb ? LayLowThumb : LayLowFinger).CopyTo(low);
        (thumb ? LayHighThumb : LayHighFinger).CopyTo(high);
        static float Bent(Vector3 from, Vector3 to, Vector3 hinge) => MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), hinge), Vector3.Dot(from, to)) / rad;
        if(thumb) {
            // (its tip opens as far as straight, and all of it a little past the palm's flat. By so much off the hand shape it
            // stood up off the hand, its tip bent back to its nail)
            var out1 = SafeNormal(pivotB - pivotA, Vector3.UnitX);
            if(HandFrame(body, pose, layPads!.Side, out _, out var facing, out _)) low[0] = Math.Clamp(-MathF.Asin(Math.Clamp(Vector3.Dot(out1, facing), -1, 1)) / rad - LayThumbBehind, low[0], 0);
            high[0] = Math.Clamp(LayThumbOver - MathF.Asin(Math.Clamp(Vector3.Dot(out1, facing), -1, 1)) / rad, low[0], high[0]);
            var tip = Bent(out1, LastWay(pose, b, out1), hingeB);
            low[1] = Math.Clamp(-tip, low[1], 0);
            high[1] = Math.Clamp(LayThumbTip - tip, low[1], high[1]);
        }
        var leads = float.MaxValue;
        if(!thumb && c >= 0) {
            // (a hand shape bent already - cupped over a shoulder: a finger opens as far as straight, however far that is off
            // it. By so much off the shape alone the little finger stayed bent, 3 cm deep in the shoulder)
            var along = HandFrame(body, pose, layPads!.Side, out var f, out _, out _) ? f : pivotB - pivotA;
            low[0] = MathF.Min(0, -Bent(along, pivotB - pivotA, hingeA) - LayPastStraight);
            Span<float> bent = stackalloc float[3];   // (each joint as the hand shape has it)
            (bent[0], bent[1], bent[2]) = (Bent(along, pivotB - pivotA, hingeA), Bent(pivotB - pivotA, pivotC - pivotB, hingeA), Bent(pivotC - pivotB, LastWay(pose, c, pivotC - pivotB), hingeA));
            low[1] = MathF.Min(0, -bent[1]);
            leads = (LayLeads + bent[1] - bent[0]) * rad;
            for(var j = 0; j < 3; j++) {
                var most = float.MaxValue;
                for(var other = 0; other < 4; other++)
                    if(other != i && !float.IsNaN(layHand.Bends[other * 3 + j])) most = MathF.Min(most, layHand.Bends[other * 3 + j] + LayApart[j] * LayAcross[Math.Abs(other - i)]);
                ref var kept = ref layHand.Most[i * 3 + j];
                kept = float.IsNaN(kept) || most == float.MaxValue ? most : Math.Clamp(kept, most - LayApartSlack, most);
                high[j] = MathF.Max(MathF.Min(high[j], kept - bent[j]), low[j]);
                layHand.Bends[i * 3 + j] = bent[j];   // (as drawn: added below)
            }
        }
        var pads = layPads!.Digit[i];
        Span<Vector3> padAt = stackalloc Vector3[pads.Length];
        DigitLine line = default;
        if(seen && pads.Length > 0) {
            Span<Vector3> pivots = stackalloc Vector3[3];
            Span<Vector3> hinges = stackalloc Vector3[3];
            Span<Vector3> opens = stackalloc Vector3[3];
            Span<Vector3> ways = stackalloc Vector3[pads.Length + 1];
            Span<float> offs = stackalloc float[pads.Length + 1];
            var known = 0;
            foreach(var (hp, _) in pads) padAt[known++] = HandPointNow(body, pose, hp, out var q, out _) ? q : new Vector3(float.NaN);
            line = new DigitLine { A = pivotA, B = pivotB, C = pivotC, End = LastWay(pose, c >= 0 ? c : b, c >= 0 ? pivotC - pivotB : pivotB - pivotA), HingeA = hingeA, HingeB = hingeB, Joints = joints, Thumb = thumb };
            {
                // (from where it's drawn, each frame. Worked on from its own last answer instead, that came to be on the far side of something
                // thin - a sheet of hair, a jaw - with the finger on this side of it: drawn into it and put out again, over and over)
                var x = new Vector3(layHand.Drawn[i * 3], layHand.Drawn[i * 3 + 1], layHand.Drawn[i * 3 + 2]);
                line.Turned(x.X, x.Y, x.Z, pivots, hinges, opens, out var turnA, out var turnB, out var turnC);
                // least squares over its joints (one Gauss-Newton step): every pad off the skin to it, against staying bent as a hand bends - and none in it
                var count = 0;
                Vector3 m0 = default, m1 = default, m2 = default, v = default;   // (m x = v, m symmetric)
                void Want(Vector3 way, float off, float weight) {   // (way . x = off)
                    m0 += way * (way.X * weight); m1 += way * (way.Y * weight); m2 += way * (way.Z * weight);
                    v += way * (off * weight);
                }
                for(var k = 0; k < pads.Length; k++) {
                    var bone = Math.Min(pads[k].Part, joints - 1);
                    // (the thumb's first bone is the ball of the thumb: part of the palm, pressed into the skin with it - no
                    // turn of the thumb takes it out, and going by it the thumb stood straight up off the hand)
                    if((thumb && bone == 0) || float.IsNaN(padAt[k].X)) continue;
                    var q = pivotA + Vector3.Transform(padAt[k] - pivotA, turnA);
                    if(bone >= 1) q = pivots[1] + Vector3.Transform(q - pivots[1], turnB);
                    if(bone >= 2) q = pivots[2] + Vector3.Transform(q - pivots[2], turnC);
                    // (a thumb's way out is its lift off the palm: its tip opens sideways, along the skin - well in, going that way
                    // the thumb sank 5 cm into a hip)
                    var g = SurfaceOff(Vector3.Transform(q, fingerDelta), SafeNormal(Vector3.TransformNormal(opens[thumb ? 0 : bone], fingerDelta), Vector3.UnitY), out var skinOut);   // (where that pad is drawn)
                    if(g >= LayGiveUp) continue;
                    layHand.Near = true;
                    // (well inside, the nearest skin may be a shoulder's far side: the finger opened, whichever way that takes it)
                    var deep = underMesh != null ? 0 : Math.Clamp((-g - LayDeep) / LayDeep, 0, 1);
                    // (far off it: less and less)
                    var weight = g > LayChase ? 1 - (g - LayChase) / (LayGiveUp - LayChase) : 1;
                    // (how much further off the skin a radian of each joint takes it: by where it is from the joint and which
                    // way the skin faces there, not taken as "opening is away from the skin" - in a fold the skin beside a
                    // finger faces along the palm)
                    var far = 0f;
                    float Moves(int j, Span<Vector3> pivots, Span<Vector3> hinges) {
                        if(j > bone) return 0;
                        var way = Vector3.Cross(hinges[j], q - pivots[j]);
                        far += way.LengthSquared();
                        return Vector3.Dot(skinOut, way) * (1 - deep) - way.Length() * deep;
                    }
                    var way = new Vector3(Moves(0, pivots, hinges), Moves(1, pivots, hinges), Moves(2, pivots, hinges));
                    (ways[count], offs[count++]) = (way, ByBending(g, way, MathF.Sqrt(far)));
                    if(g > 0) Want(way, -MathF.Min(g, 0.02f), weight);
                }
                // (no further than what the skin right there says: beside an edge a millimetre asked for a radian, and past it for the same back)
                if(count > 0) {
                    Want(Vector3.UnitX, 0, LayStepHold * LayStepHold);
                    Want(Vector3.UnitY, 0, LayStepHold * LayStepHold);
                    Want(Vector3.UnitZ, 0, LayStepHold * LayStepHold);
                }
                // (bent as the hand shape has it where nothing asks for more)
                Want(Vector3.UnitX, -x.X, LayOwnPose * LayOwnPose);
                Want(Vector3.UnitY, -x.Y, LayOwnPose * LayOwnPose);
                Want(Vector3.UnitZ, -x.Z, LayOwnPose * LayOwnPose);
                if(!thumb) {
                    if(c >= 0) (ways[count], offs[count++]) = (new Vector3(-LayLeadsArm, LayLeadsArm, 0), (leads + x.Y - x.X) * LayLeadsArm);
                    // (one tendon bends the two end joints: the tip about half of what the middle joint does)
                    Want(new Vector3(0, -LayTipShare, 1), LayTipShare * x.Y - x.Z, LayTogether * LayTogether);
                    // (...and a finger doesn't go its own way from the ones beside it)
                    for(var beside = i - 1; beside <= i + 1; beside += 2) {
                        if(beside is < 0 or > 3) continue;
                        Want(Vector3.UnitX, turns[beside * 3] - x.X, LayAlike * LayAlike);
                        Want(Vector3.UnitY, turns[beside * 3 + 1] - x.Y, LayAlike * LayAlike);
                        Want(Vector3.UnitZ, turns[beside * 3 + 2] - x.Z, LayAlike * LayAlike);
                    }
                }
                var step = WithinClear(m0, m1, m2, v, new Vector3(low[0], low[1], low[2]) * rad - x, new Vector3(high[0], high[1], high[2]) * rad - x, ways[..count], offs[..count]);
                for(var j = 0; j < joints; j++) {
                    // (at rest, sent the other way than last frame: half as far. With a pad right at an edge it was wide open to one side of
                    // it and closed to the other, a degree apart: a thumb trembled there)
                    ref var last = ref layHand.Step[i * 3 + j];
                    var most = layHand.Still < 1 || last == 0 ? LayStepMost : Math.Clamp(MathF.Abs(last) * (last * step[j] < 0 ? 0.5f : LayStepMore), LayStepLeast, LayStepMost);
                    last = MathF.CopySign(most, step[j]);
                    turns[i * 3 + j] = Math.Clamp(x[j] + Math.Clamp(step[j], -most, most), low[j] * rad, high[j] * rad);
                }
            }
        }
        // turned in order: the knuckle, the middle joint round its hinge as the knuckle left it, the tip as both left it
        // (drawn eased: a joint sets off and stops gently whatever the skin under it does - but never into the skin: eased out of it
        // as well, rubbing a belly one fingertip in three was 8 mm and more in it, up to 5 cm)
        var drawn = new Vector3(layHand.Drawn[i * 3], layHand.Drawn[i * 3 + 1], layHand.Drawn[i * 3 + 2]);
        var rest = layHand.Still * layHand.Still * (3 - 2 * layHand.Still) * rad;
        var sinks = LayRestSinks * rad * dt * MathF.Pow(LayRestShy, layHand.PutOut[i]);
        for(var j = 0; j < joints; j++) {
            ref var held = ref layHand.Held[i * 3 + j];
            held += Math.Clamp(turns[i * 3 + j] - held, -LayRestSinks * rad * dt, sinks);
            held = Math.Clamp(held, layHand.PutOut[i] > 0 ? float.MinValue : turns[i * 3 + j] - LayRestOut * rest, turns[i * 3 + j] + LayRestIn * rest);
            Ease(ref layHand.Drawn[i * 3 + j], ref layHand.Speed[i * 3 + j], held, LayDrawRate, dt);
        }
        if(seen && pads.Length > 0) LayClear(line, pads, padAt, i, low, drawn, LayOutMost * dt * (layHand.Still < 1 ? 1 : LayOutRest));
        if(!thumb) for(var j = 0; j < 3; j++) layHand.Bends[i * 3 + j] += layHand.Drawn[i * 3 + j] / rad;
        var carried = Quaternion.Identity;
        for(var j = 0; j < joints; j++) {
            var angle = layHand.Drawn[i * 3 + j];
            var bone = j == 0 ? a : j == 1 ? b : c;
            if(MathF.Abs(angle) < 1e-4f || !Read(pose, bone, out var pivot, out _)) continue;
            var turn = Quaternion.CreateFromAxisAngle(j == 0 ? hingeA : SafeNormal(Vector3.Transform(hingeB, carried), hingeB), angle);
            RotateSubtree(body, pose, bone, pivot, turn, touched);
            carried = Quaternion.Normalize(turn * carried);
        }
    }
}
