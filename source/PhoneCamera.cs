using System;
using System.Numerics;
using Dalamud.Hooking;
using static GrabbySlappy.GameHooks;

namespace GrabbySlappy;

// The phone's camera. The game's camera orbits a point (where it "looks at") at its zoom distance, turned as you turn
// it. With the phone up that point is ours (the camera's "get position" - its 17th virtual function, as Cammy's free cam
// sets it): Selfie - your face, the zoom your arm's length: the camera sits out where you've turned it, on the phone
// (the arm holds it there), looking at you. Back - the selfie turned round: the camera on the phone held out in front,
// looking away from you the way you turn it. (Kept in third person meanwhile - close in, the game switched to first person.)
public sealed partial class Plugin {
    internal unsafe delegate void GetCameraPositionDelegate(nint camera, nint target, Vector3* position, byte swapPerson);
    private Hook<GetCameraPositionDelegate>? getCameraPositionHook;
    private readonly HookOriginal<GetCameraPositionDelegate> getCameraPositionOriginal = new();
    private bool phoneCameraHookFailed;
    private DateTime phoneCameraFailedAt;

    internal volatile int phoneCameraMode = -1;   // -1: the game's camera; 0: selfie; 1: back camera (set by the UI)
    private float phoneSitDownNow;                    // (the camera brought down for sitting, as it is now - eased)
    private Vector3 phonePivotLocal, phonePivotShift; // (the point the camera orbits: from you (your turn's frame), and moved off it as set)
    private volatile bool phonePivotKnown;
    private volatile float phoneBackZoom;             // (back camera: how far behind the point it orbits - that point's out in front of the lens)
    // the game lifts what its camera looks at above the point we give it - by more the taller the character (its own
    // "look at the head" height): measured (where it looks vs what we gave it) and taken off, so it orbits the face itself
    private volatile float phoneLift;                 // (how much the game adds on top - eased)
    private float phoneSentY = float.NaN;             // (the height we gave it last, to measure against)
    // the game's own "look at" height over your character (taller: higher - and Cammy's Look at Height Offset sets it):
    // nothing while the phone camera's up, put back as it was after
    private float phoneSavedLookAtLift = float.NaN;
    private nint phoneLiftCamera;                     // (the camera it's from)
    private const int LookAtLiftOffset = 0x234, LookAtLiftEasedOffset = 0x240;   // (the camera's field and its eased copy)

    /// <summary>The game's camera now: the way out from what it orbits to it (world).</summary>
    private Vector3 GameCameraWay => CameraOrbit(out var way, out _) ? way : Vector3.UnitZ;
    private Vector3 GameCameraLook => -GameCameraWay;
    private bool gameCameraKnown => CameraOrbit(out _, out _);

    /// <summary>Hooked once - on the game's world camera (its virtual functions).</summary>
    private unsafe void EnsurePhoneCameraHook() {
        if(getCameraPositionHook != null || phoneCameraHookFailed) return;
        try {
            var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
            var camera = manager != null ? manager->Camera : null;
            if(camera == null) return;
            var table = *(nint**)camera;
            if(table == null || table[16] == 0) return;
            getCameraPositionHook = Hooked(getCameraPositionOriginal, table[16], GetCameraPositionDetour);
            getCameraPositionHook.Enable();
            Log.Trace("phone", "camera hooked");
        } catch(Exception ex) {
            phoneCameraHookFailed = true;
            getCameraPositionHook = null;
            Log.Warning($"[phone] couldn't hook the camera ({ex}) - the phone camera's off");
        }
    }

    private void StopPhoneCameraHook() {
        RestoreLookAtLift();
        getCameraPositionHook?.Disable();
        getCameraPositionHook?.Dispose();
        getCameraPositionHook = null;
    }

    private unsafe void GetCameraPositionDetour(nint camera, nint target, Vector3* position, byte swapPerson) {
        var original = getCameraPositionOriginal.Wait();
        original?.Invoke(camera, target, position, swapPerson);
        try {
            Presence.OnThread("the camera's position");
            // (the game's own not known: what the camera looked at last - not whatever was in there)
            if(original == null && position != null && CameraOrbit(out _, out var looked)) *position = looked;
            if(phoneCameraMode < 0 || !phoneUp || !phonePivotKnown || position == null) return;
            var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
            if(manager == null || camera != (nint)manager->GetActiveCamera()) return;
            // (worked out now from where you are this very frame - kept as an offset from you: walking, it doesn't trail behind)
            if(Objects.LocalPlayer is not { } self) return;
            var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)self.Address;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, obj->Rotation);
            var pivot = (Vector3)obj->Position + Vector3.Transform(phonePivotLocal, turn) + phonePivotShift;
            // (back camera: what it orbits is out in front, the way it looks now - so it sits on the phone, looking away from you)
            if(phoneCameraMode == 1 && CameraOrbit(out var way, out _)) pivot -= way * phoneBackZoom;
            // (selfie, aimed: moved so the camera's still on the lens - out the way the phone's held - looking along its own way)
            if(phoneCameraMode == 0 && SelfieAimed && myBodyYawKnown && CameraOrbit(out var selfieWay, out _)) pivot += (SelfieHoldWorld(selfieWay) - selfieWay) * phoneSelfieZoom;
            pivot.Y -= phoneLift;
            if(float.IsFinite(pivot.X) && float.IsFinite(pivot.Y) && float.IsFinite(pivot.Z)) { *position = pivot; phoneSentY = pivot.Y; }
        } catch(Exception ex) {
            if((DateTime.UtcNow - phoneCameraFailedAt).TotalSeconds > 10) { phoneCameraFailedAt = DateTime.UtcNow; Log.Warning($"[phone] camera: {ex}"); }
        }
    }

    internal static unsafe float* LookAtLift(nint camera, int offset) => camera == 0 ? null : (float*)((byte*)camera + offset);

    /// <summary>The game's look-at height: nothing for now (kept to put back) - so the camera orbits the face we give it,
    /// whatever your height or Cammy's setting.</summary>
    private unsafe void ZeroLookAtLift() {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? (nint)manager->GetActiveCamera() : 0;
        if(camera != phoneLiftCamera) RestoreLookAtLift();   // (another camera now: the last one's put back first)
        var lift = LookAtLift(camera, LookAtLiftOffset);
        var eased = LookAtLift(camera, LookAtLiftEasedOffset);
        if(lift == null || eased == null || !float.IsFinite(*lift) || MathF.Abs(*lift) > 20f) return;   // (not what it should be: left alone)
        if(float.IsNaN(phoneSavedLookAtLift)) { phoneSavedLookAtLift = *lift; phoneLiftCamera = camera; }
        *lift = 0;
        if(float.IsFinite(*eased) && MathF.Abs(*eased) <= 20f) *eased = 0;
    }

    /// <summary>The phone camera's down: the game's look-at height as it was (it eases back to it).</summary>
    private unsafe void RestoreLookAtLift() {
        if(float.IsNaN(phoneSavedLookAtLift)) return;
        var lift = LookAtLift(phoneLiftCamera, LookAtLiftOffset);
        if(lift != null && float.IsFinite(*lift) && MathF.Abs(*lift) <= 20f) *lift = phoneSavedLookAtLift;
        phoneSavedLookAtLift = float.NaN;
    }

    internal static readonly string[] RaceNames = { "?", "Hyur", "Elezen", "Lalafell", "Miqo'te", "Roegadyn", "Au Ra", "Hrothgar", "Viera" };

    /// <summary>A character's race and body as drawn (Glamourer / Mare's look, not their settings): "Viera F", "Hrothgar M"...
    /// - the key for the per-race camera nudge. Null: not drawn as a person.</summary>
    internal static unsafe string? DrawnRaceKey(nint actor) {
        if(actor == 0) return null;
        var character = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
        var draw = character->GameObject.DrawObject;
        byte race, sex;
        if(draw != null && draw->Object.GetObjectType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase &&
                ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase*)draw)->GetModelType() == FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase.ModelType.Human) {
            var human = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Human*)draw;
            race = human->Customize.Race; sex = human->Customize.Sex;
        } else { race = character->DrawData.CustomizeData.Race; sex = character->DrawData.CustomizeData.Sex; }
        if(race == 0 || race >= RaceNames.Length) return null;
        return $"{RaceNames[race]} {(sex == 1 ? "F" : "M")}";
    }

    /// <summary>The selfie camera's nudge for your race / body as drawn (right, up - metres at your size 1).</summary>
    private Vector2 PhoneRaceNudge(nint actor) => DrawnRaceKey(actor) is { } key && config.PhoneCamRace.TryGetValue(key, out var nudge) ? nudge : Vector2.Zero;

    /// <summary>(UI, every frame) What the camera orbits and how far out: Selfie - your face, your arm's length; Back - the phone, right on it.</summary>
    private unsafe void SetPhonePivot(int mode) {
        phoneCameraMode = mode;
        if(mode < 0 || !myPhoneKnown) { phonePivotKnown = false; phoneLift = 0; phoneSentY = float.NaN; RestoreLookAtLift(); return; }
        ZeroLookAtLift();
        // (what the game added on top of the height we gave it last frame: where the camera looks, minus that)
        if(!float.IsNaN(phoneSentY) && CameraOrbit(out _, out var lookingAt)) {
            var added = lookingAt.Y - phoneSentY;
            if(float.IsFinite(added) && MathF.Abs(added) < 1.5f) {
                var was = phoneLift;
                phoneLift += (added - phoneLift) * (1 - MathF.Exp(-Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0, 0.1f) * 8));
                if(MathF.Abs(was) < 0.005f && MathF.Abs(added) >= 0.005f) Log.Debug($"[phone] the game lifts the camera {added:0.000} m above the face - taken off");
            }
        }
        var scale = myBodyScale;
        if(Objects.LocalPlayer is not { } self) { phonePivotKnown = false; return; }
        var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)self.Address;
        // (sat down - /sit on a chair, /groundsit: the camera sits too high there - brought down as set, eased in / out
        // as you sit and stand)
        var sitting = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)self.Address)->Mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;
        phoneSitDownNow += ((sitting ? config.PhoneSitDown : 0) - phoneSitDownNow) * (1 - MathF.Exp(-Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0, 0.1f) * 4));
        // (your race / body as drawn: its own nudge - up straight, and to the right in the shot)
        var raceNudge = PhoneRaceNudge(self.Address);
        var sitShift = Vector3.UnitY * (config.PhoneCamHeight + raceNudge.Y - phoneSitDownNow) * scale;   // (and straight up / down as set)
        var unturn = Quaternion.Inverse(Quaternion.CreateFromAxisAngle(Vector3.UnitY, obj->Rotation));
        Vector3 Local(Vector3 world) => Vector3.Transform(world - (Vector3)obj->Position, unturn);
        if(mode == 0) {
            // the camera orbits your face at arm's length: it sits out where you've turned it, the arm holds the phone
            // right there (moved off it as set: up / to the side, toward your face)
            var holdWay = SelfieAimed && myBodyYawKnown ? SelfieHoldWorld(GameCameraWay) : GameCameraWay;
            var (right, up) = PhoneAxes(-holdWay, Vector3.UnitY);
            phonePivotLocal = Local(myFaceAt);
            phonePivotShift = (up * (config.PhoneCamUp + phoneFramePan.Y) +
                right * ((config.PhoneCamSide + raceNudge.X) * MyPhoneMirror + phoneFramePan.X)) * scale + sitShift;
            // (as far out as the phone is on the arm's reach, along the camera's line from your face - aimed: along the way
            // the phone's held, the camera turned off it)
            var along = myArmKnown ? (phoneLockDistance ? myArmReach : RayToBall(myFaceAt, holdWay, myShoulderAt, myArmReach)) : SelfieReach * scale;
            // A high shot shortens the reach to the shoulder. Keep enough
            // standoff for the face even when the arm has to bend.
            phoneSelfieZoom = SelfieLensDistance(along, scale, config.PhoneCamToward, phoneViewDistance)
                + (SelfieStickOn ? SelfieStickOut * scale : 0);   // (on the stick: that much further out)
            HoldPhoneCamera(phoneSelfieZoom);
        } else {
            // the selfie camera turned round: out in front of your face (tipped the way you look), looking away from you. It
            // orbits a point out in front of it (the detour puts that the way it looks this frame), so turning the camera
            // turns the view round where the lens is
            var look = GameCameraLook;
            var (right, up) = PhoneAxes(look, Vector3.UnitY);
            phonePivotLocal = Local(BackPhoneLens((Vector3)obj->Position, scale));
            phonePivotShift = (right * phoneFramePan.X + up * phoneFramePan.Y) * scale + sitShift;
            phoneBackZoom = Math.Clamp(.22f * scale, .12f, .55f);
            HoldPhoneCamera(phoneBackZoom);
        }
        phonePivotKnown = true;
        // (third person: so close in, the game would go first person - and stay inside you)
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(camera != null && *(int*)&camera->ZoomMode == 0) *(int*)&camera->ZoomMode = 1;   // (first person -> third)
    }
}
