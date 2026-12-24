using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using GameCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace GrabbySlappy;

// The selfie phone (/slappy phone): a phone in your left hand, held up. Selfie: the camera is the phone - it looks back
// at you from your hand (turn the camera as usual: the arm follows it round). Back camera: the phone held out in front
// of your face, the camera looking out the way you look. "Look at me": the camera's yours again - you see yourself
// holding it. The phone is drawn by a leash stand-in (LeashActor.cs) with the phone's model on its first bone; pairs
// see it in your hand.
public sealed partial class Plugin {
    internal const string PhoneType = "phone";
    private static readonly nint PhoneSlot = 1;   // (the phone's stand-in: kept with the leashes', its "leashed" half this)
    // which hand holds the phone: the left (the right holds leash handles) - or the right, mirrored (yours: as set; a
    // pair's: as their plugin says)
    private int PhoneSideOf(nint actor) =>
        SelfActor() is { } me && me.Address == actor ? (config.PhoneRightHand ? 1 : 0) : RemoteFor(actor)?.PhoneHand ?? 0;
    private float MyPhoneMirror => config.PhoneRightHand ? -1f : 1f;   // (+1: as set, in the left hand; -1: mirrored)
    private const float PhoneThick = 0.0095f, PhoneSkinGap = 0.004f;

    internal bool phoneUp;
    internal int phoneCam;                        // 0 selfie, 1 back camera, 2 "look at me" (the camera free)
    private int phoneCamWas = -1;
    private DateTime phoneCamChangedAt;
    private volatile bool phoneSettled;
    private Vector3 phoneOffset = new(0.10f, 0.05f, 0.42f);   // where the phone is: from your head (model space), eased
    private readonly PhoneSaid phoneSaid = new();
    private static double PhoneClock => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
    private readonly Dictionary<nint, float> phoneWeight = new();
    private readonly Dictionary<nint, int> phoneBone = new();
    private Vector3? phoneCaseDraft;
    private Vector2? phoneBarDrag;   // (the bars being dragged: where they are now)

    internal PhonePose MyPhonePose => phoneCam switch {
        0 => config.PhoneSelfie, 1 => config.PhoneBack,
        _ => PhoneForRemote ? config.PhoneRemote : PhoneFilming ? config.PhoneBack : MeFromSelfie ? config.PhoneSeen : config.PhoneMe
    };
    /// <summary>Out for the toy remote (RemoteToy.cs): held as you'd use it - its own hold, not "Me" (nor a selfie's).</summary>
    private bool PhoneForRemote => phoneCam == 2 && remotePhoneOut;
    // "Me" after a selfie: the phone left where it last was in the selfie - what pairs see (it's sent to them) - not
    // the "Me" spot. (Till you've taken one since the phone came out: the "Me" spot)
    private Vector3? lastSelfieOffset;
    private Vector3? myPhoneFaces;   // (the way your selfie phone's screen faces - as the camera's turned; your body's frame)
    private bool MeFromSelfie => phoneCam == 2 && lastSelfieOffset != null && !phoneBackKept && !remotePhoneOut;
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
    private float PhoneFar => PhoneFarOf(MyPhonePose);

    /// <summary>"Me": where the phone's held (from the head) - brought in toward the face by the distance setting.</summary>
    private Vector3 MeSpot => SpotOf(config.PhoneMe);
    private Vector3 SpotOf(PhonePose p) {
        var eyes = new Vector3(0, p.HoldUp, p.HoldForward);
        return eyes + (new Vector3(p.MeX * MyPhoneMirror, p.MeY, p.MeZ) - eyes) * PhoneFarOf(p);
    }

    internal string PhoneLook => LookKey(PhoneType, "silver", config.PhoneCaseColor);

    /// <summary>/slappy phone: the phone out (selfie) - or put away.</summary>
    internal void PhoneCommand() {
        if(phoneUp) { PutPhoneAway(); return; }
        if(Objects.LocalPlayer == null) return;
        if(leashCarry) ToggleLeash(null);   // (both hands were on the carried leash)
        // (into the hand that's free: one hand holding someone - the other one; both - either, and that one lets go)
        bool leftBusy = HandBusy(0), rightBusy = HandBusy(1);
        if(leftBusy != rightBusy) config.PhoneRightHand = leftBusy;
        else if(leftBusy && rightBusy) config.PhoneRightHand = Random.Shared.Next(2) == 1;
        PhoneMakeRoom();   // (your props: RpPhone.cs)
        FreePhoneHand();
        phoneUp = true;
        phoneCam = 0;
        KeepFaceForPhone();
        // (a sign already up that one hand can make: made with the phone's free hand, as it was)
        if(characterSign is { Kind: not Gesture.None, Duo: null } raised && PhoneGesture(raised.Kind) && SignShown(raised.Kind))
            phoneSign = phoneSign with { Kind = raised.Kind, Animate = raised.Animate, Face = raised.Face, Tongue = raised.Tongue };
        Log.Warning("[phone] out");
    }

    // ---- the phone's hand and the hands that hold: 0 left, 1 right
    private int PhoneHandSide => config.PhoneRightHand ? 1 : 0;
    private bool HandBusy(int side) => hands[side] is { Releasing: false };
    /// <summary>The phone can change hands: the other one isn't holding anyone.</summary>
    private bool PhoneHandCanSwap => !HandBusy(1 - PhoneHandSide);

    private const float PhoneLensUp = .066f;   // (the lens in the phone's screen: this far up from its middle)
    private readonly Dictionary<nint, float> phoneSwing = new();   // (each phone holder's elbow swung out from hanging, radians, eased)
    private Vector4? ownArmMove;               // (yours in your own shot: moved this much off where it really is - solved / as shown)
    private Vector4 ownArmShown;
    private int ownArmTurn;
    private long ownArmAt;
    private readonly Dictionary<nint, float> phoneTwist = new();   // (each phone holder's back turned toward it: radians, + to the left, eased)

    private void FreePhoneHand() {
        var side = PhoneHandSide;
        if(hands[side] is { Releasing: false } held) held.Releasing = true;
        parkedHands[side] = null;
    }

    internal void PutPhoneAway() {
        if(!phoneUp) return;
        EndSignDrag();
        phoneVanilla = false;
        if(selfieStickDirty) { selfieStickDirty = false; Save(); }
        phoneSign = new();
        phoneUp = false;
        selfieMouseBlock = false;
        PhoneCollision(false);
        RestoreFaceAfterPhone();
        phoneStickHeld = phoneBarMoving = false;
        phoneStick = default;
        phoneBarPress = phoneBarDrag = null;
        if(CapturingKey == 18 && !settingsWindow.IsOpen) CancelCapture();   // (the aim key being set from the bar)
        myArmKnown = myBodyYawKnown = myPhoneKnown = phoneSettled = false;
        phoneCamWas = -1;
        phoneFramePan = default;
        phoneViewDistance = 1;
        phoneFrameRequest = null;
        mySign = 0;
        myFace = 0;
        phoneBackKept = phoneBackTurning = false;
        phoneTextOn = phoneTextTyping = false;   // (what it said is kept for next time)
        EndPhoneShake();
        lastSelfieOffset = null;   // (out again: "Me" from its own spot till the next selfie)
        EndSelfieCamera();
        ReleasePhoneCamera();
        SetPhonePivot(-1);
        RemovePhoneLight();
        phoneCameraMode = -1;
        phonePivotKnown = false;
        ShowGameUi(true);
        Log.Warning("[phone] put away");
    }

    // ------------------------------------------------------------------ the camera (UI thread)

    private bool phoneCamHeld, phoneUiHidden;
    private nint phoneCamera;
    private float camMinWas, camMaxWas, camDistanceWas, camTiltWas, camYawWas, camPitchWas;
    private bool phoneWasFirstPerson;
    // the phone's zoom: its own field of view (the wheel zooms it), the game's put back after
    private float fovWas, fovMinWas, fovMaxWas, fovAddedWas, fovSet = float.NaN, phoneFovNow;

    /// <summary>The camera's field of view (0: now, 1: least, 2: most, 3: added by the game's setting) - radians, where
    /// Cammy finds them (ClientStructs' own "FoV" isn't the one the game zooms).</summary>
    private static unsafe ref float CamFov(FFXIVClientStructs.FFXIV.Client.Game.Camera* camera, int which) =>
        ref *(float*)((byte*)camera + 0x130 + which * 4);

    // (kept well under 3.14 in all: past that the game lags / crashes in some weather - as Cammy warns)
    // (and as far as the zoom strip goes each way: 10x in, 0.5x out)
    private float PhoneFovLow => Math.Clamp(MathF.Min(MathF.Min(config.PhoneFovLeast, config.PhoneFovMost), PhoneZoomFov(PhoneZoomMost)), 0.05f, 2.5f);
    private float PhoneFovHigh => Math.Clamp(MathF.Max(MathF.Max(config.PhoneFovLeast, config.PhoneFovMost), PhoneZoomFov(PhoneZoomLeast)), 0.05f, 2.5f);

    private unsafe void HoldPhoneCamera(float distance) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(camera == null) return;
        if(!phoneCamHeld || phoneCamera != (nint)camera) {
            if(phoneCamHeld) ReleasePhoneCamera();
            if(zoomLocked) LockCameraZoom(false);   // (the leash's zoom hold let go first: what's kept is your own camera's)
            camMinWas = camera->MinDistance; camMaxWas = camera->MaxDistance; camDistanceWas = camera->Distance;
            camTiltWas = camera->TiltOffset;
            camYawWas = camera->DirH;
            camPitchWas = camera->DirV;
            phoneWasFirstPerson = *(int*)&camera->ZoomMode == 0;
            fovWas = CamFov(camera, 0); fovMinWas = CamFov(camera, 1); fovMaxWas = CamFov(camera, 2); fovAddedWas = CamFov(camera, 3);
            phoneFovNow = Math.Clamp(config.PhoneFovStart, PhoneFovLow, PhoneFovHigh);   // (each time it comes out: the default)
            phoneCamera = (nint)camera;
            phoneCamHeld = true;
            TakePhoneWheel();   // (nothing from before it came out)
            phoneWheelWanted = true;
        } else {
            // (something else changed them meanwhile - a camera plugin's profile (Cammy's), the game's own setting:
            // that's what's put back after, not what it was when the phone came out)
            if(camera->MinDistance != camMinSet) camMinWas = camera->MinDistance;
            if(camera->MaxDistance != camMaxSet) camMaxWas = camera->MaxDistance;
            if(camera->TiltOffset != 0) camTiltWas = camera->TiltOffset;
        }
        camera->MinDistance = camera->MaxDistance = distance;
        camera->Distance = camera->InterpDistance = distance;
        camMinSet = camera->MinDistance; camMaxSet = camera->MaxDistance;
        // the zoom: the wheel narrows (in) / widens (out) the phone's view, between the least and most set
        // (the wheel as the game's window got it - see PhoneMouse.cs: ImGui's own wheel never came while it was the
        // game's mouse; ImGui's when a plugin window has the mouse: that window scrolls, not the zoom)
        var io = ImGui.GetIO();
        var notches = TakePhoneWheel();
        var fovBefore = CamFov(camera, 0);
        // (Selfie: the wheel's the arm - the phone brought closer to your face / held further out, the arm bent to it;
        // the view's angle: its own slider by the bar. The rear lens: the wheel's still its zoom)
        var turned = io.WantCaptureMouse ? 0 : notches;
        if(phoneCam == 0) GlideSelfieDistance(turned, Math.Clamp(io.DeltaTime, 0, .1f));
        else GlidePhoneZoom(turned, Math.Clamp(io.DeltaTime, 0, .1f));
        phoneFovNow = Math.Clamp(phoneFovNow, PhoneFovLow, PhoneFovHigh);
        if(notches != 0 || io.MouseWheel != 0)
            Log.Warning(FormattableString.Invariant($"[phone] wheel {notches} (ImGui {io.MouseWheel}, ImGui has the mouse {io.WantCaptureMouse}) - view {fovBefore:0.###} -> {phoneFovNow:0.###}, least {CamFov(camera, 1):0.###} most {CamFov(camera, 2):0.###} added {CamFov(camera, 3):0.###}"));
        if(float.IsFinite(fovSet) && CamFov(camera, 1) != fovSet) fovMinWas = CamFov(camera, 1);   // (a camera profile changed it meanwhile)
        if(float.IsFinite(fovSet) && CamFov(camera, 2) != fovSet) fovMaxWas = CamFov(camera, 2);
        var fov = phoneFovNow;
        CamFov(camera, 1) = CamFov(camera, 2) = CamFov(camera, 0) = fov;
        if(CamFov(camera, 3) != 0) { fovAddedWas = CamFov(camera, 3); CamFov(camera, 3) = 0; }   // (the game's "field of view" setting: not on top)
        fovSet = fov;
        // (the game's "3rd Person Camera Angle" setting tips the view up / down off what it orbits: none while it's the
        // phone - it looks straight back at you, and where it sits is worked out from what it looks at)
        camera->TiltOffset = 0;
    }
    private float camMinSet, camMaxSet;

    private unsafe void ReleasePhoneCamera() {
        if(!phoneCamHeld) return;
        phoneCamHeld = false;
        phoneWheelWanted = false;
        // (the camera it was held on - another one in front since, a cutscene's: that one still, as in LockCameraZoom)
        var camera = (FFXIVClientStructs.FFXIV.Client.Game.Camera*)phoneCamera;
        if(camera == null) return;
        // (put back only what's still ours - changed by something else since (a camera profile), it's left as that is)
        if(camera->MinDistance == camMinSet) camera->MinDistance = camMinWas;
        if(camera->MaxDistance == camMaxSet) camera->MaxDistance = camMaxWas;
        camera->Distance = camera->InterpDistance = Math.Clamp(camDistanceWas, camera->MinDistance, MathF.Max(camera->MinDistance, camera->MaxDistance));
        if(camera->TiltOffset == 0) camera->TiltOffset = camTiltWas;
        if(float.IsFinite(camYawWas)) camera->DirH = camYawWas;
        if(float.IsFinite(camPitchWas) && camera->DirVMin <= camera->DirVMax)
            camera->DirV = Math.Clamp(camPitchWas, camera->DirVMin, camera->DirVMax);
        if(phoneWasFirstPerson && *(int*)&camera->ZoomMode == 1) *(int*)&camera->ZoomMode = 0;
        // (the view put back - what's still ours)
        if(float.IsFinite(fovSet)) {
            if(CamFov(camera, 1) == fovSet) CamFov(camera, 1) = fovMinWas;
            if(CamFov(camera, 2) == fovSet) CamFov(camera, 2) = fovMaxWas;
            if(CamFov(camera, 3) == 0) CamFov(camera, 3) = fovAddedWas;
            if(CamFov(camera, 0) == fovSet) CamFov(camera, 0) = Math.Clamp(fovWas, MathF.Min(CamFov(camera, 1), CamFov(camera, 2)), MathF.Max(CamFov(camera, 1), CamFov(camera, 2)));
            fovSet = float.NaN;
        }
    }

    /// <summary>The game's own UI hidden while you look through the phone (put back as it was after). Not its
    /// "shortcuts": hidden too, the game took commands as unavailable (/dance: "unavailable at this time").</summary>
    private unsafe void ShowGameUi(bool show) {
        if(!show) return;   // (not hidden any more: hidden, the game refused commands - /dance "unavailable at this time")
        if(show == !phoneUiHidden) return;
        if(!show && GameGui.GameUiHidden) return;   // (hidden already - by you: left as it is)
        var ui = FFXIVClientStructs.FFXIV.Client.UI.UIModule.Instance();
        if(ui == null) return;
        const FFXIVClientStructs.FFXIV.Client.UI.UiFlags all =
            FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Hud |
            FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Nameplates | FFXIVClientStructs.FFXIV.Client.UI.UiFlags.Chat |
            FFXIVClientStructs.FFXIV.Client.UI.UiFlags.ActionBars | FFXIVClientStructs.FFXIV.Client.UI.UiFlags.TargetInfo;
        ui->ToggleUi(all, show, true);
        phoneUiHidden = !show;
    }

    /// <summary>Every frame (UI): the camera held as the phone's, where the phone is, you turned to it.</summary>
    private unsafe void UpdatePhone() {
        ApplyFaces();   // (the face poses held - yours and pairs')
        UpdateTestClone();
        UpdateActors();
        FindCrowd();
        UpdateSceneAlign();   // (the actors of your own - Actors.cs)
        ForceStandardMovement(followingPair);   // (legacy movement: standard while the phone's out, put back after)
        selfieMouseBlock = phoneUp && phoneCam == 0 && !signGizmoBusy;   // (a sign's handle under the mouse: the right button's its own)
        var display = ImGui.GetIO().DisplaySize;
        if(display.Y > 0) phoneAspect = Math.Clamp(display.X / display.Y, .5f, 5f);
        // (and a right click there swaps the phone's hand - not over the plugin's own windows, nor with the grab keys
        // held: that's a grab with your right hand)
        var rightClicks = System.Threading.Interlocked.Exchange(ref phoneRightClicks, 0);
        if(phoneUp) FreePhoneHand();   // (nothing's held in the hand the phone's in)
        if(rightClicks > 0 && phoneUp && phoneCam == 0 && PhoneHandCanSwap && !signGizmoBusy && !selfieAiming && !ImGui.GetIO().WantCaptureMouse && !ComboDown(config.Key) && !ComboDown(config.GroupKey)) SwapPhoneHand();
        if(phoneUp && (Objects.LocalPlayer == null || BetweenAreas || Client.IsGPosing)) PutPhoneAway();
        PhoneCollision(phoneUp);   // (nothing in the camera's way while the phone's out - PhoneCollision.cs)
        if(!phoneUp) { phoneCameraMode = -1; phonePivotKnown = false; RemovePhoneLight(); return; }
        EnsurePhoneCameraHook();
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
        var still = selfVelocity.Length() < 0.4f;
        if(phoneCam != phoneCamWas) {
            phoneCamWas = phoneCam;
            phoneCamChangedAt = DateTime.UtcNow;
            phoneSentY = float.NaN;
            EndPhoneShake();
            phoneFrameRequest = phoneCam is 0 or 1 ? Vector2.Zero : null;
            phoneSettled = false;
        }
        if(phoneCam == 0) {
            // selfie: the camera's put on the phone (PhoneCamera.cs); you turn the game's camera as always - that's the
            // way out from your face the phone's held
            phoneBackKept = false;
            wanted = SelfieUi(me, toModel, still, dt);
            SetPhonePivot(0);
            ApplyPhoneFrame();
            PlacePhoneLight(myFaceAt - (CameraAt(out var lensAt) ? lensAt : myFaceAt));
        } else if(phoneCam == 1) {
            // the back camera: the camera on the phone looking out, the phone held out in front - you turned the way it looks
            EndSelfieCamera();
            phoneBackKept = true;
            if(myBodyYawKnown) { AimBackPhone(); ShakeBackPhone(self.Position, dt); }
            SetPhonePivot(1);
            ApplyPhoneFrame();
            PlacePhoneLight(CameraLookDirection());
            // Let the view turn around before following it. Otherwise the first
            // frame of Back turns the character to face the old selfie camera.
            // (only stood on your own feet: sat, asleep, in an emote you stay as you are)
            if(phoneSettled && phoneTurnFree && phoneWalkSpeed < .4f && still && CameraLookYaw() is { } lookYaw)
                me->SetRotation(BackPhoneTurn(me->Rotation, lookYaw, dt));
            wanted = BackPhoneSpot();
        } else {
            // "look at me": the camera's yours - the phone up in front, a little to the side, as for a selfie
            EndSelfieCamera();
            ReleasePhoneCamera();
            SetPhonePivot(-1);
            RemovePhoneLight();
            ShowGameUi(true);
            wanted = PhoneForRemote ? SpotOf(config.PhoneRemote) : PhoneFilming ? BackPhoneSpot() : lastSelfieOffset is { } left ? SeenSpot(left) : MeSpot;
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

    /// <summary>The camera's place round what it looks at, as it is now (world): the way out to it, and that point.</summary>
    private static unsafe bool CameraOrbit(out Vector3 way, out Vector3 target) {
        way = default; target = default;
        var manager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance();
        if(manager == null || manager->CurrentCamera == null) return false;
        var camera = manager->CurrentCamera;
        var from = (Vector3)((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position;
        target = camera->LookAtVector;
        var o = from - target;
        if(o.LengthSquared() < 1e-8f || !float.IsFinite(o.X)) return false;
        way = Vector3.Normalize(o);
        return true;
    }

    /// <summary>How far along the ray from <paramref name="from"/> (way: unit) it meets the ball round <paramref name="centre"/>
    /// - the far side; missing it, the nearest the ray gets.</summary>
    private static float RayToBall(Vector3 from, Vector3 way, Vector3 centre, float radius) {
        var b = Vector3.Dot(way, from - centre);
        var c = (from - centre).LengthSquared() - radius * radius;
        var disc = b * b - c;
        return disc < 0 ? -b : -b + MathF.Sqrt(disc);
    }

    // the selfie, as phone games do it: the phone held out in front of your face ("Me"'s distance), the camera ON the
    // phone looking at you (PhoneCamera.cs puts it there). You turn the game's camera as always - its way round you is
    // the way out from your face the phone's held; the wheel brings it closer / further.
    private float selfieFar = 1;
    private bool selfieStarted;
    private Vector3 SelfieHold => new(0, MyPhonePose.HoldUp, MyPhonePose.HoldForward);
    private float SelfieReach => Math.Clamp(MyPhonePose.Reach, 0.1f, 1f) * selfieFar;
    private Vector3 myShoulderAt, myLiveOffset, myChestUp = Vector3.UnitY, myPhoneUp = Vector3.UnitY;
    private float myArmReach;
    private volatile bool myArmKnown;

    /// <summary>The phone arm's reach (model space): its shoulder, and how far out from it the phone is held - the arm's
    /// length (upper arm, forearm, the hand to the phone's middle) times how stretched it's set to be (the wheel too).</summary>
    private unsafe bool ArmReach(hkaPose* pose, Body body, int upper, int fore, int hand, out Vector3 shoulder, out float reach) {
        reach = 0;
        if(!Read(pose, upper, out shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return false;
        var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist) + 0.08f;
        reach = arm * Math.Clamp(MyPhonePose.ArmStretch * selfieFar, 0.3f, 1.05f);
        return reach > 0.05f;
    }

    /// <summary>Selfie: the arm and phone moved off where the camera is (your body's frame: + to your left, up, forward) -
    /// the camera stays put. Down: the phone held low, by your belly.</summary>
    private Vector3 SelfieArmShift => new(config.PhoneArmSide, -config.PhoneArmDown, config.PhoneArmForward);

    /// <summary>Arm's length at this height: swung down low, the arm reaches further down (the phone by your belly,
    /// looking up at you) - up to "further when low" times at the lowest it goes.</summary>
    private float SelfieReachAt(Vector3 way) {
        var pitch = MathF.Asin(Math.Clamp(way.Y, -1, 1));
        if(pitch >= 0 || SelfieMostDown < 0.01f) return SelfieReach;
        var low = Math.Clamp(-pitch / SelfieMostDown, 0, 1);
        return SelfieReach * (1 + (Math.Clamp(config.PhoneSelfieLowFar, 0.5f, 2.5f) - 1) * low * low);
    }
    // (how far round the phone goes in a selfie - each side of your face, above it, below it: the camera's kept inside)
    // (past a quarter turn now: the back turns toward the phone too, so the arm and neck haven't it all to do)
    private float SelfieMostLeft => Math.Clamp(phoneCam == 0 && SelfieStickOn ? StickRoundMost : config.PhoneSelfieLeft, 0, StickRoundMost) * MathF.PI / 180;     // (the phone hand's side - your left, mirrored in the right hand)
    // (on the stick: all the way behind you and a little past, from either side - the same each way)
    private const float StickRoundMost = 200;
    private float SelfieMostRight => Math.Clamp(phoneCam == 0 && SelfieStickOn ? StickRoundMost : config.PhoneSelfieRight, 0, StickRoundMost) * MathF.PI / 180;
    private float SelfieMostUp => Math.Clamp(config.PhoneSelfieUp, 0, 89) * MathF.PI / 180;
    private float SelfieMostDown => Math.Clamp(config.PhoneSelfieDown, 0, 89) * MathF.PI / 180;

    /// <summary>The way out from the face (model space, the body's frame) kept where an arm reaches: so far round each side, so far up / down.</summary>
    private Vector3 KeptInReach(Vector3 way) {
        way = SafeNormal(way, Vector3.UnitZ);
        // (model +X: your left - the phone hand's side "left" is set for; in the right hand: mirrored)
        // (past straight behind you: on the side it came round)
        var yaw = selfieRound + WrapAngle(MathF.Atan2(way.X, way.Z) - selfieRound);
        yaw = config.PhoneRightHand ? Math.Clamp(yaw, -SelfieMostLeft, SelfieMostRight) : Math.Clamp(yaw, -SelfieMostRight, SelfieMostLeft);
        var pitch = Math.Clamp(MathF.Asin(Math.Clamp(way.Y, -1, 1)), -SelfieMostDown, SelfieMostUp);
        return new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
    }

    // aiming the selfie (the aim key held): the phone stays where it's held, only its view turns - down over your body,
    // off to a side. Let go: the view kept that far off, the phone goes round as before. A tap: the view swings back onto
    // your face, the phone staying where it is
    private volatile bool selfieAiming;
    private volatile float phoneAspect = 16f / 9;
    private float selfieAimYaw, selfieAimPitch;           // (the view turned off the phone's way out from your face - radians, the body's frame)
    private float selfieAimHoldYaw, selfieAimHoldPitch;   // (aiming: the way the phone's held - frozen)
    private DateTime selfieAimPressedAt, selfieAimReturnAt;
    private float selfieAimYawAtPress, selfieAimPitchAtPress;
    private bool selfieAimReturning;                      // (tapped: the view swinging back onto your face, the phone still held where it was)
    private bool selfieAimKeyWas, selfieAimOtherKey;      // (the key last frame - only a press starts aiming; another key down meanwhile: not a tap)
    private volatile float phoneSelfieZoom;               // (the selfie camera's distance out from what it orbits)
    private const float SelfieAimMost = 80f * MathF.PI / 180, CameraPitchMost = 89f * MathF.PI / 180;
    private bool SelfieAimed => selfieAiming || selfieAimYaw != 0 || selfieAimPitch != 0;

    private static Vector3 FromYawPitch(float yaw, float pitch) {
        pitch = Math.Clamp(pitch, -CameraPitchMost, CameraPitchMost);
        return new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
    }

    /// <summary>The way out from your face the phone's held (body frame), for the camera's way round you (body frame): that
    /// way less the aim, kept where an arm reaches - aiming: where it was when the key went down.</summary>
    private Vector3 SelfieHoldWay(Vector3 cameraWay) {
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

    // the selfie camera turns with your body (you turning, a dance spinning you): the body's turn since last frame is put
    // on the game camera's own turn - it stays where it was round you, the phone with it. Which way round the game's turn
    // goes is learned from your own turning of it (its turn vs where it went), till then the usual way
    private float myBodyYaw, lastBodyYaw, lastDirH, lastOrbitYaw;
    private bool myBodyYawKnown, selfieTurnStarted;
    private int cameraTurnSign = 1, cameraTurnVotes;
    private float selfieRound;   // (the camera's way round you, - or + past half a turn: which side it came round)
    private readonly Dictionary<nint, float> phoneRound = new();   // (...each phone's, for how its holder's turned)

    /// <summary>An angle as the turn on from the last one: past half a turn it goes on, not over to the other side - till
    /// it's further than anyone turns.</summary>
    private static float RoundFrom(float last, float now) {
        var on = last + WrapAngle(now - last);
        return MathF.Abs(on) <= (StickRoundMost + 25) * MathF.PI / 180 ? on : WrapAngle(now);
    }

    private unsafe Vector3 SelfieUi(GameObjectStruct* me, Quaternion toModel, bool still, float dt) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        phoneAimClaim = config.PhoneAimKey;   // (in Selfie: the aim key's own - the other keys on it off)
        var aimDown = !signGizmoBusy && (phoneStickHeld || config.PhoneAimKey != 0 && CapturingKey == 0 && ComboDown(config.PhoneAimKey));
        if(!selfieStarted) {
            selfieStarted = true; selfieFar = 1; selfieTurnStarted = false; selfieRound = 0;
            selfieAiming = selfieAimReturning = false; selfieAimYaw = selfieAimPitch = 0;   // (each selfie starts on your face)
            selfieAimKeyWas = aimDown;   // (the key already held as it opens - Shift for something else: not a press)
            if(camera != null) {
                selfieVMinWas = camera->DirVMin; selfieVMaxWas = camera->DirVMax; selfieLimitCamera = (nint)camera;
                selfieUpSet = -selfieVMinWas; selfieDownSet = selfieVMaxWas;   // (nothing of ours on it yet)
            }
        }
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
            selfieAimYawAtPress = WrapAngle(MathF.Atan2(bodyWay.X, bodyWay.Z) - selfieAimHoldYaw);
            selfieAimPitchAtPress = MathF.Asin(Math.Clamp(bodyWay.Y, -1, 1)) - selfieAimHoldPitch;
            selfieAimOtherKey = false;
            selfieAiming = true;
        } else if(aimDown && selfieAiming && !selfieAimReturning && !selfieAimOtherKey) {
            // (another key pressed with it - Shift + 1 on a hotbar: letting go isn't a tap)
            var ownKey = SplitCombo(config.PhoneAimKey).Key;
            foreach(var key in Keys.GetValidVirtualKeys())
                if(key != ownKey && ModFlag(key) == 0 && !MouseKey(key) && Keys[key]) { selfieAimOtherKey = true; break; }
        } else if(!aimDown && selfieAiming && !selfieAimReturning) {
            var tap = !selfieAimOtherKey && (DateTime.UtcNow - selfieAimPressedAt).TotalSeconds < 0.3 &&
                MathF.Abs(WrapAngle(selfieAimYaw - selfieAimYawAtPress)) < 0.02f && MathF.Abs(selfieAimPitch - selfieAimPitchAtPress) < 0.02f;
            if(!tap || MathF.Abs(selfieAimYaw) < 0.01f && MathF.Abs(selfieAimPitch) < 0.01f) {
                // (let go - or tapped already on your face: as the return ends, less than that is none)
                selfieAiming = false;
                if(tap) selfieAimYaw = selfieAimPitch = 0;
            } else {
                // tapped: the phone kept where it's held, the camera turned back by the aim (DirV is minus the height turn) -
                // it ends once the camera's there (below)
                selfieAimReturning = true;
                selfieAimReturnAt = DateTime.UtcNow;
                if(camera != null) {
                    var back = WrapAngle(cameraTurnSign * -selfieAimYaw);
                    camera->DirH = WrapAngle(camera->DirH + back);
                    lastDirH = WrapAngle(lastDirH + back);   // (not your turn: nothing learnt from it)
                    camera->DirV = Math.Clamp(camera->DirV + selfieAimPitch, camera->DirVMin, camera->DirVMax);
                }
            }
        }
        // up / down: the camera's own limits (its height turn: less is higher up) - so far above your face, so far below
        // (aiming: so far either side of the way it's held; aimed: the usual, turned by the aim)
        if(camera != null && (nint)camera == selfieLimitCamera) {
            // (changed by something else meanwhile - a camera profile: that's what's put back after)
            if(camera->DirVMin != -selfieUpSet) selfieVMinWas = camera->DirVMin;
            if(camera->DirVMax != selfieDownSet) selfieVMaxWas = camera->DirVMax;
            var most = selfieAiming ? selfieAimHoldPitch + SelfieAimMost : SelfieMostUp + selfieAimPitch;
            var least = selfieAiming ? selfieAimHoldPitch - SelfieAimMost : -SelfieMostDown + selfieAimPitch;
            camera->DirVMin = -Math.Clamp(most, -CameraPitchMost, CameraPitchMost);
            camera->DirVMax = -Math.Clamp(least, -CameraPitchMost, CameraPitchMost);
            selfieUpSet = -camera->DirVMin; selfieDownSet = camera->DirVMax;
            camera->DirV = Math.Clamp(camera->DirV, camera->DirVMin, camera->DirVMax);
        }
        var io = ImGui.GetIO();
        // (the wheel zooms the phone's view now - HoldPhoneCamera - not the arm)
        if(camera != null && myBodyYawKnown && CameraOrbit(out var worldWay, out _)) {
            var orbitYaw = MathF.Atan2(worldWay.X, worldWay.Z);
            if(selfieTurnStarted) {
                // (learning: the camera's turn moved by you vs where it went round)
                var turned = WrapAngle(camera->DirH - lastDirH);
                var went = WrapAngle(orbitYaw - lastOrbitYaw);
                // the body's turn since last frame: the camera turned with it
                var bodyTurned = WrapAngle(myBodyYaw - lastBodyYaw);
                // (learnt only while the body's still - then all the camera's turn is yours)
                if(MathF.Abs(bodyTurned) < 0.002f && MathF.Abs(turned) > 0.01f && MathF.Abs(went) > 0.01f && MathF.Abs(MathF.Abs(turned) - MathF.Abs(went)) < 0.3f * MathF.Abs(turned)) {
                    var sign = MathF.Sign(turned) == MathF.Sign(went) ? 1 : -1;
                    cameraTurnVotes = sign == cameraTurnSign ? 0 : cameraTurnVotes + 1;
                    if(cameraTurnVotes >= 8) { cameraTurnSign = sign; cameraTurnVotes = 0; }
                }
                if(MathF.Abs(bodyTurned) > 1e-5f && MathF.Abs(bodyTurned) < 1.5f) camera->DirH = WrapAngle(camera->DirH + cameraTurnSign * bodyTurned);
                // left / right: kept so far round each side of your face (from the way your body faces)
                // (on from last frame's: past straight behind you it's still the side it came round)
                var round = selfieRound += WrapAngle(orbitYaw + bodyTurned - myBodyYaw - selfieRound);
                if(!SelfieAimed) {
                    // (+: round to your left - the phone hand's side; in the right hand: the limits swapped too)
                    var kept = config.PhoneRightHand ? Math.Clamp(round, -SelfieMostLeft, SelfieMostRight) : Math.Clamp(round, -SelfieMostRight, SelfieMostLeft);
                    selfieRound = kept;
                    if(kept != round) camera->DirH = WrapAngle(camera->DirH + cameraTurnSign * (kept - round));
                } else {
                    // (aiming: so far either side of the way it's held; aimed: the usual, turned by the aim - kept from their
                    // middle, so a limit past half a turn doesn't wrap the wrong way)
                    var (lo, hi) = selfieAiming ? (selfieAimHoldYaw - SelfieAimMost, selfieAimHoldYaw + SelfieAimMost)
                        : config.PhoneRightHand ? (-SelfieMostLeft + selfieAimYaw, SelfieMostRight + selfieAimYaw) : (-SelfieMostRight + selfieAimYaw, SelfieMostLeft + selfieAimYaw);
                    var middle = (lo + hi) / 2;
                    var rel = WrapAngle(round - middle);
                    var relKept = Math.Clamp(rel, lo - middle, hi - middle);
                    if(relKept != rel) camera->DirH = WrapAngle(camera->DirH + cameraTurnSign * (relKept - rel));
                }
            }
            // (aiming: the view's turn off the way the phone's held - from the camera as it is, as the camera's hook and the
            // arm read it: let go, nothing jumps. Kept to the stops - read before this frame's clamp, it can be a little past)
            if(selfieAiming) {
                selfieAimYaw = Math.Clamp(WrapAngle(orbitYaw - myBodyYaw - selfieAimHoldYaw), -SelfieAimMost, SelfieAimMost);
                selfieAimPitch = Math.Clamp(MathF.Asin(Math.Clamp(worldWay.Y, -1, 1)) - selfieAimHoldPitch,
                    MathF.Max(-SelfieAimMost, -CameraPitchMost - selfieAimHoldPitch), MathF.Min(SelfieAimMost, CameraPitchMost - selfieAimHoldPitch));
            }
            lastBodyYaw = myBodyYaw;
            lastDirH = camera->DirH;
            lastOrbitYaw = orbitYaw;
            selfieTurnStarted = true;
        }
        // (tapped: done once the camera's back on your face - or after half a second, whatever it got to: within a couple of
        // degrees that's on your face, further off it's kept as an aim - nothing jumps)
        if(selfieAimReturning && (MathF.Abs(selfieAimYaw) < 0.01f && MathF.Abs(selfieAimPitch) < 0.01f || (DateTime.UtcNow - selfieAimReturnAt).TotalSeconds >= 0.5)) {
            selfieAiming = selfieAimReturning = false;
            if(MathF.Abs(selfieAimYaw) < 2f * MathF.PI / 180 && MathF.Abs(selfieAimPitch) < 2f * MathF.PI / 180) selfieAimYaw = selfieAimPitch = 0;
        }
        var way = SafeNormal(Vector3.Transform(GameCameraWay, toModel), Vector3.UnitZ);
        var held = SelfieHoldWay(way);
        return myArmKnown ? myLiveOffset : SelfieHold + held * SelfieReachAt(held);
    }

    private float selfieVMinWas, selfieVMaxWas, selfieUpSet, selfieDownSet;
    private nint selfieLimitCamera;

    private unsafe void EndSelfieCamera() {
        phoneAimClaim = 0;
        if(!selfieStarted) return;
        selfieStarted = false;
        selfieAiming = selfieAimReturning = false;
        selfieAimYaw = selfieAimPitch = 0;
        var camera = (FFXIVClientStructs.FFXIV.Client.Game.Camera*)selfieLimitCamera;   // (the one it was held on, in front now or not)
        if(camera == null) return;
        if(camera->DirVMin == -selfieUpSet) camera->DirVMin = selfieVMinWas;
        if(camera->DirVMax == selfieDownSet) camera->DirVMax = selfieVMaxWas;
        if(camera->DirVMin <= camera->DirVMax) camera->DirV = Math.Clamp(camera->DirV, camera->DirVMin, camera->DirVMax);
    }

    private static unsafe Vector3 CameraLookDirection() {
        var manager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance();
        if(manager == null || manager->CurrentCamera == null) return Vector3.UnitZ;
        var camera = manager->CurrentCamera;
        var from = (Vector3)((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position;
        return SafeNormal((Vector3)camera->LookAtVector - from, Vector3.UnitZ);
    }

    /// <summary>Added to your state: your phone out, where it is (from your head), its look.</summary>
    private string PhoneState() {
        if(!phoneUp) return string.Empty;
        // After a selfie, Me keeps the last pose shown to pairs.
        var selfie = phoneCam == 0 && myArmKnown && float.IsFinite(myLiveOffset.X);
        // (from a selfie: held as "Others see" sets it - your own selfie screen keeps Selfie's)
        var me = selfie ? SeenSpot(myLiveOffset) : PhoneFilming || phoneCam == 0 ? phoneOffset :
            PhoneForRemote ? SpotOf(config.PhoneRemote) : MeFromSelfie ? SeenSpot(lastSelfieOffset!.Value) : MeSpot;
        var holding = phoneCam == 0 || MeFromSelfie ? config.PhoneSeen : MyPhonePose;
        // (and how "Me" holds it - the arm, hand, fingers, head - and the phone's size: pairs pose you as you set it)
        // (only what differs from that set's defaults - pairs have the defaults themselves: as it comes, nothing's sent)
        var seen = phoneCam == 0 || MeFromSelfie;
        var (now, stamp) = phoneSaid.Of(new(me, SelfieStickOn ? myStickVec : null, SelfieStickOn ? myStickSwing : StickSwingUsual,
            (seen || PhoneFilming) && !PhoneForRemote && myPhoneFaces is { } f && float.IsFinite(f.X + f.Y + f.Z) ? f : null), PhoneClock);
        var s = now.At;
        var values = holding.ToSync();
        var defaults = (seen ? PhonePose.WireSeen() : PhonePose.WireMe()).ToSync();
        var diff = new System.Text.StringBuilder();
        for(var i = 0; i < values.Length; i++)
            if(MathF.Abs(values[i] - defaults[i]) > 1e-4f)
                diff.Append(diff.Length > 0 ? "," : string.Empty).Append(i).Append(',').Append(values[i].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        var text = new System.Text.StringBuilder(FormattableString.Invariant($",\"ph\":[{s.X:0.###},{s.Y:0.###},{s.Z:0.###}],\"pht\":{stamp % 1e6:0.###},\"phk\":\"{PhoneLook}\""));
        if(PhoneForRemote) {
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
        if(PhoneFilming) text.Append(",\"phr\":1");   // (filming with it: the head and eyes on its screen)
        if(MathF.Abs(config.PhoneSize - 1) > 1e-4f) text.Append(FormattableString.Invariant($",\"phz\":{config.PhoneSize:0.###}"));
        if(config.PhoneRightHand) text.Append(",\"phs\":1");
        if(now.Stick is { } st) text.Append(FormattableString.Invariant($",\"phx\":[{st.X:0.###},{st.Y:0.###},{st.Z:0.###}],\"phy\":{now.Swing:0.###}"));
        if(now.Faces is { } faces) text.Append(FormattableString.Invariant($",\"phf\":[{faces.X:0.###},{faces.Y:0.###},{faces.Z:0.###}]"));
        return text.ToString();
    }

    /// <summary>How a pair's hold is drawn now: eased toward how they say they hold it.</summary>
    private PhonePose? RemoteHeldShown(nint actor) =>
        RemoteFor(actor) is { PhoneHeld: { } held } r ? r.PhoneHeldShown is { } shown ? PhonePose.FromSync(shown, held) : held : null;

    /// <summary>The phone's size in this one's hand: a pair's as they set it (if their plugin says), else yours.</summary>
    private float PhoneSizeOf(nint holder) =>
        SelfActor() is { } me && me.Address == holder ? config.PhoneSize : RemoteFor(holder) is { } r && float.IsFinite(r.PhoneSize) ? r.PhoneSize : config.PhoneSize;

    private void ReceivePhone(RemotePlayer remote, System.Text.Json.JsonElement d) {
        var wasUp = remote.PhoneUp;
        remote.PhoneUp = false;
        if(!wasUp) remote.PhoneGlide.Clear();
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
            remote.PhoneHeld = PhonePose.FromSync(values, baseSet);   // (a slot missing: as it comes - not as you have yours)
        } else if(!d.TryGetProperty("phd", out _)) {
            // An unmodified legacy preset can use the updated portrait grip.
            remote.PhoneHeld = seen ? PhonePose.SeenDefault() : PhonePose.MeDefault();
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
            remote.PhoneHeld = PhonePose.FromSync(values, baseSet);
        }
        remote.PhoneHand = Int(d, "phs", 0) == 1 ? 1 : 0;
        Vector3? stick = d.TryGetProperty("phx", out var sx) && sx.ValueKind == System.Text.Json.JsonValueKind.Array && sx.GetArrayLength() == 3 &&
            sx[0].NumSingle(out var sx0) && sx[1].NumSingle(out var sx1) && sx[2].NumSingle(out var sx2) &&
            float.IsFinite(sx0) && float.IsFinite(sx1) && float.IsFinite(sx2)
            ? Vector3.Clamp(new Vector3(sx0, sx1, sx2), new Vector3(-1.6f), new Vector3(1.6f)) : null;
        var elbow = d.TryGetProperty("phy", out var sw) && sw.NumSingle(out var swung) && float.IsFinite(swung) ? Math.Clamp(swung, -2f, 2.5f) : StickSwingUsual;
        Vector3? faces = d.TryGetProperty("phf", out var pf) && pf.ValueKind == System.Text.Json.JsonValueKind.Array && pf.GetArrayLength() == 3 &&
            pf[0].NumSingle(out var pf0) && pf[1].NumSingle(out var pf1) && pf[2].NumSingle(out var pf2) &&
            float.IsFinite(pf0) && float.IsFinite(pf1) && float.IsFinite(pf2)
            ? Vector3.Clamp(new Vector3(pf0, pf1, pf2), new Vector3(-1), new Vector3(1)) : null;
        remote.PhoneGlide.Say(new(spot, stick, elbow, faces), PhoneClock, d.TryGetProperty("pht", out var pt) && pt.NumDouble(out var stamp) ? stamp : double.NaN);
        remote.PhoneFilming = Int(d, "phr", 0) == 1;
        remote.PhoneLevel = remote.PhoneFilming || seen && Int(d, "phb", 0) != 1;
        remote.PhoneSize = d.TryGetProperty("phz", out var z2) && z2.NumSingle(out var size) && float.IsFinite(size) ? Math.Clamp(size, 0.4f, 3f) : 1f;   // (not said: as it comes)
        remote.PhoneLook = TypePart(look) == PhoneType && HandlePart(look) is { } c ? LookKey(PhoneType, "silver", c) : LookKey(PhoneType, "silver", new Vector3(1f, 0.74545455f, 0.9884299f));
        remote.PhoneUp = true;
    }

    // ------------------------------------------------------------------ the arm and the phone (bone update)

    /// <summary>Every frame, with the leashes: the phones up - the arm holding it, the phone in the hand, the head
    /// turned to look at it (selfie: at the camera - it's where the phone is).</summary>
    // (each phone as put in its hand this frame - whoever's posed after that (carried: Carry.cs) takes it along)
    private readonly Dictionary<nint, (nint Phone, Vector3 At, Quaternion Turn)> phonePlaced = new();

    private readonly List<(nint Who, Vector3 Offset, string Look, bool Show)> phonesWanted = new();

    private void ApplyPhones(HashSet<nint> posed) {
        phonePlaced.Clear();
        stickEnds.Clear();
        phonesWanted.Clear();
        if(SelfActor() is { } self && phoneUp) phonesWanted.Add((self.Address, phoneOffset, PhoneLook, phoneCam == 2));
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.PhoneUp && ObjectAlive(remote.Owner)) {
                // (played back between the spots they say, all of it together - PhoneGlide.cs)
                if(remote.PhoneGlide.Now(PhoneClock) is not { } glide) continue;
                var dtNow = Math.Clamp(lastDt, 0, 0.1f);
                (remote.PhoneOffsetShown, remote.PhoneStick, remote.PhoneStickSwing, remote.PhoneFaces) = (glide.At, glide.Stick, glide.Swing, glide.Faces);
                remote.PhoneLevelShown += ((remote.PhoneLevel ? 1 : 0) - remote.PhoneLevelShown) * (1 - MathF.Exp(-dtNow * 8));
                // (how they hold it: eased too - a mode change, a setting moved: no snap)
                if(remote.PhoneHeld is { } heldTo) {
                    var to = heldTo.ToSync();
                    if(remote.PhoneHeldShown is not { } shownHold || shownHold.Length != to.Length) remote.PhoneHeldShown = to;
                    else {
                        var k = 1 - MathF.Exp(-dtNow * 8);
                        for(var i = 0; i < to.Length; i++) shownHold[i] += (to[i] - shownHold[i]) * k;
                    }
                } else remote.PhoneHeldShown = null;
                phonesWanted.Add((remote.Owner, remote.PhoneOffsetShown, remote.PhoneLook, true));
            }
        foreach(var (who, _, _, _) in phonesWanted) if(!phoneWeight.ContainsKey(who)) phoneWeight[who] = 0;
        var recorded = new List<nint>();
        phonesLate.Clear();
        lock(eyeTargetsLock) eyeTargetsNext.Clear();
        foreach(var who in new List<nint>(phoneWeight.Keys)) {
            if(!ObjectAlive(who) || !PhoneLate(who)) { ApplyPhone(who, recorded, posed); continue; }
            // (a kiss or a DPS moves them yet this frame: after it - what they hold not taken for left lying about)
            phonesLate.Add(who);
            if(phonesWanted.Find(w => w.Who == who) is not { Who: not 0 } late) continue;
            if(LeashActorOf(who, StickSlot) is var rod and not 0 && StickVecOf(who) != null) posed.Add(rod);
            if(late.Show && LeashActorOf(who, PhoneSlot) is var phone and not 0) posed.Add(phone);
        }
        lock(eyeTargetsLock) (eyeTargets, eyeTargetsNext) = (eyeTargetsNext, eyeTargets);
        RecordPhones(recorded);
    }

    /// <summary>(After the kisses, their legs and the mouths' DPS) the phones of those they moved.</summary>
    private void ApplyPhonesLate() {
        if(phonesLate.Count == 0) return;
        var recorded = new List<nint>();
        lock(eyeTargetsLock) eyeTargetsNext.Clear();
        foreach(var who in phonesLate) ApplyPhone(who, recorded, new HashSet<nint>());
        phonesLate.Clear();
        lock(eyeTargetsLock) foreach(var (who, at) in eyeTargetsNext) eyeTargets[who] = at;
        RecordPhones(recorded);
    }

    /// <summary>The arms as we leave them: what Customize+ does to them after is measured next frame, and undone.</summary>
    private void RecordPhones(List<nint> recorded) {
        if(recorded.Count == 0) return;
        var all = new List<nint>(deltaActors);
        foreach(var who in recorded) { RecordPre(who); if(!all.Contains(who)) all.Add(who); }
        deltaActors = all.ToArray();
    }

    private unsafe void ApplyPhone(nint who, List<nint> recorded, HashSet<nint> posed) {
        var item = phonesWanted.Find(w => w.Who == who);
        var up = item.Who != 0;
        if(!phoneArms.TryGetValue(who, out var arm)) phoneArms[who] = arm = new PhoneArm();
        PhoneArmStep(arm, PhoneSideOf(who), up, lastDt);
        var w = phoneWeight[who] = arm.Whole.At;
        if(!ObjectAlive(who)) { phoneWeight.Remove(who); phoneArms.Remove(who); phoneWrists.Remove(who); phoneHips.Remove(who); phoneTwist.Remove(who); phoneFace.Remove(who); phoneRound.Remove(who); return; }
        var offset = up ? item.Offset : arm.Offset ?? MeSpot;
        // (yours, selfie: worked out here from the camera as it is this very frame - not last frame's)
        var live = up && phoneCam == 0 && gameCameraKnown && SelfActor() is { } liveSelf && liveSelf.Address == who;
        var hand = PoseArmWithPhone(who, offset, arm, w <= 0 && !up, live);
        if(SelfActor() is { } meNow && meNow.Address == who) { myPhoneKnown = hand != null && up; if(hand is { } mine) myPhoneAt = mine.At; }
        if(w <= 0 && !up) { phoneWeight.Remove(who); phoneArms.Remove(who); phoneWrists.Remove(who); phoneHips.Remove(who); phoneTwist.Remove(who); phoneFace.Remove(who); phoneRound.Remove(who); return; }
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
            WantLeashActor(who, StickSlot, StickLookOf(item.Look));
            var rod = LeashActorOf(who, StickSlot);
            if(rod != 0 && PlaceStick(rod, who, grip.At, stick.End)) posed.Add(rod);
            if(!item.Show) return;
            WantLeashActor(who, PhoneSlot, item.Look);
            var onStick = LeashActorOf(who, PhoneSlot);
            if(onStick != 0 && PlacePhone(onStick, who, stick.PhoneAt, stick.PhoneTurn)) { posed.Add(onStick); phonePlaced[who] = (onStick, stick.PhoneAt, stick.PhoneTurn); }
            return;
        }
        if(!up || !item.Show) return;   // (yours in Selfie / Back: the camera's on it - no phone made at all, none left lying about)
        // the phone itself: on its stand-in's first bone, in the hand
        WantLeashActor(who, PhoneSlot, item.Look);
        var phone = LeashActorOf(who, PhoneSlot);
        if(phone == 0 || hand is not { } h) return;
        if(PlacePhone(phone, who, h.At, h.Turn)) { posed.Add(phone); phonePlaced[who] = (phone, h.At, h.Turn); }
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
        var grip = new (string, string, Vector3)[PhoneJoints.Length];
        for(var i = 0; i < grip.Length; i++) {
            var (joint, next, way) = PhoneJoints[i];
            var bend = joint.StartsWith("j_oya") ? p.ThumbBend : p.FingerBend;
            var bent = Vector3.Lerp(Vector3.UnitX, way, Math.Clamp(bend, 0, 6));
            if(joint.StartsWith("j_oya")) bent.Z += p.ThumbAcross;
            grip[i] = (joint, next, SafeNormal(bent, way));
        }
        return grip;
    }

    private static Quaternion Degrees(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);

    private readonly Dictionary<nint, HandHold> phoneWrists = new();
    private readonly Dictionary<nint, HandHold> selfieSignWrists = new();
    private static HandHold PhoneWrist(Dictionary<nint, HandHold> cache, nint actor, int side) {
        if(!cache.TryGetValue(actor, out var wrist) || wrist.Side != side)
            cache[actor] = wrist = new HandHold { Side = side };
        return wrist;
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

    /// <summary>The left arm up holding the phone at <paramref name="offset"/> from the head (model space) - the screen
    /// toward the face - and the head (the neck, the chest a little) turned to look at it. Returns where the phone is in
    /// the hand (world) and its turn.</summary>
    private unsafe (Vector3 At, Quaternion Turn)? PoseArmWithPhone(nint actor, Vector3 offset, PhoneArm rising, bool done, bool liveSelfie = false) {
        var weight = rising.Whole.Share;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return null;
        var body = HandBody(actor);
        var phoneSide = PhoneSideOf(actor);
        var s = SideName[phoneSide];
        int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
        int chestIndex = BoneIndex(body, pose, "j_sebo_c"), neckIndex = BoneIndex(body, pose, "j_kubi"), headIndex = BoneIndex(body, pose, "j_kao");
        if(upper < 0 || fore < 0 || hand < 0 || headIndex < 0) return null;
        // (how it's held: yours - the mode's own set; a pair's - as "Me")
        var p = SelfActor() is { } poseSelf && poseSelf.Address == actor ? MyPhonePose : RemoteHeldShown(actor) ?? config.PhoneMe;
        var touched = new HashSet<int>();
        var starts = new Dictionary<int, hkQsTransformf>();
        var trees = new List<int>(Subtree(body, pose, upper));
        // (from the lower back up: the back turns toward a phone held far round to one side - below)
        var spineIndex = BoneIndex(body, pose, TwistJoints[0]);
        trees.AddRange(Subtree(body, pose, spineIndex >= 0 ? spineIndex : chestIndex >= 0 ? chestIndex : neckIndex >= 0 ? neckIndex : headIndex));
        // (the hips turn too, standing free - the legs with them; and back, once they're not)
        var hipsIndex = BoneIndex(body, pose, "n_hara");
        var filming = SelfActor() is { } filmSelf && filmSelf.Address == actor ? PhoneFilming : RemoteFor(actor)?.PhoneFilming == true;
        var hipsFree = p.Look && !filming && hipsIndex >= 0 && PhoneHipsFree(actor);
        var hipsHad = phoneHips.TryGetValue(actor, out var hipsWas) ? hipsWas : 0f;
        // (picked up: the hips are the carry's at once - no feet to keep on the ground)
        var inCarry = InCarry(actor);
        if(inCarry && hipsHad != 0) {
            if(phoneTwist.TryGetValue(actor, out var twistAll)) phoneTwist[actor] = twistAll - hipsHad;
            phoneHips[actor] = hipsHad = 0;
        }
        if(hipsIndex >= 0 && (hipsFree || MathF.Abs(hipsHad) > .002f)) trees.AddRange(Subtree(body, pose, hipsIndex));
        foreach(var index in trees) {
            if(starts.ContainsKey(index)) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            // (the body lowered or turned by the hands: the arm from where that has its shoulder)
            var start = StartAfterHands(body, actor, index, *bone);
            *bone = start;
            starts[index] = start;
        }
        if(done) {
            foreach(var index in starts.Keys) if(!HandsPosed(actor, index) && !Lowered(actor, index)) body.Last.Remove(index);
            return null;
        }
        // (the arm and hand from the skeleton's own rest, off the shoulder as animated - not the animation's twists: a sit
        // or a dance rolled the arm and wrist every which way under the pose)
        ResetToReference(body, pose, upper, touched);
        if(!Read(pose, headIndex, out var head, out _)) return null;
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
        var flipCamera = isSelf && liveSelfie && phoneCam == 0 && config.PhoneFlipCamera;
        var heading = liveSelfie && !flipCamera ? tilted > 0 ? Quaternion.Slerp(yawHeading, chestFull, tilted) : yawHeading : chestFull;
        // (a pair's selfie, and filming: from the way they face too - their lean left out of it, unless they're lying down)
        var levelled = isSelf ? filming ? 1 : 0 : RemoteFor(actor)?.PhoneLevelShown ?? 0;
        if(levelled > .001f) {
            heading = Quaternion.Slerp(chestFull, yawHeading, (1 - tilted) * levelled);
        }
        if(isSelf && filming) {
            myBackTurn = Quaternion.Normalize(rootTurn * heading);
            phoneTurnFree = PhoneFeetFree(actor);
            ReadSteps(body, pose, rootTurn);
        }
        Vector3 Body(Vector3 v) => Vector3.Transform(v, heading);
        if(isSelf) myChestUp = Vector3.Transform(Vector3.Transform(Vector3.UnitY, chestFull), rootTurn);
        if(!liveSelfie) offset = Body(offset);
        var outward = phoneSide == 0 ? 1f : -1f;   // (model +X: the character's left)
        var stickVec = rising.Up ? StickVecOf(actor) : rising.Stick;
        if(liveSelfie) {
            // (yours: from the game camera's way this very frame - kept in the arm's reach, in the body's frame)
            var holdAt = Body(SelfieHold);
            if(phoneCam == 0) {
                var way = Vector3.Transform(SafeNormal(Vector3.Transform(GameCameraWay, Quaternion.Inverse(rootTurn)), Vector3.UnitZ), Quaternion.Inverse(yawHeading));
                var keptOwn = SelfieHoldWay(way);
                var kept = Vector3.Transform(keptOwn, yawHeading);
                // (the phone goes round as an arm does - round the shoulder, the arm stretched as set - and the camera on
                // it looks back at your face: so it's put where the camera's line out from your face meets the arm's reach)
                var faceAt = head + holdAt;
                var along = SelfieReach;
                if(ArmReach(pose, body, upper, fore, hand, out var shoulderAt, out var armReach)) {
                    along = Math.Clamp(RayToBall(faceAt, kept, shoulderAt, armReach), 0.1f, 1.5f);
                    if(SelfActor() is { } armSelf && armSelf.Address == actor) {
                        myShoulderAt = rootAt + Vector3.Transform(shoulderAt * rootScale, rootTurn);
                        myArmReach = armReach * rootScale.Y;
                        myArmKnown = true;
                    }
                }
                offset = holdAt + kept * along;
                // (in the hand: right where the camera is - moved off the arm's line as set, framed to a side, brought
                // nearer: so "Me" and pairs see the phone held where the shot's taken from, as they do on the stick. No
                // further than the arm goes)
                if(stickVec == null && armReach > .05f && isSelf && phonePivotKnown && CameraPosition(out var lensNow)) {
                    var gripLens = Vector3.Transform(lensNow - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                    var fromShoulder = gripLens - shoulderAt;
                    var gripMost = armReach / Math.Clamp(MyPhonePose.ArmStretch * selfieFar, 0.3f, 1.05f);
                    if(fromShoulder.Length() > gripMost) gripLens = shoulderAt + fromShoulder * (gripMost / fromShoulder.Length());
                    if(float.IsFinite(gripLens.X) && Vector3.Distance(gripLens, head + offset) < .5f) offset = gripLens - head;
                }
                if(stickVec != null && armReach > .05f) {
                    // (on a stick: the phone's out along that same line, past arm's reach - the hand's not on the line but
                    // low and out to its own side, the arm easy: where the whole arm sits best for the stick - StickArm.cs)
                    var armLong = armReach / Math.Clamp(MyPhonePose.ArmStretch * selfieFar, 0.3f, 1.05f);
                    // (all off the chest as it's turned toward the phone)
                    var turnedBy = phoneTwist.TryGetValue(actor, out var stickTwist) ? stickTwist : 0f;
                    var twistTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turnedBy);
                    var fromMiddle = new Vector3(shoulderAt.X - head.X, 0, shoulderAt.Z - head.Z);
                    var stickShoulder = shoulderAt - fromMiddle + Vector3.Transform(fromMiddle, twistTurn);
                    var stickOwn = tilted > 0 ? Vector3.Transform(kept, Quaternion.Inverse(heading)) : keptOwn;
                    var stickRound = MathF.Atan2(stickOwn.X, stickOwn.Z);
                    var round = ((tilted > 0 ? stickRound : RoundFrom(phoneRound.TryGetValue(actor, out var roundWas) ? roundWas : 0, stickRound)) - turnedBy) * outward;   // (+ on the hand's own side)
                    var (gripWay, swing) = StickArm(round, MathF.Asin(Math.Clamp(stickOwn.Y, -1, 1)), SelfieStickLeast + SelfieStickOut);
                    if(isSelf) myStickSwing = swing;
                    gripWay.X *= outward;
                    var gripAt = stickShoulder + Body(Vector3.Transform(gripWay, twistTurn)) * armLong;
                    offset = StickClear(body, pose, gripAt, armLong / .46f, Body(new Vector3(outward, 0, 0))) - head;
                    if(inCarry) offset = ClearOfCarry(actor, head + offset, armLong / .46f, rootAt, rootTurn, rootScale, Body(new Vector3(outward, 0, 0))) - head;
                }
                myLiveOffset = Vector3.Transform(offset, Quaternion.Inverse(heading));   // (in the body's frame)
                if(isSelf) lastSelfieOffset = myLiveOffset;
            }
        }
        var spot = head + offset;
        // what the head and eyes look at: the phone - yours in a selfie: the camera itself (wherever it's been moved off the phone)
        var lookAt = spot;
        if(liveSelfie && phonePivotKnown && CameraPosition(out var lensAt))
            lookAt = Vector3.Transform(lensAt - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
        var size = Math.Clamp(PhoneSizeOf(actor), 0.4f, 3f);
        // the selfie stick's far end: yours in a selfie - just under the lens, wherever that is; else where it's said to be
        // from the fist (the phone's on it: that's what's looked at)
        Vector3? stickTo = null;
        if(stickVec is { } stickSaid) {
            if(liveSelfie && phonePivotKnown && phoneCam == 0) {
                // (out of the shot: past the lens's edge on the side the hand's on - down, mostly - and a little behind
                // it, so the stick runs off the frame's edge and its end's never seen)
                var stickLens = lookAt;
                if(CameraOrbit(out var lensWay, out _)) {
                    var (_, lensUp) = PhoneAxes(-lensWay, flipCamera ? myPhoneUp : Vector3.UnitY);
                    var toHand = Vector3.Transform(spot - lookAt, rootTurn);   // (the world's ways)
                    var inPlane = toHand - lensWay * Vector3.Dot(toHand, lensWay);
                    var edge = SafeNormal(SafeNormal(inPlane, -lensUp) - lensUp * .8f, -lensUp);
                    var under = MathF.Max(.13f, .26f * MathF.Tan(.5f * phoneFovNow) * MathF.Max(1, phoneAspect));
                    stickLens += Vector3.Transform(edge * under + lensWay * .12f, Quaternion.Inverse(rootTurn)) / rootScale;
                }
                stickTo = stickLens;
                if(isSelf) myStickVec = Vector3.Clamp(Vector3.Transform(stickTo.Value - spot, Quaternion.Inverse(heading)), new Vector3(-1.6f), new Vector3(1.6f));
            } else {
                stickTo = spot + Body(stickSaid);
                lookAt = stickTo.Value + Vector3.UnitY * (.07f * size);
            }
            if(Vector3.Distance(stickTo.Value, spot) < .06f) stickTo = null;
        }
        var sticking = stickTo != null;
        var stickSwing = isSelf ? myStickSwing : RemoteFor(actor)?.PhoneStickSwing ?? StickSwingUsual;
        if(stickTo is { } stickNow) {
            var bodyWay = Quaternion.Inverse(heading);
            var (gripHeld, endHeld, swingHeld) = StickAtPace(actor, Vector3.Transform(spot - head, bodyWay), Vector3.Transform(stickNow - spot, bodyWay), stickSwing);
            spot = head + Body(gripHeld);
            stickTo = spot + Body(endHeld);
            stickSwing = swingHeld;
        }
        if(filming) lookAt = spot - Vector3.UnitY * (.045f * size);   // (the screen's middle: the spot's its lens)
        var offHead = Quaternion.Inverse(heading);
        if(rising.Up) (rising.Offset, rising.Stick, rising.Look) = (Vector3.Transform(spot - head, offHead), stickTo is { } far ? Vector3.Transform(far - spot, offHead) : null, Vector3.Transform(lookAt - head, offHead));
        else if(rising.Look is { } looked) lookAt = head + Body(looked);
        // the head turned to look at the phone - the chest a little, the neck some, the head the rest (first: the
        // shoulder moves with the chest, the arm reaches from there)
        var lookShareNow = 1f;
        if(p.Look || filming) {
            phoneTurnedAt[actor] = renderFrame;
            var (lookShare, backShare) = PhoneLookShare(actor);   // (none of it while a kiss or a DPS has the head and back)
            lookShareNow = lookShare;
            backShare *= 1 - tilted;
            var inverseRest = Quaternion.Inverse(RestTurn(pose, headIndex));
            Quaternion LookTurn(float share, float limit) {
                if(!Read(pose, headIndex, out var h, out var headTurn)) return Quaternion.Identity;
                var frame = Quaternion.Normalize(headTurn * inverseRest);
                return PhoneLookTurn(lookAt - h, frame, p, share, limit);
            }
            var trackingFrame = chestFull;
            // (the other arm, as the hands posed it - holding something: the back and chest turned under it below would
            // take its hand off what it holds and its elbow round with them. Where its wrist and elbow are now is kept,
            // and the arm's reached back there after)
            var otherName = SideName[1 - phoneSide];
            int otherUpper = BoneIndex(body, pose, $"j_ude_a_{otherName}"), otherFore = BoneIndex(body, pose, $"j_ude_b_{otherName}"), otherHand = BoneIndex(body, pose, $"j_te_{otherName}");
            Vector3 otherShoulderWas = default, otherElbowWas = default, otherWristWas = default;
            var otherTurnWas = Quaternion.Identity;
            var otherHeld = otherUpper >= 0 && otherFore >= 0 && otherHand >= 0 && HandsPosed(actor, otherHand) &&
                Read(pose, otherUpper, out otherShoulderWas, out _) && Read(pose, otherFore, out otherElbowWas, out _) && Read(pose, otherHand, out otherWristWas, out otherTurnWas);
            // (what on yourself it holds, by where the hand is: by the head - the head; by the chest - the chest;
            // lower - the hips, they turn too)
            var otherAnchor = -1;
            Vector3 otherAnchorAt = default;
            var otherAnchorTurn = Quaternion.Identity;
            if(otherHeld && (isSelf ? hands : RemoteFor(actor)?.Hands)?[1 - phoneSide] is { Releasing: false } otherHold && otherHold.Actor == actor) {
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
            if(spineIndex >= 0 && chestIndex >= 0 && Read(pose, chestIndex, out var twistFrom, out _)) {
                var off = Vector3.Transform(lookAt - twistFrom, Quaternion.Inverse(yawHeading));
                var (wantHips, wantBack) = (0f, 0f);
                if(off.X * off.X + off.Z * off.Z > 0.0025f) {
                    if(phoneRound.Count > 64) phoneRound.Clear();
                    var lensRound = phoneRound[actor] = RoundFrom(phoneRound.TryGetValue(actor, out var lensWas) ? lensWas : 0, MathF.Atan2(off.X, off.Z));
                    (wantHips, wantBack) = PhoneHeadSolver.Body(lensRound, hipsFree);
                    (wantHips, wantBack) = (wantHips * backShare, wantBack * backShare);
                }
                // (on the stick: with its arm, at the body's own pace)
                var turnShare = sticking ? tick60 ? 1 - MathF.Exp(-tick60Dt * 5f) : 0 : 1 - MathF.Exp(-Math.Clamp(lastDt, 0f, 0.1f) * 5f);
                var hipsNow = hipsHad + (wantHips - hipsHad) * turnShare;
                var backHad = (phoneTwist.TryGetValue(actor, out var twistWas) ? twistWas : 0f) - hipsHad;
                var backNow = backHad + (wantBack - backHad) * turnShare;
                if(phoneTwist.Count > 64) phoneTwist.Clear();
                if(phoneHips.Count > 64) phoneHips.Clear();
                var twistNow = hipsNow + backNow;   // (all of it: how far the chest's turned)
                phoneTwist[actor] = twistNow;
                phoneHips[actor] = hipsNow;
                if(hipsIndex >= 0 && MathF.Abs(hipsNow) > .002f) TurnHips(body, pose, hipsIndex, hipsNow, touched);
                if(MathF.Abs(twistNow) > 0.002f || MathF.Abs(hipsNow) > .002f) {
                    for(var j = 0; j < TwistJoints.Length; j++) {
                        var spineJoint = BoneIndex(body, pose, TwistJoints[j]);
                        if(spineJoint < 0 || !Read(pose, spineJoint, out var spinePivot, out _)) continue;
                        RotateSubtree(body, pose, spineJoint, spinePivot, Quaternion.CreateFromAxisAngle(Vector3.UnitY, backNow * TwistShare[j]), touched);
                    }
                    chestFull = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, twistNow) * chestFull);
                    trackingFrame = chestFull;
                    if(Read(pose, headIndex, out var headTwisted, out _)) head = headTwisted;
                }
            }
            if(chestIndex >= 0 && p.ChestShare > 0 && Read(pose, chestIndex, out var chestAt, out _)) {
                var chestDelta = liveSelfie ? PhoneLookTurn(lookAt - head, chestFull, p, p.ChestShare, 17)
                    : LookTurn(p.ChestShare, 17);
                if(backShare < .999f) chestDelta = Quaternion.Slerp(Quaternion.Identity, chestDelta, backShare);
                RotateSubtree(body, pose, chestIndex, chestAt, chestDelta, touched);
                trackingFrame = Quaternion.Normalize(chestDelta * chestFull);
            }
            FaceLens(actor, body, pose, neckIndex, headIndex, lookAt, trackingFrame, touched, lookShare);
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
                    ReachArm(body, pose, otherUpper, otherFore, otherHand, otherWristWas, bentTo.LengthSquared() > 1e-8f ? bentTo : -Vector3.UnitY, touched);
                    if(Read(pose, otherUpper, out var otherShoulderNow, out _) && Read(pose, otherFore, out var otherElbowNow, out _) && Read(pose, otherHand, out var otherReached, out _))
                        AlignElbow(body, pose, otherUpper, otherFore, otherShoulderNow, otherElbowNow, otherReached, touched);
                    if(Read(pose, otherHand, out var otherAt, out var otherTurnNow))
                        RotateSubtree(body, pose, otherHand, otherAt, Quaternion.Normalize(otherTurnWas * Quaternion.Inverse(otherTurnNow)), touched);
                }
            }
        }
        // the phone's way: its screen toward the face, its top up (as near as the screen's way lets it) - then turned as set
        var face = head + Body(new Vector3(0, p.HoldUp, p.HoldForward));
        if(SelfActor() is { } faceSelf && faceSelf.Address == actor) {
            myFaceAt = rootAt + Vector3.Transform(face * rootScale, rootTurn);
            myBodyScale = rootScale.Y;
            // (which way the body faces in the world - the character's turn and the animation's: the selfie camera turns with it)
            var facing = Vector3.Transform(Vector3.Transform(Vector3.UnitZ, yawHeading), rootTurn);
            // (carried, carrying: the sway of the steps isn't the camera's)
            var yawNow = MathF.Atan2(facing.X, facing.Z);
            myBodyYaw = inCarry && myBodyYawKnown ? WrapAngle(myBodyYaw + WrapAngle(yawNow - myBodyYaw) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 5))) : yawNow;
            myBodyYawKnown = true;
        }
        // (a selfie's phone: turned just as the camera is - the shot panned or aimed off your face, the phone's screen goes
        // with it. Yours from the camera itself, kept for "Me"; a pair's as they say. Never far off facing the face)
        if(isSelf && liveSelfie && phoneCam == 0 && CameraOrbit(out var shotWay, out _))
            myPhoneFaces = Vector3.Transform(Vector3.Transform(-shotWay, Quaternion.Inverse(rootTurn)), Quaternion.Inverse(heading));
        var faces = isSelf ? phoneCam == 0 && liveSelfie || MeFromSelfie || filming ? myPhoneFaces : null : RemoteFor(actor)?.PhoneFaces;
        Vector3 ScreenFrom(Vector3 at) {
            var toFace = SafeNormal(face - at, -Vector3.UnitZ);
            if(faces is not { } said || said.LengthSquared() < .01f) return toFace;
            var way = SafeNormal(Body(said), toFace);
            var apart = MathF.Acos(Math.Clamp(Vector3.Dot(way, toFace), -1, 1));
            const float most = 60 * MathF.PI / 180;
            return apart > most ? TurnToward(toFace, way, most / apart, Vector3.UnitY) : way;
        }
        var screen = ScreenFrom(spot);
        var (_, top) = PhoneAxes(screen, Body(Vector3.UnitY));
        var across = Vector3.Cross(screen, top);
        var stickPole = -Vector3.UnitY;
        if(stickTo is { } stickFar) {
            // (the fist round the grip, the stick always out of its thumb side; turned round the stick so the hand runs
            // straight on from the forearm. Where the forearm comes from depends on where the wrist ends up, so: a few
            // rounds)
            var stickWay = SafeNormal(stickFar - spot, top);
            if(Read(pose, upper, out var gripShoulder, out _) && Read(pose, fore, out var gripElbow, out _)
                && Read(pose, hand, out var gripWrist, out _) && PalmNormal(body, pose, phoneSide, out _, out var gripFingers, out _)) {
                float upperLong = Vector3.Distance(gripShoulder, gripElbow), foreLong = Vector3.Distance(gripElbow, gripWrist);
                var elbowSwing = stickSwing;
                var wristAt = spot;
                for(var k = 0; k < 4; k++) {
                    var toWrist = wristAt - gripShoulder;
                    var reachWay = SafeNormal(toWrist, stickWay);
                    var far = Math.Clamp(toWrist.Length(), MathF.Abs(upperLong - foreLong) + 1e-3f, MathF.Max(.01f, upperLong + foreLong - 1e-3f));
                    var cos = Math.Clamp((upperLong * upperLong + far * far - foreLong * foreLong) / MathF.Max(1e-5f, 2 * upperLong * far), -1f, 1f);
                    var bendWay = stickPole = tilted > 0 ? Body(StickElbow(Vector3.Transform(reachWay, Quaternion.Inverse(heading)), elbowSwing, outward)) : StickElbow(reachWay, elbowSwing, outward);
                    var elbowGoes = gripShoulder + reachWay * upperLong * cos + bendWay * upperLong * MathF.Sqrt(1 - cos * cos);
                    var foreWay = SafeNormal(gripShoulder + reachWay * far - elbowGoes, reachWay);
                    var fingersGo = foreWay - Vector3.UnitY * .08f;
                    top = SafeNormal(fingersGo - stickWay * Vector3.Dot(fingersGo, stickWay), top);
                    across = stickWay * outward;
                    screen = Vector3.Cross(top, across);
                    wristAt = spot - screen * .029f - top * (.6f * gripFingers.Length() + .011f);
                }
            }
        }
        var gripOut = sticking ? .029f : PhoneThick / 2 * size + p.PalmOut;
        var gripAlong = sticking ? .011f : p.Along * size;
        // the hand behind it: the palm on its back (facing the face too), the fingers up its back - the arm reaches the wrist
        // there. The hand's own turn (tipped / turned as set) is then the hand's alone: round the wrist, the arm left as it
        // is - the phone goes round with the hand
        var palmAt = spot - screen * gripOut - top * gripAlong;
        var wristGoes = palmAt - top * p.WristBack;
        var tilt = Degrees(across, p.HandTilt);
        var roll = Degrees(screen, p.HandRoll * outward);
        var handTurn = sticking ? Quaternion.Identity : Quaternion.Normalize(roll * tilt);
        screen = Vector3.Transform(screen, handTurn);
        top = Vector3.Transform(top, handTurn);
        var handSpot = wristGoes + Vector3.Transform(spot - wristGoes, handTurn);   // (where the phone ends up, the hand turned at the wrist)
        // Zero selects an automatic pivot at the case. Measure the palm on this
        // skeleton and invert the same transform used to attach the prop below.
        if(p.WristBack == 0 || sticking) handSpot = spot;
        if(PalmNormal(body, pose, phoneSide, out _, out var restFingers, out _))
            wristGoes = handSpot - screen * gripOut
                - top * (.6f * restFingers.Length() + gripAlong) - Vector3.Cross(screen, top) * (sticking ? 0 : p.Across) * outward;
        // (as it comes: the grip fitted to the hand - PhoneGrip.cs. The phone where and how it should be, the hand worked
        // back from it)
        PhoneFit? fit = null;
        var fitScale = 1f;
        Vector3 gripTop = top, gripPalm = screen, gripThumb = across;   // (the way the fingers point and the palm faces)
        if(!sticking && PhoneHeldFitted(p) && PalmNormal(body, pose, phoneSide, out _, out var fitFingers, out _)) {
            fit = PhoneFitFor(size, fitFingers.Length());
            fitScale = fitFingers.Length() / PhoneFitHand;
            screen = ScreenFrom(spot);
            (_, top) = PhoneAxes(screen, Body(Vector3.UnitY));
            var farWay = Vector3.Cross(screen, top) * -outward;   // (toward the edge the fingers go round)
            var fitFar = Vector3.Cross(fit.Screen, fit.Top);
            gripTop = farWay * fitFar.X + screen * fit.Screen.X + top * fit.Top.X;
            gripPalm = farWay * fitFar.Y + screen * fit.Screen.Y + top * fit.Top.Y;
            var thumbWay = farWay * fitFar.Z + screen * fit.Screen.Z + top * fit.Top.Z;
            gripThumb = thumbWay;
            // (the spot is where the phone's own lens is - at the top of its screen: the hand's below it and behind.)
            wristGoes = spot - top * (PhoneLensUp * size) - (gripTop * fit.At.X + gripPalm * fit.At.Y + thumbWay * fit.At.Z) * fitScale;
            // (an arm held right out has its elbow bent: past that the phone's brought in, along the camera's own line to
            // your face - then toward the shoulder. Yours in your own shot is left at the lens: it's behind it, out of the
            // picture)
            if(Read(pose, upper, out var heldFrom, out _) && Read(pose, fore, out var heldElbow, out _) && Read(pose, hand, out var heldEnd, out _)) {
                var arm = Vector3.Distance(heldFrom, heldElbow) + Vector3.Distance(heldElbow, heldEnd);
                var own = isSelf && liveSelfie && phoneCam == 0;
                var most = own ? .94f : PhoneArmSolver.PhoneReach(MathF.Min(Vector3.Distance(wristGoes, heldFrom) / arm, 2));
                if(!own && Vector3.Distance(wristGoes, heldFrom) > most * arm) {
                    var inward = (face - spot) * .3f;
                    float near = 0, far = 1;
                    for(var k = 0; k < 14; k++) {
                        var t = (near + far) / 2;
                        if(Vector3.Distance(wristGoes + inward * t, heldFrom) > most * arm) near = t; else far = t;
                    }
                    wristGoes += inward * far;
                }
                var fromShoulder = wristGoes - heldFrom;
                if(fromShoulder.Length() > most * arm) wristGoes = heldFrom + fromShoulder * (most * arm / fromShoulder.Length());
            }
        }
        var armFrame = chestFull;
        if(chestIndex >= 0 && Read(pose, chestIndex, out _, out var posedChest))
            armFrame = Quaternion.Normalize(posedChest * Quaternion.Inverse(RestTurn(pose, chestIndex)));
        var lateral = Vector3.Transform(Vector3.UnitX * outward, armFrame);
        var ahead = Vector3.Transform(Vector3.UnitZ, armFrame);
        var armUp = Vector3.Transform(Vector3.UnitY, armFrame);
        // (up there it isn't stone: a little on top of where it goes)
        if(PhoneLoose(isSelf, sticking) is var loose && Read(pose, upper, out var livesAt, out _) && Read(pose, fore, out var livesBend, out _) && Read(pose, hand, out var livesEnd, out _)) {
            var livesLong = Vector3.Distance(livesAt, livesBend) + Vector3.Distance(livesBend, livesEnd);
            var chestWorld = Quaternion.Normalize(rootTurn * armFrame);
            var animated = starts.TryGetValue(hand, out var handWas) && starts.TryGetValue(upper, out var upperWas)
                ? Vector3.Transform(ToVector(handWas.Translation) - ToVector(upperWas.Translation), Quaternion.Inverse(chestFull)) * (HandPlace.Arm / MathF.Max(livesLong, .05f)) : Vector3.Zero;
            var (sways, turns) = rising.Life.Step(Math.Clamp(lastDt, 0, .1f), loose * weight, (uint)(120 + phoneSide), SignEditData.None,
                (rootAt + Vector3.Transform(livesAt * rootScale, rootTurn)) * (HandPlace.Arm / (MathF.Max(livesLong, .05f) * MathF.Max(rootScale.Y, .05f))), chestWorld, animated, outward, false, RpClock);
            if(loose > 0 && float.IsFinite(sways.X + turns.W)) {
                wristGoes += Vector3.Transform(sways * livesLong, armFrame);
                if(!sticking) {
                    var swayed = Quaternion.Normalize(armFrame * turns * Quaternion.Inverse(armFrame));
                    (gripTop, gripPalm, gripThumb) = (Vector3.Transform(gripTop, swayed), Vector3.Transform(gripPalm, swayed), Vector3.Transform(gripThumb, swayed));
                    (top, screen) = (Vector3.Transform(top, swayed), Vector3.Transform(screen, swayed));
                }
            }
        }
        var pole = Body(new Vector3(outward * p.ElbowOut, -p.ElbowDown, -p.ElbowBack));
        if(!sticking && fit == null && (liveSelfie || p.Look) && Read(pose, upper, out var fromArm, out _)
            && Read(pose, fore, out var fromFore, out _) && Read(pose, hand, out var fromHand, out _)) {
            var length = Vector3.Distance(fromArm, fromFore) + Vector3.Distance(fromFore, fromHand);
            // Also protect the visible grip in Me and on other clients. Let
            // the wrist cross in front only once it has cleared the chest.
            var near = 1 - SmoothStep(Math.Clamp(Vector3.Dot(wristGoes - fromArm, ahead) / MathF.Max(.001f, .74f * length), 0, 1));
            wristGoes += lateral * (near * MathF.Max(0, .12f * length - Vector3.Dot(wristGoes - fromArm, lateral)));
            wristGoes += ahead * MathF.Max(0, .28f * length - Vector3.Dot(wristGoes - fromArm, ahead));
            pole = Vector3.Lerp(pole, lateral * 1.4f - armUp * .65f + ahead * .25f, near);
        }
        if(sticking) pole = stickPole;
        // the shoulder goes with the arm: the collarbone turned part of the way toward where the hand's going (up / forward
        // / across - hardly down: a collarbone barely drops) - then the arm does the rest
        var collar = BoneIndex(body, pose, $"j_sako_{s}");
        if(collar >= 0 && p.ShoulderShare > 0 && Read(pose, collar, out var collarAt, out _) && Read(pose, upper, out var shoulderNow, out _)) {
            var nowWay = SafeNormal(shoulderNow - collarAt, Vector3.UnitX * outward);
            var goWay = SafeNormal((liveSelfie || p.Look ? wristGoes : palmAt) - collarAt, nowWay);
            var rise = Vector3.Dot(goWay - nowWay, armUp);
            if(rise < 0) goWay = SafeNormal(goWay - armUp * rise * .75f, goWay);
            var lift = (liveSelfie || p.Look) ? 1 + .15f * Math.Clamp(rise, 0, 1) : 1;
            // (on the stick: the arm's down by the body - the shoulder hardly goes with it)
            var shrug = Quaternion.Slerp(Quaternion.Identity, FromTo(nowWay, goWay), Math.Clamp(p.ShoulderShare * lift * (sticking ? .25f : 1), 0, 1));
            var angle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(shrug.W), 0, 1));
            var most = Math.Clamp(p.ShoulderMost, 0, 60) * MathF.PI / 180;
            if(angle > most && angle > 1e-4f) shrug = Quaternion.Slerp(Quaternion.Identity, shrug, most / angle);
            RotateSubtree(body, pose, collar, collarAt, shrug, touched);
        }
        // (the fitted hold: the elbow swung to where the wrist and the forearm are easiest, eased)
        if(fit != null && Read(pose, upper, out var swingFrom, out _) && Read(pose, fore, out var swingElbow, out _) && Read(pose, hand, out var swingEnd, out _)) {
            float swingUpper = Vector3.Distance(swingFrom, swingElbow), swingFore = Vector3.Distance(swingElbow, swingEnd);
            var toOwn = PhoneArmSolver.ArmLong / MathF.Max(.05f, swingUpper + swingFore);
            Vector3 Own(Vector3 v) => new(Vector3.Dot(v, lateral), Vector3.Dot(v, armUp), Vector3.Dot(v, ahead));
            var swing = PhoneArmSolver.PhoneSwing(PhoneArmSolver.Shoulder + Own(wristGoes - swingFrom) * toOwn,
                Own(gripTop), Own(gripPalm), Own(gripThumb), swingUpper * toOwn, swingFore * toOwn);
            if(phoneSwing.TryGetValue(actor, out var swungWas)) swing = swungWas + (swing - swungWas) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 12));
            if(phoneSwing.Count > 64) phoneSwing.Clear();
            phoneSwing[actor] = swing;
            var elbowWay = PhoneArmSolver.ElbowWay(SafeNormal(Own(wristGoes - swingFrom), Vector3.UnitZ), swing);
            pole = lateral * elbowWay.X + armUp * elbowWay.Y + ahead * elbowWay.Z;
        }
        ReachArm(body, pose, upper, fore, hand, wristGoes, pole, touched);
        if(Read(pose, upper, out var shoulder, out _) && Read(pose, fore, out var elbowAt, out _) &&
           Read(pose, hand, out var reached, out _)) {
            AlignElbow(body, pose, upper, fore, shoulder, elbowAt, reached, touched);
            if(Read(pose, hand, out var rolled, out _))
                RotateSubtree(body, pose, fore, elbowAt, FromTo(rolled - elbowAt, reached - elbowAt), touched);
        }
        if(PalmNormal(body, pose, phoneSide, out var palm, out var fingers, out _) && Read(pose, hand, out var wrist, out _) &&
            Read(pose, fore, out var bent, out _))
            WristLimited(body, pose, phoneSide, fore, hand, bent, wrist, TurnFrame(fingers, palm, fit != null ? gripTop : top, fit != null ? gripPalm : screen),
                touched, PhoneWrist(phoneWrists, actor, phoneSide));
        if(sticking) LeashGripFingers(body, pose, phoneSide, touched);
        else if(fit != null)
            PoseSignFingers(body, pose, phoneSide, BoneIndex(body, pose, $"iv_hito_c_{s}") >= 0 ? fit.Fingers : fit.FingersTwo, touched);
        else if(MathF.Abs(p.FingerBend - 1) < .001f && MathF.Abs(p.ThumbBend - 1) < .001f && MathF.Abs(p.ThumbAcross) < .001f)
            PoseSignFingers(body, pose, phoneSide, PortraitFingers, touched);
        else PoseFingers(body, pose, phoneSide, touched, 0, PhoneGrip(p));
        // the wrist alone, as set: the hand (fingers and phone with it) turned round the wrist - bent back / forward, to
        // the side, twisted - the arm not moved at all
        if(!sticking && (p.WristBend != 0 || p.WristSide != 0 || p.WristTwist != 0)
            && PalmNormal(body, pose, phoneSide, out var wPalm, out var wFingers, out _) && Read(pose, hand, out var wWrist, out _)) {
            var along = SafeNormal(wFingers - wPalm * Vector3.Dot(wFingers, wPalm), top);
            var sideways = SafeNormal(Vector3.Cross(wPalm, along), across);
            var bend = Degrees(sideways, Math.Clamp(p.WristBend, -180, 180));
            var toSide = Degrees(wPalm, Math.Clamp(p.WristSide, -180, 180) * outward);
            var twist = Degrees(along, Math.Clamp(p.WristTwist, -180, 180) * outward);
            RotateSubtree(body, pose, hand, wWrist, Quaternion.Normalize(twist * toSide * bend), touched);
        }
        // the upper arm and forearm each twisted round its own length, as set - that bone alone (and its skin): the
        // elbow, forearm, hand and phone stay right where they are
        void TwistAlone(int index, int next, float degrees) {
            if(degrees == 0 || !Read(pose, index, out var from, out _) || !Read(pose, next, out var to, out _)) return;
            var length = to - from;
            if(length.LengthSquared() < 1e-8f) return;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            var twist = Degrees(Vector3.Normalize(length), Math.Clamp(degrees, -180, 180) * outward);
            var rotation = Quaternion.Normalize(twist * new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
            bone->Rotation.X = rotation.X; bone->Rotation.Y = rotation.Y; bone->Rotation.Z = rotation.Z; bone->Rotation.W = rotation.W;
            touched.Add(index);
        }
        if(!sticking) TwistAlone(upper, fore, p.UpperTwist);
        // (the forearm's twist carries the hand round with it - fingers and phone too; the wrist stays where it is)
        if(!sticking && p.ForeTwist != 0 && Read(pose, fore, out var foreAt, out _) && Read(pose, hand, out var twistWrist, out _) && (twistWrist - foreAt).LengthSquared() > 1e-8f)
            RotateSubtree(body, pose, fore, foreAt, Degrees(Vector3.Normalize(twistWrist - foreAt), Math.Clamp(p.ForeTwist, -180, 180) * outward), touched);
        PhoneArmBlend(actor, rising, body, pose, ArmTop(body, pose, phoneSide, upper), fore, hand, starts, touched, weight);
        // (the stick: from the hand wherever it's got to - its own phone's on its end)
        if(sticking) EaseArmSwitch(actor, body, pose, collar >= 0 ? collar : upper, true, touched);
        // the phone in the hand as posed: its back on the palm's skin, its middle up the fingers - then moved / turned as set
        (Vector3 At, Quaternion Turn)? result = null;
        if(PalmNormal(body, pose, phoneSide, out palm, out fingers, out var palmCentre)) {
            var y = SafeNormal(palm, screen);
            var z = SafeNormal(fingers - y * Vector3.Dot(fingers, y), top);
            var x = Vector3.Cross(y, z);
            Vector3 fitAt = default, fitScreen = default, fitTop = default;
            var fitted = false;
            if(fit != null && Read(pose, hand, out var heldWrist, out _)) {
                fitted = true;
                // (from the hand as it's really posed - the arm short of it, the wrist held back: the phone stays in the fingers)
                Vector3 InGrip(Vector3 v) => z * v.X + y * v.Y + Vector3.Cross(y, z) * outward * v.Z;
                fitAt = heldWrist + InGrip(fit.At) * fitScale;
                fitScreen = InGrip(fit.Screen);
                fitTop = InGrip(fit.Top);
            }
            var centre = fitted ? fitAt : sticking ? palmCentre + y * gripOut + z * gripAlong
                : palmCentre + y * (PhoneThick / 2 * size + p.PalmOut) + z * p.Along * size + x * p.Across * outward;
            if(stickTo is { } stickEnd) {
                // (the phone on the stick's end: its screen to your face, its top up)
                var endFaces = ScreenFrom(stickEnd);
                var (_, phoneTop) = PhoneAxes(endFaces, Body(Vector3.UnitY));
                var phoneCentre = stickEnd + phoneTop * (.07f * size);
                stickEnds[actor] = (rootAt + Vector3.Transform(stickEnd * rootScale, rootTurn), rootAt + Vector3.Transform(phoneCentre * rootScale, rootTurn),
                    Quaternion.Normalize(rootTurn * Basis(Vector3.Cross(endFaces, phoneTop), endFaces, phoneTop)));
            }
            var at = rootAt + Vector3.Transform(centre * rootScale, rootTurn);
            // (its own turn in the hand: tipped back / forward, turned on its long way, spun on the screen)
            var own = Degrees(Vector3.UnitX, p.Pitch) * Degrees(Vector3.UnitZ, p.Yaw * outward) * Degrees(Vector3.UnitY, p.Roll * outward);
            var held = fitted ? Basis(Vector3.Cross(fitScreen, fitTop), fitScreen, fitTop) : Basis(x, y, z) * own;
            if(float.IsFinite(at.X)) result = (at, Quaternion.Normalize(rootTurn * held));
            if(isSelf) myPhoneUp = SafeNormal(Vector3.Transform(Vector3.UnitZ, rootTurn * held), Vector3.UnitY);   // (the phone's top as it's drawn: the flip camera's up)
        }
        // the face's, hair's, hat's own skeletons (hung on the head): turned with it - else only what's on the body's
        // skeleton (the ears) turned, and the head stayed put
        MoveHungSkeletons(actor, pose, starts);
        // the eyes (on the face's skeleton) on the phone too - what the head didn't turn the rest of the way
        if((p.Look && p.Eyes || filming) && lookShareNow > .5f) {
            var aimed = lookAt;
            // (the game aims the eyes before we turn the head - then the head's turn carries them on past the phone. So
            // it's given the phone as it'd be with our head turn undone: once the head's turned, the eyes land on it)
            if(starts.TryGetValue(headIndex, out var wasHead) && Read(pose, headIndex, out var headNowAt, out var headNowTurn)) {
                wasHead = GameUnder(body, actor, headIndex, wasHead);   // (lowered since: it aimed them from where it had the head)
                var wasTurn = Quaternion.Normalize(new Quaternion(wasHead.Rotation.X, wasHead.Rotation.Y, wasHead.Rotation.Z, wasHead.Rotation.W));
                var headTurned = Quaternion.Normalize(headNowTurn * Quaternion.Inverse(wasTurn));
                aimed = ToVector(wasHead.Translation) + Vector3.Transform(aimed - headNowAt, Quaternion.Inverse(headTurned));
            }
            var eyeAt = rootAt + Vector3.Transform(aimed * rootScale, rootTurn);
            if(isSelf && lookAtHook != null) lock(eyeTargetsLock) eyeTargetsNext[actor] = eyeAt;
            if((!isSelf || liveSelfie || lookAtHook == null) && Read(pose, headIndex, out _, out var skull))
                LookEyesAt(actor, lookAt, weight, p, skull, RestTurn(pose, headIndex));
        }
        PoseHandWithPhone(actor, body, pose, starts, touched);
        // (Customize+ & co's turns on the arm undone: it's drawn where it's posed - the phone with it)
        if(config.CancelArmChanges && BodyFor(actor).LocalDelta != null && CancelAfterUs(BodyFor(actor), body, pose, upper, hand, out _, fingers: false, share: weight))
            foreach(var index in Subtree(body, pose, upper)) touched.Add(index);
        // The prop, network pose and camera pivot above always use the real
        // grip. Only redirect the rendered arm in our own view through the lens.
        if(isSelf && phoneUp && phoneCam is 0 or 1 && !sticking && phonePivotKnown && config.PhoneHideHand &&
            CameraPosition(out var eye) && CameraOrbit(out var orbit, out _) &&
            Read(pose, upper, out var joint, out _) && Read(pose, fore, out var bendAt, out _) && Read(pose, hand, out var end, out _)) {
            var inv = Quaternion.Inverse(rootTurn);
            var lens = Vector3.Transform(eye - rootAt, inv) / rootScale;
            var back = SafeNormal(Vector3.Transform(orbit, inv) / rootScale, Vector3.UnitZ);
            var vertical = Vector3.Transform(flipCamera ? myPhoneUp : Vector3.UnitY, inv);
            var span = Vector3.Distance(joint, bendAt) + Vector3.Distance(bendAt, end);
            if(span > .01f && phoneCam == 0) {
                // (moved off the true arm only as far as has the hand out of the picture - PhoneArmSolver.cs. The joints
                // stay whole: nothing's pulled off its place to get there)
                var toOwn = PhoneArmSolver.ArmLong / span;
                Vector3 Own(Vector3 v) => new(Vector3.Dot(v, lateral), Vector3.Dot(v, armUp), Vector3.Dot(v, ahead));
                Vector3 Ours(Vector3 v) => lateral * v.X + armUp * v.Y + ahead * v.Z;
                Vector3 At(Vector3 v) => PhoneArmSolver.Shoulder + Own(v - joint) * toOwn;
                var (right, up) = PhoneAxes(-back, vertical);
                var shot = new PhoneArmSolver.Shot(At(lens), Own(back), Own(right), Own(up), MathF.Tan(.5f * Math.Clamp(phoneFovNow, .05f, 2.6f)),
                    MathF.Min(phoneAspect, PhoneShotAspect));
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
                    ReachArm(body, pose, upper, fore, hand, joint + Ours(goes - PhoneArmSolver.Shoulder) / toOwn, Ours(elbowWay), touched);
                    AlignOwnArm();
                    // (the fingers off the shot)
                    if(Read(pose, fore, out var ownElbow, out _) && Read(pose, hand, out var ownWrist, out _) && PalmNormal(body, pose, phoneSide, out _, out var ownFingers, out _)) {
                        var away = PhoneArmSolver.HandAway(SafeNormal(Own(ownWrist - ownElbow), Vector3.UnitZ), shot, At(ownWrist));
                        RotateSubtree(body, pose, hand, ownWrist, FromTo(ownFingers, Ours(away)), touched);
                    }
                } else ownArmMove = null;
            } else if(span > .01f) {
                var goal = end + back * MathF.Max(0, .28f * span - Vector3.Dot(end - lens, back));
                if(Vector3.DistanceSquared(goal, end) > 1e-8f) {
                    ReachArm(body, pose, upper, fore, hand, goal, pole, touched);
                    AlignOwnArm();
                }
            }
            void AlignOwnArm() {
                if(!Read(pose, fore, out var clearElbow, out _) || !Read(pose, hand, out var clearHand, out _)) return;
                AlignElbow(body, pose, upper, fore, joint, clearElbow, clearHand, touched);
                if(Read(pose, hand, out var rolledHand, out _))
                    RotateSubtree(body, pose, fore, clearElbow, FromTo(rolledHand - clearElbow, clearHand - clearElbow), touched);
            }
        }
        // (off the stick: the hand coming to the phone, that's where it'll be held already)
        if(!sticking) EaseArmSwitch(actor, body, pose, collar >= 0 ? collar : upper, false, touched);
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            RememberAfterHands(body, actor, index, start, *bone, touched.Contains(index));
        }
        if(phoneMoved.Count > 64) phoneMoved.Clear();
        phoneMoved[actor] = (renderFrame, touched);
        // JointLimits rotates unclaimed shoulders again later in this frame.
        // Reserve only this solved chain, leaving the free arm for the sign.
        if(liveSelfie && phonePivotKnown && config.PhoneHideHand) {
            if(!handsPosedNow.TryGetValue(actor, out var claimed)) handsPosedNow[actor] = claimed = new HashSet<int>();
            if(collar >= 0) claimed.Add(collar);
            claimed.Add(upper);
            claimed.Add(fore);
            claimed.Add(hand);
        }
        return result;
    }

    private static readonly string[] EyeBones = { "j_f_eye_l", "j_f_eye_r" };

    /// <summary>The eyeballs (the face's own skeleton - its bones in the body's model space) turned to look at
    /// <paramref name="at"/> (model space), as far as eyes go from where the head faces.</summary>
    private unsafe void LookEyesAt(nint actor, Vector3 at, float weight, PhonePose held, Quaternion skull, Quaternion restHead) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        if(lensAimed.Count > 64) lensAimed.Clear();
        lensAimed[actor] = (renderFrame, at, weight, held);
        TurnEyesTo(actor, at, weight, held.EyesMost, skull, restHead);
    }

    /// <summary>The eyes on a spot (model space), no further round than that (degrees).</summary>
    private unsafe void TurnEyesTo(nint actor, Vector3 at, float weight, float furthest, Quaternion skull, Quaternion restHead) {
        var draw = ((GameCharacter*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase) return;
        var skeleton = ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null) return;
        // (an expression with the eyes rolled back: they stay so, as with someone targeted)
        weight *= 1f - EyesRolledBack(actor);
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
                    var key = ((nint)partial, index);
                    leashFaceWritten[key] = leashFaceWritten.TryGetValue(key, out var was) && was.Valid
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

    /// <summary>The phone's stand-in: kept by its holder, its first bone (the phone's model) where the hand has it.</summary>
    private unsafe bool PlacePhone(nint phone, nint holder, Vector3 at, Quaternion turn) {
        var pose = MinionPose(phone, out var skeleton);
        if(pose == null || skeleton == null) return false;
        if(!phoneBone.TryGetValue(phone, out var index) || index < 0) phoneBone[phone] = index = LeashBone(pose, "j_leash_00");
        if(index < 0) return false;
        if(((GameObjectStruct*)phone)->DrawObject is var shown && shown != null && !shown->IsVisible) shown->IsVisible = true;
        // (kept where the phone is, a little big: the game culls it by where it stands - left at the feet, the phone
        // vanished with the camera up by the face)
        PlaceStandIn(phone, skeleton, at, 2f);
        var root = skeleton->Transform;
        var rootAt = (Vector3)root.Position;
        Quaternion rootTurn = root.Rotation;
        var rootScale = MathF.Max(root.Scale.Y, 0.01f);
        var toModel = Quaternion.Inverse(rootTurn);
        var holderScale = Root(holder, out _, out _, out var hs) ? hs.Y : 1f;
        var k = Math.Clamp(PhoneSizeOf(holder), 0.4f, 3f) * holderScale / rootScale;
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        var t = Vector3.Transform(at - rootAt, toModel) / rootScale;
        var q = Quaternion.Normalize(toModel * turn);
        bone->Translation.X = t.X; bone->Translation.Y = t.Y; bone->Translation.Z = t.Z; bone->Translation.W = 1;
        bone->Rotation.X = q.X; bone->Rotation.Y = q.Y; bone->Rotation.Z = q.Z; bone->Rotation.W = q.W;
        bone->Scale.X = bone->Scale.Y = bone->Scale.Z = k; bone->Scale.W = 1;
        return true;
    }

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
        if(!phoneUp || phoneCam is not (0 or 1)) return;
        var viewport = ImGui.GetMainViewport();
        var draw = ImGui.GetBackgroundDrawList();
        var size = viewport.Size;
        var (min, max) = PhoneShotOnScreen();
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

    private void DrawPhoneScreen() {
        StepPhoneSnap();
        // (the game's UI hidden: the phone's hidden with it - its bar, the grid's lines, the guides; the black round the
        // shot, the text on it and the heads-up stay)
        if(GameGui.GameUiHidden) { EndPhoneText(); DrawPhoneShot(false); if(phoneUp) { DrawPhoneText(true); DrawPhoneFlash(); } return; }
        if(phoneUp || devWindow.IsOpen) DrawPhoneGuides();
        if(!phoneUp) return;
        DrawPhoneShot(true);
        DrawPhoneText(false);
        DrawPhoneFlash();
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
