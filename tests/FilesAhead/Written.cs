using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

/// <summary>Files the game loads (source/WrittenFiles.cs): whole or not there, whatever a crash, another game or the game itself did to them.</summary>
internal static class Written {
    public static void Run(Action<string, bool, object?> check) {
        var folder = Path.Combine(Path.GetTempPath(), "slappy-written-" + Guid.NewGuid().ToString("N")[..8]);
        try { In(folder, (what, ok) => check(what, ok, null)); } finally { Directory.Delete(folder, true); }
    }

    private static void In(string root, Action<string, bool> check) {
        var folder = Path.Combine(root, "not there yet");
        string At(string name) => Path.Combine(folder, name);
        bool Clean() => !Directory.GetFiles(folder, "*.new").Any();
        var right = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();
        var made = 0;
        Func<byte[]> make = () => { made++; return right; };
        {
            var files = new WrittenFiles();
            check("written, its folder too", files.Ready(At("a"), make) == At("a") && File.ReadAllBytes(At("a")).SequenceEqual(right) && Clean());
            files.Ready(At("a"), make);
            check("...asked again: not made again", made == 1);
            File.Delete(At("a"));
            check("...gone: there again", File.Exists(files.Ready(At("a"), make)) && made == 2);
            File.WriteAllBytes(At("a"), right[..100]);
            check("...cut short: whole again", File.ReadAllBytes(files.Ready(At("a"), make)).SequenceEqual(right));
        }
        foreach(var (what, left) in new[] { ("half of one", right[..2000]), ("nothing in it", []), ("the right length, but empty", new byte[right.Length]) }) {
            File.WriteAllBytes(At("left"), left);
            check($"what a crash left, {what}: whole after the next start", File.ReadAllBytes(new WrittenFiles().Ready(At("left"), make)).SequenceEqual(right));
        }
        {
            using var open = new FileStream(At("a"), FileMode.Open, FileAccess.Read, FileShare.Read);
            var fine = true;
            try { WrittenFiles.Put(At("a"), right); } catch(Exception) { fine = false; }
            check("as it should be, and the game has it open: left alone", fine);
        }
        {
            File.WriteAllBytes(At("old"), [1, 2, 3]);
            var open = new FileStream(At("old"), FileMode.Open, FileAccess.Read, FileShare.Read);
            var closes = Task.Run(() => { Thread.Sleep(120); open.Dispose(); });
            WrittenFiles.Put(At("old"), right);
            closes.Wait();
            check("another in its place, open for a moment: there after it", File.ReadAllBytes(At("old")).SequenceEqual(right) && Clean());
        }
        {
            File.WriteAllBytes(At("held"), [1, 2, 3]);
            var threw = false;
            using(new FileStream(At("held"), FileMode.Open, FileAccess.Read, FileShare.Read))
                try { WrittenFiles.Put(At("held"), right); } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { threw = true; }
            check("...open for good: told, the old one as it was, nothing left over", threw && File.ReadAllBytes(At("held")).Length == 3 && Clean());
        }
        {
            var files = new WrittenFiles();
            foreach(var name in new[] { "skin_gold_7.mtrl", "skin_gold_5a1020_1.mtrl", "skin_gold_x.mtrl" }) File.WriteAllBytes(At(name), [9]);
            string[] Golds() => Directory.GetFiles(folder, "skin_gold_*").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray();
            string[] others = ["skin_gold_5a1020_1.mtrl", "skin_gold_x.mtrl"];
            var first = files.NextMaterial(folder, "gold", [1]);
            check("a look's material: its own from before gone, nobody else's", first == At("skin_gold_1.mtrl") && Golds().SequenceEqual(["skin_gold_1.mtrl", .. others]));
            files.NextMaterial(folder, "gold", [2]);
            check("...written again: by another name, the one before still there", Golds().SequenceEqual(["skin_gold_1.mtrl", "skin_gold_2.mtrl", .. others]));
            var third = files.NextMaterial(folder, "gold", [3]);
            check("...once more: the first gone", Golds().SequenceEqual(["skin_gold_2.mtrl", "skin_gold_3.mtrl", .. others]) && File.ReadAllBytes(third).SequenceEqual(new byte[] { 3 }));
            files.NoMaterials(folder, "gold");
            check("...let go of: none of it left, the others there", Golds().SequenceEqual(others) && files.Materials().Count == 0);
        }
        {
            File.WriteAllBytes(At("skin_used_1.mtrl"), [5]);
            File.SetLastWriteTimeUtc(At("skin_used_1.mtrl"), DateTime.UtcNow.AddHours(-23));
            new WrittenFiles().NextMaterial(folder, "used", [5]);
            check("one from yesterday that is right: used, and as new as today", DateTime.UtcNow - File.GetLastWriteTimeUtc(At("skin_used_1.mtrl")) < TimeSpan.FromHours(1));
        }
        {
            Parallel.For(0, 24, i => WrittenFiles.Put(At("many"), right));
            check("two games at once: whole", File.ReadAllBytes(At("many")).SequenceEqual(right) && Clean());
        }
        {
            foreach(var name in new[] { "skin_a.mtrl", "skin_b.mtrl", "skin_now.mtrl", "other.mdl", "x.mdl.12345678.new", "y.mdl.12345678.new" }) File.WriteAllBytes(At(name), [1]);
            foreach(var name in new[] { "skin_a.mtrl", "skin_b.mtrl", "other.mdl", "x.mdl.12345678.new" }) File.SetLastWriteTimeUtc(At(name), DateTime.UtcNow.AddDays(-2));
            WrittenFiles.OldGone(folder, "skin_*.mtrl", new System.Collections.Generic.HashSet<string> { At("skin_b.mtrl") });
            check("days old: gone, but ours and what isn't called so", !File.Exists(At("skin_a.mtrl")) && !File.Exists(At("x.mdl.12345678.new")) &&
                new[] { "skin_b.mtrl", "skin_now.mtrl", "other.mdl", "y.mdl.12345678.new" }.All(n => File.Exists(At(n))));
        }
    }
}