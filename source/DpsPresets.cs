using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using PresetSettings = GrabbySlappy.Settings;

namespace GrabbySlappy;

/// <summary>A saved DPS setup: its settings (as text) and, made in GPose, who gives into whose spot there (by name).</summary>
public sealed class DpsPreset {
    public string Name = string.Empty;
    public string Settings = "{}";
    public List<DpsPresetPair> Pairs = new();

    // (what a preset holds: every DPS setting - the DPS window's, its dropdowns', your spots, your hands' strokes, dangling;
    // not where things were picked on a body (the penis's tip, the liquids' spots), nor how far sounds are heard)
    internal static IReadOnlyList<string> DpsPresetFields { get; } = new string[] {
        nameof(PresetSettings.AutoAlign), nameof(PresetSettings.PlapOn), nameof(PresetSettings.PlapBoost), nameof(PresetSettings.PlapSound),
        nameof(PresetSettings.RoomEcho), nameof(PresetSettings.JiggleOn), nameof(PresetSettings.JiggleStrength),
        nameof(PresetSettings.JigglePartStyle), nameof(PresetSettings.ReactOn), nameof(PresetSettings.ReactStrength),
        nameof(PresetSettings.BellyDepthFrom), nameof(PresetSettings.BellyDepthTo), nameof(PresetSettings.MouthOpens), nameof(PresetSettings.MouthJaw),
        nameof(PresetSettings.ThroatOn), nameof(PresetSettings.ThroatStrength), nameof(PresetSettings.ThroatDepthFrom),
        nameof(PresetSettings.ThroatDepthTo),
        nameof(PresetSettings.BjSucks), nameof(PresetSettings.BjGags), nameof(PresetSettings.BjVolume), nameof(PresetSettings.BjGagVolume),
        nameof(PresetSettings.BjSuckSound), nameof(PresetSettings.BjGagSound), nameof(PresetSettings.ButtholeOpens),
        nameof(PresetSettings.ButtholeStrength), nameof(PresetSettings.PussyOpens), nameof(PresetSettings.PussyStrength),
        nameof(PresetSettings.PussyGapes), nameof(PresetSettings.ButtholeGapes), nameof(PresetSettings.BellyFills),
        nameof(PresetSettings.PenisSoftens), nameof(PresetSettings.PenisRests), nameof(PresetSettings.PenisPhysicsOn),
        nameof(PresetSettings.BallPhysics), nameof(PresetSettings.BallDroop), nameof(PresetSettings.BallDroopMost), nameof(PresetSettings.BallLower),
        nameof(PresetSettings.PenisStaysHard), nameof(PresetSettings.PenisSoftAfterCums), nameof(PresetSettings.BallsShrink),
        nameof(PresetSettings.PenisSwingUp), nameof(PresetSettings.PenisSwingDown), nameof(PresetSettings.PenisSwingSides),
        nameof(PresetSettings.PenisSoftOut), nameof(PresetSettings.PenisSoftUp),
        nameof(PresetSettings.TitsMove), nameof(PresetSettings.TitsBob), nameof(PresetSettings.TitsDepth), nameof(PresetSettings.TitsMirror),
        nameof(PresetSettings.TitsCrouch), nameof(PresetSettings.OralBob), nameof(PresetSettings.OralBobSpeed), nameof(PresetSettings.OralBobFrom),
        nameof(PresetSettings.OralBobTo), nameof(PresetSettings.OralLick), nameof(PresetSettings.OralLickSpeed), nameof(PresetSettings.OralLickLength),
        nameof(PresetSettings.OralLickGap), nameof(PresetSettings.OralRimGap), nameof(PresetSettings.OralTongue),
        nameof(PresetSettings.OralLickVolume),
        nameof(PresetSettings.FacesOn), nameof(PresetSettings.FaceStrength), nameof(PresetSettings.FaceStyle), nameof(PresetSettings.FaceTongue),
        nameof(PresetSettings.FaceTongueLift), nameof(PresetSettings.FaceTongueSide), nameof(PresetSettings.FaceGiverStyle),
        nameof(PresetSettings.FaceGiverTongue), nameof(PresetSettings.FaceDrool), nameof(PresetSettings.FaceLipRest),
        nameof(PresetSettings.FaceTongueRest),
        nameof(PresetSettings.MoanOn), nameof(PresetSettings.MoanVoice), nameof(PresetSettings.MoanVoiceMale), nameof(PresetSettings.MoanGender),
        nameof(PresetSettings.MoanVolume), nameof(PresetSettings.MoanRate),
        nameof(PresetSettings.KnotOn), nameof(PresetSettings.KnotAtCm), nameof(PresetSettings.KnotGiveCm), nameof(PresetSettings.DangleParts),
        nameof(PresetSettings.DangleNoLeft), nameof(PresetSettings.DangleNoRight), nameof(PresetSettings.DangleStrength),
        nameof(PresetSettings.DangleStyle), nameof(PresetSettings.HandStrokes), nameof(PresetSettings.HandTiming), nameof(PresetSettings.DpsHoles),
        nameof(PresetSettings.CumColor), nameof(PresetSettings.CumGlow), nameof(PresetSettings.CumThickness), nameof(PresetSettings.CumRopeThickMin),
        nameof(PresetSettings.CumRopeThickMax), nameof(PresetSettings.CumDistanceMin), nameof(PresetSettings.CumDistanceMax),
        nameof(PresetSettings.CumEyeClose), nameof(PresetSettings.CumDroplets), nameof(PresetSettings.CumSplats), nameof(PresetSettings.CumAmount),
        nameof(PresetSettings.CumSpread), nameof(PresetSettings.DpsSpeed),
        // (sounds: on and how loud - how far they're heard is yours alone, not in it)
        nameof(PresetSettings.SndStrokeOn), nameof(PresetSettings.SndStrokeVolume), nameof(PresetSettings.SndFingerOn),
        nameof(PresetSettings.SndFingerVolume), nameof(PresetSettings.SndTitsOn), nameof(PresetSettings.SndTitsVolume),
        nameof(PresetSettings.SndSquelchOn), nameof(PresetSettings.SndSquelchVolume),
        nameof(PresetSettings.SndThrobOn), nameof(PresetSettings.SndThrobVolume), nameof(PresetSettings.SndHeartOn),
        nameof(PresetSettings.SndHeartVolume),
        // (climax, liquids - not the spots picked on a body: those are the body's)
        nameof(PresetSettings.ClimaxUi), nameof(PresetSettings.HeartScale), nameof(PresetSettings.HeartOpacity),
        nameof(PresetSettings.SquirtOnClimax), nameof(PresetSettings.LactateOnClimax), nameof(PresetSettings.MilkDrips),
        nameof(PresetSettings.PussyDrips), nameof(PresetSettings.MilkDripsDps), nameof(PresetSettings.MilkThickness),
        nameof(PresetSettings.SquirtThickness),
        nameof(PresetSettings.SquirtAim), nameof(PresetSettings.MilkAim), nameof(PresetSettings.SquirtAimSide), nameof(PresetSettings.MilkAimSide),
        nameof(PresetSettings.SquirtPower), nameof(PresetSettings.MilkPower),
        // (penis, dangling, Grab Tits, the test toy)
        nameof(PresetSettings.PenisPermaSoft), nameof(PresetSettings.PermaDangle), nameof(PresetSettings.GrabTitsMode),
        nameof(PresetSettings.GrabTitsSpeed), nameof(PresetSettings.DpsToySpeed), nameof(PresetSettings.DpsToySize),
        // (cages: squirting in them - which cages are on is kept apart, "CagesOn")
        nameof(PresetSettings.CageSquirt), nameof(PresetSettings.CageSquirtStyle),
    };
    internal static JsonSerializerOptions DpsPresetJson { get; } = new() { IncludeFields = true };
}

/// <summary>Serializable giver, receiver, spot, and action kind saved as part of a GPose DPS preset.</summary>
public sealed class DpsPresetPair {
    public string Giver = string.Empty, Receiver = string.Empty;
    public int Spot;
    public int Kind;   // (a hand: 1 fingering her pussy, 2 the butthole; a mouth: 2 a rimjob - 0, or saved before it was kept: neither)
}

// DPS presets (the DPS window, above its dropdowns): every DPS setting saved under a name - and in GPose who's posed into
// whom - loaded again (in GPose: the pairs found again by name among the actors there), or deleted (asked first).
internal sealed class DpsPresets(ActorSettings actorSettings, DpsProfiles profiles, DpsActors dpsActors, PosedDps posedDps, Pairs pairs, Action save) {
    private Settings config => actorSettings.Yours();
    internal IReadOnlyList<DpsPreset> All => config.DpsPresets ?? [];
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
        profiles.Refresh(target);
        // (in GPose: its pairs, found again by name among the actors here)
        if(Client.IsGPosing && preset.Pairs.Count > 0) {
            var actors = dpsActors.DpsPoseActors();
            nint Find(string name) { foreach(var (address, actorName) in actors) if(actorName == name) return address; return 0; }
            posedDps.ClearWithKinds();
            var missing = 0;
            foreach(var pair in preset.Pairs) {
                var giver = Find(pair.Giver);
                var receiver = Find(pair.Receiver);
                if(giver == 0 || receiver == 0) { missing++; continue; }
                posedDps.AddFromPreset(giver, receiver, pair.Spot, pair.Kind);
            }
            if(missing > 0) Say($"[Slappy & Grabby] preset \"{preset.Name}\": {missing} of its pairs aren't here (by name).");
        }
        save();
        Say($"[Slappy & Grabby] DPS preset \"{preset.Name}\" loaded.");
    }

    private int Find(string? name) => name == null || config.DpsPresets == null ? -1 : config.DpsPresets.FindIndex(p => p.Name == name.Trim());

    private void Pick(int at, DpsPreset preset) {
        dpsPresetPicked = at;
        dpsPresetName = preset.Name;
    }

    // (IPC: into yours - not whoever's settings the window happens to show)
    internal bool Apply(string? name) {
        if(Find(name) is not (var at and >= 0) || config.DpsPresets?[at] is not { } preset) return false;
        DpsPresetLoad(preset, config);
        Pick(at, preset);
        return true;
    }

    /// <summary>These settings - and in GPose who's posed into whom - saved under that name (over the one that has it).</summary>
    internal void Save(string name, Settings source) {
        var presets = config.DpsPresets ??= new List<DpsPreset>();
        var existing = presets.FindIndex(p => p.Name == name);
        var preset = new DpsPreset { Name = name, Settings = DpsPresetSave(source) };
        if(Client.IsGPosing) {
            var actors = dpsActors.DpsPoseActors();
            string NameHere(nint who) { foreach(var (address, actorName) in actors) if(address == who) return actorName; return pairs.NameOf(who); }
            foreach(var (giver, receiver, spot) in posedDps.All)
                preset.Pairs.Add(new DpsPresetPair { Giver = NameHere(giver), Receiver = NameHere(receiver), Spot = spot, Kind = posedDps.KindOf((giver, receiver, spot)) });
        }
        if(existing >= 0) presets[existing] = preset; else presets.Add(preset);
        dpsPresetPicked = existing >= 0 ? existing : presets.Count - 1;
        save();
        Say($"[Slappy & Grabby] DPS preset \"{name}\" saved.");
    }

    internal bool Remove(string? name) {
        if(Find(name) is not (var at and >= 0)) return false;
        Remove(at);
        return true;
    }

    private void Remove(int at) {
        if(config.DpsPresets is not { } presets) return;
        var gone = presets[at].Name;
        presets.RemoveAt(at);
        if(dpsPresetPicked == at) dpsPresetPicked = -1;
        else if(dpsPresetPicked > at) dpsPresetPicked--;
        dpsPresetDelete = -1;   // (one being asked about: its place may be another's now)
        save();
        Say($"[Slappy & Grabby] DPS preset \"{gone}\" deleted.");
    }

    /// <summary>(The DPS window, above its dropdowns) pick a preset to load it, save the settings as one, delete one.</summary>
    internal bool Draw(float scale, float width = 220f, bool big = false) {
        // (yours - kept in your settings even while a GPose actor's are being edited)
        config.DpsPresets ??= new List<DpsPreset>();
        var presets = config.DpsPresets;
        if(dpsPresetPicked >= presets.Count) dpsPresetPicked = -1;
        var changed = false;
        ImGui.SetNextItemWidth(width * scale);
        if(ImGui.BeginCombo("##dpspresets", dpsPresetPicked >= 0 ? presets[dpsPresetPicked].Name : "Preset")) {
            if(presets.Count == 0) ImGui.TextDisabled("None saved yet.");
            for(var i = 0; i < presets.Count; i++) {
                ImGui.PushID(i);
                var deleteWidth = ImGui.CalcTextSize("Delete").X + ImGui.GetStyle().FramePadding.X * 2;
                if(ImGui.Selectable(presets[i].Name, i == dpsPresetPicked, ImGuiSelectableFlags.None, new Vector2(ImGui.GetContentRegionAvail().X - deleteWidth - ImGui.GetStyle().ItemSpacing.X, 0))) {
                    Pick(i, presets[i]);
                    DpsPresetLoad(presets[i], actorSettings.Editing);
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
            ImGui.TextUnformatted(Client.IsGPosing && posedDps.All.Count > 0 ? "Save the DPS settings - and who's posed into whom here - as:" : "Save the DPS settings as:");
            ImGui.SetNextItemWidth(220 * scale);
            if(ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            var enter = ImGui.InputText("##dpspresetnameinput", ref dpsPresetName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
            var name = dpsPresetName.Trim();
            var existing = presets.FindIndex(p => p.Name == name);
            if(existing >= 0) ImGui.TextDisabled("(that name's taken: it's saved over)");
            if(name.Length == 0) ImGui.BeginDisabled();
            if((ImGui.Button(existing >= 0 ? "Save over it" : "Save") || enter) && name.Length > 0) {
                Save(name, actorSettings.Editing);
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
                    Remove(dpsPresetDelete);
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
