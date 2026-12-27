using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

/// <summary>Shared ImGui slider, label, and reset-button helpers for uniform plugin control panels.</summary>
internal static class ToyPanel {
    /// <summary>A panel's slider: its name at the left, the reset at the right (right-clicking the slider too).
    /// <paramref name="done"/>: let go of, or reset - worth saving.</summary>
    internal static bool PanelSlider(string title, ref float value, float min, float max, float initial, string format, string? about, float width, ref bool done) {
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

    internal static float PanelLabelWidth => 6.6f * ImGui.GetFontSize();

    internal static void PanelLabel(string title) {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(title);
        ImGui.SameLine(PanelLabelWidth + ImGui.GetStyle().WindowPadding.X);
    }

    internal static bool PanelReset() {
        ImGui.SameLine();
        return Look.ToolButton("Reset", FontAwesomeIcon.Redo, ImGui.GetFrameHeight(), Look.PanelAccent, true);
    }
}

// The Toys window: a hand and what's in it, the toys, then the picked one's look and how it moves - laid out as Signs and Face
// are.
internal sealed class ToyboxWindow : ZoomWindow {
    private readonly Settings config;
    private readonly Action Save;
    private readonly Toybox box;
    private readonly ToyPosing posing;
    private readonly HandleScreen handleScreen;
    private readonly MouseOwner mouseOwner;
    private readonly HandleGhost handleGhost;
    private readonly Grabbing grabbing;
    private readonly Keys keys;
    private readonly KeyBindings bindings;
    private readonly Window remote;                 // (the toy remote's)
    private int toyPicked;                          // (the Toybox: the toy whose colours and size are shown)

    private static readonly string[] SideNames = { "Left", "Right" };
    // (each hand's label: with nothing in it, then with each toy)
    private static readonly string[][] HandLabels = Array.ConvertAll(SideNames, side => {
        var all = new string[ToyCount + 1];
        all[0] = side + ": empty";
        for(var k = 0; k < ToyCount; k++) all[k + 1] = $"{side}: {Toys[k].Name}";
        return all;
    });

    private int hand = 1;             // (the one a picked toy goes in)
    private bool colourDirty;

    internal ToyboxWindow(Settings config, Action Save, Toybox box, ToyPosing posing, HandleScreen handleScreen, MouseOwner mouseOwner, HandleGhost handleGhost, Grabbing grabbing, Keys keys, KeyBindings bindings, Window remote)
        : base("Toys (Experimental)###GrabbySlappyToybox", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize) {
        this.config = config;
        this.Save = Save;
        this.box = box;
        this.posing = posing;
        this.handleScreen = handleScreen;
        this.mouseOwner = mouseOwner;
        this.handleGhost = handleGhost;
        this.grabbing = grabbing;
        this.keys = keys;
        this.bindings = bindings;
        this.remote = remote;
    }

    protected override void DrawBody() {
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
            var held = box.HeldIn(side);
            if(Look.ActionButton(side == 0 ? "##toyleft" : "##toyright", side == 0 ? FontAwesomeIcon.HandPointLeft : FontAwesomeIcon.HandPointRight,
                HandLabels[side][held + 1], big, hand == side, Look.PanelAccent, Look.PanelSelection)) {
                hand = side;
                if(held >= 0) toyPicked = held;
            }
            Look.PanelOutline(hand == side);
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right) && held >= 0) box.Hold(held, side);
            if(!ImGui.IsItemHovered()) continue;
            if(held < 0) PluginTip.Show(ToyHandNames[side], "Pick a toy for it below.", ("Select hand", "LMB"));
            else PluginTip.Show(ToyHandNames[side], "Drag the hand to move it.\nPush the toy in by hand, or start Motion.", ("Select hand", "LMB"), ("Put down", "RMB"));
        }

        // ---- the toys
        Look.PanelHeading("Toys", FontAwesomeIcon.BoxOpen, width);
        var cell = new Vector2(column, ImGui.GetFrameHeight() * 1.14f);
        var shown = 0;
        for(var k = 0; k < ToyCount; k++) {
            bool inLeft = box.HeldIn(0) == k, inRight = box.HeldIn(1) == k;
            if(ToyHidden(k) && !inLeft && !inRight) continue;
            if(shown++ % 2 == 1) ImGui.SameLine();
            ImGui.PushID(k);
            var here = box.HeldIn(hand) == k;
            if(Look.ActionButton("##toy", null, Toys[k].Name, cell, here, Look.PanelAccent, Look.PanelSelection)) { toyPicked = k; box.Hold(k, hand); }
            Look.PanelOutline(here);
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { toyPicked = k; box.Hold(k, 1 - hand); }
            if(ImGui.IsItemHovered())
                PluginTip.Show(Toys[k].Name, null, (here ? "Put down" : hand == 0 ? "Hold in left hand" : "Hold in right hand", "LMB"),
                    (box.HeldIn(1 - hand) == k ? "Put down from the other hand" : "Hold in the other hand", "RMB"));
            // (its colours at the left, the hands it's in at the right - room for both kept beside the name)
            var draw = ImGui.GetWindowDrawList();
            Vector2 min = ImGui.GetItemRectMin(), max = ImGui.GetItemRectMax();
            var dot = new Vector2(min.X + .95f * em, (min.Y + max.Y) / 2);
            draw.AddCircleFilled(dot, .40f * em, ImGui.GetColorU32(new Vector4(box.ToyColor(k), 1)), 20);
            draw.AddCircleFilled(dot, .17f * em, ImGui.GetColorU32(new Vector4(box.ToyAccent(k), 1)), 16);
            draw.AddCircle(dot, .40f * em, ImGui.GetColorU32(new Vector4(1, 1, 1, .35f)), 20);
            if(inLeft || inRight) {
                var label = inLeft && inRight ? "L R" : inLeft ? "L" : "R";
                var size = ImGui.CalcTextSize(label);
                draw.AddText(new Vector2(max.X - .6f * em - size.X, dot.Y - size.Y / 2), ImGui.GetColorU32(Look.White), label);
            }
            ImGui.PopID();
        }

        // ---- the toy remote: its own window (a DPS way - gone with 18+ options out of sight)
        if(AdultOptions.AdultShown(config)) {
            if(Look.PanelChoice("Toy remote", width, remote.IsOpen, FontAwesomeIcon.MobileAlt)) remote.Toggle();
            Look.PanelOutline(remote.IsOpen);
            if(ImGui.IsItemHovered()) PluginTip.Text("Buzz a pair's toys from your phone, or set up your own for theirs.\nAlso /slappy remote.");
        }

        // ---- the one picked: its colours and size - the wand's buzz
        var kind = Math.Clamp(toyPicked, 0, ToyCount - 1);
        if(ToyHidden(kind) && box.HeldIn(0) != kind && box.HeldIn(1) != kind) kind = toyPicked = 0;
        var picked = Toys[kind];
        var wand = picked.Form == ToyForm.Wand;
        ImGui.PushID(100 + kind);
        Look.PanelHeading(picked.Name, FontAwesomeIcon.PaintBrush, width);
        PanelLabel("Colour");
        save |= Swatch(kind, false, "Body");
        ImGui.SameLine(0, em);
        save |= Swatch(kind, true, picked.AccentName);
        if(wand) {
            var size = box.ToyLength(kind);
            if(PanelSlider("Size", ref size, .5f, 4f, picked.Size, "%.2fx", null, width, ref save)) { box.SetToyScale(kind, size, false); box.SetToyScale(kind, size, true); }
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
            var length = box.ToyLength(kind);
            if(PanelSlider("Length", ref length, .5f, 4f, picked.Size, "%.2fx", null, width, ref save)) box.SetToyScale(kind, length, false);
            var thick = box.ToyWidth(kind);
            if(PanelSlider("Width", ref thick, .5f, 4f, picked.Size, "%.2fx", null, width, ref save)) box.SetToyScale(kind, thick, true);
        }
        ImGui.PopID();

        // ---- how it goes in and out: on or off, its key (pressed on and off, or held), the strokes
        Look.PanelHeading("Motion", FontAwesomeIcon.Running, width);
        var strokes = false;
        foreach(var held in box.Hands) strokes |= held >= 0 && Toys[held].Form != ToyForm.Wand;
        var on = box.MotionOn;
        ImGui.BeginDisabled(!strokes && !on);
        if(Look.PanelChoice(on ? "Stop" : "Start", column, on, on ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play)) box.ToggleToyMotion();
        Look.PanelOutline(on);
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            PluginTip.Text(strokes ? "Strokes into the nearest spot in reach: yours, a pair's who allows it, or an NPC's.\nDrag the hand to change the angle and depth. Rotate it to bend the toy." : box.Holds ? "The wand has no strokes. Hold it against someone." : "Hold a toy first.");
        ImGui.SameLine();
        if(Look.PanelChoice(config.ToyMotionToggle ? "Key: Toggle" : "Key: Hold", column, false, FontAwesomeIcon.Keyboard)) { config.ToyMotionToggle = !config.ToyMotionToggle; save = true; }
        Look.PanelOutline(false);
        if(ImGui.IsItemHovered()) PluginTip.Text("Hold: on while the key's held.\nToggle: press once on, once off.");
        PanelLabel("Shortcut");
        bindings.BindingButton(24, config.ToyMotionKey, width - PanelLabelWidth - ImGui.GetFrameHeight() - gap);
        ImGui.SameLine();
        ImGui.BeginDisabled(config.ToyMotionKey == 0);
        if(Look.ToolButton("Clear shortcut", FontAwesomeIcon.Times, ImGui.GetFrameHeight(), Look.PanelAccent, true)) {
            keys.Cancel();
            config.ToyMotionKey = 0;
            keys.NoteCombos();
            save = true;
        }
        ImGui.EndDisabled();
        if((keys.Capturing == 24 || keys.CaptureMouseGuard > 0) && keys.UpdateKeyCapture(config)) Save();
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
            if(ImGui.IsItemHovered()) PluginTip.Show("Depth", "How far out and how far in each stroke goes.\nDragging the hand closer or further moves both.", ("Adjust value", "LMB + drag"), ("Reset to default", "RMB"));
            ImGui.PushID("depth");
            if(PanelReset() || reset) { (config.ToyDepthMin, config.ToyDepth) = (SettingsDefaults.ToyDepthMin, SettingsDefaults.ToyDepth); save = true; }
            ImGui.PopID();
        }

        // ---- the hand's place, and all of it put away
        ImGui.Spacing();
        var now = box.HeldIn(hand);
        ImGui.BeginDisabled(now < 0);
        if(Look.ToolButton("Reset position", FontAwesomeIcon.Redo, column, Look.PanelAccent, hint: hand == 0 ? "Put the left hand back where it comes." : "Put the right hand back where it comes.")) box.ResetToyHand(now, hand);
        Look.PanelOutline(false);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!box.Holds);
        if(Look.ToolButton("Put down", FontAwesomeIcon.HandPaper, column, Look.Coral, hint: "Put down what's in both hands.")) box.PutAway();
        Look.PanelOutline(false);
        ImGui.EndDisabled();

        if(colourDirty && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) { colourDirty = false; save = true; }
        if(save) Save();
    }

    /// <summary>One of a toy's two colours: clicked, the ones to pick from.</summary>
    private bool Swatch(int kind, bool accent, string name) {
        var id = accent ? "##accent" : "##main";
        var popup = accent ? "##accentcolours" : "##maincolours";
        var size = new Vector2(ImGui.GetFrameHeight());
        var clicked = ImGui.ColorButton(id, new Vector4(accent ? box.ToyAccent(kind) : box.ToyColor(kind), 1), ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop, size);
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
        var scale = UiScale;
        var now = accent ? box.ToyAccent(kind) : box.ToyColor(kind);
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
                box.SetToyColor(kind, colour, accent);
                changed = true;
            }
            ImGui.PopID();
            if(ImGui.IsItemHovered()) PluginTip.Text(name);
            // (the one it is: a white line round it, a dark one inside - seen on any colour)
            if(Vector3.Distance(colour, now) >= .01f) continue;
            var draw = ImGui.GetWindowDrawList();
            draw.AddRect(at + new Vector2(scale), at + size - new Vector2(scale), ImGui.GetColorU32(new Vector4(0, 0, 0, .7f)), 0, 0, scale);
            draw.AddRect(at - new Vector2(scale), at + size + new Vector2(scale), ImGui.GetColorU32(Look.PanelAccent), 0, 0, 1.5f * scale);
        }
        ImGui.SameLine(0, 8 * scale);
        var custom = ImGuiComponents.ColorPickerWithPalette(accent ? 2 : 1, "Custom colour", new Vector4(now, 1), ImGuiColorEditFlags.NoAlpha);
        var picked = new Vector3(custom.X, custom.Y, custom.Z);
        if(Vector3.Distance(picked, now) > .001f) { box.SetToyColor(kind, picked, accent); colourDirty = true; }
        ImGui.SameLine();
        if(Look.ToolButton("Reset", FontAwesomeIcon.Redo, ImGui.GetFrameHeight(), Look.PanelAccent, true, "Reset colour")) { box.SetToyColor(kind, fallback, accent); changed = true; }
        ImGui.PopID();
        return changed;
    }

    // ---------------------------------------------------------------- the hand's handles (yours, while the Toybox is open - gone once Motion's on)

    internal void DrawToyGizmos() {
        if(!IsOpen || GameGui.GameUiHidden || SelfActor() is not { } me ||
           !Root(me.Address, out var rootAt, out var rootTurn, out var rootScale)) {
            mouseOwner.End(MouseOwner.Kind.Toy);
            return;
        }
        var io = ImGui.GetIO();
        var scale = UiScale;
        var anyHeld = false;
        for(var side = 0; side < 2; side++) {
            var kind = box.HeldIn(side);
            if(kind < 0 || posing.HandleOf(me.Address, side) is not { } run || renderFrame - run.GizmoFrame > 3 || run.GizmoLength < 0.001f) continue;
            var frame = Quaternion.Normalize(rootTurn * run.GizmoHeading);
            var edit = box.MyToyEdit(kind, side);
            var handAt = rootAt + Vector3.Transform(run.GizmoAt * rootScale, rootTurn);
            anyHeld |= Handle(side, handAt, 22f * scale, 0xFF40D8FF);

            bool Handle(int s, Vector3 world, float radius, uint lit) {
                if(!GameGui.WorldToScreen(world, out var screen)) return false;
                var handle = new MouseOwner.Handle(MouseOwner.Kind.Toy, me.Address, s);
                var mine = mouseOwner.Owns(handle);
                // (the hand itself lit, the preview on - else a circle; either only while the mouse is near)
                var off = Vector2.Distance(io.MousePos, screen) - radius;
                var ownHand = handleGhost.HandleReady(me.Address, s, PosePart.Hand) && handleGhost.MouseOffHand(me.Address, s, io.MousePos, out off);
                var circle = !ownHand || !handleGhost.HandleSeen(me.Address, s, PosePart.Hand);
                if(!mine && off > 50 * scale) return false;
                if(ownHand) {
                    handleGhost.LightHandle(me.Address, s, PosePart.Hand, off, off <= 3 * scale, mine);
                    if(!mine && off > 3 * scale && !circle) return false;
                }
                // (what takes the mouse: under it, on the hand)
                ImGui.SetNextWindowPos((ownHand && (mine || off <= 3 * scale) ? io.MousePos : screen) - new Vector2(radius), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(radius * 2), ImGuiCond.Always);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse;
                var held = false;
                var hovered = false;
                if(ImGui.Begin($"##toygizmo{s}", flags) && mouseOwner.Allows(handle)) {
                    ImGui.InvisibleButton("##handle", new Vector2(radius * 2), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
                    hovered = ImGui.IsItemHovered();
                    if(ImGui.IsItemActivated() && mouseOwner.TryTake(handle, right: !ImGui.IsMouseClicked(ImGuiMouseButton.Left))) mine = true;
                    held = ImGui.IsItemActive() && mine;
                    if(hovered || held) {
                        mouseOwner.BlockGrab();
                        if(run.DepthSpan > 0f) PluginTip.Show("Toy hand", "Drag round for the angle, closer or further for the depth.", ("Move", "LMB + drag"), ("Bend", "RMB + drag"), ("Roll", "Shift + RMB"), ("Depth", "Wheel"));
                        else PluginTip.Show("Toy hand", "Push it in by hand, or start Motion.", ("Move", "LMB + drag"), ("Rotate", "RMB + drag"), ("Roll", "Shift + RMB"), ("Closer or further", "Wheel"));
                    }
                    if(held && io.MouseDelta != Vector2.Zero) {
                        // (taken from where the hand really is, and the arm going by itself from now on)
                        var first = mouseOwner.TakeFirstMove(handle);
                        edit = edit with { Move = first ? posing.TakenMove(me.Address, s, edit.Move) : edit.Move, Elbow = Vector3.Zero };
                        if(!mouseOwner.Right) {
                            if(handleScreen.ScreenMove(world, io.MouseDelta, out var move)) MoveToyHand(run, kind, s, edit, move, rootTurn, rootScale, first);
                        } else if(handleScreen.ScreenWays(world, out var right, out var down)) {
                            var camRight = Vector3.Normalize(right);
                            var sight = Vector3.Normalize(Vector3.Cross(right, down));
                            var up = Vector3.Transform(Vector3.UnitY, frame);
                            var degrees = MathF.PI / 180 * 0.45f;
                            var turn = io.KeyShift
                                ? Quaternion.CreateFromAxisAngle(sight, io.MouseDelta.X * degrees)
                                : Quaternion.CreateFromAxisAngle(up, io.MouseDelta.X * degrees) * Quaternion.CreateFromAxisAngle(camRight, io.MouseDelta.Y * degrees);
                            var inBody = Quaternion.Inverse(frame) * turn * frame;
                            box.SetMyToyEdit(kind, s, edit with { Turn = Quaternion.Normalize(inBody * edit.Turn) });
                        }
                    } else if(hovered && io.MouseWheel != 0 && CameraPosition(out var camera) && (world - camera).LengthSquared() > 1e-6f) {
                        if(run.DepthSpan > 0f) (config.ToyDepthMin, config.ToyDepth) = ShiftDepth(config.ToyDepthMin, config.ToyDepth, io.MouseWheel * 0.04f);
                        else MoveToyHand(run, kind, s, edit with { Move = posing.TakenMove(me.Address, s, edit.Move), Elbow = Vector3.Zero }, Vector3.Normalize(world - camera) * (io.MouseWheel * 0.02f), rootTurn, rootScale, true);
                        Save();
                    }
                }
                ImGui.End();
                ImGui.PopStyleVar();
                if(!circle) return held;
                var draw = ImGui.GetForegroundDrawList();
                draw.AddCircleFilled(screen, radius, held ? (lit & 0x00FFFFFFu) | 0x70000000u : hovered ? 0x50FFFFFFu : 0x30FFFFFFu);
                draw.AddCircle(screen, radius, held || hovered ? lit : 0xE0FFFFFFu, 0, 2.5f * scale);
                return held;
            }
        }
        if(!anyHeld) mouseOwner.End(MouseOwner.Kind.Toy);
        // (the elbows: once no hand's under the mouse)
        for(var side = 0; side < 2; side++) {
            var kind = box.HeldIn(side);
            if(kind < 0 || posing.HandleOf(me.Address, side) is not { } run) continue;
            var edit = box.MyToyEdit(kind, side);
            if(grabbing.ElbowHandle("toy", me.Address, side, run.Joints, edit.Swing, false, out var swing)) box.SetMyToyEdit(kind, side, edit with { Swing = swing, Elbow = Vector3.Zero });
        }
    }

    /// <summary>A toy's hand moved (world). In motion: round the spot - and nearer it or further off, the strokes deeper or
    /// shallower, as wide as they are.</summary>
    private void MoveToyHand(ToyPosing.Handle run, int kind, int side, SignEditData edit, Vector3 move, Quaternion rootTurn, Vector3 rootScale, bool first) {
        if(run.DepthSpan > 0f) {
            // (from where the motion has the hand: the same line to the spot as where it was put, only nearer - what's dragged is
            // what moves)
            if(first) edit = edit with { Move = edit.Move + Vector3.Transform(run.GripNow - run.GripHeld, Quaternion.Inverse(run.GizmoHeading)) / MathF.Max(run.GizmoLength, 0.001f) };
            var inModel = Vector3.Transform(move, Quaternion.Inverse(rootTurn)) / rootScale;
            var nearer = Vector3.Dot(inModel, run.Approach);
            (config.ToyDepthMin, config.ToyDepth) = ShiftDepth(config.ToyDepthMin, config.ToyDepth, nearer / run.DepthSpan);
            move -= Vector3.Transform(run.Approach * nearer * rootScale, rootTurn);
        }
        box.SetMyToyEdit(kind, side, edit with { Move = edit.Move + ToyInBody(run, move, rootTurn, rootScale) });
    }

    private static Vector3 ToyInBody(ToyPosing.Handle run, Vector3 worldMove, Quaternion rootTurn, Vector3 rootScale) {
        var model = Vector3.Transform(worldMove, Quaternion.Inverse(rootTurn)) / rootScale;
        return Vector3.Transform(model, Quaternion.Inverse(run.GizmoHeading)) / MathF.Max(run.GizmoLength, 0.001f);
    }
}
