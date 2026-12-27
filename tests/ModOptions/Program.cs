using System;
using System.IO;

namespace GrabbySlappy.Tests;

internal static class Program {
    private static int failed;

    private static void Check(string what, bool good) {
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}");
        if(!good) failed++;
    }

    private static int Main() {
        var folder = Directory.CreateTempSubdirectory("slappy-mod-").FullName;
        try {
            var group = Path.Combine(folder, "group_001.json");
            var defaults = Path.Combine(folder, "default_mod.json");
            var old = DateTime.UtcNow.AddDays(-3);
            File.WriteAllText(Path.Combine(folder, "meta.json"), "{}");
            File.WriteAllText(group, """{"Name":"Cape"}""");
            File.SetLastWriteTimeUtc(group, old);
            var first = ModMeta.ReadModMeta(folder);
            Check("unchanged files keep the parsed mod", first?.Groups is [{ Name: "Cape" }] && ReferenceEquals(first, ModMeta.ReadModMeta(folder)));

            File.WriteAllText(group, """{"Name":"Hood"}""");
            File.SetLastWriteTimeUtc(group, old.AddDays(1));
            Check("a group edited before the newest file", ModMeta.ReadModMeta(folder)?.Groups is [{ Name: "Hood" }]);
            File.Delete(group);
            Check("a group removed while meta.json is newer", ModMeta.ReadModMeta(folder)?.Groups is []);

            File.WriteAllText(defaults, "{");
            File.SetLastWriteTimeUtc(defaults, old);
            Check("a broken default file added", ModMeta.ReadModMeta(folder) == null);
            File.WriteAllText(defaults, "{}");
            File.SetLastWriteTimeUtc(defaults, old);
            Check("a repair that kept the date but changed the size", ModMeta.ReadModMeta(folder) != null);
        } finally { Directory.Delete(folder, true); }
        return failed == 0 ? 0 : 1;
    }
}
