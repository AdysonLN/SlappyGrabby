using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>
/// Which way a hand resting on the skin points its fingers, sliding over it: one of a few ways (the area's hand shape -
/// TouchPresets.cs - or the way the arm reaches), chosen again at each spot it lands on. The way in use is kept till the
/// hand is clearly past the last spot that chose it (or another has been the choice a while), and the turn to a new one is
/// spread over the slide and over time - never all at once, never to and fro across a border.
/// </summary>
internal struct HandWayChoice<T> where T : IEquatable<T> {
    public T Now, From;       // the way in use, and the one it's turning from
    public float Turned;      // 0..1: how far it has turned from From to Now (1: there)
    public int TurnSign;      // the way round it turns, kept from its first frame (0: not chosen yet)
    public Vector3 KeptAt;    // the last spot (the body's rest space) whose choice was Now
    public Vector3 TurnAt;    // the spot the turn started at
    public float TurnFor;     // how long (s) it has been turning
    public float OtherFor;    // how long (s) the choice has been another way, without a spot choosing Now since
    public bool Started;
}

internal static class HandWay {
    public const float SwitchPast = 0.03f;   // (model units: another way's taken once the hand is this far past the last spot choosing this one...)
    public const float SwitchAfter = 0.5f;   // (s: ...or it's been the choice this long - the hand still, the arm or the body moving)
    public const float TurnAlong = 0.15f;    // (model units: a turn to a new way is spread over this far from where it started...)
    public const float TurnTime = 2f;        // (s: ...and done in this long at most, the hand still...)
    public const float TurnQuickest = 0.5f;  // (s: ...and in this long at least, however fast it slides)
    public const float RoundSwitch = 0.3f;   // (the way round a rounded part: turned the other way only once that's this much nearer the arm's)

    /// <summary>A frame: <paramref name="here"/> is what the spot the hand's on now (<paramref name="at"/>, the body's rest
    /// space) chooses; <paramref name="dt"/> the frame's time.</summary>
    public static void Step<T>(ref HandWayChoice<T> c, T here, Vector3 at, float dt) where T : IEquatable<T> {
        dt = Math.Clamp(dt, 0, 0.1f);
        if(!c.Started) {
            c = new HandWayChoice<T> { Now = here, From = here, Turned = 1, KeptAt = at, TurnAt = at, Started = true };
            return;
        }
        // (how far it's come from where the turn started, not the length of its path: the spot landed on hops about)
        if(c.Turned < 1) {
            c.TurnFor += dt;
            var goal = MathF.Min(1, Vector3.Distance(at, c.TurnAt) / TurnAlong + c.TurnFor / TurnTime);
            c.Turned = MathF.Max(c.Turned, MathF.Min(goal, c.Turned + dt / TurnQuickest));
        }
        if(here.Equals(c.Now)) {
            (c.KeptAt, c.OtherFor) = (at, 0);
            return;
        }
        c.OtherFor += dt;
        // (not mid-turn: what's turned from is a way it has been at)
        if(c.Turned < 1 || Vector3.Distance(at, c.KeptAt) < SwitchPast && c.OtherFor < SwitchAfter) return;
        // (landed far off in one go - clicked somewhere else, not slid: there at once - the hand glides over to it anyway)
        var jumped = Vector3.Distance(at, c.KeptAt) >= TurnAlong;
        (c.From, c.Now, c.Turned, c.TurnSign, c.KeptAt, c.OtherFor, c.TurnAt, c.TurnFor) = (c.Now, here, jumped ? 1 : 0, 0, at, 0, at, 0);
    }

    /// <summary>The fingers' way <paramref name="turned"/> of the way from <paramref name="from"/> to <paramref name="to"/>,
    /// round <paramref name="axis"/> (the palm's facing; both ways flat to it). <paramref name="sign"/>: the way round,
    /// kept once chosen (0: chosen here, the shorter) - a turn near a half turn never swaps sides mid-way.</summary>
    public static Vector3 Blended(Vector3 from, Vector3 to, Vector3 axis, float turned, ref int sign) {
        if(turned >= 1) return to;
        var n = axis.LengthSquared() > 1e-12f ? Vector3.Normalize(axis) : Vector3.UnitY;
        var a = from - n * Vector3.Dot(from, n);
        var b = to - n * Vector3.Dot(to, n);
        if(a.LengthSquared() < 1e-12f || b.LengthSquared() < 1e-12f) return turned < 0.5f ? from : to;
        a = Vector3.Normalize(a);
        b = Vector3.Normalize(b);
        var angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), n), Vector3.Dot(a, b));
        if(sign == 0) sign = angle >= 0 ? 1 : -1;
        else if(MathF.Sign(angle) != sign && MathF.Abs(angle) > MathF.PI / 2) angle += 2 * MathF.PI * sign;
        return Vector3.Transform(a, Quaternion.CreateFromAxisAngle(n, angle * Math.Clamp(turned, 0, 1)));
    }

    /// <summary>The way round a rounded part the fingers go (<paramref name="round"/>: either way, its sign arbitrary): the
    /// one it went last (<paramref name="kept"/>; zero: none yet - the one nearer the arm's way <paramref name="reach"/>),
    /// unless the other is clearly nearer the arm's.</summary>
    public static Vector3 RoundWay(Vector3 round, Vector3 reach, Vector3 kept) {
        if(kept != Vector3.Zero && Vector3.Dot(round, kept) < 0) round = -round;
        var along = Vector3.Dot(round, reach);
        if(kept == Vector3.Zero ? along < 0 : along < -RoundSwitch) round = -round;
        return round;
    }

    public const float FlatFrom = 0.25f, FlatTo = 0.6f;   // (a way's sine to the skin's facing: below FlatFrom its own flat part isn't used, past FlatTo all of it)
    public const float TurnMost = MathF.PI;               // (radians a second: the fingers' way as posed turns no faster than this)

    /// <summary>A way (a hand shape's, the arm's) laid flat on the skin facing <paramref name="outward"/>: its part along the
    /// skin - but where the way is nearly along the facing that part is short and points anywhere (a degree's change of the
    /// facing turns it by tens): there turned smoothly toward <paramref name="fallback"/> (all of it under FlatFrom).</summary>
    public static Vector3 OnSkin(Vector3 way, Vector3 outward, Vector3 fallback) {
        var n = outward.LengthSquared() > 1e-12f ? Vector3.Normalize(outward) : Vector3.UnitY;
        var flat = way - n * Vector3.Dot(way, n);
        var back = fallback - n * Vector3.Dot(fallback, n);
        var whole = way.Length();
        var sine = whole > 1e-8f ? flat.Length() / whole : 0;
        if(back.LengthSquared() < 1e-12f) return sine > 1e-6f ? Vector3.Normalize(flat) : n;
        back = Vector3.Normalize(back);
        if(sine >= FlatTo) return Vector3.Normalize(flat);
        if(sine <= FlatFrom) return back;
        var t = (sine - FlatFrom) / (FlatTo - FlatFrom);
        var sign = 0;
        return Blended(back, flat, n, t * t * (3 - 2 * t), ref sign);
    }

    /// <summary>The fingers' way as posed, a frame on: <paramref name="step"/> of the way from <paramref name="from"/> to
    /// <paramref name="to"/>, round <paramref name="axis"/> (the palm's facing), <paramref name="most"/> radians at most -
    /// turned, not blended through nothing.</summary>
    public static Vector3 TurnToward(Vector3 from, Vector3 to, Vector3 axis, float step, float most) {
        var n = axis.LengthSquared() > 1e-12f ? Vector3.Normalize(axis) : Vector3.UnitY;
        var a = from - n * Vector3.Dot(from, n);
        var b = to - n * Vector3.Dot(to, n);
        if(a.LengthSquared() < 1e-12f || b.LengthSquared() < 1e-12f) return to;
        a = Vector3.Normalize(a);
        b = Vector3.Normalize(b);
        var angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), n), Vector3.Dot(a, b));
        var turn = Math.Clamp(angle * Math.Clamp(step, 0, 1), -most, most);
        return Vector3.Transform(a, Quaternion.CreateFromAxisAngle(n, turn));
    }
}
