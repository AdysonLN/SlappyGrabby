using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>One pose and the bones lent to APE for it. A trial has its own copy of the pose and its own scratch.</summary>
internal readonly unsafe struct StanceReach {
    private readonly Body body;
    private readonly PoseView pose;
    private readonly ReachRig rig;
    private readonly MotionTransform[] model;
    private readonly int count;
    private readonly (bool Left, int[] Bones)? leave;

    private StanceReach(Body body, PoseView pose, ReachRig rig, MotionTransform[] model, (bool Left, int[] Bones)? leave, bool trial) {
        count = pose.Skeleton->Bones.Length;
        (this.body, this.rig, this.model, this.leave) = (body, rig, model, leave);
        this.pose = trial ? default : pose;
    }

    internal static MotionTransform Transform(in hkQsTransformf bone) => new(ToVector(bone.Translation), TurnOf(bone), ToVector(bone.Scale));

    /// <summary>A bone put there and turned so. Its size stays its own.</summary>
    internal static unsafe void Place(hkQsTransformf* bone, in MotionTransform to) {
        (bone->Translation.X, bone->Translation.Y, bone->Translation.Z) = (to.Position.X, to.Position.Y, to.Position.Z);
        (bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W) = (to.Rotation.X, to.Rotation.Y, to.Rotation.Z, to.Rotation.W);
    }

    // Both the solve and the moves start here. Take last frame's stance off a paused pose,
    // keeping what the hands and other poses have already done this frame.
    internal static hkQsTransformf StartBone(Body body, int index, hkQsTransformf* bone, bool fromStart = false) {
        var start = StartOf(body, index, *bone);
        if(fromStart || !Same(start, *bone) && body.Last.TryGetValue(index, out var last) && last.Valid && last.Frame != renderFrame)
            *bone = start;
        return start;
    }

    internal static StanceReach Read(Body body, PoseView pose, ref MotionTransform[] scratch) => ReadPose(body, pose, ref scratch, false);

    // A search can take several frames. Keep only the numbers, never the game's pose.
    internal static StanceReach Trial(Body body, PoseView pose, ref MotionTransform[] scratch) => ReadPose(body, pose, ref scratch, true);

    /// <summary>The body as it is now, for APE to turn its back: nothing's asked of the legs. <paramref name="root"/>: where it stands, for what's asked in the world.</summary>
    internal static ReachFrame Back(Body body, PoseView pose, ref MotionTransform[] scratch, MotionTransform? root = null) {
        if(pose.None || pose.Skeleton == null) return default;
        BoneNames(body, pose);
        var count = pose.Skeleton->Bones.Length;
        if(body.Rig is not { } rig || count is <= 0 or > 4096 || count > pose.ModelPose.Length) return default;
        if(scratch.Length < count) scratch = new MotionTransform[count];
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return default;
            scratch[i] = Transform(*bone);
        }
        return new(rig.StanceRig, scratch.AsSpan(0, count), root ?? MotionTransform.Identity);
    }

    private static StanceReach ReadPose(Body body, PoseView pose, ref MotionTransform[] scratch, bool trial) {
        if(pose.None || pose.Skeleton == null) return default;
        var skeleton = pose.Skeleton;
        var count = skeleton->Bones.Length;
        if(count is <= 0 or > 4096 || count > pose.ModelPose.Length || count > pose.LocalPose.Length ||
           count > skeleton->ParentIndices.Length || count > skeleton->ReferencePose.Length) return default;
        var names = BoneNames(body, pose);
        var rig = body.Rig!.StanceRig;
        if(rig.MissingBone != null) return default;
        if(scratch.Length < count) scratch = new MotionTransform[count];
        for(var i = 0; i < count; i++) {
            if(trial) {
                var current = pose.ModelPose[i];
                // As in StartBone, leave this frame's other work in place.
                scratch[i] = Transform(body.Last.TryGetValue(i, out var last) && last.Valid && last.Frame != renderFrame
                    ? StartOf(body, i, current) : current);
            } else if(pose.Copied || pose.ModelInSync != 0) scratch[i] = Transform(pose.ModelPose[i]);
            else {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) return default;
                scratch[i] = Transform(*bone);
            }
        }

        // APE needs both lengths. With one foot unreadable, borrow what's missing only for the solve:
        // that leg follows the hips as it is, while the other still bends.
        var left = Foot(pose, scratch, names["j_asi_d_l"], names.GetValueOrDefault("j_asi_e_l", -1));
        var right = Foot(pose, scratch, names["j_asi_d_r"], names.GetValueOrDefault("j_asi_e_r", -1));
        if(!left && !right) return default;
        if(left && right) return new(body, pose, rig, scratch, null, trial);
        var thigh = names[left ? "j_asi_a_r" : "j_asi_a_l"];
        return new(body, pose, rig, scratch, (!left, Subtree(body, pose, thigh)), trial);
    }

    private static bool Foot(PoseView pose, MotionTransform[] model, int ankle, int toe) {
        bool Known(int i) {
            var bone = model[i];
            var at = float.IsFinite(bone.Position.LengthSquared());
            if(at && bone.Rotation.LengthSquared() is > 0 and < float.PositiveInfinity) return true;
            var parent = pose.Skeleton->ParentIndices[i];
            if(parent < 0) return false;
            var up = model[parent];
            var rest = Transform(pose.Skeleton->ReferencePose[i]);
            model[i] = bone with {
                Position = at ? bone.Position : up.Position + Vector3.Transform(up.Scale * rest.Position, up.Rotation),
                Rotation = Quaternion.Normalize(up.Rotation * rest.Rotation)
            };
            return false;
        }
        return Known(ankle) & (toe < 0 || Known(toe));
    }

    internal ReachFrame Frame(MotionTransform root, float unit, FootTarget? left = null, FootTarget? right = null) =>
        rig == null ? default : new(rig, model.AsSpan(0, count), root, unit) {
            Left = leave?.Left == true ? null : left, Right = leave?.Left == false ? null : right
        };

    /// <summary>Try the pelvis turn with the feet still pinned. Only turn the live pose if the legs fit.</summary>
    internal void Tip(int hara, Quaternion turn) {
        if(turn == Quaternion.Identity) return;
        var pivot = model[hara].Position;
        foreach(var index in Subtree(body, pose, hara)) {
            if(index >= pose.Skeleton->Bones.Length) continue;
            ref var bone = ref model[index];
            bone = bone with {
                Position = pivot + Vector3.Transform(bone.Position - pivot, turn),
                Rotation = Quaternion.Normalize(turn * bone.Rotation)
            };
        }
    }

    /// <summary>The back bent from here to bring each hand's shoulder near enough to its own spot (both in the actor's axes).</summary>
    /// <param name="facing">Which way the body's turned by now: it bows to its own front.</param>
    /// <param name="share">How much of the bend is shown.</param>
    internal void Bend(ReadOnlySpan<ReachGoal> goals, float unit, Quaternion facing, float share, ReadOnlySpan<BackJoint> joints, HashSet<int> touched) {
        if(rig == null) return;
        var back = Quaternion.Conjugate(facing);
        foreach(ref var bone in model.AsSpan(0, count)) bone = bone with { Position = Vector3.Transform(bone.Position, back), Rotation = Quaternion.Normalize(back * bone.Rotation) };
        Span<ReachMove> moves = stackalloc ReachMove[BodyReach.BackMoves];
        Span<ReachMiss> misses = stackalloc ReachMiss[2];
        var bent = moves[..BodyReach.BendBack(Frame(new(Vector3.Zero, facing, Vector3.One), unit), goals, moves, misses, joints)];
        foreach(ref var move in bent) move = move with { Rotation = Quaternion.Normalize(facing * Quaternion.Slerp(Quaternion.Identity, move.Rotation, share) * back) };
        Put(bent, touched);
    }

    /// <summary>Parent first. Each joint turns where the moves before it have left it.</summary>
    internal void Put(ReadOnlySpan<ReachMove> moves, HashSet<int> touched) {
        foreach(ref readonly var move in moves) {
            if(leave is { } leg && leg.Bones.AsSpan().Contains(move.Bone)) continue;
            PutMove(body, pose, move, touched);
        }
    }
}

/// <summary>What somebody stands on, taken before their body's moved late in the frame: their feet, and down on their knees those too. Put
/// back on it after.</summary>
internal readonly unsafe struct Footing {
    private readonly Stood stood;
    private readonly float knelt;

    internal Footing(Body body, hkaPose* pose, KissStance? legs) {
        using var lent = Room(pose, out var model);
        stood = Stood.Of(StanceReach.Read(body, pose, ref model).Frame(MotionTransform.Identity, 1));
        if(legs != null) knelt = legs.KneelShown * SmoothStep(Math.Clamp(legs.W, 0f, 1f));
    }

    /// <param name="hips">What gives way where the legs can't reach.</param>
    internal void PutBack(Body body, hkaPose* pose, int hips, HashSet<int> touched) {
        if(hips < 0) return;
        using var lent = Room(pose, out var model);
        var reach = StanceReach.Read(body, pose, ref model);
        var frame = reach.Frame(MotionTransform.Identity, 1);
        if(!frame.Valid) return;
        Span<ReachMove> moves = stackalloc ReachMove[BodyReach.LegMoves];
        var result = BodyReach.KeepStance(frame, model[BoneIndex(body, pose, "n_hara")].Position, stood, knelt, moves);
        if(!result.Found) return;
        moves[0] = moves[0] with { Bone = hips };
        reach.Put(moves[..result.MoveCount], touched);
    }

    private static Spare.LentArray<MotionTransform> Room(hkaPose* pose, out MotionTransform[] model) => Spare.Array(pose->Skeleton == null ? 0 : pose->Skeleton->Bones.Length, out model);
}

internal sealed unsafe partial class Rig {
    private ReachRig? stanceRig;

    /// <summary>In the game's bone order, with the local scales the game rested them at.</summary>
    internal ReachRig StanceRig {
        get {
            if(stanceRig != null) return stanceRig;
            var bones = ImmutableArray.CreateBuilder<RigBone>(At->Bones.Length);
            for(var i = 0; i < At->Bones.Length; i++) {
                // (of two with the same name, Slappy takes the first)
                var name = At->Bones[i].Name.String is { } own && Names.GetValueOrDefault(own, -1) == i ? own : $"#{i}";
                bones.Add(new(name, At->ParentIndices[i], StanceReach.Transform(At->ReferencePose[i])));
            }
            return stanceRig = ReachRig.Prepare(new PoseRig("live", bones.MoveToImmutable()));
        }
    }
}
