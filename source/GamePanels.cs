using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

// What the games put on the screen while you play: dark panels with a thin line round them, as the Signs and Faces windows have it, and keys on
// little badges, as the tooltips have them. Whatever's a picture of the table can be pulled about, and made bigger or smaller by its corner.
/// <summary>Draws the games' panels, their texts, key badges and hints.</summary>
internal static class GamePanels {
    internal static readonly Vector4 White = new(.95f, .95f, .95f, 1), Dim = new(.75f, .75f, .76f, 1), Back = new(.085f, .085f, .09f, .95f), Edge = new(1, 1, 1, .22f);

    internal static uint Ink(Vector4 ink, float a) => ImGui.GetColorU32(ink with { W = ink.W * a });
    internal static float Wide(string text, float size) => text.Length == 0 ? 0 : ImGui.CalcTextSizeA(SharpFonts.For(size), size, float.MaxValue, 0, text, out _).X;
    /// <summary>at: its middle up and down; side: below 0 it begins there, 0 its middle's there, above 0 it ends there.</summary>
    internal static void Text(ImDrawListPtr draw, string text, Vector2 at, float size, Vector4 ink, float a, int side = 0) {
        if(text.Length == 0 || a <= .004f) return;
        var wide = Wide(text, size); var min = at - new Vector2(side < 0 ? 0 : side > 0 ? wide : wide / 2, size / 2); min = new(MathF.Round(min.X), MathF.Round(min.Y)); var font = SharpFonts.For(size);
        draw.AddText(font, size, min + Vector2.One, ImGui.GetColorU32(new Vector4(0, 0, 0, .7f * ink.W * a)), text); draw.AddText(font, size, min, Ink(ink, a), text);
    }
    /// <summary>In as many lines as it takes. Returns how high it came to.</summary>
    internal static float Lines(ImDrawListPtr draw, string text, Vector2 at, float wide, float size, Vector4 ink, float a, bool shown = true) {
        var y = 0f; var line = string.Empty;
        foreach(var word in text.Split(' ')) { var next = line.Length == 0 ? word : line + " " + word; if(line.Length > 0 && Wide(next, size) > wide) { Put(); line = word; } else line = next; }
        Put(); return y;
        void Put() { if(shown) Text(draw, line, at + new Vector2(0, y + size * .69f), size, ink, a, -1); y += size * 1.38f; }
    }

    internal static void Panel(ImDrawListPtr draw, Vector2 min, Vector2 size, float k, float a, float dark = 1, float corner = 7) {
        draw.AddRectFilled(min, min + size, Ink(Back, a * dark), corner * k); draw.AddRect(min, min + size, Ink(Edge, a), corner * k, ImDrawFlags.None, MathF.Max(1, k));
    }
    // The games own mouse capture. Draw inside the same bounds even on hover.
    internal static void Action(ImDrawListPtr draw, Vector2 at, Vector2 half, float k, float a, bool over, bool selected = false) {
        var fill = selected ? Look.PanelSelection : Look.ActionBackground;
        if(over) fill = selected ? Vector4.Lerp(fill, White, .10f) : Look.ActionHover(ImGui.IsMouseDown(ImGuiMouseButton.Left));
        var edge = selected ? Look.PanelAccent : over ? Edge with { W = .48f } : Edge;
        draw.AddRectFilled(at - half, at + half, Ink(fill with { W = .96f }, a), 5 * k);
        draw.AddRect(at - half, at + half, Ink(edge, a), 5 * k, ImDrawFlags.None, MathF.Max(1, k));
    }

    internal static void BoardResult(ImDrawListPtr draw, Vector2 center, float limit, float k, float a, int winner, int seat, string reason) {
        var tie = winner == 2;
        var won = winner == seat;
        Result(draw, center, limit, k, a, tie ? "Draw" : won ? "Victory" : "Defeat", reason,
            tie ? FontAwesomeIcon.Handshake : won ? FontAwesomeIcon.Trophy : FontAwesomeIcon.Flag,
            tie ? Look.Sky : won ? Look.Teal : Look.Coral);
    }

    /// <summary>A round result with an icon, a headline and an optional explanation.</summary>
    internal static void Result(ImDrawListPtr draw, Vector2 center, float limit, float k, float a,
        string title, string detail, FontAwesomeIcon icon, Vector4 accent) {
        if(a <= .004f || title.Length == 0) return;
        var vp = ImGui.GetMainViewport();
        var width = MathF.Max(208 * k, MathF.Max(Wide(title, 23 * k) + 72 * k, Wide(detail, 14 * k) + 36 * k));
        width = MathF.Min(width, MathF.Min(limit, vp.Size.X - 12 * k));
        if(width < 80 * k) return;
        var size = new Vector2(width, (detail.Length > 0 ? 78 : 48) * k);
        var min = Vector2.Clamp(center - size / 2, vp.Pos, Vector2.Max(vp.Pos, vp.Pos + vp.Size - size));
        var mid = min.X + width / 2;
        var y = min.Y + 24 * k;
        Panel(draw, min, size, k, a);
        var font = 23 * k * MathF.Min(1, (width - 64 * k) / MathF.Max(1, Wide(title, 23 * k)));
        var x = mid - (Wide(title, font) + 30 * k) / 2;
        BubbleIcon(draw, new(x + 10 * k, y), icon, accent with { W = a }, 18 * k);
        Text(draw, title, new(x + 30 * k, y), font, accent, a, -1);
        if(detail.Length == 0) return;
        draw.AddLine(min + new Vector2(14, 46) * k, min + new Vector2(width - 14 * k, 46 * k), Ink(Edge, a));
        var sub = 14 * k * MathF.Min(1, (width - 24 * k) / MathF.Max(1, Wide(detail, 14 * k)));
        Text(draw, detail, new(mid, min.Y + 61 * k), sub, White, a);
    }

    internal static bool PlayerRow(ImDrawListPtr draw, Vector2 start, Vector2 end, bool active, float k, float a) {
        var mouse = ImGui.GetMousePos();
        var over = !ControlsOver && mouse.X >= start.X && mouse.X < end.X && mouse.Y >= start.Y && mouse.Y < end.Y
            && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        var pad = new Vector2(6 * k, 0);
        draw.AddRectFilled(start - pad, end + pad, Ink(active ? Look.Teal : White, a * (active ? .16f : over ? .10f : .035f)), 4 * k);
        return over;
    }

    internal static void Tool(ImDrawListPtr draw, Vector2 at, FontAwesomeIcon icon, string tip, float k, float a, bool over, bool selected, bool confirm = false) {
        Action(draw, at, new(12 * k), k, a, over, selected);
        var ink = icon is FontAwesomeIcon.Times or FontAwesomeIcon.SignOutAlt ? Look.Coral : White;
        BubbleIcon(draw, at, icon, ink with { W = a }, 12 * k);
        if((over || confirm) && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)) {
            var vp = ImGui.GetMainViewport();
            var center = at + new Vector2(0, at.Y - vp.Pos.Y < 54 * k ? 34 * k : -34 * k);
            var extent = new Vector2(KeyLineWide([("LMB", tip)], 13 * k) / 2, 15 * k);
            center = Vector2.Clamp(center, vp.Pos + extent, Vector2.Max(vp.Pos + extent, vp.Pos + vp.Size - extent));
            KeyLine(ImGui.GetForegroundDrawList(), center, 13 * k, k, a, ("LMB", tip));
        }
    }

    internal static void Hint(string text, Vector2 at, float a, float k, bool dim = false) {
        if(text.Length == 0 || a <= .004f) return;
        var draw = ImGui.GetForegroundDrawList();
        var view = ImGui.GetMainViewport();
        var size = new Vector2(Wide(text, 13 * k) + 18 * k, 24 * k);
        var low = view.Pos + new Vector2(2 * k);
        var min = Vector2.Clamp(at - size / 2, low, Vector2.Max(low, view.Pos + view.Size - size - new Vector2(2 * k)));
        Panel(draw, min, size, k, a, corner: 5);
        Text(draw, text, min + size / 2, 13 * k, dim ? Dim : White, a);
    }

    internal static void Details(Vector2 above, string title, float k, float a, params ReadOnlySpan<(string Label, string Value)> rows) {
        var draw = ImGui.GetForegroundDrawList();
        var view = ImGui.GetMainViewport();
        var width = MathF.Max(154 * k, Wide(title, 13 * k) + 32 * k);
        foreach(var (label, value) in rows)
            width = MathF.Max(width, Wide(label, 13 * k) + Wide(value, 13 * k) + 44 * k);
        var size = new Vector2(width, (38 + 21 * rows.Length) * k);
        var pos = above - new Vector2(width / 2, size.Y);
        if(pos.Y < view.Pos.Y) pos.Y = above.Y + 54 * k;
        pos = Vector2.Clamp(pos, view.Pos, Vector2.Max(view.Pos, view.Pos + view.Size - size));
        Panel(draw, pos, size, k, a);
        var left = pos.X + 11 * k;
        var right = pos.X + width - 11 * k;
        Text(draw, title, new(left, pos.Y + 14 * k), 13 * k, White, a, -1);
        draw.AddLine(new(left, pos.Y + 27 * k), new(right, pos.Y + 27 * k), Ink(Edge, a));
        var y = pos.Y + 41 * k;
        foreach(var (label, value) in rows) {
            Text(draw, label, new(left, y), 13 * k, Dim, a, -1);
            Text(draw, value, new(right, y), 13 * k, White, a, 1);
            y += 21 * k;
        }
    }

    /// <summary>A player's name anchored over the character, with room for a score or a second line.</summary>
    internal static Vector2 Nameplate(ImDrawListPtr draw, Vector2 at, string name, float font, float k, float a,
        Vector4 accent, string value = "", string detail = "", float dim = 1, float timer = -1) {
        if(a <= .004f) return default;
        var valueWidth = value.Length == 0 ? 0 : Wide(value, font) + 15 * k;
        var width = MathF.Max(Wide(name, font) + valueWidth, Wide(detail, 12 * k)) + 24 * k;
        var height = font + 15 * k;
        var min = at - new Vector2(width, height) / 2;
        var size = new Vector2(width, height + (detail.Length == 0 ? 0 : 15 * k));
        Panel(draw, min, size, k, a, corner: 5);
        var x = min.X + 11 * k;
        draw.AddRectFilled(min + new Vector2(3, 5) * k, min + new Vector2(5 * k, size.Y - 5 * k), Ink(accent, a * dim), k);
        Text(draw, name, new(x, at.Y), font, White, a * dim, -1);
        if(valueWidth > 0) {
            var split = min.X + width - valueWidth - 3 * k;
            draw.AddLine(new(split, at.Y - 6 * k), new(split, at.Y + 6 * k), Ink(Edge, a * dim));
            Text(draw, value, new(min.X + width - 11 * k, at.Y), font, accent, a * dim, 1);
        }
        if(detail.Length > 0) Text(draw, detail, new(x, at.Y + font / 2 + 8 * k), 12 * k, Dim, a, -1);
        var half = new Vector2(width, height) / 2;
        if(timer < 0) return half;
        var start = new Vector2(x, min.Y + size.Y - 4 * k);
        var track = new Vector2(width - 22 * k, 2 * k);
        draw.AddRectFilled(start, start + track, Ink(Edge, a), k);
        if(timer > 0) draw.AddRectFilled(start, start + new Vector2(track.X * timer, track.Y), Ink(timer < .25f ? Look.Coral : accent, a), k);
        return half;
    }
    internal static Vector2 TableHalf(string title, string action, string details, float k) {
        var width = MathF.Max(204 * k, Wide(title, 15 * k) + 78 * k);
        width = MathF.Max(width, Wide(details, 13 * k) + 28 * k);
        width = MathF.Max(width, Wide(action, 14 * k) + KeysWide("LMB", 13 * k) + 36 * k);
        return new(width / 2, (details.Length == 0 ? 32 : 43) * k);
    }

    internal static void TablePrompt(ImDrawListPtr draw, Vector2 at, Vector2 half, float k, float a,
        string title, string action, string details, bool can, bool hover) {
        Action(draw, at, half, k, a, can && hover);
        var heading = new Vector2(at.X, at.Y - half.Y + 17 * k);
        var gap = Wide(title, 15 * k) / 2 + 9 * k;
        var edge = half.X - 12 * k;
        Text(draw, title, heading, 15 * k, White, a);
        foreach(var side in (ReadOnlySpan<float>)[-1, 1])
            draw.AddLine(heading + new Vector2(side * gap, 0), heading + new Vector2(side * edge, 0), Ink(Edge, a), MathF.Max(1, k));
        if(details.Length > 0) Text(draw, details, heading + new Vector2(0, 22 * k), 13 * k, Dim, a);
        var y = at.Y + half.Y - 18 * k;
        if(can) {
            Text(draw, action, new(at.X - edge, y), 14 * k, White, a, -1);
            Keys(draw, "LMB", new(at.X + edge - KeysWide("LMB", 13 * k), y), 13 * k, a);
            if(hover) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        } else Text(draw, action, new(at.X, y), 14 * k, Dim, a);
    }

    /// <summary>A name with a line after it, as the windows' headings have it.</summary>
    internal static void Heading(ImDrawListPtr draw, string text, Vector2 at, float wide, float size, float k, float a) {
        Text(draw, text, at, size, White, a, -1); var from = Wide(text, size) + 9 * k; if(from < wide) draw.AddLine(at + new Vector2(from, 0), at + new Vector2(wide, 0), ImGui.GetColorU32(new Vector4(1, 1, 1, .16f * a)), MathF.Max(1, k));
    }
    /// <summary>A soft shadow under something lying there.</summary>
    internal static void Shadow(ImDrawListPtr draw, Vector2 min, Vector2 max, float k, float a, float corner = 3) {
        var down = new Vector2(0, 4 * k);
        for(var i = 7; i >= 1; i--) { var by = new Vector2(i * 1.9f * k); draw.AddRectFilled(min - by + down, max + by + down, ImGui.GetColorU32(new Vector4(0, 0, 0, .085f * a)), (corner + i * 1.9f) * k); }
    }

    // ---- keys on badges

    private static float KeyWide(string key, float size) => Wide(key, size) + size * .68f;
    private static (string First, string Second) KeyPair(string keys) => keys switch {
        "A D" => ("A", "D"),
        "Q D" => ("Q", "D"),
        "A E" => ("A", "E"),
        "Q E" => ("Q", "E"),
        _ => (keys, "")
    };
    private static float KeysWide(string keys, float size) {
        var (first, second) = KeyPair(keys);
        return KeyWide(first, size) + (second.Length == 0 ? 0 : size * .24f + KeyWide(second, size));
    }
    /// <summary>One or a few keys ("Q E"), each on its badge, from there to the right. Returns how wide they are.</summary>
    internal static float Keys(ImDrawListPtr draw, string keys, Vector2 at, float size, float a) {
        var (first, second) = KeyPair(keys);
        var width = Badge(first, at.X);
        if(second.Length == 0) return width;
        width += size * .24f;
        return width + Badge(second, at.X + width);

        float Badge(string key, float left) {
            var wide = KeyWide(key, size);
            var high = size * 1.32f;
            Vector2 min = new(left, at.Y - high / 2), max = new(left + wide, at.Y + high / 2);
            PluginTip.BadgeBack(draw, min, max, size * .34f, false, a);
            Text(draw, key, new(left + wide / 2, at.Y), size, White, a);
            return wide;
        }
    }
    private static float KeyLineWide(ReadOnlySpan<(string Keys, string What)> rows, float size) { var w = size * 1.5f; for(var i = 0; i < rows.Length; i++) w += (i > 0 ? size * 1.3f : 0) + (rows[i].Keys.Length > 0 ? KeysWide(rows[i].Keys, size) + size * .5f : 0) + Wide(rows[i].What, size); return w; }
    /// <summary>What the keys do, one beside the other on a dark strip; at: its middle.</summary>
    internal static void KeyLine(ImDrawListPtr draw, Vector2 at, float size, float k, float a, params ReadOnlySpan<(string Keys, string What)> rows) {
        var wide = KeyLineWide(rows, size); var high = size * 2.3f; Panel(draw, at - new Vector2(wide, high) / 2, new(wide, high), k, a, .90f); var x = at.X - wide / 2 + size * .75f;
        for(var i = 0; i < rows.Length; i++) { if(i > 0) x += size * 1.3f; if(rows[i].Keys.Length > 0) x += Keys(draw, rows[i].Keys, new(x, at.Y), size, a) + size * .5f; Text(draw, rows[i].What, new(x, at.Y), size, White, a, -1); x += Wide(rows[i].What, size); }
    }
    // HUDs use raw mouse coordinates, so a drag on the help panel must not also hit a game underneath.
    private static int controlsFrame = -1;
    internal static bool ControlsOver => controlsFrame == ImGui.GetFrameCount();
    /// <summary>A click there isn't the game's: it's on that panel, on somebody's window, or there's a menu open that it's for.</summary>
    internal static bool MouseTaken => ControlsOver || MenuOpen || ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow | ImGuiHoveredFlags.AllowWhenBlockedByPopup | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
    internal static bool MenuOpen => ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);

    /// <summary>Every game's, as they're kept: which are put away (Settings.RpKeysHidden), where they've been moved to (RpGameViews).</summary>
    internal static readonly string[] AllControls = ["racehelp", "poolhelp", "pokerhelp", "blackjackhelp", "roulettehelp", "chesshelp", "checkershelp", "ballhelp", "darthelp", "fighthelp"];
    internal static bool ControlsShown(Settings config, string id) => config.RpKeysHidden?.Contains(id) != true;
    internal static void ShowControls(Settings config, string id, bool shown) {
        var hidden = config.RpKeysHidden ??= [];
        if(shown) hidden.Remove(id); else if(!hidden.Contains(id)) hidden.Add(id);
    }

    /// <summary>What the keys do in a game, on a panel that's moved, sized and put away - in a race it stays where it is.</summary>
    internal static void Controls(ImDrawListPtr draw, GameView panel, Settings config, Action save, GameRoom view,
        string title, float k, float a, string tip, params ReadOnlySpan<(string Keys, string What)> rows) {
        if(!ControlsShown(config, panel.Id)) return;
        var size = 13 * k;
        var width = MathF.Max(222 * k, Wide(title, size) + 74 * k);
        var count = 0;
        foreach(var (key, action) in rows) {
            if(key.Length == 0) continue;
            width = MathF.Max(width, Wide(action, size) + KeysWide(key, size) + 44 * k);
            count++;
        }
        var height = (40 + 24 * count) * k;
        if(tip.Length > 0) height += Lines(draw, tip, default, width - 24 * k, size, Dim, a, false) + 12 * k;
        var whole = new Vector2(width, height);
        var views = config.RpGameViews ??= new();
        var (min, by) = panel.Place(views, view.Pos, view.Size, whole, new(24 * k, view.Size.Y - height - 72 * k));
        var unit = k * by;
        size *= by;
        var left = min.X + 12 * unit;
        var right = min.X + width * by - 12 * unit;
        var y = min.Y + 16 * unit;
        Panel(draw, min, whole * by, unit, a);
        Heading(draw, title, new(left, y), right - left - (panel.Stays ? 22 : 44) * unit, size, unit, a);
        for(var i = -1; i <= 1 && !panel.Stays; i++) {
            var line = y + i * 4 * unit;
            draw.AddLine(new(right - 34 * unit, line), new(right - 22 * unit, line), Ink(Dim, .8f * a), unit);
        }
        var cross = new Vector2(right - 5 * unit, y);
        var mouse = ImGui.GetMousePos() - cross;
        var onCross = !panel.Held && MathF.Abs(mouse.X) < 11 * unit && MathF.Abs(mouse.Y) < 11 * unit;
        foreach(var side in (ReadOnlySpan<float>)[-1, 1])
            draw.AddLine(cross + new Vector2(-4, -4 * side) * unit, cross + new Vector2(4, 4 * side) * unit, Ink(onCross ? White : Dim, a), 1.5f * unit);
        y += 24 * unit;
        foreach(var (key, action) in rows) {
            if(key.Length == 0) continue;
            Text(draw, action, new(left, y), size, White, a, -1);
            Keys(draw, key, new(right - KeysWide(key, size), y), size, a);
            y += 24 * unit;
        }
        if(tip.Length > 0) {
            y -= 7 * unit;
            draw.AddLine(new(left, y), new(right, y), Ink(Edge, a));
            Lines(draw, tip, new(left, y + 7 * unit), right - left, size, Dim, a);
        }
        if(!panel.Held && MenuOpen) {
            if(panel.ResetMenu(views, false)) save();
            return;
        }
        if(!panel.Held && (ControlsOver || ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow))) return;
        var over = onCross;
        if(panel.Stays && GameWindowTools.Zoom(views, panel.Id, min, min + whole * by, by, ImGui.IsMouseHoveringRect(min, min + whole * by, false))) save();
        if(!panel.Stays) { if(panel.Pulled(draw, views, view.Pos, view.Size, whole, min, by, !onCross, k, a, out over)) save(); }
        if(!over) return;
        controlsFrame = ImGui.GetFrameCount();
        ImGui.SetNextFrameWantCaptureMouse(true);
        if(!onCross) { ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll); return; }
        Hint("Hide. Show again in the Games window", cross - new Vector2(0, 26 * unit), a, k);
        if(ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { ShowControls(config, panel.Id, false); save(); }
    }
}

/// <summary>Where a game's things may be on the screen: 16 to 9, in the middle of it, however wide it is. From, Whole: all of the screen.</summary>
internal readonly record struct GameRoom(Vector2 Pos, Vector2 Size, Vector2 From, Vector2 Whole) {
    internal static GameRoom Now { get { var view = ImGui.GetMainViewport(); return Of(view.Pos, view.Size); } }
    internal static GameRoom Of(Vector2 from, Vector2 whole) { var wide = MathF.Min(whole.X, MathF.Round(whole.Y * 16 / 9f)); return new(new(from.X + MathF.Round((whole.X - wide) / 2), from.Y), new(wide, whole.Y), from, whole); }
    /// <summary>Something's middle, kept as it was from the screen's corner: in here, all of it.</summary>
    internal Vector2 At(Vector2 saved, Vector2 half) { var low = Pos - From + half; return From + Vector2.Clamp(saved, low, Vector2.Max(low, Pos - From + Size - half)); }
}

/// <summary>Something of a game's that's pulled about, whatever its size just now: kept by its middle.</summary>
internal sealed class GameSpot(string id) {
    private bool holds; private Vector2 grab, from;
    /// <summary>Pulled somewhere else, not only clicked.</summary>
    internal bool Moved { get; private set; }
    internal bool Held => holds;
    /// <summary>rest: where it is till it's been moved. low, high: how far it goes from there, to either side.</summary>
    internal Vector2 Place(Dictionary<string, Vector3>? saved, GameRoom view, Vector2 rest, Vector2 low, Vector2 high) {
        var at = saved != null && saved.TryGetValue(id, out var had) && had.X >= 0 && float.IsFinite(had.X + had.Y) ? view.Pos + new Vector2(had.X, had.Y) * view.Size : rest; var least = view.Pos - low; var most = view.Pos + view.Size - high; at = new(most.X < least.X ? rest.X : Math.Clamp(at.X, least.X, most.X), most.Y < least.Y ? rest.Y : Math.Clamp(at.Y, least.Y, most.Y)); return new(MathF.Round(at.X), MathF.Round(at.Y));
    }
    /// <summary>The mouse on it (min to max). free: not at one of its buttons. True: let go of. A double click: back where it was to begin with.</summary>
    internal bool Pulled(Dictionary<string, Vector3> saved, GameRoom view, Vector2 at, Vector2 min, Vector2 max, bool free, out bool over) {
        var mouse = ImGui.GetMousePos(); over = holds || !GamePanels.MouseTaken && mouse.X > min.X && mouse.Y > min.Y && mouse.X < max.X && mouse.Y < max.Y;
        if(GameWindowTools.Zoom(saved, id, min, max, GameWindowTools.Scale(saved, id), over && !holds) ||
            id != "boardtop" && GameWindowTools.ResetMenu(id, over && !holds && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) && GameWindowTools.Reset(saved, id)) {
            Moved = true;
            return true;
        }
        if(!holds) { if(!over || !free || !ImGui.IsMouseClicked(ImGuiMouseButton.Left)) return false; (holds, Moved, grab, from) = (true, false, at - mouse, mouse); if(ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && GameWindowTools.Reset(saved, id)) { Moved = true; holds = false; return true; } return false; }
        if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) { holds = false; return true; }
        Moved |= Vector2.DistanceSquared(mouse, from) > 25; if(Moved) saved[id] = new(Vector2.Clamp((mouse + grab - view.Pos) / view.Size, Vector2.Zero, Vector2.One), GameWindowTools.Scale(saved, id)); return false;
    }
}

/// <summary>A picture of the table on the screen: pulled about by itself, made bigger or smaller by its lower right corner, and it stays like that. stays: it isn't pulled about, only made bigger, by its upper left corner.</summary>
internal sealed class GameView(string id, bool stays = false) {
    internal string Id => id;
    internal bool Stays => stays;
    private const float Least = .6f, Most = 3f;
    private bool moves, sizes; private Vector2 grab; private float was;
    internal bool Held => moves || sizes;

    // Keep the zoom factor. A negative X makes Place use the original anchor.
    internal bool ResetMenu(Dictionary<string, Vector3> saved, bool open) {
        return !stays && GameWindowTools.ResetMenu(id, open) && GameWindowTools.Reset(saved, id);
    }

    /// <summary>Its upper left corner, and how much bigger it's been made. size: as it comes; rest: where it is till it's been moved (its corner, from the screen's).</summary>
    internal (Vector2 Min, float Scale) Place(Dictionary<string, Vector3>? saved, Vector2 pos, Vector2 view, Vector2 size, Vector2 rest) {
        var at = saved != null && saved.TryGetValue(id, out var had) && float.IsFinite(had.X + had.Y + had.Z) ? had : new Vector3(-1, -1, 1); var room = MathF.Min(view.X / MathF.Max(1, size.X), view.Y / MathF.Max(1, size.Y));
        var scale = Math.Clamp(at.Z, Least, MathF.Max(Least, MathF.Min(Most, room))); var left = Vector2.Max(view - size * scale, Vector2.Zero); if(stays) (at, rest) = (at with { X = -1 }, rest + new Vector2(id == "racehelp" ? 0 : size.X, size.Y) * (1 - scale)); var min = at.X < 0 ? Vector2.Clamp(rest, Vector2.Zero, left) : new Vector2(at.X, at.Y) * left;
        return (new(MathF.Round(pos.X + Math.Clamp(min.X, 0, left.X)), MathF.Round(pos.Y + Math.Clamp(min.Y, 0, left.Y))), scale);
    }
    /// <summary>The mouse on it. free: nothing else is meant by a click there, so it's pulled about. drawn: as much of it as there is just now. over: it's on it. True: let go of, to be saved.</summary>
    internal bool Pulled(ImDrawListPtr draw, Dictionary<string, Vector3> saved, Vector2 pos, Vector2 view, Vector2 size, Vector2 min, float scale, bool free, float k, float a, out bool over, Vector2? drawn = null) {
        var mouse = ImGui.GetMousePos(); var is_ = drawn ?? size; var max = min + is_ * scale; var corner = 17 * k; over = Held || !GamePanels.MouseTaken && mouse.X > min.X && mouse.Y > min.Y && mouse.X < max.X + 4 * k && mouse.Y < max.Y + 4 * k; var end = stays ? min : max; var side = stays ? 1 : -1; var onCorner = over && !moves && (mouse.X - end.X) * side < corner && (mouse.Y - end.Y) * side < corner;
        if(GameWindowTools.Zoom(saved, id, min, max, scale, over && !Held, size)) return true;
        if(ResetMenu(saved, over && !Held && (id is not ("wheelplan" or "pool") || free) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))) return true;
        if(over) for(var i = 0; i < 3; i++) { var by = (4 + i * 4.5f) * k * side; draw.AddLine(new(end.X + by, end.Y + 3 * k * side), new(end.X + 3 * k * side, end.Y + by), ImGui.GetColorU32(new Vector4(1, 1, 1, (onCorner || sizes ? .95f : .5f) * a)), 1.6f * k); }
        if(!Held && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow) && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { if(onCorner) (sizes, grab, was) = (true, mouse, scale); else if(over && free && !stays) (moves, grab) = (true, mouse - min); }
        if(!Held) return false; if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) { moves = sizes = false; return true; }
        if(sizes) { var way = Vector2.Normalize(is_); var from = stays ? max : min; scale = Math.Clamp(was * MathF.Abs(Vector2.Dot(mouse - from, way)) / MathF.Max(8, MathF.Abs(Vector2.Dot(grab - from, way))), Least, Most); if(ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) scale = 1; } else min = mouse - grab;
        var left = Vector2.Max(view - size * scale, Vector2.One); var share = Vector2.Clamp((min - pos) / left, Vector2.Zero, Vector2.One); saved[id] = new(share, scale); return false;
    }
}
