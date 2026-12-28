using System;
using System.Numerics;
using Ape.Posing;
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
            var grip = new RoundedBar(at, ahead, away, new(deep, wide), round);
            // (a spot on it, as it lies level: so far ahead and up of its grip's middle, so far off its middle to that side)
            Vector3 On(float f, float u, float side) => at + (ahead * ((f - middle) * .95630f - (u - height) * .29237f) + axis * ((f - middle) * .29237f + (u - height) * .95630f)) * metre + away * side;
            var shape = new float[84];
            const float skin = RpHandForm.Skin;
            for(var f = 2; f < 5; f++) RpSetFinger(shape, hand, f, HandShapes.Wrap(hand[f], f == 4 ? -9f : -7f, new(-8, 3, 3), new(80, 104, 66), skin * new Vector3(.94f, .94f, .84f), Matrix4x4.Identity, grip));
            // (the index: straight on beside it, up at what's over the trigger's guard as far as one goes)
            var up = axis * .95630f - ahead * .29237f;
            RpSetFinger(shape, hand, 1, HandShapes.Beside(hand[1], new(0, 4, 7), new(up, (height + .0090f) * metre - Vector3.Dot(at, up)), 19, new(-away, Vector3.Dot(at, away) - .0127f * metre - skin * .90f), -12, 14));
            // (the thumb: over behind it, under its lip, on along its far side)
            RpSetThumb(shape, HandShapes.ThumbThrough(hand[0], On(-.0160f, -.0310f, .0142f * metre + skin * 1.02f), On(.0120f, -.0240f, .0128f * metre + skin * .92f), -away));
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
