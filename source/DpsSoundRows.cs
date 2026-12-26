using System;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// The DPS settings' Sounds: the rows of the DPS's own sounds and of your voice.
public sealed partial class Plugin {
    /// <summary>(DPS settings, Sounds) each one on or off, how loud - and how far off it's heard (yours alone).</summary>
    internal bool DpsSoundSettings(Settings config, float scale, bool strokeNow = false, bool titsNow = false, bool holesNow = false, bool throbNow = false, bool heartNow = false, bool fingerNow = false) {
        var changed = false;
        var mine = mainConfig;
        void Row(string label, string id, ref bool on, ref float volume, string tip, ref float far, float farOtherwise, bool lit, bool hasFar = true, string? volumeField = null, string? farField = null) {
            changed |= UiToggle($"##{id}on", ref on);
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            ImGui.SameLine();
            if(!on) ImGui.BeginDisabled();
            ImGui.SetNextItemWidth(120 * scale);
            var percent = Math.Clamp(volume, 0f, 2f) * 100f;
            if(ImGui.SliderFloat($"##{id}", ref percent, 0f, 200f, "%.0f%%")) { volume = percent / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            if(volumeField != null && ResetIcon(config, volumeField, volumeField.Replace("Volume", "On"))) { volume = (float)typeof(Settings).GetField(volumeField)!.GetValue(config)!; changed = true; }
            if(hasFar) {
                ImGui.SameLine();
                changed |= SoundFarSlider($"##{id}far", ref far, farOtherwise, scale, 90f, farField);
            }
            ImGui.SameLine();
            if(lit) ImGui.TextColored(OptionsWindow.SoundLit, label); else ImGui.TextUnformatted(label);
            if(!on) ImGui.EndDisabled();
        }
        var none = 0f;
        Row("Stroking", "sndstroke", ref config.SndStrokeOn, ref config.SndStrokeVolume, "A hand stroking a shaft - each stroke, both ways.", ref mine.SndStrokeFar, 8f, strokeNow, volumeField: "SndStrokeVolume", farField: "SndStrokeFar");
        Row("Fingering", "sndfinger", ref config.SndFingerOn, ref config.SndFingerVolume, "Fingers pushing into her - each push.", ref mine.SndFingerFar, 5f, fingerNow, volumeField: "SndFingerVolume", farField: "SndFingerFar");
        Row("Titjob", "sndtits", ref config.SndTitsOn, ref config.SndTitsVolume, "A shaft between breasts - each stroke, both ways.", ref mine.SndTitsFar, 5f, titsNow, volumeField: "SndTitsVolume", farField: "SndTitsFar");
        Row("Wet holes", "sndsquelch", ref config.SndSquelchOn, ref config.SndSquelchVolume, "Squelches pulling back in a hole - more and louder the wetter it gets.", ref mine.SndSquelchFar, 3f, holesNow, volumeField: "SndSquelchVolume", farField: "SndSquelchFar");
        Row("Cum", "sndthrob", ref config.SndThrobOn, ref config.SndThrobVolume, "Each throb while coming - in a hole, between breasts, in a hand, a mouth, or on its own.", ref mine.SndThrobFar, 10f, throbNow, volumeField: "SndThrobVolume", farField: "SndThrobFar");
        Row("Heartbeat", "sndheart", ref config.SndHeartOn, ref config.SndHeartVolume, "Your heartbeat through a climax you start - only you hear it.", ref none, 0f, heartNow, false, volumeField: "SndHeartVolume");
        return changed;
    }

    /// <summary>A "heard within" slider: how far from the camera it's still heard - yours alone, never sent.</summary>
    internal bool SoundFarSlider(string label, ref float far, float otherwise, float scale, float width = 140f, string? reset = null) {
        var changed = false;
        ImGui.SetNextItemWidth(width * scale);
        var metres = HeardWithin(far, otherwise);
        if(ImGui.SliderFloat(label, ref metres, 0.5f, 40f, "%.1f m")) { far = metres; changed = true; }
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { far = otherwise; changed = true; }
        // (yours alone: put back in your own settings - written there by the caller's ref too, so read back after)
        if(reset != null && ResetIcon(mainConfig, reset)) { far = (float)typeof(Settings).GetField(reset)!.GetValue(mainConfig)!; changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Volume fades with distance from your camera. Only affects what you hear.", ($"Reset to {otherwise:0} m", "RMB"));
        return changed;
    }

    /// <summary>The DPS window's Moans section.</summary>
    internal bool DrawMoans() {
        var changed = false;
        var scale = UiScale;
        const string tip = "Your own moans while you're in a DPS - giving or taking: now and then, and more with the thrusts.\nFrom your head; pairs hear them.";
        changed |= UiToggle("##moanon", ref config.MoanOn);
        if(ImGui.IsItemHovered()) PluginTip.Text(tip);
        ImGui.SameLine();
        if(!config.MoanOn) ImGui.BeginDisabled();
        // (whose voice: as your character is - or the one you've said)
        ImGui.SetNextItemWidth(160 * scale);
        var gender = Math.Clamp(config.MoanGender, 0, 2);
        if(ImGui.Combo("Gender##moangender", ref gender, MoanGenderNames, MoanGenderNames.Length)) { config.MoanGender = gender; changed = true; }
        changed |= ResetIcon(config, "MoanOn", "MoanGender");
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        ImGui.SetNextItemWidth(160 * scale);
        var male = MyVoiceMale(config);
        var names = male ? MoanNames[MoanFemaleCount..] : MoanNames[..MoanFemaleCount];
        var voice = male ? Math.Clamp(config.MoanVoiceMale, 0, names.Length - 1) : Math.Clamp(config.MoanVoice, 0, names.Length - 1);
        if(ImGui.Combo("Voice##moanvoice", ref voice, names, names.Length)) { if(male) config.MoanVoiceMale = voice; else config.MoanVoice = voice; changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text(tip);
        changed |= ResetIcon(config, male ? "MoanVoiceMale" : "MoanVoice");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * scale);
        var percent = Math.Clamp(config.MoanVolume, 0f, 2f) * 100f;
        if(ImGui.SliderFloat("##moanvolume", ref percent, 0f, 200f, "%.0f%%")) { config.MoanVolume = Math.Clamp(percent / 100f, 0f, 2f); changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("How loud.");
        changed |= ResetIcon(config, "MoanVolume");
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        ImGui.SetNextItemWidth(160 * scale);
        var often = Math.Clamp(config.MoanRate, 0.1f, 2f) * 100f;
        if(ImGui.SliderFloat("How often##moanrate", ref often, 10f, 200f, "%.0f%%")) { config.MoanRate = Math.Clamp(often / 100f, 0.1f, 2f); changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("50% is the default. Higher values shorten pauses. Movement and climax timing shape each reaction.");
        changed |= ResetIcon(config, "MoanRate");
        ImGui.SameLine();
        var family = MoanFamilies[MyMoanVoice(config)];
        MoanReady(family);   // (read as soon as it's shown: there by the first click)
        if(ImGui.Button("Hear one##moantry") && SelfActor() is { } me) {
            var takes = MoanTakes(family);
            if(takes > 0) soundPlayer.Play($"{family}_{random.Next(1, takes + 1)}", HeadWorld(me.Address), Math.Clamp(config.MoanVolume, 0f, 2f), fx: config.RoomEcho, voice: true, far: HeardWithin(mainConfig.MoanFar, 13f));
        }
        if(!config.MoanOn) ImGui.EndDisabled();
        return changed;
    }
}
