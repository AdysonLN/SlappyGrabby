using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Interface;

namespace GrabbySlappy;

// A status over your name, picked from a few: the first line of your name plate, there for your pairs too. Only words - it allows
// nobody anything: every permission stays as it is. Till you take it off, change character or the plugin's loaded again.
public sealed partial class Plugin {
    private StatusWindow statusWindow = null!;
    private int myStatus;            // (its place in StatusLine.All; 0: none)
    private ulong statusFor;         // (the character it was picked on)
    private int statusDrawn;         // (who has which, as the plates were last drawn)
    private bool statusSeen;         // (none yet since loading: the plates are left alone)

    private static bool StatusFits(nint actor, int id) => !StatusLine.All[id].Adult || !LalaGuard(actor);

    private int StatusOf(nint actor) {
        if(!mainConfig.Enabled || actor == 0) return 0;
        var id = actor == (Objects.LocalPlayer?.Address ?? 0) ? myStatus : RemoteFor(actor)?.Status ?? 0;
        return id != 0 && StatusFits(actor, id) ? id : 0;
    }

    /// <summary>(Every frame, the plugin on or off) someone's status is another, or they've come or gone: the plates drawn again.</summary>
    private void UpdateStatusLines() {
        var character = LocalCharacterId();
        if(character != 0 && character != statusFor) (statusFor, myStatus) = (character, 0);
        var now = 0;
        if(myStatus != 0) Note(Objects.LocalPlayer?.Address ?? 0);
        foreach(var remote in remotes.Values) if(remote.Status != 0 && remote.Owner != 0 && ObjectAlive(remote.Owner)) Note(remote.Owner);
        if(now == statusDrawn) return;
        statusDrawn = now;
        statusSeen = true;
        NamePlates.RequestRedraw();

        // (added up: the same whichever comes first)
        void Note(nint actor) { if(StatusOf(actor) is var id and not 0) now = unchecked(now + HashCode.Combine(actor, id)); }
    }

    private static readonly NamePlateStringField[] StatusFields = { NamePlateStringField.Title, NamePlateStringField.StatusPrefix, NamePlateStringField.Name };

    /// <summary>Name plates: the status before whatever comes first on it - the title, if that's over the name; else the online status
    /// icon, or the name.</summary>
    private void WriteStatusLines(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> handlers) {
        if(!statusSeen) return;
        foreach(var h in handlers) {
            // (as HideHiddenNamePlates: a game update can break it, and it's often - tried, quietly)
            try {
                bool Has(NamePlateStringField field) => !StatusLine.Without(h.GetFieldAsSpan(field)).IsEmpty;
                var actor = h.GameObject?.Address ?? 0;
                var id = actor == 0 || HiddenForClone(actor) || !Has(NamePlateStringField.Name) ? 0 : StatusOf(actor);
                var first = h.IsPrefixTitle && h.DisplayTitle && Has(NamePlateStringField.Title) ? NamePlateStringField.Title
                    : Has(NamePlateStringField.StatusPrefix) ? NamePlateStringField.StatusPrefix : NamePlateStringField.Name;
                foreach(var field in StatusFields) {
                    var text = h.GetFieldAsSpan(field);
                    var line = field == first ? id : 0;
                    if(line == 0 && StatusLine.Without(text).Length == text.Length) continue;
                    h.SetField(field, (ReadOnlySpan<byte>)StatusLine.With(line, text));
                }
            } catch(Exception) { }
        }
    }

    // ---- pairs

    private string StatusState() => StatusOf(Objects.LocalPlayer?.Address ?? 0) is var id and not 0 ? $",\"stl\":{id}" : string.Empty;

    // (one a newer version has: none)
    private static void ReceiveStatus(RemotePlayer remote, JsonElement d) =>
        remote.Status = Int(d, "stl", 0) is var id && id > 0 && id < StatusLine.All.Length ? id : 0;

    // ---- picking one

    private void StatusByName(string name) {
        var key = NameKey(name);
        if(key is "none" or "off" or "clear" or "stop") { myStatus = 0; return; }
        var self = Objects.LocalPlayer?.Address ?? 0;
        var found = key.Length == 0 ? -1 : Array.FindIndex(StatusLine.All, s => s.Name.Length > 0 && NameKey(s.Name).StartsWith(key, StringComparison.Ordinal));
        if(found < 0) Say($"[Slappy & Grabby] no status called \"{name}\" - /slappy status lists them.");
        else if(self != 0 && !StatusFits(self, found)) Say($"[Slappy & Grabby] {StatusLine.All[found].Name}: not for Lalafell.");
        else myStatus = found;
    }

    private sealed class StatusWindow : ZoomWindow {
        public StatusWindow(Plugin plugin) : base(plugin, "Status###GrabbySlappyStatus", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) { }

        protected override void DrawBody() {
            if(!plugin.mainConfig.Enabled) { ImGui.TextDisabled("Enable Slappy to show a status."); return; }
            if(Objects.LocalPlayer is not { } me) return;
            var width = 17 * ImGui.GetFontSize();
            for(var id = 1; id < StatusLine.All.Length; id++) {
                var on = plugin.myStatus == id;
                var fits = StatusFits(me.Address, id);
                ImGui.BeginDisabled(!fits);
                if(PanelChoice(StatusLine.All[id].Name, width, on && fits)) plugin.myStatus = on ? 0 : id;
                PanelOutline(on && fits);
                ImGui.EndDisabled();
                if(!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) continue;
                if(!fits) PluginTip.Text("Not for Lalafell.");
                else PluginTip.Action(on ? "Take it off" : "Show over your name");
            }
            ImGui.Spacing();
            ImGui.BeginDisabled(plugin.myStatus == 0);
            if(OptionsWindow.ToolButton("Clear status", FontAwesomeIcon.Times, width, SettingsWindow.Coral)) plugin.myStatus = 0;
            PanelOutline(false);
            ImGui.EndDisabled();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
            ImGui.TextDisabled("Pairs near you see it over your name. You see it too if the game shows your own nameplate.");
            ImGui.PopTextWrapPos();
        }
    }
}
