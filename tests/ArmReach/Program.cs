using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

// The hands' arm reach (source/ArmReach.cs) run on a rig taken from the game (rig.txt: a Miqo'te woman's reference pose and
// her own skin's points at rest, read 2026-12-20): which spots of her own body each hand can rest on, and how the kept
// elbow moves as a hand slides. No game needed.
internal static class Program {
    private sealed record Bone(string Name, int Parent, Vector3 T, Quaternion R) {
        public Vector3 At;
        public Quaternion Turn = Quaternion.Identity;
    }

    private sealed record Skin(int Index, Vector3 At, Vector3 Normal, string Area, string Kind);

    private static readonly Dictionary<int, Bone> Bones = new();
    private static readonly Dictionary<string, Bone> ByName = new();
    private static readonly List<Skin> Skins = new();

    // (JointLimits.cs JointLimitTable: the upper arms)
    private static readonly JointBox[] ShoulderBox = {
        new(-123.1f, 96.7f, new(-85.1f, -116.9f), new(55.4f, 67.2f)),
        new(-107.8f, 135.2f, new(-70.1f, -104.6f), new(85.8f, 68.9f)),
    };

    private static Vector3 V(string s) { var p = s.Split(','); return new(F(p[0]), F(p[1]), F(p[2])); }
    private static Quaternion Q(string s) { var p = s.Split(','); return Quaternion.Normalize(new Quaternion(F(p[0]), F(p[1]), F(p[2]), F(p[3]))); }
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    private static void Load() {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("rig.txt")!;
        using var reader = new StreamReader(stream);
        while(reader.ReadLine() is { } line) {
            var p = line.Split('|');
            if(p[0] == "bone") {
                var bone = new Bone(p[2], int.Parse(p[3]), V(p[4]), Q(p[5]));
                Bones[int.Parse(p[1])] = bone;
                ByName[bone.Name] = bone;
            } else if(p[0] == "skin") Skins.Add(new Skin(int.Parse(p[1]), V(p[2]), Vector3.Normalize(V(p[3])), p[4], p[5]));
        }
        // (her upper back is under her top - not her own skin, so not read: a flat back there instead, for the map)
        var read = Skins.ToArray();
        for(var y = 1.0f; y <= 1.33f; y += 0.035f)
            for(var x = -0.12f; x <= 0.121f; x += 0.035f) {
                var at = new Vector3(x, y, -0.09f + MathF.Abs(x) * 0.25f);
                if(!read.Any(s => s.Normal.Z < -0.3f && Vector2.Distance(new(s.At.X, s.At.Y), new(x, y)) < 0.035f)) Skins.Add(new Skin(-1, at, -Vector3.UnitZ, "None", "Made"));
            }
        // the reference pose in model space (bones come after their parents)
        foreach(var (_, bone) in Bones.OrderBy(b => b.Key)) {
            if(bone.Parent < 0) { bone.At = bone.T; bone.Turn = bone.R; continue; }
            var up = Bones[bone.Parent];
            bone.At = up.At + Vector3.Transform(bone.T, up.Turn);
            bone.Turn = Quaternion.Normalize(up.Turn * bone.R);
        }
    }

    private sealed class Arm {
        public int Side;
        public Vector3 Shoulder, Elbow, Wrist, Fingers, Normal, Palm, Front;
        public float Upper, Fore, Near, Far;
        public float Wanted;   // (the last aim: how far from the shoulder the wrist was wanted - past Far, the arm stops short)
        public ArmAsk Ask = new();
    }

    private static readonly string[] SideName = { "l", "r" };

    // (JointLimits.cs ElbowNearest: the elbow folded no further than 138 degrees and a little)
    private static float ElbowNearest(float upper, float fore) {
        var inside = MathF.PI - (138f + 10f) * MathF.PI / 180f;
        return MathF.Max(MathF.Sqrt(MathF.Max(upper * upper + fore * fore - 2f * upper * fore * MathF.Cos(inside), 0f)), MathF.Abs(upper - fore) + 0.001f);
    }

    private static Arm ArmOf(int side) {
        var s = SideName[side];
        Bone upper = ByName[$"j_ude_a_{s}"], fore = ByName[$"j_ude_b_{s}"], hand = ByName[$"j_te_{s}"], collar = ByName[$"j_sako_{s}"];
        var arm = new Arm { Side = side, Shoulder = upper.At, Elbow = fore.At, Wrist = hand.At };
        arm.Upper = Vector3.Distance(arm.Shoulder, arm.Elbow);
        arm.Fore = Vector3.Distance(arm.Elbow, arm.Wrist);
        arm.Near = ElbowNearest(arm.Upper, arm.Fore);
        arm.Far = (arm.Upper + arm.Fore) * 0.999f;
        // (Hands.cs PalmNormal / PalmCentre)
        Vector3 middle = ByName[$"j_naka_a_{s}"].At, index = ByName[$"j_hito_a_{s}"].At, little = ByName[$"j_ko_a_{s}"].At;
        arm.Fingers = middle - arm.Wrist;
        arm.Normal = Vector3.Normalize(Vector3.Cross(arm.Fingers, index - little)) * (side == 0 ? 1 : -1);
        arm.Palm = Vector3.Lerp(arm.Wrist, middle, 0.6f);
        // (Hands.cs ElbowFront)
        var restAxis = Vector3.Normalize(fore.At - upper.At);
        var forward = Vector3.UnitZ - restAxis * Vector3.Dot(Vector3.UnitZ, restAxis);
        var frontLocal = Vector3.Transform(Vector3.Normalize(forward), Quaternion.Inverse(upper.Turn));
        arm.Front = Vector3.Transform(frontLocal, upper.Turn);
        var ask = arm.Ask;
        ask.Shoulder = arm.Shoulder;
        ask.Upper = arm.Upper;
        ask.Fore = arm.Fore;
        ask.ShoulderRange = true;
        ask.ShoulderBox = ShoulderBox[side];
        ask.UpperRest = upper.R;
        ask.CollarTurn = collar.Turn;
        ask.AlongLocal = Vector3.Normalize(fore.T);
        ask.FrontLocal = frontLocal;
        ask.Forward = Vector3.UnitZ;
        ask.Capsules.AddRange(TorsoCapsule());
        return arm;
    }

    // (ElbowSwing.cs AddTorsoCapsule)
    private static (Vector3 A, Vector3 B, float R)[] TorsoCapsule() {
        var radius = 0.6f * Vector3.Distance(ByName["j_ude_a_l"].At, ByName["j_ude_a_r"].At) / 2;
        return new[] { (ByName["j_kosi"].At, ByName["j_sebo_c"].At, radius) };
    }

    private static void UseCapsules(Arm[] arms, (Vector3 A, Vector3 B, float R)[] capsules) {
        foreach(var arm in arms) { arm.Ask.Capsules.Clear(); arm.Ask.Capsules.AddRange(capsules); }
    }

    /// <summary>
    /// Her body as the capsules fitted to her skin would be (ElbowSwing.cs AddBodyCapsules, the rule of SkinSurface.cs
    /// BodyCapsules.Fit): each spine bone two side by side (one, the two's lines within 3 cm), the pelvis three, the neck,
    /// the head, each thigh one - made here
    /// from her points by height between her bones (no mesh in the rig), the arms' points left out. The arms' own capsules
    /// aren't in it: the reaching arm's are skipped, and the other one is wherever the animation has it.
    /// </summary>
    private static readonly List<string> BodyNames = new();   // (BodySet's capsules, by what they're round)

    private static (Vector3 A, Vector3 B, float R)[] BodySet() {
        float Y(string bone) => ByName[bone].At.Y;
        var arms = new List<(Vector3, Vector3)>();
        foreach(var s in SideName) {
            arms.Add((ByName[$"j_ude_a_{s}"].At, ByName[$"j_ude_b_{s}"].At));
            arms.Add((ByName[$"j_ude_b_{s}"].At, ByName[$"j_te_{s}"].At));
            arms.Add((ByName[$"j_te_{s}"].At, ByName[$"j_naka_a_{s}"].At));
        }
        var body = Skins.Where(k => k.Kind is not ("Ears" or "Tail" or "Hair") && arms.All(a => ArmReaching.SegmentDistance(k.At, a.Item1, a.Item2) > 0.07f)).Select(k => k.At).ToList();
        var set = new List<(Vector3, Vector3, float)>();
        BodyNames.Clear();
        var hips = Y("j_asi_a_l");
        var top = body.Max(p => p.Y);
        void Band(string name, float low, float high, int split, Func<Vector3, bool>? take = null) {
            var points = body.Where(p => p.Y >= low && p.Y < high && (take == null || take(p))).ToList();
            void Add((Vector3, Vector3, float) c, string what) { set.Add(c); BodyNames.Add(what); }
            if(split == 0) { Add(Fit(points, 0), name); return; }
            var left = Fit(points.Where(p => p.X < 0).ToList(), -1);
            var right = Fit(points.Where(p => p.X >= 0).ToList(), 1);
            if(right.A.X - left.A.X < 0.03f) { Add(Fit(points, 0), name); return; }
            Add(left, name + " right");
            Add(right, name + " left");
            if(split == 2) Add(Fit(points.Where(p => p.X > left.A.X && p.X < right.A.X).ToList(), 0, frontAndBack: true), name + " middle");
        }
        Band("pelvis", hips - 0.06f, Y("j_kosi"), 2);
        Band("waist", Y("j_sebo_a"), Y("j_sebo_b"), 1);
        Band("ribs", Y("j_sebo_b"), Y("j_sebo_c"), 1);
        Band("chest", Y("j_sebo_c"), Y("j_kubi"), 1);
        Band("neck", Y("j_kubi"), Y("j_kao"), 0);
        Band("head", Y("j_kao"), top + 0.01f, 0);
        Band("left thigh", hips - 0.36f, hips - 0.06f, 0, p => p.X > 0);
        Band("right thigh", hips - 0.36f, hips - 0.06f, 0, p => p.X < 0);
        return set.ToArray();
    }

    // (SkinSurface.cs FitOne, with the axis upright: across X, deep Z - the radius the 35th percentile of the outer skin's
    // envelope, in 16 bins round the line and 2.5 cm slices up it; frontAndBack: the pelvis's middle one)
    private static (Vector3 A, Vector3 B, float R) Fit(List<Vector3> points, int side, bool frontAndBack = false) {
        static float Pct(IEnumerable<float> values, float q) { var s = values.OrderBy(v => v).ToArray(); return s[Math.Clamp((int)MathF.Round(q * (s.Length - 1)), 0, s.Length - 1)]; }
        float acrossLow = Pct(points.Select(p => p.X), 0.05f), acrossHigh = Pct(points.Select(p => p.X), 0.95f);
        float deepLow = Pct(points.Select(p => p.Z), 0.05f), deepHigh = Pct(points.Select(p => p.Z), 0.95f);
        var deepMid = (deepLow + deepHigh) / 2;
        var depth = (deepHigh - deepLow) / 2;
        var acrossMid = side > 0 ? MathF.Max(acrossHigh - depth, 0) : side < 0 ? MathF.Min(acrossLow + depth, 0) : (acrossLow + acrossHigh) / 2;
        bool Counts(int k) {
            var way = (k + 0.5f) * 2 * MathF.PI / 16;
            return frontAndBack ? MathF.Abs(MathF.Sin(way)) > 0.7f : side * MathF.Cos(way) >= -0.5f;
        }
        var first = points.Min(p => p.Y);
        List<float> Envelope(float low, float high) {
            var bins = new Dictionary<int, float>();
            foreach(var p in points) {
                float x = p.X - acrossMid, z = p.Z - deepMid;
                var way = MathF.Atan2(z, x);
                if(way < 0) way += 2 * MathF.PI;
                var k = Math.Min((int)(way / (2 * MathF.PI) * 16), 15);
                var past = p.Y - Math.Clamp(p.Y, low, high);
                var far = MathF.Sqrt(past * past + x * x + z * z);
                var key = (int)((p.Y - first) / 0.025f) * 16 + k;
                bins[key] = bins.TryGetValue(key, out var was) ? MathF.Max(was, far) : far;
            }
            var counted = bins.Where(b => Counts(b.Key % 16)).Select(b => b.Value).ToList();
            return counted.Count > 0 ? counted : bins.Values.ToList();
        }
        float low = Pct(points.Select(p => p.Y), 0.05f), high = Pct(points.Select(p => p.Y), 0.95f);
        var radius = Pct(Envelope(low, high), 0.35f);
        var pull = MathF.Min(radius, MathF.Max(high - low, 0) / 4);
        low += pull;
        high -= pull;
        if(low > high) low = high = (low + high) / 2;
        radius = Pct(Envelope(low, high), 0.35f);
        return (new Vector3(acrossMid, low, deepMid), new Vector3(acrossMid, high, deepMid), radius);
    }

    /// <summary>A hand resting on a skin point: the palm just off it, flat on it, the fingers the way the arm reaches
    /// (Hands.cs: a touch without an area's hand shape). The arm's ask aimed at where that puts the wrist.</summary>
    private static void AimAt(Arm arm, Vector3 spot, Vector3 outward) {
        var palmTarget = spot + outward * 0.015f;
        var reachOn = ArmReaching.Unit(spot - arm.Shoulder, -Vector3.UnitY);
        var fingerWay = ArmReaching.Unit(reachOn - outward * Vector3.Dot(reachOn, outward), ArmReaching.Unit(Vector3.Cross(outward, Vector3.UnitX), Vector3.UnitY));
        var ask = arm.Ask;
        ask.PalmFace = -outward;
        ask.FingerWay = fingerWay;
        var turn = ArmReaching.TurnFrame(arm.Fingers, arm.Normal, fingerWay, -outward);
        var wrist = palmTarget - Vector3.Transform(arm.Palm - arm.Wrist, turn);
        arm.Wanted = Vector3.Distance(wrist, arm.Shoulder);
        ask.Aim(wrist, arm.Near, arm.Far);
        ask.Hand(arm.Elbow, arm.Wrist, arm.Front, arm.Fingers, arm.Normal);
    }

    private static ArmReached ReachOf(Arm arm, Vector3 spot, Vector3 outward) {
        AimAt(arm, spot, outward);
        return ArmReaching.Reach(arm.Ask, -Vector3.UnitY);
    }

    /// <summary>The skin point nearest a spot, facing about that way - or, none within 4 cm (she wears a top: her back's
    /// own skin isn't read), the spot itself.</summary>
    private static Skin Nearest(Vector3 at, Vector3 facing) {
        var skin = Skins.Where(s => Vector3.Dot(s.Normal, facing) > 0.3f).OrderBy(s => Vector3.DistanceSquared(s.At, at)).First();
        return Vector3.Distance(skin.At, at) <= 0.04f ? skin : new Skin(-1, at, Vector3.Normalize(facing), "None", "None");
    }

    // named spots on her own body (model space: +X her left, +Z her front), the way the skin faces there, and whether
    // each hand should get there
    private static readonly (string Name, Vector3 At, Vector3 Facing, bool Left, bool Right)[] Spots = {
        ("belly", new(0, 1.05f, 0.09f), Vector3.UnitZ, true, true),
        ("left breast", new(0.07f, 1.2f, 0.1f), Vector3.UnitZ, true, true),
        ("right breast", new(-0.07f, 1.2f, 0.1f), Vector3.UnitZ, true, true),
        ("left hip", new(0.14f, 0.95f, 0), Vector3.UnitX, true, true),
        ("right hip", new(-0.14f, 0.95f, 0), -Vector3.UnitX, true, true),
        ("right waist", new(-0.12f, 1.05f, 0.02f), -Vector3.UnitX, true, true),
        ("right hip, front", new(-0.1f, 0.95f, 0.07f), Vector3.UnitZ, true, true),
        ("left butt cheek", new(0.07f, 0.92f, -0.1f), -Vector3.UnitZ, true, true),   // (the other hand round behind you: an arm does that)
        ("left thigh, front", new(0.09f, 0.75f, 0.07f), Vector3.UnitZ, true, true),
        ("right shoulder, front", new(-0.13f, 1.3f, 0.02f), Vector3.UnitZ, true, false),
        ("left shoulder, back", new(0.12f, 1.29f, -0.09f), -Vector3.UnitZ, false, true),
        // (the back as the user slid over it 2026-12-20 with the left hand - their spots, 2 cm forward for the rest pose)
        ("back, by the spine at chest height", new(0.01f, 1.24f, -0.095f), -Vector3.UnitZ, false, false),
        ("back, right of the spine, shoulder height", new(-0.04f, 1.28f, -0.095f), -Vector3.UnitZ, false, false),
        ("back, left shoulder blade", new(0.07f, 1.22f, -0.095f), -Vector3.UnitZ, false, true),
        ("back, low", new(0.03f, 1.02f, -0.05f), -Vector3.UnitZ, true, true),
        ("left cheek of the face", new(0.06f, 1.5f, 0.07f), Vector3.UnitZ, true, true),
    };

    private static int Main(string[] args) {
        Load();
        var arms = new[] { ArmOf(0), ArmOf(1) };
        if(args.Length >= 2 && args[0] == "map") { Map(arms, args[1]); return 0; }
        if(args.Length >= 1 && args[0] == "spots") { Detail(arms); return 0; }
        if(args.Length >= 1 && args[0] == "slides") { Slides(arms, (_, _) => { }, true); return 0; }
        var failed = 0;
        void Check(bool ok, string what) {
            Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
            if(!ok) failed++;
        }
        foreach(var spot in Spots) {
            var skin = Nearest(spot.At, spot.Facing);
            for(var side = 0; side < 2; side++) {
                var wanted = side == 0 ? spot.Left : spot.Right;
                var reach = ReachOf(arms[side], skin.At, skin.Normal);
                Check(reach.Score < ArmReaching.OutPast == wanted, $"{(side == 0 ? "left" : "right")} hand, {spot.Name}: {(wanted ? "reaches" : "can't reach")} ({reach.Score:0.00})");
            }
        }
        Slide(arms[0], Check);
        BodyCapsules(arms, Check);
        Slides(arms, Check, false);
        Slap(arms, Check);
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The swing of a slap on someone's butt (source/SlapSwing.cs): one unbroken way, from wherever the arm is, on
    /// the skin at the hit - and wound up on the slapping arm's side, from behind them, beside them and in front.</summary>
    private static void Slap(Arm[] arms, Action<bool, string> check) {
        const float step = 0.0005f;
        // (straight ahead at butt height, from its right: the shoulder up and back from the spot)
        Vector3 side = -Vector3.UnitX, back = -Vector3.UnitZ, shoulder = new(-0.2f, 0.65f, -0.65f);
        // (...the body turned back with the arm: her right one, so to her right)
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -SlapSwing.Body(SlapSwing.WindTime, 0, 1));
        var wound = SlapSwing.Wound(shoulder, Vector3.Transform(side, turned), Vector3.Transform(-back, turned), Vector3.UnitY);
        check(Vector3.Distance(wound, shoulder) is > 0.4f and < 0.8f && Vector3.Dot(wound - shoulder, side) > 0.3f && Vector3.Dot(wound - shoulder, back) > 0.1f,
            FormattableString.Invariant($"slap: drawn back beside the shoulder, the elbow bent ({Vector3.Distance(wound, shoulder):0.00} of the arm)"));
        foreach(var going in new[] { false, true }) {
            var from = going ? new Vector3(0.1f, 0, -0.05f) : default;
            var (last, lastTurn) = SlapSwing.At(0, going, from, wound, side, back, Vector3.UnitY);
            if(going) check(last == from && lastTurn == 0, "slap: goes on from where the arm is");
            float jump = 0, turnJump = 0, nearest = float.MaxValue, fastestAt = 0, fastest = 0;
            for(var t = step; t < SlapSwing.Over + 0.1f; t += step) {
                var (off, turn) = SlapSwing.At(t, going, from, wound, side, back, Vector3.UnitY);
                var moved = Vector3.Distance(off, last);
                if(moved > fastest) (fastest, fastestAt) = (moved, t);
                jump = MathF.Max(jump, moved);
                turnJump = MathF.Max(turnJump, MathF.Abs(turn - lastTurn));
                if(t > SlapSwing.WindTime && t < SlapSwing.HitAt - 0.01f) nearest = MathF.Min(nearest, Vector3.Dot(off, back));
                (last, lastTurn) = (off, turn);
            }
            check(jump < 0.02f && turnJump < 0.02f, FormattableString.Invariant($"slap{(going ? " from a reach" : "")}: no jump on the way ({jump:0.000} arms, {turnJump:0.000} of the hand's turn in half a ms)"));
            check(MathF.Abs(fastestAt - SlapSwing.HitAt) < 0.005f, FormattableString.Invariant($"slap{(going ? " from a reach" : "")}: fastest at the hit ({fastestAt:0.000} s of {SlapSwing.HitAt:0.000})"));
            check(nearest > 0, "slap: off the skin until the hit");
        }
        var (hit, hitTurn) = SlapSwing.At(SlapSwing.HitAt, false, default, wound, side, back, Vector3.UnitY);
        check(new Vector2(hit.X, hit.Y).Length() < 1e-3f && MathF.Abs(hit.Z) <= 0.03f && hitTurn == 0, "slap: on its spot at the hit, the palm flat on it");
        // (the body's turn: from how it was, back with the arm, on past the front, and out again with the arm)
        float bodyJump = 0, bodyMost = 0, bodyLeast = 0, body = SlapSwing.Body(0, 0.3f, 1);
        check(body == 0.3f, "slap: the body goes on from how it's turned");
        for(var t = step; t < SlapSwing.Over + 0.1f; t += step) {
            var turn = SlapSwing.Body(t, 0.3f, 1);
            bodyJump = MathF.Max(bodyJump, MathF.Abs(turn - body));
            (bodyMost, bodyLeast, body) = (MathF.Max(bodyMost, turn), MathF.Min(bodyLeast, turn), turn);
        }
        check(SlapSwing.Body(SlapSwing.HitAt, 0, 1) < 0, "slap: the body's come round past the front by the hit");
        check(bodyJump < 0.01f && bodyMost > 0.5f && bodyLeast < -0.3f && SlapSwing.Body(SlapSwing.Over + 0.1f, 0.3f, 0) == 0,
            FormattableString.Invariant($"slap: the body turns back with it and on round, no jump ({bodyMost * 180 / MathF.PI:0} to {bodyLeast * 180 / MathF.PI:0} degrees)"));
        // (the hand cocked: the fingers out to the arm's side from wherever they lie on the skin, never up over the top)
        for(var a = 0; a < 360; a += 15) {
            var lying = Vector3.Transform(Vector3.UnitY, Quaternion.CreateFromAxisAngle(-back, a * MathF.PI / 180));
            var cock = SlapSwing.Cocked(-back, lying, Vector3.UnitY, side, side);
            var angle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(cock.W), 0, 1)) * 180 / MathF.PI;
            var fingers = Vector3.Transform(lying, cock);
            if(angle > 110 || Vector3.Dot(fingers, side) < Vector3.Dot(lying, side) - 0.45f || fingers.Y > MathF.Max(lying.Y, 0.1f))
                check(false, FormattableString.Invariant($"slap: cocked from {a} degrees: turned {angle:0}, the fingers {fingers}"));
        }
        // (her own arms' size; +X her left, +Z ahead: the spot, which way its skin faces, and the side it should come from)
        foreach(var arm in arms) {
            var out1 = arm.Side == 0 ? 1f : -1f;
            var length = arm.Upper + arm.Fore;
            foreach(var (name, spot, outward, wanted) in new[] {
                ("behind them, straight ahead", new Vector3(0, 0.9f, 0.35f), -Vector3.UnitZ, out1),
                ("behind them, the far cheek", new Vector3(-out1 * 0.08f, 0.9f, 0.35f), -Vector3.UnitZ, out1),
                ("beside them, on that hand's side", new Vector3(out1 * 0.5f, 0.9f, 0.05f), -Vector3.UnitZ, -out1),
                ("facing them, round their hips", new Vector3(out1 * 0.08f, 0.9f, 0.42f), Vector3.UnitZ, out1),
            }) {
                var keep = 0;
                var way = SlapSwing.Side(spot, outward, Vector3.UnitY, arm.Shoulder, Vector3.UnitX * out1, length, ref keep);
                check(way.X * wanted > 0.99f, $"slap: {(arm.Side == 0 ? "left" : "right")} hand, {name}: from the {(wanted > 0 ? "left" : "right")}");
                var kept = SlapSwing.Side(spot + new Vector3(-wanted * 0.6f, 0, 0), outward, Vector3.UnitY, arm.Shoulder, Vector3.UnitX * out1, length, ref keep);
                check(Vector3.Dot(kept, way) > 0.99f, "slap: ...and stays on that side");
            }
        }
    }

    /// <summary>The left hand slid from the left butt cheek up the back to between the shoulder blades and back down, a
    /// centimetre a frame at 60 a second: the kept elbow never turns faster than its pace, and the reach goes out once and
    /// comes back once (no to and fro).</summary>
    private static void Slide(Arm arm, Action<bool, string> check) {
        var path = new List<Skin>();
        for(var y = 0.9f; y <= 1.3f; y += 0.01f) path.Add(Nearest(new Vector3(0.05f, y, -0.11f), -Vector3.UnitZ));
        for(var k = path.Count - 2; k >= 0; k--) path.Add(path[k]);
        var kept = new ArmSwing();
        var chest = Quaternion.Identity;
        Vector3 last = default;
        float fastest = 0, weight = 0;
        var flips = 0;
        var outNow = false;
        const float dt = 1 / 60f;
        foreach(var skin in path)
            for(var frame = 0; frame < 6; frame++) {
                AimAt(arm, skin.At, skin.Normal);
                var reach = ArmReaching.Reach(arm.Ask, -Vector3.UnitY);
                var wasOut = outNow;
                outNow = outNow ? reach.Score > ArmReaching.CalmUnder : reach.Score > ArmReaching.OutPast;
                if(outNow != wasOut) flips++;
                weight = MathF.Min(1, weight + dt / 0.25f);
                var step = ArmReaching.Follow(arm.Ask, ref kept, -Vector3.UnitY, last, chest, weight, false, false, outNow, dt);
                // (how fast the elbow itself went round the shoulder, once the hold's drawn)
                var elbow = ArmReaching.Elbow(arm.Ask, step.Pole);
                if(last != default && weight >= 1 && frame > 0) {
                    var turned = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(elbow - arm.Shoulder), Vector3.Normalize(lastElbow - arm.Shoulder)), -1, 1)) / dt * 180 / MathF.PI;
                    fastest = MathF.Max(fastest, turned);
                }
                lastElbow = elbow;
                last = step.Pole;
            }
        check(fastest <= 125, $"slide up the back and down: the elbow turns {fastest:0}°/s at most on a resting spot (pace 120)");
        check(flips == 2, $"slide up the back and down: out of reach and back {flips} times (2: once out, once back)");
    }
    private static Vector3 lastElbow;

    /// <summary>How the elbow's way went on a slide (ArmReach.cs Follow): its swing round the reach line frame by frame.</summary>
    private sealed class SlideRun {
        public readonly List<float> Theta = new();    // (degrees: the swing added up, frame by frame)
        public readonly List<float> Swing = new();    // (degrees a frame, as at 60 a second)
        public readonly Dictionary<int, string> Why = new();   // (at each frame it turned back: what made it)
        public int Over5, Switches, Frames, TurnAt = -1;   // (TurnAt: where the hand's path turns back, in Theta's frames)
        public float Most, DeepMost;
        public List<int> Reversals(float over) => ReversalsOf(Theta, over);
        public float Moved;   // (degrees: all the swing, there and back)
        public float Net => Theta.Count > 0 ? MathF.Abs(Theta[^1] - Theta[0]) : 0;
        // (the travel that goes somewhere: from turn to turn, those back over 3 degrees)
        public float Useful {
            get {
                var at = new List<int> { 0 };
                at.AddRange(Reversals(3));
                at.Add(Theta.Count - 1);
                var sum = 0f;
                for(var k = 1; k < at.Count; k++) sum += MathF.Abs(Theta[at[k]] - Theta[at[k - 1]]);
                return sum;
            }
        }
        public float SpeedChangeMost {
            get { var most = 0f; for(var k = 1; k < Swing.Count; k++) most = MathF.Max(most, MathF.Abs(Swing[k] - Swing[k - 1])); return most; }
        }
        public int Kicks { get { var n = 0; for(var k = 1; k < Swing.Count; k++) if(MathF.Abs(Swing[k] - Swing[k - 1]) > 1.5f) n++; return n; } }
        public int Still => Swing.Count(s => MathF.Abs(s) < 0.05f);
        public int Top => Swing.Count(s => MathF.Abs(s) >= 0.95f * 2);
    }

    // (where an angle turned back by more than `over` degrees: the frames of its furthest point before)
    private static List<int> ReversalsOf(List<float> theta, float over) {
        var at = new List<int>();
        if(theta.Count == 0) return at;
        var dir = 0;
        float hi = theta[0], lo = theta[0];
        int hiAt = 0, loAt = 0;
        for(var k = 1; k < theta.Count; k++) {
            var v = theta[k];
            if(v > hi) { hi = v; hiAt = k; }
            if(v < lo) { lo = v; loAt = k; }
            if(dir >= 0 && hi - v > over) {
                if(dir == 1) at.Add(hiAt);
                dir = -1;
                lo = v;
                loAt = k;
            } else if(dir <= 0 && v - lo > over) {
                if(dir == -1) at.Add(loAt);
                dir = 1;
                hi = v;
                hiAt = k;
            }
        }
        return at;
    }

    // (the arm's sinking into each capsule, summed over the points the model looks at - ArmReach.cs Depth, per capsule)
    private static float[] DepthEach(ArmAsk a, Vector3 pole) {
        var elbow = ArmReaching.Elbow(a, pole);
        var each = new float[a.Capsules.Count];
        void At(Vector3 p, float r) {
            if(Vector3.DistanceSquared(p, a.Shoulder) < a.ShoulderZone * a.ShoulderZone) return;
            var x = Math.Clamp(Vector3.Distance(p, a.Wrist) / 0.12f, 0, 1);
            for(var c = 0; c < each.Length; c++) {
                var (ca, cb, cr) = a.Capsules[c];
                var deep = cr + r - ArmReaching.SegmentDistance(p, ca, cb);
                if(deep > 0) each[c] += deep * x * x * (3 - 2 * x);
            }
        }
        for(var k = 2; k <= 5; k++) At(Vector3.Lerp(a.Shoulder, elbow, k / 5f), a.UpperR);
        for(var k = 0; k <= 4; k++) At(Vector3.Lerp(elbow, a.Wrist, k / 5f), a.ForeR);
        return each;
    }

    // (what makes the swing go the way it now goes: of the score's terms, the one that falls most that way - 3 degrees
    // either side of where it is)
    private static string WhyTurn(ArmAsk a, Vector3 now, float sign, IReadOnlyList<string> names) {
        var dir = a.Dir;
        Vector3 Turned(float deg) => Vector3.Transform(now, Quaternion.CreateFromAxisAngle(dir, deg * MathF.PI / 180));
        Vector3 there = Turned(3 * sign), back = Turned(-3 * sign);
        var (_, wristT, sunkT, shoulderT) = ArmReaching.Cost(a, ArmReaching.Judge(a, there), 0);
        var (_, wristB, sunkB, shoulderB) = ArmReaching.Cost(a, ArmReaching.Judge(a, back), 0);
        var terms = new[] { ("wrist", wristT - wristB), ("depth", sunkT - sunkB), ("shoulder", shoulderT - shoulderB) };
        var (term, fall) = terms.OrderBy(t => t.Item2).First();
        if(fall > -1e-4f) return "nothing (the way it'd have)";
        if(term != "depth") return term;
        var t2 = DepthEach(a, there);
        var b2 = DepthEach(a, back);
        var most = 0;
        for(var c = 1; c < t2.Length; c++) if(t2[c] - b2[c] < t2[most] - b2[most]) most = c;
        return $"depth ({(most < names.Count ? names[most] : "torso")})";
    }

    /// <summary>A hand slid along a path and the same way back at the pace a player drags (half a centimetre a frame), as
    /// the plugin runs it: Follow every frame at 60 a second (<paramref name="slow"/>: every 12th frame a slow one, 80 ms -
    /// the game's frames as a test drives it), the way it'd have where it was last frame (Hands.cs: steady on your own
    /// body), out of reach kept as Hands.cs keeps it.</summary>
    private static SlideRun SlideOf(Arm arm, IReadOnlyList<(Vector3 At, Vector3 Normal)> path, bool slow, IReadOnlyList<string> names, (Vector3 A, Vector3 B, float R)[] judgeBy) {
        var run = new SlideRun();
        var kept = new ArmSwing();
        Vector3 last = default;
        var outNow = false;
        float weight = 0, theta = 0, lastSign = 0;
        var frames = 0;
        const float pace = 0.005f;
        for(var k = 0; k + 1 < path.Count; k++) {
            if(k == (path.Count - 1) / 2) run.TurnAt = run.Theta.Count;
            var steps = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(path[k].At, path[k + 1].At) / pace));
            for(var f = 0; f < steps; f++) {
                var t = (float)f / steps;
                AimAt(arm, Vector3.Lerp(path[k].At, path[k + 1].At, t), Vector3.Normalize(Vector3.Lerp(path[k].Normal, path[k + 1].Normal, t)));
                var dir = arm.Ask.Dir;
                var pole = last == default ? -Vector3.UnitY : ArmReaching.Unit(last - dir * Vector3.Dot(last, dir), -Vector3.UnitY);
                var reach = ArmReaching.Reach(arm.Ask, pole);
                outNow = outNow ? reach.Score > ArmReaching.CalmUnder : reach.Score > ArmReaching.OutPast;
                var dt = slow && frames % 12 == 11 ? 0.08f : 1 / 60f;
                weight = MathF.Min(1, weight + dt / 0.25f);
                var goalWas = kept.GoalWay;
                var step = ArmReaching.Follow(arm.Ask, ref kept, pole, last, Quaternion.Identity, weight, false, false, outNow, dt);
                frames++;
                if(last != default && weight >= 1) {
                    var now = Vector3.Normalize(step.Pole);
                    var turned = MathF.Acos(Math.Clamp(Vector3.Dot(now, Vector3.Normalize(last)), -1, 1)) * 180 / MathF.PI;
                    if(turned > 5) run.Over5++;
                    run.Most = MathF.Max(run.Most, turned);
                    // (the swing round the reach line alone - the line's own turn left out - signed)
                    var swing = MathF.Atan2(Vector3.Dot(Vector3.Cross(pole, now), dir), Vector3.Dot(pole, now)) * 180 / MathF.PI;
                    theta += swing;
                    run.Moved += MathF.Abs(swing);
                    run.Theta.Add(theta);
                    run.Swing.Add(swing * (1 / 60f) / dt);
                    var sign = MathF.Abs(swing) > 0.05f ? MathF.Sign(swing) : 0;
                    if(sign != 0 && lastSign != 0 && sign != lastSign) run.Why[run.Theta.Count - 1] = WhyTurn(arm.Ask, now, sign, names);
                    if(sign != 0) lastSign = sign;
                    if(goalWas != default && MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(goalWas), Vector3.Normalize(kept.GoalWay)), -1, 1)) > 10 * MathF.PI / 180) run.Switches++;
                    // (how deep in the body, as its capsules have it, whichever the run kept out of)
                    var own = arm.Ask.Capsules.ToArray();
                    arm.Ask.Capsules.Clear();
                    arm.Ask.Capsules.AddRange(judgeBy);
                    run.DeepMost = MathF.Max(run.DeepMost, ArmReaching.Judge(arm.Ask, now).Deep);
                    arm.Ask.Capsules.Clear();
                    arm.Ask.Capsules.AddRange(own);
                    run.Frames++;
                }
                last = step.Pole;
            }
        }
        return run;
    }

    // (a slide there and the same way back, through skin points near the spots)
    private static List<(Vector3 At, Vector3 Normal)> PathThrough(IEnumerable<(Vector3 At, Vector3 Facing)> spots) {
        var path = new List<(Vector3, Vector3)>();
        foreach(var (at, facing) in spots) { var skin = Nearest(at, Vector3.Normalize(facing)); path.Add((skin.At, skin.Normal)); }
        for(var k = path.Count - 2; k >= 0; k--) path.Add(path[k]);
        return path;
    }

    // the slides, each hand on its own side (sx: +1 the left hand, her left)
    private static (string Name, List<(Vector3 At, Vector3 Normal)> Path)[] SlidePaths(int side) {
        var sx = side == 0 ? 1f : -1f;
        IEnumerable<(Vector3, Vector3)> Round(float y, int to) {
            for(var deg = 0; deg <= to; deg += 10) {
                var a = deg * MathF.PI / 180;
                yield return (new Vector3(sx * 0.14f * MathF.Sin(a), y, 0.09f * MathF.Cos(a)), new Vector3(sx * MathF.Sin(a), 0, MathF.Cos(a)));
            }
        }
        IEnumerable<(Vector3, Vector3)> Up(float x, float z, float from, float to, Vector3 facing) {
            for(var y = from; y <= to + 1e-4f; y += 0.02f) yield return (new Vector3(x, y, z), facing);
        }
        return new[] {
            ("the waist round to the back and up it", PathThrough(Round(1.0f, 160).Concat(Up(sx * 0.06f, -0.1f, 1.0f, 1.22f, -Vector3.UnitZ)))),
            ("the hip round to the back and up it", PathThrough(Round(0.93f, 160).Concat(Up(sx * 0.06f, -0.1f, 0.93f, 1.22f, -Vector3.UnitZ)))),
            ("up the back", PathThrough(Up(sx * 0.05f, -0.11f, 0.95f, 1.25f, -Vector3.UnitZ))),
            ("the thigh up over the hip to the waist", PathThrough(Up(sx * 0.135f, 0.02f, 0.72f, 1.05f, new Vector3(sx, 0, 0.15f)))),
            ("the belly round the hip to the low back", PathThrough(Round(0.97f, 165))),
        };
    }

    /// <summary>
    /// The slides with the torso's capsule and with the body's, steady at 60 a second and with slow frames. A person's
    /// elbow drifts: it starts and stops gently, turns back only where the hand's path does, and doesn't answer every bump
    /// it passes. So with the body's capsules: no turn back over 3 degrees the torso's run doesn't have there too (within a
    /// quarter of a second), the swing no more than 1.3 times what the torso's run swings from turn to turn, its speed
    /// changing at most 0.7 degrees a frame (60 a second, steady), never more than 5 degrees a frame, and the arm no
    /// deeper in the body than before (SlideDeepMost, measured 2026-12-20).
    /// <paramref name="table"/>: all of it printed, a line a run, with what made each turn back.
    /// </summary>
    private static void Slides(Arm[] arms, Action<bool, string> check, bool table) {
        var body = BodySet();
        var names = BodyNames.ToArray();
        var deepest = 0f;
        for(var side = 0; side < 2; side++)
            foreach(var (name, path) in SlidePaths(side))
                foreach(var slow in new[] { false, true }) {
                    UseCapsules(arms, TorsoCapsule());
                    var torso = SlideOf(arms[side], path, slow, new[] { "torso" }, body);
                    UseCapsules(arms, body);
                    var fitted = SlideOf(arms[side], path, slow, names, body);
                    UseCapsules(arms, TorsoCapsule());
                    deepest = MathF.Max(deepest, fitted.DeepMost);
                    var what = $"{(side == 0 ? "left" : "right")} hand, {name}{(slow ? ", slow frames" : "")}";
                    if(table) {
                        foreach(var (set, run) in new[] { ("torso", torso), ("body ", fitted) }) {
                            // (the first time it went the other way after its furthest point)
                            var causes = run.Reversals(1).Select(at => Enumerable.Range(at - 3, 90).Where(run.Why.ContainsKey).Select(k => run.Why[k]).FirstOrDefault() ?? "?")
                                .GroupBy(c => c).Select(g => $"{g.Key} {g.Count()}");
                            Console.WriteLine(FormattableString.Invariant(
                                $"  {what} | {set} | travel {run.Moved:0} net {run.Net:0} useful {run.Useful:0} | back >1° {run.Reversals(1).Count} >3° {run.Reversals(3).Count} | most {run.Most:0.0}°/frame | still {100f * run.Still / Math.Max(run.Frames, 1):0}% top {100f * run.Top / Math.Max(run.Frames, 1):0}% | speed change most {run.SpeedChangeMost:0.00}°, >1.5° {run.Kicks} | switches {run.Switches} | deepest in the body {run.DeepMost * 100:0.0} cm | turned back by: {string.Join(", ", causes)}"));
                        }
                        continue;
                    }
                    // (a turn back is the hand's when its path turns back - the elbow a second behind it at most - or the torso's run
                    // has one there too, within a quarter of a second)
                    var torsoBack = torso.Reversals(3);
                    var alone = fitted.Reversals(3).Count(at => !torsoBack.Any(t => Math.Abs(t - at) <= 15) && !(at >= fitted.TurnAt - 15 && at <= fitted.TurnAt + 60));
                    // (the swing against the torso's only where the torso's capsule keeps the arm out of the body too: over the
                    // hips and thighs it leaves it 2 to 4 cm in, and the swing round them is what the body's capsules are for)
                    var compared = torso.DeepMost < 0.01f;
                    check(alone == 0 && (!compared || fitted.Moved <= 1.3f * torso.Useful + 1) && fitted.Over5 <= torso.Over5 && (slow || fitted.SpeedChangeMost <= 0.7f && torso.SpeedChangeMost <= 0.7f),
                        FormattableString.Invariant($"slide, {what}: {alone} turns back over 3° the hand's path and the torso's run haven't; swung {fitted.Moved:0}° (the torso's {torso.Useful:0}° turn to turn{(compared ? "" : $", not compared: it leaves the arm {torso.DeepMost * 100:0.0} cm in the body")}); speed change {fitted.SpeedChangeMost:0.00}° a frame at most (the torso's {torso.SpeedChangeMost:0.00}); over 5° a frame {fitted.Over5} (the torso's {torso.Over5}); {fitted.DeepMost * 100:0.0} cm in the body at most"));
                }
        if(!table) check(deepest <= SlideDeepMost + 0.005f, FormattableString.Invariant($"slides: the arm {deepest * 100:0.0} cm in the body's capsules at the deepest (before: {SlideDeepMost * 100:0.0})"));
    }

    private const float SlideDeepMost = 0.005f;   // (the arm in the body on these slides at the deepest, Follow as it was - measured 2026-12-20)

    /// <summary>
    /// The capsules fitted to the body in place of the torso's one (ElbowSwing.cs AddBodyCapsules), over all of her skin:
    /// hardly a spot within the arm's length that a hand reached is lost (measured on this set: 5 of 843, all of them
    /// already near the limit - the far hip and the crotch with the right hand, the arm across the lower belly and the
    /// breast, which the torso's capsule didn't have), and the ways the arm takes go less far into the body as all its
    /// capsules have it. The named spots within the arm's length still go as they should. And what a reach costs.
    /// The capsule of the bone the hand rests on isn't left out: the model counts every capsule less near the hand
    /// (ArmReach.cs Depth), and leaving it out too won back 2 of the 5 spots but took the ways a third further into the body.
    /// </summary>
    private static void BodyCapsules(Arm[] arms, Action<bool, string> check) {
        var body = BodySet();
        Console.WriteLine("     the body's capsules (x y z of each end, r; cm): " + string.Join("; ", body.Select(c =>
            FormattableString.Invariant($"{c.A.X * 100:0.0} {c.A.Y * 100:0.0} {c.A.Z * 100:0.0} - {c.B.X * 100:0.0} {c.B.Y * 100:0.0} {c.B.Z * 100:0.0} r {c.R * 100:0.0}"))));
        var skins = Skins.Where(s => s.Kind is not ("Ears" or "Tail" or "Hair")).ToArray();
        // (a spot further off than the arm is long counts as reached - the arm stops short, its wrist where the body may be
        // in the way: the hips, for her knees standing. Those are counted apart)
        var reached = new bool[2, skins.Length];
        var inLength = new bool[2, skins.Length];
        var deep = new double[2];
        var ways = new int[2];
        int lost = 0, lostFar = 0, gained = 0, within = 0;
        var lostAt = new List<string>();
        for(var pass = 0; pass < 2; pass++) {
            UseCapsules(arms, pass == 0 ? TorsoCapsule() : body);
            var poles = new Vector3[2, skins.Length];
            for(var side = 0; side < 2; side++)
                for(var i = 0; i < skins.Length; i++) {
                    var reach = ReachOf(arms[side], skins[i].At, skins[i].Normal);
                    var can = reach.Score < ArmReaching.OutPast;
                    poles[side, i] = can ? reach.Pole : Vector3.Zero;
                    if(pass == 0) { reached[side, i] = can; inLength[side, i] = arms[side].Wanted <= arms[side].Far; if(can && inLength[side, i]) within++; continue; }
                    if(reached[side, i] && !can) {
                        if(!inLength[side, i]) { lostFar++; continue; }
                        lost++;
                        if(lostAt.Count < 8) lostAt.Add(FormattableString.Invariant($"{(side == 0 ? "L" : "R")} {skins[i].At.X:0.00} {skins[i].At.Y:0.00} {skins[i].At.Z:0.00}"));
                    }
                    if(!reached[side, i] && can) gained++;
                }
            // (how far the ways taken are in the body as all its capsules have it - faded near the hand, as the model counts it)
            UseCapsules(arms, body);
            for(var side = 0; side < 2; side++)
                for(var i = 0; i < skins.Length; i++) {
                    if(poles[side, i] == Vector3.Zero || !inLength[side, i]) continue;
                    AimAt(arms[side], skins[i].At, skins[i].Normal);
                    deep[pass] += ArmReaching.Judge(arms[side].Ask, poles[side, i]).Deep;
                    ways[pass]++;
                }
        }
        check(lost <= within / 100, $"the body's capsules ({body.Length}) in place of the torso's: of the {within} spots within the arm's length a hand reached, {lost} lost " +
            $"(1% at most; beyond the arm's length {lostFar} lost; {gained} gained){(lostAt.Count > 0 ? " - " + string.Join(", ", lostAt) : "")}");
        double Mean(int pass) => deep[pass] / Math.Max(ways[pass], 1) * 100;
        check(Mean(1) < Mean(0), FormattableString.Invariant($"the body's capsules: the ways the arm takes go {Mean(1):0.00} cm into the body (mean, by all its capsules), with the torso's capsule {Mean(0):0.00}"));
        foreach(var spot in Spots) {
            var skin = Nearest(spot.At, spot.Facing);
            for(var side = 0; side < 2; side++) {
                var wanted = side == 0 ? spot.Left : spot.Right;
                var reach = ReachOf(arms[side], skin.At, skin.Normal);
                if(arms[side].Wanted > arms[side].Far) { Console.WriteLine($"     the body's capsules, {(side == 0 ? "left" : "right")} hand, {spot.Name}: beyond the arm's length, not checked ({reach.Score:0.00})"); continue; }
                check(reach.Score < ArmReaching.OutPast == wanted, $"the body's capsules, {(side == 0 ? "left" : "right")} hand, {spot.Name}: {(wanted ? "reaches" : "can't reach")} ({reach.Score:0.00})");
            }
        }
        // (what a reach costs: each set warmed up, the best of three rounds over all of her skin)
        double Cost((Vector3 A, Vector3 B, float R)[] set) {
            UseCapsules(arms, set);
            var best = double.MaxValue;
            for(var round = 0; round < 4; round++) {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for(var side = 0; side < 2; side++) foreach(var skin in skins) ReachOf(arms[side], skin.At, skin.Normal);
                if(round > 0) best = Math.Min(best, clock.Elapsed.TotalMilliseconds * 1000 / (2 * skins.Length));
            }
            return best;
        }
        double torsoUs = Cost(TorsoCapsule()), bodyUs = Cost(body);
        Console.WriteLine(FormattableString.Invariant($"     a reach (Reach, all ways round): {torsoUs:0.0} µs with the torso's capsule, {bodyUs:0.0} µs with the body's {body.Length} ({bodyUs / torsoUs:0.00} times)"));
        UseCapsules(arms, TorsoCapsule());
    }

    private static void Detail(Arm[] arms) {
        foreach(var spot in Spots) {
            var skin = Nearest(spot.At, spot.Facing);
            Console.WriteLine($"{spot.Name}: skin {skin.Index} at {skin.At.X:0.000} {skin.At.Y:0.000} {skin.At.Z:0.000} facing {skin.Normal.X:0.00} {skin.Normal.Y:0.00} {skin.Normal.Z:0.00} ({skin.Area}/{skin.Kind})");
            for(var side = 0; side < 2; side++) {
                var arm = arms[side];
                var reach = ReachOf(arm, skin.At, skin.Normal);
                var distance = Vector3.Distance(arm.Shoulder, arm.Ask.Wrist) + (reach.Short > 0 ? -reach.Short : 0);
                var axes = Vector3.Zero;
                if(ArmReaching.UpperTurn(arm.Ask, ArmReaching.Elbow(arm.Ask, reach.Pole), out var turn))
                    axes = ArmReaching.JointPast(arm.Ask.ShoulderBox, arm.Ask.UpperRest, arm.Ask.CollarTurn, turn, 0);
                Console.WriteLine(FormattableString.Invariant($"  {(side == 0 ? "left " : "right")}: {reach.Score:0.00}  wrist {distance * 100:0.0} from the shoulder (folds to {arm.Near * 100:0.0})  shoulder {reach.Way.Shoulder:0} (twist {axes.X:0} bendY {axes.Y:0} bendZ {axes.Z:0})  wrist bend {reach.Way.Bend * 180 / MathF.PI:0} roll {reach.Way.Roll * 180 / MathF.PI:0}  deep {reach.Way.Deep * 100:0.0}  - {ArmReaching.Why(arm.Ask, reach)}"));
                // (where the elbow is, from the shoulder: at the best way for the reach, and at the one the kept swing takes first)
                var kept = new ArmSwing();
                var step = ArmReaching.Follow(arm.Ask, ref kept, -Vector3.UnitY, default, Quaternion.Identity, 0, false, false, false, 1 / 60f);
                Vector3 e1 = ArmReaching.Elbow(arm.Ask, reach.Pole) - arm.Shoulder, e2 = ArmReaching.Elbow(arm.Ask, step.Pole) - arm.Shoulder;
                var taken = ArmReaching.Judge(arm.Ask, step.Pole);
                Console.WriteLine(FormattableString.Invariant($"         elbow from the shoulder: reach's {e1.X * 100:0} {e1.Y * 100:0} {e1.Z * 100:0}, the swing's {e2.X * 100:0} {e2.Y * 100:0} {e2.Z * 100:0} (past {ArmReaching.Past(arm.Ask, taken):0.00}, cost {step.Cost:0.00}: wrist {step.Parts.X:0.00} torso {step.Parts.Y:0.00} shoulder {step.Parts.Z:0.00}; bend {taken.Bend * 180 / MathF.PI:0} roll {taken.Roll * 180 / MathF.PI:0})"));
            }
        }
    }

    /// <summary>Both hands' reach over the whole skin, as a picture: per hand her front and her back (as seen from there),
    /// each skin point green (reaches), yellow (just: 0.8 to 1) or by what stops it - red the shoulder, magenta the wrist,
    /// orange nearer than the arm folds, brown through the body. Blue: that hand's shoulder.</summary>
    private static void Map(Arm[] arms, string file) {
        const int panelW = 420, panelH = 620;
        const float scale = 520f, top = 1.68f;
        int width = panelW * 4, height = panelH;
        var pixels = new byte[width * height * 3];
        Array.Fill(pixels, (byte)255);
        void Dot(int px, int py, int size, (byte R, byte G, byte B) c) {
            for(var y = py - size; y <= py + size; y++)
                for(var x = px - size; x <= px + size; x++) {
                    if(x < 0 || y < 0 || x >= width || y >= height) continue;
                    var i = ((height - 1 - y) * width + x) * 3;
                    pixels[i] = c.B; pixels[i + 1] = c.G; pixels[i + 2] = c.R;
                }
        }
        var counts = Counts(arms, (side, skin, kind) => {
            var front = skin.Normal.Z > 0;
            var panel = side * 2 + (front ? 0 : 1);
            var px = panel * panelW + panelW / 2 + (int)((front ? skin.At.X : -skin.At.X) * scale);
            var py = (int)((top - skin.At.Y) * scale);
            Dot(px, py, 3, kind switch { 0 => (40, 170, 60), 1 => (235, 200, 0), 2 => (220, 30, 30), 3 => (200, 0, 200), 4 => (255, 130, 0), _ => (120, 60, 20) });
        });
        for(var side = 0; side < 2; side++)
            for(var view = 0; view < 2; view++) {
                var s = arms[side].Shoulder;
                Dot((side * 2 + view) * panelW + panelW / 2 + (int)((view == 0 ? s.X : -s.X) * scale), (int)((top - s.Y) * scale), 5, (0, 60, 255));
            }
        for(var panel = 1; panel < 4; panel++)
            for(var y = 0; y < height; y++) Dot(panel * panelW, y, 0, (150, 150, 150));
        using var o = new BinaryWriter(File.Create(file));
        var row = (width * 3 + 3) / 4 * 4;
        o.Write((byte)'B'); o.Write((byte)'M'); o.Write(54 + row * height); o.Write(0); o.Write(54);
        o.Write(40); o.Write(width); o.Write(height); o.Write((short)1); o.Write((short)24); o.Write(0); o.Write(row * height); o.Write(2835); o.Write(2835); o.Write(0); o.Write(0);
        var pad = new byte[row - width * 3];
        for(var y = 0; y < height; y++) { o.Write(pixels, y * width * 3, width * 3); o.Write(pad); }
        Summary(counts, "the torso's capsule");
        Console.WriteLine("panels: left hand front, left hand back, right hand front, right hand back");
        // (and the same with the capsules fitted to the body: counts only)
        UseCapsules(arms, BodySet());
        Summary(Counts(arms, null), "the body's capsules");
        UseCapsules(arms, TorsoCapsule());
    }

    private static void Summary(int[,] counts, string what) {
        for(var side = 0; side < 2; side++)
            Console.WriteLine($"{what}, {(side == 0 ? "left" : "right")} hand: reaches {counts[side, 0]}, just {counts[side, 1]}, shoulder {counts[side, 2]}, wrist {counts[side, 3]}, too near {counts[side, 4]}, through the body {counts[side, 5]}");
    }

    /// <summary>Each hand's reach over the whole skin, by what stops it: 0 reaches, 1 just (0.8 to 1), 2 the shoulder, 3 the
    /// wrist, 4 nearer than the arm folds, 5 through the body.</summary>
    private static int[,] Counts(Arm[] arms, Action<int, Skin, int>? each) {
        var counts = new int[2, 6];
        for(var side = 0; side < 2; side++)
            foreach(var skin in Skins) {
                if(skin.Kind is "Ears" or "Tail" or "Hair") continue;
                var reach = ReachOf(arms[side], skin.At, skin.Normal);
                var past = ArmReaching.Past(arms[side].Ask, reach.Way);
                var wrist = MathF.Max(0, MathF.Max(reach.Way.Bend - ArmReaching.BendMost, MathF.Abs(reach.Way.Roll) - ArmReaching.RollMost)) / ArmReaching.WristMost;
                int kind;
                if(reach.Score < ArmReaching.BackUnder) kind = 0;
                else if(reach.Score < ArmReaching.OutPast) kind = 1;
                else if(reach.Short / ArmReaching.ShortMost >= past) kind = 4;
                else if(reach.Way.Shoulder / arms[side].Ask.ShoulderRoom >= past - 1e-4f) kind = 2;
                else if(wrist >= past - 1e-4f) kind = 3;
                else kind = 5;
                counts[side, kind]++;
                each?.Invoke(side, skin, kind);
            }
        return counts;
    }
}
