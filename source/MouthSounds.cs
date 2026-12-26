using System;
using System.Collections.Generic;

namespace GrabbySlappy;

public sealed partial class Plugin {
    private (bool Sucks, bool Gags, float Volume, int Suck, int Gag, float GagVolume) BjSettingsOf(nint actor) =>
        MineFor(actor) ? (config.BjSucks, config.BjGags, config.BjVolume, config.BjSuckSound, config.BjGagSound, config.BjGagVolume) : StyleFor(actor)?.Bj ?? (false, false, 0f, 0, 0, 0f);

    // (the mouth's sounds to pick from - the first: picked by each stroke, as fast as it comes and the voice's sort)
    internal static readonly string[] BjSuckNames = { "Match the stroke", "Succ", "Wet Suck", "Suck", "Male Gag Suck #1", "Male Gag Suck #2" };
    private static readonly string[] BjSuckFamilies = { "", "suck_succ", "suck_wet", "suck_plain", "suck_male_1", "suck_male_2" };
    internal static readonly string[] BjGagNames = { "Match the stroke", "Small Gag", "Fast Gag", "Medium Gag", "Slow Gag", "Fast Glucks", "Male Gag Suck #1", "Male Gag Suck #2" };
    private static readonly string[] BjGagFamilies = { "", "gag_small", "gag_fast", "gag_medium", "gag_slow", "gag_gluck", "suck_male_1", "suck_male_2" };

    // (the sounds from a mouth: one at a time from each, a breath between)
    private readonly Dictionary<nint, (double BusyUntil, string Last)> mouthSounds = ByAddress.Map<(double BusyUntil, string Last)>();

    /// <summary>(The bone update) a stroke into a mouth turned back - as deep as it went, as fast as it came: the one
    /// giving maybe moans, and the mouth sucks - or, past where the throat starts, gags (the one with it in their mouth:
    /// their sounds, their voice's sort).</summary>
    private void MouthStroke(nint from, nint on, float speed, float inside) => mouthStrokes.Enqueue((from, on, speed, inside));
    // (inside NaN: a lick - Oral.cs)
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint From, nint On, float Speed, float Inside)> mouthStrokes = new();

    /// <summary>(UI, every frame) the strokes since: their sounds.</summary>
    private void UpdateMouthSounds() {
        var now = clock.Elapsed.TotalSeconds;
        while(mouthStrokes.TryDequeue(out var s)) {
            var prop = ToyStandInActor(s.From);   // (the test prop: no moans from it, not counted)
            if(float.IsNaN(s.Inside)) {
                // (a lick: the one licked moans, the licker's face goes with it - a wet sound now and then, as loud as the
                // licker set it; nothing counted)
                if(!prop) MoanImpact(s.From, s.On, s.Speed);
                FaceImpact(s.On, s.Speed * 0.5f);
                if(!ObjectAlive(s.On) || DrawnLalafell(s.On)) continue;
                var lickVolume = OralSetOf(s.On).LickVolume;
                if(lickVolume <= 0.001f || !soundPlayer.DpsHeard(s.On) || (mouthSounds.TryGetValue(s.On, out var licked) && now < licked.BusyUntil) || random.NextDouble() > 0.7) continue;
                var (lickFamily, lickTakes) = (KissPacks[1].Family, KissPacks[1].Takes);
                var lickName = $"{lickFamily}_{random.Next(1, lickTakes + 1)}";
                if(lickName == licked.Last && lickTakes > 1) lickName = $"{lickFamily}_{random.Next(1, lickTakes + 1)}";
                var lickLength = soundPlayer.Clip(lickName) is { Length: > 0 } lickClip ? lickClip.Length / (double)SoundRate : 0.5;
                mouthSounds[s.On] = (now + Math.Min(lickLength, 0.9) + 0.05, lickName);
                ByAddress.MakeRoom(mouthSounds, 32);
                soundPlayer.Play(lickName, HeadWorld(s.On), Math.Clamp(lickVolume, 0f, 2f) * (0.85f + 0.3f * random.NextSingle()), fx: PlapSettingsOf(s.On).Echo, source: s.On, dps: true, far: HeardWithin(mainConfig.MouthFar, 10f));
                continue;
            }
            if(!prop) MoanImpact(s.From, s.On, s.Speed, Math.Clamp(s.Inside / .16f, 0, 1));
            FaceImpact(s.On, s.Speed * 0.7f);
            if(!prop && mainConfig.StatsOn && SelfActor() is { } counting) {   // (sucks: given - your mouth; received - into theirs)
                if(s.On == counting.Address) { config.StatSucksGiven++; statsUnsaved = true; }
                if(s.From == counting.Address) { config.StatSucksTaken++; statsUnsaved = true; }
            }
            if(!ObjectAlive(s.On) || DrawnLalafell(s.On)) continue;
            var (sucks, gags, suckVolume, suckPick, gagPick, gagVolume) = BjSettingsOf(s.On);
            sucks &= suckVolume > 0.001f;
            gags &= gagVolume > 0.001f;
            if((!sucks && !gags) || !soundPlayer.DpsHeard(s.On)) continue;
            if(mouthSounds.TryGetValue(s.On, out var was) && now < was.BusyUntil) continue;
            var deep = s.Inside >= ThroatDepthsFor(s.On).From;
            var gag = gags && deep && (!sucks || random.NextDouble() < 0.75);
            if(!gag && !sucks) continue;
            if(random.NextDouble() > (gag ? 0.85 : 0.7)) continue;
            string[] families;
            if(gag && gagPick > 0 && gagPick < BjGagFamilies.Length) families = new[] { BjGagFamilies[gagPick] };
            else if(!gag && suckPick > 0 && suckPick < BjSuckFamilies.Length) families = new[] { BjSuckFamilies[suckPick] };
            else if(VoiceMaleOf(s.On)) families = new[] { "suck_male_1", "suck_male_2" };
            else if(gag) families = s.Speed > 0.9f ? new[] { "gag_gluck", "gag_fast" } : s.Speed > 0.5f ? new[] { "gag_fast", "gag_medium" } : s.Speed > 0.25f ? new[] { "gag_medium", "gag_small" } : new[] { "gag_slow", "gag_small" };
            else families = s.Speed > 0.5f ? new[] { "suck_wet", "suck_plain" } : new[] { "suck_succ", "suck_wet", "suck_plain" };
            var family = families[random.Next(families.Length)];
            var takes = MoanTakes(family);
            if(takes == 0) continue;
            var name = $"{family}_{random.Next(1, takes + 1)}";
            if(name == was.Last && takes > 1) name = $"{family}_{random.Next(1, takes + 1)}";
            var length = soundPlayer.Clip(name) is { Length: > 0 } clip ? clip.Length / (double)SoundRate : 0.5;
            // (a long one cut short of the next stroke: no more than most of a second over it)
            mouthSounds[s.On] = (now + Math.Min(length, 0.9) + 0.05, name);
            ByAddress.MakeRoom(mouthSounds, 32);
            soundPlayer.Play(name, HeadWorld(s.On), Math.Clamp(gag ? gagVolume : suckVolume, 0f, 2f) * (0.85f + 0.3f * random.NextSingle()), fx: PlapSettingsOf(s.On).Echo, source: s.On, far: HeardWithin(mainConfig.MouthFar, 10f));
        }
    }
}
