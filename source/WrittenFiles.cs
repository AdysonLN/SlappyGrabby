using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace GrabbySlappy;

/// <summary>Files of ours that the game loads: each is there as it should be, or it isn't there. (Written in place, a crash in the middle left half
/// of one, and that was used for good.) No game in here (tests/FilesAhead).</summary>
internal sealed class WrittenFiles {
    private const int Tries = 10, Between = 50;                    // (one that somebody has open: tried again for half a second)
    private const string Unfinished = ".new";
    private readonly Dictionary<string, long> good = new();        // (looked at since the plugin was loaded: how long it is)

    /// <summary>The file with that in it. Its bytes are only asked for the first time, or when it's gone or another length since.</summary>
    internal string Ready(string file, Func<byte[]> make) {
        lock(good) {
            if(good.TryGetValue(file, out var length) && new FileInfo(file) is { Exists: true } there && there.Length == length) return file;
            var bytes = make();
            Put(file, bytes);
            good[file] = bytes.Length;
            return file;
        }
    }

    /// <summary>That into the file, in one go. One that has it already is left alone (the game may have it open), only as new as today: another game
    /// that starts would take one from days ago away (OldGone).</summary>
    internal static void Put(string file, byte[] bytes) {
        if(Has(file, bytes)) { try { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); } catch(Exception) { } return; }
        var own = $"{file}.{Guid.NewGuid().ToString("N")[..8]}{Unfinished}";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(own, bytes);
            for(var tried = 1; ; tried++)
                try { File.Move(own, file, true); return; }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {
                    if(Has(file, bytes)) return;                   // (another game's, put there just now)
                    if(tried >= Tries) throw;
                    Thread.Sleep(Between);
                }
        } finally { try { File.Delete(own); } catch(Exception) { } }
    }

    private static bool Has(string file, byte[] bytes) {
        try { return new FileInfo(file) is { Exists: true } there && there.Length == bytes.Length && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // ---- the looks' materials: "skin_(look)_(n).mtrl", another n each time it's written - the game keeps what it has loaded by name

    private readonly Dictionary<string, int> versions = new();
    private readonly HashSet<string> materials = new();            // (written since the plugin was loaded)

    private static string Material(string folder, string look, int version) => Path.Combine(folder, $"skin_{look}_{version}.mtrl");

    /// <summary>A look's material written out, by its next name. The one before stays till the one after: it's what Penumbra gives till it's told of this one.</summary>
    internal string NextMaterial(string folder, string look, byte[] bytes) {
        lock(good) {
            var version = versions[look] = versions.GetValueOrDefault(look) + 1;
            var file = Material(folder, look, version);
            Put(file, bytes);
            materials.Add(file);
            NoMaterials(folder, look, file, Material(folder, look, version - 1));
            return file;
        }
    }

    /// <summary>A look's materials deleted, but for these.</summary>
    internal void NoMaterials(string folder, string look, params string[] but) {
        lock(good) {
            if(!Directory.Exists(folder)) return;
            foreach(var old in Directory.GetFiles(folder, $"skin_{look}_*.mtrl")) {
                // (only this one's: "skin_gold_*" would take "skin_gold_5a1020_1" too - a coloured handle's, maybe on a leash now)
                if(but.Contains(old) || !int.TryParse(Path.GetFileNameWithoutExtension(old)[$"skin_{look}_".Length..], NumberStyles.None, null, out _)) continue;
                try { File.Delete(old); materials.Remove(old); } catch(Exception) { }
            }
        }
    }

    internal HashSet<string> Materials() { lock(good) return new(materials); }

    /// <summary>What nobody uses any more in a folder: those called so, and what a crash left unfinished - a day old, as another game running may
    /// have made one.</summary>
    internal static void OldGone(string folder, string called, IReadOnlySet<string>? but = null) {
        foreach(var old in Directory.GetFiles(folder, called).Concat(Directory.GetFiles(folder, "*" + Unfinished)))
            try { if(File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1) && but?.Contains(old) != true) File.Delete(old); } catch(Exception) { }
    }
}