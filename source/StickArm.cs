using System;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The arm that holds the selfie stick. Solved offline for the whole arm, not the hand alone: for each way the camera's
// round you, how high it is and how long the stick is, where the hand and the elbow go so that the stick runs square out
// of the fist with the wrist near straight, the forearm not wrung, the arm and the stick clear of the body, the
// elbow well bent and the upper arm hanging - and as easy a stance as that leaves. A hand put anywhere else had to hook round to the stick, past what a wrist does.
internal sealed partial class Arms {
    private const int StickArmTurns = 18, StickArmHeights = 7;   // (every 15 degrees from -120 (+: the hand's own side); every 25 from -75)
    private static readonly float[] StickArmLengths = { .2f, .6f, 1.2f };
    // (each: the grip's way from the shoulder - round to its own side, up - and how far in arm's lengths; the elbow swung out)
    private static readonly short[] StickArmData = {
        // the stick 20 cm
        -18,-20,87,132, -9,-17,85,128, 0,-15,86,126, 9,-15,86,126, 19,-17,87,129, 31,-20,88,133, 44,-24,89,137, 57,-28,91,142, 70,-32,92,146, 82,-36,93,151, 92,-39,94,156, 101,-40,95,160, 108,-41,95,165, 112,-38,94,165, 107,-31,90,158, 98,-34,86,155, 98,-37,83,158, 100,-41,82,161,
        -19,-19,85,106, -12,-16,85,103, -4,-15,86,106, 6,-15,87,110, 18,-18,88,114, 31,-22,89,117, 46,-27,90,120, 62,-33,92,122, 77,-40,93,123, 91,-47,95,124, 103,-51,98,128, 112,-48,99,139, 121,-44,99,156, 129,-38,98,167, 121,-19,92,139, 81,-32,86,-91, 89,-32,82,-104, 101,-35,79,-107,
        -21,-22,85,81, -15,-22,85,79, -8,-23,86,79, 2,-25,87,80, 14,-30,88,82, 29,-36,89,82, 45,-44,90,79, 62,-52,92,73, 79,-63,94,64, 93,-81,97,58, 88,-110,100,81, 84,-115,98,97, 85,-111,95,99, 91,-102,94,78, 96,-83,94,22, 91,-56,89,-56, 93,-46,83,-70, 101,-40,81,-71,
        -24,-27,85,66, -18,-29,86,63, -11,-32,87,61, -3,-37,87,59, 8,-44,88,57, 22,-52,89,54, 36,-63,90,50, 50,-75,90,46, 60,-88,91,46, 66,-102,91,51, 67,-113,91,59, 70,-116,89,64, 75,-111,88,63, 82,-99,87,55, 88,-78,87,35, 93,-60,85,3, 100,-52,82,-14, 107,-47,80,-21,
        -28,-28,85,55, -23,-31,86,53, -16,-37,87,51, -8,-44,87,49, 0,-52,87,47, 12,-61,88,45, 23,-71,88,44, 33,-81,88,43, 43,-91,87,44, 50,-99,87,46, 56,-104,86,51, 63,-104,85,53, 70,-99,84,53, 79,-90,83,48, 87,-76,83,38, 95,-64,82,24, 104,-56,80,13, 111,-51,79,6,
        -35,-23,87,47, -27,-29,86,47, -21,-35,86,45, -14,-43,86,44, -7,-51,86,44, 3,-59,86,43, 14,-68,86,42, 24,-76,85,42, 33,-83,85,42, 42,-88,84,44, 51,-91,83,45, 59,-91,82,45, 68,-87,81,45, 78,-80,81,42, 87,-71,81,36, 97,-63,80,30, 105,-56,79,25, 112,-51,79,20,
        -42,-15,90,44, -30,-22,87,42, -23,-30,86,42, -17,-38,86,42, -10,-45,85,41, -1,-53,85,41, 9,-60,84,41, 20,-67,83,41, 29,-73,82,41, 39,-78,82,42, 48,-79,81,42, 58,-78,80,41, 68,-75,79,40, 78,-70,79,38, 88,-64,79,36, 97,-59,79,33, 106,-54,79,30, 112,-49,79,28,
        // the stick 60 cm
        -18,-13,88,131, -5,-12,86,130, 4,-11,86,130, 13,-12,87,133, 24,-14,88,136, 37,-17,90,141, 50,-21,91,147, 64,-25,92,152, 78,-29,94,157, 90,-32,96,162, 100,-34,97,168, 108,-35,99,173, 114,-34,99,177, 113,-30,97,175, 97,-16,90,148, 92,-18,86,151, 93,-22,84,155, 95,-26,83,158,
        -16,-14,86,109, -8,-12,86,111, 1,-12,87,115, 12,-12,88,119, 24,-15,89,123, 39,-18,90,128, 55,-22,92,131, 72,-26,93,134, 90,-30,95,134, 106,-34,98,133, 117,-36,102,138, 124,-30,103,149, 130,-26,104,160, 129,-23,103,163, 66,-15,92,-68, 67,-12,87,-96, 78,-12,83,-96, 91,-16,81,-98,
        -19,-22,85,82, -13,-21,86,82, -4,-21,87,85, 7,-24,88,89, 21,-28,89,92, 39,-33,91,90, 59,-40,92,86, 79,-49,94,79, 97,-61,97,70, 111,-80,100,56, 92,-123,105,93, 83,-127,101,113, 83,-125,99,109, 81,-118,98,76, 68,-79,97,-15, 75,-51,90,-72, 83,-37,85,-81, 93,-31,82,-79,
        -24,-29,86,66, -18,-30,86,63, -9,-32,87,61, 1,-36,88,59, 14,-43,89,56, 31,-52,90,49, 48,-63,91,42, 63,-77,92,37, 74,-95,94,39, 75,-112,95,54, 69,-123,93,66, 70,-123,91,70, 73,-118,89,68, 78,-104,88,58, 83,-79,89,26, 88,-61,87,-11, 95,-50,84,-26, 102,-46,81,-31,
        -32,-32,87,55, -24,-33,87,52, -16,-38,88,50, -7,-44,88,48, 4,-53,88,45, 16,-63,89,42, 28,-73,89,40, 39,-84,89,40, 47,-95,89,42, 53,-104,88,48, 57,-109,87,53, 63,-109,86,56, 70,-104,85,55, 77,-93,84,50, 85,-78,84,38, 93,-65,83,23, 101,-57,81,12, 108,-52,80,6,
        -41,-23,89,46, -32,-27,89,46, -23,-34,88,45, -14,-42,88,44, -5,-50,88,42, 5,-58,87,41, 16,-67,87,40, 26,-76,86,41, 35,-83,86,42, 44,-90,85,43, 52,-93,84,45, 60,-93,83,46, 69,-89,82,46, 78,-82,82,43, 87,-74,81,37, 96,-65,81,30, 104,-58,80,25, 111,-53,80,21,
        -35,-11,91,41, -29,-16,90,41, -22,-23,89,41, -16,-30,88,41, -8,-38,88,40, 2,-46,87,40, 12,-54,86,40, 22,-61,85,40, 32,-68,84,40, 41,-74,83,41, 50,-78,82,42, 59,-79,81,42, 69,-77,81,41, 79,-72,81,39, 88,-67,80,36, 98,-60,80,33, 106,-55,80,31, 112,-52,80,29,
        // the stick 120 cm
        -6,-11,86,133, 0,-10,86,133, 8,-10,87,135, 17,-10,88,137, 27,-12,89,142, 41,-16,90,147, 55,-20,92,153, 69,-23,94,159, 83,-26,96,165, 96,-29,98,171, 106,-32,100,177, 113,-32,101,182, 117,-31,102,187, 114,-26,100,183, 93,-7,91,145, 88,-10,87,149, 88,-13,84,153, 91,-17,83,156,
        -11,-13,86,114, -4,-12,86,116, 5,-11,87,119, 16,-12,88,123, 29,-14,90,128, 45,-17,91,132, 62,-20,93,136, 81,-22,95,137, 100,-23,97,137, 116,-25,100,138, 125,-27,104,142, 132,-22,105,150, 136,-17,105,159, 129,-13,105,161, 58,-11,94,-83, 61,-6,88,-98, 71,-4,84,-93, 83,-6,81,-93,
        -18,-25,86,84, -11,-23,87,87, -1,-21,87,91, 12,-22,89,96, 28,-26,90,97, 48,-30,92,94, 69,-36,93,90, 90,-45,96,84, 110,-57,99,76, 124,-79,103,61, 95,-132,105,105, 83,-131,102,129, 82,-131,101,113, 77,-125,101,79, 58,-82,98,-17, 65,-46,91,-76, 76,-32,85,-87, 86,-25,83,-84,
        -27,-36,87,66, -19,-35,87,64, -9,-34,88,62, 3,-37,88,60, 20,-43,90,54, 39,-53,91,48, 56,-64,92,41, 72,-78,93,33, 84,-97,97,38, 81,-119,98,60, 71,-129,96,74, 68,-128,93,81, 71,-124,91,75, 75,-109,90,62, 78,-83,92,24, 82,-64,88,-15, 91,-50,85,-34, 97,-45,82,-39,
        -38,-39,89,54, -29,-39,89,52, -19,-41,89,50, -7,-46,89,47, 7,-54,90,41, 22,-65,90,37, 34,-76,90,34, 45,-88,90,35, 52,-99,90,43, 55,-107,89,49, 58,-112,88,56, 62,-112,87,58, 69,-107,85,57, 76,-96,85,52, 83,-81,85,39, 90,-67,83,23, 98,-58,82,11, 105,-53,81,5,
        -44,-26,91,45, -36,-29,91,45, -26,-34,91,43, -16,-40,90,42, -5,-48,90,41, 7,-56,89,39, 18,-65,89,39, 29,-74,88,39, 38,-82,87,41, 46,-89,86,44, 53,-93,85,46, 61,-94,84,46, 69,-90,83,46, 78,-83,83,43, 87,-75,82,37, 95,-66,82,31, 104,-59,81,25, 110,-55,80,22,
        -33,-11,92,40, -29,-14,92,40, -22,-20,91,40, -15,-27,90,39, -7,-34,90,39, 4,-41,89,39, 15,-48,88,39, 25,-55,87,39, 35,-62,86,40, 45,-67,85,41, 54,-71,84,41, 63,-73,83,41, 72,-72,83,41, 82,-68,82,39, 91,-64,82,36, 100,-58,82,33, 108,-53,81,31, 115,-50,81,29,
    };

    /// <summary>Where the grip goes from the shoulder (the chest's frame: X the hand's own side, in arm's lengths) and how
    /// far the elbow swings out from hanging, for a camera this way round (radians off the chest, + its own side).</summary>
    internal static (Vector3 Grip, float Swing) StickArm(float round, float up, float length) {
        const float degree = MathF.PI / 180;
        var a = Math.Clamp((round / degree + 120) / 15, 0, StickArmTurns - 1.001f);
        var e = Math.Clamp((up / degree + 75) / 25, 0, StickArmHeights - 1.001f);
        var l = length <= StickArmLengths[1] ? Math.Clamp((length - StickArmLengths[0]) / (StickArmLengths[1] - StickArmLengths[0]), 0, 1)
            : 1 + Math.Clamp((length - StickArmLengths[1]) / (StickArmLengths[2] - StickArmLengths[1]), 0, .999f);
        l = MathF.Min(l, 1.999f);
        Span<float> v = stackalloc float[4];
        v.Clear();
        for(var corner = 0; corner < 8; corner++) {
            int i = corner & 1, j = corner >> 1 & 1, k = corner >> 2;
            var share = Part(a, i) * Part(e, j) * Part(l, k);
            var at = (((int)l + k) * StickArmHeights + (int)e + j) * StickArmTurns + (int)a + i;
            for(var n = 0; n < 4; n++) v[n] += share * StickArmData[at * 4 + n] * .01f;
        }
        return (new Vector3(MathF.Sin(v[0]) * MathF.Cos(v[1]), MathF.Sin(v[1]), MathF.Cos(v[0]) * MathF.Cos(v[1])) * v[2], v[3]);
        static float Part(float x, int next) => next == 1 ? x - (int)x : 1 - (x - (int)x);
    }

    /// <summary>The elbow's way off the line from the shoulder to the hand: hanging, swung out this far.</summary>
    internal static Vector3 StickElbow(Vector3 reachWay, float swing, float outward) {
        var down = SafeNormal(reachWay * reachWay.Y - Vector3.UnitY, Vector3.UnitZ);
        return down * MathF.Cos(swing) + Vector3.Cross(reachWay, down) * (outward * MathF.Sin(swing));
    }

    // Both bodies, left thigh first. Where they meet, reversing them puts the fist somewhere else.
    internal static unsafe int StickThighs(Body body, hkaPose* pose, float scale, Span<Ape.Sweep> limbs) {
        var count = 0;
        var radius = .15f * scale;
        for(var side = 0; side < 2; side++) {
            if(Read(pose, BoneIndex(body, pose, side == 0 ? "j_asi_a_l" : "j_asi_a_r"), out var thigh, out _) &&
               Read(pose, BoneIndex(body, pose, side == 0 ? "j_asi_b_l" : "j_asi_b_r"), out var knee, out _))
                limbs[count++] = new(thigh, knee, radius, radius);
        }
        return count;
    }

    /// <summary>The fist off your own hips and thighs as they are now - sat, leaning, a hip out (model space).</summary>
    internal static unsafe Vector3 StickGrip(Body body, hkaPose* pose, Vector3 grip, float scale, Vector3 outside) {
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _)) return grip;
        Span<Ape.Sweep> limbs = stackalloc Ape.Sweep[3];
        var count = StickThighs(body, pose, scale, limbs);
        limbs[count++] = new(hips, hips + Vector3.UnitY * (.12f * scale), .22f * scale, .22f * scale);
        return ArmPlacer.Outside(grip, outside, limbs[..count]);
    }
}
