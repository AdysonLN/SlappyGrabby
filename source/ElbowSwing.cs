using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// A plain hold's elbow (a hand on the skin, breasts, butt - not the penis grip, fingering or holding hands): swung round the
// shoulder-to-wrist line from the way it has (the animation's, the example poses'), so the wrist can turn the hand onto the
// spot and the arm stays out of the torsos - yours and, a hand on someone, theirs. Measured 2026-12-20: picked afresh each
// frame from steps 14 degrees apart, the elbow hopped up to 86 degrees and back (a hand on the face shook), and nothing kept
// the arm out of the body (reaching across yourself it went 10 cm through the chest). Here the swing is kept on the hold.
// On someone: searched round where it is, going somewhere else only for a clearly better way, at a steady pace.
// On your own body: every way round is priced - the joints' ranges, your body's own outline (ArmOutline.cs), and how far the arm
// is from the game's own arms (ArmComfort.cs) - and the elbow goes to the best on a spring (Settled). Over to your other arm the
// shoulder comes round forward too (Hands.cs, ShoulderAcross), and that arm comes forward to meet the hand (ArmMeet.cs).
public sealed partial class Plugin {
    private const float ElbowSwingSpeed = 120f * MathF.PI / 180;    // the most the elbow swings, radians a second
    private const float SwingEasyBend = 70f * MathF.PI / 180;       // the wrist bends this far at no price (WristLimited stops it at 90)
    private const float SwingEasyRoll = 140f * MathF.PI / 180;      // the forearm rolls this far at no price (stopped at 175)
    private const float SwingEasyRollOwn = 115f * MathF.PI / 180;     // (...on yourself: the game's own emotes roll it past 121 one frame in 1000)
    private const float SwingSwitch = 0.15f;                         // how much better another way has to be for the elbow to go there
    private const float SwingClear = 0.12f;                          // (model units) the torso counts less near the hand: none at it, all of it this far off
    private const float PathStep = 10f * MathF.PI / 180;            // (the way there looked at this often)
    private const float ShoulderHard = 100f;                         // (the price of a shoulder about to let the hand go)
    private const float SwingJumpPause = 0.6f;                       // (seconds: after jumping to another way, none again for this long)
    private const float SwingThrough = 5f;                           // (a price this high is an arm well into a body)
    private const int FingerTurns = 18;                              // (your own skin: the fingers tried this many ways, all the way round)
    private const float ArmAwkward = 10f;                            // (...and an arm this pricey whichever way they go is a bad one. Measured over 292 spots: under it none 3 cm in you, over 30 two in five)
    private const float ArmUnusual = 0.5f;                           // (...a spot just clicked: this much of what's only unusual about it isn't counted)
    private const int RestTriesAFrame = 3, RestTriesFirst = 8;       // (...then this many spots round there tried a frame - the arm not on its way yet, waiting for it: more)
    private const int RestMovesMost = 3;                             // (...and moved on this often at most)
    private const float RestSpotsWide = 0.15f, RestSpotsApart = 0.03f;   // (m, at rest: how far round it, and how far apart)
    private const float FingerTurnEasy = 90f * MathF.PI / 180;       // (how far off the hand shape's way costs 1, squared)
    private const float SlideNear = 0.05f, SlideFar = 0.15f;         // (m: a spot this near where the hand lies is slid to - by this far it's a new place)
    private const float SlideStays = 0.25f;                          // (m, at rest: ...slid to from no further than this: it may as well stay)
    private const float SlideAlike = 0.6f;                           // (...a spot instead of the one slid to faces within this of it: 53 degrees)
    private const float SlideKeep = 0.15f;                           // (...slid to: another way for the fingers has to be this much better)
    private const int SwingWays = 72;                                // (your own body: every way round, 5 degrees apart, its price kept over the last breaths)
    private const float SwingMemory = 3f;                            // (seconds: how far back - an idle breathes every 2 to 7)
    private const float SwingMoved = 0.05f;                          // (m, the wrist against the chest: moved this far, what was is forgotten)
    private const float SwingSettle = 0.1f;                          // (how much better a way right beside it has to be)
    private const float SwingSpring = 14f;                           // (1 / s: how it's eased over)
    private const float SwingFastest = 540f * MathF.PI / 180;        // (...and the fastest it goes, a second)
    private const float SwingOther = 1f, SwingOtherShare = 0.15f;    // (how much better a way further off has to be, and this much of its price more)
    private const float SwingLongPrice = 0.5f;                       // (what going the long way round costs)
    private const float SwingSlide = 0.05f;                          // (seconds: the prices follow this fast while it slides)
    private const float SwingRoundEvery = 0.5f;                      // (seconds: your outline read again this often)
    private const float SwingStill = 0.4f;                           // (seconds in one place: still)
    private const int SwingStillEvery = 6;                           // (...then a sixth of the ways priced a frame)
    private const float SwingTouch = 0.01f;                          // (model units: the arm this far in your outline is only touching)
    private const float PostureWeight = 3f, ComfortWeight = 6f;      // (what an elbow out of place costs, and an arm unlike the game's own)
    private const float RelaxWeight = 20f, RelaxTouch = 0.008f, RelaxDeep = 100f;   // (a hand low in front of you: what an elbow held out to the side costs, how much further the arm may rest on you for it - m - and how much dearer it gets with each metre deeper)
    private const float SwingSunk = 100f, SwingSunkOwn = 150f;       // (what the arm this deep in someone costs, and in you)
    private const float PostureFront = 0.15f, PostureMiddle = 4f;    // (a hand over on your other side: the elbow, and the forearm where it passes your middle, this much of the arm in front of the shoulder - the forearm behind it costs this much more)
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

    /// <summary>Spots on your own skin round one a hand could rest on instead (the same piece, not an arm), nearest first -
    /// itself the first. Round a spot on an arm: that arm's, all the way round it - its inside against your ribs, or its back, has
    /// no good arm to it, and the hand takes hold of it from the front or the outside instead.</summary>
    private static List<int> RestSpotsNear(SkinCloud cloud, int vertex, bool glides) {
        var found = new List<int> { vertex };
        if(cloud.RestGrid is not { } grid) return found;
        var from = cloud.Vertices[vertex];
        var arm = ArmOrHandSide(from.PartBone);
        var flat = arm < 0 || ArmSide(from.PartBone) < 0;   // (a hand has a back and a palm, as the body has a front and a back)
        var near = new List<(float Far, int Vertex)>();
        var cubes = (int)MathF.Ceiling(RestSpotsWide / RestGridSize);
        var (x, y, z) = ((long)MathF.Floor(from.Rest.X / RestGridSize), (long)MathF.Floor(from.Rest.Y / RestGridSize), (long)MathF.Floor(from.Rest.Z / RestGridSize));
        for(var dx = -cubes; dx <= cubes; dx++)
            for(var dy = -cubes; dy <= cubes; dy++)
                for(var dz = -cubes; dz <= cubes; dz++) {
                    if(!grid.TryGetValue(CubeKey(x + dx, y + dy, z + dz), out var cube)) continue;
                    foreach(var i in cube) {
                        var v = cloud.Vertices[i];
                        var away = Vector3.Distance(v.Rest, from.Rest);
                        // (from a hand or its wrist up the arm too, whatever piece that's from: one hanging out of this arm's reach)
                        if(away > RestSpotsWide || (v.Model != from.Model && (!from.ArmEnd || v.ArmEnd)) || v.TwoSided || !(ZoneDef.Touchable(v.Kind) || (glides && ZoneDef.GlidesOver(v.Kind))) || ArmOrHandSide(v.PartBone) != arm ||
                           (flat && Vector3.Dot(v.RestNormal, from.RestNormal) <= 0)) continue;   // (not round on the other side of you)
                        near.Add((away, i));
                        break;   // (one a cube)
                    }
                }
        near.Sort();
        foreach(var (_, i) in near) {
            var apart = true;
            foreach(var f in found) if(Vector3.DistanceSquared(cloud.Vertices[f].Rest, cloud.Vertices[i].Rest) < RestSpotsApart * RestSpotsApart) { apart = false; break; }
            if(apart) found.Add(i);
        }
        return found;
    }

    /// <summary>Your skin read again (other gear on, GPose's copy of you): the spots a hand on it was sent to, found in the new
    /// reading - without them it went back to the spot clicked, its arm through you again.</summary>
    private static void SameSpotIn(HandHold hold, SkinCloud cloud) {
        if(hold.ClickedCloud is not { } was || was == cloud || hold.ClickedVertex < 0 || hold.ClickedVertex >= was.Vertices.Count) return;
        int Same(int vertex) {
            if(vertex < 0 || vertex >= was.Vertices.Count) return -1;
            var (best, nearest) = (-1, float.MaxValue);
            foreach(var i in RestNear(cloud, was.Vertices[vertex].Rest)) {
                var v = cloud.Vertices[i];
                var far = Vector3.DistanceSquared(v.Rest, was.Vertices[vertex].Rest);
                if(far < nearest && !v.TwoSided && (ZoneDef.Touchable(v.Kind) || (ZoneDef.GlidesOver(v.Kind) && ZoneDef.GlidesOver(was.Vertices[vertex].Kind)))) (best, nearest) = (i, far);
            }
            return best;
        }
        var settled = hold.RestFor == hold.ClickedVertex && hold.RestTries == null && hold.FingersFor == hold.SpotVertex;
        int clicked = Same(hold.ClickedVertex), rest = hold.SpotVertex != hold.ClickedVertex ? Same(hold.SpotVertex) : -1;
        settled &= clicked >= 0 && (rest >= 0 || hold.SpotVertex == hold.ClickedVertex);
        if(clicked >= 0) (hold.ClickedVertex, hold.ClickedCloud) = (clicked, cloud);
        hold.RestCloud = hold.ClickedCloud;
        hold.RestVertex = settled ? rest : -1;
        hold.RestFor = settled || clicked < 0 ? hold.ClickedVertex : -2;
        hold.RestTries = null;
        hold.FingersFor = settled ? hold.SpotVertex : -1;
    }

    private readonly List<(float Far, Vector3 At, Vector3 Facing)> landsNear = new();

    /// <summary>Where a hand put on a skin point of your own would lie and what it'd face, as it does once it's landed: the middle of
    /// the nearest dozen points (AnchorHand), flat on the skin under the whole palm (SurfaceAround). By the point's own facing alone,
    /// a third of the spots found for a hand on your other arm were bad ones once it lay there.</summary>
    private unsafe bool LandsAt(Body body, hkaPose* pose, SkinCloud cloud, int vertex, int side, float wide, out Vector3 at, out Vector3 facing) {
        at = facing = default;
        if(!SkinPointNow(body, pose, cloud, cloud.Vertices[vertex], out var spot, out var own) || own == Vector3.Zero) return false;
        landsNear.Clear();
        var glides = !LalaGuard(body.Actor);
        foreach(var i in RestNear(cloud, cloud.Vertices[vertex].Rest)) {
            var v = cloud.Vertices[i];
            if(!(ZoneDef.Touchable(v.Kind) || (glides && ZoneDef.GlidesOver(v.Kind))) || ArmOrHandSide(v.PartBone) == side || ArmApart(v, cloud.Vertices[vertex]) || !SkinPointNow(body, pose, cloud, v, out var there, out var normal) || normal == Vector3.Zero) continue;
            landsNear.Add((Vector3.Distance(there, spot), there, normal));
        }
        landsNear.Sort((a, b) => a.Far.CompareTo(b.Far));
        Vector3 near = default, round = default;
        var count = Math.Min(landsNear.Count, 12);
        for(var k = 0; k < count; k++) { at += landsNear[k].At; near += landsNear[k].Facing; }
        if(count == 0) return false;
        at /= count;
        near = SafeNormal(near, own);
        var some = 0;
        foreach(var (_, there, normal) in landsNear) {
            var far = Vector3.Distance(there, at);
            if(far > wide) continue;
            round += normal * (1 - far / wide * 0.5f);
            some++;
        }
        facing = some < 6 ? near : SafeNormal(Vector3.Lerp(near, SafeNormal(round, near), 0.7f), near);
        return true;
    }

    /// <summary>Slid on over your own skin: the hand stays where it lies till the arm to the new spot's been priced (FindRest, the
    /// next frame). Drawn on to where this arm has no good way - down your other arm, hanging at your side - it went there first
    /// and looked for a better spot from there: the elbow round behind your back and through you.</summary>
    private void WaitTillPriced(HandHold hold, SkinCloud cloud) {
        if(hold.SpotWas >= 0 && hold.SpotWasIn == cloud && hold.ClickedVertex != hold.ClickedWas && hold.ClickedVertex >= 0 && hold.RestVertex < 0 && hold.FingersFor == hold.SpotWas &&
           !hold.Waiting && !hold.Releasing && !hold.Slap && !handsCheapNow) (hold.RestVertex, hold.RestCloud) = (hold.SpotWas, cloud);
        (hold.SpotWas, hold.ClickedWas, hold.SpotWasIn) = (hold.SpotVertex, hold.ClickedVertex, cloud);
    }

    /// <summary>A torso as a capsule round its spine (Instant Pose's CapsuleBody: the hips to the chest bone, 0.6 of half the
    /// shoulders' width thick), in your model space through <paramref name="toMine"/> - <paramref name="headToo"/>: the neck
    /// and head over it as well.</summary>
    private unsafe void AddTorsoCapsule(hkaPose* pose, Body body, Func<Vector3, Vector3> toMine, bool headToo = false) {
        if(!Read(pose, BoneIndex(body, pose, "j_kosi"), out var hips, out _) || !Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out _) ||
           !Read(pose, BoneIndex(body, pose, "j_ude_a_l"), out var left, out _) || !Read(pose, BoneIndex(body, pose, "j_ude_a_r"), out var right, out _)) return;
        var radius = 0.6f * Vector3.Distance(toMine(left), toMine(right)) / 2;
        if(float.IsFinite(radius) && radius > 0.01f && radius < 1f) swingCapsules.Add((toMine(hips), toMine(chest), radius));
        // the neck and the head, sized by the neck's length: without them a hand on the other side of your neck or face had the
        // arm straight through both
        if(!headToo) return;
        var skull = BoneIndex(body, pose, "j_kao");
        if(!Read(pose, BoneIndex(body, pose, "j_kubi"), out var neck, out _) || !Read(pose, skull, out var head, out var headTurn) || !ReferenceModelTurn(pose, skull, out var headRest)) return;
        var up = Vector3.Transform(Vector3.UnitY, Quaternion.Normalize(headTurn * Quaternion.Inverse(headRest))) * Vector3.Distance(neck, head);
        var size = Vector3.Distance(toMine(neck), toMine(head));
        if(!float.IsFinite(size) || size < 0.01f || size > 1f) return;
        swingCapsules.Add((toMine(neck), toMine(head), size * 0.48f));
        swingCapsules.Add((toMine(head + up * 0.3f), toMine(head + up * 1.15f), size * 0.78f));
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
        if(!skinTorso || hold.Actor == actor) {
            AddTorsoCapsule(pose, body, p => p, hold.Actor == actor);
            if(hold.Actor != actor && ObjectAlive(hold.Actor) && Pose(hold.Actor, out _) is var theirPose && theirPose != null && theirPose->ModelInSync != 0 &&
               Root(hold.Actor, out var tAt, out var tTurn, out var tScale)) {
                var back = Quaternion.Inverse(rootTurn);
                AddTorsoCapsule(theirPose, HandBody(hold.Actor), p => Vector3.Transform(tAt + Vector3.Transform(p * tScale, tTurn) - rootAt, back) / rootScale);
            }
        }
        // (your own body as it is, chest and all, not a bar round the spine: with that the forearm went through your chest to the
        // other arm. Its outline's read now and then - it only changes as you bend - and goes along with you in between)
        BodyRound round = default;
        var rounded = false;
        if(hold.Actor == actor) {
            hold.SwingRoundAge += dt;
            if(hold.Waiting || hold.SwingRoundAge > SwingRoundEvery) hold.SwingRound = null;
            using var reading = Time("elbow: body round");
            rounded = BodyRoundNow(actor, body, pose, side, hold.SwingRound, out round);
            if(rounded && hold.SwingRound == null) (hold.SwingRound, hold.SwingRoundAge) = (round.Far, 0);
            if(rounded && skins.TryGetValue(actor, out var skin) && skin.Done) ReadOutline(hold.Outline ??= new(), BodyFor(actor), pose, skin, round);
        }
        // (angles round the shoulder-to-wrist line, from where the elbow was last frame)
        Vector3 Flat(Vector3 v, Vector3 fallback) => SafeNormal(v - dir * Vector3.Dot(v, dir), fallback);
        float AngleTo(Vector3 from, Vector3 to) => MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), dir), Vector3.Dot(from, to));
        static float Wrap(float a) => a > MathF.PI ? a - 2 * MathF.PI : a < -MathF.PI ? a + 2 * MathF.PI : a;
        pole = Flat(pole, Vector3.UnitX);
        // (a hold already posed that only now comes here - a grip let go to a pat, a lock of hair now held loosely: from
        // where its elbow was, swung over at the usual pace, not jumped)
        var takenOver = !hold.HasElbowSwing && hold.Here >= 0.999f && lastPole != Vector3.Zero;
        var was = hold.HasElbowSwing ? Flat(Vector3.Transform(hold.SwingWay, chestTurn), pole) : takenOver ? Flat(lastPole, pole) : pole;
        var poleAt = AngleTo(was, pole);
        Vector3 Swung(float a) => Vector3.Transform(was, Quaternion.CreateFromAxisAngle(dir, a));
        var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * MathF.Max(d, 1e-4f)), -1, 1);
        var sin = MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
        float upperR = ArmRadius * config.ArmClearance, foreR = ForearmRadius * config.ArmClearance;
        var outline = rounded && hold.Outline is { Ready: true } read ? read : null;
        var picking = false;   // (trying the fingers' ways: Fingers)
        float Depth(Vector3 p, float r) {
            // (the shoulder / armpit always touches the body: not counted)
            if(Vector3.DistanceSquared(p, shoulder) < ShoulderZone * ShoulderZone) return 0;
            // (your own with the torso's skin: that instead of its capsule, the first - not while the fingers are picked: too many)
            var bySkin = skinTorso && !picking && !rounded;
            var deep = rounded ? (outline == null ? round.Deep(p) : MathF.Max(outline.Deep(round, p), -round.OffLegs(p))) + r - SwingTouch : bySkin ? r - TorsoGap(p) - TouchAllowed : 0;
            for(var k = rounded || bySkin ? 1 : 0; k < swingCapsules.Count; k++) deep = MathF.Max(deep, swingCapsules[k].R + r - SegmentDistance(p, swingCapsules[k].A, swingCapsules[k].B));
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
        var chestAt = Vector3.Zero;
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
        // a hand on yourself: the elbow under the hand (or the shoulder, whichever's higher), on its own side of the chest, and with
        // the hand up at the neck or the head in front of the shoulder - as the game's own arms have it (measured over its emotes, a
        // hand by the neck or head: 95 in 100 under the hand by 7% of the arm or more, and 4 cm or more off the middle; 99 in 100 in
        // front by 7% or more). Without it the elbow went up beside the head, over to the other shoulder, or back behind the head
        // (by the chest itself, lying or bent over too: chestTurn is only that with Steady Elbows on)
        var chest = hold.Actor == actor ? BoneIndex(body, pose, "j_sebo_c") : -1;
        Quaternion ownTurn = Quaternion.Identity, chestRest = Quaternion.Identity;
        var own = Read(pose, chest, out chestAt, out var chestNow) && ReferenceModelTurn(pose, chest, out chestRest);
        if(own) ownTurn = Quaternion.Normalize(chestNow * Quaternion.Inverse(chestRest));
        var armLength = upperLength + foreLength;
        var onArm = OnOtherArm(hold, actor, side);
        float Posture(Vector3 elbow) {
            if(!own) return 0;
            Vector3 up = Vector3.Transform(Vector3.UnitY, ownTurn), outward = Vector3.Transform(side == 0 ? Vector3.UnitX : -Vector3.UnitX, ownTurn);
            var handUp = Vector3.Dot(wristTarget - shoulder, up);
            var high = MathF.Max(0, Vector3.Dot(elbow - shoulder, up) - MathF.Max(0, handUp) + armLength * 0.07f);
            var over = MathF.Max(0, armLength * 0.08f - Vector3.Dot(elbow - chestAt, outward));
            var front = Vector3.Transform(Vector3.UnitZ, ownTurn);
            var elbowFront = Vector3.Dot(elbow - shoulder, front);
            var behind = MathF.Max(0, armLength * 0.1f - elbowFront) * SmoothStep(Math.Clamp(handUp / (armLength * 0.1f) + 1, 0, 1));
            // a hand over on your other side (your other arm, the far side of your waist): the elbow in front of you there too, not
            // round behind your back with the forearm through it (the emotes, a wrist past your middle: 99 in 100 have the elbow 15%
            // of the arm or more in front of the shoulder, at any height - and 5 frames in 106168 have that wrist behind the
            // shoulders at all. A spot well behind them - your back, a quarter of the arm or more behind - as it was: that's a hand
            // behind your back. Your other arm, hanging by your side, isn't that far back)
            var across = SmoothStep(Math.Clamp(-Vector3.Dot(wristTarget - chestAt, outward) / (armLength * 0.08f), 0, 1)) *
                (onArm ? 1 : SmoothStep(Math.Clamp(Vector3.Dot(wristTarget - shoulder, front) / (armLength * 0.1f) + 2.4f, 0, 1)));
            // (...and the forearm where it passes your middle: in front of the spine there, not behind it)
            float outElbow = Vector3.Dot(elbow - chestAt, outward), outWrist = Vector3.Dot(wristTarget - chestAt, outward);
            var middle = outElbow > 0 && outWrist < 0 ? outElbow / (outElbow - outWrist) : 1;
            var backOf = MathF.Max(0, armLength * PostureFront - Vector3.Dot(Vector3.Lerp(elbow, wristTarget, middle) - shoulder, front)) * across;
            behind = MathF.Max(behind, MathF.Max(0, armLength * PostureFront - elbowFront) * across);
            return (high * high + over * over + behind * behind + backOf * backOf * PostureMiddle) / (armLength * armLength * 0.01f);
        }
        // a hand low in front of you: the elbow hangs back beside you, not held out to the side or in front. Which way it bows off the
        // line from shoulder to wrist (0 straight out, 90 straight back), by how far out from the shoulder the wrist is, as in the
        // game's own emotes (their middle one: 70 to 85 with the wrist out from the shoulder, 60 under it, 36 with the hand at the
        // crotch). Nothing else said so - the typical arms hardly tell 0 from 60 - and the forearm's first touch of your hip had it
        // straight out (measured: 0 +- 20)
        (float Much, Vector3 Way) Relaxed() {
            if(!own) return (0, dir);
            Vector3 to = (wristTarget - shoulder) / armLength, front = Vector3.Transform(Vector3.UnitZ, ownTurn), outward = Vector3.Transform(side == 0 ? Vector3.UnitX : -Vector3.UnitX, ownTurn);
            var over = Vector3.Dot(to, outward);
            // (from the lower ribs down, in front of the shoulder, and not far over on your other side)
            var much = SmoothStep(Math.Clamp((-Vector3.Dot(to, Vector3.Transform(Vector3.UnitY, ownTurn)) - 0.35f) / 0.2f, 0, 1)) *
                SmoothStep(Math.Clamp((Vector3.Dot(to, front) - 0.05f) / 0.15f, 0, 1)) * SmoothStep(Math.Clamp((over + 0.45f) / 0.25f, 0, 1));
            if(much <= 0) return (0, dir);
            var aside = Flat(outward, Vector3.UnitX);
            var back = Vector3.Cross(dir, aside);
            if(Vector3.Dot(back, front) > 0) back = -back;
            var bow = (15 + 60 * SmoothStep(Math.Clamp((over + 0.35f) / 0.5f, 0, 1))) * MathF.PI / 180;
            return (much, aside * MathF.Cos(bow) + back * MathF.Sin(bow));
        }
        // (an arm nearly straight bows nowhere much: less of it)
        float RelaxPrice(float much, Vector3 way, Vector3 swungPole) =>
            much <= 0 ? 0 : (1 - Vector3.Dot(swungPole, way)) * much * MathF.Min(sin * upperLength / (armLength * 0.17f), 1) * RelaxWeight;
        // (how far it is from an arm of the game's own: ArmComfort.cs)
        var toRest = Quaternion.Inverse(ownTurn);
        float Uncomfort(Vector3 elbow) {
            if(!own) return 0;
            Vector3 InChest(Vector3 v) { v = Vector3.Transform(v, toRest); return side == 0 ? v : v with { X = -v.X }; }
            return ArmUncomfort(InChest(SafeNormal(elbow - shoulder, dir)), InChest(SafeNormal(wristTarget - elbow, dir)), InChest(fingerWay), InChest(palmFace));
        }
        float Cost(float swing) => Costs(swing).Total;
        // (most: a part of the price past that already - no part's under nothing - and the rest isn't worked out: float.MaxValue)
        (float Total, float Wrist, float Sunk, float Shoulder, float Relax) Costs(float swing, float most = float.MaxValue) {
            var swungPole = Swung(swing);
            var elbow = shoulder + dir * upperLength * cos + swungPole * upperLength * sin;
            var (relax, relaxWay) = Relaxed();
            // the wrist past what it does easily - its bend, and the forearm's roll - a rising price
            var wristPast = 0f;
            if(wristModel) {
                var (roll, bend) = WristTurn(elbow, swungPole);
                var bendPast = MathF.Max(0, bend - SwingEasyBend) / (15f * MathF.PI / 180);
                var rollPast = MathF.Max(0, MathF.Abs(roll) - (hold.Actor == actor ? SwingEasyRollOwn : SwingEasyRoll)) / (15f * MathF.PI / 180);
                wristPast = bendPast * bendPast + rollPast * rollPast;
            }
            var posture = Posture(elbow) * PostureWeight;
            if(wristPast + posture > most) return (float.MaxValue, 0, 0, 0, 0);
            // the arm in a body (from 40% down the upper arm; the forearm up to the wrist)
            var sunk = 0f;
            var rests = 0f;   // (hanging back: resting on you is free, deeper costs more and more. As much as that's off the plain price)
            void In(Vector3 p, float r) {
                var deep = Depth(p, r);
                sunk += deep;
                if(relax <= 0 || deep <= 0) return;
                var past = MathF.Max(0, deep - relax * RelaxTouch);
                rests += past * (1 + relax * RelaxDeep * past) - deep;
            }
            for(var k = 2; k <= 5; k++) In(Vector3.Lerp(shoulder, elbow, k / 5f), upperR);
            for(var k = 0; k <= 4; k++) In(Vector3.Lerp(elbow, wristTarget, k / 5f), foreR);
            sunk *= hold.Actor == actor ? SwingSunkOwn : SwingSunk;
            if(wristPast + posture + sunk > most) return (float.MaxValue, 0, 0, 0, 0);
            var relaxed = rests * SwingSunkOwn + RelaxPrice(relax, relaxWay, swungPole);
            // the shoulder past its range, from 10 degrees short of where the hand lets go: 1 per 4 degrees, squared - and
            // near the let go (4 short: 2 short, reaching for the other shoulder still let go), more than any arm in a body
            // costs. Measured: priced
            // like the torso, the arm reaching across yourself swung out of the chest and the hand let go
            // (the estimate's error learnt from the posed arm: ShoulderSeen)
            var shoulderCost = 0f;
            var over = MathF.Max(0, ShoulderGuess(elbow) + hold.ShoulderBias - (JointLimitRoom - 10f));
            // (your own body never lets go of you: no such wall there. With it, the arm went through your neck to the far shoulder
            // sooner than a few degrees further round in front of you)
            if(over > 0) shoulderCost = over / 4 * (over / 4) + (over > 6 && hold.Actor != actor ? ShoulderHard + (over - 6) * 10 : 0);
            // and a little for going off the elbow's own way
            var off = Wrap(swing - poleAt) / MathF.PI;
            return (wristPast + sunk + shoulderCost + (own ? 0 : off * off * 0.5f) + posture + Uncomfort(elbow) * ComfortWeight + relaxed, wristPast, sunk, shoulderCost, relaxed);
        }
        // the worst on the way there (the short way round): a better way the elbow would have to swing through a bad one to get
        // to isn't better (swung through the shoulder's range, the hand let go on the way)
        float Path(float to, float there) {
            var worst = there;
            var steps = (int)MathF.Ceiling(MathF.Abs(to) / PathStep);
            for(var k = 1; k < steps; k++) worst = MathF.Max(worst, Cost(to * k / steps));
            return worst;
        }
        // a hand on your own skin: which way its fingers go, once for each spot it lands on. The hand shape's way is one pose's, and
        // from elsewhere on you the arm may have no way to it at all (a hand on the far side of the neck: the elbow up at the other
        // shoulder, the forearm coming back). So the hand's turned round on the spot, as little as leaves the arm a good way there:
        // each turn priced by its best elbow, how far it is off the shape's and off the fingers as they are, and the wrist's comfort
        // (that's free here only to half of what it's made to do)
        // (slide: slid on a little way from where it lay, 0 to 1 - the fingers as they are then, one more way to try, and kept
        // unless another's clearly better for the arm. Sliding over your head they swung a quarter round and more from one spot
        // to the next - each spot's own hand shape's way, in steps)
        var fingersPrice = 0f;   // (the last one's whole price: the arm's, and how far the fingers have to turn for it)
        var fingersComfort = 0f;   // (...and how much of the arm's is how far it is from the game's own)
        // (how much a spot is one slid on to from where the hand lies - none of it while the hand's only just taken)
        float Slid(Vector3 palmAt) => surfaceOn && hold.FingersFor != -2 && !hold.Waiting
            ? 1 - Math.Clamp((Vector3.Distance(palmAt, hold.OwnPalmAt) - SlideNear) / (SlideFar - SlideNear), 0f, 1f) : 0;
        (float Arm, float Turn) Fingers(Vector3 palmAt, Vector3 palm, Vector3 fingers, int turns, bool fromNow, float slide = 0) {
            var keep = (shoulder, collarTurn, dir, d, wristTarget, fingerWay, palmFace, pole, was, poleAt, cos, sin);
            if(!ArmRange(upperLength, foreLength, 0.999f, out var near, out var far)) return (0, 0);
            picking = true;
            // (the shoulder too: the collarbone's still on its way on a hold's first frames)
            if(parent >= 0 && Read(pose, parent, out var collarAt, out _)) {
                shoulder = collarAt + Vector3.Transform(shoulder - collarAt, hold.ShoulderLeft);
                collarTurn = Quaternion.Normalize(hold.ShoulderLeft * collarTurn);
            }
            float best = float.MaxValue, bestTurn = 0, bestArm = float.MaxValue;
            var nowFlat = keep.fingerWay - palm * Vector3.Dot(keep.fingerWay, palm);
            var asNow = slide > 0 && fromNow && nowFlat.LengthSquared() > 0.01f;
            for(var k = asNow ? -1 : 0; k < turns; k++) {
                var turn = k < 0 ? MathF.Atan2(Vector3.Dot(Vector3.Cross(fingers, nowFlat), palm), Vector3.Dot(fingers, nowFlat)) : Wrap(k * 2 * MathF.PI / turns);
                palmFace = palm;
                fingerWay = Vector3.Transform(fingers, Quaternion.CreateFromAxisAngle(palm, turn));
                var to = palmAt - Vector3.Transform(hold.PlainPalm, TurnFrame(hold.PlainFingers, hold.PlainNormal, fingerWay, palmFace)) - shoulder;
                var reach = to.Length();
                dir = SafeNormal(to, -Vector3.UnitY);
                d = Math.Clamp(reach, near, far);
                wristTarget = shoulder + dir * d;
                cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * MathF.Max(d, 1e-4f)), -1, 1);
                sin = MathF.Sqrt(MathF.Max(0, 1 - cos * cos));
                was = pole = Flat(keep.pole, Vector3.UnitX);
                poleAt = 0;
                var price = turn * turn / (FingerTurnEasy * FingerTurnEasy) * (1 - 0.75f * slide);
                if(fromNow) { var off = MathF.Acos(Math.Clamp(Vector3.Dot(fingerWay, keep.fingerWay), -1, 1)); price += off * off / (FingerTurnEasy * FingerTurnEasy) * (0.5f + 1.5f * slide) + (k < 0 ? 0 : SlideKeep * slide); }
                // (the spot out of the arm's reach - or nearer than it folds: 2 a centimetre)
                var missed = MathF.Abs(reach - d) * 200;
                if(price + missed >= best) continue;
                var arm = float.MaxValue;
                var armComfort = 0f;
                foreach(var s in SwingSweep) {
                    // (dearer than the best elbow so far, or than these fingers may be: not it. A hair more allowed, for how it's rounded)
                    var (c, _, _, _, relaxed) = Costs(s, MathF.Min(arm, best - price - missed) * 1.001f + 0.01f);
                    c -= relaxed;   // (how relaxed the elbow hangs picks its own way, not the spot or the fingers)
                    if(c >= arm) continue;
                    if(!wristModel) { arm = c; continue; }
                    var swungPole = Swung(s);
                    var (roll, bend) = WristTurn(shoulder + dir * upperLength * cos + swungPole * upperLength * sin, swungPole);
                    var rollPast = MathF.Max(0, MathF.Abs(roll) - SwingEasyRoll / 2) / (30f * MathF.PI / 180);
                    var bendPast = MathF.Max(0, bend - SwingEasyBend / 2) / (30f * MathF.PI / 180);
                    c += rollPast * rollPast + bendPast * bendPast;
                    if(c < arm) (arm, armComfort) = (c, Uncomfort(shoulder + dir * upperLength * cos + swungPole * upperLength * sin) * ComfortWeight);
                }
                arm += missed;
                price += arm;
                if(price < best) { best = price; bestTurn = turn; bestArm = arm; fingersComfort = armComfort; }
            }
            (shoulder, collarTurn, dir, d, wristTarget, fingerWay, palmFace, pole, was, poleAt, cos, sin) = keep;
            picking = false;
            fingersPrice = best;
            return (bestArm, bestTurn);
        }
        void PickFingers() {
            // (as it'll lie there: it turns and glides there bit by bit - priced as it was on landing, a third came out a bad arm)
            var palm = hold.LandPalm != Vector3.Zero ? hold.LandPalm : hold.OwnPalm;
            var fingers = Vector3.Transform(hold.OwnFingers, FromTo(hold.OwnPalm, palm));
            var slide = hold.LandPalm != Vector3.Zero ? Slid(hold.LandPalmAt) : 0;
            (hold.FingerPrice, hold.FingerTurn) = Fingers(hold.LandPalm != Vector3.Zero ? hold.LandPalmAt : hold.OwnPalmAt, palm, fingers, FingerTurns, hold.FingersFor != -2, slide);
            hold.FingersFor = hold.SpotVertex;
            // (kept as drawn, against the skin's bone: Customize+'s sizes are undone after that's read)
            var way = Vector3.Transform(fingers, Quaternion.CreateFromAxisAngle(palm, hold.FingerTurn));
            if(Matrix4x4.Invert(hold.HandUndo, out var drawn)) way = SafeNormal(Vector3.TransformNormal(way, drawn), way);
            // (your collarbone on this side has this hand's shoulder lift on it by now: read back before that, so without it)
            if(!Read(pose, hold.SkinBone, out _, out var skinTurn)) hold.FingersOnSkin = Vector3.Zero;
            else {
                if(config.ShoulderHelp > 0 && hold.SkinBone == BoneIndex(body, pose, $"j_sako_{SideName[side]}"))
                    skinTurn = Quaternion.Normalize(Quaternion.Inverse(hold.Shoulder) * skinTurn);
                hold.FingersOnSkin = Vector3.Transform(way, Quaternion.Inverse(skinTurn));
            }
            // (just taken: at once - it's blending in anyway. Else it turns there as any hand does)
            if(hold.Waiting) { hold.SmoothFace = palm; hold.SmoothFingers = Vector3.Transform(fingers, Quaternion.CreateFromAxisAngle(palm, hold.FingerTurn)); }
        }
        // and a spot the arm has no good way to whichever way the fingers go (the back of your other shoulder, or of your neck: the
        // game's own arms never go there either - through your neck, or the elbow at the other shoulder): the hand rests on the
        // nearest skin it has one to. A few spots tried a frame, nearest first; none good: the best of them, if much better
        void FindRest() {
            if(hold.ClickedCloud is not { RestGrid: not null } cloud || hold.ClickedVertex < 0 || hold.ClickedVertex >= cloud.Vertices.Count) return;
            if(hold.RestCloud != cloud) { hold.RestCloud = cloud; hold.RestVertex = -1; hold.RestFor = -2; hold.RestTries = null; }
            if(hold.RestFor != hold.ClickedVertex) {
                // (slid on from a spot it was moved to: stays there till it's known where next - the one clicked looked at first)
                var moved = hold.RestVertex >= 0;
                if(!moved && hold.FingersFor != hold.ClickedVertex) return;
                hold.RestFor = hold.ClickedVertex;
                hold.RestSlid = moved;
                hold.RestTries = null;
                // (just clicked: there, if it's only an unusual arm and not a bad one)
                if(!moved && hold.FingerPrice - fingersComfort * ArmUnusual <= ArmAwkward) return;
                hold.RestTries = RestSpotsNear(cloud, hold.ClickedVertex, !LalaGuard(actor));
                hold.RestTry = moved ? 0 : 1;
                hold.RestMoves = 0;
                hold.RestLanding = false;
                hold.RestBest = hold.ClickedVertex;
                hold.RestBestPrice = moved ? float.MaxValue : hold.FingerPrice * 0.6f;
                // (slid on: where it lies is as good as any near by, if the arm's well off there)
                // (your other arm: from anywhere along it, or its shoulder - it goes down it as far as this arm does)
                if(moved && hold.FingersFor == hold.RestVertex && cloud.Vertices[hold.RestVertex] is var lies && cloud.Vertices[hold.ClickedVertex] is var asked &&
                   Vector3.Distance(lies.Rest, asked.Rest) < (ArmOrHandSide(asked.PartBone) >= 0 ? SlideStays * 2 : SlideStays))
                    (hold.RestBest, hold.RestBestPrice) = (hold.RestVertex, hold.FingerPrice * 0.6f);
            }
            if(hold.RestTries is not { } tries) return;
            if(hold.RestLanding) {
                // (there now: the skin round a spot isn't always as its own point says - a bad arm after all, on to the next)
                if(hold.FingersFor != hold.SpotVertex) return;
                hold.RestLanding = false;
                if(hold.FingerPrice <= ArmAwkward * 1.2f) { hold.RestTries = null; return; }
                if(hold.FingerPrice < hold.RestBestPrice) { hold.RestBest = hold.SpotVertex; hold.RestBestPrice = hold.FingerPrice; }
                if(hold.RestMoves >= RestMovesMost) hold.RestTry = tries.Count;   // (enough: the best so far)
            }
            var skinBody = BodyFor(actor);
            var rest = -1;
            // (slid on, but not over an arm: only to skin facing about as the spot under the mouse does. Over the hip there was a better arm
            // to a spot down in a crease: the hand stopped, and set off round you for it)
            var askedOut = Vector3.Zero;
            var alike = hold.RestSlid && ArmOrHandSide(cloud.Vertices[hold.ClickedVertex].PartBone) < 0 && SkinPointNow(skinBody, pose, cloud, cloud.Vertices[hold.ClickedVertex], out _, out askedOut) && askedOut != Vector3.Zero;
            for(var n = 0; n < (hold.Waiting ? RestTriesFirst : RestTriesAFrame) && hold.RestTry < tries.Count && rest < 0; n++, hold.RestTry++) {
                var v = tries[hold.RestTry];
                if(!LandsAt(skinBody, pose, cloud, v, side, 0.05f / MathF.Max(rootScale.Y, 0.01f), out var at, out var outward)) continue;
                if(alike && v != hold.ClickedVertex && Vector3.Dot(outward, askedOut) < SlideAlike) continue;
                var palm = SafeNormal(Vector3.TransformNormal(-outward, hold.HandUndo), -outward);
                // (slid on: a spot the hand can lie on as its fingers are - one it has to turn right round for only if the arm's
                // well off there. Taken by the arm alone, the hand went from one such spot to the next along the top of your
                // head, its fingers swinging right round at each)
                var tryAt = Vector3.Transform(at + outward * hold.OwnLift, hold.HandUndo);
                var slid = Slid(tryAt);
                var arm = Fingers(tryAt, palm, Vector3.Transform(hold.OwnFingers, FromTo(hold.OwnPalm, palm)), FingerTurns / 2, slid > 0, slid).Arm;
                if(slid > 0) arm = MathF.Max(arm, fingersPrice);
                if(arm <= ArmAwkward) rest = v;
                else if(arm < hold.RestBestPrice) { hold.RestBest = v; hold.RestBestPrice = v == hold.ClickedVertex ? arm * 0.6f : arm; }
            }
            if(rest < 0 && hold.RestTry < tries.Count) return;
            hold.RestLanding = rest >= 0;
            hold.RestMoves++;
            if(rest < 0) { rest = hold.RestBest; hold.RestTries = null; }
            var before = hold.SpotVertex;
            hold.RestVertex = rest == hold.ClickedVertex ? -1 : rest;
            if(hold.SpotVertex == before) { hold.RestTries = null; return; }
            hold.AnchorWheel = float.NaN;   // (lands there, gliding over - or at once, hardly taken yet)
            if(hold.Waiting) { hold.Anchor = null; hold.SmoothOut = Vector3.Zero; }
        }
        if(hold.Actor == actor && hold.OwnFingers != Vector3.Zero && hold.PlainFingers != Vector3.Zero) {
            // (letting go: as it is. A slap: where it was aimed)
            using var timed = Time("elbow: fingers, rest");
            if(hold.FingersFor == -2 || (!handsCheapNow && !hold.Releasing && hold.FingersFor != hold.SpotVertex)) PickFingers();
            if(!handsCheapNow && !hold.Releasing && !hold.Slap) FindRest();
        }
        // a hand on your own body: the elbow goes to the best way there is and stays there. Every way's price is kept over the last
        // breaths while the hand's still (followed as it went, the best way moved about with every breath and the elbow ticked like a
        // clock), and near enough as it is now while it slides. Over to another way only for one clearly better, the way round that
        // goes through less of you, on a spring
        (float Goal, float Moved) Settled() {
            float At(Vector3 chestWay) => AngleTo(was, Flat(Vector3.Transform(chestWay, chestTurn), was));
            const float apart = 2 * MathF.PI / SwingWays;
            var fromChest = Vector3.Transform(wristTarget - shoulder, Quaternion.Inverse(chestTurn));
            if(hold.SwingPrices is not { } prices || hold.Waiting) {
                hold.SwingPrices = prices = hold.SwingPrices ?? new float[SwingWays];
                hold.SwingZero = hold.SwingWay;
                hold.SwingFrom = fromChest;
                hold.SwingAge = 0;
                hold.SwingLong = 0;
                for(var k = 0; k < SwingWays; k++) prices[k] = Cost(Wrap(k * apart));
            } else {
                if(Vector3.DistanceSquared(hold.SwingFrom, fromChest) > SwingMoved * SwingMoved) { hold.SwingFrom = fromChest; hold.SwingAge = 0; }
                hold.SwingAge += dt;
                var part = 1 - MathF.Exp(-dt / Math.Clamp(hold.SwingAge / 2, SwingSlide, SwingMemory));
                // (still: a few of them a frame)
                var every = hold.SwingAge < SwingStill ? 1 : SwingStillEvery;
                part = 1 - MathF.Pow(1 - part, every);
                var zeroNow = At(hold.SwingZero);
                for(var k = renderFrame % every; k < SwingWays; k += every) prices[k] += (Cost(Wrap(zeroNow + k * apart)) - prices[k]) * part;
            }
            var zero = At(hold.SwingZero);
            float Kept(float swing) {
                var at = (Wrap(swing - zero) + 2 * MathF.PI) / apart;
                var k = (int)at;
                return prices[k % SwingWays] + (prices[(k + 1) % SwingWays] - prices[k % SwingWays]) * (at - k);
            }
            // (how much there is on the way there, over what the two ends cost)
            float Hill(float to, float there) {
                var hill = 0f;
                var steps = (int)MathF.Ceiling(MathF.Abs(to) / apart);
                for(var n = 1; n < steps; n++) hill += MathF.Max(0, Kept(Wrap(to * n / steps)) - there);
                return hill / SwingWays;
            }
            var goal = At(hold.SwingGoalWay);
            var price = Kept(goal);
            // (the bottom of where it is: a way right beside it, downhill all the way)
            for(var n = 0; n < SwingWays; n++) {
                float left = Kept(Wrap(goal - apart)), right = Kept(Wrap(goal + apart));
                if(MathF.Min(left, right) >= price - SwingSettle) break;
                (goal, price) = left < right ? (Wrap(goal - apart), left) : (Wrap(goal + apart), right);
            }
            // (and any other, clearly better)
            var other = -1;
            for(var k = 0; k < SwingWays; k++) if(prices[k] < price - SwingOther - price * SwingOtherShare && (other < 0 || prices[k] < prices[other])) other = k;
            if(other >= 0) {
                goal = Wrap(zero + other * apart);
                var round = goal > 0 ? goal - 2 * MathF.PI : goal + 2 * MathF.PI;
                hold.SwingLong = Hill(round, price) + SwingLongPrice * MathF.Abs(round - goal) / MathF.PI < Hill(goal, price) ? MathF.Sign(round) : 0;
            }
            if(hold.Waiting) { hold.SwingSpeed = 0; hold.SwingLong = 0; return (goal, goal); }
            // (the long way round: till the short one's the same way)
            var go = hold.SwingLong != 0 && MathF.Sign(goal) != hold.SwingLong ? goal + 2 * MathF.PI * hold.SwingLong : goal;
            if(go == goal) hold.SwingLong = 0;
            // (a spring, its speed kept from frame to frame)
            var push = (hold.SwingSpeed - go * SwingSpring) * dt;
            var fade = MathF.Exp(-SwingSpring * dt);
            var moved = Math.Clamp(go + (-go + push) * fade, -SwingFastest * dt, SwingFastest * dt);
            hold.SwingSpeed = Math.Clamp((hold.SwingSpeed - push * SwingSpring) * fade, -SwingFastest, SwingFastest);
            return (goal, moved);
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
            hold.SwingPrices = null;
        } else if(handsCheapNow) {
            // (a pair's arm some way off: no search - on to where it was going)
            goal = AngleTo(was, Flat(Vector3.Transform(hold.SwingGoalWay, chestTurn), was));
            var step = ElbowSwingSpeed * Math.Clamp(dt, 0, 0.1f);
            moved = Math.Clamp(goal, -step, step);
        } else if(own) {
            (goal, moved) = Settled();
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
            // (your own body: an arm already through you swings over to a way half as bad whatever's on the way there - it never
            // lets go of you, and kept for the way there it stayed through your head)
            var through = hold.Actor == actor && goalCost >= SwingThrough;
            var jumped = false;
            foreach(var s in SwingSweep) {
                if(MathF.Abs(Wrap(s - goal)) < 10f * MathF.PI / 180) continue;
                var c = Cost(s);
                if(stuck ? c < goalCost * 0.8f : c < goalCost - SwingSwitch && (blending || (through && c < goalCost * 0.5f) || Path(s, c) < goalCost - SwingSwitch)) {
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
            var (total, wristCost, sunkCost, shoulderCost, _) = Costs(moved);
            hold.ElbowSwingCost = total;
            hold.ElbowSwingParts = new Vector3(wristCost, sunkCost, shoulderCost);
        }
        return now;
    }
}
