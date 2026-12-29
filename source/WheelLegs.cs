using System;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

/// <summary>Legs down by the crouch key's wheel: the hips, the knees and the feet all glide at once to where that level has them, and back up the same way.</summary>
/// <param name="from">Where something else's legs were last left (a kiss's kneel, a grab's): on from there. Null: from the animation.</param>
/// <param name="before">...and how far on to its knees that was, 0 to 1.</param>
internal sealed class WheelLegs(WheelLegs.Joints? from, float before) {
    /// <summary>One leg in the body's own axes: its joints, and which way the foot points.</summary>
    internal readonly record struct Leg(Vector3 Knee, Vector3 Ankle, Vector3 Toes) {
        internal static Leg Along(in Leg a, in Leg b, float share) => new(Vector3.Lerp(a.Knee, b.Knee, share), Vector3.Lerp(a.Ankle, b.Ankle, share), SafeNormal(Vector3.Lerp(a.Toes, b.Toes, share), b.Toes));
    }

    internal readonly record struct Joints(Vector3 Hips, Leg Left, Leg Right) {
        internal static Joints Along(in Joints a, in Joints b, float share) => new(Vector3.Lerp(a.Hips, b.Hips, share), Leg.Along(a.Left, b.Left, share), Leg.Along(a.Right, b.Right, share));
    }

    /// <summary>The body at rest from the side, at size 1: x ahead, y up. Aside: how far out a hip joint is, Foot: from the ankle to the toes.</summary>
    internal readonly record struct Rest(Vector2 Hips, Vector2 Hip, Vector2 Ankle, float Thigh, float Shin, float Aside, float Foot) {
        internal bool Known => Thigh > .05f && Shin > .05f && float.IsFinite(Thigh + Shin + Aside + Foot + Hip.LengthSquared() + Hips.LengthSquared());
    }

    /// <summary>This frame's body.</summary>
    /// <param name="Now">As the animation has it. HipLeft, HipRight: its hip joints.</param>
    /// <param name="Ground">How high the floor is: below 0 by a heel plugin's lift.</param>
    /// <param name="KneesBelow">How much lower a kneel's knees are drawn than a squat's feet.</param>
    /// <param name="Tip">How far over the hips are, folded forward: radians.</param>
    /// <param name="Deep">The deepest squat: how far down, at size 1.</param>
    /// <param name="SitMost">Sat on the heels: how far back the thighs lean, radians.</param>
    internal readonly record struct Body(Joints Now, Vector3 HipLeft, Vector3 HipRight, Rest Rest, Vector3 Ahead, float Unit, float Ground, float KneesBelow, float Tip, float Deep, float SitMost);

    private const float AnkleUp = .045f, ToesUp = .015f;            // (an ankle joint above the floor its foot lies on, the toes' joint at the least)
    private const float ShinMost = 50f * MathF.PI / 180f;           // (squatting: the shins lean ahead at most this far, the soles stay flat)
    private Joints? shown;
    private float knelt, sat;

    /// <summary>How much of the weight is on the knees, 0 to 1: the hips are level over both by that.</summary>
    internal float OnKnees => MathF.Max(knelt, before);
    /// <summary>Up again, as good as: the rest of the way is the animation's.</summary>
    internal bool Up { get; private set; }
    /// <summary>Where the hips are going.</summary>
    internal Vector3 HipsTo { get; private set; }

    /// <summary>A frame on. The feet of a squat stay where they stand: gliding there and back, they'd dip through the floor.</summary>
    /// <param name="glide">How much of what's left of the way they go.</param>
    /// <param name="weight">How far into it, from as the animation has them.</param>
    internal Joints Step(in Body body, in KissLegs legs, float glide, float weight) {
        // (left off somewhere between the animation and there: as far out as puts them just there at this weight)
        shown ??= from is { } left ? Joints.Along(body.Now, left, 1 / MathF.Max(weight, .05f)) : body.Now;
        HipsTo = HipsAt(body, legs, out var sit);
        sat = knelt == 0 ? sit : float.Lerp(sat, sit, glide);
        var hips = Vector3.Lerp(shown.Value.Hips, HipsTo, glide);
        // (down on them, the knees keep to the floor as the hips go up and down over them: gliding after them, they'd go through it)
        knelt = float.Lerp(knelt, legs.Kneel ? 1 : 0, glide);
        var on = SmoothStep(Math.Clamp((knelt - .9f) / .09f, 0, 1));
        var to = legs.Kneel ? Knelt(body, Vector3.Lerp(HipsTo, hips, on), sat) : new(hips, Bent(body, body.Now.Left, body.HipLeft, HipsTo), Bent(body, body.Now.Right, body.HipRight, HipsTo));
        shown = Joints.Along(shown.Value, to, float.Lerp(glide, 1, legs.Kneel ? on : 0)) with { Hips = hips };
        before *= 1 - glide;
        Up = legs is { Kneel: false, Drop: 0 } && Vector3.Distance(hips, HipsTo) < .006f * body.Unit;
        var gone = Joints.Along(body.Now, shown.Value, weight);
        return gone with { Left = Rolled(body, body.Now.Left, gone.Left), Right = Rolled(body, body.Now.Right, gone.Right) };
    }

    /// <summary>A foot on its way over to lie on its back: the heel comes up as far as keeps the toes out of the floor.</summary>
    private static Leg Rolled(in Body body, in Leg now, in Leg leg) {
        var length = body.Rest.Foot * body.Unit;
        var floor = MathF.Min(body.Ground + ToesUp * body.Unit, now.Ankle.Y + now.Toes.Y * length);
        return leg with { Ankle = leg.Ankle with { Y = MathF.Max(leg.Ankle.Y, floor - leg.Toes.Y * length) } };
    }

    /// <param name="sit">On the knees: how far back the thighs lean, radians.</param>
    private static Vector3 HipsAt(in Body body, in KissLegs legs, out float sit) {
        var rest = body.Rest;
        var off = rest.Hip - rest.Hips;
        sit = 0;
        if(!legs.Kneel) return At(body, SquatHip(rest, legs.Drop) - off);
        // (on to the knees from as low as the deepest squat has the hips, as drawn, and sat back on to the heels from there, over the same spot)
        var deep = SquatHip(rest, body.Deep);
        var from = legs.Rise > 0 ? SquatHip(rest, body.Deep * legs.Rise) : deep;
        sit = BodyReach.SitForHeight(from.Y + (body.KneesBelow - body.Ground) / body.Unit, KissKneeUp, rest.Thigh, 0, body.SitMost);
        if(legs.Rise <= 0) sit = float.Lerp(sit, body.SitMost, Math.Clamp(legs.KneelT, 0, 1));
        return At(body, new Vector2(deep.X, KissKneeUp + rest.Thigh * MathF.Cos(sit)) - off) + Vector3.UnitY * body.Ground;
    }

    /// <summary>On the knees under hips there: as far ahead as the thighs reach (folded over, their joints are further back), a little apart sat back.</summary>
    private static Joints Knelt(in Body body, Vector3 hips, float sit) {
        var rest = body.Rest;
        var floor = Vector3.UnitY * body.Ground;
        var joint = new Vector2(Vector3.Dot(hips, body.Ahead), hips.Y - body.Ground) / body.Unit + Pitch(body.Tip, rest.Hip - rest.Hips);
        var apart = rest.Aside * (1 + .5f * sit / body.SitMost);
        var (above, aside) = (joint.Y - KissKneeUp, apart - rest.Aside);
        // (by each leg's own lengths: both knees and both feet on the floor)
        Leg One(in Body body, in Leg now, Vector3 hip, float side) {
            var (thigh, shin) = (Vector3.Distance(hip, now.Knee) / body.Unit, Vector3.Distance(now.Knee, now.Ankle) / body.Unit);
            var ahead = joint.X + MathF.Sqrt(MathF.Max(0, thigh * thigh - above * above - aside * aside));
            var behind = MathF.Sqrt(MathF.Max(0, shin * shin - (KissKneeUp - AnkleUp) * (KissKneeUp - AnkleUp)));
            var by = floor + Vector3.Cross(Vector3.UnitY, body.Ahead) * (side * apart * body.Unit);
            return new(At(body, new(ahead, KissKneeUp)) + by, At(body, new(ahead - behind, AnkleUp)) + by, Vector3.Normalize(-.11f * body.Ahead - .03f * Vector3.UnitY));
        }
        return new(hips, One(body, body.Now.Left, body.HipLeft, 1), One(body, body.Now.Right, body.HipRight, -1));
    }

    /// <summary>Straight down by so much. The shins at their steepest: back as far as keeps the soles flat.</summary>
    private static Vector2 SquatHip(in Rest rest, float drop) {
        var hip = rest.Hip - new Vector2(0, drop);
        var knee = rest.Ankle + rest.Shin * new Vector2(MathF.Sin(ShinMost), MathF.Cos(ShinMost));
        var down = hip.Y - knee.Y;
        if(MathF.Abs(down) < rest.Thigh) hip.X = MathF.Min(hip.X, knee.X - MathF.Sqrt(rest.Thigh * rest.Thigh - down * down));
        return hip;
    }

    private static Leg Bent(in Body body, in Leg now, Vector3 hip, Vector3 hips) => now with {
        Knee = PlainMath.Bent(hip + hips - body.Now.Hips, now.Ankle, Vector3.Distance(hip, now.Knee), Vector3.Distance(now.Knee, now.Ankle), body.Ahead, .999f).Joint
    };

    private static Vector3 At(in Body body, Vector2 side) => (body.Ahead * side.X + Vector3.UnitY * side.Y) * body.Unit;
}
