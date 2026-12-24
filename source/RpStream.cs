using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A drink on its way down as what it is: bits of it let go one after another, each falling by itself. So it curves away from the lip,
// trails behind a hand that moves, thins as it speeds up, and its end falls after it when the pouring stops.
internal sealed class RpStream {
    internal struct Bit { public Vector3 At, Go; public float R, Age, Born, Ml; public bool Joined; }   // (Joined: to the one before it)
    internal struct Drop { public Vector3 At, Go; public float R, Life; }
    internal struct Landing { public Vector3 At; public float Hard, Froth; }

    private const float G = 9.81f, Every = 1 / 60f;
    internal const int Most = 40, DropsMost = 48;
    private readonly Bit[] bits = new Bit[Most];
    private readonly Drop[] drops = new Drop[DropsMost];
    private int first, count, dropCount;
    private float owed, clock, splash, lastBorn, lastR, landedAt = -1;
    private Vector3 lipWas, hand; private bool known, flowing, broken;
    internal Landing Lands;
    internal float LandedMl;                                             // (this step)
    internal int Count => count;
    internal ref readonly Bit this[int i] => ref bits[(first + i) % Most];  // (the oldest, the lowest, first)
    internal ReadOnlySpan<Drop> Drops => drops.AsSpan(0, dropCount);

    /// <summary>Where the lip has to be for it to land there: how far it's carried on the way.</summary>
    internal static Vector3 Ahead(Vector3 leaves, float drop) {
        var t = (leaves.Y + MathF.Sqrt(leaves.Y * leaves.Y + 2 * G * MathF.Max(drop, 0))) / G;
        return new Vector3(leaves.X * t, 0, leaves.Z * t);
    }

    /// <summary>How fast it leaves the lip: slow over a wide one, faster out of a neck.</summary>
    internal static float Leaves(float ml, float lip) => Math.Clamp(ml * 1e-6f / (MathF.PI * MathF.Pow(MathF.Min(lip * .42f, .0045f), 2)), .22f, 1.1f);

    /// <param name="ground">The height it lands at (a drink's surface, a table), there.</param>
    internal void Step(float dt, Vector3 lip, Vector3 way, float ml, float lipWide, Func<Vector3, float> ground, float froth, Random air) {
        dt = Math.Clamp(dt, 0, .1f);
        if(!known) { lipWas = lip; known = true; }
        clock += dt; LandedMl = 0;
        // (the hand's own speed goes with it, evened out: an arm's animation comes in little jerks)
        var now = dt > 0 ? (lip - lipWas) / dt : default;
        if(now.Length() > 1.2f) now = Vector3.Normalize(now) * 1.2f;
        hand += (now - hand) * (1 - MathF.Exp(-dt * 14));
        // what's falling already
        var hit = 0f; Vector3 where = default; var fast = 0f;
        for(var i = 0; i < count; i++) {
            ref var b = ref bits[(first + i) % Most];
            b.Go.Y -= G * dt; b.At += b.Go * dt - new Vector3(0, -.5f * G * dt * dt, 0); b.Age += dt;
            b.R = Thin(b.R, b.Go.Length() - G * dt * Math.Clamp(-b.Go.Y / MathF.Max(b.Go.Length(), .01f), 0, 1), b.Go.Length());
        }
        // let go of: one every sixtieth, from where the lip was then
        if(ml > .5f) {
            var v = Leaves(ml, lipWide);
            var r = MathF.Sqrt(ml * 1e-6f / (MathF.PI * v));
            for(owed += dt; owed >= Every; owed -= Every) {
                var late = owed - Every;                                  // (how long ago that was)
                var from = Vector3.Lerp(lip, lipWas, dt > 0 ? Math.Clamp(late / dt, 0, 1) : 0);
                var go = way * v + hand * .8f;
                var at = from + go * late - Vector3.UnitY * (.5f * G * late * late);
                go.Y -= G * late;
                if(count == Most) { first = (first + 1) % Most; count--; }
                bits[(first + count++) % Most] = new Bit { At = at, Go = go, R = Thin(r, v, go.Length()), Age = late, Born = clock - late, Ml = ml * Every, Joined = flowing };
                flowing = true;
            }
        } else { flowing = false; owed = 0; }
        lipWas = lip;
        // landed
        while(count > 0) {
            ref var b = ref bits[first];
            var y = ground(b.At);
            if(b.At.Y > y) break;
            var back = b.Go.Y < -.01f ? (b.At.Y - y) / b.Go.Y : 0;
            hit += b.Ml; lastBorn = b.Born; lastR = b.R; where = b.At - b.Go * back; where.Y = y; fast = MathF.Max(fast, b.Go.Length());
            first = (first + 1) % Most; count--;
            if(count > 0) broken = !bits[first].Joined;
        }
        LandedMl = hit;
        if(hit > 0) landedAt = clock;
        else if(count == 0) landedAt = -1;
        var hard = hit > 0 ? Math.Clamp(fast * .30f, 0, 1) : 0;
        Lands.Hard += (hard - Lands.Hard) * (1 - MathF.Exp(-dt * (hard > Lands.Hard ? 30 : 5)));
        Lands.Froth += ((hit > 0 ? froth : 0) - Lands.Froth) * (1 - MathF.Exp(-dt * (hit > 0 ? 5 : 1.1f)));
        if(hit > 0) Lands.At = Vector3.DistanceSquared(where, Lands.At) > .0025f ? where : Vector3.Lerp(Lands.At, where, 1 - MathF.Exp(-dt * 25));
        // a few drops thrown up: more, and higher, the further it's fallen
        for(splash += hit > 0 ? dt * 34 * fast * fast / 4 : 0; splash >= 1; splash--) {
            if(dropCount >= DropsMost) break;
            var (s, c) = MathF.SinCos(air.NextSingle() * MathF.Tau);
            var up = (.25f + .55f * air.NextSingle()) * MathF.Sqrt(MathF.Min(fast, 3));
            drops[dropCount++] = new Drop { At = where + new Vector3(c, .5f, s) * .003f, Go = new Vector3(c, 0, s) * (.05f + .16f * air.NextSingle()) * fast + Vector3.UnitY * up, R = .0006f + .0011f * air.NextSingle() * air.NextSingle(), Life = .6f };
        }
        for(var i = dropCount - 1; i >= 0; i--) {
            ref var d = ref drops[i];
            d.Go.Y -= G * dt; d.At += d.Go * dt; d.Life -= dt;
            if(d.Life <= 0 || d.Go.Y < 0 && d.At.Y < ground(d.At)) drops[i] = drops[--dropCount];
        }
    }

    /// <summary>What's to be drawn: the bits from the lowest up, and between two of them as they'd have fallen (a curve, not a corner).</summary>
    internal void Line(List<Bit> to, Vector3 lip, Vector3 way, float ml, float lipWide, int each) {
        to.Clear();
        void Add(in Bit b) {
            if(to.Count > 0 && b.Joined) {
                var a = to[^1];
                var t = a.Born - b.Born;                                  // (a is the older)
                for(var k = 1; k < each && MathF.Abs(t) > 1e-5f; k++) {
                    float u = (float)k / each, u2 = u * u, u3 = u2 * u, h = MathF.Abs(t);
                    // (up the stream, so against the way they go)
                    to.Add(new Bit { At = a.At * (2 * u3 - 3 * u2 + 1) - a.Go * (h * (u3 - 2 * u2 + u)) + b.At * (3 * u2 - 2 * u3) - b.Go * (h * (u3 - u2)),
                        Go = Vector3.Lerp(a.Go, b.Go, u), R = a.R + (b.R - a.R) * u, Age = a.Age + (b.Age - a.Age) * u, Born = a.Born + (b.Born - a.Born) * u, Joined = true });
                }
            }
            to.Add(b);
        }
        // (down into what it lands in, not to the last bit that hasn't yet)
        if(count > 0 && landedAt >= 0 && clock - landedAt < .05f && !broken) {
            var low = this[0];
            var into = Lands.At - Vector3.UnitY * .003f;
            if(low.At.Y > into.Y && low.Born > lastBorn) to.Add(new Bit { At = into with { X = low.At.X + low.Go.X * (low.At.Y - into.Y) / MathF.Max(-low.Go.Y, .1f), Z = low.At.Z + low.Go.Z * (low.At.Y - into.Y) / MathF.Max(-low.Go.Y, .1f) }, Go = low.Go, R = MathF.Min(lastR, low.R), Age = low.Age + (low.Born - lastBorn), Born = lastBorn });
        }
        for(var i = 0; i < count; i++) { var b = this[i]; if(i == 0) b.Joined = to.Count > 0; Add(b); }
        if(flowing && count > 0 && ml > .5f) { var v = Leaves(ml, lipWide); Add(new Bit { At = lip, Go = way * v, R = MathF.Sqrt(ml * 1e-6f / (MathF.PI * v)), Born = clock, Joined = true }); }
    }

    /// <summary>The same drink going faster is thinner: what goes past stays the same.</summary>
    private static float Thin(float r, float was, float now) => r * MathF.Sqrt(Math.Clamp(was / MathF.Max(now, .05f), .2f, 1));

    internal void Clear() { count = dropCount = first = 0; Lands = default; flowing = known = false; owed = 0; }
}
