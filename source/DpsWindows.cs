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

        public DpsWindow(Plugin plugin) : base("DPS###GrabbySlappyDpsWindow", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) {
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
            plugin.DrawAlignDrawer(ImGui.GetWindowPos(), ImGui.GetWindowSize());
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

        // (the see-through's only while this window's up)
        public override void OnClose() => plugin.HoleSeeThroughOff();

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
                    // (one row: how see-through the character whose spots these are is drawn - on the right, the test toy, as
                    // the DPS window's)
                    {
                        var pillHeight = ImGui.GetFrameHeight();
                        var toyLabel = "Test Toy";
                        var toySize = new Vector2(ImGui.CalcTextSize(toyLabel).X + 22 * global, pillHeight);
                        var rowAt = ImGui.GetCursorScreenPos();
                        var full = ImGui.GetContentRegionAvail().X;
                        ImGui.TextUnformatted("See-through");
                        ImGui.SameLine();
                        ImGui.SetNextItemWidth(MathF.Max(60 * global, full - ImGui.GetCursorPosX() - toySize.X - 12 * global));
                        var percent = (1f - plugin.holeSeeThrough) * 100f;
                        if(ImGui.SliderFloat("##holeseethrough", ref percent, 0f, 85f, "%.0f%%")) plugin.holeSeeThrough = 1f - Math.Clamp(percent, 0f, 85f) / 100f;
                        if(ImGui.IsItemHovered()) ImGui.SetTooltip("Your character drawn see-through to place the spots - on your screen only, while this window's open");
                        if(!SelfLalafell || Client.IsGPosing) {   // (as the presets: no DPS for a Lalafell outside GPose)
                            ImGui.SetCursorScreenPos(new Vector2(rowAt.X + full - toySize.X, rowAt.Y));
                            var toyOn = plugin.dpsPropOn;
                            if(toyOn ? SettingsWindow.DpsHazardPill("holetoy", toyLabel, toySize) : SettingsWindow.DpsPill("holetoy", toyLabel, toySize, SettingsWindow.DpsPinkLit, true)) plugin.dpsPropOn = !toyOn;
                            if(ImGui.IsItemHovered()) ImGui.SetTooltip(toyOn ? "Put the test toy away" : "A pink toy of your own, on your screen only, going in and out by itself - you react to it as to a pair's");
                        }
                        ImGui.SetCursorScreenPos(new Vector2(rowAt.X, rowAt.Y + pillHeight + ImGui.GetStyle().ItemSpacing.Y));
                    }
                    plugin.HoleSeeThroughApply();
                    plugin.DrawGposeProfilePicker(global);
                    // (the test toy out: its settings the same dropdown as the DPS window's - the same settings, both at once)
                    if(plugin.dpsPropOn && (!SelfLalafell || Client.IsGPosing) && SettingsWindow.DpsHazardHeader("Test Toy###holetoysettings")) {
                        ImGui.Indent();
                        if(plugin.optionsWindow.DpsToySettings(plugin.config)) plugin.Save();   // (as the DPS window: yours)
                        ImGui.Unindent();
                    }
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

    // Configure Holes' see-through: the character whose spots are being set (you - in GPose, the actor picked) drawn faded,
    // only here (the game's own fade of the model: nothing sent) and only while the window's open
    internal float holeSeeThrough = 0.7f;   // (how solid: 1 not faded at all - 30% see-through to start with)
    private nint holeSeeThroughOn;        // (who's faded now - 0: no one)

    /// <summary>(Configure Holes, every frame it's drawn) the one whose spots these are faded as the slider says - whoever
    /// was before, solid again.</summary>
    internal unsafe void HoleSeeThroughApply() {
        var who = Client.IsGPosing && gposeEditing != 0 ? gposeEditing : SelfActor()?.Address ?? 0;
        if(holeSeeThroughOn != 0 && holeSeeThroughOn != who) HoleSeeThroughOff();
        if(who == 0 || !ObjectAlive(who)) return;
        if(holeSeeThrough >= 0.999f) { if(holeSeeThroughOn == who) HoleSeeThroughOff(); return; }
        // (the character's own fade - the game draws its model from it every frame, so the model's own was put straight back)
        var chara = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who;
        if(MathF.Abs(chara->Alpha - holeSeeThrough) > 0.005f) chara->Alpha = holeSeeThrough;
        holeSeeThroughOn = who;
    }

    /// <summary>The see-through let go: whoever it faded, solid again (the window closed, or someone else picked).</summary>
    internal unsafe void HoleSeeThroughOff() {
        var who = holeSeeThroughOn;
        holeSeeThroughOn = 0;
        if(who == 0 || !ObjectAlive(who)) return;
        ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)who)->Alpha = 1f;
    }

    private float alignDrawerShown;   // (how far out the drawer is: 0 in - 1 out)

    /// <summary>(The DPS window, auto align on) the drawer at its left: an arrow tab that slides it out - your nudge on
    /// the line-up's offset, moved and turned. Out by itself when a line-up's done; in again by the arrow.</summary>
    internal void DrawAlignDrawer(Vector2 windowAt, Vector2 windowSize) {
        if(!mainConfig.AutoAlign || Client.IsGPosing) { alignDrawerShown = 0f; return; }
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        alignDrawerShown = Math.Clamp(alignDrawerShown + (alignDrawerOpen ? dt : -dt) / 0.18f, 0f, 1f);
        var t = alignDrawerShown * alignDrawerShown * (3f - 2f * alignDrawerShown);   // (eased in and out)
        var tab = 16f * scale;
        var panel = 250f * scale;
        var height = 214f * scale;
        var width = tab + panel * t;
        var top = windowAt.Y + MathF.Min(28f * scale, MathF.Max(0f, windowSize.Y - height));
        ImGui.SetNextWindowPos(new Vector2(windowAt.X - width, top), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
        var shown = ImGui.Begin("##dpsaligndrawer", flags);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
        if(!shown) { ImGui.End(); return; }
        var draw = ImGui.GetWindowDrawList();
        var at = ImGui.GetWindowPos();
        var rounding = 8f * scale;
        // the panel: sliding out from behind the DPS window
        if(t > 0.01f) {
            var panelAt = at;
            draw.AddRectFilled(panelAt, panelAt + new Vector2(panel * t, height), ImGui.GetColorU32(new Vector4(0.10f, 0.10f, 0.11f, 0.96f)), rounding, ImDrawFlags.RoundCornersLeft);
            var x = 10f * scale - panel * (1f - t);
            ImGui.SetCursorPos(new Vector2(x, 8f * scale));
            ImGui.BeginGroup();
            ImGui.TextUnformatted("Align nudge");
            ImGui.SameLine();
            ImGui.TextDisabled("(on top of auto align)");
            var ready = AlignNudgeReady;
            ImGui.BeginDisabled(!ready);
            var changed = false;
            var by = alignNudge;
            var turn = alignNudgeTurn;
            var sliderWidth = panel - 104f * scale;
            void Row(string label, string id, ref float value, float reach, string format) {
                ImGui.SetCursorPosX(x);
                ImGui.SetNextItemWidth(sliderWidth);
                changed |= ImGui.SliderFloat($"{label}##{id}", ref value, -reach, reach, format);
            }
            Row("Left / right", "alignx", ref by.X, 30f, "%.1f cm");
            Row("Down / up", "aligny", ref by.Y, 30f, "%.1f cm");
            Row("Back / forward", "alignz", ref by.Z, 30f, "%.1f cm");
            Row("Turn", "alignturn", ref turn, 45f, "%.1f deg");
            ImGui.SetCursorPosX(x);
            if(ImGui.Button("Reset##alignnudge")) { by = Vector3.Zero; turn = 0f; changed = true; }
            ImGui.EndDisabled();
            if(!ready) { ImGui.SetCursorPosX(x); ImGui.TextDisabled("Line up with someone first."); }
            ImGui.EndGroup();
            if(changed && ready) {
                alignNudge = by;
                alignNudgeTurn = turn;
                AlignNudgeApply();
            }
        }
        // the tab: the arrow, at the DPS window's edge - out it points out, in it points in
        var tabAt = at + new Vector2(width - tab, height * 0.5f - 28f * scale);
        var tabSize = new Vector2(tab, 56f * scale);
        ImGui.SetCursorScreenPos(tabAt);
        if(ImGui.InvisibleButton("##aligndrawertab", tabSize)) alignDrawerOpen = !alignDrawerOpen;
        var hovered = ImGui.IsItemHovered();
        draw.AddRectFilled(tabAt, tabAt + tabSize, ImGui.GetColorU32(hovered ? new Vector4(0.30f, 0.30f, 0.33f, 1f) : new Vector4(0.18f, 0.18f, 0.20f, 0.96f)), rounding, ImDrawFlags.RoundCornersLeft);
        SettingsWindow.IconText(draw, tabAt + tabSize / 2, alignDrawerOpen ? Dalamud.Interface.FontAwesomeIcon.ChevronRight : Dalamud.Interface.FontAwesomeIcon.ChevronLeft, new Vector4(1f, 1f, 1f, 0.9f), 0.8f);
        if(hovered) ImGui.SetTooltip(alignDrawerOpen ? "Put the align nudge away" : "Align nudge: move or turn yourself a little on top of auto align");
        ImGui.End();
    }

    /// <summary>Every frame (after the DPS list's made): a DPS you're in just started - the window up.</summary>
    private void DpsWindowFollow(nint self) {
        var inIt = false;
        foreach(var (from, on, _, _) in dpsNow) if(from == self || on == self) { inIt = true; break; }
        if(inIt && !dpsWindowWasIn && config.DpsAutoOpen) dpsWindow.IsOpen = true;
        dpsWindowWasIn = inIt;
    }
}
