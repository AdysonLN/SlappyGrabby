using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Arms and legs posed by APE (Ape/Posing): the arm for a hand that's put somewhere - a sign, a toy, a prop, the phone, a hold
// of anything that isn't skin (Hands.cs) - and a limb bent to a spot. What's worked out is all APE's; here the live pose's
// bones are only read and turned. (A hand on the skin: ArmHold.cs, APE's too - one it doesn't take is placed by this.)
internal sealed partial class Arms {
    /// <summary>A hold goes on from the arm last shown. Only that one advances the elbow and wrist.</summary>
    internal struct PutPalm {
        public PutPalm() { }
        private ArmPlaceHistory history;
        private ArmBones? shown;
        private int frame = -100;
        private Quaternion collar = Quaternion.Identity, nextCollar = Quaternion.Identity;

        /// <summary>A fresh placement, eased from the collar alone. The elbow and wrist find their own way.</summary>
        public void EaseCollarFrom(in PutPalm before) => collar = before.collar;

        /// <summary>Turn the collar first so the elbow starts where the reach has taken it.</summary>
        public unsafe void FollowCollar(Body body, PoseView pose, int side, Vector3 goal, Vector3 up, float share, float blend, HashSet<int> touched) {
            nextCollar = collar;
            if(!(share > 0) || ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var turn)) return;
            var root = ArmRoot(body, pose, side);
            if(!Read(pose, root, out var pivot, out _)) return;
            // A low reach mostly belongs to the arm. Above chest height the shoulder rises with it.
            var rule = new CollarRule(up, share, DropShare: .2f, TurnMost: 10, RiseFrom: 60, RiseMost: 40);
            nextCollar = ArmPlacer.Follow(HangOf(now, turn), pivot, goal, rule, collar, blend);
            RotateSubtree(body, pose, root, pivot, nextCollar, touched);
        }

        public unsafe PalmPlacement Place(Body body, PoseView pose, ArmBones arm, in ArmHang hang, in PalmGoal goal, bool fresh, HashSet<int> touched) {
            // (another side, or another skeleton at the same address: its own arm)
            var before = fresh || shown != arm || renderFrame - frame is < 0 or > 5 ? default : history;
            var placed = ArmPlacer.Trial(arm, hang, goal, before, frame == renderFrame ? 0 : lastDt, out var next);
            if(!WriteArm(body, pose, arm, placed.Pose, touched)) return default;
            (history, shown, frame, collar) = (next, arm, renderFrame, nextCollar);
            return placed;
        }
    }

    /// <summary>A sign, toy, phone or prop gives the wrist itself. Keep its swing and roll as long as it's up.</summary>
    internal sealed class PutArm {
        private readonly ArmPlaceState state = new();
        private ArmBones? shown;
        private int frame = -100;

        /// <summary>What it had is forgotten: the elbow goes straight where it's asked, not at its own pace.</summary>
        public void Reset() => state.Reset();

        public PlacedArm Solve(ArmBones arm, in ArmHang hang, in ArmAsked asked) {
            if(renderFrame - frame is < 0 or > 5 || shown != arm) state.Reset();
            var seconds = frame == renderFrame ? 0 : lastDt;
            (frame, shown) = (renderFrame, arm);
            return ArmPlacer.Solve(arm, hang, asked, state, seconds);
        }
    }

    internal static PutArm PutArmOf(Dictionary<nint, PutArm> kept, nint actor) {
        if(!kept.TryGetValue(actor, out var arm)) kept[actor] = arm = new PutArm();
        return arm;
    }

    /// <summary>(UI) Always from a live pose: the skeleton asked for in the bone update may be gone already.</summary>
    internal static unsafe void PrepareArmRig(nint actor) {
        var pose = Pose(actor, out _);
        if(pose != null) Skeletons.Of(pose).PrepareArms();
    }

    /// <summary>The arm by the pose's own bone numbers. A new skeleton waits for the UI, even mid-redraw.</summary>
    internal static unsafe ArmBones? ArmBonesOf(Body body, PoseView pose, int side) {
        var rig = body.Rig is { } had && had.IsNow(pose.Skeleton) ? had : FindRig(pose.Skeleton, make: false);
        if(rig?.PlacedArms is not { } pair) {
            body.AskForArms();
            return null;
        }
        if(body.Rig != rig) BoneNames(body, pose);
        return pair[side];
    }

    internal const float ArmBoneMost = 2f;   // (longer than this, an arm bone was read wrong)

    /// <summary>The arm as the pose has it (model space), and its collarbone's turn.</summary>
    internal static unsafe bool ReadArm(PoseView pose, ArmBones arm, out ArmTurns turns, out Quaternion collar) {
        turns = default;
        collar = Quaternion.Identity;
        if(!Read(pose, arm.Chest, out _, out var chest) || !Read(pose, arm.Collar, out _, out collar) || !Read(pose, arm.Upper, out var shoulder, out var upper) ||
           !Read(pose, arm.Fore, out var elbow, out var fore) || !Read(pose, arm.Hand, out var wrist, out var hand)) return false;
        turns = new ArmTurns(chest, shoulder, upper, elbow, fore, wrist, hand);
        return float.IsFinite((shoulder + elbow + wrist).LengthSquared()) && Vector3.Distance(shoulder, elbow) is > 1e-3f and < ArmBoneMost && Vector3.Distance(elbow, wrist) is > 1e-3f and < ArmBoneMost;
    }

    /// <summary>A bone turned to <paramref name="to"/> (model space) where it is, with all that hangs on it.</summary>
    internal static unsafe void TurnTo(Body body, PoseView pose, int bone, Quaternion to, HashSet<int> touched) {
        if(float.IsFinite(to.LengthSquared()) && Read(pose, bone, out var at, out var now)) RotateSubtree(body, pose, bone, at, Quaternion.Normalize(to * Quaternion.Inverse(now)), touched);
    }

    /// <summary>The palm's facing (model space), from the knuckles: out of the palm, the way the fingers curl.</summary>
    internal static unsafe bool PalmOf(Body body, PoseView pose, int side, out Vector3 normal, out Vector3 fingers, out Vector3 palmCentre) {
        normal = fingers = palmCentre = default;
        if(!Read(pose, BoneIndex(body, pose, side == 0 ? PinChains.HandL : PinChains.HandR), out var wrist, out _) ||
            !Read(pose, BoneIndex(body, pose, side == 0 ? "j_naka_a_l" : "j_naka_a_r"), out var middle, out _) ||
            !Read(pose, BoneIndex(body, pose, side == 0 ? "j_hito_a_l" : "j_hito_a_r"), out var index, out _) ||
            !Read(pose, BoneIndex(body, pose, side == 0 ? "j_ko_a_l" : "j_ko_a_r"), out var little, out _)) return false;
        fingers = middle - wrist;
        var n = Vector3.Cross(fingers, index - little);
        if(n.LengthSquared() < 1e-10f) return false;
        normal = Vector3.Normalize(n) * (side == 0 ? 1 : -1);
        palmCentre = Vector3.Lerp(wrist, middle, 0.6f);
        return true;
    }

    /// <summary>...the hand turned so (model space).</summary>
    internal static unsafe (float Swing, Vector2 Room) PlaceArm(Body body, PoseView pose, int side, Vector3 wrist, Quaternion hand, Vector3 elbowWay, float swing, PutArm keep, HashSet<int> touched) {
        if(ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var collar)) return default;
        var placed = keep.Solve(arm, HangOf(now, collar), new ArmAsked(wrist, hand, elbowWay, swing / (MathF.PI / 180)));
        return WriteArm(body, pose, arm, placed, touched) ? SwingOf(placed) : default;
    }

    internal static (float Swing, Vector2 Room) SwingOf(in PlacedArm placed) {
        const float rad = MathF.PI / 180;
        return (placed.Swing * rad, new Vector2(placed.Room.In, placed.Room.Out) * rad);
    }

    internal static unsafe ArmJoints ArmJointsOf(PoseView pose, int upper, int fore, int hand, Quaternion heading, (float Swing, Vector2 Room)? swung = null) {
        if(!Read(pose, upper, out var a, out _) || !Read(pose, fore, out var b, out _) || !Read(pose, hand, out var c, out _)) return default;
        var dir = SafeNormal(c - a, Vector3.UnitZ);
        var off = b - a;
        return new ArmJoints(a, b, c, Vector3.Transform(SafeNormal(off - dir * Vector3.Dot(off, dir), -Vector3.UnitY), Quaternion.Inverse(heading)), renderFrame, swung?.Swing ?? 0, swung?.Room);
    }

    /// <summary>The arm bent from where it is to a spot, its elbow toward <paramref name="elbowWay"/>: the hand stays on the forearm as it is,
    /// and so does every twist the arm has of its own.</summary>
    internal static unsafe void BendArm(Body body, hkaPose* pose, int side, Vector3 wrist, Vector3 elbowWay, HashSet<int> touched) {
        if(ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var collar)) return;
        var hang = HangOf(now, collar);
        var hand = Quaternion.Normalize(Quaternion.Inverse(now.Fore) * now.Hand);
        var line = SafeNormal(now.Wrist - now.Shoulder, -Vector3.UnitY);
        var off = now.Elbow - now.Shoulder;
        off -= line * Vector3.Dot(off, line);
        var was = ArmPlacer.Bend(arm, hang, now.Wrist, off.LengthSquared() > 1e-6f ? off : elbowWay, hand);
        var to = ArmPlacer.Bend(arm, hang, wrist, elbowWay, hand);
        if(!was.Found || !to.Found || !ArmSound(was) || !ArmSound(to)) return;
        var helped = Read(pose, arm.ElbowHelper, out _, out var helper);
        TurnTo(body, pose, arm.Upper, to.Arm.Upper * Quaternion.Inverse(was.Arm.Upper) * now.Upper, touched);
        TurnTo(body, pose, arm.Fore, to.Arm.Fore * Quaternion.Inverse(was.Arm.Fore) * now.Fore, touched);
        if(helped) TurnTo(body, pose, arm.ElbowHelper, to.ElbowHelper * Quaternion.Inverse(was.ElbowHelper) * helper, touched);
    }

    internal static ArmHang HangOf(in ArmTurns now, Quaternion collar) =>
        new(now.Chest, collar, now.Shoulder, Vector3.Distance(now.Shoulder, now.Elbow), Vector3.Distance(now.Elbow, now.Wrist));

    /// <summary>Every turn of a worked out arm is a number: with one that isn't, none of it gets to the bones.</summary>
    private static bool ArmSound(in PlacedArm placed) => float.IsFinite(placed.Arm.Upper.LengthSquared() + placed.Arm.Fore.LengthSquared() + placed.Arm.Hand.LengthSquared() +
        placed.ShoulderHelper.LengthSquared() + placed.ElbowHelper.LengthSquared() + placed.WristHelper.LengthSquared());

    private static unsafe bool WriteArm(Body body, PoseView pose, ArmBones arm, in PlacedArm placed, HashSet<int> touched) {
        if(!placed.Found || !ArmSound(placed)) return false;   // (a number gone wrong: the arm as it is)
        TurnTo(body, pose, arm.Upper, placed.Arm.Upper, touched);
        TurnTo(body, pose, arm.Fore, placed.Arm.Fore, touched);
        TurnTo(body, pose, arm.ShoulderHelper, placed.ShoulderHelper, touched);
        TurnTo(body, pose, arm.ElbowHelper, placed.ElbowHelper, touched);
        TurnTo(body, pose, arm.WristHelper, placed.WristHelper, touched);
        TurnTo(body, pose, arm.Hand, placed.Arm.Hand, touched);
        return true;
    }

    /// <summary>An arm, its collarbone too, back as the game animated it (<paramref name="blendFrom"/>).</summary>
    internal static unsafe void ArmAsAnimated(Body body, PoseView pose, int side, Dictionary<int, hkQsTransformf> blendFrom) {
        foreach(var index in Subtree(body, pose, ArmRoot(body, pose, side)))
            if(blendFrom.TryGetValue(index, out var from) && BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) *bone = from;
    }

    /// <summary>A limb of two bones reaching: turned so its end gets to <paramref name="goal"/> (as near as it goes), its middle joint
    /// bending toward <paramref name="pole"/> (model space).</summary>
    internal static unsafe void ReachArm(Body body, hkaPose* pose, int upper, int fore, int hand, Vector3 goal, Vector3 pole, HashSet<int> touched) {
        if(!Read(pose, upper, out var root, out _) || !Read(pose, fore, out var middle, out _) || !Read(pose, hand, out var end, out _) ||
           !TwoBone.Toward(root, middle, end, goal, pole, out var first, out var at, out var second)) return;
        RotateSubtree(body, pose, upper, root, first, touched);
        RotateSubtree(body, pose, fore, at, second, touched);
    }

    /// <summary>...bent in the plane it already bends in, its reach held between <paramref name="near"/> and <paramref name="far"/>.</summary>
    internal static unsafe bool ReachInPlane(Body body, hkaPose* pose, int upper, int fore, Vector3 root, Vector3 middle, Vector3 end, Vector3 goal, HashSet<int> touched,
        Vector3 hint = default, float near = 0, float far = float.PositiveInfinity) {
        if(!TwoBone.InPlane(root, middle, end, goal, out var bend, out var swing, hint, near, far)) return false;
        RotateSubtree(body, pose, fore, middle, bend, touched);
        RotateSubtree(body, pose, upper, root, swing, touched);
        return true;
    }
}

internal sealed partial class Body {
    private bool armsAsked;
    internal void AskForArms() => armsAsked = true;
    internal void PrepareArmsAsked() {
        if(!armsAsked) return;
        armsAsked = false;
        PrepareArmRig(Actor);
    }
}

internal sealed unsafe partial class Rig {
    internal sealed class ArmPair(PoseRig pose) {
        internal PoseRig Pose { get; } = pose;
        private readonly ArmBones? left = ArmBones.For(pose, PinChains.HandL), right = ArmBones.For(pose, PinChains.HandR);
        internal ArmBones? this[int side] => side == 0 ? left : right;
    }

    internal ArmPair? PlacedArms { get; private set; }

    internal void PrepareArms() {
        if(PlacedArms != null) return;
        var names = Names;
        var count = Math.Min(At->Bones.Length, Math.Min(At->ParentIndices.Length, At->ReferencePose.Length));
        var bones = ImmutableArray.CreateBuilder<RigBone>(count);
        for(var i = 0; i < count; i++) {
            var rest = At->ReferencePose[i];
            // (of two with one name the first is the one, as everywhere here)
            var name = At->Bones[i].Name.String is { } own && names.TryGetValue(own, out var first) && first == i ? own : $"#{i}";
            bones.Add(new RigBone(name, At->ParentIndices[i], new MotionTransform(ToVector(rest.Translation),
                Quaternion.Normalize(new Quaternion(rest.Rotation.X, rest.Rotation.Y, rest.Rotation.Z, rest.Rotation.W)), Vector3.One)));
        }
        PlacedArms = new ArmPair(new PoseRig("live", bones.MoveToImmutable()));
    }
}
