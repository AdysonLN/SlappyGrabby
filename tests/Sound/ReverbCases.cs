using System;
using System.Diagnostics;
using System.Linq;
using NAudio.Wave;
using static GrabbySlappy.Tests.Program;

namespace GrabbySlappy.Tests;

/// <summary>The reverb against the one before it, which was always worked out: the same while anything sounds, nothing once the tail is gone.</summary>
internal static class ReverbCases {
    private const int Block = 441;   // (frames asked for at a time)
    private const float Quiet = 3.17e-5f;   // (-90 dB)

    /// <summary>Samples, then nothing more: a sound that's over is dropped by the mixer.</summary>
    private sealed class Clip(float[] samples) : ISampleProvider {
        private int at;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 1);
        public int Read(float[] buffer, int offset, int count) {
            var n = Math.Min(count, samples.Length - at);
            Array.Copy(samples, at, buffer, offset, n);
            at += n;
            return n;
        }
    }

    /// <summary>A knock, then noise that dies away: as an impact is.</summary>
    private static float[] Impact(int seed, float loud) {
        var random = new Random(seed);
        return Enumerable.Range(0, SoundRate / 3).Select(i => loud * MathF.Exp(-i / 2500f) * (random.NextSingle() * 2 - 1)).ToArray();
    }

    private static float[] Out(ISampleProvider from, double seconds) {
        var all = new float[(int)(seconds * SoundRate) / Block * Block * 2];
        for(var at = 0; at < all.Length; at += Block * 2) from.Read(all, at, Block * 2);
        return all;
    }

    internal static void Run() {
        foreach(var (name, set) in new[] { ("as it comes", new ReverbSet(.35f, .5f, .5f, 1f, 882)), ("the biggest room, the dullest tail", new ReverbSet(1.5f, 1f, 1f, .3f, 4410)), ("the smallest, bright", new ReverbSet(1f, 0f, 0f, 0f, 0)) }) {
            var (before, now) = Both(set);
            // (some at once, one after another, one far off and quiet: as the sounds come)
            float most = 0, off = 0;
            for(var i = 0; i < 6; i++) {
                foreach(var loud in new[] { .9f, .002f }) { before.Input.AddMixerInput(new Clip(Impact(i, loud))); now.Input.AddMixerInput(new Clip(Impact(i, loud))); }
                float[] was = Out(before, .37), its = Out(now, .37);
                most = MathF.Max(most, was.Max(MathF.Abs));
                off = MathF.Max(off, was.Zip(its, (a, b) => MathF.Abs(a - b)).Max());
            }
            // (before the first one there's nothing, and now that little that's always in it)
            Check($"{name}: the same to the sample while it sounds (the loudest {most:0.000})", most > .01f && off < 1e-15f, off);
            float[] tail = Out(before, 40), ended = Out(now, 40);
            var idleFrom = Array.FindLastIndex(ended, s => s != 0) + 1;
            Check($"...the tail the same until it's gone, after {idleFrom / 2.0 / SoundRate:0.0} s", tail.AsSpan(0, idleFrom).SequenceEqual(ended.AsSpan(0, idleFrom)));
            var left = idleFrom < tail.Length ? tail.AsSpan(idleFrom).ToArray().Max(MathF.Abs) : 1f;
            Check("...then nothing: what's left out is below -90 dB", idleFrom < ended.Length && left < Quiet, left);

            // (one sample wakes it, and it's as a new one)
            var (fresh, _) = Both(set);
            now.Input.AddMixerInput(new Clip([.5f]));
            fresh.Input.AddMixerInput(new Clip([.5f]));
            float[] woken = Out(now, .5), asNew = Out(fresh, .5);
            // (not to the bit: there's always a little in it now, far too quiet to hear)
            Check("...woken by one sample, as if new", woken.Any(s => s != 0) && woken.Zip(asNew, (a, b) => MathF.Abs(a - b)).Max() < 1e-12f);
        }
        Time();
    }

    private static (ReverbBefore, SoundReverb) Both(ReverbSet set) {
        var now = new SoundReverb();
        now.Set(set);
        return (new ReverbBefore { Wet = set.Wet, Room = set.Room, Damp = set.Damp, Width = set.Width, PreDelay = set.PreDelay }, now);
    }

    /// <summary>Only told: how long a second of sound takes to work out. (Nothing fails by it: the PC may be busy.)</summary>
    private static void Time() {
        var (before, now) = Both(new ReverbSet(.35f, .5f, .5f, 1f, 882));
        double Ms(ISampleProvider reverb) => Enumerable.Range(0, 15).Select(_ => { var clock = Stopwatch.StartNew(); Out(reverb, 1); return clock.Elapsed.TotalMilliseconds; }).Order().ElementAt(7);
        Ms(before); Ms(now);
        Console.WriteLine($"     a second of silence: {Ms(before):0.000} ms before, {Ms(now):0.000} ms now");
        var noise = Enumerable.Range(0, 20).SelectMany(i => Impact(i, .5f)).ToArray();
        before.Input.AddMixerInput(new Clip([.. noise, .. noise, .. noise])); now.Input.AddMixerInput(new Clip([.. noise, .. noise, .. noise]));
        Console.WriteLine($"     a second of sound: {Ms(before):0.000} ms before, {Ms(now):0.000} ms now");
        // (dying away for good: the numbers get too small for the processor to be quick with)
        var worst = new ReverbBefore { Wet = .35f, Damp = 1f };
        worst.Input.AddMixerInput(new Clip([.5f]));
        var slow = Enumerable.Range(0, 60).Select(_ => { var clock = Stopwatch.StartNew(); Out(worst, 1); return clock.Elapsed.TotalMilliseconds; }).Max();
        Console.WriteLine($"     the slowest second of a tail dying away for a minute, before: {slow:0.000} ms");
    }
}
