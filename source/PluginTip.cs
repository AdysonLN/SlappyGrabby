using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Keep the styling local to the tooltip, including tooltips opened from disabled controls.
internal static class PluginTip {
    private static void PushStyle() {
        var font = ImGui.GetFontSize();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(0.7f, 0.5f) * font);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, font * 0.4f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0.5f, 0.32f) * font);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.085f, 0.085f, 0.09f, 0.98f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(1f, 1f, 1f, 0.22f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.95f, 0.95f, 0.95f, 1f));
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, new Vector4(0.75f, 0.75f, 0.76f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Separator, new Vector4(1f, 1f, 1f, 0.16f));
    }

    private static void PopStyle() {
        ImGui.PopStyleColor(5);
        ImGui.PopStyleVar(4);
    }

    internal static void Begin() {
        PushStyle();
        ImGui.BeginTooltip();
    }

    internal static void End() {
        ImGui.EndTooltip();
        PopStyle();
    }

    internal static bool BeginPopup(string id, bool contextItem = false) {
        if(!contextItem && !ImGui.IsPopupOpen(id)) return false;
        PushStyle();
        if(contextItem ? ImGui.BeginPopupContextItem(id) : ImGui.BeginPopup(id)) return true;
        PopStyle();
        return false;
    }

    internal static void EndPopup() {
        ImGui.EndPopup();
        PopStyle();
    }

    private static void Body(string text) {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 24 * ImGui.GetFontSize());
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    internal static void Text(string text) {
        Begin();
        Body(text);
        End();
    }

    internal static void Action(string label, string key = "LMB") => Show(null, null, (label, key));

    internal static void Show(string? title, string? detail, params (string Label, string Key)[] actions) {
        ShowWithHint(title, detail, null, actions);
    }

    internal static void ShowWithHint(string? title, string? detail, string? hint, params (string Label, string Key)[] actions) {
        Begin();
        if(title != null) ImGui.TextUnformatted(title);
        if(!string.IsNullOrEmpty(detail)) {
            ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
            Body(detail);
            ImGui.PopStyleColor();
        }
        if(actions.Length > 0) {
            if(title != null || detail != null) ImGui.Separator();
            var font = ImGui.GetFontSize();
            var padding = new Vector2(0.34f, 0.14f) * font;
            var width = title == null ? 0f : ImGui.CalcTextSize(title).X;
            if(hint != null) width = MathF.Max(width, MathF.Min(24 * font, ImGui.CalcTextSize(hint).X));
            if(detail != null) width = MathF.Max(width, MathF.Min(24 * font, ImGui.CalcTextSize(detail).X));
            foreach(var (label, key) in actions)
                width = MathF.Max(width, ImGui.CalcTextSize(label).X + font + BadgeWidth(key, padding));
            var height = ImGui.GetTextLineHeight() + 2 * padding.Y;
            foreach(var (label, key) in actions) {
                var at = ImGui.GetCursorScreenPos();
                ImGui.Dummy(new Vector2(width, height));
                ImGui.GetWindowDrawList().AddText(at + new Vector2(0, padding.Y), ImGui.GetColorU32(ImGuiCol.Text), label);
                Badge(key, at + new Vector2(width - BadgeWidth(key, padding), 0), padding, height);
            }
        }
        if(hint != null) {
            ImGui.Separator();
            ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
            Body(hint);
            ImGui.PopStyleColor();
        }
        End();
    }

    internal static float BadgeWidth(string key, Vector2 padding) => ImGui.CalcTextSize(key).X + 2 * padding.X;

    internal static void BadgeBack(ImDrawListPtr draw, Vector2 min, Vector2 max, float rounding, bool active, float alpha) =>
        draw.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(1, 1, 1, (active ? .22f : .09f) * alpha)), rounding);

    internal static void Badge(string key, Vector2 at, Vector2 padding, float height, bool active = false) {
        var draw = ImGui.GetWindowDrawList();
        var size = new Vector2(BadgeWidth(key, padding), height);
        BadgeBack(draw, at, at + size, padding.X, active, 1);
        draw.AddText(at + padding, ImGui.GetColorU32(ImGuiCol.Text), key);
    }
}
