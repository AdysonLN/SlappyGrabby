using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

// A drink on its way down as what it is: bits of it let go one after another, each falling by itself. So it curves away from the lip,
// trails behind a hand that moves, thins as it speeds up, and its end falls after it when the pouring stops.
internal sealed class RpStream {
    internal struct Bit { public Vector3 At, Go; public float R, Age, Born, Ml; public bool Joined, In, Foot; public Vector3 FootAt; public float FootBorn; }   // (Joined: to the one before it. In: through a glass's mouth. Foot: the one before it's landed, there)
    internal struct Drop { public Vector3 At, Go; public float R, Life; }
    internal struct Landing { public Vector3 At; public float Hard, Froth; }
    /// <summary>What it's poured into: the middle of its mouth and how wide that is, how high it stands in there and how wide that is; and the floor, for
    /// what doesn't go in. Open 0: only a floor.</summary>
    internal readonly record struct Vessel(Vector3 Rim, float Open, float Level, float Wide, float Floor);

    private const float G = 9.81f, Every = 1 / 60f;
    internal const int Most = 40, DropsMost = 48;
    private readonly Bit[] bits = new Bit[Most];
    private readonly Drop[] drops = new Drop[DropsMost];
    private int first, count, dropCount;
    private float owed, clock, splash, lowestBorn, lowestFor = -1;
    private Vector3 lipWas, hand, lowestAt; private bool known, flowing;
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

    private const float Slowest = .35f, Fastest = .60f;                             // (more of it's a thicker stream, not one that shoots over the glass)

    /// <summary>How fast it leaves the lip: slow over a wide one, faster out of a neck.</summary>
    internal static float Leaves(float ml, float lip) => Math.Clamp(ml * 1e-6f / (MathF.PI * MathF.Pow(MathF.Min(lip * .42f, .0045f), 2)), Slowest, Fastest);

    /// <summary>Is it in that glass, or on its way in through its mouth; and kept inside its walls.</summary>
    private static bool Goes(ref Vector3 at, ref Vector3 go, Vector3 was, bool in_, in Vessel v) {
        if(v.Open <= 0) return false;
        if(!in_) {
            if(at.Y >= v.Rim.Y) return false;
            var t = was.Y > v.Rim.Y ? (was.Y - v.Rim.Y) / MathF.Max(was.Y - at.Y, 1e-6f) : 0;
            var x = Vector3.Lerp(was, at, t) - v.Rim;
            // (a hair past its edge: down the inside of it still)
            if(was.Y < v.Level || x.X * x.X + x.Z * x.Z > v.Open * v.Open * 1.5f) return false;
        }
        var off = new Vector2(at.X - v.Rim.X, at.Z - v.Rim.Z);
        var most = v.Wide + (v.Open - v.Wide) * Math.Clamp((at.Y - v.Level) / MathF.Max(v.Rim.Y - v.Level, 1e-4f), 0, 1) - .0012f;
        if(off.Length() > most && at.Y < v.Rim.Y) {
            // (down the inside of it)
            off *= MathF.Max(most, 0) / off.Length();
            (at.X, at.Z) = (v.Rim.X + off.X, v.Rim.Z + off.Y);
            (go.X, go.Z) = (go.X * .3f, go.Z * .3f);
        }
        return true;
    }

    /// <param name="into">What it's to land in.</param>
    internal void Step(float dt, Vector3 lip, Vector3 way, float ml, float lipWide, in Vessel into, float froth, Random air) {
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
            var was = b.At;
            b.Go.Y -= G * dt; b.At += b.Go * dt - new Vector3(0, -.5f * G * dt * dt, 0); b.Age += dt;
            b.In = Goes(ref b.At, ref b.Go, was, b.In, into);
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
                var in_ = Goes(ref at, ref go, from, false, into);
                bits[(first + count++) % Most] = new Bit { At = at, Go = go, In = in_, R = Thin(r, v, go.Length()), Age = late, Born = clock - late, Ml = ml * Every, Joined = flowing };
                flowing = true;
            }
        } else { flowing = false; owed = 0; }
        lipWas = lip;
        // landed: each by itself. (Only the lowest was looked at, and one that had missed was on its way to the floor for a third of a second:
        // all that came after it fell through the drink, the glass and the hand meanwhile, and so missed too, for as long as it was poured)
        var kept = 0;
        for(var i = 0; i < count; i++) {
            ref var b = ref bits[(first + i) % Most];
            var y = b.In ? into.Level : into.Floor;
            if(b.At.Y > y) {
                if(kept != i) bits[(first + kept) % Most] = b;
                kept++;
                continue;
            }
            var back = b.Go.Y < -.01f ? (b.At.Y - y) / b.Go.Y : 0;
            var spot = b.At - b.Go * back;
            spot.Y = y;
            if(b.In || into.Open <= 0) { hit += b.Ml; where = spot; fast = MathF.Max(fast, b.Go.Length()); }
            // (the next of them's drawn down to where this one went in)
            if(i + 1 < count) {
                ref var next = ref bits[(first + i + 1) % Most];
                if(next.Joined) (next.Joined, next.Foot, next.FootAt, next.FootBorn) = (false, next.In == b.In || next.At.Y > into.Rim.Y, spot, b.Born);
            } else if(flowing) (lowestAt, lowestBorn, lowestFor) = (spot, b.Born, clock);
        }
        count = kept;
        LandedMl = hit;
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
            // (thrown up in a glass, it stays in there)
            if(into.Open > 0) {
                var off = new Vector2(d.At.X - into.Rim.X, d.At.Z - into.Rim.Z);
                if(off.Length() > into.Wide * .94f) { off *= into.Wide * .94f / off.Length(); (d.At.X, d.At.Z) = (into.Rim.X + off.X, into.Rim.Z + off.Y); }
                if(d.At.Y > into.Rim.Y - .004f && d.Go.Y > 0) d.Go.Y = 0;
            }
            if(d.Life <= 0 || d.Go.Y < 0 && d.At.Y < (into.Open > 0 ? into.Level : into.Floor)) drops[i] = drops[--dropCount];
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
        for(var i = 0; i < count; i++) {
            var b = this[i];
            // (down into what it lands in, not to the last bit that hasn't yet)
            if(b.Foot && b.At.Y > b.FootAt.Y) {
                var down = b.FootAt - Vector3.UnitY * .003f;
                var t = (b.At.Y - down.Y) / MathF.Max(-b.Go.Y, .1f);
                to.Add(new Bit { At = down with { X = b.At.X + (b.In ? b.Go.X * t : b.FootAt.X - b.At.X), Z = b.At.Z + (b.In ? b.Go.Z * t : b.FootAt.Z - b.At.Z) }, Go = b.Go, R = b.R, Age = b.Age + MathF.Max(b.Born - b.FootBorn, 0), Born = b.FootBorn });
                b.Joined = true;
            }
            Add(b);
        }
        if(flowing && ml > .5f && (count > 0 || clock - lowestFor < .05f)) {
            // (all of it's down already: it's hardly any way)
            if(count == 0) to.Add(new Bit { At = lowestAt - Vector3.UnitY * .003f, Go = way * .3f - Vector3.UnitY, R = MathF.Sqrt(ml * 1e-6f / (MathF.PI * 1.2f)), Age = clock - lowestBorn, Born = lowestBorn });
            var v = Leaves(ml, lipWide); Add(new Bit { At = lip, Go = way * v, R = MathF.Sqrt(ml * 1e-6f / (MathF.PI * v)), Born = clock, Joined = true }); }
    }

    /// <summary>The same drink going faster is thinner: what goes past stays the same.</summary>
    private static float Thin(float r, float was, float now) => r * MathF.Sqrt(Math.Clamp(was / MathF.Max(now, .05f), .2f, 1));

    internal void Clear() { count = dropCount = first = 0; Lands = default; flowing = known = false; owed = 0; }
}
