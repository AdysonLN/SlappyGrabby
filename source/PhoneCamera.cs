using System;
using System.Numerics;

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
        camera->DirH = WrapAngle(camera->DirH + by);
        camera->DirV = Math.Clamp(height, camera->DirVMin, camera->DirVMax);
        return true;
    }

    private unsafe void Detour(nint camera, nint target, Vector3* position, byte swapPerson) {
        var original = hook.Original;
        original?.Invoke(camera, target, position, swapPerson);
        try {
            Presence.OnThread("the camera's position");
            // (the game's own not known: what the camera looked at last - not whatever was in there)
            if(original == null && position != null && CameraOrbit(out _, out var looked)) *position = looked;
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
        if(camera != null) fresh = hold.At(camera, distance);
        pivotKnown = true;
        // (third person: so close in, the game would go first person - and stay inside you)
        if(camera != null && *(int*)&camera->ZoomMode == 0) *(int*)&camera->ZoomMode = 1;   // (first person -> third)
        return camera != null;
    }
}
