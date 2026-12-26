using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Turning to the phone's lens (PhoneHeadSolver.cs says how much of what): the hips with the feet left planted, the back,
// the neck and the head.
public sealed partial class Plugin {
    private readonly Dictionary<nint, float> phoneHips = ByAddress.Map<float>();      // (each phone holder's hips turned toward the lens: radians, + to the left, eased)
    private readonly Dictionary<nint, (float Yaw, float Pitch)> phoneFace = ByAddress.Map<(float Yaw, float Pitch)>();   // (...and their face, off the chest)

    /// <summary>Standing there with the legs their own: free to turn the hips. Not sat, crouched, kissing, in a DPS, carried
    /// or carrying - those have the hips themselves.</summary>
    internal bool PhoneHipsFree(nint actor) => crouching.Level(actor) <= .01f && PhoneFeetFree(actor);

    /// <summary>On their own feet: not sat, asleep, in an emote's loop, kissing, in a DPS, carried or carrying.</summary>
    private unsafe bool PhoneFeetFree(nint actor) {
        if(((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->Mode != FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.Normal) return false;
        if(kissWeight.ContainsKey(actor) || scene.Stances.Has(actor) || carryPosed.Contains(actor) || carryCarriers.Contains(actor)) return false;
        return !scene.Dps.Has(actor);
    }

    /// <summary>...crouched: the crouch key's legs don't count.</summary>
    private bool CrowdBusy(nint who, bool crouched = false, bool handsToo = true) {
        if(phoneWeight.ContainsKey(who) || kissWeight.ContainsKey(who) || !crouched && scene.Stances.Has(who) || carryPosed.Contains(who) || carryCarriers.Contains(who)) return true;
        if(scene.Dps.Has(who, handsToo)) return true;
        return scene.Mouths.Has(who);
    }

    /// <summary>The whole body turned round at the hips, and each foot put back where it was, turned a little with it.</summary>
    private unsafe void TurnHips(Body body, hkaPose* pose, int hips, float turn, HashSet<int> touched) {
        if(!Read(pose, hips, out var pivot, out _)) return;
        Span<(int Thigh, int Knee, int Foot, Vector3 KneeAt, Vector3 FootAt, Quaternion FootTurn, bool Known)> legs = stackalloc (int, int, int, Vector3, Vector3, Quaternion, bool)[2];
        for(var side = 0; side < 2; side++) {
            var s = SideName[side];
            int thigh = BoneIndex(body, pose, $"j_asi_a_{s}"), knee = BoneIndex(body, pose, $"j_asi_c_{s}"), foot = BoneIndex(body, pose, $"j_asi_d_{s}");
            var known = Read(pose, knee, out var kneeAt, out _) & Read(pose, foot, out var footAt, out var footTurn) && thigh >= 0;
            legs[side] = (thigh, knee, foot, kneeAt, footAt, footTurn, known);
        }
        RotateSubtree(body, pose, hips, pivot, Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn), touched);
        foreach(var leg in legs) {
            if(!leg.Known || !Read(pose, leg.Thigh, out var hipAt, out _)) continue;
            // (the knee over the foot, turned half of the way)
            var half = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * .5f);
            var middle = Vector3.Lerp(hipAt, leg.FootAt, .5f);
            var forward = Vector3.Transform(leg.KneeAt - pivot, half) + pivot - middle;
            var line = SafeNormal(leg.FootAt - hipAt, -Vector3.UnitY);
            forward -= line * Vector3.Dot(forward, line);
            // (a leg near straight: its knee's own way says little - ahead, half turned)
            var ahead = Vector3.Transform(Vector3.UnitZ, half);
            ReachArm(body, pose, leg.Thigh, leg.Knee, leg.Foot, leg.FootAt, forward + ahead * .06f, touched);
            if(!Read(pose, leg.Foot, out var footNow, out var footTurnNow)) continue;
            var goes = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * .2f) * leg.FootTurn;
            RotateSubtree(body, pose, leg.Foot, footNow, Quaternion.Normalize(goes * Quaternion.Inverse(footTurnNow)), touched);
        }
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
    private unsafe void FaceLens(nint actor, Body body, hkaPose* pose, int neck, int head, Vector3 lens, Quaternion chest, HashSet<int> touched, float share = 1f) {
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
        if(phoneFace.TryGetValue(actor, out var was)) {
            var k = 1 - MathF.Exp(-Math.Clamp(lastDt, 0, .1f) * 14);
            want = (was.Yaw + (want.Yaw - was.Yaw) * k, was.Pitch + (want.Pitch - was.Pitch) * k);
        }
        ByAddress.MakeRoom(phoneFace, 64, actor);
        phoneFace[actor] = want;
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
