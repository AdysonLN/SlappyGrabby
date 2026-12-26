using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// /slappy dps dev: the DPS tests, out of the settings - drips, floods, the stringy drip, a copy of you to aim at.
public sealed partial class Plugin {
    private DpsDevWindow dpsDevWindow = null!;

    internal sealed class DpsDevWindow : Window {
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
        public override void OnClose() => plugin.faces.Demo.Stop();

        public override void Draw() {
            var p = plugin;
            // (your face as posed now - by a posing tool - saved as an expression)
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Expression");
            ImGui.SameLine(110);
            ImGui.SetNextItemWidth(140);
            ImGui.InputText("##exprname", ref expressionName, 40);
            ImGui.SameLine();
            if(ImGui.Button("Capture my face##expr")) p.expressionCapture.Ask(expressionName);
            if(ImGui.IsItemHovered()) PluginTip.Text("Customize+ off; saved to the plugin folder's expressions");
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Style");
            ImGui.SameLine(110);
            ImGui.BeginDisabled(!p.config.Enabled || SelfLalafell);
            if(ImGui.Button("Prev##expr")) p.faces.Demo.Select(p.faces.Demo.Picked - 1);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220);
            var selected = p.faces.Demo.Picked;
            if(ImGui.Combo("##exprstyle", ref selected, ExprStyleNames, ExprStyleNames.Length)) p.faces.Demo.Select(selected);
            ImGui.SameLine();
            if(ImGui.Button("Next##expr")) p.faces.Demo.Select(p.faces.Demo.Picked + 1);
            ImGui.SetCursorPosX(110);
            if(ImGui.Button(p.faces.Demo.Cycling ? "Replay this##expr" : "Demo##expr")) p.faces.Demo.Select(p.faces.Demo.Picked);
            if(ImGui.IsItemHovered()) PluginTip.Text("Preview this style on yourself for 30 seconds.");
            ImGui.SameLine();
            if(ImGui.Button($"Play all {Previews.Value.Length}##expr")) p.faces.Demo.PlayAll();
            if(ImGui.IsItemHovered()) PluginTip.Text("Play each named expression once for six seconds.");
            ImGui.SameLine();
            ImGui.BeginDisabled(!p.faces.Demo.On);
            if(ImGui.Button("Stop##exprdemo")) p.faces.Demo.Stop();
            ImGui.EndDisabled();
            ImGui.EndDisabled();
            if(p.faces.Demo.On) {
                ImGui.SameLine();
                ImGui.TextDisabled($"{System.Math.Max(0, System.Math.Ceiling(p.faces.Demo.Left(clock.Elapsed.TotalSeconds)))}s left");
            }
            // (drips out of a spot - on your screen only)
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Drip");
            ImGui.SameLine(110);
            if(ImGui.Button("Pussy##driptest")) p.drips.DripTestStart(0);
            ImGui.SameLine();
            if(ImGui.Button("Anus##driptest")) p.drips.DripTestStart(1);
            ImGui.SameLine();
            var dripLoop = p.drips.DripLoop;
            if(UiToggle("Keep dripping##driptest", ref dripLoop)) p.drips.LoopDrips(dripLoop);
            if(p.drips.DripTestBusy) { ImGui.SameLine(); if(ImGui.Button("Stop##driptest")) p.drips.DripTestStop(); }
            // (a flood: pushed out of a hole)
            ImGui.BeginDisabled(p.ClimaxOn);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Flood");
            ImGui.SameLine(110);
            if(ImGui.Button("Pussy##flood") && !p.flood.FloodStart(0)) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
            ImGui.SameLine();
            if(ImGui.Button("Anus##flood") && !p.flood.FloodStart(1)) Say("[Slappy & Grabby] set up the anus's hole first (Configure Holes)");
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Extreme flood");
            ImGui.SameLine(110);
            if(ImGui.Button("Pussy##floodx") && !p.flood.FloodStart(0, true)) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
            ImGui.SameLine();
            if(ImGui.Button("Anus##floodx") && !p.flood.FloodStart(1, true)) Say("[Slappy & Grabby] set up the anus's hole first (Configure Holes)");
            ImGui.EndDisabled();
            // (the stringy drip)
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Stringy drip");
            ImGui.SameLine(110);
            if(ImGui.Button("Pussy##stringdrip")) p.strings.StringDripStart(0);
            ImGui.SameLine();
            if(ImGui.Button("Anus##stringdrip")) p.strings.StringDripStart(1);
            ImGui.SameLine();
            var stringLoop = p.strings.StringLoop;
            if(UiToggle("Keep going##stringdrip", ref stringLoop)) p.strings.LoopStrings(stringLoop);
            if(p.strings.StringDripOn) { ImGui.SameLine(); if(ImGui.Button("Stop##stringdrip")) p.strings.StringDripStop(); }
            // (the new fluids: squirting out of the pussy, milk out of both nipples)
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Squirt");
            ImGui.SameLine(110);
            if(ImGui.Button("Go##squirt") && !p.jets.StartJet(0, milk: false)) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
            ImGui.SameLine();
            var squirtLoop = p.jets.JetLoop(milk: false);
            if(UiToggle("Keep going##squirt", ref squirtLoop)) p.jets.LoopJet(milk: false, squirtLoop);
            ImGui.SameLine();
            if(ImGui.Button(p.fluidPick.Picking == 1 ? "Picking...##squirtpick" : "Pick spot##squirtpick")) p.fluidPick.PickFluid(1, p.EditingSettings);
            if(ImGui.IsItemHovered()) PluginTip.Show(null, "Defaults to the vaginal opening in Configure Holes.", ("Select origin on body", "LMB"));
            if(p.mainConfig.SquirtSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##squirtpick")) { p.mainConfig.SquirtSpotSet = false; p.Save(); } }
            FluidSliders("squirt", ref p.mainConfig.SquirtAim, ref p.mainConfig.SquirtAimSide, ref p.mainConfig.SquirtPower);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Lactate");
            ImGui.SameLine(110);
            if(ImGui.Button("Go##milk")) p.jets.StartJet(0, milk: true);
            ImGui.SameLine();
            var milkLoop = p.jets.JetLoop(milk: true);
            if(UiToggle("Keep going##milk", ref milkLoop)) p.jets.LoopJet(milk: true, milkLoop);
            ImGui.SameLine();
            if(ImGui.Button(p.fluidPick.Picking == 2 ? "Picking...##milkpick" : "Pick spot##milkpick")) p.fluidPick.PickFluid(2, p.EditingSettings);
            if(ImGui.IsItemHovered()) PluginTip.Show(null, "The same spot applies to both sides. Defaults to the breast tips.", ("Select a nipple", "LMB"));
            if(p.mainConfig.MilkSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##milkpick")) { p.mainConfig.MilkSpotSet = false; p.Save(); } }
            FluidSliders("milk", ref p.mainConfig.MilkAim, ref p.mainConfig.MilkAimSide, ref p.mainConfig.MilkPower);
            p.fluidPick.DrawFluidSpots(p.EditingSettings);
            if(p.jets.JetsBusy) { ImGui.SameLine(); if(ImGui.Button("Stop##fluids")) p.jets.FluidStop(); }
            ImGui.TextDisabled("Only on your screen.");
            // (a copy of you to aim at - standing, or lying on its back or front)
            ImGui.Separator();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Test copy");
            ImGui.SameLine(110);
            if(p.copyForTests.Address == 0) { if(ImGui.Button("Make a copy of me##cumclone")) p.copyForTests.Spawn(); }
            else {
                if(ImGui.Button("Put it here again##cumclone")) p.copyForTests.Place();
                ImGui.SameLine();
                if(ImGui.Button("Remove##cumclone")) p.copyForTests.Stop();
            }
            var (spot, distance, lying) = p.copyForTests.Spot;
            ImGui.SetNextItemWidth(220);
            if(ImGui.Combo("Lying##cumclone", ref lying, TestCopy.LyingOptions, TestCopy.LyingOptions.Length)) p.copyForTests.SetLying(lying);
            ImGui.SetNextItemWidth(220);
            if(ImGui.SliderFloat("How far##cumclone", ref distance, 0.3f, 2.5f, "%.1f m")) p.copyForTests.Place(spot, distance);
            ImGui.TextDisabled("Only on your screen. Shots land on it, and on you.");
        }
    }
}
