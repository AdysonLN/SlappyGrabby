using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A hand's sign, a toy in a hand: the arm goes up and down as an arm does - the shoulder first, the wrist and the fingers after
// it, no jolt at either end - and up there it isn't stone. Both on top of where the hand's been put, never instead of it.
public sealed partial class Plugin {
    /// <summary>How far up an arm is: a clock from 0 to 1 that sets off and turns back softly.</summary>
    internal sealed class ArmRise {
        public float At;
        private float speed;
        public void Step(float dt, bool up, float takes) {
            speed += ((up ? 1 : -1) / takes - speed) * (1 - MathF.Exp(-dt * 11));
            At += speed * dt;
            if(At is <= 0 or >= 1) (At, speed) = (Math.Clamp(At, 0, 1), 0);
        }
        /// <summary>All of the arm together: what goes with it (the body, Customize+'s turns let go of).</summary>
        public float Share => ArmSmooth(At);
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

    /// <summary>The little a hand held up moves by itself: it sways, it's behind when the body moves, it goes a little with what the
    /// animation does. By the time and what it is: a pair sees the same.</summary>
    internal sealed class HandLife {
        private PropLife? life;
        private SignEditData was;
        private float still = 1;

        /// <summary>How much further it is, in arm lengths, and turned (the chest's frame). <paramref name="both"/>: a two-handed sign -
        /// both hands just the same, from the middle of the chest.</summary>
        public (Vector3 Move, Quaternion Turn) Step(float dt, float much, uint seed, SignEditData edit, Vector3 at, Quaternion chest, Vector3 animated, float outward, bool both, double time) {
            // (being moved by its handle: it holds still for that)
            still = edit != was ? 0 : MathF.Min(1, still + dt / .35f);
            was = edit;
            life ??= new PropLife(seed, PropLife.Kind.Other);
            life.Much = much;
            life.Calm = still < 1 || much <= 0;
            if(both) outward = 1;
            life.Step(dt, new PropLife.Body(at, chest, both ? Vector3.Zero : OwnSide(animated, outward), time, 0, outward));
            var (move, spin) = life.Loose();
            // (a turn's mirrored the other way about)
            if(outward < 0) (move, spin) = (OwnSide(move, outward), new Vector3(spin.X, -spin.Y, -spin.Z));
            var angle = spin.Length();
            return (move / HandPlace.Arm, angle < 1e-6f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(spin / angle, angle));
        }
    }

    /// <summary>How much of that a sign has: none that touches something - a finger on the lips, a hand in a pair's, arms crossed.</summary>
    internal static float SignLoose(SignArm arm, bool onPhone, bool touches) =>
        onPhone || touches || arm.Choice.Duo != null || arm.Choice.Kind == Gesture.CrossedArms || SuggestiveSign(arm.Choice.Kind) || AtFace(arm.Choice.Kind) ? 0 :
        (PairedSign(arm.Choice.Kind) ? .7f : 1) * (arm.Choice.Animate ? .5f : 1);
}
