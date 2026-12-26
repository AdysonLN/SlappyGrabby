using System;
using System.Numerics;
using GrabbySlappy;
using SlappyProps;

namespace SlappyProps {
    // Nothing's put anywhere the way round a wrist doesn't go: where there's a choice, the way its hand has it easiest.
    public sealed partial class PropScene {
        /// <summary>Which of these ways its hand has it easiest (the host's: it knows the arms). -1: it doesn't know that hand yet.</summary>
        public Func<Prop, Pose[], int> Easiest { get; set; }

        // How far round from facing whoever puts it there it lies easiest, in a right hand; how much less and more than that is still easy; how far up the end
        // it's held by still is as it's let go of - a slice of something, had by its end, is set down on its far edge and falls flat (degrees). Worked
        // out offline ("Grip fixes"): over a table before you, at two heights, every way round. Pointing at you - as they lay - a wrist's folded double.
        static readonly System.Collections.Generic.Dictionary<string, (float Way, float Less, float More, float Tip)> Laid = new() {
            ["rp_vape"] = (-172, 30, 30, 0), ["rp_vapepen"] = (-165, 35, 30, 0), ["rp_mic"] = (-175, 30, 25, 0), ["rp_pressmic"] = (-175, 30, 25, 0), ["rp_brush"] = (-150, 45, 30, 0), ["rp_mirror"] = (-150, 45, 30, 0),
            ["rp_rose"] = (-90, 15, 30, 0), ["rp_bouquet"] = (-168, 25, 10, 0), ["rp_flowers"] = (-168, 25, 10, 0), ["rp_lolly"] = (-175, 30, 30, 0), ["rp_lolly_swirl"] = (-85, 5, 20, 0), ["rp_match"] = (-178, 40, 30, 0),
            ["rp_spoon"] = (150, 40, 35, 0), ["rp_cutter"] = (-105, 45, 45, 0), ["rp_matchbox"] = (168, 40, 40, 0), ["rp_torch"] = (158, 20, 20, 74), ["rp_console"] = (168, 20, 40, 0), ["rp_dumbbell"] = (170, 30, 35, 0), ["rp_fan"] = (165, 25, 10, 0),
            ["rp_sandwich"] = (-172, 20, 20, 57), ["rp_burger"] = (-172, 20, 20, 57), ["rp_pizza"] = (-172, 20, 20, 57), ["rp_hotdog"] = (-96, 15, 20, 32), ["rp_taco"] = (-96, 15, 20, 32), ["rp_donut"] = (-172, 20, 20, 57), ["rp_cookie"] = (-172, 20, 20, 57), ["rp_onigiri"] = (-172, 20, 20, 57),
            ["rp_chocolate"] = (-172, 20, 20, 57), ["rp_crisp"] = (-172, 20, 20, 57), ["rp_popcorn_bit"] = (-120, 30, 40, 0), ["rp_fry"] = (-120, 30, 40, 0), ["rp_icecream"] = (-168, 40, 10, 0), ["rp_apple"] = (-175, 30, 40, 0), ["rp_towel"] = (45, 15, 15, 0),
        };
        /// <summary>Which way round it's to lie there, off facing them, for the hand that has it (radians).</summary>
        public static float LaidBy(Prop p) => p.Side != null && Laid.TryGetValue(p.Like, out var laid) ? laid.Way * MathF.PI / 180 * -Sign(p.Side) : 0;
        /// <summary>Lying there, but for the end it's held by: that's still so far up (it stands on its far edge).</summary>
        internal static Pose Tipped(Prop p, Pose lies, float by) {
            if(by <= 0 || p.Rig.Box.Length != 6) return lies;
            var edge = lies.At + Vector3.Transform((new Vector3(0, p.Rig.Box[4], p.Rig.Box[5]) - p.Rig.Anchor) * p.Size, lies.Turn);
            var over = Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitX, lies.Turn), by);
            if(Vector3.Transform(lies.At - edge, over).Y < lies.At.Y - edge.Y) over = Quaternion.Conjugate(over);
            return new(edge + Vector3.Transform(lies.At - edge, over), Quaternion.Normalize(over * lies.Turn));
        }
        /// <summary>As its hand lets go of it there: no further round from that than it goes. The rest of the way once it lies.</summary>
        static Pose LetGoAt(Prop p, Vector3 from) {
            if(!Laid.TryGetValue(p.Like, out var laid)) return Resting(p.Rig, p.Size, p.PutAt, p.PutYaw);
            const float rad = MathF.PI / 180;
            var side = -Sign(p.Side);                     // (the scene has their hands as somebody across from them sees them)
            var off = from - p.PutAt;
            var round = MathF.IEEERemainder(p.PutYaw - MathF.Atan2(off.X, off.Z) - laid.Way * rad * side, MathF.Tau);
            return Tipped(p, Resting(p.Rig, p.Size, p.PutAt, p.PutYaw + Math.Clamp(round, -(side > 0 ? laid.Less : laid.More) * rad, (side > 0 ? laid.More : laid.Less) * rad) - round), laid.Tip * rad);
        }

        Pose Easy(Job j, Prop p, Pose[] ways, bool now = true) {
            // (asked once, as it's begun with. Nobody who knows yet: the first)
            if(j.Pick < 0 && now) j.Pick = Easiest?.Invoke(p, ways) ?? 0;
            return ways[j.Pick >= 0 && j.Pick < ways.Length ? j.Pick : 0];
        }
    }
}

namespace GrabbySlappy {
    public sealed partial class Plugin {
        /// <summary>How hard an arm has a prop so, its hand round it whichever way is easiest; how far its wrist's bent then (degrees).</summary>
        private float RpHardship(in RpArmView arm, Prop p, RpGripped hold, SlappyProps.Pose goal, Vector3 shoulder, Quaternion frame, float outward, float scale, int turns, out float bent, Span<float> best = default, bool rough = false) {
            var back = Quaternion.Inverse(frame);
            Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), outward);
            var grip = Own(goal.At - shoulder);
            var axis = SafeNormal(Own(goal.Axis(hold.How.Barred ? Vector3.UnitX : Vector3.UnitZ)), Vector3.UnitY);
            var across = Own(goal.Axis(Vector3.UnitX));
            var ahead = Own(-goal.Axis(Vector3.UnitY));
            var knuckles = arm.HandLength * scale;
            var toTable = HandPlace.Arm / (arm.Length * scale);
            Span<float> q = stackalloc float[HandPlace.Joints], none = stackalloc float[HandPlace.Joints];
            var least = float.MaxValue;
            var wrist = 0f;
            void Try(Vector3 along, Vector3 side, Span<float> into, Span<float> from, Span<float> had) {
                var (w, f, n) = hold.Hand(grip, along, side, knuckles);
                var cost = PropMotion.Solve(HandPlace.Shoulder + w * toTable, f, n, from, 0, into, rough);
                var folded = RpBringing.Folded(into, HandPlace.Shoulder + w * toTable, f);
                cost += RpBringing.FoldCost(folded);
                if(cost >= least) return;
                (least, wrist) = (cost, folded);
                if(had.Length >= into.Length) into.CopyTo(had);
            }
            if(hold.How.Faces) {
                var one = 0;
                if(hold.How.Points) one = Vector3.Dot(hold.Hand(grip, axis, across, knuckles).Fingers, ahead) < 0 == p.Above ? 1 : -1;
                if(hold.How.Open) { var (_, fingers, palm) = hold.Hand(grip, axis, across, knuckles); one = Vector3.Dot(Vector3.Cross(palm, fingers), ahead) < 0 ? -1 : 1; }
                if(one >= 0) Try(axis, across, q, none, best);
                if(one <= 0) Try(axis, -across, q, none, best);
            } else for(var bar = 0; bar < (hold.How.Barred ? 2 : 1); bar++) {
                var along = bar == 0 ? axis : -axis;
                var side = RpAcross(along, RpSideWay(hold, arm.NaturalFingers, arm.NaturalPalm), Vector3.UnitY);
                for(var k = 0; k < turns; k++) Try(along, Vector3.Transform(side, Quaternion.CreateFromAxisAngle(along, k * MathF.Tau / turns)), q, none, best);
            }
            bent = wrist;
            return least;
        }

        /// <summary>(The scene's asking) which of these ways this one's hand has it easiest.</summary>
        private int RpEasiest(Prop p, SlappyProps.Pose[] ways) {
            if(p.Side is not { } hand || propHands.RpArmOf((nint)p.Owner, RpSide(hand)) is not { } arm || arm.Form is not { } form || arm.Length < .01f || arm.ShoulderWorld == Vector3.Zero || !Root((nint)p.Owner, out _, out _, out var rootScale)) return -1;
            var scale = MathF.Max(rootScale.Y, .05f);
            // (that hand's on something else still: as it'll have this)
            var hold = propHands.RpArmGrip((nint)p.Owner, RpSide(hand), RpArmType(p)) ?? grips.WhenReady(RpHowOf(p), form, arm.HandLength * scale, p.Size, p.Rig.Anchor.Z);
            if(hold == null) return -1;
            var (best, least) = (0, float.MaxValue);
            for(var i = 0; i < ways.Length; i++) {
                var cost = RpHardship(arm, p, hold, ways[i], arm.ShoulderWorld, arm.FrameWorld, RpSide(hand) == 0 ? 1 : -1, scale, 12, out _, default, true);
                if(cost < least) (least, best) = (cost, i);
            }
            return best;
        }
    }
}
