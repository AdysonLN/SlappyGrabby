using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

/// <summary>Handles position resets and local zoom feedback for mini-game panels.</summary>
internal static class GameWindowTools {
    private static int wheelFrame = -1;
    private static string? active;
    private static string percent = "";
    private static double started;

    internal static float Scale(Dictionary<string, Vector3>? views, string id) =>
        views != null && views.TryGetValue(id, out var v) && float.IsFinite(v.Z) && v.Z > 0 ? Math.Clamp(v.Z, .6f, 3f) : 1;

    internal static bool Reset(Dictionary<string, Vector3>? views, string id) {
        if(views == null || !views.TryGetValue(id, out var v)) return false;
        views[id] = new(-1, -1, v.Z);
        return true;
    }

    internal static bool ResetButton() {
        if(!Look.ToolButton("Reset position", FontAwesomeIcon.Redo, 12 * ImGui.GetFontSize(), Look.PanelAccent)) return false;
        ImGui.CloseCurrentPopup();
        return true;
    }

    internal static bool ResetMenu(string id, bool open) => ResetMenu(id, open, out _, false);

    internal static bool ResetMenu(string id, bool open, out bool options, bool table = true) {
        options = false;
        var popup = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        if(!open && !popup) return false;
        ImGui.PushID(id);
        try {
            if(open && !popup) ImGui.OpenPopup("##position");
            if(!PluginTip.BeginPopup("##position")) return false;
            try {
                if(ResetButton()) return true;
                if(table && Look.ToolButton("Table options", FontAwesomeIcon.Cog, 12 * ImGui.GetFontSize(), Look.PanelAccent)) {
                    options = true;
                    ImGui.CloseCurrentPopup();
                }
                return false;
            } finally { PluginTip.EndPopup(); }
        } finally { ImGui.PopID(); }
    }

    internal static bool Zoom(Dictionary<string, Vector3> views, string id, Vector2 min, Vector2 max,
        float scale, bool hover, Vector2 natural = default, bool window = false) {
        var changed = false;
        var io = ImGui.GetIO();
        if(hover && io.KeyCtrl && io.MouseWheel != 0 && wheelFrame != ImGui.GetFrameCount() &&
            (window || !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow)) &&
            !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)) {
            // Overlapping HUDs share the same mouse input. Only the first gets this tick.
            wheelFrame = ImGui.GetFrameCount();
            ImGui.SetNextFrameWantCaptureMouse(true);
            if(natural == default) natural = (max - min) / scale;
            var room = GameRoom.Now.Size / Vector2.Max(natural, Vector2.One);
            var limit = Math.Clamp(MathF.Min(room.X, room.Y), .6f, 3f);
            changed = ZoomDrag.Wheel(ref scale, .6f, limit, true);
            if(changed) {
                var previous = views.TryGetValue(id, out var v) ? v : new Vector3(-1, -1, 1);
                views[id] = previous with { Z = scale };
                active = id;
                started = ImGui.GetTime();
                percent = $"{MathF.Round(scale * 100)}%";
            }
        }
        if(active == id) Notice((min + max) / 2);
        return changed;
    }

    private static void Notice(Vector2 center) {
        var age = (float)(ImGui.GetTime() - started);
        if(age >= 1.1f) { active = null; return; }
        var alpha = Math.Clamp((1.1f - age) / .3f, 0, 1);
        var unit = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        center.Y -= 5 * unit * MathF.Min(1, age / .14f);
        var draw = ImGui.GetForegroundDrawList();
        var half = new Vector2(38, 17) * unit;
        GamePanels.Panel(draw, center - half, half * 2, unit, alpha);
        GamePanels.Text(draw, percent, center, 18 * unit, GamePanels.White, alpha);
    }
}
