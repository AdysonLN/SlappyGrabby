using System;
using System.Numerics;
using Ape.Posing;
using static GrabbySlappy.LeanFingers;

namespace GrabbySlappy;

public sealed partial class Plugin {
    /// <summary>What a body that leans on them, or sways, is told of the rest (StandingBody).</summary>
    private unsafe StandingBody MakeStandingBody() => new(pairs.ByCode, leans, tipsiness, crouching, passedOut, scene, overlay, new() {
        Me = () => SelfActor()?.Address ?? 0, Pair = pairs.For, Leashed = leashes.LeashedBy, Busy = phoneBodies.CrowdBusy, Kissed = kissing.InPose, Carried = scene.InCarryPose,
        Phones = phoneBodies.InPhonePose, AtLips = propHands.RpAtLips, Holds = () => holds.HandBusy(0) || holds.HandBusy(1), Looks = () => Environment.TickCount64 - leanView.LastLook < 500, Slides = () => leans.Slid == (SelfActor()?.Address ?? 0) ? leans.LeanSide() : -1,
        Lies = (who, side) => propHands.RpArmOf(who, side) is { } arm && arm.Weight > .45f && arm.Type.StartsWith("lean", StringComparison.Ordinal),
        Leg = (who, side) => legHandles.LegWanted(who, side), LegsBack = () => legHandles.ResetPoses(), LegDragged = () => legHandles.FootDragged(), TakeStance = stances.Take,
        HeelsLift = stances.HeelsLiftModel, Skin = leanView.LeanSkinOf, Posed = kissBones.KissDone,
    }, () => RpClock);

    // How the fingers of a hand that lies down close, degrees, each link past the one before it (the first: from straight along the palm).
    private static readonly FingerClosing LeanCloses = new(Low: new(-14, 5, 2), High: new(56, 82, 46), Step: new(2.5f, 3, 4),
        Feel: new(16, 14, 6), Free: new(34, 16), Unseen: new(14, 7));   // (Unseen: past the last that's seen of it, it may go on: hardly bent)

    /// <summary>How far each finger closes before it's on something. points, facing: in the hand's own frame (x along the fingers, y out of the palm,
    /// z to the thumb), in palm lengths.</summary>
    internal static float[] LeanFingers(RpHandForm hand, Vector3[] points, Vector3[] facing) {
        if(points.Length < 12) return LeanHand.Flat();
        var bends = LeanHand.Loose();
        var seen = new SeenPoints(points, facing, .447214f, .161245f);
        FingerMeasure Its(int finger) => new(hand.Root[finger], new(hand.Part[finger, 0], hand.Part[finger, 1], hand.Part[finger, 2]), default, hand.Three);
        for(var f = 1; f < 5; f++)
            if(HandShapes.Close(Its(f), LeanFan[f], LeanCloses, RpHandForm.Skin, seen, out var bend)) (bends[f * 3 - 2], bends[f * 3 - 1], bends[f * 3]) = (bend.Degrees.X, bend.Degrees.Y, bend.Degrees.Z);
        var (one, two) = LeanThumb(0);
        if(HandShapes.LayThumb(Its(0), one, two, new(-24, 34, 3), .07f, seen) is { } rise) bends[0] = rise;
        return bends;
    }

    /// <summary>(As it's posed) the elbow's way, turned up and out as far as keeps the forearm off what the hand lies on: a high bar's edge, a table you're
    /// low at. All in the body's own space.</summary>
    private Vector3 LeanElbow(nint who, int side, Body body, PoseView pose, Vector3 spot, Vector3 pole) {
        if(leans.At(who, side) is not { } lean || !Root(who, out var rootAt, out var rootTurn, out var rootScale) ||
           ArmBonesOf(body, pose, side) is not { } arm || !ReadArm(pose, arm, out var now, out var collar)) return pole;
        var line = spot - now.Shoulder;
        var want = lean.Elbow;
        if(want == 0 && lean.Thick <= 0 && line.Length() > .01f && !lean.Going) {
            // The same lengths and fold as the arm about to be posed, after the collar has lifted.
            var hang = HangOf(now, collar);
            var placed = ArmPlacer.Bend(arm, hang, spot, pole, Quaternion.Identity);
            if(!placed.Found) return pole;
            // A hint nearly along the arm leaves the choice of side to APE. Swing from that side too.
            pole = SafeNormal(placed.Arm.Off, pole);
            var scale = MathF.Max(rootScale.Y, .05f);
            var back = Quaternion.Inverse(rootTurn);
            // (a table's: from its front edge on. Up a wall: all of it)
            var way = MathF.Abs(lean.Out.Y) > .5f ? Vector3.Transform(lean.Way, back) : default;
            want = ArmPlacer.EdgeSwing(hang, spot, pole, Vector3.Transform(lean.At - rootAt, back) / rootScale, Vector3.Transform(lean.Out, back), way,
                MathF.Max(.02f, (lean.Keep - LeanClear * scale) / scale), arm.Left ? MotionSide.Left : MotionSide.Right, HandPlace.Arm);
        }
        lean.SwingBy((want - lean.Swing) * (1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 9)));
        return MathF.Abs(lean.Swing) < .003f ? pole : Vector3.Transform(pole, (now with { Wrist = spot }).SwingTurn(arm, lean.Swing * 180 / MathF.PI));
    }
}
