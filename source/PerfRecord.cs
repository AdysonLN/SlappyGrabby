using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// A test run kept frame by frame and written out at the end: a report to read, and every frame as a table (csv). By hand
// (/slappy perf start, mark <what you're doing>, stop) or guided (/slappy perf test: what to do is said on the screen, each
// part timed the same for everyone, so two runs can be put side by side; /slappy perf test crowd, gpose or props: the same for
// a scene that's set up first - what was there is counted in the report). No names in either file. Nothing's written while
// it runs - a slow disk would be in the numbers.
public sealed partial class Plugin {
    internal sealed class PerfRun {
        public readonly List<PerfFrameCost> Frames = new();
        public readonly List<PerfPart> Parts = new();
        public DateTime Began = DateTime.Now;
        public PerfTestStep[] Test = Array.Empty<PerfTestStep>();   // (guided: its parts)
    }

    /// <summary>One stretch of a run: what was being done, which frames, and the plugin's steps in it.</summary>
    internal sealed class PerfPart {
        public string Name = string.Empty, About = string.Empty;
        public int From, To;
        public bool Counted;                          // (false: getting ready between two parts)
        public (string Name, double Own, double Whole, double Calls, double Worst)[] Steps = Array.Empty<(string, double, double, double, double)>();
    }

    internal sealed record PerfTestStep(string Name, string Say, float Seconds, bool Preview = false);
    private static readonly Dictionary<string, PerfTestStep[]> PerfTests = new(StringComparer.OrdinalIgnoreCase) { ["hands"] = new PerfTestStep[] {
        new("1 idle", "Stand still. Don't touch any key or the mouse.", 15),
        new("2 first preview", "Hold the grab key and move the mouse slowly over the body. Don't click.", 15, Preview: true),
        new("3 preview", "The same again: grab key held, mouse slowly over the body.", 15, Preview: true),
        new("4 slide", "Grab with one hand and slide slowly over the whole body. Don't let go.", 15),
        new("5 both hands still", "Grab with both hands and hold still.", 15),
        new("6 both hands moving", "Keep both hands on and pull them about.", 15),
        new("7 idle again", "Let go of everything. Stand still.", 15),
    }, ["crowd"] = new PerfTestStep[] {
        new("crowd 1 idle", "Stand still with the crowd in sight. Don't touch any key or the mouse.", 20),
        new("crowd 2 both hands", "Grab with both hands and hold still, the crowd in sight.", 20),
    }, ["gpose"] = new PerfTestStep[] {
        new("gpose, four posed actors", "GPose, four posed actors in sight. Don't touch any key or the mouse.", 20),
    }, ["props"] = new PerfTestStep[] {
        new("eight props", "Eight props out and in sight. Don't touch any key or the mouse.", 20),
    } };
    private const float PerfReady = 6f;

    private PerfRun? perfRecord;
    private int perfTestAt = -1;
    private bool perfTestReady;
    private double perfTestUntil;
    internal string perfNote = string.Empty;
    internal bool PerfRecording => perfRecord != null;
    internal string PerfFolder => Path.Combine(Interface.GetPluginConfigDirectory(), "perf");

    internal void PerfCommand(string arg) {
        var say = "[Slappy & Grabby] ";
        if(arg.Length == 0) { perfWindow.Toggle(); return; }
        if(arg.Equals("test", StringComparison.OrdinalIgnoreCase) || arg.StartsWith("test ", StringComparison.OrdinalIgnoreCase)) {
            var test = arg[4..].Trim() is { Length: > 0 } named ? named : "hands";
            if(!PerfTests.TryGetValue(test, out var steps)) { Chat.Print(say + "/slappy perf test, or with the scene set up first: perf test " + string.Join(", ", PerfTests.Keys.Where(k => k != "hands"))); return; }
            PerfStart(guided: true, test);
            Chat.Print(say + FormattableString.Invariant($"test started: follow the text on the screen (about {steps.Sum(s => s.Seconds + PerfReady):0} seconds). /slappy perf stop ends it early."));
        } else if(arg.Equals("start", StringComparison.OrdinalIgnoreCase)) {
            PerfStart(guided: false);
            Chat.Print(say + "recording. /slappy perf mark <what you're doing> between parts, /slappy perf stop to end.");
        } else if(arg.StartsWith("mark ", StringComparison.OrdinalIgnoreCase)) {
            if(perfRecord == null) { Chat.Print(say + "not recording - /slappy perf start first."); return; }
            var name = new string(arg[5..].Trim().Where(c => !char.IsControl(c) && c != ',' && c != '"').Take(40).ToArray());
            PerfNextPart(name.Length > 0 ? name : "part", true);
            Chat.Print(say + $"now recording: {name}");
        } else if(arg.Equals("stop", StringComparison.OrdinalIgnoreCase)) {
            if(perfRecord == null) Chat.Print(say + "not recording.");
            else PerfStop();
        } else Chat.Print(say + "/slappy perf, perf test (crowd | gpose | props), perf start, perf mark <what>, perf stop");
    }

    internal void PerfStart(bool guided, string test = "hands") {
        perfRecord = new PerfRun();
        if(guided) perfRecord.Test = PerfTests[test];
        lock(perfGate) perf.Clear();
        perfNote = string.Empty;
        if(guided) { perfTestAt = -1; PerfTestNext(); }
        else { perfTestAt = -1; PerfNextPart("recording", true); }
    }

    private void PerfTestNext() {
        perfTestAt++;
        if(perfRecord == null || perfTestAt >= perfRecord.Test.Length) { PerfStop(); return; }
        perfTestReady = true;
        perfTestUntil = clock.Elapsed.TotalSeconds + PerfReady;
        PerfNextPart("(getting ready)", false);
    }

    /// <summary>Every frame while recording (from PerfFrame): the guided run's parts begun and ended by the clock.</summary>
    private void PerfRecordTick() {
        if(perfRecord == null) return;
        // (a run forgotten about: ended by itself - about 20 minutes at 100 fps)
        if(perfRecord.Frames.Count >= 120_000) { PerfStop(); return; }
        if(perfTestAt < 0 || clock.Elapsed.TotalSeconds < perfTestUntil) return;
        if(!perfTestReady) { PerfTestNext(); return; }
        perfTestReady = false;
        perfTestUntil = clock.Elapsed.TotalSeconds + perfRecord.Test[perfTestAt].Seconds;
        PerfNextPart(perfRecord.Test[perfTestAt].Name, true);
    }

    private void PerfNextPart(string name, bool counted) {
        if(perfRecord is not { } run) return;
        PerfEndPart(run);
        var about = string.Empty;
        try {
            about = PerfScene(1) + $", props out {rpItems.Values.Count(i => !i.Going)}, toys out {toyboxNow.Length}" + (Client.IsGPosing ? $", GPose with {DpsPoseActors().Count} actors" : "");
        } catch(Exception) { }
        run.Parts.Add(new PerfPart { Name = name, About = about, Counted = counted, From = run.Frames.Count, To = -1 });
        lock(perfGate) perf.Clear();
    }

    private void PerfEndPart(PerfRun run) {
        if(run.Parts.Count == 0 || run.Parts[^1] is not { To: < 0 } part) return;
        part.To = run.Frames.Count;
        var frames = Math.Max(part.To - part.From, 1);
        var ms = System.Diagnostics.Stopwatch.Frequency / 1000.0;
        lock(perfGate) part.Steps = perf.Values.Select(p => (p.Name, p.Self / ms / frames, p.Ticks / ms / frames, p.Calls / (double)frames, p.WorstFrame / ms)).OrderByDescending(p => p.Item2).ToArray();
    }

    internal void PerfStop() {
        if(perfRecord is not { } run) return;
        PerfEndPart(run);
        perfRecord = null;
        perfTestAt = -1;
        var setup = PerfSetup();
        var folder = PerfFolder;
        perfNote = "Writing the report...";
        Background.Run("perf report", stopping => {
            try {
                Directory.CreateDirectory(folder);
                var stem = Path.Combine(folder, $"{PerfBuild}_{run.Began:yyyyMMdd_HHmmss}");
                File.WriteAllText(stem + "_report.txt", PerfReport(run, setup));
                using(var csv = new StreamWriter(stem + "_frames.csv")) PerfCsv(run, csv);
                perfNote = $"Saved {Path.GetFileName(stem)}_report.txt and _frames.csv";
            } catch(Exception ex) {
                perfNote = $"Couldn't write the report: {ex.Message}";
                Log.Warning(ex, "Writing the perf report failed.");
            }
            if(!stopping.IsCancellationRequested) _ = Framework.RunOnFrameworkThread(() => Chat.Print($"[Slappy & Grabby] {perfNote}. Folder: /slappy perf, Open folder."));
        });
    }

    private string PerfSetup() {
        static string On(bool on) => on ? "on" : "off";
        return FormattableString.Invariant($"Plugin {typeof(Plugin).Assembly.GetName().Version?.ToString(3)} ({PerfBuild}), .NET {Environment.Version}, server GC {On(System.Runtime.GCSettings.IsServerGC)}, {System.Runtime.GCSettings.LatencyMode}\n") +
            FormattableString.Invariant($"Processor: {Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")}, {Environment.ProcessorCount} threads\n") +
            FormattableString.Invariant($"Game picture: {viewSize.X:0} x {viewSize.Y:0}\n") +
            $"Settings: hand preview for grabs {On(config.ShowHandPreview)}, for pose adjust {On(config.ShowPosePreview)}, hands {On(config.UseHands)}, on the skin {On(config.SnapToSkin)}, " +
            $"cancel C+ on arms {On(config.CancelArmChanges)}, logging {On(LoggingOn)}, timings in the log {On(config.PerfLog)}\n" +
            $"The first use's code ready: {warmNote}";
    }

    // ---------------------------------------------------------------- the report

    internal static string PerfReport(PerfRun run, string setup) {
        var text = new StringBuilder();
        void Line(FormattableString line) => text.AppendLine(FormattableString.Invariant(line));
        Line($"SLAPPY & GRABBY PERFORMANCE REPORT - {PerfBuild}, {run.Began:yyyy-MM-dd HH:mm}{(run.Test.Length > 0 ? ", guided test" : "")}");
        text.AppendLine(setup);
        var parts = run.Parts.Where(p => p.Counted && p.To > p.From).ToList();
        text.AppendLine().AppendLine("1. EACH PART (ms a frame; 'ours' is this plugin)");
        text.AppendLine("   fps    usual  1in100   worst  >40ms    ours  ours usual  ours1in100  share  main thread  garbage KB ours/all  spikes  part");
        var spikes = new List<(string Part, PerfFrameCost F)>();
        foreach(var part in parts) {
            var frames = run.Frames.GetRange(part.From, part.To - part.From);
            var ms = frames.Select(f => f.Ms).Order().ToList();
            var ours = frames.Select(f => f.Ours).Order().ToList();
            var usual = PerfPercentile(ms, 0.5f);
            // (against this part's own usual frame: a slower part isn't one long spike)
            var found = new List<PerfFrameCost>();
            foreach(var one in frames) {
                if(!PerfIsSpike(one.Ms, usual)) continue;
                var f = one;
                f.Typical = usual;
                f.Cause = PerfCauseOf(f, PerfPercentile(ours, 0.5f));
                found.Add(f);
            }
            spikes.AddRange(found.Select(f => (part.Name, f)));
            var busy = frames.Where(f => f.Busy >= 0).Select(f => f.Busy).DefaultIfEmpty(-1).Average();
            float mean = ms.Average(), oursMean = ours.Average();
            Line($"{1000 / mean,6:0.0} {usual,8:0.00} {PerfPercentile(ms, 0.99f),7:0.00} {ms[^1],7:0.0} {ms.Count(m => m > 40),6} {oursMean,7:0.00} {PerfPercentile(ours, 0.5f),11:0.000} {PerfPercentile(ours, 0.99f),11:0.00} {oursMean / mean * 100,5:0}% {(busy < 0 ? "?" : $"{busy * 100:0}%"),12} {frames.Average(f => f.OurKb),13:0.0} / {frames.Average(f => f.AllKb),-6:0} {found.Count,6}  {part.Name}");
        }
        text.AppendLine().AppendLine("2. WHERE THE SPIKES CAME FROM (a frame half as long again as usual, and 5 ms over)");
        if(spikes.Count == 0) text.AppendLine("   none");
        foreach(var g in spikes.GroupBy(s => s.F.Cause).OrderByDescending(g => g.Sum(s => s.F.Ms - s.F.Typical)))
            Line($"   {g.Count(),4}x  {g.Sum(s => s.F.Ms - s.F.Typical),7:0} ms lost, worst {g.Max(s => s.F.Ms),6:0.0} ms  {PerfCauseSay(g.Key)}");
        if(spikes.Count > 0) text.AppendLine().AppendLine("   The worst 25:");
        foreach(var (name, f) in spikes.OrderByDescending(s => s.F.Ms).Take(25)) Line($"   {f.At:0.00} s  [{name}]  {PerfSpikeSay(f)}");
        text.AppendLine().AppendLine("3. BY WHAT WAS GOING ON (whole run)");
        foreach(var g in run.Frames.GroupBy(f => f.Doing).OrderBy(g => g.Key))
            Line($"   {PerfDoingNames[(int)g.Key],-10} {g.Count(),6} frames  {1000 / g.Average(f => f.Ms),6:0.0} fps  ours {g.Average(f => f.Ours):0.00} ms (bones {g.Average(f => f.Bones):0.00}, UI {g.Average(f => f.Ui):0.00}, update {g.Average(f => f.Update):0.00}, graphics {g.Average(f => f.Graphics):0.00})");
        text.AppendLine().AppendLine("4. OUR STEPS IN EACH PART (own time only, so they add up; 20 biggest)");
        foreach(var part in parts) {
            Line($"   [{part.Name}]  {part.About}");
            text.AppendLine("      own ms  with inside  calls  worst frame");
            foreach(var s in part.Steps.Take(20)) if(s.Own > 0.002 || s.Worst > 0.5) Line($"     {s.Own,7:0.000} {s.Whole,12:0.000} {s.Calls,6:0.0} {s.Worst,12:0.00}  {s.Name}");
        }
        return text.ToString();
    }

    internal static void PerfCsv(PerfRun run, TextWriter csv) {
        csv.WriteLine("at_s,part,doing,frame_ms,ours_ms,ui_ms,bones_ms,update_ms,graphics_ms,measuring_ms,gc_pause_ms,our_compile_ms,main_compile_ms,gen0,gen1,gen2,our_kb,all_kb,main_busy,cause,top1,top1_ms,top2,top2_ms,top3,top3_ms");
        var at = 0;
        for(var i = 0; i < run.Frames.Count; i++) {
            while(at < run.Parts.Count - 1 && i >= run.Parts[at].To) at++;
            var f = run.Frames[i];
            csv.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{f.At:0.0000},\"{(run.Parts.Count > 0 ? run.Parts[at].Name : "")}\",{PerfDoingNames[(int)f.Doing]},{f.Ms:0.000},{f.Ours:0.000},{f.Ui:0.000},{f.Bones:0.000},{f.Update:0.000},{f.Graphics:0.000},{f.Stats:0.000},{f.Gc:0.000},{f.OurJit:0.000},{f.MainJit:0.000},{f.Gen0},{f.Gen1},{f.Gen2},{f.OurKb:0.0},{f.AllKb:0.0},{f.Busy:0.00},{f.Cause},{f.Top1},{f.Top1Ms:0.000},{f.Top2},{f.Top2Ms:0.000},{f.Top3},{f.Top3Ms:0.000}"));
        }
    }

    // ---------------------------------------------------------------- what to do now, on the screen

    private void DrawPerfTest() {
        if(perfRecord == null || perfTestAt < 0 || perfTestAt >= perfRecord.Test.Length) return;
        var step = perfRecord.Test[perfTestAt];
        var left = Math.Max(0, perfTestUntil - clock.Elapsed.TotalSeconds);
        var draw = ImGui.GetForegroundDrawList();
        var scale = UiScale;
        var first = $"{(perfTestReady ? "Get ready" : "Now")} ({perfTestAt + 1} of {perfRecord.Test.Length}) - {Math.Ceiling(left):0} s";
        var second = step.Say;
        var third = step.Preview && !config.ShowHandPreview ? "Turn on Hand preview for grabs for this part." : string.Empty;
        float wide = 0, high = 14 * scale;
        foreach(var line in new[] { first, second, third }) if(line.Length > 0) { var size = ImGui.CalcTextSize(line); wide = MathF.Max(wide, size.X); high += size.Y + 4 * scale; }
        var at = viewAt + new Vector2((viewSize.X - wide) / 2, viewSize.Y * 0.12f);
        draw.AddRectFilled(at - new Vector2(14 * scale, 8 * scale), at + new Vector2(wide + 14 * scale, high), 0xD0181818u, 6 * scale);
        void Line(string line, uint colour) {
            if(line.Length == 0) return;
            draw.AddText(at, colour, line);
            at.Y += ImGui.CalcTextSize(line).Y + 4 * scale;
        }
        Line(first, perfTestReady ? 0xFF60C8FFu : 0xFF80E080u);
        Line(second, 0xFFFFFFFFu);
        Line(third, 0xFF6060FFu);
    }
}
