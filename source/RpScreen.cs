using System.Numerics;
using Aftertouch.Render;

namespace GrabbySlappy;

// A drink on its way down (RpPour.cs), and what a few of them do to your own screen (RpMood.cs), as they're handed to the card: drawn into
// the game's picture where the smoke is and right after it, by Aftertouch's ScreenRenderer (HandPreviewGpu.cs).
public sealed partial class Plugin {
    /// <summary>A stream's pieces, its drops, where it lands.</summary>
    internal sealed record PourFrame(LiquidPiece[] Pieces, int Count, Vector3 Anchor, float Time, long At, Matrix4x4? Through) : IOverlayFrame {
        IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through };
    }
    /// <summary>Focus: metres to whoever's looked at. Shut: the lids. Calm: how much of the moving about is left out.</summary>
    internal sealed record ScreenMood(float Drunk, float High, float Time, float Focus, float Shut, float Calm, Vector3 Near, long At, Matrix4x4? Through, float Blur = 0, float Dark = 0, RpCaffeine.Screen Wired = default) : IOverlayFrame {
        IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through };
    }
    internal const int LiquidMost = 900;
}
