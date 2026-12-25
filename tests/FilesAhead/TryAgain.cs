using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

// What failed is tried again (source/Retry.cs), and the props' pack unpacked with somebody else at it (source/PackFolder.cs).
internal static class TryAgain {
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(300), Long = TimeSpan.FromSeconds(20);

    internal static void Run(Action<string, bool, object?> check) {
        Waits(check);
        Clips(check);
        var root = Path.Combine(Path.GetTempPath(), $"slappy-pack-{Guid.NewGuid():N}");
        try { Pack(check, root); } finally { Directory.Delete(root, true); }
    }

    private static void Waits(Action<string, bool, object?> check) {
        var toy = new Retry();
        check("nothing failed: not left out", !toy.Rests(0) && !toy.Rests(1e6), null);
        var waits = new List<double>();
        var now = 100.0;
        for(var i = 0; i < 6; i++) { waits.Add(toy.Failed(now)); now += waits[^1]; }
        check("left out for 5 s, twice as long each time, a minute at most", waits.SequenceEqual([5, 10, 20, 40, 60, 60]), string.Join(" ", waits));
        check("...tried again right after, however often it failed", !toy.Rests(now) && toy.Rests(now - .01), null);
        check("a minute without failing: 5 s again", toy.Failed(now + Retry.GoodAgainAfter) == 5, null);
        check("failed twice at once: one wait", new Retry() is var once && once.Failed(0) == 5 && once.Failed(1) == 5 && !once.Rests(5), null);

        var toys = new Retries<(nint, int)>();
        toys.Failed((1, 2), 0);
        check("one toy of one: their others and the others' go on", toys.Rests((1, 2), 4) && !toys.Rests((1, 1), 4) && !toys.Rests((2, 2), 4), null);
        for(var i = 0; i < 500; i++) toys.Failed((i, 0), 1000 + i);
        check("those that failed long ago aren't kept", toys.Count < 80, toys.Count);
    }

    private static void Clips(Action<string, bool, object?> check) {
        var kept = new Dictionary<string, float[]>();
        int bad = 0, reads = 0;
        float[]? Of(string name) => ReadOnce.Of(kept, name, n => { reads++; return n switch { "bad" => throw new InvalidDataException("not a sound"), "none" => null, _ => [1f] }; }, _ => bad++);
        check("a bad clip: nothing, no error for who plays it", Of("bad") == null, null);
        check("...said once, not read again", Of("bad") == null && bad == 1 && reads == 1, null);
        check("...the others are there, read once", Of("good") is [1f] && ReferenceEquals(Of("good"), Of("good")) && reads == 2, null);
        check("one there's none of: nothing, and that's no error", Of("none") == null && bad == 1, null);
    }

    private static void Pack(Action<string, bool, object?> check, string root) {
        var pack = Zip(("catalog.json", "all"), ("smoke/atlas.r8", "smoke"), ("a/b.mdl", new string('x', 200_000)));
        string Ready(TimeSpan patience) => PackFolder.Ready(new MemoryStream(pack), root, patience);
        static bool Whole(string folder) => File.Exists(Path.Combine(folder, "unpacked")) && File.ReadAllText(Path.Combine(folder, "catalog.json")) == "all" && new FileInfo(Path.Combine(folder, "a", "b.mdl")).Length == 200_000;
        string[] Left() => Directory.GetDirectories(root).Select(d => Path.GetFileName(d)!).ToArray();
        static bool Throws(Action run) { try { run(); return false; } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException) { return true; } }

        var folder = Ready(Short);
        check("unpacked: all of it, nothing else left", Whole(folder) && Left().Length == 1, string.Join(" ", Left()));
        var seen = File.GetLastWriteTimeUtc(Path.Combine(folder, "catalog.json"));
        check("there already: as it is", Ready(Short) == folder && File.GetLastWriteTimeUtc(Path.Combine(folder, "catalog.json")) == seen, null);

        File.Delete(Path.Combine(folder, "unpacked"));
        File.WriteAllText(Path.Combine(folder, "catalog.json"), "al");
        File.WriteAllText(Path.Combine(folder, "stray"), "");
        check("half of one there: a whole one in its place", Ready(Short) == folder && Whole(folder) && !File.Exists(Path.Combine(folder, "stray")) && Left().Length == 1, string.Join(" ", Left()));

        File.Delete(Path.Combine(folder, "unpacked"));
        using(new FileStream(Path.Combine(folder, "a", "b.mdl"), FileMode.Open, FileAccess.Read, FileShare.None)) {
            check("a locked file in it: not now", Throws(() => Ready(Short)), null);
            check("...and nothing of the try left, nothing of theirs gone", Left().Length == 1 && File.Exists(Path.Combine(folder, "catalog.json")), string.Join(" ", Left()));
        }
        check("...the next time it is", Ready(Short) == folder && Whole(folder), null);

        File.Delete(Path.Combine(folder, "unpacked"));
        var held = new FileStream(Path.Combine(folder, "a", "b.mdl"), FileMode.Open, FileAccess.Read, FileShare.None);
        var waits = Task.Run(() => Ready(Long));
        Thread.Sleep(400);
        var waited = !waits.IsCompleted;
        held.Dispose();
        check("locked for a moment: waited for", waited && waits.Result == folder && Whole(folder) && Left().Length == 1, null);

        for(var round = 0; round < 5; round++) {
            Directory.Delete(folder, true);
            // (the second round on: half of one there as well)
            if(round > 0) { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "catalog.json"), "al"); }
            using var go = new Barrier(4);
            var games = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() => { go.SignalAndWait(); return Ready(Long); }, TaskCreationOptions.LongRunning)).ToArray();
            string? said = null;
            try { Task.WaitAll(games); } catch(AggregateException ex) { said = ex.InnerException!.Message; }
            check($"four games at once{(round > 0 ? ", half of one there" : "")}: one whole folder, everyone's", said == null && games.All(g => g.Result == folder) && Whole(folder) && Left().Length == 1, said ?? string.Join(" ", Left()));
        }

        // (a version before's, one half unpacked by it, what a game that closed left, somebody else's)
        void Make(string name, bool whole, int days = 0) { var at = Directory.CreateDirectory(Path.Combine(root, name)).FullName; if(whole) File.WriteAllText(Path.Combine(at, "unpacked"), ""); Directory.SetLastWriteTimeUtc(at, DateTime.UtcNow.AddDays(-days)); }
        Make("0123456789ab", true); Make("0123456789ac", false); Make("0123456789ab.11111111", false, 2); Make("0123456789ab.22222222", false); Make("looks", false, 9); Make("0123456789ab-mine", false, 9);
        Ready(Short);
        check("tidied: a version before's and a try's of days ago, nothing else", Left().Order(StringComparer.Ordinal).SequenceEqual(new[] { Path.GetFileName(folder), "0123456789ac", "0123456789ab.22222222", "looks", "0123456789ab-mine" }.Order(StringComparer.Ordinal)), string.Join(" ", Left()));

        var before = Left().Length;
        check("a pack that's broken: not taken, nothing left", Throws(() => PackFolder.Ready(new MemoryStream(Encoding.ASCII.GetBytes("not a zip")), root, Short)) && Left().Length == before, null);
        check("a name that leads out of the folder: not taken, nothing left", Throws(() => PackFolder.Ready(new MemoryStream(Zip(("../out", "x"))), root, Short)) && !File.Exists(Path.Combine(root, "out")) && Left().Length == before, null);
    }

    private static byte[] Zip(params (string Name, string Text)[] files) {
        var made = new MemoryStream();
        using(var zip = new ZipArchive(made, ZipArchiveMode.Create, true))
            foreach(var (name, text) in files) { using var to = new StreamWriter(zip.CreateEntry(name).Open()); to.Write(text); }
        return made.ToArray();
    }
}
