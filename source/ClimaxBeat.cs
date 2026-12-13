using System;

namespace GrabbySlappy;

// (Off for now: not called, its sounds not in the dll.) The climax heartbeat, in your ears from the moment the heart's clicked: in a DPS the whole climax - quickening as it
// builds, pounding as you come, slowing and fading as you rest. Everyone in the DPS with you hears their own (their
// plugin plays the climax with you - its sound as they've picked it). Alone (the heart's Cum): while you come and a little
// after. Nothing sent of its own.
public sealed partial class Plugin {
    // (how many takes each heartbeat has - heart{n}_1 .. heart{n}_{takes})
    internal static readonly int[] HeartbeatTakes = { 15, 19, 54, 8, 4, 29, 6, 12, 10 };
    private const double BeatAfter = 4.0;                    // (s: alone, it keeps going once you're done - slowing, fading)
    private const double BeatCalm = 0.75, BeatFast = 0.4, BeatSlow = 0.85;   // (s between beats: starting / coming / at the end)
    private double beatUntil = -100, beatNext, beatCalmFrom;

    internal Settings MainSettings => mainConfig;

    /// <summary>(Every frame, UI) the heartbeat: through the climax sequence - or, the heart's Cum, while you come.</summary>
    private void UpdateClimaxBeat() {
        var which = mainConfig.ClimaxSound;
        if(which < 1 || which > HeartbeatTakes.Length || SelfLalafell) { beatUntil = -100; return; }
        var now = clock.Elapsed.TotalSeconds;
        float gap, loud;
        if(SequenceOn) {
            // (the sequence: building up to coming, coming, then resting - quiet by the time it's back at it)
            var t = now - seqAt;
            double build = 0, came = 0, rest = 0;
            var i = 0;
            for(; i < TestSequence.Length && TestSequence[i].Mode != 2; i++) build += TestSequence[i].Length;
            if(i < TestSequence.Length) came = TestSequence[i].Length;
            if(i + 1 < TestSequence.Length) rest = TestSequence[i + 1].Length;
            if(t > build + came + rest) return;
            if(t < build) { var k = (float)(t / Math.Max(build, 0.1)); gap = (float)(BeatCalm + (BeatFast - BeatCalm) * k); loud = 0.55f + 0.45f * k; }
            else if(t < build + came) { gap = (float)BeatFast * 0.95f; loud = 1f; }
            else { var k = (float)((t - build - came) / Math.Max(rest, 0.1)); gap = (float)(BeatFast + (BeatSlow - BeatFast) * k); loud = 1f - 0.85f * k; }
            beatUntil = -100;
        } else {
            // (alone - the heart's Cum: while you come and a little after)
            if(ClimaxOn || ReceiverClimaxOn) {
                if(now > beatUntil) beatNext = now;
                beatUntil = now + BeatAfter;
                beatCalmFrom = now;
            }
            if(now >= beatUntil) return;
            var calm = (float)Math.Clamp((now - beatCalmFrom) / BeatAfter, 0, 1);
            gap = (float)(BeatFast + (BeatSlow - BeatFast) * calm);
            loud = 1f - 0.85f * calm;
        }
        if(now < beatNext) return;
        PlaySound($"heart{which}_{random.Next(1, HeartbeatTakes[which - 1] + 1)}", null, loud);
        beatNext = now + gap * (0.95 + 0.1 * random.NextDouble());
    }

    /// <summary>One beat of a heartbeat - to hear what it sounds like (the setting picked).</summary>
    internal void HeartbeatPreview(int which) {
        if(which >= 1 && which <= HeartbeatTakes.Length) PlaySound($"heart{which}_{random.Next(1, HeartbeatTakes[which - 1] + 1)}");
    }
}
