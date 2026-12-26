using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using SlappyProps;

namespace GrabbySlappy;

// A bag in somebody's hand, in the bend of their arm or on their wrist: the arm for it, where on it the strap is, the legs it's not to go
// through. How it swings there: RpPurse.cs. Its four colours, changed on the model there is as a drink's is.
public sealed partial class Plugin {
    /// <summary>Hung on the arm rather than held: in the bend of it, or by its loop on the wrist.</summary>
    private static bool RpCrooked(Prop p) => p is { Rig.Kind: "purse", Pose: 1, Busy: false, Placed: false, Side: not null };
    private static bool RpOnWrist(Prop p) => p.Rig.Lugs.Length == 1;

    private sealed class PurseBody { public readonly float[] Fore = { .036f, .036f }, Wrist = { .026f, .026f }; public float Leg = .076f; }   // (half how thick: metres at an ordinary size)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, PurseBody> rpPurseBodies = ByAddress.Shared<PurseBody>();
    private static readonly PurseBody RpPurseUsual = new();

    // ---- the arm

    private static readonly Vector3 RpCrookUpper = Vector3.Normalize(new Vector3(.40f, -.90f, .15f)), RpCrookFore = Vector3.Normalize(new Vector3(.34f, .44f, .83f)), RpWristFore = Vector3.Normalize(new Vector3(.10f, -.12f, .98f));

    /// <summary>Where the wrist is for it: off the shoulder, arm lengths, x to its own side. sway: how the game has the hand swinging now.</summary>
    private static Vector3 RpPurseRest(Prop p, Vector3 sway) {
        const float upper = HandPlace.Upper / HandPlace.Arm, fore = HandPlace.Fore / HandPlace.Arm;
        if(RpCrooked(p)) return RpCrookUpper * upper + (RpOnWrist(p) ? RpWristFore : RpCrookFore) * fore + sway * .10f;
        return (RpOnWrist(p) ? new Vector3(.17f, -1.05f, .23f) : new Vector3(.18f, -1.11f, .07f)) + sway * .40f;
    }

    private const float RpPurseReach = 1.13f;              // (from the shoulder to what a hand down at the side has in it, arm lengths)

    /// <summary>The hand's own swing as they walk: what's left of where the game has it once it's off where that is on the whole.</summary>
    private static Vector3 RpPurseSway(RpArm arm, float outward, float dt) {
        var hand = OwnSide(arm.AnimHand, outward);
        if(arm.SwayMid == Vector3.Zero || Vector3.Distance(hand, arm.SwayMid) > .8f) (arm.SwayMid, arm.Sway) = (hand, Vector3.Zero);
        arm.SwayMid += (hand - arm.SwayMid) * (1 - MathF.Exp(-dt / 1.1f));
        var off = hand - arm.SwayMid;
        off.X *= .4f;
        if(off.Length() > .34f) off *= .34f / off.Length();
        return arm.Sway += (off - arm.Sway) * (1 - MathF.Exp(-dt * 16));
    }

    /// <summary>Out to the side far enough for it to hang beside them, not in them.</summary>
    private Vector3 RpPurseClear(nint who, int side, Prop p, Vector3 put, float outward, float arm, float scale, Vector3 shoulder) {
        if(RpCrooked(p) || !rpRooms.TryGetValue(who, out var room)) return put;
        float size = p.Size / scale, at = shoulder.Y + put.Y * arm, wide = 0;
        for(int i = Math.Max(0, BodyRoom.Bin(at + .02f)), to = Math.Min(BodyRoom.Bins - 1, BodyRoom.Bin(at - (p.Rig.Anchor.Z - p.Rig.Middle[2]) * size)); i <= to; i++) wide = MathF.Max(wide, (side == 0 ? room.Left : room.Right)[i]);
        var least = (wide + p.Rig.Half[1] * size * .85f - outward * shoulder.X) / arm;
        put.X = outward * Math.Clamp(MathF.Max(outward * put.X, least), 0, .42f);
        return put.Length() <= RpPurseReach ? put : put with { Y = -MathF.Sqrt(MathF.Max(.05f, RpPurseReach * RpPurseReach - put.X * put.X - put.Z * put.Z)) };
    }

    private static readonly float[] RpCrookFingers = RpEasyHand((16, 44, 60), (22, 52, 70), (28, 60, 80), (34, 66, 88)), RpWristFingers = RpEasyHand((12, 34, 46), (17, 42, 55), (22, 50, 65), (28, 57, 74));
    private static float[] RpEasyHand((float A, float B, float C) index, (float A, float B, float C) middle, (float A, float B, float C) ring, (float A, float B, float C) little) {
        var shape = new float[84];
        var hand = new RpHandForm { Three = true };
        RpSetFinger(shape, hand, 1, index.A, index.B, index.C, 5);
        RpSetFinger(shape, hand, 2, middle.A, middle.B, middle.C, 1);
        RpSetFinger(shape, hand, 3, ring.A, ring.B, ring.C, -3);
        RpSetFinger(shape, hand, 4, little.A, little.B, little.C, -8);
        RpSetThumb(shape, hand, Vector3.Normalize(new Vector3(.84f, .42f, .24f)), Vector3.Normalize(new Vector3(.95f, .26f, .10f)), Vector3.Normalize(new Vector3(.1f, .3f, -.95f)));
        return shape;
    }

    /// <summary>A flat one: laid along the fingers, them hooked under its lower edge, the thumb over its near side.</summary>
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

    /// <summary>The hand of an arm a bag hangs on: easy, up in front of them.</summary>
    private void RpCrookHand(RpArm arm, RpItem item, float scale, float outward) {
        var p = item.P;
        var type = RpHoldType(p);
        if(arm.Type != type && item.Shown) item.Over = 0;
        if(arm.Type != type || arm.Hold == null) (arm.Hold, arm.HoldFor, arm.HoldPalm) = (RpGripFor(RpHowOf(p), arm.Form!, arm.HandLength * scale, p.Size, p.Rig.Anchor.Z), (p.Size, scale, arm.Form), arm.HandLength);
        (arm.Type, arm.Second, arm.Brought, arm.WasBusy, arm.WasAway, arm.NaturalPalm, item.Idle) = (type, false, false, false, 0, Vector3.Zero, 1);
        arm.Off *= MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 6);
        var wrist = p.Grip.At + arm.Off;
        var (f, n) = RpOnWrist(p) ? (new Vector3(.04f, -.30f, .95f), new Vector3(-.62f, -.76f, -.20f)) : (new Vector3(.02f, -.36f, .93f), new Vector3(-.62f, -.70f, -.30f));   // (hanging from the wrist, easy: held straight on, it looked asleep on its feet)
        f = Vector3.Normalize(f);
        n = SafeNormal(n - f * Vector3.Dot(n, f), -Vector3.UnitX);
        var edit = RpEditOf(item);
        if(edit.Turn != Quaternion.Identity) { var by = OwnSide(edit.Turn, outward); (f, n) = (Vector3.Transform(f, by), Vector3.Transform(n, by)); }
        arm.WristOwn = Vector3.Transform(wrist - arm.ShoulderWorld, Quaternion.Inverse(arm.FrameWorld)) / (arm.Length * scale);
        (arm.Fingers, arm.Palm) = (OwnSide(f, outward), OwnSide(n, outward));
        arm.ShapeNow = RpShapeNow(arm, arm.Hold! with { Shape = RpOnWrist(p) ? RpWristFingers : RpCrookFingers }, 0);
        (arm.GripWorld, arm.WristWorld, arm.FingersWorld, arm.PalmWorld) = (wrist, wrist, Vector3.Transform(arm.Fingers, arm.FrameWorld), Vector3.Transform(arm.Palm, arm.FrameWorld));
        // (the elbow: out from them a little and down, whatever a hand there would do by itself)
        arm.Carried = new PlacedPose(Vector3.Transform(OwnSide(Vector3.Normalize(new Vector3(.46f, -.86f, -.24f)), outward), arm.Heading), Quaternion.Identity, Vector3.Zero);
        arm.Placed.Arm.Reset();
        arm.Placed.Solved = false;
        arm.Over.Known = false;
        arm.HeldTurn = p.Grip.Turn;
        if(item.Shown) p.Grip = new SlappyProps.Pose(item.DrawnAt, item.DrawnTurn);
    }

    /// <summary>Where on the arm its strap's middle is: on top of it, near the elbow - or by the hand -, its front ahead.</summary>
    private bool RpCrookAt(nint who, int side, RpArm arm, Prop p, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, out Vector3 at, out Quaternion turn) {
        (at, turn) = (default, Quaternion.Identity);
        if(!RpForearm(who, side, arm, out var elbowNow, out var wristNow)) return false;
        Vector3 World(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        Vector3 elbow = World(elbowNow), wrist = World(wristNow);
        var way = wrist - elbow;
        var length = way.Length();
        if(!(length > .02f)) return false;
        way /= length;
        var along = RpOnWrist(p) ? .90f : Math.Clamp(.062f * p.Size / length, .16f, .5f);
        var up = SafeNormal(Vector3.UnitY - way * way.Y, SafeNormal(Vector3.Transform(Vector3.UnitZ, rootTurn), Vector3.UnitZ));
        at = elbow + way * (length * along) + up * (RpArmThick(who, side, p, rootScale.Y) + (p.Rig.Handle.Length == 3 ? p.Rig.Handle[2] * p.Size : 0));
        var ahead = SafeNormal(new Vector3(way.X, 0, way.Z), Vector3.Transform(Vector3.UnitZ, rootTurn));
        turn = Basis(Vector3.Cross(-ahead, Vector3.UnitY), -ahead, Vector3.UnitY);
        return true;
    }
    /// <summary>Half how thick the arm is there. Nobody's looked yet: as thick as an arm so long is.</summary>
    private float RpArmThick(nint who, int side, Prop p, float scale) {
        if(rpPurseBodies.TryGetValue(who, out var body)) return (RpOnWrist(p) ? body.Wrist : body.Fore)[side] * MathF.Max(scale, .05f);
        return (RpOnWrist(p) ? RpPurseUsual.Wrist : RpPurseUsual.Fore)[side] * (rpArms.TryGetValue((who, side), out var arm) && arm.Length > .01f ? arm.Length * MathF.Max(scale, .05f) / HandPlace.Arm : 1);
    }

    /// <summary>Their forearm, elbow to wrist (model): as it's been posed - or as something else has it just now.</summary>
    private unsafe bool RpForearm(nint who, int side, RpArm arm, out Vector3 elbow, out Vector3 wrist) {
        (elbow, wrist) = (arm.Joints.Elbow, arm.Joints.Wrist);
        if(renderFrame - arm.Joints.Frame <= 1) return true;
        var pose = Pose(who, out _);
        if(pose == null) return false;
        var body = HandBody(who);
        return Read(pose, BoneIndex(body, pose, "j_ude_b_" + SideName[side]), out elbow, out _) && Read(pose, BoneIndex(body, pose, "j_te_" + SideName[side]), out wrist, out _);
    }

    // ---- the bag

    /// <summary>All of a bag's parts: swung a moment on from where they were.</summary>
    private unsafe Part[] RpPurseParts(RpItem item, Vector3 at, Quaternion turn) {
        var p = item.P;
        if(item.DrinkParts == null) { item.DrinkParts = new Part[DrinkLevel.Bones]; Array.Fill(item.DrinkParts, Part.Identity); }
        var who = (nint)p.Owner;
        if(!Root(who, out var rootAt, out var rootTurn, out var rootScale)) return item.DrinkParts;
        var bag = item.Purse ??= new PurseSwing(p.Rig);
        var dt = Math.Clamp(lastDtRp, 0, .1f);
        var crooked = RpCrooked(p);
        item.Crooked = Math.Clamp(item.Crooked + (crooked ? dt : -dt) / .42f, 0, 1);
        if(!item.Shown) item.Crooked = crooked ? 1 : 0;
        var side = p.Side is { } hand ? RpSide(hand) : 0;
        if(p.Side != null) item.Thick = RpArmThick(who, side, p, rootScale.Y);
        var hold = new PurseHold { Bar = Vector3.Transform(Vector3.UnitX, turn), At = at - rootAt, Arm = SmoothStep(item.Crooked), Round = item.Thick, Hangs = !p.Placed && !(RpOnWrist(p) && !crooked), Stands = p.Placed };
        if(p.Placed) (hold.Body, hold.Floor) = (new SlappyProps.Pose(p.Grip.At - rootAt, p.Grip.Turn), p.PutAt.Y - rootAt.Y);
        else if(!hold.Hangs) hold.Body = new SlappyProps.Pose(at - rootAt, turn);
        if(!p.Placed) RpBagShoulder(item, who, rootAt, rootTurn, rootScale, ref hold);
        Span<PurseLimb> limbs = stackalloc PurseLimb[7];
        var count = hold.Hangs ? RpPurseLimbs(who, rootTurn, rootScale, limbs) : 0;
        bag.Step(dt, hold, rootAt, rootTurn, p.Size, limbs[..count], v => RpUnder(item, rootAt + v) - rootAt.Y);
        bag.Pose(item.DrinkParts.AsSpan(0, PurseSwing.Bones), rootAt, at, turn, p.Size);
        return item.DrinkParts;
    }

    /// <summary>Their legs, hips and middle, off where they stand (the world's axes).</summary>
    private unsafe int RpPurseLimbs(nint who, Quaternion rootTurn, Vector3 rootScale, Span<PurseLimb> to) {
        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0) return 0;
        var body = HandBody(who);
        bool At(string bone, out Vector3 at) { var there = Read(pose, BoneIndex(body, pose, bone), out at, out _); at = Vector3.Transform(at * rootScale, rootTurn); return there; }
        var arm = BoneIndex(body, pose, "j_ude_a_l");
        if(arm < 0 || !At("j_asi_a_l", out var hipL) || !At("j_asi_a_r", out var hipR)) return 0;
        var wide = MathF.Abs(RestTransform(pose, arm).At.X) * rootScale.Y;
        var leg = rpPurseBodies.TryGetValue(who, out var known) ? known.Leg * rootScale.Y : RpPurseUsual.Leg * wide / .150f;
        var n = 0;
        foreach(var s in SideName) {
            if(!At("j_asi_a_" + s, out var hip) || !At("j_asi_b_" + s, out var knee)) continue;
            to[n++] = new PurseLimb(hip, knee, leg, leg * .72f);
            if(At("j_asi_d_" + s, out var foot)) to[n++] = new PurseLimb(knee, foot, leg * .70f, leg * .50f);
        }
        to[n++] = new PurseLimb(hipL + Vector3.UnitY * (.25f * wide), hipR + Vector3.UnitY * (.25f * wide), leg * 1.12f, leg * 1.12f);
        if(At("j_sebo_a", out var waist) && At("j_sebo_c", out var chest)) to[n++] = new PurseLimb(waist, chest, wide * .66f, wide * .70f);
        return n;
    }

    private readonly List<(Vector3 Model, Vector3 Normal, ZoneKind Kind)> rpPurseSkin = new();
    private readonly List<SkinVertex> rpPurseOf = new();
    /// <summary>How thick their forearms and thighs are, once a second while they have a bag.</summary>
    private void RpPurseRoom(nint who, SkinCloud cloud) {
        if(!SkinNow(who, cloud, rpPurseSkin, which: rpPurseOf, keep: v => ArmOrHandSide(v.PartBone) >= 0 || v.PartBone.StartsWith("j_asi_a", StringComparison.Ordinal))) return;
        var body = BodyFor(who);
        var had = rpPurseBodies.GetValueOrDefault(who, RpPurseUsual);
        var now = new PurseBody { Leg = had.Leg };
        var far = new List<float>();
        float Thick(string from, string to, float low, float high, float usual, Func<SkinVertex, bool> of, float share = .80f) {
            if(!CurrentTransform(who, body, from, out var a, out _, out _) || !CurrentTransform(who, body, to, out var b, out _, out _)) return usual;
            var way = b - a;
            var most = way.LengthSquared();
            if(most < 1e-5f) return usual;
            far.Clear();
            for(var i = 0; i < rpPurseSkin.Count; i++) {
                if(!of(rpPurseOf[i])) continue;
                var at = rpPurseSkin[i].Model - a;
                var t = Vector3.Dot(at, way) / most;
                if(t >= low && t <= high) far.Add((at - way * t).Length());
            }
            if(far.Count < 10) return usual;
            far.Sort();
            // (a clothed one's a little over that; nothing that sticks out counts)
            return Math.Clamp(far[(int)(far.Count * share)] + .003f, usual * .55f, usual * 2.2f);
        }
        for(var side = 0; side < 2; side++) {
            var s = side;
            now.Fore[side] = Thick("j_ude_b_" + SideName[side], "j_te_" + SideName[side], .12f, .50f, RpPurseUsual.Fore[side], v => ArmOrHandSide(v.PartBone) == s);
            now.Wrist[side] = Thick("j_ude_b_" + SideName[side], "j_te_" + SideName[side], .78f, .97f, RpPurseUsual.Wrist[side], v => ArmOrHandSide(v.PartBone) == s);
        }
        now.Leg = Thick("j_asi_a_l", "j_asi_b_l", .20f, .55f, RpPurseUsual.Leg, v => v.PartBone.StartsWith("j_asi_a", StringComparison.Ordinal) && v.PartBone.EndsWith("_l", StringComparison.Ordinal), .75f);
        ByAddress.MakeRoom(rpPurseBodies, 64, who);
        rpPurseBodies[who] = now;
    }

    // ---- its colours: four of them, the bag's, the trim's, the metal's, the charms'

    internal static readonly string[] RpDyeNames = { "Bag", "Trim", "Metal", "Charms" };
    internal static readonly (string Name, string Dyes)[] RpDyeSets = {
        ("Black and pink", "1a191de8559fd5d8def6e3ec"), ("All black", "17161a2c2b3190939b3c3b42"), ("Blood red", "1b1a208c1f3ad5d8dec9203f"), ("Purple night", "1b1a207a4fc0d5d8deefe6ff"),
        ("White and gold", "f2ede6d9c7a8e3b65af7f1e4"), ("Baby pink", "f6b9d0fff0f5e9dfe3ff7fb0"), ("Lilac", "cdbbe88d6fc7d5d8defff3fa"), ("Cherry", "a3122b2a1015e3b65affd7de"),
        ("Emerald", "12402f0d1f19e3b65abfe8cf"), ("Denim", "35507ac98a4bc9a06aefe6d6"), ("Mint", "bfe5d6ffffffd5d8de7ac7ae"), ("Chocolate", "4a2c1cc9965fe3b65af2e2c8"),
    };
    private static string RpDyesOf(RpItem item) => item.Dyes.Length == 24 ? item.Dyes : string.Concat(item.P.Rig.Zones);
    internal static bool RpDyesFit(string dyes) => dyes.Length == 24 && dyes.All(char.IsAsciiHexDigit);
    internal static Vector3 RpDyeAt(string dyes, int zone) => dyes.Length < zone * 6 + 6 ? Vector3.One : new Vector3(byte.Parse(dyes.AsSpan(zone * 6, 2), NumberStyles.HexNumber), byte.Parse(dyes.AsSpan(zone * 6 + 2, 2), NumberStyles.HexNumber), byte.Parse(dyes.AsSpan(zone * 6 + 4, 2), NumberStyles.HexNumber)) / 255f;
    internal static string RpDyeWith(string dyes, int zone, Vector3 colour) {
        static int B(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        return dyes[..(zone * 6)] + $"{B(colour.X):x2}{B(colour.Y):x2}{B(colour.Z):x2}" + dyes[(zone * 6 + 6)..];
    }

    /// <summary>One of yours in other colours: kept for the next time you take one like it.</summary>
    private void RpDye(RpItem item, string dyes) {
        dyes = dyes.ToLowerInvariant();
        if(!RpDyesFit(dyes)) return;
        item.Dyes = dyes == string.Concat(item.P.Rig.Zones) ? string.Empty : dyes;
        var kept = config.RpDyes ??= new();
        if(item.Dyes.Length == 0) kept.Remove(item.P.Type); else kept[item.P.Type] = item.Dyes;
    }

    /// <summary>The table of colours with those four in it.</summary>
    internal static void RpDyeTable(Span<byte> table, PropRig rig, string dyes, bool solid = false) {
        Span<Vector3> four = stackalloc Vector3[4];
        for(var i = 0; i < 4; i++) four[i] = RpLinear(RpDyeAt(dyes, i));
        foreach(var tint in rig.Tints) {
            // (one with glass has two tables: its solid parts' rows from 32 on)
            var (row, zone) = ((int)tint[0] - (solid ? 32 : 0), (int)tint[1]);
            if(tint.Length != 4 || row is < 0 or > 31 || zone is < 0 or > 3) continue;
            var c = Vector3.Clamp(four[zone] * tint[2] + new Vector3(tint[3]), Vector3.Zero, Vector3.One);
            for(var ch = 0; ch < 3; ch++) System.Buffers.Binary.BinaryPrimitives.WriteHalfLittleEndian(table[(64 * row + ch * 2)..], (Half)(ch == 0 ? c.X : ch == 1 ? c.Y : c.Z));
        }
    }

    /// <summary>(The UI, every frame) in its colours, whenever those aren't what it was last painted.</summary>
    private void RpLiveDye(RpItem item, nint stand) {
        var p = item.P;
        var now = clock.Elapsed.TotalSeconds;
        if(item.LiveOn != stand) { RpLiveNew(item, stand, now); item.Dyed = string.Empty; }
        if(!item.LiveOk || item.Dyed == item.Dyes || now - item.LiveAt < .06) return;
        item.LiveAt = now;
        var dyes = RpDyesOf(item);
        try {
            if(RpRetint(stand, p.Type, (table, solid) => RpDyeTable(table, p.Rig, dyes, solid)) is { } done) { if(done) (item.Dyed, item.LiveMade) = (item.Dyes, RpTableThere(stand)); else RpLiveCant(item); }
            else if(now - item.LiveFrom > 3) RpLiveCant(item);
        } catch(Exception ex) {
            rpLiveBroken = true;
            Log.Warning(ex, "[props] a bag's colours can't be changed here");
        }
    }
}
