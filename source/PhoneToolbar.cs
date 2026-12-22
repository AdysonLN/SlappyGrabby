using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private static bool PhoneButton(string label, Vector2 size, bool selected = false) {
        if(selected) {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.43f, .29f, .68f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.54f, .4f, .8f, 1));
        }
        var pressed = ImGui.Button(label, size);
        if(selected) ImGui.PopStyleColor(2);
        return pressed;
    }

    private static bool PhoneIcon(FontAwesomeIcon icon, string id, float size, bool active = false) {
        SharpFonts.PushIcon();
        var pressed = PhoneButton(icon.ToIconString() + "##phone" + id, new Vector2(size), active);
        ImGui.PopFont();
        return pressed;
    }

    /// <summary>A button with a small picture left of its name: drawn round a point, this big.</summary>
    private static bool PhoneLabelled(string id, string label, Vector2 size, bool selected, Action<ImDrawListPtr, Vector2, float> picture) {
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

    private static Action<ImDrawListPtr, Vector2, float> PhonePicture(FontAwesomeIcon icon) => (draw, centre, em) => {
        SharpFonts.PushIcon();
        var glyph = icon.ToIconString();
        draw.AddText(centre - ImGui.CalcTextSize(glyph) / 2, ImGui.GetColorU32(ImGuiCol.Text), glyph);
        ImGui.PopFont();
    };

    /// <summary>The shot's shape, as wide and tall as it is.</summary>
    private void ShapePicture(ImDrawListPtr draw, Vector2 centre, float em) {
        var aspect = PhoneShapes[PhoneShapeNow].Aspect;
        if(aspect == 0) aspect = Math.Clamp(phoneAspect, .3f, 4);
        var half = (aspect >= 1 ? new Vector2(em, em / aspect) : new Vector2(em * aspect, em)) / 2;
        draw.AddRect(centre - half, centre + half, ImGui.GetColorU32(ImGuiCol.Text), 1.5f * UiScale, ImDrawFlags.None, 1.4f * UiScale);
    }

    /// <summary>Noughts and crosses' lines.</summary>
    private static void GridPicture(ImDrawListPtr draw, Vector2 centre, float em) {
        var colour = ImGui.GetColorU32(ImGuiCol.Text);
        var half = .46f * em;
        var third = half / 3;
        for(var side = -1; side <= 1; side += 2) {
            draw.AddLine(centre + new Vector2(side * third, -half), centre + new Vector2(side * third, half), colour, 1.4f * UiScale);
            draw.AddLine(centre + new Vector2(-half, side * third), centre + new Vector2(half, side * third), colour, 1.4f * UiScale);
        }
    }

    private float crowdButtonAt;   // (the Group button's middle: its list drops from there)

    private void DrawPhoneToolbar() {
        settingsWindow.UpdateKeyCapture(config);   // (the aim key can be set from the bar: taken here too with the settings shut)
        var viewport = ImGui.GetMainViewport();
        var scale = UiScale;
        var pad = 10 * scale;
        var gap = 5 * scale;
        var height = MathF.Ceiling(MathF.Max(31 * scale, ImGui.GetFontSize() + 10 * scale));
        var unit = MathF.Max(76 * scale, ImGui.CalcTextSize("Settings").X + 1.35f * ImGui.GetFontSize() + 13 * scale);
        unit = MathF.Min(unit, (viewport.Size.X - 2 * pad - 8 * gap - 2 * height) / 7);
        var size = new Vector2(7 * unit + 2 * height + 8 * gap + 2 * pad, 2 * (height + pad) + gap * 3);
        var home = viewport.Pos + new Vector2((viewport.Size.X - size.X) / 2, viewport.Size.Y - size.Y - 26 * scale);
        Vector2 Keep(Vector2 p) => Vector2.Clamp(p, viewport.Pos, viewport.Pos + viewport.Size - size);
        var at = Keep(phoneBarDrag ?? (config.PhoneBarAt is { } share ? viewport.Pos + share * viewport.Size : home));
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 15 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 7 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, (height - ImGui.GetFontSize()) / 2));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(gap));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(.055f, .055f, .09f, .96f));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.15f, .15f, .21f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.28f, .25f, .39f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.36f, .24f, .56f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(.11f, .11f, .16f, 1));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(.96f, .95f, 1, 1));
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav;
        // (held anywhere on the bar - its buttons too - and dragged: the bar moves; the stick's own hold is the camera's)
        var io = ImGui.GetIO();
        if(phoneBarPress is { } press && ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            if(!phoneBarMoving && Vector2.Distance(io.MousePos, press) > io.MouseDragThreshold) phoneBarMoving = true;
            if(phoneBarMoving) phoneBarDrag = Keep(phoneBarPressAt + io.MousePos - press);
        } else if(phoneBarPress != null) {
            if(phoneBarDrag is { } dropped) {
                config.PhoneBarAt = (Keep(dropped) - viewport.Pos) / viewport.Size;
                Save();
            }
            phoneBarPress = null;
            phoneBarDrag = null;
        }
        if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) phoneBarMoving = false;
        if(ImGui.Begin("##slappyphone", flags)) {
            if(ImGui.IsMouseClicked(ImGuiMouseButton.Left) && ImGui.IsWindowHovered()) {
                phoneBarPress = io.MousePos;
                phoneBarPressAt = at;
            }
            if(phoneBarMoving) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            // (moving: the buttons let go of - the one held isn't clicked as the mouse comes up)
            ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1f);
            ImGui.BeginDisabled(phoneBarMoving);
            var tab = new Vector2(unit, height);
            var canSwap = PhoneHandCanSwap;
            ImGui.BeginDisabled(!canSwap);
            if(PhoneButton(config.PhoneRightHand ? "R" : "L", new Vector2(height))) {
                config.PhoneRightHand = !config.PhoneRightHand;
                Save();
            }
            ImGui.EndDisabled();
            if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text(canSwap ? "Switch the hand holding the phone." : "Your other hand is holding someone. Let go to switch hands.");
            ImGui.SameLine();
            // (one button for the three: the next one with each click)
            if(PhoneLabelled("mode", phoneCam switch { 0 => "Selfie", 1 => "Back", _ => "Me" }, tab, true, PhonePicture(FontAwesomeIcon.Camera))) phoneCam = (phoneCam + 1) % 3;
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) phoneCam = (phoneCam + 2) % 3;
            if(ImGui.IsItemHovered()) PluginTip.Show(phoneCam switch { 0 => "Selfie", 1 => "Back", _ => "Me" }, phoneCam switch {
                0 => "Drag to orbit. Scroll to bring the phone closer or further - on the stick, to change its length." + (config.PhoneAimKey == 0 ? "" :
                    $"\nHold {ComboLabel(config.PhoneAimKey)} to aim or tap to center."),
                1 => "Look through the rear lens. Scroll to zoom.",
                _ => "See yourself holding the phone."
            }, ("Next camera", "LMB"), ("Last camera", "RMB"));
            ImGui.SameLine();
            if(PhoneLabelled("crowd", "Group", tab, crowdOpen || crowdNow.Length > 0, PhonePicture(FontAwesomeIcon.Users))) { crowdOpen = !crowdOpen; crowdLookedFor = default; }
            crowdButtonAt = (ImGui.GetItemRectMin().X + ImGui.GetItemRectMax().X) / 2;
            if(ImGui.IsItemHovered()) PluginTip.Text("People around: have them look at the camera. Only you see it.");
            ImGui.SameLine();
            PhoneTextButton(tab);
            ImGui.SameLine();
            // (in the bar's middle)
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(.55f, .13f, .17f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(.72f, .2f, .24f, 1));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(.84f, .28f, .31f, 1));
            if(PhoneButton("Reset", tab)) ResetPhoneFraming();
            ImGui.PopStyleColor(3);
            if(ImGui.IsItemHovered()) PluginTip.Text("Reset the camera: its angle, distance, zoom and framing.");
            ImGui.SameLine();
            ImGui.BeginDisabled(phoneCam == 2);
            PhoneShapeButton(tab);
            ImGui.SameLine();
            if(PhoneLabelled("grid", "Grid", tab, config.PhoneGrid, GridPicture)) { config.PhoneGrid = !config.PhoneGrid; Save(); }
            ImGui.SameLine();
            if(PhoneLabelled("settings", "Settings", tab, false, PhonePicture(FontAwesomeIcon.Cog))) ImGui.OpenPopup("##phoneFrame");
            DrawPhoneFraming();
            ImGui.EndDisabled();
            ImGui.SameLine();
            var close = PhoneIcon(FontAwesomeIcon.Times, "close", height);
            if(ImGui.IsItemHovered()) PluginTip.Text("Put the phone away");
            var line = ImGui.GetCursorScreenPos() + new Vector2(0, gap * .5f);
            ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(size.X - pad * 2, 0), 0x33FFFFFF);
            ImGui.SetCursorPosY(pad + height + 3 * gap);
            DrawTorchButton(new Vector2(height));
            ImGui.SameLine();
            PhoneCaseButton(height);
            ImGui.SameLine();
            DrawPhonePoses(height, unit);
            ImGui.EndDisabled();
            ImGui.PopStyleVar();
            if(ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) {
                phoneBarDrag = config.PhoneBarAt = null;
                phoneBarPress = null;
                Save();
            }
            if(close && !phoneBarMoving) PutPhoneAway();
        }
        var bar = ImGui.GetWindowPos();
        ImGui.End();
        DrawPhoneStick(bar, size, viewport);
        var top = phoneCam != 2 ? DrawPhoneZoom(bar, size, viewport, pad, height, at) : bar.Y;
        var zoomUnder = phoneCam != 2 && top >= bar.Y;
        var photo = DrawPhotoButton(bar, size, top, viewport, pad, height, zoomUnder);
        DrawCrowdList(bar, size, top, viewport, pad, height, photo, zoomUnder);
        ImGui.PopStyleColor(6);
        ImGui.PopStyleVar(5);
        if(phoneCam == 0) DrawAimNote(new Vector2(bar.X + pad, top));
    }

    private float PhoneZoomFov(float zoom) =>
        2 * MathF.Atan(MathF.Tan(.5f * Math.Clamp(config.PhoneFovStart, .05f, 2.5f)) / MathF.Max(.01f, zoom));
    private const float PhoneZoomLeast = .5f, PhoneZoomMost = 10f;
    private static readonly float[] PhoneZoomMarks = { .5f, 1, 2, 3, 5, 10 };

    private static float PhoneZoomTall(float pad, float height) => MathF.Ceiling(height * .62f) + MathF.Ceiling(ImGui.GetFontSize() * .82f) + pad * 1.2f + 3 * UiScale;

    /// <summary>The zoom: a strip above the bar (no room there: under it), 0.5x to 10x - 1x the view it comes out with.
    /// Its top's handed back: the aim key's note goes above it.</summary>
    private float DrawPhoneZoom(Vector2 bar, Vector2 barSize, ImGuiViewportPtr viewport, float pad, float height, Vector2 barAt) {
        var scale = UiScale;
        var gap = 5 * scale;
        var marks = MathF.Ceiling(ImGui.GetFontSize() * .82f);
        var slider = MathF.Ceiling(height * .62f);
        var size = new Vector2(barSize.X, PhoneZoomTall(pad, height));
        var at = new Vector2(bar.X, bar.Y - size.Y - gap);
        var above = at.Y >= viewport.Pos.Y;
        if(!above) at.Y = bar.Y + barSize.Y + gap;
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav;
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new Vector4(.54f, .4f, .8f, 1));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new Vector4(.7f, .55f, 1, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(.16f, .15f, .23f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(.2f, .18f, .29f, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(pad, pad * .6f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(gap, MathF.Max(1, (slider - ImGui.GetFontSize()) / 2)));
        if(ImGui.Begin("##slappyphonezoom", flags)) {
            var start = Math.Clamp(config.PhoneFovStart, .05f, 2.5f);
            var zoom = Math.Clamp(MathF.Tan(.5f * start) / MathF.Max(.001f, MathF.Tan(.5f * phoneFovNow)), PhoneZoomLeast, PhoneZoomMost);
            ImGui.SetNextItemWidth(size.X - 2 * pad);
            if(ImGui.SliderFloat("##phonezoom", ref zoom, PhoneZoomLeast, PhoneZoomMost, "%.1fx", ImGuiSliderFlags.Logarithmic | ImGuiSliderFlags.NoInput))
                phoneFovNow = Math.Clamp(PhoneZoomFov(zoom), PhoneFovLow, PhoneFovHigh);
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) phoneFovNow = Math.Clamp(start, PhoneFovLow, PhoneFovHigh);
            if(ImGui.IsItemHovered()) PluginTip.Text("Zoom. Right-click for 1x.");
            // (held on the strip's own background and dragged: the bar moves, as by its own)
            else if(ImGui.IsMouseClicked(ImGuiMouseButton.Left) && ImGui.IsWindowHovered()) {
                phoneBarPress = ImGui.GetIO().MousePos;
                phoneBarPressAt = barAt;
            }
            if(phoneBarMoving) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            // (the marks under it, where the slider has each)
            var min = ImGui.GetItemRectMin();
            var max = ImGui.GetItemRectMax();
            var grab = ImGui.GetStyle().GrabMinSize;
            var from = min.X + 2 + grab / 2;
            var room = max.X - min.X - 4 - grab;
            var draw = ImGui.GetWindowDrawList();
            var font = ImGui.GetFont();
            var px = marks;
            foreach(var mark in PhoneZoomMarks) {
                var x = from + room * MathF.Log(mark / PhoneZoomLeast) / MathF.Log(PhoneZoomMost / PhoneZoomLeast);
                var text = mark < 1 ? "0.5x" : $"{mark:0}x";
                var wide = ImGui.CalcTextSize(text).X * px / ImGui.GetFontSize();
                draw.AddLine(new Vector2(x, max.Y + 1 * scale), new Vector2(x, max.Y + 4 * scale), 0x88FFFFFF, scale);
                draw.AddText(font, px, new Vector2(Math.Clamp(x - wide / 2, min.X, max.X - wide), max.Y + 4 * scale), 0xCCFFFFFF, text);
            }
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(4);
        return above ? at.Y : bar.Y;
    }
}
