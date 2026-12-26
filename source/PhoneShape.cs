using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// The shot's shape, and where it is on the screen.
internal sealed class PhoneShape(Settings config) {
    // the whole screen (0), wide ones, then square and tall ones
    internal static readonly (string Name, float Aspect)[] All = {
        ("Full", 0), ("16:9", 16f / 9), ("3:2", 3f / 2), ("4:3", 4f / 3), ("5:4", 5f / 4),
        ("1:1", 1), ("9:16", 9f / 16), ("2:3", 2f / 3), ("3:4", 3f / 4), ("4:5", 4f / 5),
    };
    internal const int Usual = 1;   // (16:9)

    private volatile float screen = 16f / 9;

    internal int Now => Array.FindIndex(All, shape => shape.Name == config.PhoneShape) is >= 0 and var at ? at : Usual;

    /// <summary>The whole screen's, width to height.</summary>
    internal float Screen => screen;
    internal void ScreenIs(Vector2 size) { if(size.Y > 0) screen = Math.Clamp(size.X / size.Y, .5f, 5f); }

    /// <summary>The shot's shape, width to height. 16:9 on a screen that's about that (a window's title bar and the
    /// taskbar take some of its height): the whole screen, no thin black edges.</summary>
    internal float Aspect => Now switch {
        0 => screen,
        Usual when screen is > 1.68f and < 1.97f => screen,
        var shape => All[shape].Aspect,
    };

    /// <summary>Where the shot is on the screen. <paramref name="all"/>: all of it is.</summary>
    internal (Vector2 Min, Vector2 Max) OnScreen(bool all) {
        var viewport = ImGui.GetMainViewport();
        var size = viewport.Size;
        if(all) return (viewport.Pos, viewport.Pos + size);
        var w = MathF.Min(size.X, size.Y * Aspect);
        var shot = new Vector2(w, w / Aspect);
        var min = viewport.Pos + (size - shot) / 2;
        return (min, min + shot);
    }
}
