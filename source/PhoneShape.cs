using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// The shot's shape, and where it is on the screen.
public sealed partial class Plugin {
    // the shot's shapes: the whole screen (0), wide ones, then square and tall ones
    private static readonly (string Name, float Aspect)[] PhoneShapes = {
        ("Full", 0), ("16:9", 16f / 9), ("3:2", 3f / 2), ("4:3", 4f / 3), ("5:4", 5f / 4),
        ("1:1", 1), ("9:16", 9f / 16), ("2:3", 2f / 3), ("3:4", 3f / 4), ("4:5", 4f / 5),
    };
    private const int PhoneShapesAcross = 5;

    private int PhoneShapeNow => Array.FindIndex(PhoneShapes, shape => shape.Name == config.PhoneShape) is >= 0 and var at ? at : PhoneShapeUsual;
    private const int PhoneShapeUsual = 1;   // (16:9)
    private string PhoneShapeName => PhoneShapes[PhoneShapeNow].Name;

    /// <summary>The shot's shape, width to height. 16:9 on a screen that's about that (a window's title bar and the
    /// taskbar take some of its height): the whole screen, no thin black edges.</summary>
    private float PhoneShotAspect => PhoneShapeNow switch {
        0 => phoneAspect,
        PhoneShapeUsual when phoneAspect is > 1.68f and < 1.97f => phoneAspect,
        var shape => PhoneShapes[shape].Aspect,
    };

    /// <summary>Where the shot is on the screen ("Me": all of it).</summary>
    private (Vector2 Min, Vector2 Max) PhoneShotOnScreen() {
        var viewport = ImGui.GetMainViewport();
        var size = viewport.Size;
        if(phoneCam is not (0 or 1)) return (viewport.Pos, viewport.Pos + size);
        var aspect = PhoneShotAspect;
        var w = MathF.Min(size.X, size.Y * aspect);
        var shot = new Vector2(w, w / aspect);
        var min = viewport.Pos + (size - shot) / 2;
        return (min, min + shot);
    }
}
