using System;
using System.Collections.Generic;
using System.Numerics;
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
        const float rad = MathF.PI / 180;
        var tilt = (how.Pose == 2 ? RpTopHangs : RpTopAhead) * rad;
        var (s, c) = MathF.SinCos(tilt);
        // (its up; the fingers' side of it, the thumb's side)
        Vector3 up = new(-c, -s, 0), out_ = new(s, -c, 0), aside = Vector3.UnitZ;
        var skin = RpHandForm.Skin * .80f;
        var around = radius + skin;
        var middle = (hand.Root[2] + hand.Root[3]) / 2;
        var under = MathF.Min(TopHold.Under * metre, .3f);
        var spread = Math.Clamp(.36f / around, .30f, 1.12f);
        RpGripped? best = null;
        var least = float.MaxValue;
        Vector3 Way(float round) => out_ * MathF.Cos(round) + aside * MathF.Sin(round);
        void Try(float down, float back, float over, float turn) {
            var at = middle - up * down - out_ * back + aside * over;
            var thumbs = Way(MathF.PI - turn - .62f);
            var thumb = RpThumbTo(hand, at + thumbs * (radius + .096f) + up * .06f, -thumbs);
            var cost = thumb.Off * 5 + .05f * MathF.Abs(over - .06f) + .04f * down + .03f * MathF.Abs(turn);
            if(cost >= least) return;
            Span<(float A, float B, float C, float Swing, float Off)> f = stackalloc (float, float, float, float, float)[5];
            for(var i = 1; i < 5; i++) {
                var round = spread * (i switch { 1 => .92f, 2 => .24f, 3 => -.42f, _ => -1.08f }) + turn;
                f[i] = RpFingerTo(hand, i, at + Way(round) * around + up * (i == 4 ? .06f : i == 1 ? .02f : 0));
                cost += f[i].Off * (i == 4 ? 1.2f : 2.6f) + .0007f * MathF.Max(0, 14 - (f[i].B - f[i].A)) + .0006f * MathF.Max(0, -f[i].A) * 4;
                // (nowhere through it, and the hand off its rim)
                for(var k = 1; k <= 2; k++) {
                    var joint = RpFingerAt(hand, i, f[i].A, f[i].B, f[i].C, f[i].Swing, k) - at;
                    var high = Vector3.Dot(joint, up);
                    var wide = (joint - up * high).Length();
                    if(high < under + .05f) cost += 1.5f * MathF.Max(0, around - .012f - wide);
                    else if(wide < radius) cost += 1.5f * MathF.Max(0, under + .10f - high);
                }
                if(cost >= least) return;
            }
            // (the palm itself, over it)
            var low = Vector3.Dot(new Vector3(.62f, .16f, 0) - at, up);
            cost += 2.5f * MathF.Max(0, under + .04f - low);
            if(cost >= least) return;
            least = cost;
            var shape = new float[84];
            RpSetThumb(shape, hand, thumb.First, thumb.Second, -thumbs);
            for(var i = 1; i < 5; i++) RpSetFinger(shape, hand, i, f[i].A, f[i].B, f[i].C, f[i].Swing);
            best = new RpGripped(default, shape, at, up, out_);
        }
        for(var down = .35f; down < 1.5f; down += .115f) for(var back = -.35f; back < 1.0f; back += .15f) for(var over = -.10f; over < .30f; over += .13f) for(var turn = -.3f; turn < .31f; turn += .3f) Try(down, back, over, turn);
        var near = best!;
        for(var step = .055f; step > .008f; step *= .5f) for(var round = 0; round < 3; round++) {
            var from = near.At - middle;
            float d0 = -Vector3.Dot(from, up), b0 = -Vector3.Dot(from, out_), o0 = from.Z;
            foreach(var (d, b, o) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) }) foreach(var turn in new[] { 0f, .15f, -.15f }) Try(d0 + d * step, b0 + b * step, o0 + o * step, turn);
            near = best!;
        }
        // (from there down to where it's held else: that's the spot all the rest goes by)
        return best! with { How = how, At = best!.At - best!.Axis * (how.Above * metre) };
    }
}

