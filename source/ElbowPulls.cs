using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>An arm as posed (model space), and its elbow's way off the line from the shoulder to the wrist (the chest's frame).
/// How far the elbow's swung by hand (radians, outward) and how far in and out it could be - an arm that's held to that.</summary>
internal readonly record struct ArmJoints(Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Way, int Frame, float Swing, Vector2? Room);

/// <summary>An elbow (or a spot on the forearm) dragged with the mouse: how far round that has it. Held by tests/ElbowDrag.</summary>
internal static class ElbowPulls {
    /// <summary>An elbow's angle as it's dragged: <paramref name="by"/> on from where it's got to, no further than the arm goes - else it ran on
    /// past the limit, and had to be dragged all the way back before the elbow moved again.</summary>
    internal static float ElbowDragged(in ArmJoints arm, float by) =>
        arm.Room is { } room ? Math.Clamp(SwingWrap(arm.Swing + by), room.X, room.Y) : SwingWrap(arm.Swing + by);

    /// <summary>How far round the elbow (or a spot on the forearm) has to go to be nearest a spot on the screen: looked for near
    /// where it is, so it never jumps to the far side. (Radians, round the line from the shoulder to the wrist.)</summary>
    internal static float ElbowToward(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector2 goal, Func<Vector3, Vector2?> toScreen) {
        var dir = SafeNormal(wrist - shoulder, Vector3.UnitZ);
        var middle = shoulder + dir * Vector3.Dot(elbow - shoulder, dir);
        var off = elbow - middle;
        if(off.LengthSquared() < 1e-6f) return 0;
        var across = Vector3.Cross(dir, off);
        float Miss(float a) => toScreen(middle + off * MathF.Cos(a) + across * MathF.Sin(a)) is { } at ? Vector2.DistanceSquared(at, goal) : float.MaxValue;
        const float step = 6 * MathF.PI / 180;
        float best = 0, least = Miss(0);
        for(var way = -1; way <= 1; way += 2) {
            // (downhill from here, one way and the other)
            var from = Miss(0);
            for(var k = 1; k <= 7; k++) {
                var miss = Miss(way * k * step);
                if(miss >= from) break;
                from = miss;
                if(miss < least) { least = miss; best = way * k * step; }
            }
        }
        for(var fine = step / 2; fine > .002f; fine /= 2)
            for(var way = -1; way <= 1; way += 2) {
                var miss = Miss(best + way * fine);
                if(miss >= least) continue;
                least = miss;
                best += way * fine;
                break;
            }
        return best;
    }
}
