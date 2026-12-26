using System;
using System.Numerics;

namespace GrabbySlappy;

// How drunk, how high: what it's made of, how it comes on and goes off, and how a body stands with that much in it.
internal sealed class RpTipsy {
    internal const float Most = 10;                            // (drinks in you: past that it's no stronger, and it's not all night going)
    private const float Further = 48, Deep = 60;               // (so many more on top, and there's no further; the most that's still to come on)
    private float glass, blood, smoke, lungs, past;            // (past: over "Wasted" - drunk on, with all there is in you already)
    internal float Drinks => blood;                            // (as many as you feel now)
    internal float Drunk => past > 0 ? 1 + past : Level(blood);
    internal float High => Math.Clamp(lungs, 0, 1);
    /// <summary>0 to 1: a hint after one, half way after three, all of it after eight.</summary>
    internal static float Level(float drinks) => drinks <= .05f ? 0 : 1 - MathF.Exp(-MathF.Pow(drinks / 4.2f, 1.25f));
    internal static string Name(float level) => level switch { < .06f => "Sober", < .24f => "Warm", < .45f => "Tipsy", < .76f => "Drunk", <= 1f => "Wasted", <= 1.35f => "Hammered", <= 1.7f => "Legless", _ => "Gone" };

    /// <summary>...in a word or two, the high with it.</summary>
    internal static string Feels(float drunk, float high) {
        var smoked = high < .04f ? null : high < .3f ? "a little high" : high < .7f ? "high" : "very high";
        return drunk < .06f && smoked != null ? char.ToUpperInvariant(smoked[0]) + smoked[1..] : Name(drunk) + (smoked != null ? ", " + smoked : string.Empty);
    }

    internal void Drank(float share, float drinksInIt) => glass = MathF.Min(glass + share * drinksInIt, Deep);
    internal void Drag(float strength = .14f) => smoke = MathF.Min(smoke + strength, 1.4f);
    /// <summary>Water: a little off.</summary>
    internal void Sobers(float drinks) { past = MathF.Max(0, past - drinks * .15f); glass = MathF.Max(0, glass - drinks * .5f); blood = MathF.Max(0, blood - drinks); }
    /// <summary>Clear water, so much of a bottle of it: a whole one, and it's all gone - however much there was, the high too.</summary>
    internal void Water(float bottle) {
        var left = MathF.Max(0, bottle) * 1.25f;
        lungs = MathF.Max(0, lungs - left); smoke = MathF.Max(0, smoke - left * 1.4f);
        var first = MathF.Min(past, left * 2.5f); past -= first; left -= first / 2.5f;
        glass = MathF.Max(0, glass - left * Deep * 1.25f); blood = MathF.Max(0, blood - left * Most * 1.25f);
    }
    internal void Sober() => glass = blood = smoke = lungs = past = 0;
    /// <summary>As drunk, as high as that, now.</summary>
    internal void SetDrunk(float level) { glass = 0; past = Math.Clamp(level - 1, 0, 1); blood = level < .01f ? 0 : MathF.Min(Most, 4.2f * MathF.Pow(-MathF.Log(1 - MathF.Min(level, .97f)), 1 / 1.25f)); }
    internal void SetHigh(float level) { smoke = 0; lungs = level < .01f ? 0 : MathF.Min(1, level); }
    /// <param name="on">How fast it comes on.</param>
    /// <param name="off">How fast it goes: 1 - one drink gone in about a quarter of an hour; 0 - never.</param>
    internal void Step(float dt, float on, float off) {
        var more = glass * (1 - MathF.Exp(-dt * on / 35)); glass -= more;
        // (drinking on, past what goes in: a long way to the end of that)
        past = MathF.Min(1, past + MathF.Max(0, blood + more - Most) / Further);
        blood = MathF.Min(Most, blood + more);
        blood = MathF.Max(0, blood - dt * off * (1 / 1000f + blood / 4000f));
        var up = smoke * (1 - MathF.Exp(-dt * on / 18)); smoke -= up;
        if(glass < .2f) past = MathF.Max(0, past - dt * off / 6000);   // (not while there's more coming)
        lungs = MathF.Min(1, lungs + up); lungs *= MathF.Exp(-dt * off / 420);
        if(lungs < .01f && smoke < .005f) lungs = 0;
    }

    // ---- the body. All of it from the time and who it is: every screen works out the same sway by itself, nothing's sent but how drunk
    internal readonly record struct Sway(Vector3 Hips, Vector3 Pelvis, Vector3 Waist, Vector3 Chest, Vector3 Neck, Vector3 Head, float Lids, Vector2 Eyes, float Breath);   // (Hips: metres, x left, z ahead. Turns: degrees - pitch, yaw, roll. Eyes: degrees behind the head)

    internal static float Hash(uint n) { n ^= n >> 16; n *= 0x7feb352d; n ^= n >> 15; n *= 0x846ca68b; n ^= n >> 16; return (n & 0xffffff) / 16777215f; }
    /// <summary>Smooth and never the same, -1 to 1: no corner in it, nor in its speed.</summary>
    internal static float Drift(double t, uint seed) {
        var i = Math.Floor(t); var f = (float)(t - i); var n = (uint)(long)i * 2654435761u + seed * 97;
        f = f * f * f * (f * (6 * f - 15) + 10);
        float a = Hash(n), b = Hash(n + 2654435761u);
        return (a + (b - a) * f) * 2 - 1;
    }
    private static float Slow(double t, uint seed) => .62f * Drift(t * .21, seed) + .30f * Drift(t * .47 + 9, seed + 1) + .10f * Drift(t * 1.05 + 4, seed + 2);
    private static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * x * (x * (6 * x - 15) + 10); }

    /// <summary>Now and then the balance goes: a slow lean, caught all at once, a little too far back. How far into it, and which way.</summary>
    private static (float Lean, float Way) Caught(double t, uint seed, float every) {
        var n = Math.Floor(t / every); var k = seed * 31 + (uint)(long)n * 7919u;
        var at = (float)(t - n * every) - Hash(k) * (every - 4f);
        var way = Hash(k + 1) * MathF.Tau;
        if(at <= 0 || at >= 4) return (0, way);
        float lean = Ease(at / 1.7f), back = MathF.Max(0, at - 1.7f);
        return (at < 1.7f ? lean : MathF.Exp(-back * 3.4f) * MathF.Cos(back * 5.2f) * (1 - Ease((back - 1.6f) / .7f)), way);
    }

    /// <param name="still">0 to 1: standing or sitting still. Walking keeps the lean and the head, not the hips.</param>
    internal static Sway Body(double t, uint seed, float drunk, float high, float still = 1) {
        // (past "Wasted", 1 to 2: all of it bigger. What's shut or hangs has its limits)
        var over = Math.Clamp(drunk - 1, 0, 1);
        drunk = Math.Clamp(drunk, 0, 1); high = Math.Clamp(high, 0, 1);
        var much = MathF.Pow(drunk, 1.3f) + 1.35f * over + .22f * high;
        if(much < .001f) return default;
        // (weight from one foot to the other: more to the sides than ahead, as the measurements have it)
        Vector2 Lean(double at) {
            var (l, w) = Caught(at, seed, 11);
            var c = l * Ease((drunk - .35f) / .35f) * .85f;
            return new Vector2(Slow(at, seed + 11) * 1.15f + c * MathF.Cos(w), Slow(at + 50, seed + 23) * .80f + c * MathF.Sin(w) * .6f);
        }
        // (each part a little behind the one under it: the head last)
        Vector2 hips = Lean(t), chest = Lean(t - .16), neck = Lean(t - .30), head = Lean(t - .52);
        var h = new Vector3(hips.X * .030f, 0, hips.Y * .020f) * (much * still);
        var roll = much * 3.1f; var pitch = much * 2.6f;
        // (the hips go over the foot, the chest stays over them and then some; the head's heavy, and hangs to where it's going)
        float loll = Slow(t * .7 + 200, seed + 41) * 5.5f * drunk * drunk * (1 + .9f * over), hang = (5.5f + 2.5f * Drift(t * .13, seed + 43)) * drunk * drunk * (1 + .7f * over);
        // (nodding off, very drunk and still: down slowly, up with a start)
        var n = Math.Floor(t / 23); var k = seed * 131 + (uint)(long)n * 104729u; var nod = (float)(t - n * 23) - Hash(k) * 17;
        var off = nod is > 0 and < 5.4f ? 13 * still * Ease((drunk - .70f) / .2f) * (nod < 4.6f ? Ease(nod / 4.4f) : 1 - Ease((nod - 4.6f) / .42f)) : 0;
        // (always as fast: a rate that went with how high you are, times hours of a clock, ran back and forth as that wore off - the head shook)
        var breath = MathF.Sin((float)(t * MathF.Tau * .25 % MathF.Tau));
        var pelvis = new Vector3(-hips.Y * pitch * .35f, Slow(t + 80, seed + 31) * 2.2f * much, hips.X * roll * .55f) * still;
        var waist = new Vector3(-chest.Y * pitch * .45f + 1.1f * drunk, Slow(t + 91, seed + 33) * 2.0f * much, -chest.X * roll * .60f);
        waist.X += 5 * over;                                   // (bent over it)
        var upper = new Vector3(chest.Y * pitch * .70f + 1.4f * drunk + .35f * breath * much, Slow(t + 97, seed + 35) * 2.4f * much, -chest.X * roll * .55f);
        var throat = new Vector3(neck.Y * pitch * .5f + hang * .4f + off * .45f - 2.0f * high, Slow(t + 120, seed + 37) * 2.6f * much, -neck.X * roll * .45f + loll * .4f);
        var top = new Vector3(head.Y * pitch * 1.2f + hang * .6f + off * .55f - 4.5f * high, Slow(t + 140, seed + 39) * 3.6f * much, -head.X * roll * .95f + loll * .6f);
        // the eyes: half shut, and a moment behind where the head goes
        var lids = .10f * drunk + (.28f + .14f * over) * drunk * drunk + .34f * high + .5f * off / 13;
        // (a slow blink: longer the more there is in you)
        var bn = Math.Floor(t / 4.6); var bk = seed * 17 + (uint)(long)bn * 6151u; var b = (float)(t - bn * 4.6) - Hash(bk) * 3.2f; var shut = .16f + .34f * MathF.Max(drunk, high * .8f);
        if(b > 0 && b < shut + .22f) lids = MathF.Max(lids, Ease(b / .10f) * (1 - Ease((b - .06f - shut * .5f) / (.12f + shut * .5f))));
        Vector2 eyes = (Lean(t - .85) - head) * (4.5f * much);
        return new(h, pelvis, waist, upper, throat, top, Math.Clamp(lids, 0, 1), eyes, breath);
    }
}
