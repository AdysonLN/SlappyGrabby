using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

/// <summary>Draws aim angle, power, and clear-spot controls for squirt and milk fluids in the DPS dev window.</summary>
internal sealed class DpsDevFluids(Settings mainConfig, Action save) {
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
        if(ImGui.IsItemDeactivatedAfterEdit() || changed && !ImGui.IsAnyItemActive()) save();
    }

    internal void Squirt() {
        if(mainConfig.SquirtSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##squirtpick")) { mainConfig.SquirtSpotSet = false; save(); } }
        FluidSliders("squirt", ref mainConfig.SquirtAim, ref mainConfig.SquirtAimSide, ref mainConfig.SquirtPower);
    }

    internal void Milk() {
        if(mainConfig.MilkSpotSet) { ImGui.SameLine(); if(ImGui.Button("Clear##milkpick")) { mainConfig.MilkSpotSet = false; save(); } }
        FluidSliders("milk", ref mainConfig.MilkAim, ref mainConfig.MilkAimSide, ref mainConfig.MilkPower);
    }
}

// /slappy dps dev: the DPS tests, out of the settings - drips, floods, the stringy drip, a copy of you to aim at.
internal sealed class DpsDevWindow(ActorSettings actorSettings, Faces faces, ExpressionCapture expressionCapture, Drips drips, Flood flood,
    Strings strings, Jets jets, FluidPick fluidPick, TestCopy copyForTests, Func<bool> climaxOn, Action save)
    : Window("DPS dev###GrabbySlappyDpsDev", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize) {
    private readonly DpsDevFluids fluids = new(actorSettings.Yours(), save);
    private string expressionName = "ahegao";
    public override void OnClose() => faces.Demo.Stop();

    public override void Draw() {
        // (your face as posed now - by a posing tool - saved as an expression)
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Expression");
        ImGui.SameLine(110);
        ImGui.SetNextItemWidth(140);
        ImGui.InputText("##exprname", ref expressionName, 40);
        ImGui.SameLine();
        if(ImGui.Button("Capture my face##expr")) expressionCapture.Ask(expressionName);
        if(ImGui.IsItemHovered()) PluginTip.Text("Customize+ off; saved to the plugin folder's expressions");
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Style");
        ImGui.SameLine(110);
        ImGui.BeginDisabled(!actorSettings.Yours().Enabled || SelfLalafell);
        if(ImGui.Button("Prev##expr")) faces.Demo.Select(faces.Demo.Picked - 1);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220);
        var selected = faces.Demo.Picked;
        if(ImGui.Combo("##exprstyle", ref selected, ExprStyleNames, ExprStyleNames.Length)) faces.Demo.Select(selected);
        ImGui.SameLine();
        if(ImGui.Button("Next##expr")) faces.Demo.Select(faces.Demo.Picked + 1);
        ImGui.SetCursorPosX(110);
        if(ImGui.Button(faces.Demo.Cycling ? "Replay this##expr" : "Demo##expr")) faces.Demo.Select(faces.Demo.Picked);
        if(ImGui.IsItemHovered()) PluginTip.Text("Preview this style on yourself for 30 seconds.");
        ImGui.SameLine();
        if(ImGui.Button($"Play all {Previews.Value.Length}##expr")) faces.Demo.PlayAll();
        if(ImGui.IsItemHovered()) PluginTip.Text("Play each named expression once for six seconds.");
        ImGui.SameLine();
        ImGui.BeginDisabled(!faces.Demo.On);
        if(ImGui.Button("Stop##exprdemo")) faces.Demo.Stop();
        ImGui.EndDisabled();
        ImGui.EndDisabled();
        if(faces.Demo.On) {
            ImGui.SameLine();
            ImGui.TextDisabled($"{System.Math.Max(0, System.Math.Ceiling(faces.Demo.Left(clock.Elapsed.TotalSeconds)))}s left");
        }
        // (drips out of a spot - on your screen only)
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Drip");
        ImGui.SameLine(110);
        if(ImGui.Button("Pussy##driptest")) drips.DripTestStart(0);
        ImGui.SameLine();
        if(ImGui.Button("Anus##driptest")) drips.DripTestStart(1);
        ImGui.SameLine();
        var dripLoop = drips.DripLoop;
        if(UiToggle("Keep dripping##driptest", ref dripLoop)) drips.LoopDrips(dripLoop);
        if(drips.DripTestBusy) { ImGui.SameLine(); if(ImGui.Button("Stop##driptest")) drips.DripTestStop(); }
        // (a flood: pushed out of a hole)
        ImGui.BeginDisabled(climaxOn());
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Flood");
        ImGui.SameLine(110);
        if(ImGui.Button("Pussy##flood") && !flood.FloodStart(0)) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
        ImGui.SameLine();
        if(ImGui.Button("Anus##flood") && !flood.FloodStart(1)) Say("[Slappy & Grabby] set up the anus's hole first (Configure Holes)");
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Extreme flood");
        ImGui.SameLine(110);
        if(ImGui.Button("Pussy##floodx") && !flood.FloodStart(0, true)) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
        ImGui.SameLine();
        if(ImGui.Button("Anus##floodx") && !flood.FloodStart(1, true)) Say("[Slappy & Grabby] set up the anus's hole first (Configure Holes)");
        ImGui.EndDisabled();
        // (the stringy drip)
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Stringy drip");
        ImGui.SameLine(110);
        if(ImGui.Button("Pussy##stringdrip")) strings.StringDripStart(0);
        ImGui.SameLine();
        if(ImGui.Button("Anus##stringdrip")) strings.StringDripStart(1);
        ImGui.SameLine();
        var stringLoop = strings.StringLoop;
        if(UiToggle("Keep going##stringdrip", ref stringLoop)) strings.LoopStrings(stringLoop);
        if(strings.StringDripOn) { ImGui.SameLine(); if(ImGui.Button("Stop##stringdrip")) strings.StringDripStop(); }
        // (the new fluids: squirting out of the pussy, milk out of both nipples)
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Squirt");
        ImGui.SameLine(110);
        if(ImGui.Button("Go##squirt") && !jets.StartJet(0, milk: false)) Say("[Slappy & Grabby] set up the pussy's hole first (Configure Holes)");
        ImGui.SameLine();
        var squirtLoop = jets.JetLoop(milk: false);
        if(UiToggle("Keep going##squirt", ref squirtLoop)) jets.LoopJet(milk: false, squirtLoop);
        ImGui.SameLine();
        if(ImGui.Button(fluidPick.Picking == 1 ? "Picking...##squirtpick" : "Pick spot##squirtpick")) fluidPick.PickFluid(1, actorSettings.Editing);
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Defaults to the vaginal opening in Configure Holes.", ("Select origin on body", "LMB"));
        fluids.Squirt();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Lactate");
        ImGui.SameLine(110);
        if(ImGui.Button("Go##milk")) jets.StartJet(0, milk: true);
        ImGui.SameLine();
        var milkLoop = jets.JetLoop(milk: true);
        if(UiToggle("Keep going##milk", ref milkLoop)) jets.LoopJet(milk: true, milkLoop);
        ImGui.SameLine();
        if(ImGui.Button(fluidPick.Picking == 2 ? "Picking...##milkpick" : "Pick spot##milkpick")) fluidPick.PickFluid(2, actorSettings.Editing);
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "The same spot applies to both sides. Defaults to the breast tips.", ("Select a nipple", "LMB"));
        fluids.Milk();
        fluidPick.DrawFluidSpots(actorSettings.Editing);
        if(jets.JetsBusy) { ImGui.SameLine(); if(ImGui.Button("Stop##fluids")) jets.FluidStop(); }
        ImGui.TextDisabled("Only on your screen.");
        // (a copy of you to aim at - standing, or lying on its back or front)
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Test copy");
        ImGui.SameLine(110);
        if(copyForTests.Address == 0) { if(ImGui.Button("Make a copy of me##cumclone")) copyForTests.Spawn(); }
        else {
            if(ImGui.Button("Put it here again##cumclone")) copyForTests.Place();
            ImGui.SameLine();
            if(ImGui.Button("Remove##cumclone")) copyForTests.Stop();
        }
        var (spot, distance, lying) = copyForTests.Spot;
        ImGui.SetNextItemWidth(220);
        if(ImGui.Combo("Lying##cumclone", ref lying, TestCopy.LyingOptions, TestCopy.LyingOptions.Length)) copyForTests.SetLying(lying);
        ImGui.SetNextItemWidth(220);
        if(ImGui.SliderFloat("How far##cumclone", ref distance, 0.3f, 2.5f, "%.1f m")) copyForTests.Place(spot, distance);
        ImGui.TextDisabled("Only on your screen. Shots land on it, and on you.");
    }
}
