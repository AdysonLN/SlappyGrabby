using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// The DPS's own sounds beyond the impacts and moans: a hand stroking a shaft, a shaft between breasts, wet squelches in a
// hole (more of them, louder, the wetter it's got), throbs as it comes, and a heartbeat - in your ears only - through the
// climax you start. Heard close up only (4 m from the camera); each on its own tick and loudness (DPS settings, Sounds).
public sealed partial class Plugin {
    private const float DpsSoundFar = 5f;
    private static readonly DemoSound DpsStrokeSound = new("res:dps_stroke", "Stroking", 1, DemoWhen.EveryStroke, DemoHands | DemoTits, DpsSoundFar);
    private static readonly DemoSound DpsSquelchSound = new("res:dps_squelch", "Wet", 0, DemoWhen.PullBack, DemoHoles, DpsSoundFar);
    private static readonly DemoSound DpsThrobSound = new("res:dps_throb", "Throbs", 2, DemoWhen.ClimaxThrob, DemoHoles | DemoTits | DemoHands | DemoMouth, DpsSoundFar);
    private static readonly DemoSound DpsFingerSound = new("res:dps_finger", "Fingering", 3, DemoWhen.PushIn, DemoFingers, DpsSoundFar);
    private static readonly DemoSound DpsHeartSound = new("res:dps_heart", "Heartbeat", 2, DemoWhen.Heartbeat, 0, 30f);
    private static readonly SoundDemoSet DpsSoundPick = new() { Variant = 0 };

    // (each hole's wetness, 0..1: up with every stroke, more when it's come in - drying off over ten minutes)
    private readonly Dictionary<(nint On, int Which), (float Wet, double At)> holeWet = ByAddress.Map<(nint On, int Which), (float Wet, double At)>(k => k.On);
    private const float WetPerStroke = 0.025f, WetPerThrob = 0.06f;
    private const double WetDriesIn = 600;

    private float HoleWetness((nint On, int Which) hole, double now, float add = 0f) {
        var (wet, at) = holeWet.TryGetValue(hole, out var known) ? known : (0f, now);
        wet = Math.Clamp(wet - (float)((now - at) / WetDriesIn) + add, 0f, 1f);
        ByAddress.MakeRoom(holeWet, 32, hole);
        holeWet[hole] = (wet, now);
        return wet;
    }

    /// <summary>(UI) a hand fingering someone - yours, or on you.</summary>
    internal bool FingeringAnyNow() {
        foreach(var going in handDps.Values) if(going.Hold.Finger) return true;
        return SelfActor() is { } me && FingeredNow(me.Address);
    }

    /// <summary>(Any thread) the DPS's own sounds for what just happened: as loud as set, heard close up.</summary>
    private void DpsSoundEvent(nint source, DemoWhen when, int where, Vector3? at, float loud, int way, (nint On, int Which)? hole) {
        var now = clock.Elapsed.TotalSeconds;
        var stroke = when is DemoWhen.PushIn or DemoWhen.PullBack;
        if(stroke && where == DemoHands && config.SndStrokeOn) DpsSoundPlay(source, DpsStrokeSound, at, config.SndStrokeVolume * loud, way, HeardWithin(mainConfig.SndStrokeFar, 8f));
        if(stroke && where == DemoTits && config.SndTitsOn) DpsSoundPlay(source, DpsStrokeSound, at, config.SndTitsVolume * loud, way, mainConfig.SndTitsFar);
        if(when == DemoWhen.PullBack && where == DemoHoles && hole is { } h) {
            // (wetter: more often, and louder)
            var wet = HoleWetness(h, now, WetPerStroke);
            if(config.SndSquelchOn && random.NextSingle() < 0.35f + 0.65f * wet)
                DpsSoundPlay(source, DpsSquelchSound, at, config.SndSquelchVolume * loud * (0.45f + 0.55f * wet), 0, HeardWithin(mainConfig.SndSquelchFar, 3f));
        }
        if(when == DemoWhen.ClimaxThrob) {
            if(where == DemoHoles && hole is { } filled) HoleWetness(filled, now, WetPerThrob);
            if(config.SndThrobOn) DpsSoundPlay(source, DpsThrobSound, at, config.SndThrobVolume * loud, 0, HeardWithin(mainConfig.SndThrobFar, 10f));
        }
        if(when == DemoWhen.PushIn && where == DemoFingers && config.SndFingerOn) DpsSoundPlay(source, DpsFingerSound, at, config.SndFingerVolume * loud, 0, HeardWithin(mainConfig.SndFingerFar, 5f));
        if(when == DemoWhen.Heartbeat && config.SndHeartOn) DpsSoundPlay(source, DpsHeartSound, null, config.SndHeartVolume * loud, 0, 30f);
    }

    private void DpsSoundPlay(nint source, DemoSound sound, Vector3? at, float volume, int way, float far) {
        if(volume <= 0.001f || DemoTake(sound, DpsSoundPick, 0.5f, way) is not { } clip) return;
        soundPlayer.PlayClip(clip, at, Math.Clamp(volume, 0f, 2f), HeardWithin(far, DpsSoundFar), config.RoomEcho, source);
    }

    /// <summary>A "heard within" distance as set - something wrong with it: as it comes.</summary>
    internal static float HeardWithin(float set, float otherwise) => float.IsFinite(set) && set >= 0.5f ? MathF.Min(set, 40f) : otherwise;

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
}
