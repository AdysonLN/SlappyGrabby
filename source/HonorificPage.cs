using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal sealed partial class OptionsWindow {
        private static bool honorificRuns;   // (as last looked: Content)
        private static string? HonorificRequired(Settings c) => honorificRuns ? null : "Needs the Honorific plugin. See Dependencies.";
        private static string? TitleRequired(Settings c) => HonorificRequired(c) ?? (c.HonorificOn ? null : "Enable Show stats as your title.");
        private static string? GradientRequired(Settings c) => TitleRequired(c) ?? (c.HonorificSupporter ? null : "Enable Honorific supporter.");
        private static bool ShowsGradient(Settings c) => c.HonorificGlowKind == GlowGradient;
        private static bool ShowsTwoColours(Settings c) => ShowsGradient(c) && c.HonorificGradient < 0;

        /// <summary>The stats, each with its switch - and, on, its own message - under the title as it's now.</summary>
        private bool HonorificEditor(Settings c) {
            var changed = false;
            var width = ImGui.GetContentRegionAvail().X;
            var half = (width - ImGui.GetStyle().ItemSpacing.X) / 2;
            TitlePreview(c, width);
            var adult = showAdultStats && !SelfLalafell;
            if(!SelfLalafell) {
                if(ToolButton("SFW", FontAwesomeIcon.HandHoldingHeart, half, PageColour(Page.Walking), active: !adult)) showAdultStats = false;
                ImGui.SameLine();
                if(ToolButton("NSFW", FontAwesomeIcon.Fire, half, PageColour(Page.DPS), active: adult)) showAdultStats = true;
            }
            // (a title goes out by whatever sync plugin there is, to people who've never had this one)
            if(adult) {
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
                ImGui.TextColored(SettingsWindow.Amber, "18+ titles are seen by everyone synced with you, by any sync plugin, even without Slappy & Grabby.");
                ImGui.PopTextWrapPos();
            }
            for(var i = 0; i < TitleStats.Length; i++)
                if(TitleStats[i].Adult == adult) changed |= TitleRow(c, i, width);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
            ImGui.TextColored(Secondary, "{count} is the stat's number.");
            ImGui.PopTextWrapPos();
            return changed;
        }

        private bool TitleRow(Settings c, int which, float width) {
            var changed = false;
            ref readonly var stat = ref TitleStats[which];
            var (icon, colour) = stat.Group switch {
                TitleGroup.Slap => (FontAwesomeIcon.HandPaper, SettingsWindow.Coral),
                TitleGroup.Hands => (FontAwesomeIcon.HandHoldingHeart, SettingsWindow.Coral),
                TitleGroup.Leash => (FontAwesomeIcon.Link, SettingsWindow.Teal),
                TitleGroup.Kiss => (FontAwesomeIcon.Heart, SettingsWindow.Teal),
                TitleGroup.Hug => (FontAwesomeIcon.Users, SettingsWindow.Coral),
                TitleGroup.Fight => (FontAwesomeIcon.FistRaised, SettingsWindow.Teal),
                TitleGroup.Impact => (FontAwesomeIcon.Fire, SettingsWindow.Amber),
                TitleGroup.Oral => (FontAwesomeIcon.Kiss, SettingsWindow.Amber),
                TitleGroup.Stroke => (FontAwesomeIcon.HandRock, SettingsWindow.Amber),
                TitleGroup.Undress => (FontAwesomeIcon.Tshirt, SettingsWindow.Coral),
                TitleGroup.Cum => (FontAwesomeIcon.Tint, SettingsWindow.White),
                TitleGroup.Climax => (FontAwesomeIcon.Heart, SettingsWindow.Coral),
                _ => throw new ArgumentOutOfRangeException(nameof(stat.Group)),
            };
            var has = c.HonorificStats.GetValueOrDefault(stat.Key);
            var on = has?.On == true;
            var frame = ImGui.GetFrameHeight();
            var pad = 0.35f * Em;
            var left = 2.4f * Em;
            var head = frame + 2 * pad;
            var size = new Vector2(width, on ? head + frame + 1.5f * Em + pad : head);
            var top = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            ImGui.PushID(stat.Key);
            // (the whole line turns it on and off, as a permission's)
            var clicked = ImGui.InvisibleButton("##on", new Vector2(width, head));
            var over = ImGui.IsItemHovered();
            draw.AddRectFilled(top, top + size, ImGui.GetColorU32(Theme(over ? ImGuiCol.HeaderHovered : ImGuiCol.FrameBg) with { W = over ? 0.40f : 0.32f }), 0.35f * Em);
            if(on) draw.AddRectFilled(top, top + new Vector2(0.18f * Em, size.Y), ImGui.GetColorU32(colour), 0.35f * Em, ImDrawFlags.RoundCornersLeft);
            if(clicked) {
                if(has == null) c.HonorificStats[stat.Key] = has = new HonorificStat();
                has.On = !on;
                if(has.On) plugin.honorificTitle.TitlePicked(which);
                changed = true;
            }
            DrawToggleTrack("##on", has?.On == true, clicked, top + new Vector2(width - pad - ToggleWidth, pad), ToggleWidth, frame);
            if(over) PluginTip.Action(on ? "Turn it off" : "Show it as your title");
            SettingsWindow.IconText(draw, top + new Vector2(1.3f * Em, head / 2), icon, on || over ? colour : Vector4.Lerp(colour, Secondary, 0.5f), 1f);
            var line = (head - Em) / 2;
            draw.AddText(top + new Vector2(left, line), ImGui.GetColorU32(on || over ? TextColour : Vector4.Lerp(TextColour, Secondary, 0.45f)), stat.Name);
            var number = stat.Read(plugin.mainConfig);
            var shown = StatNumber(statNumbers.Length - TitleStats.Length + which, number);
            draw.AddText(top + new Vector2(width - 2 * pad - ToggleWidth - ImGui.CalcTextSize(shown).X, line), ImGui.GetColorU32(Secondary), shown);
            if(on && has != null) {
                var typed = has.Text ?? stat.Message;
                var room = width - left - 2 * pad - frame;
                ImGui.SetCursorScreenPos(top + new Vector2(left, head));
                ImGui.SetNextItemWidth(room);
                if(ImGui.InputTextWithHint("##message", stat.Message, ref typed, 96)) {
                    has.Text = typed == stat.Message ? null : typed;
                    plugin.honorificTitle.TitleTyped(which);
                }
                // (saved once it's typed, not at each letter)
                changed |= ImGui.IsItemDeactivatedAfterEdit();
                if(has.Text != null) {
                    ImGui.SetCursorScreenPos(top + new Vector2(width - pad - frame, head));
                    if(IconButton("##back", FontAwesomeIcon.Redo, "Restore its own message")) { has.Text = null; changed = true; }
                }
                var (text, problem) = StatTitle.Made(typed, number);
                var under = top + new Vector2(left, head + frame + 0.3f * Em);
                if(problem.Length > 0) {
                    SettingsWindow.IconText(draw, under + new Vector2(0.5f * Em), FontAwesomeIcon.ExclamationTriangle, SettingsWindow.Amber, 0.8f);
                    draw.AddText(under + new Vector2(1.4f * Em, 0), ImGui.GetColorU32(SettingsWindow.Amber), problem);
                } else {
                    var length = $"{text.Length} / {StatTitle.Longest}";
                    draw.AddText(under, ImGui.GetColorU32(Secondary), text);
                    draw.AddText(under + new Vector2(room - ImGui.CalcTextSize(length).X, 0), ImGui.GetColorU32(Secondary), length);
                }
            }
            ImGui.PopID();
            ImGui.SetCursorScreenPos(top);
            ImGui.Dummy(size);
            return changed;
        }

        /// <summary>What the last one shown says - or the first that's on.</summary>
        private string PreviewText(Settings c) {
            var text = string.Empty;
            foreach(ref readonly var stat in TitleStats) {
                if(c.HonorificStats.GetValueOrDefault(stat.Key) is not { On: true } || stat.Adult && SelfLalafell) continue;
                var last = stat.Key == c.HonorificLast;
                if(!last && text.Length > 0) continue;
                var made = StatTitle.Made(TitleMessage(c, stat), stat.Read(plugin.mainConfig)).Text;
                if(made.Length > 0) text = made;
                if(last && made.Length > 0) break;
            }
            return text;
        }

        /// <summary>The title with the name, as it's on the plate: its colour, its glow - a gradient roughly as Honorific moves it.</summary>
        private void TitlePreview(Settings c, float width) {
            var size = new Vector2(width, 3.6f * Em);
            var at = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            var text = PreviewText(c);
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Theme(ImGuiCol.FrameBg) with { W = 0.32f }), 0.35f * Em);
            draw.PushClipRect(at, at + size, true);
            var high = at.Y + 0.6f * Em;
            var low = at.Y + 1.9f * Em;
            const string name = "Your name";
            draw.AddText(new Vector2(at.X + (width - ImGui.CalcTextSize(name).X) / 2, text.Length > 0 && c.HonorificUnder ? high : low), ImGui.GetColorU32(Secondary), name);
            if(text.Length == 0) {
                const string none = "Turn on a stat below.";
                draw.AddText(new Vector2(at.X + (width - ImGui.CalcTextSize(none).X) / 2, high), ImGui.GetColorU32(TextColour), none);
            } else {
                var gradient = ShowsGradient(c) && c.HonorificSupporter;
                var spot = new Vector2(at.X + MathF.Max(0.6f * Em, (width - ImGui.CalcTextSize(text).X) / 2), c.HonorificUnder ? low : high);
                var ink = c.HonorificColourOn ? new Vector4(c.HonorificColour, 1) : TextColour;
                if(gradient) {
                    var x = spot;
                    for(var i = 0; i < text.Length; i++) {
                        var letter = text.AsSpan(i, 1);
                        var moved = (float)(ImGui.GetTime() / 4.8 % 1);
                        var along = c.HonorificMotion switch { 0 => moved, 1 => moved + i / 64f, _ => i / (float)text.Length };
                        Glow(x, letter, StatTitle.GradientAt(c.HonorificGradient, along, c.HonorificGlow, c.HonorificGlow2));
                        x.X += ImGui.CalcTextSize(letter).X;
                    }
                } else if(c.HonorificGlowKind == GlowOne) Glow(spot, text, c.HonorificGlow);
                draw.AddText(spot, ImGui.GetColorU32(ink), text);
            }
            draw.PopClipRect();
            ImGui.Dummy(size);

            void Glow(Vector2 from, ReadOnlySpan<char> letters, Vector3 colour) {
                var col = ImGui.GetColorU32(new Vector4(colour, 0.35f));
                for(var i = 0; i < 8; i++) {
                    var (sin, cos) = MathF.SinCos(i * MathF.PI / 4);
                    draw.AddText(from + new Vector2(cos, sin) * 1.5f * Scale, col, letters);
                }
            }
        }
    }
}
