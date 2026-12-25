using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A hand on your own other arm, that arm hanging at your side: it comes to meet the hand, as people do. Where it hangs - level
// with your back - an arm has no way to most of it that isn't through your chest or round behind you.
//  - only for the rebuilt arm (yours: ArmHold.cs, a pair's: ArmTold.cs), and only an arm nothing else poses;
//  - how it comes goes by the spot alone (MeetPose): swung forward for the front of the upper arm, the elbow bent too for the forearm;
//  - the hand's arm is worked out with this one where it'll be, and it's drawn on its way there afterwards;
//  - told with the hold ("nm"), as meant for the spot: the pairs' screens turn the arm by it, none works out whether it comes;
//  - it sets out once an arm's found to hold the hand there. None is: it stays as it hangs, for that spot;
//  - it comes out from under the mouse: a drag goes on from the spot as it's drawn, not from where the mouse is (MeetMouse).
// Its turns are three angles in a Vector3, degrees from how the animation has it: X forward (the upper arm at the shoulder), Y the
// elbow bent further, Z inward (the forearm in across the body, round the upper arm).
public sealed partial class Plugin {
    // how it comes, by the spot: along the arm (0 its shoulder, 1 the elbow, 2 the wrist) and which way the skin faces there
    private static readonly Vector3 MeetUpper = new(45, 20, 0), MeetFore = new(45, 60, 30);   // (the upper arm's front and outside, down to the elbow; the forearm and wrist. Measured: APE's `otherarm` bench)
    private const float MeetFrom = 0.1f, MeetAll = 0.4f;             // (along: none of the upper arm's up to there, all of it from there)
    private const float MeetFaceFrom = 0f, MeetFaceAll = 0.5f;       // (facing: the same - 0 is where front and outside end; its back and inside: as it hangs)
    private const float MeetElbowFrom = 1f, MeetElbowAll = 1.2f;     // (along: from the upper arm's over to the forearm's, whichever way it faces)
    // what of it an arm gets that the animation holds some other way
    private const float MeetHangs = 30f, MeetBentMost = 130f;        // (the elbow's bend in an arm that hangs, about: more counts as come already - and the most it's bent to, in all)
    private const float MeetDownNone = 0.6f, MeetDownAll = 0.85f;    // (the upper arm's way down, cosine: held out or up it's left alone)
    private const float MeetBentAll = 60f, MeetBentNone = 100f;      // (...and with its elbow bent so far: a hand on the hip)
    private static readonly Vector3 MeetLimit = new(75, 110, 75);    // (the most taken from a pair)
    private const float MeetSpring = 10f;                            // (1 / s: how it goes there and back)
    private const float MeetNear = 0.12f;                            // (m: a hand this close to its spot goes along with the arm, one further off to where it'll be)
    private const float MeetHeld = ArmFar + 0.02f;                   // (m at rest, from the spot asked for: the hand's held there, or beside it - not where it was sent from)
    private const float MeetThere = 0.2f;                            // (degrees: as good as there)

    /// <summary>How an arm's turned to meet a hand: as worked with (Turn) and as drawn - the same once it's there.</summary>
    private struct MetTurn {
        public Vector3 Turn, Drawn, Speed;
        public bool There;
        public bool On;          // (meeting it: not on its way back)
        public bool Out;         // (...and an arm holds the hand there: it's set out)
        public HandHold? For;    // (whose hand, and the spot on the skin at rest)
        public Vector3 Spot;
        public int Frame;
    }
    private readonly Dictionary<(nint Actor, int Side), MetTurn> metArms = new();

    /// <summary>What's left to draw once the hand's arm is posed: from one turn to the other.</summary>
    private readonly record struct MeetBack(Vector3 Axis, Vector3 UpperWay, Vector3 Turn, Vector3 Drawn);

    /// <summary>How the arm comes for a spot on it: <paramref name="along"/> it (0 its shoulder, 1 the elbow, 2 the wrist), and how
    /// far that looks to the front or outside (1), not to the inside or back (-1).</summary>
    private static Vector3 MeetPose(float along, float facing) =>
        Vector3.Lerp(MeetUpper * (MeetRamp(along, MeetFrom, MeetAll) * MeetRamp(facing, MeetFaceFrom, MeetFaceAll)), MeetFore, MeetRamp(along, MeetElbowFrom, MeetElbowAll));

    private static float MeetRamp(float x, float from, float to) => SmoothStep(Math.Clamp((x - from) / (to - from), 0, 1));

    /// <summary>...what of that an arm needs as the animation has it now: what's missing, and nothing held up, out or well bent.</summary>
    private static Vector3 MeetFor(Vector3 goal, Vector3 upperWay, Vector3 up, Vector3 front, float bent) {
        var down = Vector3.Dot(upperWay, -up);
        var ahead = MathF.Atan2(Vector3.Dot(upperWay, front), down) * 180 / MathF.PI;
        return new Vector3(MathF.Max(0, goal.X - MathF.Max(0, ahead)), Math.Clamp(goal.Y - MathF.Max(0, bent - MeetHangs), 0, MathF.Max(0, MeetBentMost - bent)), goal.Z) *
               (MeetRamp(down, MeetDownNone, MeetDownAll) * (1 - MeetRamp(bent, MeetBentAll, MeetBentNone)));
    }

    /// <summary>From a pair: how their other arm meets the hand - none sent (an older one, or it isn't met): not at all.</summary>
    private static Vector3 ReadMeet(JsonElement hold) =>
        hold.TryGetProperty("nm", out var a) && Vec(a, 0, 3) is { } v ? Vector3.Clamp(v, Vector3.Zero, MeetLimit) : default;

    /// <summary>The arm that comes to a hand on it, and how (<paramref name="goal"/>) - or is on its way back from that (none). -1: neither.
    /// Yours: noted with the hold, for the pairs.</summary>
    private unsafe int MetArm(nint actor, HandHold?[] set, hkaPose* pose, bool local, bool preview, bool afterKiss, out Vector3 goal) {
        goal = default;
        var met = -1;
        if(!preview && metArms.Count > 0)
            for(var side = 0; side < 2; side++)
                // (posed already this frame - the hands somebody else holds come after your own: only if it's one of those)
                if(metArms.TryGetValue((actor, side), out var was) && renderFrame - was.Frame <= 2 && (was.Frame != renderFrame || set[side] != null)) met = side;
        for(var side = 0; side < 2; side++) {
            if(set[side] is not { } hold) continue;
            var to = !hold.Releasing && hold.Actor == actor && set[1 - side] == null && met != side && !afterKiss ? Goal(hold, side) : default;
            if(local && !preview) hold.Meet = to;
            if(to == default) continue;
            goal = to;
            return 1 - side;
        }
        return met;

        Vector3 Goal(HandHold hold, int side) {
            if(!local && !preview) return hold.Meet != default && GoesTold(hold, actor) && ArmFree(actor, 1 - side) ? hold.Meet : default;
            if(!OnOtherArm(hold, side, out var cloud, out var spot)) return default;
            var to = MeetAt(cloud, spot, 1 - side);
            if(to == default || !Rebuilt(hold) || !ArmFree(actor, 1 - side)) return default;
            if(preview) return to;
            if(hold.MeetNot == spot.Rest) return default;
            // (come to it, and there's no arm for the hand even so: not for this spot)
            hold.MeetNot = metArms.TryGetValue((actor, 1 - side), out var was) && was.On && was.For == hold && was.Spot == spot.Rest &&
                armHands[side] is { State: Ape.ArmState.Refused } mine && mine.Hold == hold && mine.Frame >= renderFrame - 1 ? spot.Rest : null;
            return hold.MeetNot == null ? to : default;
        }

        // (a new hold's settled later in the frame, NewArmFor: asked ahead here, and left for it to settle)
        bool Rebuilt(HandHold hold) {
            if(!preview && hold.NewArm is { } settled) return settled;
            var kept = (hold.NewArm, hold.Told);
            hold.NewArm = null;
            var goes = NewArmFor(hold, actor, pose, true, false);
            (hold.NewArm, hold.Told) = kept;
            return goes;
        }
    }

    private static bool OnOtherArm(HandHold hold, int side, out SkinCloud cloud, out SkinVertex spot) {
        (cloud, spot) = (hold.ClickedCloud!, null!);
        if(cloud == null || hold.ClickedVertex < 0 || hold.ClickedVertex >= cloud.Vertices.Count || ZoneDef.All[hold.Zone].Kind != ZoneKind.Skin) return false;
        spot = cloud.Vertices[hold.ClickedVertex];
        // (up by the armpit and the shoulder it's mostly the chest's or the collarbone's skin, and still your arm)
        var share = 0f;
        for(var k = 0; k < spot.Bones.Length; k++) if(ArmOrHandSide(cloud.BoneNames[spot.Bones[k]]) == 1 - side) share += spot.Weights[k];
        return share > 0.3f;
    }

    /// <summary>How that arm comes for a point of its skin, whole degrees: just what the pairs are told.</summary>
    private static Vector3 MeetAt(SkinCloud cloud, SkinVertex v, int side) {
        var s = SideName[side];
        if(!cloud.Rest.TryGetValue($"j_ude_a_{s}", out var shoulder) || !cloud.Rest.TryGetValue($"j_ude_b_{s}", out var elbow) || !cloud.Rest.TryGetValue($"j_te_{s}", out var wrist)) return default;
        Vector3 upper = elbow.At - shoulder.At, fore = wrist.At - elbow.At;
        static float Share(Vector3 from, Vector3 way) => Math.Clamp(Vector3.Dot(from, way) / MathF.Max(way.LengthSquared(), 1e-6f), 0, 1);
        // (at rest +Z is the front, the arms out to the sides: their outside looks up there)
        var outside = SafeNormal(Vector3.Cross(Vector3.UnitZ, upper) * (side == 0 ? 1 : -1), Vector3.UnitY);
        var front = SafeNormal(Vector3.UnitZ - upper * (upper.Z / MathF.Max(upper.LengthSquared(), 1e-6f)), Vector3.UnitZ);
        var to = MeetPose(Share(v.Rest - shoulder.At, upper) + Share(v.Rest - elbow.At, fore), Vector3.Dot(SafeNormal(v.RestNormal, Vector3.Zero), front + outside) / MathF.Sqrt(2));
        return new(MathF.Round(to.X), MathF.Round(to.Y), MathF.Round(to.Z));
    }

    /// <summary>Whether nothing else poses this arm: only then it's this one's to move.</summary>
    private bool ArmFree(nint actor, int side) {
        if(Client.IsGPosing || phoneWeight.ContainsKey(actor) || kissWeight.ContainsKey(actor) || carryPosed.Contains(actor) || carryCarriers.Contains(actor) || BalloonDangles(actor) ||
           signWeight.ContainsKey(actor) || signArms.ContainsKey((actor, side)) || partners.TryGetValue(actor, out var held) && held[side] != null ||
           cuffs.ContainsKey(actor) || carryWeight.ContainsKey(actor) || leashFistPosed.ContainsKey((actor, side)) || frontArmWeight.GetValueOrDefault(actor) > 0) return false;
        if(SelfActor()?.Address == actor ? FightActive || petW > 0 || hands[side] != null : RemoteFor(actor)?.Fight is { } fight && (fight.In || fight.Down)) return false;
        foreach(var d in dpsNow) if(d.From == actor || d.On == actor) return false;
        foreach(var t in toyboxNow) if(t.Actor == actor && t.Toy.Side == side) return false;
        // (something in that hand, or it lies on a table, a wall: that's where it stays)
        return !(rpArms.TryGetValue((actor, side), out var carries) && carries.Weight > 0) && (LeanArms(actor) >> side & 1) == 0;
    }

    /// <summary>The arm turned to where the hand on it is worked out: where it'll be, or as it's drawn if the hand goes along.
    /// Gives what's to be put back for drawing (MeetDrawn) - null: it's drawn as it is now.</summary>
    private unsafe MeetBack? MeetHand(nint actor, Body body, hkaPose* pose, HandHold?[] set, int met, Vector3 goal, bool local, bool preview, Vector3 rootScale, float dt, HashSet<int> touched) {
        var s = SideName[met];
        if(!Read(pose, BoneIndex(body, pose, $"j_ude_a_{s}"), out var shoulder, out _) || !Read(pose, BoneIndex(body, pose, $"j_ude_b_{s}"), out var elbow, out _) ||
           !Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wrist, out _) || !MeetAxis(body, pose, out var up, out var front, out var axis)) return null;
        var upperWay = SafeNormal(elbow - shoulder, -up);
        var bent = MathF.Acos(Math.Clamp(Vector3.Dot(upperWay, SafeNormal(wrist - elbow, -up)), -1, 1)) * 180 / MathF.PI;
        var want = goal == default ? default : MeetFor(goal, upperWay, up, front, bent);
        // (the ghost: where the arm would be, nothing noted)
        if(preview) { TurnTo(want); return null; }

        var isNew = !metArms.TryGetValue((actor, met), out var now) || renderFrame - now.Frame > 2;
        // (somebody holds that hand, and your own hands are done this frame: from where the arm's drawn)
        if(!isNew && now.Frame == renderFrame) { TurnTo(now.Drawn); return null; }
        if(isNew) {
            now = default;
            // (those whose hold ended without a letting go: they'd keep its skin)
            foreach(var (who, old) in metArms) if(renderFrame - old.Frame > 2) metArms.Remove(who);
        }
        if(goal != default) {
            var hold = set[1 - met]!;
            var spot = local ? hold.ClickedCloud!.Vertices[hold.ClickedVertex].Rest : hold.ClickedRest ?? default;
            var near = now.For == hold && Vector3.Distance(now.Spot, spot) <= MeetNear;
            var last = !local && toldPeople.TryGetValue(actor, out var person) && person.Making.IsCompletedSuccessfully ? person.Making.Result.Sides[1 - met] : null;
            var seen = last != null && last.Frame >= renderFrame - 1;
            var shown = seen && last!.Hold == hold && last.Arm != null && !last.Off && last.Weight > 0;
            // (it lies on this arm already, sent on to a spot far off: it goes along all the same - moved to the new turn at once, it'd jump with the skin it's on)
            var lies = now.On && now.For == hold && (local ? armHands[1 - met] is { State: Ape.ArmState.Held } on && on.Hold == hold : shown);
            // (a hand lying there goes along with the arm, moved a bit too. One that's still to come: to where the arm will be)
            if(!isNew) now.There &= near || lies;
            else if(local) now.There = HandLies(hold);
            else {
                now.There = shown;
                // (not posed for a while, off the screen say, and the hand's there again at once: so is the arm)
                if(!seen && hold is { NewArm: true, Weight: >= 1 }) (now.Turn, now.Drawn, now.There) = (want, want, true);
            }
            // (it sets out once an arm holds the hand there: for many a spot none does, and it'd come and go for nothing)
            var holds = hold.Told is { IsNone: false } told && Vector3.Distance(told.Spot, spot) < MeetHeld;
            if(!now.On && !holds) (now.Turn, now.There) = (want, false);
            now.Out |= now.There || holds;
            if(!now.There && !near && !lies) now.Turn = want;
            // (none held it there with the arm hanging: looked for again now that it comes)
            if(local && !(now.On && near && now.Spot == spot) && armHands[1 - met] is { State: Ape.ArmState.Refused } refused && refused.Hold == hold) {
                refused.Slide.Release();
                refused.State = Ape.ArmState.None;
            }
            (now.On, now.For, now.Spot) = (true, hold, spot);
        } else now.On = now.Out = false;
        // (it's taken hold of something itself: back as it's drawn, nothing worked out ahead of that)
        if(set[met] != null) (now.Turn, now.There) = (now.Drawn, true);
        dt = Math.Clamp(dt, 0, 0.1f);
        var fade = MathF.Exp(-MeetSpring * dt);
        if(!now.There) now.Turn = want + (now.Turn - want) * fade;
        var to = !now.Out ? default : now.There ? want : now.Turn;
        var push = (now.Speed + (now.Drawn - to) * MeetSpring) * dt;
        now.Drawn = to + (now.Drawn - to + push) * fade;
        now.Speed = (now.Speed - push * MeetSpring) * fade;
        now.There |= Vector3.Distance(now.Drawn, now.Turn) < MeetThere;
        if(now.There) now.Turn = now.Drawn;
        if(goal == default && now.Turn.Length() < MeetThere && now.Drawn.Length() < MeetThere) { metArms.Remove((actor, met)); return null; }
        // (bent meanwhile by the animation)
        var room = MathF.Max(0, MeetBentMost - bent);
        (now.Turn.Y, now.Drawn.Y) = (MathF.Min(now.Turn.Y, room), MathF.Min(now.Drawn.Y, room));
        now.Frame = renderFrame;
        metArms[(actor, met)] = now;
        TurnTo(now.Turn);
        return now.Drawn != now.Turn ? new(axis, upperWay, now.Turn, now.Drawn) : null;

        void TurnTo(Vector3 turn) {
            MeetTurn(body, pose, met, axis, upperWay, default, turn, touched);
            MetSkin(actor, pose, met);
        }

        // (its arm held, and the spot - the arm not turned yet - by where the hand is)
        bool HandLies(HandHold hold) => armHands[1 - met] is { State: Ape.ArmState.Held } mine && mine.Hold == hold && skins.TryGetValue(actor, out var cloud) && cloud == hold.ClickedCloud &&
            SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[hold.ClickedVertex], out var at, out _) && Vector3.Distance(at * rootScale, mine.Slide.Spot) < MeetNear;
    }

    /// <summary>Whether the arm this hand was on is still on its way back (posed this frame): the hold's kept till it is.</summary>
    private bool MeetReturning(nint actor, int side) => metArms.TryGetValue((actor, 1 - side), out var met) && met.Frame == renderFrame;

    /// <summary>The hand's arm posed: this one as far as it's got.</summary>
    private unsafe void MeetDrawn(nint actor, Body body, hkaPose* pose, int met, in MeetBack back, HashSet<int> touched) {
        MeetTurn(body, pose, met, back.Axis, back.UpperWay, back.Turn, back.Drawn, touched);
        MetSkin(actor, pose, met);
    }

    /// <summary>The arm from one turn to another. <paramref name="upperWay"/>: which way the upper arm goes as animated.</summary>
    private static unsafe void MeetTurn(Body body, hkaPose* pose, int met, Vector3 axis, Vector3 upperWay, Vector3 from, Vector3 to, HashSet<int> touched) {
        var s = SideName[met];
        var upper = BoneIndex(body, pose, $"j_ude_a_{s}");
        if(from == to || !Read(pose, upper, out var shoulder, out _)) return;
        // (the elbow's helper goes half its bend, as the game has it)
        var (upperTo, foreTo, helperTo) = MeetTurns(met, axis, upperWay, to);
        var (upperFrom, foreFrom, helperFrom) = MeetTurns(met, axis, upperWay, from);
        var upperBy = upperTo * Quaternion.Conjugate(upperFrom);
        var foreBy = foreTo * Quaternion.Conjugate(foreFrom);
        RotateSubtree(body, pose, upper, shoulder, Quaternion.Normalize(upperBy), touched);
        var fore = BoneIndex(body, pose, $"j_ude_b_{s}");
        if(Read(pose, fore, out var elbow, out _)) RotateSubtree(body, pose, fore, elbow, Quaternion.Normalize(foreBy * Quaternion.Conjugate(upperBy)), touched);
        var helper = BoneIndex(body, pose, $"n_hhiji_{s}");
        if(helper >= 0 && Read(pose, helper, out var at, out _)) RotateSubtree(body, pose, helper, at, Quaternion.Normalize(helperTo * Quaternion.Conjugate(helperFrom) * Quaternion.Conjugate(foreBy)), touched);
    }

    /// <summary>What a turn makes of the upper arm, the forearm and the elbow's helper, each from how it's animated.</summary>
    private static (Quaternion Upper, Quaternion Fore, Quaternion Helper) MeetTurns(int met, Vector3 axis, Vector3 upperWay, Vector3 turn) {
        static Quaternion Round(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);
        var upper = Round(axis, turn.X);
        var inward = Round(Vector3.Transform(upperWay, upper), met == 0 ? turn.Z : -turn.Z);
        return (upper, inward * Round(axis, turn.Y) * upper, inward * Round(axis, turn.Y / 2) * upper);
    }

    /// <summary>That arm's skin, read already this frame maybe: again, as the arm is now.</summary>
    private unsafe void MetSkin(nint actor, hkaPose* pose, int met) {
        if(!skins.TryGetValue(actor, out var cloud) || !cloud.Done) return;
        var body = BodyFor(actor);
        for(var slot = 0; slot < cloud.BoneNames.Count; slot++) {
            if(ArmOrHandSide(cloud.BoneNames[slot]) != met) continue;
            if(slot < cloud.FrameStamp.Length) cloud.FrameStamp[slot] = -1;
            SkinBoneNow(body, pose, cloud, slot, out _);
        }
    }

    // ---- the drag of a hand on yourself

    private (HandHold? Hold, SkinCloud? Cloud, int Vertex, Vector2 Mouse, Vector2 Off, bool Met) metDrag;   // the spot it was last sent to: with the mouse where, and how far (px) that was from the spot; and whether an arm has come out from under the mouse since the drag began
    private Vector2 metMouse, metPick, metPicked;   // this frame's: the mouse, and where the skin's picked for it; and where the mouse was as it was last picked (lastPickMouse)

    /// <summary>Where the skin's picked for the mouse: right there - but with your other arm come to meet the hand, from the spot on it
    /// as it's drawn, on by what the mouse has moved since. So to the end of the drag, off that arm too: back at the mouse, the hand would jump.</summary>
    private Vector2 MeetMouse(Vector2 mouse) {
        metMouse = metPick = mouse;
        var hold = press is { Grabbing: true, Touch: { Releasing: false, OwnBody: true, NewArm: true } touch } ? touch
            : slideDown && metDrag.Hold is { Releasing: false } moved && (hands[0] == moved || hands[1] == moved) ? moved : null;
        if(hold == null) { metDrag = default; return mouse; }
        if(metDrag.Hold != hold) {
            metDrag = default;
            MeetChose(hold, hold.ClickedCloud, hold.ClickedVertex, mouse, mouse);
            return mouse;
        }
        metDrag.Met |= hold.Meet != default;
        // (dressed anew: sent to the same spot of the new skin - with the mouse still nothing else sends it)
        if(skins.TryGetValue(hold.Actor, out var cloud) && cloud.Done && cloud != metDrag.Cloud && metDrag.Cloud is { } was && (uint)metDrag.Vertex < (uint)was.Vertices.Count &&
           SkinNearest(cloud, was.Vertices[metDrag.Vertex].Rest, was.Vertices[metDrag.Vertex].RestNormal) is >= 0 and var same) {
            (metDrag.Cloud, metDrag.Vertex) = (cloud, same);
            (hold.SlideHit, hold.SlideTo, hold.SlideCloud) = (default, same, cloud);
        }
        if(metDrag.Met && cloud == metDrag.Cloud && SkinTarget(hold.Actor, metDrag.Vertex, out var at)) metPick = at.Screen + metDrag.Off + mouse - metDrag.Mouse;
        return metPick;
    }

    /// <summary>The hand's been sent to that spot: picked with the mouse there, at <paramref name="pick"/>.</summary>
    private void MeetChose(HandHold hold, SkinCloud? cloud, int vertex, Vector2 mouse, Vector2 pick) =>
        metDrag = (hold, cloud, vertex, mouse, SkinTarget(hold.Actor, vertex, out var at) ? pick - at.Screen : default, metDrag.Met && metDrag.Hold == hold);

    /// <summary>The mouse hasn't moved since: what's under it now came there by itself (this arm gone out from under it), and the hand stays.</summary>
    private bool MeetStill(HandHold hold) => metDrag.Hold == hold && Vector2.Distance(metMouse, metDrag.Mouse) < 2 * UiScale;

    /// <summary>What an arm's turned round to come forward: across the shoulders.</summary>
    private static unsafe bool MeetAxis(Body body, hkaPose* pose, out Vector3 up, out Vector3 front, out Vector3 axis) {
        up = front = axis = default;
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) || !Read(pose, BoneIndex(body, pose, "j_kubi"), out var neck, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) || !Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _)) return false;
        up = SafeNormal(neck - hips, Vector3.UnitY);
        var toLeft = SafeNormal(left - right - up * Vector3.Dot(left - right, up), Vector3.UnitX);
        front = Vector3.Cross(toLeft, up);
        axis = -toLeft;   // (down goes to the front round it)
        return true;
    }
}
