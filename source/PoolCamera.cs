using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SlappyProps;
using static GrabbySlappy.CardTables;

namespace GrabbySlappy;

/// <summary>The camera while it's your shot: down along the cue, or from above.</summary>
internal sealed class PoolCamera(GameParts parts, GameHub games) : Game(parts, games) {
    private float poolTilt = PoolAim.PoolCueTilt;

    internal PoolAim.PoolEye poolEye { get; private set; } private bool poolEyeOn;             // (on: the camera's held)

    // ---- what's under the mouse

    /// <summary>Which place on the cloth that is: on the plan, or through the camera.</summary>
    internal bool PoolUnder(in PoolBodies.PoolFrame table, float size, Vector2 mouse, out Vector2 on) {
        on = default;
        if(poolEye == PoolAim.PoolEye.Plan && Games.Pool.Aim.poolPlan is { } plan) { on = (mouse - plan.Middle) / plan.Scale; on.Y = -on.Y; return MathF.Abs(on.X) < PoolTable.Length / 2 + .16 && MathF.Abs(on.Y) < PoolTable.Width / 2 + .16; }
        if(!CameraPosition(out var camera) || !GameGui.ScreenToWorld(mouse, out var seen, 30f)) return false;
        Vector3 a = table.Own(camera), b = table.OwnWay(seen - camera); if(MathF.Abs(b.Z) < 1e-4f) return false;
        var t = ((float)PoolTable.Ball * size - a.Z) / b.Z; if(t <= 0) return false; on = new Vector2(a.X + b.X * t, a.Y + b.Y * t) / size; return on.Length() < 3;
    }
    /// <summary>Which way's back on the screen: away from where the ball's going. Along the cue: down.</summary>
    internal Vector2 PoolBackOnScreen(in PoolBodies.PoolFrame table, float size, PoolBodies.PoolAct act) {
        if(poolEye == PoolAim.PoolEye.Plan) return new Vector2(-act.Way.X, act.Way.Y) * poolFlip;
        if(poolEye == PoolAim.PoolEye.Above && GameGui.WorldToScreen(table.World(act.Ball * size, .03f), out var a) && GameGui.WorldToScreen(table.World((act.Ball - act.Way * .3f) * size, .03f), out var b) && Vector2.Distance(a, b) > 4) return Vector2.Normalize(b - a);
        return Vector2.UnitY;
    }
    internal float poolFlip { get; private set; } = 1;                                  // (what's near you on it is low)

    // ---- the camera, held

    internal BorrowedCamera poolCam { get; } = new(); private Vector3 poolCamAt; internal int poolCamTurns { get; private set; }   // (how many frames yet it may take to be turned the way it's to look)

    /// <summary>How you like to see it: from above, unless you've picked another one.</summary>
    internal PoolAim.PoolEye PoolEyePicked => config.RpPoolEye switch { 1 => PoolAim.PoolEye.Cue, 3 => PoolAim.PoolEye.Plan, _ => PoolAim.PoolEye.Above };
    /// <summary>Which side of it you're on: that's low on the screen. (Not asked again while the camera's held: it'd turn round between two shots.)</summary>
    internal void PoolSide(in PoolBodies.PoolFrame table) { if(!poolCam.Held && CameraPosition(out var sees)) poolFlip = table.Own(sees).Y > .2f ? -1 : 1; }
    /// <summary>Just come to it: the way you like it. Along the cue only once it's your shot.</summary>
    internal void PoolFirstLook(in PoolBodies.PoolFrame table) { PoolSide(table); PoolLook(PoolEyePicked == PoolAim.PoolEye.Plan ? PoolAim.PoolEye.Plan : PoolAim.PoolEye.Above); }
    /// <summary>(Along the cue) further up, or down.</summary>
    internal void PoolTilts(float by) => poolTilt = Math.Clamp(poolTilt + by, PoolAim.PoolCueFlat, PoolAim.PoolCueSteep);
    /// <summary>Along the cue, from above, or your own camera and the plan.</summary>
    internal void PoolLook(PoolAim.PoolEye eye) { poolEye = eye; poolEyeOn = Games.Pool.poolMine.Length > 0; poolCamTurns = 45; if(eye == PoolAim.PoolEye.Plan || !poolEyeOn) PoolCameraBack(); }

    /// <summary>(Every frame) what it turns round, how far out it is. As the phone's camera's held: PhoneCamera.cs.</summary>
    internal unsafe void PoolCameraHeld() {
        if(Games.Pool.poolMine.Length == 0 || poolEye == PoolAim.PoolEye.Plan || phone.IsOut || Games.Pool.PoolItem(Games.Pool.poolMine) is not { } item || SelfActor() is not { } me || !Games.Pool.Bodies.poolActs.TryGetValue(me.Address, out var act)) { PoolCameraBack(); return; }
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance(); var camera = manager != null ? manager->GetActiveCamera() : null; if(camera == null) return;
        its.Camera.On();
        if(poolCam.Take(camera)) poolCamAt = default;
        var table = PoolBodies.PoolFrameOf(item.P); var size = item.P.Size; float far;
        var way = poolEye == PoolAim.PoolEye.Cue ? table.Way(act.Way) : table.Way(new Vector2(0, poolFlip)); Vector3 to;
        if(poolEye == PoolAim.PoolEye.Cue) { far = PoolAim.PoolCueFar * MathF.Max(size, .5f); to = table.World(act.BallShown * size, PoolAim.PoolCueUp * MathF.Max(size, .5f)); camera->DirVMin = camera->DirVMax = camera->DirV = -poolTilt; }
        else { far = PoolAim.PoolCamHigh * size; to = table.World(Vector2.Zero, 0) + way * (PoolAim.PoolCamOn * size); camera->DirVMin = camera->DirVMax = camera->DirV = -1.50f; }
        poolCamAt = poolCamAt == default ? to : Vector3.Lerp(poolCamAt, to, 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 7));
        // (turned to look down the cue, or straight across the table: what's asked for shows a frame or two later, so not every frame)
        if(poolCamTurns > 0 && --poolCamTurns % 3 == 0 && GameCamera.LookYaw() is { } looks) { var by = WrapPi(MathF.Atan2(way.X, way.Z) - looks); if(MathF.Abs(by) < .004f) poolCamTurns = 0; else camera->DirH = WrapPi(camera->DirH + cameraTurnSign * by); }
        camera->MinDistance = camera->MaxDistance = camera->Distance = camera->InterpDistance = far; camera->DirV = Math.Clamp(camera->DirV, camera->DirVMin, camera->DirVMax);
    }
    internal unsafe void PoolCameraBack() => poolCam.Back();
    /// <summary>The camera's at your table: there's nothing else on the screen.</summary>
    internal bool PoolCamHeld => poolCam.Held;
    /// <summary>(The game asks what its camera turns round) The table, while it's held there.</summary>
    internal unsafe bool PoolCameraPoint(nint camera, Vector3* position) { if(!poolCam.Is(camera) || position == null || !float.IsFinite(poolCamAt.LengthSquared())) return false; *position = poolCamAt; return true; }
}
