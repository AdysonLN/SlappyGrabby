using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The selfie stick: the phone on the far end of a stick, your fist round its grip - the camera that much further out.
// m8146b0001_stick.mdl: the grip on j_leash_01, a ball joint on j_leash_00, a telescoping rod skinned from one to the
// other along the bones' -Z - both turned the same way, it's straight and as long as they're apart.
public sealed partial class Plugin {
    internal const string StickType = "stick";
    private static readonly nint StickSlot = 3;
    private const float SelfieStickLeast = .2f, SelfieStickMost = 1.2f;

    private Vector3 myStickVec = new(0, .25f, .45f);   // (from the grip to the stick's far end, the body's frame - as last held)
    private const float StickSwingUsual = .5f;
    private float myStickSwing = StickSwingUsual;      // (the elbow swung out from hanging, radians - as last held)
    private bool selfieStickDirty;                     // (its length changed by the wheel: saved as the phone's put away)
    // (each stick as held this frame: its far end, and the phone on it - the world's)
    private readonly Dictionary<nint, (Vector3 End, Vector3 PhoneAt, Quaternion PhoneTurn)> stickEnds = new();

    /// <summary>Your phone's on the stick (Selfie and Me - not the rear lens, nor the toy remote's phone).</summary>
    private bool SelfieStickOn => config.PhoneStick && phoneCam != 1 && !PhoneForRemote;
    private float SelfieStickLength => Math.Clamp(config.PhoneStickLength, SelfieStickLeast, SelfieStickMost);

    // (the arm's own range - how bent / stretched the wheel takes it)
    private float SelfieFarLeast => .32f / MathF.Max(.05f, MyPhonePose.ArmStretch);
    // (never quite straight: locked out, the upper arm had no bend to line up with and the shoulder twisted)
    private float SelfieFarMost => MathF.Max(1, .97f / MathF.Max(.05f, MyPhonePose.ArmStretch));

    /// <summary>How far out the phone's held, as one number: 0..1 the arm, bent to stretched; 1..2 the stick, short to long.</summary>
    private float SelfieDistance {
        get => SelfieStickOn ? 1 + (SelfieStickLength - SelfieStickLeast) / (SelfieStickMost - SelfieStickLeast)
            : Math.Clamp(MathF.Log(Math.Clamp(selfieFar, SelfieFarLeast, SelfieFarMost) / SelfieFarLeast) / MathF.Log(SelfieFarMost / SelfieFarLeast), 0, 1);
        set {
            var stick = value > 1;
            if(stick != config.PhoneStick) { config.PhoneStick = stick; selfieStickDirty = true; }
            if(stick) {
                config.PhoneStickLength = SelfieStickLeast + (Math.Clamp(value, 1, 2) - 1) * (SelfieStickMost - SelfieStickLeast);
                selfieStickDirty = true;
            } else selfieFar = SelfieFarLeast * MathF.Pow(SelfieFarMost / SelfieFarLeast, Math.Clamp(value, 0, 1));
        }
    }

    /// <summary>The wheel in a selfie: the arm closer / further - at full stretch, one more notch out: the stick; the
    /// stick shorter / longer - at its shortest, one more notch in: back in the hand, the arm stretched.</summary>
    private void SelfieDistanceWheel(float notches) {
        var closer = notches > 0;
        if(SelfieStickOn) {
            if(closer && SelfieStickLength <= SelfieStickLeast + .001f) {
                config.PhoneStick = false;
                selfieFar = SelfieFarMost;
            } else config.PhoneStickLength = Math.Clamp(SelfieStickLength * MathF.Pow(.93f, notches), SelfieStickLeast, SelfieStickMost);
            selfieStickDirty = true;
        } else if(!closer && selfieFar >= SelfieFarMost - .001f && !PhoneForRemote) {
            config.PhoneStick = true;
            config.PhoneStickLength = SelfieStickLeast;
            selfieStickDirty = true;
        } else selfieFar = Math.Clamp(selfieFar * MathF.Pow(.93f, notches), SelfieFarLeast, SelfieFarMost);
    }

    /// <summary>This one's stick, from its grip to its far end (their body's frame) - null: no stick.</summary>
    private Vector3? StickVecOf(nint actor) =>
        SelfActor() is { } me && me.Address == actor ? (phoneUp && SelfieStickOn ? myStickVec : null) : RemoteFor(actor)?.PhoneStick;

    /// <summary>The stick's look: its grip the phone case's colour.</summary>
    private static string StickLookOf(string phoneLook) => LookKey(StickType, "silver", HandlePart(phoneLook));

    private unsafe bool PlaceStick(nint stick, nint holder, Vector3 grip, Vector3 end) {
        var pose = MinionPose(stick, out var skeleton);
        if(pose == null || skeleton == null) return false;
        int tip = LeashBone(pose, "j_leash_00"), handle = LeashBone(pose, "j_leash_01");
        if(tip < 0 || handle < 0 || Vector3.DistanceSquared(grip, end) < 1e-6f) return false;
        if(((GameObjectStruct*)stick)->DrawObject is var shown && shown != null && !shown->IsVisible) shown->IsVisible = true;
        // (kept between its ends, big enough for both: the game culls it by where it stands)
        PlaceStandIn(stick, skeleton, (grip + end) / 2, 3f);
        var root = skeleton->Transform;
        var rootAt = (Vector3)root.Position;
        Quaternion rootTurn = root.Rotation;
        var rootScale = MathF.Max(root.Scale.Y, 0.01f);
        var toModel = Quaternion.Inverse(rootTurn);
        var holderScale = Root(holder, out _, out _, out var hs) ? hs.Y : 1f;
        var k = Math.Clamp(PhoneSizeOf(holder), 0.4f, 3f) * holderScale / rootScale;
        var q = Quaternion.Normalize(toModel * FromTo(-Vector3.UnitZ, Vector3.Normalize(end - grip)));
        bool Put(int index, Vector3 at) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            var t = Vector3.Transform(at - rootAt, toModel) / rootScale;
            bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
            bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
            bone->Scale.X = bone->Scale.Y = bone->Scale.Z = k; bone->Scale.W = 1;
            return true;
        }
        return Put(handle, grip) && Put(tip, end);
    }
}
