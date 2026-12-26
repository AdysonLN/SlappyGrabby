using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>How far somebody's spots, as measured on their body, are from where the bones that two are lined up by have them.</summary>
/// <param name="measured">Fit to each body is on.</param>
/// <param name="spots">Whose spot is where, as it's set.</param>
/// <param name="onBody">Where it is on their body, against its bone.</param>
internal sealed class SpotShifts(Func<bool> measured, HoleSpots spots, MeasuredSpots onBody) {
    /// <summary>How far (world) the bend's way into a pussy / butthole is from where it'd be on a body not measured: its spot
    /// left as it comes put on the measured opening (MeasuredSpots.At). None for the other spots, a spot moved, or not measured.
    /// <paramref name="given"/>: that spot's, instead of the one it has.</summary>
    internal Vector3 Hole(nint actor, int which, DpsHole? given = null) {
        if(!measured() || which is not (0 or 1)) return Vector3.Zero;
        var hole = given ?? spots.For(actor, which);
        return Turned(actor, which, onBody.At(actor, which, hole) - hole.At);
    }

    /// <summary>The same for a mouth and breasts too: how far (world) the measured ones are from where the bones they're lined up
    /// by have them.</summary>
    internal Vector3 Of(nint actor, int which) => which switch {
        0 or 1 => Hole(actor, which),
        2 => Turned(actor, which, MeasuredAsk(actor)?.Rests?.LipsBy ?? Vector3.Zero),
        DpsLink.Tits => Turned(actor, which, MeasuredAsk(actor)?.Rests?.BreastsBy ?? Vector3.Zero),
        _ => Vector3.Zero,
    };

    /// <summary>A way in the space of a spot's bone, as that bone's turned now (world) - none over 10 cm.</summary>
    private static unsafe Vector3 Turned(nint actor, int which, Vector3 moved) {
        if(moved.LengthSquared() < 1e-8f) return Vector3.Zero;
        var pose = Pose(actor, out _);
        if(pose == null || !Read(pose, BoneIndex(HandBody(actor), pose, DpsBone(which)), out _, out var boneTurn) || !Root(actor, out _, out var rootTurn, out var rootScale)) return Vector3.Zero;
        var shift = Vector3.Transform(Vector3.Transform(moved, boneTurn) * rootScale, rootTurn);
        return float.IsFinite(shift.X + shift.Y + shift.Z) && shift.Length() < 0.1f ? shift : Vector3.Zero;
    }
}
