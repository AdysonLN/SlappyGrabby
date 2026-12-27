using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// The arm as the game's own arms move it, measured over its 262 emote loops (c0101): how the hand's roll is shared
// along the forearm, how far the hand turns and bends at the wrist, what the elbow and shoulder helper bones do.
// Ranges are for the left arm; the right arm is its mirror (its roll and its bend across the hinge change sign).
public sealed partial class Plugin {
    private const float ArmDeg = MathF.PI / 180;
    // the hand's roll round the forearm and its bend at the wrist (about the elbow's hinge axis / across it), off its
    // rest against the forearm: the game's 0.5 .. 99.5 % and 8 degrees
    private const float ArmRollMin = -120.8f * ArmDeg, ArmRollMax = 82.1f * ArmDeg;
    private const float ArmBendHingeMin = -55.6f * ArmDeg, ArmBendHingeMax = 61.7f * ArmDeg;
    private const float ArmBendAcrossMin = -56.2f * ArmDeg, ArmBendAcrossMax = 63.1f * ArmDeg;
    private const float ArmRollGapBand = 20f * ArmDeg;     // (a roll round the back: the end it was at, till this far past the gap's middle)
    // the forearm's wrist helper (n_hte) takes this much of the hand's roll; the elbow's (n_hhiji) turns back half the
    // elbow's bend (the game: 0.49 and -0.50, r2 0.99 and 1.00; its forearm bone never rolls)
    private const float ArmWristHelperShare = 0.49f, ArmElbowHelperShare = -0.5f;
    // the shoulder's helper (n_hkata) about its own X, from the upper arm's twist and bend off rest (degrees; the game's
    // fit, r2 0.81): twist, bend Y, bend Z, constant - and the range it stays in
    private static readonly float[] ArmShoulderHelperLeft = { -0.404f, -0.281f, -0.118f, 8.05f }, ArmShoulderHelperRight = { -0.365f, -0.347f, 0.068f, -8.21f };
    private static readonly Vector2 ArmShoulderHelperRangeLeft = new(-59f, 78f), ArmShoulderHelperRangeRight = new(-79f, 53f);

    /// <summary>The elbow's hinge axis for an arm bent as a hinge: square to the arm's plane (near straight: from the
    /// elbow's way off the reach), turned as the game's elbow (its own Z) is at rest.</summary>
    private static Vector3 ArmHinge(Vector3 shoulder, Vector3 elbow, Vector3 wrist) {
        var up = SafeNormal(elbow - shoulder, -Vector3.UnitY);
        var fo = SafeNormal(wrist - elbow, up);
        var n = Vector3.Cross(up, fo);
        if(n.Length() < 0.05f) {
            var r = SafeNormal(wrist - shoulder, up);
            var off = elbow - shoulder - r * Vector3.Dot(elbow - shoulder, r);
            n = Vector3.Cross(r, off);
        }
        return -SafeNormal(n, Vector3.UnitZ);
    }

    /// <summary>A turn of the hand (model space, off its rest against the forearm) as its roll round the forearm and its
    /// bend at the wrist (about the hinge axis, and across it), radians, as for the left arm.</summary>
    private static void ArmWristParts(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Quaternion turn, int side, out float roll, out float bendHinge, out float bendAcross) {
        var axis = SafeNormal(wrist - elbow, -Vector3.UnitY);
        roll = 2 * MathF.Atan2(Vector3.Dot(new Vector3(turn.X, turn.Y, turn.Z), axis), turn.W);
        roll = WrapAngle(roll);
        var swing = Quaternion.Normalize(turn * Quaternion.Inverse(Quaternion.CreateFromAxisAngle(axis, roll)));
        var bend = RotationVector(swing);
        var n = ArmHinge(shoulder, elbow, wrist);
        bendHinge = Vector3.Dot(bend, n);
        bendAcross = Vector3.Dot(bend, Vector3.Cross(axis, n));
        if(side == 1) { roll = -roll; bendAcross = -bendAcross; }
    }

    /// <summary>The hand's turn held inside what the game's arms do: the roll inside its range (round the back: the
    /// nearer end, steady), the bend inside an ellipse through its four ranges - past that the hand stops short, it
    /// never wrings round. <paramref name="lastRoll"/>: last frame's (left-arm) roll. <paramref name="rollUsed"/>: the
    /// roll kept, model space, round the forearm.</summary>
    private static Quaternion ArmWristHeld(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Quaternion turn, int side, bool holdingHands, ref float lastRoll, ref bool hasRoll, out float rollUsed) {
        ArmWristParts(shoulder, elbow, wrist, turn, side, out var roll, out var bn, out var bb);
        float lo = ArmRollMin, hi = ArmRollMax;
        if(holdingHands) { lo = MathF.Max(lo, -MaxHoldingRoll); hi = MathF.Min(hi, MaxHoldingRoll); }
        if(roll < lo || roll > hi) {
            var gap = 2 * MathF.PI - (hi - lo);
            var past = roll > hi ? roll - hi : roll + 2 * MathF.PI - hi;     // (0 .. gap, from the top end on round)
            var wasHigh = hasRoll ? lastRoll > (lo + hi) / 2 : past < gap / 2;
            roll = past < gap / 2 - ArmRollGapBand ? hi : past > gap / 2 + ArmRollGapBand ? lo : wasHigh ? hi : lo;
        }
        lastRoll = roll;
        hasRoll = true;
        var en = bn >= 0 ? bn / ArmBendHingeMax : bn / -ArmBendHingeMin;
        var eb = bb >= 0 ? bb / ArmBendAcrossMax : bb / -ArmBendAcrossMin;
        var e = MathF.Sqrt(en * en + eb * eb);
        if(e > 1) { bn /= e; bb /= e; }
        var axis = SafeNormal(wrist - elbow, -Vector3.UnitY);
        var n = ArmHinge(shoulder, elbow, wrist);
        rollUsed = side == 1 ? -roll : roll;
        var bendVec = n * bn + Vector3.Cross(axis, n) * (side == 1 ? -bb : bb);
        var bendAngle = bendVec.Length();
        var swing = bendAngle > 1e-6f ? Quaternion.CreateFromAxisAngle(bendVec / bendAngle, bendAngle) : Quaternion.Identity;
        return Quaternion.Normalize(swing * Quaternion.CreateFromAxisAngle(axis, rollUsed));
    }

    /// <summary>The elbow's helper (n_hhiji) at its rest against the forearm, turned back half the elbow's bend, as the
    /// game's arms have it (else the elbow's skin keeps the animation's bend).</summary>
    private static unsafe void ArmElbowHelper(Body body, hkaPose* pose, int side, int upper, int fore, HashSet<int> touched) {
        var helper = BoneIndex(body, pose, $"n_hhiji_{SideName[side]}");
        if(helper < 0 || fore >= pose->Skeleton->ReferencePose.Length || !Read(pose, upper, out _, out var upperTurn) || !Read(pose, fore, out _, out var foreTurn)) return;
        var r = pose->Skeleton->ReferencePose[fore].Rotation;
        var off = Quaternion.Normalize(Quaternion.Inverse(new Quaternion(r.X, r.Y, r.Z, r.W)) * Quaternion.Inverse(upperTurn) * foreTurn);
        var bend = WrapAngle(2 * MathF.Atan2(off.Z, off.W));
        ResetToReference(body, pose, helper, touched);
        if(!Read(pose, helper, out var at, out var helperTurn)) return;
        RotateSubtree(body, pose, helper, at, Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitZ, helperTurn), ArmElbowHelperShare * bend), touched);
    }

    /// <summary>The forearm's wrist helper (n_hte) at its rest against the forearm, rolled its share of the hand's roll.</summary>
    private static unsafe void ArmWristHelper(Body body, hkaPose* pose, int side, float roll, HashSet<int> touched) {
        var helper = BoneIndex(body, pose, $"n_hte_{SideName[side]}");
        if(helper < 0) return;
        ResetToReference(body, pose, helper, touched);
        if(!Read(pose, helper, out var at, out var helperTurn)) return;
        RotateSubtree(body, pose, helper, at, Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitX, helperTurn), ArmWristHelperShare * roll), touched);
    }

    /// <summary>The shoulder's helper (n_hkata) set from the upper arm as posed now (the game's fit), not left at the
    /// animation's - our upper arm is turned another way, and the shoulder's skin twisted with it.</summary>
    private static unsafe void ArmShoulderHelper(Body body, hkaPose* pose, int side, int upper, HashSet<int> touched) {
        var helper = BoneIndex(body, pose, $"n_hkata_{SideName[side]}");
        if(helper < 0 || upper >= pose->Skeleton->ReferencePose.Length) return;
        int collar = pose->Skeleton->ParentIndices[upper];
        if(collar < 0 || !Read(pose, upper, out _, out var upperTurn) || !Read(pose, collar, out _, out var collarTurn)) return;
        var r = pose->Skeleton->ReferencePose[upper].Rotation;
        var off = Quaternion.Normalize(Quaternion.Inverse(new Quaternion(r.X, r.Y, r.Z, r.W)) * Quaternion.Inverse(collarTurn) * upperTurn);
        if(off.W < 0) off = Quaternion.Negate(off);
        // (split as JointOver does: the twist about X, the bend left over)
        var twistQ = new Quaternion(off.X, 0, 0, off.W);
        if(twistQ.LengthSquared() < 1e-10f) return;
        twistQ = Quaternion.Normalize(twistQ);
        var twist = WrapAngle(2 * MathF.Atan2(twistQ.X, twistQ.W)) / ArmDeg;
        var bend = RotationVector(Quaternion.Normalize(off * Quaternion.Inverse(twistQ))) / ArmDeg;
        var c = side == 0 ? ArmShoulderHelperLeft : ArmShoulderHelperRight;
        var range = side == 0 ? ArmShoulderHelperRangeLeft : ArmShoulderHelperRangeRight;
        var turn = Math.Clamp(c[0] * twist + c[1] * bend.Y + c[2] * bend.Z + c[3], range.X, range.Y);
        if(!float.IsFinite(turn)) return;
        ResetToReference(body, pose, helper, touched);
        if(!Read(pose, helper, out var at, out var helperTurn)) return;
        RotateSubtree(body, pose, helper, at, Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitX, helperTurn), turn * ArmDeg), touched);
    }

    // ---- the elbow: where the game's arms put it for a hand there (ArmNaturalData.cs), then the one of the ways round
    // the reach line that asks the least unusual wrist of the hand (the game's own wrists, how often), stays out of the
    // chest and out of the other's body, near last frame's - eased round, never flipped

    private const float ArmPoleStep = 7.5f * ArmDeg, ArmPoleSpan = 120f * ArmDeg;   // (the ways tried: either side of the game's)
    private const float ArmPoleWidth = 32f * ArmDeg;      // (how far off the game's way costs as much as an unusual wrist)
    private const float ArmPolePull = 25f * ArmDeg;       // (how far off last frame's way costs that much)
    // (the pull costs at most this: a way that much better elsewhere wins - eased round to. Uncapped, the elbow stayed
    // wherever the hold began: lying face up, a hand on a thigh above, up over the chest with a way out to the side, clear
    // of them, far cheaper. At 3 or less 1 frame in 1000 of the game's arms swings at full speed; at 6 a held elbow can
    // stay 6 worse than the best)
    private const float ArmPolePullMost = 4f;
    private const float ArmPoleInside = 0.015f;           // (metres into the chest that cost that much)
    private const float ArmPoleEase = 8f, ArmPoleMost = 360f * ArmDeg;   // (turned round toward it: how quickly, at most per second)
    // (the most the other's body turns the elbow off where it'd go without them and without last frame's pull. Face up, a
    // hand on a thigh above: the clear way out to the side is 51 deg off - 45 fell short. No limit: in a hug, their arms
    // round you put the elbow up over your shoulder (32 of 60 spots tried; 0 at 60))
    private const float ArmPoleDodge = 60f * ArmDeg;
    private const float ArmPoleWaypoint = 90f * ArmDeg;   // (round the long side: this far on at a time)
    private const int ArmPoleTries = 33;                  // (2 * Span / Step + 1)

    /// <summary>The game's elbow way for a hand: left arm, chest frame; <paramref name="way"/> the hand's way from the
    /// shoulder, <paramref name="ratio"/> how far out (0..1 of the arm). <paramref name="sure"/>: how clear it is (0..~1).</summary>
    private static Vector3 ArmPrior(Vector3 way, float ratio, out float sure) {
        Span<float> v = stackalloc float[5] { way.X, way.Y, way.Z, ratio, 1 };
        var q = Vector3.Zero;
        for(var t = 0; t < ArmPriorTerms.Length / 3; t++) {
            var m = v[ArmPriorTerms[3 * t]] * v[ArmPriorTerms[3 * t + 1]] * v[ArmPriorTerms[3 * t + 2]];
            q += new Vector3(ArmPriorCoef[3 * t], ArmPriorCoef[3 * t + 1], ArmPriorCoef[3 * t + 2]) * m;
        }
        q -= way * Vector3.Dot(q, way);
        sure = q.Length();
        if(sure > 1e-4f && float.IsFinite(sure)) return q / sure;
        sure = 0;
        var down = -Vector3.UnitY - way * Vector3.Dot(-Vector3.UnitY, way);
        return SafeNormal(down, SafeNormal(Vector3.Cross(way, Vector3.UnitX), -Vector3.UnitZ));
    }

    /// <summary>How unusual a wrist is in the game's arms: roll round the forearm and bend, degrees (0: as usual as it gets).</summary>
    private static float ArmWristCost(float rollDeg, float bendDeg) {
        var fr = (rollDeg + 175f) / 10f;
        var i0 = (int)MathF.Floor(fr);
        var a = fr - i0;
        i0 = ((i0 % 36) + 36) % 36;
        var i1 = (i0 + 1) % 36;
        var fb = Math.Clamp((bendDeg - 5f) / 10f, 0f, 11f);
        var j0 = Math.Min((int)fb, 10);
        var b = fb - j0;
        float T(int i, int j) => ArmWristComfort[i * 12 + j];
        return (T(i0, j0) * (1 - b) + T(i0, j0 + 1) * b) * (1 - a) + (T(i1, j0) * (1 - b) + T(i1, j0 + 1) * b) * a;
    }

    /// <summary>The wrist (roll, bend; degrees) a hand would need with the elbow there: left arm, the hand at rest
    /// against the forearm turned onto the fingers' and palm's ways. <paramref name="hand"/>: the hand's fingers and
    /// palm at rest in the forearm's hinge frame (forearm, hinge axis, across).</summary>
    private static void ArmWristNeeded(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 fingers, Vector3 palm, (Vector3 Fingers, Vector3 Palm) hand, out float rollDeg, out float bendDeg) {
        var f = SafeNormal(wrist - elbow, -Vector3.UnitY);
        var n = ArmHinge(shoulder, elbow, wrist);
        var b = Vector3.Cross(f, n);
        var restFingers = f * hand.Fingers.X + n * hand.Fingers.Y + b * hand.Fingers.Z;
        var restPalm = f * hand.Palm.X + n * hand.Palm.Y + b * hand.Palm.Z;
        ArmWristParts(shoulder, elbow, wrist, TurnFrame(restFingers, restPalm, fingers, palm), 0, out var roll, out var bh, out var ba);
        rollDeg = roll / ArmDeg;
        bendDeg = MathF.Sqrt(bh * bh + ba * ba) / ArmDeg;
    }

    /// <summary>How far (metres) an elbow is inside your chest: left arm, chest frame (round the chest bone), sized from
    /// the shoulder's distance off the middle.</summary>
    private static float ArmInsideChest(Vector3 elbow, float shoulderOut) {
        float hx = 0.9f * shoulderOut, hz = 0.77f * shoulderOut;
        var r = MathF.Sqrt(elbow.X * elbow.X / (hx * hx) + elbow.Z * elbow.Z / (hz * hz));
        var below = Math.Clamp((elbow.Y + 2.9f * shoulderOut) / (0.64f * shoulderOut), 0f, 1f);
        return MathF.Max(0, 1 - r) * MathF.Min(hx, hz) * below;
    }

    /// <summary>The elbow's way for a hand (all left arm, chest frame): whichever way round the reach line costs least -
    /// off the game's way, an unusual wrist, into your chest, into the other's body (<paramref name="tubes"/>, the first
    /// <paramref name="tubeCount"/>; within <see cref="ArmPoleDodge"/> of the least without them and the pull), off
    /// <paramref name="last"/> (zero: none; at most <see cref="ArmPolePullMost"/>). Far from <paramref name="last"/>: a
    /// way part round, the side that passes through less of either body - eased toward, the search goes on from there.</summary>
    private static Vector3 ArmPoleSearch(Vector3 shoulder, Vector3 wrist, float upper, float fore, Vector3 fingers, Vector3 palm, Vector3 last, (Vector3 Fingers, Vector3 Palm) hand, ArmTube[]? tubes, int tubeCount) {
        var reach = upper + fore;
        var toWrist = wrist - shoulder;
        var way = SafeNormal(toWrist, -Vector3.UnitY);
        var d = Math.Clamp(toWrist.Length(), ElbowNearest(upper, fore), reach * 0.999f);
        var cos = Math.Clamp((upper * upper + d * d - fore * fore) / (2 * upper * d), -1, 1);
        var sin = MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
        var reached = shoulder + way * d;
        var game = ArmPrior(way, d / reach, out var sure);
        sure = MathF.Min(sure, 1);
        var shoulderOut = MathF.Max(MathF.Abs(shoulder.X), 0.05f);
        var lastWay = last - way * Vector3.Dot(last, way);
        var hasLast = lastWay.LengthSquared() > 1e-8f;
        if(hasLast) lastWay = Vector3.Normalize(lastWay);
        float Angle(Vector3 a, Vector3 b) => MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), way), Vector3.Dot(a, b));
        var touching = tubes != null && tubeCount > 0;
        Vector3 Turned(float off) => Vector3.Transform(game, Quaternion.CreateFromAxisAngle(way, off));
        Vector3 ElbowAt(Vector3 p) => shoulder + way * (upper * cos) + p * (upper * sin);
        // (into your chest and into them: the arm passing through something)
        float Through(Vector3 elbow) {
            var inside = ArmInsideChest(elbow, shoulderOut) / ArmPoleInside;
            var c = inside * inside;
            if(touching) {
                // (the upper arm from past the shoulder, the forearm up to where it lies on what the hand holds)
                var sunk = ArmSunk(Vector3.Lerp(shoulder, elbow, 0.4f), ArmRadius, tubes!, tubeCount) + ArmSunk(Vector3.Lerp(shoulder, elbow, 0.7f), ArmRadius, tubes!, tubeCount) +
                    ArmSunk(elbow, ArmRadius, tubes!, tubeCount) + ArmSunk(Vector3.Lerp(elbow, reached, 0.25f), ForearmRadius, tubes!, tubeCount) +
                    ArmSunk(Vector3.Lerp(elbow, reached, 0.5f), ForearmRadius, tubes!, tubeCount) + ArmSunk(Vector3.Lerp(elbow, reached, 0.7f), ForearmRadius, tubes!, tubeCount);
                c += (sunk / ArmClip) * (sunk / ArmClip);
            }
            return c;
        }
        // (off the game's way and the wrist)
        float Own(Vector3 p, float off) {
            ArmWristNeeded(shoulder, ElbowAt(p), reached, fingers, palm, hand, out var rollDeg, out var bendDeg);
            return sure * (off / ArmPoleWidth) * (off / ArmPoleWidth) + ArmWristCost(rollDeg, bendDeg);
        }
        float Pull(Vector3 p) {
            if(!hasLast) return 0;
            var pulled = Angle(lastWay, p) / ArmPolePull;
            return MathF.Min(pulled * pulled, ArmPolePullMost);
        }
        float Sum(float own, Vector3 p) {
            var c = own + Pull(p) + Through(ElbowAt(p));
            return float.IsFinite(c) ? c : float.MaxValue;
        }
        // every way's own cost once; touching: the least without them or the pull, and only the ways within the dodge of it
        Span<float> own = stackalloc float[ArmPoleTries];
        Span<float> offs = stackalloc float[ArmPoleTries];
        var tries = 0;
        for(var off = -ArmPoleSpan; off <= ArmPoleSpan + 1e-4f && tries < ArmPoleTries; off += ArmPoleStep, tries++) {
            offs[tries] = off;
            own[tries] = Own(Turned(off), off);
        }
        var free = 0;
        if(touching) {
            var freeCost = float.MaxValue;
            for(var i = 0; i < tries; i++) {
                var elbow = ElbowAt(Turned(offs[i]));
                var inside = ArmInsideChest(elbow, shoulderOut) / ArmPoleInside;
                var c = own[i] + inside * inside;
                if(c < freeCost) { freeCost = c; free = i; }
            }
        }
        var best = -1;
        var bestCost = float.MaxValue;
        for(var i = 0; i < tries; i++) {
            if(touching && MathF.Abs(offs[i] - offs[free]) > ArmPoleDodge + 1e-4f) continue;
            var c = Sum(own[i], Turned(offs[i]));
            if(c < bestCost) { bestCost = c; best = i; }
        }
        if(best < 0 || bestCost == float.MaxValue) return game;
        var bestWay = Turned(offs[best]);
        if(!hasLast) return bestWay;
        var lastOff = Angle(game, lastWay);
        if(MathF.Abs(lastOff) <= ArmPoleSpan && (!touching || MathF.Abs(lastOff - offs[free]) <= ArmPoleDodge + 1e-4f) && Sum(Own(lastWay, lastOff), lastWay) < bestCost)
            return lastWay;
        // far round: the side that passes through less of you and them (the short way may cut through a thigh) - a way
        // part round that side, eased toward; the next frame's search carries on from there
        var turn = Angle(lastWay, bestWay);
        if(MathF.Abs(turn) <= 2 * ArmPoleStep) return bestWay;
        var longTurn = turn - MathF.CopySign(2 * MathF.PI, turn);
        float Crossed(float total) {
            var most = 0f;
            var steps = (int)MathF.Ceiling(MathF.Abs(total) / ArmPoleStep);
            for(var k = 1; k < steps; k++) most = MathF.Max(most, Through(ElbowAt(Vector3.Transform(lastWay, Quaternion.CreateFromAxisAngle(way, total * k / steps)))));
            return most;
        }
        if(!(Crossed(longTurn) + 1 < Crossed(turn))) return bestWay;
        return Vector3.Transform(lastWay, Quaternion.CreateFromAxisAngle(way, MathF.CopySign(MathF.Min(MathF.Abs(longTurn), ArmPoleWaypoint), longTurn)));
    }

    /// <summary>One step of the elbow's way toward <paramref name="want"/>, round the reach line: eased, at most
    /// <see cref="ArmPoleMost"/> a second (from <paramref name="last"/>; zero: straight there).</summary>
    private static Vector3 ArmPoleEased(Vector3 last, Vector3 want, Vector3 way, float dt) {
        var from = last - way * Vector3.Dot(last, way);
        if(from.LengthSquared() < 1e-8f) return want;
        from = Vector3.Normalize(from);
        var angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(from, want), way), Vector3.Dot(from, want));
        dt = Math.Clamp(dt, 0, 0.1f);
        var step = Math.Clamp(angle * (1 - MathF.Exp(-dt * ArmPoleEase)), -ArmPoleMost * dt, ArmPoleMost * dt);
        return Vector3.Transform(from, Quaternion.CreateFromAxisAngle(way, step));
    }

    private readonly Dictionary<nint, (Vector3 Fingers, Vector3 Palm)> armHandRest = new();

    /// <summary>The hand's fingers and palm at rest in the forearm's hinge frame (the left arm of this skeleton's rest),
    /// the palm as <see cref="PalmNormal"/> reads it (Flip palm too).</summary>
    private unsafe bool ArmHandRest(Body body, hkaPose* pose, out (Vector3 Fingers, Vector3 Palm) hand) {
        if(!armHandRest.TryGetValue((nint)pose->Skeleton, out hand)) {
            int Ix(string name) => BoneIndex(body, pose, name);
            int sh = Ix("j_ude_a_l"), el = Ix("j_ude_b_l"), wr = Ix("j_te_l"), mi = Ix("j_naka_a_l"), ix = Ix("j_hito_a_l"), li = Ix("j_ko_a_l");
            if(sh < 0 || el < 0 || wr < 0 || mi < 0 || ix < 0 || li < 0) return false;
            Vector3 S = RestTransform(pose, sh).At, E = RestTransform(pose, el).At, W = RestTransform(pose, wr).At;
            Vector3 M = RestTransform(pose, mi).At, I = RestTransform(pose, ix).At, L = RestTransform(pose, li).At;
            var f = SafeNormal(W - E, -Vector3.UnitY);
            var n = ArmHinge(S, E, W);
            var b = Vector3.Cross(f, n);
            var fingers = SafeNormal(M - W, f);
            var palm = SafeNormal(Vector3.Cross(M - W, I - L), n);
            hand = (new Vector3(Vector3.Dot(fingers, f), Vector3.Dot(fingers, n), Vector3.Dot(fingers, b)),
                    new Vector3(Vector3.Dot(palm, f), Vector3.Dot(palm, n), Vector3.Dot(palm, b)));
            armHandRest[(nint)pose->Skeleton] = hand;
        }
        if(config.FlipPalm) hand.Palm = -hand.Palm;   // (not kept: the setting can change any time)
        return true;
    }

    /// <summary>The elbow's way for this hand (model space), as the game's arms would have it: worked out against your
    /// chest (lying, sitting, bowed - all the same to it), the right arm as the left's mirror, eased from last frame's
    /// (<see cref="HandHold.ArmPole"/>; none yet mid-hold: from <see cref="HandHold.Pole"/>, where the elbow was), then
    /// turned <paramref name="prefer"/> round the reach line (the wheel's correction, model space). Kept out of the first
    /// <paramref name="tubeCount"/> of <see cref="armTubes"/> (the other's body, <see cref="ArmTubesOf"/>). Zero if the
    /// skeleton lacks the bones.</summary>
    private unsafe Vector3 NaturalPole(Body body, hkaPose* pose, int side, HandHold hold, Vector3 shoulder, Vector3 wristTarget, float upper, float fore, Vector3 fingers, Vector3 palm, float prefer, float dt, int tubeCount) {
        using var timing = Time("hands: natural elbow");
        var chest = BoneIndex(body, pose, "j_sebo_c");
        if(chest < 0 || !Read(pose, chest, out var chestAt, out var chestNow) || !ArmHandRest(body, pose, out var hand)) return Vector3.Zero;
        var toChest = Quaternion.Normalize(chestNow * Quaternion.Inverse(RestTurn(pose, chest)));
        var fromModel = Quaternion.Inverse(toChest);
        var mirror = side == 1 ? new Vector3(-1, 1, 1) : Vector3.One;
        Vector3 Way(Vector3 v) => Vector3.Transform(v, fromModel) * mirror;
        Vector3 At(Vector3 p) => Way(p - chestAt);
        Vector3 S = At(shoulder), W = At(wristTarget);
        var reachWay = SafeNormal(wristTarget - shoulder, -Vector3.UnitY);
        var last = hold.ArmPole;
        if(last == Vector3.Zero && hold.Pole != Vector3.Zero)
            last = Way(prefer == 0 ? hold.Pole : Vector3.Transform(hold.Pole, Quaternion.CreateFromAxisAngle(reachWay, -prefer)));
        // (only the tubes the arm can reach)
        var near = 0;
        for(var i = 0; i < Math.Min(tubeCount, armTubes.Length); i++) {
            ref readonly var t = ref armTubes[i];
            var along = Math.Clamp(Vector3.Dot(shoulder - t.A, t.Axis), 0, t.Length);
            if(Vector3.Distance(shoulder, t.A + t.Axis * along) > upper + fore + MathF.Max(t.Wide, t.Deep) + ArmRadius) continue;
            armTubesChest[near++] = ArmTubeMake(At(t.A), At(t.A + t.Axis * t.Length), Way(t.Front), t.Wide, t.Deep);
        }
        var want = ArmPoleSearch(S, W, upper, fore, Way(fingers), Way(palm), last, hand, armTubesChest, near);
        var way = SafeNormal(W - S, -Vector3.UnitY);
        var eased = last == Vector3.Zero ? want : ArmPoleEased(last, want, way, dt);
        if(!float.IsFinite(eased.X + eased.Y + eased.Z)) return Vector3.Zero;
        hold.ArmPole = eased;
        var pole = Vector3.Transform(eased * mirror, toChest);
        return prefer == 0 ? pole : Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(reachWay, prefer));
    }

    // ---- the other's body, for your arm to go round: a tube along each of their main bones (hips, waist, chest, thighs,
    // shins, arms), as thick as their skin there (measured once, rest pose), riding its bone - so the elbow goes the way
    // that doesn't sink your arm into them, if one is within reason

    private struct ArmTube { public Vector3 A, Axis, Front, Side; public float Length, Wide, Deep; }
    private sealed class ArmTubeRest { public int Slot; public string Bone = string.Empty; public Vector3 A, B, Front; public float Wide, Deep; }
    private readonly Dictionary<nint, (SkinCloud Cloud, ArmTubeRest[] Tubes)> armTubeRest = new();
    private readonly ArmTube[] armTubes = new ArmTube[16], armTubesChest = new ArmTube[16];
    private const float ArmClip = 0.01f;    // (metres of arm sunk into them that cost as much as an unusual wrist)
    // (kept this far off them: the tubes stop short of their skin's outer bits (8-92 %); measured on a face-up hold, this
    // puts the elbow out to the side within 10 deg of the hand-picked way, the skin itself clear)
    private const float ArmGap = 0.01f;
    // (each tube: its bone, the bone at its far end - "hips": between the thighs - and the bones whose skin sizes it)
    private static readonly (string Bone, string To, string[] Skin)[] ArmTubeBones = {
        ("j_kosi", "hips", new[] { "j_kosi" }),
        ("j_sebo_a", "j_sebo_b", new[] { "j_sebo_a" }),
        ("j_sebo_b", "j_sebo_c", new[] { "j_sebo_b" }),
        ("j_sebo_c", "j_kubi", new[] { "j_sebo_c" }),
        ("j_asi_a_l", "j_asi_b_l", new[] { "j_asi_a_l" }), ("j_asi_a_r", "j_asi_b_r", new[] { "j_asi_a_r" }),
        ("j_asi_c_l", "j_asi_d_l", new[] { "j_asi_c_l", "j_asi_b_l" }), ("j_asi_c_r", "j_asi_d_r", new[] { "j_asi_c_r", "j_asi_b_r" }),
        ("j_ude_a_l", "j_ude_b_l", new[] { "j_ude_a_l", "n_hkata_l" }), ("j_ude_a_r", "j_ude_b_r", new[] { "j_ude_a_r", "n_hkata_r" }),
        ("j_ude_b_l", "j_te_l", new[] { "j_ude_b_l", "n_hte_l", "n_hhiji_l" }), ("j_ude_b_r", "j_te_r", new[] { "j_ude_b_r", "n_hte_r", "n_hhiji_r" }),
    };

    private static ArmTube ArmTubeMake(Vector3 a, Vector3 b, Vector3 front, float wide, float deep) {
        var length = Vector3.Distance(a, b);
        var axis = length > 1e-5f ? (b - a) / length : Vector3.UnitY;
        front = SafeNormal(front - axis * Vector3.Dot(front, axis), SafeNormal(Vector3.Cross(axis, Vector3.UnitX), Vector3.UnitZ));
        return new ArmTube { A = a, Axis = axis, Front = front, Side = Vector3.Cross(axis, front), Length = length, Wide = wide, Deep = deep };
    }

    /// <summary>How far (metres) a ball of <paramref name="radius"/> at <paramref name="p"/> sinks into the tubes grown
    /// by <see cref="ArmGap"/>, all added up.</summary>
    private static float ArmSunk(Vector3 p, float radius, ArmTube[] tubes, int count) {
        var sunk = 0f;
        for(var i = 0; i < count; i++) {
            ref readonly var t = ref tubes[i];
            var off = p - t.A;
            var along = Vector3.Dot(off, t.Axis);
            var past = along < 0 ? along : along > t.Length ? along - t.Length : 0;   // (past an end: a rounded cap)
            float w = t.Wide + radius + ArmGap, d = t.Deep + radius + ArmGap, e = MathF.Min(w, d);
            float x = Vector3.Dot(off, t.Side) / w, z = Vector3.Dot(off, t.Front) / d, y = past / e;
            var r2 = x * x + y * y + z * z;
            if(r2 < 1) sunk += (1 - MathF.Sqrt(r2)) * e;
        }
        return sunk;
    }

    /// <summary>A tube's size from its skin (rest pose): the points between 10 and 90 % along the bone line
    /// <paramref name="a"/> to <paramref name="b"/>, across it side to side and front to back - the middle's offset off the
    /// line and the half-sizes, each from the 8th to the 92nd percentile. False with too few points.</summary>
    private static bool ArmTubeFit(List<Vector3> points, Vector3 a, Vector3 b, out Vector3 middle, out Vector3 front, out float wide, out float deep) {
        middle = front = Vector3.Zero;
        wide = deep = 0;
        var length = Vector3.Distance(a, b);
        if(length < 0.02f) return false;
        var axis = (b - a) / length;
        front = SafeNormal(Vector3.UnitZ - axis * Vector3.Dot(Vector3.UnitZ, axis), SafeNormal(Vector3.Cross(axis, Vector3.UnitX), Vector3.UnitZ));
        var side = Vector3.Cross(axis, front);
        var xs = new List<float>();
        var zs = new List<float>();
        foreach(var p in points) {
            var along = Vector3.Dot(p - a, axis) / length;
            if(along < 0.1f || along > 0.9f) continue;
            xs.Add(Vector3.Dot(p - a, side));
            zs.Add(Vector3.Dot(p - a, front));
        }
        if(xs.Count < 24) return false;
        xs.Sort();
        zs.Sort();
        float P(List<float> v, float q) => v[Math.Clamp((int)(q * (v.Count - 1) + 0.5f), 0, v.Count - 1)];
        float x0 = P(xs, 0.08f), x1 = P(xs, 0.92f), z0 = P(zs, 0.08f), z1 = P(zs, 0.92f);
        middle = side * ((x0 + x1) / 2) + front * ((z0 + z1) / 2);
        wide = (x1 - x0) / 2;
        deep = (z1 - z0) / 2;
        return wide > 0.01f && deep > 0.01f && float.IsFinite(wide + deep);
    }

    /// <summary>Someone's tubes at rest, sized from their skin - once per read of their models.</summary>
    private ArmTubeRest[] ArmTubesRest(nint actor, SkinCloud cloud) {
        if(armTubeRest.TryGetValue(actor, out var had) && ReferenceEquals(had.Cloud, cloud)) return had.Tubes;
        if(armTubeRest.Count > 64) armTubeRest.Clear();
        var top = new string[cloud.Vertices.Count];
        for(var i = 0; i < top.Length; i++) {
            var v = cloud.Vertices[i];
            var best = -1;
            var most = 0f;
            for(var k = 0; k < v.Bones.Length; k++) if(v.Weights[k] > most) { most = v.Weights[k]; best = v.Bones[k]; }
            top[i] = best >= 0 && best < cloud.BoneNames.Count ? cloud.BoneNames[best] : string.Empty;
        }
        var tubes = new List<ArmTubeRest>();
        var points = new List<Vector3>();
        foreach(var (bone, to, skin) in ArmTubeBones) {
            var slot = cloud.BoneNames.IndexOf(bone);
            if(slot < 0 || !cloud.Rest.TryGetValue(bone, out var a)) continue;
            Vector3 b;
            if(to == "hips") {
                if(!cloud.Rest.TryGetValue("j_asi_a_l", out var l) || !cloud.Rest.TryGetValue("j_asi_a_r", out var r)) continue;
                b = (l.At + r.At) / 2;
            } else if(cloud.Rest.TryGetValue(to, out var end)) b = end.At;
            else continue;
            points.Clear();
            for(var i = 0; i < top.Length; i++) if(Array.IndexOf(skin, top[i]) >= 0 && !cloud.Vertices[i].ArmEnd) points.Add(cloud.Vertices[i].Rest);
            if(!ArmTubeFit(points, a.At, b, out var middle, out var front, out var wide, out var deep)) continue;
            tubes.Add(new ArmTubeRest { Slot = slot, Bone = bone, A = a.At + middle, B = b + middle, Front = front, Wide = wide, Deep = deep });
        }
        var made = tubes.ToArray();
        Log.Debug(FormattableString.Invariant($"[arm] body measured for the arm to go round: {string.Join(", ", made.Select(t => $"{t.Bone} {t.Wide * 100:0.0}x{t.Deep * 100:0.0} cm"))}"));
        armTubeRest[actor] = (cloud, made);   // (none fit: kept too, not measured again every frame)
        return made;
    }

    /// <summary>Someone's tubes as they're posed now, in your model space, into <see cref="armTubes"/>: how many. None
    /// without their skin read (Snap to skin off, or not yet).</summary>
    private unsafe int ArmTubesOf(nint other, Vector3 myAt, Quaternion myTurn, Vector3 myScale) {
        if(!skins.TryGetValue(other, out var cloud) || !cloud.Done || !Root(other, out var theirAt, out var theirTurn, out var theirScale)) return 0;
        var pose = Pose(other, out _);
        if(pose == null) return 0;
        var rest = ArmTubesRest(other, cloud);
        var body = BodyFor(other);
        var toMine = Quaternion.Inverse(myTurn);
        var turn = Quaternion.Normalize(toMine * theirTurn);
        var size = theirScale.X / MathF.Max(myScale.X, 1e-3f);
        Vector3 Mine(Vector3 p) => Vector3.Transform(theirAt + Vector3.Transform(p * theirScale, theirTurn) - myAt, toMine) / myScale;
        var n = 0;
        foreach(var t in rest) {
            if(n == armTubes.Length) break;
            if(!SkinBoneNow96(body, pose, cloud, t.Slot, out var m)) continue;
            var front = Vector3.TransformNormal(t.Front, m);
            var grow = front.Length();   // (Customize+ on the bone: the tube grows with it)
            if(!(grow > 1e-3f) || !float.IsFinite(grow)) continue;
            var tube = ArmTubeMake(Mine(Vector3.Transform(t.A, m)), Mine(Vector3.Transform(t.B, m)), Vector3.Transform(front / grow, turn), t.Wide * grow * size, t.Deep * grow * size);
            if(float.IsFinite(tube.A.X + tube.A.Y + tube.A.Z + tube.Length)) armTubes[n++] = tube;
        }
        return n;
    }

    // ---- turned away: how far round from where your chest faces a spot is, for letting go of someone behind you

    private const float ArmReachBehind = 60f;   // (degrees further round an arm reaches on its own side: a hand back beside your hip)

    /// <summary>How far round (degrees) from where your chest faces a spot is (<paramref name="to"/>: from the chest, in the
    /// chest's own frame at rest), round the chest's up axis: 0 ahead, 90 beside, 180 behind - less on the hand's own
    /// side, and nothing for a spot mostly straight below or above you (in reach whichever way you face).</summary>
    private static float ArmTurnedAwayIn(Vector3 to, int side) {
        var flat = new Vector2(to.X * (side == 1 ? -1 : 1), to.Z);
        var length = to.Length();
        if(flat.LengthSquared() < 1e-6f || length < 1e-4f) return 0;
        var level = Math.Clamp((flat.Length() / length - 0.15f) / 0.2f, 0f, 1f);
        flat = Vector2.Normalize(flat);
        var angle = MathF.Acos(Math.Clamp(flat.Y, -1, 1)) / ArmDeg - ArmReachBehind * MathF.Max(0, flat.X);
        return MathF.Max(0, angle) * level * level * (3 - 2 * level);
    }

    private unsafe float ArmTurnedAway(Body body, hkaPose* pose, int side, Vector3 spot) {
        var chest = BoneIndex(body, pose, "j_sebo_c");
        if(chest < 0 || !Read(pose, chest, out var chestAt, out var chestNow)) return 0;
        var toChest = Quaternion.Normalize(chestNow * Quaternion.Inverse(RestTurn(pose, chest)));
        return ArmTurnedAwayIn(Vector3.Transform(spot - chestAt, Quaternion.Inverse(toChest)), side);
    }

    /// <summary>A turn as axis times angle (radians), the short way round.</summary>
    private static Vector3 RotationVector(Quaternion q) {
        if(q.W < 0) q = Quaternion.Negate(q);
        var s = MathF.Sqrt(MathF.Max(0, 1 - q.W * q.W));
        if(s < 1e-6f) return Vector3.Zero;
        return new Vector3(q.X, q.Y, q.Z) / s * (2 * MathF.Acos(Math.Clamp(q.W, -1, 1)));
    }
}
