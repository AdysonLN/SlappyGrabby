using System;
using System.Collections.Generic;
using System.IO;

namespace GrabbySlappy;

// The DPS's own sounds as they were recorded: each one .ogg in the dll with all its takes one after another, and a list beside it saying where
// each starts and how long it is (Sounds/dps_*.txt).
internal sealed class RecordedSounds {
    private sealed class Takes {
        internal readonly List<float[]> All = new();
        internal int Last = -1;
    }
    private readonly ReadAgain<Takes> read = new((name, ex) => Log.Warning($"[sound] {name}: {ex?.Message ?? "not there"}"));

    /// <summary>One of its takes, at random, not the last one again. Null: its file isn't read yet (in the background, the first time it's
    /// wanted), or there's none.</summary>
    internal float[]? Take(string name) {
        if(Of(name) is not { } takes) return null;
        var take = random.Next(takes.All.Count);
        if(take == takes.Last) take = (take + 1) % takes.All.Count;
        takes.Last = take;
        return takes.All[take];
    }

    private Takes? Of(string name) => read.Of(name, clock.Elapsed.TotalSeconds, () => Read(name));

    private static Takes? Read(string name) {
        using var stream = typeof(RecordedSounds).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.ogg");
        using var list = typeof(RecordedSounds).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.txt");
        if(stream == null || list == null) return null;
        var all = OggSamples(stream);
        using var reader = new StreamReader(list);
        var takes = new Takes();
        while(reader.ReadLine() is { } line) {
            var parts = line.Split('\t');
            if(parts.Length < 2 || !int.TryParse(parts[0], out var start) || !int.TryParse(parts[1], out var length)) continue;   // (its first line: a heading)
            if(start < 0 || length <= 0 || start + length > all.Length) continue;
            takes.All.Add(all[start..(start + length)]);
        }
        return takes.All.Count > 0 ? takes : null;
    }
}
