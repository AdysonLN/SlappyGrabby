using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Soft, on Eve's own penis: shorter AND thinner. (Every other model keeps the shape it had - PenisSoft.cs: 45% shorter,
// 8% thinner. On Eve's that looked like a stump.) How much thinner: as its own flaccid model is against its hard one -
// 0.37 as long there is 0.58 as thick - and by how it's really drawn, Customize+ and all: made thick for its length, it
// gives up more of its width; made long and thin, less. The same size all over: as the model has it.
public sealed partial class Plugin {
    private const string EveShaftMaterial = "eve_futa";
    private const float SoftWidthPower = 0.55f;                      // (as thick as its length to this power)
    private const float SoftShapePower = 0.5f;                       // (how much of its drawn shape counts)
    private const float SoftThinnest = 0.5f, SoftThickest = 0.92f;   // (all the way soft: never thinner / thicker than this, against hard)
    private const float SoftBaseKeeps = 0.35f;                       // (its first joint keeps this much of what the rest loses: it's grown onto the body)
    private const float SoftRoundFits = 0.65f;   // (its round middle kept this much of its thickness off the parts under it - it rests on them: at this the
                                                 // real surfaces meet within about 1 mm)

    // (Eve's, read with the skin: the parts under her shaft, and the shaft round each joint - its bones run along its underside, not its middle)
    internal sealed class ShaftFit {
        public int[] Points = Array.Empty<int>();                    // (their skin points: into SkinCloud.Vertices)
        // (worked out once, as the skin's read: every frame needs only where the few bones they hang off are now)
        public (string Name, int Ball)[] Bones = Array.Empty<(string, int)>();      // (Ball: which of the ball bones - side * 2 + which; -1: none)
        public (int From, int To)[] PointHangs = Array.Empty<(int, int)>();         // (each point's stretch of Hangs)
        public (int Bone, Vector3 Local, float Weight)[] Hangs = Array.Empty<(int, Vector3, float)>();   // (the point in that bone's own space, at rest)
        public (Vector3 At, Quaternion Turn, Vector3 Scale)[] Now = Array.Empty<(Vector3, Quaternion, Vector3)>();   // (this frame's, by Bones)
        public readonly float[] Radius = new float[ErectBones.Length];   // (m, model, hard: how thick about its own middle)
        public readonly float[] Up = new float[ErectBones.Length];       // (m, model, hard: how far its middle sits off the bones, toward its top side)
    }

    internal static ShaftFit? FitShaft(SkinCloud cloud) {
        var at = new Vector3[ErectBones.Length];
        for(var k = 0; k < at.Length; k++) { if(!cloud.Rest.TryGetValue(ErectBones[k], out var r)) return null; at[k] = r.At; }
        var fit = new ShaftFit();
        var points = new List<int>();
        var round = new List<(float Up, float Across)>[at.Length];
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
            round[joint].Add((up, (offBy - top * up).Length()));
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
            foreach(var p in list) middle += p.Up / list.Count;
            var far = new float[list.Count];
            for(var i = 0; i < far.Length; i++) far[i] = MathF.Sqrt((list[i].Up - middle) * (list[i].Up - middle) + list[i].Across * list[i].Across);
            Array.Sort(far);
            fit.Up[k] = middle;
            fit.Radius[k] = far[far.Length / 2];
            found = true;
        }
        if(!found) return null;
        fit.Points = points.ToArray();
        HangPoints(cloud, fit);
        return fit;
    }

    /// <summary>Which bones the parts under the shaft hang off, and each of their points in those bones' own space.</summary>
    internal static void HangPoints(SkinCloud cloud, ShaftFit fit) {
        var bones = new List<(string, int)>();
        var known = new Dictionary<int, int>();
        var hangs = new List<(int, Vector3, float)>();
        fit.PointHangs = new (int, int)[fit.Points.Length];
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

    private readonly List<Vector3> shaftUnder = new();              // (this frame's: those parts where they'll be drawn - in the shaft's own space)
    private readonly float[] shaftUnderNeed = new float[ErectBones.Length];   // (...how far each joint's middle is kept off them, the same space)
    private readonly float[] shaftUnderUp = new float[ErectBones.Length];     // (...and how far that middle is off the bones, toward its top side)

    /// <summary>Eve's soft shaft: the parts under it, from her model - where they'll be drawn this frame (the balls' own
    /// swing as last frame, as big as Customize+ makes them), put in the shaft's own space (Customize+ makes it longer
    /// about its base). False: not hers, or not read yet - the old guessed ball.</summary>
    private unsafe bool ShaftUnder(nint actor, Body body, hkaPose* pose, SoftState s, Vector3 baseAt) {
        shaftUnder.Clear();
        if(!WornParts(actor).EveShaft || !skins.TryGetValue(actor, out var cloud) || !cloud.Done || cloud.Fit is not { } fit) return false;
        var longer = s.Long > 0.2f ? s.Long : 1f;
        for(var k = 0; k < shaftUnderNeed.Length; k++) {
            var thick = s.WideAt[k] > 0.05f ? s.WideAt[k] : s.Across;
            // (by the root the skin follows the body as much as these bones: as thick as its model, only Customize+ counts - measured)
            if(k == 0) thick /= s.Across + (1f - s.Across) * SoftBaseKeeps;
            else if(k == 1) thick /= s.Across;
            shaftUnderNeed[k] = fit.Radius[k] * thick * SoftRoundFits / longer;
            shaftUnderUp[k] = fit.Up[k] * thick / longer;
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
            if(float.IsFinite(at.X + at.Y + at.Z)) shaftUnder.Add(baseAt + (at - baseAt) / longer);
        }
        if(shaftUnder.Count == 0) return false;
        var middle = Vector3.Zero;
        foreach(var p in shaftUnder) middle += p;
        middle /= shaftUnder.Count;
        var reach = 0f;
        foreach(var p in shaftUnder) reach = MathF.Max(reach, Vector3.DistanceSquared(p, middle));
        shaftUnderMiddle = middle;
        shaftUnderReach = MathF.Sqrt(reach);
        return true;
    }

    private Vector3 shaftUnderMiddle;                                // (...a ball round all of them: its middle, and how far it reaches)
    private float shaftUnderReach;
    private Vector3 shaftBodyUp = Vector3.UnitY, shaftBodyFront = Vector3.UnitZ;   // (this frame's: the body's up and front, for its top side)
    private readonly Vector3[] shaftArc = new Vector3[ErectBones.Length - 1];   // (this frame's: where each stretch hangs, one smooth curve)
    private readonly Vector3[] arcHard = new Vector3[ErectBones.Length - 1];    // (...each stretch's way hard, and how long)
    private readonly float[] arcLength = new float[ErectBones.Length - 1];
    private readonly float[] hardRoom = new float[(ErectBones.Length - 1) * 2];   // (...the room it has there hard, middle and end of each stretch: never asked for more)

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

    /// <summary>How much room each stretch's middle and end has from what's under it, hard (some sit against it already;
    /// past what it needs, only that it's past it).</summary>
    private void ShaftHardRoom(Vector3 root) {
        var at = root;
        for(var k = 0; k < arcHard.Length; k++) {
            var top = ShaftTop(arcHard[k]);
            for(var part = 0; part < 2; part++) {
                var p = at + arcHard[k] * (part == 0 ? arcLength[k] * 0.5f : arcLength[k]) + top * UpAt(k, part);
                var room = Vector3.Distance(p, shaftUnderMiddle) - shaftUnderReach;   // (out of the ball round them all: at least that)
                if(room < NeedAt(k, part)) {
                    var near = float.MaxValue;
                    foreach(var q in shaftUnder) near = MathF.Min(near, Vector3.DistanceSquared(p, q));
                    room = MathF.Sqrt(near);
                }
                hardRoom[k * 2 + part] = room;
            }
            at += arcHard[k] * arcLength[k];
        }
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

    /// <summary>Eve's soft shaft hung as one smooth curve (<see cref="ArcAlong"/>) from its root, ending where its last
    /// stretch would hang free: its first stretch toward <see cref="ArcRootDown"/> below level (eased there from its way hard
    /// by <paramref name="eased"/>; see <see cref="ArcRootLean"/>), the lowest such curve that stays off what's under it -
    /// raised only as far as that needs (at full softness above level only when nothing lower clears: leaning far back),
    /// looked for from where it was last
    /// (<paramref name="was"/>; NaN: nowhere). None does: as high as it may swing. Each stretch on its own instead lets the
    /// first dive and the next climb back over. False: no curve to hang (it points straight down or up already).</summary>
    private bool ShaftArc(Vector3 root, Vector3 freeLast, Vector3 ground, float upMost, float eased, ref float was) {
        var u = arcHard[0];
        var w = ground - u * Vector3.Dot(ground, u);
        if(w.LengthSquared() < 1e-8f) return false;
        var lean = Math.Clamp(w.Length() / ArcRootLean, 0f, 1f);   // (both unit: how far off straight up or down)
        w = Vector3.Normalize(w);
        // (angles from its root's way hard toward the ground - smaller is higher; level is a right angle short of the ground)
        var level = MathF.Atan2(Vector3.Dot(ground, w), Vector3.Dot(ground, u)) - MathF.PI * 0.5f;
        var first = eased * lean * MathF.Max(0f, level + ArcRootDown);
        float last = MathF.Atan2(Vector3.Dot(freeLast, w), Vector3.Dot(freeLast, u));
        var n = shaftArc.Length;
        Vector3 Way(float start, int k) {
            var a = start + (last - start) * ArcAlong[k];
            return Vector3.Normalize(u * MathF.Cos(a) + w * MathF.Sin(a));
        }
        bool Clear(float start) {
            var at = root;
            for(var k = 0; k < n; k++) {
                var d = Way(start, k);
                if(!StretchClear(k, at, arcLength[k], d)) return false;
                at += d * arcLength[k];
            }
            return true;
        }
        const float Near = 2f * MathF.PI / 180f, Step = 6f * MathF.PI / 180f, Fine = 0.25f * MathF.PI / 180f;
        float clear = first, not = first;
        if(!Clear(first)) {
            // (from where it was last: still clear - a little lower too?; not - up from there. Then closer in between)
            clear = float.NaN;
            if(float.IsFinite(was) && was < first) {
                var from = MathF.Max(was, -upMost);
                if(Clear(from)) {
                    clear = from;
                    var below = from + Near;
                    if(below < first) { if(Clear(below)) clear = below; else not = below; }
                } else not = from;
            }
            for(var start = not - Step; float.IsNaN(clear); start -= Step) {
                start = MathF.Max(start, -upMost);
                if(Clear(start)) clear = start;
                else if(start <= -upMost) break;
                else not = start;
            }
            if(float.IsNaN(clear)) clear = not = -upMost;   // (nothing clears: as high as it goes)
            while(not - clear > Fine) {
                var mid = (clear + not) * 0.5f;
                if(Clear(mid)) clear = mid; else not = mid;
            }
        }
        for(var k = 0; k < n; k++) shaftArc[k] = Way(clear, k);
        was = clear;
        return true;
    }

    /// <summary>Whether one stretch of Eve's soft shaft, pointing <paramref name="d"/>, keeps its middle line off what's under it.</summary>
    private bool StretchClear(int k, Vector3 from, float length, Vector3 d) {
        var top = ShaftTop(d);
        for(var part = 0; part < 2; part++) {
            var at = from + d * (part == 0 ? length * 0.5f : length) + top * UpAt(k, part);
            var need = MathF.Min(NeedAt(k, part), hardRoom[k * 2 + part]);
            if(Vector3.Distance(at, shaftUnderMiddle) >= shaftUnderReach + need) continue;   // (out of reach of them all)
            need *= need;
            foreach(var p in shaftUnder) if(Vector3.DistanceSquared(at, p) < need) return false;
        }
        return true;
    }

    /// <summary>One stretch of Eve's soft shaft kept off the parts under it: its middle line (off its bones, toward its top
    /// side) pushed out from the nearest of them to as far as the shaft's thick there.</summary>
    private void ShaftOffUnder(int k, Vector3 from, float length, ref Vector3 d, ref Vector3 spin) {
        for(var pass = 0; pass < 2; pass++) {
            var top = ShaftTop(d);
            // (its middle, then its end: a stretch longer than what's under it is round goes in between them)
            for(var part = 0; part < 2; part++) {
                var along = part == 0 ? length * 0.5f : length;
                var need = MathF.Min(NeedAt(k, part), hardRoom[k * 2 + part]);
                var lift = top * UpAt(k, part);
                var at = from + d * along + lift;
                if(Vector3.Distance(at, shaftUnderMiddle) >= shaftUnderReach + need) continue;   // (out of reach of them all)
                var nearest = -1;
                var best = need * need;
                for(var i = 0; i < shaftUnder.Count; i++) {
                    var far = Vector3.DistanceSquared(at, shaftUnder[i]);
                    if(far < best) { best = far; nearest = i; }
                }
                if(nearest < 0) continue;
                var off = at - shaftUnder[nearest];
                if(off.LengthSquared() < 1e-12f) continue;
                d = SafeNormal(shaftUnder[nearest] + Vector3.Normalize(off) * need - lift - from, d);
                spin *= 0.3f;
                softLogPushes++;
            }
        }
    }


    // by character: what the last skin read found worn (being read again: as it was till that's done)
    private readonly ConcurrentDictionary<nint, (bool EveShaft, bool BulgeBone)> wornParts = ByAddress.Shared<(bool EveShaft, bool BulgeBone)>();

    private (bool EveShaft, bool BulgeBone) WornParts(nint actor) {
        if(skins.TryGetValue(actor, out var cloud) && cloud.Done) {
            if(wornParts.Count > 64) wornParts.Clear();
            return wornParts[actor] = (cloud.EveShaft, cloud.BulgeBone);
        }
        return wornParts.TryGetValue(actor, out var was) ? was : default;
    }

    /// <summary>(As the skin's read) whether the erect shaft worn is Eve's own: the mesh with her material is the shaft - not
    /// just its root, with another mod's shaft put on it. (Something worn over it covers as much as it does: still hers.)</summary>
    internal static bool EveShaftWorn(Dictionary<string, List<SkinVertex>>? shafts, HashSet<string> eves) {
        int hers = 0, others = 0;
        if(shafts != null)
            foreach(var (mesh, list) in shafts) {
                var covers = Coverage(list.FindAll(v => Array.IndexOf(ErectBones, v.PartBone) >= 0));
                if(eves.Contains(mesh)) hers = Math.Max(hers, covers); else others = Math.Max(others, covers);
            }
        return hers > 0 && hers * 2 >= others;
    }

    /// <summary>How thick it is all the way soft, against hard. <paramref name="shape"/>: how long for its width it's drawn,
    /// against its model (1: as the model).</summary>
    internal static float SoftAcrossFor(float shape) =>
        Math.Clamp(MathF.Pow(SoftLength, SoftWidthPower) * MathF.Pow(shape, SoftShapePower), SoftThinnest, SoftThickest);

    /// <summary>How much thinner a soft shaft is drawn now than hard - for a hand round it (not Eve's: 1).</summary>
    private float SoftAcrossNow(nint actor) => softStates.TryGetValue(actor, out var s) ? s.Across : 1f;

    // (this frame's: measured once every plugin's done with the bones)
    private readonly List<(nint Pose, SoftState State, int[] Bones, int[] Axes, float Length, float Across)> softDrawnNow = new();
    private readonly Dictionary<nint, (float Length, Vector3[] Scale)> softRests = new();   // (by skeleton: the shaft as it rests)

    /// <summary>Eve's soft shaft thinned across (its length's done already), as soft as it is.</summary>
    private unsafe void SoftThinEve(Body body, hkaPose* pose, SoftState s, float eased, float length, float free) {
        var across = s.Across = 1f - (1f - SoftAcrossFor(s.Shape > 0f ? s.Shape : 1f)) * eased;
        int[] bones = new int[ErectBones.Length], axes = new int[ErectBones.Length];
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
        if(free > 0.99f) softDrawnNow.Add(((nint)pose, s, bones, axes, length, across));   // (in someone: squeezed and pulled about, not its own shape)
    }

    /// <summary>(After every plugin's done with this frame's bones) how long for its width each of them is drawn, against
    /// its model - our own softening taken back out: what Customize+ makes of it.</summary>
    private unsafe void RecordShaftsDrawn() {
        foreach(var (p, s, bones, axes, length, across) in softDrawnNow) {
            var pose = (hkaPose*)p;
            if(pose->Skeleton == null || pose->ModelInSync == 0) continue;
            if(!softRests.TryGetValue((nint)pose->Skeleton, out var rest)) {
                rest = (0f, new Vector3[bones.Length]);
                var was = Vector3.Zero;
                for(var k = 0; k < bones.Length; k++) {
                    var (at, _, scale) = RestTransform(pose, bones[k]);
                    rest.Scale[k] = scale;
                    if(k > 0) rest.Length += Vector3.Distance(was, at);
                    was = at;
                }
                if(softRests.Count > 512) softRests.Clear();
                softRests[(nint)pose->Skeleton] = rest;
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
            // (and for what it hangs over: how thick and how long it's drawn, how big each ball)
            var longer = joints / rest.Length / length;
            if(float.IsFinite(longer)) s.Long = Ease(s.Long, Math.Clamp(longer, 0.3f, 4f));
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
        softDrawnNow.Clear();
    }
}
