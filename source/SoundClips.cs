using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GrabbySlappy;

/// <summary>The clips our sounds are made of, read beside the frames and kept: mono, 44.1 kHz.</summary>
/// <param name="now">Seconds.</param>
/// <param name="read">A clip by its name - null: there's none. (Beside the frame.)</param>
/// <param name="bad">One couldn't be read, or isn't there: its name. It's tried again after a while.</param>
internal sealed class SoundClips(Func<double> now, Func<string, float[]?> read, Action<string, Exception?> bad) {
    private readonly ConcurrentDictionary<string, float[]> kept = new();
    private readonly ReadAgain<float[]> asked = new(bad);

    /// <summary>A clip's samples - null: not read yet.</summary>
    internal float[]? Of(string name) {
        if(Known(name) is { } known) return known;
        if(Read(name) is not { } clip) return null;
        return kept[name] = clip;
    }
    private float[]? Read(string name) => asked.Of(name, now(), () => read(name));

    /// <summary>One that's there already, read or kept - none is read for this.</summary>
    internal float[]? Known(string name) => kept.GetValueOrDefault(name);
    internal void Keep(string name, float[] clip) => kept[name] = clip;

    /// <summary>(Beside the frame) one read before anybody asks: its first time is heard too. One that can't be is read when it's asked for, and said then.</summary>
    internal void Ahead(string name) {
        if(kept.ContainsKey(name)) return;
        try { if(read(name) is { } clip) kept[name] = clip; } catch(Exception) { }
    }

    private const string Folder = "GrabbySlappy.Sounds.";

    /// <summary>Every clip in the dll, by name.</summary>
    internal static IEnumerable<string> Names() => typeof(SoundClips).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(Folder, StringComparison.Ordinal) && (n.EndsWith(".wav", StringComparison.Ordinal) || n.EndsWith(".ogg", StringComparison.Ordinal)))
        .Select(n => n[Folder.Length..^4]);

    private int slapTakes = -1;

    /// <summary>How many slap takes the plugin carries (slap_1 .. slap_N).</summary>
    internal int SlapTakes() {
        if(slapTakes >= 0) return slapTakes;
        var names = Names().ToHashSet();
        slapTakes = 0;
        while(names.Contains($"slap_{slapTakes + 1}")) slapTakes++;
        return slapTakes;
    }

    /// <summary>One out of the dll.</summary>
    internal static float[]? ReadClip(string name) {
        using var stream = typeof(SoundClips).Assembly.GetManifestResourceStream($"{Folder}{name}.wav");
        if(stream == null) return OggClip(name);
        using var reader = new WaveFileReader(stream);
        var provider = reader.ToSampleProvider();
        if(provider.WaveFormat.Channels == 2) provider = new StereoToMonoSampleProvider(provider);
        if(provider.WaveFormat.SampleRate != SoundEngine.SoundRate) provider = new WdlResamplingSampleProvider(provider, SoundEngine.SoundRate);
        var list = new List<float>();
        var buffer = new float[4096];
        int read;
        while((read = provider.Read(buffer, 0, buffer.Length)) > 0) for(var i = 0; i < read; i++) list.Add(buffer[i]);
        return list.ToArray();
    }

    /// <summary>A clip kept as .ogg in the dll (the longer ones - the moans): mono, 44.1 kHz.</summary>
    internal static float[]? OggClip(string name) {
        using var stream = typeof(SoundClips).Assembly.GetManifestResourceStream($"GrabbySlappy.Sounds.{name}.ogg");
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
        if(vorbis.SampleRate == SoundEngine.SoundRate || vorbis.SampleRate <= 0 || samples.Length < 2) return samples;
        // (another rate: stretched to ours, straight between samples)
        var outLength = (int)((long)samples.Length * SoundEngine.SoundRate / vorbis.SampleRate);
        var resampled = new float[outLength];
        for(var i = 0; i < outLength; i++) {
            var at = i * (double)vorbis.SampleRate / SoundEngine.SoundRate;
            var j = Math.Min((int)at, samples.Length - 2);
            var t = (float)(at - j);
            resampled[i] = samples[j] + (samples[j + 1] - samples[j]) * t;
        }
        return resampled;
    }
}
