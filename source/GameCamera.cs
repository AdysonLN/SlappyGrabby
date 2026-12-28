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

    /// <summary>That address is one of the cameras the game has now. One kept from before that isn't: neither read nor written to.</summary>
    internal static unsafe bool IsOne(nint camera) {
        var manager = CameraManager.Instance();
        if(manager == null) return false;
        fixed(void* cameras = manager->Cameras) return IsOne(camera, new ReadOnlySpan<nint>(cameras, manager->Cameras.Length));
    }
    internal static bool IsOne(nint camera, ReadOnlySpan<nint> cameras) => camera != 0 && cameras.Contains(camera);

    internal static unsafe bool FirstPerson() {
        var camera = Active();
        return camera != null && camera->ControlMode is CameraControlMode.FirstPerson or CameraControlMode.LockonFirstPerson or CameraControlMode.FirstPersonUnk;
    }

    /// <summary>The game's camera now: the way out from what it orbits to it (world).</summary>
    internal static Vector3 GameCameraWay => CameraOrbit(out var way, out _) ? way : Vector3.UnitZ;
    internal static Vector3 GameCameraLook => -GameCameraWay;
    internal static bool GameCameraKnown => CameraOrbit(out _, out _);

    /// <summary>The camera's place round what it looks at, as it is now (world): the way out to it, and that point.</summary>
    internal static unsafe bool CameraOrbit(out Vector3 way, out Vector3 target) {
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

    internal static unsafe Vector3 CameraLookDirection() {
        var manager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance();
        if(manager == null || manager->CurrentCamera == null) return Vector3.UnitZ;
        var camera = manager->CurrentCamera;
        var from = (Vector3)((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)camera)->Position;
        return SafeNormal((Vector3)camera->LookAtVector - from, Vector3.UnitZ);
    }

    /// <summary>The camera's field of view (0: now, 1: least, 2: most, 3: added by the game's setting) - radians, where
    /// Cammy finds them (ClientStructs' own "FoV" isn't the one the game zooms).</summary>
    internal static unsafe ref float CamFov(Camera* camera, int which) =>
        ref *(float*)((byte*)camera + 0x130 + which * 4);

    /// <summary>What's there now, least and most, are fields of view. Not: they stand somewhere else since a game patch, and nothing's written there.</summary>
    internal static unsafe bool FovThere(Camera* camera) => IsFov(CamFov(camera, 0)) && IsFov(CamFov(camera, 1)) && IsFov(CamFov(camera, 2));
    internal static bool IsFov(float fov) => fov is >= 0.01f and <= 3;   // (radians. The game's own: 0.69 to 0.78; a camera plugin's go further)

    /// <summary>One of the camera's heights for what it looks at (the offsets: PhoneCamera.cs).</summary>
    internal static unsafe float* LookAtLift(nint camera, int offset) => camera == 0 ? null : (float*)((byte*)camera + offset);
}
