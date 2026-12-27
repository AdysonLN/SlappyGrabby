using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

/// <summary>The small classes that keep work from being done for nothing, by themselves.</summary>
internal static class Pieces {
    internal static void Look() {
        Looks();
        Touches();
        Spares();
    }

    private static void Spares() {
        List<int> first, inside, again;
        using(Spare.List(out first)) {
            first.Add(7);
            using(Spare.List(out inside)) Program.Case("a lent list: another one's lent while it's out", !ReferenceEquals(first, inside) && inside.Count == 0);
        }
        using(Spare.List(out again)) using(Spare.List(out List<int> other))
            Program.Case("...given back, it's lent again, empty", again.Count == 0 && other.Count == 0 && (ReferenceEquals(first, again) || ReferenceEquals(first, other)));
        using(Spare.Map(out Dictionary<int, string> map)) { foreach(var k in new[] { 5, 2, 9 }) map[k] = ""; }
        using(Spare.Map(out Dictionary<int, string> map)) { foreach(var k in new[] { 9, 1, 5 }) map[k] = ""; Program.Case("a lent map goes in the order it's filled, as a new one", map.Keys.SequenceEqual(new[] { 9, 1, 5 })); }
        using(Spare.Array(3, out int[] three)) three[1] = 4;
        using(Spare.Array(3, out int[] three)) using(Spare.Array(5, out int[] five)) using(Spare.Array(0, out int[] none))
            Program.Case("a lent array: that long, nothing in it", three.Length == 3 && three.All(x => x == 0) && five.Length == 5 && none.Length == 0);
        try { using var lent = Spare.Set(out HashSet<int> some); some.Add(1); throw new System.InvalidOperationException(); } catch(System.InvalidOperationException) { }
        using(Spare.Set(out HashSet<int> set)) Program.Case("one whose work failed comes back empty", set.Count == 0);
        List<int> under;
        using(Spare.Lists(out Dictionary<string, List<int>> lists)) {
            (under = Spare.Under(lists, "a")).Add(1);
            Program.Case("a map of lists: a key's own, the same one each time", ReferenceEquals(under, Spare.Under(lists, "a")) && Spare.Under(lists, "b").Count == 0 && lists.Count == 2);
        }
        using(Spare.Lists(out Dictionary<string, List<int>> lists)) Program.Case("...given back with its lists, all empty", lists.Count == 0 && under.Count == 0);
        var kept = new nint[] { 1, 2 };
        Program.Case("the same in it: the same array - else a new one", ReferenceEquals(Spare.Same(kept, new() { 1, 2 }), kept) && Spare.Same(kept, new() { 2, 1 }).SequenceEqual(new nint[] { 2, 1 }) && Spare.Same(kept, new()).Length == 0);
        var (set1, map1) = (new HashSet<int> { 1, 2 }, new Dictionary<int, int> { [1] = 5 });
        Program.Case("...a set and a map too", ReferenceEquals(Spare.Same(set1, new HashSet<int> { 2, 1 }), set1) && Spare.Same(set1, new HashSet<int> { 1, 3 }).Contains(3) &&
            ReferenceEquals(Spare.Same(map1, new Dictionary<int, int> { [1] = 5 }), map1) && Spare.Same(map1, new Dictionary<int, int> { [1] = 6 })[1] == 6 && Spare.Same(map1, new Dictionary<int, int>()).Count == 0);
        long Left() {
            var before = System.GC.GetAllocatedBytesForCurrentThread();
            for(var i = 0; i < 100; i++) {
                using var a = Spare.List(kept, out var list);
                using var b = Spare.Map(out Dictionary<nint, int> map);
                using var c = Spare.Array(9, out float[] line);
                using var d = Spare.Lists(out Dictionary<nint, List<int>> lists);
                foreach(var who in kept) Spare.Under(lists, who).Add(3);
                foreach(var who in list) map[who] = line.Length;
                kept = Spare.Same(kept, list);
            }
            return System.GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Left();
        var left = Left();
        Program.Case("a hundred turns of it leave nothing", left == 0, $"{left} bytes");
    }

    private static void Looks() {
        var looks = new OrderLooks();
        int In(long from, long to) { var n = 0; for(var t = from; t < to; t += 16) if(looks.Due(t)) n++; return n; }
        Program.Case("who runs before us: looked at once at the start", looks.Due(5000));
        var close = In(5016, 65000);
        Program.Case("...ten times a second apart, then a minute's rest", close == OrderLooks.Close - 1, $"{close} more in the first minute");
        var hour = In(65000, 65000 + 3600_000);
        Program.Case("...then once a minute", hour is 59 or 60, $"{hour} in an hour");
        looks.Again();
        var again = In(4000_000, 4030_000);
        Program.Case("another plugin came: ten times again", again == OrderLooks.Close, $"{again}");
    }

    private static void Touches() {
        var told = new List<nint>();
        void Tell(nint who) { told.Add(who); FirstTouch.Of(who); if(who < 100) FirstTouch.Of(who + 100); }   // (as the weapons' note does: it asks for the pose itself)
        FirstTouch.Of(1);
        Program.Case("a body asked for outside the bone update: nobody's told", told.Count == 0);
        FirstTouch.Begin(Tell);
        foreach(var who in new nint[] { 1, 1, 2, 1, 2 }) FirstTouch.Of(who);
        Program.Case("each told once, at its first asking", told.SequenceEqual(new nint[] { 1, 101, 2, 102 }));
        var before = told.Count;
        var other = new System.Threading.Thread(() => FirstTouch.Of(9));
        other.Start();
        other.Join();
        Program.Case("another thread's asking isn't this frame's", told.Count == before);
        FirstTouch.End();
        FirstTouch.Of(3);
        Program.Case("over: not told", told.Count == before);
        told.Clear();
        FirstTouch.Begin(told.Add);
        FirstTouch.Of(2);
        FirstTouch.End();
        Program.Case("the next frame: told again", told.SequenceEqual(new nint[] { 2 }));
    }
}
