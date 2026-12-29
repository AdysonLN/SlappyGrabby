using System;
using System.Numerics;

namespace GrabbySlappy;

// (Experimental - Dev: "Camera follows flips") The selfie camera set by hand, right before the frame's drawn: on the
// phone, looking at your face, and "up" the way your chest's up - so it rolls and goes over with you (a backflip, a
// cartwheel), which the game's own camera never does (its horizon's always level, it stops short of straight up / down).
// The game's view is written over: the scene camera's place, what it looks at, its up and its view matrix (and the
// render camera's). Which way round the game builds its view matrix is checked against its own first - if ours doesn't
// match it, nothing's written (and it says so once).
// (Nothing puts the hook on yet: On has no caller. Kept on purpose, to be finished.)
/// <summary>Experimental camera hook (currently unwired) that overrides the selfie view matrix so the horizon rolls with flips.</summary>
/// <param name="selfie">The selfie as it is now; null: there's none.</param>
internal sealed class PhoneFlipCamera(Settings config, Func<PhoneFlipCamera.Selfie?> selfie) {
    /// <param name="Phone">Where it is; <paramref name="Top"/>: the way its top is.</param>
    /// <param name="Out">How far out from your face the lens is.</param>
    /// <param name="Size">Yours.</param>
    /// <param name="Pan">Moved to the right and up as framed, at your size 1.</param>
    /// <param name="Side">1; the phone in the right hand: -1.</param>
    internal readonly record struct Selfie(Vector3 Phone, Vector3 Top, Vector3 Face, float Out, float Size, Vector2 Pan, float Side);

    private int handed;   // 0: not checked yet, 1: right-handed, 2: left-handed, -1: didn't match - off
    private int logged;

    // (written where the game builds the camera's view for the frame - the scene camera's "update render", its 5th
    // virtual function: our place / look / up go in before it, our matrix over what it made after)
    private unsafe delegate void UpdateRenderDelegate(nint camera);
    private readonly GameHook<UpdateRenderDelegate> hook = new("the flip camera");

    /// <param name="anyway">A race's camera goes by it too (RacesEye.cs).</param>
    internal unsafe void On(bool anyway = false) {
        var now = clock.Elapsed.TotalSeconds;
        if((config.PhoneFlipCamera || anyway) && !hook.Settled(now) && hook.Ready(now, () => {
            var manager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance();
            var table = manager != null && manager->CurrentCamera != null ? *(nint**)manager->CurrentCamera : null;
            return table != null ? table[4] : 0;
        }, Detour)) Log.Trace("phone", "flip camera hooked");
    }

    /// <summary>(Before the game builds the view) a race you're in puts it where that wants it.</summary>
    private Action<nint> race = static _ => { };
    internal void Also(Action<nint> asked) => race = asked;

    internal void Off() => hook.Off();

    private unsafe void Detour(nint camera) {
        var ours = false;
        Matrix4x4 matrix = default;
        try { ours = Put(camera, out matrix); if(!ours) race(camera); }
        catch(Exception ex) { Log.Warning($"[phone] flip camera: {ex}"); }
        hook.Original?.Invoke(camera);   // (not known: the view stays the last frame's)
        if(!ours || logged >= 2) return;
        // (a couple of looks at what the game made of it - for working out its view)
        try {
            logged++;
            var c = (byte*)camera;
            var v = *(Matrix4x4*)(c + 0xA0);
            var render = *(byte**)(c + 0xE0);
            var rv = render != null ? *(Matrix4x4*)(render + 0x10) : default;
            Log.Trace("phone", $"flip camera after: pos {*(Vector3*)(c + 0x50)} look {*(Vector3*)(c + 0x80)} up {*(Vector3*)(c + 0x90)} view {v} render {rv} origin {(render != null ? *(Vector3*)(render + 0x90) : default)}");
        } catch(Exception) { }
    }

    /// <summary>(Before the game builds the view) our place / look / up put on the camera - and the matrix for after.</summary>
    private unsafe bool Put(nint cameraAddress, out Matrix4x4 matrix) {
        matrix = default;
        if(!config.PhoneFlipCamera || handed < 0 || selfie() is not { } shot) return false;
        if(!float.IsFinite(shot.Phone.X) || !float.IsFinite(shot.Face.X)) return false;
        var manager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance();
        if(manager == null || (nint)manager->CurrentCamera != cameraAddress) return false;
        var camera = (byte*)cameraAddress;
        ref var position = ref *(Vector3*)(camera + 0x50);
        ref var lookAt = ref *(Vector3*)(camera + 0x80);
        ref var up = ref *(Vector3*)(camera + 0x90);
        ref var view = ref *(Matrix4x4*)(camera + 0xA0);
        if(handed == 0) {
            handed = 1;
            Log.Trace("phone", $"flip camera before: pos {position} look {lookAt} up {up} view {view}");
        }
        // the view: on the phone (moved off it as set), at your face, up as the phone's top is (as a phone camera's is - it
        // turns with the hand: over in a flip, round in a cartwheel; never along the view, as the chest's up could be)
        var toward = SafeNormal(shot.Face - shot.Phone, -Vector3.UnitZ);
        var chestUp = SafeNormal(shot.Top - toward * Vector3.Dot(shot.Top, toward), Vector3.UnitY);
        var right = Vector3.Cross(toward, chestUp);
        var shift = (chestUp * (config.PhoneCamUp + shot.Pan.Y) + right * (config.PhoneCamSide * shot.Side + shot.Pan.X)) * shot.Size;
        var at = shot.Face - toward * shot.Out + shift;
        var target = shot.Face + shift;
        if((target - at).LengthSquared() < 1e-6f) return false;
        matrix = Matrix4x4.CreateLookAt(at, target, chestUp);
        position = at;
        lookAt = target;
        up = chestUp;
        return true;
    }
}
