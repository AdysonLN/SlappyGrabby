using System;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private DateTime leashWheelAt;
    private bool leashZoomKept;
    private float leashZoom, leashZoomInterp;

    // Ctrl over one on your leash (their body - or the breasts, a nipple chain): the wheel's the leash's, so the camera
    // can't zoom at all meanwhile - its nearest and furthest set to where it is now (put back after). Putting the zoom
    // back after the game had moved it still let it jump now and then.
    private bool zoomLocked;
    private float zoomMin, zoomMax, zoomHeld;
    private float zoomFovMin, zoomFovMax, zoomFovHeld = float.NaN;
    private nint zoomCamera;
    private DateTime zoomHoverAt;

    private unsafe void LockCameraZoom(bool on) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(on && camera != null && !phoneCamHeld) {   // (the phone has the camera: left alone - each puts back only its own)
            if(!zoomLocked || zoomCamera != (nint)camera) {
                if(zoomLocked) LockCameraZoom(false);
                zoomMin = camera->MinDistance; zoomMax = camera->MaxDistance;
                zoomCamera = (nint)camera;
                zoomLocked = true;
                zoomHeld = camera->Distance;
                // (and its field of view: the wheel zooms that too, once the camera's as near as it goes)
                zoomFovMin = CamFov(camera, 1); zoomFovMax = CamFov(camera, 2);
                zoomFovHeld = CamFov(camera, 0);
            }
            // (where it was when held: kept there - the far / near limits, and the zoom itself and where it's easing to)
            camera->MinDistance = camera->MaxDistance = zoomHeld;
            camera->Distance = camera->InterpDistance = zoomHeld;
            if(float.IsFinite(zoomFovHeld) && zoomFovHeld > 0) CamFov(camera, 1) = CamFov(camera, 2) = CamFov(camera, 0) = zoomFovHeld;
            return;
        }
        if(!zoomLocked) return;
        // (the camera it was held on, put back as it was - another one in front since (GPose, a cutscene): that one still;
        // the cameras are the camera manager's own, never freed)
        if(zoomCamera != 0) {
            var held = (FFXIVClientStructs.FFXIV.Client.Game.Camera*)zoomCamera;
            held->MinDistance = zoomMin; held->MaxDistance = zoomMax;
            if(float.IsFinite(zoomFovHeld) && zoomFovHeld > 0) { CamFov(held, 1) = zoomFovMin; CamFov(held, 2) = zoomFovMax; }
        }
        zoomLocked = false;
        zoomCamera = 0;
    }

    /// <summary>The camera's zoom: remembered (<paramref name="remember"/>), or put back as remembered.</summary>
    private unsafe void KeepCameraZoom(bool remember) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(camera == null) return;
        if(zoomLocked) return;   // (held still anyway)
        if(remember) {
            leashZoom = camera->Distance;
            leashZoomInterp = camera->InterpDistance;
            leashZoomKept = true;
        } else if(leashZoomKept) {
            camera->Distance = leashZoom;
            camera->InterpDistance = leashZoomInterp;
        }
    }
}
