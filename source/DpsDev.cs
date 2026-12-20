using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// /slappy dps dev: the DPS tests, out of the settings - drips, floods, the stringy drip, a copy of you to aim at.
public sealed partial class Plugin {
    private DpsDevWindow dpsDevWindow = null!;

    private sealed class DpsDevWindow : Window {
        private readonly Plugin plugin;

        public DpsDevWindow(Plugin plugin) : base("DPS dev###GrabbySlappyDpsDev", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize) {
            this.plugin = plugin;
        }

        /// <summary>A fluid's aim (up / down) and power - under its row.</summary>
        private void FluidSliders(string id, ref float aim, ref float side, ref float power) {
            ImGui.SetCursorPosX(110);
            ImGui.SetNextItemWidth(110);
            var changed = ImGui.SliderFloat($"Up / down##{id}aim", ref aim, -60f, 60f, "%.0f\u00b0");
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { aim = 0f; changed = true; }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(110);
            changed |= ImGui.SliderFloat($"Left / right##{id}side", ref side, -60f, 60f, "%.0f\u00b0");
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { side = 0f; changed = true; }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(120);
            changed |= ImGui.SliderFloat($"Power##{id}power", ref power, 0.3f, 2.5f, "%.2f");
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { power = 1f; changed = true; }
            if(ImGui.IsItemDeactivatedAfterEdit() || changed && !ImGui.IsAnyItemActive()) plugin.Save();
        }

        private string expressionName = "ahegao";
        public override void OnClose() => plugin.exprDemoAsk = -1;

        public override void Draw() {
            var p = plugin;
            // (your face as posed now - by a posing tool - saved as an expression)
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Expression");
            ImGui.SameLine(110);
            ImGui.SetNextItemWidth(140);
            ImGui.InputText("##exprname", ref expressionName, 40);
            ImGui.SameLine();
            if(ImGui.Button("Capture my face##expr")) p.ExpressionCapture(expressionName);
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("Customize+ off; saved to the plugin folder's expressions");
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Style");
            ImGui.SameLine(110);
            ImGui.BeginDisabled(!p.config.Enabled || SelfLalafell);
            if(ImGui.Button("Prev##expr")) p.SelectExpression(p.exprStyleIndex - 1);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220);
            var selected = p.exprStyleIndex;
            if(ImGui.Combo("##exprstyle", ref selected, ExprStyleNames, ExprStyleNames.Length)) p.SelectExpression(selected);
            ImGui.SameLine();
            if(ImGui.Button("Next##expr")) p.SelectExpression(p.exprStyleIndex + 1);
            ImGui.SetCursorPosX(110);
            if(ImGui.Button(p.exprCycling ? "Replay this##expr" : "Demo##expr")) p.SelectExpression(p.exprStyleIndex);
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("Preview this style on yourself for 30 seconds.");
            ImGui.SameLine();
            if(ImGui.Button($"Play all {Previews.Value.Length}##expr")) p.exprDemoAsk = 2;
            if(ImGui.IsItemHovered()) ImGui.SetTooltip("Play each named expression once for six seconds.");
            ImGui.SameLine();
            ImGui.BeginDisabled(!p.ExpressionDemoOn);
            if(ImGui.Button("Stop##exprdemo")) p.exprDemoAsk = -1;
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            if(p.ExpressionDemoOn) {
                ImGui.SameLine();
                ImGui.TextDisabled($"{System.Math.Max(0, System.Math.Ceiling(p.exprDemoUntil - p.clock.Elapsed.TotalSeconds))}s left");
            }
            // (drips out of a spot - on your screen only)
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Drip");
            ImGui.SameLine(110);
            if(ImGui.Button("Pussy##driptest")) p.DripTestStart(0);
            ImGui.SameLine();
            if(ImGui.Button("Anus##driptest")) p.DripTestStart(1);
            ImGui.SameLine();
            ImGui.Checkbox("Keep dripping##driptest", ref p.dripLoop);
            if(p.DripTestBusy) { ImGui.SameLine(); if(ImGui.Button("Stop##driptest")) p.DripTestStop(); }
            // (a flood: pushed out of a hole)
            ImGui.BeginDisabled(p.ClimaxOn);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Flood");
            ImGui.SameLine(110);
            if(ImGui.Button("Pussy##flood") && !p.FloodStart(0)) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
            ImGui.SameLine();
            if(ImGui.Button("Anus##flood") && !p.FloodStart(1)) Say("[Slappy & Grabby] set up the anus's hole first (Configure Holes)");
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Extreme flood");
            ImGui.SameLine(110);
            if(ImGui.Button("Pussy##floodx") && !p.FloodStart(0, true)) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
            ImGui.SameLine();
            if(ImGui.Button("Anus##floodx") && !p.FloodStart(1, true)) Say("[Slappy & Grabby] set up the anus's hole first (Configure Holes)");
            ImGui.EndDisabled();
            // (the stringy drip)
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Stringy drip");
            ImGui.SameLine(110);
            if(ImGui.Button("Pussy##stringdrip")) p.StringDripStart(0);
            ImGui.SameLine();
            if(ImGui.Button("Anus##stringdrip")) p.StringDripStart(1);
            ImGui.SameLine();
            ImGui.Checkbox("Keep going##stringdrip", ref p.stringLoop);
            if(p.StringDripOn) { ImGui.SameLine(); if(ImGui.Button("Stop##stringdrip")) p.StringDripStop(); }
            // (the new fluids: squirting out of the pussy, milk out of both nipples)
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Squirt");
            ImGui.SameLine(110);
            if(ImGui.Button("Go##squirt") && !p.SquirtStart()) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
            ImGui.SameLine();
            ImGui.Checkbox("Keep going##squirt", ref p.squirtLoop);
            ImGui.SameLine();
            if(ImGui.Button(p.fluidPicking == 1 ? "Picking...##squirtpick" : "Pick spot##squirtpick")) p.fluidPicking = p.fluidPicking == 1 ? 0 : 1;
            if(ImGui.IsItemHovered()) PluginTip.Show(null, "Defaults to the vaginal opening in Configure Holes.", ("Select origin on body", "LMB"));
            if(p.mainConfig.SquirtSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##squirtpick")) { p.mainConfig.SquirtSpotSet = false; p.Save(); } }
            FluidSliders("squirt", ref p.mainConfig.SquirtAim, ref p.mainConfig.SquirtAimSide, ref p.mainConfig.SquirtPower);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Lactate");
            ImGui.SameLine(110);
            if(ImGui.Button("Go##milk")) p.MilkStart();
            ImGui.SameLine();
            ImGui.Checkbox("Keep going##milk", ref p.milkLoop);
            ImGui.SameLine();
            if(ImGui.Button(p.fluidPicking == 2 ? "Picking...##milkpick" : "Pick spot##milkpick")) p.fluidPicking = p.fluidPicking == 2 ? 0 : 2;
            if(ImGui.IsItemHovered()) PluginTip.Show(null, "The same spot applies to both sides. Defaults to the breast tips.", ("Select a nipple", "LMB"));
            if(p.mainConfig.MilkSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##milkpick")) { p.mainConfig.MilkSpotSet = false; p.Save(); } }
            FluidSliders("milk", ref p.mainConfig.MilkAim, ref p.mainConfig.MilkAimSide, ref p.mainConfig.MilkPower);
            p.DrawFluidSpots();
            if(p.SquirtBusy || p.MilkBusy) { ImGui.SameLine(); if(ImGui.Button("Stop##fluids")) p.FluidStop(); }
            ImGui.TextDisabled("Only on your screen.");
            // (a copy of you to aim at - standing, or lying on its back or front)
            ImGui.Separator();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Test copy");
            ImGui.SameLine(110);
            if(p.testClone == 0) { if(ImGui.Button("Make a copy of me##cumclone")) p.SpawnTestClone(); }
            else {
                if(ImGui.Button("Put it here again##cumclone")) p.PlaceTestClone();
                ImGui.SameLine();
                if(ImGui.Button("Remove##cumclone")) p.RemoveTestClone();
            }
            ImGui.SetNextItemWidth(220);
            ImGui.Combo("Lying##cumclone", ref p.TestCloneLying, TestCloneLyings, TestCloneLyings.Length);
            ImGui.SetNextItemWidth(220);
            if(ImGui.SliderFloat("How far##cumclone", ref p.TestCloneDistance, 0.3f, 2.5f, "%.1f m")) p.PlaceTestClone();
            ImGui.TextDisabled("Only on your screen. Shots land on it, and on you.");
        }
    }
}
