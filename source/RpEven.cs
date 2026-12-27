using System;
using System.Numerics;
using Ape.Posing;

namespace GrabbySlappy;

// Nothing a hand does with a prop starts, stops or turns round at once. Broken off half way, held another way all of a sudden, on to the next thing before
// the last one's over: it goes on the way it was going, and over to the new from there. As long as nothing jumps it's all left exactly as it's worked out:
// nothing here comes late.
internal sealed partial class PropHands {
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
                turns = MotionMath.RotationVector(Quaternion.Normalize(turned * Quaternion.Inverse(turn))) / dt;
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
            fromTurn = Quaternion.Normalize(MotionMath.FromRotationVector(Vector3.Transform(spin * dt, standsTurn)) * fromTurn);
            (go, spin) = (go * fade, spin * fade);
            var round = MotionMath.RotationVector(Quaternion.Normalize(turned * Quaternion.Inverse(fromTurn)));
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
            return (Vector3.Lerp(fromAt, to, t) + Vector3.UnitY * (.10f * MathF.Min(1, far) * MathF.Sin(MathF.PI * t)), Quaternion.Normalize(MotionMath.FromRotationVector(way * t) * fromTurn));
        }
    }

    /// <summary>An arm's own bones between hanging down and up there, each against the one before it. The short way round from the one to the other is the
    /// other way round as they come past half a turn from each other: it went over to that at once.</summary>
    internal sealed class EvenRise {
        private readonly TurnEase[] bones = { new(), new(), new() };
        public bool Off => bones[0].Easing || bones[1].Easing || bones[2].Easing;
        public void Forget() { foreach(var b in bones) b.Reset(); }
        /// <param name="up">how far up it still is, on its way down: down there it's the game's again, whatever's still between</param>
        public Quaternion Step(int bone, Quaternion turn, float dt, float up) {
            var even = bones[bone].Step(turn, dt, new(1.2f + 120 * dt, 42, .35f, .20f, .80f, 24));
            return up >= .35f ? even : Quaternion.Slerp(turn, even, SmoothStep(Math.Clamp(up / .35f, 0, 1)));
        }
    }

    /// <summary>A hand, on its way through all it's told to do.</summary>
    internal sealed class EvenHand {
        public readonly JumpEase At = new(3);
        public readonly TurnEase Turn = new();
        public readonly HandShapeEase Fingers = new();
        public string For = string.Empty;   // (what it held as it was told last, how long that)
        public float Since;
        public float Free;        // (how far out it goes without being held back: an arm's only so long)
        public (Vector3 Wrist, Vector3 Fingers, Vector3 Palm, float[]? Shape) Told;   // (what it was told last, before any of this)
        public void Forget() { At.Reset(); Turn.Reset(); Fingers.Reset(); }
        /// <summary>It's there now, whatever it's told next: from there, then.</summary>
        public void From(Vector3 wrist, Quaternion turn) {
            Fingers.Reset();
            At.From(wrist * HandPlace.Arm);
            Turn.From(turn);
        }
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
        // (a shaker's shaken as hard as that: it's meant. Only once it's held for that a moment, though)
        even.Since = even.For == arm.Type ? even.Since + dt : 0;
        even.For = arm.Type;
        var shaken = even.Since > .30f && (arm.Type.EndsWith(".shake", StringComparison.Ordinal) || arm.Type == "rp_shaker+");
        // (exact: over to it soon, not carried on past it)
        arm.WristOwn = even.At.Step(arm.WristOwn * metres, dt, new((.08f + 26 * dt) * (arm.Throwing ? 12 : shaken || exact ? 2.6f : 1), arm.Throwing || exact ? 22 : 9, exact ? .010f : .045f, exact ? .12f : .20f, .80f, 3.2f)) / metres;
        // (carried on past where it's told on its way: no further out than an arm goes, and no stop there it'd have to come loose from)
        const float most = .985f;
        var told_ = MathF.Min(even.Told.Wrist.Length(), most);
        var free = MathF.Max(.80f, told_);
        even.Free = free >= even.Free || !even.At.Easing ? free : even.Free + (free - even.Free) * (1 - MathF.Exp(-6 * dt));
        if(arm.WristOwn.Length() is var far && far > even.Free) arm.WristOwn *= MotionMath.SoftLimit(far, even.Free, MathF.Max(most, even.Free + .004f)) / far;
        // (an arm nearly straight: the last of it comes slowly. A hand that leans on something is to be right there)
        float soft = exact || arm.Type.StartsWith("lean", StringComparison.Ordinal) ? .97f : .86f;
        var out_ = arm.WristOwn.Length();
        if(out_ > soft) arm.WristOwn *= MotionMath.SoftLimit(out_, soft, most) / out_;
        var turn = even.Turn.Step(RpFrame(arm.Fingers, arm.Palm), dt, new((.8f + 90 * dt) * (arm.Throwing ? 8 : exact ? 3 : 1), arm.Throwing ? 90 : exact ? 110 : 42, exact ? .05f : .35f, exact ? .10f : .20f, .80f, arm.Throwing ? 70 : 20));
        (arm.Fingers, arm.Palm) = (Vector3.Transform(Vector3.UnitZ, turn), Vector3.Transform(Vector3.UnitY, turn));
        // (the fingers the same - its own: what a hold is isn't touched)
        if(arm.ShapeNow is not { } shape) { even.Fingers.Reset(); return; }
        arm.ShapeNow = even.Fingers.Step(shape, dt, new(3 + 330 * dt, 170, .6f, .14f, .36f, 45)) ?? shape;
    }

    /// <summary>The elbow round the line from the shoulder to the hand: it swings over to where it's to be, a little after. (Told by a way of its own, it was
    /// round on the other side at once as the hand came past that.) Off the line, straight.</summary>
    private Vector3 RpElbowOut(RpArm arm, Vector3 shoulder, Vector3 spot, Vector3 pole) {
        var back = Quaternion.Inverse(arm.Heading);
        if(renderFrame - arm.OutFrame > 5) arm.Out.Reset();
        arm.OutFrame = renderFrame;
        return Vector3.Transform(arm.Out.Step(Vector3.Transform(spot - shoulder, back), Vector3.Transform(pole, back), arm.Throwing ? 70 : 15, MathF.Max(lastDt, .0005f)), arm.Heading);
    }

    /// <summary>What's held, in the hand: turned or shifted in it all of a sudden, it goes over to that.</summary>
    private static void RpEvenProp(RpItem item, RpArm arm, Vector3 wrist, Quaternion hand, float dt) {
        var even = item.Even ??= new EvenHand();
        if(!item.Shown || !float.IsFinite(item.At.LengthSquared() + item.Turn.LengthSquared())) { even.Forget(); return; }
        dt = Math.Clamp(dt, .0005f, .1f);
        var back = Quaternion.Inverse(hand);
        var own = Vector3.Transform(item.At - wrist, back);
        item.At = wrist + Vector3.Transform(even.At.Step(own, dt, new(.06f + 20 * dt, 9, .04f, .18f, .70f, 2.6f)), hand);
        item.Turn = Quaternion.Normalize(hand * even.Turn.Step(Quaternion.Normalize(back * item.Turn), dt, new(1.5f + 160 * dt, 60, .35f, .18f, .70f, 20)));
        // (a glass, one hold changed for another: level all the way)
        var levels = item.P.Rig.Kind == "drink" && !item.P.Busy && !item.P.Mouth && arm.Weight >= 1 && (even.Turn.Easing || arm.Even is { Turn.Easing: true });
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
