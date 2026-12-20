using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A plain hold's elbow (a hand on the skin, breasts, butt - not the penis grip, fingering or holding hands): swung round the
// shoulder-to-wrist line from the way it has (the animation's, the example poses'), so the wrist can turn the hand onto the
// spot and the arm stays out of the torsos - yours and, a hand on someone, theirs. Measured 2026-12-20: picked afresh each
// frame from steps 14 degrees apart, the elbow hopped up to 86 degrees and back (a hand on the face shook), and nothing kept
// the arm out of the body (reaching across yourself it went 10 cm through the chest). Here the swing is kept on the hold:
// searched round where it is, going somewhere else only for a clearly better way, and moved there at a steady pace.
public sealed partial class Plugin {
    private const float ElbowSwingSpeed = 120f * MathF.PI / 180;    // the most the elbow swings, radians a second
    private const float SwingEasyBend = 70f * MathF.PI / 180;       // the wrist bends this far at no price (WristLimited stops it at 90)
    private const float SwingEasyRoll = 140f * MathF.PI / 180;      // the forearm rolls this far at no price (stopped at 175)
    private const float SwingSwitch = 0.15f;                         // how much better another way has to be for the elbow to go there
    private const float SwingClear = 0.12f;                          // (model units) the torso counts less near the hand: none at it, all of it this far off
    private const float PathStep = 10f * MathF.PI / 180;            // (the way there looked at this often)
    private const float ShoulderHard = 100f;                         // (the price of a shoulder about to let the hand go)
    private const float SwingJumpPause = 0.6f;                       // (seconds: after jumping to another way, none again for this long)
    private static readonly float[] SwingSweep = BuildSwingSweep();

    private static float[] BuildSwingSweep() {
        var list = new List<float>();
        for(var deg = -165; deg <= 180; deg += 15) list.Add(deg * MathF.PI / 180);
        return list.ToArray();
    }

    private readonly List<(Vector3 A, Vector3 B, float R)> swingCapsules = new();

    private static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b) {
        var ab = b - a;
        var l = ab.LengthSquared();
        var t = l < 1e-12f ? 0 : Math.Clamp(Vector3.Dot(p - a, ab) / l, 0, 1);
        return Vector3.Distance(p, a + ab * t);
    }

    /// <summary>The shoulder as posed (degrees past its range, <paramref name="seen"/>) against the swing's estimate of it this
    /// frame: the estimate's error, learnt slowly (one frame's means nothing - a target that moved). Only where either's past
    /// the range: inside it, both read 0 whatever the error.</summary>
    private void ShoulderSeen(HandHold hold, float seen) {
        if(hold.SwingFrame != renderFrame || (seen <= 0 && hold.ShoulderGuess <= 0)) return;
        hold.ShoulderBias = Math.Clamp(hold.ShoulderBias + (seen - hold.ShoulderGuess - hold.ShoulderBias) * 0.1f, -3f, 8f);
    }

    /// <summary>A torso as a capsule round its spine (Instant Pose's CapsuleBody: the hips to the chest bone, 0.6 of half the
    /// shoulders' width thick), in your model space through <paramref name="toMine"/>.</summary>
    private unsafe void AddTorsoCapsule(hkaPose* pose, Body body, Func<Vector3, Vector3> toMine) {
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) || !Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) || !Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _)) return;
        var radius = 0.6f * Vector3.Distance(toMine(left), toMine(right)) / 2;
        if(float.IsFinite(radius) && radius > 0.01f && radius < 1f) swingCapsules.Add((toMine(hips), toMine(chest), radius));
    }

    /// <summary>The elbow's way (square to <paramref name="dir"/>) as the hold keeps it - see above; <paramref name="pole"/>
    /// is the way it'd have (a small price for going off it). The way's kept in the chest's frame (<paramref name="chestTurn"/>),
    /// not as a swing off <paramref name="pole"/>: that moves from frame to frame. <paramref name="skinTorso"/>: your torso's
    /// skin points (Avoid the body on), else the capsules.</summary>
    private unsafe Vector3 ElbowSwingFor(HandHold hold, nint actor, Body body, hkaPose* pose, int side, int upper, int fore, Vector3 shoulder, Vector3 dir, float d, float upperLength, float foreLength,
        Vector3 wristTarget, Vector3 fingerWay, Vector3 palmFace, Vector3 pole, Vector3 lastPole, Quaternion chestTurn, bool skinTorso, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, float dt) {
        using var timing = Time("hands: elbow swing");
        // (where the wrist goes: at the spot, or as near as the arm reaches)
        wristTarget = shoulder + dir * d;
        swingCapsules.Clear();
        if(!skinTorso) {
            AddTorsoCapsule(pose, body, p => p);
            if(hold.Actor != actor && ObjectAlive(hold.Actor) && Pose(hold.Actor, out _) is var theirPose && theirPose != null && theirPose->ModelInSync != 0 &&
               Root(hold.Actor, out var tAt, out var tTurn, out var tScale)) {
                var back = Quaternion.Inverse(rootTurn);
                AddTorsoCapsule(theirPose, HandBody(hold.Actor), p => Vector3.Transform(tAt + Vector3.Transform(p * tScale, tTurn) - rootAt, back) / rootScale);
            }
        }
        // (angles round the shoulder-to-wrist line, from where the elbow was last frame)
        Vector3 Flat(Vector3 v, Vector3 fallback) => SafeNormal(v - dir * Vector3.Dot(v, dir), fallback);
        float AngleTo(Vector3 from, Vector3 to) => MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), dir), Vector3.Dot(from, to));
        static float Wrap(float a) => a > MathF.PI ? a - 2 * MathF.PI : a < -MathF.PI ? a + 2 * MathF.PI : a;
        pole = Flat(pole, Vector3.UnitX);
        // (a hold already posed that only now comes here - a grip let go to a pat, a lock of hair now held loosely: from
        // where its elbow was, swung over at the usual pace, not jumped)
        var takenOver = !hold.HasElbowSwing && hold.Weight >= 0.999f && lastPole != Vector3.Zero;
        var was = hold.HasElbowSwing ? Flat(Vector3.Transform(hold.SwingWay, chestTurn), pole) : takenOver ? Flat(lastPole, pole) : pole;
        var poleAt = AngleTo(was, pole);
        Vector3 Swung(float a) => Vector3.Transform(was, Quaternion.CreateFromAxisAngle(dir, a));
        var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * MathF.Max(d, 1e-4f)), -1, 1);
        var sin = MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
        float upperR = ArmRadius * config.ArmClearance, foreR = ForearmRadius * config.ArmClearance;
        float Depth(Vector3 p, float r) {
            // (the shoulder / armpit always touches the body: not counted)
            if(Vector3.DistanceSquared(p, shoulder) < ShoulderZone * ShoulderZone) return 0;
            float deep;
            if(skinTorso) deep = r - TorsoGap(p) - TouchAllowed;
            else {
                deep = 0;
                foreach(var c in swingCapsules) deep = MathF.Max(deep, c.R + r - SegmentDistance(p, c.A, c.B));
            }
            if(deep <= 0) return 0;
            // (none at the hand - it's on the body - all of it a torso's width off)
            return deep * SmoothStep(Math.Clamp(Vector3.Distance(p, wristTarget) / SwingClear, 0, 1));
        }
        // the shoulder's range: with the elbow put somewhere, the upper arm's turn is settled - along it, its elbow's inside
        // toward the forearm (as AlignElbow rolls it) - so how far past the game's own range that takes the shoulder is known
        // before posing it. Past it, the hand lets go for now (and the joint limits turn it back after): a price well before
        var limitEntry = Array.FindIndex(JointLimitTable, e => e.Bone == $"j_ude_a_{SideName[side]}");
        var parent = upper >= 0 && upper < pose->Skeleton->ParentIndices.Length ? pose->Skeleton->ParentIndices[upper] : (short)-1;
        Quaternion upperRest = Quaternion.Identity, collarTurn = Quaternion.Identity;
        Vector3 alongLocal = Vector3.Zero, frontLocal = Vector3.Zero;
        var shoulderRange = limitEntry >= 0 && parent >= 0 && fore >= 0 && upper < pose->Skeleton->ReferencePose.Length && fore < pose->Skeleton->ReferencePose.Length &&
            Read(pose, parent, out _, out collarTurn);
        if(shoulderRange) {
            var r = pose->Skeleton->ReferencePose[upper].Rotation;
            upperRest = Quaternion.Normalize(new Quaternion(r.X, r.Y, r.Z, r.W));
            var t = pose->Skeleton->ReferencePose[fore].Translation;
            alongLocal = SafeNormal(new Vector3(t.X, t.Y, t.Z), Vector3.Zero);
            frontLocal = ElbowFront(pose, upper, fore) * (config.ElbowFlip ? -1 : 1);
            shoulderRange = alongLocal != Vector3.Zero;
        }
        // the wrist: the hand as it hangs off the forearm now (its rest turn on the animated forearm), seen from the elbow's
        // hinge - the forearm's line and the hinge's axis. Posed, the hand keeps that hang on the new forearm, then turns onto
        // the spot: roll round the forearm and a bend at the wrist (as WristLimited splits it), each with its limit
        var wristModel = false;
        Vector3 handFingers = Vector3.Zero, handNormal = Vector3.Zero;   // (in the forearm's frame: x its line, y the hinge, z across)
        if(Read(pose, upper, out _, out var upperTurnNow) && Read(pose, fore, out var elbowNow, out _) && Read(pose, BoneIndex(body, pose, $"j_te_{SideName[side]}"), out var wristNow, out _) &&
           PalmNormal(body, pose, side, out var normalNow, out var fingersNow, out _)) {
            var lineNow = SafeNormal(wristNow - elbowNow, dir);
            var hingeNow = Vector3.Cross(SafeNormal(elbowNow - shoulder, dir), Vector3.Transform(ElbowFront(pose, upper, fore) * (config.ElbowFlip ? -1 : 1), upperTurnNow));
            hingeNow -= lineNow * Vector3.Dot(hingeNow, lineNow);
            if(hingeNow.LengthSquared() > 1e-6f) {
                hingeNow = Vector3.Normalize(hingeNow);
                var acrossNow = Vector3.Cross(lineNow, hingeNow);
                Vector3 InFrame(Vector3 v) => new(Vector3.Dot(v, lineNow), Vector3.Dot(v, hingeNow), Vector3.Dot(v, acrossNow));
                handFingers = InFrame(fingersNow);
                handNormal = InFrame(normalNow);
                wristModel = true;
            }
        }
        // (degrees past the shoulder's measured range, the elbow put there)
        float ShoulderGuess(Vector3 elbow) {
            if(!shoulderRange) return 0;
            var axis = SafeNormal(elbow - shoulder, dir);
            var inside = wristTarget - elbow;
            inside -= axis * Vector3.Dot(inside, axis);
            return inside.LengthSquared() > 1e-6f ? JointOverTurn(limitEntry, upperRest, collarTurn, TurnFrame(frontLocal, alongLocal, inside, axis), 0) : 0;
        }
        (float Roll, float Bend) WristTurn(Vector3 elbow, Vector3 swungPole) {
            var line = SafeNormal(wristTarget - elbow, dir);
            // (the hinge: square to the arm's bend - the elbow sticks out toward the pole, the forearm comes back in)
            var hinge = Vector3.Cross(SafeNormal(elbow - shoulder, dir), -swungPole);
            hinge -= line * Vector3.Dot(hinge, line);
            if(hinge.LengthSquared() < 1e-8f) return (0, 0);
            hinge = Vector3.Normalize(hinge);
            var across = Vector3.Cross(line, hinge);
            Vector3 OutFrame(Vector3 v) => line * v.X + hinge * v.Y + across * v.Z;
            var turn = TurnFrame(OutFrame(handFingers), OutFrame(handNormal), fingerWay, palmFace);
            var along = Vector3.Dot(new Vector3(turn.X, turn.Y, turn.Z), line);
            var rollQ = new Quaternion(line * along, turn.W);
            if(rollQ.LengthSquared() < 1e-8f) rollQ = Quaternion.Identity;
            rollQ = Quaternion.Normalize(rollQ);
            var roll = 2 * MathF.Atan2(along, rollQ.W);
            if(roll > MathF.PI) roll -= 2 * MathF.PI;
            if(roll < -MathF.PI) roll += 2 * MathF.PI;
            var bendQ = Quaternion.Normalize(turn * Quaternion.Inverse(rollQ));
            return (roll, 2 * MathF.Acos(Math.Clamp(MathF.Abs(bendQ.W), 0, 1)));
        }
        float Cost(float swing) => Costs(swing).Total;
        (float Total, float Wrist, float Sunk, float Shoulder) Costs(float swing) {
            var swungPole = Swung(swing);
            var elbow = shoulder + dir * upperLength * cos + swungPole * upperLength * sin;
            // the wrist past what it does easily - its bend, and the forearm's roll - a rising price
            var wristPast = 0f;
            if(wristModel) {
                var (roll, bend) = WristTurn(elbow, swungPole);
                var bendPast = MathF.Max(0, bend - SwingEasyBend) / (15f * MathF.PI / 180);
                var rollPast = MathF.Max(0, MathF.Abs(roll) - SwingEasyRoll) / (15f * MathF.PI / 180);
                wristPast = bendPast * bendPast + rollPast * rollPast;
            }
            // the arm in a torso (from 40% down the upper arm; the forearm up to the wrist)
            var sunk = 0f;
            for(var k = 2; k <= 5; k++) sunk += Depth(Vector3.Lerp(shoulder, elbow, k / 5f), upperR);
            for(var k = 0; k <= 4; k++) sunk += Depth(Vector3.Lerp(elbow, wristTarget, k / 5f), foreR);
            // the shoulder past its range, from 10 degrees short of where the hand lets go: 1 per 4 degrees, squared - and
            // near the let go (4 short: 2 short, reaching for the other shoulder still let go), more than any arm in a body
            // costs. Measured: priced
            // like the torso, the arm reaching across yourself swung out of the chest and the hand let go
            // (the estimate's error learnt from the posed arm: ShoulderSeen)
            var shoulderCost = 0f;
            var over = MathF.Max(0, ShoulderGuess(elbow) + hold.ShoulderBias - (JointLimitRoom - 10f));
            if(over > 0) shoulderCost = over / 4 * (over / 4) + (over > 6 ? ShoulderHard + (over - 6) * 10 : 0);
            // and a little for going off the elbow's own way
            var off = Wrap(swing - poleAt) / MathF.PI;
            return (wristPast + sunk * 100 + shoulderCost + off * off * 0.5f, wristPast, sunk * 100, shoulderCost);
        }
        // the worst on the way there (the short way round): a better way the elbow would have to swing through a bad one to get
        // to isn't better (swung through the shoulder's range, the hand let go on the way)
        float Path(float to, float there) {
            var worst = there;
            var steps = (int)MathF.Ceiling(MathF.Abs(to) / PathStep);
            for(var k = 1; k < steps; k++) worst = MathF.Max(worst, Cost(to * k / steps));
            return worst;
        }
        float goal, moved;
        if(!hold.HasElbowSwing) {
            // a new hold: the best way at once (it's blending in from the animation's arm anyway)
            goal = 0;
            var bestCost = Cost(0);
            foreach(var s in SwingSweep) { var c = Cost(s); if(c < bestCost) { bestCost = c; goal = s; } }
            var step = ElbowSwingSpeed * Math.Clamp(dt, 0, 0.1f);
            moved = takenOver ? Math.Clamp(goal, -step, step) : goal;
            hold.HasElbowSwing = true;
            hold.SwingJumpWait = 0;
        } else if(handsCheapNow) {
            // (a pair's arm some way off: no search - on to where it was going)
            goal = AngleTo(was, Flat(Vector3.Transform(hold.SwingGoalWay, chestTurn), was));
            var step = ElbowSwingSpeed * Math.Clamp(dt, 0, 0.1f);
            moved = Math.Clamp(goal, -step, step);
        } else {
            // where it's going: refined in small steps; another way taken only if clearly better, there and on the way
            goal = AngleTo(was, Flat(Vector3.Transform(hold.SwingGoalWay, chestTurn), was));
            var goalCost = Cost(goal);
            void Near(float s) { var c = Cost(s); if(c < goalCost - 1e-4f) { goal = s; goalCost = c; } }
            const float fine = 3f * MathF.PI / 180;
            Near(Wrap(goal - fine)); Near(Wrap(goal + fine));
            if(MathF.Abs(goal) < 10f * MathF.PI / 180) Near(0);
            // (still blending in from the animation's arm - or where it's going past the shoulder's range already, the hand
            // about to let go: a way clearly better (a fifth, going past the range) taken at once, whatever's on the way
            // there. Swung over to it, the hand let go on the way: measured)
            // (after such a jump, none for a while: near the range's edge the prices of two ways both past it swap about from
            // frame to frame, and the elbow hopped between them - measured)
            var blending = hold.Weight < 0.999f;
            hold.SwingJumpWait = MathF.Max(0, hold.SwingJumpWait - Math.Clamp(dt, 0, 0.1f));
            var stuck = goalCost >= ShoulderHard && hold.SwingJumpWait <= 0;
            var jumped = false;
            foreach(var s in SwingSweep) {
                if(MathF.Abs(Wrap(s - goal)) < 10f * MathF.PI / 180) continue;
                var c = Cost(s);
                if(stuck ? c < goalCost * 0.8f : c < goalCost - SwingSwitch && (blending || Path(s, c) < goalCost - SwingSwitch)) {
                    goal = s;
                    goalCost = c;
                    jumped = blending || stuck;
                }
            }
            if(jumped && stuck) hold.SwingJumpWait = SwingJumpPause;
            var step = ElbowSwingSpeed * Math.Clamp(dt, 0, 0.1f);
            moved = jumped || blending ? goal : Math.Clamp(goal, -step, step);
        }
        var now = Swung(moved);
        var toChest = Quaternion.Inverse(chestTurn);
        hold.SwingWay = Vector3.Transform(now, toChest);
        hold.SwingGoalWay = Vector3.Transform(Swung(goal), toChest);
        hold.ElbowSwing = AngleTo(pole, now);
        hold.ShoulderGuess = ShoulderGuess(shoulder + dir * upperLength * cos + now * upperLength * sin);
        hold.SwingFrame = renderFrame;
        if(LoggingOn) {
            var (total, wristCost, sunkCost, shoulderCost) = Costs(moved);
            hold.ElbowSwingCost = total;
            hold.ElbowSwingParts = new Vector3(wristCost, sunkCost, shoulderCost);
        }
        return now;
    }
}
