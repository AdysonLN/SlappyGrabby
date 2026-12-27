using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin;
using static GrabbySlappy.Look;
using static GrabbySlappy.PluginLinks;

namespace GrabbySlappy;

// The other plugins Slappy works with: whether each is here and running, opened from here - or found in the installer.
internal sealed class PluginLinks {
    private const string Plappy = "Plappy";
    private const int PluginAskedEvery = 1000;

    internal enum PluginState { Missing, Off, Outdated, Running }

    // (none of them is needed for the rest to work. The sync plugins are in the overview, by what they answer)
    private static readonly (string Id, string Name, string What)[] LinkedPlugins = {
        ("Penumbra", "Penumbra", "Custom leash styles, partial undressing, and mods on character copies."),
        ("Glamourer", "Glamourer", "Undressing and applying your outfit to character copies."),
        ("CustomizePlus", "Customize+", "Applies your body scaling to character copies."),
        ("SimpleHeels", "Simple Heels", "Aligns you with your partner before DPS."),
        (Plappy, "Plappy", "Library of partner animations for pairs (uses your Animation Sync permission)."),
        (Honorific, "Honorific", "Your stats as the title on your nameplate. Set it up in Basics, Honorific."),
    };

    private readonly Dictionary<string, (PluginState State, string Version, bool Opens)> pluginsHere = new();
    private long pluginsAskedAt = -PluginAskedEvery;

    internal static ReadOnlySpan<(string Id, string Name, string What)> Links => LinkedPlugins;
    internal bool PlappyOpens => PluginHere(Plappy).Opens;
    internal static void OpenPlappy() => OpenPlugin(Plappy);
    internal bool HonorificRuns() => PluginHere(Honorific).State == PluginState.Running;

    private static IExposedPlugin? InstalledPlugin(string id) =>
        Interface.InstalledPlugins.Where(p => p.InternalName == id).OrderByDescending(p => p.IsLoaded).FirstOrDefault();

    /// <summary>Whether it's here - asked about at most once a second.</summary>
    internal (PluginState State, string Version, bool Opens) PluginHere(string id) {
        var now = Environment.TickCount64;
        if(now - pluginsAskedAt >= PluginAskedEvery) {
            pluginsAskedAt = now;
            pluginsHere.Clear();
            foreach(var link in LinkedPlugins)
                if(InstalledPlugin(link.Id) is { } p)
                    pluginsHere[link.Id] = (p.IsLoaded ? PluginState.Running : p.IsOutdated ? PluginState.Outdated : PluginState.Off,
                        p.Version.ToString(), p.IsLoaded && (p.HasMainUi || p.HasConfigUi));
        }
        return pluginsHere.TryGetValue(id, out var here) ? here : (PluginState.Missing, string.Empty, false);
    }

    /// <summary>These, for a bug report. No others: what else somebody has is theirs.</summary>
    internal string PluginsSaid() => string.Join(", ", LinkedPlugins.Select(l =>
        PluginHere(l.Id) is var (state, version, _) && state != PluginState.Missing ? $"{l.Name} {version} ({state})" : $"{l.Name}: not installed"));

    /// <summary>Its window - its settings, if it has no other.</summary>
    internal static void OpenPlugin(string id) {
        try {
            if(InstalledPlugin(id) is not { IsLoaded: true } p) return;
            if(p.HasMainUi) p.OpenMainUi();
            else if(p.HasConfigUi) p.OpenConfigUi();
        } catch(Exception ex) { Log.Warning($"[plugins] {id} couldn't be opened: {ex}"); }
    }
}

internal sealed partial class OptionsWindow {
    private void Dependencies() {
        var width = ImGui.GetContentRegionAvail().X;
        var frame = ImGui.GetFrameHeight();
        var pad = 0.6f*Em;
        var button = width < 26*Em ? frame : 7*Em;
        var left = pad + 1.3f*Em;
        var textWidth = MathF.Max(4*Em,width - left - button - 2*pad);
        var draw = ImGui.GetWindowDrawList();
        foreach(var (id,name,what) in Links) {
            var (state,version,opens) = pluginLinks.PluginHere(id);
            var (label,ink) = state switch {
                PluginState.Running => ("Running",PageColour(Page.Consent)),
                PluginState.Outdated => ("Outdated",PageColour(Page.Notifications)),
                PluginState.Off => ("Not running",PageColour(Page.Notifications)),
                _ => ("Not installed",Secondary)
            };
            var top = ImGui.GetCursorScreenPos();
            var line = Em + 3*Scale;
            var size = new Vector2(width,2*pad + MathF.Max(frame,line + ImGui.CalcTextSize(what,false,textWidth).Y));
            draw.AddRectFilled(top,top+size,ImGui.GetColorU32(Theme(ImGuiCol.FrameBg) with { W = 0.32f }),0.35f*Em);
            draw.AddCircleFilled(top + new Vector2(pad+0.3f*Em,pad+Em/2),0.23f*Em,ImGui.GetColorU32(ink),16);
            var text = top + new Vector2(left,pad);
            draw.AddText(text,ImGui.GetColorU32(TextColour),name);
            draw.AddText(text + new Vector2(ImGui.CalcTextSize(name).X+0.8f*Em,0),ImGui.GetColorU32(ink),label);
            draw.AddText(ImGui.GetFont(),Em,text + new Vector2(0,line),ImGui.GetColorU32(Secondary),what,textWidth);
            if(version.Length > 0 && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(text,text + new Vector2(textWidth,Em)))
                PluginTip.Text("Version " + version);
            ImGui.SetCursorScreenPos(top + new Vector2(width-pad-button,(size.Y-frame)/2));
            ImGui.PushID(id);
            if(state == PluginState.Running) {
                if(opens && ToolButton("Open",FontAwesomeIcon.ExternalLinkAlt,button,ink,hint:"Open " + name)) OpenPlugin(id);
            } else if(state == PluginState.Missing) {
                if(ToolButton("Find",FontAwesomeIcon.Search,button,Look.Soft,hint:"Search the plugin installer. It only lists what's in your repositories."))
                    Interface.OpenPluginInstallerTo(PluginInstallerOpenKind.AllPlugins,name);
            } else if(ToolButton("Manage",FontAwesomeIcon.Cog,button,ink,hint:"Find it in the plugin installer"))
                Interface.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins,name);
            ImGui.PopID();
            ImGui.SetCursorScreenPos(top);
            ImGui.Dummy(size);
        }
    }
}
