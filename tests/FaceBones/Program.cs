using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace GrabbySlappy.Tests;

// The lips are followed by their bones, each found by name once and remembered by its number. Turned into another race, the new
// face can be right where the old one was in memory, its bones numbered otherwise: a cigarette sat at the nose. No game needed.
internal static unsafe class Program {
    private static int failed;

    private static void Check(string what, bool ok, string saw) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {saw}");
        if(!ok) failed++;
    }

    // (the first bones of two faces, in the game's own order: a Miqo'te woman's, and a Viera woman's with her ears among them)
    private static readonly string[] Miqote = ("j_kao j_ago j_f_face j_f_ago j_f_dhoho_l j_f_dhoho_r j_f_dmemoto_l j_f_dmemoto_r j_f_dmiken_l j_f_dmiken_r j_f_dslip_l j_f_dslip_r " +
        "j_f_eye_l j_f_eye_r j_f_eyeprm_01_l j_f_eyeprm_01_r j_f_eyeprmroll_l j_f_eyeprmroll_r j_f_hagukiup j_f_hana_l j_f_hana_r j_f_hoho_l j_f_hoho_r j_f_mab_l j_f_mab_r j_f_mayu_l j_f_mayu_r " +
        "j_f_miken_01_l j_f_miken_01_r j_f_mmayu_l j_f_mmayu_r j_f_shoho_l j_f_shoho_r j_f_uhana j_f_ulip_01_l j_f_ulip_01_r j_f_umlip_01_l j_f_umlip_01_r j_f_uslip_l j_f_uslip_r j_f_bero_01 " +
        "j_f_dago j_f_dlip_01_l j_f_dlip_01_r").Split(' ');
    private static readonly string[] Viera = ("j_kao j_ago j_f_face j_zera_a_l j_zera_a_r j_zerb_a_l j_zerb_a_r j_zerc_a_l j_zerc_a_r j_zerd_a_l j_zerd_a_r j_f_ago j_f_dhoho_l j_f_dhoho_r " +
        "j_f_dmemoto_l j_f_dmemoto_r j_f_dmiken_l j_f_dmiken_r j_f_dslip_l j_f_dslip_r j_f_eye_l j_f_eye_r j_f_eyeprm_01_l j_f_eyeprm_01_r j_f_eyeprmroll_l j_f_eyeprmroll_r j_f_hagukiup " +
        "j_f_hana_l j_f_hana_r j_f_hoho_l j_f_hoho_r j_f_mab_l j_f_mab_r j_f_mayu_l j_f_mayu_r j_f_miken_01_l j_f_miken_01_r j_f_mmayu_l j_f_mmayu_r j_f_shoho_l j_f_shoho_r j_f_uhana " +
        "j_f_ulip_01_l j_f_ulip_01_r j_f_umlip_01_l j_f_umlip_01_r j_f_uslip_l j_f_uslip_r j_zera_b_l j_zera_b_r j_zerb_b_l j_zerb_b_r j_zerc_b_l j_zerc_b_r j_zerd_b_l j_zerd_b_r j_f_bero_01 " +
        "j_f_dago j_f_dlip_01_l j_f_dlip_01_r").Split(' ');
    private static readonly string[] Lips = { "j_f_ulip_01_l", "j_f_ulip_01_r", "j_f_dlip_01_l", "j_f_dlip_01_r" };

    // (the middle of the lips' bones off the head's joint, mm up and ahead, and how high the hips are: the game's own files)
    private static readonly (string Who, float Up, float Ahead, float Hips)[] Faces = {
        ("Miqo'te man", -24.8f, 58.6f, 1.077f), ("Au Ra woman", -18.4f, 54.7f, .999f), ("Miqo'te woman", -16.4f, 60.8f, .999f), ("Viera woman", -25.0f, 52.4f, 1.04f),
    };

    private static bool Is(string? kept, string name) {
        var text = kept == null ? 0 : Marshal.StringToCoTaskMemUTF8(kept);
        try { return BoneName.Is((byte*)text, name); } finally { Marshal.FreeCoTaskMem(text); }
    }

    private static int Main(string[] args) {
        foreach(var (what, was, now) in new[] { ("Miqo'te to Viera", Miqote, Viera), ("Viera to Miqo'te", Viera, Miqote) }) {
            var same = Lips.Count(name => Is(was[Array.IndexOf(was, name)], name));
            Check($"{what}, before: the lips' bones are known again", same == Lips.Length, $"{same} of {Lips.Length}");
            var there = Lips.Select(name => Array.IndexOf(was, name)).Select(i => i < now.Length ? now[i] : "none").ToArray();
            var taken = Lips.Where((name, i) => Is(there[i], name)).Count();
            Check($"{what}, after: none of those numbers is taken for a lip", taken == 0, string.Join(", ", there));
        }
        Check("a longer or shorter name isn't it", !Is("j_f_ulip_01_l", "j_f_ulip_01") && !Is("j_f_ulip_01", "j_f_ulip_01_l") && !Is("", "j_kao"), "j_f_ulip_01 / j_f_ulip_01_l");
        Check("no name isn't it", !Is(null, "j_kao"), "null");
        // (lips that can't be read: by the face's own skeleton. The head's joint turned as the game has it, a quarter over; whatever way
        // the face's own is turned makes no difference)
        var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        foreach(var (who, up, ahead, hips) in Faces) {
            var real = new Vector3(0, up, ahead) / 1000;
            var worst = 0f;
            foreach(var turned in new[] { Quaternion.Identity, quarter, Quaternion.CreateFromYawPitchRoll(.4f, -.7f, 1.1f) }) {
                var headAt = new Vector3(.1f, 1.4f, -.2f);
                var lipAt = headAt + Vector3.Transform(Vector3.Transform(real, Quaternion.Inverse(quarter)), turned);
                worst = MathF.Max(worst, Vector3.Distance(LipRest.Off(headAt, turned, lipAt, quarter), real));
            }
            Check($"{who}: the lips at rest are where the face has them", worst < 1e-4f, $"{worst * 1000:0.000} mm off");
            var unit = hips / .95f;
            var guess = Vector3.Distance(new Vector3(0, LipRest.Up, LipRest.Out) * unit, real);
            var before = Vector3.Distance(new Vector3(0, .022f, .098f) * unit, real);
            Check($"{who}: with no lip bones at all, near enough", guess < .008f && before > .05f, $"{guess * 1000:0} mm off (it was {before * 1000:0})");
        }
        // (where it's asked needs the game: only read, so it doesn't go unseen)
        var folder = args.Length > 0 ? args[0] : typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Source").Value!;
        var asks = File.ReadLines(Path.Combine(folder, "LooseChains.cs")).Any(line => line.Contains("anyBoneCache.TryGetValue") && line.Contains("StillBone("));
        Check("a remembered bone's name is looked at before it's used", asks, "LooseChains.cs");
        bool Has(string file, params string[] all) { var text = File.ReadAllText(Path.Combine(folder, file)); return all.All(text.Contains); }
        Check("lips that can't be read are taken from the face at rest", Has("Kiss.cs", "LipAtRest(lipPose, lipIndex, restHead)", "lips = own"), "Kiss.cs");
        Check("another body: what was found by where the last one's skeletons were is let go of", Has("RpNewBody.cs", "anyBoneCache.TryRemove(key", "(restTurns, armHandRest, gripBoneLocal, elbowFront) = (new(), new(), new(), new())", "(had.Skeleton, had.Drawn) = (0, null)"), "RpNewBody.cs");
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed;
    }
}
