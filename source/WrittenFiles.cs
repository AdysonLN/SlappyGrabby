using System;
using System.Collections.Generic;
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

    /// <summary>That into the file, in one go. One that has it already is left alone (the game may have it open).</summary>
    internal static void Put(string file, byte[] bytes) {
        if(Has(file, bytes)) return;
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

    /// <summary>What nobody uses any more in a folder: those called so, and what a crash left unfinished - a day old, as another game running may
    /// have made one.</summary>
    internal static void OldGone(string folder, string called, IReadOnlySet<string>? but = null) {
        foreach(var old in Directory.GetFiles(folder, called).Concat(Directory.GetFiles(folder, "*" + Unfinished)))
            try { if(File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1) && but?.Contains(old) != true) File.Delete(old); } catch(Exception) { }
    }
}