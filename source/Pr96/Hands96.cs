using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// PR 96's side of Hands.cs (its own version of what's changed there): see Arm96.cs.
public sealed partial class Plugin {
    internal bool ShowHandDots;   // (the skin points a hand goes by, wanted for a test view)

    private unsafe void PoseFingers96(Body body, hkaPose* pose, int side, HashSet<int> touched, float open, (string Joint, string Next, Vector3 Way)[] joints) {
        if(!HandFrame(body, pose, side, out var f, out var n, out var sAxis)) return;
        var s = SideName[side];
        var mirror = side == 0 ? -1f : 1f;   // the grip was taken from a right hand
        Vector3 InHand(Vector3 way) => Vector3.Normalize(f * way.X + n * way.Y + sAxis * way.Z * mirror);
        // a looser grip (for a thicker shaft): every joint bends less - each one only part of the way from the joint
        // before it (the knuckles from the hand); the thumb swings back out toward where it rests
        var keep = 1 - open * 0.55f;
        var before = f;                // the direction the previous joint of this finger points (ends up pointing)
        var turnSoFar = Quaternion.Identity;
        string? finger = null;
        foreach(var (joint, next, way) in joints) {
            var name = joint[..joint.LastIndexOf('_')];
            if(name != finger) { finger = name; before = f; turnSoFar = Quaternion.Identity; }
            var index = BoneIndex(body, pose, $"{joint}_{s}");
            if(!Read(pose, index, out var at, out var turnNow)) continue;
            // (the tip bone, iv_*_c, is only on some skeletons: the grip being tried goes without it by the way the last
            // bone points; everything else skips that joint, as before)
            var tipless = gripJoints && joints == GripJoints;
            var nextIndex = tipless && gripNoTips && next.StartsWith("iv_", StringComparison.Ordinal) ? -1 : BoneIndex(body, pose, $"{next}_{s}");
            if(!Read(pose, nextIndex, out var nextAt, out _)) {
                if(!tipless || !EndWay(pose, index, turnNow, out var endWay)) continue;
                nextAt = at + endWay;
            }
            var wanted = InHand(way);
            if(open > 0) {
                // the thumb swings out wide - off the palm and away from the fingers
                if(name == "j_oya") wanted = Vector3.Transform(wanted, Quaternion.Slerp(Quaternion.Identity,
                    FromTo(wanted, InHand(ThumbOpen)), Math.Clamp(open * config.ThumbOpen, 0, 1)));
                else {
                    var carried = Vector3.Transform(wanted, turnSoFar);                 // after the joints before it opened
                    var opened = Vector3.Transform(before, Quaternion.Slerp(Quaternion.Identity, FromTo(before, carried), keep));
                    turnSoFar = Quaternion.Normalize(FromTo(carried, opened) * turnSoFar);
                    wanted = opened;
                }
            }
            before = wanted;
            RotateSubtree(body, pose, index, at, FromTo(nextAt - at, wanted), touched);
        }
        // the thumb: exactly as in the example pose (its roll too, which no aiming gets right)
        var exact = joints == GripJoints ? (side == 1 ? ThumbPenisRight : ThumbPenisLeft)
            : joints == BreastGrip.Joints ? (side == 0 ? ThumbBreastLeft : ThumbBreastRight)
            : joints == ButtGrip.Joints ? (side == 0 ? ThumbButtLeft : ThumbButtRight) : null;
        if(exact != null) ExactThumb(body, pose, side, exact, touched);
        // (cupped: the ring and little fingers drawn in first - then they close round it from there)
        var cupped = gripCupped && joints == GripJoints && tubeOn;
        if(cupped) CupHand(body, pose, side, n, touched);
        // then each finger curls as one (both joints together - or joint by joint) until it just touches - eased, not snapped
        if((tubeOn || contactOn) && config.WrapFingers && wrapHold != null && !handsCheapNow) using(Time("hands: fingers wrap")) WrapFingers96(body, pose, side, touched, wrapHold, cupped ? n : null);
    }

    /// <summary>A way turned toward another for this frame, the shortest way round: eased (<paramref name="ease"/>: how
    /// quickly, as for a fade) and no quicker than <paramref name="most"/> radians a second.</summary>
    private static Vector3 EaseToward(Vector3 from, Vector3 to, float dt, float ease, float most) {
        from = SafeNormal(from, to);
        to = SafeNormal(to, from);
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(from, to), -1f, 1f));
        if(angle < 1e-4f) return to;
        dt = Math.Clamp(dt, 0, 0.1f);
        var take = MathF.Min(angle * (1 - MathF.Exp(-dt * ease)), most * dt);
        // (straight back: any way round will do - one square to it)
        var axis = SafeNormal(Vector3.Cross(from, to), SafeNormal(Vector3.Cross(from, Vector3.UnitY), Vector3.UnitX));
        return SafeNormal(Vector3.Transform(from, Quaternion.CreateFromAxisAngle(axis, take)), to);
    }
    private const float RollUnwind = 25f * MathF.PI / 180;
    private const float WristTurnMost = 900f * MathF.PI / 180;   // (a second: your own hand on you, the roll and the bend as drawn)

    /// <summary>Turns the hand by <paramref name="turn"/> the way an arm does: its roll round the forearm shared out -
    /// half by the forearm (from the elbow), more at the wrist (its helper bone), all of it in the hand - and the rest a
    /// bend at the wrist, each only as far as an arm goes.</summary>
    /// <summary>The hand's <paramref name="turn"/> split as an arm does it: its roll round the forearm (kept on the side it
    /// went last frame, held to what a forearm turns) and the bend left at the wrist (held to what a wrist bends).
    /// <paramref name="store"/>: noted on the hold as this frame's (the last round).</summary>
    private static void SplitWristTurn96(Vector3 axis, Quaternion turn, HandHold hold, bool store, out float roll, out Quaternion bend) {
        // split the turn: its roll round the forearm, and the bend that's left
        var along = Vector3.Dot(new Vector3(turn.X, turn.Y, turn.Z), axis);
        var rollQ = new Quaternion(axis * along, turn.W);
        if(rollQ.LengthSquared() < 1e-8f) rollQ = Quaternion.Identity;
        rollQ = Quaternion.Normalize(rollQ);
        roll = 2 * MathF.Atan2(along, rollQ.W);                      // signed, round the forearm
        if(roll > MathF.PI) roll -= 2 * MathF.PI;
        if(roll < -MathF.PI) roll += 2 * MathF.PI;
        var (hadRoll, rollWas) = (hold.HasRoll, hold.Roll);
        // round the back (near a half turn either way): the way it went last frame, not flipping sides each frame
        var unwinds = false;
        if(hold.HasRoll) {
            var near = roll;
            if(roll - hold.Roll > MathF.PI) near -= 2 * MathF.PI;
            else if(hold.Roll - roll > MathF.PI) near += 2 * MathF.PI;
            // (your own hand on you: well past a half turn that way, the forearm goes back round to the easy side, the hand staying
            // as it is. Held at its limit till the hand's way was back, it stayed wrung for as long as the hand lay there. A hand
            // keeping still too: on the back of your belly it stayed wrung 163 degrees, 69 this way. Someone else's: kept on last
            // frame's side, a hand coming round to their throat spun the long way to get back)
            unwinds = (hold.WristStep > 0 || hold.OwnBody) && near != roll && (hold.Unwinds || MathF.Abs(near) > MathF.PI + RollUnwind);
            if(!unwinds) roll = near;
        }
        // holding hands: only as far as a forearm turns comfortably (the palm a bit off rather than the forearm wrung)
        var maxRoll = ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand ? MaxHoldingRoll : MaxForearmRoll;
        roll = Math.Clamp(roll, -maxRoll, maxRoll);
        // (the bend is what's left of the turn once the clamped roll is taken out)
        bend = Quaternion.Normalize(turn * Quaternion.Inverse(Quaternion.CreateFromAxisAngle(axis, roll)));
        var bendAngle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(bend.W), 0, 1));
        if(bendAngle > MaxWristBend) bend = Quaternion.Slerp(Quaternion.Identity, bend, MaxWristBend / bendAngle);
        // (your own hand on you: both as drawn no faster than this. The hand's way come right round, the forearm held at
        // its limit till the way was back on its side, then let go: a half turn back in one frame, the wrist's bend
        // over to its other side with it)
        if(hold.WristStep > 0 && hadRoll && hold.WristAxis != Vector3.Zero) {
            // (the two as one turn of the hand, the short way round to the new one - each on its own, the roll unwound
            // while the bend went over: the hand swung most of the way round to get a quarter turn on)
            var carried = FromTo(hold.WristAxis, axis);
            var was = Quaternion.Normalize(carried * hold.WristDrawn * Quaternion.Inverse(carried));
            var off = Quaternion.Normalize(bend * Quaternion.CreateFromAxisAngle(axis, roll) * Quaternion.Inverse(was));
            var angle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(off.W), 0, 1));
            if(angle > hold.WristStep || MathF.Abs(roll - rollWas) > hold.WristStep) {
                var now = angle > hold.WristStep ? Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, off, hold.WristStep / angle) * was) : Quaternion.Normalize(bend * Quaternion.CreateFromAxisAngle(axis, roll));
                // (split again: the forearm's roll on toward that turn's own, on the side it was, as far as a frame
                // goes - the bend whatever's left of it)
                var round = Vector3.Dot(new Vector3(now.X, now.Y, now.Z), axis);
                var its = MathF.Abs(round) + MathF.Abs(now.W) < 1e-4f ? rollWas : 2 * MathF.Atan2(round, now.W);
                var toward = unwinds ? roll : rollWas;
                while(its - toward > MathF.PI) its -= 2 * MathF.PI;
                while(toward - its > MathF.PI) its += 2 * MathF.PI;
                roll = rollWas + Math.Clamp(Math.Clamp(its, -maxRoll, maxRoll) - rollWas, -hold.WristStep, hold.WristStep);
                bend = Quaternion.Normalize(now * Quaternion.Inverse(Quaternion.CreateFromAxisAngle(axis, roll)));
                // (what the roll couldn't take this frame is in the bend, and that's left past what a wrist bends for the
                // frames it lasts: held to it here as above, the hand as drawn was no longer the turn it was eased to,
                // and stepped - the wrist 19 mm in a frame on a slide over your head, against 11. Measured)
            }
        }
        if(store) {
            hold.Roll = roll;
            hold.HasRoll = true;
            hold.Unwinds = unwinds;
            hold.WristBend = bendAngle;
            hold.WristDrawn = Quaternion.Normalize(bend * Quaternion.CreateFromAxisAngle(axis, roll));
            hold.WristAxis = axis;
        }
    }

    private bool SurfaceAround96(Vector3 spot, float radius, out Vector3 facing, out Vector3 roundWay, out float roundness) {
        facing = roundWay = default; roundness = 0;
        var wide = radius * 1.8f;
        ContactsRound(spot, wide);
        var sum = Vector3.Zero;
        var count = 0;
        for(var i = 0; i < contactAt.Count; i++) {
            var d = Vector3.Distance(contactAt[i], spot);
            if(d > radius) continue;
            sum += contactNormal[i] * (1 - d / radius * 0.5f);
            count++;
        }
        if(count < 6 || sum.LengthSquared() < 1e-8f) return false;
        facing = Vector3.Normalize(sum);
        // how the facings spread over a wider patch: they change most going round a rounded part
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        var n = 0;
        for(var i = 0; i < contactAt.Count; i++) {
            if(Vector3.Distance(contactAt[i], spot) > wide) continue;
            var dn = contactNormal[i] - facing;
            xx += dn.X * dn.X; xy += dn.X * dn.Y; xz += dn.X * dn.Z; yy += dn.Y * dn.Y; yz += dn.Y * dn.Z; zz += dn.Z * dn.Z;
            n++;
        }
        if(n < 6) return true;
        // its biggest spread direction (a few rounds of the power method), flat to the skin
        var v = SafeNormal(Vector3.Cross(facing, Vector3.UnitY), Vector3.UnitX);
        for(var k = 0; k < 8; k++) {
            var next = new Vector3(xx * v.X + xy * v.Y + xz * v.Z, xy * v.X + yy * v.Y + yz * v.Z, xz * v.X + yz * v.Y + zz * v.Z);
            if(next.LengthSquared() < 1e-12f) return true;
            v = Vector3.Normalize(next);
        }
        roundWay = SafeNormal(v - facing * Vector3.Dot(v, facing), v);
        var spread = (xx + yy + zz) / n;                     // the facings' average squared change (radians^2, roughly)
        roundness = Math.Clamp((spread - 0.02f) / 0.12f, 0, 1);
        return true;
    }
    private readonly List<int> wrapParts = new();   // (which joint each point hangs off: 0 the knuckle, 1 the middle one, 2 the tip)
    private readonly HashSet<int> tipSet = new();
    private const float CurlC = 40f;          // the tip joint (iv_*_c, where the skeleton has one) at curl 1
    private const float ThumbWrapTip = 40f;   // the thumb's tip joint wrapping round (degrees at curl 1)
    // other ways the hand could close round a grip, kept to try; all off: as before
    private bool gripJoints, gripThumbWraps, gripCupped, gripNoTips;
    private float gripSlant = float.NaN;      // the hand's slant along the shaft (degrees; NaN: as set)

    // a finger's curl eased to where it touches as a spring held back just enough not to overshoot: it sets off gently and
    // keeps its speed when the goal moves, so a finger pushed off an ear (or let back onto the skin) settles over a few
    // tenths of a second instead of snapping, and a goal that flickers comes out as a steady curl in between
    private static void Ease(ref float at, ref float speed, float goal, float rate, float dt) {
        var off = at - goal;
        var pull = (speed + rate * off) * dt;
        var fade = MathF.Exp(-rate * dt);
        speed = (speed - rate * pull) * fade;
        at = goal + (off + pull) * fade;
    }
    // (90% of the way in about 0.3 s opening - out of the skin - and 0.4 s closing)
    private const float CurlOpenRate = 13f, CurlCloseRate = 10f;

    /// <summary>Curls each finger (knuckle and middle joint together, like a real finger closing) until its skin -
    /// or its bones, if the hand's skin isn't known - just touches the part, then eases there.</summary>
    private unsafe void WrapFingers96(Body body, hkaPose* pose, int side, HashSet<int> touched, HandHold hold, Vector3? palmFacing = null) {
        if(!HandFrame(body, pose, side, out var f, out var n, out _)) return;
        if(palmFacing is { } facing) n = facing;   // (cupped: the little finger's knuckle moved - the palm as it was)
        var hinge = SafeNormal(Vector3.Cross(f, n), Vector3.UnitX);   // turning round it takes the fingers toward the palm side
        var s = SideName[side];
        var useSkin = HasHandSkin(body.Actor, side);
        var dt = Math.Clamp(hold.PreviewStep > 0f ? hold.PreviewStep : lastDt, 0, 0.1f);
        // the camera far from the hand (or the hand off screen): nobody can see the fingers touch - no working out
        // where they would (each keeps its last curl; the plain grip if it never had one)
        var seen = FingersSeen(body, pose, side);
        var points = wrapPoints;
        var partOf = wrapParts;
        // (resting on skin: each joint laid on it by itself - SkinSurface.cs)
        var laid = OnSurface(hold, body.Actor) && contactOn && !tubeOn && useSkin && LayStart(body.Actor, side, hold);
        // the four fingers, then the thumb (it bends across the palm: round its own line, toward the palm side)
        for(var i = 0; i <= Fingers.Length; i++) {
            var thumb = i == Fingers.Length;
            var digit = thumb ? "oya" : Fingers[i];
            int a = BoneIndex(body, pose, $"j_{digit}_a_{s}"), b = BoneIndex(body, pose, $"j_{digit}_b_{s}");
            if(!Read(pose, a, out var pivotA, out _) || !Read(pose, b, out var pivotB, out _)) continue;
            var mirrorHand = side == 0 ? -1f : 1f;
            var thumbLaid = false;
            if(thumb) {
                // tuning: where the thumb points before it's curled - spread (away from / toward the index finger, in the
                // palm's plane), lift (out of / into the palm's plane), twist (round its own length)
                var thumbDir = SafeNormal(pivotB - pivotA, f);
                var liftAxis = SafeNormal(Vector3.Cross(thumbDir, n), hinge);
                const float rad = MathF.PI / 180;
                var aim = Quaternion.CreateFromAxisAngle(n, config.ThumbSpread * rad * mirrorHand) *
                    Quaternion.CreateFromAxisAngle(liftAxis, config.ThumbLift * rad) *
                    Quaternion.CreateFromAxisAngle(thumbDir, config.ThumbTwist * rad * mirrorHand);
                if(aim != Quaternion.Identity) {
                    RotateSubtree(body, pose, a, pivotA, Quaternion.Normalize(aim), touched);
                    Read(pose, b, out pivotB, out _);
                }
                // (/slappy hand demo - resting on the skin with the open hand: the thumb laid level with the palm, that far
                // out from the fingers' way; from there it drops onto the skin (or lifts out of it) and its tip bends over it.
                // As it came - the skeleton's rest - it stood wherever that left it, with only the one bend to reach the skin)
                thumbLaid = handDemoThumb && contactOn && !tubeOn && hold.Zone == ZoneDef.SkinZone && !(handDemoShapes && hold.Shape != null);
                // (on your own skin: bit by bit, as its hand shape comes and goes. All at once it jumped 29 degrees, sliding off a wrist)
                var share = surfaceOn && hold.Actor == body.Actor && handDemoThumb && contactOn && !tubeOn && hold.Zone == ZoneDef.SkinZone && laidHands.TryGetValue(hold, out var shaped) ? shaped.Open : thumbLaid ? 1 : 0;
                if(share > 0) {
                    var dirNow = SafeNormal(pivotB - pivotA, f);
                    var level = dirNow - n * Vector3.Dot(dirNow, n);
                    var outWay = SafeNormal(level - f * Vector3.Dot(level, f), hinge);   // (across the palm, the thumb's side)
                    var want = SafeNormal(f * MathF.Cos(handDemoThumbSpread * rad) + outWay * MathF.Sin(handDemoThumbSpread * rad), dirNow);
                    RotateSubtree(body, pose, a, pivotA, share >= 1 ? FromTo(dirNow, want) : Quaternion.Slerp(Quaternion.Identity, FromTo(dirNow, want), share), touched);
                    Read(pose, b, out pivotB, out _);
                }
            }
            // (two of the hand shapes hold a hip, the thumb square off the fingers: on skin that's flat there it stuck out by itself)
            if(thumb && laid) {
                var level = pivotB - pivotA - n * Vector3.Dot(pivotB - pivotA, n);
                var outWay = SafeNormal(level - f * Vector3.Dot(level, f), hinge);
                var out0 = MathF.Atan2(Vector3.Dot(level, outWay), Vector3.Dot(level, f));
                if(out0 > LayThumbOut * MathF.PI / 180) {
                    var axis = SafeNormal(Vector3.Cross(outWay, f), n);
                    RotateSubtree(body, pose, a, pivotA, Quaternion.CreateFromAxisAngle(axis, out0 - LayThumbOut * MathF.PI / 180), touched);
                    Read(pose, b, out pivotB, out _);
                }
            }
            var digitHinge = hinge;
            var tipHinge = hinge;   // the middle / tip joint's hinge (as the digit is now, before its own curl)
            if(thumb) {
                var thumbDir = SafeNormal(pivotB - pivotA, f);
                digitHinge = SafeNormal(Vector3.Cross(thumbDir, n), hinge);
                // tuning: which way it bends (its hinge turned round its own length)
                if(config.ThumbHinge != 0)
                    digitHinge = Vector3.Transform(digitHinge, Quaternion.CreateFromAxisAngle(thumbDir, config.ThumbHinge * MathF.PI / 180 * mirrorHand));
                // the tip joint: a plain hinge fixed to the thumb (it only bends toward its pad, never sideways) - its
                // axis measured from the example poses, against the thumb's line and the palm's facing
                var towardPalm = SafeNormal(n - thumbDir * Vector3.Dot(n, thumbDir), liftAxisFor(thumbDir));
                var across = Vector3.Cross(thumbDir, towardPalm);
                tipHinge = SafeNormal(-(towardPalm * ThumbTipHinge.X + across * ThumbTipHinge.Y * (side == 0 ? 1 : -1)), digitHinge);
                // curling it must take the tip toward the palm side (as in the examples) - never back toward the nail
                var tipDir = thumbDir;
                if(Read(pose, b, out var tipFrom, out _)) {
                    var tipBone = TipBone(body, pose, "oya", s);
                    if(Read(pose, tipBone, out var tipTo, out _)) tipDir = SafeNormal(tipTo - tipFrom, thumbDir);
                }
                var bent = Vector3.Transform(tipDir, Quaternion.CreateFromAxisAngle(tipHinge, 0.3f));
                if(Vector3.Dot(bent - tipDir, n) < 0) tipHinge = -tipHinge;
            }
            Vector3 liftAxisFor(Vector3 d) => SafeNormal(Vector3.Cross(d, n), hinge);
            if(laid) { LayDigit(body, pose, s, i, digit, a, b, pivotA, pivotB, digitHinge, tipHinge, touched, dt, seen); continue; }
            float bendA = thumb ? (thumbLaid ? MathF.Max(config.ThumbBaseBend, 40f) : config.ThumbBaseBend) : CurlA, bendB = thumb ? (thumbLaid ? 30f : 0) : CurlB;   // (the thumb's tip: as in the example)
            // the penis grip (made for the arm): the thumb closes straight onto the shaft, round the line that takes it
            // there - and far enough to, whatever its thickness (from the example's few degrees it floated off a thin
            // one, and sank into a thick one)
            if(thumb && tubeOn && AdaptiveGrip(hold) && ZoneDef.All[hold.Zone].Kind == ZoneKind.Penis) {
                var thumbLine = SafeNormal(pivotB - pivotA, f);
                var nearTip = pivotB + (pivotB - pivotA) * 0.9f;
                var off = nearTip - tubeAt;
                var toAxis = -(off - tubeDir * Vector3.Dot(off, tubeDir));
                var ontoShaft = Vector3.Cross(thumbLine, toAxis);
                if(ontoShaft.LengthSquared() > 1e-10f) digitHinge = Vector3.Normalize(ontoShaft);
                bendA = ThumbOntoShaftBend;
            }
            // closing joint by joint (the thumb only when it wraps round too): the tip joint too, where the skeleton has one
            var jointWise = gripJoints && tubeOn && (!thumb || gripThumbWraps);
            if(thumb && jointWise) bendB = ThumbWrapTip;
            var c = jointWise && !thumb ? TipBone(body, pose, digit, s) : -1;
            if(!Read(pose, c, out var pivotC, out _)) c = -1;
            var joints = c >= 0 ? 3 : 2;
            // the finger's points: its skin (a few dozen), else its joints and an estimated tip
            points.Clear(); partOf.Clear();
            var subB = Subtree(body, pose, b);
            var thickness = SkinTouch;
            // (where it touches is worked out every third frame - the fingers of both hands taking turns, a few each
            // frame; the finger eases there every frame regardless. The preview: when it's due, PreviewWrapNow)
            var fresh = seen && (float.IsNaN(jointWise ? hold.JointGoal[i * 3] : hold.CurlGoal[i]) ||
                (hold.PreviewStep > 0f ? hold.PreviewWrapNow : (renderFrame + side + i) % 3 == 0));
            if(useSkin && fresh) {
                using var handSkin = Time("wrap: hand skin");
                // (posed once, sorted by which joint each hangs off - not twice over)
                singleBone.Clear();
                foreach(var k in Subtree(body, pose, a)) singleBone.Add(k);
                fingerSkinBones.Clear();
                HandSkinOn(body, pose, body.Actor, side, singleBone, handPoints, fingerSkinBones);
                var setB = new HashSet<int>(subB);
                tipSet.Clear();
                if(c >= 0) tipSet.UnionWith(Subtree(body, pose, c));
                var step = jointWise ? 1 : Math.Max(1, handPoints.Count / 16);   // (joint by joint: every one - it picks the ones that count)
                for(var k = 0; k < handPoints.Count; k += step) {
                    points.Add(handPoints[k]);
                    partOf.Add(tipSet.Contains(fingerSkinBones[k]) ? 2 : setB.Contains(fingerSkinBones[k]) ? 1 : 0);
                }
            }
            if(points.Count == 0 && fresh) {
                thickness = fingerThickness;
                if(jointWise) {
                    // (each bone the way it points itself - a last bone, with nothing past it, from the skeleton's rest pose)
                    var end = c >= 0 ? pivotC : pivotB + LastWay(pose, b, pivotB - pivotA) * Vector3.Distance(pivotA, pivotB) * 0.8f;
                    points.Add(pivotB); partOf.Add(1);
                    points.Add(end); partOf.Add(1);
                    points.Add(end + LastWay(pose, c >= 0 ? c : b, end - pivotB) * Vector3.Distance(pivotB, end) * 0.9f); partOf.Add(c >= 0 ? 2 : 1);
                } else {
                    var tip = thumb ? -1 : BoneIndex(body, pose, $"iv_{digit}_c_{s}");
                    var end = Read(pose, tip, out var cAt, out _) ? cAt : pivotB + (pivotB - pivotA) * 0.8f;
                    points.Add(pivotB); partOf.Add(1);
                    points.Add(end); partOf.Add(1);
                    points.Add(end + SafeNormal(end - pivotB, f) * Vector3.Distance(pivotB, end) * 0.9f); partOf.Add(1);
                }
            }
            if(jointWise) {
                if(fresh) {
                    using var close = Time("wrap: joint by joint");
                    // (as below: the skin right at its knuckle doesn't count)
                    var reach = 0f;
                    foreach(var q in points) reach = MathF.Max(reach, Vector3.Distance(q, pivotA));
                    for(var k = points.Count - 1; k >= 0 && points.Count > 2; k--)
                        if(Vector3.Distance(points[k], pivotA) < reach * 0.35f) { points.RemoveAt(k); partOf.RemoveAt(k); }
                    closeThickness = thickness;
                    closeGap ??= q => TubeDistance(Vector3.Transform(q, fingerDelta)) - TubeRadiusAt(Vector3.Transform(q, fingerDelta)) - closeThickness;   // (where that point of the finger is drawn)
                    jointPivots[0] = pivotA; jointPivots[1] = pivotB; jointPivots[2] = pivotC;
                    jointHinges[0] = digitHinge; jointHinges[1] = jointHinges[2] = tipHinge;
                    jointBends[0] = bendA; jointBends[1] = bendB; jointBends[2] = CurlC;
                    CloseJoints(joints, jointPivots, jointHinges, jointBends, thumb ? ThumbLows : FingerLows, points, partOf, closeGap, jointCurls);
                    for(var j = 0; j < 3; j++) hold.JointGoal[i * 3 + j] = j < joints ? jointCurls[j] : 0;
                }
                // each joint eased there (opening - out of the skin - quicker than closing), then turned in order: the
                // knuckle, the middle joint round its hinge as the knuckle left it, the tip as both left it
                var carried = Quaternion.Identity;
                for(var j = 0; j < joints; j++) {
                    var goal = hold.JointGoal[i * 3 + j];
                    if(float.IsNaN(goal)) goal = 0;
                    ref var curl = ref hold.JointCurl[i * 3 + j];
                    Ease(ref curl, ref hold.JointSpeed[i * 3 + j], goal, goal < curl ? CurlOpenRate : CurlCloseRate, dt);
                    var bone = j == 0 ? a : j == 1 ? b : c;
                    if(MathF.Abs(curl) < 1e-4f || !Read(pose, bone, out var pivot, out _)) continue;
                    var axis = j == 0 ? digitHinge : SafeNormal(Vector3.Transform(tipHinge, carried), tipHinge);
                    var turn = Quaternion.CreateFromAxisAngle(axis, curl * (j == 0 ? bendA : j == 1 ? bendB : CurlC) * MathF.PI / 180);
                    RotateSubtree(body, pose, bone, pivot, turn, touched);
                    carried = Quaternion.Normalize(turn * carried);
                }
                continue;
            }
            float target;
            if(!fresh) target = float.IsNaN(hold.CurlGoal[i]) ? 0 : hold.CurlGoal[i];
            else {
            using var search = Time("wrap: touch search");
            // only the part of the digit that curling moves counts: the skin right at its knuckle sits where the palm is
            // (on the skin) whatever the curl - counting it, every curl looks "in" and the finger flew wide open
            var digitLength = 0f;
            foreach(var q in points) digitLength = MathF.Max(digitLength, Vector3.Distance(q, pivotA));
            for(var k = points.Count - 1; k >= 0 && points.Count > 2; k--)
                if(Vector3.Distance(points[k], pivotA) < digitLength * 0.35f) { points.RemoveAt(k); partOf.RemoveAt(k); }
            var drawn = fingerDelta;
            if(contactOn) ContactsAll();
            float Gap(Vector3 q) {
                q = Vector3.Transform(q, drawn);   // where that point of the finger is drawn
                return contactOn ? SkinGap(q) - thickness : TubeDistance(q) - TubeRadiusAt(q) - thickness;
            }
            // how far the digit is off the skin (its nearest point; negative: in it) at a curl - or, asked only whether
            // it's in, the first point in it (the rest can't change that)
            float Closest(float t, bool firstIn = false) {
                var ra = Quaternion.CreateFromAxisAngle(digitHinge, t * bendA * MathF.PI / 180);
                var rb = Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Transform(tipHinge, ra), tipHinge), TipCurl(t) * bendB * MathF.PI / 180);
                var pivotBNow = pivotA + Vector3.Transform(pivotB - pivotA, ra);
                var closest = float.MaxValue;
                for(var k = 0; k < points.Count; k++) {
                    var q = pivotA + Vector3.Transform(points[k] - pivotA, ra);
                    if(partOf[k] >= 1) q = pivotBNow + Vector3.Transform(q - pivotBNow, rb);
                    var gap = Gap(q);
                    if(firstIn && !(gap >= 0)) return gap;
                    closest = MathF.Min(closest, gap);
                }
                return closest;
            }
            // onto the skin: the curl where it just touches - out of it, not floating. Tried across the whole range
            // (both ways: whichever way the skin is), the touch nearest its current curl; can't reach: as close as it
            // gets; in it whatever: the least in
            const int Samples = 12;
            var tries = wrapTries;
            for(var k = 0; k <= Samples; k++) tries[k] = CurlMin + (CurlMax - CurlMin) * k / Samples;
            // (a curl's gap is only worked out once the search below gets to it: it stops at the first touch. firstIn: only
            // whether it's in - kept only where in ends the search, as curling in does)
            var known = 0;
            float GapAt(int k, bool firstIn = false) {
                if((known & 1 << k) == 0) { wrapGaps[k] = Closest(tries[k], firstIn); known |= 1 << k; }
                return wrapGaps[k];
            }
            // where it is now (no extra curl): out of the skin - curl in toward the palm until it touches; in it -
            // open until it's out. (Never the other way: no opening away to touch, no curling deeper in.)
            var zero = Samples * (0 - CurlMin) / (CurlMax - CurlMin);   // the sample nearest no extra curl
            var startAt = Math.Clamp((int)MathF.Round(zero), 0, Samples);
            if(GapAt(startAt) >= 0) {
                target = tries[startAt];
                var reachedSkin = false;
                for(var k = startAt; k < Samples; k++) {
                    if(GapAt(k + 1, firstIn: true) >= 0) continue;
                    float clear = tries[k], blocked = tries[k + 1];
                    for(var r = 0; r < 6; r++) { var mid = (clear + blocked) / 2; if(Closest(mid, firstIn: true) >= 0) clear = mid; else blocked = mid; }
                    target = clear;
                    reachedSkin = true;
                    break;
                }
                if(!reachedSkin) {
                    // nothing within its bend: as close as it gets curling in
                    var best = startAt;
                    for(var k = startAt + 1; k <= Samples; k++) if(GapAt(k) < GapAt(best)) best = k;
                    target = tries[best];
                }
            } else {
                target = tries[startAt];
                var outAt = -1;
                for(var k = startAt - 1; k >= 0; k--) if(GapAt(k) >= 0) { outAt = k; break; }
                if(outAt >= 0) {
                    float clear = tries[outAt], blocked = tries[outAt + 1];
                    for(var r = 0; r < 6; r++) { var mid = (clear + blocked) / 2; if(Closest(mid, firstIn: true) >= 0) clear = mid; else blocked = mid; }
                    target = clear;
                } else {
                    // in even fully open: the least in - opening only as far as it helps (a mm or more each step)
                    var best = startAt;
                    for(var k = startAt - 1; k >= 0; k--) if(GapAt(k) > GapAt(best) + 0.001f) best = k;
                    target = tries[best];
                }
            }
            hold.CurlGoal[i] = target;
            }
            // eased: opening (getting out of the skin) quicker than closing
            Ease(ref hold.Curl[i], ref hold.CurlSpeed[i], target, target < hold.Curl[i] ? CurlOpenRate : CurlCloseRate, dt);
            var t = hold.Curl[i];
            if(MathF.Abs(t) < 1e-4f) continue;
            var baseTurn = Quaternion.CreateFromAxisAngle(digitHinge, t * bendA * MathF.PI / 180);
            RotateSubtree(body, pose, a, pivotA, baseTurn, touched);
            if(Read(pose, b, out var bNow, out _))
                RotateSubtree(body, pose, b, bNow, Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Transform(tipHinge, baseTurn), tipHinge), TipCurl(t) * bendB * MathF.PI / 180), touched);
        }
    }

    private readonly float[] wrapTries = new float[13], wrapGaps = new float[13];   // (WrapFingers96' curls tried, and their gaps)
    private float closeThickness;
    private Func<Vector3, float>? closeGap;
    private static readonly Vector3[] jointPivots = new Vector3[3], jointHinges = new Vector3[3];
    private static readonly float[] jointBends = new float[3], jointCurls = new float[3], jointLeast = new float[3];
    // how far each joint may open from the example pose (times its bend): the middle joint well open, the tip only a little
    // (past straight it would fold back)
    private static readonly float[] FingerLows = { CurlMin, -0.6f, -0.25f }, ThumbLows = { CurlMin, -0.25f, -0.25f };

    /// <summary>Closes a digit joint by joint, the way a hand closes round something: opened right out, the knuckle
    /// bends in until the digit touches, then the middle joint from there, then the tip - each part laid on it in turn
    /// instead of the whole digit stopping where its tip first reaches it. Joint j turns round hinges[j] through
    /// pivots[j] (the digit as it is now) by its curl x bends[j] degrees, + toward the palm; its curl lows[j]..CurlMax.
    /// points / parts: the digit's points as it is now and which joint each hangs off; gap: how far a point is off
    /// what's held (negative: in it). Worked out on each part's few points nearest what's held with the digit opened right
    /// out (where it touches first); then every other point is checked, any left in it added, and it's worked out again
    /// (up to three times: a joint stopped sooner can let the next one close further). Fills curls[0..joints).</summary>
    internal static void CloseJoints(int joints, Vector3[] pivots, Vector3[] hinges, float[] bends, float[] lows, List<Vector3> points,
        List<int> parts, Func<Vector3, float> gap, float[] curls) {
        sampled.Clear(); sampledParts.Clear();
        if(points.Count <= NearestPerPart * joints) {
            CloseJointsOn(joints, pivots, hinges, bends, lows, points, parts, gap, curls);
            return;
        }
        if(pointGaps.Length < points.Count) { pointGaps = new float[points.Count * 2]; pointTaken = new bool[points.Count * 2]; }
        Span<Quaternion> turns = stackalloc Quaternion[3];
        float GapAt(int k, Span<Quaternion> at) {
            var part = Math.Min(parts[k], joints - 1);
            var q = points[k];
            for(var j = part; j >= 0; j--) q = pivots[j] + Vector3.Transform(q - pivots[j], at[j]);
            return gap(q);
        }
        for(var j = 0; j < joints; j++) turns[j] = Quaternion.CreateFromAxisAngle(hinges[j], lows[j] * bends[j] * MathF.PI / 180);
        for(var k = 0; k < points.Count; k++) { pointGaps[k] = GapAt(k, turns); pointTaken[k] = false; }
        for(var p = 0; p < joints; p++)
            for(var n = 0; n < NearestPerPart; n++) {
                var pick = -1;
                for(var k = 0; k < points.Count; k++)
                    if(!pointTaken[k] && Math.Min(parts[k], joints - 1) == p && (pick < 0 || pointGaps[k] < pointGaps[pick])) pick = k;
                if(pick < 0) break;
                pointTaken[pick] = true;
                sampled.Add(points[pick]); sampledParts.Add(parts[pick]);
            }
        CloseJointsOn(joints, pivots, hinges, bends, lows, sampled, sampledParts, gap, curls);
        for(var pass = 0; pass < 3; pass++) {
            for(var j = 0; j < joints; j++) turns[j] = Quaternion.CreateFromAxisAngle(hinges[j], curls[j] * bends[j] * MathF.PI / 180);
            var added = false;
            for(var k = 0; k < points.Count; k++) {
                if(pointTaken[k] || GapAt(k, turns) >= 0) continue;
                pointTaken[k] = true;
                sampled.Add(points[k]); sampledParts.Add(parts[k]);
                added = true;
            }
            if(!added) return;
            CloseJointsOn(joints, pivots, hinges, bends, lows, sampled, sampledParts, gap, curls);
        }
    }

    private const int NearestPerPart = 6;
    private static readonly List<Vector3> sampled = new();
    private static readonly List<int> sampledParts = new();
    private static float[] pointGaps = new float[128];
    private static bool[] pointTaken = new bool[128];

    private static void CloseJointsOn(int joints, Vector3[] pivots, Vector3[] hinges, float[] bends, float[] lows, List<Vector3> points,
        List<int> parts, Func<Vector3, float> gap, float[] curls) {
        for(var j = 0; j < joints; j++) curls[j] = lows[j];
        // in it even opened right out: that part stays open, and every joint before it
        var first = 0;
        JointGaps(joints, pivots, hinges, bends, points, parts, gap, curls, 0, jointLeast);
        for(var k = joints - 1; k >= 0; k--) if(jointLeast[k] < 0) { first = k + 1; break; }
        for(var j = first; j < joints; j++) {
            // the nearest the digit past this joint comes (the joints after it still open), at a curl
            float Least(float curl) {
                curls[j] = curl;
                JointGaps(joints, pivots, hinges, bends, points, parts, gap, curls, j, jointLeast);
                var least = float.MaxValue;
                for(var k = j; k < joints; k++) least = MathF.Min(least, jointLeast[k]);
                return least;
            }
            var low = lows[j];
            float clear = low, blocked = float.NaN, best = low, bestGap = Least(low);
            if(bestGap == float.MaxValue) {
                // (nothing of it or past it to go by: those joints as they are)
                for(var k = j; k < joints; k++) curls[k] = 0;
                return;
            }
            var step = (CurlMax - low) / 12;
            for(var k = 1; k <= 12; k++) {
                var curl = low + step * k;
                var g = Least(curl);
                if(g < 0) { blocked = curl; break; }
                if(g < bestGap) { bestGap = g; best = curl; }
                clear = curl;
            }
            // touching: just short of it - else, nothing within its bend, as near as it gets
            if(float.IsNaN(blocked)) { curls[j] = best; continue; }
            for(var r = 0; r < 6; r++) { var mid = (clear + blocked) / 2; if(Least(mid) >= 0) clear = mid; else blocked = mid; }
            curls[j] = clear;
        }
    }

    /// <summary>Each part's point nearest what's held (negative: in it) with the joints at <paramref name="curls"/> - the
    /// parts from <paramref name="from"/> on (the ones before it aren't moving).</summary>
    private static void JointGaps(int joints, Vector3[] pivots, Vector3[] hinges, float[] bends, List<Vector3> points, List<int> parts,
        Func<Vector3, float> gap, float[] curls, int from, float[] least) {
        Span<Quaternion> turns = stackalloc Quaternion[3];
        for(var j = 0; j < joints; j++) {
            least[j] = float.MaxValue;
            turns[j] = Quaternion.CreateFromAxisAngle(hinges[j], curls[j] * bends[j] * MathF.PI / 180);
        }
        for(var k = 0; k < points.Count; k++) {
            var part = Math.Min(parts[k], joints - 1);
            if(part < from) continue;
            // its own joint's turn first, then each one before it - all round the digit as it is now (the same as turning
            // them in order, each carrying the ones past it)
            var q = points[k];
            for(var j = part; j >= 0; j--) q = pivots[j] + Vector3.Transform(q - pivots[j], turns[j]);
            least[part] = MathF.Min(least[part], gap(q));
        }
    }

    /// <summary>A finger's tip bone (iv_*_c): only some skeletons have one. -1: none.</summary>
    private unsafe int TipBone(Body body, hkaPose* pose, string digit, string s) => gripNoTips ? -1 : BoneIndex(body, pose, $"iv_{digit}_c_{s}");

    /// <summary>The way a bone with nothing past it points (a finger's last bone, no tip bone after it): its parent's way
    /// to it in the skeleton's rest pose, turned as the bone is now (that long, near enough).</summary>
    private static unsafe bool EndWay(hkaPose* pose, int index, Quaternion turnNow, out Vector3 way) {
        way = default;
        if(pose == null || pose->Skeleton == null || index < 0 || index >= pose->Skeleton->ReferencePose.Length || pose->Skeleton->ParentIndices[index] < 0)
            return false;
        // (at rest the bone sits at its local offset in its parent's frame, turned by its local turn: in its own frame, the
        // parent's way to it is that offset turned back)
        var local = pose->Skeleton->ReferencePose[index];
        var own = Vector3.Transform(ToVector(local.Translation), Quaternion.Inverse(new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W)));
        if(own.LengthSquared() < 1e-12f) return false;
        way = Vector3.Transform(own, turnNow);
        return true;
    }

    /// <summary>Which way a finger's last bone points now (unit; <paramref name="otherwise"/> if that isn't known).</summary>
    private unsafe Vector3 LastWay(hkaPose* pose, int index, Vector3 otherwise) =>
        Read(pose, index, out _, out var turn) && EndWay(pose, index, turn, out var way) ? SafeNormal(way, SafeNormal(otherwise, Vector3.UnitY)) : SafeNormal(otherwise, Vector3.UnitY);

    // cupped: the ring and little fingers' knuckles drawn in toward what's held, as the hand's outer bones bend near the
    // wrist (the skeleton has no bones there: their fingers are turned there instead)
    private static readonly (string Digit, float Degrees)[] CupJoints = { ("kusu", 7f), ("ko", 14f) };

    private unsafe void CupHand(Body body, hkaPose* pose, int side, Vector3 palmFacing, HashSet<int> touched) {
        var s = SideName[side];
        if(!Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wrist, out _)) return;
        foreach(var (digit, degrees) in CupJoints) {
            var knuckle = BoneIndex(body, pose, $"j_{digit}_a_{s}");
            if(!Read(pose, knuckle, out var at, out _)) continue;
            var pivot = Vector3.Lerp(wrist, at, 0.25f);   // (where the hand's bone meets the wrist, near enough)
            var axis = Vector3.Cross(at - pivot, palmFacing);   // (+ turns the knuckle toward the palm's facing)
            if(axis.LengthSquared() < 1e-12f) continue;
            RotateSubtree(body, pose, knuckle, pivot, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180), touched);
        }
    }
    private const float SkinTurnEase = 12f;                         // how quickly the skin's facing under a resting hand follows a new spot
    private const float SkinTurnRested = 1.5f;                      // (...your own hand on you, once it's there)
    private const float SkinTurnMost = 5.2f;                        // (at most this many radians a second: 300 degrees)
    private const float ShoulderAcross = 22f * MathF.PI / 180;      // (...but a hand on yourself, over on your other side: forward as far as this - the emotes' median 6 to 15 degrees, 20 to 27 at most)

    private unsafe void ApplyHandSet96(nint actor, HandHold?[] hands, bool local, List<nint> followed, bool legs, bool afterKiss,
        hkaPose* previewPose, GhostMesh? previewMesh, float previewStep) {
        var preview = previewPose != null;
        var pose = preview ? previewPose : Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return;
        using var open = new PoseOpen(pose);
        var body = HandBody(actor);
        var dt = preview ? previewStep : lastDt;
        // (perf timings on: where a set of hands' time goes, part by part - "set: ...")
        var phase = Time("set: 0 start, legs, body");
        // (a hand DPS: the arm alone reaches the shaft, from the shoulder - no crouching, leaning or turning to it)
        if(legs) foreach(var h in hands) if(h is { Stroking: true, Releasing: false }) { legs = false; break; }
        // put back what the game had, if it didn't pose the arms again since our last change (a frozen pose)
        var touched = SpareSet();
        var starts = SpareStarts();
        // (put back and crouched just now, before the hands (Crouch.cs): the arm started from as it is - the crouch's record
        // read as a frozen pose put it back where it was standing, stretched from the crouched shoulder. What's noted under
        // the bones the crouch moved stays the game's, as the crouch had it)
        var crouchedNow = CrouchedJustNow(actor);
        Dictionary<int, hkQsTransformf>? crouchBases = null;
        var metArm = MetArm96(actor, hands);   // (your other arm, coming forward to the hand on it: ArmMeet.cs)
        for(var side = 0; side < 2; side++) {
            if(hands[side] == null && side != metArm) continue;
            var upper = BoneIndex(body, pose, $"j_ude_a_{SideName[side]}");
            if(upper < 0) { hands[side] = null; continue; }
            // (from the collarbone down - it's turned toward the reach too, so it eases back with the arm on letting go)
            foreach(var index in Subtree(body, pose, ArmTop(body, pose, side, upper))) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null) continue;
                // (after the kiss: the arm from where the kiss bent it - put back to what the kiss noted as the game's, it
                // came off the bent shoulder; the game's under it stays what the kiss noted)
                if(afterKiss) {
                    starts[index] = *bone;
                    (crouchBases ??= new())[index] = body.Last.TryGetValue(index, out var kissWrote) && kissWrote.Valid && Same(*bone, kissWrote.Result) ? kissWrote.Base : *bone;
                    continue;
                }
                // (its elbow swung by hand while it was doing nothing: from there - FreeElbow.cs)
                if(SwungFree(actor, side, index)) {
                    starts[index] = *bone;
                    (crouchBases ??= new())[index] = GameUnder(body, actor, index, *bone);
                    continue;
                }
                if(crouchedNow != null) {
                    starts[index] = *bone;
                    (crouchBases ??= new())[index] = crouchedNow.Contains(index) && body.Last.TryGetValue(index, out var crouchWrote) && crouchWrote.Valid ? crouchWrote.Base : *bone;
                    continue;
                }
                var start = StartOf(body, index, *bone);
                *bone = start;
                starts[index] = start;
            }
        }
        // (one hand's slap, nothing else on the body: that turns a little with it - SlapSwing.cs)
        var slapTurns = -1;
        if(!preview && !afterKiss && crouchedNow == null && (hands[0] == null) != (hands[1] == null)) {
            var one = hands[0] != null ? 0 : 1;
            if(hands[one] is { Slap: true, SlapHit: false } slapping && slapping.Actor != actor && UpperBodyFree(actor, body, pose, one)) { slapTurns = one; StartUpperBody(actor, body, pose, starts); }
        }
        // (a grab too low or too far for the arms: the legs first - stepped in, crouched, down on the knees, as for a kiss: KissLegs.cs)
        // (someone targeted: the game has the head on them - noted before the body's turned, leant or bent to the reach)
        var headLook = legs ? HeadLookWeight(actor, dt) : 0f;
        if(legs && local && LoggingOn && renderFrame % 60 == 0) Log.Warning(FormattableString.Invariant($"[hands] head on the target: {headLook * 100:0}% (targeting {(selfTargeting ? "yes" : "no")})"));
        var headWas = Quaternion.Identity;
        if(headLook > 0f && !Read(pose, BoneIndex(body, pose, "j_kao"), out _, out headWas)) headLook = 0f;
        if(legs) HandsLegs(actor, body, pose, hands, rootAt, rootTurn, rootScale);
        // (what a hand blends in from / out to: the arm as the body now has it - crouched, bowed. From the arm as it was
        // before the legs moved the body, a hand reaching from a crouch - or let go in one - jumped half a metre: to where
        // the arm would be standing up)
        var twisted = legs && HandsTwist(actor, body, pose, hands, rootAt, rootTurn, rootScale, dt, local, true);
        // (fingering out of the arm's reach - no legs for a hand DPS: bent forward at the lower back to it)
        // (not for the ghost: it eases the real bend and marks it done for the frame)
        var bent = !preview && FingerReachBend(actor, body, pose, hands, rootAt, rootTurn, rootScale, dt, local, touched);
        if(headLook > 0f) KeepHeadOnTarget(actor, body, pose, headWas, headLook, touched);
        var blendFrom = starts;
        if(legs || twisted || bent) {
            blendFrom = SpareStarts();
            foreach(var index in starts.Keys) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                blendFrom[index] = bone != null ? *bone : starts[index];
            }
        }
        Vector3 ToWorld(Vector3 model) => rootAt + Vector3.Transform(model * rootScale, rootTurn);
        var bodyUp = Vector3.UnitY;
        if(Read(pose, BoneIndex(body, pose, "j_kosi"), out var pelvis, out _) && Read(pose, BoneIndex(body, pose, "j_sebo_c"), out var chest, out _))
            bodyUp = SafeNormal(chest - pelvis, Vector3.UnitY);

        var metBack = metArm >= 0 ? MeetHand96(actor, body, pose, hands, metArm, dt, touched) : 0;
        if(metArm >= 0 && hands[metArm] != null) {
            if(blendFrom == starts) blendFrom = new Dictionary<int, hkQsTransformf>(starts);
            foreach(var index in Subtree(body, pose, BoneIndex(body, pose, $"j_ude_a_{SideName[metArm]}"))) if(BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate) is var bone && bone != null) blendFrom[index] = *bone;
        }
        PhaseEnd(ref phase);
        // (a hand on its owner's other arm, that arm holding something too: the held arm is posed first - the hand lands on
        // it where it is this frame. Posed after, the hand went to where the arm would be with nothing in it)
        bool OnArm(HandHold? hold, int arm) => hold is { Releasing: false } && hold.Actor == actor && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin &&
            hold.ClickedCloud is { } armCloud && hold.ClickedVertex >= 0 && hold.ClickedVertex < armCloud.Vertices.Count &&
            ArmOrHandSide(armCloud.Vertices[hold.ClickedVertex].PartBone) == arm;
        var leftLast = hands[1] != null && OnArm(hands[0], 1);
        // (...and still after it once it's slid off it: the way there starts from that arm as it's posed)
        if(leftLast) hands[0]!.AfterOther = true;
        else leftLast = hands[0] is { Releasing: false, AfterOther: true } && hands[1] != null && !OnArm(hands[1], 0);
        if(!preview) foreach(var one in hands) if(one != null) EaseElbow(one, dt, renderFrame);
        for(var nth = 0; nth < 2; nth++) {
            var side = leftLast ? 1 - nth : nth;
            Phase(ref phase, "set: 1 hold, grip");
            var hold = hands[side];
            if(hold == null) continue;
            // (the second hand, on its owner's own body: where the skin's bones are is kept for the frame once read - read
            // before the first arm was posed, that arm's skin was still where the animation had it, and a hand on it went
            // there. Read again, as the arm is now)
            if(!preview && nth == 1 && hold.Actor == actor && hands[1 - side] != null && skins.TryGetValue(actor, out var ownSkinNow) && ownSkinNow.FrameStamp.Length > 0)
                Array.Fill(ownSkinNow.FrameStamp, -1);
            // (an ear / the tail / a lock of hair: where it is now - just bent by its pull this frame (the physics, before
            // the hands) - not where the UI found it before that: the hand a frame behind what it holds)
            // (only while they're still there: reading a gone character's skeletons crashed the game)
            if(hold.Loose && !hold.Releasing && ObjectAlive(hold.Actor)) LooseGripFromPose(hold);
            // a slap: swung back and in, the hit, and home (SlapSwing.cs)
            var slapHits = hold.Slap && SlapStep(hold, dt);
            if(!hold.Slap) {
                // (not the ghost: it would take the arm's last hold over, and the real hand set off again from where it's drawn)
                if(!preview) ComeFromLast(actor, side, hold);
                var step = ReachStep(hold, actor, dt);
                hold.Weight = Math.Clamp(hold.Weight + (hold.Releasing || hold.Away ? -dt / ReleaseTime : step), 0, 1);   // (eased: see the blend)
                // (not over before the hold's own blend is in: the arm would jump from one way of going to the other)
                hold.Coming = MathF.Min(hold.Coming + step, hold.Releasing || hold.Away ? 1 : MathF.Max(hold.Coming, hold.Weight));
            }
            // (held by the neck: the one held does nothing with that hand - left as the game has it. Its weight none too: let
            // go, or held another way, it starts from there - not from a hold it was never drawn in)
            if(!hold.Releasing && hold.Actor != actor && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand && ObjectAlive(hold.Actor) &&
               HoldHandLeftFree(actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone))) { hold.Weight = 0; continue; }
            if(slapHits) {
                try { hold.SlapImpact?.Invoke(); } catch(Exception ex) { Log.Warning($"[hands] the slap's hit failed ({ex.Message})"); }
                hold.SlapImpact = null;
            }
            var s = SideName[side];
            int upper = BoneIndex(body, pose, $"j_ude_a_{s}"), fore = BoneIndex(body, pose, $"j_ude_b_{s}"), hand = BoneIndex(body, pose, $"j_te_{s}");
            if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out _, out _) || !Read(pose, hand, out _, out _)) {
                if(local) Log.Warning($"[hands] hand dropped (side {side}): its arm bones couldn't be read");
                hands[side] = null;
                if(hold.Zone == HairZone) ForgetHairIfFree(hold.Actor);
                continue;
            }
            wrapHold = null;   // (see below: no other hand's wrapping carried over)
            tubeOn = contactOn = false;
            tubeSlope = 0f;
            if(hold.Leash) {
                // a leash: the arm as animated, the hand closed round the handle (the leash follows the hand)
                GripFingersPose(body, pose, side, touched, 0.1f);
                if(PalmNormal(body, pose, side, out _, out _, out var leashPalm))
                    hold.IntendedPalm = rootAt + Vector3.Transform(leashPalm * rootScale, rootTurn);
                var lw = SmoothStep(hold.Weight);
                if(lw < 0.999f) BlendArm96(pose, Subtree(body, pose, ArmTop(body, pose, side, upper)), blendFrom, touched, lw, arcs: hold.BlendArcs, frame: renderFrame);
                if(hold.Releasing && hold.Weight <= 0) hands[side] = null;
                continue;
            }
            // Customize+ & co change your arm / hand after us. Their turns are cancelled bone by bone at the end; their
            // sizes and shifts stay (your profile's bigger hand / longer arm) - so the hand is aimed through what they do
            // to it: how it was drawn last frame against how we posed it (its size, and where the arm's sizes put it)
            var cancelling = config.CancelArmChanges && BodyFor(actor).LocalDelta != null;
            Matrix4x4 handDelta;
            if(!cancelling) handDelta = DeltaOf(BodyFor(actor), hand);   // (measured on your character's own record, same skeleton)
            else handDelta = hold.HasWantedHand && DrawnNow(BodyFor(actor), hand, out var drawnHand) && Matrix4x4.Invert(hold.WantedHand, out var wantedUndo)
                ? wantedUndo * drawnHand : Matrix4x4.Identity;
            if(!float.IsFinite(handDelta.M11) || !float.IsFinite(handDelta.M41)) handDelta = Matrix4x4.Identity;
            // (the hand's size as drawn, for the palm's and fingers' thickness)
            var handGrow = Math.Clamp((new Vector3(handDelta.M11, handDelta.M12, handDelta.M13).Length() + new Vector3(handDelta.M21, handDelta.M22, handDelta.M23).Length() +
                new Vector3(handDelta.M31, handDelta.M32, handDelta.M33).Length()) / 3, 0.5f, 2f);
            if(!float.IsFinite(handGrow)) handGrow = 1;
            Phase(ref phase, "set: 2 palm target");
            // where the palm should go (own model space): just off the surface, facing it
            var surface = Vector3.Transform(hold.SurfaceWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            var outward = SafeNormal(Vector3.Transform(hold.OutwardWorld, Quaternion.Inverse(rootTurn)), -Vector3.UnitZ);
            var handDistance = hold.Distance(config);
            var palmTarget = surface + outward * (0.03f + handDistance);
            // where the fingers point: round the part from its body's "up", by the part's finger angle (flat to the surface);
            // mirrored on the right-hand parts, so 90 always means toward the body's middle
            var def = ZoneDef.All[hold.Zone];
            var partUp = SafeNormal(Vector3.Transform(hold.UpWorld, Quaternion.Inverse(rootTurn)), bodyUp);
            var along = SafeNormal(partUp - outward * Vector3.Dot(partUp, outward), SafeNormal(Vector3.Cross(outward, Vector3.UnitX), Vector3.UnitY));
            var across = Vector3.Cross(outward, along);
            var angle = (def.FingerAngle + config.PalmTurn) * MathF.PI / 180;
            if(def.Bone.EndsWith("_r", StringComparison.Ordinal)) angle = -angle;
            var fingerWay = SafeNormal(along * MathF.Cos(angle) + across * MathF.Sin(angle), along);
            var palmFace = -outward;
            tubeOn = false;
            // the penis: the grip from the animation - round the shaft, palm toward it, fingers wrapped
            var grip = def.Kind == ZoneKind.Penis && hold.HasChain && !hold.Slap && !hold.Finger && !hold.Pat;   // (a slap: an open palm against it, not the grip; fingering: below)
            var strokeChain = -1;
            var strokeT = hold.GripT;
            Vector3 strokePoint = default, strokeDir = default;
            var shaftArmGrip = false;
            if(hold.Finger) DemoFingerNote(hold);
            if(grip) {
                // (a stroking hand: the shaft as posed this very frame)
                if(hold.Stroking && StrokeShaftNow(hold.Actor, hold.ChainIndex, strokeT, out strokePoint, out strokeDir, out strokeChain))
                    SmoothStroke(hold, strokePoint, strokeDir, dt);
                // the shaft where the hand is (it follows the hand: see the chain posing)
                var gripPoint = Vector3.Transform(hold.GripPointWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                var z = SafeNormal(Vector3.Transform(hold.ShaftDirWorld, Quaternion.Inverse(rootTurn)), Vector3.UnitZ);
                ShaftFrame(hold, rootTurn, z, out var x, out var y);
                if(hold.Stroking && hold.StrokeNudge != Vector2.Zero) gripPoint += (x * hold.StrokeNudge.X + y * hold.StrokeNudge.Y) * MathF.Max(hold.ShaftScale, 0.3f) / MathF.Max(rootScale.Y, 0.01f);
                var mirror = side == 0 ? -1f : 1f;
                var scaleBy = hold.Size / GripSize;
                palmFace = SafeNormal(x * GripPalm.X * mirror + y * GripPalm.Y + z * GripPalm.Z, palmFace);
                fingerWay = SafeNormal(x * GripFingers.X * mirror + y * GripFingers.Y + z * GripFingers.Z, fingerWay);
                // the tube: the shaft's thickness (the wheel sets it), grown with its bones' scale; the palm sits on it
                tubeOn = true;
                tubeAt = gripPoint;
                tubeDir = z;
                // measured from the character's model when that's done (times how snug), else the thickness setting
                var measured = MeasuredRadius(hold.Actor);
                tubeRadius = (measured > 0 ? measured * config.PenisFit : config.PenisRadius) * hold.ShaftScale * SoftAcrossNow(hold.Actor) / MathF.Max(rootScale.Y, 0.01f);
                // (its whole body measured: as thick as its skin is right where the hand holds it, from its rings as posed -
                // a tapered or flared one too, and the fingers further along it as thick as it is there)
                if(MeasuredShaftAt(hold.Actor, hold.GripPointWorld, out var shaftRadius, out var ringSlope, out var ringLeast, out var ringMost)) {
                    var fitIn = config.PenisFit / MathF.Max(rootScale.Y, 0.01f);
                    tubeRadius = shaftRadius * fitIn;
                    tubeSlope = ringSlope * config.PenisFit;
                    (tubeBelow, tubeAbove) = (MathF.Max(0f, shaftRadius - ringLeast) * fitIn, MathF.Max(0f, ringMost - shaftRadius) * fitIn);
                }
                if(PropShaftOf(hold.Actor) is { } toyTube) { tubeRadius = toyTube.Radius / MathF.Max(rootScale.Y, 0.01f); tubeSlope = 0f; }   // (the test toy: its own thickness)
                if(hold.Stroking && hold.StrokeThick != 0) tubeRadius = MathF.Max(0.004f, tubeRadius + hold.StrokeThick / MathF.Max(rootScale.Y, 0.01f));
                fingerThickness = 0.008f * scaleBy * handGrow;
                // the palm sits on the same side of the shaft as in the animation (that side, off the surface by a palm's
                // thickness) - so a thicker shaft only moves it straight out, it never slides round
                var radial = SafeNormal(x * GripOffset.X * mirror + y * GripOffset.Y, -x * mirror);
                // (made for where your arm comes from - in front, behind, the side, above, your own: see ShaftGripFromArm)
                var armGrip = ShaftGripFromArm(hold, side, gripPoint, z, x, y, shoulder, out var armRadial, out var armPalm, out var armFingers);
                shaftArmGrip = armGrip;
                if(armGrip) {
                    radial = armRadial;
                    fingerWay = armFingers;
                }
                palmTarget = gripPoint + radial * (tubeRadius + 0.01f * scaleBy + config.PenisHandDistance / MathF.Max(rootScale.Y, 0.01f));
                // (the shaft across the fingers' base, not the palm's middle: there the fingers reach right round it)
                if(armGrip) palmTarget -= fingerWay * GripAlongPalm(body, pose, side, 2f * tubeRadius);
                // the palm faces the shaft's middle (flat against it), the fingers carry on round it
                palmFace = -radial;
                surface = gripPoint;
            }
            // an ear / the tail / a lock of hair (as thick as an ear): held like a rope - the palm on it from your side, the
            // fingers wrapped round it
            var looseGrip = !grip && def.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair && hold.Loose;
            if(looseGrip && Read(pose, upper, out var looseShoulder, out _)) {
                var gripPoint = Vector3.Transform(hold.GripPointWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                var z = SafeNormal(Vector3.Transform(hold.ShaftDirWorld, Quaternion.Inverse(rootTurn)), Vector3.UnitY);
                var toMe = looseShoulder - gripPoint;
                var radial = SafeNormal(toMe - z * Vector3.Dot(toMe, z), SafeNormal(Vector3.Cross(z, Vector3.UnitX), Vector3.UnitZ));
                // the fingers go round it, one way or the other: whichever the arm can do best (weighed with the arm below -
                // the elbow swung for it - and kept); till then, down if they can (an overhand grip), else toward your middle
                var wrapWay = SafeNormal(Vector3.Cross(z, radial), Vector3.UnitY);
                if(hold.LooseFingers == 0) {
                    var downness = Vector3.Dot(wrapWay, -bodyUp);
                    hold.LooseFingers = downness < -0.2f || (MathF.Abs(downness) <= 0.2f && Vector3.Dot(OffBody(wrapWay), side == 0 ? -Vector3.UnitX : Vector3.UnitX) < 0) ? -1 : 1;
                }
                wrapWay *= hold.LooseFingers;
                var looseUnit = 1 / MathF.Max(rootScale.Y, 0.01f);
                var looseRadius = (def.Kind == ZoneKind.Tail ? config.TailRadius : config.EarRadius) * hold.Size * looseUnit;
                // (the tail: as thick as its skin is there - the wheel's setting then a change to that: TailFit.cs)
                if(def.Kind == ZoneKind.Tail && !float.IsNaN(hold.TailFitRadius))
                    looseRadius = MathF.Max(0.004f, hold.TailFitRadius + (config.TailRadius - TailRadiusUsual) * hold.Size) * looseUnit;
                var looseDepth = (PalmDepth(actor, side) is var pd && pd > 0 ? pd : PalmThickness) * handGrow;
                tubeOn = true;
                tubeAt = gripPoint;
                tubeDir = z;
                tubeRadius = looseRadius;
                fingerThickness = FingerThickness * handGrow;
                palmTarget = gripPoint + radial * (looseRadius + looseDepth);
                palmFace = -radial;
                fingerWay = wrapWay;
                surface = gripPoint + radial * looseRadius;
            } else looseGrip = false;
            // fingering her (a hand DPS on a pussy - HandDps.cs): down over her mound, the palm to her, the fingers along her
            // slit (rubbing her) - blended, through the stroke, to the middle finger in her; placed in her hips' own frame
            // (j_kosi) as the user posed it. The arm reaches for the middle knuckle, the fingers aimed (FingeringHand)
            var fingering = false;
            Vector3 fingerTipWanted = default;   // (as drawn - not undone for Customize+ as the rest is below)
            Vector3 fingerMiddleAt = default, fingerLastAt = default, fingerTipAt = default, fingerIndexBeside = default;
            float fingerDepth = 0;
            var herPose = hold.Finger ? Pose(hold.Actor, out _) : null;
            if(hold.Finger && !hold.Slap && !grip && hold.FingerHole != null && herPose != null && herPose->Skeleton != null &&
               Root(hold.Actor, out var herAt, out var herTurn, out var herScale) && Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_kosi"), out var kosiAt, out var kosiTurn)) {
                fingering = true;
                var toMine = Quaternion.Inverse(rootTurn);
                var unitF = 1 / MathF.Max(rootScale.Y, 0.01f);
                // her race's size against the body the pose was taken on
                var herCount = Math.Min(Math.Min(herPose->Skeleton->Bones.Length, herPose->ModelPose.Length), Math.Min(herPose->LocalPose.Length, herPose->Skeleton->ReferencePose.Length));
                var herUnit = KissUnit(HandBody(hold.Actor), herPose, herCount);
                var raceScale = herUnit > 0 && FingerShapeUnit > 0 ? herUnit / FingerShapeUnit : 1f;
                // (her body measured: the shapes - posed round the pussy's spot as it comes - moved to where her opening
                // really is, and the fingers beside each other as far apart as it's wide - MeasuredBody.cs)
                var openingShift = MeasuredOpeningShift(hold.Actor, raceScale);
                // (...measured against her hips as they're drawn: on them as they'll be drawn - Customize+ can have them moved by a
                // cm. From behind only with her pussy's spot left as it comes: the hand's turned about that one, which DpsHoleWorld
                // has on them then too)
                if(openingShift != Vector3.Zero && (hold.FingerWhich != 1 || HoleLeftAlone(DpsHoleFor(hold.Actor, 0), 0)) && MeasuredHip(hold.Actor, out var hipAt, out var hipTurn))
                    (kosiAt, kosiTurn) = (hipAt, hipTurn);
                var openingHalf = openingShift != Vector3.Zero ? MeasuredOpeningHalf(hold.Actor, 0) : float.NaN;
                var spread = float.IsFinite(openingHalf) ? Math.Clamp(openingHalf / (FingerShapeHalf * raceScale), 0.7f, 1.5f) : 1f;
                // her kosi frame, in your model space (cm, hers): the shapes are a left hand's, the right one mirrored (z)
                var mirrorZ = side == 0 ? 1f : -1f;
                Vector3 KosiTurned(Vector3 v) => Vector3.Transform(Vector3.Transform(Vector3.Transform(v, kosiTurn), herTurn), toMine);
                Vector3 KosiAt(Vector3 cm) {
                    var hers = kosiAt + Vector3.Transform(new Vector3(cm.X, cm.Y, cm.Z * mirrorZ) * (raceScale / 100f) + openingShift, kosiTurn);
                    return Vector3.Transform(herAt + Vector3.Transform(hers * herScale, herTurn) - rootAt, toMine) / rootScale;
                }
                // (the butthole: the same hand, turned round her (half a turn about her spine) and moved from her pussy to it -
                // from behind)
                var analTurn = Quaternion.Identity;
                var analTilt = Quaternion.Identity;
                Vector3 analPivot = Vector3.Zero, analShift = Vector3.Zero, analTip = Vector3.Zero;
                if(hold.FingerWhich == 1 && DpsHoleWorld(hold.Actor, 0, DpsHoleFor(hold.Actor, 0), out var frontWorld, out _) && DpsHoleWorld(hold.Actor, 1, hold.FingerHole, out var backWorld, out _)) {
                    Vector3 Mine(Vector3 world) => Vector3.Transform(world - rootAt, toMine) / rootScale;
                    var spine = Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_sebo_c"), out var herChest, out _) ? herChest - kosiAt : Vector3.UnitY;
                    var upMine = SafeNormal(Vector3.Transform(Vector3.Transform(spine, herTurn), toMine), Vector3.UnitY);
                    analTurn = Quaternion.CreateFromAxisAngle(upMine, MathF.PI);
                    analPivot = Mine(frontWorld);
                    analShift = Mine(backWorld) - analPivot;
                    // (and toward the side its arm comes from - round her front-to-back line, about the fingertip: the wrist
                    // in line with the forearm, not bent hard across)
                    if(Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_asi_a_l"), out var herHipLeft, out _) && Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_asi_a_r"), out var herHipRight, out _)) {
                        var leftMine = SafeNormal(Vector3.Transform(Vector3.Transform(herHipLeft - herHipRight, herTurn), toMine), Vector3.UnitX);
                        var frontMine = SafeNormal(Vector3.Cross(leftMine, upMine), Vector3.UnitZ);
                        var aside = Vector3.Dot(shoulder - Mine(backWorld), leftMine);
                        analTilt = Quaternion.CreateFromAxisAngle(frontMine, -FingerBehindTilt * Math.Clamp(aside / 0.08f, -1f, 1f));
                    }
                }
                Vector3 AnalTurned(Vector3 at) => analPivot + analShift + Vector3.Transform(at - analPivot, analTurn);
                Vector3 Anal(Vector3 at) => hold.FingerWhich == 1 ? analTip + Vector3.Transform(AnalTurned(at) - analTip, analTilt) : at;
                Vector3 KosiWay(Vector3 v) => Vector3.Transform(Vector3.Transform(SafeNormal(KosiTurned(new Vector3(v.X, v.Y, v.Z * mirrorZ)), Vector3.UnitY), analTurn), analTilt);
                // (moved by the fingering's own left, up and forward (metres, her height's): her left, up her, her front)
                var moved = hold.Stroking ? KosiTurned(new Vector3(-hold.FingerHigh, -hold.StrokeNudge.Y, hold.StrokeNudge.X)) * (herScale.Y * unitF) : Vector3.Zero;
                // through the stroke: rubbing her (out) to in her (in) - as far in as the amount takes it
                var shapeT = Math.Clamp(hold.GripT, 0f, 1f) * Math.Clamp(hold.StrokeAmount, 0.1f, 1f);
                var rub = FingerRubbing;
                var inside = FingerInside;
                if(hold.FingerWhich == 1) analTip = AnalTurned(KosiAt(Vector3.Lerp(rub.Tip, inside.Tip, shapeT)) + moved);
                var knuckleAt = Anal(KosiAt(Vector3.Lerp(rub.Knuckle, inside.Knuckle, shapeT)) + moved);
                var middleAt = Anal(KosiAt(Vector3.Lerp(rub.Middle, inside.Middle, shapeT)) + moved);
                var lastAt = Anal(KosiAt(Vector3.Lerp(rub.Last, inside.Last, shapeT)) + moved);
                var tipAt = Anal(KosiAt(Vector3.Lerp(rub.Tip, inside.Tip, shapeT)) + moved);
                // (the joints and tip off the knuckle as far as your own middle finger's long against the pose's (as drawn:
                // knuckle to middle joint, to the last, and on to its tip - FingerTip): a longer, shorter hand's tip lands too)
                float myLength = 0;
                if(Read(pose, BoneIndex(body, pose, $"j_naka_a_{SideName[side]}"), out var myKnuckle, out _) && Read(pose, BoneIndex(body, pose, $"j_naka_b_{SideName[side]}"), out var myMiddle, out _)) {
                    var myFirst = Vector3.Distance(myKnuckle, myMiddle);
                    myLength = (Read(pose, BoneIndex(body, pose, $"iv_naka_c_{SideName[side]}"), out var myLast, out _) ? myFirst + Vector3.Distance(myMiddle, myLast) * 1.8f : myFirst * 2.1f) * handGrow;
                }
                var poseLength = Vector3.Distance(knuckleAt, middleAt) + Vector3.Distance(middleAt, lastAt) + Vector3.Distance(lastAt, tipAt);
                var fingerScale = poseLength > 1e-5f && myLength > 1e-5f ? Math.Clamp(myLength / poseLength, 0.5f, 2f) : 1f;
                palmTarget = knuckleAt;
                fingerMiddleAt = knuckleAt + (middleAt - knuckleAt) * fingerScale;
                fingerLastAt = knuckleAt + (lastAt - knuckleAt) * fingerScale;
                fingerTipAt = knuckleAt + (tipAt - knuckleAt) * fingerScale;
                fingerIndexBeside = Vector3.Transform(Vector3.Transform(KosiTurned(new Vector3(FingerIndexBeside.X, FingerIndexBeside.Y, FingerIndexBeside.Z * mirrorZ)) * (raceScale * spread / 100f * herScale.Y * unitF), analTurn), analTilt);
                fingerTipWanted = fingerTipAt;
                // (the hand's line and the palm's way, the palm squared to it)
                fingerWay = KosiWay(Vector3.Lerp(rub.Forward, inside.Forward, shapeT));
                var palmWay = KosiWay(Vector3.Lerp(rub.Palm, inside.Palm, shapeT));
                palmFace = SafeNormal(palmWay - fingerWay * Vector3.Dot(palmWay, fingerWay), palmWay);
                // (how deep, once in: half a centimetre rubbing her, one and a half in her)
                fingerDepth = (0.005f + 0.01f * shapeT) * raceScale;
                // (and what the body bends forward to reach, if it has to: the further of the two knuckles - the same all
                // through the stroke, so the arm does the in and out, not the body - FingerReachBend)
                var reachRub = Anal(KosiAt(rub.Knuckle) + moved);
                var reachInside = Anal(KosiAt(inside.Knuckle) + moved);
                hold.FingerReachWorld = ToWorld(Vector3.Distance(shoulder, reachRub) >= Vector3.Distance(shoulder, reachInside) ? reachRub : reachInside);
                hold.FingerReachFrame = renderFrame;
                surface = fingerTipAt;
                // her pussy opened a little round them (HoleOpen.cs) - by the one hand in her, never as well as a DPS into it
                // (nor the test toy in your own: DpsProp.cs opens it then) - and only once they're really in her, as deep as
                // they are (last frame's: measured once posed, below)
                if(FingersIn(hold) && FingerHandOn(hold.Actor, hold.FingerWhich) == hold && !HoleTaken(hold.Actor, hold.FingerWhich) && !(DpsPropWorking() == 0 && hold.Actor == (SelfActor()?.Address ?? 0)))
                    HoleNote(hold.Actor, hold.FingerWhich, MathF.Max(hold.FingerDepth, 0f), FingerOpen * SmoothStep(hold.Weight), 1f);
            }
            // breasts / butt: the hand as in the example poses
            var partGrip = grip || looseGrip ? null : PartGripFor(def.Kind);
            var fallbackShift = Vector3.Zero;
            var partForward = Vector3.UnitZ;   // the grabbed body's forward (your model space)
            Vector3? elbowWay = null;
            float[]? tune = null;
            var mirrorSide = def.Bone.EndsWith("_r", StringComparison.Ordinal) ? -1f : 1f;
            // your hand on your own other side (left hand on the right breast / cheek): the example grip is the other
            // hand's - mirrored over it'd be the wrong way round (the palm turned out, the wrist twisted). Its own shape,
            // flat on the skin, the fingers round the part as in the example poses (TouchPresets: SelfCross...)
            var crossingPart = hold.Actor == actor && def.Kind is ZoneKind.Breasts or ZoneKind.Butt &&
                (def.Bone.EndsWith("_r", StringComparison.Ordinal) ? side == 0 : def.Bone.EndsWith("_l", StringComparison.Ordinal) && side == 1);
            if(partGrip != null && PartFrame(hold.Actor, def, out var anchorWorld, out var leftWorld, out var upWorld, out var forwardWorld, out var widthWorld)) {
                var toModel = Quaternion.Inverse(rootTurn);
                Vector3 lm = Vector3.Transform(leftWorld, toModel), um = Vector3.Transform(upWorld, toModel), fm = Vector3.Transform(forwardWorld, toModel);
                var mirrorPart = def.Bone.EndsWith("_r", StringComparison.Ordinal) ? -1f : 1f;
                Vector3 InBody(Vector3 v) => lm * v.X * mirrorPart + um * v.Y + fm * v.Z;
                var anchor = Vector3.Transform(anchorWorld - rootAt, toModel) / rootScale;
                // the tuned defaults (from testing) plus the sliders on top
                var saved = config.TuneFor(def.Kind);
                var baseTune = BaseTune(def.Kind);
                tune = new float[saved.Length];
                // (the tuning is for grabbing yourself - someone else's part: the grip from their body, untuned)
                if(hold.Actor == actor && !crossingPart)
                    for(var i = 0; i < tune.Length; i++) tune[i] = saved[i] + (i < baseTune.Length ? baseTune[i] : 0);
                // tuning: cm on a usual body (spine about 0.35 m)
                var offset = partGrip.Offset + new Vector3(tune[0], tune[1], tune[2]) / 100f / 0.35f * partGrip.Width / 0.4533f;
                var k = widthWorld / partGrip.Width / MathF.Max(rootScale.Y, 0.01f);
                palmFace = SafeNormal(InBody(partGrip.Palm), palmFace);
                fingerWay = SafeNormal(InBody(hold.Actor == actor ? partGrip.Fingers : partGrip.OthersFingers), fingerWay);
                if(crossingPart && PartShapeFor(def.Kind, false, 0, true) is { } crossShape) {
                    // (the palm on the part's middle, facing it - flattened onto the skin below; the fingers as posed)
                    palmFace = SafeNormal(InBody(partGrip.Palm * new Vector3(-1, 1, 1)), palmFace);   // (from its inner side, not the outer)
                    fingerWay = SafeNormal(InBody(crossShape.Dir), fingerWay);
                }
                // the wheel / hand distance setting: closer or further than the example (3 cm = as in it)
                // the wheel / hand distance: the butt moves forward / back (+ = back, away from it), the breasts off the palm
                var away = def.Kind == ZoneKind.Butt ? -fm : -palmFace;
                var palmFromBone = InBody(offset) * k;
                fallbackShift = away * handDistance / MathF.Max(rootScale.Y, 0.01f);   // (the wheel, off the skin)
                partForward = fm;
                // the part pulled / jiggling: the hand moves the way the part's own bone does (its slide is already in the
                // bone's spot; its turn and swell carried here) - a bit less than the bone, as the skin only partly follows it
                if(bodies.TryGetValue(hold.Actor, out var partBody) && partBody.Springs[hold.Zone] is { } partSpring &&
                    Root(hold.Actor, out _, out var partTurn, out _)) {
                    var turnInMine = Quaternion.Normalize(toModel * partTurn * partSpring.Rotation * Quaternion.Inverse(partTurn) * rootTurn);
                    palmFromBone = Vector3.Transform(palmFromBone, Quaternion.Slerp(Quaternion.Identity, turnInMine, PartFollow)) *
                        (1 + partSpring.Bulge * PartFollow);
                }
                palmTarget = anchor + palmFromBone;
                surface = anchor;
                if(hold.Actor == actor && !crossingPart) elbowWay = InBody(partGrip.Elbow);   // (across: the examples' elbow - ArmPoses.cs)
                // tuning: turn (round the palm's facing), tilt (fingers toward / away from it), roll (round the fingers) -
                // mirrored on the right-hand parts so both sides tune alike
                var sideAxis = SafeNormal(Vector3.Cross(palmFace, fingerWay), Vector3.UnitX);
                const float rad = MathF.PI / 180;
                var adjust = Quaternion.CreateFromAxisAngle(palmFace, tune[3] * rad * mirrorSide) *
                    Quaternion.CreateFromAxisAngle(sideAxis, tune[4] * rad) *
                    Quaternion.CreateFromAxisAngle(SafeNormal(fingerWay, Vector3.UnitY), tune[5] * rad * mirrorSide);
                palmFace = Vector3.Normalize(Vector3.Transform(palmFace, adjust));
                fingerWay = Vector3.Normalize(Vector3.Transform(fingerWay, adjust));
            } else partGrip = null;
            // onto the real mesh, followed exactly this frame: the palm on it (its own skin's depth off it), flat to it;
            // the fingers then curl until they touch it. Nothing eased or nudged - it's where the mesh is.
            contactOn = false;
            var onSkin = false;
            var unit = 1 / MathF.Max(rootScale.Y, 0.01f);
            var wheel = (def.Kind == ZoneKind.Butt ? 0 : handDistance) * unit;   // the butt's wheel slides the spot instead
            var measuredDepth = PalmDepth(actor, side);
            var palmDepth = (measuredDepth > 0 ? measuredDepth : PalmThickness) * handGrow;
            var touch = def.Kind == ZoneKind.Skin;   // resting on the skin anywhere: flat on it, nothing pulled
            hold.OwnBody = hold.Actor == actor;
            // holding hands: both hands meet between you, as in the example (their arm comes too - see the partners)
            // (holding both hands: face to face - each pair of hands between you on its side)
            // (which way of holding them: /slappy cpose - HoldPoses.cs)
            var meetFacing = def.Kind == ZoneKind.Hand && FacingPair(actor, hold.Actor);
            var meetKind = def.Kind == ZoneKind.Hand ? HoldKindFor(actor, hold.Actor, meetFacing) : -1;
            (string Joint, Quaternion K)[]? meetShape = null;
            Vector3? meetElbow = null;
            Vector3 meetPalm = default, meetFace = default, meetFingers = default;
            bool met = false, meetLead = false;
            if(def.Kind == ZoneKind.Hand) {
                if(meetKind >= 0) met = PoseMeet(meetKind, actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), out meetPalm, out meetFace, out meetFingers, out meetLead, out meetShape, out meetElbow);
                if(!met) {
                    meetShape = null;
                    meetElbow = null;
                    met = meetFacing
                        ? FaceMeet(actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), out meetPalm, out meetFace, out meetFingers, out meetLead)
                        : HandMeet(actor, side, hold.Actor, ZoneDef.HandSideOf(hold.Zone), out meetPalm, out meetFace, out meetFingers, out meetLead);
                }
            }
            if(met) {
                var toMineMeet = Quaternion.Inverse(rootTurn);
                palmTarget = Vector3.Transform(meetPalm - rootAt, toMineMeet) / rootScale;
                palmFace = SafeNormal(Vector3.Transform(meetFace, toMineMeet), palmFace);
                fingerWay = SafeNormal(Vector3.Transform(meetFingers, toMineMeet), fingerWay);
                surface = palmTarget;
                onSkin = true;
                hold.MeetLead = meetLead;
                hold.MeetShape = meetShape;
                hold.MeetElbow = meetElbow;
                hold.MeetOnBody = meetShape != null && meetKind >= 0 && HoldKinds[meetKind].OnBody;
            }
            if(config.SnapToSkin && !hold.World && (grip || partGrip != null || touch) && skins.TryGetValue(hold.Actor, out var skinCloud) && skinCloud.Done &&
                Root(hold.Actor, out var tAt, out var tTurn, out var tScale)) {
                var toMineTurn = Quaternion.Inverse(rootTurn);
                Vector3 ToMine(Vector3 targetModel) => Vector3.Transform(tAt + Vector3.Transform(targetModel * tScale, tTurn) - rootAt, toMineTurn) / rootScale;
                Vector3 TurnToMine(Vector3 targetDir) => Vector3.Transform(Vector3.Transform(targetDir, tTurn), toMineTurn);
                Vector3 TurnFromMine(Vector3 mine) => Vector3.Transform(Vector3.Transform(mine, rootTurn), Quaternion.Inverse(tTurn));
                Vector3 FromMine(Vector3 mine) => Vector3.Transform(rootAt + Vector3.Transform(mine * rootScale, rootTurn) - tAt, Quaternion.Inverse(tTurn)) / tScale;
                if(grip) {
                    // the penis: its cross-section where the hand is, from the skin points that far along it
                    // (a stroking hand: not the ring of skin points round it - that hops from one ring of them to the next as
                    // it slides; the shaft's own smooth line, as posed this frame)
                    if(!hold.Stroking && PenisRing96(hold, skinCloud, out var ringCentre, out var ringAxis, out var ringRadius)) {
                        tubeAt = ToMine(ringCentre);
                        tubeDir = SafeNormal(TurnToMine(ringAxis), tubeDir);
                        tubeRadius = ringRadius * tScale.Y / MathF.Max(rootScale.Y, 0.01f);
                        var shaftZ = tubeDir;
                        ShaftFrame(hold, rootTurn, shaftZ, out var shaftX, out var shaftY);
                        if(hold.Stroking && hold.StrokeNudge != Vector2.Zero) tubeAt += (shaftX * hold.StrokeNudge.X + shaftY * hold.StrokeNudge.Y) * MathF.Max(hold.ShaftScale, 0.3f) / MathF.Max(rootScale.Y, 0.01f);
                        var gripMirror = side == 0 ? -1f : 1f;
                        // the palm on the same side of it as in the animation, flat against it; the fingers round it
                        var radial = SafeNormal(shaftX * GripOffset.X * gripMirror + shaftY * GripOffset.Y, -shaftX * gripMirror);
                        fingerWay = SafeNormal(shaftX * GripFingers.X * gripMirror + shaftY * GripFingers.Y + shaftZ * GripFingers.Z, fingerWay);
                        // (made for where your arm comes from - see ShaftGripFromArm)
                        var armGrip = ShaftGripFromArm(hold, side, tubeAt, shaftZ, shaftX, shaftY, shoulder, out var armRadial, out _, out var armFingers);
                        if(armGrip) {
                            radial = armRadial;
                            fingerWay = armFingers;
                        }
                        // (the penis has its own hand distance - 0: the palm right on it - not the general one)
                        palmTarget = tubeAt + radial * (tubeRadius + palmDepth + config.PenisHandDistance * unit);
                        if(armGrip) palmTarget -= fingerWay * GripAlongPalm(body, pose, side, 2f * tubeRadius);
                        palmFace = -radial;
                        fingerThickness = FingerThickness * handGrow;
                        surface = tubeAt + radial * tubeRadius;
                        onSkin = true;
                    }
                    // (a stroking hand: round the mesh as a held one is - the skin's own middle where the hand is, which way
                    // it runs there and how thick it is - only how far along it stays the stroke's own smooth line. Eased as
                    // it slides, kept in the shaft owner's own frame: nothing trails them moving, nothing hops)
                    else if(hold.Stroking) {
                        var strokeLine = FromMine(tubeAt);
                        if(PenisRing96(hold, skinCloud, out var meshCentre, out var meshAxis, out var meshRadius)) {
                            if(Vector3.Dot(TurnToMine(meshAxis), tubeDir) < 0) meshAxis = -meshAxis;
                            var meshOff = meshCentre - strokeLine;
                            meshOff -= meshAxis * Vector3.Dot(meshOff, meshAxis);   // (square to it: how far along is the stroke's)
                            if(meshOff.Length() > 0.05f) meshOff = Vector3.Normalize(meshOff) * 0.05f;
                            var meshWant = meshRadius * tScale.Y / MathF.Max(rootScale.Y, 0.01f);
                            if(hold.StrokeThick != 0) meshWant = MathF.Max(0.004f, meshWant + hold.StrokeThick / MathF.Max(rootScale.Y, 0.01f));
                            var meshEase = hold.StrokeMeshKnown ? MathF.Min(1f, dt * 12f) : 1f;
                            hold.StrokeOff += (meshOff - hold.StrokeOff) * meshEase;
                            hold.StrokeAxis = hold.StrokeMeshKnown ? SafeNormal(hold.StrokeAxis + (meshAxis - hold.StrokeAxis) * meshEase, meshAxis) : meshAxis;
                            hold.StrokeRadius = hold.StrokeMeshKnown ? hold.StrokeRadius + (meshWant - hold.StrokeRadius) * MathF.Min(1f, dt * 8f) : meshWant;
                            hold.StrokeMeshKnown = true;
                        }
                        if(hold.StrokeMeshKnown) {
                            tubeAt = ToMine(strokeLine + hold.StrokeOff);
                            tubeDir = SafeNormal(TurnToMine(hold.StrokeAxis), tubeDir);
                            tubeRadius = hold.StrokeRadius;
                            var radialNow = -palmFace;
                            radialNow = SafeNormal(radialNow - tubeDir * Vector3.Dot(radialNow, tubeDir), radialNow);
                            palmFace = -radialNow;
                            palmTarget = tubeAt + radialNow * (tubeRadius + palmDepth + config.PenisHandDistance * unit);
                            if(shaftArmGrip) palmTarget -= fingerWay * GripAlongPalm(body, pose, side, 2f * tubeRadius);
                            fingerThickness = FingerThickness * handGrow;
                            surface = tubeAt + radialNow * tubeRadius;
                            onSkin = true;
                        }
                    }
                } else {
                    // breasts / butt: stuck to the skin points it landed on (landing again when the butt's wheel slides it)
                    var slide = def.Kind == ZoneKind.Butt ? handDistance : 0;
                    if(hold.Anchor == null || hold.AnchorCloud != skinCloud || hold.AnchorWheel != slide) {
                        if(hold.Actor == actor && touch) { SameSpotIn(hold, skinCloud); WaitTillPriced(hold, skinCloud); }
                        // (moving from one spot to another: where it was, to glide over from)
                        Vector3 oldSpot = default, oldFacing = default;
                        var hadSpot = hold.Anchor != null && hold.AnchorCloud == skinCloud &&
                            AnchorNow96(hold, ToMine, TurnToMine, out oldSpot, out oldFacing);
                        // land where the grip puts it; the butt's wheel then slides that spot along the skin, forward /
                        // back across the cheek (+: back), and lands again there
                        // where it lands: the spot you clicked on the skin (as it is now), else where the grip puts it
                        // (someone else, not clicked on the skin: the middle of the part - its circle's spot; your own
                        // grip's spot is for reaching round yourself)
                        // (the balls: always where the cupping hand goes - under them - not their middle)
                        var landAt = hold.Actor == actor || def.Kind == ZoneKind.Balls ? FromMine(palmTarget)
                            : FromMine(Vector3.Transform(hold.SurfaceWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale);
                        // (resting on the skin: only ever where it was clicked. That point not readable just now (its bones in
                        // another skeleton - the head's, the ears' - not in step this frame), it landed where the zone's own
                        // spot is: down by the hips - a hand moved about on the head went to the hip. The nearest skin to it
                        // that can be read instead; none: it stays where it is)
                        var landOk = true;
                        if(hold.ClickedVertex >= 0 && hold.ClickedCloud == skinCloud && hold.ClickedVertex < skinCloud.Vertices.Count) {
                            var clickPose = Pose(hold.Actor, out _);
                            var clicked = skinCloud.Vertices[hold.SpotVertex];
                            if(clickPose != null && SkinPointNow(BodyFor(hold.Actor), clickPose, skinCloud, clicked, out var clickedAt, out _))
                                landAt = clickedAt;
                            else if(def.Kind == ZoneKind.Skin) {
                                var restOff = 0f;
                                var fromDefault = landAt;
                                landOk = clickPose != null && NearestReadable96(BodyFor(hold.Actor), clickPose, skinCloud, clicked, out landAt, out restOff);
                                if(!landOk) landAt = fromDefault;
                                if(LoggingOn && local) Log.Warning(FormattableString.Invariant($"[hands] touch: the clicked skin point {hold.ClickedVertex} ({clicked.PartBone}, {clicked.Kind}, {clicked.Area}) can't be read now - {(landOk ? $"the nearest that can, {restOff * 100:0.0} cm from it" : "none near it either: the hand stays")}"));
                            }
                        } else if(def.Kind == ZoneKind.Skin && hold.ClickedVertex >= 0) {
                            landOk = hold.Anchor == null;
                            if(LoggingOn && local) Log.Warning($"[hands] touch: the clicked skin point {hold.ClickedVertex} isn't of the skin in use (other skin {hold.ClickedCloud != skinCloud}, of {skinCloud.Vertices.Count})");
                        }
                        if(!landOk && hold.Anchor != null && hold.AnchorCloud == skinCloud) hold.AnchorWheel = slide;   // (as it is, till the next spot)
                        else if(AnchorHand96(hold, skinCloud, def.Kind, landAt)) {
                            hold.AnchorWheel = slide;
                            if(slide != 0 && AnchorNow96(hold, ToMine, TurnToMine, out var baseSpot, out var baseFacing)) {
                                var forwardThere = Vector3.Transform(Vector3.Transform(partForward, rootTurn), Quaternion.Inverse(tTurn));
                                var slideWay = SafeNormal(forwardThere - baseFacing * Vector3.Dot(forwardThere, baseFacing), forwardThere);
                                AnchorHand96(hold, skinCloud, def.Kind, baseSpot - slideWay * slide / MathF.Max(tScale.Y, 0.01f));
                            }
                            hold.Rested = 0;
                            // glide over from the old spot (what's left of it is added on, fading out) - on your own body, round it if
                            // it's in between (from your belly to your back): a hop to skin facing the other way, or a long way. Sliding
                            // along, the hand stays on your skin as it is (GlideOnSkin) - every landing checked against the outline
                            // round your spine, the top of your head counted as deep inside you: petting it, the hand set off round you
                            // two or three times a second, stood still a moment first each time
                            if(hadSpot && AnchorNow96(hold, ToMine, TurnToMine, out var newSpot, out var newFacing)) {
                                if(hold.Actor == actor && touch && hold.Here >= 0.5f && drawnArms.TryGetValue((actor, side), out var drawn) && drawn.Hold == hold && drawn.Bones.Count > 0 &&
                                   (Vector3.Dot(oldFacing, newFacing) < SlideHopFacing || Vector3.DistanceSquared(ToMine(oldSpot + hold.SpotLag), ToMine(newSpot)) > SlideHopFar * SlideHopFar) &&
                                   ThroughYou(actor, body, pose, side, ToMine(oldSpot + hold.SpotLag), ToMine(newSpot))) {
                                    ComeOver(hold, drawn);
                                    hold.SpotLag = hold.SpotLagSpeed = oldSpot = newSpot = Vector3.Zero;
                                    oldFacing = newFacing;
                                    hold.SmoothOut = hold.SmoothFace = hold.SmoothFingers = Vector3.Zero;
                                    hold.HasElbowSwing = hold.HasHandInChest = false;
                                }
                                hold.SpotLag += oldSpot - newSpot;
                                hold.FacingFrom = SafeNormal(Vector3.Lerp(oldFacing, newFacing, hold.FacingBlend), newFacing);
                                hold.FacingBlend = 0;
                            }
                        }
                    }
                    // the glide fades out: then it's exactly on the skin again
                    // (a spring, not a plain fade: it keeps its speed from one landing to the next - dragged with the middle
                    // button, it slides on smoothly instead of a jump and a slowdown every few frames)
                    var glideDt = Math.Clamp(dt, 0, 0.1f);
                    var fade = MathF.Exp(-glideDt * GlideSpring);
                    var push = (hold.SpotLagSpeed + hold.SpotLag * GlideSpring) * glideDt;
                    hold.SpotLagSpeed = (hold.SpotLagSpeed - push * GlideSpring) * fade;
                    hold.SpotLag = (hold.SpotLag + push) * fade;
                    fade = MathF.Exp(-glideDt * GlideSpeed);
                    hold.FacingBlend = 1 - (1 - hold.FacingBlend) * fade;
                    var skinNow = AnchorNow96(hold, ToMine, TurnToMine, out var spot, out var facing);
                    // (the skin not found this frame - dragged onto where no hand can rest (the hair, an edge), or its points not
                    // read: where it last was on the skin, kept. Not the zone's own spot - for plain skin that's down by the
                    // hips: a hand moved about on your head dropped to your hip and back)
                    if(skinNow) { hold.SkinSpot = spot; hold.SkinFacing = facing; hold.HasSkinSpot = true; }
                    else if(hold.HasSkinSpot) { spot = hold.SkinSpot; facing = hold.SkinFacing; skinNow = true; }
                    if(skinNow) {
                        spot += hold.SpotLag;
                        if(hold.FacingBlend < 1 && hold.FacingFrom != Vector3.Zero)
                            facing = SafeNormal(Vector3.Lerp(hold.FacingFrom, facing, hold.FacingBlend), facing);
                        var spotMine = ToMine(spot);
                        if(touch && hold.Actor == actor) spotMine = GlideOnSkin(spotMine, ToMine(spot - hold.SpotLag), hold, dt);
                        var outMine = SafeNormal(TurnToMine(facing), -palmFace);
                        // resting on the skin: flat on the skin under the whole palm (its facing averaged over a palm's width,
                        // not just the spot)
                        var rounded = false;
                        Vector3 skinFacing = default, roundWay = default;
                        var roundness = 0f;
                        if(touch && SurfaceAround96(spotMine, 0.05f / MathF.Max(rootScale.Y, 0.01f), out skinFacing, out roundWay, out roundness)) {
                            outMine = SafeNormal(Vector3.Lerp(outMine, skinFacing, 0.7f), outMine);
                            rounded = true;
                        }
                        // resting: that facing eased - each landing (dragged, it lands again ~12 times a second) brought the skin's
                        // facing there all at once: over the nose, round the eyes, a big swing each time, the hand jerking with
                        // it. Kept in their body's frame (it turns with them). (Not a grab: a breast's bounce is followed as is)
                        if(touch && hold.Actor == actor) {
                            // (your own: it goes with the bone under that skin. Once it's there only slowly: as you breathe, points come
                            // and go at the edge of what it's averaged over, and the hand twitched)
                            hold.Rested += Math.Clamp(dt, 0, 0.1f);
                            var bone = skinCloud.Vertices.Count > hold.SpotVertex && hold.SpotVertex >= 0 ? SkinBoneOf(body, pose, skinCloud, skinCloud.Vertices[hold.SpotVertex]) : -1;
                            var onBone = Read(pose, bone, out _, out var boneTurn) ? boneTurn : Quaternion.Identity;
                            if(bone != hold.SkinBone) {
                                var moved = Quaternion.Normalize(Quaternion.Inverse(onBone) * (Read(pose, hold.SkinBone, out _, out var wasTurn) ? wasTurn : Quaternion.Identity));
                                hold.SmoothOut = Vector3.Transform(hold.SmoothOut, moved);
                                hold.FingersOnSkin = Vector3.Transform(hold.FingersOnSkin, moved);
                                hold.SkinBone = bone;
                            }
                            var outThere = Vector3.Transform(outMine, Quaternion.Inverse(onBone));
                            hold.SmoothOut = hold.SmoothOut == Vector3.Zero ? outThere : EaseToward(hold.SmoothOut, outThere, dt, hold.Rested < 0.4f ? SkinTurnEase : SkinTurnRested, SkinTurnMost);
                            outMine = SafeNormal(Vector3.Transform(hold.SmoothOut, onBone), outMine);
                        } else if(touch) {
                            var outThere = TurnFromMine(outMine);
                            hold.SmoothOut = hold.SmoothOut == Vector3.Zero ? outThere : EaseToward(hold.SmoothOut, outThere, dt, SkinTurnEase, SkinTurnMost);
                            outMine = SafeNormal(TurnToMine(hold.SmoothOut), outMine);
                        }
                        palmTarget = spotMine + outMine * (palmDepth + wheel);
                        if(touch && surfaceOn && hold.Actor == actor) SeatPalm(actor, side, hold, fingerWay, wheel, handGrow, dt, ref palmTarget, ref outMine);
                        // yourself: the example's palm, mostly flat on the skin; someone else: flat on their skin
                        palmFace = hold.Actor == actor && !touch && !crossingPart ? SafeNormal(Vector3.Lerp(palmFace, -outMine, 0.75f), -outMine) : -outMine;
                        if(touch && Read(pose, upper, out var shoulderAtNow, out _)) {
                            // the fingers the way the arm reaches - and on a rounded part (an arm, a thigh, a waist) turned to go
                            // round it, so they wrap it
                            var reachOn = SafeNormal(spotMine - shoulderAtNow, fingerWay);
                            // the area's hand shape (cheek, head, shoulder, back...): its fingers' way on that body
                            // (someone else: from in front of them, behind or beside - each its own hand shapes)
                            var approach = hold.Actor != actor ? ApproachOf(actor, hold.Actor) : 0;
                            if(hold.PresetVertex != hold.SpotVertex || hold.PresetApproach != approach) {
                                hold.PresetVertex = hold.SpotVertex;
                                hold.PresetApproach = approach;
                                hold.Preset = hold.ClickedVertex >= 0 && hold.ClickedCloud == skinCloud && hold.ClickedVertex < skinCloud.Vertices.Count
                                    ? PresetFor96(skinCloud, skinCloud.Vertices[hold.SpotVertex], approach, out hold.PresetSide, hold.Actor != actor, side) : null;
                                // (the fingers' way: the areas' round the spot mixed by how near they are - at a border between
                                // two (tummy / hip / lower belly) it turned a quarter round or more in one step, sliding across)
                                hold.PresetShare = 0;
                                if(hold.ClickedVertex >= 0 && hold.ClickedCloud == skinCloud && hold.ClickedVertex < skinCloud.Vertices.Count &&
                                   PresetWayAround96(skinCloud, hold.SpotVertex, approach, hold.Actor != actor, side, out var mixedWay, out var mixedShare)) {
                                    hold.PresetWay = mixedWay;
                                    hold.PresetShare = mixedShare;
                                } else if(hold.Preset is { } only) {
                                    hold.PresetWay = hold.PresetSide == 0 ? only.Dir : new Vector3(-only.Dir.X, only.Dir.Y, only.Dir.Z);
                                    hold.PresetShare = 1;
                                }
                            }
                            // (the fingers' own pose: the area's where the hand rests - not changed under it while it's dragged about)
                            if(!hold.ShapeSet || (DateTime.UtcNow - hold.SlidAt).TotalSeconds > 0.35) { hold.Shape = hold.Preset; hold.ShapeSet = true; }
                            Vector3? presetWay = null;
                            var presetShare = 0f;
                            if(hold.PresetShare > 0 && BodyFrameNow(hold.Actor, out var bodyLeft, out var areaUp, out var bodyForward)) {
                                var d = hold.PresetWay;
                                var way = SafeNormal(TurnToMine(bodyLeft * d.X + areaUp * d.Y + bodyForward * d.Z), reachOn);
                                way = SafeNormal(way - outMine * Vector3.Dot(way, outMine), way);
                                // (on yourself as posed; on someone else, unless it'd twist your wrist right round)
                                if(hold.Actor == actor || Vector3.Dot(way, reachOn) > -0.3f) { presetWay = way; presetShare = hold.PresetShare; }
                            }
                            // (a leg with no hand shape of its own: the fingers along the leg - the way the arm reaches, laid on the skin;
                            // where that's nearly straight into the skin, hip to knee. Not turned to go round it: on the outside
                            // of a standing thigh that way is forward, and the hand lay across the leg with the wrist bent over)
                            var legBone = presetShare < 0.999f && hold.ClickedVertex >= 0 && hold.ClickedCloud == skinCloud && hold.ClickedVertex < skinCloud.Vertices.Count
                                ? skinCloud.Vertices[hold.SpotVertex].PartBone : string.Empty;
                            var onLeg = legBone.StartsWith("j_asi_a", StringComparison.Ordinal) || legBone.StartsWith("j_asi_b", StringComparison.Ordinal);
                            if(rounded) {
                                // (which way round: as it went last - by the arm's reach only the first time. Down a belly the reach
                                // is square to it, and the fingers flipped left / right by a hair)
                                if(Vector3.Dot(roundWay, hold.RoundWay != Vector3.Zero ? hold.RoundWay : reachOn) < 0) roundWay = -roundWay;
                                hold.RoundWay = roundWay;
                                if(!onLeg) reachOn = SafeNormal(Vector3.Lerp(reachOn, roundWay, roundness * 0.85f), reachOn);
                            }
                            if(onLeg) {
                                var legSide = legBone.EndsWith("_l", StringComparison.Ordinal) ? "l" : "r";
                                var targetBody = HandBody(hold.Actor);
                                if(ModelPoint(hold.Actor, targetBody, "j_asi_a_" + legSide, out var hipAt) && ModelPoint(hold.Actor, targetBody, "j_asi_c_" + legSide, out var kneeAt)) {
                                    var alongLeg = SafeNormal(TurnToMine(kneeAt - hipAt), reachOn);
                                    alongLeg = SafeNormal(alongLeg - outMine * Vector3.Dot(alongLeg, outMine), alongLeg);
                                    var flatReach = reachOn - outMine * Vector3.Dot(reachOn, outMine);
                                    // (whichever way along the leg the arm comes: toward the knee reaching down, the hip reaching up)
                                    if(Vector3.Dot(alongLeg, flatReach) < 0) alongLeg = -alongLeg;
                                    var byReach = Math.Clamp((flatReach.Length() - 0.25f) / 0.35f, 0f, 1f);
                                    // (mostly along the leg - the reach only leans it)
                                    reachOn = SafeNormal(Vector3.Lerp(alongLeg, SafeNormal(flatReach, alongLeg), byReach * 0.35f), alongLeg);
                                }
                            }
                            var plainWay = SafeNormal(reachOn - outMine * Vector3.Dot(reachOn, outMine), fingerWay);
                            if(presetWay is { } shaped && presetShare < 0.999f) {
                                // (part of the skin round the spot has no hand shape - the edge of one: turned from the arm's
                                // way to the shape's by its share)
                                var share = presetShare * presetShare * (3 - 2 * presetShare);
                                var mixed = TurnToward(plainWay, shaped, share, outMine);
                                fingerWay = SafeNormal(mixed - outMine * Vector3.Dot(mixed, outMine), shaped);
                            } else fingerWay = presetWay ?? plainWay;
                            // (/slappy hand demo: another way for the fingers, to compare - on someone else: your own hand's are picked below)
                            if(handDemoWay != 4) hold.KeptWay = Vector3.Zero;
                            if(handDemoWay != 0 && hold.Actor != actor) {
                                Vector3 Flat(Vector3 w, Vector3 fallback) => SafeNormal(w - outMine * Vector3.Dot(w, outMine), fallback);
                                var armReach = SafeNormal(spotMine - shoulderAtNow, fingerWay);
                                var armWay = Flat(armReach, fingerWay);
                                switch(handDemoWay) {
                                    case 1:
                                        fingerWay = hold.Preset is { } one && BodyFrameNow(hold.Actor, out var demoLeft, out var demoUp, out var demoForward)
                                            ? Flat(TurnToMine(demoLeft * (hold.PresetSide == 0 ? one.Dir.X : -one.Dir.X) + demoUp * one.Dir.Y + demoForward * one.Dir.Z), armWay)
                                            : armWay;
                                        break;
                                    case 2: fingerWay = armWay; break;
                                    case 3: fingerWay = hold.ForeWay != Vector3.Zero ? Flat(hold.ForeWay, armWay) : armWay; break;
                                    case 4: hold.KeptWay = fingerWay = hold.KeptWay == Vector3.Zero ? fingerWay : Flat(hold.KeptWay, fingerWay); break;
                                    case 5: {
                                        var flipAt = shoulderAtNow.Y + config.FlipHeightBreasts / 100f;
                                        var lean = Vector3.UnitY * Math.Clamp((spotMine.Y - flipAt) / MathF.Max(config.FlipBlend / 100f, 0.01f), -1f, 1f);
                                        fingerWay = Flat(SafeNormal(armReach * 0.5f + lean * 0.5f, armReach), armWay);
                                        break;
                                    }
                                }
                            }
                            // (yourself: turned round to where your arm can have them - just landed somewhere else, as they are till
                            // that's picked: ElbowSwing.cs)
                            hold.OwnFingers = hold.Actor == actor ? fingerWay : Vector3.Zero;
                            hold.OwnPalm = palmFace;
                            hold.OwnLift = palmDepth + wheel;
                            hold.LandPalm = Vector3.Zero;
                            if(hold.Actor == actor && hold.FingersFor != hold.SpotVertex && AnchorNow96(hold, ToMine, TurnToMine, out var landSpot, out var landFacing)) {
                                var landOut = SafeNormal(TurnToMine(landFacing), outMine);
                                if(SurfaceAround96(ToMine(landSpot), 0.05f / MathF.Max(rootScale.Y, 0.01f), out var landSkin, out _, out _)) landOut = SafeNormal(Vector3.Lerp(landOut, landSkin, 0.7f), landOut);
                                hold.LandPalm = -landOut;
                                hold.LandPalmAt = ToMine(landSpot) + landOut * (palmDepth + wheel);
                            }
                            if(hold.Actor == actor)
                                fingerWay = hold.FingersFor != hold.SpotVertex && hold.SmoothFingers != Vector3.Zero
                                    ? SafeNormal(hold.SmoothFingers - palmFace * Vector3.Dot(hold.SmoothFingers, palmFace), fingerWay)
                                    // (as picked, going with the skin it's on: worked out anew each frame, round a thigh they'd flip over
                                    // on a breath)
                                    : hold.FingersOnSkin != Vector3.Zero && Read(pose, hold.SkinBone, out _, out var skinTurn) &&
                                      Vector3.Transform(hold.FingersOnSkin, skinTurn) is var onSkinWay && MathF.Abs(Vector3.Dot(onSkinWay, palmFace)) < 0.95f
                                    ? SafeNormal(onSkinWay - palmFace * Vector3.Dot(onSkinWay, palmFace), fingerWay)
                                    : Vector3.Transform(fingerWay, Quaternion.CreateFromAxisAngle(palmFace, hold.FingerTurn));
                        } else if(hold.Actor != actor && Read(pose, upper, out var shoulderNow, out _)) {
                            // someone else: the fingers carry on the way your arm reaches (the wrist stays fairly
                            // straight), leaning down or up by where the part is against your own chest
                            var reachWay = SafeNormal(spotMine - shoulderNow, fingerWay);
                            // below your chest: the fingers point down; above it: up (smoothly in between)
                            var flipAt = shoulderNow.Y + (def.Kind == ZoneKind.Butt ? config.FlipHeightButt : config.FlipHeightBreasts) / 100f;
                            var lean = Vector3.UnitY * Math.Clamp((spotMine.Y - flipAt) / MathF.Max(config.FlipBlend / 100f, 0.01f), -1f, 1f);
                            var wanted = SafeNormal(reachWay * 0.5f + lean * 0.5f, fingerWay);
                            fingerWay = SafeNormal(wanted - outMine * Vector3.Dot(wanted, outMine), fingerWay);
                        }
                        contactOn = true;
                        fingerThickness = FingerThickness * handGrow;
                        surface = spotMine;
                        onSkin = true;
                    }
                }
            }
            if(onSkin) tubeOn = grip;
            else palmTarget += fallbackShift;
            Phase(ref phase, "set: 3 swing, turn");
            // (the penis slapped: the hand flat on its side, fingers on along the shaft toward the tip - not stood up across it)
            if(hold.Slap && def.Kind == ZoneKind.Penis && hold.HasChain) {
                var shaftMine = SafeNormal(Vector3.Transform(hold.ShaftDirWorld, Quaternion.Inverse(rootTurn)), fingerWay);
                // (whichever way along it carries on from your arm: reaching from in front of it, toward its base - from
                // behind / beside, toward the tip - never bent back at the wrist)
                if(Vector3.Dot(shaftMine, palmTarget - shoulder) < 0) shaftMine = -shaftMine;
                fingerWay = SafeNormal(shaftMine - palmFace * Vector3.Dot(shaftMine, palmFace), fingerWay);
            }
            // tapping a flaccid penis: the hand hangs in front of it, palm to the body, and the wrist flicks the fingers
            // onto it (PenisPat.cs - from the example)
            if(hold.Pat && !grip) PatHandPose(hold, surface, outward, partUp, shoulder, unit, out palmTarget, out palmFace, out fingerWay);
            // the fingers must lie across the palm: where the way they're meant to point is nearly the way the palm faces
            // (the very top of a breast - the palm facing down onto it, the example's fingers pointing down too) which
            // way is "forward" is a coin toss and the hand flips over. There they go the way your arm reaches instead
            // (eased between the two, so nothing jumps)
            {
                var flat = fingerWay - palmFace * Vector3.Dot(fingerWay, palmFace);
                var sure = Math.Clamp(flat.Length() / 0.5f, 0, 1);   // (more than 30 degrees off the palm's facing: as meant)
                if(sure < 1) {
                    var armWay = palmTarget - shoulder;
                    armWay -= palmFace * Vector3.Dot(armWay, palmFace);
                    if(armWay.LengthSquared() > 1e-8f) {
                        armWay = Vector3.Normalize(armWay);
                        var meant = flat.LengthSquared() > 1e-8f ? Vector3.Normalize(flat) : armWay;
                        // turned from the arm's way toward the meant one, round the palm's facing - as far as it's sure of it
                        var palmAxis = Vector3.Normalize(palmFace);
                        var apart = MathF.Atan2(Vector3.Dot(Vector3.Cross(armWay, meant), palmAxis), Vector3.Dot(armWay, meant));
                        fingerWay = SafeNormal(Vector3.Transform(armWay, Quaternion.CreateFromAxisAngle(palmAxis, apart * sure)), fingerWay);
                    }
                }
            }
            // the hand's turn eased too: a new spot's hand shape, or the skin's facing there, came in all at once - sliding
            // over the skin (and a pair's hand, a few spots a second over the network) it flicked about. Not a slap's swing,
            // not holding hands (the two hands must stay together)
            // (fingering: its turn eased already - eased again, the fingers lagged off the way in as she moved)
            hold.WristStep = surfaceOn && touch && hold.Actor == actor && !hold.Waiting ? WristTurnMost * Math.Clamp(dt, 0, 0.1f) : 0;
            if(!hold.Slap && !hold.Pat && def.Kind != ZoneKind.Hand && !fingering) {
                if(hold.SmoothFace == Vector3.Zero || hold.SmoothFingers == Vector3.Zero) { hold.SmoothFace = palmFace; hold.SmoothFingers = fingerWay; TurnStill(hold); }
                else {
                    // (your own hand: one turn of the whole hand, at its own pace; someone else's: each way turned round to its new one)
                    if(hold.Actor == actor) {
                        var turnStep = 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * HandTurnEase);
                        // (as one turn of the whole hand: blending the two ways on their own went through nothing - and flipped
                        // straight over in one frame - when the new way was close to the opposite)
                        var part = surfaceOn && touch ? TurnSprung(hold, TurnFrame(hold.SmoothFingers, hold.SmoothFace, fingerWay, palmFace), Math.Clamp(dt, 0, 0.1f))
                            : Quaternion.Slerp(Quaternion.Identity, TurnFrame(hold.SmoothFingers, hold.SmoothFace, fingerWay, palmFace), turnStep);
                        hold.SmoothFace = SafeNormal(Vector3.Transform(hold.SmoothFace, part), palmFace);
                        hold.SmoothFingers = SafeNormal(Vector3.Transform(hold.SmoothFingers, part), fingerWay);
                    } else {
                        var turnStep = 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * handDemoTurnEase);
                        // (turned round to it - not a straight line between the two: for a way nearly opposite that passes through
                        // nothing, and the hand snapped)
                        hold.SmoothFace = TurnToward(hold.SmoothFace, palmFace, turnStep, hold.SmoothFingers);
                        hold.SmoothFingers = TurnToward(hold.SmoothFingers, fingerWay, turnStep, palmFace);
                    }
                }
                palmFace = hold.SmoothFace;
                fingerWay = SafeNormal(hold.SmoothFingers - palmFace * Vector3.Dot(hold.SmoothFingers, palmFace), fingerWay);
            }
            // both hands on the same spot: the one placed later rests on the back of the other - not sunk through it. Off
            // the skin by a hand's thickness where they meet, less as they come apart (none 8 cm off)
            if(!hold.Slap && !hold.Pat && def.Kind != ZoneKind.Hand && hands[1 - side] is { Releasing: false, Away: false, Slap: false } under &&
               under.Actor == hold.Actor && under.PlacedAt < hold.PlacedAt && under.TargetFrame >= renderFrame - 1 && palmFace != Vector3.Zero) {
                var underAt = Vector3.Transform(under.TargetWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                var apart = Vector3.Distance(underAt, palmTarget);
                const float stackWithin = 0.08f, handThick = 0.035f;
                if(float.IsFinite(apart) && apart < stackWithin) {
                    var lift = 1f - apart / stackWithin;
                    palmTarget -= palmFace * (handThick * lift * lift * (3f - 2f * lift));
                }
            }
            // aimed so the hand as drawn (after Customize+'s sizes) lands there
            fingerDelta = handDelta;
            hold.HandUndo = Matrix4x4.Identity;
            if(Matrix4x4.Invert(handDelta, out var handUndo)) {
                hold.HandUndo = handUndo;
                palmTarget = Vector3.Transform(palmTarget, handUndo);
                palmFace = SafeNormal(Vector3.TransformNormal(palmFace, handUndo), palmFace);
                if(hold.LandPalm != Vector3.Zero) {
                    hold.LandPalmAt = Vector3.Transform(hold.LandPalmAt, handUndo);
                    hold.LandPalm = SafeNormal(Vector3.TransformNormal(hold.LandPalm, handUndo), hold.LandPalm);
                }
                fingerWay = SafeNormal(Vector3.TransformNormal(fingerWay, handUndo), fingerWay);
                if(fingering) {
                    fingerMiddleAt = Vector3.Transform(fingerMiddleAt, handUndo);
                    fingerLastAt = Vector3.Transform(fingerLastAt, handUndo);
                    fingerTipAt = Vector3.Transform(fingerTipAt, handUndo);
                    fingerIndexBeside = Vector3.TransformNormal(fingerIndexBeside, handUndo);
                }
            }
            hold.OwnPalmAt = palmTarget;
            float distance = 0, reach = 0;
            Vector3 newElbow = default, reached = default;
            Phase(ref phase, "set: 4 shoulder, elbow");
            // the shoulder helps a little: the collarbone turns toward where the hand is going (forward / in when
            // reaching across, down when reaching down...) - then the arm does the rest
            var collar = BoneIndex(body, pose, $"j_sako_{s}");
            if(collar >= 0 && config.ShoulderHelp > 0 && Read(pose, collar, out var collarAt, out _) && Read(pose, upper, out var shoulderAt, out _)) {
                // (down only a little: a collarbone hardly drops - reaching low, the arm does that, not the shoulder)
                var shoulderNowWay = SafeNormal(shoulderAt - collarAt, Vector3.UnitX);
                var shoulderGoWay = SafeNormal(palmTarget - collarAt, shoulderNowWay);
                if(shoulderGoWay.Y < shoulderNowWay.Y)
                    shoulderGoWay = SafeNormal(new Vector3(shoulderGoWay.X, shoulderNowWay.Y + (shoulderGoWay.Y - shoulderNowWay.Y) * ShoulderDrop, shoulderGoWay.Z), shoulderGoWay);
                var shoulderFull = FromTo(shoulderNowWay, shoulderGoWay);
                var shoulderWanted = Quaternion.Slerp(Quaternion.Identity, shoulderFull, config.ShoulderHelp);
                var shoulderAngle = 2 * MathF.Acos(Math.Clamp(MathF.Abs(shoulderWanted.W), 0, 1));
                if(shoulderAngle > MaxShoulderTurn) shoulderWanted = Quaternion.Slerp(Quaternion.Identity, shoulderWanted, MaxShoulderTurn / shoulderAngle);
                // over to your other side: the shoulder comes round in front of you with it, the further the more (ShoulderAcross) -
                // turned at the hand itself it went back as often as forward, and the arm to your other arm through your chest
                if(hold.Actor == actor && Read(pose, BoneIndex(body, pose, $"j_ude_a_{SideName[1 - side]}"), out var shoulderOther, out _)) {
                    var shoulderOut = SafeNormal(shoulderAt - shoulderOther - bodyUp * Vector3.Dot(shoulderAt - shoulderOther, bodyUp), shoulderNowWay);
                    var shoulderPast = Vector3.Dot((shoulderAt + shoulderOther) / 2 - palmTarget, shoulderOut) / MathF.Max(Vector3.Distance(shoulderAt, shoulderOther), 1e-3f);
                    var shoulderAcross = Math.Clamp((shoulderPast + 0.15f) / 0.6f, 0f, 1f);
                    var shoulderFront = Vector3.Cross(side == 0 ? shoulderOut : -shoulderOut, bodyUp);
                    if(shoulderAcross > 0) shoulderWanted = Quaternion.Slerp(shoulderWanted, Quaternion.CreateFromAxisAngle(SafeNormal(Vector3.Cross(shoulderOut, shoulderFront), bodyUp), ShoulderAcross * shoulderAcross), shoulderAcross);
                }
                // reaching up: the shoulder rises with the arm - as a real one does (the shoulder blade turning up), and the
                // game's own arms (the collarbone up to 47 degrees): nothing below about chest height, then a third of
                // the arm's rise past that, 40 degrees at most with the arm straight up
                var armWay = SafeNormal(palmTarget - shoulderAt, -bodyUp);
                var armRaised = MathF.Acos(Math.Clamp(Vector3.Dot(armWay, -bodyUp), -1f, 1f));   // (0: hanging down, 90: out level, 180: straight up)
                var rise = Math.Clamp((armRaised - ShoulderRiseFrom) / 3f, 0f, ShoulderRiseMost);
                var riseAxis = Vector3.Cross(shoulderNowWay, bodyUp);
                if(rise > 0.001f && riseAxis.LengthSquared() > 1e-6f)
                    shoulderWanted = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(riseAxis), rise) * shoulderWanted);
                // (your own body, not off yet: at once - the elbow's picked for where the shoulder ends up)
                hold.Shoulder = hold.Actor == actor && hold.Waiting && touch ? shoulderWanted
                    : Quaternion.Normalize(Quaternion.Slerp(hold.Shoulder, shoulderWanted, 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * config.ElbowEase)));
                hold.ShoulderLeft = Quaternion.Normalize(shoulderWanted * Quaternion.Inverse(hold.Shoulder));
                RotateSubtree(body, pose, collar, collarAt, hold.Shoulder, touched);
            } else hold.ShoulderLeft = Quaternion.Identity;
            // (only the elbow's way round the body reads the torso: with that off - the default - it isn't made, but its
            // skin bones are still read here, as making it did - see ReadTorsoBones96)
            var torsoOn = config.SnapToSkin && (config.AvoidBody ? BuildTorso(actor) : ReadTorsoBones96(actor));
            // (someone else held - a hug, a hand on their back: their body too, for your arm to go round)
            // (the penis grip made for the arm: theirs too - reaching round from beside / behind them, the arm went
            // through their hip)
            // (fingering someone: round them too)
            var gripRound = (grip && AdaptiveGrip(hold) || fingering) && hold.Actor != actor;
            if(torsoOn && hold.Actor != actor && def.Kind != ZoneKind.Hand && (!grip || gripRound)) {
                if(config.AvoidBody) AddTorsoOf(hold.Actor, rootAt, rootTurn, rootScale);
                else ReadTorsoBonesOf(hold.Actor);
            }
            // holding hands: the elbow back and a little out, like an arm hanging relaxed (not wherever the walk / idle
            // animation had it - near straight, that can be forward, and the arm looks broken)
            if(def.Kind == ZoneKind.Hand && hold.MeetElbow is { } posedElbow) elbowWay = posedElbow;
            else if(def.Kind == ZoneKind.Hand) elbowWay = (side == 0 ? Vector3.UnitX : -Vector3.UnitX) * 0.35f - Vector3.UnitZ - Vector3.UnitY * 0.25f;
            // steady elbows: how your upper body is turned from its rest (the animation's lean / twist) - the elbow's way
            // is kept against that, so it goes with you as you lean, but an emote's arm swing doesn't drag it about
            var chestTurn = Quaternion.Identity;
            var chestBone = BoneIndex(body, pose, "j_sebo_c");
            // (a hand on your own body: always steady - its elbow where it was, turned with your chest. Taken from the
            // animation's elbow each frame it swayed back and forth with the idle's breathing, the hand not moving at all)
            var steadyOn = config.SteadyElbows || (hold.Actor == actor && handDemoSteadyOwn);
            if(steadyOn && chestBone >= 0 && Read(pose, chestBone, out _, out var chestNow) && ReferenceModelTurn(pose, chestBone, out var chestRest))
                chestTurn = Quaternion.Normalize(chestNow * Quaternion.Inverse(chestRest));
            var lastPole = steadyOn && hold.ChestPole != Vector3.Zero ? Vector3.Transform(hold.ChestPole, chestTurn) : hold.Pole;
            // (on your own body: the elbow's way where it was, not the animation's elbow - once it has one)
            var ownSteady = steadyOn && hold.Actor == actor && def.Kind != ZoneKind.Hand && !hold.Slap && lastPole != Vector3.Zero;
            // natural arms (the penis grip, fingering, an ear / the tail / a lock of hair - NaturalArm.cs): the hand's turn
            // wanted, whatever the forearm does, and where the palm sits on the hand - the wrist's spot from the start
            // (fingering: the middle knuckle, not the palm)
            // (a lock held in front of you: the palm toward it took a wrist bent right back and the forearm rolled half round -
            // held at the forearm's limit on the wrong side of that, the palm went to the chest. Here the elbow swings out to
            // where the wrist can do it)
            var natural = grip || fingering || looseGrip ? NaturalArmRest(body, pose, side, upper, fore, hand) : null;
            var handGoal = Quaternion.Identity;
            Quaternion? looseFlipGoal = null;   // (...the hand with its fingers round it the other way)
            var palmOnHand = Vector3.Zero;
            if(natural != null) {
                ResetToReference(body, pose, hand, touched);
                if(PalmNormal(body, pose, side, out var restNormal, out var restFingers, out var restPalm) && Read(pose, hand, out var restWrist, out var restHand)) {
                    handGoal = Quaternion.Normalize(TurnFrame(restFingers, restNormal, fingerWay, palmFace) * restHand);
                    if(looseGrip) looseFlipGoal = Quaternion.Normalize(TurnFrame(restFingers, restNormal, -fingerWay, palmFace) * restHand);
                    palmOnHand = Vector3.Transform(fingering ? restFingers : restPalm - restWrist, Quaternion.Inverse(restHand));
                } else natural = null;
            }
            // any other hold: the same - the hand's turn as it'll end up, and where the palm sits on it, so the first round
            // already aims the wrist where the palm lands on the spot (aimed at the spot itself, the elbow's way was chosen
            // for a wrist a hand's length off)
            // (the turn as it was posed last frame where there is one: the wrist's limits held it back from the whole turn, and
            // aimed for the whole turn the first round's arm was off from the last's - the shoulder's range misjudged by 3-5 deg)
            var priorFrame = preview ? 0 : renderFrame - 1;
            if(hold.TargetFrame < priorFrame) {
                hold.HasElbowSwing = hold.HasHandInChest = false;
                hold.ShoulderBias = 0;
            }
            // (only the holds whose elbow is swung below - a grip, holding hands: as before)
            // (a hand on its own body: the kept swing whatever the switch says - its way round you, its rest spots and its
            // fingers' pick are all built on it)
            var plainSwing = PlainSwing96 || hold.Actor == actor;
            var plainOffset = false;
            if(plainSwing && natural == null && !fingering && !grip && def.Kind != ZoneKind.Hand) {
                ResetToReference(body, pose, hand, touched);
                if(PalmNormal(body, pose, side, out var plainNormal, out var plainFingers, out _) && Read(pose, hand, out var plainWrist, out var plainHand)) {
                    handGoal = hold.HasHandInChest ? Quaternion.Normalize(chestTurn * hold.HandInChest)
                        : Quaternion.Normalize(TurnFrame(plainFingers, plainNormal, fingerWay, palmFace) * plainHand);
                    (hold.PlainFingers, hold.PlainNormal, hold.PlainPalm) = (plainFingers, plainNormal, PalmCentre(body, pose, side, plainWrist) - plainWrist);
                    palmOnHand = Vector3.Transform(hold.PlainPalm, Quaternion.Inverse(plainHand));
                    plainOffset = true;
                }
            }
            if(!plainOffset) hold.HasHandInChest = false;
            // (not posed so this frame - the setting off, not a grip, no arm to pose - or not posed last frame (a pair too far
            // off to pose, a hold parked for GPose): started fresh)
            if(natural == null || hold.TargetFrame < priorFrame) {
                hold.HasArmSwing = hold.HasNaturalTwist = false;
                hold.ArmGoal = hold.NaturalRoll = null;
                hold.ArmWay = 0;
                hold.NaturalAngles = null;
                hold.GripTopRoom = GripTopStart;
            }
            Phase(ref phase, "set: 5 arm solve");
            var probePoles = preview ? null : ArmPolesNow(side);   // (debug logging on: the elbow's way step by step - ArmJitter.cs)
            // a few rounds: bend the arm so the palm (not the wrist) lands on the spot, with the hand posed as it'll end up
            for(var round = 0; round < 3; round++) {
                Read(pose, upper, out shoulder, out _);
                Read(pose, fore, out var elbow, out _);
                Read(pose, hand, out var wrist, out _);
                // (fingering: the middle knuckle is what's put on the spot - the hand turned as far as the wrist goes, the
                // fingers then still start on the way in)
                var palmNow = round > 0 ? (fingering && Read(pose, BoneIndex(body, pose, $"j_naka_a_{s}"), out var knuckleNow, out _) ? knuckleNow : PalmCentre(body, pose, side, wrist))
                    : natural != null || plainOffset ? wrist + Vector3.Transform(palmOnHand, handGoal) : wrist;
                var wristTarget = palmTarget - (palmNow - wrist);
                float upperLength = Vector3.Distance(shoulder, elbow), foreLength = Vector3.Distance(elbow, wrist);
                var toTarget = wristTarget - shoulder;
                distance = toTarget.Length();
                reach = upperLength + foreLength;
                var dir = SafeNormal(toTarget, -Vector3.UnitY);
                if(!ArmRange(upperLength, foreLength, 0.999f, out var armNear, out var armFar)) break;   // (an arm read wrong - mid-redraw: left as the game has it)
                var d = Math.Clamp(distance, armNear, armFar);
                // keep the elbow on the side it bends now, a bit lower (steady, on your own body: where it was)
                Vector3 pole;
                if(ownSteady) pole = SafeNormal(lastPole - dir * Vector3.Dot(lastPole, dir), SafeNormal(Vector3.Cross(dir, Vector3.UnitX), -bodyUp));
                else {
                    pole = elbow - shoulder;
                    pole -= dir * Vector3.Dot(pole, dir);
                    pole -= bodyUp * config.ElbowDrop * MathF.Max(pole.Length(), 0.05f);
                    pole -= dir * Vector3.Dot(pole, dir);
                    pole = SafeNormal(pole, SafeNormal(Vector3.Cross(dir, Vector3.UnitX), -bodyUp));
                }
                // the example pose's elbow, where there is one
                if(elbowWay is { } way) pole = SafeNormal(way - dir * Vector3.Dot(way, dir), pole);
                if(round == 0 && probePoles != null) probePoles[0] = pole;
                // the example poses' elbows (ArmPoses.cs): a hand on someone else (hugging them, round their back, their
                // breasts from behind...) or reaching across yourself to your other side - the elbow out round the body
                // as posed there, by how near an example the reach is; your own same-side grips keep theirs (above)
                var acrossAt = InBodyFrame(wristTarget).X;
                var crossing = hold.Actor == actor && (side == 0 ? acrossAt < -0.02f : acrossAt > 0.02f);
                var byExamples = !grip && !looseGrip && !fingering && def.Kind != ZoneKind.Hand && (hold.Actor != actor || crossing);
                if(round == 0 && byExamples) {
                    var examplePole = Vector3.Transform(ArmExamplePole(OffBody(wristTarget - shoulder), side, hold.Actor == actor, out var sure), handsBodyTurn);
                    if(sure > 0 && examplePole != Vector3.Zero)
                        pole = SafeNormal(Vector3.Lerp(pole, SafeNormal(examplePole - dir * Vector3.Dot(examplePole, dir), pole), sure), pole);
                    if(probePoles != null) probePoles[1] = pole;
                }
                // the penis grip (and fingering): the elbow out to the side, a bit down and back (steady - not wherever the
                // animation had it)
                if(grip || fingering) {
                    var outSide = side == 0 ? Vector3.UnitX : -Vector3.UnitX;
                    var steady = Vector3.Transform(outSide * config.ElbowOut - Vector3.UnitY * config.ElbowDown - Vector3.UnitZ * config.ElbowBack, chestTurn);
                    pole = SafeNormal(steady - dir * Vector3.Dot(steady, dir), pole);
                    if(config.ElbowTurn != 0)
                        pole = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, config.ElbowTurn * MathF.PI / 180 * (side == 0 ? 1 : -1)));
                }
                // (your own back - the hand round behind your waist, on its own side: the elbow out and back, more the further
                // behind. Neither the example poses nor the way round the body took it there: it stayed out at the side and
                // the wrist bent sharply to get the hand round)
                if(round == 0 && hold.Actor == actor && !grip && !fingering && natural == null && def.Kind != ZoneKind.Hand) {
                    var inChest = Vector3.Transform(wristTarget - shoulder, Quaternion.Inverse(chestTurn));
                    var behind = SmoothStep(Math.Clamp((-inChest.Z - 0.03f) / 0.12f, 0f, 1f));
                    if(behind > 0f) {
                        var outSideBack = side == 0 ? Vector3.UnitX : -Vector3.UnitX;
                        var rear = Vector3.Transform(outSideBack * 0.75f - Vector3.UnitZ * 1f - Vector3.UnitY * 0.15f, chestTurn);
                        rear = SafeNormal(rear - dir * Vector3.Dot(rear, dir), pole);
                        pole = SafeNormal(Vector3.Lerp(pole, rear, behind * 0.85f), pole);
                    }
                }
                if(tune != null && tune[8] != 0) pole = Vector3.Transform(pole, Quaternion.CreateFromAxisAngle(dir, tune[8] * MathF.PI / 180 * mirrorSide));
                if(round == 0 && probePoles != null && (grip || fingering || tune != null)) probePoles[2] = pole;
                // round your body, not through it (your torso's skin)
                if(round == 0 && torsoOn && config.AvoidBody && (grip || fingering)) {
                    pole = ClearPole(shoulder, shoulder + dir * d, upperLength, foreLength, dir, d, pole, lastPole, wide: gripRound);
                    if(probePoles != null) probePoles[3] = pole;
                }
                // the palm has to face the skin: with the elbow where it is, the forearm may come at the spot so that the
                // wrist would have to bend right back (the top of a breast from an elbow down at the waist: the forearm
                // points up, the palm has to face down) - past what a wrist does, the hand stops short, turned wrong. So
                // the elbow goes where the forearm can lie along the palm instead (out / up), as little moved as will do
                // (an ear / the tail / a lock of hair: as before - their natural arm swings it on from there)
                if(round == 0 && (natural != null || !plainSwing) && !grip && !fingering && def.Kind != ZoneKind.Hand) {
                    pole = Vector3.Transform(PalmFriendlyPole(InBodyFrame(shoulder), OffBody(dir), d, upperLength, foreLength, InBodyFrame(wristTarget), OffBody(palmFace), OffBody(pole)), handsBodyTurn);
                    if(probePoles != null) probePoles[4] = pole;
                }
                // (the kept swing off: as it was before it - out of both bodies, yours and theirs: an arm round someone, not
                // through them, and across yourself, over your chest, not into it)
                if(!plainSwing && round == 0 && torsoOn && config.AvoidBody && byExamples)
                    pole = ClearPole(shoulder, shoulder + dir * d, upperLength, foreLength, dir, d, pole, lastPole, wide: true);
                // the rest (a hand on the skin, breasts, butt): the elbow swung so the wrist can turn the hand onto the spot,
                // and out of both bodies - yours and theirs: an arm round someone, not through them, and across yourself, over
                // your chest, not into it. Kept from frame to frame, never hopping (ElbowSwing.cs)
                var swingKept = plainSwing && round == 0 && natural == null && !grip && !fingering && def.Kind != ZoneKind.Hand;
                if(swingKept) {
                    pole = ElbowSwingFor96(hold, actor, body, pose, side, upper, fore, shoulder, dir, d, upperLength, foreLength, wristTarget, fingerWay, palmFace, pole,
                        lastPole, chestTurn, torsoOn && config.AvoidBody, rootAt, rootTurn, rootScale, dt);
                    if(probePoles != null) probePoles[5] = pole;
                } else if(round == 0) {
                    // (not swung here this frame - a grip, fingering: started afresh when it is again, from where its elbow is then)
                    hold.HasElbowSwing = false;
                    hold.ShoulderBias = 0;
                }
                // eased between frames, so the elbow never flips over (the swing above is already: eased again, the elbow lagged
                // where it was put, and the shoulder's range came out off from its estimate)
                if(round == 0) {
                    if(lastPole != Vector3.Zero && !swingKept) pole = SafeNormal(Vector3.Lerp(lastPole, pole, 1 - MathF.Exp(-Math.Clamp(dt, 0, 0.1f) * config.ElbowEase)), pole);
                    if(probePoles != null) probePoles[6] = pole;
                    hold.Pole = pole;
                    hold.ChestPole = Vector3.Transform(pole, Quaternion.Inverse(chestTurn));
                } else pole = hold.Pole;
                pole = SafeNormal(pole - dir * Vector3.Dot(pole, dir), pole);
                // natural arms: the elbow swung round from there, so the wrist can take the hand's turn (searched once a frame)
                if(natural != null) {
                    // (an ear / the tail / a lock of hair: which way round it the fingers go - whichever leaves the arm less
                    // outside its ranges, each with the elbow wherever suits it. On a hold's first frame; after, only while
                    // the arm's well outside them (twice a second at most), and only to a way clearly better - not to and fro)
                    if(round == 0 && looseFlipGoal is { } flipGoal && (!handsCheapNow || !hold.HasArmSwing) &&
                       (!hold.HasArmSwing || (hold.ArmBad > 10 && (DateTime.UtcNow - hold.LooseWeighedAt).TotalSeconds > 0.5))) {
                        hold.LooseWeighedAt = DateTime.UtcNow;
                        // (turned the other way round it, the hand puts its wrist somewhere else: the arm reaches for that)
                        var flipToWrist = palmTarget - Vector3.Transform(palmOnHand, flipGoal) - shoulder;
                        var flipDir = SafeNormal(flipToWrist, -Vector3.UnitY);
                        var flipD = Math.Clamp(flipToWrist.Length(), armNear, armFar);
                        var keepBad = ArmBadFor(pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal);
                        var flipBad = ArmBadFor(pose, side, natural, flipDir, flipD, upperLength, foreLength, pole, flipGoal);
                        // (only the hold's very first weighing takes the better by a hair: after a gap in the posing - its elbow
                        // and turn forgotten, nothing blending a turn-over - a near tie turned the palm right round in a frame)
                        var first = !hold.LooseWeighed;
                        hold.LooseWeighed = true;
                        if(flipBad + (first ? 0.5f : 10) < keepBad) {
                            hold.LooseFingers = -hold.LooseFingers;
                            fingerWay = -fingerWay;
                            hold.SmoothFingers = -hold.SmoothFingers;   // (eased on from the other way: not through nothing)
                            handGoal = flipGoal;
                            dir = flipDir;
                            d = flipD;
                            (keepBad, flipBad) = (flipBad, keepBad);
                            // (the hand's twist taken afresh; the elbow crosses over at its own pace (NaturalArm.Follow) and the
                            // hand's turn-over is blended - NaturalRoll / NaturalAngles kept)
                            hold.HasNaturalTwist = false;
                            hold.ArmGoal = null;
                            hold.ArmWay = 0;
                        }
                        hold.LooseKeepBad = keepBad;
                        hold.LooseFlipBad = flipBad;
                    }
                    // (a pair's arm some way off: no search - but a hold's first one always, its elbow not left at no swing)
                    if(round == 0 && (!handsCheapNow || !hold.HasArmSwing)) PickArmSwing(pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal, hold, dt, local);
                    pole = NaturalArm.Swung(pole, dir, hold.ArmSwing);
                    if(round == 0 && probePoles != null) probePoles[7] = pole;
                }
                // (swung round by its owner: last, on top of wherever it goes by itself - nothing above works against it)
                pole = ElbowTwisted(pole, dir, hold.ElbowTwist, side);
                var cos = Math.Clamp((upperLength * upperLength + d * d - foreLength * foreLength) / (2 * upperLength * d), -1, 1);
                newElbow = shoulder + dir * upperLength * cos + pole * upperLength * MathF.Sqrt(1 - cos * cos);
                reached = shoulder + dir * d;
                if(natural != null) {
                    if(!PoseNaturalArm(body, pose, side, natural, dir, d, upperLength, foreLength, pole, handGoal, hold, round == 2, dt, touched)) break;
                    continue;
                }
                RotateSubtree(body, pose, upper, shoulder, FromTo(elbow - shoulder, newElbow - shoulder), touched);
                // the upper arm rolled round its length so the elbow's inside faces where the forearm goes (a real
                // elbow only bends one way) - aiming alone would leave the animation's twist, bending it sideways
                AlignElbow(body, pose, upper, fore, shoulder, newElbow, reached, touched);
                Read(pose, fore, out var elbowNow, out _);
                Read(pose, hand, out var wristNow, out _);
                RotateSubtree(body, pose, fore, elbowNow, FromTo(wristNow - elbowNow, reached - elbowNow), touched);
                // the hand and fingers: the skeleton's rest pose (none of the animation's), then turned to face the part
                ResetToReference(body, pose, hand, touched);
                if(!PalmNormal(body, pose, side, out var normal, out var fingers, out _)) break;
                // one turn taking the hand's palm and fingers both where they go at once (two separate turns - the
                // palm first - flipped about when the palm had to turn right round: a hand that twitched)
                var turnHand = TurnFrame(fingers, normal, fingerWay, palmFace);
                Read(pose, hand, out wristNow, out _);
                // (the rounds before: the hand turned as far as the last round's arm will turn it - the wrist's limits too - so
                // where its palm lands is measured right; turned all the way, then held back at the last, the palm ended off the
                // spot and the elbow chased it)
                if(round < 2) { RotateSubtree(body, pose, hand, wristNow, LimitedHandTurn(elbowNow, wristNow, turnHand, hold), touched); continue; }
                // the last round: like a real arm - the hand's roll comes mostly from the forearm turning (shared out
                // along it: the forearm, its wrist helper, the hand), the wrist itself only bends so far; past what an
                // arm can do the hand stops short instead of snapping round
                WristLimited(body, pose, side, fore, hand, elbowNow, wristNow, turnHand, touched, hold);
                ElbowHelperFollow(body, pose, side, upper, fore, hand, touched);
            }
            // (the skin round the shoulder goes with the upper arm as the game's own does - ArmHelperBones.cs)
            ShoulderHelperFollow(body, pose, side, upper, touched);
            Phase(ref phase, "set: 6 fingers, after");
            if(!preview) hold.Joints = ArmJointsOf(pose, upper, fore, hand, chestTurn);
            // the fingers curl toward the palm side; the thumb comes round a little less
            if(PalmNormal(body, pose, side, out var palmFacing, out _, out var palmAt)) {
                hold.IntendedPalm = ToWorld(palmAt);
                hold.TargetWorld = ToWorld(palmTarget);
                hold.TargetFrame = renderFrame;
                wrapHold = hold;
                // the shaft: the hand's shape for its thickness (Grip hand logic), then each finger and the thumb onto it. The
                // preview: settled at once (its grip isn't kept from one look to the next)
                if(grip && TableGrip(actor, body, pose, side, touched, 2f * tubeRadius, false, preview ? 0f : dt)) {
                    if((tubeOn || contactOn) && config.WrapFingers && !handsCheapNow) using(Time("hands: fingers wrap")) WrapFingers96(body, pose, side, touched, hold);
                } else if(grip || looseGrip) GripFingersPose(body, pose, side, touched, 0);
                else if(fingering) {
                    FingeringHand(body, pose, side, fingerMiddleAt, fingerLastAt, fingerTipAt, fingerIndexBeside,
                        FingerKnuckleBend * MathF.PI / 180, FingerMiddleBend * MathF.PI / 180, FingerLastBend * MathF.PI / 180, touched);
                    // (where the hand is against her hips now: whatever moves her - or you - later this frame (a bob, a
                    // lean, a crouch), the hand's put back there after it: FingerFollow)
                    if(herPose != null && Read(pose, BoneIndex(body, pose, $"j_te_{s}"), out var wristPosed, out var handPosed) && Root(hold.Actor, out var hipsRootAt, out var hipsRootTurn, out var hipsRootScale) &&
                       Read(herPose, BoneIndex(HandBody(hold.Actor), herPose, "j_kosi"), out var hipsModel, out var hipsModelTurn)) {
                        var hipsBack = Quaternion.Inverse(Quaternion.Normalize(hipsRootTurn * hipsModelTurn));
                        hold.FollowLocal = Vector3.Transform(ToWorld(wristPosed) - (hipsRootAt + Vector3.Transform(hipsModel * hipsRootScale, hipsRootTurn)), hipsBack);
                        hold.FollowRel = Quaternion.Normalize(hipsBack * Quaternion.Normalize(rootTurn * handPosed));
                        hold.FollowFrame = renderFrame;
                    }
                    // the middle fingertip as posed (and drawn): on her or not - her opening and the strokes go by it, not by
                    // where it was wanted (out of reach - the arm straight - it isn't on her: nothing happens)
                    if(FingerTip(body, pose, side, out var tipNow)) {
                        var tipDrawn = Vector3.Transform(tipNow, handDelta);
                        hold.FingerDepth = fingerDepth;
                        hold.FingerOff = Vector3.Distance(tipDrawn, fingerTipWanted) * rootScale.Y;
                        // (still reaching in, or off for now: what's drawn is blended back toward the arm as it was - not there yet)
                        hold.FingerIn = !hold.Away && hold.Weight >= 0.9f && hold.FingerOff <= FingerInWithin;
                        hold.FingerInFrame = renderFrame;
                        if(hold.FingerIn) hold.FingerInAt = clock.Elapsed.TotalSeconds;
                    }
                }
                else if(hold.Pat) ExactHand(body, pose, side, side == 0 ? PatShapeLeft : PatShapeRight, touched);   // (tapping: the example's flat hand)
                else if(def.Kind == ZoneKind.Hand) ExactHand(body, pose, side, hold.MeetShape ?? HoldShape(hold.MeetLead, side), touched);
                else if(def.Kind == ZoneKind.Skin) {
                    // resting on the skin: the area's hand shape (else the open hand), then each finger (and the thumb)
                    // curls until it lies on it
                    // (the forearm's way as posed now - the hand demo's straight wrist goes by it next frame)
                    if(Read(pose, fore, out var foreAt, out _) && Read(pose, hand, out var handAt, out _)) hold.ForeWay = SafeNormal(handAt - foreAt, hold.ForeWay);
                    if(surfaceOn && hold.Actor == actor) { if(EasedShape(body, pose, side, hold, handDemoShapes && hold.Shape is { } next ? (side == 0 ? next.Left : next.Right) : null, lastDt) is { } eased) ExactHand(body, pose, side, eased, touched); }
                    else if(handDemoShapes && hold.Shape is { } shape) ExactHand(body, pose, side, side == 0 ? shape.Left : shape.Right, touched);
                    if(contactOn && config.WrapFingers && !handsCheapNow) using(Time("hands: fingers wrap")) WrapFingers96(body, pose, side, touched, hold);
                }
                else if(partGrip != null && PartShapeFor(def.Kind, hold.Actor != actor, hold.Actor != actor ? ApproachOf(actor, hold.Actor) : 0,
                            hold.Actor == actor && (def.Bone.EndsWith("_r", StringComparison.Ordinal) ? side == 0 : def.Bone.EndsWith("_l", StringComparison.Ordinal) && side == 1)) is { } partShape) {
                    // someone else's breasts / butt, or across yourself: the fitted hand (fingers and thumb on the skin),
                    // then curled onto it as it is now
                    ExactHand(body, pose, side, side == 0 ? partShape.Left : partShape.Right, touched);
                    if(contactOn && config.WrapFingers && !handsCheapNow) using(Time("hands: fingers wrap")) WrapFingers96(body, pose, side, touched, hold);
                }
                else if(partGrip != null) {
                    PoseFingers96(body, pose, side, touched, 0, partGrip.Joints);
                    if(tune != null) {
                        // touching the skin decides the fingers' curl then (extra curl would push them in)
                        if(!contactOn) foreach(var finger in Fingers)
                            Curl(body, pose, new[] { $"j_{finger}_a_{s}", $"j_{finger}_b_{s}", $"iv_{finger}_c_{s}" }, palmFacing, tune[6], touched);
                        Curl(body, pose, new[] { $"j_oya_a_{s}", $"j_oya_b_{s}" }, palmFacing, tune[7], touched);
                    }
                }
                else {
                    foreach(var finger in Fingers)
                        Curl(body, pose, new[] { $"j_{finger}_a_{s}", $"j_{finger}_b_{s}", $"iv_{finger}_c_{s}" }, palmFacing, config.FingerCurl, touched);
                    Curl(body, pose, new[] { $"j_oya_a_{s}", $"j_oya_b_{s}" }, palmFacing, config.ThumbCurl, touched);
                }
                // out of your arm's reach (they walked off): let go for now - the part springs back - and take hold again
                // once they're back in reach (a bit inside it: no flickering at the edge)
                // (and someone else round behind you - you turned away: the same)
                if(!preview && !hold.Test && !hold.Slap && reach > 0) {
                    var turnedAway = 0f;
                    var kissing = kissWeight.TryGetValue(actor, out var kissW) && kissW > 0.01f;
                    // (how far past what a shoulder does this reach takes it - let go of past it, taken again only well
                    // inside it: no flickering at the edge. Not holding hands - that's its own - nor leaning into a kiss)
                    var shoulderOver = def.Kind == ZoneKind.Hand || kissing ? 0f : JointOver(body, pose, "j_ude_a_" + s, JointLimitRoom);
                    var shoulderBack = def.Kind == ZoneKind.Hand || kissing ? 0f : JointOver(body, pose, "j_ude_a_" + s, JointLimitRoom - 10f);
                    // (a plain hold's elbow swing: how far its estimate of the shoulder's range is off, learnt - ElbowSwing.cs)
                    if(!hold.Away && hold.ElbowTwist == 0) ShoulderSeen(hold, JointOver(body, pose, "j_ude_a_" + s, 0));
                    if(hold.Actor != actor && def.Kind != ZoneKind.Hand) {
                        // (from your chest, against the way your chest faces as animated - not the model's +Z: sat on a
                        // chair the body's turned round from that, and everyone in front of you read as behind)
                        var from = Vector3.Zero;
                        var ahead = new Vector2(0, 1);
                        var chestIx = BoneIndex(body, pose, "j_sebo_c");
                        if(chestIx >= 0 && Read(pose, chestIx, out var chestAt, out var chestTurnNow)) {
                            var f = Vector3.Transform(Vector3.UnitZ, Quaternion.Normalize(chestTurnNow * Quaternion.Inverse(RestTurn(pose, chestIx))));
                            if(f.X * f.X + f.Z * f.Z > 0.05f) ahead = Vector2.Normalize(new Vector2(f.X, f.Z));
                            from = chestAt;
                        }
                        var to = palmTarget - from;
                        // (someone's tail: to their hips, not the grip spot - let go, the tail springs back; taken again, it's
                        // pulled to the hand: the spot moved each time, and the hand let go and took it again every second)
                        // (only while they're still there: reading a gone character's skeletons crashed the game)
                        if(def.Kind == ZoneKind.Tail && ObjectAlive(hold.Actor) && Root(hold.Actor, out var tailOwnerAt, out var tailOwnerTurn, out var tailOwnerScale)) {
                            var hipsWorld = tailOwnerAt;
                            if(ModelPoint(hold.Actor, HandBody(hold.Actor), "j_kosi", out var tailHips)) hipsWorld += Vector3.Transform(tailHips * tailOwnerScale, tailOwnerTurn);
                            to = Vector3.Transform(hipsWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale - from;
                        }
                        var flat = new Vector2(to.X, to.Z);
                        if(flat.LengthSquared() > 1e-6f) turnedAway = MathF.Acos(Math.Clamp(Vector2.Dot(Vector2.Normalize(flat), ahead), -1, 1)) * 180 / MathF.PI;
                        // (someone's tail: behind you is where it's held, turned round to pull them along by it - LeadWalk.cs
                        // keeps them close enough for the distance. Only on that hand's own side of you (or about the middle),
                        // never across your back - or while you're pulling them by it)
                        if(def.Kind == ZoneKind.Tail) {
                            var lateral = Vector2.Dot(flat, new Vector2(ahead.Y, -ahead.X));   // (+: your left)
                            // (let go: taken again only once they're well over on that hand's side - not right at the edge)
                            var acrossMost = TailAcrossYou - (hold.Away ? TailAcrossBack : 0f);
                            if((side == 0 ? lateral > -acrossMost : lateral < acrossMost) || (local && tailLedNow.Contains(hold.Actor))) turnedAway = 0;
                        }
                    }
                    // (in your chest's own frame, not flat on the model's ground: sat on a chair the body's turned round from
                    // that; lying on your back the chest faces up, and everyone beside you read as behind. Not a tail: that's
                    // against their hips, above)
                    if(hold.Actor != actor && def.Kind != ZoneKind.Hand && def.Kind != ZoneKind.Tail) turnedAway = ArmTurnedAway(body, pose, side, palmTarget);
                    if(def.Kind == ZoneKind.Hand && hold.MeetOnBody) turnedAway = 0;
                    // (crouched or knelt to it - KissLegs.cs: the body's been turned and bowed to the spot, its chest faces the floor;
                    // which way that points says nothing of whether they're turned away)
                    if(kissStances.TryGetValue(actor, out var crouched) && crouched.W > 0.05f) turnedAway = 0;   // (an arm round them: behind them is where it goes)
                    // (an ear / the tail / a lock of hair: never for the shoulder's range either, let go or taken again - the
                    // elbow swings round to whichever side of it the hand can take it from, often the shoulder's edge, and it
                    // bends to meet the hand: only the distance (and turning away) lets go)
                    // (your own body - your head, your back: never for the shoulder's range either. It's always there to reach;
                    // at the range's edge the hand came off, dropped to your side and went back up, over and over)
                    // (an elbow swung round by its owner: theirs to put there, the hand stays)
                    var noShoulder = hold.Actor == actor || hold.ElbowTwist != 0 || def.Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair;
                    if(!hold.Away) {
                        // (and you on a mount: someone else's let go of while you ride - they're on the seat behind
                        // you, or gone till you get off)
                        // (both their hands: they come round to face you - out of reach for a moment meanwhile)
                        var letGo = def.Kind == ZoneKind.Hand && FacingPair(actor, hold.Actor) ? 0.8f : config.LetGoPast / 100f;
                        // (leaning in to a kiss: the lean comes after this in the frame - what's too far from the shoulder
                        // standing up is in reach once leant; the kiss puts the hand on it)
                        // (fingering yourself: never let go for the shoulder's range - only for the distance; reaching down
                        // to yourself it's at its edge, and the hand came off and back every second or two)
                        var shoulderOff = shoulderOver > 0f && !noShoulder;
                        var tooFar = distance > reach * (1 + letGo) && !kissing;
                        var riding = local && hold.Actor != actor && SelfRiding();
                        var off = tooFar || turnedAway > config.FaceAwayAngle || shoulderOff || riding;
                        // (on the way down to it - the legs are still taking the body there: not let go of meanwhile)
                        if(crouched != null && crouched.KissedFrame == renderFrame && crouched.To.Ok && crouched.To.Miss < 0.05f && turnedAway <= config.FaceAwayAngle) off = false;
                        hold.FarFor = off ? hold.FarFor + Math.Clamp(dt, 0, 0.1f) : 0;
                        if(hold.FarFor > 0.3f) {
                            hold.Away = true;
                            hold.AwayWhy = FormattableString.Invariant($"{(tooFar ? $"too far ({distance:0.00} of {reach * (1 + letGo):0.00}) " : "")}{(turnedAway > config.FaceAwayAngle ? $"turned away {turnedAway:0}° " : "")}{(shoulderOff ? $"shoulder {shoulderOver:0}° past " : "")}{(riding ? "riding " : "")}").TrimEnd();
                            if(!hold.Finger) LetPartGoForNow(hold);   // (fingering: no part pulled to let go of)
                            if(local) Log.Warning(FormattableString.Invariant($"[hands] let go for now (side {side}): distance {distance:0.000} reach {reach:0.000} (past by {letGo:0.00}), turned away {turnedAway:0}° (most {config.FaceAwayAngle:0}), shoulder past its range by {shoulderOver:0}°, riding {SelfRiding()}, self {hold.Actor == actor}, target {palmTarget}"));
                        }
                    } else if((distance < reach * (1 + config.LetGoPast / 100f - 0.13f) || kissing) && turnedAway < config.FaceAwayAngle - 10 && (shoulderBack <= 0f || noShoulder) &&
                        !(local && hold.Actor != actor && SelfRiding())) {
                        hold.Away = false; hold.FarFor = 0;
                        if(!hold.Finger) TakePartAgain(hold);
                    }
                }
                // (an ear / the tail / a lock of hair, for reading a test back: twice a second a hand - how the hand's turned
                // against how it was wanted (palm 1: as wanted, -1: turned right round), the arm, and why it's off if it is)
                if(!preview && looseGrip && LoggingOn && (DateTime.UtcNow - hold.LooseLogAt).TotalSeconds >= 0.5) {
                    hold.LooseLogAt = DateTime.UtcNow;
                    var palmAs = Vector3.Dot(SafeNormal(palmFacing, Vector3.UnitZ), SafeNormal(palmFace, Vector3.UnitZ));
                    var armNote = natural != null
                        ? FormattableString.Invariant($"twist wanted {hold.NaturalTwist:0}°, forearm roll {hold.NaturalRoll ?? 0:0}°, wrist {hold.NaturalAngles?.X ?? 0:0}/{hold.NaturalAngles?.Y ?? 0:0}/{hold.NaturalAngles?.Z ?? 0:0}°, arm {hold.ArmBad:0}° past its ranges, elbow swung {hold.ArmSwing:0}°")
                        : FormattableString.Invariant($"forearm roll {hold.Roll * 180 / MathF.PI:0}° (most {MaxForearmRoll * 180 / MathF.PI:0}), wrist bend wanted {hold.WristBend * 180 / MathF.PI:0}° (most {MaxWristBend * 180 / MathF.PI:0})");
                    Log.Warning(FormattableString.Invariant($"[hands] loose: {(local ? "your" : "a pair's")} {(side == 0 ? "left" : "right")} hand on {(hold.Actor == actor ? "own" : "their")} {def.Name}{(hold.HairLock != null ? $" ({hold.HairLock})" : "")} at {hold.GripT:0.00}, fingers {(hold.LooseFingers >= 0 ? "+" : "-")} (arm past its ranges {hold.LooseKeepBad:0}° that way, {hold.LooseFlipBad:0}° the other), palm as wanted {palmAs:0.00}, {armNote}, distance {distance:0.00} of {reach:0.00}{(hold.Away ? $", away: {hold.AwayWhy}" : "")}"));
                }
                // (its dots and its words only while they're shown: for nobody, every frame, they took longer than the arm)
                var shown = config.HandDebug || ShowSkin || ShowHandDots;
                if(local && shown) ContactsAll();
                if(local) handDebug[side] = new HandDebug {
                    Valid = true, Shoulder = ToWorld(shoulder), Elbow = ToWorld(newElbow), Wrist = ToWorld(reached),
                    Target = ToWorld(palmTarget), Surface = ToWorld(surface), PalmCentre = ToWorld(palmAt),
                    PalmNormal = Vector3.Normalize(Vector3.Transform(palmFacing, rootTurn)),
                    Reach = reach * rootScale.Y, Distance = distance * rootScale.Y, InReach = distance <= reach,
                    Tube = tubeOn, TubeAt = ToWorld(tubeAt), TubeDir = Vector3.Normalize(Vector3.Transform(tubeDir, rootTurn)),
                    TubeRadius = tubeRadius * rootScale.Y,
                    SkinInfo = !shown || !config.SnapToSkin ? string.Empty : onSkin
                        ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                            $"skin: {(grip ? $"shaft {tubeRadius * rootScale.Y * 200:0.0} cm thick here" : $"{contactAt.Count} skin pts round the hand")}, palm skin {(measuredDepth > 0 ? $"{measuredDepth * rootScale.Y * 100:0.0} cm deep" : "unknown")}, Customize+ moves your hand {Vector3.Distance(palmAt, Vector3.Transform(palmAt, handDelta)) * rootScale.Y * 100:0.0} cm")
                        : "skin: not on it (not read yet / none near)",
                    ContactPoints = shown ? DebugPoints(contactAt, 150, ToWorld) : null,
                    HandPoints = shown && HandSkin(body, pose, actor, side, null, handPoints) > 0 ? DebugPoints(handPoints, 150, ToWorld) : null,
                    DrawnHand = shown ? CaptureHand(handPoints, handDelta, ToWorld) : null,
                    TubeNote = shown && tubeOn ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"tube {tubeRadius * rootScale.Y * 200:0.0} cm thick = {(MeasuredRadius(hold.Actor) > 0 ? $"measured {MeasuredRadius(hold.Actor) * 200:0.0} x fit {config.PenisFit:0.00}" : $"setting {config.PenisRadius * 200:0.0}")} x scale {hold.ShaftScale:0.00}") +
                        (MeasuredRadius(hold.Actor) > 0 ? string.Empty : $"\n{(measuring.ContainsKey(hold.Actor) ? "measuring..." : measureNote)}") : string.Empty,
                };
            }
            // (the hand's turn as posed - the wrist's limits in it - for next frame's first aim)
            if(plainOffset && Read(pose, hand, out _, out var handAsPosed)) {
                hold.HandInChest = Quaternion.Normalize(Quaternion.Inverse(chestTurn) * handAsPosed);
                hold.HasHandInChest = true;
            }
            if(preview) {
                if(touched.Contains(hand)) {
                    using var capture = Time("preview: mesh capture");
                    CaptureGhostHand(previewMesh!, body, pose, side, rootAt, rootTurn, rootScale, handDelta, cancelling);
                }
                wrapHold = null;
                tubeOn = contactOn = false;
                continue;
            }
            // blend in / out: between the animation's arm and ours
            // (a hand on your own body: as a person reaches - LeastJerk)
            var ownWay = hold.Actor == actor && !hold.Slap && !hold.Pat && !fingering && def.Kind != ZoneKind.Hand;
            var w = hold.Slap && !hold.SlapHit ? hold.Weight : ownWay ? LeastJerk(hold.Weight) : SmoothStep(hold.Weight);
            var over = ownWay ? LeastJerk(hold.Coming) : SmoothStep(hold.Coming);
            var armTree = Subtree(body, pose, ArmTop(body, pose, side, upper));
            var blendsFrom = blendFrom;
            if(hold is { Slap: true, Swing: { } swinging }) {
                // (the arm's on the spot: each joint swung back from there, the body a little with it)
                var heading = Read(pose, BoneIndex(body, pose, "j_sebo_c"), out _, out var chestIs) ? Quaternion.Normalize(chestIs * Quaternion.Inverse(RestTurn(pose, BoneIndex(body, pose, "j_sebo_c")))) : Quaternion.Identity;
                var away = SwingSlap(body, pose, side, hold, swinging, -palmFace, heading, rootScale.Y, touched);
                if(slapTurns == side && away > 1e-4f) TurnUpperBody(actor, body, pose, heading, new Vector3(-away * w, 0, 0), side == 0 ? 1 : -1, starts, touched);
                if(!hold.SlapHit && SlapFrom(body, pose, swinging) is { } armWas) blendsFrom = armWas;
            }
            var came = hold.Coming < 1 ? CameFromNow(hold, body, pose) : null;
            (Vector3 Shoulder, Vector3 Elbow, Vector3 Wrist, Vector3 Knuckle) armTo = default, armFrom = default;
            var roundYou = (w < 0.999f || came != null) && ownWay &&
                // (coming over on its way back - let go, or out of reach: to the animation's arm, not the one it held)
                ArmPoints(body, pose, side, came != null && hold.Weight <= 0 ? blendFrom : null, out armTo) &&
                ArmPoints(body, pose, side, came ?? blendFrom, out armFrom);
            if(w < 0.999f) BlendArm96(pose, armTree, blendsFrom, touched, w, arcs: hold.Slap ? null : hold.BlendArcs, frame: renderFrame);
            if(hold is { Slap: true, Swing: { } swung }) SlapNote(body, pose, armTree, swung);
            if(came != null) BlendArm96(pose, armTree, came, touched, over, arcs: hold.ComeArcs, frame: renderFrame);
            else hold.CameFrom = null;
            if(roundYou) {
                GoRound(hold, actor, body, pose, side, armFrom, armTo, came != null ? over : w, dt, touched);
                // (the skin round the elbow and the shoulder with the arm as it goes round, not as the two ends' arms blended have
                // it. From the animation's arm it comes on over the first third of the way: the game's own turn there isn't
                // quite the table's, and taken at once the sleeve would step)
                var helpers = SmoothStep(Math.Clamp(w * 3, 0, 1));
                ElbowHelperFollow(body, pose, side, upper, fore, hand, touched, helpers);
                ShoulderHelperFollow(body, pose, side, upper, touched, helpers);
            } else { hold.RoundFar = null; hold.RoundSwing = 0; }
            KeepDrawnArm(actor, side, hold, body, pose, armTree);
            if(probePoles != null)
                ArmProbe(actor, side, hold, body, pose, rootAt, rootTurn, rootScale, palmTarget, palmFace, distance, reach, natural != null,
                    $"{(hold.Actor == actor ? "own" : NameOf(hold.Actor))} {def.Name}{(grip ? " grip" : looseGrip ? " loose" : fingering ? " fingering" : met ? " holding" : partGrip != null ? " part" : touch ? " touch" : "")}" +
                    $"{(onSkin ? " on skin" : "")}{(natural != null ? " natural" : "")}{(ownSteady ? " steady" : "")}{(config.AvoidBody ? " avoid" : "")}", probePoles);
            // Customize+'s own turns on the arm bones (carried down to the hand and fingers) undone, so the arm is
            // drawn just as posed here. After the blend - so what's measured next frame (the hand as wanted against as
            // drawn) is the arm as it really is - and blended in / out with it: letting go, its turns come back
            // smoothly instead of all at once when the hand's gone
            // (the wrapping is this hand's only: left set, the next fingers posed anywhere - a leash fist, a phone, someone
            // else's hand - wrapped onto THIS hand's skin with THIS hand's curls, and the two took turns: every posed
            // finger shook)
            wrapHold = null;
            tubeOn = contactOn = false;
            if(cancelling) {
                var tree = Subtree(body, pose, upper);
                hkQsTransformf[]? plain = null;
                if(w < 0.999f) {
                    plain = new hkQsTransformf[tree.Length];
                    for(var k = 0; k < tree.Length; k++) {
                        var bone = BoneAt(pose, tree[k], hkaPose.PropagateOrNot.DontPropagate);
                        if(bone != null) plain[k] = *bone;
                    }
                }
                hold.HasWantedHand = CancelAfterUs96(BodyFor(actor), body, pose, upper, hand, out hold.WantedHand);
                if(plain != null)
                    for(var k = 0; k < tree.Length; k++) {
                        var bone = BoneAt(pose, tree[k], hkaPose.PropagateOrNot.DontPropagate);
                        if(bone == null) continue;
                        *bone = Blend(plain[k], *bone, w);
                    }
                // (fingering: where the wrist is against her hips taken again - as set now, Customize+'s turns undone. Taken
                // before that, putting the hand back on her hips later undid the undoing: the hand drawn a clavicle's
                // stretch off - and past 30 cm left as it was, so it flicked between the two)
                if(hold.Finger && hold.FollowFrame == renderFrame) FingerFollowNote(hold, body, pose, side, rootAt, rootTurn, rootScale);
            }
            if(strokeChain >= 0 && !hold.Releasing && !hold.Away && w > .01f && hold.Actor != dpsPropHandActor &&
               Read(pose, hand, out var wristAt, out var wristTurn))
                strokeLinks.Add(new StrokeLink(hold, actor, side, hold.Actor, strokeChain, strokeT, strokePoint, strokeDir,
                    ToWorld(wristAt), Quaternion.Normalize(rootTurn * wristTurn), w));
            if(hold.Releasing && hold.Weight <= 0 && hold.Coming >= 1) {
                hands[side] = null;
                if(hold.Zone == HairZone) ForgetHairIfFree(hold.Actor);
            }
        }
        if(metArm >= 0 && hands[metArm] == null && metArms96.ContainsKey((actor, metArm))) MeetDrawn96(body, pose, metArm, metBack, touched);
        PhaseEnd(ref phase);
        if(!ReferenceEquals(blendFrom, starts)) HandBack(blendFrom);
        if(preview) { HandBack(starts); HandBack(touched); return; }
        // remember what was written on top of what, so a frozen pose doesn't stack it
        foreach(var (index, start) in starts) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            // (crouched before us: the game's pose under both - the crouch's record kept where we didn't change it)
            var under = crouchBases != null && crouchBases.TryGetValue(index, out var crouchBase) ? crouchBase : start;
            if(touched.Contains(index)) body.Last[index] = new Written { Valid = true, Base = under, Result = *bone };
            else if(!afterKiss && crouchedNow?.Contains(index) != true && !Lowered(actor, index)) body.Last.Remove(index);
        }
        // (what the hands posed this frame: the leash's bends and the phone, later in the frame, carry on from it - they
        // used to put the whole upper body back as the game had it first, wiping a grab with the other hand)
        if(!handsPosedNow.TryGetValue(actor, out var posedNow)) handsPosedNow[actor] = posedNow = new HashSet<int>();
        if(slapTurns < 0) posedNow.UnionWith(touched);
        else {
            // (the body only turned under it: whatever else is posed on it goes on from there)
            NoteLowered(actor, touched);
            var slapUpper = BoneIndex(body, pose, $"j_ude_a_{SideName[slapTurns]}");
            if(slapUpper >= 0) foreach(var index in Subtree(body, pose, ArmTop(body, pose, slapTurns, slapUpper))) if(touched.Contains(index)) posedNow.Add(index);
        }
        HandBack(starts);
        HandBack(touched);
        if(!followed.Contains(actor)) followed.Add(actor);
        foreach(var h in hands) if(h != null && !followed.Contains(h.Actor)) followed.Add(h.Actor);
    }

    /// <summary>Blends an arm (its bones parent first) between the animation's and ours, joint by joint: each bone's turn
    /// and offset against its parent blended, then carried down the blended parent. Bone by bone in model space (as it
    /// was), every bone took its own straight line - the arm coming back from a reach fell out of joint on the way: bones
    /// pulled apart and squashed together, their turns not matching where they were, the skin warped.</summary>
    private static unsafe void BlendArm96(hkaPose* pose, int[] tree, Dictionary<int, hkQsTransformf> blendFrom, HashSet<int> touched, float all, Func<int, float>? each = null,
        Dictionary<int, (Quaternion Turn, int Frame)>? arcs = null, int frame = 0) {
        var parents = pose->Skeleton->ParentIndices;
        var ours = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone != null) ours[index] = *bone;
        }
        var done = new Dictionary<int, hkQsTransformf>(tree.Length);
        foreach(var index in tree) {
            if(!ours.TryGetValue(index, out var to)) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var from = blendFrom.TryGetValue(index, out var f) ? f : to;
            var parent = index < parents.Length ? parents[index] : -1;
            var w = each?.Invoke(index) ?? all;
            hkQsTransformf result;
            if(parent >= 0 && done.TryGetValue(parent, out var parentNow) && ours.TryGetValue(parent, out var parentOurs)) {
                var parentFrom = blendFrom.TryGetValue(parent, out var pf) ? pf : parentOurs;
                // (its place and turn against its parent: in the animation's arm, and in ours)
                static (Vector3 At, Quaternion Turn) Against(hkQsTransformf p, hkQsTransformf c) {
                    var undo = Quaternion.Inverse(Quaternion.Normalize(TurnOf(p)));
                    return (Vector3.Transform(ToVector(c.Translation) - ToVector(p.Translation), undo), Quaternion.Normalize(undo * TurnOf(c)));
                }
                var (fromAt, fromTurn) = Against(parentFrom, from);
                var (toAt, toTurn) = Against(parentOurs, to);
                if(!touched.Contains(index)) { fromAt = toAt; fromTurn = toTurn; }   // (not ours: it just rides along)
                var at = Vector3.Lerp(fromAt, toAt, w);
                var turn = touched.Contains(index) ? ArcBlend(fromTurn, toTurn, w, arcs, index, frame) : Quaternion.Slerp(fromTurn, toTurn, w);
                var parentTurn = Quaternion.Normalize(TurnOf(parentNow));
                result = to;
                var modelAt = ToVector(parentNow.Translation) + Vector3.Transform(at, parentTurn);
                var modelTurn = Quaternion.Normalize(parentTurn * turn);
                var scale = Vector3.Lerp(ToVector(from.Scale), ToVector(to.Scale), w);
                result.Translation.X = modelAt.X; result.Translation.Y = modelAt.Y; result.Translation.Z = modelAt.Z;
                result.Rotation.X = modelTurn.X; result.Rotation.Y = modelTurn.Y; result.Rotation.Z = modelTurn.Z; result.Rotation.W = modelTurn.W;
                result.Scale.X = scale.X; result.Scale.Y = scale.Y; result.Scale.Z = scale.Z;
            } else result = touched.Contains(index) ? Blend(from, to, w, arcs, index, frame) : to;
            if(!float.IsFinite(result.Translation.X) || !float.IsFinite(result.Rotation.W)) result = Blend(from, to, w);
            *bone = result;
            done[index] = result;
        }
    }
}
