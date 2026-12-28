using System;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;
using SlappyProps;
using RenderCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Camera;

namespace GrabbySlappy;

// At the wheel: what you press, and the camera behind you. Your own keys for walking (or the stick) drive it, whatever they're set to: they're read where the game reads them, and it gets nothing of them.
internal sealed partial class Races {
    private float raceGas, raceSteer, raceGasKeys, raceSteerKeys; private bool raceSlides, raceBurns; private readonly bool[] raceUse = new bool[2], raceUseWas = new bool[2]; private double raceWalkedAt = -9;
    internal const float RaceNearest = .015f / RaceTrack.Big;
    internal bool RaceSits => raceMine.Length > 0 && raceLives.TryGetValue(raceMine, out var live) && live.World.Mine >= 0;

    /// <summary>(The game's asked which way you walk) It's the kart you mean. True: nothing left of it for your feet.</summary>
    internal unsafe bool RaceWalks(float* left, float* forward, float* turn, bool more) {
        if(!RaceSits) return false; if(!more) (raceGas, raceSteer, raceWalkedAt) = (Math.Clamp(*forward, -1, 1), Math.Clamp(*left + *turn, -1, 1), RaceNow); else if(*forward > .1f) raceGas = 1; (*left, *forward, *turn) = (0, 0, 0); return true;
    }
    /// <summary>(Every game tick, before the game reads its keys) Space slides, Shift burns what's in the tank, Q and E use what you've got; without a hook on the game's walking the usual keys drive.</summary>
    internal void RaceKeysTick() {
        if(raceMine.Length == 0) return; var ours = RaceSits && config.Enabled && !typingNow && CapturingKey == 0 && GameInFront(); if(!ours) { (raceGas, raceSteer, raceGasKeys, raceSteerKeys, raceSlides, raceBurns) = (0, 0, 0, 0, false, false); return; }
        bool Down(VirtualKey key) { var down = (GetAsyncKeyState((int)key) & 0x8000) != 0; if(down && GrabbySlappy.Services.Keys.IsVirtualKeyValid(key) && GrabbySlappy.Services.Keys[key]) GrabbySlappy.Services.Keys[key] = false; return down; }
        bool Held(Dalamud.Game.ClientState.GamePad.GamepadButtons b) => Pad.Raw(b) > 0; raceSlides = Down(VirtualKey.SPACE) | Held(Dalamud.Game.ClientState.GamePad.GamepadButtons.R2); raceBurns = Down(VirtualKey.SHIFT) | Down(VirtualKey.LSHIFT) | Held(Dalamud.Game.ClientState.GamePad.GamepadButtons.L2);
        for(var i = 0; i < 2; i++) { var use = i == 0 ? Down(VirtualKey.Q) | Held(Dalamud.Game.ClientState.GamePad.GamepadButtons.L1) : Down(VirtualKey.E) | Held(Dalamud.Game.ClientState.GamePad.GamepadButtons.R1); if(use && !raceUseWas[i]) raceUse[i] = true; raceUseWas[i] = use; }
        (raceGasKeys, raceSteerKeys) = (0, 0); if(!walkHook) { raceGasKeys = (Down(VirtualKey.W) || Down(VirtualKey.UP) ? 1 : 0) - (Down(VirtualKey.S) || Down(VirtualKey.DOWN) ? 1 : 0); raceSteerKeys = (Down(VirtualKey.A) || Down(VirtualKey.LEFT) ? 1 : 0) - (Down(VirtualKey.D) || Down(VirtualKey.RIGHT) ? 1 : 0); }
    }
    internal RaceInput? raceTestInput;                           // (the tests: at the wheel instead of you)
    private RaceInput RaceDrives() { if(raceTestInput is { } t) return t; if(RaceNow - raceWalkedAt > .3) (raceGas, raceSteer) = (0, 0); var wobble = tipsy.Drunk > .05f ? MathF.Sin((float)RpClock * 1.9f) * .45f * tipsy.Drunk : 0; return new RaceInput { Gas = !walkHook ? raceGasKeys : raceGas, Steer = Math.Clamp((!walkHook ? raceSteerKeys : raceSteer) + wobble, -1, 1), Slide = raceSlides, Nitro = raceBurns }; }

    // ---- the camera, behind the kart and looking the way it does. The game's own is held about there (what it leaves out, where you hear from goes by that); what's drawn is seen through one of our own, put exactly
    // where it belongs right before every picture: the game's follows a frame late and keeps clear of floors and walls, which down there was a jerk now and then

    private float raceCamMin, raceCamMax, raceCamFar, raceCamYaw, raceCamPitch, raceCamLow, raceCamHigh, raceCamFov, raceCamWay, raceCamWide, raceNearWas = -1, raceCamFast, raceShake, raceEyeWay, raceEyeFloor, raceEyeBack; private nint raceCamera; private volatile bool raceCamOn; private Vector3 raceCamAt; private int raceCamFor;
    private Vector3 raceEye, raceEyeLook; internal static volatile bool raceEyeOn; internal static Matrix4x4? raceThrough;   // (in the world; what's seen through it, and with its lens)

    private const double RaceTurnsBack = 3; private float raceTurned, raceTurnedBy, raceDirSet = float.NaN; private double raceTurnedAt = -99;   // (seconds; how far round it's been turned, as the world has it and as the track does)
    private static bool RaceMouseHeld => ((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 0x8000) != 0;
    /// <summary>Whether round to the left is round to the left on that track as well: 1, or -1.</summary>
    private float RaceTurnsAs(Prop p) { var o = RaceAt(p, Vector3.Zero); Vector3 a = RaceAt(p, Vector3.UnitX) - o, b = RaceAt(p, new Vector3(.98f, .2f, 0)) - o; return WrapPi(MathF.Atan2(b.X, b.Z) - MathF.Atan2(a.X, a.Z)) < 0 ? -1 : 1; }
    /// <summary>(Every frame.)</summary>
    private unsafe void RaceCameraHeld() {
        if(RaceYours(out var item, out var kart) is not { } live || kart < 0 || phone.IsOut || SelfActor() is not { } me || !RacePodiumOn(live) && !(raceActs.TryGetValue(me.Address, out var act) && act.In >= .35f)) { RaceCameraBack(); return; } var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance(); var camera = manager != null ? manager->GetActiveCamera() : null; if(camera == null) return; its.Camera.On(); its.Eye.On(true);
        var p = item.P; var dt = Math.Clamp(lastDt, 0, .1f); if(*(int*)&camera->ZoomMode == 0) *(int*)&camera->ZoomMode = 1;   // (never through your own eyes: you wouldn't be drawn)
        var first = !raceCamOn || raceCamera != (nint)camera; if(first) { RaceCameraBack(); (raceCamMin, raceCamMax, raceCamFar, raceCamYaw, raceCamPitch, raceCamLow, raceCamHigh, raceCamFov) = (camera->MinDistance, camera->MaxDistance, camera->Distance, camera->DirH, camera->DirV, camera->DirVMin, camera->DirVMax, camera->FoV); (raceCamera, raceCamOn, raceCamAt, raceCamWide, raceCamFor) = ((nint)camera, true, default, 0, 0); }
        // (turned round with the mouse: seen from there, and back behind the kart once it's been left alone for a while)
        if(first || float.IsNaN(raceDirSet)) (raceTurned, raceTurnedAt) = (0, -99); else { var by_ = WrapPi(camera->DirH - raceDirSet) * cameraTurnSign; if(MathF.Abs(by_) is > .0004f and < 1.5f && RaceMouseHeld) { raceTurned = WrapPi(raceTurned + by_); raceCamWay = WrapPi(raceCamWay + by_); raceTurnedAt = RpClock; } else if(RpClock - raceTurnedAt > RaceTurnsBack) raceTurned *= MathF.Exp(-dt * 2.8f); }
        raceTurnedBy = raceTurned * RaceTurnsAs(p);
        // where it is and where it looks, on the track
        Vector3 eye, at; if(RacePodiumEye(live) is { } stand) (eye, at) = stand; else (eye, at) = RaceBehind(live, live.World.Karts[kart], kart, dt, first);
        raceShake = MathF.Max(0, raceShake - dt * 2.8f); var shakes = raceShake * raceShake * .020f; var beat = (float)(RpClock % 100); var shook = new Vector3(MathF.Sin(beat * 61) * shakes, MathF.Sin(beat * 73 + 1) * shakes, MathF.Sin(beat * 87 + 2) * shakes); (raceEye, raceEyeLook) = (RaceAt(p, eye + shook), RaceAt(p, at + shook)); var look = raceEyeLook - raceEye; var far = look.Length(); if(!(far > 1e-5f) || !float.IsFinite(far)) { raceEyeOn = false; return; }
        // the game's: turned the same way from the same spot
        raceCamAt = raceEyeLook; var wants = MathF.Atan2(look.X, look.Z); if(first) raceCamWay = GameCamera.LookYaw() ?? wants; var by = WrapPi(wants - raceCamWay) * (1 - MathF.Exp(-dt * 12)); raceCamWay = WrapPi(raceCamWay + by); var off = GameCamera.LookYaw() is { } looks ? WrapPi(raceCamWay - looks) : 0; camera->DirH = WrapPi(camera->DirH + cameraTurnSign * (by + off * (raceCamFor < 40 ? .18f : .10f))); raceCamFor++; raceDirSet = camera->DirH;
        camera->DirVMin = camera->DirVMax = camera->DirV = MathF.Asin(Math.Clamp(look.Y / far, -.98f, .98f)); camera->MinDistance = camera->MaxDistance = camera->Distance = camera->InterpDistance = far;
        // (faster: further round you; right on it as something pushes)
        var k = live.World.Karts[kart]; raceCamFast += (Math.Clamp(MathF.Abs(k.Pace) / RaceCar.Tops[live.World.Told.Speed], 0, 1.5f) - raceCamFast) * (1 - MathF.Exp(-dt * 4)); raceCamWide += ((k.Burns ? 1 : k.Boost ? .7f : 0) - raceCamWide) * (1 - MathF.Exp(-dt * (k.Boost ? 7 : 3))); camera->FoV = MathF.Min(raceCamFov * (RacePodiumOn(live) ? .92f : .98f + raceCamFast * .14f + raceCamWide * .26f), 1.75f);
        // (this near, the game leaves out what's within a hand's breadth of the camera)
        var render = camera->CameraBase.SceneCamera.RenderCamera; if(render != null) { if(raceNearWas < 0) raceNearWas = render->NearPlane; render->NearPlane = MathF.Min(raceNearWas, RaceNearest * p.Size); RaceMeasures(); raceThrough = RaceView(render) is { } v ? v * (Matrix4x4)render->ProjectionMatrix : null; } raceEyeOn = true;
    }
    /// <summary>Behind that kart, the way it's facing: turned round, it's turned round as well. A slide's looked into a bit, a spin isn't gone along with.</summary>
    private (Vector3 Eye, Vector3 At) RaceBehind(RaceLive live, RaceWorld.Kart k, int kart, float dt, bool first) {
        var t = live.World.Track; var faces = k.Yaw + k.Slip * .30f; raceEyeWay = first ? faces : RaceWorld.Wrapped(raceEyeWay + RaceWorld.Wrapped(faces - raceEyeWay) * (1 - MathF.Exp(-dt * (k.Slide != 0 ? 7.5f : 10f)))); var way = new Vector3(MathF.Cos(raceEyeWay + raceTurnedBy), MathF.Sin(raceEyeWay + raceTurnedBy), 0);
        var floor = t.High(k.S) + RaceLift; raceEyeFloor = first ? floor : raceEyeFloor + (floor + k.Hop * .45f - raceEyeFloor) * (1 - MathF.Exp(-dt * 9)); var wants = (.56f + .05f * raceCamFast + .10f * raceCamWide) * (1 + (k.Size - 1) * .7f); raceEyeBack = first ? wants : raceEyeBack + (wants - raceEyeBack) * (1 - MathF.Exp(-dt * 6));
        var on = new Vector3(k.At.X, k.At.Y, raceEyeFloor); var eye = on - way * raceEyeBack; var under = t.High(k.S - raceEyeBack * MathF.Cos(raceEyeWay + raceTurnedBy - k.Yaw + k.Turn)) + RaceLift; var up = (.215f + .02f * raceCamFast) * (1 + (k.Size - 1) * .6f); eye.Z = MathF.Max(on.Z, under) + up; return (eye, on + way * .22f + new Vector3(0, 0, .075f * k.Size));
    }
    internal unsafe void RaceCameraBack() {
        raceEyeOn = false; raceThrough = null; (raceTurned, raceTurnedBy, raceDirSet) = (0, 0, float.NaN); if(!raceCamOn) return; raceCamOn = false; var camera = (FFXIVClientStructs.FFXIV.Client.Game.Camera*)raceCamera; if(camera == null) return; (camera->DirVMin, camera->DirVMax, camera->MinDistance, camera->MaxDistance, camera->FoV) = (raceCamLow, raceCamHigh, raceCamMin, raceCamMax, raceCamFov);
        camera->Distance = camera->InterpDistance = Math.Clamp(raceCamFar, raceCamMin, MathF.Max(raceCamMin, raceCamMax)); (camera->DirH, camera->DirV) = (raceCamYaw, Math.Clamp(raceCamPitch, raceCamLow, MathF.Max(raceCamLow, raceCamHigh))); var render = camera->CameraBase.SceneCamera.RenderCamera; if(render != null && raceNearWas > 0) render->NearPlane = raceNearWas; raceNearWas = -1;
    }
    /// <summary>(The game asks what its camera turns round) You, down there.</summary>
    internal unsafe bool RaceCameraPoint(nint camera, Vector3* position) { if(!raceCamOn || camera != raceCamera || position == null || raceCamAt == default || !float.IsFinite(raceCamAt.LengthSquared())) return false; *position = raceCamAt; return true; }

    /// <summary>(Right before the game works out what's seen from where, for the very next picture - PhoneFlipCamera.cs) from exactly there, that way.</summary>
    internal unsafe void RaceEyeSets(nint sceneCamera) {
        if(!raceEyeOn || raceCamera == 0 || Client.IsGPosing || sceneCamera != (nint)(&((FFXIVClientStructs.FFXIV.Client.Game.Camera*)raceCamera)->CameraBase.SceneCamera)) return; var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance(); if(manager == null || (nint)manager->GetActiveCamera() != raceCamera) return;
        var scene = (FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera*)sceneCamera; ((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)scene)->Position = raceEye; scene->LookAtVector = raceEyeLook;
    }
    /// <summary>The way from the world to in front of our eye, made the way the game's is. Null: it's not made the way we know.</summary>
    private unsafe Matrix4x4? RaceView(RenderCamera* render) => RaceViewOf(render->ViewMatrix, render->Origin, raceEye, raceEyeLook);
    internal static Matrix4x4? RaceViewOf(Matrix4x4 had, Vector3 origin, Vector3 eye, Vector3 at) {
        // (its three ways are the columns, and it says itself where its eye is: only if that fits)
        Vector3 x = new(had.M11, had.M21, had.M31), y = new(had.M12, had.M22, had.M32), z = new(had.M13, had.M23, had.M33); if(MathF.Abs(x.Length() - 1) > .01f || MathF.Abs(y.Length() - 1) > .01f || MathF.Abs(z.Length() - 1) > .01f || MathF.Abs(had.M14) + MathF.Abs(had.M24) + MathF.Abs(had.M34) > .001f || MathF.Abs(had.M44 - 1) > .001f) return null;
        var was = -(x * had.M41 + y * had.M42 + z * had.M43); if(!(Vector3.Distance(was, origin) < .02f + origin.Length() * 1e-5f)) return null; var look = at - eye; if(!float.IsFinite(look.LengthSquared() + eye.LengthSquared()) || look.LengthSquared() < 1e-12f) return null; look = Vector3.Normalize(look);
        // (mirrored or not, ahead or behind: as it was)
        var ahead = Vector3.Dot(Vector3.Cross(y, z), x) > 0 ? 1f : -1f; var side = Vector3.Cross(Vector3.UnitY, look); if(side.LengthSquared() < 1e-6f) return null; side = Vector3.Normalize(side); var up = Vector3.Cross(look, side); var back = raceBackward ? -look : look; var across = Vector3.Cross(up, back) * ahead; double T(Vector3 a) => -((double)a.X * eye.X + (double)a.Y * eye.Y + (double)a.Z * eye.Z);
        return new Matrix4x4(across.X, up.X, back.X, 0, across.Y, up.Y, back.Y, 0, across.Z, up.Z, back.Z, 0, (float)T(across), (float)T(up), (float)T(back), 1);
    }
    internal static bool raceBackward = true;                     // (the game's camera looks down its own z backwards: as the scene's does, measured once a race)
    private unsafe void RaceMeasures() { var scene = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance(); if(scene == null || scene->CurrentCamera == null || scene->CurrentCamera->RenderCamera == null) return; var v = scene->CurrentCamera->RenderCamera->ViewMatrix; var look = (Vector3)scene->CurrentCamera->LookAtVector - (Vector3)((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)scene->CurrentCamera)->Position; if(look.LengthSquared() > 1e-8f) raceBackward = Vector3.Dot(new(v.M13, v.M23, v.M33), look) < 0; }
    /// <summary>Where on the screen something of a race is, seen through our own.</summary>
    private bool RaceToScreen(Vector3 at, out Vector2 on) {
        if(raceThrough is not { } m) return GameGui.WorldToScreen(at, out on); on = default; var v = Vector4.Transform(new Vector4(at, 1), m); if(!(v.W > 1e-4f)) return false; on = viewAt + new Vector2((v.X / v.W * .5f + .5f) * viewSize.X, (.5f - v.Y / v.W * .5f) * viewSize.Y); return on.X > viewAt.X - 200 && on.Y > viewAt.Y - 200 && on.X < viewAt.X + viewSize.X + 200 && on.Y < viewAt.Y + viewSize.Y + 200;
    }
}
