using System;
using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace GrabbySlappy;

// Where the elbow, the shoulder, the collarbone and the upper body go for a hand held anywhere round the body: worked out
// offline for a grid of places (HandPlaceData.cs - "Hand pos object logic"), blended here, the arm then put exactly on the
// place, its elbow swung to where the wrist is easiest. One circle to drag: the elbow follows. Pure - no bones here; the bones
// are turned in HandPlaceArm.cs. All of it the LEFT arm's, x to its own side, y up, z ahead, in metres of the arm it was
// worked out for (Arm long); the right arm is the same, mirrored.
internal static partial class HandPlace {
    internal const float Upper = .2492f, Fore = .2112f, Arm = Upper + Fore;
    internal const float GripAlong = .060f, GripOut = .028f;   // (the middle of what's held, off the wrist: along the hand, out of the palm)
    private const float D = MathF.PI / 180;
    private const float Hold = .03f;                           // (how thick what's held is, round the hand)
    internal static readonly Vector3 Shoulder = new(.1177f, 1.2934f, -.0137f);
    private static readonly Vector3 Collar = new(.0237f, 1.2639f, -.0193f), Waist = new(0, 1.06f, -.005f);

    // one arm's joints: body twist, lean, side; collarbone lift, forward; the upper arm's swing (its axis x, z, as long as its
    // angle) and turn; the elbow; the forearm's turn; the wrist's bend, sideways - radians
    internal const int Twist = 0, Lean = 1, Side = 2, Lift = 3, Forward = 4, SwingX = 5, SwingZ = 6, Turn = 7, Elbow = 8, Pronate = 9, Bend = 10, Sideways = 11, Joints = 12;

    private readonly struct Rot(Vector3 x, Vector3 y, Vector3 z) {
        private readonly Vector3 X = x, Y = y, Z = z;          // (its columns)
        public Vector3 On(Vector3 v) => X * v.X + Y * v.Y + Z * v.Z;
        public Vector3 Back(Vector3 v) => new(Vector3.Dot(X, v), Vector3.Dot(Y, v), Vector3.Dot(Z, v));
        public static Rot operator *(in Rot a, in Rot b) => new(a.On(b.X), a.On(b.Y), a.On(b.Z));
        public static Rot AboutX(float t) { var (s, c) = MathF.SinCos(t); return new(Vector3.UnitX, new(0, c, s), new(0, -s, c)); }
        public static Rot AboutY(float t) { var (s, c) = MathF.SinCos(t); return new(new(c, 0, -s), Vector3.UnitY, new(s, 0, c)); }
        public static Rot AboutZ(float t) { var (s, c) = MathF.SinCos(t); return new(new(c, s, 0), new(-s, c, 0), Vector3.UnitZ); }
        public static Rot About(Vector3 a, float t) {
            var l = a.Length();
            if(l < 1e-9f) return new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
            a /= l;
            var (s, c) = MathF.SinCos(t);
            var k = 1 - c;
            return new(new(c + a.X * a.X * k, a.Y * a.X * k + a.Z * s, a.Z * a.X * k - a.Y * s), new(a.X * a.Y * k - a.Z * s, c + a.Y * a.Y * k, a.Z * a.Y * k + a.X * s),
                new(a.X * a.Z * k + a.Y * s, a.Y * a.Z * k - a.X * s, c + a.Z * a.Z * k));
        }
    }

    internal struct Posed {
        public Vector3 Shoulder, Elbow, Wrist, Grip, Fingers, Palm;
        public float Raise, Plane;                             // (the upper arm: how far it's raised, which way)
    }

    private static Vector3 Unit(Vector3 v) { var l = v.Length(); return l < 1e-9f ? -Vector3.UnitY : v / l; }
    private static float Angle(float cos) => MathF.Acos(Math.Clamp(cos, -1f, 1f));

    private static Rot Torso(ReadOnlySpan<float> q) => Rot.AboutY(-q[Twist]) * (Rot.AboutX(q[Lean]) * Rot.AboutZ(-q[Side]));

    private static Vector3 ShoulderOf(ReadOnlySpan<float> q, in Rot torso) {
        var collar = Rot.AboutY(-q[Forward]) * Rot.AboutZ(q[Lift]);
        return Waist + torso.On(Collar - Waist) + torso.On(collar.On(Shoulder - Collar));
    }

    internal static Posed Pose(ReadOnlySpan<float> q) { var torso = Torso(q); return Pose(q, torso, ShoulderOf(q, torso)); }

    private static Posed Pose(ReadOnlySpan<float> q, in Rot torso, Vector3 shoulder) {
        var p = new Posed { Shoulder = shoulder };
        var axis = new Vector3(q[SwingX], 0, q[SwingZ]);
        p.Raise = axis.Length();
        var swing = Rot.About(axis, p.Raise);
        var down = swing.On(-Vector3.UnitY);
        p.Plane = MathF.Atan2(down.Z, down.X);
        p.Elbow = shoulder + torso.On(down) * Upper;
        var fore = torso * (swing * (Rot.AboutY(-q[Turn]) * Rot.AboutX(-q[Elbow])));
        p.Wrist = p.Elbow + fore.On(-Vector3.UnitY) * Fore;
        var hand = fore * (Rot.AboutY(-q[Pronate]) * (Rot.AboutZ(-q[Bend]) * Rot.AboutX(-q[Sideways])));
        p.Fingers = hand.On(-Vector3.UnitY);
        p.Palm = hand.On(-Vector3.UnitX);
        p.Grip = p.Wrist + p.Fingers * GripAlong + p.Palm * GripOut;
        return p;
    }

    // ---- how easy it is

    private static float Smooth(float x, float a, float b) { var t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }

    // (how far the upper arm goes up, by the way it's raised: 0 out to the side, 90 ahead, 180 across, -90 back)
    private static readonly float[] WayAt = { -180, -135, -90, -45, 0, 45, 90, 115, 135, 180 };
    private static readonly float[] MostUp = { 18, 28, 52, 85, 165, 172, 170, 125, 75, 18 }, EasyUp = { 8, 14, 28, 45, 80, 95, 90, 70, 42, 8 };
    private static (float Most, float Easy) RaiseLimits(float plane) {
        while(plane > 180) plane -= 360;
        while(plane <= -180) plane += 360;
        for(var i = 0; i < 9; i++) {
            if(plane > WayAt[i + 1]) continue;
            var t = Math.Clamp((plane - WayAt[i]) / (WayAt[i + 1] - WayAt[i]), 0f, 1f);
            t = t * t * (3 - 2 * t);
            return (MostUp[i] + (MostUp[i + 1] - MostUp[i]) * t, EasyUp[i] + (EasyUp[i + 1] - EasyUp[i]) * t);
        }
        return (MostUp[9], EasyUp[9]);
    }

    // (the collarbone goes with the arm: up as it's raised, forward as it reaches ahead or across, back as it goes back)
    private static (float Lift, float Forward) Rhythm(float raise, float plane) {
        var e = raise / D;
        var s = MathF.Sin(MathF.Min(raise, MathF.PI / 2));
        var ahead = MathF.Sin(plane);
        var across = -MathF.Cos(plane);
        return (26 * Smooth(e, 25, 160) * D,
            ((ahead > 0 ? 11 * ahead : 14 * ahead) + (ahead > 0 && across > 0 ? 8 * across : 0)) * s * (1 - .6f * Smooth(e, 95, 160)) * D);
    }

    private readonly record struct Block(Vector3 A, Vector3 B, float R, float R2, bool Chest);
    private static readonly Block[] Blocks = {
        new(new(-.05f, .96f, -.012f), new(.05f, .96f, -.012f), .105f, .105f, false), new(new(-.03f, 1.07f, 0), new(.03f, 1.07f, 0), .092f, .092f, true),
        new(new(-.045f, 1.18f, -.02f), new(.045f, 1.18f, -.02f), .092f, .092f, true), new(new(-.05f, 1.25f, -.02f), new(.05f, 1.25f, -.02f), .075f, .075f, true),
        new(new(.055f, 1.18f, .075f), new(.055f, 1.18f, .075f), .068f, .068f, true), new(new(-.055f, 1.18f, .075f), new(-.055f, 1.18f, .075f), .068f, .068f, true),
        new(new(0, 1.31f, -.012f), new(0, 1.40f, 0), .05f, .05f, true), new(new(0, 1.47f, .01f), new(0, 1.53f, -.005f), .095f, .095f, true),
        new(new(.08f, .90f, .009f), new(.08f, .54f, .02f), .088f, .06f, false), new(new(-.08f, .90f, .009f), new(-.08f, .54f, .02f), .088f, .06f, false),
        // (the shoulders: only for keeping what's held clear - the arm hangs off one of them)
        new(Collar, Shoulder, .05f, .045f, true), new(new(-Collar.X, Collar.Y, Collar.Z), new(-Shoulder.X, Shoulder.Y, Shoulder.Z), .05f, .045f, true),
    };
    private const int ArmBlocks = 10;

    /// <summary>The body's blocks where the chest's turn has them.</summary>
    private static void Turned(in Rot torso, Span<Vector3> ends) {
        for(var i = 0; i < ArmBlocks; i++) {
            ref readonly var b = ref Blocks[i];
            ends[i * 2] = b.Chest ? Waist + torso.On(b.A - Waist) : b.A;
            ends[i * 2 + 1] = b.Chest ? Waist + torso.On(b.B - Waist) : b.B;
        }
    }

    /// <summary>How far a limb (from a, ra thick, to b, rb thick) is off a block of the body: less than 0 in it.</summary>
    private static float Off(Vector3 a, Vector3 b, float ra, float rb, ReadOnlySpan<Vector3> ends, int block) {
        Vector3 c = ends[block * 2], e = ends[block * 2 + 1], d1 = b - a, d2 = e - c, r = a - c;
        float aa = Vector3.Dot(d1, d1), ee = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r), cc = Vector3.Dot(d1, r), s, t;
        if(ee < 1e-10f) { t = 0; s = aa < 1e-10f ? 0 : Math.Clamp(-cc / aa, 0f, 1f); }
        else if(aa < 1e-10f) { s = 0; t = Math.Clamp(f / ee, 0f, 1f); }
        else {
            var bb = Vector3.Dot(d1, d2);
            var den = aa * ee - bb * bb;
            s = den > 1e-10f ? Math.Clamp((bb * f - cc * ee) / den, 0f, 1f) : 0;
            t = (bb * s + f) / ee;
            if(t < 0) { t = 0; s = Math.Clamp(-cc / aa, 0f, 1f); }
            else if(t > 1) { t = 1; s = Math.Clamp((bb - cc) / aa, 0f, 1f); }
        }
        ref readonly var k = ref Blocks[block];
        return Vector3.Distance(a + d1 * s, c + d2 * t) - (ra + (rb - ra) * s) - (k.R + (k.R2 - k.R) * t);
    }

    // (0 in the easy range, 1 at the end of it, then a lot more for every degree past)
    private static float Strain(float x, float lo, float hi, float easyLo, float easyHi) {
        var o = x > easyHi ? (x - easyHi) / (hi - easyHi) : x < easyLo ? (easyLo - x) / (easyLo - lo) : 0;
        var past = x > hi ? x - hi : x < lo ? lo - x : 0;
        o += past / D * .8f;
        return o * o;
    }

    private static float Sq(float x) => x * x;

    /// <summary>How uneasy an arm is (a few: easy; over 25: something's at its end), and how deep it's in the body (metres).</summary>
    private static (float Cost, float Deep) Uneasy(ReadOnlySpan<float> q, in Posed p, ReadOnlySpan<Vector3> ends) {
        var c = Sq(q[Twist] / D * .045f) + Sq(q[Lean] / D * .075f) + Sq(q[Side] / D * .085f)
            + Strain(q[Twist], -45 * D, 45 * D, -25 * D, 25 * D) + Strain(q[Lean], -12 * D, 40 * D, -4 * D, 15 * D) + Strain(q[Side], -20 * D, 20 * D, -8 * D, 8 * D);
        var (lift, forward) = Rhythm(p.Raise, p.Plane);
        c += Sq((q[Lift] - lift) / D * .13f) + Sq((q[Forward] - forward) / D * .13f) + Strain(q[Lift], -8 * D, 40 * D, -4 * D, 30 * D) + Strain(q[Forward], -22 * D, 30 * D, -15 * D, 20 * D);
        var up = p.Raise / D;
        var (most, easy) = RaiseLimits(p.Plane / D);
        if(up > easy) c += Sq((up - easy) / (most - easy) * 1.1f);
        if(up > most) c += Sq((up - most) * .8f);
        c += Sq((1 - MathF.Cos(p.Raise)) * 1.15f);             // (the arm's own weight: the elbow hangs)
        // (the turn of the upper arm about itself: how much there is depends how high it's raised)
        float hi = (75 - 15 * Smooth(up, 60, 150)) * D, lo = -(70 - 25 * Smooth(up, 100, 170)) * D;
        c += Sq((q[Turn] - 15 * D) / D * .012f) + Strain(q[Turn], lo, hi, -25 * D, 50 * D) + Strain(q[Elbow], 2 * D, 148 * D, 12 * D, 115 * D) + Sq((q[Elbow] - 70 * D) / D * .003f)
            + Sq((q[Pronate] - 10 * D) / D * .012f) + Strain(q[Pronate], -85 * D, 80 * D, -45 * D, 50 * D) + Sq(q[Bend] / D * .022f) + Strain(q[Bend], -65 * D, 68 * D, -32 * D, 35 * D)
            + Sq(q[Sideways] / D * .035f) + Strain(q[Sideways], -33 * D, 20 * D, -15 * D, 9 * D);
        var middle = p.Shoulder + (p.Elbow - p.Shoulder) * .5f;
        var tips = p.Wrist + p.Fingers * .10f;
        var least = 0f;
        for(var i = 0; i < ArmBlocks; i++) {
            float a = Off(middle, p.Elbow, .036f, .036f, ends, i), b = Off(p.Elbow, p.Wrist, .036f, .026f, ends, i), h = Off(p.Wrist, tips, .026f, .040f, ends, i),
                o = Off(p.Grip, p.Grip, Hold, Hold, ends, i);
            if(a < 0) c += Sq(a * 350);
            if(b < .004f) c += Sq((b - .004f) * 350);
            if(h < .004f) c += Sq((h - .004f) * 350);
            if(o < 0) c += Sq(o * 350);
            least = MathF.Min(least, MathF.Min(a, MathF.Min(b, h)));
        }
        return (c, -least);
    }

    /// <summary>How uneasy an arm is, and how deep in the body (metres).</summary>
    internal static (float Cost, float Deep) Uneasy(ReadOnlySpan<float> q) {
        var torso = Torso(q);
        Span<Vector3> ends = stackalloc Vector3[ArmBlocks * 2];
        Turned(torso, ends);
        return Uneasy(q, Pose(q, torso, ShoulderOf(q, torso)), ends);
    }

    /// <summary>How many degrees its worst joint is past what it does (0: none).</summary>
    internal static float Past(ReadOnlySpan<float> q) {
        var axis = new Vector3(q[SwingX], 0, q[SwingZ]);
        var up = axis.Length();
        var down = Rot.About(axis, up).On(-Vector3.UnitY);
        up /= D;
        var o = MathF.Max(0, up - RaiseLimits(MathF.Atan2(down.Z, down.X) / D).Most);
        void Over(float x, float lo, float hi) => o = MathF.Max(o, MathF.Max(x / D - hi, lo - x / D));
        Over(q[Turn], -(70 - 25 * Smooth(up, 100, 170)), 75 - 15 * Smooth(up, 60, 150));
        Over(q[Elbow], 0, 148);
        Over(q[Pronate], -85, 80);
        Over(q[Bend], -65, 68);
        Over(q[Sideways], -33, 20);
        Over(q[Lift], -8, 40);
        Over(q[Forward], -22, 30);
        return o;
    }

    // ---- the arm on the place

    /// <summary>The joints of an arm with its elbow, wrist and hand there (the body's and the collarbone's as given).</summary>
    private static void AnglesOf(in Rot torso, Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 fingers, Vector3 palm, Span<float> q) {
        Vector3 d = torso.Back(Unit(elbow - shoulder)), g = torso.Back(Unit(wrist - elbow));
        var axis = Vector3.Cross(-Vector3.UnitY, d);
        var l = axis.Length();
        axis = l < 1e-6f ? Vector3.UnitX : axis / l;
        var e = Angle(-d.Y);
        q[SwingX] = axis.X * e;
        q[SwingZ] = axis.Z * e;
        var swing = Rot.About(axis, e);
        var h = swing.Back(g);
        q[Elbow] = Angle(-h.Y);
        q[Turn] = q[Elbow] < .02f ? .2f : MathF.Atan2(-h.X, h.Z);
        var fore = torso * (swing * (Rot.AboutY(-q[Turn]) * Rot.AboutX(-q[Elbow])));
        Vector3 a = fore.Back(fingers), b = fore.Back(palm);
        q[Bend] = MathF.Asin(Math.Clamp(b.Y, -1f, 1f));
        q[Sideways] = MathF.Atan2(Vector3.Cross(b, a).Y, -a.Y);
        q[Pronate] = MathF.Atan2(-b.Z, -b.X);
    }

    /// <summary>The arm put with what it holds at a place: the body's and the collarbone's turn, the elbow's way and the hand's
    /// turn given - the elbow swung up to so far either way of that, to where it's easiest. The wrist stops at its ends, and what's
    /// held turns with it by as little as that takes. Returns how far it swung; the cost out.</summary>
    internal static float Give(Vector3 at, ReadOnlySpan<float> row, Vector3 fingers, Vector3 palm, float swing, float was, float keep, Span<float> best, out float bestCost) {
        Span<float> q = stackalloc float[Joints];
        row[..5].CopyTo(q);
        var torso = Torso(q);
        var shoulder = ShoulderOf(q, torso);
        Span<Vector3> ends = stackalloc Vector3[ArmBlocks * 2];
        Turned(torso, ends);
        var elbowWay = new Vector3(row[5], row[6], row[7]);
        Vector3 f0 = Unit(fingers), n0 = Unit(palm - f0 * Vector3.Dot(palm, f0));
        // (3 degrees apart; all the way round: 8 apart, then closer in round the easiest)
        var n = swing <= 0 ? 0 : swing > 90 * D ? 22 : 12;
        var closer = n > 12 ? 4 : 0;
        var easiest = 1e30f;
        float swung = 0f, middle = 0f;
        for(var i = -n; i <= n + closer; i++) {
            if(i == n + 1) middle = swung;
            var s = i > n ? middle + swing / n * (i - n is 1 ? -.5f : i - n is 2 ? .5f : i - n is 3 ? -.25f : .25f) : n > 0 ? swing * i / n : 0;
            Vector3 f = f0, p = n0;
            Posed posed = default;
            for(var round = 0; round < 5; round++) {
                var toWrist = at - f * GripAlong - p * GripOut - shoulder;
                var l = toWrist.Length();
                toWrist = l > 1e-6f ? toWrist / l : -Vector3.UnitY;
                l = Math.Clamp(l, .075f, Arm * .999f);
                var cos = (Upper * Upper + l * l - Fore * Fore) / (2 * Upper * l);
                var sin = MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
                var e = Unit(elbowWay - toWrist * Vector3.Dot(elbowWay, toWrist));
                if(s != 0) { var (sn, cs) = MathF.SinCos(s); e = e * cs + Vector3.Cross(toWrist, e) * sn; }
                AnglesOf(torso, shoulder, shoulder + toWrist * (Upper * cos) + e * (Upper * sin), shoulder + toWrist * l, f, p, q);
                float turn = q[Pronate], bend = q[Bend], side = q[Sideways];
                q[Pronate] = Math.Clamp(turn, -75 * D, 70 * D);
                q[Bend] = Math.Clamp(bend, -58 * D, 60 * D);
                q[Sideways] = Math.Clamp(side, -28 * D, 17 * D);
                posed = Pose(q, torso, shoulder);
                if(MathF.Abs(turn - q[Pronate]) + MathF.Abs(bend - q[Bend]) + MathF.Abs(side - q[Sideways]) < .5f * D) break;
                f = posed.Fingers;
                p = posed.Palm;
            }
            var turned = (Angle(Vector3.Dot(f0, posed.Fingers)) + Angle(Vector3.Dot(n0, posed.Palm))) / D;
            var cost = Sq(s / D * .03f) + Sq((s - was) / D * keep) + Sq(turned * .04f) + Sq(300 * Vector3.Distance(posed.Grip, at)) * .3f;
            if(cost >= easiest) continue;
            cost += Uneasy(q, posed, ends).Cost;
            if(cost >= easiest) continue;
            easiest = cost;
            swung = s;
            q.CopyTo(best);
        }
        bestCost = easiest;
        return swung;
    }

    // ---- the tables

    internal const int CountX = 14, CountY = 18, CountZ = 16, Columns = 14;
    private const float Cell = .07f;
    private static readonly Vector3 First = new(-.42f, -.63f, -.49f);
    private static readonly Lazy<(float[][] Rows, bool[][] InReach)> Tables = new(Unpack);

    /// <summary>(Off the main thread, as the plugin loads) the tables read ahead of the first hand moved.</summary>
    internal static void Load() => _ = Tables.Value;

    private static (float[][], bool[][]) Unpack() {
        using var from = new DeflateStream(new MemoryStream(Convert.FromBase64String(Packed)), CompressionMode.Decompress);
        const int places = CountX * CountY * CountZ;
        var rows = new[] { new float[places * Columns], new float[places * Columns] };
        var inReach = new[] { new bool[places], new bool[places] };
        byte[] lo = new byte[places], hi = new byte[places];
        for(var t = 0; t < 2; t++) {
            for(var c = 0; c < Columns; c++) {
                from.ReadExactly(lo);
                if(c < 5) from.ReadExactly(hi);
                short was = 0;
                for(var i = 0; i < places; i++) {
                    if(c < 5) { was += (short)(lo[i] | hi[i] << 8); rows[t][i * Columns + c] = was * .1f * D; }
                    else { was = (sbyte)(was + lo[i]); rows[t][i * Columns + c] = was * .01f; }
                }
            }
            from.ReadExactly(lo);
            for(var i = 0; i < places; i++) inReach[t][i] = lo[i] != 0;
        }
        return (rows, inReach);
    }

    private static int Index(int x, int y, int z) => (x * CountY + y) * CountZ + z;

    /// <summary>One of the places round this one (0-7) in a table, as it is.</summary>
    internal static ReadOnlySpan<float> Corner(int table, Vector3 at, int corner) {
        var u = Vector3.Clamp((at - Shoulder - First) / Cell, Vector3.Zero, new Vector3(CountX - 1.0001f, CountY - 1.0001f, CountZ - 1.0001f));
        return Tables.Value.Rows[table].AsSpan(Index((int)u.X + (corner & 1), (int)u.Y + (corner >> 1 & 1), (int)u.Z + (corner >> 2)) * Columns, Columns);
    }

    /// <summary>Is a place one this table has an arm for, or just off it.</summary>
    internal static bool Near(int table, Vector3 at) {
        var u = Vector3.Clamp((at - Shoulder - First) / Cell, Vector3.Zero, new Vector3(CountX - 1, CountY - 1, CountZ - 1));
        return Tables.Value.InReach[table][Index((int)MathF.Round(u.X), (int)MathF.Round(u.Y), (int)MathF.Round(u.Z))];
    }

    /// <summary>A table's arm for a place: the eight round it blended, less those whose elbow points another way than last
    /// frame's (<paramref name="elbow"/>) - half of one and half of its opposite is a broken arm.</summary>
    internal static void Look(int table, Vector3 at, Vector3? elbow, Span<float> row) {
        var u = Vector3.Clamp((at - Shoulder - First) / Cell, Vector3.Zero, new Vector3(CountX - 1.0001f, CountY - 1.0001f, CountZ - 1.0001f));
        var t = u - new Vector3((int)u.X, (int)u.Y, (int)u.Z);
        Span<float> shares = stackalloc float[8], alike = stackalloc float[8];
        var most = 0;
        for(var i = 0; i < 8; i++) {
            shares[i] = ((i & 1) != 0 ? t.X : 1 - t.X) * ((i & 2) != 0 ? t.Y : 1 - t.Y) * ((i & 4) != 0 ? t.Z : 1 - t.Z);
            if(shares[i] > shares[most]) most = i;
        }
        static Vector3 Way(ReadOnlySpan<float> r) => new(r[5], r[6], r[7]);
        var reference = Unit(elbow ?? Way(Corner(table, at, most)));
        float sum = 0, best = -2;
        for(var i = 0; i < 8; i++) {
            alike[i] = Vector3.Dot(Unit(Way(Corner(table, at, i))), reference);
            best = MathF.Max(best, alike[i]);
            sum += shares[i] * Math.Clamp((alike[i] - .2f) / .4f, 0f, 1f);
        }
        var none = sum < .02f;
        sum = 0;
        for(var i = 0; i < 8; i++) sum += shares[i] *= none ? MathF.Exp(8 * (alike[i] - best)) : Math.Clamp((alike[i] - .2f) / .4f, 0f, 1f);
        row.Clear();
        for(var i = 0; i < 8; i++) {
            if(shares[i] <= 0) continue;
            var corner = Corner(table, at, i);
            var share = shares[i] / sum;
            for(var c = 0; c < Columns; c++) row[c] += corner[c] * share;
        }
    }

    // ---- where it may be

    /// <summary>How far a place is off the body (less <paramref name="room"/>): less than 0 in it.</summary>
    internal static float Clear(Vector3 at, float room) {
        var least = 9f;
        foreach(ref readonly var b in Blocks.AsSpan()) {
            var along = b.B - b.A;
            var t = Math.Clamp(Vector3.Dot(at - b.A, along) / MathF.Max(along.LengthSquared(), 1e-9f), 0f, 1f);
            least = MathF.Min(least, Vector3.Distance(at, b.A + along * t) - (b.R + (b.R2 - b.R) * t) - room);
        }
        return least;
    }

    private static Vector3 OutOf(Vector3 at, float room) {
        const float h = .003f;
        return Unit(new Vector3(Clear(at + Vector3.UnitX * h, room) - Clear(at - Vector3.UnitX * h, room),
            Clear(at + Vector3.UnitY * h, room) - Clear(at - Vector3.UnitY * h, room), Clear(at + Vector3.UnitZ * h, room) - Clear(at - Vector3.UnitZ * h, room)));
    }

    /// <summary>A place out of the body by the shortest way.</summary>
    internal static Vector3 PushedOut(Vector3 at, float room) {
        for(var i = 0; i < 12 && Clear(at, room) is < -.0005f and var c; i++) at += OutOf(at, room) * -c;
        return at;
    }

    /// <summary>What's held going after where it's wanted: no faster than an arm goes, along the body and not through it - straight
    /// at it, round by the arm's own side.</summary>
    internal struct Follow {
        internal const float Speed = 1.2f;
        private int way;

        internal Vector3 Step(Vector3 at, Vector3 to, float dt, float room) {
            var d = to - at;
            var l = d.Length();
            if(l < 1e-5f) return at;
            var move = d / l * MathF.Min(l < .05f ? l * (1 - MathF.Exp(-dt / .05f)) : l, Speed * dt);
            var clear = Clear(at, room);
            if(clear < .02f) {
                var outward = OutOf(at, room);
                var into = Vector3.Dot(move, outward);
                // (only a step that'd go in: one that just comes up to the skin is let be - it ends where it's put)
                if(into < 0 && -into > MathF.Max(0, clear)) {
                    var along = move - outward * into;
                    float a = along.Length(), m = move.Length();
                    if(a < .5f * m) {
                        var round = Vector3.Cross(outward, Vector3.UnitY);
                        round = round.Length() > .1f ? Vector3.Normalize(round) : Vector3.UnitX;
                        if(way == 0) way = round.X >= 0 ? 1 : -1;
                        along = round * (way * m);
                    } else along *= m / a;
                    move = along + outward * (MathF.Max(0, -clear) * .3f);
                }
            } else way = 0;
            at += move;
            clear = Clear(at, room);
            if(clear < 0) at += OutOf(at, room) * MathF.Min(-clear, Speed * dt);
            return at;
        }
    }
}

/// <summary>One arm holding something, frame after frame: which of the two tables it's on, its joints eased to each new pose
/// with the hand kept on its place - and, where no smooth way goes (low behind the back to over the shoulder), one planned move.</summary>
internal sealed class HandPlaceArm {
    private const float D = MathF.PI / 180;
    private const int N = HandPlace.Joints;
    // (poses out to the side, ahead, up: a change-over goes by one of them when straight there is through the body)
    private static readonly float[][] By = {
        new[] { -0.07846f, -0.01509f, -0.02090f, 0.05311f, -0.08697f, 0.40419f, 0.83693f, -0.47800f, 1.57008f, 0.18847f, -0.04920f, -0.00375f },
        new[] { -0.20721f, -0.07134f, -0.05229f, 0.13495f, -0.05092f, 0.25173f, 1.24630f, -0.80251f, 1.50218f, 0.21279f, -0.15113f, -0.01216f },
        new[] { -0.18153f, -0.08433f, -0.05607f, 0.30163f, 0.05172f, -0.55394f, 1.76891f, -0.74729f, 0.83931f, 0.21561f, -0.22635f, -0.01520f },
        new[] { -0.02808f, -0.00884f, -0.00041f, 0.02051f, 0.09191f, -0.52346f, 0.51504f, -0.18567f, 1.52935f, 0.18052f, -0.03618f, -0.00158f },
        new[] { -0.11242f, 0.02086f, -0.05402f, 0.06368f, -0.16343f, 0.77012f, 0.57288f, -0.41536f, 1.13333f, 0.19059f, 0.00196f, -0.00403f },
    };

    private readonly float[] joints = new float[N], from = new float[N], goal = new float[N], overTo = new float[N];
    private bool known, hasElbow;
    private int side = -1;
    private Vector3 elbow;       // (the table's elbow way last frame)
    private float swing, on = 1;
    private bool over;           // (a change-over going: from, by way of, how far, how long)
    private float[]? by;
    private float overAt, overLong;

    internal ReadOnlySpan<float> Now => joints;
    internal bool Over => over || on < .5f;
    internal int Overs { get; private set; }

    /// <summary>Afresh: the next step is there at once.</summary>
    internal void Reset() { known = hasElbow = over = false; side = -1; swing = 0; on = 1; }

    /// <summary>How the hand is turned at a place if nobody's said.</summary>
    internal (Vector3 Fingers, Vector3 Palm) Natural(Vector3 at) {
        Span<float> row = stackalloc float[HandPlace.Columns];
        var table = side >= 0 && HandPlace.Near(side, at) ? side : HandPlace.Near(0, at) ? 0 : HandPlace.Near(1, at) ? 1 : 0;
        HandPlace.Look(table, at, null, row);
        return (new Vector3(row[8], row[9], row[10]), new Vector3(row[11], row[12], row[13]));
    }

    // (a near look first, 35 degrees either way; all the way round only when that breaks something)
    private static float Place(Vector3 at, ReadOnlySpan<float> row, Vector3 fingers, Vector3 palm, float was, float keep, Span<float> q, out float cost) {
        static float Of(ReadOnlySpan<float> q) { var (c, deep) = HandPlace.Uneasy(q); return c + 3000 * MathF.Max(0, deep - .004f); }
        var swung = HandPlace.Give(at, row, fingers, palm, 35 * D, was, keep, q, out _);
        cost = Of(q);
        if(cost <= 25 && MathF.Abs(was) <= 36 * D) return swung;
        Span<float> other = stackalloc float[N];
        var round = HandPlace.Give(at, row, fingers, palm, 180 * D, was, keep, other, out _);
        var otherCost = Of(other);
        if(!(otherCost < cost * .7f || MathF.Abs(was) > 36 * D)) return swung;
        other.CopyTo(q);
        cost = otherCost;
        return round;
    }

    private float FarFrom(ReadOnlySpan<float> q) {
        if(!known) return 0;
        var sum = 0f;
        for(var i = 5; i < 10; i++) sum += MathF.Abs(q[i] - joints[i]);
        return .08f * sum / D;
    }

    private void Aim(Vector3 at, Vector3 fingers, Vector3 palm) {
        Span<float> row = stackalloc float[HandPlace.Columns], q = stackalloc float[N], other = stackalloc float[N];
        var picked = -1;
        var least = 0f;
        var (pickedElbow, pickedSwing) = (elbow, swing);
        for(var k = 0; k < 3; k++) {
            // (neither has one for here: the one it's on as near as it goes)
            if(k == 2 ? picked >= 0 : !HandPlace.Near(k, at)) continue;
            var table = k < 2 ? k : MathF.Max(side, 0) > 0 ? 1 : 0;
            var same = side == table;
            var (was, keep) = same && k < 2 ? (swing, .08f) : (0f, 0f);
            HandPlace.Look(table, at, same && hasElbow && k < 2 ? elbow : null, row);
            var elbowNow = new Vector3(row[5], row[6], row[7]);
            var swung = Place(at, row, fingers, palm, was, keep, q, out var cost);
            var far = FarFrom(q);
            if(cost > 25 && k < 2) {
                // (the blend broke something: each of the eight as it stands)
                for(var corner = 0; corner < 8; corner++) {
                    var own = HandPlace.Corner(table, at, corner);
                    // (outside what's in reach the table's the nearest that is: the same one, more than once)
                    var tried = false;
                    for(var before = 0; before < corner && !tried; before++) tried = own.SequenceEqual(HandPlace.Corner(table, at, before));
                    if(tried) continue;
                    own.CopyTo(row);
                    var swungToo = Place(at, row, fingers, palm, was, keep, other, out var otherCost);
                    var otherFar = FarFrom(other);
                    if(otherCost + otherFar >= (cost + far) * .7f) continue;
                    (cost, far, swung, elbowNow) = (otherCost, otherFar, swungToo, new Vector3(row[5], row[6], row[7]));
                    other.CopyTo(q);
                }
            }
            var total = cost - (same ? 12 : 0) + far;
            if(picked >= 0 && total >= least) continue;
            (picked, least, pickedElbow, pickedSwing) = (table, total, elbowNow, swung);
            q.CopyTo(goal);
        }
        (side, elbow, swing, hasElbow) = (picked, pickedElbow, pickedSwing, true);
    }

    private static void Between(ReadOnlySpan<float> a, float[]? by, ReadOnlySpan<float> b, float u, Span<float> q) {
        for(var i = 0; i < N; i++)
            q[i] = by == null ? a[i] + (b[i] - a[i]) * u : (1 - u) * (1 - u) * a[i] + 2 * u * (1 - u) * (2 * by[i] - .5f * (a[i] + b[i])) + u * u * b[i];
    }

    /// <summary>Straight there if the arm stays out of the body on the way, else by the pose that keeps it out best.</summary>
    private static float[]? Plan(ReadOnlySpan<float> a, ReadOnlySpan<float> b) {
        float[]? best = null;
        var least = float.MaxValue;
        Span<float> q = stackalloc float[N];
        for(var v = -1; v < By.Length; v++) {
            var by = v < 0 ? null : By[v];
            float deep = 0, past = 0, far = 0;
            for(var k = 1; k < 10; k++) {
                Between(a, by, b, k / 10f, q);
                deep = MathF.Max(deep, HandPlace.Uneasy(q).Deep);
                past = MathF.Max(past, HandPlace.Past(q));
            }
            for(var i = 5; i < 9; i++) far += by == null ? MathF.Abs(b[i] - a[i]) : MathF.Abs(by[i] - a[i]) + MathF.Abs(b[i] - by[i]);
            var cost = MathF.Max(0, deep - .005f) * 400 + past * .15f + far * .8f;
            if(cost < least) { least = cost; best = by; }
        }
        return best;
    }

    /// <summary>What's held at a place now, the hand turned so (as near as the wrist goes) - the joints a step on their way.</summary>
    internal void Step(Vector3 at, Vector3 fingers, Vector3 palm, float dt) {
        Aim(at, fingers, palm);
        if(!known) { goal.CopyTo(joints, 0); known = true; return; }
        if(over) {
            // (the hand's off its place meanwhile - a third to half a second - then on it again)
            var off = 1e-9f;
            for(var i = 0; i < N; i++) off = MathF.Max(off, MathF.Abs(goal[i] - overTo[i]));
            for(var i = 0; i < N; i++) overTo[i] += (goal[i] - overTo[i]) * MathF.Min(1, 600 * D * dt / off);
            overAt = MathF.Min(1, overAt + dt / overLong);
            var u = overAt * overAt * (3 - 2 * overAt);
            Between(from, by, overTo, u, joints);
            if(overAt < 1) return;
            over = false;
            off = 0;
            for(var i = 0; i < N; i++) off = MathF.Max(off, MathF.Abs(goal[i] - overTo[i]));
            on = off > 10 * D ? 0 : 1;
            return;
        }
        // 1. the joints to the new pose, joint by joint: none leaves its range on the way
        Span<float> eased = stackalloc float[N], put = stackalloc float[N];
        var share = 1 - MathF.Exp(-dt / .08f);
        var most = 1e-9f;
        for(var i = 0; i < N; i++) most = MathF.Max(most, MathF.Abs((goal[i] - joints[i]) * share));
        share *= MathF.Min(1, 400 * D * dt / most);
        for(var i = 0; i < N; i++) eased[i] = joints[i] + (goal[i] - joints[i]) * share;
        // 2. then the hand back on its place, the elbow where that has it - unless that breaks something
        var now = HandPlace.Pose(eased);
        Span<float> row = stackalloc float[8];
        eased[..5].CopyTo(row);
        var way = now.Elbow - now.Shoulder;
        (row[5], row[6], row[7]) = (way.X, way.Y, way.Z);
        HandPlace.Give(at, row, fingers, palm, 0, 0, 0, put, out _);
        var holds = HandPlace.Past(put) <= 3 && HandPlace.Uneasy(put).Deep <= MathF.Max(.012f, HandPlace.Uneasy(eased).Deep);
        for(var i = 5; i < N && holds; i++) holds = MathF.Abs(put[i] - eased[i]) < 45 * D;
        var far = 0f;
        for(var i = 5; i < 9; i++) far = MathF.Max(far, MathF.Abs(goal[i] - joints[i]));
        if(!holds && far > 50 * D) {
            joints.CopyTo(from, 0);
            goal.CopyTo(overTo, 0);
            by = Plan(joints, goal);
            (over, overAt, overLong) = (true, 0, Math.Clamp(far / (420 * D), .3f, .55f));
            Overs++;
            return;
        }
        on = Math.Clamp(on + (holds ? dt : -dt) / .12f, 0f, 1f);
        var hold = on * on * (3 - 2 * on);
        for(var i = 0; i < N; i++) joints[i] = eased[i] + (put[i] - eased[i]) * hold;
    }

    /// <summary>Is it there: nothing left to ease.</summary>
    internal bool Settled {
        get {
            if(!known || over || on < 1) return false;
            for(var i = 0; i < N; i++) if(MathF.Abs(goal[i] - joints[i]) > .001f) return false;
            return true;
        }
    }
}
