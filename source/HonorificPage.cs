using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static GrabbySlappy.Look;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal sealed partial class OptionsWindow {
        private static string? TitleRequired(Settings c) => c.HonorificOn ? null : "Enable Show stats as your title.";
        private static string? GradientRequired(Settings c) => TitleRequired(c) ?? (c.HonorificSupporter ? null : "Enable Honorific supporter.");
        private static bool ShowsGradient(Settings c) => c.HonorificGlowKind == GlowGradient;
        private static bool ShowsTwoColours(Settings c) => ShowsGradient(c) && c.HonorificGradient < 0;

        /// <summary>The stats, each with its switch - and, on, its own message - under the title as it's now.</summary>
        private static bool HonorificEditor(Settings c, HonorificTitle title, ref bool showAdultStats,
            Vector4 sfw, Vector4 nsfw, Span<(int Value, string? Text)> numbers) {
            var changed = false;
            var width = ImGui.GetContentRegionAvail().X;
            var half = (width - ImGui.GetStyle().ItemSpacing.X) / 2;
            TitlePreview(c, title, width);
            var adult = showAdultStats && !SelfLalafell;
            if(!SelfLalafell) {
                if(ToolButton("SFW", FontAwesomeIcon.HandHoldingHeart, half, sfw, active: !adult)) showAdultStats = false;
                ImGui.SameLine();
                if(ToolButton("NSFW", FontAwesomeIcon.Fire, half, nsfw, active: adult)) showAdultStats = true;
            }
            // (a title goes out by whatever sync plugin there is, to people who've never had this one)
            if(adult) {
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
                ImGui.TextColored(Look.Amber, "18+ titles are seen by everyone synced with you, by any sync plugin, even without Slappy & Grabby.");
                ImGui.PopTextWrapPos();
            }
            for(var i = 0; i < TitleStats.Length; i++)
                if(TitleStats[i].Adult == adult) changed |= TitleRow(c, title, i, width, ref numbers[i]);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
            ImGui.TextColored(ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled], "{count} is the stat's number.");
            ImGui.PopTextWrapPos();
            return changed;
        }

        private static bool TitleRow(Settings c, HonorificTitle title, int which, float width, ref (int Value, string? Text) shown) {
            var changed = false;
            ref readonly var stat = ref TitleStats[which];
            var (icon, colour) = stat.Group switch {
                TitleGroup.Slap => (FontAwesomeIcon.HandPaper, Look.Coral),
                TitleGroup.Hands => (FontAwesomeIcon.HandHoldingHeart, Look.Coral),
                TitleGroup.Leash => (FontAwesomeIcon.Link, Look.Teal),
                TitleGroup.Kiss => (FontAwesomeIcon.Heart, Look.Teal),
                TitleGroup.Hug => (FontAwesomeIcon.Users, Look.Coral),
                TitleGroup.Fight => (FontAwesomeIcon.FistRaised, Look.Teal),
                TitleGroup.Impact => (FontAwesomeIcon.Fire, Look.Amber),
                TitleGroup.Oral => (FontAwesomeIcon.Kiss, Look.Amber),
                TitleGroup.Stroke => (FontAwesomeIcon.HandRock, Look.Amber),
                TitleGroup.Undress => (FontAwesomeIcon.Tshirt, Look.Coral),
                TitleGroup.Cum => (FontAwesomeIcon.Tint, Look.White),
                TitleGroup.Climax => (FontAwesomeIcon.Heart, Look.Coral),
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
            var colours = ImGui.GetStyle().Colors;
            var secondary = colours[(int)ImGuiCol.TextDisabled];
            var textColour = colours[(int)ImGuiCol.Text];
            draw.AddRectFilled(top, top + size, ImGui.GetColorU32(colours[(int)(over ? ImGuiCol.HeaderHovered : ImGuiCol.FrameBg)] with { W = over ? 0.40f : 0.32f }), 0.35f * Em);
            if(on) draw.AddRectFilled(top, top + new Vector2(0.18f * Em, size.Y), ImGui.GetColorU32(colour), 0.35f * Em, ImDrawFlags.RoundCornersLeft);
            if(clicked) {
                if(has == null) c.HonorificStats[stat.Key] = has = new HonorificStat();
                has.On = !on;
                if(has.On) title.TitlePicked(which);
                changed = true;
            }
            DrawToggleTrack("##on", has?.On == true, clicked, top + new Vector2(width - pad - ToggleWidth, pad), ToggleWidth, frame);
            if(over) PluginTip.Action(on ? "Turn it off" : "Show it as your title");
            Look.IconText(draw, top + new Vector2(1.3f * Em, head / 2), icon, on || over ? colour : Vector4.Lerp(colour, secondary, 0.5f), 1f);
            var line = (head - Em) / 2;
            draw.AddText(top + new Vector2(left, line), ImGui.GetColorU32(on || over ? textColour : Vector4.Lerp(textColour, secondary, 0.45f)), stat.Name);
            var number = title.Count(stat);
            if(shown.Text == null || shown.Value != number) shown = (number, number.ToString("N0"));
            draw.AddText(top + new Vector2(width - 2 * pad - ToggleWidth - ImGui.CalcTextSize(shown.Text).X, line), ImGui.GetColorU32(secondary), shown.Text);
            if(on && has != null) {
                var typed = has.Text ?? stat.Message;
                var room = width - left - 2 * pad - frame;
                ImGui.SetCursorScreenPos(top + new Vector2(left, head));
                ImGui.SetNextItemWidth(room);
                if(ImGui.InputTextWithHint("##message", stat.Message, ref typed, 96)) {
                    has.Text = typed == stat.Message ? null : typed;
                    title.TitleTyped(which);
                }
                // (saved once it's typed, not at each letter)
                changed |= ImGui.IsItemDeactivatedAfterEdit();
                if(has.Text != null) {
                    ImGui.SetCursorScreenPos(top + new Vector2(width - pad - frame, head));
                    if(ToolButton("##back", FontAwesomeIcon.Redo, frame, Look.Soft, iconOnly: true, hint: "Restore its own message")) { has.Text = null; changed = true; }
                }
                var (text, problem) = StatTitle.Made(typed, number);
                var under = top + new Vector2(left, head + frame + 0.3f * Em);
                if(problem.Length > 0) {
                    Look.IconText(draw, under + new Vector2(0.5f * Em), FontAwesomeIcon.ExclamationTriangle, Look.Amber, 0.8f);
                    draw.AddText(under + new Vector2(1.4f * Em, 0), ImGui.GetColorU32(Look.Amber), problem);
                } else {
                    var length = $"{text.Length} / {StatTitle.Longest}";
                    draw.AddText(under, ImGui.GetColorU32(secondary), text);
                    draw.AddText(under + new Vector2(room - ImGui.CalcTextSize(length).X, 0), ImGui.GetColorU32(secondary), length);
                }
            }
            ImGui.PopID();
            ImGui.SetCursorScreenPos(top);
            ImGui.Dummy(size);
            return changed;
        }

        /// <summary>What the last one shown says - or the first that's on.</summary>
        private static string PreviewText(Settings c, HonorificTitle title) {
            var text = string.Empty;
            foreach(ref readonly var stat in TitleStats) {
                if(c.HonorificStats.GetValueOrDefault(stat.Key) is not { On: true } || stat.Adult && SelfLalafell) continue;
                var last = stat.Key == c.HonorificLast;
                if(!last && text.Length > 0) continue;
                var made = StatTitle.Made(TitleMessage(c, stat), title.Count(stat)).Text;
                if(made.Length > 0) text = made;
                if(last && made.Length > 0) break;
            }
            return text;
        }

        /// <summary>The title with the name, as it's on the plate: its colour, its glow - a gradient roughly as Honorific moves it.</summary>
        private static void TitlePreview(Settings c, HonorificTitle title, float width) {
            var size = new Vector2(width, 3.6f * Em);
            var at = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            var text = PreviewText(c, title);
            var colours = ImGui.GetStyle().Colors;
            var secondary = colours[(int)ImGuiCol.TextDisabled];
            var textColour = colours[(int)ImGuiCol.Text];
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(colours[(int)ImGuiCol.FrameBg] with { W = 0.32f }), 0.35f * Em);
            draw.PushClipRect(at, at + size, true);
            var high = at.Y + 0.6f * Em;
            var low = at.Y + 1.9f * Em;
            const string name = "Your name";
            draw.AddText(new Vector2(at.X + (width - ImGui.CalcTextSize(name).X) / 2, text.Length > 0 && c.HonorificUnder ? high : low), ImGui.GetColorU32(secondary), name);
            if(text.Length == 0) {
                const string none = "Turn on a stat below.";
                draw.AddText(new Vector2(at.X + (width - ImGui.CalcTextSize(none).X) / 2, high), ImGui.GetColorU32(textColour), none);
            } else {
                var gradient = ShowsGradient(c) && c.HonorificSupporter;
                var spot = new Vector2(at.X + MathF.Max(0.6f * Em, (width - ImGui.CalcTextSize(text).X) / 2), c.HonorificUnder ? low : high);
                var ink = c.HonorificColourOn ? new Vector4(c.HonorificColour, 1) : textColour;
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
