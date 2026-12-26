using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

/// <summary>A hand's fingers put in a shape: a sign's, the hand's on the phone, one round a prop. Used by name alone (Globals.cs).</summary>
internal static class FingerShape {
    // (each sign: for these joints in turn, the joint's way and its "across" way in the hand's frame - a right hand's)
    internal static readonly string[] SignJoints = {
        "j_oya_a", "j_oya_b", "j_hito_a", "j_hito_b", "iv_hito_c", "j_naka_a", "j_naka_b", "iv_naka_c",
        "j_kusu_a", "j_kusu_b", "iv_kusu_c", "j_ko_a", "j_ko_b", "iv_ko_c",
    };

    /// <summary>Each finger joint turned so it points (and rolls) the way the shape has it, in the hand's frame: the fingers' way
    /// (<paramref name="f"/>), the palm's (<paramref name="n"/>) and across.</summary>
    internal static unsafe void PutFingers(Body body, hkaPose* pose, int side, float[] shape, Vector3 f, Vector3 n, Vector3 sAxis, HashSet<int> touched) {
        if(shape.Length < SignJoints.Length * 6) return;
        var s = SideName[side];
        var mirror = side == 0 ? -1f : 1f;   // (the shapes are a right hand's)
        Vector3 InHand(float x, float y, float z) => SafeNormal(f * x + n * y + sAxis * z * mirror, f);
        // (the hand at rest: across the knuckles - each joint's roll is kept against it)
        int wristI = BoneIndex(body, pose, $"j_te_{s}"), indexI = BoneIndex(body, pose, $"j_hito_a_{s}"), littleI = BoneIndex(body, pose, $"j_ko_a_{s}");
        if(wristI < 0 || indexI < 0 || littleI < 0) return;
        var restAcross = RestTransform(pose, indexI).At - RestTransform(pose, littleI).At;
        for(var j = 0; j < SignJoints.Length; j++) {
            var name = SignJoints[j];
            var index = BoneIndex(body, pose, $"{name}_{s}");
            if(index < 0 || !Read(pose, index, out var at, out var turnNow)) continue;
            var rest = RestTransform(pose, index);
            var delta = Quaternion.Normalize(turnNow * Quaternion.Inverse(rest.Turn));
            // (its way: to the next joint - the last of a finger: on along the line it had at rest from the one before)
            var nextName = j + 1 < SignJoints.Length && SameFinger(name, SignJoints[j + 1]) ? SignJoints[j + 1] : null;
            Vector3 dirNow, restDir;
            var nextIndex = nextName != null ? BoneIndex(body, pose, $"{nextName}_{s}") : -1;
            if(nextIndex >= 0 && Read(pose, nextIndex, out var nextAt, out _)) {
                dirNow = nextAt - at;
                restDir = RestTransform(pose, nextIndex).At - rest.At;
            } else {
                var prevIndex = j > 0 && SameFinger(name, SignJoints[j - 1]) ? BoneIndex(body, pose, $"{SignJoints[j - 1]}_{s}") : -1;
                if(prevIndex < 0) continue;
                restDir = rest.At - RestTransform(pose, prevIndex).At;
                dirNow = Vector3.Transform(restDir, delta);
            }
            if(dirNow.LengthSquared() < 1e-12f || restDir.LengthSquared() < 1e-12f) continue;
            var restSide = restAcross - Vector3.Normalize(restDir) * Vector3.Dot(restAcross, Vector3.Normalize(restDir));
            var sideNow = Vector3.Transform(restSide, delta);
            var o = j * 6;
            var wantDir = InHand(shape[o], shape[o + 1], shape[o + 2]);
            var wantSide = InHand(shape[o + 3], shape[o + 4], shape[o + 5]);
            // (the way exact, the roll as near as it goes)
            RotateSubtree(body, pose, index, at, TurnFrame(sideNow, dirNow, wantSide, wantDir), touched);
        }
    }

    internal static bool SameFinger(string a, string b) => a[(a.IndexOf('_') + 1)..a.LastIndexOf('_')] == b[(b.IndexOf('_') + 1)..b.LastIndexOf('_')];
}
