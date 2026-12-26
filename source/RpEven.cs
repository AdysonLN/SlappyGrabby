using System;
using System.Numerics;

namespace GrabbySlappy;

// Nothing a hand does with a prop starts, stops or turns round at once. Broken off half way, held another way all of a sudden, on to the next thing before
// the last one's over: it goes on the way it was going, and over to the new from there. As long as nothing jumps it's all left exactly as it's worked out:
// nothing here comes late.
internal sealed partial class PropHands {
    // What was between dies away: where it was over so long, how fast it was going over so long (sooner: or it's carried on far past - through a face,
    // out beyond an arm). The smoothest there is, both: quintic.
    private static float EvenAt(float t, float over) { if(t >= over) return 0; float u = t / over, w = 1 - u; return w * w * w * (1 + 3 * u + 6 * u * u); }
    private static float EvenAtGo(float t, float over) { if(t >= over) return 0; float u = t / over, w = 1 - u; return -30 * u * u * w * w / over; }
    private static float EvenBy(float t, float over) { if(t >= over) return 0; float u = t / over, w = 1 - u; return over * u * w * w * w * (1 + 3 * u); }
    private static float EvenByGo(float t, float over) { if(t >= over) return 0; float u = t / over, w = 1 - u; return w * w * (1 + 2 * u - 15 * u * u); }
    /// <summary>How long for either. calm: how hard it's braked (a second, a second). astray: no further off than that for how fast it was going.</summary>
    private static (float Takes, float Fades) EvenFor(float far, float fast, float calm, float astray, float least, float longest) {
        var fades = Math.Clamp(MathF.Min(2.6f * fast / calm, astray / MathF.Max(.17f * fast, 1e-6f)), .06f, longest);
        return (MathF.Max(Math.Clamp(MathF.Sqrt(5.8f * far / calm), least, longest), fades), fades);
    }

    /// <summary>Numbers that go together, told anew every moment. Where they jump - or how fast they go does - what's between is kept, and dies away.</summary>
    internal sealed class Evener {
        private readonly float[] was, go, off, by;           // (as told last, how fast that went; what's left between, how fast that went, as it began)
        private float age, takes, fades;
        private bool seen, fresh, just;
        public Evener(int n) => (was, go, off, by) = (new float[n], new float[n], new float[n], new float[n]);
        /// <summary>From here on as told: whatever came before.</summary>
        public void Forget() => (seen, takes) = (false, 0);
        /// <summary>How far it still is off what it's told.</summary>
        public bool Off => takes > 0;

        /// <param name="to">what it's told to be; after: what it's to be shown as</param>
        /// <param name="most">how much its speed may change by itself in this moment</param>
        /// <param name="calm">how hard it's braked for the rest: a long way takes longer</param>
        /// <param name="astray">how far off it goes at most for how fast it was going</param>
        /// <param name="quickest">as fast as it's ever told to go: past that it's a jump</param>
        public void Step(Span<float> to, float dt, float most, float calm, float astray, float least, float longest, float quickest) {
            if(!seen) {
                to.CopyTo(was);
                Array.Clear(go);
                (seen, fresh, just, takes) = (true, true, false, 0);
                return;
            }
            // (how fast it goes, to begin with)
            if(fresh) { for(var i = 0; i < was.Length; i++) go[i] = (to[i] - was[i]) / dt; to.CopyTo(was); fresh = false; return; }
            float change = 0, speed = 0;
            for(var i = 0; i < was.Length; i++) {
                var g = (to[i] - was[i]) / dt;
                change += (g - go[i]) * (g - go[i]);
                speed += g * g;
            }
            // (and off somewhere else again before how fast it goes was known: faster than anything goes)
            var jump = just ? speed > quickest * quickest : change > most * most;
            if(takes > 0 && (age += dt) >= takes) takes = 0;
            if(jump || just && speed > 1e-6f) {
                float far = 0, fast = 0, xx = EvenAt(age, takes), xv = EvenBy(age, fades), vx = EvenAtGo(age, takes), vv = EvenByGo(age, fades);
                for(var i = 0; i < was.Length; i++) {
                    var (x, v) = takes > 0 ? (off[i] * xx + by[i] * xv, off[i] * vx + by[i] * vv) : (0, 0);
                    var g = (to[i] - was[i]) / dt;
                    // (a jump: how fast it goes on from there is known a moment later)
                    if(jump) { x += was[i] + go[i] * dt - to[i]; v += go[i]; go[i] = 0; }
                    else { x -= g * dt; v -= g; go[i] = g; }
                    (off[i], by[i]) = (x, v);
                    far += x * x;
                    fast += v * v;
                }
                (takes, fades) = EvenFor(MathF.Sqrt(far), MathF.Sqrt(fast), calm, astray, least, longest);
                age = 0;
            } else for(var i = 0; i < was.Length; i++) go[i] = (to[i] - was[i]) / dt;
            just = jump;
            to.CopyTo(was);
            if(takes <= 0) return;
            float a = EvenAt(age, takes), b = EvenBy(age, fades);
            for(var i = 0; i < was.Length; i++) to[i] += off[i] * a + by[i] * b;
        }
    }

    /// <summary>A way something's turned, the same.</summary>
    internal sealed class EvenTurn {
        private Quaternion was = Quaternion.Identity;
        private Vector3 go, off, by;
        private float age, takes, fades;
        private bool seen, fresh, just;
        public void Forget() => (seen, takes) = (false, 0);
        public bool Off => takes > 0;
        internal static Vector3 Log(Quaternion q) {
            if(q.W < 0) q = -q;
            var v = new Vector3(q.X, q.Y, q.Z);
            var l = v.Length();
            return l < 1e-7f ? v * 2 : v * (2 * MathF.Atan2(l, q.W) / l);
        }
        internal static Quaternion Exp(Vector3 r) {
            var l = r.Length();
            return l < 1e-7f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(r / l, l);
        }
        public Quaternion Step(Quaternion to, float dt, float most, float calm, float astray, float least, float longest, float quickest) {
            to = Quaternion.Normalize(to);
            if(!seen) { (was, go, seen, fresh, just, takes) = (to, default, true, true, false, 0); return to; }
            var g = Log(Quaternion.Normalize(to * Quaternion.Inverse(was))) / dt;
            if(fresh) { (was, go, fresh) = (to, g, false); return to; }
            var jump = just ? g.LengthSquared() > quickest * quickest : Vector3.DistanceSquared(g, go) > most * most;
            if(takes > 0 && (age += dt) >= takes) takes = 0;
            if(jump || just && g.LengthSquared() > 1e-6f) {
                var (x, v) = takes > 0 ? (off * EvenAt(age, takes) + by * EvenBy(age, fades), off * EvenAtGo(age, takes) + by * EvenByGo(age, fades)) : default;
                if(jump) {
                    x = Log(Quaternion.Normalize(Exp(x) * Exp(go * dt) * was * Quaternion.Inverse(to)));
                    v += go;
                    go = default;
                } else { x = Log(Quaternion.Normalize(Exp(x) * was * Quaternion.Inverse(to))); v -= g; go = g; }
                (off, by, age) = (x, v, 0);
                (takes, fades) = EvenFor(x.Length(), v.Length(), calm, astray, least, longest);
            } else go = g;
            just = jump;
            was = to;
            return takes > 0 ? Quaternion.Normalize(Exp(off * EvenAt(age, takes) + by * EvenBy(age, fades)) * to) : to;
        }
    }

    /// <summary>A prop on its way from where it was to where it's had now: off gently from however it was moving, in gently, and round the same way all along.
    /// (Always the short way round to where its hand is by now, it flipped over as that came past half a turn.)</summary>
    internal sealed class PropWay {
        private SlappyProps.Hand? was;
        private bool wasMouth;
        private Vector3 fromAt;
        private Quaternion fromTurn = Quaternion.Identity;
        private (Vector3 At, Quaternion Turn) fromRoot;
        internal nint FromWho { get; private set; }         // (who had it there: it goes along with them. 0: put down)
        internal bool WasIn { get; private set; }
        internal bool WasDown => was == null && !wasMouth && !WasIn;
        internal float Over { get; private set; } = 1;
        private Vector3 at, moves, turns, go, spin, way;
        private Quaternion turn;
        private nint by = -1;

        internal void Start() => Over = 0;
        internal void Finish() => Over = 1;
        internal void PassedTo(SlappyProps.Hand? side) => (was, wasMouth, WasIn, Over) = (side, false, false, 1);
        internal void Dropped() => (was, wasMouth, Over) = (null, false, 1);

        internal bool SameHand(SlappyProps.Prop p) => p.Side != null && !p.Mouth && p.Pack == null && was == p.Side && !wasMouth && !WasIn;

        /// <summary>Let go, or picked up: over to there in a moment.</summary>
        internal (Vector3? LookAt, bool Fresh) To(SlappyProps.Prop p, bool shown) {
            var fresh = WasIn && p.Pack == null;
            Vector3? lookAt = null;
            if(shown && p.Fly == null && (was != p.Side && !(p.Mouth && wasMouth) || wasMouth != p.Mouth || fresh)) {
                // (taken up: looked at. In the grip it had there already: it goes with the hand)
                if(WasDown && p.Side != null) lookAt = fromAt;
                if(p.AsGripped == null) Start();
            }
            (was, wasMouth, WasIn) = (p.Side, p.Mouth, p.Pack != null);
            return (lookAt, fresh);
        }

        internal void Stay(Vector3 now, Quaternion turned, (nint Who, Vector3 At, Quaternion Turn) root) {
            (fromAt, fromTurn) = (now, turned);
            (FromWho, fromRoot) = (root.Who, (root.At, root.Turn));
        }

        /// <summary>Where it's been drawn - by whoever has it there, if anybody.</summary>
        internal void Drawn(Vector3 now, Quaternion turned, float dt) {
            var who = FromWho;
            var standsAt = who == 0 ? default : fromRoot.At;
            var standsTurn = who == 0 ? Quaternion.Identity : fromRoot.Turn;
            var back = Quaternion.Inverse(standsTurn);
            now = Vector3.Transform(now - standsAt, back);
            turned = Quaternion.Normalize(back * turned);
            if(who == by && dt > 0) {
                moves = (now - at) / dt;
                turns = EvenTurn.Log(Quaternion.Normalize(turned * Quaternion.Inverse(turn))) / dt;
                if(moves.Length() > 3) moves *= 3 / moves.Length();
                if(turns.Length() > 12) turns *= 12 / turns.Length();
            } else moves = turns = default;
            (at, turn, by) = (now, turned, who);
        }
        /// <summary>A step on from where it was, going along with whoever had it there.</summary>
        internal (Vector3 At, Quaternion Turn) Step((Vector3 At, Quaternion Turn) drawn, (Vector3 At, Quaternion Turn)? stands, Vector3 to, Quaternion turned, bool smoke, float dt) {
            var over = Over;
            var standsTurn = Quaternion.Identity;
            // (off again before it was there: from where it's got to)
            if(over <= 0) (fromAt, fromTurn) = drawn;
            if(stands is { } root) {
                (fromAt, fromTurn) = PropOver.Along(fromAt, fromTurn, fromRoot, root);
                fromRoot = root;
                standsTurn = root.Turn;
            }
            // (round as it is, a cigarette's never spun about itself on the way)
            if(smoke && over <= 0) fromTurn = Quaternion.Normalize(FromTo(Vector3.Transform(Vector3.UnitZ, turned), Vector3.Transform(Vector3.UnitZ, fromTurn)) * turned);
            dt = Math.Clamp(dt, 0, .1f);
            if(over <= 0) (go, spin) = (moves, turns);
            var fade = MathF.Exp(-10 * dt);
            fromAt += Vector3.Transform(go * dt, standsTurn);
            fromTurn = Quaternion.Normalize(EvenTurn.Exp(Vector3.Transform(spin * dt, standsTurn)) * fromTurn);
            (go, spin) = (go * fade, spin * fade);
            var round = EvenTurn.Log(Quaternion.Normalize(turned * Quaternion.Inverse(fromTurn)));
            if(over > 0) {
                var l = round.Length();
                if(l < 1e-4f) round = way.Length() > MathF.PI ? Vector3.Normalize(way) * MathF.Tau : round;
                else if(round * (1 - MathF.Tau / l) is var other && Vector3.DistanceSquared(other, way) < Vector3.DistanceSquared(round, way)) round = other;
            }
            way = round;
            var far = Vector3.Distance(fromAt, to);
            over = MathF.Min(1, over + dt / Math.Clamp(.22f + .42f * far + .16f * way.Length(), .22f, 1f));
            var t = over * over * over * (10 - 15 * over + 6 * over * over);
            Over = over;
            return (Vector3.Lerp(fromAt, to, t) + Vector3.UnitY * (.10f * MathF.Min(1, far) * MathF.Sin(MathF.PI * t)), Quaternion.Normalize(EvenTurn.Exp(way * t) * fromTurn));
        }
    }

    /// <summary>An arm's own bones between hanging down and up there, each against the one before it. The short way round from the one to the other is the
    /// other way round as they come past half a turn from each other: it went over to that at once.</summary>
    internal sealed class EvenRise {
        private readonly EvenTurn[] bones = { new(), new(), new() };
        public bool Off => bones[0].Off || bones[1].Off || bones[2].Off;
        public void Forget() { foreach(var b in bones) b.Forget(); }
        /// <param name="up">how far up it still is, on its way down: down there it's the game's again, whatever's still between</param>
        public Quaternion Step(int bone, Quaternion turn, float dt, float up) {
            var even = bones[bone].Step(turn, dt, 1.2f + 120 * dt, 42, .35f, .20f, .80f, 24);
            return up >= .35f ? even : Quaternion.Slerp(turn, even, SmoothStep(Math.Clamp(up / .35f, 0, 1)));
        }
    }

    /// <summary>A hand, on its way through all it's told to do.</summary>
    internal sealed class EvenHand {
        public readonly Evener At = new(3);
        public readonly EvenTurn Turn = new();
        public readonly EvenTurn[] Fingers = new EvenTurn[14];
        public readonly float[] Shape = new float[84];
        public string For = string.Empty;   // (what it held as it was told last, how long that)
        public float Since;
        public float Free;        // (how far out it goes without being held back: an arm's only so long)
        public (Vector3 Wrist, Vector3 Fingers, Vector3 Palm, float[]? Shape) Told;   // (what it was told last, before any of this)
        public EvenHand() { for(var i = 0; i < Fingers.Length; i++) Fingers[i] = new EvenTurn(); }
        public void Forget() { At.Forget(); Turn.Forget(); Loosen(); }
        /// <summary>It's there now, whatever it's told next: from there, then.</summary>
        public void From(Vector3 wrist, Quaternion turn) {
            Forget();
            Span<float> at = stackalloc float[] { wrist.X * HandPlace.Arm, wrist.Y * HandPlace.Arm, wrist.Z * HandPlace.Arm };
            for(var i = 0; i < 2; i++) { At.Step(at, .016f, 1, 9, .045f, .20f, .80f, 3.2f); Turn.Step(turn, .016f, 1, 42, .35f, .20f, .80f, 20); }
        }
        public void Loosen() { foreach(var f in Fingers) f.Forget(); }
    }

    // ---- the fingers: every part of one against the part before it. (Between two shapes straight across, a part that points forward in the one and
    // back in the other went through nothing at all: flipped over at once.)
    private static int RpPartBefore(int part) => part == 0 || part >= 2 && (part - 2) % 3 == 0 ? -1 : part - 1;

    private static void RpPartsOf(ReadOnlySpan<float> shape, Span<Quaternion> parts) {
        Span<Quaternion> all = stackalloc Quaternion[14];
        for(var i = 0; i < 14; i++) {
            var x = SafeNormal(new Vector3(shape[i * 6], shape[i * 6 + 1], shape[i * 6 + 2]), Vector3.UnitX);
            var z = new Vector3(shape[i * 6 + 3], shape[i * 6 + 4], shape[i * 6 + 5]);
            z = SafeNormal(z - x * Vector3.Dot(z, x), MathF.Abs(x.Z) < .9f ? Vector3.UnitZ - x * x.Z : Vector3.UnitY);
            z = Vector3.Normalize(z);
            all[i] = Basis(x, Vector3.Cross(z, x), z);
            var before = RpPartBefore(i);
            parts[i] = before < 0 ? all[i] : Quaternion.Normalize(Quaternion.Inverse(all[before]) * all[i]);
        }
    }

    private static void RpShapeOf(ReadOnlySpan<Quaternion> parts, Span<float> shape) {
        Span<Quaternion> all = stackalloc Quaternion[14];
        for(var i = 0; i < 14; i++) {
            var before = RpPartBefore(i);
            all[i] = before < 0 ? parts[i] : Quaternion.Normalize(all[before] * parts[i]);
            Vector3 x = Vector3.Transform(Vector3.UnitX, all[i]), z = Vector3.Transform(Vector3.UnitZ, all[i]);
            (shape[i * 6], shape[i * 6 + 1], shape[i * 6 + 2], shape[i * 6 + 3], shape[i * 6 + 4], shape[i * 6 + 5]) = (x.X, x.Y, x.Z, z.X, z.Y, z.Z);
        }
    }

    /// <summary>The fingers between two ways of having them: so much of the way over, the thumb by itself.</summary>
    internal static void EvenFingers(ReadOnlySpan<float> from, ReadOnlySpan<float> to, float share, Span<float> now, float thumb = -1) {
        Span<Quaternion> a = stackalloc Quaternion[14], b = stackalloc Quaternion[14];
        RpPartsOf(from, a);
        RpPartsOf(to, b);
        for(var i = 0; i < 14; i++) a[i] = Quaternion.Slerp(a[i], b[i], i < 2 && thumb >= 0 ? thumb : share);
        RpShapeOf(a, now);
    }

    /// <summary>The hand where it's told to be - gone over to, not there at once. (After it's been told, before the arm's put there. told: this frame. If not,
    /// it's let go of what it was at: it comes to rest there on its way down.)</summary>
    private static void RpEvenHand(RpArm arm, float dt, bool told, bool exact = false) {
        var even = arm.Even ??= new EvenHand();
        if(told) even.Told = (arm.WristOwn, arm.Fingers, arm.Palm, arm.ShapeNow);
        else if(even.Told.Fingers == Vector3.Zero) return;
        else (arm.WristOwn, arm.Fingers, arm.Palm, arm.ShapeNow) = even.Told;
        dt = Math.Clamp(dt, .0005f, .1f);
        // (not up yet: from wherever it's told first)
        if(arm.Weight <= 0) even.Forget();
        // (no further than an arm goes: where it's told beyond that it only waits)
        if(arm.WristOwn.LengthSquared() > 1) arm.WristOwn = Vector3.Normalize(arm.WristOwn);
        if(!float.IsFinite(arm.WristOwn.LengthSquared() + arm.Fingers.LengthSquared() + arm.Palm.LengthSquared())) { even.Forget(); return; }
        const float metres = HandPlace.Arm;
        Span<float> at = stackalloc float[] { arm.WristOwn.X * metres, arm.WristOwn.Y * metres, arm.WristOwn.Z * metres };
        // (a shaker's shaken as hard as that: it's meant. Only once it's held for that a moment, though)
        even.Since = even.For == arm.Type ? even.Since + dt : 0;
        even.For = arm.Type;
        var shaken = even.Since > .30f && (arm.Type.EndsWith(".shake", StringComparison.Ordinal) || arm.Type == "rp_shaker+");
        even.At.Step(at, dt, (.08f + 26 * dt) * (arm.Throwing ? 12 : shaken || exact ? 2.6f : 1), arm.Throwing || exact ? 22 : 9, exact ? .010f : .045f, exact ? .12f : .20f, .80f, 3.2f);   // (exact: over to it soon, not carried on past it)
        arm.WristOwn = new Vector3(at[0], at[1], at[2]) / metres;
        // (carried on past where it's told on its way: no further out than an arm goes, and no stop there it'd have to come loose from)
        const float most = .985f;
        var told_ = MathF.Min(even.Told.Wrist.Length(), most);
        var free = MathF.Max(.80f, told_);
        even.Free = free >= even.Free || !even.At.Off ? free : even.Free + (free - even.Free) * (1 - MathF.Exp(-6 * dt));
        if(arm.WristOwn.Length() is var far && far > even.Free) {
            var room = MathF.Max(most - even.Free, .004f);
            arm.WristOwn *= (even.Free + room * MathF.Tanh((far - even.Free) / room)) / far;
        }
        // (an arm nearly straight: the last of it comes slowly. A hand that leans on something is to be right there)
        float soft = exact || arm.Type.StartsWith("lean", StringComparison.Ordinal) ? .97f : .86f, rest = most - soft;
        var out_ = arm.WristOwn.Length();
        if(out_ > soft) arm.WristOwn *= (soft + rest * MathF.Tanh((out_ - soft) / rest)) / out_;
        var turn = even.Turn.Step(RpFrame(arm.Fingers, arm.Palm), dt, (.8f + 90 * dt) * (arm.Throwing ? 8 : exact ? 3 : 1), arm.Throwing ? 90 : exact ? 110 : 42, exact ? .05f : .35f, exact ? .10f : .20f, .80f, arm.Throwing ? 70 : 20);
        (arm.Fingers, arm.Palm) = (Vector3.Transform(Vector3.UnitZ, turn), Vector3.Transform(Vector3.UnitY, turn));
        if(arm.ShapeNow is not { } shape) { even.Loosen(); return; }
        Span<Quaternion> parts = stackalloc Quaternion[14];
        RpPartsOf(shape, parts);
        var off = false;
        for(var i = 0; i < 14; i++) {
            parts[i] = even.Fingers[i].Step(parts[i], dt, 3 + 330 * dt, 170, .6f, .14f, .36f, 45);
            off |= even.Fingers[i].Off;
        }
        if(!off) return;
        // (its own: what a hold is isn't touched)
        RpShapeOf(parts, even.Shape);
        arm.ShapeNow = even.Shape;
    }

    /// <summary>The elbow round the line from the shoulder to the hand: it swings over to where it's to be, a little after. (Told by a way of its own, it was
    /// round on the other side at once as the hand came past that.) Off the line, straight.</summary>
    private Vector3 RpElbowOut(RpArm arm, Vector3 shoulder, Vector3 spot, Vector3 pole) {
        var back = Quaternion.Inverse(arm.Heading);
        var way = SafeNormal(Vector3.Transform(spot - shoulder, back), -Vector3.UnitY);
        var to = Vector3.Transform(pole, back);
        to -= way * Vector3.Dot(to, way);
        var had = renderFrame - arm.OutFrame <= 5 && arm.Out != Vector3.Zero;
        if(had) {
            var was = Vector3.Transform(arm.Out, FromTo(arm.OutWay, way));
            was = SafeNormal(was - way * Vector3.Dot(was, way), Vector3.UnitX);
            // (straight at it: no way to say which side)
            to = to.LengthSquared() < 1e-6f ? was : Vector3.Normalize(to);
            var quick = arm.Throwing ? 70f : 15f;
            var dt = Math.Clamp(lastDt, .0005f, .1f);
            var off = MathF.Atan2(Vector3.Dot(way, Vector3.Cross(to, was)), Vector3.Dot(to, was));
            if(MathF.Abs(off) > 2.7f && off * arm.OutGo > 0) off -= MathF.CopySign(MathF.Tau, off);
            var fade = MathF.Exp(-quick * dt);
            var push = (arm.OutGo + quick * off) * dt;
            (off, arm.OutGo) = ((off + push) * fade, (arm.OutGo - quick * push) * fade);
            to = Vector3.Transform(to, Quaternion.CreateFromAxisAngle(way, off));
        } else { to = SafeNormal(to, Vector3.UnitX); arm.OutGo = 0; }
        (arm.Out, arm.OutWay, arm.OutFrame) = (to, way, renderFrame);
        return Vector3.Transform(to, arm.Heading);
    }

    /// <summary>What's held, in the hand: turned or shifted in it all of a sudden, it goes over to that.</summary>
    private static void RpEvenProp(RpItem item, RpArm arm, Vector3 wrist, Quaternion hand, float dt) {
        var even = item.Even ??= new EvenHand();
        if(!item.Shown || !float.IsFinite(item.At.LengthSquared() + item.Turn.LengthSquared())) { even.Forget(); return; }
        dt = Math.Clamp(dt, .0005f, .1f);
        var back = Quaternion.Inverse(hand);
        var own = Vector3.Transform(item.At - wrist, back);
        Span<float> at = stackalloc float[] { own.X, own.Y, own.Z };
        even.At.Step(at, dt, .06f + 20 * dt, 9, .04f, .18f, .70f, 2.6f);
        item.At = wrist + Vector3.Transform(new Vector3(at[0], at[1], at[2]), hand);
        item.Turn = Quaternion.Normalize(hand * even.Turn.Step(Quaternion.Normalize(back * item.Turn), dt, 1.5f + 160 * dt, 60, .35f, .18f, .70f, 20));
        // (a glass, one hold changed for another: level all the way)
        var levels = item.P.Rig.Kind == "drink" && !item.P.Busy && !item.P.Mouth && arm.Weight >= 1 && (even.Turn.Off || arm.Even is { Turn.Off: true });
        item.Level = Math.Clamp(item.Level + (levels ? 4 : -4) * dt, 0, 1);
        if(item.Level > 0) item.Turn = Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, FromTo(Vector3.Transform(Vector3.UnitZ, item.Turn), Vector3.Transform(Vector3.UnitZ, item.P.Grip.Turn)), SmoothStep(item.Level)) * item.Turn);
    }

    /// <summary>What's come off it and is on its way down (its ash, a cigar's end, crumbs): down from where it came off, however the hand moves on meanwhile.</summary>
    internal static void RpFallsOff(RpItem item, Vector3 at, Quaternion turn) {
        var p = item.P;
        var smoke = p.Rig.Kind == "smoke";
        if(p.Snipped >= 0 && item.CutAt == null) item.CutAt = (at, turn);
        else if(p.Snipped < 0) item.CutAt = null;
        if(p.Fell >= 0 && item.FellAt == null) item.FellAt = (at, turn);
        else if(p.Fell < 0) item.FellAt = null;
        if(smoke && item.CutAt is { } cut) Falls(3, p.Snipped, cut);
        if(item.FellAt is not { } fell) return;
        if(smoke && p.Rig.Thins.Length == 0 && p.Rig.Burns.Length == 3) { Falls(5, p.Fell, fell); Falls(6, p.Fell, fell); }
        else if(p.Rig.Kind == "food") for(var i = 11; i < 14; i++) Falls(i, p.Fell, fell);
        void Falls(int part, float t, (Vector3 At, Quaternion Turn) from) {
            var b = p.Parts[part];
            var back = Quaternion.Inverse(turn);
            var down = Vector3.UnitY * (-4.9f * t * t);
            var off = b.Offset - Vector3.Transform(down / p.Size, Quaternion.Inverse(p.Grip.Turn));
            var world = from.At + Vector3.Transform((off - p.Rig.Anchor) * p.Size, from.Turn) + down;
            p.Parts[part] = b with { Offset = p.Rig.Anchor + Vector3.Transform(world - at, back) / p.Size, Turn = Quaternion.Normalize(back * from.Turn * b.Turn) };
        }
    }

    /// <summary>A hand up to something, or down again: turned round half way, it slows down first.</summary>
    private static void RpRise(RpArm arm, float dt, float rate) {
        dt = Math.Clamp(dt, 0, .1f);
        // (out of the way for a hand on someone, a phone: that can't wait)
        var most = (rate <= -4 ? 12 * -rate : 13) * dt;
        arm.Rising += Math.Clamp(rate - arm.Rising, -most, most);
        arm.Weight += arm.Rising * dt;
        if(arm.Weight >= 1 || arm.Weight <= 0) (arm.Weight, arm.Rising) = (Math.Clamp(arm.Weight, 0, 1), 0);
    }
}
