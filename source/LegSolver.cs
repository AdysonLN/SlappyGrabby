using System;
using System.Numerics;

namespace GrabbySlappy;

// The legs for a spot, worked out flat and side on, on a body's own lengths: standing with the knees bent or on both knees, whichever
// is the less hard on it - and how the back, the neck and the head bend from there (Leaning.cs does that in the round, KissLegs.cs puts the
// real legs there).
internal static class LegSolver {
    internal struct KissLegs {
        public bool Ok, Kneel;
        public float Step, Lean, Drop, Sit, KneeZ, Hinge, Miss;   // (lengths: of the body's size 1; Drop below 0: up on tiptoes by that much)
        public float Spread;                                      // (licking: each knee this far out to its side - size 1; 0: as ever)
        public float Bow;                                         // (down by hand, past sat on the heels: folded forward over the knees - radians at the hips)
        public float Rise;                                        // (down by hand, on the knees, risen: the hips as high as a squat at this level of the wheel - 0: not)
        public float KneelT;                                      // (down by hand, on the knees: how far from as low as the squat had them to sat on the heels, 0..1)
        public bool Straight;                                     // (down by hand: the hips straight down over where they stand - squatting, not moved back as a kiss's bent knees have them; on the knees, the knees put forward of them as far as that takes)
        public float Cost;                                        // (how hard it is on the body: the least of the ways tried)
        public Vector2 Spot;                                      // (what it was worked out for)
        public float Yaw;                                         // (which way the body's turned for it)
    }

    internal const float KissKneeUp = 0.055f, KissAnkleUp = 0.045f;   // (a knee / an ankle joint above the floor it rests on)
    private static readonly float[] KissStandMost = { 38f, 26f, 26f, 34f, 30f }, KissKneelMost = { 95f, 30f, 30f, 38f, 34f }, KissBackMost = { 12f, 6f, 6f, 20f, 25f };
    private static readonly float[] KissSits = { -12f, 0f, 12f, 24f, 36f, 48f, 58f, 68f };
    private static readonly float[] KissLickSits = { 50f, 52f, 54f, 56f };   // (licking: tried too - sat low on the heels, finer: the knees at their furthest, a sit or two either way of the right one left the lips short)
    // (licking: the knees wide apart, her feet between them - each this far out, size 1 (57 cm apart on a Midlander woman);
    // slid in as far as this past the lips - level with her pussy, beside her feet; and at most 70 from where they stand
    // (a kiss's 60: from a step further off, the face came down onto her))
    private const float KissLickSpread = 0.27f, KissLickKneePast = 0.11f, KissLickKneeFar = 0.7f;

    // (the body side on, at rest - size 1: x forward, y up)
    internal struct KissSide {
        public Vector2 Hara, Hip, Knee, Ankle;
        public Vector2 S0, S1, S2, S3, S4;   // (up the back: hips' joint -> lower back -> upper back -> neck -> head -> lips)
        public float Thigh, Shin;
        public float Aside;                  // (how far to its side the hip's joint is)
    }

    // (licking: the body's shape for it, as a lick animation has it - degrees, each joint against the one below: the bottom
    // of the back forward, the middle back, the top forward again, the body near upright; the neck and the head bent back,
    // the face about 45 up into her; and how far the reach may move each joint of the back off that shape to put the lips on
    // her - the bottom of the back most: the reach is made from the hips)
    internal static readonly float[] KissLickBow = { 14f, -16f, 19f };
    internal const float KissLickNeck = 16f, KissLickHead = 46f;
    internal static readonly float[] KissLickSlack = { 25f, 5f, 5f };

    internal const float KissTiptoe = 0.055f;   // (heels off the floor: the body that much higher, at size 1)

    internal static float Wrap(float a) => a - MathF.Tau * MathF.Floor((a + MathF.PI) / MathF.Tau);

    internal static void SideBody(in KissSide b, Vector2 hips, ReadOnlySpan<float> ang, Span<Vector2> p, out float total) {
        p[0] = hips;
        total = ang[0]; p[1] = p[0] + Pitch(total, b.S0);
        total += ang[1]; p[2] = p[1] + Pitch(total, b.S1);
        total += ang[2]; p[3] = p[2] + Pitch(total, b.S2);
        total += ang[3]; p[4] = p[3] + Pitch(total, b.S3);
        total += ang[4]; p[5] = p[4] + Pitch(total, b.S4);
    }

    /// <summary>The lean, side on (as Leaning.cs does it in the round): each joint a share of the way, the head turned to
    /// face the skin, the rest putting the lips back. Returns how far short the lips end up.</summary>
    internal static float SideReach(in KissSide b, Vector2 hips, Vector2 target, Vector2 facing, float[] most, Span<float> ang, out Vector2 headAt, out Vector2 lipsAt) {
        Span<Vector2> p = stackalloc Vector2[6];
        const float deg = MathF.PI / 180f;
        for(var j = 0; j < 5; j++) ang[j] = 0f;
        float total;
        for(var pass = 0; pass < 8; pass++)
            for(var j = 0; j < 5; j++) {
                SideBody(b, hips, ang, p, out total);
                Vector2 a = p[5] - p[j], c = target - p[j];
                if(a.LengthSquared() < 1e-10f || c.LengthSquared() < 1e-10f) continue;
                var d = Wrap(MathF.Atan2(a.Y, a.X) - MathF.Atan2(c.Y, c.X));
                ang[j] = Math.Clamp(ang[j] + d * (pass < 7 ? 0.4f : 1f), -KissBackMost[j] * deg, most[j] * deg);
            }
        if(facing != Vector2.Zero) {
            SideBody(b, hips, ang, p, out total);
            var looks = Pitch(total, Vector2.UnitX);
            var turn = Wrap(MathF.Atan2(looks.Y, looks.X) - MathF.Atan2(-facing.Y, -facing.X));
            ang[4] = Math.Clamp(ang[4] + Math.Clamp(turn, -40f * deg, 40f * deg), -KissBackMost[4] * deg, (most[4] + 25f) * deg);
            for(var pass = 0; pass < 6; pass++)
                for(var j = 0; j < 4; j++) {
                    SideBody(b, hips, ang, p, out total);
                    Vector2 a = p[5] - p[j], c = target - p[j];
                    if(a.LengthSquared() < 1e-10f || c.LengthSquared() < 1e-10f) continue;
                    var d = Wrap(MathF.Atan2(a.Y, a.X) - MathF.Atan2(c.Y, c.X));
                    ang[j] = Math.Clamp(ang[j] + d * (pass < 5 ? 0.5f : 1f), -KissBackMost[j] * deg, (most[j] + 8f) * deg);
                }
        }
        SideBody(b, hips, ang, p, out total);
        headAt = p[4];
        lipsAt = p[5];
        return Vector2.Distance(p[5], target);
    }

    /// <summary>For a hand: the back bent only as far as brings the shoulder (the end of the chain here) within reach of
    /// the spot - the hips' hinge and the two joints of the back; within reach already: not at all. Returns how far out
    /// of reach it's left.</summary>
    internal static float SideReachHand(in KissSide b, Vector2 hips, Vector2 target, float within, float[] most, Span<float> ang) {
        Span<Vector2> p = stackalloc Vector2[6];
        const float deg = MathF.PI / 180f;
        for(var j = 0; j < 5; j++) ang[j] = 0f;
        for(var pass = 0; pass < 10; pass++)
            for(var j = 0; j < 3; j++) {
                SideBody(b, hips, ang, p, out _);
                var far = Vector2.Distance(p[5], target);
                if(far <= within) { pass = 10; break; }
                var want = target + (p[5] - target) / far * within;
                Vector2 a = p[5] - p[j], c = want - p[j];
                if(a.LengthSquared() < 1e-10f || c.LengthSquared() < 1e-10f) continue;
                var d = Wrap(MathF.Atan2(a.Y, a.X) - MathF.Atan2(c.Y, c.X));
                ang[j] = Math.Clamp(ang[j] + d * (pass < 9 ? 0.4f : 1f), -KissBackMost[j] * deg, most[j] * deg);
            }
        SideBody(b, hips, ang, p, out _);
        return MathF.Max(0f, Vector2.Distance(p[5], target) - within);
    }

    internal static float SideBowed(ReadOnlySpan<float> ang, float[] most, out float sum) {
        const float deg = MathF.PI / 180f;
        var cost = 0f;
        sum = 0f;
        for(var j = 0; j < 3; j++) { var part = MathF.Max(ang[j], 0f) / (most[j] * deg); cost += part * part; sum += ang[j]; }
        return cost;
    }

    /// <summary>The lick's shape, side on (positive: forward and down - the neck and the head back): the back bowed, the
    /// neck and the head bent back - as Leaning.LickLean has it in the round.</summary>
    internal static float SideLickShape(int j) => j < 3 ? KissLickBow[j] : j == 3 ? -KissLickNeck : -KissLickHead;

    /// <summary>Licking: the body in the lick's shape (Leaning.LickLean), the back alone reaching - each joint at most the
    /// slack off its shape, the bottom of it first (the face kept up); the neck and the head held as the shape has them
    /// (the lick's own nod on them, about that, isn't planned for). Returns how far short the lips end up.</summary>
    internal static float SideReachLick(in KissSide b, Vector2 hips, Vector2 target, Span<float> ang, out Vector2 headAt, out Vector2 lipsAt) {
        Span<Vector2> p = stackalloc Vector2[6];
        const float deg = MathF.PI / 180f;
        for(var j = 0; j < 5; j++) ang[j] = SideLickShape(j) * deg;
        for(var pass = 0; pass < 8; pass++)
            for(var j = 0; j < (pass < 4 ? 1 : 3); j++) {
                SideBody(b, hips, ang, p, out _);
                Vector2 a = p[5] - p[j], c = target - p[j];
                if(a.LengthSquared() < 1e-10f || c.LengthSquared() < 1e-10f) continue;
                var d = Wrap(MathF.Atan2(a.Y, a.X) - MathF.Atan2(c.Y, c.X));
                var shape = SideLickShape(j) * deg;
                ang[j] = Math.Clamp(ang[j] + d * (pass is 3 or 7 ? 1f : 0.5f), shape - KissLickSlack[j] * deg, shape + KissLickSlack[j] * deg);
            }
        SideBody(b, hips, ang, p, out _);
        headAt = p[4];
        lipsAt = p[5];
        return Vector2.Distance(p[5], target);
    }

    /// <summary>Licking: how far the back's been moved off the lick's shape.</summary>
    internal static float SideLickStrain(ReadOnlySpan<float> ang) {
        const float deg = MathF.PI / 180f;
        var sum = 0f;
        for(var j = 0; j < 3; j++) { var part = (ang[j] - SideLickShape(j) * deg) / (KissLickSlack[j] * deg); sum += part * part; }
        return sum;
    }

    internal static float SideStrain(ReadOnlySpan<float> ang, float[] most) {
        const float deg = MathF.PI / 180f;
        var sum = 0f;
        for(var j = 0; j < 5; j++) {
            var part = ang[j] >= 0 ? ang[j] / (most[j] * deg) : -ang[j] / (KissBackMost[j] * deg);
            sum += part * part;
        }
        return sum;
    }

    /// <summary>Standing: where the hips' joint goes (and the knee, for what's in its way).</summary>
    private const float SquatShinMost = 50f * MathF.PI / 180f;   // (squatting: the shins tipped forward at most this far, radians)

    internal static Vector2 SideStanding(in KissSide b, float drop, float lean, float step, out Vector2 knee, bool straight = false) {
        var ankle = b.Ankle + new Vector2(step, 0f);
        var hip = ankle + Pitch(lean, b.Hip - b.Ankle) - new Vector2(straight ? 0f : 0.3f * drop, drop);
        // (squatting straight down, deep: the feet flat - the shins tipped forward no further than an ankle bends; past
        // that the hips go back as far as it takes. Straight down all the way, the shins ended up flat, the knees by the
        // floor in front - and the heels pulled up off it with them)
        if(straight && b.Thigh > 0.05f && b.Shin > 0.05f) {
            var kneeMost = ankle + b.Shin * new Vector2(MathF.Sin(SquatShinMost), MathF.Cos(SquatShinMost));
            var dy = hip.Y - kneeMost.Y;
            if(MathF.Abs(dy) < b.Thigh) hip.X = MathF.Min(hip.X, kneeMost.X - MathF.Sqrt(b.Thigh * b.Thigh - dy * dy));
        }
        var far = MathF.Min(Vector2.Distance(hip, ankle), b.Thigh + b.Shin - 1e-4f);
        var bend = MathF.Acos(Math.Clamp((b.Thigh * b.Thigh + far * far - b.Shin * b.Shin) / (2 * b.Thigh * far), -1f, 1f));
        knee = hip + b.Thigh * Pitch(-bend, (ankle - hip) / MathF.Max(far, 1e-4f));
        return hip - (b.Hip - b.Hara);
    }

    // (the knees spread wide: side on, the thigh's that much shorter)
    internal static float SideThigh(in KissSide b, float spread) =>
        spread > b.Aside ? MathF.Sqrt(MathF.Max(b.Thigh * b.Thigh - (spread - b.Aside) * (spread - b.Aside), 0.0001f)) : b.Thigh;

    internal static Vector2 SideKneeling(in KissSide b, float kneeZ, float sit, float spread = 0f) =>
        new Vector2(kneeZ, KissKneeUp) + SideThigh(b, spread) * new Vector2(-MathF.Sin(sit), MathF.Cos(sit)) - (b.Hip - b.Hara);

    /// <summary>The legs for a spot (side on, size 1): standing if that's the easier - else on the knees.</summary>
    internal static KissLegs SideSolve(in KissSide b, Vector2 target, Vector2 facing, float stop, float within = 0f, bool tiptoe = false, bool bend = true, bool lick = false) {
        var hand = within > 0f;   // (for a hand: the shoulder within that far of the spot - the back bent no more than that takes)
        const float deg = MathF.PI / 180f;
        Span<float> ang = stackalloc float[5];
        var best = new KissLegs { Spot = target };
        var least = float.MaxValue;
        lick &= !hand;
        // (up and down only: nobody's slid forward or back to a spot - not stepped in, not leant from the ankles; the knees go
        // down where they'd drop, a hand's width ahead of the feet)
        for(var step = 0f; step <= 0.001f; step += 0.1f) {
            for(var lean = 0f; lean <= 0.01f; lean += 5f)
                for(var d = bend && tiptoe && !hand ? -2 : 0; d < (bend ? 5 : 1); d++) {
                    // (below 0: up on tiptoes - for the shorter of two whose mouths meet; dearer than a bent knee, by the height)
                    var drop = d switch { -2 => -KissTiptoe, -1 => -KissTiptoe * 0.5f, 0 => 0f, 1 => 0.06f, 2 => 0.12f, 3 => 0.2f, _ => 0.28f };
                    var hips = SideStanding(b, drop, lean * deg, step, out var knee);
                    var over = Vector2.Zero;
                    var miss = hand ? SideReachHand(b, hips, target, within, KissStandMost, ang) : lick ? SideReachLick(b, hips, target, ang, out over, out _) : SideReach(b, hips, target, facing, KissStandMost, ang, out _, out _);
                    var cost = (hand ? SideBowed(ang, KissStandMost, out _) : lick ? SideLickStrain(ang) : SideStrain(ang, KissStandMost)) + (drop < 0f ? -6f * drop : 3.5f * drop) + 0.5f * (lean / 10f) * (lean / 10f) + 0.5f * (step / 0.3f) * (step / 0.3f) + 40f * miss
                        + 30f * MathF.Max(0f, knee.X - (stop - 0.10f))   // (bent knees never pushed into the other one's legs)
                        + (lick && over.Y > target.Y ? 5f : 0f);          // (licked from above: no)
                    if(cost < least) { least = cost; best = new KissLegs { Ok = true, Kneel = false, Step = step, Lean = lean * deg, Drop = drop, Hinge = ang[0], Miss = miss, Spot = target }; }
                }
        }
        // (licking her: the knees spread wide and slid in too - as far as puts the lick's own shape on the spot, level with
        // her pussy at most: beside her feet, hers between them - so a step further off is shuffled in on the knees)
        var baseKneeZ = MathF.Min(0.12f, MathF.Max(stop, 0f));
        Span<Vector2> shaped = stackalloc Vector2[6];
        if(lick) {
            for(var j = 0; j < 5; j++) ang[j] = SideLickShape(j) * deg;
            SideBody(b, Vector2.Zero, ang, shaped, out _);   // (shaped[5]: the lips from the hips' joint, in the lick's shape)
        }
        var spread = lick ? KissLickSpread : 0f;
        var thighSide = SideThigh(b, spread);
        // (licking: sat back as far as puts the lick's own shape at the spot's height too - tried along with the rest)
        var heights = (target.Y - shaped[5].Y - KissKneeUp + (b.Hip - b.Hara).Y) / thighSide;
        var exactSit = lick && heights > -1f && heights < 1f ? MathF.Acos(heights) / deg : float.NaN;
        var lickSits = lick ? KissLickSits.Length : 0;
        for(var si = 0; si <= KissSits.Length + lickSits; si++)
            for(var k = 0; k < (!bend ? 0 : lick ? 2 : 1); k++) {
                var sitDeg = si < KissSits.Length ? KissSits[si] : si < KissSits.Length + lickSits ? KissLickSits[si - KissSits.Length] : exactSit;
                if(!(sitDeg >= KissSits[0] && sitDeg <= KissSits[^1])) break;
                var sit = sitDeg * deg;
                var kneeZ = k == 0 ? baseKneeZ : Math.Clamp(target.X - shaped[5].X + thighSide * MathF.Sin(sit) + (b.Hip - b.Hara).X, 0f, MathF.Max(MathF.Min(KissLickKneeFar, target.X + KissLickKneePast), 0f));
                if(k > 0 && MathF.Abs(kneeZ - baseKneeZ) < 0.01f) continue;
                if(hand) {
                    // (1.6: getting down on the knees for a grab - a bow's the easier, till it's a deep one; folded right over
                    // on the knees: dear - sat back is how a low reach is made)
                    var out_ = SideReachHand(b, SideKneeling(b, kneeZ, sit, spread), target, within, KissKneelMost, ang);
                    var price = 1.6f + SideBowed(ang, KissKneelMost, out var bowed) + 0.5f * (sitDeg / 68f) * (sitDeg / 68f) + 0.6f * MathF.Max(0f, kneeZ - 0.15f) + 40f * out_
                        + 1.5f * MathF.Max(0f, bowed - 55f * deg) / (30f * deg);
                    if(price < least) { least = price; best = new KissLegs { Ok = true, Kneel = true, Sit = sit, KneeZ = kneeZ, Hinge = ang[0], Miss = out_, Spot = target }; }
                    continue;
                }
                var cost = SideKneelCost(b, target, facing, sitDeg, kneeZ, spread, lick, ang, out var miss);
                // (a lick's hips aren't tipped by the legs: its shape has the bottom of the back's bow - Leaning.LickLean)
                if(cost < least) { least = cost; best = new KissLegs { Ok = true, Kneel = true, Sit = sit, KneeZ = kneeZ, Hinge = lick ? 0f : ang[0], Miss = miss, Spot = target, Spread = spread }; }
            }
        // (on the knees: sat back as far as is least dear to a fraction of a degree, not only as far as the ones tried, 12
        // apart - two of those near enough the same price went one way or the other on a hair's difference in where the head
        // started: the hips 2-3 cm higher or lower from one go to the next. Looked for either side of the best of those, as far
        // as the ones next to it)
        if(best.Ok && best.Kneel && !hand && !lick && bend) {
            var kneeZ = best.KneeZ;
            var bestDeg = best.Sit / deg;
            float low = MathF.Max(bestDeg - KissSitStep, KissSits[0]), high = MathF.Min(bestDeg + KissSitStep, KissSits[^1]);
            const float golden = 0.618034f;
            float x1 = high - golden * (high - low), x2 = low + golden * (high - low);
            float Try(float sitDeg, Span<float> angles, ref float least, ref KissLegs best, in KissSide body) {
                var cost = SideKneelCost(body, target, facing, sitDeg, kneeZ, 0f, false, angles, out var miss);
                if(cost < least) { least = cost; best = new KissLegs { Ok = true, Kneel = true, Sit = sitDeg * deg, KneeZ = kneeZ, Hinge = angles[0], Miss = miss, Spot = target }; }
                return cost;
            }
            float f1 = Try(x1, ang, ref least, ref best, b), f2 = Try(x2, ang, ref least, ref best, b);
            for(var pass = 0; pass < 10; pass++) {
                if(f1 <= f2) { high = x2; x2 = x1; f2 = f1; x1 = high - golden * (high - low); f1 = Try(x1, ang, ref least, ref best, b); }
                else { low = x1; x1 = x2; f1 = f2; x2 = low + golden * (high - low); f2 = Try(x2, ang, ref least, ref best, b); }
            }
        }
        best.Cost = least;
        return best;
    }

    private const float KissSitStep = 12f;   // (how far apart the sits first tried are, degrees - KissSits)

    /// <summary>On the knees (side on, size 1), sat back so far (degrees) with the knees so far forward: what reaching the
    /// spot costs - and how far short the lips stay (<paramref name="ang"/>: the back's and the neck's bends for it).</summary>
    internal static float SideKneelCost(in KissSide b, Vector2 target, Vector2 facing, float sitDeg, float kneeZ, float spread, bool lick, Span<float> ang, out float miss) {
        var hips = SideKneeling(b, kneeZ, sitDeg * MathF.PI / 180f, spread);
        Vector2 headAt, lipsAt;
        miss = lick ? SideReachLick(b, hips, target, ang, out headAt, out lipsAt) : SideReach(b, hips, target, facing, KissKneelMost, ang, out headAt, out lipsAt);
        // (0.8: getting down on the knees at all; sat back, the knees a long way forward: a little each; the face through the floor: no.
        // Licking: sat low on the heels is how it's done - the further from that, the dearer; the knees slid in: next to free;
        // licked from above: no)
        var sitCost = lick ? 0.5f * ((sitDeg - 58f) / 30f) * ((sitDeg - 58f) / 30f) : 0.5f * (sitDeg / 68f) * (sitDeg / 68f);
        var cost = 0.8f + (lick ? SideLickStrain(ang) : SideStrain(ang, KissKneelMost)) + sitCost + (lick ? 0.1f : 0.6f) * MathF.Max(0f, kneeZ - 0.15f) + 40f * miss;
        if(headAt.Y < 0.07f || lipsAt.Y < 0.015f) cost += 5f;
        if(lick && headAt.Y > target.Y) cost += 5f;
        return cost;
    }
}
