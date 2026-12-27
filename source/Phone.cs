using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

internal sealed partial class Holds {
    internal bool HandBusy(int side) => ActingNow.Hands[side] is { Releasing: false };
}

internal static partial class PhoneModel {
    internal const string PhoneType = "phone";
    internal static readonly nint PhoneSlot = 1;   // (the phone's stand-in: kept with the leashes', its "leashed" half this)
    // (on the stick: all the way behind you and a little past, from either side - the same each way)
    internal const float StickRoundMost = 200;

    /// <summary>An angle as the turn on from the last one: past half a turn it goes on, not over to the other side - till
    /// it's further than anyone turns.</summary>
    internal static float RoundFrom(float last, float now) {
        var on = last + WrapPi(now - last);
        return MathF.Abs(on) <= (StickRoundMost + 25) * MathF.PI / 180 ? on : WrapPi(now);
    }
}

// The selfie phone (/slappy phone): a phone in your left hand, held up. Selfie: the camera is the phone - it looks back
// at you from your hand (turn the camera as usual: the arm follows it round). Back camera: the phone held out in front
// of your face, the camera looking out the way you look. "Look at me": the camera's yours again - you see yourself
// holding it. The phone is drawn by a leash stand-in (StandIns.cs) with the phone's model on its first bone; pairs
// see it in your hand.
internal sealed partial class Phone(Settings config, Keys keys, Holds holds, Leashes leashes, Leading leading, LedAnimation ledAnimation,
    Func<bool> fighting, PhoneFaces phoneFaces, SignSelection signSelection, WornFace wornFace, HeldFaces heldFaces,
    PhoneMouse phoneMouse, PhoneCollision phoneCollision, PhoneCamera phoneCamera, PhoneShape phoneShape, PhoneLight phoneLight, PhoneCaption phoneCaption, PhoneControls controls,
    Func<nint, RemotePlayer?> RemoteFor, Func<System.Text.Json.JsonElement, string, int, int> Int, Action Save,
    Action dropLeash, Action makeRoom, Action swapHand, SignEdits signEdits, MouseOwner mouseOwner, Func<bool> settingsOpen) {
    // which hand holds the phone: the left (the right holds leash handles) - or the right, mirrored (yours: as set; a
    // pair's: as their plugin says)
    internal int SideOf(nint actor) =>
        SelfActor() is { } me && me.Address == actor ? (config.PhoneRightHand ? 1 : 0) : RemoteFor(actor)?.Phone.PhoneHand ?? 0;
    private float MyPhoneMirror => config.PhoneRightHand ? -1f : 1f;   // (+1: as set, in the left hand; -1: mirrored)

    private enum PhoneUse { Away, Mine, Remote }
    private PhoneUse phoneUse;
    private int phoneCam;                         // 0 selfie, 1 back camera, 2 "look at me" (the camera free)
    private int? phoneModeWanted;
    private DateTime phoneCamChangedAt;
    private volatile bool phoneSettled;
    private Vector3 phoneOffset = new(0.10f, 0.05f, 0.42f);   // where the phone is: from your head (model space), eased
    private readonly PhoneSaid phoneSaid = new();
    internal static double Clock => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    internal bool IsOut => phoneUse != PhoneUse.Away;
    internal int Mode => phoneCam;
    internal bool SelfieUp => IsOut && phoneCam == 0;
    /// <summary>The hand it's in, while it's out.</summary>
    internal int? TakenHand => IsOut ? HandSide : null;

    internal PhonePose MyPose => phoneCam switch {
        0 => config.PhoneSelfie, 1 => config.PhoneBack,
        _ => ForRemote ? config.PhoneRemote : Filming ? config.PhoneBack : MeFromSelfie ? config.PhoneSeen : config.PhoneMe
    };
    /// <summary>Out for the toy remote (RemoteToy.cs): held as you'd use it - its own hold, not "Me" (nor a selfie's).</summary>
    private bool ForRemote => phoneCam == 2 && phoneUse == PhoneUse.Remote;
    // "Me" after a selfie: the phone left where it last was in the selfie - what pairs see (it's sent to them) - not
    // the "Me" spot. (Till you've taken one since the phone came out: the "Me" spot)
    private Vector3? lastSelfieOffset;
    private Vector3? myPhoneFaces;   // (the way your selfie phone's screen faces - as the camera's turned; your body's frame)
    internal bool MeFromSelfie => phoneCam == 2 && lastSelfieOffset != null && !phoneBackKept && !ForRemote;
    /// <summary>"Others see": the phone moved from where the selfie has it (in the body's frame - side mirrored in the right hand).</summary>
    /// <summary>"Others see": the selfie's spot brought in / out from your face as its arm's stretched against Selfie's, then moved.</summary>
    private Vector3 SeenSpot(Vector3 selfieSpot) {
        var face = new Vector3(0, config.PhoneSelfie.HoldUp, config.PhoneSelfie.HoldForward);
        var k = Math.Clamp(config.PhoneSeen.ArmStretch, 0.3f, 1.05f) / Math.Clamp(config.PhoneSelfie.ArmStretch, 0.3f, 1.05f);
        return face + (selfieSpot - face) * k + SeenShift;
    }
    private Vector3 SeenShift => new(
        Math.Clamp(config.PhoneSeen.ShiftX, -0.6f, 0.6f) * MyPhoneMirror, Math.Clamp(config.PhoneSeen.ShiftY, -0.6f, 0.6f), Math.Clamp(config.PhoneSeen.ShiftZ, -0.6f, 0.6f));

    /// <summary>How far out the phone's held (1: as set; less: the arm bent, the phone closer).</summary>
    private static float PhoneFarOf(PhonePose p) => Math.Clamp(p.Distance, 0.3f, 1.5f);

    /// <summary>"Me": where the phone's held (from the head) - brought in toward the face by the distance setting.</summary>
    internal Vector3 MeSpot => SpotOf(config.PhoneMe);
    private Vector3 SpotOf(PhonePose p) {
        var eyes = new Vector3(0, p.HoldUp, p.HoldForward);
        return eyes + (new Vector3(p.MeX * MyPhoneMirror, p.MeY, p.MeZ) - eyes) * PhoneFarOf(p);
    }

    // The pair message and the pose can ask on different threads.
    private sealed record CaseLook(Vector3? Colour, string Key);
    private volatile CaseLook? caseLook;
    internal string Look {
        get {
            var colour = config.PhoneCaseColor;
            if(caseLook is { } known && known.Colour == colour) return known.Key;
            return (caseLook = new(colour, LookKey(PhoneType, "silver", colour))).Key;
        }
    }

    /// <summary>/slappy phone: the phone out (selfie) - or put away.</summary>
    internal void Toggle() {
        if(IsOut) { PutAway(); return; }
        if(Objects.LocalPlayer == null) return;
        if(leashes.Carrying) dropLeash();   // (both hands were on the carried leash)
        // (into the hand that's free: one hand holding someone - the other one; both - either, and that one lets go)
        bool leftBusy = holds.HandBusy(0), rightBusy = holds.HandBusy(1);
        if(leftBusy != rightBusy) config.PhoneRightHand = leftBusy;
        else if(leftBusy && rightBusy) config.PhoneRightHand = Random.Shared.Next(2) == 1;
        TakeOut(forRemote: false);
        phoneFaces.TakeUp(signSelection.Mine);   // (made with the phone's free hand, as it was)
        Log.Information("[phone] out");
    }

    internal void TakeOut(bool forRemote) {
        if(forRemote && (IsOut || leashes.Carrying)) return;
        makeRoom();   // (your props: RpPhone.cs)
        if(!forRemote) FreePhoneHand();
        phoneUse = forRemote ? PhoneUse.Remote : PhoneUse.Mine;
        phoneCam = forRemote ? 2 : 0;
        wornFace.KeepForPhone();
    }

    // You may have put it away and taken it out again since the remote started.
    internal void PutRemoteAway() {
        if(phoneUse == PhoneUse.Remote) PutAway();
    }

    // ---- the phone's hand and the hands that hold: 0 left, 1 right
    internal int HandSide => config.PhoneRightHand ? 1 : 0;
    /// <summary>The phone can change hands: the other one isn't holding anyone.</summary>
    internal bool CanSwap => !holds.HandBusy(1 - HandSide);

    private void FreePhoneHand() {
        var side = HandSide;
        if(holds.ActingNow.Hands[side] is { Releasing: false } held) held.LetGo(HandRelease.OtherUse);
        holds.ForgetParked(side);
    }

    internal void PutAway() {
        if(!IsOut) return;
        signEdits.SignOver();
        SaveStickLength();
        phoneFaces.Forget();
        phoneUse = PhoneUse.Away;
        phoneMouse.KeepRight(false);
        phoneCollision.Off();
        wornFace.PutBack();
        controls.Clear();
        if(keys.Capturing == 18 && !settingsOpen()) keys.Cancel();   // (the aim key being set from the bar)
        myArmKnown = myBodyYawKnown = myPhoneKnown = phoneSettled = false;
        phoneModeWanted = null;
        phoneCamChangedAt = default;
        phoneFramePan = default;
        phoneViewDistance = 1;
        phoneFrameRequest = null;
        signSelection.LowerPhoneSign();
        heldFaces.Stop();
        phoneBackKept = phoneBackTurning = false;
        phoneCaption.Clear();
        EndPhoneShake();
        lastSelfieOffset = null;   // (out again: "Me" from its own spot till the next selfie)
        EndSelfieCamera();
        GiveCameraBack();
        phoneLight.Off();
        Log.Information("[phone] put away");
    }

    // ------------------------------------------------------------------ the camera (UI thread)

    // the phone's zoom: its own field of view (the wheel zooms it), the game's put back after
    private float phoneFovNow;

    // (kept well under 3.14 in all: past that the game lags / crashes in some weather - as Cammy warns)
    // (and as far as the zoom strip goes each way: 10x in, 0.5x out)
    internal float FovLow => Math.Clamp(MathF.Min(MathF.Min(config.PhoneFovLeast, config.PhoneFovMost), PhoneZoomFov(ZoomMost)), 0.05f, 2.5f);
    internal float FovHigh => Math.Clamp(MathF.Max(MathF.Max(config.PhoneFovLeast, config.PhoneFovMost), PhoneZoomFov(ZoomLeast)), 0.05f, 2.5f);

    private void GiveCameraBack() {
        phoneCamera.Release();
        phoneMouse.WheelForPhone(false);
    }

    /// <summary>The selfie: how far out from your face the lens is, along the way the phone's held.</summary>
    private float SelfieLensOut() {
        // (as far out as the phone is on the arm's reach, along the camera's line from your face - aimed: along the way
        // the phone's held, the camera turned off it)
        var along = myArmKnown ? (phoneLockDistance ? myArmReach : RayToBall(myFaceAt, SelfieAimedWay(GameCameraWay) ?? GameCameraWay, myShoulderAt, myArmReach)) : SelfieReach * myBodyScale;
        return SelfieLensOut(along);
    }
    // A high shot shortens the reach to the shoulder. Keep enough
    // standoff for the face even when the arm has to bend.
    private float SelfieLensOut(float along) => SelfieLensDistance(along, myBodyScale, config.PhoneCamToward, phoneViewDistance)
        + (SelfieStickOn ? SelfieStickOut * myBodyScale : 0);   // (on the stick: that much further out)

    /// <summary>What the flip camera's to show (PhoneFlipCamera.cs).</summary>
    internal PhoneFlipCamera.Selfie? FlipSelfie() => !SelfieUp || !myPhoneKnown || !float.IsFinite(myChestUp.X) ? null
        : new(myPhoneAt, myPhoneUp, myFaceAt, SelfieLensOut(phoneLockDistance && myArmKnown ? myArmReach : Vector3.Distance(myFaceAt, myPhoneAt)), myBodyScale, phoneFramePan, MyPhoneMirror);

    private void FollowPhone(in PhoneCamera.View view) {
        if(!phoneCamera.Follow(view, out var fresh)) return;
        if(fresh) {
            phoneFovNow = Math.Clamp(config.PhoneFovStart, FovLow, FovHigh);   // (each time it comes out: the default)
            phoneMouse.WheelForPhone(true);
        }
        ZoomPhone(Math.Clamp(ImGui.GetIO().DeltaTime, 0, .1f));
    }

    /// <summary>The zoom: the wheel narrows (in) / widens (out) the phone's view, between the least and most set.</summary>
    private void ZoomPhone(float dt) {
        // (the wheel as the game's window got it - see PhoneMouse.cs: ImGui's own wheel never came while it was the
        // game's mouse; ImGui's when a plugin window has the mouse: that window scrolls, not the zoom)
        var io = ImGui.GetIO();
        var notches = phoneMouse.TakePhoneWheel();
        // (Selfie: the wheel's the arm - the phone brought closer to your face / held further out, the arm bent to it;
        // the view's angle: its own slider by the bar. The rear lens: the wheel's still its zoom)
        var turned = io.WantCaptureMouse ? 0 : notches;
        if(phoneCam == 0) GlideSelfieDistance(turned, dt);
        else GlidePhoneZoom(turned, dt);
        phoneFovNow = Math.Clamp(phoneFovNow, FovLow, FovHigh);
        if(LoggingOn && (notches != 0 || io.MouseWheel != 0))
            Log.Debug($"[phone] wheel {notches} (ImGui {io.MouseWheel}, ImGui has the mouse {io.WantCaptureMouse}) - view {PhoneCamera.Fov(0):0.###} -> {phoneFovNow:0.###}, least {PhoneCamera.Fov(1):0.###} most {PhoneCamera.Fov(2):0.###} added {PhoneCamera.Fov(3):0.###}");
        phoneCamera.Zoom(phoneFovNow);
    }

    // The buttons run after the camera. Keep the arm out of the shot until the view changes too.
    internal void WishMode(int mode) => phoneModeWanted = mode;
    internal int WantedMode => phoneModeWanted ?? phoneCam;
    internal bool HideHand => IsOut && phoneCam is 0 or 1 && phoneCamera.OnPhone && config.PhoneHideHand;

    private void ApplyPhoneMode() {
        var mode = WantedMode;
        if(mode != phoneCam || phoneCamChangedAt == default) {
            phoneCamChangedAt = DateTime.UtcNow;
            EndPhoneShake();
            phoneFrameRequest = mode is 0 or 1 ? Vector2.Zero : null;
            phoneSettled = false;
        }
        if(mode != 0) EndSelfieCamera();
        if(mode == 2) { GiveCameraBack(); phoneLight.Off(); }
        phoneCam = mode;
        phoneModeWanted = null;
    }

    /// <summary>Every frame (UI): the camera held as the phone's, where the phone is, you turned to it.</summary>
    internal unsafe void Update() {
        var selfie = IsOut && WantedMode == 0;
        phoneMouse.KeepRight(selfie && !mouseOwner.BlocksGrab);   // (a sign's handle under the mouse: the right button's its own)
        phoneShape.ScreenIs(ImGui.GetIO().DisplaySize);
        // (and a right click there swaps the phone's hand - not over the plugin's own windows, nor with the grab keys
        // held: that's a grab with your right hand)
        var rightClicks = phoneMouse.TakeRightClicks();
        if(IsOut) FreePhoneHand();   // (nothing's held in the hand the phone's in)
        if(rightClicks > 0 && selfie && CanSwap && !mouseOwner.BlocksGrab && !selfieAiming && !ImGui.GetIO().WantCaptureMouse && !keys.Down(config.Key) && !keys.Down(config.GroupKey)) swapHand();
        if(IsOut && (Objects.LocalPlayer == null || BetweenAreas || Client.IsGPosing)) PutAway();
        phoneCollision.Set(IsOut);   // (nothing in the camera's way while the phone's out - PhoneCollision.cs)
        if(!IsOut) { GiveCameraBack(); phoneLight.Off(); return; }
        phoneCamera.On();
        var self = Objects.LocalPlayer!;
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0.001f, 0.1f);
        if(!Root(self.Address, out var rootAt, out var rootTurn, out var rootScale)) return;
        var pose = Pose(self.Address, out _);
        if(pose == null) return;
        var body = HandBody(self.Address);
        if(!Read(pose, BoneIndex(body, pose, "j_kao"), out var head, out _)) return;
        var toModel = Quaternion.Inverse(rootTurn);
        var scale = MathF.Max(rootScale.Y, 0.01f);
        var wanted = phoneOffset;
        var me = (GameObjectStruct*)self.Address;
        var still = leading.OwnVelocity.Length() < 0.4f;
        ApplyPhoneMode();
        if(phoneCam == 0) {
            // selfie: the camera's put on the phone (PhoneCamera.cs); you turn the game's camera as always - that's the
            // way out from your face the phone's held
            phoneBackKept = false;
            wanted = SelfieUi(me, toModel, still, dt);
            FollowPhone(new(true, myPhoneKnown, myFaceAt, SelfieLensOut(), myBodyScale, phoneFramePan, MyPhoneMirror));
            ApplyPhoneFrame();
            phoneLight.Place(myFaceAt - (CameraPosition(out var lensAt) ? lensAt : myFaceAt), myBodyScale);
        } else if(phoneCam == 1) {
            // the back camera: the camera on the phone looking out, the phone held out in front - you turned the way it looks
            phoneBackKept = true;
            if(myBodyYawKnown) { AimBackPhone(); ShakeBackPhone(self.Position, dt); }
            FollowPhone(new(false, myPhoneKnown, BackPhoneLens(me->Position, myBodyScale), 0, myBodyScale, phoneFramePan, MyPhoneMirror));
            ApplyPhoneFrame();
            phoneLight.Place(CameraLookDirection(), myBodyScale);
            // Let the view turn around before following it. Otherwise the first
            // frame of Back turns the character to face the old selfie camera.
            // (only stood on your own feet: sat, asleep, in an emote you stay as you are)
            if(phoneSettled && phoneTurnFree && phoneWalkSpeed < .4f && still && GameCamera.LookYaw() is { } lookYaw)
                me->SetRotation(BackPhoneTurn(me->Rotation, lookYaw, dt));
            wanted = BackPhoneSpot();
        } else {
            // "look at me": the camera's yours - the phone up in front, a little to the side, as for a selfie
            wanted = ForRemote ? SpotOf(config.PhoneRemote) : Filming ? BackPhoneSpot() : lastSelfieOffset is { } left ? SeenSpot(left) : MeSpot;
        }
        // (eased only just after a mode change - moving to its new spot; otherwise straight there, no lag behind the camera)
        var settling = (DateTime.UtcNow - phoneCamChangedAt).TotalSeconds < 0.45;
        phoneOffset = settling ? Vector3.Lerp(phoneOffset, wanted, 1 - MathF.Exp(-dt * 14)) : wanted;
        phoneSettled = !settling;
    }

    // ---- the selfie camera: you turn the camera as always (the game's), the hand takes the phone out that way from your
    // face (arm's length), and the camera's distance is kept to where the phone really is in the hand - so the camera
    // sits on the phone however far the arm got
    private Vector3 myPhoneAt, myFaceAt;
    private float myBodyScale = 1;
    private bool myPhoneKnown;

    // the selfie, as phone games do it: the phone held out in front of your face ("Me"'s distance), the camera ON the
    // phone looking at you (PhoneCamera.cs puts it there). You turn the game's camera as always - its way round you is
    // the way out from your face the phone's held; the wheel brings it closer / further.
    private float selfieFar = 1;
    private bool selfieStarted;
    internal Vector3 SelfieHold => new(0, MyPose.HoldUp, MyPose.HoldForward);
    internal float SelfieReach => Math.Clamp(MyPose.Reach, 0.1f, 1f) * selfieFar;
    private Vector3 myShoulderAt, myLiveOffset, myChestUp = Vector3.UnitY, myPhoneUp = Vector3.UnitY;
    private float myArmReach;
    private volatile bool myArmKnown;

    /// <summary>The phone arm's reach (model space): its shoulder, and how far out from it the phone is held - the arm's
    /// length (upper arm, forearm, the hand to the phone's middle) times how stretched it's set to be (the wheel too).</summary>
    internal unsafe bool ArmReach(hkaPose* pose, Body body, int upper, int fore, int hand, out Vector3 shoulder, out float reach) {
        reach = 0;
        if(!Read(pose, upper, out shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return false;
        var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist) + 0.08f;
        reach = arm * SelfieStretch;
        return reach > 0.05f;
    }

    /// <summary>Arm's length at this height: swung down low, the arm reaches further down (the phone by your belly,
    /// looking up at you) - up to "further when low" times at the lowest it goes.</summary>
    private float SelfieReachAt(Vector3 way) {
        var pitch = MathF.Asin(Math.Clamp(way.Y, -1, 1));
        if(pitch >= 0 || phoneCamera.SelfieMostDown < 0.01f) return SelfieReach;
        var low = Math.Clamp(-pitch / phoneCamera.SelfieMostDown, 0, 1);
        return SelfieReach * (1 + (Math.Clamp(config.PhoneSelfieLowFar, 0.5f, 2.5f) - 1) * low * low);
    }
    // (how far round the phone goes in a selfie - each side of your face, above it, below it: the camera's kept inside)
    // (past a quarter turn now: the back turns toward the phone too, so the arm and neck haven't it all to do)
    internal float SelfieMostLeft => Math.Clamp(phoneCam == 0 && SelfieStickOn ? StickRoundMost : config.PhoneSelfieLeft, 0, StickRoundMost) * MathF.PI / 180;     // (the phone hand's side - your left, mirrored in the right hand)
    internal float SelfieMostRight => Math.Clamp(phoneCam == 0 && SelfieStickOn ? StickRoundMost : config.PhoneSelfieRight, 0, StickRoundMost) * MathF.PI / 180;

    /// <summary>The way out from the face (model space, the body's frame) kept where an arm reaches: so far round each side, so far up / down.</summary>
    private Vector3 KeptInReach(Vector3 way) {
        way = SafeNormal(way, Vector3.UnitZ);
        // (model +X: your left - the phone hand's side "left" is set for; in the right hand: mirrored)
        // (past straight behind you: on the side it came round)
        var yaw = selfieRound + WrapPi(MathF.Atan2(way.X, way.Z) - selfieRound);
        yaw = config.PhoneRightHand ? Math.Clamp(yaw, -SelfieMostLeft, SelfieMostRight) : Math.Clamp(yaw, -SelfieMostRight, SelfieMostLeft);
        var pitch = Math.Clamp(MathF.Asin(Math.Clamp(way.Y, -1, 1)), -phoneCamera.SelfieMostDown, phoneCamera.SelfieMostUp);
        return new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
    }

    // aiming the selfie (the aim key held): the phone stays where it's held, only its view turns - down over your body,
    // off to a side. Let go: the view kept that far off, the phone goes round as before. A tap: the view swings back onto
    // your face, the phone staying where it is
    private volatile bool selfieAiming;
    private float selfieAimYaw, selfieAimPitch;           // (the view turned off the phone's way out from your face - radians, the body's frame)
    private float selfieAimHoldYaw, selfieAimHoldPitch;   // (aiming: the way the phone's held - frozen)
    private DateTime selfieAimPressedAt, selfieAimReturnAt;
    private float selfieAimYawAtPress, selfieAimPitchAtPress;
    private bool selfieAimReturning;                      // (tapped: the view swinging back onto your face, the phone still held where it was)
    private bool selfieAimKeyWas, selfieAimOtherKey;      // (the key last frame - only a press starts aiming; another key down meanwhile: not a tap)
    private bool SelfieAimed => selfieAiming || selfieAimYaw != 0 || selfieAimPitch != 0;

    private static Vector3 FromYawPitch(float yaw, float pitch) {
        pitch = Math.Clamp(pitch, -PhoneCamera.CameraPitchMost, PhoneCamera.CameraPitchMost);
        return new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
    }

    /// <summary>The way out from your face the phone's held (body frame), for the camera's way round you (body frame): that
    /// way less the aim, kept where an arm reaches - aiming: where it was when the key went down.</summary>
    internal Vector3 SelfieHoldWay(Vector3 cameraWay) {
        if(selfieAiming) return FromYawPitch(selfieAimHoldYaw, selfieAimHoldPitch);
        if(selfieAimYaw == 0 && selfieAimPitch == 0) return KeptInReach(cameraWay);   // (no aim: as it always was)
        var way = SafeNormal(cameraWay, Vector3.UnitZ);
        return KeptInReach(FromYawPitch(MathF.Atan2(way.X, way.Z) - selfieAimYaw, MathF.Asin(Math.Clamp(way.Y, -1, 1)) - selfieAimPitch));
    }

    /// <summary>(World) the same: the game camera's way round you -> the way the phone's held.</summary>
    private Vector3 SelfieHoldWorld(Vector3 cameraWay) {
        var bodyTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, myBodyYaw);
        return Vector3.Transform(SelfieHoldWay(Vector3.Transform(cameraWay, Quaternion.Inverse(bodyTurn))), bodyTurn);
    }

    /// <summary>The same while it's aimed; null: the phone's held the camera's own way.</summary>
    internal Vector3? SelfieAimedWay(Vector3 cameraWay) => SelfieAimed && myBodyYawKnown ? SelfieHoldWorld(cameraWay) : null;

    private float myBodyYaw;
    private bool myBodyYawKnown, selfieTurnStarted;
    private float selfieRound;   // (the camera's way round you, - or + past half a turn: which side it came round)

    private unsafe Vector3 SelfieUi(GameObjectStruct* me, Quaternion toModel, bool still, float dt) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        keys.Claim(config.PhoneAimKey);   // (in Selfie: the aim key's own - the other keys on it off)
        var aimDown = !mouseOwner.BlocksGrab && (controls.StickHeld || config.PhoneAimKey != 0 && keys.Capturing == 0 && keys.Down(config.PhoneAimKey));
        if(!selfieStarted) StartSelfie(aimDown);
        SelfieAimKey(camera, aimDown);
        phoneCamera.LimitSelfiePitch(camera, selfieAiming, selfieAimHoldPitch, selfieAimPitch);
        var io = ImGui.GetIO();
        // (the wheel zooms the phone's view now - ZoomPhone - not the arm)
        if(camera != null && myBodyYawKnown && CameraOrbit(out var worldWay, out _)) FollowSelfieTurn(camera, worldWay);
        FinishSelfieReturn();
        var way = SafeNormal(Vector3.Transform(GameCameraWay, toModel), Vector3.UnitZ);
        var held = SelfieHoldWay(way);
        return myArmKnown ? myLiveOffset : SelfieHold + held * SelfieReachAt(held);
    }

    private void StartSelfie(bool aimDown) {
        selfieStarted = true; selfieFar = 1; selfieTurnStarted = false; selfieRound = 0;
        selfieAiming = selfieAimReturning = false; selfieAimYaw = selfieAimPitch = 0;   // (each selfie starts on your face)
        selfieAimKeyWas = aimDown;   // (the key already held as it opens - Shift for something else: not a press)
    }

    private unsafe void SelfieAimKey(Camera* camera, bool aimDown) {
        // the aim key: pressed - the phone's way out frozen where it's held now; let go - the view kept as turned (a quick
        // tap, the view not turned: the view swings back onto your face, the phone where it is)
        var aimPressed = aimDown && !selfieAimKeyWas;
        selfieAimKeyWas = aimDown;
        if(aimPressed && selfieAimReturning) {
            // (pressed again while it swings back: aiming on from there, the phone still where it was held)
            selfieAimReturning = false;
            selfieAimPressedAt = DateTime.UtcNow;
            selfieAimYawAtPress = selfieAimYaw; selfieAimPitchAtPress = selfieAimPitch;
            selfieAimOtherKey = false;
        } else if(aimPressed && !selfieAiming && myBodyYawKnown && CameraOrbit(out var aimWay, out _)) {
            var bodyWay = Vector3.Transform(aimWay, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -myBodyYaw));
            var hold = SelfieHoldWay(bodyWay);   // (while not aiming yet: the way it's held now)
            selfieAimHoldYaw = MathF.Atan2(hold.X, hold.Z);
            selfieAimHoldPitch = MathF.Asin(Math.Clamp(hold.Y, -1, 1));
            selfieAimPressedAt = DateTime.UtcNow;
            // (the aim as it is from here on - the camera's way less the hold: a hold kept in reach doesn't read as a turn)
            selfieAimYawAtPress = WrapPi(MathF.Atan2(bodyWay.X, bodyWay.Z) - selfieAimHoldYaw);
            selfieAimPitchAtPress = MathF.Asin(Math.Clamp(bodyWay.Y, -1, 1)) - selfieAimHoldPitch;
            selfieAimOtherKey = false;
            selfieAiming = true;
        } else if(aimDown && selfieAiming && !selfieAimReturning && !selfieAimOtherKey) {
            // (another key pressed with it - Shift + 1 on a hotbar: letting go isn't a tap)
            var ownKey = SplitCombo(config.PhoneAimKey).Key;
            foreach(var key in Services.Keys.GetValidVirtualKeys())
                if(key != ownKey && ModFlag(key) == 0 && !MouseKey(key) && Services.Keys[key]) { selfieAimOtherKey = true; break; }
        } else if(!aimDown && selfieAiming && !selfieAimReturning) ReleaseSelfieAim(camera);
    }

    private unsafe void ReleaseSelfieAim(Camera* camera) {
        var tap = !selfieAimOtherKey && (DateTime.UtcNow - selfieAimPressedAt).TotalSeconds < 0.3 &&
            MathF.Abs(WrapPi(selfieAimYaw - selfieAimYawAtPress)) < 0.02f && MathF.Abs(selfieAimPitch - selfieAimPitchAtPress) < 0.02f;
        if(!tap || MathF.Abs(selfieAimYaw) < 0.01f && MathF.Abs(selfieAimPitch) < 0.01f) {
            // (let go - or tapped already on your face: as the return ends, less than that is none)
            selfieAiming = false;
            if(tap) selfieAimYaw = selfieAimPitch = 0;
        } else {
            // tapped: the phone kept where it's held, the camera turned back by the aim (DirV is minus the height turn) -
            // it ends once the camera's there (below)
            selfieAimReturning = true;
            selfieAimReturnAt = DateTime.UtcNow;
            phoneCamera.TurnBackToFace(camera, selfieAimYaw, selfieAimPitch);
        }
    }

    private unsafe void FollowSelfieTurn(Camera* camera, Vector3 worldWay) {
        var orbitYaw = MathF.Atan2(worldWay.X, worldWay.Z);
        if(selfieTurnStarted) {
            var bodyTurned = phoneCamera.TurnWithBody(camera, myBodyYaw, orbitYaw);
            LimitSelfieYaw(camera, orbitYaw, bodyTurned);
        }
        // (aiming: the view's turn off the way the phone's held - from the camera as it is, as the camera's hook and the
        // arm read it: let go, nothing jumps. Kept to the stops - read before this frame's clamp, it can be a little past)
        if(selfieAiming) {
            selfieAimYaw = Math.Clamp(WrapPi(orbitYaw - myBodyYaw - selfieAimHoldYaw), -PhoneCamera.SelfieAimMost, PhoneCamera.SelfieAimMost);
            selfieAimPitch = Math.Clamp(MathF.Asin(Math.Clamp(worldWay.Y, -1, 1)) - selfieAimHoldPitch,
                MathF.Max(-PhoneCamera.SelfieAimMost, -PhoneCamera.CameraPitchMost - selfieAimHoldPitch), MathF.Min(PhoneCamera.SelfieAimMost, PhoneCamera.CameraPitchMost - selfieAimHoldPitch));
        }
        phoneCamera.RememberSelfieTurn(camera, myBodyYaw, orbitYaw);
        selfieTurnStarted = true;
    }

    private unsafe void LimitSelfieYaw(Camera* camera, float orbitYaw, float bodyTurned) {
        // left / right: kept so far round each side of your face (from the way your body faces)
        // (on from last frame's: past straight behind you it's still the side it came round)
        var round = selfieRound += WrapPi(orbitYaw + bodyTurned - myBodyYaw - selfieRound);
        if(!SelfieAimed) {
            // (+: round to your left - the phone hand's side; in the right hand: the limits swapped too)
            var kept = config.PhoneRightHand ? Math.Clamp(round, -SelfieMostLeft, SelfieMostRight) : Math.Clamp(round, -SelfieMostRight, SelfieMostLeft);
            selfieRound = kept;
            phoneCamera.KeepInReach(camera, round, kept);
        } else {
            // (aiming: so far either side of the way it's held; aimed: the usual, turned by the aim - kept from their
            // middle, so a limit past half a turn doesn't wrap the wrong way)
            var (lo, hi) = selfieAiming ? (selfieAimHoldYaw - PhoneCamera.SelfieAimMost, selfieAimHoldYaw + PhoneCamera.SelfieAimMost)
                : config.PhoneRightHand ? (-SelfieMostLeft + selfieAimYaw, SelfieMostRight + selfieAimYaw) : (-SelfieMostRight + selfieAimYaw, SelfieMostLeft + selfieAimYaw);
            var middle = (lo + hi) / 2;
            var rel = WrapPi(round - middle);
            var relKept = Math.Clamp(rel, lo - middle, hi - middle);
            phoneCamera.KeepInReach(camera, rel, relKept);
        }
    }

    private void FinishSelfieReturn() {
        // (tapped: done once the camera's back on your face - or after half a second, whatever it got to: within a couple of
        // degrees that's on your face, further off it's kept as an aim - nothing jumps)
        if(selfieAimReturning && (MathF.Abs(selfieAimYaw) < 0.01f && MathF.Abs(selfieAimPitch) < 0.01f || (DateTime.UtcNow - selfieAimReturnAt).TotalSeconds >= 0.5)) {
            selfieAiming = selfieAimReturning = false;
            if(MathF.Abs(selfieAimYaw) < 2f * MathF.PI / 180 && MathF.Abs(selfieAimPitch) < 2f * MathF.PI / 180) selfieAimYaw = selfieAimPitch = 0;
        }
    }

    private void EndSelfieCamera() {
        keys.Claim(0);
        if(!selfieStarted) return;
        selfieStarted = false;
        selfieAiming = selfieAimReturning = false;
        selfieAimYaw = selfieAimPitch = 0;
        phoneCamera.RestoreSelfieLimits();
    }

    /// <summary>Added to your state: your phone out, where it is (from your head), its look.</summary>
    internal string State() {
        if(!IsOut) return string.Empty;
        // After a selfie, Me keeps the last pose shown to pairs.
        var selfie = phoneCam == 0 && myArmKnown && float.IsFinite(myLiveOffset.X);
        // (from a selfie: held as "Others see" sets it - your own selfie screen keeps Selfie's)
        var me = selfie ? SeenSpot(myLiveOffset) : Filming || phoneCam == 0 ? phoneOffset :
            ForRemote ? SpotOf(config.PhoneRemote) : MeFromSelfie ? SeenSpot(lastSelfieOffset!.Value) : MeSpot;
        var holding = phoneCam == 0 || MeFromSelfie ? config.PhoneSeen : MyPose;
        // (and how "Me" holds it - the arm, hand, fingers, head - and the phone's size: pairs pose you as you set it)
        // (only what differs from that set's defaults - pairs have the defaults themselves: as it comes, nothing's sent)
        var seen = phoneCam == 0 || MeFromSelfie;
        var (now, stamp) = phoneSaid.Of(new(me, SelfieStickOn ? myStickVec : null, SelfieStickOn ? myStickSwing : StickSwingUsual,
            (seen || Filming) && !ForRemote && myPhoneFaces is { } f && float.IsFinite(f.X + f.Y + f.Z) ? f : null), Clock);
        var s = now.At;
        var values = holding.ToSync();
        var defaults = (seen ? PhonePose.WireSeen() : PhonePose.WireMe()).ToSync();
        var diff = new System.Text.StringBuilder();
        for(var i = 0; i < values.Length; i++)
            if(MathF.Abs(values[i] - defaults[i]) > 1e-4f)
                diff.Append(diff.Length > 0 ? "," : string.Empty).Append(i).Append(',').Append(values[i].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        var text = new System.Text.StringBuilder(FormattableString.Invariant($",\"ph\":[{s.X:0.###},{s.Y:0.###},{s.Z:0.###}],\"pht\":{stamp % 1e6:0.###},\"phk\":\"{Look}\""));
        if(ForRemote) {
            // (the toy remote's hold: sent whole - a pair's plugin takes a whole set as it comes)
            text.Append(",\"phm\":[");
            var all = config.PhoneRemote.ToSync();
            for(var i = 0; i < all.Length; i++) text.Append(i > 0 ? "," : string.Empty).Append(all[i].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            text.Append(']');
        } else {
            if(seen) text.Append(",\"phw\":1");
            // (a selfie's is from the way you face, not your lean; the rest goes with the chest)
            if(seen && (phoneCam != 0 || config.PhoneFlipCamera)) text.Append(",\"phb\":1");
            if(diff.Length > 0) text.Append(",\"phd\":[").Append(diff).Append(']');
        }
        if(Filming) text.Append(",\"phr\":1");   // (filming with it: the head and eyes on its screen)
        if(MathF.Abs(config.PhoneSize - 1) > 1e-4f) text.Append(FormattableString.Invariant($",\"phz\":{config.PhoneSize:0.###}"));
        if(config.PhoneRightHand) text.Append(",\"phs\":1");
        if(now.Stick is { } st) text.Append(FormattableString.Invariant($",\"phx\":[{st.X:0.###},{st.Y:0.###},{st.Z:0.###}],\"phy\":{now.Swing:0.###}"));
        if(now.Faces is { } faces) text.Append(FormattableString.Invariant($",\"phf\":[{faces.X:0.###},{faces.Y:0.###},{faces.Z:0.###}]"));
        return text.ToString();
    }

    /// <summary>How a pair's hold is drawn now: eased toward how they say they hold it.</summary>
    internal PhonePose? RemoteHeldShown(nint actor) =>
        RemoteFor(actor) is { Phone.PhoneHeld: { } held } r ? r.Phone.PhoneHeldShown is { } shown ? PhonePose.FromSync(shown, held) : held : null;

    /// <summary>The phone's size in this one's hand: a pair's as they set it (if their plugin says), else yours.</summary>
    internal float SizeOf(nint holder) =>
        SelfActor() is { } me && me.Address == holder ? config.PhoneSize : RemoteFor(holder) is { } r && float.IsFinite(r.Phone.PhoneSize) ? r.Phone.PhoneSize : config.PhoneSize;

    internal void Receive(RemotePlayer remote, System.Text.Json.JsonElement d) {
        var wasUp = remote.Phone.PhoneUp;
        remote.Phone.PhoneUp = false;
        if(!wasUp) remote.Phone.PhoneGlide.Clear();
        if(!d.TryGetProperty("ph", out var a) || a.ValueKind != System.Text.Json.JsonValueKind.Array || a.GetArrayLength() != 3) return;
        if(!a[0].NumSingle(out var x) || !a[1].NumSingle(out var y) || !a[2].NumSingle(out var z)) return;
        if(!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return;
        var spot = Vector3.Clamp(new Vector3(x, y, z), new Vector3(-1.6f), new Vector3(1.6f));   // (a selfie's at arm's length)
        var look = d.TryGetProperty("phk", out var k) && k.ValueKind == System.Text.Json.JsonValueKind.String ? k.GetString() ?? string.Empty : string.Empty;
        // how they hold it: the set's defaults ("Me", or "Others see" from a selfie) with what they changed on top. (An
        // older plugin sends the whole set: taken as it is)
        var seen = Int(d, "phw", 0) == 1;
        var baseSet = seen ? PhonePose.WireSeen() : PhonePose.WireMe();
        if(d.TryGetProperty("phm", out var held) && held.ValueKind == System.Text.Json.JsonValueKind.Array && held.GetArrayLength() <= 64) {
            var values = new float[held.GetArrayLength()];
            var i = 0;
            foreach(var e in held.EnumerateArray()) values[i++] = e.NumSingle(out var f) ? f : float.NaN;
            remote.Phone.PhoneHeld = PhonePose.FromSync(values, baseSet);   // (a slot missing: as it comes - not as you have yours)
        } else if(!d.TryGetProperty("phd", out _)) {
            // An unmodified legacy preset can use the updated portrait grip.
            remote.Phone.PhoneHeld = seen ? PhonePose.SeenDefault() : PhonePose.MeDefault();
        } else {
            var values = baseSet.ToSync();
            if(d.TryGetProperty("phd", out var diff) && diff.ValueKind == System.Text.Json.JsonValueKind.Array && diff.GetArrayLength() <= 128) {
                var at = -1;
                foreach(var e in diff.EnumerateArray()) {
                    if(at < 0) { at = e.NumInt32(out var slot) && slot >= 0 && slot < values.Length ? slot : int.MaxValue; continue; }
                    if(at != int.MaxValue && e.NumSingle(out var v) && float.IsFinite(v)) values[at] = v;
                    at = -1;
                }
            }
            remote.Phone.PhoneHeld = PhonePose.FromSync(values, baseSet);
        }
        remote.Phone.PhoneHand = Int(d, "phs", 0) == 1 ? 1 : 0;
        Vector3? stick = d.TryGetProperty("phx", out var sx) && sx.ValueKind == System.Text.Json.JsonValueKind.Array && sx.GetArrayLength() == 3 &&
            sx[0].NumSingle(out var sx0) && sx[1].NumSingle(out var sx1) && sx[2].NumSingle(out var sx2) &&
            float.IsFinite(sx0) && float.IsFinite(sx1) && float.IsFinite(sx2)
            ? Vector3.Clamp(new Vector3(sx0, sx1, sx2), new Vector3(-1.6f), new Vector3(1.6f)) : null;
        var elbow = d.TryGetProperty("phy", out var sw) && sw.NumSingle(out var swung) && float.IsFinite(swung) ? Math.Clamp(swung, -2f, 2.5f) : StickSwingUsual;
        Vector3? faces = d.TryGetProperty("phf", out var pf) && pf.ValueKind == System.Text.Json.JsonValueKind.Array && pf.GetArrayLength() == 3 &&
            pf[0].NumSingle(out var pf0) && pf[1].NumSingle(out var pf1) && pf[2].NumSingle(out var pf2) &&
            float.IsFinite(pf0) && float.IsFinite(pf1) && float.IsFinite(pf2)
            ? Vector3.Clamp(new Vector3(pf0, pf1, pf2), new Vector3(-1), new Vector3(1)) : null;
        remote.Phone.PhoneGlide.Say(new(spot, stick, elbow, faces), Clock, d.TryGetProperty("pht", out var pt) && pt.NumDouble(out var stamp) ? stamp : double.NaN);
        remote.Phone.PhoneFilming = Int(d, "phr", 0) == 1;
        remote.Phone.PhoneLevel = remote.Phone.PhoneFilming || seen && Int(d, "phb", 0) != 1;
        remote.Phone.PhoneSize = d.TryGetProperty("phz", out var z2) && z2.NumSingle(out var size) && float.IsFinite(size) ? Math.Clamp(size, 0.4f, 3f) : 1f;   // (not said: as it comes)
        remote.Phone.PhoneLook = TypePart(look) == PhoneType && HandlePart(look) is { } c ? LookKey(PhoneType, "silver", c) : LookKey(PhoneType, "silver", new Vector3(1f, 0.74545455f, 0.9884299f));
        remote.Phone.PhoneUp = true;
    }

    /// <summary>Space is the phone's: a photo as it's held.</summary>
    internal bool PhotoKeyOurs() {
        if(!IsOut || !config.Enabled || keys.Typing || keys.Capturing != 0 || fighting() || !GameInFront() || ModsDown() != 0) return false;
        if(keys.Binds(PhotoKey.Space)) return false;   // (a key of yours already)
        return true;
    }
    internal bool PhotoKeyMayKeep() => ledAnimation.SelfSwim() == 0 && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounted] && !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InFlight];

    /// <summary>Where the shot is on the screen ("Me": all of it).</summary>
    internal (Vector2 Min, Vector2 Max) ShotOnScreen() => phoneShape.OnScreen(phoneCam is not (0 or 1));

    // The bone update knows where the hand and lens actually got to.
    internal Vector3 Offset => phoneOffset;
    internal Vector3 Up => myPhoneUp;
    internal Vector3? Facing => myPhoneFaces;
    internal float Fov => phoneFovNow;
    internal float SelfieStretch => Math.Clamp(MyPose.ArmStretch * selfieFar, 0.3f, 1.05f);

    internal void InHand((Vector3 At, Quaternion Turn)? hand, bool up) {
        myPhoneKnown = hand != null && up;
        if(hand is { } mine) myPhoneAt = mine.At;
    }

    internal void NoteChest(Vector3 up) => myChestUp = up;
    internal void NoteArm(Vector3 shoulder, float reach) {
        myShoulderAt = shoulder;
        myArmReach = reach;
        myArmKnown = true;
    }

    internal void NoteOffset(Vector3 offset, bool isSelf) {
        myLiveOffset = offset;
        if(isSelf) lastSelfieOffset = myLiveOffset;
    }

    internal void NoteFace(Vector3 at, float scale, Quaternion yawHeading, Quaternion rootTurn, bool inCarry) {
        myFaceAt = at;
        myBodyScale = scale;
        // (which way the body faces in the world - the character's turn and the animation's: the selfie camera turns with it)
        var facing = Vector3.Transform(Vector3.Transform(Vector3.UnitZ, yawHeading), rootTurn);
        // (carried, carrying: the sway of the steps isn't the camera's)
        var yawNow = MathF.Atan2(facing.X, facing.Z);
        myBodyYaw = inCarry && myBodyYawKnown ? WrapPi(myBodyYaw + WrapPi(yawNow - myBodyYaw) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 5))) : yawNow;
        myBodyYawKnown = true;
    }

    internal void FaceScreen(Vector3 facing) => myPhoneFaces = facing;
    internal void TipScreen(Vector3 up) => myPhoneUp = up;
}

internal sealed partial class PhoneBodies {
    private readonly Dictionary<nint, PhoneHolder> holders = ByAddress.Map<PhoneHolder>();

    // (the arm is spoken for even at zero, when the phone first comes out)
    internal bool InPhonePose(nint who) => holders.ContainsKey(who);
    internal float? Weight(nint who) => holders.TryGetValue(who, out var holder) ? holder.Whole.At : null;
    internal Dictionary<nint, PhoneHolder>.KeyCollection Holders => holders.Keys;
    internal PhoneHolder Want(nint who) {
        if(holders.TryGetValue(who, out var holder)) return holder;
        // Looking at our camera when they take theirs out: ease from that turn, even if they're posed late.
        return holders[who] = new() { Face = crowdFaces.Remove(who, out var face) ? face : null };
    }

    // Even a quick pickup starts a new grip. A kiss or a carry may have begun while the phone was away.
    internal void Forget(nint who) => holders.Remove(who);
}

internal sealed partial class PhonePoser(Settings config, Phone phone, PhoneCamera phoneCamera, PhoneShape phoneShape, PhoneBodies phoneBodies,
    Scene scene, Holds handHolds, HandPoser handPoser, PlacedHands placedHands, LeashArms leashArms, SkinNow skinNow, PropModels propModels,
    Crouching crouching, Kissing kissing, Stances stances, Tits tits, Oral oral, Faces faces, Dictionary<string, RemotePlayer> remotes,
    Func<nint, RemotePlayer?> RemoteFor, LiveHands liveHands, HandFrame handFrame) {
    private const float PhoneThick = 0.0095f, PhoneSkinGap = 0.004f;
    private const float PhoneLensUp = .066f;   // (the lens in the phone's screen: this far up from its middle)
    private Vector4? ownArmMove;               // (yours in your own shot: moved this much off where it really is - solved / as shown)
    private Vector4 ownArmShown;
    private int ownArmTurn;
    private long ownArmAt;

    // ------------------------------------------------------------------ the arm and the phone (bone update)

    // (each phone as put in its hand this frame - whoever's posed after that (carried: Carry.cs) takes it along)
    private readonly Dictionary<nint, (nint Phone, Vector3 At, Quaternion Turn)> phonePlaced = new();

    private readonly List<(nint Who, Vector3 Offset, string Look, bool Show)> phonesWanted = new();

    private (nint Who, Vector3 Offset, string Look, bool Show) WantedPhone(nint who) {
        foreach(var item in phonesWanted) if(item.Who == who) return item;
        return default;
    }

    internal (nint Phone, Vector3 At, Quaternion Turn)? Placed(nint who) => phonePlaced.TryGetValue(who, out var placed) ? placed : null;

    /// <summary>(The toy remote's buttons on its screen) yours where your hand has it this frame. Null: it hasn't, or it isn't out to be looked at.</summary>
    internal (Vector3 At, Quaternion Turn, float Size)? RemoteAt() => phone.IsOut && phone.Mode == 2 && !GameGui.GameUiHidden && SelfActor() is { } me && Placed(me.Address) is { } placed && Root(me.Address, out _, out _, out var scale)
        ? (placed.At, placed.Turn, Math.Clamp(phone.SizeOf(me.Address), 0.4f, 3f) * scale.Y) : null;

    /// <summary>Every frame, after the leashes: the phones up - the arm holding it, the phone in the hand, the head
    /// turned to look at it (selfie: at the camera - it's where the phone is).</summary>
    internal void ApplyPhones(HeldStandIns held) {
        phonePlaced.Clear();
        stickEnds.Clear();
        phonesWanted.Clear();
        if(SelfActor() is { } self && phone.IsOut) phonesWanted.Add((self.Address, phone.Offset, phone.Look, phone.Mode == 2));
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Phone.PhoneUp && ObjectAlive(remote.Owner)) {
                // (played back between the spots they say, all of it together - PhoneGlide.cs)
                if(remote.Phone.PhoneGlide.Now(Phone.Clock) is not { } glide) continue;
                var dtNow = Math.Clamp(lastDt, 0, 0.1f);
                (remote.Phone.PhoneOffsetShown, remote.Phone.PhoneStick, remote.Phone.PhoneStickSwing, remote.Phone.PhoneFaces) = (glide.At, glide.Stick, glide.Swing, glide.Faces);
                remote.Phone.PhoneLevelShown += ((remote.Phone.PhoneLevel ? 1 : 0) - remote.Phone.PhoneLevelShown) * (1 - MathF.Exp(-dtNow * 8));
                // (how they hold it: eased too - a mode change, a setting moved: no snap)
                if(remote.Phone.PhoneHeld is { } heldTo) {
                    var to = heldTo.ToSync();
                    if(remote.Phone.PhoneHeldShown is not { } shownHold || shownHold.Length != to.Length) remote.Phone.PhoneHeldShown = to;
                    else {
                        var k = 1 - MathF.Exp(-dtNow * 8);
                        for(var i = 0; i < to.Length; i++) shownHold[i] += (to[i] - shownHold[i]) * k;
                    }
                } else remote.Phone.PhoneHeldShown = null;
                phonesWanted.Add((remote.Owner, remote.Phone.PhoneOffsetShown, remote.Phone.PhoneLook, true));
            }
        foreach(var (who, _, _, _) in phonesWanted) phoneBodies.Want(who);
        using var lent1 = Spare.List(out List<nint> recorded);
        phonesLate.Clear();
        using var lent2 = Spare.List(phoneBodies.Holders, out var now2);
        foreach(var who in now2) {
            if(!ObjectAlive(who) || !PhoneLate(who)) { ApplyPhone(who, recorded, held); continue; }
            // (a kiss or a DPS moves them yet this frame: after it - what they hold not taken for left lying about)
            phonesLate.Add(who);
            if(WantedPhone(who) is not { Who: not 0 } late) continue;
            if(propModels.Of(who, StickSlot) is var rod and not 0 && phone.StickVecOf(who) != null) held.Add(rod);
            if(late.Show && propModels.Of(who, PhoneSlot) is var model and not 0) held.Add(model);
        }
        RecordPhones(recorded);
        held.Done(HeldStandIns.Whose.Phones);
    }

    /// <summary>(After the kisses, their legs and the mouths' DPS) the phones of those they moved.</summary>
    internal void ApplyPhonesLate() {
        if(phonesLate.Count == 0) return;
        using var lent3 = Spare.List(out List<nint> recorded);
        foreach(var who in phonesLate) ApplyPhone(who, recorded, null);   // (what they hold was noted before the kisses)
        phonesLate.Clear();
        RecordPhones(recorded);
    }

    /// <summary>The arms as we leave them: what Customize+ does to them after is measured next frame, and undone.</summary>
    private void RecordPhones(List<nint> recorded) {
        foreach(var who in recorded) { RecordPre(who); Follow(who); }
    }

    private unsafe void ApplyPhone(nint who, List<nint> recorded, HeldStandIns? held) {
        var item = WantedPhone(who);
        var up = item.Who != 0;
        var arm = phoneBodies.Want(who);
        PhoneArmStep(arm, phone.SideOf(who), up, lastDt);
        var w = arm.Whole.At;
        if(!ObjectAlive(who)) { phoneBodies.Forget(who); return; }
        var offset = up ? item.Offset : arm.Offset ?? phone.MeSpot;
        // (yours, selfie: worked out here from the camera as it is this very frame - not last frame's)
        var live = up && phone.Mode == 0 && GameCameraKnown && SelfActor() is { } liveSelf && liveSelf.Address == who;
        (Vector3 At, Quaternion Turn)? hand;
        try { hand = PoseArmWithPhone(who, offset, arm, w <= 0 && !up, live); }
        finally { armPose.Release(); }
        if(SelfActor() is { } meNow && meNow.Address == who) phone.InHand(hand, up);
        if(w <= 0 && !up) { phoneBodies.Forget(who); return; }
        recorded.Add(who);
        // (it's changed hands: passed over)
        if(hand is { } now && Root(who, out var bodyAt, out var bodyTurn, out _)) {
            var undo = Quaternion.Inverse(bodyTurn);
            var own = PhonePassed(arm, (Vector3.Transform(now.At - bodyAt, undo), Quaternion.Normalize(undo * now.Turn)));
            arm.Phone = own;
            if(arm.OldPhone != null) hand = (bodyAt + Vector3.Transform(own.At, bodyTurn), Quaternion.Normalize(bodyTurn * own.Turn));
        }
        if(up && hand is { } grip && stickEnds.TryGetValue(who, out var stick)) {
            // (on a stick: the stick from the fist to its far end - yours through the phone's camera too - and the
            // phone, where it's shown, on that end)
            if(arm.StickLook is not { } look || look.Phone != item.Look)
                arm.StickLook = look = (item.Look, StickLookOf(item.Look));
            propModels.Want(who, StickSlot, look.Stick);
            var rod = propModels.Of(who, StickSlot);
            if(rod != 0 && PlaceStick(rod, who, grip.At, stick.End)) held?.Add(rod);
            if(!item.Show) return;
            propModels.Want(who, PhoneSlot, item.Look);
            var onStick = propModels.Of(who, PhoneSlot);
            if(onStick != 0) PlaceHeldPhone(onStick, who, stick.PhoneAt, stick.PhoneTurn, held);
            return;
        }
        if(!up || !item.Show) return;   // (yours in Selfie / Back: the camera's on it - no phone made at all, none left lying about)
        // the phone itself: on its stand-in's first bone, in the hand
        propModels.Want(who, PhoneSlot, item.Look);
        var model = propModels.Of(who, PhoneSlot);
        if(model == 0 || hand is not { } h) return;
        PlaceHeldPhone(model, who, h.At, h.Turn, held);
    }

    // the hand round the phone: the fingers along its back (a little bent, the tips over its edge), the thumb on its
    // side - each joint's way in the hand's frame (fingers, out of the palm, across)
    private static readonly (string Joint, string Next, Vector3 Way)[] PhoneJoints = {
        ("j_hito_a", "j_hito_b", new(0.985f, 0.17f, 0.02f)), ("j_hito_b", "iv_hito_c", new(0.90f, 0.43f, 0.02f)),
        ("j_naka_a", "j_naka_b", new(0.985f, 0.17f, 0f)), ("j_naka_b", "iv_naka_c", new(0.90f, 0.43f, 0f)),
        ("j_kusu_a", "j_kusu_b", new(0.98f, 0.19f, -0.04f)), ("j_kusu_b", "iv_kusu_c", new(0.88f, 0.47f, -0.04f)),
        ("j_ko_a", "j_ko_b", new(0.97f, 0.22f, -0.10f)), ("j_ko_b", "iv_ko_c", new(0.86f, 0.50f, -0.08f)),
        ("j_oya_a", "j_oya_b", new(0.70f, 0.68f, 0.15f)), ("j_oya_b", "iv_oya_c", new(0.60f, 0.78f, 0.10f)),
    };

    /// <summary>The phone grip's joints, bent as set (0: straight, 1: as made).</summary>
    private (string Joint, string Next, Vector3 Way)[] PhoneGrip(PhonePose p) {
        var grip = armPose.Grip;
        for(var i = 0; i < grip.Length; i++) {
            var (joint, next, way) = PhoneJoints[i];
            var bend = joint.StartsWith("j_oya") ? p.ThumbBend : p.FingerBend;
            var bent = Vector3.Lerp(Vector3.UnitX, way, Math.Clamp(bend, 0, 6));
            if(joint.StartsWith("j_oya")) bent.Z += p.ThumbAcross;
            grip[i] = (joint, next, SafeNormal(bent, way));
        }
        return grip;
    }

    // Both stock (A/B) and extended (A/B/C) finger rigs. Keep the four pads
    // against the back, curl the ends around the edge and oppose the thumb.
    private static readonly float[] PortraitFingers = MakePortraitFingers();
    private static float[] MakePortraitFingers() {
        var result = new float[84];
        void Set(int i, Vector3 direction, Vector3 across) {
            direction = Vector3.Normalize(direction);
            across = Vector3.Normalize(across - direction * Vector3.Dot(direction, across));
            int j = i * 6;
            result[j] = direction.X; result[j+1] = direction.Y; result[j+2] = direction.Z;
            result[j+3] = across.X; result[j+4] = across.Y; result[j+5] = across.Z;
        }
        // Oppose the case at its edge, then run up the bezel. The case is
        // rolled relative to the fingers, so up includes a thumb-side offset.
        Set(0, new(.51f,.72f,-.47f), new(-.55f,-.14f,-.83f));
        Set(1, new(.75f,.23f,-.62f), new(-.60f,-.14f,-.78f));
        for(int i = 0; i < 4; i++) {
            int j = 2 + i * 3;
            float spread = .045f * (i - 1);
            // (the second joint well round the case's edge - on hands with two joints to a finger it's the last one:
            // left nearly straight, the fingers stuck out flat past the edge)
            Set(j, new(1, .24f + i*.02f, spread), -Vector3.UnitZ);
            Set(j+1, new(.62f, .78f + i*.05f, spread), -Vector3.UnitZ);
            Set(j+2, new(.21f, .98f, spread), -Vector3.UnitZ);
        }
        return result;
    }

    // The grip needs the forearm's direction before the arm is actually posed.
    private static Vector3 StickForearm(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 goal, Vector3 reachWay, Vector3 pole) {
        // Right at the shoulder the stick gives the line of reach. Keep it through the last millimetre of the fold.
        if(Vector3.DistanceSquared(goal, shoulder) <= 1e-10f) goal = shoulder + reachWay * .001f;
        if(!TwoBone.Toward(shoulder, elbow, wrist, goal, pole, out var upper, out _, out var lower)) return reachWay;
        return SafeNormal(Vector3.Transform(Vector3.Transform(wrist - elbow, upper), lower), reachWay);
    }

    // One arm at a time. The holder keeps its motion from one frame to the next.
    private readonly ArmPose armPose = new();

    private sealed unsafe class ArmPose {
        public nint Actor;
        public PhoneHolder Rising = null!;
        public bool LiveSelfie;
        public float Weight;
        public hkaPose* Pose;
        public Body Body = null!;
        public Vector3 RootAt, RootScale;
        public Quaternion RootTurn;
        public PhonePose Held = null!;
        public int PhoneSide, Upper, Fore, Hand;
        public string Side = null!;
        public int SpineIndex, ChestIndex, NeckIndex, HeadIndex, HipsIndex;
        public bool Filming, HipsFree, InCarry;
        public float HipsHad;
        public HashSet<int> Touched = new();
        public readonly Dictionary<int, hkQsTransformf> Starts = new(), BlendFrom = new();
        public readonly List<int> Trees = new();
        public readonly HashSet<int> ArmBones = new();
        public readonly List<(int Bone, (Vector3 At, Quaternion Turn, Vector3 Size) Pose)> SwitchLocal = new();

        // The body and the shot
        public Vector3 Head;
        public Quaternion YawHeading, ChestFull, Heading;
        public float Tilted, Outward;
        public bool IsSelf, FlipCamera;
        public Vector3 Spot, LookAt;
        public float Size, LookShareNow;
        public Vector3? StickTo;
        public bool Sticking;
        public float StickSwing;

        // The hand and its grip
        public Vector3 Face;
        public Vector3? Faces;
        public Vector3 Screen, Top, Across, StickPole, PalmAt, WristGoes;
        public float GripOut, GripAlong;
        public readonly (string Joint, string Next, Vector3 Way)[] Grip = new (string, string, Vector3)[PhoneJoints.Length];
        public readonly float[] Fingers = new float[PortraitFingers.Length], FingersTwo = new float[PortraitFingers.Length];
        public PhoneFit? Fit;
        public float FitScale;
        public Vector3 GripTop, GripPalm, GripThumb;
        public Vector3 Lateral, Ahead, ArmUp, Pole;
        public int Collar;

        public Vector3 WithHeading(Vector3 v) => Vector3.Transform(v, Heading);

        public Vector3 ScreenFrom(Vector3 at) {
            var toFace = SafeNormal(Face - at, -Vector3.UnitZ);
            if(Faces is not { } said || said.LengthSquared() < .01f) return toFace;
            var way = SafeNormal(WithHeading(said), toFace);
            var apart = MathF.Acos(Math.Clamp(Vector3.Dot(way, toFace), -1, 1));
            const float most = 60 * MathF.PI / 180;
            return apart > most ? TurnToward(toFace, way, most / apart, Vector3.UnitY) : way;
        }

        public void Release() {
            Actor = 0;
            Pose = null;
            Body = null!;
            Rising = null!;
            Held = null!;
            Side = null!;
            Fit = null;
        }
    }

    /// <summary>The left arm up holding the phone at <paramref name="offset"/> from the head (model space) - the screen
    /// toward the face - and the head (the neck, the chest a little) turned to look at it. Returns where the phone is in
    /// the hand (world) and its turn.</summary>
    private unsafe (Vector3 At, Quaternion Turn)? PoseArmWithPhone(nint actor, Vector3 offset, PhoneHolder rising, bool done, bool liveSelfie = false) {
        var work = StartPhoneArm(actor, rising, done, liveSelfie);
        if(work == null) return null;
        SetPhoneHeading(work);
        FindPhoneSpot(work, offset);
        TurnToPhone(work);
        AimPhoneHand(work);
        FitPhoneGrip(work);
        PlacePhoneArm(work);
        var result = PhoneInHand(work);
        FollowPhoneTurn(work);
        KeepArmOutOfShot(work);
        FinishPhoneArm(work);
        return result;
    }

    private unsafe ArmPose? StartPhoneArm(nint actor, PhoneHolder rising, bool done, bool liveSelfie) {
        var work = armPose;
        (work.Actor, work.Rising, work.LiveSelfie) = (actor, rising, liveSelfie);
        work.Weight = work.Rising.Whole.Share;
        work.Pose = Pose(work.Actor, out _, nameof(PoseArmWithPhone));
        var pose = work.Pose;
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out work.RootAt, out work.RootTurn, out work.RootScale, nameof(PoseArmWithPhone))) return null;
        work.Body = HandBody(actor);
        work.PhoneSide = phone.SideOf(actor);
        if(!done && ArmBonesOf(work.Body, pose, work.PhoneSide) == null) return null;
        var (body, phoneSide) = (work.Body, work.PhoneSide);
        var s = SideName[phoneSide];
        work.Side = s;
        work.Upper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", s));
        work.Fore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", s));
        work.Hand = BoneIndex(body, pose, Sided.Bone("j_te_", s));
        work.ChestIndex = BoneIndex(body, pose, "j_sebo_c");
        work.NeckIndex = BoneIndex(body, pose, "j_kubi");
        work.HeadIndex = BoneIndex(body, pose, "j_kao");
        if(work.Upper < 0 || work.Fore < 0 || work.Hand < 0 || work.HeadIndex < 0) return null;
        var upper = work.Upper;
        // (how it's held: yours - the mode's own set; a pair's - as "Me")
        work.Held = SelfActor() is { } poseSelf && poseSelf.Address == actor ? phone.MyPose : phone.RemoteHeldShown(actor) ?? config.PhoneMe;
        work.Touched.Clear();
        work.Starts.Clear();
        var trees = work.Trees;
        trees.Clear();
        trees.AddRange(Subtree(body, pose, upper));
        // (from the lower back up: the back turns toward a phone held far round to one side - below)
        work.SpineIndex = BoneIndex(body, pose, TwistJoints[0]);
        trees.AddRange(Subtree(body, pose, work.SpineIndex >= 0 ? work.SpineIndex : work.ChestIndex >= 0 ? work.ChestIndex : work.NeckIndex >= 0 ? work.NeckIndex : work.HeadIndex));
        // (the hips turn too, standing free - the legs with them; and back, once they're not)
        work.HipsIndex = BoneIndex(body, pose, "n_hara");
        work.Filming = SelfActor() is { } filmSelf && filmSelf.Address == actor ? phone.Filming : RemoteFor(actor)?.Phone.PhoneFilming == true;
        work.HipsFree = work.Held.Look && !work.Filming && work.HipsIndex >= 0 && phoneBodies.PhoneHipsFree(actor);
        work.HipsHad = rising.Hips;
        // (picked up: the hips are the carry's at once - no feet to keep on the ground)
        work.InCarry = InCarry(actor);
        if(work.InCarry && work.HipsHad != 0) {
            if(rising.Twist is { } twistAll) rising.Twist = twistAll - work.HipsHad;
            rising.Hips = work.HipsHad = 0;
        }
        if(work.HipsIndex >= 0 && (work.HipsFree || MathF.Abs(work.HipsHad) > .002f)) trees.AddRange(Subtree(body, pose, work.HipsIndex));
        foreach(var index in trees) {
            if(work.Starts.ContainsKey(index)) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            // (the body lowered or turned by the hands: the arm from where that has its shoulder)
            var start = handFrame.StartAfterHands(body, actor, index, *bone);
            *bone = start;
            work.Starts[index] = start;
        }
        if(done) {
            foreach(var index in work.Starts.Keys) if(!scene.Posed.Has(actor, index) && !Lowered(actor, index)) body.Last.Remove(index);
            return null;
        }
        // (the arm and hand from the skeleton's own rest, off the shoulder as animated - not the animation's twists: a sit
        // or a dance rolled the arm and wrist every which way under the pose)
        ResetToReference(body, pose, upper, work.Touched);
        if(!Read(pose, work.HeadIndex, out work.Head, out _)) return null;
        return work;
    }

    private unsafe void SetPhoneHeading(ArmPose work) {
        var pose = work.Pose;
        var (actor, body, chestIndex, rootTurn) = (work.Actor, work.Body, work.ChestIndex, work.RootTurn);
        // (where the body faces now - the chest's way round, as animated: a dance spins you, the phone goes round with you.
        // Everything below is set from it, not from the character's own facing)
        var yawHeading = Quaternion.Identity;
        var chestFull = Quaternion.Identity;
        var tilted = 0f;   // (how far from upright: 1 past 60 degrees over - then it's all held off the chest itself)
        if(chestIndex >= 0 && Read(pose, chestIndex, out _, out var chestTurn)) {
            chestFull = Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, chestIndex)));
            var chestForward = Vector3.Transform(Vector3.UnitZ, chestFull);
            // (lying, or carried: the way they'd face sat up - straight up or down says nothing of it)
            var chestUp = Vector3.Transform(Vector3.UnitY, chestFull);
            tilted = Math.Clamp((MathF.Acos(Math.Clamp(chestUp.Y, -1, 1)) * 180 / MathF.PI - 35) / 25, 0, 1);
            chestForward -= new Vector3(chestUp.X, 0, chestUp.Z) * (chestForward.Y * tilted);
            if(chestForward.X * chestForward.X + chestForward.Z * chestForward.Z > 0.05f)
                yawHeading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(chestForward.X, chestForward.Z));
        }
        // (the phone's held in the chest's frame - all of its turn: a flip takes the phone over with you. Yours in a selfie
        // goes where the camera is - so there only the chest's way round, unless the camera follows flips too)
        var isSelf = SelfActor() is { } selfNow && selfNow.Address == actor;
        var flipCamera = isSelf && work.LiveSelfie && phone.Mode == 0 && config.PhoneFlipCamera;
        var heading = work.LiveSelfie && !flipCamera ? tilted > 0 ? Quaternion.Slerp(yawHeading, chestFull, tilted) : yawHeading : chestFull;
        // (a pair's selfie, and filming: from the way they face too - their lean left out of it, unless they're lying down)
        var levelled = isSelf ? work.Filming ? 1 : 0 : RemoteFor(actor)?.Phone.PhoneLevelShown ?? 0;
        if(levelled > .001f) {
            heading = Quaternion.Slerp(chestFull, yawHeading, (1 - tilted) * levelled);
        }
        if(isSelf && work.Filming) {
            phone.Film(Quaternion.Normalize(rootTurn * heading), phoneBodies.PhoneFeetFree(actor), body, pose, rootTurn);
        }
        (work.YawHeading, work.ChestFull, work.Tilted, work.Heading) = (yawHeading, chestFull, tilted, heading);
        (work.IsSelf, work.FlipCamera) = (isSelf, flipCamera);
        if(isSelf) phone.NoteChest(Vector3.Transform(Vector3.Transform(Vector3.UnitY, chestFull), rootTurn));
    }

    private unsafe void FindPhoneSpot(ArmPose work, Vector3 offset) {
        var pose = work.Pose;
        var (actor, body, rising, phoneSide) = (work.Actor, work.Body, work.Rising, work.PhoneSide);
        var (upper, fore, hand) = (work.Upper, work.Fore, work.Hand);
        var (rootAt, rootTurn, rootScale) = (work.RootAt, work.RootTurn, work.RootScale);
        if(!work.LiveSelfie) offset = work.WithHeading(offset);
        var outward = phoneSide == 0 ? 1f : -1f;   // (model +X: the character's left)
        var stickVec = rising.Up ? phone.StickVecOf(actor) : rising.Stick;
        if(work.LiveSelfie) {
            // (yours: from the game camera's way this very frame - kept in the arm's reach, in the body's frame)
            var holdAt = work.WithHeading(phone.SelfieHold);
            if(phone.Mode == 0) {
                var way = Vector3.Transform(SafeNormal(Vector3.Transform(GameCameraWay, Quaternion.Inverse(rootTurn)), Vector3.UnitZ), Quaternion.Inverse(work.YawHeading));
                var keptOwn = phone.SelfieHoldWay(way);
                var kept = Vector3.Transform(keptOwn, work.YawHeading);
                // (the phone goes round as an arm does - round the shoulder, the arm stretched as set - and the camera on
                // it looks back at your face: so it's put where the camera's line out from your face meets the arm's reach)
                var faceAt = work.Head + holdAt;
                var along = phone.SelfieReach;
                if(phone.ArmReach(pose, body, upper, fore, hand, out var shoulderAt, out var armReach)) {
                    along = Math.Clamp(RayToBall(faceAt, kept, shoulderAt, armReach), 0.1f, 1.5f);
                    if(SelfActor() is { } armSelf && armSelf.Address == actor) {
                        phone.NoteArm(rootAt + Vector3.Transform(shoulderAt * rootScale, rootTurn), armReach * rootScale.Y);
                    }
                }
                offset = holdAt + kept * along;
                // (in the hand: right where the camera is - moved off the arm's line as set, framed to a side, brought
                // nearer: so "Me" and pairs see the phone held where the shot's taken from, as they do on the stick. No
                // further than the arm goes)
                if(stickVec == null && armReach > .05f && work.IsSelf && phoneCamera.OnPhone && CameraPosition(out var lensNow)) {
                    var gripLens = Vector3.Transform(lensNow - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                    var fromShoulder = gripLens - shoulderAt;
                    var gripMost = armReach / phone.SelfieStretch;
                    if(fromShoulder.Length() > gripMost) gripLens = shoulderAt + fromShoulder * (gripMost / fromShoulder.Length());
                    if(float.IsFinite(gripLens.X) && Vector3.Distance(gripLens, work.Head + offset) < .5f) offset = gripLens - work.Head;
                }
                if(stickVec != null && armReach > .05f) {
                    // (on a stick: the phone's out along that same line, past arm's reach - the hand's not on the line but
                    // low and out to its own side, the arm easy: where the whole arm sits best for the stick - StickArm.cs)
                    var armLong = armReach / phone.SelfieStretch;
                    // (all off the chest as it's turned toward the phone)
                    var turnedBy = rising.Twist ?? 0f;
                    var twistTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turnedBy);
                    var fromMiddle = new Vector3(shoulderAt.X - work.Head.X, 0, shoulderAt.Z - work.Head.Z);
                    var stickShoulder = shoulderAt - fromMiddle + Vector3.Transform(fromMiddle, twistTurn);
                    var stickOwn = work.Tilted > 0 ? Vector3.Transform(kept, Quaternion.Inverse(work.Heading)) : keptOwn;
                    var stickRound = MathF.Atan2(stickOwn.X, stickOwn.Z);
                    var round = ((work.Tilted > 0 ? stickRound : RoundFrom(rising.Round, stickRound)) - turnedBy) * outward;   // (+ on the hand's own side)
                    var (gripWay, swing) = StickArm(round, MathF.Asin(Math.Clamp(stickOwn.Y, -1, 1)), phone.StickReach);
                    if(work.IsSelf) phone.NoteSwing(swing);
                    gripWay.X *= outward;
                    var gripAt = stickShoulder + work.WithHeading(Vector3.Transform(gripWay, twistTurn)) * armLong;
                    var outside = work.WithHeading(new Vector3(outward, 0, 0));
                    offset = StickGrip(body, pose, gripAt, armLong / .46f, outside) - work.Head;
                    if(work.InCarry) offset = StickGripInCarry(actor, work.Head + offset, armLong / .46f, rootAt, rootTurn, rootScale, outside) - work.Head;
                }
                phone.NoteOffset(Vector3.Transform(offset, Quaternion.Inverse(work.Heading)), work.IsSelf);   // (in the body's frame)
            }
        }
        var spot = work.Head + offset;
        // what the head and eyes look at: the phone - yours in a selfie: the camera itself (wherever it's been moved off the phone)
        var lookAt = spot;
        if(work.LiveSelfie && phoneCamera.OnPhone && CameraPosition(out var lensAt))
            lookAt = Vector3.Transform(lensAt - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var size = Math.Clamp(phone.SizeOf(actor), 0.4f, 3f);
        // the selfie stick's far end: yours in a selfie - just under the lens, wherever that is; else where it's said to be
        // from the fist (the phone's on it: that's what's looked at)
        Vector3? stickTo = null;
        if(stickVec is { } stickSaid) {
            if(work.LiveSelfie && phoneCamera.OnPhone && phone.Mode == 0) {
                // (out of the shot: past the lens's edge on the side the hand's on - down, mostly - and a little behind
                // it, so the stick runs off the frame's edge and its end's never seen)
                var stickLens = lookAt;
                if(CameraOrbit(out var lensWay, out _)) {
                    var (_, lensUp) = PhoneAxes(-lensWay, work.FlipCamera ? phone.Up : Vector3.UnitY);
                    var toHand = Vector3.Transform(spot - lookAt, rootTurn);   // (the world's ways)
                    var inPlane = toHand - lensWay * Vector3.Dot(toHand, lensWay);
                    var edge = SafeNormal(SafeNormal(inPlane, -lensUp) - lensUp * .8f, -lensUp);
                    var under = MathF.Max(.13f, .26f * MathF.Tan(.5f * phone.Fov) * MathF.Max(1, phoneShape.Screen));
                    stickLens += Vector3.Transform(edge * under + lensWay * .12f, Quaternion.Inverse(rootTurn)) / rootScale;
                }
                stickTo = stickLens;
                if(work.IsSelf) phone.NoteStick(Vector3.Clamp(Vector3.Transform(stickTo.Value - spot, Quaternion.Inverse(work.Heading)), new Vector3(-1.6f), new Vector3(1.6f)));
            } else {
                stickTo = spot + work.WithHeading(stickSaid);
                lookAt = stickTo.Value + Vector3.UnitY * (.07f * size);
            }
            if(Vector3.Distance(stickTo.Value, spot) < .06f) stickTo = null;
        }
        var sticking = stickTo != null;
        var stickSwing = work.IsSelf ? phone.StickSwing : RemoteFor(actor)?.Phone.PhoneStickSwing ?? StickSwingUsual;
        if(stickTo is { } stickNow) {
            var bodyWay = Quaternion.Inverse(work.Heading);
            var (gripHeld, endHeld, swingHeld) = StickAtPace(rising, Vector3.Transform(spot - work.Head, bodyWay), Vector3.Transform(stickNow - spot, bodyWay), stickSwing);
            spot = work.Head + work.WithHeading(gripHeld);
            stickTo = spot + work.WithHeading(endHeld);
            stickSwing = swingHeld;
        }
        if(work.Filming) lookAt = spot - Vector3.UnitY * (.045f * size);   // (the screen's middle: the spot's its lens)
        var offHead = Quaternion.Inverse(work.Heading);
        if(rising.Up) (rising.Offset, rising.Stick, rising.Look) = (Vector3.Transform(spot - work.Head, offHead), stickTo is { } far ? Vector3.Transform(far - spot, offHead) : null, Vector3.Transform(lookAt - work.Head, offHead));
        else if(rising.Look is { } looked) lookAt = work.Head + work.WithHeading(looked);
        (work.Outward, work.Spot, work.LookAt, work.Size) = (outward, spot, lookAt, size);
        (work.StickTo, work.Sticking, work.StickSwing) = (stickTo, sticking, stickSwing);
    }

    private unsafe void TurnToPhone(ArmPose work) {
        var pose = work.Pose;
        var (actor, body, rising, phoneSide, p) = (work.Actor, work.Body, work.Rising, work.PhoneSide, work.Held);
        var (chestIndex, headIndex, touched) = (work.ChestIndex, work.HeadIndex, work.Touched);
        // the head turned to look at the phone - the chest a little, the neck some, the head the rest (first: the
        // shoulder moves with the chest, the arm reaches from there)
        work.LookShareNow = 1f;
        if(p.Look || work.Filming) {
            phoneBodies.NotePhoneTurn(actor);
            var (lookShare, backShare) = PhoneLookShare(actor, rising);   // (none of it while a kiss or a DPS has the head and back)
            work.LookShareNow = lookShare;
            backShare *= 1 - work.Tilted;
            var inverseRest = Quaternion.Inverse(RestTurn(pose, headIndex));
            Quaternion LookTurn(float share, float limit) {
                if(!Read(pose, headIndex, out var h, out var headTurn)) return Quaternion.Identity;
                var frame = Quaternion.Normalize(headTurn * inverseRest);
                return PhoneLookTurn(work.LookAt - h, frame, p, share, limit);
            }
            var trackingFrame = work.ChestFull;
            // (the other arm, as the hands posed it - holding something: the back and chest turned under it below would
            // take its hand off what it holds and its elbow round with them. Where its wrist and elbow are now is kept,
            // and the arm's reached back there after)
            var otherName = SideName[1 - phoneSide];
            var otherUpper = BoneIndex(body, pose, Sided.Bone("j_ude_a_", otherName));
            var otherFore = BoneIndex(body, pose, Sided.Bone("j_ude_b_", otherName));
            var otherHand = BoneIndex(body, pose, Sided.Bone("j_te_", otherName));
            Vector3 otherShoulderWas = default, otherElbowWas = default, otherWristWas = default;
            var otherTurnWas = Quaternion.Identity;
            var otherHeld = otherUpper >= 0 && otherFore >= 0 && otherHand >= 0 && scene.Posed.Has(actor, otherHand) &&
                Read(pose, otherUpper, out otherShoulderWas, out _) && Read(pose, otherFore, out otherElbowWas, out _) && Read(pose, otherHand, out otherWristWas, out otherTurnWas);
            // (what on yourself it holds, by where the hand is: by the head - the head; by the chest - the chest;
            // lower - the hips, they turn too)
            var otherAnchor = -1;
            Vector3 otherAnchorAt = default;
            var otherAnchorTurn = Quaternion.Identity;
            if(otherHeld && (work.IsSelf ? handHolds.ActingNow.Hands : RemoteFor(actor)?.Hands)?[1 - phoneSide] is { Releasing: false } otherHold && otherHold.Actor == actor) {
                if(Read(pose, headIndex, out var anchorHead, out var anchorHeadTurn) && Vector3.Distance(otherWristWas, anchorHead + Vector3.UnitY * .06f) < .26f) {
                    otherAnchor = headIndex; otherAnchorAt = anchorHead; otherAnchorTurn = anchorHeadTurn;
                } else if(chestIndex >= 0 && Read(pose, chestIndex, out var anchorChest, out var anchorChestTurn) && Vector3.Distance(otherWristWas, anchorChest) < .3f) {
                    otherAnchor = chestIndex; otherAnchorAt = anchorChest; otherAnchorTurn = anchorChestTurn;
                } else if(BoneIndex(body, pose, "j_kosi") is >= 0 and var pelvis && Read(pose, pelvis, out var anchorHips, out var anchorHipsTurn) && Vector3.Distance(otherWristWas, anchorHips) < .4f) {
                    otherAnchor = pelvis; otherAnchorAt = anchorHips; otherAnchorTurn = anchorHipsTurn;
                }
            }
            // the phone round to one side: the hips and the back turn toward it too, as a body does - so the neck, the head
            // and the arm haven't all of it to do (PhoneHeadSolver.cs: how much of each)
            if(work.SpineIndex >= 0 && chestIndex >= 0 && Read(pose, chestIndex, out var twistFrom, out _)) {
                var off = Vector3.Transform(work.LookAt - twistFrom, Quaternion.Inverse(work.YawHeading));
                var (wantHips, wantBack) = (0f, 0f);
                if(off.X * off.X + off.Z * off.Z > 0.0025f) {
                    rising.Round = RoundFrom(rising.Round, MathF.Atan2(off.X, off.Z));
                    (wantHips, wantBack) = PhoneHeadSolver.Body(rising.Round, work.HipsFree);
                    (wantHips, wantBack) = (wantHips * backShare, wantBack * backShare);
                }
                // (on the stick: with its arm, at the body's own pace)
                var turnShare = work.Sticking ? placedHands.tick60 ? 1 - MathF.Exp(-placedHands.tick60Dt * 5f) : 0 : 1 - MathF.Exp(-Math.Clamp(lastDt, 0f, 0.1f) * 5f);
                var hipsNow = work.HipsHad + (wantHips - work.HipsHad) * turnShare;
                var backHad = (rising.Twist ?? 0f) - work.HipsHad;
                var backNow = backHad + (wantBack - backHad) * turnShare;
                if(MathF.Abs(hipsNow) > .002f && (work.HipsIndex < 0 || !TurnHips(body, pose, work.HipsIndex, hipsNow, touched))) hipsNow = 0;
                var twistNow = hipsNow + backNow;   // (all of it: how far the chest's turned)
                rising.Twist = twistNow;
                rising.Hips = hipsNow;
                if(MathF.Abs(twistNow) > 0.002f || MathF.Abs(hipsNow) > .002f) {
                    for(var j = 0; j < TwistJoints.Length; j++) {
                        var spineJoint = BoneIndex(body, pose, TwistJoints[j]);
                        if(spineJoint < 0 || !Read(pose, spineJoint, out var spinePivot, out _)) continue;
                        RotateSubtree(body, pose, spineJoint, spinePivot, Quaternion.CreateFromAxisAngle(Vector3.UnitY, backNow * HandPoser.TwistShare[j]), touched, nameof(PoseArmWithPhone));
                    }
                    work.ChestFull = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, twistNow) * work.ChestFull);
                    trackingFrame = work.ChestFull;
                    if(Read(pose, headIndex, out var headTwisted, out _)) work.Head = headTwisted;
                }
            }
            if(chestIndex >= 0 && p.ChestShare > 0 && Read(pose, chestIndex, out var chestAt, out _)) {
                var chestDelta = work.LiveSelfie ? PhoneLookTurn(work.LookAt - work.Head, work.ChestFull, p, p.ChestShare, 17)
                    : LookTurn(p.ChestShare, 17);
                if(backShare < .999f) chestDelta = Quaternion.Slerp(Quaternion.Identity, chestDelta, backShare);
                RotateSubtree(body, pose, chestIndex, chestAt, chestDelta, touched, nameof(PoseArmWithPhone));
                trackingFrame = Quaternion.Normalize(chestDelta * work.ChestFull);
            }
            FaceLens(actor, body, pose, work.NeckIndex, headIndex, work.LookAt, trackingFrame, touched, lookShare);
            if(otherHeld && Read(pose, otherHand, out var otherWristNow, out _)) {
                // (holding your own head or neck, your chest or your hips: where it holds went with the turn - the hand
                // goes with it. Anything else - someone else: it stays where it was)
                if(otherAnchor >= 0 && Read(pose, otherAnchor, out var anchorNow, out var anchorTurnNow)) {
                    var carried = Quaternion.Normalize(anchorTurnNow * Quaternion.Inverse(otherAnchorTurn));
                    otherWristWas = anchorNow + Vector3.Transform(otherWristWas - otherAnchorAt, carried);
                    otherElbowWas = anchorNow + Vector3.Transform(otherElbowWas - otherAnchorAt, carried);
                    otherTurnWas = Quaternion.Normalize(carried * otherTurnWas);
                }
                if(Vector3.DistanceSquared(otherWristNow, otherWristWas) > 1e-8f && Read(pose, otherUpper, out var otherShoulderAt, out _)) {
                    // (its elbow out to the side of the arm it was on)
                    var along = SafeNormal(otherWristWas - otherShoulderAt, Vector3.UnitY);
                    var bentTo = otherElbowWas - otherShoulderAt;
                    bentTo -= along * Vector3.Dot(bentTo, along);
                    // (a hold's arm: brought back as the hold had it, not placed anew)
                    BendArm(body, pose, 1 - phoneSide, otherWristWas, bentTo.LengthSquared() > 1e-8f ? bentTo : -Vector3.UnitY, touched);
                    TurnTo(body, pose, otherHand, otherTurnWas, touched);
                }
            }
        }
    }

    private unsafe void AimPhoneHand(ArmPose work) {
        var pose = work.Pose;
        var (actor, body, phoneSide, p) = (work.Actor, work.Body, work.PhoneSide, work.Held);
        var (upper, fore, hand) = (work.Upper, work.Fore, work.Hand);
        var (rootAt, rootTurn, rootScale) = (work.RootAt, work.RootTurn, work.RootScale);
        // the phone's way: its screen toward the face, its top up (as near as the screen's way lets it) - then turned as set
        work.Face = work.Head + work.WithHeading(new Vector3(0, p.HoldUp, p.HoldForward));
        if(SelfActor() is { } faceSelf && faceSelf.Address == actor) {
            phone.NoteFace(rootAt + Vector3.Transform(work.Face * rootScale, rootTurn), rootScale.Y, work.YawHeading, rootTurn, work.InCarry);
        }
        // (a selfie's phone: turned just as the camera is - the shot panned or aimed off your face, the phone's screen goes
        // with it. Yours from the camera itself, kept for "Me"; a pair's as they say. Never far off facing the face)
        if(work.IsSelf && work.LiveSelfie && phone.Mode == 0 && CameraOrbit(out var shotWay, out _))
            phone.FaceScreen(Vector3.Transform(Vector3.Transform(-shotWay, Quaternion.Inverse(rootTurn)), Quaternion.Inverse(work.Heading)));
        work.Faces = work.IsSelf ? phone.Mode == 0 && work.LiveSelfie || phone.MeFromSelfie || work.Filming ? phone.Facing : null : RemoteFor(actor)?.Phone.PhoneFaces;
        var screen = work.ScreenFrom(work.Spot);
        var (_, top) = PhoneAxes(screen, work.WithHeading(Vector3.UnitY));
        var across = Vector3.Cross(screen, top);
        var stickPole = -Vector3.UnitY;
        if(work.StickTo is { } stickFar) {
            // (the fist round the grip, the stick always out of its thumb side; turned round the stick so the hand runs
            // straight on from the forearm. Where the forearm comes from depends on where the wrist ends up, so: a few
            // rounds)
            var stickWay = SafeNormal(stickFar - work.Spot, top);
            if(Read(pose, upper, out var gripShoulder, out _) && Read(pose, fore, out var gripElbow, out _)
                && Read(pose, hand, out var gripWrist, out _) && handPoser.PalmNormal(body, pose, phoneSide, out _, out var gripFingers, out _)) {
                var wristAt = work.Spot;
                for(var k = 0; k < 4; k++) {
                    var reachWay = SafeNormal(wristAt - gripShoulder, stickWay);
                    stickPole = work.Tilted > 0 ? work.WithHeading(StickElbow(Vector3.Transform(reachWay, Quaternion.Inverse(work.Heading)), work.StickSwing, work.Outward)) : StickElbow(reachWay, work.StickSwing, work.Outward);
                    var foreWay = StickForearm(gripShoulder, gripElbow, gripWrist, wristAt, reachWay, stickPole);
                    var fingersGo = foreWay - Vector3.UnitY * .08f;
                    top = SafeNormal(fingersGo - stickWay * Vector3.Dot(fingersGo, stickWay), top);
                    across = stickWay * work.Outward;
                    screen = Vector3.Cross(top, across);
                    wristAt = work.Spot - screen * .029f - top * (.6f * gripFingers.Length() + .011f);
                }
            }
        }
        var gripOut = work.Sticking ? .029f : PhoneThick / 2 * work.Size + p.PalmOut;
        var gripAlong = work.Sticking ? .011f : p.Along * work.Size;
        // the hand behind it: the palm on its back (facing the face too), the fingers up its back - the arm reaches the wrist
        // there. The hand's own turn (tipped / turned as set) is then the hand's alone: round the wrist, the arm left as it
        // is - the phone goes round with the hand
        var palmAt = work.Spot - screen * gripOut - top * gripAlong;
        var wristGoes = palmAt - top * p.WristBack;
        var tilt = Degrees(across, p.HandTilt);
        var roll = Degrees(screen, p.HandRoll * work.Outward);
        var handTurn = work.Sticking ? Quaternion.Identity : Quaternion.Normalize(roll * tilt);
        screen = Vector3.Transform(screen, handTurn);
        top = Vector3.Transform(top, handTurn);
        var handSpot = wristGoes + Vector3.Transform(work.Spot - wristGoes, handTurn);   // (where the phone ends up, the hand turned at the wrist)
        // Zero selects an automatic pivot at the case. Measure the palm on this
        // skeleton and invert the same transform used to attach the prop below.
        if(p.WristBack == 0 || work.Sticking) handSpot = work.Spot;
        if(handPoser.PalmNormal(body, pose, phoneSide, out _, out var restFingers, out _))
            wristGoes = handSpot - screen * gripOut
                - top * (.6f * restFingers.Length() + gripAlong) - Vector3.Cross(screen, top) * (work.Sticking ? 0 : p.Across) * work.Outward;
        (work.Screen, work.Top, work.Across, work.StickPole) = (screen, top, across, stickPole);
        (work.GripOut, work.GripAlong, work.PalmAt, work.WristGoes) = (gripOut, gripAlong, palmAt, wristGoes);
    }

    private unsafe void FitPhoneGrip(ArmPose work) {
        var pose = work.Pose;
        var (body, phoneSide, p) = (work.Body, work.PhoneSide, work.Held);
        var (upper, fore, hand) = (work.Upper, work.Fore, work.Hand);
        // (as it comes: the grip fitted to the hand - PhoneGrip.cs. The phone where and how it should be, the hand worked
        // back from it)
        work.Fit = null;
        var fitScale = 1f;
        Vector3 gripTop = work.Top, gripPalm = work.Screen, gripThumb = work.Across;   // (the way the fingers point and the palm faces)
        if(!work.Sticking && PhoneHeldFitted(p) && handPoser.PalmNormal(body, pose, phoneSide, out _, out var fitFingers, out _)) {
            var fit = PhoneFitFor(work.Size, fitFingers.Length(), work.Fingers, work.FingersTwo);
            work.Fit = fit;
            fitScale = fitFingers.Length() / PhoneFitHand;
            work.Screen = work.ScreenFrom(work.Spot);
            (_, work.Top) = PhoneAxes(work.Screen, work.WithHeading(Vector3.UnitY));
            var farWay = Vector3.Cross(work.Screen, work.Top) * -work.Outward;   // (toward the edge the fingers go round)
            var fitFar = Vector3.Cross(fit.Screen, fit.Top);
            gripTop = farWay * fitFar.X + work.Screen * fit.Screen.X + work.Top * fit.Top.X;
            gripPalm = farWay * fitFar.Y + work.Screen * fit.Screen.Y + work.Top * fit.Top.Y;
            var thumbWay = farWay * fitFar.Z + work.Screen * fit.Screen.Z + work.Top * fit.Top.Z;
            gripThumb = thumbWay;
            // (the spot is where the phone's own lens is - at the top of its screen: the hand's below it and behind.)
            work.WristGoes = work.Spot - work.Top * (PhoneLensUp * work.Size) - (gripTop * fit.At.X + gripPalm * fit.At.Y + thumbWay * fit.At.Z) * fitScale;
            // (an arm held right out has its elbow bent: past that the phone's brought in, along the camera's own line to
            // your face - then toward the shoulder. Yours in your own shot is left at the lens: it's behind it, out of the
            // picture)
            if(Read(pose, upper, out var heldFrom, out _) && Read(pose, fore, out var heldElbow, out _) && Read(pose, hand, out var heldEnd, out _)) {
                var arm = Vector3.Distance(heldFrom, heldElbow) + Vector3.Distance(heldElbow, heldEnd);
                var own = work.IsSelf && work.LiveSelfie && phone.Mode == 0;
                var most = own ? .94f : PhoneArmSolver.PhoneReach(MathF.Min(Vector3.Distance(work.WristGoes, heldFrom) / arm, 2));
                if(!own && Vector3.Distance(work.WristGoes, heldFrom) > most * arm) {
                    var inward = (work.Face - work.Spot) * .3f;
                    float near = 0, far = 1;
                    for(var k = 0; k < 14; k++) {
                        var t = (near + far) / 2;
                        if(Vector3.Distance(work.WristGoes + inward * t, heldFrom) > most * arm) near = t; else far = t;
                    }
                    work.WristGoes += inward * far;
                }
                var fromShoulder = work.WristGoes - heldFrom;
                if(fromShoulder.Length() > most * arm) work.WristGoes = heldFrom + fromShoulder * (most * arm / fromShoulder.Length());
            }
        }
        work.FitScale = fitScale;
        (work.GripTop, work.GripPalm, work.GripThumb) = (gripTop, gripPalm, gripThumb);
    }

    private unsafe void PlacePhoneArm(ArmPose work) {
        var pose = work.Pose;
        var (actor, body, rising, phoneSide, p) = (work.Actor, work.Body, work.Rising, work.PhoneSide, work.Held);
        var (upper, fore, hand, chestIndex) = (work.Upper, work.Fore, work.Hand, work.ChestIndex);
        var (starts, touched) = (work.Starts, work.Touched);
        var (rootAt, rootTurn, rootScale) = (work.RootAt, work.RootTurn, work.RootScale);
        var armFrame = work.ChestFull;
        if(chestIndex >= 0 && Read(pose, chestIndex, out _, out var posedChest))
            armFrame = Quaternion.Normalize(posedChest * Quaternion.Inverse(RestTurn(pose, chestIndex)));
        var lateral = Vector3.Transform(Vector3.UnitX * work.Outward, armFrame);
        var ahead = Vector3.Transform(Vector3.UnitZ, armFrame);
        var armUp = Vector3.Transform(Vector3.UnitY, armFrame);
        // (up there it isn't stone: a little on top of where it goes)
        if(PhoneLoose(work.IsSelf, work.Sticking) is var loose && Read(pose, upper, out var livesAt, out _) && Read(pose, fore, out var livesBend, out _) && Read(pose, hand, out var livesEnd, out _)) {
            var livesLong = Vector3.Distance(livesAt, livesBend) + Vector3.Distance(livesBend, livesEnd);
            var chestWorld = Quaternion.Normalize(rootTurn * armFrame);
            var animated = starts.TryGetValue(hand, out var handWas) && starts.TryGetValue(upper, out var upperWas)
                ? Vector3.Transform(ToVector(handWas.Translation) - ToVector(upperWas.Translation), Quaternion.Inverse(work.ChestFull)) * (HandPlace.Arm / MathF.Max(livesLong, .05f)) : Vector3.Zero;
            var (sways, turns) = rising.Life.Step(Math.Clamp(lastDt, 0, .1f), loose * work.Weight, (uint)(120 + phoneSide), SignEditData.None,
                (rootAt + Vector3.Transform(livesAt * rootScale, rootTurn)) * (HandPlace.Arm / (MathF.Max(livesLong, .05f) * MathF.Max(rootScale.Y, .05f))), chestWorld, animated, work.Outward, false, RpClock);
            if(loose > 0 && float.IsFinite(sways.X + turns.W)) {
                work.WristGoes += Vector3.Transform(sways * livesLong, armFrame);
                if(!work.Sticking) {
                    var swayed = Quaternion.Normalize(armFrame * turns * Quaternion.Inverse(armFrame));
                    (work.GripTop, work.GripPalm, work.GripThumb) = (Vector3.Transform(work.GripTop, swayed), Vector3.Transform(work.GripPalm, swayed), Vector3.Transform(work.GripThumb, swayed));
                    (work.Top, work.Screen) = (Vector3.Transform(work.Top, swayed), Vector3.Transform(work.Screen, swayed));
                }
            }
        }
        var pole = work.WithHeading(new Vector3(work.Outward * p.ElbowOut, -p.ElbowDown, -p.ElbowBack));
        if(!work.Sticking && work.Fit == null && (work.LiveSelfie || p.Look) && Read(pose, upper, out var fromArm, out _)
            && Read(pose, fore, out var fromFore, out _) && Read(pose, hand, out var fromHand, out _)) {
            var length = Vector3.Distance(fromArm, fromFore) + Vector3.Distance(fromFore, fromHand);
            // Also protect the visible grip in Me and on other clients. Let
            // the wrist cross in front only once it has cleared the chest.
            var near = 1 - SmoothStep(Math.Clamp(Vector3.Dot(work.WristGoes - fromArm, ahead) / MathF.Max(.001f, .74f * length), 0, 1));
            work.WristGoes += lateral * (near * MathF.Max(0, .12f * length - Vector3.Dot(work.WristGoes - fromArm, lateral)));
            work.WristGoes += ahead * MathF.Max(0, .28f * length - Vector3.Dot(work.WristGoes - fromArm, ahead));
            pole = Vector3.Lerp(pole, lateral * 1.4f - armUp * .65f + ahead * .25f, near);
        }
        if(work.Sticking) pole = work.StickPole;
        var collar = BoneIndex(body, pose, phoneSide == 0 ? "j_sako_l" : "j_sako_r");
        if(collar >= 0 && p.ShoulderShare > 0 && Read(pose, collar, out var collarAt, out _) && Read(pose, upper, out var shoulderNow, out _)) {
            var looking = work.LiveSelfie || p.Look;
            var shrug = PhoneCollar(armFrame, SafeNormal(shoulderNow - collarAt, Vector3.UnitX * work.Outward),
                (looking ? work.WristGoes : work.PalmAt) - collarAt, p.ShoulderShare, p.ShoulderMost, looking, work.Sticking);
            RotateSubtree(body, pose, collar, collarAt, shrug, touched, nameof(PoseArmWithPhone));
        }
        // (the fitted hold: the elbow swung to where the wrist and the forearm are easiest, eased)
        if(work.Fit != null && Read(pose, upper, out var swingFrom, out _) && Read(pose, fore, out var swingElbow, out _) && Read(pose, hand, out var swingEnd, out _)) {
            float swingUpper = Vector3.Distance(swingFrom, swingElbow), swingFore = Vector3.Distance(swingElbow, swingEnd);
            var toOwn = PhoneArmSolver.ArmLong / MathF.Max(.05f, swingUpper + swingFore);
            Vector3 Own(Vector3 v) => new(Vector3.Dot(v, lateral), Vector3.Dot(v, armUp), Vector3.Dot(v, ahead));
            var swing = PhoneArmSolver.PhoneSwing(PhoneArmSolver.Shoulder + Own(work.WristGoes - swingFrom) * toOwn,
                Own(work.GripTop), Own(work.GripPalm), Own(work.GripThumb), swingUpper * toOwn, swingFore * toOwn);
            if(rising.Swing is { } swungWas) swing = swungWas + (swing - swungWas) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 12));
            rising.Swing = swing;
            var elbowWay = PhoneArmSolver.ElbowWay(SafeNormal(Own(work.WristGoes - swingFrom), Vector3.UnitZ), swing);
            pole = lateral * elbowWay.X + armUp * elbowWay.Y + ahead * elbowWay.Z;
        }
        handPoser.PlaceArm(body, pose, phoneSide, work.WristGoes, work.Fit != null ? work.GripTop : work.Top, work.Fit != null ? work.GripPalm : work.Screen, pole, 0, rising.Put, touched);
        if(work.Sticking) leashArms.LeashGripFingers(body, pose, phoneSide, touched);
        else if(work.Fit is { } fit)
            handPoser.PoseSignFingers(body, pose, phoneSide, BoneIndex(body, pose, Sided.Bone("iv_hito_c_", work.Side)) >= 0 ? fit.Fingers : fit.FingersTwo, touched);
        else if(MathF.Abs(p.FingerBend - 1) < .001f && MathF.Abs(p.ThumbBend - 1) < .001f && MathF.Abs(p.ThumbAcross) < .001f)
            handPoser.PoseSignFingers(body, pose, phoneSide, PortraitFingers, touched);
        else handPoser.PoseFingers(body, pose, phoneSide, touched, 0, PhoneGrip(p));
        // the wrist alone, as set: the hand (fingers and phone with it) turned round the wrist - bent back / forward, to
        // the side, twisted - the arm not moved at all
        if(!work.Sticking && (p.WristBend != 0 || p.WristSide != 0 || p.WristTwist != 0)
            && handPoser.PalmNormal(body, pose, phoneSide, out var wPalm, out var wFingers, out _) && Read(pose, hand, out var wWrist, out _)) {
            var along = SafeNormal(wFingers - wPalm * Vector3.Dot(wFingers, wPalm), work.Top);
            var sideways = SafeNormal(Vector3.Cross(wPalm, along), work.Across);
            var bend = Degrees(sideways, Math.Clamp(p.WristBend, -180, 180));
            var toSide = Degrees(wPalm, Math.Clamp(p.WristSide, -180, 180) * work.Outward);
            var twist = Degrees(along, Math.Clamp(p.WristTwist, -180, 180) * work.Outward);
            RotateSubtree(body, pose, hand, wWrist, Quaternion.Normalize(twist * toSide * bend), touched, nameof(PoseArmWithPhone));
        }
        // the upper arm and forearm each twisted round its own length, as set - that bone alone (and its skin): the
        // elbow, forearm, hand and phone stay right where they are
        void TwistAlone(int index, int next, float degrees) {
            if(degrees == 0 || !Read(pose, index, out var from, out _) || !Read(pose, next, out var to, out _)) return;
            var length = to - from;
            if(length.LengthSquared() < 1e-8f) return;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            var twist = Degrees(Vector3.Normalize(length), Math.Clamp(degrees, -180, 180) * work.Outward);
            var rotation = Quaternion.Normalize(twist * new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
            bone->Rotation.X = rotation.X; bone->Rotation.Y = rotation.Y; bone->Rotation.Z = rotation.Z; bone->Rotation.W = rotation.W;
            touched.Add(index);
        }
        if(!work.Sticking) TwistAlone(upper, fore, p.UpperTwist);
        // (the forearm's twist carries the hand round with it - fingers and phone too; the wrist stays where it is)
        if(!work.Sticking && p.ForeTwist != 0 && Read(pose, fore, out var foreAt, out _) && Read(pose, hand, out var twistWrist, out _) && (twistWrist - foreAt).LengthSquared() > 1e-8f)
            RotateSubtree(body, pose, fore, foreAt, Degrees(Vector3.Normalize(twistWrist - foreAt), Math.Clamp(p.ForeTwist, -180, 180) * work.Outward), touched, nameof(PoseArmWithPhone));
        PhoneArmBlend(actor, rising, body, pose, handPoser.ArmTop(body, pose, phoneSide, upper), fore, hand, starts, touched, work.Weight);
        // (the stick: from the hand wherever it's got to - its own phone's on its end)
        if(work.Sticking) EaseArmSwitch(rising, body, pose, collar >= 0 ? collar : upper, true, touched);
        (work.Lateral, work.Ahead, work.ArmUp, work.Pole, work.Collar) = (lateral, ahead, armUp, pole, collar);
    }

    private unsafe (Vector3 At, Quaternion Turn)? PhoneInHand(ArmPose work) {
        var pose = work.Pose;
        var (actor, body, phoneSide, hand, p) = (work.Actor, work.Body, work.PhoneSide, work.Hand, work.Held);
        var (rootAt, rootTurn, rootScale) = (work.RootAt, work.RootTurn, work.RootScale);
        // the phone in the hand as posed: its back on the palm's skin, its middle up the fingers - then moved / turned as set
        (Vector3 At, Quaternion Turn)? result = null;
        if(handPoser.PalmNormal(body, pose, phoneSide, out var palm, out var fingers, out var palmCentre)) {
            var y = SafeNormal(palm, work.Screen);
            var z = SafeNormal(fingers - y * Vector3.Dot(fingers, y), work.Top);
            var x = Vector3.Cross(y, z);
            Vector3 fitAt = default, fitScreen = default, fitTop = default;
            var fitted = false;
            if(work.Fit is { } fit && Read(pose, hand, out var heldWrist, out _)) {
                fitted = true;
                // (from the hand as it's really posed - the arm short of it, the wrist held back: the phone stays in the fingers)
                Vector3 InGrip(Vector3 v) => z * v.X + y * v.Y + Vector3.Cross(y, z) * work.Outward * v.Z;
                fitAt = heldWrist + InGrip(fit.At) * work.FitScale;
                fitScreen = InGrip(fit.Screen);
                fitTop = InGrip(fit.Top);
            }
            var centre = fitted ? fitAt : work.Sticking ? palmCentre + y * work.GripOut + z * work.GripAlong
                : palmCentre + y * (PhoneThick / 2 * work.Size + p.PalmOut) + z * p.Along * work.Size + x * p.Across * work.Outward;
            if(work.StickTo is { } stickEnd) {
                // (the phone on the stick's end: its screen to your face, its top up)
                var endFaces = work.ScreenFrom(stickEnd);
                var (_, phoneTop) = PhoneAxes(endFaces, work.WithHeading(Vector3.UnitY));
                var phoneCentre = stickEnd + phoneTop * (.07f * work.Size);
                stickEnds[actor] = (rootAt + Vector3.Transform(stickEnd * rootScale, rootTurn), rootAt + Vector3.Transform(phoneCentre * rootScale, rootTurn),
                    Quaternion.Normalize(rootTurn * Basis(Vector3.Cross(endFaces, phoneTop), endFaces, phoneTop)));
            }
            var at = rootAt + Vector3.Transform(centre * rootScale, rootTurn);
            // (its own turn in the hand: tipped back / forward, turned on its long way, spun on the screen)
            var own = Degrees(Vector3.UnitX, p.Pitch) * Degrees(Vector3.UnitZ, p.Yaw * work.Outward) * Degrees(Vector3.UnitY, p.Roll * work.Outward);
            var held = fitted ? Basis(Vector3.Cross(fitScreen, fitTop), fitScreen, fitTop) : Basis(x, y, z) * own;
            if(float.IsFinite(at.X)) result = (at, Quaternion.Normalize(rootTurn * held));
            if(work.IsSelf) phone.TipScreen(SafeNormal(Vector3.Transform(Vector3.UnitZ, rootTurn * held), Vector3.UnitY));   // (the phone's top as it's drawn: the flip camera's up)
        }
        return result;
    }

    private unsafe void FollowPhoneTurn(ArmPose work) {
        var pose = work.Pose;
        var (actor, body, rising, p) = (work.Actor, work.Body, work.Rising, work.Held);
        var (upper, hand, headIndex) = (work.Upper, work.Hand, work.HeadIndex);
        var (starts, touched) = (work.Starts, work.Touched);
        // the face's, hair's, hat's own skeletons (hung on the head): turned with it - else only what's on the body's
        // skeleton (the ears) turned, and the head stayed put
        MoveHungSkeletons(actor, pose, starts, nameof(PoseArmWithPhone));
        // the eyes (on the face's skeleton) on the phone too - what the head didn't turn the rest of the way
        if((p.Look && p.Eyes || work.Filming) && work.LookShareNow > .5f && Read(pose, headIndex, out _, out var skull))
            LookEyesAt(actor, work.LookAt, work.Weight, p, skull, RestTurn(pose, headIndex));
        PoseHandWithPhone(actor, body, pose, rising.Twist, starts, touched);
        // (Customize+ & co's turns on the arm undone: it's drawn where it's posed - the phone with it)
        if(config.CancelArmChanges && BodyFor(actor).LocalDelta != null && CancelAfterUs(BodyFor(actor), body, pose, upper, hand, out _, fingers: false, share: work.Weight))
            foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
    }

    private unsafe void KeepArmOutOfShot(ArmPose work) {
        var pose = work.Pose;
        var (body, phoneSide, touched) = (work.Body, work.PhoneSide, work.Touched);
        var (upper, fore, hand) = (work.Upper, work.Fore, work.Hand);
        var (rootAt, rootTurn, rootScale) = (work.RootAt, work.RootTurn, work.RootScale);
        // The prop, network pose and camera pivot above always use the real
        // grip. Only redirect the rendered arm in our own view through the lens.
        if(work.IsSelf && !work.Sticking && phone.HideHand &&
            CameraPosition(out var eye) && CameraOrbit(out var orbit, out _) &&
            Read(pose, upper, out var joint, out _) && Read(pose, fore, out var bendAt, out _) && Read(pose, hand, out var end, out _)) {
            var inv = Quaternion.Inverse(rootTurn);
            var lens = Vector3.Transform(eye - rootAt, inv) / rootScale;
            var back = SafeNormal(Vector3.Transform(orbit, inv) / rootScale, Vector3.UnitZ);
            var vertical = Vector3.Transform(work.FlipCamera ? phone.Up : Vector3.UnitY, inv);
            var span = Vector3.Distance(joint, bendAt) + Vector3.Distance(bendAt, end);
            if(span > .01f && phone.Mode == 0) {
                // (moved off the true arm only as far as has the hand out of the picture - PhoneArmSolver.cs. The joints
                // stay whole: nothing's pulled off its place to get there)
                var toOwn = PhoneArmSolver.ArmLong / span;
                Vector3 Own(Vector3 v) => new(Vector3.Dot(v, work.Lateral), Vector3.Dot(v, work.ArmUp), Vector3.Dot(v, work.Ahead));
                Vector3 Ours(Vector3 v) => work.Lateral * v.X + work.ArmUp * v.Y + work.Ahead * v.Z;
                Vector3 At(Vector3 v) => PhoneArmSolver.Shoulder + Own(v - joint) * toOwn;
                var (right, up) = PhoneAxes(-back, vertical);
                var shot = new PhoneArmSolver.Shot(At(lens), Own(back), Own(right), Own(up), MathF.Tan(.5f * Math.Clamp(phone.Fov, .05f, 2.6f)),
                    MathF.Min(phoneShape.Screen, phoneShape.Aspect));
                float upperOwn = Vector3.Distance(joint, bendAt) * toOwn, foreOwn = Vector3.Distance(bendAt, end) * toOwn;
                var trueWrist = At(end);
                // (how far the elbow's swung out as it is)
                var trueWay = SafeNormal(trueWrist - PhoneArmSolver.Shoulder, Vector3.UnitZ);
                var elbowOff = At(bendAt) - PhoneArmSolver.Shoulder;
                var trueSwing = MathF.Atan2(Vector3.Dot(elbowOff, PhoneArmSolver.ElbowWay(trueWay, MathF.PI / 2)), Vector3.Dot(elbowOff, PhoneArmSolver.ElbowWay(trueWay, 0)));
                var nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                var since = ownArmAt == 0 ? 1 : (float)((nowTicks - ownArmAt) / (double)System.Diagnostics.Stopwatch.Frequency);
                ownArmAt = nowTicks;
                if(since > .5f) ownArmMove = null;   // (just out: looked for afresh, and straight there)
                var fresh = ownArmMove == null;
                var solved = PhoneArmSolver.OwnArm(shot, trueWrist, trueSwing, upperOwn, foreOwn, ownArmMove, ref ownArmTurn);
                if(float.IsFinite(solved.LengthSquared())) {
                    ownArmMove = solved;
                    ownArmShown = fresh ? solved : Vector4.Lerp(ownArmShown, solved, 1 - MathF.Exp(-Math.Clamp(since, 0, .1f) * 16));
                    var goes = trueWrist + new Vector3(ownArmShown.X, ownArmShown.Y, ownArmShown.Z);
                    var elbowWay = PhoneArmSolver.ElbowWay(SafeNormal(goes - PhoneArmSolver.Shoulder, Vector3.UnitZ), trueSwing + ownArmShown.W);
                    BendArm(body, pose, phoneSide, joint + Ours(goes - PhoneArmSolver.Shoulder) / toOwn, Ours(elbowWay), touched);
                    // (the fingers off the shot)
                    if(Read(pose, fore, out var ownElbow, out _) && Read(pose, hand, out var ownWrist, out _) && handPoser.PalmNormal(body, pose, phoneSide, out _, out var ownFingers, out _)) {
                        var away = PhoneArmSolver.HandAway(SafeNormal(Own(ownWrist - ownElbow), Vector3.UnitZ), shot, At(ownWrist));
                        RotateSubtree(body, pose, hand, ownWrist, FromTo(ownFingers, Ours(away)), touched, nameof(PoseArmWithPhone));
                    }
                } else ownArmMove = null;
            } else if(span > .01f) {
                var goal = end + back * MathF.Max(0, .28f * span - Vector3.Dot(end - lens, back));
                if(Vector3.DistanceSquared(goal, end) > 1e-8f) BendArm(body, pose, phoneSide, goal, work.Pole, touched);
            }
        }
    }

    private unsafe void FinishPhoneArm(ArmPose work) {
        var pose = work.Pose;
        var (actor, body, rising) = (work.Actor, work.Body, work.Rising);
        var (upper, fore, hand) = (work.Upper, work.Fore, work.Hand);
        var (starts, touched) = (work.Starts, work.Touched);
        // (off the stick: the hand coming to the phone, that's where it'll be held already)
        if(!work.Sticking) EaseArmSwitch(rising, body, pose, work.Collar >= 0 ? work.Collar : upper, false, touched);
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            handFrame.RememberAfterHands(body, actor, index, start, *bone, touched.Contains(index));
        }
        ByAddress.MakeRoom(phoneMoved, 64, actor);
        // Props still need this set. Reuse the holder's previous one for the next arm.
        work.Touched = phoneMoved.TryGetValue(actor, out var last) ? last.Bones : new();
        phoneMoved[actor] = (renderFrame, touched);
        // JointLimits rotates unclaimed shoulders again later in this frame.
        // Reserve only this solved chain, leaving the free arm for the sign.
        if(work.LiveSelfie && phoneCamera.OnPhone && config.PhoneHideHand) {
            var claimed = handFrame.Claim(actor);
            if(work.Collar >= 0) claimed.Add(work.Collar);
            claimed.Add(upper);
            claimed.Add(fore);
            claimed.Add(hand);
        }
    }

    private readonly Dictionary<nint, (int Frame, HashSet<int> Bones)> phoneMoved = ByAddress.Map<(int Frame, HashSet<int> Bones)>();                          // (what someone's phone posed this frame)
    private readonly Dictionary<nint, (int Frame, Vector3 At, float Weight, PhonePose Held)> lensAimed = ByAddress.Map<(int Frame, Vector3 At, float Weight, PhonePose Held)>();     // (what their eyes were put on)

    private bool PhoneMoved(nint who, int index) => phoneMoved.TryGetValue(who, out var had) && had.Frame == renderFrame && had.Bones.Contains(index);

    /// <summary>The hands, a body let down or a phone have posed this one this frame.</summary>
    internal bool PosedByOthers(nint who, int index) => scene.Posed.Has(who, index) || Lowered(who, index) || PhoneMoved(who, index);

    /// <summary>(The head's gone on from where a phone had it) the eyes on its lens again, if they were on it this frame.</summary>
    internal void EyesOnLensAgain(nint who, Quaternion skull, Quaternion restHead) {
        if(lensAimed.TryGetValue(who, out var eyes) && eyes.Frame == renderFrame) LookEyesAt(who, eyes.At, eyes.Weight, eyes.Held, skull, restHead);
    }

    /// <summary>(After the phones) a bone's start: as a phone has just posed it - put back to the game's, the face was turned
    /// off the lens again and the arm came off a turned back.</summary>
    internal hkQsTransformf StartAfterPhone(Body body, nint who, int index, hkQsTransformf current) =>
        PhoneMoved(who, index) ? current : handFrame.StartAfterHands(body, who, index, current);

    internal void RememberAfterPhone(Body body, nint who, int index, hkQsTransformf start, hkQsTransformf result, bool touched) {
        if(!PhoneMoved(who, index)) { handFrame.RememberAfterHands(body, who, index, start, result, touched); return; }
        // (the game's under it as the phone had it)
        if(touched && body.Last.TryGetValue(index, out var had) && had.Valid) body.Last[index] = new Written { Valid = true, Base = had.Base, Result = result };
    }

    /// <summary>The eyeballs (the face's own skeleton - its bones in the body's model space) turned to look at
    /// <paramref name="at"/> (model space), as far as eyes go from where the head faces.</summary>
    internal unsafe void LookEyesAt(nint actor, Vector3 at, float weight, PhonePose held, Quaternion skull, Quaternion restHead) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        ByAddress.MakeRoom(lensAimed, 64, actor);
        lensAimed[actor] = (renderFrame, at, weight, held);
        TurnEyesTo(actor, at, weight, held.EyesMost, skull, restHead);
    }

    /// <summary>The eyes on a spot (model space), no further round than that (degrees).</summary>
    internal unsafe void TurnEyesTo(nint actor, Vector3 at, float weight, float furthest, Quaternion skull, Quaternion restHead) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        // (an expression with the eyes rolled back: they stay so, as with someone targeted)
        weight *= 1f - faces.EyesRolledBack(actor);
        if(weight <= .001f) return;
        var most = Math.Clamp(furthest, 1, 58) * MathF.PI / 180;
        for(var p = 1; p < skeleton->PartialSkeletonCount; p++) {
            var partial = skeleton->PartialSkeletons[p].GetHavokPose(0);
            if(partial == null || partial->Skeleton == null || partial->ModelInSync == 0) continue;
            var (faceHead, leftEye, rightEye) = EyeBonesIn(partial->Skeleton);
            if(leftEye < 0 && rightEye < 0) continue;
            var eyeFrame = Quaternion.Normalize(skull * Quaternion.Inverse(faceHead < 0 ? restHead : RestTurn(partial, faceHead)));
            var faceTurn = Quaternion.Normalize(skull * Quaternion.Inverse(restHead));
            var toFace = Quaternion.Inverse(faceTurn);
            // (both the same way, from between them, as the game turns them: each aimed for itself, a phone held near had
            // them crossed)
            var between = Vector3.Zero;
            var found = 0;
            for(var eye = 0; eye < 2; eye++) {
                var index = eye == 0 ? leftEye : rightEye;
                var bone = index < 0 ? null : BoneAt(partial, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                between += ToVector(bone->Translation);
                found++;
            }
            if(found == 0) continue;
            var to = Vector3.Transform(at - between / found, toFace);
            if(to.LengthSquared() < 1e-8f) to = Vector3.UnitZ;
            var turn = faceTurn * PhoneHeadSolver.Eyes(to, most) * toFace;
            for(var eye = 0; eye < 2; eye++) {
                var index = eye == 0 ? leftEye : rightEye;
                if(index < 0) continue;
                var bone = BoneAt(partial, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                var eyeAt = ToVector(bone->Translation);
                var turnNow = Quaternion.Normalize(new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
                // Aim from the neutral eye in the current skull frame. The
                // game's target animation may already have turned this eye.
                var neutral = Quaternion.Normalize(eyeFrame * RestTurn(partial, index));
                var result = Quaternion.Slerp(turnNow, Quaternion.Normalize(turn * neutral), Math.Clamp(weight, 0, 1));
                bone->Rotation.X = result.X; bone->Rotation.Y = result.Y; bone->Rotation.Z = result.Z; bone->Rotation.W = result.W;
                // (what's on it now remembered as written - so a frozen face isn't turned again on top next frame)
                void Remember(int index, hkQsTransformf now) {
                    leashFaceWritten[partial, index] = leashFaceWritten.TryGetValue(partial, index, out var was) && was.Valid
                        ? new Written { Valid = true, Base = was.Base, Result = now } : new Written { Valid = false };
                }
                Remember(index, *bone);
                // the iris and pupil have a bone of their own on the eyeball's: turned with it (left where it was, only the
                // white turned and the eyes still looked straight ahead)
                var gone = Quaternion.Normalize(result * Quaternion.Inverse(turnNow));
                var parents = partial->Skeleton->ParentIndices;
                for(var under = index + 1; under < parents.Length; under++) {
                    int on = parents[under];
                    while(on > index) on = parents[on];
                    if(on != index) continue;
                    var iris = BoneAt(partial, under, hkaPose.PropagateOrNot.DontPropagate);
                    if(iris == null) continue;
                    *iris = Moved(*iris, eyeAt, eyeAt, gone, 1);
                    Remember(under, *iris);
                }
            }
        }
    }

    private Vector3 PhoneModelSize(nint holder) {
        var scale = Root(holder, out _, out _, out var hs) ? hs.Y : 1f;
        return new(Math.Clamp(phone.SizeOf(holder), .4f, 3f) * scale);
    }

    internal void PlaceHeldPhone(nint model, nint who, Vector3 at, Quaternion turn, HeldStandIns? held = null) {
        if(!PlacePhone(model, who, at, turn)) return;
        held?.Add(model);
        phonePlaced[who] = (model, at, turn);
    }

    /// <summary>The phone's stand-in: kept by its holder, its first bone (the phone's model) where the hand has it.</summary>
    internal unsafe bool PlacePhone(nint phone, nint holder, Vector3 at, Quaternion turn) {
        if(!StandInFrame.Find(phone, out var stand)) return false;
        var index = LeashBoneN(stand.Pose, 0);
        if(index < 0) return false;
        stand.Show(propModels.Checked(holder, PhoneSlot));
        // (kept where the phone is, a little big: the game culls it by where it stands - left at the feet, the phone
        // vanished with the camera up by the face)
        stand.Place(at, 2f);
        var size = PhoneModelSize(holder);
        var bone = BoneAt(stand.Pose, index, hkaPose.PropagateOrNot.DontPropagate);
        return bone != null && PutBone(stand, bone, at, stand.ToModel * turn, size);
    }
}

internal sealed partial class PhoneToolbar {
    private Vector3? phoneCaseDraft;

    // ------------------------------------------------------------------ the viewfinder (UI - drawn with the game's UI hidden too)

    /// <summary>(Dev) Framing guides on the screen: the biggest 1:1 / 16:9 frame that fits, centred - a crop's edges.</summary>
    private void DrawPhoneGuides() {
        if(!config.PhoneGuideSquare && !config.PhoneGuideWide) return;
        var viewport = ImGui.GetMainViewport();
        var draw = ImGui.GetForegroundDrawList();
        var scale = UiScale;
        void Frame(float aspect, Vector4 colour, string label) {
            var size = viewport.Size;
            var w = MathF.Min(size.X, size.Y * aspect);
            var h = w / aspect;
            var min = viewport.Pos + (size - new Vector2(w, h)) / 2;
            var max = min + new Vector2(w, h);
            var c = ImGui.ColorConvertFloat4ToU32(colour);
            draw.AddRect(min, max, c, 0, ImDrawFlags.None, 2 * scale);
            // (thirds, faint)
            var faint = ImGui.ColorConvertFloat4ToU32(colour with { W = colour.W * 0.35f });
            for(var i = 1; i < 3; i++) {
                draw.AddLine(new Vector2(min.X + w * i / 3, min.Y), new Vector2(min.X + w * i / 3, max.Y), faint, 1);
                draw.AddLine(new Vector2(min.X, min.Y + h * i / 3), new Vector2(max.X, min.Y + h * i / 3), faint, 1);
            }
            draw.AddText(min + new Vector2(6, 4) * scale, c, label);
        }
        if(config.PhoneGuideWide) Frame(16f / 9f, new Vector4(0.4f, 0.85f, 1f, 0.9f), "16:9");
        if(config.PhoneGuideSquare) Frame(1f, new Vector4(1f, 0.75f, 0.3f, 0.9f), "1:1");
    }

    /// <summary>Mask the selected frame beneath the controls. Keep the crop when hiding the UI.</summary>
    private void DrawPhoneShot(bool lines) {
        if(!phone.IsOut || phone.Mode is not (0 or 1)) return;
        var viewport = ImGui.GetMainViewport();
        var draw = ImGui.GetBackgroundDrawList();
        var size = viewport.Size;
        var (min, max) = phone.ShotOnScreen();
        float w = max.X - min.X, h = max.Y - min.Y;
        var end = viewport.Pos + size;
        var black = ImGui.ColorConvertFloat4ToU32(new Vector4(0, 0, 0, 1));
        if(min.X > viewport.Pos.X + 0.5f) { draw.AddRectFilled(viewport.Pos, new Vector2(min.X, end.Y), black); draw.AddRectFilled(new Vector2(max.X, viewport.Pos.Y), end, black); }
        if(min.Y > viewport.Pos.Y + 0.5f) { draw.AddRectFilled(viewport.Pos, new Vector2(end.X, min.Y), black); draw.AddRectFilled(new Vector2(viewport.Pos.X, max.Y), end, black); }
        // (the thirds - faint white, as a phone's grid; not with the game's UI hidden - the black stays)
        if(!lines || !config.PhoneGrid) return;
        var line = ImGui.ColorConvertFloat4ToU32(new Vector4(1, 1, 1, 0.35f));
        var thick = MathF.Max(1, UiScale);
        for(var i = 1; i < 3; i++) {
            draw.AddLine(new Vector2(min.X + w * i / 3, min.Y), new Vector2(min.X + w * i / 3, max.Y), line, thick);
            draw.AddLine(new Vector2(min.X, min.Y + h * i / 3), new Vector2(max.X, min.Y + h * i / 3), line, thick);
        }
    }

    internal void Draw() {
        phoneSnap.Step();
        // (the game's UI hidden: the phone's hidden with it - its bar, the grid's lines, the guides; the black round the
        // shot, the text on it and the heads-up stay)
        if(GameGui.GameUiHidden) { phoneCaption.End(); DrawPhoneShot(false); if(phone.IsOut) { phoneCaption.Draw(phone.ShotOnScreen(), true, UiScale); phoneSnap.DrawFlash(); } return; }
        if(phone.IsOut || devWindow.IsOpen) DrawPhoneGuides();
        if(!phone.IsOut) return;
        DrawPhoneShot(true);
        phoneCaption.Draw(phone.ShotOnScreen(), false, UiScale);
        phoneSnap.DrawFlash();
        DrawPhoneToolbar();
    }

    private void PhoneCaseButton(float swatch) {
        var colour = phoneCaseDraft ?? config.PhoneCaseColor ?? new Vector3(1f, 0.74545455f, 0.9884299f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, swatch / 2);
        if(ImGui.ColorButton("##phonecase", new Vector4(colour, 1), ImGuiColorEditFlags.NoTooltip, new Vector2(swatch, swatch))) ImGui.OpenPopup("##phonecasepick");
        ImGui.PopStyleVar();
        if(ImGui.IsItemHovered()) PluginTip.Text("The case's colour");
        if(PluginTip.BeginPopup("##phonecasepick")) {
            if(ImGui.ColorPicker3("##phonecasecolour", ref colour, ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoSmallPreview)) phoneCaseDraft = colour;
            PluginTip.EndPopup();
        }
        if(phoneCaseDraft is { } draft && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            phoneCaseDraft = null;
            config.PhoneCaseColor = draft;
            Save();
        }
    }
}
