using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace GrabbySlappy;

/// <summary>The Quick Bar: a few slots on the screen, each an action you'd otherwise open a window for. What's on it, whether it's there, which slot
/// is picked for and what's on its way to it. Drawn by QuickBarView. What can go on it: QuickBarCatalog.cs. Its settings and its picker:
/// QuickBarWindow.cs. How it's kept: QuickBarData.cs.</summary>
internal sealed class QuickBar {
    private readonly Settings config;
    private readonly QuickCatalog catalog;
    private readonly Action save;
    private readonly Func<bool> notHere;            // (in a cutscene or a PvP match)
    private QuickBarSettings? draft;

    internal QuickBar(Settings config, QuickCatalog catalog, Action save, Func<bool> notHere) {
        (this.config, this.catalog, this.save, this.notHere) = (config, catalog, save, notHere);
        config.QuickBar = (config.QuickBar ?? new()).Tidy();
    }

    internal QuickBarSettings Kept => config.QuickBar;
    internal void Save() => save();

    /// <summary>The bar as it'd be, while its settings are open. Where it is and what's on it are always the kept ones: those
    /// change by dragging, not there.</summary>
    internal QuickBarSettings? Draft {
        get {
            if(draft == null) return null;
            var kept = Kept;
            (draft.X, draft.Y, draft.Slots) = (kept.X, kept.Y, kept.Slots);
            return draft;
        }
    }

    /// <summary>Shown like this from now on, and nothing kept. Null: as it's kept again.</summary>
    internal void Try(QuickBarSettings? bar) => draft = bar;

    /// <summary>The slot the picker's open for: outlined. -1: none.</summary>
    internal int Picking { get; private set; } = -1;
    internal void Pick(int slot) => Picking = slot;

    internal void Toggle() {
        var on = Kept.On = !Kept.On;
        if(Draft is { } tried) tried.On = on;   // (its settings open: there too, or nothing would seem to happen)
        Save();
    }

    internal void Assign(int slot, string? id) {
        Kept.Put(slot, id);
        Save();
    }

    /// <summary>An action being dragged to the bar: off this slot of it, or from a window (-1).</summary>
    internal (string Id, int From)? Dragged { get; private set; }
    internal bool Dragging => Dragged != null;
    internal void TakeUp(string id, int from) => Dragged = (id, from);
    internal void LetGo() => Dragged = null;

    /// <summary>(Right after a button) held and dragged off it, it's on its way to the bar. Still on the button: only a click with an
    /// unsteady hand - and a button not let go of over itself isn't clicked.</summary>
    internal bool DragFrom(string id) {
        if(Dragged?.Id == id) return true;
        if(!ImGui.IsItemActive() || ImGui.IsItemHovered() || !ImGui.IsMouseDragging(ImGuiMouseButton.Left, 8 * UiScale) || !Shown()) return false;
        if(!Dragging && catalog.Find(id) != null) TakeUp(id, -1);
        return Dragged?.Id == id;
    }

    internal bool Shown() => config.Enabled && (Draft ?? Kept) is { On: true } bar && !GameGui.GameUiHidden && !Client.IsGPosing &&
        !notHere() && WorldSteady() && Objects.LocalPlayer != null &&
        (bar.ShowInCombat || !Conditions[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat]);
}

/// <summary>The Quick Bar on the screen, as a row of the main window is drawn: its slots and their tooltips, moved by its end, sized with the wheel. What
/// a slot shows and does is its action's (QuickBarTypes.cs).</summary>
internal sealed class QuickBarView(QuickBar quickBar, QuickCatalog catalog, QuickBarWindow quickBarWindow, QuickPickWindow quickPickWindow) {
    private bool quickMoving;
    private float quickAlpha = 1f;
    private double quickSizeUntil;                  // (sized with the wheel just now: until when how big is shown)

    internal void Draw() {
        if(!quickBar.Shown()) {
            quickBar.LetGo();
            if(quickMoving) { quickMoving = false; quickBar.Save(); }
            return;
        }
        // (its settings open: as they'd be. Where it is and what's on it are never a draft)
        var kept = quickBar.Kept;
        var bar = quickBar.Draft ?? kept;
        var was = SetZoom(bar.Size);
        var s = UiScale;
        float slot = 34 * s, gap = 5 * s, pad = 5 * s, grip = 13 * s;
        var (columns, rows) = bar.Grid;
        var lead = bar.Vertical ? new Vector2(pad, grip) : new Vector2(grip, pad);
        var size = lead + new Vector2(columns, rows) * slot + new Vector2(columns - 1, rows - 1) * gap + new Vector2(pad);
        var view = ImGuiHelpers.MainViewport;
        var most = Vector2.Max(view.Size - size, Vector2.Zero);
        var at = Vector2.Clamp(new Vector2(kept.X, kept.Y) * view.Size - size / 2, Vector2.Zero, most) + view.Pos;
        at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));

        var over = ImGui.IsMouseHoveringRect(at, at + size, false);
        var awake = over || quickBar.Dragging || quickMoving || quickBar.Picking >= 0;
        var target = awake ? 1f : bar.Fade;
        quickAlpha += (target - quickAlpha) * (1 - MathF.Exp(-14 * ImGui.GetIO().DeltaTime));
        if(MathF.Abs(target - quickAlpha) < 0.01f) quickAlpha = target;

        ImGui.SetNextWindowPos(at);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.Alpha, quickAlpha);
        // (no NoBringToFrontOnFocus: with it, a bar first shown after the grab keys' see-through window would stay under that one -
        // and Ctrl, the wheel's key here, is one of them)
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove |
                                       ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;
        int hovered = -1, clicked = -1, rightClicked = -1, droppedOn = -1;
        var gripHovered = false;
        try {
            if(ImGui.Begin("##slappyquickbar", flags)) {
                using var zoomed = SharpFonts.Begin(bar.Size);
                var draw = ImGui.GetWindowDrawList();
                Look.CardBack(draw, at, at + size, Look.Coral);
                gripHovered = Grip(draw);
                for(var i = 0; i < bar.Shown; i++) {
                    var (column, row) = bar.Cell(i);
                    var corner = at + lead + new Vector2(column, row) * (slot + gap);
                    ImGui.SetCursorScreenPos(corner);
                    ImGui.PushID(i);
                    if(Slot(draw, corner, i, kept.Slots[i])) clicked = i;
                    ImGui.PopID();
                }
                // (past the slots: the bar's own settings)
                if(ImGui.IsWindowHovered() && hovered < 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) quickBarWindow.OpenFor(-1);
                // (kept right away, as moving it is - its settings open: there too)
                if(bar.WheelSize && !quickBar.Dragging && !quickMoving && ZoomDrag.Wheel(ref bar.Size, QuickBarSettings.SizeLeast, QuickBarSettings.SizeMost)) {
                    kept.Size = bar.Size;
                    quickSizeUntil = ImGui.GetTime() + 1.4;
                    quickBar.Save();
                }
            }
        } finally {
            ImGui.End();
            ImGui.PopStyleVar(4);
            SetZoom(was);
        }
        if(quickBar.Dragged is { } carried) Carried(carried.Id, carried.From);
        else if(over && ImGui.GetTime() < quickSizeUntil) PluginTip.Text($"Icon size: {MathF.Round(bar.Size * 100)}%");
        else if(hovered >= 0) SlotTip(hovered, kept.Slots[hovered]);
        else if(gripHovered && bar.WheelSize) PluginTip.Show(null, null, ("Move", "LMB + drag"), ("Resize", "Ctrl + Scroll"), ("Settings", "RMB"));
        else if(gripHovered) PluginTip.Show(null, null, ("Move", "LMB + drag"), ("Settings", "RMB"));
        // (last: what it does may open a window or change the slots)
        if(clicked >= 0) QuickPress(clicked, kept.Slots[clicked]);
        else if(rightClicked >= 0) QuickRightPress(rightClicked, kept.Slots[rightClicked]);

        // The end it's held by: dragged, it moves. Locked: only the main window's strip of colour.
        bool Grip(ImDrawListPtr draw) {
            if(bar.Locked) { quickMoving = false; return false; }
            var area = bar.Vertical ? new Vector2(size.X, grip) : new Vector2(grip, size.Y);
            ImGui.SetCursorScreenPos(at);
            ImGui.InvisibleButton("##quickgrip", area);
            var hot = ImGui.IsItemHovered() || ImGui.IsItemActive();
            if(hot) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            Look.IconText(draw, at + area / 2 + (bar.Vertical ? Vector2.Zero : new Vector2(1.5f * s, 0)), bar.Vertical ? FontAwesomeIcon.GripHorizontal : FontAwesomeIcon.GripVertical,
                hot ? Look.White : Look.Muted, 0.62f);
            if(ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0)) {
                quickMoving = true;
                // (from where it's drawn: pushed against an edge, it comes away from it at once)
                var middle = Vector2.Clamp(at - view.Pos + ImGui.GetIO().MouseDelta, Vector2.Zero, most) + size / 2;
                (kept.X, kept.Y) = (middle.X / view.Size.X, middle.Y / view.Size.Y);
            } else if(quickMoving) { quickMoving = false; quickBar.Save(); }
            return hot && !quickMoving;
        }

        bool Slot(ImDrawListPtr draw, Vector2 corner, int i, string? id) {
            var area = new Vector2(slot);
            var action = id == null ? null : catalog.Find(id);
            var now = action?.Now() ?? default;
            var lit = now.State is QuickState.On or QuickState.Waiting;
            var gone = id != null && action == null;
            var icon = id == null ? FontAwesomeIcon.Plus : gone ? FontAwesomeIcon.Question : now.State == QuickState.Waiting ? FontAwesomeIcon.Clock : action!.Icon;
            // (an empty one: only there to be seen when you're at the bar)
            if(id == null && !awake) return false;
            var dim = now.State is QuickState.NeedsTarget or QuickState.Unavailable;
            var accent = action?.Accent ?? Look.Muted;
            var pressed = Look.ActionButton("##quickslot", icon, null, area, lit, dim ? accent with { W = 0.4f } : accent, action?.Fill ?? Look.ActionBackground);
            if(action?.Letter is { } letter && now.State != QuickState.Waiting) {
                var px = ImGui.GetFontSize() * 0.72f;
                var wide = ImGui.CalcTextSize(letter).X * 0.72f;
                draw.AddText(ImGui.GetFont(), px, corner + new Vector2(slot - wide - 4 * s, slot - px - 2 * s), ImGui.GetColorU32(Look.White with { W = dim ? 0.5f : 0.95f }), letter);
            }
            if(ImGui.IsItemHovered()) hovered = i;
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) rightClicked = i;
            if(quickBar.Picking == i) draw.AddRect(corner, corner + area, ImGui.GetColorU32(Look.White), 5 * s, ImDrawFlags.None, 1.5f * s);
            // (picked up off the bar: onto another slot - or off it)
            if(id != null && !quickBar.Dragging && !bar.Locked && ImGui.IsItemActive() && !ImGui.IsItemHovered() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 8 * s)) quickBar.TakeUp(id, i);
            if(quickBar.Dragging && ImGui.IsMouseHoveringRect(corner - new Vector2(gap / 2), corner + area + new Vector2(gap / 2), false)) {
                droppedOn = i;
                draw.AddRect(corner, corner + area, ImGui.GetColorU32(Look.Teal), 5 * s, ImDrawFlags.None, 2 * s);
            }
            return pressed && !quickBar.Dragging;
        }

        // What's being dragged, under the mouse - and let go of.
        void Carried(string id, int from) {
            var removing = from >= 0 && !over;
            if(catalog.Find(id) is { } action) {
                var middle = ImGui.GetMousePos();
                var half = new Vector2(15 * UiScale);
                var draw = ImGui.GetForegroundDrawList();
                draw.AddRectFilled(middle - half, middle + half, ImGui.GetColorU32(Look.ActionBackground with { W = 0.95f }), 5 * UiScale);
                draw.AddRect(middle - half, middle + half, ImGui.GetColorU32(removing ? Look.Coral : action.Accent), 5 * UiScale);
                Look.IconText(draw, middle, removing ? FontAwesomeIcon.Times : action.Icon, removing ? Look.Coral : action.Accent, 0.92f);
            }
            if(ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
            quickBar.LetGo();
            if(droppedOn >= 0 && from >= 0) { if(droppedOn != from) { kept.Swap(from, droppedOn); quickBar.Save(); } }
            else if(droppedOn >= 0) quickBar.Assign(droppedOn, id);
            else if(removing) quickBar.Assign(from, null);
        }
    }

    /// <summary>What it's called in a log line. A favourite face has the name you gave it: that isn't sent.</summary>
    private static Instead QuickSaid(string id) => new(id, id.StartsWith("facefav:", StringComparison.Ordinal) ? "facefav" : id);

    private void QuickPress(int slot, string? id) {
        if(id == null) { quickPickWindow.OpenFor(slot); return; }
        if(catalog.Find(id) is not { } action) { quickBarWindow.OpenFor(slot); return; }
        var now = action.Now();
        try {
            if(ImGui.GetIO().KeyShift && action.Stop != null) { if(now.State is QuickState.On or QuickState.Waiting) catalog.Do(action.Stop); }
            else if(now.State != QuickState.Unavailable) catalog.Do(action.Press);
        } catch(Exception ex) { Log.Error(ex, $"Slappy & Grabby: the quick bar's {QuickSaid(id)} failed."); }
    }

    private void QuickRightPress(int slot, string? id) {
        // (on, but nothing else to do with it this moment - in the middle of a puff: nothing, not its settings in your face)
        if(!ImGui.GetIO().KeyShift || id == null || catalog.Find(id) is not { Other: { } other } action || action.Now().State != QuickState.On) { quickBarWindow.OpenFor(slot); return; }
        try { catalog.Do(other); } catch(Exception ex) { Log.Error(ex, $"Slappy & Grabby: the quick bar's {QuickSaid(id)} failed."); }
    }

    private void SlotTip(int slot, string? id) {
        if(id == null) { PluginTip.Show($"Slot {slot + 1}", "Or drag a button here from the main, Signs or RP Props window.", ("Add", "LMB"), ("Settings", "RMB")); return; }
        if(catalog.Find(id) is not { } action) { PluginTip.Show(catalog.Label(id), "Not available right now.", ("Change", "LMB")); return; }
        var now = action.Now();
        var title = action.OnTarget && Targets.Target is { } target ? $"{action.Label} - Target: {target.Name.TextValue}" : action.Label;
        var why = now.State switch {
            QuickState.Waiting => now.Why ?? "Waiting for a response.",
            QuickState.NeedsTarget => now.Why ?? "Select a target first.",
            QuickState.Unavailable => now.Why ?? "Not available right now.",
            _ => null,
        };
        var press = action.PressName?.Invoke() ?? action.Label;
        var actions = new List<(string, string)>(5);
        if(now.State != QuickState.Unavailable) actions.Add((press, "LMB"));
        if(action.Stop != null && now.State is (QuickState.On or QuickState.Waiting)) actions.Add((action.StopName ?? "Stop", "Shift + LMB"));
        if(now.State == QuickState.On && action.OtherName?.Invoke() is { } otherName) actions.Add((otherName, "Shift + RMB"));
        if(action.Key?.Invoke() is { } key and not 0) actions.Add(("Keybind", ComboLabel(key)));
        actions.Add(("Settings", "RMB"));
        PluginTip.Show(title, why, actions.ToArray());
    }
}
