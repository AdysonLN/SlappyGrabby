using System;
using System.Collections.Generic;
using System.Numerics;

namespace SlappyProps;

/// <summary>A bet at roulette: on which of the wheel's spots, how much.</summary>
internal readonly record struct WheelBet(int On, long Much);

// A roulette table's own: the numbers round its wheel, everything there's to bet on and where on the cloth that is, how the ball runs. One nought.
// The table's axes: x along it, the wheel at +x; whoever deals stands at -y, those who bet sit at +y and round the end, and read it from there.
internal static class Wheel {
    internal const int Numbers = 37, SpotsEach = 12;
    internal const float Long = 2.50f, Wide = 1.15f, CellX = .084f, CellY = .088f, FieldX = .26f, FieldY = .059f, Strip = .070f;
    internal static readonly Vector2 Middle = new(.86f, 0); internal const float Bowl = .374f, BallSize = .0095f;
    internal static readonly int[] Order = { 0, 32, 15, 19, 4, 21, 2, 25, 17, 34, 6, 27, 13, 36, 11, 30, 8, 23, 10, 5, 24, 16, 33, 1, 20, 14, 31, 9, 22, 18, 29, 7, 28, 12, 35, 3, 26 };
    internal static bool Red(int n) => n is 1 or 3 or 5 or 7 or 9 or 12 or 14 or 16 or 18 or 19 or 21 or 23 or 25 or 27 or 30 or 32 or 34 or 36;
    internal static string Colour(int n) => n == 0 ? "green" : Red(n) ? "red" : "black";

    /// <summary>Something to bet on: which numbers it's for, what it pays to one, where the chips go.</summary>
    internal sealed record Spot(string Name, int[] On, int Pays, Vector2 At, Vector2 Half) { private readonly ulong Bits = Of(On); private static ulong Of(int[] on) { var b = 0UL; foreach(var n in on) b |= 1UL << n; return b; } public bool Has(int n) => (Bits >> n & 1) != 0; }
    internal static readonly Spot[] Spots = Made(); internal static readonly int Inside = Array.FindIndex(Spots, s => s.Name == "1st 12");
    /// <summary>A number's middle: which column of three it's in goes along the table, away from the wheel.</summary>
    internal static Vector2 At(int n) => n == 0 ? new(FieldX + CellX * .42f, FieldY - 1.5f * CellY) : new(FieldX - CellX * ((n - 1) / 3 + .5f), FieldY - CellY * ((n - 1) % 3 + .5f));
    private static Spot[] Made() {
        var s = new List<Spot>(160); void Add(string name, int pays, Vector2 at, params int[] on) => s.Add(new(name, on, pays, at, new(.014f, .014f)));
        for(var n = 0; n < Numbers; n++) s.Add(new(n.ToString(), new[] { n }, 35, At(n), new(CellX / 2, n == 0 ? 1.5f * CellY : CellY / 2)));
        for(var n = 1; n <= 33; n++) Add($"{n} and {n + 3}", 17, (At(n) + At(n + 3)) / 2, n, n + 3);
        for(var n = 1; n <= 36; n++) if(n % 3 != 0) Add($"{n} and {n + 1}", 17, (At(n) + At(n + 1)) / 2, n, n + 1);
        for(var n = 1; n <= 3; n++) Add($"0 and {n}", 17, new(FieldX, At(n).Y), 0, n);
        for(var n = 1; n <= 34; n += 3) Add($"{n} to {n + 2}", 11, new(At(n).X, FieldY - 3 * CellY), n, n + 1, n + 2);
        for(var n = 1; n <= 32; n++) if(n % 3 != 0) Add($"{n}, {n + 1}, {n + 3}, {n + 4}", 8, (At(n) + At(n + 4)) / 2, n, n + 1, n + 3, n + 4);
        for(var n = 1; n <= 2; n++) Add($"0, {n}, {n + 1}", 11, new(FieldX, (At(n).Y + At(n + 1).Y) / 2), 0, n, n + 1);
        Add("0 to 3", 8, new(FieldX, FieldY - 3 * CellY), 0, 1, 2, 3);
        for(var n = 1; n <= 31; n += 3) Add($"{n} to {n + 5}", 5, new((At(n).X + At(n + 3).X) / 2, FieldY - 3 * CellY), n, n + 1, n + 2, n + 3, n + 4, n + 5);
        int[] Those(Func<int, bool> which) { var l = new List<int>(18); for(var n = 1; n <= 36; n++) if(which(n)) l.Add(n); return l.ToArray(); }
        for(var k = 0; k < 3; k++) { var d = k; s.Add(new(k == 0 ? "1st 12" : k == 1 ? "2nd 12" : "3rd 12", Those(n => (n - 1) / 12 == d), 2, new(FieldX - CellX * (4 * k + 2), FieldY + Strip / 2), new(CellX * 2, Strip / 2))); }
        for(var k = 0; k < 3; k++) { var r = k; s.Add(new(k == 0 ? "1st column" : k == 1 ? "2nd column" : "3rd column", Those(n => (n - 1) % 3 == r), 2, new(FieldX - CellX * 12.5f, FieldY - CellY * (k + .5f)), new(CellX / 2, CellY / 2))); }
        (string, Func<int, bool>)[] even = { ("1 to 18", n => n <= 18), ("Even", n => n % 2 == 0), ("Red", Red), ("Black", n => !Red(n)), ("Odd", n => n % 2 == 1), ("19 to 36", n => n > 18) };
        for(var k = 0; k < 6; k++) s.Add(new(even[k].Item1, Those(even[k].Item2), 1, new(FieldX - CellX * (2 * k + 1), FieldY + 1.5f * Strip), new(CellX, Strip / 2)));
        return s.ToArray();
    }
    /// <summary>What's bet on there: a line or a corner if it's near enough to one, else the field it's in. -1: nothing.</summary>
    internal static int Under(Vector2 at) {
        var best = -1; var least = 1f;
        for(var i = Numbers; i < Inside; i++) { var d = Vector2.Distance(at, Spots[i].At) / .0175f; if(d < least) (least, best) = (d, i); }
        if(best >= 0) return best;
        for(var i = 0; i < Spots.Length; i++) { if(i == Numbers) i = Inside; var d = Vector2.Abs(at - Spots[i].At); if(d.X <= Spots[i].Half.X && d.Y <= Spots[i].Half.Y) return i; } return -1;
    }

    // ---- the wheel, the ball
    // It's told where it ends as it's thrown; everybody's screen runs it there by itself. Seen from the wheel the ball comes round by so much and stops at its number;
    // the wheel goes on turning under it the other way.
    internal const float Thrown = 1.35f, Drops = 6.3f, Rests = 9.0f, Lasts = 9.6f;                 // (seconds from when it's begun: out of the hand; off the track; in its number; till it's called)
    private const float Track = .321f, TrackHigh = .0635f, Ring = .213f, RingHigh = .0325f, Pocket = .165f, PocketHigh = .0155f, Turns = -.85f;
    /// <summary>Which way round the hand is that throws it, radians (the table's axes, from the wheel's middle).</summary>
    internal static float HandAt { get; } = -2.62f;
    /// <summary>How far round a number is on the wheel itself.</summary>
    internal static float Where(int number) => Array.IndexOf(Order, number) * MathF.Tau / Numbers;
    private static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    /// <summary>How far the wheel's turned since it was begun: as slowly as before, given a push by hand, then on and on, less and less so.</summary>
    internal static float TurnedBy(float t) {
        const float at = .35f, lasts = .5f, slow = .055f; if(t <= at) return Idle * t; var by = Idle * at; var u = MathF.Min(t - at, lasts); by += Idle * u + (Turns - Idle) * u * u / (2 * lasts); if(t <= at + lasts) return by;
        var v = t - at - lasts; var till = MathF.Log(Turns / Idle) / slow; var w = MathF.Min(v, till); by += Turns * (1 - MathF.Exp(-slow * w)) / slow; return v > till ? by + Idle * (v - till) : by;
    }
    internal const float Idle = -.16f;
    // (how fast it comes round, seen from the wheel: at the throw, off the track, down among the numbers, still)
    private static readonly (float At, float Fast)[] Pace = { (Thrown, 10.4f), (Drops, 3.9f), (Lands, 1.15f), (8.55f, 0) }; internal const float Lands = 7.35f;
    /// <summary>What's left of that from then on.</summary>
    private static float Left(float t) {
        var sum = 0f; for(var i = 0; i + 1 < Pace.Length; i++) { var (a, x) = Pace[i]; var (b, y) = Pace[i + 1]; var from = Math.Clamp(t, a, b); var fast = x + (y - x) * (from - a) / (b - a); sum += (fast + y) / 2 * (b - from); } return sum;
    }
    /// <summary>Where the ball is, metres from the wheel's middle over the cloth, so long after it was begun. turn: how the wheel stood then; from: where the ball lay till then (in which number).</summary>
    internal static Vector3 BallAt(int number, int from, float turn, float t) {
        Vector3 On(float a, float r, float h) => new(r * MathF.Cos(a), r * MathF.Sin(a), h); var wheel = turn + TurnedBy(t); if(t >= Rests) return On(wheel + Where(number), Pocket, PocketHigh);
        // (picked up from where it lay, to the track)
        if(t < Thrown) { var hand = On(HandAt, Track, TrackHigh); if(from < 0) return hand; var lay = On(wheel + Where(from), Pocket, PocketHigh); var u = Smooth((t - .55f) / .6f); var p = Vector3.Lerp(lay, hand, u); p.Z += .10f * 4 * u * (1 - u); return p; }
        // (a little faster or slower all the way, so that it leaves from where the hand is and ends in its number)
        var whole = Left(Thrown); var off = HandAt - (turn + TurnedBy(Thrown) + Where(number) + whole); off -= MathF.Tau * MathF.Round(off / MathF.Tau); var angle = wheel + Where(number) + Left(t) * (whole + off) / whole;
        if(t <= Drops) return On(angle, Track, TrackHigh);
        if(t <= Lands) { var u = (t - Drops) / (Lands - Drops); return On(angle, Track + (Ring - Track) * u * u, TrackHigh + (RingHigh - TrackHigh) * u * u + .016f * MathF.Abs(MathF.Sin(u * MathF.PI * 2)) * u); }
        // (three hops among them, lower each time)
        var v = (t - Lands) / (Rests - Lands); var (k, high) = v < .42f ? (v / .42f, .036f) : v < .74f ? ((v - .42f) / .32f, .016f) : ((v - .74f) / .26f, .006f); var deep = Smooth(v / .42f);
        return On(angle, Ring + (Pocket - Ring) * deep + (v < .42f ? .018f * MathF.Sin(MathF.PI * k) : 0), RingHigh + (PocketHigh - RingHigh) * deep + high * 4 * k * (1 - k));
    }
    /// <summary>When it's heard to hit something, seconds from its start, how hard.</summary>
    internal static readonly (float At, float Loud)[] Knocks = { (6.82f, .5f), (Lands, 1f), (8.043f, .8f), (8.571f, .55f), (Rests, .4f) };
}
