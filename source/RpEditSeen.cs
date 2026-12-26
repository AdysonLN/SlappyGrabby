using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>How a pair has moved and turned a prop's hand. They say so a few times a second: gone between smoothly, frame by
/// frame - followed twice over, so that it neither jumps nor sets off with a jerk.</summary>
internal sealed class RpEditSeen(SignEditData at) {
    private SignEditData goal = at, half = at;
    internal SignEditData Shown { get; private set; } = at;
    internal void AimAt(SignEditData edit) => goal = edit;

    internal void Step(float dt) {
        if(Shown == goal && half == goal) return;
        var k = 1 - MathF.Exp(-Math.Clamp(dt, 0, .1f) * 16);
        half = Toward(half, goal, k);
        Shown = Toward(Shown, half, k);
        if(Near(half, goal) && Near(Shown, goal)) half = Shown = goal;
    }
    private static SignEditData Toward(SignEditData a, SignEditData b, float k) => new(Vector3.Lerp(a.Move, b.Move, k), Quaternion.Normalize(Quaternion.Slerp(a.Turn, b.Turn, k)),
        Vector3.Lerp(a.Elbow, b.Elbow, k), SwingBetween(a.Swing, b.Swing, k));
    private static bool Near(SignEditData a, SignEditData b) => Vector3.DistanceSquared(a.Move, b.Move) + Vector3.DistanceSquared(a.Elbow, b.Elbow) < 1e-8f &&
        MathF.Abs(Quaternion.Dot(a.Turn, b.Turn)) > 1 - 1e-7f && MathF.Abs(SwingWrap(a.Swing - b.Swing)) < 1e-4f;
}
