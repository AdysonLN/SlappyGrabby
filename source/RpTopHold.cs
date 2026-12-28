using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using SlappyProps;

namespace GrabbySlappy;

// A glass, a cup, a can by its top: the fingertips round it a little under its rim, the hand over it. Two ways to have it so - up in front of
// you, or at your side with the arm hanging. For a sip, for anything that's done with it, the hand goes round it as ever, and back up after.
internal static partial class GripWork {
    internal static readonly string[] RpTopNames_ = { "Normal", "From the top", "At your side" };
    internal static readonly string[] RpTopTips = { "The hand round it.", "By its rim, from over it.", "By its rim, the arm hanging down." };
    private const float RpTopAhead = 52, RpTopHangs = 24;          // (degrees: how flat the hand is over it - 0: its fingers straight down)

    internal static RpHow RpTopHow(Prop p) => TopHold.Of(p.Type, p.Rig) is { } t ? new(RpHoldKind.Top, t.Radius, Turned: RpHowOf(p.Type, p.Rig).Turned, Pose: p.Grasp, Above: t.Above) : RpHowOf(p.Type, p.Rig);

    // (the arm it's held with so: worked out offline, the same for all of them - the hand's always turned the same way over them)
    internal static readonly float[][] RpTopArms = {
        new[] { 0f, 0f, 0f, .0017f, .0803f, -.4204f, .4407f, .6941f, 1.2891f, .9363f, .4711f, -.0222f },
        new[] { 0f, 0f, 0f, -.0716f, .0157f, .0643f, .4366f, .8371f, .6340f, .1943f, -.1379f, -.2193f },
    };

    /// <summary>The fingertips round something from over it.</summary>
    private static RpGripped RpFromTop(in RpHow how, RpHandForm hand, float radius, float metre) {
        Span<FingerBend> fingers = stackalloc FingerBend[4];
        var rim = HandShapes.Rim(hand.Measured(), radius, MathF.Min(TopHold.Under * metre, .3f), how.Pose == 2 ? RpTopHangs : RpTopAhead, RpHandForm.Skin * .80f, .096f, fingers);
        if(!rim.Found) return null!;                        // (a hand that can't be measured)
        var shape = new float[84];
        RpSetThumb(shape, rim.Thumb);
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, fingers[f - 1]);
        // (from there down to where it's held else: that's the spot all the rest goes by)
        return new RpGripped(how, shape, rim.Centre - rim.Up * (how.Above * metre), rim.Up, rim.Out);
    }
}

