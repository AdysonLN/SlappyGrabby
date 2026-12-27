using System;
using System.Numerics;
using Ape.Posing;
using SlappyProps;

namespace GrabbySlappy;

internal sealed partial class PropHands {
    /// <summary>An arm that brings something to where something's done with it, and back: from how it holds it to how it has it there. The arm's
    /// own frame, as HandPlace; what's in the hand is the world's.</summary>
    internal sealed class RpBringing {
        private const int Rounds = 24;                     // (the ways round it looks at: 15 degrees apart)
        private readonly ArmTransfer goes = new(HandPlace.Guide);
        /// <summary>Whether where it is now is known.</summary>
        internal bool Known;
        /// <summary>What's brought there goes on being turned and moved (a glass at somebody's lips): the whole arm goes along with that.</summary>
        internal bool Follows;
        internal Vector3 Elbow => goes.Elbow;
        internal Quaternion Collar { get; private set; } = Quaternion.Identity;

        internal void From(ReadOnlySpan<float> joints, Vector3 wrist, Vector3 fingers, Vector3 palm, SlappyProps.Pose inHand, bool alone = false) =>
            goes.From(joints, HandPlace.Goal(wrist, fingers, palm), new(inHand.At, inHand.Turn), alone);

        internal void Nowhere() => goes.FromNowhere();

        /// <summary>The arm it set off from, all of it.</summary>
        internal ArmSample Arm => goes.Start;
        /// <summary>What's in it, as it had that where it set off from.</summary>
        internal SlappyProps.Pose InHand => new(goes.StartHeld.At, goes.StartHeld.Turn);

        /// <summary>Which way round the hand has it there: what's easy, and near to how the arm is now.</summary>
        internal float Round(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable) => Round(hold, grip, axis, side, knuckles, toTable, out _);
        internal float Round(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable, out float least, bool rough = false) {
            Span<ArmGuideGoal> ways = stackalloc ArmGuideGoal[Rounds];
            var first = GoalOf(hold, grip, axis, side, knuckles, toTable);
            for(var k = 0; k < Rounds; k++) ways[k] = ArmGuide.Turned(first, HandPlace.Shoulder + grip * toTable, axis, Way(k));
            return Way(Math.Max(goes.Easiest(ways, rough ? 0 : 2, out least), 0));
            static float Way(int k) => (k - 11) * MathF.Tau / Rounds;
        }

        /// <summary>How hard a hand has it so, by itself.</summary>
        internal static float Hard(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable) {
            Span<float> q = stackalloc float[HandPlace.Joints], none = stackalloc float[HandPlace.Joints];
            var fit = HandPlace.Guide.Hold(GoalOf(hold, grip, axis, side, knuckles, toTable), none, 0, q);
            return fit.Found ? fit.Cost : float.MaxValue;
        }

        /// <summary>The hand of a hold there (off the shoulder, the world's metres), as the guide has it.</summary>
        internal static ArmGuideGoal GoalOf(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable) {
            var (w, f, n) = hold.Hand(grip, axis, side, knuckles);
            return HandPlace.Goal(HandPlace.Shoulder + w * toTable, f, n);
        }

        /// <summary>How far round it is in the hand there from how it's held.</summary>
        internal float Turned(SlappyProps.Pose inThere) => goes.HeldTurn(new(inThere.At, inThere.Turn));

        internal void Sets(Vector3 wrist, Vector3 fingers, Vector3 palm) => goes.Toward(HandPlace.Goal(wrist, fingers, palm));

        /// <summary>The hand <paramref name="much"/> of the way there, and what's in it (in the hand's frame, the world's metres).</summary>
        internal (Vector3 Wrist, (Vector3 Fingers, Vector3 Palm) Hand, SlappyProps.Pose In) There(Vector3 wrist, Vector3 fingers, Vector3 palm, float much, float dt, float outward, SlappyProps.Pose inThere) {
            var now = goes.Step(HandPlace.Goal(wrist, fingers, palm), new(inThere.At, inThere.Turn), much, dt, outward < 0, Follows);
            Collar = ArmGuide.Collar(goes.Now, outward > 0 ? MotionSide.Left : MotionSide.Right);
            return (now.Wrist, (now.Fingers, now.Palm), new(now.Held.At, now.Held.Turn));
        }
    }
}
