using System;
using System.Diagnostics;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GrabbySlappy;

/// <summary>What plays our sounds: the output, what's mixed into it, the clips. What is played, how loud and whose settings those are: Sounds.cs.</summary>
internal sealed class SoundEngine(Stopwatch clock, SoundClips clips) {
    internal readonly SoundClips Clips = clips;
    private IWavePlayer? soundOut;
    private volatile bool soundOutStopped;     // (the device changed or went away: opened again on the next sound)
    private string soundDeviceId = string.Empty;          // (the device our sounds go to now - none: the plain output)
    private volatile string soundDeviceWanted = string.Empty;   // (the device the game's sound is on, as last found)
    private double soundDeviceCheckedAt = -10;
    private volatile bool soundDeviceChecking;
    private readonly Retry soundDeviceRest = new();   // (looking for the game's device failed: left alone for a while)
    internal MixingSampleProvider? soundMixer;
    internal SoundReverb? soundReverb;
    internal const int SoundRate = 44100;

    /// <summary>One couldn't be played: the output closed, and opened anew a few seconds on (EnsureSoundOut). Said once each time.</summary>
    internal void SoundFailed(Exception ex) {
        var now = clock.Elapsed.TotalSeconds;
        if(soundOutFailedAt >= 0 && now - soundOutFailedAt < SoundAgainAfter) return;
        soundOutFailedAt = now;
        Log.Error(ex, $"Sound playback failed - tried again in {SoundAgainAfter} s.");
        StopSounds();
    }

    internal readonly SoundHush soundHush = new();

    /// <summary>Which sounds are silent right now - read by the sounds already playing too (on the output's thread).</summary>
    internal sealed class SoundHush {
        public volatile bool Se, Voice;
    }

    /// <summary>Every few seconds (off the game's thread): which output the game's own sound is on - our sounds go there
    /// too. Moved since (the Windows default switched, or the game set to another device in Windows' per-app settings):
    /// opened again there on the next sound.</summary>
    internal void SoundDeviceWatch() {
        // (Wine / Proton: its audio lacks what's needed to look - and Linux's own sound moves us with the game anyway)
        if(AudioSessions.RunningOnWine) return;
        var now = clock.Elapsed.TotalSeconds;
        if(now - soundDeviceCheckedAt < 3 || soundDeviceChecking || soundDeviceRest.Rests(now)) return;
        soundDeviceCheckedAt = now;
        soundDeviceChecking = true;
        var current = soundDeviceId;
        Background.Run("game's sound device", _ => {
            try {
                var controllers = AudioSessions.ControllerSoundDevices();
                var wanted = AudioSessions.FindGameSoundDevice(current, controllers);
                soundDeviceWanted = wanted;
                // (playing on a controller already - an older build followed the game onto it: off it)
                if(soundOut != null && current.Length > 0 && controllers.Contains(current)) soundOutStopped = true;
                else if(soundOut != null && current.Length > 0 && wanted.Length > 0 && wanted != current) {
                    if(LoggingOn) Log.Debug($"[sound] the game's sound moved to another device - following it");
                    soundOutStopped = true;
                }
            } catch(Exception ex) {
                soundDeviceWanted = string.Empty;   // (the default device meanwhile)
                Log.Warning($"[sound] couldn't look for the game's output ({ex}) - the default device for {soundDeviceRest.Failed(clock.Elapsed.TotalSeconds):0} s");
            } finally { soundDeviceChecking = false; }
        });
    }

    private const int SoundAgainAfter = 5;   // (seconds)
    private double soundOutFailedAt = -1;   // (no output could be opened, or it failed, last: when - tried again a few seconds on)

    /// <summary>The output open - false: there's none to open now (headphones off, say).</summary>
    internal bool EnsureSoundOut() {
        if(soundOut != null && !soundOutStopped) return true;
        if(soundOutFailedAt >= 0 && clock.Elapsed.TotalSeconds - soundOutFailedAt < SoundAgainAfter) return false;
        if(soundOut != null) StopSounds();
        soundOutStopped = false;
        soundMixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 2)) { ReadFully = true };
        soundReverb = new SoundReverb();
        soundMixer.AddMixerInput(soundReverb);
        // (the low-delay way: one shared stream on the default device, ~30 ms - the old output lagged a tenth of a second
        // behind the hit. Mixed at the device's own rate, so Windows needn't convert it. Can't be opened: the old way)
        // (on the device the game's sound is on - found every few seconds; not found yet: the Windows default)
        try {
            using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            NAudio.CoreAudioApi.MMDevice? device = null;
            var wanted = soundDeviceWanted;
            if(wanted.Length > 0) {
                try { device = devices.GetDevice(wanted); if(device.State != NAudio.CoreAudioApi.DeviceState.Active) device = null; } catch(Exception) { device = null; }
            }
            device ??= devices.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
            soundDeviceId = device.ID;
            var rate = device.AudioClient.MixFormat.SampleRate;
            ISampleProvider feed = soundMixer;
            if(rate > 0 && rate != SoundRate) feed = new WdlResamplingSampleProvider(feed, rate);
            StartOut(new WasapiOut(device, NAudio.CoreAudioApi.AudioClientShareMode.Shared, true, 30), feed);
            return true;
        } catch(Exception ex) {
            Log.Warning($"[sound] low-delay output couldn't open ({ex}) - the plain one used");
        }
        soundDeviceId = string.Empty;
        try {
            StartOut(new WaveOutEvent { DesiredLatency = 90, NumberOfBuffers = 3 }, soundMixer);
            return true;
        } catch(Exception ex) {
            if(soundOutFailedAt < 0) Log.Warning($"[sound] no output could be opened ({ex}) - tried again every few seconds");
            soundOutFailedAt = clock.Elapsed.TotalSeconds;
            StopSounds();
            return false;
        }
    }

    /// <summary>This output is ours from before it plays: one that stops by itself right away was missed, and stayed open and silent. (It stops
    /// on a thread of its own.) Stopped within a few seconds: it's no good now, and left alone for as long as one that couldn't be opened.</summary>
    private void StartOut(IWavePlayer player, ISampleProvider feed) {
        var from = clock.Elapsed.TotalSeconds;
        soundOutStopped = false;
        soundOut = player;
        player.PlaybackStopped += (_, _) => {
            if(!ReferenceEquals(soundOut, player)) return;
            var now = clock.Elapsed.TotalSeconds;
            if(now - from < SoundAgainAfter) soundOutFailedAt = now;
            soundOutStopped = true;
        };
        try {
            player.Init(feed);
            player.Play();
        } catch(Exception) {
            soundOut = null;
            try { player.Dispose(); } catch(Exception) { }
            throw;
        }
        if(!soundOutStopped) soundOutFailedAt = -1;
    }

    internal void StopSounds() {
        var player = soundOut;
        soundOut = null;   // (first: stopped by us isn't stopped by itself)
        try { player?.Stop(); player?.Dispose(); } catch(Exception) { }
        soundMixer = null;
        soundReverb = null;
    }

    /// <summary>One clip playing: mono into stereo, with its loudness and pan.</summary>
    internal sealed class SoundVoice : ISampleProvider {
        private readonly float[] clip;
        private int at;
        private readonly float left, right, smooth;
        private readonly SoundHush hush;
        private readonly bool voice;
        private float low;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 2);

        private readonly PairChannel? channel;
        public SoundVoice(float[] clip, int start, float gain, float pan, SoundHush hush, bool voice, float smooth, PairChannel? channel) {
            this.channel = channel;
            this.clip = clip;
            this.smooth = smooth;
            this.hush = hush;
            this.voice = voice;
            at = Math.Clamp(start, 0, clip.Length);
            // (equal power pan)
            var angle = (pan + 1) * MathF.PI / 4;
            left = gain * MathF.Cos(angle) * 1.414f * 0.7071f;
            right = gain * MathF.Sin(angle) * 1.414f * 0.7071f;
        }

        public int Read(float[] buffer, int offset, int count) {
            if(channel?.Stopped == true) return 0;
            var frames = Math.Min(count / 2, clip.Length - at);
            // (hushed: still running on, silent - back where it would be once it's heard again)
            var on = (voice ? hush.Voice : hush.Se) ? 0f : 1f;
            var audible = false;
            for(var i = 0; i < frames; i++) {
                var s = smooth >= 1f ? clip[at + i] : (low += (clip[at + i] - low) * smooth);
                audible |= s != 0;
                buffer[offset + i * 2] = s * left * on;
                buffer[offset + i * 2 + 1] = s * right * on;
            }
            if(channel != null && audible && on > 0) channel.Heard(frames);
            at += frames;
            return frames * 2;   // (0 once done: the mixer drops it)
        }
    }

    // One channel per audible pair. Audio callbacks never touch game objects or settings.
    internal sealed class PairChannel(bool direct) {
        public readonly bool Direct = direct;
        public volatile bool Stopped;
        private long until;
        public readonly long Created = Environment.TickCount64;
        public long Until => Volatile.Read(ref until);
        public void Heard(int frames) {
            var end = Environment.TickCount64 + (frames * 1000L + SoundRate - 1) / SoundRate;
            if(end > Until) Volatile.Write(ref until, end);
        }
    }
}
