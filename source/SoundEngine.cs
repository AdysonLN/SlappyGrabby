using System;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace GrabbySlappy;

/// <summary>What plays our sounds: the output, what's mixed into it, the clips. What is played, how loud and whose settings those are: Sounds.cs.
/// The output is looked for, opened and let go of beside the frames (it takes as long as the driver likes); all of this class is the game's
/// thread's, and what's done elsewhere is handed over in Step. No game in here (tests/Sound).</summary>
/// <param name="now">Seconds.</param>
/// <param name="where">(Beside the frame) which device the game's sound is on, told the one ours is on (empty: none, or not known) - and whether ours has to leave that.</param>
/// <param name="say">Something didn't work: what, and what was thrown. Any thread.</param>
/// <param name="ways">The ways to an output, the best first.</param>
internal sealed class SoundEngine(Func<double> now, SoundClips clips, Func<string, (string Device, bool Leave)> where, Action<string, Exception> say, params SoundOutput.Way[] ways) {
    internal const int SoundRate = 44100;
    internal readonly SoundClips Clips = clips;

    private const double AgainAfter = 5, LookEvery = 3, WaitForLook = 1;   // (seconds)
    private readonly SoundOutput.Way[] ways = ways;
    private SoundOutput? output;   // (whole, or not there)
    private Task<SoundOutput?>? opening;
    private readonly Retry rest = new(AgainAfter, AgainAfter);   // (none could be opened, or it failed: left alone for a while)
    private bool said;   // (that none could be opened: once, till one plays for a while)
    private sealed record Found(string Ours, string Device, bool Leave, Exception? Failed = null);
    private Task<Found>? looking;
    private double lookedAt = double.NegativeInfinity;
    private readonly Retry lookRest = new();
    private readonly Retry moved = new(LookEvery);   // (left a device for another: the next move waits, longer each time. With sound of the game's process on two of them it's the other one's turn each time, ours being on this one)
    private string device = string.Empty;   // (the one the game's sound is on, as last found - empty: the default)

    /// <summary>Which sounds are silent right now - read by the sounds already playing too (on the output's thread).</summary>
    internal readonly SoundHush Hush = new();
    internal sealed class SoundHush {
        public volatile bool Se, Voice;
    }

    /// <summary>There's an output to play on. What's asked for while there's none isn't played later either.</summary>
    internal bool Ready => output != null;

    /// <summary>Every frame: an output open, and on the device the game's sound is on. (It's opened before anything is asked for: the first sound
    /// would be lost to the opening.)</summary>
    internal void Step(ReverbSet reverb) {
        var at = now();
        TakeFound(at);
        if(looking == null && at - lookedAt >= LookEvery && !lookRest.Rests(at)) {
            lookedAt = at;
            looking = Look(output?.Device ?? string.Empty);
        }
        if(output is { Stopped: true } gone) {
            // (the device went away. Within a few seconds of opening: it's no good now)
            if(at - gone.Since < AgainAfter) rest.Failed(at);
            Drop(at);
        }
        if(output == null) TakeOpened(at);
        if(output == null && opening == null && !rest.Rests(at) && (looking == null || at - lookedAt > WaitForLook)) opening = Open(device, said);
        output?.Reverb.Set(reverb);
    }

    private Task<Found> Look(string ours) => Background.Run("game's sound device", _ => {
        try { var (to, leave) = where(ours); return new Found(ours, to, leave); }
        catch(Exception ex) { return new Found(ours, string.Empty, false, ex); }   // (the default device meanwhile)
    });

    private void TakeFound(double at) {
        if(looking is not { IsCompleted: true } done) return;
        looking = null;
        if(!done.IsCompletedSuccessfully) return;   // (unloading)
        var found = done.Result;
        device = found.Device;
        if(found.Failed is { } ex) say(FormattableString.Invariant($"couldn't look for the game's output - the default device for {lookRest.Failed(at):0} s"), ex);
        if(!found.Leave || output?.Device != found.Ours || moved.Rests(at)) return;
        moved.Failed(at);
        Drop(at);
    }

    private Task<SoundOutput?> Open(string to, bool quiet) => Background.Run("sound output", _ => {
        foreach(var way in ways)
            try { return new SoundOutput(way, to); }
            catch(Exception ex) { if(!quiet) say(way == ways[^1] ? "no output could be opened - tried again every few seconds" : "low-delay output couldn't open - the plain one used", ex); }
        return null;
    });

    private void TakeOpened(double at) {
        if(opening is not { IsCompleted: true } done) return;
        opening = null;
        if(done.IsCompletedSuccessfully && done.Result is { } made) {
            made.Since = at;
            output = made;
            return;
        }
        said = true;
        rest.Failed(at);
    }

    private void Drop(double at) {
        if(output is not { } old) return;
        output = null;
        if(at - old.Since >= AgainAfter) said = false;
        Background.Surely("sound output let go of", old.LetGo);
    }

    /// <summary>A clip played, from this many seconds into it.</summary>
    /// <param name="smooth">How much of its highs are left (1: all).</param>
    /// <param name="send">How much of it goes into the reverb.</param>
    internal void Play(float[] clip, float from, float gain, float pan, bool voice, float smooth, float send, PairChannel? channel) {
        if(output is not { } to || !float.IsFinite(gain) || !float.IsFinite(pan)) return;   // (its place isn't one: the reverb would never get over it)
        var start = (int)(from * SoundRate);
        to.Mixer.AddMixerInput(new SoundVoice(clip, start, gain, pan, Hush, voice, smooth, channel));
        if(send > 0f && to.Reverb.Wet > 0f) to.Reverb.Input.AddMixerInput(new SoundSend(clip, start, gain * send, smooth, Hush, voice, channel));
    }

    /// <summary>Something couldn't be played: the output let go of, and opened anew a few seconds on. False: it's resting for that already.</summary>
    internal bool Failed() {
        var at = now();
        if(rest.Rests(at)) return false;
        rest.Failed(at);
        Drop(at);
        return true;
    }

    /// <summary>Unloading: the output let go of, and the one being opened as soon as it is.</summary>
    internal void Stop() {
        var (last, begun) = (output, opening);
        output = null;
        opening = null;
        Background.Surely("sound output let go of", () => {
            last?.LetGo();
            if(begun is { IsCompletedSuccessfully: true }) begun.Result?.LetGo();
        }, begun);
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
                var s = smooth >= 1f ? clip[at + i] : (low = SoundReverb.Audible(low + (clip[at + i] - low) * smooth));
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
