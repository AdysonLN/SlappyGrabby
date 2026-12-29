using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using Ape.Posing;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy.Tests;

// A body leant till its mouth is on a spot (source/Leaning.cs), and the legs that take it there (source/KissLegs.cs): the built
// GrabbySlappy.dll outside the game (tests/Contracts/Headless.cs), on people made up here (Figure.cs), frame by frame. What came out before they
// were taken out of Plugin is in leaning.txt (and one body carried by another, source/CarryPoser.cs, before APE placed the palms); that somebody's lips do get where they're wanted is checked beside it.
//   dotnet run            today's Debug build against leaning.txt
//   dotnet run -- write   writes leaning.txt: only when a lean is meant to come out otherwise
//   dotnet run -- frames <dll> <file> [fps], against <old file> <new file>   two builds bone by bone (Frames.cs)
//   dotnet run -- show [<dll>]   the numbers (of another build), and all bones to the bit: two builds that say the same pose the same
internal static partial class Program {
    private static int failed;
    private static Headless h = null!;
    private static readonly List<string> said = [];
    private static readonly Dictionary<int, (bool Mine, bool Theirs, bool Waiting)> reaching = [];
    private static readonly List<(string What, bool Ok, string Saw)> held = [];

    private static readonly IPlayerCharacter Me = Headless.Someone("Testa Probe", 0, default), Pal = Headless.Someone("Proba Secunda", 2, default);

    private static string N(float v) => FormattableString.Invariant($"{MathF.Round(v, 3) + 0f:0.000}");
    private static string N(Vector3 v) => $"{N(v.X)},{N(v.Y)},{N(v.Z)}";
    private static void Held(string what, bool ok, string saw) => held.Add((what, ok, saw));

    private static int Main(string[] args) {
        Headless.Load(args switch {
            ["show", var other] => other,
            ["frames" or "late" or "limp", var other, ..] => other,
            ["legs-before" or "kiss-before", var before, _, _] => before,
            _ => Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll")
        });
        return Run(args);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args) {
        Figure.Answers();
        if(args is ["legs-before", _, var recording, var fileBefore]) return RecordedLegs(recording, fileBefore, true);
        if(args is ["legs", var folder, var reference]) return RecordedLegs(folder, reference, false);
        if(args is ["kiss-before", _, var idle, var old]) return RecordedKisses(idle, old, true);
        if(args is ["kiss", var same, var baseline]) return RecordedKisses(same, baseline, false);
        if(args is ["frames" or "late" or "limp", _, var into, ..]) return Recorded(into, args.Length > 3 ? float.Parse(args[3], CultureInfo.InvariantCulture) : 60, late: args[0] == "late", limp: args[0] == "limp");
        if(args is ["against", var older, var newer]) return Against(older, newer);
        Leans(args is ["show", ..]);
        Carries(args is ["show", ..]);
        if(args is ["show", ..]) {
            foreach(var line in said) Console.WriteLine(line);
            foreach(var (what, ok, saw) in held) Console.WriteLine($"{(ok ? "right" : "wrong")} {what}: {saw}");
            return 0;
        }
        var file = Path.Combine(Headless.Meta("Here"), "leaning.txt");
        if(args is ["write"]) { File.WriteAllLines(file, said); return 0; }
        TrialLegs();
        RecordingHeaders();
        KeepKneeling();
        RunFromKneel();
        LetGoOnTheWayOut();
        WheelWhileRunning();
        StrideWhileKnelt();
        KneesFromAReach();
        KneesOnUnevenHips();
        KissWhileHolding();
        HandDrag();
        LickSway();
        Wheel();
        SquatWidth();
        LegLengths();
        KissHeight();
        SharedKisses();
        WheelHeight();
        WheelFromReach();
        WheelUpFromKnees();
        PausedLegs();
        HandsReachDown();
        FingerPitch();
        LeashBends();
        LeashBendsCreatures();
        LeashCarried();
        LeashAllocates();
        CarryChanges();
        LimpSteps();
        KnockedDown();
        LateBody();
        var was = File.ReadAllLines(file);
        for(var i = 0; i < Math.Min(was.Length, said.Count); i++)
            Check(said[i].Split(" | ")[0], Near(Compare(i, was[i]), Compare(i, said[i])), $"{said[i]}, and was {was[i]}");
        Check("as many as are written down", was.Length == said.Count, $"{said.Count}, {was.Length} in leaning.txt");
        foreach(var (what, ok, saw) in held) Check(what, ok, saw);
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string what, bool ok, string saw) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    // APE can choose different legs. Check that body's supports and contact instead of its old
    // coordinates, keeping the other body, timing and success of the lean in the comparison.
    private static string Compare(int i, string line) {
        if(!reaching.TryGetValue(i, out var legs)) return line;
        if(legs.Waiting) return line.Split(" | ")[0];
        var bodies = line.Split(" / ");
        if(bodies.Length != 2) return line;
        var end = bodies[0].LastIndexOf("leant ", StringComparison.Ordinal) + "leant ".Length;
        return (legs.Mine ? bodies[0][..end] : bodies[0]) + (legs.Theirs ? "" : " / " + bodies[1]);
    }

    /// <summary>The same words, and no number off by more than the last place: another processor may round otherwise.</summary>
    private static bool Near(string a, string b) {
        string[] x = a.Split(' ', ','), y = b.Split(' ', ',');
        return x.Length == y.Length && x.Zip(y).All(p => p.First == p.Second || (float.TryParse(p.First, CultureInfo.InvariantCulture, out var m) &&
            float.TryParse(p.Second, CultureInfo.InvariantCulture, out var n) && MathF.Abs(m - n) < .0015f));
    }

    // ---------------------------------------------------------------- the leans

    private static float Dt = 1 / 60f;
    private const int KneelFrames = 81;   // 1.35 s at 60 fps
    private const int WheelKneelFrames = 54;   // 0.9 s: by the wheel

    /// <summary>What's asked of a lean in a frame.</summary>
    private sealed record Ask(Vector3 At, Vector3 Facing, float W = 1, Vector2 Tilt = default, float Amount = 1, bool Legs = true, bool Lick = false, Vector3? LegsAt = null, bool Paced = false,
        Vector3 Stroke = default, Vector3 Nod = default, float Sway = 0, bool Fresh = false);

    private static bool Lean(nint who, Ask a) =>
        (bool)Leaning("To", who, Headless.New("Lean", [.. typeof(Ask).GetProperties().Where(p => p.Name != "EqualityContract").Select(p => (p.Name, p.GetValue(a)))]))!;

    private static Vector3? Mouth(nint who) {
        object?[] args = [who, null];
        return (bool)Leaning("Mouth", args)! ? (Vector3)args[1]! : null;
    }

    private static object? Leaning(string method, params object?[] args) => h.Its("leaning").GetType().GetMethod(method, Headless.Any)!.Invoke(h.Its("leaning"), args);

    private static void Crouch(float level) => h.Its("crouching").GetType().GetMethod("Set", Headless.Any)!.Invoke(h.Its("crouching"), [Me.Address, level]);

    private static readonly Vector3 Here = new(10, 2, 5);
    private static IncrementalHash bits = null!;

    /// <summary>The two of them, stood across from each other, and what happens to them frame by frame.</summary>
    private sealed class Two {
        internal readonly Figure Mine, Theirs;
        internal readonly Dictionary<(Figure, string), Vector3> Standing = [];
        internal int Frame;
        internal bool Leant, LegsAsked, ByHand, Shared;
        internal float Time => Frame * Dt;

        internal Two(float mine = 1, float theirs = 1, float apart = .5f, string[]? without = null) {
            frames?.Write((byte)2);
            h = Headless.Start();
            Headless.Around(Me, Pal);
            (Mine, Theirs) = (new(Me, Here, mine, without: without), new(Pal, Here + new Vector3(0, 0, apart), theirs, 180));
            foreach(var who in new[] { Mine, Theirs })
                foreach(var bone in new[] { "n_hara", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r" }) if(without?.Contains(bone) != true) Standing[(who, bone)] = who.At(bone);
            h["KissCrouch"] = true;
            h["inBoneUpdate"] = true;
        }

        /// <param name="posed">The game poses them anew each frame. Not: they stay as they were left (a paused GPose).</param>
        internal void Go(int frames, Action<Two> pose, bool posed = true) {
            for(var i = 0; i < frames; i++, Frame++) {
                Headless.Dll.GetType("GrabbySlappy.Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
                h.Call("BoneUpdate");
                h["lastDt"] = Dt;
                if(posed) { Mine.Stand(); Theirs.Stand(); }
                pose(this);
                Mine.Into(bits);
                Theirs.Into(bits);
                Record(Mine, Theirs);
            }
        }

        internal void Lean(Ask ask) {
            LegsAsked = ask.Legs;
            Leant = Program.Lean(Mine.Address, ask);
        }
    }

    private static Vector3 At(float x, float y, float z) => Here + new Vector3(x, y, z);

    private static ReachGlide GlideOf(Figure f) => h.Call("scene.Stances.Of", f.Address) is { } stance
        ? (ReachGlide)Headless.Field(stance.GetType(), "Glide")!.GetValue(stance)! : default;

    private static float StanceValue(nint actor, string field) {
        var stance = h.Call("scene.Stances.Of", actor)!;
        return (float)Headless.Field(stance.GetType(), field)!.GetValue(stance)!;
    }

    private static void Wheel() {
        var two = new Two();
        float Height(float level, int frames = 160) {
            Crouch(level);
            two.Go(frames, t => h.Call("stances.LegsByHand", t.Mine.Address, level, false));
            return two.Mine.At("n_hara").Y - Here.Y;
        }
        var start = Height(.95f, 20);
        var over = Height(1.05f, 1);
        var back = Height(.95f, 1);
        Check("turning the wheel across the last squat notch mid-descent", start < .95f && MathF.Abs(over - start) < .04f && MathF.Abs(back - over) < .04f,
            $"{start}, {over}, {back}");
        var squat = Height(1);
        var down = Height(1.002f);
        var sit = Height(1.4f);
        var folded = Height(2);
        var bow = two.Mine.Faces("j_kosi").Y;
        var risen = Height(2.26f);
        Check("the wheel takes the knees at the squat height", MathF.Abs(squat - .4f) < .001f && MathF.Abs(down - squat) < .002f, $"{squat} to {down}");
        Check("sat back, folded and risen on the knees", MathF.Abs(sit - .279f) < .002f && bow < -.95f && risen > .53f, $"{sit}, {folded} at {bow}, {risen}");
        var up = Height(0, WheelUpFrames);
        Check("letting go leaves the legs standing", MathF.Abs(up - .95f) < .001f && h.Call("scene.Stances.Of", Me.Address) == null, N(up));

        // With the animation still, the whole step is the stance's, including the roll over the toes.
        string[] watch = ["n_hara", "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r"];
        var was = watch.Select(two.Mine.At).ToArray();
        h.Put("stances.legStandDrop", Me.Address, 0f);
        foreach(var level in new[] { 1.4f, 0f }) {
            var jump = 0f;
            var where = "";
            var (before, lowest) = (two.Mine.At("n_hara").Y, 1f);
            for(var frame = 1; frame <= WheelUpFrames; frame++) {
                var height = Height(level, 1);
                // (straight there, and everything at once: no stop at the deepest squat, no knee or toe through the floor on the way)
                if(frame is 20 or 40) {
                    var now = two.Mine.At("n_hara").Y;
                    Check($"the wheel to {level}, {frame} frames in: the hips are on their way", level > 0 ? before - now > .05f : now - before > .05f, $"{before - Here.Y} to {now - Here.Y}");
                    before = now;
                }
                foreach(var bone in watch) lowest = MathF.Min(lowest, two.Mine.At(bone).Y - Here.Y);
                for(var j = 0; j < watch.Length; j++) {
                    var now = two.Mine.At(watch[j]);
                    var step = Vector3.Distance(was[j], now);
                    if(step > jump || !float.IsFinite(step)) { jump = step; where = $"{watch[j]} frame {frame}"; }
                    was[j] = now;
                }
            }
            var there = level > 0 ? StanceValue(Me.Address, "Transfer") == 1f : h.Call("scene.Stances.Of", Me.Address) == null;
            Check($"the wheel to {level}: nothing through the floor", lowest >= -.001f, $"lowest joint {lowest * 1000:F1} mm");
            Check($"wheel to {level} at 60 fps", there && jump <= .04f, $"worst step {jump * 1000:F1} mm at {where}");
        }

        // Risen as far as the thighs go, and sat back again: a thigh straight up has no direction for its knee.
        foreach(var level in new[] { 2.26f, 1.4f }) {
            var (jump, where) = (0f, "");
            for(var frame = 1; frame <= WheelUpFrames; frame++) {
                was = watch.Select(two.Mine.At).ToArray();
                Height(level, 1);
                for(var j = 0; j < watch.Length; j++) if(Vector3.Distance(was[j], two.Mine.At(watch[j])) is var step && !(step <= jump)) (jump, where) = (step, $"{watch[j]} frame {frame}");
            }
            Check($"on the knees, the wheel to {level}: no jump", jump <= .04f, $"worst step {jump * 1000:F1} mm at {where}");
        }

        Height(2.26f);
        h.Call("crouching.Turn", 1f);
        var notch = (float)h.Call("crouching.Level", Me.Address)!;
        var last = Height(notch, 1);
        var transfer = StanceValue(Me.Address, "Transfer");
        var worst = 0f;
        for(var i = 0; i < WheelUpFrames; i++) {
            var now = Height(0, 1);
            worst = MathF.Max(worst, MathF.Abs(now - last));
            last = now;
        }
        Check("letting go one notch off the knees keeps the hips rising smoothly",
            notch is > 0 and < 1 && transfer > 0 && worst <= .04f && MathF.Abs(last - .95f) < .001f,
            $"level {notch}, transfer {transfer}, worst rise {worst * 1000:F1} mm, ended at {last}");
    }
    private const int WheelUpFrames = 160;   // (all the way up by the wheel, and handed back to the animation)

    private static unsafe void SquatWidth() {
        var two = new Two();
        var pose = two.Mine.Pose;
        int Bone(string name) => Enumerable.Range(0, pose->ModelPose.Length).First(i => pose->Skeleton->Bones[i].Name.String == name);
        var left = Bone("j_asi_e_l");
        var right = Bone("j_asi_e_r");
        var slip = 0f;
        Crouch(1f);
        two.Go(160, t => {
            // Both toes point in, as in the standing idle.
            pose->ModelPose.Data[left].Translation.X = .07f;
            pose->ModelPose.Data[right].Translation.X = -.07f;
            var l = t.Mine.At("j_asi_e_l");
            var r = t.Mine.At("j_asi_e_r");
            h.Call("stances.LegsByHand", t.Mine.Address, 1f, false);
            slip = MathF.Max(slip, Vector3.Distance(l, t.Mine.At("j_asi_e_l")));
            slip = MathF.Max(slip, Vector3.Distance(r, t.Mine.At("j_asi_e_r")));
        });
        var width = two.Mine.At("j_asi_b_l").X - two.Mine.At("j_asi_b_r").X;
        var height = two.Mine.At("n_hara").Y - Here.Y;
        Check("squatting with toes turned in keeps the knees hip width apart",
            MathF.Abs(height - .4f) < .001f && MathF.Abs(width - .17f) < .01f && slip < .001f,
            $"hips at {height}, knees {width * 1000:F1} mm apart, toes moved {slip * 1000:F1} mm");
    }

    private static unsafe void LegLengths() {
        var two = new Two();
        var pose = two.Mine.Pose;
        int Bone(string name) => Enumerable.Range(0, pose->ModelPose.Length).First(i => pose->Skeleton->Bones[i].Name.String == name);
        void Squat(Two t) => h.Call("stances.LegsByHand", t.Mine.Address, .6f, false);
        Crouch(.6f);
        foreach(var (from, to) in new[] { ("j_asi_a_l", "j_asi_b_l"), ("j_asi_b_r", "j_asi_d_r") }) {
            two.Go(1, t => {
                ref var end = ref pose->ModelPose.Data[Bone(to)].Translation;
                end = pose->ModelPose.Data[Bone(from)].Translation;
                end.X += .04f;
                Squat(t);
            });
            Check($"a leg only 4 cm from {from} to {to} waits", h.Call("scene.Stances.Of", Me.Address) == null, "took a stance");
        }
        two.Go(40, Squat);
        var drop = two.Standing[(two.Mine, "n_hara")].Y - two.Mine.At("n_hara").Y;
        Check("the squat starts once both legs can bend", drop > .1f, N(drop));
    }

    private static void KissHeight() {
        var two = new Two(1.12f, .88f);
        two.Mine.Lower = .04f;
        two.Go(150, t => {
            // Lower moves the body. The face has its own skeleton.
            t.Mine.Mouth(-Vector3.UnitY * t.Mine.Lower);
            KissAt(t, MathF.Min(1, t.Time * 3), Vector2.Zero, true);
        });
        var gap = Vector3.Distance(two.Mine.Lip(), two.Theirs.Lip());
        Check("two mouths meet with the taller one idling low", gap <= .02f, $"{gap * 1000:F1} mm apart");
    }

    private static void WheelHeight() {
        // A kneel left by a kiss, above and below the last squat notch.
        foreach(var sit in new[] { .65f, 1.05f }) {
            var two = new Two();
            two.Mine.Lower = .04f;
            object choice = default(ReachState);
            Headless.Set(choice, "Posture", new ReachPosture(Sit: sit, KneeAhead: .12f));
            h.Put("stances.kissStances", Me.Address, Headless.New("KissStance", ("Choice", choice), ("Held", true), ("At", Here)));
            two.Go(KneelFrames + 10, _ => h.Call("stances.KissStancesHold"));
            var held = two.Mine.At("n_hara").Y;
            var level = (float)h.Get("crouching.legsLevel")!;
            Crouch(level);
            two.Go(150, t => h.Call("stances.LegsByHand", t.Mine.Address, level, false));
            var wheel = two.Mine.At("n_hara").Y;
            Check($"the wheel takes over a kneel at the same height on a low idle, sit {sit}",
                (sit < 1 ? level > 2f : level is > 1f and < 1.4f) && MathF.Abs(wheel - held) < .001f,
                $"level {level}, hips moved {(wheel - held) * 1000:F1} mm");
        }
    }

    // The most the hips turn from one frame to the next, degrees: levelled on the knees, they never tilt back at once.
    private sealed class HipsTurn(Figure f) {
        private Quaternion last = f.TurnOf("n_hara");
        internal float Most;
        internal void Look() {
            var now = f.TurnOf("n_hara");
            Most = MathF.Max(Most, 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(last, now)))) * 180 / MathF.PI);
            last = now;
        }
    }
    private const float UnevenHips = .015f, TurnAtMost = 1.5f;

    private static void WheelUpFromKnees() {
        // As somebody turns it, and spun.
        string[] watch = ["n_hara", "j_kosi", "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r", "j_kao"];
        foreach(var uneven in new[] { 0f, UnevenHips })
            foreach(var each in new[] { 4, 1 }) {
                var two = new Two();
                two.Mine.Uneven = uneven;
                two.Go(1, _ => { });
                var (levels, up) = Course(each);
                var last = watch.Select(two.Mine.At).ToArray();
                var turn = new HipsTurn(two.Mine);
                var (worst, where, knelt) = (0f, "", false);
                for(var n = 0; n < levels.Count; n++) {
                    Crouch(levels[n]);
                    two.Go(1, t => h.Call("stances.LegsByHand", t.Mine.Address, levels[n], false));
                    if(n == up - 1) { knelt = StanceValue(Me.Address, "Transfer") == 1f; turn = new(two.Mine); }
                    if(n >= up) turn.Look();
                    for(var i = 0; i < watch.Length; i++) {
                        var now = two.Mine.At(watch[i]);
                        var step = Vector3.Distance(last[i], now);
                        if(n >= up && (step > worst || !float.IsFinite(step))) (worst, where) = (step, $"{watch[i]} {n - up} frames after the turn");
                        last[i] = now;
                    }
                }
                Check($"the wheel back up from the knees, a notch every {each} frames, hips uneven by {uneven * 1000:F0} mm", knelt && worst <= .036f && turn.Most <= TurnAtMost && h.Call("scene.Stances.Of", Me.Address) == null,
                    $"knelt {knelt}, worst step {worst * 1000:F1} mm, {where}; hips turned {turn.Most:F2} degrees at most");
            }
    }

    private static unsafe void WheelFromReach() {
        string[] watch = ["n_hara", "j_kosi", "j_asi_a_l", "j_asi_a_r", "j_asi_b_l", "j_asi_b_r",
            "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r"];
        foreach(var uneven in new[] { 0f, UnevenHips })
        foreach(var (what, lick, progress) in new[] { ("kiss", false, 1f), ("lick", true, 1f),
            ("before the knees land", false, .35f), ("after the knees land", true, .65f), ("tiptoe", true, 1f) }) {
            var two = new Two();
            two.Mine.Uneven = uneven;
            var ask = new Ask(lick ? At(0, .8f, .5f) : At(0, .55f, .45f), -Vector3.UnitZ, Lick: lick, Paced: lick);
            while(two.Frame < 120 && GlideOf(two.Mine).Progress < progress) two.Go(1, t => t.Lean(ask));
            var down = GlideOf(two.Mine);
            var last = watch.Select(two.Mine.At).ToArray();
            Action<Two> next = t => t.Lean(ask);
            if(what == "tiptoe") {
                var body = h.Call("HandBody", Me.Address);
                var pose = Pointer.Box(two.Mine.Pose, typeof(hkaPose*));
                var hands = (Array)h.Get(Headless.OwnHands)!;
                h["GrabCrouchOn"] = true;
                hands.SetValue(Headless.New("HandHold", ("Actor", Pal.Address), ("Zone", -1), ("SurfaceWorld", At(0, 2f, .15f))), 0);
                next = _ => h.Call("stances.HandsLegs", Me.Address, body, pose, hands, Here, Quaternion.Identity, Vector3.One);
            } else h.Call("crouching.Turn", -1f);
            var level = (float)h.Call("crouching.Level", Me.Address)!;
            var worst = 0f;
            var where = "";
            var turn = new HipsTurn(two.Mine);
            two.Go(160, t => {
                next(t);
                turn.Look();
                for(var i = 0; i < watch.Length; i++) {
                    var now = t.Mine.At(watch[i]);
                    var step = Vector3.Distance(last[i], now);
                    if(step > worst || !float.IsFinite(step)) { worst = step; where = $"{watch[i]} frame {t.Frame}"; }
                    last[i] = now;
                }
            });
            var height = two.Mine.At("n_hara").Y - Here.Y;
            var there = what == "tiptoe" ? height > .99f : level > 1f ? StanceValue(Me.Address, "Transfer") == 1f :
                level > 0f && MathF.Abs(height - (.95f - level * .55f)) < .002f;
            Check($"taking over a reach, {what}, hips uneven by {uneven * 1000:F0} mm", down.Posture.Sit.HasValue && down.Progress >= progress &&
                worst <= .04f && turn.Most <= TurnAtMost && GlideOf(two.Mine).Progress == 0 && there,
                $"{down.Posture} to {level}, hips at {height}, {worst * 1000:F1} mm at {where}, turned {turn.Most:F2} degrees at most");
        }
    }

    private static unsafe void PausedLegs() {
        static void Steady(string what, Two two, Action<Two> apply, bool toes = false) {
            two.Go(200, apply);
            string[] watch = ["n_hara", "j_asi_b_l", "j_asi_b_r", "j_asi_d_l", "j_asi_d_r", "j_asi_e_l", "j_asi_e_r"];
            var start = watch.Select(two.Mine.At).ToArray();
            var height = start[0].Y - Here.Y;
            var drift = 0f;
            two.Go(30, t => {
                apply(t);
                for(var i = 0; i < watch.Length; i++)
                    drift = MathF.Max(drift, Vector3.Distance(t.Mine.At(watch[i]), start[i]));
            }, posed: false);
            var there = toes ? height is > .96f and < 1f : MathF.Abs(height - .62f) < .001f;
            Check($"{what} stays put on a paused pose", there && drift < .0001f, $"hips at {height}, drift {drift * 1000:F3} mm");
        }

        var wheel = new Two();
        Crouch(.6f);
        Steady("a squat", wheel, t => h.Call("stances.LegsByHand", t.Mine.Address, .6f, false));
        var lean = new Two();
        Crouch(.6f);
        var kiss = new Ask(At(0, 1f, .35f), -Vector3.UnitZ);
        Steady("a squat under a kiss", lean, t => t.Lean(kiss));
        lean.Go(1, t => {
            h.Call("stances.LegsByHand", t.Mine.Address, .6f, false);
            var hips = t.Mine.At("n_hara");
            t.Lean(kiss);
            Check("a kiss keeps this frame's squat", t.Leant && t.Mine.At("n_hara") == hips, $"{hips} to {t.Mine.At("n_hara")}");
        }, posed: false);

        var high = new Two();
        h["GrabCrouchOn"] = true;
        var body = h.Call("HandBody", Me.Address);
        var pose = Pointer.Box(high.Mine.Pose, typeof(hkaPose*));
        var hands = (Array)h.Get(Headless.OwnHands)!;
        // Just beyond reach. Measuring from the raised shoulder would lose the lift.
        hands.SetValue(Headless.New("HandHold", ("Actor", Pal.Address), ("Zone", -1), ("SurfaceWorld", At(.14f, 1.86f, -.03f))), 0);
        Steady("tiptoe", high, _ => h.Call("stances.HandsLegs", Me.Address, body, pose, hands, Here, Quaternion.Identity, Vector3.One), true);
    }

    private static void KeepKneeling() {
        var two = new Two();
        var ask = new Ask(At(0, .55f, .45f), -Vector3.UnitZ);
        two.Go(15, t => t.Lean(ask));
        two.Go(1, t => {
            t.Lean(ask);
            var one = GlideOf(t.Mine);
            t.Lean(ask);
            var twice = GlideOf(t.Mine);
            Check("asking twice advances the legs once", one.Progress is > 0 and < 1 && twice.Progress == one.Progress,
                $"{one.Progress} then {twice.Progress}");
        });
        two.Go(KneelFrames, t => t.Lean(ask));
        var held = GlideOf(two.Mine);
        var stays = held.Progress == 1 && held.Posture.Sit.HasValue;
        var start = two.Frame;
        two.Go(40, t => {
            var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (t.Frame - start + 1) * .005f);
            t.Lean(ask with { At = Here + Vector3.Transform(ask.At - Here, yaw), Facing = Vector3.Transform(ask.Facing, yaw) });
            var now = GlideOf(t.Mine);
            stays &= now.Progress == 1 && now.Posture == held.Posture;
        });
        Check("a spot slid around within reach keeps the knees down", stays, $"{held.Posture} to {GlideOf(two.Mine).Posture}");
        h.Call("stances.KissStancesLetGo", Enum.Parse(Headless.Kind("LeftWhy")!, "TurnedOff"));
        two.Go(12, _ => h.Call("stances.KissStancesHold"));
        var up = GlideOf(two.Mine);
        Check("the knees come up at their own pace", up.Releasing && MathF.Abs(up.Progress - (1 - 12f / KneelFrames)) < .001f, N(up.Progress));
        two.Go(KneelFrames - 12, _ => h.Call("stances.KissStancesHold"));
        Check("the glide leaves with the stance", h.Call("scene.Stances.Of", Me.Address) == null, N(GlideOf(two.Mine).Progress));
    }

    private static unsafe void RunFromKneel() {
        foreach(var uneven in new[] { 0f, UnevenHips })
        foreach(var wheel in new[] { false, true }) {
            var two = new Two();
            two.Mine.Uneven = uneven;
            if(wheel) {
                Crouch(1.4f);
                two.Go(100, t => h.Call("stances.LegsByHand", t.Mine.Address, 1.4f, false));
                Crouch(0f);
            } else {
                var kiss = new Ask(At(0, .55f, .45f), -Vector3.UnitZ);
                two.Go(100, t => t.Lean(kiss));
            }

            var actor = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)Me.Address;
            Vector3 start = actor->Position;
            var pose = two.Mine.Pose;
            int Bone(string name) => Enumerable.Range(0, pose->ModelPose.Length).First(i => pose->Skeleton->Bones[i].Name.String == name);
            int[] leg = [Bone("j_asi_b_l"), Bone("j_asi_d_l"), Bone("j_asi_e_l")];
            var lift = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2f);
            var last = two.Mine.At("n_hara");
            var foot = two.Mine.At("j_asi_d_l");
            float worst = 0f, lowest = 0f, left = 0f;
            var turn = new HipsTurn(two.Mine);
            var first = two.Frame;
            actor->Position = start + .05f * Vector3.UnitZ;
            two.Go(KneelFrames + 1, t => {
                // Lift the heel too far for this shin to reach the floor, then put it down again.
                if(t.Frame - first < 10) {
                    var pivot = Position(pose->ModelPose.Data[leg[0]]);
                    foreach(var i in leg) {
                        ref var bone = ref pose->ModelPose.Data[i];
                        bone = Figure.Bone(pivot + Vector3.Transform(Position(bone) - pivot, lift), lift * Turn(bone));
                    }
                }
                h.Call("stances.KissStancesHold");
                turn.Look();
                var now = t.Mine.At("n_hara");
                if(t.Frame == first) worst = Vector3.Distance(foot, t.Mine.At("j_asi_d_l"));
                if(t.Frame == first + 9 && h.Call("scene.Stances.Of", Me.Address) != null) left = StanceValue(Me.Address, "W");
                lowest = MathF.Min(lowest, t.Mine.At("j_asi_e_r").Y - Here.Y);
                worst = MathF.Max(worst, Vector3.Distance(last, now));
                last = now;
            });
            actor->Position = start;
            Check($"running out of a {(wheel ? "wheel" : "kiss")} kneel, hips uneven by {uneven * 1000:F0} mm", worst <= .04f && turn.Most <= TurnAtMost && lowest >= -.001f && MathF.Abs(left - (1 - 10f / (wheel ? WheelKneelFrames : KneelFrames))) < .001f &&
                Vector3.Distance(last, two.Standing[(two.Mine, "n_hara")]) < .001f && h.Call("scene.Stances.Of", Me.Address) == null,
                $"worst step {worst * 1000:F1} mm, turned {turn.Most:F2} degrees at most, toe {N(lowest)}, left {N(left)}, ended at {N(last)}");
        }
    }

    private static void LetGoOnTheWayOut() {
        var two = new Two();
        two.Go(100, t => t.Lean(new(At(0, .55f, .45f), -Vector3.UnitZ)));
        var knelt = GlideOf(two.Mine).Posture.Sit.HasValue;
        // Up to a spot a squat reaches, let go while the knees are still on their way.
        ReachPosture? Asked() => ((ReachState)Headless.Field(h.Call("scene.Stances.Of", Me.Address)!.GetType(), "Choice")!.GetValue(h.Call("scene.Stances.Of", Me.Address))!).Posture;
        for(var y = .6f; y < 1.4f && Asked() is { Sit: not null }; y += .01f) two.Go(1, t => t.Lean(new(At(0, y, .3f), -Vector3.UnitZ)));
        var between = Asked() is { Sit: null } && GlideOf(two.Mine).Posture.Sit.HasValue && StanceValue(Me.Address, "W") > .5f;
        two.Go(2 * KneelFrames, _ => h.Call("stances.KissStancesHold"));
        Check("let go on the way from the knees to a squat: up again, nothing held", knelt && between && h.Call("scene.Stances.Of", Me.Address) == null,
            $"knelt {knelt}, between {between}, ended {GlideOf(two.Mine).Posture}");
    }

    // Lift a foot too far for the shin to reach the floor.
    private static unsafe void Stride(Figure f) {
        var pose = f.Pose;
        int Bone(string name) => Enumerable.Range(0, pose->ModelPose.Length).First(i => pose->Skeleton->Bones[i].Name.String == name);
        var lift = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 2f);
        var pivot = Position(pose->ModelPose.Data[Bone("j_asi_b_l")]);
        foreach(var name in new[] { "j_asi_b_l", "j_asi_d_l", "j_asi_e_l" }) {
            ref var bone = ref pose->ModelPose.Data[Bone(name)];
            bone = Figure.Bone(pivot + Vector3.Transform(Position(bone) - pivot, lift), lift * Turn(bone));
        }
    }

    private static unsafe void WheelWhileRunning() {
        var two = new Two();
        two.Go(100, t => t.Lean(new(At(0, .55f, .45f), -Vector3.UnitZ)));
        var actor = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)Me.Address;
        Vector3 start = actor->Position;
        actor->Position = start + .05f * Vector3.UnitZ;
        two.Go(8, t => { Stride(t.Mine); h.Call("stances.KissStancesHold"); });
        var running = (bool)Headless.Field(h.Call("scene.Stances.Of", Me.Address)!.GetType(), "Running")!.GetValue(h.Call("scene.Stances.Of", Me.Address))!;
        Crouch(.3f);
        var last = two.Mine.At("n_hara");
        var worst = 0f;
        two.Go(3 * KneelFrames, t => {
            h.Call("stances.LegsByHand", t.Mine.Address, .3f, false);
            worst = MathF.Max(worst, Vector3.Distance(last, t.Mine.At("n_hara")));
            last = t.Mine.At("n_hara");
        });
        actor->Position = start;
        var height = last.Y - Here.Y;
        Check("the wheel while running out of a kneel", running && worst <= .04f && MathF.Abs(height - (.95f - .3f * .55f)) < .002f,
            $"running {running}, worst step {worst * 1000:F1} mm, hips at {height}");
    }

    private static void StrideWhileKnelt() {
        foreach(var uneven in new[] { 0f, UnevenHips })
        foreach(var wheel in new[] { false, true }) {
            var two = new Two();
            two.Mine.Uneven = uneven;
            // (halfway onto the knees: the shin still has to get to the floor)
            var ask = new Ask(At(0, .8f, .5f), -Vector3.UnitZ, Lick: true, Paced: true);
            if(wheel) Crouch(1.4f);
            void Down(Two t) { if(wheel) h.Call("stances.LegsByHand", t.Mine.Address, 1.4f, false); else t.Lean(ask); }
            for(var n = 0; n < 200 && StanceWay(two) < .6f; n++) two.Go(1, Down);
            var last = two.Mine.At("n_hara");
            var worst = 0f;
            var turn = new HipsTurn(two.Mine);
            two.Go(30, t => {
                if(t.Frame % 10 < 5) Stride(t.Mine);
                Down(t);
                turn.Look();
                worst = MathF.Max(worst, Vector3.Distance(last, t.Mine.At("n_hara")));
                last = t.Mine.At("n_hara");
            });
            Check($"a stride halfway onto the knees, {(wheel ? "wheel" : "lick")}, hips uneven by {uneven * 1000:F0} mm: never back up for a frame", worst <= .04f && turn.Most <= TurnAtMost,
                $"worst step {worst * 1000:F1} mm, turned {turn.Most:F2} degrees at most");
        }
        static float StanceWay(Two two) => h.Call("scene.Stances.Of", Me.Address) == null ? 0f : MathF.Max(GlideOf(two.Mine).Progress, StanceValue(Me.Address, "Transfer"));
    }

    private static void KneesFromAReach() {
        var two = new Two();
        // A squat to a spot just begun, then the wheel straight past it onto the knees.
        two.Go(12, t => t.Lean(new(At(0, 1.15f, .3f), -Vector3.UnitZ)));
        var squat = !GlideOf(two.Mine).Posture.Sit.HasValue && GlideOf(two.Mine).Progress is > 0 and < 1;
        Crouch(1.4f);
        var last = two.Mine.At("n_hara");
        var worst = 0f;
        two.Go(200, t => {
            h.Call("stances.LegsByHand", t.Mine.Address, 1.4f, false);
            worst = MathF.Max(worst, Vector3.Distance(last, t.Mine.At("n_hara")));
            last = t.Mine.At("n_hara");
        });
        Check("a reach just begun, then the wheel down to the knees", squat && worst <= .04f && StanceValue(Me.Address, "Transfer") == 1f, $"squat {squat}, worst step {worst * 1000:F1} mm");
    }

    private static unsafe void KneesOnUnevenHips() {
        // One side of the hips lower and the other higher, thighs as long as each other: the lower one's knee
        // has room to spare on the floor.
        static void Tip(Figure f, float by) {
            var pose = f.Pose;
            for(var i = 0; i < pose->ModelPose.Length; i++)
                if(pose->Skeleton->Bones[i].Name.String is { } name && (name.StartsWith("j_asi_a_") || name.StartsWith("j_asi_b_")))
                    pose->ModelPose.Data[i].Translation.Y += name.EndsWith('l') ? -by : by;
        }
        static float Apart(Two two) => two.Mine.At("j_asi_b_l").X - two.Mine.At("j_asi_b_r").X;
        string[] watch = ["n_hara", "j_asi_b_l", "j_asi_b_r"];
        const float uneven = .015f;
        // The largest step of the hips and knees, and the narrowest and widest the knees have been.
        static (float Step, float Least, float Most) Moves(Two two, string[] watch, int frames, Func<int, float> tip, Action<Two> pose) {
            var last = watch.Select(two.Mine.At).ToArray();
            float step = 0f, least = float.PositiveInfinity, most = 0f;
            for(var n = 0; n < frames; n++) {
                var by = tip(n);
                two.Go(1, t => { Tip(t.Mine, by); pose(t); });
                for(var i = 0; i < watch.Length; i++) {
                    var now = two.Mine.At(watch[i]);
                    step = MathF.Max(step, Vector3.Distance(last[i], now));
                    last[i] = now;
                }
                (least, most) = (MathF.Min(least, Apart(two)), MathF.Max(most, Apart(two)));
            }
            return (step, least, most);
        }

        foreach(var lick in new[] { false, true }) {
            var two = new Two();
            var ask = lick ? new Ask(At(0, .8f, .5f), -Vector3.UnitZ, Lick: true, Paced: true) : new Ask(At(0, .55f, .45f), -Vector3.UnitZ);
            Moves(two, watch, 1, _ => uneven, _ => { });
            var down = Moves(two, watch, 2 * KneelFrames, _ => uneven, t => t.Lean(ask));
            var held = GlideOf(two.Mine).Posture;
            var wanted = lick ? .54f : float.Lerp(.185f, .265f, (held.Sit ?? 0f) / (68f * MathF.PI / 180f));
            var what = $"{(lick ? "a lick" : "a kiss")} on uneven hips";
            Check($"{what}: the knees as far apart as asked", held.Sit.HasValue && MathF.Abs(Apart(two) - wanted) < .002f && down.Step <= .04f,
                $"{Apart(two) * 1000:F1} mm apart for {wanted * 1000:F1}, worst step {down.Step * 1000:F1} mm, {held}");
            var kept = true;
            var sway = Moves(two, watch, 240, n => uneven * MathF.Cos(n * Dt * MathF.Tau / 4), t => { t.Lean(ask); kept &= GlideOf(t.Mine).Posture == held; });
            Check($"{what}: the same knees through the idle's sway", kept && sway.Most - sway.Least < .002f && sway.Step <= .04f,
                $"{held} to {GlideOf(two.Mine).Posture}, {sway.Least * 1000:F1} to {sway.Most * 1000:F1} mm apart, worst step {sway.Step * 1000:F1} mm");
            Crouch(2f);
            var over = Moves(two, watch, 160, _ => uneven, _ => h.Call("stances.LegsByHand", Me.Address, 2f, false));
            Check($"{what}, then the wheel: over to its knees", over.Step <= .04f && MathF.Abs(Apart(two) - .255f) < .002f,
                $"{Apart(two) * 1000:F1} mm apart, worst step {over.Step * 1000:F1} mm");
        }

        var wheel = new Two();
        Moves(wheel, watch, 1, _ => uneven, _ => { });
        foreach(var (what, level, wanted) in new[] { ("sat on the heels", 2f, .255f), ("risen", 2.26f, .17f), ("up again", 0f, 0f) }) {
            Crouch(level);
            var way = Moves(wheel, watch, 160, _ => uneven, _ => h.Call("stances.LegsByHand", Me.Address, level, false));
            Check($"the wheel on uneven hips, {what}: the knees as far apart as asked", way.Step <= .04f && (wanted == 0f || MathF.Abs(Apart(wheel) - wanted) < .002f),
                $"{Apart(wheel) * 1000:F1} mm apart for {wanted * 1000:F1}, worst step {way.Step * 1000:F1} mm");
        }
    }

    /// <summary>One frame of a kiss on their lips: where the two mouths meet, null if they weren't leant.</summary>
    private static Vector3? KissAt(Two t, float w, Vector2 tilt, bool legs) {
        object? Pose() => h.Call("kissing.KissPose", t.Mine.Address, t.Theirs.Address, -2, w, tilt, legs);
        var met = Pose();
        // (two builds side by side: the search for where they meet takes as many frames as the clock says - all of it in this one, before anything's posed)
        while(frames != null && ((System.Collections.IDictionary)h.Get("kissing.kissShares")!)[t.Mine.Address] is { } meeting && Is(meeting, "Searching") && !Is(meeting, "Shown")) met = Pose();
        static bool Is(object meeting, string what) => (bool)Headless.Field(meeting.GetType(), what)!.GetValue(meeting)!;
        return (Vector3?)met;
    }

    private static unsafe void KissWhileHolding() {
        var two = new Two();
        h["GrabCrouchOn"] = true;
        var kiss = new Ask(At(0, .55f, .45f), -Vector3.UnitZ);
        two.Go(KneelFrames + 8, t => t.Lean(kiss));
        var down = GlideOf(two.Mine);
        var body = h.Call("HandBody", Me.Address);
        var pose = Pointer.Box(two.Mine.Pose, typeof(hkaPose*));
        var hands = (Array)h.Get(Headless.OwnHands)!;
        void Hold(int side) {
            hands.SetValue(null, 1 - side);
            hands.SetValue(Headless.New("HandHold", ("Side", side), ("Actor", Pal.Address), ("Zone", -1), ("SurfaceWorld", At(0, .75f, .15f))), side);
        }
        var stays = down.Progress == 1 && down.Posture.Sit.HasValue;
        void Reach(Two t) {
            h.Call("stances.HandsLegs", Me.Address, body, pose, hands, Here, Quaternion.Identity, Vector3.One);
            stays &= Supports($"holding, frame {t.Frame}", t, t.Mine) && GlideOf(t.Mine).Posture == down.Posture;
        }
        Hold(0);
        two.Go(1, Reach);
        h.Put("kissing.kissWeight|kissWeight", Me.Address, 1f);
        // The hands use the mouth's spot from the frame before.
        two.Go(3, t => { Reach(t); t.Lean(kiss); });
        h.Put("kissing.kissWeight|kissWeight");
        two.Go(1, Reach);
        Hold(1);
        two.Go(1, Reach);
        Check("the knees stay down through a kiss and a change of hands", stays && two.Leant && (bool)h.Call("stances.BowingToHands", Me.Address)!,
            $"{down.Posture} to {GlideOf(two.Mine).Posture}");
    }

    private static void LickSway() {
        var two = new Two(apart: .6f);
        var ask = new Ask(At(0, .8f, .5f), -Vector3.UnitZ, Lick: true, Paced: true);
        two.Go(120, t => t.Lean(ask));
        var held = GlideOf(two.Mine);
        var width = two.Mine.At("j_asi_b_l").X - two.Mine.At("j_asi_b_r").X;
        Check("a lick leaves room between the knees", held.Posture.Sit.HasValue && MathF.Abs(width - .54f) < .002f,
            $"{width * 1000:F1} mm apart");
        var start = two.Frame;
        var changed = -1;
        two.Go(20 * 60, t => {
            var sway = .02f * MathF.Sin((t.Frame - start) * Dt * MathF.Tau / 4);
            var spot = ask.At - Vector3.UnitZ * sway;
            t.Lean(ask with { At = spot, LegsAt = spot });
            var now = GlideOf(t.Mine);
            if(changed < 0 && (!t.Leant || now.Releasing || now.Progress != 1 || now.Posture != held.Posture))
                changed = t.Frame - start;
        });
        // At the nearest point a fresh kneel could put the knees only .48 + .11 ahead.
        Check("a lick keeps the same kneel through twenty seconds of sway",
            held.Progress == 1 && held.Posture.KneeAhead > .59f && changed < 0, $"{held.Posture}, first change at frame {changed}");
    }

    private static bool Supports(string what, Two two, Figure f) {
        var glide = GlideOf(f);
        var manual = two.ByHand && f == two.Mine;
        var progress = manual ? StanceValue(f.Address, "W") : glide.Progress;
        if(progress == 0) return false;
        var knees = manual ? StanceValue(f.Address, "Transfer") >= .5f : glide.Posture.Sit.HasValue && progress >= .5f;
        var unit = (two.Standing[(f, "n_hara")].Y - Here.Y) / .95f;
        // (by the wheel, the feet go along with the rest from the start: over the floor, and no further than they've to go)
        var onTheWay = manual && !knees && StanceValue(f.Address, "Transfer") > 0f;
        foreach(var side in new[] { "l", "r" }) {
            if(onTheWay) {
                Vector3 ankle = f.At("j_asi_d_" + side), ball = f.At("j_asi_e_" + side), stood = two.Standing[(f, "j_asi_d_" + side)];
                Held($"{what}, {side}: the foot on its way over the floor", MathF.Min(ankle.Y, ball.Y) - Here.Y > .014f * unit && ankle.Z < stood.Z + .001f && Vector2.Distance(new(ankle.X, ankle.Z), new(stood.X, stood.Z)) < .2f * unit,
                    $"ankle {N(ankle - Here)}, ball {N(ball - Here)}");
                continue;
            }
            var foot = (glide.Posture.Rise > 0 ? "j_asi_e_" : "j_asi_d_") + side;
            var error = knees ? MathF.Abs(f.At("j_asi_b_" + side).Y - Here.Y - .055f * unit) : Vector3.Distance(f.At(foot), two.Standing[(f, foot)]);
            Held($"{what}, {side}: {(knees ? "knee on the floor" : "foot planted")}", error < (knees ? .002f : .001f), $"{error * 1000:0.00} mm");
        }
        Held($"{what}: one glide", !glide.Releasing && (two.Frame == 15 ? progress < .5f : progress == 1), N(progress));
        return true;
    }

    private static void HandOverKneel() {
        var copy = Headless.Someone(Me.Name.TextValue, 201, default);
        _ = new Figure(copy, Here + Vector3.UnitX);
        object? Stance(nint who) => h.Call("scene.Stances.Of", who);
        var kneel = Stance(Me.Address);
        var heights = (Dictionary<nint, float>)h.Get("stances.legStandDrop")!;
        heights[Me.Address] = .012f;
        void Move(bool entering, nint from, nint to) {
            Headless.Answer("IClientState.IsGPosing", _ => entering);
            if(!entering) {
                // The bones come before the windows, and the copy has gone by then.
                h["renderFrame"] = (int)h.Get("renderFrame")! + 1;
                Headless.Kind("Presence")!.GetMethod("Begin", Headless.Any)!.Invoke(null, ["test"]);
                h.Call("StanceMovesRun");
                h.Call("stances.KissStancesHold");
            }
            h.Call("GposeStanceTick");
            h.Call("StanceMovesRun");
            var gone = Stance(from) == null && !heights.ContainsKey(from);
            var kept = kneel != null && ReferenceEquals(Stance(to), kneel) && heights.GetValueOrDefault(to) == .012f;
            Held(entering ? "into GPose, only the copy keeps the kneel" : "out of GPose, only you keep the kneel",
                gone && kept, $"gone from the first {gone}, kept by the second {kept}");
        }
        Headless.Around(Me, Pal, copy);
        Move(true, Me.Address, copy.Address);
        Headless.Around(Me, Pal);
        Move(false, copy.Address, Me.Address);
        heights.Remove(Me.Address);
    }

    private static void Leans(bool show) {
        void Case(string what, Two two, Action<Action<string>> play) {
            bits = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            string Bones(Figure f) => string.Join(" ", new[] { "n_hara", "j_sebo_c", "j_kao", "j_asi_b_l", "j_asi_d_l", "j_te_r" }.Select(b => N(f.At(b) - Here))) + " lips " + N(f.Lip() - Here);
            Scene(what);
            play(when => {
                var name = $"{what}, {when}";
                if(!show && (two.LegsAsked || two.ByHand || two.Shared) && two.Frame > 1) {
                    var mine = Supports(name, two, two.Mine);
                    var theirs = Supports($"{name}, the other", two, two.Theirs);
                    // A shared spot changes both backs even with the legs off. It can still be in the works at frame 15.
                    if(two.Shared) reaching.Add(said.Count, (true, true, two.Frame == 15 && !two.Leant && Meeting<bool>("Searching")));
                    else if(mine || theirs) reaching.Add(said.Count, (mine, theirs, false));
                }
                said.Add($"{name} | {(two.Leant ? "leant" : "not leant")} {Bones(two.Mine)} / {Bones(two.Theirs)}");
            });
            if(show) said.Add($"{what} | bits {Convert.ToHexString(bits.GetHashAndReset())[..16]}");
        }
        void Through(string what, Two two, Action<Two> pose, int frames = 150, Action<string>? then = null) => Case(what, two, note => {
            two.Go(1, pose);
            note("the first frame");
            two.Go(14, pose);
            note("a quarter of a second in");
            two.Go(frames - 15, pose);
            note("there");
            then?.Invoke(what);
        });
        void There(string what, Two two, Vector3 spot, float within) => Held($"{what}: the lips are there", Vector3.Distance(two.Mine.Lip(), spot) < within, $"{Vector3.Distance(two.Mine.Lip(), spot) * 1000:0} mm off");
        var back = -Vector3.UnitZ;

        // ---- to a spot
        foreach(var (what, spot, legs) in new[] { ("a spot at the chest", At(.04f, 1.25f, .32f), false), ("a spot at the chest, the legs too", At(.04f, 1.25f, .32f), true),
            ("a low spot, down on the knees to it", At(-.03f, .55f, .45f), true), ("a spot off to the side", At(.35f, 1.2f, .3f), true) }) {
            var two = new Two();
            Through(what, two, t => t.Lean(new(spot, back, Legs: legs)), then: w => There(w, two, spot, .03f));
        }
        Through("half way into it, the head turned about", new(), t => t.Lean(new(At(0, 1.3f, .3f), Vector3.Normalize(new(.2f, .3f, -1)), W: .5f, Tilt: new(12, -8), Legs: false)));
        Through("the one who's kissed, less", new(), t => t.Leant = Lean(t.Theirs.Address, new(At(0, 1.3f, .2f), Vector3.UnitZ, Amount: .6f, Legs: false)));
        Through("too far off", new(), t => t.Lean(new(At(0, 1.3f, 1.4f), back, Legs: false)), 20);
        var stays = new Two();
        Case("a pose that stays as we left it", stays, note => {
            void Pose(Two t) => t.Lean(new(At(0, 1.25f, .3f), back, Legs: false));
            stays.Go(1, Pose);
            stays.Go(20, Pose, posed: false);
            note("a third of a second on");
            There("a pose that stays as we left it", stays, At(0, 1.25f, .3f), .03f);
        });

        // ---- a mouth's own DPS
        var licks = new Two(apart: .6f);
        var clit = At(0, .82f, .5f);
        Through("a lick", licks, t => {
            var s = .5f - .5f * MathF.Cos(t.Time * 50 / 60 * MathF.Tau);
            t.Lean(new(clit, back, MathF.Min(1, t.Time), Lick: true, LegsAt: clit, Paced: true, Nod: Vector3.UnitY * ((s - .5f) * .25f * .04f), Sway: (2 * s - 1) * 1.5f, Fresh: t.Frame == 0));
        }, 240, w => There(w, licks, clit, .03f));
        var on = 0;
        Case("a lick again, on knees still down", licks, note => {
            licks.Go(40, t => { t.Leant = false; h.Call("KissStancesHold|stances.KissStancesHold"); });
            note("between the two");
            HandOverKneel();
            licks.Go(60, t => t.Lean(new(clit, back, MathF.Min(1, on * Dt), Lick: true, LegsAt: clit, Paced: true, Fresh: on++ == 0)));
            note("a second in");
        });
        var bobs = new Two(apart: .7f);
        Vector3 line = Vector3.Normalize(new(0, .1f, -1)), middle = At(0, .95f, .45f), stroke = default;
        Through("a bob knelt down to", bobs, t => {
            stroke = line * (.05f * MathF.Sin(t.Time * 40 / 60 * MathF.Tau));
            t.Lean(new(middle, line, MathF.Min(1, t.Time), LegsAt: middle, Paced: true, Stroke: stroke));
        }, 240, w => There(w, bobs, middle + stroke, .035f));
        Through("a bob stood up", new(apart: .4f), t => t.Lean(new(At(0, 1.15f, .3f), line, MathF.Min(1, t.Time * 2.5f), Legs: false, Stroke: line * (.04f * MathF.Sin(t.Time * 4)))));

        // ---- the legs somebody else's
        foreach(var (what, level, spot, bad) in new[] { ("crouched by hand, and leant", .6f, At(0, 1, .3f), "j_asi_e_l"),
            ("folded over by hand, and leant", 2f, At(0, .4f, .3f), "j_asi_d_l") }) {
            var two = new Two { ByHand = true };
            Crouch(level);
            void Pose(Two t) => t.Lean(new(spot, back, Legs: false));
            Through(what, two, Pose, then: w => There(w, two, spot, .03f));
            // (the left leg has no target this frame, so it only turns with the hips)
            two.Go(1, t => {
                t.Mine.Unreadable(bad);
                Pose(t);
                var hips = t.Mine.Faces("j_kosi");
                var left = Vector3.Distance(hips, t.Mine.Faces("j_asi_a_l"));
                var right = Vector3.Distance(hips, t.Mine.Faces("j_asi_a_r"));
                Held($"{what}, only the right leg bends with {bad} unreadable", left < .001f && right > .1f, $"left {left}, right {right}");
            });
        }
        var carried = new Two();
        h.Put("carryPosed|scene.carryPosed", Me.Address);
        Through("carried: no legs", carried, t => t.Lean(new(At(0, 1.1f, .4f), back)));

        // ---- the hands on something
        var holds = new Two();
        ((Array)h.Get(Headless.OwnHands)!).SetValue(Headless.New("HandHold", ("Actor", Pal.Address), ("TargetWorld", At(-.15f, 1.1f, .35f))), 1);
        Vector3 Hangs(string side) => holds.Mine.At($"j_te_{side}") - holds.Mine.At($"j_ude_a_{side}");
        Vector3 left = default, right = default;
        // (the hand on it goes there after the mouths: tests/KissHands)
        Through("a hand on something, left to its own step", holds, t => {
            (left, right) = (Hangs("l"), Hangs("r"));
            t.Lean(new(At(0, 1.2f, .35f), back, Legs: false));
        }, then: w => Held($"{w}: both arms hang as they did", Vector3.Distance(Hangs("l"), left) < .002f && Vector3.Distance(Hangs("r"), right) < .002f,
            $"{Vector3.Distance(Hangs("l"), left) * 1000:0.0} and {Vector3.Distance(Hangs("r"), right) * 1000:0.0} mm"));

        // ---- mouth to mouth
        foreach(var (what, mine, theirs, legs) in new[] { ("two as tall as each other kiss", 1f, 1f, true), ("a tall one kisses a small one", 1.12f, .88f, true), ("a small one kisses a tall one", .88f, 1.12f, true), ("two kiss, no legs", 1f, .9f, false) }) {
            var two = new Two(mine, theirs) { Shared = true };
            // Only the one starting the kiss has turned off crouching. The other can still rise.
            float ToeSlip(string toe) => Vector3.Distance(two.Theirs.At(toe), two.Standing[(two.Theirs, toe)]);
            var slip = 0f;
            Through(what, two, t => {
                t.Leant = KissAt(t, MathF.Min(1, t.Time * 3), new Vector2(4 * MathF.Sin(t.Frame * .1f), 0), legs) != null;
                if(!legs) slip = MathF.Max(slip, MathF.Max(ToeSlip("j_asi_e_l"), ToeSlip("j_asi_e_r")));
            }, then: w => Held($"{w}: their mouths meet", Vector3.Distance(two.Mine.Lip(), two.Theirs.Lip()) <= .02f, $"{Vector3.Distance(two.Mine.Lip(), two.Theirs.Lip()) * 1000:0} mm apart"));
            if(!legs) {
                var heel = two.Theirs.At("j_asi_d_l").Y - two.Standing[(two.Theirs, "j_asi_d_l")].Y;
                Held($"{what}: the other rises over planted toes", heel > .02f && slip < .001f,
                    $"heel up {heel * 1000:F1} mm, toes moved {slip * 1000:F2} mm");
            }
        }

        // (down only when the kiss starts, standing again in the very same place)
        var rise = new Two();
        rise.Theirs.Lower = .2f;
        Vector3 met = default;
        void Kiss(Two t) => met = KissAt(t, 1f, Vector2.Zero, true) ?? met;
        float Across() => met.Z - Here.Z;
        rise.Go(1, Kiss);
        var failedAt = show ? 0 : Meeting<int>("Made");
        rise.Theirs.Lower = 0;
        rise.Go(19, Kiss);
        var before = Across();
        var waited = show || Meeting<int>("Made") == failedAt;
        rise.Go(1, Kiss);
        var retried = show || Meeting<int>("Made") == failedAt + 20;
        for(var i = 0; i < 4 && Across() == before; i++) rise.Go(1, Kiss);
        var first = Across();
        rise.Go(20, Kiss);
        var after = Across();
        Held("stood up without moving: after 20 frames the kiss glides back to halfway",
            waited && retried && before > .30f && first < before && first > .30f && MathF.Abs(after - .25f) < .001f, $"{before}, {first}, {after}");

        if(!show) {
            var pair = new Two();
            var lines = new List<string>();
            Headless.Answer("IPluginLog.Information", args => {
                if(args.OfType<string>().FirstOrDefault() is { } line && line.StartsWith("[kiss] lips ")) lines.Add(line);
                return null;
            });
            void Hold(int frames) {
                h.Going("Kisses", "", [new object?[] { Me.Address, Pal.Address, -2, Vector2.Zero, 0 }]);
                pair.Go(frames, _ => h.Call("kissFrame.Apply"));
            }
            h["LoggingOn|loggingOn"] = true;
            try {
                pair.Theirs.Lower = .2f;
                Hold(25);
                pair.Theirs.Lower = 0;
                Hold(35);   // (shared now, still the same kiss)
                h.Going("Kisses", "");
                pair.Go(1, _ => h.Call("kissFrame.Apply"));
                (h["LipsOffset"], h["LipsOffsetSet"]) = (new Vector3(.01f, 0, 0), true);
                Hold(30);
            } finally {
                h["LoggingOn|loggingOn"] = false;
                StandIn.Answers.TryRemove("IPluginLog.Information", out _);
            }
            Held("one gap per kiss, even when the height is tried again", lines.Count == 2 && lines.All(l => l.Contains("mm apart")) &&
                lines[0].Contains("lips not shared (lip bones, lip bones)") && lines[1].Contains("lips shared (clicked, lip bones)"), string.Join(" / ", lines));
        }

        // ---- where a mouth is
        var mouths = new Two();
        void Say(string what) => said.Add($"{what} | {(Mouth(Me.Address) is { } at ? N(at - Here) : "none")}");
        void Open(Two t) { t.Mine.Mouth(new(0, -.02f, .01f)); Mouth(Me.Address); }
        bits = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        mouths.Go(1, _ => { });
        Say("a mouth, as the face has it");
        mouths.Go(6, Open);
        Say("...opened a tenth of a second ago: on its way");
        mouths.Go(60, Open);
        Say("...a second ago: there");
        // (a new body in the old one's place, its mouth shut: not on its way there from the last one's)
        Leaning("Forget", Me.Address);
        mouths.Go(1, _ => Mouth(Me.Address));
        Held("forgotten, a mouth is where the new face has it at once", Vector3.Distance(Mouth(Me.Address) ?? default, mouths.Mine.Lip() + new Vector3(0, 0, .004f)) < .002f, $"{Mouth(Me.Address)}, {mouths.Mine.Lip()}");
        mouths.Go(70, Open);
        (h["LipsOffset"], h["LipsOffsetSet"]) = (new Vector3(.01f, .02f, 0), true);
        Say("...clicked elsewhere");
        Headless.Around(Me);
        said.Add($"...of nobody there any more | {(Mouth(Pal.Address) == null ? "none" : "one")}");
    }
}
