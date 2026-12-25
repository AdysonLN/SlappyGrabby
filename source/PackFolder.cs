using System;
using System.IO;
using System.IO.Compression;

namespace GrabbySlappy;

/// <summary>The props' pack, unpacked into a folder. No game in here (tests/FilesAhead).</summary>
internal static class PackFolder {
    internal static void RpUnpack(ZipArchive zip, string folder) {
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
