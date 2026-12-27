using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Ape;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

internal static partial class SkinLibrary {
    private const string EveShaftMaterial = "eve_futa";
    // (each ball's bones - both, whichever the body has: the penis models weight the balls to iv_kougan, some bodies to
    // the physics one)
    private static readonly string[][] BallBoneNames = { new[] { "iv_kougan_l", "iv_kintama_phys_l" }, new[] { "iv_kougan_r", "iv_kintama_phys_r" } };
    internal static string[] BallBonesFor(int side) => BallBoneNames[side];

    // (Eve's, read with the skin: the parts under her shaft, and the shaft round each joint - its bones run along its underside, not its middle)
    internal sealed class ShaftFit {
        public int[] Points = Array.Empty<int>();                    // (their skin points: into SkinCloud.Vertices)
        // (worked out once, as the skin's read: every frame needs only where the few bones they hang off are now)
        public (string Name, int Ball)[] Bones = Array.Empty<(string, int)>();      // (Ball: which of the ball bones - side * 2 + which; -1: none)
        public (int From, int To)[] PointHangs = Array.Empty<(int, int)>();         // (each point's stretch of Hangs)
        public (int Bone, Vector3 Local, float Weight)[] Hangs = Array.Empty<(int, Vector3, float)>();   // (the point in that bone's own space, at rest)
        public (Vector3 At, Quaternion Turn, Vector3 Scale)[] Now = Array.Empty<(Vector3, Quaternion, Vector3)>();   // (this frame's, by Bones)
        public Sweep[] Under = [];   // (one place per skin point, filled beside Now)
        public readonly float[] Radius = new float[ErectBones.Length];   // (m, model, hard: how thick about its own middle)
        public readonly float[] Up = new float[ErectBones.Length];       // (m, model, hard: how far its middle sits off the bones, toward its top side)
    }

    private static ShaftFit? FitShaft(SkinCloud cloud) {
        var at = new Vector3[ErectBones.Length];
        for(var k = 0; k < at.Length; k++) { if(!cloud.Rest.TryGetValue(ErectBones[k], out var r)) return null; at[k] = r.At; }
        var fit = new ShaftFit();
        var points = new List<int>();
        var round = new List<Vector3>[at.Length];
        for(var k = 0; k < round.Length; k++) round[k] = new();
        for(var i = 0; i < cloud.Vertices.Count; i++) {
            var v = cloud.Vertices[i];
            if(v.Kind == ZoneKind.Balls) {
                // (not where they grow into the shaft: that goes with the shaft, and is read where the shaft was hard)
                var withShaft = 0f;
                for(var k = 0; k < v.Bones.Length; k++) if(Array.IndexOf(ErectBones, cloud.BoneNames[v.Bones[k]]) >= 0) withShaft += v.Weights[k];
                if(withShaft < 0.1f) points.Add(i);
                continue;
            }
            if(v.Kind != ZoneKind.Penis || v.Chain != 0) continue;
            // (off the shaft's line, by the joint it's nearest - past the last one: the end's): toward its top side, and the rest of it
            float best = float.MaxValue; var joint = 0; var offBy = Vector3.Zero; var top = Vector3.UnitY;
            for(var k = 1; k < at.Length; k++) {
                var piece = at[k] - at[k - 1];
                var length2 = piece.LengthSquared();
                if(length2 < 1e-12f) continue;
                var t = Vector3.Dot(v.Rest - at[k - 1], piece) / length2;
                if(k > 1) t = MathF.Max(t, 0f);
                if(k < at.Length - 1) t = MathF.Min(t, 1f);
                var near = at[k - 1] + piece * t;
                var off = Vector3.Distance(v.Rest, near);
                if(off < best) {
                    best = off; joint = t < 0.5f ? k - 1 : k; offBy = v.Rest - near;
                    var way = piece / MathF.Sqrt(length2);
                    top = SafeNormal(Vector3.UnitY - way * Vector3.Dot(Vector3.UnitY, way), Vector3.UnitY);
                }
            }
            if(best == float.MaxValue) continue;
            var up = Vector3.Dot(offBy, top);
            // Fold both sides into the same cross section, with the top along Y.
            round[joint].Add(new((offBy - top * up).Length(), up, 0));
        }
        if(points.Count < 8) return null;
        var found = false;
        for(var k = 0; k < at.Length; k++) {
            // (too few points round a joint - the root: the nearest joint's)
            var from = k;
            for(var j = 1; round[from].Count < 8 && j < at.Length; j++) from = k - j >= 0 && round[k - j].Count >= 8 ? k - j : k + j < at.Length ? k + j : from;
            var list = round[from];
            if(list.Count < 8) continue;
            var middle = 0f;
            foreach(var p in list) middle += p.Y / list.Count;
            using var lent = Spare.Array(list.Count, out float[] far);
            if(!Ape.HandSeat.Band(CollectionsMarshal.AsSpan(list), Vector3.UnitY * middle, Vector3.UnitZ, 0,
                float.PositiveInfinity, .5f, far, out var radius)) continue;
            fit.Up[k] = middle;
            fit.Radius[k] = radius;
            found = true;
        }
        if(!found) return null;
        fit.Points = points.ToArray();
        HangPoints(cloud, fit);
        return fit;
    }

    /// <summary>Which bones the parts under the shaft hang off, and each of their points in those bones' own space.</summary>
    private static void HangPoints(SkinCloud cloud, ShaftFit fit) {
        var bones = new List<(string, int)>();
        var known = new Dictionary<int, int>();
        var hangs = new List<(int, Vector3, float)>();
        fit.PointHangs = new (int, int)[fit.Points.Length];
        fit.Under = new Sweep[fit.Points.Length];
        for(var i = 0; i < fit.Points.Length; i++) {
            var v = cloud.Vertices[fit.Points[i]];
            var from = hangs.Count;
            for(var k = 0; k < v.Bones.Length; k++) {
                var name = cloud.BoneNames[v.Bones[k]];
                if(!known.TryGetValue(v.Bones[k], out var slot)) {
                    known[v.Bones[k]] = slot = bones.Count;
                    var ball = -1;
                    for(var side = 0; side < 2; side++) if(Array.IndexOf(BallBoneNames[side], name) is >= 0 and var j) ball = side * 2 + j;
                    bones.Add((name, ball));
                }
                if(cloud.Rest.TryGetValue(name, out var rest)) hangs.Add((slot, Vector3.Transform(v.Rest - rest.At, Quaternion.Inverse(rest.Turn)) / rest.Scale, v.Weights[k]));
            }
            fit.PointHangs[i] = (from, hangs.Count);
        }
        fit.Bones = bones.ToArray();
        fit.Hangs = hangs.ToArray();
        fit.Now = new (Vector3, Quaternion, Vector3)[bones.Count];
    }

    /// <summary>(As the skin's read) whether the erect shaft worn is Eve's own: the mesh with her material is the shaft - not
    /// just its root, with another mod's shaft put on it. (Something worn over it covers as much as it does: still hers.)</summary>
    private static bool EveShaftWorn(Dictionary<string, List<SkinVertex>>? shafts, HashSet<string> eves) {
        int hers = 0, others = 0;
        if(shafts != null)
            foreach(var (mesh, list) in shafts) {
                var covers = Coverage(list.FindAll(v => Array.IndexOf(ErectBones, v.PartBone) >= 0));
                if(eves.Contains(mesh)) hers = Math.Max(hers, covers); else others = Math.Max(others, covers);
            }
        return hers > 0 && hers * 2 >= others;
    }
}

/// <summary>Caches per-character skin-read flags recording whether an actor wears Eve's shaft mesh or a bulge bone.</summary>
internal sealed class ShaftWear {
    // by character: what the last skin read found worn (being read again: as it was till that's done)
    private readonly ConcurrentDictionary<nint, (bool EveShaft, bool BulgeBone)> wornParts = ByAddress.Shared<(bool EveShaft, bool BulgeBone)>();

    internal (bool EveShaft, bool BulgeBone) Of(nint actor) {
        if(Skin(actor) is { } cloud) {
            ByAddress.MakeRoom(wornParts, 64, actor);
            return wornParts[actor] = (cloud.EveShaft, cloud.BulgeBone);
        }
        return wornParts.TryGetValue(actor, out var was) ? was : default;
    }
}

// Soft, on Eve's own penis: shorter AND thinner. (Every other model keeps the shape it had - PenisSoft.cs: 45% shorter,
// 8% thinner. On Eve's that looked like a stump.) How much thinner: as its own flaccid model is against its hard one -
// 0.37 as long there is 0.58 as thick - and by how it's really drawn, Customize+ and all: made thick for its length, it
// gives up more of its width; made long and thin, less. The same size all over: as the model has it.
internal sealed partial class Shafts {
    private const float SoftWidthPower = 0.55f;                      // (as thick as its length to this power)
    private const float SoftShapePower = 0.5f;                       // (how much of its drawn shape counts)
    private const float SoftThinnest = 0.5f, SoftThickest = 0.92f;   // (all the way soft: never thinner / thicker than this, against hard)
    private const float SoftBaseKeeps = 0.35f;                       // (its first joint keeps this much of what the rest loses: it's grown onto the body)
    private const float SoftRoundFits = 0.65f;   // (its round middle kept this much of its thickness off the parts under it - it rests on them: at this the
                                                 // real surfaces meet within about 1 mm)

    private readonly float[] shaftUnderNeed = new float[ErectBones.Length];   // (...how far each joint's middle is kept off them)
    private readonly float[] shaftUnderUp = new float[ErectBones.Length];     // (...and how far that middle is off the bones, toward its top side)

    /// <summary>Eve's soft shaft: the parts under it, from her model - where they'll be drawn this frame (the balls' own
    /// swing as last frame, as big as Customize+ makes them). Model metres, borrowed for this pose. Empty: use the guessed ball.</summary>
    private unsafe ReadOnlySpan<Sweep> ShaftUnder(nint actor, Body body, hkaPose* pose, SoftState s) {
        if(!wear.Of(actor).EveShaft || Skin(actor) is not { } cloud || cloud.Fit is not { } fit) return [];
        for(var k = 0; k < shaftUnderNeed.Length; k++) {
            var thick = s.WideAt[k] > 0.05f ? s.WideAt[k] : s.Across;
            // (by the root the skin follows the body as much as these bones: as thick as its model, only Customize+ counts - measured)
            if(k == 0) thick /= s.Across + (1f - s.Across) * SoftBaseKeeps;
            else if(k == 1) thick /= s.Across;
            shaftUnderNeed[k] = fit.Radius[k] * thick * SoftRoundFits;
            shaftUnderUp[k] = fit.Up[k] * thick;
        }
        for(var b = 0; b < fit.Bones.Length; b++) {
            var (name, slot) = fit.Bones[b];
            var index = BoneIndex(body, pose, name);
            if(index < 0 || index >= pose->ModelPose.Length || !Read(pose, index, out var boneAt, out var boneTurn)) { fit.Now[b] = (Vector3.Zero, Quaternion.Identity, Vector3.Zero); continue; }
            var scale = ToVector(pose->ModelPose[index].Scale);
            if(slot >= 0) {
                s.BallIndex[slot] = index;
                s.BallLeft[slot] = (MathF.Abs(scale.X) + MathF.Abs(scale.Y) + MathF.Abs(scale.Z)) / 3f;
                if(s.BallOn) { boneTurn = Quaternion.Normalize(s.BallTurn[slot / 2] * boneTurn); boneAt += s.BallMove[slot / 2]; }
                if(s.BallAfter[slot] > 0.05f) scale *= s.BallAfter[slot];
            }
            fit.Now[b] = (boneAt, boneTurn, scale);
        }
        var count = 0;
        var middle = Vector3.Zero;
        foreach(var (from, to) in fit.PointHangs) {
            var at = Vector3.Zero;
            var total = 0f;
            for(var h = from; h < to; h++) {
                ref readonly var hang = ref fit.Hangs[h];
                ref readonly var now = ref fit.Now[hang.Bone];
                if(now.Scale == Vector3.Zero) continue;
                at += (now.At + Vector3.Transform(hang.Local * now.Scale, now.Turn)) * hang.Weight;
                total += hang.Weight;
            }
            if(total < 0.5f) continue;
            at /= total;
            if(!float.IsFinite(at.X + at.Y + at.Z)) continue;
            fit.Under[count++] = Sweep.Ball(at);
            middle += at;
        }
        if(count == 0) return [];
        var under = fit.Under.AsSpan(0, count);
        middle /= count;
        var reach = 0f;
        foreach(ref readonly var p in under) reach = MathF.Max(reach, Vector3.DistanceSquared(p.A, middle));
        shaftUnderMiddle = middle;
        shaftUnderReach = MathF.Sqrt(reach);
        return under;
    }

    private Vector3 shaftUnderMiddle;                                // (...a ball round all of them: its middle, and how far it reaches)
    private float shaftUnderReach;
    private Vector3 shaftBodyUp = Vector3.UnitY, shaftBodyFront = Vector3.UnitZ;   // (this frame's: the body's up and front, for its top side)

    /// <summary>The body's up and front this frame (front: toward the shaft's root, off the hips), for ShaftTop.</summary>
    private void ShaftBody(Vector3 bodyUp, Vector3 rootOffHips) {
        shaftBodyUp = bodyUp;
        var front = rootOffHips - bodyUp * Vector3.Dot(rootOffHips, bodyUp);
        shaftBodyFront = front.LengthSquared() > 1e-6f ? Vector3.Normalize(front) : SafeNormal(Vector3.UnitZ - bodyUp * bodyUp.Z, Vector3.UnitZ);
    }

    /// <summary>The top side of a stretch of Eve's shaft pointing <paramref name="d"/>: the body's up, turned as far as the
    /// stretch is turned off pointing ahead (so pointing along the body too); pointing out sideways, the body's up across it.</summary>
    private Vector3 ShaftTop(Vector3 d) {
        var top = shaftBodyUp * Vector3.Dot(d, shaftBodyFront) - shaftBodyFront * Vector3.Dot(d, shaftBodyUp);
        if(top.LengthSquared() < 0.04f) top = shaftBodyUp - d * Vector3.Dot(d, shaftBodyUp);
        return SafeNormal(top, shaftBodyUp);
    }

    // (stretch k of Eve's shaft, at its middle (part 0) or end (1): how far its middle line is kept off what's under it,
    // and how far that line is off its bones)
    private float NeedAt(int k, int part) {
        var last = shaftUnderNeed.Length - 1;
        var end = shaftUnderNeed[Math.Min(k + 1, last)];
        return part == 0 ? (shaftUnderNeed[Math.Min(k, last)] + end) * 0.5f : end;
    }
    private float UpAt(int k, int part) {
        var last = shaftUnderUp.Length - 1;
        var end = shaftUnderUp[Math.Min(k + 1, last)];
        return part == 0 ? (shaftUnderUp[Math.Min(k, last)] + end) * 0.5f : end;
    }

    // (how far along its whole bend each joint's stretch is: a bit more bend near the root than at the end. On her mesh the
    // last joint carries most of it as one piece, so an even split showed as a turn there)
    private static readonly float[] ArcAlong = [0f, 0.325f, 0.6f, 0.825f, 1f];

    // (its first stretch soft: toward this far below level, forward and down - not up, however it's grown on hard; its way
    // hard if that's lower already)
    private const float ArcRootDown = 10f * MathF.PI / 180f;
    // (...but less of that within about 20 deg of its way hard pointing straight up, none at it: there which side is down
    // flips as it leans past, and the root would swing across with it)
    private const float ArcRootLean = 0.34f;

    /// <summary>The spring can swing past its clear arc. Check its middle and end again, damping the swing on contact.
    /// A stretch already against the skin when hard only needs the room it had there. All in model metres.</summary>
    private void ShaftOffUnder(ReadOnlySpan<Sweep> under, int k, Vector3 from, float length, Vector3 hardAt, Vector3 hard,
        ref Vector3 d, ref Vector3 spin) {
        var hardTop = ShaftTop(hard);
        for(var pass = 0; pass < 2; pass++) {
            var top = ShaftTop(d);
            // (its middle, then its end: a stretch longer than what's under it is round goes in between them)
            for(var part = 0; part < 2; part++) {
                var along = part == 0 ? length * 0.5f : length;
                var need = NeedAt(k, part);
                var offset = UpAt(k, part);
                var lift = top * offset;
                var at = from + d * along + lift;
                if(Vector3.Distance(at, shaftUnderMiddle) >= shaftUnderReach + need) continue;   // (out of reach of them all)
                var nearest = -1;
                var best = need * need;
                for(var i = 0; i < under.Length; i++) {
                    var far = Vector3.DistanceSquared(at, under[i].A);
                    if(far < best) { best = far; nearest = i; }
                }
                if(nearest < 0 || best < 1e-12f) continue;
                var start = hardAt + hard * along + hardTop * offset;
                if(Vector3.Distance(start, shaftUnderMiddle) < shaftUnderReach + need) {
                    var room = need * need;
                    foreach(ref readonly var p in under) room = MathF.Min(room, Vector3.DistanceSquared(start, p.A));
                    need = MathF.Sqrt(room);
                }
                var push = Clearance.Separate(under[nearest], Sweep.Ball(at, need), d, need, ambiguous: 0);
                if(push == default) continue;
                d = SafeNormal(at + push - lift - from, d);
                spin *= 0.3f;
                softLogPushes++;
            }
        }
    }

    /// <summary>How thick it is all the way soft, against hard. <paramref name="shape"/>: how long for its width it's drawn,
    /// against its model (1: as the model).</summary>
    private static float SoftAcrossFor(float shape) =>
        Math.Clamp(MathF.Pow(SoftLength, SoftWidthPower) * MathF.Pow(shape, SoftShapePower), SoftThinnest, SoftThickest);

    /// <summary>How much thinner a soft shaft is drawn now than hard - for a hand round it (not Eve's: 1).</summary>
    internal float SoftAcrossNow(nint actor) => softStates.TryGetValue(actor, out var s) ? s.Across : 1f;

    // (this frame's: measured once every plugin's done with the bones)
    private readonly List<(nint Pose, SoftState State, float Length, float Across)> softDrawnNow = new();

    /// <summary>Eve's soft shaft thinned across (its length's done already), as soft as it is.</summary>
    private unsafe void SoftThinEve(Body body, hkaPose* pose, SoftState s, float eased, float length, float free) {
        var across = s.Across = 1f - (1f - SoftAcrossFor(s.Shape > 0f ? s.Shape : 1f)) * eased;
        var bones = s.DrawnBones;
        var axes = s.DrawnAxes;
        for(var k = 0; k < bones.Length; k++) {
            bones[k] = BoneIndex(body, pose, ErectBones[k]);
            axes[k] = SoftAlongAxis(body, pose, Math.Min(k, ErectBones.Length - 2));
            var bone = bones[k] >= 0 ? BoneAt(pose, bones[k], hkaPose.PropagateOrNot.DontPropagate) : null;
            if(bone == null || axes[k] < 0) return;
            if(eased <= 0f) continue;
            var by = k == 0 ? across + (1f - across) * SoftBaseKeeps : across;
            if(axes[k] != 0) bone->Scale.X *= by;
            if(axes[k] != 1) bone->Scale.Y *= by;
            if(axes[k] != 2) bone->Scale.Z *= by;
        }
        if(free > 0.99f) softDrawnNow.Add(((nint)pose, s, length, across));   // (in someone: squeezed and pulled about, not its own shape)
    }

    /// <summary>(After every plugin's done with this frame's bones) how long for its width each of them is drawn, against
    /// its model - our own softening taken back out: what Customize+ makes of it.</summary>
    internal unsafe void RecordShaftsDrawn() {
        foreach(var (p, s, length, across) in softDrawnNow) {
            var pose = (hkaPose*)p;
            if(pose->Skeleton == null || pose->ModelInSync == 0) continue;
            var bones = s.DrawnBones;
            var axes = s.DrawnAxes;
            var rig = Skeletons.Of(pose);
            if(rig.SoftRest is not { } rest) {
                rest = (0f, new Vector3[bones.Length]);
                var was = Vector3.Zero;
                for(var k = 0; k < bones.Length; k++) {
                    var (at, _, scale) = RestTransform(pose, bones[k]);
                    rest.Scale[k] = scale;
                    if(k > 0) rest.Length += Vector3.Distance(was, at);
                    was = at;
                }
                rig.SoftRest = rest;
            }
            float joints = 0f, along = 0f, wide = 0f;
            for(var k = 1; k < bones.Length; k++) {
                if(bones[k] >= pose->ModelPose.Length) { joints = 0f; break; }
                joints += Vector3.Distance(ToVector(pose->ModelPose[bones[k - 1]].Translation), ToVector(pose->ModelPose[bones[k]].Translation));
                if(k == bones.Length - 1) break;   // (the last joint carries no skin)
                var by = Vector3.Abs(ToVector(pose->ModelPose[bones[k]].Scale) / rest.Scale[k]);
                var (a, b, c) = axes[k] == 0 ? (by.X, by.Y, by.Z) : axes[k] == 1 ? (by.Y, by.X, by.Z) : (by.Z, by.X, by.Y);
                along += a / (bones.Length - 2);
                wide += MathF.Sqrt(b * c) / (bones.Length - 2);
            }
            var shape = (joints / rest.Length + along) / 2f / length / (wide / across);
            if(joints <= 0f || !float.IsFinite(shape)) continue;
            shape = Math.Clamp(shape, 0.3f, 3f);
            s.Shape = s.Shape > 0f ? s.Shape + (shape - s.Shape) * 0.1f : shape;
            static float Ease(float was, float now) => was > 0f ? was + (now - was) * 0.1f : now;
            // (and for what it hangs over: how thick it's drawn, how big each ball)
            for(var k = 0; k < bones.Length && k < s.WideAt.Length; k++) {
                var j = Math.Min(k, bones.Length - 2);   // (the last joint carries no skin: as thick as the one before)
                if(bones[j] >= pose->ModelPose.Length) break;
                var by = Vector3.Abs(ToVector(pose->ModelPose[bones[j]].Scale) / rest.Scale[j]);
                var thick = axes[j] == 0 ? MathF.Sqrt(by.Y * by.Z) : axes[j] == 1 ? MathF.Sqrt(by.X * by.Z) : MathF.Sqrt(by.X * by.Y);
                if(float.IsFinite(thick)) s.WideAt[k] = Ease(s.WideAt[k], Math.Clamp(thick, 0.1f, 5f));
            }
            for(var slot = 0; slot < s.BallIndex.Length; slot++) {
                var index = s.BallIndex[slot];
                if(index < 0 || index >= pose->ModelPose.Length || s.BallLeft[slot] < 1e-3f) continue;
                var drawn = ToVector(pose->ModelPose[index].Scale);
                var after = (MathF.Abs(drawn.X) + MathF.Abs(drawn.Y) + MathF.Abs(drawn.Z)) / 3f / s.BallLeft[slot];
                if(float.IsFinite(after)) s.BallAfter[slot] = Ease(s.BallAfter[slot], Math.Clamp(after, 0.2f, 5f));
            }
        }
        ForgetDrawn();
    }

    internal void ForgetDrawn() => softDrawnNow.Clear();
}

internal sealed partial class Rig {
    internal (float Length, Vector3[] Scale)? SoftRest;                     // (the shaft as it rests)
}
