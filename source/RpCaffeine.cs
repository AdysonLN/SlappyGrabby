using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// How much caffeine there is in you: what it's made of, how it comes on and goes off, what it does to a body and to your own screen.
// Nothing of the game in here. The bodies: RpJittery.cs, the screen: Aftertouch's Mood.hlsl.
internal sealed class RpCaffeine {
    internal const float Most = 1200;                          // (milligrams: past that it's no stronger)
    private float cup, blood;
    internal float Mg => blood;
    internal float Level => Of(blood);

    /// <summary>0 to 1: next to nothing after one coffee, half way after three, nearly all of it after six.</summary>
    internal static float Of(float mg) => mg <= 40 ? 0 : 1 - MathF.Exp(-MathF.Pow((mg - 40) / 360, 1.7f));
    internal static string? Name(float level) => level switch { < .03f => null, < .20f => "wide awake", < .48f => "wired", < .80f => "jittery", _ => "shaking" };

    internal void Drank(float mg) => cup = MathF.Min(cup + MathF.Max(0, mg), Most);
    /// <summary>Clear water, so much of a bottle of it: a whole one, and it's all gone.</summary>
    internal void Water(float bottle) {
        var left = MathF.Max(0, bottle) * 1.25f * Most;
        var first = MathF.Min(cup, left); cup -= first;
        blood = MathF.Max(0, blood - (left - first));
    }
    internal void Clear() => cup = blood = 0;
    internal void Set(float mg) => (cup, blood) = (0, Math.Clamp(mg, 0, Most));
    /// <param name="off">How fast it goes: 1 - a cup of coffee gone in about a quarter of an hour; 0 - never.</param>
    internal void Step(float dt, float off) {
        var more = cup * (1 - MathF.Exp(-dt / 30)); cup -= more;
        blood = Math.Clamp(blood + more - dt * off * (.06f + blood / 1200), 0, Most);
        if(cup < .05f) cup = 0;
    }

    // ---- the body. All of it from the time and who it is, as the drunk's sway is: every screen works out the same by itself, nothing's
    // sent but how much. Every rate's fixed: only how far, and whether at all, goes by the level.
    internal readonly record struct Jitters(
        Vector3 Chest, Vector3 Neck, Vector3 Head,             // (degrees: pitch, yaw, roll)
        Vector3 HandLeft, Vector3 HandRight,                   // (degrees: in the forearm's way, up and down, sideways)
        Vector2 Shoulders,                                     // (degrees up: left, right)
        Vector2 Heels,                                         // (0 to 1: how far off the floor)
        Vector3 Hips,                                          // (metres)
        Vector2 Drums,                                         // (0 to 1: how much of a hand's fingers going)
        float Wide, float LidLeft, float LidRight);            // (the eyes: open wider; a lid down)

    private const double Tau = Math.PI * 2;
    private static float Sin(double t, float rate, float at = 0) => MathF.Sin((float)(t * rate * Tau % Tau) + at);
    private static float S(float a, float b, float x) { x = Math.Clamp((x - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Now and then, for a while: how much of it, 0 to 1. <paramref name="gate"/>: how many of them there are, 0 to 1.</summary>
    internal static float Bout(double t, uint seed, float every, float least, float most, float gate, float rise = .35f) {
        var n = Math.Floor(t / every); var k = seed * 193 + (uint)(long)n * 15731u;
        var share = S(0, .12f, gate - RpTipsy.Hash(k));        // (never on or off at once while the level goes by)
        if(share <= 0) return 0;
        var lasts = least + (most - least) * RpTipsy.Hash(k + 1);
        var at = (float)(t - n * every) - RpTipsy.Hash(k + 2) * MathF.Max(0, every - lasts);
        return at <= 0 || at >= lasts ? 0 : share * S(0, rise, at) * (1 - S(lasts - rise * 1.4f, lasts, at));
    }

    /// <summary>A look to there, all at once, and it stays: then somewhere else. Degrees: up and down, round.</summary>
    internal static Vector2 Look(double t, uint seed, float gate) {
        const double slot = .85;
        Vector2 To(double n) {
            var k = seed * 389 + (uint)(long)n * 28657u;
            // (as often as not it stays where it is: two of the same in a row. And back ahead of it the third time)
            var from = n; while(from > n - 3 && RpTipsy.Hash(seed * 389 + (uint)(long)from * 28657u + 7) < .45f) from--;
            k = seed * 389 + (uint)(long)from * 28657u;
            var much = S(0, .15f, gate - RpTipsy.Hash(k)) * (.35f + .65f * RpTipsy.Hash(k + 1));
            return new Vector2((RpTipsy.Hash(k + 2) - .55f) * 9, (RpTipsy.Hash(k + 3) - .5f) * 44) * much;
        }
        var n = Math.Floor(t / slot);
        Vector2 a = To(n - 1), b = To(n);
        var way = Vector2.Distance(a, b);
        var at = (float)(t - n * slot) - .32f * RpTipsy.Hash(seed * 7 + (uint)(long)n * 911u);
        var x = Math.Clamp(at / (.09f + .0035f * way), 0, 1);     // (the further, the longer it takes: a tenth of a second or two)
        return Vector2.Lerp(a, b, x * x * x * (x * (6 * x - 15) + 10));
    }

    /// <summary>A hand that won't hold still: small and fast, never the same for two seconds.</summary>
    private static Vector3 Tremble(double t, uint seed) {
        var swell = .62f + .38f * RpTipsy.Drift(t * .9, seed + 5);
        float At(float rate, uint k) => .60f * Sin(t, rate, k) + .40f * Sin(t, rate * 1.19f, k * 2.4f);
        return new Vector3(At(8.7f, seed % 7), At(9.6f, seed % 5 + 1), At(8.1f, seed % 11 + 2) * .7f) * swell;
    }

    /// <param name="drunk">With drink in them as well: the lids aren't held open as wide.</param>
    internal static Jitters Body(double t, uint seed, float level, float drunk = 0) {
        level = Math.Clamp(level, 0, 1);
        if(level < .02f) return default;
        float wired = S(.10f, .45f, level), shaky = S(.42f, .95f, level);
        // the hands: hardly to be seen when wired, plain to see at the end of it
        var tremble = .7f * wired + 2.8f * shaky;
        // a heel going up and down, a knee with it: one leg, for a while, then not - or the other. Never the both of them
        var restless = Bout(t, seed, 11, 4, 9, .95f * S(.12f, .65f, level)); var which = RpTipsy.Hash(seed * 47 + (uint)(long)Math.Floor(t / 11) * 6151u) < .5f;
        var heel = restless <= 0 ? 0 : restless * (.5f - .5f * Sin(t, which ? 5.1f : 4.6f)) * (.65f + .35f * shaky);
        // breath: quick and shallow, up in the shoulders
        var breath = Sin(t, .58f);
        // a start, now and then: at nothing
        var n = Math.Floor(t / 19); var h = seed * 61 + (uint)(long)n * 7177u;
        var since = (float)(t - n * 19) - RpTipsy.Hash(h) * 17;
        var start = since <= 0 || since > 1.2f ? 0 : S(0, .07f, since) * MathF.Exp(-MathF.Max(0, since - .07f) * 5.5f) * S(0, .2f, level - .62f - .25f * RpTipsy.Hash(h + 1));
        var often = .95f * S(.03f, .65f, level);
        Vector2 look = Look(t, seed + 17, often), late = Look(t - .07, seed + 17, often);
        var small = Tremble(t, seed + 90) * (.22f * shaky);
        // (what doesn't stand still: weight this way and that, quicker than anyone who's calm)
        var shift = new Vector3(RpTipsy.Drift(t * .55, seed + 61) * .010f, 0, RpTipsy.Drift(t * .43, seed + 62) * .005f) * wired;
        var up = 2.2f * wired + 4.2f * shaky + .8f * breath * wired + 7 * start;
        // the eyes: open, and one lid that jumps by itself
        float jump = 0; var tw = Bout(t, seed + 40, 9, .5f, 1.1f, .9f * S(.55f, .85f, level), .08f);
        if(tw > 0) jump = tw * S(.15f, .9f, .5f + .5f * Sin(t, 7.3f)) * .45f;
        var left = RpTipsy.Hash(seed * 3 + (uint)(long)Math.Floor(t / 9) * 401u) < .5f;
        // (blinks: quick ones, close together)
        var bn = Math.Floor(t / 1.7); var b = (float)(t - bn * 1.7) - RpTipsy.Hash(seed * 23 + (uint)(long)bn * 3571u) * 1.4f;
        var blink = b <= 0 || b > .16f ? 0 : S(0, .05f, b) * (1 - S(.07f, .16f, b)) * wired;
        return new(
            new Vector3(-.5f * wired + .8f * breath * wired - 2.5f * start, late.Y * .10f, 0) + small * .5f,
            new Vector3(late.X * .35f, late.Y * .30f, 0) + small,
            new Vector3(look.X * .65f - 4 * start, look.Y * .62f, look.Y * -.05f) + small,
            Tremble(t, seed) * tremble, Tremble(t + 100, seed + 3) * tremble,
            new Vector2(up, up), which ? new Vector2(heel, 0) : new Vector2(0, heel), shift,
            new Vector2(Bout(t, seed + 21, 8, 1.5f, 4, .7f * S(.25f, .8f, level)), Bout(t, seed + 27, 8, 1.5f, 4, .7f * S(.25f, .8f, level))),
            (.25f * wired + .30f * shaky + .3f * start) * (1 - .6f * Math.Clamp(drunk, 0, 1)), Math.Clamp(blink + (left ? jump : 0), 0, 1), Math.Clamp(blink + (left ? 0 : jump), 0, 1));
    }
    /// <summary>One finger of a hand that drums, first to little: degrees it's lifted.</summary>
    internal static float Drum(double t, int finger, float much) => much <= 0 ? 0 : -15 * much * MathF.Max(0, Sin(t, 2.6f, -.95f * finger));

    // ---- your own screen
    [Flags] internal enum Looks { Sharp = 1, Eyes = 2, Heart = 4, Rush = 8, Lid = 32, Shiver = 64, All = 111 }
    internal static readonly (Looks Which, string Name, string Tip)[] Ways = {
        (Looks.Sharp, "Too sharp", "Hard edges, cold light."), (Looks.Eyes, "Restless eyes", "Sharp only where your eyes are, and they jump."),
        (Looks.Heart, "Heartbeat", "Every beat goes out through the picture."), (Looks.Rush, "Rushing", "Thin streaks run in from the sides."),
        (Looks.Lid, "Twitchy eyelid", "One corner jumps now and then."),
        (Looks.Shiver, "Shivers", "The picture trembles for a moment."),
    };

    /// <summary>What there is of it on the screen this moment. Drunk, High: what's left of those.</summary>
    internal readonly record struct Screen(float Sharp, Vector2 Eyes, float Dart, float Smear, float Ring, float Thump, float Rays, float Scrawl, float Twitch, Vector2 Shiver, float Drunk, float High) {
        internal bool Any => Sharp + Dart + Thump + Rays + Scrawl + Twitch + MathF.Abs(Shiver.X) + MathF.Abs(Shiver.Y) > .015f;
    }

    /// <summary>Your own eyes and heart, from one frame to the next.</summary>
    internal sealed class Edge {
        private float beat; private Vector2 eyes = new(.5f), wasTo = new(.5f);
        /// <summary>A beat begins, this frame: how hard, 0 to 1 (0: none).</summary>
        internal float Beats { get; private set; }
        internal float Pulse { get; private set; } = 70;

        /// <param name="much">0 to 1: the setting.</param>
        /// <param name="calm">Nothing that moves.</param>
        internal Screen Step(float dt, double t, uint seed, float level, float much, float drunk, float high, Looks on, bool calm) {
            dt = Math.Clamp(dt, 0, .1f); level = Math.Clamp(level, 0, 1); much = Math.Clamp(much, 0, 1);
            var up = S(.05f, .60f, level) * much;                 // (how awake it keeps you)
            // (with drink in you as well: there's a little less to see of either, and it stays so. It used to go from the one to the other and back)
            var both = MathF.Min(1, drunk / .35f) * MathF.Min(1, up / .35f);
            float shown = drunk * (1 - .35f * up), left = 1 - .25f * both;
            float Has(Looks which) => (on & which) != 0 ? much * left : 0;

            // the heart: 70 a minute to 150. A beat goes out, and is gone before the next
            Pulse = 70 + 80 * S(.15f, 1, level);
            beat += dt * Pulse / 60; Beats = 0; if(beat >= 1) { beat -= MathF.Floor(beat); Beats = S(.30f, .85f, level) * Has(Looks.Heart); }
            var out_ = beat / .62f;
            var thump = calm ? 0 : (.75f * S(.30f, .85f, level)) * S(0, .10f, out_) * (1 - S(.55f, 1, out_)) * Has(Looks.Heart);

            // the eyes: off to somewhere, there in a tenth of a second
            var look = Look(t, seed + 101, .15f + .8f * S(.15f, .8f, level));
            var aim = new Vector2(.5f + look.Y / 44 * .52f, .5f + look.X / 9 * .30f);
            if(calm) aim = new(.5f);
            var way = aim - wasTo; wasTo = aim;
            eyes = aim;
            var dart = (.75f * S(.22f, .75f, level)) * Has(Looks.Eyes);
            var smear = calm || dt <= 0 ? 0 : MathF.Min(1, way.Length() / dt / 3);

            var rays = calm ? 0 : Bout(t, seed + 131, 7, 2.2f, 5.5f, .25f + .75f * S(.45f, .9f, level), .6f) * S(.40f, .90f, level) * Has(Looks.Rush);
            var twitch = calm ? 0 : Bout(t, seed + 140, 9, .55f, 1.2f, .95f * S(.50f, .8f, level), .06f) * S(.10f, .8f, .5f + .5f * Sin(t, 2.7f)) * Has(Looks.Lid);
            var shiver = calm ? 0 : Bout(t, seed + 151, 6.5f, .5f, 1.4f, .95f * S(.60f, .95f, level), .12f) * Has(Looks.Shiver);
            return new(.55f * up * Has(Looks.Sharp), eyes, dart, smear, out_ * 1.25f, thump, rays, 0, twitch,
                new Vector2(Sin(t, 9.1f) + .5f * Sin(t, 11.7f, 1), Sin(t, 10.3f, 2) + .5f * Sin(t, 8.2f, 3)) * (.0016f * shiver), shown, high * (1 - .35f * up));
        }
    }
}

/// <summary>What's in it, in milligrams a millilitre: as a cup, a can or a pot of it has.</summary>
internal static class RpWakes {
    private static readonly Dictionary<string, float> Known = new() {
        ["espresso"] = 2.0f, ["coffee"] = .42f, ["coldbrew"] = .50f, ["energy"] = .32f, ["blacktea"] = .20f, ["greentea"] = .12f, ["matcha"] = .28f, ["chai"] = .15f, ["cola"] = .10f, ["coffeeliqueur"] = .12f, ["cocoa"] = .02f,
    };
    private static readonly Dictionary<string, string> Cans = new() { ["rp_can_energy"] = "energy", ["rp_can_cola"] = "cola" };
    /// <summary>...of something that's poured.</summary>
    internal static float Of(string thing) => Known.GetValueOrDefault(thing);
    /// <summary>...of what's in one when it's first taken out.</summary>
    internal static float In(string type) => Of(Cans.GetValueOrDefault(type) ?? RpRecipes.Starts.GetValueOrDefault(type, string.Empty));
    /// <summary>...of a recipe.</summary>
    internal static float Made(string parts) {
        float all = 0, sum = 0;
        foreach(var (thing, ml) in RpRecipes.Read(parts)) { all += ml; sum += ml * Of(thing); }
        return all > 0 ? sum / all : 0;
    }
}
