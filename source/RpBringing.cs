using System;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

public sealed partial class Plugin {
    /// <summary>An arm that brings something to where something's done with it, and back: joint by joint, from how it holds it to how it
    /// has it there. (In a line, the wrist went through places no wrist goes.) The arm's own frame, as HandPlace.</summary>
    internal sealed class RpBringing {
        private const float D = MathF.PI / 180;
        private readonly float[] from = new float[HandPlace.Joints], there = new float[HandPlace.Joints], going = new float[HandPlace.Joints];
        private Vector3 wrist, fingers = Vector3.UnitZ, palm = -Vector3.UnitX;
        private SlappyProps.Pose inHand;
        private bool nowhere;
        internal Vector3 Elbow;
        internal Quaternion Collar = Quaternion.Identity;
        /// <summary>Whether where it is now is known; how far it's gone over (0: as it's held).</summary>
        internal bool Known;
        internal float Much;

        internal void From(ReadOnlySpan<float> joints, Vector3 wrist, Vector3 fingers, Vector3 palm, SlappyProps.Pose inHand, bool alone = false) {
            (this.wrist, this.fingers, this.palm, this.inHand, nowhere) = (wrist, fingers, palm, inHand, false);
            if(alone) PropMotion.Put(joints, wrist, fingers, palm, 0, from); else joints.CopyTo(from);
        }

        internal void Nowhere() { nowhere = true; Array.Clear(from); }

        /// <summary>Which way round the hand has it there: what's easy, and near to how the arm is now.</summary>
        internal float Round(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable) => Round(hold, grip, axis, side, knuckles, toTable, out _);
        internal float Round(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable, out float least) {
            Span<float> q = stackalloc float[HandPlace.Joints];
            var best = 0f;
            least = float.MaxValue;
            for(var k = -11; k <= 12; k++) {
                var by = k * 15 * D;
                var (w, f, n) = hold.Hand(grip, axis, Vector3.Transform(side, Quaternion.CreateFromAxisAngle(axis, by)), knuckles);
                var cost = PropMotion.Solve(HandPlace.Shoulder + w * toTable, f, n, from, nowhere ? 0 : .12f, q);
                if(cost < least) (least, best) = (cost, by);
            }
            return best;
        }

        /// <summary>How hard a hand has it so, by itself.</summary>
        internal static float Hard(RpGripped hold, Vector3 grip, Vector3 axis, Vector3 side, float knuckles, float toTable) {
            Span<float> q = stackalloc float[HandPlace.Joints], none = stackalloc float[HandPlace.Joints];
            var (w, f, n) = hold.Hand(grip, axis, side, knuckles);
            return PropMotion.Solve(HandPlace.Shoulder + w * toTable, f, n, none, 0, q);
        }

        /// <summary>How far round it is in the hand there from how it's held.</summary>
        internal float Turned(SlappyProps.Pose inThere) => nowhere ? 0 : 2 * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(inHand.Turn, inThere.Turn)), 0, 1));

        internal void Sets(Vector3 wrist, Vector3 fingers, Vector3 palm) { PropMotion.Solve(wrist, fingers, palm, from, nowhere ? 0 : .12f, there); Much = 0; }

        /// <summary>The hand <paramref name="much"/> of the way there, and what's in it (in the hand's frame, the world's metres).</summary>
        internal (Vector3 Wrist, (Vector3 Fingers, Vector3 Palm) Hand, SlappyProps.Pose In) There(Vector3 wrist, Vector3 fingers, Vector3 palm, float much, float dt, float outward, SlappyProps.Pose inThere) {
            Much = much;
            Span<float> next = stackalloc float[HandPlace.Joints];
            PropMotion.Put(there, wrist, fingers, palm, 0, next);
            for(var i = 0; i < next.Length; i++) there[i] += Math.Clamp(next[i] - there[i], -9 * dt, 9 * dt);
            if(nowhere) much = 1;
            for(var i = 0; i < next.Length; i++) going[i] = from[i] + (there[i] - from[i]) * much;
            HandPlace.Posed at = HandPlace.Pose(going), a = HandPlace.Pose(from), b = HandPlace.Pose(there);
            // (what the solver's wrist leaves out at either end: put back, as much as it's there)
            var offA = Quaternion.Normalize(Quaternion.Inverse(RpFrame(a.Fingers, a.Palm)) * RpFrame(this.fingers, this.palm));
            var offB = Quaternion.Normalize(Quaternion.Inverse(RpFrame(b.Fingers, b.Palm)) * RpFrame(fingers, palm));
            var hand = Quaternion.Normalize(RpFrame(at.Fingers, at.Palm) * Quaternion.Slerp(offA, offB, much));
            var w = at.Wrist + Vector3.Lerp(this.wrist - a.Wrist, wrist - b.Wrist, much);
            Elbow = SafeNormal(at.Elbow - at.Shoulder, -Vector3.UnitY);
            Collar = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -outward * going[HandPlace.Forward]) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, outward * going[HandPlace.Lift]);
            return (w, (Vector3.Transform(Vector3.UnitZ, hand), Vector3.Transform(Vector3.UnitY, hand)), nowhere ? inThere : SlappyProps.Pose.Blend(inHand, inThere, much));
        }
    }
}
