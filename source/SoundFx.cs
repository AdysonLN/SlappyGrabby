using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GrabbySlappy;

// Room for the sounds: the clips are dry - the game's own sounds go through its engine and come out with a space around
// them. Here: a reverb every sound can send into (a stereo Freeverb - combs and all-passes - after a short pre-delay),
// more of it the further off a sound is; and a sound further off duller too (its highs rolled off). Which sounds: the
// DPS impacts of whoever has Room echo ticked (the one entered's - sent to pairs) - or, the dev's tick, all of yours.
// How it sounds: the dev window's Sound FX tab.
internal static class SoundFx {
    /// <summary>One sound's room: how muffled (a one-pole low-pass's step, 1: none) and how much of it goes to the reverb.</summary>
    internal static (float Smooth, float Send) SoundRoom(Settings config, float? distance) {
        var far = Math.Clamp(config.SoundDistance, 5f, 35f);
        var t = distance is { } d ? Math.Clamp(d / far, 0f, 1f) : 0f;
        var cutoff = 18000f + (Math.Clamp(config.SfxFarCutoff, 500f, 18000f) - 18000f) * t * Math.Clamp(config.SfxMuffle, 0f, 1f);
        var smooth = 1f - MathF.Exp(-2f * MathF.PI * cutoff / SoundRate);
        var send = 1f + Math.Clamp(config.SfxFarReverb, 0f, 3f) * t;
        return (Math.Clamp(smooth, 0.01f, 1f), send);
    }

    /// <summary>The reverb as it's set now.</summary>
    internal static ReverbSet ReverbAsSet(Settings config) => new(Math.Clamp(config.SfxReverb, 0f, 1.5f), Math.Clamp(config.SfxRoom, 0f, 1f), Math.Clamp(config.SfxDamp, 0f, 1f),
        Math.Clamp(config.SfxWidth, 0f, 1f), (int)(Math.Clamp(config.SfxPreDelayMs, 0f, 100f) * SoundRate / 1000f));

    /// <summary>The dev window's Sound FX tab.</summary>
    /// <param name="plapTakes">How many takes there are of an impact's set.</param>
    internal static bool DrawSoundFx(Settings config, Sounds soundPlayer, Func<string, int> PlapTakes) {
        var changed = false;
        var scale = UiScale;
        changed |= UiToggle("Room echo (yours - the DPS window's)##sfx", ref config.RoomEcho);
        ImGui.SameLine(0, 16 * scale);
        changed |= UiToggle("All sounds, with it on##sfx", ref config.SfxAll);
        void Slide(string label, ref float value, float min, float max, string format) {
            ImGui.SetNextItemWidth(220 * scale);
            changed |= ImGui.SliderFloat(label, ref value, min, max, format);
        }
        ImGui.Spacing();
        ImGui.TextDisabled("Reverb");
        Slide("Amount##sfx", ref config.SfxReverb, 0f, 1.5f, "%.2f");
        Slide("Room size##sfx", ref config.SfxRoom, 0f, 1f, "%.2f");
        Slide("Damping (duller tail)##sfx", ref config.SfxDamp, 0f, 1f, "%.2f");
        Slide("Width##sfx", ref config.SfxWidth, 0f, 1f, "%.2f");
        Slide("Pre-delay (ms)##sfx", ref config.SfxPreDelayMs, 0f, 100f, "%.0f");
        Slide("More reverb far off (x)##sfx", ref config.SfxFarReverb, 0f, 3f, "%.2f");
        ImGui.Spacing();
        ImGui.TextDisabled("Distance and placement");
        Slide("Muffled far off##sfx", ref config.SfxMuffle, 0f, 1f, "%.2f");
        Slide("Far-off highs cut at (Hz)##sfx", ref config.SfxFarCutoff, 500f, 18000f, "%.0f");
        Slide("Left / right pan##sfx", ref config.SfxPan, 0f, 1f, "%.2f");
        ImGui.Spacing();
        if(ImGui.Button("Play an impact##sfx") && SelfActor() is { } me) {
            var family = PlapFamilies[Math.Clamp(config.PlapSound, 0, PlapFamilies.Length - 1)];
            var takes = PlapTakes(family);
            if(takes > 0) soundPlayer.PlaySound($"{family}_{Random.Shared.Next(1, takes + 1)}", me.Position, 2f * Math.Clamp(config.PlapBoost, 0f, 2f), fx: true);
        }
        ImGui.SameLine();
        if(ImGui.Button("Back to defaults##sfx")) {
            var fresh = new Settings();
            config.SfxAll = fresh.SfxAll; config.SfxReverb = fresh.SfxReverb; config.SfxRoom = fresh.SfxRoom;
            config.SfxDamp = fresh.SfxDamp; config.SfxWidth = fresh.SfxWidth; config.SfxPreDelayMs = fresh.SfxPreDelayMs;
            config.SfxFarReverb = fresh.SfxFarReverb; config.SfxMuffle = fresh.SfxMuffle; config.SfxFarCutoff = fresh.SfxFarCutoff; config.SfxPan = fresh.SfxPan;
            changed = true;
        }
        return changed;
    }
}
