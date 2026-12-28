using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// What props are heard doing: a lighter struck and shut, smoke breathed out - in a man's breath or a softer one, by the body
// they've on (as it's drawn: Glamourer's, a pair's as they have it) - bottles and cans opened, bites, things put down. And what goes on for
// as long as it's done: pouring, the last of a drink up a straw.
/// <param name="on">They're to be heard (the settings).</param>
internal sealed class PropSounds(PropsSeen seen, SoundEngine sounds, PropSounds.Room room, Func<bool> on, Random chance) {
    /// <summary>How a sound gets to be heard from where it is.</summary>
    /// <param name="Allow">Whose it is may be heard, and in which channel.</param>
    /// <param name="Volume">How loud all of it is: ours, the game's.</param>
    /// <param name="From">How much there's left of it from there, and from which side.</param>
    /// <param name="Clip">A sound's own samples, once they're read.</param>
    internal sealed record Room(Plays Play, Allows Allow, Func<float> Volume, Hears From, Func<string, float[]?> Clip);
    internal delegate void Plays(string name, Vector3 at, float volume, float far, nint source);
    internal delegate bool Allows(nint source, out PairChannel? channel);
    internal delegate float Hears(Vector3? at, float? far, out float pan, out float? heard);

    // (how loud, and how far from the camera there's anything of it: a breath only right by them, a lighter's clink across a table)
    private const float BreathLoud = .30f, BreathTo = 5, ClinkLoud = .45f, ClinkTo = 11;
    private const int RpCrunches = 11, RpPuts = 5;

    /// <summary>Something that's heard once, there.</summary>
    internal void Once(string name, Vector3 at, float loud, float far) { if(on()) room.Play(name, at, loud, far, 0); }

    /// <summary>(The bone update) what the scene has to be heard.</summary>
    internal void Hear(PropScene scene) {
        foreach(var (actor, what, at, of) in scene.Sounds) {
            if(SoundOf(what, of, DrawnFemale((nint)actor), chance) is not { } s) continue;
            // (nobody looking at them: from where they are)
            var from = seen.Unseen((nint)actor) && Root((nint)actor, out var stands, out _, out var tall) ? stands + Vector3.UnitY * (1.4f * tall.Y) : at;
            room.Play(s.Name, from, s.Loud * (.92f + .16f * chance.NextSingle()), s.Far, (nint)actor);
        }
        GoesOn(scene);
    }

    /// <summary>Which sound that is, how loud, how far. Null: none.</summary>
    private static (string Name, float Loud, float Far)? SoundOf(string what, string of, bool soft, Random chance) => what switch {
        "strike" or "match" or "torch" => ("rp_lighter_strike", ClinkLoud, ClinkTo),
        "close" or "snip" => ("rp_lighter_close", ClinkLoud, ClinkTo),
        "fizz" => ("rp_fw_light", .30f, 12),
        "ice" => ($"rp_ice_{chance.Next(1, 4)}", .26f, 7),
        "breath" => (soft ? "rp_exhale_soft" : "rp_exhale_male", BreathLoud, BreathTo),
        "can" => ("rp_open_can", .20f, 7.5f),
        "pop" => ("rp_open_beer", .24f, 7.5f),
        "unscrew" => (of == "rp_water" ? "rp_unscrew_plastic_1" : "rp_unscrew_glass_1", .13f, 6),
        "unscrewed" => (of == "rp_water" ? "rp_unscrew_plastic_2" : "rp_unscrew_glass_2", .13f, 6),
        "flick" when PropScene.ScrewsOff(of) => (of == "rp_water" ? "rp_unscrew_plastic_3" : "rp_unscrew_glass_3", .13f, 6),
        "uncork" or "flick" => (of switch { "rp_decanter" => "rp_open_stopper", "rp_winebottle" or "rp_champagne" => "rp_open_cork", _ => "rp_open_bottle" }, .22f, 8),
        "lid" => of switch { "rp_pizzabox" => ("rp_open_pizza", .22f, 6.5f), "rp_cigarbox" => ("rp_open_cigarbox", .22f, 6.5f), _ => null },
        "bite" => of switch {
            "rp_apple" => ("rp_bite_apple", .14f, 6),
            "rp_crisp" or "rp_popcorn_bit" or "rp_cookie" or "rp_taco" or "rp_chocolate" => ($"rp_bite_crunchy_{chance.Next(1, RpCrunches + 1)}", of is "rp_popcorn_bit" or "rp_chocolate" ? .08f : .12f, 6),
            _ => null,   // (what's soft: nothing to hear)
        },
        "put" => PutSound(of) switch { 2 => ("rp_put_glass", .22f, 7), 1 => ($"rp_put_{chance.Next(1, RpPuts + 1)}", .16f, 6.5f), _ => null },
        _ => null,
    };
    /// <summary>Put down: glass and china 2, what else has some weight 1, what has none 0.</summary>
    private static int PutSound(string type) => type switch {
        "rp_togo" or "rp_water" => 1,
        "rp_ashtray" => 2,
        _ when type.StartsWith("rp_can_", StringComparison.Ordinal) => 1,
        "rp_rocks" or "rp_shot" or "rp_highball" or "rp_martini" or "rp_coupe" or "rp_wine" or "rp_bottle" or "rp_decanter" or "rp_vodka" or "rp_whiskey" or "rp_liqueur" or "rp_sake" or "rp_winebottle" or "rp_champagne" or "rp_mug" or "rp_cup" or
            "rp_espresso" or "rp_teacup" or "rp_latte" or "rp_iced" or "rp_soda" or "rp_shake" or "rp_coffeepot" or "rp_teapot" or "rp_milkjug" or "rp_beer_amber" or "rp_beer_lager" or "rp_syrup" or "rp_juice" => 2,
        "rp_ashtray_big" or "rp_shaker" or "rp_cigarbox" or "rp_pizzabox" or "rp_dumbbell" or "rp_mic" or "rp_pressmic" or "rp_newscam" or "rp_lighter" or "rp_torch" or "rp_pistol" or "rp_vape" or "rp_vapepen" or "rp_cutter" or "rp_matchbox" or
            "rp_lipstick" or "rp_apple" or "rp_bubbles" => 1,
        _ when type.StartsWith("rp_six_", StringComparison.Ordinal) => 1,
        _ => 0,
    };

    // ---------------------------------------------------------------- what goes on as long as it's done

    /// <summary>One wanted now. (Said every frame: not said any more, it fades out)</summary>
    private readonly record struct Sounding(string Name, Vector3 At, float Loud, float Far, nint Source, long Seen);
    private readonly ConcurrentDictionary<(long Id, string Name), Sounding> going = new();
    private readonly Dictionary<(long Id, string Name), SoundLoop> loops = new();

    /// <summary>(Said every frame) something that goes on sounding there: a fuse, a kart.</summary>
    internal void Goes(long id, string name, Vector3 at, float loud, float far, nint source) { if(on()) going[(id, name)] = new(name, at, loud, far, source, Environment.TickCount64); }

    private void GoesOn(PropScene scene) {
        if(!on()) return;
        var now = Environment.TickCount64;
        void Goes(long id, string name, Vector3 at, float loud, float far, long source) { if(loud > .004f) going[(id, name)] = new(name, at, loud, far, (nint)source, now); }
        // (into the glass: that's where it's heard. Hot, it sounds duller)
        foreach(var pour in scene.Pours)
            if(seen.Props.Find(pour.From, out var from) && seen.Props.Find(pour.To, out var into) && pour.Rate > 1)
                Goes(pour.From, from.P.Heat > .35f ? "rp_pour_hot_loop" : "rp_pour_loop", into.DrawnAt != default ? into.DrawnAt : into.P.Grip.At, .20f * Math.Clamp(.55f + pour.Rate / 90, .5f, 1), 7, from.P.Owner);
        foreach(var item in seen.Props.All) {
            var p = item.P;
            if(!p.Busy || item.Hidden) continue;
            if(Slurps(p) is var much and > 0) Goes(p.Id, "rp_slurp_loop", item.DrawnAt != default ? item.DrawnAt : p.Grip.At, .20f * much, 6, p.Owner);
        }
    }
    /// <summary>Up a straw: hardly heard while there's plenty, all of it at the end of the glass.</summary>
    private static float Slurps(Prop p) => !p.ByStraw || !p.AtLips || p.Near < .9f || p.Fill <= .002f ? 0 : .22f + .78f * (1 - Math.Clamp((p.Fill - .06f) / .16f, 0, 1));

    /// <summary>(The UI, every frame) those going on: begun, as loud as they are from here, let fade.</summary>
    internal void Loops() {
        if(going.IsEmpty && loops.Count == 0) return;
        var now = Environment.TickCount64;
        foreach(var (key, s) in going) {
            if(now - s.Seen > 180) { going.TryRemove(key, out _); if(loops.Remove(key, out var over)) over.End(); continue; }
            if(sounds.Hush.Se || !on() || !room.Allow(s.Source, out var channel)) { if(loops.Remove(key, out var not)) not.End(); continue; }
            var gain = s.Loud * room.Volume() * room.From(s.At, s.Far, out var pan, out _);
            if(loops.TryGetValue(key, out var loop) && sounds.Goes(loop)) { loop.Is(gain, pan); continue; }
            if(gain <= .001f || LoopClip(s.Name) is not { } clip) continue;
            if(sounds.Begin(clip, Random.Shared.Next(clip.Length), gain, pan, channel) is { } begun) loops[key] = begun;
        }
        foreach(var (key, loop) in loops) if(!going.ContainsKey(key)) { loop.End(); loops.Remove(key); }
    }

    /// <summary>A clip made to go round: its end gone over into its beginning.</summary>
    private float[]? LoopClip(string name) {
        var round = name + " round";
        if(sounds.Clips.Known(round) is { } known) return known;
        if(room.Clip(name) is not { } clip) return null;
        sounds.Clips.Keep(round, clip = GoesRound(clip));
        return clip;
    }
    private static float[] GoesRound(float[] clip) {
        var over = Math.Min(SoundRate / 8, clip.Length / 3);
        if(over < 8) return clip;
        var round = clip[over..];
        for(var i = 0; i < over; i++) {
            var (come, goes) = MathF.SinCos(MathF.PI / 2 * (i + .5f) / over);
            round[round.Length - over + i] = round[round.Length - over + i] * goes + clip[i] * come;
        }
        return round;
    }
}
