using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static GrabbySlappy.PluginInfo;

namespace GrabbySlappy;

internal static class Look {
    // (the colours it's drawn in: warm - coral, teal, amber on charcoal)
    internal static readonly Vector4 White = new(1f, 1f, 1f, 1f);
    internal static readonly Vector4 Coral = new(1f, 0.45f, 0.4f, 1f);
    internal static readonly Vector4 CoralLit = new(0.84f, 0.3f, 0.27f, 1f);
    internal static readonly Vector4 Teal = new(0.28f, 0.84f, 0.74f, 1f);
    internal static readonly Vector4 TealLit = new(0.12f, 0.56f, 0.49f, 1f);
    internal static readonly Vector4 Violet = new(0.74f, 0.6f, 1f, 1f);
    internal static readonly Vector4 VioletLit = new(0.47f, 0.33f, 0.8f, 1f);
    internal static readonly Vector4 Amber = new(1f, 0.72f, 0.3f, 1f);
    internal static readonly Vector4 AmberLit = new(0.82f, 0.5f, 0.12f, 1f);
    internal static readonly Vector4 Sky = new(0.45f, 0.72f, 1f, 1f);
    internal static readonly Vector4 Muted = new(0.66f, 0.62f, 0.6f, 1f);
    internal static readonly Vector4 Soft = new(0.93f, 0.9f, 0.87f, 1f);
    internal static readonly Vector4 Good = new(0.5f, 0.92f, 0.55f, 1f);
    internal static readonly Vector4 Wait = new(1f, 0.8f, 0.4f, 1f);
    // (the cards', panels' and tiles' grounds: the Dalamud theme's own - its frames, its menu bar, its buttons. The panels
    // not in its frames' colour: some themes have it white and barely there - a light grey at the panels' opacity)
    internal static Vector4 CardBg => Theme(ImGuiCol.FrameBg);
    internal static Vector4 PanelBackground => Theme(ImGuiCol.MenuBarBg) with { W = 0.62f };
    internal static Vector4 TileBg => Theme(ImGuiCol.Button);
    internal static Vector4 TileHover => Theme(ImGuiCol.ButtonHovered);
    internal static Vector4 ChromeHover => ImGui.GetStyle().Colors[(int)ImGuiCol.TitleBgActive];
    internal static Vector4 ChromeActive => Vector4.Lerp(ChromeHover, White, 0.24f);
    private static Vector4 Theme(ImGuiCol which) => ImGui.ColorConvertU32ToFloat4(ImGui.GetColorU32(which));
    internal static readonly Vector4 Stop = new(0.78f, 0.14f, 0.16f, 1f);
    internal static readonly Vector4 StopHover = new(0.92f, 0.22f, 0.24f, 1f);

    /// <summary>A row's card behind something else (the Quick Bar): the same back, the same strip of colour.</summary>
    internal static void CardBack(ImDrawListPtr draw, Vector2 min, Vector2 max, Vector4 accent) {
        draw.AddRectFilled(min, max, ImGui.GetColorU32(PanelBackground), 10 * Scale);
        draw.AddRectFilled(min, new Vector2(min.X + 3 * Scale, max.Y), ImGui.GetColorU32(accent), 10 * Scale, ImDrawFlags.RoundCornersLeft);
    }

    /// <summary>A row's card: its colour, its icon and its title. Returns where its buttons start and how tall it is.</summary>
    internal static (Vector2 Start, float Height) RowBegin(string title, FontAwesomeIcon? icon, Vector4 accent, float width) {
        var draw = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var height = RowHeight;
        draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(PanelBackground), 10 * Scale);
        draw.AddRectFilled(at, at + new Vector2(3 * Scale, height), ImGui.GetColorU32(accent), 10 * Scale, ImDrawFlags.RoundCornersLeft);
        var x = CardInset;
        if(icon is { } i) { IconText(draw, at + new Vector2(x + 7 * Scale, height / 2), i, accent, 0.9f); x += 20 * Scale; }
        var size = ImGui.GetFontSize() * 1.05f;
        BigText(draw, at + new Vector2(x, (height - size) / 2), title, accent, 1.05f);
        return (at + new Vector2(RowLead(title, icon != null), 0), height);
    }

    // (where a row's buttons start: past its icon and its title)
    internal static float RowLead(string title, bool icon) => CardInset + (icon ? 20 * Scale : 0f) + ImGui.CalcTextSize(title).X * 1.05f + 12 * Scale;

    /// <summary>A small round button: an icon (or a letter) - lit while going.</summary>
    internal static bool RoundTile(string id, FontAwesomeIcon? icon, string? letter, float size, bool lit, Vector4 accent, Vector4 litColour) {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton("##rtile" + id, new Vector2(size, size));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var bg = lit ? (hovered ? litColour * new Vector4(1.15f, 1.15f, 1.15f, 1f) : litColour) : hovered ? TileHover : TileBg;
        draw.AddCircleFilled(at + new Vector2(size / 2, size / 2), size / 2, ImGui.GetColorU32(bg), 24);
        if(icon is { } i) IconText(draw, at + new Vector2(size / 2, size / 2), i, lit ? White : accent, 0.95f);
        else if(letter != null) {
            var text = ImGui.CalcTextSize(letter) * 1.05f;
            BigText(draw, at + (new Vector2(size, size) - text) / 2, letter, lit ? White : Soft, 1.05f);
        }
        return pressed;
    }

    internal static readonly Vector4 ActionBackground = new(0.11f, 0.11f, 0.12f, 0.82f);
    internal static Vector4 ActionHover(bool pressed) => Vector4.Lerp(ActionBackground, White, pressed ? 0.08f : 0.16f);

    internal static bool ActionTile(string id, FontAwesomeIcon? icon, string? text, Vector2 size,
        bool lit, Vector4 accent, Vector4 fill, bool missing = false, bool coloured = false) {
        var pressed = ActionButton("##action" + id,icon,text,size,lit,accent,fill,missing,coloured);
        PanelOutline(lit);   // (as the panels' - the ground under it can be as dark as the button)
        return pressed;
    }

    internal static bool ActionButton(string id, FontAwesomeIcon? icon, string? text, Vector2 size,
        bool lit, Vector4 accent, Vector4 fill, bool missing = false, bool coloured = true) {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        // (coloured - Together, Fun, as the released build: lit, the whole button in its colour; else the icon in it)
        var bg = lit ? (coloured ? fill : Vector4.Lerp(new Vector4(0.10f, 0.10f, 0.11f, 1f), fill, 0.64f)) : ActionBackground;
        if(hovered) bg = lit ? Vector4.Lerp(bg, White, ImGui.IsItemActive() ? 0.08f : 0.16f) : ActionHover(ImGui.IsItemActive());
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), 5 * Scale);
        if(hovered || lit) draw.AddRect(at, at + size, ImGui.GetColorU32(lit ? accent : White with { W = 0.35f }), 5 * Scale);
        var color = missing && !hovered ? Muted : lit || hovered ? White : Soft;
        var labelSize = text == null ? Vector2.Zero : ImGui.CalcTextSize(text);
        var center = at + size / 2;
        if(icon is { } glyph) {
            var iconColor = coloured && !lit ? accent : color;
            IconText(draw, center - new Vector2(text == null ? 0 : (labelSize.X + 6 * Scale) / 2, 0), glyph, iconColor, 0.92f);
            center.X += 11 * Scale;
        }
        if(text != null) draw.AddText(center - labelSize / 2, ImGui.GetColorU32(color), text);
        return pressed;
    }

    internal static float RoleWidth => MathF.Max(ImGui.CalcTextSize("TOP").X, ImGui.CalcTextSize("BOT").X) + 12 * Scale;

    internal static bool CompactRoleSwitch(Vector2 at, float height, ref bool bottom) {
        var width = RoleWidth + Scale;
        var segment = new Vector2(width, height);
        var size = new Vector2(2 * width, height);
        var draw = ImGui.GetWindowDrawList();
        var previous = bottom;
        var hovered = -1;
        for(var i = 0; i < 2; i++) {
            var bot = i == 1;
            ImGui.SetCursorScreenPos(at + new Vector2(i * width, 0));
            if(ImGui.InvisibleButton(bot ? "##actionrolebot" : "##actionroletop", segment)) bottom = bot;
            if(ImGui.IsItemHovered()) {
                hovered = i;
                PluginTip.Action(bot ? "Receive from target" : "Give to target");
            }
        }

        var track = new Vector4(0.09f, 0.085f, 0.08f, 0.94f);
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(track), height / 2);
        draw.AddRect(at, at + size, ImGui.GetColorU32(Amber with { W = hovered >= 0 ? 0.85f : 0.4f }), height / 2, ImDrawFlags.None, Scale);
        var inset = new Vector2(2 * Scale);
        var selected = at + new Vector2(bottom ? width : 0, 0);
        draw.AddRectFilled(selected + inset, selected + segment - inset, ImGui.GetColorU32(Amber), height / 2 - inset.Y);
        for(var i = 0; i < 2; i++) {
            var text = i == 0 ? "TOP" : "BOT";
            var color = (i == 1) == bottom ? track with { W = 1f } : hovered == i ? White : Soft;
            var origin = at + new Vector2(i * width, 0) + (segment - ImGui.CalcTextSize(text)) / 2;
            draw.AddText(origin, ImGui.GetColorU32(color), text);
        }
        return previous != bottom;
    }

    private const float CardPadding = 12f;
    internal static float CardInset => CardPadding * Scale;
    internal static float RowHeight => 40 * Scale;   // (a folded section's row - an unfolded one's title strip as tall)
    internal static float BlockGap => 8 * Scale;     // (between the footer, the cards and the rows)

    internal static bool StopButton(Vector2 size, bool busy) {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton("##stopall", size);
        var draw = ImGui.GetWindowDrawList();
        var bg = ImGui.IsItemActive() ? Stop : ImGui.IsItemHovered() ? StopHover : busy ? Stop : new Vector4(0.42f, 0.13f, 0.15f, 0.88f);
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(bg), 5 * Scale);
        draw.AddRect(at, at + size, ImGui.GetColorU32(Coral with { W = 0.55f }), 5 * Scale);
        IconText(draw, at + new Vector2(16 * Scale, size.Y / 2), FontAwesomeIcon.HandPaper, White, 1f);
        draw.AddText(at + new Vector2(30 * Scale, (size.Y - ImGui.GetTextLineHeight()) / 2), ImGui.GetColorU32(White), "STOP ALL");
        return pressed;
    }

    /// <summary>A tile with just its name.</summary>
    internal static bool TextTile(string id, string label, float width, float height, bool lit, Vector4 litColour) {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton("##ttile" + id, new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var bg = lit ? (hovered ? litColour * new Vector4(1.15f, 1.15f, 1.15f, 1f) : litColour) : hovered ? TileHover : TileBg;
        if(ImGui.IsItemActive()) bg *= new Vector4(0.85f, 0.85f, 0.85f, 1f);
        draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(bg), 8 * Scale);
        var scale = 1.15f;
        var size = ImGui.CalcTextSize(label) * scale;
        BigText(draw, at + (new Vector2(width, height) - size) / 2, label, lit ? White : Soft, scale);
        return pressed;
    }

    /// <summary>A round button with an icon in it.</summary>
    internal static bool RoundIcon(string id, FontAwesomeIcon icon, float size) {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton("##round" + id, new Vector2(size, size));
        var draw = ImGui.GetWindowDrawList();
        var bg = ImGui.IsItemHovered() ? TileHover : TileBg;
        draw.AddCircleFilled(at + new Vector2(size / 2, size / 2), size / 2, ImGui.GetColorU32(bg), 24);
        IconText(draw, at + new Vector2(size / 2, size / 2), icon, Soft, 0.95f);
        return pressed;
    }

    /// <summary>A pill: a rounded label (outlined) - or, with a fill and a height, a pill-shaped button.</summary>
    internal static bool Pill(string text, Vector4 colour, Vector4? fill = null, float height = 0) {
        var size = ImGui.CalcTextSize(text);
        var pad = new Vector2(8 * Scale, 2 * Scale);
        var box = new Vector2(size.X + pad.X * 2, height > 0 ? height : size.Y + pad.Y * 2);
        var at = ImGui.GetCursorScreenPos();
        var pressed = fill != null && ImGui.InvisibleButton("##pill" + text, box);
        if(fill == null) ImGui.Dummy(box);
        var draw = ImGui.GetWindowDrawList();
        if(fill is { } f) draw.AddRectFilled(at, at + box, ImGui.GetColorU32(ImGui.IsItemHovered() ? f * new Vector4(1.15f, 1.15f, 1.15f, 1f) : f), box.Y / 2);
        else draw.AddRect(at, at + box, ImGui.GetColorU32(colour), box.Y / 2, ImDrawFlags.None, 1.2f * Scale);
        draw.AddText(at + (box - size) / 2, ImGui.GetColorU32(colour), text);
        return pressed;
    }

    /// <summary>Text drawn bigger than the rest.</summary>
    internal static void BigText(ImDrawListPtr draw, Vector2 at, string text, Vector4 colour, float scale) {
        var px = ImGui.GetFontSize() * scale;
        draw.AddText(SharpFonts.For(px), px, at, ImGui.GetColorU32(colour), text);
    }

    // (no balloon among the icons: one drawn by hand - this stands for it wherever an icon goes)
    internal const FontAwesomeIcon BalloonIcon = (FontAwesomeIcon)1;

    /// <summary>A balloon, drawn: an oval, its knot, a curly string, a shine - as big as an icon at this scale.</summary>
    private static void DrawBalloonIcon(ImDrawListPtr draw, Vector2 centre, Vector4 colour, float scale) {
        var size = ImGui.GetFontSize() * scale;
        var col = ImGui.GetColorU32(colour);
        var body = centre - new Vector2(0, size * 0.14f);
        float rx = size * 0.32f, ry = size * 0.38f;
        draw.PathClear();
        for(var i = 0; i < 28; i++) {
            var a = i / 28f * MathF.PI * 2;
            // (a little narrower at the bottom - a balloon, not an egg on its side)
            var squeeze = MathF.Sin(a) > 0 ? 1f - 0.18f * MathF.Sin(a) : 1f;
            draw.PathLineTo(body + new Vector2(MathF.Cos(a) * rx * squeeze, MathF.Sin(a) * ry));
        }
        draw.PathFillConvex(col);
        // (the knot)
        var bottom = body + new Vector2(0, ry);
        draw.AddTriangleFilled(bottom + new Vector2(-size * 0.07f, size * 0.07f), bottom + new Vector2(size * 0.07f, size * 0.07f), bottom - new Vector2(0, size * 0.03f), col);
        // (the string, curling down)
        var top = bottom + new Vector2(0, size * 0.07f);
        draw.AddBezierCubic(top, top + new Vector2(size * 0.12f, size * 0.12f), top + new Vector2(-size * 0.12f, size * 0.2f), top + new Vector2(size * 0.04f, size * 0.33f), col, MathF.Max(1f, size * 0.055f));
        // (a shine on it)
        draw.AddCircleFilled(body + new Vector2(-rx * 0.4f, -ry * 0.42f), size * 0.065f, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.55f * colour.W)), 10);
    }

    internal static void IconText(ImDrawListPtr draw, Vector2 centre, FontAwesomeIcon icon, Vector4 colour, float scale) {
        if(icon == BalloonIcon) { DrawBalloonIcon(draw, centre, colour, scale); return; }
        SharpFonts.PushIcon();
        try { IconDrawn(draw, centre, icon, colour, scale); } finally { ImGui.PopFont(); }
    }
    private static void IconDrawn(ImDrawListPtr draw, Vector2 centre, FontAwesomeIcon icon, Vector4 colour, float scale) {
        var text = icon.ToIconString();
        var fontSize = ImGui.GetFontSize() * scale;
        var font = SharpFonts.For(fontSize, true);
        // (centred on the shape itself - its drawn box - not on the character's box: a heart's sits off to one side)
        var at = centre - ImGui.CalcTextSize(text) * scale / 2;
        unsafe {
            var glyph = font.FindGlyph(text[0]);
            if(glyph != null && font.FontSize > 0) {
                var k = fontSize / font.FontSize;
                at = centre - new Vector2(glyph->X0 + glyph->X1, glyph->Y0 + glyph->Y1) * (k / 2);
            }
        }
        draw.AddText(font, fontSize, at, ImGui.GetColorU32(colour), text);
    }

    internal static void Tip(string text) { if(ImGui.IsItemHovered()) PluginTip.Text(text); }

    internal static readonly Vector4 DiscordBlue = new(0.345f, 0.396f, 0.949f, 1f);
    internal static readonly Vector4 KofiOrange = new(1f, 0.506f, 0.247f, 1f);

    /// <summary>Discord (the top half, blue) over Ko-Fi (the bottom half, orange) - one button split across.</summary>
    internal static void SplitLinks(float width, float height, float textScale = 0.9f) {
        var at = ImGui.GetCursorScreenPos();
        var half = new Vector2(width, height / 2);
        var draw = ImGui.GetWindowDrawList();
        var rounding = 8 * Scale;
        Half("discord", "Discord", DiscordBlue, at, ImDrawFlags.RoundCornersTop, DiscordInvite, "Join the Discord (opens in your browser)");
        Half("kofi", "Ko-Fi", KofiOrange, at + new Vector2(0, half.Y), ImDrawFlags.RoundCornersBottom, KofiLink, KofiTip);
        ImGui.SetCursorScreenPos(at + new Vector2(0, height));
        ImGui.Dummy(new Vector2(width, 0));

        void Half(string id, string text, Vector4 colour, Vector2 corner, ImDrawFlags corners, string link, string tip) {
            ImGui.SetCursorScreenPos(corner);
            if(ImGui.InvisibleButton("##link" + id, half)) Dalamud.Utility.Util.OpenLink(link);
            var hovered = ImGui.IsItemHovered();
            draw.AddRectFilled(corner, corner + half, ImGui.GetColorU32(hovered ? colour * new Vector4(1.15f, 1.15f, 1.15f, 1f) : colour), rounding, corners);
            var size = ImGui.CalcTextSize(text) * textScale;
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * textScale, corner + (half - size) / 2, ImGui.GetColorU32(White), text);
            if(hovered) PluginTip.Text(tip);
        }
    }

    internal static float Scale => UiScale;

    internal static readonly Vector4 DpsPink = new(1f, 0.55f, 0.78f, 1f);
    internal static readonly Vector4 DpsPinkLit = new(0.72f, 0.28f, 0.52f, 1f);

    /// <summary>A small on / off switch with its words to its left.</summary>
    internal static bool DpsSwitch(string id, string label, ref bool value, Vector2 rightEnd) {
        var draw = ImGui.GetWindowDrawList();
        var size = new Vector2(36 * Scale, 18 * Scale);
        var labelSize = ImGui.CalcTextSize(label);
        var at = rightEnd - new Vector2(size.X, 0);
        draw.AddText(new Vector2(at.X - labelSize.X - 8 * Scale, at.Y + (size.Y - labelSize.Y) / 2), ImGui.GetColorU32(Soft), label);
        ImGui.SetCursorScreenPos(new Vector2(at.X - labelSize.X - 8 * Scale, at.Y));
        var buttonId = "##" + id;
        var pressed = ImGui.InvisibleButton(buttonId, new Vector2(size.X + labelSize.X + 8 * Scale, size.Y));
        if(pressed) value = !value;
        DrawToggleTrack(buttonId,value,pressed,at,size.X,size.Y);
        return pressed;
    }

    internal static bool DpsPill(string id, string label, Vector2 size, Vector4 fill) =>
        ActionButton("##" + id,null,label,size,true,Coral,fill);

    internal static bool ToyButton(string id, string label, Vector2 size, bool active) =>
        active ? DpsHazardPill(id, label, size) :
            ActionButton("##" + id, FontAwesomeIcon.Flask, label, size, false, Coral, DpsPinkLit);

    private static readonly Vector4 HazardYellow = new(1f, 0.8f, 0.1f, 1f);
    private static readonly Vector4 HazardBlack = new(0.07f, 0.07f, 0.07f, 1f);
    private static readonly Vector4 HazardStripe = new(0.1f, 0.08f, 0.02f, 0.38f);   // (the bars: dark, see-through - the yellow and the word still read)

    /// <summary>Hazard stripes - black bars on the slant - over a rectangle (clipped to it).</summary>
    private static void HazardStripes(ImDrawListPtr draw, Vector2 min, Vector2 max) {
        var bar = 7 * Scale;
        var step = bar * 2;
        var height = max.Y - min.Y;
        draw.PushClipRect(min, max, true);
        for(var x = min.X - height; x < max.X + step; x += step)
            draw.AddQuadFilled(new Vector2(x, max.Y), new Vector2(x + bar, max.Y), new Vector2(x + bar + height, min.Y), new Vector2(x + height, min.Y), ImGui.GetColorU32(HazardStripe));
        draw.PopClipRect();
    }

    /// <summary>The test toy's button while it's out: yellow and black like a hazard zone - its word on a clear patch.</summary>
    internal static bool DpsHazardPill(string id, string label, Vector2 size) {
        var at = ImGui.GetCursorScreenPos();
        var pressed = ImGui.InvisibleButton("##" + id, size);
        var draw = ImGui.GetWindowDrawList();
        var rounding = 5 * Scale;
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(ImGui.IsItemHovered() ? HazardYellow * new Vector4(1.08f, 1.08f, 1.08f, 1f) : HazardYellow), rounding);
        HazardStripes(draw, at + new Vector2(rounding * 0.5f, 0), at + size - new Vector2(rounding * 0.5f, 0));
        var text = ImGui.CalcTextSize(label);
        IconText(draw, at + new Vector2((size.X - text.X) / 2 - 3 * Scale, size.Y / 2), FontAwesomeIcon.Flask, HazardBlack, .92f);
        draw.AddText(at + (size - text) / 2 + new Vector2(11 * Scale, 0), ImGui.GetColorU32(HazardBlack), label);
        return pressed;
    }

    /// <summary>The test toy's dropdown: yellow, its name in black, hazard stripes past it.</summary>
    internal static bool DpsHazardHeader(string label) {
        ImGui.PushStyleColor(ImGuiCol.Header, HazardYellow);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, HazardYellow * new Vector4(1.08f, 1.08f, 1.08f, 1f));
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, HazardYellow);
        ImGui.PushStyleColor(ImGuiCol.Text, HazardBlack);
        var open = ImGui.CollapsingHeader(label);
        ImGui.PopStyleColor(4);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        HazardStripes(ImGui.GetWindowDrawList(), min, max);
        return open;
    }

    /// <summary>The dropdowns' bars in the DPS windows: thin, a muted violet apart from the settings' grey boxes.</summary>
    internal static void DpsHeaderStyle(bool push) {
        if(push) {
            ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.29f, 0.23f, 0.40f, 1f));
            ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.36f, 0.29f, 0.49f, 1f));
            ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.41f, 0.33f, 0.55f, 1f));
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4 * UiScale);
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(6 * UiScale, 2 * UiScale));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, 3 * UiScale));
        } else {
            ImGui.PopStyleVar(3);
            ImGui.PopStyleColor(3);
        }
    }

    /// <summary>A dropdown drawn as the rest are: rounded, the tiles' colour.</summary>
    internal static void DpsComboStyle(bool push) {
        if(push) {
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, ImGui.GetFrameHeight() / 2);
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12 * Scale, ImGui.GetStyle().FramePadding.Y));
            ImGui.PushStyleColor(ImGuiCol.FrameBg, TileBg);
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, TileHover);
            ImGui.PushStyleColor(ImGuiCol.Button, TileBg);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, TileHover);
        } else {
            ImGui.PopStyleColor(4);
            ImGui.PopStyleVar(2);
        }
    }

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
    internal static Vector4 PanelSelection => Vector4.Lerp(SettingsWindow.ActionBackground,PanelAccent,0.42f);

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

    internal static float Em => ImGui.GetFontSize();

    internal static float PresetSaveWidth => ImGui.CalcTextSize("Save").X + 2.6f * Em;

    internal static bool ToolButton(string label, FontAwesomeIcon icon, float width, Vector4 ink,
        bool iconOnly = false, string? hint = null, bool active = false) {
        var show = !iconOnly && ImGui.CalcTextSize(label).X + 30 * Scale <= width;
        var hit = SettingsWindow.ActionButton(label,icon,show ? label : null,
            new Vector2(width,ImGui.GetFrameHeight()),active,ink,Vector4.Lerp(SettingsWindow.ActionBackground,ink,0.42f));
        if((!show || hint != null) && ImGui.IsItemHovered()) PluginTip.Action(hint ?? label);
        return hit;
    }
}
