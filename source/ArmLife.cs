using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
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
        public void Step(float dt, bool up, float takes) => At = MotionMath.Rise(At, ref speed, up ? 1 : 0, takes, dt);
        /// <summary>All of the arm together: what goes with it (the body, Customize+'s turns let go of).</summary>
        public float Share => MotionMath.Quintic(At);
    }

    /// <summary>Between the animation and our reach, all joints at the same share.</summary>
    internal static void BlendArm(Body body, PoseView pose, int[] tree, Dictionary<int, hkQsTransformf> starts, HashSet<int> touched, float all) =>
        ArmPairOf(body, pose)?.Blend.Apply(pose, tree, starts, touched, new Vector4(all), -1, -1, -1, 0, null);

    /// <summary>The arm part way up, joint by joint: the same way back down.</summary>
    internal static void BlendArmRise(Body body, PoseView pose, int[] tree, int fore, int hand, Dictionary<int, hkQsTransformf> starts, HashSet<int> touched, float at) =>
        ArmPairOf(body, pose)?.Blend.Apply(pose, tree, starts, touched, MotionMath.RiseWeights(at), -1, fore, hand, 0, null);

    /// <summary>As above, letting the holder steady the local turns of the upper arm, forearm and wrist.</summary>
    internal static void BlendArmRise<T>(Body body, PoseView pose, int[] tree, int fore, int hand, Dictionary<int, hkQsTransformf> starts, HashSet<int> touched, float at,
        int upper, T state, Func<T, int, Quaternion, Quaternion> steady) =>
        ArmPairOf(body, pose)?.Blend.Apply(pose, tree, starts, touched, MotionMath.RiseWeights(at), upper, fore, hand, state, steady);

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

internal sealed unsafe partial class Rig {
    /// <summary>Scratch for the bone update, sized with the rig. Only this branch's entries are current.</summary>
    internal sealed class ArmBlend {
        private readonly int[] parents;
        private readonly MotionTransform[] start, goal, result;
        private readonly byte[] owned;
        private readonly float[] weights;

        public ArmBlend(PoseRig rig) {
            var n = rig.Bones.Length;
            parents = new int[n];
            for(var i = 0; i < n; i++) parents[i] = rig.Bones[i].Parent;
            start = new MotionTransform[n];
            goal = new MotionTransform[n];
            result = new MotionTransform[n];
            owned = new byte[n];
            weights = new float[n];
        }

        private static MotionTransform Model(in hkQsTransformf bone) => new(ToVector(bone.Translation), TurnOf(bone), ToVector(bone.Scale));

        public void Apply<T>(PoseView pose, int[] tree, Dictionary<int, hkQsTransformf> starts, HashSet<int> touched, Vector4 share,
            int upper, int fore, int hand, T state, Func<T, int, Quaternion, Quaternion>? steady) {
            if(tree.Length == 0) return;
            var root = tree[0];
            foreach(var i in tree) {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null || (uint)i >= parents.Length) return;
                goal[i] = Model(*bone);
                start[i] = starts.TryGetValue(i, out var from) ? Model(from) : goal[i];
                owned[i] = touched.Contains(i) ? (byte)1 : (byte)0;
                var parent = parents[i];
                if(i != root && (parent < root || parent >= i)) return;
                weights[i] = i == hand ? share.Z : i == fore ? share.Y : i == root ? share.X
                    : parent == hand ? share.W : weights[parent];
            }
            // APE leaves the buffer alone if any input is bad. Never write the previous arm.
            result[root] = default;
            MotionMath.BlendBranch(parents, tree, start, goal, owned, weights, result);
            if(result[root].Rotation == default) return;
            var shown = result;
            if(steady != null) {
                // A steadied turn carries the whole branch below it. The scales are already in model space.
                shown = goal;
                shown[root] = result[root];
                foreach(var i in tree.AsSpan(1)) {
                    var parent = parents[i];
                    var local = MotionMath.Relative(result[parent], result[i]);
                    var joint = i == upper ? 0 : i == fore ? 1 : i == hand ? 2 : -1;
                    if(joint >= 0) local = local with { Rotation = steady(state, joint, local.Rotation) };
                    var up = shown[parent];
                    if(parent == root) up = up with { Rotation = Quaternion.Normalize(up.Rotation) };
                    shown[i] = MotionMath.Compose(up, local) with { Scale = result[i].Scale };
                }
            }
            foreach(var i in tree) {
                ref readonly var t = ref shown[i];
                if(!float.IsFinite(t.Position.LengthSquared() + t.Rotation.LengthSquared() + t.Scale.LengthSquared())) return;
            }
            foreach(var i in tree) {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) return;
                ref readonly var t = ref shown[i];
                bone->Translation.X = t.Position.X; bone->Translation.Y = t.Position.Y; bone->Translation.Z = t.Position.Z;
                bone->Rotation.X = t.Rotation.X; bone->Rotation.Y = t.Rotation.Y; bone->Rotation.Z = t.Rotation.Z; bone->Rotation.W = t.Rotation.W;
                bone->Scale.X = t.Scale.X; bone->Scale.Y = t.Scale.Y; bone->Scale.Z = t.Scale.Z;
            }
        }
    }
}
