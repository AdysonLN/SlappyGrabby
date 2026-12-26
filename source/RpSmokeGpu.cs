using System.Numerics;
using System.Runtime.InteropServices;

namespace GrabbySlappy;

// The props' smoke as it's handed to the card: drawn where the hand ghosts are - into the finished picture, before the game's
// own windows - with the scene's depth, one draw for all of it (HandPreviewGpu.cs, Aftertouch's EffectRenderer).
public sealed partial class Plugin {
    /// <summary>One puff: where (round the anchor), how big, how thick, its turn, which picture, its own number, how stretched, how light.
    /// Laid out as Aftertouch's EffectSprite: handed over as it is.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SmokePuff { public Vector3 At; public float Size, Thick, Turn, Tile, Own, Stretch, Light, Hot, Spare; }   // (Hot: 0 smoke, 1 a flame, 2 its glow, 3 a spark, 4 a pour, 5 a drop, 6 a torch's flame, 7 a soap bubble)

    internal sealed record SmokeFrame(SmokePuff[] Puffs, int Count, Vector3 Anchor, float Time, long At, Matrix4x4? Through) : IOverlayFrame {
        IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through };
    }
    internal const int SmokeMost = 1400, SmokeAtlas = 1024;
    internal static volatile byte[]? smokePictures;   // (every size down, one after another)
}
