using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static GrabbySlappy.NoteStyle;

namespace GrabbySlappy;

// Putting the phone away lets go of the bar and the stick, even with the game's UI hidden.
internal sealed class PhoneControls(Settings config, Action Save) {
    private Vector2? phoneBarDrag;   // (the bars being dragged: where they are now)
    private Vector2? phoneBarPress;   // (the left button went down on the bar here - dragged far enough: the bar moves)
    private Vector2 phoneBarPressAt;
    private bool phoneBarMoving;
    private bool phoneStickHeld;
    private Vector2 phoneStick;       // (-1..1 each way, screen axes: +x right, +y down)

    internal bool Moving => phoneBarMoving;
    internal bool StickHeld => phoneStickHeld;
    internal Vector2 Stick => phoneStick;

    internal void Clear() {
        phoneStickHeld = phoneBarMoving = false;
        phoneStick = default;
        phoneBarPress = phoneBarDrag = null;
    }

    internal void HoldStick(bool held, Vector2 push) {
        phoneStickHeld = held;
        phoneStick = push;
    }

    private static Vector2 Keep(ImGuiViewportPtr viewport, Vector2 size, Vector2 p) =>
        Vector2.Clamp(p, viewport.Pos, viewport.Pos + viewport.Size - size);

    internal Vector2 BarAt(ImGuiViewportPtr viewport, Vector2 size, Vector2 home) =>
        Keep(viewport, size, phoneBarDrag ?? (config.PhoneBarAt is { } share ? viewport.Pos + share * viewport.Size : home));

    internal void PressBar(Vector2 at) {
        phoneBarPress = ImGui.GetIO().MousePos;
        phoneBarPressAt = at;
    }

    internal void BarHome() {
        phoneBarDrag = config.PhoneBarAt = null;
        phoneBarPress = null;
        Save();
    }

    internal void DragBar(ImGuiViewportPtr viewport, Vector2 size) {
        // (held anywhere on the bar - its buttons too - and dragged: the bar moves; the stick's own hold is the camera's)
        var io = ImGui.GetIO();
        if(phoneBarPress is { } press && ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
            if(!phoneBarMoving && Vector2.Distance(io.MousePos, press) > io.MouseDragThreshold) phoneBarMoving = true;
            if(phoneBarMoving) phoneBarDrag = Keep(viewport, size, phoneBarPressAt + io.MousePos - press);
        } else if(phoneBarPress != null) {
            if(phoneBarDrag is { } dropped) {
                config.PhoneBarAt = (Keep(viewport, size, dropped) - viewport.Pos) / viewport.Size;
                Save();
            }
            phoneBarPress = null;
            phoneBarDrag = null;
        }
        if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) phoneBarMoving = false;
    }
}

// The phone bar's stick (held: aiming, as the aim key does; pushed: the camera turns) and the aim key's note above the bar.
internal sealed partial class PhoneToolbar {
    /// <summary>The stick: a round pad of its own by the bar's left end (no room there: by its right).</summary>
    private void DrawPhoneStick(Vector2 bar, Vector2 barSize, ImGuiViewportPtr viewport) {
        var scale = UiScale;
        var gap = 8 * scale;
        var across = barSize.Y;
        var at = new Vector2(bar.X - across - gap, bar.Y);
        if(at.X < viewport.Pos.X) at.X = bar.X + barSize.X + gap;
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(across), ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                                       ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove |
                                       ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        try {
            if(!ImGui.Begin("##slappyphonestick", flags)) { controls.HoldStick(false, Vector2.Zero); return; }
            ImGui.InvisibleButton("##stick", new Vector2(across));
            var phoneStickHeld = ImGui.IsItemActive();
            var hovered = ImGui.IsItemHovered();
            if(hovered && !phoneStickHeld) PluginTip.Text("Hold to aim. Drag while holding to turn the camera.");
            var centre = at + new Vector2(across / 2);
            var reach = across / 2;
            var offset = Vector2.Zero;
            if(phoneStickHeld) {
                offset = ImGui.GetIO().MousePos - centre;
                if(offset.Length() > reach) offset *= reach / offset.Length();
                controls.HoldStick(true, offset / reach);
            } else controls.HoldStick(false, Vector2.Zero);
            var draw = ImGui.GetWindowDrawList();
            var accent = new Vector4(.7f, .55f, 1f, 1f);
            draw.AddCircleFilled(centre, reach, ImGui.GetColorU32(new Vector4(.055f, .055f, .09f, .96f)), 48);
            draw.AddCircle(centre, reach - scale, ImGui.GetColorU32(accent with { W = phoneStickHeld ? .9f : hovered ? .6f : .3f }), 48, 1.5f * scale);
            // (the knob: the arrows on it - pushed, it goes with the mouse)
            var knob = reach * .46f;
            var knobAt = centre + offset * (1 - knob / reach);
            draw.AddCircleFilled(knobAt, knob, ImGui.GetColorU32(phoneStickHeld ? new Vector4(.43f, .29f, .68f, 1) : hovered ? new Vector4(.28f, .25f, .39f, 1) : new Vector4(.15f, .15f, .21f, 1)), 32);
            var glyph = FontAwesomeIcon.ArrowsAlt.ToIconString();
            var px = knob * 1.05f;
            var iconFont = SharpFonts.For(px, true);
            var glyphSize = Measure(iconFont, px, glyph);
            draw.AddText(iconFont, px, knobAt - glyphSize / 2, ImGui.GetColorU32(new Vector4(.96f, .95f, 1, 1)), glyph);
            if(phoneStickHeld) phoneCamera.PhoneStickTurn(controls.Stick, ImGui.GetIO().DeltaTime);
        } finally {
            ImGui.End();
            ImGui.PopStyleVar(2);
        }
    }

    // ---------------------------------------------------------------- the aim key's note

    private static readonly Vector4 AimNoteColour = new(.7f, .55f, 1f, 1f);

    private float aimNoteTop;

    /// <summary>...over the bar's left end.</summary>
    private void DrawAimNote(Vector2 barTopLeft) {
        var s = UiScale;
        var titleFont = SharpFonts.For(TitlePx);
        var hintFont = SharpFonts.For(HintPx);
        var iconFont = SharpFonts.For(IconPx, true);
        var icon = FontAwesomeIcon.Crosshairs.ToIconString();
        const string title = "Aim selfie";
        var capturing = keys.Capturing == 18;
        var key = capturing ? "Press keys... (Esc to cancel)" : config.PhoneAimKey == 0 ? "None" : ComboLabel(config.PhoneAimKey);
        var iconSize = Measure(iconFont, IconPx, icon);
        var titleSize = Measure(titleFont, TitlePx, title);
        var keySize = Measure(hintFont, HintPx, key);
        var capH = keySize.Y + 2 * s;
        var capW = MathF.Max(keySize.X + 8 * s, capH);
        var rowH = MathF.Max(MathF.Max(iconSize.Y, titleSize.Y), capH);
        var size = new Vector2(MathF.Ceiling(NoteEdge + NotePadX * 2 + iconSize.X + 6 * s + titleSize.X + 12 * s + capW),
                               MathF.Ceiling(rowH + NotePadY * 2));
        var min = new Vector2(MathF.Round(barTopLeft.X),
            MathF.Round(MathF.Max(ImGui.GetMainViewport().Pos.Y, barTopLeft.Y - size.Y - 6 * s)));
        aimNoteTop = min.Y;
        ImGui.SetNextWindowPos(min, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
                                       ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove |
                                       ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        try {
            if(!ImGui.Begin("##slappyphoneaim", flags)) return;
            var draw = ImGui.GetWindowDrawList();
            var max = min + size;
            var round = 6 * s;
            draw.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(0.085f, 0.085f, 0.09f, 0.95f)), round);
            draw.AddRect(min, max, ImGui.GetColorU32(AimNoteColour with { W = 0.35f }), round, ImDrawFlags.None, s);
            draw.AddRectFilled(min, new Vector2(min.X + NoteEdge, max.Y), ImGui.GetColorU32(AimNoteColour), round, ImDrawFlags.RoundCornersLeft);
            var mid = (min.Y + max.Y) / 2;
            var accent = ImGui.GetColorU32(AimNoteColour);
            var x = min.X + NoteEdge + NotePadX;
            draw.AddText(iconFont, IconPx, new Vector2(MathF.Round(x), MathF.Round(mid - IconPx / 2)), accent, icon);
            x += iconSize.X + 6 * s;
            draw.AddText(titleFont, TitlePx, new Vector2(MathF.Round(x), MathF.Round(mid - TitlePx / 2)), accent, title);
            x += titleSize.X + 12 * s;
            var capMin = new Vector2(MathF.Round(x), MathF.Round(mid - capH / 2));
            ImGui.SetCursorScreenPos(capMin);
            if(ImGui.InvisibleButton("##aimkey", new Vector2(capW, capH)) && keys.CaptureMouseGuard <= 0)
                keys.Capture(capturing ? 0 : 18);
            var hovered = ImGui.IsItemHovered();
            if(hovered && !capturing) PluginTip.Text("Click to bind a key.");
            var capColour = capturing ? AimNoteColour with { W = .45f } : new Vector4(1f, 1f, 1f, hovered ? .24f : .14f);
            draw.AddRectFilled(capMin, capMin + new Vector2(capW, capH), ImGui.GetColorU32(capColour), 3 * s);
            var keyAt = capMin + (new Vector2(capW, capH) - keySize) / 2;
            draw.AddText(hintFont, HintPx, new Vector2(MathF.Round(keyAt.X), MathF.Round(keyAt.Y)), ImGui.GetColorU32(Vector4.One), key);
        } finally {
            ImGui.End();
            ImGui.PopStyleVar(3);
        }
    }
}
