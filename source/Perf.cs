using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace GrabbySlappy;

// Where the time goes: each big step timed, every frame; every few seconds (while something costs time) the log
// gets how many milliseconds each took per frame on average.
public sealed partial class Plugin {
    private readonly Dictionary<string, (long Ticks, int Calls)> perf = new();
    private long perfFrames;
    private DateTime perfSaidAt = DateTime.UtcNow;

    private readonly struct PerfScope : IDisposable {
        private readonly Plugin plugin;
        private readonly string name;
        private readonly long start;
        public PerfScope(Plugin plugin, string name) { this.plugin = plugin; this.name = name; start = Stopwatch.GetTimestamp(); }
        public void Dispose() {
            if(plugin == null) return;   // (timing off)
            var took = Stopwatch.GetTimestamp() - start;
            plugin.perf.TryGetValue(name, out var was);
            plugin.perf[name] = (was.Ticks + took, was.Calls + 1);
        }
    }

    private PerfScope Time(string name) => config.PerfLog && LoggingOn ? new(this, name) : default;

    /// <summary>One part timed after another: the one going ended, the next begun.</summary>
    private void Phase(ref PerfScope scope, string name) { scope.Dispose(); scope = Time(name); }
    private static void PhaseEnd(ref PerfScope scope) { scope.Dispose(); scope = default; }

    // (pairs' hands posed in full / without the fine work, counted over the frames - and when the frames began)
    private int perfPairsFull, perfPairsCheap;
    private long perfSince = Stopwatch.GetTimestamp();

    /// <summary>What's about, for the timings to be read against.</summary>
    private string PerfScene(long frames, double seconds, List<(string Name, double Ms)> rows) {
        double Of(string name) { foreach(var r in rows) if(r.Name == name) return r.Ms; return 0; }
        int players = 0, pairs = 0, pairHands = 0;
        foreach(var obj in Objects) if(obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc) players++;
        foreach(var remote in remotes.Values) { if(remote.Owner == 0) continue; pairs++; if(remote.Hands[0] != null || remote.Hands[1] != null) pairHands++; }
        var bones = Of("all: bone update"); var ui = Of("all: ui");
        return FormattableString.Invariant($"[perf] scene: {frames / Math.Max(seconds, 0.01):0.0} fps ({seconds * 1000 / Math.Max(frames, 1):0.0} ms a frame), the plugin {bones + ui:0.0} ms of it (bone update {bones:0.0}, ui {ui:0.0}); ") +
            FormattableString.Invariant($"players drawn {players}, pairs {pairs} (hands on: {pairHands} - posed a frame: {perfPairsFull / (double)Math.Max(frames, 1):0.0} in full, {perfPairsCheap / (double)Math.Max(frames, 1):0.0} plain), ") +
            $"shafts tracked {softStates.Count}, leg stances {kissStances.Count}, kisses {kissWeight.Count}, dps {dpsNow.Length}, strokes {handStrokesNow.Length}, carries {carries.Count} (posed: {carryNow.Length}), skins read {skins.Count}, C+ measured {deltaActors.Length}+{fluidDeltaActors.Length}, kept cum groups {keptGroups.Count}";
    }

    /// <summary>Once a frame: now and then, the log gets the time per frame of each step.</summary>
    private void PerfFrame() {
        if(!config.PerfLog || !LoggingOn) { if(perf.Count > 0) perf.Clear(); perfFrames = 0; return; }
        perfFrames++;
        if((DateTime.UtcNow - perfSaidAt).TotalSeconds < 4) return;
        var frames = Math.Max(perfFrames, 1);
        var ms = Stopwatch.Frequency / 1000.0;
        var rows = perf.Select(p => (Name: p.Key, Ms: p.Value.Ticks / ms / frames, Calls: p.Value.Calls / (double)frames, Each: p.Value.Ticks / ms / Math.Max(p.Value.Calls, 1)))
            .Where(r => r.Ms > 0.02).OrderByDescending(r => r.Ms).ToList();
        var seconds = (Stopwatch.GetTimestamp() - perfSince) / (double)Stopwatch.Frequency;
        try { Log.Warning(PerfScene(frames, seconds, rows.Select(r => (r.Name, r.Ms)).ToList())); } catch(Exception ex) { Log.Warning($"[perf] scene: {ex.Message}"); }
        perfPairsFull = perfPairsCheap = 0;
        perfSince = Stopwatch.GetTimestamp();
        if(rows.Count > 0 && rows[0].Ms > 0.3)
            Log.Warning($"[perf] per frame ({frames} frames): " + string.Join(", ", rows.Select(r => $"{r.Name} {r.Ms:0.00} ms{(r.Calls > 1.5 ? $" (x{r.Calls:0})" : "")}{(r.Calls < 0.9 || r.Calls > 1.5 ? $" [{r.Each:0.00} each, {r.Calls * 100:0}%]" : "")}")));
        if(pickCalls > 0) Log.Warning($"[perf] picks: {pickCalls} ({pickCalls / (double)frames * 100:0}% of frames), {pickBodiesSeen / (double)pickCalls:0.0} bodies and {pickPointsSeen / (double)pickCalls:0} skin points looked at each ({pickPatchesNear / (double)pickCalls:0} of {pickPatchesAll / (double)pickCalls:0} patches near the mouse)");
        pickCalls = pickBodiesSeen = pickPointsSeen = pickPatchesAll = pickPatchesNear = 0;
        perf.Clear();
        perfFrames = 0;
        perfSaidAt = DateTime.UtcNow;
    }
}
