using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The selfie stick: the phone on the far end of a stick, your fist round its grip - the camera that much further out.
// m8146b0001_stick.mdl: the grip on j_leash_01, a ball joint on j_leash_00, a telescoping rod skinned from one to the
// other along the bones' -Z - both turned the same way, it's straight and as long as they're apart.
internal static partial class PhoneModel {
    internal const string StickType = "stick";
    internal static readonly nint StickSlot = 3;
    internal const float StickSwingUsual = .5f;

    /// <summary>The stick's look: its grip the phone case's colour.</summary>
    internal static string StickLookOf(string phoneLook) => LookKey(StickType, "silver", HandlePart(phoneLook));
}

internal sealed partial class Phone {
    private const float SelfieStickLeast = .2f, SelfieStickMost = 1.2f;

    private Vector3 myStickVec = new(0, .25f, .45f);   // (from the grip to the stick's far end, the body's frame - as last held)
    private float myStickSwing = StickSwingUsual;      // (the elbow swung out from hanging, radians - as last held)
    private bool selfieStickDirty;                     // (its length changed by the wheel: saved as the phone's put away)

    /// <summary>Your phone's on the stick (Selfie and Me - not the rear lens, nor the toy remote's phone).</summary>
    internal bool SelfieStickOn => config.PhoneStick && !Filming && !ForRemote;
    internal float SelfieStickLength => Math.Clamp(config.PhoneStickLength, SelfieStickLeast, SelfieStickMost);
    /// <summary>How much further out than the arm stretched the stick has the camera: nothing at its shortest - the shot's
    /// the same as it goes on.</summary>
    private float SelfieStickOut => (SelfieStickLength - SelfieStickLeast) * SelfieStickMost / (SelfieStickMost - SelfieStickLeast);

    // (the arm's own range - how bent / stretched the wheel takes it)
    private float SelfieFarLeast => .32f / MathF.Max(.05f, MyPose.ArmStretch);
    // (never quite straight: locked out, the upper arm had no bend to line up with and the shoulder twisted)
    private float SelfieFarMost => MathF.Max(1, .97f / MathF.Max(.05f, MyPose.ArmStretch));

    /// <summary>How far out the phone's held, as one number: 0..1 the arm, bent to stretched; 1..2 the stick, short to long.</summary>
    private float SelfieDistance {
        get => SelfieStickOn ? 1 + (SelfieStickLength - SelfieStickLeast) / (SelfieStickMost - SelfieStickLeast)
            : Math.Clamp(MathF.Log(Math.Clamp(selfieFar, SelfieFarLeast, SelfieFarMost) / SelfieFarLeast) / MathF.Log(SelfieFarMost / SelfieFarLeast), 0, 1);
        set {
            var stick = value > 1;
            if(stick != config.PhoneStick) { config.PhoneStick = stick; selfieStickDirty = true; }
            if(stick) {
                selfieFar = SelfieFarMost;
                config.PhoneStickLength = SelfieStickLeast + (Math.Clamp(value, 1, 2) - 1) * (SelfieStickMost - SelfieStickLeast);
                selfieStickDirty = true;
            } else selfieFar = SelfieFarLeast * MathF.Pow(SelfieFarMost / SelfieFarLeast, Math.Clamp(value, 0, 1));
        }
    }

    // how far out the camera is, in metres at your size 1: the arm's reach, then on past it with the stick
    private const float SelfieArmLong = .54f;          // (the arm and the hand to the phone's lens)
    private float SelfieOutArm => SelfieArmLong * MathF.Min(1.05f, MyPose.ArmStretch * SelfieFarMost);   // (stretched)
    private float SelfieOut {
        get => SelfieStickOn ? SelfieOutArm + SelfieStickOut
            : SelfieArmLong * MyPose.ArmStretch * Math.Clamp(selfieFar, SelfieFarLeast, SelfieFarMost);
        set {
            var stick = value > SelfieOutArm + .0005f && !ForRemote;
            if(stick != config.PhoneStick) { config.PhoneStick = stick; selfieStickDirty = true; }
            if(!stick) { selfieFar = Math.Clamp(value / (SelfieArmLong * MathF.Max(.05f, MyPose.ArmStretch)), SelfieFarLeast, SelfieFarMost); return; }
            selfieFar = SelfieFarMost;
            config.PhoneStickLength = Math.Clamp(SelfieStickLeast + (value - SelfieOutArm) * (SelfieStickMost - SelfieStickLeast) / SelfieStickMost, SelfieStickLeast, SelfieStickMost);
            selfieStickDirty = true;
        }
    }
    private float selfieOutGoal = float.NaN, selfieOutGlid;   // (where the wheel's taking it; where it was left last frame)

    /// <summary>Every frame of a selfie: the wheel brings the phone closer / further, gliding there - the arm bent to
    /// stretched, then straight on with the stick, and back.</summary>
    private void GlideSelfieDistance(float notches, float dt) {
        if(SelfieStickOn) selfieFar = SelfieFarMost;   // (the arm's own reach under it: always the same, so the two meet)
        var here = SelfieOut;
        // (set by something else since - the slider, Reset: that's where it is)
        if(MathF.Abs(here - selfieOutGlid) > .0005f) selfieOutGoal = float.NaN;
        if(notches != 0) {
            var from = float.IsFinite(selfieOutGoal) ? selfieOutGoal : here;
            var most = SelfieOutArm + (ForRemote ? 0 : SelfieStickMost);
            selfieOutGoal = Math.Clamp(from * MathF.Pow(.93f, notches), SelfieArmLong * MyPose.ArmStretch * SelfieFarLeast, most);
            if(MathF.Abs(selfieOutGoal / SelfieOutArm - 1) < .02f) selfieOutGoal = SelfieOutArm;   // (no stick for a finger's width)
        }
        if(float.IsFinite(selfieOutGoal)) {
            var left = MathF.Log(selfieOutGoal / MathF.Max(here, .01f));
            if(MathF.Abs(left) < .002f) { SelfieOut = selfieOutGoal; selfieOutGoal = float.NaN; }
            else SelfieOut = here * MathF.Exp(left * (1 - MathF.Exp(-dt * 11)));
        }
        selfieOutGlid = SelfieOut;
    }

    internal void SetDistance(float distance) => SelfieDistance = distance;
    internal float Distance => SelfieDistance;

    internal void SaveStickLength() {
        if(selfieStickDirty) { selfieStickDirty = false; Save(); }
    }

    internal float StickReach => SelfieStickLeast + SelfieStickOut;
    internal float StickSwing => myStickSwing;
    internal void NoteSwing(float swing) => myStickSwing = swing;
    internal void NoteStick(Vector3 stick) => myStickVec = stick;

    /// <summary>This one's stick, from its grip to its far end (their body's frame) - null: no stick.</summary>
    internal Vector3? StickVecOf(nint actor) =>
        SelfActor() is { } me && me.Address == actor ? (IsOut && SelfieStickOn ? myStickVec : null) : RemoteFor(actor)?.Phone.PhoneStick;
}

internal sealed partial class PhonePoser {
    // (each stick as held this frame: its far end, and the phone on it - the world's)
    private readonly Dictionary<nint, (Vector3 End, Vector3 PhoneAt, Quaternion PhoneTurn)> stickEnds = new();
    internal bool OnStick(nint who) => stickEnds.ContainsKey(who);

    // (each fist on a stick, and the stick's far end off it, as last moved on: sixty times a second, as the body it's on is)
    private readonly Dictionary<nint, (int Frame, Vector3 Grip, Vector3 End, float Swing)> stickHeld = ByAddress.Map<(int Frame, Vector3 Grip, Vector3 End, float Swing)>();

    /// <summary>A stick's fist and far end (the body's frame) and its elbow's swing, moved on no more often than the game moves
    /// the body: smoother than that, the arm looked as if it slid about on it.</summary>
    private (Vector3 Grip, Vector3 End, float Swing) StickAtPace(nint actor, Vector3 grip, Vector3 end, float swing) {
        if(!placedHands.tick60 && stickHeld.TryGetValue(actor, out var held) && renderFrame - held.Frame <= 3) (grip, end, swing) = (held.Grip, held.End, held.Swing);
        ByAddress.MakeRoom(stickHeld, 64, actor);
        stickHeld[actor] = (renderFrame, grip, end, swing);
        return (grip, end, swing);
    }

    // ---- from the hand to the stick and back: the arm eased over, not there at once

    private sealed class ArmSwitch {
        public bool Stick;
        public double SwitchedAt = double.MinValue, SeenAt = double.MinValue;
        public Dictionary<int, Quaternion> From = new(), Shown = new();   // (each arm bone's turn, off the one it hangs on)
    }
    private readonly Dictionary<nint, ArmSwitch> armSwitches = ByAddress.Map<ArmSwitch>();
    private const float ArmSwitchTime = .32f;

    /// <summary>The arm as posed for the phone or the stick, eased over from the other one just after a switch.
    /// <paramref name="root"/>: the collar bone (or the upper arm).</summary>
    private unsafe void EaseArmSwitch(nint actor, Body body, hkaPose* pose, int root, bool stick, HashSet<int> touched) {
        var now = Phone.Clock;
        if(!armSwitches.TryGetValue(actor, out var arm)) {
            ByAddress.MakeRoom(armSwitches, 64, actor);
            armSwitches[actor] = arm = new ArmSwitch { Stick = stick };
        }
        if(now - arm.SeenAt > .3) { arm.Stick = stick; arm.SwitchedAt = double.MinValue; }   // (just out: straight there)
        else if(arm.Stick != stick) {
            arm.Stick = stick;
            arm.SwitchedAt = now;
            (arm.From, arm.Shown) = (arm.Shown, arm.From);
        }
        arm.SeenAt = now;
        var bones = new List<int>(Subtree(body, pose, root));
        bones.Sort();
        var parents = pose->Skeleton->ParentIndices;
        var share = SmoothStep((float)Math.Clamp((now - arm.SwitchedAt) / ArmSwitchTime, 0, 1));
        var local = new List<(int Bone, (Vector3 At, Quaternion Turn, Vector3 Size) Pose)>(bones.Count);
        foreach(var index in bones) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            var on = parents[index] < 0 ? null : BoneAt(pose, parents[index], hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null && on != null) local.Add((index, Relative(*on, *bone)));
        }
        arm.Shown.Clear();
        foreach(var (index, posed) in local) {
            var turn = posed.Turn;
            if(share < 1 && arm.From.TryGetValue(index, out var was)) {
                turn = Quaternion.Normalize(Quaternion.Slerp(was, turn, share));
                *BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) =
                    Compose(*BoneAt(pose, parents[index], hkaPose.PropagateOrNot.DontPropagate), (posed.At, turn, posed.Size));
                touched.Add(index);
            }
            arm.Shown[index] = turn;
        }
    }

    private unsafe bool PlaceStick(nint stick, nint holder, Vector3 grip, Vector3 end) {
        if(!StandInFrame.Find(stick, out var stand)) return false;
        int tip = LeashBoneN(stand.Pose, 0), handle = LeashBoneN(stand.Pose, 1);
        if(tip < 0 || handle < 0 || Vector3.DistanceSquared(grip, end) < 1e-6f) return false;
        stand.Show(propModels.Checked(holder, StickSlot));
        // (kept between its ends, big enough for both: the game culls it by where it stands)
        stand.Place((grip + end) / 2, 3f);
        var size = PhoneModelSize(holder);
        var turn = stand.ToModel * FromTo(-Vector3.UnitZ, Vector3.Normalize(end - grip));
        bool Put(int index, Vector3 at) {
            var bone = BoneAt(stand.Pose, index, hkaPose.PropagateOrNot.DontPropagate);
            return bone != null && PutBone(stand, bone, at, turn, size);
        }
        return Put(handle, grip) && Put(tip, end);
    }
}
