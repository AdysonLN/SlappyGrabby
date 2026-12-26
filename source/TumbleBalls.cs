using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace GrabbySlappy;

// Balls, a hoop, darts, a dart board: what they add to how things fall (Tumble.cs). A ball is only its middle and how big it is. A hoop's a few
// boxes, poles and a ring that never move. A dart goes where its point goes, and stays in what it hits. No game in here.
internal sealed partial class Tumble {
    /// <summary>A piece of something that stands there for good. Its own axes. Box: middle, half. Pole: from, to, how thick. Ring: middle, how wide, how thick (lying flat).</summary>
    internal readonly record struct Piece(int What, Vector3 A, Vector3 B, float R, float Bounce = .6f) {
        internal static Piece Box(Vector3 at, Vector3 half, float bounce = .6f) => new(0, at, half, 0, bounce);
        internal static Piece Pole(Vector3 from, Vector3 to, float r) => new(1, from, to, r, .55f);
        internal static Piece Ring(Vector3 at, float wide, float r) => new(2, at, new(wide, 0, 0), r, .62f);
        /// <summary>How far a place is off it, which way's out.</summary>
        internal float Off(Vector3 p, out Vector3 way) {
            if(What == 0) {
                var d = p - A; var q = Vector3.Clamp(d, -B, B); var o = d - q; var far = o.Length();
                if(far > 1e-6f) { way = o / far; return far; }
                var deep = B - Vector3.Abs(d);
                if(deep.X <= deep.Y && deep.X <= deep.Z) { way = new(d.X < 0 ? -1 : 1, 0, 0); return -deep.X; }
                if(deep.Y <= deep.Z) { way = new(0, d.Y < 0 ? -1 : 1, 0); return -deep.Y; }
                way = new(0, 0, d.Z < 0 ? -1 : 1); return -deep.Z;
            }
            Vector3 on;
            if(What == 1) { var ab = B - A; on = A + ab * Math.Clamp(Vector3.Dot(p - A, ab) / ab.LengthSquared(), 0, 1); }
            else { var f = new Vector3(p.X - A.X, p.Y - A.Y, 0); var l = f.Length(); on = A + (l > 1e-5f ? f / l : Vector3.UnitX) * B.X; }
            var v = p - on; var r = v.Length(); way = r > 1e-6f ? v / r : Vector3.UnitZ;
            return r - R;
        }
    }
    /// <summary>A net: where its ring is, how wide, how far it hangs down.</summary>
    internal readonly record struct Mesh(Vector3 At, float Wide, float Down);

    internal static Shape Ball(float r, float mass, float bounce, float grip, string sounds) {
        var s = Shape.Make(Array.Empty<Vector2>(), new Vector3(r), default, mass, bounce, grip, sounds);
        s.Ball = r; s.Far = r; s.InertiaInv = new Vector3(1 / (.66f * mass * r * r));
        return s;
    }
    internal static Shape Stands(Piece[] of, float far, string sounds, Mesh? net = null, Vector3? target = null, float wide = 0) {
        var s = Shape.Make(Array.Empty<Vector2>(), new Vector3(.2f), default, 60, .7f, .5f, sounds);
        s.Pieces = of; s.Far = far; s.Net = net; s.Target = target; s.TargetWide = wide;
        return s;
    }
    internal static Shape Point(Vector3 half, Vector3 middle, float tip, float mass, string sounds) {
        var s = Shape.Make(Array.Empty<Vector2>(), half, middle, mass, .25f, .55f, sounds);
        s.Tip = tip;
        return s;
    }

    /// <summary>One of them's not like the others: met here.</summary>
    private static bool Odd(Shape s) => s.Ball > 0 || s.Pieces != null || s.Tip > 0;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Meet(Body a, Body b, float h) {
        if(a.S.Tip > 0 && a.Flies || b.S.Tip > 0 && b.Flies) { if(a.S.Tip > 0 && a.Flies) IntoTarget(a, b); else IntoTarget(b, a); return; }
        // (one that's stuck somewhere, or lies there: nothing minds it)
        if(a.S.Tip > 0 && a.Asleep || b.S.Tip > 0 && b.Asleep) return;
        if(a.S.Ball > 0 && b.S.Ball > 0) {
            var gap = a.At - b.At; var far = gap.Length(); var deep = a.S.Ball + b.S.Ball - far;
            if(deep > 0 && far > 1e-5f) { var n = gap / far; Hits(a, b, n * -a.S.Ball, n * b.S.Ball, n, deep, h); }
            return;
        }
        if(b.S.Ball > 0) (a, b) = (b, a);
        if(b.S.Pieces != null || a.S.Pieces != null) {
            if(a.S.Pieces != null) (a, b) = (b, a);
            if(b.S.Pieces == null) return;
            var back = Quaternion.Conjugate(b.Turn);
            if(a.S.Ball > 0) {
                var p = Vector3.Transform(a.At - b.At, back);
                foreach(var one in b.S.Pieces!) { var off = one.Off(p, out var way) - a.S.Ball; if(off < 0) { b.S.Bounce = one.Bounce; var n = Vector3.Transform(way, b.Turn); Hits(a, b, n * -a.S.Ball, a.At - n * a.S.Ball - b.At, n, -off, h); p = Vector3.Transform(a.At - b.At, back); } }
                if(b.S.Net is { } net) Through(a, b, net, p, h);
                return;
            }
            // (a glass, a bottle: by its corners)
            for(var i = 0; i < 26; i++) {
                var r = Vector3.Transform(Corner(i) * a.S.Half, a.Turn); var p = Vector3.Transform(a.At + r - b.At, back);
                foreach(var one in b.S.Pieces!) if(one.Off(p, out var way) is < 0 and var off) { b.S.Bounce = one.Bounce; Hits(a, b, r, a.At + r - b.At, Vector3.Transform(way, b.Turn), -off, h); break; }
            }
            return;
        }
        if(a.S.Ball <= 0) { OnThing(a, b, h); OnThing(b, a, h); return; }
        // a ball and something else: the nearest of that
        var q = Vector3.Transform(a.At - b.At, Quaternion.Conjugate(b.Turn)); float d; Vector3 o;
        if(!b.S.Round) d = Piece.Box(default, b.S.Half).Off(q, out o); else d = OffRound(b.S, q, out o);
        if(d >= a.S.Ball) return;
        var way_ = Vector3.Transform(o, b.Turn); Hits(a, b, way_ * -a.S.Ball, a.At - way_ * a.S.Ball - b.At, way_, a.S.Ball - d, h);
    }
    private void Hits(Body a, Body b, Vector3 ra, Vector3 rb, Vector3 n, float deep, float h) {
        var grip = MathF.Min(a.S.Grip, b.S.Grip);
        if(!a.Asleep) Out(a, b, ra, rb, n, deep, grip, default, h); else if(!b.Asleep) Out(b, a, rb, ra, -n, deep, grip, default, h);
    }
    /// <summary>How far off a round thing's outside (its rings, up its own Z).</summary>
    private static float OffRound(Shape s, Vector3 p, out Vector3 way) {
        var far = new Vector2(p.X, p.Y).Length(); var dir = far > 1e-5f ? new Vector2(p.X, p.Y) / far : Vector2.UnitX; var at = new Vector2(p.Z, far); var best = float.MaxValue; Vector2 near = default; var r = s.Rings;
        void Try(Vector2 a, Vector2 b) { var ab = b - a; var on = a + ab * Math.Clamp(Vector2.Dot(at - a, ab) / MathF.Max(ab.LengthSquared(), 1e-9f), 0, 1); var d = Vector2.DistanceSquared(at, on); if(d < best) { best = d; near = on; } }
        Try(new(r[0].X, 0), r[0]); for(var i = 1; i < r.Length; i++) Try(r[i - 1], r[i]); Try(r[^1], new(r[^1].X, 0));
        var o = at - near; var l = o.Length(); var in_ = Inside(s, p, out var deep, out var n);
        if(in_ || l < 1e-6f) { way = in_ ? n : Vector3.UnitZ; return -deep; }
        o /= l; way = new Vector3(dir * o.Y, o.X); return l;
    }

    // ---- a net: what drops in is slowed, taken to the middle, and drops out of it
    private static void Through(Body a, Body b, in Mesh net, Vector3 p, float h) {
        var off = new Vector2(p.X - net.At.X, p.Y - net.At.Y); var low = net.At.Z - p.Z; var far = off.Length();
        if(low < -a.S.Ball * .3f || low > net.Down + .02f || far > net.Wide) return;
        var axis = Vector3.Transform(Vector3.UnitZ, b.Turn); var v = a.Speed; var down = -Vector3.Dot(v, axis); var flat = v + axis * down;
        if(down <= 0) return;                                    // (from below: only in the way)
        var hold = Math.Clamp(low / .10f, 0, 1); var narrow = MathF.Max(net.Wide - low * .30f - a.S.Ball, .012f);
        // (speed's told by where it goes: put there)
        var back = flat * (1 - MathF.Exp(-h * 16 * hold)); var brake = MathF.Max(0, down - 2.1f) * (1 - MathF.Exp(-h * 13 * hold));
        a.At += (axis * brake - back) * h;
        if(far > narrow) { var to = Vector3.Transform(new Vector3(off / far, 0), b.Turn); a.At -= to * MathF.Min((far - narrow) * MathF.Min(1, h * 60), .02f); }
    }

    // ---- a dart
    /// <summary>(Each small step) its point where it goes. Into something hard enough on: it stays there.</summary>
    private bool Dart(Body b, float h) {
        if(b.S.Tip <= 0 || !b.Flies) return false;
        var v = b.Speed; var fast = v.Length();
        if(fast < 2.2f) { b.Flies = false; return false; }
        // (after its own point: its feathers see to that)
        var axis = Vector3.Transform(Vector3.UnitZ, b.Turn); var to = v / fast; var cross = Vector3.Cross(axis, to); var s = cross.Length(); var by = MathF.Atan2(s, Vector3.Dot(axis, to));
        if(s > 1e-6f) b.Turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(cross / s, by * (1 - MathF.Exp(-h * 26))) * b.Turn);
        b.Turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(to, 9 * h) * b.Turn);
        b.Spin = default;
        axis = Vector3.Transform(Vector3.UnitZ, b.Turn);
        var tip = b.At + axis * b.S.Tip; var was = b.AtWas + Vector3.Transform(Vector3.UnitZ, b.TurnWas) * b.S.Tip;
        for(var k = 0; k < b.Tris; k++) {
            var t = b.Near[k]; var n = b.World.Way(t); float d0 = b.World.Over(t, was), d1 = b.World.Over(t, tip);
            if(d1 > 0 || d0 < -.012f || Vector3.Dot(n, to) > -.05f) continue;
            var u = d0 - d1 > 1e-6f ? Math.Clamp(d0 / (d0 - d1), 0, 1) : 1; var at = Vector3.Lerp(was, tip, u);
            if(!b.World.Depth(t, at, .002f, at, out _, out _, out _)) continue;
            Stick(b, at, axis, -Vector3.Dot(n, axis), fast); return true;
        }
        return true;
    }
    private void Stick(Body b, Vector3 at, Vector3 axis, float square, float fast) {
        b.Flies = false; b.Knocked = MathF.Max(b.Knocked, fast);
        // (too flat on, too slow: it's off again and drops)
        if(square < .42f || fast < 3) { b.At = at - axis * (b.S.Tip + .004f); b.AtWas = b.At; b.Speed *= -.12f; b.Spin = new Vector3(3, 1, 2); return; }
        b.At = at - axis * (b.S.Tip - .013f); b.Speed = b.Spin = default; b.AtWas = b.At; b.TurnWas = b.Turn; b.Asleep = true; b.Stuck = true;
    }
    /// <summary>Through the front of a board.</summary>
    private void IntoTarget(Body a, Body b) {
        if(b.S.Target is not { } mid || a.Asleep) return;
        var back = Quaternion.Conjugate(b.Turn); var axis = Vector3.Transform(Vector3.UnitZ, a.Turn);
        var tip = Vector3.Transform(a.At + axis * a.S.Tip - b.At, back) - mid; var was = Vector3.Transform(a.AtWas + Vector3.Transform(Vector3.UnitZ, a.TurnWas) * a.S.Tip - b.At, back) - mid;
        // (its front looks along -Y)
        if(was.Y > .004f || tip.Y < 0) return;
        var u = tip.Y - was.Y > 1e-6f ? Math.Clamp(-was.Y / (tip.Y - was.Y), 0, 1) : 1; var at = Vector3.Lerp(was, tip, u);
        if(new Vector2(at.X, at.Z).Length() > b.S.TargetWide) return;
        Stick(a, b.At + Vector3.Transform(at + mid, b.Turn), axis, Vector3.Dot(axis, Vector3.Transform(Vector3.UnitY, b.Turn)), a.Speed.Length());
    }

    // ---- a ball on the world, against a leg
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void BallOnWorld(Body b, float h) {
        for(var k = 0; k < b.Tris; k++) if(b.World.Depth(b.Near[k], b.At, b.S.Ball, b.AtWas, out var deep, out var n, out var goes)) Out(b, null, n * -b.S.Ball, default, n, deep, b.S.Grip, goes, h);
    }
}
