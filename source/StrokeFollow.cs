using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

internal sealed class StrokeFollow(Scene scene, CumAim cumAim, Oral oral, Shafts shafts, SkinNow skinNow, StrokeFollow.ShaftNow StrokeShaftNow) {
    internal delegate bool ShaftNow(nint actor, int chain, float grip, out Vector3 at, out Vector3 dir, out int used);

    // Capture the actual wrist after the hand solver has fitted the fingers.
    // The local contact includes the user's grip angle, radius and nudges.
    internal readonly record struct StrokeLink(HandHold Hold, nint Holder, int Side, nint Shaft, int Chain, float T,
        Vector3 Point, Vector3 Direction, Vector3 Wrist, Quaternion Turn, float Weight, bool ByGrasp) {
        public Vector3 CarriedPoint(Vector3 wrist, Quaternion turn) =>
            wrist + Vector3.Transform(Point - Wrist, turn * Quaternion.Inverse(Turn));

        public (Vector3 At, Quaternion Turn) WristTarget(Vector3 point, Vector3 direction) {
            var swing = FromTo(Direction, direction);
            return (point + Vector3.Transform(Wrist - Point, swing), Quaternion.Normalize(swing * Turn));
        }
    }

    private readonly List<StrokeLink> strokeLinks = new();
    private readonly HashSet<nint> strokeLifted = new();
    private readonly HashSet<nint> strokeAdjusted = new();

    internal void Add(StrokeLink link) => strokeLinks.Add(link);
    internal void Clear() => strokeLinks.Clear();

    // Fit one rotation around the base to the hand(s). A grip near the base
    // has little leverage. Longitudinal travel remains the stroke's own.
    private struct StrokeLift {
        private float torque, leverage;
        public void Add(Vector3 axis, Vector3 radius, Vector3 offset, float weight) {
            var tangent = Vector3.Cross(axis, radius);
            torque += Vector3.Dot(tangent, offset) * weight;
            leverage += tangent.LengthSquared();
        }

        public readonly float Angle(float length, float room) {
            var soft = .24f * length;
            var angle = .8f * torque / (leverage + soft * soft);
            return Math.Clamp(angle, 0, MathF.Min(16f * MathF.PI / 180f, room));
        }
    }

    private bool StrokeCanLift(nint actor) {
        if(cumAim.Aiming(actor)) return false;
        foreach(var (from, on, which, _) in scene.Dps)
            if(from == actor && !DpsLink.Hand(which) && !(which == 2 && oral.OnPussy(from, on))) return false;
        return true;
    }

    // Only the owner's own grip leads the lean. A partner's arm follows the
    // result, and a shaft already constrained by a target keeps that target.
    internal unsafe void LiftHeldShafts(Climaxes climaxes) {
        var climaxMoved = climaxes.Touched();
        if(climaxMoved.Count == 0 || strokeLinks.Count == 0 || PenisZone < 0 ||
           ZoneDef.All[PenisZone].Chains is not { } chains) return;
        strokeLifted.Clear();
        foreach(var link in strokeLinks) {
            var actor = link.Shaft;
            if(actor != link.Holder || !climaxMoved.Contains(actor) || !strokeLifted.Add(actor) ||
               !ObjectAlive(actor) || LalaGuard(actor) || !StrokeCanLift(actor) ||
               (uint)link.Chain >= chains.Length || chains[link.Chain].Length < 2) continue;
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var root, out var turn, out var scale)) continue;
            var body = HandBody(actor);
            var chain = chains[link.Chain];
            var first = BoneIndex(body, pose, chain[0]);
            if(!Read(pose, first, out var pivot, out _) ||
               shafts.ShaftJoints(actor, link.Chain, chain, body, pose, root, turn, scale) is not { } joints || joints.Length < chain.Length) continue;
            var back = Quaternion.Inverse(turn);
            // (its base and tip as they'll be drawn, as the hands' points on it are)
            var start = Vector3.Transform(joints[0] - root, back) / scale;
            var way = Vector3.Transform(joints[^1] - root, back) / scale - start;
            var length = way.Length();
            if(!(length > .01f)) continue;
            var along = way / length;
            var axis = Vector3.Cross(along, Vector3.UnitY);
            if(axis.LengthSquared() < 1e-6f) continue;
            axis = Vector3.Normalize(axis);
            var fit = new StrokeLift();
            foreach(var grip in strokeLinks) {
                if(grip.Holder != actor || grip.Shaft != actor || grip.Chain != link.Chain) continue;
                if(!Read(pose, BoneIndex(body, pose, Climaxes.Limb(grip.Side).End), out var wrist, out var handTurn) ||
                   !StrokeShaftNow(actor, grip.Chain, grip.T, out var point, out var direction, out _)) continue;
                var carried = grip.CarriedPoint(root + Vector3.Transform(wrist * scale, turn), turn * handTurn);
                var radius = Vector3.Transform(point - root, back) / scale - start;
                var pull = Vector3.Transform(carried - point, back) / scale;
                fit.Add(axis, radius, pull, grip.Weight);
                // Near the base a rotation of the palm can matter more than
                // its translation. Use the change relative to the moving hips.
                var carriedDir = Vector3.Transform(grip.Direction, turn * handTurn * Quaternion.Inverse(grip.Turn));
                var lever = .35f * length;
                fit.Add(axis, Vector3.Transform(direction, back) * lever,
                    Vector3.Transform(carriedDir - direction, back) * lever, grip.Weight);
            }
            var angle = fit.Angle(length, MathF.Acos(Math.Clamp(along.Y, -1, 1)));
            if(!(angle > .0001f)) continue;
            using var lent = Spare.Set(out HashSet<int> touched);
            RotateSubtree(body, pose, first, pivot, Quaternion.CreateFromAxisAngle(axis, angle), touched);
        }
    }

    // Read the same point on the live curve after both the lean and pulse.
    // Solve the remaining error with the elbow, preserving the hand's curl.
    internal unsafe void FollowStrokeGrips(Climaxes climaxes) {
        var climaxMoved = climaxes.Touched();
        if(climaxMoved.Count == 0) return;
        strokeAdjusted.Clear();
        climaxes.AddTouchedTo(strokeAdjusted);
        foreach(var link in strokeLinks) {
            var actor = link.Holder;
            if(!climaxMoved.Contains(actor) && (link.ByGrasp || !climaxMoved.Contains(link.Shaft))) continue;
            if(!ObjectAlive(actor) || !ObjectAlive(link.Shaft) || LalaGuard(actor) || LalaGuard(link.Shaft)) continue;
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0) continue;
            var body = HandBody(actor);
            var limb = Climaxes.Limb(link.Side);
            // The grasp driver owns the whole arm, even on the way back to a placed grip.
            if(!link.ByGrasp) {
                if(!Root(actor, out var root, out var turn, out var scale) ||
                   !StrokeShaftNow(link.Shaft, link.Chain, link.T, out var point, out var dir, out _) ||
                   !Read(pose, BoneIndex(body, pose, limb.End), out var wrist, out var current)) continue;
                var (wanted, rotation) = link.WristTarget(point, dir);
                var back = Quaternion.Inverse(turn);
                var target = Vector3.Transform(wanted - root, back) / scale;
                var targetTurn = Quaternion.Normalize(back * rotation);
                var off = Vector3.DistanceSquared(wrist, target);
                if(!float.IsFinite(off) || off > .45f * .45f || !float.IsFinite(targetTurn.W)) continue;
                if(off < 1e-8f && MathF.Abs(Quaternion.Dot(current, targetTurn)) > .999999f) continue;
                climaxes.ReachLimb(body, pose, limb.Upper, limb.Lower, limb.End,
                    Vector3.Lerp(wrist, target, link.Weight), Quaternion.Slerp(current, targetTurn, link.Weight),
                    new Vector3(link.Side == 0 ? 1f : -1f, -.4f, -.35f));
                // Customize+ compares the drawn wrist with the solver's requested
                // transform on the next frame. Carry that reference along too.
                if(link.Hold.Arm.HasWantedHand && Read(pose, BoneIndex(body, pose, limb.End), out var final, out var finalTurn)) {
                    var start = Vector3.Transform(link.Wrist - root, back) / scale;
                    var delta = Quaternion.Normalize(finalTurn * Quaternion.Inverse(back * link.Turn));
                    link.Hold.Arm.WantedHand *= Matrix4x4.CreateTranslation(-start) * Matrix4x4.CreateFromQuaternion(delta) *
                        Matrix4x4.CreateTranslation(final);
                }
            }
            // A paused animation can hand back this same arm next frame.
            // Preserve its original base and recognise the corrected result.
            var upper = BoneIndex(body, pose, limb.Upper);
            if(upper >= 0) foreach(var index in Subtree(body, pose, upper)) {
                if(!scene.Posed.Has(actor, index) || !body.Last.TryGetValue(index, out var write) || !write.Valid ||
                   !PeekModel(pose, index, out var result)) continue;
                write.Result = result;
                body.Last[index] = write;
            }
            strokeAdjusted.Add(actor);
        }
        // Earlier hand and skin caches describe the pose before the recoil.
        foreach(var actor in strokeAdjusted) {
            if(!ObjectAlive(actor)) continue;
            BodyFor(actor).ClimaxPosedFrame = renderFrame;
            skinNow.Forget(actor);
            if(Follows(actor)) RecordPre(actor);
        }
    }
}
