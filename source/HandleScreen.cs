using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>Where a handle in the world is on the screen, and how the mouse moves it: by the game's camera, or through the lens of the phone you hold up.</summary>
/// <param name="phoneLens">That lens. Null: the picture isn't the phone's.</param>
internal sealed class HandleScreen(Func<HandleLens?> phoneLens) {
    /// <summary>The screen's two ways at a point in the world: how many pixels a metre along each world axis moves it.</summary>
    internal bool ScreenWays(Vector3 world, out Vector3 right, out Vector3 down) {
        if(PhoneHandleProjection(world, out _, out right, out down)) return true;
        right = down = default;
        if(!GameGui.WorldToScreen(world, out var at)) return false;
        const float step = 0.05f;
        var ok = GameGui.WorldToScreen(world + Vector3.UnitX * step, out var x) & GameGui.WorldToScreen(world + Vector3.UnitY * step, out var y)
                 & GameGui.WorldToScreen(world + Vector3.UnitZ * step, out var z);
        if(!ok) return false;
        right = new Vector3(x.X - at.X, y.X - at.X, z.X - at.X) / step;
        down = new Vector3(x.Y - at.Y, y.Y - at.Y, z.Y - at.Y) / step;
        return right.LengthSquared() > 1e-6f && down.LengthSquared() > 1e-6f;
    }

    /// <summary>The least move in the world that keeps a point under the mouse: in the screen's plane.</summary>
    internal bool ScreenMove(Vector3 world, Vector2 mouse, out Vector3 move) {
        move = default;
        if(!ScreenWays(world, out var right, out var down)) return false;
        float a11 = Vector3.Dot(right, right), a12 = Vector3.Dot(right, down), a22 = Vector3.Dot(down, down);
        var det = a11 * a22 - a12 * a12;
        if(MathF.Abs(det) < 1e-9f) return false;
        move = (mouse.X * a22 - mouse.Y * a12) / det * right + (mouse.Y * a11 - mouse.X * a12) / det * down;
        return true;
    }

    // WorldToScreen rejects off-screen samples. Use the lens plane for
    // dragging so even a circle pinned to the edge responds at close range.
    internal bool PhoneHandleProjection(Vector3 world, out Vector2 screen, out Vector3 right, out Vector3 down) {
        screen = default;
        right = down = default;
        if(phoneLens() is not { } lens) return false;
        (screen, right, down) = lens.Seen(world);
        return float.IsFinite(screen.X) && float.IsFinite(screen.Y);
    }
}
