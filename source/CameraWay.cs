using System;
using System.Numerics;

namespace GrabbySlappy;

// Which way the camera looks (legacy movement goes by it), when the game's drawing camera can't be asked. Worked out from
// where the camera sits against you when it's well back - zoomed right in / first person that's next to nothing (the walking
// went all over): then from the camera's own turn, which way round that goes learned while it was back
internal sealed class CameraWay {
    private int way;            // 0: not learned yet; 1..4: how the camera's turn maps to a facing
    private int votes, vote;

    /// <summary>The facing that goes with the camera's own turn, by one of the four ways round it could go.</summary>
    internal static float Facing(int way, float dirH) => way switch {
        1 => WrapPi(dirH + MathF.PI), 2 => WrapPi(MathF.PI - dirH), 3 => WrapPi(dirH), _ => WrapPi(-dirH),
    };

    /// <summary>Which way it looks, from where you are. Null: it can't be told.</summary>
    internal unsafe float? Yaw(Vector3 me) {
        var gameCamera = GameCamera.Active();
        float? fromPlace = null;
        if(CameraPosition(out var camera)) {
            var look = me - camera;
            if(look.X * look.X + look.Z * look.Z > 1f) fromPlace = MathF.Atan2(look.X, look.Z);   // (back a metre or more)
        }
        return gameCamera == null ? fromPlace : Yaw(fromPlace, gameCamera->DirH);
    }

    /// <param name="fromPlace">As seen from where the camera is. Null: too near to tell.</param>
    /// <param name="dirH">The camera's own turn.</param>
    internal float Yaw(float? fromPlace, float dirH) {
        if(fromPlace is not { } seen) return Facing(way != 0 ? way : 1, dirH);
        // (learning which way round the camera's turn goes, while it can be checked)
        var match = 0;
        for(var one = 1; one <= 4; one++) if(MathF.Abs(WrapPi(Facing(one, dirH) - seen)) < 0.12f) { match = one; break; }
        if(match != 0) {
            if(match == vote) votes++; else { vote = match; votes = 1; }
            if(votes >= 10 && way != match) { way = match; Log.Information($"[walk] camera facing learned (way {match})"); }
        }
        return seen;
    }
}
