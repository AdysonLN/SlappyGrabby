using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

// The text on a shot: a see-through black bar right across it, white text in its middle. Clicked: typed in; dragged: up or
// down; by its top or bottom edge: taller or thinner. It stays with the game's UI hidden, as the shot's own black edges do. Also here: the shot's shape on the screen.
public sealed partial class Plugin {
    private const int PhoneTextMost = 160;
    private string phoneText = string.Empty;
    private bool phoneTextOn, phoneTextTyping;
    private int phoneTextFocus;                 // (frames left to take the keyboard)
    private DateTime phoneTextEndedAt;
    internal enum TextHold { None, Bar, Top, Bottom }
    private TextHold phoneTextHold;             // (what of the bar the mouse has)
    private Vector2 phoneTextPress;             // (where it took it)
    private float phoneTextOff;                 // (...and how far that was from the bar's middle, or the edge)
    private bool phoneTextMoved;

    private void PhoneTextButton(Vector2 size) {
        if(PhoneLabelled("text", "Text", size, phoneTextOn, PhonePicture(FontAwesomeIcon.Font))) {
            // (pressed while an empty one was being typed: that press ended it - it isn't started again)
            if(phoneTextOn) phoneTextOn = phoneTextTyping = false;
            else if((DateTime.UtcNow - phoneTextEndedAt).TotalSeconds > .4) { phoneTextOn = true; TypePhoneText(); }
        }
        if(ImGui.IsItemHovered()) PluginTip.Text(phoneTextOn ? "Remove the text" : "Add text to the shot");
    }

    private void TypePhoneText() {
        phoneTextTyping = true;
        phoneTextFocus = 3;
    }

    private void EndPhoneText() {
        if(!phoneTextTyping) return;
        phoneTextTyping = false;
        phoneText = phoneText.Trim();
        if(phoneText.Length > 0) return;
        phoneTextOn = false;
        phoneTextEndedAt = DateTime.UtcNow;
    }

    internal readonly record struct TextLaid(float Px, float Taller, float Needs, float Tall, float Middle, float Top, float Wide);

    /// <summary>The bar and its text painted on a shot that's there on it - the screen's, or a photo's own (drawn with its
    /// <paramref name="white"/> pixel). Typing: the bar alone, the text is the box's.</summary>
    private TextLaid PaintPhoneText(ImDrawListPtr draw, Vector2 min, Vector2 max, bool typing, ImTextureID? white = null) {
        float w = max.X - min.X, h = max.Y - min.Y;
        // (thinner than the text needs: the text's smaller with it; taller: more black round it)
        var taller = Math.Clamp(config.PhoneTextTall, .4f, 30);
        var px = MathF.Round(Math.Clamp(MathF.Min(h * .036f, w * .05f) * MathF.Min(taller, 1), 8, 160));
        var pad = MathF.Round(px * .42f);
        var font = SharpFonts.For(px);
        ImGui.PushFont(font);
        var ratio = px / MathF.Max(1, ImGui.GetFontSize());
        float Wide(string text) => text.Length == 0 ? 0 : ImGui.CalcTextSize(text).X * ratio;
        var lines = typing ? new List<string> { phoneText } : WrapPhoneText(phoneText, w - 2 * pad - px, Wide);
        var widths = new float[lines.Count];
        for(var i = 0; i < widths.Length; i++) widths[i] = Wide(lines[i]);
        ImGui.PopFont();
        var step = MathF.Round(px * 1.18f);
        var needs = lines.Count * step + 2 * pad;
        var tall = MathF.Round(MathF.Min(needs * MathF.Max(taller, 1), h));
        // (all of it kept on the shot)
        var middle = min.Y + Math.Clamp(Math.Clamp(config.PhoneTextAt, 0, 1) * h, tall / 2, MathF.Max(tall / 2, h - tall / 2));
        var top = MathF.Round(middle - tall / 2);
        var dark = ImGui.ColorConvertFloat4ToU32(new Vector4(0, 0, 0, .6f));
        if(white is { } pixel) draw.AddImage(pixel, new Vector2(min.X, top), new Vector2(max.X, top + tall), Vector2.Zero, Vector2.One, dark);
        else draw.AddRectFilled(new Vector2(min.X, top), new Vector2(max.X, top + tall), dark);
        var firstLine = top + (tall - lines.Count * step) / 2 + (step - px) / 2;
        if(!typing)
            for(var i = 0; i < lines.Count; i++)
                draw.AddText(font, px, new Vector2(MathF.Round(min.X + (w - widths[i]) / 2), MathF.Round(firstLine + i * step)), 0xFFFFFFFF, lines[i]);
        return new(px, taller, needs, tall, middle, top, widths[0]);
    }

    /// <summary>The bar and its text. <paramref name="still"/>: the UI hidden - only shown.</summary>
    private void DrawPhoneText(bool still) {
        if(!phoneTextOn) return;
        if(still && phoneText.Length == 0) return;
        var (min, max) = PhoneShotOnScreen();
        float w = max.X - min.X, h = max.Y - min.Y;
        if(w < 40 || h < 40) return;
        var typing = phoneTextTyping && !still;
        var (px, taller, needs, tall, middle, top, wide) = PaintPhoneText(ImGui.GetBackgroundDrawList(), min, max, typing);
        var pad = MathF.Round(px * .42f);
        if(still) { phoneTextHold = TextHold.None; return; }

        // (a little past the bar's edges: they're taken hold of from just outside too)
        var edge = MathF.Round(MathF.Max(6 * UiScale, MathF.Min(tall * .18f, 12 * UiScale)));
        ImGui.SetNextWindowPos(new Vector2(min.X, top - edge), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(w, tall + 2 * edge), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing;
        if(ImGui.Begin("##slappyphonetext", flags)) {
            var mouse = ImGui.GetIO().MousePos;
            var over = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) || phoneTextHold != TextHold.None;
            var part = mouse.Y < top + edge * .6f ? TextHold.Top : mouse.Y > top + tall - edge * .6f ? TextHold.Bottom : TextHold.Bar;
            // (held: worked out from the mouse alone - typing or not, and whatever's under it by then)
            if(phoneTextHold == TextHold.None && over && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) {
                phoneTextHold = part;
                phoneTextPress = mouse;
                phoneTextOff = mouse.Y - (part == TextHold.Top ? top : part == TextHold.Bottom ? top + tall : middle);
                phoneTextMoved = false;
            }
            if(phoneTextHold != TextHold.None) {
                part = phoneTextHold;
                var by = mouse - phoneTextPress;
                if(!phoneTextMoved && MathF.Abs(by.Y) > ImGui.GetIO().MouseDragThreshold * .6f && (part != TextHold.Bar || MathF.Abs(by.Y) > MathF.Abs(by.X))) phoneTextMoved = true;
                if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
                    if(phoneTextMoved) {
                        var to = mouse.Y - phoneTextOff;
                        if(part == TextHold.Bar) config.PhoneTextAt = Math.Clamp((to - min.Y) / h, 0, 1);
                        else {
                            // (the other edge stays where it is)
                            float low = part == TextHold.Top ? to : top, high = part == TextHold.Top ? top + tall : to;
                            low = MathF.Max(low, min.Y);
                            high = MathF.Min(high, max.Y);
                            var usual = needs / MathF.Max(.4f, MathF.Min(taller, 1));   // (as tall as the text needs at its own size)
                            var asked = Math.Clamp((high - low) / usual, .4f, 30);
                            var gets = MathF.Max(.4f * usual, high - low);
                            config.PhoneTextTall = asked;
                            config.PhoneTextAt = Math.Clamp(((part == TextHold.Top ? high - gets / 2 : low + gets / 2) - min.Y) / h, 0, 1);
                        }
                    }
                } else {
                    phoneTextHold = TextHold.None;
                    if(phoneTextMoved) Save(); else if(!phoneTextTyping) TypePhoneText();
                }
            }
            if(typing) {
                using var sharp = SharpFonts.Begin(px / MathF.Max(1, ImGui.GetFontSize()));
                // (in the middle: as much room before it as after - and a little past it for the cursor)
                var before = MathF.Max(pad, (w - wide) / 2);
                ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(before, MathF.Max(0, (tall - ImGui.GetFontSize()) / 2)));
                ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
                foreach(var colour in new[] { ImGuiCol.FrameBg, ImGuiCol.FrameBgHovered, ImGuiCol.FrameBgActive }) ImGui.PushStyleColor(colour, Vector4.Zero);
                ImGui.PushStyleColor(ImGuiCol.Text, Vector4.One);
                ImGui.SetCursorPos(new Vector2(0, edge));
                ImGui.SetNextItemWidth(w + px);
                if(phoneTextFocus > 0) { phoneTextFocus--; ImGui.SetKeyboardFocusHere(); }
                var done = ImGui.InputText("##phonetext", ref phoneText, PhoneTextMost, ImGuiInputTextFlags.EnterReturnsTrue);
                // (its edge taken hold of: still being typed in)
                if(done) EndPhoneText();
                else if(phoneTextFocus == 0 && ImGui.IsItemDeactivated()) { if(phoneTextHold != TextHold.None) phoneTextFocus = 2; else EndPhoneText(); }
                ImGui.PopStyleColor(4);
                ImGui.PopStyleVar(2);
            } else {
                // (the mouse is the bar's here, not the game's)
                ImGui.SetCursorPos(Vector2.Zero);
                ImGui.InvisibleButton("##phonetextbar", new Vector2(w, tall + 2 * edge));
            }
            if(over) ImGui.SetMouseCursor(part is TextHold.Top or TextHold.Bottom ? ImGuiMouseCursor.ResizeNs : phoneTextMoved && phoneTextHold == TextHold.Bar ? ImGuiMouseCursor.ResizeAll
                : typing ? ImGuiMouseCursor.TextInput : ImGuiMouseCursor.Hand);
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
    }

    /// <summary>The text in as many lines as it takes, broken between words (a word longer than a line: anywhere).</summary>
    internal static List<string> WrapPhoneText(string text, float most, Func<string, float> wide) {
        var lines = new List<string>();
        var line = string.Empty;
        foreach(var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries)) {
            var next = line.Length == 0 ? word : line + " " + word;
            if(wide(next) <= most) { line = next; continue; }
            if(line.Length > 0) lines.Add(line);
            line = word;
            while(line.Length > 1 && wide(line) > most) {
                var fits = line.Length - 1;
                while(fits > 1 && wide(line[..fits]) > most) fits--;
                if(char.IsHighSurrogate(line[fits - 1]) && fits > 1) fits--;
                lines.Add(line[..fits]);
                line = line[fits..];
            }
        }
        if(line.Length > 0 || lines.Count == 0) lines.Add(line);
        return lines;
    }
}
