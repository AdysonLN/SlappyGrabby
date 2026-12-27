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
        private (nint Who, Rig.ArmPair Pair, ObstacleBody Body)? mine, theirs;
        private int frame = -100;
        private Quaternion collar = Quaternion.Identity, nextCollar = Quaternion.Identity;

        /// <summary>A fresh placement, eased from the collar alone. The elbow and wrist find their own way.</summary>
        public void EaseCollarFrom(in PutPalm before) => collar = before.collar;

        /// <summary>A measurement coming in late is for the next hold. A redraw needs new bone numbers straight away.</summary>
        internal ObstacleBody Thickness(nint who, Rig.ArmPair pair, bool own) {
            ref var kept = ref (own ? ref mine : ref theirs);
            if(kept is { } had && had.Who == who && had.Pair == pair) return had.Body;
            var ready = handBodies.TryGetValue(who, out var body) ? body.ObstaclesFor(pair) : pair.Bare;
            kept = (who, pair, ready);
            return ready;
        }

        // A low reach mostly belongs to the arm. Above chest height the shoulder rises with it.
        internal static CollarRule FollowRule(Vector3 up, float share) =>
            new(up, share, DropShare: .2f, TurnMost: 10, RiseFrom: 60, RiseMost: 40);

        /// <summary>Turn the collar first so the elbow starts where the reach has taken it.</summary>
        public unsafe void FollowCollar(Body body, PoseView pose, int side, Vector3 goal, Vector3 up, float share, float blend, HashSet<int> touched) {
            nextCollar = collar;
            if(!(share > 0) || ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var turn)) return;
            var root = ArmRoot(body, pose, side);
            if(!Read(pose, root, out var pivot, out _)) return;
            nextCollar = ArmPlacer.Follow(HangOf(now, turn), pivot, goal, FollowRule(up, share), collar, blend);
            RotateSubtree(body, pose, root, pivot, nextCollar, touched);
        }

        public unsafe PalmPlacement Place(Body body, PoseView pose, ArmBones arm, in ArmHang hang, in PalmGoal goal, ArmObstacles obstacles, bool fresh, HashSet<int> touched) {
            // (another side, or another skeleton at the same address: its own arm)
            var before = fresh || shown != arm || renderFrame - frame is < 0 or > 5 ? default : history;
            if(!Read(pose, arm.Collar, out var pivot, out _)) return default;
            var placed = obstacles.Place(arm, hang, goal, before, frame == renderFrame ? 0 : lastDt, pivot, out var next);
            if(!placed.Pose.Found) return default;
            // Even when the obstacle has gone the shoulder can still be on its way back.
            RotateSubtree(body, pose, arm.Collar, pivot, placed.CollarDelta, touched);
            if(!WriteArm(body, pose, arm, placed.Pose, touched)) return default;
            (history, shown, frame, collar) = (next, arm, renderFrame, nextCollar);
            return placed;
        }
    }

    /// <summary>The two bodies just before one arm is placed. Space for them belongs to one HandPoser.</summary>
    internal sealed class ArmObstacles {
        private const int Owner = 1, Other = 2;
        private Matrix4x4[] model = [];
        private BodyLink[] links = [], unshifted = [];
        private int count, otherCount, held, collar = -1, placements;
        private bool pending;
        private Quaternion drawnHand;

        internal void Prepare(int bones, int capacity) {
            if(model.Length < bones) model = new Matrix4x4[bones];
            if(links.Length < 2 * capacity) {
                links = new BodyLink[2 * capacity];
                unshifted = new BodyLink[links.Length];
            }
        }

        internal void PrepareGrip(HandHold hold) {
            if(hold.Grip.Search == null || hold.Grip.Search.Capacity < links.Length)
                hold.Grip.Search = new GripSearch(links.Length);
        }

        internal readonly record struct GripAim(ArmBones Arm, ArmHang Hang, PalmGoal Goal, Vector3 Pivot,
            Vector3 Shaft, Vector3 Axis, float Toward, int From, int Thumb);

        /// <summary>One grip's last full search. Compare with that frame so a slow drift still adds up.</summary>
        internal sealed class GripSearch(int capacity) {
            private readonly BodyLink[] saved = new BodyLink[capacity];
            internal int Capacity => saved.Length;
            private int count = -1, held, collar;
            private bool pending;
            private Quaternion hand;
            private GripAim last;
            private const float Shift = .005f, Degrees = 2, Turn = Degrees * MathF.PI / 180;

            internal void Forget() => count = -1;
            internal bool ChangedFrom(int from) => count >= 0 && last.From != from;
            internal static bool SameTurn(float a, float b) => MathF.Abs(a - b) < Turn;

            internal bool Keep(ArmObstacles now, in GripAim aim) {
                if(count == now.count && AimStill(aim) && BodiesStill(now)) return true;
                last = aim;
                (pending, held, collar, hand) = (now.pending, now.held, now.collar, now.drawnHand);
                count = now.count <= saved.Length ? now.count : -1;
                if(count >= 0) now.links.AsSpan(0, count).CopyTo(saved);
                return false;
            }

            private bool AimStill(in GripAim aim) =>
                last.Arm == aim.Arm && last.From == aim.From && last.Thumb == aim.Thumb &&
                Near(last.Shaft, aim.Shaft) && Alike(last.Axis, aim.Axis) && SameTurn(last.Toward, aim.Toward) &&
                Near(last.Pivot, aim.Pivot) && Near(last.Hang.Shoulder, aim.Hang.Shoulder) &&
                Close(last.Hang.Chest, aim.Hang.Chest) && Close(last.Hang.Collar, aim.Hang.Collar) &&
                Near(last.Goal.Point, aim.Goal.Point) && Near(last.Goal.InHand, aim.Goal.InHand) &&
                Close(last.Goal.Hand, aim.Goal.Hand) && Alike(last.Goal.Elbow, aim.Goal.Elbow) &&
                MathF.Abs(last.Goal.Swing - aim.Goal.Swing) < Degrees;

            private bool BodiesStill(ArmObstacles now) {
                if(pending != now.pending || held != now.held || collar != now.collar || !Close(hand, now.drawnHand)) return false;
                for(var i = 0; i < count; i++) {
                    if(saved[i].Part != now.links[i].Part) return false;
                    var (a, b) = (saved[i].Shape, now.links[i].Shape);
                    if(!Near(a.A, b.A) || !Near(a.B, b.B) ||
                        MathF.Abs(a.RadiusA - b.RadiusA) >= Shift || MathF.Abs(a.RadiusB - b.RadiusB) >= Shift) return false;
                }
                return true;
            }

            private static bool Near(Vector3 a, Vector3 b) => Vector3.DistanceSquared(a, b) < Shift * Shift;
            private static bool Alike(Vector3 a, Vector3 b) => Vector3.Dot(a, b) > MathF.Cos(Turn);
            private static bool Close(Quaternion a, Quaternion b) => MathF.Abs(Quaternion.Dot(a, b)) > MathF.Cos(Turn / 2);
        }

        /// <summary>Before even the collar turns: what the animation already had inside a body costs nothing.</summary>
        internal unsafe void Gather(HandSolve solve, bool follow) {
            var (set, hold) = (solve.Set, solve.Hold);
            count = otherCount = placements = 0;
            held = hold.Actor == set.Actor ? Owner : Other;
            pending = solve.Nth == 0 && set.Hands[1 - solve.Side] is { Leash: false };
            drawnHand = Quaternion.Identity;
            collar = -1;
            // The two hands meet with their elbows already chosen for the pose.
            if(solve.Def.Kind == ZoneKind.Hand) return;
            if(follow) collar = ArmRoot(set.Body, set.Pose, solve.Side);
            Add(Owner, set.Actor, set.Pose, Matrix4x4.Identity, solve);
            if(count == 0 || held == Owner || hold.Actor == 0) return;
            var pose = Pose(hold.Actor, out _);
            if(pose == null || !Root(hold.Actor, out var at, out var turn, out var scale)) return;
            if(pose->ModelInSync == 0 && (set.Pose.Copied || pose->GetSyncedPoseModelSpace() == null)) return;
            // Subtract the roots before turning and scaling, even for a ghost standing somewhere else.
            var undo = Quaternion.Inverse(set.RootTurn);
            var toMine = ToMatrix(Vector3.Transform(at - set.RootAt, undo), Quaternion.Normalize(undo * turn), scale) *
                Matrix4x4.CreateScale(Vector3.One / set.RootScale);
            var own = count;
            Add(Other, hold.Actor, pose, toMine, solve);
            if(solve.HandUndo.IsIdentity) return;
            otherCount = count - own;
            links.AsSpan(own, otherCount).CopyTo(unshifted);
        }

        // Only the spot's shift belongs to their body. The turn and size are the hand's alone.
        // Each grip tried starts from the same body, including the one finally shown.
        internal void ShiftOther(Vector3 shift) {
            for(var i = 0; i < otherCount; i++) {
                var link = unshifted[i];
                var shape = link.Shape;
                links[count - otherCount + i] = link with { Shape = shape with { A = shape.A + shift, B = shape.B + shift } };
            }
        }

        private unsafe void Add(int actor, nint who, PoseView pose, in Matrix4x4 toMine, HandSolve solve) {
            if(FindRig(pose.Skeleton, make: false) is not { PlacedArms: { } pair } rig) return;
            var size = pair.Pose.Bones.Length;
            if(size > pose.ModelPose.Length || size > model.Length || pose.ModelPose.Data == null || actor == Owner && (uint)solve.Hand >= size) return;
            var body = solve.Hold.Arm.Put.Thickness(who, pair, actor == Owner);
            if(body.Capacity > links.Length - count) return;
            var bones = model.AsSpan(0, size);
            ObstacleBones(who, rig, pose, bones, actor == Other);
            if(actor == Owner) drawnHand = RigidTurn(bones[solve.Hand]);
            var added = body.Pose(actor, bones, toMine, links.AsSpan(count));
            if(actor == Other && handBodies.TryGetValue(who, out var other))
                added = other.WithoutWaitingArms(links.AsSpan(count, added));
            count += added;
        }

        // Compare both fully turned, with the same bodies and no head start from the arm last shown.
        internal unsafe bool Prefer(PoseView pose, ArmBones arm, in ArmHang hang, in PalmGoal current, in PalmGoal other) {
            if(!Read(pose, arm.Collar, out var pivot, out _)) return false;
            var kept = Place(arm, hang, current, default, 0, pivot, out _);
            var alternative = Place(arm, hang, other, default, 0, pivot, out _);
            return ArmPlacer.Prefer(kept, alternative);
        }

        // The hand and forearm may touch the held body within a palm's length of the spot.
        internal PalmPlacement Place(ArmBones arm, in ArmHang hang, in PalmGoal goal, in ArmPlaceHistory before, float seconds,
            Vector3 pivot, out ArmPlaceHistory next) {
            placements++;
            return ArmPlacer.Place(arm, hang, goal, before, seconds, out next, links.AsSpan(0, count), Owner, drawnHand, pending,
                held: (new Ape.Part(held, 0), goal.Point, .08f), collar: (pivot, collar == arm.Collar ? 10f : 0f));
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
    internal static unsafe Rig.ArmPair? PrepareArmRig(nint actor) {
        var pose = Pose(actor, out _);
        if(pose == null) return null;
        var rig = Skeletons.Of(pose);
        rig.PrepareArms();
        return rig.PlacedArms;
    }

    /// <summary>The arm by the pose's own bone numbers. A new skeleton waits for the UI, even mid-redraw.</summary>
    internal static ArmBones? ArmBonesOf(Body body, PoseView pose, int side) => ArmPairOf(body, pose)?[side];

    private static unsafe Rig.ArmPair? ArmPairOf(Body body, PoseView pose) {
        var rig = body.Rig is { } had && had.IsNow(pose.Skeleton) ? had : FindRig(pose.Skeleton, make: false);
        if(rig?.PlacedArms is not { } pair) {
            body.AskForArms();
            return null;
        }
        if(body.Rig != rig) BoneNames(body, pose);
        return pair;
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
        var palm = PalmRest.From(side == 0 ? MotionSide.Left : MotionSide.Right, wrist, middle, index, little);
        (normal, fingers, palmCentre) = (palm.Normal, palm.Along, palm.Centre);
        return normal != Vector3.Zero;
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

    // At full fold the wrist no longer says which way the elbow can swing. Each use has its own resting axis.
    private static Vector3 ElbowOffset(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 folded) {
        var line = wrist - shoulder;
        return new ArmTurns { Elbow = elbow - shoulder, Wrist = line.LengthSquared() > 1e-10f ? line : folded }.Off;
    }

    internal static unsafe ArmJoints ArmJointsOf(PoseView pose, int upper, int fore, int hand, Quaternion heading, (float Swing, Vector2 Room)? swung = null) {
        if(!Read(pose, upper, out var a, out _) || !Read(pose, fore, out var b, out _) || !Read(pose, hand, out var c, out _)) return default;
        var off = ElbowOffset(a, b, c, Vector3.UnitZ);
        return new ArmJoints(a, b, c, Vector3.Transform(SafeNormal(off, -Vector3.UnitY), Quaternion.Inverse(heading)), renderFrame, swung?.Swing ?? 0, swung?.Room);
    }

    /// <summary>The arm bent from where it is to a spot, its elbow toward <paramref name="elbowWay"/>: the hand stays on the forearm as it is,
    /// and so does every twist the arm has of its own.</summary>
    internal static unsafe void BendArm(Body body, hkaPose* pose, int side, Vector3 wrist, Vector3 elbowWay, HashSet<int> touched) {
        if(ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var collar)) return;
        var hang = HangOf(now, collar);
        var hand = Quaternion.Normalize(Quaternion.Inverse(now.Fore) * now.Hand);
        var off = ElbowOffset(now.Shoulder, now.Elbow, now.Wrist, -Vector3.UnitY);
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

    /// <summary>Follow limits the drop along Y. For a phone that's the chest's Y, even lying down.</summary>
    internal static Quaternion PhoneCollar(Quaternion chest, Vector3 shoulderWay, Vector3 goal, float share, float most, bool looking, bool sticking) {
        var back = Quaternion.Inverse(chest);
        var hang = new ArmHang { Shoulder = Vector3.Transform(shoulderWay, back) };
        var toward = Vector3.Transform(goal, back);
        if(looking) share *= 1 + .15f * Math.Clamp(SafeNormal(toward, hang.Shoulder).Y - hang.Shoulder.Y, 0, 1);
        if(sticking) share *= .25f;   // (the arm hangs down by the body)
        var rule = new CollarRule(Vector3.UnitY, Math.Clamp(share, 0, 1), .25f, Math.Clamp(most, 0, 60));
        var turn = ArmPlacer.Follow(hang, Vector3.Zero, toward, rule, Quaternion.Identity, 1);
        // An exact identity leaves the collar and its subtree untouched.
        return turn == Quaternion.Identity ? turn : Quaternion.Normalize(chest * turn * back);
    }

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
    private int leftWaiting = -1, rightWaiting = -1;

    internal void ArmWaiting(int side, bool waiting) {
        if(side == 0) leftWaiting = waiting ? renderFrame : -1;
        else rightWaiting = waiting ? renderFrame : -1;
    }

    // The animation's arm can be right across the spot where the other person is reaching.
    internal int WithoutWaitingArms(Span<BodyLink> links) {
        if(leftWaiting != renderFrame && rightWaiting != renderFrame) return links.Length;
        var kept = 0;
        foreach(var link in links) {
            if((link.Area is Ape.BodyArea.UpperArm or Ape.BodyArea.Forearm or Ape.BodyArea.Hand) &&
                (link.Side == Ape.BodySide.Left ? leftWaiting : rightWaiting) == renderFrame) continue;
            links[kept++] = link;
        }
        return kept;
    }

    private (Rig.ArmPair Pair, Ape.BodyShape Shape, ObstacleBody Body)? measuredArms;

    internal int PrepareObstacles(Rig.ArmPair pair, Ape.BodyShape? shape) {
        if(shape == null) measuredArms = null;
        else if(measuredArms is not { } had || had.Pair != pair || had.Shape != shape)
            measuredArms = (pair, shape, ObstacleBody.Prepare(pair.Pose, shape));
        return Math.Max(pair.Bare.Capacity, ObstaclesFor(pair).Capacity);
    }

    internal ObstacleBody ObstaclesFor(Rig.ArmPair pair) => measuredArms is { } had && had.Pair == pair ? had.Body : pair.Bare;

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
        internal ArmBlend Blend { get; } = new(pose);
        internal ObstacleBody Bare { get; } = ObstacleBody.Prepare(pose);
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
