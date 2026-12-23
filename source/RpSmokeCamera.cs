using System;
using System.Numerics;
using GameControl = FFXIVClientStructs.FFXIV.Client.Game.Control.Control;
using SceneCameraManager = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CameraManager;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GrabbySlappy;

// The camera a moment of smoke belongs to. The card draws it while the game's already on to the next moment: with the camera as
// it's then, whoever walks or runs left the glow on their cigarette a frame behind - ten centimetres, running.
public sealed partial class Plugin {
    private float smokeViewOff;                            // (how far the camera had gone on when it was last drawn: metres)
    private long smokeViewSaid;

    /// <summary>The camera's matrix as this moment's picture has it. Null: it can't be told - whatever's current when it's drawn.</summary>
    private static unsafe Matrix4x4? SmokeView() {
        var control = GameControl.Instance();
        var manager = SceneCameraManager.Instance();
        if(control == null || manager == null || manager->CurrentCamera == null) return null;
        var camera = manager->CurrentCamera;
        return ViewFrom(control->ViewProjectionMatrix, (Vector3)((SceneObject*)camera)->Position, (Vector3)camera->LookAtVector);
    }

    /// <summary>A camera's matrix with its eye there, looking at that: its lens and all the rest as it was.</summary>
    private static Matrix4x4? ViewFrom(Matrix4x4 m, Vector3 eye, Vector3 at) {
        Vector3 x = new(m.M11, m.M21, m.M31), y = new(m.M12, m.M22, m.M32), z = new(m.M13, m.M23, m.M33), w = new(m.M14, m.M24, m.M34);
        float wide = x.Length(), high = y.Length(), deep = w.Length();
        if(!(wide > 1e-3f) || !(high > 1e-3f) || MathF.Abs(deep - 1) > .01f) return null;
        var ahead = w / deep;
        if(ViewEye(m) is not { } was) return null;
        var look = at - eye;
        if(!float.IsFinite(eye.LengthSquared() + look.LengthSquared()) || look.LengthSquared() < 1e-6f || Vector3.Distance(eye, was) > 3) return null;
        look = Vector3.Normalize(look);
        if(Vector3.Dot(look, ahead) < .9f) return null;
        // (turned from the one way to the other: whichever way up it is, and mirrored or not, it stays)
        var by = FromTo(ahead, look);
        Vector3 x2 = Vector3.Transform(x, by), y2 = Vector3.Transform(y, by);
        // (level: a turn from one look to the next can leave a little roll)
        var flat = Vector3.Cross(Vector3.UnitY, look);
        if(flat.LengthSquared() > .01f && MathF.Abs(x.Y) < 1e-3f * wide) {
            flat = Vector3.Normalize(flat) * MathF.Sign(Vector3.Dot(flat, x2));
            (x2, y2) = (flat * wide, Vector3.Normalize(Vector3.Cross(look, flat)) * high);
            if(Vector3.Dot(y2, Vector3.Transform(y, by)) < 0) y2 = -y2;
        }
        float a = Vector3.Dot(z, ahead), b = m.M43 + Vector3.Dot(z, was);
        return new Matrix4x4(x2.X, y2.X, a * look.X, look.X, x2.Y, y2.Y, a * look.Y, look.Y, x2.Z, y2.Z, a * look.Z, look.Z,
            -Vector3.Dot(x2, eye), -Vector3.Dot(y2, eye), -a * Vector3.Dot(look, eye) + b, -Vector3.Dot(look, eye));
    }

    /// <summary>Where a camera's matrix has its eye.</summary>
    private static Vector3? ViewEye(Matrix4x4 m) {
        // (the spot that's nowhere across, nowhere up and no way ahead)
        var turn = new Matrix4x4(m.M11, m.M12, m.M14, 0, m.M21, m.M22, m.M24, 0, m.M31, m.M32, m.M34, 0, 0, 0, 0, 1);
        if(!Matrix4x4.Invert(turn, out var back)) return null;
        var eye = Vector3.TransformNormal(-new Vector3(m.M41, m.M42, m.M44), back);
        return float.IsFinite(eye.LengthSquared()) ? eye : null;
    }

    /// <summary>(As it's drawn) how far the camera's got since: with the logging on, now and then.</summary>
    private void SmokeViewSeen(Matrix4x4? then, Matrix4x4 now) {
        if(!LoggingOn || then is not { } was || ViewEye(was) is not { } a || ViewEye(now) is not { } b) return;
        smokeViewOff = MathF.Max(smokeViewOff * .98f, Vector3.Distance(a, b));
        if(Environment.TickCount64 - smokeViewSaid < 5000) return;
        smokeViewSaid = Environment.TickCount64;
        Log.Warning($"[props] the camera was up to {smokeViewOff * 100:0.0} cm further on when the smoke was drawn");
    }
}
