using System;
using System.Collections.Generic;
using System.Numerics;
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

    // (measured - twist round the bone's own X: min, max; the bend left over about Y and Z: min, max)
    private static readonly (string Bone, float TwistMin, float TwistMax, Vector2 BendMin, Vector2 BendMax)[] JointLimitTable = {
        ("j_sako_l", -4.7f, 8.3f, new(-32.3f, -10.8f), new(26f, 47.2f)),
        ("j_sako_r", -9.8f, 10.3f, new(-35.4f, -21.2f), new(28.8f, 44.4f)),
        ("j_ude_a_l", -123.1f, 96.7f, new(-85.1f, -116.9f), new(55.4f, 67.2f)),
        ("j_ude_a_r", -107.8f, 135.2f, new(-70.1f, -104.6f), new(85.8f, 68.9f)),
        // (not the elbow or the wrist here: our arms roll the hand mostly with the forearm - the game twists a helper bone -
        // and the hands' posing holds its own wrist back; both are held in the posing itself instead: the elbow never folds
        // past the game's most (ElbowNearest), the wrist never bends past it (Hands.cs). Here, held back after, they fought
        // the hand's own turn every frame: the arm shook)
    };

    /// <summary>How far (degrees) a bone's turned past its range and <paramref name="room"/> - its twist or its bend,
    /// whichever's further out; 0 inside. For the hands: a reach that takes the shoulder past it is let go of for now.</summary>
    private static unsafe float JointOver(Body body, hkaPose* pose, string name, float room) {
        var entry = Array.FindIndex(JointLimitTable, e => e.Bone == name);
        if(entry < 0 || pose == null || pose->Skeleton == null) return 0f;
        var index = BoneIndex(body, pose, name);
        if(index < 0 || index >= pose->Skeleton->ReferencePose.Length) return 0f;
        int parent = pose->Skeleton->ParentIndices[index];
        if(parent < 0 || !Read(pose, index, out _, out var turn) || !Read(pose, parent, out _, out var upTurn)) return 0f;
        var r = pose->Skeleton->ReferencePose[index].Rotation;
        return JointOverTurn(entry, Quaternion.Normalize(new Quaternion(r.X, r.Y, r.Z, r.W)), upTurn, turn, room);
    }

    /// <summary><see cref="JointOver"/> for a turn not posed yet: the bone (<paramref name="entry"/> in the table) at model turn
    /// <paramref name="turn"/> under a parent at <paramref name="upTurn"/>, its rest (local) turn <paramref name="rest"/>.</summary>
    private static float JointOverTurn(int entry, Quaternion rest, Quaternion upTurn, Quaternion turn, float room) {
        var (_, twistMin, twistMax, bendMin, bendMax) = JointLimitTable[entry];
        var off = Quaternion.Normalize(Quaternion.Inverse(rest) * Quaternion.Inverse(upTurn) * turn);
        if(off.W < 0) off = Quaternion.Negate(off);
        var twistQ = new Quaternion(off.X, 0f, 0f, off.W);
        if(twistQ.LengthSquared() < 1e-10f) return 0f;
        twistQ = Quaternion.Normalize(twistQ);
        var twist = 2f * MathF.Atan2(twistQ.X, twistQ.W) * 180f / MathF.PI;
        if(twist > 180f) twist -= 360f;
        if(twist < -180f) twist += 360f;
        var bendQ = Quaternion.Normalize(off * Quaternion.Inverse(twistQ));
        if(bendQ.W < 0) bendQ = Quaternion.Negate(bendQ);
        var bendAngle = 2f * MathF.Acos(Math.Clamp(bendQ.W, -1f, 1f));
        var bs = MathF.Sqrt(MathF.Max(1f - bendQ.W * bendQ.W, 0f));
        var bend = (bs > 1e-6f ? new Vector3(bendQ.X, bendQ.Y, bendQ.Z) / bs * bendAngle : Vector3.Zero) * (180f / MathF.PI);
        static float Past(float v, float lo, float hi) => v < lo ? lo - v : v > hi ? v - hi : 0f;
        var over = MathF.Max(Past(twist, twistMin - room, twistMax + room), MathF.Max(Past(bend.Y, bendMin.X - room, bendMax.X + room), Past(bend.Z, bendMin.Y - room, bendMax.Y + room)));
        return float.IsFinite(over) ? over : 0f;
    }

    /// <summary>How near and far a wrist may be from its shoulder, for an arm of these two lengths (pose units): false for
    /// an arm read wrong - a skeleton mid-redraw reads bones kilometres long, and "nearest" came out past "furthest".</summary>
    private static bool ArmRange(float upper, float fore, float reachShare, out float near, out float far) {
        far = (upper + fore) * reachShare;
        near = 0f;
        if(!float.IsFinite(upper) || !float.IsFinite(fore) || upper < 0.02f || fore < 0.02f || upper > ArmBoneMost || fore > ArmBoneMost) return false;
        near = MathF.Min(ElbowNearest(upper, fore), far);
        return true;
    }
    private const float ArmBoneMost = 2f;   // (longer than this, an arm bone was read wrong)

    /// <summary>The nearest a wrist may come to its shoulder: the elbow folded no further than the game's own arms ever
    /// fold it (138 degrees) and a little.</summary>
    private static float ElbowNearest(float upper, float fore) {
        const float mostFold = (138f + 10f) * MathF.PI / 180f;
        var inside = MathF.PI - mostFold;   // (the angle between the two halves of the arm at the elbow)
        var near = MathF.Sqrt(MathF.Max(upper * upper + fore * fore - 2f * upper * fore * MathF.Cos(inside), 0f));
        return MathF.Max(near, MathF.Abs(upper - fore) + 0.001f);
    }

    private readonly HashSet<nint> jointLimitActors = new();
    private readonly HashSet<int> jointLimitTouched = new();
    private int jointLimitLogged;
    private DateTime jointLimitLoggedAt;

    /// <summary>The bone update, after all the arms are posed: each one we posed held inside its joints' ranges.</summary>
    private unsafe void ApplyJointLimits() {
        jointLimitActors.Clear();
        foreach(var a in deltaActors) jointLimitActors.Add(a);
        foreach(var a in carryPosed) jointLimitActors.Add(a);
        foreach(var a in carryCarriers) jointLimitActors.Add(a);
        foreach(var a in handsPosedNow.Keys) jointLimitActors.Add(a);
        if(SelfActor() is { } me) jointLimitActors.Add(me.Address);
        foreach(var actor in jointLimitActors) {
            if(actor == 0 || !ObjectAlive(actor)) continue;
            // (and what Customize+ & co do is measured against the arms as held back - else that's taken for theirs, and undone)
            try { if(JointLimitsOne(actor) && Array.IndexOf(deltaActors, actor) >= 0) RecordPre(actor); }
            catch(Exception ex) { if(LoggingOn) Log.Warning($"[limits] {ex.Message}"); }
        }
    }

    private unsafe bool JointLimitsOne(nint actor) {
        var held = false;
        var pose = Pose(actor, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return false;
        var hand = HandBody(actor);
        var other = BodyFor(actor);
        var parents = pose->Skeleton->ParentIndices;
        var count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), pose->Skeleton->ReferencePose.Length);
        // (in this order: the collarbone first, the hand last - each from where its parent's been left)
        foreach(var (name, twistMin, twistMax, bendMin, bendMax) in JointLimitTable) {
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
                       (looseWritten.TryGetValue(((nint)pose, index), out var w3) && w3.Valid && Same(*bone, w3.Result));
            if(!ours) continue;
            // (an arm the hands reached with this frame: left to the reach - held back after, the hand was thrown off its
            // spot, reached for it again next frame and was held back again: it jumped about. Its elbow and wrist are held
            // in the reach itself)
            if(handsPosedNow.TryGetValue(actor, out var handsPosed) && handsPosed.Contains(index)) continue;
            var turn = Quaternion.Normalize(new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W));
            var upTurn = Quaternion.Normalize(new Quaternion(up->Rotation.X, up->Rotation.Y, up->Rotation.Z, up->Rotation.W));
            var r = pose->Skeleton->ReferencePose[index].Rotation;
            var rest = Quaternion.Normalize(new Quaternion(r.X, r.Y, r.Z, r.W));
            var off = Quaternion.Normalize(Quaternion.Inverse(rest) * Quaternion.Inverse(upTurn) * turn);
            if(off.W < 0) off = Quaternion.Negate(off);
            // (split as measured: the twist round X, the bend left over)
            var twistQ = new Quaternion(off.X, 0f, 0f, off.W);
            if(twistQ.LengthSquared() < 1e-10f) continue;
            twistQ = Quaternion.Normalize(twistQ);
            var twist = 2f * MathF.Atan2(twistQ.X, twistQ.W) * 180f / MathF.PI;
            if(twist > 180f) twist -= 360f;
            if(twist < -180f) twist += 360f;
            var bendQ = Quaternion.Normalize(off * Quaternion.Inverse(twistQ));
            if(bendQ.W < 0) bendQ = Quaternion.Negate(bendQ);
            var bendAngle = 2f * MathF.Acos(Math.Clamp(bendQ.W, -1f, 1f));
            var bs = MathF.Sqrt(MathF.Max(1f - bendQ.W * bendQ.W, 0f));
            var bendVec = (bs > 1e-6f ? new Vector3(bendQ.X, bendQ.Y, bendQ.Z) / bs * bendAngle : Vector3.Zero) * (180f / MathF.PI);
            var room = JointLimitRoom;
            var twistIn = Math.Clamp(twist, twistMin - room, twistMax + room);
            var bendIn = new Vector2(Math.Clamp(bendVec.Y, bendMin.X - room, bendMax.X + room), Math.Clamp(bendVec.Z, bendMin.Y - room, bendMax.Y + room));
            var vec = new Vector3(twist, bendVec.Y, bendVec.Z);
            var inside = new Vector3(twistIn, bendIn.X, bendIn.Y);
            if(!float.IsFinite(inside.X + inside.Y + inside.Z) || Vector3.DistanceSquared(inside, vec) < 0.01f) continue;
            held = true;
            // (back to the edge: the bend, then the twist - round its own joint, what hangs on it along)
            var bendHeld = new Vector3(0f, bendIn.X, bendIn.Y);
            var bendHeldAngle = bendHeld.Length() * MathF.PI / 180f;
            var bendHeldQ = bendHeldAngle > 1e-6f ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(bendHeld), bendHeldAngle) : Quaternion.Identity;
            var heldOff = Quaternion.Normalize(bendHeldQ * Quaternion.CreateFromAxisAngle(Vector3.UnitX, twistIn * MathF.PI / 180f));
            var want = Quaternion.Normalize(upTurn * rest * heldOff);
            var by = Quaternion.Normalize(want * Quaternion.Inverse(turn));
            if(!float.IsFinite(by.W + by.X + by.Y + by.Z)) continue;
            var at = ToVector(bone->Translation);
            // (what's been written on these bones noted as it is now - so it isn't taken for new animation next frame)
            var before = new Dictionary<int, hkQsTransformf>();
            foreach(var i in Subtree(hand, pose, index)) { var b = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate); if(b != null) before[i] = *b; }
            jointLimitTouched.Clear();
            RotateSubtree(hand, pose, index, at, by, jointLimitTouched);
            foreach(var (i, was) in before) {
                var b = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
                if(b == null) continue;
                Renote(hand, i, was, *b);
                if(!ReferenceEquals(other, hand)) Renote(other, i, was, *b);
                if(looseWritten.TryGetValue(((nint)pose, i), out var lw) && lw.Valid && Same(was, lw.Result)) looseWritten[((nint)pose, i)] = lw with { Result = *b };
            }
            if(LoggingOn) {
                var now = DateTime.UtcNow;
                if((now - jointLimitLoggedAt).TotalSeconds > 1) { jointLimitLoggedAt = now; jointLimitLogged = 0; }
                if(jointLimitLogged++ < 6)
                    Log.Warning(FormattableString.Invariant($"[limits] {(SelfActor() is { } self && self.Address == actor ? "you" : "them")}: {name} held back from twist {vec.X:0} bend <{vec.Y:0}, {vec.Z:0}> to twist {inside.X:0} bend <{inside.Y:0}, {inside.Z:0}> degrees"));
            }
        }
        return held;

        static void Renote(Body body, int i, hkQsTransformf was, hkQsTransformf now) {
            if(body.Last.TryGetValue(i, out var w) && w.Valid && Same(was, w.Result)) body.Last[i] = w with { Result = now };
        }
    }
}
