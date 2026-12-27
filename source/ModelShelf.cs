using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace GrabbySlappy;

/// <summary>A model as it's drawn on somebody: its file, and the attributes and shape keys switched on (null: all of it).</summary>
internal readonly record struct WornModel(string File, (uint Attributes, uint Shapes)? Shown, bool RigidToo = false) {
    internal (long Length, long Written) Revision { get; } = Path.IsPathRooted(File) ? WornLooks.Files.Stamp(new FileInfo(File)) : default;
}

/// <summary>The models just read, for whoever wants the same one: a skin's points, its surface and the penis's measuring go through the same files one
/// after the other. Each is read and gone through once, also when two ask for it at the same time, and let go of when it's done with or 10 s old:
/// they're big. Nobody changes anything in one. Any thread. No game in here (tests/SkinKeeper).</summary>
/// <param name="read">Reads one. Null: there's no such file. What it throws, whoever asked gets - and the next one tries again.</param>
internal sealed class ModelShelf(Func<WornModel, MdlReader?> read, Func<long> now) {
    internal const long KeptMs = 10_000;
    internal const int Most = 64;   // (some four people's)

    private readonly Dictionary<WornModel, (Lazy<MdlReader?> Model, long At)> kept = new();   // (also the lock)

    internal int Count { get { lock(kept) return kept.Count; } }

    internal MdlReader? Take(WornModel worn) {
        Lazy<MdlReader?> model;
        lock(kept) {
            if(kept.TryGetValue(worn, out var there)) model = there.Model;
            else {
                if(kept.Count >= Most) LetGoOldest();
                kept[worn] = (model = new(() => read(worn), LazyThreadSafetyMode.ExecutionAndPublication), now());
            }
        }
        try { return model.Value; } catch(Exception) { Drop(worn, model); throw; }
    }

    /// <summary>Done with: nobody's expected to want it soon.</summary>
    internal void Drop(WornModel worn) { lock(kept) kept.Remove(worn); }
    private void Drop(WornModel worn, Lazy<MdlReader?> model) { lock(kept) if(kept.TryGetValue(worn, out var there) && there.Model == model) kept.Remove(worn); }

    internal void Clear() { lock(kept) kept.Clear(); }

    /// <summary>Each frame: the old ones let go of.</summary>
    internal void Tidy() {
        lock(kept) {
            if(kept.Count == 0) return;
            var time = now();
            foreach(var (worn, there) in kept) if(time - there.At >= KeptMs) kept.Remove(worn);
        }
    }

    private void LetGoOldest() {
        var oldest = default(WornModel);
        var at = long.MaxValue;
        foreach(var (worn, there) in kept) if(there.At < at) (oldest, at) = (worn, there.At);
        kept.Remove(oldest);
    }
}
