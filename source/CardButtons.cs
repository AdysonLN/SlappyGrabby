using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;
using static GrabbySlappy.PoolTables;

namespace GrabbySlappy;

/// <summary>What's clicked on at a table's edge: buttons, sliders, a card's face, the text on them.</summary>
internal sealed class CardButtons(GameParts parts, GameHub games) : Game(parts, games) {
    internal bool cardOver { get; private set; }
    internal void Over(bool on) => cardOver |= on;
    internal void OverNone() => cardOver = false;
    /// <summary>...none of those that are drawn from here on.</summary>
    internal void ButtonNone() => cardButton = false;
    internal int cardHeldSlider { get; private set; }

    // ---- made of

    internal static void CardText(ImDrawListPtr draw, string text, Vector2 at, float size, Vector4 ink, int side = 0) =>
        GamePanels.Text(draw, text, at, size, ink, 1, side);
    internal bool CardHit(Vector2 at, Vector2 half, bool can, out bool over) { var mouse = ImGui.GetMousePos(); over = !GamePanels.ControlsOver && MathF.Abs(mouse.X - at.X) < half.X && MathF.Abs(mouse.Y - at.Y) < half.Y && cardHeldSlider == 0 && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel); cardOver |= over; cardButton |= over && can; return over && can && ImGui.IsMouseClicked(ImGuiMouseButton.Left); }
    /// <summary>One of its actions. (Ink: warm for what goes on, bad for what ends it.)</summary>
    internal bool CardPill(ImDrawListPtr draw, string says, Vector2 at, float wide, float k, float a, bool can = true, Vector4? ink = null, float size = 14, float high = 30, bool selected = false) {
        var half = new Vector2(wide, high * k) / 2; var pressed = CardHit(at, half, can, out var over);
        GamePanels.Action(draw, at, half, k, a * (can ? 1 : .55f), over && can, selected);
        CardText(draw, says, at, size * k, (ink ?? CardHud.CardWhite) with { W = a * (can ? 1 : .5f) }); return pressed;
    }
    internal bool CardSmall(ImDrawListPtr draw, Vector2 at, FontAwesomeIcon icon, string tip, float k, float a, bool lit = false) { var pressed = CardHit(at, new(12 * k), true, out var over); GamePanels.Tool(draw, at, icon, tip, k, a, over, lit); return pressed; }
    /// <summary>How much, between so much and so much: a line to pull along. The further up, the bigger the steps.</summary>
    internal long CardSlide(ImDrawListPtr draw, int id, Vector2 at, float wide, long value, long least, long most, long step, float k, float a) {
        least = Math.Max(1, least); most = Math.Max(least, most); var span = Math.Log((double)most / least); var t = span < 1e-6 ? 1 : (float)Math.Clamp(Math.Log((double)Math.Max(value, least) / least) / span, 0, 1); var mouse = ImGui.GetMousePos(); var min = at - new Vector2(wide / 2, 0); var over = !GamePanels.ControlsOver && MathF.Abs(mouse.Y - at.Y) < 11 * k && mouse.X > min.X - 9 * k && mouse.X < min.X + wide + 9 * k; cardOver |= over || cardHeldSlider == id; cardButton |= over || cardHeldSlider == id;
        if(over && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && cardHeldSlider == 0) cardHeldSlider = id; if(cardHeldSlider == id) { if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) cardHeldSlider = 0; else { t = Math.Clamp((mouse.X - min.X) / wide, 0, 1); value = t >= 1 ? most : t <= 0 ? least : CardStep_((long)(least * Math.Exp(span * t)), step, least, most); } }
        if(over && !ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) value = CardStep_(value + (long)MathF.Sign(ImGui.GetIO().MouseWheel) * Math.Max(step, CardRules.Round(value / 20.0)), step, least, most);
        draw.AddRectFilled(min - new Vector2(0, 3 * k), min + new Vector2(wide, 3 * k), ImGui.GetColorU32(new Vector4(1, 1, 1, .20f * a)), 3 * k); draw.AddRectFilled(min - new Vector2(0, 3 * k), min + new Vector2(wide * t, 3 * k), ImGui.GetColorU32(CardHud.CardWarm with { W = .85f * a }), 3 * k); var knob = min + new Vector2(wide * t, 0); draw.AddCircleFilled(knob, 8 * k, ImGui.GetColorU32(new Vector4(1, 1, 1, .96f * a)), 24); draw.AddCircle(knob, 8 * k, ImGui.GetColorU32(new Vector4(0, 0, 0, .28f * a)), 24, k); return value;
    }
    internal static long CardStep_(long v, long step, long least, long most) { var s = Math.Max(step, CardRules.Round(v / 60.0) / Math.Max(1, step) * step); return Math.Clamp(v / s * s, least, most); }
    /// <summary>A card from its picture: big, for your own.</summary>
    internal static void CardFace(ImDrawListPtr draw, int card, Vector2 at, float high, float a, float turn = 0) {
        var wide = high * 5 / 7; var picture = Textures.GetFromManifestResource(typeof(CardTables).Assembly, "GrabbySlappy.Ui.cards_sheet.png").GetWrapOrEmpty(); var cell = card < 0 ? 52 : card; const float cols = 9, rows = 6; Vector2 u0 = new((cell % 9) / cols, (cell / 9) / rows), u1 = u0 + new Vector2(1 / cols, 1 / rows); var (s, c) = MathF.SinCos(turn); Vector2 P(float x, float y) => at + new Vector2(x * c - y * s, x * s + y * c); float x = wide / 2, y = high / 2, d = high * .025f;
        draw.AddQuadFilled(P(-x + d, -y + d) + new Vector2(d), P(x, -y + d) + new Vector2(d), P(x, y) + new Vector2(d), P(-x + d, y) + new Vector2(d), ImGui.GetColorU32(new Vector4(0, 0, 0, .30f * a))); draw.AddImageQuad(picture.Handle, P(-x, -y), P(x, -y), P(x, y), P(-x, y), u0, new Vector2(u1.X, u0.Y), u1, new Vector2(u0.X, u1.Y), ImGui.GetColorU32(new Vector4(1, 1, 1, a)));
    }

    internal static float CardLines(ImDrawListPtr draw, string text, Vector2 at, float wide, float size, Vector4 ink) {
        var y = at.Y; var line = string.Empty; foreach(var word in text.Split(' ')) { var next = line.Length == 0 ? word : line + " " + word; if(GamePanels.Wide(next, size) > wide && line.Length > 0) { CardText(draw, line, new(at.X, y), size, ink, -1); y += size * 1.38f; line = word; } else line = next; } CardText(draw, line, new(at.X, y), size, ink, -1); return y + size * 1.38f;
    }
    internal bool cardButton { get; private set; } 
    internal static void CardShade(ImDrawListPtr draw, Vector2 min, Vector2 max, float k, float a) => GamePanels.Panel(draw, min, max - min, k, a);
}
