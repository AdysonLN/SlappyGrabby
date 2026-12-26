using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using SlappyProps;

namespace GrabbySlappy;

// A dumbbell, a fan, a towel in a hand: the arm as the scene has it (RpGym.cs), the fingers round each, the fan's tassel, what the towel's on. The
// cloth itself: RpTowel.cs.
// (the fingers round a fan: RpGrip.cs)
internal static partial class GripWork {
    /// <summary>A fan open: its foot in the fingers, them straight up behind it, the thumb along its front.</summary>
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
}

internal sealed partial class PropHands {
    // ---- the hand

    /// <summary>The hand of what the scene has a whole arm for: that arm, the prop as the hand has it then.</summary>
    private void RpGymHand(RpArm arm, RpItem item, ArmAt at, float scale, float outward) {
        var p = item.P;
        var type = RpHoldType(p);
        var own = arm.HandLength * scale;
        if(!arm.Gym || arm.Type != type || arm.Hold == null || arm.HoldFor != (p.Size, scale, arm.Form) || MathF.Abs(arm.HoldPalm - arm.HandLength) > .01f * arm.HandLength) {
            if(grips.WhenReady(RpHowOf(p), arm.Form!, own, p.Size, p.Rig.Anchor.Z) is not { } next) return;
            // (a bag, from how else it was held: over to this. Anything else goes with the hand)
            if(item.Shown && p.Rig.Kind == "purse" && arm.Weight > .2f && arm.Hold != null && (!arm.Gym || arm.Type != type)) item.Way.Start();
            (arm.Hold, arm.HoldFor, arm.HoldPalm) = (next, (p.Size, scale, arm.Form), arm.HandLength);
        }
        var hold = arm.Hold!;
        (arm.Type, arm.Second, arm.Brought, arm.WasBusy, arm.WasAway, arm.NaturalPalm, arm.Gym, item.Idle) = (type, false, false, false, 0, Vector3.Zero, true, 1);
        arm.Off *= MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 6);
        // (hanging down: some of the game's own swing in it, less with something heavy. Out far enough to be beside them)
        var wrist = at.Wrist;
        if(p.Rig.Kind == "ball" && p.Pose == 0 && !p.Busy && p.Wind <= 0) wrist += Vector3.UnitX * things.BallClear(p, arm.View);
        if(p.Pose == 0 && p.Rig.Kind is "dumbbell" or "towel" or "book" || p.Pose == 1 && p.Rig.Kind is "bubbles" or "dart") {
            var low = SmoothStep(Math.Clamp((-wrist.Y - .58f) / .34f, 0, 1));
            var sway = arm.Sway * (p.Rig.Kind == "dumbbell" ? .28f : .42f) * low;
            // (over to the side in a moment: it isn't pushed there)
            var beside = RpGymClear(p, arm.View, scale, outward, wrist) * low;
            arm.Beside = arm.Weight <= 0 ? beside : arm.Beside + (beside - arm.Beside) * (1 - MathF.Exp(-9 * Math.Clamp(lastDt, 0, .1f)));
            wrist += sway + Vector3.UnitX * arm.Beside;
            if(wrist.Length() > .985f) wrist = Vector3.Normalize(wrist) * .985f;
        }
        if(p.Rig.Kind == "book") {
            // (against the chest: as far off as theirs is, whoever has it)
            var close = p.Pose == 1 ? Reading.RpBookClose(p, arm.View, scale, wrist, hold, RpRoomFor((nint)p.Owner)) : 0;
            arm.Ahead = arm.Weight <= 0 ? close : arm.Ahead + (close - arm.Ahead) * (1 - MathF.Exp(-9 * Math.Clamp(lastDt, 0, .1f)));
            wrist += Vector3.UnitZ * arm.Ahead;
            if(wrist.Length() > .985f) wrist = Vector3.Normalize(wrist) * .985f;
        }
        var edit = RpEditOf(item);
        wrist += PlacedHands.OwnSide(edit.Move, outward);
        if(wrist != at.Wrist) at = at.To(wrist);
        var (f, n) = (at.Fingers, at.Palm);
        if(edit.Turn != Quaternion.Identity) { var by = PlacedHands.OwnSide(edit.Turn, outward); (f, n) = (Vector3.Transform(f, by), Vector3.Transform(n, by)); }
        arm.WristOwn = PlacedHands.OwnSide(at.Wrist, outward);
        (arm.Fingers, arm.Palm) = (PlacedHands.OwnSide(f, outward), PlacedHands.OwnSide(n, outward));
        // (what the hand's in now, all of it by that)
        var frame = arm.FrameWorld;
        (f, n) = (PlacedHands.OwnSide(arm.Fingers, outward), PlacedHands.OwnSide(arm.Palm, outward));
        var t = Vector3.Cross(n, f);
        Vector3 World(Vector3 hand) => Vector3.Transform(PlacedHands.OwnSide(f * hand.X + n * hand.Y + t * hand.Z, outward), frame);
        var wristAt = arm.ShoulderWorld + Vector3.Transform(arm.WristOwn, frame) * (arm.Length * scale) + arm.Off;
        (arm.WristWorld, arm.FingersWorld, arm.PalmWorld, arm.GripWorld) = (wristAt, World(Vector3.UnitX), World(Vector3.UnitY), wristAt + World(hold.At) * own);
        // (its up along the hold's; its front, -Y, out from under the thumb)
        var up = World(hold.Axis);
        var across = SafeNormal(World(hold.Side) - up * Vector3.Dot(World(hold.Side), up), Vector3.UnitX);
        if(hold.Press != Vector3.Zero && Vector3.Dot(Vector3.Cross(up, across), World(hold.Press)) < 0) across = -across;
        // (a bag's, by a bar across it: that along the hold's instead, the bag down from it)
        if(hold.How.Barred) { var level = SafeNormal(Vector3.UnitY - up * up.Y, across); p.Grip = new SlappyProps.Pose(arm.GripWorld, Quaternion.Normalize(Basis(up, Vector3.Cross(level, up), level))); }
        else p.Grip = new SlappyProps.Pose(arm.GripWorld, Quaternion.Normalize(Basis(across, Vector3.Cross(up, across), up)));
        if(p.Rig.Kind == "book") { p.Grip = p.Grip with { At = p.Grip.At - Vector3.Transform(Reading.RpBookOff(p) * p.Size, p.Grip.Turn) }; arm.GripWorld = p.Grip.At; }
        p.Held = new SlappyProps.Pose(Vector3.Transform(p.Grip.At - arm.ShoulderWorld, Quaternion.Inverse(frame)), Quaternion.Normalize(Quaternion.Inverse(frame) * p.Grip.Turn));
        arm.HeldTurn = p.Grip.Turn;
        // (nothing gripped, a towel only lying on the arm: the hand easy)
        if(p.Rig.Kind == "towel" && p.Pose == 1 && !p.Busy) hold = hold with { Shape = RpCrookFingers };
        arm.ShapeNow = RpShapeNow(arm, hold, 0, p.HoldOpen);
        // (the elbow: where that arm has it - never flipped over by a hand that's nearly straight below)
        arm.Carried = new PlacedPose(Vector3.Transform(PlacedHands.OwnSide(at.Upper, outward), arm.Heading), SignShoulder(at.Wrist.Y, at.Wrist.Z, outward, false), Vector3.Zero);
        arm.Placed.Arm.Reset();
        arm.Placed.Solved = false;
        // (put down, handed to someone: from here)
        Span<float> joints = stackalloc float[HandPlace.Joints];
        if(p.Busy != arm.GymBusy || renderFrame % 20 == 0 || !arm.Over.Known) {
            PropMotion.Put(at.Upper, 0, 0, HandPlace.Shoulder + at.Wrist * HandPlace.Arm, f, n, joints);
            var hand = Quaternion.Inverse(RpFrame(arm.FingersWorld, arm.PalmWorld));
            arm.Over.From(joints, HandPlace.Shoulder + at.Wrist * HandPlace.Arm, f, n, new SlappyProps.Pose(Vector3.Transform(arm.GripWorld - arm.WristWorld, hand), Quaternion.Normalize(hand * p.Grip.Turn)));
        }
        (arm.GymBusy, arm.Over.Known) = (p.Busy, true);
    }

    /// <summary>How much further out to the side a hand that's down is to be, for what's in it to clear their leg (arm lengths).</summary>
    private float RpGymClear(Prop p, in RpArmView arm, float scale, float outward, Vector3 wrist) {
        float y = arm.MidShoulder.Y + (wrist.Y - .14f) * arm.Length, half = p.Rig.Kind == "dumbbell" ? .050f : .020f;
        var wide = RpRoomFor((nint)p.Owner)?.Wide(outward > 0 ? 0 : 1, y - .06f, y + .06f) ?? 0;
        if(wide <= 0) return 0;
        var inner = outward * arm.MidShoulder.X + wrist.X * arm.Length - (.032f + half) * p.Size / scale;   // (its near side, off the middle of them)
        return Math.Clamp((wide + .006f - inner) / arm.Length, 0, .26f);
    }
}

internal sealed partial class HeldThings(Props props, PropHands propHands, Func<RpItem, Vector3, float> RpUnder) {
    private sealed class FanTassel { public Vector3 A, B, Va, Vb, Root; public bool Set; }

    private sealed class Worn {
        public TowelCloth? Cloth;
        public PurseSwing? Purse;
        public ShoulderStrap? Strap;
        public float Crooked, Thick, Slung;
        public Vector3 Root;
        public readonly Func<Vector3, float> Ground;

        // (the cloth and the bag work off where the wearer stands)
        public Worn(RpItem item, Func<RpItem, Vector3, float> under) => Ground = v => under(item, Root + v) - Root.Y;
    }

    private readonly Dictionary<long, FanTassel> tassels = new();
    private readonly Dictionary<long, Worn> worn = new();

    private Worn Wearing(RpItem item, Vector3 root) {
        if(!worn.TryGetValue(item.P.Id, out var wear)) worn[item.P.Id] = wear = new Worn(item, RpUnder);
        wear.Root = root;
        return wear;
    }

    internal void Forget(long id) {
        tassels.Remove(id);
        worn.Remove(id);
    }

    internal Part[]? Parts(RpItem item, Vector3 at, Quaternion turn) => item.P.Rig.Kind switch {
        "purse" => RpPurseParts(item, at, turn),
        "towel" => RpTowelParts(item, at, turn),
        "book" => RpFanParts(item, at, turn),             // (its ribbon hangs as a fan's tassel does)
        "fan" when item.P.Rig.Many == 0 => RpFanParts(item, at, turn),
        _ => null,
    };

    // ---- the fan's tassel

    private Part[] RpFanParts(RpItem item, Vector3 at, Quaternion turn) {
        var p = item.P;
        if(p.Rig.Many == 0 && p.Rig.Tail.Length != 4) return p.Parts;
        if(item.DrinkParts == null) { item.DrinkParts = new Part[p.Rig.Many != 0 ? DrinkLevel.Bones : p.Parts.Length]; Array.Fill(item.DrinkParts, Part.Identity); }
        Array.Copy(p.Parts, item.DrinkParts, p.Parts.Length);
        if(p.Rig.Tail.Length != 4) return p.Parts;
        if(!tassels.TryGetValue(p.Id, out var tail)) tassels[p.Id] = tail = new FanTassel();
        float l1 = (p.Rig.Tail[1] - p.Rig.Tail[2]) * p.Size, l2 = p.Rig.Tail[3] * p.Size, dt = Math.Clamp(lastDtRp, 0, .05f);
        Vector3 from = at + Vector3.Transform((new Vector3(0, 0, p.Rig.Tail[1]) - p.Rig.Anchor) * p.Size, turn), floor = p.Placed ? p.PutAt : default;
        if(!tail.Set || Vector3.DistanceSquared(from, tail.Root) > 1) (tail.A, tail.B, tail.Va, tail.Vb, tail.Set) = (from - Vector3.UnitY * l1, from - Vector3.UnitY * (l1 + l2), Vector3.Zero, Vector3.Zero, true);
        // (most of how it goes it goes along with: PurseSwing.Feel)
        var goes = (from - tail.Root) * (1 - PurseSwing.Feel);
        if(!p.Placed) { tail.A += goes; tail.B += goes; tail.Root += goes; }
        var steps = Math.Max(1, (int)MathF.Ceiling(dt * 200));
        var h = dt / steps;
        for(var k = 1; k <= steps && h > 0; k++) {
            var root = Vector3.Lerp(tail.Root, from, k / (float)steps);
            Vector3 a = tail.A, b = tail.B;
            tail.Va = (tail.Va - Vector3.UnitY * (9.8f * h)) * (1 - 4.5f * h); tail.Vb = (tail.Vb - Vector3.UnitY * (9.8f * h)) * (1 - 5f * h);
            tail.A += tail.Va * h; tail.B += tail.Vb * h;
            for(var i = 0; i < 2; i++) {
                tail.A = root + SafeNormal(tail.A - root, -Vector3.UnitY) * l1;
                var d = SafeNormal(tail.B - tail.A, -Vector3.UnitY);
                tail.B = tail.A + d * l2;
                if(p.Placed) { tail.A.Y = MathF.Max(tail.A.Y, floor.Y + .003f); tail.B.Y = MathF.Max(tail.B.Y, floor.Y + .003f); }
            }
            tail.Va = (tail.A - a) / h; tail.Vb = (tail.B - b) / h;
            if(tail.Va.Length() > 6) tail.Va *= 6 / tail.Va.Length();
            if(tail.Vb.Length() > 6) tail.Vb *= 6 / tail.Vb.Length();
        }
        tail.Root = from;
        var back = Quaternion.Inverse(turn);
        Vector3 Own(Vector3 v) => p.Rig.Anchor + Vector3.Transform(v - at, back) / p.Size;
        Vector3 r = Own(from), m = Own(tail.A), e = Own(tail.B);
        Quaternion one = FromTo(-Vector3.UnitZ, SafeNormal(m - r, -Vector3.UnitZ)), two = Quaternion.Normalize(FromTo(Vector3.Transform(-Vector3.UnitZ, one), SafeNormal(e - m, -Vector3.UnitZ)) * one);
        var bone = (int)p.Rig.Tail[0];
        item.DrinkParts[bone] = Part.Map(new Vector3(0, 0, p.Rig.Tail[1]), r, one, Vector3.One);
        item.DrinkParts[bone + 1] = Part.Map(new Vector3(0, 0, p.Rig.Tail[2]), m, two, Vector3.One);
        return item.DrinkParts;
    }

    // ---- the towel: what it's on

    private Part[] RpTowelParts(RpItem item, Vector3 at, Quaternion turn) {
        var p = item.P;
        if(item.DrinkParts == null) { item.DrinkParts = new Part[DrinkLevel.Bones]; Array.Fill(item.DrinkParts, Part.Identity); }
        var who = (nint)p.Owner;
        if(!Root(who, out var rootAt, out var rootTurn, out var rootScale)) return item.DrinkParts;
        var wear = Wearing(item, rootAt);
        var cloth = wear.Cloth ??= new TowelCloth(p.Rig);
        var hold = new TowelHold { Yaw = p.PutYaw, Middle = p.PutAt - rootAt, Scale = rootScale.Y };
        Span<PurseLimb> limbs = stackalloc PurseLimb[12];
        var count = 0;
        bool thrown = false, falling = false;
        if(p.Placed) { RpFalling(p, ref thrown, ref falling); hold.On = falling ? TowelOn.Flying : TowelOn.Down; if(thrown) hold.Middle = at + Vector3.Transform(new Vector3(0, 0, -p.Rig.Net[1] / 2) * p.Size, turn) - rootAt; }
        cloth.thrown = thrown;
        if(!p.Placed) {
            count = propHands.RpPurseLimbs(who, rootTurn, rootScale, limbs[..7]);
            propHands.RpChestNow(who, rootAt, rootTurn, rootScale, ref hold);
            var sleeves = propHands.RpSleeves(who);
            for(var s = 0; s < 2 && count > 0; s++) {
                if(!propHands.RpArmNow(who, s, out var shoulder, out var elbow, out var wrist)) continue;
                Vector3 S(Vector3 v) => Vector3.Transform(v * rootScale, rootTurn);
                var sleeve = s == 0 ? sleeves.Left : sleeves.Right;
                var thick = sleeve.Fore * rootScale.Y;
                // (it's on them: an arm that goes by goes under it)
                if(p.Worn > 0 || p.Lays > 0) continue;
                limbs[count++] = new PurseLimb(S(elbow), S(wrist), thick, sleeve.Wrist * rootScale.Y);
                limbs[count++] = new PurseLimb(S(Vector3.Lerp(shoulder, elbow, .42f)), S(elbow), thick * 1.12f, thick);
                if(p.Side is { } mine && RpSide(mine) == s) (hold.Elbow, hold.Wrist, hold.Thick) = (S(elbow), S(wrist), thick);
            }
            hold.Lay = 1;
            if(p.Worn > 0 && p.Side == null) (hold.On, hold.Side, hold.From) = (p.Worn == 3 ? TowelOn.Neck : TowelOn.Shoulder, p.Worn, wear.Crooked);
            else if(p.Side is { } hand && propHands.RpArmOf(who, RpSide(hand)) is { } arm) {
                // (the hand as it's drawn, from what's in it)
                var by = Quaternion.Normalize(turn * Quaternion.Inverse(p.Grip.Turn));
                Vector3 f = Vector3.Transform(arm.FingersWorld, by), n = Vector3.Transform(arm.PalmWorld, by), t = Vector3.Cross(n, f) * (RpSide(hand) == 0 ? 1 : -1);
                hold.Hand = new SlappyProps.Pose(at - rootAt, Basis(f, Vector3.Cross(t, f), t));
                hold.Flip = Vector3.Dot(Vector3.Cross(t, f), n) < 0 ? -1 : 1;
                hold.On = TowelOn.Hand;
                if(p.Lays > 0) { (hold.Next, hold.Over, hold.Side, hold.Lay) = (p.LaysOn == 3 ? TowelOn.Neck : TowelOn.Shoulder, SmoothStep(MathF.Min(1, p.Lays / .45f)), p.LaysOn, Math.Clamp((p.Lays - .30f) / .70f, 0, 1)); hold.From = wear.Crooked = RpSide(hand) == 0 ? 1 : -1; }
                else if(p.Dabs > 0) (hold.Next, hold.Over) = (TowelOn.Palm, SmoothStep(p.Dabs));
                else {
                    wear.Crooked = Math.Clamp(MathF.Max(wear.Crooked, 0) + (p.Pose == 1 && !p.Busy ? 1 : -1) * Math.Clamp(lastDtRp, 0, .1f) / .5f, 0, 1);
                    if(!item.Shown) wear.Crooked = p.Pose == 1 ? 1 : 0;
                    if(wear.Crooked > 0) (hold.Next, hold.Over) = (TowelOn.Arm, SmoothStep(wear.Crooked));
                }
                if(hold.Over >= 1) (hold.On, hold.Over) = (hold.Next, 0);
            }
        }
        cloth.Step(Math.Clamp(lastDtRp, 0, .1f), hold, rootAt, rootTurn, p.Size, limbs[..count], wear.Ground);
        cloth.Pose(item.DrinkParts.AsSpan(0, TowelCloth.Bones), rootAt, at, turn, p.Size, p.Rig.Anchor);
        return item.DrinkParts;
    }

    /// <summary>Whether it's lying as it was thrown; whether it's still on its way.</summary>
    partial void RpFalling(Prop p, ref bool thrown, ref bool falling);
}

internal sealed partial class PropHands {
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, TorsoShape> rpTorsos = ByAddress.Shared<TorsoShape>();

    /// <summary>Between their shoulders, the way their chest looks, how far out a shoulder is - and how that body's shaped, once it's been looked at.</summary>
    internal unsafe void RpChestNow(nint who, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, ref TowelHold hold) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0) return;
        var body = HandBody(who);
        if(!Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) || !Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _) || BoneIndex(body, pose, "j_sebo_c") is not (>= 0 and var chest) || !Read(pose, chest, out _, out var turn)) return;
        var heading = Quaternion.Normalize(turn * Quaternion.Inverse(RestTurn(pose, chest)));
        hold.Chest = new SlappyProps.Pose(Vector3.Transform((left + right) / 2 * rootScale, rootTurn), Quaternion.Normalize(rootTurn * heading));
        hold.Wide = Vector3.Distance(left, right) / 2;
        hold.Torso = rpTorsos.GetValueOrDefault(who);
    }

    /// <summary>An arm as it is (model): shoulder, elbow, wrist.</summary>
    internal unsafe bool RpArmNow(nint who, int side, out Vector3 shoulder, out Vector3 elbow, out Vector3 wrist) {
        (shoulder, elbow, wrist) = (default, default, default);
        if(RpArmOf(who, side) is { } arm && renderFrame - arm.Joints.Frame <= 1) { (shoulder, elbow, wrist) = (arm.Shoulder, arm.Joints.Elbow, arm.Joints.Wrist); return true; }
        var pose = Pose(who, out _);
        if(pose == null) return false;
        var body = HandBody(who);
        var s = SideName[side];
        return Read(pose, BoneIndex(body, pose, "j_ude_a_" + s), out shoulder, out _) && Read(pose, BoneIndex(body, pose, "j_ude_b_" + s), out elbow, out _) && Read(pose, BoneIndex(body, pose, "j_te_" + s), out wrist, out _);
    }

    private static bool UpperPoint(SkinVertex v) => ArmOrHandSide(v.PartBone) < 0 && (v.PartBone.StartsWith("j_sebo", StringComparison.Ordinal) || v.PartBone.StartsWith("j_mune", StringComparison.Ordinal) || v.PartBone.StartsWith("j_sako", StringComparison.Ordinal) || v.PartBone.StartsWith("j_kubi", StringComparison.Ordinal) || v.PartBone.StartsWith("j_kosi", StringComparison.Ordinal) || v.Kind is ZoneKind.Breasts or ZoneKind.Belly);

    /// <summary>How their upper body's shaped, clothes and all.</summary>
    private void RpTorsoOf(nint who, Vector3 middle, Quaternion back) {
        TorsoShape? torso = null;
        for(var i = 0; i < rpRoomSkin.Count; i++) {
            if(!UpperPoint(rpRoomVertices[i])) continue;
            (torso ??= new TorsoShape()).Add(Vector3.Transform(rpRoomSkin[i].Model - middle, back));
        }
        if(torso == null) return;
        ByAddress.MakeRoom(rpTorsos, 64, who);
        rpTorsos[who] = torso;
    }
}

internal sealed partial class HeldThings {
    // ---- what they're called, their colours

    internal static readonly string[] RpDumbbellPoses = { "At your side", "Held up", "On your shoulder" }, RpFanPoses = { "Open", "Over your mouth", "Closed" }, RpTowelPoses = { "In your hand", "Over your arm" };
    private static readonly string[] RpDumbbellTips = { "Hanging down, next to your leg.", "Arm bent, the weight up in front of you.", "Resting up by your shoulder." }, RpFanTips = { "Up beside your face.", "Your eyes over the top of it.", "Folded, in front of you." }, RpTowelTips = { "Hanging from your hand.", "Across your forearm." };
    internal static readonly string[] RpDumbbellDyes = { "Weights", "Handle", "Lettering", "Rings" }, RpFanDyes = { "Paper", "Pattern", "Sticks", "Tassel" }, RpTowelDyes = { "Towel", "Stripes", "Edge", "Lettering" };
    internal static readonly (string Name, string Dyes)[] RpDumbbellSets = {
        ("Black", "1b1c1fc4c8cfd7dae07e838b"), ("All black", "17181a3b3d422c2d313b3d42"), ("Pink", "f0719fd5d8deffffffd5d8de"), ("Lilac", "a98be0d5d8defff6ffd5d8de"), ("Baby blue", "7db4ead5d8deffffffd5d8de"), ("Mint", "7fd1b9d5d8deffffffd5d8de"),
        ("Red", "b3122ac4c8cfffffff7e838b"), ("Iron", "6a6d72a9adb4d7dae07e838b"), ("Gold", "1b1c1fd9a441e9c86fd9a441"),
    };
    internal static readonly (string Name, string Dyes)[] RpFanSets = {
        ("Red and cream", "a81f33f4dfc02b1813d8a23c"), ("Black and gold", "17161ad9a44117161ad9a441"), ("White and pink", "f7f1ecf08fb0d9c7a8f08fb0"), ("Purple night", "3b2766e7d6ff1c1524b9a0e6"), ("Baby pink", "f9c4d5ffffffc98f6bf08fb0"),
        ("Sea", "1f5f7ae8f4f22b1813e8d28a"), ("Emerald", "12503ce9d9a02b1813d9a441"), ("Snow", "eef2f69db4c8eef2f6b9c6d2"), ("Cherry", "2a1015f0a0b4a3122bf0a0b4"),
    };
    internal static readonly (string Name, string Dyes)[] RpTowelSets = {
        ("White and blue", "e9edf12f7f9ed3dbe22f7f9e"), ("White", "f2f2f0d9dadcf2f2f0c9ccd0"), ("Black and white", "1d1e22e9edf11d1e22e9edf1"), ("Pink", "f7bcd0f0719ff7bcd0f0719f"), ("Lilac", "cdbbe87f5fc0cdbbe87f5fc0"), ("Mint", "bfe5d63f9e84bfe5d63f9e84"),
        ("Grey and red", "8b8f96b3122a7c8087f2f2f0"), ("Navy", "22304de9edf122304de9edf1"), ("Sand", "e2d2b48a5a32e2d2b48a5a32"),
    };
    internal static (string[] Poses, string[] Tips, string[] Dyes, (string Name, string Dyes)[] Sets) RpGymWords(string kind) => kind switch {
        "dumbbell" => (RpDumbbellPoses, RpDumbbellTips, RpDumbbellDyes, RpDumbbellSets), "fan" => (RpFanPoses, RpFanTips, RpFanDyes, RpFanSets), "towel" => (RpTowelPoses, RpTowelTips, RpTowelDyes, RpTowelSets), _ => default,
    };
    /// <summary>What you've on: over a shoulder, round your neck.</summary>
    internal RpItem? RpWorn(nint who) => props.Scene?.Wearing(who) is { } p && props.Find(p.Id, out var item) && !item.Going ? item : null;
}
