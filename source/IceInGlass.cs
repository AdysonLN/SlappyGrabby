using System;
using System.Numerics;
using System.Threading.Tasks;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>One glass's ice (or marshmallows), begun as it's first asked for. Where it lies at first is a second and a half of it falling about
/// (GlassIce.Settle), 4 to 12 ms in Debug: another thread's work, and until that's done there's none to be seen. None asked for: nothing's worked
/// out. No game in here (tests/Ice).</summary>
internal sealed class IceInGlass {
    private Task<GlassIce>? settling;
    /// <summary>What it's settled by, once it's been asked for.</summary>
    internal Task? Settling => settling;

    /// <summary>A moment on, and into the drink's parts. The drink has been posed for this moment already.</summary>
    /// <param name="on">It's asked for: it moves.</param>
    /// <param name="seen">...and it's to be seen.</param>
    /// <param name="up">The world's up in the glass's own axes; <paramref name="surface"/>, <paramref name="level"/>: the drink's plane.</param>
    /// <param name="shove">How the glass is speeding up, its own axes, its own size.</param>
    internal void Pose(Span<Part> parts, PropRig rig, bool on, bool seen, Vector3 up, Vector3 surface, float level, bool wet, Vector3 shove, float dt) {
        if(on && settling == null) settling = GlassIce.For(rig) is { } fresh ? Settled(fresh, up, surface, level, wet) : null;
        else if(on && settling is { IsCompletedSuccessfully: true }) settling.Result.Step(up, surface, level, wet, shove, dt);
        if(seen && settling is { IsCompletedSuccessfully: true }) settling.Result.Pose(parts);
        else GlassIce.Hide(parts, rig);
    }

    // (by itself: what it takes along is made here, not every frame)
    private static Task<GlassIce> Settled(GlassIce fresh, Vector3 up, Vector3 surface, float level, bool wet) =>
        Background.Run("ice", _ => { fresh.Settle(up, surface, level, wet); return fresh; });
}
