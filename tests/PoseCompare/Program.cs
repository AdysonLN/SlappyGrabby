using System;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GrabbySlappy.Tests;

// dotnet run -- before.pose after.pose [noise.pose] [--all]: what's drawn differently after a change. noise.pose: the same build
// as before.pose, the scene recorded a second time - each bone's limit is then above what it differs by anyway. Ends with 0: the
// same, 1: different, 2: couldn't be compared. Without files: the comparer's own checks on made-up recordings.
internal static class Program {
    private static int failed;

    private static int Main(string[] args) {
        var files = args.Where(a => a != "--all").ToArray();
        if(files.Length == 0) return Checks();
        if(files.Length is < 2 or > 3) { Console.WriteLine("dotnet run -- before.pose after.pose [noise.pose] [--all]"); return 2; }
        try {
            var read = files.Select(PoseFile.Read).ToArray();
            for(var i = 0; i < read.Length; i++)
                Console.WriteLine($"{new[] { "before", "after ", "noise " }[i]}: {read[i].Label}, {read[i].Build}, {read[i].Frames.Count} frames, {string.Join(", ", read[i].Actors.Select(a => $"{a.Key} ({a.Parts.Sum(p => p.Length)} bones)"))}");
            if(read.Length == 3 && read[2].Build != read[0].Build) { Console.WriteLine("the noise has to be of the same build as before"); return 2; }
            var noise = read.Length == 3 ? Compare.Of(read[0], read[2]) : null;
            if(noise != null) Say("noise, over the plain limit", noise, noise.Different(), 5);
            var result = Compare.Of(read[0], read[1]);
            var different = result.Different(noise);
            Say("different", result, different, args.Contains("--all") ? int.MaxValue : 40);
            return different.Count == 0 ? 0 : 1;
        } catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException) { Console.WriteLine($"can't be compared: {ex.Message}"); return 2; }
    }

    private static void Say(string what, Compare.Result result, System.Collections.Generic.List<(Compare.Row Row, Compare.Apart Limit)> rows, int most) {
        foreach(var note in result.Notes) Console.WriteLine($"  ({note})");
        var read = result.Rows.Where(r => r.Only == null).ToList();
        if(read.Count > 0) Console.WriteLine(FormattableString.Invariant($"most of all bones: {read.Max(r => r.Worst.Mm):0.000} mm, {read.Max(r => r.Worst.Degrees):0.000} degrees, scale {read.Max(r => r.Worst.Scale):0.0000}"));
        Console.WriteLine($"{what}: {rows.Count} of {result.Rows.Count}");
        foreach(var (r, limit) in rows.Take(most))
            Console.WriteLine($"  {r.Actor} {r.Bone}, {(r.Stage == PoseFile.Before ? "before the hands" : "as drawn")}: " + (r.Only ??
                FormattableString.Invariant($"{r.Middle.Mm:0.00} mm, {r.Middle.Degrees:0.00} degrees, scale {r.Middle.Scale:0.000}; shakes by {r.Shake.Mm:0.00} mm, {r.Shake.Degrees:0.00} degrees more or less (limit {limit.Mm:0.00} mm, {limit.Degrees:0.00} degrees)")));
        if(rows.Count > most) Console.WriteLine($"  ... and {rows.Count - most} more (--all)");
    }

    // ---------------------------------------------------------------- the checks

    private static void Check(string what, bool good) {
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}");
        if(!good) failed++;
    }

    private const int Hand = 2, Hair = 3;   // (the bones' places in what's made up below)

    /// <summary>You and one other: three bones of the body and one of the hair each, all as given.</summary>
    private static PoseFile Made(Func<int, int, int, int, (Vector3 At, Quaternion Turn)>? of = null, string other = "#201", int frames = 60, Vector3 stands = default) {
        string[][] bones = { new[] { "n_root", "j_kosi", "j_te_l" }, Array.Empty<string>(), new[] { "j_kao" } };
        var file = new PoseFile { Label = "made up", Build = "1", Actors = new PoseFile.Actor[] { new("self", bones), new(other, bones) } };
        for(var f = 0; f < frames; f++) {
            var frame = new float[file.FrameLength];
            for(var stage = 0; stage < PoseFile.Stages; stage++)
                for(var a = 0; a < 2; a++)
                    for(var b = -1; b < 4; b++) {
                        var turn = Quaternion.CreateFromYawPitchRoll(b * 0.7f, a, 0.3f);
                        var at = b < 0 ? stands + new Vector3(a, 0, 0) : new Vector3(b * 0.3f, 1, a * 0.1f);
                        if(of != null) { var (moved, turned) = of(f, stage, a, b); at += moved; turn = Quaternion.Normalize(turned * turn); }
                        new[] { at.X, at.Y, at.Z, turn.X, turn.Y, turn.Z, turn.W, 1, 1, 1 }.CopyTo(frame, file.At(stage, a) + (b + 1) * PoseFile.Floats);
                    }
            file.Frames.Add(frame);
        }
        return file;
    }

    private static Func<int, int, int, int, (Vector3, Quaternion)> Only(int bone, Vector3 at, float degrees = 0, int stage = PoseFile.Drawn) =>
        (_, s, a, b) => a == 0 && s == stage && b == bone ? (at, Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180)) : (Vector3.Zero, Quaternion.Identity);

    private static int Count(PoseFile a, PoseFile b, PoseFile? noise = null) => Compare.Of(a, b).Different(noise == null ? null : Compare.Of(a, noise)).Count;

    private static int Checks() {
        var plain = Made();
        Check("the same twice: nothing", Count(plain, Made()) == 0);

        var moved = Compare.Of(plain, Made(Only(Hand, new(0, 0.0006f, 0)))).Different();
        Check("a hand 0.6 mm off as drawn: that bone, there, and no other", moved.Count == 1 && moved[0].Row is { Actor: "self", Bone: "0:j_te_l", Stage: PoseFile.Drawn } && Math.Abs(moved[0].Row.Middle.Mm - 0.6) < 0.01);
        Check("0.4 mm off: nothing", Count(plain, Made(Only(Hand, new(0, 0.0004f, 0)))) == 0);
        Check("0.12 degrees off: found", Count(plain, Made(Only(Hair, default, 0.12f))) == 1);
        Check("0.08 degrees off: nothing", Count(plain, Made(Only(Hair, default, 0.08f))) == 0);
        Check("off before the hands: found there", Compare.Of(plain, Made(Only(Hand, new(0.01f, 0, 0), 0, PoseFile.Before))).Different() is [{ Row.Stage: PoseFile.Before }]);

        var negated = Made();
        foreach(var frame in negated.Frames) for(var i = 0; i < frame.Length; i += PoseFile.Floats) for(var q = 3; q < 7; q++) frame[i + q] = -frame[i + q];
        Check("the same turn written the other way round: nothing", Count(plain, negated) == 0);

        var scaled = Made();
        foreach(var frame in scaled.Frames) frame[scaled.At(PoseFile.Drawn, 1) + (Hand + 1) * PoseFile.Floats + 8] = 1.02f;
        Check("a bone drawn 2% bigger: found", Count(plain, scaled) == 1);

        (Vector3, Quaternion) Flicker(int f, int s, int a, int b) => (a == 0 && s == PoseFile.Drawn && b == Hand ? new Vector3(f % 2 == 0 ? 0.004f : -0.004f, 0, 0) : Vector3.Zero, Quaternion.Identity);
        var flicker = Compare.Of(plain, Made(Flicker)).Different();
        Check("a hand that flickers round the same place: found, by its shake", flicker.Count == 1 && flicker[0].Row.Middle.Mm < 0.01 && Math.Abs(flicker[0].Row.Shake.Mm - 4) < 0.01);

        // (the noise: this build's hand comes out 2 mm off by itself)
        var noise = Made(Only(Hand, new(0, 0.002f, 0)));
        Check("2.5 mm where the same build differs by 2: nothing", Count(plain, Made(Only(Hand, new(0, 0.0025f, 0))), noise) == 0);
        Check("4 mm there: found", Count(plain, Made(Only(Hand, new(0, 0.004f, 0))), noise) == 1);
        Check("0.6 mm on a bone without noise: found", Count(plain, Made(Only(Hair, new(0, 0.0006f, 0))), noise) == 1);

        Check("the scene set up somewhere else: nothing", Count(plain, Made(stands: new(100, 5, -30))) == 0);
        Check("the other one standing 5 mm off: found, in both stages", Count(plain, Made((_, _, a, b) => (a == 1 && b == -1 ? new Vector3(0, 0, 0.005f) : Vector3.Zero, Quaternion.Identity))) == 2);

        var elsewhere = Compare.Of(plain, Made(other: "#230"));
        Check("the other one at another place in the game's list: taken for the same, and said so", elsewhere.Different().Count == 0 && elsewhere.Notes.Count == 1);

        var alone = Made();
        alone.Frames.Clear();
        alone.Actors = new[] { alone.Actors[0] };
        foreach(var frame in plain.Frames) alone.Frames.Add(frame[..alone.Actors[0].Length].Concat(frame[plain.At(PoseFile.Drawn, 0)..plain.At(PoseFile.Drawn, 1)]).ToArray());
        Check("someone missing: said, the rest compared", Compare.Of(plain, alone).Different() is [{ Row: { Actor: "#201", Only: not null } }]);

        var unread = Made();
        foreach(var frame in unread.Frames) frame[unread.At(PoseFile.Drawn, 0) + (Hair + 1) * PoseFile.Floats] = float.NaN;
        Check("a bone never read in one of them: said", Compare.Of(plain, unread).Different() is [{ Row.Only: not null }]);
        Check("a bone never read in either: noted, the rest compared", Compare.Of(unread, unread) is { Notes.Count: 1 } both && both.Different().Count == 0);
        var nothing = Made();
        foreach(var frame in nothing.Frames) Array.Fill(frame, float.NaN);
        Check("nothing read in either: not the same", Count(nothing, nothing) > 0);
        var gone = Made();
        for(var f = 3; f < 60; f++) Array.Fill(gone.Frames[f], float.NaN, gone.At(PoseFile.Drawn, 1), gone.Actors[1].Length);
        Check("someone gone after three frames: said", Compare.Of(plain, gone).Different() is [{ Row: { Actor: "#201", Stage: PoseFile.Drawn, Only: not null } }]);
        var once = Made();
        once.Frames[7][once.At(PoseFile.Drawn, 0) + (Hair + 1) * PoseFile.Floats] = float.NaN;
        Check("a bone not read in one frame: that frame left out", Count(plain, once) == 0);
        Check("a recording without frames isn't the same as anything", Count(plain, Made(frames: 0)) == 1);

        var folder = Directory.CreateTempSubdirectory("slappy-poses-").FullName;
        try {
            var path = Path.Combine(folder, "one.pose");
            unread.Write(path);
            var back = PoseFile.Read(path);
            Check("written and read back: all of it", back.Label == unread.Label && back.Build == unread.Build && back.Actors.Length == 2 && back.Actors[1].Key == "#201"
                && back.Actors.Zip(unread.Actors).All(a => a.First.Parts.Zip(a.Second.Parts).All(p => p.First.SequenceEqual(p.Second)))
                && back.Frames.Count == 60 && back.Frames.Zip(unread.Frames).All(f => f.First.SequenceEqual(f.Second)) && Directory.GetFiles(folder).Length == 1);
            var bytes = File.ReadAllBytes(path);
            File.WriteAllBytes(path, bytes[..^10]);
            Check("one cut off: refused", Refused(path));
            File.WriteAllText(path, "something else entirely");
            Check("not a recording: refused", Refused(path));
            Check("... and the command ends with 2", Main(new[] { path, path }) == 2);
        } finally { Directory.Delete(folder, true); }

        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    private static bool Refused(string path) {
        try { PoseFile.Read(path); return false; } catch(InvalidDataException) { return true; }
    }
}
