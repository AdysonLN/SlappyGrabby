using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Kissing, the legs: how the body gets its lips to a spot too low (or too far) for a lean - worked out from the spot,
// on the body's own lengths (the "kneeling to kiss" simulation). Two ways, the cheaper one that reaches taken:
//   - standing: stepped in up to 30 cm, leant forward from the ankles, the hips lowered by bent knees;
//   - on both knees: the knees slid forward (never past the spot), the thighs from leant a little forward, through
//     upright, to sat right back on the heels.
// Worked out flat, side on (forward / up, in the plane through the body and the spot), once for a spot; then the real
// legs are put there every frame, and the back, neck and head do the rest as ever (Kiss.cs).
public sealed partial class Plugin {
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

    /// <summary>How someone's legs are for kissing, kept from one kiss to the next: down on the knees, they stay down
    /// after a kiss (till they walk off) - and the next kiss takes them up or down from there, not from standing.</summary>
    internal sealed class KissStance {
        public KissLegs From, To;      // (going from one way of standing / kneeling to another...)
        public float T = 1f;           // (...this far along)
        public float W;                // (how far into any of it - 0: as the game has the legs)
        public bool Held;              // (no kiss on, still down on the knees)
        public Vector3 At;             // (where they were when the kiss ended: walked off from there, they get up)
        public int KissedFrame = -1, DoneFrame = -1;
        // (put right for how the legs are really drawn - Customize+ & co after us: the body this much lower (model, m) -
        // as shown, eased; as measured squatting (kept once on the knees) and on the knees; frames waited, standing, to measure)
        public float CompShown, CompSquat, CompKneel;
        public int Waited;
        public int SolvedFrame = -1;   // (debug: the last frame a new way of standing was worked out)
        public KissLegs Before;        // (debug: ...and the one before it)
        // (where the legs are drawn: gliding after where the spot wants them - a hand slid down a body takes them down smoothly)
        public bool Shown;
        public float BowShown;
        public float YawShown, HingeShown, KneelShown;   // (KneelShown: how far down on the knees - 0 to 1, glided to like the rest)
        public float HingeDone;                          // (how far the hips were tipped forward with it this frame, radians - a lick's lean takes it off its own: KissLickLean)
        public float LickReach;                          // (a lick: how far its lean's reach for her has got easing in, 0..1 before smoothing - KissLean)
        public int LickReachFrame = -1;                  // (...the frame it was last eased: once a frame, -1: never - from none)
        public Vector3 HaraShown;
        public Vector3 HaraTo, HaraToShown, HipsToGo;    // (where the hips are going - as worked out, and glided to as they are; how far they've still to go this frame - KissLean)
        public int LickPlanFrom = -10;                   // (the frame a lick began anew on these legs: where the hips go taken as it is, that frame and the next)
        public readonly Vector3[] KneeShown = new Vector3[2], AnkleShown = new Vector3[2], FootShown = new Vector3[2];
    }

    private readonly Dictionary<nint, KissStance> kissStances = new();
    private readonly Dictionary<nint, (Vector3 At, int Frame, int Moved)> kissMoves = ByAddress.Map<(Vector3 At, int Frame, int Moved)>();   // (where each one stood last frame - and when they last moved)

    private const float KissKneeUp = 0.055f, KissAnkleUp = 0.045f;   // (a knee / an ankle joint above the floor it rests on)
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

    internal static float Wrap(float a) => a - MathF.Tau * MathF.Floor((a + MathF.PI) / MathF.Tau);

    internal static void SideBody(in KissSide b, Vector2 hips, ReadOnlySpan<float> ang, Span<Vector2> p, out float total) {
        p[0] = hips;
        total = ang[0]; p[1] = p[0] + Pitch(total, b.S0);
        total += ang[1]; p[2] = p[1] + Pitch(total, b.S1);
        total += ang[2]; p[3] = p[2] + Pitch(total, b.S2);
        total += ang[3]; p[4] = p[3] + Pitch(total, b.S3);
        total += ang[4]; p[5] = p[4] + Pitch(total, b.S4);
    }

    /// <summary>The lean, side on (as Kiss.cs does it in the round): each joint a share of the way, the head turned to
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
    /// neck and the head bent back - as KissLickLean has it in the round.</summary>
    internal static float SideLickShape(int j) => j < 3 ? KissLickBow[j] : j == 3 ? -KissLickNeck : -KissLickHead;

    /// <summary>Licking: the body in the lick's shape (KissLickLean), the back alone reaching - each joint at most the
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
                // (a lick's hips aren't tipped by the legs: its shape has the bottom of the back's bow - KissLickLean)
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

    private const float KissTiptoe = 0.055f;   // (heels off the floor: the body that much higher, at size 1)
    private bool kissLegsTiptoe;               // (the legs asked for next may go up on tiptoes: the shorter of two, mouth to mouth)
    private bool kissLegsLick;                 // (the lean asked for next is a lick: the knees spread and slide in, the neck bends back - KissLean)
    private Vector3? kissLegsAt;               // (...and where its legs go by, world: the lips' spot on her - the head's nod moves them, not the legs)

    internal static unsafe Vector2 KissFlat(hkaPose* pose, float unit, int index) { var at = RestTransform(pose, index).At; return new Vector2(at.Z, at.Y) / unit; }

    /// <summary>The legs put where the spot (the body's own axes) wants them: the body turned to it, stepped in or
    /// lowered - or down on the knees; eased from how they were for the last spot. No kiss on (<paramref name="kissing"/>
    /// false): held as they were left. False: out of reach whatever they do, and nothing of the legs' to keep up
    /// (nothing touched).</summary>
    /// <param name="these">Just these legs, nothing worked out: down by hand, or up on the toes to a hold.</param>
    private unsafe bool KissLegsApply(nint actor, Body body, hkaPose* pose, int count, float unit, Vector3 lips, Vector3 goal, Vector3 facing, float w, bool kissing, out bool kneels, float armsWithin = 0f, KissLegs? these = null) {
        kneels = false;
        kissStances.TryGetValue(actor, out var stance);
        if(!kissing && stance == null) return false;
        using var legsTiming = Time("legs: stance");
        // (walking: no crouching, no kneeling - whatever's held or kissed; they get up as they go)
        // (where the game has them - not where they're drawn: a heels offset moves that, and isn't walking)
        if(ObjectAlive(actor)) {
            var rootNow = (Vector3)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor)->Position;
            ByAddress.MakeRoom(kissMoves, 64, actor);
            kissMoves.TryGetValue(actor, out var move);
            if(move.Frame == renderFrame - 1 && Vector3.Distance(rootNow, move.At) > 0.004f) move.Moved = renderFrame;
            if(move.Frame != renderFrame) { move.At = rootNow; move.Frame = renderFrame; }
            kissMoves[actor] = move;
            // (a mouth's own DPS - a bob knelt to, a lick - is never walked off: moved about while it's going (put right
            // where they kneel), the knees eased out and the lean snapped back once they were gone. Too far off: the DPS
            // lets go of it itself)
            var oralHere = kissLegsPaced || (oralLegs.TryGetValue(actor, out var oralNow) && oralNow.Frame >= renderFrame - 2);
            // (down by hand - the crouch key held as they move (let go of, they're up at once: Crouch.cs): kept down as
            // they go, the wheel taking them up and down)
            var crouchedHere = these != null && crouching.CrouchLevelOf(actor) > 0.001f;
            if(move.Moved > 0 && move.Moved >= renderFrame - 20 && !oralHere && !crouchedHere) {
                if(stance == null) return kissing;
                kissing = false; stance.Held = false; stance.KissedFrame = -100;
            }
        }
        // (GPose, Crouch to reach off: no legs for it - anyone down gets back up; down by hand, the crouch key: left be)
        // (...nor a mouth's own DPS - a bob knelt to, a lick: its legs are the DPS's, there as anywhere)
        if(GposeNoCrouch && crouching.CrouchLevelOf(actor) <= 0.001f && !kissLegsPaced && !(oralLegs.TryGetValue(actor, out var oralHas) && oralHas.Frame >= renderFrame - 2)) {
            if(stance == null) return kissing;
            kissing = false; stance.Held = false; stance.KissedFrame = -100;
        }
        int hara = BoneIndex(body, pose, "n_hara"), back1 = BoneIndex(body, pose, "j_sebo_b"), back2 = BoneIndex(body, pose, "j_sebo_c"),
            neck = BoneIndex(body, pose, "j_kubi"), head = BoneIndex(body, pose, "j_kao");
        Span<int> thigh = stackalloc int[2], knee = stackalloc int[2], ankle = stackalloc int[2], toe = stackalloc int[2];
        for(var side = 0; side < 2; side++) {
            var n = SideName[side];
            thigh[side] = BoneIndex(body, pose, "j_asi_a_" + n); knee[side] = BoneIndex(body, pose, "j_asi_b_" + n);
            ankle[side] = BoneIndex(body, pose, "j_asi_d_" + n); toe[side] = BoneIndex(body, pose, "j_asi_e_" + n);
            if(thigh[side] < 0 || knee[side] < 0 || ankle[side] < 0 || toe[side] < 0 || thigh[side] >= count || knee[side] >= count || ankle[side] >= count || toe[side] >= count) return kissing;   // (no legs to move: the lean alone)
        }
        if(hara < 0 || back1 < 0 || back2 < 0 || neck < 0 || head < 0 || hara >= count) return kissing;

        // the body at rest, side on, at size 1
        var b = new KissSide { Hara = KissFlat(pose, unit, hara), Hip = KissFlat(pose, unit, thigh[0]), Knee = KissFlat(pose, unit, knee[0]), Ankle = KissFlat(pose, unit, ankle[0]) };
        b.S0 = KissFlat(pose, unit, back1) - b.Hara; b.S1 = KissFlat(pose, unit, back2) - KissFlat(pose, unit, back1); b.S2 = KissFlat(pose, unit, neck) - KissFlat(pose, unit, back2); b.S3 = KissFlat(pose, unit, head) - KissFlat(pose, unit, neck);
        b.S4 = new Vector2(lips.Z, lips.Y) / unit;
        if(armsWithin > 0f) {
            // (for a hand: it's the shoulder that's brought within reach, not the lips)
            var shoulder = BoneIndex(body, pose, "j_ude_a_l");
            if(shoulder < 0 || shoulder >= count) return kissing;
            b.S2 = KissFlat(pose, unit, shoulder) - KissFlat(pose, unit, back2);
            b.S3 = b.S4 = Vector2.Zero;
        }
        b.Thigh = Vector2.Distance(b.Hip, b.Knee); b.Shin = Vector2.Distance(b.Knee, b.Ankle);
        b.Aside = MathF.Abs(RestTransform(pose, thigh[0]).At.X) / unit;
        if(b.Thigh < 0.05f || b.Shin < 0.05f || !float.IsFinite(b.Thigh) || !float.IsFinite(b.Shin)) return kissing;

        var dt = Math.Clamp(lastDt, 0.001f, 0.1f);
        if(kissing && float.IsNaN(goal.X)) {
            // (carried on as they are - the legs put there early in the frame, for the arms' sake: HandsLegs)
            if(stance == null) return false;
            stance.KissedFrame = renderFrame;
            stance.Held = false;
        } else if(kissing && these is { } manual) {
            // (down by hand - the crouch key and the wheel: just these legs)
            if(stance == null) kissStances[actor] = stance = new KissStance();
            stance.From = stance.To = manual;
            stance.KissedFrame = renderFrame;
            stance.Held = false;
        } else if(kissing) {
            // which way the spot is (never turned further round than 70 degrees to it); worked out once for a spot
            // (again if it's moved a good way)
            var yawTo = new Vector2(goal.X, goal.Z).LengthSquared() > 0.0025f * unit * unit ? Math.Clamp(MathF.Atan2(goal.X, goal.Z), -1.22f, 1.22f) : 0f;
            var ahead = new Vector3(MathF.Sin(yawTo), 0f, MathF.Cos(yawTo));
            var target = new Vector2(Vector3.Dot(goal, ahead), goal.Y) / unit;
            if(stance == null || !stance.To.Ok || stance.KissedFrame < renderFrame - 2 || Vector2.Distance(stance.To.Spot, target) > 0.06f) {
                var faces = new Vector2(Vector3.Dot(facing, ahead), facing.Y);
                faces = faces.LengthSquared() > 0.04f ? Vector2.Normalize(faces) : Vector2.Zero;
                var found = SideSolve(b, target, faces, MathF.Min(target.X - 0.02f, 0.6f), armsWithin / unit, kissLegsTiptoe && armsWithin <= 0f, lick: kissLegsLick && armsWithin <= 0f);   // (the knees never slid further than 60 cm from where they stand - a lick's 70)
                found.Yaw = yawTo;
                if(!found.Ok || found.Miss > 0.25f) {
                    if(stance == null) return false;   // (out of reach, and no legs of theirs to keep as they are)
                } else {
                    if(stance == null) kissStances[actor] = stance = new KissStance();
                    stance.Before = stance.To;
                    stance.SolvedFrame = renderFrame;
                    stance.From = stance.To = found;
                }
            }
            stance!.KissedFrame = renderFrame;
            stance.Held = false;
        } else {
            // no kiss on: down on the knees, they stay down - till they've walked off
            if(!Root(actor, out var standsAt, out _, out _)) return false;
            if(stance!.KissedFrame >= renderFrame - 1 && stance.To.Kneel && stance.W > 0.5f) { stance.Held = true; stance.At = standsAt; }
            else if(stance.Held && Vector3.Distance(standsAt, stance.At) > 0.05f) stance.Held = false;
        }
        if(stance.DoneFrame == renderFrame) return true;   // (once a frame)
        stance.DoneFrame = renderFrame;
        var slow = stance.To.Kneel;
        // where the legs were drawn last frame against where we left them (Customize+ & co come after us: longer legs go
        // down standing, forward bent - so the feet of a deep squat were drawn off the floor, the knees of a kneel in it)
        legMeasure.Add(actor);
        var drawnLegs = BodyFor(actor).Legs;
        var measuredNow = drawnLegs.Known(renderFrame - 1) && drawnLegs.Has(ankle[0]) && drawnLegs.Has(ankle[1]) && drawnLegs.Has(knee[0]) && drawnLegs.Has(knee[1]);
        float DrawnLower(int bone) => drawnLegs.Up(bone);
        var standKnown = legStandDrop.TryGetValue(actor, out var standDrop);
        // (standing still, as the game has them: how far down the feet are drawn so - what a squat keeps them at. Not
        // known yet: a few frames waited for it, before anything moves)
        var wasUp = stance.W <= 0f;
        if(wasUp && measuredNow) {
            var stood = 0.5f * (DrawnLower(ankle[0]) + DrawnLower(ankle[1]));
            if(float.IsFinite(stood) && MathF.Abs(stood) < 0.3f) {
                ByAddress.MakeRoom(legStandDrop, 64, actor);
                legStandDrop[actor] = standDrop = stood;
                standKnown = true;
            }
        }
        stance.W = Math.Clamp(stance.W + (kissing || stance.Held || crouching.CrouchLevelOf(actor) > 0.001f ? dt : -dt) / (slow ? 0.9f : 0.5f), 0f, 1f);
        if(wasUp && !standKnown && stance.Waited < 8 && stance.W > 0f) { stance.Waited++; stance.W = 0f; return true; }
        if(stance.W <= 0f && !kissing) { kissStances.Remove(actor); return false; }
        kneels = stance.To.Kneel;
        var all = SmoothStep(stance.W);
        var glide = 1f - MathF.Exp(-dt * 3f);   // (how much of the way to where they're wanted the legs go, a frame)
        w = Math.Clamp(w, 0f, 1f);

        if(!Read(pose, hara, out var haraAt, out _)) { stance.HipsToGo = Vector3.Zero; return true; }
        if(!stance.Shown) { stance.YawShown = 0f; stance.HingeShown = 0f; stance.KneelShown = 0f; stance.BowShown = 0f; stance.HaraShown = haraAt; }
        stance.BowShown += ((stance.To.Kneel ? stance.To.Bow : 0f) - stance.BowShown) * glide;
        stance.YawShown += (stance.To.Yaw - stance.YawShown) * glide;
        stance.HingeShown += ((stance.To.Kneel ? MathF.Max(stance.To.Hinge, 0f) : 0f) - stance.HingeShown) * glide;
        stance.KneelShown += ((stance.To.Kneel ? 1f : 0f) - stance.KneelShown) * glide;
        var yaw = stance.YawShown;
        var forward = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
        var left = new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));
        // turned to the spot; down on the knees: the hips tipped forward with the bow (most of the hinge is theirs - it
        // comes back up with the kiss, the legs don't)
        RotateSubtree(body, pose, hara, haraAt, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * all), kissTouched);
        stance.HingeDone = stance.HingeShown > 0.02f && w > 0f ? 0.6f * stance.HingeShown * w * all : 0f;
        if(stance.HingeDone > 0f) RotateSubtree(body, pose, hara, haraAt, Quaternion.CreateFromAxisAngle(left, stance.HingeDone), kissTouched);
        // folded forward (the crouch key, all the way down): over at the hips, the back and the neck curled on a little more -
        // whatever else is going on; the arms go with it (hung straight down, they'd be through the floor)
        armsHang = 1f;
        if(stance.BowShown > 0.005f) {
            var folded = stance.BowShown * all;
            RotateSubtree(body, pose, hara, haraAt, Quaternion.CreateFromAxisAngle(left, folded), kissTouched);
            for(var curl = 0; curl < 3; curl++) {
                var joint = curl == 0 ? back1 : curl == 1 ? back2 : neck;
                if(Read(pose, joint, out var curlAt, out _)) RotateSubtree(body, pose, joint, curlAt, Quaternion.CreateFromAxisAngle(left, folded * (curl == 2 ? 0.12f : 0.15f)), kissTouched);
            }
            armsHang = 1f - Math.Clamp(folded / Crouching.CrouchBowMost, 0f, 1f);
        }

        // the hips: where this way of standing / kneeling has them
        // (down on the knees: the feet off the floor - a heels plugin's lift for the shoes taken back off, the knees on the
        // floor, not as high off it as the heels had them)
        var heelsDrop = stance.To.Kneel ? HeelsLiftModel(actor) : 0f;
        // (down by hand, on the knees: from as low as the deepest squat has the hips - this body's own legs, its heels
        // taken off - sat back on to the heels; not down a head's height the moment the knees touch)
        var sitNow = stance.To.Sit;
        var kneeZ = stance.To.KneeZ;
        if(stance.To.Kneel && stance.To.Straight) {
            var thighNow = SideThigh(b, stance.To.Spread);
            var squatHip = SideStanding(b, Crouching.CrouchSquatDrop, 0f, 0f, out _, true) + (b.Hip - b.Hara);   // (the hip's joint, squatting as deep as it goes)
            // (...as drawn: what's put right on the knees and what was squatting, in it)
            var level = (squatHip.Y - KissKneeUp + (heelsDrop + stance.CompKneel - stance.CompSquat) / unit) / MathF.Max(thighNow, 0.05f);
            var sitFrom = Math.Clamp(MathF.Acos(Math.Clamp(level, -1f, 1f)), 0f, Crouching.CrouchKneelSitMost * MathF.PI / 180f);
            sitNow = sitFrom + (Crouching.CrouchKneelSitMost * MathF.PI / 180f - sitFrom) * Math.Clamp(stance.To.KneelT, 0f, 1f);
            // (risen on the knees: as high as the squat at that level - upright at the most)
            if(stance.To.Rise > 0f) {
                var riseHip = SideStanding(b, Crouching.CrouchSquatDrop * stance.To.Rise / Crouching.CrouchSquat, 0f, 0f, out _, true) + (b.Hip - b.Hara);
                var riseLevel = (riseHip.Y - KissKneeUp + (heelsDrop + stance.CompKneel - stance.CompSquat) / unit) / MathF.Max(thighNow, 0.05f);
                sitNow = MathF.Acos(Math.Clamp(riseLevel, -1f, 1f));
            }
            // (...and the knees as far forward as keeps the hips where the squat had them - not the body moved back as it
            // goes from squatting onto them)
            kneeZ = squatHip.X + thighNow * MathF.Sin(sitNow);
        }
        var hipsTo = stance.To.Kneel ? SideKneeling(b, kneeZ, sitNow, stance.To.Spread) : SideStanding(b, stance.To.Drop, stance.To.Lean, stance.To.Step, out _, stance.To.Straight);
        // (yours, got down by a kiss, a mouth's DPS, a grab - not by hand: how far down that is on the crouch key's own
        // wheel - as low as this, squatting, or sat back as far on the knees: the wheel takes it on from there, not from
        // standing - Crouch.cs)
        if(these == null && SelfActor() is { } wheelMe && wheelMe.Address == actor) {
            float asLevel;
            if(!stance.To.Kneel) asLevel = MathF.Max(stance.To.Drop, 0f) / Crouching.CrouchSquatDrop * Crouching.CrouchSquat;
            else {
                var thighHere = SideThigh(b, stance.To.Spread);
                var lower = b.Hip.Y - (KissKneeUp + thighHere * MathF.Cos(sitNow));
                asLevel = lower / Crouching.CrouchSquatDrop * Crouching.CrouchSquat;
                // (on the knees, higher than the deepest squat: risen on them - they stay on their knees)
                if(asLevel <= Crouching.CrouchSquat) asLevel = Crouching.CrouchRisen + Math.Clamp(Crouching.CrouchSquat - asLevel, 0f, Crouching.CrouchKneelUp);
                else {
                    var squatHipAt = SideStanding(b, Crouching.CrouchSquatDrop, 0f, 0f, out _, true) + (b.Hip - b.Hara);
                    var from = MathF.Acos(Math.Clamp((squatHipAt.Y - KissKneeUp) / MathF.Max(thighHere, 0.05f), -1f, 1f));
                    var most = Crouching.CrouchKneelSitMost * MathF.PI / 180f;
                    asLevel = Crouching.CrouchSquat + Math.Clamp((sitNow - from) / MathF.Max(most - from, 0.01f), 0f, 1f) * (Crouching.CrouchSat - Crouching.CrouchSquat);
                }
            }
            crouching.CrouchLegsAt(float.IsFinite(asLevel) ? (stance.W >= 0.5f ? Math.Clamp(asLevel, 0f, Crouching.CrouchTop) : 0f) : 0f);
        }
        var haraTo = forward * (hipsTo.X * unit) + Vector3.UnitY * (hipsTo.Y * unit - heelsDrop);
        stance.HaraShown += (haraTo - stance.HaraShown) * glide;
        // (...and where they're going: taken as it is till a lick's reach for her has begun - a lick started on legs a kiss
        // left down plans for the hips' whole way too; then glided to as they are: a new way of kneeling worked out
        // mid-lick moves what the lick reaches for no faster than the hips go - HipsToGo)
        stance.HaraTo = haraTo;
        var glideTo = stance.Shown && stance.LickReachFrame >= 0 && stance.LickReach > 0f && stance.LickPlanFrom < renderFrame - 1;
        stance.HaraToShown = glideTo ? stance.HaraToShown + (haraTo - stance.HaraToShown) * glide : haraTo;

        for(var side = 0; side < 2; side++) {
            if(!Read(pose, thigh[side], out var hipNow, out _) || !Read(pose, knee[side], out var kneeNow, out _) || !Read(pose, ankle[side], out var ankleNow, out _) ||
               !Read(pose, toe[side], out var toeNow, out _)) continue;
            var aside = RestTransform(pose, thigh[side]).At.X;   // (how far to its own side this leg is)
            float upper = Vector3.Distance(hipNow, kneeNow), lower = Vector3.Distance(kneeNow, ankleNow);
            var footNow = SafeNormal(toeNow - ankleNow, forward);
            if(!stance.Shown) { stance.KneeShown[side] = kneeNow; stance.AnkleShown[side] = ankleNow; stance.FootShown[side] = footNow; }
            var legs = stance.To;
            Vector3 kneeAt, ankleAt, footAt;
            if(legs.Kneel) {
                // (sat back: the knees a little apart - the other one's feet go between them; licking: spread wide, the
                // feet a little in behind them)
                var apart = legs.Spread > 0f ? MathF.CopySign(legs.Spread * unit, aside) : aside * (1f + 0.5f * Math.Clamp(sitNow / (68f * MathF.PI / 180f), 0f, 1f));
                var inward = legs.Spread > 0f ? 0.2f * apart / unit : 0f;
                kneeAt = left * apart + forward * (kneeZ * unit) + Vector3.UnitY * (KissKneeUp * unit - heelsDrop);
                var flat = MathF.Sqrt(MathF.Max(b.Shin * b.Shin - (KissKneeUp - KissAnkleUp) * (KissKneeUp - KissAnkleUp) - inward * inward, 0f)) * unit;
                ankleAt = kneeAt - forward * flat - left * (inward * unit) + Vector3.UnitY * ((KissAnkleUp - KissKneeUp) * unit);
                footAt = SafeNormal(-forward * 0.11f - Vector3.UnitY * 0.03f, -forward);
            } else {
                // (the foot stays where it stands - stepped in: that much further on; the knee: forward of the line from the hip to it)
                ankleAt = ankleNow + forward * (legs.Step * unit);
                // (on tiptoes: the heel up and a little forward, over the ball of the foot - the toes stay where they stand)
                var heel = legs.Drop < 0f ? -legs.Drop * unit : 0f;
                if(heel > 0f) ankleAt += Vector3.UnitY * heel + forward * (0.3f * heel);
                var hipAt = haraTo + (hipNow - haraAt);
                var toAnkle = ankleAt - hipAt;
                var far = Math.Clamp(toAnkle.Length(), MathF.Abs(upper - lower) + 0.005f, (upper + lower) * 0.999f);
                var bend = MathF.Acos(Math.Clamp((upper * upper + far * far - lower * lower) / (2 * upper * far), -1f, 1f));
                var along = SafeNormal(toAnkle, -Vector3.UnitY);
                var outward = SafeNormal(forward - along * Vector3.Dot(forward, along), forward);
                kneeAt = hipAt + (along * MathF.Cos(bend) + outward * MathF.Sin(bend)) * upper;
                footAt = heel > 0f ? SafeNormal(toeNow - ankleAt, footNow) : footNow;
            }
            stance.KneeShown[side] += (kneeAt - stance.KneeShown[side]) * glide;
            stance.AnkleShown[side] += (ankleAt - stance.AnkleShown[side]) * glide;
            stance.FootShown[side] = SafeNormal(stance.FootShown[side] + (footAt - stance.FootShown[side]) * glide, footAt);
            // (kept for after the hips have gone: where this leg's joints are to be)
            kissLegKnee[side] = Vector3.Lerp(kneeNow, stance.KneeShown[side], all);
            kissLegAnkle[side] = Vector3.Lerp(ankleNow, stance.AnkleShown[side], all);
            kissLegFoot[side] = SafeNormal(Vector3.Lerp(footNow, stance.FootShown[side], all), footNow);
        }
        stance.Shown = true;
        MoveSubtree(body, pose, hara, (stance.HaraShown - haraAt) * all, kissTouched);
        // (how far the hips have still to go: a lick's lean reaches from where they'll be - KissLean)
        stance.HipsToGo = stance.HaraToShown - (haraAt + (stance.HaraShown - haraAt) * all);
        for(var side = 0; side < 2; side++) {
            if(!Read(pose, thigh[side], out var hipNow, out _) || !Read(pose, knee[side], out var kneeNow, out _)) continue;
            var first = FromTo(kneeNow - hipNow, kissLegKnee[side] - hipNow);
            if(float.IsFinite(first.W) && float.IsFinite(first.X)) RotateSubtree(body, pose, thigh[side], hipNow, first, kissTouched);
            if(!Read(pose, knee[side], out var kneeAfter, out _) || !Read(pose, ankle[side], out var ankleAfter, out _)) continue;
            var second = FromTo(ankleAfter - kneeAfter, kissLegAnkle[side] - kneeAfter);
            if(float.IsFinite(second.W) && float.IsFinite(second.X)) RotateSubtree(body, pose, knee[side], kneeAfter, second, kissTouched);
            if(!Read(pose, ankle[side], out var ankleLast, out _) || !Read(pose, toe[side], out var toeLast, out _)) continue;
            var third = FromTo(toeLast - ankleLast, kissLegFoot[side]);
            if(float.IsFinite(third.W) && float.IsFinite(third.X)) RotateSubtree(body, pose, ankle[side], ankleLast, third, kissTouched);
        }
        // put right for how it's drawn: the whole body down (or up) so that, drawn, the feet of a squat are as high as
        // they're drawn standing - and the knees of a kneel on the floor
        if(measuredNow) {
            var kneesLower = 0.5f * (DrawnLower(knee[0]) + DrawnLower(knee[1]));
            var feetLower = 0.5f * (DrawnLower(ankle[0]) + DrawnLower(ankle[1]));
            if(float.IsFinite(kneesLower) && float.IsFinite(feetLower)) {
                if(!stance.To.Kneel && stance.KneelShown < 0.05f) stance.CompSquat = standKnown ? Math.Clamp(feetLower - standDrop, -0.12f, 0.12f) : 0f;
                stance.CompKneel = Math.Clamp(kneesLower, -0.12f, 0.12f);
            }
        }
        var compSquatNow = measuredNow && standKnown && !stance.To.Kneel ? Math.Clamp(0.5f * (DrawnLower(ankle[0]) + DrawnLower(ankle[1])) - standDrop, -0.12f, 0.12f) : stance.CompSquat;
        var comp = compSquatNow + (stance.CompKneel * all - compSquatNow) * Math.Clamp(stance.KneelShown, 0f, 1f);
        if(!float.IsFinite(comp)) comp = 0f;
        stance.CompShown += (comp - stance.CompShown) * MathF.Min(1f, dt / 0.08f);
        if(MathF.Abs(stance.CompShown) > 0.0002f) MoveSubtree(body, pose, hara, new Vector3(0f, -stance.CompShown, 0f), kissTouched);
        return true;
    }

    // (whose legs are posed this frame - measured, as drawn; and how far down each one's feet are drawn standing, model m)
    private readonly HashSet<nint> legMeasure = new();
    private readonly Dictionary<nint, float> legStandDrop = ByAddress.Map<float>();

    private static readonly string[] HandsLegsBack = { "j_sebo_a", "j_sebo_b", "j_sebo_c" };

    // (the arms as they hang, kept so while the legs tip the body under them - else they swing with the hips' lean, and
    // swing back the moment something else has the legs: ArmsNote before, ArmsPutBack after)
    private float armsHang = 1f;   // (how much of that: less, folded forward by hand - KissLegsApply says)
    private readonly Quaternion[] armsWere = new Quaternion[2];
    private readonly bool[] armsHad = new bool[2];

    private unsafe void ArmsNote(Body body, hkaPose* pose, int count) {
        for(var side = 0; side < 2; side++) {
            var upper = BoneIndex(body, pose, "j_ude_a_" + SideName[side]);
            armsHad[side] = upper >= 0 && upper < count && Read(pose, upper, out _, out armsWere[side]);
        }
    }

    private unsafe void ArmsPutBack(Body body, hkaPose* pose, int count, HandHold?[]? holds) {
        ArmsPutBackNow(body, pose, count, holds);
        armsHang = 1f;
    }

    private unsafe void ArmsPutBackNow(Body body, hkaPose* pose, int count, HandHold?[]? holds) {
        for(var side = 0; side < 2; side++) {
            if(!armsHad[side] || (holds != null && side < holds.Length && holds[side] is { Releasing: false })) continue;
            var upper = BoneIndex(body, pose, "j_ude_a_" + SideName[side]);
            if(upper < 0 || upper >= count || !Read(pose, upper, out var at, out var now)) continue;
            var back = Quaternion.Normalize(armsWere[side] * Quaternion.Inverse(now));
            if(armsHang < 0.999f) back = Quaternion.Slerp(Quaternion.Identity, back.W < 0 ? Quaternion.Negate(back) : back, MathF.Max(armsHang, 0f));
            if(float.IsFinite(back.W) && float.IsFinite(back.X) && MathF.Abs(back.W) < 0.999999f) RotateSubtree(body, pose, upper, at, back, kissTouched);
        }
    }

    private readonly Dictionary<nint, int> handsBowFrame = ByAddress.Map<int>();   // (the frame each one's bow was last seen to)

    /// <summary>Whoever's bow nobody saw to this frame (their hands not posed any more - let go, and done): let out here.</summary>
    private unsafe void HandsBowsLeft() {
        if(handsBowLast.Count == 0) { if(handsBowFrame.Count > 0) handsBowFrame.Clear(); return; }
        kissScratch.Clear();
        foreach(var who in handsBowLast.Keys) if(!handsBowFrame.TryGetValue(who, out var seen) || seen != renderFrame) kissScratch.Add(who);
        foreach(var who in kissScratch) {
            hkaPose* pose = ObjectAlive(who) ? Pose(who, out _) : null;
            if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) { handsBowLast.Remove(who); handsBow.Remove(who); handsBowFrame.Remove(who); continue; }
            var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
            if(count <= 0 || count > 4096) continue;
            HandsBowOut(who, HandBody(who), pose, count);
        }
    }

    private readonly Dictionary<nint, (Vector3 Goal, float Within, int Shoulder, float All)> handsBowLast = ByAddress.Map<(Vector3 Goal, float Within, int Shoulder, float All)>();   // (what each one last bowed to - let out by, once the hands have let go)

    /// <summary>The hands have let go: the bow to what they held let out over a moment (not gone in a frame - the back
    /// and the arms with it), the legs kept as they are meanwhile.</summary>
    private unsafe void HandsBowOut(nint actor, Body body, hkaPose* pose, int count) {
        if(!handsBowLast.TryGetValue(actor, out var last)) return;
        if(handsBowFrame.TryGetValue(actor, out var seenIn) && seenIn == renderFrame) return;   // (once a frame)
        handsBowFrame[actor] = renderFrame;
        var bow = (handsBow.TryGetValue(actor, out var had) ? had : 1f) - Math.Clamp(lastDt, 0.001f, 0.1f) / 0.45f;
        var unit = KissUnit(body, pose, count);
        if(bow <= 0f || unit <= 0f || kissWeight.ContainsKey(actor)) { handsBowLast.Remove(actor); handsBow.Remove(actor); return; }
        handsBow[actor] = bow;
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            kissBefore[i] = StartOf(body, i, *bone);
        }
        kissTouched.Clear();
        ArmsNote(body, pose, count);
        // (the head: held up as it was while the hands held - let down to how the legs alone leave it, with the bow)
        var head = BoneIndex(body, pose, "j_kao");
        Quaternion? headWas = head >= 0 && head < count && Read(pose, head, out _, out var headTurn) ? headTurn : null;
        if(kissStances.ContainsKey(actor)) KissLegsApply(actor, body, pose, count, unit, Vector3.Zero, default, Vector3.Zero, 0f, false, out _);
        HandsBack(body, pose, count, last.Goal, last.Within, last.Shoulder, last.All * SmoothStep(bow), headWas, SmoothStep(bow));
        ArmsPutBack(body, pose, count, null);
        if(kissTouched.Count > 0) KissDone(actor, body, pose, count);
    }

    private readonly Dictionary<nint, float> handsBow = ByAddress.Map<float>();   // (how much of the bow to a grab each one's got: let out for a kiss, back after)

    /// <summary>The back bent only as far as it takes to get the shoulder within reach of what the hands hold (each
    /// joint a share, none past 30 degrees - <paramref name="all"/> of that), and the head held most of the way up.</summary>
    private unsafe void HandsBack(Body body, hkaPose* pose, int count, Vector3 goal, float within, int shoulderOf, float all, Quaternion? headBefore, float headUp = 1f) {
        var head = BoneIndex(body, pose, "j_kao");
        var headWas = Quaternion.Identity;
        var hasHead = head >= 0 && head < count;
        if(hasHead && headBefore is { } given) headWas = given;
        else if(hasHead) hasHead = Read(pose, head, out _, out headWas);
        if(all > 0.001f && shoulderOf >= 0) {
            Span<float> used = stackalloc float[3];
            for(var pass = 0; pass < 4; pass++)
                for(var j = 0; j < HandsLegsBack.Length; j++) {
                    var joint = BoneIndex(body, pose, HandsLegsBack[j]);
                    if(joint < 0 || joint >= count || !Read(pose, joint, out var pivot, out _) || !Read(pose, shoulderOf, out var shoulderNow, out _)) continue;
                    var far = Vector3.Distance(shoulderNow, goal);
                    if(far <= within) { pass = 4; break; }
                    Vector3 a = shoulderNow - pivot, c = goal + (shoulderNow - goal) / far * within - pivot;
                    if(a.LengthSquared() < 1e-8f || c.LengthSquared() < 1e-8f) continue;
                    var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(c)), -1f, 1f));
                    var step = MathF.Min(angle * (pass < 3 ? 0.4f : 1f), 30f * MathF.PI / 180f * all - used[j]);
                    if(!(step > 0.0005f) || !float.IsFinite(angle) || angle < 1e-5f) continue;
                    var turn = Quaternion.Slerp(Quaternion.Identity, FromTo(a, c), step / angle);
                    if(!float.IsFinite(turn.W) || !float.IsFinite(turn.X)) continue;
                    RotateSubtree(body, pose, joint, pivot, turn, kissTouched);
                    used[j] += step;
                }
        }
        if(hasHead && kissTouched.Count > 0 && Read(pose, head, out var headAt, out var headNow)) {
            var back = Quaternion.Normalize(headWas * Quaternion.Inverse(headNow));
            var angle = 2f * MathF.Acos(Math.Clamp(MathF.Abs(back.W), 0f, 1f));
            if(angle > 0.02f && float.IsFinite(angle)) {
                // (three quarters of the way back up - never by more than 55 degrees: a neck only goes so far)
                var turn = Quaternion.Slerp(Quaternion.Identity, back.W < 0 ? Quaternion.Negate(back) : back, MathF.Min(0.75f, 55f * MathF.PI / 180f / angle) * Math.Clamp(headUp, 0f, 1f));
                if(float.IsFinite(turn.W) && float.IsFinite(turn.X)) RotateSubtree(body, pose, head, headAt, turn, kissTouched);
            }
        }
    }

    /// <summary>Where the skin point a hand's on is now, as it's drawn - not known: where it was taken hold of.</summary>
    private unsafe Vector3 HoldSpotNow(HandHold hold) {
        if(hold.ClickedVertex >= 0 && hold.ClickedCloud is { Done: true } on && hold.ClickedVertex < on.Vertices.Count) {
            var theirPose = Pose(hold.Actor, out _);
            if(theirPose != null && theirPose->ModelInSync != 0 && Root(hold.Actor, out var theirAt, out var theirTurn, out var theirScale) &&
               skinNow.SkinPointNow(BodyFor(hold.Actor), theirPose, on, on.Vertices[hold.ClickedVertex], out var skinAt, out _))
                return theirAt + Vector3.Transform(skinAt * theirScale, theirTurn);
        }
        return hold.SurfaceWorld;
    }

    /// <summary>Someone's hands on what they hold: if that's out of the arms' reach as they stand (low down, too far
    /// off), their legs take them to it - and their back bends the rest - before the arms are posed. Down on the knees,
    /// they stay down after, as after a kiss.</summary>
    private unsafe void HandsLegs(nint actor, Body body, hkaPose* pose, HandHold?[] hands, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale) {
        using var timing = Time("hands: legs");
        if(pose->Skeleton == null || carryPosed.Contains(actor) || carryCarriers.Contains(actor)) return;
        // (whether they crouch and kneel to a grab: each one's own setting - yours here, a pair's as they sent it)
        // (...an actor of yours, anyone posed in GPose: as their settings have it - yours, till they've their own)
        var crouches = SelfActor() is { } me && me.Address == actor ? config.GrabCrouchOn : RemoteFor(actor) is { } pair ? pair.GrabCrouch
            : (IsActor(actor) || Client.IsGPosing) && SettingsFor(actor).GrabCrouchOn;
        if(crouching.CrouchLevelOf(actor) > 0.001f || Seated(actor) || GposeNoCrouch) crouches = false;   // (down by hand - the crouch key: the legs are where the wheel has them, nothing worked out for a grab)
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        var neck = BoneIndex(body, pose, "j_kubi");
        if(count <= 0 || count > 4096 || neck < 0 || neck >= count || !Read(pose, neck, out var neckAt, out _)) return;
        var toModel = Quaternion.Inverse(rootTurn);
        var sum = Vector3.Zero;
        var held = 0;
        var need = false;
        var armLong = 0f;
        int reachSide = -1, firstSide = -1;   // (the shoulder of the hand that can't reach - else of the first that holds)
        var rootScaleless = KissUnit(body, pose, count);
        if(rootScaleless <= 0f) return;
        for(var side = 0; side < 2; side++) {
            var hold = hands[side];
            if(hold == null || hold.Leash || hold.Slap || hold.Releasing || hold.DpsRest || hold.Actor == 0 || hold.Actor == actor || hold.SurfaceWorld == Vector3.Zero) continue;   // (resting on them in a DPS: never worth leaving it for)
            if(hold.Zone >= 0 && hold.Zone < ZoneDef.All.Length && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand) continue;   // (a hand held - walking hand in hand: not something to crouch to)
            var s = SideName[side];
            int upper = BoneIndex(body, pose, "j_ude_a_" + s), fore = BoneIndex(body, pose, "j_ude_b_" + s), hand = BoneIndex(body, pose, "j_te_" + s);
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) continue;
            // (where the hand's wanted: the skin point it's on - slid over the body, that's where it's been slid to - as it's drawn now)
            var spotWorld = HoldSpotNow(hold);
            var spot = Vector3.Transform(spotWorld - rootAt, toModel) / rootScale;
            if(!float.IsFinite(spot.X) || !float.IsFinite(spot.Y) || !float.IsFinite(spot.Z)) continue;
            var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
            arm += 0.07f * rootScaleless;   // (to the middle of the palm)
            if(Vector3.Distance(shoulder, spot) > 0.9f * arm) { need = true; if(reachSide < 0) reachSide = upper; }
            if(firstSide < 0) firstSide = upper;
            armLong = MathF.Max(armLong, arm);
            sum += spot;
            held++;
        }
        kissStances.TryGetValue(actor, out var stance);
        if(!crouches) need = false;   // (off: nobody's taken down to a grab - legs that are down already (a kiss) are still put there first, below)
        if(held == 0) { HandsBowOut(actor, body, pose, count); return; }
        if(!need && stance == null) { handsBowLast.Remove(actor); return; }
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return;
        // kissing too: the legs are the kiss's - put where it has them now, before the arms are posed (so the hands land
        // from the body as it'll be), and nothing more asked of them here (licking, bobbing: theirs - Oral.cs, later in
        // the frame, so last frame's)
        var oralOn = oralLegs.TryGetValue(actor, out var oral) && oral.Frame >= renderFrame - 1;
        if(stance != null && stance.KissedFrame >= renderFrame - 1 && (kissWeight.ContainsKey(actor) || oralOn || (kissLegTargets.TryGetValue(actor, out var kissedOn) && kissedOn >= renderFrame - 1))) {
            kissBefore.Clear();
            for(var i = 0; i < count; i++) {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) return;
                kissBefore[i] = StartOf(body, i, *bone);
            }
            kissTouched.Clear();
            ArmsNote(body, pose, count);
            var kissHead = BoneIndex(body, pose, "j_kao");
            Quaternion? kissHeadWas = kissHead >= 0 && kissHead < count && Read(pose, kissHead, out _, out var kissHeadTurn) ? kissHeadTurn : null;
            // (as far into it as the kiss or the bob / lick is - the hips' tip eased out with it; the one kissed, knelt by the
            // kiss: not known here, all of it)
            var legsW = kissWeight.TryGetValue(actor, out var kissing) ? SmoothStep(Math.Clamp(kissing, 0f, 1f)) : oralOn ? oral.W : 1f;
            KissLegsApply(actor, body, pose, count, unit, Vector3.Zero, new Vector3(float.NaN), Vector3.Zero, legsW, true, out _);
            // (the bow to what the hands hold: let out as the kiss takes the body over - not dropped at once, and not
            // snapped back to once the kiss is done: HandsBack)
            // (as much of it as the kiss isn't on: going as the lips go in, coming back as they come away)
            var bowTo = 1f - Math.Clamp(MathF.Max(kissWeight.TryGetValue(actor, out var kissed) ? kissed : 0f, oralOn ? oral.W : 0f), 0f, 1f);
            var bowed = handsBow.TryGetValue(actor, out var bowHad) ? bowHad : 1f;
            var bowStep = Math.Clamp(lastDt, 0.001f, 0.1f) / 0.3f;
            var out_ = handsBow[actor] = bowed + Math.Clamp(bowTo - bowed, -bowStep, bowStep);
            var bowGoal = sum / held;
            var bowUp = (reachSide >= 0 ? reachSide : firstSide) is var bowShoulder and >= 0 && Read(pose, bowShoulder, out var bowShoulderAt, out _) && bowGoal.Y > bowShoulderAt.Y;
            if(crouches && out_ > 0f && held > 0 && !bowUp) {
                HandsBack(body, pose, count, sum / held, 0.9f * armLong, reachSide >= 0 ? reachSide : firstSide, SmoothStep(out_), kissHeadWas, SmoothStep(out_));   // (the head held up, too: only as much as the kiss isn't on)
                // (noted: the kiss over and the hands asking for no bow of their own, it's let out from here - not dropped
                // in a frame, the head snapping round with it)
                ByAddress.MakeRoom(handsBowLast, 64, actor);
                handsBowLast[actor] = (sum / held, 0.9f * armLong, reachSide >= 0 ? reachSide : firstSide, 1f);
            }
            ArmsPutBack(body, pose, count, null);
            handsBowFrame[actor] = renderFrame;
            if(kissTouched.Count > 0) KissDone(actor, body, pose, count);
            return;
        }
        if(!crouches) {
            // (off: nothing's asked of the legs for a grab - down on the knees still from a kiss, they're put there as they
            // are, here, before the arms)
            if(stance == null) return;
            kissBefore.Clear();
            for(var i = 0; i < count; i++) {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) return;
                kissBefore[i] = StartOf(body, i, *bone);
            }
            kissTouched.Clear();
            ArmsNote(body, pose, count);
            KissLegsApply(actor, body, pose, count, unit, Vector3.Zero, default, Vector3.Zero, 0f, false, out _);
            ArmsPutBack(body, pose, count, null);
            if(kissTouched.Count > 0) KissDone(actor, body, pose, count);
            return;
        }
        // (the shoulder brought to within nine tenths of an arm of it - and no nearer)
        var goal = sum / held;
        var within = 0.9f * armLong;
        var shoulderOf = reachSide >= 0 ? reachSide : firstSide;
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            kissBefore[i] = StartOf(body, i, *bone);
        }
        kissTouched.Clear();
        // (the head: not hung down with the back - held up most of the way to how it was)
        var head = BoneIndex(body, pose, "j_kao");
        var headWas = Quaternion.Identity;
        var hasHead = head >= 0 && head < count && Read(pose, head, out _, out headWas);
        var asked = need || (stance != null && stance.To.Kneel);
        // (after a kiss: bowed to the hands again little by little - half a second of it)
        ByAddress.MakeRoom(handsBow, 64, actor);
        var bowBefore = handsBow.TryGetValue(actor, out var bowSeen) ? bowSeen : 1f;
        var bow = handsBow[actor] = MathF.Min(1f, (handsBow.TryGetValue(actor, out var bowWas) ? bowWas : 1f) + Math.Clamp(lastDt, 0.001f, 0.1f) / 0.5f);
        ArmsNote(body, pose, count);
        // (out of reach up high - above the shoulder: not a crouch or a bow, up on the toes - as far as that goes)
        var shoulderNow = Vector3.Zero;
        var high = shoulderOf >= 0 && Read(pose, shoulderOf, out shoulderNow, out _) && goal.Y > shoulderNow.Y;
        KissLegs? onToes = high && need ? new KissLegs { Ok = true, Drop = -Math.Clamp((Vector3.Distance(shoulderNow, goal) - within) / unit, 0f, KissTiptoe) } : null;
        var legsOn = KissLegsApply(actor, body, pose, count, unit, Vector3.Zero, goal, Vector3.Zero, 1f, asked, out _, within, onToes);
        if(legsOn && asked && !high && kissStances.TryGetValue(actor, out stance)) {
            var bent = SmoothStep(Math.Clamp(stance.W, 0f, 1f));
            // (the head held up with the bow as it comes back, not all at once: after a kiss it had none of it - straight
            // up in a frame, it snapped round)
            HandsBack(body, pose, count, goal, within, shoulderOf, bent * SmoothStep(bow), hasHead ? headWas : null, SmoothStep(bow));
            ByAddress.MakeRoom(handsBowLast, 64, actor);
            handsBowLast[actor] = (goal, within, shoulderOf, bent);
            handsBowFrame[actor] = renderFrame;
        }
        else if(handsBowLast.TryGetValue(actor, out var letOut) && bowBefore > 0f) {
            // (no bow asked for now - but some still on from before (a kiss): let out over a moment)
            var less = bowBefore - Math.Clamp(lastDt, 0.001f, 0.1f) / 0.45f;
            if(less <= 0f) { handsBowLast.Remove(actor); handsBow.Remove(actor); }
            else {
                handsBow[actor] = less;
                HandsBack(body, pose, count, letOut.Goal, letOut.Within, letOut.Shoulder, letOut.All * SmoothStep(less), hasHead ? headWas : null, SmoothStep(less));
                handsBowFrame[actor] = renderFrame;
            }
        }
        else handsBowLast.Remove(actor);
        ArmsPutBack(body, pose, count, null);
        if(kissTouched.Count > 0) KissDone(actor, body, pose, count);
    }

    private readonly Vector3[] kissLegKnee = new Vector3[2], kissLegAnkle = new Vector3[2], kissLegFoot = new Vector3[2];

    /// <summary>Turned off: nobody's held down any more, they get up for as long as the bones are still posed (Frame.cs: then it's over for all of them).
    /// Logged out: over at once.</summary>
    private void KissStancesLetGo(LeftWhy why) {
        if(why == LeftWhy.LoggedOut) KissStancesOver();
        foreach(var stance in kissStances.Values) { stance.Held = false; stance.KissedFrame = -100; }
    }

    /// <summary>Everybody's legs are the game's: one kept on would be down again, or snap up from there, the next time bones are posed.</summary>
    private void KissStancesOver() => kissStances.Clear();

    /// <summary>No kiss on: whoever's still down on their knees from one, kept there (and got up once they walk off).</summary>
    private unsafe void KissStancesHold() {
        if(kissStances.Count == 0) return;
        kissScratch.Clear();
        foreach(var who in kissStances.Keys) kissScratch.Add(who);
        foreach(var who in kissScratch) KissStanceHoldOne(who);
    }

    /// <summary>One's legs kept where a kiss, a lick or a bob knelt them - once a frame (also early: before someone's mouth
    /// measures its way to them, Oral.cs).</summary>
    private unsafe void KissStanceHoldOne(nint who) {
        {
            if(!kissStances.TryGetValue(who, out var stance)) return;
            if(stance.DoneFrame == renderFrame) return;   // (kissing: done with the kiss)
            if(!ObjectAlive(who) || carryPosed.Contains(who) || carryCarriers.Contains(who)) { kissStances.Remove(who); return; }
            var pose = Pose(who, out _);
            if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
            var body = HandBody(who);
            var head = BoneIndex(body, pose, "j_kao");
            var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
            if(head < 0 || count <= 0 || count > 4096 || head >= count) return;
            var unit = KissUnit(body, pose, count);
            if(unit <= 0f) return;
            kissBefore.Clear();
            var whole = true;
            for(var i = 0; i < count; i++) {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) { whole = false; break; }
                kissBefore[i] = StartOf(body, i, *bone);
            }
            if(!whole) return;
            kissTouched.Clear();
            var restHead = RestTransform(pose, head).Turn;
            ArmsNote(body, pose, count);
            KissLegsApply(who, body, pose, count, unit, KissLipsOf(who, pose, head, restHead, unit), default, default, 0f, false, out _);
            ArmsPutBack(body, pose, count, SelfActor() is { } mine && mine.Address == who ? hands : RemoteFor(who)?.Hands);
            if(kissTouched.Count > 0) KissDone(who, body, pose, count);
        }
    }

    // ---- legs down by hand (Crouch.cs)

    /// <summary>Somebody's legs put as far down as the wheel, a pair or their panel has them.</summary>
    /// <param name="fromStart">(Before the hands) every bone put back as the game had it first - a pose the
    /// game didn't pose again (paused GPose) is last frame's crouch and hands, else, and the hands would start from those.</param>
    private unsafe void LegsByHand(nint who, float level, bool fromStart) {
        if(carryPosed.Contains(who) || carryCarriers.Contains(who)) return;
        if(kissStances.TryGetValue(who, out var stance) && stance.DoneFrame == renderFrame) {   // (theirs to change, below: not asked of the scene)
            // (the legs were put where they are already this frame - under a kiss, a grab: where the wheel has them, for the next)
            if(level > 0.001f) { stance.From = stance.To = Crouching.CrouchLegs(level); stance.KissedFrame = renderFrame; stance.Held = false; }
            return;
        }
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(who);
        var head = BoneIndex(body, pose, "j_kao");
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(head < 0 || count <= 0 || count > 4096 || head >= count) return;
        var unit = KissUnit(body, pose, count);
        if(unit <= 0f) return;
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            kissBefore[i] = StartOf(body, i, *bone);
        }
        if(fromStart)
            for(var i = 0; i < count; i++) {
                var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null) *bone = kissBefore[i];
            }
        kissTouched.Clear();
        ArmsNote(body, pose, count);
        // (debug logging on: your left leg - as the game had it, as wanted, as left - written down now and then)
        var crouchLog = LoggingOn && level > 0.001f && SelfActor() is { } meLogging && meLogging.Address == who && clock.Elapsed.TotalSeconds - crouchLoggedAt > 1.0;
        Vector3 ankleGame = default, toeGame = default;
        if(crouchLog) { Read(pose, BoneIndex(body, pose, "j_asi_d_l"), out ankleGame, out _); Read(pose, BoneIndex(body, pose, "j_asi_e_l"), out toeGame, out _); }
        KissLegsApply(who, body, pose, count, unit, KissLipsOf(who, pose, head, RestTransform(pose, head).Turn, unit), default, default, 0f, true, out _, these: Crouching.CrouchLegs(level));
        LegsShifted(who, body, pose, level);
        if(crouchLog) { crouchLoggedAt = clock.Elapsed.TotalSeconds; CrouchLog(who, body, pose, level, ankleGame, toeGame); }
        ArmsPutBack(body, pose, count, SelfActor() is { } mine && mine.Address == who ? hands : RemoteFor(who)?.Hands);
        if(kissTouched.Count > 0) KissDone(who, body, pose, count);
        if(fromStart) LegsPosed(who);
    }

    /// <summary>(Before the hands) their legs are put: told with which bones that moved - the hands start from those as they are now.</summary>
    private void LegsPosed(nint who, bool more = false) => crouching.NoteCrouchPosed(who, BodyFor(who).KissPosedFrame == renderFrame ? kissTouched : null, more);

    private unsafe void LegsShifted(nint who, Body body, hkaPose* pose, float level) {
        if(level <= 0.001f) { crouching.CrouchNotShifted(who); return; }
        Span<hkQsTransformf> befores = stackalloc hkQsTransformf[Crouching.CrouchShiftBones.Length], afters = stackalloc hkQsTransformf[Crouching.CrouchShiftBones.Length];
        for(var k = 0; k < Crouching.CrouchShiftBones.Length; k++) {
            var index = BoneIndex(body, pose, Crouching.CrouchShiftBones[k]);
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || !kissBefore.TryGetValue(index, out var before)) { crouching.CrouchNotShifted(who); return; }
            befores[k] = before;
            afters[k] = *bone;
        }
        crouching.CrouchShifted(who, befores, afters);
    }

    private double crouchLoggedAt;

    /// <summary>(Debug logging on) your left leg crouched: where the game had the ankle and the toes, where the legs wanted
    /// the knee and the ankle, where they ended up - and, last frame, where they were left against where they were drawn
    /// (Customize+ & co after us). Model space, mm.</summary>
    private unsafe void CrouchLog(nint who, Body body, hkaPose* pose, float level, Vector3 ankleGame, Vector3 toeGame) {
        int hip = BoneIndex(body, pose, "j_asi_a_l"), knee = BoneIndex(body, pose, "j_asi_b_l"), ankle = BoneIndex(body, pose, "j_asi_d_l"), toe = BoneIndex(body, pose, "j_asi_e_l");
        if(!Read(pose, hip, out var hipAt, out _) || !Read(pose, knee, out var kneeAt, out _) || !Read(pose, ankle, out var ankleAt, out _) || !Read(pose, toe, out var toeAt, out _)) return;
        var legs = Crouching.CrouchLegs(level);
        var line = new System.Text.StringBuilder(FormattableString.Invariant($"level {level:0.00} {(legs.Kneel ? "on the knees" : "squatting")} (drop {legs.Drop:0.000}), heels lift {HeelsLiftModel(who) * 1000f:0} mm"));
        if(scene.Stances.Of(who) is { } st)
            line.Append(FormattableString.Invariant($", put right for how it's drawn: down {st.CompShown * 1000f:0.0} mm (squat {st.CompSquat * 1000f:0.0}, knees {st.CompKneel * 1000f:0.0}; standing the feet are drawn {(legStandDrop.TryGetValue(who, out var sd) ? sd * 1000f : float.NaN):0.0})"));
        line.Append(" | left leg: hip ").Append(Mm(hipAt)).Append(" knee ").Append(Mm(kneeAt)).Append(" (wanted ").Append(Mm(kissLegKnee[0])).Append(')')
            .Append(" ankle ").Append(Mm(ankleAt)).Append(" (wanted ").Append(Mm(kissLegAnkle[0])).Append(", the game's ").Append(Mm(ankleGame)).Append(')')
            .Append(" toes ").Append(Mm(toeAt)).Append(" (the game's ").Append(Mm(toeGame)).Append(')');
        var measured = BodyFor(who).Legs;
        if(measured.Has(ankle) && measured.Has(toe) && measured.Has(knee)) {
            line.Append(" | last frame, left by us -> drawn: ankle ").Append(Mm(measured.LeftAt(ankle))).Append(" -> ").Append(Mm(measured.DrawnAt(ankle)))
                .Append(", toes ").Append(Mm(measured.LeftAt(toe))).Append(" -> ").Append(Mm(measured.DrawnAt(toe)))
                .Append(", knee ").Append(Mm(measured.LeftAt(knee))).Append(" -> ").Append(Mm(measured.DrawnAt(knee)));
        }
        else line.Append(" | as drawn: not measured yet");
        Log.Trace("crouch", line.ToString());
    }

    // (a heels plugin's lift taken off a body on its knees - only as much as shoes lift one: more is someone put up on
    // something on purpose (SimpleHeels' own offset onto a bed, a ledge) - left as it is)
    private const float HeelsDropMost = 0.2f;

    /// <summary>How high a body's drawn above where it stands, in its own (model) size - a heels plugin's lift for its shoes;
    /// none while you're lined up for a DPS or swimming (that's what's moved you), none past HeelsDropMost.</summary>
    private unsafe float HeelsLiftModel(nint actor) {
        if(actor == 0 || !Root(actor, out _, out _, out var scale)) return 0f;
        var obj = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor;
        if(obj->DrawObject == null) return 0f;
        if(SelfActor() is { } me && me.Address == actor && (SelfSwim() != 0 || lineUp != null || linedUpFor != null)) return 0f;
        var lift = obj->DrawObject->Object.Position.Y - obj->Position.Y;
        if(!float.IsFinite(lift) || lift <= 0.002f || lift > HeelsDropMost) return 0f;
        return lift / MathF.Max(scale.Y, 0.05f);
    }

    /// <summary>Sat down - on the ground or a chair (the game's sitting): their legs stay as they are - nothing crouches or
    /// kneels for a kiss or a grab; the back and the head still turn to it.</summary>
    internal static unsafe bool Seated(nint actor) =>
        actor != 0 && ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->Mode == FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.InPositionLoop;
}
