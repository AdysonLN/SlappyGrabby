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
public sealed partial class Plugin {
    private string holePresetName = string.Empty;
    private int holePresetPicked = -1;
    private int holePresetDelete = -1;
    private bool holePresetDeleteAsk;

    internal static DpsHole CopyHole(DpsHole h) => new() {
        Set = h.Set, At = h.At, Way = h.Way, InOut = h.InOut, Tilt = h.Tilt, Turn = h.Turn, StartBy = h.StartBy,
        MidAlong = h.MidAlong, Mid = h.Mid, Inside = h.Inside,
    };

    /// <summary>One of these settings' spots - as it comes until set up.</summary>
    internal static DpsHole HoleIn(Settings s, int which) {
        if(DpsHand(which)) return DpsHandSpot;
        if(which == DpsTits) return DpsTitsSpot;
        if(s.DpsHoles == null || s.DpsHoles.Length != 3) s.DpsHoles = new DpsHole[3];
        if(s.DpsHoles[which] is not { Set: true }) s.DpsHoles[which] = DpsDefault(which);
        return s.DpsHoles[which];
    }

    /// <summary>Whose spots Configure Holes shows: in GPose the actor picked (or you there) - else yours.</summary>
    internal nint HoleActor => actorSettings.EditedActor != 0 && SceneMode ? actorSettings.EditedActor : Client.IsGPosing ? SelfActor()?.Address ?? 0 : Objects.LocalPlayer?.Address ?? 0;

    /// <summary>(Configure Holes, the GPose window) pick a preset to load the spots, save them as one, delete one.</summary>
    internal bool HolePresetsBar(float scale, float width = 200f) {
        mainConfig.HolePresets ??= new List<HolePreset>();
        var presets = mainConfig.HolePresets;
        var target = EditingSettings;   // (GPose: the actor picked's own - else yours)
        if(holePresetPicked >= presets.Count) holePresetPicked = -1;
        var changed = false;
        ImGui.SetNextItemWidth(width * scale);
        if(ImGui.BeginCombo("##holepresets", holePresetPicked >= 0 ? presets[holePresetPicked].Name : "Hole preset")) {
            if(presets.Count == 0) ImGui.TextDisabled("None saved yet.");
            for(var i = 0; i < presets.Count; i++) {
                ImGui.PushID(i);
                var deleteWidth = ImGui.CalcTextSize("Delete").X + ImGui.GetStyle().FramePadding.X * 2;
                if(ImGui.Selectable(presets[i].Name, i == holePresetPicked, ImGuiSelectableFlags.None, new Vector2(ImGui.GetContentRegionAvail().X - deleteWidth - ImGui.GetStyle().ItemSpacing.X, 0))) {
                    holePresetPicked = i;
                    holePresetName = presets[i].Name;
                    target.DpsHoles = new DpsHole[3];
                    for(var h = 0; h < 3; h++) target.DpsHoles[h] = presets[i].Holes is { Length: 3 } saved && saved[h] is { Set: true } one ? CopyHole(one) : DpsDefault(h);
                    if(target != mainConfig && actorSettings.EditedActor != 0) RebuildStyle(actorSettings.EditedActor);
                    Save();
                    Say($"[Slappy & Grabby] hole preset \"{presets[i].Name}\" loaded{(target != mainConfig ? $" for {GposeActorName(actorSettings.EditedActor)}" : string.Empty)}.");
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
            ImGui.TextUnformatted("Save these spots as:");
            ImGui.SetNextItemWidth(220 * scale);
            if(ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            var enter = ImGui.InputText("##holepresetnameinput", ref holePresetName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            var name = holePresetName.Trim();
            var existing = presets.FindIndex(p => p.Name == name);
            if(existing >= 0) ImGui.TextDisabled("(that name's taken: it's saved over)");
            if(name.Length == 0) ImGui.BeginDisabled();
            if((ImGui.Button(existing >= 0 ? "Save over it" : "Save") || enter) && name.Length > 0) {
                var preset = new HolePreset { Name = name };
                for(var h = 0; h < 3; h++) preset.Holes[h] = CopyHole(HoleIn(target, h));
                if(existing >= 0) presets[existing] = preset; else presets.Add(preset);
                holePresetPicked = existing >= 0 ? existing : presets.Count - 1;
                Save();
                Say($"[Slappy & Grabby] hole preset \"{name}\" saved.");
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
                ImGui.TextUnformatted($"Delete the hole preset \"{presets[holePresetDelete].Name}\"? This can't be undone.");
                ImGui.Spacing();
                if(ImGui.Button("Delete##holepresetyes", new Vector2(90 * scale, 0))) {
                    var gone = presets[holePresetDelete].Name;
                    presets.RemoveAt(holePresetDelete);
                    if(holePresetPicked == holePresetDelete) holePresetPicked = -1;
                    else if(holePresetPicked > holePresetDelete) holePresetPicked--;
                    holePresetDelete = -1;
                    Save();
                    Say($"[Slappy & Grabby] hole preset \"{gone}\" deleted.");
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
