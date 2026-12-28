using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace GrabbySlappy;

/// <summary>The props' pack, unpacked into a folder. No game in here (tests/FilesAhead).</summary>
internal static class PackFolder {
    private const string Mark = "unpacked";                        // (in a folder that has all of it)
    private const int IdLength = 12;

    /// <summary>The folder in <paramref name="root"/> with all of the pack in it, called after what's in the pack: unpacked now, if it isn't there yet.
    /// Two games at once share it: each unpacks into a folder of its own, and that's renamed once it's whole - the first one's is
    /// both's, and nobody ever sees half of one. <paramref name="patience"/>: for how long a rename that's refused is tried again (a virus scanner
    /// has a file open for a moment), and no longer than <paramref name="stopping"/>. It throws when there's no way: nothing of this try is left then.</summary>
    internal static string Ready(Stream pack, string root, TimeSpan patience, CancellationToken stopping = default) {
        var id = Convert.ToHexString(SHA256.HashData(pack))[..IdLength].ToLowerInvariant();
        var folder = Path.Combine(root, id);
        if(!Whole(folder)) {
            var own = Own(root, id);
            try {
                pack.Position = 0;
                if(SlappyProps.PackedProps.Is(pack)) SlappyProps.PackedProps.Unpack(pack, own); else using(var zip = new ZipArchive(pack, ZipArchiveMode.Read, true)) RpUnpack(zip, own);
                File.WriteAllText(Path.Combine(own, Mark), string.Empty);
                Rename(own, folder, root, id, patience, stopping);
            } finally { Away(own); }
        }
        Tidy(root, id);
        return folder;
    }

    private static bool Whole(string folder) => File.Exists(Path.Combine(folder, Mark));
    private static string Own(string root, string id) => Path.Combine(root, $"{id}.{Guid.NewGuid().ToString("N")[..8]}");
    private static void Away(string folder) { try { if(Directory.Exists(folder)) Directory.Delete(folder, true); } catch(Exception) { } }

    private static void Rename(string own, string folder, string root, string id, TimeSpan patience, CancellationToken stopping) {
        for(var till = Environment.TickCount64 + (long)patience.TotalMilliseconds;; stopping.WaitHandle.WaitOne(100)) {
            if(Whole(folder)) return;                              // (another game was quicker: its is as good)
            try {
                // (half of one, from a version that unpacked it in place: out of the way in one go, not file by file)
                if(Directory.Exists(folder)) {
                    var half = Own(root, id);
                    Directory.Move(folder, half);
                    if(Whole(half)) { Directory.Move(half, folder); return; }   // (another game's, put there just now: back with it)
                    Away(half);
                }
                Directory.Move(own, folder);
                return;
            } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException && Environment.TickCount64 < till && !stopping.IsCancellationRequested) { }
        }
    }

    /// <summary>The packs of versions before, and what a game that closed in the middle of unpacking left: only what this put there itself.</summary>
    private static void Tidy(string root, string id) {
        foreach(var old in Directory.GetDirectories(root)) {
            var name = Path.GetFileName(old);
            if(name == id || name.Length < IdLength || !name[..IdLength].All(Uri.IsHexDigit)) continue;
            if(name.Length == IdLength ? Whole(old) : name[IdLength] == '.' && Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) Away(old);
        }
    }

    private static void RpUnpack(ZipArchive zip, string folder) {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        foreach(var entry in zip.Entries) {
            var name = entry.FullName.Replace('\\', '/');
            if(name.EndsWith('/')) continue;
            var to = Path.GetFullPath(Path.Combine(folder, name));
            if(!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(name);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            entry.ExtractToFile(to, true);
        }
    }
}
