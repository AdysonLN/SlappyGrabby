using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// What props are heard doing: a lighter struck and shut, smoke breathed out - in a man's breath or a softer one, by the body
// they've on (as it's drawn: Glamourer's, a pair's as they have it) - bottles and cans opened, bites, things put down. And what goes on for
// as long as it's done: pouring, the last of a drink up a straw.
internal sealed partial class PropEffects {
    // (how loud, and how far from the camera there's anything of it: a breath only right by them, a lighter's clink across a table)
    private const float RpBreathLoud = .30f, RpBreathTo = 5, RpClinkLoud = .45f, RpClinkTo = 11;
    private const int RpCrunches = 11, RpPuts = 5;

    internal void RpHear(PropScene scene) {
        foreach(var (actor, what, at, of) in scene.Sounds) {
            if(RpSoundOf(what, of, DrawnFemale((nint)actor), rpAir) is not { } s) continue;
            // (nobody looking at them: from where they are)
            var from = RpUnseen((nint)actor) && Root((nint)actor, out var stands, out _, out var tall) ? stands + Vector3.UnitY * (1.4f * tall.Y) : at;
            PlaySound(s.Name, from, s.Loud * (.92f + .16f * rpAir.NextSingle()), far: s.Far, source: (nint)actor);
        }
        RpGoesOn(scene);
    }

    /// <summary>Which sound that is, how loud, how far. Null: none.</summary>
    private static (string Name, float Loud, float Far)? RpSoundOf(string what, string of, bool soft, Random chance) => what switch {
        "strike" or "match" or "torch" => ("rp_lighter_strike", RpClinkLoud, RpClinkTo),
        "close" or "snip" => ("rp_lighter_close", RpClinkLoud, RpClinkTo),
        "breath" => (soft ? "rp_exhale_soft" : "rp_exhale_male", RpBreathLoud, RpBreathTo),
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
        "put" => RpPutSound(of) switch { 2 => ("rp_put_glass", .22f, 7), 1 => ($"rp_put_{chance.Next(1, RpPuts + 1)}", .16f, 6.5f), _ => null },
        _ => null,
    };
    /// <summary>Put down: glass and china 2, what else has some weight 1, what has none 0.</summary>
    private static int RpPutSound(string type) => type switch {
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
    private readonly record struct RpSounding(string Name, Vector3 At, float Loud, float Far, nint Source, long Seen);
    private readonly ConcurrentDictionary<(long Id, string Name), RpSounding> rpGoing = new();
    private readonly Dictionary<(long Id, string Name), SoundLoop> rpLoops = new();

    private void RpGoesOn(PropScene scene) {
        if(!config.RpSounds) return;
        var now = Environment.TickCount64;
        void Goes(long id, string name, Vector3 at, float loud, float far, long source) { if(loud > .004f) rpGoing[(id, name)] = new(name, at, loud, far, (nint)source, now); }
        // (into the glass: that's where it's heard. Hot, it sounds duller)
        foreach(var pour in scene.Pours)
            if(rpItems.TryGetValue(pour.From, out var from) && rpItems.TryGetValue(pour.To, out var into) && pour.Rate > 1)
                Goes(pour.From, from.P.Heat > .35f ? "rp_pour_hot_loop" : "rp_pour_loop", into.DrawnAt != default ? into.DrawnAt : into.P.Grip.At, .20f * Math.Clamp(.55f + pour.Rate / 90, .5f, 1), 7, from.P.Owner);
        foreach(var item in rpItems.Values) {
            var p = item.P;
            if(!p.Busy || item.Hidden) continue;
            if(RpSlurps(p) is var much and > 0) Goes(p.Id, "rp_slurp_loop", item.DrawnAt != default ? item.DrawnAt : p.Grip.At, .20f * much, 6, p.Owner);
        }
    }
    /// <summary>Up a straw: hardly heard while there's plenty, all of it at the end of the glass.</summary>
    private static float RpSlurps(Prop p) => !p.ByStraw || !p.AtLips || p.Near < .9f || p.Fill <= .002f ? 0 : .22f + .78f * (1 - Math.Clamp((p.Fill - .06f) / .16f, 0, 1));

    /// <summary>(The UI, every frame) those going on: begun, as loud as they are from here, let fade.</summary>
    internal void UpdateRpLoops() {
        if(rpGoing.IsEmpty && rpLoops.Count == 0) return;
        var now = Environment.TickCount64;
        foreach(var (key, s) in rpGoing) {
            if(now - s.Seen > 180) { rpGoing.TryRemove(key, out _); if(rpLoops.Remove(key, out var over)) over.End(); continue; }
            if(sounds.Hush.Se || !config.RpSounds || !AllowSound(s.Source, out var channel)) { if(rpLoops.Remove(key, out var not)) not.End(); continue; }
            var gain = s.Loud * config.SoundVolume * GameSoundVolume() * SoundFrom(s.At, s.Far, out var pan, out _);
            if(rpLoops.TryGetValue(key, out var loop) && sounds.Goes(loop)) { loop.Is(gain, pan); continue; }
            if(gain <= .001f || RpLoopClip(s.Name) is not { } clip) continue;
            if(sounds.Begin(clip, random.Next(clip.Length), gain, pan, channel) is { } begun) rpLoops[key] = begun;
        }
        List<(long, string)>? gone = null;
        foreach(var (key, loop) in rpLoops) if(!rpGoing.ContainsKey(key)) { loop.End(); (gone ??= new()).Add(key); }
        if(gone != null) foreach(var key in gone) rpLoops.Remove(key);
    }

    /// <summary>A clip made to go round: its end gone over into its beginning.</summary>
    private float[]? RpLoopClip(string name) {
        var round = name + " round";
        if(sounds.Clips.Known(round) is { } known) return known;
        if(SoundClip(name) is not { } clip) return null;
        sounds.Clips.Keep(round, clip = GoesRound(clip));
        return clip;
    }
    internal static float[] GoesRound(float[] clip) {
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
