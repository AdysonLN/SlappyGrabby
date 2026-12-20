using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GrabbySlappy;

// Room for the sounds: the clips are dry - the game's own sounds go through its engine and come out with a space around
// them. Here: a reverb every sound can send into (a stereo Freeverb - combs and all-passes - after a short pre-delay),
// more of it the further off a sound is; and a sound further off duller too (its highs rolled off). Which sounds: the
// DPS impacts of whoever has Room echo ticked (the one entered's - sent to pairs) - or, the dev's tick, all of yours.
// How it sounds: the dev window's Sound FX tab.
public sealed partial class Plugin {
    private SoundReverb? soundReverb;

    /// <summary>One sound's room: how muffled (a one-pole low-pass's step, 1: none) and how much of it goes to the reverb.</summary>
    private (float Smooth, float Send) SoundRoom(float? distance) {
        var far = Math.Clamp(config.SoundDistance, 5f, 35f);
        var t = distance is { } d ? Math.Clamp(d / far, 0f, 1f) : 0f;
        var cutoff = 18000f + (Math.Clamp(config.SfxFarCutoff, 500f, 18000f) - 18000f) * t * Math.Clamp(config.SfxMuffle, 0f, 1f);
        var smooth = 1f - MathF.Exp(-2f * MathF.PI * cutoff / SoundRate);
        var send = 1f + Math.Clamp(config.SfxFarReverb, 0f, 3f) * t;
        return (Math.Clamp(smooth, 0.01f, 1f), send);
    }

    /// <summary>Every frame (UI): the reverb's settings as they're set now.</summary>
    private void UpdateSoundReverb() {
        if(soundReverb is not { } r) return;
        r.Wet = Math.Clamp(config.SfxReverb, 0f, 1.5f);
        r.Room = Math.Clamp(config.SfxRoom, 0f, 1f);
        r.Damp = Math.Clamp(config.SfxDamp, 0f, 1f);
        r.Width = Math.Clamp(config.SfxWidth, 0f, 1f);
        r.PreDelay = (int)(Math.Clamp(config.SfxPreDelayMs, 0f, 100f) * SoundRate / 1000f);
    }

    /// <summary>A sound's share going into the reverb: mono, as loud as it's sent.</summary>
    private sealed class SoundSend : ISampleProvider {
        private readonly float[] clip;
        private int at;
        private readonly float gain, smooth;
        private readonly SoundHush hush;
        private readonly bool voice;
        private float low;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 1);

        private readonly PairChannel? channel;
        public SoundSend(float[] clip, int start, float gain, float smooth, SoundHush hush, bool voice, PairChannel? channel) {
            this.channel = channel;
            this.clip = clip; at = Math.Clamp(start, 0, clip.Length); this.gain = gain; this.smooth = smooth; this.hush = hush; this.voice = voice;
        }

        public int Read(float[] buffer, int offset, int count) {
            if(channel?.Stopped == true) return 0;
            var n = Math.Min(count, clip.Length - at);
            var g = (voice ? hush.Voice : hush.Se) ? 0f : gain;   // (hushed: nothing more into the room - its tail fades out)
            for(var i = 0; i < n; i++) { low += (clip[at + i] - low) * smooth; buffer[offset + i] = low * g; }
            at += n;
            return n;
        }
    }

    /// <summary>The reverb: what's sent in (mono), out in stereo - always running, silent with nothing in it.</summary>
    private sealed class SoundReverb : ISampleProvider {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 2);
        public readonly MixingSampleProvider Input = new(WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 1)) { ReadFully = true };
        public volatile float Wet, Room = 0.5f, Damp = 0.5f, Width = 1f;
        public volatile int PreDelay;

        private static readonly int[] CombTuning = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
        private static readonly int[] PassTuning = { 556, 441, 341, 225 };
        private const int Spread = 23;
        private readonly Comb[] combL = new Comb[8], combR = new Comb[8];
        private readonly Pass[] passL = new Pass[4], passR = new Pass[4];
        private readonly float[] delay = new float[SoundRate / 10 + 1];
        private int delayAt;
        private float[] mono = new float[4096];

        public SoundReverb() {
            for(var i = 0; i < 8; i++) { combL[i] = new Comb(CombTuning[i]); combR[i] = new Comb(CombTuning[i] + Spread); }
            for(var i = 0; i < 4; i++) { passL[i] = new Pass(PassTuning[i]); passR[i] = new Pass(PassTuning[i] + Spread); }
        }

        public int Read(float[] buffer, int offset, int count) {
            var frames = count / 2;
            if(mono.Length < frames) mono = new float[frames];
            Input.Read(mono, 0, frames);
            var feedback = Room * 0.28f + 0.7f;
            var damp = Damp * 0.4f;
            var wet = Wet * 3f;   // (Freeverb's own wet scale)
            var wet1 = wet * (Width / 2f + 0.5f);
            var wet2 = wet * ((1f - Width) / 2f);
            var pre = Math.Clamp(PreDelay, 0, delay.Length - 1);
            for(var i = 0; i < frames; i++) {
                // (the pre-delay: the room answers a moment after)
                delay[delayAt] = mono[i];
                var read = delayAt - pre;
                if(read < 0) read += delay.Length;
                var input = delay[read] * 0.015f;
                delayAt = (delayAt + 1) % delay.Length;
                float left = 0f, right = 0f;
                for(var c = 0; c < 8; c++) { left += combL[c].Step(input, feedback, damp); right += combR[c].Step(input, feedback, damp); }
                for(var a = 0; a < 4; a++) { left = passL[a].Step(left); right = passR[a].Step(right); }
                buffer[offset + i * 2] = left * wet1 + right * wet2;
                buffer[offset + i * 2 + 1] = right * wet1 + left * wet2;
            }
            return frames * 2;
        }

        private sealed class Comb {
            private readonly float[] buffer;
            private int at;
            private float store;
            public Comb(int size) { buffer = new float[size]; }
            public float Step(float input, float feedback, float damp) {
                var output = buffer[at];
                store = output * (1f - damp) + store * damp;
                buffer[at] = input + store * feedback;
                if(++at >= buffer.Length) at = 0;
                return output;
            }
        }

        private sealed class Pass {
            private readonly float[] buffer;
            private int at;
            public Pass(int size) { buffer = new float[size]; }
            public float Step(float input) {
                var held = buffer[at];
                buffer[at] = input + held * 0.5f;
                if(++at >= buffer.Length) at = 0;
                return held - input;
            }
        }
    }

    /// <summary>The dev window's Sound FX tab.</summary>
    internal bool DrawSoundFx() {
        var changed = false;
        var scale = UiScale;
        changed |= ImGui.Checkbox("Room echo (yours - the DPS window's)##sfx", ref config.RoomEcho);
        ImGui.SameLine(0, 16 * scale);
        changed |= ImGui.Checkbox("All sounds, with it on##sfx", ref config.SfxAll);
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
            if(takes > 0) PlaySound($"{family}_{random.Next(1, takes + 1)}", me.Position, 2f * Math.Clamp(config.PlapBoost, 0f, 2f), fx: true);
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
