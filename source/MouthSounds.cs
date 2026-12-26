using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// What a mouth does besides opening: sucking, gagging and licking are heard, counted, and felt by the two.
/// <param name="licks">How loud someone's licks are.</param>
/// <param name="standIn">It's a toy held in somebody's place: nobody's to moan.</param>
/// <param name="hit">Someone's face is told of an impact on them: how fast.</param>
internal sealed class MouthSounds(ActorSettings whose, OpenMouths mouths, Voices voices, Plaps plaps, Sounds sounds, Tally tally, Func<nint, float> licks, Func<nint, bool> standIn, Action<nint, float> hit) {
    private (bool Sucks, bool Gags, float Volume, int Suck, int Gag, float GagVolume) SettingsOf(nint actor) =>
        whose.Mine(actor) && whose.Yours() is var set ? (set.BjSucks, set.BjGags, set.BjVolume, set.BjSuckSound, set.BjGagSound, set.BjGagVolume) : whose.StyleOf(actor)?.Mouth.Bj ?? (false, false, 0f, 0, 0, 0f);

    // (the mouth's sounds to pick from - the first: picked by each stroke, as fast as it comes and the voice's sort)
    internal static readonly string[] BjSuckNames = { "Match the stroke", "Succ", "Wet Suck", "Suck", "Male Gag Suck #1", "Male Gag Suck #2" };
    private static readonly string[] BjSuckFamilies = { "", "suck_succ", "suck_wet", "suck_plain", "suck_male_1", "suck_male_2" };
    internal static readonly string[] BjGagNames = { "Match the stroke", "Small Gag", "Fast Gag", "Medium Gag", "Slow Gag", "Fast Glucks", "Male Gag Suck #1", "Male Gag Suck #2" };
    private static readonly string[] BjGagFamilies = { "", "gag_small", "gag_fast", "gag_medium", "gag_slow", "gag_gluck", "suck_male_1", "suck_male_2" };

    // (the sounds from a mouth: one at a time from each, a breath between)
    private readonly Dictionary<nint, (double BusyUntil, string Last)> playing = ByAddress.Map<(double BusyUntil, string Last)>();

    /// <summary>(The bone update) a stroke into a mouth turned back - as deep as it went, as fast as it came: the one
    /// giving maybe moans, and the mouth sucks - or, past where the throat starts, gags (the one with it in their mouth:
    /// their sounds, their voice's sort).</summary>
    internal void Stroke(nint from, nint on, float speed, float inside) => strokes.Enqueue((from, on, speed, inside));
    /// <summary>(The bone update) a lick (Oral.cs).</summary>
    internal void Lick(nint from, nint on, float speed) => strokes.Enqueue((from, on, speed, float.NaN));
    private readonly ConcurrentQueue<(nint From, nint On, float Speed, float Inside)> strokes = new();   // (inside NaN: a lick)

    /// <summary>A stroke into a mouth, or a lick (<paramref name="inside"/> NaN): the one giving or licked maybe moans, the face of the one
    /// whose mouth it is goes with it. (The test prop: no moans from it, not counted. Nor is a lick.)</summary>
    private void Felt(nint from, nint on, float speed, float inside) {
        var (prop, lick) = (standIn(from), float.IsNaN(inside));
        if(!prop) voices.Impact(from, on, speed, lick ? .5f : Math.Clamp(inside / .16f, 0, 1));
        hit(on, speed * (lick ? 0.5f : 0.7f));
        if(!prop && !lick) tally.Suck(from, on);
    }

    /// <summary>How long a sound is (s). One that isn't there yet: half a second.</summary>
    private double Length(string name) => sounds.Clip(name) is { Length: > 0 } clip ? clip.Length / (double)SoundRate : 0.5;

    private void Play(string name, nint on, float volume, bool dps) =>
        sounds.Play(name, Voices.HeadAt(on), Math.Clamp(volume, 0f, 2f) * (0.85f + 0.3f * random.NextSingle()), fx: plaps.Echo(on), dps: dps, far: Sounds.HeardWithin(whose.Yours().MouthFar, 10f), source: on);

    /// <summary>(UI, every frame) the strokes since: their sounds.</summary>
    internal void Update() {
        var now = clock.Elapsed.TotalSeconds;
        while(strokes.TryDequeue(out var s)) {
            Felt(s.From, s.On, s.Speed, s.Inside);
            if(!Presence.Has(s.On) || DrawnLalafell(s.On)) continue;
            if(float.IsNaN(s.Inside)) {
                // (a lick: a wet sound now and then, as loud as the licker set it)
                var lickVolume = licks(s.On);
                if(lickVolume <= 0.001f || !sounds.DpsHeard(s.On) || (playing.TryGetValue(s.On, out var licked) && now < licked.BusyUntil) || random.NextDouble() > 0.7) continue;
                var (_, lickFamily, lickTakes) = Kissing.Packs[1];
                var lickName = $"{lickFamily}_{random.Next(1, lickTakes + 1)}";
                if(lickName == licked.Last && lickTakes > 1) lickName = $"{lickFamily}_{random.Next(1, lickTakes + 1)}";
                var lickLength = Length(lickName);
                playing[s.On] = (now + Math.Min(lickLength, 0.9) + 0.05, lickName);
                ByAddress.MakeRoom(playing, 32);
                Play(lickName, s.On, lickVolume, dps: true);
                continue;
            }
            var (sucks, gags, suckVolume, suckPick, gagPick, gagVolume) = SettingsOf(s.On);
            sucks &= suckVolume > 0.001f;
            gags &= gagVolume > 0.001f;
            if((!sucks && !gags) || !sounds.DpsHeard(s.On)) continue;
            if(playing.TryGetValue(s.On, out var was) && now < was.BusyUntil) continue;
            var deep = s.Inside >= mouths.ThroatDepthsFor(s.On).From;
            var gag = gags && deep && (!sucks || random.NextDouble() < 0.75);
            if(!gag && !sucks) continue;
            if(random.NextDouble() > (gag ? 0.85 : 0.7)) continue;
            string[] families;
            if(gag && gagPick > 0 && gagPick < BjGagFamilies.Length) families = new[] { BjGagFamilies[gagPick] };
            else if(!gag && suckPick > 0 && suckPick < BjSuckFamilies.Length) families = new[] { BjSuckFamilies[suckPick] };
            else if(voices.MaleOf(s.On)) families = new[] { "suck_male_1", "suck_male_2" };
            else if(gag) families = s.Speed > 0.9f ? new[] { "gag_gluck", "gag_fast" } : s.Speed > 0.5f ? new[] { "gag_fast", "gag_medium" } : s.Speed > 0.25f ? new[] { "gag_medium", "gag_small" } : new[] { "gag_slow", "gag_small" };
            else families = s.Speed > 0.5f ? new[] { "suck_wet", "suck_plain" } : new[] { "suck_succ", "suck_wet", "suck_plain" };
            var family = families[random.Next(families.Length)];
            var takes = VoiceTakes.Count(family);
            if(takes == 0) continue;
            var name = $"{family}_{random.Next(1, takes + 1)}";
            if(name == was.Last && takes > 1) name = $"{family}_{random.Next(1, takes + 1)}";
            var length = Length(name);
            // (a long one cut short of the next stroke: no more than most of a second over it)
            playing[s.On] = (now + Math.Min(length, 0.9) + 0.05, name);
            ByAddress.MakeRoom(playing, 32);
            Play(name, s.On, gag ? gagVolume : suckVolume, dps: false);
        }
    }
}
