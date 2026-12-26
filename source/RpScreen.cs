using System.Numerics;
using System.Threading;
using Aftertouch.Render;

namespace GrabbySlappy;

// A drink on its way down (RpPour.cs), and what a few of them do to your own screen (RpMood.cs), as they're handed to the card: drawn into
// the game's picture where the smoke is and right after it, by Aftertouch's ScreenRenderer (HandPreviewGpu.cs).
public sealed partial class Plugin {
    /// <summary>A stream's pieces, its drops, where it lands. Through: the camera then.</summary>
    internal sealed record PourFrame(LiquidPiece[] Pieces, int Count, Vector3 Anchor, float Time, long At, Matrix4x4? Through = null);
    /// <summary>Focus: metres to whoever's looked at. Shut: the lids. Calm: how much of the moving about is left out.</summary>
    internal sealed record ScreenMood(float Drunk, float High, float Time, float Focus, float Shut, float Calm, Vector3 Near, long At);
    private PourFrame? pourFrame;
    private ScreenMood? moodFrame;
    private PourFrame? PourNow => Volatile.Read(ref pourFrame);
    private ScreenMood? MoodNow => Volatile.Read(ref moodFrame);
    internal const int LiquidMost = 900;
}
