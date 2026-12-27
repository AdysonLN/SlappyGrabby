using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

// The arm, the back, the head and the eyes of somebody with a phone (PhonePoser, source/Phone.cs), on a body that moves: every way of holding
// it, yours and a pair's (Scenes.cs). The built GrabbySlappy.dll outside the game (tests/Contracts/Headless.cs).
//   dotnet run                            today's Debug build against arms.txt, written by the build from before the phone's sums went to APE
//   dotnet run -- write [<dll>]           writes arms.txt: only when it's meant to be held otherwise
//   dotnet run -- frames <dll> <file> [fps] [nudge]   every bone of every frame; the lens that many metres further off
//   dotnet run -- against <old> <new>     two of those: how far apart, and the longest step from one frame to the next
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static int Main(string[] args) {
        if(args is ["against", var old, var newer]) return Against(old, newer);
        var dll = args.Length > 1 ? args[1] : Path.Combine(Headless.Meta("Here"), "..", "..", "source", "bin", "Debug", "GrabbySlappy.dll");
        Headless.Load(dll);
        return Run(args);
    }

    // (Dalamud's own dlls are only found from there on)
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int Run(string[] args) {
        if(args.Length > 4) Scenes.Nudge = float.Parse(args[4], CultureInfo.InvariantCulture);
        if(args is ["frames", _, var to, ..]) return Frames(to, args.Length > 3 ? float.Parse(args[3], CultureInfo.InvariantCulture) : 60);
        var said = new List<string>();
        foreach(var scene in Scenes.All()) said.AddRange(Said(scene));
        var file = Path.Combine(Headless.Meta("Here"), "arms.txt");
        if(args is ["write", ..]) { File.WriteAllLines(file, said); Console.WriteLine($"{said.Count} lines written"); return 0; }
        var was = File.ReadAllLines(file);
        Check("as many moments as are written down", was.Length == said.Count, $"{said.Count}, {was.Length} in arms.txt");
        foreach(var scene in was.Zip(said).GroupBy(p => p.First.Split(" | ")[0].Split(" at ")[0]))
            Check(scene.Key, scene.All(p => Near(p.First, p.Second)), scene.Where(p => !Near(p.First, p.Second)).Select(p => $"{p.Second}\n     was {p.First}").FirstOrDefault());
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private const int Every = 48;   // (frames, of 60 a second)

    /// <summary>A scene's moments as text: where each joint is (mm, off where they stand) and how the hand, the head, the eyes and the phone are turned.</summary>
    private static List<string> Said(Scenes.One scene) {
        var said = new List<string>();
        Scenes.Play(scene, 1 / 60f, (_, frame, body, all) => {
            if(frame % Every != Every - 1) return;
            var line = $"{scene.Name} at {frame} |";
            foreach(var (name, at, turn) in all) {
                var short_ = name switch { "j_sebo_c" => "chest", "j_kao" => "head", "j_f_eye_l" => "eye", "phone" or "stick's phone" => name, _ when name.StartsWith("picture") || name == "stick's end" => name,
                    "j_ude_a_l" or "j_ude_b_l" or "j_te_l" or "j_ude_a_r" or "j_ude_b_r" or "j_te_r" or "j_naka_b_l" or "j_naka_b_r" or "j_asi_d_l" => name, _ => null };
                if(short_ == null) continue;
                line += FormattableString.Invariant($" {short_} {N(at.X)},{N(at.Y)},{N(at.Z)}");
                if(turn == Quaternion.Identity) continue;
                var (a, b) = (Vector3.Transform(Vector3.UnitX, turn), Vector3.Transform(Vector3.UnitZ, turn));
                line += FormattableString.Invariant($" {N(a.X)},{N(a.Y)},{N(a.Z)},{N(b.X)},{N(b.Y)},{N(b.Z)}");
            }
            said.Add(line);
        });
        return said;
        static string N(float v) => ((int)MathF.Round(v * 1000)).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>To three millimetres, or a sixth of a degree.</summary>
    private static bool Near(string a, string b) {
        string[] x = a.Split(' ', ','), y = b.Split(' ', ',');
        return x.Length == y.Length && x.Zip(y).All(p => p.First == p.Second || int.TryParse(p.First, CultureInfo.InvariantCulture, out var m) && int.TryParse(p.Second, CultureInfo.InvariantCulture, out var n) && Math.Abs(m - n) <= 3);
    }

    // ---- two builds, frame by frame

    private static int Frames(string to, float fps) {
        using var file = new BinaryWriter(File.Create(to));
        foreach(var scene in Scenes.All()) {
            file.Write((byte)1);
            file.Write(scene.Name);
            Scenes.Play(scene, 1 / fps, (_, _, _, all) => {
                file.Write((byte)0);
                var list = all.ToList();
                file.Write(list.Count);
                foreach(var (name, at, turn) in list) {
                    file.Write(name);
                    foreach(var x in (ReadOnlySpan<float>)[at.X, at.Y, at.Z, turn.X, turn.Y, turn.Z, turn.W]) file.Write(x);
                }
            });
        }
        return 0;
    }

    private static string? Part(string bone) => bone switch {
        "phone" or "stick's end" or "stick's phone" => "the phone", "hand in the picture" => bone, _ when bone.StartsWith("picture") => "the picture",
        _ when bone.StartsWith("j_f_") => "eyes", "j_kubi" or "j_kao" => "neck and head", _ when bone.StartsWith("j_asi_") || bone is "n_hara" or "j_kosi" => "hips and legs", _ when bone.StartsWith("j_sebo_") => "back",
        _ when bone.StartsWith("j_sako_") || bone.StartsWith("j_ude_") || bone.StartsWith("j_te_") => "arms", _ when bone.StartsWith("n_h") && bone != "n_hara" => "arms' helpers", "n_root" => null, _ => "fingers" };

    private static int Against(string before, string now) {
        using BinaryReader a = new(File.OpenRead(before)), b = new(File.OpenRead(now));
        var scene = "";
        var worst = new Dictionary<(string Scene, string Part), (float Mm, float Degrees, string Where, float StepOld, float StepNew, int Off, int All)>();
        Dictionary<string, (Vector3 Old, Vector3 New)> last = [];
        var frame = 0;
        while(a.BaseStream.Position < a.BaseStream.Length) {
            var mark = a.ReadByte();
            if(b.ReadByte() != mark) throw new InvalidDataException("not the same moves");
            if(mark == 1) {
                scene = a.ReadString();
                if(b.ReadString() != scene) throw new InvalidDataException("not the same scenes");
                (last, frame) = ([], 0);
                continue;
            }
            Dictionary<string, (Vector3 At, Quaternion Turn)> One(BinaryReader file) {
                var all = new Dictionary<string, (Vector3, Quaternion)>();
                for(var n = file.ReadInt32(); n > 0; n--)
                    all[file.ReadString()] = (new(file.ReadSingle(), file.ReadSingle(), file.ReadSingle()), new(file.ReadSingle(), file.ReadSingle(), file.ReadSingle(), file.ReadSingle()));
                return all;
            }
            var (was, its) = (One(a), One(b));
            frame++;
            if(!was.Keys.ToHashSet().SetEquals(its.Keys)) Console.WriteLine($"{scene}, frame {frame}: not the same things there: {string.Join(", ", was.Keys.Except(its.Keys).Concat(its.Keys.Except(was.Keys)))}");
            foreach(var (name, (at, turn)) in was) {
                if(Part(name) is not { } part || !its.TryGetValue(name, out var on)) continue;
                worst.TryGetValue((scene, part), out var w);
                var mm = Vector3.Distance(at, on.At) * 1000;
                var degrees = 2 * MathF.Asin(MathF.Min(1, .5f * MathF.Min((turn - on.Turn).Length(), (turn + on.Turn).Length()))) * 180 / MathF.PI;
                if(!float.IsFinite(mm + degrees)) (mm, degrees) = (float.PositiveInfinity, float.PositiveInfinity);
                w.All++;
                if(mm > 1 || degrees > .25f) w.Off++;
                if(mm > w.Mm || degrees > w.Degrees && mm > w.Mm * .5f) w.Where = $"{name}, frame {frame}";
                (w.Mm, w.Degrees) = (MathF.Max(w.Mm, mm), MathF.Max(w.Degrees, degrees));
                if(last.TryGetValue(name, out var l)) (w.StepOld, w.StepNew) = (MathF.Max(w.StepOld, Vector3.Distance(l.Old, at) * 1000), MathF.Max(w.StepNew, Vector3.Distance(l.New, on.At) * 1000));
                last[name] = (at, on.At);
                worst[(scene, part)] = w;
            }
        }
        foreach(var part in worst.GroupBy(w => w.Key.Part)) {
            var all = part.Select(p => p.Value).ToList();
            Console.WriteLine(FormattableString.Invariant($"{part.Key}: at most {all.Max(w => w.Mm):0.000} mm, {all.Max(w => w.Degrees):0.000} degrees; over 1 mm or .25 degrees {all.Sum(w => (long)w.Off)} of {all.Sum(w => (long)w.All)}; longest step {all.Max(w => w.StepOld):0.0} mm before, {all.Max(w => w.StepNew):0.0} now"));
            foreach(var ((where, _), w) in part.Where(p => p.Value.Mm > .5f || p.Value.Degrees > .1f).OrderByDescending(p => p.Value.Mm).Take(12))
                Console.WriteLine(FormattableString.Invariant($"     {where}: {w.Mm:0.00} mm, {w.Degrees:0.00} degrees ({w.Where}), {w.Off} of {w.All}; step {w.StepOld:0.0} -> {w.StepNew:0.0}"));
        }
        return 0;
    }
}
