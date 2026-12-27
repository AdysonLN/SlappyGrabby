using System;
using System.Collections.Generic;
using System.Numerics;
using Ape.Posing;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>The arms as we pose them (hands, carrying, kissing, dangling) never turned further than the game's own animations ever turn them - plus
/// a little. The ranges and what's left inside them are APE's (JointLimits: measured with /slappy emote record); past it, the bone is turned back to the
/// edge here, and what hangs on it goes with it. Only bones we wrote this frame: the game's own animation (and anyone's animation mods) are left as they are.</summary>
internal sealed class ArmsHeldBack(Scene scene, FreeArms freeArms) {
    /// <summary>Degrees past the measured range still allowed.</summary>
    internal const float Room = 15f;

    // (in this order: the collarbone first - each from where its parent's been left)
    // (not the elbow or the wrist here: our arms roll the hand mostly with the forearm - the game twists a helper bone -
    // and the hands' posing holds its own wrist and elbow back (APE: ArmPlacer). Here, held back after, they fought
    // the hand's own turn every frame: the arm shook)
    private static readonly (string Bone, JointLimit Limit)[] held = Array.ConvertAll(new[] { "j_sako_l", "j_sako_r", "j_ude_a_l", "j_ude_a_r" },
        bone => (bone, JointLimits.Measured(bone)!.Value));

    private readonly HashSet<nint> actors = new();
    private readonly HashSet<int> touched = new();
    private int logged;
    private DateTime loggedAt;

    /// <summary>The bone update, after all the arms are posed: each one we posed held inside its joints' ranges.</summary>
    internal void Apply() {
        actors.Clear();
        foreach(var a in Followed) actors.Add(a);
        scene.AddCarriedTo(actors);
        scene.AddCarriersTo(actors);
        foreach(var a in scene.Posed.Who) actors.Add(a);
        if(SelfActor() is { } me) actors.Add(me.Address);
        foreach(var actor in actors) {
            if(actor == 0 || !ObjectAlive(actor)) continue;
            // (and what Customize+ & co do is measured against the arms as held back - else that's taken for theirs, and undone)
            try { if(HoldBack(actor) && Follows(actor)) RecordPre(actor); }
            catch(Exception ex) { Log.Warning($"[limits] {ex}"); }
        }
    }

    /// <summary>One's arms. True: one of them was turned too far.</summary>
    private unsafe bool HoldBack(nint actor) {
        var any = false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        var hand = HandBody(actor);
        var other = BodyFor(actor);
        var parents = pose->Skeleton->ParentIndices;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        foreach(var (name, limit) in held) {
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
            if(ArmOrHandSide(name) is var armSide and >= 0 && freeArms.FreeArmStillSwung(actor, armSide, index, hand, pose)) continue;
            var turn = Quaternion.Normalize(new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
            var upTurn = Quaternion.Normalize(new Quaternion(up->Rotation.X, up->Rotation.Y, up->Rotation.Z, up->Rotation.W));
            var r = pose->Skeleton->ReferencePose[index].Rotation;
            var rest = Quaternion.Normalize(new Quaternion(r.X, r.Y, r.Z, r.W));
            var local = Quaternion.Inverse(upTurn) * turn;
            if(!JointLimits.ClampLocal(rest, local, limit, Room, out var kept)) continue;
            any = true;
            // (back to the edge, round its own joint, what hangs on it along)
            var want = Quaternion.Normalize(upTurn * kept);
            var by = Quaternion.Normalize(want * Quaternion.Inverse(turn));
            if(!float.IsFinite(by.W + by.X + by.Y + by.Z)) continue;
            var at = ToVector(bone->Translation);
            // (what's been written on these bones noted as it is now - so it isn't taken for new animation next frame)
            var before = new Dictionary<int, hkQsTransformf>();
            foreach(var i in Subtree(hand, pose, index)) { var b = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate); if(b != null) before[i] = *b; }
            touched.Clear();
            RotateSubtree(hand, pose, index, at, by, touched);
            foreach(var (i, was) in before) {
                var b = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(b == null) continue;
                Renote(hand, i, was, *b);
                if(!ReferenceEquals(other, hand)) Renote(other, i, was, *b);
                if(looseWritten.TryGetValue(pose, i, out var lw) && lw.Valid && Same(was, lw.Result)) looseWritten[pose, i] = lw with { Result = *b };
            }
            if(LoggingOn) {
                var now = DateTime.UtcNow;
                if((now - loggedAt).TotalSeconds > 1) { loggedAt = now; logged = 0; }
                if(logged++ < 6) {
                    var (vec, inside) = (JointLimits.Angles(rest, local), JointLimits.Angles(rest, kept));
                    Log.Trace("limits", $"{(SelfActor() is { } self && self.Address == actor ? "you" : "them")}: {name} held back from twist {vec.X:0} bend <{vec.Y:0}, {vec.Z:0}> to twist {inside.X:0} bend <{inside.Y:0}, {inside.Z:0}> degrees");
                }
            }
        }
        return any;

        static void Renote(Body body, int i, hkQsTransformf was, hkQsTransformf now) {
            if(body.Last.TryGetValue(i, out var w) && w.Valid && Same(was, w.Result)) body.Last[i] = w with { Result = now };
        }
    }
}
