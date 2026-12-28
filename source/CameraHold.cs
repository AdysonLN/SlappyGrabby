using System;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;

namespace GrabbySlappy;

/// <summary>The game's camera held at the phone's distance and with the phone's view, and what was before kept: put back as it's let go of.</summary>
/// <param name="first">Before one's taken hold of: whoever else of ours holds it lets go, so what's kept is your own camera's.</param>
internal sealed unsafe class CameraHold(Action first) {
    private Camera* held;                  // (null: none)
    private float minWas, maxWas, distanceWas, tiltWas, yawWas, pitchWas;
    private bool wasFirstPerson;
    private float minSet, maxSet;
    // the phone's zoom is its own field of view, the game's put back after
    private float fovWas, fovMinWas, fovMaxWas, fovAddedWas, fovSet = float.NaN;
    private bool fovThere, fovSaid;       // (not there: only its distance is held)

    internal bool Held => held != null;

    /// <summary>Every frame: the camera kept that far out. True: it's only now taken hold of.</summary>
    internal bool At(Camera* camera, float distance, float? pitchBefore) {
        var fresh = held != camera;
        if(fresh) {
            LetGo();
            first();
            minWas = camera->MinDistance; maxWas = camera->MaxDistance; distanceWas = camera->Distance;
            tiltWas = camera->TiltOffset;
            yawWas = camera->DirH;
            pitchWas = pitchBefore ?? camera->DirV;
            wasFirstPerson = *(int*)&camera->ZoomMode == 0;
            fovWas = CamFov(camera, 0); fovMinWas = CamFov(camera, 1); fovMaxWas = CamFov(camera, 2); fovAddedWas = CamFov(camera, 3);
            held = camera;
            fovThere = FovThere(camera);
            if(!fovThere && !fovSaid) {
                fovSaid = true;
                Log.Warning($"[phone] the camera's field of view isn't where it was ({fovWas}, {fovMinWas} to {fovMaxWas}): left alone, the phone can't zoom");
            }
        } else {
            // (something else changed them meanwhile - a camera plugin's profile (Cammy's), the game's own setting:
            // that's what's put back after, not what it was when the phone came out)
            if(camera->MinDistance != minSet) minWas = camera->MinDistance;
            if(camera->MaxDistance != maxSet) maxWas = camera->MaxDistance;
            if(camera->TiltOffset != 0) tiltWas = camera->TiltOffset;
        }
        camera->MinDistance = camera->MaxDistance = distance;
        camera->Distance = camera->InterpDistance = distance;
        minSet = camera->MinDistance; maxSet = camera->MaxDistance;
        // (the game's "3rd Person Camera Angle" setting tips the view up / down off what it orbits: none while it's the
        // phone - it looks straight back at you, and where it sits is worked out from what it looks at)
        camera->TiltOffset = 0;
        return fresh;
    }

    /// <summary>Every frame, after <see cref="At"/>: how wide it sees.</summary>
    internal void Zoom(float fov) {
        var camera = held;
        if(camera == null || !fovThere) return;
        if(float.IsFinite(fovSet) && CamFov(camera, 1) != fovSet) fovMinWas = CamFov(camera, 1);   // (a camera profile changed it meanwhile)
        if(float.IsFinite(fovSet) && CamFov(camera, 2) != fovSet) fovMaxWas = CamFov(camera, 2);
        CamFov(camera, 1) = CamFov(camera, 2) = CamFov(camera, 0) = fov;
        if(CamFov(camera, 3) != 0) { fovAddedWas = CamFov(camera, 3); CamFov(camera, 3) = 0; }   // (the game's "field of view" setting: not on top)
        fovSet = fov;
    }

    internal void LetGo() {
        // (the camera it was held on - another one in front since, a cutscene's: that one still, as in CameraZoom.cs)
        var camera = held;
        if(camera == null) return;
        held = null;
        if(!IsOne((nint)camera)) { fovSet = float.NaN; return; }   // (one the game hasn't got any more: left alone)
        // (put back only what's still ours - changed by something else since (a camera profile), it's left as that is)
        if(camera->MinDistance == minSet) camera->MinDistance = minWas;
        if(camera->MaxDistance == maxSet) camera->MaxDistance = maxWas;
        camera->Distance = camera->InterpDistance = Math.Clamp(distanceWas, camera->MinDistance, MathF.Max(camera->MinDistance, camera->MaxDistance));
        if(camera->TiltOffset == 0) camera->TiltOffset = tiltWas;
        if(float.IsFinite(yawWas)) camera->DirH = yawWas;
        if(float.IsFinite(pitchWas) && camera->DirVMin <= camera->DirVMax)
            camera->DirV = Math.Clamp(pitchWas, camera->DirVMin, camera->DirVMax);
        if(wasFirstPerson && *(int*)&camera->ZoomMode == 1) *(int*)&camera->ZoomMode = 0;
        // (the view put back - what's still ours)
        if(!float.IsFinite(fovSet)) return;
        if(CamFov(camera, 1) == fovSet) CamFov(camera, 1) = fovMinWas;
        if(CamFov(camera, 2) == fovSet) CamFov(camera, 2) = fovMaxWas;
        if(CamFov(camera, 3) == 0) CamFov(camera, 3) = fovAddedWas;
        if(CamFov(camera, 0) == fovSet) CamFov(camera, 0) = Math.Clamp(fovWas, MathF.Min(CamFov(camera, 1), CamFov(camera, 2)), MathF.Max(CamFov(camera, 1), CamFov(camera, 2)));
        fovSet = float.NaN;
    }
}
