using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GrabbySlappy;

// Sounds: short clips built into the plugin (Sounds/*.wav, embedded in the dll), mixed and played by the plugin
// itself (NAudio) - quieter with distance, panned left / right as seen from the camera, and as loud as the game's own
// sound effects are set (master x sound effects volume). Asked for from anywhere (the bone update too); played from the
// UI thread.
public sealed partial class Plugin {
    private readonly Dictionary<string, float[]> soundClips = new();
    private readonly ConcurrentQueue<(string Name, Vector3? At, float Volume, float Offset, bool Fx, bool Voice, float? Far, nint Source)> soundQueue = new();
    private IWavePlayer? soundOut;
    private volatile bool soundOutStopped;     // (the device changed or went away: opened again on the next sound)
    private string soundDeviceId = string.Empty;          // (the device our sounds go to now - none: the plain output)
    private volatile string soundDeviceWanted = string.Empty;   // (the device the game's sound is on, as last found)
    private double soundDeviceCheckedAt = -10;
    private volatile bool soundDeviceChecking;
    private volatile bool soundDeviceWatchOff;   // (looking for the game's device: off - Wine, or it failed once)

    private static bool? onWine;
    /// <summary>Running under Wine / Proton (Linux, the Steam Deck): its ntdll has wine_get_version.</summary>
    private static bool RunningOnWine {
        get {
            if(onWine is { } known) return known;
            var wine = false;
            // (its ntdll's own export - hidden by some Wine builds: then its registry key, or the variables it's started with)
            try { var ntdll = GetModuleHandleW("ntdll.dll"); wine = ntdll != 0 && GetProcAddress(ntdll, "wine_get_version") != 0; } catch(Exception) { }
            try { wine |= RegistryKeyExists(HkeyCurrentUser, "Software\\Wine") || RegistryKeyExists(HkeyLocalMachine, "Software\\Wine"); } catch(Exception) { }
            try { wine |= !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINEPREFIX")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINELOADER")); } catch(Exception) { }
            onWine = wine;
            return wine;
        }
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    internal static extern nint GetModuleHandleW(string name);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Ansi, ExactSpelling = true)]
    internal static extern nint GetProcAddress(nint module, string name);
    private static readonly nint HkeyCurrentUser = unchecked((nint)(int)0x80000001), HkeyLocalMachine = unchecked((nint)(int)0x80000002);
    [System.Runtime.InteropServices.DllImport("advapi32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    internal static extern int RegOpenKeyExW(nint key, string subKey, uint options, uint desired, out nint result);
    [System.Runtime.InteropServices.DllImport("advapi32.dll")]
    internal static extern int RegCloseKey(nint key);
    internal static bool RegistryKeyExists(nint root, string path) {
        if(RegOpenKeyExW(root, path, 0, 0x20019 /* KEY_READ */, out var key) != 0) return false;
        RegCloseKey(key);
        return true;
    }
    private MixingSampleProvider? soundMixer;
    private const int SoundRate = 44100;

    /// <summary>Play a sound (by file name, no extension) - at a spot in the world (null: as if in your ears), from
    /// <paramref name="offset"/> seconds into it.
    /// <paramref name="voice"/>: as loud as the game's voices are set (the moans) - anything else, its sound effects.
    /// <paramref name="dps"/>: a DPS sound whatever its name says (the licks: kisses' wet ones).</summary>
    private void PlaySound(string name, Vector3? at = null, float volume = 1, float offset = 0, bool fx = false, bool voice = false, bool dps = false, float? far = null, nint source = 0) {
        if(!(dps ? config.SoundDps : SoundKindOn(name))) return;
        if(!dps && LeashSound(name)) {
            if(!config.SoundChainMoving && name.StartsWith("chain_soft_", StringComparison.Ordinal)) return;   // (the clink while it swings: its own switch)
            volume *= Math.Clamp(config.SoundLeashVolume, 0f, 2f);
        }
        soundQueue.Enqueue((name, at, volume, offset, fx, voice, far, source));
    }

    /// <summary>Its kind turned on (Settings, Sound): by the sound's name - slaps, the leash's chains / clips / plugs,
    /// kisses; everything else is the DPS's (moans, impacts, sucks, gags).</summary>
    private bool SoundKindOn(string name) {
        if(name.StartsWith("slap_", StringComparison.Ordinal)) return config.SoundSlaps;
        if(LeashSound(name)) return config.SoundLeash;
        if(name.StartsWith("kiss_", StringComparison.Ordinal)) return config.SoundKiss;
        if(name.StartsWith("heart", StringComparison.Ordinal)) return true;   // (the climax heartbeat: its own setting)
        if(name.StartsWith("rp_", StringComparison.Ordinal)) return config.RpSounds;   // (props: Settings, Sound)
        if(name == "shutter") return true;   // (the phone's camera)
        return config.SoundDps;
    }

    /// <summary>The leash's own sounds: its chain's, its clip's, a plug's.</summary>
    internal static bool LeashSound(string name) =>
        name.StartsWith("chain_", StringComparison.Ordinal) || name.StartsWith("clip_", StringComparison.Ordinal) || name.StartsWith("plug_", StringComparison.Ordinal);

    /// <summary>A DPS sound of this one's (their moan, the impact or the sucks on them) heard: other people's turned off
    /// (Settings, Sound) - only those of the scene you're in: you, the ones in a DPS with you, the ones in a DPS with
    /// them, and so on. GPose: all (only you pose those). (The bone update too: the arrays as they are now, read once.)</summary>
    private bool DpsSoundHeard(nint owner) {
        if(config.SoundDpsOthers || Client.IsGPosing) return true;
        if(SelfActor() is not { } self) return false;
        if(owner == self.Address) return true;
        var dps = dpsNow;
        var strokes = handStrokesNow;
        using var lent = Spare.Set(out HashSet<nint> scene);
        scene.Add(self.Address);
        // (from you out, one DPS at a time - till nobody more joins)
        for(var grew = true; grew;) {
            grew = false;
            foreach(var (from, on, _, _) in dps) grew |= Joins(scene, from, on);
            foreach(var (from, on, _, _) in strokes) grew |= Joins(scene, from, on);
        }
        return scene.Contains(owner);
        static bool Joins(HashSet<nint> scene, nint a, nint b) => scene.Contains(a) ? scene.Add(b) : scene.Contains(b) && scene.Add(a);
    }

    /// <summary>One of several takes, at random (e.g. "chain_soft" -> chain_soft_1 .. _5).</summary>
    private void PlaySoundOf(string family, int takes, Vector3? at = null, float volume = 1, nint source = 0) =>
        PlaySound($"{family}_{random.Next(1, takes + 1)}", at, volume, source: source);

    /// <summary>Every frame (UI): what was asked for, started.</summary>
    private void UpdateSounds() {
        UpdateSoundReverb();
        SoundDeviceWatch();
        UpdateSoundHush();
        SweepPairAudio();
        while(soundQueue.TryDequeue(out var s)) {
            try {
                if(AllowSound(s.Source, out var channel))
                    StartSound(s.Name, s.At, s.Volume, s.Offset, s.Fx, s.Voice, s.Far, channel);
            }
            catch(Exception ex) { SoundFailed(ex); }
        }
        while(demoQueue.TryDequeue(out var d)) {
            if(soundHush.Se) continue;
            try {
                if(AllowSound(d.Source, out var channel))
                    StartClip(d.Clip, d.At, d.Volume, 0f, d.Fx, false, d.Far, channel);
            }
            catch(Exception ex) { SoundFailed(ex); }
        }
    }

    /// <summary>One couldn't be played: the output closed, and opened anew a few seconds on (EnsureSoundOut). Said once each time.</summary>
    private void SoundFailed(Exception ex) {
        var now = clock.Elapsed.TotalSeconds;
        if(soundOutFailedAt >= 0 && now - soundOutFailedAt < SoundAgainAfter) return;
        soundOutFailedAt = now;
        Log.Error(ex, $"Sound playback failed - tried again in {SoundAgainAfter} s.");
        StopSounds();
    }

    private void StartSound(string name, Vector3? at, float volume, float offset, bool fx, bool voice, float? far, PairChannel? channel) {
        if(voice ? soundHush.Voice : soundHush.Se) return;   // (tabbed out, and the game's quiet there too: not played at all)
        var clip = SoundClip(name);
        if(clip == null) return;
        StartClip(clip, at, volume, offset, fx, voice, far, channel);
    }

    /// <summary>A clip played: <paramref name="far"/> - heard up to this far from the camera (null: as set, Sound).</summary>
    private void StartClip(float[] clip, Vector3? at, float volume, float offset, bool fx, bool voice, float? far, PairChannel? channel) {
        if(!EnsureSoundOut()) return;
        var gain = volume * config.SoundVolume * GameSoundVolume(voice);
        var pan = 0f;
        float? heard = null;
        if(at is { } spot && CameraPosition(out var camera)) {
            // (quieter with distance: full within a tenth of the set distance, nothing past it - 1.5 m and 15 m by default)
            var distance = Vector3.Distance(camera, spot);
            heard = distance;
            var heardTo = far ?? Math.Clamp(config.SoundDistance, 5f, 35f);
            if(far == null) {
                var near = heardTo * 0.1f;
                gain *= Math.Clamp(1 - (distance - near) / (heardTo - near), 0, 1);
            } else {
                // (set for its kind: full only right up close, then dropping off quickly - half by a quarter of the way,
                // gone at the distance)
                var near = MathF.Min(1f, heardTo * 0.15f);
                var left = Math.Clamp(1 - (distance - near) / MathF.Max(heardTo - near, 0.01f), 0f, 1f);
                gain *= left * left;
            }
            if(GameGui.WorldToScreen(spot, out var onScreen)) {
                var width = Dalamud.Bindings.ImGui.ImGui.GetMainViewport().Size.X;
                if(width > 0) pan = Math.Clamp((onScreen.X / width) * 2 - 1, -1, 1) * Math.Clamp(config.SfxPan, 0f, 1f);
            }
        }
        if(gain <= 0.001f) return;
        // (the room: duller and more reverb further off - the DPS impacts, or every sound)
        var (smooth, send) = fx || (config.SfxAll && config.RoomEcho) ? SoundRoom(heard) : (1f, 0f);
        soundMixer!.AddMixerInput(new SoundVoice(clip, (int)(offset * SoundRate), gain, pan, soundHush, voice, smooth, channel));
        if(send > 0f && soundReverb is { } reverb && reverb.Wet > 0f) reverb.Input.AddMixerInput(new SoundSend(clip, (int)(offset * SoundRate), gain * send, smooth, soundHush, voice, channel));
    }

    // ---- tabbed out: as the game's own sound does (System Configuration, Sound: play sounds while window is inactive)
    private readonly SoundHush soundHush = new();

    /// <summary>Which sounds are silent right now - read by the sounds already playing too (on the output's thread).</summary>
    internal sealed class SoundHush {
        public volatile bool Se, Voice;
    }

    /// <summary>Every frame (UI): the game not in front, and it keeps its master or this kind of sound quiet when it isn't
    /// (its own boxes, ticked: played in the background) - ours quiet too, the ones already playing as well.</summary>
    private void UpdateSoundHush() {
        if(GameInFront()) { soundHush.Se = soundHush.Voice = false; return; }
        var master = GameSoundsAlways("IsSoundAlways");
        soundHush.Se = !master || !GameSoundsAlways("IsSoundSeAlways");
        soundHush.Voice = !master || !GameSoundsAlways("IsSoundVoiceAlways");
    }

    /// <summary>One of the game's "play while inactive" boxes ticked - yes if it can't be read.</summary>
    internal static bool GameSoundsAlways(string option) {
        try { return !GameConfig.System.TryGet(option, out bool always) || always; } catch(Exception) { return true; }
    }

    /// <summary>The game's own loudness (master x sound effects - or x voice, for the moans; 0..1, and nothing if either's
    /// muted in the game) - 1 if it can't be read.</summary>
    private float GameSoundVolume(bool voice = false) {
        try {
            float v = 1;
            if(GameConfig.System.TryGet("SoundMaster", out uint master)) v *= master / 100f;
            if(GameConfig.System.TryGet("IsSndMaster", out bool masterOff) && masterOff) return 0;
            if(GameConfig.System.TryGet(voice ? "SoundVoice" : "SoundSe", out uint part)) v *= part / 100f;
            if(GameConfig.System.TryGet(voice ? "IsSndVoice" : "IsSndSe", out bool partOff) && partOff) return 0;
            return Math.Clamp(v, 0, 1);
        } catch(Exception) { return 1; }
    }

    // (a game controller's own audio - a DualSense's speaker and haptics, an Xbox pad's headset jack: the game plays
    // there too, but it's not where its sound is - never followed)
    private static readonly string[] ControllerWords = { "wireless controller", "dualsense", "dualshock", "controller", "xbox", "gamepad", "haptic" };
    private static System.Collections.Generic.HashSet<string>? controllerDevices;
    private static DateTime controllerDevicesAt;

    /// <summary>The output devices that are game controllers (by their names) - looked up again a minute on at most.</summary>
    internal static System.Collections.Generic.HashSet<string> ControllerSoundDevices() {
        if(controllerDevices != null && (DateTime.UtcNow - controllerDevicesAt).TotalSeconds < 60) return controllerDevices;
        var found = new System.Collections.Generic.HashSet<string>();
        try {
            using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            foreach(var device in devices.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active)) {
                try {
                    var name = (device.FriendlyName + " " + device.DeviceFriendlyName).ToLowerInvariant();
                    foreach(var word in ControllerWords) if(name.Contains(word)) { found.Add(device.ID); break; }
                } catch(Exception) { }
                finally { device.Dispose(); }
            }
        } catch(Exception) { }
        controllerDevicesAt = DateTime.UtcNow;
        return controllerDevices = found;
    }

    /// <summary>Every few seconds (off the game's thread): which output the game's own sound is on - our sounds go there
    /// too. Moved since (the Windows default switched, or the game set to another device in Windows' per-app settings):
    /// opened again there on the next sound.</summary>
    private void SoundDeviceWatch() {
        if(soundDeviceWatchOff) return;
        // (Wine / Proton: its audio lacks what's needed to look - and Linux's own sound moves us with the game anyway)
        if(RunningOnWine) { soundDeviceWatchOff = true; return; }
        var now = clock.Elapsed.TotalSeconds;
        if(now - soundDeviceCheckedAt < 3 || soundDeviceChecking) return;
        soundDeviceCheckedAt = now;
        soundDeviceChecking = true;
        var current = soundDeviceId;
        System.Threading.Tasks.Task.Run(() => {
            try {
                var controllers = ControllerSoundDevices();
                var wanted = FindGameSoundDevice(current, controllers);
                soundDeviceWanted = wanted;
                // (playing on a controller already - an older build followed the game onto it: off it)
                if(soundOut != null && current.Length > 0 && controllers.Contains(current)) soundOutStopped = true;
                else if(soundOut != null && current.Length > 0 && wanted.Length > 0 && wanted != current) {
                    if(LoggingOn) Log.Debug($"[sound] the game's sound moved to another device - following it");
                    soundOutStopped = true;
                }
            } catch(Exception ex) {
                // (once is enough: not looked for again this session - the default device it is)
                soundDeviceWatchOff = true;
                soundDeviceWanted = string.Empty;
                Log.Warning($"[sound] couldn't look for the game's output ({ex.Message}) - using the default device from now on");
            } finally { soundDeviceChecking = false; }
        });
    }

    private const int SoundAgainAfter = 5;   // (seconds)
    private double soundOutFailedAt = -1;   // (no output could be opened, or it failed, last: when - tried again a few seconds on)

    /// <summary>The output open - false: there's none to open now (headphones off, say).</summary>
    private bool EnsureSoundOut() {
        if(soundOut != null && !soundOutStopped) return true;
        if(soundOutFailedAt >= 0 && clock.Elapsed.TotalSeconds - soundOutFailedAt < SoundAgainAfter) return false;
        if(soundOut != null) StopSounds();
        soundOutStopped = false;
        soundMixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(SoundRate, 2)) { ReadFully = true };
        soundReverb = new SoundReverb();
        UpdateSoundReverb();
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
            if(LoggingOn) Log.Warning($"[sound] low-delay output couldn't open ({ex.Message}) - the plain one used");
        }
        soundDeviceId = string.Empty;
        try {
            StartOut(new WaveOutEvent { DesiredLatency = 90, NumberOfBuffers = 3 }, soundMixer);
            return true;
        } catch(Exception ex) {
            if(soundOutFailedAt < 0) Log.Warning($"[sound] no output could be opened ({ex.Message}) - tried again every few seconds");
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

    private void StopSounds() {
        var player = soundOut;
        soundOut = null;   // (first: stopped by us isn't stopped by itself)
        try { player?.Stop(); player?.Dispose(); } catch(Exception) { }
        soundMixer = null;
        soundReverb = null;
    }

    /// <summary>A clip's samples (mono, 44.1 kHz), read from the dll once.</summary>
    private int slapTakes = -1;

    /// <summary>How many slap takes the plugin carries (slap_1 .. slap_N).</summary>
    private int SlapTakes() {
        if(slapTakes >= 0) return slapTakes;
        var names = new HashSet<string>(typeof(Plugin).Assembly.GetManifestResourceNames());
        slapTakes = 0;
        while(names.Contains($"GrabbySlappy.Sounds.slap_{slapTakes + 1}.wav")) slapTakes++;
        return slapTakes;
    }

    private float[]? SoundClip(string name) {
        if(soundClips.TryGetValue(name, out var known)) return known;
        // (a take out of a voice's file: that's read in the background first - till then there's nothing to play)
        if(name.LastIndexOf('_') is > 0 and var cut && MoanCues.ContainsKey(name[..cut]) && !MoanReady(name[..cut])) return null;
        return ReadOnce.Of(soundClips, name, ReadClip, ex => Log.Warning($"[sound] {name} can't be read, left out: {ex.Message}"));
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
            } else samples = OggClip(name) ?? MoanSlice(name);
            if(samples == null) Log.Warning($"[sound] no sound called {name}");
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
}
