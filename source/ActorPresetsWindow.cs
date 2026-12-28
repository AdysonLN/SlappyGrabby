using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>The actor presets as the player sees them: in the spawn menu, and in a window where they're edited.</summary>
internal sealed class ActorPresetsWindow(ActorPresets presets, Actors ownActors) {
    private bool open;
    private ActorPreset? edited;
    private string search = string.Empty;
    private List<(Guid Id, string Name)> collections = new(), designs = new(), profiles = new();
    private List<(string From, ActorPreset Preset)> ofOthers = new();

    /// <summary>(The spawn menu opening) Plappy's and Instant Edit's read again.</summary>
    internal void ReadOfOthers() => ofOthers = presets.OfOthers();

    private void ReadChoices() => (collections, designs, profiles) = presets.Choices();

    /// <summary>(The spawn menu) the presets: yours, then Plappy's and Instant Edit's - and the editor.</summary>
    internal void DrawMenu() {
        ImGui.Separator();
        ActorPreset? spawn = null;
        foreach(var preset in presets.Mine)
            if(ImGui.Selectable($"{preset.Name}##preset{preset.Id}")) spawn = preset;
        foreach(var (from, preset) in ofOthers)
            if(ImGui.Selectable($"{preset.Name} ({from})##theirs{preset.Id}")) spawn = preset;
        if(ImGui.Selectable("Edit presets...")) { open = true; edited = null; ReadChoices(); }
        if(spawn != null) ownActors.SpawnActorPreset(spawn);
    }

    internal void Draw() {
        if(!open) return;
        var scale = Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowSize(new Vector2(380, 340) * scale, ImGuiCond.FirstUseEver);
        if(ImGui.Begin("Actor presets##slappyactorpresets", ref open)) {
            ActorPreset? gone = null, copy = null;
            foreach(var preset in presets.Mine) {
                ImGui.PushID(preset.Id.ToString());
                if(ImGui.SmallButton("Edit")) { edited = preset.Copy(); ReadChoices(); }
                ImGui.SameLine();
                if(ImGui.SmallButton("Delete") && ImGui.GetIO().KeyCtrl) gone = preset;
                if(ImGui.IsItemHovered()) PluginTip.Text("Hold Ctrl and click to delete.");
                ImGui.SameLine();
                ImGui.TextUnformatted(preset.Name);
                ImGui.PopID();
            }
            foreach(var (from, preset) in ofOthers) {
                ImGui.PushID($"theirs{preset.Id}");
                if(ImGui.SmallButton("Copy")) copy = preset;
                if(ImGui.IsItemHovered()) PluginTip.Text($"Yours to change here, without changing it in {from}.");
                ImGui.SameLine();
                ImGui.TextUnformatted($"{preset.Name} ({from})");
                ImGui.PopID();
            }
            if(gone != null) {
                ownActors.RemoveOfPreset(gone.Id);
                if(edited?.Id == gone.Id) edited = null;
                presets.Delete(gone);
                ReadOfOthers();
            }
            if(copy != null) {
                presets.CopyIn(copy);
                ReadOfOthers();
            }
            ImGui.Separator();
            if(edited == null) {
                if(ImGui.Button("Add a preset")) { edited = new ActorPreset { Id = Guid.NewGuid() }; ReadChoices(); }
            } else DrawEditor(edited);
        }
        ImGui.End();
    }

    private void DrawEditor(ActorPreset preset) {
        var name = preset.Name;
        if(ImGui.InputTextWithHint("Name", "First Last", ref name, 40)) preset.Name = name;
        var problem = presets.Problem(preset.Name, preset.Id);
        if(problem != null) ImGui.TextColored(new Vector4(1f, 0.65f, 0.3f, 1f), problem);
        preset.Collection = Pick("Collection", "As Penumbra assigns", preset.Collection, collections);
        preset.Design = Pick("Design", "None", preset.Design, designs);
        preset.Profile = Pick("Profile", "None", preset.Profile, profiles);
        ImGui.BeginDisabled(problem != null);
        if(ImGui.Button("Save##preset")) {
            preset.Name = preset.Name.Trim();
            ownActors.RemoveOfPreset(preset.Id);
            edited = null;
            presets.Keep(preset);
            ReadOfOthers();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if(ImGui.Button("Cancel##preset")) edited = null;
        ImGui.TextDisabled("A preset's collection is assigned to its name in Penumbra\nwhile its actor is here, and taken back when it goes.");
    }

    private ActorLink? Pick(string label, string none, ActorLink? now, List<(Guid Id, string Name)> all) {
        // (nothing to pick from: the other plugin may just not be running)
        var shown = now == null ? none : all.Any(a => a.Id == now.Id) ? all.First(a => a.Id == now.Id).Name : all.Count == 0 ? now.Name : $"{now.Name} (gone)";
        if(!ImGui.BeginCombo(label, shown, ImGuiComboFlags.HeightLarge)) return now;
        if(ImGui.IsWindowAppearing()) search = string.Empty;
        ImGui.InputTextWithHint("##search", "Search", ref search, 60);
        if(ImGui.Selectable(none, now == null)) now = null;
        foreach(var (id, name) in all)
            if(name.Contains(search, StringComparison.CurrentCultureIgnoreCase) && ImGui.Selectable($"{name}##{id}", id == now?.Id))
                now = new ActorLink { Id = id, Name = name };
        ImGui.EndCombo();
        return now;
    }
}
