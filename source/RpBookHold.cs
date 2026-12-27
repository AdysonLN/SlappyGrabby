using System;
using System.Collections.Generic;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// A book in a hand: hooked under its spine, flat against the chest, open on the fingers with the thumb in the fold. A bottle of bubbles. What they're
// called, their colours. (How the arms go: RpBooks.cs.)
// (the fingers: RpGrip.cs)
internal static partial class GripWork {
    internal static RpHow RpBookHow(Prop p) { var b = p.Rig.Book; return new(RpHoldKind.Book, b[2] / 2 + b[3], true, Pose: p.Pose, OverX: b[3], OverY: p.Rig.Anchor.Z, Cone: b[0] / 2 + b[5]); }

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
}

internal sealed partial class PropHands {
    private static class Reading {
        /// <summary>What the hand's on is this far off the spot the book's held by: the middle of it, as it doesn't matter which hand that is then.</summary>
        internal static Vector3 RpBookOff(Prop p) { var b = p.Rig.Book; return b.Length != 6 || p.Pose == 2 ? Vector3.Zero : new Vector3(0, -b[0] / 2, b[1] / 2 + b[5] - p.Rig.Anchor.Z); }

        /// <summary>How much further ahead a hand with a book against the chest is to be, for that to lie on it - a flat one, a full one (arm lengths).</summary>
        internal static float RpBookClose(Prop p, in RpArmView arm, float scale, Vector3 wrist, RpGripped hold, BodyRoom? room) {
            if(room == null) return 0;
            float y = arm.MidShoulder.Y + wrist.Y * arm.Length, tall = p.Rig.Book[1] / 2 * p.Size / scale;
            var front = room.Ahead(y - tall, y + tall, 1);
            if(front <= 0) return 0;
            var inner = arm.MidShoulder.Z + wrist.Z * arm.Length - hold.At.Y * arm.HandLength - RpBookHow(p).Radius * p.Size / scale;   // (its near side, off the middle of them)
            return Math.Clamp((front + .006f - inner) / arm.Length, -.12f, .30f);
        }

        /// <summary>A book on its way down onto something: the hand has it as it had it, whichever way that lies.</summary>
        internal static void RpBookDown(RpArm arm, RpItem item, in SlappyProps.Pose lies, float scale, float outward) {
            var p = item.P;
            var (frame, shoulder, had) = (arm.FrameWorld, arm.ShoulderWorld, arm.Over.InHand);
            var back = Quaternion.Inverse(frame);
            var toTable = HandPlace.Arm / (arm.Length * scale);
            Vector3 Own(Vector3 way) => PlacedHands.OwnSide(Vector3.Transform(way, back), outward);
            Vector3 World(Vector3 way) => Vector3.Transform(PlacedHands.OwnSide(way, outward), frame);
            var turn = Quaternion.Normalize(lies.Turn * Quaternion.Inverse(had.Turn));
            var wrist = Own(lies.At - Vector3.Transform(had.At, turn) - shoulder) * toTable;
            // (no further than an arm goes: let go of from there)
            if(wrist.Length() > .97f * HandPlace.Arm) wrist *= .97f * HandPlace.Arm / wrist.Length();
            var (f, n) = (Own(Vector3.Transform(Vector3.UnitZ, turn)), Own(Vector3.Transform(Vector3.UnitY, turn)));
            if(!arm.Brought) arm.Over.Sets(HandPlace.Shoulder + wrist, f, n);
            arm.Brought = true;
            var (w, hand, own) = arm.Over.There(HandPlace.Shoulder + wrist, f, n, p.Away, lastDt, outward, had);
            (wrist, f, n) = ((w - HandPlace.Shoulder) / toTable, hand.Fingers, hand.Palm);
            (arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (shoulder + World(wrist), World(f), World(n));
            var there = RpFrame(arm.FingersWorld, arm.PalmWorld);
            arm.GripWorld = arm.WristWorld + Vector3.Transform(own.At, there);
            p.Grip = new SlappyProps.Pose(arm.GripWorld, Quaternion.Normalize(there * own.Turn));
            arm.HeldTurn = p.Grip.Turn;
            arm.Carried = new PlacedPose(Vector3.Transform(PlacedHands.OwnSide(arm.Over.Elbow, outward), arm.Heading), arm.Over.Collar, Vector3.Zero);
            arm.Placed.Arm.Reset();
            arm.Placed.Solved = false;
            (arm.WristOwn, arm.Fingers, arm.Palm) = (PlacedHands.OwnSide(wrist, outward) / (arm.Length * scale), PlacedHands.OwnSide(f, outward), PlacedHands.OwnSide(n, outward));
            arm.ShapeNow = RpShapeNow(arm, arm.Hold!, 0, p.HoldOpen);
        }
    }
}

internal sealed partial class HeldThings {
    // ---- what they're called, their colours

    internal static readonly string[] RpBookPoses = { "At your side", "Against your chest", "Open" }, RpSoapPoses = { "In your hand", "At your side" };
    private static readonly string[] RpBookTips = { "Shut, held by its spine.", "Shut, held close.", "On your hand, your thumb in the fold." }, RpSoapTips = { "In front of you.", "Hanging down." };
    internal static readonly string[] RpBookDyes = { "Cover", "Lettering", "Inside and ribbon", "Page edges" }, RpSoapDyes = { "Bottle", "Lid and wand", "Label", "Lettering" };
    internal static readonly (string Name, string Dyes)[] RpNovelSets = {
        ("Night blue", "23395bd9a441a8322fefe2c4"), ("Red", "8f1f27e3c07a1f3a5fefe2c4"), ("Forest", "1f4634d9b45f7a2f2aefe2c4"), ("Black and gold", "17181cd9a4413a3a40d9a441"), ("Pink", "e78aabfbf1f4a8436bf7dfe7"), ("Lilac", "8d74c4f1e9fb4a3680e6dcf5"), ("Cream", "e9dfc88a4a2f8a4a2fefe2c4"), ("Mint", "8fd0bdf4fbf82f6d5ce2f3ec"),
    };
    internal static readonly (string Name, string Dyes)[] RpTomeSets = {
        ("Leather", "4a2a1ac79a4a6d1f22d9c08c"), ("Black", "191719b8bcc45a1420cfc3a2"), ("Moss", "33422cc79a4a5a2c1ad9c08c"), ("Night", "1c2440b8bcc44a2f7ad5cba8"), ("Blood", "5a1218c79a4a191719d9c08c"), ("Bone", "cdbf9f6b4a2a6b1f22cdbf9f"), ("Violet", "3f2457d9b45f191719dccfae"),
    };
    internal static readonly (string Name, string Dyes)[] RpLettersSets = {
        ("Rose", "c65b7cfbf1ee8c2f55f3e9d8"), ("Snow", "e9edf27a9bc47a9bc4f3f3f0"), ("Winter blue", "4f7fb0f4f8fc23395bf3e9d8"), ("Red", "b3242cf7e9df6d1218f3e9d8"), ("Lilac", "a98be0faf5ff4a3680f3e9d8"), ("Black", "1c1b20f0719ff0719ff3e9d8"), ("Peach", "f0a884fff5ecb2523af7ecdc"),
    };
    internal static readonly (string Name, string Dyes)[] RpSoapSets = {
        ("Blue and pink", "7fc4e6f27ea6ffffff2a6f9e"), ("Pink", "f7a8c4ffffffffffffd6447a"), ("Lemon", "f7dd6af08a3cffffffd2691e"), ("Mint", "8fdcc0ffffffffffff2f7d63"), ("Lilac", "b79aeaf7dd6affffff5a3fa0"), ("Green", "7ccf6ae23b4effffff2f7a2a"), ("Black", "1c1d22f0719f1c1d22f0719f"),
    };
    // (a lollipop: one plain colour, and its stick)
    internal static readonly string[] RpLollyDyes = { "Lollipop", "Stick" };
    internal static readonly (string Name, string Dyes)[] RpLollySets = {
        ("Pink", "f266a6f4f1eaf266a6f4f1ea"), ("Cherry", "d3202ff4f1ead3202ff4f1ea"), ("Orange", "f58a1ff4f1eaf58a1ff4f1ea"), ("Lemon", "f6d63bf4f1eaf6d63bf4f1ea"), ("Apple", "7cc93cf4f1ea7cc93cf4f1ea"), ("Blueberry", "3f7fd9f4f1ea3f7fd9f4f1ea"), ("Grape", "8a4fc4f4f1ea8a4fc4f4f1ea"), ("Cola", "5a2f1cf4f1ea5a2f1cf4f1ea"), ("Milk", "f7efe2f4f1eaf7efe2f4f1ea"),
    };
    /// <summary>A book's words, the bubbles', a lollipop's. Null: nothing of theirs.</summary>
    internal static (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets)? RpShelfWords(string type) => type switch {
        "rp_bubbles" => (RpSoapPoses, RpSoapTips, RpSoapDyes, RpSoapSets), "rp_lolly" => ([], [], RpLollyDyes, RpLollySets), _ => null,
    };
}
