using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

// Joint limits: the arms as we pose them (hands, carrying, kissing, dangling) never turned further than the game's own
// animations ever turn them - plus a little. Each bone's turn off its rest pose against its parent, about its own rest
// X / Y / Z (degrees), held inside the range measured over the game's emotes, dances, combat and sitting (/slappy emote
// record); past it, the bone is turned back to the edge and what hangs on it goes with it. Only bones we wrote this frame:
// the game's own animation (and anyone's animation mods) are left as they are.
public sealed partial class Plugin {
    private const float JointLimitRoom = 15f;   // (degrees past the measured range still allowed)

    private static JointLimit ShoulderLimit(int side) => JointLimits.Measured(side == 0 ? "j_ude_a_l" : "j_ude_a_r")!.Value;

    // ArmPlacer already limits the elbow and wrist. Holding them back again fought the hand's turn every frame.
    private static readonly string[] JointLimitTable = ["j_sako_l", "j_sako_r", "j_ude_a_l", "j_ude_a_r"];

    private readonly HashSet<nint> jointLimitActors = new(2048);
    private int jointLimitLogged;
    private DateTime jointLimitLoggedAt;

    /// <summary>The bone update, after all the arms are posed: each one we posed held inside its joints' ranges.</summary>
    private unsafe void ApplyJointLimits() {
        jointLimitActors.Clear();
        foreach(var a in Followed) jointLimitActors.Add(a);
        scene.AddCarriedTo(jointLimitActors);
        scene.AddCarriersTo(jointLimitActors);
        foreach(var a in scene.Posed.Who) jointLimitActors.Add(a);
        if(SelfActor() is { } me) jointLimitActors.Add(me.Address);
        foreach(var actor in jointLimitActors) {
            if(actor == 0 || !ObjectAlive(actor)) continue;
            // (and what Customize+ & co do is measured against the arms as held back - else that's taken for theirs, and undone)
            try { if(JointLimitsOne(actor) && Follows(actor)) RecordPre(actor); }
            catch(Exception ex) { Log.Warning($"[limits] {ex}"); }
        }
    }

    private unsafe bool JointLimitsOne(nint actor) {
        var held = false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        var hand = HandBody(actor);
        var other = BodyFor(actor);
        var parents = pose->Skeleton->ParentIndices;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(parents.Length, pose->Skeleton->ReferencePose.Length));
        // (the collarbones first: each shoulder from where its parent was left)
        foreach(var name in JointLimitTable) {
            var index = BoneIndex(hand, pose, name);
            if(index < 0 || index >= count) continue;
            int parent = parents[index];
            if(parent < 0 || parent >= count) continue;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            var up = BoneAt(pose, parent, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null || up == null) continue;
            // (only what we posed this frame - the game's own, and animation mods', left be)
            var ours = (hand.Last.TryGetValue(index, out var w1) && w1.Valid && Same(*bone, w1.Result)) ||
                       (other.Last.TryGetValue(index, out var w2) && w2.Valid && Same(*bone, w2.Result)) ||
                       (looseWritten.TryGetValue(pose, index, out var w3) && w3.Valid && Same(*bone, w3.Result));
            if(!ours) continue;
            // (an arm the hands reached with this frame: left to the reach - held back after, the hand was thrown off its
            // spot, reached for it again next frame and was held back again: it jumped about. Its elbow and wrist are held
            // in the reach itself)
            if(scene.Posed.Has(actor, index)) continue;
            // (an elbow swung by hand, the arm left so since: within its own ranges already)
            if(ArmSide(name) is var armSide and >= 0 && freeArms.FreeArmStillSwung(actor, armSide, index, hand, pose)) continue;
            var turn = Quaternion.Normalize(TurnOf(*bone));
            var upTurn = Quaternion.Normalize(TurnOf(*up));
            var rest = Quaternion.Normalize(TurnOf(pose->Skeleton->ReferencePose[index]));
            var local = Quaternion.Inverse(upTurn) * turn;
            if(JointLimits.Measured(name) is not { } limit || !JointLimits.ClampLocal(rest, local, limit, JointLimitRoom, out var kept)) continue;
            var want = Quaternion.Normalize(upTurn * kept);
            var by = Quaternion.Normalize(want * Quaternion.Inverse(turn));
            var at = ToVector(bone->Translation);
            if(!float.IsFinite(by.LengthSquared() + at.LengthSquared())) continue;
            TurnLimitedArm(pose, index, at, by, hand, other);
            held = true;
            if(LoggingOn) {
                var now = DateTime.UtcNow;
                if((now - jointLimitLoggedAt).TotalSeconds > 1) { jointLimitLoggedAt = now; jointLimitLogged = 0; }
                if(jointLimitLogged++ < 6) {
                    var vec = JointLimits.Angles(rest, local);
                    var inside = JointLimits.Angles(rest, kept);
                    Log.Trace("limits", $"{(SelfActor() is { } self && self.Address == actor ? "you" : "them")}: {name} held back from twist {vec.X:0} bend <{vec.Y:0}, {vec.Z:0}> to twist {inside.X:0} bend <{inside.Y:0}, {inside.Z:0}> degrees");
                }
            }
        }
        return held;
    }

    // Parents come first. Remember each write while we still have the old bone, so a frozen pose starts from the same base.
    private static unsafe void TurnLimitedArm(PoseView pose, int root, Vector3 at, Quaternion by, Body hand, Body other) {
        var parents = pose.Skeleton->ParentIndices;
        var count = Math.Min(parents.Length, pose.Skeleton->Bones.Length);
        Span<bool> below = stackalloc bool[count];   // (Pose admits at most 4096 bones)
        for(var i = root; i < count; i++) {
            var parent = parents[i];
            below[i] = i == root || parent >= root && parent < i && below[parent];
            if(!below[i]) continue;
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) continue;
            var was = *bone;
            *bone = Moved(was, at, at, by, 1);
            Renote(hand, i, was, *bone);
            if(!ReferenceEquals(other, hand)) Renote(other, i, was, *bone);
            if(!pose.Copied && looseWritten.TryGetValue(pose.Live, i, out var lw) && lw.Valid && Same(was, lw.Result))
                looseWritten[pose.Live, i] = lw with { Result = *bone };
        }

        static void Renote(Body body, int i, hkQsTransformf was, hkQsTransformf now) {
            if(body.Last.TryGetValue(i, out var w) && w.Valid && Same(was, w.Result)) body.Last[i] = w with { Result = now };
        }
    }
}
