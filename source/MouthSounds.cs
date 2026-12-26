using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// What a mouth is heard doing: sucking, gagging, licking.
internal sealed class MouthSounds(WhoseSettings whose, OpenMouths mouths, MouthSounds.Others others) {
    /// <param name="Felt">What else a stroke or a lick does to the two (inside NaN: a lick).</param>
    /// <param name="Of">How someone's to be heard.</param>
    /// <param name="Length">How long a sound is (s). Null: it isn't there.</param>
    internal sealed record Others(Action<nint, nint, float, float> Felt, Func<nint, Heard> Of, Func<string, double?> Length, Plays Play);
    /// <param name="Any">Their DPS sounds are heard at all.</param>
    /// <param name="Licks">How loud their licks are.</param>
    /// <param name="Male">Their voice's sort.</param>
    /// <param name="At">Where their head is.</param>
    internal readonly record struct Heard(bool Any, float Licks, bool Male, bool Echo, Vector3? At);
    internal delegate void Plays(string name, Vector3? at, float volume, bool fx, float far, nint source, bool dps);

    private (bool Sucks, bool Gags, float Volume, int Suck, int Gag, float GagVolume) SettingsOf(nint actor) =>
        whose.Mine(actor) && whose.Yours() is var set ? (set.BjSucks, set.BjGags, set.BjVolume, set.BjSuckSound, set.BjGagSound, set.BjGagVolume) : whose.Style(actor)?.Bj ?? (false, false, 0f, 0, 0, 0f);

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

    /// <summary>(UI, every frame) the strokes since: their sounds.</summary>
    internal void Update() {
        var now = clock.Elapsed.TotalSeconds;
        while(strokes.TryDequeue(out var s)) {
            others.Felt(s.From, s.On, s.Speed, s.Inside);
            if(!Presence.Has(s.On) || DrawnLalafell(s.On)) continue;
            var heard = others.Of(s.On);
            if(float.IsNaN(s.Inside)) {
                // (a lick: a wet sound now and then, as loud as the licker set it)
                var lickVolume = heard.Licks;
                if(lickVolume <= 0.001f || !heard.Any || (playing.TryGetValue(s.On, out var licked) && now < licked.BusyUntil) || random.NextDouble() > 0.7) continue;
                var (_, lickFamily, lickTakes) = KissPacks[1];
                var lickName = $"{lickFamily}_{random.Next(1, lickTakes + 1)}";
                if(lickName == licked.Last && lickTakes > 1) lickName = $"{lickFamily}_{random.Next(1, lickTakes + 1)}";
                var lickLength = others.Length(lickName) ?? 0.5;
                playing[s.On] = (now + Math.Min(lickLength, 0.9) + 0.05, lickName);
                ByAddress.MakeRoom(playing, 32);
                others.Play(lickName, heard.At, Math.Clamp(lickVolume, 0f, 2f) * (0.85f + 0.3f * random.NextSingle()), heard.Echo, HeardWithin(whose.Yours().MouthFar, 10f), s.On, dps: true);
                continue;
            }
            var (sucks, gags, suckVolume, suckPick, gagPick, gagVolume) = SettingsOf(s.On);
            sucks &= suckVolume > 0.001f;
            gags &= gagVolume > 0.001f;
            if((!sucks && !gags) || !heard.Any) continue;
            if(playing.TryGetValue(s.On, out var was) && now < was.BusyUntil) continue;
            var deep = s.Inside >= mouths.ThroatDepthsFor(s.On).From;
            var gag = gags && deep && (!sucks || random.NextDouble() < 0.75);
            if(!gag && !sucks) continue;
            if(random.NextDouble() > (gag ? 0.85 : 0.7)) continue;
            string[] families;
            if(gag && gagPick > 0 && gagPick < BjGagFamilies.Length) families = new[] { BjGagFamilies[gagPick] };
            else if(!gag && suckPick > 0 && suckPick < BjSuckFamilies.Length) families = new[] { BjSuckFamilies[suckPick] };
            else if(heard.Male) families = new[] { "suck_male_1", "suck_male_2" };
            else if(gag) families = s.Speed > 0.9f ? new[] { "gag_gluck", "gag_fast" } : s.Speed > 0.5f ? new[] { "gag_fast", "gag_medium" } : s.Speed > 0.25f ? new[] { "gag_medium", "gag_small" } : new[] { "gag_slow", "gag_small" };
            else families = s.Speed > 0.5f ? new[] { "suck_wet", "suck_plain" } : new[] { "suck_succ", "suck_wet", "suck_plain" };
            var family = families[random.Next(families.Length)];
            var takes = MoanTakes(family);
            if(takes == 0) continue;
            var name = $"{family}_{random.Next(1, takes + 1)}";
            if(name == was.Last && takes > 1) name = $"{family}_{random.Next(1, takes + 1)}";
            var length = others.Length(name) ?? 0.5;
            // (a long one cut short of the next stroke: no more than most of a second over it)
            playing[s.On] = (now + Math.Min(length, 0.9) + 0.05, name);
            ByAddress.MakeRoom(playing, 32);
            others.Play(name, heard.At, Math.Clamp(gag ? gagVolume : suckVolume, 0f, 2f) * (0.85f + 0.3f * random.NextSingle()), heard.Echo, HeardWithin(whose.Yours().MouthFar, 10f), s.On, dps: false);
        }
    }
}
