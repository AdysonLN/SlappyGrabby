using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// A hand's sign, a toy in a hand: the arm goes up and down as an arm does - the shoulder first, the wrist and the fingers after
// it, no jolt at either end - and up there it isn't stone. Both on top of where the hand's been put, never instead of it.
internal sealed partial class Arms {
    /// <summary>How far up an arm is: a clock from 0 to 1 that sets off and turns back softly.</summary>
    internal sealed class ArmRise {
        public float At { get; private set; }
        private float speed;
        /// <summary>That far up at once: it goes by another's clock, or comes in the place of something that was up.</summary>
        public void To(float at) => At = at;
        public void Step(float dt, bool up, float takes) {
            speed += ((up ? 1 : -1) / takes - speed) * (1 - MathF.Exp(-dt * 11));
            At += speed * dt;
            if(At is <= 0 or >= 1) (At, speed) = (Math.Clamp(At, 0, 1), 0);
        }
        /// <summary>All of the arm together: what goes with it (the body, Customize+'s turns let go of).</summary>
        public float Share => ArmSmooth(At);
    }

    /// <summary>Blends an arm (its bones parent first) between the animation's and ours, joint by joint: each bone's turn
    /// and offset against its parent blended, then carried down the blended parent. Bone by bone in model space (as it
    /// was), every bone took its own straight line - the arm coming back from a reach fell out of joint on the way: bones
    /// pulled apart and squashed together, their turns not matching where they were, the skin warped.</summary>
    internal static unsafe void BlendArm(hkaPose* pose, int[] tree, Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float all, Func<int, float>? each = null,
        Func<int, Quaternion, Quaternion>? then = null) {
        var parents = pose->Skeleton->ParentIndices;
        var ours = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) ours[index] = *bone;
        }
        var done = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            if(!ours.TryGetValue(index, out var to)) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var from = blendFrom.TryGetValue(index, out var f) ? f : to;
            var parent = index < parents.Length ? parents[index] : -1;
            var w = each?.Invoke(index) ?? all;
            hkQsTransformf result;
            if(parent >= 0 && done.TryGetValue(parent, out var parentNow) && ours.TryGetValue(parent, out var parentOurs)) {
                var parentFrom = blendFrom.TryGetValue(parent, out var pf) ? pf : parentOurs;
                // (its place and turn against its parent: in the animation's arm, and in ours)
                static (Vector3 At, Quaternion Turn) Against(hkQsTransformf p, hkQsTransformf c) {
                    var undo = Quaternion.Inverse(Quaternion.Normalize(TurnOf(p)));
                    return (Vector3.Transform(ToVector(c.Translation) - ToVector(p.Translation), undo), Quaternion.Normalize(undo * TurnOf(c)));
                }
                var (fromAt, fromTurn) = Against(parentFrom, from);
                var (toAt, toTurn) = Against(parentOurs, to);
                if(!touched.Contains(index)) { fromAt = toAt; fromTurn = toTurn; }   // (not ours: it just rides along)
                var at = Vector3.Lerp(fromAt, toAt, w);
                var turn = Quaternion.Slerp(fromTurn, toTurn, w);
                if(then != null) turn = then(index, turn);
                var parentTurn = Quaternion.Normalize(TurnOf(parentNow));
                result = to;
                var modelAt = ToVector(parentNow.Translation) + Vector3.Transform(at, parentTurn);
                var modelTurn = Quaternion.Normalize(parentTurn * turn);
                var scale = Vector3.Lerp(ToVector(from.Scale), ToVector(to.Scale), w);
                result.Translation.X = modelAt.X; result.Translation.Y = modelAt.Y; result.Translation.Z = modelAt.Z;
                result.Rotation.X = modelTurn.X; result.Rotation.Y = modelTurn.Y; result.Rotation.Z = modelTurn.Z; result.Rotation.W = modelTurn.W;
                result.Scale.X = scale.X; result.Scale.Y = scale.Y; result.Scale.Z = scale.Z;
            } else result = touched.Contains(index) ? Blend(from, to, w) : to;
            if(!float.IsFinite(result.Translation.X) || !float.IsFinite(result.Rotation.W)) result = Blend(from, to, w);
            *bone = result;
            done[index] = result;
        }
    }

    // (from standing still to standing still, its change too)
    internal static float ArmSmooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * x * (10 - 15 * x + 6 * x * x); }

    /// <summary>The arm part way up, joint by joint: the same way back down.</summary>
    internal static unsafe void BlendArmRise(hkaPose* pose, int[] tree, int fore, int hand, System.Collections.Generic.Dictionary<int, FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf> starts,
        System.Collections.Generic.HashSet<int> touched, float at, System.Func<int, Quaternion, Quaternion>? then = null) {
        var parents = pose->Skeleton->ParentIndices;
        float upper = ArmSmooth(at / .94f), forearm = ArmSmooth((at - .03f) / .94f), wrist = ArmSmooth((at - .12f) / .88f), fingers = ArmSmooth((at - .08f) / .90f);
        BlendArm(pose, tree, starts, touched, upper, index => {
            for(var i = index; i >= 0 && i < parents.Length; i = parents[i]) {
                if(i == hand) return index == hand ? wrist : fingers;
                if(i == fore) return forearm;
            }
            return upper;
        }, then: then);
    }

    /// <summary>Something said a few times a second, gone after smoothly every frame.</summary>
    internal sealed class SeenPoint {
        private Vector3 half, shown;
        private bool known;
        public Vector3 Step(Vector3 said, float dt) {
            if(!known) { (half, shown, known) = (said, said, true); return said; }
            if(shown == said && half == said) return said;
            var k = 1 - MathF.Exp(-dt * 16);
            half += (said - half) * k;
            shown += (half - shown) * k;
            if(Vector3.DistanceSquared(half, said) + Vector3.DistanceSquared(shown, said) < 1e-8f) half = shown = said;
            return shown;
        }
    }
}
