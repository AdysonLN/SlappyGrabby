using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static GrabbySlappy.NoteStyle;

namespace GrabbySlappy;

// The buttons on and over the phone's bar for the shot's shape, its text, the torch and the shutter.
internal sealed partial class PhoneToolbar {
    /// <summary>The shapes to pick from: each drawn as it is, its name under it.</summary>
    private void PhoneShapeButton(Vector2 size) {
        if(PhoneLabelled("shape", PhoneShape.All[phoneShape.Now].Name, size, phoneShape.Now != PhoneShape.Usual, ShapePicture)) ImGui.OpenPopup("##phoneshapes");
        if(ImGui.IsItemHovered()) PluginTip.Text("Aspect ratio");
        if(!PluginTip.BeginPopup("##phoneshapes")) return;
        var scale = UiScale;
        var line = ImGui.GetTextLineHeight();
        var box = 26 * scale;
        var tile = new Vector2(MathF.Max(46 * scale, ImGui.CalcTextSize("16:9").X + 14 * scale), box + line + 18 * scale);
        const int across = 5;
        for(var i = 0; i < PhoneShape.All.Length; i++) {
            var (name, aspect) = PhoneShape.All[i];
            if(aspect == 0) aspect = Math.Clamp(phoneShape.Screen, .3f, 4);
            if(i % across != 0) ImGui.SameLine(0, 5 * scale);
            if(PhoneButton("##shape" + name, tile, i == phoneShape.Now)) {
                config.PhoneShape = name;
                Save();
                ImGui.CloseCurrentPopup();
            }
            var draw = ImGui.GetWindowDrawList();
            var at = ImGui.GetItemRectMin();
            var half = (aspect >= 1 ? new Vector2(box, box / aspect) : new Vector2(box * aspect, box)) / 2;
            var middle = at + new Vector2(tile.X / 2, 7 * scale + box / 2);
            if(i == 0) draw.AddRectFilled(middle - half, middle + half, 0x55FFFFFF, 2 * scale);
            draw.AddRect(middle - half, middle + half, 0xFFFFFFFF, 2 * scale, ImDrawFlags.None, 1.5f * scale);
            draw.AddText(at + new Vector2((tile.X - ImGui.CalcTextSize(name).X) / 2, tile.Y - line - 5 * scale), 0xFFFFFFFF, name);
        }
        PluginTip.EndPopup();
    }

    /// <summary>The shot's shape, as wide and tall as it is.</summary>
    private void ShapePicture(ImDrawListPtr draw, Vector2 centre, float em) {
        var aspect = PhoneShape.All[phoneShape.Now].Aspect;
        if(aspect == 0) aspect = Math.Clamp(phoneShape.Screen, .3f, 4);
        var half = (aspect >= 1 ? new Vector2(em, em / aspect) : new Vector2(em * aspect, em)) / 2;
        draw.AddRect(centre - half, centre + half, ImGui.GetColorU32(ImGuiCol.Text), 1.5f * UiScale, ImDrawFlags.None, 1.4f * UiScale);
    }

    private void PhoneTextButton(Vector2 size) {
        if(PhoneLabelled("text", "Text", size, phoneCaption.On, PhonePicture(FontAwesomeIcon.Font))) phoneCaption.Switch();
        if(ImGui.IsItemHovered()) PluginTip.Text(phoneCaption.On ? "Remove text" : "Add text to shot");
    }

    private void DrawTorchButton(Vector2 button) {
        var scale = UiScale;
        var corner = ImGui.GetCursorScreenPos();
        var rests = phoneLight.Rests;
        var on = config.PhoneLight && !rests;
        if(ImGui.InvisibleButton("##torch", button)) { config.PhoneLight = !config.PhoneLight; Save(); }
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("##phonelightset");
        var draw = ImGui.GetWindowDrawList();
        var centre = corner + button / 2;
        var r = MathF.Min(button.X, button.Y) / 2;
        var case4 = new Vector4(config.PhoneCaseColor ?? new Vector3(1f, 0.74545455f, 0.9884299f), 1);
        var fill = on ? new Vector4(case4.X * 0.8f, case4.Y * 0.8f, case4.Z * 0.8f, 1)
                      : ImGui.GetStyle().Colors[(int)(held ? ImGuiCol.ButtonActive : hovered ? ImGuiCol.ButtonHovered : ImGuiCol.Button)];
        draw.AddCircleFilled(centre, r, ImGui.GetColorU32(fill), 32);
        DrawTorchIcon(draw, centre, r * 0.78f, on);
        if(hovered) {
            if(rests) PluginTip.Text("The torch didn't work. It's tried again in a moment.");
            else PluginTip.Show("Torch", "Only you see this light in Selfie and Back modes.",
                (on ? "Turn off" : "Turn on", "LMB"), ("Brightness, range and colour", "RMB"));
        }
        if(PluginTip.BeginPopup("##phonelightset")) {
            var changed = false;
            ImGui.SetNextItemWidth(160 * scale);
            changed |= ImGui.SliderFloat("Brightness##plb", ref config.PhoneLightBrightness, 0f, 1.5f, "%.2f");
            ImGui.SetNextItemWidth(160 * scale);
            changed |= ImGui.SliderFloat("Range##plr", ref config.PhoneLightRange, 0.3f, 5f, "%.2f m");
            if(ImGui.IsItemHovered()) PluginTip.Text("Light distance (scaled by character size).");
            ImGui.SetNextItemWidth(160 * scale);
            changed |= ImGui.SliderFloat("Lens offset##plo", ref config.PhoneLightOut, 0f, 0.5f, "%.2f m");
            if(ImGui.IsItemHovered()) PluginTip.Text("Moves the light forward from the camera (toward your face in Selfie, or outward in Back). Higher values reduce glare on your hand.");
            var colour = config.PhoneLightColour;
            if(ImGui.ColorEdit3("Colour##plc", ref colour, ImGuiColorEditFlags.NoInputs)) { config.PhoneLightColour = colour; changed = true; }
            if(ImGui.Button("Reset##plreset")) {
                var d = new Settings();
                config.PhoneLightBrightness = d.PhoneLightBrightness;
                config.PhoneLightRange = d.PhoneLightRange;
                config.PhoneLightOut = d.PhoneLightOut;
                config.PhoneLightColour = d.PhoneLightColour;
                changed = true;
            }
            if(changed) Save();
            PluginTip.EndPopup();
        }
    }

    /// <summary>A torch drawn tipped over to the upper right: its handle, the wider head, and (on) its beam.</summary>
    internal static void DrawTorchIcon(ImDrawListPtr draw, Vector2 centre, float r, bool on) {
        // (drawn pointing up in its own frame, x right / y down, in units of r - then turned 45 degrees clockwise)
        var turn = MathF.PI / 4;
        float c = MathF.Cos(turn), s = MathF.Sin(turn);
        Vector2 P(float x, float y) => centre + new Vector2(x * c - y * s, x * s + y * c) * r;
        var ink = ImGui.GetColorU32(on ? new Vector4(1f, 1f, 1f, 1f) : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]);
        var beam = ImGui.GetColorU32(new Vector4(1f, 0.93f, 0.55f, 1f));
        // the handle, with a little switch on it
        draw.AddQuadFilled(P(-0.17f, 0.02f), P(0.17f, 0.02f), P(0.17f, 0.62f), P(-0.17f, 0.62f), ink);
        // the head: wider toward the front, and its rim
        draw.AddQuadFilled(P(-0.17f, 0.04f), P(0.17f, 0.04f), P(0.32f, -0.24f), P(-0.32f, -0.24f), ink);
        draw.AddQuadFilled(P(-0.36f, -0.24f), P(0.36f, -0.24f), P(0.36f, -0.34f), P(-0.36f, -0.34f), ink);
        var dark = ImGui.GetColorU32(new Vector4(0, 0, 0, 0.45f));
        draw.AddQuadFilled(P(-0.06f, 0.16f), P(0.06f, 0.16f), P(0.06f, 0.3f), P(-0.06f, 0.3f), dark);
        if(!on) return;
        var thick = MathF.Max(1.5f, r * 0.09f);
        draw.AddLine(P(-0.32f, -0.48f), P(-0.52f, -0.78f), beam, thick);
        draw.AddLine(P(0f, -0.5f), P(0f, -0.86f), beam, thick);
        draw.AddLine(P(0.32f, -0.48f), P(0.52f, -0.78f), beam, thick);
    }

    /// <summary>The shutter: over the zoom, on its left (no room there: under the bar). It fills as Space is held.</summary>
    private float DrawPhotoButton(Vector2 bar, Vector2 barSize, float top, ImGuiViewportPtr viewport, float pad, float height, bool zoomUnder) {
        var scale = UiScale;
        var gap = 5 * scale;
        var px = MathF.Round(ImGui.GetFontSize() * 1.08f);
        var font = SharpFonts.For(px);
        var iconFont = SharpFonts.For(px, true);
        var icon = FontAwesomeIcon.Camera.ToIconString();
        const string text = "Capture";
        var iconSize = Measure(iconFont, px, icon);
        var textSize = Measure(font, px, text);
        var size = new Vector2(MathF.Ceiling(iconSize.X + textSize.X + 8 * scale + 2 * 15 * scale), MathF.Ceiling(height * 1.15f));
        var at = new Vector2(MathF.Round(bar.X + (barSize.X - size.X) / 2), MathF.Round(top - size.Y - gap));
        if(at.Y < viewport.Pos.Y) at.Y = bar.Y + barSize.Y + gap + (zoomUnder ? PhoneZoomTall(pad, height) + gap : 0);
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if(ImGui.Begin("##slappyphonephoto", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse)) {
            ImGui.SetCursorPos(Vector2.Zero);
            if(ImGui.InvisibleButton("##photo", size)) phoneSnap.Take();
            var hovered = ImGui.IsItemHovered();
            var pressed = ImGui.IsItemActive();
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) PhoneSnap.OpenFolder();
            if(hovered) PluginTip.Text("Hold Space to capture. Photos are saved and copied to clipboard.\nRight-click to open the folder.");
            var draw = ImGui.GetWindowDrawList();
            var max = at + size;
            var round = 9 * scale;
            uint Colour(float r, float g, float b, float a = 1) => ImGui.GetColorU32(new Vector4(r, g, b, a));
            draw.AddRectFilled(at, max, pressed || phoneSnap.Taking ? Colour(.34f, .22f, .55f) : hovered ? Colour(.54f, .4f, .8f) : Colour(.43f, .29f, .68f), round);
            var held = photoKey.Held;
            if(held > 0) {
                draw.PushClipRect(at, new Vector2(at.X + size.X * held, max.Y), true);
                draw.AddRectFilled(at, max, Colour(.72f, .58f, 1), round);
                draw.PopClipRect();
            }
            draw.AddRect(at, max, Colour(1, 1, 1, .16f), round, ImDrawFlags.None, scale);
            var x = at.X + (size.X - iconSize.X - textSize.X - 8 * scale) / 2;
            var middle = at.Y + size.Y / 2;
            draw.AddText(iconFont, px, new Vector2(MathF.Round(x), MathF.Round(middle - iconSize.Y / 2)), 0xFFFFFFFF, icon);
            draw.AddText(font, px, new Vector2(MathF.Round(x + iconSize.X + 8 * scale), MathF.Round(middle - textSize.Y / 2)), 0xFFFFFFFF, text);
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
        return at.Y;
    }
}
