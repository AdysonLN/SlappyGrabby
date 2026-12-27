using System;
using System.Numerics;

namespace GrabbySlappy.Tests;

// How the fingers were worked out before APE did it (RpGrip.cs and the Rp...Hold.cs files at 5723c099), word for word. Only to compare with.
#pragma warning disable
internal static class Was {
    internal static Func<bool, float, float[]> GripPlaceAt = null!;
    private const float TopHoldUnder = .020f, RpTopAhead = 52, RpTopHangs = 24;
    private static RpGripped RpEnd(in RpHow how, RpGripped held) => how.Upended ? held with { Axis = -held.Axis } : held;
    internal static Vector3 SafeNormal(Vector3 v, Vector3 fallback) => v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : fallback;
    private static Quaternion FromTo(Vector3 from, Vector3 to) {
        if(from.LengthSquared() < 1e-10f || to.LengthSquared() < 1e-10f) return Quaternion.Identity;
        (from, to) = (Vector3.Normalize(from), Vector3.Normalize(to));
        var dot = Vector3.Dot(from, to);
        if(dot > .99999f) return Quaternion.Identity;
        if(dot > -.99999f) return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + dot));
        return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, MathF.Abs(from.X) < .9f ? Vector3.UnitX : Vector3.UnitY)), MathF.PI);
    }

    internal enum RpHoldKind { Wrap, Cup, Pinch, Between, Palm, Dart, Strike, Shield, Box, Slab, Rings, Cradle, Clutch, Pistol, Fan, Top, Book, Tips, Ball, Tip }
    internal readonly record struct RpHow(RpHoldKind Kind, float Radius, bool Faces = false, bool Along = false, bool Second = false, bool Flat = false, int Pose = 0, float? Turned = null, float OverX = 0, float OverY = 0, bool Barred = false, float Cone = 0, bool Points = false, bool Upended = false, bool Front = false, bool Open = false, float Above = 0, float Low = 0);
    internal sealed class RpHandForm {
        public readonly Vector3[] Root = new Vector3[5];
        public readonly float[,] Part = new float[5, 3];
        public Vector3 ThumbWay = new(.6f, .2f, .75f);
        public bool Three;                                  // (the fingers' last joints are bones of their own)
        public bool Like(RpHandForm other) {
            if(Three != other.Three) return false;
            for(var f = 0; f < 5; f++) {
                if(Vector3.DistanceSquared(Root[f], other.Root[f]) > 1e-4f) return false;
                for(var p = 0; p < 3; p++) if(MathF.Abs(Part[f, p] - other.Part[f, p]) > .01f) return false;
            }
            return true;
        }
        public const float Skin = .085f;                    // (from a finger's middle to its skin)
    }
    internal sealed record RpGripped(RpHow How, float[]? Shape, Vector3 At, Vector3 Axis, Vector3 Side) { public Vector3 Press { get; init; } public float[]? After { get; init; } }

    internal static Vector3 RpAcross(Vector3 axis, Vector3 way, Vector3 other) {
        var flat = way - axis * Vector3.Dot(way, axis);
        return flat.LengthSquared() > .04f ? Vector3.Normalize(flat) : SafeNormal(other - axis * Vector3.Dot(other, axis), Vector3.UnitX);
    }

    /// <summary>A prop's hold in this hand. <paramref name="palm"/>: the palm's length, metres; <paramref name="spot"/>: how far
    /// the held spot is up from the prop's flat end.</summary>
    internal static RpGripped RpGripWork(in RpHow how, RpHandForm hand, float palm, float size, float spot) {
        palm = MathF.Max(palm, .01f);
        var radius = how.Radius * size / palm;
        const float rad = MathF.PI / 180;
        switch(how.Kind) {
            case RpHoldKind.Cup: return RpCup(how, hand, radius, spot * size / palm);
            case RpHoldKind.Ball: return RpBallHand(how, hand, radius);
            case RpHoldKind.Tip: return RpBallTip(how, hand, radius);
            case RpHoldKind.Book: return RpBookHand(how, hand, size / palm);
            case RpHoldKind.Fan: return RpFanHold(how, hand, size / palm);
            case RpHoldKind.Top: return RpFromTop(how, hand, radius, size / palm);
            case RpHoldKind.Palm: return RpOnPalm(how, hand, spot * size / palm);
            case RpHoldKind.Between: return RpBetween(how, hand, radius);
            case RpHoldKind.Pinch: return RpOver(how, RpAhead(how, RpEnd(how, RpPinch(how, hand, radius)), size / palm), size / palm);
            // (pinched, and the same pinch with it the other way round in it: its lit end down past the other fingers. Rolled on between
            // the pads a little - just turned about, a drag had the elbow up at the shoulder)
            case RpHoldKind.Dart: {
                if(how.Pose is not (4 or 7)) return RpPinch(how, hand, radius);
                var pinch = RpPads(how, hand, radius, size / palm);
                if(how.Pose != 7) return pinch;
                // (for a drag it's rolled on a little between the pads: straight out of the lips then)
                var pads = pinch.Press;
                var about = Vector3.Transform(pinch.Axis, Quaternion.CreateFromAxisAngle(pads, RpBackRoll * rad));
                var by = RpBackIn * size / palm;             // (about where they have it)
                return pinch with { At = pinch.At + (pinch.Axis - about) * by, Axis = about, Side = RpAcross(about, Vector3.UnitX, Vector3.UnitZ) };
            }
            case RpHoldKind.Tips: return RpTips(how, hand, radius, size / palm);
            case RpHoldKind.Strike: return RpStrike(how, hand, size / palm);
            case RpHoldKind.Box: return RpBox(how, hand, radius);
            // (something flat, across its thin way: the thumb on the front of it, two fingers behind)
            case RpHoldKind.Slab: { var held = RpAhead(how, RpPinch(how, hand, radius)); if(how.Open) { RpSetFinger(held.Shape, hand, 3, 58, 52, 34, -1); RpSetFinger(held.Shape, hand, 4, 68, 66, 44, -3); } var press = Vector3.Normalize(RpPress - held.Axis * Vector3.Dot(RpPress, held.Axis)); return RpOver(how, held with { Side = how.Open ? press : Vector3.Cross(held.Axis, press) }, size / palm); }
            case RpHoldKind.Rings: return RpInRings(how, hand, size / palm);
            case RpHoldKind.Clutch: return RpClutched(how, hand, size / palm);
            case RpHoldKind.Pistol: return RpPistolHold(how, hand, size / palm);
            case RpHoldKind.Shield: return RpShield(how, size / palm);
            case RpHoldKind.Cradle: return RpCradle(how, hand, size / palm, spot);
            default: {
                var held = RpWrap(how, hand, radius);
                // (had lower down than what's its middle to everything else: round the foot of it)
                if(how.Low != 0) held = held with { At = held.At + held.Axis * (how.Low * size / palm) };
                return RpOver(how, how.Upended ? held with { Axis = -held.Axis } : held, size / palm);
            }
        }
    }

    // A biscuit, a slice: by its near end, all the rest of it out ahead of the palm.
    private static RpGripped RpAhead(in RpHow how, RpGripped held, float metre = 1) {
        if(!how.Front) return held;
        var ahead = Vector3.Normalize(Vector3.UnitY - RpPress * Vector3.Dot(Vector3.UnitY, RpPress));
        // (by its neck: its up is back at the hand, and what it goes by else is that far on)
        if(how.Above != 0) return held with { Axis = -ahead, At = held.At + ahead * (how.Above * metre), Side = RpAcross(-ahead, Vector3.UnitX, Vector3.UnitZ) };
        return held with { Axis = ahead, Side = RpAcross(ahead, Vector3.UnitX, Vector3.UnitZ) };
    }

    /// <summary>One that's held off its middle.</summary>
    internal static RpGripped RpOver(in RpHow how, RpGripped held, float metre) {
        if(how.OverX == 0 && how.OverY == 0) return held;
        var side = RpAcross(held.Axis, held.Side, Vector3.UnitX);
        return held with { At = held.At + (side * how.OverX + Vector3.Cross(side, held.Axis) * how.OverY) * metre };
    }

    // ---- the fingers

    /// <summary>A finger's way at a bend (degrees from straight, toward the palm) and swung to the thumb's side.</summary>
    internal static Vector3 RpWay(float bend, float swing) {
        var (s, c) = MathF.SinCos(bend * MathF.PI / 180);
        var (ss, cs) = MathF.SinCos(swing * MathF.PI / 180);
        return new Vector3(c * cs, s, c * ss);
    }

    internal static void RpSetJoint(float[] shape, int joint, Vector3 way, Vector3 across) {
        way = Vector3.Normalize(way);
        across = SafeNormal(across - way * Vector3.Dot(way, across), Vector3.UnitZ);
        // (the shapes' z goes the other way: from the thumb)
        (shape[joint * 6], shape[joint * 6 + 1], shape[joint * 6 + 2]) = (way.X, way.Y, -way.Z);
        (shape[joint * 6 + 3], shape[joint * 6 + 4], shape[joint * 6 + 5]) = (across.X, across.Y, -across.Z);
    }

    /// <summary>A finger (1 index to 4 little) bent so: its knuckle, middle and last joint, each from straight.</summary>
    internal static void RpSetFinger(float[] shape, RpHandForm hand, int finger, float a, float b, float c, float swing) {
        // (no last joint of its own: the one before it bent between the two)
        if(!hand.Three) b = b + (c - b) * .42f;
        var (ss, cs) = MathF.SinCos(swing * MathF.PI / 180);
        var across = new Vector3(-ss, 0, cs);
        var first = 2 + (finger - 1) * 3;
        RpSetJoint(shape, first, RpWay(a, swing), across);
        RpSetJoint(shape, first + 1, RpWay(b, swing), across);
        RpSetJoint(shape, first + 2, RpWay(c, swing), across);
    }

    /// <summary>The thumb's two parts, its pad toward that as far as a thumb rolls. Its first part's brought over from how it is at
    /// rest, not spun on the way, then rolled some; its second goes on from there with no twist against it at all: each turned to
    /// what it presses by itself, they were wrung round against each other - half a turn, for some hands.</summary>
    internal static void RpSetThumb(float[] shape, RpHandForm hand, Vector3 first, Vector3 second, Vector3 pad) {
        var (side, _) = RpThumbRoll(hand, ref first, ref second, pad);
        RpSetJoint(shape, 0, first, side);
        RpSetJoint(shape, 1, second, Vector3.Transform(side, FromTo(first, second)));
    }

    /// <summary>...and its pad, as it then is on its first part.</summary>
    internal static (Vector3 Side, Vector3 Faces) RpThumbRoll(RpHandForm hand, ref Vector3 first, ref Vector3 second, Vector3 pad) {
        const float most = 38 * MathF.PI / 180;
        var rest = hand.ThumbWay;
        (first, second) = (SafeNormal(first, rest), SafeNormal(second, first));
        var side = SafeNormal(Vector3.UnitZ - rest * rest.Z, Vector3.UnitX);
        var faces = new Vector3(0, .25f, -1);
        faces = SafeNormal(faces - rest * Vector3.Dot(faces, rest), Vector3.UnitY);
        var over = FromTo(rest, first);
        (side, faces) = (Vector3.Transform(side, over), Vector3.Transform(faces, over));
        var want = pad - first * Vector3.Dot(pad, first);
        // (pressing straight along itself: there's no way for it to be rolled then)
        var roll = MathF.Atan2(Vector3.Dot(first, Vector3.Cross(faces, want)), Vector3.Dot(faces, want)) * Math.Clamp((want.Length() - .15f) / .35f, 0, 1);
        var rolled = Quaternion.CreateFromAxisAngle(first, most * MathF.Tanh(roll / most));
        (side, faces) = (Vector3.Transform(side, rolled), Vector3.Transform(faces, rolled));
        return (side, faces);
    }

    /// <summary>Where a finger's joints are, bent so (0 the knuckle to 3 the tip).</summary>
    internal static Vector3 RpFingerAt(RpHandForm hand, int finger, float a, float b, float c, float swing, int joint) {
        if(!hand.Three) { b = b + (c - b) * .42f; c = b; }
        var at = hand.Root[finger];
        if(joint > 0) at += RpWay(a, swing) * hand.Part[finger, 0];
        if(joint > 1) at += RpWay(b, swing) * hand.Part[finger, 1];
        if(joint > 2) at += RpWay(c, swing) * hand.Part[finger, 2];
        return at;
    }

    /// <summary>A finger bent to put its last part's pad at a spot: the bends (its two outer joints together, as they go) and how
    /// far off it still is.</summary>
    internal static (float A, float B, float C, float Swing, float Off) RpFingerTo(RpHandForm hand, int finger, Vector3 to) {
        var root = hand.Root[finger];
        (float, float, float, float, float) best = (0, 0, 0, 0, float.MaxValue);
        var swing = Math.Clamp(MathF.Atan2(to.Z - root.Z, MathF.Max(.05f, to.X - root.X)) * 180 / MathF.PI, -16, 16);
        for(var pass = 0; pass < 3; pass++) {
            var (a0, m0) = (best.Item1, best.Item2 - best.Item1);
            float step = pass == 0 ? 9 : pass == 1 ? 2.5f : .6f, span = pass == 0 ? 0 : step * 4;
            for(var a = pass == 0 ? -12f : a0 - span; a <= (pass == 0 ? 92f : a0 + span); a += step)
                for(var m = pass == 0 ? 4f : m0 - span; m <= (pass == 0 ? 105f : m0 + span); m += step) {
                    if(a < -15 || a > 95 || m < 2 || m > 108) continue;
                    float b = a + m, c = b + m * .55f;
                    // (the pad: a little back from the tip, on the palm's side)
                    var last = RpFingerAt(hand, finger, a, b, c, swing, 2);
                    var tip = RpFingerAt(hand, finger, a, b, c, swing, 3);
                    var way = SafeNormal(tip - last, Vector3.UnitX);
                    var pad = Vector3.Lerp(last, tip, .72f);
                    var off = Vector3.Distance(pad, to) + .0004f * MathF.Abs(m - a * .9f);
                    if(off < best.Item5) best = (a, b, c, swing, off);
                }
        }
        return best;
    }

    /// <summary>The thumb put so its pad's at a spot: its two parts' ways.</summary>
    internal static (Vector3 First, Vector3 Second, float Off) RpThumbTo(RpHandForm hand, Vector3 to, Vector3 press) {
        var root = hand.Root[0];
        float l1 = hand.Part[0, 0], l2 = hand.Part[0, 1] * .62f;
        var line = to - root;
        // (bent at its knuckle no further than one goes: 78 degrees)
        var d = Math.Clamp(line.Length(), MathF.Sqrt(l1 * l1 + l2 * l2 + 2 * l1 * l2 * .21f), l1 + l2 - .004f);
        var way = SafeNormal(line, hand.ThumbWay);
        // (its knuckle out away from what it presses on: a thumb bends toward its pad)
        var back = SafeNormal(-press - way * Vector3.Dot(-press, way), Vector3.UnitZ);
        var cos = Math.Clamp((l1 * l1 + d * d - l2 * l2) / (2 * l1 * d), -1, 1);
        var knee = root + way * (l1 * cos) + back * (l1 * MathF.Sqrt(MathF.Max(0, 1 - cos * cos)));
        var first = Vector3.Normalize(knee - root);
        var end = root + way * d;
        return (first, SafeNormal(end - knee, first), Vector3.Distance(end, to));
    }

    /// <summary>The way a thumb and the fingers across from it press on something: from the thumb.</summary>
    internal static readonly Vector3 RpPress = Vector3.Normalize(new Vector3(.86f, -.38f, 0));

    // (the way it goes through the fingertips as it's pulled out of a pack; how much further in than the index the others are)
    private static readonly Vector3 RpPluck = Vector3.Normalize(new Vector3(.574f, .819f, -1.2f));
    private static readonly Vector2 RpTuck = new(40, 30);

    /// <summary>How near a finger, bent so, comes to something straight from a to b (their middles).</summary>
    internal static float RpClear(RpHandForm hand, int finger, float a, float b, float c, float swing, Vector3 from, Vector3 to) {
        var least = float.MaxValue;
        for(var part = 0; part < 3; part++) {
            Vector3 one = RpFingerAt(hand, finger, a, b, c, swing, part), two = RpFingerAt(hand, finger, a, b, c, swing, part + 1);
            for(var k = 0; k <= 4; k++) {
                var at = Vector3.Lerp(one, two, k / 4f);
                var line = to - from;
                least = MathF.Min(least, Vector3.Distance(at, from + line * Math.Clamp(Vector3.Dot(at - from, line) / MathF.Max(line.LengthSquared(), 1e-6f), 0, 1)));
            }
        }
        return least;
    }

    /// <summary>A stem: between the thumb's pad and the index's and middle's; the others curled in by themselves.</summary>
    internal static RpGripped RpPinch(in RpHow how, RpHandForm hand, float radius) {
        var shape = new float[84];
        // (where a thumb and an index meet, for this hand: the reach of the thumb, before the index's knuckle)
        var thumbLong = hand.Part[0, 0] + hand.Part[0, 1];
        var index = hand.Root[1];
        var middle = hand.Root[2];
        var skin = RpHandForm.Skin;
        RpGripped? best = null;
        var least = float.MaxValue;
        var dart = how.Kind == RpHoldKind.Dart;
        var pluck = how.Pose == 8;                          // (pulled up out of a pack: the fingertips down round its end, the others tucked away)
        for(var kx = dart ? -4 : 0; kx < 6; kx++) for(var ky = 0; ky < 7; ky++) {
            var spot = new Vector3(index.X + .10f + .09f * kx, .34f + .09f * ky, index.Z * .55f);
            // (the way they press: the fingers from ahead and above, the thumb from behind)
            var press = RpPress;
            // (a stem stands up out of the hand; a cigarette held like a dart goes out past its back)
            var up = Vector3.Normalize(pluck ? RpPluck : dart ? new Vector3(.34f, -.62f, .70f) : new Vector3(.16f, .10f, 1));
            press = Vector3.Normalize(press - up * Vector3.Dot(press, up));
            // (a fingertip's thinner than the rest of it, an index's the thinnest: by a finger's thickness at its root they stopped short)
            float gap = radius + (dart ? .024f : skin * .86f), nearer = dart ? radius + .002f : gap, thumbs = dart ? radius + .034f : gap;
            var first = RpFingerTo(hand, 1, spot + press * nearer + up * (pluck ? .02f : .10f));
            var second = RpFingerTo(hand, 2, spot + press * gap - up * .12f);
            var thumb = RpThumbTo(hand, spot - press * thumbs + up * .02f, press);
            var stretch = Vector3.Distance(spot, hand.Root[0]) / thumbLong;
            var cost = first.Off * 3 + (pluck ? 0 : second.Off * 2) + thumb.Off * 4 + .12f * MathF.Abs(stretch - .84f) + .0009f * MathF.Abs(first.B - 72);
            if(cost >= least) continue;
            least = cost;
            shape = new float[84];
            RpSetThumb(shape, hand, thumb.First, thumb.Second, press);
            RpSetFinger(shape, hand, 1, first.A, first.B, first.C, first.Swing);
            RpSetFinger(shape, hand, 2, second.A, second.B, second.C, second.Swing);
            if(pluck) {
                RpSetFinger(shape, hand, 2, first.A + RpTuck.X, first.B + RpTuck.Y, first.C + RpTuck.Y, -1);
                RpSetFinger(shape, hand, 3, first.A + RpTuck.X * 1.4f, first.B + RpTuck.Y * 1.25f, first.C + RpTuck.Y * 1.3f, -2);
                RpSetFinger(shape, hand, 4, first.A + RpTuck.X * 1.6f, first.B + RpTuck.Y * 1.35f, first.C + RpTuck.Y * 1.4f, -5);
                best = new(how, shape, spot, up, RpAcross(up, Vector3.UnitZ, Vector3.UnitY));
                continue;
            }
            if(!dart && radius > .15f) {
                // (a small glass: beside the other two on it, as far round as they are)
                var third = RpFingerTo(hand, 3, spot + press * gap - up * .32f);
                RpSetFinger(shape, hand, 3, third.A, third.B, third.C, third.Swing);
                RpSetFinger(shape, hand, 4, third.A + 4, third.B + 14, third.C + 16, -5);
                best = new(how, shape, spot, up, RpAcross(up, Vector3.UnitY, Vector3.UnitX));
                continue;
            }
            // (the others: with them round a stem - easy and open off a cigarette)
            RpSetFinger(shape, hand, 3, dart ? second.A - 6 : MathF.Min(second.A + 9, 80), dart ? second.B - 20 : second.B + 16, dart ? second.C - 26 : second.C + 20, -2);
            RpSetFinger(shape, hand, 4, dart ? second.A - 14 : MathF.Min(second.A + 15, 84), dart ? second.B - 36 : second.B + 24, dart ? second.C - 46 : second.C + 30, -6);
            best = new(how, shape, spot, up, dart ? RpAcross(up, Vector3.UnitX, Vector3.UnitZ) : RpAcross(up, Vector3.UnitY, Vector3.UnitX));
        }
        return best!;
    }

    // A finger as it's drawn: the skin has one rigid part past its middle joint, whatever bones there are in it. So long and so deep to
    // its pad, of its first part and of the palm (measured on the game's hands: the same for every race; a thumb's by its own first part)
    private const float RpPadIndex = .80f, RpPadIndexDeep = .092f, RpPadThumb = .27f, RpPadThumbDeep = .108f, RpTipLong = 1.22f;   // (...a long nail's end)
    private const float RpBackRoll = -15;                   // (rolled on between them for a drag)
    private const float RpBackIn = .0120f;                  // (held nearer its middle than its end: at the lips the fingers were in the face)

    /// <summary>A cigarette the other way round, its lit end down past the other fingers: between the thumb's pad and the index's,
    /// the two right over each other, the other three a little raised off it.</summary>
    internal static RpGripped RpPads(in RpHow how, RpHandForm hand, float radius, float metre) {
        const float rad = MathF.PI / 180;
        float first = hand.Part[1, 0], thumbFirst = hand.Part[0, 0];
        // (a Lalafell's: shorter in the thumb, and stubbier past the middle joint)
        var stubby = Math.Clamp((.76f - thumbFirst) / .06f, 0, 1);
        float part = RpPadIndex + (.52f - RpPadIndex) * stubby, thumbDeep = RpPadThumbDeep + .02f * stubby;
        var least = float.MaxValue;
        (float A, float B, float Swing) index = default;
        (Vector3 First, Vector3 Second, float Off) thumb = default;
        Vector3 spot = default, press = default;
        void Try(float a, float b, float swing) {
            var way = RpWay(b, swing);
            var pad = RpWay(b + 90, 0);
            pad = SafeNormal(pad - way * Vector3.Dot(pad, way), Vector3.UnitY);
            var at = hand.Root[1] + RpWay(a, swing) * first + way * (first * part) + pad * (RpPadIndexDeep + radius);
            var finger = .0016f * MathF.Abs(a - 40) + .0016f * MathF.Abs(b - a - 48) + .003f * MathF.Abs(swing - 2);
            if(finger >= least) return;
            // (the thumb: its knuckle anywhere round the line to there - kept to how one bends, toward its pad and hardly to a side)
            var line = at + pad * (radius + thumbDeep) - hand.Root[0];
            float l1 = thumbFirst, l2 = thumbFirst * RpPadThumb, far = line.Length();
            var d = Math.Clamp(far, l1 - l2 * .3f, l1 + l2 - .002f);
            var along = SafeNormal(line, hand.ThumbWay);
            var cos = Math.Clamp((l1 * l1 + d * d - l2 * l2) / (2 * l1 * d), -1, 1);
            var one = SafeNormal(Vector3.UnitZ - along * along.Z, Vector3.UnitX);
            var two = Vector3.Cross(along, one);
            for(var round = 0; round < 16; round++) {
                var (sin, cosine) = MathF.SinCos(round * MathF.Tau / 16);
                var one1 = Vector3.Normalize(along * (l1 * cos) + (one * cosine + two * sin) * (l1 * MathF.Sqrt(1 - cos * cos)));
                var two2 = SafeNormal(along * d - one1 * l1, one1);
                var (_, facing) = RpThumbRoll(hand, ref one1, ref two2, -pad);
                float ahead = Vector3.Dot(two2, one1), toPad = Vector3.Dot(two2, facing), side = Vector3.Dot(two2, Vector3.Cross(one1, facing));
                var swung = MathF.Acos(Math.Clamp(Vector3.Dot(one1, hand.ThumbWay), -1, 1)) / rad;
                var faces = Vector3.Dot(Vector3.Transform(facing, FromTo(one1, two2)), -pad);
                var cost = finger + MathF.Abs(far - d) * 9 + .55f * (1 - faces) + .9f * MathF.Abs(side) + 1.2f * MathF.Max(0, -toPad - .12f) + .8f * MathF.Max(0, .70f - ahead) + .004f * MathF.Max(0, swung - 36);
                if(!(cost < least)) continue;
                (least, index, thumb, spot, press) = (cost, (a, b, swing), (one1, two2, 0), at, -pad);
            }
        }
        for(var swing = -4f; swing <= 12; swing += 4) for(var a = 0f; a <= 80; a += 5) for(var m = 8f; m <= 100; m += 6) Try(a, a + m, swing);
        for(var step = 2f; step > .4f; step *= .6f) {
            var (a0, b0, s0) = index;
            for(var i = -2; i <= 2; i++) for(var k = -2; k <= 2; k++) for(var s = -1; s <= 1; s++) Try(a0 + i * step, MathF.Max(b0 + k * step, a0 + i * step + 4), s0 + s * step);
        }
        var up = new Vector3(-.47f, .15f, -.87f);
        up = Vector3.Normalize(up - press * Vector3.Dot(up, press));
        var shape = new float[84];
        RpSetThumb(shape, hand, thumb.First, thumb.Second, press);
        RpSetFinger(shape, hand, 1, index.A, index.B, index.B, index.Swing);
        // (one a little further up than the next, no nail of theirs by it or its lit end - nor as it's rolled on for a drag)
        var drag = Vector3.Transform(up, Quaternion.CreateFromAxisAngle(press, RpBackRoll * rad));
        float Off(Vector3 p, Vector3 way) { var d = p - spot; return (d - way * Math.Clamp(Vector3.Dot(d, way), -.030f * metre, .050f * metre)).Length(); }
        for(var f = 2; f < 5; f++) {
            var swing = f == 2 ? -1 : f == 3 ? -2 : -5;
            float a = 0, b = 0;
            for(var more = 0; more < 12; more++) {
                a = index.A - 7 * (f - 1) - 2.5f * more;
                b = index.B - 9 - 11 * (f - 1) - 5 * more;
                var knuckle = hand.Root[f] + RpWay(a, swing) * hand.Part[f, 0];
                var way = RpWay(b, swing) * (hand.Part[f, 0] * RpTipLong);
                var gap = float.MaxValue;
                for(var k = 0; k <= 8; k++) {
                    var p = knuckle + way * (k / 8f);
                    gap = MathF.Min(gap, MathF.Min(Off(p, up), Off(p, drag)));
                }
                if(gap > radius + .185f) break;
            }
            RpSetFinger(shape, hand, f, a, b, b, swing);
        }
        return new(how, shape, spot - up * (RpBackIn * metre), up, RpAcross(up, Vector3.UnitX, Vector3.UnitZ)) { Press = press };
    }

    /// <summary>Something thin that stands up out of the fingertips: between the thumb's pad and the index's, right over each other, the middle beside that one,
    /// the other two easy. (With all four round it, a match, a rose, a glass's stem was had like the handle of a hammer.)</summary>
    private static RpGripped RpTips(in RpHow how, RpHandForm hand, float radius, float metre) {
        var pinch = RpPads(how, hand, radius, metre);
        var press = pinch.Press;
        // (a glass: its up as the arms that carry one have it)
        var up = Vector3.Normalize(new Vector3(.16f, .10f, 1));
        if(!how.Along) up = Vector3.Normalize(up - press * Vector3.Dot(up, press));
        var spot = pinch.At + pinch.Axis * (RpBackIn * metre);
        var shape = (float[])pinch.Shape!.Clone();
        var middle = RpFingerTo(hand, 2, spot + press * (radius + RpHandForm.Skin * .92f) - up * .17f);
        RpSetFinger(shape, hand, 2, middle.A, middle.B, middle.C, middle.Swing);
        // (the thumb against it as it stands now, not as it was between the two of them to begin with)
        if(how.Along) {
            // (as far up or down it as a thumb gets to it best)
            var thumb = RpThumbTo(hand, spot - press * (radius + RpHandForm.Skin * .55f), press);
            for(var k = -5; k <= 5; k++) if(RpThumbTo(hand, spot + up * (k * .06f) - press * (radius + RpHandForm.Skin * .55f), press) is var at && at.Off < thumb.Off - .002f) thumb = at;
            RpSetThumb(shape, hand, thumb.First, thumb.Second, press);
        }
        // (the others easy: with it a little round a glass's stem, opened off anything else)
        var open = how.Along ? .35f : 1;
        RpSetFinger(shape, hand, 3, middle.A - 6 * open, middle.B - 20 * open, middle.C - 26 * open, -3);
        RpSetFinger(shape, hand, 4, middle.A - 14 * open, middle.B - 38 * open, middle.C - 48 * open, -8);
        return pinch with { Shape = shape, At = spot, Axis = up, Side = RpAcross(up, Vector3.UnitY, Vector3.UnitX) };
    }
    /// <summary>Round a bar: in the palm where the grip tables have one its size, each finger closed on it part by part till its
    /// skin's on it, and the thumb round the other side as far as it goes (or along it).</summary>
    internal static RpGripped RpWrap(in RpHow how, RpHandForm hand, float radius) {
        const float rad = MathF.PI / 180;
        var p = GripPlaceAt(false, Math.Clamp(2 * radius / 2.11f, .03f, 4f));
        var axis = Vector3.Normalize(new Vector3(MathF.Sin(p[3] * rad), MathF.Sin(p[4] * rad), MathF.Cos(p[3] * rad) * MathF.Cos(p[4] * rad)));
        var at = new Vector3(p[0], p[1] + radius, 0);
        var cone = how.Cone;
        float Off(Vector3 v) { var d = v - at; var along = Vector3.Dot(d, axis); return (d - axis * along).Length() - MathF.Max(radius + cone * along, radius * .5f); }
        var shape = new float[84];
        var most = 0f;
        for(var f = 1; f < 5; f++) {
            var swing = f == 1 ? 1.5f : f == 4 ? -2.5f : 0;
            Span<float> bend = [-6, 0, 0];
            for(var part = 0; part < 3; part++) {
                var from = part == 0 ? -8f : bend[part - 1] + 3;
                var to = part == 0 ? 84f : bend[part - 1] + (part == 1 ? 104 : 62);
                var skin = RpHandForm.Skin * (part == 2 ? .84f : .94f);
                var angle = from;
                for(; angle < to; angle += 1.5f) {
                    // (this part's end and middle against the bar, those past it straight on)
                    float a = part == 0 ? angle : bend[0], b = part == 0 ? angle + 6 : part == 1 ? angle : bend[1], c = part == 2 ? angle : b + 4;
                    var near = RpFingerAt(hand, f, a, b, c, swing, part);
                    var far = RpFingerAt(hand, f, a, b, c, swing, part + 1);
                    var least = float.MaxValue;
                    for(var k = part == 2 ? 2 : 3; k <= 5; k++) least = MathF.Min(least, Off(Vector3.Lerp(near, far, k / 5f)));
                    if(least <= skin) break;
                }
                bend[part] = MathF.Min(angle, to);
            }
            // (a thin bar: a fist's fingers don't close on nothing)
            RpSetFinger(shape, hand, f, bend[0], bend[1], bend[2], swing);
            most = MathF.Max(most, bend[2]);
        }
        // the thumb: as far round as its pad reaches with neither part of it through the bar
        var root = hand.Root[0];
        var outAway = Vector3.Normalize(new Vector3(-1, 0, 0) - axis * Vector3.Dot(new Vector3(-1, 0, 0), axis));   // (the bar's side to the wrist)
        var front = Vector3.Normalize(Vector3.UnitY - axis * axis.Y - outAway * Vector3.Dot(Vector3.UnitY, outAway));  // (...its side away from the palm)
        var height = Vector3.Dot(root - at, axis);
        (Vector3 First, Vector3 Second, Vector3 Press) thumb = default;
        var best = float.MaxValue;
        for(var turn = -20; turn <= 200; turn += 6) for(var up = 0; up < 6; up++) {
            var (sin, cos) = MathF.SinCos(turn * rad);
            var way = outAway * cos + front * sin;
            var on = at + axis * (height + (up - 1) * .11f) + way * (radius + RpHandForm.Skin * .96f);
            var (first, second, off) = RpThumbTo(hand, on, -way);
            var knee = root + first * hand.Part[0, 0];
            var tip = knee + second * hand.Part[0, 1];
            var through = 0f;
            for(var k = 2; k <= 6; k++) {
                through += MathF.Max(0, RpHandForm.Skin * .80f - Off(Vector3.Lerp(root, knee, k / 6f)));
                through += MathF.Max(0, RpHandForm.Skin * .74f - Off(Vector3.Lerp(knee, tip, k / 6f)));
            }
            var bent = MathF.Acos(Math.Clamp(Vector3.Dot(first, second), -1, 1)) / rad;
            var swung = MathF.Acos(Math.Clamp(Vector3.Dot(first, hand.ThumbWay), -1, 1)) / rad;
            var along = how.Along ? 1.2f * (1 - Vector3.Dot(second, axis)) : 0;
            var cost = off * 6 + through * 13 + MathF.Max(0, bent - 55) * .02f + MathF.Max(0, swung - 48) * .012f + along + .0026f * MathF.Abs(turn - (how.Along ? 60 : 128)) + .02f * MathF.Abs(up - 1);
            if(cost >= best) continue;
            best = cost;
            thumb = (first, second, -way);
        }
        RpSetThumb(shape, hand, thumb.First, thumb.Second, thumb.Press);
        return new(how, shape, at, axis, RpAcross(axis, Vector3.UnitY, Vector3.UnitX));
    }

    // (a shaker, up from its bottom: how wide it is there - metres)
    private static readonly (float Up, float Wide)[] RpShakerWide = { (0, .0300f), (.150f, .0418f), (.170f, .0430f), (.180f, .0407f), (.190f, .0350f), (.200f, .0272f), (.210f, .0227f), (.245f, .0190f) };
    internal static float RpWideAt(float up) {
        for(var i = 1; i < RpShakerWide.Length; i++) if(up < RpShakerWide[i].Up) { var (a, b) = (RpShakerWide[i - 1], RpShakerWide[i]); return a.Wide + (b.Wide - a.Wide) * Math.Clamp((up - a.Up) / (b.Up - a.Up), 0, 1); }
        return RpShakerWide[^1].Wide;
    }
    /// <summary>How near two straight bits come to each other (looked at along the first).</summary>
    internal static float RpApart(Vector3 a, Vector3 b, Vector3 c, Vector3 d) {
        var least = float.MaxValue;
        for(var k = 0; k <= 5; k++) { var at = Vector3.Lerp(a, b, k / 5f); var line = d - c; least = MathF.Min(least, Vector3.Distance(at, c + line * Math.Clamp(Vector3.Dot(at - c, line) / MathF.Max(line.LengthSquared(), 1e-6f), 0, 1))); }
        return least;
    }

    private const float RpCradleUp = .112f, RpCradleSlant = 34;   // (how far up it the hand is; how far off straight across it lies in the palm, degrees)

    /// <summary>A shaker lying in the hand: across the palm at a slant, the fingers round it toward its bottom - each bent till its
    /// middle and its pad are on it - and the thumb beside the index, as easy as a thumb is, its pad on it as well.</summary>
    internal static RpGripped RpCradle(in RpHow how, RpHandForm hand, float metre, float spot) {
        const float rad = MathF.PI / 180;
        var p = GripPlaceAt(false, Math.Clamp(2 * how.Radius * metre / 2.11f, .03f, 4f));
        var (sin, cos) = MathF.SinCos(RpCradleSlant * rad);
        // (it widens toward its top: its side flat on the palm, its middle's that much further off up there)
        var axis = Vector3.Normalize(new Vector3(-sin, .078f, cos));
        var at = new Vector3(p[0], p[1] + RpWideAt(RpCradleUp) * metre, 0);
        float Up(Vector3 v) => RpCradleUp + Vector3.Dot(v - at, axis) / metre;
        float Off(Vector3 v) { var d = v - at; var along = Vector3.Dot(d, axis); return (d - axis * along).Length() - RpWideAt(RpCradleUp + along / metre) * metre; }
        const float skin = RpHandForm.Skin;
        var shape = new float[84];
        for(var f = 1; f < 5; f++) {
            var swing = 7f - 4 * f;
            (float A, float M) best = (0, 30);
            var least = float.MaxValue;
            for(var pass = 0; pass < 2; pass++) {
                var (a0, m0) = best;
                for(var a = pass == 0 ? -12f : a0 - 3; a <= (pass == 0 ? 72 : a0 + 3); a += pass == 0 ? 4 : 1) for(var m = pass == 0 ? 12f : m0 - 3; m <= (pass == 0 ? 80 : m0 + 3); m += pass == 0 ? 4 : 1) {
                    float b = a + m, c = b + m * .5f;
                    Vector3 one = RpFingerAt(hand, f, a, b, c, swing, 0), two = RpFingerAt(hand, f, a, b, c, swing, 1), three = RpFingerAt(hand, f, a, b, c, swing, 2), end = RpFingerAt(hand, f, a, b, c, swing, 3);
                    var through = 0f;
                    for(var k = 1; k <= 4; k++) through += MathF.Max(0, skin * 1.02f - Off(Vector3.Lerp(one, two, k / 4f))) + MathF.Max(0, skin * 1.02f - Off(Vector3.Lerp(two, three, k / 4f))) + MathF.Max(0, skin * .98f - Off(Vector3.Lerp(three, end, k / 4f)));
                    // (its bottom end's no place for a fingertip)
                    var cost = through * 9 + 2.2f * MathF.Abs(Off(Vector3.Lerp(three, end, .65f)) - skin * 1.02f) + 1.0f * MathF.Abs(Off(Vector3.Lerp(two, three, .5f)) - skin * 1.06f) + .0045f * MathF.Abs(m - 38) + MathF.Max(0, .012f - Up(end)) * 20;
                    if(cost < least) (least, best) = (cost, (a, m));
                }
            }
            RpSetFinger(shape, hand, f, best.A, best.A + best.M, best.A + best.M * 1.5f, swing);
        }
        var root = hand.Root[0];
        var outAway = RpAcross(axis, -Vector3.UnitX, -Vector3.UnitZ);
        var front = SafeNormal(Vector3.Cross(axis, outAway), Vector3.UnitY);
        if(front.Y < 0) front = -front;
        (Vector3 First, Vector3 Second, Vector3 Press) thumb = default;
        var fewest = float.MaxValue;
        var (nearA, nearB) = (hand.Root[1], hand.Root[1] + new Vector3(shape[12], shape[13], -shape[14]) * hand.Part[1, 0]);   // (the index's first part: not through it)
        // (under it, on its own side: past that is the other hand's thumb)
        for(var turn = -110; turn <= -38; turn += 4) for(var up = -.010f; up <= .070f; up += .008f) {
            var (s, c) = MathF.SinCos(turn * rad);
            var way = outAway * c + front * s;
            var on = at + axis * (up * metre) + way * (RpWideAt(RpCradleUp + up) * metre + skin * 1.50f);       // (a thumb's thicker than a finger)
            var (first, second, off) = RpThumbTo(hand, on, -way);
            var knee = root + first * hand.Part[0, 0];
            var tip = knee + second * hand.Part[0, 1];
            var through = 0f;
            for(var k = 2; k <= 6; k++) through += MathF.Max(0, skin * 1.0f - Off(Vector3.Lerp(root, knee, k / 6f))) + MathF.Max(0, skin * 1.38f - Off(Vector3.Lerp(knee, tip, k / 6f)));
            var bent = MathF.Acos(Math.Clamp(Vector3.Dot(first, second), -1, 1)) / rad;
            var swung = MathF.Acos(Math.Clamp(Vector3.Dot(first, hand.ThumbWay), -1, 1)) / rad;
            var cost = off * 6 + through * 13 + MathF.Max(0, MathF.Abs(bent - 24) - 8) * .016f + MathF.Max(0, bent - 46) * .05f + MathF.Max(0, swung - 14) * .010f + MathF.Max(0, .17f - RpApart(knee, tip, nearA, nearB)) * 5 + MathF.Max(0, Off(tip) - skin * 1.7f) * 2;
            if(cost >= fewest) continue;
            fewest = cost;
            thumb = (first, second, -way);
        }
        RpSetThumb(shape, hand, thumb.First, thumb.Second, thumb.Press);
        return new(how, shape, at + axis * ((spot - RpCradleUp) * metre), axis, RpAcross(axis, Vector3.UnitY, Vector3.UnitX));
    }

    /// <summary>A small thing cupped from its bottom end: the thumb's, the index's and the middle's pads round it just above
    /// the end, the ring's under it - standing out of the hand.</summary>
    internal static RpGripped RpCup(in RpHow how, RpHandForm hand, float radius, float spot) {
        RpGripped? best = null;
        var least = float.MaxValue;
        var axis = Vector3.Normalize(new Vector3(.34f, .92f, .18f));
        var ahead = RpAcross(axis, Vector3.UnitX, Vector3.UnitZ);
        var across = Vector3.Normalize(Vector3.UnitZ - axis * axis.Z - ahead * Vector3.Dot(Vector3.UnitZ, ahead));
        var gap = radius + RpHandForm.Skin * .84f;
        for(var kx = 0; kx < 7; kx++) for(var ky = 0; ky < 7; ky++) {
            // (its bottom end's middle)
            var end = new Vector3(hand.Root[1].X + .06f + .08f * kx, .26f + .08f * ky, hand.Root[1].Z * .42f);
            var held = end + axis * .13f;
            Vector3 one = Vector3.Normalize(ahead * .80f + across * .60f), two = Vector3.Normalize(ahead * .86f - across * .52f), from = Vector3.Normalize(-ahead + across * .10f);
            var index = RpFingerTo(hand, 1, held + one * gap);
            var middle = RpFingerTo(hand, 2, held + two * gap);
            var ring = RpFingerTo(hand, 3, end - axis * (RpHandForm.Skin * .95f) - across * .10f + ahead * .02f);
            var thumb = RpThumbTo(hand, held + from * gap, -from);
            var stretch = Vector3.Distance(held, hand.Root[0]) / (hand.Part[0, 0] + hand.Part[0, 1]);
            var cost = index.Off * 3 + middle.Off * 3 + ring.Off * 1.2f + thumb.Off * 4 + .15f * MathF.Abs(stretch - .84f);
            if(cost >= least) continue;
            least = cost;
            var shape = new float[84];
            RpSetThumb(shape, hand, thumb.First, thumb.Second, -from);
            RpSetFinger(shape, hand, 1, index.A, index.B, index.C, index.Swing);
            RpSetFinger(shape, hand, 2, middle.A, middle.B, middle.C, middle.Swing);
            RpSetFinger(shape, hand, 3, ring.A, ring.B, ring.C, ring.Swing);
            RpSetFinger(shape, hand, 4, MathF.Min(ring.A + 6, 84), ring.B + 10, ring.C + 14, -5);
            best = new(how, shape, end + axis * spot, axis, ahead);
        }
        return best!;
    }

    /// <summary>A box on the open hand.</summary>
    internal static RpGripped RpOnPalm(in RpHow how, RpHandForm hand, float spot) {
        var shape = new float[84];
        RpSetFinger(shape, hand, 1, 4, 11, 16, 5);
        RpSetFinger(shape, hand, 2, 3, 10, 15, 1);
        RpSetFinger(shape, hand, 3, 4, 12, 18, -3);
        RpSetFinger(shape, hand, 4, 6, 16, 23, -8);
        RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.55f, -.24f, .80f)), Vector3.Normalize(new Vector3(.76f, -.10f, .64f)), Vector3.Normalize(new Vector3(.2f, .85f, -.4f)));
        var axis = Vector3.UnitY;
        return new(how, shape, new Vector3(how.Radius > .05f ? 1.24f : 1.18f, (how.Radius > .05f ? .37f : .155f) + spot, .02f), axis, Vector3.UnitX);
    }

    /// <summary>A cigarette: between the index and the middle, just past their middle joints - the two opened just so far.</summary>
    internal static RpGripped RpBetween(in RpHow how, RpHandForm hand, float radius) {
        // (easy; raised - the fingers hooked over it; cupped - deep between them, the hand flat to the face)
        var (ia, ib, ic, ma, mb, mc, along) = how.Pose switch { 1 => (26f, 66f, 92f, 32f, 70f, 94f, .22f), 3 => (12f, 26f, 36f, 14f, 30f, 42f, -.30f),
            // (the easy and the raised hold as they're carried, and both of them for a drag: the two fingers straighter, it further out between them)
            4 => (7f, 13f, 18f, 9f, 17f, 23f, .80f), 9 => (22f, 50f, 68f, 28f, 60f, 80f, -.30f), 5 => (14f, 34f, 48f, 17f, 40f, 56f, .80f), 6 => (26f, 58f, 78f, 32f, 62f, 82f, .80f), _ => (14f, 34f, 48f, 17f, 40f, 56f, .34f) };
        var want = 2 * (RpHandForm.Skin * .80f) + 2 * radius;
        Vector3 On(int finger, float a, float b, float c, float swing) => along < 0 ?
            Vector3.Lerp(RpFingerAt(hand, finger, a, b, c, swing, 1), RpFingerAt(hand, finger, a, b, c, swing, 0), -along) :
            Vector3.Lerp(RpFingerAt(hand, finger, a, b, c, swing, 1), RpFingerAt(hand, finger, a, b, c, swing, hand.Three ? 2 : 3), hand.Three ? along : along * .55f);
        float lo = -10, hi = 16;
        for(var i = 0; i < 18; i++) {
            var mid = (lo + hi) / 2;
            if((On(1, ia, ib, ic, mid) - On(2, ma, mb, mc, -mid * .5f)).Length() < want) lo = mid; else hi = mid;
        }
        var swing = (lo + hi) / 2;
        Vector3 p1 = On(1, ia, ib, ic, swing), p2 = On(2, ma, mb, mc, -swing * .5f);
        var shape = new float[84];
        RpSetFinger(shape, hand, 1, ia, ib, ic, swing);
        RpSetFinger(shape, hand, 2, ma, mb, mc, -swing * .5f);
        var (ra, rb, rc, la, lb, lc) = how.Pose switch { 1 => (42f, 82f, 106f, 52f, 94f, 118f), 3 => (18f, 38f, 52f, 24f, 46f, 62f), 9 => (34f, 80f, 108f, 42f, 92f, 122f), 4 => (22f, 48f, 64f, 30f, 60f, 80f), _ => (30f, 74f, 100f, 36f, 84f, 112f) };
        RpSetFinger(shape, hand, 3, ra, rb, rc, -3);
        RpSetFinger(shape, hand, 4, la, lb, lc, -7);
        // (the thumb easy, beside the index - out under the chin, cupped)
        if(how.Pose == 3) RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.55f, .42f, .72f)), Vector3.Normalize(new Vector3(.72f, .46f, .52f)), Vector3.Normalize(new Vector3(.2f, .6f, -.75f)));
        else if(how.Pose == 9) RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.82f, .36f, .45f)), Vector3.Normalize(new Vector3(.95f, .28f, .14f)), Vector3.Normalize(new Vector3(.1f, .3f, -.95f)));
        else RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.72f, .30f, .62f)), Vector3.Normalize(new Vector3(.92f, .30f, .24f)), Vector3.Normalize(new Vector3(.1f, .3f, -.95f)));
        var fingers = SafeNormal(RpWay(along < 0 ? (ia + ma) / 2 : (ib + mb) / 2, 0), Vector3.UnitX);
        var gap = SafeNormal(p1 - p2, Vector3.UnitZ);
        // (its lit end out of the back of the hand, a little toward the fingertips)
        var axis = SafeNormal(Vector3.Cross(gap, fingers), -Vector3.UnitY);
        if(axis.Y > 0) axis = -axis;
        axis = Vector3.Normalize(axis + fingers * (how.Pose == 1 ? .30f : how.Pose is 3 or 9 ? .06f : .16f));
        return new(how, shape, (p1 + p2) / 2, axis, RpAcross(axis, Vector3.UnitX, Vector3.UnitZ));
    }

    /// <summary>A flat box stood in the hand: the thumb along one of its narrow sides, the four fingers down the other, its back to
    /// the palm.</summary>
    internal static RpGripped RpBox(in RpHow how, RpHandForm hand, float half) {
        RpGripped? best = null;
        var least = float.MaxValue;
        var up = Vector3.Normalize(new Vector3(.10f, .06f, 1));
        var press = Vector3.Normalize(RpPress - up * Vector3.Dot(RpPress, up));
        var deep = half * .42f;                             // (half as thick as it is)
        for(var kx = -2; kx < 6; kx++) for(var ky = 0; ky < 7; ky++) {
            var spot = new Vector3(hand.Root[1].X + .06f * kx, deep + .10f + .07f * ky, -.06f);
            Span<(float A, float B, float C, float Swing, float Off)> fingers = stackalloc (float, float, float, float, float)[5];
            var cost = 0f;
            for(var f = 1; f < 5; f++) {
                fingers[f] = RpFingerTo(hand, f, spot + press * (half + (f == 4 ? .080f : .045f)) + up * (.26f - .19f * (f - 1)));   // (a little finger lies flatter on it)
                cost += fingers[f].Off * (f < 3 ? 2.5f : 1.4f);
            }
            var thumb = RpThumbTo(hand, spot - press * (half + .050f) + up * .20f, press);
            cost += thumb.Off * 3.5f + .10f * MathF.Abs(fingers[1].B - 60) / 60;
            if(cost >= least) continue;
            least = cost;
            var shape = new float[84];
            RpSetThumb(shape, hand, thumb.First, thumb.Second, press);
            for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, fingers[f].A, fingers[f].B, fingers[f].C, fingers[f].Swing);
            best = new(how, shape, spot, up, press);
        }
        return best!;
    }

    /// <summary>A cigar cutter: the thumb through one ring, the index through the other, both the way the cigar goes - and closed.</summary>
    internal static RpGripped RpInRings(in RpHow how, RpHandForm hand, float metre) {
        const float open = .0510f, shut = .0384f;
        RpGripped? best = null;
        var least = float.MaxValue;
        for(var kx = 0; kx < 7; kx++) for(var ky = 0; ky < 7; ky++) for(var kz = 0; kz < 3; kz++) for(var turn = 0; turn < 6; turn++) for(var up = 0; up < 3; up++) {
            var mid = new Vector3(hand.Root[1].X * .72f + .11f * kx, .34f + .11f * ky, .02f + .12f * kz);
            var (s, c) = MathF.SinCos((-12 + 16 * turn) * MathF.PI / 180);
            var across = Vector3.Normalize(new Vector3(c, s * .9f - .1f, -.10f - .16f * up));   // (from the thumb to the finger)
            var finger = RpFingerTo(hand, 1, mid + across * (open * metre));
            var thumb = RpThumbTo(hand, mid - across * (open * metre), across);
            var way = SafeNormal(RpWay(finger.C, finger.Swing) + thumb.Second, Vector3.UnitY);
            way = RpAcross(across, way, Vector3.UnitY);
            var cost = finger.Off * 4 + thumb.Off * 5 + .55f * (1 - Vector3.Dot(RpWay(finger.C, finger.Swing), way)) + .55f * (1 - Vector3.Dot(thumb.Second, way)) + .002f * MathF.Abs(finger.A - 38) + .4f * MathF.Max(0, .45f - Vector3.Dot(thumb.First, hand.ThumbWay));
            if(cost >= least) continue;
            least = cost;
            float[] Shaped(float apart) {
                var f = RpFingerTo(hand, 1, mid + across * (apart * metre));
                var t = RpThumbTo(hand, mid - across * (apart * metre), across);
                var shape = new float[84];
                RpSetThumb(shape, hand, t.First, t.Second, across);
                RpSetFinger(shape, hand, 1, f.A, f.B, f.C, f.Swing);
                RpSetFinger(shape, hand, 2, f.A + 6, f.B + 14, f.C + 18, 0);
                RpSetFinger(shape, hand, 3, f.A + 14, f.B + 26, f.C + 34, -2);
                RpSetFinger(shape, hand, 4, f.A + 20, f.B + 34, f.C + 44, -5);
                return shape;
            }
            best = new(how, Shaped(open), mid, Vector3.Normalize(Vector3.Cross(across, way)), across) { Press = across, After = Shaped(shut) };
        }
        return best!;
    }

    /// <summary>A lighter: its flat side in the palm, the fingers round it, the thumb up on its wheel - and off it, down its side,
    /// once that's struck. Its long way's along the fingers, its hinge ahead.</summary>
    internal static RpGripped RpStrike(in RpHow how, RpHandForm hand, float metre) {
        var around = RpWrap(how with { Radius = .0098f, Kind = RpHoldKind.Wrap }, hand, .0098f * metre);
        var axis = Vector3.Normalize(new Vector3(.10f, .10f, 1));
        var ahead = RpAcross(axis, Vector3.UnitX, Vector3.UnitY);
        // (out along the fingers, hooked in them: deep in the palm the wheel's nearer the thumb's root than any thumb bends)
        var at = new Vector3(hand.Root[1].X + .10f, RpHandForm.Skin + .0066f * metre, .13f);
        var shape = (float[])around.Shape!.Clone();
        for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, 4 + 5 * f, 80 + 7 * f, 124 + 6 * f, f == 1 ? 2 : f == 4 ? -4 : 0);
        // (from where it's held, .0165 up: the wheel .0432 up and .0098 back)
        var wheel = at + axis * (.0300f * metre + RpHandForm.Skin * .62f) - ahead * (.0105f * metre);
        var press = Vector3.Normalize(-axis * .80f + ahead * .52f);
        var on = RpThumbTo(hand, wheel, press);
        RpSetThumb(shape, hand, on.First, on.Second, press);
        var after = (float[])shape.Clone();
        var down = at + axis * (.0120f * metre) - ahead * (.0186f * metre + RpHandForm.Skin * .80f) + Vector3.UnitY * (.006f * metre);
        var off = RpThumbTo(hand, down, ahead);
        RpSetThumb(after, hand, off.First, off.Second, ahead);
        return new(how, shape, at, axis, ahead) { After = after };
    }

    /// <summary>An open hand bent round a flame, the thumb up beside it.</summary>
    internal static RpGripped RpShield(in RpHow how, float metre) {
        var shape = new float[84];
        void Finger(int f, float a, float b, float c, float swing) {
            var (ss, cs) = MathF.SinCos(swing * MathF.PI / 180);
            var first = 2 + (f - 1) * 3;
            RpSetJoint(shape, first, RpWay(a, swing), new Vector3(-ss, 0, cs));
            RpSetJoint(shape, first + 1, RpWay(b, swing), new Vector3(-ss, 0, cs));
            RpSetJoint(shape, first + 2, RpWay(c, swing), new Vector3(-ss, 0, cs));
        }
        Finger(1, 24, 52, 70, 1);
        Finger(2, 26, 54, 72, 0);
        Finger(3, 28, 58, 76, -1);
        Finger(4, 32, 64, 84, -3);
        RpSetJoint(shape, 0, new Vector3(.62f, .30f, .66f), new Vector3(-.5f, -.2f, .6f));
        RpSetJoint(shape, 1, new Vector3(.80f, .40f, .40f), new Vector3(-.5f, -.2f, .6f));
        // (the flame: a little over four centimetres off the palm, by the middle of the fingers)
        return new(how, shape, new Vector3(1.16f, .13f + .043f * metre, .16f), Vector3.UnitZ, Vector3.UnitY);
    }

    /// <summary>The palm against a ball, the fingers spread round it as far as they go.</summary>
    private static RpGripped RpBallHand(in RpHow how, RpHandForm hand, float radius) {
        var shape = new float[84]; const float skin = RpHandForm.Skin;
        // (its middle: straight out from the palm, a little nearer the fingers)
        var knuckles = (hand.Root[1] + hand.Root[2] + hand.Root[3] + hand.Root[4]) / 4;
        var on = new Vector3(knuckles.X * .72f, knuckles.Y + .13f, knuckles.Z * .6f + hand.Root[1].Z * .12f);
        var at = on + Vector3.UnitY * radius;
        var round = radius + skin * .92f;
        for(var f = 1; f < 5; f++) {
            var swing = f switch { 1 => 11f, 2 => 3f, 3 => -5f, _ => -15f };
            // (each part bent till its end's on it - the ball's skin under the finger's)
            Span<float> bend = stackalloc float[3]; var from = hand.Root[f]; var before = -6f;
            for(var k = 0; k < 3; k++) {
                float best = before, least = float.MaxValue;
                for(var a = before - (k == 0 ? 8 : 2); a < before + 62; a += 1.5f) { var end = from + RpWay(a, swing) * hand.Part[f, k]; var off = MathF.Abs(Vector3.Distance(end, at) - round) + .0006f * MathF.Abs(a - before); if(off < least) (least, best) = (off, a); }
                bend[k] = best; from += RpWay(best, swing) * hand.Part[f, k]; before = best;
            }
            RpSetFinger(shape, hand, f, bend[0], bend[1], bend[2], swing);
        }
        // the thumb: out to its own side, its pad on it
        var way = Vector3.Normalize(new Vector3(.42f, 0, 1)); (Vector3 First, Vector3 Second, float Off) thumb = default; var near = float.MaxValue; Vector3 pads = Vector3.UnitY;
        for(var lift = -.75f; lift < .3f; lift += .05f) for(var out_ = .1f; out_ < 1.1f; out_ += .1f) {
            var d = Vector3.Normalize(new Vector3(out_, 0, 1) * MathF.Cos(lift) + Vector3.UnitY * MathF.Sin(lift)); var spot = at + d * (radius + skin); var got = RpThumbTo(hand, spot, -d); var cost = got.Off * 4 + MathF.Abs(out_ - .45f) * .1f;
            if(cost < near) (near, thumb, pads) = (cost, got, -d);
        }
        RpSetThumb(shape, hand, thumb.First, thumb.Second, pads);
        return new RpGripped(how, shape, at, Vector3.UnitX, Vector3.UnitZ);
    }

    /// <summary>One finger up, the ball on the end of it. The others in the palm, the thumb over them.</summary>
    private static RpGripped RpBallTip(in RpHow how, RpHandForm hand, float radius) {
        var shape = new float[84];
        RpSetFinger(shape, hand, 1, 3, 8, 10, 1);
        for(var f = 2; f < 5; f++) RpSetFinger(shape, hand, f, 66 + 5 * f, 150 + 4 * f, 190 + 4 * f, -2);
        var tip = RpFingerAt(hand, 1, 3, 8, 10, 1, 3); var last = RpFingerAt(hand, 1, 3, 8, 10, 1, 2); var up = Vector3.Normalize(tip - last);
        var knee = RpFingerAt(hand, 2, 76, 158, 198, -2, 1); var thumb = RpThumbTo(hand, knee + new Vector3(.02f, .16f, .02f), -Vector3.UnitY);
        RpSetThumb(shape, hand, thumb.First, thumb.Second, -Vector3.UnitY);
        return new RpGripped(how, shape, tip + up * (radius + .055f), up, RpAcross(up, Vector3.UnitZ, Vector3.UnitY));
    }
        /// <summary>A hand on it: three fingers round the grip, the thumb along the far side, the index straight beside it - never in at the trigger.</summary>
        private static RpGripped RpPistolHold(in RpHow how, RpHandForm hand, float metre) {
            const float rad = MathF.PI / 180, middle = -.0215f, height = -.0390f;   // (where on it, lying level, the middle of the hold is: ahead, up)
            float deep = .0262f * metre, wide = how.Radius * metre, round = wide * .92f;
            // (across the palm from the index's foot down to the heel of the hand, as one's held: what it points with goes on from the arm then)
            var tilt = GripPlaceAt(false, Math.Clamp(2 * wide / 2.11f, .03f, 4f));
            var axis = Vector3.Normalize(new Vector3(MathF.Sin(13 * rad), MathF.Sin(tilt[4] * rad), MathF.Cos(13 * rad)));
            var ahead = Vector3.Normalize(Vector3.UnitX - axis * axis.X);
            var away = Vector3.Normalize(Vector3.UnitY - axis * axis.Y - ahead * Vector3.Dot(Vector3.UnitY, ahead));
            var at = new Vector3(.86f, RpHandForm.Skin * 1.15f + wide, .07f);
            float Off(Vector3 v) {
                var d = v - at;
                float x = MathF.Abs(Vector3.Dot(d, ahead)) - deep + round, y = MathF.Abs(Vector3.Dot(d, away)) - wide + round;
                return new Vector2(MathF.Max(x, 0), MathF.Max(y, 0)).Length() + MathF.Min(MathF.Max(x, y), 0) - round;
            }
            // (a spot on it, as it lies level: so far ahead and up of its grip's middle, so far off its middle to that side)
            Vector3 On(float f, float u, float side) => at + (ahead * ((f - middle) * .95630f - (u - height) * .29237f) + axis * ((f - middle) * .29237f + (u - height) * .95630f)) * metre + away * side;
            var shape = new float[84];
            Span<float> bend = stackalloc float[3];
            for(var f = 2; f < 5; f++) {
                var swing = f == 4 ? -9f : -7f;
                for(var part = 0; part < 3; part++) {
                    var from = part == 0 ? -8f : bend[part - 1] + 3;
                    var to = part == 0 ? 80f : bend[part - 1] + (part == 1 ? 104 : 66);
                    var skin = RpHandForm.Skin * (part == 2 ? .84f : .94f);
                    var angle = from;
                    for(; angle < to; angle += 1.5f) {
                        float a = part == 0 ? angle : bend[0], b = part == 0 ? angle + 6 : part == 1 ? angle : bend[1], c = part == 2 ? angle : b + 4;
                        Vector3 near = RpFingerAt(hand, f, a, b, c, swing, part), far = RpFingerAt(hand, f, a, b, c, swing, part + 1);
                        var least = float.MaxValue;
                        for(var k = part == 2 ? 2 : 3; k <= 5; k++) least = MathF.Min(least, Off(Vector3.Lerp(near, far, k / 5f)));
                        if(least <= skin) break;
                    }
                    bend[part] = MathF.Min(angle, to);
                }
                RpSetFinger(shape, hand, f, bend[0], bend[1], bend[2], swing);
            }
            // (the index: straight on beside it, up at what's over the trigger's guard as far as one goes)
            float Up(Vector3 v) { var d = (v - at) / metre; return height + Vector3.Dot(d, axis) * .95630f - Vector3.Dot(d, ahead) * .29237f; }
            float Beside(Vector3 v) => -Vector3.Dot(v - at, away);
            float side = .0127f * metre + RpHandForm.Skin * .90f, raised = 0, bent = -12;
            for(; raised < 19 && Up(RpFingerAt(hand, 1, 1, 5, 8, raised, 3)) < -.0090f; raised += .5f) { }
            for(; bent < 14; bent += .5f) if(MathF.Min(Beside(RpFingerAt(hand, 1, bent + .5f, bent + 4.5f, bent + 7.5f, raised, 2)), Beside(RpFingerAt(hand, 1, bent + .5f, bent + 4.5f, bent + 7.5f, raised, 3))) < side) break;
            RpSetFinger(shape, hand, 1, bent, bent + 4, bent + 7, raised);
            // (the thumb: over behind it, under its lip, on along its far side)
            var over = On(-.0160f, -.0310f, .0142f * metre + RpHandForm.Skin * 1.02f);
            var first = SafeNormal(over - hand.Root[0], hand.ThumbWay);
            RpSetThumb(shape, hand, first, SafeNormal(On(.0120f, -.0240f, .0128f * metre + RpHandForm.Skin * .92f) - hand.Root[0] - first * hand.Part[0, 0], first), -away);
            return new(how, shape, at, axis, away);
        }
    private static RpGripped RpBookHand(in RpHow how, RpHandForm hand, float metre) {
        var shape = new float[84]; const float skin = RpHandForm.Skin; var half = how.Radius * metre; var knuckles = (hand.Root[1] + hand.Root[2] + hand.Root[3] + hand.Root[4]) / 4;
        if(how.Pose == 2) {
            // under it, up its back: the fingers spread behind, the thumb over its lower edge, in the fold
            for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, f switch { 1 => 3, 2 => 1, 3 => 2, _ => 5 }, 10 + f, 16 + f, f switch { 1 => 13, 2 => 4, 3 => -5, _ => -15 });
            var at = new Vector3(knuckles.X * .80f + how.OverY * metre, knuckles.Y + skin * 1.02f + how.OverX * metre, knuckles.Z + .02f);
            var thumb = RpThumbTo(hand, new Vector3(at.X - .008f * metre, at.Y + .0135f * metre + skin * .9f, at.Z + .10f), -Vector3.UnitY);
            RpSetThumb(shape, hand, thumb.First, thumb.Second, -Vector3.UnitY);
            return new RpGripped(how, shape, at, Vector3.UnitX, Vector3.UnitZ) { Press = -Vector3.UnitY };
        }
        if(how.Pose == 1) {
            // flat on the front of it
            for(var f = 1; f < 5; f++) RpSetFinger(shape, hand, f, 3, 8 + 2 * f, 14 + 3 * f, f switch { 1 => 8, 2 => 2, 3 => -3, _ => -9 });
            var thumb = RpThumbTo(hand, new Vector3(hand.Root[0].X + .42f, skin * .95f, hand.Root[0].Z + .42f), Vector3.UnitY);
            RpSetThumb(shape, hand, thumb.First, thumb.Second, Vector3.UnitY);
            return new RpGripped(how, shape, new Vector3(1.0f, knuckles.Y + skin * 1.02f + .11f + half, knuckles.Z - .05f), Vector3.UnitZ, Vector3.UnitY);
        } else {
            // hooked under its lower edge, the palm along the front of it
            var edge = float.MaxValue; for(var f = 1; f < 5; f++) edge = MathF.Min(edge, hand.Root[f].X + hand.Part[f, 0]); edge -= skin * 1.02f;
            var low = knuckles.Y + skin * 1.02f + .13f; var thick = 2 * half;
            for(var f = 1; f < 5; f++) {
                // (past the edge, across it, and up its other side if it's thin enough for that)
                var past = hand.Root[f].X + hand.Part[f, 0]; var a = f == 4 ? 4f : 2f; var over = hand.Part[f, 1] - thick - (low - hand.Root[f].Y); var b = MathF.Min(94, 80 + 20 * (past - edge)); var c = over > skin * .6f ? 168f : 98 + 40 * Math.Clamp(1 + over / .35f, 0, 1);
                RpSetFinger(shape, hand, f, a, b, c, f switch { 1 => 3, 2 => 1, 3 => -1, _ => -4 });
            }
            var thumb = RpThumbTo(hand, new Vector3(hand.Root[0].X + .46f, skin * .95f + .02f, hand.Root[0].Z + .34f), Vector3.UnitY);
            RpSetThumb(shape, hand, thumb.First, thumb.Second, Vector3.UnitY);
            return new RpGripped(how, shape, new Vector3(edge - how.Cone * metre, low + half, knuckles.Z), Vector3.UnitZ, Vector3.UnitY);
        }
    }
    private static RpGripped RpClutched(in RpHow how, RpHandForm hand, float metre) {
        // (how.Radius: half how thick, OverX: half how high)
        float thick = how.Radius * metre, half = how.OverX * metre, bottom = hand.Root[2].X + hand.Part[2, 0] * .92f, y = .20f + thick;
        var shape = new float[84];
        for(var f = 1; f < 5; f++) {
            // (each bent where the edge is for it)
            var reach = Math.Clamp((bottom - hand.Root[f].X) / MathF.Max(hand.Part[f, 0], .05f), -.2f, 1);
            var a = f == 4 ? 16 : f == 1 ? 3 : 4;
            RpSetFinger(shape, hand, f, a + 26 * (1 - reach), 82, 122, f == 1 ? 3 : f == 4 ? -5 : 0);
        }
        // (its thumb along the back of it with the rest: there's no way round its edge from there)
        RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.80f, -.16f, .58f)), Vector3.Normalize(new Vector3(.95f, .06f, .30f)), Vector3.Normalize(new Vector3(.1f, .95f, -.2f)));
        return new(how, shape, new Vector3(bottom - .10f - half, y, .02f), -Vector3.UnitX, Vector3.UnitZ);
    }
    private static RpGripped RpFanHold(in RpHow how, RpHandForm hand, float metre) {
        const float rad = MathF.PI / 180;
        var shape = new float[84];
        float a = 7, b = 15, c = 22;
        RpSetFinger(shape, hand, 1, a - 2, b - 2, c - 2, 3);
        RpSetFinger(shape, hand, 2, a, b, c, 0);
        RpSetFinger(shape, hand, 3, a + 3, b + 5, c + 7, -2);
        RpSetFinger(shape, hand, 4, a + 7, b + 12, c + 16, -5);
        var on = (RpFingerAt(hand, 1, a - 2, b - 2, c - 2, 3, 1) + RpFingerAt(hand, 2, a, b, c, 0, 1)) / 2;
        var away = new Vector3(-MathF.Sin(b * rad), MathF.Cos(b * rad), 0);                       // (off the fingers, to the thumb)
        var axis = Vector3.Normalize(new Vector3(MathF.Cos(b * rad), MathF.Sin(b * rad), 0) * .46f + Vector3.UnitZ * .89f);
        var at = on + away * (RpHandForm.Skin * .98f + how.Radius * metre) + new Vector3(MathF.Cos(b * rad), MathF.Sin(b * rad), 0) * .10f + axis * .05f;
        var thumb = RpThumbTo(hand, at + away * (how.Radius * metre + RpHandForm.Skin * .90f) + axis * .10f, -away);
        RpSetThumb(shape, hand, thumb.First, thumb.Second, -away);
        return new RpGripped(how, shape, at, axis, Vector3.Normalize(Vector3.Cross(axis, away))) { Press = -away };
    }
    private static RpGripped RpFromTop(in RpHow how, RpHandForm hand, float radius, float metre) {
        const float rad = MathF.PI / 180;
        var tilt = (how.Pose == 2 ? RpTopHangs : RpTopAhead) * rad;
        var (s, c) = MathF.SinCos(tilt);
        // (its up; the fingers' side of it, the thumb's side)
        Vector3 up = new(-c, -s, 0), out_ = new(s, -c, 0), aside = Vector3.UnitZ;
        var skin = RpHandForm.Skin * .80f;
        var around = radius + skin;
        var middle = (hand.Root[2] + hand.Root[3]) / 2;
        var under = MathF.Min(TopHoldUnder * metre, .3f);
        var spread = Math.Clamp(.36f / around, .30f, 1.12f);
        RpGripped? best = null;
        var least = float.MaxValue;
        Vector3 Way(float round) => out_ * MathF.Cos(round) + aside * MathF.Sin(round);
        void Try(float down, float back, float over, float turn) {
            var at = middle - up * down - out_ * back + aside * over;
            var thumbs = Way(MathF.PI - turn - .62f);
            var thumb = RpThumbTo(hand, at + thumbs * (radius + .096f) + up * .06f, -thumbs);
            var cost = thumb.Off * 5 + .05f * MathF.Abs(over - .06f) + .04f * down + .03f * MathF.Abs(turn);
            if(cost >= least) return;
            Span<(float A, float B, float C, float Swing, float Off)> f = stackalloc (float, float, float, float, float)[5];
            for(var i = 1; i < 5; i++) {
                var round = spread * (i switch { 1 => .92f, 2 => .24f, 3 => -.42f, _ => -1.08f }) + turn;
                f[i] = RpFingerTo(hand, i, at + Way(round) * around + up * (i == 4 ? .06f : i == 1 ? .02f : 0));
                cost += f[i].Off * (i == 4 ? 1.2f : 2.6f) + .0007f * MathF.Max(0, 14 - (f[i].B - f[i].A)) + .0006f * MathF.Max(0, -f[i].A) * 4;
                // (nowhere through it, and the hand off its rim)
                for(var k = 1; k <= 2; k++) {
                    var joint = RpFingerAt(hand, i, f[i].A, f[i].B, f[i].C, f[i].Swing, k) - at;
                    var high = Vector3.Dot(joint, up);
                    var wide = (joint - up * high).Length();
                    if(high < under + .05f) cost += 1.5f * MathF.Max(0, around - .012f - wide);
                    else if(wide < radius) cost += 1.5f * MathF.Max(0, under + .10f - high);
                }
                if(cost >= least) return;
            }
            // (the palm itself, over it)
            var low = Vector3.Dot(new Vector3(.62f, .16f, 0) - at, up);
            cost += 2.5f * MathF.Max(0, under + .04f - low);
            if(cost >= least) return;
            least = cost;
            var shape = new float[84];
            RpSetThumb(shape, hand, thumb.First, thumb.Second, -thumbs);
            for(var i = 1; i < 5; i++) RpSetFinger(shape, hand, i, f[i].A, f[i].B, f[i].C, f[i].Swing);
            best = new RpGripped(default, shape, at, up, out_);
        }
        for(var down = .35f; down < 1.5f; down += .115f) for(var back = -.35f; back < 1.0f; back += .15f) for(var over = -.10f; over < .30f; over += .13f) for(var turn = -.3f; turn < .31f; turn += .3f) Try(down, back, over, turn);
        var near = best!;
        for(var step = .055f; step > .008f; step *= .5f) for(var round = 0; round < 3; round++) {
            var from = near.At - middle;
            float d0 = -Vector3.Dot(from, up), b0 = -Vector3.Dot(from, out_), o0 = from.Z;
            foreach(var (d, b, o) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) }) foreach(var turn in new[] { 0f, .15f, -.15f }) Try(d0 + d * step, b0 + b * step, o0 + o * step, turn);
            near = best!;
        }
        // (from there down to where it's held else: that's the spot all the rest goes by)
        return best! with { How = how, At = best!.At - best!.Axis * (how.Above * metre) };
    }
}
