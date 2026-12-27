using System;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

internal sealed partial class PropHands {
    /// <summary>An arm that brings something to where something's done with it, and back: joint by joint, from how it holds it to how it
    /// has it there. (In a line, the wrist went through places no wrist goes.) The arm's own frame, as HandPlace.</summary>
    internal sealed class RpBringing {
        private const float D = MathF.PI / 180;
        private readonly float[] from = new float[HandPlace.Joints], there = new float[HandPlace.Joints], first = new float[HandPlace.Joints], going = new float[HandPlace.Joints];
        private Vector3 wrist, fingers = Vector3.UnitZ, palm = -Vector3.UnitX;
        private SlappyProps.Pose inHand;
        private bool nowhere;
        internal Vector3 Elbow;
        internal Quaternion Collar = Quaternion.Identity;
        /// <summary>Whether where it is now is known; how far it's gone over (0: as it's held).</summary>
        internal bool Known;
        internal float Much;
        /// <summary>What's brought there goes on being turned and moved (a glass at somebody's lips): the whole arm goes along with that.</summary>
        internal bool Follows;

        internal void From(ReadOnlySpan<float> joints, Vector3 wrist, Vector3 fingers, Vector3 palm, SlappyProps.Pose inHand, bool alone = false) {
            (this.wrist, this.fingers, this.palm, this.inHand, nowhere) = (wrist, fingers, palm, inHand, false);
            if(alone) PropMotion.Put(joints, wrist, fingers, palm, 0, from); else joints.CopyTo(from);
        }

        /// <summary>The arm it set off from, all of it.</summary>
        internal ArmAt Arm { get { var p = HandPlace.Guide.Pose(from); return ArmAt.Of(p.Elbow - p.Shoulder, wrist - p.Elbow, fingers, palm); } }
        /// <summary>What's in it, as it had that where it set off from.</summary>
        internal SlappyProps.Pose InHand => inHand;

        internal void Nowhere() { nowhere = true; Array.Clear(from); }

        private Vector3 round;                             // (which way it's let turn round in the hand)
        /// <summary>What's in the hand, so far over to how it's to be in it there. Turned right round in it, it's the same way all along: the short way's the one
        /// at one moment and the other at the next.</summary>
        private SlappyProps.Pose Between(SlappyProps.Pose to, float much) {
            var by = EvenTurn.Log(Quaternion.Normalize(Quaternion.Inverse(inHand.Turn) * to.Turn));
            var far = by.Length();
            if(far > 1.5f && round != default && Vector3.Dot(by, round) < 0) by *= 1 - MathF.Tau / far;
            if(far > 1.5f) round = by;
            return new SlappyProps.Pose(Vector3.Lerp(inHand.At, to.At, much), Quaternion.Normalize(inHand.Turn * EvenTurn.Exp(by * much)));
        }

        /// <summary>Which way round the hand has it there: what's easy, and near to how the arm is now.</summary>
        internal float Round(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable) => Round(hold, grip, axis, side, knuckles, toTable, out _);
        internal float Round(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable, out float least, bool rough = false) {
            // (all the way round roughly, then only what came out best of that properly: every one of them properly was a frame you'd see)
            Span<float> costs = stackalloc float[24], q = stackalloc float[HandPlace.Joints];
            float Cost(int k, bool rough, Span<float> q) {
                var (w, f, n) = hold.Hand(grip, axis, Vector3.Transform(side, Quaternion.CreateFromAxisAngle(axis, (k - 11) * 15 * D)), knuckles);
                var cost = PropMotion.Solve(HandPlace.Shoulder + w * toTable, f, n, from, nowhere ? 0 : .12f, q, rough);
                return cost + FoldCost(Folded(q, HandPlace.Shoulder + w * toTable, f));
            }
            for(var k = 0; k < 24; k++) costs[k] = Cost(k, true, q);
            var best = 0;
            for(var k = 1; k < 24; k++) if(costs[k] < costs[best]) best = k;
            least = costs[best];
            if(rough) return (best - 11) * 15 * D;
            least = float.MaxValue;
            for(var pass = 0; pass < 2; pass++) {
                var next = 0;
                for(var k = 1; k < 24; k++) if(costs[k] < costs[next]) next = k;
                costs[next] = float.MaxValue;
                var cost = Cost(next, false, q);
                if(cost < least) (least, best) = (cost, next);
            }
            return (best - 11) * 15 * D;
        }

        /// <summary>How hard a hand has it so, by itself.</summary>
        internal static float Hard(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable) {
            Span<float> q = stackalloc float[HandPlace.Joints], none = stackalloc float[HandPlace.Joints];
            var (w, f, n) = hold.Hand(grip, axis, side, knuckles);
            var cost = PropMotion.Solve(HandPlace.Shoulder + w * toTable, f, n, none, 0, q);
            return cost + FoldCost(Folded(q, HandPlace.Shoulder + w * toTable, f));
        }

        /// <summary>How far the hand's really bent on that arm, there (degrees): what a solver's wrist doesn't give is put on it all the same.</summary>
        internal static float Folded(ReadOnlySpan<float> arm, Vector3 wrist, Vector3 fingers) => MathF.Acos(Math.Clamp(Vector3.Dot(SafeNormal(wrist - HandPlace.Guide.Pose(arm).Elbow, -Vector3.UnitY), fingers), -1, 1)) / D;
        internal static float FoldCost(float bent) => 1.6f * MathF.Max(0, bent - 45) + 2.4f * MathF.Max(0, bent - 65);

        /// <summary>How far round it is in the hand there from how it's held.</summary>
        internal float Turned(SlappyProps.Pose inThere) => nowhere ? 0 : 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(inHand.Turn, inThere.Turn)), 0, 1));

        internal void Sets(Vector3 wrist, Vector3 fingers, Vector3 palm) { PropMotion.Solve(wrist, fingers, palm, from, nowhere ? 0 : .12f, there); there.CopyTo(first, 0); Much = 0; round = handWay = heldWay = default; straight = null; }

        private bool? straight;                            // (what's held goes over the short way instead: not settled yet)
        private Vector3 handWay, heldWay;
        /// <summary>Joint by joint it can go a long way round to end up nearly as it was: how much of that's left out.</summary>
        private bool Straight(Quaternion offA, Quaternion offB, Quaternion first, Quaternion last, SlappyProps.Pose inThere, float outward) {
            var (sum, was, held) = (0f, first, round);
            Span<float> mid = stackalloc float[HandPlace.Joints];
            for(var k = 1; k <= 10; k++) {
                for(var i = 0; i < mid.Length; i++) mid[i] = from[i] + (there[i] - from[i]) * k * .1f;
                var at = HandPlace.Guide.Pose(mid);
                var hand = RpFrame(at.Fingers, at.Palm) * Quaternion.Slerp(offA, offB, k * .1f);
                var now = Quaternion.Normalize(RpFrame(PlacedHands.OwnSide(Vector3.Transform(Vector3.UnitZ, hand), outward), PlacedHands.OwnSide(Vector3.Transform(Vector3.UnitY, hand), outward)) * Between(inThere, k * .1f).Turn);
                sum += 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(was, now)), 0, 1));
                was = now;
            }
            round = held;
            var more = sum - 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(first, last)), 0, 1));
            return more > .8f;
        }

        /// <summary>So far over from one turn to another, the short way it set off - past half way round too.</summary>
        private static Quaternion Over(Quaternion a, Quaternion b, float much, ref Vector3 way) {
            var by = EvenTurn.Log(Quaternion.Normalize(Quaternion.Inverse(a) * b));
            var far = by.Length();
            if(far > 1.5f && way != default && Vector3.Dot(by, way) < 0) by *= 1 - MathF.Tau / far;
            way = by;
            return Quaternion.Normalize(a * EvenTurn.Exp(by * much));
        }

        /// <summary>The hand <paramref name="much"/> of the way there, and what's in it (in the hand's frame, the world's metres).</summary>
        internal (Vector3 Wrist, (Vector3 Fingers, Vector3 Palm) Hand, SlappyProps.Pose In) There(Vector3 wrist, Vector3 fingers, Vector3 palm, float much, float dt, float outward, SlappyProps.Pose inThere) {
            Much = much;
            Span<float> next = stackalloc float[HandPlace.Joints];
            if(Follows) PropMotion.Solve(wrist, fingers, palm, there, .12f, next, true); else PropMotion.Put(there, wrist, fingers, palm, 0, next);
            // (never over to another way of having the arm there while it's on its way: what that leaves out is put on the hand below)
            var (room, rate) = Follows ? (9f, 3.5f) : (.45f, 9f);
            for(var i = 0; i < next.Length; i++) there[i] += Math.Clamp(Math.Clamp(next[i], first[i] - room, first[i] + room) - there[i], -rate * dt, rate * dt);
            if(nowhere) much = 1;
            for(var i = 0; i < next.Length; i++) going[i] = from[i] + (there[i] - from[i]) * much;
            Ape.Posing.ArmGuidePose at = HandPlace.Guide.Pose(going), a = HandPlace.Guide.Pose(from), b = HandPlace.Guide.Pose(there);
            // (what the solver's wrist leaves out at either end: put back, as much as it's there)
            var offA = Quaternion.Normalize(Quaternion.Inverse(RpFrame(a.Fingers, a.Palm)) * RpFrame(this.fingers, this.palm));
            var offB = Quaternion.Normalize(Quaternion.Inverse(RpFrame(b.Fingers, b.Palm)) * RpFrame(fingers, palm));
            var hand = Quaternion.Normalize(RpFrame(at.Fingers, at.Palm) * Quaternion.Slerp(offA, offB, much));
            var w = at.Wrist + Vector3.Lerp(this.wrist - a.Wrist, wrist - b.Wrist, much);
            Elbow = SafeNormal(at.Elbow - at.Shoulder, -Vector3.UnitY);
            Collar = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -outward * going[HandPlace.Forward]) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, outward * going[HandPlace.Lift]);
            var held = nowhere ? inThere : Between(inThere, much);
            if(!nowhere) {
                // (what's in it is the world's, not mirrored: so's the hand here)
                Quaternion one = RpFrame(PlacedHands.OwnSide(this.fingers, outward), PlacedHands.OwnSide(this.palm, outward)), two = RpFrame(PlacedHands.OwnSide(fingers, outward), PlacedHands.OwnSide(palm, outward));
                Quaternion had = Quaternion.Normalize(one * inHand.Turn), has = Quaternion.Normalize(two * inThere.Turn);
                if(straight ??= Straight(offA, offB, had, has, inThere, outward)) {
                    hand = Over(one, two, much, ref handWay);
                    held = held with { Turn = Quaternion.Normalize(Quaternion.Inverse(hand) * Over(had, has, much, ref heldWay)) };
                    return (w, (PlacedHands.OwnSide(Vector3.Transform(Vector3.UnitZ, hand), outward), PlacedHands.OwnSide(Vector3.Transform(Vector3.UnitY, hand), outward)), held);
                }
            }
            return (w, (Vector3.Transform(Vector3.UnitZ, hand), Vector3.Transform(Vector3.UnitY, hand)), held);
        }
    }
}
