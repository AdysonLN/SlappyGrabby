using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    internal readonly ref struct PanelStyle {
        private readonly bool dark;
        public PanelStyle() {
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding,5 * UiScale);
            dark = ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg].Y <= 0.6f;
            if(!dark) return;
            ImGui.PushStyleColor(ImGuiCol.Button,SettingsWindow.ActionBackground);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered,SettingsWindow.ActionHover(false));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive,SettingsWindow.ActionHover(true));
        }

        public void Dispose() {
            if(dark) ImGui.PopStyleColor(3);
            ImGui.PopStyleVar();
        }
    }

    internal static readonly Vector4 PanelAccent = new(0.85f, 0.85f, 0.85f, 1f);
    private static Vector4 PanelSelection => Vector4.Lerp(SettingsWindow.ActionBackground,PanelAccent,0.42f);

    /// <summary>(After a panel button) a faint outline on one that's neither lit nor under the mouse - it had none.</summary>
    internal static void PanelOutline(bool lit) {
        if(lit || ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) return;
        ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.GetColorU32(new Vector4(1, 1, 1, .2f)), 5 * UiScale);
    }

    internal static bool PanelChoice(string label, float width, bool selected, FontAwesomeIcon? icon = null) =>
        SettingsWindow.ActionButton(label,icon,label,new Vector2(width,ImGui.GetFrameHeight()*1.14f),
            selected,PanelAccent,PanelSelection);

    internal static void ExpressionNotice(float width, string title, string message) {
        var em = ImGui.GetFontSize();
        var at = ImGui.GetCursorScreenPos();
        var wrap = width - 1.3f * em;
        var size = new Vector2(width, 2.4f * em + ImGui.CalcTextSize(message, false, wrap).Y);
        var draw = ImGui.GetWindowDrawList();
        var accent = SettingsWindow.Amber;
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(accent with { W = .13f }), .35f * em);
        draw.AddRect(at, at + size, ImGui.GetColorU32(accent with { W = .55f }), .35f * em);
        SettingsWindow.IconText(draw, at + new Vector2(1.1f, 1f) * em, FontAwesomeIcon.ExclamationTriangle, accent, 1f);
        draw.AddText(at + new Vector2(2.1f, .5f) * em, ImGui.GetColorU32(accent), title);
        draw.AddText(ImGui.GetFont(), em, at + new Vector2(.65f, 1.9f) * em, ImGui.GetColorU32(ImGuiCol.Text), message, wrap);
        ImGui.Dummy(size);
    }

    internal static void PanelHeading(string text, FontAwesomeIcon icon, float width) {
        var at = ImGui.GetCursorScreenPos();
        var em = ImGui.GetFontSize();
        var draw = ImGui.GetWindowDrawList();
        SettingsWindow.IconText(draw,at+new Vector2(em*0.55f,em*0.8f),icon,PanelAccent,0.94f);
        draw.AddText(at+new Vector2(1.5f*em,0.3f*em),ImGui.GetColorU32(ImGuiCol.Text),text);
        var start = ImGui.CalcTextSize(text).X+2.2f*em;
        if(start < width) draw.AddLine(at+new Vector2(start,0.8f*em),at+new Vector2(width,0.8f*em),ImGui.GetColorU32(ImGuiCol.Separator));
        ImGui.Dummy(new Vector2(width,em*1.6f));
    }

    /// <summary>A section's heading as the others - icon, name, line - that folds what's under it away. True: open.
    /// (reserve: room left of the arrow for small buttons of its own - drawn by extras, given that room's top-left)</summary>
    internal static bool PanelFold(string id, string text, FontAwesomeIcon icon, ref bool open, float width, float reserve = 0, Action<Vector2>? extras = null) {
        var em = ImGui.GetFontSize();
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, em * 1.6f);
        var arrow = 1.6f * em;
        var draw = ImGui.GetWindowDrawList();
        // (the heading and the arrow fold it; the room between them is the extras')
        if(ImGui.InvisibleButton(id, size - new Vector2(reserve + arrow, 0))) open = !open;
        var hovered = ImGui.IsItemHovered();
        ImGui.SetCursorScreenPos(at + new Vector2(width - arrow, 0));
        if(ImGui.InvisibleButton(id + "arrow", new Vector2(arrow, size.Y))) open = !open;
        hovered |= ImGui.IsItemHovered();
        if(hovered) draw.AddRectFilled(at, at + size, ImGui.GetColorU32(new Vector4(1, 1, 1, .05f)), 4 * UiScale);
        SettingsWindow.IconText(draw, at + new Vector2(em * .55f, em * .8f), icon, PanelAccent, .94f);
        draw.AddText(at + new Vector2(1.5f * em, .3f * em), ImGui.GetColorU32(ImGuiCol.Text), text);
        var start = ImGui.CalcTextSize(text).X + 2.2f * em;
        var end = width - arrow - reserve;
        if(start < end) draw.AddLine(at + new Vector2(start, .8f * em), at + new Vector2(end, .8f * em), ImGui.GetColorU32(ImGuiCol.Separator));
        SettingsWindow.IconText(draw, at + new Vector2(width - .7f * em, .8f * em), open ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight,
            hovered ? PanelAccent : ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled], .7f);
        if(extras != null) extras(at + new Vector2(width - arrow - reserve, 0));
        ImGui.SetCursorScreenPos(at + new Vector2(0, size.Y));   // (the room after it: as after a heading that doesn't fold)
        ImGui.Dummy(Vector2.Zero);
        return open;
    }

    internal sealed partial class OptionsWindow {
        // Keep all accents tied to the active theme. This is the only accent selection point.
        private static Vector4 Theme(ImGuiCol colour) => ImGui.GetStyle().Colors[(int)colour];
        private static Vector4 Accent => Theme(ImGuiCol.HeaderActive);
        private static Vector4 TextColour => Theme(ImGuiCol.Text);
        private static Vector4 Secondary => Theme(ImGuiCol.TextDisabled);
        private static float Em => ImGui.GetFontSize();

        internal static float PresetSaveWidth => ImGui.CalcTextSize("Save").X + 2.6f * Em;

        internal static bool ToolButton(string label, FontAwesomeIcon icon, float width, Vector4 ink,
            bool iconOnly = false, string? hint = null, bool active = false) {
            var show = !iconOnly && ImGui.CalcTextSize(label).X + 30 * Scale <= width;
            var hit = SettingsWindow.ActionButton(label,icon,show ? label : null,
                new Vector2(width,ImGui.GetFrameHeight()),active,ink,Vector4.Lerp(SettingsWindow.ActionBackground,ink,0.42f));
            if((!show || hint != null) && ImGui.IsItemHovered()) PluginTip.Action(hint ?? label);
            return hit;
        }

        private static bool IconButton(string id, FontAwesomeIcon icon, string hint, bool selected = false) {
            var ink = icon == FontAwesomeIcon.Star ? SettingsWindow.Amber : SettingsWindow.Sky;
            var hit = SettingsWindow.ActionButton(id,icon,null,new Vector2(ImGui.GetFrameHeight()),selected,
                selected || icon == FontAwesomeIcon.Star ? ink : SettingsWindow.Soft,Vector4.Lerp(SettingsWindow.ActionBackground,ink,0.42f));
            if(ImGui.IsItemHovered()) PluginTip.Action(hint);
            return hit;
        }

        private struct Motion {
            internal float From;
            internal double Started;
            internal float At(float target) {
                var t = (float)((ImGui.GetTime() - Started) / 0.14);
                if(Started <= 0 || t >= 1) return target;
                return target + (From - target) * (1 - t) * (1 - t);
            }
        }
        private readonly Dictionary<string, Motion> transitions = new();

        internal bool EmoteSwitch(ref Settings.EmotePolicy value, float width, bool individual = false) {
            float selected = (int)value;
            ImGui.PushID("PairEmotes");
            var changed = Switch(EmoteOption, ref selected, width, individual);
            ImGui.PopID();
            if(changed) value = (Settings.EmotePolicy)(int)selected;
            if(!individual && ImGui.IsItemHovered()) PluginTip.Text(EmoteOption.Tip);
            return changed;
        }

        /// <summary>One pair's own Animation Sync.</summary>
        internal bool AnimSwitch(ref Settings.EmotePolicy value, float width) {
            float selected = (int)value;
            ImGui.PushID("AnimSync");
            var changed = Switch(AnimOption, ref selected, width, true);
            ImGui.PopID();
            if(changed) value = (Settings.EmotePolicy)(int)selected;
            return changed;
        }

        private bool Switch(Option option, ref float value, float width, bool individual = false) {
            var count = option.Kind == Control.Permission ? 3 : 2;
            var height = ImGui.GetFrameHeight();
            var at = ImGui.GetCursorScreenPos();
            var size = new Vector2(width, height);
            var pressed = ImGui.InvisibleButton("##switch", size);
            var draw = ImGui.GetWindowDrawList();
            var hover = ImGui.IsItemHovered();
            var radius = height * 0.24f;
            var selected = option.Kind == Control.Touch ? (int)value / 2 : (int)value;
            var cell = width / count;
            var index = Math.Clamp((int)((ImGui.GetMousePos().X - at.X) / cell), 0, count - 1);
            var changed = pressed && (individual || selected != index);
            var key = individual ? "Personal" + option.Id : option.Id;
            transitions.TryGetValue(key, out var motion);
            if(changed) {
                motion = new Motion { From = motion.At(selected), Started = ImGui.GetTime() };
                transitions[key] = motion;
                selected = index;
                value = option.Kind == Control.Touch ? selected * 2 : selected;
            }
            var position = motion.At(selected);
            var bg = Theme(hover ? ImGuiCol.FrameBgHovered : ImGuiCol.FrameBg);
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), radius);
            var pad = new Vector2(2 * Scale);
            var left = at + new Vector2(position * cell, 0);
            var min = left + pad;
            var max = left + new Vector2(cell, height) - pad;
            draw.AddRectFilled(min, max, ImGui.GetColorU32(Accent), radius);
            draw.AddRect(min, max, ImGui.GetColorU32(SettingsWindow.White with { W = 0.65f }), radius);
            for(var i = 0; i < count; i++) {
                var label = i == 0 ? "Allow" : i == count - 1 ? "Deny" : "Ask";
                var centre = at + new Vector2((i + 0.5f) * cell, height / 2);
                var ink = i == selected || (hover && i == index) ? TextColour : Vector4.Lerp(TextColour, Secondary, 0.45f);
                draw.AddText(centre - ImGui.CalcTextSize(label) / 2, ImGui.GetColorU32(ink), label);
            }
            return changed;
        }

        private bool ControlFor(Option option, Settings c, float width) {
            if(option.Kind == Control.Jobs) return plugin.JobPicker(width);
            if(option.Kind == Control.Colour) {
                // (a swatch, in the middle of the switches' column)
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, (width - ImGui.GetFrameHeight()) / 2));
                var picked = ImGui.ColorEdit3("##value", ref option.Colour!(c), ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoOptions);
                if(ImGui.IsItemHovered()) PluginTip.Text("Right-click: back to the default.");
                if(!ImGui.IsItemClicked(ImGuiMouseButton.Right)) return picked;
                option.Colour(c) = option.Colour(SettingsDefaults);
                return true;
            }
            var value = option.Read!(c);
            bool changed;
            switch(option.Kind) {
                case Control.Binding:
                    var clearable = option.Key is not (1 or 2 or 10 or 11 or 12) && value != 0;
                    var space = ImGui.GetStyle().ItemSpacing.X;
                    plugin.settingsWindow.BindingButton(option.Key,(int)value,clearable ? width - ImGui.GetFrameHeight() - space : width);
                    if(!clearable) return false;
                    ImGui.SameLine();
                    changed = IconButton("##clearKey",FontAwesomeIcon.Times,"Clear shortcut");
                    if(changed) {
                        plugin.CancelCapture();
                        value = 0;
                    }
                    break;
                case Control.Huds:
                    return plugin.HudPicker(width);
                case Control.Toggle:
                    var check = value != 0;
                    changed = UiToggle("##value", ref check);
                    value = check ? 1 : 0;
                    break;
                case Control.Slider:
                    ImGui.SetNextItemWidth(width);
                    changed = ImGui.SliderFloat("##value", ref value, option.Min, option.Max, option.Format);
                    value = Math.Clamp(value, option.Min, option.Max);
                    if(option.Id is "SoundVolume" or "SoundDistance") value = MathF.Round(value);
                    break;
                case Control.Display:
                    var mode = (int)value;
                    ImGui.SetNextItemWidth(width);
                    changed = ImGui.Combo("##value", ref mode, ConsentModes, ConsentModes.Length);
                    value = mode;
                    break;
                case Control.Choice:
                    var choice = (int)value;
                    ImGui.SetNextItemWidth(width);
                    changed = ImGui.Combo("##value", ref choice, option.Choices!, option.Choices!.Length);
                    value = choice;
                    break;
                default:
                    changed = Switch(option, ref value, width);
                    break;
            }
            if(changed) Apply(option,c,value);
            return changed;
        }

        private void Apply(Option option, Settings c, float value) {
            option.Write!(c,value);
            if(option.Id == "ChatMuted") ChatQuiet = c.ChatMuted;
        }

        // Reuse the default policies in the main window's Permissions popup.
        internal bool Consent(Settings config) {
            var changed = false;
            var width = Em * 13f;
            var labelWidth = MathF.Max(Em * 7.5f, ImGui.CalcTextSize(AnimOption.Title).X + 2 * Em);
            ImGui.TextUnformatted("Default permissions");
            ImGui.TextDisabled("Individual permissions take priority.");
            foreach(var option in Catalog) {
                if(option.Page != Page.Consent) continue;
                ImGui.PushID(option.Id);
                if(option.Kind == Control.Display) {
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted("Requests");
                } else {
                    var top = ImGui.GetCursorScreenPos();
                    SettingsWindow.IconText(ImGui.GetWindowDrawList(), top + new Vector2(Em / 2, ImGui.GetFrameHeight()/2),
                        PermissionIcon(option.Title), TextColour, 0.9f);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 1.5f * Em);
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(option.Title);
                }
                ImGui.SameLine(labelWidth);
                changed |= ControlFor(option, config, width);
                if(ImGui.IsItemHovered()) PluginTip.Text(option.Tip.Length == 0 ? option.Description : option.Tip);
                ImGui.PopID();
                if(option.Kind == Control.Display) {
                    // (a sound as a request comes in: one of the game's chat sounds)
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted("Request sound");
                    ImGui.SameLine(labelWidth);
                    ImGui.SetNextItemWidth(width);
                    var sound = Math.Clamp(config.ConsentSound, 0, ConsentSounds.Length - 1);
                    if(ImGui.Combo("##requestSound", ref sound, ConsentSounds, ConsentSounds.Length)) { config.ConsentSound = sound; changed = true; PlayConsentSound(sound); }
                    if(ImGui.IsItemHovered()) PluginTip.Text("Plays as a request comes in.\nThe game's chat sounds, <se.1> to <se.16>. Picking one plays it.");
                    ImGui.Separator();
                }
            }
            return changed;
        }
    }
}
