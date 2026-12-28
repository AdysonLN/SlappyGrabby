using System;
using System.Numerics;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;

namespace GrabbySlappy;

// The phone's camera. The game's camera orbits a point (where it "looks at") at its zoom distance, turned as you turn
// it. With the phone up that point is ours (the camera's "get position" - its 17th virtual function, as Cammy's free cam
// sets it): Selfie - your face, the zoom your arm's length: the camera sits out where you've turned it, on the phone
// (the arm holds it there), looking at you. Back - the selfie turned round: the camera on the phone held out in front,
// looking away from you the way you turn it. (Kept in third person meanwhile - close in, the game switched to first person.)
// It's the one place that holds the game's camera for the phone (CameraHold.cs), and gives it back.
/// <param name="held">The selfie aimed: the way out from your face the phone's held, for the camera's own. Null: they're the same.</param>
/// <param name="first">Before the camera's taken hold of.</param>
internal sealed class PhoneCamera(Settings config, Func<Vector3, Vector3?> held, Action first) {
    /// <summary>What the camera's to show, of the phone (UI, every frame).</summary>
    /// <param name="Selfie">It looks at you; not: away from you, out of the back of the phone.</param>
    /// <param name="Known">Where you are is.</param>
    /// <param name="Middle">Selfie: your face. Back: where the lens is.</param>
    /// <param name="Out">Selfie: how far out from your face the lens is.</param>
    /// <param name="Size">Yours.</param>
    /// <param name="Pan">Moved to the right and up as framed, at your size 1.</param>
    /// <param name="Side">1; the phone in the right hand: -1.</param>
    internal readonly record struct View(bool Selfie, bool Known, Vector3 Middle, float Out, float Size, Vector2 Pan, float Side);

    private readonly CameraHold hold = new(first);
    private unsafe delegate void GetCameraPositionDelegate(nint camera, nint target, Vector3* position, byte swapPerson);
    private readonly GameHook<GetCameraPositionDelegate> hook = new("the phone's camera");
    private DateTime failedAt;

    private volatile int mode = -1;                   // -1: the game's camera; 0: selfie; 1: back camera (set by the UI)
    private float sitDownNow;                         // (the camera brought down for sitting, as it is now - eased)
    private Vector3 pivotLocal, pivotShift;           // (the point the camera orbits: from you (your turn's frame), and moved off it as set)
    private volatile bool pivotKnown;
    private volatile float selfieOut;                 // (the selfie camera's distance out from what it orbits)
    private volatile float backOut;                   // (back camera: how far behind the point it orbits - that point's out in front of the lens)
    // the game lifts what its camera looks at above the point we give it - by more the taller the character (its own
    // "look at the head" height): measured (where it looks vs what we gave it) and taken off, so it orbits the face itself
    private volatile float lift;                      // (how much the game adds on top - eased)
    private float sentY = float.NaN;                  // (the height we gave it last, to measure against)
    // the game's own "look at" height over your character (taller: higher - and Cammy's Look at Height Offset sets it):
    // nothing while the phone camera's up, put back as it was after
    private float liftWas = float.NaN;
    private nint liftCamera;                          // (the camera it's from)
    private const int LookAtLiftOffset = 0x234, LookAtLiftEasedOffset = 0x240;   // (the camera's field and its eased copy)

    internal delegate bool Points(nint camera, ref Vector3 position);
    /// <summary>A game you're at that has the camera for now (TableGame.cs). False: none.</summary>
    private Points games = static (nint _, ref Vector3 _) => false;
    internal void Also(Points asked) => games = asked;

    /// <summary>The game's camera is held as the phone's.</summary>
    internal bool Held => hold.Held;
    /// <summary>...and it's on the phone.</summary>
    internal bool OnPhone => pivotKnown;

    /// <summary>Hooked once - on the game's world camera (its virtual functions).</summary>
    internal unsafe void On() {
        var now = clock.Elapsed.TotalSeconds;
        if(!hook.Settled(now) && hook.Ready(now, () => {
            var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
            var camera = manager != null ? manager->Camera : null;
            var table = camera != null ? *(nint**)camera : null;
            return table != null ? table[16] : 0;
        }, Detour)) Log.Trace("phone", "camera hooked");
    }

    /// <summary>(Unloading: the camera itself is let go of with the phone.)</summary>
    internal void Off() {
        RestoreLookAtLift();
        hook.Off();
    }

    /// <summary>The camera's the game's again, as it was.</summary>
    internal void Release() {
        hold.LetGo();
        mode = -1;
        pivotKnown = false;
        lift = 0;
        sentY = float.NaN;
        RestoreLookAtLift();
    }

    /// <summary>How wide it sees (0: now, 1: least, 2: most, 3: the game's setting on top).</summary>
    internal static unsafe float Fov(int which) => Active() is var camera && camera != null ? CamFov(camera, which) : float.NaN;
    internal void Zoom(float fov) => hold.Zoom(fov);

    /// <summary>Turned once: round by so much, and to that height. False: it can't be now.</summary>
    internal unsafe bool Turn(float by, float height) {
        var camera = Active();
        if(!Held || camera == null || camera->DirVMin > camera->DirVMax) return false;
        camera->DirH = WrapPi(camera->DirH + by);
        camera->DirV = Math.Clamp(height, camera->DirVMin, camera->DirVMax);
        return true;
    }

    internal const float SelfieAimMost = 80f * MathF.PI / 180, CameraPitchMost = 89f * MathF.PI / 180;
    internal float SelfieMostUp => Math.Clamp(config.PhoneSelfieUp, 0, 89) * MathF.PI / 180;
    internal float SelfieMostDown => Math.Clamp(config.PhoneSelfieDown, 0, 89) * MathF.PI / 180;
    private float selfieVMinWas, selfieVMaxWas, selfieUpSet, selfieDownSet;
    private nint selfieLimitCamera;
    private float? pitchBeforeHold;

    internal unsafe void LimitSelfiePitch(Camera* camera, bool selfieAiming, float selfieAimHoldPitch, float selfieAimPitch) {
        // The game can change cameras while the same selfie is up.
        var fresh = (nint)camera != selfieLimitCamera;
        if(fresh) {
            RestoreSelfieLimits();
            selfieLimitCamera = (nint)camera;
        }
        if(camera == null) return;
        // (changed by something else meanwhile - a camera profile: that's what's put back after)
        if(fresh || camera->DirVMin != -selfieUpSet) selfieVMinWas = camera->DirVMin;
        if(fresh || camera->DirVMax != selfieDownSet) selfieVMaxWas = camera->DirVMax;

        // up / down: the camera's own limits (its height turn: less is higher up) - so far above your face, so far below
        // (aiming: so far either side of the way it's held; aimed: the usual, turned by the aim)
        var most = selfieAiming ? selfieAimHoldPitch + SelfieAimMost : SelfieMostUp + selfieAimPitch;
        var least = selfieAiming ? selfieAimHoldPitch - SelfieAimMost : -SelfieMostDown + selfieAimPitch;
        camera->DirVMin = -Math.Clamp(most, -CameraPitchMost, CameraPitchMost);
        camera->DirVMax = -Math.Clamp(least, -CameraPitchMost, CameraPitchMost);
        selfieUpSet = -camera->DirVMin; selfieDownSet = camera->DirVMax;
        // The selfie can bring the view inside its limits before we know where your face is.
        var pitch = camera->DirV;
        camera->DirV = Math.Clamp(pitch, camera->DirVMin, camera->DirVMax);
        if(fresh && camera->DirV != pitch && float.IsFinite(pitch)) pitchBeforeHold = pitch;
    }

    private unsafe bool HoldCamera(Camera* camera, float distance) {
        var selfie = (nint)camera == selfieLimitCamera;
        var fresh = hold.At(camera, distance, selfie ? pitchBeforeHold : null);
        if(selfie) pitchBeforeHold = null;
        return fresh;
    }

    internal unsafe void RestoreSelfieLimits() {
        var camera = (Camera*)selfieLimitCamera;   // (the one it was held on, in front now or not)
        var pitch = pitchBeforeHold;
        selfieLimitCamera = 0;
        pitchBeforeHold = null;
        if(camera == null || !IsOne((nint)camera)) return;   // (the game hasn't got it any more: left alone)
        if(camera->DirVMin == -selfieUpSet) camera->DirVMin = selfieVMinWas;
        if(camera->DirVMax == selfieDownSet) camera->DirVMax = selfieVMaxWas;
        if(camera->DirVMin <= camera->DirVMax) camera->DirV = Math.Clamp(pitch ?? camera->DirV, camera->DirVMin, camera->DirVMax);
    }

    // the selfie camera turns with your body (you turning, a dance spinning you): the body's turn since last frame is put
    // on the game camera's own turn - it stays where it was round you, the phone with it. Which way round the game's turn
    // goes is learned from your own turning of it (its turn vs where it went), till then the usual way
    private float lastBodyYaw, lastDirH, lastOrbitYaw;
    private int cameraTurnSign = 1, cameraTurnVotes;
    internal int TurnSign => cameraTurnSign;

    internal unsafe void TurnBackToFace(Camera* camera, float selfieAimYaw, float selfieAimPitch) {
        if(camera != null) {
            var back = WrapPi(cameraTurnSign * -selfieAimYaw);
            camera->DirH = WrapPi(camera->DirH + back);
            lastDirH = WrapPi(lastDirH + back);   // (not your turn: nothing learnt from it)
            var (min, max) = (camera->DirVMin, camera->DirVMax);
            if(min <= max) camera->DirV = Math.Clamp(camera->DirV + selfieAimPitch, min, max);
        }
    }

    internal unsafe float TurnWithBody(Camera* camera, float myBodyYaw, float orbitYaw) {
        // (learning: the camera's turn moved by you vs where it went round)
        var turned = WrapPi(camera->DirH - lastDirH);
        var went = WrapPi(orbitYaw - lastOrbitYaw);
        // the body's turn since last frame: the camera turned with it
        var bodyTurned = WrapPi(myBodyYaw - lastBodyYaw);
        // (learnt only while the body's still - then all the camera's turn is yours)
        if(MathF.Abs(bodyTurned) < 0.002f && MathF.Abs(turned) > 0.01f && MathF.Abs(went) > 0.01f && MathF.Abs(MathF.Abs(turned) - MathF.Abs(went)) < 0.3f * MathF.Abs(turned)) {
            var sign = MathF.Sign(turned) == MathF.Sign(went) ? 1 : -1;
            cameraTurnVotes = sign == cameraTurnSign ? 0 : cameraTurnVotes + 1;
            if(cameraTurnVotes >= 8) { cameraTurnSign = sign; cameraTurnVotes = 0; }
        }
        if(MathF.Abs(bodyTurned) > 1e-5f && MathF.Abs(bodyTurned) < 1.5f) camera->DirH = WrapPi(camera->DirH + cameraTurnSign * bodyTurned);
        return bodyTurned;
    }

    internal unsafe void KeepInReach(Camera* camera, float round, float kept) {
        if(kept != round) camera->DirH = WrapPi(camera->DirH + cameraTurnSign * (kept - round));
    }

    internal unsafe void RememberSelfieTurn(Camera* camera, float myBodyYaw, float orbitYaw) {
        lastBodyYaw = myBodyYaw;
        lastDirH = camera->DirH;
        lastOrbitYaw = orbitYaw;
    }

    private const float PhoneStickTurnRate = 1.8f;   // (radians a second, pushed all the way)

    /// <summary>The stick pushed: the view turns that way (right: to the right, up: up), faster the further it's pushed.</summary>
    internal unsafe void PhoneStickTurn(Vector2 phoneStick, float dt) {
        var push = phoneStick.Length();
        const float dead = .12f;
        if(push <= dead || dt <= 0) return;
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(camera == null) return;
        var speed = MathF.Pow((push - dead) / (1 - dead), 1.6f) * PhoneStickTurnRate * dt / push;
        // (a turn of the view's yaw left is a turn up of atan2(x, z) - the camera's way round goes with it, by the
        // learnt sign; its height turn: more DirV, the view up)
        var yaw = -phoneStick.X * speed;
        camera->DirH = WrapPi(camera->DirH + cameraTurnSign * yaw);
        lastDirH = WrapPi(lastDirH + cameraTurnSign * yaw);   // (ours: nothing learnt from it)
        if(camera->DirVMin <= camera->DirVMax)
            camera->DirV = Math.Clamp(camera->DirV - phoneStick.Y * speed, camera->DirVMin, camera->DirVMax);
    }

    private Vector2 phoneShake;                            // (put on the camera's own turn now: round, up - radians)
    internal Vector2 Shake => phoneShake;

    /// <summary>The shake on the camera's own turn: last frame's taken off, this one's put on - your own turning of it stays.</summary>
    internal unsafe void PutPhoneShake(Vector2 shake) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(camera == null || camera->DirVMin > camera->DirVMax) { phoneShake = default; return; }
        camera->DirH = WrapPi(camera->DirH + shake.X - phoneShake.X);
        var was = camera->DirV;
        camera->DirV = Math.Clamp(was + shake.Y - phoneShake.Y, camera->DirVMin, camera->DirVMax);
        phoneShake = new Vector2(shake.X, phoneShake.Y + camera->DirV - was);   // (at its stop: only as much as went on)
    }

    internal void EndShake() {
        if(phoneShake != default) PutPhoneShake(default);
        phoneShake = default;
    }

    private unsafe void Detour(nint camera, nint target, Vector3* position, byte swapPerson) {
        var original = hook.Original;
        original?.Invoke(camera, target, position, swapPerson);
        try {
            Presence.OnThread("the camera's position");
            // (the game's own not known: what the camera looked at last - not whatever was in there)
            if(original == null && position != null && CameraOrbit(out _, out var looked)) *position = looked;
            // (in a kart, at a pool table, at a card table: those have it)
            if(position != null && games(camera, ref *position)) return;
            if(mode < 0 || !pivotKnown || position == null) return;
            if(camera == 0 || camera != (nint)Active()) return;
            // (worked out now from where you are this very frame - kept as an offset from you: walking, it doesn't trail behind)
            if(Objects.LocalPlayer is not { } self) return;
            var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)self.Address;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, obj->Rotation);
            var pivot = (Vector3)obj->Position + Vector3.Transform(pivotLocal, turn) + pivotShift;
            // (back camera: what it orbits is out in front, the way it looks now - so it sits on the phone, looking away from you)
            if(mode == 1 && CameraOrbit(out var way, out _)) pivot -= way * backOut;
            // (selfie, aimed: moved so the camera's still on the lens - out the way the phone's held - looking along its own way)
            if(mode == 0 && CameraOrbit(out var selfieWay, out _) && held(selfieWay) is { } heldWay) pivot += (heldWay - selfieWay) * selfieOut;
            pivot.Y -= lift;
            if(float.IsFinite(pivot.X) && float.IsFinite(pivot.Y) && float.IsFinite(pivot.Z)) { *position = pivot; sentY = pivot.Y; }
        } catch(Exception ex) {
            if((DateTime.UtcNow - failedAt).TotalSeconds > 10) { failedAt = DateTime.UtcNow; Log.Warning($"[phone] camera: {ex}"); }
        }
    }

    /// <summary>The game's look-at height: nothing for now (kept to put back) - so the camera orbits the face we give it,
    /// whatever your height or Cammy's setting.</summary>
    private unsafe void ZeroLookAtLift() {
        var camera = (nint)Active();
        if(camera != liftCamera) RestoreLookAtLift();   // (another camera now: the last one's put back first)
        var set = LookAtLift(camera, LookAtLiftOffset);
        var eased = LookAtLift(camera, LookAtLiftEasedOffset);
        if(set == null || eased == null || !float.IsFinite(*set) || MathF.Abs(*set) > 20f) return;   // (not what it should be: left alone)
        if(float.IsNaN(liftWas)) { liftWas = *set; liftCamera = camera; }
        *set = 0;
        if(float.IsFinite(*eased) && MathF.Abs(*eased) <= 20f) *eased = 0;
    }

    /// <summary>The phone camera's down: the game's look-at height as it was (it eases back to it).</summary>
    private unsafe void RestoreLookAtLift() {
        if(float.IsNaN(liftWas)) return;
        var set = IsOne(liftCamera) ? LookAtLift(liftCamera, LookAtLiftOffset) : null;   // (one the game hasn't got any more: left alone)
        if(set != null && float.IsFinite(*set) && MathF.Abs(*set) <= 20f) *set = liftWas;
        liftWas = float.NaN;
    }

    private static readonly string[] RaceNames = { "?", "Hyur", "Elezen", "Lalafell", "Miqo'te", "Roegadyn", "Au Ra", "Hrothgar", "Viera" };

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
    private Vector2 RaceNudge(nint actor) => DrawnRaceKey(actor) is { } key && config.PhoneCamRace.TryGetValue(key, out var nudge) ? nudge : Vector2.Zero;

    /// <summary>(UI, every frame) What the camera orbits and how far out: Selfie - your face, your arm's length; Back - the phone, right on it.</summary>
    /// <returns>It's held; <paramref name="fresh"/>: only now taken hold of.</returns>
    internal unsafe bool Follow(in View view, out bool fresh) {
        fresh = false;
        var wanted = view.Selfie ? 0 : 1;
        if(mode != wanted) sentY = float.NaN;
        mode = wanted;
        if(!view.Known) { pivotKnown = false; lift = 0; sentY = float.NaN; RestoreLookAtLift(); return false; }
        ZeroLookAtLift();
        // (what the game added on top of the height we gave it last frame: where the camera looks, minus that)
        if(!float.IsNaN(sentY) && CameraOrbit(out _, out var lookingAt)) {
            var added = lookingAt.Y - sentY;
            if(float.IsFinite(added) && MathF.Abs(added) < 1.5f) {
                var was = lift;
                lift += (added - lift) * (1 - MathF.Exp(-Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0, 0.1f) * 8));
                if(MathF.Abs(was) < 0.005f && MathF.Abs(added) >= 0.005f) Log.Debug($"[phone] the game lifts the camera {added:0.000} m above the face - taken off");
            }
        }
        var scale = view.Size;
        if(Objects.LocalPlayer is not { } self) { pivotKnown = false; return false; }
        var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)self.Address;
        // (sat down - /sit on a chair, /groundsit: the camera sits too high there - brought down as set, eased in / out
        // as you sit and stand)
        var sitting = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)self.Address)->Mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;
        sitDownNow += ((sitting ? config.PhoneSitDown : 0) - sitDownNow) * (1 - MathF.Exp(-Math.Clamp(Dalamud.Bindings.ImGui.ImGui.GetIO().DeltaTime, 0, 0.1f) * 4));
        // (your race / body as drawn: its own nudge - up straight, and to the right in the shot)
        var raceNudge = RaceNudge(self.Address);
        var sitShift = Vector3.UnitY * (config.PhoneCamHeight + raceNudge.Y - sitDownNow) * scale;   // (and straight up / down as set)
        var unturn = Quaternion.Inverse(Quaternion.CreateFromAxisAngle(Vector3.UnitY, obj->Rotation));
        Vector3 Local(Vector3 world) => Vector3.Transform(world - (Vector3)obj->Position, unturn);
        float distance;
        if(view.Selfie) {
            // the camera orbits your face at arm's length: it sits out where you've turned it, the arm holds the phone
            // right there (moved off it as set: up / to the side, toward your face)
            var holdWay = held(GameCameraWay) ?? GameCameraWay;
            var (right, up) = PhoneAxes(-holdWay, Vector3.UnitY);
            pivotLocal = Local(view.Middle);
            pivotShift = (up * (config.PhoneCamUp + view.Pan.Y) +
                right * ((config.PhoneCamSide + raceNudge.X) * view.Side + view.Pan.X)) * scale + sitShift;
            distance = selfieOut = view.Out;
        } else {
            // the selfie camera turned round: out in front of your face (tipped the way you look), looking away from you. It
            // orbits a point out in front of it (the detour puts that the way it looks this frame), so turning the camera
            // turns the view round where the lens is
            var look = GameCameraLook;
            var (right, up) = PhoneAxes(look, Vector3.UnitY);
            pivotLocal = Local(view.Middle);
            pivotShift = (right * view.Pan.X + up * view.Pan.Y) * scale + sitShift;
            distance = backOut = Math.Clamp(.22f * scale, .12f, .55f);
        }
        var camera = Active();
        if(camera != null) fresh = HoldCamera(camera, distance);
        pivotKnown = true;
        // (third person: so close in, the game would go first person - and stay inside you)
        if(camera != null && *(int*)&camera->ZoomMode == 0) *(int*)&camera->ZoomMode = 1;   // (first person -> third)
        return camera != null;
    }
}
