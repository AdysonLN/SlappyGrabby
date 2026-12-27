using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Interface;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace GrabbySlappy;

/// <summary>A status over your name, picked from a few (StatusLine.cs): the first line of your name plate, there for your pairs too - and theirs
/// for you, as your settings say. Only words: it allows nobody anything, every permission stays as it is. Till you take it off, change character
/// or the plugin's loaded again: never saved.</summary>
/// <param name="pairOf">The pair a character is, their copy too.</param>
/// <param name="hidden">A character whose copy is there instead: their plate stays empty.</param>
internal sealed class CharacterStatus(Settings settings, Dictionary<string, RemotePlayer> pairs, Func<nint, RemotePlayer?> pairOf, Func<nint, bool> hidden) {
    private static readonly NamePlateStringField[] Fields = { NamePlateStringField.Title, NamePlateStringField.StatusPrefix, NamePlateStringField.Name };

    private ulong pickedOn;    // (the character it was picked on)
    private int? drawn;        // (who has which, as the plates were last asked for. Null: not since loading - a line of the one before us may be on them)
    private bool written;      // (a line of ours has been put on a plate)
    private bool failSaid;

    /// <summary>Yours: its place in StatusLine.All, 0 for none.</summary>
    internal int Mine { get; private set; }

    internal StatusWindow Window = null!;

    private static nint Me => Objects.LocalPlayer?.Address ?? 0;

    internal static bool Fits(nint actor, int id) => !StatusLine.All[id].Adult || !LalaOnly(actor);

    internal void Pick(int id) => Mine = id;

    /// <summary>What's shown of a status: yours always, others' as you want to see them.</summary>
    private int Shown(nint actor, int id, bool mine) {
        if(!settings.Enabled || actor == 0 || id == 0) return 0;
        if(!mine && (!settings.ShowStatuses || StatusLine.All[id].Adult && !settings.ShowAdultStatuses)) return 0;
        return Fits(actor, id) ? id : 0;
    }

    private int Of(nint actor) => actor != 0 && actor == Me ? Shown(actor, Mine, true) : Shown(actor, pairOf(actor)?.Status ?? 0, false);

    /// <summary>(Every frame, the plugin on or off) someone's status is another, or they've come or gone: the plates drawn again.</summary>
    internal void Tick() {
        var character = LocalCharacterId();
        if(character != 0 && character != pickedOn) (pickedOn, Mine) = (character, 0);
        var now = 0;
        if(Mine != 0) Note(Me, Shown(Me, Mine, true));
        foreach(var pair in pairs.Values) if(pair.Status != 0 && pair.Owner != 0 && Presence.Has(pair.Owner)) Note(pair.Owner, Shown(pair.Owner, pair.Status, false));
        if(now == drawn) return;
        drawn = now;
        NamePlates.RequestRedraw();

        // (added up: the same whichever comes first)
        void Note(nint actor, int id) { if(id != 0) now = unchecked(now + HashCode.Combine(actor, id, hidden(actor))); }
    }

    /// <summary>Name plates: the status before whatever comes first on it - the title, if that's over the name; else the online status icon, or
    /// the name. And one that's no longer theirs taken off.</summary>
    internal void Write(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> plates) {
        foreach(var plate in plates) {
            // (a game update can break it, and it's often: said once)
            try {
                bool Has(NamePlateStringField field) => !StatusLine.Without(plate.GetFieldAsSpan(field)).IsEmpty;
                // (who it is, is looked for in the game's whole list: only if anybody has one)
                var actor = drawn is null or 0 ? 0 : plate.GameObject?.Address ?? 0;
                var id = actor == 0 || hidden(actor) || !Has(NamePlateStringField.Name) ? 0 : Of(actor);
                var first = plate.IsPrefixTitle && plate.DisplayTitle && Has(NamePlateStringField.Title) ? NamePlateStringField.Title
                    : Has(NamePlateStringField.StatusPrefix) ? NamePlateStringField.StatusPrefix : NamePlateStringField.Name;
                foreach(var field in Fields) {
                    var text = plate.GetFieldAsSpan(field);
                    var line = field == first ? id : 0;
                    if(line == 0 && StatusLine.Without(text).Length == text.Length) continue;
                    if(line != 0) written = true;
                    plate.SetField(field, (ReadOnlySpan<byte>)StatusLine.With(line, text));
                }
            } catch(Exception ex) {
                if(!failSaid) Log.Error(ex, "[status] a name plate's text couldn't be written. (Said once)");
                failSaid = true;
            }
        }
    }

    /// <summary>(Unloading) every line of ours off, then drawn once more. Here and not by <see cref="Write"/>: at the next update we're gone.</summary>
    internal unsafe void Stop() {
        NamePlates.OnNamePlateUpdate -= Write;
        if(!written) return;
        var stage = AtkStage.Instance();
        var texts = stage == null ? null : stage->GetStringArrayData(StringArrayType.NamePlate);
        if(texts == null) return;
        foreach(var field in Fields)
            for(var i = (int)field; i < (int)field + AddonNamePlate.NumNamePlateObjects && i < texts->Size; i++) {
                var text = texts->Span[i].AsSpan();
                if(StatusLine.Without(text).Length != text.Length) texts->SetValue(i, (ReadOnlySpan<byte>)StatusLine.With(0, text), suppressUpdates: true);
            }
        NamePlates.RequestRedraw();
    }

    /// <summary>What pairs are told: nothing without one.</summary>
    internal string State() => Of(Me) is var id and not 0 ? $",\"stl\":{id}" : string.Empty;

    /// <summary>/slappy status and a name: all of it, or how only one of them begins.</summary>
    internal void ByName(string name) {
        var key = CommandWords.NameKey(name);
        if(key is "none" or "off" or "clear" or "stop") { Mine = 0; Say("[Slappy & Grabby] status: none."); return; }
        var found = Array.FindIndex(StatusLine.All, s => key.Length > 0 && CommandWords.NameKey(s.Name) == key);
        if(found < 0 && key.Length >= 3) {
            bool Begins((string Name, bool Adult) status) => CommandWords.NameKey(status.Name).StartsWith(key, StringComparison.Ordinal);
            found = Array.FindIndex(StatusLine.All, Begins);
            if(found != Array.FindLastIndex(StatusLine.All, Begins)) { Say($"[Slappy & Grabby] more than one status begins with \"{name}\" - /slappy status lists them."); return; }
        }
        if(found <= 0) Say($"[Slappy & Grabby] no status called \"{name}\" - /slappy status lists them.");
        else if(Me is var me and not 0 && !Fits(me, found)) Say($"[Slappy & Grabby] {StatusLine.All[found].Name}: not for Lalafell.");
        else { Mine = found; Say($"[Slappy & Grabby] status: {StatusLine.All[found].Name}."); }
    }
}

/// <summary>Popup window for picking or clearing the character status label shown over your nameplate to nearby pairs.</summary>
internal sealed class StatusWindow(Settings settings, CharacterStatus status)
    : ZoomWindow("Status###GrabbySlappyStatus", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse) {
    protected override void DrawBody() {
        if(!settings.Enabled) { ImGui.TextDisabled("Enable Slappy to show a status."); return; }
        if(Objects.LocalPlayer is not { } me) return;
        var width = 17 * ImGui.GetFontSize();
        Choices(me.Address, width, false);
        ImGui.Spacing();
        ImGui.TextDisabled("18+");
        Choices(me.Address, width, true);
        ImGui.Spacing();
        ImGui.BeginDisabled(status.Mine == 0);
        if(Look.ToolButton("Clear status", FontAwesomeIcon.Times, width, Look.Coral)) status.Pick(0);
        Look.PanelOutline(false);
        ImGui.EndDisabled();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextUnformatted("A status is not consent: it changes no permission, yours or anyone else's.");
        ImGui.TextDisabled("Pairs near you see it over your name - an 18+ one only if they've turned those on. You see it too if the game shows your own nameplate.");
        ImGui.PopTextWrapPos();
    }

    private void Choices(nint me, float width, bool adult) {
        for(var id = 1; id < StatusLine.All.Length; id++) {
            if(StatusLine.All[id].Adult != adult) continue;
            var on = status.Mine == id;
            var fits = CharacterStatus.Fits(me, id);
            ImGui.BeginDisabled(!fits);
            if(Look.PanelChoice(StatusLine.All[id].Name, width, on && fits)) status.Pick(on ? 0 : id);
            Look.PanelOutline(on && fits);
            ImGui.EndDisabled();
            if(!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) continue;
            if(!fits) PluginTip.Text("Not for Lalafell.");
            else PluginTip.Action(on ? "Take it off" : "Show over your name");
        }
    }
}
