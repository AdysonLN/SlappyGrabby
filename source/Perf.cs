using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Threading;

namespace GrabbySlappy;

/// <summary>What the picture takes, while that's measured. The hooks add, Perf takes.</summary>
internal sealed class PerfGraphics {
    internal long Calls, Sampled, SampledTicks;   // (the targets' hook: calls, and one in 16 of them timed)
    internal long SubmitTicks, Submits;           // (ghosts drawn)
    internal long InitTicks, FirstDrawTicks;
}

/// <summary>Snapshot of active entity, interaction, skin, fluid, prop, and toy counts recorded with a performance sample.</summary>
internal readonly record struct PerfCounts(int Players, int Pairs, int PairHands, int Shafts, int Stances, int Kisses, int Dps,
    int Strokes, int Carries, int Posed, int Skins, int Measured, int Liquids, int Groups, int Props, int Toys, int? Actors);

// Where the time goes, and where a slow frame came from. Each step is timed with its own time apart from the steps inside
// it (so the steps add up to the plugin's total, nothing counted twice). Each frame also notes what isn't ours: .NET
// clearing garbage, code compiled for the first time, and whether the game's main thread was working or waiting. A frame
// much longer than usual is a spike, and gets a cause. The log's lines are here; the recorder and its report are in
// PerfRecord.cs, the window in PerfWindow.cs. Off: one check of a bool per step.
internal sealed partial class Perf(Settings config, PerfGraphics graphics, Func<Perf.PerfDoing> doing, Func<bool, PerfCounts> counts,
    Action<long> sayPicks, Func<(Vector2 Size, string Warm)> setupInfo) {
    private const string PerfBuild = "gpu13";
    private volatile bool perfOn;                    // (this frame's: set once a frame, so no step starts timed and ends not)
    private readonly object perfGate = new();
    private readonly Dictionary<string, PerfStep> perf = new(StringComparer.Ordinal);
    private long perfFrames;
    private DateTime perfSaidAt = DateTime.UtcNow;

    internal bool Measuring => perfOn;
    internal void Stop() => perfOn = false;

    private enum PerfKind : byte { Other, Ui, Bones, Update, Pick, Wrap, Landing, PreviewPlan, PreviewCopy, PreviewPrepare, PreviewApply, PreviewCapture, PreviewPublish, PreviewSolve }

    private sealed class PerfStep {
        public string Name = string.Empty;
        public byte Kind;
        public long Ticks, Self, WorstFrame;          // (this window: with what's inside it, its own, and its own in its worst frame)
        public int Calls;
        public long FrameSelf;                        // (this frame's own time)
    }

    private struct PerfOpen { public PerfStep Step; public long Inside; }
    [ThreadStatic] private static PerfOpen[]? perfStack;
    [ThreadStatic] private static int perfDepth;
    [ThreadStatic] private static long perfBytesAt, perfJitAt;

    private struct DrawCosts {
        public long Ui, Bones, Update, Pick, Wrap, Landing, Preview;
        public long Jit, Bytes;                       // (inside our own steps: compiling, and garbage made)
        public long Stats;                            // (this measuring itself - taken off the UI)
    }
    private DrawCosts currentDraw;
    private int slideSearches, slideReuses;
    private struct SolveCosts {
        public long Total, Plan, Copy, Prepare, Apply, Capture, Publish, Bytes, Jit;
        public int Attempts;
        public bool First;
    }
    private SolveCosts solving, worstSolve;
    private bool measuredPreview;

    internal readonly struct PerfScope : IDisposable {
        private readonly Perf? owner;
        private readonly PerfStep? step;
        private readonly long start;
        private readonly int depth;
        public PerfScope(Perf owner, string name) {
            this.owner = owner;
            step = owner.PerfStepOf(name);
            depth = perfDepth;
            var stack = perfStack ??= new PerfOpen[64];
            if(depth >= stack.Length) { this.owner = null; return; }
            stack[depth] = new PerfOpen { Step = step };
            perfDepth = depth + 1;
            if(depth == 0) {
                perfBytesAt = GC.GetAllocatedBytesForCurrentThread();
                perfJitAt = JitInfo.GetCompilationTime(currentThread: true).Ticks;
            }
            if(step.Kind == (byte)PerfKind.PreviewSolve) {
                owner.solving = new SolveCosts {
                    First = !owner.measuredPreview, Bytes = GC.GetAllocatedBytesForCurrentThread(), Jit = JitInfo.GetCompilationTime(currentThread: true).Ticks,
                };
                owner.measuredPreview = true;
            }
            start = Stopwatch.GetTimestamp();
        }
        public void Dispose() {
            if(owner == null || step == null) return;   // (timing off)
            owner.PerfEnd(step, start, depth);
        }
    }

    private PerfStep PerfStepOf(string name) {
        lock(perfGate) {
            if(perf.TryGetValue(name, out var step)) return step;
            return perf[name] = new PerfStep {
                Name = name, Kind = (byte)(name switch {
                    "all: ui" => PerfKind.Ui, "all: bone update" => PerfKind.Bones, "all: update" => PerfKind.Update,
                    "interaction: mesh pick" => PerfKind.Pick, "hands: fingers wrap" => PerfKind.Wrap, "hands: landing on skin" => PerfKind.Landing,
                    "preview: plan" => PerfKind.PreviewPlan, "preview: pose copy" => PerfKind.PreviewCopy, "preview: prepare" => PerfKind.PreviewPrepare,
                    "preview: apply" => PerfKind.PreviewApply, "preview: mesh capture" => PerfKind.PreviewCapture, "preview: publish" => PerfKind.PreviewPublish,
                    "preview: IK" => PerfKind.PreviewSolve, _ => PerfKind.Other,
                }),
            };
        }
    }

    private void PerfEnd(PerfStep step, long start, int depth) {
        var took = Stopwatch.GetTimestamp() - start;
        var stack = perfStack;
        if(stack == null || depth >= perfDepth) return;   // (its outer step ended first)
        var inside = stack[depth].Inside;
        // (a step left without being ended - a return in the middle: what was inside it is still inside this one)
        for(var i = depth + 1; i < perfDepth; i++) inside += stack[i].Inside;
        perfDepth = depth;
        if(depth > 0) stack[depth - 1].Inside += took;
        var self = Math.Max(0, took - inside);
        if(depth == 0) {
            currentDraw.Bytes += GC.GetAllocatedBytesForCurrentThread() - perfBytesAt;
            currentDraw.Jit += JitInfo.GetCompilationTime(currentThread: true).Ticks - perfJitAt;
        }
        lock(perfGate) {
            step.Ticks += took;
            step.Self += self;
            step.FrameSelf += self;
            step.Calls++;
        }
        switch((PerfKind)step.Kind) {
            case PerfKind.Ui: currentDraw.Ui += took; break;
            case PerfKind.Bones: currentDraw.Bones += took; break;
            case PerfKind.Update: currentDraw.Update += took; break;
            case PerfKind.Pick: currentDraw.Pick += took; break;
            case PerfKind.Wrap: currentDraw.Wrap += took; break;
            case PerfKind.Landing: currentDraw.Landing += took; break;
            case PerfKind.PreviewPlan: solving.Plan += took; solving.Attempts++; break;
            case PerfKind.PreviewCopy: solving.Copy += took; break;
            case PerfKind.PreviewPrepare: solving.Prepare += took; break;
            case PerfKind.PreviewApply: solving.Apply += took; break;
            case PerfKind.PreviewCapture: solving.Capture += took; break;
            case PerfKind.PreviewPublish: solving.Publish += took; break;
            case PerfKind.PreviewSolve:
                currentDraw.Preview += took;
                if(took > worstSolve.Total) {
                    worstSolve = solving;
                    worstSolve.Total = took;
                    worstSolve.Bytes = GC.GetAllocatedBytesForCurrentThread() - solving.Bytes;
                    worstSolve.Jit = JitInfo.GetCompilationTime(currentThread: true).Ticks - solving.Jit;
                }
                break;
        }
    }

    internal PerfScope Time(string name) => perfOn ? new(this, name) : default;

    /// <summary>One part timed after another: the one going ended, the next begun.</summary>
    internal void Phase(ref PerfScope scope, string name) { scope.Dispose(); scope = Time(name); }
    internal static void PhaseEnd(ref PerfScope scope) { scope.Dispose(); scope = default; }

    // (pairs' hands posed in full / without the fine work, counted over the frames - and when the frames began)
    private int perfPairsFull, perfPairsCheap;
    private long perfSince = Stopwatch.GetTimestamp();

    internal void PairPosed(bool cheap) { if(cheap) perfPairsCheap++; else perfPairsFull++; }
    internal void SlideSought(bool reused) { if(reused) slideReuses++; else slideSearches++; }

    // ---------------------------------------------------------------- one frame

    internal enum PerfCause : byte { None, OurCompile, Garbage, Ours, OtherCompile, Waiting, Outside }

    internal static string PerfCauseSay(PerfCause cause) => cause switch {
        PerfCause.OurCompile => "OUR FIRST USE (our code compiled as it's first needed)",
        PerfCause.Garbage => "GARBAGE COLLECTION (.NET, shared by every plugin)",
        PerfCause.Ours => "THIS PLUGIN",
        PerfCause.OtherCompile => "ANOTHER PLUGIN'S FIRST USE (its code compiled)",
        PerfCause.Waiting => "WAITING (graphics card, driver, disk or a frame limit - the main thread was idle)",
        PerfCause.Outside => "THE GAME OR OTHER PLUGINS (the main thread was busy, not with us)",
        _ => "-",
    };

    internal enum PerfDoing : byte { Idle, Preview, Grab, BothHands, Slide }
    private static readonly string[] PerfDoingNames = { "nothing", "preview", "one hand", "both hands", "sliding" };

    /// <summary>A frame, from one draw of ours to the next (ms, KB).</summary>
    internal struct PerfFrameCost {
        public double At;                             // (seconds since the plugin loaded)
        public float Ms, Ui, Bones, Update, Graphics; // (the whole frame; ours: UI, bones, the game's update, the graphics hook)
        public float Stats;                           // (this measuring itself)
        public float Gc, OurJit, MainJit;             // (paused for garbage; compiling on the main thread: ours, all of it)
        public byte Gen0, Gen1, Gen2;
        public float OurKb, AllKb;                    // (garbage made: ours on the main thread, everyone's)
        public float Busy;                            // (how much of it the main thread was running: 0..1, below 0 not known)
        public float Typical;                         // (the usual frame then)
        public PerfCause Cause;
        public PerfDoing Doing;
        public string? Top1, Top2, Top3;
        public float Top1Ms, Top2Ms, Top3Ms;
        public readonly float Ours => Ui + Bones + Update + Graphics;
    }

    private const int PerfKept = 480;
    private readonly PerfFrameCost[] perfRing = new PerfFrameCost[PerfKept];
    private int perfRingAt, perfRingCount;
    private readonly List<PerfFrameCost> perfSpikes = new();
    private readonly List<PerfFrameCost> perfWindowFrames = new();
    private readonly float[] perfSort = new float[PerfKept];
    private float perfTypical, perfTypicalOurs;
    private long perfPrevDraw, perfPrevPause, perfPrevJit, perfPrevBytes;
    private int perfPrevGen0, perfPrevGen1, perfPrevGen2;
    private ulong perfPrevCycles;
    private double perfSpikeSaid = -10;

    internal int FrameCount => perfRingCount;
    internal float Typical => perfTypical;
    internal IReadOnlyList<PerfFrameCost> Spikes => perfSpikes;
    internal ref readonly PerfFrameCost At(int i) => ref perfRing[(perfRingAt - perfRingCount + i + PerfKept * 2) % PerfKept];

    [DllImport("kernel32.dll")] private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    private static double perfCyclesPerTick;          // (0: not known yet; below 0: can't be)

    // (how fast the processor's cycle count runs against the clock: the quickest of a few short spins - off the main thread)
    private static void PerfCalibrate() {
        double best = -1;
        try {
            for(var i = 0; i < 12; i++) {
                if(!QueryThreadCycleTime(GetCurrentThread(), out var from)) break;
                var start = Stopwatch.GetTimestamp();
                long now;
                do now = Stopwatch.GetTimestamp(); while(now - start < Stopwatch.Frequency / 2000);
                if(!QueryThreadCycleTime(GetCurrentThread(), out var to)) break;
                best = Math.Max(best, (to - from) / (double)(now - start));
            }
        } catch(Exception) { best = -1; }
        Volatile.Write(ref perfCyclesPerTick, best > 0 ? best : -1);
    }

    /// <summary>What a spike came from: what of it can be told apart, the clearest first.</summary>
    private static PerfCause PerfCauseOf(in PerfFrameCost f, float typicalOurs) {
        var over = f.Ms - f.Typical;
        if(f.OurJit >= 1f && f.OurJit >= over * 0.35f) return PerfCause.OurCompile;
        if(f.Gc >= 1f && f.Gc >= over * 0.35f) return PerfCause.Garbage;
        if(f.Ours - typicalOurs >= over * 0.5f) return PerfCause.Ours;
        if(f.MainJit - f.OurJit >= 1f && f.MainJit - f.OurJit >= over * 0.35f) return PerfCause.OtherCompile;
        return f.Busy >= 0f && f.Busy < 0.6f ? PerfCause.Waiting : PerfCause.Outside;
    }

    private static bool PerfIsSpike(float ms, float typical) => typical > 0f && ms > typical * 1.5f && ms > typical + 5f;

    private void PerfReset() {
        perfPrevDraw = 0;
        currentDraw = default;
        slideSearches = slideReuses = 0;
        perfWindowFrames.Clear();
        perfRingAt = perfRingCount = 0;
        perfTypical = perfTypicalOurs = 0;
        lock(perfGate) perf.Clear();
        perfFrames = 0;
    }

    /// <summary>Once a frame, first of all: the frame just gone put together; now and then, the log's lines.</summary>
    internal void PerfFrame(bool windowOpen) {
        var began = Stopwatch.GetTimestamp();
        PerfFrameNow(windowOpen);
        if(!perfOn) return;
        // (what measuring costs - the lines written, the report kept - is said apart, not as the plugin's)
        var took = Stopwatch.GetTimestamp() - began;
        currentDraw.Stats += took;
        // (not on the frame the timings come on: the UI's own step wasn't begun then)
        if(perfDepth > 0) { currentDraw.Ui -= took; perfBytesAt = GC.GetAllocatedBytesForCurrentThread(); }
    }

    private void PerfFrameNow(bool windowOpen) {
        var log = config.PerfLog && LoggingOn;
        var wanted = log || perfRecord != null || windowOpen;
        if(!wanted) {
            if(perfOn) { perfOn = false; PerfReset(); }
            return;
        }
        if(!perfOn) {
            PerfReset();
            perfOn = true;
            perfSince = Stopwatch.GetTimestamp();
            perfSaidAt = DateTime.UtcNow;
            if(perfCyclesPerTick == 0) Background.Run("processor's speed", _ => PerfCalibrate());
        }
        var now = Stopwatch.GetTimestamp();
        var pause = GC.GetTotalPauseDuration().Ticks;
        var jit = JitInfo.GetCompilationTime(currentThread: true).Ticks;
        var bytes = GC.GetTotalAllocatedBytes(false);
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        var cycled = QueryThreadCycleTime(GetCurrentThread(), out var cycles);
        var calls = Interlocked.Exchange(ref graphics.Calls, 0);
        var sampled = Interlocked.Exchange(ref graphics.Sampled, 0);
        var sampledTicks = Interlocked.Exchange(ref graphics.SampledTicks, 0);
        perfTargetCalls += calls;
        if(perfPrevDraw != 0) {
            var ms = 1000.0 / Stopwatch.Frequency;
            var perTick = Volatile.Read(ref perfCyclesPerTick);
            var submit = Interlocked.Read(ref graphics.SubmitTicks);
            var f = new PerfFrameCost {
                At = clock.Elapsed.TotalSeconds,
                Ms = (float)((now - perfPrevDraw) * ms),
                Ui = (float)(currentDraw.Ui * ms), Bones = (float)(currentDraw.Bones * ms), Update = (float)(currentDraw.Update * ms),
                Stats = (float)(currentDraw.Stats * ms),
                Graphics = (float)(((sampled > 0 ? sampledTicks * (double)calls / sampled : 0) + Math.Max(0, submit - perfSubmitAt)) * ms),
                Gc = (pause - perfPrevPause) / (float)TimeSpan.TicksPerMillisecond,
                OurJit = currentDraw.Jit / (float)TimeSpan.TicksPerMillisecond,
                MainJit = (jit - perfPrevJit) / (float)TimeSpan.TicksPerMillisecond,
                Gen0 = (byte)Math.Min(255, gen0 - perfPrevGen0), Gen1 = (byte)Math.Min(255, gen1 - perfPrevGen1), Gen2 = (byte)Math.Min(255, gen2 - perfPrevGen2),
                OurKb = currentDraw.Bytes / 1024f, AllKb = (bytes - perfPrevBytes) / 1024f,
                Busy = cycled && perTick > 0 ? (float)Math.Clamp((cycles - perfPrevCycles) / (perTick * (now - perfPrevDraw)), 0, 1) : -1f,
                Typical = perfTypical,
                Doing = doing(),
            };
            perfSubmitAt = submit;
            PerfTopSteps(ref f);
            if(PerfIsSpike(f.Ms, f.Typical)) {
                f.Cause = PerfCauseOf(f, perfTypicalOurs);
                if(perfSpikes.Count >= 40) perfSpikes.RemoveAt(0);
                perfSpikes.Add(f);
                if(log && f.At - perfSpikeSaid > 0.25) { perfSpikeSaid = f.At; Log.Warning($"{new OurText(PerfSpikeSay(f))}"); }
            }
            perfRing[perfRingAt] = f;
            perfRingAt = (perfRingAt + 1) % PerfKept;
            if(perfRingCount < PerfKept) perfRingCount++;
            // (the usual frame: the middle one of the last few hundred - worked out now and then)
            if(perfRingCount < 60 ? perfRingCount % 10 == 0 : perfRingAt % 30 == 0) {
                for(var i = 0; i < perfRingCount; i++) perfSort[i] = perfRing[i].Ms;
                Array.Sort(perfSort, 0, perfRingCount);
                perfTypical = perfSort[perfRingCount / 2];
                for(var i = 0; i < perfRingCount; i++) perfSort[i] = perfRing[i].Ours;
                Array.Sort(perfSort, 0, perfRingCount);
                perfTypicalOurs = perfSort[perfRingCount / 2];
            }
            if(log) perfWindowFrames.Add(f);
            perfRecord?.Frames.Add(f);
        } else {
            perfSince = now;
            perfSubmitAt = Interlocked.Read(ref graphics.SubmitTicks);
        }
        currentDraw = default;
        perfPrevDraw = now;
        perfPrevPause = pause; perfPrevJit = jit; perfPrevBytes = bytes;
        perfPrevGen0 = gen0; perfPrevGen1 = gen1; perfPrevGen2 = gen2;
        perfPrevCycles = cycles;
        perfFrames++;
        PerfRecordTick();
        if(!log || (DateTime.UtcNow - perfSaidAt).TotalSeconds < 4) return;
        PerfSay();
    }
    private long perfSubmitAt, perfTargetCalls;

    // (this frame's three steps that took most of their own time - and every step's own noted for its worst)
    private void PerfTopSteps(ref PerfFrameCost f) {
        var ms = (float)(1000.0 / Stopwatch.Frequency);
        lock(perfGate)
            foreach(var step in perf.Values) {
                var own = step.FrameSelf;
                if(own == 0) continue;
                step.FrameSelf = 0;
                if(own > step.WorstFrame) step.WorstFrame = own;
                var took = own * ms;
                if(took > f.Top1Ms) { f.Top3 = f.Top2; f.Top3Ms = f.Top2Ms; f.Top2 = f.Top1; f.Top2Ms = f.Top1Ms; f.Top1 = step.Name; f.Top1Ms = took; }
                else if(took > f.Top2Ms) { f.Top3 = f.Top2; f.Top3Ms = f.Top2Ms; f.Top2 = step.Name; f.Top2Ms = took; }
                else if(took > f.Top3Ms) { f.Top3 = step.Name; f.Top3Ms = took; }
            }
    }

    internal static string PerfSpikeSay(in PerfFrameCost f) => FormattableString.Invariant(
        $"[spike] {f.Ms:0.0} ms (usually {f.Typical:0.0}), while {PerfDoingNames[(int)f.Doing]}: {PerfCauseSay(f.Cause)}. Ours {f.Ours:0.0} ms (bones {f.Bones:0.0}, UI {f.Ui:0.0}, update {f.Update:0.0}, graphics {f.Graphics:0.00}), not ours {Math.Max(0, f.Ms - f.Ours - f.Stats):0.0}, measuring {f.Stats:0.0}; garbage pause {f.Gc:0.0} (GC {f.Gen0}/{f.Gen1}/{f.Gen2}), compiling {f.MainJit:0.0} (ours {f.OurJit:0.0}), main thread {(f.Busy < 0 ? "?" : $"{f.Busy * 100:0}%")} busy; our most: {f.Top1 ?? "-"} {f.Top1Ms:0.0}, {f.Top2 ?? "-"} {f.Top2Ms:0.0}, {f.Top3 ?? "-"} {f.Top3Ms:0.0}");

    // ---------------------------------------------------------------- the log, every few seconds

    /// <summary>What's about, for the timings to be read against.</summary>
    private string PerfScene(long frames, bool part = false) {
        var c = counts(part);
        var about = FormattableString.Invariant($"players drawn {c.Players}, pairs {c.Pairs} (hands on: {c.PairHands} - posed a frame: {perfPairsFull / (double)Math.Max(frames, 1):0.0} in full, {perfPairsCheap / (double)Math.Max(frames, 1):0.0} plain), ") +
            $"shafts tracked {c.Shafts}, leg stances {c.Stances}, kisses {c.Kisses}, dps {c.Dps}, strokes {c.Strokes}, carries {c.Carries} (posed: {c.Posed}), skins read {c.Skins}, C+ measured {c.Measured} (for the liquids {c.Liquids}), kept cum groups {c.Groups}";
        return part ? about + $", props out {c.Props}, toys out {c.Toys}" + (c.Actors is { } actors ? $", GPose with {actors} actors" : "") : about;
    }

    private static float PerfPercentile(List<float> sorted, float p) => sorted.Count == 0 ? 0 : sorted[Math.Clamp((int)MathF.Ceiling(sorted.Count * p) - 1, 0, sorted.Count - 1)];

    private void PerfSay() {
        static void Say(string line) => Log.Trace("perf", $"{new OurText(line)}");   // (our steps' names and numbers)
        var frames = Math.Max(perfFrames, 1);
        var ms = Stopwatch.Frequency / 1000.0;
        var seconds = (Stopwatch.GetTimestamp() - perfSince) / (double)Stopwatch.Frequency;
        var all = perfWindowFrames;
        if(all.Count > 0) {
            var sorted = all.Select(f => f.Ms).Order().ToList();
            float ours = all.Average(f => f.Ours), mean = all.Average(f => f.Ms);
            var busy = all.Where(f => f.Busy >= 0).Select(f => f.Busy).DefaultIfEmpty(-1).Average();
            Say(FormattableString.Invariant($"==== {all.Count} frames in {seconds:0.0} s: {all.Count / Math.Max(seconds, 0.01):0.0} fps. Frame: usually {PerfPercentile(sorted, 0.5f):0.0} ms, 1 in 100 over {PerfPercentile(sorted, 0.99f):0.0}, worst {sorted[^1]:0.0}. ") +
                FormattableString.Invariant($"Ours {ours:0.00} ms ({ours / mean * 100:0}%): bones {all.Average(f => f.Bones):0.00}, UI {all.Average(f => f.Ui):0.00}, update {all.Average(f => f.Update):0.00}, graphics {all.Average(f => f.Graphics):0.00}. ") +
                FormattableString.Invariant($"Main thread {(busy < 0 ? "?" : $"{busy * 100:0}%")} busy. Garbage a frame: ours {all.Average(f => f.OurKb):0.0} KB of {all.Average(f => f.AllKb):0} KB"));
            Say("by what you did: " + string.Join("; ", all.GroupBy(f => f.Doing).OrderBy(g => g.Key).Select(g =>
                FormattableString.Invariant($"{PerfDoingNames[(int)g.Key]} {1000 / g.Average(f => f.Ms):0} fps, ours {g.Average(f => f.Ours):0.00} ms ({g.Count()} frames)"))));
            var spikes = all.Where(f => f.Cause != PerfCause.None).ToList();
            if(spikes.Count > 0) Say($"spikes: {spikes.Count} - " + string.Join("; ", spikes.GroupBy(f => f.Cause).OrderByDescending(g => g.Count()).Select(g => FormattableString.Invariant($"{g.Count()}x {PerfCauseSay(g.Key)}, worst {g.Max(f => f.Ms):0.0} ms"))));
            all.Clear();
        }
        List<(string Name, double Own, double Whole, double Calls, double Worst)> rows;
        lock(perfGate) rows = perf.Values.Select(p => (p.Name, p.Self / ms / frames, p.Ticks / ms / frames, p.Calls / (double)frames, p.WorstFrame / ms)).Where(r => r.Item2 > 0.01 || r.Item5 > 1).OrderByDescending(r => r.Item2).ToList();
        if(rows.Count > 0)
            Say("our steps, own ms a frame (worst frame): " + string.Join(", ", rows.Select(r => FormattableString.Invariant($"{r.Name} {r.Own:0.00} ({r.Worst:0.0}){(r.Calls > 1.5 ? $" x{r.Calls:0}" : r.Calls < 0.9 ? $" in {r.Calls * 100:0}% of frames" : "")}"))));
        var submits = Interlocked.Exchange(ref graphics.Submits, 0);
        var submitTicks = Interlocked.Exchange(ref graphics.SubmitTicks, 0);
        perfSubmitAt = 0;
        if(submits > 0)
            Log.Trace("perf", $"ghost hand drawn on the graphics card: {submitTicks / ms / submits:0.000} ms of CPU each, {submits} draws");
        if(perfTargetCalls > 0) Log.Trace("perf", $"graphics hook: {perfTargetCalls / (double)frames:0} calls a frame");
        perfTargetCalls = 0;
        if(slideSearches + slideReuses > 0)
            Log.Trace("perf", $"sliding: {slideSearches} searches ({slideSearches / Math.Max(seconds, 0.01):0.0} a second), {slideReuses} reused");
        slideSearches = slideReuses = 0;
        var solve = worstSolve;
        worstSolve = default;
        if(solve.Total > 0)
            Log.Trace("perf", $"slowest ghost pose {solve.Total / ms:0.00} ms{(solve.First ? " (the first)" : "")}: plan {solve.Plan / ms:0.00} ({solve.Attempts} tries), copy {solve.Copy / ms:0.00}, prepare {solve.Prepare / ms:0.00}, apply {solve.Apply / ms:0.00} (capture {solve.Capture / ms:0.00}), publish {solve.Publish / ms:0.00}; compiling {solve.Jit / (double)TimeSpan.TicksPerMillisecond:0.0} of it, garbage {solve.Bytes / 1024.0:0} KB");
        var init = Interlocked.Exchange(ref graphics.InitTicks, 0);
        var first = Interlocked.Exchange(ref graphics.FirstDrawTicks, 0);
        if(init != 0 || first != 0)
            Log.Trace("perf", $"graphics start-up: {init / ms:0.00} ms, first draw with it {first / ms:0.00}");
        try { Log.Trace("perf", $"about: {new OurText(PerfScene(frames))}"); } catch(Exception ex) { Log.Warning($"[perf] about: {ex}"); }
        perfPairsFull = perfPairsCheap = 0;
        sayPicks(frames);
        // (recording: the steps are its own to clear, section by section - PerfRecord.cs)
        if(perfRecord == null) lock(perfGate) perf.Clear();
        perfFrames = 0;
        perfSince = Stopwatch.GetTimestamp();
        perfSaidAt = DateTime.UtcNow;
    }
}
