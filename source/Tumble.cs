using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace GrabbySlappy;

// Loose things: glasses, bottles, cans, cards of cigarettes - with weight. They fall, bounce, roll, lie still, knock each other over and get
// kicked. On the triangles of the world round them (RagWorld.cs), on each other, against people's legs. Small steps, one pass each, as the
// limp body does it (Rag.cs). What lies still costs nothing at all. No game in here.
internal sealed partial class Tumble {
    /// <summary>What something's like. Round: rings up its own Z axis, each a height and how far out. Else a box. Everything from its middle, in metres.</summary>
    internal sealed class Shape {
        internal Vector2[] Rings = Array.Empty<Vector2>();       // (x: how high, y: how far out)
        internal Vector3 Half;                                   // (the box round it)
        internal Vector3 Middle;                                 // (where its weight is, from the model's own zero)
        internal float Mass = .3f, Bounce = .25f, Grip = .5f, Far, MassInv;
        internal Vector3 InertiaInv;
        internal string Sounds = "glass";
        // (a ball: how big. What stands for good: its pieces, a net, where darts stay in it. A dart: how far ahead its point is - TumbleBalls.cs)
        internal float Ball, Tip, TargetWide; internal Piece[]? Pieces; internal Mesh? Net; internal Vector3? Target;
        internal bool Round => Rings.Length > 0;
        internal static Shape Make(Vector2[] rings, Vector3 half, Vector3 middle, float mass, float bounce, float grip, string sounds, float size = 1) {
            var s = new Shape { Rings = Array.ConvertAll(rings, r => r * size), Half = half * size, Middle = middle * size, Mass = mass * size * size * size, Bounce = bounce, Grip = grip, Sounds = sounds };
            s.Far = s.Half.Length(); s.MassInv = 1 / s.Mass;
            // (as a box that big, hollow: a little more than a solid one's. Nothing so thin it spins itself mad)
            var h = Vector3.Max(s.Half, new Vector3(.012f)); var k = s.Mass / 3 * 1.35f;
            s.InertiaInv = new Vector3(1 / (k * (h.Y * h.Y + h.Z * h.Z)), 1 / (k * (h.X * h.X + h.Z * h.Z)), 1 / (k * (h.X * h.X + h.Y * h.Y)));
            return s;
        }
    }
    internal sealed class Body {
        internal long Id; internal Shape S = null!;
        internal Vector3 At, Speed, Spin; internal Quaternion Turn = Quaternion.Identity;   // (At: its middle)
        internal bool Asleep; internal float Still, Restless;
        internal bool Flies, Stuck;                              // (a dart: point first; in something)
        internal bool Fixed, Wakes = true; internal float Patience = 9;                      // (never moved: not yours to move; whether it sets others going)
        internal Vector3 AtWas, SpeedWas, SpinWas; internal Quaternion TurnWas;
        internal bool On, Held; internal Vector3 HeldAt, HeldTo;     // (by the mouse: which place on it, from its middle - and where to)
        internal RagWorld World = null!;                         // (what's round it)
        internal Vector3 Thud; internal float Knocked;                                  // (how hard it's been hit this frame, m/s)
        // (glass: hit harder than that it's gone - nothing touches it any more. Where it was hit, which way that faces, how fast it was - RpBreaking.cs)
        internal float Breaks, Hard; internal bool Broke; internal Vector3 HitAt, HitWay, HitSpeed, HitSpin;
        // (thrown at somebody: them, where they are by now. Touched: that they've been hit, how it came)
        internal Leg[]? Meets; internal bool Touched, Soft; internal Vector3 TouchSpeed; internal float TouchHard;
        internal int Tris; internal readonly int[] Near = new int[128];   // (a fine floor has many near a ball: one left out, and it falls through there)
    }
    /// <summary>Somebody's leg: things get out of its way.</summary>
    internal readonly record struct Leg(Vector3 A, Vector3 B, float R, Vector3 Speed);
    internal readonly record struct Knock(long Id, float Speed, Vector3 At, bool OnThing);

    internal readonly List<Body> All = new();
    internal readonly List<Knock> Knocks = new();                // (for the sounds: this frame's)
    internal readonly List<Leg> Legs = new();
    internal int Steps = 8, Most = 24;                           // (Most: moving at once. Past that a thing's as good as nailed down)
    private readonly List<Body> awake = new();
    private readonly List<Vector3> stood = new(); private readonly List<Leg> near = new();
    private readonly List<(Body A, Body B)> pairs = new();
    internal int Awake => awake.Count;
    private static readonly Vector2[] Round8 = MakeRound();
    private static Vector2[] MakeRound() { var r = new Vector2[8]; for(var i = 0; i < 8; i++) r[i] = new(MathF.Cos(i * MathF.PI / 4), MathF.Sin(i * MathF.PI / 4)); return r; }

    internal Body Add(long id, Shape s, Vector3 at, Quaternion turn, Vector3 speed, Vector3 spin, RagWorld world) {
        var b = new Body { Id = id, S = s, At = at, Turn = turn, Speed = speed, Spin = spin, World = world };
        All.Add(b);
        return b;
    }
    internal void Remove(long id) { for(var i = All.Count - 1; i >= 0; i--) if(All[i].Id == id) { WakeRound(All[i]); All.RemoveAt(i); } }
    internal static void Wake(Body b) { if(b.Fixed || b.Broke || b.Stuck) return; b.Asleep = false; b.Still = 0; b.Restless = 0; }
    /// <summary>What leant on it, or stood on it: not any more.</summary>
    internal void WakeRound(Body b) { foreach(var o in All) if(o != b && o.Asleep && Vector3.DistanceSquared(o.At, b.At) < Sq(o.S.Far + b.S.Far + .02f)) Wake(o); }
    private static float Sq(float x) => x * x;
    private static Vector3 InvI(Body b, Vector3 v) => Vector3.Transform(b.S.InertiaInv * Vector3.Transform(v, Quaternion.Conjugate(b.Turn)), b.Turn);
    private static void Twist(Body b, Vector3 by) { var q = b.Turn; var d = new Quaternion(by, 0) * q; b.Turn = Quaternion.Normalize(new Quaternion(q.X + .5f * d.X, q.Y + .5f * d.Y, q.Z + .5f * d.Z, q.W + .5f * d.W)); }

    // ---------------------------------------------------------------- a frame

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void Step(float dt) {
        Knocks.Clear();
        if(!(dt > 0)) return;
        dt = MathF.Min(dt, 1 / 20f);
        // legs wake what they walk into
        foreach(var leg in Legs) if(leg.Speed.LengthSquared() > .2f * .2f) foreach(var b in All) if(b.Asleep && !b.Broke && LegTouches(leg, b, .01f)) Wake(b);
        awake.Clear();
        foreach(var b in All) { b.Knocked = b.Hard = 0; if(!b.Asleep) awake.Add(b); }
        if(awake.Count == 0) return;
        // (all of it told from near by, in whole metres. In the map's own numbers, a few hundred metres out, what a thing falls in one of these small
        // steps is less than those can say: it fell not at all, flew on straight and landed metres too high)
        var from = RagWorld.Whole(awake[0].At); stood.Clear();
        foreach(var b in All) { stood.Add(b.At); b.At -= from; b.HeldTo -= from; if(b.Meets is { } them) for(var i = 0; i < them.Length; i++) them[i] = them[i] with { A = them[i].A - from, B = them[i].B - from }; }
        near.Clear(); foreach(var leg in Legs) near.Add(leg with { A = leg.A - from, B = leg.B - from });
        // who might touch whom
        pairs.Clear();
        for(var i = 0; i < awake.Count; i++) {
            var a = awake[i];
            foreach(var b in All) {
                if(b == a || b.Broke) continue;
                var fast = (a.Speed - b.Speed).Length() + a.Spin.Length() * a.S.Far;
                if(Vector3.DistanceSquared(a.At, b.At) >= Sq(a.S.Far + b.S.Far + .01f + fast * dt)) continue;
                // (about to be hit: awake now, so it's hit as a loose thing - not as a wall)
                if(b.Asleep && a.Wakes && fast > .12f && awake.Count < Most) { Wake(b); if(!b.Asleep) { b.Wakes = a.Wakes; awake.Add(b); } }
                pairs.Add((a, b));
            }
        }
        for(var i = pairs.Count - 1; i >= 0; i--) if(!pairs[i].B.Asleep && pairs[i].B.Id < pairs[i].A.Id && pairs.Contains((pairs[i].B, pairs[i].A))) pairs.RemoveAt(i);   // (once each)
        // what of the world each could touch
        foreach(var b in awake) b.World.From = from;
        foreach(var b in awake) b.Tris = b.World.Near(b.At, b.S.Far + .015f + b.Speed.Length() * dt, 0, b.Near.AsSpan(), static (_, t) => t);
        var most = 0f; foreach(var b in awake) most = MathF.Max(most, b.Speed.Length());
        var n = Math.Clamp((int)MathF.Ceiling(Steps * dt * 60 * MathF.Max(1, most / 5) - .01f), 2, Steps * 4); var h = dt / n;
        for(var step = 0; step < n; step++) {
            foreach(var b in awake) {
                (b.AtWas, b.TurnWas) = (b.At, b.Turn);
                if(b.Stuck) { (b.SpeedWas, b.SpinWas) = (default, default); continue; }
                b.Speed.Y -= 9.81f * h;
                if(b.Held) Hold(b, h);
                (b.SpeedWas, b.SpinWas) = (b.Speed, b.Spin);
                b.At += b.Speed * h; Twist(b, b.Spin * h);
            }
            contacts.Clear();
            foreach(var b in awake) if(b.S.Ball > 0) BallOnWorld(b, h); else if(!Dart(b, h)) OnWorld(b, h);
            foreach(var (a, b) in pairs) if(Odd(a.S) || Odd(b.S)) Meet(a, b, h); else { OnThing(a, b, h); OnThing(b, a, h); }
            foreach(var leg in near) foreach(var b in awake) OnLeg(leg, b, h);
            foreach(var b in awake) if(b.Meets is { } them) foreach(var part in them) if(OnLeg(part, b, h, true) && !b.Touched) (b.Soft, b.Touched, b.TouchSpeed, b.TouchHard) = ((b.SpeedWas - part.Speed).Length() > 2.5f, true, b.SpeedWas, (b.SpeedWas - part.Speed).Length());
            var inv = 1 / h;
            foreach(var b in awake) {
                if(b.Stuck) { b.Speed = b.Spin = default; continue; }
                b.Speed = (b.At - b.AtWas) * inv;
                var d = b.Turn * Quaternion.Conjugate(b.TurnWas); b.Spin = new Vector3(d.X, d.Y, d.Z) * ((d.W < 0 ? -2 : 2) * inv);
                var fast = b.Spin.LengthSquared(); if(fast > 60 * 60) b.Spin *= 60 / MathF.Sqrt(fast);
                var quick = b.Speed.LengthSquared(); if(quick > 16 * 16) b.Speed *= 16 / MathF.Sqrt(quick);
            }
            // off again, as springy as they are
            foreach(var c in contacts) Bounce(c);
            foreach(var c in contacts) c.A.On = true;
            // (rolling's never free: the slower, the sooner it's over)
            foreach(var b in awake) {
                // (a ball rolls on, and nothing holds it back in the air; nor a dart)
                if(b.S.Ball > 0) { if(b.Soft) { b.Speed *= .26f; b.Soft = false; } if(b.Thud != default) b.Speed -= (b.Speed - b.Thud * Vector3.Dot(b.Speed, b.Thud)) * .24f; b.Speed *= 1 - h * (b.On ? .8f : 0); b.Spin *= MathF.Exp(-h * (b.On ? .9f + 5.5f * Math.Clamp(1 - b.Speed.Length() / .8f, 0, 1) : .25f)); b.On = false; b.Thud = default; continue; }
                if(b.Flies) { b.On = false; b.Thud = default; continue; }
                if(b.Thud != default) { b.Speed -= (b.Speed - b.Thud * Vector3.Dot(b.Speed, b.Thud)) * .38f; b.Spin *= .75f; b.Thud = default; } b.Speed *= 1 - h * (b.On ? 2.4f : .08f); b.Spin *= MathF.Exp(-h * (b.On ? 3f + 5.5f * Math.Clamp(1 - b.Speed.Length() / .8f, 0, 1) : .25f)); b.On = false; }
        }
        // (and back: what's lain there the whole time just as it was)
        for(var i = 0; i < All.Count; i++) { var b = All[i]; b.At = b.Asleep && !awake.Contains(b) ? stood[i] : b.At + from; b.HeldTo += from; if(b.Hard > 0) b.HitAt += from; if(b.Meets is { } them) for(var k = 0; k < them.Length; k++) them[k] = them[k] with { A = them[k].A + from, B = them[k].B + from }; }
        foreach(var b in awake) { b.AtWas += from; b.World.From = default; }
        // glass, hit too hard
        foreach(var b in awake) if(b.Breaks > 0 && b.Hard > b.Breaks && !b.Held) { b.Broke = b.Asleep = true; b.Speed = b.Spin = default; }
        // lying still: asleep. Never quite still - wedged, wobbling: calmed down after a while
        foreach(var b in awake) {
            if(b.Broke) { Knocks.Add(new(b.Id, b.Hard, b.At, false)); continue; }
            var moving = b.Speed.LengthSquared() + b.Spin.LengthSquared() * Sq(b.S.Far * .7f);
            b.Restless += dt;
            if(b.Restless > b.Patience - 4) { var calm = MathF.Exp(-dt * MathF.Min(b.Restless - b.Patience + 4, 6)); b.Speed *= calm; b.Spin *= calm; }
            b.Still = moving < .07f * .07f && !b.Held ? b.Still + dt : 0;
            if(b.Still > .3f || b.Restless > b.Patience) { b.Asleep = true; b.Speed = b.Spin = default; }
            if(b.Knocked > .35f) Knocks.Add(new(b.Id, b.Knocked, b.At, false));
        }
    }

    /// <summary>Drawn to where the mouse has it, by the place it's got hold of. As strong as a hand, no more.</summary>
    private static void Hold(Body b, float h) {
        var r = Vector3.Transform(b.HeldAt, b.Turn); var gap = b.HeldTo - b.At - r; var v = b.Speed + Vector3.Cross(b.Spin, r);
        var far = gap.Length(); if(far > .5f) gap *= .5f / far;
        var push = (gap * 260 - v * 24 + Vector3.UnitY * 9.81f) * b.S.Mass * h;
        b.Speed += push * b.S.MassInv; b.Spin += InvI(b, Vector3.Cross(r, push)) * .6f; b.Spin *= 1 - MathF.Min(h * 3.5f, .5f);
    }

    // ---------------------------------------------------------------- touching

    private struct Contact { public Body A; public Body? B; public Vector3 Ra, Rb, N; public float Came, Push; public Vector3 Goes; }
    private readonly List<Contact> contacts = new(256);

    /// <summary>A place on it pushed out of something: so deep, that way. It doesn't slide, as long as what holds it does.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Out(Body a, Body? b, Vector3 ra, Vector3 rb, Vector3 n, float deep, float grip, Vector3 goes, float h) {
        Vector3 na = Vector3.Cross(ra, n), ia = InvI(a, na); var wa = a.S.MassInv + Vector3.Dot(na, ia);
        Vector3 nb = default, ib = default; var wb = 0f;
        if(b is { Asleep: false }) { nb = Vector3.Cross(rb, n); ib = InvI(b, nb); wb = b.S.MassInv + Vector3.Dot(nb, ib); }
        // (as fast as they came together, for the bounce)
        var va = a.SpeedWas + Vector3.Cross(a.SpinWas, ra); var vb = b is { Asleep: false } ? b.SpeedWas + Vector3.Cross(b.SpinWas, rb) : goes;
        var came = Vector3.Dot(va - vb, n);
        var l = MathF.Min(deep, MathF.Max(1.2f, -came * 1.1f) * h) / (wa + wb);   // (never flung out of what it began in)
        a.At += n * (l * a.S.MassInv); Twist(a, ia * l);
        if(wb > 0) { b!.At -= n * (l * b.S.MassInv); Twist(b, ib * -l); }
        // rubbing
        var pa = a.At + ra - (a.AtWas + Vector3.Transform(Vector3.Transform(ra, Quaternion.Conjugate(a.Turn)), a.TurnWas));
        var pb = b is { Asleep: false } ? b.At + rb - (b.AtWas + Vector3.Transform(Vector3.Transform(rb, Quaternion.Conjugate(b.Turn)), b.TurnWas)) : goes * h;
        var slid = pa - pb; slid -= n * Vector3.Dot(slid, n); var far = slid.Length();
        if(far > 1e-7f) {
            var way = slid / far; Vector3 ta = Vector3.Cross(ra, way), ja = InvI(a, ta); var w = a.S.MassInv + Vector3.Dot(ta, ja); Vector3 tb = default, jb = default;
            if(wb > 0) { tb = Vector3.Cross(rb, way); jb = InvI(b!, tb); w += b!.S.MassInv + Vector3.Dot(tb, jb); }
            var t = MathF.Min(far / w, grip * l);
            a.At -= way * (t * a.S.MassInv); Twist(a, ja * -t);
            if(wb > 0) { b!.At += way * (t * b.S.MassInv); Twist(b, jb * t); }
        }
        if(contacts.Count < 2000) contacts.Add(new Contact { A = a, B = b, Ra = ra, Rb = rb, N = n, Came = came, Push = l, Goes = goes });
    }
    private static void Struck(Body b, Vector3 at, Vector3 way, float hard) {
        if(b.Breaks <= 0 || hard <= b.Hard) return;
        // (how fast it came: as it was before any of this)
        if(b.Hard <= 0) (b.HitSpeed, b.HitSpin) = (b.SpeedWas, b.SpinWas);
        (b.Hard, b.HitAt, b.HitWay) = (hard, b.At + at, way);
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Bounce(in Contact c) {
        var b = c.B is { Asleep: false } ? c.B : null;
        var v = c.A.Speed + Vector3.Cross(c.A.Spin, c.Ra) - (b != null ? b.Speed + Vector3.Cross(b.Spin, c.Rb) : c.Goes); var vn = Vector3.Dot(v, c.N);
        if(c.Came < -.35f) {
            c.A.Knocked = MathF.Max(c.A.Knocked, -c.Came); if(b != null) b.Knocked = MathF.Max(b.Knocked, -c.Came);
            // (a thump on something that doesn't give: that costs it some of the way it was going)
            if(b == null && c.Came < -1.2f) c.A.Thud = c.N;
            // (against something lighter: only as hard as that holds on)
            if(b == null) Struck(c.A, c.Ra, c.N, -c.Came); else { var share = c.A.S.MassInv + b.S.MassInv; Struck(c.A, c.Ra, c.N, -c.Came * 1.6f * c.A.S.MassInv / share); Struck(b, c.Rb, -c.N, -c.Came * 1.6f * b.S.MassInv / share); }
        }
        var e = MathF.Min(c.A.S.Bounce, c.B?.S.Bounce ?? 1); var want = c.Came < -.5f ? -e * c.Came : 0;
        var d = want - vn; if(d < 0 && vn < .02f) return;
        if(d < 0) d = MathF.Max(d, -vn);
        Vector3 na = Vector3.Cross(c.Ra, c.N), ia = InvI(c.A, na); var w = c.A.S.MassInv + Vector3.Dot(na, ia); Vector3 ib = default;
        if(b != null) { var nb = Vector3.Cross(c.Rb, c.N); ib = InvI(b, nb); w += b.S.MassInv + Vector3.Dot(nb, ib); }
        var l = d / w; c.A.Speed += c.N * (l * c.A.S.MassInv); c.A.Spin += ia * l;
        if(b != null) { b.Speed -= c.N * (l * b.S.MassInv); b.Spin -= ib * l; }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void OnWorld(Body b, float h) {
        const float skin = .0015f;
        if(b.Tris == 0) return;
        var axis = Vector3.Transform(Vector3.UnitZ, b.Turn); var rings = b.S.Rings;
        for(var k = 0; k < b.Tris; k++) {
            var t = b.Near[k]; var n = b.World.Way(t); var over = b.World.Over(t, b.At);
            if(b.S.Round) {
                var up = Vector3.Dot(n, axis); var flat = n - axis * up; var tilt = flat.Length();
                for(var q = 0; q < rings.Length; q++) {
                    var ring = rings[q];
                    // (its lowest place still clear of that: so's all the rest of it)
                    if(over + up * ring.X - tilt * ring.Y > skin) continue;
                    var c = axis * ring.X;
                    // (on its side: the lowest place of each ring, so it rolls. Standing: all round)
                    if(tilt > .10f) Try(b, t, c - flat / tilt * ring.Y);
                    else for(var i = 0; i < 8; i++) Try(b, t, c + Vector3.Transform(new Vector3(Round8[i] * ring.Y, 0), b.Turn));
                    if(tilt <= .10f || tilt >= .6f) continue;
                    // (nearly upright: two more beside the lowest, or it would teeter on a point)
                    var side = Vector3.Cross(axis, flat / tilt) * ring.Y; Try(b, t, c + side * .8f - flat / tilt * ring.Y * .6f); Try(b, t, c - side * .8f - flat / tilt * ring.Y * .6f);
                }
            } else {
                var way = Vector3.Transform(n, Quaternion.Conjugate(b.Turn));
                if(over - Vector3.Dot(Vector3.Abs(way), b.S.Half) > skin) continue;
                for(var i = 0; i < 26; i++) { var at = Corner(i) * b.S.Half; if(over + Vector3.Dot(way, at) <= skin) Try(b, t, Vector3.Transform(at, b.Turn)); }
            }
        }
        void Try(Body b, int t, Vector3 r) {
            if(b.World.Over(t, b.At + r) > skin) return;
            var was = b.AtWas + Vector3.Transform(Vector3.Transform(r, Quaternion.Conjugate(b.Turn)), b.TurnWas);
            if(b.World.Depth(t, b.At + r, skin, was, out var deep, out var n, out var goes)) Out(b, null, r, default, n, deep, b.S.Grip, goes, h);
        }
    }
    // (corners first, then the middles of the edges, then of the sides)
    private static Vector3 Corner(int i) => i < 8 ? new((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1) : i < 20 ? Edges[i - 8] : Sides[i - 20];
    private static readonly Vector3[] Edges = { new(0, 1, 1), new(0, 1, -1), new(0, -1, 1), new(0, -1, -1), new(1, 0, 1), new(1, 0, -1), new(-1, 0, 1), new(-1, 0, -1), new(1, 1, 0), new(1, -1, 0), new(-1, 1, 0), new(-1, -1, 0) };
    private static readonly Vector3[] Sides = { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ };

    /// <summary>A's outside in B.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void OnThing(Body a, Body b, float h) {
        if(a.Asleep && b.Asleep || Vector3.DistanceSquared(a.At, b.At) > Sq(a.S.Far + b.S.Far)) return;
        void Try(Vector3 r) {
            var p = a.At + r; var local = Vector3.Transform(p - b.At, Quaternion.Conjugate(b.Turn));
            if(!Inside(b.S, local, out var deep, out var n)) return;
            n = Vector3.Transform(n, b.Turn);
            if(!a.Asleep) Out(a, b, r, p - b.At, n, deep, MathF.Min(a.S.Grip, b.S.Grip), default, h);
            else Out(b, a, p - b.At, r, -n, deep, MathF.Min(a.S.Grip, b.S.Grip), default, h);
        }
        if(a.S.Round && b.S.Round && a.Id < b.Id) Crossed(a, b, h);
        if(a.S.Round) {
            // (towards the other: only the side of it that's nearer)
            var to = Vector3.Transform(b.At - a.At, Quaternion.Conjugate(a.Turn)); var yaw = MathF.Atan2(to.Y, to.X);
            foreach(var ring in a.S.Rings) for(var i = -1; i <= 1; i++) { var (s, c) = MathF.SinCos(yaw + i * .7f); Try(Vector3.Transform(new Vector3(c * ring.Y, s * ring.Y, ring.X), a.Turn)); }
            if(MathF.Abs(to.Z) > a.S.Half.Z * .8f) { var end = to.Z > 0 ? a.S.Rings[^1] : a.S.Rings[0]; for(var i = 0; i < 8; i += 2) Try(Vector3.Transform(new Vector3(Round8[i] * end.Y, end.X), a.Turn)); }
        } else for(var i = 0; i < 26; i++) Try(Vector3.Transform(Corner(i) * a.S.Half, a.Turn));
    }
    /// <summary>Two round ones across each other: where their middles pass nearest, as wide as they are there.</summary>
    private void Crossed(Body a, Body b, float h) {
        Vector3 da = Vector3.Transform(Vector3.UnitZ, a.Turn), db = Vector3.Transform(Vector3.UnitZ, b.Turn), gap = a.At - b.At;
        var along = Vector3.Dot(da, db); var off = 1 - along * along;
        if(off < .02f) return;                                   // (side by side: their rings do that)
        float pa = Vector3.Dot(da, gap), pb = Vector3.Dot(db, gap); var u = (along * pb - pa) / off; var v = (pb - along * pa) / off;
        float a0 = a.S.Rings[0].X, a1 = a.S.Rings[^1].X, b0 = b.S.Rings[0].X, b1 = b.S.Rings[^1].X;
        if(u <= a0 || u >= a1 || v <= b0 || v >= b1) return;
        var n = gap + da * u - db * v; var far = n.Length();
        float ra = Wide(a.S, u), rb = Wide(b.S, v);
        if(far >= ra + rb || far < 1e-5f) return;
        n /= far; Vector3 ta = da * u - n * ra, tb = db * v + n * rb; var deep = ra + rb - far; var grip = MathF.Min(a.S.Grip, b.S.Grip);
        if(!a.Asleep) Out(a, b, ta, tb, n, deep, grip, default, h); else Out(b, a, tb, ta, -n, deep, grip, default, h);
    }
    private static float Wide(Shape s, float z) { var r = s.Rings; var k = 0; while(k < r.Length - 2 && z > r[k + 1].X) k++; var run = r[k + 1].X - r[k].X; return run > 1e-6f ? r[k].Y + (r[k + 1].Y - r[k].Y) * (z - r[k].X) / run : r[k].Y; }
    /// <summary>How deep a place is in something, and the shortest way out - in its own axes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static bool Inside(Shape s, Vector3 p, out float deep, out Vector3 n) {
        deep = 0; n = default;
        if(!s.Round) {
            var d = s.Half - Vector3.Abs(p);
            if(d.X <= 0 || d.Y <= 0 || d.Z <= 0) return false;
            if(d.X <= d.Y && d.X <= d.Z) (deep, n) = (d.X, new(MathF.Sign(p.X), 0, 0)); else if(d.Y <= d.Z) (deep, n) = (d.Y, new(0, MathF.Sign(p.Y), 0)); else (deep, n) = (d.Z, new(0, 0, MathF.Sign(p.Z)));
            return true;
        }
        var r = s.Rings; var z = p.Z; if(z <= r[0].X || z >= r[^1].X) return false;
        var k = 0; while(k < r.Length - 2 && z > r[k + 1].X) k++;
        var run = r[k + 1].X - r[k].X; var u = run > 1e-6f ? (z - r[k].X) / run : 0; var wide = r[k].Y + (r[k + 1].Y - r[k].Y) * u;
        var out_ = new Vector2(p.X, p.Y); var far = out_.Length(); if(far >= wide) return false;
        var slope = run > 1e-6f ? (r[k + 1].Y - r[k].Y) / run : 0; var lean = 1 / MathF.Sqrt(1 + slope * slope);
        var flank = (wide - far) * lean; var low = z - r[0].X; var top = r[^1].X - z; var dir = far > 1e-5f ? out_ / far : Vector2.UnitX;
        if(flank <= low && flank <= top) (deep, n) = (flank, new Vector3(dir * lean, -slope * lean)); else if(low < top) (deep, n) = (low, -Vector3.UnitZ); else (deep, n) = (top, Vector3.UnitZ);
        return true;
    }

    private static Vector3 SafeWay(Vector3 v) => v.LengthSquared() > 1e-8f ? Vector3.Normalize(v) : Vector3.UnitY;
    internal static bool LegTouches(in Leg l, Vector3 at, float far, float more) {
        var ab = l.B - l.A; var on = l.A + ab * Math.Clamp(Vector3.Dot(at - l.A, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
        return Vector3.DistanceSquared(on, at) < Sq(l.R + far + more);
    }
    private static bool LegTouches(in Leg l, Body b, float more) => LegTouches(l, b.At, b.S.Far, more);
    private bool OnLeg(in Leg l, Body b, float h, bool aimed = false) {
        if(!LegTouches(l, b, 0)) return false;
        // (its nearest place to the leg, roughly: along the box round it)
        if(b.S.Tip > 0 && !aimed) return false;
        var ab = l.B - l.A; var on = l.A + ab * Math.Clamp(Vector3.Dot(b.At - l.A, ab) / MathF.Max(ab.LengthSquared(), 1e-6f), 0, 1);
        var local = Vector3.Transform(on - b.At, Quaternion.Conjugate(b.Turn)); var near = Vector3.Clamp(local, -b.S.Half, b.S.Half);
        var r = b.S.Ball > 0 ? SafeWay(on - b.At) * b.S.Ball : Vector3.Transform(near, b.Turn); var gap = b.At + r - on; var far = gap.Length();
        if(far >= l.R) return false;
        b.Flies = false;                                         // (a dart, off somebody: it doesn't stick, it drops)
        var n = far > 1e-4f ? gap / far : Vector3.Normalize(new Vector3(b.At.X - on.X, .05f, b.At.Z - on.Z));
        n.Y = MathF.Max(n.Y, 0); n = Vector3.Normalize(n + new Vector3(0, .05f, 0));
        Out(b, null, r, default, n, l.R - far, .3f, l.Speed, h);
        return true;
    }
}
