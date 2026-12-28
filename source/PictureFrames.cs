using System.Numerics;
using System.Runtime.InteropServices;
using Aftertouch.Render;

namespace GrabbySlappy;

// What props are drawn with in the game's picture besides their models, as it's handed to the card: into the finished picture, before the game's own
// windows, with the scene's depth (HandPreviewGpu.cs). Their smoke, one draw for all of it, by Aftertouch's EffectRenderer. A drink on its way down
// (PropPours.cs), and what a few of them do to your own screen (RpMood.cs), where the smoke is and right after it, by its ScreenRenderer.
internal static class PictureFrames {
    internal const int SmokeMost = 1400, SmokeAtlas = 1024;
    internal static volatile byte[]? smokePictures;   // (every size down, one after another)
    internal const int LiquidMost = 900;
}

/// <summary>One puff: where (round the anchor), how big, how thick, its turn, which picture, its own number, how stretched, how light.
/// Laid out as Aftertouch's EffectSprite: handed over as it is.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SmokePuff { public Vector3 At; public float Size, Thick, Turn, Tile, Own, Stretch, Light, Hot, Spare; }   // (Hot: 0 smoke, 1 a flame, 2 its glow, 3 a spark, 4 a pour, 5 a drop, 6 a torch's flame, 7 a soap bubble)

/// <summary>Per-frame overlay payload carrying smoke, flame, spark, and bubble sprite puffs for depth-aware GPU rendering.</summary>
internal sealed record SmokeFrame(SmokePuff[] Puffs, int Count, Vector3 Anchor, float Time, long At, Matrix4x4? Through) : IOverlayFrame {
    IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through };
}

/// <summary>A stream's pieces, its drops, where it lands.</summary>
internal sealed record PourFrame(LiquidPiece[] Pieces, int Count, Vector3 Anchor, float Time, long At, Matrix4x4? Through) : IOverlayFrame {
    IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through };
}
/// <summary>Fireworks and sparklers: every burst and stream there is, the lights they cast (Fireworks, RpFireworks.cs).</summary>
internal sealed record SkyFrame(SlappyProps.FireEmitter[] Bursts, int Count, SlappyProps.FireLight[] Lights, int LightCount, Vector2[][] Forms, Vector3 Anchor, float Time, long At, Matrix4x4? Through) : IOverlayFrame {
    IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through };
}
/// <summary>Focus: metres to whoever's looked at. Shut: the lids. Calm: how much of the moving about is left out.</summary>
internal sealed record ScreenMood(float Drunk, float High, float Time, float Focus, float Shut, float Calm, Vector3 Near, long At, Matrix4x4? Through, float Blur = 0, float Dark = 0, RpCaffeine.Screen Wired = default) : IOverlayFrame {
    IOverlayFrame IOverlayFrame.Seen(Matrix4x4 through, Vector3 eye) => this with { Through = through };
}
