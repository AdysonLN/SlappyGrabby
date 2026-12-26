using System;
using System.Linq;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GrabbySlappy;

/// <summary>A sound's share going into the reverb: mono, as loud as it's sent.</summary>
internal sealed class SoundSend : ISampleProvider {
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
        for(var i = 0; i < n; i++) { low = SoundReverb.Audible(low + (clip[at + i] - low) * smooth); buffer[offset + i] = low * g; }
        at += n;
        return n;
    }
}

/// <summary>The reverb: what's sent in (mono), out in stereo. With nothing in it, and its tail gone, it isn't worked out: it's
/// asked for sound all the time there's an output.</summary>
internal sealed class SoundReverb : ISampleProvider {
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 2);
    public readonly MixingSampleProvider Input = new(WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 1)) { ReadFully = true };
    public volatile float Wet, Room = 0.5f, Damp = 0.5f, Width = 1f;
    public volatile int PreDelay;

    internal void Set(ReverbSet to) => (Wet, Room, Damp, Width, PreDelay) = to;

    private static readonly int[] CombTuning = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
    private static readonly int[] PassTuning = { 556, 441, 341, 225 };
    private const int Spread = 23;
    private readonly Comb[] combL = new Comb[8], combR = new Comb[8];
    private readonly Pass[] passL = new Pass[4], passR = new Pass[4];
    private readonly float[] delay = new float[SoundRate / 10 + 1];
    private int delayAt;
    private float[] mono = new float[4096];

    // (gone: below -90 dB at the loudest it can be set, 4.5 times this, and for as long as anything takes from its way in through all of its delays)
    private const float Gone = 7e-6f;
    private static readonly int Through = SoundRate / 10 + 1 + CombTuning[^1] + Spread + PassTuning.Sum() + PassTuning.Length * Spread;
    private int quiet;
    private bool idle = true;

    // (numbers too small to be stored whole, below 1e-38, take a processor many times as long, and a sound dying away gets there. In the reverb this
    // much is always added, which nothing audible is changed by; a single sound is cut off there)
    private const float Least = 1e-18f;
    internal static float Audible(float value) => MathF.Abs(value) < 1e-15f ? 0f : value;

    public SoundReverb() {
        for(var i = 0; i < 8; i++) { combL[i] = new Comb(CombTuning[i]); combR[i] = new Comb(CombTuning[i] + Spread); }
        for(var i = 0; i < 4; i++) { passL[i] = new Pass(PassTuning[i]); passR[i] = new Pass(PassTuning[i] + Spread); }
    }

    public int Read(float[] buffer, int offset, int count) {
        var frames = count / 2;
        if(mono.Length < frames) mono = new float[frames];
        Input.Read(mono, 0, frames);
        if(idle) {
            if(!mono.AsSpan(0, frames).ContainsAnyExcept(0f)) { Array.Clear(buffer, offset, frames * 2); return frames * 2; }
            idle = false;
            quiet = 0;
        }
        WorkOut(buffer, offset, frames);
        if(quiet >= Through) Rest();
        return frames * 2;
    }

    private void WorkOut(float[] buffer, int offset, int frames) {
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
            var input = delay[read] * 0.015f + Least;
            delayAt = (delayAt + 1) % delay.Length;
            float left = 0f, right = 0f;
            for(var c = 0; c < 8; c++) { left += combL[c].Step(input, feedback, damp); right += combR[c].Step(input, feedback, damp); }
            for(var a = 0; a < 4; a++) { left = passL[a].Step(left); right = passR[a].Step(right); }
            buffer[offset + i * 2] = left * wet1 + right * wet2;
            buffer[offset + i * 2 + 1] = right * wet1 + left * wet2;
            quiet = mono[i] == 0f && MathF.Abs(left) < Gone && MathF.Abs(right) < Gone ? quiet + 1 : 0;
        }
    }

    /// <summary>What's left of the tail forgotten: the next sound finds it as new.</summary>
    private void Rest() {
        idle = true;
        Array.Clear(delay);
        foreach(var comb in combL) comb.Clear();
        foreach(var comb in combR) comb.Clear();
        foreach(var pass in passL) pass.Clear();
        foreach(var pass in passR) pass.Clear();
    }

    private sealed class Comb {
        private readonly float[] buffer;
        private int at;
        private float store;
        public Comb(int size) { buffer = new float[size]; }
        public void Clear() { Array.Clear(buffer); store = 0f; }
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
        public void Clear() => Array.Clear(buffer);
        public float Step(float input) {
            var held = buffer[at];
            buffer[at] = input + held * 0.5f;
            if(++at >= buffer.Length) at = 0;
            return held - input;
        }
    }
}

/// <summary>How the reverb sounds: how much of it, how big the room, how dull its tail, how wide, and how long till it answers (samples).</summary>
internal readonly record struct ReverbSet(float Wet, float Room, float Damp, float Width, int PreDelay);
