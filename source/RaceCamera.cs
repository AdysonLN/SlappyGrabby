using System;
using System.Numerics;
using Dalamud.Game.ClientState.Keys;
using RenderCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Camera;
using SlappyProps;

namespace GrabbySlappy;

// At the wheel: what you press, and the camera behind you. Your own keys for walking (or the stick) drive it, whatever they're set to: they're read where the game reads them, and it gets nothing of them.
/// <summary>The camera behind your kart, and what's seen of the track from there.</summary>
internal sealed class RaceCamera(GameParts parts, GameHub games) : Game(parts, games) {
    internal const float RaceNearest = .015f / RaceTrack.Big;
    internal bool RaceSits => Games.Races.raceMine.Length > 0 && Games.Races.raceLives.TryGetValue(Games.Races.raceMine, out var live) && live.World.Mine >= 0;

    // ---- the camera, behind the kart and looking the way it does. The game's own is held about there (what it leaves out, where you hear from goes by that); what's drawn is seen through one of our own, put exactly
    // where it belongs right before every picture: the game's follows a frame late and keeps clear of floors and walls, which down there was a jerk now and then

    private float raceCamFov, raceCamWay, raceNearWas = -1, raceEyeWay, raceEyeFloor, raceEyeBack; internal float raceCamWide { get; private set; } internal float raceCamFast { get; private set; } private float raceShake; internal void RaceShakes(float much) => raceShake = MathF.Max(raceShake, much); private readonly BorrowedCamera raceCam = new(); private Vector3 raceCamAt; private int raceCamFor;
    internal Vector3 raceEye { get; private set; } private Vector3 raceEyeLook; private static volatile bool raceEyeOn; internal static bool RaceEyeOn => raceEyeOn; private static Matrix4x4? raceThrough;   // (in the world; what's seen through it, and with its lens)

    private const double RaceTurnsBack = 3; private float raceTurned, raceTurnedBy, raceDirSet = float.NaN; private double raceTurnedAt = -99;   // (seconds; how far round it's been turned, as the world has it and as the track does)
    private static bool RaceMouseHeld => ((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 0x8000) != 0;
    /// <summary>Whether round to the left is round to the left on that track as well: 1, or -1.</summary>
    private float RaceTurnsAs(Prop p) { var o = Races.RaceAt(p, Vector3.Zero); Vector3 a = Races.RaceAt(p, Vector3.UnitX) - o, b = Races.RaceAt(p, new Vector3(.98f, .2f, 0)) - o; return WrapPi(MathF.Atan2(b.X, b.Z) - MathF.Atan2(a.X, a.Z)) < 0 ? -1 : 1; }
    /// <summary>(Every frame.)</summary>
    internal unsafe void RaceCameraHeld() {
        if(Games.Races.RaceYours(out var item, out var kart) is not { } live || kart < 0 || phone.IsOut || SelfActor() is not { } me || !Games.Races.Podium.RacePodiumOn(live) && !(Games.Races.Riders.raceActs.TryGetValue(me.Address, out var act) && act.In >= .35f)) { RaceCameraBack(); return; } var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance(); var camera = manager != null ? manager->GetActiveCamera() : null; if(camera == null) return; its.Camera.On(); its.Eye.On(true);
        var p = item.P; var dt = Math.Clamp(lastDt, 0, .1f); if(*(int*)&camera->ZoomMode == 0) *(int*)&camera->ZoomMode = 1;   // (never through your own eyes: you wouldn't be drawn)
        var first = !raceCam.Is((nint)camera); if(first) { RaceCameraBack(); raceCam.Take(camera); (raceCamFov, raceCamAt, raceCamWide, raceCamFor) = (camera->FoV, default, 0, 0); }
        // (turned round with the mouse: seen from there, and back behind the kart once it's been left alone for a while)
        if(first || float.IsNaN(raceDirSet)) (raceTurned, raceTurnedAt) = (0, -99); else { var by_ = WrapPi(camera->DirH - raceDirSet) * cameraTurnSign; if(MathF.Abs(by_) is > .0004f and < 1.5f && RaceMouseHeld) { raceTurned = WrapPi(raceTurned + by_); raceCamWay = WrapPi(raceCamWay + by_); raceTurnedAt = RpClock; } else if(RpClock - raceTurnedAt > RaceTurnsBack) raceTurned *= MathF.Exp(-dt * 2.8f); }
        raceTurnedBy = raceTurned * RaceTurnsAs(p);
        // where it is and where it looks, on the track
        Vector3 eye, at; if(Games.Races.Podium.RacePodiumEye(live) is { } stand) (eye, at) = stand; else (eye, at) = RaceBehind(live, live.World.Karts[kart], kart, dt, first);
        raceShake = MathF.Max(0, raceShake - dt * 2.8f); var shakes = raceShake * raceShake * .020f; var beat = (float)(RpClock % 100); var shook = new Vector3(MathF.Sin(beat * 61) * shakes, MathF.Sin(beat * 73 + 1) * shakes, MathF.Sin(beat * 87 + 2) * shakes); (raceEye, raceEyeLook) = (Races.RaceAt(p, eye + shook), Races.RaceAt(p, at + shook)); var look = raceEyeLook - raceEye; var far = look.Length(); if(!(far > 1e-5f) || !float.IsFinite(far)) { raceEyeOn = false; return; }
        // the game's: turned the same way from the same spot
        raceCamAt = raceEyeLook; var wants = MathF.Atan2(look.X, look.Z); if(first) raceCamWay = GameCamera.LookYaw() ?? wants; var by = WrapPi(wants - raceCamWay) * (1 - MathF.Exp(-dt * 12)); raceCamWay = WrapPi(raceCamWay + by); var off = GameCamera.LookYaw() is { } looks ? WrapPi(raceCamWay - looks) : 0; camera->DirH = WrapPi(camera->DirH + cameraTurnSign * (by + off * (raceCamFor < 40 ? .18f : .10f))); raceCamFor++; raceDirSet = camera->DirH;
        camera->DirVMin = camera->DirVMax = camera->DirV = MathF.Asin(Math.Clamp(look.Y / far, -.98f, .98f)); camera->MinDistance = camera->MaxDistance = camera->Distance = camera->InterpDistance = far;
        // (faster: further round you; right on it as something pushes)
        var k = live.World.Karts[kart]; raceCamFast += (Math.Clamp(MathF.Abs(k.Pace) / RaceCar.Tops[live.World.Told.Speed], 0, 1.5f) - raceCamFast) * (1 - MathF.Exp(-dt * 4)); raceCamWide += ((k.Burns ? 1 : k.Boost ? .7f : 0) - raceCamWide) * (1 - MathF.Exp(-dt * (k.Boost ? 7 : 3))); camera->FoV = MathF.Min(raceCamFov * (Games.Races.Podium.RacePodiumOn(live) ? .92f : .98f + raceCamFast * .14f + raceCamWide * .26f), 1.75f);
        // (this near, the game leaves out what's within a hand's breadth of the camera)
        var render = camera->CameraBase.SceneCamera.RenderCamera; if(render != null) { if(raceNearWas < 0) raceNearWas = render->NearPlane; render->NearPlane = MathF.Min(raceNearWas, RaceNearest * p.Size); RaceMeasures(); raceThrough = RaceView(render) is { } v ? v * (Matrix4x4)render->ProjectionMatrix : null; } raceEyeOn = true;
    }
    /// <summary>Behind that kart, the way it's facing: turned round, it's turned round as well. A slide's looked into a bit, a spin isn't gone along with.</summary>
    private (Vector3 Eye, Vector3 At) RaceBehind(Races.RaceLive live, RaceWorld.Kart k, int kart, float dt, bool first) {
        var t = live.World.Track; var faces = k.Yaw + k.Slip * .30f; raceEyeWay = first ? faces : RaceWorld.Wrapped(raceEyeWay + RaceWorld.Wrapped(faces - raceEyeWay) * (1 - MathF.Exp(-dt * (k.Slide != 0 ? 7.5f : 10f)))); var way = new Vector3(MathF.Cos(raceEyeWay + raceTurnedBy), MathF.Sin(raceEyeWay + raceTurnedBy), 0);
        var floor = t.High(k.S) + Races.RaceLift; raceEyeFloor = first ? floor : raceEyeFloor + (floor + k.Hop * .45f - raceEyeFloor) * (1 - MathF.Exp(-dt * 9)); var wants = (.56f + .05f * raceCamFast + .10f * raceCamWide) * (1 + (k.Size - 1) * .7f); raceEyeBack = first ? wants : raceEyeBack + (wants - raceEyeBack) * (1 - MathF.Exp(-dt * 6));
        var on = new Vector3(k.At.X, k.At.Y, raceEyeFloor); var eye = on - way * raceEyeBack; var under = t.High(k.S - raceEyeBack * MathF.Cos(raceEyeWay + raceTurnedBy - k.Yaw + k.Turn)) + Races.RaceLift; var up = (.215f + .02f * raceCamFast) * (1 + (k.Size - 1) * .6f); eye.Z = MathF.Max(on.Z, under) + up; return (eye, on + way * .22f + new Vector3(0, 0, .075f * k.Size));
    }
    internal unsafe void RaceCameraBack() {
        raceEyeOn = false; raceThrough = null; (raceTurned, raceTurnedBy, raceDirSet) = (0, 0, float.NaN); var near = raceNearWas; raceNearWas = -1; var camera = raceCam.Back(); if(camera == null) return; camera->FoV = raceCamFov;
        var render = camera->CameraBase.SceneCamera.RenderCamera; if(render != null && near > 0) render->NearPlane = near;
    }
    /// <summary>(The game asks what its camera turns round) You, down there.</summary>
    internal unsafe bool RaceCameraPoint(nint camera, Vector3* position) { if(!raceCam.Is(camera) || position == null || raceCamAt == default || !float.IsFinite(raceCamAt.LengthSquared())) return false; *position = raceCamAt; return true; }

    /// <summary>(Right before the game works out what's seen from where, for the very next picture - PhoneFlipCamera.cs) from exactly there, that way.</summary>
    internal unsafe void RaceEyeSets(nint sceneCamera) {
        if(!raceEyeOn || Client.IsGPosing) return; var front = GameCamera.Active(); if(!raceCam.Is((nint)front) || sceneCamera != (nint)(&front->CameraBase.SceneCamera)) return;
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
    private static bool raceBackward = true;                     // (the game's camera looks down its own z backwards: as the scene's does, measured once a race)
    private unsafe void RaceMeasures() { var scene = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager.Instance(); if(scene == null || scene->CurrentCamera == null || scene->CurrentCamera->RenderCamera == null) return; var v = scene->CurrentCamera->RenderCamera->ViewMatrix; var look = (Vector3)scene->CurrentCamera->LookAtVector - (Vector3)((FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object*)scene->CurrentCamera)->Position; if(look.LengthSquared() > 1e-8f) raceBackward = Vector3.Dot(new(v.M13, v.M23, v.M33), look) < 0; }
    /// <summary>Where on the screen something of a race is, seen through our own.</summary>
    internal bool RaceToScreen(Vector3 at, out Vector2 on) {
        if(raceThrough is not { } m) return GameGui.WorldToScreen(at, out on); on = default; var v = Vector4.Transform(new Vector4(at, 1), m); if(!(v.W > 1e-4f)) return false; on = viewAt + new Vector2((v.X / v.W * .5f + .5f) * viewSize.X, (.5f - v.Y / v.W * .5f) * viewSize.Y); return on.X > viewAt.X - 200 && on.Y > viewAt.Y - 200 && on.X < viewAt.X + viewSize.X + 200 && on.Y < viewAt.Y + viewSize.Y + 200;
    }
}
