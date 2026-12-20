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
        // (ElbowSwing.cs AddTorsoCapsule)
        var radius = 0.6f * Vector3.Distance(ByName["j_ude_a_l"].At, ByName["j_ude_a_r"].At) / 2;
        ask.Capsules.Add((ByName["j_kosi"].At, ByName["j_sebo_c"].At, radius));
        return arm;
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
        ask.Aim(palmTarget - Vector3.Transform(arm.Palm - arm.Wrist, turn), arm.Near, arm.Far);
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
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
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
        var counts = new int[2, 6];
        for(var side = 0; side < 2; side++)
            foreach(var skin in Skins) {
                if(skin.Kind is "Ears" or "Tail" or "Hair") continue;
                var reach = ReachOf(arms[side], skin.At, skin.Normal);
                var front = skin.Normal.Z > 0;
                var panel = side * 2 + (front ? 0 : 1);
                var px = panel * panelW + panelW / 2 + (int)((front ? skin.At.X : -skin.At.X) * scale);
                var py = (int)((top - skin.At.Y) * scale);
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
                Dot(px, py, 3, kind switch { 0 => (40, 170, 60), 1 => (235, 200, 0), 2 => (220, 30, 30), 3 => (200, 0, 200), 4 => (255, 130, 0), _ => (120, 60, 20) });
            }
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
        for(var side = 0; side < 2; side++)
            Console.WriteLine($"{(side == 0 ? "left" : "right")} hand: reaches {counts[side, 0]}, just {counts[side, 1]}, shoulder {counts[side, 2]}, wrist {counts[side, 3]}, too near {counts[side, 4]}, through the body {counts[side, 5]}");
        Console.WriteLine("panels: left hand front, left hand back, right hand front, right hand back");
    }
}
