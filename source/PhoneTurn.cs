using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Turning to the phone's lens (PhoneHeadSolver.cs says how much of what): the hips with the feet left planted, the back,
// the neck and the head.
internal sealed partial class PhoneBodies {
    /// <summary>Standing there with the legs their own: free to turn the hips. Not sat, crouched, kissing, in a DPS, carried
    /// or carrying - those have the hips themselves.</summary>
    internal bool PhoneHipsFree(nint actor) => crouching.Level(actor) <= .01f && PhoneFeetFree(actor);

    /// <summary>On their own feet: not sat, asleep, in an emote's loop, kissing, in a DPS, carried or carrying.</summary>
    internal unsafe bool PhoneFeetFree(nint actor) {
        if(((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->Mode != FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.Normal) return false;
        if(kissed(actor) || scene.Stances.Has(actor) || scene.InCarryPose(actor)) return false;
        return !scene.Dps.Has(actor);
    }

    /// <summary>...crouched: the crouch key's legs don't count.</summary>
    internal bool CrowdBusy(nint who, bool crouched = false, bool handsToo = true) {
        if(InPhonePose(who) || kissed(who) || !crouched && scene.Stances.Has(who) || scene.InCarryPose(who)) return true;
        if(scene.Dps.Has(who, handsToo)) return true;
        return scene.Mouths.Has(who);
    }

    private readonly Dictionary<nint, (float Yaw, float Pitch)> crowdFaces = ByAddress.Map<(float, float)>();

    internal (float Yaw, float Pitch)? FaceTurn(nint who) {
        if(holders.TryGetValue(who, out var holder)) return holder.Face;
        return crowdFaces.TryGetValue(who, out var face) ? face : null;
    }

    internal void NoteFaceTurn(nint who, (float Yaw, float Pitch) face) {
        if(holders.TryGetValue(who, out var holder)) holder.Face = face;
        else {
            ByAddress.MakeRoom(crowdFaces, 64, who);
            crowdFaces[who] = face;
        }
    }

    internal void ForgetCrowdFace(nint who) => crowdFaces.Remove(who);
}

internal sealed partial class PhonePoser {
    /// <summary>The whole body turned round at the hips, and each foot put back where it was, turned a little with it.</summary>
    internal unsafe bool TurnHips(Body body, hkaPose* pose, int hips, float turn, HashSet<int> touched) {
        // A turn easing out can outlast the frame the legs were free.
        if(Lowered(body.Actor, hips) || scene.Posed.Has(body.Actor, hips) || PhoneBodyTaken(body.Actor)) return false;
        if(pose->Skeleton == null || pose->Skeleton->Bones.Length is <= 0 or > 4096) return false;
        using var lent = Spare.Array(pose->Skeleton->Bones.Length, out MotionTransform[] model);
        var reach = StanceReach.Read(body, pose, ref model);
        if(!reach.Frame(MotionTransform.Identity, 1).Valid) return false;
        var names = BoneNames(body, pose);
        var pivot = model[hips].Position;
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn);
        var half = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * .5f);
        var toes = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * .2f);
        FootTarget Pin(string knee, string foot) {
            var ankle = model[names[foot]];
            // Halfway round, a little ahead so a straight leg still has a way to bend.
            var ahead = model[names[knee]].Position + Vector3.UnitZ * .06f;
            return new(ankle.Position, toes * ankle.Rotation, pivot + Vector3.Transform(ahead - pivot, half) - ankle.Position);
        }

        // Try the turn about n_hara in the actor's axes. Both feet have to fit before the live pose changes.
        var frame = reach.Frame(new(pivot - Vector3.Transform(pivot, yaw), yaw, Vector3.One), 1,
            Pin("j_asi_b_l", "j_asi_d_l"), Pin("j_asi_b_r", "j_asi_d_r"));
        Span<ReachMove> moves = stackalloc ReachMove[BodyReach.LegMoves];
        var result = BodyReach.PlaceHips(frame, pivot, moves);
        if(!result.Found) return false;
        reach.Put(moves[..result.MoveCount], touched);
        RotateSubtree(body, pose, hips, pivot, yaw, touched);
        return true;
    }

    // (where the eyes are off the head's joint, at rest: each face's own)
    private unsafe Vector3 PhoneEyes(nint actor) {
        var usual = new Vector3(0, .032f, .04f);
        var face = FacePose(actor);
        if(face == null || face->Skeleton == null) return usual;
        var rig = Skeletons.Of(face);
        if(rig.EyesAt is { } known) return known;
        var bones = face->Skeleton->Bones;
        int head = -1, left = -1, right = -1;
        for(var i = 0; i < bones.Length; i++) switch(bones[i].Name.String) { case "j_kao": head = i; break; case "j_f_eye_l": left = i; break; case "j_f_eye_r": right = i; break; }
        var found = usual;
        if(head >= 0 && left >= 0 && right >= 0) {
            var rest = RestTransform(face, head);
            var between = (RestTransform(face, left).At + RestTransform(face, right).At) * .5f - rest.At;
            // (only if it's where eyes are)
            if(between.Y is > 0 and < .15f && between.Z is > 0 and < .15f && MathF.Abs(between.X) < .02f) found = between with { X = 0 };
        }
        rig.EyesAt = found;
        return found;
    }

    /// <summary>The neck and the head turned, off the chest as it's been left, for the face to be square to the lens.</summary>
    internal unsafe void FaceLens(nint actor, Body body, hkaPose* pose, int neck, int head, Vector3 lens, Quaternion chest, HashSet<int> touched, float share = 1f) {
        if(!Read(pose, head, out var headAt, out _)) return;
        var eyes = PhoneEyes(actor);
        var toChest = Quaternion.Inverse(chest);
        (float Yaw, float Pitch) Want(Vector3 from) {
            var (yaw, pitch, sure) = PhoneHeadSolver.Facing(Vector3.Transform(lens - from, toChest), eyes);
            return PhoneHeadSolver.Head(yaw * sure, pitch);
        }
        var want = Want(headAt);
        if(neck >= 0 && Read(pose, neck, out var neckAt, out var neckTurn)) {
            // (the neck carries the head's joint along: once round to see where that ends up)
            var neckGoes = Quaternion.Normalize(chest * PhoneHeadSolver.Neck(want.Yaw, want.Pitch) * RestTurn(pose, neck));
            want = Want(neckAt + Vector3.Transform(headAt - neckAt, neckGoes * Quaternion.Inverse(neckTurn)));
        }
        // (eased: a lens going over the top, a side it's on changing - no snap)
        if(phoneBodies.FaceTurn(actor) is { } was) {
            var k = 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 14);
            want = (was.Yaw + (want.Yaw - was.Yaw) * k, was.Pitch + (want.Pitch - was.Pitch) * k);
        }
        phoneBodies.NoteFaceTurn(actor, want);
        if(share <= .001f) return;   // (a kiss, a DPS has the head)
        Quaternion Some(Quaternion turn) => share >= .999f ? turn : Quaternion.Slerp(Quaternion.Identity, turn, share);
        if(neck >= 0 && Read(pose, neck, out var pivot, out var neckNow))
            RotateSubtree(body, pose, neck, pivot, Some(Quaternion.Normalize(chest * PhoneHeadSolver.Neck(want.Yaw, want.Pitch) * RestTurn(pose, neck) * Quaternion.Inverse(neckNow))), touched);
        if(Read(pose, head, out var at, out var headNow))
            RotateSubtree(body, pose, head, at, Some(Quaternion.Normalize(chest * PhoneHeadSolver.Turn(want.Yaw, want.Pitch) * RestTurn(pose, head) * Quaternion.Inverse(headNow))), touched);
    }
}

internal sealed partial class Rig {
    internal Vector3? EyesAt;                                               // (off the head's joint: PhoneEyes)
}
