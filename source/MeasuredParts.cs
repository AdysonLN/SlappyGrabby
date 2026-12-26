using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using Ape;

namespace GrabbySlappy;

// The parts of a measured body as they are now: where each one is, how big, and which way it faces.
internal static unsafe partial class MeasuredBodies {
    /// <summary>A breast, a cheek or one of the balls as measured: the ball it is (its middle and size) and its front on the skin, now (model space).</summary>
    internal static bool MeasuredBall(nint actor, ZoneDef zone, out (Vector3 At, float Radius) ball, out Vector3 front) {
        ball = default;
        front = default;
        if(MeasuredFor(actor) is not { } m) return false;
        var left = zone.Bone.EndsWith("_l", StringComparison.Ordinal);
        var side = left ? 0 : 1;
        var (its, goesWith) = zone.Kind switch {
            ZoneKind.Balls => (m.Parts!.Testicle(left), m.Outfit!.Testicles[side]),
            ZoneKind.Breasts => (m.Shape!.Breast(left), m.Outfit!.Balls[side]),
            _ => (m.Shape!.Butt(left), m.Outfit!.Balls[2 + side]),
        };
        if(its is not { } part || MeasuredBones(actor, m, goesWith) is not { } bones) return false;
        ball = part.At(bones);
        front = part.Front.At(bones).At;
        return float.IsFinite(ball.At.X + ball.At.Y + ball.At.Z + front.X + front.Y + front.Z) && ball.Radius is > 0.005f and < 1f;
    }

    /// <summary>Both breasts as the balls they were measured as, now (model space): their middles, and how big across. In the bone
    /// update on their bones as pushed this frame: a titjob's own push goes by them. False: not measured.</summary>
    internal static bool MeasuredBreasts(nint actor, out Vector3 left, out Vector3 right, out float size) {
        left = right = default;
        size = 0f;
        if(MeasuredFor(actor) is not { } m || m.Shape!.Breast(true) is not { } its || m.Shape.Breast(false) is not { } other) return false;
        if(OnBoneThread) measuredUsed.Add(actor);
        if(MeasuredBones(actor, m, m.Outfit!.Balls[0], posed: true) is not { } bones) return false;
        var ball = its.At(bones);
        if(MeasuredBones(actor, m, m.Outfit.Balls[1], posed: true) is not { } more) return false;
        var second = other.At(more);
        (left, right, size) = (ball.At, second.At, ball.Radius + second.Radius);
        return float.IsFinite(left.X + left.Y + left.Z + right.X + right.Y + right.Z) && size is > 0.02f and < 2f;
    }

    /// <summary>(The bone update) the hip bone of a measured body as this frame's pose will be drawn (model space), Customize+'s
    /// change of it in: what the places in its space were measured against. False: not measured, or not the bone update.</summary>
    internal static bool MeasuredHip(nint actor, out Vector3 at, out Quaternion turn) {
        (at, turn) = (default, Quaternion.Identity);
        if(!OnBoneThread || MeasuredFor(actor) is not { } m || m.Outfit!.HipOnly is not { Length: 1 } hip) return false;
        measuredUsed.Add(actor);
        return MeasuredBones(actor, m, hip, posed: true) is { } bones && Matrix4x4.Decompose(bones[m.Outfit.Hip[1]], out _, out turn, out at) && float.IsFinite(at.X + at.Y + at.Z + turn.W);
    }

    /// <summary>A nipple as measured (world: 0 left, 1 right), that far out of the skin, and the way the skin faces there. None
    /// that tells (cloth over it, the game's own men): the breast's front. <paramref name="front"/>: that one anyway - for what
    /// somebody nudged off it by hand.</summary>
    internal static bool MeasuredNipple(nint actor, int side, float outBy, out Vector3 point, out Vector3 outWay, bool front = false) {
        point = outWay = default;
        if(MeasuredFor(actor) is not { } m) return false;
        var nipple = front ? null : m.Shape!.Nipple(side == 0);
        if((nipple ?? m.Shape!.Breast(side == 0)?.Front) is not { } spot || MeasuredBones(actor, m, (nipple != null ? m.Outfit!.Nipples : m.Outfit!.Fronts)[side == 0 ? 0 : 1]) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var (at, facing) = spot.At(bones);
        point = rootAt + Vector3.Transform((at + facing * outBy) * rootScale, rootTurn);
        outWay = SafeNormal(Vector3.Transform(facing, rootTurn), Vector3.UnitZ);
        return float.IsFinite(point.X + point.Y + point.Z + outWay.X + outWay.Y + outWay.Z);
    }

    /// <summary>(The bone update) how far a point (world) is off a breast's skin (0 the left), by the ball it was measured as.
    /// <paramref name="testicle"/>: off one of the balls'. False: not measured.</summary>
    internal static bool MeasuredBreastGap(nint actor, int side, Vector3 point, out float gap, bool testicle = false) {
        gap = float.MaxValue;
        if(MeasuredFor(actor) is not { } m || (testicle ? m.Parts!.Testicle(side == 0) : m.Shape!.Breast(side == 0)) is not { } ball ||
           MeasuredBones(actor, m, (testicle ? m.Outfit!.Testicles : m.Outfit!.Balls)[side]) is not { } bones || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        measuredUsed.Add(actor);
        var (middle, radius) = ball.At(bones);
        gap = (Vector3.Distance(Vector3.Transform(point - rootAt, Quaternion.Inverse(rootTurn)) / rootScale, middle) - radius) * MathF.Max(rootScale.Y, 0.3f);
        return float.IsFinite(gap);
    }

    internal static Matrix4x4[] measuredPosed = Array.Empty<Matrix4x4>();   // (the bone update: MeasuredPosedBall's)

    /// <summary>(The bone update) one of the balls as measured (0 the left), on the pose as it is just then (model space): without
    /// what Customize+ does to it after, for what's worked out on that pose too (the soft shaft - with it, they'd jump against each other).
    /// Shaft: half across its shaft (0: none measured). False: not measured, or a bone of it isn't in this skeleton.</summary>
    internal static unsafe bool MeasuredPosedBall(Body body, hkaPose* pose, int side, out (Vector3 At, float Radius) ball, out float shaft) {
        (ball, shaft) = (default, 0f);
        if(MeasuredFor(body.Actor) is not { } m || m.Parts!.Testicle(side == 0) is not { } testicle) return false;
        var of = m.Body!.Bones;
        if(measuredPosed.Length < of.Length) measuredPosed = new Matrix4x4[of.Length];
        for(var i = 0; i < testicle.Middle.BoneCount; i++) {
            var b = testicle.Middle.BoneAt(i);
            if(b < 0) return false;
            var bone =BoneAt(pose, BoneIndex(body, pose, of[b].Name), hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            measuredPosed[b] = ToMatrix(ToVector(bone->Translation), new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W), ToVector(bone->Scale));
        }
        ball = testicle.At(measuredPosed);
        shaft = m.Parts.Shaft?.Radius ?? 0f;
        return float.IsFinite(ball.At.X + ball.At.Y + ball.At.Z) && ball.Radius is > 0.005f and < 0.3f;
    }

    /// <summary>Where a collar's ring sits on a measured neck (world): on the skin, where the cut round it goes that way
    /// (<paramref name="toward"/>, model space - none: its front). False: not measured, or no bare neck.</summary>
    internal static bool MeasuredCollar(nint actor, Vector3 toward, out Vector3 point) {
        point = default;
        if(MeasuredFor(actor) is not { Shape.Neck: { } neck } m || MeasuredBones(actor, m, m.Outfit!.Neck) is not { } bones || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(OnBoneThread) measuredUsed.Add(actor);
        Vector3 front = neck.Front.At(bones).At, back = neck.Back.At(bones).At, left = neck.Left.At(bones).At, right = neck.Right.At(bones).At;
        var at = front;
        if(toward != default) {
            // (round it: a quarter of an oval between each two of the four)
            var middle = (front + back + left + right) / 4f;
            var ahead = SafeNormal(front - back, Vector3.UnitZ);
            var across = SafeNormal(left - right - ahead * Vector3.Dot(left - right, ahead), Vector3.UnitX);
            float x = Vector3.Dot(toward, across), z = Vector3.Dot(toward, ahead);
            float wide = Vector3.Dot((x < 0f ? right : left) - middle, x < 0f ? -across : across), deep = Vector3.Dot((z < 0f ? back : front) - middle, z < 0f ? -ahead : ahead);
            if(!(wide > 0.01f && deep > 0.01f)) return false;
            at = middle + (across * x + ahead * z) / MathF.Sqrt(x * x / (wide * wide) + z * z / (deep * deep));
        }
        point = rootAt + Vector3.Transform(at * rootScale, rootTurn);
        return float.IsFinite(point.X + point.Y + point.Z);
    }

    /// <summary>The skin point nearest the measured front of a breast (0 the left). Both are in the rest pose - but Slappy's
    /// skin can be some way off there (men's models): none near, none. (Looked for once for a skin and a body.)</summary>
    internal static bool MeasuredFrontVertex(nint actor, int breast, out SkinCloud? cloud, out int vertex) {
        cloud = null;
        vertex = -1;
        if(MeasuredFor(actor) is not { } m || m.Shape!.Breast(breast == 0) is not { } ball || (cloud = Skin(actor)!) == null) return false;
        if(m.FrontCloud != cloud || m.FrontBody != m.Body) (m.FrontCloud, m.FrontBody, m.Front[0], m.Front[1]) = (cloud, m.Body, -2, -2);
        ref var known = ref m.Front[breast == 0 ? 0 : 1];
        if(known == -2) {
            var front = ball.Front;
            var side = breast == 0 ? "_l" : "_r";
            var nearest = MeasuredNear * MeasuredNear;
            known = -1;
            foreach(var v in cloud.Vertices) {
                if(v.Kind != ZoneKind.Breasts || !v.PartBone.EndsWith(side, StringComparison.Ordinal) || Vector3.Dot(v.RestNormal, front.RestFacing) <= 0) continue;
                var off = Vector3.DistanceSquared(v.Rest, front.Rest);
                if(off < nearest) { nearest = off; known = v.Index; }
            }
        }
        vertex = known;
        return vertex >= 0;
    }

    /// <summary>Its pussy's (0) or butthole's (1) opening as measured. Null: not measured, or its skin doesn't tell.</summary>
    internal static BodyOpening? MeasuredOpening(nint actor, int which, out Measured? m) {
        m = which is 0 or 1 ? MeasuredFor(actor) : null;
        return which == 0 ? m?.Parts!.Front : m?.Parts!.Rear;
    }

    /// <summary>A mouth as measured. A mouth's spot has no place of its own, only how far it's nudged off the middle of the lips:
    /// so on a measured face it's always theirs. Null: not measured, or the setting off.</summary>
    internal static MouthPlace? MeasuredMouth(nint actor) => MeasuredAsk(actor)?.Mouth;

    /// <summary>Its shaft as measured. Null: not measured, or none found (one that isn't skin, a strap-on's say, isn't).</summary>
    internal static BodyTube? MeasuredShaft(nint actor, bool ask) => MeasuredFor(actor, ask)?.Parts!.Shaft;

    private const float MeasuredShaftHand = 0.03f;   // (m: half a hand's width - the taper's taken over that much either side)
    internal const int MeasuredRingsMost = 64;

    /// <summary>How thick its shaft's skin is at the place on it nearest this point (world), from its rings as posed now:
    /// between the two rings either side, past the ends as the end one. Radius: half across (world, m). Slope: how much
    /// thicker it gets toward the tip, m a metre, over a hand's width round there (a ridge a few mm long isn't carried across
    /// the whole hand). Least / Most: the thinnest and thickest it is anywhere (world, m). False: not measured, or no rings.
    /// <paramref name="glance"/>: as MeasuredBones has it.</summary>
    internal static bool MeasuredShaftAt(nint actor, Vector3 world, out float radius, out float slope, out float least, out float most, MeasuredGlance? glance = null) {
        radius = slope = least = most = 0f;
        if(MeasuredFor(actor) is not { Parts.Shaft: { Rings.Length: >= 2 and <= MeasuredRingsMost } shaft } m || MeasuredBones(actor, m, m.Outfit!.Shaft, glance: glance) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var count = shaft.Rings.Length;
        Span<Vector3> middle = stackalloc Vector3[count];
        Span<float> round = stackalloc float[count], run = stackalloc float[count];
        (least, most) = (float.MaxValue, 0f);
        for(var i = 0; i < count; i++) {
            (middle[i], round[i]) = shaft.Rings[i].At(bones);
            run[i] = i == 0 ? 0f : run[i - 1] + Vector3.Distance(middle[i - 1], middle[i]);
            (least, most) = (MathF.Min(least, round[i]), MathF.Max(most, round[i]));
        }
        // (how far along the middles the point is: at its nearest place on them)
        var p = Vector3.Transform(world - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var (best, along) = (float.MaxValue, 0f);
        for(var i = 1; i < count; i++) {
            var piece = middle[i] - middle[i - 1];
            var length = run[i] - run[i - 1];
            if(length < 1e-5f) continue;
            var on = Math.Clamp(Vector3.Dot(p - middle[i - 1], piece) / (length * length), 0f, 1f);
            var off = Vector3.DistanceSquared(p, middle[i - 1] + piece * on);
            if(off < best) (best, along) = (off, run[i - 1] + length * on);
        }
        if(best == float.MaxValue || run[count - 1] < 1e-4f) return false;
        float At(float s, ReadOnlySpan<float> rounds, ReadOnlySpan<float> runs) {
            if(s <= runs[0]) return rounds[0];
            for(var i = 1; i < runs.Length; i++)
                if(s <= runs[i]) return runs[i] - runs[i - 1] < 1e-5f ? rounds[i] : rounds[i - 1] + (rounds[i] - rounds[i - 1]) * (s - runs[i - 1]) / (runs[i] - runs[i - 1]);
            return rounds[^1];
        }
        var hand = MeasuredShaftHand / MathF.Max(rootScale.Y, 0.01f);
        radius = At(along, round, run) * rootScale.Y;
        slope = Math.Clamp((At(along + hand, round, run) - At(along - hand, round, run)) / (2 * hand), -1f, 1f);
        (least, most) = (least * rootScale.Y, most * rootScale.Y);
        return radius is > 0.002f and < 0.1f && float.IsFinite(slope + least + most);
    }

    /// <summary>Its shaft as measured and posed now, for a hand round it (HandGrasp.cs): its rings into <paramref name="tube"/>, root
    /// to tip, with the round end at the tip as GraspTube.Set has it - in the arm's space (metres round <paramref name="commonAt"/>,
    /// turned as <paramref name="commonTurn"/>), the radii times <paramref name="fit"/> and <paramref name="more"/> (m) on.
    /// Share: how far along it the point (world) is, at its nearest place on the middles. False: not measured, or no tube.</summary>
    internal static bool MeasuredShaftTube(nint actor, GraspTube tube, Vector3 commonAt, Quaternion commonTurn, float fit, float more, Vector3 world, out float share) {
        share = 0f;
        tube.Clear();
        if(MeasuredFor(actor) is not { Parts.Shaft: { Rings.Length: >= 2 and <= MeasuredRingsMost } shaft } m || MeasuredBones(actor, m, m.Outfit!.Shaft) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var undo = Quaternion.Inverse(commonTurn);
        Vector3 Common(Vector3 model) => Vector3.Transform(rootAt + Vector3.Transform(model * rootScale, rootTurn) - commonAt, undo);
        Span<Vector3> line = stackalloc Vector3[MeasuredRingsMost + 1];
        var count = 0;
        foreach(var ring in shaft.Rings) {
            var (at, radius) = ring.At(bones);
            var middle = Common(at);
            tube.Add(middle, MathF.Max(0.002f, radius * rootScale.Y * fit + more));
            line[count++] = middle;
        }
        if(tube.Count < 2) return false;
        var (last, _, end) = tube.At(1f);
        var tip = Common(shaft.Tip.At(bones).At);
        var far = Vector3.Distance(last, tip);
        if(far > end) {
            line[count++] = tip - (tip - last) / far * end;
            tube.Add(line[count - 1], end);
        }
        // (how far along: on the middles, the round end counted in as the tube does)
        var p = Vector3.Transform(world - commonAt, undo);
        var (best, along, run) = (float.MaxValue, 0f, 0f);
        for(var i = 1; i < count; i++) {
            var piece = line[i] - line[i - 1];
            var length = piece.Length();
            if(length < 1e-5f) continue;
            var on = Math.Clamp(Vector3.Dot(p - line[i - 1], piece) / (length * length), 0f, 1f);
            if(Vector3.DistanceSquared(p, line[i - 1] + piece * on) is var off && off < best) (best, along) = (off, run + length * on);
            run += length;
        }
        share = Math.Clamp(along / MathF.Max(tube.Length, 1e-3f), 0f, 1f);
        return best < float.MaxValue && float.IsFinite(tube.Length);
    }

    /// <summary>Its shaft's cross-section as measured and posed now, <paramref name="along"/> its joints (0 base, 1 the last one) but
    /// no nearer the body than where it leaves it: its middle, the way along the shaft there, how thick (world) - for what goes round
    /// it. False: not measured, or the other one was (<paramref name="soft"/>: the flaccid one's asked for).</summary>
    internal static bool MeasuredShaftRing(nint actor, float along, bool soft, out Vector3 centre, out Vector3 way, out float radius) {
        centre = way = default;
        radius = 0f;
        if(MeasuredFor(actor) is not { Outfit: { ShaftCuts: { Length: >= 2 } cuts, Rests: { ShaftJoints: > 0f } rests } outfit } m || rests.TipSoft != soft ||
           MeasuredBones(actor, m, outfit.Shaft) is not { } bones || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        if(OnBoneThread) measuredUsed.Add(actor);
        var at = Math.Clamp(along * rests.ShaftJoints, cuts[0].Along, cuts[^1].Along);
        var i = 1;
        while(i < cuts.Length - 1 && cuts[i].Along < at) i++;
        var share = (at - cuts[i - 1].Along) / MathF.Max(cuts[i].Along - cuts[i - 1].Along, 1e-4f);
        var ((a, thick), (b, on)) = (cuts[i - 1].At(bones), cuts[i].At(bones));
        centre = rootAt + Vector3.Transform(Vector3.Lerp(a, b, share) * rootScale, rootTurn);
        way = SafeNormal(Vector3.Transform((b - a) * rootScale, rootTurn), default);
        radius = (thick + (on - thick) * share) * rootScale.Y;
        return way != default && radius is > 0.002f and < 0.15f && float.IsFinite(centre.X + centre.Y + centre.Z);
    }

    /// <summary>Its pussy's (0) or butthole's (1) opening as measured and posed now, for fingers into it (HandGrasp.cs), in the
    /// arm's space as MeasuredShaftTube has it. False: not measured.</summary>
    internal static bool MeasuredGraspOpening(nint actor, int which, Vector3 commonAt, Quaternion commonTurn, out GraspOpening opening) {
        opening = default;
        if(MeasuredOpening(actor, which, out var m) is not { } hole || MeasuredBones(actor, m!, m!.Outfit!.Holes[which]) is not { } bones ||
           !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var undo = Quaternion.Inverse(commonTurn);
        var toCommon = Matrix4x4.CreateScale(rootScale) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(undo * rootTurn)) *
            Matrix4x4.CreateTranslation(Vector3.Transform(rootAt - commonAt, undo));
        opening = GraspOpening.From(hole, bones, toCommon);
        return float.IsFinite(opening.Entry.X + opening.Entry.Y + opening.Entry.Z + opening.In.X + opening.In.Y + opening.In.Z + opening.HalfWidth);
    }

    /// <summary>A pussy's (0) or butthole's (1) opening as measured, where a spot's At is put to sit on it (in its hip
    /// bone's space, as MeasuredSpots.At has it). False: not measured, or the setting off.</summary>
    internal static bool MeasuredOpeningAt(nint actor, int which, out Vector3 at) {
        at = default;
        if(!measuredTold.Wanted() || which is not (0 or 1) || MeasuredAsk(actor)?.Openings[which] is not { } place) return false;
        at = place.Now - place.Start;
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>The tip of an ear that's all on one bone, as measured, with that bone there (model space). Not asked for by
    /// this: it's looked for on everyone near.</summary>
    internal static unsafe bool MeasuredEarTip(nint actor, hkaPose* pose, int bone, Matrix4x4 there, out Vector3 tip) {
        tip = default;
        if(MeasuredFor(actor, ask: false) is not { } m) return false;
        foreach(var ear in m.Outfit!.Ears) {
            if(ear.Bone == null || !BoneNameIs(pose, bone, ear.Bone)) continue;
            tip = Vector3.Transform(ear.Tip, there);
            return Vector3.Distance(tip, there.Translation) is > 0.01f and < 1f;
        }
        return false;
    }
}
