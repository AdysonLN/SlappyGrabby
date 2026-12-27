using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// IPC: the two points another plugin lines a posed pair up by - the doer's (the shaft's bone, the lips, a palm) and the
// spot on the other it belongs at. Measured where our own line-ups measure: first thing in the bone update, before
// anything of ours is on the bones - bent into the spot already, the shaft would always look lined up. A crouch is
// counted in: that's where the body's drawn.
// A mouth that bobs or licks gets itself down to its spot (the knees, the lean - Oral.cs): how high is left to that, only
// where they stand is lined up. Its lips aren't measured as drawn: they're on the other wherever the one moved stands, and
// go with every move - it'd never come out lined up.
public sealed partial class Plugin {
    private enum AlignPart { Shaft, Pussy, Anus, Mouth, Breasts, LeftHand, RightHand }

    /// <summary>One asked for: which part of each (Which: the shaft's bone as the line-up picks it, by the spot), the spots
    /// they have, and how far off the other's the doer's belongs - in the giver's facing axes, as the line-up has it. Level:
    /// the mouth gets down to it by itself - the two points given level.</summary>
    private sealed record AlignJob(AlignPart From, AlignPart To, int Which, DpsHole? FromHole, DpsHole? ToHole, Vector3 Off, int Asked, bool Level);

    private const int AlignAskedFrames = 300;   // (not asked about for this many frames: not measured any more)
    private readonly ConcurrentDictionary<(nint Doer, nint Other, int Action), AlignJob> alignJobs = ByAddress.Shared<(nint Doer, nint Other, int Action), AlignJob>(k => k.Doer, k => k.Other);
    private readonly ConcurrentDictionary<(nint Doer, nint Other, int Action), (int Frame, Vector3 From, Vector3 To)> alignSeen = ByAddress.Shared<(nint Doer, nint Other, int Action), (int Frame, Vector3 From, Vector3 To)>(k => k.Doer, k => k.Other);

    /// <summary>The two points as last drawn. The first time a pair's asked about: not yet - from the next frame on.</summary>
    private (bool Ok, float Fx, float Fy, float Fz, float Tx, float Ty, float Tz) IpcAlignPoints(int doerIndex, int otherIndex, int action) {
        if(!IpcGposeReady || !IpcActionOk(action)) return default;
        var doer = IpcGposeActor(doerIndex);
        var other = IpcGposeActor(otherIndex);
        if(LinkPoints(doer, other, action) is not { } seen) return default;
        return (true, seen.From.X, seen.From.Y, seen.From.Z, seen.To.X, seen.To.Y, seen.To.Z);
    }

    /// <summary>Keep measuring while asked. Only the current or previous frame is fresh enough.</summary>
    private (Vector3 From, Vector3 To)? LinkPoints(nint doer, nint other, int action) {
        if(doer == 0 || other == 0 || doer == other || AlignJobFor(doer, other, action) is not { } job) return null;
        var key = (doer, other, action);
        alignJobs[key] = job;
        if(!alignSeen.TryGetValue(key, out var seen) || seen.Frame < renderFrame - 1) return null;
        return (seen.From, seen.To);
    }

    /// <summary>Which parts that action brings together (null: none - a carry, a leash: they're put where they go by themselves).</summary>
    private unsafe AlignJob? AlignJobFor(nint doer, nint other, int action) {
        var act = GposeActions.PoseActions[action];
        AlignJob Job(AlignPart from, AlignPart to, int which = 0, Vector3 off = default, bool level = false) => new(from, to, which, Hole(doer, from), Hole(other, to), off, renderFrame, level);
        DpsHole? Hole(nint who, AlignPart part) => part switch { AlignPart.Pussy => holeSpots.For(who, 0), AlignPart.Anus => holeSpots.For(who, 1), _ => null };
        static AlignPart Hand(int side) => side == 0 ? AlignPart.LeftHand : AlignPart.RightHand;
        switch(act.Type) {
            case 0 when act.Hole == 2:
                // (no penis: their pussy to the mouth. The bob or the lick turned off: the mouth stays as it is - the height too, then)
                return oral.LickOf(doer) ? Job(AlignPart.Pussy, AlignPart.Mouth, level: oral.SetOf(other).Lick) : Job(AlignPart.Shaft, AlignPart.Mouth, 2, LineUpMouthOffset, oral.SetOf(other).Bob);
            case 0 when act.Hole == DpsTits: return Job(AlignPart.Shaft, AlignPart.Breasts, DpsTits, TitsData.LineUpOffset);
            case 0: return Job(AlignPart.Shaft, act.Hole == 0 ? AlignPart.Pussy : AlignPart.Anus, act.Hole);
            case 1:
                // (a stroke, no shaft there: it fingers - as the hand itself does)
                var finger = act.Kind == 2 ? AlignPart.Anus : act.Kind == 1 || dpsHands.HandFingers(other, doer, act.Hole, false) == true ? AlignPart.Pussy : AlignPart.Shaft;
                return Job(Hand(act.Hole), finger);
            case 3:
                var from = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)doer;
                var side = HoldHandsKey.SideToward(from->Position, from->Rotation, ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)other)->Position);
                return Job(Hand(side), Hand(1 - side));
            case 6: return Job(AlignPart.Mouth, AlignPart.Anus, level: oral.SetOf(doer).Lick);
            default: return null;
        }
    }

    /// <summary>(The bone update, first - with the line-ups) the pairs asked about: measured.</summary>
    private void RenderLinkPoints() {
        if(alignJobs.IsEmpty) { if(!alignSeen.IsEmpty) alignSeen.Clear(); return; }
        foreach(var (key, job) in alignJobs) {
            if(renderFrame - job.Asked > AlignAskedFrames || !ObjectAlive(key.Doer) || !ObjectAlive(key.Other)) { alignJobs.TryRemove(key, out _); alignSeen.TryRemove(key, out _); continue; }
            if(!AlignPartAt(key.Doer, job.From, job.Which, job.FromHole, out var from) || !AlignPartAt(key.Other, job.To, job.Which, job.ToHole, out var to) || !Root(key.Doer, out _, out var doerTurn, out _)) continue;
            var forward = Vector3.Transform(Vector3.UnitZ, doerTurn);
            to -= Vector3.Transform(job.Off, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(forward.X, forward.Z)));
            if(job.Level) to.Y = from.Y;
            if(float.IsFinite(from.X + from.Y + from.Z + to.X + to.Y + to.Z)) alignSeen[key] = (renderFrame, from, to);
        }
    }

    /// <summary>Where that part of them is (world), nothing of ours on it but a crouch.</summary>
    private unsafe bool AlignPartAt(nint actor, AlignPart part, int which, DpsHole? hole, out Vector3 at) {
        at = default;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(actor, out var rootAt, out var rootTurn, out var rootScale)) return false;
        var body = HandBody(actor);
        Vector3 model;
        switch(part) {
            case AlignPart.Shaft:
                if(!AlignBone(actor, body, pose, LineUpShaft(which)[0], Crouching.ShiftHips, dpsBender.BentLately(actor), out model, out _, out _)) return false;
                break;
            case AlignPart.Pussy or AlignPart.Anus:
                var spot = part == AlignPart.Pussy ? 0 : 1;
                // (the spot as it is on the bones now - and how those are turned from there to where they're drawn)
                if(hole == null || !holeSpots.World(actor, spot, hole, out var clicked, out _) || !holeSpots.World(actor, spot, dpsDefaults[spot], out var usual, out _) ||
                   !AlignBone(actor, body, pose, "j_kosi", Crouching.ShiftHips, false, out var hips, out var hipsNow, out var turned)) return false;
                Vector3 InModel(Vector3 world) => Vector3.Transform(world - rootAt, Quaternion.Inverse(rootTurn)) / rootScale;
                // (as the line-up: the body's own bone for it - moved as far as this one's spot was moved from where it comes, and
                // that from where it is on the usual body. No such bone: the spot itself)
                if(AlignBone(actor, body, pose, LineUpHole(spot)[0], Crouching.ShiftHips, false, out model, out _, out _))
                    model += Vector3.Transform(InModel(clicked + spotShifts.Hole(actor, spot, dpsDefaults[spot])) - InModel(usual), turned);
                else model = hips + Vector3.Transform(InModel(clicked) - hipsNow, turned);
                break;
            case AlignPart.Mouth:
                // (the face's own skeleton: the lips against the head, put on the head where it's drawn)
                if(!BonesCenter(actor, LineUpLips, out var lips, out _) || !AlignBone(actor, body, pose, "j_kao", Crouching.ShiftHead, false, out var head, out var headNow, out var headTurned)) return false;
                lips += spotShifts.Of(actor, 2);
                model = head + Vector3.Transform(Vector3.Transform(lips - rootAt, Quaternion.Inverse(rootTurn)) / rootScale - headNow, headTurned);
                break;
            case AlignPart.Breasts:
                if(!AlignBone(actor, body, pose, "j_mune_l", Crouching.ShiftChest, false, out var left, out _, out _) || !AlignBone(actor, body, pose, "j_mune_r", Crouching.ShiftChest, false, out var right, out _, out _)) return false;
                model = (left + right) / 2;
                if(spotShifts.Of(actor, DpsTits) is var by && by != Vector3.Zero && AlignBone(actor, body, pose, DpsBone(DpsTits), Crouching.ShiftChest, false, out _, out _, out var chestTurned))
                    model += Vector3.Transform(Vector3.Transform(by, Quaternion.Inverse(rootTurn)) / rootScale, chestTurned);
                break;
            default:
                // (the palm: between the wrist and the middle knuckle)
                var name = SideName[part == AlignPart.LeftHand ? 0 : 1];
                if(!AlignBone(actor, body, pose, "j_te_" + name, Crouching.ShiftChest, true, out var wrist, out _, out _) || !AlignBone(actor, body, pose, "j_naka_a_" + name, Crouching.ShiftChest, true, out var knuckle, out _, out _)) return false;
                model = (wrist + knuckle) / 2;
                break;
        }
        at = rootAt + Vector3.Transform(model * rootScale, rootTurn);
        return true;
    }

    /// <summary>A bone as the game posed it, moved as the crouch moves that part of them (model space); <paramref name="now"/>:
    /// where it is on the bones this moment, <paramref name="turned"/>: how it's turned from there. A pose the game didn't pose
    /// again (frozen) has last frame's changes on it still: taken off - <paramref name="afterCrouch"/>: those were made on the
    /// crouched body, so what's under them has the crouch in it.</summary>
    private unsafe bool AlignBone(nint actor, Body body, hkaPose* pose, string name, int part, bool afterCrouch, out Vector3 at, out Vector3 now, out Quaternion turned) {
        at = now = default;
        turned = Quaternion.Identity;
        var index = BoneIndex(body, pose, name);
        var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
        if(bone == null) return false;
        hkQsTransformf current = *bone, start = StartOf(body, index, current);
        now = ToVector(current.Translation);
        at = ToVector(start.Translation);
        turned = Quaternion.Normalize(TurnOf(start) * Quaternion.Conjugate(TurnOf(current)));
        if(!(afterCrouch && !Same(start, current))) { at = crouching.Moved(actor, at, part, out var crouched); turned = Quaternion.Normalize(crouched * turned); }
        return float.IsFinite(at.X + at.Y + at.Z + turned.W);
    }
}
