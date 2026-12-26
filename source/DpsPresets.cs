using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

/// <summary>A saved DPS setup: its settings (as text) and, made in GPose, who gives into whose spot there (by name).</summary>
public sealed class DpsPreset {
    public string Name = string.Empty;
    public string Settings = "{}";
    public List<DpsPresetPair> Pairs = new();

    // (what a preset holds: every DPS setting - the DPS window's, its dropdowns', your spots, your hands' strokes, dangling;
    // not where things were picked on a body (the penis's tip, the liquids' spots), nor how far sounds are heard)
    internal static IReadOnlyList<string> DpsPresetFields { get; } = new string[] {
        "AutoAlign", "PlapOn", "PlapBoost", "PlapSound", "RoomEcho", "JiggleOn", "JiggleStrength", "JigglePartStyle", "ReactOn", "ReactStrength",
        "BellyDepthFrom", "BellyDepthTo", "MouthOpens", "MouthJaw", "ThroatOn", "ThroatStrength", "ThroatDepthFrom", "ThroatDepthTo",
        "BjSucks", "BjGags", "BjVolume", "BjGagVolume", "BjSuckSound", "BjGagSound", "ButtholeOpens", "ButtholeStrength", "PussyOpens", "PussyStrength", "PussyGapes", "ButtholeGapes", "BellyFills", "PenisSoftens", "PenisRests", "PenisPhysicsOn", "BallPhysics", "BallDroop", "BallDroopMost", "BallLower", "PenisStaysHard", "PenisSoftAfterCums", "BallsShrink", "PenisSwingUp", "PenisSwingDown", "PenisSwingSides", "PenisSoftOut", "PenisSoftUp",
        "TitsMove", "TitsBob", "TitsDepth", "TitsMirror", "TitsCrouch", "OralBob", "OralBobSpeed", "OralBobFrom", "OralBobTo", "OralLick", "OralLickSpeed", "OralLickLength", "OralLickGap", "OralRimGap", "OralTongue", "OralLickVolume",
        "FacesOn", "FaceStrength", "FaceStyle", "FaceTongue", "FaceTongueLift", "FaceTongueSide", "FaceGiverStyle", "FaceGiverTongue", "FaceDrool", "FaceLipRest", "FaceTongueRest",
        "MoanOn", "MoanVoice", "MoanVoiceMale", "MoanGender", "MoanVolume", "MoanRate",
        "KnotOn", "KnotAtCm", "KnotGiveCm", "DangleParts", "DangleNoLeft", "DangleNoRight", "DangleStrength", "DangleStyle", "HandStrokes", "DpsHoles",
        "CumColor", "CumGlow", "CumThickness", "CumRopeThickMin", "CumRopeThickMax", "CumDistanceMin", "CumDistanceMax", "CumEyeClose", "CumDroplets", "CumSplats", "CumAmount", "CumSpread", "DpsSpeed",
        // (sounds: on and how loud - how far they're heard is yours alone, not in it)
        "SndStrokeOn", "SndStrokeVolume", "SndFingerOn", "SndFingerVolume", "SndTitsOn", "SndTitsVolume", "SndSquelchOn", "SndSquelchVolume",
        "SndThrobOn", "SndThrobVolume", "SndHeartOn", "SndHeartVolume",
        // (climax, liquids - not the spots picked on a body: those are the body's)
        "ClimaxUi", "HeartScale", "HeartOpacity",
        "SquirtOnClimax", "LactateOnClimax", "MilkDrips", "PussyDrips", "MilkDripsDps", "MilkThickness", "SquirtThickness",
        "SquirtAim", "MilkAim", "SquirtAimSide", "MilkAimSide", "SquirtPower", "MilkPower",
        // (penis, dangling, Grab Tits, the test toy)
        "PenisPermaSoft", "PermaDangle", "GrabTitsMode", "GrabTitsSpeed", "DpsToySpeed", "DpsToySize",
        // (cages: squirting in them - which cages are on is kept apart, "CagesOn")
        "CageSquirt", "CageSquirtStyle",
    };
    internal static JsonSerializerOptions DpsPresetJson { get; } = new() { IncludeFields = true };
}

public sealed class DpsPresetPair {
    public string Giver = string.Empty, Receiver = string.Empty;
    public int Spot;
    public int Kind;   // (a hand: 1 fingering her pussy, 2 the butthole; a mouth: 2 a rimjob - 0, or saved before it was kept: neither)
}

// DPS presets (the DPS window, above its dropdowns): every DPS setting saved under a name - and in GPose who's posed into
// whom - loaded again (in GPose: the pairs found again by name among the actors there), or deleted (asked first).
public sealed partial class Plugin {
    private string dpsPresetName = string.Empty;
    private int dpsPresetPicked = -1;
    private int dpsPresetDelete = -1;
    private bool dpsPresetDeleteAsk;

    private static string DpsPresetSave(Settings source) {
        var values = new Dictionary<string, object?>();
        foreach(var name in DpsPreset.DpsPresetFields)
            if(typeof(Settings).GetField(name, BindingFlags.Public | BindingFlags.Instance) is { } field) values[name] = field.GetValue(source);
        // (the cages switched on: by their ids - the cages themselves stay in your settings)
        values["CagesOn"] = (source.Cages ?? new List<CageSetup>()).Where(c => c.On).Select(c => c.Id).ToList();
        return JsonSerializer.Serialize(values, DpsPreset.DpsPresetJson);
    }

    private void DpsPresetLoad(DpsPreset preset, Settings target) {
        try {
            using var doc = JsonDocument.Parse(preset.Settings);
            // (every DPS setting: as the preset has it - one it doesn't have (saved before it was a setting, or unreadable):
            // as it comes, not left as it was)
            foreach(var name in DpsPreset.DpsPresetFields) {
                if(typeof(Settings).GetField(name, BindingFlags.Public | BindingFlags.Instance) is not { } field) continue;
                var read = false;
                if(doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var value))
                    try { if(value.Deserialize(field.FieldType, DpsPreset.DpsPresetJson) is { } got) { field.SetValue(target, got); read = true; } } catch(Exception) { }
                if(!read) ResetPut(target, SettingsDefaults, name);
            }
            // (the cages: on as the preset saved them - one saved before cages, or not in it: off)
            var cagesOn = new HashSet<string>();
            if(doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("CagesOn", out var on) && on.ValueKind == JsonValueKind.Array)
                foreach(var id in on.EnumerateArray()) if(id.ValueKind == JsonValueKind.String && id.GetString() is { } s) cagesOn.Add(s);
            foreach(var cage in target.Cages ?? new List<CageSetup>()) cage.On = cagesOn.Contains(cage.Id);
        } catch(Exception ex) { Log.Warning($"[dps presets] {preset.Name} couldn't be read: {ex}"); }
        if(target != mainConfig && actorSettings.EditedActor != 0) RebuildStyle(actorSettings.EditedActor);
        // (in GPose: its pairs, found again by name among the actors here)
        if(Client.IsGPosing && preset.Pairs.Count > 0) {
            var actors = DpsPoseActors();
            nint Find(string name) { foreach(var (address, actorName) in actors) if(actorName == name) return address; return 0; }
            dpsPose.Clear();
            dpsPoseKinds.Clear();
            var missing = 0;
            foreach(var pair in preset.Pairs) {
                var giver = Find(pair.Giver);
                var receiver = Find(pair.Receiver);
                if(giver == 0 || receiver == 0) { missing++; continue; }
                DpsPoseAdd(giver, receiver, pair.Spot);
                if(pair.Kind is 1 or 2 && dpsPose.Contains((giver, receiver, pair.Spot))) dpsPoseKinds[(giver, receiver, pair.Spot)] = pair.Kind;
            }
            if(missing > 0) Say($"[Slappy & Grabby] preset \"{preset.Name}\": {missing} of its pairs aren't here (by name).");
        }
        Save();
        Say($"[Slappy & Grabby] DPS preset \"{preset.Name}\" loaded.");
    }

    /// <summary>These settings - and in GPose who's posed into whom - saved under that name (over the one that has it).</summary>
    private void DpsPresetSaveAs(string name, Settings source) {
        var presets = mainConfig.DpsPresets ??= new List<DpsPreset>();
        var existing = presets.FindIndex(p => p.Name == name);
        var preset = new DpsPreset { Name = name, Settings = DpsPresetSave(source) };
        if(Client.IsGPosing) {
            var actors = DpsPoseActors();
            string NameHere(nint who) { foreach(var (address, actorName) in actors) if(address == who) return actorName; return NameOf(who); }
            foreach(var (giver, receiver, spot) in dpsPose)
                preset.Pairs.Add(new DpsPresetPair { Giver = NameHere(giver), Receiver = NameHere(receiver), Spot = spot, Kind = dpsPoseKinds.GetValueOrDefault((giver, receiver, spot)) });
        }
        if(existing >= 0) presets[existing] = preset; else presets.Add(preset);
        dpsPresetPicked = existing >= 0 ? existing : presets.Count - 1;
        Save();
        Say($"[Slappy & Grabby] DPS preset \"{name}\" saved.");
    }

    private void DpsPresetRemove(int at) {
        if(mainConfig.DpsPresets is not { } presets) return;
        var gone = presets[at].Name;
        presets.RemoveAt(at);
        if(dpsPresetPicked == at) dpsPresetPicked = -1;
        else if(dpsPresetPicked > at) dpsPresetPicked--;
        dpsPresetDelete = -1;   // (one being asked about: its place may be another's now)
        Save();
        Say($"[Slappy & Grabby] DPS preset \"{gone}\" deleted.");
    }

    /// <summary>(The DPS window, above its dropdowns) pick a preset to load it, save the settings as one, delete one.</summary>
    internal bool DpsPresetsBar(float scale, float width = 220f, bool big = false) {
        // (yours - kept in your settings even while a GPose actor's are being edited)
        mainConfig.DpsPresets ??= new List<DpsPreset>();
        var presets = mainConfig.DpsPresets;
        if(dpsPresetPicked >= presets.Count) dpsPresetPicked = -1;
        var changed = false;
        ImGui.SetNextItemWidth(width * scale);
        if(ImGui.BeginCombo("##dpspresets", dpsPresetPicked >= 0 ? presets[dpsPresetPicked].Name : "Preset")) {
            if(presets.Count == 0) ImGui.TextDisabled("None saved yet.");
            for(var i = 0; i < presets.Count; i++) {
                ImGui.PushID(i);
                var deleteWidth = ImGui.CalcTextSize("Delete").X + ImGui.GetStyle().FramePadding.X * 2;
                if(ImGui.Selectable(presets[i].Name, i == dpsPresetPicked, ImGuiSelectableFlags.None, new Vector2(ImGui.GetContentRegionAvail().X - deleteWidth - ImGui.GetStyle().ItemSpacing.X, 0))) {
                    dpsPresetPicked = i;
                    dpsPresetName = presets[i].Name;
                    DpsPresetLoad(presets[i], EditingSettings);
                    changed = true;
                }
                ImGui.SameLine();
                if(ImGui.SmallButton("Delete")) { dpsPresetDelete = i; dpsPresetDeleteAsk = true; ImGui.CloseCurrentPopup(); }
                ImGui.PopID();
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if(ImGui.Button((big ? "SAVE" : "Save") + "##dpspresetsave")) { if(dpsPresetName.Length == 0) dpsPresetName = $"Preset {presets.Count + 1}"; ImGui.OpenPopup("##dpspresetname"); }
        if(PluginTip.BeginPopup("##dpspresetname")) {
            ImGui.TextUnformatted(Client.IsGPosing && dpsPose.Count > 0 ? "Save the DPS settings - and who's posed into whom here - as:" : "Save the DPS settings as:");
            ImGui.SetNextItemWidth(220 * scale);
            if(ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            var enter = ImGui.InputText("##dpspresetnameinput", ref dpsPresetName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            var name = dpsPresetName.Trim();
            var existing = presets.FindIndex(p => p.Name == name);
            if(existing >= 0) ImGui.TextDisabled("(that name's taken: it's saved over)");
            if(name.Length == 0) ImGui.BeginDisabled();
            if((ImGui.Button(existing >= 0 ? "Save over it" : "Save") || enter) && name.Length > 0) {
                DpsPresetSaveAs(name, EditingSettings);
                ImGui.CloseCurrentPopup();
            }
            if(name.Length == 0) ImGui.EndDisabled();
            ImGui.SameLine();
            if(ImGui.Button("Cancel##dpspresetcancel")) ImGui.CloseCurrentPopup();
            PluginTip.EndPopup();
        }
        // deleting one: asked first
        if(dpsPresetDeleteAsk) { dpsPresetDeleteAsk = false; ImGui.OpenPopup("##dpspresetdelete"); }
        if(PluginTip.BeginPopup("##dpspresetdelete")) {
            if(dpsPresetDelete < 0 || dpsPresetDelete >= presets.Count) ImGui.CloseCurrentPopup();
            else {
                ImGui.TextUnformatted($"Delete the preset \"{presets[dpsPresetDelete].Name}\"? This can't be undone.");
                ImGui.Spacing();
                if(ImGui.Button("Delete##dpspresetyes", new Vector2(90 * scale, 0))) {
                    DpsPresetRemove(dpsPresetDelete);
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if(ImGui.Button("Cancel##dpspresetno", new Vector2(90 * scale, 0))) { dpsPresetDelete = -1; ImGui.CloseCurrentPopup(); }
            }
            PluginTip.EndPopup();
        } else if(!dpsPresetDeleteAsk) dpsPresetDelete = -1;   // (clicked away: not deleted)
        return changed;
    }
}
