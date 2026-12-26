using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

// The models read for the skins (source/ModelShelf.cs): each once, however many want it.
internal static class Models {
    internal static void Run(Action<string, bool, object?> check) {
        var reads = new List<WornModel>();
        var now = 0L;
        Func<WornModel, MdlReader?> reading = _ => new MdlReader();
        var shelf = new ModelShelf(worn => { lock(reads) reads.Add(worn); return reading(worn); }, () => now);
        WornModel top = new("top.mdl", (1, 2)), flat = new("top.mdl", (1, 3));

        var first = shelf.Take(top);
        check("a model wanted for the points, then for the surface: read once, the same one", first != null && ReferenceEquals(shelf.Take(top), first) && reads.Count == 1, reads.Count);
        check("drawn with another shape: another one", !ReferenceEquals(shelf.Take(flat), first) && reads.Count == 2, reads.Count);
        check("with its rigid parts: another one", !ReferenceEquals(shelf.Take(top with { RigidToo = true }), first) && reads.Count == 3, reads.Count);
        now += ModelShelf.KeptMs - 1;
        shelf.Tidy();
        check("just under 10 s old: still there", shelf.Count == 3, shelf.Count);
        now++;
        shelf.Tidy();
        check("10 s old: let go of, read when wanted again", shelf.Count == 0 && !ReferenceEquals(shelf.Take(top), first) && reads.Count == 4, reads.Count);
        shelf.Drop(top);
        check("done with: let go of at once", shelf.Count == 0, shelf.Count);

        reads.Clear();
        using var begun = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        reading = _ => { begun.Set(); end.Wait(); return new MdlReader(); };
        var one = Task.Run(() => shelf.Take(top));
        begun.Wait();
        var other = Task.Run(() => shelf.Take(top));
        end.Set();
        check("wanted by two at the same time: read once, both have it", ReferenceEquals(one.Result, other.Result) && reads.Count == 1, reads.Count);

        shelf.Clear();
        reads.Clear();
        reading = _ => throw new System.IO.IOException("half written");
        string Asked() { try { return shelf.Take(top) == null ? "none" : "there"; } catch(System.IO.IOException) { return "thrown"; } }
        var thrown = Asked();
        reading = _ => new MdlReader();
        check("one that couldn't be read: said, and tried again the next time", thrown == "thrown" && Asked() == "there" && reads.Count == 2, thrown);
        shelf.Clear();
        reading = _ => null;
        check("no such file: said as that", Asked() == "none", null);

        shelf.Clear();
        reads.Clear();
        reading = _ => new MdlReader();
        for(var i = 0; i < ModelShelf.Most + 5; i++) { now++; shelf.Take(new($"{i}.mdl", null)); }
        shelf.Take(new("5.mdl", null));
        check("no more than there's room for: the oldest goes", shelf.Count == ModelShelf.Most && reads.Count == ModelShelf.Most + 5, $"{shelf.Count}, {reads.Count}");
    }
}
