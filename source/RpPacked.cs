using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SlappyProps;

// The props' files in one piece: those of a sort one after another, so what's alike in them is only in there once. A zip packs each by itself, and was
// a fifth bigger. Made from that zip (Write: slow, only when a prop's new), unpacked the first time a version's started.
internal static class PackedProps {
    private const int Magic = 0x31505253;                        // ("SRP1")
    public static bool Is(Stream s) { Span<byte> b = stackalloc byte[4]; var at = s.Position; var n = s.ReadAtLeast(b, 4, false); s.Position = at; return n == 4 && BitConverter.ToInt32(b) == Magic; }

    private static int Sort(string name) { var f = Path.GetFileName(name); return f.EndsWith(".mdl") ? 1 : f.EndsWith(".mtrl") ? 0 : f.EndsWith("_id.tex") ? f.Contains("_b_") ? 3 : 2 : f.EndsWith("_n.tex") ? 4 : f.EndsWith("_m.tex") ? 5 : 6; }
    public static void Write(ZipArchive zip, Stream to, int quality, int threads) {
        var groups = zip.Entries.Where(e => !e.FullName.EndsWith('/')).OrderBy(e => Sort(e.FullName)).ThenBy(e => e.FullName, StringComparer.Ordinal).GroupBy(e => Sort(e.FullName)).Select(g => { var all = new MemoryStream(); var files = new List<(string, int)>(); foreach(var e in g) { using var s = e.Open(); s.CopyTo(all); files.Add((e.FullName, (int)e.Length)); } return (Files: files, Data: all.ToArray()); }).ToArray();
        var packed = new byte[groups.Length][]; System.Threading.Tasks.Parallel.For(0, groups.Length, new() { MaxDegreeOfParallelism = threads }, i => { var most = new byte[BrotliEncoder.GetMaxCompressedLength(groups[i].Data.Length)]; if(!BrotliEncoder.TryCompress(groups[i].Data, most, out var n, quality, 24)) throw new InvalidDataException("not packed"); packed[i] = most[..n]; });
        using var w = new BinaryWriter(to, Encoding.UTF8, true); w.Write(Magic); w.Write(groups.Length);
        for(var i = 0; i < groups.Length; i++) { w.Write(groups[i].Files.Count); foreach(var (name, length) in groups[i].Files) { w.Write(name); w.Write(length); } w.Write(packed[i].Length); w.Write(packed[i]); }
    }

    /// <summary>All of them into that folder - nowhere else, whatever they're called.</summary>
    public static void Unpack(Stream from, string folder) {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar; using var r = new BinaryReader(from, Encoding.UTF8, true); if(r.ReadInt32() != Magic) throw new InvalidDataException("not a pack of props"); var some = new byte[1 << 16];
        for(var g = r.ReadInt32(); g > 0; g--) {
            var files = new (string Name, int Length)[r.ReadInt32()]; for(var i = 0; i < files.Length; i++) files[i] = (r.ReadString(), r.ReadInt32()); var size = r.ReadInt32(); var next = from.Position + size;
            using(var all = new BrotliStream(from, CompressionMode.Decompress, true)) foreach(var (name, length) in files) {
                var to = Path.GetFullPath(Path.Combine(folder, name)); if(!to.StartsWith(root, StringComparison.OrdinalIgnoreCase) || length < 0) throw new InvalidDataException(name); Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                using var file = File.Create(to); for(var left = length; left > 0;) { var n = all.Read(some, 0, Math.Min(left, some.Length)); if(n <= 0) throw new EndOfStreamException(name); file.Write(some, 0, n); left -= n; }
            }
            from.Position = next;   // (read on a little past its end)
        }
    }
}
