using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using Ape.Posing;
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
internal sealed partial class Arms {
    // how it comes, by the spot: along the arm (0 its shoulder, 1 the elbow, 2 the wrist) and which way the skin faces there
    // (turned so: the upper arm's front and outside, down to the elbow; the forearm and wrist. Measured: APE's `otherarm` bench. Then from where to where: along
    // the upper arm none of it to all of it, its facing the same - 0 is where front and outside end, its back and inside: as it hangs -, and along again
    // from the upper arm's over to the forearm's, whichever way it faces)
    private static readonly ArmPresentation MeetPose = new(new(45, 20, 0), new(45, 60, 30), new(.1f, .4f), new(0, .5f), new(1, 1.2f));
    private static readonly Vector3 MeetLimit = new(75, 110, 75);    // (the most taken from a pair)
    private const float MeetNear = 0.12f;                            // (m: a hand this close to its spot goes along with the arm, one further off to where it'll be)
    private const float MeetHeld = 0.17f;                            // (m at rest, from the spot asked for: the hand's held there, or beside it - not where it was sent from)
    private const float MeetThere = 0.2f;                            // (degrees: as good as there)

    /// <summary>An arm turned to meet a hand. Its Way has it as worked with (Turn) and as drawn - the same once it's there.</summary>
    private struct MetTurn {
        public ArmPresentHistory Way;
        public bool On;          // (meeting it: not on its way back)
        public bool Out;         // (...and an arm holds the hand there: it's set out)
        public HandHold? For;    // (whose hand, and the spot on the skin at rest)
        public Vector3 Spot;
        public int Frame;
    }
    private readonly Dictionary<(nint Actor, int Side), MetTurn> metArms = ByAddress.Map<(nint Actor, int Side), MetTurn>(k => k.Actor);

    /// <summary>What's left to draw once the hand's arm is posed: the arm as that was worked out with, and as it's drawn.</summary>
    internal readonly record struct MeetBack(MeetMoves Worked, MeetMoves Drawn);
    internal readonly record struct MeetMoves(ReachMove Upper, ReachMove Fore, ReachMove Helper) {
        internal MeetMoves(ReadOnlySpan<ReachMove> moves) : this(moves[0], moves[1], moves[2]) { }
    }

    /// <summary>From a pair: how their other arm meets the hand - none sent (an older one, or it isn't met): not at all.</summary>
    internal static Vector3 ReadMeet(JsonElement hold) =>
        hold.TryGetProperty("nm", out var a) && Vec(a, 0, 3) is { } v ? Vector3.Clamp(v, Vector3.Zero, MeetLimit) : default;

    /// <summary>The arm that comes to a hand on it, and how (<paramref name="goal"/>) - or is on its way back from that (none). -1: neither.
    /// Yours: noted with the hold, for the pairs.</summary>
    internal unsafe int MetArm(nint actor, Holds.Slots set, PoseView pose, bool local, bool preview, bool afterKiss, out Vector3 goal) {
        goal = default;
        var met = -1;
        if(!preview && metArms.Count > 0)
            for(var side = 0; side < 2; side++)
                // (posed already this frame - the hands somebody else holds come after your own: only if it's one of those)
                if(metArms.TryGetValue((actor, side), out var was) && renderFrame - was.Frame <= 2 && (was.Frame != renderFrame || set[side] != null)) met = side;
        for(var side = 0; side < 2; side++) {
            if(set[side] is not { } hold) continue;
            var to = !hold.Releasing && hold.Actor == actor && set[1 - side] == null && met != side && !afterKiss ? Goal(hold, side) : default;
            if(local && !preview) hold.Arm.Meet = to;
            if(to == default) continue;
            goal = to;
            return 1 - side;
        }
        return met;

        Vector3 Goal(HandHold hold, int side) {
            if(!local && !preview) return hold.Arm.Meet != default && GoesTold(hold, actor) && needs.Free(actor, 1 - side) ? hold.Arm.Meet : default;
            if(!OnOtherArm(hold, side, out var cloud, out var spot)) return default;
            var to = MeetAt(cloud, spot, 1 - side);
            if(to == default || !Rebuilt(hold) || !needs.Free(actor, 1 - side)) return default;
            if(preview) return to;
            if(hold.Arm.MeetNot == spot.Rest) return default;
            // (come to it, and there's no arm for the hand even so: not for this spot)
            hold.Arm.MeetNot = metArms.TryGetValue((actor, 1 - side), out var was) && was.On && was.For == hold && was.Spot == spot.Rest &&
                armHands[side] is { State: Ape.ArmState.Refused, Tips: null } mine && mine.Hold == hold && mine.Frame >= renderFrame - 1 ? spot.Rest : null;
            return hold.Arm.MeetNot == null ? to : default;
        }

        // (a new hold's settled later in the frame, NewArmFor: asked ahead here, and left for it to settle)
        bool Rebuilt(HandHold hold) {
            if(!preview && hold.Arm.NewArm is { } settled) return settled;
            var kept = (hold.Arm.NewArm, hold.Arm.Told);
            hold.Arm.NewArm = null;
            var goes = NewArmFor(hold, actor, pose, true, false);
            (hold.Arm.NewArm, hold.Arm.Told) = kept;
            return goes;
        }
    }

    private static bool OnOtherArm(HandHold hold, int side, out SkinCloud cloud, out SkinVertex spot) {
        (cloud, spot) = (hold.Spot.ClickedCloud!, null!);
        if(cloud == null || hold.Spot.ClickedVertex < 0 || hold.Spot.ClickedVertex >= cloud.Vertices.Count || ZoneDef.All[hold.Zone].Kind != ZoneKind.Skin) return false;
        spot = cloud.Vertices[hold.Spot.ClickedVertex];
        // (up by the armpit and the shoulder it's mostly the chest's or the collarbone's skin, and still your arm)
        var share = 0f;
        for(var k = 0; k < spot.Bones.Length; k++) if(ArmOrHandSide(cloud.BoneNames[spot.Bones[k]]) == 1 - side) share += spot.Weights[k];
        return share > 0.3f;
    }

    /// <summary>How that arm comes for a point of its skin, whole degrees: just what the pairs are told.</summary>
    private static Vector3 MeetAt(SkinCloud cloud, SkinVertex v, int side) {
        var s = SideName[side];
        if(!cloud.Rest.TryGetValue($"j_ude_a_{s}", out var shoulder) || !cloud.Rest.TryGetValue($"j_ude_b_{s}", out var elbow) || !cloud.Rest.TryGetValue($"j_te_{s}", out var wrist)) return default;
        return ArmPlacer.Presentation(shoulder.At, elbow.At, wrist.At, v.Rest, v.RestNormal, side == 0 ? MotionSide.Left : MotionSide.Right, MeetPose);
    }

    /// <summary>The arm turned to where the hand on it is worked out: where it'll be, or as it's drawn if the hand goes along.
    /// Gives what's to be put back for drawing (MeetDrawn) - null: it's drawn as it is now.</summary>
    internal unsafe MeetBack? MeetHand(nint actor, Body body, PoseView pose, Holds.Slots set, int met, Vector3 goal, bool local, bool preview, Vector3 rootScale, float dt, HashSet<int> touched, SkinNow skinNow) {
        if(ArmBonesOf(body, pose, met) is not { } arm || !ReadArm(pose, arm, out var hangs, out _) || !MeetChest(body, pose, out var chest)) return null;
        hangs = hangs with { Chest = chest };
        // (the ghost: where the arm would be, nothing noted)
        if(preview) {
            var there = Wanted();
            TurnTo(ref there, false, 0);
            return null;
        }

        var isNew = !metArms.TryGetValue((actor, met), out var now) || renderFrame - now.Frame > 2;
        // (somebody holds that hand, and your own hands are done this frame: from where the arm's drawn)
        if(!isNew && now.Frame == renderFrame) {
            var drawn = now.Way with { Turn = now.Way.Drawn, There = true };
            TurnTo(ref drawn, now.Out, 0);
            return null;
        }
        if(isNew) {
            now = default;
            // (those whose hold ended without a letting go: they'd keep its skin)
            foreach(var (who, old) in metArms) if(renderFrame - old.Frame > 2) metArms.Remove(who);
        }
        if(goal != default) {
            var hold = set[1 - met]!;
            var spot = local ? hold.Spot.ClickedCloud!.Vertices[hold.Spot.ClickedVertex].Rest : hold.Spot.ClickedRest ?? default;
            var near = now.For == hold && Vector3.Distance(now.Spot, spot) <= MeetNear;
            var last = !local && toldPeople.TryGetValue(actor, out var person) && person.Making.IsCompletedSuccessfully ? person.Making.Result.Sides[1 - met] : null;
            var seen = last != null && last.Frame >= renderFrame - 1;
            var shown = seen && last!.Hold == hold && last.Arm != null && !last.Off && last.Weight > 0;
            // (it lies on this arm already, sent on to a spot far off: it goes along all the same - moved to the new turn at once, it'd jump with the skin it's on)
            var lies = now.On && now.For == hold && (local ? armHands[1 - met] is { Has: true } on && on.Hold == hold : shown);
            // (a hand lying there goes along with the arm, moved a bit too. One that's still to come: to where the arm will be)
            if(!isNew) now.Way.There &= near || lies;
            else if(local) now.Way.There = HandLies(hold);
            else {
                now.Way.There = shown;
                // (not posed for a while, off the screen say, and the hand's there again at once: so is the arm)
                if(!seen && hold is { Arm.NewArm: true, Weight: >= 1 }) now.Way = Wanted();
            }
            // (it sets out once an arm holds the hand there: for many a spot none does, and it'd come and go for nothing)
            var holds = hold.Arm.Told is { IsNone: false } told && Vector3.Distance(local ? told.DrawnSpot : told.Spot, spot) < MeetHeld;
            var anew = new ArmPresentHistory { Drawn = now.Way.Drawn, Speed = now.Way.Speed };   // (worked with where it'll be, at once)
            if(!now.On && !holds) now.Way = anew;
            now.Out |= now.Way.There || holds;
            if(!now.Way.There && !near && !lies) now.Way = anew;
            // (none held it there with the arm hanging: looked for again now that it comes)
            if(local && !(now.On && near && now.Spot == spot) && armHands[1 - met] is { State: Ape.ArmState.Refused } refused && refused.Hold == hold) refused.Anew();
            (now.On, now.For, now.Spot) = (true, hold, spot);
        } else now.On = now.Out = false;
        // (it's taken hold of something itself: back as it's drawn, nothing worked out ahead of that)
        if(set[met] != null) now.Way = now.Way with { Turn = now.Way.Drawn, There = true };
        now.Frame = renderFrame;
        var back = TurnTo(ref now.Way, now.Out, dt);
        if(back == null && goal == default) metArms.Remove((actor, met)); else metArms[(actor, met)] = now;
        return now.Way.Drawn != now.Way.Turn ? back : null;

        // (as good as there, with where that is)
        ArmPresentHistory Wanted() {
            var to = new ArmPresentHistory();
            Span<ReachMove> moves = stackalloc ReachMove[6];
            ArmPlacer.Present(hangs, goal, false, false, 0, ref to, moves[..3], moves[3..], arm);
            return to with { Drawn = to.Turn, There = true };
        }

        // Gives how it's turned now and how it's to be drawn. (On its way back it's left as animated once it's as good as there.)
        MeetBack? TurnTo(ref ArmPresentHistory way, bool comes, float seconds) {
            Span<ReachMove> moves = stackalloc ReachMove[6];
            if(!ArmPlacer.Present(hangs, goal, way.There, comes, seconds, ref way, moves[..3], moves[3..], arm) ||
               goal == default && way.Turn.Length() < MeetThere && way.Drawn.Length() < MeetThere) return null;
            var worked = new MeetMoves(moves[..3]);
            MeetTurn(body, pose, worked, touched);
            MetSkin(actor, pose, met, skinNow);
            return new(worked, new(moves[3..]));
        }

        // (its arm held, and the spot - the arm not turned yet - by where the hand is)
        bool HandLies(HandHold hold) => armHands[1 - met] is { Has: true } mine && mine.Hold == hold && Skin(actor) is { } cloud && cloud == hold.Spot.ClickedCloud &&
            skinNow.SkinPointNow(BodyFor(actor), pose, cloud, cloud.Vertices[hold.Spot.ClickedVertex], out var at, out _) && Vector3.Distance(at * rootScale, mine.Spot) < MeetNear;
    }

    /// <summary>Whether the arm this hand was on is still on its way back (posed this frame): the hold's kept till it is.</summary>
    internal bool MeetReturning(nint actor, int side) => metArms.TryGetValue((actor, 1 - side), out var met) && met.Frame == renderFrame;

    /// <summary>The hand's arm posed: this one as far as it's got.</summary>
    internal unsafe void MeetDrawn(nint actor, Body body, hkaPose* pose, int met, in MeetBack back, HashSet<int> touched) {
        // (undone from its end up: each joint's back where it was turned)
        static ReachMove Undo(in ReachMove move) => move with { Rotation = Quaternion.Conjugate(move.Rotation) };
        PutMove(body, pose, Undo(back.Worked.Helper), touched);
        PutMove(body, pose, Undo(back.Worked.Fore), touched);
        PutMove(body, pose, Undo(back.Worked.Upper), touched);
        MeetTurn(body, pose, back.Drawn, touched);
        MetSkin(actor, pose, met, skinNow);
    }

    private static unsafe void MeetTurn(Body body, PoseView pose, in MeetMoves moves, HashSet<int> touched) {
        PutMove(body, pose, moves.Upper, touched);
        PutMove(body, pose, moves.Fore, touched);
        PutMove(body, pose, moves.Helper, touched);   // (the elbow's helper goes half its bend, as the game has it. None: no bone, nothing turned)
    }

    /// <summary>That arm's skin, read already this frame maybe: again, as the arm is now.</summary>
    private static unsafe void MetSkin(nint actor, PoseView pose, int met, SkinNow skinNow) {
        if(Skin(actor) is not { } cloud) return;
        var body = BodyFor(actor);
        skinNow.Forget(actor, met);
        for(var slot = 0; slot < cloud.BoneNames.Count; slot++) if(ArmOrHandSide(cloud.BoneNames[slot]) == met) skinNow.SkinBoneNow(body, pose, cloud, slot, out _);
    }

    /// <summary>How the body's turned from upright and facing ahead, by the hips, the neck and the shoulders: an arm comes forward of that.</summary>
    private static unsafe bool MeetChest(Body body, PoseView pose, out Quaternion chest) {
        chest = default;
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) || !Read(pose, BoneIndex(body, pose, "j_kubi"), out var neck, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) || !Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _)) return false;
        var up = SafeNormal(neck - hips, Vector3.UnitY);
        var toLeft = SafeNormal(left - right - up * Vector3.Dot(left - right, up), Vector3.UnitX);
        chest = TurnFrame(Vector3.UnitZ, Vector3.UnitY, Vector3.Cross(toLeft, up), up);
        return true;
    }
}
