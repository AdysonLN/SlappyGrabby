using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using SlappyProps;

namespace GrabbySlappy;

/// <summary>As wide as the other windows, as high as what's in it.</summary>
internal abstract class FitWindow : CharacterListWindow {
    private bool was; private float tall; protected GameParts its { get; }
    protected FitWindow(GameParts parts, string name) : base(name) {
        its = parts;
        SizeCondition = ImGuiCond.Always;
    }
    protected Settings config => its.Config;
    protected void Save() => its.Save();
    /// <summary>There while it's wanted. (Was up, and isn't any more: they've closed it themselves)</summary>
    internal void Up(bool wants, Action shut) { if(was && !IsOpen && wants) { shut(); wants = false; } IsOpen = was = wants; }
    /// <summary>Where it is the first time, and which point of it's there (0 to 1).</summary>
    protected virtual (Vector2 At, Vector2 Pivot) First { get { var view = ImGui.GetMainViewport(); return (view.Pos + view.Size / 2, new(.5f)); } }
    public override void PreDraw() { base.PreDraw(); var (at, pivot) = First; ImGui.SetNextWindowPos(at, ImGuiCond.FirstUseEver, pivot); if(tall <= 0) return; var width = MathF.Min(ImGui.GetMainViewport().WorkSize.X, WindowWidth() * GameWindowTools.Scale(config.RpGameViews, WindowName)); var most = MathF.Min(tall, ImGui.GetMainViewport().WorkSize.Y); ImGui.SetNextWindowSizeConstraints(new Vector2(width, most), new Vector2(width, most)); Size = null; Flags = tall > most + 1 ? Flags & ~(ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse) : Flags | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse; }
    protected sealed override void DrawBody() {
        var views = config.RpGameViews ??= new();
        var zoom = GameWindowTools.Scale(views, WindowName);
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        var hover = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        if(GameWindowTools.Zoom(views, WindowName, pos, pos + size, zoom, hover, new(WindowWidth(), 1), true)) Save();
        if(GameWindowTools.ResetMenu(WindowName, hover && !ImGui.IsAnyItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))) {
            var (at, pivot) = First;
            ImGui.SetWindowPos(at - size * pivot);
        }
        using var scaled = new WindowScale.WindowZoom(zoom);
        using var fonts = SharpFonts.Begin(zoom);
        Body(ImGui.GetContentRegionAvail().X);
        tall = MathF.Ceiling(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + ImGui.GetStyle().WindowPadding.Y);
    }
    protected abstract void Body(float width);

    protected static float Em => ImGui.GetFontSize(); protected static float Gap => ImGui.GetStyle().ItemSpacing.X;
    /// <summary>One of a few, side by side.</summary>
    protected static int Picks(string id, string[] names, int now, float width) { ImGui.PushID(id); var one = (width - (names.Length - 1) * Gap) / names.Length; for(var i = 0; i < names.Length; i++) { if(i > 0) ImGui.SameLine(); if(Look.PanelChoice(names[i], one, i == now)) now = i; Look.PanelOutline(i == now); } ImGui.PopID(); return now; }
    /// <summary>What a row's for, at its left. The rest of it: that wide.</summary>
    protected static float Label(string says, float width) { var wide = 7.2f * Em; ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(says); ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + wide); return width - wide; }
    protected static void Note(string says) { ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled)); ImGui.TextWrapped(says); ImGui.PopStyleColor(); }
    protected static void Bad(string says) { ImGui.PushStyleColor(ImGuiCol.Text, Look.Coral); ImGui.TextWrapped(says); ImGui.PopStyleColor(); }
    protected static bool Button(string label, FontAwesomeIcon icon, float width, Vector4 ink, bool can = true, string? hint = null) { ImGui.BeginDisabled(!can); var hit = Look.ToolButton(label, icon, width, ink, hint: hint); ImGui.EndDisabled(); Look.PanelOutline(false); return hit; }

    private string typingId = string.Empty, typed = string.Empty;
    /// <summary>So much gil: typed ("5m", "250k", "1,000,000"), or pulled along its line, bigger steps further up. none: what nothing means, if it may be nothing.</summary>
    protected long Gil(string id, string label, long value, long least, long most, long step, float width, string none = "") {
        least = Math.Max(1, least); most = Math.Max(least, most); ImGui.PushID(id); ImGui.AlignTextToFramePadding(); ImGui.TextUnformatted(label); var box = 10.5f * Em; ImGui.SameLine(ImGui.GetStyle().WindowPadding.X + width - box); ImGui.SetNextItemWidth(box);
        var text = typingId == id ? typed : value <= 0 && none.Length > 0 ? none : CardRules.Full(value); if(ImGui.InputText("##typed", ref text, 24)) typed = text; if(ImGui.IsItemActive()) { if(typingId != id) (typingId, typed) = (id, text); } else if(typingId == id) { typingId = string.Empty; if(CardRules.Read(typed) is { } v) value = v <= 0 && none.Length > 0 ? 0 : Math.Clamp(v, least, most); }
        var span = Math.Log((double)most / least); var t = span < 1e-6 ? 1f : (float)Math.Clamp(Math.Log((double)Math.Max(value, least) / least) / span, 0, 1); ImGui.SetNextItemWidth(width); if(ImGui.SliderFloat("##line", ref t, 0, 1, "", ImGuiSliderFlags.NoInput)) value = t >= .9995f ? most : t <= .0005f ? least : CardButtons.CardStep_((long)(least * Math.Exp(span * t)), Math.Max(1, step), least, most); ImGui.PopID(); return value;
    }
}
