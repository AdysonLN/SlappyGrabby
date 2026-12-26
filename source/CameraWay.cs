using System;
using System.Numerics;

namespace GrabbySlappy;

public sealed partial class Plugin {
    // ---- which way the camera looks (legacy movement goes by it). Worked out from where the camera sits against you
    // when it's well back - zoomed right in / first person that's next to nothing (the walking went all over): then from
    // the camera's own turn, which way round that goes learned while it was back
    private int cameraYawMode;            // 0: not learned yet; 1..4: how the camera's turn maps to a facing
    private int cameraYawVotes, cameraYawVote;

    internal static float YawFromCamera(int mode, float dirH) => mode switch {
        1 => WrapPi(dirH + MathF.PI), 2 => WrapPi(MathF.PI - dirH), 3 => WrapPi(dirH), _ => WrapPi(-dirH),
    };

    private unsafe float? CameraYaw(Vector3 me) {
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var gameCamera = manager != null ? manager->GetActiveCamera() : null;
        float? fromPlace = null;
        if(CameraPosition(out var camera)) {
            var look = me - camera;
            if(look.X * look.X + look.Z * look.Z > 1f) fromPlace = MathF.Atan2(look.X, look.Z);   // (back a metre or more)
        }
        if(gameCamera == null) return fromPlace;
        var dirH = gameCamera->DirH;
        if(fromPlace is { } seen) {
            // (learning which way round the camera's turn goes, while it can be checked)
            var match = 0;
            for(var mode = 1; mode <= 4; mode++) if(MathF.Abs(WrapPi(YawFromCamera(mode, dirH) - seen)) < 0.12f) { match = mode; break; }
            if(match != 0) {
                if(match == cameraYawVote) cameraYawVotes++; else { cameraYawVote = match; cameraYawVotes = 1; }
                if(cameraYawVotes >= 10 && cameraYawMode != match) { cameraYawMode = match; Log.Information($"[walk] camera facing learned (way {match})"); }
            }
            return seen;
        }
        return YawFromCamera(cameraYawMode != 0 ? cameraYawMode : 1, dirH);
    }
}
