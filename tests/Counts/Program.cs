using System;
using System.Collections.Generic;
using System.IO;

namespace GrabbySlappy.Tests;

// The stats' numbers kept in a file of their own beside the settings (source/CountsFile.cs): none lost, whichever was written last. No game needed.
internal static class Program {
    private static int failed;

    private static void Check(string what, int saw, int expected) {
        Console.WriteLine($"{(saw == expected ? "ok  " : "FAIL")} {what}: {saw}{(saw == expected ? "" : $", not {expected}")}");
        if(saw != expected) failed++;
    }

    private static CountsFile.Kept Of(int slaps, int resets = 0) => new(resets, new Dictionary<string, int> { ["StatSlapsGiven"] = slaps });
    private static int Slaps(CountsFile.Kept? kept) => kept?.Counts["StatSlapsGiven"] ?? -1;
    private static int After(CountsFile.Kept settings, string path) => Slaps(CountsFile.Together(settings, CountsFile.Read(path)));

    private static int Main() {
        var folder = Directory.CreateTempSubdirectory("slappy-counts-").FullName;
        try {
            var path = Path.Combine(folder, "in", "stats.json");
            Check("the first time, no file: the settings'", After(Of(120), path), 120);
            CountsFile.Write(path, Of(125));
            Check("counted since the settings were saved: the file's", After(Of(120), path), 125);
            Check("an older version ran in between: the settings'", After(Of(140), path), 140);
            CountsFile.Write(path, Of(150));
            Check("written over: the last one", After(Of(140), path), 150);

            // (closed in the middle of writing: what was there is still whole)
            File.WriteAllText(path + ".tmp", "{\"Resets\":0,\"Cou");
            Check("half of one written beside it", After(Of(0), path), 150);
            File.WriteAllText(path, "{\"Resets\":0,\"Cou");
            Check("the file damaged: the one before it", After(Of(0), path), 125);
            CountsFile.Write(path, Of(160));
            Check("...and written again", After(Of(0), path), 160);
            Check("...the good one before it kept", Slaps(CountsFile.Read(path + ".bak")), 125);
            File.WriteAllText(path, "null");
            File.WriteAllText(path + ".bak", "{}");
            Check("both damaged: the settings'", After(Of(140), path), 140);

            // (put back to 0: not brought back by the one that wasn't written)
            CountsFile.Write(path, Of(160));
            Check("reset, the file not written yet", After(Of(0, 1), path), 0);
            CountsFile.Write(path, Of(3, 1));
            Check("reset, the settings not saved", After(Of(160), path), 3);
            Check("...and counted on", After(Of(2, 1), path), 3);

            // (one counted from the next version on; one that isn't any more)
            var newer = new CountsFile.Kept(1, new() { ["StatSlapsGiven"] = 1, ["StatNew"] = 7 });
            var both = CountsFile.Together(newer, CountsFile.Read(path));
            Check("a new one the file doesn't have", both.Counts["StatNew"], 7);
            Check("...and no more than the settings have", CountsFile.Together(Of(1, 1), newer).Counts.Count, 1);
        } finally { Directory.Delete(folder, true); }
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} wrong");
        return failed == 0 ? 0 : 1;
    }
}
