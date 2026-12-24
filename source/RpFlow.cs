using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// How fast a drink runs out of what it's in: by how far that's tipped, how much is in it, and how narrow its neck is. What pouring,
// drinking and spilling all go by, so the three agree.
internal sealed class RpFlow {
    private readonly float[] z, r;
    private readonly float rim, wide, full;
    private readonly bool neck, spout;
    internal float Full => full * 1e6f;      // ml, brim of its picture (the plugin's own measure)
    /// <summary>The most a neck lets out, air having to come in past it (Clanet and Searby's measurements): ml a second.</summary>
    internal float Most { get; }

    internal RpFlow(PropRig rig) {
        z = new float[rig.Inner.Length]; r = new float[z.Length];
        for(var i = 0; i < z.Length; i++) { z[i] = rig.Inner[i][0]; r[i] = rig.Inner[i][1]; }
        (rim, wide) = rig.Spout.Length == 3 ? (rig.Spout[2], -rig.Spout[1]) : (z[^1], r[^1]);
        spout = rig.Spout.Length == 3;
        full = EffectCues.CapacityMl(rig) * 1e-6f;
        neck = rig.Cap.Length > 0;
        // (one that's square or flat holds more than the round in it: as wide as a round one would be for as much. By the round in it a full one
        // was past its brim, and ran out all but standing up)
        float Holds(float by) {
            var sum = 0f;
            for(var i = 1; i < z.Length && z[i - 1] < rig.MaxFill; i++) { var half = (Wider(r[i], by) + Wider(r[i - 1], by)) / 2; sum += half * half * MathF.PI * (MathF.Min(z[i], rig.MaxFill) - z[i - 1]); }
            return sum;
        }
        var widest = r.Max();
        float Wider(float at, float by) => at * (1 + (by - 1) * Math.Clamp((at - wide) / MathF.Max(widest - wide, 1e-4f), 0, 1));
        if(neck && Holds(1) < full * .98f) {
            float lo = 1, hi = 3;
            for(var i = 0; i < 24; i++) { var mid = (lo + hi) / 2; if(Holds(mid) < full) lo = mid; else hi = mid; }
            for(var i = 0; i < r.Length; i++) r[i] = Wider(r[i], hi);
        }
        Most = neck ? .262f * MathF.Sqrt(9.81f) * MathF.Pow(2 * wide, 2.5f) * 1e6f : spout ? 55 : 1000;
    }

    private float Under(float tilt, float level) {
        var (s, c) = MathF.SinCos(tilt); s = MathF.Max(MathF.Abs(s), 1e-3f);
        float sum = 0;
        for(var i = 1; i < z.Length; i++) {
            float tall = z[i] - z[i - 1]; if(tall <= 0) continue;
            float mid = (z[i] + z[i - 1]) / 2, half = (r[i] + r[i - 1]) / 2, q = Math.Clamp((level - c * mid) / s / half, -1, 1);
            sum += half * half * (MathF.PI / 2 + MathF.Asin(q) + q * MathF.Sqrt(1 - q * q)) * tall;
        }
        return sum;
    }

    /// <summary>How far the drink stands over the lowest of the lip, tipped so far (metres; below 0: short of it).</summary>
    internal float Head(float tilt, float fill) {
        var (s, c) = MathF.SinCos(tilt);
        float lo = -1, hi = 1, want = full * Math.Clamp(fill, 0, 1);
        for(var i = 0; i < 22; i++) { var mid = (lo + hi) / 2; if(Under(tilt, mid) < want) lo = mid; else hi = mid; }
        return lo - (c * rim - s * wide);
    }

    /// <summary>ml a second.</summary>
    internal float Out(float tilt, float fill) {
        if(fill <= 0) return 0;
        var head = Head(tilt, fill);
        if(head <= 0) return 0;
        var slope = MathF.Max(MathF.Sin(tilt), .05f);
        float sum = 0; const int n = 24;
        var far = MathF.Min(2 * wide, head / slope);
        for(var i = 0; i < n; i++) {
            var s = far * (i + .5f) / n;
            sum += MathF.Sqrt(2 * 9.81f * MathF.Max(0, head - s * slope)) * 2 * MathF.Sqrt(MathF.Max(0, 2 * wide * s - s * s)) * far / n;
        }
        return MathF.Min(.6f * sum * 1e6f, Most);
    }

    /// <summary>How far to tip it for that much: the tilt, radians (the most there is, if it can't).</summary>
    internal float TiltFor(float mlPerSecond, float fill, float most = 2.7f) {
        float lo = 0, hi = most;
        for(var i = 0; i < 16; i++) { var mid = (lo + hi) / 2; if(Out(mid, fill) < mlPerSecond) lo = mid; else hi = mid; }
        return hi;
    }

    /// <summary>A neck that's full gulps for air: the flow comes in beats. 0: smooth, to 1.</summary>
    internal float Gulps(float mlPerSecond) => neck ? Math.Clamp((mlPerSecond / Most - .55f) / .4f, 0, 1) : 0;
}
