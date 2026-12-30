using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GrabbySlappy.Tests;

// The work done off the game's thread (source/Background.cs): what runs, what it throws, and that unloading waits for all of it, once. There is one
// Background to a process, and it's closed once: all that comes before that first. No game needed.
internal static class Program {
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(10);
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok || saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    private static bool Ended(Task task) { try { return task.Wait(Long); } catch(AggregateException) { return true; } }

    private static int Main() {
        foreach(var (logical, third, burst) in new[] { (1, 1, 1), (2, 1, 1), (4, 2, 2), (6, 2, 4), (8, 3, 5), (12, 4, 8), (16, 6, 10), (20, 7, 13), (24, 8, 16), (32, 8, 16), (64, 8, 16) }) {
#if SLAPPY_CTRL_BURST
            var expected = burst;
#else
            var expected = third;
#endif
            var actual = Background.BatchWorkers(logical);
            Check($"{logical} logical processors allow {expected} workers per batch", actual == expected, actual);
            var layout = Background.BatchWorkers(logical, layout: true);
            Check($"{logical} logical processors cap body layouts at {Math.Min(expected, 8)}", layout == Math.Min(expected, 8), layout);
        }
        var said = new ConcurrentQueue<string>();
        Background.Failed = (name, ex) => said.Enqueue($"{name}: {ex.Message}");
        Before(said);
        Unloading(said);
        Console.WriteLine(failed == 0 ? "all right" : $"{failed} wrong");
        return failed == 0 ? 0 : 1;
    }

    private static void Before(ConcurrentQueue<string> said) {
        var here = Environment.CurrentManagedThreadId;
        var off = Background.Run("thread", _ => Environment.CurrentManagedThreadId);
        Check("off the thread that asks, and what comes of it is there", Ended(off) && off.IsCompletedSuccessfully && off.Result != here);

        // (the pool full of what others wait for: one on a thread of its own doesn't stand in that line)
        using(var others = new ManualResetEventSlim()) {
            var full = Enumerable.Range(0, 400).Select(_ => Task.Run(others.Wait)).ToArray();
            Thread.Sleep(200);
            var inLine = Background.Run("in line", _ => 1);
            var alone = Background.Alone("alone", () => 2);
            Check("the thread pool full: one on its own thread is there all the same", alone.Wait(TimeSpan.FromSeconds(3)) && alone.Result == 2 && !inLine.IsCompleted);
            var threw = Background.Alone<int>("alone", () => throw new InvalidOperationException("no"));
            Check("...what it throws is for whoever asked", Ended(threw) && threw.Exception?.InnerException is InvalidOperationException);
            others.Set();
            Task.WaitAll(full);
        }
        Background.Left(Long);
        said.Clear();

        var bad = Background.Run<int>("bad", _ => throw new InvalidOperationException("one"));
        Check("one that throws: whoever asked is told", Ended(bad) && bad.IsFaulted && !bad.IsCompletedSuccessfully);
        Check("...and it's over with", Background.Left(Long).Length == 0 && said.SequenceEqual(["bad: one"]), string.Join(" / ", said));
        Ended(Background.Run("bad", _ => throw new InvalidOperationException("two")));
        Ended(Background.Run("bad too", async _ => { await Task.Yield(); throw new InvalidOperationException("three"); }));
        Background.Left(Long);
        Check("...said once a name", said.SequenceEqual(["bad: one", "bad too: three"]), string.Join(" / ", said));
        var given = Background.Run("given up", _ => throw new OperationCanceledException());
        Ended(given);
        Background.Left(Long);
        Check("one given up is a cancelled one, and nothing's said", given.IsCanceled && said.Count == 2, given.Status);

        var order = new ConcurrentQueue<int>();
        Task last = Task.CompletedTask;
        for(var i = 0; i < 200; i++) {
            var n = i;
            last = Background.Run("in turn", _ => { order.Enqueue(n); if(n % 50 == 3) throw new InvalidOperationException("in between"); }, last);
        }
        Check("one after another: in turn, also past one that throws", Ended(last) && order.SequenceEqual(Enumerable.Range(0, 200)), order.Count);

        using var slow = new ManualResetEventSlim();
        var first = Background.Run("first", _ => { });
        var second = Background.Run("second", _ => slow.Wait(Long), first);
        Check("whoever waits for one isn't kept by the next", first.Wait(Long) && !second.IsCompleted);
        var took = Stopwatch.StartNew();
        var left = Background.Left(TimeSpan.FromMilliseconds(100));
        Check("waited for no longer than that, and named", left.SequenceEqual(["second"]) && took.ElapsedMilliseconds is >= 90 and < 5000, $"{string.Join(", ", left)}, {took.ElapsedMilliseconds} ms");
        slow.Set();
        Check("...and nobody once it's over", Background.Left(Long).Length == 0);

        // (what queues itself: counted in and out, by its name)
        using ManualResetEventSlim goes = new(), on = new();
        var item = new Item("an item", () => { goes.Set(); on.Wait(Long); });
        Check("one that queues itself is begun", Background.Enter("an item", item) && goes.Wait(Long));
        left = Background.Left(TimeSpan.FromMilliseconds(50));
        Check("...waited for no longer than that, and named", left.SequenceEqual(["an item"]), string.Join(", ", left));
        on.Set();
        Check("...and nobody once it's over", Background.Left(Long).Length == 0 && item.Times == 1, item.Times);
        Check("two at once: both waited for", Background.Enter("an item", item) && Background.Enter("an item", item) && Background.Left(Long).Length == 0 && item.Times == 3, item.Times);
        const int frames = 2000;
        long had = 0;
        for(var i = -200; i < frames; i++) {
            if(i == 0) had = GC.GetAllocatedBytesForCurrentThread();
            Background.Enter("an item", item);
            while(item.Times < 3 + 200 + i + 1) Thread.SpinWait(20);
        }
        had = GC.GetAllocatedBytesForCurrentThread() - had;
        Background.Left(Long);
        Check("...asked for every frame: nothing's made for it", had < frames, $"{had} bytes in {frames}");   // (the pool's own queue may grow once)
    }

    private sealed class Item(string name, Action work) : IThreadPoolWorkItem {
        private int times;
        public int Times => Volatile.Read(ref times);
        public void Execute() {
            work();
            Interlocked.Increment(ref times);
            Background.Leave(name);
        }
    }

    private static void Unloading(ConcurrentQueue<string> said) {
        said.Clear();
        using ManualResetEventSlim running = new(), waits = new(), writing = new(), go = new(), hold = new(), enters = new();
        var entered = new Item("entered", () => { enters.Set(); hold.Wait(Long); });
        Background.Enter("entered", entered);
        var ended = false;
        var works = Background.Run("works", _ => { running.Set(); go.Wait(Long); return ended = true; });
        // (as one that asks something of the game's thread, which is unloading)
        var game = new TaskCompletionSource<int>();
        var asks = Background.Run("asks", stopping => { waits.Set(); return game.Task.WaitAsync(stopping).GetAwaiter().GetResult(); });
        var linked = Background.Run("async", async stopping => await Task.Delay(Timeout.Infinite, stopping));
        var begun = false;
        var next = Background.Run("next", _ => begun = true, works);
        var wrote = new ConcurrentQueue<string>();
        var kept = Background.Surely("kept", () => wrote.Enqueue("before"), next);
        // (files one after another: what's to be written for sure is, in its turn)
        var files = new FilesAhead();
        files.Later(() => { writing.Set(); hold.Wait(Long); wrote.Enqueue("begun"); return true; });
        var dropped = files.Later(() => { wrote.Enqueue("dropped"); return true; });
        files.Surely(() => wrote.Enqueue("recording"));
        // (what hasn't begun by the time it's closed never does: these three have to have)
        var (one, two, three) = (running.Wait(Long), waits.Wait(Long), writing.Wait(Long));
        Check("(all three have begun before it's closed)", one && two && three && enters.Wait(Long), $"{one} {two} {three}");

        Background.Close();
        Check("unloading: whoever waits with the token is let go", Ended(asks) && asks.IsCanceled && Ended(linked) && linked.IsCanceled, $"{asks.Status}, {linked.Status}");
        var late = false;
        var after = Background.Run("after", _ => late = true);
        Check("asked for after: a cancelled one, at once", after.IsCanceled && !after.IsCompletedSuccessfully);
        var never = files.Later(() => { wrote.Enqueue("never"); return true; });
        Check("...a file too", never.IsCanceled);
        var refused = new Item("refused", () => late = true);
        Check("...and what queues itself isn't begun", !Background.Enter("refused", refused));
        files.Surely(() => wrote.Enqueue("last"));
        var away = Background.Surely("away", async () => { await Task.Yield(); wrote.Enqueue("away"); });
        var still = Background.Alone("alone", () => 3);
        Check("what has a thread of its own is done too: somebody has to put it away", Ended(still) && still.IsCompletedSuccessfully);
        Check("what has to be done is, also when it's asked for after", Ended(away) && wrote.SequenceEqual(["away"]), string.Join(", ", wrote));

        var took = Stopwatch.StartNew();
        var left = Background.Left(TimeSpan.FromMilliseconds(150));
        Check("two of them stuck: one limit for all together", took.ElapsedMilliseconds is >= 140 and < 5000, $"{took.ElapsedMilliseconds} ms");
        Check("...each named, once", left.Order().SequenceEqual(["entered", "files", "kept", "next", "works"]), string.Join(", ", left));
        go.Set();
        hold.Set();
        Check("then they end: nobody's left", Background.Left(Long).Length == 0 && entered.Times == 1 && refused.Times == 0);
        Check("what was running has ended, what hadn't begun never does", ended && !begun && next.IsCanceled && dropped.IsCanceled && !late, $"{ended} {begun} {next.Status} {dropped.Status} {late}");
        Check("what has to be written is, in its turn", kept.IsCompletedSuccessfully && wrote.Contains("before") && wrote.Where(w => w is "begun" or "recording" or "last" or "dropped" or "never").SequenceEqual(["begun", "recording", "last"]), string.Join(", ", wrote));
        Check("nothing's said of any of it", said.IsEmpty, string.Join(" / ", said));

        // (one that brings another up as it ends)
        Background.Surely("one", () => { Thread.Sleep(30); Background.Surely("another", () => { Thread.Sleep(30); wrote.Enqueue("another"); }); });
        Check("one begun while it waits is waited for too", Background.Left(Long).Length == 0 && wrote.Contains("another"));
    }
}
