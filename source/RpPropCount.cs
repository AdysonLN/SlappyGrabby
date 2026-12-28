using System;
using System.Collections.Concurrent;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace GrabbySlappy;

// (Dev) how many props there are, how many have their model, are in view - and how many of those the game really draws: it calls each model it
// draws for its material, so those are counted there. In view and not drawn: the game's own limit, not ours. Only looked at while it's shown.
/// <summary>Dev benchmark and draw-hook counter that tracks spawned, loaded, visible, and game-rendered RP props.</summary>
internal sealed partial class PropBench {
    private bool rpCountOn;
    private readonly GameHook<RpDrawsOne> rpDrawHook = new("what the game draws");
    private long rpCountSaid;
    private delegate nint RpDrawsOne(nint model, nint what);
    private static readonly ConcurrentDictionary<nint, int> rpDrawn = new();   // (which model, in which frame last)
    private static volatile int rpDrawFrame;

    internal void RpCountCommand() { rpCountOn = !rpCountOn; Say($"[Slappy & Grabby] prop counter {(rpCountOn ? "on" : "off")}."); }

    private static bool RpWasDrawn(nint model, int frame) => rpDrawn.TryGetValue(model, out var at) && frame - at is >= 0 and <= 3;

    /// <summary>The game's own call for each model it draws, counted. (On its drawing threads: nothing but a note of it.)</summary>
    private unsafe void RpCountDraws(nint any) {
        var now = clock.Elapsed.TotalSeconds;
        if(any == 0 || rpDrawHook.Settled(now)) return;
        rpDrawHook.Ready(now, () => (nint)((CharacterBase*)any)->VirtualTable->OnRenderMaterial, RpDrawNoted);
    }
    private nint RpDrawNoted(nint model, nint what) { rpDrawn[model] = rpDrawFrame; return rpDrawHook.Original is { } draws ? draws(model, what) : 0; }
    /// <summary>Not counted any more. (Only off: a drawing thread may be in it just now. Let go of as the plugin goes.)</summary>
    internal void RpCountStop() { if(!rpDrawHook.IsOn) return; rpDrawHook.Rest(); rpDrawn.Clear(); }
    internal void RpCountGone() => rpDrawHook.Off();

    /// <summary>(Drawing) the counter: while there are test props, or asked for.</summary>
    internal unsafe void RpCountDrawn() {
        if(!rpCountOn && props.Tests() == 0) { RpCountStop(); return; }
        rpDrawFrame = renderFrame;
        if(rpDrawn.Count > 60000) rpDrawn.Clear();
        int all = 0, tests = 0, far = 0, loaded = 0, seen = 0, drawn = 0; nint any = 0;
        var screen = ImGui.GetMainViewport();
        foreach(var item in props.All) {
            if(item.Going) continue;
            all++; if(item.Test) tests++;
            if(!item.Near) { far++; continue; }
            var model = propModels.ModelOf((nint)item.P.Owner, item.Slot);
            if(model == 0) continue;
            loaded++; any = model;
            if(!item.Shown || !GameGui.WorldToScreen(item.DrawnAt == default ? item.P.Grip.At : item.DrawnAt, out var on) || on.X < screen.Pos.X || on.Y < screen.Pos.Y || on.X > screen.Pos.X + screen.Size.X || on.Y > screen.Pos.Y + screen.Size.Y) continue;
            seen++; if(RpWasDrawn(model, renderFrame)) drawn++;
        }
        RpCountDraws(any);
        if(LoggingOn && Environment.TickCount64 - rpCountSaid > 4000) { rpCountSaid = Environment.TickCount64; Log.Trace("props", $"count: {all} out, {far} too far, {loaded} loaded, {seen} in view, {(rpDrawHook.IsOn ? drawn : -1)} drawn, {propsFrame.LeftAlone} put back as they were, {ownObjects.SkeletonsNow} of {OwnObjects.SkeletonPlaces} skeletons (listed {OwnObjects.SkeletonsListed() ?? -1}, sorted {OwnObjects.SkeletonsSorted()}), {ImGui.GetIO().Framerate:0} fps"); }
        ImGui.SetNextWindowBgAlpha(.72f);
        ImGui.SetNextWindowPos(screen.Pos + new Vector2(24, 120) * UiScale, ImGuiCond.FirstUseEver);
        if(ImGui.Begin("Props##GrabbySlappyRpCount", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav)) {
            void Line(string what, string many, bool odd = false) { ImGui.TextUnformatted(what); ImGui.SameLine(130 * UiScale); if(odd) ImGui.TextColored(new Vector4(1, .75f, .3f, 1), many); else ImGui.TextUnformatted(many); }
            Line("Props out", tests > 0 && tests < all ? $"{all} ({tests} test)" : $"{all}");
            Line("Loaded", far > 0 ? $"{loaded} ({far} too far)" : $"{loaded}", loaded + far < all);
            Line("In view", $"{seen}");
            Line("Drawn", !rpDrawHook.IsOn ? "not known" : $"{drawn}", rpDrawHook.IsOn && drawn < seen);
            Line("Stand-ins", plainModels.Enabled ? $"{plainModels.LastCount}" : "off");
            Line("Game models", $"{ownObjects.SkeletonsNow} of {OwnObjects.SkeletonPlaces}", ownObjects.SkeletonsNow >= OwnObjects.SkeletonsFull);
            Line("FPS", $"{ImGui.GetIO().Framerate:0}");
        }
        ImGui.End();
    }
}
