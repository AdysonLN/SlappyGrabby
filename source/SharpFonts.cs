using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Interface;
using Dalamud.Interface.FontIdentifier;
using Dalamud.Interface.ManagedFontAtlas;

namespace GrabbySlappy;

// Sharp text at any window size. Drawn bigger than Dalamud's font (a window dragged bigger, big titles and icons), the one
// small font was stretched and blurred. Fonts made at the sizes in use instead, 8 steps to a doubling, each made the first
// time it's wanted and ready a moment later (till then, the nearest size already made stands in).
internal static class SharpFonts {
    private const int Steps = 8;
    private static IUiBuilder? ui;
    private static ushort[] glyphs = [];
    private static readonly Dictionary<(int Step, bool Icon), (IFontHandle Handle, long Made, long Used)> made = new();
    // (a size not drawn for a minute: let go, so a session of resizing doesn't pile them up)
    private const long Unused = 60_000;
    // (fonts asked for and not in yet: no more asked for till they are. A new ask throws away a build still going, so a
    // drag asking every few frames would get none till it stopped. One stuck this long doesn't hold the rest up)
    private static bool waiting;
    private const long Patience = 3_000;
    // (Dalamud's font size they were made for: changed in its settings, they're made again)
    private static float madeFor;
    // (fonts used this frame: kept alive till the frame's drawn)
    private static readonly Dictionary<IFontHandle, ILockedImFont> inUse = new();
    private static int inUseFrame = -1;
    // (made, not drawn yet: logged the first time it's drawn, when its glyphs are all in)
    private static readonly Dictionary<IFontHandle, string> unlogged = new();
    // (the zooms being drawn, innermost on top: whether a font was pushed, the window's font scale, the font's step)
    private static readonly Stack<(bool Pushed, float WindowScale, int Step)> zooms = new();
    private static int zoomFrame = -1;

    public static void Start(IUiBuilder builder, ClientLanguage language) {
        ui = builder;
        // (Latin, Greek, Cyrillic, punctuation, symbols, kana - the thousands of Chinese characters (kanji) only on a Japanese
        // or Chinese client, Hangul only on a Korean one: at big sizes they're tens of MB. By name: the Chinese and Korean
        // clients' Dalamud have languages the global one doesn't)
        var lang = language.ToString();
        var han = language == ClientLanguage.Japanese || lang.StartsWith("Chinese", StringComparison.OrdinalIgnoreCase);
        var hangul = lang.Equals("Korean", StringComparison.OrdinalIgnoreCase);
        var ranges = new List<ushort> { 0x20, 0x24F, 0x370, 0x4FF, 0x2000, 0x27BF, 0x3000, 0x30FF };
        if(hangul) ranges.AddRange(new ushort[] { 0x1100, 0x11FF, 0x3130, 0x318F, 0xAC00, 0xD7A3 });
        if(han) ranges.AddRange(new ushort[] { 0x3400, 0x4DBF, 0x4E00, 0x9FFF });
        ranges.AddRange(new ushort[] { 0xFF00, 0xFFEF, 0 });
        glyphs = ranges.ToArray();
        // (every frame, windows open or not: last frame's fonts let go of, unused sizes freed)
        builder.Draw += Tick;
    }

    public static void Stop() {
        if(ui != null) ui.Draw -= Tick;
        foreach(var held in inUse.Values) held.Dispose();
        inUse.Clear();
        foreach(var entry in made.Values) entry.Handle.Dispose();
        made.Clear();
        unlogged.Clear();
        ui = null;
    }

    // (Dalamud's font as picked in its settings, at this size, only the glyphs above)
    private static ImFontPtr Build(IFontAtlasBuildToolkitPreBuild tk, float px, bool icon) {
        // (each icon in a cell of the same width, as Dalamud's own icon font has them: icons stay centred on their buttons)
        if(icon) {
            var cell = 16f * px / UiBuilder.DefaultFontSizePx;
            return tk.AddFontAwesomeIconFont(new() { SizePx = px, GlyphMinAdvanceX = cell, GlyphMaxAdvanceX = cell });
        }
        if(ui?.DefaultFontSpec is SingleFontSpec single && single.FontId is not DalamudDefaultFontAndFamilyId)
            return (single with { SizePx = px, GlyphRanges = glyphs }).AddToBuildToolkit(tk);
        return tk.AddDalamudDefaultFont(px, glyphs);
    }

    private static int StepOf(float scale) => (int)MathF.Round(Steps * MathF.Log2(Math.Clamp(scale, 0.5f, 8f)));
    // (how big a font comes out at a window scale of 1, before Dalamud's global scale)
    private static float SizeOf(ImFontPtr font) => font.FontSize * font.Scale;
    // (Dalamud's own font: a zoom of 1)
    private static float BaseSize => SizeOf(UiBuilder.DefaultFont);

    private static bool leftoverSaid;

    // once a frame, before the first font's handed out
    private static void Tick() {
        var frame = ImGui.GetFrameCount();
        if(frame == inUseFrame) return;
        inUseFrame = frame;
        // (before every window: it mustn't keep them from being drawn)
        try { UiTidy.Leftover(); } catch(Exception ex) { if(!leftoverSaid) { leftoverSaid = true; Plugin.Log.Warning(ex, "[fonts] couldn't look for an icon font left on"); } }
        foreach(var held in inUse.Values) held.Dispose();
        inUse.Clear();
        var now = Environment.TickCount64;
        var size = UiBuilder.DefaultFontSizePx;
        var resized = size != madeFor;
        madeFor = size;
        waiting = false;
        foreach(var (key, entry) in made) {
            if(resized || now - entry.Used > Unused) { entry.Handle.Dispose(); made.Remove(key); unlogged.Remove(entry.Handle); }
            else if(!entry.Handle.Available && entry.Handle.LoadException == null && now - entry.Made < Patience) waiting = true;
        }
    }

    // the font for a step, null till it's ready
    private static ImFontPtr? Font(int step, bool icon) {
        Tick();
        if(step == 0) return icon ? UiBuilder.IconFont : UiBuilder.DefaultFont;
        if(ui == null) return null;
        var now = Environment.TickCount64;
        IFontHandle handle;
        var since = now;
        if(made.TryGetValue((step, icon), out var known)) (handle, since) = (known.Handle, known.Made);
        else {
            // (all asked for in one frame go into one build)
            if(waiting) return null;
            var px = UiBuilder.DefaultFontSizePx * MathF.Pow(2f, step / (float)Steps);
            handle = ui.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => Build(tk, px, icon)));
            unlogged[handle] = $"{(icon ? "icons" : "text")} at {px:0.#} px";
        }
        made[(step, icon)] = (handle, since, now);
        if(!handle.Available) return null;
        // (there a moment ago, and Dalamud's making its fonts anew just now: not to be had this frame. Lock() throws then, in the middle of a window)
        if(!inUse.TryGetValue(handle, out var locked)) {
            if(handle.TryLock(out _) is not { } got) return null;
            inUse[handle] = locked = got;
        }
        if(unlogged.Remove(handle, out var what)) Plugin.Log.Debug($"[fonts] {new OurText(what)}: {locked.ImFont.Glyphs.Size} glyphs");
        return locked.ImFont;
    }

    // (one left over by a window that threw mid-draw: not carried into the next frame)
    private static Stack<(bool Pushed, float WindowScale, int Step)> Zooms {
        get {
            var frame = ImGui.GetFrameCount();
            if(frame != zoomFrame) { zooms.Clear(); zoomFrame = frame; }
            return zooms;
        }
    }

    private static int Current => Zooms.Count > 0 ? Zooms.Peek().Step : 0;

    // (the made step nearest this one with its text and icons both in - a bigger one first: shrunk, text stays sharp)
    private static int Nearest(int step) {
        var best = 0;
        foreach(var (key, entry) in made) {
            if(key.Icon || !entry.Handle.Available || !made.TryGetValue((key.Step, true), out var icons) || !icons.Handle.Available) continue;
            int off = Math.Abs(key.Step - step), bestOff = Math.Abs(best - step);
            if(off < bestOff || (off == bestOff && key.Step > best)) best = key.Step;
        }
        return best;
    }

    /// <summary>Ends the Begin it came from when disposed: `using` it, a throw mid-draw can't leave the font pushed.</summary>
    public readonly struct Zoomed : IDisposable {
        public void Dispose() => End();
    }

    /// <summary>From here to End, in this window: text drawn `scale` times Dalamud's size, from a font made at about that size.</summary>
    public static Zoomed Begin(float scale) {
        var step = StepOf(scale);
        // (text and icons both asked for, so they're made together; both in, or icons would come out at the old size)
        var text = Font(step, false);
        var icons = Font(step, true);
        if(text == null || icons == null) text = Font(step = Nearest(step), false);
        var pushed = text != null;
        var stack = Zooms;
        var under = stack.Count > 0 ? stack.Peek().Step : 0;
        if(pushed) ImGui.PushFont(text!.Value);
        try {
            var windowScale = scale * BaseSize / SizeOf(ImGui.GetFont());
            ImGui.SetWindowFontScale(windowScale);
            stack.Push((pushed, windowScale, pushed ? step : under));
            return default;
        } catch(Exception) {
            // (no Zoomed handed back yet to put it right)
            if(pushed) ImGui.PopFont();
            ImGui.SetWindowFontScale(stack.Count > 0 ? stack.Peek().WindowScale : 1f);
            throw;
        }
    }

    /// <summary>Back to how it was before the last Begin.</summary>
    private static void End() {
        if(Zooms.Count == 0) return;
        if(Zooms.Pop().Pushed) ImGui.PopFont();
        ImGui.SetWindowFontScale(Zooms.Count > 0 ? Zooms.Peek().WindowScale : 1f);
    }

    public readonly struct PushedFont : IDisposable {
        public PushedFont(ImFontPtr font) => ImGui.PushFont(font);
        public void Dispose() => ImGui.PopFont();
    }

    /// <summary>Icons as sharp as the text around them. Keep in a using so a throw can't leave every window in the icon font.</summary>
    public static PushedFont Icon() => new(Font(Current, true) ?? UiBuilder.IconFont);

    /// <summary>The font to draw text (or icons) this many pixels tall with: the current one, or - bigger than that was
    /// made - one made at about that size.</summary>
    public static ImFontPtr For(float px, bool icon = false) {
        // (px is on screen, Dalamud's global scale in it; font sizes are without it)
        var want = px / ImGui.GetIO().FontGlobalScale;
        // (icons: the icon font - the text's own has none of them, and drew nothing)
        var current = icon ? Font(Current, true) ?? UiBuilder.IconFont : ImGui.GetFont();
        if(want <= SizeOf(current) * 1.05f) return current;
        var step = StepOf(want / BaseSize);
        if(Font(step, icon) is { } sharp) return sharp;
        // (not in yet: the nearest made, if it's bigger than this one)
        return Font(Nearest(step), icon) is { } near && SizeOf(near) > SizeOf(current) ? near : current;
    }
}
