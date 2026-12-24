using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace GrabbySlappy;

/// <summary>The stats' numbers in a small file of their own (Settings' Stat...: Interaction.cs) - so counting one doesn't write all the settings out again.
/// They're in the settings too, as they were when those were last saved: whichever has more is right, so nothing's lost by an older version run in
/// between, or by one of the two not written. Resets: how often they've been put back to 0 - that's how fewer can be right. No game in here (tests/Counts).</summary>
internal static class CountsFile {
    internal sealed record Kept(int Resets, Dictionary<string, int> Counts);

    /// <summary>What's right, of what the settings and the file have (null: none that can be read).</summary>
    internal static Kept Together(Kept settings, Kept? file) {
        if(file == null || file.Resets < settings.Resets) return settings;
        var counts = new Dictionary<string, int>(settings.Counts);
        foreach(var name in settings.Counts.Keys) {
            var its = file.Counts.GetValueOrDefault(name);
            counts[name] = file.Resets > settings.Resets ? Math.Max(its, 0) : Math.Max(its, counts[name]);
        }
        return new Kept(file.Resets, counts);
    }

    /// <summary>The file, or the one before it if that can't be read.</summary>
    internal static Kept? Read(string path) => One(path) ?? One(path + ".bak");

    private static Kept? One(string path) {
        try { return File.Exists(path) && JsonSerializer.Deserialize<Kept>(File.ReadAllText(path)) is { Counts: not null } kept ? kept : null; }
        catch(Exception) { return null; }
    }

    /// <summary>(Whole on the disk before it takes the last one's place, which is kept beside it: KnownCodes.cs.)</summary>
    internal static void Write(string path, Kept kept) {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using(var file = new FileStream(temp, FileMode.Create, FileAccess.Write)) {
            JsonSerializer.Serialize(file, kept);
            file.Flush(true);
        }
        if(One(path) != null) File.Replace(temp, path, path + ".bak", true);
        else File.Move(temp, path, true);   // (none yet - or a damaged one, which mustn't take the good one's place beside it)
    }
}
