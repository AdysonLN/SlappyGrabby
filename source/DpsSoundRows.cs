using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// The DPS settings' Sounds: the rows of the DPS's own sounds and of your voice.
/// <param name="yours">Yours, whoever's settings are being drawn: how far off you hear something is nobody else's.</param>
internal sealed class DpsSoundRows(Settings yours, VoiceTakes takes, Sounds sounds) {
    /// <summary>The name of what's in use right now.</summary>
    internal static readonly Vector4 Lit = new(1f, 0.55f, 0.82f, 1f);

    /// <summary>(DPS settings, Sounds) each one on or off, how loud - and how far off it's heard (yours alone).</summary>
    internal bool Own(Settings config, float scale, bool strokeNow, bool titsNow, bool holesNow, bool throbNow, bool heartNow, bool fingerNow) {
        var changed = false;
        void Row(string label, string id, ref bool on, ref float volume, string tip, ref float far, float farOtherwise, bool lit,
            string volumeField, string onField, string? farField = null) {
            changed |= UiToggle($"##{id}on", ref on);
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            ImGui.SameLine();
            if(!on) ImGui.BeginDisabled();
            ImGui.SetNextItemWidth(120 * scale);
            var percent = Math.Clamp(volume, 0f, 2f) * 100f;
            if(ImGui.SliderFloat($"##{id}", ref percent, 0f, 200f, "%.0f%%")) { volume = percent / 100f; changed = true; }
            if(ImGui.IsItemHovered()) PluginTip.Text(tip);
            if(ResetIcon(config, volumeField, onField)) { volume = (float)typeof(Settings).GetField(volumeField)!.GetValue(config)!; changed = true; }
            if(farField != null) {
                ImGui.SameLine();
                changed |= Far($"##{id}far", ref far, farOtherwise, scale, farField, 90f);
            }
            ImGui.SameLine();
            if(lit) ImGui.TextColored(Lit, label); else ImGui.TextUnformatted(label);
            if(!on) ImGui.EndDisabled();
        }
        var none = 0f;
        Row("Stroking", "sndstroke", ref config.SndStrokeOn, ref config.SndStrokeVolume, "A hand stroking a shaft - each stroke, both ways.", ref yours.SndStrokeFar, 8f, strokeNow,
            nameof(Settings.SndStrokeVolume), nameof(Settings.SndStrokeOn), nameof(Settings.SndStrokeFar));
        Row("Fingering", "sndfinger", ref config.SndFingerOn, ref config.SndFingerVolume, "Fingers pushing into her - each push.", ref yours.SndFingerFar, 5f, fingerNow,
            nameof(Settings.SndFingerVolume), nameof(Settings.SndFingerOn), nameof(Settings.SndFingerFar));
        Row("Titjob", "sndtits", ref config.SndTitsOn, ref config.SndTitsVolume, "A shaft between breasts - each stroke, both ways.", ref yours.SndTitsFar, 5f, titsNow,
            nameof(Settings.SndTitsVolume), nameof(Settings.SndTitsOn), nameof(Settings.SndTitsFar));
        Row("Wet holes", "sndsquelch", ref config.SndSquelchOn, ref config.SndSquelchVolume, "Squelches pulling back in a hole - more and louder the wetter it gets.", ref yours.SndSquelchFar, 3f, holesNow,
            nameof(Settings.SndSquelchVolume), nameof(Settings.SndSquelchOn), nameof(Settings.SndSquelchFar));
        Row("Cum", "sndthrob", ref config.SndThrobOn, ref config.SndThrobVolume, "Each throb while coming - in a hole, between breasts, in a hand, a mouth, or on its own.", ref yours.SndThrobFar, 10f, throbNow,
            nameof(Settings.SndThrobVolume), nameof(Settings.SndThrobOn), nameof(Settings.SndThrobFar));
        Row("Heartbeat", "sndheart", ref config.SndHeartOn, ref config.SndHeartVolume, "Your heartbeat through a climax you start - only you hear it.", ref none, 0f, heartNow,
            nameof(Settings.SndHeartVolume), nameof(Settings.SndHeartOn));
        return changed;
    }

    /// <summary>A "heard within" slider: how far from the camera it's still heard - yours alone, never sent.</summary>
    /// <param name="field">The setting <paramref name="far"/> is.</param>
    internal bool Far(string label, ref float far, float otherwise, float scale, string field, float width = 140f) {
        var changed = false;
        ImGui.SetNextItemWidth(width * scale);
        var metres = Sounds.HeardWithin(far, otherwise);
        if(ImGui.SliderFloat(label, ref metres, 0.5f, 40f, "%.1f m")) { far = metres; changed = true; }
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right)) { far = otherwise; changed = true; }
        // (yours alone: put back in your own settings - written there by the caller's ref too, so read back after)
        if(ResetIcon(yours, field)) { far = (float)typeof(Settings).GetField(field)!.GetValue(yours)!; changed = true; }
        if(ImGui.IsItemHovered()) PluginTip.Show(null, "Volume fades with distance from your camera. Only affects what you hear.", ($"Reset to {otherwise:0} m", "RMB"));
        return changed;
    }

    /// <summary>The DPS window's Moans section.</summary>
    internal bool Moans(Settings config) {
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
        if(ImGui.Combo("Gender##moangender", ref gender, Voices.MoanGenderNames, Voices.MoanGenderNames.Length)) { config.MoanGender = gender; changed = true; }
        changed |= ResetIcon(config, nameof(Settings.MoanOn), nameof(Settings.MoanGender));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        ImGui.SetNextItemWidth(160 * scale);
        var male = Voices.MaleIn(config);
        var names = male ? Voices.MoanNames[Voices.MoanFemaleCount..] : Voices.MoanNames[..Voices.MoanFemaleCount];
        var voice = male ? Math.Clamp(config.MoanVoiceMale, 0, names.Length - 1) : Math.Clamp(config.MoanVoice, 0, names.Length - 1);
        if(ImGui.Combo("Voice##moanvoice", ref voice, names, names.Length)) { if(male) config.MoanVoiceMale = voice; else config.MoanVoice = voice; changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text(tip);
        changed |= ResetIcon(config, male ? nameof(Settings.MoanVoiceMale) : nameof(Settings.MoanVoice));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * scale);
        var percent = Math.Clamp(config.MoanVolume, 0f, 2f) * 100f;
        if(ImGui.SliderFloat("##moanvolume", ref percent, 0f, 200f, "%.0f%%")) { config.MoanVolume = Math.Clamp(percent / 100f, 0f, 2f); changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("How loud.");
        changed |= ResetIcon(config, nameof(Settings.MoanVolume));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        ImGui.SetNextItemWidth(160 * scale);
        var often = Math.Clamp(config.MoanRate, 0.1f, 2f) * 100f;
        if(ImGui.SliderFloat("How often##moanrate", ref often, 10f, 200f, "%.0f%%")) { config.MoanRate = Math.Clamp(often / 100f, 0.1f, 2f); changed = true; }
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) PluginTip.Text("50% is the default. Higher values shorten pauses. Movement and climax timing shape each reaction.");
        changed |= ResetIcon(config, nameof(Settings.MoanRate));
        ImGui.SameLine();
        var family = Voices.FamilyIn(config);
        takes.Ready(family);   // (read as soon as it's shown: there by the first click)
        if(ImGui.Button("Hear one##moantry") && SelfActor() is { } me)
            sounds.PlayOf(family, VoiceTakes.Count(family), Voices.HeadAt(me.Address), Math.Clamp(config.MoanVolume, 0f, 2f), fx: config.RoomEcho, voice: true, far: Sounds.HeardWithin(yours.MoanFar, 13f));
        if(!config.MoanOn) ImGui.EndDisabled();
        return changed;
    }
}
