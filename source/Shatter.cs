using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// Glass in pieces: its own model, cut up beforehand (bits.py), every piece on a bone of its own. Thrown apart from where it was hit, each falls,
// hops once or twice and lies flat - on what's under it. What was in it flies as drops and stays as a wet patch. Everybody's screen does this by
// itself from the same number, so they look alike without a word more. After a while it's all gone again. No game in here.
internal sealed class Shatter {
    internal const float FadesFor = 1.1f;
    private enum Kind { Glass, Cap, Ice, Drop, Pool }
    private struct Bit {
        public Kind What; public Vector3 Own, Flat; public float R, Half;      // (as it was in the whole one, model metres)
        public Vector3 At, Speed, Spin; public Quaternion Turn; public float Size, Bounce, Late;
        public Vector3 On, Up; public bool Known, Still, Off; public float Rests; public Vector3 Looked;
    }
    private readonly Bit[] bits; private readonly float size; private readonly bool wall; private readonly Vector3 hitAt, hitWay;
    private Vector3 floorAt, floorUp = Vector3.UnitY; private int asks; private float age, wet;
    private bool poolAsked; private readonly float[] poolWide = { 0, 0 };
    internal float Stays;
    internal readonly bool OnSomebody;                                     // (no wall that: nothing stays on it)
    internal bool Gone => age > Stays + FadesFor;
    internal float Age => age;
    internal Vector3 Middle { get; private set; }
    internal Vector3 HitAt => hitAt;
    internal bool Calm { get; private set; }                      // (nothing moves any more: nothing to work out)
    internal int Count => bits.Length;
    internal IEnumerable<(int What, Vector3 At, bool Off)> Where() { foreach(var b in bits) yield return ((int)b.What, b.At, b.Off); }

    private static Vector3 Unit(Vector3 v, Vector3 or) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : or;
    private static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <param name="grip">Where the whole one was as it went, and how it was turned (its grip point).</param>
    /// <param name="hit">Where it was hit, which way that faces.</param>
    /// <param name="ml">How much was in it.</param>
    internal Shatter(float[][] pieces, Vector3 anchor, float size, Vector3 grip, Quaternion turn, Vector3 hit, Vector3 way, Vector3 speed, Vector3 spin, float ml, bool capped, bool ice, int seed, float stays, bool somebody = false) {
        // (off somebody's shoulder or head: down past them all the same, nothing lies up there)
        if(OnSomebody = somebody) way = Unit(way with { Y = 0 }, Unit(-speed with { Y = 0 }, Vector3.UnitZ));
        (this.size, hitAt, hitWay, Stays) = (size, hit, way, stays);
        wall = MathF.Abs(way.Y) < .55f; wet = Math.Clamp(ml / 330f, 0, 3.2f);
        (floorAt, floorUp) = wall ? (hit - Vector3.UnitY * 9, Vector3.UnitY) : (hit, way.Y > 0 ? way : Vector3.UnitY);
        bits = new Bit[pieces.Length]; var some = new Random(seed);
        float S(float a = -1, float b = 1) => a + (b - a) * some.NextSingle();
        // (off what it hit: a little of that comes back, most of what went along it goes on)
        var into = Vector3.Dot(speed, way); var on = speed - way * into; var back = way * (MathF.Max(0, -into) * (wall ? .045f : .13f)); var off_ = wall ? .45f : 1f; var hard = Math.Clamp(-into, 1.5f, 11); var drops = 0;
        for(var i = 0; i < bits.Length; i++) {
            var p = pieces[i]; ref var b = ref bits[i];
            b.What = (Kind)(int)p[0]; b.Own = new(p[1], p[2], p[3]); b.R = p[4] * size; b.Flat = Unit(new(p[5], p[6], p[7]), Vector3.UnitZ); b.Half = p[8] * size; b.Size = 1; b.Turn = turn; b.Bounce = S(.16f, .38f);
            var r = Vector3.Transform((b.Own - anchor) * size, turn); b.At = grip + r;
            var heavy = b.R > .038f ? .55f : 1f;
            var from = b.At - hit; var near = 1 / (1 + from.Length() / (.05f * size)); var out_ = Unit(from + way * (.02f * size) + new Vector3(S(), S(), S()) * .035f, way);
            // (outwards along what it hit, much more than off it)
            out_ = Unit(out_ - way * (Vector3.Dot(out_, way) * .55f), out_);
            switch(b.What) {
                case Kind.Drop:
                    if(drops++ >= 3 + wet * 9) { b.Off = true; b.Size = 0; break; }
                    b.At = grip + Vector3.Transform((new Vector3(S(-.01f, .01f), S(-.01f, .01f), S(.03f, .11f)) - anchor) * size, turn); var a = S(0, MathF.Tau); Vector3 u = Unit(Vector3.Cross(way, MathF.Abs(way.Y) < .9f ? Vector3.UnitY : Vector3.UnitX), Vector3.UnitX), w = Vector3.Cross(way, u);
                    b.Speed = on * S(.15f, .5f) + (u * MathF.Cos(a) + w * MathF.Sin(a)) * (hard * S(.12f, .42f)) + way * (hard * S(.10f, .34f) * off_); b.Late = S(0, .04f); break;
                case Kind.Pool: b.Off = wet <= .02f; b.Size = 0; b.Turn = Quaternion.Identity; break;
                default:
                    if(b.What == Kind.Cap && !capped || b.What == Kind.Ice && !ice) { b.Off = true; b.Size = 0; break; }
                    var u_ = S(0, 1); b.Speed = on * (.02f + .36f * u_ * u_) * heavy + back * S(.3f, 1.5f) + Vector3.Cross(spin, r) * .25f + out_ * (hard * (.07f + .30f * near * S(.3f, 1)) * heavy) + way * (hard * S(.02f, .20f) * heavy * off_);
                    b.Spin = new Vector3(S(), S(), S()) * ((b.What == Kind.Glass ? 16 : 10) * heavy * (.4f + hard * .08f)) + spin * .3f; break;
            }
            // (never begun in what it hit)
            var deep = Vector3.Dot(b.At - hit, way); if(b.What != Kind.Pool && deep < .004f) b.At += way * (.004f - deep);
        }
        // (what was in it runs on a little, the way it flew)
        var ran = on * .035f; if(ran.Length() is > .22f and var r_) ran *= .22f / r_; if(!wall) floorAt += ran;
        Middle = hit;
    }

    /// <summary>What's under a spot, and which way that faces - the host's.</summary>
    internal delegate (Vector3 At, Vector3 Normal)? Look(Vector3 from, Vector3 way, float far);

    internal void Step(float dt, Look hits) {
        dt = Math.Clamp(dt, 0, .1f); age += dt; asks = 0;
        if(!poolAsked) { poolAsked = true; if(wall) { if(hits(hitAt + hitWay * .06f, -Vector3.UnitY, 9) is { } g && g.Normal.Y > .4f) (floorAt, floorUp) = (g.At, g.Normal); else floorAt = new(hitAt.X, hitAt.Y - 60, hitAt.Z); } Pools(hits); }
        if(!Calm) {
            var busy = false;
            for(var i = 0; i < bits.Length; i++) { ref var b = ref bits[i]; if(b.Off || b.What == Kind.Pool || b.Still) continue; busy = true; Go(ref b, dt, hits); }
            if(!busy && age > 1.2f) Calm = true;
        }
    }

    private void Go(ref Bit b, float dt, Look hits) {
        // (what's under it: asked as it sets off and as it's come a way, a few of them a frame)
        if((!b.Known || Vector2.DistanceSquared(new(b.At.X, b.At.Z), new(b.Looked.X, b.Looked.Z)) > .30f * .30f) && asks < 12) {
            asks++; b.Known = true; b.Looked = b.At;
            if(hits(b.At + Vector3.UnitY * .12f, -Vector3.UnitY, 7) is { } g && g.Normal.Y > .25f) (b.On, b.Up) = (g.At, g.Normal); else (b.On, b.Up) = (new(b.At.X, floorAt.Y, b.At.Z), Vector3.UnitY);
        }
        if(b.Up == default) (b.On, b.Up) = (floorAt, floorUp);
        var n = Math.Clamp((int)MathF.Ceiling(dt * 120), 1, 6); var h = dt / n;
        for(var k = 0; k < n && !b.Still; k++) {
            b.Speed.Y -= 9.81f * h; b.Speed *= 1 - h * (b.What == Kind.Drop ? .9f : .25f); b.At += b.Speed * h;
            var fast = b.Spin.Length(); if(fast > 1e-3f) b.Turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(b.Spin / fast, fast * h) * b.Turn);
            if(b.What == Kind.Drop) {
                var land = Vector3.Dot(b.At - b.On, b.Up); if(land < b.R * .4f || wall && Vector3.Dot(b.At - hitAt, hitWay) < -.01f) { b.Still = b.Off = true; b.Size = 0; }
                continue;
            }
            if(wall && b.At.Y > floorAt.Y + .02f) Against(ref b, hitAt, hitWay, h, false);
            Against(ref b, b.On, b.Up, h, true);
        }
        if(b.At.Y < hitAt.Y - 30) { b.Still = b.Off = true; b.Size = 0; }
    }

    private void Against(ref Bit b, Vector3 at, Vector3 way, float h, bool floor) {
        var flat = Vector3.Transform(b.Flat, b.Turn); var up = Vector3.Dot(flat, way); var tilt = MathF.Sqrt(MathF.Max(0, 1 - up * up));
        // (a flat one's edge is as far down as it's tipped)
        var reach = b.What == Kind.Glass ? b.Half * MathF.Abs(up) + b.R * .82f * tilt : b.Half * MathF.Abs(up) + b.R * .7f * tilt;
        var deep = reach - Vector3.Dot(b.At - at, way);
        if(deep <= 0) return;
        b.At += way * MathF.Min(deep, .012f + deep * .4f);
        var into = Vector3.Dot(b.Speed, way);
        if(into < 0) {
            var along = b.Speed - way * into; var hop = into < -.5f ? -into * b.Bounce : 0;
            b.Speed = along * (into < -.5f ? .58f : MathF.Exp(-h * 12)) + way * hop;
            // (its edge catches: over it goes)
            if(into < -.5f) b.Spin = b.Spin * .55f + Vector3.Cross(way, along) * (.35f / MathF.Max(b.R, .012f)); else b.Spin *= MathF.Exp(-h * 16);
        }
        if(!floor) return;
        // (down onto its flat side, whichever's nearer)
        var to = way * (up < 0 ? -1 : 1); var over = Vector3.Cross(flat, to); b.Spin += over * (260 * h); b.Spin *= MathF.Exp(-h * 7);
        if(b.Speed.Length() < .22f && b.Spin.Length() < 3.2f && tilt < .30f || (b.Rests += h) > 1.6f) {
            if(tilt < .02f || b.Rests > 2.2f) { b.Still = true; b.Speed = b.Spin = default; }
            // (the last of it: laid down)
            var s = tilt > 1e-4f ? Quaternion.CreateFromAxisAngle(Unit(over, Vector3.UnitX), MathF.Asin(MathF.Min(tilt, 1)) * MathF.Min(1, h * 14)) : Quaternion.Identity; b.Turn = Quaternion.Normalize(s * b.Turn); b.Spin *= .8f; b.Speed *= MathF.Exp(-h * 12);
        }
    }

    // ---- what it leaves: on the floor under it, and on a wall it's hit
    private void Pools(Look hits) {
        var n = 0;
        for(var i = 0; i < bits.Length; i++) {
            ref var b = ref bits[i]; if(b.What != Kind.Pool) continue;
            var onWall = n++ == 1; if(b.Off || onWall && (!wall || OnSomebody) || !onWall && floorAt.Y < hitAt.Y - 8.9f) { b.Off = true; continue; }
            var (at, up) = onWall ? (hitAt, hitWay) : (floorAt, floorUp); var wide = MathF.Sqrt(wet) * (onWall ? .62f : wall ? .80f : 1f) * .92f;
            // (only as far as it's even: over a table's edge there'd be nothing under it)
            Vector3 u = Unit(Vector3.Cross(up, MathF.Abs(up.Y) < .9f ? Vector3.UnitY : Vector3.UnitX), Vector3.UnitX), w = Vector3.Cross(up, u);
            for(var tries = 0; tries < 3 && wide > .12f; tries++) {
                var even = true; for(var k = 0; k < 4 && even; k++) { var spot = at + (k < 2 ? u : w) * ((k & 1) == 0 ? 1 : -1) * (.13f * wide); even = hits(spot + up * .06f, -up, .16f) is { } g && MathF.Abs(Vector3.Dot(g.At - at, up)) < .02f; }
                if(even) break; wide *= .55f;
            }
            // (off a wall it has to get down there first)
            b.Late = wall && !onWall ? MathF.Sqrt(MathF.Max(0, hitAt.Y - floorAt.Y) / 4.9f) : 0; poolWide[onWall ? 1 : 0] = wide; b.At = at + up * .0015f;
            // (on a wall its long way's down; on the floor any way round)
            var a = i * 1.7f + hitAt.X * 3; var x = onWall ? u : u * MathF.Cos(a) + w * MathF.Sin(a); var y = Vector3.Cross(up, x);
            b.Turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, up.X, up.Y, up.Z, 0, 0, 0, 0, 1)));
        }
    }

    /// <summary>Every bone of it, as the model's drawn at that spot, turned that way, that big: piece by piece from its own middle.</summary>
    internal void Pose(Span<Part> parts, Vector3 at, Quaternion turn, Vector3 anchor) {
        var back = Quaternion.Conjugate(turn); var fade = age > Stays ? 1 - Ease((age - Stays) / FadesFor) : 1; var pool = 0;
        for(var i = 0; i < parts.Length; i++) {
            if(i == 0 || i > bits.Length) { parts[i] = Part.Identity; continue; }
            ref var b = ref bits[i - 1]; var own = b.Own; var scale = Vector3.One * b.Size * fade; var q = b.Turn; var spot = b.At;
            if(b.What == Kind.Pool) {
                var onWall = pool++ == 1; var wide = poolWide[onWall ? 1 : 0]; var grown = b.Off ? 0 : (.35f + .65f * Ease((age - b.Late) / (onWall ? .5f : 1.3f))) * wide / size * Ease((age - b.Late) / .10f) * fade;
                scale = new(grown, grown, MathF.Min(grown, 1)); if(onWall) { scale.Y *= 1 + .9f * Ease(age / 5); spot -= Vector3.UnitY * (.09f * wide * Ease(age / 5)); }
            } else if(b.What == Kind.Drop && !b.Off) {
                // (drawn out the way it flies)
                var fast = b.Speed.Length(); var z = Unit(b.Speed, Vector3.UnitY); q = Onto(z); scale = new Vector3(1, 1, 1 + MathF.Min(fast * .28f, 1.8f)) * Ease((age - b.Late) / .05f);
            }
            scale = Vector3.Max(scale, new(.0001f));
            parts[i] = Part.Map(own, Vector3.Transform(spot - at, back) / size + anchor, Quaternion.Normalize(back * q), scale);
        }
    }
    private static Quaternion Onto(Vector3 z) { var d = z.Z; if(d < -.9999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI); var c = Vector3.Cross(Vector3.UnitZ, z); return Quaternion.Normalize(new(c.X, c.Y, c.Z, 1 + d)); }

    /// <summary>How hard something has to hit it, metres a second. Thin glass goes sooner than a bottle; thrown on purpose, nearly at once.</summary>
    internal static float Breaks(string type, bool thrown) {
        var own = type switch {
            "martini" or "coupe" or "wine" or "highball" or "shot" or "latte" or "soda" => 3.3f,
            "ashtray" => 7.5f, "whiskey" or "champagne" or "liqueur" => 5.6f, "bottle" or "vodka" or "sake" or "winebottle" or "beer_amber" or "beer_lager" or "juice" or "syrup" or "decanter" => 5.0f,
            _ => 3.8f };
        return thrown ? MathF.Min(own, type == "ashtray" ? 5.5f : 2.4f) : own;
    }
}
