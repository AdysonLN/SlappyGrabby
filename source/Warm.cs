using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace GrabbySlappy;

// The plugin's code compiled ahead, on a few quiet threads as it loads: .NET compiles a method the first time it's run -
// left to that, the first frame froze the game for over half a second, and the first use of anything else (a window, a
// kiss, a leash...) again. The game's tables looked things up in are read in then too. Our part of the frame waits until
// it's all there (a second or two). A plugin's code is compiled whole the first time, so what's made here is what runs.
// Nothing is run, only compiled; one that can't be is left for its first use, as before.
public sealed partial class Plugin {
    private volatile string warmNote = "not yet";
    private volatile bool warmStop, warmDone;
    private readonly long warmFrom = Stopwatch.GetTimestamp();

    /// <summary>Our part of the frame can run: the code's compiled - or it's taking too long (a very busy start).</summary>
    private bool CodeReady => warmDone || Stopwatch.GetElapsedTime(warmFrom).TotalSeconds > 10;

    private void WarmUp() {
        static Thread Quiet(ThreadStart work) {
            var thread = new Thread(work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Slappy & Grabby warm-up" };
            thread.Start();
            return thread;
        }
        Quiet(() => {
            try {
                var methods = WarmMethods();
                int next = -1, failed = 0;
                void Compile() {
                    for(int i; !warmStop && (i = Interlocked.Increment(ref next)) < methods.Count;)
                        try { RuntimeHelpers.PrepareMethod(methods[i].MethodHandle); } catch(Exception) { Interlocked.Increment(ref failed); }
                }
                var others = new Thread[Math.Clamp(Environment.ProcessorCount / 2, 1, 4) - 1];
                for(var i = 0; i < others.Length; i++) others[i] = Quiet(Compile);
                WarmTables();
                Compile();
                foreach(var other in others) other.Join();
                warmNote = FormattableString.Invariant($"{methods.Count} methods in {Stopwatch.GetElapsedTime(warmFrom).TotalMilliseconds:0} ms, on {others.Length + 1} other threads{(failed > 0 ? $" ({failed} left for later)" : "")}");
            } catch(Exception ex) { warmNote = $"stopped ({ex.Message})"; }
            finally { warmDone = true; }
        });
    }

    /// <summary>The game's tables gone through whole at the first look (30 - 80 ms each): done before anything asks.
    /// (Nothing else uses them yet: our part of the frame isn't running.)</summary>
    private void WarmTables() {
        if(warmStop) return;
        TimelineKey(0);
        SweepTimelines();
        Faces();
        KeyJobs();
        LoadWearables();
        if(mainConfig.Cages.Exists(c => c.On)) _ = invisibleModels.Value;   // (the English names: read only for a cage)
    }

    private static List<MethodBase> WarmMethods() {
        var found = new List<(MethodBase Method, int Size)>();
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach(var assembly in new[] { typeof(Plugin).Assembly, typeof(Aftertouch.Scheduler.Cadence).Assembly, typeof(Aftertouch.Render.OverlayRenderer).Assembly })
            foreach(var type in assembly.GetTypes()) {
                if(type.ContainsGenericParameters) continue;
                foreach(var member in type.GetMembers(all))
                    if(member is MethodBase { IsAbstract: false, ContainsGenericParameters: false } method && method.GetMethodBody()?.GetILAsByteArray() is { } code)
                        found.Add((method, code.Length));
            }
        // (the biggest first: the threads end together)
        found.Sort((a, b) => b.Size.CompareTo(a.Size));
        return found.ConvertAll(f => f.Method);
    }
}
