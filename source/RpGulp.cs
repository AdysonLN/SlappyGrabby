using System;
using System.Collections.Generic;

namespace GrabbySlappy;

// A drink going down a mouthful at a time: out of the glass, held a moment, swallowed - the throat goes by the drink that's left the
// glass, not by a clock of its own.
internal sealed class RpGulp {
    internal enum Pace { Sip, Gulps, Chug }
    /// <summary>Ml: a mouthful. Every: from one to the next (s). Fills: how long the glass runs for it. Swallow: how long after that starts.</summary>
    internal readonly record struct Way(float Ml, float Every, float Fills, float Swallow);
    /// <param name="strong">How strong it is; under 0: water, drunk by the mouthful by someone who needs it.</param>
    internal static Way Of(Pace pace, float strong) => strong < 0 ? pace switch { Pace.Sip => new(42, 1.35f, .66f, .70f), Pace.Gulps => new(55, .88f, .62f, .48f), _ => new(70, .78f, .66f, .42f) } : pace switch {
        // (spirits: smaller mouthfuls of it. Real ones: 16 ml unwatched, 20 to 25 asked to; people drink through at 14 ml a second)
        Pace.Sip => new(strong > .3f ? 9 : 17, 1.7f, .60f, .80f),
        Pace.Gulps => new(strong > .3f ? 14 : 22, 1.15f, .62f, .60f),
        _ => new(strong > .3f ? 20 : 30, .82f, .74f, .46f),
    };
    /// <summary>How many there are in it, and how long that takes at the lips.</summary>
    internal static (int Times, float Seconds) Through(float ml, Pace pace, float strong) { var w = Of(pace, strong); var n = Math.Max(1, (int)MathF.Ceiling(ml / w.Ml - .25f)); return (n, (n - 1) * w.Every + w.Fills); }

    // ---- the throat: chin, larynx, and what goes past it
    /// <summary>Chin: up, metres. Rise: the front of the throat up, 0 to 1 (Tip and Lift make it that). Swell: what's going down, 0 to 1; At: how far down
    /// it is, 0 under the jaw to 1 at the collarbones. Nod: the head with it, degrees.</summary>
    internal readonly record struct Throat(float Chin, float Rise, float Swell, float At, float Nod);
    private static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * x * (x * (6 * x - 15) + 10); }
    internal const float Lasts = .95f;
    /// <summary>One swallow, so many seconds in.</summary>
    internal static Throat One(float t, float ml) {
        if(t <= 0 || t >= Lasts) return default;
        var big = Math.Clamp(.72f + .28f * (ml - 9) / 16, .6f, 1.1f);
        // (up and a little ahead in .22 s, held .14 s, down in .4 s: a real one's up in about .2 and the whole of it under a second)
        var rise = Ease(t / .24f) * (1 - Ease((t - .38f) / .42f));
        var chin = Ease(t / .16f) * (1 - Ease((t - .26f) / .30f));
        var down = Math.Clamp((t - .12f) / .52f, 0, 1);
        return new(.0022f * chin * big, rise * big, MathF.Sin(MathF.PI * down) * big, down, -1.6f * chin * big);
    }
    /// <summary>Several, one running into the next: whichever's the most.</summary>
    internal static Throat Between(in Throat a, in Throat b) => a.Rise + a.Swell > b.Rise + b.Swell ? a with { Rise = MathF.Max(a.Rise, b.Rise) } : b with { Rise = MathF.Max(a.Rise, b.Rise) };

    /// <summary>The neck bone for it: tipped about the nape, so only its front moves. Neck: how thick, front to back (m).</summary>
    internal static (float Tip, float Wider, float Deeper) Bone(in Throat t, float neck, float much = 1) => (MathF.Atan(.0095f * t.Rise * much / neck), 1 + .012f * t.Swell * much, 1 + .055f * t.Swell * much);

    // ---- a whole drink of it, held as long as you like
    private readonly Pace pace; private readonly float strong;
    private readonly List<(float At, float Ml)> went = new();
    private float since, taken, kept; private bool stopping, over;
    internal RpGulp(Pace pace, float strong) { this.pace = pace; this.strong = strong; }
    /// <summary>The last mouthful's out of the glass: it can come down (the throat's a moment behind).</summary>
    internal bool Done => stopping;
    internal bool Over => over; internal int Swallows => went.Count; internal float Taken => taken;
    internal Throat Now { get; private set; }
    internal Way Ways => Of(pace, strong);
    /// <summary>...drunk by how it's tipped (DrinkSips): a mouthful of so much swallowed now (0: none), the last of them had.</summary>
    internal void Went(float dt, float ml, bool last) {
        since += dt;
        if(ml > 0) { went.Add((since, ml)); taken += ml; }
        stopping |= last;
        Goes(dt);
    }
    /// <summary>The lips on it. left: ml still in it. Returns what leaves it now, ml. held: the key's still down.</summary>
    internal float Step(float dt, float left, bool held) {
        since += dt; float gone = 0;
        var w = Of(pace, strong);
        var k = (int)MathF.Floor(since / w.Every); var into = since - k * w.Every;
        if(!held && !stopping && into >= w.Fills) stopping = true;           // (let go of: the mouthful's finished, no new one)
        if(!stopping) {
            if(went.Count <= k) went.Add((k * w.Every + w.Swallow, 0));
            var x = Math.Clamp(into / w.Fills, 0, 1); var was = Math.Clamp((into - dt) / w.Fills, 0, 1);
            gone = MathF.Min(left, w.Ml * (x * x * (3 - 2 * x) - was * was * (3 - 2 * was)));
            went[^1] = (went[^1].At, went[^1].Ml + gone); taken += gone;
            if(left - gone <= .01f) stopping = true;
            if(!held && into >= w.Fills) stopping = true;
        }
        Goes(dt);
        return gone;
    }
    private void Goes(float dt) {
        Throat now = default;
        for(var i = Math.Max(0, went.Count - 3); i < went.Count; i++) if(went[i].Ml > .5f) now = Between(now, One(since - went[i].At, went[i].Ml));
        // (with more coming it isn't let all the way down between two)
        kept += ((!stopping && went.Count > 0 && since > went[0].At + .3f ? pace == Pace.Chug ? .45f : .25f : 0) - kept) * (1 - MathF.Exp(-dt * 7));
        Now = now with { Rise = now.Rise + kept * (1 - MathF.Min(1, now.Rise)) };
        over = stopping && (went.Count == 0 || since > went[^1].At + Lasts);
    }
}
