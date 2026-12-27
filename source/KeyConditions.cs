using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrabbySlappy;

// When the keys work at all: only on the jobs picked (none picked: all of them), only in the HUD layouts ticked (none
// ticked: any), and - if asked - never with your weapon drawn. Not met: no key of ours does anything (KeyCombos.cs).
internal sealed partial class Keys {
    /// <summary>Every frame: whether the keys work now.</summary>
    private unsafe bool KeysAllowedNow() {
        if(Objects.LocalPlayer is not { } self) return true;
        if(config.KeybindJobs.Count > 0 && !config.KeybindJobs.Contains(self.ClassJob.RowId)) return false;
        if(config.KeybindNoWeapon && self.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.WeaponOut)) return false;
        if((config.KeybindHuds & 15) != 0) {
            try {
                var addons = FFXIVClientStructs.FFXIV.Client.UI.Misc.AddonConfig.Instance();
                if(addons != null && addons->ActiveDataSet != null) {
                    var layout = (int)addons->ActiveDataSet->CurrentHudLayout;
                    if(layout >= 0 && layout < 4 && (config.KeybindHuds & (1 << layout)) == 0) return false;
                }
            } catch(Exception) { }
        }
        return true;
    }
}

/// <summary>Draws job, HUD layout, sheathed-weapon, and game-override filters controlling when plugin keybinds fire.</summary>
internal sealed class KeyConditions(Settings config) {
    private List<(uint Id, string Short, string Name)>? keyJobs;

    internal void Warm() => KeyJobs();

    private List<(uint Id, string Short, string Name)> KeyJobs() {
        if(keyJobs != null) return keyJobs;
        var list = new List<(uint, string, string)>();
        try {
            foreach(var job in Data.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>()) {
                var abbreviation = job.Abbreviation.ExtractText();
                if(job.RowId == 0 || abbreviation.Length == 0) continue;
                var name = job.NameEnglish.ExtractText();
                list.Add((job.RowId, abbreviation, name.Length > 0 ? name : abbreviation));
            }
        } catch(Exception e) { Log.Warning($"[keys] couldn't read the jobs: {e}"); }
        return keyJobs = list;
    }

    private string KeyJobsLabel() {
        var picked = config.KeybindJobs;
        if(picked.Count == 0) return "All";
        var names = new List<string>();
        foreach(var job in KeyJobs()) if(picked.Contains(job.Id)) names.Add(job.Short);
        if(names.Count == 0) return "All";
        return names.Count <= 5 ? string.Join(", ", names) : string.Join(", ", names.GetRange(0, 5)) + $" +{names.Count - 5}";
    }

    private string keyJobFind = string.Empty;

    internal const string OverrideGameKeybindsTip =
        "Blocks the game's own actions for keys bound in Slappy.\n" +
        "Example: binding Hand lock to L locks your hands without opening Linkshells.\n" +
        "Applies only where Slappy's keys are active, never while typing. Mouse buttons, Ctrl, Alt, and Shift are unaffected.";

    /// <summary>Above the keys: the jobs they work on, and the other conditions.</summary>
    internal bool DrawKeyConditions(float scale) {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Jobs");
        ImGui.SameLine();
        var changed = JobPicker(MathF.Min(ImGui.GetContentRegionAvail().X,230 * scale));
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("HUD layouts");
        ImGui.SameLine();
        changed |= HudPicker(MathF.Min(ImGui.GetContentRegionAvail().X,230 * scale));
        changed |= UiToggle("Require a sheathed weapon", ref config.KeybindNoWeapon);
        changed |= Look.PermissionCheck("Override game keybinds", FontAwesomeIcon.Keyboard, ref config.OverrideGameKeybinds);
        if(ImGui.IsItemHovered()) PluginTip.Show("Override game keybinds", OverrideGameKeybindsTip, (config.OverrideGameKeybinds ? "Disable" : "Enable", "LMB"));
        return changed;
    }

    internal bool JobPicker(float width) {
        var changed = false;
        ImGui.SetNextItemWidth(width);
        if(ImGui.BeginCombo("##keyjobs", KeyJobsLabel(), ImGuiComboFlags.HeightLarge)) {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##keyjobfind", "Search...", ref keyJobFind, 32);
            if(ImGui.Selectable("All", config.KeybindJobs.Count == 0, ImGuiSelectableFlags.DontClosePopups) && config.KeybindJobs.Count > 0) { config.KeybindJobs.Clear(); changed = true; }
            foreach(var job in KeyJobs()) {
                if(keyJobFind.Length > 0 && !job.Name.Contains(keyJobFind, StringComparison.OrdinalIgnoreCase) && !job.Short.Contains(keyJobFind, StringComparison.OrdinalIgnoreCase)) continue;
                var on = config.KeybindJobs.Contains(job.Id);
                if(!ImGui.Selectable($"{job.Name} ({job.Short})##keyjob{job.Id}", on, ImGuiSelectableFlags.DontClosePopups)) continue;
                if(on) config.KeybindJobs.Remove(job.Id); else config.KeybindJobs.Add(job.Id);
                changed = true;
            }
            ImGui.EndCombo();
        }
        return changed;
    }

    private static readonly string[] HudNames = { "1", "2", "3", "4" };
    internal bool HudPicker(float width) {
        var changed = false;
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        var size = new System.Numerics.Vector2((width - gap*3)/4, ImGui.GetFrameHeight());
        for(var i=0; i<4; i++) {
            if(i > 0) ImGui.SameLine(0,gap);
            var on = (config.KeybindHuds & (1 << i)) != 0;
            if(on) ImGui.PushStyleColor(ImGuiCol.Button,ImGui.GetColorU32(ImGuiCol.HeaderActive));
            if(ImGui.Button(HudNames[i],size)) {
                config.KeybindHuds ^= 1 << i;
                changed = true;
            }
            if(on) ImGui.PopStyleColor();
        }
        return changed;
    }
}
