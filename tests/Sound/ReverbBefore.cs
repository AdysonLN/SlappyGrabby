using System;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GrabbySlappy.Tests;

/// <summary>The reverb as it was up to 4cbfb97, always worked out: what the one in source has to sound like. Never changed.</summary>
internal sealed class ReverbBefore : ISampleProvider {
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

    public ReverbBefore() {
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
