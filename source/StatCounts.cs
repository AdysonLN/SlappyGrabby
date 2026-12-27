using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

namespace GrabbySlappy;

/// <summary>The statistics: counted into your settings, and written to a file of their own (CountsFile) now and then.</summary>
/// <param name="tally">What's counted of a DPS: written with the rest.</param>
internal sealed class StatCounts(Settings yours, Tally tally, FilesAhead filesAhead, Action save) {
    private bool dirty;
    private DateTime savedAt = DateTime.UtcNow;

    /// <summary>One more - with the statistics on.</summary>
    internal void Count(ref int stat) { if(!yours.StatsOn) return; stat++; dirty = true; }

    private double climaxCountedAt = -100;

    /// <summary>A climax for the stats - shooting and the body's waves at the same time: one.</summary>
    internal void CountClimax() {
        var now = clock.Elapsed.TotalSeconds;
        if(now - climaxCountedAt < 8) return;
        climaxCountedAt = now;
        Count(ref yours.StatClimaxes);
    }

    /// <summary>Every one of them back to 0.</summary>
    internal void Reset() {
        foreach(var f in CountFields) f.SetValue(yours, 0);
        yours.CountsReset++;
        save();
        (dirty, savedAt) = (true, default);   // (in their file too, at once)
    }

    // ---- their own file: CountsFile.cs
    private static readonly FieldInfo[] CountFields = Array.FindAll(typeof(Settings).GetFields(), f => f.FieldType == typeof(int) && f.Name.StartsWith("Stat", StringComparison.Ordinal));
    private Task writing = Task.CompletedTask;
    private volatile bool failed;
    private bool ahead;   // (the settings have fewer than their file)
    private static string StatsFile => Path.Combine(Interface.GetPluginConfigDirectory(), "stats.json");
    private CountsFile.Kept Now() {
        var counts = new Dictionary<string, int>(CountFields.Length);
        foreach(var f in CountFields) counts[f.Name] = (int)f.GetValue(yours)!;
        return new(yours.CountsReset, counts);
    }

    /// <summary>(Loading) as many as the settings or the file have.</summary>
    internal void Load() {
        var kept = CountsFile.Together(Now(), CountsFile.Read(StatsFile));
        yours.CountsReset = kept.Resets;
        foreach(var f in CountFields) f.SetValue(yours, kept.Counts[f.Name]);
    }

    /// <summary>Written off this thread, as they are now. False: the last ones are still being written. (now: these after them.)</summary>
    internal bool Write(bool now = false) {
        if(!now && !writing.IsCompleted) return false;
        dirty = false;
        tally.Take(clock.Elapsed.TotalSeconds);
        ahead = true;
        savedAt = DateTime.UtcNow;
        var (path, counts) = (StatsFile, Now());
        writing = filesAhead.Surely(() => {
            try { CountsFile.Write(path, counts); }
            catch(Exception ex) { failed = true; Log.Warning($"[stats] couldn't be written, in the settings instead: {ex}"); }
        });
        return true;
    }

    /// <summary>Every frame: the counts saved now and then (not on every slap). now: unloading - what isn't written yet is, and waited for with all else.</summary>
    internal void Save(bool now = false) {
        if(now ? dirty || tally.Waiting : dirty && (DateTime.UtcNow - savedAt).TotalSeconds >= 60) Write(now);
        // (unloading: in the settings as well - an older version run next knows only those, and whether the file could be written nobody waits to hear)
        if(failed || now && ahead) { failed = ahead = false; save(); }
    }
}
