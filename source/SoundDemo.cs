using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// The DPS sounds' plumbing: what's happening in a DPS, noticed as it happens - a stroke in or out of a hole or between
// the breasts, a hand's stroke, fingers in, each throb as it comes, the heartbeat through a climax - and the plugin's own
// sound sets read and played for it (DpsSounds.cs). (The window for trying other sets from your own files: put by.)
public sealed partial class Plugin {
    internal enum DemoWhen { PushIn, PullBack, EveryStroke, GoesIn, PullsOut, ClimaxThrob, Heartbeat }
    private const double BeatCalm = 0.75, BeatFast = 0.4, BeatSlow = 0.85;   // (s between beats: starting / coming / at the end)
    internal const int DemoHoles = 1, DemoTits = 2, DemoHands = 4, DemoMouth = 8, DemoFingers = 16;
    /// <summary>One set: its file's name, what it's called, where it's listed, when and where it plays by default, how far
    /// off it's heard, and how many of its first variations go by speed (slowest first; 0: none do).</summary>
    internal sealed record DemoSound(string Id, string Label, int Section, DemoWhen When, int Where, float Far, int BySpeed = 0);
    /// <summary>A set's files, read: each take, its variation (0..) and which way it goes (0 either, 1 in, 2 out).</summary>
    internal sealed class DemoTakes {
        public string[] Sets = { string.Empty };
        public readonly List<(float[] Clip, int Set, int Way)> Takes = new();
        public int Last = -1;
    }

    private readonly ReadAgain<DemoTakes> demoSets = new((id, ex) => Log.Warning($"[sound demo] {id}: {ex?.Message ?? "not there"}"));
    private readonly Random demoRandom = new();
    private readonly object demoPick = new();

    /// <summary>A set's files: read (in the background, the first time it's wanted) - null till they are, or if they aren't there.</summary>
    private DemoTakes? DemoTakesOf(DemoSound sound) => demoSets.Of(sound.Id, clock.Elapsed.TotalSeconds, () => ReadDemo(sound.Id));

    private static DemoTakes? ReadDemo(string id) {
        // (the plugin's own: in the dll)
        if(!id.StartsWith("res:", StringComparison.Ordinal)) return null;
        var name = id[4..];
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.ogg");
        using var listStream = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.txt");
        if(stream == null || listStream == null) return null;
        var all = OggSamples(stream);
        using var reader = new StreamReader(listStream);
        var takes = new DemoTakes();
        foreach(var raw in reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)) {
            var line = raw.TrimEnd('\r');
            var parts = line.Split('\t');
            if(parts.Length >= 2 && parts[0] == "sets") { takes.Sets = parts[1..]; continue; }
            if(parts.Length < 4 || !int.TryParse(parts[0], out var start) || !int.TryParse(parts[1], out var length) ||
               !int.TryParse(parts[2], out var setIndex) || !int.TryParse(parts[3], out var way)) continue;
            if(start < 0 || length <= 0 || start + length > all.Length) continue;
            takes.Takes.Add((all[start..(start + length)], setIndex, way));
        }
        return takes.Takes.Count > 0 ? takes : null;
    }

    /// <summary>One of a set's takes, picked (null: not read yet).</summary>
    private float[]? DemoTake(DemoSound sound, SoundDemoSet set, float speed, int way) {
        if(DemoTakesOf(sound) is not { } takes) return null;
        var count = takes.Sets.Length;
        int pick;
        if(set.Variant >= 0 && set.Variant < count) pick = set.Variant;
        else if(sound.BySpeed > 1) pick = Math.Clamp((int)MathF.Round(Math.Clamp(speed, 0f, 1f) * (Math.Min(sound.BySpeed, count) - 1)), 0, count - 1);
        else pick = 0;
        float[] clip;
        lock(demoPick) {
            var choices = new List<int>();
            for(var i = 0; i < takes.Takes.Count; i++) if(takes.Takes[i].Set == pick && (way == 0 || takes.Takes[i].Way == 0 || takes.Takes[i].Way == way)) choices.Add(i);
            if(choices.Count == 0) for(var i = 0; i < takes.Takes.Count; i++) if(takes.Takes[i].Set == pick) choices.Add(i);
            if(choices.Count == 0) return null;
            var take = choices[demoRandom.Next(choices.Count)];
            if(choices.Count > 1 && take == takes.Last) take = choices[(choices.IndexOf(take) + 1) % choices.Count];
            takes.Last = take;
            clip = takes.Takes[take].Clip;
        }
        return clip;
    }
}

/// <summary>How one of a set's takes is picked (Variant: which of its kinds - none: the first, or by speed).</summary>
public sealed class SoundDemoSet {
    public bool On;
    public float Volume = 1f;
    public float Far = 4f;
    public int When = -1;
    public int Where = -1;
    public int Variant = -1;
}
