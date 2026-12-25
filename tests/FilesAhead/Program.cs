using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace GrabbySlappy.Tests;

// Files written off the game's thread (source/FilesAhead.cs): asked for each frame till they're there, nobody kept waiting. No game needed.
internal static class Program {
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    /// <summary>Asked for every frame till it's there.</summary>
    private static string? Till(AskedAhead<string> asked, string name, Func<Func<string>> begin) {
        for(var from = Stopwatch.StartNew(); from.ElapsedMilliseconds < 5000; Thread.Sleep(2)) if(asked.Take(name, 0, begin) is { } there) return there;
        return null;
    }

    private static int Main() {
        var files = new FilesAhead();
        var asked = new AskedAhead<string>(files);
        {
            int begun = 0, frame = Environment.CurrentManagedThreadId, on = 0, off = 0;
            Func<Func<string>> slow = () => { begun++; on = Environment.CurrentManagedThreadId; return () => { off = Environment.CurrentManagedThreadId; Thread.Sleep(120); return "slow"; }; };
            var took = Stopwatch.StartNew();
            var first = asked.Take("a", 0, slow);
            Check("the frame that asks first isn't held up", first == null && took.ElapsedMilliseconds < 60, $"{took.ElapsedMilliseconds} ms of 120");
            Check("...there in a while, begun once", Till(asked, "a", slow) == "slow" && begun == 1, begun);
            Check("...its settings taken on the game's thread, the rest done off it", on == frame && off != frame);
            Check("...nothing kept", asked.Count == 0);
        }
        {
            int now = 0, most = 0;
            var order = new List<string>();
            var names = Enumerable.Range(0, 12).Select(i => $"{i}").ToArray();
            Func<Func<string>> Of(string name) => () => () => { most = Math.Max(most, Interlocked.Increment(ref now)); order.Add(name); Thread.Sleep(2); Interlocked.Decrement(ref now); return name; };
            foreach(var name in names) asked.Take(name, 0, Of(name));
            Check("a dozen at once: each its own", names.All(name => Till(asked, name, Of(name)) == name));
            Check("...one after another, in turn", most == 1 && order.SequenceEqual(names), string.Join(" ", order));
        }
        {
            var colour = "red";
            using var held = new ManualResetEventSlim();
            Func<Func<string>> dye = () => { var its = colour; return () => { held.Wait(1000); return its; }; };
            asked.Take("dress", 0, dye);
            colour = "blue";
            asked.Drop(name => name == "dress");
            held.Set();
            Check("another colour while it's written: that one", Till(asked, "dress", dye) == "blue");
        }
        {
            using var held = new ManualResetEventSlim();   // (written at once, the first Take would have it: nothing kept)
            asked.Take("left", 10, () => () => { held.Wait(1000); return "left"; });
            asked.Tidy(11, 2);
            var still = asked.Count;
            asked.Tidy(13, 2);
            held.Set();
            Check("whoever wanted it has gone: let go of", still == 1 && asked.Count == 0);
        }
        {
            var tries = 0;
            Func<Func<string>> once = () => () => ++tries == 1 ? throw new InvalidOperationException("no room") : "there";
            string? said = null;
            try { Till(asked, "bad", once); } catch(InvalidOperationException ex) { said = ex.Message; }
            Check("what went wrong is told to who asked", said == "no room", said);
            Check("...and done again when asked again, the others going on", Till(asked, "bad", once) == "there");
        }
        {
            using var begun = new ManualResetEventSlim();
            bool ended = false, next = false;
            files.Later(() => { begun.Set(); Thread.Sleep(80); return ended = true; });
            files.Later(() => next = true);
            begun.Wait();
            Check("unloading: what's begun ends, the next isn't", files.Stop(TimeSpan.FromSeconds(5)) && ended && !next);
        }
        {
            var late = new FilesAhead();
            using var begun = new ManualResetEventSlim();
            var wrote = new List<int>();
            bool next = false;
            var here = Environment.CurrentManagedThreadId;
            late.Surely(() => { begun.Set(); Thread.Sleep(80); wrote.Add(1); });
            late.Later(() => next = true);
            late.Surely(() => { wrote.Add(2); if(Environment.CurrentManagedThreadId == here) wrote.Add(-1); });
            begun.Wait();
            Check("a recording saved as it unloads: written, in its turn, off this thread", late.Stop(TimeSpan.FromSeconds(5)) && !next && wrote.SequenceEqual(new[] { 1, 2 }), string.Join(",", wrote));
            late.Surely(() => wrote.Add(3));
            Check("...and one after that at once", wrote.Count == 3);
        }
        TryAgain.Run(Check);
        Paths.Run(Check);
        Written.Run(Check);
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} wrong");
        return failed == 0 ? 0 : 1;
    }
}
