using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// PR 96's side of TouchPresets.cs (its own version of what's changed there): see Arm96.cs.
public sealed partial class Plugin {
    /// <summary><paramref name="approach"/> (someone else): 0 from in front of them, 1 from behind, 2 from beside.
    /// <paramref name="handSide"/>: the hand (0 left, 1 right) - on yourself, reaching across to the other side has its own shapes.</summary>
    private static TouchPreset? PresetFor96(SkinCloud cloud, SkinVertex v, int approach, out int areaSide, bool other = false, int handSide = -1) {
        var behind = approach == 1;
        areaSide = 0;
        var rest = cloud.Rest;
        if(!rest.TryGetValue("j_kosi", out var kosi) || !rest.TryGetValue("j_kubi", out var kubi) ||
           !rest.TryGetValue("j_ude_a_l", out var shoulderL) || !rest.TryGetValue("j_ude_a_r", out var shoulderR)) return null;
        var spine = Vector3.Distance(kosi.At, kubi.At);
        if(spine < 1e-3f) return null;
        var left = Vector3.Normalize(shoulderL.At - shoulderR.At);
        var up = Vector3.Normalize(kubi.At - kosi.At - left * Vector3.Dot(kubi.At - kosi.At, left));
        var forward = Vector3.Cross(left, up);
        var p = v.Rest;
        var centre = (shoulderL.At + shoulderR.At) / 2;
        float Side(Vector3 from) => Vector3.Dot(p - from, left);
        areaSide = Side(centre) >= 0 ? 0 : 1;
        var bone = v.PartBone;
        float Height(Vector3 of) => Vector3.Dot(p - of, up) / spine;
        float Forward(Vector3 of) => Vector3.Dot(p - of, forward) / spine;
        // the head: on top (a pat) or the face / cheeks
        if(HeadBone(bone) && rest.TryGetValue("j_kao", out var kao))
            return Height(kao.At) > 0.22f ? HeadTopPreset : other ? CheekOtherPreset : CheekPreset;
        var crossing = !other && handSide >= 0 && handSide != areaSide;   // (yourself: your hand on your other side)
        var sakoY = rest.TryGetValue("j_sako_l", out var sako) ? Height(sako.At) : Height(shoulderL.At);
        var across = MathF.Abs(Side(centre)) / spine;
        // the neck; the shoulders
        TouchPreset Shoulder() => other ? (approach == 1 ? ShoulderBehindPreset : approach == 2 ? ShoulderSidePreset : ShoulderFrontPreset)
            : crossing ? SelfCrossShoulderPreset : ShoulderPreset;
        // (your own: its fingers lie across the throat, away from the hand's own side - mirrored by which half of the neck it's on,
        // a hand on the other half had them pointing back at its own arm. The same low on the other cheek)
        if(!other && handSide >= 0 && (bone.StartsWith("j_kubi", StringComparison.Ordinal) || (sakoY > -0.05f && across < 0.12f))) { areaSide = handSide; return NeckPreset; }
        if(bone.StartsWith("j_kubi", StringComparison.Ordinal)) return NeckPreset;
        if(bone.StartsWith("j_sako", StringComparison.Ordinal)) return Shoulder();
        if(sakoY > -0.05f && Height(kosi.At) < 1.2f) return across < 0.12f ? NeckPreset : Shoulder();
        // the knees; the back of the thighs just under the butt
        var s = areaSide == 0 ? "l" : "r";
        if(bone.StartsWith("j_asi_b", StringComparison.Ordinal) ||
           (rest.TryGetValue($"j_asi_b_{s}", out var knee) && Vector3.Distance(p, knee.At) < spine * 0.15f)) return KneePreset;
        if(rest.TryGetValue($"j_asi_a_{s}", out var hipJoint) && Height(hipJoint.At) < 0.05f) {
            if(Forward(hipJoint.At) < 0 && Height(hipJoint.At) > -0.45f) { if(crossing) areaSide = handSide; return ButtLowPreset; }
            // (someone else, from behind: low on the front of their hips - the hug's hands slid down)
            if(other && behind && Height(hipJoint.At) > -0.45f) return LowWaistBehindPreset;
            // (yourself, the lower belly - below the hips' joints, not yet a leg: the tummy's hand carried on down. With no
            // shape there the fingers followed the arm, straight down: across the tummy / down, a few cm apart)
            if(!other && Forward(hipJoint.At) >= 0 && !bone.StartsWith("j_asi", StringComparison.Ordinal) && Height(kosi.At) > -0.4f)
                return crossing ? SelfCrossWaistPreset : across > 0.26f ? HipPreset : TummyPreset;
            return null;   // (the rest of the legs: the hand just lies on them)
        }
        // the torso: the back, the sides of the waist (hips), the tummy (hugged from behind: arms round the front)
        var spineMid = rest.TryGetValue("j_sebo_b", out var sebo) ? sebo.At : (kosi.At + kubi.At) / 2;
        if(Height(kosi.At) > -0.15f && Height(kubi.At) < 0) {
            if(other) {
                if(behind) return HugBehindPreset;                                  // their front, your arms round them
                if(approach == 2) return WaistSidePreset;                           // beside them: round their waist
                if(Forward(spineMid) < -0.05f) return HugFrontPreset;               // their back, face to face (a hug)
                return across > 0.26f ? HipPreset : TummyPreset;
            }
            if(crossing) return SelfCrossWaistPreset;
            if(Forward(spineMid) < -0.05f) return BackPreset;
            return across > 0.26f ? HipPreset : TummyPreset;
        }
        return null;
    }

    /// <summary>The fingers' way at a skin point (the body's left / up / forward), mixed from the areas' own over the skin
    /// round it (about 8 cm on an adult, nearer counting more) - so it turns bit by bit across a border. The share: how
    /// much of that skin has a hand shape at all.</summary>
    private static bool PresetWayAround96(SkinCloud cloud, int vertex, int approach, bool other, int handSide, out Vector3 way, out float share) {
        way = default; share = 0;
        var rest = cloud.Rest;
        if(!rest.TryGetValue("j_kosi", out var kosi) || !rest.TryGetValue("j_kubi", out var kubi)) return false;
        var radius = Vector3.Distance(kosi.At, kubi.At) * 0.2f;
        if(radius < 1e-3f) return false;
        var row = RowOf(cloud);
        var rests = row.Points.Rest;
        // (a point's own shape is always the same one: worked out the first time a hand comes by it)
        var kind = (approach, other, handSide);
        if(!row.Shapes.TryGetValue(kind, out var shapes)) row.Shapes[kind] = shapes = new (TouchPreset?, sbyte, bool)[rests.Length];
        var at = rests[vertex];
        var sum = Vector3.Zero;
        float shaped = 0, all = 0;
        for(var i = 0; i < rests.Length; i++) {
            var d = Vector3.Distance(rests[i], at);
            if(d >= radius) continue;
            var w = 1 - d / radius;
            all += w;
            ref var shape = ref shapes[i];
            if(!shape.Known) shape = (PresetFor96(cloud, cloud.Vertices[i], approach, out var its, other, handSide), (sbyte)its, true);
            var s = shape.Side;
            if(shape.Shape is not { } p) continue;
            shaped += w;
            sum += (s == 0 ? p.Dir : new Vector3(-p.Dir.X, p.Dir.Y, p.Dir.Z)) * w;
        }
        // (ways that cancel each other: no mix - the spot's own)
        if(all <= 0 || shaped <= 0 || sum.Length() < shaped * 0.25f) return false;
        way = Vector3.Normalize(sum);
        share = shaped / all;
        return true;
    }
}
