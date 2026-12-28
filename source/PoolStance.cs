using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// Down on a shot: where to stand for it, how far bent over, where along the cue each hand is. Worked out from the white ball and the way it's to go, for
// that very body - so it's the same on every screen that knows those two, and nothing about the pose is ever told. The legs stay the game's but for a step
// or two; from the hips up it's all this. Bent and stepped by what leans to a table already (SurfaceBody.cs), the arms by what holds a prop (RpProps.cs).
/// <summary>Where one stands for a shot, how the cue lies then, and the stroke.</summary>
internal static class PoolStance {
    /// <summary>A stand for a shot, over the table's middle in metres: x along it, y across, heights over the cloth.</summary>
    internal sealed class PoolStand {
        public Vector2 Hips, Faces;                              // (where the hips are, which way they look)
        public float Over, Down;                                 // (how far bent, degrees; how far down)
        public LeanBend Bend;
        public float Look;                                       // (the head round to the shot from there, degrees)
        public float Tip, Slope;                                 // (how high the tip is at the ball, how much the cue rises behind it)
        public float Bridge, Grip;                               // (how far behind the tip each hand is)
        public bool Rail;                                        // (the front hand's on the wood)
        public float Lacks, Cost;                                // (what the arms are short of; how awkward it is)
        public Vector2 Ball, Way;                                // (what for)
        public float High(float behind) => Tip + Slope * behind;
    }
    /// <summary>The body that's to do it: where it is now (the table's frame), how big, which hand has the butt (1 right).</summary>
    internal readonly record struct PoolBody(LeanBase Base, float Scale, float Floor, Vector2 Hips, int Hand, Vector2 Beyond = default);   // (Beyond: how much further what it lies on goes, along and across)

    internal const float PoolCue = 1.47f, PoolGap = .014f;       // (its length; the tip off the ball before it's hit)
    internal const float PoolBent = 84, PoolArm = .945f, PoolStepOut = .15f;     // (how straight the front arm is at most; the hips off the table)
    internal static readonly float[] PoolBridges = { .20f, .26f, .32f, .39f, .46f, .54f }, PoolBridgesSmall = { .20f, .26f, .32f, .39f, .46f, .54f, .66f, .80f, .96f, 1.12f }, PoolTurns = { 22, 38, 54, 72, 92 }, PoolFiner = { .055f, .0275f, .01375f };

    /// <summary>As easy as it gets for them. from: not further from there than so far (metres; null: wherever). had: as it was, if that's still as good.</summary>
    internal static PoolStand PoolStandFor(PoolBody who, float size, Vector2 ball, Vector2 way, float? within, PoolStand? had) {
        float k = who.Scale * who.Base.Unit, cue = PoolCueSize(size) * PoolCue;
        var front = who.Hand == 1 ? 0 : 1; var m = who.Hand == 1 ? 1f : -1f;
        float armF = who.Base.Arm(front) * who.Scale, armG = who.Base.Arm(who.Hand) * who.Scale;
        float halfL = (float)PoolTable.Length / 2 * size, halfW = (float)PoolTable.Width / 2 * size, side = (float)PoolTable.Side * size, rail = (float)PoolTable.Rail * size, r = (float)PoolTable.Ball * size;
        var s = new PoolStand { Ball = ball, Way = way, Tip = r };
        // (how far back there's cloth, and wood)
        float Back(float x, float y) { var tx = MathF.Abs(way.X) < 1e-4f ? 99 : way.X > 0 ? (ball.X + x) / way.X : (ball.X - x) / way.X; var ty = MathF.Abs(way.Y) < 1e-4f ? 99 : way.Y > 0 ? (ball.Y + y) / way.Y : (ball.Y - y) / way.Y; return MathF.Max(.001f, MathF.Min(tx, ty)); }
        float nose = Back(halfL, halfW), edge = Back(halfL + side, halfW + side);
        // (over the wood behind it, whatever else. Close to a cushion that's hit higher on the ball, or it'd come down at it like a lance)
        var lift = Math.Clamp(rail + .010f * k - r - .05f * nose, 0, .62f * r); s.Tip = r + lift;
        var over = (rail + .010f * k - s.Tip) / MathF.Max(nose, .02f);
        // how far bent: the shoulder that much over the hand that has the butt
        float want = who.Floor, hang = .54f * armG;
        float Shoulder(float o, float d, int side_) => who.Floor + LeanShoulder(who.Base, side_, LeanBowed(o, d)).At.Y * who.Scale;
        float slope = MathF.Max(.030f, MathF.Min(over, .20f)), hand = s.Tip + slope * .95f * k;
        var down = .025f; var bent = LeanBowFor(who.Base, who.Hand, (hand + hang - who.Floor) / who.Scale, down, PoolBent);
        if(bent >= PoolBent) for(var i = 0; i < 8 && Shoulder(PoolBent, down, who.Hand) > hand + hang && down < .30f; i++) down += .03f;
        (s.Over, s.Down) = (bent, down); s.Bend = LeanBowed(s.Over, down);
        Vector3 F = LeanShoulder(who.Base, front, s.Bend).At - who.Base.Pivot, G = LeanShoulder(who.Base, who.Hand, s.Bend).At - who.Base.Pivot;
        F *= who.Scale; G *= who.Scale;
        float baseZ = who.Floor + who.Base.Pivot.Y * who.Scale, zF = baseZ + F.Y, zG = baseZ + G.Y;
        var left = new Vector2(-way.Y, way.X);                   // (its left, looked along it)
        var best = float.MaxValue;
        void Try(Vector2 hips, float turned) {
            var (sin, cos) = MathF.SinCos(-m * turned * MathF.PI / 180);
            var f = way * cos + left * sin; var l = new Vector2(-f.Y, f.X);
            Vector2 sf = hips + l * F.X + f * F.Z, sg = hips + l * G.X + f * G.Z;
            var cost = .10f * (turned - 38) * (turned - 38) / 3600;
            // (never in the table, hardly against it)
            float ox = MathF.Abs(hips.X) - halfL - side - who.Beyond.X, oy = MathF.Abs(hips.Y) - halfW - side - who.Beyond.Y;
            var off = ox > 0 && oy > 0 ? MathF.Sqrt(ox * ox + oy * oy) : MathF.Max(ox, oy); var clear = PoolStepOut * k;
            if(off < clear) cost += 60 * (clear - off) * (clear - off) + 1.5f * (clear - off);
            // (short arms don't make it any less solid)
            if(off < .01f) cost += 900 * (.01f - off) * (.01f - off) + 40 * (.01f - off);
            if(within is { } far && Vector2.Distance(hips, who.Hips) is var gone && gone > far) cost += 9 * (gone - far) * (gone - far) + (gone - far);
            // the front hand
            float bridge = PoolBridges[0], lacks = float.MaxValue, least = float.MaxValue;
            foreach(var b in k < .75f ? PoolBridgesSmall : PoolBridges) {   // (arms too short for it: the hand further back, on the wood)
                var behind = b * MathF.Max(k, .6f); var at = ball - way * (r + behind); float sl = PoolSlope(s, r, over, behind, nose, rail, k), z = s.Tip + sl * behind;
                var d = MathF.Sqrt(Vector2.DistanceSquared(at, sf) + (z - zF) * (z - zF)); var shorts = MathF.Max(0, d - PoolArm * armF); var c = 140 * shorts * shorts + 6 * shorts + 1.6f * (b - .24f) * (b - .24f) + (d < .55f * armF ? .3f * (.55f * armF - d) : 0);
                // (not on the edge of the wood)
                if(MathF.Abs(behind + r - nose) < .035f * k) c += .02f;
                if(c < least) (least, bridge, lacks) = (c, behind, shorts);
            }
            cost += least;
            // the other: under its elbow, that's back from the shoulder
            var line = Vector2.Dot(ball - sg, way) - r; var aside = MathF.Abs(Vector2.Dot(sg - ball, left));
            var end = cue - .07f; var grip = Math.Clamp(line + .26f * armG, MathF.Min(bridge + .42f * armG, end), end);
            var gz = s.Tip + PoolSlope(s, r, over, bridge, nose, rail, k) * grip; var gd = MathF.Sqrt((line - grip) * (line - grip) + aside * aside + (gz - zG) * (gz - zG));
            var gs = MathF.Max(0, gd - .95f * armG); cost += 140 * gs * gs + 6 * gs + .9f * aside * aside + .5f * (grip - line - .26f * armG) * (grip - line - .26f * armG);
            if(cost >= best) return;
            best = cost; (s.Hips, s.Faces, s.Bridge, s.Grip, s.Lacks, s.Cost) = (hips, f, bridge, grip, lacks + gs, cost); s.Look = m * turned;
        }
        // where the shoulder over the butt's just over the cue, and beside that
        void Around(float turned, float along, float beside) {
            var (sin, cos) = MathF.SinCos(-m * turned * MathF.PI / 180);
            var f = way * cos + left * sin; var l = new Vector2(-f.Y, f.X); var sg = l * G.X + f * G.Z;
            Try(ball - way * along + left * beside - sg, turned);
        }
        if(had != null && Vector2.DistanceSquared(had.Ball, ball) < 1e-6f && had.Bend != default) {
            // (a little to one side: from where they are, as long as that does)
            Try(had.Hips, MathF.Abs(MathF.Atan2(PoolCross(way, had.Faces), Vector2.Dot(way, had.Faces))) * 180 / MathF.PI);
            if(PoolCross(way, had.Faces) * m > 0) best = float.MaxValue;
            best -= .035f;
        }
        foreach(var turned in PoolTurns) for(var a = 0; a < 13; a++) for(var e = -6; e <= 6; e++) Around(turned, (.40f + a * .11f) * k, e * .10f * k);
        if(s.Hips == default) Try(ball - way * .9f * k, 38);
        // (and a little better yet, from there)
        foreach(var by in PoolFiner) for(var i = 0; i < 4; i++) {
            var step = by * k;
            var from = s.Hips; var turned = MathF.Abs(s.Look);
            for(var x = -1; x <= 1; x++) for(var y = -1; y <= 1; y++) if(x != 0 || y != 0) Try(from + new Vector2(x, y) * step, turned);
            Try(from, MathF.Max(8, turned - step * 90)); Try(from, MathF.Min(100, turned + step * 90));
            if(s.Hips == from && turned == MathF.Abs(s.Look)) break;
        }
        s.Slope = PoolSlope(s, r, over, s.Bridge, nose, rail, k);
        s.Rail = s.Bridge + r > nose;
        return s;
    }
    internal static float PoolCross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    /// <summary>How much it rises: over the front hand - on the cloth, or on the wood - and over the wood that's behind it.</summary>
    internal static float PoolSlope(PoolStand s, float ball, float over, float bridge, float nose, float rail, float k) {
        var high = (bridge + ball > nose ? rail : 0) + .041f * MathF.Max(k, .55f);
        return Math.Clamp(MathF.Max(MathF.Max(.022f, (high - s.Tip) / MathF.Max(bridge, .05f)), over), .022f, .42f);
    }
    /// <summary>On a small table a shorter cue.</summary>
    internal static float PoolCueSize(float size) => Math.Clamp(size, .55f, 1.12f);

    // ---- the stroke: along the cue, how far off its place before the ball

    /// <summary>How far back a hit so hard starts (0 to 1), metres.</summary>
    internal static float PoolBack(float pull) => .035f + .245f * pull;
    /// <summary>From there through the ball and on: where the tip is so long after it's let go. hits: when it touches the ball.</summary>
    internal static float PoolStroke(float pull, float since, out float hits) {
        var back = PoolBack(pull); hits = .155f - .070f * pull;   // (faster and faster, from standing: at the ball it's at its fastest)
        if(since <= 0) return -back;
        if(since < hits) { var u = since / hits; return -back + (back + PoolGap) * u * u; }
        var speed = 2 * (back + PoolGap) / hits; float on = .055f + .115f * pull, slows = 2 * on / speed; var v = MathF.Min(1, (since - hits) / slows);
        var at = PoolGap + on * (1 - (1 - v) * (1 - v));
        // (stays there and looks after it, then the cue's drawn back)
        var ends = since - hits - slows - .45f;
        return ends <= 0 ? at : at + (-.06f - at) * SmoothStep(Math.Clamp(ends / .5f, 0, 1));
    }
    internal const float PoolStrokeLasts = 1.35f;
    /// <summary>A few short ones before it, as everyone does: twice there and back, then still for a while.</summary>
    internal static float PoolFeathers(double at, int seed) {
        var t = (float)((at + seed * .37) % 4.6); if(t > 2.3f) return 0;
        var u = t / 2.3f; return -.050f * (.5f - .5f * MathF.Cos(u * 2 * MathF.Tau)) * MathF.Sin(MathF.PI * MathF.Min(1, u * 1.15f));
    }
}
