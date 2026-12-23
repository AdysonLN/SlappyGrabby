using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;

namespace GrabbySlappy;

// The Toys window: a hand and what's in it, the toys, then the picked one's look and how it moves - laid out as Signs and Face
// are.
public sealed partial class Plugin {
    internal ToyboxWindow? toyboxWindow;

    /// <summary>A panel's slider: its name at the left, the reset at the right (right-clicking the slider too).
    /// <paramref name="done"/>: let go of, or reset - worth saving.</summary>
    private static bool PanelSlider(string title, ref float value, float min, float max, float initial, string format, string? about, float width, ref bool done) {
        var em = ImGui.GetFontSize();
        ImGui.PushID(title);
        PanelLabel(title);
        ImGui.SetNextItemWidth(width - PanelLabelWidth - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemSpacing.X);
        var number = float.IsFinite(value) ? Math.Clamp(value, min, max) : initial;
        var changed = ImGui.SliderFloat("##level", ref number, min, max, format, ImGuiSliderFlags.AlwaysClamp);
        done |= ImGui.IsItemDeactivatedAfterEdit();
        var reset = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        if(ImGui.IsItemHovered()) PluginTip.Show(title, about, ("Adjust value", "LMB"), ("Reset to default", "RMB"));
        reset |= PanelReset();
        if(reset) number = initial;
        done |= reset;
        ImGui.PopID();
        if(!changed && !reset) return false;
        value = number;
        return true;
    }

    private static float PanelLabelWidth => 6.6f * ImGui.GetFontSize();

    private static void PanelLabel(string title) {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(title);
        ImGui.SameLine(PanelLabelWidth + ImGui.GetStyle().WindowPadding.X);
    }

    private static bool PanelReset() {
        ImGui.SameLine();
        return OptionsWindow.ToolButton("Reset", FontAwesomeIcon.Redo, ImGui.GetFrameHeight(), PanelAccent, true);
    }

    internal sealed class ToyboxWindow : ZoomWindow {
        private static readonly string[] SideNames = { "Left", "Right" };
        // (each hand's label: with nothing in it, then with each toy)
        private static readonly string[][] HandLabels = Array.ConvertAll(SideNames, side => {
            var all = new string[ToyKinds + 1];
            all[0] = side + ": empty";
            for(var k = 0; k < ToyKinds; k++) all[k + 1] = $"{side}: {Toys[k].Name}";
            return all;
        });

        private int hand = 1;             // (the one a picked toy goes in)
        private bool colourDirty;

        public ToyboxWindow(Plugin plugin) : base(plugin, "Toys (Experimental)###GrabbySlappyToybox", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize) { }

        protected override void DrawBody() {
            var p = plugin;
            var config = p.config;
            if(SelfLalafell) { ImGui.TextDisabled("Not for Lalafell."); return; }
            if(!config.DpsOn) { ImGui.TextDisabled("Turn DPS on to use toys."); return; }
            var em = ImGui.GetFontSize();
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var column = MathF.Max(11.6f * em, ImGui.CalcTextSize("Right: Hitachi Wand").X + 3 * em);
            var width = 2 * column + gap;
            var save = false;

            // ---- the hands: which one a toy goes in, and what's in each
            var big = new Vector2(column, ImGui.GetFrameHeight() * 1.6f);
            for(var side = 0; side < 2; side++) {
                if(side == 1) ImGui.SameLine();
                var held = p.toyInHand[side];
                if(SettingsWindow.ActionButton(side == 0 ? "##toyleft" : "##toyright", side == 0 ? FontAwesomeIcon.HandPointLeft : FontAwesomeIcon.HandPointRight,
                    HandLabels[side][held + 1], big, hand == side, PanelAccent, PanelSelection)) {
                    hand = side;
                    if(held >= 0) p.toyPicked = held;
                }
                PanelOutline(hand == side);
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right) && held >= 0) p.HoldToy(held, side);
                if(!ImGui.IsItemHovered()) continue;
                if(held < 0) PluginTip.Show(ToyHandNames[side], "Pick a toy for it below.", ("Select hand", "LMB"));
                else PluginTip.Show(ToyHandNames[side], "Drag the circle on the hand to move it. The arm follows.", ("Select hand", "LMB"), ("Put down", "RMB"));
            }

            // ---- the toys
            PanelHeading("Toys", FontAwesomeIcon.BoxOpen, width);
            var cell = new Vector2(column, ImGui.GetFrameHeight() * 1.14f);
            var shown = 0;
            for(var k = 0; k < ToyKinds; k++) {
                bool inLeft = p.toyInHand[0] == k, inRight = p.toyInHand[1] == k;
                if(ToyHidden(k) && !inLeft && !inRight) continue;
                if(shown++ % 2 == 1) ImGui.SameLine();
                ImGui.PushID(k);
                var here = p.toyInHand[hand] == k;
                if(SettingsWindow.ActionButton("##toy", null, Toys[k].Name, cell, here, PanelAccent, PanelSelection)) { p.toyPicked = k; p.HoldToy(k, hand); }
                PanelOutline(here);
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { p.toyPicked = k; p.HoldToy(k, 1 - hand); }
                if(ImGui.IsItemHovered())
                    PluginTip.Show(Toys[k].Name, null, (here ? "Put down" : hand == 0 ? "Hold in left hand" : "Hold in right hand", "LMB"),
                        (p.toyInHand[1 - hand] == k ? "Put down from the other hand" : "Hold in the other hand", "RMB"));
                // (its colours at the left, the hands it's in at the right - room for both kept beside the name)
                var draw = ImGui.GetWindowDrawList();
                Vector2 min = ImGui.GetItemRectMin(), max = ImGui.GetItemRectMax();
                var dot = new Vector2(min.X + .95f * em, (min.Y + max.Y) / 2);
                draw.AddCircleFilled(dot, .40f * em, ImGui.GetColorU32(new Vector4(p.ToyColor(k), 1)), 20);
                draw.AddCircleFilled(dot, .17f * em, ImGui.GetColorU32(new Vector4(p.ToyAccent(k), 1)), 16);
                draw.AddCircle(dot, .40f * em, ImGui.GetColorU32(new Vector4(1, 1, 1, .35f)), 20);
                if(inLeft || inRight) {
                    var label = inLeft && inRight ? "L R" : inLeft ? "L" : "R";
                    var size = ImGui.CalcTextSize(label);
                    draw.AddText(new Vector2(max.X - .6f * em - size.X, dot.Y - size.Y / 2), ImGui.GetColorU32(SettingsWindow.White), label);
                }
                ImGui.PopID();
            }

            // ---- the one picked: its colours and size - the wand's buzz
            var kind = Math.Clamp(p.toyPicked, 0, ToyKinds - 1);
            if(ToyHidden(kind) && p.toyInHand[0] != kind && p.toyInHand[1] != kind) kind = p.toyPicked = 0;
            var picked = Toys[kind];
            var wand = picked.Form == ToyForm.Wand;
            ImGui.PushID(100 + kind);
            PanelHeading(picked.Name, FontAwesomeIcon.PaintBrush, width);
            PanelLabel("Colour");
            save |= Swatch(kind, false, "Body");
            ImGui.SameLine(0, em);
            save |= Swatch(kind, true, picked.AccentName);
            if(wand) {
                var size = p.ToyLength(kind);
                if(PanelSlider("Size", ref size, .5f, 4f, picked.Size, "%.2fx", null, width, ref save)) { p.SetToyScale(kind, size, false); p.SetToyScale(kind, size, true); }
                var vibe = config.ToyVibe;
                if(PanelSlider("Vibration", ref vibe, 0f, 2f, SettingsDefaults.ToyVibe, vibe <= .001f ? "Off" : "%.2f", "How hard it buzzes.", width, ref save)) config.ToyVibe = vibe;
                // (your own body trembling with a toy on it - the wand, a pair's, the toy remote's: My toys' setting)
                var tremble = config.RemoteToyShake ? Math.Clamp(config.RemoteToyShakeStrength, 0f, 3f) * 100f : 0f;
                if(PanelSlider("Body tremble", ref tremble, 0f, 300f, SettingsDefaults.RemoteToyShake ? SettingsDefaults.RemoteToyShakeStrength * 100f : 0f,
                    tremble < .5f ? "Off" : "%.0f%%", "How much your body trembles with a toy on it.\nShared with the toy remote.", width, ref save)) {
                    config.RemoteToyShake = tremble >= .5f;
                    if(config.RemoteToyShake) config.RemoteToyShakeStrength = Math.Clamp(tremble / 100f, 0f, 3f);
                }
            } else {
                var length = p.ToyLength(kind);
                if(PanelSlider("Length", ref length, .5f, 4f, picked.Size, "%.2fx", null, width, ref save)) p.SetToyScale(kind, length, false);
                var thick = p.ToyWidth(kind);
                if(PanelSlider("Width", ref thick, .5f, 4f, picked.Size, "%.2fx", null, width, ref save)) p.SetToyScale(kind, thick, true);
            }
            ImGui.PopID();

            // ---- how it goes in and out: on or off, its key (pressed on and off, or held), the strokes
            PanelHeading("Motion", FontAwesomeIcon.Running, width);
            var strokes = false;
            foreach(var held in p.toyInHand) strokes |= held >= 0 && Toys[held].Form != ToyForm.Wand;
            var on = p.ToyMotionOn;
            ImGui.BeginDisabled(!strokes && !on);
            if(PanelChoice(on ? "Stop" : "Start", column, on, on ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play)) p.ToggleToyMotion();
            PanelOutline(on);
            ImGui.EndDisabled();
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                PluginTip.Text(strokes ? "Strokes into the nearest spot in reach: yours, a pair's who allows it, or an NPC's." : p.HoldingToys ? "The wand has no strokes. Hold it against someone." : "Hold a toy first.");
            ImGui.SameLine();
            if(PanelChoice(config.ToyMotionToggle ? "Key: Toggle" : "Key: Hold", column, false, FontAwesomeIcon.Keyboard)) { config.ToyMotionToggle = !config.ToyMotionToggle; save = true; }
            PanelOutline(false);
            if(ImGui.IsItemHovered()) PluginTip.Text("Hold: on while the key's held.\nToggle: press once on, once off.");
            PanelLabel("Shortcut");
            p.settingsWindow.BindingButton(24, config.ToyMotionKey, width - PanelLabelWidth - ImGui.GetFrameHeight() - gap);
            ImGui.SameLine();
            ImGui.BeginDisabled(config.ToyMotionKey == 0);
            if(OptionsWindow.ToolButton("Clear shortcut", FontAwesomeIcon.Times, ImGui.GetFrameHeight(), PanelAccent, true)) {
                p.CancelCapture();
                config.ToyMotionKey = 0;
                p.NoteCombos();
                save = true;
            }
            ImGui.EndDisabled();
            if(p.CapturingKey == 24 || p.CaptureMouseGuard > 0) p.settingsWindow.UpdateKeyCapture(config);
            if(!wand || strokes) {
                PanelLabel("Pattern");
                ImGui.SetNextItemWidth(width - PanelLabelWidth - ImGui.GetFrameHeight() - gap);
                var pattern = Math.Clamp(config.ToyPattern, 0, ToyPatternNames.Length - 1);
                var opened = ImGui.BeginCombo("##toypattern", ToyPatternNames[pattern]);
                if(opened) {
                    for(var i = 0; i < ToyPatternNames.Length; i++) {
                        if(ImGui.Selectable(ToyPatternNames[i], i == pattern)) { config.ToyPattern = i; save = true; }
                        if(ImGui.IsItemHovered()) PluginTip.Text(ToyPatternTips[i]);
                    }
                    ImGui.EndCombo();
                } else if(ImGui.IsItemHovered()) PluginTip.Text(ToyPatternTips[pattern]);
                ImGui.PushID("pattern");
                if(PanelReset()) { config.ToyPattern = SettingsDefaults.ToyPattern; save = true; }
                ImGui.PopID();
                PanelSlider("Speed", ref config.ToySpeed, 5f, 150f, SettingsDefaults.ToySpeed, "%.0f / min", null, width, ref save);
                float shallow = config.ToyDepthMin, deep = config.ToyDepth;
                PanelLabel("Depth");
                ImGui.SetNextItemWidth(width - PanelLabelWidth - ImGui.GetFrameHeight() - gap - ImGui.GetStyle().ItemInnerSpacing.X);   // (it's that much wider than told)
                if(ImGui.DragFloatRange2("##toydepth", ref shallow, ref deep, .005f, 0f, 1f, "Min %.2f", "Max %.2f", ImGuiSliderFlags.AlwaysClamp)) {
                    config.ToyDepthMin = Math.Clamp(MathF.Min(shallow, deep), 0f, 1f);
                    config.ToyDepth = Math.Clamp(MathF.Max(deep, .05f), .05f, 1f);
                }
                save |= ImGui.IsItemDeactivatedAfterEdit();
                var reset = ImGui.IsItemClicked(ImGuiMouseButton.Right);
                if(ImGui.IsItemHovered()) PluginTip.Show("Depth", "How far out and how far in each stroke goes.", ("Adjust value", "LMB + drag"), ("Reset to default", "RMB"));
                ImGui.PushID("depth");
                if(PanelReset() || reset) { (config.ToyDepthMin, config.ToyDepth) = (SettingsDefaults.ToyDepthMin, SettingsDefaults.ToyDepth); save = true; }
                ImGui.PopID();
                PanelSlider("Arch", ref config.ToyArch, 0f, 1f, SettingsDefaults.ToyArch, config.ToyArch < .01f ? "Straight" : "%.2f", "How much it may bend on its way in.", width, ref save);
            }

            // ---- the hand's place, and all of it put away
            ImGui.Spacing();
            var now = p.toyInHand[hand];
            ImGui.BeginDisabled(now < 0);
            if(OptionsWindow.ToolButton("Reset position", FontAwesomeIcon.Redo, column, PanelAccent, hint: hand == 0 ? "Put the left hand back where it comes." : "Put the right hand back where it comes.")) p.ResetToyHand(now, hand);
            PanelOutline(false);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(!p.HoldingToys);
            if(OptionsWindow.ToolButton("Put down", FontAwesomeIcon.HandPaper, column, SettingsWindow.Coral, hint: "Put down what's in both hands.")) p.toyInHand[0] = p.toyInHand[1] = -1;
            PanelOutline(false);
            ImGui.EndDisabled();

            if(colourDirty && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) { colourDirty = false; save = true; }
            if(save) p.Save();
        }

        /// <summary>One of a toy's two colours: clicked, the ones to pick from.</summary>
        private bool Swatch(int kind, bool accent, string name) {
            var p = plugin;
            var id = accent ? "##accent" : "##main";
            var popup = accent ? "##accentcolours" : "##maincolours";
            var size = new Vector2(ImGui.GetFrameHeight());
            var clicked = ImGui.ColorButton(id, new Vector4(accent ? p.ToyAccent(kind) : p.ToyColor(kind), 1), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop, size);
            var over = ImGui.IsItemHovered();
            ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
            ImGui.TextUnformatted(name);
            clicked |= ImGui.IsItemClicked();
            if(over || ImGui.IsItemHovered()) PluginTip.Action("Change colour");
            if(clicked) ImGui.OpenPopup(popup);
            if(!PluginTip.BeginPopup(popup)) return false;
            var changed = ColourRow(name, kind, accent, accent ? Toys[kind].Accent : Toys[kind].Color);
            PluginTip.EndPopup();
            return changed;
        }

        // (skin tones, pinks and a few more - and any colour at all in Dalamud's own picker)
        private static readonly (string Name, Vector3 Colour)[] Presets = {
            ("Pale", new(0.96f, 0.84f, 0.76f)), ("Fair", new(0.92f, 0.74f, 0.62f)), ("Tan", new(0.80f, 0.58f, 0.42f)),
            ("Brown", new(0.58f, 0.38f, 0.25f)), ("Dark", new(0.33f, 0.21f, 0.14f)),
            ("Light pink", new(1f, 0.76f, 0.83f)), ("Pink", new(1f, 0.46f, 0.68f)), ("Hot pink", new(1f, 0.18f, 0.55f)),
            ("Purple", new(0.58f, 0.38f, 0.92f)), ("Blue", new(0.30f, 0.55f, 0.95f)), ("Black", new(0.07f, 0.07f, 0.08f)), ("White", new(0.94f, 0.94f, 0.95f)),
        };

        private bool ColourRow(string label, int kind, bool accent, Vector3 fallback) {
            var p = plugin;
            var scale = UiScale;
            var now = accent ? p.ToyAccent(kind) : p.ToyColor(kind);
            var changed = false;
            ImGui.PushID(accent ? "accent" : "main");
            ImGui.TextUnformatted(label);
            var size = new Vector2(ImGui.GetFrameHeight());
            for(var i = 0; i < Presets.Length; i++) {
                if(i > 0) ImGui.SameLine(0, 3 * scale);
                var (name, colour) = Presets[i];
                var at = ImGui.GetCursorScreenPos();
                ImGui.PushID(i);
                if(ImGui.ColorButton("##preset", new Vector4(colour, 1), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoPicker, size)) {
                    p.SetToyColor(kind, colour, accent);
                    changed = true;
                }
                ImGui.PopID();
                if(ImGui.IsItemHovered()) PluginTip.Text(name);
                // (the one it is: a white line round it, a dark one inside - seen on any colour)
                if(Vector3.Distance(colour, now) >= .01f) continue;
                var draw = ImGui.GetWindowDrawList();
                draw.AddRect(at + new Vector2(scale), at + size - new Vector2(scale), ImGui.GetColorU32(new Vector4(0, 0, 0, .7f)), 0, 0, scale);
                draw.AddRect(at - new Vector2(scale), at + size + new Vector2(scale), ImGui.GetColorU32(PanelAccent), 0, 0, 1.5f * scale);
            }
            ImGui.SameLine(0, 8 * scale);
            var custom = ImGuiComponents.ColorPickerWithPalette(accent ? 2 : 1, "Custom colour", new Vector4(now, 1), ImGuiColorEditFlags.NoAlpha);
            var picked = new Vector3(custom.X, custom.Y, custom.Z);
            if(Vector3.Distance(picked, now) > .001f) { p.SetToyColor(kind, picked, accent); colourDirty = true; }
            ImGui.SameLine();
            if(OptionsWindow.ToolButton("Reset", FontAwesomeIcon.Redo, ImGui.GetFrameHeight(), PanelAccent, true, "Reset colour")) { p.SetToyColor(kind, fallback, accent); changed = true; }
            ImGui.PopID();
            return changed;
        }
    }
}
