using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

/// <summary>Computes flat-palm finger poses and wrist placement for hands resting or leaning on surfaces.</summary>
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

    /// <summary>(Nothing known of what's under it.)</summary>
    internal static readonly FlatHand LeanSole = new(.26f, .1f, .1f);

    /// <summary>How a hand lies on what's flat, from what's lowest under it: places on its palm's skin (x along the fingers, y out of the palm, z to the thumb).</summary>
    internal static FlatHand LeanSoleOf(ReadOnlySpan<Vector3> under) => FlatHand.On(under, give: .03f);   // (how far skin gives, in palm lengths: a couple of millimetres)

    /// <summary>What's under a hand by its bones, its skin not known: the ball of the thumb, the heel, the knuckles.</summary>
    internal static List<Vector3> LeanUnderOf(RpHandForm hand) {
        var under = new List<Vector3> { new(.08f, .20f, 0), new(.14f, .20f, -.20f), new(.12f, .20f, .12f) };
        var (thumb, _) = LeanThumb(0);
        for(var i = 0; i < 3; i++) under.Add(hand.Root[0] + thumb * (hand.Part[0, 0] * i * .25f) + Vector3.UnitY * .07f);
        for(var f = 1; f < 5; f++) under.Add(hand.Root[f] + Vector3.UnitY * RpHandForm.Skin * 1.15f);
        return under;
    }

    /// <summary>The hand for a spot: its wrist off the shoulder, its fingers, its palm - the arm's own frame, the world's metres.</summary>
    internal static (Vector3 Wrist, Vector3 Fingers, Vector3 Palm) LeanWrist(Vector3 spot, Vector3 out_, Vector3 fingers, float knuckles, in FlatHand sole) =>
        sole.At(spot, out_, fingers, knuckles, LeanAlong);
}

/// <summary>Maps RP prop types, poses, and secondary hand interactions to hand grip descriptors.</summary>
internal static partial class GripWork {
    internal static RpHow LeanRoundHow(float thick) => new(RpHoldKind.Wrap, MathF.Round(thick * 500) / 500, Second: true);
}
