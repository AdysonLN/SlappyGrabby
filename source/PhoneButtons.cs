using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

/// <summary>What the phone's bars and lists are made of, drawn alike on all of them. Used by name alone (Globals.cs).</summary>
internal static class PhoneButtons {
    internal static bool PhoneButton(string label, Vector2 size, bool selected = false) {
        if(selected) {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.43f, .29f, .68f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.54f, .4f, .8f, 1));
        }
        var pressed = ImGui.Button(label, size);
        if(selected) ImGui.PopStyleColor(2);
        return pressed;
    }

    internal static bool PhoneIcon(FontAwesomeIcon icon, string id, float size, bool active = false) {
        SharpFonts.PushIcon();
        var pressed = PhoneButton(icon.ToIconString() + "##phone" + id, new Vector2(size), active);
        ImGui.PopFont();
        return pressed;
    }

    /// <summary>A button with a small picture left of its name: drawn round a point, this big.</summary>
    internal static bool PhoneLabelled(string id, string label, Vector2 size, bool selected, Action<ImDrawListPtr, Vector2, float> picture) {
        var pressed = PhoneButton("##phone" + id, size, selected);
        var at = ImGui.GetItemRectMin();
        var em = ImGui.GetFontSize();
        var gap = .35f * em;
        var text = ImGui.CalcTextSize(label);
        var x = at.X + (size.X - em - gap - text.X) / 2;
        var middle = at.Y + size.Y / 2;
        var draw = ImGui.GetWindowDrawList();
        picture(draw, new Vector2(x + em / 2, middle), em);
        draw.AddText(new Vector2(MathF.Round(x + em + gap), MathF.Round(middle - text.Y / 2)), ImGui.GetColorU32(ImGuiCol.Text), label);
        return pressed;
    }

    internal static Action<ImDrawListPtr, Vector2, float> PhonePicture(FontAwesomeIcon icon) => (draw, centre, em) => {
        SharpFonts.PushIcon();
        var glyph = icon.ToIconString();
        draw.AddText(centre - ImGui.CalcTextSize(glyph) / 2, ImGui.GetColorU32(ImGuiCol.Text), glyph);
        ImGui.PopFont();
    };

    /// <summary>Noughts and crosses' lines.</summary>
    internal static void GridPicture(ImDrawListPtr draw, Vector2 centre, float em) {
        var colour = ImGui.GetColorU32(ImGuiCol.Text);
        var half = .46f * em;
        var third = half / 3;
        for(var side = -1; side <= 1; side += 2) {
            draw.AddLine(centre + new Vector2(side * third, -half), centre + new Vector2(side * third, half), colour, 1.4f * UiScale);
            draw.AddLine(centre + new Vector2(-half, side * third), centre + new Vector2(half, side * third), colour, 1.4f * UiScale);
        }
    }

    internal static float PhoneZoomTall(float pad, float height) => MathF.Ceiling(height * .62f) + MathF.Ceiling(ImGui.GetFontSize() * .82f) + pad * 1.2f + 3 * UiScale;
}
