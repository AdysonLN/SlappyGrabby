using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace GrabbySlappy.Tests;

// The game's own function behind a hook that's still being made (source/HookOriginal.cs), with a second thread as the game: nobody
// is left waiting for good, nobody waits for himself. No game needed.
internal static class Program {
    private const int Most = HookOriginal<Func<int>>.MostWait, Hung = Most * 5;
    private static int failed;

    private static void Check(string what, bool ok, object? saw = null) {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(saw == null ? "" : $": {saw}")}");
        if(!ok) failed++;
    }

    /// <summary>A call from the game's thread: what it got, and how long that took.</summary>
    private sealed class Call {
        private readonly Thread thread;
        private Func<int>? got;
        private long took;

        public Call(HookOriginal<Func<int>> original) {
            using var on = new ManualResetEventSlim();
            thread = new Thread(() => {
                on.Set();
                var from = Stopwatch.StartNew();
                got = original.Wait();
                took = from.ElapsedMilliseconds;
            }) { IsBackground = true };
            thread.Start();
            on.Wait();
        }

        public bool Waits => !thread.Join(100);

        /// <summary>Its answer (0: null), -1 if it hangs.</summary>
        public int Answer => thread.Join(Hung) ? got?.Invoke() ?? 0 : -1;

        public long Took => thread.Join(Hung) ? took : long.MaxValue;
    }

    private static int Main() {
        var told = new ConcurrentQueue<string>();
        {
            var original = new HookOriginal<Func<int>>();
            original.Begin(told.Enqueue);
            var call = new Call(original);
            var waited = call.Waits;
            original.Set(() => 7);
            Check("a call before the hook's known waits for it", waited);
            Check("...and gets the game's own", call.Answer == 7, call.Answer);
            Check("...the next one at once", new Call(original).Answer == 7);
            Check("...the thread that made it, too", original.Wait()?.Invoke() == 7);
        }
        {
            var original = new HookOriginal<Func<int>>();
            original.Begin(told.Enqueue);
            var call = new Call(original);
            var waited = call.Waits;
            original.Fail();
            Check("the hook can't be made: whoever waits is let go, with null", waited && call.Answer == 0, call.Answer);
            Check("...and nobody waits after", new Call(original).Answer == 0);
            original.Begin(told.Enqueue);
            call = new Call(original);
            waited = call.Waits;
            original.Set(() => 8);
            Check("...tried again: waited for again, and there", waited && call.Answer == 8, call.Answer);
        }
        {
            var original = new HookOriginal<Func<int>>();
            // (on a thread of its own, or a hang would hang this)
            Func<int>? got = () => -1;
            var maker = new Thread(() => { original.Begin(told.Enqueue); got = original.Wait(); }) { IsBackground = true };
            var from = Stopwatch.StartNew();
            maker.Start();
            Check("the thread that's making it doesn't wait for itself", maker.Join(Hung) && got == null && from.ElapsedMilliseconds < Most, $"{from.ElapsedMilliseconds} ms");
            Check("so far nothing to tell", told.IsEmpty);
        }
        {
            var original = new HookOriginal<Func<int>>();
            original.Begin(told.Enqueue);
            var calls = Enumerable.Range(0, 3).Select(_ => new Call(original)).ToArray();
            Check("never made: let go in the end, with null", calls.All(c => c.Answer == 0));
            Check($"...after {Most} ms", calls.Max(c => c.Took) >= Most - 50, $"{calls.Max(c => c.Took)} ms");
            var late = new Call(original);
            Check("...the next call isn't kept waiting again", late.Answer == 0 && late.Took < Most / 2, $"{late.Took} ms");
            Check("...one line for all of them", told.Count == 1, string.Join(" / ", told));
            original.Begin(told.Enqueue);
            late = new Call(original);
            Check("...tried again: waited for anew", late.Waits);
            Check("...let go in the end again, and told once more", late.Answer == 0 && late.Took >= Most - 50 && told.Count == 2, $"{late.Took} ms, {told.Count} lines");
            original.Set(() => 9);
            Check("...made after all: there", new Call(original).Answer == 9);
        }
        {
            var original = new HookOriginal<Func<int>>();
            original.Begin(told.Enqueue);
            original.Set(() => 1);
            original.Begin(told.Enqueue);
            Check("made again: the one before does meanwhile, for the maker too", new Call(original).Answer == 1 && original.Wait()?.Invoke() == 1);
            original.Set(() => 2);
            Check("...then the new one", new Call(original).Answer == 2);
        }
        OneHook.Run(Check);
        Console.WriteLine(failed == 0 ? "all ok" : $"{failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
