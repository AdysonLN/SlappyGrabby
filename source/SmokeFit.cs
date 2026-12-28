using System;
using System.Numerics;

namespace GrabbySlappy;

// How much smoke there may be on the screen, and what's left of it past that.
internal static class SmokeFit {
    /// <summary>How much of the smoke there is, so far off: all of it near by, a third at the end of a room.</summary>
    internal static float Share(Vector3 at) => CameraPosition(out var camera) ? Math.Clamp(1 - (Vector3.Distance(camera, at) - 8) / 24, .3f, 1) : 1;

    // (the smoke of everyone together: the screen covered so many times over, about - and no more. Bigger than 1440p: as many dots as there -
    // on a 4K screen the same smoke was four times the work it is at 1080p)
    internal const float Screens = 8;
    internal static float ScreensFor(Vector2 screen) => Math.Clamp(Screens * (2560 * 1440) / MathF.Max(1, screen.X * screen.Y), 3, Screens);
    private const float Least = .2f, Fade = .15f;   // (of the big ones, at least so many of them; each fading over so much of that)

    /// <summary>What smoke costs is how much of the screen it covers, one puff over another: near the camera a breath of it covers all
    /// of it dozens of times. Past what there's to be, the ones that cover most are fewer - and each of those that much thicker: as
    /// much smoke to see. Still too much, right in it: smaller as well. What isn't seen at all - off the screen, too near to be drawn -
    /// is left out. The small ones, a cigarette's thread, stay as they are. How many are left.</summary>
    /// <param name="screens">So many times over at most (ScreensFor).</param>
    internal static int Fits(SmokePuff[] puffs, int count, Vector3 anchor, Matrix4x4 m, float screens) {
        float wide = new Vector3(m.M11, m.M21, m.M31).Length(), high = new Vector3(m.M12, m.M22, m.M32).Length();
        // (how high it is on the screen, half: 1 is all of it; how much of the screen it covers, at so much of its size)
        (float High, float Covers) On(in SmokePuff p, float size) {
            var at = Vector4.Transform(new Vector4(p.At + anchor, 1), m);
            if(!(at.W > .05f)) return (0, 0);
            var reach = p.Size * MathF.Max(1, p.Stretch) * size;
            float x = at.X / at.W, y = at.Y / at.W, w = reach * wide / at.W, h = reach * high / at.W;
            var across = MathF.Min(1, x + w) - MathF.Max(-1, x - w);
            var up = MathF.Min(1, y + h) - MathF.Max(-1, y - h);
            // (drawn out, it's that much narrower)
            return (h, across <= 0 || up <= 0 ? 0 : across * up / 4 / MathF.Max(1, p.Stretch));
        }
        var left = 0;
        float all = 0, biggest = 0, tallest = 0;
        for(var i = 0; i < count; i++) {
            ref var p = ref puffs[i];
            if(p.Hot > .5f) { puffs[left++] = p; continue; }
            var (tall, covers) = On(p, 1);
            if(covers <= 0) continue;
            all += covers;
            (biggest, tallest) = (MathF.Max(biggest, covers), MathF.Max(tallest, tall));
            puffs[left++] = p;
        }
        if(all <= screens) return left;
        // (so much of the screen for each, on the whole: one that covers more is there that much less often)
        static float Share(float covers, float each) => covers <= each ? 1 : MathF.Max(Least, each / covers);
        float low = 0, most = biggest;
        for(var step = 0; step < 14; step++) {
            var each = (low + most) / 2;
            var sum = 0f;
            for(var i = 0; i < left; i++) if(puffs[i].Hot <= .5f) { var covers = On(puffs[i], 1).Covers; sum += covers * MathF.Min(1, Share(covers, each) * (1 + Fade)); }
            if(sum > screens) most = each; else low = each;
        }
        // (which ones: by their own number, the same from frame to frame - fading out and in as it changes, never there and gone)
        static float There(in SmokePuff p, float share) {
            var turn = p.Own * .7548777f + p.Tile * .2137f;
            turn -= MathF.Floor(turn);
            return Math.Clamp((share * (1 + Fade) - turn) / Fade, 0, 1);
        }
        // (and what those left come to against what there was: a few of them, and the thickest of them gone, it was half as much smoke)
        float was = 0, now = 0;
        for(var i = 0; i < left; i++) {
            ref var p = ref puffs[i];
            if(p.Hot > .5f || On(p, 1).Covers is var covers && Share(covers, low) is var share && share >= 1) continue;
            was += covers * p.Thick;
            now += covers * p.Thick * There(p, share) / share;
        }
        var even = now > 0 ? Math.Clamp(was / now, .5f, 2.2f) : 1;
        var kept = 0;
        for(var i = 0; i < left; i++) {
            ref var p = ref puffs[i];
            if(p.Hot <= .5f && Share(On(p, 1).Covers, low) is < 1 and var share) {
                var there = There(p, share);
                if(there <= 0) continue;
                p.Thick *= even * there / MathF.Pow(share, 1.17f);
            }
            puffs[kept++] = p;
        }
        left = kept;
        all = 0;
        for(var i = 0; i < left; i++) if(puffs[i].Hot <= .5f) all += On(puffs[i], 1).Covers;
        var limit = screens * 1.35f;
        if(all <= limit) return left;
        (low, most) = (0, tallest);
        for(var step = 0; step < 12; step++) {
            var to = (low + most) / 2;
            var sum = 0f;
            for(var i = 0; i < left && sum <= limit; i++) if(puffs[i].Hot <= .5f && On(puffs[i], 1).High is var tall) sum += On(puffs[i], MathF.Min(1, to / tall)).Covers;
            if(sum > limit) most = to; else low = to;
        }
        for(var i = 0; i < left; i++) if(puffs[i].Hot <= .5f && On(puffs[i], 1).High is var tall && tall > low) puffs[i].Size *= low / tall;
        return left;
    }
}
