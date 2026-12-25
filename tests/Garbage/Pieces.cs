using System.Collections.Generic;
using System.Linq;

namespace GrabbySlappy.Tests;

/// <summary>The small classes that keep work from being done for nothing, by themselves.</summary>
internal static class Pieces {
    internal static void Look() {
        Looks();
        Touches();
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
