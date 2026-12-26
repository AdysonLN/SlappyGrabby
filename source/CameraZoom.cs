using System;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;

namespace GrabbySlappy;

// Ctrl over one on your leash (their body - or the breasts, a nipple chain): the wheel's the leash's, so the camera
// can't zoom at all meanwhile - its nearest and furthest set to where it is now (put back after). Putting the zoom
// back after the game had moved it still let it jump now and then.
/// <summary>The camera's zoom while the wheel is for something else: held still, or put back after a turn of the wheel.</summary>
/// <param name="phoneHas">The phone has the camera: left alone - each puts back only its own.</param>
/// <param name="time">Seconds.</param>
internal sealed unsafe class CameraZoom(Func<bool> phoneHas, Func<double> time) {
    // held still
    private nint on;                                  // (the camera it's held on. 0: none)
    private float least, most, held;
    private float fovLeast, fovMost, fovHeld = float.NaN;
    private double overAt = double.NegativeInfinity;
    // put back
    private double turnedAt = double.NegativeInfinity;
    private bool kept;
    private float distance, eased;

    /// <summary>Every frame: held still while Ctrl is over somebody whose wheel it is.</summary>
    internal void Tick(bool ctrl, bool over, bool may) {
        var now = time();
        if(ctrl && over) overAt = now;
        // (held on a moment after, while Ctrl still is: a frame off them doesn't let one through)
        if(ctrl && may && now - overAt < 0.4) Hold();
        else LetGo();
    }

    private void Hold() {
        var camera = GameCamera.Active();
        if(camera == null || phoneHas()) { LetGo(); return; }
        if(on != (nint)camera) {
            LetGo();
            least = camera->MinDistance; most = camera->MaxDistance;
            on = (nint)camera;
            held = camera->Distance;
            // (and its field of view: the wheel zooms that too, once the camera's as near as it goes)
            fovLeast = CamFov(camera, 1); fovMost = CamFov(camera, 2);
            fovHeld = CamFov(camera, 0);
        }
        // (where it was when held: kept there - the far / near limits, and the zoom itself and where it's easing to)
        camera->MinDistance = camera->MaxDistance = held;
        camera->Distance = camera->InterpDistance = held;
        if(float.IsFinite(fovHeld) && fovHeld > 0) CamFov(camera, 1) = CamFov(camera, 2) = CamFov(camera, 0) = fovHeld;
    }

    /// <summary>Not held any more: its limits as they were.</summary>
    internal void LetGo() {
        if(on == 0) return;
        // (the camera it was held on, put back as it was - another one in front since (GPose, a cutscene): that one still;
        // the cameras are the camera manager's own, never freed)
        var camera = (Camera*)on;
        on = 0;
        camera->MinDistance = least; camera->MaxDistance = most;
        if(float.IsFinite(fovHeld) && fovHeld > 0) { CamFov(camera, 1) = fovLeast; CamFov(camera, 2) = fovMost; }
    }

    // ---- the game zooms on the wheel too: where the camera was before a turn of it is put back for a moment after

    /// <summary>The wheel was turned for something else within the last half second.</summary>
    private bool JustTurned => time() - turnedAt < 0.5;

    /// <summary>The wheel's for something else, and still: this is where the camera's to stay.</summary>
    internal void Keep() {
        if(JustTurned || on != 0) return;   // (held still anyway)
        var camera = GameCamera.Active();
        if(camera == null) return;
        distance = camera->Distance;
        eased = camera->InterpDistance;
        kept = true;
    }

    /// <summary>The wheel's the camera's again.</summary>
    internal void Forget() { if(!JustTurned) kept = false; }

    /// <summary>It was turned, for something else.</summary>
    internal void Turned() {
        turnedAt = time();
        PutBack();
    }

    /// <summary>Every frame: for a moment after a turn the camera's put back where it was.</summary>
    internal void PutBack() {
        if(!JustTurned || !kept || on != 0) return;
        var camera = GameCamera.Active();
        if(camera == null) return;
        camera->Distance = distance;
        camera->InterpDistance = eased;
    }
}
