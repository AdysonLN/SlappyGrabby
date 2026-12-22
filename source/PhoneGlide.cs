using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A pair's phone between what they say of it (~10 times a second): played back a moment late, going from each spot to the
// next in the time it took them - easing after the newest instead went in pulses, fast at each message and slow before
// the next. Where the phone is, the stick's far end, the elbow and the screen's way go together, from the same moments.
internal sealed class PhoneGlide {
    internal readonly record struct Spot(Vector3 At, Vector3? Stick, float Swing, Vector3? Faces);

    private const double Late = .15, Usual = .11;      // (seconds: how late it's played; about how often they say)
    private const float Soft = 22;                     // (the corners between two stretches taken off)
    private readonly List<(double When, Spot Is)> said = new();
    private double clock = double.NaN, lastStamp = double.NaN;   // (their clock to ours: what to add)
    private Spot? shown;
    private double shownAt;

    internal void Clear() { lock(said) { said.Clear(); clock = lastStamp = double.NaN; shown = null; } }

    /// <summary>What they say, heard now. <paramref name="stamp"/>: when it was so by their clock (seconds; NaN: an older
    /// plugin, not said) - messages held up on the way still play at the pace they were made.</summary>
    internal void Say(Spot spot, double now, double stamp) {
        lock(said) {
            var when = now;
            if(double.IsFinite(stamp)) {
                if(stamp == lastStamp) return;   // (something else of theirs changed, not this)
                lastStamp = stamp;
                var off = now - stamp;
                clock = !double.IsFinite(clock) || Math.Abs(off - clock) > 1 || off < clock ? off : clock + (off - clock) * .03;
                when = stamp + clock;
            } else if(said.Count > 0 && said[^1].Is == spot && now - said[^1].When < Usual * .5) return;
            if(said.Count > 0) {
                var last = said[^1];
                if(when <= last.When + .004) when = last.When + .004;
                // (still till now: it sets off now, not slowly since it was last heard of)
                if(when - last.When > Usual * 2.5) said.Add((when - Usual, last.Is));
            }
            said.Add((when, spot));
            if(said.Count > 24) said.RemoveRange(0, said.Count - 24);
        }
    }

    internal Spot? Now(double now) {
        lock(said) {
            if(said.Count == 0) return null;
            var at = now - Late;
            while(said.Count > 2 && said[1].When <= at) said.RemoveAt(0);
            var (from, a) = said[0];
            var goal = a;
            if(said.Count > 1 && at > from) {
                var (to, b) = said[1];
                goal = Mix(a, b, (float)Math.Clamp((at - from) / Math.Max(1e-3, to - from), 0, 1));
            }
            var dt = Math.Clamp(now - shownAt, 0, .1);
            shownAt = now;
            shown = shown is not { } was || Vector3.Distance(was.At, goal.At) > 1.5f ? goal : Mix(was, goal, 1 - MathF.Exp(-(float)dt * Soft));
            return shown;
        }
    }

    private static Spot Mix(Spot a, Spot b, float t) => new(Vector3.Lerp(a.At, b.At, t), Way(a.Stick, b.Stick, t), a.Swing + (b.Swing - a.Swing) * t, Way(a.Faces, b.Faces, t));

    /// <summary>Round from one way to the other, not through the middle: a stick keeps its length.</summary>
    private static Vector3? Way(Vector3? from, Vector3? to, float t) {
        if(from is not { } a || to is not { } b) return to;
        var straight = Vector3.Lerp(a, b, t);
        float la = a.Length(), lb = b.Length(), l = straight.Length();
        return la < 1e-4f || lb < 1e-4f || l < .2f * MathF.Min(la, lb) ? straight : straight * ((la + (lb - la) * t) / l);
    }
}

// What's said of yours: small sways left out while it's held still, all of it while it moves.
internal sealed class PhoneSaid {
    private PhoneGlide.Spot sent, since;
    private double stamp = double.NaN, sinceAt;
    private bool moving;

    internal (PhoneGlide.Spot Is, double Stamp) Of(PhoneGlide.Spot spot, double now) {
        static float Apart(PhoneGlide.Spot a, PhoneGlide.Spot b) {
            static float Of(Vector3? a, Vector3? b) => a is { } x && b is { } y ? Vector3.Distance(x, y) : a == null && b == null ? 0 : 9;
            return MathF.Max(MathF.Max(Vector3.Distance(a.At, b.At), Of(a.Stick, b.Stick)), MathF.Max(Of(a.Faces, b.Faces) * .5f, MathF.Abs(a.Swing - b.Swing) * .25f));
        }
        if(!double.IsFinite(stamp) || now - stamp > 1e6) { sent = since = spot; stamp = sinceAt = now; return (sent, stamp); }
        if(now - sinceAt > .5) { moving = Apart(spot, since) > .012f; since = spot; sinceAt = now; }
        if(Apart(spot, sent) > (moving ? .003f : .012f)) {
            if(!moving) { moving = true; since = spot; sinceAt = now; }
            sent = spot; stamp = now;
        }
        return (sent, stamp);
    }
}
