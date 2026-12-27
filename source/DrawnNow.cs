using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Playback.Control.Default;

namespace GrabbySlappy;

/// <summary>Somebody as the game draws them this moment: their model, the animations on it, where their bones are. Asked each time, nothing kept.</summary>
internal static class DrawnNow {
    /// <summary>Their model drawn now (0: none).</summary>
    internal static unsafe nint DrawOf(nint actor) => actor == 0 ? 0 : (nint)((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)actor)->DrawObject;

    internal static unsafe List<nint> AnimationControls(nint actor, bool includeEasedOut = false) {
        var result = new List<nint>();
        if(actor == 0) return result;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return result;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount > 64) return result;
        for(var p = 0; p < skeleton->PartialSkeletonCount; p++)
            for(var bank = 0; bank < 2; bank++) {
                var animated = skeleton->PartialSkeletons[p].GetHavokAnimatedSkeleton(bank);
                if(animated == null) continue;
                for(var i = 0; i < animated->AnimationControls.Length; i++) {
                    var c = animated->AnimationControls[i].Value;
                    if(c == null || c->hkaAnimationControl.Binding.ptr == null || c->hkaAnimationControl.Binding.ptr->Animation.ptr == null) continue;
                    if(!includeEasedOut && c->EaseStatus == hkaDefaultAnimationControl.EaseStatusEnum.EasedOut) continue;
                    if(!result.Contains((nint)c)) result.Add((nint)c);
                }
            }
        return result;
    }

    /// <summary>The middle of these bones (world) - as the game posed them - and which way the character faces.</summary>
    internal static unsafe bool BonesCenter(nint actor, string[] names, out Vector3 center, out float yaw) {
        center = Vector3.Zero;
        yaw = 0;
        if(actor == 0) return false;
        var draw = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)actor)->GameObject.DrawObject;
        if(draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase) return false;
        var skeleton = ((CharacterBase*)draw)->Skeleton;
        if(skeleton == null || skeleton->PartialSkeletons == null || skeleton->PartialSkeletonCount > 64) return false;
        var transform = skeleton->Transform;
        Quaternion rotation = transform.Rotation;
        var forward = Vector3.Transform(Vector3.UnitZ, rotation);
        yaw = MathF.Atan2(forward.X, forward.Z);
        if(!float.IsFinite(yaw)) return false;
        foreach(var name in names) {
            var found = false;
            for(var p = 0; p < skeleton->PartialSkeletonCount && !found; p++) {
                var pose = skeleton->PartialSkeletons[p].GetHavokPose(0);
                if(pose == null || pose->Skeleton == null || pose->Skeleton->Bones.Length > 4096) continue;
                var bones = pose->Skeleton->Bones;
                for(var i = 0; i < bones.Length; i++) {
                    if(bones[i].Name.String != name) continue;
                    if(i >= pose->ModelPose.Length) return false;
                    var t = pose->ModelPose[i].Translation;
                    center += (Vector3)transform.Position + Vector3.Transform(new Vector3(t.X, t.Y, t.Z) * (Vector3)transform.Scale, rotation);
                    found = true;
                    break;
                }
            }
            if(!found) return false;
        }
        center /= names.Length;
        return names.Length > 0 && float.IsFinite(center.X) && float.IsFinite(center.Y) && float.IsFinite(center.Z);
    }

    /// <summary>The animation that's leading on them (the most weight): where it is and how long it is (seconds).</summary>
    internal static unsafe hkaDefaultAnimationControl* TimelineBase(nint actor, out float time, out float length) {
        time = length = 0;
        hkaDefaultAnimationControl* best = null;
        var bestWeight = -1f;
        foreach(var pointer in AnimationControls(actor)) {
            var c = (hkaDefaultAnimationControl*)pointer;
            if(c->EaseStatus == hkaDefaultAnimationControl.EaseStatusEnum.EasingOut) continue;
            var duration = c->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration;
            if(!float.IsFinite(duration) || duration <= 0) continue;
            var weight = c->hkaAnimationControl.Weight * c->MasterWeight + duration * 0.001f;
            if(weight > bestWeight) { bestWeight = weight; best = c; }
        }
        if(best == null) return null;
        length = best->hkaAnimationControl.Binding.ptr->Animation.ptr->Duration;
        time = best->hkaAnimationControl.LocalTime;
        return best;
    }

    /// <summary>Every animation on them back to its start (what's fading out left as it is).</summary>
    internal static unsafe void RestartAnimations(nint actor) {
        if(actor == 0 || !Presence.Has(actor)) return;
        foreach(var pointer in AnimationControls(actor)) {
            var control = (hkaDefaultAnimationControl*)pointer;
            if(control->EaseStatus == hkaDefaultAnimationControl.EaseStatusEnum.EasingOut || control->PlaybackSpeed <= 0) continue;
            control->hkaAnimationControl.LocalTime = 0f;
        }
    }
}
