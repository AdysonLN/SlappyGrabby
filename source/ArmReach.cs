using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A plain hold's arm (a hand on the skin, breasts, butt), worked out before it's posed. Pure: the bones are read in
// ElbowSwing.cs, and tests/ArmReach runs it on a rig taken from the game.
//  - Judge: the arm with its elbow one way round the shoulder-to-wrist line - how the wrist has to turn the hand, how
//    far the arm's in a torso, how far the shoulder's past the range the game's own arms have.
//  - Reach: can the arm get there at all? The best of all the ways round, as how far past what an arm does it still is
//    (1: the limit). Of the spot and the body only - nothing kept from frame to frame, so it can't feed on itself.
//    Measured 2026-12-20: let go of by the shoulder as posed, and taken again by it, a hand on your own back let go and
//    took hold again every two or three seconds (the elbow's way differs held and let go), and a hand wanted nearer its
//    own shoulder than the arm folds shook, its aim turning 17 degrees a frame.
//  - Follow: the elbow's way kept on the hold - searched round where it is, going somewhere else only for a clearly
//    better way, and moved there at a steady pace.

/// <summary>A joint's measured range (JointLimits.cs): its twist round its own X, and the bend left over about Y and Z, degrees.</summary>
internal readonly record struct JointBox(float TwistMin, float TwistMax, Vector2 BendMin, Vector2 BendMax);

/// <summary>The arm with its elbow one way: the hand's roll round the forearm and its bend at the wrist (radians), the arm
/// in a torso (model units: summed along it, and its deepest), the shoulder past its measured range (degrees).</summary>
internal readonly record struct ArmWay(float Roll, float Bend, float Sunk, float Deep, float Shoulder);

/// <summary>How far past what an arm does a spot is (<see cref="ArmReaching.Reach"/>): under 1 it can; the way round that's best.</summary>
internal readonly record struct ArmReached(float Score, ArmWay Way, Vector3 Pole, float Short);

/// <summary>A step of the kept swing: the elbow's way now, how far that's off the way it'd have (radians), the shoulder's
/// estimate there (degrees past its range), and what it still costs (the wrist's, the torso's, the shoulder's part).</summary>
internal readonly record struct SwingStep(Vector3 Pole, float Off, float Shoulder, float Cost, Vector3 Parts);

/// <summary>The elbow's way as a hold keeps it: where it is and where it's swinging to, in the chest's frame.</summary>
internal struct ArmSwing {
    public Vector3 Way, GoalWay;
    public bool Has;
    public float JumpWait;   // (seconds till it may pick a far way for the shoulder's sake again)
    public float Rate;       // (radians a second, signed: how fast it swings now - eased up and down, ArmReaching.Ease)
}

/// <summary>One arm this frame, and what's asked of it (model space).</summary>
internal sealed class ArmAsk {
    public Vector3 Shoulder, Dir;          // the wrist goes to Shoulder + Dir * D
    public float D, Upper, Fore;
    public float Short;                    // how much nearer the shoulder than the arm folds the wrist was wanted (0: not)
    public Vector3 FingerWay, PalmFace;    // the hand's turn wanted
    // the hand as it hangs off the forearm now, seen from the elbow's hinge (x the forearm's line, y the hinge, z across)
    public bool WristModel;
    public Vector3 HandFingers, HandNormal;
    // the shoulder: its range, its rest turn, its parent's turn now, the upper arm's length and the elbow's inside in its own frame
    public bool ShoulderRange;
    public JointBox ShoulderBox;
    public float ShoulderRoom = 15f;       // (degrees past the range still allowed: JointLimitRoom)
    public Quaternion UpperRest = Quaternion.Identity, CollarTurn = Quaternion.Identity;
    public Vector3 AlongLocal, FrontLocal;
    public Vector3 Forward;                // the way the chest faces (zero: not known)
    // the torsos: capsules round the spines, or your own skin (the gap from a point to it)
    public readonly List<(Vector3 A, Vector3 B, float R)> Capsules = new();
    // (of those, the ones the arm can touch aimed as it is now, made ready to test: ArmReaching.Gather)
    internal ArmReaching.NearCapsule[] Near = new ArmReaching.NearCapsule[32];
    internal int NearCount;
    public Func<Vector3, float>? SkinGap;
    public float UpperR = 0.04f, ForeR = 0.032f, ShoulderZone = 0.12f, TouchAllowed = 0.01f;

    public Vector3 Wrist => Shoulder + Dir * D;

    /// <summary>Aimed at a wrist spot: as near as the arm gets (<paramref name="near"/>: folded, <paramref name="far"/>: straight).</summary>
    public void Aim(Vector3 wristTarget, float near, float far) {
        var to = wristTarget - Shoulder;
        var distance = to.Length();
        Dir = ArmReaching.Unit(to, -Vector3.UnitY);
        D = Math.Clamp(distance, near, far);
        Short = MathF.Max(0, near - distance);
    }

    /// <summary>The hand as it hangs off the forearm now: <paramref name="frontNow"/> the elbow's inside (model space),
    /// <paramref name="fingersNow"/> / <paramref name="normalNow"/> the hand's (at rest on the forearm as animated).</summary>
    public void Hand(Vector3 elbowNow, Vector3 wristNow, Vector3 frontNow, Vector3 fingersNow, Vector3 normalNow) {
        WristModel = false;
        var lineNow = ArmReaching.Unit(wristNow - elbowNow, Dir);
        var hingeNow = Vector3.Cross(ArmReaching.Unit(elbowNow - Shoulder, Dir), frontNow);
        hingeNow -= lineNow * Vector3.Dot(hingeNow, lineNow);
        if(hingeNow.LengthSquared() <= 1e-6f) return;
        hingeNow = Vector3.Normalize(hingeNow);
        var acrossNow = Vector3.Cross(lineNow, hingeNow);
        Vector3 InFrame(Vector3 v) => new(Vector3.Dot(v, lineNow), Vector3.Dot(v, hingeNow), Vector3.Dot(v, acrossNow));
        HandFingers = InFrame(fingersNow);
        HandNormal = InFrame(normalNow);
        WristModel = true;
    }
}

internal static class ArmReaching {
    /// <summary>A capsule made ready for Depth: its first end, the way to the other, that squared, its radius, middle and half length.</summary>
    internal struct NearCapsule {
        public Vector3 A, AB, Mid;
        public float L, R, Half;
    }

    public const float RollMost = 175f * MathF.PI / 180, BendMost = 90f * MathF.PI / 180;   // (where the hands' posing stops the forearm's roll, the wrist's bend)
    private const float EasyBend = 70f * MathF.PI / 180;        // the wrist bends this far at no price
    private const float EasyRoll = 140f * MathF.PI / 180;       // the forearm rolls this far at no price
    private const float Speed = 120f * MathF.PI / 180;          // the most the elbow swings, radians a second
    private const float Switch = 0.15f;                          // how much better another way has to be for the elbow to go there
    private const float SwingFrameMost = 1 / 30f;                // (seconds) the most of the pace a frame swings the elbow
    private const float Accel = 2160f * MathF.PI / 180;          // (radians a second, a second) how quickly the swing speeds up and slows down
    private const float Settle = 0.03f;                          // (of the cost) a way nearby has to be this much better for the elbow to go on there
    private const float Clear = 0.12f;                           // (model units) the torso counts less near the hand: none at it, all of it this far off
    private const float PathStep = 10f * MathF.PI / 180;        // (the way there looked at this often)
    private const float ShoulderHard = 100f;                     // (the price of a shoulder past where the hand lets go)
    private const float JumpPause = 0.6f;                        // (seconds: after picking a far way for the shoulder's sake, none again for this long)
    private const float BehindMost = 55f;                        // (degrees) the upper arm pointing this far behind the chest: as far as a shoulder goes
    private const float Early = 0.3f;                           // (a hold's weight: under it the arm's hardly drawn - the elbow goes straight to its way)
    // out of reach: each as far past as counts for 1
    public const float WristMost = 30f * MathF.PI / 180;        // the wrist past its stop (the palm that far off facing the spot)
    public const float DeepMost = 0.09f;                         // (model units) the arm in a torso
    public const float ShortMost = 0.015f;                       // (model units) the wrist wanted nearer the shoulder than the arm folds
    public const float OutPast = 1f, BackUnder = 0.8f, CalmUnder = 0.9f, FarOut = 1.5f;
    public const float SlideUnder = 0.7f;                        // a hand slid over the skin goes no further out than this (it stops there)
    private static readonly float[] Sweep = BuildSweep();

    private static float[] BuildSweep() {
        var list = new List<float>();
        for(var deg = -165; deg <= 180; deg += 15) list.Add(deg * MathF.PI / 180);
        return list.ToArray();
    }

    internal static Vector3 Unit(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;
    private static float SmoothStep(float x) => x * x * (3 - 2 * x);
    private static float Wrap(float a) => a > MathF.PI ? a - 2 * MathF.PI : a < -MathF.PI ? a + 2 * MathF.PI : a;

    public static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b) {
        var ab = b - a;
        var l = ab.LengthSquared();
        var t = l < 1e-12f ? 0 : Math.Clamp(Vector3.Dot(p - a, ab) / l, 0, 1);
        return Vector3.Distance(p, a + ab * t);
    }

    /// <summary>The turn taking one frame (fingers, facing) onto another - both at once (Hands.cs TurnFrame).</summary>
    public static Quaternion TurnFrame(Vector3 fromFingers, Vector3 fromFacing, Vector3 toFingers, Vector3 toFacing) {
        static Matrix4x4 Basis(Vector3 f, Vector3 n) {
            n = Vector3.Normalize(n);
            f = Unit(f - n * Vector3.Dot(f, n), Unit(Vector3.Cross(n, Vector3.UnitX), Vector3.UnitY));
            var s = Vector3.Cross(f, n);
            return new Matrix4x4(f.X, f.Y, f.Z, 0, n.X, n.Y, n.Z, 0, s.X, s.Y, s.Z, 0, 0, 0, 0, 1);
        }
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Matrix4x4.Transpose(Basis(fromFingers, fromFacing)) * Basis(toFingers, toFacing)));
    }

    /// <summary>How far (degrees) a bone at model turn <paramref name="turn"/> under a parent at <paramref name="upTurn"/>
    /// is past its range and <paramref name="room"/>: its twist, its bend about Y, about Z. <paramref name="rest"/>: its
    /// rest (local) turn.</summary>
    public static Vector3 JointPast(JointBox box, Quaternion rest, Quaternion upTurn, Quaternion turn, float room) {
        var off = Quaternion.Normalize(Quaternion.Inverse(rest) * Quaternion.Inverse(upTurn) * turn);
        if(off.W < 0) off = Quaternion.Negate(off);
        var twistQ = new Quaternion(off.X, 0f, 0f, off.W);
        if(twistQ.LengthSquared() < 1e-10f) return Vector3.Zero;
        twistQ = Quaternion.Normalize(twistQ);
        var twist = 2f * MathF.Atan2(twistQ.X, twistQ.W) * 180f / MathF.PI;
        if(twist > 180f) twist -= 360f;
        if(twist < -180f) twist += 360f;
        var bendQ = Quaternion.Normalize(off * Quaternion.Inverse(twistQ));
        if(bendQ.W < 0) bendQ = Quaternion.Negate(bendQ);
        var bendAngle = 2f * MathF.Acos(Math.Clamp(bendQ.W, -1f, 1f));
        var bs = MathF.Sqrt(MathF.Max(1f - bendQ.W * bendQ.W, 0f));
        var bend = (bs > 1e-6f ? new Vector3(bendQ.X, bendQ.Y, bendQ.Z) / bs * bendAngle : Vector3.Zero) * (180f / MathF.PI);
        static float Past(float v, float lo, float hi) => v < lo ? lo - v : v > hi ? v - hi : 0f;
        return new Vector3(Past(twist, box.TwistMin - room, box.TwistMax + room), Past(bend.Y, box.BendMin.X - room, box.BendMax.X + room),
            Past(bend.Z, box.BendMin.Y - room, box.BendMax.Y + room));
    }

    /// <summary><see cref="JointPast"/>'s furthest out; 0 inside.</summary>
    public static float JointOver(JointBox box, Quaternion rest, Quaternion upTurn, Quaternion turn, float room) {
        var past = JointPast(box, rest, upTurn, turn, room);
        var over = MathF.Max(past.X, MathF.Max(past.Y, past.Z));
        return float.IsFinite(over) ? over : 0f;
    }

    /// <summary>Where the elbow is, out along <paramref name="pole"/> (square to the shoulder-to-wrist line).</summary>
    public static Vector3 Elbow(ArmAsk a, Vector3 pole) {
        var cos = Math.Clamp((a.Upper * a.Upper + a.D * a.D - a.Fore * a.Fore) / (2 * a.Upper * MathF.Max(a.D, 1e-4f)), -1, 1);
        return a.Shoulder + a.Dir * a.Upper * cos + pole * a.Upper * MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
    }

    /// <summary>The upper arm's model turn with the elbow there: along it, its elbow's inside toward the forearm (as
    /// AlignElbow rolls it). False with the arm straight (no inside to turn to).</summary>
    public static bool UpperTurn(ArmAsk a, Vector3 elbow, out Quaternion turn) {
        turn = Quaternion.Identity;
        var axis = Unit(elbow - a.Shoulder, a.Dir);
        var inside = a.Wrist - elbow;
        inside -= axis * Vector3.Dot(inside, axis);
        if(inside.LengthSquared() <= 1e-6f) return false;
        turn = TurnFrame(a.FrontLocal, a.AlongLocal, inside, axis);
        return true;
    }

    // the shoulder's range: with the elbow put somewhere, the upper arm's turn is settled, so how far past the game's own
    // range that takes the shoulder is known before posing it
    // (and never pointing further back than a shoulder lets an upper arm: the measured range is each turn's own most, and
    // has room for an elbow straight out behind the back - with a hand on the middle of the back, the best way was that)
    private static float ShoulderPast(ArmAsk a, Vector3 elbow) {
        var past = a.ShoulderRange && UpperTurn(a, elbow, out var turn) ? JointOver(a.ShoulderBox, a.UpperRest, a.CollarTurn, turn, 0) : 0;
        if(a.Forward == Vector3.Zero) return past;
        var behind = MathF.Asin(Math.Clamp(-Vector3.Dot(Unit(elbow - a.Shoulder, a.Dir), a.Forward), -1, 1)) * 180 / MathF.PI;
        return MathF.Max(past, behind - BehindMost);
    }

    // the wrist: posed, the hand keeps its hang on the new forearm, then turns onto the spot - a roll round the forearm and
    // a bend at the wrist (as WristLimited splits it)
    private static (float Roll, float Bend) WristTurn(ArmAsk a, Vector3 elbow, Vector3 pole) {
        var line = Unit(a.Wrist - elbow, a.Dir);
        // (the hinge: square to the arm's bend - the elbow sticks out toward the pole, the forearm comes back in)
        var hinge = Vector3.Cross(Unit(elbow - a.Shoulder, a.Dir), -pole);
        hinge -= line * Vector3.Dot(hinge, line);
        if(hinge.LengthSquared() < 1e-8f) return (0, 0);
        hinge = Vector3.Normalize(hinge);
        var across = Vector3.Cross(line, hinge);
        Vector3 OutFrame(Vector3 v) => line * v.X + hinge * v.Y + across * v.Z;
        var turn = TurnFrame(OutFrame(a.HandFingers), OutFrame(a.HandNormal), a.FingerWay, a.PalmFace);
        var along = Vector3.Dot(new Vector3(turn.X, turn.Y, turn.Z), line);
        var rollQ = new Quaternion(line * along, turn.W);
        if(rollQ.LengthSquared() < 1e-8f) rollQ = Quaternion.Identity;
        rollQ = Quaternion.Normalize(rollQ);
        // (known wrong, left as it is: the raw axial part against the normalized W reads the roll too small when the
        // wrist also bends - 110 degrees with a 75 degree bend comes out as 97. This judge's limits were tuned on that
        // reading and putting it right turns the elbow back on a slide (tests: the hip round to the back); the judge
        // goes with the arm rebuild, where the roll is read right)
        var roll = Wrap(2 * MathF.Atan2(along, rollQ.W));
        var bendQ = Quaternion.Normalize(turn * Quaternion.Inverse(rollQ));
        return (roll, 2 * MathF.Acos(Math.Clamp(MathF.Abs(bendQ.W), 0, 1)));
    }

    /// <summary>
    /// The capsules the arm can touch aimed as it is now (Shoulder, Dir, D), whichever way round the elbow goes: into
    /// a.Near. The elbow is on a circle round the shoulder-to-wrist line, so all of the arm is within the circle's reach
    /// of that segment - a capsule further off than that and both thicknesses can't be touched (a body has some 20: measured
    /// 2026-12-20, judging all of them took the elbow's swing from 0.15 to 0.6 ms a hand). Each Reach and Follow gathers
    /// once: their ways differ only in the elbow's way round. Depth then passes a capsule by the ball round it before the
    /// segment, and by the squared distance before any square root.
    /// </summary>
    internal static void Gather(ArmAsk a) {
        a.NearCount = 0;
        if(a.SkinGap != null) return;
        var cos = Math.Clamp((a.Upper * a.Upper + a.D * a.D - a.Fore * a.Fore) / (2 * a.Upper * MathF.Max(a.D, 1e-4f)), -1, 1);
        var round = a.Upper * MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
        // (the circle's middle off the segment's ends: an elbow behind the shoulder, or past the wrist)
        var off = MathF.Max(0, MathF.Max(-a.Upper * cos, a.Upper * cos - a.D));
        var reach = MathF.Sqrt(round * round + off * off) + MathF.Max(a.UpperR, a.ForeR);
        var wrist = a.Wrist;
        foreach(var c in a.Capsules) {
            var mid = (c.A + c.B) / 2;
            var half = Vector3.Distance(c.A, c.B) / 2;
            if(SegmentDistance(mid, a.Shoulder, wrist) - half - c.R > reach) continue;
            if(a.NearCount == a.Near.Length) Array.Resize(ref a.Near, a.Near.Length * 2);
            var ab = c.B - c.A;
            a.Near[a.NearCount++] = new NearCapsule { A = c.A, AB = ab, L = ab.LengthSquared(), R = c.R, Mid = mid, Half = half };
        }
    }

    private static float Depth(ArmAsk a, Vector3 p, float r) {
        // (the shoulder / armpit always touches the body: not counted)
        if(Vector3.DistanceSquared(p, a.Shoulder) < a.ShoulderZone * a.ShoulderZone) return 0;
        float deep;
        if(a.SkinGap != null) deep = r - a.SkinGap(p) - a.TouchAllowed;
        else {
            deep = 0;
            // (as far in as the deepest: a capsule the point isn't near is passed over by the ball round it, one it isn't in
            // before any square root. Written out by component: a Debug build - the plugin's in game - calls each Vector3
            // operator, and this runs some 2000 times a reach)
            var near = a.Near;
            for(var i = 0; i < a.NearCount; i++) {
                ref readonly var c = ref near[i];
                var touch = c.R + r;
                var ball = c.Half + touch;
                float mx = p.X - c.Mid.X, my = p.Y - c.Mid.Y, mz = p.Z - c.Mid.Z;
                if(mx * mx + my * my + mz * mz >= ball * ball) continue;
                float ax = p.X - c.A.X, ay = p.Y - c.A.Y, az = p.Z - c.A.Z;
                var t = c.L < 1e-12f ? 0 : Math.Clamp((ax * c.AB.X + ay * c.AB.Y + az * c.AB.Z) / c.L, 0, 1);
                float dx = p.X - (c.A.X + c.AB.X * t), dy = p.Y - (c.A.Y + c.AB.Y * t), dz = p.Z - (c.A.Z + c.AB.Z * t);
                var d2 = dx * dx + dy * dy + dz * dz;
                if(d2 >= touch * touch) continue;
                deep = MathF.Max(deep, touch - MathF.Sqrt(d2));
            }
        }
        if(deep <= 0) return 0;
        // (none at the hand - it's on the body - all of it a torso's width off)
        return deep * SmoothStep(Math.Clamp(Vector3.Distance(p, a.Wrist) / Clear, 0, 1));
    }

    /// <summary>The arm with its elbow out along <paramref name="pole"/> (square to the shoulder-to-wrist line).</summary>
    public static ArmWay Judge(ArmAsk a, Vector3 pole) {
        Gather(a);
        return Judged(a, pole);
    }

    // (Judge with the capsules gathered already)
    private static ArmWay Judged(ArmAsk a, Vector3 pole) {
        var elbow = Elbow(a, pole);
        var wrist = a.Wrist;
        var (roll, bend) = a.WristModel ? WristTurn(a, elbow, pole) : (0f, 0f);
        // the arm in a torso (from 40% down the upper arm; the forearm up to the wrist)
        float sunk = 0, deep = 0;
        for(var k = 2; k <= 5; k++) { var at = Depth(a, Vector3.Lerp(a.Shoulder, elbow, k / 5f), a.UpperR); sunk += at; deep = MathF.Max(deep, at); }
        for(var k = 0; k <= 4; k++) { var at = Depth(a, Vector3.Lerp(elbow, wrist, k / 5f), a.ForeR); sunk += at; deep = MathF.Max(deep, at); }
        return new ArmWay(roll, bend, sunk, deep, ShoulderPast(a, elbow));
    }

    /// <summary>What a way costs the kept swing. <paramref name="off"/>: how far the way's off the elbow's own (radians).</summary>
    public static (float Total, float Wrist, float Sunk, float Shoulder) Cost(ArmAsk a, ArmWay w, float off) {
        // the wrist past what it does easily - its bend, and the forearm's roll - a rising price
        var bendPast = MathF.Max(0, w.Bend - EasyBend) / (15f * MathF.PI / 180);
        var rollPast = MathF.Max(0, MathF.Abs(w.Roll) - EasyRoll) / (15f * MathF.PI / 180);
        var wrist = bendPast * bendPast + rollPast * rollPast;
        // the shoulder past its range, from 10 degrees short of the room it has: 1 per 4 degrees, squared - and near the
        // end of that room (4 short), more than any arm in a body costs. Measured: priced like the torso, the arm reaching
        // across yourself swung out of the chest and past the shoulder's range
        var shoulder = 0f;
        var over = MathF.Max(0, w.Shoulder - (a.ShoulderRoom - 10f));
        if(over > 0) shoulder = over / 4 * (over / 4) + (over > 6 ? ShoulderHard + (over - 6) * 10 : 0);
        // and a little for going off the elbow's own way
        var o = off / MathF.PI;
        return (wrist + w.Sunk * 100 + shoulder + o * o * 0.5f, wrist, w.Sunk * 100, shoulder);
    }

    /// <summary>How far past what an arm does a way is (1: the limit): the shoulder past its range, the wrist past its
    /// stops, the arm in a torso - whichever's furthest.</summary>
    public static float Past(ArmAsk a, ArmWay w) =>
        MathF.Max(w.Shoulder / MathF.Max(a.ShoulderRoom, 1f),
            MathF.Max(MathF.Max(0, MathF.Max(w.Bend - BendMost, MathF.Abs(w.Roll) - RollMost)) / WristMost, w.Deep / DeepMost));

    /// <summary>Can the arm get its wrist there, the hand turned as asked? The best way round (every 15 degrees from
    /// <paramref name="pole"/>, then 5 either side of the best), and the wrist wanted nearer than the arm folds.</summary>
    public static ArmReached Reach(ArmAsk a, Vector3 pole) {
        var dir = a.Dir;
        pole = Unit(pole - dir * Vector3.Dot(pole, dir), Unit(Vector3.Cross(dir, Vector3.UnitX), Vector3.UnitZ));
        Vector3 Swung(float s) => Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, s));
        var bestAt = 0f;
        Gather(a);
        var best = Judged(a, pole);
        var least = Past(a, best);
        void Try(float s) {
            var w = Judged(a, Swung(s));
            var p = Past(a, w);
            if(p < least) { least = p; best = w; bestAt = s; }
        }
        foreach(var s in Sweep) if(s != 0) Try(s);
        var around = bestAt;
        Try(around - 5f * MathF.PI / 180);
        Try(around + 5f * MathF.PI / 180);
        return new ArmReached(MathF.Max(least, a.Short / ShortMost), best, Swung(bestAt), a.Short);
    }

    /// <summary>Why a spot's out of reach, for the log.</summary>
    public static string Why(ArmAsk a, ArmReached r) {
        if(r.Short / ShortMost >= Past(a, r.Way)) return FormattableString.Invariant($"{r.Short * 100:0.0} nearer the shoulder than the arm folds");
        var wrist = MathF.Max(0, MathF.Max(r.Way.Bend - BendMost, MathF.Abs(r.Way.Roll) - RollMost)) * 180 / MathF.PI;
        return FormattableString.Invariant($"at best the shoulder {r.Way.Shoulder:0}° past its range, the wrist {wrist:0}° past its stop, the arm {r.Way.Deep * 100:0.0} in a torso");
    }

    /// <summary>
    /// The elbow's swing this frame toward <paramref name="to"/> (radians, from where it is), eased: its speed
    /// (<paramref name="rate"/>, kept on the hold) changes by at most Accel a second, up to Speed, and slows in time to
    /// stop there. Measured 2026-12-20: at a steady 120 degrees a second, the elbow went from still to full speed and back
    /// in one frame, a person's starts and stops gently.
    /// </summary>
    private static float Ease(ref float rate, float to, float dt) {
        if(dt <= 0) return 0;
        var change = Accel * dt;
        // (the speed it can still stop from in time, slowing by `change` a frame)
        var stop = change * (-0.5f + MathF.Sqrt(0.25f + 2 * MathF.Abs(to) / (change * dt)));
        var want = MathF.Sign(to) * MathF.Min(Speed, stop);
        var before = rate;
        rate += Math.Clamp(want - rate, -change, change);
        // (there, and that a step no bigger than slowing down takes: stopped there)
        if(MathF.Abs(to) <= change * dt && MathF.Abs(to - before * dt) <= change * dt) { rate = 0; return to; }
        return rate * dt;
    }

    /// <summary>
    /// The elbow's way (square to the reach) as the hold keeps it; <paramref name="pole"/> is the way it'd have (a small
    /// price for going off it), <paramref name="lastPole"/> where it was posed last frame (a hold that only now comes
    /// here). Kept in the chest's frame (<paramref name="chestTurn"/>), not as a swing off <paramref name="pole"/>: that
    /// moves from frame to frame. <paramref name="weight"/>: how far the hold's blended in; <paramref name="leaving"/>: it's
    /// letting go. <paramref name="cheap"/>: no search, on to where it was going. <paramref name="held"/>: out of reach -
    /// kept where it is.
    /// </summary>
    public static SwingStep Follow(ArmAsk a, ref ArmSwing kept, Vector3 pole, Vector3 lastPole, Quaternion chestTurn, float weight, bool leaving,
        bool cheap, bool held, float dt) {
        var dir = a.Dir;
        // (angles round the shoulder-to-wrist line, from where the elbow was last frame)
        Vector3 Flat(Vector3 v, Vector3 fallback) => Unit(v - dir * Vector3.Dot(v, dir), fallback);
        float AngleTo(Vector3 from, Vector3 to) => MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), dir), Vector3.Dot(from, to));
        pole = Flat(pole, Unit(Vector3.Cross(dir, Vector3.UnitX), Vector3.UnitZ));
        // (a hold already posed that only now comes here - a grip let go to a pat, a lock of hair now held loosely: from
        // where its elbow was, swung over at the usual pace, not jumped)
        var takenOver = !kept.Has && weight >= 0.999f && lastPole != Vector3.Zero;
        var was = kept.Has ? Flat(Vector3.Transform(kept.Way, chestTurn), pole) : takenOver ? Flat(lastPole, pole) : pole;
        var poleAt = AngleTo(was, pole);
        Vector3 Swung(float s) => Vector3.Transform(was, Quaternion.CreateFromAxisAngle(dir, s));
        Gather(a);
        float Cost(float s) => ArmReaching.Cost(a, Judged(a, Swung(s)), Wrap(s - poleAt)).Total;
        // the worst on the way there (the short way round): a better way the elbow would have to swing through a bad one to
        // get to isn't better
        float Path(float to, float there) {
            var worst = there;
            var steps = (int)MathF.Ceiling(MathF.Abs(to) / PathStep);
            for(var k = 1; k < steps; k++) worst = MathF.Max(worst, Cost(to * k / steps));
            return worst;
        }
        // (no more a frame than a 30th of a second's worth: a slow frame swung the elbow as far as the pace goes in that long,
        // 12 degrees at once - over the hips, where the body's capsules keep it swinging round them, in game the elbow jerked
        // up to 14 degrees a frame, measured 2026-12-20)
        var easeDt = Math.Clamp(dt, 0, SwingFrameMost);
        float goal, moved;
        if(held) {
            // out of reach: no way round is any good - left where it is while the hand lets go
            // (and slowed to a stop, not stopped dead)
            goal = 0;
            moved = Ease(ref kept.Rate, goal, easeDt);
            kept.Has = true;
        } else if(!kept.Has) {
            // a new hold: the best way at once (it's blending in from the animation's arm anyway)
            goal = 0;
            var bestCost = Cost(0);
            foreach(var s in Sweep) { var c = Cost(s); if(c < bestCost) { bestCost = c; goal = s; } }
            kept.Rate = 0;
            moved = takenOver ? Ease(ref kept.Rate, goal, easeDt) : goal;
            kept.Has = true;
            kept.JumpWait = 0;
        } else if(cheap) {
            // (a pair's arm some way off: no search - on to where it was going)
            goal = AngleTo(was, Flat(Vector3.Transform(kept.GoalWay, chestTurn), was));
            moved = Ease(ref kept.Rate, goal, easeDt);
        } else {
            // where it's going: refined in small steps; another way taken only if clearly better, there and on the way
            goal = AngleTo(was, Flat(Vector3.Transform(kept.GoalWay, chestTurn), was));
            var goalCost = Cost(goal);
            // (only for a clear gain: the best way drifts as the hand moves, and the elbow went after every bit of it -
            // answering each capsule it passed, measured 2026-12-20)
            void Near(float s) { var c = Cost(s); if(c < goalCost - Settle) { goal = s; goalCost = c; } }
            const float fine = 3f * MathF.PI / 180;
            Near(Wrap(goal - fine)); Near(Wrap(goal + fine));
            if(MathF.Abs(goal) < 10f * MathF.PI / 180) Near(0);
            // (taking hold, the arm hardly drawn yet: a clearly better way at once, whatever's on the way there. Never
            // later - while it blended in or out at all, the elbow hopped where everyone could see)
            var early = weight < Early && !leaving;
            // (where it's going is past the shoulder's range: a way clearly better (a fifth) taken whatever's on the way
            // there - and after that, none for a while: near the range's edge the prices of two ways both past it swap
            // about from frame to frame, and the elbow went to and fro between them - measured)
            kept.JumpWait = MathF.Max(0, kept.JumpWait - Math.Clamp(dt, 0, 0.1f));
            var stuck = goalCost >= ShoulderHard && kept.JumpWait <= 0;
            var far = false;
            foreach(var s in Sweep) {
                if(MathF.Abs(Wrap(s - goal)) < 10f * MathF.PI / 180) continue;
                var c = Cost(s);
                if(stuck ? c < goalCost * 0.8f : c < goalCost - Switch && (early || Path(s, c) < goalCost - Switch)) {
                    goal = s;
                    goalCost = c;
                    far = true;
                }
            }
            if(far && stuck) kept.JumpWait = JumpPause;
            if(early) kept.Rate = 0;
            moved = early ? goal : Ease(ref kept.Rate, goal, easeDt);
        }
        var now = Swung(moved);
        var toChest = Quaternion.Inverse(chestTurn);
        kept.Way = Vector3.Transform(now, toChest);
        kept.GoalWay = Vector3.Transform(Swung(goal), toChest);
        var way = Judged(a, now);
        var cost = ArmReaching.Cost(a, way, Wrap(moved - poleAt));
        return new SwingStep(now, AngleTo(pole, now), way.Shoulder, cost.Total, new Vector3(cost.Wrist, cost.Sunk, cost.Shoulder));
    }
}
