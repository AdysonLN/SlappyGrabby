using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// The DPS window: up for both of you whenever a DPS starts (and on /slappy dps) - who with, the sound, the jiggle, the
// dangling limbs. Its "DPS configurations" (top right): DPS itself, your spots, the test prop.
public sealed partial class Plugin {
    internal Window dpsWindow = null!, dpsConfigWindow = null!;
    private bool dpsWindowWasIn;

    // The DPS window: any shape you drag it to - wider or narrower, taller or shorter, each on its own - at Dalamud's own
    // size, as other windows are: nothing in it grows or shrinks. What's in it reflows instead: the spots wrap to fit, the
    // settings scroll in whatever height is left.
    private sealed class DpsWindow : Window {
        private readonly Plugin plugin;

        public DpsWindow(Plugin plugin) : base("DPS###GrabbySlappyDpsWindow", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) {
            this.plugin = plugin;
            Size = new Vector2(540, 640);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 120), MaximumSize = new Vector2(4000, 4000) };
        }

        public override void Draw() {
            var was = UiZoom;
            UiZoom = 1f;
            var size = ImGui.GetWindowSize();
            try {
                if(plugin.settingsWindow.DrawDpsWindow(ImGui.GetContentRegionAvail().X)) plugin.Save();
            } finally {
                UiZoom = was;
            }
            // (as tall as what's in it - every dropdown opened shown whole - up to most of the screen; past that the
            // settings scroll. Folded: just what's left. Its width's yours.)
            var want = plugin.config.DpsSettingsOpen && plugin.settingsWindow.dpsWantHeight > 0 ? plugin.settingsWindow.dpsWantHeight : ImGui.GetCursorPosY();
            var cap = MathF.Min(780 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale, ImGui.GetMainViewport().Size.Y * 0.85f);
            var fit = MathF.Min(MathF.Ceiling(want + ImGui.GetStyle().WindowPadding.Y), cap);
            if(MathF.Abs(fit - size.Y) > 0.5f) ImGui.SetWindowSize(new Vector2(size.X, fit));
        }
    }

    // Your spots' setup: at Dalamud's own size like the DPS window (nothing grows or shrinks), its dropdowns the same thin
    // violet bars; as big as what's open in it.
    private sealed class DpsConfigWindow : Window {
        private readonly Plugin plugin;

        public DpsConfigWindow(Plugin plugin) : base("Configure Holes###GrabbySlappyDpsConfig", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) {
            this.plugin = plugin;
            Size = new Vector2(420, 120);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(320, 60), MaximumSize = new Vector2(4000, 4000) };
        }

        public override void OnOpen() { plugin.optionsWindow.collapseSpots = true; }

        public override void Draw() {
            var was = UiZoom;
            UiZoom = 1f;
            var size = ImGui.GetWindowSize();
            var global = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
            // (its width's yours - its height follows what's open, up to most of the screen; past that it scrolls)
            var cap = MathF.Min(780 * global, ImGui.GetMainViewport().Size.Y * 0.85f);
            var want = 0f;
            SettingsWindow.DpsHeaderStyle(true);
            ImGui.PushItemWidth(MathF.Min(200 * global, ImGui.GetContentRegionAvail().X - 130 * global));
            try {
                if(ImGui.BeginChild("##spotsscroll", new Vector2(0, MathF.Max(ImGui.GetContentRegionAvail().Y, 20 * global)), false)) {
                    // (GPose: whose spots - yours or an actor's own, GPose only; presets of them loaded and saved either way)
                    plugin.FollowGposeTarget();
                    plugin.DrawGposeProfilePicker(global);
                    if(!SelfLalafell || Client.IsGPosing) { plugin.HolePresetsBar(global); ImGui.Spacing(); }
                    if(plugin.DrawDpsSettingsFor(c => plugin.optionsWindow.DpsConfig(c))) plugin.Save();
                    want = ImGui.GetCursorPosY();
                }
                ImGui.EndChild();
            } finally {
                ImGui.PopItemWidth();
                SettingsWindow.DpsHeaderStyle(false);
                UiZoom = was;
            }
            var fit = MathF.Min(MathF.Ceiling(ImGui.GetCursorStartPos().Y + want + ImGui.GetStyle().WindowPadding.Y), cap);
            if(MathF.Abs(fit - size.Y) > 0.5f) ImGui.SetWindowSize(new Vector2(size.X, fit));
        }
    }

    /// <summary>Every frame (after the DPS list's made): a DPS you're in just started - the window up.</summary>
    private void DpsWindowFollow(nint self) {
        var inIt = false;
        foreach(var (from, on, _, _) in dpsNow) if(from == self || on == self) { inIt = true; break; }
        if(inIt && !dpsWindowWasIn && config.DpsAutoOpen) dpsWindow.IsOpen = true;
        dpsWindowWasIn = inIt;
    }
}
