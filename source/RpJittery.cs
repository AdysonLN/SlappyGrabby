using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Too much coffee, in the game: a heel that won't stay down, hands that shake - what they hold, too -, shoulders up, a head that's
// everywhere at once, wide eyes. Everyone who's paired sees it. Here the heel and the arms, for StandingBody (RpTipsyBody.cs); your own screen:
// RpMood.cs. What there is of it, and how it goes: RpCaffeine.cs.
internal static class Jittery {
    private static readonly string[][] DrumFingers = [["j_hito_a_l", "j_naka_a_l", "j_kusu_a_l", "j_ko_a_l"], ["j_hito_a_r", "j_naka_a_r", "j_kusu_a_r", "j_ko_a_r"]];
    internal static readonly string[] BallOfFoot = ["j_asi_e_l", "j_asi_e_r"];
    private static readonly string[] ShoulderBone = ["j_sako_l", "j_sako_r"], UpperArm = ["j_ude_a_l", "j_ude_a_r"], HandBone = ["j_te_l", "j_te_r"];

    /// <summary>A heel up over the ball of its foot: how the foot's turned for that, and where the ankle goes. None on a foot that isn't flat
    /// under its knee: crossed legs, lying down.</summary>
    internal static unsafe Quaternion HeelUp(Body body, hkaPose* pose, int side, Vector3 hip, Vector3 knee, Vector3 ankle, float unit, float much, out Vector3 by) {
        by = default;
        if(much <= 0) return Quaternion.Identity;
        var toe = BoneIndex(body, pose, BallOfFoot[side]);
        if(toe < 0 || !Read(pose, toe, out var ball, out _)) return Quaternion.Identity;
        var foot = ball - ankle; var level = new Vector3(foot.X, 0, foot.Z);
        // (flat: the ball ahead of the ankle and hardly lower. Under the knee: that well above it)
        var flat = Math.Clamp((level.Length() - .8f * MathF.Abs(foot.Y + .05f * unit)) / (.03f * unit), 0, 1) * Math.Clamp(((knee.Y - ankle.Y) / unit - .18f) / .08f, 0, 1);
        if(flat <= 0) return Quaternion.Identity;
        // Near full extension the knee travels with the square root of the lift. Ease the
        // heel at the floor. Square the weight so a bent leg keeps its usual tap.
        var cosine = Vector3.Dot(SafeNormal(knee - hip, default), SafeNormal(ankle - knee, default));
        var straight = Math.Clamp((cosine - .99f) * 100, 0, 1);
        much *= 1 - .3f * straight * straight * (1 - much * much);
        var axis = SafeNormal(Vector3.Cross(Vector3.UnitY, level), Vector3.UnitX);
        var up = Quaternion.CreateFromAxisAngle(axis, much * flat * 25 * MathF.PI / 180);
        by = ball + Vector3.Transform(-foot, up) - ankle;
        return up;
    }

    /// <summary>The shoulders up, the hands and their fingers: whatever's still put there after this - a hold, a sign, a prop - goes over it.</summary>
    internal static unsafe void Arms(Body body, hkaPose* pose, in RpCaffeine.Jitters j, double now, float much, HashSet<int> touched) {
        if(much <= .002f) return;
        const float D = MathF.PI / 180;
        for(var side = 0; side < 2; side++) {
            var sign = side == 0 ? 1 : -1;
            int collar = BoneIndex(body, pose, ShoulderBone[side]), hand = BoneIndex(body, pose, HandBone[side]);
            var up = side == 0 ? j.Shoulders.X : j.Shoulders.Y;
            if(collar >= 0 && Read(pose, collar, out var at, out _)) {
                var shrug = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, sign * up * much * D);
                RotateSubtree(body, pose, collar, at, shrug, touched);
                // (the arm hangs from it as it did)
                var arm = BoneIndex(body, pose, UpperArm[side]);
                if(arm >= 0 && Read(pose, arm, out var joint, out _)) RotateSubtree(body, pose, arm, joint, Quaternion.Inverse(shrug), touched);
            }
            var shake = (side == 0 ? j.HandLeft : j.HandRight) * (much * D);
            if(hand < 0 || !Read(pose, hand, out var wrist, out _)) continue;
            RotateSubtree(body, pose, hand, wrist, Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, shake.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, shake.X * .5f) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, shake.Z)), touched);
            var drums = (side == 0 ? j.Drums.X : j.Drums.Y) * much;
            if(drums <= .01f) continue;
            // (the fingers, one after the other: lifted off whatever they rest on, about the line across the knuckles)
            int first = BoneIndex(body, pose, DrumFingers[side][0]), last = BoneIndex(body, pose, DrumFingers[side][3]);
            if(first < 0 || last < 0 || !Read(pose, first, out var index, out _) || !Read(pose, last, out var little, out _)) continue;
            var across = SafeNormal(index - little, Vector3.UnitX);
            for(var finger = 0; finger < 4; finger++) {
                var bone = BoneIndex(body, pose, DrumFingers[side][finger]);
                if(bone >= 0 && Read(pose, bone, out var knuckle, out _)) RotateSubtree(body, pose, bone, knuckle, Quaternion.CreateFromAxisAngle(across, sign * RpCaffeine.Drum(now + side * 3.3, finger, drums) * D), touched);
            }
        }
    }
}
