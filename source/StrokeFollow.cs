using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

internal sealed class StrokeFollow(Scene scene, CumAim cumAim, Oral oral, Shafts shafts, SkinNow skinNow, StrokeFollow.ShaftNow StrokeShaftNow) {
    internal delegate bool ShaftNow(nint actor, int chain, float grip, out Vector3 at, out Vector3 dir, out int used);

    // Capture the actual wrist after the hand solver has fitted the fingers.
    // The local contact includes the user's grip angle, radius and nudges.
    internal readonly record struct StrokeLink(HandHold Hold, nint Holder, int Side, nint Shaft, int Chain, float T,
        Vector3 Point, Vector3 Direction, Vector3 Wrist, Quaternion Turn, float Weight, bool ByGrasp) {
        public (Vector3 At, Vector3 Dir) Carried(Vector3 wrist, Quaternion turn) {
            var change = turn * Quaternion.Inverse(Turn);
            return (wrist + Vector3.Transform(Point - Wrist, change), Vector3.Transform(Direction, change));
        }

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

    private bool StrokeCanLift(nint actor) {
        if(cumAim.Aiming(actor)) return false;
        foreach(var (from, on, which, _) in scene.Dps)
            if(from == actor && !DpsLink.Hand(which) && !(which == 2 && oral.OnPussy(from, on))) return false;
        return true;
    }

    /// <summary>Fit the lift to the owner's grips in model metres. A partner's arm follows the result.
    /// A shaft already aimed at a target keeps that target.</summary>
    internal unsafe void LiftHeldShafts(Climaxes climaxes) {
        var climaxMoved = climaxes.Touched();
        if(climaxMoved.Count == 0 || strokeLinks.Count == 0 || PenisZone < 0 ||
           ZoneDef.All[PenisZone].Chains is not { } chains) return;
        strokeLifted.Clear();
        Span<Vector3> radii = stackalloc Vector3[2 * strokeLinks.Count];
        Span<Vector3> errors = stackalloc Vector3[radii.Length];
        Span<float> weights = stackalloc float[radii.Length];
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
            var lever = .35f * length;
            var n = 0;
            foreach(var grip in strokeLinks) {
                if(grip.Holder != actor || grip.Shaft != actor || grip.Chain != link.Chain) continue;
                if(!Read(pose, BoneIndex(body, pose, Climaxes.Limb(grip.Side).End), out var wrist, out var handTurn) ||
                   !ShaftCurve.At(joints, grip.T, out var point, out var direction)) continue;
                var (carried, carriedDir) = grip.Carried(root + Vector3.Transform(wrist * scale, turn), turn * handTurn);
                radii[n] = Vector3.Transform(point - root, back) / scale - start;
                errors[n] = Vector3.Transform(carried - point, back) / scale;
                weights[n++] = grip.Weight;
                // Near the base a rotation of the palm can matter more than
                // its translation. Use the change relative to the moving hips.
                radii[n] = Vector3.Transform(direction, back) * lever;
                errors[n] = Vector3.Transform(carriedDir - direction, back) * lever;
                weights[n++] = grip.Weight;
            }
            var room = MathF.Acos(Math.Clamp(along.Y, -1, 1));
            var angle = PinSolver.FitAxis(axis, radii[..n], errors[..n], weights[..n],
                damping: .24f * length, gain: .8f, most: MathF.Min(16f * MathF.PI / 180f, room));
            if(!(angle > .0001f)) continue;
            using var lent = Spare.Set(out HashSet<int> touched);
            RotateSubtree(body, pose, first, pivot, Quaternion.CreateFromAxisAngle(axis, angle), touched);
        }
    }

    /// <summary>After the lean and pulse, reach the grip captured this frame. Keep the elbow's plane
    /// and carry the fingers with the wrist. The paused pose remembers the result.</summary>
    internal unsafe void FollowStrokeGrips(Climaxes climaxes) {
        var climaxMoved = climaxes.Touched();
        if(climaxMoved.Count == 0) return;
        strokeAdjusted.Clear();
        climaxes.AddTouchedTo(strokeAdjusted);
        Span<ReachMove> moves = stackalloc ReachMove[3];
        foreach(var link in strokeLinks) {
            var actor = link.Holder;
            if(!climaxMoved.Contains(actor) && (link.ByGrasp || !climaxMoved.Contains(link.Shaft))) continue;
            if(!ObjectAlive(actor) || !ObjectAlive(link.Shaft) || LalaGuard(actor) || LalaGuard(link.Shaft)) continue;
            var pose = Pose(actor, out _);
            if(pose == null || pose->ModelInSync == 0) continue;
            var body = HandBody(actor);
            var limb = Climaxes.Limb(link.Side);
            var upper = BoneIndex(body, pose, limb.Upper);
            // The grasp driver owns the whole arm, even on the way back to a placed grip.
            if(!link.ByGrasp) {
                var fore = BoneIndex(body, pose, limb.Lower);
                var hand = BoneIndex(body, pose, limb.End);
                if(!Root(actor, out var root, out var turn, out var scale) ||
                   !Read(pose, upper, out var shoulder, out var upperTurn) ||
                   !Read(pose, fore, out var elbow, out var foreTurn) ||
                   !Read(pose, hand, out var wrist, out var current) ||
                   !StrokeShaftNow(link.Shaft, link.Chain, link.T, out var point, out var dir, out _)) continue;
                var (wanted, rotation) = link.WristTarget(point, dir);
                var back = Quaternion.Inverse(turn);
                var target = Vector3.Transform(wanted - root, back) / scale;
                var targetTurn = Quaternion.Normalize(back * rotation);
                var off = Vector3.DistanceSquared(wrist, target);
                if(!float.IsFinite(off) || off > .45f * .45f || !float.IsFinite(targetTurn.W)) continue;
                if(off < 1e-8f && MathF.Abs(Quaternion.Dot(current, targetTurn)) > .999999f) continue;
                var arm = new ArmTurns(Quaternion.Identity, shoulder, upperTurn, elbow, foreTurn, wrist, current);
                // The grip offset is already in the wrist target. Blend that point in model space.
                var goal = new PalmGoal(Vector3.Lerp(wrist, target, link.Weight), Quaternion.Slerp(current, targetTurn, link.Weight),
                    default, new Vector3(link.Side == 0 ? 1f : -1f, -.4f, -.35f), 0);
                if(!ArmPlacer.ReachPalm(arm, goal, keepPlane: true, near: 0, far: float.PositiveInfinity, faceMost: MathF.PI, moves, out _)) continue;
                using var lent = Spare.Set(out HashSet<int> touched);
                ReadOnlySpan<int> bones = [upper, fore, hand];
                foreach(ref readonly var move in moves) {
                    var bone = bones[move.Bone];
                    if(Read(pose, bone, out var pivot, out _)) RotateSubtree(body, pose, bone, pivot, move.Rotation, touched);
                }
                // Customize+ compares the drawn wrist with the solver's requested
                // transform on the next frame. Carry that reference along too.
                if(link.Hold.Arm.HasWantedHand && Read(pose, hand, out var final, out var finalTurn)) {
                    var start = Vector3.Transform(link.Wrist - root, back) / scale;
                    var delta = Quaternion.Normalize(finalTurn * Quaternion.Inverse(back * link.Turn));
                    link.Hold.Arm.WantedHand *= Matrix4x4.CreateTranslation(-start) * Matrix4x4.CreateFromQuaternion(delta) *
                        Matrix4x4.CreateTranslation(final);
                }
            }
            // A paused animation can hand back this same arm next frame.
            // Preserve its original base and recognise the corrected result.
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
