using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

internal static class LeanFingers {
    internal const int LeanBends = 13;
    internal const float LeanAlong = .72f;                        // (where a palm's middle is: along the hand, in its own lengths)
    private static readonly float[] fan = { 0, 6, 1.5f, -3, -8 };
    internal static ReadOnlySpan<float> LeanFan => fan;

    internal static (Vector3 First, Vector3 Second) LeanThumb(float rise) {
        var (s, c) = MathF.SinCos(rise * MathF.PI / 180);
        return (new Vector3(.70f * c, s, .714f * c), new Vector3(.86f * c, s, .51f * c));
    }

    internal static void LeanShape(float[] shape, RpHandForm hand, float[] bends) {
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, bends[f * 3 - 2], bends[f * 3 - 1], bends[f * 3], LeanFan[f]);
        var (one, two) = LeanThumb(bends[0]);
        RpSetThumb(shape, hand, one, two, Vector3.UnitY);
    }

    // ---- how a hand lies on it

    /// <summary>How a hand lies on what's flat: the ball of the thumb, the knuckles and the little finger's side on it, the hollow of the palm off it. High: the
    /// wrist's middle off it (its own lengths); Dips: the fingers' end so much lower, Rolls: the thumb's side so much higher (radians).</summary>
    internal readonly record struct LeanSole(float High, float Dips, float Rolls);
    private const float LeanGives = .03f;                        // (how far skin gives, in palm lengths: a couple of millimetres)

    /// <summary>...worked out from what's lowest under it: places on its palm's skin (x along the fingers, y out of the palm, z to the thumb).</summary>
    internal static LeanSole LeanSoleOf(IReadOnlyList<Vector3> under) {
        var best = new LeanSole(.26f, .1f, .1f);
        var least = float.MaxValue;
        // (what should be on it: the knuckles, the little finger's side. As near as they get, tilted no more than looks right)
        for(var dips = 0; dips <= 9; dips++) for(var rolls = 0; rolls <= 11; rolls++) {
            float a = dips * MathF.PI / 180, b = rolls * MathF.PI / 180;
            var way = Vector3.Normalize(new Vector3(MathF.Sin(a), MathF.Cos(a) * MathF.Cos(b), -MathF.Sin(b)));
            float high = 0, knuckles = 0, edge = 0;
            foreach(var p in under) {
                var deep = Vector3.Dot(p, way);
                high = MathF.Max(high, deep);
                if(p.X > .75f) knuckles = MathF.Max(knuckles, deep);
                if(p.Z < -.12f) edge = MathF.Max(edge, deep);
            }
            var cost = high + .8f * (high - knuckles) + .5f * (high - edge) + .35f * (a + b);
            if(cost < least) (least, best) = (cost, new(high - LeanGives, a, b));
        }
        return best with { High = Math.Clamp(best.High, .10f, .50f) };
    }

    /// <summary>What's under a hand by its bones, its skin not known: the ball of the thumb, the heel, the knuckles.</summary>
    internal static List<Vector3> LeanUnderOf(RpHandForm hand) {
        var under = new List<Vector3> { new(.08f, .20f, 0), new(.14f, .20f, -.20f), new(.12f, .20f, .12f) };
        var (thumb, _) = LeanThumb(0);
        for(var i = 0; i < 3; i++) under.Add(hand.Root[0] + thumb * (hand.Part[0, 0] * i * .25f) + Vector3.UnitY * .07f);
        for(var f = 1; f < 5; f++) under.Add(hand.Root[f] + Vector3.UnitY * RpHandForm.Skin * 1.15f);
        return under;
    }

    /// <summary>The hand for a spot: its wrist off the shoulder, its fingers, its palm - the arm's own frame, the world's metres.</summary>
    internal static (Vector3 Wrist, Vector3 Fingers, Vector3 Palm) LeanWrist(Vector3 spot, Vector3 out_, Vector3 fingers, float knuckles, in LeanSole sole) {
        var n = SafeNormal(-out_, Vector3.UnitZ);
        var f = SafeNormal(fingers - n * Vector3.Dot(fingers, n), SafeNormal(Vector3.Cross(n, Vector3.UnitX), Vector3.UnitY));
        var thumb = Vector3.Cross(n, f);
        var way = f * MathF.Cos(sole.Dips) + n * MathF.Sin(sole.Dips);
        var side = thumb * MathF.Cos(sole.Rolls) - n * MathF.Sin(sole.Rolls);
        return (spot - (f * LeanAlong + n * sole.High) * knuckles, way, SafeNormal(Vector3.Cross(way, side), n));
    }
}

internal static partial class GripWork {
    internal static RpHow LeanRoundHow(float thick) => new(RpHoldKind.Wrap, MathF.Round(thick * 500) / 500, Second: true);
}
