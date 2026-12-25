using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy.Tests;

// The arm for a hand that's put somewhere (APE's ArmPlacer, asked as source/PosedArm.cs asks it) on a rig taken from the game
// (rig.txt: a Miqo'te woman's reference pose and her own skin's points at rest, read 2026-12-20): it gets to the spots within
// an arm's length, stretches toward those that aren't, its elbow never jumps as a hand slides, and a number gone wrong gives no
// arm. No game needed.
internal static class Program {
    private const float Frame = 1 / 60f;
    private static readonly List<RigBone> Bones = new();
    private static readonly List<(Vector3 At, Vector3 Normal)> Skins = new();
    private static MotionTransform[] rest = Array.Empty<MotionTransform>();
    private static int failed;

    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    private static Vector3 V(string s) { var p = s.Split(','); return new(F(p[0]), F(p[1]), F(p[2])); }
    private static Quaternion Q(string s) { var p = s.Split(','); return Quaternion.Normalize(new Quaternion(F(p[0]), F(p[1]), F(p[2]), F(p[3]))); }

    private static void Check(bool ok, string what) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if(!ok) failed++;
    }

    private static void Load() {
        using var reader = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("rig.txt")!);
        // (the rig leaves some bones out: numbered anew, parents before their children as they come)
        var number = new Dictionary<int, int>();
        while(reader.ReadLine() is { } line) {
            var p = line.Split('|');
            if(p[0] == "bone") {
                number[int.Parse(p[1])] = Bones.Count;
                Bones.Add(new RigBone(p[2], (short)(number.TryGetValue(int.Parse(p[3]), out var up) ? up : -1), new MotionTransform(V(p[4]), Q(p[5]), Vector3.One)));
            } else if(p[0] == "skin") Skins.Add((V(p[2]), Vector3.Normalize(V(p[3]))));
        }
        rest = new MotionTransform[Bones.Count];
        for(var i = 0; i < rest.Length; i++) {
            var (own, up) = (Bones[i].Reference, Bones[i].Parent);
            rest[i] = up < 0 ? own : new(rest[up].Position + Vector3.Transform(own.Position, rest[up].Rotation), Quaternion.Normalize(rest[up].Rotation * own.Rotation), Vector3.One);
        }
    }

    private static int Main() {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Load();
        var rig = new PoseRig("test", Bones.ToImmutableArray());
        foreach(var (name, end) in new[] { ("left", PinChains.HandL), ("right", PinChains.HandR) }) {
            if(ArmBones.For(rig, end) is not { } arm) { Check(false, $"{name}: the rig has an arm"); continue; }
            var turns = ArmTurns.Of(arm, rest);
            var hang = new ArmHang(turns.Chest, Quaternion.Normalize(rest[arm.Collar].Rotation), turns.Shoulder,
                Vector3.Distance(turns.Shoulder, turns.Elbow), Vector3.Distance(turns.Elbow, turns.Wrist));
            Reaches(name, arm, hang, turns);
            Slides(name, arm, hang, turns);
            Broken(name, arm, hang, turns);
        }
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static bool Finite(in PlacedArm a) => new[] { a.Arm.Upper, a.Arm.Fore, a.Arm.Hand, a.ShoulderHelper, a.ElbowHelper, a.WristHelper }.All(q => MathF.Abs(q.Length() - 1) < 1e-3f);

    /// <summary>Where the arm's bones really get to: the shoulder, its turns and the rest's own offsets.</summary>
    private static (Vector3 Elbow, Vector3 Wrist) Posed(ArmBones arm, in ArmHang hang, in PlacedArm a) {
        var elbow = hang.Shoulder + Vector3.Transform(Bones[arm.Fore].Reference.Position, a.Arm.Upper);
        return (elbow, elbow + Vector3.Transform(Bones[arm.Hand].Reference.Position, a.Arm.Fore));
    }

    private static void Reaches(string name, ArmBones arm, in ArmHang hang, in ArmTurns turns) {
        // her own skin's points and the ones as far again: a hand's thickness off, the hand as it hangs
        var most = hang.Upper + hang.Fore;
        int near = 0, far = 0, bad = 0;
        float miss = 0, off = 0, strained = 0;
        foreach(var spot in Skins) foreach(var by in new[] { 1f, 2f }) {
            var goal = hang.Shoulder + (spot.At + spot.Normal * .03f - hang.Shoulder) * by;
            var way = goal - hang.Shoulder;
            var length = way.Length();
            if(length < MathF.Abs(hang.Upper - hang.Fore) + .12f) continue;   // (nearer than an elbow folds)
            var a = ArmPlacer.Solve(arm, hang, new ArmAsked(goal, turns.Hand, -Vector3.UnitY, 0), new ArmPlaceState(), Frame);
            if(!a.Found || !Finite(a)) { bad++; continue; }
            var (_, wrist) = Posed(arm, hang, a);
            if(length < most * .999f) { near++; miss = MathF.Max(miss, Vector3.Distance(wrist, goal)); }
            else { far++; off = MathF.Max(off, Vector3.Distance(wrist, hang.Shoulder + way / length * most)); }
            strained = MathF.Max(strained, a.Strain.Most);
        }
        Check(bad == 0 && near > 100 && miss < .002f, $"{name}: at {near} spots within the arm's length the wrist is there ({miss * 1000:0.0} mm off at most, {bad} without an arm, strain up to {strained:0.0})");
        Check(far > 100 && off < .005f, $"{name}: at {far} spots further off it's stretched toward them ({off * 1000:0.0} mm off that at most)");
    }

    private static void Slides(string name, ArmBones arm, in ArmHang hang, in ArmTurns turns) {
        // a hand slid from low at the side over the chest to above the head and back, its elbow asked another way half way
        var state = new ArmPlaceState();
        var most = 0f;
        Vector3? before = null;
        var side = arm.Left ? 1 : -1;
        var length = hang.Upper + hang.Fore;
        for(var i = 0; i <= 480; i++) {
            var t = MathF.Sin(i / 480f * MathF.PI);
            var way = Vector3.Normalize(new Vector3(side * (.5f - .9f * t), -.8f + 1.7f * t, .7f));
            var goal = hang.Shoulder + way * length * (.6f + .2f * t);
            var a = ArmPlacer.Solve(arm, hang, new ArmAsked(goal, turns.Hand, i < 240 ? -Vector3.UnitY : new Vector3(side, 0, -1), 0), state, Frame);
            var (elbow, _) = Posed(arm, hang, a);
            var out1 = elbow - hang.Shoulder;
            out1 = Vector3.Normalize(out1 - way * Vector3.Dot(out1, way));
            if(before is { } was) {
                was = Vector3.Normalize(was - way * Vector3.Dot(was, way));
                most = MathF.Max(most, MathF.Acos(Math.Clamp(Vector3.Dot(was, out1), -1, 1)) * 180 / MathF.PI);
            }
            before = out1;
        }
        // (the pace, and what the hand's own way over the chest turns it by)
        var pace = ArmPlacer.SwingPace * Frame;
        Check(most <= pace + 2, $"{name}: a hand slid about, its elbow asked elsewhere on the way: round by {most:0.0} degrees a frame at most (its pace: {pace:0.0})");
    }

    private static void Broken(string name, ArmBones arm, in ArmHang hang, in ArmTurns turns) {
        var goal = hang.Shoulder + new Vector3(0, -.1f, .3f);
        var elbow = -Vector3.UnitY;
        var none = 0;
        var asked = new List<(ArmHang Hang, ArmAsked Asked)>();
        foreach(var x in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity }) {
            asked.Add((hang, new(goal with { Y = x }, turns.Hand, elbow, 0)));
            asked.Add((hang, new(goal, turns.Hand with { Z = x }, elbow, 0)));
            asked.Add((hang, new(goal, turns.Hand, elbow with { X = x }, 0)));
            asked.Add((hang with { Shoulder = hang.Shoulder with { Z = x } }, new(goal, turns.Hand, elbow, 0)));
            asked.Add((hang with { Chest = turns.Chest with { W = x } }, new(goal, turns.Hand, elbow, 0)));
            asked.Add((hang with { Upper = x }, new(goal, turns.Hand, elbow, 0)));
        }
        var state = new ArmPlaceState();
        foreach(var (h, a) in asked) if(!ArmPlacer.Solve(arm, h, a, state, Frame).Found) none++;
        // (and a swing told wrong: no arm, or a sound one)
        var swung = true;
        foreach(var x in new[] { float.NaN, float.PositiveInfinity }) swung &= ArmPlacer.Solve(arm, hang, new(goal, turns.Hand, elbow, x), new ArmPlaceState(), Frame) is var a && (!a.Found || Finite(a));
        var after = ArmPlacer.Solve(arm, hang, new(goal, turns.Hand, elbow, 0), state, Frame);
        Check(none == asked.Count && after.Found && Finite(after), $"{name}: a number gone wrong gives no arm ({none} of {asked.Count}), and the next frame's is sound");
        Console.WriteLine($"     {name}: a swing that's no number: {(swung ? "no arm, or a sound one" : "an arm of no numbers - PosedArm.cs ArmSound keeps it off the bones")}");
    }
}
