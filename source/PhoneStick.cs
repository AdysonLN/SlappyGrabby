using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static GrabbySlappy.NoteStyle;

namespace GrabbySlappy;

// The phone bar's stick (held: aiming, as the aim key does; pushed: the camera turns) and the aim key's note above the bar.
public sealed partial class Plugin {
    private Vector2? phoneBarPress;   // (the left button went down on the bar here - dragged far enough: the bar moves)
    private Vector2 phoneBarPressAt;
    private bool phoneBarMoving;
    internal bool phoneStickHeld;
    private Vector2 phoneStick;       // (-1..1 each way, screen axes: +x right, +y down)

    private const float PhoneStickTurnRate = 1.8f;   // (radians a second, pushed all the way)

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
            if(!ImGui.Begin("##slappyphonestick", flags)) { phoneStickHeld = false; phoneStick = Vector2.Zero; return; }
            ImGui.InvisibleButton("##stick", new Vector2(across));
            phoneStickHeld = ImGui.IsItemActive();
            var hovered = ImGui.IsItemHovered();
            if(hovered && !phoneStickHeld) PluginTip.Text("Hold to aim. Drag while holding to turn the camera.");
            var centre = at + new Vector2(across / 2);
            var reach = across / 2;
            var offset = Vector2.Zero;
            if(phoneStickHeld) {
                offset = ImGui.GetIO().MousePos - centre;
                if(offset.Length() > reach) offset *= reach / offset.Length();
                phoneStick = offset / reach;
            } else phoneStick = Vector2.Zero;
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
            if(phoneStickHeld) PhoneStickTurn(ImGui.GetIO().DeltaTime);
        } finally {
            ImGui.End();
            ImGui.PopStyleVar(2);
        }
    }

    /// <summary>The stick pushed: the view turns that way (right: to the right, up: up), faster the further it's pushed.</summary>
    private unsafe void PhoneStickTurn(float dt) {
        var push = phoneStick.Length();
        const float dead = .12f;
        if(push <= dead || dt <= 0) return;
        var manager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance();
        var camera = manager != null ? manager->GetActiveCamera() : null;
        if(camera == null) return;
        var speed = MathF.Pow((push - dead) / (1 - dead), 1.6f) * PhoneStickTurnRate * dt / push;
        // (a turn of the view's yaw left is a turn up of atan2(x, z) - the camera's way round goes with it, by the
        // learnt sign; its height turn: more DirV, the view up)
        var yaw = -phoneStick.X * speed;
        camera->DirH = WrapPi(camera->DirH + cameraTurnSign * yaw);
        lastDirH = WrapPi(lastDirH + cameraTurnSign * yaw);   // (ours: nothing learnt from it)
        if(camera->DirVMin <= camera->DirVMax)
            camera->DirV = Math.Clamp(camera->DirV - phoneStick.Y * speed, camera->DirVMin, camera->DirVMax);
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
        var key = capturing ? "Press keys... (Esc: cancel)" : config.PhoneAimKey == 0 ? "None" : ComboLabel(config.PhoneAimKey);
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
            if(hovered && !capturing) PluginTip.Text("Click to set the key.");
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
