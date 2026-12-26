using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>A place on someone's skin between Slappy's skin points: at rest, going with its bones as a SkinVertex does. For
/// the reading of the skin its slots are numbers in - known by its number, not held on to: kept cum has these for as long
/// as it stays. Never changed once made.</summary>
internal sealed class OwnPoint(Vector3 rest, Vector3 restNormal, int[] slots, float[] weights, SkinCloud cloud) {
    public readonly Vector3 Rest = rest, RestNormal = restNormal;
    public readonly int[] Slots = slots;           // (into SkinCloud.BoneNames)
    public readonly float[] Weights = weights;     // (1 together)
    public readonly string[] Bones = Array.ConvertAll(slots, s => cloud.BoneNames[s]);
    public readonly int Read = cloud.Read;
    public readonly string Signature = cloud.Signature;

    /// <summary>A bone's slot in a reading of the skin, -1 none. (Looked up in a list made once: BoneNames itself is never added
    /// to here - a worker reads it.)</summary>
    internal static int SlotOf(SkinCloud skin, string bone) {
        if(skin.Slots is not { } known) {
            known = new(skin.BoneNames.Count);
            for(var i = 0; i < skin.BoneNames.Count; i++) known[skin.BoneNames[i]] = i;
            skin.Slots = known;
        }
        return known.TryGetValue(bone, out var slot) ? slot : -1;
    }

    /// <summary>The same place in another reading of the same clothes (null: others, or a bone it hasn't).</summary>
    public OwnPoint? In(SkinCloud other) {
        if(other.Read == Read) return this;
        if(Signature.Length == 0 || other.Signature != Signature) return null;
        var there = Array.ConvertAll(Bones, b => SlotOf(other, b));
        return Array.IndexOf(there, -1) >= 0 ? null : new(Rest, RestNormal, there, Weights, other);
    }
}

// What a climax's blobs and ropes meet on their way (Shots.cs, CumStrands.cs). With Settings.MeasuredSpots on: the body as
// it's drawn, skin and clothes, as APE has its surface - whoever's is met first along the way. Where it's met is a point of
// its own then (OwnPoint), beside one of Slappy's skin points (what's sent, kept, and put back on other clothes). Someone
// with no surface (yet), or no skin read: Slappy's skin points, as with the setting off.
//  - (UI) UpdateMeasured asks for the surfaces of those in shotPeople and in a DPS with you;
//  - (the bone update) all the rest here.
internal sealed class ShotHits(SkinNow skinNow, Func<bool> measuredSpots, Func<HashSet<(nint From, nint On)>> refusedShots) {
    /// <summary>Where a piece landed: whose skin, which of its points (in which reading of it), where (world) and the way it
    /// faces - and the place itself, where it was met on the measured body.</summary>
    internal readonly record struct ShotLanding(nint Actor, int Vertex, int Read, Vector3 At, Vector3 Normal, OwnPoint? Own);

    /// <summary>(The bone update's) someone's surface as posed this frame.</summary>
    private sealed class ShotBody {
        public int Frame = -1;
        public PosedHits? Posed;         // (null: no surface this frame. It holds on to the surface it was last set to)
        public MeasuredNeeds? Needs;     // (what goes with that very surface: its Take)
    }

    // (whoever the shots in the air could land on, for the UI to have measured: written by the bone update, a new array each time)
    private volatile nint[] shotPeople = [];
    private readonly Dictionary<nint, ShotBody> shotBodies = ByAddress.Map<ShotBody>();

    /// <summary>Whose a piece is: its shooter - none set, yours.</summary>
    internal static nint ShooterOf(nint from) => from != 0 ? from : SelfActor()?.Address ?? 0;

    internal IReadOnlyList<nint> People => shotPeople;
    internal nint[] Targets(List<nint> list) => Spare.Same(shotPeople, list);

    private const float ShotLooksWithin = 2.5f;    // (m from the way: whoever's further isn't looked at)
    private const float ShotPointWithin = 0.08f;   // (m, at rest: the skin point a landed piece also has is this near, or it doesn't land)

    /// <summary>(The bone update) nothing in the air any more: nobody's surface held on to.</summary>
    internal void ShotsOver() {
        shotPeople = [];
        shotBodies.Clear();
    }

    /// <summary>(The bone update) who the shots can land on this frame: said to the UI, and whoever isn't among them any more let go of.</summary>
    internal void ShotsAt(nint[] targets) {
        shotPeople = targets;
        foreach(var actor in shotBodies.Keys) if(!measuredSpots() || Array.IndexOf(targets, actor) < 0) shotBodies.Remove(actor);
    }

    /// <summary>A piece's way this frame against everyone it could land on (<paramref name="shooter"/>: whose it is;
    /// <paramref name="skip"/>: left out - the shooter while it's barely out of the tip). Measured: whoever's met first along
    /// it. The setting off: the first of the list it meets.</summary>
    internal bool ShotHit(nint[] targets, nint shooter, nint skip, Vector3 from, Vector3 to, float reach, out ShotLanding hit) {
        hit = default;
        var first = float.MaxValue;
        var refused = refusedShots();
        var whose = refused.Count > 0 ? ShooterOf(shooter) : 0;
        foreach(var target in targets) {
            if(target == 0 || target == skip) continue;
            if(whose != 0 && refused.Contains((whose, target))) continue;   // (their Touch is off for whoever it's from)
            if(!measuredSpots()) {
                if(!ShotHitSkin(target, from, to, reach, target == shooter, out var vertex, out var at, out var normal, out var read, out _)) continue;
                hit = new(target, vertex, read, at, normal, null);
                return true;
            }
            if(ShotFarFrom(target, from, to) || !ShotHitOne(target, target == shooter, from, to, reach, out var one, out var along) || along >= first) continue;
            first = along;
            hit = one;
        }
        return first < float.MaxValue;
    }

    internal static bool ShotFarFrom(nint actor, Vector3 from, Vector3 to) {
        if(!Root(actor, out var at, out _, out var scale)) return true;
        var middle = at + Vector3.UnitY * (0.9f * scale.Y);
        var way = to - from;
        var on = from + way * Math.Clamp(Vector3.Dot(middle - from, way) / MathF.Max(way.LengthSquared(), 1e-10f), 0f, 1f);
        return Vector3.DistanceSquared(on, middle) > ShotLooksWithin * ShotLooksWithin;
    }

    /// <summary>The same for one of them: on their measured surface, or where there's none by the skin points. Along: how far on its way.</summary>
    private unsafe bool ShotHitOne(nint actor, bool self, Vector3 from, Vector3 to, float reach, out ShotLanding hit, out float along) {
        hit = default;
        var pose = Pose(actor, out _);
        if(pose != null && pose->ModelInSync != 0 && Skin(actor) is { } cloud && cloud.Vertices.Count > 0 &&
           ShotBodyNow(actor) is { Posed: { } posed, Needs: { Hits: { } surface } needs } && Root(actor, out var rootAt, out var rootTurn, out var rootScale)) {
            var size = MathF.Max(rootScale.Y, 0.01f);
            var undo = Quaternion.Inverse(rootTurn);
            var a = Vector3.Transform(from - rootAt, undo) / size;
            var b = Vector3.Transform(to - rootAt, undo) / size;
            along = 0f;
            if(!posed.Hit(a, b, reach / size, needs.Take, out var met)) return false;
            // (yours, touching you from the start and on its way off - it came out right there: only if the skin points have it stick too)
            if(self && met.Along <= 0f && Vector3.Dot(met.Facing, b - a) > 0.2f * Vector3.Distance(a, b) &&
               !ShotHitSkin(actor, from, to, reach, self, out _, out _, out _, out _, out _)) return false;
            var body = BodyFor(actor);
            if(OwnPointOf(body, pose, cloud, needs.Of, surface, met) is { } own) {
                // (the skin point it goes by afterwards: one of its kind - none near, as on a small top whose points are all the
                // body's under it, or a nail: one of the other kind. None at all: the old way, below - never on through them)
                var skin = surface.Parts[met.Part].Cover == Cover.Skin;
                var vertex = OwnPointVertex(cloud, own, skin);
                if(vertex < 0) vertex = OwnPointVertex(cloud, own, !skin);
                if(vertex >= 0) {
                    along = met.Along;
                    hit = new(actor, vertex, cloud.Read, rootAt + Vector3.Transform(met.At * size, rootTurn), SafeNormal(Vector3.Transform(met.Facing, rootTurn), Vector3.UnitY), own);
                    return true;
                }
            }
        }
        if(!ShotHitSkin(actor, from, to, reach, self, out var point, out var at, out var normal, out var read, out along)) return false;
        hit = new(actor, point, read, at, normal, null);
        return true;
    }

    /// <summary>Someone's surface with their bones as they are now (once a frame). Null: none made, or not posed.</summary>
    private ShotBody? ShotBodyNow(nint actor) {
        if(!shotBodies.TryGetValue(actor, out var one)) shotBodies[actor] = one = new();
        if(one.Frame == renderFrame) return one.Posed != null ? one : null;
        one.Frame = renderFrame;
        if(MeasuredFor(actor, ask: false) is not { } m || m.Needs is not { Hits: { } surface } needs || MeasuredBones(actor, m, needs.ForHits, needs) is not { } bones) {
            (one.Posed, one.Needs) = (null, null);
            return null;
        }
        // (false: fewer bones than that surface goes by - none this frame)
        if(!(one.Posed ??= new()).Set(surface, bones)) {
            (one.Posed, one.Needs) = (null, null);
            return null;
        }
        one.Needs = needs;
        return one;
    }

    /// <summary>(The bone update) someone cum could fly at in a moment: their surface's bones asked for already. What Customize+
    /// does to them is known a frame after that, so it's in the surface before anything gets there.</summary>
    internal static void ShotSoon(nint actor) {
        if(MeasuredFor(actor, ask: false) is { Needs: { Hits: not null } needs } m && MeasuredBones(actor, m, needs.ForHits, needs) != null) MeasuredUsed(actor);
    }

    /// <summary>A piece's path this frame against someone's skin: the skin point it hits (the nearest to the path, facing
    /// it, near enough) - its world spot and facing. Only the skin's patches near the path are looked through.</summary>
    private unsafe bool ShotHitSkin(nint actor, Vector3 from, Vector3 to, float reach, bool self, out int vertex, out Vector3 at, out Vector3 normal, out int read, out float along) {
        vertex = -1; at = normal = default; read = 0; along = 0f;
        if(actor == 0 || Skin(actor) is not { } cloud) return false;
        read = cloud.Read;   // (the reading the point found is a number in)
        if(cloud.Patches == null) MakePatches(cloud);   // (made the first time anything looks - the mouse did, before)
        if(cloud.Patches is not { } patches) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = BodyFor(actor);
        var size = MathF.Max(rootScale.Y, 0.01f);
        var undo = Quaternion.Inverse(rootTurn);
        // (the path in their model space)
        var a = Vector3.Transform(from - rootAt, undo) / size;
        var b = Vector3.Transform(to - rootAt, undo) / size;
        var ab = b - a;
        var abLength2 = MathF.Max(ab.LengthSquared(), 1e-10f);
        float Apart(Vector3 p, out float along) {
            along = Math.Clamp(Vector3.Dot(p - a, ab) / abLength2, 0f, 1f);
            return Vector3.Distance(p, a + ab * along);
        }
        var near = reach / size;
        var best = float.MaxValue;
        var bestAlong = 0f;   // (how far on its way)
        var found = -1;
        Vector3 bestAt = default, bestNormal = default;
        void Look(int index) {
            var v = cloud.Vertices[index];
            if(!CumSticksTo(cloud, v)) return;
            if(!skinNow.SkinPointNow(body, pose, cloud, v, out var p, out var n)) return;
            var d = Apart(p, out var on);
            if(d > near || d >= best) return;
            // (coming at it from inside: no - unless it starts right at the skin: a tip pressed to it, the shot already
            // just under the surface, went straight through and never stuck)
            if(Vector3.Dot(n, ab) > 0.2f * MathF.Sqrt(abLength2) && Vector3.Distance(p, a) > 0.025f / size) return;
            best = d; found = index; bestAt = p; bestNormal = n; bestAlong = on;
        }
        for(var i = 0; i < patches.Length; i++) {
            var (bone, local, radius) = patches[i];
            // (the patch's middle is kept against its bone at rest: put back at rest in the model, then moved as the bone is now)
            if(bone < 0 || bone >= cloud.BoneNames.Count || !cloud.Rest.TryGetValue(cloud.BoneNames[bone], out var rest)) continue;
            if(!skinNow.SkinBoneNow(body, pose, cloud, bone, out var m)) continue;
            var middle = Vector3.Transform(rest.At + Vector3.Transform(local, rest.Turn), m);
            // (the patch as big as its bone is now: grown with it - Customize+ on the breasts or thighs, say - else a
            // grown part's skin was left out of the look and the shots went through it)
            var grown = MathF.Max(new Vector3(m.M11, m.M12, m.M13).Length(), MathF.Max(new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length()));
            if(!float.IsFinite(grown) || grown < 0.1f) grown = 1f;
            if(Apart(middle, out _) > radius * 1.25f * grown + near) continue;
            if(i < cloud.PatchPoints.Length) foreach(var index in cloud.PatchPoints[i]) Look(index);
        }
        foreach(var index in cloud.LoosePoints) Look(index);
        vertex = found;
        if(vertex < 0) return false;
        along = bestAlong;
        at = rootAt + Vector3.Transform(bestAt * size, rootTurn);
        normal = SafeNormal(Vector3.Transform(bestNormal, rootTurn), Vector3.UnitY);
        return true;
    }

    /// <summary>A piece on someone's skin: where that skin point is now and its facing (world) - false: gone.</summary>
    internal unsafe bool ShotOnSkin(ShotPiece p, out Vector3 at, out Vector3 normal, out Quaternion rootTurn) {
        at = normal = default; rootTurn = Quaternion.Identity;
        if(p.OnActor == 0 || Skin(p.OnActor) is not { } cloud || p.OnVertex < 0 || p.OnVertex >= cloud.Vertices.Count) return false;
        var pose = Pose(p.OnActor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(p.OnActor, out var rootAt, out rootTurn, out var rootScale)) return false;
        var body = BodyFor(p.OnActor);
        if(p.OnOwn is { } own && own.Read == cloud.Read && OwnPointNow(body, pose, cloud, own, out var ownAt, out var ownFacing)) {
            normal = SafeNormal(Vector3.Transform(ownFacing, rootTurn), Vector3.UnitY);
            at = rootAt + Vector3.Transform(ownAt * MathF.Max(rootScale.Y, 0.01f), rootTurn);
            return true;
        }
        if(!skinNow.SkinPointNow(body, pose, cloud, cloud.Vertices[p.OnVertex], out var spot, out var facing)) return false;
        // (the skin's facing there: its own and the points round it together - one point's can lean off the surface)
        var smooth = facing;
        foreach(var other in p.OnAround)
            if(other >= 0 && other < cloud.Vertices.Count && skinNow.SkinPointNow(body, pose, cloud, cloud.Vertices[other], out _, out var otherFacing) && Vector3.Dot(otherFacing, facing) > 0.3f)
                smooth += otherFacing;
        normal = SafeNormal(Vector3.Transform(SafeNormal(smooth, facing), rootTurn), Vector3.UnitY);
        at = rootAt + Vector3.Transform(spot * MathF.Max(rootScale.Y, 0.01f), rootTurn);
        return true;
    }

    /// <summary>Where a point of a reading of someone's skin sits on their body at rest - for cum still on it to be put
    /// back after the body's read again (not Known: that reading's gone).</summary>
    internal static KeptAnchor SkinAnchorOf(nint actor, int read, int vertex) =>
        Skin(actor) is { } cloud && cloud.Read == read ? KeptAnchorOf(cloud, vertex) : default;

    /// <summary>(The bone update) a point of cum still on someone's skin (not kept yet), their body read again since:
    /// put on the new reading from where it sat at rest. False: no place on it (nothing that near, or something worn
    /// over it now) - let it go. True with nothing changed: the same reading, or none to put it on yet.
    /// <paramref name="own"/>: the place it's at between the points - on with it while the clothes are the same.</summary>
    internal static bool SkinPointStill(nint actor, ref int read, ref int vertex, ref int[] around, KeptAnchor anchor, ref OwnPoint? own) {
        // (no reading of it at all - gone, or just being swapped for a new one - or not read yet: as it was)
        if(Skin(actor) is not { } cloud || cloud.Read == read || cloud.Vertices.Count == 0 || cloud.RestGrid == null) return true;
        vertex = KeptPlace(cloud, anchor, out _);
        around = SkinAround(cloud, vertex);
        read = cloud.Read;
        own = own?.In(cloud);
        return vertex >= 0;
    }

    /// <summary>A skin point of someone's: where it is now and its facing (smoothed with the points round it) - world.
    /// <paramref name="own"/>: the place gone by instead, while it's one of this reading.</summary>
    internal unsafe bool SkinSpotNow(nint actor, int vertex, int[] around, out Vector3 at, out Vector3 normal, out Quaternion rootTurn, OwnPoint? own = null) {
        at = normal = default; rootTurn = Quaternion.Identity;
        if(actor == 0 || Skin(actor) is not { } cloud || vertex < 0 || vertex >= cloud.Vertices.Count) return false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out rootTurn, out var rootScale)) return false;
        var body = BodyFor(actor);
        if(own != null && own.Read == cloud.Read && OwnPointNow(body, pose, cloud, own, out var ownAt, out var ownFacing)) {
            normal = SafeNormal(Vector3.Transform(ownFacing, rootTurn), Vector3.UnitY);
            at = rootAt + Vector3.Transform(ownAt * MathF.Max(rootScale.Y, 0.01f), rootTurn);
            return true;
        }
        if(!skinNow.SkinPointNow(body, pose, cloud, cloud.Vertices[vertex], out var spot, out var facing)) return false;
        var smooth = facing;
        foreach(var other in around)
            if(other >= 0 && other < cloud.Vertices.Count && skinNow.SkinPointNow(body, pose, cloud, cloud.Vertices[other], out _, out var otherFacing) && Vector3.Dot(otherFacing, facing) > 0.3f)
                smooth += otherFacing;
        normal = SafeNormal(Vector3.Transform(SafeNormal(smooth, facing), rootTurn), Vector3.UnitY);
        at = rootAt + Vector3.Transform(spot * MathF.Max(rootScale.Y, 0.01f), rootTurn);
        return true;
    }

    // ---------------------------------------------------------------- the place it was met, going with the skin

    /// <summary>The place that was met, put back at rest through its bones as Slappy has them now - so it's drawn right where it
    /// was met. Bones no skin point goes with (a twist or an armour helper's) are left out, the others making up for them; with
    /// less than half left, their nearest parent that has some instead. Null: can't be told.</summary>
    private unsafe OwnPoint? OwnPointOf(Body body, hkaPose* pose, SkinCloud cloud, BodyMeasures of, HitSurface surface, in SkinHit met) {
        Span<(int Bone, float Weight)> holding = stackalloc (int, float)[24];
        holding = holding[..surface.Holding(met, holding)];
        var slots = new List<int>(holding.Length);
        var weights = new List<float>(holding.Length);
        var total = 0f;
        for(var climb = 0; climb < 2 && total < 0.5f; climb++) {
            slots.Clear();
            weights.Clear();
            total = 0f;
            foreach(var (bone, weight) in holding) {
                var name = of.Bones[bone].Name;
                var slot = OwnPoint.SlotOf(cloud, name);
                for(var up = 0; climb == 1 && slot < 0 && up < 32 && cloud.Parents.TryGetValue(name, out var parent); up++) slot = OwnPoint.SlotOf(cloud, name = parent);
                if(slot < 0 || !OwnBoneNow(body, pose, cloud, slot, out _)) continue;
                if(slots.IndexOf(slot) is >= 0 and var had) weights[had] += weight;
                else { slots.Add(slot); weights.Add(weight); }
                total += weight;
            }
        }
        if(!(total > 0.01f)) return null;
        var blend = default(Matrix4x4);
        for(var k = 0; k < slots.Count; k++) {
            weights[k] /= total;
            OwnBoneNow(body, pose, cloud, slots[k], out var m);
            blend += m * weights[k];
        }
        if(!Matrix4x4.Invert(blend, out var undo)) return null;
        var rest = Vector3.Transform(met.At, undo);
        var facing = Vector3.TransformNormal(met.Facing, undo);
        return float.IsFinite(rest.X + rest.Y + rest.Z + facing.X + facing.Y + facing.Z) && facing.LengthSquared() > 1e-10f
            ? new(rest, Vector3.Normalize(facing), slots.ToArray(), weights.ToArray(), cloud) : null;
    }

    /// <summary>The skin point nearest such a place at rest that cum sticks to, facing its way, skin for skin and cloth for cloth.
    /// -1: none near.</summary>
    internal static int OwnPointVertex(SkinCloud cloud, OwnPoint own, bool skin) {
        var best = ShotPointWithin * ShotPointWithin;
        var found = -1;
        for(var i = 0; i < cloud.Vertices.Count; i++) {
            var v = cloud.Vertices[i];
            if(v.OwnSkin != skin) continue;
            var far = Vector3.DistanceSquared(v.Rest, own.Rest);
            if(far > best) continue;
            var same = Vector3.Dot(v.RestNormal, own.RestNormal);
            if(!skin) same = MathF.Abs(same);   // (cloth is met from its inside too - up a skirt: its points face out all the same)
            if(same <= 0.3f || !CumSticksTo(cloud, v)) continue;
            best = far;
            found = i;
        }
        return found;
    }

    /// <summary>Where such a place is drawn right now, and its facing (its character's model space). False: a bone of it can't be read.</summary>
    private unsafe bool OwnPointNow(Body body, hkaPose* pose, SkinCloud cloud, OwnPoint own, out Vector3 at, out Vector3 normal) {
        at = normal = default;
        var facing = Vector3.Zero;
        for(var k = 0; k < own.Slots.Length; k++) {
            if(!OwnBoneNow(body, pose, cloud, own.Slots[k], out var m)) return false;
            at += Vector3.Transform(own.Rest, m) * own.Weights[k];
            facing += Vector3.TransformNormal(own.RestNormal, m) * own.Weights[k];
        }
        normal = SafeNormal(facing, Vector3.UnitY);
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>SkinBoneNow - with a bone of another of their skeletons along with the body, and your hidden head's at its own
    /// size, as the hit had them.</summary>
    private unsafe bool OwnBoneNow(Body body, hkaPose* pose, SkinCloud cloud, int slot, out Matrix4x4 m) {
        if(!skinNow.SkinBoneNow(body, pose, cloud, slot, out m)) return false;
        var from = pose;
        var index = BoneIndex(body, pose, cloud.BoneNames[slot]);
        var hung = index < 0 && CachedAnyBone(body.Actor, cloud.BoneNames[slot], out from, out index);
        if(PovHidden(from, index) && BoneNow(from, index, out var t)) m = cloud.RestUndo[slot] * ToMatrix(ToVector(t.Translation), TurnOf(t), ToVector(t.Scale));
        if(hung) m *= HungShift(body, pose, from);
        return true;
    }
}

internal static unsafe partial class MeasuredBodies {
    /// <summary>What cum lands on, of what a surface has: the same as CumSticksTo and Slappy's reading of the skin have it - no
    /// hand, shaft, balls, hair, ear or tail, nothing in the mouth, no jewellery and no fur.</summary>
    internal static bool ShotTakes(BodyMeasures body, HitPart part) {
        if(part.Cover is Cover.Hair or Cover.Lashes or Cover.Eyes or Cover.Mouth or Cover.Accessory or Cover.Fur) return false;
        if(part.Area is BodyArea.Hand or BodyArea.Ear or BodyArea.Tail or BodyArea.Hair) return false;
        // (a piece's own copy of one too: nf_iv_kintama...)
        if(part.Bone < 0 || part.Bone >= body.Bones.Length) return true;   // (skin no bone holds: nothing says it's one of those)
        var bone = body.Bones[part.Bone].Name;
        return !Array.Exists(ShotPassesBones, b => bone.Contains(b, StringComparison.Ordinal));
    }
    private static readonly string[] ShotPassesBones = { "iv_ochinko", "iv_funyachin", "iv_kintama", "iv_tama", "iv_kougan" };

    // ---------------------------------------------------------------- the face, the ears, the hair, a tail
    private static readonly Dictionary<nint, (int Frame, Matrix4x4 Shift)> hungShifts = new();

    /// <summary>(The bone update) a bone of another of their skeletons as it'll be drawn (model space).</summary>
    internal static unsafe bool HungBoneNow(Body body, hkaPose* pose, string name, out Matrix4x4 now) {
        now = default;
        if(!CachedAnyBone(body.Actor, name, out var hung, out var index) || !BoneNow(hung, index, out var t)) return false;
        now = ToMatrix(ToVector(t.Translation), TurnOf(t), ToVector(t.Scale)) * HungShift(body, pose, hung);
        return true;
    }

    /// <summary>(The bone update) how far one of their other skeletons - the face's, the hair's, a tail's - is from where the
    /// body has the bone it hangs on by now: a crouch, a kiss or the phone moves the body's bones alone. By the head bone (a
    /// tail: the hips') both have; nothing where they're together already. All that goes by the measured surface takes
    /// these bones through here - the hit, the place it was met, the eyes - and nothing else does.</summary>
    internal static unsafe Matrix4x4 HungShift(Body body, hkaPose* pose, hkaPose* hung) {
        if(!OnBoneThread || hung == null || hung == pose || hung->Skeleton == null) return Matrix4x4.Identity;   // (off it: SkinBoneNow and the measured bones have it in)
        if(hungShifts.TryGetValue((nint)hung, out var known) && known.Frame == renderFrame) return known.Shift;
        if(hungShifts.Count > 64) hungShifts.Clear();
        var shift = Matrix4x4.Identity;
        for(var i = 0; i < hung->Skeleton->Bones.Length; i++) {
            var name = BoneNameIs(hung, i, "j_kao") ? "j_kao" : BoneNameIs(hung, i, "j_kosi") ? "j_kosi" : null;
            if(name == null) continue;
            if(!BoneNow(hung, i, out var own) || !BodyBoneNow(body, pose, BoneIndex(body, pose, name), out var on) || !Matrix4x4.Decompose(on, out _, out var onTurn, out var onAt)) break;
            var by = Matrix4x4.CreateTranslation(-ToVector(own.Translation)) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(onTurn * Quaternion.Conjugate(TurnOf(own)))) *
                Matrix4x4.CreateTranslation(onAt);
            if(float.IsFinite(by.M11 + by.M41 + by.M42 + by.M43)) shift = by;
            break;
        }
        hungShifts[(nint)hung] = (renderFrame, shift);
        return shift;
    }

    /// <summary>(The bone update) one of the body's own bones as it'll be drawn - as SkinBoneNow has it.</summary>
    internal static unsafe bool BodyBoneNow(Body body, hkaPose* pose, int index, out Matrix4x4 now) {
        now = default;
        // (your head hidden in first person: as posed, before it's hidden again - as drawn it's down in the neck)
        var hidden = PovHidden(pose, index);
        var kissed = !hidden && body.KissPosedFrame >= renderFrame - 2 && body.ClimaxPosedFrame != renderFrame;
        if(kissed && body.Drawn is { } drawn && index >= 0 && index < drawn.Length) {
            now = ToMatrix(ToVector(drawn[index].Translation), TurnOf(drawn[index]), ToVector(drawn[index].Scale));
            return true;
        }
        if(!BoneNow(pose, index, out var t)) return false;
        now = DrawnBone.Now(ToMatrix(ToVector(t.Translation), TurnOf(t), ToVector(t.Scale)), hidden, null, DeltaOf(body, index));
        return true;
    }

    /// <summary>A bone as posed now - your hidden head's as it is without that.</summary>
    internal static unsafe bool BoneNow(hkaPose* pose, int index, out hkQsTransformf t) {
        t = default;
        if(pose == null || index < 0) return false;
        if(pose->ModelInSync == 0 || !PeekModel(pose, index, out t)) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            t = *bone;
        }
        t = PovUnhidden(pose, index, t);
        return true;
    }
}
