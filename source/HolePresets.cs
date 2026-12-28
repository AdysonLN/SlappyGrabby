using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>A saved set of spots (Configure Holes): pussy, butthole, mouth - as set up.</summary>
public sealed class HolePreset {
    public string Name = string.Empty;
    public DpsHole?[] Holes = new DpsHole?[3];
}

// Hole presets (Configure Holes, at its top): the three spots saved under a name, loaded again or deleted (asked first).
// In GPose they load into the actor picked - its spots for GPose only - and can be saved from there too.
internal sealed class HolePresets(ActorSettings actorSettings, DpsProfiles profiles, Func<nint, string> gposeActorName, Action save) {
    private Settings config => actorSettings.Yours();
    private string holePresetName = string.Empty;
    private int holePresetPicked = -1;
    private int holePresetDelete = -1;
    private bool holePresetDeleteAsk;

    private void Apply(List<HolePreset> presets, int i, Settings target) {
        holePresetPicked = i;
        holePresetName = presets[i].Name;
        target.DpsHoles = new DpsHole[3];
        for(var h = 0; h < 3; h++) target.DpsHoles[h] = presets[i].Holes is { Length: 3 } saved && saved[h] is { Set: true } one ? CopyHole(one) : DpsDefault(h);
        profiles.Refresh(target);
        save();
        Say($"[Slappy & Grabby] Hole preset \"{presets[i].Name}\" loaded{(target != config ? $" for {gposeActorName(actorSettings.EditedActor)}" : string.Empty)}.");
    }

    private void Save(List<HolePreset> presets, string name, int existing, Settings target) {
        var preset = new HolePreset { Name = name };
        for(var h = 0; h < 3; h++) preset.Holes[h] = CopyHole(HoleIn(target, h));
        if(existing >= 0) presets[existing] = preset; else presets.Add(preset);
        holePresetPicked = existing >= 0 ? existing : presets.Count - 1;
        save();
        Say($"[Slappy & Grabby] Hole preset \"{name}\" saved.");
    }

    private void Remove(List<HolePreset> presets) {
        var gone = presets[holePresetDelete].Name;
        presets.RemoveAt(holePresetDelete);
        if(holePresetPicked == holePresetDelete) holePresetPicked = -1;
        else if(holePresetPicked > holePresetDelete) holePresetPicked--;
        holePresetDelete = -1;
        save();
        Say($"[Slappy & Grabby] Hole preset \"{gone}\" deleted.");
    }

    /// <summary>(Configure Holes, the GPose window) pick a preset to load the spots, save them as one, delete one.</summary>
    internal bool Draw(float scale, float width = 200f) {
        config.HolePresets ??= new List<HolePreset>();
        var presets = config.HolePresets;
        var target = actorSettings.Editing;   // (GPose: the actor picked's own - else yours)
        if(holePresetPicked >= presets.Count) holePresetPicked = -1;
        var changed = false;
        ImGui.SetNextItemWidth(width * scale);
        if(ImGui.BeginCombo("##holepresets", holePresetPicked >= 0 ? presets[holePresetPicked].Name : "Hole preset")) {
            if(presets.Count == 0) ImGui.TextDisabled("None saved yet.");
            for(var i = 0; i < presets.Count; i++) {
                ImGui.PushID(i);
                var deleteWidth = ImGui.CalcTextSize("Delete").X + ImGui.GetStyle().FramePadding.X * 2;
                if(ImGui.Selectable(presets[i].Name, i == holePresetPicked, ImGuiSelectableFlags.None, new Vector2(ImGui.GetContentRegionAvail().X - deleteWidth - ImGui.GetStyle().ItemSpacing.X, 0))) {
                    Apply(presets, i, target);
                    changed = true;
                }
                ImGui.SameLine();
                if(ImGui.SmallButton("Delete")) { holePresetDelete = i; holePresetDeleteAsk = true; ImGui.CloseCurrentPopup(); }
                ImGui.PopID();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if(ImGui.Button("Save##holepresetsave")) { if(holePresetName.Length == 0) holePresetName = $"Holes {presets.Count + 1}"; ImGui.OpenPopup("##holepresetname"); }
        if(PluginTip.BeginPopup("##holepresetname")) {
            ImGui.TextUnformatted("Save hole positions as:");
            ImGui.SetNextItemWidth(220 * scale);
            if(ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            var enter = ImGui.InputText("##holepresetnameinput", ref holePresetName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            var name = holePresetName.Trim();
            var existing = presets.FindIndex(p => p.Name == name);
            if(existing >= 0) ImGui.TextDisabled("Name already exists; saving will overwrite it.");
            if(name.Length == 0) ImGui.BeginDisabled();
            if((ImGui.Button(existing >= 0 ? "Overwrite" : "Save") || enter) && name.Length > 0) {
                Save(presets, name, existing, target);
                ImGui.CloseCurrentPopup();
            }
            if(name.Length == 0) ImGui.EndDisabled();
            ImGui.SameLine();
            if(ImGui.Button("Cancel##holepresetcancel")) ImGui.CloseCurrentPopup();
            PluginTip.EndPopup();
        }
        if(holePresetDeleteAsk) { holePresetDeleteAsk = false; ImGui.OpenPopup("##holepresetdelete"); }
        if(PluginTip.BeginPopup("##holepresetdelete")) {
            if(holePresetDelete < 0 || holePresetDelete >= presets.Count) ImGui.CloseCurrentPopup();
            else {
                ImGui.TextUnformatted($"Delete hole preset \"{presets[holePresetDelete].Name}\"? This can't be undone.");
                ImGui.Spacing();
                if(ImGui.Button("Delete##holepresetyes", new Vector2(90 * scale, 0))) {
                    Remove(presets);
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if(ImGui.Button("Cancel##holepresetno", new Vector2(90 * scale, 0))) { holePresetDelete = -1; ImGui.CloseCurrentPopup(); }
            }
            PluginTip.EndPopup();
        } else if(!holePresetDeleteAsk) holePresetDelete = -1;
        return changed;
    }
}
