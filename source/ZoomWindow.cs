using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace GrabbySlappy;

// The windows' resizing: drag a window's edge or corner and everything in it - text, buttons, sliders, spacing - grows or
// shrinks with it, its shape kept; nothing's ever cut off. How big each was made is kept for next time.
public sealed partial class Plugin {
    /// <summary>How much bigger than as it comes the window being drawn right now is (1 outside one).</summary>
    internal static float UiZoom = 1f;
    /// <summary>The UI's scale for what's being drawn now: Dalamud's own, times the window's.</summary>
    internal static float UiScale => Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale * UiZoom;

    // Dragging a window's edge or corner: ImGui's own resize bent onto the window's shape and held between its smallest and
    // biggest zoom, so the frame stays round what's drawn (it used to follow the mouse into empty space and jump back on
    // release). Near the size it comes, it catches there.
    internal static unsafe class ZoomDrag {
        private const float Catch = 0.03f;
        private static Vector2 chrome, natural;
        private static float least, most;
        private static readonly ImGuiSizeCallback Keep = Fit;   // (held here: native code calls it)

        /// <summary>Right before the window's Begin: its size can only be chrome + natural * zoom, zoom from least to most.</summary>
        public static void Constrain(Vector2 chromeSize, Vector2 naturalSize, float leastZoom, float mostZoom) {
            // (not drawn yet: any size)
            if(naturalSize.X < 1f || naturalSize.Y < 1f) { ImGui.SetNextWindowSizeConstraints(new Vector2(40, 30), new Vector2(6000, 6000)); return; }
            chrome = chromeSize;
            natural = naturalSize;
            least = leastZoom;
            most = mostZoom;
            ImGui.SetNextWindowSizeConstraints(new Vector2(1, 1), new Vector2(20000, 20000), Keep, null);
        }

        /// <summary>A zoom this close to 1 is 1.</summary>
        public static float Snap(float zoom) => MathF.Abs(zoom - 1f) < Catch ? 1f : zoom;

        /// <summary>Ctrl + the mouse wheel over the window: a notch a tenth bigger or smaller, landing on whole tenths.</summary>
        public static bool Wheel(ref float zoom, float least, float most) {
            var io = ImGui.GetIO();
            if(!io.KeyCtrl || io.MouseWheel == 0 || !ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows)) return false;
            var tenths = io.MouseWheel > 0 ? MathF.Floor(zoom * 10f + 0.01f) + 1f : MathF.Ceiling(zoom * 10f - 0.01f) - 1f;
            var next = Math.Clamp(tenths / 10f, least, most);
            if(MathF.Abs(next - zoom) < 0.001f) return false;
            zoom = next;
            return true;
        }

        // (called from inside ImGui: nothing may throw out of it, that would take the game down)
        private static void Fit(ImGuiSizeCallbackData* data) {
            try {
                var want = data->DesiredSize;
                var now = data->CurrentSize;
                if(want == now) return;
                var room = want - chrome;
                // (a side dragged: its width says how big; the top or bottom: its height; a corner: as near the mouse as the shape goes)
                var zoom = want.Y == now.Y ? room.X / natural.X
                    : want.X == now.X ? room.Y / natural.Y
                    : Vector2.Dot(room, natural) / natural.LengthSquared();
                var fit = chrome + natural * Snap(Math.Clamp(zoom, least, most));
                // (a side dragged: only that side here - the window grows the other way itself, from its top left. Grown
                // here, ImGui would move the window up or left to make room)
                data->DesiredSize = want.Y == now.Y ? new Vector2(fit.X, now.Y) : want.X == now.X ? new Vector2(now.X, fit.Y) : fit;
            } catch(Exception) { }
        }
    }

    // (the small windows: no longer zoomed with their size - text and buttons keep Dalamud's size, the window as its flags
    // say: auto-sized ones just big enough for what's in them)
    internal abstract class ZoomWindow : Window {
        protected readonly Plugin plugin;

        protected ZoomWindow(Plugin plugin, string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None) : base(name, flags) {
            this.plugin = plugin;
        }

        /// <summary>What's in the window.</summary>
        protected abstract void DrawBody();

        // (fields as wide as they were, not 65% of the window)
        public sealed override void Draw() {
            using var controls = new PanelStyle();
            ImGui.PushItemWidth(ImGui.GetFontSize() * 16f);
            try { DrawBody(); } finally { ImGui.PopItemWidth(); }
        }
    }

    /// <summary>One window's resizing (inside its Begin): what's in it drawn as big as the window's been dragged.</summary>
    internal sealed class Zoom {
        private readonly string key;
        private const float Least = 0.8f, Most = 2.5f;   // (smaller than 0.8: too small to use)
        private float kept = -1f;
        private int lastFrame = -10;
        private Vector2 natural, chrome, lastSize;
        private bool dragged;

        public Zoom(string name) {
            var at = name.IndexOf("###", StringComparison.Ordinal);
            key = at >= 0 ? name[(at + 3)..] : name;
        }

        /// <summary>A window's flags made resizable: not auto-sized, no scrollbar (it's always just big enough).</summary>
        public static ImGuiWindowFlags Flags(ImGuiWindowFlags flags) =>
            (flags & ~(ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize)) | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

        /// <summary>Before the window's Begin: while it's dragged, its frame keeps its shape.</summary>
        public void Fit() => ZoomDrag.Constrain(chrome, natural, Least, Most);

        public void Run(Plugin plugin, Action body) {
            var config = plugin.config;
            // (never sized on its own: as big as the size last picked for any window - looked at again each time it opens)
            var frame = ImGui.GetFrameCount();
            if(frame != lastFrame + 1 && !config.WindowZooms.ContainsKey(key)) kept = -1f;
            lastFrame = frame;
            if(kept < 0) kept = Math.Clamp(config.WindowZooms.TryGetValue(key, out var z) ? z : config.LastWindowZoom, Least, Most);
            var padding = ImGui.GetStyle().WindowPadding;
            var start = ImGui.GetCursorStartPos();
            var size = ImGui.GetWindowSize();
            // (dragged bigger or smaller: from the side that moved most - how much bigger it's all drawn. Only while it's
            // really being dragged - the mouse held on this window: its size changing any other way (opened again, put
            // back on the screen, what's in it changing) isn't a new zoom - taken for one, it shrank windows away)
            var resizing = ImGui.IsMouseDown(ImGuiMouseButton.Left) && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
            if(natural.X > 1f && lastSize != default && (resizing || dragged)) {
                var dx = MathF.Abs(size.X - lastSize.X);
                var dy = MathF.Abs(size.Y - lastSize.Y);
                if(dx > 0.5f || dy > 0.5f) {
                    var fromWidth = (size.X - start.X - padding.X) / natural.X;
                    var fromHeight = (size.Y - start.Y - padding.Y) / natural.Y;
                    kept = ZoomDrag.Snap(Math.Clamp(dx >= dy ? fromWidth : fromHeight, Least, Most));
                    dragged = true;
                }
            }
            if(dragged && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) {
                dragged = false;
                config.WindowZooms[key] = config.LastWindowZoom = kept;
                plugin.Save();
            }
            if(natural.X > 1f && ZoomDrag.Wheel(ref kept, Least, Most)) {
                config.WindowZooms[key] = config.LastWindowZoom = kept;
                plugin.Save();
            }

            var style = ImGui.GetStyle();
            var was = UiZoom;
            UiZoom = kept;
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, style.FramePadding * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, style.ItemSpacing * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, style.ItemInnerSpacing * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, style.CellPadding * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.IndentSpacing, style.IndentSpacing * kept);
            ImGui.PushStyleVar(ImGuiStyleVar.GrabMinSize, style.GrabMinSize * kept);
            try {
                // (drawn as one group - how big that comes out, the window's made; items as wide as in an auto-sized window)
                SharpFonts.Begin(kept);
                ImGui.PushItemWidth(ImGui.GetFontSize() * 16f);
                ImGui.BeginGroup();
                try { body(); }
                finally { ImGui.EndGroup(); ImGui.PopItemWidth(); }
            } finally {
                ImGui.PopStyleVar(6);
                UiZoom = was;
                SharpFonts.End();
            }
            var used = ImGui.GetItemRectSize();
            // (while it's dragged, the shape it started with: a new font size lays out a hair wider or narrower, and that
            // fed back into the drag could flick between two sizes)
            if(!dragged) {
                natural = used / kept;
                chrome = new Vector2(start.X + padding.X, start.Y + padding.Y);
            }
            var want = new Vector2(MathF.Ceiling(start.X + used.X + padding.X), MathF.Ceiling(start.Y + used.Y + padding.Y));
            if(MathF.Abs(want.X - size.X) > 0.5f || MathF.Abs(want.Y - size.Y) > 0.5f) ImGui.SetWindowSize(want);
            lastSize = want;
        }
    }
}
