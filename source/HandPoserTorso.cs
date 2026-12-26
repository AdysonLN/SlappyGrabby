using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// The upper body turned and bent after what the hands hold, the head kept where it looked.
internal sealed unsafe partial class HandPoser {
    /// <summary>Is the upper body free to go with a hand: stood on their own, no one's hands, phone, kiss or DPS on it.</summary>
    internal unsafe bool UpperBodyFree(nint actor, Body body, PoseView pose, int side) {
        var mine = SelfActor()?.Address == actor;
        var remote = mine ? null : old.RemoteFor(actor);
        if(!(mine ? config.GrabTwist : remote?.Grabs.GrabTwist ?? true) || !old.PhoneHipsFree(actor)) return false;
        if((mine ? old.FightActive || old.phoneUp : remote?.Fight.In == true || remote?.Phone.PhoneUp == true) || old.phoneWeight.ContainsKey(actor)) return false;
        var back = BoneIndex(body, pose, TwistJoints[0]);
        if(back < 0 || old.HandsPosed(actor, back) || old.Lowered(actor, back)) return false;
        var other = SideName[1 - side];
        return !old.HandsPosed(actor, BoneIndex(body, pose, $"j_te_{other}")) && !old.HandsPosed(actor, BoneIndex(body, pose, $"j_ude_b_{other}"));
    }

    /// <summary>The upper body's bones as the game has them this frame, noted as an arm's are - it's about to be turned.</summary>
    internal unsafe void StartUpperBody(nint actor, Body body, PoseView pose, Dictionary<int, hkQsTransformf> starts) {
        var back = BoneIndex(body, pose, TwistJoints[0]);
        if(back < 0) return;
        foreach(var index in Subtree(body, pose, back)) {
            if(starts.ContainsKey(index)) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var start = old.StartAfterHands(body, actor, index, *bone);
            *bone = start;
            starts[index] = start;
        }
    }

    /// <summary>The upper body turned to help a hand get there - the head left facing as it was. Returns the chest's turn (model
    /// space).</summary>
    internal unsafe Quaternion TurnUpperBody(nint actor, Body body, PoseView pose, Quaternion heading, Vector3 by, float outward, Dictionary<int, hkQsTransformf> starts, HashSet<int> touched) {
        if(!float.IsFinite(by.LengthSquared()) || by.LengthSquared() < 1e-6f || !Read(pose, BoneIndex(body, pose, "j_kao"), out _, out var headWas)) return Quaternion.Identity;
        var all = TurnSpine(body, pose, heading, by, outward, touched);
        MoveHungSkeletons(actor, pose.Live, starts);
        KeepHeadOnTarget(actor, body, pose, headWas, 1f, touched);
        return all;
    }

    internal static unsafe Quaternion TurnSpine(Body body, PoseView pose, Quaternion heading, Vector3 by, float outward, HashSet<int> touched) {
        var all = Quaternion.Identity;
        for(var j = 0; j < TwistJoints.Length; j++) {
            var joint = BoneIndex(body, pose, TwistJoints[j]);
            if(joint < 0 || !Read(pose, joint, out var pivot, out _)) continue;
            var part = by * TwistShare[j];
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -outward * part.X) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, part.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -outward * part.Z);
            turn = Quaternion.Normalize(heading * turn * Quaternion.Inverse(heading));
            RotateSubtree(body, pose, joint, pivot, turn, touched);
            all = Quaternion.Normalize(turn * all);
        }
        return all;
    }

    // ---------------------------------------------------------------- posing (render hook)

    // ---- the upper body turned toward what the hands hold, off to the side or round behind (each one's own: eased)
    private readonly Dictionary<nint, float> handsTwist = ByAddress.Map<float>();   // (radians, + to the left)
    private readonly Dictionary<nint, float> twistLook = ByAddress.Map<float>();    // (how much of the turn the neck gives back: someone targeted - 0 to 1)
    private readonly Dictionary<nint, Dictionary<int, (hkQsTransformf Base, hkQsTransformf Result)>> twistWritten = ByAddress.Map<Dictionary<int, (hkQsTransformf Base, hkQsTransformf Result)>>();
    internal static readonly float[] TwistShare = { 0.3f, 0.35f, 0.35f };
    private const float TwistFree = 30f * MathF.PI / 180f;    // (this far round: the arm alone)
    private const float TwistMost = 50f * MathF.PI / 180f;    // (no further than this - the hips stay as they are)
    private readonly HashSet<int> twistTouched = new();

    /// <summary>How much the head's kept on the one targeted (0 to 1, eased): targeting someone, not in a kiss or a mouth's
    /// DPS (those have the head themselves).</summary>
    private unsafe float HeadLookWeight(nint actor, float dt) {
        var chara = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor;
        // (you: your target as the game's targeting has it - the character's own field isn't kept for you)
        var targeting = Objects.LocalPlayer?.Address == actor || SelfActor()?.Address == actor && !Client.IsGPosing ? old.selfTargeting
            : (ulong)chara->TargetId is not (0 or 0xE0000000UL);
        var on = targeting && !old.kissWeight.ContainsKey(actor);
        if(on) foreach(var key in old.oralRuns.Keys) if(key.From == actor || key.On == actor) { on = false; break; }
        var look = twistLook.TryGetValue(actor, out var was) ? was : 0f;
        look = Math.Clamp(look + (on ? 1f : -1f) * Math.Clamp(dt, 0f, 0.1f) * 4f, 0f, 1f);
        ByAddress.MakeRoom(twistLook, 64, actor);
        if(look > 0f) twistLook[actor] = look; else twistLook.Remove(actor);
        return SmoothStep(look);
    }

    /// <summary>The body turned, leant, bent or crouched to a reach carries the head with it - off the one the game has it
    /// looking at. Given back by the neck and the head (half each, at most 80°): the head as the game had it, on them.</summary>
    private unsafe void KeepHeadOnTarget(nint actor, Body body, PoseView pose, Quaternion was, float weight, HashSet<int> touched) {
        var neck = BoneIndex(body, pose, "j_kubi");
        var head = BoneIndex(body, pose, "j_kao");
        if(neck < 0 || head < 0 || !Read(pose, head, out _, out var now) || !Read(pose, neck, out var neckAt, out _)) return;
        var back = Quaternion.Normalize(was * Quaternion.Inverse(now));
        if(back.W < 0) back = new Quaternion(-back.X, -back.Y, -back.Z, -back.W);   // (the short way round)
        var angle = 2f * MathF.Acos(Math.Clamp(back.W, -1f, 1f));
        if(LoggingOn && renderFrame % 60 == 0 && (Objects.LocalPlayer?.Address == actor || SelfActor()?.Address == actor))
            Log.Trace("hands", $"head kept on the target: the reach took it {angle * 180 / MathF.PI:0}° off, given back {Math.Clamp(weight, 0f, 1f) * 100:0}%");
        if(!float.IsFinite(angle) || angle < 0.003f) return;
        const float most = 80f * MathF.PI / 180f;
        if(angle > most) back = Quaternion.Slerp(Quaternion.Identity, back, most / angle);
        back = Quaternion.Slerp(Quaternion.Identity, back, Math.Clamp(weight, 0f, 1f));
        var want = Quaternion.Normalize(back * now);
        var tree = Subtree(body, pose, neck);
        using var lent4 = Spare.Map(out Dictionary<int, hkQsTransformf> bases);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return;
            bases[index] = *bone;
        }
        var share = Quaternion.Slerp(Quaternion.Identity, back, 0.5f);
        if(float.IsFinite(share.W)) RotateSubtree(body, pose, neck, neckAt, share, touched);
        if(Read(pose, head, out var headAt, out var headNow)) {
            var rest = Quaternion.Normalize(want * Quaternion.Inverse(headNow));
            if(float.IsFinite(rest.W)) RotateSubtree(body, pose, head, headAt, rest, touched);
        }
        // (the face's, hair's, ears' skeletons hung on the head: with it)
        MoveHungSkeletons(actor, pose.Live, bases);
        // (the legs' and the turn's record of these bones kept true to what's drawn)
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            if(body.Last.TryGetValue(index, out var last) && last.Valid && SameBone(last.Result, bases[index]))
                body.Last[index] = new Written { Valid = true, Base = last.Base, Result = *bone };
            if(twistWritten.TryGetValue(actor, out var turned) && turned.TryGetValue(index, out var mine) && SameBone(mine.Result, bases[index]))
                turned[index] = (mine.Base, *bone);
        }
    }

    /// <summary>Someone's back turned toward what their hands hold when it's off to one side or behind them - so
    /// grabbing someone and turning round, the body twists to keep them, not just the arm. Done after the legs (a crouch),
    /// before the arms are posed. True: turned some.</summary>
    private unsafe bool HandsTwist(nint actor, Body body, PoseView pose, Holds.Slots hands, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, float dt, bool local, bool may) {
        using var timing = old.Time("hands: twist");
        var on = SelfActor() is { } me && me.Address == actor ? config.GrabTwist : old.RemoteFor(actor)?.Grabs.GrabTwist ?? true;
        if(!may || old.carryPosed.Contains(actor) || old.carryCarriers.Contains(actor) || old.kissWeight.ContainsKey(actor)) on = false;
        var chest = BoneIndex(body, pose, "j_sebo_c");
        if(chest < 0 || !Read(pose, chest, out var chestAt, out _)) return false;
        // how far round it wants: from each hand's spot, by how much that hand's on
        float want = 0, weights = 0, most = 0;
        if(on)
            for(var side = 0; side < 2; side++) {
                var hold = hands[side];
                if(hold == null || hold.Leash || hold.Slap || hold.Actor == 0 || hold.Actor == actor || hold.Part.SurfaceWorld == Vector3.Zero) continue;
                if(hold.Arm.NewArm == true || (local ? arms.NewArmLive(hold, side) : GoesTold(hold, actor))) continue;   // (the rebuilt arm says itself how you lean for it: ArmTrunkNow)
                if(hold.Zone >= 0 && hold.Zone < ZoneDef.All.Length && ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand) continue;   // (hand in hand: no)
                var spot = Vector3.Transform(old.HoldSpotNow(hold) - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                var way = new Vector2(spot.X - chestAt.X, spot.Z - chestAt.Z);
                if(!float.IsFinite(way.X) || !float.IsFinite(way.Y) || way.LengthSquared() < 0.0025f) continue;
                var yaw = MathF.Atan2(way.X, way.Y);   // (0: straight ahead; + to the left)
                var past = MathF.Max(MathF.Abs(yaw) - TwistFree, 0f);
                var w = SmoothStep(hold.Weight);
                want += MathF.Sign(yaw) * MathF.Min(past * 0.75f, TwistMost) * w;
                weights += w;
                most = MathF.Max(most, w);
            }
        if(weights > 0.001f) want /= weights; else want = 0;
        // (eased toward it; on only as much as the hands are - let go, it comes back with the arm, never left behind)
        var had = handsTwist.TryGetValue(actor, out var was) ? was : 0f;
        var eased = had + (want - had) * (1 - MathF.Exp(-Math.Clamp(dt, 0f, 0.1f) * 5f));
        ByAddress.MakeRoom(handsTwist, 64, actor);
        handsTwist[actor] = eased;
        var now = eased * most;
        var lean = local && Objects.LocalPlayer?.Address == actor ? arms.ArmTrunkNow(hands, actor, on && old.LeanArms(actor) == 0, dt) : arms.ToldLeanNow(hands, actor, old.RemoteFor(actor)?.Grabs.Lean ?? default, on, dt);
        if(MathF.Abs(now) < 0.002f && lean == default) { if(most <= 0.001f) { handsTwist.Remove(actor); twistWritten.Remove(actor); } return false; }
        // the spine as it is now: the game's (or the legs', this frame) - or, frozen since our turn last frame, as it was before it
        var root = BoneIndex(body, pose, TwistJoints[0]);
        if(root < 0) return false;
        if(!twistWritten.TryGetValue(actor, out var written)) { ByAddress.MakeRoom(twistWritten, 64, actor); twistWritten[actor] = written = new(); }
        var tree = Subtree(body, pose, root);
        using var lent2 = Spare.Map(out Dictionary<int, hkQsTransformf> bases);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            if(written.TryGetValue(index, out var mine) && SameBone(*bone, mine.Result)) *bone = mine.Base;
            bases[index] = *bone;
        }
        twistTouched.Clear();
        var up = Vector3.UnitY;
        for(var j = 0; j < TwistJoints.Length; j++) {
            var joint = BoneIndex(body, pose, TwistJoints[j]);
            if(joint < 0 || !Read(pose, joint, out var pivot, out _)) continue;
            var turn = lean.Turn(j) * Quaternion.CreateFromAxisAngle(up, now * TwistShare[j]);
            if(float.IsFinite(turn.W)) RotateSubtree(body, pose, joint, pivot, turn, twistTouched);
        }
        // (the face's, hair's, ears' skeletons hung on the head moved with it - else the head stayed facing ahead)
        MoveHungSkeletons(actor, pose.Live, bases);
        // noted: our turn (to undo if the pose freezes), and the legs' record of these bones kept true to what's drawn
        written.Clear();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            written[index] = (bases[index], *bone);
            if(body.Last.TryGetValue(index, out var last) && last.Valid && SameBone(last.Result, bases[index]))
                body.Last[index] = new Written { Valid = true, Base = last.Base, Result = *bone };
        }
        if(local && LoggingOn && MathF.Abs(want - now) > 0.2f && renderFrame % 30 == 0)
            Log.Trace("hands", $"turning toward the grab: wants {want * 180 / MathF.PI:0}°, at {now * 180 / MathF.PI:0}°");
        return true;
    }

    // ---- fingering out of the arm's reach (standing: her pussy's below where the arm gets to without going through her
    // thigh): the body bent forward at the lower back, as far as it takes (each one's own: kept, eased)
    private readonly Dictionary<nint, (float Kept, float Eased)> fingerBend = ByAddress.Map<(float Kept, float Eased)>();   // (radians, forward: wanted - changed only past BendKeep - and as eased)
    private readonly Dictionary<nint, Dictionary<int, (hkQsTransformf Base, hkQsTransformf Result)>> bendWritten = ByAddress.Map<Dictionary<int, (hkQsTransformf Base, hkQsTransformf Result)>>();
    private readonly Dictionary<nint, int> bendFrame = ByAddress.Map<int>();   // (the frame each one's bend last ran in)
    private static readonly float[] BendShare = { 0.4f, 0.35f, 0.25f };   // (j_sebo_a, b, c - TwistJoints)
    private const float BendMost = 45f * MathF.PI / 180f;
    private const float BendBehind = 20f * MathF.PI / 180f;  // (fingering your own butthole: leant forward this far)
    private const float FingerBehindTilt = 25f * MathF.PI / 180f;   // (...the hand turned this far toward its own arm: the wrist less bent)
    private const float BendSpeed = 60f * MathF.PI / 180f;   // (a second, at most)
    private const float BendKeep = 3f * MathF.PI / 180f;     // (a new want only once it's this far from the one kept: no hunting)
    private const float BendNeckBack = 0.3f;                 // (the neck gives that much of it back: she looks at what she's doing, not the floor)
    private const float BendReachShare = 0.85f;              // (bent till the shoulder's this much of the arm's length from the knuckles' deepest spot)
    private const float BendLetUpShare = 0.80f;              // (...and let up only once it's this near, unbent)
    private readonly HashSet<int> bendTouched = new();

    /// <summary>A point (on the upper body) where the bend takes it: turned round each spine joint in turn, its share of
    /// <paramref name="angle"/> - the joints after it carried by each turn.</summary>
    internal static Vector3 BendPoint(Vector3[] joints, Vector3 axis, Vector3 point, float angle) {
        Span<Vector3> at = stackalloc Vector3[3];
        for(var j = 0; j < 3; j++) at[j] = joints[j];
        for(var j = 0; j < 3; j++) {
            var turn = Quaternion.CreateFromAxisAngle(axis, angle * BendShare[j]);
            point = at[j] + Vector3.Transform(point - at[j], turn);
            for(var k = j + 1; k < 3; k++) at[k] = at[j] + Vector3.Transform(at[k] - at[j], turn);
        }
        return point;
    }

    /// <summary>Someone fingering out of their arm's reach: bent forward at the lower back - round their hips' left - just
    /// so far that the shoulder's within 0.85 of the arm of where the knuckles go at the deepest (never the stroke's spot
    /// now: the body doesn't go in and out with it), 45 degrees at most, both hands: the more. Kept till it's clearly
    /// different, let up only once well in reach; eased, and on only as much as the fingering hand is. After the legs and
    /// the turn, before the arms are posed; the bones moved go in <paramref name="touched"/>. True: bent some.</summary>
    private unsafe bool FingerReachBend(nint actor, Body body, PoseView pose, Holds.Slots hands, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, float dt, bool local, HashSet<int> touched) {
        using var timing = old.Time("hands: reach bend");
        var on = !Seated(actor) && !old.carryPosed.Contains(actor) && !old.carryCarriers.Contains(actor) && !old.kissWeight.ContainsKey(actor);
        // (their mouth on someone: the body's where the mouth needs it - a bend would take the head off it)
        if(scene.Mouths.By(actor)) on = false;
        using var lentSpine = Spare.Array(3, out int[] spine);
        for(var j = 0; j < 3; j++) { spine[j] = BoneIndex(body, pose, TwistJoints[j]); if(spine[j] < 0) on = false; }
        float most = 0;
        foreach(var hold in hands) if(hold is { Finger: true }) most = MathF.Max(most, SmoothStep(hold.Weight));
        var had = fingerBend.TryGetValue(actor, out var state);
        bendWritten.TryGetValue(actor, out var written);
        if(!had && written == null && most <= 0.001f) return false;   // (nothing fingering, nothing bent: the usual)
        // (once a frame: posed again this frame - the held ones' arms, after - its put-back below would undo the bend, and
        // leave the fingering arm where the bend took it)
        if(bendFrame.TryGetValue(actor, out var ranIn) && ranIn == renderFrame) return false;
        ByAddress.MakeRoom(bendFrame, 64, actor);
        bendFrame[actor] = renderFrame;
        // a frozen pose still bent from last frame: put back first - everything below goes by the body unbent
        int[]? tree = spine[0] >= 0 ? Subtree(body, pose, spine[0]) : null;
        Dictionary<int, hkQsTransformf>? putBack = null;
        if(written != null && tree != null)
            foreach(var index in tree) {
                var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
                if(bone == null || !written.TryGetValue(index, out var mine) || !SameBone(*bone, mine.Result)) continue;
                (putBack ??= new())[index] = *bone;
                *bone = mine.Base;
            }
        // (the face's, hair's skeletons hung on the head: back with it)
        if(putBack != null) MoveHungSkeletons(actor, pose.Live, putBack);
        using var lentSpineAt = Spare.Array(3, out Vector3[] spineAt);
        for(var j = 0; j < 3 && on; j++) if(!Read(pose, spine[j], out spineAt[j], out _)) on = false;
        var left = Vector3.UnitX;   // (model: left x up = front - turned round it, up goes to the front)
        if(Read(pose, BoneIndex(body, pose, "j_asi_a_l"), out var hipLeft, out _) && Read(pose, BoneIndex(body, pose, "j_asi_a_r"), out var hipRight, out _))
            left = SafeNormal(hipLeft - hipRight, Vector3.UnitX);
        // how far it wants: each fingering hand still reaching, to where its knuckles go at the deepest
        float solved = 0;
        bool reaching = false, wellIn = true, ownBehind = false, ownFront = false;
        for(var side = 0; side < 2 && on; side++) {
            var hold = hands[side];
            // (out of reach for now still counts: unbending then would only keep it out of reach)
            if(hold == null || !hold.Finger || hold.Releasing || hold.Grip.FingerReachFrame < renderFrame - 2 || hold.Grip.FingerReachWorld == Vector3.Zero) continue;
            // (their own butthole: behind them - bending forward only takes the shoulder off it; leant a little instead, below)
            if(hold.Actor == actor && hold.Grip.FingerWhich == 1) { reaching = true; ownBehind = true; continue; }
            if(hold.Actor == actor) ownFront = true;
            var s = SideName[side];
            if(!Read(pose, BoneIndex(body, pose, Sided.Bone("j_ude_a_", s)), out var shoulder, out _) || !Read(pose, BoneIndex(body, pose, Sided.Bone("j_ude_b_", s)), out var elbow, out _) ||
               !Read(pose, BoneIndex(body, pose, Sided.Bone("j_te_", s)), out var wrist, out _) || !Read(pose, BoneIndex(body, pose, Sided.Bone("j_naka_a_", s)), out var knuckle, out _)) continue;
            var target = Vector3.Transform(hold.Grip.FingerReachWorld - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
            if(!float.IsFinite(target.X) || !float.IsFinite(target.Y) || !float.IsFinite(target.Z)) continue;
            reaching = true;
            var arm = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist) + Vector3.Distance(wrist, knuckle);
            var reach = arm * BendReachShare;
            var unbent = Vector3.Distance(shoulder, target);
            if(unbent > arm * BendLetUpShare) wellIn = false;
            if(unbent <= reach) continue;   // (in reach: no bend for it)
            var angle = BendMost;
            if(Vector3.Distance(BendPoint(spineAt, left, shoulder, BendMost), target) <= reach) {
                float lo = 0f, hi = BendMost;
                for(var step = 0; step < 10; step++) {
                    var mid = (lo + hi) * 0.5f;
                    if(Vector3.Distance(BendPoint(spineAt, left, shoulder, mid), target) > reach) lo = mid; else hi = mid;
                }
                angle = hi;
            }
            solved = MathF.Max(solved, angle);
        }
        // (only their own butthole: leant forward some - the hand's behind them)
        // (not in a DPS with someone: the body's where that needs it)
        if(ownBehind && !ownFront && !scene.Dps.HasOther(actor, actor)) solved = MathF.Max(solved, BendBehind);
        // (kept: a new one only once it's clearly different - and none, only once well in reach unbent; nothing reaching: none)
        var kept = had ? state.Kept : 0f;
        if(!on || !reaching) kept = 0f;
        else if(solved > 0f) { if(MathF.Abs(solved - kept) > BendKeep) kept = solved; }
        else if(wellIn) kept = 0f;
        // (eased toward it, as much as the hand is on - and back: letting go, it comes up after the arm. Off (a kiss, sat
        // down, carried) or the hold gone - swapped for a new one, on from nothing: eased up too, never in one frame)
        var easeStep = Math.Clamp(dt, 0f, 0.1f);
        var eased = had ? state.Eased : 0f;
        var goal = on ? kept * most : 0f;
        eased += Math.Clamp((goal - eased) * (1 - MathF.Exp(-easeStep * 4f)), -BendSpeed * easeStep, BendSpeed * easeStep);
        var now = eased;
        if(most <= 0.001f && eased < 0.002f) fingerBend.Remove(actor);
        else { ByAddress.MakeRoom(fingerBend, 64, actor); fingerBend[actor] = (kept, eased); }
        if(now < 0.002f || tree == null) { bendWritten.Remove(actor); return false; }
        // the spine as it is now - the game's (or the crouch's, this frame), put back above if frozen since last frame's bend
        if(written == null) { ByAddress.MakeRoom(bendWritten, 64, actor); bendWritten[actor] = written = new(); }
        using var lent3 = Spare.Map(out Dictionary<int, hkQsTransformf> bases);
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            bases[index] = *bone;
        }
        bendTouched.Clear();
        for(var j = 0; j < 3; j++) {
            if(!Read(pose, spine[j], out var pivot, out _)) continue;
            var turn = Quaternion.CreateFromAxisAngle(left, now * BendShare[j]);
            if(float.IsFinite(turn.W)) RotateSubtree(body, pose, spine[j], pivot, turn, bendTouched);
        }
        // (the neck gives some back: the head kept up a little - looking at her, not the floor)
        var neck = BoneIndex(body, pose, "j_kubi");
        if(neck >= 0 && Read(pose, neck, out var neckAt, out _)) {
            var back = Quaternion.CreateFromAxisAngle(left, -now * BendNeckBack);
            if(float.IsFinite(back.W)) RotateSubtree(body, pose, neck, neckAt, back, bendTouched);
        }
        // (the face's, hair's, ears' skeletons hung on the head moved with it)
        MoveHungSkeletons(actor, pose.Live, bases);
        // noted: our bend (to undo if the pose freezes), the legs' record of these bones kept true to what's drawn - and
        // posed by the hands this frame (what comes later in it carries on from the bend)
        written.Clear();
        foreach(var index in tree) {
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            written[index] = (bases[index], *bone);
            if(body.Last.TryGetValue(index, out var last) && last.Valid && SameBone(last.Result, bases[index]))
                body.Last[index] = new Written { Valid = true, Base = last.Base, Result = *bone };
        }
        touched.UnionWith(bendTouched);
        if(local && LoggingOn && renderFrame % 30 == 0)
            Log.Information($"[hands] bent to reach the fingering: solved {solved * 180 / MathF.PI:0.0}°, kept {kept * 180 / MathF.PI:0.0}°, at {now * 180 / MathF.PI:0.0}°");
        return true;
    }
}
