using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// An arm blended in / out (reaching, letting go): each bone's turn kept going the way round it went last frame.
// Slerp takes the short way: letting go of a hand turned far round from the animation's, the two passed 180 degrees
// apart mid-blend and the short way changed sides - the hand spun 100-170 degrees, the arm swung 30-40 cm, in one frame.
public sealed partial class Plugin {
    /// <summary>A bone's turn blended <paramref name="from"/> to <paramref name="to"/> by <paramref name="w"/>: the short
    /// way, unless the turn between them went past 180 degrees since the blend began - then on round the same way.
    /// <paramref name="arcs"/>: the hold's, per bone, the turn between them last frame (older: started afresh).</summary>
    // (the way round followed by the turn between the two, not by what was drawn: at the start of a release the two ways
    // are a degree apart, and the hand moving back a little would pick the long one - a 80 degree release wound 280)
    internal static Quaternion ArcBlend(Quaternion from, Quaternion to, float w, Dictionary<int, (Quaternion Turn, int Frame)>? arcs, int bone, int frame) {
        if(arcs == null) return Quaternion.Slerp(from, to, w);
        var between = Quaternion.Normalize(Quaternion.Conjugate(from) * to);
        if(arcs.TryGetValue(bone, out var last) && frame - last.Frame is 0 or 1) {
            if(Quaternion.Dot(between, last.Turn) < 0) between = Quaternion.Negate(between);
        } else if(between.W < 0) between = Quaternion.Negate(between);
        if(!float.IsFinite(between.W)) { arcs.Remove(bone); return Quaternion.Slerp(from, to, w); }
        arcs[bone] = (between, frame);
        // (W below 0: past 180 degrees round - the long way, as from where the blend began)
        return between.W >= 0 ? Quaternion.Slerp(from, to, w) : SlerpLong(from, to, w);
    }

    /// <summary>Slerp the long way round: toward whichever of <paramref name="to"/> / -<paramref name="to"/> is further.</summary>
    internal static Quaternion SlerpLong(Quaternion from, Quaternion to, float w) {
        var cos = Quaternion.Dot(from, to);
        if(cos > 0) { to = Quaternion.Negate(to); cos = -cos; }
        var angle = MathF.Acos(Math.Clamp(cos, -1f, 1f));   // (90..180 degrees here: a turn of 180..360)
        var sin = MathF.Sin(angle);
        // (the long way round no turn at all: a whole turn about no axis - the short way)
        if(sin < 1e-4f) return Quaternion.Slerp(from, to, w);
        float a = MathF.Sin((1 - w) * angle) / sin, b = MathF.Sin(w * angle) / sin;
        return Quaternion.Normalize(new Quaternion(from.X * a + to.X * b, from.Y * a + to.Y * b, from.Z * a + to.Z * b, from.W * a + to.W * b));
    }

    /// <summary><see cref="Blend(hkQsTransformf, hkQsTransformf, float)"/> with the turn kept on its way round (see <see cref="ArcBlend"/>).</summary>
    private static hkQsTransformf Blend(hkQsTransformf a, hkQsTransformf b, float t, Dictionary<int, (Quaternion Turn, int Frame)>? arcs, int bone, int frame) {
        var result = Blend(a, b, t);
        if(arcs == null) return result;
        var turn = ArcBlend(TurnOf(a), TurnOf(b), t, arcs, bone, frame);
        result.Rotation.X = turn.X; result.Rotation.Y = turn.Y; result.Rotation.Z = turn.Z; result.Rotation.W = turn.W;
        return result;
    }
}
