using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GrabbySlappy;

/// <summary>The clips our sounds are made of, out of the dll, kept once read.</summary>
internal sealed class SoundClips {
    internal readonly Dictionary<string, float[]> soundClips = new();
    /// <summary>A clip's samples (mono, 44.1 kHz), read from the dll once.</summary>
    private int slapTakes = -1;

    /// <summary>How many slap takes the plugin carries (slap_1 .. slap_N).</summary>
    internal int SlapTakes() {
        if(slapTakes >= 0) return slapTakes;
        var names = new HashSet<string>(typeof(Plugin).Assembly.GetManifestResourceNames());
        slapTakes = 0;
        while(names.Contains($"GrabbySlappy.Sounds.slap_{slapTakes + 1}.wav")) slapTakes++;
        return slapTakes;
    }

    internal float[]? SoundClip(string name) {
        if(soundClips.TryGetValue(name, out var known)) return known;
        return ReadOnce.Of(soundClips, name, ReadClip, ex => Log.Warning($"[sound] {new OurText(name)} can't be read, left out: {ex}"));
    }

    private float[]? ReadClip(string name) {
        float[]? samples = null;
        using(var stream = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.wav")) {
            if(stream != null) {
                using var reader = new WaveFileReader(stream);
                var provider = reader.ToSampleProvider();
                if(provider.WaveFormat.Channels == 2) provider = new StereoToMonoSampleProvider(provider);
                if(provider.WaveFormat.SampleRate != SoundRate) provider = new WdlResamplingSampleProvider(provider, SoundRate);
                var list = new List<float>();
                var buffer = new float[4096];
                int read;
                while((read = provider.Read(buffer, 0, buffer.Length)) > 0) for(var i = 0; i < read; i++) list.Add(buffer[i]);
                samples = list.ToArray();
            } else samples = OggClip(name);
            if(samples == null) Log.Warning($"[sound] no sound called {new OurText(name)}");
        }
        return samples;
    }

    /// <summary>A clip kept as .ogg in the dll (the longer ones - the moans): mono, 44.1 kHz.</summary>
    internal static float[]? OggClip(string name) {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.ogg");
        return stream == null ? null : OggSamples(stream);
    }

    /// <summary>An .ogg read whole: mono, 44.1 kHz.</summary>
    internal static float[] OggSamples(System.IO.Stream stream) {
        using var vorbis = new NVorbis.VorbisReader(stream, false);
        var channels = Math.Max(vorbis.Channels, 1);
        var list = new List<float>();
        var buffer = new float[4096 * channels];
        int read;
        while((read = vorbis.ReadSamples(buffer, 0, buffer.Length)) > 0)
            for(var i = 0; i + channels <= read; i += channels) {
                var sum = 0f;
                for(var c = 0; c < channels; c++) sum += buffer[i + c];
                list.Add(sum / channels);
            }
        var samples = list.ToArray();
        if(vorbis.SampleRate == SoundRate || vorbis.SampleRate <= 0 || samples.Length < 2) return samples;
        // (another rate: stretched to ours, straight between samples)
        var outLength = (int)((long)samples.Length * SoundRate / vorbis.SampleRate);
        var resampled = new float[outLength];
        for(var i = 0; i < outLength; i++) {
            var at = i * (double)vorbis.SampleRate / SoundRate;
            var j = Math.Min((int)at, samples.Length - 2);
            var t = (float)(at - j);
            resampled[i] = samples[j] + (samples[j + 1] - samples[j]) * t;
        }
        return resampled;
    }
}
