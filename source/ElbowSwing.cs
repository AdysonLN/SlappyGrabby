using System;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A plain hold's elbow (a hand on the skin, breasts, butt - not the penis grip, fingering or holding hands): swung round the
// shoulder-to-wrist line from the way it has (the animation's, the example poses'), so the wrist can turn the hand onto the
// spot and the arm stays out of the torsos - yours and, a hand on someone, theirs. Measured 2026-12-20: picked afresh each
// frame from steps 14 degrees apart, the elbow hopped up to 86 degrees and back (a hand on the face shook), and nothing kept
// the arm out of the body (reaching across yourself it went 10 cm through the chest). Here the swing is kept on the hold:
// searched round where it is, going somewhere else only for a clearly better way, and moved there at a steady pace.
// And whether the arm can get there at all is worked out first, from the spot and the body alone: a spot it can't is let go
// of (Hands.cs) - before, by the shoulder as posed, a hand on your own back let go and took hold again every few seconds.
// The working out is ArmReach.cs (no game in it - tests/ArmReach runs it); here the bones are read for it.
public sealed partial class Plugin {
    private readonly ArmAsk swingAsk = new();
    private Func<Vector3, float>? torsoGapOf;

    private static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b) => ArmReaching.SegmentDistance(p, a, b);

    /// <summary>Whether this frame's arm (<see cref="ElbowSwingFor"/> has read it) reaches another aim than the one it's
    /// posed for: its wrist there, the hand turned so - the hand's turn as meant (the posed one's eased toward it), or a
    /// spot the hand's asked to slide to.</summary>
    private ArmReached AimReach(Vector3 wristTarget, Vector3 fingerWay, Vector3 palmFace, float armNear, float armFar, Vector3 pole) {
        var ask = swingAsk;
        var (dir, d, near, fingers, face) = (ask.Dir, ask.D, ask.Short, ask.FingerWay, ask.PalmFace);
        ask.Aim(wristTarget, armNear, armFar);
        ask.FingerWay = fingerWay;
        ask.PalmFace = palmFace;
        var reach = ArmReaching.Reach(ask, pole);
        (ask.Dir, ask.D, ask.Short, ask.FingerWay, ask.PalmFace) = (dir, d, near, fingers, face);
        return reach;
    }

    /// <summary>A torso as a capsule round its spine (Instant Pose's CapsuleBody: the hips to the chest bone, 0.6 of half the
    /// shoulders' width thick), in your model space through <paramref name="toMine"/>.</summary>
    private unsafe void AddTorsoCapsule(hkaPose* pose, Body body, Func<Vector3, Vector3> toMine) {
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) || !Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) || !Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _)) return;
        var radius = 0.6f * Vector3.Distance(toMine(left), toMine(right)) / 2;
        if(float.IsFinite(radius) && radius > 0.01f && radius < 1f) swingAsk.Capsules.Add((toMine(hips), toMine(chest), radius));
    }

    private static readonly string[][] ArmCapsuleBones = { new[] { "j_ude_a_l", "j_ude_b_l" }, new[] { "j_ude_a_r", "j_ude_b_r" } };

    /// <summary>
    /// A body as the capsules fitted to its skin (SkinSurfaceGame.cs BuildSurface: the pelvis, spine, neck, head, legs and
    /// arms), each through its bone as it is now, into your model space through <paramref name="toMine"/> - only the ones
    /// the arm can get to (nearer its shoulder than the arm is long). <paramref name="skipArm"/>: the reaching arm's own,
    /// on its own body (0 left, 1 right; -1 none) - it's the arm itself. The one the hand rests on stays: near the hand the
    /// model counts a torso less and less (none at the wrist, ArmReach.cs Depth), as it does every capsule. False: no
    /// surface or no capsules (the torso's one capsule then).
    /// </summary>
    private unsafe bool AddBodyCapsules(nint who, hkaPose* pose, Func<Vector3, Vector3> toMine, int skipArm) {
        if(!skins.TryGetValue(who, out var cloud) || cloud.Surface == null) return false;
        var capsules = cloud.Capsules;   // (read once: a build may replace them meanwhile)
        if(capsules.Length == 0) return false;
        var body = BodyFor(who);
        var ask = swingAsk;
        var grow = Vector3.Distance(toMine(Vector3.UnitX), toMine(Vector3.Zero));
        var most = ask.Upper + ask.Fore + MathF.Max(ask.UpperR, ask.ForeR);
        var skip = skipArm is 0 or 1 ? ArmCapsuleBones[skipArm] : null;
        foreach(var c in capsules) {
            if(skip != null && c.Bone < cloud.BoneNames.Count && Array.IndexOf(skip, cloud.BoneNames[c.Bone]) >= 0) continue;
            if(!CapsuleNow(body, pose, cloud, c, out var a, out var b, out var r)) continue;
            (a, b, r) = (toMine(a), toMine(b), r * grow);
            if(SegmentDistance(ask.Shoulder, a, b) - r > most) continue;
            ask.Capsules.Add((a, b, r));
        }
        return true;
    }

    /// <summary>The elbow's way (square to <paramref name="dir"/>) as the hold keeps it - see above; <paramref name="pole"/>
    /// is the way it'd have (a small price for going off it). The way's kept in the chest's frame (<paramref name="chestTurn"/>),
    /// not as a swing off <paramref name="pole"/>: that moves from frame to frame. <paramref name="distance"/>: how far from the
    /// shoulder the wrist is wanted (<paramref name="d"/>: as near as the arm gets, no nearer than <paramref name="armNear"/>).
    /// <paramref name="skinTorso"/>: your torso's skin points (Avoid the body on), else the capsules. Also notes on the hold
    /// whether the arm reaches the spot at all (ReachScore, ReachOut) - with the hand turned as meant
    /// (<paramref name="meantWrist"/>, <paramref name="meantFingers"/>, <paramref name="meantFace"/>), not as it's eased there:
    /// by the eased turn, the answer came a third of a second after the spot - measured, a hand slid to its own shoulder.</summary>
    private unsafe Vector3 ElbowSwingFor(HandHold hold, nint actor, Body body, hkaPose* pose, int side, int upper, int fore, Vector3 shoulder, Vector3 dir, float d, float distance,
        float armNear, float armFar, float upperLength, float foreLength, Vector3 fingerWay, Vector3 palmFace, Vector3 meantWrist, Vector3 meantFingers, Vector3 meantFace,
        Vector3 pole, Vector3 lastPole, Quaternion chestTurn, bool skinTorso, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, float dt) {
        using var timing = Time("hands: elbow swing");
        var ask = swingAsk;
        ask.Shoulder = shoulder;
        ask.Dir = dir;
        ask.D = d;
        ask.Short = MathF.Max(0, armNear - distance);
        ask.Upper = upperLength;
        ask.Fore = foreLength;
        ask.FingerWay = fingerWay;
        ask.PalmFace = palmFace;
        ask.UpperR = ArmRadius * config.ArmClearance;
        ask.ForeR = ForearmRadius * config.ArmClearance;
        ask.ShoulderZone = ShoulderZone;
        ask.TouchAllowed = TouchAllowed;
        ask.ShoulderRoom = JointLimitRoom;
        ask.Capsules.Clear();
        ask.SkinGap = skinTorso ? torsoGapOf ??= TorsoGap : null;
        if(!skinTorso) {
            // (with the mesh's surface: the capsules fitted to it, yours and theirs; a body without them yet, the torso's one)
            var fitted = config.SurfaceSkin;
            if(!fitted || !AddBodyCapsules(actor, pose, p => p, side)) AddTorsoCapsule(pose, body, p => p);
            if(hold.Actor != actor && ObjectAlive(hold.Actor) && Pose(hold.Actor, out _) is var theirPose && theirPose != null && theirPose->ModelInSync != 0 &&
               Root(hold.Actor, out var tAt, out var tTurn, out var tScale)) {
                var back = Quaternion.Inverse(rootTurn);
                Vector3 TheirsToMine(Vector3 p) => Vector3.Transform(tAt + Vector3.Transform(p * tScale, tTurn) - rootAt, back) / rootScale;
                if(!fitted || !AddBodyCapsules(hold.Actor, theirPose, TheirsToMine, -1)) AddTorsoCapsule(theirPose, HandBody(hold.Actor), TheirsToMine);
            }
        }
        // the shoulder's range: its rest turn, its parent's turn now, and the upper arm's own frame (along it, its elbow's inside)
        var limitEntry = Array.FindIndex(JointLimitTable, e => e.Bone == $"j_ude_a_{SideName[side]}");
        var parent = upper >= 0 && upper < pose->Skeleton->ParentIndices.Length ? pose->Skeleton->ParentIndices[upper] : (short)-1;
        var front = ElbowFront(pose, upper, fore) * (config.ElbowFlip ? -1 : 1);
        ask.ShoulderRange = limitEntry >= 0 && parent >= 0 && fore >= 0 && upper < pose->Skeleton->ReferencePose.Length && fore < pose->Skeleton->ReferencePose.Length &&
            Read(pose, parent, out _, out ask.CollarTurn);
        if(ask.ShoulderRange) {
            var (_, twistMin, twistMax, bendMin, bendMax) = JointLimitTable[limitEntry];
            ask.ShoulderBox = new JointBox(twistMin, twistMax, bendMin, bendMax);
            var r = pose->Skeleton->ReferencePose[upper].Rotation;
            ask.UpperRest = Quaternion.Normalize(new Quaternion(r.X, r.Y, r.Z, r.W));
            var t = pose->Skeleton->ReferencePose[fore].Translation;
            ask.AlongLocal = SafeNormal(new Vector3(t.X, t.Y, t.Z), Vector3.Zero);
            ask.FrontLocal = front;
            ask.ShoulderRange = ask.AlongLocal != Vector3.Zero;
        }
        // (the way the chest faces, as animated: an upper arm never points far back from it)
        ask.Forward = Vector3.Zero;
        var chestBone = BoneIndex(body, pose, "j_sebo_c");
        if(chestBone >= 0 && Read(pose, chestBone, out _, out var chestNow))
            ask.Forward = SafeNormal(Vector3.Transform(Vector3.UnitZ, Quaternion.Normalize(chestNow * Quaternion.Inverse(RestTurn(pose, chestBone)))), Vector3.Zero);
        // the wrist: the hand as it hangs off the forearm now (its rest turn on the animated forearm), seen from the elbow's hinge
        ask.WristModel = false;
        if(Read(pose, upper, out _, out var upperTurnNow) && Read(pose, fore, out var elbowNow, out _) && Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wristNow, out _) &&
           PalmNormal(body, pose, side, out var normalNow, out var fingersNow, out _))
            ask.Hand(elbowNow, wristNow, Vector3.Transform(front, upperTurnNow), fingersNow, normalNow);
        // can the arm get there at all? (not a slap's swing or a tap - over in a moment, the hand never rests there - nor
        // what's never let go of for it: leaning in to a kiss, a test hold; a pair's arm some way off: as last worked out)
        if(hold.Slap || hold.Pat || hold.Test || (kissWeight.TryGetValue(actor, out var kissW) && kissW > 0.01f)) { hold.ReachScore = 0; hold.ReachOut = false; }
        else if(!handsCheapNow) {
            var reach = AimReach(meantWrist, meantFingers, meantFace, armNear, armFar, pole);
            hold.ReachScore = reach.Score;
            var wasOut = hold.ReachOut;
            hold.ReachOut = wasOut ? reach.Score > ArmReaching.CalmUnder : reach.Score > ArmReaching.OutPast;
            if(hold.ReachOut && !wasOut) hold.ReachWhy = ArmReaching.Why(ask, reach);
        }
        var step = ArmReaching.Follow(ask, ref hold.ElbowWay, pole, lastPole, chestTurn, hold.Weight, hold.Releasing || hold.Away, handsCheapNow, hold.ReachOut, dt);
        hold.ElbowSwing = step.Off;
        hold.ShoulderGuess = step.Shoulder;
        hold.SwingFrame = renderFrame;
        hold.ElbowSwingCost = step.Cost;
        hold.ElbowSwingParts = step.Parts;
        return step.Pole;
    }
}
