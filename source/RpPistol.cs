using System;
using System.Numerics;
using SlappyProps;

namespace SlappyProps {
    // A pistol to stand there with: one still piece, held a few ways.
    public sealed partial class PropScene {
        /// <summary>How one's held: where the hand's middle is (off the shoulder, arm lengths, x to its own side), which way it points, which way its top looks.</summary>
        internal static readonly (Vector3 At, Vector3 Ahead, Vector3 Top)[] PistolPoses = {
            (new(.20f, -1.08f, .10f), new(.06f, -.93f, .36f), new(0, .36f, .93f)),
            (new(.36f, .17f, .48f), new(.12f, .95f, .25f), new(-.10f, .25f, -.95f)),
            (new(-.26f, -.08f, .58f), new(-.55f, .80f, .25f), new(.35f, .35f, -.86f)),
            (new(0, -.08f, 1.10f), new(.02f, .05f, 1), new(.10f, 1, -.05f)),
        };
        /// <summary>...as a turn (the chest's frame; s: 1 for a left hand). Level, it's its grip that leans: so much.</summary>
        internal static Quaternion PistolTurn(int pose, float s) {
            var (_, ahead, top) = PistolPoses[Math.Clamp(pose, 0, PistolPoses.Length - 1)];
            static Quaternion Axes(Vector3 z, Vector3 y) { z = Vector3.Normalize(z); y = Vector3.Normalize(y - z * Vector3.Dot(y, z)); var x = Vector3.Cross(y, z); return Quaternion.CreateFromRotationMatrix(new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)); }
            return Quaternion.Normalize(Axes(new(ahead.X * s, ahead.Y, ahead.Z), new(top.X * s, top.Y, top.Z)) * Quaternion.Inverse(Axes(PistolAhead, PistolTop)));
        }
        internal static readonly Vector3 PistolAhead = new(0, -.95630f, .29237f), PistolTop = new(0, .29237f, .95630f);
    }
}

namespace GrabbySlappy {
    // (the fingers: RpGrip.cs)
    internal static partial class GripWork {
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
    }

    internal sealed partial class HeldThings {
        // ---- what it's called, its colours as they go together
        internal static readonly string[] RpPistolPoses = { "Down", "Up", "At the chest", "Ahead" };
        internal static readonly string[] RpPistolPoseTips = { "By your side.", "By your shoulder, pointing up.", "Held in front of you, pointing up.", "Arm out in front of you." };
        internal static readonly string[] RpPistolDyes = { "Top", "Bottom", "Small parts", "Glitter" };
        internal static readonly (string Name, string Dyes)[] RpPistolSets = {
            ("Pink top, black bottom", "f0559f1c1b20f0559fffd9ec"), ("Black top, pink bottom", "1f1e24f58ab9f0559f6a6974"), ("Black", "1f1e242624291514174a4954"), ("Baby pink", "f7b3cffbd3e2f3f0f2ffffff"),
            ("Lilac", "a98be0cdbbe82a2436efe6ff"), ("Mint", "7fd1b9c9ece02b3a36f2fffb"), ("Baby blue", "7db4eac7dff62a3340f0f8ff"), ("Red", "b3122a202024151417ff8a94"),
            ("White and gold", "f4f0e9f7f4eed9a441e9c86f"), ("Gold", "d9a4412a2420151417ffe7a3"), ("Silver", "b9bcc4303138151417ffffff"),
        };
    }
}
