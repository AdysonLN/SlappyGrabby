using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>Per-actor arm rise, hand-swap, spine twist, gaze, and selfie-stick pose state while holding a phone.</summary>
internal sealed class PhoneHolder {
    internal readonly ArmRise Whole = new();                               // (the body turned to it, the head...)
    internal ArmRise Arm = new(), Old = new();                             // (the arm that has it; the one that had it, on its way down)
    internal int Side = -1, OldSide = -1;
    internal float Since;                                                  // (seconds since it changed hands)
    internal float Round;                                                  // (how far round the lens is, in radians, even past half a turn)
    internal float Hips;                                                   // (turned toward the lens, radians, + to the left, eased)
    internal float? Twist;                                                 // (the chest's turn, hips included. Even at zero the hand needs the chest's middle)
    internal GazeHistory Face;                                             // (the face's way to the lens, eased)
    internal float? HeadShare, BackShare;                                  // (how much the phone turns the head and back)
    internal float? Swing;                                                 // (the elbow swung out from hanging, radians, eased)
    internal Rig? Rig;
    internal readonly Dictionary<int, (Vector3 At, Quaternion Turn)> Shown = new(), OldShown = new();   // (each bone of it as posed - all the way up -, off the chest)
    internal (Vector3 At, Quaternion Turn)? Phone, OldPhone;               // (the phone as drawn: the body's frame)
    internal readonly PutArm Put = new();                                  // (PosedArm.cs)
    internal readonly HandLife Life = new();
    internal bool Up;
    internal Vector3? Offset, Stick, Look;                                 // (where it last was, the stick's end, what was looked at: off the head, the body's way round - it's let down from there)
    internal (int Frame, Vector3 Grip, Vector3 End, float Swing)? StickPose;   // (the fist and the far end off it, at the body's pace)
    internal (string Phone, string Stick)? StickLook;

    // (from the hand to the stick and back: each arm bone's turn off the one it hangs on)
    internal bool OnStick;
    internal double SwitchedAt = double.MinValue, ArmSeenAt = double.MinValue;
    internal Dictionary<int, Quaternion> SwitchFrom = new(), SwitchShown = new();
}

// How the arm with the phone moves: up and down joint by joint, as a sign's or a prop's (ArmLife.cs), the phone passed from one hand
// to the other when it changes hands, and up there not quite still. Where the hand goes is the phone's own (Phone.cs,
// the arm to it APE's): in a selfie the camera's the phone, and none of this moves it.
internal sealed partial class PhonePoser {
    private const float PhoneUpTakes = .46f, PhoneDownTakes = .44f;            // (seconds)
    private const float PhonePassFrom = .24f, PhonePassTakes = .24f;           // (changing hands: the other hand's there by then - over it goes)

    /// <summary>(Once a frame) the clocks a moment on. A hand it's only just in: the other one's let down, this one comes up for it.</summary>
    private static void PhoneArmStep(PhoneHolder arm, int side, bool up, float dt) {
        dt = Math.Clamp(dt, 0, .1f);
        arm.Up = up;
        if(arm.Side != side) {
            if(arm.Side >= 0 && up && arm.Arm.At > .05f && arm.Shown.Count > 0) {
                (arm.OldSide, arm.OldPhone, arm.Old) = (arm.Side, arm.Phone, arm.Arm);
                arm.OldShown.Clear();
                foreach(var (bone, shown) in arm.Shown) arm.OldShown[bone] = shown;
                arm.Since = 0;
                arm.Arm = new ArmRise();
            }
            arm.Side = side;
        }
        arm.Since += dt;
        arm.Whole.Step(dt, up, up ? PhoneUpTakes : PhoneDownTakes);
        arm.Arm.Step(dt, up, up ? PhoneUpTakes : PhoneDownTakes);
        if(arm.OldSide < 0) return;
        if(!up || arm.Since > PhonePassFrom + PhonePassTakes * .5f) arm.Old.Step(dt, false, PhoneDownTakes);
        if(arm.Old.At > 0) return;
        arm.OldSide = -1;
        arm.OldShown.Clear();
    }

    /// <summary>The phone where it's drawn: in the hand - just changed hands, still in the other one, then over to this.</summary>
    private static (Vector3 At, Quaternion Turn) PhonePassed(PhoneHolder arm, (Vector3 At, Quaternion Turn) hand) {
        var t = Ape.Posing.MotionMath.Quintic((arm.Since - PhonePassFrom) / PhonePassTakes);
        if(arm.OldPhone is not { } was || t >= 1) { arm.OldPhone = null; return hand; }
        return (Vector3.Lerp(was.At, hand.At, t), Quaternion.Normalize(Quaternion.Slerp(was.Turn, hand.Turn, t)));
    }

    private static hkQsTransformf OnBone(in hkQsTransformf parent, (Vector3 At, Quaternion Turn) own, hkQsTransformf like) {
        var turn = Quaternion.Normalize(TurnOf(parent));
        var at = ToVector(parent.Translation) + Vector3.Transform(own.At, turn);
        var way = Quaternion.Normalize(turn * own.Turn);
        (like.Translation.X, like.Translation.Y, like.Translation.Z) = (at.X, at.Y, at.Z);
        (like.Rotation.X, like.Rotation.Y, like.Rotation.Z, like.Rotation.W) = (way.X, way.Y, way.Z, way.W);
        return like;
    }

    private static (Vector3 At, Quaternion Turn) OffBone(in hkQsTransformf parent, in hkQsTransformf bone) {
        var undo = Quaternion.Inverse(Quaternion.Normalize(TurnOf(parent)));
        return (Vector3.Transform(ToVector(bone.Translation) - ToVector(parent.Translation), undo), Quaternion.Normalize(undo * TurnOf(bone)));
    }

    /// <summary>Everything posed for the phone, part way in: the body as a whole, then the arm joint by joint, off the chest as that's
    /// got to by now. (All the way up: as posed.) And the arm it was in before, on its way down.</summary>
    private unsafe void PhoneArmBlend(nint actor, PhoneHolder arm, Body body, hkaPose* pose, int top, int fore, int hand, Dictionary<int, hkQsTransformf> starts, HashSet<int> touched, float weight) {
        if(Skeletons.Of(pose) is var rig && arm.Rig != rig) { arm.Rig = rig; arm.Shown.Clear(); arm.OldShown.Clear(); arm.OldSide = -1; }
        var tree = Subtree(body, pose, top);
        var on = pose->Skeleton->ParentIndices[top];
        var chest = on < 0 ? null : BoneAt(pose, on, hkaPose.PropagateOrNot.DontPropagate);
        var posed = chest == null ? default : *chest;
        if(weight < .999f) {
            var mine = armPose.ArmBones;
            mine.Clear();
            foreach(var index in tree) mine.Add(index);
            foreach(var (index, start) in starts) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null || !touched.Contains(index) || chest != null && mine.Contains(index)) continue;
                *bone = Blend(start, *bone, weight);
            }
        }
        if(chest == null) return;
        // (the arm as posed goes with the chest; the animation's own hangs on it as it did)
        Dictionary<int, hkQsTransformf> From(int[] bones) {
            var from = armPose.BlendFrom;
            from.Clear();
            if(!starts.TryGetValue(on, out var chestWas)) chestWas = *chest;
            foreach(var index in bones) if(starts.TryGetValue(index, out var start)) from[index] = OnBone(*chest, OffBone(chestWas, start), start);
            return from;
        }
        if(weight < .999f) foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) *bone = OnBone(*chest, OffBone(posed, *bone), *bone);
        }
        // (on its way down: as it was held to the last, whatever's become of the camera or the stick)
        if(arm.Up) arm.Shown.Clear();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            if(arm.Up) arm.Shown[index] = OffBone(*chest, *bone);
            else if(arm.Shown.TryGetValue(index, out var held)) *bone = OnBone(*chest, held, *bone);
        }
        if(arm.Arm.At < 1) BlendArmRise(body, pose, tree, fore, hand, From(tree), touched, arm.Arm.At);
        if(arm.OldSide < 0) return;
        var s = SideName[arm.OldSide];
        var oldUpper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s));
        var oldFore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s));
        var oldHand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
        // (that hand's taken hold of something meanwhile: it's that one's)
        if(oldUpper < 0 || oldFore < 0 || oldHand < 0 || scene.Posed.Has(actor, oldUpper) || handsWithPhone.ContainsKey(actor)) { arm.OldSide = -1; return; }
        var oldTop = handPoser.ArmTop(body, pose, arm.OldSide, oldUpper);
        if(pose->Skeleton->ParentIndices[oldTop] != on) { arm.OldSide = -1; return; }
        var oldTree = Subtree(body, pose, oldTop);
        foreach(var index in oldTree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || !arm.OldShown.TryGetValue(index, out var had)) continue;
            *bone = OnBone(*chest, had, *bone);
            touched.Add(index);
        }
        BlendArmRise(body, pose, oldTree, oldFore, oldHand, From(oldTree), touched, arm.Old.At);
    }

    /// <summary>How much of an arm's own life the one with the phone has: none in your own shot - that's kept still; on the stick only
    /// the hand, its far end stays.</summary>
    private float PhoneLoose(bool isSelf, bool sticking) => isSelf && phone.Mode != 2 ? 0 : sticking ? .4f : .8f;
}
