using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// Who's too far from the camera, or off the screen, to be worth posing. Used by name alone (Globals.cs).
internal static class Unseen {
    // (the screen, as the UI last had it)
    internal static Vector2 viewAt { get; private set; }
    internal static Vector2 viewSize { get; private set; }

    /// <summary>(UI, once a frame) Where the screen is and how big: for what the bone update leaves out when it's off it.</summary>
    internal static void Screen(Vector2 at, Vector2 size) => (viewAt, viewSize) = (at, size);

    /// <summary>Further than 16 m from the camera: faces, the mouth, the holes and the shaft aren't posed (too small to see).
    /// Never you, nor anyone within 5 m of you.</summary>
    internal const float PosedWithin = 16f;
    private const float PosedRoundYou = 5f;
    internal static bool FarFromCamera(nint actor) => FarFromCamera(actor, PosedWithin);

    /// <summary>The same, this far from the camera (never you, nor anyone within 5 m of you).</summary>
    internal static bool FarFromCamera(nint actor, float within) => FarAway(actor, within) || OffScreen(actor);

    /// <summary>Only by how far from the camera - on the screen or not (what's heard, a rope whose ends are both off it).</summary>
    internal static bool FarAway(nint actor, float within) {
        if(!Root(actor, out var at, out _, out _)) return false;
        if(SelfActor() is { } self) {
            if(self.Address == actor) return false;
            if(Root(self.Address, out var mine, out _, out _) && Vector3.Distance(mine, at) <= PosedRoundYou) return false;
        }
        return CameraPosition(out var camera) && Vector3.Distance(camera, at) > within;
    }

    // (who's off the screen this frame - worked out once each, a frame)
    private static readonly Dictionary<nint, bool> offScreenNow = new();
    private static int offScreenFrame = -1;
    private const float OffScreenNeverWithin = 2f;   // (m from you: posed whether they're on the screen or not)

    /// <summary>Not on the screen at all this frame - behind the camera, or off to a side by more than their own size:
    /// nothing of them to pose for. Never you, nor anyone right by you, nor in GPose (the camera's anywhere).</summary>
    internal static bool OffScreen(nint actor) {
        if(actor == 0 || Client.IsGPosing || viewSize.X < 1 || viewSize.Y < 1) return false;
        if(offScreenFrame != renderFrame) { offScreenFrame = renderFrame; offScreenNow.Clear(); }
        if(offScreenNow.TryGetValue(actor, out var known)) return known;
        var off = false;
        try {
            if(SelfActor() is { } self && self.Address != actor && Root(actor, out var at, out _, out var scale) && CameraPosition(out var camera) &&
               !(Root(self.Address, out var mine, out _, out _) && Vector3.Distance(mine, at) <= OffScreenNeverWithin)) {
                var size = MathF.Max(scale.Y, 0.3f);
                var middle = at + Vector3.UnitY * (0.9f * size);
                var around = 2.2f * size;
                if(Vector3.Distance(camera, middle) >= around + 1f) {
                    if(!GameGui.WorldToScreen(middle, out var screen, out _)) off = true;   // (behind the camera)
                    else {
                        var sideways = SafeNormal(Vector3.Cross(SafeNormal(middle - camera, Vector3.UnitZ), Vector3.UnitY), Vector3.UnitX);
                        if(GameGui.WorldToScreen(middle + sideways * around, out var edge, out _) && float.IsFinite(screen.X + screen.Y + edge.X + edge.Y)) {
                            var wide = Vector2.Distance(screen, edge);
                            off = !(screen.X > viewAt.X - wide && screen.X < viewAt.X + viewSize.X + wide && screen.Y > viewAt.Y - wide && screen.Y < viewAt.Y + viewSize.Y + wide);
                        }
                    }
                }
            }
        } catch(Exception) { off = false; }
        offScreenNow[actor] = off;
        return off;
    }

    /// <summary>Nothing of these two to pose for this frame: both far off or off the screen (never with you in it).</summary>
    internal static bool BothUnseen(nint a, nint b) => FarFromCamera(a) && FarFromCamera(b);
}
