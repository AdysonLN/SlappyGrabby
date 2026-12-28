using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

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

    private static float KeyWide(string key, float size) => Wide(key, size) + size * .72f;
    private static float KeysWide(string keys, float size) { var w = 0f; foreach(var key in keys.Split(' ')) w += (w > 0 ? size * .24f : 0) + KeyWide(key, size); return w; }
    /// <summary>One or a few keys ("Q E"), each on its badge, from there to the right. Returns how wide they are.</summary>
    internal static float Keys(ImDrawListPtr draw, string keys, Vector2 at, float size, float a) {
        var x = at.X; var high = size * 1.44f;
        foreach(var key in keys.Split(' ')) {
            if(x > at.X) x += size * .24f; var wide = KeyWide(key, size); Vector2 min = new(x, at.Y - high / 2), max = new(x + wide, at.Y + high / 2);
            draw.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(.20f, .20f, .21f, .97f * a)), size * .32f); draw.AddRect(min, max, ImGui.GetColorU32(new Vector4(1, 1, 1, .30f * a)), size * .32f);
            Text(draw, key, new(x + wide / 2, at.Y), size, White, a); x += wide;
        }
        return x - at.X;
    }
    private static float KeyLineWide((string Keys, string What)[] rows, float size) { var w = size * 1.5f; for(var i = 0; i < rows.Length; i++) w += (i > 0 ? size * 1.3f : 0) + (rows[i].Keys.Length > 0 ? KeysWide(rows[i].Keys, size) + size * .5f : 0) + Wide(rows[i].What, size); return w; }
    /// <summary>What the keys do, one beside the other on a dark strip; at: its middle.</summary>
    internal static void KeyLine(ImDrawListPtr draw, Vector2 at, float size, float k, float a, params (string Keys, string What)[] rows) {
        var wide = KeyLineWide(rows, size); var high = size * 2.3f; Panel(draw, at - new Vector2(wide, high) / 2, new(wide, high), k, a, .90f); var x = at.X - wide / 2 + size * .75f;
        for(var i = 0; i < rows.Length; i++) { if(i > 0) x += size * 1.3f; if(rows[i].Keys.Length > 0) x += Keys(draw, rows[i].Keys, new(x, at.Y), size, a) + size * .5f; Text(draw, rows[i].What, new(x, at.Y), size, White, a, -1); x += Wide(rows[i].What, size); }
    }
    /// <summary>What the keys do, one under the other, with how it's played under that. shown: false, and it's only measured.</summary>
    internal static Vector2 Hints(ImDrawListPtr draw, Vector2 min, string title, (string Keys, string What)[] rows, string tip, float wide, float k, float a, bool shown = true) {
        float size = 12.5f * k, pad = 11 * k, line = 21 * k; var keys = 0f; foreach(var (key, _) in rows) keys = MathF.Max(keys, KeysWide(key, size)); foreach(var (_, what) in rows) wide = MathF.Max(wide, keys + 9 * k + Wide(what, size) + 2 * pad);
        var tall = tip.Length > 0 ? Lines(draw, tip, default, wide - 2 * pad, size, Dim, a, false) + 9 * k : 0; var high = pad * 1.7f + size + rows.Length * line + tall; if(!shown) return new(wide, high);
        Panel(draw, min, new(wide, high), k, a); var y = min.Y + pad + size / 2; Heading(draw, title, new(min.X + pad, y), wide - 2 * pad, size * 1.04f, k, a); y += size / 2 + 5 * k + line / 2;
        foreach(var (key, what) in rows) { Keys(draw, key, new(min.X + pad, y), size * .94f, a); Text(draw, what, new(min.X + pad + keys + 9 * k, y), size, White, a, -1); y += line; }
        if(tip.Length > 0) { y += -line / 2 + 4 * k; draw.AddLine(new(min.X + pad, y), new(min.X + wide - pad, y), ImGui.GetColorU32(new Vector4(1, 1, 1, .16f * a)), MathF.Max(1, k)); Lines(draw, tip, new(min.X + pad, y + 4 * k), wide - 2 * pad, size, Dim, a); }
        return new(wide, high);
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
        var at = saved != null && saved.TryGetValue(id, out var had) && float.IsFinite(had.X + had.Y) ? view.Pos + new Vector2(had.X, had.Y) * view.Size : rest; var least = view.Pos - low; var most = view.Pos + view.Size - high; at = new(most.X < least.X ? rest.X : Math.Clamp(at.X, least.X, most.X), most.Y < least.Y ? rest.Y : Math.Clamp(at.Y, least.Y, most.Y)); return new(MathF.Round(at.X), MathF.Round(at.Y));
    }
    /// <summary>The mouse on it (min to max). free: not at one of its buttons. True: let go of. A double click: back where it was to begin with.</summary>
    internal bool Pulled(Dictionary<string, Vector3> saved, GameRoom view, Vector2 at, Vector2 min, Vector2 max, bool free, out bool over) {
        var mouse = ImGui.GetMousePos(); over = holds || mouse.X > min.X && mouse.Y > min.Y && mouse.X < max.X && mouse.Y < max.Y;
        if(!holds) { if(!over || !free || !ImGui.IsMouseClicked(ImGuiMouseButton.Left)) return false; (holds, Moved, grab, from) = (true, false, at - mouse, mouse); if(ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && saved.Remove(id)) { Moved = true; holds = false; return true; } return false; }
        if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) { holds = false; return true; }
        Moved |= Vector2.DistanceSquared(mouse, from) > 25; if(Moved) saved[id] = new(Vector2.Clamp((mouse + grab - view.Pos) / view.Size, Vector2.Zero, Vector2.One), 1); return false;
    }
}

/// <summary>A picture of the table on the screen: pulled about by itself, made bigger or smaller by its lower right corner, and it stays like that. stays: it isn't pulled about, only made bigger, by its upper left corner.</summary>
internal sealed class GameView(string id, bool stays = false) {
    private const float Least = .6f, Most = 3f;
    private bool moves, sizes; private Vector2 grab; private float was;
    internal bool Held => moves || sizes;

    /// <summary>Its upper left corner, and how much bigger it's been made. size: as it comes; rest: where it is till it's been moved (its corner, from the screen's).</summary>
    internal (Vector2 Min, float Scale) Place(Dictionary<string, Vector3>? saved, Vector2 pos, Vector2 view, Vector2 size, Vector2 rest) {
        var at = saved != null && saved.TryGetValue(id, out var had) && float.IsFinite(had.X + had.Y + had.Z) ? had : new Vector3(-1, -1, 1); var room = MathF.Min(view.X / MathF.Max(1, size.X), view.Y / MathF.Max(1, size.Y));
        var scale = Math.Clamp(at.Z, Least, MathF.Max(Least, MathF.Min(Most, room))); var left = Vector2.Max(view - size * scale, Vector2.Zero); if(stays) (at, rest) = (at with { X = -1 }, rest + size * (1 - scale)); var min = at.X < 0 ? Vector2.Clamp(rest, Vector2.Zero, left) : new Vector2(at.X, at.Y) * left;
        return (new(MathF.Round(pos.X + Math.Clamp(min.X, 0, left.X)), MathF.Round(pos.Y + Math.Clamp(min.Y, 0, left.Y))), scale);
    }
    /// <summary>The mouse on it. free: nothing else is meant by a click there, so it's pulled about. drawn: as much of it as there is just now. over: it's on it. True: let go of, to be saved.</summary>
    internal bool Pulled(ImDrawListPtr draw, Dictionary<string, Vector3> saved, Vector2 pos, Vector2 view, Vector2 size, Vector2 min, float scale, bool free, float k, float a, out bool over, Vector2? drawn = null) {
        var mouse = ImGui.GetMousePos(); var is_ = drawn ?? size; var max = min + is_ * scale; var corner = 17 * k; over = Held || mouse.X > min.X && mouse.Y > min.Y && mouse.X < max.X + 4 * k && mouse.Y < max.Y + 4 * k; var end = stays ? min : max; var side = stays ? 1 : -1; var onCorner = over && !moves && (mouse.X - end.X) * side < corner && (mouse.Y - end.Y) * side < corner;
        if(over) for(var i = 0; i < 3; i++) { var by = (4 + i * 4.5f) * k * side; draw.AddLine(new(end.X + by, end.Y + 3 * k * side), new(end.X + 3 * k * side, end.Y + by), ImGui.GetColorU32(new Vector4(1, 1, 1, (onCorner || sizes ? .95f : .5f) * a)), 1.6f * k); }
        if(!Held && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { if(onCorner) (sizes, grab, was) = (true, mouse, scale); else if(over && free && !stays) (moves, grab) = (true, mouse - min); }
        if(!Held) return false; if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)) { moves = sizes = false; return true; }
        if(sizes) { var way = Vector2.Normalize(is_); var from = stays ? max : min; scale = Math.Clamp(was * MathF.Abs(Vector2.Dot(mouse - from, way)) / MathF.Max(8, MathF.Abs(Vector2.Dot(grab - from, way))), Least, Most); if(ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) scale = 1; } else min = mouse - grab;
        var left = Vector2.Max(view - size * scale, Vector2.One); var share = Vector2.Clamp((min - pos) / left, Vector2.Zero, Vector2.One); saved[id] = new(share, scale); return false;
    }
}
