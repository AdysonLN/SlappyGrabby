using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// The text on a shot: a see-through black bar right across it, white text in its middle. Clicked: typed in; dragged: up or
// down; by its top or bottom edge: taller or thinner. It stays with the game's UI hidden, as the shot's own black edges do.
internal sealed class PhoneCaption(Settings config, Action save) {
    private const int Most = 160;
    private string text = string.Empty;
    private bool on, typed;                // (there; being typed)
    private int focus;                     // (frames left to take the keyboard)
    private DateTime endedAt;
    /// <summary>Region of the photo caption bar currently being dragged: body, top edge, or bottom edge.</summary>
    private enum Part { None, Bar, Top, Bottom }
    private Part hold;                     // (what of the bar the mouse has)
    private Vector2 pressAt;               // (where it took it)
    private float pressOff;                // (...and how far that was from the bar's middle, or the edge)
    private bool moved;

    internal bool On => on;
    /// <summary>On the shot, being typed - or off it.</summary>
    internal void Switch() {
        if(on) Clear();
        else if((DateTime.UtcNow - endedAt).TotalSeconds > .4) { on = true; Type(); }   // (pressed while an empty one was being typed: that press ended it - it isn't started again)
    }

    /// <summary>Off the shot. What it said is kept for next time.</summary>
    internal void Clear() => on = typed = false;

    private void Type() {
        typed = true;
        focus = 3;
    }

    /// <summary>Done typing. Nothing typed: it's gone.</summary>
    internal void End() {
        if(!typed) return;
        typed = false;
        text = text.Trim();
        if(text.Length > 0) return;
        on = false;
        endedAt = DateTime.UtcNow;
    }

    /// <summary>What draws it on a photo that big, with a white pixel of the photo's own. Null: there's none on it.</summary>
    internal Action<ImDrawListPtr, Vector2, ImTextureID>? OnPhoto() => !on || text.Length == 0 ? null : (draw, size, white) => Paint(draw, Vector2.Zero, size, false, white);

    private readonly record struct Laid(float Px, float Taller, float Needs, float Tall, float Middle, float Top, float Wide);

    /// <summary>The bar and its text painted on a shot that's there on it - the screen's, or a photo's own (drawn with its
    /// <paramref name="white"/> pixel). Typing: the bar alone, the text is the box's.</summary>
    private Laid Paint(ImDrawListPtr draw, Vector2 min, Vector2 max, bool typing, ImTextureID? white = null) {
        float w = max.X - min.X, h = max.Y - min.Y;
        // (thinner than the text needs: the text's smaller with it; taller: more black round it)
        var taller = Math.Clamp(config.PhoneTextTall, .4f, 30);
        var px = MathF.Round(Math.Clamp(MathF.Min(h * .036f, w * .05f) * MathF.Min(taller, 1), 8, 160));
        var pad = MathF.Round(px * .42f);
        var font = SharpFonts.For(px);
        List<string> lines;
        float[] widths;
        ImGui.PushFont(font);
        try {
            var ratio = px / MathF.Max(1, ImGui.GetFontSize());
            float Wide(string some) => some.Length == 0 ? 0 : ImGui.CalcTextSize(some).X * ratio;
            lines = typing ? new List<string> { text } : Wrap(text, w - 2 * pad - px, Wide);
            widths = new float[lines.Count];
            for(var i = 0; i < widths.Length; i++) widths[i] = Wide(lines[i]);
        } finally { ImGui.PopFont(); }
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

    /// <summary>The bar and its text, on the shot as it's on the screen. <paramref name="still"/>: the UI hidden - only shown.
    /// <paramref name="scale"/>: the plugin's windows'.</summary>
    internal void Draw((Vector2 Min, Vector2 Max) shot, bool still, float scale) {
        if(!on) return;
        if(still && text.Length == 0) return;
        var (min, max) = shot;
        float w = max.X - min.X, h = max.Y - min.Y;
        if(w < 40 || h < 40) return;
        var typing = typed && !still;
        var (px, taller, needs, tall, middle, top, wide) = Paint(ImGui.GetBackgroundDrawList(), min, max, typing);
        var pad = MathF.Round(px * .42f);
        if(still) { hold = Part.None; return; }

        // (a little past the bar's edges: they're taken hold of from just outside too)
        var edge = MathF.Round(MathF.Max(6 * scale, MathF.Min(tall * .18f, 12 * scale)));
        ImGui.SetNextWindowPos(new Vector2(min.X, top - edge), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(w, tall + 2 * edge), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing;
        if(ImGui.Begin("##slappyphonetext", flags)) {
            var mouse = ImGui.GetIO().MousePos;
            var over = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) || hold != Part.None;
            var part = mouse.Y < top + edge * .6f ? Part.Top : mouse.Y > top + tall - edge * .6f ? Part.Bottom : Part.Bar;
            // (held: worked out from the mouse alone - typing or not, and whatever's under it by then)
            if(hold == Part.None && over && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) {
                hold = part;
                pressAt = mouse;
                pressOff = mouse.Y - (part == Part.Top ? top : part == Part.Bottom ? top + tall : middle);
                moved = false;
            }
            if(hold != Part.None) {
                part = hold;
                var by = mouse - pressAt;
                if(!moved && MathF.Abs(by.Y) > ImGui.GetIO().MouseDragThreshold * .6f && (part != Part.Bar || MathF.Abs(by.Y) > MathF.Abs(by.X))) moved = true;
                if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
                    if(moved) {
                        var to = mouse.Y - pressOff;
                        if(part == Part.Bar) config.PhoneTextAt = Math.Clamp((to - min.Y) / h, 0, 1);
                        else {
                            // (the other edge stays where it is)
                            float low = part == Part.Top ? to : top, high = part == Part.Top ? top + tall : to;
                            low = MathF.Max(low, min.Y);
                            high = MathF.Min(high, max.Y);
                            var usual = needs / MathF.Max(.4f, MathF.Min(taller, 1));   // (as tall as the text needs at its own size)
                            var asked = Math.Clamp((high - low) / usual, .4f, 30);
                            var gets = MathF.Max(.4f * usual, high - low);
                            config.PhoneTextTall = asked;
                            config.PhoneTextAt = Math.Clamp(((part == Part.Top ? high - gets / 2 : low + gets / 2) - min.Y) / h, 0, 1);
                        }
                    }
                } else {
                    hold = Part.None;
                    if(moved) save(); else if(!typed) Type();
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
                if(focus > 0) { focus--; ImGui.SetKeyboardFocusHere(); }
                var done = ImGui.InputText("##phonetext", ref text, Most, ImGuiInputTextFlags.EnterReturnsTrue);
                // (its edge taken hold of: still being typed in)
                if(done) End();
                else if(focus == 0 && ImGui.IsItemDeactivated()) { if(hold != Part.None) focus = 2; else End(); }
                ImGui.PopStyleColor(4);
                ImGui.PopStyleVar(2);
            } else {
                // (the mouse is the bar's here, not the game's)
                ImGui.SetCursorPos(Vector2.Zero);
                ImGui.InvisibleButton("##phonetextbar", new Vector2(w, tall + 2 * edge));
            }
            if(over) ImGui.SetMouseCursor(part is Part.Top or Part.Bottom ? ImGuiMouseCursor.ResizeNs : moved && hold == Part.Bar ? ImGuiMouseCursor.ResizeAll
                : typing ? ImGuiMouseCursor.TextInput : ImGuiMouseCursor.Hand);
        }
        ImGui.End();
        ImGui.PopStyleVar(3);
    }

    /// <summary>The text in as many lines as it takes, broken between words (a word longer than a line: anywhere).</summary>
    internal static List<string> Wrap(string text, float most, Func<string, float> wide) {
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
