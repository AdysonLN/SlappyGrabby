using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape.Posing;
using static GrabbySlappy.Tests.Replay;

namespace GrabbySlappy.Tests;

// A hand held on somebody: the sums HandPoser, HandPoserAim, ArmPoses, PairMove and ArmTold had before APE took them, against APE's.
internal static class Holds {
    private static readonly Vector3 X = Vector3.UnitX, Y = Vector3.UnitY, Z = Vector3.UnitZ;
    private static Vector3 SafeNormal(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;
    private static float SmoothStep(float x) => x * x * (3 - 2 * x);

    // ---- how far off it may be

    [Fixture]
    private static void LetsGo() {
        var most = Headless.Kind("Arms")!.GetMethod("TipsMost", Headless.Any)!.CreateDelegate<Func<float, float, bool, float>>();
        // (they walked off: an arm stayed stretched out after them, however far they were)
        Require(most(.5f, .5f, true) == .25f && most(.5f, .5f, false) is > .18f and < .19f, "fingertips reach out for somebody only so far past the arm's length, then the hand lets go");
        Require(most(.5f, 0, true) == .08f && most(.5f, 0, false) == .08f, "with nothing allowed past it, what's as good as touched stays held");
    }

    // ---- which way the elbow goes

    private static (bool Self, Vector3 Reach, Vector3 Pole)[] Examples(string list) {
        var all = (Array)Headless.Field(Headless.Kind("Arms")!, list)!.GetValue(null)!;
        T Of<T>(object one, string name) => (T)one.GetType().GetProperty(name)!.GetValue(one)!;
        return [.. all.Cast<object>().Select(one => (Of<bool>(one, "Self"), Of<Vector3>(one, "Reach"), Of<Vector3>(one, "Pole")))];
    }

    private static Vector3 OldExample((bool Self, Vector3 Reach, Vector3 Pole)[] examples, Vector3 reach, int side, bool self, out float sure) {
        sure = 0;
        if(reach.LengthSquared() < 1e-8f) return Vector3.Zero;
        var mirror = side == 0 ? new Vector3(1, 1, 1) : new Vector3(-1, 1, 1);
        var way = Vector3.Normalize(reach * mirror);
        Span<float> near = stackalloc float[3];
        Span<int> which = stackalloc int[3];
        for(var k = 0; k < 3; k++) { near[k] = -2; which[k] = -1; }
        for(var i = 0; i < examples.Length; i++) {
            if(examples[i].Self != self) continue;
            var c = Vector3.Dot(way, Vector3.Normalize(examples[i].Reach));
            for(var k = 0; k < 3; k++) {
                if(c <= near[k]) continue;
                for(var m = 2; m > k; m--) { near[m] = near[m - 1]; which[m] = which[m - 1]; }
                near[k] = c; which[k] = i;
                break;
            }
        }
        if(which[0] < 0) return Vector3.Zero;
        var pole = Vector3.Zero;
        for(var k = 0; k < 3; k++) {
            if(which[k] < 0) continue;
            pole += examples[which[k]].Pole * MathF.Pow(MathF.Max(1e-3f, near[k] - 0.5f), 4);
        }
        if(pole.LengthSquared() < 1e-8f) return Vector3.Zero;
        sure = Math.Clamp((near[0] - 0.75f) / 0.2f, 0, 1);
        return Vector3.Normalize(pole) * mirror;
    }

    private delegate Vector3 ExamplePole(Vector3 reach, int side, bool self, out float sure);

    [Fixture]
    private static void ExampleElbows() {
        var arms = Headless.Kind("Arms")!;
        var now = arms.GetMethod("ArmExamplePole", Headless.Any)!.CreateDelegate<ExamplePole>();
        var more = arms.GetMethod("UseMoreArmExamples", Headless.Any)!.CreateDelegate<Action<bool>>();
        var posed = Examples("ArmExamples");
        var both = posed.Concat(Examples("ArmExamplesSolved")).ToArray();
        try {
            foreach(var solved in new[] { false, true }) {
                more(solved);
                foreach(var side in new[] { 0, 1 }) foreach(var self in new[] { false, true })
                    for(var i = 0; i < 2000; i++) {
                        var reach = (i % 7 + 1) * .1f * new Vector3(MathF.Sin(i * .37f), MathF.Cos(i * .23f), MathF.Sin(i * .11f + 1));
                        var old = OldExample(solved ? both : posed, reach, side, self, out var was);
                        Require(Vector3.Distance(old, now(reach, side, self, out var sure)) < 1e-5f && MathF.Abs(was - sure) < 1e-5f, $"example for {reach}, side {side}, self {self}");
                    }
                Require(now(default, 0, true, out var none) == default && none == 0, "no reach, no example");
            }
        } finally { more(true); }
    }

    private static Vector3 OldElbow(Vector3 line, Vector3 bend, Vector3 up, bool steady, Vector3 last, float drop) {
        if(steady) bend = last;
        bend -= line * Vector3.Dot(bend, line);
        if(!steady) {
            bend -= up * drop * MathF.Max(bend.Length(), 0.05f);
            bend -= line * Vector3.Dot(bend, line);
        }
        return SafeNormal(bend, SafeNormal(Vector3.Cross(line, X), -up));
    }
    private static Vector3 Elbow(Vector3 shoulder, Vector3 wrist, float upper, float fore, Vector3 pole) {
        var way = SafeNormal(wrist - shoulder, -Y);
        var far = Math.Clamp(Vector3.Distance(wrist, shoulder), .01f, .9995f * (upper + fore));
        var along = (upper * upper - fore * fore + far * far) / (2 * far);
        return shoulder + way * along + SafeNormal(pole - way * Vector3.Dot(pole, way), default) * MathF.Sqrt(MathF.Max(0, upper * upper - along * along));
    }

    /// <summary>The elbow over a reach that goes across the front, straight through under the shoulder, round to the back and past the
    /// arm's length: dropped from the animation's or kept steady, by the examples, by the grip, out behind the waist, and eased.</summary>
    [Fixture]
    private static void ElbowsWay() {
        const float drop = .35f, ease = 6;
        var examples = Examples("ArmExamples").Concat(Examples("ArmExamplesSolved")).ToArray();
        foreach(var size in new[] { 1f, .55f }) foreach(var side in new[] { 0, 1 }) foreach(var hold in new[] { "theirs", "own", "grip" }) foreach(var fps in Rates) {
            var body = new MadeBody(size);
            var arm = ArmBones.For(body.Rig, side == 0 ? PinChains.HandL : PinChains.HandR)!;
            var out_ = side == 0 ? 1f : -1f;
            var replay = new Replay($"{hold}, side {side}, size {size}, {fps} fps", 2, .5f);
            Vector3 oldKept = default, nowKept = default;
            var chestRest = body.Way("j_sebo_c");
            for(var frame = 0; frame < 4 * fps; frame++) {
                var (t, dt) = (frame / (float)fps, 1f / fps);
                body.Move(t);
                var start = ArmTurns.Of(arm, body.Model);
                var hang = new ArmHang(start.Chest, body.Model[arm.Collar].Rotation, start.Shoulder, Vector3.Distance(start.Shoulder, start.Elbow), Vector3.Distance(start.Elbow, start.Wrist));
                var chest = Quaternion.Normalize(start.Chest * Quaternion.Inverse(chestRest));
                var round = -.7f + 3.4f * (.5f - .5f * MathF.Cos(1.3f * t));
                var wrist = start.Shoulder + size * new Vector3(out_ * .3f * MathF.Sin(round), -.3f + .32f * MathF.Sin(1.9f * t), .3f * MathF.Cos(round)) * (1 + .6f * MathF.Sin(2.3f * t));
                var line = SafeNormal(wrist - start.Shoulder, -Y);
                var (grip, own) = (hold == "grip", hold == "own");
                var gripWay = Vector3.Transform(new Vector3(out_ * .8f, -.45f, -.3f), chest);
                var inChest = Vector3.Transform(wrist - start.Shoulder, Quaternion.Inverse(chest));
                var behind = SmoothStep(Math.Clamp((-inChest.Z - 0.03f) / 0.12f, 0f, 1f));
                var rearWay = Vector3.Transform(new Vector3(out_ * .75f, -.15f, -1), chest);

                var last = Vector3.Transform(oldKept, chest);
                var steady = own && last != default;
                var pole = OldElbow(line, start.Elbow - start.Shoulder, Y, steady, last, drop);
                if(!grip && OldExample(examples, wrist - start.Shoulder, side, own, out var sure) is var example && sure > 0 && example != default)
                    pole = SafeNormal(Vector3.Lerp(pole, SafeNormal(example - line * Vector3.Dot(example, line), pole), sure), pole);
                if(grip) {
                    pole = SafeNormal(gripWay - line * Vector3.Dot(gripWay, line), pole);
                    pole = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(line, 10 * MathF.PI / 180 * out_));
                }
                if(own && behind > 0) pole = SafeNormal(Vector3.Lerp(pole, SafeNormal(rearWay - line * Vector3.Dot(rearWay, line), pole), behind * 0.85f), pole);
                if(last != default) pole = SafeNormal(Vector3.Lerp(last, pole, 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * ease)), pole);
                oldKept = Vector3.Transform(pole, Quaternion.Inverse(chest));

                var kept = Vector3.Transform(nowKept, chest);
                var rule = new ArmPole(Y, own && kept != default ? kept : start.Elbow - start.Shoulder, grip ? gripWay : default, default, 0, own && kept != default ? 0 : drop, 0, 0);
                if(!grip) {
                    var way = OldExample(examples, wrist - start.Shoulder, side, own, out var by);
                    rule = rule with { Preferred = way, Preference = by };
                }
                rule = new(Y, ArmPlacer.Pole(hang, wrist, rule, default, 0), default, own ? rearWay : default, own ? behind * .85f : 0, 0, grip ? 10 * out_ : 0, 0);
                var now = MotionMath.EaseWay(kept, ArmPlacer.Pole(hang, wrist, rule, default, 0), ease, dt);
                nowKept = Vector3.Transform(now, Quaternion.Inverse(chest));
                replay.Frame(new(Elbow(start.Shoulder, wrist, hang.Upper, hang.Fore, pole), Quaternion.Identity), new(Elbow(start.Shoulder, wrist, hang.Upper, hang.Fore, now), Quaternion.Identity));
            }
            replay.Check();
        }
    }

    // ---- the palm

    /// <summary>Off the skin where the two hands meet, back through a hand drawn larger, and the arm's goal of it.</summary>
    [Fixture]
    private static void PalmsPlace() {
        var frame = Headless.Kind("PlainMath")!.GetMethod("TurnFrame", Headless.Any)!.CreateDelegate<Func<Vector3, Vector3, Vector3, Vector3, Quaternion>>();
        foreach(var size in new[] { 1f, .55f }) foreach(var side in new[] { 0, 1 }) foreach(var fps in Rates) {
            var body = new MadeBody(size);
            var arm = ArmBones.For(body.Rig, side == 0 ? PinChains.HandL : PinChains.HandR)!;
            var m = side == 0 ? 1f : -1f;
            var replay = new Replay($"palm, side {side}, size {size}, {fps} fps");
            for(var i = 0; i < 3 * fps; i++) {
                var t = i / (float)fps;
                body.Move(t);
                var start = ArmTurns.Of(arm, body.Model);
                var normal = Vector3.Transform(Y, start.Hand);
                var along = Vector3.Transform(X, start.Hand) * .09f * size;
                var centre = start.Wrist + .6f * along;
                var target = start.Shoulder + size * new Vector3(m * .2f * MathF.Cos(1.6f * t), -.25f, .3f);
                var face = Vector3.Normalize(new Vector3(m * MathF.Sin(1.3f * t), .4f * MathF.Sin(2.1f * t), 1));
                var fingers = Vector3.Normalize(new Vector3(MathF.Sin(2.9f * t), 1, .8f * MathF.Cos(1.7f * t)));
                // (it passes right under the other hand; that's not there for the last second)
                Vector3? under = t < 2 ? target + size * new Vector3(.12f * MathF.Cos(2.4f * t), .02f, 0) : null;
                Matrix4x4.Invert(Matrix4x4.CreateScale(1 + .3f * MathF.Sin(t), start.Wrist) * Matrix4x4.CreateRotationZ(.2f * MathF.Sin(1.9f * t), start.Wrist), out var undo);

                // before: across the palm, lifted, undone, and the frame from the hand's own axes
                var oldFingers = OldAcross(fingers, face, target, start.Shoulder);
                var palm = target;
                if(under is { } at) {
                    var apart = Vector3.Distance(at, palm);
                    if(apart < .08f) { var lift = 1f - apart / .08f; palm -= face * (.035f * lift * lift * (3f - 2f * lift)); }
                }
                var posed = Vector3.Transform(palm, undo);
                var oldShift = posed - palm;
                var oldFace = SafeNormal(Vector3.TransformNormal(face, undo), face);
                oldFingers = SafeNormal(Vector3.TransformNormal(oldFingers, undo), oldFingers);
                var hand = Quaternion.Normalize(frame(along, normal, oldFingers, oldFace) * start.Hand);
                var wrist = posed - Vector3.Transform(Vector3.Transform(centre - start.Wrist, Quaternion.Inverse(start.Hand)), hand);

                var contact = new PalmContact(target, face, ArmPlacer.FingersAcrossPalm(fingers, face, target, start.Shoulder)).BeforeDrawn(undo, out var shift, under is { } on ? (on, .08f, .035f) : null);
                var goal = ArmPlacer.Palm(start, centre, normal, along, contact.Point, contact.Facing, contact.Fingers, 0);
                Require(Vector3.Distance(shift, oldShift) < 1e-5f, "the other body's links go along by the hand's own shift");
                replay.Frame(new(wrist, hand), new(ArmPlacer.Wrist(goal), goal.Hand));
            }
            replay.Check();
        }
    }

    private static Vector3 OldAcross(Vector3 fingerWay, Vector3 palmFace, Vector3 palmTarget, Vector3 shoulder) {
        var flat = fingerWay - palmFace * Vector3.Dot(fingerWay, palmFace);
        var sure = Math.Clamp(flat.Length() / 0.5f, 0, 1);
        if(sure >= 1) return fingerWay;
        var armWay = palmTarget - shoulder;
        armWay -= palmFace * Vector3.Dot(armWay, palmFace);
        if(armWay.LengthSquared() <= 1e-8f) return fingerWay;
        armWay = Vector3.Normalize(armWay);
        var meant = flat.LengthSquared() > 1e-8f ? Vector3.Normalize(flat) : armWay;
        var palmAxis = Vector3.Normalize(palmFace);
        var apart = MathF.Atan2(Vector3.Dot(Vector3.Cross(armWay, meant), palmAxis), Vector3.Dot(armWay, meant));
        return SafeNormal(Vector3.Transform(armWay, Quaternion.CreateFromAxisAngle(palmAxis, apart * sure)), fingerWay);
    }

    // ---- round a shaft

    private sealed class OldGrip {
        internal float Around;
        private bool known, hasLast, flipping;
        private int aroundThumb;
        internal int Thumb;
        private double? wrongSince;
        private double flipAt;
        private Vector3 flipPalm, flipFingers, lastPalm, lastFingers;

        internal (Vector3 Face, Vector3 Fingers) Step(Vector3 shaftAt, Vector3 z, Vector3 x, Vector3 y, Vector3 shoulder, int side, int from, bool stroking, bool toBase, float tilt, double now, float seconds) {
            var a = Vector3.Normalize(shaftAt - shoulder);
            var az = Vector3.Dot(a, z);
            var across = a - z * az;
            var down = SafeNormal(-y - z * Vector3.Dot(-y, z), -y);
            var hand = SafeNormal(across + down * 0.2f, down);
            var handed = side == 1 ? 1f : -1f;
            var sideways = X - z * Vector3.Dot(X, z);
            var slant = Math.Clamp(tilt + 10f * MathF.Abs(az), 0f, 30f) * MathF.PI / 180;
            var wantAround = MathF.Atan2(Vector3.Dot(hand, y), Vector3.Dot(hand, x));
            if(from is 1 or 2) {
                var thumbNow = Thumb != 0 ? Thumb : 1;
                var fingersAcross = handed * thumbNow * (from == 1 ? -1f : 1f);
                float? before = null;
                if(known) {
                    before = Around - wantAround;
                    while(before > MathF.PI) before -= MathF.Tau;
                    while(before < -MathF.PI) before += MathF.Tau;
                }
                var toward = (fingersAcross > 0 ? 0f : MathF.PI) - wantAround;
                while(toward > MathF.PI) toward -= MathF.Tau;
                while(toward < -MathF.PI) toward += MathF.Tau;
                if(MathF.Abs(toward) > 120 * MathF.PI / 180 && MathF.Abs(before ?? 0) > 1e-3f && MathF.Sign(before ?? 0) != MathF.Sign(toward)) toward -= MathF.Tau * MathF.Sign(toward);
                wantAround += Math.Clamp(toward, -MathF.PI / 4, MathF.PI / 4);
                if(aroundThumb != thumbNow) (Around, known, aroundThumb) = (wantAround, true, thumbNow);
            }
            if(!known) (Around, known) = (wantAround, true);
            else {
                var dt = Math.Clamp(seconds, 0f, 0.1f);
                var diff = wantAround - Around;
                while(diff > MathF.PI) diff -= 2 * MathF.PI;
                while(diff < -MathF.PI) diff += 2 * MathF.PI;
                Around += Math.Clamp(diff * (1 - MathF.Exp(-dt * 6f)), -2.5f * dt, 2.5f * dt);
            }
            hand = SafeNormal(x * MathF.Cos(Around) + y * MathF.Sin(Around), hand);
            var lean = 0f;
            if(a.Y > -0.6f && sideways.Length() > 0.5f) lean = Vector3.Dot(Vector3.Cross(z * handed, hand), Vector3.Normalize(sideways)) * handed;
            var wanted = MathF.Abs(lean) > 0.2f ? (lean > 0 ? 1 : -1) : 0;
            void Flip(int to) {
                if(hasLast) (flipPalm, flipFingers, flipAt, flipping) = (lastPalm, lastFingers, now, true);
                Thumb = to;
            }
            if(stroking) {
                var set = toBase ? -1 : 1;
                if(Thumb == 0) Thumb = set; else if(Thumb != set) Flip(set);
                wrongSince = null;
            } else if(Thumb == 0) Thumb = wanted != 0 ? wanted : az >= -0.1f ? 1 : -1;
            else if(wanted != 0 && wanted != Thumb && MathF.Abs(lean) > 0.4f) {
                wrongSince ??= now;
                if(now - wrongSince.Value > 0.4 && hasLast) { Flip(wanted); wrongSince = null; }
            } else wrongSince = null;
            var thumb = z * Thumb;
            var face = SafeNormal(Vector3.Cross(thumb * handed, hand), x);
            var fingers = SafeNormal(hand * MathF.Cos(slant) + thumb * MathF.Sin(slant), hand);
            if(flipping) {
                var t = (float)(now - flipAt) / 0.35f;
                if(t >= 1) flipping = false;
                else {
                    var part = Quaternion.Slerp(Quaternion.Identity, frame(flipFingers, flipPalm, fingers, face), t * t * (3 - 2 * t));
                    face = SafeNormal(Vector3.Transform(flipPalm, part), face);
                    fingers = SafeNormal(Vector3.Transform(flipFingers, part), fingers);
                }
            }
            (lastPalm, lastFingers, hasLast) = (face, fingers, true);
            return (face, fingers);
        }
        private readonly Func<Vector3, Vector3, Vector3, Vector3, Quaternion> frame = Headless.Kind("PlainMath")!.GetMethod("TurnFrame", Headless.Any)!.CreateDelegate<Func<Vector3, Vector3, Vector3, Vector3, Quaternion>>();
    }

    /// <summary>A shaft that swings round and crosses the arm's line, held as it comes, from over it and from under, the thumb turned over
    /// by its owner or by itself once it's been the wrong way for a while.</summary>
    [Fixture]
    private static void RoundAShaft() {
        var fromTo = Headless.Kind("PlainMath")!.GetMethod("FromTo", Headless.Any)!.CreateDelegate<Func<Vector3, Vector3, Quaternion>>();
        foreach(var size in new[] { 1f, .55f }) foreach(var side in new[] { 0, 1 }) foreach(var from in new[] { 0, 1, 2 }) foreach(var stroking in new[] { false, true }) foreach(var fps in Rates) {
            var m = side == 0 ? 1f : -1f;
            var (before, history) = (new OldGrip(), new GripTurnHistory());
            var replay = new Replay($"round a shaft, side {side}, from {from}, {(stroking ? "stroked" : "held")}, size {size}, {fps} fps", 1, .25f);
            double clock = 0;
            var turned = 0;
            for(var i = 0; i < 5 * fps; i++) {
                // (a little off the rate: the .4 seconds a thumb waits are whole frames else, and rounding says which one)
                var (t, dt) = (i / (float)fps, i == 0 ? 0 : .997f / fps);
                clock += dt;
                var shoulder = size * new Vector3(m * .15f, 1.3f + .1f * MathF.Sin(1.3f * t), 0);
                var at = size * new Vector3(m * .1f * MathF.Sin(1.1f * t), 1.25f + .45f * MathF.Sin(.9f * t), .38f);
                var z = Vector3.Normalize(new Vector3(MathF.Sin(1.7f * t), .3f + MathF.Cos(1.2f * t), -.8f * MathF.Cos(.7f * t)));
                var rest = new Vector3(0, -.35f, -1);
                var (x, y) = ArmPlacer.GripFrame(rest, Y, z);
                var restZ = SafeNormal(rest, Z);
                var restX = SafeNormal(Vector3.Cross(Y, restZ), X);
                var oldX = SafeNormal(Vector3.Transform(restX, fromTo(restZ, z)), restX);
                oldX = SafeNormal(oldX - z * Vector3.Dot(oldX, z), restX);
                Require(Vector3.Distance(x, oldX) < 1e-4f && Vector3.Distance(y, Vector3.Cross(z, oldX)) < 1e-4f, $"the shaft's frame at {t}");
                var toBase = t is > 1.2f and < 3.1f;
                var old = before.Step(at, z, oldX, Vector3.Cross(z, oldX), shoulder, side, from, stroking, toBase, 8, clock, dt);
                const float outward = .03f, along = .06f;
                var was = history.Thumb;
                var now = ArmPlacer.Grip(new(at, z, x, y, outward, along, 8), shoulder, side == 0 ? MotionSide.Left : MotionSide.Right, (GripSide)from, stroking ? toBase ? -1 : 1 : 0, dt, ref history);
                if(was != 0 && was != history.Thumb) turned++;
                var plain = Quaternion.Identity;
                replay.Frame(new(at - old.Face * outward - old.Fingers * along, plain, State: before.Thumb), new(now.Point, plain, State: history.Thumb));
                Require(Vector3.Distance(old.Face, now.Facing) < 4e-3f && Vector3.Distance(old.Fingers, now.Fingers) < 4e-3f, $"the palm round a shaft at {t}, side {side}, from {from}");
            }
            Require(!stroking || turned == 2, $"the thumb turned over {turned} times");
            replay.Check();
        }
    }

    // ---- two hands moved as one, and skin

    [Fixture]
    private static void TwoWristsTogether() {
        var random = new Random(7);
        float Any() => (float)random.NextDouble() * 2 - 1;
        var (short_, stuck) = (0, 0);
        for(var i = 0; i < 4000; i++) {
            Vector3 a = .15f * X, b = -.15f * X;
            var (reachA, reachB) = (.3f + .2f * MathF.Abs(Any()), .3f + .2f * MathF.Abs(Any()));
            var atA = new Vector3(.1f + .4f * Any(), .4f * Any(), .3f + .4f * Any());
            var atB = atA + new Vector3(-.15f + .1f * Any(), .1f * Any(), .1f * Any());
            // before: each arm in turn brings both back to where it reaches
            var (oldA, oldB) = (atA, atB);
            for(var n = 0; n < 12; n++) {
                static Vector3 Short(Vector3 shoulder, float most, Vector3 at) { var off = at - shoulder; return off.Length() <= most + 1e-5f ? Vector3.Zero : Vector3.Normalize(off) * most - off; }
                var first = Short(a, reachA, oldA);
                oldA += first; oldB += first;
                var other = Short(b, reachB, oldB);
                oldA += other; oldB += other;
                if(first == Vector3.Zero && other == Vector3.Zero) break;
            }
            var now = BodyReach.SharedPoint(atA, a, reachA, b - (atB - atA), reachB, ordered: true);
            if(now != atA) short_++;
            if(Vector3.Distance(oldB, b) > reachB + .001f || Vector3.Distance(oldA, a) > reachA + .001f) stuck++;
            Require(Vector3.Distance(oldA, now) < 5e-4f, $"two wrists at {atA} and {atB}: {oldA} before, {now}");
        }
        Require(short_ > 500, $"{short_} of the moves were stopped, {stuck} out of both arms' reach");
    }

    [Fixture]
    private static void SkinPoints() {
        var random = new Random(3);
        float Any() => (float)random.NextDouble() * 2 - 1;
        Vector3 Point() => new(Any(), Any(), Any());
        for(var i = 0; i < 500; i++) {
            var bones = new Matrix4x4[4];
            var weights = new float[4];
            for(var k = 0; k < 4; k++) {
                bones[k] = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new(Point(), Any()))) * Matrix4x4.CreateScale(1 + .3f * Any()) * Matrix4x4.CreateTranslation(Point());
                weights[k] = MathF.Max(0, Any());
            }
            Matrix4x4 old = default;
            var total = 0f;
            for(var k = 0; k < 4; k++) { old += bones[k] * weights[k]; total += weights[k]; }
            var ok = total >= .01f;
            if(ok) { old *= 1 / total; old.M44 = 1; }
            var p = Point();
            Require(SkinMath.Blend(bones, weights, out var now) == ok && (!ok || Vector3.Distance(Vector3.Transform(p, old), Vector3.Transform(p, now)) < 1e-5f), $"skin on four bones, {i}");

            // the nearest that faces the way asked: else the nearest of any
            var points = Enumerable.Range(0, 60).Select(_ => (At: Point(), Normal: Vector3.Normalize(Point()))).ToArray();
            var (rest, facing) = (Point(), Vector3.Normalize(Point()));
            var least = i % 5 == 0 ? .9999f : .2f;
            var (best, off) = (-1, float.MaxValue);
            for(var k = 0; k < 60; k++) { var d = Vector3.DistanceSquared(points[k].At, rest); if(d < off && Vector3.Dot(points[k].Normal, facing) > least) (best, off) = (k, d); }
            if(best < 0) for(var k = 0; k < 60; k++) if(Vector3.DistanceSquared(points[k].At, rest) is var d && d < off) (best, off) = (k, d);
            var near = new NearestFacing(rest, facing, least);
            for(var k = 0; k < 60; k++) near.Offer(k, points[k].At, points[k].Normal);
            Require((near.Index >= 0 ? near.Index : near.Any) == best, $"the nearest skin, {i}");
        }
    }
}
