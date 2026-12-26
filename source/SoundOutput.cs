using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GrabbySlappy;

/// <summary>One output that plays, with all that goes into it: made whole beside the frame, or not at all.</summary>
internal sealed class SoundOutput {
    /// <summary>A way to an output: given the device wanted (empty: the default) and what's to be played, what plays it, what to feed that, and the
    /// device it's on (empty: not known).</summary>
    internal delegate (IWavePlayer Player, ISampleProvider Feed, string Device) Way(string wanted, ISampleProvider mixed);

    internal readonly MixingSampleProvider Mixer = new(WaveFormat.CreateIeeeFloatWaveFormat(SoundEngine.SoundRate, 2)) { ReadFully = true };
    internal readonly SoundReverb Reverb = new();
    internal readonly string Device;
    /// <summary>When it was taken into use.</summary>
    internal double Since;
    private readonly IWavePlayer player;
    private volatile bool stopped;

    /// <summary>It has stopped by itself: the device changed, or went away. (Or by us, but then nobody asks any more.)</summary>
    internal bool Stopped => stopped;

    /// <param name="last">What all of it goes through at the end, given the mix. Null: nothing.</param>
    internal SoundOutput(Way way, string wanted, Func<ISampleProvider, ISampleProvider>? last = null) {
        Mixer.AddMixerInput(Reverb);
        (player, var feed, Device) = way(wanted, last == null ? Mixer : last(Mixer));
        player.PlaybackStopped += (_, _) => stopped = true;   // (before it plays: one that stops right away would be missed, and stay open and silent)
        try {
            player.Init(feed);
            player.Play();
        } catch(Exception) {
            LetGo();
            throw;
        }
    }

    /// <summary>Waits for the driver.</summary>
    internal void LetGo() {
        try { player.Stop(); } catch(Exception) { }
        try { player.Dispose(); } catch(Exception) { }
    }

    /// <summary>The low-delay way: one shared stream, ~30 ms - the plain one lags a tenth of a second behind the hit. Mixed at the device's own rate,
    /// so Windows needn't convert it. On the wanted device, or the Windows default if that isn't there now.</summary>
    internal static (IWavePlayer, ISampleProvider, string) LowDelay(string wanted, ISampleProvider mixed) {
        using var devices = new MMDeviceEnumerator();
        MMDevice? device = null;
        if(wanted.Length > 0) {
            try { device = devices.GetDevice(wanted); if(device.State != DeviceState.Active) device = null; } catch(Exception) { device = null; }
        }
        device ??= devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var rate = device.AudioClient.MixFormat.SampleRate;
        if(rate > 0 && rate != SoundEngine.SoundRate) mixed = new WdlResamplingSampleProvider(mixed, rate);
        return (new WasapiOut(device, AudioClientShareMode.Shared, true, 30), mixed, device.ID);
    }

    /// <summary>The plain way, for when that one can't be opened.</summary>
    internal static (IWavePlayer, ISampleProvider, string) Plain(string wanted, ISampleProvider mixed) =>
        (new WaveOutEvent { DesiredLatency = 90, NumberOfBuffers = 3 }, mixed, string.Empty);
}
