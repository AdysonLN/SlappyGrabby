using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The elbow of an arm that's doing nothing of ours: with the grab key held, taken by that arm's own button and dragged round, as
// a holding one's (HoldElbow.cs) - the hand stays where the animation has it. An angle on top of the animation's own elbow, kept
// as it plays, as far as the shoulder and the wrist stay natural (APE's ElbowSolver). It goes under everything else that poses
// the arm - the hands, a sign, a toy: those start from it, and it's there again after. Pairs are told the angle.
internal sealed partial class Grabbing {
    private readonly float[] freeSwing = new float[2];   // (yours, as dragged: radians outward - and your GPose copy's)
    private readonly ConcurrentDictionary<nint, float[]> othersSwing = ByAddress.Shared<float[]>();   // (...of whoever else you've worked on: an actor, someone targeted in GPose)
    private (float Left, float Right) preGposeSwing;     // (yours as you went into GPose: so for your pairs meanwhile, and for you after)

    internal void GposeSaveElbows() => preGposeSwing = (freeSwing[0], freeSwing[1]);
    internal void GposeGiveElbowsBack() => (freeSwing[0], freeSwing[1]) = preGposeSwing;
    internal void ForgetFreeSwing(nint who) => othersSwing.TryRemove(who, out _);

    private nint FreeElbowYou() => (Client.IsGPosing ? actorSettings.GposeSelfCopy() : null)?.Address ?? Objects.LocalPlayer?.Address ?? 0;

    /// <summary>(The bone update) whose arms the mouse has - yours, whoever you pose as in GPose, or an actor's (Actor Hands) - and what they hold.</summary>
    private nint FreeElbowMouse(nint actor, out Holds.Slots? held) {
        held = actor != 0 ? holds.Others.GetValueOrDefault(actor) : hands;
        return actor != 0 ? actor : holds.ActingNow.Self?.Address ?? 0;
    }

    private float FreeSwingOf(nint who, nint you, int side) {
        if(who == you) return freeSwing[side];
        if(othersSwing.TryGetValue(who, out var set) && set[side] != 0) return set[side];
        foreach(var remote in pairs) if(remote.Owner == who) return remote.Grabs.FreeSwing[side];
        return 0;
    }

    private void SetFreeSwing(int side, float swing, bool both) {
        if(holds.ActingNow.Self is not { } me) return;
        var set = me.Address == FreeElbowYou() ? freeSwing : othersSwing.GetOrAdd(me.Address, _ => new float[2]);
        set[side] = swing;
        if(both) set[1 - side] = swing;
    }

    internal void FreeElbowsLetGo() {
        mouseOwner.End(MouseOwner.Kind.HoldElbow);
        freeSwing[0] = freeSwing[1] = 0;
        foreach(var set in othersSwing.Values) set[0] = set[1] = 0;
        preGposeSwing = default;
    }

    /// <summary>Is this arm of yours free to be taken by its elbow - nothing else posing it?</summary>
    private bool FreeElbowSeen(int side, out ArmJoints joints) {
        joints = hands[side] == null && holds.ActingNow.Self is { } me ? freeArms.Joints(me.Address, side) : default;
        return joints.Room != null && renderFrame - joints.Frame <= 3;
    }

    /// <summary>(The bone update, before the hands) every arm with its elbow swung by hand.</summary>
    internal void SwingFreeElbows(nint actorHandsShown, bool grabOverlayUp) {
        var you = FreeElbowYou();
        var mouse = FreeElbowMouse(actorHandsShown, out var held);
        using var lent = Spare.Set(out HashSet<nint> freeSwung);
        One(mouse);
        One(you);
        foreach(var who in othersSwing.Keys)
            if(ObjectAlive(who)) One(who);
            else ForgetFreeSwing(who);
        foreach(var remote in pairs) One(remote.Owner);
        freeArms.MakeRoom();

        void One(nint who) {
            if(who == 0 || !freeSwung.Add(who)) return;
            for(var side = 0; side < 2; side++)
                freeArms.SwingFreeElbow(who, side, config.Enabled ? FreeSwingOf(who, you, side) : 0, who == mouse && (grabOverlayUp || mouseOwner.Dragging == MouseOwner.Kind.HoldElbow) && held?[side] == null);
        }
    }

    /// <summary>(After everything that poses arms) yours that nothing else took: where they are, for the mouse.</summary>
    internal unsafe void SeeFreeElbows(nint actorHandsShown, bool grabOverlayUp) {
        if(!grabOverlayUp && mouseOwner.Dragging != MouseOwner.Kind.HoldElbow) return;
        var me = FreeElbowMouse(actorHandsShown, out var held);
        if(me == 0) return;
        var pose = Pose(me, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(me);
        for(var side = 0; side < 2; side++)
            freeArms.SeeFreeElbow(me, side, body, pose, held?[side] != null);
    }

    internal string FreeElbowState(bool wasGposing) {
        var (left, right) = wasGposing ? preGposeSwing : (freeSwing[0], freeSwing[1]);   // (GPose is yours alone)
        if(left == 0 && right == 0) return string.Empty;
        var text = new StringBuilder();
        SwingState(text, "few", left, right);
        return text.ToString();
    }

    internal static void ReceiveFreeElbow(RemotePlayer remote, JsonElement d) => (remote.Grabs.FreeSwing[0], remote.Grabs.FreeSwing[1]) = ReceiveSwing(d, "few");
}

// The hands start from the swung arm. Joint limits spare it only while its joints are as we left them.
internal sealed class FreeArms(Func<nint, HashSet<int>?> crouchedNow, Func<nint, int, bool> Lowered,
    Func<Body, nint, int, hkQsTransformf, hkQsTransformf> StartLowered,
    Action<Body, nint, int, hkQsTransformf, hkQsTransformf, bool> RememberLowered, Action<nint, HashSet<int>> NoteLowered) {
    private sealed class FreeArm {
        public float Shown;                    // (degrees outward: as drawn)
        public ElbowRoom Room;
        public ArmTurns Left;                  // (the arm as it was left for the others: did they leave it alone too?)
        public int Frame = -100;
        public ArmJoints Joints;
    }

    private readonly Dictionary<(nint Who, int Side), FreeArm> freeArms = ByAddress.Map<(nint Who, int Side), FreeArm>(k => k.Who);

    internal ArmJoints Joints(nint who, int side) => freeArms.TryGetValue((who, side), out var free) ? free.Joints : default;
    internal void MakeRoom() => ByAddress.MakeRoom(freeArms, 64);

    /// <param name="look">It may be taken hold of: looked at even while it isn't swung.</param>
    internal unsafe void SwingFreeElbow(nint who, int side, float wanted, bool look) {
        var known = freeArms.TryGetValue((who, side), out var free);
        if(wanted == 0 && !look && (!known || free!.Shown == 0)) return;
        if(!ObjectAlive(who)) { freeArms.Remove((who, side)); return; }
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(who);
        if(ArmBonesOf(body, pose, side) is not { } arm) return;
        if(!known) freeArms[(who, side)] = free = new FreeArm();
        // (crouched before the hands: from where the crouch has it, the game's under both)
        var crouched = crouchedNow(who);
        using var lentStarts = Spare.Map(out Dictionary<int, hkQsTransformf> starts);
        if(wanted != 0 || free!.Shown != 0) foreach(var index in Subtree(body, pose, arm.Upper)) {
            // (as the game has it: not as it was left last frame, if it hasn't posed it since)
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) starts[index] = *bone = crouched?.Contains(index) == true ? *bone : StartLowered(body, who, index, *bone);
        }
        using var lentTouched = Spare.Set(out HashSet<int> touched);
        if(ReadArm(pose, arm, out var turns, out var collar)) {
            const float rad = MathF.PI / 180;
            free!.Shown = ElbowSolver.Follow(arm, turns, wanted / rad, free.Shown, lastDt, out free.Room);
            free.Left = turns;
            free.Frame = renderFrame;
            if(free.Shown != 0) {
                Read(pose, arm.ShoulderHelper, out _, out var shoulderHelper);
                Read(pose, arm.WristHelper, out _, out var wristHelper);
                var swung = ElbowSolver.Swung(arm, turns, collar, shoulderHelper, wristHelper, free.Shown);
                TurnTo(body, pose, arm.Upper, swung.Arm.Upper, touched);
                TurnTo(body, pose, arm.ShoulderHelper, swung.ShoulderHelper, touched);
                TurnTo(body, pose, arm.WristHelper, swung.WristHelper, touched);
                TurnTo(body, pose, arm.Hand, swung.Arm.Hand, touched);
                free.Left = swung.Arm;
            }
        }
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            if(crouched?.Contains(index) != true) RememberLowered(body, who, index, start, *bone, touched.Contains(index));
            else if(touched.Contains(index) && body.Last.TryGetValue(index, out var had) && had.Valid) body.Last[index] = new Written { Valid = true, Base = had.Base, Result = *bone };
        }
        if(touched.Count > 0) NoteLowered(who, touched);   // (the others start from here - not from the game's)
    }

    internal void FollowFreeElbows(List<nint> followed) {
        foreach(var ((who, _), free) in freeArms)
            if(free.Frame == renderFrame && free.Shown != 0 && !followed.Contains(who)) followed.Add(who);
    }

    /// <summary>Swung by hand this frame, before the hands: what comes after starts from there.</summary>
    internal bool SwungFree(nint who, int side, int index) => freeArms.TryGetValue((who, side), out var free) && free.Frame == renderFrame && free.Shown != 0 && Lowered(who, index);

    internal unsafe bool FreeArmStillSwung(nint who, int side, int index, Body body, hkaPose* pose) =>
        SwungFree(who, side, index) && FreeArmLeft(who, side, body, pose, out _);

    /// <summary>The arm still as it was left there - the body under it may have moved, nothing else has turned its joints?</summary>
    private unsafe bool FreeArmLeft(nint who, int side, Body body, hkaPose* pose, out FreeArm? free) {
        if(!freeArms.TryGetValue((who, side), out free) || free.Frame != renderFrame || ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out _)) return false;
        static bool Near(Quaternion x, Quaternion y) => MathF.Abs(Quaternion.Dot(x, y)) > .99999f;
        var left = free.Left;
        // (a kiss's lean, a deep crouch's fold: the chest turned, the arm kept as it hung)
        return (Near(Quaternion.Inverse(now.Chest) * now.Upper, Quaternion.Inverse(left.Chest) * left.Upper) || Near(now.Upper, left.Upper)) && Near(Quaternion.Inverse(now.Upper) * now.Fore, Quaternion.Inverse(left.Upper) * left.Fore) &&
            Near(Quaternion.Inverse(now.Fore) * now.Hand, Quaternion.Inverse(left.Fore) * left.Hand);
    }

    internal unsafe void SeeFreeElbow(nint me, int side, Body body, hkaPose* pose, bool held) {
        const float rad = MathF.PI / 180;
        var left = FreeArmLeft(me, side, body, pose, out var free);
        if(free == null) return;
        var s = SideName[side];
        free.Joints = !left || held ? default : ArmJointsOf(pose, BoneIndex(body, pose, $"j_ude_a_{s}"), BoneIndex(body, pose, $"j_ude_b_{s}"), BoneIndex(body, pose, $"j_te_{s}"),
            Quaternion.Identity, (free.Shown * rad, new Vector2(free.Room.In, free.Room.Out) * rad));
    }
}
