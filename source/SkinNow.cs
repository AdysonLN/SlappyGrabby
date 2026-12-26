using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;

namespace GrabbySlappy;

/// <summary>What moves a body only as it's drawn, for whoever asks off the bone update.</summary>
internal sealed class SkinMoves {
    /// <summary>What takes a bone of another of their skeletons (the hair's, the face's, a tail's) to where the body as drawn has the one it hangs on.</summary>
    internal unsafe delegate Matrix4x4 HungShift(nint actor, hkaPose* hung);
    /// <summary>A crouch has moved them just now, and what it did to that bone of another of their skeletons.</summary>
    internal required Func<nint, bool> Crouched { get; init; }
    internal required Func<nint, string, Matrix4x4> CrouchedHung { get; init; }
    /// <summary>A phone has turned them, and how they're drawn is measured.</summary>
    internal required Func<nint, bool> PhoneDrawn { get; init; }
    internal required HungShift PhoneHung { get; init; }
}

/// <summary>Where a skin is right now. Each of its bones is read once a frame, by whoever asks first, and kept for the rest of it: whoever poses a
/// body after that says so (Forget), or what's asked next is still where it was. A point goes with its bones as posed this frame (springs, the hand's
/// bend...), times what Customize+ &amp; co did to each of them after us (measured last frame: the bone as we left it against as it's drawn). That's on
/// the body's own record (Body), there once whoever asks: the static half of this.</summary>
internal sealed unsafe class SkinNow(SkinMoves moves) {
    private const int SkinsKept = 4;   // (somebody's at once: the one they have, and those a hold is still on since they changed)

    private sealed class Kept(List<string> bones) {
        public readonly List<string> Bones = bones;   // (the skin's own list: that's how it's known. Not the skin itself, that would keep it)
        public readonly int[] Frame = Forgotten(bones.Count);
        public readonly Matrix4x4[] Now = new Matrix4x4[bones.Count];   // (each bone's rest-to-now transform)
        public readonly bool[] Found = new bool[bones.Count];
        private static int[] Forgotten(int count) { var all = new int[count]; Array.Fill(all, -1); return all; }
    }

    private readonly Dictionary<nint, List<Kept>> kept = ByAddress.Map<List<Kept>>();
    private (nint Actor, Kept Of)? last;   // (asked for thousands of points in a row)

    /// <summary>What's known of that skin on them.</summary>
    private Kept Of(nint actor, SkinCloud cloud) {
        if(last is { } had && had.Actor == actor && had.Of.Bones == cloud.BoneNames) return had.Of;
        if(!kept.TryGetValue(actor, out var theirs)) kept[actor] = theirs = new();
        Kept? its = null;
        foreach(var one in theirs) if(one.Bones == cloud.BoneNames) its = one;   // (no Find: what it's told would be made anew for every point asked for)
        if(its == null) {
            if(theirs.Count == SkinsKept) theirs.RemoveAt(0);
            theirs.Add(its = new(cloud.BoneNames));
        }
        last = (actor, its);
        return its;
    }

    /// <summary>They've been posed since: read again when next asked for.</summary>
    internal void Forget(nint actor) {
        last = null;
        if(kept.TryGetValue(actor, out var theirs)) foreach(var one in theirs) Array.Fill(one.Frame, -1);
    }

    /// <summary>...only that arm of theirs, its hand with it.</summary>
    internal void Forget(nint actor, int side) {
        last = null;
        if(!kept.TryGetValue(actor, out var theirs)) return;
        foreach(var one in theirs)
            for(var slot = 0; slot < one.Bones.Count; slot++) if(ArmOrHandSide(one.Bones[slot]) == side) one.Frame[slot] = -1;
    }

    /// <summary>Their skin's been let go of: nothing's kept of it.</summary>
    internal void Drop(nint actor) {
        last = null;
        kept.Remove(actor);
    }

    // The ghost, worked out before the hands, asks before the legs and the lean have moved the body: a real hand on it then went where the skin would
    // be without them. So what the ghost read is taken back when it's done. (Till it has a SkinNow of its own.)
    private readonly List<nint> asideOf = new();
    private readonly List<(Kept Of, int[] Frame, Matrix4x4[] Now, bool[] Found)> aside = new();

    /// <summary>What's known of them now is put back by PutBack, whatever is asked in between.</summary>
    internal void Keep(nint actor) {
        asideOf.Add(actor);
        if(!kept.TryGetValue(actor, out var theirs)) return;
        // (nothing read this frame yet - as good as always: nothing to copy)
        foreach(var one in theirs)
            if(Array.IndexOf(one.Frame, renderFrame) >= 0) aside.Add((one, (int[])one.Frame.Clone(), (Matrix4x4[])one.Now.Clone(), (bool[])one.Found.Clone()));
    }

    internal void PutBack() {
        foreach(var actor in asideOf) Forget(actor);
        foreach(var (one, frame, now, found) in aside) {
            frame.CopyTo(one.Frame, 0);
            now.CopyTo(one.Now, 0);
            found.CopyTo(one.Found, 0);
        }
        asideOf.Clear();
        aside.Clear();
    }

    // ---------------------------------------------------------------- skin points right now (bone update)

    /// <summary>A skin bone's rest-to-drawn-now transform (cached per frame).</summary>
    internal bool SkinBoneNow(Body body, PoseView pose, SkinCloud cloud, int slot, out Matrix4x4 m) {
        m = Matrix4x4.Identity;
        var kept = Of(body.Actor, cloud);
        if(kept.Frame[slot] == renderFrame) { m = CrouchShownBone(body, pose, cloud, slot, kept.Now[slot]); return kept.Found[slot]; }
        kept.Frame[slot] = renderFrame;
        kept.Found[slot] = false;
        var index = BoneIndex(body, pose, cloud.BoneNames[slot]);
        var inBody = index >= 0;
        // (not in the body's skeleton: the ears' / tail's, in the others)
        hkaPose* hung = null;
        if(!inBody && (!CachedAnyBone(body.Actor, cloud.BoneNames[slot], out hung, out index) || hung == null)) return false;
        PoseView bonePose = inBody ? pose : hung;
        // (only read when in sync - this is asked from the UI too, see Read)
        hkQsTransformf boneNow;
        // (posed by a kiss - crouched to reach, or a stance held after it: that's done after the hands in the frame, so
        // the bones now are still without it - a grab on them went where they'd be standing. Taken as drawn last frame)
        var drawn = body.Drawn;
        if(inBody && body.ClimaxPosedFrame != renderFrame && (body.KissPosedFrame >= renderFrame - 2 || !OnBoneThread && moves.PhoneDrawn(body.Actor)) && drawn != null && index < drawn.Length) {
            boneNow = drawn[index];
            var was = ToMatrix(ToVector(boneNow.Translation), new Quaternion(boneNow.Rotation.X, boneNow.Rotation.Y, boneNow.Rotation.Z, boneNow.Rotation.W), ToVector(boneNow.Scale));
            m = cloud.RestUndo[slot] * was;
            kept.Now[slot] = m;
            kept.Found[slot] = true;
            return true;
        }
        if(bonePose.ModelInSync == 0 || !PeekModel(bonePose, index, out boneNow)) {
            var bone = BoneAt(bonePose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            boneNow = *bone;
        }
        boneNow = PovUnhidden(bonePose, index, boneNow);
        var now = ToMatrix(ToVector(boneNow.Translation), new Quaternion(boneNow.Rotation.X, boneNow.Rotation.Y, boneNow.Rotation.Z, boneNow.Rotation.W), ToVector(boneNow.Scale));
        // (your head hidden in first person: as posed - what's measured of it as drawn is down in the neck)
        m = cloud.RestUndo[slot] * DrawnBone.Now(now, PovHidden(bonePose, index), null, inBody ? DeltaOf(body, index) : null);
        kept.Now[slot] = m;
        if(!inBody) m = kept.Now[slot] = m * moves.PhoneHung(body.Actor, hung);
        kept.Found[slot] = true;
        m = CrouchShownBone(body, pose, cloud, slot, m);
        return true;
    }

    /// <summary>(Off the bone update) a bone of another of their skeletons - the hair's, the face's - moved as the crouch
    /// moved their head (a tail's: their hips): the body's are taken as drawn already (body.Drawn), these were standing.
    /// Not kept in the frame's record - the bone update reads them as they are.</summary>
    private Matrix4x4 CrouchShownBone(Body body, PoseView pose, SkinCloud cloud, int slot, Matrix4x4 m) {
        if(OnBoneThread || !moves.Crouched(body.Actor)) return m;
        var name = cloud.BoneNames[slot];
        if(BoneIndex(body, pose, name) >= 0) return m;   // (the body's own: as drawn already)
        var moved = m * moves.CrouchedHung(body.Actor, name);
        return float.IsFinite(moved.M41 + moved.M42 + moved.M43) ? moved : m;
    }

    /// <summary>Where a skin point is drawn right now, and its facing (its character's model space).</summary>
    internal bool SkinPointNow(Body body, PoseView pose, SkinCloud cloud, SkinVertex v, out Vector3 at, out Vector3 normal) {
        at = default; normal = default;
        var sum = Vector3.Zero;
        var facing = Vector3.Zero;
        var total = 0f;
        var kept = Of(body.Actor, cloud);
        for(var k = 0; k < v.Bones.Length; k++) {
            var slot = v.Bones[k];
            Matrix4x4 m;
            // Only the bone hook uses the cached matrix unchanged. UI reads still need CrouchShownBone.
            if(OnBoneThread && kept.Frame[slot] == renderFrame) {
                if(!kept.Found[slot]) continue;
                m = kept.Now[slot];
            } else if(!SkinBoneNow(body, pose, cloud, slot, out m)) continue;
            sum += Vector3.Transform(v.Rest, m) * v.Weights[k];
            facing += Vector3.TransformNormal(v.RestNormal, m) * v.Weights[k];
            total += v.Weights[k];
        }
        if(total < 0.01f) return false;
        at = sum / total;
        normal = facing.LengthSquared() > 1e-10f ? Vector3.Normalize(facing) : Vector3.Zero;
        return true;
    }

    /// <summary>The skin point nearest another (at rest) that can be read right now and a hand can rest on - within 15 cm.</summary>
    internal bool NearestReadable(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex of, out Vector3 at, out float restOff) {
        at = default;
        restOff = 0.15f * 0.15f;
        var found = false;
        foreach(var v in cloud.Vertices) {
            if(v == of || !ZoneDef.Touchable(v.Kind)) continue;
            var d = Vector3.DistanceSquared(v.Rest, of.Rest);
            if(d >= restOff || !SkinPointNow(body, pose, cloud, v, out var there, out var facing) || facing == Vector3.Zero) continue;
            restOff = d;
            at = there;
            found = true;
        }
        restOff = MathF.Sqrt(restOff);
        return found;
    }

    // ---------------------------------------------------------------- what Customize+ & co do after us

    /// <summary>Bone update (end): the bones as we leave them, to compare with how they're drawn.</summary>
    internal static void RecordPre(nint actor) {
        var pose = Pose(actor, out _);
        if(pose == null) return;
        var model = pose->GetSyncedPoseModelSpace();
        if(model == null) return;
        var body = BodyFor(actor);
        var pre = body.PreTurns.Next(model->Length);
        for(var i = 0; i < pre.Length; i++) {
            if(PovHidden(pose, i)) body.Hidden(i, pre.Length, renderFrame);
            var t = (*model)[i];
            pre[i] = ToMatrix(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
        }
        body.PreRig = Skeletons.Of(pose);
        body.Pre = pre;
        body.PreFrame = renderFrame;
        MeasuredRecorded(actor);
    }

    private const float LocalDeltaEase = 0.25f;   // (each frame's measure of Customize+'s turns: this much of the new one)

    private static Quaternion[] turnsLeft = [], turnsDrawn = [];   // (UpdateDelta's own: each bone's turn as we left it and as drawn)

    /// <summary>UI thread: each bone's change from how we left it to how it's drawn (Customize+ scaling and the like).</summary>
    internal static void UpdateDelta(nint actor) {
        var body = BodyFor(actor);
        var pre = body.Pre;
        var pose = Pose(actor, out _);
        if(pre == null || pose == null || body.PreRig != Skeletons.Of(pose)) { body.Delta = null; return; }
        // (only read, never synced from here: asking the game to sync the bones from the UI put them back as just
        // animated - everything posed on them (a crouch held after a kiss, say) gone for what reads them after: a click
        // on them grabbed where they'd be without it. Not in sync now: last time's measure stands)
        if(pose->ModelInSync == 0) return;
        var model = &pose->ModelPose;
        if(model == null || model->Length != pre.Length) { body.Delta = null; return; }
        // (the bones exactly as drawn: next frame, a bone still just so wasn't posed again by the game)
        var drawnRaw = body.DrawnTurns.Next(model->Length);
        for(var i = 0; i < drawnRaw.Length; i++) drawnRaw[i] = (*model)[i];
        body.Drawn = drawnRaw;
        if(handBodies.TryGetValue(actor, out var handBody)) handBody.Drawn = drawnRaw;
        // (left so some frames ago - the hands off them since: against how they stand now, that'd be their own moving about taken for Customize+'s. What
        // was measured last stays: with every hand off, the preview went further off the body the more its pose changed, till the next slap)
        if(renderFrame - body.PreFrame > 1) return;
        var delta = body.DeltaTurns.Next(pre.Length);
        var posts = body.PostTurns.Next(pre.Length);
        if(turnsLeft.Length < pre.Length) (turnsLeft, turnsDrawn) = (new Quaternion[pre.Length], new Quaternion[pre.Length]);
        for(var i = 0; i < pre.Length; i++) {
            var t = (*model)[i];
            var post = ToMatrix(ToVector(t.Translation), new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W), ToVector(t.Scale));
            posts[i] = post;
            (turnsLeft[i], turnsDrawn[i]) = (RigidTurn(pre[i]), RigidTurn(post));
            delta[i] = Matrix4x4.Invert(pre[i], out var undo) ? undo * post : Matrix4x4.Identity;
            if(!float.IsFinite(delta[i].M11) || !float.IsFinite(delta[i].M41)) delta[i] = Matrix4x4.Identity;
        }
        // per bone, against its parent: what Customize+ does to the bone itself (a rotation on the upper arm, say) -
        // the same whatever the pose, unlike the change in model space (which carries everything above it)
        var parents = pose->Skeleton->ParentIndices;
        var local = body.LocalTurns.Next(pre.Length);
        for(var i = 0; i < pre.Length; i++) {
            local[i] = Matrix4x4.Identity;
            int parent = i < parents.Length ? parents[i] : -1;
            if(parent < 0 || parent >= pre.Length) continue;
            // (turns and shifts only: Customize+'s sizes don't carry to a bone's children - unless propagated, and then
            // they show up as moved children - so with sizes left in, a child against a stretched parent comes out skewed)
            // (with turns, not matrices turned round: this goes over every bone of everyone with a hand on someone, each frame)
            var leftBack = Quaternion.Conjugate(turnsLeft[parent]);
            var drawnBack = Quaternion.Conjugate(turnsDrawn[parent]);
            var undo = Quaternion.Conjugate(leftBack * turnsLeft[i]);
            var d = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(undo * (drawnBack * turnsDrawn[i])));
            d.Translation = Vector3.Transform(Vector3.Transform(posts[i].Translation - posts[parent].Translation, drawnBack) - Vector3.Transform(pre[i].Translation - pre[parent].Translation, leftBack), undo);
            if(float.IsFinite(d.M11) && float.IsFinite(d.M41)) local[i] = d;
        }
        // (eased too: undoing Customize+ by what was measured, and measuring what that gives, went back and forth every
        // frame - each frame's undo set the next frame's measure off the other way. Every posed finger shook a little)
        var oldLocal = body.LocalDelta;
        if(oldLocal != null && oldLocal.Length == local.Length)
            for(var i = 0; i < local.Length; i++) if(!body.WasHidden(i)) local[i] = Matrix4x4.Lerp(oldLocal[i], local[i], LocalDeltaEase);
        body.LocalDelta = local;
        body.Post = posts;
        body.Legs.Drawn(posts);
        // eased a little (it's measured on last frame's pose: no jitter from frame to frame)
        var old = body.Delta;
        if(old != null && old.Length == delta.Length)
            for(var i = 0; i < delta.Length; i++) if(!body.WasHidden(i)) delta[i] = Matrix4x4.Lerp(old[i], delta[i], 0.5f);
        body.Delta = delta;
        body.DeltaFrame = renderFrame;
    }

    /// <summary>Cancels Customize+'s turns on an arm (each bone's own, carried down the chain) - only its turns: its
    /// sizes and shifts stay (a bigger arm / hand stays bigger, as in your profile). Each bone under
    /// <paramref name="root"/> is set so that, once Customize+ is applied on top, it's drawn turned just as posed.
    /// The hand as wanted (before this) comes back in <paramref name="wantedHand"/>, to measure where it's drawn.
    /// <paramref name="share"/>: how much of them - an arm only part of the way into a pose still has the rest of them on it,
    /// or it'd jump by them as it's taken up and let go of. False if Customize+'s changes aren't measured yet.</summary>
    internal static bool CancelAfterUs(Body record, Body body, hkaPose* pose, int root, int handRoot, out Matrix4x4 wantedHand, bool fingers = true, float share = 1) {
        wantedHand = Matrix4x4.Identity;
        var local = record.LocalDelta;
        if(local == null || root < 0 || share <= .001f) return false;
        var parents = pose->Skeleton->ParentIndices;
        var tree = Subtree(body, pose, root);
        var wanted = new Dictionary<int, Matrix4x4>(tree.Length);
        foreach(var index in tree) {
            if(index >= local.Length) return false;
            var bone = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            wanted[index] = ToMatrix(ToVector(bone->Translation), new Quaternion(bone->Rotation.X, bone->Rotation.Y, bone->Rotation.Z, bone->Rotation.W), ToVector(bone->Scale));
        }
        if(handRoot >= 0 && wanted.TryGetValue(handRoot, out var hand)) wantedHand = hand;
        // Customize+ works on the bones as we leave them: its turns (and shifts) on a bone, carried down to its children;
        // its sizes on each bone itself. Measured per bone against its parent (turns and shifts only), it's
        //   drawn (against its parent as drawn) = (its change) x (ours against our parent)
        // and we want each bone drawn turned / placed just as posed against its posed parent - so it's set to
        //   (its change undone) x (as posed) x (posed parent undone) x (parent as we set it)
        // with its size left as posed (Customize+ then puts its own sizes on top: they stay)
        // (fingers: their own turns from Customize+ left be, unless asked - they're carried with the hand either way.
        // Holding a leash / a phone, the hand needs to be where it's posed - the fingers don't, and undoing it there
        // shook them)
        var fingerBones = !fingers && handRoot >= 0 ? new HashSet<int>(Subtree(body, pose, handRoot)) : null;
        fingerBones?.Remove(handRoot);
        var written = new Dictionary<int, Matrix4x4>(tree.Length);
        var sets = new List<(int Index, Vector3 At, Quaternion Turn, Vector3 Scale)>(tree.Length);
        foreach(var index in tree) {
            int parent = parents[index];
            Matrix4x4 parentWanted, parentSet;
            if(wanted.TryGetValue(parent, out var pw)) { parentWanted = Rigid(pw); parentSet = written[parent]; }
            else {
                var p = BoneAt(pose, parent, hkaPose.PropagateOrNot.DontPropagate);
                if(p == null) return false;
                parentSet = parentWanted = ToMatrix(ToVector(p->Translation), Quaternion.Normalize(new Quaternion(p->Rotation.X, p->Rotation.Y, p->Rotation.Z, p->Rotation.W)), Vector3.One);
            }
            var own = fingerBones != null && fingerBones.Contains(index) ? Matrix4x4.Identity : local[index];
            if(share < .999f) own = ToMatrix(own.Translation * share, Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, RigidTurn(own), share)), Vector3.One);
            if(!Matrix4x4.Invert(own, out var undo) || !Matrix4x4.Invert(parentWanted, out var parentUndo)) return false;
            var set = undo * Rigid(wanted[index]) * parentUndo * parentSet;
            var turn = RigidTurn(set);
            var at = set.Translation;
            if(!float.IsFinite(at.X) || !float.IsFinite(turn.W)) return false;
            written[index] = ToMatrix(at, turn, Vector3.One);
            var w = wanted[index];
            var size = new Vector3(new Vector3(w.M11, w.M12, w.M13).Length(), new Vector3(w.M21, w.M22, w.M23).Length(), new Vector3(w.M31, w.M32, w.M33).Length());
            sets.Add((index, at, turn, size));
        }
        foreach(var (index, at, turn, scale) in sets) {
            var target = BoneAt(pose, index, hkaPose.PropagateOrNot.DontPropagate);
            if(target == null) continue;
            target->Translation.X = at.X; target->Translation.Y = at.Y; target->Translation.Z = at.Z;
            target->Rotation.X = turn.X; target->Rotation.Y = turn.Y; target->Rotation.Z = turn.Z; target->Rotation.W = turn.W;
            target->Scale.X = scale.X; target->Scale.Y = scale.Y; target->Scale.Z = scale.Z;
        }
        return true;
    }

    /// <summary>A bone's turn and place only (its size taken out).</summary>
    internal static Matrix4x4 Rigid(Matrix4x4 m) => ToMatrix(m.Translation, RigidTurn(m), Vector3.One);

    internal static Quaternion RigidTurn(Matrix4x4 m) {
        var x = SafeNormal(new Vector3(m.M11, m.M12, m.M13), Vector3.UnitX);
        var y = SafeNormal(new Vector3(m.M21, m.M22, m.M23), Vector3.UnitY);
        var z = SafeNormal(new Vector3(m.M31, m.M32, m.M33), Vector3.UnitZ);
        var r = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(r));
    }

    /// <summary>Where a bone was drawn last frame (after Customize+ & co), model space; false if not measured.</summary>
    internal static bool DrawnNow(Body record, int index, out Matrix4x4 drawn) {
        drawn = Matrix4x4.Identity;
        var posts = record.Post;
        if(posts == null || index < 0 || index >= posts.Length) return false;
        drawn = posts[index];
        return true;
    }
}
