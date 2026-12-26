using System;
using System.Numerics;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;
using CameraControlMode = FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;

namespace GrabbySlappy;

// The game's camera, read. Used by name alone (Globals.cs).
internal static class GameCamera {
    internal static unsafe bool CameraPosition(out Vector3 position) {
        position = default;
        var manager = SceneCameraManager.Instance();
        if(manager == null) return false;
        SceneCamera* camera = manager->CurrentCamera;
        if(camera == null) return false;
        position = ((SceneObject*)camera)->Position;
        return float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
    }

    /// <summary>Which way the camera looks (the drawing camera: from where it is to what it looks at) - right however
    /// far back it is, first person too (where the camera's own turn means something else - you walked backwards).</summary>
    internal static unsafe float? LookYaw() {
        var manager = SceneCameraManager.Instance();
        if(manager == null || manager->CurrentCamera == null) return null;
        var camera = manager->CurrentCamera;
        var from = ((SceneObject*)camera)->Position;
        var look = (Vector3)camera->LookAtVector - (Vector3)from;
        if(!float.IsFinite(look.X) || !float.IsFinite(look.Z) || look.X * look.X + look.Z * look.Z < 1e-6f) return null;
        return MathF.Atan2(look.X, look.Z);
    }

    /// <summary>The camera in front: what the wheel zooms and the mouse turns. Null: there's none.</summary>
    internal static unsafe Camera* Active() {
        var manager = CameraManager.Instance();
        return manager != null ? manager->GetActiveCamera() : null;
    }

    internal static unsafe bool FirstPerson() {
        var camera = Active();
        return camera != null && camera->ControlMode is CameraControlMode.FirstPerson or CameraControlMode.LockonFirstPerson or CameraControlMode.FirstPersonUnk;
    }

    /// <summary>The camera's field of view (0: now, 1: least, 2: most, 3: added by the game's setting) - radians, where
    /// Cammy finds them (ClientStructs' own "FoV" isn't the one the game zooms).</summary>
    internal static unsafe ref float CamFov(Camera* camera, int which) =>
        ref *(float*)((byte*)camera + 0x130 + which * 4);
}
