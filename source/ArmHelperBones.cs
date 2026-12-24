using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The arm's helper bones: the skin round the shoulder hangs off one (n_hkata), the skin round the elbow off another (n_hhiji).
// In the game's own animation each follows the arm - the shoulder's turns about its own length as the upper arm turns, the
// elbow's sits halfway between the upper arm and the forearm (measured over its emote loops: half the elbow's bend, to 0.3 of a
// degree). An arm posed here left the shoulder's where the animation had it, and the elbow's at its rest: a hand up behind your
// head on a standing idle's helpers, the shoulder's skin wrung round by 60 degrees and the elbow's dragged along by the forearm.
public sealed partial class Plugin {
    /// <summary>The shoulder's helper turned as the game has it for the upper arm as posed now (ArmHelperData.cs) -
    /// <paramref name="share"/> of the way there from where it is.</summary>
    private static unsafe void ShoulderHelperFollow(Body body, hkaPose* pose, int side, int upper, HashSet<int> touched, float share = 1) {
        var helper = BoneIndex(body, pose, $"n_hkata_{SideName[side]}");
        var parents = pose->Skeleton->ParentIndices;
        var reference = pose->Skeleton->ReferencePose;
        if(helper < 0 || upper < 0 || Math.Max(helper, upper) >= Math.Min(parents.Length, reference.Length) || parents[helper] != upper) return;
        int collar = parents[upper];
        if(collar < 0 || !Read(pose, upper, out _, out var upperTurn) || !Read(pose, collar, out _, out var collarTurn) || !Read(pose, helper, out var at, out var helperNow)) return;
        static Quaternion Rest(in hkQsTransformf t) => Quaternion.Normalize(new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W));
        var off = Quaternion.Normalize(Quaternion.Inverse(Rest(reference[upper])) * Quaternion.Inverse(collarTurn) * upperTurn);
        if(off.W < 0) off = Quaternion.Negate(off);
        // (the table's the left arm's: the right arm's turn mirrored onto it, and the answer back)
        float x = side == 0 ? off.X : -off.X, y = side == 0 ? off.Y : -off.Y, z = off.Z;
        // (the samples nearest that turn, each with its change followed out to here)
        var samples = ShoulderHelperSamples;
        var nearest = float.MaxValue;
        for(var k = 0; k < samples.Length; k += 7) {
            float dx = x - samples[k], dy = y - samples[k + 1], dz = z - samples[k + 2];
            nearest = MathF.Min(nearest, dx * dx + dy * dy + dz * dz);
        }
        float turn = 0, weights = 0;
        for(var k = 0; k < samples.Length; k += 7) {
            float dx = x - samples[k], dy = y - samples[k + 1], dz = z - samples[k + 2], far = dx * dx + dy * dy + dz * dz;
            var weight = MathF.Exp(-(far - nearest) / (2 * ShoulderHelperWide * ShoulderHelperWide));
            if(weight < 1e-4f) continue;
            var reach = MathF.Min(1, ShoulderHelperReach / MathF.Sqrt(MathF.Max(far, 1e-12f)));
            turn += weight * (samples[k + 3] + (dx * samples[k + 4] + dy * samples[k + 5] + dz * samples[k + 6]) * reach);
            weights += weight;
        }
        turn /= weights;
        if(!float.IsFinite(turn)) return;
        turn = Math.Clamp(turn, ShoulderHelperMin, ShoulderHelperMax) * (side == 0 ? 1 : -1) * MathF.PI / 180;
        // (turned as a whole, what hangs off it with it: a sleeve's own bones keep their place on it)
        var want = Quaternion.Normalize(upperTurn * Rest(reference[helper]) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, turn));
        RotateSubtree(body, pose, helper, at, Quaternion.Slerp(Quaternion.Identity, Short(Quaternion.Normalize(want * Quaternion.Inverse(helperNow))), share), touched);
    }

    private static Quaternion Short(Quaternion q) => q.W < 0 ? Quaternion.Negate(q) : q;

    /// <summary>The elbow's helper halfway between the upper arm and the forearm as posed now - as a grip's arm has it
    /// (NaturalArm.ElbowHelper) - <paramref name="share"/> of the way there from where it is.</summary>
    private unsafe void ElbowHelperFollow(Body body, hkaPose* pose, int side, int upper, int fore, int hand, HashSet<int> touched, float share = 1) {
        if(NaturalArmRest(body, pose, side, upper, fore, hand) is not { ElbowHelperBone: >= 0 } rest) return;
        if(!Read(pose, upper, out _, out var upperTurn) || !Read(pose, fore, out _, out var foreTurn) || !Read(pose, rest.ElbowHelperBone, out var at, out var helperNow)) return;
        var want = Quaternion.Normalize(foreTurn * NaturalArm.ElbowHelper(rest, Quaternion.Inverse(upperTurn) * foreTurn));
        RotateSubtree(body, pose, rest.ElbowHelperBone, at, Quaternion.Slerp(Quaternion.Identity, Short(Quaternion.Normalize(want * Quaternion.Inverse(helperNow))), share), touched);
    }
}
