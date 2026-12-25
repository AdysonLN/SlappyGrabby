using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// /slappy perf: the last few hundred frames as bars - ours in colour at the bottom, the rest grey, spikes in the colour of
// what they came from - and the last spikes said in words. The recording's buttons.
public sealed partial class Plugin {
    internal Window perfWindow = null!;

    internal sealed class PerfWindowView : Window {
        private readonly Plugin plugin;
        public PerfWindowView(Plugin plugin) : base("Slappy & Grabby - Performance###GrabbySlappyPerf", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing) {
            this.plugin = plugin;
            RespectCloseHotkey = false;
        }

        private static uint Colour(PerfCause cause) => cause switch {
            PerfCause.OurCompile => 0xFF30A0FFu, PerfCause.Garbage => 0xFFFF60C0u, PerfCause.Ours => 0xFF4040FFu,
            PerfCause.OtherCompile => 0xFF60D0D0u, PerfCause.Waiting => 0xFFFFB040u, PerfCause.Outside => 0xFFB0B0B0u, _ => 0xFF585858u,
        };

        public override void Draw() {
            using var time = plugin.Time("performance window");
            var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
            var ring = plugin.perfRing;
            var count = plugin.perfRingCount;
            const int Shown = 240;
            var from = Math.Max(0, count - Shown);
            float sum = 0, ours = 0, worst = 0, kb = 0;
            for(var i = from; i < count; i++) { ref var f = ref At(i); sum += f.Ms; ours += f.Ours; kb += f.OurKb; worst = MathF.Max(worst, f.Ms); }
            var n = Math.Max(1, count - from);
            ImGui.TextUnformatted(FormattableString.Invariant($"{(sum > 0 ? n * 1000 / sum : 0):0} fps   usual frame {plugin.perfTypical:0.0} ms   worst {worst:0.0} ms   this plugin {ours / n:0.00} ms ({(sum > 0 ? ours / sum * 100 : 0):0}%)   garbage {kb / n:0.0} KB a frame"));
            var size = new Vector2(Shown * 3, 120) * scale;
            var at = ImGui.GetCursorScreenPos();
            ImGui.Dummy(size);
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(at, at + size, 0xFF141414u);
            var top = MathF.Max(plugin.perfTypical * 3f, 12f);
            var tall = size.Y / top;
            for(var i = from; i < count; i++) {
                ref var f = ref At(i);
                var x = at.X + (i - from) * 3 * scale;
                var foot = at.Y + size.Y;
                var all = MathF.Min(f.Ms, top) * tall;
                var mine = MathF.Min(f.Ours, top) * tall;
                draw.AddRectFilled(new Vector2(x, foot - all), new Vector2(x + 2 * scale, foot), Colour(f.Cause));
                draw.AddRectFilled(new Vector2(x, foot - mine), new Vector2(x + 2 * scale, foot), 0xFF50C878u);
            }
            var usual = at.Y + size.Y - MathF.Min(plugin.perfTypical, top) * tall;
            draw.AddLine(new Vector2(at.X, usual), new Vector2(at.X + size.X, usual), 0x80FFFFFFu);
            Key(0xFF50C878u, "this plugin", true);
            Key(0xFF585858u, "everything else", false);
            foreach(var (cause, say) in new[] { (PerfCause.Ours, "spike: ours"), (PerfCause.OurCompile, "our first use"), (PerfCause.Garbage, "garbage"), (PerfCause.OtherCompile, "other plugin's first use"), (PerfCause.Waiting, "waiting"), (PerfCause.Outside, "game / others") })
                Key(Colour(cause), say, false);
            ImGui.Separator();
            ImGui.TextDisabled(plugin.perfSpikes.Count == 0 ? "No spikes yet." : "The last spikes:");
            var now = plugin.clock.Elapsed.TotalSeconds;
            foreach(var f in plugin.perfSpikes.AsEnumerable().Reverse().Take(8)) {
                ImGui.PushStyleColor(ImGuiCol.Text, Colour(f.Cause));
                ImGui.TextUnformatted(FormattableString.Invariant($"{now - f.At,5:0} s ago  {f.Ms:0.0} ms (usual {f.Typical:0.0})  {PerfCauseSay(f.Cause)}"));
                ImGui.PopStyleColor();
                if(ImGui.IsItemHovered()) PluginTip.Text(PerfSpikeSay(f));
            }
            ImGui.Separator();
            if(!plugin.PerfRecording) {
                if(ImGui.Button("Guided test")) plugin.PerfStart(true);
                if(ImGui.IsItemHovered()) PluginTip.Text("Says on the screen what to do, part by part. About 3 minutes.");
                ImGui.SameLine();
                if(ImGui.Button("Record")) plugin.PerfStart(false);
            } else if(ImGui.Button("Stop and save")) plugin.PerfStop();
            ImGui.SameLine();
            if(ImGui.Button("Open folder"))
                try { Directory.CreateDirectory(plugin.PerfFolder); Process.Start(new ProcessStartInfo(plugin.PerfFolder) { UseShellExecute = true }); }
                catch(Exception ex) { plugin.perfNote = ex.Message; }
            if(plugin.perfNote.Length > 0) { ImGui.SameLine(); ImGui.TextDisabled(plugin.perfNote); }

            ref PerfFrameCost At(int i) => ref ring[(plugin.perfRingAt - count + i + PerfKept * 2) % PerfKept];
            void Key(uint colour, string say, bool first) {
                if(!first) ImGui.SameLine();
                var spot = ImGui.GetCursorScreenPos();
                var line = ImGui.GetTextLineHeight();
                ImGui.GetWindowDrawList().AddRectFilled(spot + new Vector2(0, line * 0.2f), spot + new Vector2(line * 0.6f, line * 0.8f), colour);
                ImGui.Dummy(new Vector2(line * 0.7f, line));
                ImGui.SameLine(0, 4 * scale);
                ImGui.TextDisabled(say);
            }
        }
    }
}
